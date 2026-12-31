namespace ZoneEngine_New.Tests;

using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Serialization;
using SmokeLounge.AOtomation.Messaging.Serialization.Serializers.Custom;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.WorldSimulation;
using Reader = SmokeLounge.AOtomation.Messaging.Serialization.StreamReader;
using Writer = SmokeLounge.AOtomation.Messaging.Serialization.StreamWriter;

[TestClass]
[DoNotParallelize]
public sealed class ElderHallSpiritTests
{
    static readonly Lazy<GameDataStore> Data = new(() => new GameDataStore(new StubLogger()));

    [TestMethod]
    public void EntryPlacementPublishesOneHealthySpiritPerInstance()
    {
        var data = Data.Value;
        var point = data.GetPlayfieldSpawns(6015).Spawns.Single(p => p.HashText == "XRSI");
        Assert.AreEqual(250, point.MinLevel);
        Assert.AreEqual(250, point.MaxLevel);
        var logger = new StubLogger();
        var templates = new ItemTemplateCatalog(data, logger);
        var items = new ItemBuilder(templates, new StubInstanceIdAllocator(), logger);
        foreach (int instance in new[] { 10001, 10002 })
        {
            using var world = new TriggerTestWorld(items: items, data: data, templates: templates,
                playfieldId: 6015, runtimeInstanceId: instance);
            world.Playfield.GetRequiredService<WorldSimulationAccess>().Instance = null;
            var spawn = new SpawnService(world.Playfield.GetRequiredService<IServiceProvider>(), world.Registry,
                logger, world.Playfield, Unused<PlayfieldManager>(), data, items,
                world.Playfield.GetRequiredService<HashItemMinter>(),
                world.Playfield.GetRequiredService<InventoryFlushService>(), Unused<TradeService>(),
                Unused<CharacterSnapshotService>());
            var npc = spawn.SpawnBranches(point.NpcTemplateHash ?? point.HashText,
                new(point.Position[0], point.Position[1], point.Position[2]), level: point.MinLevel).Single();
            Assert.AreEqual("XRSI", npc.MobTemplate!.Hash);
            var packet = RoundTrip(npc.BuildSpawnMessage());
            string snapshot = $"HP {packet.Health - packet.HealthDamage}/{packet.Health}, speed {packet.RunSpeedBase}, "
                + $"flags {(int)packet.CharacterFlags:X8}, expansions {packet.Expansions}, "
                + $"textures {packet.Textures.Length}, overrides {packet.TextureOverrides.Length}, buffs {npc.Buffs.Count}";
            Console.WriteLine(snapshot);
            Assert.AreEqual(160000, packet.Health, snapshot);
            Assert.AreEqual(0, packet.HealthDamage);
            Assert.AreEqual((short)3300, packet.RunSpeedBase);
            Assert.AreEqual("Xan Spirit of Redemption", packet.Name);
            Assert.AreEqual(217022u, packet.MonsterData);
            Assert.AreEqual((short)250, packet.Level);
            Assert.AreEqual((short)115, packet.MonsterScale);
            Assert.AreEqual((short)31, packet.VisualFlags);
            Assert.AreEqual((short)0, packet.AccountFlags);
            Assert.AreEqual((SimpleCharFullUpdateFlags)0x022A6253, packet.Flags);
            Assert.AreEqual(1995u, packet.Appearance.Value);
            Assert.AreEqual(0, packet.Flags2);
            Assert.AreEqual((byte)0, packet.VisibleTitle);
            Assert.AreEqual((short)0, ((SimpleNpcInfo)packet.CharacterInfo).LosHeight);
            Assert.AreEqual(0x10081201, (int)packet.CharacterFlags);
            Assert.AreEqual((short)0, packet.Expansions);
            Assert.AreEqual((short)3, ((SimpleNpcInfo)packet.CharacterInfo).Family);
            Assert.IsTrue(packet.Flags.HasFlag(SimpleCharFullUpdateFlags.HasExtendedTextures));
            CollectionAssert.AreEqual(new[] { ("arms", 118179), ("feet", 164804), ("hands", 8712),
                    ("legs", 22638), ("body", 118176) },
                packet.TextureOverrides.Select(t => (t.Material, t.Texture)).ToArray());
            Assert.IsTrue(packet.TextureOverrides.All(t => t.Unknown1 == 0 && t.Unknown2 == 0));
            CollectionAssert.AreEqual(Enumerable.Range(0, 5).ToArray(), packet.Textures.Select(t => t.Place).ToArray());
            Assert.IsTrue(packet.Textures.All(t => t.Id == 0 && t.Unknown == 0));
            Assert.AreEqual(0, packet.Meshes.Length);
            CollectionAssert.AreEquivalent(new[] { 144744, 144742, 281025, 275628 },
                npc.Equipment.Content.Values.Select(i => i.LowId).ToArray());
            npc.Rebase();
            foreach (var (stat, value) in new[] { (CharacterStat.Health, 160000),
                (CharacterStat.MaxHealth, 160000), (CharacterStat.RunSpeed, 3300) })
            {
                Assert.AreEqual(value, npc.MobTemplate.Stats[(int)stat]);
                Assert.AreEqual(value, npc.Stats.GetOrZero(stat, StatDetail.Base));
                Assert.AreEqual(value, npc.Stats.GetOrZero(stat));
            }
        }
    }

