namespace ZoneEngine_New.Tests;

using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

using AORebirth.World.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Utility.Config;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Logging;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Missions;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Pets;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.WorldSimulation;

[TestClass]
[DoNotParallelize]
public sealed partial class DeathTriggeredEncounterTests
{
    static GameDataStore Data => RequirementMaskTests.Data;
    static ItemTemplateCatalog Templates => RequirementMaskTests.Catalog;

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(6017, "TCKA", 280556, "SXON", 100, 12, 110, 101, 12, 111, 358, 311, 411)]
    [DataRow(6061, "GHCM", 280557, "FPSA", 190, 17, 210, 191, 17, 211, 518, 311, 315)]
    public void PrivateExitAndDelayedSpiritUseIndependentNativePositions(int resource, string boss, int item,
        string child, int x, int y, int z, int sx, int sy, int sz, int tx, int ty, int tz)
    {
        using var encounter = new Encounter(resource, RaidPlayfieldIds.Create(resource, 1));
        using var other = new Encounter(resource, RaidPlayfieldIds.Create(resource, 2));
        NpcCharacter source = encounter.Spawn(boss);
        encounter.PlaceObservers(source);
        Assert.HasCount(0, encounter.Exits);
        Assert.HasCount(0, encounter.Children(child));
        encounter.Kill(source);
        source.OnDeath(encounter.World.First);

        WorldItem device = encounter.Exits.Single();
        Assert.AreEqual(item, device.LowId);
        Assert.AreEqual(item, device.HighId);
        Assert.AreEqual(1, device.Quality);
        Assert.AreEqual(Identity.None, device.Owner);
        AssertPosition(device, x, y, z);
        Assert.IsFalse(device.CanBePickedUpBy(encounter.World.First));
        Assert.IsTrue(encounter.World.Locality.IsVisibleTo(device, encounter.World.First));
        SimpleItemFullUpdateMessage update = (SimpleItemFullUpdateMessage)device.BuildSpawnMessage();
        Assert.AreEqual(0, update.Identitytype);
        Assert.AreEqual(0, update.Instance);
        CollectionAssert.AreEqual(new[] { CharacterStat.StaticInstance, CharacterStat.ACGItemLevel,
            CharacterStat.ACGItemTemplateID, CharacterStat.ACGItemTemplateID2, CharacterStat.MultipleCount,
            CharacterStat.TimeExist, CharacterStat.AnimPlay, CharacterStat.AnimPos }, update.Stats.Select(s => s.Value1).ToArray());
        CollectionAssert.AreEqual(new uint[] { (uint)item, 1, (uint)item, (uint)item, 1, 2147483600, 2, 0 },
            update.Stats.Select(s => s.Value2).ToArray());
        ItemSpell use = device.Template.SpellList[AORebirth.Enums.EventType.OnUse].Single();
        Assert.IsTrue(use.Is(AORebirth.Enums.FunctionType.Teleport));
        int[] expected = [tx, ty, tz, 6013];
        Assert.AreEqual(expected.Length, use.ArgumentCount);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.IsTrue(use.TryReadInt(i, out int operand));
            Assert.AreEqual(expected[i], operand);
        }

        Assert.AreEqual(1, encounter.PendingEquipmentDeathSpawns);
        encounter.Advance(TimeSpan.FromSeconds(8) - TimeSpan.FromTicks(1), deathOnly: true);
        Assert.HasCount(0, encounter.Children(child));
        encounter.Advance(TimeSpan.FromTicks(1), deathOnly: true);
        NpcCharacter spirit = encounter.Children(child).Single();
        Assert.AreEqual(SpawnSource.DeathEvent, spirit.SpawnSource);
        Assert.AreEqual("Watchful Spirit", spirit.Name);
        Assert.AreEqual(300, spirit.Stats.GetOrZero(CharacterStat.Level));
        Assert.AreEqual(217022, spirit.Stats.GetOrZero(CharacterStat.MonsterData));
        // The isolated trigger world has no simulated floor. Check the raw authored placement here.
        AssertPosition(spirit, sx, sy, sz);
        var info = (CharacterInfoPacket)spirit.BuildInfoPacket().Info;
        Assert.AreEqual(373334, info.Health);
        Assert.AreEqual(373334, info.MaxHealth);
        Assert.IsTrue(encounter.World.Locality.IsVisibleTo(spirit, encounter.World.Second));
        Assert.HasCount(0, other.Exits);
        Assert.AreEqual(0, other.PendingEquipmentDeathSpawns);
        Assert.HasCount(0, other.Children(child));

        encounter.Kill(encounter.Spawn(boss));
        encounter.Advance(TimeSpan.FromSeconds(8), deathOnly: true);
        Assert.AreSame(device, encounter.Exits.Single());
        Assert.AreSame(spirit, encounter.Children(child).Single());
        other.Kill(other.Spawn(boss));
        Assert.AreNotSame(device, other.Exits.Single());
        Assert.AreEqual(1, other.PendingEquipmentDeathSpawns);
        other.Shutdown();
        Assert.AreEqual(0, other.PendingEquipmentDeathSpawns);
        other.Advance(TimeSpan.FromSeconds(8), deathOnly: true);
        Assert.HasCount(0, other.Children(child));
    }

    [TestMethod]
    [DataRow(6017, "TCKA", "SXON")]
    [DataRow(6061, "GHCM", "FPSA")]
    public void PrivateExitRequiresPlacedCombatDeathInMatchingResource(int resource, string boss, string child)
    {
        using var shared = new Encounter(resource);
        using var wrong = new Encounter(resource, RaidPlayfieldIds.Create(4337, 0));
        using var instance = new Encounter(resource, RaidPlayfieldIds.Create(resource, 0));
        shared.Kill(shared.Spawn(boss));
        wrong.Kill(wrong.Spawn(boss));
        instance.Kill(instance.Spawn(boss, SpawnSource.Command));
        NpcCharacter removed = instance.Spawn(boss);
        instance.World.OnTick(removed.DespawnAsDeath);
        foreach (Encounter test in new[] { shared, wrong, instance })
        {
            Assert.HasCount(0, test.Exits);
            Assert.AreEqual(0, test.PendingEquipmentDeathSpawns);
            test.Advance(TimeSpan.FromSeconds(8), deathOnly: true);
            Assert.HasCount(0, test.Children(child));
        }
    }

    [TestMethod]
    [DataRow("missing-position")]
    [DataRow("missing-item")]
    [DataRow("extra-action")]
    [DataRow("missing-action")]
    [DataRow("unknown-lifetime")]
    public void UnsupportedPrivateExitNeverRunsAPartialProgram(string fault)
    {
        using var encounter = new Encounter(6017, RaidPlayfieldIds.Create(6017, 2));
        NpcCharacter source = encounter.Spawn("TCKA");
        var wearable = source.Equipment.Content.Values.Single(i => i.LowId == 280518);
        var rows = wearable.SpellList[AORebirth.Enums.EventType.OnTerminate];
        Assert.AreNotSame(Templates.Require(280518).SpellList[AORebirth.Enums.EventType.OnTerminate], rows);
        switch (fault)
        {
            case "missing-position": rows[1].AbsoluteSpawnPosition = null; break;
            case "missing-item": rows[0].Arguments[0] = "MISSING"; break;
            case "extra-action": rows.Add(rows[1].Copy()); break;
            case "missing-action": rows.RemoveAt(1); break;
            case "unknown-lifetime": rows[1].Arguments[2] = 90; break;
            default: Assert.Fail(); break;
        }
        encounter.Kill(source);
        Assert.HasCount(0, encounter.Exits);
        Assert.AreEqual(0, encounter.PendingEquipmentDeathSpawns);
        encounter.Advance(TimeSpan.FromSeconds(8), deathOnly: true);
        Assert.HasCount(0, encounter.Children("SXON"));
    }

    [TestMethod]
    [DataRow("KGBP", "VNSI", "Vengeful Spirit", 260524, 267904, 112)]
    [DataRow("VAHO", "VOHR", "Vengeful Anima", 260513, 267735, 112)]
    public void AlbtraumDeathSpawnsOneVisibleAttackableSpiritWithItsOwnLoot(
        string parent, string child, string name, int model, int lootId, int scale)
    {
        using var encounter = new Encounter(4337, random: new Roll(0));
        NpcCharacter source = encounter.Spawn(parent);
        encounter.PlaceObservers(source);
        var deathPosition = source.Position;
        encounter.Kill(source);
        Assert.HasCount(1, encounter.CorpsesOf(source));
        source.OnDeath(encounter.World.First);
        Assert.HasCount(0, encounter.Children(child));
        encounter.Advance(TimeSpan.FromSeconds(8).Subtract(TimeSpan.FromTicks(1)));
        Assert.HasCount(0, encounter.Children(child));
        encounter.Advance(TimeSpan.FromTicks(1));

        NpcCharacter secondary = encounter.Children(child).Single();
        Assert.AreEqual(SpawnSource.DeathEvent, secondary.SpawnSource);
        Assert.AreEqual(name, secondary.Name);
        Assert.AreEqual(260, secondary.Stats.GetOrZero(CharacterStat.Level));
        Assert.AreEqual(model, secondary.Stats.GetOrZero(CharacterStat.MonsterData));
        Assert.AreEqual(scale, secondary.Stats.GetOrZero(CharacterStat.Scale));
        AssertPosition(secondary, deathPosition.x, deathPosition.y, deathPosition.z);
        Assert.IsTrue(CombatRules.CanAttack(encounter.World.First, secondary));
        Assert.IsTrue(CombatRules.CanAttack(secondary, encounter.World.First));
        foreach (Player observer in new[] { encounter.World.First, encounter.World.Second })
        {
            Assert.IsTrue(encounter.World.Locality.IsVisibleTo(secondary, observer));
            var session = (RecordingZoneSession)observer.Session!;
            var spawn = session.Sent.OfType<SimpleCharFullUpdateMessage>().Single(p => p.Identity == secondary.Identity);
            Assert.AreEqual(scale, DecodeSpawnScale(spawn, observer, model));
        }

        encounter.World.OnTick(() =>
        {
            int health = secondary.Stats.GetOrZero(CharacterStat.Health);
            Assert.IsFalse(secondary.ApplyDamage(encounter.World.First, 500, HitType.Normal));
            Assert.AreEqual(health - 500, secondary.Stats.GetOrZero(CharacterStat.Health));
            encounter.Advance(TimeSpan.FromSeconds(5));
            Assert.AreEqual(scale, secondary.Stats.GetOrZero(CharacterStat.Scale));
        });
        KillAndTakeLoot(encounter, secondary, lootId, corpse =>
        {
            foreach (Player observer in new[] { encounter.World.First, encounter.World.Second })
            {
                var session = (RecordingZoneSession)observer.Session!;
                var published = session.Sent.OfType<CorpseFullUpdateMessage>().Single(p => p.Identity == corpse.Identity);
                Assert.AreEqual(scale, DecodeCorpseScale(published, observer, model));
            }
            TestContext.WriteLine($"{name}: first spawn and corpse packet scale {scale}, model {model}, loot {lootId}.");
        });
        encounter.Spawns.DespawnNpc(secondary);
        encounter.Advance(TimeSpan.FromSeconds(30));
        Assert.HasCount(0, encounter.Children(child), "Death-spawned creatures cannot recursively start a death program.");
    }

    [TestMethod]
    [DataRow("KGBP", 68105)]
    [DataRow("VAHO", 79607)]
    public void AuthoredAlbtraumChanceUsesTheProductionDraw(string source, int seed)
    {
        const int draws = 100_000;
        int chance = Data.GetPlayfieldNpcs(4337).EquipmentDeathActions.Single(rule => rule.SourceHash == source).ChancePercent;
        Assert.AreEqual(25, chance);
        var random = new Random(seed);
        int successes = 0;
        for (int i = 0; i < draws; i++)
            if (SpawnService.RollEquipmentDeathAction(chance, random))
                successes++;

        TestContext.WriteLine($"{source}: {successes}/{draws} with seed {seed}");
        Assert.IsTrue(successes is >= 24_300 and <= 25_700, $"{source}: {successes}/{draws}");
        Assert.IsTrue(SpawnService.RollEquipmentDeathAction(chance, new Roll(24)));
        Assert.IsFalse(SpawnService.RollEquipmentDeathAction(chance, new Roll(25)));
    }

    [TestMethod]
    [DataRow("KGBP", "VNSI", 68105)]
    [DataRow("VAHO", "VOHR", 79607)]
    public void AlbtraumEligibleDeathsAccountForEveryScheduledAndPublishedSpirit(string parent, string child, int seed)
    {
        const int deaths = 10_000, batch = 25;
        var random = new CountedRolls(seed);
        var logger = new SpawnCensus(child);
        using var encounter = new Encounter(4337, RaidPlayfieldIds.Create(4337, 0), random, logger: logger);
        var placements = Data.GetPlayfieldSpawns(4337).Spawns.Where(p => p.HashText == parent).ToArray();
        int eligible = 0, scheduled = 0, registered = 0, firstPublished = 0, secondPublished = 0, available = 0;

        // Rotate through every authored location. Keep overlapping actors and their publications until each batch is checked.
        for (int start = 0; start < deaths; start += batch)
        {
            var point = placements[start / batch % placements.Length];
            encounter.World.OnTick(() =>
            {
                for (int i = 0; i < batch; i++)
                {
                    var source = encounter.Spawn(parent, placement: point);
                    if (i == 0)
                        encounter.PlaceObservers(source);
                    encounter.Kill(source);
                    eligible++;
                    encounter.Spawns.DespawnCorpse(encounter.CorpsesOf(source).Single());
                }
            });
            Assert.IsEmpty(encounter.Children(child));
            scheduled += encounter.PendingEquipmentDeathSpawns;
            encounter.Advance(TimeSpan.FromSeconds(8));
            Assert.AreEqual(0, encounter.PendingEquipmentDeathSpawns);

            var actors = encounter.Children(child).ToDictionary(actor => actor.Identity);
            Assert.IsTrue(actors.Values.All(actor => ReferenceEquals(actor.Playfield, encounter.World.Playfield)));
            registered += actors.Count;
            firstPublished += CountPublished(encounter.World.FirstSession);
            secondPublished += CountPublished(encounter.World.SecondSession);
            encounter.Advance(TimeSpan.FromSeconds(5));
            available += actors.Values.Count(actor => ReferenceEquals(actor.Playfield, encounter.World.Playfield)
                && !actor.IsDead && actor.Stats.GetOrZero(CharacterStat.Health) > 0
                && CombatRules.CanAttack(encounter.World.First, actor));

            encounter.World.OnTick(() =>
            {
                foreach (var actor in actors.Values)
                    encounter.Spawns.DespawnNpc(actor);
                encounter.World.FirstSession.Sent.Clear();
                encounter.World.SecondSession.Sent.Clear();
            });

            int CountPublished(RecordingZoneSession session)
            {
                var frames = session.Sent.OfType<SimpleCharFullUpdateMessage>().Where(p => actors.ContainsKey(p.Identity)).ToArray();
                Assert.AreEqual(frames.Length, frames.Select(p => p.Identity).Distinct().Count());
                return frames.Length;
            }
        }

        int cancelled = scheduled - logger.Created;
        TestContext.WriteLine($"{parent} → {child}: eligible={eligible}; evaluated={random.Calls}; passed={random.Successes}; "
            + $"scheduled={scheduled}; cancelled/discarded={cancelled}; instantiated={logger.Created}; registered={registered}; "
            + $"published player1/2={firstPublished}/{secondPublished}; available={available}; errors={logger.Errors}.");
        Assert.AreEqual(deaths, eligible);
        Assert.AreEqual(eligible, random.Calls);
        Assert.AreEqual(random.Successes, scheduled);
        Assert.AreEqual(0, cancelled);
        Assert.AreEqual(0, logger.Errors);
        Assert.AreEqual(logger.Created, registered);
        Assert.AreEqual(registered, firstPublished);
        Assert.AreEqual(registered, secondPublished);
        Assert.AreEqual(registered, available);
    }

    [TestMethod]
    public void SimultaneousDeathsStayInTheirInstanceAndSurvivePlayerDeparture()
    {
        using var first = new Encounter(4337, 70501, new Roll(0));
        using var second = new Encounter(4337, 70502, new Roll(99));
        Assert.AreNotEqual(first.World.Playfield.Identity, second.World.Playfield.Identity);
        NpcCharacter horror = first.Spawn("VAHO");
        first.World.OnTick(() =>
        {
            first.Kill(first.Spawn("KGBP"));
            first.Kill(horror);
        });
        second.Kill(second.Spawn("KGBP"));

        Player observer = first.World.Second;
        observer.Position = horror.Position;
        first.RemovePlayer(first.World.First);
        first.RemovePlayer(observer);
        first.Advance(TimeSpan.FromSeconds(8));
        second.Advance(TimeSpan.FromSeconds(8));
        Assert.HasCount(1, first.Children("VNSI"));
        NpcCharacter anima = first.Children("VOHR").Single();
        Assert.HasCount(0, second.Children("VNSI"));
        Assert.HasCount(0, second.Children("VOHR"));

        first.ReturnObserver(observer);
        Assert.IsTrue(first.World.Locality.IsVisibleTo(anima, observer));
        first.Kill(anima, attacker: observer);
        Assert.HasCount(1, first.CorpsesOf(anima));
        first.Advance(TimeSpan.FromSeconds(8));
        Assert.HasCount(0, first.Children("VOHR"));
        Assert.HasCount(1, first.Children("VNSI"));
    }

    [TestMethod]
    public void ReturningToAnAsleepAlbtraumCellRevealsItsPendingSpawnOnce()
    {
        using var encounter = new Encounter(4337, random: new Roll(0), withOutdoorCells: true);
        NpcCharacter parent = encounter.Spawn("KGBP");
        Player observer = encounter.World.Second;
        encounter.RemovePlayer(observer);
        observer.Position = parent.Position;
        encounter.ReturnObserver(observer);
        int cell = observer.Cell!.Id;
        var heat = new CellHeatScheduler(4337, encounter.World.Locality.Grid,
            LocalityPolicy.FromConfig(new LocalitySettings { EnableCellHeatScheduling = true, CellSleepTime = 1 }));
        heat.ConfigureSpawnHooks([cell], _ => { }, _ => { }, () => { });
        encounter.World.OnTick(() => heat.Tick([observer, parent], 0));
        Assert.IsFalse(heat.IsCellAsleep(cell));

        encounter.Kill(parent);
        encounter.RemovePlayer(encounter.World.First);
        encounter.RemovePlayer(observer);
        encounter.World.OnTick(() => heat.Tick([], 0));
        var coldSince = (Dictionary<int, DateTime>)typeof(CellHeatScheduler)
            .GetField("_coldSinceUtcByCell", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(heat)!;
        coldSince[cell] = DateTime.UtcNow.AddMinutes(-1);
        encounter.World.OnTick(() => heat.Tick([], 0));
        Assert.IsTrue(heat.IsCellAsleep(cell));

        encounter.Advance(TimeSpan.FromSeconds(8));
        NpcCharacter spirit = encounter.Children("VNSI").Single();
        encounter.ReturnObserver(observer);
        encounter.World.OnTick(() => heat.Tick([observer, spirit], 0));
        Assert.IsFalse(heat.IsCellAsleep(cell));
        Assert.IsTrue(encounter.World.Locality.IsVisibleTo(spirit, observer));
        encounter.Advance(TimeSpan.FromSeconds(8));
        Assert.HasCount(1, encounter.Children("VNSI"));
    }

    [TestMethod]
    public void PlayfieldShutdownCancelsPendingSpiritWithoutAffectingAnotherInstance()
    {
        using var retiring = new Encounter(4337, 70503, new Roll(0));
        using var survivor = new Encounter(4337, 70504, new Roll(0));
        retiring.Kill(retiring.Spawn("KGBP"));
        survivor.Kill(survivor.Spawn("KGBP"));

        Assert.AreEqual(1, retiring.PendingEquipmentDeathSpawns);
        retiring.Shutdown();
        Assert.AreEqual(0, retiring.PendingEquipmentDeathSpawns);
        retiring.Advance(TimeSpan.FromSeconds(8), deathOnly: true);
        survivor.Advance(TimeSpan.FromSeconds(8));
        Assert.HasCount(0, retiring.Children("VNSI"));
        Assert.HasCount(1, survivor.Children("VNSI"));
    }

    [TestMethod]
    public void NpcCreditedCombatDeathRunsWearableWithoutGrantingPlayerLoot()
    {
        using var encounter = new Encounter(4337, random: new Roll(0));
        NpcCharacter removed = encounter.Spawn("KGBP");
        encounter.World.OnTick(removed.DespawnAsDeath);
        NpcCharacter npcKiller = encounter.Spawn("KGBP", SpawnSource.Command);
        NpcCharacter horror = encounter.Spawn("VAHO");
        encounter.Kill(horror, attacker: npcKiller);
        Corpse corpse = encounter.CorpsesOf(horror).Single();
        Assert.AreEqual(Identity.None, corpse.LootWinner);
        Assert.HasCount(0, corpse.Loot.Content.Values.ToArray());
        encounter.Advance(TimeSpan.FromSeconds(8));
        Assert.HasCount(0, encounter.Children("VNSI"), "Administrative removal is not combat death.");
        Assert.HasCount(1, encounter.Children("VOHR"));
    }

    [TestMethod]
    public void LordGhasapDeathRunsBothAuthoredWavesInOrder()
    {
        using var encounter = new Encounter(120, random: new Roll(99));
        NpcCharacter source = encounter.Spawn("LRGS");
        var at = source.Position;
        encounter.Kill(source);
        encounter.Advance(TimeSpan.FromSeconds(10).Subtract(TimeSpan.FromTicks(1)));
        Assert.HasCount(0, encounter.Children("LRGP"));
        encounter.Advance(TimeSpan.FromTicks(1));

        var elite = encounter.Children("LRGP").OrderBy(n => n.Identity.Instance).ToArray();
        (int X, int Z)[] offsets = [(1, -1), (-1, 1), (-1, -1), (1, 1)];
        Assert.HasCount(offsets.Length, elite);
        for (int i = 0; i < offsets.Length; i++)
        {
            Assert.AreEqual(150, elite[i].Stats.GetOrZero(CharacterStat.Level));
            AssertPosition(elite[i], at.x + offsets[i].X, at.y, at.z + offsets[i].Z);
        }
        Assert.HasCount(0, encounter.Children("RBLO"));
        encounter.Advance(TimeSpan.FromSeconds(5));
        NpcCharacter reborn = encounter.Children("RBLO").Single();
        Assert.AreEqual(200, reborn.Stats.GetOrZero(CharacterStat.Level));
        AssertPosition(reborn, at.x, at.y, at.z);
        KillAndTakeLoot(encounter, reborn, 255552);
    }

    static int DecodeSpawnScale(SimpleCharFullUpdateMessage spawn, Player receiver, int model)
    {
        byte[] frame = new ZoneMessageCodec().Serialize(spawn, 4337, receiver.Identity.Instance);
        Assert.AreEqual(0x271b3a6b, Word(frame, 16));
        Assert.AreEqual(spawn.Identity.Instance, Word(frame, 24));
        // The NPC's MonsterData word is followed by signed 16-bit MonsterScale in the SCFU body.
        Span<byte> marker = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(marker, model);
        var body = frame.AsSpan(29);
        int offset = body.IndexOf(marker);
        Assert.IsTrue(offset >= 0 && offset == body.LastIndexOf(marker));
        return BinaryPrimitives.ReadInt16BigEndian(body.Slice(offset + 4, 2));
    }

    static int DecodeCorpseScale(CorpseFullUpdateMessage corpse, Player receiver, int model)
    {
        byte[] frame = new ZoneMessageCodec().Serialize(corpse, 4337, receiver.Identity.Instance);
        Assert.AreEqual(0x4f474e05, Word(frame, 16));
        Assert.AreEqual(corpse.Identity.Instance, Word(frame, 24));
        Assert.AreEqual(corpse.Owner.Instance, Word(frame, 41));
        const int statsOffset = 87;
        int encodedCount = Word(frame, statsOffset);
        Assert.IsTrue(encodedCount >= 1009 && encodedCount % 1009 == 0);
        int count = encodedCount / 1009 - 1;
        Assert.IsTrue(count > 0 && count <= (frame.Length - statsOffset - 4) / 8);
        var stats = new Dictionary<int, int>();
        for (int i = 0, stat = statsOffset + 4; i < count; i++, stat += 8)
            stats.Add(Word(frame, stat), Word(frame, stat + 4));
        Assert.IsTrue(Data.TryGetCatMesh(model, out int mesh));
        Assert.AreEqual(mesh, stats[(int)CharacterStat.CATMesh]);
        Assert.AreEqual(corpse.UnknownIdentity.Instance, stats[(int)CharacterStat.CorpseInstance]);
        return stats[(int)CharacterStat.Scale];
    }

    static int Word(byte[] packet, int offset) => BinaryPrimitives.ReadInt32BigEndian(packet.AsSpan(offset, 4));

    static void KillAndTakeLoot(Encounter encounter, NpcCharacter secondary, int lootId, Action<Corpse>? checkWire = null)
    {
        using var inventory = new InventoryActionTests.World();
        Player winner = inventory.Player;
        winner.Playfield = encounter.World.Playfield;
        encounter.World.Registry.Register(winner);
        HashItemCatalog previous = Data.LoadedHashItems;
        try
        {
            encounter.Kill(secondary, completeCorpse: false, attacker: winner);
            Data.InstallHashItems(HashItemCatalog.Parse(File.ReadAllText(Data.HashItemsPath), new Roll(0)));
            Corpse corpse = encounter.Spawns.SpawnCorpse(secondary, new Roll(0));
            Assert.AreEqual(secondary.Identity, corpse.Owner);
            Assert.AreEqual(winner.Identity, corpse.LootWinner);
            var loot = corpse.Loot.EnumerateSlots().First(slot => slot.Value.LowId == lootId);
            checkWire?.Invoke(corpse);
            var handler = new GenericCmdMessageHandler(encounter.World.Playfield.GetRequiredService<IInventoryRepository>(),
                encounter.World.Playfield.GetRequiredService<IItemBuilder>(), (AuthoredQuestService)
                RuntimeHelpers.GetUninitializedObject(typeof(AuthoredQuestService)));
            var codec = new ZoneMessageCodec();
            void Use(Player player, IZoneSession session)
            {
                var request = new GenericCmdMessage
                {
                    Identity = player.Identity, User = player.Identity, Count = 1, Action = GenericCmdAction.Use,
                    Target = [corpse.Identity]
                };
                var packet = codec.Serialize(request, player.Identity.Instance, 4337);
                encounter.World.OnTick(() => handler.Handle((GenericCmdMessage)codec.Deserialize(packet)!.Body, session));
            }
            Use(encounter.World.Second, encounter.World.SecondSession);
            Assert.IsFalse(corpse.IsOpen);
            Use(winner, inventory.Session);
            Assert.IsTrue(corpse.IsOpen);
            Assert.IsTrue(inventory.Session.Messages.OfType<GenericCmdMessage>()
                .Any(reply => reply.Action == GenericCmdAction.Use && reply.Temp1 == 1 && reply.Target.Single() == corpse.Identity));
            Assert.IsTrue(inventory.Session.Messages.OfType<InventoryUpdateMessage>()
                .Any(update => update.BagIdentity == corpse.Identity && update.Entries.Any(entry => entry.LowId == lootId)));

            var move = new ClientMoveItemToInventoryMessageHandler(
                new InventoryMoveService(new StubLogger(), inventory.Flush, inventory.Actions));
            int destination = winner.Inventory.Inventory.Offset;
            var take = new ClientMoveItemToInventoryMessage
            {
                Identity = winner.Identity,
                SourceContainer = new Identity
                {
                    Type = IdentityType.Backpack,
                    Instance = (corpse.InventoryHandle << 16) | loot.Key
                },
                TargetPlacement = destination
            };
            move.Handle(take, inventory.Session);
            Assert.AreSame(loot.Value, winner.Inventory.Inventory.Content[destination]);
            Assert.IsTrue(loot.Value.IsPersisted);
            Assert.IsFalse(corpse.Loot.EnumerateSlots().Any(slot => slot.Key == loot.Key));
            move.Handle(take, inventory.Session);
            Assert.AreEqual(1, inventory.Persistence.Calls);
            corpse.Close();
        }
        finally
        {
            Data.InstallHashItems(previous);
            encounter.World.Registry.Unregister(winner.Identity);
            winner.Playfield = null;
        }
    }

    static void AssertPosition(Dynel actor, double x, double y, double z)
    {
        Assert.AreEqual(x, actor.Position.x, 0.001);
        Assert.AreEqual(y, actor.Position.y, 0.001);
        Assert.AreEqual(z, actor.Position.z, 0.001);
    }

    sealed class Roll(int value) : Random
    {
        public override int Next(int maxValue) => Math.Min(value, maxValue - 1);
        public override int Next(int minValue, int maxValue) => Math.Min(minValue + value, maxValue - 1);
    }

    sealed class CountedRolls(int seed) : Random(seed)
    {
        public int Calls { get; private set; }
        public int Successes { get; private set; }
        public override int Next(int maxValue)
        {
            Assert.AreEqual(100, maxValue);
            int roll = base.Next(maxValue);
            Calls++;
            if (roll < 25)
                Successes++;
            return roll;
        }
    }

    sealed class SpawnCensus(string child) : IZoneLogger
    {
        public int Created { get; private set; }
        public int Errors { get; private set; }
        public void Debug(string message) { }
        public void Info(string message)
        {
            if (message.StartsWith("Spawned mob hash=" + child + " ", StringComparison.Ordinal))
                Created++;
        }
        public void Warn(string message) { }
        public void Error(string message) => Errors++;
        public void Error(Exception error, string message) => Errors++;
        public IZoneLogger CreateForPlayfield(int playfieldId) => this;
    }

    sealed class EncounterClock : TimeProvider
    {
        DateTimeOffset _utc = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _utc;
        public void Advance(TimeSpan step) => _utc += step;
    }

    sealed class Encounter : IDisposable
    {
        readonly EncounterClock _clock = new();
        readonly int _resource;
        public TriggerTestWorld World { get; }
        public SpawnService Spawns { get; }

        public Encounter(int resource, int? runtimeId = null, Random? random = null, bool withOutdoorCells = false,
            IZoneLogger? logger = null, ZoneEngine_New.Core.Teams.TeamService? teams = null)
        {
            _resource = resource;
            logger ??= new StubLogger();
            var items = new ItemBuilder(Templates, new StubInstanceIdAllocator(), logger);
            var manager = Unused<PlayfieldManager>();
            if (runtimeId is int id && RaidPlayfieldIds.TryGetResource(id, out int model) && model == resource
                && Data.GetPlayfieldMetaData(resource)?.RaidInstance is { EntryLine: > 0 } policy)
            {
                var registry = new RaidPlayfieldRegistry(() => _clock.GetUtcNow().UtcDateTime);
                for (int slot = 0; slot <= id - RaidPlayfieldIds.Create(resource, 0); slot++)
                {
                    var roster = new ZoneEngine_New.Core.Teams.TeamSnapshot(slot + 1, 1, [1, 2], !policy.TeamOnly);
                    Assert.IsTrue(registry.TryEnter(6013, 6013, resource, policy, 1, roster, out int created));
                    registry.RecordArrival(created, 1);
                }
                typeof(PlayfieldManager).GetField("_raidPlayfields", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(manager, registry);
            }
            World = new TriggerTestWorld(items: items, teams: teams, data: Data, templates: Templates, playfieldId: resource,
                runtimeInstanceId: runtimeId, localityMetadata: withOutdoorCells ? Data.GetPlayfieldMetaData(resource) : null,
                configure: services => services
                    .AddSingleton(provider => new PetService(provider.GetRequiredService<Playfield>(), Data, logger))
                    .AddSingleton(provider => new NpcContentActivationService(provider.GetRequiredService<Playfield>(),
                        provider.GetRequiredService<DynelRegistry>(), provider.GetRequiredService<PlayfieldLocality>(),
                        items, Templates, Data))
                    .AddSingleton(provider => new QuestPropService(provider.GetRequiredService<Playfield>(),
                        provider.GetRequiredService<DynelRegistry>(), provider.GetRequiredService<PlayfieldLocality>(),
                        Templates, null!))
                    .AddSingleton(provider => new SpawnService(provider,
                        provider.GetRequiredService<DynelRegistry>(), logger, provider.GetRequiredService<Playfield>(),
                        manager, Data, items, provider.GetRequiredService<HashItemMinter>(),
                        provider.GetRequiredService<InventoryFlushService>(), Unused<TradeService>(),
                        Unused<CharacterSnapshotService>(), deathEventClock: _clock, deathEventRandom: random)));
            World.Playfield.GetRequiredService<WorldSimulationAccess>().Instance = null;
            Set("_playfieldManager", manager);
            Set("_dynelRegistry", World.Registry);
            Set("_logger", logger);
            Set("_incomingTransfers", new ConcurrentDictionary<PlayfieldTransfer, byte>());
            Set("_outgoingTransfers", new ConcurrentDictionary<PlayfieldTransfer, byte>());
            World.First.Stats.Set(CharacterStat.Level, 220);
            World.Second.Stats.Set(CharacterStat.Level, 220);
            Spawns = World.Playfield.GetRequiredService<SpawnService>();
        }

        public int PendingEquipmentDeathSpawns
        {
            get
            {
                object queue = typeof(SpawnService).GetField("_equipmentDeathSpawns",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Spawns)!;
                return (int)queue.GetType().GetProperty("Count")!.GetValue(queue)!;
            }
        }

        public NpcCharacter Spawn(string hash, SpawnSource source = SpawnSource.HashSpawn,
            AORebirth.Core.GameData.PlayfieldSpawnEntry? placement = null)
        {
            var point = placement ?? Data.GetPlayfieldSpawns(_resource).Spawns.First(p => p.HashText == hash);
            Assert.IsTrue(Data.TryResolveMobTemplate(hash, point.MinLevel, out var template));
            return Spawns.SpawnMob(template, new(point.Position[0], point.Position[1], point.Position[2]),
                level: point.MinLevel, spawnSource: source, spawnHash: hash, attachDefaultBrain: false);
        }

        public WorldItem[] Exits => World.Registry.Dynels().OfType<WorldItem>()
            .Where(item => item.SpawnSource == SpawnSource.DeathEvent).ToArray();

        public NpcCharacter[] Children(string hash) => World.Registry.Dynels().OfType<NpcCharacter>()
            .Where(n => n.MobTemplate?.Hash == hash).ToArray();

        public Corpse[] CorpsesOf(NpcCharacter npc) => World.Registry.Dynels().OfType<Corpse>()
            .Where(corpse => corpse.Owner == npc.Identity).ToArray();

        public void Kill(NpcCharacter npc, bool completeCorpse = true, Character? attacker = null)
        {
            attacker ??= World.First;
            World.OnTick(() =>
            {
                attacker.Position = npc.Position;
                npc.WorldKillXpCaptured = true;
                Assert.IsTrue(npc.ApplyDamage(attacker, npc.Stats.GetOrZero(CharacterStat.Health), HitType.Normal));
                Assert.AreEqual(attacker is Player, npc.PlayersEarnedSpoils());
                if (completeCorpse)
                    npc.Tick(Character.CorpseSwapDelayMilliseconds / 1000.0);
            });
        }

        public void Advance(TimeSpan step, bool deathOnly = false)
        {
            _clock.Advance(step);
            if (deathOnly)
                World.OnTick(Spawns.TickEquipmentDeathSpawns);
            else
                World.OnTick(Spawns.Tick);
        }

        public void PlaceObservers(NpcCharacter actor)
        {
            foreach (Player player in new[] { World.First, World.Second })
            {
                player.Position = actor.Position;
                World.Locality.ActivatePlayerVisibility(player);
            }
        }

        public void RemovePlayer(Player player)
        {
            World.Locality.UnregisterDynel(player);
            World.Registry.Unregister(player.Identity);
            player.Playfield = null;
        }

        public void ReturnObserver(Player player)
        {
            player.Playfield = World.Playfield;
            World.Registry.Register(player);
            World.Locality.RegisterDynel(player);
            World.Locality.ActivatePlayerVisibility(player);
        }

        public void Shutdown()
        {
            RemovePlayer(World.First);
            RemovePlayer(World.Second);
            World.Playfield.Dispose();
        }

        void Set(string name, object value) => typeof(Playfield)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(World.Playfield, value);

        static T Unused<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        public void Dispose() => World.Dispose();
    }
}
