namespace ZoneEngine_New.Core.Entities;

using System;
using System.Collections.Generic;
using System.Linq;

using AORebirth.Interfaces.Persistence.Characters;

using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;

internal sealed class WorldKillXpPlan(
    Identity owner,
    IReadOnlyDictionary<CharacterStat, int> stats,
    WorldKillXpMutation mutation,
    IReadOnlyList<NewLevelMessage> levels,
    IReadOnlyList<WorldKillXpFeedback> feedback,
    IReadOnlyList<WorldKillResearchUpdate> researchUpdates,
    IReadOnlyList<InventoryMoveService.LevelingArmorChange> armor,
    int levelAfter,
    int xpModifierAfter)
{
    internal Identity Owner { get; } = owner;
    internal IReadOnlyDictionary<CharacterStat, int> Stats { get; } = stats;
    internal WorldKillXpMutation Mutation { get; } = mutation;
    internal IReadOnlyList<NewLevelMessage> Levels { get; } = levels;
    internal IReadOnlyList<WorldKillXpFeedback> Feedback { get; } = feedback;
    internal IReadOnlyList<WorldKillResearchUpdate> ResearchUpdates { get; } = researchUpdates;
    internal IReadOnlyList<InventoryMoveService.LevelingArmorChange> Armor { get; } = armor;
    internal int LevelAfter { get; } = levelAfter;
    internal int XpModifierAfter { get; } = xpModifierAfter;
}

internal readonly record struct WorldKillXpFeedback(int SideBonus, int Recouped, int Pool, bool Pooled);

internal readonly record struct WorldKillResearchUpdate(int ResearchId, int Applied, int NextGoal, int Remaining);

public partial class Player
{
    internal WorldKillXpPlan PlanWorldKillXp(
        IReadOnlyList<WorldKillXpGrant> grants, IGameData gameData, GameplaySettings? gameplay = null)
        => PlanWorldKillXp(grants, gameData, gameplay, preview: false);

