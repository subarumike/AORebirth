namespace ZoneEngine_New.Core.Knubot;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using AORebirth.Enums;

using SmokeLounge.AOtomation.Messaging.GameData;

using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Missions;
using ZoneEngine_New.Core.Quests;
using MissionState = AORebirth.Interfaces.Persistence.Missions.MissionLifecycleState;

/// <summary>The player and NPC one conversation step is evaluated for.</summary>
public sealed class KnubotContext(Player player, NpcCharacter npc, KnubotScript script, bool met, QuestService quests)
{
    public Player Player { get; } = player;
    public NpcCharacter Npc { get; } = npc;
    public KnubotScript Script { get; } = script;

    /// <summary>The player opened this script's chat before (this server run only; durable flags are not decided yet).</summary>
    public bool Met { get; } = met;

    public QuestService Quests { get; } = quests;
    internal AuthoredQuestService? AuthoredQuests => Player.Playfield?.GetService<AuthoredQuestService>();
}

/// <summary>Catalogs a script is resolved against when it loads.</summary>
public sealed class KnubotLoadContext(QuestCatalog quests, IGameData gameData, IItemTemplateCatalog items,
    AuthoredQuestCatalog? authoredQuests = null)
{
    HashItemCatalog? _preparedItems;
    public QuestCatalog Quests { get; } = quests;
    public IGameData GameData { get; } = gameData;
    public IItemTemplateCatalog Items { get; } = items;
    internal AuthoredQuestCatalog? AuthoredQuests { get; } = authoredQuests;

    internal KnubotLoadContext WithItemTemplates(HashItemCatalog prepared)
        => new(Quests, GameData, Items, AuthoredQuests) { _preparedItems = prepared };

    internal bool CanResolveItemHash(string hash)
        => _preparedItems?.CanResolveItem(hash) ?? GameData.CanResolveItemHash(hash);

    /// <summary>Every AOID an item hash can produce, so carried items match whatever QL they were minted at.</summary>
    public bool TryItemTemplates(string hash, out HashSet<int> templateIds)
    {
        templateIds = new HashSet<int>();
        if (string.IsNullOrEmpty(hash) || !CanResolveItemHash(hash))
            return false;

        var leaves = new List<HashInstance>();
        if (_preparedItems is null)
            GameData.CollectHashLeafInstances(hash, leaves);
        else
            _preparedItems.CollectLeafInstances(hash, leaves);
        foreach (HashInstance leaf in leaves)
            templateIds.UnionWith(leaf.TemplateIds);

        return templateIds.Count > 0;
    }
}

/// <summary>
/// One check from an <c>If</c> list. Prefix <c>!</c> to negate. Forms:
/// <c>quest HASH none|active|done|failed|expired|abandoned</c> (<c>done</c> is the quest's mission bit when it has one,
/// else a completed journal entry), <c>HasQuest HASH</c> (in the journal now),
/// <c>HasAnyQuest HASH,HASH,...</c> (any of them in the journal now),
/// <c>HasCompletedQuest HASH</c> (the quest's mission bit), <c>has ITEMHASH [count]</c>, <c>met</c>.
/// <c>holds ITEMHASH [count]</c> includes storage and fails closed during a trade.
/// Stat checks are <c>Requirements</c> rows, compiled by <see cref="TryParseRequirements"/>.
/// </summary>
public abstract record KnubotCondition(bool Negated)
{
    public bool Passes(KnubotContext context) => Test(context) != Negated;

    protected abstract bool Test(KnubotContext context);

    public static bool All(KnubotCondition[] conditions, KnubotContext context)
    {
        foreach (KnubotCondition condition in conditions)
        {
            if (!condition.Passes(context))
                return false;
        }

        return true;
    }

    public static bool TryParse(string text, KnubotLoadContext load, out KnubotCondition condition, out string error)
    {
        condition = null!;
        error = string.Empty;
        string trimmed = (text ?? string.Empty).Trim();
        bool negated = trimmed.StartsWith('!');
        string[] words = trimmed.TrimStart('!').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            error = "empty condition";
            return false;
        }

