namespace ZoneEngine_New.Tests
{
    using System.Reflection;
    using System.Runtime.CompilerServices;

    using AORebirth.Enums;

    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.VisualStudio.TestTools.UnitTesting;

    using SmokeLounge.AOtomation.Messaging.GameData;

    using ZoneEngine_New.Core.Ai;
    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Pets;
    using ZoneEngine_New.Core.Playfield;
    using ZoneEngine_New.Core.WorldSimulation;

    using Vector3 = AORebirth.Core.Vector.Vector3;

    [TestClass]
    public sealed class NpcBrainTests
    {
        [TestMethod]
        public void NpcOnTerminateRequirementReadsHateWithoutAnIncomingAttacker()
        {
            using ServiceProvider services = CombatServices();
            Playfield playfield = Playfield(services);
            Player player = TestWorld.CreatePlayer(18);
            NpcCharacter npc = CreateNpc();
            Place(playfield, services, player, npc);
            NpcBrain brain = NpcBrain.Create(npc);
            npc.SetFightingTarget(player.Identity);
            npc.Stats.Set(CharacterStat.MaxHealth, 100);
            npc.Stats.Set(CharacterStat.Health, 40);

            var template = new ItemTemplate();
            template.SpellList[EventType.OnTerminate] =
            [
                new ItemSpell
                {
                    FunctionType = (int)FunctionType.Hit,
                    Target = (int)ItemTarget.Self,
                    Arguments = [(int)CharacterStat.Health, 5, 5],
                    Requirements =
                    [
                        new ItemRequirement
                        {
                            StatNumber = (int)CharacterStat.NumberOfFightingOpponents,
                            Operator = (int)Operator.GreaterThan,
                            Value = 0
                        },
                        new ItemRequirement
                        {
                            StatNumber = (int)CharacterStat.NPCHatelistSize,
                            Operator = (int)Operator.GreaterThan,
                            Value = 0
                        },
                        new ItemRequirement { Operator = (int)Operator.Or }
                    ]
                }
            ];
            var inventory = new StubInventoryRepository();
            var items = new StubItemBuilder();

            Assert.AreEqual(0, npc.Stats.Get(CharacterStat.NumberOfFightingOpponents));
            Assert.AreEqual(1, player.Stats.Get(CharacterStat.NumberOfFightingOpponents));
            Assert.IsFalse(template.ExecuteTerminateSpells(npc, inventory, items));

            brain.AddThreatFrom(player, 1f);
            Assert.IsTrue(template.ExecuteTerminateSpells(npc, inventory, items));
            Assert.AreEqual(45, npc.Stats.GetOrZero(CharacterStat.Health));

            brain.ClearHate();
            Assert.IsFalse(template.ExecuteTerminateSpells(npc, inventory, items));
        }

        [TestMethod]
        public void ProximityAggroAddsOneHateWhenBreedHostilityIsPositive()
        {
            NpcCharacter npc = CreateNpc();
            npc.Stats.Set(CharacterStat.BreedHostility, 1);
            npc.Position = new Vector3(0, 0, 0);
            NpcBrain brain = NpcBrain.Create(npc, npc.Position);

            Player player = TestWorld.CreatePlayer(11);
            player.Stats.Set(CharacterStat.XPKillRange, 4);
            player.Position = new Vector3(5, 0, 0);

            brain.TryProximityAggro(player);

            Assert.AreEqual(NpcAiRules.ProximityHate, brain.Hate.ThreatOf(player.Identity));
        }

        [TestMethod]
        public void ProximityAggroDoesNotStackOrFireWhenStatIsZeroOrPlayerIsFar()
        {
            NpcCharacter npc = CreateNpc();
            npc.Position = new Vector3(0, 0, 0);
            NpcBrain brain = NpcBrain.Create(npc, npc.Position);
            Player near = TestWorld.CreatePlayer(12);
            near.Stats.Set(CharacterStat.XPKillRange, 4);
            near.Position = new Vector3(4, 0, 0);
            Player far = TestWorld.CreatePlayer(13);
            far.Stats.Set(CharacterStat.XPKillRange, 4);
            far.Position = new Vector3(NpcAiRules.ProximityAggroRange + 5f, 0, 0);

            brain.TryProximityAggro(near);
            Assert.IsTrue(brain.Hate.IsEmpty);

            npc.Stats.Set(CharacterStat.BreedHostility, 2);
            brain.TryProximityAggro(far);
            Assert.IsTrue(brain.Hate.IsEmpty);

            brain.TryProximityAggro(near);
            brain.TryProximityAggro(near);
            Assert.AreEqual(NpcAiRules.ProximityHate, brain.Hate.ThreatOf(near.Identity));
        }

