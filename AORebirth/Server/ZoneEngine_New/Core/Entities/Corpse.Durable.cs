namespace ZoneEngine_New.Core.Entities;

using System;
using System.Collections.Generic;
using System.Linq;

using AORebirth.Enums;
using AORebirth.Interfaces.Persistence.Characters;
using AORebirth.Interfaces.Persistence.World;

using SmokeLounge.AOtomation.Messaging.GameData;

using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Playfield;

using Vector3 = AORebirth.Core.Vector.Vector3;
using Quaternion = AORebirth.Core.Vector.Quaternion;

public partial class Corpse
{
    internal int DurableId { get; }

    internal Corpse(Identity identity, WorldSpawnCorpse stored, IGameData gameData, Playfield playfield, IItemBuilder items)
        : base(identity, IdentityType.Corpse, LootCapacity, storageInstanceId: stored.Id)
    {
        WorldCorpseAppearance body = stored.Appearance;
        _gameData = gameData;
        _ownerWoreRobe = body.WoreRobe;
        _collisionRadius = body.CollisionRadius;
        _cashClaimed = stored.Opened;
        DurableId = stored.Id;
        Playfield = playfield;
        SpawnSource = SpawnSource.Corpse;
        Owner = new Identity { Type = (IdentityType)body.OwnerType, Instance = body.OwnerInstance };
        LootWinner = body.LootWinner > 0
            ? new Identity { Type = IdentityType.CanbeAffected, Instance = body.LootWinner } : Identity.None;
        ReservedUntilUtc = body.ReservedUntilUtc;
        Name = body.Name;
        Position = new Vector3(body.X, body.Y, body.Z);
        Rotation = new Quaternion(body.HeadingX, body.HeadingY, body.HeadingZ, body.HeadingW);
        LootLevel = body.Level;
        TimeExist = body.TimeExistCentiseconds;
        ExpiresAtUtc = stored.ExpiresAtUtc;
        OwnerTextures = body.Textures.Select(value => new Texture
        {
            Place = value.Place, Id = value.Id, Unknown = value.Unknown
        }).ToArray();
        OwnerTextureOverrides = body.Materials.Select(value => new TextureOverride
        {
            Material = value.Material, Texture = value.Texture, Unknown1 = value.Unknown1, Unknown2 = value.Unknown2
        }).ToArray();
        foreach (KeyValuePair<int, int> stat in body.Stats)
            SourceStats.Add((CharacterStat)stat.Key, stat.Value);
        SourceStats[CharacterStat.Cash] = stored.Credits;

        if (gameData.TryResolveMobTemplate(body.TemplateHash, body.Level, out MobTemplate template))
            CorpseFullUpdateTemplate = CopyCorpseFullUpdateTemplate(template.CorpseFullUpdateTemplate);

        foreach (PersistedItemData row in stored.Items)
        {
            var record = new ItemInstanceRecord
            {
                InstanceId = row.InstanceId, ContainerType = row.ContainerType, ContainerInstance = row.ContainerInstance,
                ContainerPlacement = row.ContainerPlacement, ItemType = row.ItemType, LowId = row.LowId,
                HighId = row.HighId, Quality = row.Quality, StackCount = row.StackCount, Source = (ItemSource)row.Source
            };
            if (!items.TryFromInstanceRecord(record, out Item item) || !Loot.Add(record.ContainerPlacement, item))
                throw new InvalidOperationException($"Cannot restore item {row.InstanceId} on world corpse {stored.Id}.");
        }
    }

    internal WorldSpawnCorpse Freeze(string hash, DateTime publishAt)
    {
        var appearance = new WorldCorpseAppearance(hash, LootLevel, Name, (int)Owner.Type, Owner.Instance, LootWinner.Instance,
            Position.xf, Position.yf, Position.zf, Rotation.xf, Rotation.yf, Rotation.zf, Rotation.wf, _ownerWoreRobe,
            _collisionRadius, TimeExist, publishAt, ReservedUntilUtc,
            SourceStats.Where(stat => stat.Key != CharacterStat.Cash)
                .Select(stat => new KeyValuePair<int, int>((int)stat.Key, stat.Value)).ToArray(),
            OwnerTextures.Select(value => new WorldCorpseTexture(value.Place, value.Id, value.Unknown)).ToArray(),
            OwnerTextureOverrides.Select(value => new WorldCorpseMaterial(value.Material, value.Texture,
                value.Unknown1, value.Unknown2)).ToArray());
        var rows = new List<PersistedItemData>();
        foreach ((int slot, Item loot) in Loot.Content)
        {
            if (loot.IsPersisted)
                throw new InvalidOperationException("An encounter corpse cannot mint an already persisted item.");
            ItemInstanceRecord row = loot.ToRecord(Loot.Identity, slot, loot.StackCount);
            rows.Add(new PersistedItemData
            {
                ContainerType = (int)IdentityType.Corpse, ContainerPlacement = slot, ItemType = row.ItemType,
                LowId = row.LowId, HighId = row.HighId, Quality = row.Quality, StackCount = row.StackCount, Source = (int)row.Source
            });
        }
        return new WorldSpawnCorpse(0, appearance, publishAt.AddMilliseconds(TimeExist * 10),
            Math.Max(0, SourceStats.GetValueOrDefault(CharacterStat.Cash)), false, rows.ToArray());
    }

    protected override bool PrepareOpen(Player player)
    {
        if (DurableId == 0)
            return true;
        if (_cashClaimed)
            return !IsExpired;

        Playfield playfield = Playfield!;
        int cash = SourceStats.GetValueOrDefault(CharacterStat.Cash);
        int current = Math.Max(0, player.Stats.GetOrZero(CharacterStat.Cash, StatDetail.Base));
        int final = current + Math.Min(cash, Characters.CashLimit.Room(current));
        var claim = new WorldCorpseOpenClaim
        {
            Playfield = playfield.ResourceId,
            Instance = playfield.Identity.Instance,
            Id = DurableId,
            Credits = cash,
            NowUtc = DateTime.UtcNow
        };
        StatRecord[] stats = cash <= 0 ? [] : [new StatRecord { StatId = (int)CharacterStat.Cash, StatValue = final }];

        return playfield.GetRequiredService<InventoryActionService>().TryCommit(player, [],
            () => !IsExpired && !_cashClaimed && CanOpenLoot(player),
            () =>
            {
                _cashClaimed = true;
                SourceStats[CharacterStat.Cash] = 0;
                if (cash > 0)
                    PublishCorpseCash(player, cash, current);
            }, finalStats: stats, worldCorpseOpen: claim, publishPreviouslyOpenedCorpse: () =>
            {
                _cashClaimed = true;
                SourceStats[CharacterStat.Cash] = 0;
            });
    }
}