    [TestMethod]
    [DataRow("\"Textures\":{\"0\":-1}")]
    [DataRow("\"Textures\":{\"-1\":0}")]
    [DataRow("\"TextureOverrides\":[null]")]
    [DataRow("\"TextureOverrides\":[{\"Material\":\"arms\",\"Texture\":0}]")]
    [DataRow("\"TextureOverrides\":[{\"Material\":\"\",\"Texture\":1}]")]
    public void InvalidMeasuredTexturesRejectTheCatalog(string appearance)
    {
        string json = $$$"""
            {"TEST":{"Templates":[{"Level":1,"Name":"Test"}],
                     "ExactLevels":{"1":{"Stats":{},{{{appearance}}} }} }}
            """;
        Assert.ThrowsExactly<JsonException>(() => NpcTemplateCatalog.Parse(json));
    }

    [TestMethod]
    public void ExactAppearancePreservesExistingStatAndLootResolution()
    {
        var catalog = Data.Value.LoadedNpcTemplates;

        // These older ExactLevels rows have no appearance fields. Their nested
        // stats and loot were never overrides in the public resolver.
        foreach (string hash in new[] { "AKKH", "CHKZ", "CZKH", "IAKA" })
            Check(hash, 190, hasExactStats: false);
        Check("ALLR", 125, hasExactStats: false);
        Check("ATDE", 1, hasExactStats: false);

        foreach (string hash in new[] { "S7DO", "S7DB", "S7GS", "S7ME", "S7IS", "S7LS", "S7IG", "S7AD" })
            Check(hash, 231, hasExactStats: true);

        void Check(string hash, int level, bool hasExactStats)
        {
            Assert.IsTrue(catalog.TryGetLeaf(hash, out var leaf), hash);
            var bands = new NpcTemplateCatalog(new(), new() { [hash] = new(hash, leaf.Bands) })
            {
                CombatRules = catalog.CombatRules
            };
            Assert.IsTrue(bands.TryResolve(hash, level, out var expected), hash);
            Assert.IsTrue(catalog.TryResolve(hash, level, out var actual), hash);

            // Reconstruct the original order from the current bands and public stat map.
            Assert.AreEqual(hasExactStats, leaf.ExactLevelStats.TryGetValue(level, out var stats), hash);
            if (stats != null)
                foreach (var (stat, value) in stats)
                    expected.Stats[stat] = value;

            CollectionAssert.AreEquivalent(expected.Stats.ToArray(), actual.Stats.ToArray(), hash);
            Assert.AreEqual(JsonSerializer.Serialize(expected.ItemTable), JsonSerializer.Serialize(actual.ItemTable), hash);
            Assert.IsFalse(actual.PreserveEmptyTextureSlots || actual.FullUpdateUnknownFlag2, hash);
            Assert.IsNull(actual.RightHand, hash);
            Assert.IsNull(actual.LeftHand, hash);
            Assert.IsTrue(actual.PublishedWeaponTags.IsEmpty, hash);
        }
    }

    [TestMethod]
    public void MeasuredPointsPreserveOtherSpiritLevelsAndSummonVitals()
    {
        var catalog = Data.Value.LoadedNpcTemplates;
        Assert.IsTrue(catalog.TryGetLeaf("XRSI", out var leaf));
        var curve = new NpcTemplateCatalog(new(), new() { ["XRSI"] = new("XRSI", leaf.Bands) });
        for (int level = 1; level <= 300; ++level)
        {
            if (level == 250) continue;
            Assert.IsTrue(curve.TryResolve("XRSI", level, out var expected));
            Assert.IsTrue(catalog.TryResolve("XRSI", level, out var actual));
            Assert.IsFalse(actual.FullUpdateUnknownFlag2 || actual.PreserveEmptyTextureSlots);
            Assert.AreEqual(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(actual), $"XRSI {level}");
        }
        foreach (string hash in new[] { "FPSA", "SPOX", "SXON" })
        {
            Assert.IsTrue(catalog.TryResolve(hash, 250, out var other));
            // Only the placed Watchful Spirit has its own measured level-250 profile.
            Assert.AreEqual(hash == "SPOX", other.FullUpdateUnknownFlag2, hash);
            Assert.AreEqual(hash == "SPOX", other.PreserveEmptyTextureSlots, hash);
            Assert.AreEqual(217022, other.Stats[(int)CharacterStat.MonsterData]);
            Assert.AreEqual(hash == "SPOX" ? 160000 : 252454, other.Stats[(int)CharacterStat.MaxHealth], hash);
            Assert.AreEqual(hash == "SPOX" ? 3300 : 2632, other.Stats[(int)CharacterStat.RunSpeed], hash);
            Assert.AreEqual(hash == "SPOX" ? 5 : 0, other.TextureOverrides.Count, hash);
            Assert.IsTrue(catalog.TryResolve(hash, 300, out var summoned));
            Assert.AreEqual(hash == "SPOX" ? 373333 : 373334, summoned.Stats[(int)CharacterStat.MaxHealth], hash);
            Assert.AreEqual(3300, summoned.Stats[(int)CharacterStat.RunSpeed], hash);
        }
    }

    static T Unused<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    internal static SimpleCharFullUpdateMessage RoundTrip(SimpleCharFullUpdateMessage packet)
    {
        var context = new SerializationContext(new SerializerResolverBuilder<MessageBody>().Build());
        var codec = new SimpleCharFullUpdateSerializer();
        using var bytes = new MemoryStream();
        using var writer = new Writer(bytes);
        using var reader = new Reader(bytes);
        writer.Position = 16;
        codec.Serialize(writer, context, packet);
        reader.Position = 16;
        var decoded = (SimpleCharFullUpdateMessage)codec.Deserialize(reader, context);
        Assert.IsTrue(decoded.TailFullyDecoded);
        return decoded;
    }
}
