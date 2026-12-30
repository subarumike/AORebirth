namespace ZoneEngine_New.Tests;

using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Pets;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.WorldSimulation;
using static ElderHallSpiritTests;

[TestClass]
[DoNotParallelize]
public sealed class NamedAppearanceTests
{
    static readonly Lazy<GameDataStore> Data = new(() => new GameDataStore(new StubLogger()));

    static readonly Lazy<ItemTemplateCatalog> Templates = new(() =>
    {
        var templates = new ItemTemplateCatalog(Data.Value, new StubLogger());
        Data.Value.LoadedNpcTemplates.ValidateHandReferences(templates);
        return templates;
    });

    [TestMethod]
    [DataRow("GHCM", 6061, 269712, 219, 4200750, 0x0A0A72DB)]
    [DataRow("TCKA", 6017, 251781, 137, 2800000, 0x0A2A7253)]
    public void PlacedBossPublishesMeasuredAppearance(string hash, int field, int body, int scale, int maximum, int flags)
    {
        var point = Data.Value.GetPlayfieldSpawns(field).Spawns.Single(s => s.HashText == hash);
        Assert.AreEqual(300, point.MinLevel);
        using var world = Spawn(point.NpcTemplateHash ?? hash, point.MinLevel, field, out var npc);
        var packet = RoundTrip(npc.BuildSpawnMessage());
        Assert.AreEqual((uint)body, packet.MonsterData);
        Assert.AreEqual((short)scale, packet.MonsterScale);
        Assert.AreEqual(maximum, packet.Health);
        Assert.AreEqual(flags, (int)packet.Flags);
        Assert.AreEqual(0x10081201, (int)packet.CharacterFlags);
        Assert.AreEqual((short)0, packet.Expansions);
        Assert.IsNull(packet.OwnerInstance);
        Assert.AreEqual(0, packet.Flags2);
        CollectionAssert.AreEqual(Enumerable.Range(0, 5).ToArray(), packet.Textures.Select(t => t.Place).ToArray());
        Assert.IsTrue(packet.Textures.All(t => t.Id == 0 && t.Unknown == 0));
        Assert.IsTrue(packet.TextureOverrides.All(t => t.Unknown1 == 0 && t.Unknown2 == 1));
        if (hash == "TCKA")
        {
            Assert.AreEqual(0, packet.Meshes.Length);
            Assert.AreEqual(0, npc.BuildWeaponInstanceMessages().Count);
            Assert.AreEqual(("bug", 276977), Materials(packet).Single());
            AssertTags(npc, "UOPR", "QIDK");
            return;
        }

        CollectionAssert.AreEqual(new[] { ("arms", 278689), ("feet", 278599), ("hands", 278596),
            ("legs", 278692), ("body", 278690) }, Materials(packet));
        CollectionAssert.AreEqual(new[] { (0, 278822, 2), (0, 40694, 4), (1, 244919, 2), (5, 278825, 0) },
            packet.Meshes.Select(m => ((int)m.Position, (int)m.Id, (int)m.Layer)).ToArray());
        AssertTags(npc, "CPDH", "GHNV");

        // Snapshot state after 750 missing HP. It must not become permanent spawn damage.
        npc.Stats.Set(CharacterStat.Health, 4200000);
        var injured = RoundTrip(npc.BuildSpawnMessage());
        Assert.AreEqual(4200750, injured.Health);
        Assert.AreEqual(4200000, injured.Health - injured.HealthDamage);
    }

