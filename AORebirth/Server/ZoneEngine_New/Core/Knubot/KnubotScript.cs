namespace ZoneEngine_New.Core.Knubot;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Missions;

/// <summary>One GameData/Knubot/*.json script as authored.</summary>
public sealed class KnubotScriptFile
{
    public bool Enabled { get; set; } = true;

    /// <summary>Turn toward the first player to open a conversation.</summary>
    public bool FacePlayerOnOpen { get; set; }

    /// <summary>Optional fixed list of native crystals that the NPC applies as paid nano services.</summary>
    public WorldVendorDefinition? NanoServiceShop { get; set; }

    /// <summary>Named native shop inventories selected by this script's shop tags.</summary>
    public Dictionary<string, WorldVendorDefinition> NanoServiceShops { get; set; } = new(StringComparer.Ordinal);

    /// <summary>NPCs this script talks for: content NPC identities, placement keys, spawn hashes or template hashes.</summary>
    public string[] Npcs { get; set; } = [];

    /// <summary>Tried in order when the chat opens; the first whose conditions all pass is said.</summary>
    public KnubotOpenerFile[] Openers { get; set; } = [];

    /// <summary>Every reply the player can pick, by id; lines offer them by id so one reply is written once.</summary>
    public Dictionary<string, KnubotReplyFile> Replies { get; set; } = new(StringComparer.Ordinal);

    public Dictionary<string, KnubotLineFile> Lines { get; set; } = new(StringComparer.Ordinal);

    /// <summary>
    /// What the NPC takes in its Give Item window, tried in file order when the player accepts. Opened by a line's
    /// <c>{opentrade}</c> or by the player directly.
    /// </summary>
    public Dictionary<string, KnubotTradeFile> Trades { get; set; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Line said when no trade takes the accepted Give Item window or a timed hand-in is known to be rejected.
    /// The items go back and the NPC says this
    /// (Brandon Thorn: "Hm? No, I need three of those."). Empty: the window just closes. A script with no Trades and
    /// a TradeRefused still opens the window, so the NPC can turn down whatever is offered (Travis Molen).
    /// </summary>
    public string? TradeRefused { get; set; }

    /// <summary>Line said after the player declines the trade and the offer has been returned.</summary>
    public string? TradeDeclined { get; set; }

    /// <summary>Open the Give Item window through a dialogue effect only.</summary>
    public bool? DialogueTradeOnly { get; set; }

    public bool? TradeButtonEnabled { get; set; }
    public int? TradeSlots { get; set; }

    /// <summary>Optional close-only line when the player leaves the NPC's conversation range.</summary>
    public string? OutOfRange { get; set; }
}

/// <summary>
/// One trade: the window must hold exactly <see cref="Items"/> (by stack count) and the player must offer exactly
/// <see cref="Credits"/>. Conditions work as on replies.
/// </summary>
public sealed class KnubotTradeFile
{
    public string? InteractionAction { get; set; }
    public string[] If { get; set; } = [];
    public KnubotRequirementFile[] Requirements { get; set; } = [];
    public KnubotTradeItemFile[] Items { get; set; } = [];
    public int Credits { get; set; }

    /// <summary>
    /// The NPC only looks: the trade matches as usual, nothing is taken, everything offered goes back as on a refusal,
    /// and the trade's line runs (Alex Gibbs' FOUD, "You should hold onto that trinket"). Needs Items and no Credits.
    /// </summary>
    public bool InspectItems { get; set; }

    /// <summary>Inspect the exact set defined by this return mission and advance the matching contact.</summary>
    public string? InspectQuest { get; set; }

    public string? TimedTurnIn { get; set; }
    public string? CompletesQuest { get; set; }

    /// <summary>Fixed item exchanged for this exact offer when the quest is earned, before ordinary reward delivery.</summary>
    public int? ExchangeItemId { get; set; }
    public string? Prompt { get; set; }

    /// <summary>A line id, <c>close</c>, or <c>opener</c>, as on a reply.</summary>
    public string Goto { get; set; } = string.Empty;
}

public sealed class KnubotTradeItemFile
{
    /// <summary>Item hash; any QL minted from it matches.</summary>
    public string Hash { get; set; } = string.Empty;
    public int Count { get; set; } = 1;
}

public sealed class KnubotOpenerFile
{
    public string[] If { get; set; } = [];

    /// <summary>At least one must pass (as well as every <see cref="If"/>). Empty: no extra check.</summary>
    public string[] Any { get; set; } = [];

    public KnubotRequirementFile[] Requirements { get; set; } = [];

    /// <summary>Line to open the chat with. Set this or <see cref="Vicinity"/>.</summary>
    public string? Say { get; set; }

    /// <summary>Said aloud by the NPC to players nearby instead of opening a chat.</summary>
    public string? Vicinity { get; set; }
}

public sealed class KnubotLineFile
{
    /// <summary>What the NPC says, with inline tags: one string, or an array of lines joined with line breaks.</summary>
    [JsonConverter(typeof(KnubotLinesConverter))]
    public string Text { get; set; } = string.Empty;

