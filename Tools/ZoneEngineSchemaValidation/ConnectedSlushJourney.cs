using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using ZoneEngine_New.Core.Quests;

static partial class ConnectedAcceptanceSmoke
{
    sealed partial class WorkshopPlayer
    {
        // Independent itinerary keyed by the client 304350/351 placement order. The client
        // character can cross short room seams between disconnected Navmesh.dat islands.
        void Seam(Vector3 left, Vector3 right)
        {
            Walk(left, 0.6f);
            Observe(0.4);
            Require(DistanceSquared(position, right) < 25, "slush-invalid-seam");
            Step(right);
            Observe(0.5);
        }

        internal void SlushFirstSection(WorkshopPlayer? outsider = null, bool replay = false)
        {
            if (!replay)
            {
                SlushFight(5, "S7DB", new(204, 6, 72));
                SlushFight(4, "S7DO", new(199, 6, 87));
            }
            Seam(new(201, 6.07f, 91), new(202, 6.08f, 93.6f));
            if (replay)
            {
                Walk(new(225, 6.32f, 177), 2f);
                Observe(0.5);
                Require(Visible("Lethargic Spinetooth") == null && SlushProgress == slushCheckpoint,
                    "slush-first-boss-returned");
                Console.WriteLine($"SLUSH_PERSISTENCE=PASS PROGRESS={slushCheckpoint} REPLAY=PORTAL_ONLY");
                return;
            }
            SlushFight(6, "S7DB", new(212, 6, 96));
            SlushFight(1, "S7DO", new(222, 6, 102));
            var north = new Vector3(221, 6.07f, 93.6f);
            var south = new Vector3(220, 6.07f, 92);
            Seam(north, south);
            SlushFight(13, "S7ME", new(225, 6, 90));
            Seam(south, north);
            SlushFight(7, "S7DB", new(230, 6, 123));
            SlushFight(15, "S7GS", new(216, 5, 142));
            SlushFight(14, "S7GS", new(234, 5, 141));
            SlushFight(18, "S7LS", new(225, 6.32f, 177), outsider);
            slushCheckpoint = SlushProgress;
            Require(Active(Dig) && (slushCheckpoint & (1 << 18)) != 0, "slush-spinetooth-progress");
            Console.WriteLine($"SLUSH_FIRST=PASS PROGRESS={slushCheckpoint}");
        }

        internal void SlushFinish()
        {
            SlushPortal(304343, new(226, 7, 218));
            SlushFight(20, "S7IS", new(224, 6, 255));
            SlushFight(19, "S7IS", new(233, 6, 244));
            SlushFight(11, "S7ME", new(255, 6, 246));
            Seam(new(262, 6.07f, 256.93f), new(265.9f, 6.19f, 257.07f));
            SlushFight(10, "S7ME", new(286, 14, 255));
            SlushFight(21, "S7IS", new(285, 21, 273));
            SlushFight(17, "S7IG", new(284, 23.4f, 302));
            Require(Active(Dig) && (SlushProgress & (1 << 17)) != 0, "slush-golem-progress");
            SlushPortal(304344, new(127, 7, 106));
            SlushFight(2, "S7DO", new(130.6f, 6.53f, 114.37f));
            SlushFight(16, "S7GS", new(127, 7, 142));
            SlushFight(8, "S7DB", new(113, 6, 148));
            SlushFight(12, "S7ME", new(137, 6, 149));
            Seam(new(126.9f, 6.28f, 162), new(127, 6.67f, 165));
            SlushFight(3, "S7DO", new(140, 7, 170));
            // Pull along the south wall. Cutting through the middle to chase the second
            // guard wakes the commander and adds the whole room's hazards to the pull.
            Walk(new(127, 6.67f, 165), 1);
            Walk(new(113, 6.85f, 169), 1);
            Observe(5);
            SlushFight(9, "S7DB", new(110, 8, 186));
            Require(SlushProgress == (1 << 22) - 2, "slush-incomplete-population-" + SlushProgress);
            Walk(new(113, 6.85f, 169), 1);
            // Recover between the three blast lanes before engaging the commander.
            Walk(new(121, 6.88f, 169), 1);
            if (SlushHeal(guest.Level) is > 0)
            {
                wire.Send(new CharacterActionMessage { Identity = Actor, Target = Actor,
                    Action = CharacterActionType.CastNano, Parameter2 = SlushHeal(guest.Level) }, OwnerId);
                Observe(2.5);
            }
            SlushFight(0, "S7AD", new(127, 8.02f, 183));
            Require(Stored(Dig) == (int)QuestState.Completed && SlushProgress == 1 << 22, "slush-final-progress");
            Require(Active(DigCooldown) && !Active(Dig), "slush-cooldown-before-exit");
            digCompleted = Stored(Dig, "UpdatedAtUtcTicks");
            digCooldownStarted = Stored(DigCooldown, "AssignedAtUtcTicks");
            SlushPortal(304345, new(418, 15, 2225));
            Require(Active(DigCooldown) && Stored(DigCooldown, "AssignedAtUtcTicks") == digCooldownStarted,
                "slush-cooldown-changed-on-exit");
            CheckSlushGoods();
            Logout();
            CheckSlushGoods();
            Console.WriteLine($"SLUSH_JOURNEY=PASS LEVEL={guest.Level} KILLS=22 BOSSES=3 REWARDS={claimed.Count} EXIT={Shores}");
        }