        [TestMethod]
        public void DamageThreatLetsHigherHateStealTheTarget()
        {
            NpcCharacter npc = CreateNpc();
            npc.Position = new Vector3(0, 0, 0);
            NpcBrain brain = NpcBrain.Create(npc, npc.Position);

            Player first = TestWorld.CreatePlayer(21);
            first.Position = new Vector3(2, 0, 0);
            Player second = TestWorld.CreatePlayer(22);
            second.Position = new Vector3(3, 0, 0);

            brain.AddThreat(first.Identity, 5f);
            brain.AddThreat(second.Identity, 20f);

            Assert.IsTrue(NpcAiRules.TryHighestNearby(
                brain.Hate,
                id => id == first.Identity || id == second.Identity,
                out Identity top,
                out float threat));
            Assert.AreEqual(second.Identity, top);
            Assert.AreEqual(20f, threat);
        }

        [TestMethod]
        public void HoldGroundExtrasReplaceDefaultFightLeaves()
        {
            NpcCharacter npc = CreateNpc();
            npc.Position = new Vector3(0, 0, 0);
            NpcBrain brain = NpcBrain.Create(npc, npc.Position, NpcAiProfiles.HoldGround);

            Assert.AreSame(HoldGroundCombatExtras.Instance, NpcAiProfiles.HoldGround.CombatExtras);
            Assert.AreNotSame(NpcAiProfiles.Default.CombatExtras, NpcAiProfiles.HoldGround.CombatExtras);
            Assert.IsFalse(brain.HasNearbyHate());
        }

        [TestMethod]
        [Timeout(5000)]
        public void LeashResetFinishesTheTickInsteadOfSpinning()
        {
            NpcCharacter npc = CreateNpc();
            npc.Position = new Vector3(0, 0, 0);
            NpcBrain brain = NpcBrain.Create(npc, npc.Position);

            // Hate with nobody nearby leashes, and the NPC is already home, so return-to-spawn and
            // reset both run inside one tick.
            brain.AddThreat(new Identity { Type = IdentityType.CanbeAffected, Instance = 4242 }, 10f);
            Assert.IsTrue(brain.ShouldLeash());

            brain.Tick(0.1);

            Assert.IsTrue(brain.Hate.IsEmpty);
            Assert.IsFalse(brain.IsBusy);
        }

        [TestMethod]
        [Timeout(5000)]
        public void ResetWithoutHomeHealsInPlace()
        {
            NpcCharacter npc = CreateNpc();
            npc.Position = new Vector3(20, 0, 0);
            npc.Stats.Set(CharacterStat.MaxHealth, 100);
            npc.Stats.Set(CharacterStat.Health, 20);
            NpcBrain brain = NpcBrain.Create(npc);

            Assert.IsFalse(brain.HasHome);
            Assert.IsTrue(brain.HasArrivedHome());
            brain.AddThreat(new Identity { Type = IdentityType.CanbeAffected, Instance = 4243 }, 10f);
            Assert.IsTrue(brain.ShouldLeash());

            brain.Tick(0.1);

            Assert.IsTrue(brain.Hate.IsEmpty);
            Assert.AreEqual(100, npc.Stats.GetOrZero(CharacterStat.Health));
            Assert.AreEqual(20, npc.Position.x);
        }

        [TestMethod]
        [Timeout(5000)]
        public void ResetWithHomeWalksThenHeals()
        {
            NpcCharacter npc = CreateNpc();
            Vector3 home = new(0, 0, 0);
            npc.Position = new Vector3(10, 0, 0);
            npc.Stats.Set(CharacterStat.MaxHealth, 100);
            npc.Stats.Set(CharacterStat.Health, 20);
            NpcBrain brain = NpcBrain.Create(npc, home);

            brain.AddThreat(new Identity { Type = IdentityType.CanbeAffected, Instance = 4244 }, 10f);
            Assert.IsTrue(brain.ShouldLeash());

            // The leash commits at once: hate gone and HP restored before the walk home starts.
            brain.Tick(0.1);
            Assert.IsTrue(brain.IsEvading);
            Assert.IsTrue(brain.Hate.IsEmpty);
            Assert.IsTrue(npc.Motor.HasPath);
            Assert.AreEqual(100, npc.Stats.GetOrZero(CharacterStat.Health));

            npc.Position = home;
            brain.Tick(0.1);

            Assert.IsTrue(brain.Hate.IsEmpty);
            Assert.AreEqual(100, npc.Stats.GetOrZero(CharacterStat.Health));
        }

        [TestMethod]
        public void HasChanceWithoutPathfinderStaysTrue()
        {
            NpcCharacter npc = CreateNpc();
            npc.Position = new Vector3(0, 0, 0);
            NpcBrain brain = NpcBrain.Create(npc, npc.Position);
            Player player = TestWorld.CreatePlayer(31);
            player.Position = new Vector3(8, 0, 0);

            Assert.IsTrue(brain.HasChance(player));
            Assert.IsTrue(brain.CanPathTo(player));
        }

