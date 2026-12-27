namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using Vector3 = AORebirth.Core.Vector.Vector3;

public sealed partial class SelectedSummonTests
{
    static readonly int[] IncarnatorFields = [4310, 4320, 4321, 4328, 4389, 4505, 4540, 4544, 4605, 4872, 4880];

    static IEnumerable<(ItemTemplate Item, IncarnatorProgram Program)> Crystals()
    {
        foreach (ItemTemplate item in RequirementMaskTests.Catalog.Templates)
        {
            if (!item.SpellList.TryGetValue(EventType.OnUse, out var rows)
                || !rows.Any(r => r.Is(FunctionType.DestroyItem))
                || !rows.Any(r => r.Is(FunctionType.SpawnMonster2) && r.Requirements.Any(q =>
                    q.StatNumber == (int)CharacterStat.ACGItemTemplateID && q.Value == 227466)))
                continue;
            Assert.IsFalse(SelectedSummonProgram.TryRead(item, out _));
            Assert.IsTrue(IncarnatorProgram.TryRead(item, out var program), item.Name);
            yield return (item, program);
        }
    }

    [TestMethod]
    public void IncarnatorCatalogAndNativeBoundaries()
    {
        var data = RequirementMaskTests.Data;
        Assert.IsTrue(data.TryGetAssignedItemHash(227466, 229951, out string hash));
        Assert.AreEqual("JHBL", hash);
        Assert.IsTrue(data.TryGetHashInstance("JHBL", out var family));
        CollectionAssert.AreEqual(new[] { 227466, 229951 }, family.TemplateIds);
        var crystals = Crystals().ToArray();
        Assert.HasCount(180, crystals);
        Assert.AreEqual(180, RequirementMaskTests.Catalog.Templates.Count(t => IncarnatorProgram.TryRead(t, out _)));
        var placements = IncarnatorFields.SelectMany(id => data.GetPlayfieldSpawns(id).Spawns!)
            .Where(p => p.HashText == "JHBL").ToArray();
        Assert.HasCount(14, placements);
        Assert.AreEqual(12, placements.Select(p => p.MinLevel).Distinct().Count());
        int eligible = 0, content = 0, rejected = 0;
        var shapes = new Dictionary<string, int>();
        foreach (var (item, program) in crystals)
        {
            var shape = string.Join(";", program.Rows.Select(row => $"{row.FunctionType}/{row.Target}/" +
                string.Join(",", row.Requirements.Select(q => $"{q.Operator}:{q.StatNumber}"))));
            shapes[shape] = shapes.GetValueOrDefault(shape) + 1;
            Assert.AreEqual(229953, program.Nano);
            Assert.AreEqual(item.Name!.StartsWith("Prepared", StringComparison.Ordinal) ? 360000 : 60000, program.LifetimeSeconds);
            var spawn = program.Rows[program.SpawnIndex];
            var levels = spawn.Requirements.Where(q => q.StatNumber == (int)CharacterStat.Level).ToArray();
            Assert.HasCount(2, levels);
            int minimum = levels[0].Value + 1;
            int device = levels[1].Value;
            bool exact = levels[1].Operator == (int)Operator.EqualTo;
            bool disputed = program.Rows[^1].Requirements.Count == 9 || spawn.Requirements.Count == 9;
            int Evaluate(int userLevel, int quality, int template = 227466) =>
                program.Evaluate(new RequirementSubject(s => s == CharacterStat.Level ? userLevel : 0),
                    new RequirementSubject(s => s == CharacterStat.Level ? quality : s == CharacterStat.ACGItemTemplateID ? template : 0));

            foreach (int quality in new[] { device - 1, device, device + 1 })
            foreach (int level in new[] { minimum - 1, minimum, minimum + 1 })
            {
                bool expected = !disputed && level >= minimum && (exact ? quality == device : quality > device);
                Assert.AreEqual(expected, program.Admits(Evaluate(level, quality)), $"{item.Id}/{quality}/{level}");
                Assert.IsFalse(program.Admits(Evaluate(level, quality, 0)));
                Assert.IsFalse(program.Admits(Evaluate(level, quality, 267791)));
            }
            foreach (var placement in placements)
            {
                Assert.AreEqual(placement.MinLevel, placement.MaxLevel);
                if (!program.Admits(Evaluate(220, placement.MinLevel)))
                    rejected++;
                else if (!SpawnService.ResolveIncarnation(data, program, out _))
                    content++;
                else
                    eligible++;
            }
        }
        CollectionAssert.AreEqual(new[] { 1, 1, 1, 2, 6, 169 }, shapes.Values.Order().ToArray());
        Assert.AreEqual((1426, 2, 1092), (eligible, content, rejected));
    }