        switch (words[0].ToLowerInvariant())
        {
            case "quest":
                if (words.Length != 3 || !load.Quests.TryGet(words[1], out QuestTemplate quest))
                {
                    error = "expected 'quest HASH state' with a Quests.json hash: " + trimmed;
                    return false;
                }

                if (!TryQuestState(words[2], out QuestState? state))
                {
                    error = "unknown quest state '" + words[2] + "' (none, active, done, failed, expired, abandoned)";
                    return false;
                }

                condition = state == QuestState.Completed && quest.MissionBit is int doneBit
                    ? new KnubotMissionBitCondition(negated, doneBit)
                    : new KnubotQuestCondition(negated, words[1], state);
                return true;

            case "authored":
                if (words.Length != 3 || load.AuthoredQuests?.Definitions.Any(d => d.QuestId == words[1]) != true
                    || words[2] is not ("active" or "done" or "started"))
                {
                    error = "expected 'authored QUEST active|done|started' with a known authored quest";
                    return false;
                }
                condition = new KnubotAuthoredCondition(negated, words[1], words[2]);
                return true;

            case "activitychoice":
                if (words.Length != 3 || !load.Quests.TryGet(words[1], out var root)
                    || root.Instance is not { Sequence: null } instance || root.NextStep == null
                    || !instance.Rooms.Any(r => r.Key == words[2]))
                {
                    error = "Unknown activity choice: " + trimmed;
                    return false;
                }
                condition = new KnubotActivityChoice(negated, root, words[2]);
                return true;

            case "questprogress":
                if (words.Length != 3 || !load.Quests.TryGet(words[1], out var mission)
                    || !int.TryParse(words[2], NumberStyles.None, CultureInfo.InvariantCulture, out int progress)
                    || progress >= mission.RequiredCount)
                {
                    error = "expected 'QuestProgress HASH count' with a known quest and active progress: " + trimmed;
                    return false;
                }
                condition = new KnubotQuestCondition(negated, words[1], QuestState.Active, progress);
                return true;

            case "hasquest":
                if (words.Length != 2 || !load.Quests.TryGet(words[1], out _))
                {
                    error = "expected 'HasQuest HASH' with a Quests.json hash: " + trimmed;
                    return false;
                }

                condition = new KnubotQuestCondition(negated, words[1], QuestState.Active);
                return true;

            case "hasanyquest":
                string[] hashes = string.Join(' ', words, 1, words.Length - 1)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (hashes.Length == 0)
                {
                    error = "expected 'HasAnyQuest HASH,HASH,...': " + trimmed;
                    return false;
                }

                foreach (string hash in hashes)
                {
                    if (!load.Quests.TryGet(hash, out _))
                    {
                        error = "HasAnyQuest names unknown Quests.json hash '" + hash + "': " + trimmed;
                        return false;
                    }
                }

                condition = new KnubotAnyQuestCondition(negated, hashes);
                return true;

            case "hascompletedquest":
                if (words.Length != 2 || !load.Quests.TryGet(words[1], out QuestTemplate completed))
                {
                    error = "expected 'HasCompletedQuest HASH' with a Quests.json hash: " + trimmed;
                    return false;
                }

                if (completed.MissionBit is not int bit)
                {
                    error = "quest " + words[1] + " has no MissionBit for HasCompletedQuest: " + trimmed;
                    return false;
                }

                condition = new KnubotMissionBitCondition(negated, bit);
                return true;

            case "holds":
            case "has":
                int count = 1;
                if (words.Length < 2 || words.Length > 3 || !load.TryItemTemplates(words[1], out HashSet<int> templates)
                    || (words.Length == 3 && !TryPositive(words[2], out count)))
                {
                    error = "expected 'has ITEMHASH [count]' with a known item hash: " + trimmed;
                    return false;
                }

                condition = words[0].Equals("holds", StringComparison.OrdinalIgnoreCase)
                    ? new KnubotHoldsCondition(negated, templates, count)
                    : new KnubotHasCondition(negated, templates, count);
                return true;

            case "inteam":
                if (words.Length != 1)
                {
                    error = "'InTeam' takes no arguments";
                    return false;
                }

                condition = new KnubotTeamCondition(negated);
                return true;

            case "met":
                if (words.Length != 1)
                {
                    error = "'met' takes no arguments";
                    return false;
                }

                condition = new KnubotMetCondition(negated);
                return true;

            default:
                error = "unknown condition '" + words[0] + "'";
                return false;
        }
    }

    /// <summary>
    /// <paramref name="rows"/> as one item-requirement expression, or null when there are none. Rejects operators
    /// the item evaluator would silently pass and link rows that do not form one postfix expression.
    /// </summary>
    public static KnubotRequirementCondition? TryParseRequirements(KnubotRequirementFile[]? rows, List<string> errors)
    {
        if (rows == null || rows.Length == 0)
            return null;

        var requirements = new ItemRequirement[rows.Length];
        int depth = 0;
        bool linked = false, valid = true;
        for (int i = 0; i < rows.Length; i++)
        {
            KnubotRequirementFile row = rows[i] ?? new KnubotRequirementFile();
            string where = "requirement " + (i + 1) + ": ";
            if (!TryOperator(row.Operator, out Operator op))
            {
                errors.Add(where + "unknown Operator '" + row.Operator + "' (EqualTo, Unequal, LessThan, GreaterThan, BitAnd, NotBitAnd, And, Or, Not)");
                valid = false;
                continue;
            }

            if (op is Operator.And or Operator.Or or Operator.Not)
            {
                linked = true;
                int operands = op == Operator.Not ? 1 : 2;
                if (!string.IsNullOrWhiteSpace(row.Stat) || depth < operands)
                {
                    errors.Add(where + op + " takes no Stat and needs " + operands + " rows before it");
                    valid = false;
                }

                depth -= operands - 1;
                requirements[i] = new ItemRequirement { Operator = (int)op };
                continue;
            }

            if (!TryStat(row.Stat, out CharacterStat stat))
            {
                errors.Add(where + "unknown Stat '" + row.Stat + "'");
                valid = false;
                continue;
            }

            depth++;
            requirements[i] = new ItemRequirement { StatNumber = (int)stat, Operator = (int)op, Value = row.Value };
        }

        if (valid && linked && depth != 1)
        {
            errors.Add("And/Or/Not rows must link every requirement into one expression");
            valid = false;
        }

        return valid ? new KnubotRequirementCondition(requirements) : null;
    }

    static bool TryOperator(string word, out Operator op)
    {
        op = default;
        if (string.IsNullOrWhiteSpace(word))
            return false;

        bool parsed = int.TryParse(word, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)
            ? Enum.IsDefined(typeof(Operator), op = (Operator)id)
            : Enum.TryParse(word.Trim(), ignoreCase: true, out op) && Enum.IsDefined(op);
        return parsed && op is Operator.EqualTo or Operator.Unequal or Operator.LessThan or Operator.GreaterThan
            or Operator.BitAnd or Operator.NotBitAnd or Operator.And or Operator.Or or Operator.Not;
    }

    static bool TryQuestState(string word, out QuestState? state)
    {
        state = null;
        switch (word.ToLowerInvariant())
        {
            case "none": return true;
            case "active": state = QuestState.Active; return true;
            case "done": state = QuestState.Completed; return true;
            case "failed": state = QuestState.Failed; return true;
            case "expired": state = QuestState.Expired; return true;
            case "abandoned": state = QuestState.Abandoned; return true;
            default: return false;
        }
    }

    static bool TryStat(string word, out CharacterStat stat)
    {
        stat = default;
        if (string.IsNullOrWhiteSpace(word))
            return false;

        if (int.TryParse(word, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) && Enum.IsDefined(typeof(CharacterStat), id))
        {
            stat = (CharacterStat)id;
            return true;
        }

        return Enum.TryParse(word, ignoreCase: true, out stat) && Enum.IsDefined(stat);
    }

    internal static bool TryPositive(string word, out int value)
        => int.TryParse(word, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value > 0;
}

