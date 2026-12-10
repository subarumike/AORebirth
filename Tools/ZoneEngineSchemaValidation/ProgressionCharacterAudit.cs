#if !LOGIN_CHARACTER_CREATION_TESTS
using System.Data;
using System.Text.Json;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;

/// <summary>SELECT-only assessment of the explicitly selected local development database.</summary>
static class ProgressionCharacterAudit
{
    internal static int Run()
    {
        var builder = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable("AO_REBIRTH_MYSQL_CONNECTION")
            ?? throw new InvalidOperationException("Local audit connection is not configured."));
        if (builder.Server is not ("127.0.0.1" or "localhost" or "::1") || builder.Database != "cellao_codex_clean")
            throw new InvalidOperationException("Progression audit requires the loopback cellao_codex_clean development database.");
        builder.ConnectionTimeout = 10;
        builder.DefaultCommandTimeout = 30;
        using var connection = new MySqlConnection(builder.ConnectionString);
        connection.Open();
        using (var readOnly = new MySqlCommand("SET SESSION TRANSACTION READ ONLY", connection)) readOnly.ExecuteNonQuery();
        using var transaction = connection.BeginTransaction(IsolationLevel.RepeatableRead);
        var data = new GameDataStore(new SilentLogger());
        var characters = new List<(int Id, string Name)>();
        using (var command = new MySqlCommand("SELECT c.Id,c.Name FROM characters c JOIN stats s ON s.Instance=c.Id "
            + "AND s.Type=@Type AND s.StatId=@Level WHERE s.StatValue BETWEEN 200 AND 220 ORDER BY c.Id", connection, transaction))
        {
            command.Parameters.AddWithValue("@Type", (int)IdentityType.CanbeAffected);
            command.Parameters.AddWithValue("@Level", (int)CharacterStat.Level);
            using var reader = command.ExecuteReader();
            while (reader.Read()) characters.Add((reader.GetInt32(0), reader.GetString(1)));
        }
        var findings = new List<object>();
        foreach (var character in characters)
        {
            var stats = new Dictionary<CharacterStat, int>();
            using (var command = new MySqlCommand("SELECT StatId,StatValue FROM stats WHERE Type=@Type AND Instance=@Id", connection, transaction))
            {
                command.Parameters.AddWithValue("@Type", (int)IdentityType.CanbeAffected);
                command.Parameters.AddWithValue("@Id", character.Id);
                using var reader = command.ExecuteReader();
                while (reader.Read()) stats.Add((CharacterStat)reader.GetInt32(0), reader.GetInt32(1));
            }
            int level = stats.GetValueOrDefault(CharacterStat.Level);
            int sk = stats.GetValueOrDefault(CharacterStat.SK);
            var flags = new List<string> { "HISTORICAL_LEVEL_RESEARCH_IP_RP_AWARDS_UNVERIFIED_WITHOUT_AWARD_HISTORY" };
            int floor = data.Progression.ShadowFloor(level);
            if (data.TryGetXpLevel(level, out var step) && sk >= (long)floor + step.NextLevelXp && level < 220)
                flags.Add("SK_BALANCE_EXCEEDS_NEXT_SHADOWLEVEL_RECONCILIATION_REQUIRED");
            if (sk < floor || (level == 220 && sk != floor)) flags.Add("SK_OUTSIDE_CUMULATIVE_LEVEL_RANGE");
            if (stats.GetValueOrDefault(CharacterStat.XP) > data.Progression.Levels[200].FloorXp)
                flags.Add("XP_ABOVE_200_FLOOR_COULD_BE_VALID_199_OVERFLOW_OR_HISTORICAL_WRONG_UNIT_AWARDS");
            if ((stats.GetValueOrDefault(CharacterStat.Expansion) & 2) == 0 && level > 200)
                flags.Add("SHADOWLEVEL_WITHOUT_CHARACTER_ENTITLEMENT_CHECK_ACCOUNT_ENTITLEMENT");
            var research = new List<object>();
            using (var command = new MySqlCommand("SELECT ResearchId,RemainingXp FROM characterresearch WHERE CharacterId=@Id ORDER BY ResearchId", connection, transaction))
            {
                command.Parameters.AddWithValue("@Id", character.Id);
                using var reader = command.ExecuteReader();
                while (reader.Read()) research.Add(new { ResearchId = reader.GetInt32(0), RemainingXp = reader.GetInt32(1) });
            }
            findings.Add(new { character.Id, character.Name, Level = level, XP = stats.GetValueOrDefault(CharacterStat.XP), SK = sk,
                IPBase = stats.GetValueOrDefault(CharacterStat.IP), UsedIP = stats.GetValueOrDefault(CharacterStat.UsedIP),
                DerivedLevelIP = Character.TotalIpEarnedAtLevel(level), ResetPoints = stats.GetValueOrDefault(CharacterStat.RP),
                Research = research, Classification = "OBSERVED_LOCAL_SNAPSHOT", Flags = flags });
        }
        transaction.Rollback();
        Console.WriteLine(JsonSerializer.Serialize(new { Database = builder.Database, ReadOnly = true, CharacterCount = characters.Count,
            Characters = findings, HistoricalCorrections = "NONE", ProvenIncorrectAwards = "UNVERIFIED_NO_COMPLETE_AWARD_HISTORY" },
            new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
}
#endif