    static WorldItem Incarnator(World world, Playfield field, Player player, int quality)
    {
        var point = world.Data.GetPlayfieldSpawns(field.ResourceId).Spawns!.Single(p =>
            p.HashText == "JHBL" && p.MinLevel == quality);
        WorldItem? target = null;
        world.Fixture.Owner(field, () =>
        {
            var locality = field.GetRequiredService<PlayfieldLocality>();
            field.GetRequiredService<HashSpawnSystem>().Initialize(locality);
            player.Stats.Set(CharacterStat.Level, 220);
            player.Stats.Set(CharacterStat.Expansion, 171);
            player.Position = new Vector3(point.Position[0], point.Position[1], point.Position[2]);
            locality.ActivatePlayerVisibility(player);
            // The locality scheduler admits a limited number of points per cell and tick.
            int budget = field.GetRequiredService<HashSpawnSystem>().PointCount + 12;
            for (int i = 0; i < budget && target == null; i++)
            {
                locality.Tick(1);
                target = field.GetRequiredService<DynelRegistry>().Dynels().OfType<WorldItem>()
                    .SingleOrDefault(item => item.LowId == 227466 && item.Quality == quality);
            }
        });
        Assert.IsNotNull(target, $"PF{field.ResourceId} level {quality}");
        Assert.AreEqual(229951, target.HighId);
        return target;
    }