        [TestMethod]
        public void HasChanceWithoutLineOfSightUsesPath()
        {
            NpcCharacter npc = CreateNpc();
            npc.Position = new Vector3(0, 0, 0);
            NpcBrain brain = NpcBrain.Create(npc, npc.Position);
            Player player = TestWorld.CreatePlayer(32);
            player.Position = new Vector3(1, 0, 0);

            Assert.IsTrue(brain.IsInAttackRange(player));
            Assert.IsFalse(npc.HasLineOfSightTo(player));
            Assert.IsFalse(brain.CanAttackNow(player));
            Assert.IsTrue(brain.CanPathTo(player));
            Assert.IsTrue(brain.HasChance(player));
        }

        [TestMethod]
        public void HasChanceWithGraceStaysTrueAfterChance()
        {
            NpcCharacter npc = CreateNpc();
            npc.Position = new Vector3(0, 0, 0);
            NpcBrain brain = NpcBrain.Create(npc, npc.Position);
            Player player = TestWorld.CreatePlayer(35);
            player.Position = new Vector3(8, 0, 0);

            Assert.IsTrue(brain.HasChance(player));
            Assert.IsTrue(brain.HasChanceWithGrace(player));
        }

        [TestMethod]
        public void CanAttackNowRequiresLineOfSight()
        {
            NpcCharacter npc = CreateNpc();
            npc.Position = new Vector3(0, 0, 0);
            NpcBrain brain = NpcBrain.Create(npc, npc.Position);
            Player player = TestWorld.CreatePlayer(33);
            player.Position = new Vector3(1, 0, 0);

            Assert.IsTrue(brain.IsInAttackRange(player));
            Assert.IsFalse(npc.HasLineOfSightTo(player));
            Assert.IsFalse(brain.CanAttackNow(player));
        }