    private WorldKillXpPlan PlanWorldKillXp(
        IReadOnlyList<WorldKillXpGrant> grants, IGameData gameData, GameplaySettings? gameplay, bool preview)
    {
        ArgumentNullException.ThrowIfNull(grants);
        ArgumentNullException.ThrowIfNull(gameData);

        gameplay ??= Playfield?.GetService<GameplaySettings>();
        GameplayXp xpRules = gameplay?.Xp ?? new GameplayXp();
        var values = new Dictionary<CharacterStat, int>();
        var messages = new List<NewLevelMessage>();
        var feedback = new List<WorldKillXpFeedback>();
        var researchUpdates = new List<WorldKillResearchUpdate>();
        InventoryMoveService.LevelingArmorChange[] armor = [];
        Dictionary<int, int>? remainingResearch = null;
        HashSet<int>? trainedPerks = null;
        bool trainedChanged = false;
        StatCollection projected = Stats;

        foreach (WorldKillXpGrant grant in grants)
        {
            if (grant.Alien)
            {
                int amount = grant.Amount;
                if (amount > 0)
                {
                    int currentLevel = Read(CharacterStat.AlienLevel);
                    if (gameData.TryGetAlienXpLevel(currentLevel + 1, out AlienXpLevelEntry current))
                        amount = CapXpGrant(amount, grant.CapPercent, current.NextLevelXp);
                    SettleAlien((long)Read(CharacterStat.AlienXP) + amount);
                }
                if (grant.CountInvader)
                {
                    int kills = Read(CharacterStat.InvadersKilled);
                    if (kills < int.MaxValue)
                        values[CharacterStat.InvadersKilled] = kills + 1;
                }
                continue;
            }

            int levelBefore = Math.Max(1, Read(CharacterStat.Level));
            if (grant.Amount <= 0 || !gameData.TryGetXpLevel(levelBefore, out XpLevelEntry entry))
                continue;

            int research = AllocateResearch(grant.Amount, levelBefore);
            int afterResearch = grant.Amount - research;
            if (afterResearch <= 0)
                continue;

            int amountCapped = CapXpGrant(afterResearch, grant.CapPercent, entry.NextLevelXp);
            int pool = Read(CharacterStat.DeathXpPool, StatDetail.Base);
            if (IsNormalXpSuppressed)
            {
                if (amountCapped > 0)
                {
                    int grown = GrowDeathXpPool(pool, amountCapped);
                    SetPool(grown);
                    feedback.Add(new WorldKillXpFeedback(0, 0, grown, Pooled: true));
                }
                continue;
            }

            int recouped = CalculateDeathPoolRecovery(pool, grant.Earned, xpRules.DefaultXpPoolRecoveryPercent,
                Read(CharacterStat.RegainXPPercentage));
            if (recouped > 0)
            {
                pool -= recouped;
                SetPool(pool);
            }

            int gained = amountCapped + recouped;
            (int xp, int level, int lastXp, int nextXp) =
                ResolveRegularXpAward(gameData, levelBefore, Read(CharacterStat.XP), gained, entry);
            values[CharacterStat.XP] = xp;
            values[CharacterStat.Level] = level;
            values[CharacterStat.LastXP] = lastXp;
            values[CharacterStat.NextXP] = nextXp;

            if (level > levelBefore)
            {
                int title = TitleLevelFor(level);
                values[CharacterStat.TitleLevel] = title;
                AddResetPoints(TitleLevelFor(levelBefore), title, alien: false);
                armor = InventoryMoveService.PlanLevelingArmor(this, level, _items);
                if (!preview && armor.Any(change => !change.Current.IsPersisted))
                    throw new InvalidOperationException("A durable level award requires the character's worn armor to be persisted.");

                Reproject();
                ProjectRefill(CharacterStat.Health, CharacterStat.MaxHealth, CharacterStat.PercentRemainingHealth);
                ProjectRefill(CharacterStat.CurrentNano, CharacterStat.MaxNanoEnergy, CharacterStat.PercentRemainingNano);
                if (!preview)
                {
                    int availableIp = Read(CharacterStat.IP) - Read(CharacterStat.UsedIP);
                    for (int gainedLevel = levelBefore + 1; gainedLevel <= level; gainedLevel++)
                        messages.Add(BuildNewLevelMessage(gameData, gainedLevel, gained, Read(CharacterStat.XP), availableIp));
                }

                SettleAlien(Read(CharacterStat.AlienXP));
            }

            int sideBonus = grant.Amount - grant.Earned;
            if (sideBonus > 0 || recouped > 0)
                feedback.Add(new WorldKillXpFeedback(sideBonus, recouped, pool, Pooled: false));
        }

        var mutation = preview ? new WorldKillXpMutation() : new WorldKillXpMutation
        {
            Stats = values.Select(pair => new CharacterStatData { StatId = (int)pair.Key, StatValue = pair.Value }).ToArray(),
            Research = researchUpdates.Count == 0 ? null : remainingResearch!.OrderBy(pair => pair.Key)
                .Select(pair => new PersistedResearchData { ResearchId = pair.Key, RemainingXp = pair.Value }).ToArray(),
            TrainedPerks = trainedChanged ? trainedPerks!.Order().ToArray() : null,
            Qualities = armor.Select(change => new ItemQualityData
            {
                InstanceId = change.Current.InstanceId,
                ExpectedQuality = change.Current.Quality,
                FinalQuality = change.Rescaled.Quality
            }).ToArray()
        };

        return new WorldKillXpPlan(Identity, values, mutation, messages, feedback, researchUpdates, armor,
            Math.Max(1, Read(CharacterStat.Level)), Read(CharacterStat.XPModifier));

        int Read(CharacterStat stat, StatDetail detail = StatDetail.Full)
        {
            if (!values.TryGetValue(stat, out int value))
                return projected.GetOrZero(stat, detail);
            return detail == StatDetail.Base ? value : value + projected.GetOrZero(stat, StatDetail.Bonus);
        }

        void Reproject() => projected = ProjectProgressionStats(values, armor, trainedChanged ? trainedPerks : null,
            settleOverEquip: true);

        void SetPool(int pool)
        {
            values[CharacterStat.DeathXpPool] = pool;
            values[CharacterStat.UnsavedXP] = pool;
        }

        void AddResetPoints(int before, int after, bool alien)
        {
            int points = ResetPointsBetween(gameplay?.IpResetPoints, before, after, alien);
            if (points > 0)
                values[CharacterStat.RP] = Math.Max(0, Read(CharacterStat.RP, StatDetail.Base)) + points;
        }

        void SettleAlien(long progress)
        {
            int before = Read(CharacterStat.AlienLevel);
            (int level, int remaining, int next) = ResolveAlienXpLevel(
                gameData, Math.Max(1, Read(CharacterStat.Level)), before, progress);
            values[CharacterStat.AlienLevel] = level;
            values[CharacterStat.AlienXP] = remaining;
            values[CharacterStat.AlienNextXP] = next;
            AddResetPoints(before, level, alien: true);
        }

        int AllocateResearch(int amount, int level)
        {
            int goal = Read(CharacterStat.PersonalResearchGoal);
            int percent = Read(CharacterStat.PersonalResearchLevel);
            if (goal <= 0 || percent <= 0)
                return 0;

            trainedPerks ??= TrainedPerks.Snapshot().ToHashSet();
            int profession = Read(CharacterStat.Profession);
            if (!TryGetTrainableResearch(goal, level, profession, trainedPerks.Contains, out ResearchTier tier))
                return 0;

            long share = CalculateResearchShare(amount, percent, xpRules.Caps.Research, tier.Xp);
            if (share <= 0)
                return 0;

            remainingResearch ??= Research.Snapshot().ToDictionary(pair => pair.Key, pair => pair.Value);
            int remaining = remainingResearch.GetValueOrDefault(goal, tier.Xp);
            int applied = (int)Math.Min(share, remaining);
            remaining -= applied;
            int nextGoal = goal;
            if (remaining == 0)
            {
                trainedChanged |= trainedPerks.Add(goal);
                remainingResearch.Remove(goal);
                nextGoal = tier.NextId != 0 && TryGetTrainableResearch(tier.NextId, level, profession, trainedPerks.Contains, out _)
                    ? tier.NextId : 0;
                values[CharacterStat.PersonalResearchGoal] = nextGoal;
                Reproject();
            }
            else
            {
                remainingResearch[goal] = remaining;
            }
            researchUpdates.Add(new WorldKillResearchUpdate(goal, applied, nextGoal, remaining));
            return applied;
        }

        void ProjectRefill(CharacterStat vital, CharacterStat maximum, CharacterStat percent)
        {
            int max = projected.GetOrZero(maximum);
            if (max <= 0)
                return;
            int full = max + Math.Min(0, projected.GetOrZero(vital, StatDetail.Bonus));
            values[percent] = (int)Math.Clamp((long)full * 100 / max, full > 0 ? 1 : 0, 100);
        }
    }

