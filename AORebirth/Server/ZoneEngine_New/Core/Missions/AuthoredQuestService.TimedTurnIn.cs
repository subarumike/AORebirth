namespace ZoneEngine_New.Core.Missions;

using System;
using System.Globalization;
using System.Linq;
using AORebirth.Interfaces.Persistence.Missions;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine.Core.Missions;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Knubot;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Network;
using MissionLifecycleState = AORebirth.Interfaces.Persistence.Missions.MissionLifecycleState;

public sealed partial class AuthoredQuestService
{
    bool TryUseTimedItem(Player player, Identity slot, Item item, TimedTurnInDefinition rule)
    {
        if (!IsCurrent(player) || !TryResolveTimedItem(rule, item, out var chip)) return false;
        string? account = Account(player);
        if (account == null) return false;
        return Mutate(player, account, tx =>
        {
            RequireSource(player, slot, item);
            if (!LevelEligible(chip, player.Stats.GetOrOne(CharacterStat.Level)))
                return () => SendChat(player, rule.IneligibleText);
            if (HasCooldown(tx, player.Identity.Instance, rule, out _))
                return () => SendChat(player, rule.CooldownText);
            if (!chip.Enabled) return () => SendChat(player, rule.UnavailableText.Replace("{name}", chip.Name));
            if (tx.GetMission(new(player.Identity.Instance, rule.Quest))?.State == MissionLifecycleState.Active) return null;
            Accept(tx, rule.Quest);
            // The shared service returns AlreadyApplied for a completed mission. That
            // preserves history; it does not authorize a fresh daily cycle or journal.
            if (tx.GetMission(new(player.Identity.Instance, rule.Quest))?.State != MissionLifecycleState.Active)
                throw new InvalidOperationException("Timed turn-in has no active accepted cycle; completed history cannot be replayed.");
            return () =>
            {
                // Accepted Use projects the chip but never consumes it; trade is the later consumption boundary.
                player.Session?.Send(new TemplateActionMessage { Identity = player.Identity, ItemLowId = item.LowId, ItemHighId = item.HighId,
                    Quality = item.Quality, Placement = slot, Count = 1, Action = TemplateActionType.Use, Unknown3 = (int)player.Identity.Type, Unknown4 = player.Identity.Instance });
                SendTimedJournal(player, rule.Quest, Content.Journals[rule.Quest].DurationSeconds);
            };
        });
    }

    void RestoreTimedTurnIn(Player player, TimedTurnInDefinition rule)
    {
        string? account = Account(player);
        if (account == null) return;
        Mutate(player, account, tx =>
        {
            bool turnIn = tx.GetMission(new(player.Identity.Instance, rule.Quest))?.State == MissionLifecycleState.Active;
            bool active = tx.GetMission(new(player.Identity.Instance, rule.CooldownQuest))?.State == MissionLifecycleState.Active;
            DateTime? until = CharacterCooldown(tx, player.Identity.Instance, rule);
            if (until.HasValue && until.Value <= _now())
            {
                if (active) CompleteTimed(tx, player, rule, rule.CooldownQuest, rule.CooldownObjective, "cooldown-expired-login");
                return () =>
                {
                    if (turnIn) SendTimedJournal(player, rule.Quest, Content.Journals[rule.Quest].DurationSeconds);
                    if (active) SendTimedDelete(player, rule.CooldownQuest);
                };
            }
            if (!active && until.HasValue) Accept(tx, rule.CooldownQuest);
            int remaining = until.HasValue ? Math.Clamp((int)Math.Ceiling((until.Value - _now()).TotalSeconds), 1, rule.CooldownSeconds) : rule.CooldownSeconds;
            return () =>
            {
                if (turnIn) SendTimedJournal(player, rule.Quest, Content.Journals[rule.Quest].DurationSeconds);
                if (active || until.HasValue) SendTimedJournal(player, rule.CooldownQuest, remaining);
            };
        });
    }

    string? Account(Player player)
    {
        try
        {
            string account = _dao.ResolveCharacterAccountKey(player.Identity.Instance);
            return string.IsNullOrWhiteSpace(account) ? null : account;
        }
        catch (Exception exception) { _logger.Error(exception, "Authored account ownership could not be resolved."); return null; }
    }

    bool HasCooldown(IMissionDaoTransaction tx, int owner, TimedTurnInDefinition rule, out DateTime? until)
    {
        until = CharacterCooldown(tx, owner, rule);
        if (tx.GetMission(new(owner, rule.CooldownQuest))?.State == MissionLifecycleState.Active || until > _now()) return true;
        var accountFlag = tx.GetAccountFlag(tx.AccountKey, rule.CooldownFlag);
        return accountFlag != null && (!DateTime.TryParse(accountFlag.Value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var accountUntil) || accountUntil > _now());
    }