        [TestMethod]
        [DataRow(3.0, 3.0)]
        [DataRow(5.0, 3.4)]
        public void AttackPetUsesDirectRouteOnlyWhenFormationCannotStart(double enemyX, double expectedDestinationX)
        {
            using ServiceProvider services = CombatServices();
            Playfield playfield = Playfield(services);
            typeof(Playfield).GetField("<FightModes>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(playfield, DistrictFightModes.None);
            Player owner = TestWorld.CreatePlayer(41);
            NpcCharacter pet = CreateNpc();
            pet.Position = new Vector3(0, 0, 0);
            var enemy = new NpcCharacter(
                new Identity { Type = IdentityType.CanbeAffected, Instance = 1002 }, new StubItemBuilder());
            enemy.Position = new Vector3(enemyX, 0, 0);
            pet.Stats.Set(CharacterStat.CharRadius, 1);
            pet.Stats.Set(CharacterStat.Scale, 25);
            pet.Stats.Set(CharacterStat.RunSpeed, 1000);
            pet.Motor.RefreshFromStats();
            enemy.Stats.Set(CharacterStat.CharRadius, 1);
            enemy.Stats.Set(CharacterStat.Scale, 25);
            var weapon = TestWorld.CreateItem();
            weapon.Definition.Stats[CharacterStat.AttackRange] = 2;
            pet.SetWeapon(WeaponSlot.MainHand, new CharacterWeapon { Item = weapon });
            Place(playfield, services, owner, pet, enemy);
            var controller = new PetController(owner, PetTypes.Attack, "TEST", 1, null);
            pet.BindPet(controller);
            NpcBrain brain = NpcBrain.CreatePet(pet, controller);
            brain.SetCurrentTarget(enemy.Identity);

            Assert.IsFalse(brain.IsInAttackRange(enemy));
            new PetFightNode(brain).Evaluate(0.1f);

            Assert.AreEqual(enemy.Identity, pet.FightingTarget);
            Assert.IsTrue(pet.Motor.HasPath, "An out-of-range pet must begin closing on a reachable target.");
            var destination = (Vector3)typeof(NpcBrain).GetField("_segmentDestination", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(brain)!;
            Assert.AreEqual(expectedDestinationX, destination.x, 1e-3);
        }

        [TestMethod]
        public void FirstPlayerMissStartsCombatWithoutDamageOrStackingThreat()
        {
            using ServiceProvider services = CombatServices();
            Playfield playfield = Playfield(services);
            NpcCharacter npc = CreateNpc();
            npc.Position = new Vector3(0, 0, 0);
            npc.Stats.Set(CharacterStat.BreedHostility, 0);
            npc.Stats.Set(CharacterStat.MaxHealth, 100);
            npc.Stats.Set(CharacterStat.Health, 100);
            npc.SetWeapon(WeaponSlot.MainHand, new CharacterWeapon());
            Player player = TestWorld.CreatePlayer(41);
            player.Position = new Vector3(15, 0, 0);
            Place(playfield, services, npc, player);
            NpcBrain brain = NpcBrain.Create(npc, npc.Position);

            player.ProvokeMobOnMiss(npc);
            Assert.AreEqual(NpcAiRules.ProximityHate, brain.Hate.ThreatOf(player.Identity));
            player.ProvokeMobOnMiss(npc);
            Assert.AreEqual(NpcAiRules.ProximityHate, brain.Hate.ThreatOf(player.Identity));
            Assert.AreEqual(100, npc.Stats.GetOrZero(CharacterStat.Health));

            npc.Tick(1.1);
            Assert.AreEqual(player.Identity, npc.FightingTarget);
        }

        [TestMethod]
        public void MissDoesNotProvokeAnotherPlayersPet()
        {
            Player owner = TestWorld.CreatePlayer(41);
            NpcCharacter pet = CreateNpc();
            var controller = new PetController(owner, PetTypes.Attack, "TEST", 1, null);
            pet.BindPet(controller);
            NpcBrain brain = NpcBrain.CreatePet(pet, controller);

            TestWorld.CreatePlayer(42).ProvokeMobOnMiss(pet);

            Assert.IsTrue(brain.Hate.IsEmpty);
        }

        [TestMethod]
        public void AggroStartsCombatBeforeTheNpcIsInAttackRange()
        {
            using ServiceProvider services = CombatServices();
            Playfield playfield = Playfield(services);
            NpcCharacter npc = CreateNpc();
            npc.Position = new Vector3(0, 0, 0);
            npc.SetWeapon(WeaponSlot.MainHand, new CharacterWeapon());
            Player player = TestWorld.CreatePlayer(41);
            player.Position = new Vector3(15, 0, 0);
            Place(playfield, services, npc, player);
            NpcBrain brain = NpcBrain.Create(npc, npc.Position);
            brain.AddThreat(player.Identity, 5f);

            Assert.IsFalse(brain.IsInAttackRange(player));
            npc.Tick(1.1);

            Assert.AreEqual(player.Identity, npc.FightingTarget);
            Assert.IsTrue(npc.Weapons[WeaponSlot.MainHand].IsFullyCharged);

            npc.Tick(0.05);
            Assert.AreEqual(player.Identity, npc.FightingTarget);
            Assert.IsTrue(npc.Weapons[WeaponSlot.MainHand].IsFullyCharged);
        }

        [TestMethod]
        public void HigherThreatSwitchesCombatTargetWhileStillChasing()
        {
            using ServiceProvider services = CombatServices();
            Playfield playfield = Playfield(services);
            NpcCharacter npc = CreateNpc();
            npc.Position = new Vector3(0, 0, 0);
            Player first = TestWorld.CreatePlayer(42);
            first.Position = new Vector3(12, 0, 0);
            Player second = TestWorld.CreatePlayer(43);
            second.Position = new Vector3(14, 0, 0);
            Place(playfield, services, npc, first, second);
            NpcBrain brain = NpcBrain.Create(npc, npc.Position);
            brain.AddThreat(first.Identity, 5f);

            npc.Tick(0.1);
            Assert.AreEqual(first.Identity, npc.FightingTarget);
            Assert.IsFalse(brain.IsInAttackRange(first));

            brain.AddThreat(second.Identity, 20f);
            npc.Tick(0.1);

            Assert.AreEqual(second.Identity, npc.FightingTarget);
            Assert.IsFalse(brain.IsInAttackRange(second));
        }

        [TestMethod]
        public void HasUnfinishedPathIsTrueWhileLastWaypointIsAway()
        {
            NpcCharacter npc = CreateNpc();
            npc.Position = new Vector3(0, 0, 0);
            NpcBrain brain = NpcBrain.Create(npc, npc.Position);
            npc.Motor.SetPath(new[] { new Vector3(0, 0, 0), new Vector3(10, 0, 0) });
            Player player = TestWorld.CreatePlayer(34);
            player.Position = new Vector3(10, 0, 0);

            Assert.IsTrue(npc.Motor.HasPath);
            Assert.IsTrue(brain.HasUnfinishedPath());
            Assert.IsFalse(brain.CanAttackNow(player));
            Assert.IsTrue(brain.HasChance(player));
        }

        [TestMethod]
        public void HasUnfinishedPathIsFalseAtFinalPoint()
        {
            NpcCharacter npc = CreateNpc();
            npc.Position = new Vector3(10, 0, 0);
            NpcBrain brain = NpcBrain.Create(npc, npc.Position);
            npc.Motor.SetPath(new[] { new Vector3(0, 0, 0), new Vector3(10, 0, 0) });

            Assert.IsFalse(brain.HasUnfinishedPath());
        }

        [TestMethod]
        public void PathEndsUnderNpcWhenLastWaypointIsAtFeet()
        {
            var path = new System.Collections.Generic.List<System.Numerics.Vector3>
            {
                new(0.2f, 0.4f, -0.1f)
            };

            Assert.IsTrue(NpcBrain.PathEndsUnderNpc(new System.Numerics.Vector3(0f, 0f, 0f), path));
        }

        [TestMethod]
        public void PathDoesNotEndUnderNpcWhenLastWaypointIsOnTheFloorAbove()
        {
            var path = new System.Collections.Generic.List<System.Numerics.Vector3>
            {
                new(-9f, 2.5f, 0.8f),
                new(0.1f, 4.9f, -1.2f)
            };

            Assert.IsFalse(NpcBrain.PathEndsUnderNpc(new System.Numerics.Vector3(0f, 0f, 0f), path));
        }

        [TestMethod]
        public void PathDoesNotEndUnderNpcWhenLastWaypointTravelsAway()
        {
            var path = new System.Collections.Generic.List<System.Numerics.Vector3>
            {
                new(4f, 0f, 0f),
                new(8f, 0f, 2f)
            };

            Assert.IsFalse(NpcBrain.PathEndsUnderNpc(new System.Numerics.Vector3(0f, 0f, 0f), path));
        }

        [TestMethod]
        public void GuideWaitsAtTheCornerUntilTheBodyArrives()
        {
            Assert.AreEqual(5.61f, NpcBrain.ClampGuideDistance(12f, 2f, 5.61f), 0.01f);
            Assert.AreEqual(5.61f, NpcBrain.ClampGuideDistance(12f, 5f, 5.61f), 0.01f);
            Assert.AreEqual(12f, NpcBrain.ClampGuideDistance(12f, 5.5f, 5.61f), 0.01f, "Within the release distance the body is never going to pass the parked guide.");
            Assert.AreEqual(1f, NpcBrain.ClampGuideDistance(12f, 0f, 1f), 0.01f);
            Assert.AreEqual(12f, NpcBrain.ClampGuideDistance(12f, 5.61f, 5.61f), 0.01f);
            Assert.AreEqual(12f, NpcBrain.ClampGuideDistance(12f, 2f, float.PositiveInfinity), 0.01f);
        }

        [TestMethod]
        public void DistanceAlongPathStaysOnTheNearLegWhenTheRouteFoldsBack()
        {
            Vector3[] path =
            {
                new(0, 0, 0),
                new(0, 0, 10),
                new(2, 0, 10),
                new(2, 0, 0)
            };

            // The guide is held at the first corner, so the fold-back leg is past it.
            Assert.AreEqual(3f, NpcBrain.DistanceAlongPath(path, 1.2, 3, 10f), 0.05f);
        }

        [TestMethod]
        public void DistanceAlongPathIgnoresAShortLegBehindTheBody()
        {
            // The live PF127 stall: stale stubs at the segment start sit within 2 m of a body already
            // 2 m along. Taking the first nearby leg pinned the guide behind the body.
            Vector3[] path =
            {
                new(204.89, 73.01, 129.53),
                new(205.01, 73.01, 129.53),
                new(205.01, 73.01, 129.58),
                new(204.76, 73.01, 129.97),
                new(203.98, 73.01, 130.49),
                new(199.94, 73.01, 130.49)
            };

            float body = NpcBrain.DistanceAlongPath(path, 203.29, 130.49, 6f);

            Assert.AreEqual(2.26f, body, 0.05f);
        }

        [TestMethod]
        public void DistanceUntilTurnStopsAtTheFirstSharpCorner()
        {
            // The live corridor: north, then a 28 degree turn the guide was cutting through the wall.
            float meters = NpcBrain.DistanceUntilTurn(
                new[]
                {
                    new Vector3(205.59, 73.01, 124.00),
                    new Vector3(205.01, 73.01, 129.58),
                    new Vector3(204.76, 73.01, 129.97),
                    new Vector3(199.94, 73.01, 130.49)
                },
                NpcFollowTarget.PathCornerTurnDegrees);

            Assert.AreEqual(5.61, meters, 0.05);
        }

        [TestMethod]
        public void DistanceUntilTurnIgnoresAStraightAndAShallowBend()
        {
            Assert.IsTrue(float.IsPositiveInfinity(NpcBrain.DistanceUntilTurn(
                new[] { new Vector3(0, 0, 0), new Vector3(0, 0, 10), new Vector3(0, 0, 20) },
                NpcFollowTarget.PathCornerTurnDegrees)));

            Assert.IsTrue(float.IsPositiveInfinity(NpcBrain.DistanceUntilTurn(
                new[] { new Vector3(0, 0, 0), new Vector3(10, 0, 0), new Vector3(20, 0, 1.76) },
                NpcFollowTarget.PathCornerTurnDegrees)));
        }

        [TestMethod]
        public void TruncateByDistanceCutsAStraightPathMidLeg()
        {
            var into = new System.Collections.Generic.List<Vector3>();

            Assert.IsTrue(NpcBrain.TruncateByDistance(new[] { new Vector3(0, 0, 0), new Vector3(10, 2, 0) }, 3f, into));

            Assert.AreEqual(2, into.Count);
            Assert.AreEqual(3, into[1].x, 1e-4);
            Assert.AreEqual(0.6, into[1].y, 1e-4);
        }

        [TestMethod]
        public void TruncateByDistanceKeepsCornersInsideTheLimit()
        {
            var into = new System.Collections.Generic.List<Vector3>();

            NpcBrain.TruncateByDistance(
                new[] { new Vector3(0, 0, 0), new Vector3(2, 0, 0), new Vector3(2, 0, 4) },
                3f,
                into);

            Assert.AreEqual(3, into.Count);
            Assert.AreEqual(2, into[1].x, 1e-4);
            Assert.AreEqual(2, into[2].x, 1e-4);
            Assert.AreEqual(1, into[2].z, 1e-4);
        }

        [TestMethod]
        public void TruncateByDistanceCopiesAShortPathWhole()
        {
            var into = new System.Collections.Generic.List<Vector3>();

            Assert.IsFalse(NpcBrain.TruncateByDistance(new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 1) }, 5f, into));

            Assert.AreEqual(2, into.Count);
            Assert.AreEqual(1, into[1].x, 1e-4);
            Assert.AreEqual(1, into[1].z, 1e-4);
        }