    [TestMethod]
    public void IncarnatorRejectionPreservesTheExactCrystal()
    {
        using var world = new World();
        var field = world.CreateField(4605, 4605);
        var player = world.Fixture.Player(field, 124);
        var device = Incarnator(world, field, player, 225);
        var slot = world.GiveCrystal(player, 234260);
        Assert.IsTrue(player.Inventory.TryGetUseItem(slot, out var crystal));
        void Unspent()
        {
            Assert.IsTrue(player.Inventory.TryGetUseItem(slot, out var current));
            Assert.AreSame(crystal, current);
            Assert.AreEqual(1, current.StackCount);
            Assert.AreEqual(player.Inventory.Inventory.Identity, world.Inventory.Items[current.InstanceId]);
            Assert.IsFalse(player.Buffs.Any(b => b.Id == 229953));
            Assert.IsFalse(Npcs(field, "AEDA").Any(n => n.SpawnSource == SpawnSource.Summoned));
        }

        foreach (var wrong in new[] { Identity.None, player.Identity })
        {
            world.Use(field, player, slot, wrong);
            Assert.IsTrue(Received(world, player, "without correct machine"));
            Unspent();
        }
        // Unlike the common shape, Galahad's wrong-target message has two extra predicates.
        var other = world.Fixture.Player(field, 127);
        var conditional = world.GiveCrystal(player, 232618);
        player.Stats.Set(CharacterStat.Breed, 3);
        other.Stats.Set(CharacterStat.Sex, 1);
        world.Use(field, player, conditional, other.Identity);
        Assert.IsFalse(Received(world, player, "without correct machine"));
        other.Stats.Set(CharacterStat.Sex, 2);
        world.Use(field, player, conditional, other.Identity);
        Assert.IsTrue(Received(world, player, "without correct machine"));
        Assert.IsTrue(player.Inventory.TryGetUseItem(conditional, out _));

        // A matching family spawned outside the canonical population is not a device.
        world.Fixture.Owner(field, () =>
        {
            var spawns = field.GetRequiredService<SpawnService>();
            var copy = spawns.SpawnStatic("JHBL", device.Position, level: device.Quality);
            world.Request(player, slot, copy.Identity)();
            field.GetRequiredService<ItemUseService>().Tick(5);
            Unspent();
            spawns.DespawnStatic(copy);
        });
        player.Stats.Set(CharacterStat.Level, 153);
        world.Use(field, player, slot, device.Identity);
        Unspent();
        Assert.IsTrue(Received(world, player, "Operator of too low power"));
        player.Stats.Set(CharacterStat.Level, 154);
        // Allocate the next public identity into the registry first. Publication must
        // fail before persistence and must leave the incumbent actor untouched.
        var registry = field.GetRequiredService<DynelRegistry>();
        var id = registry.AllocateNpcIdentity();
        var occupied = new NpcCharacter(new Identity { Type = id.Type, Instance = id.Instance + 1 },
            field.GetRequiredService<IItemBuilder>()) { Playfield = field };
        Assert.IsTrue(registry.TryRegister(occupied));
        world.Use(field, player, slot, device.Identity);
        Unspent();
        Assert.IsTrue(registry.UnregisterExact(occupied));
        Assert.IsFalse(Received(world, player, "Maelstrom of the Source"));
        world.Inventory.Refuse = true;
        world.Use(field, player, slot, device.Identity);
        Unspent();
        Assert.IsFalse(Received(world, player, "Maelstrom of the Source"));
        StringAssert.Contains(world.LastError, "Injected pre-commit inventory failure");
        world.Inventory.Refuse = false;
        world.Fixture.Owner(field, world.Request(player, slot, device.Identity));
        player.SetTarget(Identity.None);
        world.FinishUse(field);
        Unspent();
        player.Position = new Vector3(device.Position.x + 50, device.Position.y, device.Position.z);
        world.Use(field, player, slot, device.Identity);
        Unspent();
        player.Position = device.Position;
        world.Fixture.Owner(field, world.Request(player, slot, device.Identity));
        ((ZoneSession)player.Session!).State = SessionState.Loading;
        world.FinishUse(field);
        Unspent();
    }

    [TestMethod]
    public void IncarnatorConcurrentInventoryAndBackpackRequestsAreExactlyOnce()
    {
        using var world = new World();
        var field = world.CreateField(4605, 4605);
        var first = world.Fixture.Player(field, 125);
        var second = world.Fixture.Player(field, 126);
        var device = Incarnator(world, field, first, 225);
        Incarnator(world, field, second, 225);
        var a = world.GiveCrystal(first, 234260);
        var b = world.GiveCrystal(second, 234260);
        var crystal = second.Inventory.Inventory.Remove(b.Instance)!;
        var bag = TestWorld.CreateItem(instanceId: 900001);
        bag.Identity = new Identity { Type = IdentityType.Container, Instance = bag.InstanceId };
        Assert.IsTrue(second.Inventory.Inventory.Add(b.Instance, bag));
        var page = second.Inventory.GetOrCreateBackpackPage(bag, bag.Identity, b);
        page.IsHydrated = true;
        page.InventoryHandle = 47;
        Assert.IsTrue(page.Add(0, crystal));
        world.Inventory.Items[crystal.InstanceId] = page.Identity;
        b = new Identity { Type = IdentityType.Backpack, Instance = 47 << 16 };
        Assert.IsTrue(second.Inventory.TryGetUseItem(b, out _));

        Action useA = world.Request(first, a, device.Identity);
        Action useB = world.Request(second, b, device.Identity);
        Assert.IsTrue(Task.WaitAll([Task.Run(() => Assert.IsTrue(field.PostAction(useA))),
            Task.Run(() => Assert.IsTrue(field.PostAction(useA))),
            Task.Run(() => Assert.IsTrue(field.PostAction(useB)))], TimeSpan.FromSeconds(5)));
        world.Fixture.Drain(field);
        world.FinishUse(field);
        Assert.AreEqual(2, Npcs(field, "AEDA").Count(n => n.SpawnSource == SpawnSource.Summoned), world.LastError);
        Assert.IsFalse(first.Inventory.TryGetUseItem(a, out _));
        Assert.IsFalse(second.Inventory.TryGetUseItem(b, out _));
        Assert.AreEqual(IdentityType.None, world.Inventory.Items[crystal.InstanceId].Type);
        world.Use(field, first, world.GiveCrystal(first, 234260), device.Identity);
        Assert.AreEqual(3, Npcs(field, "AEDA").Count(n => n.SpawnSource == SpawnSource.Summoned));
        world.Advance(TimeSpan.FromSeconds(60000));
        world.TickSpawns(field);
        Assert.IsFalse(Npcs(field, "AEDA").Any(n => n.SpawnSource == SpawnSource.Summoned));
    }

