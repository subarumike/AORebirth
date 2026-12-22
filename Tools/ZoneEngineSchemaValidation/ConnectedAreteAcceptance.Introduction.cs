using System.Text.Json;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Quests;

static partial class ConnectedAcceptanceSmoke
{
    sealed partial class ConnectedAreteJourney
    {
        public void ThroughBill()
        {
            AcceptKneebreakerAssignment();
            PrepareKneebreakerFight(12f);
            Defeat(FindAreteActor(client, "Kneebreaker Alfonzo Rizzolo"));
            ReportKneebreakerKill();
        }

        public void PrepareStoryTeamSupport()
        {
            ReachLevelTwoOnTheDocks();
            Train((CharacterStat.Stamina, 12), (CharacterStat.BodyDevelopment, 13));
            FundAreteSavePoint();
            Console.WriteLine($"CONNECTED_ARETE_TEAM_SUPPORT_READY PROFESSION={player.Profession}");
        }

        public void AcceptKneebreakerAssignment(bool insureJunkyard = false)
        {
            ReachLevelTwoOnTheDocks();
            Train((CharacterStat.Stamina, 12), (CharacterStat.BodyDevelopment, 13));
            var save = insureJunkyard ? FundAreteSavePoint() : (Vector3?)null;
            RetryFromInsurance(save, () =>
            {
                Identity flint = Open("Flint Novak", "FLNV");
                Answer(flint, "Hi Flint", "hardware", "What is a", "What does this");
                Active("B19B", "Find a Bio Analyzing Computer");
                Close(flint);
                return true;
            }, () => Console.WriteLine($"CONNECTED_ARETE_FLINT_APPROACH_RECOVERY=PASS PROFESSION={player.Profession} XP={Stat(CharacterStat.XP)}"));

            Identity alex = DeliverFromJunkyard(save);
            Answer(alex, "bring you this");
            Trade(alex, decline: false, 156020);
            Answer(alex, "get it done");
            Active("B19D", "Surveillance Uplink");
            Close(alex);

            Walk(SpawnCoordinates("SRDO").Single(), 4f);
            var droid = FindAreteActor(client, "Surveillance Droid");
            client.Send(new LookAtMessage { Identity = Actor, Target = droid.Identity }, Owner);
            SendChestUse(client, Slot(295800), Owner);
            WaitActive("B19E");
            var plant = ApproachObject("PRHO");
            Until(() => Held(295801) == 1, "arete-live-surveillance-recording-award");
            Console.WriteLine($"CONNECTED_ARETE_ALEX_MONITOR=PASS PROFESSION={player.Profession} RECORDING=295801");
            UseOn(Slot(295801), plant);
            WaitActive("B19F");

            Identity bill = Open("ICC Immigration Officer Bill", "ICIM");
            Answer(bill, "Alex Gibbs");
            Trade(bill, decline: false, 295800);
            Answer(bill, "take care");
            Active("B1A0", "Kneecapping a Kneebreaker");
            Close(bill);
            Console.WriteLine($"CONNECTED_ARETE_BILL=PASS PROFESSION={player.Profession} ALFONZO_ASSIGNMENT=ACTIVE");
        }

        Identity DeliverFromJunkyard(Vector3? save)
        {
            RetryFromInsurance(save, () =>
            {
                Approach(SpawnCoordinates("FLNV").Single());
                RechargeBetweenFights();
                if (State("B19B") == QuestState.Active) CompleteJunkyardKills();
                Active("B19C", "Deliver the Bio Analyzing Computer");
                return true;
            }, () => Console.WriteLine($"CONNECTED_ARETE_JUNKYARD_RECOVERY=PASS PROFESSION={player.Profession} KILL_COUNT={JunkyardKills()}"));

            bool leavingJunkyard = true;
            return RetryFromInsurance(save, () =>
            {
                Until(() => Held(156020) == 1, "arete-live-flint-computer-award");
                if (leavingJunkyard)
                {
                    // The road connects the active junkyard to Alex through Bill's plaza.
                    Approach(SpawnCoordinates("FLNV").Single());
                    Walk(new Vector3(3609.1f, 52.3f, 786.8f));
                }
                else
                {
                    Approach(SpawnCoordinates("OFTP").Single());
                }
                Approach(SpawnCoordinates("ICIM").Single());
                return Open("Alex Gibbs", "ALGI");
            }, () =>
            {
                leavingJunkyard = false;
                Console.WriteLine($"CONNECTED_ARETE_COMPUTER_RECOVERY=PASS PROFESSION={player.Profession} COMPUTER_CARRIED={Held(156020)}");
            }, maxRecoveries: 2);
        }

