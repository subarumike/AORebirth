using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using ZoneEngine_New.Core.Quests;

static partial class ConnectedAcceptanceSmoke
{
    sealed partial class WorkshopPlayer
    {
        int Gifts => inventory.LoadCarriedItems(OwnerId).Where(item => item.LowId == WrappedGift).Sum(item => item.StackCount);

        void Window(string name, int seconds)
        {
            bool Has(QuestFullUpdateMessage journal) => journal.Quests.Any(q => q.ShortInfo.StartsWith(name, StringComparison.Ordinal));
            var update = wire.Received.OfType<QuestFullUpdateMessage>().LastOrDefault(Has)
                ?? wire.Wait<QuestFullUpdateMessage>(Has, trace: false);
            var task = update.Quests.Single(q => q.ShortInfo.StartsWith(name, StringComparison.Ordinal));
            // Journal action expiry is encoded as a fixed four-byte, big-endian Unix timestamp.
            long expiry = task.QuestActions.First().UnknownHash1.Aggregate(0L, (value, ch) => value * 256 + ch);
            long remaining = expiry - DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Require(remaining >= seconds - 30 && remaining <= seconds + 5, $"workshop-window-{name}-{remaining}");
            Console.WriteLine($"WORKSHOP_WINDOW={name} REMAINING={remaining}");
        }

        internal void ReturnAndClaim()
        {
            var npc = ApproachContact();
            OpenAreteDialogue(wire, OwnerId, npc);
            var options = wire.Wait<KnuBotAnswerListMessage>(m => m.Target == npc && m.DialogOptions.Any(
                option => option.Text.Contains("Wrapped Gift", StringComparison.OrdinalIgnoreCase)), trace: false).DialogOptions;
            int answer = Array.FindIndex(options, option => option.Text.Contains("Wrapped Gift", StringComparison.OrdinalIgnoreCase));
            var turnIn = new KnuBotAnswerMessage { Identity = Actor, Target = npc, Answer = answer };
            wire.Send(turnIn, OwnerId);
            wire.Send(turnIn, OwnerId);
            wire.Send(new KnuBotCloseChatWindowMessage { Identity = Actor, Target = npc }, OwnerId);
            if (Count(43384) == 30)
            {
                Until(() => Progress >= 31 && Progress == Stored("8HQ8", "RequiredCount"), "workshop-full-pending");
                Require(Active("8HQ8") && !Active("15UR") && Gifts == 0 && Count(43384) == 30, "workshop-full-claim-atomic");
                FreeSlot();
                Require(Gifts == 0 && Count(294023) == 0, "workshop-partial-capacity");
                FreeSlot();
                Console.WriteLine("WORKSHOP_FULL_REWARD=PENDING");
            }
            Until(() => Stored("8HQ8") == (int)QuestState.Completed && Active("15UR") && Gifts == 1, "workshop-claim");
            Window("Defeat the Alien Commander", 3600);
            if (guest.Room == "Package Sorting Room")
                Require(Count(294023) == 1 && !Active("W6ST"), "workshop-crystal-and-timer");
            if (guest.Room == "Snowball Throwing Gallery")
                Require(!Active("W6GT"), "workshop-gallery-timer");
            retainedReward = inventory.LoadCarriedItems(OwnerId).Single(row => row.LowId == WrappedGift && row.Quality == 1).InstanceId;
            Lift("Express Elevator", "Navigation Room", new Vector3(198.65f, 1.02f, 28));
            Require(Gifts == 1, "workshop-duplicate-claim");
            Console.WriteLine($"WORKSHOP_CLAIM={guest.Room} PLAYER={OwnerId} REWARD={retainedReward} EXACTLY_ONCE=YES");
        }

        void CheckReward()
        {
            Require(inventory.LoadCarriedItems(OwnerId).Count(row => row.InstanceId == retainedReward && row.LowId == WrappedGift) == 1,
                "workshop-original-reward");
        }

        void ExitAndCheck(bool defeated)
        {
            Follow(wire.Wait<ZoneRedirectionMessage>(trace: false), Meetmedere);
            Window("Santa Leet\u0027s Workshop Cleanup", 600);
            Require(Active("5YOV") && Active("15UR") == !defeated, "workshop-exit-window");
            CheckReward();
            Logout();
            Console.WriteLine($"WORKSHOP_EXIT={OwnerId} BOSS={defeated} CLEANUP=ACTIVE");
        }

        internal void Leave()
        {
            Walk(Exit, 1f);
            ExitAndCheck(defeated: false);
        }

        internal void Resume()
        {
            Require(Active("15UR") && Stored("8HQ8") == (int)QuestState.Completed, "workshop-resume-assignment");
            CheckReward();
            Enter();
            CheckReward();
            Require(Gifts == 1, "workshop-resume-duplicate");
            Console.WriteLine($"WORKSHOP_RESUME={OwnerId} ELIGIBLE=YES");
        }

