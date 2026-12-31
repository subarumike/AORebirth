namespace ZoneEngine_New.Core.Inventory;

using System;
using AORebirth.Enums;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Playfield;

// Gamecode +65d8. Keep recovered numeric slots typed without changing the
// enum names used by serialized GameData or the protocol.
internal static class RequirementPredicates
{
    internal const Operator MinimumFreeSlots = (Operator)106;
    internal const Operator TemporaryUniqueItemCheck = (Operator)109;
    internal const Operator NoVehicle = (Operator)111;
    internal const Operator DifferentSide = (Operator)114;
    internal const Operator ActiveQuest = (Operator)117;
    internal const Operator InGrace = (Operator)119;
    internal const Operator LandControlDistrict = (Operator)120;
    internal const Operator InRaid = (Operator)121;
    internal const Operator NpcFamilyOrFlag = (Operator)122;
    internal const Operator NoEquipment = (Operator)125;
    internal const Operator QuestCapacity = (Operator)129;
    internal const Operator StatEqual = (Operator)130;
    internal const Operator StatLess = (Operator)131;
    internal const Operator StatGreater = (Operator)132;
    internal const Operator StatUnequal = (Operator)133;
    internal const Operator SameTeam = (Operator)138;

    // Client display/admission stubs, not server permission. A yes here
    // requires a separate authoritative server answer before execution.
    internal static bool? ClientLiteral(Operator op) => (int)op switch
    {
        45 or 104 or 108 or 109 or 115 or 116 or 117 or 118 or 127 or 134 or 135 or 136 => true,
        123 => false,
        _ => null
    };

    // +891a/+58ae4. An ordinary SCFU initializes 194. The concrete CharInPlay
    // message activates it. Never use the movement timeout as that observation.
    internal static bool CanTeleport(Player actor)
        => !actor.IsDead && actor.Playfield != null && !actor.ZoneReconnectPending
            && actor.ClientInPlay;

    internal static bool? ResolveActiveQuest(Character actor, ItemRequirement requirement)
    {
        if ((Operator)requirement.Operator != Operator.HasActiveQuest)
            return actor.ResolveRequirement(requirement);
        if (actor is not Player player || player.QuestLog is not { } journal)
            return null;
        int hash = requirement.Value;
        foreach (var quest in journal.Quests.Values)
            if (quest.IsActive && quest.QuestId.Length == 4
                && PerkActionCatalog.PackHash(quest.QuestId) == hash
                && (quest.ExpiresAtUtc is not DateTime expires || expires > DateTime.UtcNow))
                return true;
        return false;
    }

    internal static bool? EvaluateFormula(Operator op, int id, bool learned, IItemTemplateCatalog? templates)
    {
        // +7eb6/+7f85 bypass the lookup for zero, even with negative polarity.
        if (id == 0)
            return true;
        if (learned && templates == null)
            return null;
        bool found = learned && templates!.TryGet(id, out var template) && template.IsNanoProgram;
        return found == (op == Operator.HasFormula);
    }

    internal static bool CompareStats(Operator op, int a, int b) => op switch
    {
        StatEqual => a == b,
        StatLess => a < b,
        StatGreater => a > b,
        StatUnequal => a != b,
        _ => throw new System.ArgumentOutOfRangeException(nameof(op))
    };

    // +47d30 tests the active inventory identity type, never the item type.
    internal static bool? Location(Identity? active, int mask)
    {
        if (active is not { } identity || identity.Type == IdentityType.None)
            return null;
        int bit = (int)identity.Type switch
        {
            >= 101 and <= 103 => 1,
            104 => 2,
            > 250 => 4,
            _ => 0
        };
        return (mask & bit) != 0;
    }

    internal static bool? Inventory(PlayerInventory inventory, Operator op, int count)
    {
        if (!inventory.IsHydrated)
            return null;
        switch (op)
        {
            case MinimumFreeSlots:
                // The separate grant path still checks reservations.
                int free = inventory.Inventory.Capacity - inventory.Inventory.Content.Count;
                return count > 1 ? free >= count : free != 0;
            case NoVehicle:
                return !inventory.Equipment.Content.TryGetValue(1, out Item? item)
                    || !item.Definition.Stats.TryGetValue(CharacterStat.IsVehicle, out int vehicle) || vehicle != 1;
            case NoEquipment:
                return inventory.Equipment.Content.Count == 0 && inventory.Armor.Content.Count == 0
                    && inventory.Implant.Content.Count == 0 && inventory.Social.Content.Count == 0;
            default:
                return null;
        }
    }

    // +8354 compares the current actor with the actor's own selection. The
    // event recipient and the fighting opponent are not selection substitutes.
    internal static bool? SelectedStat(Player actor, CharacterStat stat)
    {
        if (actor.Playfield is not { } field || field.GetService<DynelRegistry>() is not { } registry
            || !registry.TryGet(actor.Identity, out var live) || !ReferenceEquals(actor, live)
            || !registry.TryGet(actor.Target, out var selected)
            || selected is not (Character or StaticDynel or Door or LootableDynel)
            || !ReferenceEquals(selected.Playfield, field))
            return null;
        int a = actor.Stats.Get(stat, StatDetail.Base);
        int b = selected.Stats.Get(stat, StatDetail.Base);
        return StatCollection.IsUnset(a) || StatCollection.IsUnset(b) ? null : a == b;
    }
}