    static bool Received(World world, Player player, string text)
        => world.Fixture.Packets((ZoneSession)player.Session!).Any(packet =>
            Encoding.UTF8.GetString(packet).Contains(text, StringComparison.Ordinal));


    [TestMethod]
    public void IncarnatorAllPlacementsThroughGenericUse()
    {
        var crystals = Crystals().ToArray();
        int accepted = 0, rejected = 0;
        foreach (int id in IncarnatorFields)
        {
            using var world = new World();
            var field = world.CreateField(id, id);
            var player = world.Fixture.Player(field, 123);
            var spawns = field.GetRequiredService<SpawnService>();
            foreach (var point in world.Data.GetPlayfieldSpawns(id).Spawns!.Where(p => p.HashText == "JHBL"))
            {
                var device = Incarnator(world, field, player, point.MinLevel);
                foreach (var (item, program) in crystals)
                {
                    var slot = world.GiveCrystal(player, item.Id);
                    Assert.IsTrue(player.Inventory.TryGetUseItem(slot, out var crystal));
                    string label = $"PF{id} QL{point.MinLevel}, {item.Id}/{program.Hash}";
                    int effects = program.Evaluate(new RequirementSubject(stat => player.Stats.Get(stat)),
                        new RequirementSubject(stat => device.Stats.GetOrZero(stat)));
                    bool expected = program.Admits(effects) && SpawnService.ResolveIncarnation(world.Data, program, out _);
                    world.Fixture.Packets((ZoneSession)player.Session!);
                    world.Use(field, player, slot, device.Identity);
                    var summoned = Npcs(field, program.Hash).Where(n => n.SpawnSource == SpawnSource.Summoned).ToArray();
                    Assert.AreEqual(expected ? 1 : 0, summoned.Length, $"{label}: {world.LastError}");
                    Assert.AreEqual(expected, world.Inventory.Items[crystal.InstanceId].Type == IdentityType.None, label);
                    Assert.AreEqual(!expected, player.Inventory.TryGetUseItem(slot, out _), label);
                    if (expected)
                    {
                        accepted++;
                        var actor = summoned.Single();
                        Assert.AreEqual(program.Level, actor.Stats.GetOrZero(CharacterStat.Level), label);
                        Assert.AreEqual(world.UtcNow.AddSeconds(program.LifetimeSeconds), actor.ExpiresAtUtc, label);
                        Assert.AreEqual(1, SpawnPackets(world, player, actor.Identity), label);
                        world.Fixture.Owner(field, () => spawns.DespawnNpc(actor));
                    }
                    else
                    {
                        rejected++;
                        if ((effects & (1 << program.CastIndex)) == 0)
                            for (int i = 0; i < program.Rows.Count; i++)
                                if ((effects & (1 << i)) != 0 && program.Rows[i].Is(FunctionType.SystemText))
                                {
                                    Assert.IsTrue(program.Rows[i].TryReadString(0, out string text));
                                    Assert.IsTrue(Received(world, player, text), label);
                                    break;
                                }
                        Assert.AreSame(crystal, player.Inventory.Inventory.Remove(slot.Instance));
                    }
                }
            }
        }
        Assert.AreEqual((1426, 1094), (accepted, rejected));
    }

