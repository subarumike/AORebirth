namespace ZoneEngine_New.Tests;

using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Serialization;
using SmokeLounge.AOtomation.Messaging.Serialization.Serializers.Custom;
using ZoneEngine_New.Core.Entities;
using Writer = SmokeLounge.AOtomation.Messaging.Serialization.StreamWriter;
using Reader = SmokeLounge.AOtomation.Messaging.Serialization.StreamReader;

public sealed partial class AdonisCorpseLootTests
{
    [TestMethod]
    [TestCategory("AdonisAppearanceWire")]
    [DataRow("LRDR")] [DataRow("LRDY")] [DataRow("SIDY")]
    [DataRow("SKDY")] [DataRow("SKDA")] [DataRow("MODY")]
    [DataRow("MODA")] [DataRow("SADR")] [DataRow("STDY")]
    public void EveryDryadBossBandPublishesTheCapturedExtendedTexture(string hash)
    {
        using var world = new World(After.Value, Items.Value);
        var context = new SerializationContext(new DebuggingSerializerResolverBuilder<MessageBody>().Build());
        foreach (int level in new[] { 140, 150, 160 })
        {
            var npc = world.Spawn(hash, level);
            Assert.AreEqual(209068, npc.Stats.GetOrZero(CharacterStat.MonsterData));
            var message = npc.BuildSpawnMessage();
            using var bytes = new MemoryStream();
            using var writer = new Writer(bytes);
            using var reader = new Reader(bytes);
            writer.Position = 16;
            new SimpleCharFullUpdateSerializer().Serialize(writer, context, message);
            bytes.Position = 16;
            var decoded = (SimpleCharFullUpdateMessage)new SimpleCharFullUpdateSerializer().Deserialize(reader, context);
            Assert.IsTrue(decoded.TailFullyDecoded, hash);
            Assert.IsTrue(decoded.Flags.HasFlag(SimpleCharFullUpdateFlags.HasExtendedTextures));
            Assert.AreEqual(1, decoded.TextureOverrides.Length);
            var texture = decoded.TextureOverrides.Single();
            Assert.AreEqual("Swampy_tpage", texture.Material);
            Assert.AreEqual(208953, texture.Texture);
            Assert.AreEqual(0, texture.Unknown1);
            Assert.AreEqual(1, texture.Unknown2);
            Assert.AreEqual(209068u, decoded.MonsterData);
            Assert.AreEqual((short)level, decoded.Level);
        }
    }

    [TestMethod]
    [TestCategory("AdonisHecklerEquipment")]
    [DataRow("MSOR")] [DataRow("MLOE")]
    public void MissingHecklerTablesHaveNoAlternativeEquipmentLootSource(string hash)
    {
        using var world = new World(Before.Value, Items.Value);
        var npc = world.Spawn(hash, 210);
        Assert.AreEqual(171, npc.Stats.GetOrZero(CharacterStat.NPCFamily));
        Assert.AreEqual(0, npc.MobTemplate!.ItemTable.Count);
        Assert.AreEqual(0, npc.Equipment.Content.Values.SelectMany(EquipmentLoot.SpawnFunctions).Count());
        Assert.AreEqual(0, npc.CarriedLoot.Count);
    }
}