    /// <summary>Line said instead when this line's effects cannot be applied.</summary>
    public string? Fail { get; set; }

    /// <summary>Ids from the script's <see cref="KnubotScriptFile.Replies"/>, offered in this order.</summary>
    public string[] Replies { get; set; } = [];
    public bool? ShowGoodbye { get; set; }

    /// <summary>Optional literal message carried by this line's {close} packet.</summary>
    public string? CloseText { get; set; }
}

/// <summary>Reads a string, or an array of strings joined with \n.</summary>
public sealed class KnubotLinesConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
            return reader.GetString() ?? string.Empty;

        if (reader.TokenType != JsonTokenType.StartArray)
            throw new JsonException("Text must be a string or an array of strings.");

        var lines = new List<string>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.String)
                throw new JsonException("Text array entries must be strings.");
            lines.Add(reader.GetString() ?? string.Empty);
        }

        return string.Join("\n", lines);
    }

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
}

public sealed class KnubotReplyFile
{
    public Quests.TeamMissionOffer? TeamMission { get; set; }
    public string Text { get; set; } = string.Empty;
    public string[] If { get; set; } = [];
    public KnubotRequirementFile[] Requirements { get; set; } = [];

    /// <summary>A line id, <c>close</c>, or <c>opener</c> (pick the opener again). Empty or unknown: a dead end.</summary>
    public string Goto { get; set; } = string.Empty;
}

/// <summary>
/// One criteria row, in the same form and evaluated the same way as item requirements: a leaf compares
/// <see cref="Stat"/> to <see cref="Value"/> with <see cref="Operator"/> (EqualTo, Unequal, LessThan, GreaterThan,
/// BitAnd, NotBitAnd); an And, Or or Not row (no Stat) links the rows before it in postfix order. Rows without
/// links must all pass. Stat and Operator are names or numbers.
/// </summary>
public sealed class KnubotRequirementFile
{
    public string Stat { get; set; } = string.Empty;
    public string Operator { get; set; } = string.Empty;
    public int Value { get; set; }
}

/// <summary>A validated, read-only script.</summary>
public sealed class KnubotScript(string id, string[] npcs, KnubotOpener[] openers, IReadOnlyDictionary<string, KnubotLine> lines,
    KnubotTrade[] trades, string? tradeRefused = null, bool enabled = true, bool facePlayerOnOpen = false,
    WorldVendorDefinition? nanoServiceShop = null,
    IReadOnlyDictionary<string, WorldVendorDefinition>? nanoServiceShops = null,
    string? tradeDeclined = null, bool dialogueTradeOnly = false, bool? tradeButtonEnabled = null, int? tradeSlots = null,
    KnubotLine? outOfRange = null)
{
    public const string CloseTarget = "close";
    public const string OpenerTarget = "opener";

    /// <summary>Added by the engine after every reply list, so scripts never write their own.</summary>
    public static readonly KnubotReply Goodbye = new("goodbye", [new KnubotTextPiece(KnubotTextKind.Literal, "Goodbye", Emote: false)], [], CloseTarget);

    public string Id { get; } = id;
    public bool Enabled { get; } = enabled;
    public bool FacePlayerOnOpen { get; } = facePlayerOnOpen;
    public WorldVendorDefinition? NanoServiceShop { get; } = nanoServiceShop;
    public IReadOnlyDictionary<string, WorldVendorDefinition> NanoServiceShops { get; } =
        nanoServiceShops ?? new Dictionary<string, WorldVendorDefinition>(StringComparer.Ordinal);
    public string[] Npcs { get; } = npcs;
    public KnubotOpener[] Openers { get; } = openers;
    public IReadOnlyDictionary<string, KnubotLine> Lines { get; } = lines;
    internal bool HasTeamMissions { get; } = lines.Values.Any(line => line.Replies.Any(reply => reply.TeamMission != null));
    public KnubotTrade[] Trades { get; } = trades;
    public KnubotTrade? TimedTrade => Trades.Length == 1 && Trades[0].TimedTurnIn != null ? Trades[0] : null;

    /// <summary>Line after an unmatched trade or known timed-hand-in rejection; null when the script has none.</summary>
    public string? TradeRefused { get; } = tradeRefused;
    public string? TradeDeclined { get; } = tradeDeclined;
    public bool DialogueTradeOnly { get; } = dialogueTradeOnly;
    public bool? TradeButtonEnabled { get; } = tradeButtonEnabled;
    public KnubotLine? OutOfRange { get; } = outOfRange;
    public bool HasQuestTurnIn { get; } = Array.Exists(trades, trade => trade.HasTransactionalTurnIn);
    public bool UsesAuthoredTurnIn => TimedTrade != null || HasQuestTurnIn;

    /// <summary>
    /// The Give Item window's slots: enough for the largest trade, counting every wanted item as its own slot (an
    /// unstacked offer), at most the window's <see cref="Trade.TradeOffer.Capacity"/>. 0 when every trade takes only
    /// credits (live Perk-Reset Service Provider KnubotStartTrade slots=0); 1 for a script with no trades.
    /// </summary>
    public int TradeSlots { get; } = tradeSlots ?? Math.Clamp(
        trades.Length == 0 ? 1 : trades.Max(trade => trade.TimedTurnIn == null
            ? trade.Items.Sum(item => Math.Max(1, item.Count)) : 1),
        0, Trade.TradeOffer.Capacity);

    /// <summary>A reply with no content behind it yet: the engine says a debug line and offers the same replies again.</summary>
    public bool IsDeadEnd(KnubotReply reply)
        => reply.Goto is not (CloseTarget or OpenerTarget) && !Lines.ContainsKey(reply.Goto);
}

