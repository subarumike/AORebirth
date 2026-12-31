namespace ZoneEngine_New.Core.Inventory
{
    using System;
    using System.Collections.Generic;

    using AORebirth.Enums;
    using SmokeLounge.AOtomation.Messaging.GameData;

    using ZoneEngine_New.Core.Data;
    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.Nanos;

    /// <summary>
    /// One-shot OnWear / OnWield CastNano-family functions. Not part of rebase. Perks' pulsing ones run from Player.TickPerkPulses.
    /// </summary>
    internal static class WearCastNano
    {
        public static void ApplyContainer(
            Character wearer,
            Container page,
            bool includeWield,
            IItemBuilder items,
            IInventoryRepository inventory,
            IReadOnlyDictionary<int, Buff?>? heldWearRestrictions = null)
        {
            ArgumentNullException.ThrowIfNull(wearer);
            ArgumentNullException.ThrowIfNull(page);
            ArgumentNullException.ThrowIfNull(items);
            ArgumentNullException.ThrowIfNull(inventory);

            foreach (KeyValuePair<int, Item> slot in page.EnumerateSlots())
                ApplyItem(wearer, slot.Value, includeWield, items, inventory, heldWearRestrictions);
        }

        public static void ApplyItem(
            Character wearer,
            Item item,
            bool includeWield,
            IItemBuilder items,
            IInventoryRepository inventory,
            IReadOnlyDictionary<int, Buff?>? heldWearRestrictions = null)
        {
            ArgumentNullException.ThrowIfNull(wearer);
            ArgumentNullException.ThrowIfNull(item);
            ArgumentNullException.ThrowIfNull(items);
            ArgumentNullException.ThrowIfNull(inventory);

            ApplyEvent(wearer, item, EventType.OnWear, items, inventory, heldWearRestrictions);
            // A delayed controller is started by a validated NPC use row once per living spawn.
            if (wearer is NpcCharacter { SpawnSource: SpawnSource.HashSpawn, SpawnAuraId: null } owner
                && item.Definition.SpawnAura is { } aura && item.LowId == aura.SourceId && item.HighId == aura.SourceId
                && item.Definition.MeetsActionRequirements(stat => owner.Stats.Get(stat), ActionType.ToWield, owner.ResolveRequirement)
                && NanoCastFunctions.TryResolveChild(items, aura.ControllerId, out var controller)
                && controller != null && controller.MeetsRecipientRequirements(owner, owner))
            {
                owner.SpawnAuraId = aura.ControllerId;
                if (heldWearRestrictions != null && heldWearRestrictions.TryGetValue(aura.ControllerId, out var active))
                {
                    if (active != null && !active.IsExpired(DateTime.UtcNow))
                        owner.TryRestoreBuff(active, owner.Identity, active.NanoInstance, active.ExpiresAtUtc);
                }
                else
                    owner.ScheduleSpawnAura(item.Definition, item.SpellList[EventType.OnUse][0], DateTime.UtcNow);
            }
            // Explicitly selected single protection casts use the same retained deadline as wear effects.
            if (wearer is NpcCharacter npc && npc.MobTemplate?.SpawnProtection is { CastOnUse: true } policy
                && item.LowId == policy.EquipmentId && item.HighId == policy.EquipmentId
                && item.SpellList.TryGetValue(EventType.OnUse, out var use) && use is [var cast]
                && cast.Is(FunctionType.CastNano) && cast.Target == (int)ItemTarget.Wearer
                && cast.Requirements.Count == 0 && cast.TryReadInt(0, out int id) && id == policy.NanoId)
                ApplyEvent(wearer, item, EventType.OnUse, items, inventory, heldWearRestrictions);
            if (includeWield)
                ApplyEvent(wearer, item, EventType.OnWield, items, inventory, heldWearRestrictions);
        }

        static void ApplyEvent(
            Character wearer,
            Item item,
            EventType eventType,
            IItemBuilder items,
            IInventoryRepository inventory,
            IReadOnlyDictionary<int, Buff?>? heldWearRestrictions)
        {
            if (!item.SpellList.TryGetValue(eventType, out List<ItemSpell>? spells) || spells == null)
                return;

            for (int i = 0; i < spells.Count; i++)
            {
                ItemSpell spell = spells[i];
                // The spawn container is installed once, before the first rebase.
                // Its fixed wearer hits are ordered assignments to the live pools,
                // independent of the rebuildable stat-bonus pass.
                if (wearer is NpcCharacter && eventType == EventType.OnWear && spell.Is(FunctionType.Hit)
                    && spell.Target == (int)ItemTarget.Wearer && spell.Requirements.Count == 0
                    && spell.TickCount == 1 && spell.TickInterval == 0
                    && spell.TryReadInt(0, out int key) && key is (int)CharacterStat.MaxHealth or (int)CharacterStat.Health
                    && spell.TryReadInt(1, out int amount) && amount > 0
                    && spell.TryReadInt(2, out int maximum) && maximum == amount)
                {
                    ItemUseFunctions.TryExecute(item.Definition.Id, wearer, wearer, spell, inventory, items,
                        sourceTemplate: item.Definition);
                    continue;
                }
                if (spell.Is(FunctionType.Set) && spell.TickCount == 1 && spell.TickInterval == 0
                    && spell.Target == (int)ItemTarget.Wearer)
                {
                    item.Definition.ApplyHolderSet(wearer, spell);
                    continue;
                }
                if (wearer is Player player && spell.Is(FunctionType.SystemText))
                {
                    item.Definition.SendEventText(player, spell);
                    continue;
                }
                if (!IsCastFunction(spell) || !ItemTemplate.MeetsRequirements(spell.Requirements,
                        stat => wearer.Stats.Get(stat), wearer.ResolveNanoLineRequirement))
                    continue;

                // A living NPC can be rematerialized after its cell sleeps. Keep the original deadline for
                // a direct self cast that restricted combat, including a restriction that already left NCU.
                if (heldWearRestrictions != null
                    && (FunctionType)spell.FunctionType is FunctionType.CastNano
                        or FunctionType.CastNanoIfPossible or FunctionType.NpcCastNanoIfPossible
                    && spell.TryReadInt(0, out int nanoId)
                    && heldWearRestrictions.TryGetValue(nanoId, out Buff? held))
                {
                    if (held != null && !held.IsExpired(DateTime.UtcNow))
                        wearer.TryRestoreBuff(held, wearer.Identity, held.NanoInstance, held.ExpiresAtUtc);
                    continue;
                }

                using (ZoneEngine_New.Core.Metrics.TickStallWatch.Enter("equip.cast", item.LowId))
                    NanoCastFunctions.TryExecute(wearer, wearer, spell, items, inventory);
            }
        }

        internal static bool IsCastFunction(ItemSpell spell)
            => spell.Is(FunctionType.CastNano)
                || spell.Is(FunctionType.CastNanoIfPossible)
                || spell.Is(FunctionType.NpcCastNanoIfPossible)
                || spell.Is(FunctionType.CastNanoIfPossibleOnFightTarget)
                || spell.Is(FunctionType.NpcCastNanoIfPossibleOnFightTarget)
                || spell.Is(FunctionType.AreaCastNano)
                || spell.Is(FunctionType.TeamCastNano)
                || spell.Is(FunctionType.PlayfieldNano);
    }
}
