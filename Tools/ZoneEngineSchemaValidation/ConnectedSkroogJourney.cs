using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using ZoneEngine_New.Core.Quests;

static partial class ConnectedAcceptanceSmoke
{
    sealed partial class WorkshopPlayer
    {
        // Independent route through the native rooms. Only the owner uses these elevators.
        internal void ClearDoor() => ShipDefeat(6, "S8HG", new(17, 1.14f, 38));

        internal void ShipEntryway(WorkshopPlayer? outsider = null, bool resume = false)
        {
            if (!resume)
            {
                ClearDoor();
                ShipDefeat(2, "S8SP", new(17, 1.14f, 78));
                ShipDefeat(11, "S8HG", new(44, 1.14f, 59));
                ShipDefeat(13, "S8CO", new(52, 1.14f, 79));
                ShipDefeat(10, "S8HG", new(59, 1.14f, 98));
                ShipDefeat(5, "S8SP", new(47, 1.14f, 118));
                ShipDefeat(18, "S8SL", new(130, 5.59f, 70));
                ShipDefeat(16, "S8GE", new(143, 5.59f, 79), outsider);
                ShipDefeat(19, "S8DE", new(138, 5.59f, 76));
                shipCheckpoint = ShipProgress;
                Require(Active(ShipTask) && (shipCheckpoint & (1 << 16)) != 0, "skroog-general-progress");
            }
            else
            {
                Walk(new(143, 5.59f, 79), 3);
                Observe(0.6);
                Require(Visible("General - Marl'Sinuh") == null && Visible("Decoy - Marl'Sinuh") == null
                    && ShipProgress == shipCheckpoint, "skroog-general-respawn");
            }
            Require(Objects(304811).Length == 1 && (ShipProgress & (1 << 19)) != 0, "skroog-general-portal-and-decoy");
            Console.WriteLine($"SKROOG_ENTRYWAY=PASS PROGRESS={ShipProgress} RESUMED={resume}");
        }

        internal void ShipFinish()
        {
            ShipElevator(304811, new(192, 14, 112));
            ShipDefeat(12, "S8CO", new(192, 9.08f, 78));
            ShipDefeat(3, "S8SP", new(232, 0.2f, 67));
            ShipDefeat(1, "S8SP", new(232, 0.2f, 36));
            Require(Objects(304812).Length == 1 && (ShipProgress & (1 << 8)) == 0, "skroog-static-lift");
            ShipDefeat(8, "S8HG", new(212, 0.2f, 26));
            ShipElevator(304812, new(273, 25, 87));
            ShipDefeat(14, "S8CO", new(294, 23.7f, 99));
            ShipDefeat(7, "S8HG", new(313, 19.25f, 89));
            ShipDefeat(4, "S8SP", new(312, 5.91f, 96));
            ShipDefeat(15, "S8CO", new(303, 1.47f, 60));
            ShipDefeat(17, "S8SE", new(302, 1.47f, 16));
            Require(Active(ShipTask) && !Active(ShipWait), "skroog-premature-completion");
            ShipElevator(304813, new(355, 23, 86));
            ShipDefeat(0, "S8FA", new(355, 21.46f, 44));
            Window("Skroog'd cooldown", 1200);
            shipCompleted = Stored(ShipTask, "UpdatedAtUtcTicks");
            shipCooldownStarted = Stored(ShipWait, "AssignedAtUtcTicks");
            Require(shipCompleted > 0 && shipCooldownStarted > 0 && ShipProgress == 1 << 20, "skroog-terminal-progress");
            ShipElevator(304814, new(838, 1, 1523));
            Logout();
            Require(Stored(ShipTask) == (int)QuestState.Completed && Active(ShipWait), "skroog-exit-journal");
            long kills = ShipStat(CharacterStat.InvadersKilled) - shipStartKills;
            long alienXp = ShipStat(CharacterStat.AlienXP);
            long alienLevel = ShipStat(CharacterStat.AlienLevel);
            Require(kills == 13 && (alienLevel > shipStartAiLevel || alienLevel == shipStartAiLevel && alienXp > shipStartAxp), $"skroog-invasion-{kills}-{alienXp}-{alienLevel}");
            CheckSlushGoods();
            Console.WriteLine($"SKROOG_JOURNEY=PASS LEVEL={guest.Level} KILLS={kills} AXP={alienXp} AI_LEVEL={alienLevel} " +
                $"BOSSES=3 REWARDS={claimed.Count} EXIT={Holes}");
        }

