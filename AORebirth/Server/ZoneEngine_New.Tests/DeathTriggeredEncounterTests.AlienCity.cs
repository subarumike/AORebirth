namespace ZoneEngine_New.Tests;

using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Pets;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.WorldSimulation;

public sealed partial class DeathTriggeredEncounterTests
{
    [TestMethod]
    [DataRow("AEFJ", "General - Jaax'Khaz", 227, 248110, 1372355, 2710, 5405, "BTNW XFHD VKOO EODL XXRM")]
    [DataRow("ANFK", "General - Cha'Khaz", 227, 248110, 1372355, 2710, 5405, "FGUU ILFK EJFO IOVL OWDO JNFO")]
    [DataRow("AHFK", "General - Rimah'Khaz", 224, 248109, 1264401, 2594, 5247, "EUCX JIOZ CJNV DWVD JPQD UEGC")]
    public void AlienCityGeneralHasItsOwnBodyAndCorpse(string hash, string name, int level, int monster, int hp, int speed, int cash, string tags)
    {
        // Profile exercise only. There is no static General placement in the city.
        using var encounter = new Encounter(6010);
        Assert.IsEmpty(Data.GetPlayfieldSpawns(6010).Spawns);
        Assert.IsTrue(Data.TryResolveMobTemplate(hash, level, out var template));
        var npc = encounter.Spawns.SpawnMob(template, new(995, 5, 1200), level: level,
            spawnSource: SpawnSource.DeathEvent, spawnHash: hash, attachDefaultBrain: false);
        encounter.PlaceObservers(npc);
        AssertAlienCityActor(npc, hash, name, level, monster, hp, speed, 126, tags);
        if (hash == "AEFJ")
        {
            var weapon = npc.BuildSpecialAttackWeaponMessage().Specials.Last();
            Assert.AreEqual((258723, 250581), (weapon.Unknown1, weapon.Unknown2));
        }
        encounter.Kill(npc);
        npc.OnDeath(encounter.World.First);
        AssertAlienCityCorpse(encounter.CorpsesOf(npc).Single(), cash, 180000);
    }

