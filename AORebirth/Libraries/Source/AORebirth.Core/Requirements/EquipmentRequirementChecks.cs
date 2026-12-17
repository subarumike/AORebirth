namespace AORebirth.Core.Requirements
{
    using System.Collections.Generic;

    using AORebirth.Core.Entities;
    using AORebirth.Core.Inventory;
    using AORebirth.Core.Items;
    using AORebirth.Enums;

    using SmokeLounge.AOtomation.Messaging.GameData;

    /// <summary>
    /// Worn/wielded template checks for item action requirements.
    /// </summary>
    internal static class EquipmentRequirementChecks
    {
        internal static bool Matches(Character character, int templateId, Operator op)
        {
            bool wielded = op == Operator.HasWieldedItem || op == Operator.HasNotWieldedItem;
            bool expected = op == Operator.HasWornItem || op == Operator.HasWieldedItem;
            int pageType = (int)(wielded ? IdentityType.WeaponPage : IdentityType.ArmorPage);
            int first = wielded ? 0 : 16;
            IInventoryPage page;
            if (character == null || templateId <= 0 || character.BaseInventory == null
                || !character.BaseInventory.IsHydrated
                || !character.BaseInventory.Pages.TryGetValue(pageType, out page))
            {
                return false;
            }

            BaseInventoryPage concretePage = page as BaseInventoryPage;
            if (concretePage == null || !concretePage.IsHydrated)
            {
                return false;
            }

            foreach (KeyValuePair<int, IItem> kv in concretePage.List())
            {
                IItem item = kv.Value;
                if (kv.Key >= first && kv.Key < first + 16 && item != null && item.LowID == templateId)
                {
                    return expected;
                }
            }

            return !expected;
        }
    }
}
