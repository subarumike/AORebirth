namespace ZoneEngine_New.Core.Missions;

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using AORebirth.Interfaces.Persistence.Characters;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using AORebirth.Enums;

/// <summary>A transactional adapter over the same progression plan used by ordinary and durable kills.</summary>
public sealed class DirectXpRewardPlan
{
    readonly Identity _owner;
    readonly WorldKillXpPlan _plan;
    bool _published;
    public int LevelBefore { get; }
    public int LevelAfter => _plan.LevelAfter;
    public int ExperienceAfter { get; }
    public int RequestedReward { get; }
    public bool IsShadowKnowledge { get; }
    public bool NormalXpSuppressed { get; }
    public int PooledXp { get; }
    public long ResearchXp { get; }
    public IReadOnlyDictionary<CharacterStat, int> Stats { get; }
    internal WorldKillXpMutation Mutation => _plan.Mutation;

    DirectXpRewardPlan(Player player, int requested, WorldKillXpPlan plan)
    {
        _owner = player.Identity;
        _plan = plan;
        LevelBefore = player.Stats.GetOrOne(CharacterStat.Level);
        RequestedReward = requested;
        IsShadowKnowledge = LevelBefore >= 200;
        NormalXpSuppressed = player.IsNormalXpSuppressed;
        Stats = new ReadOnlyDictionary<CharacterStat, int>(plan.Stats.ToDictionary(row => row.Key, row => row.Value));
        ExperienceAfter = Stats.GetValueOrDefault(CharacterStat.XP, player.Stats.GetOrZero(CharacterStat.XP, StatDetail.Base));
        ResearchXp = plan.ResearchUpdates.Sum(row => (long)row.Applied);
        var pool = IsShadowKnowledge ? CharacterStat.DeathSkPool : CharacterStat.DeathXpPool;
        PooledXp = Math.Max(0, Stats.GetValueOrDefault(pool, player.Stats.GetOrZero(pool, StatDetail.Base))
            - player.Stats.GetOrZero(pool, StatDetail.Base));
    }

    public static DirectXpRewardPlan Create(Player player, int reward,
        ProgressionRewardUnit unit = ProgressionRewardUnit.Experience)
        => Plan(player, reward, new ProgressionReward(reward, XpSource.Quest, unit,
            ShadowEligible: true, Uncapped: true, SideBonus: false, NormalizeLegacyProgress: true));

    public static DirectXpRewardPlan CreateQuestReward(Player player, int reward,
        ProgressionRewardUnit unit = ProgressionRewardUnit.Experience,
        bool? shadowEligible = null, bool? factionScaling = null)
        => Plan(player, reward, new ProgressionReward(reward, XpSource.Quest, unit,
            ShadowEligible: shadowEligible, FactionScaling: factionScaling));

    public static DirectXpRewardPlan CreatePersistedReward(Player player, int reward,
        ProgressionRewardUnit unit = ProgressionRewardUnit.Experience)
        => Plan(player, reward, new ProgressionReward(reward, XpSource.Daily, unit,
            ShadowEligible: true, FactionScaling: unit == ProgressionRewardUnit.ShadowKnowledge ? true : null,
            Uncapped: true, SideBonus: false));

    internal static DirectXpRewardPlan CreateAuthoredRewards(Player player, IReadOnlyList<int> rewards)
    {
        var owner = player.Playfield ?? throw new InvalidOperationException("Progression requires its current playfield owner.");
        var data = owner.GetRequiredService<IGameData>();
        bool shadowlands = PlayfieldEntryFlags.ExpansionPlayfield(owner.MetaData) == 1;
        var grants = rewards.Select(amount => new ProgressionReward(amount, XpSource.Quest,
            ProgressionRewardUnit.Experience, Shadowlands: shadowlands,
            Uncapped: true, SideBonus: false, NormalizeLegacyProgress: true)).ToArray();
        return new(player, rewards[^1], player.PlanProgressionRewards(grants, data, owner.GetService<GameplaySettings>()));
    }

    static DirectXpRewardPlan Plan(Player player, int reward, ProgressionReward input)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (reward < 0)
            throw new ArgumentOutOfRangeException(nameof(reward));
        var owner = player.Playfield ?? throw new InvalidOperationException("Progression requires its current playfield owner.");
        var data = owner.GetRequiredService<IGameData>();
        input = input with { Shadowlands = PlayfieldEntryFlags.ExpansionPlayfield(owner.MetaData) == 1 };
        return new(player, reward, player.PlanProgressionReward(input, data, owner.GetService<GameplaySettings>()));
    }

    internal static DirectXpRewardPlan CreateQuestRewardWithVirtualItems(Player player, int reward,
        ProgressionRewardUnit unit, bool? shadowEligible, bool? factionScaling, IReadOnlyList<Item> items,
        out HashSet<ItemSpell> committedSpells)
    {
        var owner = player.Playfield ?? throw new InvalidOperationException("Progression requires its playfield owner.");
        var data = owner.GetRequiredService<IGameData>();
        var settings = owner.GetService<GameplaySettings>();
        bool shadowlands = PlayfieldEntryFlags.ExpansionPlayfield(owner.MetaData) == 1;
        var rewards = new List<ProgressionReward> { new(reward, XpSource.Quest, unit, Shadowlands: shadowlands,
            ShadowEligible: shadowEligible, FactionScaling: factionScaling) };
        var plan = player.PlanProgressionRewards(rewards, data, settings);
        committedSpells = [];
        foreach (Item item in items)
        {
            if (!item.Definition.SpellList.TryGetValue(EventType.OnUse, out var spells))
                continue;
            foreach (var spell in spells)
            {
                if (!ItemUseFunctions.TryGetLevelPercentXp(spell, out int percent))
                    continue;
                if (!ReferenceEquals(item.Definition.ResolveApplyOn(player, player, spell), player))
                    throw new InvalidOperationException("A virtual progression reward must target its recipient.");
                // Mark every progression branch, including those ineligible at the planning level,
                // so publication cannot reevaluate it after leveling and grant it a second time.
                committedSpells.Add(spell);
                var subject = new RequirementSubject(stat => plan.Projection.Stats.GetValueOrDefault(stat,
                    player.Stats.GetOrZero(stat)), player.ResolveRequirement);
                if (!ItemTemplate.MeetsRequirements(spell.Requirements, subject, subject, subject))
                    continue;
                rewards.Add(new(percent, XpSource.Daily, ProgressionRewardUnit.LevelPercent, Shadowlands: shadowlands));
                plan = player.PlanProgressionRewards(rewards, data, settings);
            }
        }
        return new(player, reward, plan);
    }

    public void PublishAfterCommit(Player player)
    {
        if (player.Identity != _owner)
            throw new InvalidOperationException("Progression projection owner changed.");
        if (_published)
            return;
        _published = true;
        player.PublishWorldKillXp(_plan);
    }

    internal void SaveComposite(AORebirth.Interfaces.Persistence.Missions.IMissionDaoTransaction transaction)
    {
        if (_plan.Mutation.Research == null && _plan.Mutation.TrainedPerks == null && _plan.Mutation.Qualities.Count == 0)
            return;
        if (transaction is not ICharacterProgressionTransaction composite)
            throw new InvalidOperationException("The reward transaction cannot persist composite progression.");
        composite.SaveCharacterProgression(_plan.Mutation);
    }
}
