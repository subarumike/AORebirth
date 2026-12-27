namespace ZoneEngine_New.Core.Knubot;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

using ZoneEngine_New.Core.Inventory;
using Quaternion = AORebirth.Core.Vector.Quaternion;

/// <summary>
/// Turns line text into ordered pieces and effects. Tags:
/// text <c>{name}</c> <c>{npc}</c> <c>{itemref LOW HIGH QL}</c> <c>{emote}…{/emote}</c> <c>{delay SECONDS}</c>;
/// effects (applied when the text reaches them) <c>{givequest HASH}</c> <c>{completequest HASH}</c> <c>{spawn ITEMHASH QL|level [count]}</c> <c>{take ITEMHASH [count]}</c> <c>{shop}</c> <c>{opentrade}</c> <c>{givebuff NANOID}</c> <c>{useitem ITEMID}</c> <c>{teleport PLAYFIELD X Y Z}</c> or <c>{teleport FROM TO X Y Z QX QY QZ QW}</c>; flow <c>{goto LINE}</c> <c>{close [SECONDS]}</c>.
/// <c>{{</c> and <c>}}</c> write literal braces. Reply text allows only the text tags without delay.
/// </summary>
public static class KnubotParser
{
    static bool Finite(string value, out float result)
        => float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result) && float.IsFinite(result);

    public const double MaxDelaySeconds = 10;
    public const int MaxItemCount = 10;
    public const int MaxCloseSeconds = 60;

    public sealed class Parsed
    {
        public List<KnubotPiece> Pieces { get; } = new();
        public List<KnubotEffect> Effects { get; } = new();
        public string? Goto { get; set; }
        public int? CloseSeconds { get; set; }
    }

    public static Parsed Parse(string text, bool reply, KnubotLoadContext load, List<string> errors)
    {
        var parsed = new Parsed();
        var literal = new StringBuilder();
        bool emote = false;
        string source = text ?? string.Empty;

        void Flush()
        {
            if (literal.Length == 0)
                return;

            parsed.Pieces.Add(new KnubotTextPiece(KnubotTextKind.Literal, literal.ToString(), emote));
            literal.Clear();
        }

        void Effect(KnubotEffect effect)
        {
            Flush();
            parsed.Pieces.Add(new KnubotEffectPiece(effect));
            parsed.Effects.Add(effect);
        }

        for (int i = 0; i < source.Length; i++)
        {
            char c = source[i];
            if (c == '}' && i + 1 < source.Length && source[i + 1] == '}')
            {
                literal.Append('}');
                i++;
                continue;
            }

            if (c != '{')
            {
                literal.Append(c);
                continue;
            }

            if (i + 1 < source.Length && source[i + 1] == '{')
            {
                literal.Append('{');
                i++;
                continue;
            }

            int end = source.IndexOf('}', i + 1);
            if (end < 0)
            {
                errors.Add("unclosed '{' at character " + i);
                break;
            }

            string body = source.Substring(i + 1, end - i - 1).Trim();
            i = end;
            string[] words = body.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string tag = words.Length == 0 ? string.Empty : words[0].ToLowerInvariant();
            if (reply && tag is not ("name" or "player" or "npc" or "itemref"))
            {
                errors.Add("replies only allow {name}, {npc} and {itemref}: {" + body + "}");
                continue;
            }

            switch (tag)
            {
                case "name":
                case "player":
                    Flush();
                    parsed.Pieces.Add(new KnubotTextPiece(KnubotTextKind.PlayerName, string.Empty, emote));
                    Expect(words, 1, 1, body, errors);
                    break;

                case "npc":
                    Flush();
                    parsed.Pieces.Add(new KnubotTextPiece(KnubotTextKind.NpcName, string.Empty, emote));
                    Expect(words, 1, 1, body, errors);
                    break;

                case "itemref":
                    if (words.Length != 4 || !KnubotCondition.TryPositive(words[1], out int low)
                        || !KnubotCondition.TryPositive(words[2], out int high) || !KnubotCondition.TryPositive(words[3], out int ql))
                    {
                        errors.Add("expected {itemref LOW HIGH QL}: {" + body + "}");
                        break;
                    }

                    if (!load.Items.TryGet(low, out ItemTemplate template))
                    {
                        errors.Add("unknown item " + low + " in {" + body + "}");
                        break;
                    }

                    // The client renders itemref:// anchors as clickable item links.
                    literal.Append(string.Format(CultureInfo.InvariantCulture,
                        "<a href=\"itemref://{0}/{1}/{2}\">{3}</a>", low, high, ql, template.Name));
                    break;

                case "emote":
                    Expect(words, 1, 1, body, errors);
                    if (emote)
                        errors.Add("{emote} inside {emote}");
                    Flush();
                    emote = true;
                    break;

                case "/emote":
                    Expect(words, 1, 1, body, errors);
                    if (!emote)
                        errors.Add("{/emote} without {emote}");
                    Flush();
                    emote = false;
                    break;

                case "delay":
                    if (words.Length != 2 || !double.TryParse(words[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
                        || seconds <= 0 || seconds > MaxDelaySeconds)
                    {
                        errors.Add("expected {delay SECONDS} with 0 < SECONDS <= " + MaxDelaySeconds + ": {" + body + "}");
                        break;
                    }

                    Flush();
                    parsed.Pieces.Add(new KnubotDelayPiece((int)Math.Round(seconds * 1000)));
                    break;

                case "interaction":
                    if (words.Length != 2 || load.AuthoredQuests?.Content.Actions.TryGetValue(words[1], out var action) != true
                        || action.DirectItemUse || action.Consume || action.ItemIds.Length != 0)
                    {
                        errors.Add("{interaction ACTION} needs a known action without a source item");
                        break;
                    }
                    Effect(new KnubotInteraction(words[1]));
                    break;

                case "conversationobjective":
                    if (words.Length != 2 || !load.Quests.TryGet(words[1], out var conversationQuest)
                        || conversationQuest.Objective.Interaction is not ("DefeatedByNpc" or "ConversationEncounter"))
                    {
                        errors.Add("{conversationobjective QUEST} needs a bound NPC encounter.");
                        break;
                    }

                    Effect(new KnubotConversationObjective(words[1]));
                    break;

                case "givequest":
                case "givequestonce":
                case "completequest":
                    if (words.Length != 2 || !load.Quests.TryGet(words[1], out _))
                    {
                        errors.Add("expected {" + tag + " HASH} with a Quests.json hash: {" + body + "}");
                        break;
                    }

                    Effect(tag == "completequest" ? new KnubotCompleteQuest(words[1])
                        : new KnubotAcceptQuest(words[1], SkipCompleted: tag == "givequestonce"));
                    break;

                case "activity":
                    if (words.Length != 4 || !load.Quests.TryGet(words[1], out var root)
                        || root.Instance is not { Sequence: null } instance)
                    {
                        errors.Add("expected {activity QUEST OPERATION KEY}");
                        break;
                    }
                    var room = instance.Rooms.SingleOrDefault(r => r.Key == words[3]);
                    var finale = instance.Final;
                    var owner = words[2] switch
                    {
                        "select" when room != null || words[3] == finale.Key => instance.Master,
                        "return" when words[3] == instance.Return => instance.Return,
                        "return" when words[3] == instance.Exit => instance.Exit,
                        "start" or "finish" when room != null => room.Contact,
                        "submit" when room?.Kind == "Deliver" => room.Contact,
                        "leave" when words[3] == finale.Key => finale.Contact,
                        _ => null
                    };
                    if (owner == null || !load.GameData.TryResolveMobTemplate(owner, 1, out _)
                        || instance.Rooms.SelectMany(r => new[] { r.Target, r.Decoy, r.Enemy, r.Captive })
                            .Append(finale.Enemy).Append(finale.Boss)
                            .Any(hash => hash.Length > 0 && !load.GameData.TryResolveMobTemplate(hash, 1, out _))
                        || instance.Rooms.SelectMany(r => new[] { r.Item, r.Trap, r.Nano })
                            .Concat(finale.Presents.Select(p => p.Id)).Append(finale.Device).Append(finale.Reaction)
                            .Any(id => id > 0 && !load.Items.TryGet(id, out _)))
                    {
                        errors.Add("unresolved activity command or content: " + body);
                        break;
                    }
                    Effect(new KnubotActivity(root, words[2], words[3], owner));
                    break;

                case "startencounter":
                    if (words.Length != 3 || !KnubotCondition.TryPositive(words[1], out int encounterPlayfield)
                        || load.GameData.GetPlayfieldNpcs(encounterPlayfield).QuestEncounters
                            .FirstOrDefault(row => row.Key == words[2]) is not { } encounter
                        || encounter.ActiveQuests.Any(hash => !load.Quests.TryGet(hash, out _))
                        || !encounter.HasValidRetirementReferences(load.GameData, encounterPlayfield)
                        || encounter.Actors.Any(actor => !load.GameData.TryResolveMobTemplate(actor.Hash, actor.Level, out _)
                            || actor.CombatNanos.Any(id => !load.Items.TryGet(id, out var nano) || !nano.IsNanoProgram)
                            || actor.Reinforcements is { } adds && !load.GameData.TryResolveMobTemplate(adds.Hash, adds.Level, out _)))
                    {
                        errors.Add("expected {startencounter PLAYFIELD KEY} with a resolved quest encounter: {" + body + "}");
                        break;
                    }

                    Effect(new KnubotStartEncounter(encounterPlayfield, encounter));
                    break;

                case "claimitem":
                    if (words.Length != 3 || !KnubotCondition.TryPositive(words[2], out int claimQuality)
                        || !load.TryItemTemplates(words[1], out var claimIds) || claimIds.Count != 1
                        || !load.Items.TryGet(claimIds.Single(), out _))
                    {
                        errors.Add("expected {claimitem ITEMHASH QL} with a single fixed item template: {" + body + "}");
                        break;
                    }
                    Effect(new KnubotClaimItem(words[1], claimIds.Single(), claimQuality));
                    break;

                case "spawn":
                    int spawnCount = 1, quality = 0;
                    bool atLevel = words.Length >= 3 && words[2].Equals("level", StringComparison.OrdinalIgnoreCase);
                    if (words.Length < 3 || words.Length > 4 || !load.CanResolveItemHash(words[1])
                        || (!atLevel && !KnubotCondition.TryPositive(words[2], out quality))
                        || (words.Length == 4 && (!KnubotCondition.TryPositive(words[3], out spawnCount) || spawnCount > MaxItemCount)))
                    {
                        errors.Add("expected {spawn ITEMHASH QL|level [count<=" + MaxItemCount + "]} with a known item hash: {" + body + "}");
                        break;
                    }

                    // "level": the player's level when the line reaches the tag.
                    Effect(new KnubotSpawnItem(words[1], atLevel ? null : quality, spawnCount));
                    break;

                case "take":
                    int takeCount = 1;
                    if (words.Length < 2 || words.Length > 3 || !load.TryItemTemplates(words[1], out HashSet<int> takeTemplates)
                        || (words.Length == 3 && (!KnubotCondition.TryPositive(words[2], out takeCount) || takeCount > MaxItemCount)))
                    {
                        errors.Add("expected {take ITEMHASH [count<=" + MaxItemCount + "]} with a known item hash: {" + body + "}");
                        break;
                    }

                    Effect(new KnubotTakeItem(takeTemplates, takeCount));
                    break;

                case "shop":
                    Expect(words, 1, 2, body, errors);
                    Effect(new KnubotOpenShop(words.Length == 2 ? words[1] : null));
                    break;

                case "opentrade":
                    Expect(words, 1, 1, body, errors);
                    Effect(new KnubotOpenTrade());
                    break;

                case "givebuff":
                    if (words.Length != 2 || !KnubotCondition.TryPositive(words[1], out int nanoId) || !load.Items.TryGet(nanoId, out _))
                    {
                        errors.Add("expected {givebuff NANOID} with a known nano id: {" + body + "}");
                        break;
                    }

                    Effect(new KnubotGiveBuff(nanoId));
                    break;

                case "useitem":
                    // An item hash (PRRS, the Perk Reset Item) or an item id; a hash must name exactly one template.
                    int useItemId = 0;
                    bool useItemResolved = words.Length == 2
                        && (KnubotCondition.TryPositive(words[1], out useItemId)
                            || (load.TryItemTemplates(words[1], out HashSet<int> useItemTemplates)
                                && useItemTemplates.Count == 1 && (useItemId = useItemTemplates.First()) > 0));
                    if (!useItemResolved || !load.Items.TryGet(useItemId, out _))
                    {
                        errors.Add("expected {useitem ITEMHASH} (one template) or {useitem ITEMID} with a known item: {" + body + "}");
                        break;
                    }

                    Effect(new KnubotUseItem(useItemId));
                    break;

                case "teleport":
                    if (words.Length == 10)
                    {
                        if (!KnubotCondition.TryPositive(words[1], out int from)
                            || !KnubotCondition.TryPositive(words[2], out int to) || from == to
                            || !Finite(words[3], out float tx) || !Finite(words[4], out float ty) || !Finite(words[5], out float tz)
                            || !Finite(words[6], out float qx) || !Finite(words[7], out float qy)
                            || !Finite(words[8], out float qz) || !Finite(words[9], out float qw)
                            || Math.Abs(qx * qx + qy * qy + qz * qz + qw * qw - 1) > 0.002f
                            || !KnubotTeleport.AuthoredPlayfieldExists(load.GameData, from)
                            || !KnubotTeleport.AuthoredPlayfieldExists(load.GameData, to))
                        {
                            errors.Add("expected {teleport FROM TO X Y Z QX QY QZ QW} with distinct playfields and a unit heading: {" + body + "}");
                            break;
                        }

                        Effect(new KnubotTeleport(to, tx, ty, tz, from, new Quaternion(qx, qy, qz, qw)));
                        break;
                    }
                    if (words.Length != 5 || !KnubotCondition.TryPositive(words[1], out int playfieldId)
                        || !float.TryParse(words[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) || !float.IsFinite(x)
                        || !float.TryParse(words[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) || !float.IsFinite(y)
                        || !float.TryParse(words[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float z) || !float.IsFinite(z)
                        || !KnubotTeleport.AuthoredPlayfieldExists(load.GameData, playfieldId))
                    {
                        errors.Add("expected {teleport PLAYFIELD X Y Z} with an authored playfield and finite coordinates: {" + body + "}");
                        break;
                    }

                    Effect(new KnubotTeleport(playfieldId, x, y, z));
                    break;

                case "goto":
                    if (words.Length != 2 || parsed.Goto != null)
                    {
                        errors.Add("expected one {goto LINE} per line: {" + body + "}");
                        break;
                    }

                    parsed.Goto = words[1];
                    break;

                case "close":
                    int closeSeconds = 3;
                    if (words.Length > 2 || parsed.CloseSeconds != null
                        || (words.Length == 2 && (!int.TryParse(words[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out closeSeconds)
                            || closeSeconds < 0 || closeSeconds > MaxCloseSeconds)))
                    {
                        errors.Add("expected one {close [SECONDS<=" + MaxCloseSeconds + "]} per line: {" + body + "}");
                        break;
                    }

                    parsed.CloseSeconds = closeSeconds;
                    break;

                default:
                    errors.Add("unknown tag {" + body + "}");
                    break;
            }
        }

        if (emote)
            errors.Add("{emote} without {/emote}");

        // A move can be refused after its destination loads. No other effect on the line may commit first.
        if (parsed.Effects.Count > 1 && parsed.Effects.Any(effect => effect is KnubotTeleport))
            errors.Add("{teleport} must be the sole effect on its line.");

        Flush();
        return parsed;
    }

    static void Expect(string[] words, int min, int max, string body, List<string> errors)
    {
        if (words.Length < min || words.Length > max)
            errors.Add("wrong argument count in {" + body + "}");
    }
}