    [TestMethod]
    public void IncarnatorInvalidLevelOrIdentityOverridesAreRejected()
    {
        foreach (string values in new[] { "{}", """{"1":12}""", """{"1":12,"27":11}""",
            """{"359":30}""", """{"54":12}""", """{"17":5}""" })
        {
            string source = """{"TEST":{"Templates":[{"Name":"Test","Level":20,"Stats":{"1":25,"27":25,"54":20,"359":1},"IncarnatorStatOverrides":{"10":VALUES}}]}}""";
            Assert.ThrowsExactly<System.Text.Json.JsonException>(() =>
                NpcTemplateCatalog.Parse(source.Replace("VALUES", values)));
        }
    }

    [TestMethod]
    public void IncarnatorExactVariantsDoNotChangeOrdinarySpawns()
    {
        var data = RequirementMaskTests.Data;
        int variants = 0, missing = 0;
        foreach (var (item, program) in Crystals())
        {
            if (!SpawnService.ResolveIncarnation(data, program, out var boss))
            {
                missing++;
                continue;
            }
            Assert.AreEqual(program.Level, boss.Stats[(int)CharacterStat.Level], item.Name);
            Assert.IsTrue(data.TryResolveMobTemplate(program.Hash, program.Level, out var ordinary));
            Assert.AreEqual(ordinary.Name, boss.Name);
            Assert.AreEqual(ordinary.Stats[(int)CharacterStat.MonsterData], boss.Stats[(int)CharacterStat.MonsterData]);
            if (ordinary.MinLevel <= program.Level)
                continue;
            variants++;
            Assert.AreEqual(ordinary.MinLevel, ordinary.Stats[(int)CharacterStat.Level]);
            Assert.IsTrue(boss.Stats[(int)CharacterStat.MaxHealth] < ordinary.Stats[(int)CharacterStat.MaxHealth]);
            Assert.IsTrue(data.TryResolveIncarnatorTemplate(program.Hash, program.Level + 1, out var adjacent));
            Assert.AreEqual(ordinary.MinLevel, adjacent.MinLevel);
            Assert.AreEqual(ordinary.MinLevel, adjacent.Stats[(int)CharacterStat.Level]);
        }
        Assert.AreEqual((8, 1), (variants, missing));
    }

    [TestMethod]
    public void IncarnatorSymbiantGroupsHaveReachableFixedTiers()
    {
        var data = RequirementMaskTests.Data;
        var items = RequirementMaskTests.Catalog;
        var minter = new HashItemMinter(data, items, new StubItemBuilder());
        var ids = new HashSet<int>();
        int groups = 0;
        foreach (var (_, program) in Crystals())
        {
            if (!SpawnService.ResolveIncarnation(data, program, out var boss))
                continue;
            var symbiants = new List<string>();
            foreach (var row in boss.ItemTable)
            {
                var children = data.TryGetHashTemplate(row.Hash, out var members) ? members : new[] { row.Hash };
                var candidates = new List<HashInstance>();
                foreach (string key in children)
                    if (data.TryGetHashInstance(key, out var leaf) && leaf.TemplateIds.Length == 1
                        && items.Require(leaf.TemplateIds[0]).Name.Contains(" Symbiant, ", StringComparison.Ordinal))
                        candidates.Add(leaf);
                if (candidates.Count == 0)
                    continue;
                Assert.AreEqual(children.Count, candidates.Count, row.Hash);
                Assert.AreEqual((1, 100), (row.Repeats, row.ChanceOutOf));
                Assert.AreEqual(symbiants.Count == 0 ? 75 : 100, row.Chance);
                symbiants.Add(row.Hash);
                var (min, max) = LootableDynel.QualityWindow(program.Level, row.LevelMod);
                foreach (var leaf in candidates)
                {
                    int id = leaf.TemplateIds.Single();
                    var item = items.Require(id);
                    Assert.IsTrue(item.Name.EndsWith(" Unit Aban", StringComparison.Ordinal), item.Name);
                    Assert.IsTrue(min <= item.Quality && item.Quality <= max, item.Name);
                    foreach (int boundary in new[] { min, max })
                    {
                        var result = new List<(int, int, int)>();
                        minter.RollSpawnIds(leaf.Hash, min, max, boundary, result);
                        Assert.AreEqual((id, id, item.Quality), result.Single(), leaf.Hash);
                    }
                    if (symbiants.Count == 1)
                        Assert.IsTrue(ids.Add(id), item.Name);
                }
            }
            if (symbiants.Count == 0)
                continue;
            groups++;
            Assert.HasCount(2, symbiants);
            Assert.AreEqual(symbiants[0], symbiants[1]);
        }
        Assert.AreEqual((139, 718), (groups, ids.Count));
    }

