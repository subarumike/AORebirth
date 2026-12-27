using System.Diagnostics;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

static partial class ConnectedAcceptanceSmoke
{
    sealed partial class WorkshopPlayer
    {
        const string Cryo = "Frostburn";
        const string Ice = "Unnatural Ice";

        bool SlushCast(int mark, int id) => wire.Received.Skip(mark).OfType<CastNanoSpellMessage>()
            .Any(m => m.Target == Actor && m.NanoId == id);

        SimpleCharFullUpdateMessage[] SlushSignals(int mark, string name) => wire.Received.Skip(mark)
            .OfType<SimpleCharFullUpdateMessage>().Where(m => m.Name.TrimEnd('\0') == name).DistinctBy(m => m.Identity).ToArray();

        void SlushHazards(SimpleCharFullUpdateMessage target, int slot, int mark)
        {
            // The middle journey deliberately exposes the character to the first pulse and
            // then walks out of the damage area. Keep the boss alive while it repeats.
            if (slot == 0 && SlushSignals(mark, Ice).Length < 5 && DistanceSquared(position, Location(target)) > 16)
            {
                Walk(Location(target), 1.8f);
                Observe(0.5);
            }
            if (SlushSignals(mark, Cryo).Length + SlushSignals(mark, Ice).Length == 0)
            {
                AttackDreadlochNpc(wire, OwnerId, target.Identity);
                Observe(1.5);
            }
            wire.Send(new StopFightMessage { Identity = Actor }, OwnerId);
            if (slot == 0)
                Walk(new(121, 7.55f, 178), 0.8f);
            if (slot == 17)
            {
                // Native ice is grouped away from the boss. Stand on the southern patch.
                Walk(new(284, 22.02f, 294), 0.7f);
            }
            bool moved = false;
            int avoidance = -1;
            TimeSpan reachedSafety = default;
            var directions = new HashSet<string>();
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < TimeSpan.FromSeconds(72))
            {
                Observe(0.35);
                if (wire.Received.Skip(mark).OfType<CharacterActionMessage>()
                    .Any(m => m.Identity == Actor && m.Action == CharacterActionType.Death))
                    throw new FixtureFailure($"slush-died-during-hazards-{slot} elapsed={clock.Elapsed.TotalSeconds:F1} "
                        + $"pulls={wire.Received.Skip(mark).OfType<N3TeleportMessage>().Count(m => m.Identity == Actor)} "
                        + $"ice={SlushSignals(mark, Ice).Length} warnings={SlushSignals(mark, Cryo).Length}");
                var lines = SlushSignals(mark, Cryo);
                var ice = SlushSignals(mark, Ice);
                var current = lines.Where(n => !Gone(n.Identity)).Select(n => n.Coordinates).OrderBy(v => v.X).ToArray();
                if (current.Length >= 3)
                {
                    float dx = current[^1].X - current[0].X;
                    float dz = current.Max(v => v.Z) - current.Min(v => v.Z);
                    directions.Add(dx < 1 ? "V" : dz < 1 ? "H" : current[^1].Z > current[0].Z ? "D+" : "D-");
                }
                if (slot == 0)
                {
                    var warp = wire.Received.Skip(mark).OfType<N3TeleportMessage>().LastOrDefault(m => m.Identity == Actor);
                    if (warp == null && !moved && clock.Elapsed.TotalSeconds >= 5)
                    {
                        moved = true;
                        Walk(new(121, 6.88f, 169), 0.8f);
                        continue;
                    }
                    if (warp == null || !SlushCast(mark, 128221) || lines.Length < 23 || ice.Length < 5
                        || !wire.Received.Skip(mark).OfType<SimpleCharFullUpdateMessage>().Any(m =>
                            m.Name.TrimEnd('\0') == Cryo && m.Level == 300)) continue;
                    position = warp.Destination;
                    if (!wire.Received.Skip(mark).OfType<BuffMessage>().Any(m => m.Identity == Actor
                        && m.Action == 0 && m.NanoProgram.Instance == 128221)) continue;
                    int contacts = wire.Received.Skip(mark).OfType<SimpleItemFullUpdateMessage>().Where(m =>
                        m.Stats.Any(s => s.Value1 == CharacterStat.ACGItemTemplateID && s.Value2 == 304335))
                        .DistinctBy(m => m.Identity).Count();
                    Require(contacts > 0, "slush-missing-impact-objects");
                    Console.WriteLine($"SLUSH_WARP=YES STUN=128221 CRYO={lines.Length} ICE={ice.Length} CONTACTS={contacts}");
                    return;
                }
                int damage = slot == 18 ? 304324 : 304355;
                if (!SlushCast(mark, damage) || !wire.Received.Skip(mark).OfType<HealthDamageMessage>()
                    .Any(m => m.Identity == Actor && m.Unknown2 < 0)) continue;
                if (slot == 17 && (!SlushCast(mark, 304356) || ice.Length == 0)) continue;
                if (avoidance < 0)
                {
                    if (slot == 17)
                    {
                        if (!wire.Received.Skip(mark).OfType<BuffMessage>().Any(m => m.Identity == Actor
                            && m.Action == 0 && m.NanoProgram.Instance == 304356)) continue;
                        Walk(new(291, 22.25f, 292), 0.7f);
                    }
                    else Walk(new(229, 6.07f, 159), 0.7f);
                    // WalkArete sends movement while the receive queue fills. Separate any
                    // pulse crossed on the way out from damage received at the safe point.
                    Observe(0.6);
                    Require(!wire.Received.Skip(mark).OfType<N3TeleportMessage>().Any(m => m.Identity == Actor),
                        "slush-hazard-movement-corrected-" + slot);
                    reachedSafety = clock.Elapsed;
                    avoidance = wire.Received.Count;
                    if (Count(291043) > 0)
                    {
                        wire.Send(new LookAtMessage { Identity = Actor, Target = Actor }, OwnerId);
                        SendChestUse(wire, Item(291043), OwnerId);
                        nextStim = Environment.TickCount64 + 41000;
                    }
                    continue;
                }
                if (slot == 18 && directions.Count < 4 || slot == 17 && ice.Length < 4
                    || (clock.Elapsed - reachedSafety).TotalSeconds < 5) continue;
                Require(!SlushCast(avoidance, damage), $"slush-damage-outside-{slot}");
                Console.WriteLine($"SLUSH_HAZARDS={slot} LINES={string.Join("/", directions)} ICE={ice.Length} " +
                    $"DAMAGE={damage} AVOIDED=YES SLOW_EXPIRED={slot == 17}");
                return;
            }
            var ids = wire.Received.Skip(mark).OfType<CastNanoSpellMessage>().Where(m => m.Target == Actor).Select(m => m.NanoId);
            throw new FixtureFailure($"slush-hazard-timeout slot={slot} lines={string.Join("/", directions)} " +
                $"casts={string.Join(",", ids.Distinct())} cryo={SlushSignals(mark, Cryo).Length} ice={SlushSignals(mark, Ice).Length}");
        }

