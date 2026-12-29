namespace ZoneEngine_New.Core.Entities;

using System;
using System.Collections.Generic;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Configuration;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.GameData;

internal readonly record struct ProgressionReward(
    long Amount, XpSource Source, ProgressionRewardUnit Unit = ProgressionRewardUnit.Experience,
    bool Shadowlands = false, bool Grey = false, bool Modified = false, long Earned = 0,
    double? CapPercent = null, bool? ShadowEligible = null, bool? FactionScaling = null,
    bool Uncapped = false, bool SideBonus = true, bool NormalizeLegacyProgress = false);

internal sealed record ProgressionAward(
    Dictionary<CharacterStat, int> Stats, int LevelBefore, int LevelAfter, long ResearchXp,
    int Gained, int SideBonus, int Recouped, int Pool, bool Pooled, bool Shadow);

/// <summary>
/// The one numerical award calculation. Callers retain their existing publication and transaction owners.
/// Research is planned in XP units; shadowknowledge balances, caps and death recovery use SK units.
/// </summary>
internal static class ProgressionAwardCalculator
{
    internal static ProgressionAward Calculate(IGameData data, GameplayXp rules,
        Func<CharacterStat, int> read, Func<long, long> research, bool suppressed, ProgressionReward reward)
    {
        int before = Math.Max(1, read(CharacterStat.Level));
        var values = new Dictionary<CharacterStat, int>();
        bool shadow = before >= 200; // Native GUI.dll currency switch, not an authored level requirement.
        ProgressionAward Result(int level = -1, long allocated = 0, int gained = 0, int side = 0,
            int recouped = 0, int pool = 0, bool pooled = false)
            => new(values, before, level < 0 ? before : level, allocated, gained, side, recouped, pool, pooled, shadow);
        if (reward.Amount <= 0)
            return Result();
        if (!data.TryGetXpLevel(before, out XpLevelEntry current))
            throw new InvalidOperationException("A progression reward requires the current level's validated GameData row.");
        ShadowKnowledgePolicy? sk = data.Progression.ShadowKnowledge;
        if (shadow && sk == null)
            throw new InvalidOperationException("Shadowknowledge requires validated canonical Progression.json.");
        if (shadow && before < sk!.MaximumLevel && (read(CharacterStat.SK) < data.Progression.ShadowFloor(before)
            || (long)read(CharacterStat.SK) >= (long)data.Progression.ShadowFloor(before) + current.NextLevelXp))
            throw new InvalidOperationException("Stored SK is outside this shadowlevel's cumulative range; historical reconciliation is required.");

        bool entitled = (read(CharacterStat.Expansion) & Player.ShadowlandsExpansionBit) != 0;
        bool eligible = reward.ShadowEligible ?? (reward.Source == XpSource.Kill
            ? reward.Shadowlands && !reward.Grey
            : reward.Source == XpSource.Daily ? sk?.DailyShadowKnowledge == true
            : reward.Source == XpSource.Quest && sk?.QuestShadowKnowledge == true);
        bool factionScaling = reward.FactionScaling ?? (reward.Unit == ProgressionRewardUnit.ShadowKnowledge
            ? false : reward.Source == XpSource.Kill || (reward.Source == XpSource.Daily
                ? sk?.DailyFactionScaling == true : sk?.QuestFactionScaling == true));

        if (shadow && (!entitled || !eligible))
        {
            // A Rubi-Ka kill cannot become SK just because delivery happens in a Shadowlands playfield.
            long allocated = entitled && !reward.Grey && reward.Source == XpSource.Kill
                && sk!.RubikaKillResearch ? research(reward.Amount) : 0;
            return Result(allocated: allocated);
        }
        if (!shadow && reward.Unit == ProgressionRewardUnit.ShadowKnowledge)
            throw new InvalidOperationException("A shadowknowledge-denominated reward cannot be spent below level 200.");

        long amount = reward.Amount;
        ProgressionRewardUnit unit = reward.Unit;
        if (unit == ProgressionRewardUnit.LevelPercent)
        {
            amount = checked((long)current.NextLevelXp * amount / 100);
            unit = shadow ? ProgressionRewardUnit.ShadowKnowledge : ProgressionRewardUnit.Experience;
        }
        long earned = reward.Modified ? reward.Earned : amount;
        if (!reward.Modified)
        {
            if (reward.Source == XpSource.Kill)
                earned = Math.Clamp(earned * (100L + read(CharacterStat.XPModifier)) / 100, 0, int.MaxValue);
            earned = Scale(earned, rules.RateMultiplier(reward.Shadowlands));
            amount = reward.SideBonus
                ? (long)Math.Clamp(earned + earned * rules.SideBonusPercent / 100, 0, int.MaxValue) : earned;
        }

        if (shadow)
        {
            int faction = sk!.FactionStats.TryGetValue(read(CharacterStat.Side), out CharacterStat factionStat)
                ? read(factionStat) : 0;
            if (unit == ProgressionRewardUnit.Experience)
            {
                amount = factionScaling ? sk.ConvertXp(amount, faction) : amount / sk.XpPerSk;
                earned = factionScaling ? sk.ConvertXp(earned, faction) : earned / sk.XpPerSk;
            }
            else if (factionScaling)
            {
                amount = sk.ScaleSk(amount, faction);
                earned = sk.ScaleSk(earned, faction);
            }
        }
        amount = Math.Clamp(amount, 0, int.MaxValue);
        earned = Math.Clamp(earned, 0, int.MaxValue);
        long xpDenominator = shadow ? sk!.XpPerSk : 1;
        long researchXp = research(checked(amount * xpDenominator));
        if (researchXp < 0 || researchXp > amount * xpDenominator)
            throw new InvalidOperationException("Research allocation exceeded the denominated award.");
        long remaining = (amount * xpDenominator - researchXp) / xpDenominator;
        double? cap = reward.Uncapped || reward.Source == XpSource.Daily ? null
            : reward.CapPercent ?? (reward.Source == XpSource.Kill ? rules.Caps.KillXp : rules.Caps.Quest);
        int capped = cap is double percent && current.NextLevelXp > 0
            ? (int)Math.Min(remaining, GameplayXpCaps.Of(percent, current.NextLevelXp)) : (int)remaining;
        CharacterStat poolStat = shadow ? CharacterStat.DeathSkPool : CharacterStat.DeathXpPool;
        int pool = Math.Max(0, read(poolStat));
        // Research is still earned at the cap. Do not bank, recoup or publish discarded SK,
        // even when XP is disabled.
        if (shadow && before >= sk!.MaximumLevel && !sk.PoolAtMaximumLevel)
            return Result(allocated: researchXp, pool: pool);
        if (suppressed || (shadow && before >= sk!.MaximumLevel))
        {
            int grown = (int)Math.Min(int.MaxValue, (long)pool + capped);
            if (grown != pool)
            {
                values[poolStat] = grown;
                values[CharacterStat.UnsavedXP] = grown;
            }
            return Result(allocated: researchXp, pool: grown, pooled: true);
        }
        int recovered = 0;
        if (reward.Source == XpSource.Kill && remaining > 0)
        {
            long recoveryPercent = rules.DefaultXpPoolRecoveryPercent + Math.Max(0, read(CharacterStat.RegainXPPercentage));
            recovered = recoveryPercent <= 0 || earned <= 0 ? 0 : (int)Math.Min(pool, Math.Max(1, earned * recoveryPercent / 100));
            // On the final level-up, only withdraw pool credit that can actually be used.
            if (shadow && !sk!.PoolAtMaximumLevel && recovered > 0)
            {
                long room = (long)data.Progression.ShadowFloor(sk.MaximumLevel) - read(CharacterStat.SK) - capped;
                recovered = (int)Math.Clamp(room, 0, recovered);
            }
            if (recovered > 0)
            {
                pool -= recovered;
                values[poolStat] = pool;
                values[CharacterStat.UnsavedXP] = pool;
            }
        }
        int gained = (int)Math.Min(int.MaxValue, (long)capped + recovered);
        if (gained <= 0)
            return Result(allocated: researchXp, pool: pool);
        int level = before;
        if (shadow)
        {
            long progress = checked((long)Math.Max(0, read(CharacterStat.SK)) + gained);
            while (level < sk!.MaximumLevel && data.TryGetXpLevel(level, out XpLevelEntry step)
                && step.NextLevelXp > 0 && progress >= (long)data.Progression.ShadowFloor(level) + step.NextLevelXp)
            {
                level++;
            }
            long overflow = level >= sk!.MaximumLevel ? Math.Max(0, progress - data.Progression.ShadowFloor(level)) : 0;
            values[CharacterStat.SK] = checked((int)(progress - overflow));
            if (!sk.PoolAtMaximumLevel)
                gained -= (int)overflow;
            if (overflow > 0 && sk.PoolAtMaximumLevel)
            {
                values[CharacterStat.DeathSkPool] = (int)Math.Min(int.MaxValue, pool + overflow);
                values[CharacterStat.UnsavedXP] = values[CharacterStat.DeathSkPool];
            }
            if (level > before)
                values[CharacterStat.SavedSk] = data.Progression.ShadowFloor(level);
            SetBar(values, data, level, entitled);
        }
        else
        {
            long previous = read(CharacterStat.XP);
            if (reward.NormalizeLegacyProgress && previous < current.FloorXp)
                previous += current.FloorXp;
            int xp = (int)Math.Clamp(previous + gained, 0, int.MaxValue);
            while (level < 200 && current.NextLevelXp > 0 && (long)xp >= (long)current.FloorXp + current.NextLevelXp)
            {
                if (!data.TryGetXpLevel(level + 1, out XpLevelEntry next))
                    break;
                level = next.Level;
                current = next;
            }
            // Retain ordinary XP overflow as ordinary XP. It is never retroactively converted to SK.
            values[CharacterStat.XP] = xp;
            SetBar(values, data, level, entitled);
            if (level >= 200)
            {
                values[CharacterStat.SK] = read(CharacterStat.SK);
                values[CharacterStat.UnsavedXP] = Math.Max(0, read(CharacterStat.DeathSkPool));
            }
        }
        values[CharacterStat.Level] = level;
        return Result(level, researchXp, gained, (int)Math.Max(0, amount - earned), recovered, pool);
    }

    internal static void SetBar(Dictionary<CharacterStat, int> values, IGameData data, int level, bool entitled)
    {
        if (level >= 200)
        {
            int floor = data.Progression.ShadowFloor(level);
            values[CharacterStat.LastXP] = floor;
            values[CharacterStat.NextXP] = entitled && level < 220 && data.TryGetXpLevel(level, out XpLevelEntry sk)
                ? checked(floor + sk.NextLevelXp) : 0;
        }
        else if (data.TryGetXpLevel(level, out XpLevelEntry xp))
        {
            values[CharacterStat.LastXP] = xp.FloorXp;
            values[CharacterStat.NextXP] = xp.NextLevelXp > 0 ? checked(xp.FloorXp + xp.NextLevelXp) : 0;
        }
    }

    static long Scale(long value, double multiplier)
        => (long)Math.Clamp(Math.Round(value * multiplier, MidpointRounding.AwayFromZero), 0, int.MaxValue);
}
