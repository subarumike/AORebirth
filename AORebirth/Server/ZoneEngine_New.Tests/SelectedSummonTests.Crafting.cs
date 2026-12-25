namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using System.Text.Json;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Tradeskills;
using Outcome = ZoneEngine_New.Core.Tradeskills.TradeskillService.CombineOutcome;

public sealed partial class SelectedSummonTests
{
    static readonly Lazy<TradeskillCatalog> CraftCatalog = new(() =>
        TradeskillCatalog.Load(RequirementMaskTests.Data.RootPath, templateExists: id => RequirementMaskTests.Catalog.TryGet(id, out _)));

    [TestMethod]
    public void PocketBossRecipesSurviveInventoryRoundTrip()
    {
        var templates = RequirementMaskTests.Catalog;
        var recipes = CraftCatalog.Value;
        var outputs = recipes.Recipes.ToLookup(r => r.Result.LowId);
        var filled = templates.Templates.Where(x => x.Name == "Crystal Filled by the Source").OrderBy(x => x.Quality).ToArray();
        var subdued = templates.Templates.Where(x => x.Name == "Subdued Flow of Novictum").OrderBy(x => x.Quality).ToArray();
        int made = 0, prepared = 0;
        foreach (var (crystal, _) in Crystals())
        {
            if (crystal.Name.StartsWith("Prepared ", StringComparison.Ordinal))
            {
                Assert.IsFalse(outputs.Contains(crystal.Id));
                prepared++;
                continue;
            }

            int quality = crystal.Quality;
            var finish = outputs[crystal.Id].Single();
            var etch = outputs[finish.Target.Single()].Single();
            var complete = outputs[etch.Target.Single()].First(r => !r.FixedQl.HasValue);
            var third = outputs[complete.Target.Single()].First(r => !r.FixedQl.HasValue);
            var first = outputs[third.Target.Single()].First(r => !r.FixedQl.HasValue);
            using var world = new InventoryActionTests.World();
            var logger = new StubLogger();
            var builder = new ItemBuilder(templates, world.Ids, logger);
            var service = new TradeskillService(recipes, world.Actions, builder, templates, logger);
            var player = world.Player;
            Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.GmLevel));
            var inventory = player.Inventory.Inventory;
            Identity target = Add(first.Target.Single(), first.Target.Single(), quality);
            foreach (var stage in new[] { first, third, complete, etch, finish })
            {
                string label = $"{crystal.Id} {stage.Key}";
                int id = stage.Source.Last();
                var material = stage == finish ? subdued : stage == etch ? filled : null;
                int low = material?.First().Id ?? id;
                Assert.AreEqual(material?.Last().Id ?? id, id);
                if (material == null)
                    Assert.AreEqual(quality, templates.Require(id).Quality, label);
                var source = Add(low, id, quality);
                var held = inventory.Content[target.Instance];
                var ingredient = inventory.Content[source.Instance];
                bool hasReverse = recipes.TryMatch(held.LowId, held.HighId, ingredient.LowId, ingredient.HighId,
                    out var reverse, out _);
                if (hasReverse)
                {
                    Assert.AreEqual(stage.Result.LowId, reverse.Result.LowId, label);
                    Assert.AreEqual(75, reverse.Skills.Single().Percent, label);
                }
                else
                    Assert.AreEqual(Outcome.NoRecipe, service.TryCombineDrag(player, target, source), label);
                var stat = stage == finish ? CharacterStat.QuantumFT : stage == etch ? CharacterStat.NanoProgramming : CharacterStat.Level;
                int threshold = stage == finish || stage == etch
                    ? (quality * (stage == finish ? 450 : 600) + 99) / 100
                    : (quality * 75 + (hasReverse ? 99 : 0)) / 100;
                if (stage.Skills.Single().Value > 0)
                    threshold = stage.Skills.Single().Value;
                player.Stats.Set(stat, threshold - 1);
                Assert.AreEqual(Outcome.Refused, service.TryCombineDrag(player, source, target), label);
                if (hasReverse)
                    Assert.AreEqual(Outcome.Refused, service.TryCombineDrag(player, target, source), label);
                player.Stats.Set(stat, threshold);
                if (material != null)
                {
                    var insufficient = Add(low, id, quality - 1);
                    Assert.AreEqual(Outcome.Refused, service.TryCombineDrag(player, insufficient, target), label);
                    Assert.AreEqual(quality - 1, inventory.Content[insufficient.Instance].Quality);
                }
                if (stage == finish)
                {
                    world.Persistence.Failure = new InvalidOperationException("Rollback");
                    Assert.AreEqual(Outcome.Refused, service.TryCombineDrag(player, source, target), label);
                    world.Persistence.Failure = null;
                }
                Assert.AreSame(held, inventory.Content[target.Instance]);
                Assert.AreSame(ingredient, inventory.Content[source.Instance]);
                Assert.AreEqual(Outcome.Combined, service.TryCombineDrag(player, source, target), label);
                Assert.AreEqual(Outcome.NoRecipe, service.TryCombineDrag(player, source, target), label);
                foreach (var used in new[] { ingredient, held })
                    Assert.AreEqual((int)IdentityType.None, world.Persistence.Rows[used.InstanceId].ContainerType, label);
                var row = world.Persistence.Rows.Values.Single(r => r.LowId == stage.Result.LowId);
                Assert.AreEqual((stage.Result.LowId, quality), (row.HighId, row.Quality), label);
                var reader = new ItemBuilder(templates, world.Ids, logger);
                Assert.IsTrue(reader.TryFromInstanceRecord(row, out var restored), label);
                target = SlotOf(row.ContainerPlacement);
                var actual = inventory.Content[target.Instance];
                Assert.AreEqual((actual.InstanceId, actual.LowId, actual.Quality), (restored.InstanceId, restored.LowId, restored.Quality), label);
            }
            Assert.AreEqual(3, inventory.Content.Count);
            Assert.AreEqual(3, world.Persistence.Rows.Values.Count(x => x.ContainerType != (int)IdentityType.None));
            // Cross a serialization boundary. No Player, Item, session or persistence
            // instance survives in the new world. Retired rows must stay retired.
            var snapshot = JsonSerializer.SerializeToUtf8Bytes(world.Persistence.Rows.Values.ToArray());
            using var restarted = new InventoryActionTests.World();
            var fresh = restarted.Player.Inventory.Inventory;
            var reload = new ItemBuilder(templates, restarted.Ids, logger);
            foreach (var saved in JsonSerializer.Deserialize<ItemInstanceRecord[]>(snapshot)!)
            {
                restarted.Persistence.Rows.Add(saved.InstanceId, saved);
                if (saved.ContainerType == (int)IdentityType.None)
                    continue;
                Assert.AreEqual((int)fresh.Identity.Type, saved.ContainerType);
                Assert.AreEqual(fresh.Identity.Instance, saved.ContainerInstance);
                Assert.IsTrue(reload.TryFromInstanceRecord(saved, out var recovered));
                Assert.IsTrue(fresh.Add(saved.ContainerPlacement, recovered));
            }
            CollectionAssert.AreEquivalent(inventory.Content.Values.Select(i => i.InstanceId).ToArray(),
                fresh.Content.Values.Select(i => i.InstanceId).ToArray());
            Assert.AreEqual(crystal.Id, fresh.Content[target.Instance].LowId);
            Assert.AreEqual(quality, fresh.Content[target.Instance].Quality);
            var retry = new TradeskillService(recipes, restarted.Actions, reload, templates, logger);
            foreach (var other in fresh.Content.Keys.Where(k => k != target.Instance))
                Assert.AreEqual(Outcome.NoRecipe, retry.TryCombineDrag(restarted.Player, SlotOf(other), target));
            Assert.AreEqual(0, restarted.Persistence.Calls);
            made++;