        void CompleteJunkyardKills()
        {
            var defeated = client.Received.OfType<ConnectedCorpseObservation>().Select(corpse => corpse.DeadNpc).ToHashSet();
            var stalledFleas = new HashSet<Identity>();
            // Flint accepts ordinary Cleaning Robots from the eastern edge of the yard. Start there and
            // skip the longer fights in the western cluster. They are optional for this objective.
            var points = ReadJunkyardSpawns().Where(point => point.Name == "Cleaning Robot").ToList();
            Require(points.Count >= 7, "arete-ordinary-cleaning-robot-objective-anchors");
            int kill = checked((int)JunkyardKills()) + 1;
            Identity stalledRobot = Identity.None;
            while (kill <= 7 && points.Count > 0)
            {
                var site = points.MinBy(point => DistanceSquared(point.Position, Position));
                points.Remove(site);
                if (!TryApproachCombat(site.Position, Math.Max(8f, attackRange ??= StarterAttackRange())))
                    continue;
                ObserveIdle(TimeSpan.FromMilliseconds(500));
                int previousKills = kill - 1;
                var nearbyFleas = client.Received.OfType<SimpleCharFullUpdateMessage>()
                    .Where(npc => npc.Name == "Garbage Flea" && npc.Level <= 2 && npc.Health > npc.HealthDamage
                        && !defeated.Contains(npc.Identity) && !stalledFleas.Contains(npc.Identity)
                        && DistanceSquared(npc.Coordinates, Position) <= 17 * 17)
                    .DistinctBy(npc => npc.Identity).OrderBy(npc => DistanceSquared(npc.Coordinates, Position)).Take(3).ToArray();
                foreach (var flea in nearbyFleas)
                {
                    try
                    {
                        Defeat(flea);
                    }
                    catch (FixtureFailure failure) when (failure.Message.StartsWith("arete-combat-no-corpse ", StringComparison.Ordinal))
                    {
                        // Fleas are optional here. Continue to require each of the seven eligible robot kills.
                        stalledFleas.Add(flea.Identity);
                        client.Send(new StopFightMessage { Identity = Actor }, Owner);
                        Console.WriteLine($"CONNECTED_ARETE_FLINT_NONQUALIFYING_FIGHT_SKIPPED PROFESSION={player.Profession} TARGET={flea.Identity}");
                        continue;
                    }
                    defeated.Add(flea.Identity);
                    Require(JunkyardKills() == previousKills, "arete-flint-qualifying-counter-excludes-fleas");
                    Console.WriteLine($"CONNECTED_ARETE_FLINT_NONQUALIFYING_KILL=PASS PROFESSION={player.Profession} COUNT={previousKills}");
                }
                bool Matches(SimpleCharFullUpdateMessage npc)
                    => npc.Name == site.Name && npc.Identity != stalledRobot
                        && !defeated.Contains(npc.Identity) && npc.Health > npc.HealthDamage
                        && DistanceSquared(npc.Coordinates, site.Position) <= 7 * 7;
                var robot = client.Received.OfType<SimpleCharFullUpdateMessage>().Where(Matches)
                    .MinBy(npc => DistanceSquared(npc.Coordinates, site.Position));
                if (robot == null || !TryApproachCombat(robot.Coordinates, attackRange.Value)) continue;
                try
                {
                    Defeat(robot);
                }
                catch (FixtureFailure failure) when (stalledRobot == Identity.None
                    && failure.Message.StartsWith("arete-combat-no-corpse ", StringComparison.Ordinal))
                {
                    stalledRobot = robot.Identity;
                    client.Send(new StopFightMessage { Identity = Actor }, Owner);
                    Approach(SpawnCoordinates("FLNV").Single());
                    RechargeBetweenFights();
                    kill = checked((int)JunkyardKills()) + 1;
                    Console.WriteLine($"CONNECTED_ARETE_FLINT_FIGHT_RETRY PROFESSION={player.Profession} COUNT={kill - 1} TARGET={stalledRobot}");
                    continue;
                }
                defeated.Add(robot.Identity);
                int expected = kill;
                Until(() => JunkyardKills() == expected,
                    "arete-flint-qualifying-kill-count-" + expected);
                Console.WriteLine($"CONNECTED_ARETE_FLINT_KILL=PASS PROFESSION={player.Profession} COUNT={expected}");
                kill++;
                if (kill <= 7) RechargeBetweenFights();
            }
            Require(kill == 8, "arete-junkyard-missing-qualifying-robots");
        }