        void ShipElevator(int item, Vector3 target)
        {
            if (item == 304812)
                Walk(new(203, 0.2f, 17), 3);
            if (item == 304814 && Objects(item).SingleOrDefault() is { } exit && DistanceSquared(position, exit.Coordinate) > 9)
                ShipWalkStraight(exit.Coordinate);
            var portal = Station(item);
            if (item == 304814)
                Require(Math.Abs(portal.Coordinate.Y - 21.445f) < 0.1f, "skroog-exit-elevation");
            SendChestUse(wire, portal.Identity, OwnerId);
            if (item == 304814)
                Follow(wire.Wait<ZoneRedirectionMessage>(trace: false), Holes);
            else
                position = wire.Wait<N3TeleportMessage>(m => m.Identity == Actor, trace: false).Destination;
            Require(DistanceSquared(position, target) < 9, $"skroog-landing-{item}-{position.X}/{position.Y}/{position.Z}");
            Observe(0.7);
            Console.WriteLine($"SKROOG_ELEVATOR={item} AT={position.X:F1},{position.Y:F1},{position.Z:F1}");
        }

        void ShipDefeat(int slot, string hash, Vector3 site, WorkshopPlayer? outsider = null)
        {
            Console.WriteLine($"SKROOG_APPROACH={slot} FROM={position.X:F1},{position.Y:F1},{position.Z:F1}");
            bool boss = slot is 0 or 16 or 17;
            int level = (int)Math.Round(PlayerLevel() * (228d / 220), MidpointRounding.AwayFromZero);
            Require(data.TryResolveMobTemplate(hash, level, out var template), "skroog-template-" + hash);
            if (slot == 0)
            {
                // The last aisle is level. Its packed navigation tile is on a different vertical layer.
                ShipWalkStraight(new(355, 21.46f, 48));
            }
            else if (DistanceSquared(position, site) > 14 * 14)
                Walk(site, 8);
            var first = Npc(template.Name);
            var target = wire.Received.OfType<SimpleCharFullUpdateMessage>().Where(m => m.Name.TrimEnd('\0') == template.Name)
                .Reverse().DistinctBy(m => m.Identity).Where(m => !Gone(m.Identity))
                .MinBy(m => DistanceSquared(m.Coordinates, site)) ?? first;
            Require(target.Health > 0 && (slot == 18 || Math.Abs(target.Level - level) <= 2),
                $"skroog-target-{slot}-{target.Level}/{level}");
            if (boss)
                Require(Objects(slot == 16 ? 304811 : slot == 17 ? 304813 : 304814).Length == 0, "skroog-premature-lift");
            if (slot == 0)
            {
                Require(Math.Abs(target.Coordinates.Y - 21.455f) < 0.1f, $"skroog-admiral-elevation-{target.Coordinates.Y}");
                ShipWalkStraight(Location(target));
            }
            else
                Walk(Location(target), 2);
            Observe(0.3);
            Console.WriteLine($"SKROOG_ATTACK={hash} LEVEL={target.Level} HP={target.Health} SITE={position.X:F1}/{position.Y:F1}/{position.Z:F1}");
            AttackDreadlochNpc(wire, OwnerId, target.Identity);
            if (boss)
            {
                void Strike(CharacterStat skill) => wire.Send(new CharSecSpecAttackMessage
                    { Identity = Actor, Target = target.Identity, Stat = (int)skill }, OwnerId);
                Strike(CharacterStat.Brawl);
                if (slot == 0)
                    Strike(CharacterStat.Dimach);
            }
            WaitForDeath(target, resumeAfterStun: slot == 16 ? 128221 : 0, selfHeal: boss ? SlushHeal(guest.Level) : 0);
            Observe(0.4);
            if (slot == 0)
                Until(() => Stored(ShipTask) == (int)QuestState.Completed && Active(ShipWait), "skroog-missing-cooldown");
            else
                Until(() => (ShipProgress & (1 << slot)) != 0, $"skroog-kill-{slot}-{ShipProgress}");
            if (boss)
            {
                var corpse = wire.Received.OfType<ConnectedCorpseObservation>().LastOrDefault(m => m.DeadNpc == target.Identity)
                    ?? wire.Wait<ConnectedCorpseObservation>(m => m.DeadNpc == target.Identity, trace: false);
                if (outsider != null)
                {
                    int mark = outsider.wire.Received.Count;
                    SendChestUse(outsider.wire, corpse.Identity, outsider.OwnerId);
                    outsider.Observe(0.7);
                    Require(!outsider.wire.Received.Skip(mark).OfType<InventoryUpdateMessage>().Any(m => m.BagIdentity == corpse.Identity)
                        && outsider.ShipProgress == 0, "skroog-foreign-corpse");
                }
                ShipClaim(corpse, slot);
            }
            Recover();
            Console.WriteLine($"SKROOG_KILL={slot} PROGRESS={ShipProgress}");
        }