            Identity Add(int lowId, int highId, int ql)
            {
                var item = builder.CreateWithNewInstance(lowId, highId, ql, ItemSource.Loot);
                int slot = inventory.FindFreeSlot();
                Assert.IsTrue(inventory.Add(slot, item));
                world.Persistence.Rows.Add(item.InstanceId, item.ToRecord(inventory.Identity, slot, item.StackCount));
                item.IsPersisted = true;
                return SlotOf(slot);
            }
        }
        Assert.AreEqual((172, 8), (made, prepared));
    }

    static Identity SlotOf(int slot) => new() { Type = IdentityType.Inventory, Instance = slot };

    [TestMethod]
    public void PocketBossRefinerPreservesToolAndMaterialQuality()
    {
        var templates = RequirementMaskTests.Catalog;
        var recipes = CraftCatalog.Value;
        int refiner = templates.Templates.Single(t => t.Name == "Ancient Novictum Refiner").Id;
        int tested = 0;
        foreach (var recipe in recipes.Recipes.Where(r => r.Source.Contains(refiner) || r.Target.Contains(refiner)).OrderBy(r => templates.Require(r.Source.Contains(refiner) ? r.Target.First() : r.Source.First()).Quality))
        {
            var material = recipe.Source.Contains(refiner) ? recipe.Target : recipe.Source;
            int low = material.First(), high = material.Last();
            Assert.AreEqual(tested + 1, templates.Require(low).Quality);
            Assert.AreEqual(templates.Require(low).Name, templates.Require(high).Name);
            for (int ql = templates.Require(low).Quality; ql <= templates.Require(high).Quality; ql++)
            {
                using var world = new InventoryActionTests.World();
                var logger = new StubLogger();
                var builder = new ItemBuilder(templates, world.Ids, logger);
                var service = new TradeskillService(recipes, world.Actions, builder, templates, logger);
                var inventory = world.Player.Inventory.Inventory;
                var tool = builder.CreateWithNewInstance(refiner, refiner, 1, ItemSource.Loot);
                var raw = builder.CreateWithNewInstance(low, high, ql, ItemSource.Loot);
                foreach (var (slot, item) in new[] { (64, tool), (65, raw) })
                {
                    Assert.IsTrue(inventory.Add(slot, item));
                    world.Persistence.Rows.Add(item.InstanceId, item.ToRecord(inventory.Identity, slot, item.StackCount));
                    item.IsPersisted = true;
                }
                var reverse = ql == 1;
                Assert.AreEqual(Outcome.Combined, service.TryCombineDrag(world.Player,
                    SlotOf(reverse ? 65 : 64), SlotOf(reverse ? 64 : 65)), recipe.Key);
                Assert.AreEqual(Outcome.NoRecipe, service.TryCombineDrag(world.Player, SlotOf(64), SlotOf(65)));
                Assert.AreSame(tool, inventory.Content[64]);
                var result = inventory.Content.Values.Single(i => i != tool);
                Assert.AreEqual(("Subdued Flow of Novictum", ql), (result.Name, result.Quality));
                Assert.AreEqual(ql, world.Persistence.Rows[result.InstanceId].Quality);
                Assert.AreEqual((int)IdentityType.None, world.Persistence.Rows[raw.InstanceId].ContainerType);
                tested++;
            }
        }
        Assert.AreEqual(300, tested);
    }

    static NpcCharacter ChargingTarget(World world, Playfield field, Player player, Item vessel, string source, out int minimum)
    {
        var data = RequirementMaskTests.Data;
        var spawns = field.GetRequiredService<SpawnService>();
        var selector = vessel.Definition.Actions.Single(a => a.ActionType == (int)ActionType.ToUse).Requirements;
        int family = selector.Single(r => r.StatNumber == (int)CharacterStat.NPCFamily).Value;
        int requiredLevel = selector.Last(r => r.StatNumber == (int)CharacterStat.Level).Value + 1;
        NpcCharacter? fixture = null;
        Assert.IsTrue(data.TryResolveMobTemplate(source, 250, out var body));
        world.Fixture.Owner(field, () =>
        {
            fixture = spawns.SpawnMob(body, player.Position, level: 250, spawnHash: source, attachDefaultBrain: false);
            fixture.Stats.Set(CharacterStat.NPCFamily, family);
            fixture.Stats.Set(CharacterStat.Level, requiredLevel - 1);
            Assert.IsTrue(field.GetRequiredService<PlayfieldLocality>().IsVisibleTo(fixture, player));
        });
        Assert.IsNotNull(fixture);
        minimum = requiredLevel;
        return fixture;
    }

    [TestMethod]
    public void PocketBossNativeBoonRewardsChargeAtTheirSelectedLevelBoundary()
    {
        var boons = RequirementMaskTests.Catalog.Templates.Where(t =>
            t.Name?.StartsWith("Boon of Ergo - ", StringComparison.Ordinal) == true).ToArray();
        Assert.AreEqual(10, boons.Length);
        foreach (var boon in boons)
        {
            using var world = new World();
            var field = world.CreateField(4605, 4605);
            var player = world.Fixture.Player(field, 101);
            _ = Incarnator(world, field, player, 225);
            player.Stats.Set(CharacterStat.Profession, 12);
            player.Stats.Set(CharacterStat.MaterialCreation, 1500);
            player.Stats.Set(CharacterStat.SpaceTime, 1500);
            player.Stats.Set(CharacterStat.Expansion, 0);
            Assert.IsFalse(boon.MeetsActionRequirements(s => player.Stats.Get(s), ActionType.ToUse), boon.Name);
            player.Stats.Set(CharacterStat.Expansion, 2);
            Assert.IsTrue(boon.MeetsActionRequirements(s => player.Stats.Get(s), ActionType.ToUse), boon.Name);
            world.Fixture.Owner(field, () => Assert.IsTrue(ItemUseFunctions.SpawnItem(player, boon.SpellList[EventType.OnUse].Single())));
            var items = player.Inventory.Inventory.Content;
            var vessel = items.Single();
            Assert.AreEqual(boon.Quality, vessel.Value.Quality, boon.Name);
            var body = ChargingTarget(world, field, player, vessel.Value, "RBUU", out int minimum);
            var slot = SlotOf(vessel.Key);
            world.Use(field, player, slot, body.Identity);
            Assert.AreSame(vessel.Value, items.Single().Value, boon.Name);
            body.Stats.Set(CharacterStat.Level, minimum);
            world.Use(field, player, slot, body.Identity);
            var filled = items.Single().Value;
            Assert.AreEqual(("Crystal Filled by the Source", boon.Quality), (filled.Name, filled.Quality), boon.Name);
            Assert.AreEqual(1, player.Stats.GetOrZero(CharacterStat.CurrentNano));
        }
    }

    [TestMethod]
    [DataRow("RBUU")]
    [DataRow("UOAN")]
    public void PocketBossPurchaseLootCraftChargeAndSummon(string source)
    {
        using var shop = new ShadowlandsVendorAmmoTests.MerchantWorld(4872, 1);
        shop.Player.Stats.Set(CharacterStat.Cash, 100_000_000);
        var vendor = shop.Vendor("Yuttos Tools");
        shop.Open(vendor);
        var catalog = RequirementMaskTests.Catalog;
        int package = catalog.Templates.Single(t => t.Name == "Yuttos' Reinforced Container").Id;
        shop.Purchase(vendor, package);
        var purchase = shop.Receipts.Single().Inserts.Single();

        using var world = new World();
        var field = world.CreateField(4605, 4605);
        var player = world.Fixture.Player(field, shop.Player.Identity.Instance);
        Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.GmLevel));
        var device = Incarnator(world, field, player, 225);
        var inventory = player.Inventory.Inventory;
        var builder = field.GetRequiredService<IItemBuilder>();
        Assert.IsTrue(builder.TryFromInstanceRecord(purchase, out var purchased));
        Assert.IsTrue(inventory.Add(purchase.ContainerPlacement, purchased));
        world.Inventory.Items.Add(purchased.InstanceId, inventory.Identity);
        var box = SlotOf(purchase.ContainerPlacement);
        world.Inventory.Refuse = true;
        world.Use(field, player, box, player.Identity);
        Assert.AreSame(purchased, inventory.Content[box.Instance]);
        Assert.AreEqual(1, inventory.Content.Count);
        world.Inventory.Refuse = false;
        world.Use(field, player, box, player.Identity);
        var tool = inventory.Content.Values.Single();
        Assert.AreEqual("Ancient Novictum Refiner", tool.Name, world.LastError);

        var service = new TradeskillService(CraftCatalog.Value, field.GetRequiredService<InventoryActionService>(), builder, catalog, new StubLogger());
        var registry = field.GetRequiredService<DynelRegistry>();
        var spawns = field.GetRequiredService<SpawnService>();
        var data = RequirementMaskTests.Data;
        var previous = data.LoadedHashItems;
        try
        {
            var draw = new Random(734);
            data.InstallHashItems(HashItemCatalog.Parse(System.IO.File.ReadAllText(data.HashItemsPath), draw));
            var (crystal, program) = Crystals().Single(x => x.Item.Name.EndsWith("'Aesma Daeva'", StringComparison.Ordinal));
            var recipes = CraftCatalog.Value.Recipes.ToLookup(r => r.Result.LowId);
            var finish = recipes[crystal.Id].Single();
            var etch = recipes[finish.Target.Single()].Single();
            var dom = recipes[etch.Target.Single()].Single();
            var chi = recipes[dom.Target.Single()].Single();
            var pair = recipes[chi.Target.Single()].Single();
            var target = Hunt(source, i => i.LowId == pair.Target.Single());
            foreach (var stage in new[] { pair, chi, dom })
                target = Combine(Hunt(source, i => i.LowId == stage.Source.Single()), target, stage.Result.LowId);
            var raw = Hunt("ASDI", i => i.Name == "Cataclysmic Birth of Novictum" && i.Quality >= crystal.Quality);
            var refined = Combine(SlotOf(inventory.Content.Single(x => x.Value == tool).Key), raw,
                catalog.Templates.Single(t => t.Name == "Subdued Flow of Novictum" && t.Quality == 1).Id);

            // Run the native MP reward. The cast and tower population are separate acceptance boundaries.
            var boon = catalog.Templates.Single(t => t.Name == "Boon of Ergo - Enel-Roch");
            player.Stats.Set(CharacterStat.Profession, 12);
            player.Stats.Set(CharacterStat.MaterialCreation, 1500);
            player.Stats.Set(CharacterStat.SpaceTime, 1500);
            Assert.IsTrue(boon.MeetsActionRequirements(s => player.Stats.Get(s), ActionType.ToUse));
            world.Fixture.Owner(field, () => Assert.IsTrue(ItemUseFunctions.SpawnItem(player, boon.SpellList[EventType.OnUse].Single())));
            var vessel = inventory.Content.Single(p => p.Value.Name == "Unpolluted Crystal");
            Assert.AreEqual(250, vessel.Value.Quality);
            var slot = SlotOf(vessel.Key);
            player.Stats.Set(CharacterStat.CurrentNano, 500);
            world.Use(field, player, slot, device.Identity);
            Assert.AreSame(vessel.Value, inventory.Content[slot.Instance]);

            // A registry fixture supplies exactly the selected-object stats from ToUse. No canonical
            // tower actor has been established. Never weaken the production family or level predicates.
            var fixture = ChargingTarget(world, field, player, vessel.Value, source, out int minimum);
            world.Use(field, player, slot, fixture.Identity);
            Assert.AreSame(vessel.Value, inventory.Content[slot.Instance]);
            fixture.Stats.Set(CharacterStat.Level, minimum);
            Assert.IsTrue(vessel.Value.Definition.MeetsActionRequirements(s => player.Stats.Get(s), ActionType.ToUse,
                getTargetStat: s => fixture.Stats.GetOrZero(s)));
            world.Inventory.Refuse = true;
            world.Use(field, player, slot, fixture.Identity);
            Assert.AreSame(vessel.Value, inventory.Content[slot.Instance]);
            Assert.AreEqual(500, player.Stats.GetOrZero(CharacterStat.CurrentNano));
            world.Inventory.Refuse = false;
            world.Use(field, player, slot, fixture.Identity);
            Assert.AreEqual(1, player.Stats.GetOrZero(CharacterStat.CurrentNano),
                $"target={player.Target} expected={fixture.Identity} visible={field.GetRequiredService<PlayfieldLocality>().IsVisibleTo(fixture, player)} " +
                $"can={vessel.Value.CanStillUse(player)} quality={vessel.Value.Quality} items={string.Join(",", inventory.Content.Values.Select(i => i.Name))} {world.LastError}");
            var charged = inventory.Content.Single(p => p.Value.Name == "Crystal Filled by the Source");
            Assert.AreEqual(vessel.Value.Quality, charged.Value.Quality);
            player.Stats.Set(CharacterStat.NanoProgramming, 1320);
            player.Stats.Set(CharacterStat.QuantumFT, 990);
            var etched = Combine(SlotOf(charged.Key), target, etch.Result.LowId);
            var result = Combine(refined, etched, crystal.Id);
            Assert.AreEqual(crystal.Quality, inventory.Content[result.Instance].Quality);
            world.Use(field, player, result, device.Identity);
            var boss = Npcs(field, program.Hash).Single(n => n.SpawnSource == SpawnSource.Summoned);
            world.Fixture.Owner(field, () =>
            {
                var buff = player.Buffs.Single(b => b.Id == program.Nano);
                player.DrainExpiredBuffs(buff.ExpiresAtUtc.AddTicks(1));
                Assert.IsTrue(boss.ApplyDamage(player, boss.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
                boss.Tick(Character.CorpseSwapDelayMilliseconds / 1000d);
            });
            var remains = registry.Dynels().OfType<Corpse>().Single(c => c.Owner == boss.Identity);
            var drop = remains.Loot.EnumerateSlots().First(p => p.Value.Name.Contains(" Symbiant, ", StringComparison.Ordinal));
            var received = world.Loot(field, player, remains, drop.Value.LowId, drop.Key);
            Assert.AreSame(drop.Value, inventory.Content[received.Instance]);
            Assert.AreEqual(2, inventory.Content.Count);

            Identity Combine(Identity ingredient, Identity basis, int expected)
            {
                world.Fixture.Owner(field, () => Assert.AreEqual(Outcome.Combined, service.TryCombineDrag(player, ingredient, basis), expected.ToString()));
                return SlotOf(inventory.Content.Single(p => p.Value.LowId == expected).Key);
            }

            Identity Hunt(string hash, Func<Item, bool> select)
            {
                Assert.IsTrue(data.GetPlayfieldSpawns(field.ResourceId).Spawns.Any(p => p.HashText == hash && p.MinLevel <= 250 && p.MaxLevel >= 250));
                Assert.IsTrue(data.TryResolveMobTemplate(hash, 250, out var template));
                for (int attempt = 0; attempt < 200; attempt++)
                {
                    Corpse? corpse = null;
                    world.Fixture.Owner(field, () =>
                    {
                        var mob = spawns.SpawnMob(template, player.Position, level: 250, spawnHash: hash, attachDefaultBrain: false);
                        mob.WorldKillXpCaptured = true;
                        Assert.IsTrue(mob.ApplyDamage(player, mob.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
                        corpse = spawns.SpawnCorpse(mob, draw);
                    });
                    Assert.IsNotNull(corpse);
                    foreach (var entry in corpse.Loot.EnumerateSlots())
                        if (select(entry.Value))
                            return world.Loot(field, player, corpse, entry.Value.LowId, entry.Key);
                }
                throw new AssertFailedException(hash);
            }
        }
        finally
        {
            data.InstallHashItems(previous);
        }
    }
}