        [TestMethod]
        public void PathToPlansALookaheadSegmentAndIgnoresRetargetsBeforeTheReplanPoint()
        {
            NpcCharacter npc = CreateNpc();
            npc.Position = new Vector3(0, 0, 0);
            NpcBrain brain = NpcBrain.Create(npc, npc.Position);
            double lookahead = npc.Motor.Vehicle.MaxVel * NpcFollowTarget.PathLookaheadSeconds;

            brain.PathTo(new Vector3(20, 0, 0));
            Assert.IsTrue(npc.Motor.HasPath);
            Assert.AreEqual(lookahead, SegmentEnd(npc).X, 1e-3);

            brain.PathTo(new Vector3(0, 0, 20));
            Assert.AreEqual(lookahead, SegmentEnd(npc).X, 1e-3);
            Assert.AreEqual(0, SegmentEnd(npc).Z, 1e-3);
        }

        [TestMethod]
        public void PathToReplacesTheSegmentBeforeItsEndOnceTheReplanIntervalIsTravelled()
        {
            NpcCharacter npc = CreateNpc();
            npc.Position = new Vector3(0, 0, 0);
            NpcBrain brain = NpcBrain.Create(npc, npc.Position);
            double lookahead = npc.Motor.Vehicle.MaxVel * NpcFollowTarget.PathLookaheadSeconds;

            brain.PathTo(new Vector3(20, 0, 0));
            for (int i = 0; i < 22; i++)
                npc.Motor.Tick(0.05);
            Assert.IsTrue(npc.Motor.HasPath);

            brain.PathTo(new Vector3(20, 0, 0));

            Assert.IsTrue(npc.Motor.HasPath);
            Assert.AreEqual(npc.Position.x + lookahead, SegmentEnd(npc).X, 1e-3);
            Assert.IsTrue(SegmentEnd(npc).X > lookahead);
        }

