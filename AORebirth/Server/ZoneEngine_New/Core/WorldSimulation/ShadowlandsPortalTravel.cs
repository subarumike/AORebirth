namespace ZoneEngine_New.Core.WorldSimulation
{
    using System;
    using System.Collections.Generic;

    using AORebirth.Enums;
    using SmokeLounge.AOtomation.Messaging.GameData;

    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Network;

    using PlayfieldType = ZoneEngine_New.Core.Playfield.Playfield;

    /// <summary>Executes the authored teleport effect selected by the active Shadowlands travel policy.</summary>
    internal static class ShadowlandsPortalTravel
    {
        internal static bool TryActivate(PlayfieldType? playfield, Player player, Identity target, ItemTemplate template,
            ShadowlandsTravelActivation activation, SpellCriteria? criteria, out bool executed)
        {
            executed = false;
            if (playfield?.GetService<ShadowlandsTravelPolicy>() is not { } policy
                || !policy.TryGetOpenRule(playfield.ResourceId, target, template.Id, out ShadowlandsTravelRule rule)
                || rule.Activation != activation)
                return false;

            if (!ReferenceEquals(player.Playfield, playfield)
                || player.Session is not { State: SessionState.InPlay, IsTransferring: false } session
                || !ReferenceEquals(session.Player, player) || player.IsDead || player.IsPersistenceQuarantined
                || (player.Stats.GetOrZero(CharacterStat.Expansion) & rule.ExpansionMask) != rule.ExpansionMask)
                return true;

            bool ringGate = activation == ShadowlandsTravelActivation.RingGateUse;
            EventType authoredEvent = ringGate ? EventType.OnUseItemOn : EventType.OnTargetInVicinity;
            if (!template.SpellList.TryGetValue(authoredEvent, out List<ItemSpell>? spells))
                return true;

            ItemSpell? travel = null;
            foreach (ItemSpell spell in spells)
            {
                if (!rule.Matches(spell))
                    continue;
                if (travel != null)
                    return true;
                travel = spell;
            }

            Predicate<ItemRequirement> omit = rule.OmitsRequirement;
            if (travel == null || (ringGate && !template.MeetsTravelActionRequirements(ActionType.UseItemOnItem,
                new RequirementSubject(stat => player.Stats.Get(stat), player.ResolveRequirement), omit)))
                return true;

            executed = template.ExecuteStaticSpell(travel, player, criteria ?? new SpellCriteria(), omitRequirement: omit);
            return true;
        }

    }
}