    // A regular grant can cross a level threshold before the same kill's alien eligibility is calculated.
    internal (int Level, int XpModifier) PreviewWorldKillProgression(
        IReadOnlyList<WorldKillXpGrant> grants, IGameData gameData, GameplaySettings? gameplay)
    {
        WorldKillXpPlan plan = PlanWorldKillXp(grants, gameData, gameplay, preview: true);
        return (plan.LevelAfter, plan.XpModifierAfter);
    }

    internal void PublishWorldKillXp(WorldKillXpPlan plan, bool recovering = false)
    {
        if (plan.Owner != Identity)
            throw new InvalidOperationException("A durable kill award belongs to another character.");

        foreach ((CharacterStat stat, int value) in plan.Stats)
            Stats.Set(stat, value, StatDetail.Base, dirty: !recovering && !StatCollection.IsServerOnly(stat));

        if (plan.Mutation.Research is { } research)
            Research.Restore(research.Select(row => new ResearchProgressRecord(row.ResearchId, row.RemainingXp)));

        InventoryMoveService.PublishLevelingArmor(this, plan.Armor, recovering);
        if (plan.Mutation.TrainedPerks is { } perks)
        {
            TrainedPerks.Restore(perks);
            if (recovering)
                RebasePerkTemplates();
            else
                OnTrainedPerksChanged(null);
        }

        if (recovering)
        {
            if (plan.Levels.Count > 0 || plan.Mutation.TrainedPerks != null)
                Rebase();
            return;
        }

        foreach (WorldKillResearchUpdate update in plan.ResearchUpdates)
        {
            ClientFeedback.SendFormattedWithUnknown1(this, ClientFeedback.ResearchAllocatedChannel,
                ClientFeedback.XpAllocatedToResearch, update.Applied);
            SendPerkUpdate(update.ResearchId, update.NextGoal, update.Remaining);
        }
        if (plan.Levels.Count > 0)
        {
            Stats.MarkDirty(CharacterStat.IP);
            if (!IsDead)
                ApplyLevelVitals();
            foreach (NewLevelMessage level in plan.Levels)
                Session?.Send(level);
        }
        FlushDirtyStats();
        foreach (WorldKillXpFeedback result in plan.Feedback)
        {
            if (result.Pooled)
                ClientFeedback.SendFormatted(this, ClientFeedback.DeathXpAddedToPool, result.Pool);
            else
                SendRegularXpFeedback(result.SideBonus, result.Recouped, result.Pool);
        }
    }
}
