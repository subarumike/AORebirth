namespace ZoneEngine_New.Core.Entities;

using System;
using System.Collections.Generic;
using System.Linq;

using AORebirth.Enums;
using AORebirth.Interfaces.Persistence.Characters;

using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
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
    IReadOnlyList<N3Message> levels,
    IReadOnlyList<WorldKillXpFeedback> feedback,
    IReadOnlyList<WorldKillResearchUpdate> researchUpdates,
    IReadOnlyList<InventoryMoveService.LevelingArmorChange> armor,
    WorldKillXpProjection projection,
    int levelAfter,
    int xpModifierAfter)
{
    internal Identity Owner { get; } = owner;
    internal IReadOnlyDictionary<CharacterStat, int> Stats { get; } = stats;
    internal WorldKillXpMutation Mutation { get; } = mutation;
    internal IReadOnlyList<N3Message> Levels { get; } = levels;
    internal IReadOnlyList<WorldKillXpFeedback> Feedback { get; } = feedback;
    internal IReadOnlyList<WorldKillResearchUpdate> ResearchUpdates { get; } = researchUpdates;
    internal IReadOnlyList<InventoryMoveService.LevelingArmorChange> Armor { get; } = armor;
    internal WorldKillXpProjection Projection { get; } = projection;
    internal int LevelAfter { get; } = levelAfter;
    internal int XpModifierAfter { get; } = xpModifierAfter;

    internal void RequirePersistedArmor()
    {
        if (Armor.Any(change => !change.Current.IsPersisted))
            throw new InvalidOperationException("A durable level award requires the character's worn armor to be persisted.");
    }
}

internal sealed record WorldKillXpProjection(
    IReadOnlyDictionary<CharacterStat, int> Stats,
    PersistedResearchData[]? Research,
    int[]? TrainedPerks,
    IReadOnlyList<InventoryMoveService.LevelingArmorChange> Armor);

internal readonly record struct WorldKillXpFeedback(int SideBonus, int Recouped, int Pool, bool Pooled, bool Shadow = false);

internal readonly record struct WorldKillResearchUpdate(int ResearchId, int Applied, int NextGoal, int Remaining);

internal readonly record struct ProgressionEquipment(IdentityType Page, int Slot, Item Item, bool Locked, bool Suppressed);

internal sealed record WorldKillXpInputs(
    StatCollection Stats,
    KeyValuePair<int, int>[] Research,
    int[] TrainedPerks,
    ItemTemplate[] PerkTemplates,
    ProgressionEquipment[] Equipment,
    Action<StatCollection> ApplyBonuses,
    Func<ItemRequirement, bool?> ResolveRequirement,
    bool SuppressXp);