    static DateTime? CharacterCooldown(IMissionDaoTransaction tx, int owner, TimedTurnInDefinition rule)
    {
        var flag = tx.GetFlag(new(owner, rule.CooldownQuest), rule.CooldownFlag)
            ?? tx.GetFlag(new(owner, rule.Quest), rule.CooldownFlag);
        return flag != null && DateTime.TryParse(flag.Value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var until) ? until : null;
    }

    void SendTimedJournal(Player player, string quest, int remaining)
    {
        var now = _now();
        AuthoredQuestJournal.Send(player, quest, now, Content, remaining);
    }
    void SendTimedDelete(Player player, string quest)
    { AuthoredQuestJournal.Delete(player, quest, Content); }
    static void SendChat(Player player, string text) => player.Session?.Send(new ChatTextMessage { Identity = player.Identity, Text = text });

    internal TimedTurnInDefinition? ResolveNpcTimedTurnIn(Player player, NpcCharacter npc, KnubotScript script)
    {
        if (script.TimedTrade?.TimedTurnIn is not { } rule || !Content.TimedTurnIns.Contains(rule) || !IsCurrent(player)
            || player.Playfield is not { } playfield || !ReferenceEquals(playfield, npc.Playfield)
            || playfield.GetService<NpcContentActivationService>() is not { } activation
            || !activation.TryGetBinding(npc, out var binding)
            || !script.Npcs.Contains(binding.ContentNpcIdentity, StringComparer.Ordinal)
            || !rule.TurnInPlayfields.Contains(binding.PlayfieldId)
            || !rule.TurnInPlayfields.Contains(playfield.Identity.Instance))
            return null;

        return rule;
    }

    internal bool CanOpenTimedTrade(Player player, NpcCharacter npc, KnubotScript script)
    {
        if (ResolveNpcTimedTurnIn(player, npc, script) is not { } rule
            || !rule.Items.Any(item => item.Enabled && LevelEligible(item, player.Stats.GetOrOne(CharacterStat.Level))
            && HasCarried(player, item.ItemId)))
            return false;
        string? account = Account(player);
        if (account == null)
            return false;
        try
        {
            return _dao.Execute(player.Identity.Instance, account, tx =>
                tx.GetMission(new(player.Identity.Instance, rule.Quest))?.State == MissionLifecycleState.Active
                && !HasCooldown(tx, player.Identity.Instance, rule, out _));
        }
        catch (Exception exception)
        {
            _logger.Error(exception, "Timed turn-in eligibility could not be read.");
            return false;
        }
    }

    public bool TryTurnInTimedItem(Player player, Identity slot, Item chip, Action publishAcceptedTrade, TimedTurnInDefinition rule)
        => TryCompleteTimedTurnIn(player, slot, chip, publishAcceptedTrade, rule);

    internal bool TryTurnInOfferedTimedItem(Player player, Item chip, Action publishAcceptedTrade, TimedTurnInDefinition rule)
        => TryCompleteTimedTurnIn(player, null, chip, publishAcceptedTrade, rule);