    [TestMethod]
    [DataRow("GHCM", 300, 244802, 300, 30, 235, 235, 201327619)]
    [DataRow("AYGA", 220, 258219, 100, -1, 420, 100, 134218785)]
    [DataRow("CEGU", 215, 273306, 200, -1, 235, 235, 1025)]
    [DataRow("XABO", 300, 280460, 250, 20, 420, 100, -1069545981)]
    public void HandPublishesOnlyTheDeclaredStats(string hash, int level, int item, int ql, int energy,
        int attack, int recharge, int flags)
    {
        using var world = Spawn(hash, level, 6015, out var npc);
        var hand = npc.BuildWeaponInstanceMessages().Single();
        Assert.AreEqual(npc.Identity, hand.Owner);
        Assert.AreEqual((short)0x106, hand.Unknown2);
        CollectionAssert.AreEqual(new[] { 0, 23, 701, 702, 703, 412, 26, 294, 210 },
            hand.Stats.Select(t => (int)t.Value1).ToArray());
        CollectionAssert.AreEqual(new[] { flags, item, ql, item, item, 1, energy, attack, recharge },
            hand.Stats.Select(t => unchecked((int)t.Value2)).ToArray());
        npc.Rebase();
        Assert.AreEqual(hand.Identity, npc.BuildWeaponInstanceMessages().Single().Identity);
        if (hash == "CEGU")
            AssertTags(npc, "ISDL", "SCSG");
        if (hash != "AYGA")
            return;

        Assert.IsNull(npc.VisualRightHand);
        Assert.AreEqual(5, npc.Weapons.Count);
        Assert.IsTrue(npc.Weapons.Values.All(w => w.VisualHand == null && w.RangeSource == w.Item));
        AssertTags(npc, "AILG", "QNVP", "XPNX", "SFVS");
        foreach (var (tag, slot) in new[] { ("AILG", 4), ("QNVP", 3), ("XPNX", 2), ("SFVS", 1) })
        {
            var weapon = npc.Weapons.Values.Single(w => w.SawTagName == tag);
            Assert.AreEqual(slot, weapon.WireSlot);
            Assert.AreEqual(weapon.SawTag, AttackInfoRules.ResolveWeaponInstance(weapon, weapon.Item, false));
        }
        var unlisted = npc.Weapons.Values.Single(w => w.SawTagName == "KAFD");
        Assert.AreEqual(-1, unlisted.WireSlot);
        Assert.AreEqual(0, AttackInfoRules.ResolveWeaponInstance(unlisted, unlisted.Item, false));
    }

    [TestMethod]
    public void OwnedAppearanceUsesTheCurrentOwnerAndLeavesUnrelatedActorsAlone()
    {
        using var world = Spawn("CEGU", 215, 8020, out var npc);
        var owner = world.First;
        npc.Stats.Set(CharacterStat.PetMaster, owner.Identity.Instance);
        npc.BindPet(new PetController(owner, 1, "CEGU", 215, null));
        foreach (short expansions in new short[] { 507, 1199 })
        {
            owner.Stats.Set(CharacterStat.Expansion, expansions);
            var packet = RoundTrip(npc.BuildSpawnMessage());
            Assert.AreEqual(owner.Identity.Instance, packet.OwnerInstance);
            Assert.AreEqual(expansions, packet.Expansions);
        }
        npc.UnbindPet();
        npc.Stats.Set(CharacterStat.PetMaster, 0);
        Assert.AreEqual((short)0, RoundTrip(npc.BuildSpawnMessage()).Expansions);
        Assert.IsTrue(Data.Value.LoadedNpcTemplates.TryResolve("TCKA", 299, out var other));
        Assert.IsFalse(other.PreserveEmptyTextureSlots);
        Assert.IsNull(other.PublishedCharacterFlags);
        Assert.IsNull(other.RightHand);
    }

    [TestMethod]
    [DataRow("CTSN", 0x108, 245998, 241, 1027, 245991, 4)]
    [DataRow("THCY", 0x106, 302624, 1, -2147478495, 0, 3)]
    [DataRow("CUSC", 0x106, 293914, 300, -1002437087, 213081, 3)]
    [DataRow("CUEL", 0x106, 302841, 215, 67109889, 155527, 3)]
    [DataRow("ANVF", 0x106, 160031, 1, 67109921, 160016, 3)]
    public void PyramidHandAttachmentKeepsItsPacketAndDoesNotArmAnAttack(
        string hash, int slot, int item, int quality, int flags, int mesh, int attacks)
    {
        using var world = Spawn(hash, 300, 8020, out var npc);
        var packet = RoundTrip(npc.BuildSpawnMessage());
        var hand = npc.BuildWeaponInstanceMessages().Single();
        Assert.AreEqual(npc.Identity, hand.Owner);
        Assert.AreEqual((short)slot, hand.Unknown2);
        bool left = slot == 0x108;
        CollectionAssert.AreEqual(left ? new[] { 0, 23, 701, 702, 703, 412, 26 }
                : new[] { 0, 23, 701, 702, 703, 412, 26, 294, 210 },
            hand.Stats.Select(t => (int)t.Value1).ToArray());
        CollectionAssert.AreEqual(left ? new[] { flags, item, quality, item, item, 1, -1 }
                : new[] { flags, item, quality, item, item, 1, -1, 430, 430 },
            hand.Stats.Select(t => unchecked((int)t.Value2)).ToArray());
        var drawn = packet.Meshes.Where(m => m.Position is 1 or 2).ToArray();
        if (mesh == 0)
            Assert.AreEqual(0, drawn.Length);
        else
            Assert.AreEqual((left ? 2 : 1, mesh, 2),
                ((int)drawn.Single().Position, (int)drawn.Single().Id, (int)drawn.Single().Layer));
        Assert.IsNull(npc.VisualRightHand);
        Assert.AreEqual(attacks, npc.Weapons.Count);
        Assert.IsTrue(npc.Weapons.Values.All(w => w.VisualHand == null && w.RangeSource == w.Item));
        string[] tags = hash switch
        {
            "THCY" => ["QFHP", "XDGU", "HFRV"],
            "CTSN" => ["PBOK", "VYXJ", "DSGI", "GMHZ"],
            _ => ["PBOK", "VYXJ", "DSGI"]
        };
        AssertTags(npc, tags);
        for (int i = 0; i < tags.Length; i++)
            Assert.AreEqual(tags.Length - i - (left ? 1 : 0),
                npc.Weapons.Values.Single(w => w.SawTagName == tags[i]).WireSlot);
        npc.Rebase();
        Assert.AreEqual(hand.Identity, npc.BuildWeaponInstanceMessages().Single().Identity);
        AssertTags(npc, tags);
    }

