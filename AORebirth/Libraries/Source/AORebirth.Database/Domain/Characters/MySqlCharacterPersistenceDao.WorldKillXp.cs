namespace AORebirth.Database.Domain.Characters
{

    using System;
    using System.Collections.Generic;
    using System.Data;
    using System.Linq;
    using System.IO;
    using System.Runtime.Serialization.Json;
    using System.Text;
    using System.Threading;

    using AORebirth.Interfaces.Persistence.Characters;

    using SmokeLounge.AOtomation.Messaging.GameData;

    public sealed partial class MySqlCharacterPersistenceDao
    {
        public void EnqueueWorldKillXp(Guid operationId, IReadOnlyList<WorldKillXpAward> awards)
        {
            if (operationId == Guid.Empty)
                throw new ArgumentException("Kill XP requires an operation identity.", nameof(operationId));
            if (awards == null)
                throw new ArgumentNullException(nameof(awards));
            if (awards.Count == 0)
                return;

            Transaction((connection, transaction) =>
            {
                EnqueueWorldKillXp(connection, transaction, operationId, awards, Array.Empty<int>(), CancellationToken.None);
                return 0;
            }, IsolationLevel.ReadCommitted);
        }

        internal static void EnqueueWorldKillXp(IDbConnection connection, IDbTransaction transaction, Guid operationId,
            IReadOnlyList<WorldKillXpAward> awards, IEnumerable<int> questRecipients, CancellationToken cancellationToken)
        {
            if (operationId == Guid.Empty || !ReferenceEquals(transaction.Connection, connection))
                throw new ArgumentException("Kill XP requires the active death operation and transaction.");
            if (awards.Any(award => award.CharacterId <= 0)
                || awards.Select(award => award.CharacterId).Distinct().Count() != awards.Count)
                throw new ArgumentException("Kill XP requires distinct positive character identities.", nameof(awards));

            // Use the character owner lock shared with delivery and quest credit. Lock the union in
            // order before assigning queue IDs so grants for one recipient become visible in that order.
            var present = new HashSet<int>();
            foreach (int characterId in awards.Select(award => award.CharacterId).Concat(questRecipients)
                .Distinct().OrderBy(characterId => characterId))
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var owner = Command(connection, transaction, "SELECT Id FROM characters WHERE Id=@Id FOR UPDATE",
                    "@Id", characterId);
                if (owner.ExecuteScalar() != null)
                    present.Add(characterId);
            }

            var grantSerializer = new DataContractJsonSerializer(typeof(WorldKillXpGrant[]));
            var payloadSerializer = new DataContractJsonSerializer(typeof(WorldKillXpPayload));
            foreach (WorldKillXpAward award in awards)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ValidateWorldKillXpPayload(award.Grants, award.Progression);
                // A character deleted since the kill has no entitlement to recover.
                if (!present.Contains(award.CharacterId))
                    continue;
                using var stream = new MemoryStream();
                if (award.Progression == null)
                    grantSerializer.WriteObject(stream, award.Grants);
                else
                    payloadSerializer.WriteObject(stream, new WorldKillXpPayload(award.Grants, award.Progression));
                Execute(connection, transaction, "INSERT INTO character_world_kill_xp (OperationId,CharacterId,AwardGrants)"
                    + " VALUES (@Operation,@Character,@Grants)", "@Operation", operationId.ToByteArray(),
                    "@Character", award.CharacterId, "@Grants", Encoding.UTF8.GetString(stream.ToArray()));
            }
        }

        public WorldKillXpPending EnqueueArmorProgression(Guid operationId, int characterId, WorldKillXpMutation mutation,
            Func<bool> ownsCharacter)
        {
            if (ownsCharacter == null) throw new ArgumentNullException(nameof(ownsCharacter));
            if (mutation?.Qualities == null || mutation.Qualities.Count == 0 || !mutation.LastLevelGain.HasValue)
                throw new ArgumentException("Expected a direct level gain with persisted armor.", nameof(mutation));

            // Non-kill units and research have already been evaluated. Recover the exact projection
            // without converting the original reward into another kill or repeating its modifiers.
            var award = new WorldKillXpAward(characterId, Array.Empty<WorldKillXpGrant>(), mutation);
            return Transaction((connection, transaction) =>
            {
                EnqueueWorldKillXp(connection, transaction, operationId, new[] { award }, Array.Empty<int>(), CancellationToken.None);
                using var head = Command(connection, transaction, "SELECT QueueId,OperationId FROM character_world_kill_xp"
                    + " WHERE CharacterId=@Id ORDER BY QueueId LIMIT 1 FOR UPDATE", "@Id", characterId);
                using IDataReader row = head.ExecuteReader();
                if (!row.Read() || new Guid((byte[])row.GetValue(1)) != operationId)
                    throw new InvalidOperationException("A direct level projection cannot overtake a pending award.");
                if (!ownsCharacter())
                    throw new InvalidOperationException("Character ownership expired while queuing armor progression.");
                return new WorldKillXpPending(row.GetInt64(0), operationId, characterId, award.Grants, mutation);
            }, IsolationLevel.ReadCommitted);
        }

        public IReadOnlyList<WorldKillXpPending> LoadPendingWorldKillXp(int characterId)
        {
            if (characterId <= 0)
                throw new ArgumentOutOfRangeException(nameof(characterId));
            var grantSerializer = new DataContractJsonSerializer(typeof(WorldKillXpGrant[]));
            var payloadSerializer = new DataContractJsonSerializer(typeof(WorldKillXpPayload));
            return Query("SELECT QueueId,OperationId,AwardGrants FROM character_world_kill_xp"
                + " WHERE CharacterId=@Id ORDER BY QueueId LIMIT 64", row =>
                {
                    string json = row.GetString(2).TrimStart();
                    using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json), writable: false);
                    WorldKillXpGrant[] grants;
                    WorldKillXpMutation? progression = null;
                    if (json.StartsWith("{", StringComparison.Ordinal))
                    {
                        var payload = (WorldKillXpPayload)payloadSerializer.ReadObject(stream);
                        grants = payload.Grants;
                        progression = payload.Progression
                            ?? throw new InvalidOperationException("Projected kill XP payload has no progression.");
                    }
                    else
                    {
                        grants = (WorldKillXpGrant[])grantSerializer.ReadObject(stream);
                    }

                    ValidateWorldKillXpPayload(grants, progression);
                    return new WorldKillXpPending(row.GetInt64(0), new Guid((byte[])row.GetValue(1)), characterId, grants, progression);
                }, "@Id", characterId).ToArray();
        }

        public void SynchronizeWorldKillXp(int characterId)
        {
            if (characterId <= 0)
                throw new ArgumentOutOfRangeException(nameof(characterId));
            Transaction((connection, transaction) =>
            {
                LockCharacter(connection, transaction, characterId);
                return 0;
            }, IsolationLevel.ReadCommitted);
        }

        public bool TryApplyWorldKillXp(WorldKillXpPending expected, WorldKillXpMutation mutation, Func<bool> ownsCharacter)
        {
            if (expected == null) throw new ArgumentNullException(nameof(expected));
            if (mutation == null) throw new ArgumentNullException(nameof(mutation));
            if (ownsCharacter == null) throw new ArgumentNullException(nameof(ownsCharacter));
            if (expected.QueueId <= 0 || expected.OperationId == Guid.Empty || expected.CharacterId <= 0)
                throw new ArgumentException("An exact pending kill XP identity is required.", nameof(expected));

            return Transaction((connection, transaction) =>
            {
                int characterId = expected.CharacterId;
                LockCharacter(connection, transaction, characterId);
                if (!ownsCharacter())
                    return false;

                using (var head = Command(connection, transaction, "SELECT QueueId,OperationId FROM character_world_kill_xp"
                    + " WHERE CharacterId=@Id ORDER BY QueueId LIMIT 1 FOR UPDATE", "@Id", characterId))
                using (IDataReader row = head.ExecuteReader())
                {
                    if (!row.Read() || row.GetInt64(0) != expected.QueueId
                        || new Guid((byte[])row.GetValue(1)) != expected.OperationId)
                        return false;
                }

                var writes = new MySqlCharacterPersistenceDao(connection, transaction);
                writes.SaveProgression(characterId, mutation);

                // Lifecycle retries replay read-only. Direct enqueue callers do not retry an unknown commit.
                // Acknowledging in this transaction permits immediate cleanup without allowing a second delivery.
                if (Execute(connection, transaction, "DELETE FROM character_world_kill_xp"
                    + " WHERE QueueId=@Queue AND OperationId=@Operation AND CharacterId=@Id", "@Queue", expected.QueueId,
                    "@Operation", expected.OperationId.ToByteArray(), "@Id", characterId) != 1)
                    throw new InvalidOperationException("The locked kill XP award changed during delivery.");

                // Throw before COMMIT to roll back both the projection and acknowledgment on lease loss.
                if (!ownsCharacter())
                    throw new InvalidOperationException("Character ownership expired during kill XP delivery.");

                return true;
            }, IsolationLevel.ReadCommitted);
        }

        public void SaveProgression(int characterId, WorldKillXpMutation mutation)
        {
            if (mutation == null) throw new ArgumentNullException(nameof(mutation));
            Transaction((connection, transaction) =>
            {
                foreach (ItemQualityData quality in mutation.Qualities.OrderBy(item => item.InstanceId))
                {
                    using var armor = Command(connection, transaction,
                        "SELECT ContainerInstance,ContainerType,Quality FROM item_instances WHERE InstanceId=@Item FOR UPDATE",
                        "@Item", quality.InstanceId);
                    using IDataReader row = armor.ExecuteReader();
                    if (!row.Read())
                        throw new InvalidOperationException($"LEVELING_ARMOR_MISSING character={characterId} item={quality.InstanceId}"
                            + $" expectedQl={quality.ExpectedQuality} actualQl=missing targetQl={quality.FinalQuality}");
                    int owner = row.GetInt32(0);
                    int page = row.GetInt32(1);
                    int stored = row.GetInt32(2);
                    if (owner != characterId || page != (int)IdentityType.ArmorPage)
                        throw new InvalidOperationException("Leveling armor changed owners or equipment pages before progression delivery."
                            + $" LEVELING_ARMOR_OWNER_CHANGED character={characterId} item={quality.InstanceId} actualOwner={owner}"
                            + $" expectedPage={(int)IdentityType.ArmorPage} actualPage={page} expectedQl={quality.ExpectedQuality} actualQl={stored}");
                    if (stored != quality.ExpectedQuality)
                        throw new InvalidOperationException("Item quality changed before the operation could commit."
                            + $" LEVELING_ARMOR_WRITE_CONFLICT character={characterId} item={quality.InstanceId}"
                            + $" expectedQl={quality.ExpectedQuality} actualQl={stored} targetQl={quality.FinalQuality}");
                }
                var writes = new MySqlCharacterPersistenceDao(connection, transaction);
                if (mutation.Stats.Count > 0)
                    writes.SaveStats(characterId, mutation.Stats);
                if (mutation.Research != null)
                    writes.SaveResearch(characterId, mutation.Research);
                if (mutation.TrainedPerks != null)
                    writes.SaveTrainedPerks(characterId, mutation.TrainedPerks);
                WriteQualities(connection, transaction, mutation.Qualities);
                return 0;
            });
        }

        private static void ValidateWorldKillXpPayload(WorldKillXpGrant[] grants, WorldKillXpMutation? progression)
        {
            if (grants == null || (progression == null && grants.Length == 0) || grants.Any(grant => grant == null || grant.Earned < 0
                || grant.Amount < 0 || double.IsNaN(grant.CapPercent) || double.IsInfinity(grant.CapPercent) || grant.CapPercent < 0
                || (!grant.Alien && (grant.CountInvader || grant.Earned <= 0 || grant.Amount < grant.Earned))))
                throw new InvalidOperationException("Invalid kill XP grant payload.");
            if (progression != null && (progression.Stats == null || progression.Qualities == null))
                throw new InvalidOperationException("Invalid projected kill XP payload.");
        }
    }
}