    [TestMethod]
    public void IncarnatorEveryEligibleCrystalEngagesAndDies()
    {
        var exercised = new HashSet<int>();
        int symbiants = 0, transfers = 0, wearTriggers = 0, restricted = 0;
        foreach (int id in IncarnatorFields)
        {
            using var world = new World();
            var field = world.CreateField(id, id);
            var player = world.Fixture.Player(field, 123);
            foreach (var point in world.Data.GetPlayfieldSpawns(id).Spawns!.Where(p => p.HashText == "JHBL"))
            {
                var device = Incarnator(world, field, player, point.MinLevel);
                foreach (var (item, program) in Crystals())
                {
                    if (exercised.Contains(item.Id) || !SpawnService.ResolveIncarnation(world.Data, program, out var template)
                        || !program.Admits(program.Evaluate(new RequirementSubject(s => player.Stats.Get(s)),
                            new RequirementSubject(s => device.Stats.GetOrZero(s)))))
                        continue;
                    string label = $"{item.Id}/{program.Hash}";
                    var slot = world.GiveCrystal(player, item.Id);
                    world.Use(field, player, slot, device.Identity);
                    var boss = Npcs(field, program.Hash).SingleOrDefault(n => n.SpawnSource == SpawnSource.Summoned);
                    Assert.IsNotNull(boss, $"{label} {world.LastError}");
                    world.Fixture.Owner(field, () =>
                    {
                        var effect = player.Buffs.Single(buff => buff.Id == program.Nano);
                        player.DrainExpiredBuffs(effect.ExpiresAtUtc.AddTicks(1));
                    });
                    Exercise(world, field, player, boss, template, label);
                    exercised.Add(item.Id);
                }
            }
        }
        Assert.AreEqual((177, 139), (exercised.Count, symbiants));
        Assert.AreEqual(1, restricted);
        Assert.IsTrue(wearTriggers >= 146, $"Observed {wearTriggers} bosses with breakable nano triggers.");
        Assert.IsTrue(transfers >= 163, $"Transferred loot from {transfers} corpses.");

        // Separately exercise resolved actor profiles whose native item predicates rejected
        // every placement. This is a SpawnMob test only, never an accepted crystal use.
        using var isolated = new World();
        int resource = IncarnatorFields.First();
        var arena = isolated.CreateField(resource, resource);
        var opponent = isolated.Fixture.Player(arena, 123);
        var location = isolated.Data.GetPlayfieldSpawns(resource).Spawns!.First(p => p.HashText == "JHBL");
        Incarnator(isolated, arena, opponent, location.MinLevel);
        int profiles = 0;
        foreach (var (item, program) in Crystals())
        {
            if (exercised.Contains(item.Id) || !SpawnService.ResolveIncarnation(isolated.Data, program, out var profile))
                continue;
            NpcCharacter? actor = null;
            isolated.Fixture.Owner(arena, () => actor = arena.GetRequiredService<SpawnService>().SpawnMob(
                profile, opponent.Position, level: program.Level, spawnSource: SpawnSource.Summoned, spawnHash: program.Hash));
            Assert.IsNotNull(actor);
            Assert.AreEqual(program.Level, actor.Stats.GetOrZero(CharacterStat.Level));
            int prior = transfers;
            Exercise(isolated, arena, opponent, actor, profile, item.Name);
            Assert.AreEqual(prior + 1, transfers, item.Name);
            profiles++;
        }
        Assert.AreEqual(2, profiles);
        Console.WriteLine($"Exercised {exercised.Count} crystal uses plus {profiles} profiles and looted {transfers} corpses.");

        void Exercise(World world, Playfield field, Player player, NpcCharacter boss, MobTemplate template, string label)
        {
            Assert.IsNotNull(boss.Brain, label);
            world.Fixture.Owner(field, () =>
            {
                if (boss.CombatRestricted)
                {
                    Assert.IsFalse(boss.ApplyDamage(player, 1, HitType.Normal), label);
                    restricted++;
                    NanoRuntime.Tick(boss, boss.Buffs.Min(buff => buff.ExpiresAtUtc));
                }
                Assert.IsTrue(CombatRules.CanAttack(boss, player) && CombatRules.CanAttack(player, boss), label);
                boss.StartFighting(player.Identity, 0);
                Assert.AreEqual(player.Identity, boss.FightingTarget, label);
                var waiting = boss.Buffs.Where(buff => buff.Stats.GetValueOrDefault(CharacterStat.ChanceOfUse) == 100
                    && buff.TerminateSpells.Any(row => row.Is(FunctionType.CastNano))).ToArray();
                if (waiting.Length > 0)
                {
                    wearTriggers++;
                    boss.RollBuffBreaks(BuffBreakCause.Attack, player);
                    Assert.IsFalse(waiting.Any(buff => boss.Buffs.Contains(buff)), label);
                }
                Assert.HasCount(5, boss.Weapons, label);
                var rng = new Random(0);
                foreach (var weapon in boss.Weapons.Values)
                {
                    Assert.IsNotNull(weapon.DamageItem, label);
                    Assert.IsTrue(weapon.AttackSpeed > 0 && weapon.RechargeSpeed > 0, label);
                    Assert.IsTrue(weapon.DamageItem.GetStat(CharacterStat.MinDamage) > 0, label);
                    // Exercise normal hit, defense, armor and damage resolution against a durable target.
                    player.Stats.Set(CharacterStat.MaxHealth, 1000000);
                    player.Stats.Set(CharacterStat.Health, 1000000);
                    var hit = Enumerable.Range(0, 128).Select(_ => DamageCalculator.CalculateFromWeapon(
                        boss, player, weapon.DamageItem, damageTypeSource: weapon.DamageTypeItem, random: rng))
                        .FirstOrDefault(result => result.IsHit);
                    Assert.IsTrue(hit.Damage > 0, label);
                    player.ApplyDamage(boss, hit.Damage, hit.HitType);
                    Assert.AreEqual(1000000 - hit.Damage, player.Stats.GetOrZero(CharacterStat.Health), label);
                }
                int hp = boss.Stats.GetOrZero(CharacterStat.Health);
                Assert.IsTrue(hp > 1, label);
                boss.ApplyDamage(player, 1, HitType.Normal);
                Assert.AreEqual(hp - 1, boss.Stats.GetOrZero(CharacterStat.Health), label);
                Assert.IsTrue(boss.ApplyDamage(player, hp, HitType.Normal), label);
                Assert.IsTrue(boss.IsDead, label);
                boss.Tick(Character.CorpseSwapDelayMilliseconds / 1000d);
            });
            var corpse = field.GetRequiredService<DynelRegistry>().Dynels().OfType<Corpse>()
                .SingleOrDefault(c => c.Owner == boss.Identity);
            Assert.IsNotNull(corpse, label);
            Assert.AreEqual(player.Identity, corpse.LootWinner, label);
            Assert.AreEqual(template.Has(NpcFeature.Boss) ? 180000 : 18000, corpse.TimeExist, label);
            Assert.IsFalse(corpse.IsExpired, label);
            Assert.IsFalse(field.GetRequiredService<DynelRegistry>().TryGet(boss.Identity, out _), label);
            var loot = corpse.Loot.EnumerateSlots().ToArray();
            foreach (var row in template.ItemTable.Where(r => r.FixedQuality.HasValue && r.Chance == r.ChanceOutOf))
            {
                Assert.IsTrue(world.Data.TryGetHashInstance(row.Hash, out var fixedDrop), label);
                Assert.AreEqual(row.Repeats, loot.Count(pair => pair.Value.LowId == fixedDrop.TemplateIds.Single()
                    && pair.Value.Quality == row.FixedQuality), label);
            }
            var drops = loot.Where(pair => pair.Value.Name.Contains(" Symbiant, ", StringComparison.Ordinal)).ToArray();
            if (drops.Length > 0)
            {
                Assert.IsTrue(drops.Length <= 2, label);
                symbiants++;
            }
            if (loot.Length != 0)
            {
                var drop = drops.Length > 0 ? drops[0] : loot[0];
                var received = world.Loot(field, player, corpse, drop.Value.LowId, drop.Key);
                Assert.AreSame(drop.Value, player.Inventory.Inventory.Remove(received.Instance));
                transfers++;
            }
        }
    }