/// <summary><see cref="State"/> null means the player never held the quest.</summary>
public sealed record KnubotQuestCondition(bool Negated, string Hash, QuestState? State, int? Progress = null) : KnubotCondition(Negated)
{
    protected override bool Test(KnubotContext context)
    {
        bool held = context.Quests.GetLog(context.Player).Quests.TryGetValue(Hash, out PlayerQuest? quest);
        return State == null ? !held : held && quest!.State == State && (Progress == null || quest.Progress == Progress);
    }
}

/// <summary>Only the already chosen room remains available on a return visit.</summary>
public sealed record KnubotActivityChoice(bool Negated, QuestTemplate Root, string Room) : KnubotCondition(Negated)
{
    protected override bool Test(KnubotContext context)
    {
        var log = context.Quests.GetLog(context.Player).Quests;
        var policy = Root.Instance!;
        if (!log.TryGetValue(Root.Hash, out var assignment))
            return false;
        if (assignment.IsActive)
            return assignment.Progress == 0 || policy.Selected(assignment.Progress)?.Key == Room;
        return log.TryGetValue(Root.NextStep!, out var child) && child.IsActive
            && child.Progress > 0 && child.Progress <= policy.Rooms.Length
            && policy.Rooms[child.Progress - 1].Key == Room;
    }
}

