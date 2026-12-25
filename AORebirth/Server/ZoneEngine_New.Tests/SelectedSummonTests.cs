namespace ZoneEngine_New.Tests;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using AORebirth.Enums;
using AORebirth.World.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using ZoneEngine_New.Core.Ai;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Missions;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.World;
using ZoneEngine_New.Core.WorldSimulation;

using Vector3 = AORebirth.Core.Vector.Vector3;

[TestClass]
[DoNotParallelize]
public sealed partial class SelectedSummonTests
{
    [TestMethod]
    public void Crystal_at_the_native_altar_does_not_lock_nano_programming()
    {
        using var world = new World();
        var field = world.CreateField(RaidPlayfieldIds.Create(4337, 0));
        var player = world.Fixture.Player(field, 123);
        StayAtAltar(world, field, player, out StaticDynel altar);
        Identity crystal = world.GiveCrystal(player, 267799);
        world.Use(field, player, crystal, altar.Identity);
        bool locked = player.SkillLocks.TryGet((int)CharacterStat.NanoProgramming, out _, out var length);
        int summons = field.GetRequiredService<DynelRegistry>().Dynels().OfType<NpcCharacter>()
            .Count(npc => npc.SpawnHash == "SSME");
        Console.WriteLine($"Selected altar {altar.Template.Id} at {altar.Position}; summons={summons}; Nano Programming lock={locked} {length}");
        Assert.IsFalse(locked);
        Assert.AreEqual(0, summons, "A field with no team ownership cannot admit the use.");
        Assert.IsTrue(player.Inventory.TryGetUseItem(crystal, out _));
    }