    [TestMethod]
    public void IncarnatorSpawnDeathAndConsumption()
    {
        using var world = new World();
        var field = world.CreateField(4605, 4605);
        var player = world.Fixture.Player(field, 121);
        var target = Incarnator(world, field, player, 225);
        var slot = world.GiveCrystal(player, 234260);
        Assert.IsTrue(player.Inventory.TryGetUseItem(slot, out var crystal));
        world.Use(field, player, slot, target.Identity);
        var boss = Npcs(field, "AEDA").SingleOrDefault(n => n.SpawnSource == SpawnSource.Summoned);
        Assert.IsNotNull(boss, $"{world.LastError} target={target.Template.Id}/{target.Quality}, stats={target.Stats.GetOrZero(CharacterStat.Level)}, selection={player.Target}");
        Assert.AreEqual(IdentityType.None, world.Inventory.Items[crystal.InstanceId].Type);
        Assert.IsFalse(player.Inventory.TryGetUseItem(slot, out _));
        Assert.AreEqual(world.UtcNow.AddSeconds(60000), boss.ExpiresAtUtc);
        Assert.AreEqual(220, boss.Stats.GetOrZero(CharacterStat.Level));
        Assert.IsTrue(boss.Attackable);
        Assert.IsTrue(player.Buffs.Any(b => b.Id == 229953), world.LastError);
        Assert.IsTrue(player.CombatRestricted);
        Assert.IsTrue(Received(world, player, "Maelstrom of the Source"));
        world.Use(field, player, slot, target.Identity);
        Assert.AreEqual(1, Npcs(field, "AEDA").Count(n => n.SpawnSource == SpawnSource.Summoned));
        world.Fixture.Owner(field, () =>
        {
            Assert.IsFalse(boss.ApplyDamage(player, 1, HitType.Normal), "Maelstrom must block fighting.");
            var effect = player.Buffs.Single(buff => buff.Id == 229953);
            Assert.IsTrue(player.DrainExpiredBuffs(effect.ExpiresAtUtc.AddTicks(1)).Contains(effect));
            Assert.IsFalse(player.CombatRestricted);
            player.SetFightingTarget(boss.Identity);
            Assert.IsTrue(boss.SuppressPassiveHealthTick());
            player.LeaveCombat();
            Assert.IsTrue(boss.ApplyDamage(player, boss.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
            Assert.IsTrue(boss.IsDead);
            boss.Tick(Character.CorpseSwapDelayMilliseconds / 1000d);
        });
        var corpse = field.GetRequiredService<DynelRegistry>().Dynels().OfType<Corpse>().Single(c => c.Owner == boss.Identity);
        Assert.AreEqual(player.Identity, corpse.LootWinner);
        // Take a unique slot from the native roll. The existing loot helper checks both
        // the InventoryUpdate payload and the winning player's persisted item location.
        var drop = corpse.Loot.EnumerateSlots().GroupBy(pair => pair.Value.LowId).First(group => group.Count() == 1);
        world.Loot(field, player, corpse, drop.Key);
    }
}