/// <summary>At least one of the quests is active in the player's journal.</summary>
public sealed record KnubotAnyQuestCondition(bool Negated, string[] Hashes) : KnubotCondition(Negated)
{
    protected override bool Test(KnubotContext context)
    {
        IReadOnlyDictionary<string, PlayerQuest> quests = context.Quests.GetLog(context.Player).Quests;
        foreach (string hash in Hashes)
        {
            if (quests.TryGetValue(hash, out PlayerQuest? quest) && quest.State == QuestState.Active)
                return true;
        }

        return false;
    }
}

/// <summary>The quest's mission bit is set: it was completed at some point, even if held again since.</summary>
public sealed record KnubotTeamCondition(bool Negated) : KnubotCondition(Negated)
{
    protected override bool Test(KnubotContext context)
        => context.Player.Playfield?.GetService<ZoneEngine_New.Core.Teams.TeamService>()
            ?.GetMissionTeam(context.Player) != null;
}

public sealed record KnubotMissionBitCondition(bool Negated, int Bit) : KnubotCondition(Negated)
{
    protected override bool Test(KnubotContext context) => MissionBits.Has(context.Player.Stats, Bit);
}

/// <summary>Reads an owner-scoped authored mission when evaluating an opener, reply or trade.</summary>
public sealed record KnubotAuthoredCondition(bool Negated, string Quest, string State) : KnubotCondition(Negated)
{
    protected override bool Test(KnubotContext context)
    {
        if (context.AuthoredQuests is not { } service || !service.TryReadState(context.Player, Quest, out var actual))
            return Negated;
        return State switch
        {
            "active" => actual == MissionState.Active,
            "done" => actual == MissionState.Completed,
            "started" => actual is MissionState.Offered or MissionState.Active or MissionState.Completed,
            _ => false
        };
    }
}

/// <summary>Replacement offers also check overflow, bags and items parked in an open trade.</summary>
public sealed record KnubotHoldsCondition(bool Negated, HashSet<int> TemplateIds, int Count) : KnubotCondition(Negated)
{
    protected override bool Test(KnubotContext context)
    {
        var player = context.Player;
        if (!player.Inventory.IsHydrated || player.Playfield?.GetService<Trade.TradeService>() is not { } trades
            || trades.TryGetSession(player, out _))
            return Negated; // Neither positive nor negated predicates may pass without a stable view.
        return player.Inventory.EnumerateHeldItems().Concat(player.Inventory.Bank.Content.Values)
            .Where(item => TemplateIds.Contains(item.LowId) || TemplateIds.Contains(item.HighId))
            .Sum(item => (long)Math.Max(1, item.StackCount)) >= Count;
    }
}

public sealed record KnubotHasCondition(bool Negated, HashSet<int> TemplateIds, int Count) : KnubotCondition(Negated)
{
    protected override bool Test(KnubotContext context) => KnubotItems.CountCarried(context.Player, TemplateIds) >= Count;
}

/// <summary>Item-requirement rows, checked against the player's stats exactly as an item's requirements are.</summary>
public sealed record KnubotRequirementCondition(ItemRequirement[] Requirements) : KnubotCondition(Negated: false)
{
    protected override bool Test(KnubotContext context)
        => ItemTemplate.MeetsRequirements(Requirements, stat => context.Player.Stats.Get(stat));
}

public sealed record KnubotMetCondition(bool Negated) : KnubotCondition(Negated)
{
    protected override bool Test(KnubotContext context) => context.Met;
}