        [TestMethod]
        public void PathToPlansTheNextSegmentWhenThePathHasEnded()
        {
            NpcCharacter npc = CreateNpc();
            npc.Position = new Vector3(0, 0, 0);
            NpcBrain brain = NpcBrain.Create(npc, npc.Position);
            double lookahead = npc.Motor.Vehicle.MaxVel * NpcFollowTarget.PathLookaheadSeconds;

            brain.PathTo(new Vector3(20, 0, 0));
            npc.Position = new Vector3(lookahead, 0, 0);
            npc.Motor.ClearPath();

            brain.PathTo(new Vector3(20, 0, 0));
            Assert.IsTrue(npc.Motor.HasPath);
            Assert.AreEqual(lookahead * 2, SegmentEnd(npc).X, 1e-3);
        }

        [TestMethod]
        public void PathToWarpsOneReplanIntervalAlongThePathWhenStuck()
        {
            NpcCharacter npc = CreateNpc();
            npc.Position = new Vector3(0, 0, 0);
            NpcBrain brain = NpcBrain.Create(npc, npc.Position);
            double replan = npc.Motor.Vehicle.MaxVel * NpcFollowTarget.PathReplanSeconds;
            double lookahead = npc.Motor.Vehicle.MaxVel * NpcFollowTarget.PathLookaheadSeconds;

            brain.PathTo(new Vector3(20, 0, 0));
            brain.ProgressSinceUtc = System.DateTime.UtcNow.AddSeconds(-(NpcFollowTarget.PathStuckWarpSeconds + 1));
            brain.PathTo(new Vector3(20, 0, 0));

            Assert.AreEqual(replan, npc.Position.x, 1e-3);
            Assert.IsTrue(npc.Motor.HasPath);
            Assert.AreEqual(replan + lookahead, SegmentEnd(npc).X, 1e-3);
        }