    [TestMethod]
    [DataRow("DGYP", 25)]
    [DataRow("CLRS", 200)]
    [DataRow("RNUG", 160)]
    [DataRow("SRMS", 300)]
    [DataRow("TUYF", 300)]
    [DataRow("UIBU", 250)]
    public void CharacterBit17DoesNotInsertAnotherNpcByte(string hash, int level)
    {
        using var world = Spawn(hash, level, 6017, out var npc);
        var original = npc.BuildSpawnMessage();
        Assert.IsTrue(original.CharacterFlags.HasFlag(CharacterFlags.Tower));
        var packet = RoundTrip(original);
        Assert.AreEqual((short)level, packet.Level);
        Assert.AreEqual(original.Health, packet.Health);
        Assert.AreEqual(original.MonsterData, packet.MonsterData);
    }

    [TestMethod]
    [DataRow("\"Meshes\":[null]")]
    [DataRow("\"AppearanceFlags\":\"HasHeadMesh\"")]
    [DataRow("\"PublishedWeaponTags\":[\"ABCD\"]")]
    [DataRow("\"RightHandLayer\":2,\"RightHand\":{\"LowId\":2,\"HighId\":2,\"AttackDelay\":30,\"RechargeDelay\":50}")]
    [DataRow("\"LeftHandLayer\":2")]
    [DataRow("\"LeftHandLayer\":2,\"LeftHand\":{\"LowId\":2,\"HighId\":2}")]
    [DataRow("\"LeftHandLayer\":2,\"LeftHand\":{\"LowId\":2,\"HighId\":2,\"AttachmentQuality\":10,\"AttackDelay\":30}")]
    [DataRow("\"RightHandLayer\":2,\"RightHand\":{\"LowId\":2,\"HighId\":2,\"AttackDelay\":30,\"RechargeDelay\":50,\"AttachmentQuality\":1,\"Meshless\":true}")]
    public void InvalidPublicationFailsCatalogLoad(string fields)
    {
        string json = $$$"""
            {"TEST":{"Templates":[{"Level":1,"Name":"Test"}],"ExactLevels":{"1":{ {{{fields}}} } } }}
            """;
        Assert.ThrowsExactly<JsonException>(() => NpcTemplateCatalog.Parse(json));
    }

    static (string, int)[] Materials(SimpleCharFullUpdateMessage packet)
        => packet.TextureOverrides.Select(t => (t.Material.TrimEnd('\0'), t.Texture)).ToArray();

    static void AssertTags(NpcCharacter npc, params string[] expected)
        => CollectionAssert.AreEqual(expected, npc.BuildSpecialAttackWeaponMessage().Specials.Select(s => s.Unknown4).ToArray());

    static TriggerTestWorld Spawn(string hash, int level, int field, out NpcCharacter npc)
    {
        var data = Data.Value;
        var logger = new StubLogger();
        var templates = Templates.Value;
        var items = new ItemBuilder(templates, new StubInstanceIdAllocator(), logger);
        var world = new TriggerTestWorld(items: items, data: data, templates: templates, playfieldId: field);
        world.Playfield.GetRequiredService<WorldSimulationAccess>().Instance = null;
        var spawn = new SpawnService(world.Playfield.GetRequiredService<IServiceProvider>(), world.Registry,
            logger, world.Playfield, Unused<PlayfieldManager>(), data, items,
            world.Playfield.GetRequiredService<HashItemMinter>(), world.Playfield.GetRequiredService<InventoryFlushService>(),
            Unused<TradeService>(), Unused<CharacterSnapshotService>());
        npc = spawn.SpawnBranches(hash, new(100, 30, 100), level: level).Single();
        return world;
    }

    static T Unused<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
}