/// <summary>Exactly one of <see cref="Say"/> (a line id) and <see cref="Vicinity"/> (spoken text) is set.</summary>
public sealed record KnubotOpener(KnubotCondition[] If, KnubotCondition[] Any, string? Say, string? Vicinity)
{
    public bool Passes(KnubotContext context)
        => KnubotCondition.All(If, context) && (Any.Length == 0 || Array.Exists(Any, x => x.Passes(context)));
}

/// <summary><see cref="Id"/> is the reply's key in the script's Replies, for logs.</summary>
public sealed record KnubotReply(string Id, KnubotTextPiece[] Text, KnubotCondition[] If, string Goto,
    Quests.TeamMissionOffer? TeamMission = null);

/// <summary>
/// <see cref="Id"/> is the trade's key in the script's Trades, for logs. <see cref="InspectItems"/>: a match takes
/// nothing and hands everything back (<see cref="KnubotTradeFile.InspectItems"/>).
/// </summary>
public sealed record KnubotTrade(string Id, KnubotCondition[] If, KnubotTradeItem[] Items, int Credits, string Goto,
    bool InspectItems, TimedTurnInDefinition? TimedTurnIn = null, string? Prompt = null, string? CompletesQuest = null,
    string? InteractionAction = null, string? InspectQuest = null, int? ExchangeItemId = null)
{
    public bool HasTransactionalTurnIn => CompletesQuest != null || InteractionAction != null || InspectQuest != null;
    /// <summary>
    /// True when <paramref name="offered"/> is exactly this trade: every item counts toward one wanted hash, every
    /// count is met, nothing is left over, and the credits are exact.
    /// </summary>
    public bool Matches(IEnumerable<ZoneEngine_New.Core.Inventory.Item> offered, int credits)
    {
        if (credits != Credits)
            return false;
        if (TimedTurnIn != null)
            return offered.Count() == 1;

        int[] missing = new int[Items.Length];
        for (int i = 0; i < Items.Length; i++)
            missing[i] = Items[i].Count;

        foreach (ZoneEngine_New.Core.Inventory.Item item in offered)
        {
            int count = Math.Max(1, item.StackCount);
            int wanted = Array.FindIndex(Items, x => x.Matches(item.LowId, item.HighId));
            while (wanted >= 0 && missing[wanted] < count)
                wanted = Array.FindIndex(Items, wanted + 1, x => x.Matches(item.LowId, item.HighId));

            if (wanted < 0)
                return false;

            missing[wanted] -= count;
        }

        return Array.TrueForAll(missing, x => x == 0);
    }
}

/// <summary><see cref="TemplateIds"/> is every AOID <see cref="Hash"/> can mint.</summary>
public sealed record KnubotTradeItem(string Hash, HashSet<int> TemplateIds, int Count)
{
    public bool Matches(int lowId, int highId) => TemplateIds.Contains(lowId) || TemplateIds.Contains(highId);
}

/// <summary><see cref="Effects"/> is every effect in <see cref="Pieces"/>, checked together before the line starts.</summary>
public sealed record KnubotLine(
    string Id,
    KnubotPiece[] Pieces,
    KnubotEffect[] Effects,
    string? Fail,
    KnubotReply[] Replies,
    string? Goto,
    int? CloseSeconds,
    bool? ShowGoodbye = null,
    string? CloseText = null);

/// <summary>Text or pacing inside a line, in the order written.</summary>
public abstract record KnubotPiece;

public enum KnubotTextKind { Literal, PlayerName, NpcName }

/// <summary>Spoken text, or narration when <see cref="Emote"/> (AppendText kind 1).</summary>
public sealed record KnubotTextPiece(KnubotTextKind Kind, string Text, bool Emote) : KnubotPiece;

public sealed record KnubotDelayPiece(int Milliseconds) : KnubotPiece;

/// <summary>An effect applied when the text reaches it.</summary>
public sealed record KnubotEffectPiece(KnubotEffect Effect) : KnubotPiece;
