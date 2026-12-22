using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using ZoneEngine_New.Core.Data;

static partial class ConnectedAcceptanceSmoke
{
    static ConnectedWireClient RestoreAreteCheckpoint(ConnectedWireClient prior, AreteCharacter player,
        DisposableSchemaDatabase fixture, string password, MySqlConnection connection, MySqlInventoryRepository inventory,
        string journal, bool disconnect, out ZoneLoginMessage ticket)
    {
        int owner = player.Id;
        var actor = ChestCharacter(owner);
        RequireJournal(prior, journal);
        if (!disconnect) ChestLogout(prior, connection, owner);
        var contents = InventoryFingerprint();
        var stats = Stats().ToArray();
        var position = StoredPosition();
        prior.Dispose();

        // A forced connection loss can reconnect to its own live LinkDead lease.
        ticket = Authorize(fixture, password, player.Account, owner, awaitLoginOnlineClear: !disconnect);
        var restored = EnterChestTicket(ticket, fixture.ZonePort, observeCorpsePrefixes: true);
        try
        {
            RequireJournal(restored, journal);
            var full = restored.Received.OfType<FullCharacterMessage>().Last(message => message.Identity == actor);
            Require(contents.SequenceEqual(InventoryFingerprint()) && stats.SequenceEqual(Stats())
                && contents.All(item => full.InventorySlots.Any(slot => slot.Identity.Instance == item.InstanceId
                    && slot.Placement == item.ContainerPlacement && slot.ItemLowId == item.LowId
                    && slot.ItemHighId == item.HighId && slot.Quality == item.Quality && slot.Count == item.StackCount)),
                "arete-checkpoint-wire-and-durable-inventory-progression");
            if (!disconnect)
                Require(DistanceSquared(position, PlayerCoordinates(restored, owner)) <= 0.04f,
                    "arete-checkpoint-wire-and-durable-position");
            restored.ReceiveWhileMoving();
            Console.WriteLine($"CONNECTED_ARETE_CHECKPOINT=PASS PROFESSION={player.Profession} MODE={(disconnect ? "DISCONNECT" : "LOGOUT")} JOURNAL={journal}");
            return restored;
        }
        catch
        {
            restored.Dispose();
            throw;
        }

        (int InstanceId, int ContainerType, int ContainerPlacement, int LowId, int HighId, int Quality, int StackCount)[] InventoryFingerprint()
            => inventory.GetCarriedItems(owner).OrderBy(item => item.InstanceId).Select(item =>
                (item.InstanceId, item.ContainerType, item.ContainerPlacement, item.LowId, item.HighId, item.Quality, item.StackCount)).ToArray();

        IEnumerable<long> Stats() => new[] { CharacterStat.Cash, CharacterStat.XP, CharacterStat.Level, CharacterStat.MissionBits14 }
            .Select(stat => FixtureSql.Scalar(connection,
                $"SELECT StatValue FROM stats WHERE Type=50000 AND Instance={owner} AND StatId={(int)stat}"));

        Vector3 StoredPosition()
        {
            using var command = new MySqlCommand("SELECT X,Y,Z,Playfield FROM characters WHERE Id=@owner", connection);
            command.Parameters.AddWithValue("@owner", owner);
            using var row = command.ExecuteReader();
            Require(row.Read() && row.GetInt32(3) == AretePlayfield, "arete-checkpoint-stored-playfield");
            return new Vector3(row.GetFloat(0), row.GetFloat(1), row.GetFloat(2));
        }
    }
}
