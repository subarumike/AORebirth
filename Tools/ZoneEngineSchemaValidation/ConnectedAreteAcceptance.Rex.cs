using AORebirth.Enums;
using AORebirth.World.Pathfinding;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Quests;

static partial class ConnectedAcceptanceSmoke
{
    static (long Cash, long Experience) CompleteConnectedRex(ConnectedWireClient client, AreteCharacter player,
        NavMeshPathfinder navigation, MySqlConnection connection, MySqlInventoryRepository inventory,
        ConnectedAreteJourney? journey = null)
    {
        int owner = player.Id;
        var actor = ChestCharacter(owner);
        var position = PlayerCoordinates(client, owner);
        var cargo = FindAreteObject(client, 297277);
        position = Walk(cargo.Coordinate);
        SendChestUse(client, cargo.Identity, owner);
        Require(State("B18C") == QuestState.Active && State("B18D") == 0, "arete-rex-premature-cargo");

        if (journey == null)
        {
            const int starterRifle = 121569;
            const int rifleSlot = 70;
            int hand = (int)WeaponSlots.Righthand;
            client.Send(new ClientMoveItemToInventoryMessage
            {
                Identity = actor, SourceContainer = new Identity { Type = IdentityType.Inventory, Instance = rifleSlot },
                TargetPlacement = hand
            }, owner);
            Until(() => inventory.GetCarriedItems(owner).Any(item => item.ContainerPlacement == hand && item.LowId == starterRifle),
                "arete-equipped-solar-rifle");
        }
        else
            journey.EquipStarterWeapon();

        client.ObserveCorpsePrefixes = true;
        var defeated = new HashSet<Identity>();
        for (int index = checked((int)Progress() + 1); index <= 5; index++)
        {
            bool Qualifies(SimpleCharFullUpdateMessage npc) => npc.Name == "Malfunctioning Cleaning Robot"
                && !defeated.Contains(npc.Identity) && npc.Health > npc.HealthDamage;
            var target = client.Received.OfType<SimpleCharFullUpdateMessage>().Where(Qualifies)
                .OrderBy(npc => DistanceSquared(npc.Coordinates, position)).FirstOrDefault()
                ?? client.Wait<SimpleCharFullUpdateMessage>(Qualifies, TimeSpan.FromSeconds(45), trace: false);
            ConnectedCorpseObservation corpse;
            if (journey == null)
            {
                position = Walk(target.Coordinates);
                client.Send(new AttackMessage { Identity = actor, Target = target.Identity, Action = 1 }, owner);
                corpse = client.Wait<ConnectedCorpseObservation>(message => message.DeadNpc == target.Identity,
                    TimeSpan.FromSeconds(60), trace: false);
            }
            else
            {
                journey.RechargeBetweenFights();
                corpse = journey.Defeat(target);
                position = journey.Position;
            }
            Require(corpse.PlayfieldId == AretePlayfield, "arete-robot-corpse-playfield");
            defeated.Add(target.Identity);
            int expectedKills = index;
            if (index < 5)
                Until(() => Progress() == expectedKills, "arete-rex-qualifying-robot-count");
        }

        RequireJournal(client, "Open the Cargo Box");
        Require(State("B18C") == QuestState.Completed && State("B18D") == QuestState.Active, "arete-rex-cargo-unlock");
        position = Walk(cargo.Coordinate);
        SendChestUse(client, cargo.Identity, owner);
        RequireJournal(client, "Return to Rex Larsson");
        SendChestUse(client, cargo.Identity, owner);

        var rex = FindAreteActor(client, "Rex Larsson");
        position = Walk(rex.Coordinates);
        long cashBefore = Stat(CharacterStat.Cash);
        long xpBefore = Stat(CharacterStat.XP);
        Require(Stat(CharacterStat.Level) == 1, "arete-rex-level-one-reward-check");
        OpenAreteDialogue(client, owner, rex.Identity);
        AnswerAreteDialogue(client, owner, rex.Identity, "I've done what you asked");
        RequireJournal(client, "Talk to Marcus Stone");
        var report = client.Received.OfType<KnuBotAnswerListMessage>().Last(message => message.DialogOptions.Any(
            option => option.Text.Contains("I've done what you asked", StringComparison.Ordinal)));
        // Resend the same answer to exercise the live dialogue/quest reward boundary.
        client.Send(new KnuBotAnswerMessage { Identity = actor, Target = rex.Identity,
            Answer = Array.FindIndex(report.DialogOptions, option => option.Text.Contains("I've done what you asked", StringComparison.Ordinal)) }, owner);
        Until(() => State("B18E") == QuestState.Completed && State("B18F") == QuestState.Active, "arete-rex-completion");
        // The journal lists 1281 XP. The level-one quest cap and the retained payout observation both give 290 XP.
        var expected = (Cash: cashBefore + 1040, Experience: xpBefore + 290);
        Require(Stat(CharacterStat.Cash) == expected.Cash && Stat(CharacterStat.XP) == expected.Experience,
            "arete-rex-reward-once");
        Console.WriteLine($"CONNECTED_ARETE_REX_CHAIN=PASS B18C=5 B18D=COMPLETE B18E=COMPLETE B18F=ACTIVE NEW_CORPSES={defeated.Count} CASH=1040 XP=290");
        return expected;

        Vector3 Walk(Vector3 to) => journey?.Walk(to) ?? WalkArete(client, owner, navigation, position, to);

        QuestState State(string hash) => (QuestState)FixtureSql.Scalar(connection,
            $"SELECT State FROM characterquests WHERE CharacterId={owner} AND QuestId='{hash}'");
        long Progress() => FixtureSql.Scalar(connection,
            $"SELECT Progress FROM characterquests WHERE CharacterId={owner} AND QuestId='B18C'");
        long Stat(CharacterStat stat) => FixtureSql.Scalar(connection,
            $"SELECT StatValue FROM stats WHERE Type=50000 AND Instance={owner} AND StatId={(int)stat}");
    }

    static SimpleItemFullUpdateMessage FindAreteObject(ConnectedWireClient client, int template)
    {
        bool Matches(SimpleItemFullUpdateMessage message)
            => message.Stats.Any(stat => stat.Value1 == CharacterStat.ACGItemTemplateID && stat.Value2 == template);
        return client.Received.OfType<SimpleItemFullUpdateMessage>().LastOrDefault(Matches)
            ?? client.Wait<SimpleItemFullUpdateMessage>(Matches, trace: false);
    }

    static float DistanceSquared(Vector3 left, Vector3 right)
        => (left.X - right.X) * (left.X - right.X) + (left.Y - right.Y) * (left.Y - right.Y)
            + (left.Z - right.Z) * (left.Z - right.Z);
}