    bool TryCompleteTimedTurnIn(Player player, Identity? inventorySlot, Item chip, Action publishAcceptedTrade, TimedTurnInDefinition rule)
    {
        if (!IsCurrent(player) || !rule.TurnInPlayfields.Contains(player.Playfield!.Identity.Instance)
            || !TryResolveTimedItem(rule, chip, out var turnInItem) || !turnInItem.Enabled) return false;
        ArgumentNullException.ThrowIfNull(publishAcceptedTrade);
        string? account = Account(player);
        if (account == null) return false;
        return Mutate(player, account, tx =>
        {
            if (inventorySlot is { } slot)
            {
                RequireSource(player, slot, chip);
            }
            else
            {
                // The trade service owns the locked offer. HardFlush in Mutate has persisted its parking location.
                if (!chip.Locked || !chip.IsPersisted || chip.InstanceId <= 0 || chip.StackCount != 1
                    || InventoryMoveService.IsBagItem(chip) || tx is not IMissionInventoryMutationTransaction inventory)
                    throw new InvalidOperationException("Authored turn-in requires the exact parked NPC trade offer.");
                var parking = new Identity { Type = IdentityType.OverflowWindow, Instance = player.Identity.Instance };
                inventory.RetireNpcTradeOffer(ToMissionItem(chip.ToRecord(parking, chip.InstanceId, chip.StackCount)));
            }
            if (!TryResolveTimedItem(rule, chip, out var definition)
                || !LevelEligible(definition, player.Stats.GetOrOne(CharacterStat.Level))
                || tx.GetMission(new(player.Identity.Instance, rule.Quest))?.State != AORebirth.Interfaces.Persistence.Missions.MissionLifecycleState.Active
                || HasCooldown(tx, player.Identity.Instance, rule, out _)) throw new InvalidOperationException("Timed turn-in is not eligible.");
            int level = player.Stats.GetOrOne(CharacterStat.Level);
            var gameData = player.Playfield!.GetRequiredService<IGameData>();
            if (!gameData.TryGetXpLevel(level, out var requirement)
                || !ProgressionRewardRules.TryCreateCompletionSnapshot(level, player.Stats.GetOrZero(CharacterStat.Side), requirement.NextLevelXp, out var snapshot))
                throw new InvalidOperationException("Accepted daily reward snapshot is unavailable.");
            var progression = DirectXpRewardPlan.CreatePersistedReward(player, snapshot.XpReward,
                level >= 200 ? ProgressionRewardUnit.ShadowKnowledge : ProgressionRewardUnit.Experience);
            if (level < 200 && !progression.NormalXpSuppressed && progression.ResearchXp == 0 && progression.LevelAfter != progression.LevelBefore + 1)
                throw new InvalidOperationException("Timed turn-in full-level reward cannot project exactly one level from this persisted XP state.");
            CompleteTimed(tx, player, rule, rule.Quest, rule.Objective, "complete-quest");
            long tokens = 0;
            if (snapshot.SideTokenReward > 0)
            {
                tokens = Math.Min(int.MaxValue, (long)player.Stats.GetOrZero((CharacterStat)snapshot.SideTokenStatId, StatDetail.Base) + snapshot.SideTokenReward);
                RequireNewReward(tx.TryApplyCharacterStatReward(new(new(player.Identity.Instance, rule.Quest), rule.TokenRewardKey), "character-stats",
                    [new() { StatIdentityType = (int)player.Identity.Type, StatId = snapshot.SideTokenStatId, Kind = AORebirth.Interfaces.Persistence.Missions.MissionStatMutationKind.Set,
                        Value = tokens, MinimumValue = 0, MaximumValue = int.MaxValue }],
                    ProgressionRewardRules.CreateSideTokenEffectReference(snapshot.SideTokenStatId, snapshot.SideTokenReward), _now().Ticks));
            }
            // The stat-reward API needs a mutation to record its idempotent ledger stage. XP-off records
            // the plan's unchanged XP without normalizing progression or discarding the independent rewards.
            MissionStatMutationData[] xpMutations = progression.Mutation.Stats.Select(value => new MissionStatMutationData { StatIdentityType = (int)player.Identity.Type, StatId = value.StatId,
                    Kind = AORebirth.Interfaces.Persistence.Missions.MissionStatMutationKind.Set, Value = value.StatValue, MinimumValue = 0, MaximumValue = int.MaxValue }).ToArray();
            if (xpMutations.Length == 0)
                xpMutations = [new() { StatIdentityType = (int)player.Identity.Type, StatId = (int)CharacterStat.XP,
                    Kind = MissionStatMutationKind.Set, Value = progression.ExperienceAfter, MinimumValue = 0, MaximumValue = int.MaxValue }];
            RequireNewReward(tx.TryApplyCharacterStatReward(new(new(player.Identity.Instance, rule.Quest), rule.XpRewardKey), "character-stats", xpMutations,
                ProgressionRewardRules.CreateFullLevelXpEffectReference(snapshot.LevelBefore, snapshot.XpReward), _now().Ticks));
            progression.SaveComposite(tx);
            Accept(tx, rule.CooldownQuest);
            string until = _now().AddSeconds(rule.CooldownSeconds).ToString("o", CultureInfo.InvariantCulture);
            AuthoredMissionProgression.SetFlag(tx, Definition(rule.CooldownQuest), rule.CooldownFlag, until, _now().Ticks);
            AuthoredMissionProgression.SetFlag(tx, Definition(rule.Quest), rule.CooldownFlag, until, _now().Ticks);
            SaveAccountCooldown(tx, account, until, rule);
            AuthoredMissionProgression.SetFlag(tx, Definition(rule.CooldownQuest), rule.GrantedFlag, "1", _now().Ticks);
            if (inventorySlot is { } sourceSlot)
            {
                ApplyRows(tx, Plan(player, []), player, sourceSlot, chip);
            }
            return () =>
            {
                // A checkpoint captured before this transaction must not undo paid XP or tokens.
                var written = xpMutations.Select(x => new StatRecord { StatId = x.StatId, StatValue = checked((int)x.Value) }).ToList();
                if (snapshot.SideTokenReward > 0)
                    written.Add(new StatRecord { StatId = snapshot.SideTokenStatId, StatValue = (int)tokens });
                player.SaveState.MarkCommitted(player.SaveState.NextSequence(), written, location: null);
                publishAcceptedTrade();
                if (inventorySlot is { } originalSlot)
                {
                    player.Inventory.Inventory.Content.Remove(originalSlot.Instance);
                    player.Session?.Send(new CharacterActionMessage
                        { Identity = player.Identity, Action = CharacterActionType.DeleteItem, Target = originalSlot });
                    Modules.ModuleHooks.ItemMoved(player, chip, Modules.ModuleHooks.Place(AORebirth.Modules.Events.ItemPlaceKind.Inventory),
                        Modules.ModuleHooks.Place(AORebirth.Modules.Events.ItemPlaceKind.Destroyed));
                }
                if (snapshot.SideTokenReward > 0) player.Stats.Set((CharacterStat)snapshot.SideTokenStatId, (int)tokens, StatDetail.Base, dirty: false);
                progression.PublishAfterCommit(player);
                if (snapshot.SideTokenReward > 0) SendTokens(player, snapshot.SideTokenStatId, snapshot.SideTokenReward, tokens, rule.TokenText);
                SendTimedDelete(player, rule.Quest);
                SendTimedJournal(player, rule.CooldownQuest, rule.CooldownSeconds);
            };
        });
    }