        void CheckSlushHazardCleanup(int slot, int mark)
        {
            Observe(0.7);
            var signals = SlushSignals(mark, Cryo).Concat(SlushSignals(mark, Ice)).Concat(SlushSignals(mark, "Frostfire")).ToArray();
            var deadline = Stopwatch.StartNew();
            while (signals.Any(n => !Gone(n.Identity)) && deadline.Elapsed < TimeSpan.FromSeconds(12))
                Observe(0.35);
            Require(!wire.Received.Skip(mark).OfType<CharacterActionMessage>()
                .Any(m => m.Identity == Actor && m.Action == CharacterActionType.Death), "slush-death-after-kill-" + slot);
            Require(signals.All(n => Gone(n.Identity)), $"slush-hazard-leak-{slot}");
            Console.WriteLine($"SLUSH_CLEANUP={slot} DESPAWNED={signals.Length}");
            var warp = wire.Received.Skip(mark).OfType<N3TeleportMessage>().LastOrDefault(m => m.Identity == Actor);
            if (slot == 0)
            {
                var pulls = wire.Received.Skip(mark).OfType<N3TeleportMessage>().Where(m => m.Identity == Actor).ToArray();
                int stuns = wire.Received.Skip(mark).OfType<CastNanoSpellMessage>().Count(m => m.Target == Actor && m.NanoId == 128221);
                var destinations = string.Join("/", pulls.Select(m => $"{m.Destination.X:F2},{m.Destination.Z:F2}"));
                // Root corrections for moves already on the wire use the very same N3 teleport.
                // An actual pull changes the landing and applies a stun, even if the actor never moves again.
                int landings = pulls.Select(m => (m.Destination.X, m.Destination.Y, m.Destination.Z)).Distinct().Count();
                Require(landings <= 1 && stuns == landings && (guest.Level != 100 || stuns == 1),
                    $"slush-repeated-pull-while-stationary stuns={stuns} positions={destinations}");
                Console.WriteLine($"SLUSH_PULLS={stuns} LANDINGS={landings} TELEPORT_PACKETS={pulls.Length} REPEATED_IN_PLACE=NO");
            }
            if (warp != null && slot == 0) position = warp.Destination;
        }
    }
}
