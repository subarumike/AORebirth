namespace ZoneEngine_New.Tests;

using System;
using System.IO;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Serialization;

using PacketReader = SmokeLounge.AOtomation.Messaging.Serialization.StreamReader;
using PacketWriter = SmokeLounge.AOtomation.Messaging.Serialization.StreamWriter;

[TestClass]
public sealed class KnubotProtocolTests
{
    // Synthetic subjects and text, big-endian field order from Investigation 024, KnuBot v2.
    static readonly Identity Npc = new() { Type = IdentityType.CanbeAffected, Instance = 2 };

    static T CheckBody<T>(T message, string key, string suffix) where T : N3Message
    {
        message.Identity = new Identity { Type = IdentityType.CanbeAffected, Instance = 1 };
        message.Unknown = 0;
        byte[] expected = Convert.FromHexString(key + "0000C350000000010000020000C35000000002" + suffix);
        var resolver = new SerializerResolverBuilder<MessageBody>().Build();
        var serializer = resolver.GetSerializer(typeof(T));
        using var output = new MemoryStream();
        using var writer = new PacketWriter(output);
        serializer.Serialize(writer, new SerializationContext(resolver), message);
        CollectionAssert.AreEqual(expected, output.ToArray(), typeof(T).Name);
        using var input = new MemoryStream(expected);
        using var reader = new PacketReader(input);
        var decoded = (T)serializer.Deserialize(reader, new SerializationContext(resolver));
        Assert.AreEqual(input.Length, input.Position, typeof(T).Name);
        return decoded;
    }

    [TestMethod]
    public void AppendEndsAtTheLastTextByte()
    {
        var result = CheckBody(new KnuBotAppendTextMessage { Target = Npc, Unknown1 = 2, Unknown2 = 0, Text = "Hi" },
            "5D70532A", "00000000000000024869");
        Assert.AreEqual("Hi", result.Text);
    }

    [TestMethod]
    [DataRow("", "00000000")]
    [DataRow("Bye!", "0000000442796521")]
    public void CloseCarriesCountedTextAfterDelay(string text, string extent)
    {
        var result = CheckBody(new KnuBotCloseChatWindowMessage { Target = Npc, Unknown1 = 2, Seconds = 7, Text = text },
            "270A4C62", "00000007" + extent);
        Assert.AreEqual(7, result.Seconds);
        Assert.AreEqual(text, result.Text);
    }
}
