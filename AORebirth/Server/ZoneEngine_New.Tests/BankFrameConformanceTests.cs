namespace ZoneEngine_New.Tests;

using System;
using System.Buffers.Binary;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Network;

[TestClass]
public sealed class BankFrameConformanceTests
{
    const int LastSlot = 101;

    // Independent synthetic words. 026 n3.343c287f and 028 G+72518 -> +125baa -> +2a5db
    // consume exactly the scaled sparse rows. G+125b40 supplies the 102-place bank.
    readonly record struct Row(int Placement, int Flags, int Count, int Type, int Instance, int Low, int High, int Quality);

    [TestMethod]
    public void EmptyBankEndsAtTheScaledZeroAndNamesTheOpeningCharacter()
    {
        using var world = new TriggerTestWorld();
        var owner = world.AddPlayer(0x11223344);
        var frame = Open(owner, world.First);
        CollectionAssert.AreEqual(Convert.FromHexString(
            "DFDF000A000100210000000011223344" +
            "343C287F0000C3501122334401000003F1"), frame);
    }

    [TestMethod]
    public void SparseBankPreservesSlotsContainerIdentityAndUnsignedStackBitsOnReopen()
    {
        using var world = new TriggerTestWorld();
        var owner = world.Second;
        var first = new Row(0, 0xA1, 3, 0, 0x01234567, 0x11223, 0x23456, 17);
        var middle = new Row(37, 0xA2, 1, 51017, 0x12345678, 0x34567, 0x34567, 1);
        var last = new Row(LastSlot, 0xA1, 50000, 0, 0x23456789, 0x45678, 0x56789, 256);
        Add(owner, last);
        Add(owner, first);
        Add(owner, middle);
        for (int i = 0; i < 2; i++)
        {
            var frame = Open(owner, world.First);
            ReadFrame(frame, owner.Identity.Instance, [first, middle, last]);
        }
        CollectionAssert.AreEqual(new[] { 0, 37, LastSlot }, owner.Inventory.Bank.Content.Keys.Order().ToArray());
    }

    [TestMethod]
    public void FinalLegalPlacementAloneProducesExactlyOneSparseRow()
    {
        using var world = new TriggerTestWorld();
        var row = new Row(LastSlot, 0xA2, 1, 51017, 0x10203040, 81770, 81770, 1);
        Add(world.First, row);
        ReadFrame(Open(world.First, world.Second), world.First.Identity.Instance, [row]);
    }

    [TestMethod]
    [DataRow(97, 3121)]
    [DataRow(102, 3281)]
    public void CapturedRowCountAndFullBankEndAtTheLastReservedWord(int count, int bodyBytes)
    {
        using var world = new TriggerTestWorld();
        var expected = Enumerable.Range(0, count).Select(i =>
            new Row(i == count - 1 ? LastSlot : i, 0xA1, i + 1, 0, 10000 + i, 11000 + i, 12000 + i, i + 1)).ToArray();
        foreach (var row in expected.Reverse())
            Add(world.First, row);
        var frame = Open(world.First, world.Second);
        Assert.AreEqual(16 + bodyBytes, frame.Length);
        ReadFrame(frame, world.First.Identity.Instance, expected);
    }

    static void Add(Player owner, Row row)
    {
        var item = TestWorld.CreateItem(row.Low, row.High, row.Quality, instanceId: row.Instance, stackCount: row.Count);
        item.Identity = new Identity
        {
            Type = row.Type == 51017 ? IdentityType.Backpack : IdentityType.None,
            Instance = row.Instance
        };
        item.ApplyContainerIdentityIfBag();
        Assert.IsTrue(owner.Inventory.Bank.Add(row.Placement, item));
    }

    static byte[] Open(Player owner, Player observer)
    {
        var session = (RecordingZoneSession)owner.Session!;
        var other = (RecordingZoneSession)observer.Session!;
        session.Sent.Clear();
        other.Sent.Clear();
        owner.Inventory.Bank.IsHydrated = true;
        var terminal = RequirementMaskTests.Catalog.Require(116807);
        var spell = terminal.SpellList[EventType.OnUse].Single(s => s.Is(FunctionType.OpenBank));
        Assert.IsTrue(ItemUseFunctions.TryExecute(terminal.Id, owner, owner, spell,
            new StubInventoryRepository(), new ItemBuilder(RequirementMaskTests.Catalog, new StubLogger()),
            sourceTemplate: terminal));
        var bank = session.Sent.OfType<BankMessage>().Single();
        Assert.IsFalse(other.Sent.OfType<BankMessage>().Any());
        return new ZoneMessageCodec().Serialize(bank, sender: 0, receiver: owner.Identity.Instance);
    }

    static void ReadFrame(byte[] frame, int owner, Row[] expected)
    {
        // Read the packet independently of AOtomation's attributes, writer and reader.
        int Half(int offset) => BinaryPrimitives.ReadUInt16BigEndian(frame.AsSpan(offset, 2));
        int Word(int offset) => BinaryPrimitives.ReadInt32BigEndian(frame.AsSpan(offset, 4));
        Assert.AreEqual(0xDFDF, Half(0));
        Assert.AreEqual(10, Half(2));
        Assert.AreEqual(1, Half(4));
        Assert.AreEqual(frame.Length, Half(6));
        Assert.AreEqual(0, Word(8));
        Assert.AreEqual(owner, Word(12));
        Assert.AreEqual(0x343C287F, Word(16));
        Assert.AreEqual(50000, Word(20));
        Assert.AreEqual(owner, Word(24));
        Assert.AreEqual((byte)1, frame[28]);
        Assert.AreEqual((expected.Length + 1) * 1009, Word(29));

        int cursor = 33;
        foreach (var row in expected)
        {
            Assert.IsTrue(frame.Length - cursor >= 32);
            Assert.AreEqual(row, new Row(Word(cursor), Half(cursor + 4), Half(cursor + 6),
                Word(cursor + 8), Word(cursor + 12), Word(cursor + 16), Word(cursor + 20), Word(cursor + 24)));
            Assert.AreEqual(0, Word(cursor + 28));
            cursor += 32;
        }
        Assert.AreEqual(cursor, frame.Length, "Bank 343C287F must end immediately after the sparse list.");
    }
}