        void SlushPortal(int template, Vector3 landing)
        {
            var vortex = Station(template);
            stageLevel = (int)Math.Round(PlayerLevel() * 1.05, MidpointRounding.AwayFromZero);
            SendChestUse(wire, vortex.Identity, OwnerId);
            if (template == 304345)
                Follow(wire.Wait<ZoneRedirectionMessage>(trace: false), Shores);
            else
                position = wire.Wait<N3TeleportMessage>(m => m.Identity == Actor, trace: false).Destination;
            Require(DistanceSquared(position, landing) < 9, $"slush-wrong-landing-{template} at={position.X},{position.Y},{position.Z}");
            Console.WriteLine($"SLUSH_PORTAL={template} LEVEL={guest.Level} AT={position.X:F1},{position.Y:F1},{position.Z:F1}");
        }

        SimpleCharFullUpdateMessage SlushTarget(int slot, string hash, Vector3 site)
        {
            Require(data.TryResolveMobTemplate(hash, stageLevel, out var template), "slush-template-" + hash);
            if (slot == 0)
            {
                Walk(new(121, 7.6f, 179), 1);
                Observe(2);
            }
            else if (DistanceSquared(position, site) > 15 * 15 && (slot != 9 || Visible(template.Name) == null)) Walk(site, 10);
            var first = Npc(template.Name);
            var npc = wire.Received.OfType<SimpleCharFullUpdateMessage>().Where(m => m.Name.TrimEnd('\0') == template.Name)
                .DistinctBy(m => m.Identity).Where(m => !Gone(m.Identity))
                .MinBy(m => DistanceSquared(m.Coordinates, site)) ?? first;
            Require(npc.Level == stageLevel && npc.Health > 0, $"slush-actor-{hash} level={npc.Level}/{stageLevel} health={npc.Health}");
            if (stageLevel == 231)
                Require(npc.Health == template.Stats[(int)CharacterStat.MaxHealth], "slush-captured-hp-" + hash);
            return npc;
        }

        void SlushFight(int slot, string hash, Vector3 site, WorkshopPlayer? outsider = null)
        {
            Console.WriteLine($"SLUSH_START={hash} SLOT={slot} AT={position.X:F2},{position.Y:F2},{position.Z:F2}");
            int mark = wire.Received.Count;
            var target = SlushTarget(slot, hash, site);
            bool boss = slot is 18 or 17 or 0;
            if (boss)
                Require(Objects(304343 + (slot == 18 ? 0 : slot == 17 ? 1 : 2)).Length == 0, "slush-early-portal");
            if (slot == 9 && DistanceSquared(position, Location(target)) > 5 * 5)
            {
                Walk(new(110, 7.5f, 177), 1);
                Observe(4);
            }
            if (slot != 0)
                Walk(Location(target), 1.8f);
            Observe(0.3);
            if (boss && guest.Level == 100) SlushHazards(target, slot, mark);
            // After a pull the server places us at the boss. The last path packet may
            // still describe its previous position. Don't walk back into the blast lane.
            if (slot == 0 && DistanceSquared(position, Location(target)) > 4 * 4)
                Observe(1.5);
            var landing = wire.Received.Skip(mark).OfType<N3TeleportMessage>().LastOrDefault(m => m.Identity == Actor);
            if (slot == 0 && landing != null)
                position = landing.Destination;
            else if (DistanceSquared(position, Location(target)) > 4 * 4)
                Walk(Location(target), 1.8f);
            Require(!wire.Received.Skip(mark).OfType<CharacterActionMessage>()
                .Any(m => m.Identity == Actor && m.Action == CharacterActionType.Death), $"slush-died-approaching-{slot}");
            Console.WriteLine($"SLUSH_ATTACK={target.Name.TrimEnd('\0')} SLOT={slot} LEVEL={target.Level} HP={target.Health} " +
                $"AT={position.X:F1},{position.Y:F1},{position.Z:F1} TARGET={Location(target).X:F1},{Location(target).Y:F1},{Location(target).Z:F1}");
            AttackDreadlochNpc(wire, OwnerId, target.Identity);
            if (boss && guest.Level >= 25)
            {
                void Strike(CharacterStat skill) => wire.Send(new CharSecSpecAttackMessage
                    { Identity = Actor, Target = target.Identity, Stat = (int)skill }, OwnerId);
                Strike(CharacterStat.Brawl);
                if (slot == 0) Strike(CharacterStat.Dimach);
            }
            int heal = boss ? SlushHeal(guest.Level) : 0;
            WaitForDeath(target, resumeAfterStun: slot is 0 or 3 or 9 ? 128221 : 0, selfHeal: heal);
            if (heal != 0)
            {
                int casts = wire.Received.Skip(mark).OfType<CastNanoSpellMessage>()
                    .Count(m => m.NanoId == heal && m.Target == Actor && m.Caster == Actor);
                Console.WriteLine($"SLUSH_MEDICINE={heal} SLOT={slot} CAST_MESSAGES={casts}");
            }
            Observe(0.4);
            if (slot == 0)
            {
                Until(() => Stored(Dig) == (int)QuestState.Completed, "slush-final-completion");
                Window("Slush to Slush - Cooldown", 1200);
            }
            else Until(() => (SlushProgress & (1 << slot)) != 0, $"slush-kill-{slot}-progress-{SlushProgress}");
            if (boss)
            {
                var corpse = wire.Received.OfType<ConnectedCorpseObservation>().LastOrDefault(m => m.DeadNpc == target.Identity)
                    ?? wire.Wait<ConnectedCorpseObservation>(m => m.DeadNpc == target.Identity, trace: false);
                CheckSlushHazardCleanup(slot, mark);
                outsider?.SlushRejectCorpse(corpse.Identity);
                SlushClaim(corpse);
            }
            Recover();
            Console.WriteLine($"SLUSH_DEFEATED={hash} SLOT={slot} PROGRESS={SlushProgress}");
        }
    }
}
