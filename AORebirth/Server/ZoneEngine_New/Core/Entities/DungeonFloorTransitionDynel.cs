namespace ZoneEngine_New.Core.Entities;

using System;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Inventory;
using Vector3 = AORebirth.Core.Vector.Vector3;

/// <summary>A configured dungeon platform/button using the existing world-use and intrazone teleport mechanics.</summary>
public sealed class DungeonFloorTransitionDynel : StaticDynel
{
    public DungeonFloorTransitionDynel(Identity identity, ItemTemplate template, Vector3 landing)
        : base(identity, template)
    {
        Landing = landing ?? throw new ArgumentNullException(nameof(landing));
        Stats.Set(CharacterStat.ACGItemLevel, template.Quality);
        Stats.Set(CharacterStat.MultipleCount, Math.Max(1, template.MultipleCount));
    }

    public Vector3 Landing { get; }

    internal bool IsAssignedLift { get; init; }

    // Runtime buttons have no client-side placement. The wire owner fields must
    // both be zero for the codec to write the world coordinates and heading.
    public override MessageBody BuildSpawnMessage()
    {
        var message = (SimpleItemFullUpdateMessage)base.BuildSpawnMessage();
        message.Identitytype = 0;
        message.Instance = 0;
        if (IsAssignedLift)
            message.Name = string.Empty;
        return message;
    }

    protected override GameTuple<CharacterStat, uint>[] BuildStats()
    {
        if (!IsAssignedLift)
            return base.BuildStats();

        GameTuple<CharacterStat, uint> Stat(CharacterStat stat)
            => new() { Value1 = stat, Value2 = unchecked((uint)Stats.GetOrZero(stat)) };
        return
        [
            Stat(CharacterStat.Flags),
            Stat(CharacterStat.StaticInstance),
            Stat(CharacterStat.ACGItemLevel),
            Stat(CharacterStat.ACGItemTemplateID),
            Stat(CharacterStat.ACGItemTemplateID2),
            Stat(CharacterStat.MultipleCount)
        ];
    }

    protected override bool DelaysUse => false;

    protected override bool OnUse(Player player)
    {
        if (player.IsDead || player.IsPersistenceQuarantined || player.Session == null
            || Playfield == null || !ReferenceEquals(player.Playfield, Playfield)
            || !CanBeginUse(player)) return false;
        player.TeleportWithinPlayfield(Landing);
        return true;
    }
}
