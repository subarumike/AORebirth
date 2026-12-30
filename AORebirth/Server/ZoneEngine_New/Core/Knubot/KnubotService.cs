namespace ZoneEngine_New.Core.Knubot;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using Utility.GameData.Missions;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.Teams;

using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Logging;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Trade;

using Quaternion = AORebirth.Core.Vector.Quaternion;

/// <summary>
/// Knubot conversations: open picks the first opener whose conditions pass, each line applies its effects
/// (all or none) and then sends its text, and each reply points at the next line. Inbound messages and
/// <see cref="Tick"/> run on the playfield owner; delays are owner-tick deadlines, never sleeps.
/// One conversation per player. Every step revalidates the session, playfield, NPC and range.
/// </summary>
public sealed class KnubotService(KnubotCatalog catalog, KnubotEffectServices effects, IZoneLogger logger, Func<long>? milliseconds = null,
    IMissionTeamAcceptanceModule? teamAcceptance = null, MissionDestinationCatalog? destinations = null)
{
    /// <summary>Gap between two KnuBot packets, as in the retail captures.</summary>
    const int PacketPacingMilliseconds = 20;

    /// <summary>A conversation with no answer for this long is closed.</summary>
    const long IdleMilliseconds = 10 * 60 * 1000;

    const int DefaultCloseSeconds = 3;

    readonly Func<long> _milliseconds = milliseconds ?? (() => Environment.TickCount64);
    readonly ConcurrentDictionary<int, Conversation> _sessions = new();
    readonly ConditionalWeakTable<Player, HashSet<string>> _met = new();

    public KnubotCatalog Catalog => catalog;

    /// <summary>
    /// One queued step, in the order written: a packet, an effect the text has reached, or the end of a line
    /// (its replies, goto or close). Each waits <see cref="DelayMilliseconds"/> after the previous one.
    /// </summary>
    sealed class Outgoing
    {
        public MessageBody? Body;
        public KnubotEffect? Effect;
        public KnubotLine? Line;
        public int Chain;
        public int DelayMilliseconds;

        public static Outgoing Packet(MessageBody body, int delay) => new() { Body = body, DelayMilliseconds = delay };

        public static Outgoing Apply(KnubotEffect effect, KnubotLine line, int chain, int delay)
            => new() { Effect = effect, Line = line, Chain = chain, DelayMilliseconds = delay };

        public static Outgoing Finish(KnubotLine line, int chain, int delay)
            => new() { Line = line, Chain = chain, DelayMilliseconds = delay };
    }

    sealed class Conversation(Player player, IZoneSession transport, NpcCharacter npc, Playfield playfield, KnubotScript script, bool met, long now)
    {
        public readonly Player Player = player;
        public readonly IZoneSession Transport = transport;
        public readonly NpcCharacter Npc = npc;
        public readonly Playfield Playfield = playfield;
        public readonly KnubotScript Script = script;
        public readonly bool Met = met;
        public readonly Queue<Outgoing> Packets = new();
        public KnubotReply[] Replies = [];
        public TeamSnapshot? OfferedTeam;
        public long LastSentAt;
        public long LastActivityAt = now;
        public bool Closing;
    }

    /// <summary>
    /// True when the NPC has a script or the player is already in a Knubot chat (refused); false when the
    /// NPC has nothing to say.
    /// </summary>
    public bool TryOpen(IZoneSession transport, Identity target)
    {
        if (!Current(transport, out Player player, out Playfield playfield))
            return false;

        Conversation? opened = null;
        lock (player.PersistenceGate)
        {
            if (_sessions.TryGetValue(player.Identity.Instance, out Conversation? previous))
            {
                if (Valid(previous))
                {
                    logger.Info(string.Format(CultureInfo.InvariantCulture,
                        "Knubot: char={0} clicked an NPC while a chat with {1} ({2}) is still open; ignored",
                        player.Identity.Instance, previous.Npc.Name, previous.Script.Id));
                    return true;
                }

                CloseStale(previous);
            }

            if (!playfield.GetRequiredService<DynelRegistry>().TryGet(target, out var dynel) || dynel is not NpcCharacter npc
                || !catalog.TryResolve(npc, out KnubotScript script))
                return false;

            if (!InReach(player, npc))
            {
                logger.Info(string.Format(CultureInfo.InvariantCulture, "Knubot {0}: char={1} is out of reach of {2}",
                    script.Id, player.Identity.Instance, npc.Name));
                return true;
            }

            HashSet<string> met = _met.GetValue(player, _ => new HashSet<string>(StringComparer.Ordinal));
            var conversation = new Conversation(player, transport, npc, playfield, script, met.Contains(script.Id), _milliseconds());
            KnubotContext context = Context(conversation);
            KnubotOpener? opener = script.Openers.FirstOrDefault(x => x.Passes(context));
            if (opener == null)
            {
                logger.Info(string.Format(CultureInfo.InvariantCulture, "Knubot {0}: no opener applies for char={1}",
                    script.Id, player.Identity.Instance));
                return true;
            }

            if (opener.Vicinity != null)
            {
                met.Add(script.Id);
                playfield.GetService<ZoneEngine_New.Core.Chat.VicinityChatRelay>()?.Speak(npc, opener.Vicinity);
                return true;
            }

            if (script.Lines.TryGetValue(opener.Say!, out var line)
                && line.Replies.SelectMany(reply => script.Lines.TryGetValue(reply.Goto, out var next)
                    ? next.Replies.Append(reply) : new[] { reply }).Where(r => r.TeamMission != null).ToArray()
                    is { Length: > 0 } offers)
            {
                if (teamAcceptance == null || destinations == null
                    || offers.Any(r => r.TeamMission is { } offer && (offer.Playfield != playfield.ResourceId
                        || !destinations.TryGetByIdentity((uint)IdentityType.MissionEntrance, offer.EntranceInstance, out var placement)
                        || placement.PlayfieldId != offer.Playfield)))
                    return true;
                if (teamAcceptance.Accept(player, selection =>
                    {
                        conversation.OfferedTeam = selection.Team;
                        return null;
                    }) != null)
                    return true;
            }

            if (!_sessions.TryAdd(player.Identity.Instance, conversation))
                return true;

            met.Add(script.Id);
            npc.Brain?.BeginConversation(player);
            conversation.Packets.Enqueue(Outgoing.Packet(new KnuBotOpenChatWindowMessage
            {
                Identity = player.Identity, Target = npc.Identity, Unknown1 = 2, Unknown2 = script.TradeButtonEnabled == false ? 0 : 1
            }, 0));
            Say(conversation, opener.Say!, 0);
            Pump(conversation);
            FaceSpeaker(conversation);
            opened = conversation;
        }

        // Outside the player's gate: module handlers never run under it.
        Modules.ModuleHooks.KnubotChatOpened(playfield, player, opened.Npc, opened.Script.Id);
        return true;
    }

    /// <summary>True when the answer belongs to this player's Knubot chat with <paramref name="target"/>.</summary>
    public bool TryAnswer(IZoneSession transport, Identity target, int wireAnswer)
    {
        if (!TryConversation(transport, target, out Conversation conversation))
            return false;

        lock (conversation.Player.PersistenceGate)
        {
            // Answers are only taken once the whole line is on screen, and only for a listed reply.
            if (!Valid(conversation) || conversation.Closing || conversation.Packets.Count != 0
                || wireAnswer < 0 || wireAnswer >= conversation.Replies.Length)
                return true;

            KnubotReply reply = conversation.Replies[wireAnswer];
            if (reply.TeamMission == null)
                conversation.LastActivityAt = _milliseconds();
            // State may have changed since the list was sent (trade, another NPC); recheck before acting.
            if (!KnubotCondition.All(reply.If, Context(conversation)))
                return true;

            KnubotReply[] offered = conversation.Replies;
            conversation.Replies = [];
            if (reply.TeamMission is { } offer)
            {
                // The answer is consumed even on rejection. Never let a stale menu
                // target a replacement NPC, roster, script or expired conversation.
                bool CurrentOffer() => Valid(conversation)
                    && _milliseconds() - conversation.LastActivityAt <= IdleMilliseconds
                    && catalog.TryResolve(conversation.Npc, out var selected) && ReferenceEquals(selected, conversation.Script);
                bool assigned = false;
                if (conversation.OfferedTeam is { } team && destinations != null && teamAcceptance != null && CurrentOffer())
                    assigned = teamAcceptance.Accept(conversation.Player, selection =>
                        effects.Quests.TryAcceptTeamTemplate(conversation.Player, offer, team, selection, destinations, CurrentOffer)
                            ? null : "Team mission could not be assigned.") == null;
                Continue(conversation, assigned ? reply.Goto : KnubotScript.CloseTarget);
            }
            else if (conversation.Script.IsDeadEnd(reply))
            {
                // No content behind this reply yet: say so and put the same choices back.
                conversation.Packets.Enqueue(Outgoing.Packet(Append(conversation, string.Format(CultureInfo.InvariantCulture,
                    "<font color=#FF0000>[Debug] Dead end: '{0}' has no content yet.</font>", Render(conversation, reply.Text)), 0), 0));
                QueueReplies(conversation, offered);
            }
            else
                Continue(conversation, reply.Goto);

            Pump(conversation);
            return true;
        }
    }

    /// <summary>Goes where a reply or trade points: a line, <c>close</c>, or <c>opener</c>.</summary>
    void Continue(Conversation conversation, string target)
    {
        if (target == KnubotScript.CloseTarget)
        {
            QueueClose(conversation, DefaultCloseSeconds);
            return;
        }

        if (target != KnubotScript.OpenerTarget)
        {
            Say(conversation, target, 0);
            return;
        }

        KnubotContext context = Context(conversation);
        KnubotOpener? opener = conversation.Script.Openers.FirstOrDefault(x => x.Passes(context));
        if (opener?.Say == null)
        {
            if (opener?.Vicinity != null)
                conversation.Playfield.GetService<ZoneEngine_New.Core.Chat.VicinityChatRelay>()?.Speak(conversation.Npc, opener.Vicinity);
            QueueClose(conversation, DefaultCloseSeconds);
        }
        else
            Say(conversation, opener.Say, 0);
    }

    /// <summary>Text the Give Item window is opened with; the client needs at least one character.</summary>
    public static string TradeText(NpcCharacter npc) => string.IsNullOrWhiteSpace(npc.Name) ? "Trade" : npc.Name;

    /// <summary>
    /// The player opened the Give Item window on the NPC directly. Joins the chat already open with that NPC, or opens
    /// one without an opener line, so a matching trade has somewhere to say its line. True when the NPC has a script.
    /// </summary>
    public bool TryStartTrade(IZoneSession transport, Identity target)
    {
        if (!Current(transport, out Player player, out Playfield playfield))
            return false;

        lock (player.PersistenceGate)
        {
            if (!playfield.GetRequiredService<DynelRegistry>().TryGet(target, out var dynel) || dynel is not NpcCharacter npc
                || !catalog.TryResolve(npc, out KnubotScript script))
                return false;

            // A script with only a TradeRefused line still opens the window: the NPC takes nothing and says it.
            if ((script.Trades.Length == 0 && script.TradeRefused == null) || !InReach(player, npc))
                return true;
            if (script.DialogueTradeOnly || (script.TimedTrade != null
                && effects.AuthoredQuests?.CanOpenTimedTrade(player, npc, script) != true))
                return true;

            if (_sessions.TryGetValue(player.Identity.Instance, out Conversation? conversation))
            {
                bool usable = Valid(conversation) && !conversation.Closing;
                if (usable && !ReferenceEquals(conversation.Npc, npc))
                    return true;

                if (!usable)
                {
                    CloseStale(conversation);
                    conversation = null;
                }
            }

            if (conversation == null)
            {
                HashSet<string> met = _met.GetValue(player, _ => new HashSet<string>(StringComparer.Ordinal));
                conversation = new Conversation(player, transport, npc, playfield, script, met.Contains(script.Id), _milliseconds());
                if (!_sessions.TryAdd(player.Identity.Instance, conversation))
                    return true;

                met.Add(script.Id);
                npc.Brain?.BeginConversation(player);
                conversation.Packets.Enqueue(Outgoing.Packet(new KnuBotOpenChatWindowMessage
                {
                    Identity = player.Identity, Target = npc.Identity, Unknown1 = 2, Unknown2 = script.TradeButtonEnabled == false ? 0 : 1
                }, 0));
                Pump(conversation);
                FaceSpeaker(conversation);
            }

            conversation.LastActivityAt = _milliseconds();
            effects.Trades.TryOpenKnubot(player, npc, script.TimedTrade?.Prompt ?? TradeText(npc), script.TradeSlots,
                usesAuthoredTurnIn: script.UsesAuthoredTurnIn, allowMultipleItems: script.HasQuestTurnIn);
            return true;
        }
    }

    void FaceSpeaker(Conversation conversation)
    {
        NpcCharacter npc = conversation.Npc;
        if (!conversation.Script.FacePlayerOnOpen || npc.Brain?.IsBusy == true || !Valid(conversation))
            return;

        // An NPC keeps facing its current speaker while another player opens a separate chat.
        if (_sessions.Any(pair => !ReferenceEquals(pair.Value, conversation) && ReferenceEquals(pair.Value.Npc, npc)
            && !pair.Value.Closing && Valid(pair.Value)))
            return;

        double x = conversation.Player.Position.x - npc.Position.x;
        double z = conversation.Player.Position.z - npc.Position.z;
        double distance = Math.Sqrt(x * x + z * z);
        if (!double.IsFinite(distance) || distance < 0.001)
            return;

        float halfYaw = (float)(Math.Atan2(x, z) * 0.5);
        npc.Rotation = new Quaternion(0, MathF.Sin(halfYaw), 0, MathF.Cos(halfYaw));
        var direction = new Vector3((float)(x / distance), 0, (float)(z / distance));
        conversation.Playfield.GetRequiredService<PlayfieldLocality>().Announce(npc, new SetWantedDirectionMessage
        {
            Identity = npc.Identity,
            Unknown = 0,
            DirectinVector = direction
        });
        logger.Debug(FormattableString.Invariant(
            $"Knubot facing npc={npc.Identity.Instance} player={conversation.Player.Identity.Instance} x={direction.X:F4} z={direction.Z:F4}"));
    }

    /// <summary>An item put into or taken out of the Give Item window.</summary>
    public bool TryTrade(IZoneSession transport, KnuBotTradeMessage message)
    {
        if (!TryConversation(transport, message.Target, out Conversation conversation))
            return false;

        lock (conversation.Player.PersistenceGate)
        {
            if (!Valid(conversation))
                return true;

            conversation.LastActivityAt = _milliseconds();
            effects.Trades.HandleKnubot(conversation.Player, message);
            return true;
        }
    }

    /// <summary>
    /// The player accepted or declined the Give Item window. On accept the first trade whose conditions pass and
    /// which the window matches exactly is taken and the chat goes to its Goto; anything else hands every item back
    /// and refunds the <paramref name="credits"/> the client already took off its Cash.
    /// </summary>
    public bool TryFinishTrade(IZoneSession transport, Identity target, bool decline, int credits)
    {
        if (!TryConversation(transport, target, out Conversation conversation))
        {
            // No chat behind the window (it closed meanwhile): hand everything back.
            if (Current(transport, out Player player, out _))
            {
                lock (player.PersistenceGate)
                {
                    if (effects.Trades.TryGetSession(player, out TradeSession orphan) && orphan.Kind == TradeKind.Knubot
                        && orphan.Npc != null && orphan.Npc.Identity == target)
                        effects.Trades.EndKnubot(player, orphan.Npc, decline ? 0 : credits, "no chat");
                }
            }

            return false;
        }

        lock (conversation.Player.PersistenceGate)
        {
            Player player = conversation.Player;
            NpcCharacter npc = conversation.Npc;
            if (!effects.Trades.TryGetKnubot(player, npc, out TradeSession session))
                return true;

            int refund = decline ? 0 : credits;
            if (decline)
            {
                effects.Trades.EndKnubot(player, npc, refund, "declined");
                ResumeAfterTrade(conversation, conversation.Script.TradeDeclined);
                return true;
            }

            // Like answers, a trade is only taken once the NPC's current line is fully out.
            if (!Valid(conversation) || conversation.Closing || conversation.Packets.Count != 0)
            {
                effects.Trades.EndKnubot(player, npc, refund, "npc busy");
                if (conversation.Script.TimedTrade != null)
                    ResumeAfterTrade(conversation, conversation.Script.TradeRefused);
                return true;
            }

            KnubotContext context = Context(conversation);
            ZoneEngine_New.Core.Inventory.Item[] offered = session.InitiatorOffer.Items.Values.ToArray();
            KnubotTrade? trade = conversation.Script.Trades.FirstOrDefault(x => KnubotCondition.All(x.If, context) && x.Matches(offered, credits));
            if (trade == null || (!trade.InspectItems && !CommitTrade(context, trade, credits)))
            {
                if (player.IsPersistenceQuarantined)
                {
                    // The durable result is unknown. The trade service has drained the offer and closed the session.
                    Remove(conversation);
                    return true;
                }

                effects.Trades.EndKnubot(player, npc, refund, trade == null ? "no matching trade" : "commit failed");
                if (trade == null || trade.TimedTurnIn != null || trade.HasTransactionalTurnIn)
                    ResumeAfterTrade(conversation, conversation.Script.TradeRefused);

                return true;
            }

            // Inspected, not given: everything offered goes back (as on a refusal), then the trade's line runs.
            if (trade.InspectItems)
            {
                effects.Trades.EndKnubot(player, npc, refund, "inspected");
                if (trade.InspectQuest is { } hash && !effects.Quests.TryInspectTemplateItems(player, npc, hash, offered))
                {
                    ResumeAfterTrade(conversation, conversation.Script.TradeRefused);
                    return true;
                }
            }

            logger.Info(string.Format(CultureInfo.InvariantCulture, "Knubot {0}: trade '{1}' {2} char={3}",
                conversation.Script.Id, trade.Id, trade.InspectItems ? "inspected for" : "taken from", player.Identity.Instance));
            conversation.LastActivityAt = _milliseconds();
            conversation.Replies = [];
            Continue(conversation, trade.Goto);
            Pump(conversation);
            return true;
        }
    }

    void ResumeAfterTrade(Conversation conversation, string? line)
    {
        if (line == null || conversation.Closing || !Valid(conversation))
            return;

        conversation.LastActivityAt = _milliseconds();
        conversation.Packets.Clear();
        conversation.Replies = [];
        Continue(conversation, line);
        Pump(conversation);
    }

    bool CommitTrade(KnubotContext context, KnubotTrade trade, int credits)
    {
        Player player = context.Player;
        NpcCharacter npc = context.Npc;
        if (trade.CompletesQuest is { } hash)
            return effects.Trades.TryCommitAuthoredKnubotItems(player, npc, (items, acknowledge) =>
                effects.Quests.TryTurnInTemplateItems(player, npc, hash, items, acknowledge, trade.ExchangeItemId));
        if (trade.InteractionAction is { } actionKey)
            return effects.Trades.TryCommitAuthoredKnubotItems(player, npc, (items, acknowledge) =>
                context.AuthoredQuests?.TryTradeAction(player, actionKey, items, credits, acknowledge) == true,
                allowCreditOnly: credits > 0);
        if (trade.TimedTurnIn == null)
            return effects.Trades.TryCommitKnubot(player, npc, credits);

        return effects.AuthoredQuests?.ResolveNpcTimedTurnIn(player, npc, context.Script) is { } rule
            && effects.Trades.TryCommitAuthoredKnubot(player, npc, (item, acknowledge) =>
                effects.AuthoredQuests.TryTurnInOfferedTimedItem(player, item, acknowledge, rule));
    }

    /// <summary>True when the close belongs to this player's Knubot chat with <paramref name="target"/>.</summary>
    public bool TryClose(IZoneSession transport, Identity target)
    {
        if (!TryConversation(transport, target, out Conversation conversation))
            return false;

        lock (conversation.Player.PersistenceGate)
        {
            if (Remove(conversation))
            {
                transport.Send(CloseForDeparture(conversation, DefaultCloseSeconds));
            }
            return true;
        }
    }

    public bool HasSession(Player player)
        => _sessions.TryGetValue(player.Identity.Instance, out Conversation? conversation) && ReferenceEquals(conversation.Player, player);

    public void Tick(Playfield playfield)
    {
        foreach (Conversation conversation in _sessions.Values)
        {
            if (!ReferenceEquals(conversation.Playfield, playfield))
                continue;

            lock (conversation.Player.PersistenceGate)
            {
                if (!Valid(conversation) || (!conversation.Closing && _milliseconds() - conversation.LastActivityAt > IdleMilliseconds))
                {
                    CloseStale(conversation);
                }
                else
                    Pump(conversation);
            }
        }
    }

    public void Shutdown(Playfield playfield)
    {
        foreach (Conversation conversation in _sessions.Values)
        {
            if (ReferenceEquals(conversation.Playfield, playfield))
                lock (conversation.Player.PersistenceGate) Remove(conversation);
        }
    }

    /// <summary>
    /// Checks all of the line's effects, then queues its text and effects in the order written, and its end.
    /// A line whose effects cannot all be applied says its Fail line instead.
    /// </summary>
    void Say(Conversation conversation, string lineId, int chain)
    {
        if (chain > KnubotCatalog.MaxChain || !conversation.Script.Lines.TryGetValue(lineId, out KnubotLine? line))
        {
            logger.Warn(string.Format(CultureInfo.InvariantCulture, "Knubot {0}: chain stopped at line '{1}' for char={2}",
                conversation.Script.Id, lineId, conversation.Player.Identity.Instance));
            QueueClose(conversation, DefaultCloseSeconds);
            return;
        }

        if (!KnubotEffect.CanApplyAll(line.Effects, Context(conversation), effects))
        {
            logger.Info(string.Format(CultureInfo.InvariantCulture,
                "Knubot {0}: line '{1}' cannot run for char={2}: {3}; {4}",
                conversation.Script.Id, lineId, conversation.Player.Identity.Instance, BlockingEffect(conversation, line),
                line.Fail != null ? "saying '" + line.Fail + "'" : "closing (no Fail line)"));
            Fail(conversation, line, chain);
            return;
        }

        int pendingDelay = QueueText(conversation, line, chain);
        conversation.Packets.Enqueue(Outgoing.Finish(line, chain, pendingDelay));
    }

    /// <summary>The first of the line's effects that cannot be applied, or the inventory space they need together.</summary>
    string BlockingEffect(Conversation conversation, KnubotLine line)
    {
        KnubotContext context = Context(conversation);
        if (!conversation.Player.Inventory.IsHydrated)
            return "inventory not loaded";
        var plan = new KnubotPlan();
        foreach (KnubotEffect effect in line.Effects)
        {
            if (!effect.Check(context, plan, effects))
                return effect.ToString();
        }

        return "needs " + plan.SlotsNeeded + " free inventory slots, has " + KnubotItems.FreeSlots(conversation.Player);
    }

    void Fail(Conversation conversation, KnubotLine line, int chain)
    {
        if (line.Fail != null)
            Say(conversation, line.Fail, chain + 1);
        else
            QueueClose(conversation, DefaultCloseSeconds);
    }

    /// <summary>The line's text and effects are done: continue to its goto, or send its replies, or close.</summary>
    void Finish(Conversation conversation, KnubotLine line, int chain)
    {
        if (line.Goto != null)
        {
            Say(conversation, line.Goto, chain + 1);
            return;
        }

        // Evaluated after the line's effects, so a reply can depend on what the line just gave.
        KnubotContext context = Context(conversation);
        KnubotReply[] visible = line.Replies.Where(x => KnubotCondition.All(x.If, context)).ToArray();

        // A line that opened the Give Item window waits for the trade rather than closing (which would cancel it).
        if (line.CloseSeconds == null && visible.Length == 0 && effects.Trades.TryGetKnubot(conversation.Player, conversation.Npc, out _))
        {
            if (line.ShowGoodbye != false)
                QueueReplies(conversation, [KnubotScript.Goodbye]);
            return;
        }

        if (line.CloseSeconds != null || (visible.Length == 0 && line.ShowGoodbye != true))
        {
            QueueClose(conversation, line.CloseSeconds ?? DefaultCloseSeconds, line.CloseText);
            return;
        }

        QueueReplies(conversation, line.ShowGoodbye == false ? visible : [.. visible, KnubotScript.Goodbye]);
    }

    /// <summary>The wire index is the position in this list; hidden replies can never be picked.</summary>
    void QueueReplies(Conversation conversation, KnubotReply[] replies)
    {
        conversation.Replies = replies;
        conversation.Packets.Enqueue(Outgoing.Packet(new KnuBotAnswerListMessage
        {
            Identity = conversation.Player.Identity,
            Target = conversation.Npc.Identity,
            Unknown1 = 2,
            DialogOptions = replies.Select(x => new KnuBotDialogOption { Text = Render(conversation, x.Text) }).ToArray()
        }, 0));
    }

    /// <summary>
    /// One AppendText per run of spoken or emote text; a delay starts a new packet held back that long, and an
    /// effect is queued where it was written. Text is sent as written: the client joins packets without a
    /// separator, so line breaks are the author's \n. Returns a delay left over after the last piece.
    /// </summary>
    int QueueText(Conversation conversation, KnubotLine line, int chain)
    {
        var text = new StringBuilder();
        bool emote = false;
        int delay = 0;

        void Flush()
        {
            string value = text.ToString();
            // Whitespace alone (a \n before a delay) rides along with the next packet.
            if (value.Trim().Length == 0)
                return;

            text.Clear();
            conversation.Packets.Enqueue(Outgoing.Packet(Append(conversation, value, emote ? 1 : 0), delay));
            delay = 0;
        }

        foreach (KnubotPiece piece in line.Pieces)
        {
            switch (piece)
            {
                case KnubotDelayPiece pause:
                    Flush();
                    delay += pause.Milliseconds;
                    break;

                case KnubotEffectPiece effect:
                    Flush();
                    conversation.Packets.Enqueue(Outgoing.Apply(effect.Effect, line, chain, delay));
                    delay = 0;
                    break;

                case KnubotTextPiece part:
                    if (part.Emote != emote)
                    {
                        Flush();
                        emote = part.Emote;
                    }

                    text.Append(Render(conversation, part));
                    break;
            }
        }

        Flush();
        return delay;
    }

    void QueueClose(Conversation conversation, int seconds, string? text = null)
    {
        conversation.Replies = [];
        conversation.Closing = true;
        conversation.Packets.Enqueue(Outgoing.Packet(CloseMessage(conversation, seconds, text), 0));
    }

    /// <summary>
    /// Runs every step that is due. Packets are paced; an effect or a line end runs as soon as its delay has passed.
    /// </summary>
    void Pump(Conversation conversation)
    {
        while (conversation.Packets.Count != 0)
        {
            long now = _milliseconds();
            Outgoing next = conversation.Packets.Peek();
            int wait = next.Body != null ? Math.Max(PacketPacingMilliseconds, next.DelayMilliseconds) : next.DelayMilliseconds;
            if (now - conversation.LastSentAt < wait)
                return;

            conversation.Packets.Dequeue();
            if (next.Body != null)
            {
                conversation.Transport.Send(next.Body);
                conversation.LastSentAt = now;
                conversation.LastActivityAt = now;
                if (conversation.Closing && conversation.Packets.Count == 0)
                    Remove(conversation);
                return;
            }

            // A served delay counts from here for whatever follows.
            if (next.DelayMilliseconds > 0)
                conversation.LastSentAt = now;

            if (next.Effect == null)
                Finish(conversation, next.Line!, next.Chain);
            else if (!KnubotEffect.TryApply(next.Effect, Context(conversation), effects))
            {
                // The player's state changed since the line started (full inventory, quest taken elsewhere):
                // the rest of the line is dropped and its Fail line is said instead.
                logger.Info(string.Format(CultureInfo.InvariantCulture, "Knubot {0}: {1} no longer applies on line '{2}' for char={3}",
                    conversation.Script.Id, next.Effect, next.Line!.Id, conversation.Player.Identity.Instance));
                conversation.Packets.Clear();
                Fail(conversation, next.Line, next.Chain);
            }
            else if (next.Effect is KnubotTeleport)
            {
                // The move may still be loading. Drop the rest of this line instead of sending stale replies after zoning.
                Remove(conversation);
                conversation.Transport.Send(CloseMessage(conversation, 0));
                return;
            }
        }
    }

    // An inbound interaction can replace an out-of-range chat before Tick observes it.
    // Close the old window on its original connection before publishing the replacement.
    // A client close and the next world tick can race after movement. Both paths consume
    // the conversation once. A transfer, timeout or vanished speaker is not a distance event.
    static KnuBotCloseChatWindowMessage CloseForDeparture(Conversation conversation, int seconds)
    {
        if (conversation.Script.OutOfRange is { CloseSeconds: int delay } line
            && ReferenceEquals(conversation.Player.Playfield, conversation.Playfield)
            && ReferenceEquals(conversation.Npc.Playfield, conversation.Playfield) && !conversation.Npc.IsDead
            && conversation.Playfield.GetRequiredService<DynelRegistry>().TryGet(conversation.Npc.Identity, out var speaker)
            && ReferenceEquals(speaker, conversation.Npc) && !InReach(conversation.Player, conversation.Npc))
            return CloseMessage(conversation, delay, line.CloseText);

        return CloseMessage(conversation, seconds);
    }

    void CloseStale(Conversation conversation)
    {
        if (Remove(conversation) && Current(conversation.Transport, out Player player, out _)
            && ReferenceEquals(player, conversation.Player))
        {
            conversation.Transport.Send(CloseForDeparture(conversation, 0));
        }
    }

    bool Remove(Conversation conversation)
    {
        // A stale tick snapshot must not close a replacement chat or its trade.
        if (!_sessions.TryRemove(new KeyValuePair<int, Conversation>(conversation.Player.Identity.Instance, conversation)))
            return false;

        conversation.Npc.Brain?.EndConversation(conversation.Player);
        conversation.Packets.Clear();
        conversation.Replies = [];
        effects.Trades.EndKnubot(conversation.Player, conversation.Npc, 0, "chat closed");
        return true;
    }

    KnubotContext Context(Conversation conversation)
        => new(conversation.Player, conversation.Npc, conversation.Script, conversation.Met, effects.Quests);

    static string Render(Conversation conversation, KnubotTextPiece[] pieces)
    {
        var text = new StringBuilder();
        foreach (KnubotTextPiece piece in pieces)
            text.Append(Render(conversation, piece));
        return text.ToString().Trim();
    }

    static string Render(Conversation conversation, KnubotTextPiece piece) => piece.Kind switch
    {
        KnubotTextKind.PlayerName => string.IsNullOrWhiteSpace(conversation.Player.Name) ? "stranger" : conversation.Player.Name,
        KnubotTextKind.NpcName => conversation.Npc.Name ?? string.Empty,
        _ => piece.Text
    };

    static KnuBotAppendTextMessage Append(Conversation conversation, string text, int kind) => new()
    {
        Identity = conversation.Player.Identity, Target = conversation.Npc.Identity, Unknown1 = 2, Unknown2 = kind, Text = text
    };

    static KnuBotCloseChatWindowMessage CloseMessage(Conversation conversation, int seconds, string? text = null) => new()
    {
        Identity = conversation.Player.Identity, Target = conversation.Npc.Identity, Unknown = 0, Unknown1 = 2, Seconds = seconds, Text = text ?? string.Empty
    };

    bool TryConversation(IZoneSession transport, Identity target, out Conversation conversation)
    {
        conversation = null!;
        return Current(transport, out Player player, out _) && _sessions.TryGetValue(player.Identity.Instance, out conversation!)
            && ReferenceEquals(conversation.Player, player) && ReferenceEquals(conversation.Transport, transport)
            && conversation.Npc.Identity == target;
    }

    bool Valid(Conversation conversation) => Current(conversation.Transport, out Player player, out Playfield playfield)
        && ReferenceEquals(player, conversation.Player) && ReferenceEquals(playfield, conversation.Playfield)
        && playfield.GetRequiredService<DynelRegistry>().TryGet(conversation.Npc.Identity, out var npc)
        && ReferenceEquals(npc, conversation.Npc)
        && InReach(player, conversation.Npc)
        && (conversation.Script.TimedTrade == null || (catalog.TryResolve(conversation.Npc, out KnubotScript selected)
            && ReferenceEquals(selected, conversation.Script)))
        && _sessions.TryGetValue(player.Identity.Instance, out Conversation? current) && ReferenceEquals(current, conversation);

    static bool InReach(Player player, NpcCharacter npc)
        => npc.Playfield != null && ReferenceEquals(player.Playfield, npc.Playfield) && !npc.IsDead
            && player.GetEdgeDistanceTo(npc) <= LootableDynel.OpenRange;

    static bool Current(IZoneSession transport, out Player player, out Playfield playfield)
    {
        player = transport?.Player!;
        playfield = player?.Playfield!;
        return transport != null && transport.State == SessionState.InPlay && !transport.IsClosed && !transport.IsTransferring
            && player != null && playfield is { IsDisposed: false }
            && ReferenceEquals(player.Session, transport) && !player.IsDead && !player.IsPersistenceQuarantined
            && player.Inventory.IsHydrated && playfield.GetRequiredService<DynelRegistry>().TryGet(player.Identity, out var current)
            && ReferenceEquals(current, player);
    }
}