    [TestMethod]
    public void All_five_crystals_spawn_visible_attackable_bosses_and_transfer_their_loot()
    {
        using var world = new World();
        var first = world.CreateField(RaidPlayfieldIds.Create(4337, 0));
        var second = world.CreateField(RaidPlayfieldIds.Create(4337, 1));
        var (leader, partner) = world.EnterTeam(first, 100);
        var (other, otherPartner) = world.EnterTeam(second, 200);
        StayAtAltar(world, first, leader, out var altar);
        StayAtAltar(world, first, partner, out var sameAltar);
        Assert.AreSame(altar, sameAltar);
        StayAtAltar(world, second, other, out var otherAltar);
        StayAtAltar(world, second, otherPartner, out _);
        Assert.AreNotSame(altar, otherAltar);

        (int Crystal, string Hash, string Name, int Health, int Scale, int Ring)[] bosses =
        [
            (267799, "SSME", "Sister Merciless", 2850000, 175, 267907),
            (267800, "DILO", "Divided Loyalty", 3166667, 233, 267905),
            (267880, "SEPI", "Sister Pestilence", 2850350, 175, 267909),
            (267892, "SNTE", "Summoned Terror", 3166667, 117, 267911),
            (267904, "GRMS", "Gruesome Misery", 1400000, 342, 267906)
        ];

        foreach (var (crystalId, hash, name, health, scale, ring) in bosses)
        {
            Identity crystal = world.GiveCrystal(leader, crystalId);
            Assert.IsTrue(leader.Inventory.TryGetUseItem(crystal, out Item owned));
            var effects = owned.Definition.SpellList[EventType.OnUse];
            Assert.HasCount(2, effects);
            Assert.IsTrue(effects.All(effect => effect.Metadata35 == 9), name);
            world.CheckAdmission(first, leader, altar, owned);
            world.Fixture.Packets((ZoneSession)partner.Session!);
            world.Use(first, leader, crystal, altar.Identity);
            NpcCharacter boss = Npcs(first, hash).SingleOrDefault()
                ?? throw new AssertFailedException($"No {hash} spawned. {world.LastError}");
            Assert.AreEqual((name, 300, health, scale), (boss.Name, boss.Stats.GetOrZero(CharacterStat.Level),
                boss.Stats.GetOrZero(CharacterStat.MaxHealth), boss.Stats.GetOrZero(CharacterStat.Scale)));
            Assert.IsFalse(leader.Inventory.TryGetUseItem(crystal, out _));
            Assert.AreEqual(IdentityType.None, world.Inventory.Items[owned.InstanceId].Type);
            Assert.IsFalse(Locked(leader));
            world.Use(first, leader, crystal, altar.Identity);
            Assert.HasCount(1, Npcs(first, hash));
            Assert.IsEmpty(Npcs(second, hash));
            Assert.AreEqual(1, SpawnPackets(world, partner, boss.Identity));
            Assert.AreEqual(0, SpawnPackets(world, other, boss.Identity));
            world.Fixture.Owner(first, () =>
            {
                Assert.IsTrue(first.TrySnapFeetToFloor(boss.Position, out var floor));
                Assert.AreEqual(boss.Position.y, floor.y, 0.2);
                leader.Position = boss.Position;
                partner.Position = boss.Position;
                first.GetRequiredService<PlayfieldLocality>().Tick(1);
                Assert.IsTrue(CombatRules.CanAttack(leader, boss), name);
                if (hash == "SNTE")
                {
                    var summons = NpcPetSummons.TryCreate(boss, world.Data);
                    Assert.IsNotNull(summons);
                    DateTime now = DateTime.UtcNow;
                    summons.Tick(inCombat: true, now);
                    summons.Tick(inCombat: true, now.AddSeconds(1));
                    var offspring = Npcs(first, "TOOP").Single();
                    Assert.AreSame(boss, offspring.PetOwner);
                    Assert.AreEqual(250, offspring.Stats.GetOrZero(CharacterStat.Level));
                    Assert.IsEmpty(Npcs(second, "TOOP"));
                }
                if (hash == "SEPI")
                {
                    int rolls = 0;
                    ProcRules.OnWeaponHit(leader, boss, null, () => { rolls++; return 0; });
                    var earth = Npcs(first, "TAEA").SingleOrDefault();
                    Assert.IsNotNull(earth, $"Proc rolls={rolls}; reciprocal combat={CombatRules.CanAttack(boss, leader)}; "
                        + $"equipment={string.Join(",", boss.Equipment.Content.Values.Select(item => item.Definition.Id))}; "
                        + $"catalog={world.Data.CanResolveMobHash("TAEA")}; {world.LastError}");
                    Assert.AreEqual(world.UtcNow.AddSeconds(25), earth.ExpiresAtUtc);
                    world.Advance(TimeSpan.FromSeconds(25));
                    first.GetRequiredService<SpawnService>().Tick();
                    Assert.IsEmpty(Npcs(first, "TAEA"));
                }
                if (hash == "SSME")
                    Assert.IsTrue(boss.UploadedNanoIds.Contains(252034));
                Assert.IsTrue(boss.ApplyDamage(leader, boss.Stats.GetOrZero(CharacterStat.Health), HitType.Normal), name);
                Assert.IsTrue(boss.IsDead);
                boss.Tick(Character.CorpseSwapDelayMilliseconds / 1000d);
                if (hash == "SNTE")
                    Assert.IsEmpty(Npcs(first, "TOOP"));
            });
            Corpse corpse = first.GetRequiredService<DynelRegistry>().Dynels().OfType<Corpse>()
                .Single(body => body.Owner == boss.Identity);
            world.Fixture.Owner(second, () => Assert.IsFalse(corpse.TryUse(other)));
            world.Loot(first, leader, corpse, ring);
            Console.WriteLine($"{name} ({hash}) at {boss.Position}, level 300, {health} HP, scale {scale}, ring {ring} transferred");
            StayAtAltar(world, first, leader, out _);
            StayAtAltar(world, first, partner, out _);
        }
    }