    [TestMethod]
    [DataRow(5001, 70537)]
    [DataRow(5002, 70538)]
    [DataRow(6010, 71546)]
    public void AlienCityDoorUsesItsModelLineAndRequiresMatchingOrganization(int resource, int key)
    {
        var geometry = Data.GetPlayfieldGeometry(655);
        var (door, city) = geometry.Dynels!.Dynels!.SelectMany(d =>
                (DynelEventSpells.ReadWalkIn(d) ?? []).Select(action => (Door: d, Action: action)))
            .Single(row => row.Action.Is(FunctionType.InstancedPlayerCity)
                && row.Action.TryReadInt(1, out int id) && id == resource);
        DestinationsCatalog.Instance.ConfigureRoot(Data.RootPath);
        using var world = PlayfieldWorldSimulation.Create(655, geometry, Data.GetPlayfieldMetaData(655),
            DestinationsCatalog.Instance, Data, new StubLogger());
        var pos = door.Position;
        Assert.IsTrue(world.TryResolveZoneCrossing(pos.X + 4, pos.Z,
            new AORebirth.Core.Vector.Vector3(pos.X, pos.Y, pos.Z), [], default, out var crossing));
        Assert.AreEqual(door.IdentityInstance, crossing.Trigger.DynelInstance);
        Assert.AreEqual(resource, crossing.DestPlayfieldId);
        Assert.IsTrue(ItemUseFunctions.TryCityLine(city, out var route));
        Assert.AreEqual(key, route.DestinationKey);
        Assert.AreEqual(resource, route.PlayfieldId);
        Assert.AreEqual(1, (int)route.DestinationIndex);
        Assert.AreEqual(1.5, (double)Data.GetPlayfieldMetaData(resource)!.DestinationLineClearances![1], 0.0001);
        city.Arguments[5] = key + 1;
        Assert.IsFalse(ItemUseFunctions.TryCityLine(city, out _));

        const int instance = 1909000;
        Assert.IsFalse(CityHouseSnapshot.IsCandidate(2509000));
        Assert.IsFalse(CityHouseSnapshot.IsCandidate(1441792));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Version = 2, PlayfieldId = instance, ResourceId = resource, OwnerOrganizationId = 19, Houses = Array.Empty<object>()
        });
        var admission = CityHouseSnapshot.ReadAdmission(new MemoryStream(bytes), instance, Data)!;
        var member = new OrganizationRecord(19, default, "Test", 7, "Leader", 1, "", "", "", CityId: instance);
        Assert.IsTrue(admission.Allows(member));
        Assert.IsFalse(CityHouseSnapshot.Allows(instance, null, member));
        Assert.IsFalse(CityHouseSnapshot.Allows(instance + 1, admission, member));
        Assert.IsTrue(CityHouseSnapshot.Allows(655, null, member));
        Assert.IsFalse(CityHouseSnapshot.IsCandidate(1419349));
        Assert.IsFalse(admission.Allows(member with { Id = 20 }));
        Assert.IsFalse(admission.Allows(member with { CityId = 0 }));
        Assert.IsFalse(admission.Allows(null));
        Assert.Throws<InvalidDataException>(() => CityHouseSnapshot.ReadAdmission(new MemoryStream(bytes), instance + 1, Data));
        Assert.AreEqual(80, admission.Generator.Length);
        Assert.AreEqual(3, BinaryPrimitives.ReadInt32BigEndian(admission.Generator.AsSpan(16)));
        var placements = Data.GetPlayfieldGeometry(resource).Dynels!.Dynels!;
        for (int i = 0; i < 3; i++)
        {
            var range = admission.Generator.AsSpan(20 * (i + 1));
            Assert.AreEqual(placements[i].IdentityType, BinaryPrimitives.ReadInt32BigEndian(range));
            Assert.AreEqual(i, BinaryPrimitives.ReadInt32BigEndian(range[8..]));
            Assert.AreEqual(placements[i].IdentityInstance, BinaryPrimitives.ReadInt32BigEndian(range[16..]));
        }
    }

    [TestMethod]
    [DataRow(0, "## scene Float StartX 1.000000", "", 90)]
    [DataRow(1, "", "", 0)]
    [DataRow(3, "example", "District", 45)]
    [DataRow(4, "## effect ##", "", 60)]
    public void AlienCityScriptCarriesBothTimesAndStopReference(int kind, string name, string district, int life)
    {
        var codec = new ZoneMessageCodec();
        var message = new ScriptMessage
        {
            Identity = new Identity { Type = IdentityType.Playfield2, Instance = 1909000 },
            ScriptId = kind == 1 ? 0 : 5, PreviousId = kind == 1 ? 5 : 0, Kind = kind, Script = name,
            FirstTime = kind == 1 ? 0 : 124, Lifetime = life, StartTime = 124, District = district,
            X = kind == 4 ? 250 : 0, Z = kind == 4 ? 510 : 0
        };
        var bytes = codec.Serialize(message, 123, 456);
        Assert.AreEqual(29 + 36 + Encoding.ASCII.GetByteCount(name + district), bytes.Length);
        Assert.AreEqual(0x204F4871, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16)));
        Assert.AreEqual(kind, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(37)));
        int end = 43 + name.Length;
        Assert.AreEqual(life, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(end + 4)));
        Assert.AreEqual(124, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(end + 8)));
        Assert.AreEqual(message.Z, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(bytes.Length - 4)));
        var copy = (ScriptMessage)codec.Deserialize(bytes)!.Body;
        Assert.AreEqual(message.PreviousId, copy.PreviousId);
        Assert.AreEqual(message.District, copy.District);
        Assert.AreEqual(name, copy.Script);
    }

    [TestMethod]
    public void AlienCityToggleCarriesWindowRatherThanControllerIdentity()
    {
        var codec = new ZoneMessageCodec();
        var packet = new ToggleCloakMessage { WindowInstance = 49152 };
        byte[] wire = codec.Serialize(packet, 12, 34);
        Assert.AreEqual(33, wire.Length);
        Assert.AreEqual(49152, ((ToggleCloakMessage)codec.Deserialize(wire)!.Body).WindowInstance);
    }

    [TestMethod]
    public void NerkoPetRepliesSelectTheSummonHashAndPreserveOtherFamilies()
    {
        var catalog = PetReplyCatalog.For(Data.RootPath);
        Assert.AreEqual("Charge!", catalog.Pick("CEGU", "Attack"));
        Assert.AreEqual("I will wait here.", catalog.Pick("CEGU", "Wait"));
        Assert.AreEqual("You are in violation of our agreement.", catalog.Pick("AYGA", "AttackRefused"));
        Assert.AreEqual("I'll be right behind you.  Don't answer any questions.", catalog.Pick("AYGA", "Follow"));
        StringAssert.StartsWith(catalog.Pick("AYGA", "OwnerDied"), "Just because you died");
        Assert.AreEqual("I shall follow you, master!", catalog.Pick("PT56", "Follow"));
        Assert.IsNull(catalog.Pick("PT56", "OwnerDied"));
    }
}