        internal void Shutdown()
        {
            Follow(wire.Wait<ZoneRedirectionMessage>(trace: false), Meetmedere);
            CheckReward();
            Logout();
            Approach();
            Observe(3);
            Require(!wire.Received.OfType<ZoneRedirectionMessage>().Any(), "workshop-inactive-reentry");
            CheckReward();
            Logout();
            Console.WriteLine("WORKSHOP_SHUTDOWN=EVACUATED REENTRY=DENIED REWARD=PRESERVED");
        }

        internal void Boss()
        {
            const string name = "Fleet Commander - Grin'Cha";
            const string add = "Heavily Wrapped Alien Infested Gift";
            Lift("Master Elevator", "Transportation Room", new Vector3(161, 2, 24));
            Step(new Vector3(161, 1.27f, 27));
            Observe(0.7);
            var boss = Npc(name);
            Require(boss.Level == guest.Level && boss.Health > 0, $"workshop-boss-level-{boss.Level}");
            var corners = Objects(294103, 294104, 294105);
            Require(corners.Length == 4, "workshop-corners-" + corners.Length);
            foreach (var present in corners)
            {
                Walk(present.Coordinate, 2.7f);
                SendChestUse(wire, present.Identity, OwnerId);
                var ack = wire.Wait<GenericCmdMessage>(m => m.Action == GenericCmdAction.Use && m.Target.Contains(present.Identity), trace: false);
                Require(ack.Temp1 == 1, "workshop-present-use-" + present.Identity);
            }
            Console.WriteLine($"WORKSHOP_PRESENTS=4/4 BOSS_LEVEL={boss.Level} HEALTH={boss.Health}");
            Defeat(boss);
            var corpse = wire.Received.OfType<ConnectedCorpseObservation>().LastOrDefault(m => m.DeadNpc == boss.Identity)
                ?? wire.Wait<ConnectedCorpseObservation>(m => m.DeadNpc == boss.Identity, trace: false);
            Until(() => Stored("15UR") == (int)QuestState.Completed && Gifts == 1, "workshop-boss-completed");
            var survivors = wire.Received.OfType<SimpleCharFullUpdateMessage>().Where(m => m.Name.TrimEnd('\0') == add)
                .DistinctBy(m => m.Identity).Where(m => !Gone(m.Identity)).ToArray();
            Require(survivors.Length > 0, "workshop-no-surviving-adds");
            foreach (var survivor in survivors) Defeat(survivor);
            Console.WriteLine($"WORKSHOP_BOSS_DEAD=YES SURVIVING_ADDS={survivors.Length} REWARDS=1");
            Walk(corpse.Position);
            SendChestUse(wire, corpse.Identity, OwnerId);
            var opened = wire.Wait<InventoryUpdateMessage>(m => m.BagIdentity == corpse.Identity, trace: false);
            var loot = opened.Entries.ToArray();
            Require(loot.Count(i => i.LowId is 294055 or 294061) == 1
                && loot.Count(i => i.LowId is >= 274209 and <= 274213) == 5, "workshop-corpse-loot");
            var expected = loot.GroupBy(drop => drop.LowId).ToDictionary(group => group.Key,
                group => Count(group.Key) + group.Count());
            for (int i = 0; i < loot.Length; i++)
            {
                int slot = 84 + i;
                var source = new Identity { Type = IdentityType.Backpack, Instance = opened.SlotnumberInMainInventory << 16 | loot[i].Slotnumber };
                var take = new ClientMoveItemToInventoryMessage { Identity = Actor, SourceContainer = source, TargetPlacement = slot };
                wire.Send(take, OwnerId);
                wire.Wait<ContainerAddItemMessage>(m => m.SourceContainer == source && m.TargetPlacement == slot, trace: false);
                wire.Send(take, OwnerId);
            }
            SendChestUse(wire, corpse.Identity, OwnerId);
            Until(() => expected.All(pair => Count(pair.Key) == pair.Value), "workshop-corpse-take-once");
            Console.WriteLine($"WORKSHOP_CORPSE={loot[0].LowId}/{loot[1].LowId} EXACTLY_ONCE=YES");
            var santa = Npc("Santa Leet");
            Walk(new Vector3(161, 1.27f, 27), 0.45f);
            Require(DistanceSquared(position, Location(santa)) < 25, "workshop-santa-dialogue-range");
            Talk(santa.Identity, "leave");
            ExitAndCheck(defeated: true);
            Require(expected.All(pair => Count(pair.Key) == pair.Value) && Gifts == 1, "workshop-exit-retained-loot");
        }
    }
}