    [TestMethod]
    public void Invalid_targets_and_persistence_failures_preserve_items_and_legitimate_repeats_stay_isolated()
    {
        using var world = new World();
        var first = world.CreateField(RaidPlayfieldIds.Create(4337, 0));
        var second = world.CreateField(RaidPlayfieldIds.Create(4337, 1));
        var (leader, partner) = world.EnterTeam(first, 100);
        var (other, _) = world.EnterTeam(second, 200);
        StayAtAltar(world, first, leader, out var altar);
        StayAtAltar(world, first, partner, out _);
        second.GetRequiredService<DynelRegistry>().AllocateStaticDynelIdentity();
        StayAtAltar(world, second, other, out var otherAltar);
        Assert.AreNotEqual(altar.Identity, otherAltar.Identity);

        Identity crystal = world.GiveCrystal(leader, 267799);
        foreach (Identity invalid in new[] { Identity.None, partner.Identity, otherAltar.Identity })
        {
            world.Use(first, leader, crystal, invalid);
            AssertUnspent();
        }
        leader.Position = new Vector3(altar.Position.x + 30, altar.Position.y, altar.Position.z);
        world.Use(first, leader, crystal, altar.Identity);
        AssertUnspent();
        StayAtAltar(world, first, leader, out _);

        var savedLock = DateTime.UtcNow;
        leader.SkillLocks.Lock((int)CharacterStat.NanoProgramming, 42, savedLock);
        world.Inventory.Refuse = true;
        world.Use(first, leader, crystal, altar.Identity);
        AssertUnspent(expectExistingLock: true);
        world.Inventory.Refuse = false;

        Identity secondCrystal = world.GiveCrystal(other, 267799);
        Action firstUse = world.Request(leader, crystal, altar.Identity);
        Action secondUse = world.Request(other, secondCrystal, otherAltar.Identity);
        Assert.IsTrue(Task.WaitAll([Task.Run(() => Assert.IsTrue(first.PostAction(firstUse))),
            Task.Run(() => Assert.IsTrue(first.PostAction(firstUse))),
            Task.Run(() => Assert.IsTrue(second.PostAction(secondUse)))], TimeSpan.FromSeconds(5)));
        world.Fixture.Drain(first);
        world.Fixture.Drain(second);
        world.FinishUse(first);
        world.FinishUse(second);
        NpcCharacter boss = Npcs(first, "SSME").Single();
        NpcCharacter isolated = Npcs(second, "SSME").Single();
        Assert.AreNotEqual(boss.Identity, isolated.Identity);
        Assert.IsTrue(leader.SkillLocks.TryGet((int)CharacterStat.NanoProgramming, out var due, out var length));
        Assert.AreEqual((savedLock.AddSeconds(42), TimeSpan.FromSeconds(42)), (due, length));
        Assert.IsFalse(Locked(other));

        world.Reenter(first, leader);
        StayAtAltar(world, first, leader, out altar);
        Assert.AreSame(boss, Npcs(first, "SSME").Single());
        Identity repeat = world.GiveCrystal(leader, 267799);
        world.Use(first, leader, repeat, altar.Identity);
        Assert.HasCount(2, Npcs(first, "SSME"));
        Assert.HasCount(1, Npcs(second, "SSME"));

        world.Advance(TimeSpan.FromSeconds(1199));
        world.TickSpawns(first);
        Assert.HasCount(2, Npcs(first, "SSME"));
        world.Advance(TimeSpan.FromSeconds(1));
        world.TickSpawns(first);
        Assert.IsEmpty(Npcs(first, "SSME"));
        Assert.HasCount(1, Npcs(second, "SSME"), "Expiry is processed independently per owner.");
        world.TickSpawns(second);
        Assert.IsEmpty(Npcs(second, "SSME"));

        world.Use(first, leader, world.GiveCrystal(leader, 267799), altar.Identity);
        world.Use(second, other, world.GiveCrystal(other, 267799), otherAltar.Identity);
        var abandoned = first.GetRequiredService<DynelRegistry>();
        Assert.HasCount(1, Npcs(first, "SSME"));
        world.Exit(leader);
        world.Exit(partner);
        Assert.IsTrue(world.Fixture.Manager.TryResolveExpiredRaidLogin(first.Identity.Instance, leader.Identity.Instance,
            out int returnPlayfield, out _));
        Assert.AreEqual(4005, returnPlayfield);
        first.Dispose();
        Assert.IsEmpty(abandoned.Dynels());
        Assert.HasCount(1, Npcs(second, "SSME"));

        void AssertUnspent(bool expectExistingLock = false)
        {
            Assert.IsTrue(leader.Inventory.TryGetUseItem(crystal, out Item item));
            Assert.AreEqual(leader.Identity.Instance, world.Inventory.Items[item.InstanceId].Instance);
            Assert.IsEmpty(Npcs(first, "SSME"));
            Assert.AreEqual(expectExistingLock, Locked(leader));
        }
    }

    static bool Locked(Player player) => player.SkillLocks.TryGet((int)CharacterStat.NanoProgramming, out _, out _);

    static NpcCharacter[] Npcs(Playfield field, string hash)
        => field.GetRequiredService<DynelRegistry>().Dynels().OfType<NpcCharacter>().Where(npc => npc.SpawnHash == hash).ToArray();