        [TestMethod]
        public void PathToLeavesASlowNpcAloneBeforeTheStuckLimit()
        {
            NpcCharacter npc = CreateNpc();
            npc.Position = new Vector3(0, 0, 0);
            NpcBrain brain = NpcBrain.Create(npc, npc.Position);
            double lookahead = npc.Motor.Vehicle.MaxVel * NpcFollowTarget.PathLookaheadSeconds;

            brain.PathTo(new Vector3(20, 0, 0));
            brain.ProgressSinceUtc = System.DateTime.UtcNow.AddSeconds(-(NpcFollowTarget.PathStuckWarpSeconds - 1));
            brain.PathTo(new Vector3(20, 0, 0));

            Assert.AreEqual(0, npc.Position.x, 1e-3);
            Assert.AreEqual(lookahead, SegmentEnd(npc).X, 1e-3);
        }

        [TestMethod]
        public void PathToEvadesHomeAfterStuckWarpsMakeNoProgress()
        {
            NpcCharacter npc = CreateNpc();
            var home = new Vector3(0, 0, 0);
            npc.Position = home;
            NpcBrain brain = NpcBrain.Create(npc, home);
            var target = new Vector3(20, 0, 0);

            brain.PathTo(target);
            for (int warp = 0; warp < NpcAiRules.MaxStuckWarps; warp++)
            {
                brain.ProgressSinceUtc = System.DateTime.UtcNow.AddSeconds(-(NpcFollowTarget.PathStuckWarpSeconds + 1));
                brain.PathTo(target);
                Assert.IsFalse(brain.ShouldLeash(), "warp " + warp + " should not evade yet");
            }

            brain.ProgressSinceUtc = System.DateTime.UtcNow.AddSeconds(-(NpcFollowTarget.PathStuckWarpSeconds + 1));
            brain.PathTo(target);

            Assert.IsTrue(brain.ShouldLeash());
            Assert.IsFalse(npc.Motor.HasPath);

            // Evading runs home rather than snapping.
            double evadedAt = npc.Position.x;
            Assert.IsTrue(brain.ReturnHome());
            Assert.IsTrue(npc.Motor.HasPath);
            Assert.AreEqual(evadedAt, npc.Position.x, 1e-3);
            Assert.IsTrue(SegmentEnd(npc).X < evadedAt);

            brain.ResetOutOfCombat();
            Assert.IsFalse(brain.ShouldLeash());
        }

        [TestMethod]
        [Timeout(5000)]
        public void EvadingNpcIgnoresThreatAndDamageUntilItIsHome()
        {
            NpcCharacter npc = CreateNpc();
            Vector3 home = new(0, 0, 0);
            npc.Position = new Vector3(10, 0, 0);
            npc.Stats.Set(CharacterStat.MaxHealth, 100);
            npc.Stats.Set(CharacterStat.Health, 100);
            NpcBrain brain = NpcBrain.Create(npc, home);
            var attacker = new Identity { Type = IdentityType.CanbeAffected, Instance = 4245 };

            brain.AddThreat(attacker, 10f);
            Assert.IsTrue(brain.ShouldLeash());
            Assert.IsTrue(npc.IsEvading);

            // Hits on the way home: no threat, no HP loss, and the leash does not flip back to combat.
            brain.AddThreat(attacker, 50f);
            Assert.IsFalse(npc.ApplyDamage(npc, 40, HitType.Normal));
            brain.Tick(0.1);
            Assert.IsTrue(brain.Hate.IsEmpty);
            Assert.AreEqual(100, npc.Stats.GetOrZero(CharacterStat.Health));
            Assert.IsTrue(brain.ShouldLeash());

            npc.Position = home;
            brain.Tick(0.1);
            Assert.IsFalse(brain.IsEvading);
            Assert.IsFalse(brain.ShouldLeash());

            brain.AddThreat(attacker, 5f);
            Assert.IsFalse(brain.Hate.IsEmpty);
        }