public partial class Player
{
    internal WorldKillXpInputs CaptureWorldKillXpInputs()
    {
        var stats = new StatCollection();
        foreach (var entry in Stats.GetEntries())
        {
            stats.Set(entry.Stat, entry.Base);
            stats.AddBonus(entry.Stat, entry.Bonus);
        }
        bool weaponReady = Inventory.IsHydrated && Inventory.Equipment.IsHydrated;
        bool armorReady = Inventory.IsHydrated && Inventory.Armor.IsHydrated;
        ProgressionEquipment[] equipment = EnumerateProgressionEquipment().ToArray();
        int[] trained = TrainedPerks.Snapshot();
        var locked = PerkLocks.ActiveUntil(DateTime.UtcNow).Select(entry => entry.Id).ToHashSet();
        var nanoIds = Buffs.Select(buff => buff.Id).ToHashSet();
        var nanoLines = Buffs.SelectMany(buff => buff.RequirementLines).ToHashSet();
        var uploaded = UploadedNanoIds.ToHashSet();
        var templates = Playfield?.GetService<IItemTemplateCatalog>();
        bool petOverEquipped = OwnedPets.All.Any(pet => pet.Pet?.IsOverEquipped == true);
        bool alliedCombat = IsAlliedInCombat();
        bool flyingAllowed = PlayfieldEntryFlags.IsFlyingAllowed(Playfield?.MetaData);
        bool canTeleport = RequirementPredicates.CanTeleport(this);
        int attackRating = DamageCalculator.ResolveAttackRating(this);

        return new WorldKillXpInputs(stats, Research.Snapshot(), trained, _perkTemplates, equipment,
            CaptureProgressionBonuses(), Resolve, IsNormalXpSuppressed);

        bool? Resolve(ItemRequirement requirement)
        {
            int id = requirement.Value;
            Operator op = (Operator)requirement.Operator;
            return op switch
            {
                Operator.HasPerk or Operator.HasNotPerk => MeetsPerkRequirement(op, id, trained.Contains(id)),
                Operator.IsPerkLocked or Operator.IsPerkUnlocked => locked.Contains(id) == (op == Operator.IsPerkLocked),
                Operator.IsPetOverEquipped => petOverEquipped,
                Operator.HasWornItem => Wears(id, wieldedOnly: false),
                Operator.HasNotWornItem => !Wears(id, wieldedOnly: false),
                Operator.HasWieldedItem => Wears(id, wieldedOnly: true),
                Operator.HasNotWieldedItem => !Wears(id, wieldedOnly: true),
                Operator.MustNotAlliedCombat or Operator.MustAlliedCombat => alliedCombat == (op == Operator.MustAlliedCombat),
                Operator.ObtainedItem => true,
                _ when ItemTemplate.IsStatComparison(requirement) && (CharacterStat)requirement.StatNumber == CharacterStat.AMS => ItemTemplate.EvaluateRequirement(attackRating, requirement),
                Operator.HasRunningNano or Operator.HasNotRunningNano => nanoIds.Contains(id) == (op == Operator.HasRunningNano),
                Operator.HasRunningNanoLine or Operator.HasNotRunningNanoLine => nanoLines.Contains(id) == (op == Operator.HasRunningNanoLine),
                Operator.HasFormula or Operator.HasNotFormula => RequirementPredicates.EvaluateFormula(op, id, uploaded.Contains(id), templates),
                Operator.FlyingAllowed => flyingAllowed,
                Operator.MustBeAbleToTeleport => canTeleport,
                _ => null
            };
        }

        bool? Wears(int id, bool wieldedOnly) => (wieldedOnly ? weaponReady : armorReady)
            ? equipment.Any(slot => PlayerInventory.MatchesEquipment(slot.Page, slot.Slot, slot.Item, id, wieldedOnly))
            : null;
    }

    private IEnumerable<ProgressionEquipment> EnumerateProgressionEquipment()
    {
        if (!Inventory.IsHydrated)
            yield break;

        foreach (Container page in new[] { Inventory.Equipment, Inventory.Armor, Inventory.Implant })
            foreach (var slot in page.EnumerateSlots())
                yield return new ProgressionEquipment(page.Identity.Type, slot.Key, slot.Value,
                    slot.Value.Locked, slot.Value.PlayshiftSuppressed);
    }

    internal WorldKillXpPlan PlanWorldKillXp(
        IReadOnlyList<WorldKillXpGrant> grants, IGameData gameData, GameplaySettings? gameplay = null,
        WorldKillXpPlan? previous = null, WorldKillXpInputs? inputs = null, FactionKillPolicy? faction = null)
        => PlanWorldKillXp(grants, gameData, gameplay, previous, inputs, preview: false, faction: faction);

    internal void AwardFaction(FactionKillPolicy policy, IGameData data, GameplaySettings? settings)
    {
        if (SaveState.DeferExperience(() => AwardFaction(policy, data, settings)))
            return;
        PublishWorldKillXp(PlanWorldKillXp([], data, settings, faction: policy));
        SaveState.MarkDirty();
    }

    internal bool SetNativeFaction(CharacterStat stat, int value, FactionCatalog catalog)
    {
        if (!catalog.CanSet(stat, value))
            return false;
        if (SaveState.DeferExperience(() => SetNativeFaction(stat, value, catalog)))
            return true;
        Stats.Set(stat, value, StatDetail.Base, dirty: true);
        SaveState.MarkDirty();
        return true;
    }

    internal WorldKillXpPlan PlanProgressionReward(ProgressionReward reward, IGameData data, GameplaySettings? settings)
        => PlanProgressionRewards([reward], data, settings);