    static int SpawnPackets(World world, Player recipient, Identity actor)
        => world.Fixture.Packets((ZoneSession)recipient.Session!).Count(packet => packet.Length >= 28
            && BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(16)) == (uint)N3MessageType.SimpleCharFullUpdate
            && BinaryPrimitives.ReadInt32BigEndian(packet.AsSpan(20)) == (int)actor.Type
            && BinaryPrimitives.ReadInt32BigEndian(packet.AsSpan(24)) == actor.Instance);

    static void StayAtAltar(World world, Playfield field, Player player, out StaticDynel altar)
    {
        var point = world.Data.GetPlayfieldSpawns(4337).Spawns!.Single(row => row.HashText == "AOOU");
        var position = new Vector3(point.Position[0], point.Position[1], point.Position[2]);
        StaticDynel? target = null;
        world.Fixture.Owner(field, () =>
        {
            var locality = field.GetRequiredService<PlayfieldLocality>();
            player.Position = position;
            locality.ActivatePlayerVisibility(player);
            for (int i = 0; i < 12 && target == null; i++)
            {
                locality.Tick(1);
                target = field.GetRequiredService<DynelRegistry>().Dynels().OfType<StaticDynel>()
                    .SingleOrDefault(item => item.Template.Id == 267791);
            }
        });
        Assert.IsNotNull(target);
        altar = target;
    }

    sealed partial class World : IDisposable
    {
        internal readonly PlayfieldTransferTests.Fixture Fixture = new();
        internal readonly IGameData Data = RequirementMaskTests.Data;
        internal readonly InventoryStore Inventory = new();
        readonly IItemTemplateCatalog _catalog = RequirementMaskTests.Catalog;
        readonly StubInstanceIdAllocator _ids = new();
        readonly StubInventoryRepository _inventory = new();
        readonly AuthoredQuestTests.ErrorLogger _logger = new();
        readonly Clock _clock = new();
        readonly ItemBuilder _items;
        readonly GenericCmdMessageHandler _use;
        readonly ClientMoveItemToInventoryMessageHandler _move;
        readonly InventoryMoveService _moves;
        Playfield? _outside;

        internal World()
        {
            _items = new ItemBuilder(_catalog, _ids, _logger);
            var authored = new AuthoredQuestService(null!, Fixture.Flush, _items, _catalog, _ids,
                new AuthoredQuestCatalog(new InteractionContent()), _logger);
            _use = new GenericCmdMessageHandler(_inventory, _items, authored);
            Actions = new InventoryActionService(Inventory, Fixture.Flush, _ids, _logger);
            _moves = new InventoryMoveService(_logger, Fixture.Flush, Actions);
            _move = new ClientMoveItemToInventoryMessageHandler(_moves);
            DestinationsCatalog.Instance.ConfigureRoot(Data.RootPath);
            Fixture.EnableRaidRouting(Data, () => _clock.GetUtcNow().UtcDateTime);
        }

        InventoryActionService Actions { get; }
        internal string? LastError => _logger.LastError;

        internal Playfield CreateField(int identity, int resource = 4337)
        {
            Playfield field = null!;
            field = Fixture.World(identity, _catalog, _items, resourceId: resource, authoredData: Data,
                configure: services => services.AddSingleton<IInventoryRepository>(_inventory).AddSingleton<IItemBuilder>(_items)
                    .AddSingleton(_catalog).AddSingleton(Fixture.Flush)
                    .AddSingleton(new HashItemMinter(Data, _catalog, _items))
                    .AddSingleton(Actions).AddSingleton(_moves)
                    .AddSingleton(_ => new ItemUseService(field, _logger, _moves, _inventory, _items)),
                clock: _clock);
            if (resource == 4337)
                Fixture.Owner(field, () => field.GetRequiredService<HashSpawnSystem>().Initialize(field.GetRequiredService<PlayfieldLocality>()));
            return field;
        }

        internal (Player, Player) EnterTeam(Playfield destination, int id)
        {
            Playfield outside = _outside ??= CreateField(4005, 4005);
            Player leader = NewPlayer(id), partner = NewPlayer(id + 1);
            Fixture.Owner(outside, () =>
            {
                TeamAction(leader, partner, CharacterActionType.TeamRequestInvite);
                TeamAction(partner, leader, CharacterActionType.TeamRequestReply);
            });

            var quests = new QuestCatalog(Data, _logger);
            Assert.IsTrue(quests.TryGet("VRXD", out var entry));
            leader.QuestLog = new QuestLog();
            leader.QuestLog.Quests[entry.Hash] = new PlayerQuest
            {
                QuestId = entry.Hash, Template = entry, State = QuestState.Active, Source = QuestSource.Template
            };
            Travel(leader, destination);
            Travel(partner, destination);
            return (leader, partner);

            Player NewPlayer(int character)
            {
                var player = Fixture.Player(outside, character);
                player.Name = "Tester " + character;
                foreach (CharacterStat stat in CharacterHydrationValidator.RequiredSpawnStats)
                    player.Stats.Set(stat, 1, StatDetail.Base);
                player.Stats.Set(CharacterStat.Flags, 0x00081241);
                player.Stats.Set(CharacterStat.Expansion, 171);
                player.Stats.Set(CharacterStat.HeadMesh, 40683);
                player.Stats.Set(CharacterStat.Level, 220);
                player.Stats.Set(CharacterStat.Scale, 100);
                player.Stats.Set(CharacterStat.Health, 40_000);
                player.Stats.Set(CharacterStat.MaxHealth, 40_000);
                Fixture.Manager.Teams.AttachPlayer(player);
                return player;
            }

            void TeamAction(Player from, Player to, CharacterActionType action)
                => Assert.IsTrue(Fixture.Manager.Teams.TryHandle(from, new CharacterActionMessage
                { Identity = from.Identity, Target = to.Identity, Action = action, Parameter2 = 1 }));
        }

        internal void Reenter(Playfield destination, Player actor)
        {
            Exit(actor);
            Travel(actor, destination);
        }

        internal void Exit(Player actor) => Travel(actor, _outside!);

        void Travel(Player actor, Playfield destination)
        {
            Playfield source = actor.Playfield!;
            bool entering = source.ResourceId == 4005;
            var portal = Data.GetPlayfieldGeometry(source.ResourceId).Dynels!.Dynels
                .SelectMany(dynel => DynelEventSpells.WithOnUseFromDynel(new ItemTemplate(), dynel).SpellList
                    .GetValueOrDefault(EventType.OnTargetInVicinity) ?? [])
                .Single(spell => entering
                    ? spell.Is(FunctionType.TeleportProxy2) && PortalDoorLandingResolver.TryParseProxyDestination(spell.Arguments, 0f, false,
                        out var route) && route.PlayfieldId == 4337
                    : spell.Is(FunctionType.LineTeleport));
            var session = (ZoneSession)actor.Session!;
            Fixture.Owner(source, () => Assert.IsTrue(ItemUseFunctions.TryExecute(95351, actor, null, portal, _inventory, _items)));
            Fixture.Drain(source);
            Fixture.Drain(destination);
            Assert.AreSame(destination, actor.Playfield);
            var codec = new ZoneMessageCodec();
            var redirect = Fixture.Packets(session).Where(packet => packet.Length >= 20
                    && BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(16)) == (uint)SystemMessageType.ZoneRedirection)
                .Select(packet => codec.Deserialize(packet)?.Body).OfType<ZoneRedirectionMessage>().Single();
            Assert.IsTrue(Fixture.ClaimRedirect(actor.Identity.Instance, redirect));
            ZoneSession readySession = Fixture.ReconnectFromInbound(destination, actor);
            Assert.AreEqual(SessionState.InPlay, readySession.State);
            Fixture.Owner(destination, () => new CharInPlayMessageHandler().Handle(
                new CharInPlayMessage { Identity = actor.Identity }, readySession));
            Assert.IsTrue(actor.ClientInPlay);
        }

        internal Identity GiveCrystal(Player player, int template)
        {
            int placement = player.Inventory.Inventory.FindFreeSlot();
            Item item = _items.CreateWithNewInstance(template, template, 250, ItemSource.Loot);
            Assert.IsTrue(player.Inventory.Inventory.Add(placement, item));
            item.IsPersisted = true;
            Inventory.Items.Add(item.InstanceId, player.Inventory.Inventory.Identity);
            return new Identity { Type = IdentityType.Inventory, Instance = placement };
        }

        internal void CheckAdmission(Playfield field, Player player, StaticDynel altar, Item item)
        {
            Assert.IsTrue(SelectedSummonProgram.TryRead(item.Definition, out var program), item.Name);
            var spawns = field.GetRequiredService<SpawnService>();
            var site = spawns.FindSelectedSummonSite(altar, program);
            Assert.IsNotNull(site);
            Fixture.Owner(field, () =>
            {
                player.SetTarget(altar.Identity);
                Assert.IsTrue(Fixture.Manager.CanReconnectToRaid(field, player));
                Assert.IsTrue(field.GetRequiredService<PlayfieldLocality>().IsVisibleTo(altar, player));
                Assert.IsTrue(player.HasLineOfSightTo(altar), $"No LOS from {player.Position} to {altar.Position}");
                Assert.IsTrue(spawns.CanUseSelectedSummon(player, altar, site), $"Reach {player.GetEdgeDistanceTo(altar)}");
                Assert.IsTrue(field.TrySnapFeetToFloor(new Vector3(site.Position[0], site.Position[1], site.Position[2]), out _));
            });
        }

        internal void Use(Playfield field, Player player, Identity crystal, Identity target)
        {
            Fixture.Owner(field, Request(player, crystal, target));
            FinishUse(field);
        }

        internal Action Request(Player player, Identity crystal, Identity target) => () =>
        {
            new LookAtMessageHandler().Handle(new LookAtMessage { Identity = player.Identity, Target = target, ReturnInfo = 1 }, player.Session!);
            _use.Handle(new GenericCmdMessage { Identity = player.Identity, Action = GenericCmdAction.Use, Target = [crystal] }, player.Session!);
        };

        internal void FinishUse(Playfield field)
            => Fixture.Owner(field, () => field.GetRequiredService<ItemUseService>().Tick(5));

        internal Identity Loot(Playfield field, Player player, Corpse corpse, int itemId, int? sourceSlot = null)
        {
            int free = -1;
            Fixture.Owner(field, () =>
            {
                var session = (ZoneSession)player.Session!;
                Fixture.Packets(session);
                _use.Handle(new GenericCmdMessage
                {
                    Identity = player.Identity, Action = GenericCmdAction.Use, Target = [corpse.Identity]
                }, session);
                Assert.AreEqual(player.Identity, corpse.OpenerIdentity);
                var loot = corpse.Loot.EnumerateSlots().Single(entry => entry.Value.LowId == itemId
                    && (!sourceSlot.HasValue || entry.Key == sourceSlot));
                var codec = new ZoneMessageCodec();
                var update = Fixture.Packets(session).Where(packet => packet.Length >= 20
                        && BinaryPrimitives.ReadUInt32BigEndian(packet.AsSpan(16)) == (uint)N3MessageType.InventoryUpdate)
                    .Select(packet => codec.Deserialize(packet)?.Body).OfType<InventoryUpdateMessage>()
                    .Single(packet => packet.BagIdentity == corpse.Identity);
                var published = update.Entries.Single(entry => entry.Slotnumber == loot.Key);
                Assert.AreEqual((loot.Value.LowId, loot.Value.HighId, loot.Value.Quality),
                    (published.LowId, published.HighId, published.Quality));
                free = player.Inventory.Inventory.FindFreeSlot();
                _move.Handle(new ClientMoveItemToInventoryMessage
                {
                    Identity = player.Identity, TargetPlacement = free,
                    SourceContainer = new Identity { Type = IdentityType.Backpack, Instance = (corpse.InventoryHandle << 16) | loot.Key }
                }, player.Session!);
                Assert.AreSame(loot.Value, player.Inventory.Inventory.Content[free]);
                Assert.AreEqual(player.Identity.Instance, Inventory.Items[loot.Value.InstanceId].Instance);
                corpse.Close();
            });
            return new Identity { Type = IdentityType.Inventory, Instance = free };
        }

        internal void Advance(TimeSpan elapsed) => _clock.Now += elapsed;
        internal DateTime UtcNow => _clock.Now.UtcDateTime;
        internal void TickSpawns(Playfield field)
            => Fixture.Owner(field, () => field.GetRequiredService<SpawnService>().Tick());

        public void Dispose() => Fixture.Dispose();
    }

    sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    sealed class InventoryStore : IInventoryMutationPersistence
    {
        internal readonly Dictionary<int, Identity> Items = [];
        internal bool Refuse;

        public void Persist(InventoryMutationBatch batch)
        {
            if (Refuse)
                throw new InvalidOperationException("Injected pre-commit inventory failure.");
            foreach (var source in batch.ExpectedSources)
                Assert.AreEqual(source.ContainerInstance, Items[source.InstanceId].Instance);
            foreach (var insert in batch.Inserts)
                Items.Add(insert.InstanceId, new Identity { Type = (IdentityType)insert.ContainerType, Instance = insert.ContainerInstance });
            foreach (var update in batch.Locations)
            {
                Assert.IsTrue(Items.ContainsKey(update.InstanceId));
                Items[update.InstanceId] = new Identity { Type = (IdentityType)update.ContainerType, Instance = update.ContainerInstance };
            }
        }
    }
}