        public void PrepareKneebreakerFight(float range)
        {
            RechargeBetweenFights();
            float reach = Math.Min(range, attackRange ??= StarterAttackRange());
            Vector3 anchor = SpawnCoordinates("UNAF").Single();
            if (FindApproach(anchor, reach) is { } approach)
                Walk(approach, 0.5f);
            else
                Require(TryApproachCombat(anchor, reach), "arete-live-no-reachable-alfonzo-position");
        }

        public void RegroupAtBill() => Approach(SpawnCoordinates("ICIM").Single());

        public void ReportKneebreakerKill()
        {
            Active("4365", "Report to Alex");
            Identity alex = Open("Alex Gibbs", "ALGI");
            Answer(alex, "don't think");
            Active("4366", "Talk to Stan Goodman");
            Close(alex);
            Console.WriteLine($"CONNECTED_ARETE_INTRODUCTION=PASS PROFESSION={player.Profession} QUALIFYING_JUNKYARD_KILLS=7 STAN_REFERRAL=4366");
        }

        long JunkyardKills() => FixtureSql.Scalar(connection,
            $"SELECT Progress FROM characterquests WHERE CharacterId={Owner} AND QuestId='B19B'");

        void ReachLevelTwoOnTheDocks()
        {
            if (Stat(CharacterStat.Level) >= 2) return;
            var defeated = new HashSet<Identity>();
            Walk(new Vector3(3609.1f, 52.3f, 786.8f), 2f);
            for (int attempt = 0; attempt < 9 && Stat(CharacterStat.Level) < 2; attempt++)
            {
                ObserveIdle(TimeSpan.FromMilliseconds(350));
                bool Matches(SimpleCharFullUpdateMessage npc)
                    => npc.Name == "Malfunctioning Cleaning Robot" && npc.Health > npc.HealthDamage && !defeated.Contains(npc.Identity);
                var target = client.Received.OfType<SimpleCharFullUpdateMessage>().Where(Matches)
                    .OrderBy(npc => DistanceSquared(npc.Coordinates, Position)).FirstOrDefault()
                    ?? client.Wait<SimpleCharFullUpdateMessage>(Matches, TimeSpan.FromSeconds(30), trace: false);
                long xp = Stat(CharacterStat.XP);
                Defeat(target);
                defeated.Add(target.Identity);
                Until(() => Stat(CharacterStat.XP) > xp, "arete-live-dock-combat-xp");
            }
            Require(Stat(CharacterStat.Level) >= 2, "arete-level-two-from-ordinary-dock-combat");
            Console.WriteLine($"CONNECTED_ARETE_TRAINING=PASS PROFESSION={player.Profession} LEVEL={Stat(CharacterStat.Level)} XP={Stat(CharacterStat.XP)}");
        }

        List<(string Name, Vector3 Position)> ReadJunkyardSpawns()
        {
            using var file = File.OpenRead(Path.Combine(gameDataRoot, "Quests.json"));
            using var data = JsonDocument.Parse(file);
            var points = data.RootElement.EnumerateArray().Single(quest => quest.GetProperty("Hash").GetString() == "B19B")
                .GetProperty("Objective").GetProperty("SpawnPoints");
            var targets = new List<(string Name, Vector3 Position)>();
            foreach (var keys in points.EnumerateArray().Select(point => point.GetString()!).GroupBy(key => key.Split('@')[0]))
            {
                string name = keys.Key switch
                {
                    "JUCO" => "Cleaning Robot",
                    "JNME" => "Waste Collector",
                    "PRC2" => "Cleanmeister Intelligence Robot",
                    _ => throw new FixtureFailure("arete-unknown-junkyard-objective-family-" + keys.Key)
                };
                foreach (Vector3 spawn in SpawnCoordinates(keys.Key))
                {
                    string position = FormattableString.Invariant($"{keys.Key}@{spawn.X:F1},{spawn.Y:F1},{spawn.Z:F1}");
                    if (keys.Contains(position)) targets.Add((name, spawn));
                }
            }
            Require(targets.Count == points.GetArrayLength(), "arete-junkyard-objective-anchors");
            return targets;
        }

        void ObserveIdle(TimeSpan wait)
        {
            foreach (var message in client.ObserveFor(wait)) ObserveVitals(message);
        }

        void WaitActive(string hash)
            => Until(() => State(hash) == QuestState.Active, "arete-live-active-" + hash);
    }
}