    internal WorldKillXpPlan PlanProgressionRewards(IReadOnlyList<ProgressionReward> rewards, IGameData data, GameplaySettings? settings)
        => PlanWorldKillXp(rewards.Select(_ => new WorldKillXpGrant(false, 0, 0, 0, false)).ToArray(), data, settings, null, null,
            preview: false, rewardsOverride: rewards);

    private bool TryQueueResearchSetting(CharacterStat stat, int value, WorldKillResearchUpdate? update = null)
    {
        if (Playfield is not { } owner
            || owner.GetService<ZoneEngine_New.Core.Playfield.PlayfieldManager>()?.WorldKillXp is not { } delivery)
            return false;

        var values = new Dictionary<CharacterStat, int> { [stat] = value };
        var mutation = new WorldKillXpMutation
        {
            Stats = [new CharacterStatData { StatId = (int)stat, StatValue = value }]
        };
        var projection = new WorldKillXpProjection(values, null, null, []);
        var plan = new WorldKillXpPlan(Identity, values, mutation, [], [],
            update is { } research ? [research] : [], [], projection,
            Stats.GetOrOne(CharacterStat.Level), Stats.GetOrZero(CharacterStat.XPModifier));
        delivery.QueueDirectProgression(this, owner, plan);
        return true;
    }