        [TestMethod]
        [Timeout(5000)]
        public void EvadeStripsWhatOthersCastButKeepsTheNpcsOwnBuffs()
        {
            NpcCharacter npc = CreateNpc();
            npc.Position = new Vector3(10, 0, 0);
            NpcBrain brain = NpcBrain.Create(npc, new Vector3(0, 0, 0));
            var player = new Identity { Type = IdentityType.CanbeAffected, Instance = 4246 };
            System.DateTime now = System.DateTime.UtcNow;

            // Self-cast, and what its own worn items cast (WearCastNano casts wearer -> wearer).
            npc.TryApplyBuff(ZoneEngine_New.Tests.TestNanos.Create(5001, strain: 1), npc.Identity, now, out _, out _);
            npc.TryApplyBuff(ZoneEngine_New.Tests.TestNanos.Create(5002, strain: 2), npc.Identity, now, out _, out _);
            // A player's debuff and DoT.
            npc.TryApplyBuff(ZoneEngine_New.Tests.TestNanos.Create(5003, strain: 3), player, now, out _, out _);
            npc.TryApplyBuff(ZoneEngine_New.Tests.TestNanos.Create(5004, strain: 4), player, now, out _, out _);
            Assert.AreEqual(4, npc.Buffs.Count);

            brain.AddThreat(player, 10f);
            Assert.IsTrue(brain.ShouldLeash());

            CollectionAssert.AreEquivalent(new[] { 5001, 5002 }, System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(npc.Buffs, buff => buff.Id)));
        }

        [TestMethod]
        public void ReturnHomeSnapsWhenTheWalkHomeKeepsGettingStuck()
        {
            NpcCharacter npc = CreateNpc();
            var home = new Vector3(0, 0, 0);
            npc.Position = new Vector3(30, 0, 0);
            NpcBrain brain = NpcBrain.Create(npc, home);

            Assert.IsTrue(brain.ReturnHome());
            for (int warp = 0; warp < NpcAiRules.MaxStuckWarps; warp++)
            {
                brain.ProgressSinceUtc = System.DateTime.UtcNow.AddSeconds(-(NpcFollowTarget.PathStuckWarpSeconds + 1));
                Assert.IsTrue(brain.ReturnHome(), "warp " + warp + " should keep walking");
            }

            brain.ProgressSinceUtc = System.DateTime.UtcNow.AddSeconds(-(NpcFollowTarget.PathStuckWarpSeconds + 1));
            Assert.IsFalse(brain.ReturnHome());

            brain.WarpHome();
            Assert.AreEqual(0, npc.Position.x, 1e-3);
            Assert.IsTrue(brain.HasArrivedHome());
        }

        [TestMethod]
        public void RealProgressClearsTheStuckWarpCount()
        {
            NpcCharacter npc = CreateNpc();
            npc.Position = new Vector3(0, 0, 0);
            NpcBrain brain = NpcBrain.Create(npc, npc.Position);
            var target = new Vector3(40, 0, 0);

            brain.PathTo(target);
            for (int warp = 0; warp < NpcAiRules.MaxStuckWarps; warp++)
            {
                brain.ProgressSinceUtc = System.DateTime.UtcNow.AddSeconds(-(NpcFollowTarget.PathStuckWarpSeconds + 1));
                brain.PathTo(target);
            }

            npc.Position = new Vector3(npc.Position.x + NpcFollowTarget.PathStuckProgressMeters + 0.5, 0, 0);
            brain.PathTo(target);
            brain.ProgressSinceUtc = System.DateTime.UtcNow.AddSeconds(-(NpcFollowTarget.PathStuckWarpSeconds + 1));
            brain.PathTo(target);

            Assert.IsFalse(brain.ShouldLeash());
        }

        static SmokeLounge.AOtomation.Messaging.GameData.Vector3 SegmentEnd(NpcCharacter npc)
        {
            SmokeLounge.AOtomation.Messaging.GameData.Vector3[] remaining = npc.Motor.CopyRemainingWaypoints();
            return remaining[remaining.Length - 1];
        }

        static NpcCharacter CreateNpc()
        {
            return new NpcCharacter(
                new Identity { Type = IdentityType.CanbeAffected, Instance = 1001 },
                new StubItemBuilder());
        }

        static ServiceProvider CombatServices()
            => new ServiceCollection()
                .AddSingleton(new DynelRegistry())
                .AddSingleton(new WorldSimulationAccess())
                .BuildServiceProvider();

        static void Place(Playfield playfield, ServiceProvider services, params Character[] characters)
        {
            DynelRegistry registry = services.GetRequiredService<DynelRegistry>();
            foreach (Character character in characters)
            {
                character.Playfield = playfield;
                registry.Register(character);
            }
        }

        static Playfield Playfield(ServiceProvider services)
        {
            var playfield = (Playfield)RuntimeHelpers.GetUninitializedObject(typeof(Playfield));
            typeof(Playfield).GetField("<Identity>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(playfield, new Identity { Type = IdentityType.Playfield2, Instance = 800 });
            typeof(Playfield).GetField("_serviceProvider", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(playfield, services);
            return playfield;
        }
    }
}
