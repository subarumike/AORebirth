using AORebirth.Interfaces.Persistence.Missions;
using AORebirth.World.Pathfinding;
using MySqlConnector;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Quests;

static partial class ConnectedAcceptanceSmoke
{
    sealed record AreteMarcusState(int Handoff, long Cash, long Experience, long Level, int Playfield, Vector3 Position);

    static AreteMarcusState ReadMarcusState(MySqlConnection connection, MySqlInventoryRepository inventory, int owner)
    {
        int handoff = inventory.GetCarriedItems(owner).Single(item => item.LowId == 296569).InstanceId;
        long cash = Stat(CharacterStat.Cash);
        long xp = Stat(CharacterStat.XP);
        long level = Stat(CharacterStat.Level);
        using var command = new MySqlCommand("SELECT Playfield,X,Y,Z FROM characters WHERE Id=@owner", connection);
        command.Parameters.AddWithValue("@owner", owner);
        using var row = command.ExecuteReader();
        Require(row.Read(), "arete-marcus-reward-character-position");
        return new AreteMarcusState(handoff, cash, xp, level, row.GetInt32(0),
            new Vector3(row.GetFloat(1), row.GetFloat(2), row.GetFloat(3)));

        long Stat(CharacterStat stat) => FixtureSql.Scalar(connection,
            $"SELECT StatValue FROM stats WHERE Type=50000 AND Instance={owner} AND StatId={(int)stat}");
    }

    static void VerifyConnectedMarcusRewardReconnect(ConnectedWireClient first, AreteCharacter player,
        DisposableSchemaDatabase fixture, string password, NavMeshPathfinder navigation,
        MySqlConnection connection, MySqlInventoryRepository inventory, string gameDataRoot)
    {
        first.ReceiveWhileMoving();
        var initial = new ConnectedAreteJourney(first, player, navigation, connection, inventory, gameDataRoot);
        initial.VerifyMarcusRewardReconnect(Reconnect);

        ConnectedWireClient Reconnect()
        {
            var ticket = Authorize(fixture, password, player.Account, player.Id, awaitLoginOnlineClear: false);
            var wire = EnterChestTicket(ticket, fixture.ZonePort, observeCorpsePrefixes: true);
            wire.ReceiveWhileMoving();
            return wire;
        }
    }

    sealed partial class ConnectedAreteJourney
    {
        public void VerifyMarcusRewardReconnect(Func<ConnectedWireClient> reconnect)
        {
            ReachMarcusTurnIn();
            long cash = Stat(CharacterStat.Cash);
            long xp = Stat(CharacterStat.XP);
            int suppressant = inventory.GetCarriedItems(Owner).Single(item => item.LowId == 296780).InstanceId;
            Identity marcus = StageMarcusOffer();
            Until(() => inventory.GetCarriedItems(Owner).Any(item => item.InstanceId == suppressant
                && item.ContainerType == (int)IdentityType.OverflowWindow), "arete-marcus-suppressant-offer-parked");
            client.Dispose();

            using var afterOffer = reconnect();
            var retry = new ConnectedAreteJourney(afterOffer, player, navigation, connection, inventory, gameDataRoot);
            RequireJournal(afterOffer, "Return to Marcus");
            VerifyUnpaid();
            retry.FinishTrade(marcus); // A finish for the abandoned window must have no effect.
            marcus = retry.StageMarcusOffer();
            retry.FinishTrade(marcus);
            afterOffer.Dispose();

            using var afterAccept = reconnect();
            var restored = new ConnectedAreteJourney(afterAccept, player, navigation, connection, inventory, gameDataRoot);
            restored.FinishTrade(marcus); // A finish is valid only for a current offer.
            bool submitted = State("B196") == QuestState.Completed || RewardRows() > 0;
            if (!submitted)
            {
                RequireJournal(afterAccept, "Return to Marcus");
                VerifyUnpaid();
                marcus = restored.StageMarcusOffer();
                restored.FinishTrade(marcus);
            }

            restored.Active("B197", "Talk to Flint Novak");
            long rewardedXp = Stat(CharacterStat.XP);
            Require(rewardedXp > xp, "arete-marcus-interrupted-xp");
            restored.FinishTrade(marcus);
            ChestLogout(afterAccept, connection, Owner);
            VerifyPaid(rewardedXp);
            Console.WriteLine($"CONNECTED_ARETE_MARCUS_REWARD_RECONNECT=PASS PROFESSION={player.Profession} "
                + $"STAGED_RETURN=PASS ACCEPT={(submitted ? "COMMITTED" : "RETRIED")} CASH=1080 XP={rewardedXp - xp} "
                + "SUPPRESSANT=CONSUMED HANDOFF=1 LEDGER=1");

            void VerifyUnpaid()
            {
                Require(State("B196") == QuestState.Active && Stat(CharacterStat.Cash) == cash && Stat(CharacterStat.XP) == xp
                    && Held(296569) == 0 && RewardRows() == 0
                    && inventory.GetCarriedItems(Owner).Any(item => item.LowId == 296780 && item.InstanceId == suppressant
                        && item.ContainerType == (int)IdentityType.Inventory),
                    "arete-marcus-abandoned-offer-must-restore-original-inventory-and-stats");
            }

            void VerifyPaid(long exactXp)
            {
                Require(State("B196") == QuestState.Completed && State("B197") == QuestState.Active
                    && Stat(CharacterStat.Cash) == cash + 1080 && Stat(CharacterStat.XP) == exactXp
                    && Held(296780) == 0 && Held(296569) == 1 && RewardRows() == 1
                    && RewardRows(MissionRewardStatus.Applied) == 1, "arete-marcus-interrupted-reward-exactly-once");
            }

            long RewardRows(MissionRewardStatus? status = null)
            {
                string filter = status.HasValue ? $" AND Status={(int)status.Value}" : "";
                return FixtureSql.Scalar(connection, "SELECT COUNT(*) FROM missionrewardledger "
                    + $"WHERE CharacterId={Owner} AND QuestId='B196' AND RewardType='CharacterQuestCompletion'{filter}");
            }
        }

        Identity StageMarcusOffer()
        {
            var npc = Open("Marcus Stone", "MUSN");
            Answer(npc, "Thanks.");
            StageTrade(npc, 296780);
            return npc;
        }
    }
}