    private WorldKillXpPlan PlanWorldKillXp(
        IReadOnlyList<WorldKillXpGrant> grants, IGameData gameData, GameplaySettings? gameplay,
        WorldKillXpPlan? previous, WorldKillXpInputs? inputs, bool preview, IReadOnlyList<ProgressionReward>? rewardsOverride = null,
        FactionKillPolicy? faction = null)
    {
        ArgumentNullException.ThrowIfNull(grants);
        ArgumentNullException.ThrowIfNull(gameData);
        if (previous != null && previous.Owner != Identity)
            throw new InvalidOperationException("A kill XP projection belongs to another character.");

        if (inputs == null)
            gameplay ??= Playfield?.GetService<GameplaySettings>();
        GameplayXp xpRules = gameplay?.Xp ?? new GameplayXp();
        var values = new Dictionary<CharacterStat, int>();
        var projectedValues = previous == null ? new Dictionary<CharacterStat, int>() : new(previous.Projection.Stats);
        var messages = new List<N3Message>();
        var feedback = new List<WorldKillXpFeedback>();
        var researchUpdates = new List<WorldKillResearchUpdate>();
        var initialArmor = ProjectedArmorOnEquipment(previous, inputs?.Equipment);
        var projectedArmor = initialArmor.Values.ToArray();
        Dictionary<int, int>? remainingResearch = previous?.Projection.Research?
            .ToDictionary(row => row.ResearchId, row => row.RemainingXp);
        HashSet<int>? trainedPerks = previous?.Projection.TrainedPerks?.ToHashSet();
        bool trainedChanged = false;
        StatCollection projected = inputs?.Stats ?? Stats;
        if (previous != null)
            Reproject();

        for (int grantIndex = 0; grantIndex < grants.Count; grantIndex++)
        {
            WorldKillXpGrant grant = grants[grantIndex];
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
            if (rewardsOverride == null && levelBefore >= 200 && grant.Shadowlands == null)
                throw new InvalidOperationException("A legacy pending shadowlevel award has no recorded kill source; reconciliation is required.");
            ProgressionReward reward = rewardsOverride?[grantIndex] ?? new ProgressionReward(grant.Amount, XpSource.Kill,
                Shadowlands: grant.Shadowlands == true, Grey: grant.Grey, Modified: true,
                Earned: grant.Earned, CapPercent: grant.CapPercent);
            ProgressionAward award = ProgressionAwardCalculator.Calculate(gameData, xpRules,
                stat => Read(stat, stat == CharacterStat.XPModifier ? StatDetail.Full : StatDetail.Base),
                amount => AllocateResearch(amount, levelBefore), inputs?.SuppressXp ?? IsNormalXpSuppressed, reward);
            foreach (var pair in award.Stats)
                values[pair.Key] = pair.Value;
            int level = award.LevelAfter;
            if (level > levelBefore)
            {
                int title = TitleLevelFor(level);
                values[CharacterStat.TitleLevel] = title;
                AddResetPoints(TitleLevelFor(levelBefore), title, alien: false);
                projectedArmor = ProjectLevelingArmor(level);
                Reproject();
                ProjectRefill(CharacterStat.Health, CharacterStat.MaxHealth, CharacterStat.PercentRemainingHealth);
                ProjectRefill(CharacterStat.CurrentNano, CharacterStat.MaxNanoEnergy, CharacterStat.PercentRemainingNano);
                if (!preview)
                {
                    int availableIp = Read(CharacterStat.IP) - Read(CharacterStat.UsedIP);
                    for (int gainedLevel = levelBefore + 1; gainedLevel <= level; gainedLevel++)
                        messages.Add(BuildProgressionLevelMessage(gameData, gainedLevel, award.Gained,
                            Read(gainedLevel > 200 ? CharacterStat.SK : CharacterStat.XP), availableIp));
                }
                SettleAlien(Read(CharacterStat.AlienXP));
            }
            if (award.SideBonus > 0 || award.Recouped > 0 || award.Pooled)
                feedback.Add(new WorldKillXpFeedback(award.SideBonus, award.Recouped, award.Pool, award.Pooled, award.Shadow));
        }

        // The captured retail stream publishes XP before faction. The frozen
        // faction result joins this same mutation and the next kill's projection.
        if (faction != null)
            foreach (FactionChange change in faction.Rewards)
            {
                int current = Read(change.Counter, StatDetail.Base);
                int next = gameData.Factions.Apply(change, current);
                if (next != current)
                    values[change.Counter] = next;
            }
        CopyProjectedValues();
        var armor = ResolveArmorChanges(initialArmor, projectedArmor);

        PersistedResearchData[]? research = researchUpdates.Count == 0 ? null : remainingResearch!.OrderBy(pair => pair.Key)
            .Select(pair => new PersistedResearchData { ResearchId = pair.Key, RemainingXp = pair.Value }).ToArray();
        int[]? perks = trainedChanged ? trainedPerks!.Order().ToArray() : null;
        var mutation = preview ? new WorldKillXpMutation() : new WorldKillXpMutation
        {
            Stats = values.Where(pair => !StatCollection.IsRuntimeOnly(pair.Key))
                .Select(pair => new CharacterStatData { StatId = (int)pair.Key, StatValue = pair.Value }).ToArray(),
            Research = research,
            TrainedPerks = perks,
            LastLevelGain = messages.Count == 0 ? null : ProgressionLevelGain(messages[^1]),
            Qualities = armor.Select(change => new ItemQualityData
            {
                InstanceId = change.Current.InstanceId,
                ExpectedQuality = change.Current.Quality,
                FinalQuality = change.Rescaled.Quality
            }).ToArray()
        };

        var projection = new WorldKillXpProjection(projectedValues, research ?? previous?.Projection.Research,
            perks ?? previous?.Projection.TrainedPerks, projectedArmor);
        var plan = new WorldKillXpPlan(Identity, values, mutation, messages, feedback, researchUpdates, armor, projection,
            Math.Max(1, Read(CharacterStat.Level)), Read(CharacterStat.XPModifier));
        // A kill with frozen inputs or a direct armor kill first records the exact entitlement.
        // Check persistence at individual delivery so one piece cannot abort the team's planning.
        // Other callers (including composite quest transactions) still validate before handoff.
        if (!preview && inputs == null && rewardsOverride is not [{ Source: XpSource.Kill }])
            plan.RequirePersistedArmor();
        return plan;

        int Read(CharacterStat stat, StatDetail detail = StatDetail.Full)
        {
            if (!values.TryGetValue(stat, out int value))
                return projected.GetOrZero(stat, detail);
            return detail == StatDetail.Base ? value : value + projected.GetOrZero(stat, StatDetail.Bonus);
        }

        void CopyProjectedValues()
        {
            foreach ((CharacterStat stat, int value) in values)
                projectedValues[stat] = value;
        }

        void Reproject()
        {
            CopyProjectedValues();
            var projectedPerks = trainedChanged || previous?.Projection.TrainedPerks != null ? trainedPerks : null;
            projected = ProjectProgressionStats(projectedValues, projectedArmor, projectedPerks, settleOverEquip: true, inputs);
        }

        InventoryMoveService.LevelingArmorChange[] ProjectLevelingArmor(int level)
        {
            var changes = inputs == null
                ? InventoryMoveService.PlanLevelingArmor(this, level, _items)
                : InventoryMoveService.PlanLevelingArmor(inputs.Equipment.Where(slot => slot.Page == IdentityType.ArmorPage && !slot.Locked)
                    .Select(slot => KeyValuePair.Create(slot.Slot, slot.Item)), level, _items);
            for (int index = 0; index < changes.Length; index++)
            {
                var change = changes[index];
                if (initialArmor.TryGetValue(change.Slot, out var prior) && prior.Rescaled.Quality == change.Rescaled.Quality)
                    changes[index] = prior;
            }
            return changes;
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

        long AllocateResearch(long amount, int level)
        {
            int goal = Read(CharacterStat.PersonalResearchGoal);
            int percent = Read(CharacterStat.PersonalResearchLevel);
            if (goal <= 0 || percent <= 0)
                return 0;

            trainedPerks ??= (inputs?.TrainedPerks ?? TrainedPerks.Snapshot()).ToHashSet();
            int profession = Read(CharacterStat.Profession);
            if (!TryGetTrainableResearch(goal, level, profession, trainedPerks.Contains, out ResearchTier tier))
                return 0;

            long share = CalculateResearchShare(amount, percent, xpRules.Caps.Research, tier.Xp);
            if (share <= 0)
                return 0;

            remainingResearch ??= (inputs?.Research ?? Research.Snapshot()).ToDictionary(pair => pair.Key, pair => pair.Value);
            // One budget per grant, capped against the starting tier. NextId is line-local.
            long budget = share;
            bool completed = false;
            while (budget > 0)
            {
                int remaining = remainingResearch.GetValueOrDefault(goal, tier.Xp);
                int applied = (int)Math.Min(budget, remaining);
                remaining -= applied;
                budget -= applied;
                if (remaining > 0)
                {
                    remainingResearch[goal] = remaining;
                    researchUpdates.Add(new WorldKillResearchUpdate(goal, applied, goal, remaining));
                    break;
                }

                trainedPerks.Add(goal);
                trainedChanged = completed = true;
                remainingResearch.Remove(goal);
                int next = tier.NextId;
                if (next == 0 || !TryGetTrainableResearch(next, level, profession, trainedPerks.Contains, out tier))
                    next = 0;
                values[CharacterStat.PersonalResearchGoal] = next;
                researchUpdates.Add(new WorldKillResearchUpdate(goal, applied, next, 0));
                if (next == 0)
                    break;
                goal = next;
            }
            if (completed)
                Reproject();
            return share - budget;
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

    // A prefix may have published since the prior plan. Match its projected items against the current actor's slots.
    private Dictionary<int, InventoryMoveService.LevelingArmorChange> ProjectedArmorOnEquipment(
        WorldKillXpPlan? previous, ProgressionEquipment[]? captured)
    {
        var result = new Dictionary<int, InventoryMoveService.LevelingArmorChange>();
        if (previous?.Projection.Armor is not { Count: > 0 } previousArmor)
            return result;

        var armor = captured == null ? EnumerateProgressionEquipment() : captured;
        var slots = armor.Where(slot => slot.Page == IdentityType.ArmorPage).ToDictionary(slot => slot.Slot, slot => slot.Item);
        foreach (var change in previousArmor)
        {
            if (slots.TryGetValue(change.Slot, out var item)
                && item.InstanceId == change.Rescaled.InstanceId && item.Quality != change.Rescaled.Quality)
                result.Add(change.Slot, new(change.Slot, item, change.Rescaled));
        }

        return result;
    }

    private static InventoryMoveService.LevelingArmorChange[] ResolveArmorChanges(
        IReadOnlyDictionary<int, InventoryMoveService.LevelingArmorChange> initial,
        InventoryMoveService.LevelingArmorChange[] final)
    {
        if (initial.Count == 0)
            return final;

        // This operation writes only its own change, with the previous operation's quality as its expected value.
        var finalSlots = final.ToDictionary(change => change.Slot);
        var changes = new List<InventoryMoveService.LevelingArmorChange>();
        foreach (var change in final)
        {
            var before = initial.TryGetValue(change.Slot, out var prior) ? prior.Rescaled : change.Current;
            if (before.Quality != change.Rescaled.Quality)
                changes.Add(new(change.Slot, before, change.Rescaled));
        }
        foreach (var prior in initial.Values)
        {
            if (!finalSlots.ContainsKey(prior.Slot))
                changes.Add(new(prior.Slot, prior.Rescaled, prior.Current));
        }

        return changes.ToArray();
    }

    // A regular grant can cross a level threshold before the same kill's alien eligibility is calculated.
    internal (int Level, int XpModifier) PreviewWorldKillProgression(
        IReadOnlyList<WorldKillXpGrant> grants, IGameData gameData, GameplaySettings? gameplay,
        WorldKillXpPlan? previous = null, WorldKillXpInputs? inputs = null)
    {
        WorldKillXpPlan plan = PlanWorldKillXp(grants, gameData, gameplay, previous, inputs, preview: true);
        return (plan.LevelAfter, plan.XpModifierAfter);
    }

    internal WorldKillXpPlan RestoreWorldKillXpPlan(WorldKillXpMutation mutation, IGameData gameData)
    {
        ArgumentNullException.ThrowIfNull(mutation);
        ArgumentNullException.ThrowIfNull(gameData);

        var values = mutation.Stats.ToDictionary(stat => (CharacterStat)stat.StatId, stat => stat.StatValue);
        int levelBefore = Stats.GetOrOne(CharacterStat.Level);
        int levelAfter = values.GetValueOrDefault(CharacterStat.Level, levelBefore);
        if (levelBefore >= 200 && !values.ContainsKey(CharacterStat.SK)
            && values.ContainsKey(CharacterStat.XP))
            throw new InvalidOperationException("Legacy shadowlevel XP mutation requires explicit historical reconciliation.");
        if (levelAfter < levelBefore || levelAfter > MaxXpLevel || (levelAfter > levelBefore) != mutation.LastLevelGain.HasValue)
            throw new InvalidOperationException("Stored kill XP level changes do not match the hydrated character.");

        var armor = RestoreWorldKillXpArmor(mutation.Qualities, levelAfter);
        var research = mutation.Research?.ToArray();
        var perks = mutation.TrainedPerks?.ToArray();
        var projection = new WorldKillXpProjection(values, research, perks, armor);
        StatCollection projected = ProjectProgressionStats(values, armor, perks?.ToHashSet(), settleOverEquip: true);
        var levels = new List<N3Message>();
        if (mutation.LastLevelGain is int gain)
        {
            if (levelBefore >= 200 && !values.ContainsKey(CharacterStat.SK))
                throw new InvalidOperationException("Legacy shadowlevel XP mutation requires explicit historical reconciliation.");
            CharacterStat currency = levelAfter > 200 ? CharacterStat.SK : CharacterStat.XP;
            if (!values.TryGetValue(currency, out int experience) && currency == CharacterStat.XP)
                throw new InvalidOperationException("Stored kill XP level changes require a final XP value.");

            int availableIp = projected.GetOrZero(CharacterStat.IP) - projected.GetOrZero(CharacterStat.UsedIP);
            for (int level = levelBefore + 1; level <= levelAfter; level++)
            {
                if (!gameData.TryGetXpLevel(level, out _))
                    throw new InvalidOperationException($"Stored kill XP level {level} is missing from GameData.");

                N3Message message = BuildProgressionLevelMessage(gameData, level, gain, experience, availableIp);
                if (level == levelAfter)
                {
                    if (message is NewLevelMessage ordinary)
                    {
                        ordinary.LastSaveXp = values.GetValueOrDefault(CharacterStat.LastXP, ordinary.LastSaveXp);
                        ordinary.NextLevelXp = values.GetValueOrDefault(CharacterStat.NextXP, ordinary.NextLevelXp);
                    }
                    else if (message is ShadowLevelMessage shadow)
                    {
                        shadow.LastLevelSk = values.GetValueOrDefault(CharacterStat.LastXP, shadow.LastLevelSk);
                        shadow.NextLevelSk = values.GetValueOrDefault(CharacterStat.NextXP, shadow.NextLevelSk);
                    }
                }
                levels.Add(message);
            }
        }

        // The client may already have received FullCharacter from the pre-commit state.
        // Publish the changed rows from the committed projection without replaying XP feedback.
        int goal = values.GetValueOrDefault(CharacterStat.PersonalResearchGoal,
            Stats.GetOrZero(CharacterStat.PersonalResearchGoal));
        var researchUpdates = new List<WorldKillResearchUpdate>();
        if (perks != null)
            foreach (int id in perks)
                if (!TrainedPerks.Contains(id) && ResearchCatalog.TryGet(id, out _))
                    researchUpdates.Add(new(id, 0, goal, 0));
        if (research != null)
            foreach (PersistedResearchData row in research)
                if (!Research.TryGetRemaining(row.ResearchId, out int remaining) || remaining != row.RemainingXp)
                    researchUpdates.Add(new(row.ResearchId, 0, goal, row.RemainingXp));
        if (values.ContainsKey(CharacterStat.PersonalResearchGoal) && goal > 0
            && researchUpdates.All(update => update.ResearchId != goal) && ResearchCatalog.TryGet(goal, out ResearchTier tier))
        {
            int remaining = research?.FirstOrDefault(row => row.ResearchId == goal)?.RemainingXp
                ?? (Research.TryGetRemaining(goal, out int stored) ? stored : tier.Xp);
            researchUpdates.Add(new(goal, 0, goal, remaining));
        }

        return new WorldKillXpPlan(Identity, values, mutation, levels, [], researchUpdates, armor, projection,
            levelAfter, projected.GetOrZero(CharacterStat.XPModifier));
    }

    private InventoryMoveService.LevelingArmorChange[] RestoreWorldKillXpArmor(IList<ItemQualityData> qualities, int level)
    {
        if (qualities.Count == 0)
            return [];

        var available = InventoryMoveService.PlanLevelingArmor(this, level, _items)
            .ToDictionary(change => change.Current.InstanceId);
        var restored = new InventoryMoveService.LevelingArmorChange[qualities.Count];
        for (int index = 0; index < qualities.Count; index++)
        {
            ItemQualityData quality = qualities[index];
            if (!available.Remove(quality.InstanceId, out var change) || !change.Current.IsPersisted
                || change.Current.Quality != quality.ExpectedQuality || change.Rescaled.Quality != quality.FinalQuality)
                throw new InvalidOperationException($"Stored kill XP armor change does not match owned item {quality.InstanceId}.");

            restored[index] = change;
        }

        return restored;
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
            if (update.Applied > 0)
                ClientFeedback.SendFormattedWithUnknown1(this, ClientFeedback.ResearchAllocatedChannel,
                    ClientFeedback.XpAllocatedToResearch, update.Applied);
            SendPerkUpdate(update.ResearchId, update.NextGoal, update.Remaining);
        }
        if (plan.Levels.Count > 0)
        {
            Stats.MarkDirty(CharacterStat.IP);
            if (!IsDead)
                ApplyLevelVitals();
            foreach (N3Message level in plan.Levels)
                Session?.Send(level);
        }
        FlushDirtyStats();
        foreach (WorldKillXpFeedback result in plan.Feedback)
        {
            if (result.Shadow)
            {
                if (result.Pooled)
                    ClientFeedback.SendFormatted(this, ClientFeedback.PlainText, $"Your shadowknowledge pool is now {result.Pool} SK.");
                else if (result.Recouped > 0)
                    ClientFeedback.SendFormatted(this, ClientFeedback.PlainText, $"You recouped {result.Recouped} SK. Your shadowknowledge pool is now {result.Pool} SK.");
            }
            else if (result.Pooled)
                ClientFeedback.SendFormatted(this, ClientFeedback.DeathXpAddedToPool, result.Pool);
            else
                SendRegularXpFeedback(result.SideBonus, result.Recouped, result.Pool);
        }
    }
}