        void ShipClaim(ConnectedCorpseObservation corpse, int boss)
        {
            if (boss == 0)
                ShipWalkStraight(corpse.Position);
            else
                Walk(corpse.Position);
            SendChestUse(wire, corpse.Identity, OwnerId);
            var opened = wire.Wait<InventoryUpdateMessage>(m => m.BagIdentity == corpse.Identity, trace: false);
            bool Valid(int id) => id is 304818 or 304819 or 284690 or 304820 or 304821 or 259929 or 274174 or 259904 or 296544
                || boss == 16 && id == 294521 || boss == 17 && id is 205840 or 294040 or 304790
                || boss == 0 && id is 304788 or 274002 or 300837 or 304822;
            Require(opened.Entries.All(e => e.LowId == e.HighId && Valid(e.LowId) && e.Quality == (e.LowId == 304790 ? 100 : 1))
                && opened.Entries.Length >= (boss == 0 ? 5 : boss == 17 ? 2 : 1), "skroog-corpse-policy");
            foreach (var drop in opened.Entries)
            {
                int slot = 80 + claimed.Count;
                int before = Count(drop.LowId);
                var src = new Identity { Type = IdentityType.Backpack,
                    Instance = opened.SlotnumberInMainInventory << 16 | drop.Slotnumber };
                var take = new ClientMoveItemToInventoryMessage { Identity = Actor, SourceContainer = src, TargetPlacement = slot };
                wire.Send(take, OwnerId);
                if (before > 0 && drop.LowId is 284690 or 259929 or 259904 or 300837 or 304822)
                {
                    Observe(0.6);
                    Require(Count(drop.LowId) == before, "skroog-unique-duplicate-" + drop.LowId);
                    continue;
                }
                wire.Wait<ContainerAddItemMessage>(m => m.SourceContainer == src && m.TargetPlacement == slot, trace: false);
                wire.Send(take, OwnerId);
                Observe(0.3);
                Until(() => Count(drop.LowId) == before + 1, "skroog-duplicate-transfer-" + drop.LowId);
                var row = inventory.LoadCarriedItems(OwnerId).Single(item => item.ContainerPlacement == slot);
                claimed.Add((row.InstanceId, drop.LowId, drop.HighId, drop.Quality));
                CheckSlushGoods();
            }
            SendChestUse(wire, corpse.Identity, OwnerId);
            Console.WriteLine($"SKROOG_CORPSE={boss} CONTENTS={string.Join(',', opened.Entries.Select(e => e.LowId))} RETAINED={claimed.Count}");
        }
    }
}