    static void RequireNewReward(MissionAtomicStatRewardResultData result)
    {
        if (result.Status != AORebirth.Interfaces.Persistence.Missions.MissionAtomicRewardStatus.Applied)
            throw new InvalidOperationException("Timed turn-in has a previously applied or rejected reward stage; reconcile before consuming another chip.");
    }

    void SaveAccountCooldown(IMissionDaoTransaction tx, string account, string until, TimedTurnInDefinition rule)
    {
        // The account flag belongs to the same transaction as the item and both mission states.
        if (!string.Equals(account, tx.AccountKey, StringComparison.OrdinalIgnoreCase)
            || tx.GetMission(new(tx.CharacterId, rule.Quest))?.State != MissionLifecycleState.Completed
            || tx.GetMission(new(tx.CharacterId, rule.CooldownQuest))?.State != MissionLifecycleState.Active)
            throw new InvalidOperationException("Account cooldown requires this owner's completed turn-in and active cooldown.");
        var flag = tx.GetAccountFlag(account, rule.CooldownFlag)
            ?? new MissionAccountFlagData { AccountKey = account, FlagKey = rule.CooldownFlag, CreatedAtUtcTicks = _now().Ticks };
        flag.Value = until; flag.SourceQuestId = rule.CooldownQuest; flag.UpdatedAtUtcTicks = _now().Ticks;
        tx.SaveAccountFlag(account, flag);
    }

    void CompleteTimed(IMissionDaoTransaction tx, Player player, TimedTurnInDefinition rule, string quest, string objective, string reason)
    {
        AuthoredMissionProgression.Complete(tx, Definition(quest), objective, rule.ObservationPrefix + reason + ":" + quest,
            rule.EventType, player.Identity.ToString(), quest, _now().Ticks);
    }

    static void SendTokens(Player player, int stat, int reward, long finalValue, string text)
    {
        long previous = finalValue - reward;
        for (int pulse = 1; pulse <= reward / 2; pulse++)
            player.Session?.Send(new StatMessage { Identity = player.Identity,
                Stats = [new() { Value1 = (CharacterStat)stat, Value2 = (uint)(previous + pulse * 2) }] });
        player.Session?.Send(new FormatFeedbackMessage { Identity = player.Identity, Unknown = 1, Unknown1 = 0, FormattedMessage = text.Replace("{value}", finalValue.ToString(CultureInfo.InvariantCulture)) });
        ClientFeedback.Send(player, ClientFeedback.MissionRewardItemReceived);
    }

    static bool TryResolveTimedItem(TimedTurnInDefinition rule, Item item, out TimedItem definition)
    { definition = rule.Items.FirstOrDefault(x => x.ItemId == item.LowId || x.ItemId == item.HighId)!; return definition != null; }
    static bool LevelEligible(TimedItem item, int level) => level >= item.MinLevel && level <= item.MaxLevel;
}
