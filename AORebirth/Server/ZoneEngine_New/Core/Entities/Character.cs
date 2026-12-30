namespace ZoneEngine_New.Core.Entities
{
    using System;
    using System.Linq;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    using AORebirth.Core.Textures;

    using AORebirth.Enums;
    using AORebirth.Interfaces.Persistence.Characters;
    using AORebirth.Interfaces.Persistence.World;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
    using SmokeLounge.AOtomation.Messaging.Messages;

    using Utility;

    using ZoneEngine_New.Core.Configuration;
    using ZoneEngine_New.Core.Data;
    using ZoneEngine_New.Core.Movement;
    using ZoneEngine_New.Core.Metrics;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Helpers;
    using ZoneEngine_New.Core.Mobs;
    using ZoneEngine_New.Core.Nanos;
    using ZoneEngine_New.Core.Playfield;
    using ZoneEngine_New.Core.GameData;
    using ZoneEngine_New.Core.Teams;

    using MsgQuaternion = SmokeLounge.AOtomation.Messaging.GameData.Quaternion;
    using MsgVector3 = SmokeLounge.AOtomation.Messaging.GameData.Vector3;
    using ModuleHooks = ZoneEngine_New.Core.Modules.ModuleHooks;
    using ModuleClock = ZoneEngine_New.Core.Modules.ModuleClock;
    using ModuleCooldowns = ZoneEngine_New.Core.Modules.ModuleCooldowns;
    using CooldownKind = AORebirth.Modules.Events.CooldownKind;
    using CooldownEndReason = AORebirth.Modules.Events.CooldownEndReason;
    using PlayerActionKind = AORebirth.Modules.Events.PlayerActionKind;
    using PlayerActionOutcome = AORebirth.Modules.Events.PlayerActionOutcome;
    using ActionRefusal = AORebirth.Modules.Events.ActionRefusal;

    /// <summary>
    /// Why delayed character actions are being interrupted.
    /// Jump and locomotion cancel most (equip, nano cast). LeavePlayfield cancels every timed action.
    /// </summary>
    public enum TimedActionInterrupt
    {
        Jump,
        LeavePlayfield,
        Movement,
    }

    /// <summary>What can break a crowd-control buff, each with its own chance stat on the nano.</summary>
    public enum BuffBreakCause
    {
        /// <summary>A weapon strike that connected (not a miss).</summary>
        Attack,

        /// <summary>A hostile nano hit that did damage.</summary>
        SpellAttack,

        /// <summary>A hostile nano buff (debuff) landing.</summary>
        Debuff,
    }

    public enum XpSource
    {
        Kill,
        Quest,

        /// <summary>Daily reward items (Daily Mission XP Reward): a share of the level bar, not capped by xp.caps.</summary>
        Daily,
        Tradeskill,
    }

    /// <summary>
    /// Character layer between Dynel and <see cref="Player"/> / <see cref="NpcCharacter"/> (shared fields).
    /// </summary>
    public abstract class Character : Dynel
    {
        internal const int MaxXpLevel = 220;

        /// <summary>Default NPC family for invasion kills and alien XP.</summary>
        const int AlienNpcFamily = 220;

        /// <summary>Damage shares are split out of this so each killer's fraction survives integer math.</summary>
        const int AlienShareBasis = 10000;

        /// <summary>Gameplay.json xp.caps: per-grant XP caps in percent of the level bar.</summary>
        internal GameplayXpCaps XpCaps => Playfield?.GetService<GameplaySettings>()?.Xp.Caps ?? GameplayXpCaps.Default;

        protected Character(Identity identity)
            : base(identity)
        {
            Motor = new CharacterMotor(this);
            Motor.Jumped += OnJumped;
            Stats.StatChanged += OnStatChanged;
            // Requirement folds use Stats.Get. Unset is not 0, so a missing opponent count
            // reads as "in combat".
            Stats.Set(CharacterStat.NumberOfFightingOpponents, 0, StatDetail.Base);
            // Everyone's crit chance before gear and buffs. Runtime-only, so it is never stored; a monster template
            // that sets Critical Increase replaces it.
            Stats.Set(CharacterStat.CriticalIncrease, BaseCriticalIncrease, StatDetail.Base);
        }

        /// <summary>Critical Increase (crit chance, percent) every character starts with before gear and buffs.</summary>
        public const int BaseCriticalIncrease = 3;

        /// <summary>
        /// The body radius the client's range checks subtract: CharRadius * Scale / 100, Scale at least 1
        /// (Gamecode.dll 0x10044e56, recomputed on every appearance build and Scale change). NPCs get CharRadius from
        /// their MonsterData record. A character without one (players, an NPC whose MonsterData has no record) keeps
        /// the client's initial radius of 1.0, unscaled (the radius object starts at 1.0f, Gamecode.dll 0x10044912;
        /// live: the in-range indicator at Scale 90 matches 1.0, not 0.9).
        /// </summary>
        public override double GetCollisionRadius()
        {
            if (!Stats.TryGetValue(CharacterStat.CharRadius, out int charRadius) || StatCollection.IsUnset(charRadius))
                return DefaultCollisionRadius;

            int scale = Math.Max(1, Stats.GetOrZero(CharacterStat.Scale));
            return charRadius * (double)scale / 100.0;
        }

        /// <summary>LockSkill cooldowns by stat id. Only players persist them.</summary>
        public SkillLocks SkillLocks { get; } = new();

        /// <summary>
        /// Nano line cooldowns by nano strain (stat 75), from a cast nano's local cooldown (stat 254). Every nano of a
        /// locked strain is refused until the lock runs out. Only players persist them (characternanolinelocks).
        /// </summary>
        public SkillLocks NanoLineLocks { get; } = new();

        /// <summary>
        /// Locks <paramref name="nanoStrain"/> for <paramref name="durationSeconds"/>; zero or less clears it. A nano line
        /// cooldown is the nano's own: SkillLockModifier never scales it (only <see cref="LockSkill"/> does).
        /// </summary>
        public void LockNanoLine(int nanoStrain, int durationSeconds, DateTime nowUtc)
        {
            NanoLineLocks.Lock(nanoStrain, durationSeconds, nowUtc);
            if (this is Player player)
                Playfield?.GetService<InventoryFlushService>()?.NotifyDirty(player);
        }

        /// <summary>Locks <paramref name="statId"/>; returns the applied duration after SkillLockModifier.</summary>
        public int LockSkill(int statId, int durationSeconds, DateTime nowUtc)
        {
            int seconds = ScaleSkillLock(statId, durationSeconds);
            // Module API 1.6: a running lock cleared early ends here; one that runs out ends with its SpecialAvailable.
            DateTime clearedDueUtc = default;
            TimeSpan clearedLength = default;
            bool cleared = seconds <= 0 && this is Player
                && SkillLocks.TryGet(statId, out clearedDueUtc, out clearedLength) && clearedDueUtc > nowUtc;
            SkillLocks.Lock(statId, seconds, nowUtc);
            if (this is Player player)
            {
                Playfield?.GetService<InventoryFlushService>()?.NotifyDirty(player);
                // The client is told the scripted length and applies SkillLockModifier itself (ShowSkillLock).
                if (seconds > 0)
                    ModuleHooks.CooldownStarted(player, CooldownKind.SkillLock, statId, TimeSpan.FromSeconds(seconds),
                        ModuleCooldowns.SourceKind, ModuleCooldowns.SourceId, TimeSpan.FromSeconds(durationSeconds));
                else if (cleared)
                    ModuleHooks.CooldownEnded(player, CooldownKind.SkillLock, statId, clearedLength,
                        ModuleClock.At(clearedDueUtc), CooldownEndReason.Cleared, clientNotified: false);
            }
            return seconds;
        }

        /// <summary>
        /// SkillLockModifier is a percent of the lock duration. The client floors it at -50.
        /// Special-attack locks stay at the scripted duration.
        /// </summary>
        int ScaleSkillLock(int statId, int durationSeconds)
        {
            if (durationSeconds <= 0 || IgnoresSkillLockModifier(statId))
                return durationSeconds;

            int modifier = Stats.GetOrZero(CharacterStat.SkillLockModifier);
            if (modifier < -50)
                modifier = -50;

            return (int)((durationSeconds * (100L + modifier) + 50) / 100);
        }

        static bool IgnoresSkillLockModifier(int statId)
        {
            switch ((CharacterStat)statId)
            {
                case CharacterStat.Brawl:
                case CharacterStat.Dimach:
                case CharacterStat.SneakAttack:
                case CharacterStat.FastAttack:
                case CharacterStat.Burst:
                case CharacterStat.FlingShot:
                case CharacterStat.AimedShot:
                case CharacterStat.FullAuto:
                case CharacterStat.ShadowBreedTemplate:
                case CharacterStat.VisualFlags:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Client text 1000/222040796.</summary>
        /// <summary>Special attacks waiting to tell the client their skill lock ran out, by stat id.</summary>
        readonly Dictionary<int, DateTime> _specialsAvailableAt = new();

        /// <summary>Sends SpecialAvailable for <paramref name="statId"/> once <paramref name="atUtc"/> passes.</summary>
        public void ScheduleSpecialAvailable(int statId, DateTime atUtc) => _specialsAvailableAt[statId] = atUtc;

        /// <summary>
        /// Special attacks requested and not yet fired, in request order, at most one per special. They have their own
        /// queue, apart from the weapon bars: each fires on a tick when it can (in reach, and for a gun special not
        /// moving), and is dropped when its fight ends or moves to another target.
        /// </summary>
        // Request: the receive time of the message that asked for it, for the module action event it resolves with.
        readonly List<(CharacterStat Special, Identity Target, long Request)> _queuedSpecials = new();

        /// <summary>Queues <paramref name="special"/> against <paramref name="target"/>, replacing an earlier request for it.</summary>
        public void QueueSpecial(CharacterStat special, Identity target, long requestTimestamp = 0)
        {
            int replaced = _queuedSpecials.FindIndex(entry => entry.Special == special);
            if (replaced >= 0)
            {
                (CharacterStat _, Identity oldTarget, long oldRequest) = _queuedSpecials[replaced];
                _queuedSpecials.RemoveAt(replaced);
                if (this is Player player)
                    ModuleHooks.ActionResolved(player, PlayerActionKind.SpecialAttack, (int)special, PlayerActionOutcome.Cancelled,
                        target: oldTarget, detail: "replaced", requestTimestamp: oldRequest);
            }

            _queuedSpecials.Add((special, target, requestTimestamp));
        }

        public bool HasQueuedSpecial(CharacterStat special) => _queuedSpecials.Exists(entry => entry.Special == special);

        /// <summary>Drops every queued special, resolving each as Cancelled for the module action event.</summary>
        void DropQueuedSpecials(string detail)
        {
            if (_queuedSpecials.Count == 0)
                return;
            if (this is Player dropping)
                foreach ((CharacterStat special, Identity target, long request) in _queuedSpecials)
                    ModuleHooks.ActionResolved(dropping, PlayerActionKind.SpecialAttack, (int)special,
                        PlayerActionOutcome.Cancelled, target: target, detail: detail, requestTimestamp: request);
            _queuedSpecials.Clear();
        }

        /// <summary>Fires every queued special that can go now and drops those that never will.</summary>
        public void TickQueuedSpecials()
        {
            if (_queuedSpecials.Count == 0)
                return;
            if (IsDead || Playfield == null)
            {
                DropQueuedSpecials("attacker dead or gone");
                return;
            }

            foreach ((CharacterStat special, Identity target, long request) in _queuedSpecials.ToArray())
            {
                if (!_queuedSpecials.Contains((special, target, request)))
                    continue;

                Character? victim = Playfield.GetRequiredService<DynelRegistry>().TryGet(target, out Dynel? dynel)
                    ? dynel as Character
                    : null;
                // TryFire raises the module Resolved for what it decides; a gone target is decided here.
                SpecialAttacks.FireResult result = victim == null || victim.IsDead
                    ? SpecialAttacks.FireResult.Dropped
                    : SpecialAttacks.TryFire(this, victim, special, request);
                if ((victim == null || victim.IsDead) && this is Player player)
                    ModuleHooks.ActionResolved(player, PlayerActionKind.SpecialAttack, (int)special, PlayerActionOutcome.Failed,
                        ActionRefusal.Target, target: target, detail: "target gone", requestTimestamp: request);
                if (result != SpecialAttacks.FireResult.Waiting)
                    _queuedSpecials.Remove((special, target, request));
                if (Playfield == null)
                    return;
            }
        }

        /// <summary>
        /// TimedEffect (53014) stat bonuses, e.g. a tutoring device's +50 Computer Literacy for two minutes. Memory
        /// only: they go with the character through zone changes and are gone after a logout.
        /// </summary>
        readonly List<TimedStatEffect> _timedEffects = new();

        sealed record TimedStatEffect(int SourceId, CharacterStat Stat, int Amount, DateTime ExpiresUtc);

        /// <summary>
        /// Adds <paramref name="amount"/> to <paramref name="stat"/> until <paramref name="expiresUtc"/>. The same
        /// source on the same stat replaces its earlier effect instead of stacking.
        /// </summary>
        public void AddTimedEffect(int sourceId, CharacterStat stat, int amount, DateTime expiresUtc)
        {
            _timedEffects.RemoveAll(effect => effect.SourceId == sourceId && effect.Stat == stat);
            _timedEffects.Add(new TimedStatEffect(sourceId, stat, amount, expiresUtc));
            MarkRebaseDirty();
        }

        /// <summary>Rebase bonus layer: every running TimedEffect.</summary>
        protected void ApplyTimedEffectBonuses()
            => ApplyTimedEffectBonuses(Stats);

        protected void ApplyTimedEffectBonuses(StatCollection stats)
        {
            foreach (TimedStatEffect effect in _timedEffects)
                stats.AddBonus(effect.Stat, effect.Amount, dirty: true);
        }

        void TickTimedEffects(DateTime nowUtc)
        {
            if (_timedEffects.Count > 0 && _timedEffects.RemoveAll(effect => effect.ExpiresUtc <= nowUtc) > 0)
                MarkRebaseDirty();
        }

        void TickSpecialsAvailable(DateTime nowUtc)
        {
            TickModuleLockEnds(nowUtc);
            if (_specialsAvailableAt.Count == 0)
                return;

            List<int>? ready = null;
            foreach (KeyValuePair<int, DateTime> pair in _specialsAvailableAt)
            {
                if (pair.Value <= nowUtc)
                    (ready ??= []).Add(pair.Key);
            }

            if (ready == null)
                return;

            foreach (int statId in ready)
            {
                _specialsAvailableAt.Remove(statId, out DateTime dueUtc);
                if (this is Player player)
                {
                    SpecialAttacks.SendAvailable(player, statId);
                    // A lock cleared early already raised its module Ended (LockSkill); TryGet is false then.
                    if (SkillLocks.TryGet(statId, out _, out TimeSpan length))
                        ModuleHooks.CooldownEnded(player, CooldownKind.SkillLock, statId, length, ModuleClock.At(dueUtc),
                            CooldownEndReason.Expired, clientNotified: player.Session != null);
                }
            }
        }

        /// <summary>
        /// Locks the client gets no "available" message for (the nano recharge, nano line locks), set on a player, by
        /// due time: module API 1.6 CooldownEnded is raised from the tick that finds them run out. Null until one is set.
        /// </summary>
        List<(CooldownKind Kind, int Id, DateTime DueUtc, TimeSpan Length)>? _moduleLockEnds;

        /// <summary>Remembers a silent lock just set on a player so its module CooldownEnded fires when it runs out.</summary>
        public void TrackModuleLockEnd(CooldownKind kind, int id, DateTime dueUtc, TimeSpan length)
        {
            if (this is not Player)
                return;
            _moduleLockEnds ??= [];
            _moduleLockEnds.RemoveAll(entry => entry.Kind == kind && entry.Id == id);
            _moduleLockEnds.Add((kind, id, dueUtc, length));
        }

        /// <summary>A tracked silent lock cleared early: its module CooldownEnded is Cleared, now.</summary>
        void ClearModuleLockEnd(CooldownKind kind, int id)
        {
            if (_moduleLockEnds == null)
                return;
            for (int i = _moduleLockEnds.Count - 1; i >= 0; i--)
            {
                (CooldownKind entryKind, int entryId, DateTime dueUtc, TimeSpan length) = _moduleLockEnds[i];
                if (entryKind != kind || entryId != id)
                    continue;
                _moduleLockEnds.RemoveAt(i);
                ModuleHooks.CooldownEnded(this, kind, id, length, ModuleClock.At(dueUtc), CooldownEndReason.Cleared, clientNotified: false);
            }
        }

        void TickModuleLockEnds(DateTime nowUtc)
        {
            if (_moduleLockEnds is not { Count: > 0 })
                return;
            for (int i = _moduleLockEnds.Count - 1; i >= 0; i--)
            {
                (CooldownKind kind, int id, DateTime dueUtc, TimeSpan length) = _moduleLockEnds[i];
                if (dueUtc > nowUtc)
                    continue;
                _moduleLockEnds.RemoveAt(i);
                ModuleHooks.CooldownEnded(this, kind, id, length, ModuleClock.At(dueUtc), CooldownEndReason.Expired, clientNotified: false);
            }
        }

        /// <summary>
        /// Counts skill-lock refusals told to this character, so a caller can tell its action was already answered
        /// with the lock line and needs no generic failure text on top.
        /// </summary>
        public int SkillLockNotices { get; private set; }

        public void SendSkillLocked(int statId, TimeSpan remaining)
        {
            SkillLockNotices++;
            if (this is not Player player || player.Session == null)
                return;

            int totalSeconds = (int)Math.Ceiling(remaining.TotalSeconds);
            player.Session.Send(
                new ChatTextMessage
                {
                    Identity = Identity,
                    Text = string.Format(
                        CultureInfo.InvariantCulture,
                        "Unable to perform action, {0} skill is locked, able in {1:00}:{2:00}:{3:00}",
                        (CharacterStat)statId,
                        totalSeconds / 3600,
                        totalSeconds / 60 % 60,
                        totalSeconds % 60)
                });
        }

        /// <summary>
        /// Subscribe for delayed actions. Honor <see cref="TimedActionInterrupt.LeavePlayfield"/>
        /// always; honor <see cref="TimedActionInterrupt.Jump"/> unless the action survives jump.
        /// </summary>
        public event Action<Character, TimedActionInterrupt>? TimedActionsInterrupted;

        public void InterruptTimedActions(TimedActionInterrupt reason)
        {
            if (reason != TimedActionInterrupt.Movement)
                Playfield?.GetRequiredService<InventoryMoveService>().CancelPending(Identity.Instance);
            if (reason == TimedActionInterrupt.LeavePlayfield)
            {
                if (_fieldModifiers != null)
                {
                    _fieldModifiers = null;
                    MarkRebaseDirty();
                }
                Playfield?.GetService<ItemUseService>()?.CancelPending(Identity.Instance);
                DropQueuedSpecials("left playfield");
            }
            NanoRuntime.InterruptCast(this);
            TimedActionsInterrupted?.Invoke(this, reason);
        }

        void OnJumped()
            => InterruptTimedActions(TimedActionInterrupt.Jump);

        public CharacterMotor Motor { get; }

        public string? Name { get; set; }

        public Dictionary<WeaponSlot, CharacterWeapon> Weapons { get; } = new();

        readonly Dictionary<WeaponSlot, Action> _weaponAttackHandlers = new();
        readonly KillRewardResolver _killRewards = new();

        /// <summary>Teammates farther than this from the victim get no kill XP share. Server choice, not capture-backed.</summary>
        const double TeamShareRange = 100.0;

        /// <summary>MonsterScale sent for a character with no Scale stat: full size.</summary>
        const int DefaultMonsterScale = 100;

        private sealed record CompelledFight(NpcCharacter Controller, Buff Control, Player Opponent, Identity Previous);
        private CompelledFight? _compelled;

        internal bool CanCompel(NpcCharacter controller, Player teammate)
            => this is Player actor && !ReferenceEquals(actor, teammate) && actor.Session != null && teammate.Session != null
                && !actor.IsPersistenceQuarantined && !teammate.IsPersistenceQuarantined
                && Playfield != null && ReferenceEquals(controller.Playfield, Playfield) && ReferenceEquals(teammate.Playfield, Playfield)
                && controller.Pet == null && controller.Attackable && !controller.IsEvading && controller.IsInCombat
                && CombatRules.IsPvpEnabled(actor) && CombatRules.IsPvpEnabled(teammate)
                && CombatRules.CanAttack(controller, actor) && CombatRules.CanAttack(controller, teammate)
                && !CombatRestricted && !CombatRules.IsInRestrictedGas(actor)
                && PvpLevelRange.Allows(actor, teammate)
                && Playfield.GetService<TeamService>()?.AreTeammates(actor, teammate) == true;

        internal void CompelFight(NpcCharacter controller, Player opponent, Buff effect)
        {
            if (!CanCompel(controller, opponent) || !HasBuffFunction(FunctionType.MindControl)
                || !TryGetBuff(effect.Id, out var current) || !ReferenceEquals(current, effect) || effect.Source != controller.Identity)
                return;
            _compelled = new(controller, effect, opponent, FightingTarget);
            RefreshCompelledFight();
        }

        private bool StillCompelled(CompelledFight fight)
            => !fight.Control.IsExpired(DateTime.UtcNow) && TryGetBuff(fight.Control.Id, out var current)
                && ReferenceEquals(current, fight.Control) && CanCompel(fight.Controller, fight.Opponent);

        private void RefreshCompelledFight()
        {
            if (_compelled is not { } fight)
                return;
            if (StillCompelled(fight))
            {
                if (FightingTarget != fight.Opponent.Identity)
                    StartFighting(fight.Opponent.Identity, 0);
                return;
            }

            _compelled = null;
            if (TryGetBuff(fight.Control.Id, out var current) && ReferenceEquals(current, fight.Control))
                TryRemoveBuff(fight.Control.Id, BuffRemovalReason.Stripped, out _);
            if (FightingTarget != fight.Opponent.Identity)
                return;
            SetFightingTarget(Identity.None);
            Cell?.Announce(new StopFightMessage { Identity = Identity, Unknown1 = 1 });
            if (fight.Previous == fight.Controller.Identity && ReferenceEquals(fight.Controller.Playfield, Playfield)
                && Playfield != null && CombatRules.CanAttack(this, fight.Controller))
                StartFighting(fight.Previous, 0);
        }

        // Do not grant player-initiated attacks, pets, nanos or specials a team exception.
        private bool CanWeaponAttack(Character target)
            => _compelled is { } fight ? ReferenceEquals(fight.Opponent, target) && StillCompelled(fight)
                : CombatRules.CanAttack(this, target);

        /// <summary>Current auto-attack target; <see cref="Identity.None"/> when not fighting.</summary>
        public Identity FightingTarget { get; private set; } = Identity.None;

        /// <summary>Resolved character for <see cref="FightingTarget"/>, when they were on this playfield.</summary>
        Character? _opponent;

        /// <summary>Characters that currently have this character as <see cref="FightingTarget"/>.</summary>
        readonly HashSet<Character> _attackers = new();

        /// <summary>The pets this character has summoned.</summary>
        public Pets.OwnedPets OwnedPets { get; } = new();

        /// <summary>Characters currently fighting this one.</summary>
        internal IReadOnlyCollection<Character> Attackers => _attackers;

        bool _publishingOpponentCount;

        /// <summary>Raised once when the corpse swap completes (after <see cref="CorpseSwapDelayMilliseconds"/>).</summary>
        public event Action<Character>? Died;

        public const int CorpseSwapDelayMilliseconds = 2500;
        protected virtual int CorpseSpawnDelayMilliseconds => CorpseSwapDelayMilliseconds;

        const int DefaultNpcDeathAnimationKey = 0x1F7;
        const int DefaultPlayerDeathAnimationKey = 500;
        protected virtual int DeathAnimationKey => IsPlayer ? DefaultPlayerDeathAnimationKey : DefaultNpcDeathAnimationKey;
        protected virtual bool UsesPassiveRegen => true;

        bool _deathNotified;
        bool _corpseSwapPending;
        double _corpseSwapRemainingSeconds;
        double _healRegenElapsed;
        NpcHealthRegenerationRate? _lastNpcHealthRegenerationRate;
        double _nanoRegenElapsed;

        /// <summary>Prevents further action while an owned NPC death is being committed.</summary>
        protected bool DeathDeferred { get; set; }

        public bool IsDead => _deathNotified || DeathDeferred;

        internal WorldSpawnDamage[] CaptureSpawnDamage() => _killRewards.CaptureSpawnDamage();

        internal void RestoreSpawnDamage(WorldSpawnDamage[] damage) => _killRewards.RestoreSpawnDamage(damage);

        /// <summary>
        /// Idempotent death entry: death action + clear fight state immediately;
        /// corpse spawn and <see cref="Died"/> after <see cref="CorpseSwapDelayMilliseconds"/>.
        /// </summary>
        public virtual void OnDeath(Character? killer = null)
        {
            if (_deathNotified)
                return;

            _deathNotified = true;
            InterruptTimedActions(TimedActionInterrupt.LeavePlayfield);

            // An NPC's pets go with it; a player's stay (they follow the player again once revived).
            if (OwnedPets.Count > 0 && this is not Player)
                Playfield?.GetService<Pets.PetService>()?.DismissAll(this, "owner died");
            SetFightingTarget(Identity.None);
            NanoRuntime.ClearBuffsOnDeath(this);

            Cell?.Announce(
                new CharacterActionMessage
                {
                    Identity = Identity,
                    Action = CharacterActionType.Death,
                    Target = Identity.None,
                    Parameter1 = 0,
                    Parameter2 = DeathAnimationKey
                });

            _corpseSwapPending = true;
            _corpseSwapRemainingSeconds = CorpseSpawnDelayMilliseconds / 1000.0;

            List<int>? credited = AwardKillRewards();
            if (IsPlayer && IsInvader(killer))
                IncrementStat(CharacterStat.KilledByInvaders);
            RaiseModuleDeathEvents(killer, credited);
        }

        /// <summary>Pets never count as the invading character.</summary>
        static bool IsInvader(Character? killer)
            => killer is NpcCharacter { PetOwner: null } alien
                && (alien.Stats.GetOrZero(CharacterStat.NPCFamily) == AlienNpcFamily
                    || alien.MobTemplate?.Has(NpcFeature.Invader) == true);

        /// <summary>Adds one to a counter stat (saved and sent like any changed stat).</summary>
        void IncrementStat(CharacterStat stat)
        {
            int value = Stats.GetOrZero(stat);
            if (value < int.MaxValue)
                Stats.Set(stat, value + 1, StatDetail.Base, dirty: true);
        }

        /// <summary>
        /// External module death notifications. Without a loaded module the playfield has no
        /// <see cref="Modules.ZoneModuleEvents"/>, and with no subscriber no event is built.
        /// </summary>
        void RaiseModuleDeathEvents(Character? killer, List<int>? credited)
        {
            if (Playfield?.GetService<Modules.ZoneModuleEvents>() is not Modules.ZoneModuleEvents events)
                return;

            int playfieldId = Playfield!.Identity.Instance;
            if (IsPlayer)
            {
                if (events.PlayerDied.HasHandlers)
                    events.PlayerDied.Raise(new AORebirth.Modules.Events.PlayerDiedEvent
                    {
                        PlayfieldId = playfieldId,
                        PlayerInstance = Identity.Instance,
                        KillerInstance = killer?.Identity.Instance ?? 0,
                        KilledByPlayer = killer?.IsPlayer == true,
                        Timestamp = System.Diagnostics.Stopwatch.GetTimestamp()
                    });
                return;
            }

            if (this is NpcCharacter npc && events.NpcKilled.HasHandlers)
                events.NpcKilled.Raise(new AORebirth.Modules.Events.NpcKilledEvent
                {
                    PlayfieldId = playfieldId,
                    NpcInstance = Identity.Instance,
                    NpcHash = npc.MobTemplate?.Hash ?? string.Empty,
                    NpcName = Name ?? npc.MobTemplate?.Name ?? string.Empty,
                    NpcLevel = Stats.GetOrOne(CharacterStat.Level),
                    KillerInstance = killer?.Identity.Instance ?? 0,
                    CreditedPlayers = credited != null ? credited.ToArray() : Array.Empty<int>(),
                    Timestamp = System.Diagnostics.Stopwatch.GetTimestamp()
                });
        }

        /// <summary>
        /// A GM removal treated as a death by whatever spawned this character: <see cref="Died"/> fires, so hash spawn
        /// points schedule the respawn and content NPCs unbind, and the character leaves the world. Unlike a real death
        /// there is no death animation, corpse, loot, XP or kill credit. Players are never removed this way.
        /// </summary>
        public virtual void DespawnAsDeath()
        {
            if (_deathNotified || IsPlayer)
                return;

            _deathNotified = true;
            _corpseSwapPending = false;
            InterruptTimedActions(TimedActionInterrupt.LeavePlayfield);
            if (OwnedPets.Count > 0)
                Playfield?.GetService<Pets.PetService>()?.DismissAll(this, "owner despawned", charmTurnsOnOwner: false);
            SetFightingTarget(Identity.None);
            NanoRuntime.ClearBuffsOnDeath(this);
            ClearKillRewards();

            Died?.Invoke(this);
            RemoveFromWorldAfterDeath();
        }

        /// <summary>
        /// Clears death and restores health/nano so the character can live again.
        /// </summary>
        public virtual void Revive()
        {
            _deathNotified = false;
            _corpseSwapPending = false;
            _corpseSwapRemainingSeconds = 0;
            ClearNanoRecharge();

            int maxHealth = Stats.GetOrZero(CharacterStat.MaxHealth);
            Stats.Set(CharacterStat.Health, maxHealth > 0 ? maxHealth : 1, StatDetail.Base, dirty: true);

            int maxNano = Stats.GetOrZero(CharacterStat.MaxNanoEnergy);
            if (maxNano > 0)
                Stats.Set(CharacterStat.CurrentNano, maxNano, StatDetail.Base, dirty: true);

            Stats.Set(CharacterStat.DeadTimer, 0, StatDetail.Base, dirty: true);
            Stats.Set(CharacterStat.State, 0, StatDetail.Base, dirty: true);
            Stats.Set(CharacterStat.CurrentState, 0, StatDetail.Base, dirty: true);
            Stats.Set(CharacterStat.ActionCategory, 0, StatDetail.Base, dirty: true);
            Stats.Set(CharacterStat.SocialStatus, 0, StatDetail.Base, dirty: true);

            FlushDirtyStats();
        }

        /// <summary>
        /// Adds XP and levels from <c>Xp.json</c> NextLevelXp. One grant is capped at
        /// Gameplay.json xp.caps percent (killXp or quest) of the current level bar, after the research share.
        /// </summary>
        public void AwardXp(int amount, XpSource source)
        {
            bool shadowlands = PlayfieldEntryFlags.ExpansionPlayfield(Playfield?.MetaData) == 1;
            AwardProgression(new ProgressionReward(amount, source, Shadowlands: shadowlands));
        }

        internal void AwardProgression(ProgressionReward reward)
        {
            if (reward.Amount <= 0 || this is not Player player)
                return;
            if (player.SaveState.DeferExperience(() => AwardProgression(reward)))
                return;
            if (Playfield?.GetRequiredService<IGameData>() is not { } gameData)
                return;
            WorldKillXpPlan plan = player.PlanProgressionReward(reward, gameData, Playfield.GetService<GameplaySettings>());
            if (plan.Mutation.Qualities.Count != 0)
            {
                // A character checkpoint cannot save item qualities. Keep the original projection
                // durable until XP, research, perks and all worn pieces commit together.
                // The playfield owns a manager reference, not the root service collection.
                // Use the same delivery owner as queued team kills and reconnects.
                var armorDelivery = Playfield.GetRequiredService<PlayfieldManager>().WorldKillXp
                    ?? throw new InvalidOperationException("Leveling armor requires durable progression delivery.");
                armorDelivery.CommitArmorProgression(player, plan);
                return;
            }
            if (plan.Mutation.Research != null && Playfield.GetService<PlayfieldManager>()?.WorldKillXp is { } delivery)
            {
                delivery.QueueDirectProgression(player, Playfield, plan);
                return;
            }
            player.PublishWorldKillXp(plan);
            player.SaveState.MarkDirty();
        }

        internal static int CapXpGrant(int amount, double capPercent, int bar)
            => bar > 0 ? (int)Math.Min(amount, GameplayXpCaps.Of(capPercent, bar)) : amount;

        // Live, after the UnsavedXP and XP stats (capture 2026-10-27T16:10:51Z). The client reads the XP delta itself.
        internal void SendRegularXpFeedback(int sideBonus, int recouped, int pool)
        {
            if (sideBonus > 0)
                ClientFeedback.SendFormatted(this, ClientFeedback.SideXpBonus, sideBonus);
            if (recouped > 0)
                ClientFeedback.SendFormatted(this, ClientFeedback.DeathXpRecouped, recouped, Math.Max(0, pool));
        }

        /// <summary>
        /// Daily reward XP (item Hit [XP, percent, 0, 0]): <paramref name="percent"/> of the current level's bar, awarded
        /// uncapped; what passes the next level carries into it.
        /// </summary>
        public void AwardLevelPercentXp(int percent)
        {
            AwardProgression(new ProgressionReward(percent, XpSource.Daily, ProgressionRewardUnit.LevelPercent,
                Shadowlands: PlayfieldEntryFlags.ExpansionPlayfield(Playfield?.MetaData) == 1));
        }

        /// <summary>
        /// GM/admin level set: snaps XP to the start of <paramref name="level"/> and syncs
        /// LastXP/NextXP, title level, and IP for the level delta.
        /// </summary>
        /// <returns>False if level is out of range or XP table data is missing.</returns>
        public bool TrySetLevel(int level)
        {
            if (!IsPlayer || level < 1 || level > MaxXpLevel)
                return false;

            IGameData? gameData = Playfield?.GetRequiredService<IGameData>();
            if (gameData == null || !gameData.TryGetXpLevel(level, out XpLevelEntry entry))
                return false;

            if (this is Player pending && pending.SaveState.DeferExperience(() => TrySetLevel(level)))
                return true;

            int levelBefore = Stats.GetOrOne(CharacterStat.Level);

            int xpFloor = level >= 200 && gameData.TryGetXpLevel(200, out var boundary) ? boundary.FloorXp : entry.FloorXp;
            Stats.Set(CharacterStat.XP, xpFloor, StatDetail.Base, dirty: true);
            Stats.Set(CharacterStat.Level, level, StatDetail.Base, dirty: true);
            if (level >= 200)
            {
                int skFloor = gameData.Progression.ShadowFloor(level);
                Stats.Set(CharacterStat.SK, skFloor, StatDetail.Base, dirty: true);
                Stats.Set(CharacterStat.SavedSk, skFloor, StatDetail.Base);
            }
            var bar = new Dictionary<CharacterStat, int>();
            ProgressionAwardCalculator.SetBar(bar, gameData, level,
                (Stats.GetOrZero(CharacterStat.Expansion) & Player.ShadowlandsExpansionBit) != 0);
            foreach (var pair in bar)
                Stats.Set(pair.Key, pair.Value, StatDetail.Base, dirty: true);

            if (level > levelBefore)
            {
                ApplyLevelUp(gameData, levelBefore, level, lastGain: 0);
                return true;
            }

            if (level < levelBefore)
            {
                Stats.Set(CharacterStat.TitleLevel, TitleLevelFor(level), StatDetail.Base, dirty: true);

                ShiftLevelIpBonus(levelBefore, level);

                ApplyLevelVitals();
            }

            FlushDirtyStats();
            return true;
        }

        /// <summary>
        /// GM/admin alien level set: AlienXP snaps to the start of <paramref name="alienLevel"/> (0 progress)
        /// and AlienNextXP to the AlienXp.json step out of it; 0 at the top level.
        /// </summary>
        /// <returns>False if the level is outside 0..the last AlienXp.json row, or the table is missing.</returns>
        public bool TrySetAlienLevel(int alienLevel)
        {
            if (!IsPlayer || alienLevel < 0)
                return false;

            IGameData? gameData = Playfield?.GetRequiredService<IGameData>();
            if (gameData == null || gameData.AlienXpLevelCount == 0)
                return false;
            if (alienLevel > 0 && !gameData.TryGetAlienXpLevel(alienLevel, out _))
                return false;

            if (this is Player pending && pending.SaveState.DeferExperience(() => TrySetAlienLevel(alienLevel)))
                return true;

            int next = gameData.TryGetAlienXpLevel(alienLevel + 1, out AlienXpLevelEntry step) && step.NextLevelXp > 0
                ? step.NextLevelXp
                : 0;

            int alienBefore = Stats.GetOrZero(CharacterStat.AlienLevel);
            Stats.Set(CharacterStat.AlienLevel, alienLevel, StatDetail.Base, dirty: true);
            Stats.Set(CharacterStat.AlienXP, 0, StatDetail.Base, dirty: true);
            Stats.Set(CharacterStat.AlienNextXP, next, StatDetail.Base, dirty: true);
            GrantResetPoints(alienBefore, alienLevel, alien: true);
            FlushDirtyStats();
            return true;
        }

        /// <summary>
        /// Adds the IP Reset Points (RP) of every milestone crossed on the way from <paramref name="before"/> up to
        /// <paramref name="after"/> (Gameplay.json ipResetPoints): title levels (<see cref="TitleLevelFor"/>), or alien
        /// levels for <paramref name="alien"/>. Going down grants and removes nothing.
        /// </summary>
        void GrantResetPoints(int before, int after, bool alien)
        {
            if (!IsPlayer || after <= before)
                return;

            int points = ResetPointsBetween(Playfield?.GetService<GameplaySettings>()?.IpResetPoints, before, after, alien);
            if (points <= 0)
                return;

            int current = Math.Max(0, Stats.GetOrZero(CharacterStat.RP, StatDetail.Base));
            Stats.Set(CharacterStat.RP, current + points, StatDetail.Base, dirty: true);
        }

        internal static int ResetPointsBetween(GameplayResetPoints? table, int before, int after, bool alien)
            => table == null || after <= before
                ? 0 : GameplayResetPoints.Between(alien ? table.AlienLevels : table.TitleLevels, before, after);

        void ApplyLevelUp(IGameData gameData, int levelBefore, int levelAfter, int lastGain)
        {
            Stats.Set(CharacterStat.TitleLevel, TitleLevelFor(levelAfter), StatDetail.Base, dirty: true);

            ShiftLevelIpBonus(levelBefore, levelAfter);
            GrantResetPoints(TitleLevelFor(levelBefore), TitleLevelFor(levelAfter), alien: false);

            // Worn leveling armor takes the new level before the rebase, so the refilled health counts its bonus.
            if (this is Player wearer)
                Playfield?.GetService<InventoryMoveService>()?.RescaleLevelingArmor(wearer);

            ApplyLevelVitals();

            // Official live capture 2026-10-07 sends NewLevel before the XP stat update.
            if (this is Player player && player.Session != null)
            {
                for (int gained = levelBefore + 1; gained <= levelAfter; gained++)
                    player.Session.Send(BuildProgressionLevelMessage(gameData, gained, lastGain));
            }

            // Alien XP held full by the old level's cap takes the alien levels the new level allows (after NewLevel, as
            // its stats flush).
            if (IsPlayer && levelAfter > levelBefore)
                SettleAlienXp(gameData, Stats.GetOrZero(CharacterStat.AlienXP));

            FlushDirtyStats();
        }

        internal void ApplyLevelVitals()
        {
            Rebase();
            int maxHealth = Stats.GetOrZero(CharacterStat.MaxHealth);
            if (maxHealth > 0)
                Stats.Set(CharacterStat.Health, maxHealth, StatDetail.Base, dirty: true);

            int maxNano = Stats.GetOrZero(CharacterStat.MaxNanoEnergy);
            if (maxNano > 0)
                Stats.Set(CharacterStat.CurrentNano, maxNano, StatDetail.Base, dirty: true);
        }

        internal N3Message BuildProgressionLevelMessage(
            IGameData gameData, int level, int lastGain, int? experience = null, int? availableIp = null)
        {
            // Reaching 200 is the last ordinary level. Advancements from 200 onward use ShadowLevelIIR.
            if (level <= 200)
                return BuildNewLevelMessage(gameData, level, lastGain, experience, availableIp);
            gameData.TryGetXpLevel(level, out XpLevelEntry entry);
            int title = TitleLevelFor(level);
            return new ShadowLevelMessage
            {
                Identity = Identity, Level = level, Ip = Math.Max(0, availableIp ?? AvailableIp),
                Sk = experience ?? Stats.GetOrZero(CharacterStat.SK), LastLevelSk = gameData.Progression.ShadowFloor(level),
                NextLevelSk = level >= MaxXpLevel ? 0 : checked(gameData.Progression.ShadowFloor(level) + (entry?.NextLevelXp ?? 0)),
                XpKillRange = entry?.XpKillRange ?? 0, LastSk = lastGain,
                TitleLevel = title > TitleLevelFor(level - 1) ? title : 0
            };
        }

        internal static int ProgressionLevelGain(N3Message message) => message switch
        {
            NewLevelMessage ordinary => ordinary.LastXp,
            ShadowLevelMessage shadow => shadow.LastSk,
            _ => throw new InvalidOperationException("Unsupported progression level message.")
        };

        internal NewLevelMessage BuildNewLevelMessage(
            IGameData gameData, int level, int lastGain, int? experience = null, int? availableIp = null)
        {
            int lastSaveXp = 0;
            int nextLevelXp = 0;
            if (gameData.TryGetXpLevel(level, out XpLevelEntry current))
            {
                lastSaveXp = level >= 200 ? 0 : current.FloorXp;
                nextLevelXp = level >= MaxXpLevel || (level >= 200 && (Stats.GetOrZero(CharacterStat.Expansion) & Player.ShadowlandsExpansionBit) == 0)
                    ? 0 : level >= 200 ? current.NextLevelXp
                    : current.NextLevelXp > 0 ? current.FloorXp + current.NextLevelXp : 0;
            }

            return new NewLevelMessage
            {
                Identity = Identity,
                Unknown = 0,
                Level = level,
                Ip = Math.Max(0, availableIp ?? AvailableIp),
                Xp = experience ?? Stats.GetOrZero(CharacterStat.XP),
                LastSaveXp = lastSaveXp,
                NextLevelXp = nextLevelXp,
                Unknown1 = 0,
                Unknown2 = 4,
                LastXp = lastGain
            };
        }

        internal static int TitleLevelFor(int level)
        {
            if (level >= 205)
                return 7;
            if (level >= 190)
                return 6;
            if (level >= 150)
                return 5;
            if (level >= 100)
                return 4;
            if (level >= 50)
                return 3;
            if (level >= 15)
                return 2;
            return 1;
        }

        /// <summary>Lifetime IP earned at <paramref name="level"/> (legacy <c>StatIp</c> brackets).</summary>
        /// <summary>
        /// IP left to spend: the IP stat (extra IP from items as base, the IP the level grants as bonus) minus the
        /// IP already spent (<see cref="CharacterStat.UsedIP"/>).
        /// </summary>
        public int AvailableIp => Stats.GetOrZero(CharacterStat.IP) - Stats.GetOrZero(CharacterStat.UsedIP);

        /// <summary>Adds the IP the character's level grants to the IP bonus (bonuses are rebuilt on rebase).</summary>
        protected void ApplyLevelIpBonus()
            => Stats.AddBonus(CharacterStat.IP, TotalIpEarnedAtLevel(Stats.GetOrOne(CharacterStat.Level)));

        /// <summary>A level change moves the level's share of the IP bonus and resends the IP left to spend.</summary>
        void ShiftLevelIpBonus(int levelBefore, int levelAfter)
        {
            Stats.AddBonus(CharacterStat.IP, TotalIpEarnedAtLevel(levelAfter) - TotalIpEarnedAtLevel(levelBefore));
            Stats.MarkDirty(CharacterStat.IP);
        }

        internal static int TotalIpEarnedAtLevel(int level)
        {
            if (level < 1)
                return 0;

            int earned = 0;
            int remaining = level;
            if (remaining > 204)
            {
                earned += (remaining - 204) * 600000;
                remaining = 204;
            }

            if (remaining > 189)
            {
                earned += (remaining - 189) * 150000;
                remaining = 189;
            }

            if (remaining > 149)
            {
                earned += (remaining - 149) * 80000;
                remaining = 149;
            }

            if (remaining > 99)
            {
                earned += (remaining - 99) * 40000;
                remaining = 99;
            }

            if (remaining > 49)
            {
                earned += (remaining - 49) * 20000;
                remaining = 49;
            }

            if (remaining > 14)
            {
                earned += (remaining - 14) * 10000;
                remaining = 14;
            }

            return earned + 1500 + (remaining - 1) * 4000;
        }

        /// <summary>Returns the players present with kill credit, or null when there were none.</summary>
        List<int>? AwardKillRewards()
        {
            Playfield? playfield = Playfield;
            if (playfield == null)
                return null;

            List<int> present = CollectPresentQualifiers(playfield);
            if (present.Count == 0)
                return null;

            // A failed assigned-death write leaves the actor recoverable on reload.
            // Do not publish progression or spoils for an uncommitted death.
            bool assigned = playfield is QuestDungeonPlayfield { Layout.Assignment: not null, TokenProgress: not null };
            if (assigned)
            {
                AdvanceKillQuests(playfield, present);
                if (((QuestDungeonPlayfield)playfield).TokenProgress!.RequiresReconstruction)
                    return null;
            }

            if (!IsPlayer && this is not NpcCharacter { WorldKillXpCaptured: true })
            {
                if (playfield.GetService<PlayfieldManager>()?.WorldKillXp?.TryCaptureProgressionKill(this, playfield) != true)
                    CaptureKillXpAttribution(playfield, freezeProgression: false).AwardOrdinary();
            }
            AwardPvpTitle(present);
            if (!assigned)
                AdvanceKillQuests(playfield, present);
            return present;
        }

        /// <summary>
        /// Kill quests advance for everyone with kill credit and their nearby teammates, the same players
        /// who share the XP, regardless of level eligibility.
        /// </summary>
        void AdvanceKillQuests(Playfield playfield, IReadOnlyList<int> present)
        {
            if (this is not NpcCharacter npc || playfield.GetService<Quests.QuestService>() is not Quests.QuestService quests)
                return;

            List<Player> players = CollectKillQuestPlayers(playfield, present);
            if (players.Count > 0)
                quests.OnNpcKilled(npc, players, npc.FrozenWorldKillCredits);
        }

        internal IReadOnlyList<Player> CollectKillQuestPlayers(Playfield playfield)
            => CollectKillQuestPlayers(playfield, CollectPresentQualifiers(playfield));

        internal bool HasKillXpCandidate(Playfield playfield, Func<Player, bool> matches)
        {
            if (IsPlayer)
                return false;
            DynelRegistry registry = playfield.GetRequiredService<DynelRegistry>();
            foreach (int instance in CollectPresentDamagers(registry))
            {
                if (!_killRewards.TryGetIdentity(instance, out Identity identity)
                    || !registry.TryGet(identity, out Dynel? dynel) || dynel is not Character killer)
                    continue;
                if (CollectNearbyTeamMembers(playfield, registry, killer).OfType<Player>().Any(matches))
                    return true;
            }
            return false;
        }

        internal KillXpAttribution CaptureKillXpAttribution(Playfield playfield, bool freezeProgression = true)
        {
            IGameData gameData = playfield.GetRequiredService<IGameData>();
            GameplaySettings? gameplay = playfield.GetService<GameplaySettings>();
            GameplayXp xpRules = gameplay?.Xp ?? new GameplayXp();
            bool shadowlands = PlayfieldEntryFlags.ExpansionPlayfield(playfield.MetaData) == 1;
            int victimLevel = Stats.GetOrOne(CharacterStat.Level);
            if (IsPlayer || CollectPresentQualifiers(playfield).Count == 0
                || this is NpcCharacter { SpawnHash: { } hash }
                    && playfield is QuestDungeonPlayfield dungeon
                    && dungeon.Layout.PopulationProfile?.Voyage?.NoKillExperience is { IsDefaultOrEmpty: false } excluded
                    && excluded.Contains(hash))
                return new KillXpAttribution(victimLevel, [], [], [], null, gameData, gameplay, xpRules, shadowlands, freezeProgression);

            int family = Stats.Get(CharacterStat.NPCFamily);
            long pool = 0;
            if (!(this is NpcCharacter victim && victim.MobTemplate?.Has(NpcFeature.NoKillExperience) == true)
                && !GivesNoKillXp(playfield.GetService<NoKillXpFamilyCatalog>(), xpRules, family))
            {
                // The player progression table ends at the shadowlevel cap. Keep its final
                // kill component for higher NPCs without capping the level used for sharing.
                if (gameData.TryGetXpLevel(victimLevel, out XpLevelEntry extract)
                    || (gameData.Progression.ShadowKnowledge is { MaximumLevel: var cap }
                        && victimLevel > cap && gameData.TryGetXpLevel(cap, out extract)))
                    pool = Math.Max(0, extract.KillAward);
                pool += Math.Max(0, Stats.GetOrZero(CharacterStat.XP));
            }
            DynelRegistry registry = playfield.GetRequiredService<DynelRegistry>();
            List<int> damagers = CollectPresentDamagers(registry);
            KillXpGroup[] regular = pool > 0 ? Groups((int)Math.Min(pool, int.MaxValue), allowRaids: false) : [];
            KillXpGroup[] alien = family == AlienNpcFamily || this is NpcCharacter { PetOwner: null } invader
                && invader.MobTemplate?.Has(NpcFeature.Invader) == true ? Groups(AlienShareBasis, allowRaids: true) : [];
            FactionKillPolicy? faction = FactionPolicy(playfield, gameData);
            KillXpGroup[] factionGroups = faction == null ? [] : Groups(AlienShareBasis, faction.AllowRaids);
            return new KillXpAttribution(victimLevel, regular, alien, factionGroups, faction,
                gameData, gameplay, xpRules, shadowlands, freezeProgression);

            KillXpGroup[] Groups(int total, bool allowRaids)
            {
                var groups = new List<KillXpGroup>();
                foreach (GroupShare share in _killRewards.DivideByGroup(total, damagers, instance => AwardGroupOf(instance, playfield, registry)))
                {
                    if (share.Amount <= 0 || !_killRewards.TryGetIdentity(share.LeadInstance, out Identity identity)
                        || !registry.TryGet(identity, out Dynel? dynel) || dynel is not Player killer)
                        continue;
                    if (!allowRaids && playfield.GetService<TeamService>()?.GetTeam(killer) is { IsRaid: true })
                        continue;
                    groups.Add(new KillXpGroup(share.Amount, CollectNearbyTeamMembers(playfield, registry, killer).OfType<Player>().ToArray()));
                }
                return groups.ToArray();
            }
        }

        internal bool HasFactionKillReward(Playfield playfield)
            => FactionPolicy(playfield, playfield.GetRequiredService<IGameData>()) != null;

        FactionKillPolicy? FactionPolicy(Playfield playfield, IGameData data)
            => this is NpcCharacter { Pet: null } npc ? data.Factions.Find(npc.MobTemplate?.Hash,
                Stats.GetOrOne(CharacterStat.Level), Stats.GetOrZero(CharacterStat.MonsterData),
                PlayfieldEntryFlags.ExpansionPlayfield(playfield.MetaData)) : null;

        private List<Player> CollectKillQuestPlayers(Playfield playfield, IReadOnlyList<int> present)
        {
            DynelRegistry registry = playfield.GetRequiredService<DynelRegistry>();
            var players = new List<Player>();
            var seen = new HashSet<int>();
            for (int i = 0; i < present.Count; i++)
            {
                if (!_killRewards.TryGetIdentity(present[i], out Identity identity)
                    || !registry.TryGet(identity, out Dynel? dynel) || dynel is not Character killer)
                    continue;

                foreach (Character member in CollectNearbyTeamMembers(playfield, registry, killer))
                {
                    if (member is Player player && seen.Add(player.Identity.Instance))
                        players.Add(player);
                }
            }

            return players;
        }

        /// <summary>
        /// Living players on this playfield with any recorded damage. No contribution test here: XP pools a team's damage
        /// first (<see cref="KillRewardResolver.DivideByGroup"/>), so two teammates at 15% each still count as 30%.
        /// </summary>
        List<int> CollectPresentDamagers(DynelRegistry registry)
        {
            List<int> damagers = _killRewards.GetDamagerInstances();
            var present = new List<int>(damagers.Count);
            for (int i = 0; i < damagers.Count; i++)
            {
                if (!_killRewards.TryGetIdentity(damagers[i], out Identity identity)
                    || !registry.TryGet(identity, out Dynel? dynel) || dynel is not Character killer)
                    continue;
                if (!killer.IsPlayer || killer.IsDead || ReferenceEquals(killer, this))
                    continue;

                present.Add(damagers[i]);
            }

            return present;
        }

        /// <summary>XP award group: the player's team, or the player alone. Team keys sit above every player instance.</summary>
        static long AwardGroupOf(int instance, Playfield playfield, DynelRegistry registry)
        {
            if (registry.TryGet(new Identity { Type = IdentityType.CanbeAffected, Instance = instance }, out Dynel? dynel)
                && dynel is Player player
                && playfield.GetService<TeamService>()?.GetTeam(player) is TeamSnapshot team)
                return (1L << 32) | (uint)team.TeamId;

            return instance;
        }

        List<int> CollectPresentQualifiers(Playfield playfield)
        {
            var present = new List<int>();
            List<int> qualifying = _killRewards.GetQualifyingPlayerInstances();
            if (qualifying.Count == 0)
                return present;

            DynelRegistry registry = playfield.GetRequiredService<DynelRegistry>();
            for (int i = 0; i < qualifying.Count; i++)
            {
                int instance = qualifying[i];
                if (!_killRewards.TryGetIdentity(instance, out Identity identity))
                    continue;
                if (!registry.TryGet(identity, out Dynel? dynel) || dynel is not Character killer)
                    continue;
                if (!killer.IsPlayer || killer.IsDead || ReferenceEquals(killer, this))
                    continue;

                present.Add(instance);
            }

            return present;
        }

        /// <summary>
        /// Whether an NPC of <paramref name="npcFamily"/> (the raw stat) gives no regular kill XP: the Xp.json list when
        /// the zone has the catalog, else Gameplay.json's. An unset NPCFamily is not family 0.
        /// </summary>
        public static bool GivesNoKillXp(NoKillXpFamilyCatalog? catalog, GameplayXp xpRules, int npcFamily)
        {
            if (StatCollection.IsUnset(npcFamily))
                return false;
            return catalog != null ? catalog.GivesNoKillXp(npcFamily) : xpRules.GivesNoKillXp(npcFamily);
        }

        internal readonly record struct KillXpGroup(int Share, Player[] Nearby);

        internal sealed record KillXpAwardPlan(Player Player, WorldKillXpGrant[] Grants, WorldKillXpPlan Plan);

        internal sealed record KillXpEvaluation(KillXpAwardPlan[] Awards, Player[] TeamTooHigh)
        {
            internal void PublishFeedback()
            {
                foreach (Player player in TeamTooHigh)
                    ClientFeedback.Send(player, ClientFeedback.TeammateTooHighForXp);
            }
        }

        /// <summary>Damage shares and nearby team members at the lethal event, before level-dependent eligibility.</summary>
        internal sealed class KillXpAttribution(
            int victimLevel, IReadOnlyList<KillXpGroup> regular, IReadOnlyList<KillXpGroup> alien,
            IReadOnlyList<KillXpGroup> factionGroups, FactionKillPolicy? faction, IGameData gameData,
            GameplaySettings? gameplay, GameplayXp xpRules, bool shadowlands, bool freezeProgression)
        {
            private readonly Dictionary<Player, WorldKillXpInputs>? _inputs = freezeProgression
                ? Members(regular, alien, factionGroups).ToDictionary(player => player, player => player.CaptureWorldKillXpInputs())
                : null;

            internal Player[] Players { get; } = Members(regular, alien, factionGroups);

            private static Player[] Members(IReadOnlyList<KillXpGroup> regularGroups, IReadOnlyList<KillXpGroup> alienGroups,
                IReadOnlyList<KillXpGroup> factionAwards)
                => regularGroups.Concat(alienGroups).Concat(factionAwards).SelectMany(group => group.Nearby).Distinct().ToArray();

            internal void AwardOrdinary()
            {
                var tooLow = new HashSet<Player>();
                ShareRegular((recipient, amount) => recipient.AwardProgression(new ProgressionReward(amount, XpSource.Kill,
                    Shadowlands: shadowlands, Grey: IsGreyFor(LevelOf(recipient), victimLevel, gameData))), LevelOf, player =>
                {
                    if (tooLow.Add(player))
                        ClientFeedback.Send(player, ClientFeedback.TeammateTooHighForXp);
                });
                ShareAlien(static (recipient, amount) => recipient.AwardAlienKillXp(amount), LevelOf);
                if (faction != null)
                    foreach (Player recipient in factionGroups.SelectMany(group => group.Nearby).Distinct())
                        recipient.AwardFaction(faction, gameData, gameplay);

                static int LevelOf(Player player) => player.Stats.GetOrOne(CharacterStat.Level);
            }

            internal KillXpEvaluation Plan(Func<Player, WorldKillXpPlan?> predecessor)
            {
                Dictionary<Player, WorldKillXpInputs> inputs = _inputs
                    ?? throw new InvalidOperationException("Kill-time progression was not captured.");
                var prior = Players.ToDictionary(player => player, predecessor);
                var grants = new Dictionary<Player, List<WorldKillXpGrant>>();
                var before = new Dictionary<Player, (int Level, int XpModifier)>();
                var after = new Dictionary<Player, (int Level, int XpModifier)>();
                var tooLow = new HashSet<Player>();
                ShareRegular((player, amount) =>
                {
                    int earned = ApplyXpRateModifier(ApplyXpModifier(amount, Before(player).XpModifier), xpRules.RateMultiplier(shadowlands));
                    if (earned > 0)
                        Add(player, new WorldKillXpGrant(false, earned, ApplySideXpBonus(earned, xpRules.SideBonusPercent),
                            xpRules.Caps.KillXp, false, shadowlands, IsGreyFor(Before(player).Level, victimLevel, gameData)));
                }, player => Before(player).Level, player => tooLow.Add(player));
                ShareAlien((player, amount) =>
                {
                    int adjusted = ApplyXpModifier(amount, AfterRegular(player).XpModifier);
                    Add(player, new WorldKillXpGrant(true, 0, adjusted, xpRules.Caps.KillXp, true));
                }, player => AfterRegular(player).Level);

                var factionRecipients = factionGroups.SelectMany(group => group.Nearby).ToHashSet();
                foreach (Player player in factionRecipients)
                    grants.TryAdd(player, []);

                var awards = new KillXpAwardPlan[grants.Count];
                int index = 0;
                foreach (var pair in grants)
                {
                    WorldKillXpGrant[] frozenGrants = pair.Value.ToArray();
                    WorldKillXpPlan plan = pair.Key.PlanWorldKillXp(frozenGrants, gameData, gameplay,
                        prior[pair.Key], inputs[pair.Key], factionRecipients.Contains(pair.Key) ? faction : null);
                    awards[index++] = new KillXpAwardPlan(pair.Key, frozenGrants, plan);
                }
                return new KillXpEvaluation(awards, tooLow.ToArray());

                (int Level, int XpModifier) Before(Player player)
                {
                    if (before.TryGetValue(player, out var result))
                        return result;
                    result = player.PreviewWorldKillProgression([], gameData, gameplay, prior[player], inputs[player]);
                    before.Add(player, result);
                    return result;
                }

                (int Level, int XpModifier) AfterRegular(Player player)
                {
                    if (after.TryGetValue(player, out var result))
                        return result;
                    // The ordinary path applies regular XP before resolving alien eligibility and shares.
                    result = grants.TryGetValue(player, out var regularGrants)
                        ? player.PreviewWorldKillProgression(regularGrants, gameData, gameplay, prior[player], inputs[player])
                        : Before(player);
                    after.Add(player, result);
                    return result;
                }

                void Add(Player player, WorldKillXpGrant grant)
                {
                    if (!grants.TryGetValue(player, out var awards))
                        grants.Add(player, awards = []);
                    awards.Add(grant);
                }
            }

            private void ShareRegular(Action<Player, int> award, Func<Player, int> levelOf, Action<Player> tooLow)
            {
                foreach (KillXpGroup group in regular)
                {
                    IReadOnlyList<Player> recipients = Eligible(group.Nearby, levelOf, tooLow);
                    if (recipients.Count == 0)
                        continue;

                    int each = (int)Math.Min(group.Share * xpRules.MemberPercent(recipients.Count) / 100, int.MaxValue);
                    foreach (Player recipient in recipients)
                    {
                        int level = levelOf(recipient);
                        if (IsGreyFor(level, victimLevel, gameData))
                            award(recipient, 1);
                        else if (each > 0)
                            award(recipient, ScaleForLevelDifference(each, victimLevel, level, xpRules.KillPercentPerLevelDifference));
                    }
                }
            }

            private void ShareAlien(Action<Player, int> award, Func<Player, int> levelOf)
            {
                foreach (KillXpGroup group in alien)
                {
                    IReadOnlyList<Player> recipients = Eligible(group.Nearby, levelOf);
                    foreach (Player recipient in recipients)
                    {
                        int level = levelOf(recipient);
                        if (IsGreyFor(level, victimLevel, gameData))
                            continue;

                        long solo = SoloAlienXp(level, victimLevel);
                        long amount = (long)(solo * group.Share / AlienShareBasis * xpRules.MemberPercent(recipients.Count) / 100);
                        amount = Math.Max(amount, xpRules.AlienMinimumXp);
                        if (amount > 0)
                            award(recipient, (int)Math.Min(amount, int.MaxValue));
                    }
                }
            }

            private static IReadOnlyList<Player> Eligible(Player[] nearby, Func<Player, int> levelOf, Action<Player>? tooLow = null)
            {
                if (nearby.Length < 2)
                    return nearby;

                int highest = nearby.Max(levelOf);
                var eligible = new List<Player>(nearby.Length);
                foreach (Player member in nearby)
                {
                    if (TeamLevelEligibility.Current.IsTooLowForMember(highest, levelOf(member)))
                        tooLow?.Invoke(member);
                    else
                        eligible.Add(member);
                }
                return eligible;
            }
        }

        /// <summary>
        /// Relative kill XP: each level the victim is above (or below) the recipient adds (or removes)
        /// <paramref name="percentPerLevel"/> percent of the award (Gameplay.json xp.killPercentPerLevelDifference).
        /// The add-XP modifier is applied afterwards in <see cref="AwardXp"/>. Never below 1.
        /// </summary>
        static int ScaleForLevelDifference(int amount, int victimLevel, int recipientLevel, double percentPerLevel)
        {
            double factor = 1 + percentPerLevel / 100 * (victimLevel - recipientLevel);
            return Math.Max(1, (int)Math.Round(amount * factor, MidpointRounding.AwayFromZero));
        }

        /// <summary>
        /// Grey for <paramref name="recipient"/>: the victim is more than the level delta (XPKillRange) of the recipient's
        /// Xp.json row below them. The XP table decides, not the character's own XPKillRange stat.
        /// </summary>
        internal static bool IsGreyFor(int level, int victimLevel, IGameData gameData)
        {
            int range = gameData.TryGetXpLevel(level, out XpLevelEntry entry) ? entry.XpKillRange : 0;
            return range > 0 && victimLevel < level - range;
        }

        /// <summary>Killer first, then living teammates on this playfield within <see cref="TeamShareRange"/> of the victim.</summary>
        List<Character> CollectNearbyTeamMembers(Playfield playfield, DynelRegistry registry, Character killer)
        {
            var recipients = new List<Character> { killer };
            TeamSnapshot? team = killer is Player player ? playfield.GetService<TeamService>()?.GetTeam(player) : null;
            if (team == null)
                return recipients;

            for (int i = 0; i < team.MemberIds.Count; i++)
            {
                int memberId = team.MemberIds[i];
                if (memberId == killer.Identity.Instance)
                    continue;
                if (!registry.TryGet(new Identity { Type = IdentityType.CanbeAffected, Instance = memberId }, out Dynel? dynel)
                    || dynel is not Player mate || mate.IsDead)
                    continue;
                if (Distance3D(mate) > TeamShareRange)
                    continue;

                recipients.Add(mate);
            }

            return recipients;
        }

        private void AwardAlienKillXp(int amount)
        {
            if (this is Player player && player.SaveState.DeferExperience(() => AwardAlienKillXp(amount)))
                return;
            AwardAlienXp(amount);
            IncrementStat(CharacterStat.InvadersKilled);
        }

        double SideXpBonusPercent => Playfield?.GetService<GameplaySettings>()?.Xp.SideBonusPercent ?? 0;

        /// <summary>
        /// Regular XP times Gameplay.json xp.globalModifier, and xp.shadowlandsModifier on a Shadowlands playfield.
        /// Before the side bonus and the per-grant cap; mission callers include this in their durable reward projection.
        /// </summary>
        internal int ApplyXpRateModifier(int amount)
        {
            if (amount <= 0)
                return 0;
            if (Playfield is not { } playfield || playfield.GetService<GameplaySettings>()?.Xp is not GameplayXp xpRules)
                return amount;

            bool shadowlands = PlayfieldEntryFlags.ExpansionPlayfield(playfield.MetaData) == 1;
            return ApplyXpRateModifier(amount, xpRules.RateMultiplier(shadowlands));
        }

        static int ApplyXpRateModifier(int amount, double rate)
        {
            double scaled = Math.Round(amount * rate, MidpointRounding.AwayFromZero);
            return (int)Math.Clamp(scaled, 0, int.MaxValue);
        }

        /// <summary>Regular XP only; mission callers include this in their durable reward projection.</summary>
        internal int ApplySideXpBonus(int amount)
            => ApplySideXpBonus(amount, SideXpBonusPercent);

        static int ApplySideXpBonus(int amount, double percent)
            => amount <= 0 ? 0 : (int)Math.Clamp(amount + amount * percent / 100, 0, int.MaxValue);

        /// <summary>Kill and alien XP scaled by the XPModifier percentage, before the per-grant cap.</summary>
        int ApplyXpModifier(int amount)
            => ApplyXpModifier(amount, Stats.GetOrZero(CharacterStat.XPModifier));

        static int ApplyXpModifier(int amount, int modifier)
        {
            long scaled = (long)amount * (100 + modifier) / 100;
            return (int)Math.Clamp(scaled, 0, int.MaxValue);
        }

        /// <summary>SoloAxp = (1300 + PL) * (1 + (ML - PL) * 2.1 / ML), floored at 0.</summary>
        internal static int SoloAlienXp(int playerLevel, int monsterLevel)
        {
            if (monsterLevel <= 0)
                return 0;

            double baseAxp = 1300 + playerLevel;
            double solo = baseAxp * (1 + ((monsterLevel - playerLevel) * 2.1 / monsterLevel));
            return solo <= 0 ? 0 : (int)solo;
        }

        /// <summary>
        /// Adds alien XP. AlienXP is progress inside the current alien level; AlienNextXP is the
        /// AlienXp.json step to the next level. One grant is capped at xp.caps.killXp percent of that step. Levels up through
        /// the table while the progress covers it.
        /// </summary>
        public void AwardAlienXp(int amount)
        {
            if (amount <= 0 || !IsPlayer)
                return;

            if (this is Player pending && pending.SaveState.DeferExperience(() => AwardAlienXp(amount)))
                return;

            IGameData? gameData = Playfield?.GetRequiredService<IGameData>();
            if (gameData == null)
                return;

            amount = ApplyXpModifier(amount);
            if (amount <= 0)
                return;

            int alienLevel = Stats.GetOrZero(CharacterStat.AlienLevel);

            // Like kill XP, one grant is capped at xp.caps.killXp percent of the current alien level's bar.
            if (gameData.TryGetAlienXpLevel(alienLevel + 1, out AlienXpLevelEntry current))
                amount = CapXpGrant(amount, XpCaps.KillXp, current.NextLevelXp);

            SettleAlienXp(gameData, (long)Stats.GetOrZero(CharacterStat.AlienXP) + amount);
        }

        /// <summary>
        /// Daily reward alien XP (item Hit [AlienXP, percent, 0, 0], Alien Daily Mission XP Reward 288545):
        /// <paramref name="percent"/> of the current alien level's bar, like <see cref="AwardLevelPercentXp"/>: not scaled
        /// by the XP modifier nor capped by xp.caps; what passes the next alien level carries into it.
        /// </summary>
        public void AwardAlienLevelPercentXp(int percent)
        {
            if (this is Player pending && pending.SaveState.DeferExperience(() => AwardAlienLevelPercentXp(percent)))
                return;

            if (percent <= 0 || !IsPlayer || Playfield?.GetService<IGameData>() is not IGameData gameData
                || !gameData.TryGetAlienXpLevel(Stats.GetOrZero(CharacterStat.AlienLevel) + 1, out AlienXpLevelEntry current)
                || current.NextLevelXp <= 0)
                return;

            long amount = (long)current.NextLevelXp * percent / 100;
            SettleAlienXp(gameData, Stats.GetOrZero(CharacterStat.AlienXP) + amount);
        }

        /// <summary>
        /// Takes alien levels while <paramref name="progress"/> covers the next step and the character level allows it
        /// (AlienXp.json MinLevel), then stores what is left. A bar held full by the level cap is settled again on a level
        /// up, so the alien level comes at once (level 14 at 9000/9000 reaching 15 becomes AI 3 without another kill).
        /// </summary>
        void SettleAlienXp(IGameData gameData, long progress)
        {
            int alienBefore = Stats.GetOrZero(CharacterStat.AlienLevel);
            (int alienLevel, int remaining, int next) = ResolveAlienXpLevel(
                gameData, Stats.GetOrOne(CharacterStat.Level), alienBefore, progress);

            Stats.Set(CharacterStat.AlienLevel, alienLevel, StatDetail.Base, dirty: true);
            Stats.Set(CharacterStat.AlienXP, remaining, StatDetail.Base, dirty: true);
            Stats.Set(CharacterStat.AlienNextXP, next, StatDetail.Base, dirty: true);
            GrantResetPoints(alienBefore, alienLevel, alien: true);
            FlushDirtyStats();
        }

        internal static (int Level, int Remaining, int Next) ResolveAlienXpLevel(
            IGameData gameData, int level, int alienLevel, long progress)
        {
            int next = 0;
            while (gameData.TryGetAlienXpLevel(alienLevel + 1, out AlienXpLevelEntry step) && step.NextLevelXp > 0)
            {
                next = step.NextLevelXp;
                if (progress < next)
                    break;

                // An alien level above what the character level allows (AlienXp.json MinLevel) is not reached: the bar
                // stays full and the rest of the grant is lost.
                if (step.MinLevel > level)
                {
                    progress = next;
                    break;
                }

                progress -= next;
                alienLevel++;
                next = 0;
            }

            // Past the last table row the bar stays full.
            if (next == 0)
                progress = 0;

            return (alienLevel, (int)Math.Min(progress, int.MaxValue), next);
        }

        void AwardPvpTitle(IReadOnlyList<int> present)
        {
            if (!IsPlayer)
                return;

            _killRewards.Divide(ComputePvpTitlePool(), present, AwardCredit.Shared);
        }

        static int ComputePvpTitlePool() => 0;

        public bool TryGetLootWinner(out Identity identity)
            => _killRewards.TryGetLootWinner(out identity);

        /// <summary>Players did enough of the damage for this death to leave spoils (<see cref="KillRewardResolver.PlayersEarnedSpoils"/>).</summary>
        public bool PlayersEarnedSpoils() => this is not NpcCharacter { AwaitingObjectiveCredit: true }
            && _killRewards.PlayersEarnedSpoils()
            && Playfield is not QuestDungeonPlayfield { Layout.Assignment: not null, TokenProgress.RequiresReconstruction: true };

        /// <summary>True when actual player damage qualifies for kill credit, independently of quest eligibility.</summary>
        internal bool HasPlayerKillCredit() => _killRewards.GetQualifyingPlayerInstances().Count != 0;

        protected void ClearKillRewards()
            => _killRewards.Clear();

        void CompleteCorpseSwap()
        {
            if (!_corpseSwapPending)
                return;

            _corpseSwapPending = false;

            // The corpse (and its loot) is best effort: a failure there must not leave a dead body in the world that
            // nobody can fight, loot or see die, with its spawn point never told to respawn it.
            try
            {
                SpawnDeathCorpse();
            }
            catch (Exception exception)
            {
                LogUtil.ErrorException(exception, false, "Corpse spawn failed for {0}; finishing the death without it", Identity);
                Metrics.WatchdogFeed.PublishTickFailure(Playfield?.Identity.Instance ?? 0, exception);
            }

            ClearKillRewards();
            Died?.Invoke(this);
            RemoveFromWorldAfterDeath();
        }

        /// <summary>
        /// Hash-spawn and content NPCs despawn from <see cref="Died"/> listeners.
        /// Command-spawned and other listener-less NPCs still have to leave the world here.
        /// Mission NPCs override this so the dead body can linger for the accepted visual window.
        /// </summary>
        protected virtual void RemoveFromWorldAfterDeath()
        {
        }

        public void SetFightingTarget(Identity identity)
        {
            if (FightingTarget != identity)
            {
                if (_opponent != null)
                {
                    Character previous = _opponent;
                    _opponent = null;
                    previous.RemoveAttacker(this);
                }

                FightingTarget = identity;

                if (identity.Instance != 0)
                {
                    Character? next = ResolveFightingOpponent(identity);
                    if (next != null && !ReferenceEquals(next, this))
                    {
                        _opponent = next;
                        next.AddAttacker(this);
                    }
                }
            }

            // Ending a fight leaves the weapon clocks where they are: a recharge runs out on its own (TickIdleRecharge),
            // so stopping and restarting an attack never skips one.
        }

        /// <summary>True while a living character has this one as its fighting target.</summary>
        public bool IsBeingFought
        {
            get
            {
                foreach (Character attacker in _attackers)
                {
                    if (!attacker.IsDead && attacker.FightingTarget == Identity)
                        return true;
                }

                return false;
            }
        }

        /// <summary>
        /// Drops this character's fight links. Attackers are told to stop, including ones
        /// that are not ticking, so the opponent count cannot outlive the fight.
        /// </summary>
        public void LeaveCombat()
        {
            SetFightingTarget(Identity.None);
            if (_attackers.Count == 0)
                return;

            Character[] attackers = new Character[_attackers.Count];
            _attackers.CopyTo(attackers);
            foreach (Character attacker in attackers)
            {
                if (attacker.FightingTarget == Identity)
                    attacker.SetFightingTarget(Identity.None);
                else
                    RemoveAttacker(attacker);
            }
        }

        Character? ResolveFightingOpponent(Identity identity)
        {
            Playfield? playfield = Playfield;
            if (playfield == null || identity.Instance == 0)
                return null;

            if (!playfield.GetRequiredService<DynelRegistry>().TryGet(identity, out Dynel? dynel))
                return null;

            return dynel as Character;
        }

        void AddAttacker(Character attacker)
        {
            if (!_attackers.Add(attacker))
                return;

            PublishOpponentCount();
        }

        void RemoveAttacker(Character attacker)
        {
            if (!_attackers.Remove(attacker))
                return;

            PublishOpponentCount();
        }

        void PublishOpponentCount()
        {
            _publishingOpponentCount = true;
            try
            {
                int count = _attackers.Count;
                Stats.Set(CharacterStat.NumberOfFightingOpponents, 0, StatDetail.Bonus);
                Stats.Set(CharacterStat.NumberOfFightingOpponents, count, StatDetail.Base, dirty: true);
            }
            finally
            {
                _publishingOpponentCount = false;
            }
        }

        protected virtual void SpawnDeathCorpse()
            => Playfield?.GetRequiredService<SpawnService>().SpawnCorpse(this);

        bool _keepingSneakForSpecial;

        /// <summary>
        /// <see cref="StartFighting"/> for a special attack request: a sneaker stays in sneak when the target has not
        /// noticed them, so an Aimed Shot or Sneak Attack can still come from stealth.
        /// </summary>
        public void StartFightingForSpecial(Identity target)
        {
            _keepingSneakForSpecial = true;
            try
            {
                StartFighting(target, 0);
            }
            finally
            {
                _keepingSneakForSpecial = false;
            }
        }

        /// <summary>
        /// Engage auto-attack: SpecialAttackWeapon first so observers have specials, then Attack.
        /// </summary>
        public virtual void StartFighting(Identity target, byte action)
        {
            if (IsStunned || this is NpcCharacter && (FearSource != null || IsPacified)
                || this is Player player && player.IsPersistenceQuarantined)
                return;
            if (Playfield != null
                && Playfield.GetRequiredService<DynelRegistry>().TryGet(target, out Dynel? dynel)
                && dynel is Character resolved
                && !CanWeaponAttack(resolved))
                return;

            Motor.StandUp();
            // Starting a fight gives a sneaker away. Only a special that starts it (StartFightingForSpecial) on a target
            // that has not noticed them keeps stealth: the Aimed Shot or Sneak Attack then leaves sneak when it fires.
            if (!_keepingSneakForSpecial
                || (Playfield != null
                    && Playfield.GetRequiredService<DynelRegistry>().TryGet(target, out Dynel? opponent)
                    && opponent is Character aware && SpecialAttacks.CanSee(aware, this)))
                BreakSneak();

            // The weapon clocks carry on: a repeated or retargeted Attack must not restart a recharge (the client keeps
            // its bars too, Gamecode.dll FUN_1006810e). Ending the fight resets them (SetFightingTarget(None)).
            SetFightingTarget(target);
            Cell?.Announce(BuildSpecialAttackWeaponMessage());
            Cell?.Announce(
                new AttackMessage
                {
                    Identity = Identity,
                    Target = target,
                    Action = action
                });

            // Being attacked gives a sneaker away from the moment the fight starts, before the first swing.
            if (Playfield != null
                && Playfield.GetRequiredService<DynelRegistry>().TryGet(target, out Dynel? attacked)
                && attacked is Character defender)
                defender.BreakSneak();
        }

        public virtual SpecialAttackWeaponMessage BuildSpecialAttackWeaponMessage()
        {
            SpecialAttack[] specials = BuildSpecialAttacks();
            var message = new SpecialAttackWeaponMessage
            {
                Identity = Identity,
                Specials = specials,
                CloseCombatInitiative = Stats.GetOrZero(CharacterStat.MeleeInit),
                DistanceWeaponInitiative = Stats.GetOrZero(CharacterStat.RangedInit),
                PhysicalProwessInitiative = Stats.GetOrZero(CharacterStat.PhysicalInit),
                NanoProwessInitiative = Stats.GetOrZero(CharacterStat.NanoCInit),
                AggDef = Stats.GetOrZero(CharacterStat.AggDef)
            };

            // TEMP: SAW dump while specials are being wired.
            LogSpecialAttackWeapon(message);
            return message;
        }

        SpecialAttack[] BuildSpecialAttacks()
        {
            var specials = new List<SpecialAttack>();
            bool maat = false;
            bool brawl = false;
            bool dimach = false;

            // TEMP: SAW weapon scan.
            LogSaw(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "SAW scan character={0} player={1} weapons={2}",
                    Identity.Instance,
                    IsPlayer,
                    Weapons.Count));

            // NPC template weapons: emit live-shaped low/high/tag entries first so AttackInfo
            // Unknown6 can match SpecialAttack.Unknown3. The swing bound to the visible hand weapon shows as that weapon
            // and is not listed; the rest go highest wire slot first (retail ICC Shuttle Guard SAW: HVJP, VQHW, KLGZ,
            // PQEA for wire slots 4..1, capture 2026-10-22T19:18Z).
            var npcWeapons = new List<KeyValuePair<WeaponSlot, CharacterWeapon>>(Weapons);
            npcWeapons.Sort((a, b) => (b.Value?.WireSlot ?? -1).CompareTo(a.Value?.WireSlot ?? -1));
            foreach (KeyValuePair<WeaponSlot, CharacterWeapon> pair in npcWeapons)
            {
                CharacterWeapon? armed = pair.Value;
                Item? item = armed?.Item;
                if (armed == null || item == null || armed.WireSlot < 0 || armed.SawTag == 0 || armed.VisualHand != null)
                    continue;

                string tagName = string.IsNullOrEmpty(armed.SawTagName)
                    ? "SIW1"
                    : armed.SawTagName;
                specials.Add(
                    new SpecialAttack
                    {
                        Unknown1 = item.LowId,
                        Unknown2 = item.HighId > 0 ? item.HighId : item.LowId,
                        Unknown3 = armed.SawTag,
                        Unknown4 = tagName
                    });
                LogSaw(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "SAW npc-weapon slot={0} wire={1} low={2} high={3} tag={4}({5})",
                        pair.Key,
                        armed.WireSlot,
                        item.LowId,
                        item.HighId,
                        tagName,
                        armed.SawTag));
            }

            // NPC SAW lists only monster weapons.
            if (!IsPlayer)
                return specials.ToArray();

            // Retail SAW advertises this character's own items (capture 2026-10-01, Keeper with low skills):
            // MAAT 43712/144745 fist pair, DIIT 211399/211400 Keeper Dimach, BRAW 70292/70293 tier-1 Brawl.
            Profession profession = (Profession)Stats.GetOrZero(CharacterStat.Profession);
            (int maLowId, int maHighId, _) =
                MartialArtsFistResolver.Resolve(profession, Stats.GetOrOne(CharacterStat.MartialArts));
            (int brawlLowId, int brawlHighId, _) =
                MartialArtsFistResolver.ResolveBrawl(Stats.GetOrZero(CharacterStat.Brawl));
            (int dimachLowId, int dimachHighId, _) =
                MartialArtsFistResolver.ResolveDimach(profession, Stats.GetOrZero(CharacterStat.Dimach));

            foreach (KeyValuePair<WeaponSlot, CharacterWeapon> pair in Weapons)
            {
                Item? item = pair.Value?.Item;
                if (item == null)
                {
                    LogSaw(
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "SAW weapon slot={0} item=null",
                            pair.Key));
                    continue;
                }

                bool martialArtsItem = item.IsMaCombinedWeapon() || (pair.Value?.IsSyntheticFist == true);
                int can = item.GetStat(CharacterStat.Can);
                LogSaw(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "SAW weapon slot={0} name={1} low={2} high={3} ql={4} can=0x{5:X} specials={6} ma={7} synthetic={8}",
                        pair.Key,
                        item.Name,
                        item.LowId,
                        item.HighId,
                        item.Quality,
                        can,
                        FormatSpecialCanFlags((CanFlags)(uint)can),
                        martialArtsItem,
                        pair.Value?.IsSyntheticFist == true));

                if (!maat && martialArtsItem)
                {
                    specials.Add(
                        CreateSpecialAttack(
                            maLowId,
                            maHighId,
                            CharacterStat.MartialArts,
                            "MAAT"));
                    maat = true;
                }

                // Live order is MAAT, DIIT, BRAW (capture 2026-10-05T13:27:56Z, two combined-MA weapons: exactly those
                // three entries and no per-weapon ones).
                if (!dimach && (martialArtsItem || item.Can(CanFlags.Dimach)))
                {
                    specials.Add(
                        CreateSpecialAttack(
                            dimachLowId,
                            dimachHighId,
                            CharacterStat.Dimach,
                            "DIIT"));
                    dimach = true;
                }

                if (!brawl && (martialArtsItem || item.Can(CanFlags.Brawl)))
                {
                    specials.Add(
                        CreateSpecialAttack(
                            brawlLowId,
                            brawlHighId,
                            CharacterStat.Brawl,
                            "BRAW"));
                    brawl = true;
                }
            }

            // Capture 20260724-001643 / ZoneEngine AttackMessageHandler: players always advertise
            // MAAT/BRAW/DIIT on combat start. Synthetic fists often lack MartialArts>0 in catalog.
            if (IsPlayer)
            {
                if (!maat)
                {
                    specials.Add(
                        CreateSpecialAttack(
                            maLowId,
                            maHighId,
                            CharacterStat.MartialArts,
                            "MAAT"));
                }

                if (!dimach)
                {
                    specials.Add(
                        CreateSpecialAttack(
                            dimachLowId,
                            dimachHighId,
                            CharacterStat.Dimach,
                            "DIIT"));
                }

                if (!brawl)
                {
                    specials.Add(
                        CreateSpecialAttack(
                            brawlLowId,
                            brawlHighId,
                            CharacterStat.Brawl,
                            "BRAW"));
                }
            }

            return specials.ToArray();
        }

        void LogSpecialAttackWeapon(SpecialAttackWeaponMessage message)
        {
            SpecialAttack[] specials = message.Specials ?? [];
            var names = new StringBuilder();
            for (int i = 0; i < specials.Length; i++)
            {
                if (i > 0)
                    names.Append(',');

                SpecialAttack special = specials[i];
                names.Append(special.Unknown4);
                names.Append('(');
                names.Append(special.Unknown1);
                names.Append('/');
                names.Append(special.Unknown2);
                names.Append('/');
                names.Append(special.Unknown3);
                names.Append(')');
            }

            LogSaw(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "SAW send character={0} count={1} specials=[{2}] closeCombatInitiative={3} distanceWeaponInitiative={4} physicalProwessInitiative={5} nanoProwessInitiative={6} aggDef={7}",
                    Identity.Instance,
                    specials.Length,
                    names.ToString(),
                    message.CloseCombatInitiative,
                    message.DistanceWeaponInitiative,
                    message.PhysicalProwessInitiative,
                    message.NanoProwessInitiative,
                    message.AggDef));
        }

        static string FormatSpecialCanFlags(CanFlags flags)
        {
            var names = new List<string>(8);
            if ((flags & CanFlags.FlingShot) != 0)
                names.Add("FlingShot");
            if ((flags & CanFlags.Burst) != 0)
                names.Add("Burst");
            if ((flags & CanFlags.FullAuto) != 0)
                names.Add("FullAuto");
            if ((flags & CanFlags.AimedShot) != 0)
                names.Add("AimedShot");
            if ((flags & CanFlags.FastAttack) != 0)
                names.Add("FastAttack");
            if ((flags & CanFlags.Brawl) != 0)
                names.Add("Brawl");
            if ((flags & CanFlags.Dimach) != 0)
                names.Add("Dimach");
            if ((flags & CanFlags.SneakAttack) != 0)
                names.Add("SneakAttack");
            return names.Count == 0 ? "none" : string.Join("|", names);
        }

        void LogSaw(string message)
        {
            if (this is Player player)
                player.Logger.Info(message);
            else
                LogUtil.Debug(DebugInfoDetail.Engine, message);
        }

        static SpecialAttack CreateSpecialAttack(int lowId, int highId, CharacterStat skill, string name)
        {
            return new SpecialAttack
            {
                Unknown1 = lowId,
                Unknown2 = highId,
                Unknown3 = (int)skill,
                Unknown4 = name
            };
        }

        /// <summary>
        /// Spends one round for this swing and returns the rounds left for the AttackInfo ammo field; null when the
        /// weapon keeps no clip (the ammo field then comes from <see cref="AttackInfoRules.ResolveAmmoCount"/>).
        /// </summary>
        protected virtual int? ConsumeRound(CharacterWeapon weapon) => null;

        /// <summary>False when <paramref name="weapon"/> has no round to fire this swing (an empty or reloading clip).</summary>
        protected virtual bool HasRound(CharacterWeapon weapon) => true;

        /// <summary>Runs once a swing has been shown, hit or miss (a player's clip that ran dry reloads here).</summary>
        protected virtual void OnSwingShown(CharacterWeapon weapon)
        {
        }

        public void SetWeapon(WeaponSlot slot, CharacterWeapon weapon)
        {
            if (slot == WeaponSlot.None || weapon == null)
                return;

            if (Weapons.TryGetValue(slot, out CharacterWeapon? existing) && existing != null
                && _weaponAttackHandlers.TryGetValue(slot, out Action? existingHandler))
            {
                existing.Attacked -= existingHandler;
                _weaponAttackHandlers.Remove(slot);
            }

            weapon.Wielder = this;
            weapon.LogicalSlot = slot;
            CharacterWeapon armed = weapon;
            Action handler = () => ProcessWeaponSwing(armed);
            _weaponAttackHandlers[slot] = handler;
            Weapons[slot] = weapon;
            weapon.Attacked += handler;
            weapon.RefreshEffectiveSpeeds();
        }

        public void ClearWeapons()
        {
            foreach (KeyValuePair<WeaponSlot, CharacterWeapon> pair in Weapons)
            {
                if (pair.Value == null)
                    continue;

                if (_weaponAttackHandlers.TryGetValue(pair.Key, out Action? handler))
                    pair.Value.Attacked -= handler;

                pair.Value.Wielder = null;
                pair.Value.Item = null;
            }

            _weaponAttackHandlers.Clear();
            Weapons.Clear();
        }

        /// <summary>
        /// Leaves sneak when the character is sneaking, and tells everyone near (StopSneaking). Something that gives a
        /// sneaker away calls it: starting a fight on a target that notices them, a swing, an aimed shot or sneak
        /// attack, or casting a nano.
        /// </summary>
        public void BreakSneak()
        {
            if (Motor.State != MovementState.Sneak)
                return;

            Motor.ApplyAction(MovementAction.LeaveSneak);
            Cell?.Announce(new CharacterActionMessage
            {
                Identity = Identity,
                Action = CharacterActionType.StopSneaking,
                Target = Identity.None
            });
        }

        public void ResetAllWeaponAttacks()
        {
            foreach (CharacterWeapon weapon in Weapons.Values)
                weapon?.ResetAttack();
        }

        public override void Tick(double deltaTime)
        {
            if (_corpseSwapPending)
            {
                _corpseSwapRemainingSeconds -= deltaTime;
                // Let the normal animation run during the XP drain. Its corpse must wait
                // until durable objective credit determines whether the kill earns loot.
                if (_corpseSwapRemainingSeconds <= 0.0 && this is not NpcCharacter { ObjectiveCreditDeferred: true })
                {
                    CompleteCorpseSwap();
                    // NPC death listeners despawn this dynel; skip further tick work.
                    if (Playfield == null)
                        return;
                }
            }

            int instance = Identity.Instance;
            TickStallWatch.Stage("char.motor", instance);
            Motor.Tick(deltaTime);
            TickStallWatch.Stage("char.combat", instance);
            if (_compelled != null)
                RefreshCompelledFight();
            if (FightingTarget.Instance != 0 && TryResolveFightingTarget() != null)
                TickCombat(deltaTime);
            else
                TickIdleRecharge(deltaTime);
            TickQueuedSpecials();
            if (Playfield == null)
                return;
            TickStallWatch.Stage("char.regen", instance);
            if (!IsDead && UsesPassiveRegen)
                TickPassiveRegen(deltaTime);
            TickStallWatch.Stage("char.nanos", instance);
            NanoRuntime.Tick(this, DateTime.UtcNow);
            TickStallWatch.Stage("char.specials", instance);
            TickSpecialsAvailable(DateTime.UtcNow);
            TickStallWatch.Stage("char.effects", instance);
            TickTimedEffects(DateTime.UtcNow);
            SyncCharState();
            TickStallWatch.Stage("dynel.flush", instance);
            base.Tick(deltaTime);
        }

        void TickPassiveRegen(double deltaTime)
        {
            if (!double.IsFinite(deltaTime) || deltaTime <= 0)
                return;

            int breed = Stats.GetOrZero(CharacterStat.Breed);
            bool sitting = Stats.GetOrZero(CharacterStat.CurrentMovementMode) == (int)MovementState.Sit;

            TickHealthRegeneration(deltaTime, breed, sitting);

            // Sitting: 1.5x the Nano Pool bonus; the nano tick keeps its standing rate.
            TickOneRegen(
                ref _nanoRegenElapsed,
                deltaTime,
                PassiveRegenCalculator.ComputeNanoDelta(
                    breed,
                    Stats.GetOrZero(CharacterStat.NanoPool),
                    Stats.GetOrZero(CharacterStat.NanoDelta),
                    sitting),
                PassiveRegenCalculator.ComputeNanoIntervalSeconds(
                    Stats.GetOrZero(CharacterStat.Psychic)),
                CharacterStat.CurrentNano,
                CharacterStat.MaxNanoEnergy);
        }

        void TickHealthRegeneration(double deltaTime, int breed, bool sitting)
        {
            // Discard both the idle remainder and the combat interval before either rate path.
            // Nano recovery and active healing run independently.
            if (this is NpcCharacter npc && npc.SuppressPassiveHealthTick())
            {
                _healRegenElapsed = 0;
                _lastNpcHealthRegenerationRate = null;
                return;
            }

            if (this is NpcCharacter { PetOwner: null, MobTemplate.HealthRegeneration: { UsesLegacyStats: false } policy })
            {
                NpcHealthRegenerationRate rate = IsInCombat ? policy.InCombat : policy.Idle;
                // Time earned at a different rate does not advance the new schedule.
                if (_lastNpcHealthRegenerationRate != rate)
                {
                    _healRegenElapsed = 0;
                    _lastNpcHealthRegenerationRate = rate;
                }

                if (rate.Enabled)
                    TickOneRegen(ref _healRegenElapsed, deltaTime, rate.HealthPerTick, rate.IntervalSeconds,
                        CharacterStat.Health, CharacterStat.MaxHealth);
                return;
            }

            if (_lastNpcHealthRegenerationRate.HasValue)
            {
                _healRegenElapsed = 0;
                _lastNpcHealthRegenerationRate = null;
            }

            // Players, controlled pets and unclassified NPCs retain their stat-derived recovery.
            // Sitting increases the Body Development bonus and shortens the health tick.
            int amount = PassiveRegenCalculator.ComputeHealthDelta(breed,
                Stats.GetOrZero(CharacterStat.BodyDevelopment), Stats.GetOrZero(CharacterStat.HealDelta), sitting);
            double interval = IsRestingPet ? PetRestHealIntervalSeconds
                : PassiveRegenCalculator.ComputeHealthIntervalSeconds(Stats.GetOrZero(CharacterStat.Stamina), sitting);
            TickOneRegen(ref _healRegenElapsed, deltaTime, amount, interval, CharacterStat.Health, CharacterStat.MaxHealth);
        }

        /// <summary>Seconds between health ticks for a pet that is not attacking.</summary>
        const double PetRestHealIntervalSeconds = 1;

        /// <summary>Attacking something (a fighting target) or being attacked (on someone's attacker list).</summary>
        public bool IsInCombat => !IsDead && (FightingTarget.Instance != 0 || _attackers.Count > 0);

        /// <summary>A pet heals every second while it has no fighting target, even if something is attacking it.</summary>
        bool IsRestingPet => this is NpcCharacter { PetOwner: not null } && FightingTarget.Instance == 0;

        void TickOneRegen(
            ref double elapsed,
            double deltaTime,
            int delta,
            double interval,
            CharacterStat currentStat,
            CharacterStat maxStat)
        {
            if (delta <= 0 || interval <= 0)
            {
                elapsed = 0;
                return;
            }

            int current = Math.Max(0, Stats.GetOrZero(currentStat));
            int max = Math.Max(0, Stats.GetOrZero(maxStat));
            if (current >= max)
            {
                elapsed = 0;
                return;
            }

            elapsed += deltaTime;
            if (elapsed < interval)
                return;

            // Allow one recovery per update after a stall and retain the fraction of the next interval.
            elapsed %= interval;
            int next = current + Math.Min(delta, max - current);
            if (next == current)
                return;

            Stats.Set(currentStat, next, StatDetail.Base, dirty: true);
        }

        protected virtual void TickCombat(double deltaTime) => TickWeapons(deltaTime);

        /// <summary>
        /// Out of a fight only recharges run: a bar that swung finishes recharging, and an attack bar waits (it charges
        /// only against a target). A nano cast pauses it, as in a fight.
        /// </summary>
        void TickIdleRecharge(double deltaTime)
        {
            if (IsCastingNano || IsStunned || this is NpcCharacter && (FearSource != null || IsPacified))
                return;

            foreach (CharacterWeapon weapon in Weapons.Values)
            {
                if (weapon != null && weapon.State == WeaponState.Recharging)
                    weapon.Tick(deltaTime);
            }
        }

        void TickWeapons(double deltaTime)
        {
            // A nano cast or a stun pauses both the swing and the recharge; they resume where they were.
            if (IsCastingNano || IsStunned || this is NpcCharacter && (FearSource != null || IsPacified))
                return;

            // Full bars waiting on range or LOS still Tick so they swing the moment they can.
            bool waiting = false;
            foreach (CharacterWeapon weapon in Weapons.Values)
            {
                if (weapon == null || !weapon.IsFullyCharged)
                    continue;
                if (weapon.Tick(deltaTime))
                    return;
                waiting = true;
            }

            // While a full bar waits, only a weapon that could land a hit now may charge. Out of range on every weapon,
            // the bars would otherwise all fill and land back to back as one walks in; a weapon in range (a gun while the
            // fist is out of reach) must still cycle. The client charges one bar at a time and holds recharges while one
            // charges (Gamecode.dll FUN_1003d4bd).
            CharacterWeapon? charging = null;
            foreach (CharacterWeapon weapon in Weapons.Values)
            {
                if (weapon != null
                    && weapon.State == WeaponState.Attacking
                    && !weapon.IsFullyCharged
                    && (!waiting || weapon.CanHitNow()))
                {
                    charging = weapon;
                    break;
                }
            }

            if (charging != null)
            {
                charging.Tick(deltaTime);
                return;
            }

            foreach (CharacterWeapon weapon in Weapons.Values)
            {
                if (weapon != null && weapon.State == WeaponState.Recharging)
                    weapon.Tick(deltaTime);
            }
        }

        void ProcessWeaponSwing(CharacterWeapon characterWeapon)
        {
            Character? target = TryResolveFightingTarget();
            if (target == null)
                return;

            if (!CanWeaponAttack(target))
                return;

            if (!HasLineOfSightTo(target))
                return;

            Item? weapon = characterWeapon.Item;
            if (GetEdgeDistanceTo(target) > characterWeapon.GetAttackRange())
                return;

            if (!HasRound(characterWeapon))
                return;

            DamageCalculator.DamageResult result = DamageCalculator.CalculateFromWeapon(
                this,
                target,
                characterWeapon.DamageItem,
                damageTypeSource: characterWeapon.DamageTypeItem);
            int attackInfoSlot = AttackInfoRules.ResolveWeaponSlot(
                characterWeapon,
                characterWeapon.LogicalSlot,
                weapon,
                IsPlayer);
            // A swing gives a sneaker away, hit or miss: the one swinging and the one swung at.
            BreakSneak();
            target.BreakSneak();
            // Every swing spends a round from a clip that tracks one, hit or miss.
            int? roundsLeft = ConsumeRound(characterWeapon);
            // An evading NPC is untouchable on its way home: every swing is a miss.
            if (!result.IsHit || target.IsEvading)
            {
                Cell?.Announce(
                    new MissedAttackInfoMessage
                    {
                        Identity = Identity,
                        // Live player misses carry N3 Unknown 1 (capture 2026-10-05T13:34:41Z, slots 0/8/6).
                        Unknown = (byte)(IsPlayer ? 1 : 0),
                        Unknown1 = -1,
                        Unknown2 = attackInfoSlot,
                        Unknown3 = Identity,
                        Unknown4 = target.Identity,
                        Unknown5 = 0
                    });
                Modules.ModuleHooks.CombatResolved(this, target, AutoAttackSource, 0,
                    target.IsEvading ? AORebirth.Modules.Events.CombatResult.Evaded : AORebirth.Modules.Events.CombatResult.Miss,
                    0, 0);
                OnSwingShown(characterWeapon);
                return;
            }

            // Break first so a broken pacify lets this strike's threat stick.
            target.RollBuffBreaks(BuffBreakCause.Attack, this);

            // The hit is announced before the damage lands: a killing hit runs the target's death (stop fight,
            // death action) inside ApplyDamage, and a client that already saw the death drops the AttackInfo,
            // so its damage line never showed.
            // The target's reflect takes its share off before the hit is shown. Reflect and damage shield are announced
            // ahead of the AttackInfo, as live does, and taken off this attacker once the hit has landed.
            int damageType = DamageCalculator.ResolveDamageType(this, characterWeapon.DamageTypeItem);
            int damage = DamageReturn.Resolve(this, target, ScaleOutgoingDamage(target, result.Damage), damageType, shield: true,
                out DamageReturn.Returned returned);
            DamageReturn.Announce(this, target, returned);
            // Resolve the absorb layer, PvP cap and nano shield before announcing damage or a killing hit.
            damage = target.TakeOffShields(this, damage, damageType, CharacterStat.AttackShield);
            damage = target.ResolveHealthDamage(this, damage, weaponSwing: true);
            bool killingHit = damage > 0 && damage >= target.Stats.GetOrZero(CharacterStat.Health);
            Cell?.Announce(
                new AttackInfoMessage
                {
                    Identity = Identity,
                    Target = target.Identity,
                    Unknown1 = damage,
                    Unknown2 = roundsLeft ?? AttackInfoRules.ResolveAmmoCount(characterWeapon, weapon, IsPlayer),
                    Unknown3 = attackInfoSlot,
                    Unknown4 = killingHit ? 4 : 0,
                    Unknown5 = (int)result.HitType,
                    Unknown6 = AttackInfoRules.ResolveWeaponInstance(characterWeapon, weapon, IsPlayer)
                });
            // Weapon/unarmed auto-attacks stay AttackInfo-only. HealthDamage is for Hit/nano/status.

            Modules.ModuleHooks.CombatResolved(this, target, AutoAttackSource, 0,
                result.HitType == HitType.Critical ? AORebirth.Modules.Events.CombatResult.Critical : AORebirth.Modules.Events.CombatResult.Hit,
                damage, damageType);
            target.ApplyResolvedHealthDamage(this, damage, result.HitType, AutoAttackSource, weapon?.LowId ?? 0);
            if (weapon is { PlayshiftSuppressed: false } && !IsDead && !target.IsDead)
                ApplyOnHitProcs(target, weapon);
            Nanos.ProcRules.OnWeaponHit(this, target, weapon);
            DamageReturn.Apply(this, target, returned);
            OnSwingShown(characterWeapon);
        }

        /// <summary>A pet's swing is reported as a pet's (module API 1.6).</summary>
        AORebirth.Modules.Events.CombatSource AutoAttackSource
            => this is NpcCharacter { PetOwner: not null }
                ? AORebirth.Modules.Events.CombatSource.Pet
                : AORebirth.Modules.Events.CombatSource.AutoAttack;

        /// <summary>
        /// Runs the weapon's OnHit functions after a connecting swing. Item 205012's
        /// OnHit is CastChance: a percent chance to land a nano on the recipient.
        /// </summary>
        void ApplyOnHitProcs(Character target, Item weapon)
        {
            if (!weapon.SpellList.ContainsKey(EventType.OnHit))
                return;

            Playfield? playfield = Playfield;
            if (playfield == null)
                return;

            IItemBuilder? items = playfield.GetService<IItemBuilder>();
            IInventoryRepository? inventory = playfield.GetService<IInventoryRepository>();
            if (items == null || inventory == null)
                return;

            weapon.Definition.ExecuteSpells(
                EventType.OnHit,
                target,
                inventory,
                items,
                source: this);
        }

        /// <summary>
        /// Damage this character deals to <paramref name="target"/> after the PvP rules (Gameplay.json pvp.damagePercent:
        /// a player hitting a player, itself included). Applied before the hit is announced, so the shown number is the
        /// damage taken.
        /// </summary>
        public int ScaleOutgoingDamage(Character target, int damage)
            => Playfield?.GetService<Configuration.GameplaySettings>()?.Pvp.ScaleDamage(this, target, damage) ?? damage;

        /// <summary>
        /// Applies hit-point damage. A hit with a damage type goes through <see cref="TakeOffShields"/> first. Returns
        /// true when this hit killed the character.
        /// </summary>
        public virtual bool ApplyDamage(Character attacker, int damage, HitType hitType)
            => ApplyDamage(attacker, damage, hitType, out _);

        internal bool ApplyDamage(Character attacker, int damage, HitType hitType, out int healthDamage,
            AORebirth.Modules.Events.CombatSource source = default, int sourceTemplateId = 0)
        {
            healthDamage = ResolveHealthDamage(attacker, damage);
            return ApplyResolvedHealthDamage(attacker, healthDamage, hitType, source, sourceTemplateId);
        }

        /// <summary>Validates damage and pays its nano-shield cost once before any HP announcement.</summary>
        int ResolveHealthDamage(Character attacker, int damage, bool weaponSwing = false)
        {
            if (_deathNotified || damage <= 0 || IsEvading)
                return 0;

            // Same-character hits are item and status effects. Cross-character damage is an attack.
            if (!ReferenceEquals(attacker, this)
                && !(weaponSwing ? attacker.CanWeaponAttack(this) : CombatRules.CanAttack(attacker, this)))
                return 0;

            return damage - AbsorbIntoNano(damage);
        }

        internal bool ApplyConversationDefeat(NpcCharacter source)
            => IsPlayer && !IsDead && Playfield != null && ReferenceEquals(source.Playfield, Playfield)
                && ApplyResolvedHealthDamage(source, Stats.GetOrZero(CharacterStat.Health), HitType.Normal);

        internal (Identity Attacker, AORebirth.Modules.Events.CombatSource Source, int TemplateId) LethalHit { get; private set; }

        bool ApplyResolvedHealthDamage(Character attacker, int damage, HitType hitType,
            AORebirth.Modules.Events.CombatSource source = default, int sourceTemplateId = 0)
        {
            if (damage <= 0)
                return false;

            int previousHealth = Math.Max(0, Stats.GetOrZero(CharacterStat.Health));
            int newHealth = Math.Max(0, previousHealth - damage);
            int hpRemoved = previousHealth - newHealth;
            // A player's pet earns its owner the credit for the damage it does. Damage an NPC does to an NPC (a guard,
            // an NPC that hates this one) is recorded too: it earns nothing, but it is part of the total, so a player who
            // only tagged the NPC gets only the share they dealt.
            Character credited = attacker is NpcCharacter { PetOwner: Player petOwner } ? petOwner : attacker;
            if (hpRemoved > 0 && !ReferenceEquals(credited, this) && (credited.IsPlayer || !IsPlayer))
                _killRewards.Record(credited.Identity, hpRemoved, credited.IsPlayer);

            // The kill below names the attacker; the Health hook must not die first without one.
            _applyingDamage = true;
            try
            {
                Stats.Set(CharacterStat.Health, newHealth, StatDetail.Base, dirty: true);
            }
            finally
            {
                _applyingDamage = false;
            }

            if (hpRemoved > 0)
                OnDamaged(attacker, hpRemoved, hitType);

            if (newHealth > 0)
                return false;

            LethalHit = (attacker.Identity, source, sourceTemplateId);
            OnDeath(attacker);
            return true;
        }

        /// <summary>
        /// What of a hit of <paramref name="damageType"/> (90-97, the AC stat ids) reaches health. The absorb layer for
        /// that type takes it 1:1 until the layer runs out (273386: 1334 of each type) and the Absorb line is announced,
        /// then the PvP cap (Gameplay.json pvp.maxHitPercent) holds what is left to a share of max health. The layer
        /// takes the uncapped hit: capping first let a character with little max health sit a huge shield behind a tiny
        /// cap. Before the hit is shown, as live orders it (ReflectAttack, Absorb, then an AttackInfo of what got through).
        /// </summary>
        public int TakeOffShields(Character attacker, int damage, int damageType, CharacterStat? weaponShield = null)
        {
            if (damage <= 0)
                return 0;

            if (weaponShield is CharacterStat.AttackShield or CharacterStat.SpecialAttackShield
                && Stats.GetOrZero(weaponShield.Value, StatDetail.Base) > 0)
            {
                SpendAbsorb(weaponShield.Value, 1);
                Cell?.Announce(new AbsorbMessage { Identity = Identity, Amount = damage, DamageType = damageType });
                return 0;
            }

            if (DamageCalculator.TryGetAbsorbStat(damageType, out CharacterStat layer))
            {
                int absorbed = Math.Min(Math.Max(0, Stats.GetOrZero(layer, StatDetail.Base)), damage);
                if (absorbed > 0)
                {
                    SpendAbsorb(layer, absorbed);
                    Cell?.Announce(new AbsorbMessage { Identity = Identity, Amount = absorbed, DamageType = damageType });
                    damage -= absorbed;
                }
            }

            if (damage <= 0)
                return 0;
            return Playfield?.GetService<Configuration.GameplaySettings>()?.Pvp.CapHit(attacker, this, damage) ?? damage;
        }

        // The absorb pools (238-246) are never sent as stat updates: live does not, the client keeps its own count from
        // the nano's ChangeVariable and the Absorb lines. FullCharacter still carries the pool at spawn.

        /// <summary>
        /// Adds <paramref name="buff"/>'s absorb layers (<see cref="Buff.AbsorbGrants"/>) to the pools. A recast lands as a
        /// new buff after <see cref="RevokeAbsorbs"/> on the one it replaces, so it brings the pool back to the full grant.
        /// </summary>
        void GrantAbsorbs(Buff buff)
        {
            foreach ((CharacterStat stat, int amount) in buff.AbsorbGrants)
                AssignAbsorb(buff, stat, amount);
        }

        void AssignAbsorb(Buff buff, CharacterStat stat, int amount)
        {
            int other = Math.Max(0, Stats.GetOrZero(stat, StatDetail.Base) - buff.AbsorbLeft(stat));
            buff.SetAbsorbLeft(stat, amount);
            Stats.Set(stat, other + amount, StatDetail.Base);
        }

        /// <summary>Takes what is left of <paramref name="buff"/>'s absorb layers back out of the pools: unspent absorb leaves with its buff.</summary>
        void RevokeAbsorbs(Buff buff)
        {
            foreach ((CharacterStat stat, _) in buff.AbsorbGrants)
            {
                int left = buff.AbsorbLeft(stat);
                if (left <= 0)
                    continue;

                buff.SetAbsorbLeft(stat, 0);
                Stats.Set(stat, Math.Max(0, Stats.GetOrZero(stat, StatDetail.Base) - left), StatDetail.Base);
            }
        }

        /// <summary>Takes <paramref name="amount"/> out of the <paramref name="stat"/> pool, the oldest buff's grant first.</summary>
        void SpendAbsorb(CharacterStat stat, int amount)
        {
            int pool = Math.Max(0, Stats.GetOrZero(stat, StatDetail.Base));
            Stats.Set(stat, Math.Max(0, pool - amount), StatDetail.Base);
            for (int i = 0; i < _buffs.Count && amount > 0; i++)
                amount -= _buffs[i].SpendAbsorb(stat, amount);
        }

        /// <summary>
        /// Holds each absorb pool to what the buffs in NCU grant. For a character back from the database: the pools are
        /// stored, the buffs' shares of them are not, so each restored buff is given the pool up to its grant, and a pool
        /// no buff accounts for (a stale value, a buff that ran out offline) is dropped.
        /// </summary>
        public void ReconcileAbsorbs()
        {
            for (CharacterStat stat = CharacterStat.AbsorbProjectileAC; stat <= CharacterStat.AbsorbNanoAC; stat++)
                Reconcile(stat);
            Reconcile(CharacterStat.AttackShield);
            Reconcile(CharacterStat.SpecialAttackShield);

            void Reconcile(CharacterStat stat)
            {
                int pool = Math.Max(0, Stats.GetOrZero(stat, StatDetail.Base));
                int unclaimed = pool;
                // SpendAbsorb consumes oldest first, so the newest grants retain the remainder.
                for (int i = _buffs.Count - 1; i >= 0; i--)
                {
                    Buff buff = _buffs[i];
                    foreach ((CharacterStat granted, int amount) in buff.AbsorbGrants)
                    {
                        if (granted != stat)
                            continue;

                        int share = Math.Min(amount, unclaimed);
                        buff.SetAbsorbLeft(stat, share);
                        unclaimed -= share;
                    }
                }

                if (unclaimed > 0)
                    Stats.Set(stat, pool - unclaimed, StatDetail.Base);
            }
        }

        /// <summary>Nano spent per point of absorbed damage when no DamageToNanoMultiplier is set: 1 to 1.</summary>
        const int DefaultDamageToNanoMultiplierPercent = 100;

        /// <summary>
        /// Nano shields (Superior Nanobot Shelter 301610: DamageToNano 25, DamageToNanoMultiplier 110). DamageToNano (659)
        /// is the percent of a hit the shield takes instead of health; DamageToNanoMultiplier (661) is the nano spent per
        /// absorbed point, in percent. A 100 hit at 70 / 125 costs 30 health and 70 x 1.25 nano. The shield takes only as
        /// much as the current nano can pay for. Returns the damage absorbed (kept off health).
        /// </summary>
        int AbsorbIntoNano(int damage)
        {
            int percent = Math.Clamp(StatCollection.Normalize(Stats.GetOrZero(CharacterStat.DamageToNano)), 0, 100);
            if (percent == 0 || damage <= 0)
                return 0;

            int multiplier = StatCollection.Normalize(Stats.GetOrZero(CharacterStat.DamageToNanoMultiplier));
            if (multiplier <= 0)
                multiplier = DefaultDamageToNanoMultiplierPercent;

            int nano = Math.Max(0, Stats.GetOrZero(CharacterStat.CurrentNano));
            long wanted = (long)damage * percent / 100;
            long affordable = (long)nano * 100 / multiplier;
            int absorbed = (int)Math.Min(wanted, affordable);
            if (absorbed <= 0)
                return 0;

            int cost = (int)Math.Min(nano, ((long)absorbed * multiplier + 99) / 100);
            Stats.Set(CharacterStat.CurrentNano, nano - cost, StatDetail.Base, dirty: true);
            return absorbed;
        }

        /// <summary>
        /// Client combat/status text for FunctionType.Hit health changes (nano damage/heals).
        /// AOEmu field layout: TargetHealth, signed DamageAmount, DamageType=AC on damage else 0.
        /// </summary>
        public void AnnounceHealthDamage(
            Character? source,
            int targetHealthAfter,
            int signedAmount,
            int damageTypeStat)
        {
            if (signedAmount == 0)
                return;

            var message = new HealthDamageMessage
            {
                Identity = Identity,
                Unknown1 = targetHealthAfter,
                Unknown2 = signedAmount,
                Unknown3 = signedAmount < 0 ? damageTypeStat : 0,
                Unknown4 = 0,
                Target = source?.Identity ?? Identity,
                Unknown5 = 0
            };

            if (Cell != null)
            {
                Cell.Announce(message);
                return;
            }

            if (this is Player targetPlayer)
                targetPlayer.Session?.Send(message);

            if (source is Player sourcePlayer && !ReferenceEquals(sourcePlayer, this))
                sourcePlayer.Session?.Send(message);
        }

        /// <summary>
        /// Plays an emote on this character for every client that can see it, this character's own included.
        /// Server-initiated path: NPC behaviour, scripted content, or commands.
        /// </summary>
        public void PlaySocialAction(SocialAction action)
            => AnnounceSocialAction(
                new SocialActionCmdMessage
                {
                    Identity = Identity,
                    CommandState = SocialActionExecuteState,
                    CommandRef = 0,
                    Action = action
                });

        /// <summary>
        /// Relays an emote this character's client requested, keeping the client's command ref so the sender
        /// recognises its own command. Returns false when the request is dropped: not this character, an
        /// out-of-range anim id, a reflection of the command just relayed, or inside the spam window.
        /// </summary>
        public bool TryRelaySocialAction(SocialActionCmdMessage request)
        {
            ArgumentNullException.ThrowIfNull(request);

            string? dropped = SocialActionDropReason(request, DateTime.UtcNow);
            LogUtil.Debug(
                DebugInfoDetail.Network,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "SocialActionCmd character={0} identity={1} state={2} ref={3} action={4}({5}) result={6}",
                    Identity.Instance,
                    request.Identity,
                    request.CommandState,
                    request.CommandRef,
                    request.Action,
                    (int)request.Action,
                    dropped ?? "relayed"));
            if (dropped != null)
                return false;

            DateTime nowUtc = DateTime.UtcNow;

            _lastSocialActionUtc = nowUtc;
            _lastSocialActionRef = request.CommandRef;
            _hasRelayedSocialRef = true;
            AnnounceSocialAction(
                new SocialActionCmdMessage
                {
                    Identity = Identity,
                    CommandState = SocialActionExecuteState,
                    CommandRef = request.CommandRef,
                    Action = request.Action
                });
            return true;
        }

        string? SocialActionDropReason(SocialActionCmdMessage request, DateTime nowUtc)
        {
            // A client sends back commands it executed, including other characters' emotes; those name the other
            // character and must never be replayed as this one's.
            if (request.Identity.Instance != Identity.Instance)
                return "other-identity";

            int animId = (int)request.Action;
            if (animId < MinSocialAnimId || animId > MaxSocialAnimId)
                return "anim-out-of-range";

            // The sender also reflects our echo of its own command, with the same ref.
            if (_hasRelayedSocialRef && request.CommandRef == _lastSocialActionRef)
                return "reflected-echo";

            if ((nowUtc - _lastSocialActionUtc).TotalMilliseconds < SocialActionMinIntervalMilliseconds)
                return "spam-window";

            return null;
        }

        void AnnounceSocialAction(SocialActionCmdMessage message)
        {
            if (Cell != null)
            {
                Cell.Announce(message);
                return;
            }

            if (this is Player player)
                player.Session?.Send(message);
        }

        protected virtual void OnDamaged(Character attacker, int hpRemoved, HitType hitType)
        {
        }

        /// <summary>Leashing home: takes no damage, attacks miss and hostile nanos do not land.</summary>
        public virtual bool IsEvading => false;

        internal Character? TryResolveFightingTarget()
        {
            if (FightingTarget.Instance == 0 || Playfield == null)
                return null;

            DynelRegistry registry = Playfield.GetRequiredService<DynelRegistry>();
            if (registry.TryGet(FightingTarget, out Dynel? dynel) && dynel is Character target && !target.IsDead)
                return target;

            Cell?.Announce(
                new StopFightMessage
                {
                    Identity = Identity,
                    Unknown1 = 1
                });
            SetFightingTarget(Identity.None);
            return null;
        }

        bool _applyingVitalFromPercent;

        bool _applyingDamage;

        void OnStatChanged(CharacterStat stat, int previous, int next, bool isInitialSet)
        {
            // Hydration loads stats in no fixed order, so only live writes are capped.
            if (!isInitialSet && next > previous && TryCapVital(stat, next))
                return;

            Motor.OnStatChanged(stat, previous, next, isInitialSet);

            // Any live write that takes Health to 0 or below kills, e.g. an item function Set Health 0 on an NPC.
            // ApplyDamage handles its own kill so the attacker gets the credit.
            if (stat == CharacterStat.Health && !isInitialSet && !_applyingDamage && previous > 0 && next <= 0)
                OnDeath();

            if (stat == CharacterStat.NumberOfFightingOpponents)
            {
                if (!_publishingOpponentCount && next != _attackers.Count)
                    PublishOpponentCount();
                return;
            }

            if (!_applyingVitalFromPercent)
            {
                if (stat == CharacterStat.Health)
                    SyncVitalPercent(next, CharacterStat.MaxHealth, CharacterStat.PercentRemainingHealth);
                else if (stat == CharacterStat.CurrentNano)
                    SyncVitalPercent(next, CharacterStat.MaxNanoEnergy, CharacterStat.PercentRemainingNano);
            }

            if (stat != CharacterStat.AggDef && !CharacterWeapon.IsInitiativeStat(stat))
                return;

            foreach (CharacterWeapon weapon in Weapons.Values)
                weapon?.RefreshEffectiveSpeeds();
        }

        /// <summary>Rewrites a current vital raised above its full max down to the max; true when it did.</summary>
        bool TryCapVital(CharacterStat stat, int next)
        {
            CharacterStat maxStat = stat switch
            {
                CharacterStat.Health => CharacterStat.MaxHealth,
                CharacterStat.CurrentNano => CharacterStat.MaxNanoEnergy,
                _ => CharacterStat.Unset
            };
            if (maxStat == CharacterStat.Unset)
                return false;

            int max = Stats.GetOrZero(maxStat);
            if (max <= 0 || next <= max)
                return false;

            Stats.Set(stat, Stats.GetOrZero(stat, StatDetail.Base) - (next - max), StatDetail.Base, dirty: true);
            return true;
        }

        /// <summary>0–100 remaining fraction of <paramref name="maxStat"/> after a current-vital change.</summary>
        void SyncVitalPercent(int current, CharacterStat maxStat, CharacterStat percentStat)
        {
            int max = Stats.GetOrZero(maxStat);
            if (max <= 0)
                return;

            // A living vital is never stored as 0%: 5 HP of 1,700 rounded down to 0, and that character logged back in
            // at 0 HP, alive on the server and dead on the client, with no respawn to clear it.
            int percent = (int)Math.Clamp((long)current * 100 / max, current > 0 ? 1 : 0, 100);
            Stats.Set(percentStat, percent, StatDetail.Base, dirty: true);
        }

        /// <summary>
        /// Stored percent when set; otherwise derive from current/max. Missing max → 100.
        /// </summary>
        protected int ResolveVitalPercent(CharacterStat percentStat, CharacterStat currentStat, CharacterStat maxStat)
        {
            int stored = Stats.Get(percentStat);
            // A player is never loaded dead: login is not a death, so nothing would ever respawn them. A stored 0% health
            // (a logout while dead, before that was settled) loads as 1%.
            if (!StatCollection.IsUnset(stored))
                return Math.Clamp(stored, IsPlayer && percentStat == CharacterStat.PercentRemainingHealth ? 1 : 0, 100);

            int max = Stats.GetOrZero(maxStat);
            if (max <= 0)
                return 100;

            return (int)Math.Clamp((long)Stats.GetOrZero(currentStat) * 100 / max, 0, 100);
        }

        /// <summary>
        /// Sets a vital's max and keeps the current value in step. With the old max known the current value scales by the
        /// exact new/old ratio and is left untouched when the max did not change: going through the whole-number percent
        /// stat dropped it to the nearest 1% of max on every rebase (17 HP at 1,700), which the client showed as
        /// "attacked with nanobots for 17 points of unknown damage" between heal ticks. The stored percent only seeds the
        /// first rebase (login), when there is no old max.
        /// </summary>
        protected bool RebaseVital(CharacterStat currentStat, CharacterStat maxStat, CharacterStat percentStat, int newMax)
        {
            // A first rebase may have processed a negative life modifier before a
            // calculated MaxHealth existed. Keep the base and bound the contribution.
            if (maxStat == CharacterStat.MaxHealth && newMax > 0
                && Stats.GetOrZero(maxStat, StatDetail.Bonus) < 1 - newMax)
                Stats.Set(maxStat, 1 - newMax, StatDetail.Bonus);

            // The max this vital was last scaled against. The live max stat cannot serve: the bonus pass runs before the
            // rebase, so it already carries the new gear / buff bonus and the ratio would come out at about 1.
            int current = Stats.Get(currentStat);
            if (!_vitalMaxes.TryGetValue(maxStat, out int oldMax) || oldMax <= 0 || StatCollection.IsUnset(current))
            {
                int percent = ResolveVitalPercent(percentStat, currentStat, maxStat);
                Stats.Set(maxStat, newMax, StatDetail.Base, dirty: true);
                _vitalMaxes[maxStat] = Stats.GetOrZero(maxStat);
                ApplyVitalFromPercent(currentStat, _vitalMaxes[maxStat], percent);
                return false;
            }

            Stats.Set(maxStat, newMax, StatDetail.Base, dirty: true);
            int max = Stats.GetOrZero(maxStat);
            _vitalMaxes[maxStat] = max;
            // Rounded down both ways, so swapping max-changing gear off and on can never gain a point; a full vital stays
            // full at the new max.
            long scaled = max == oldMax
                ? current
                : current >= oldMax
                    ? max
                    : (long)current * max / oldMax;
            int value = (int)Math.Clamp(scaled, 0, Math.Max(0, max));
            if (value == current)
                return max != oldMax;

            _applyingVitalFromPercent = true;
            try
            {
                Stats.Set(currentStat, value, StatDetail.Base, dirty: true);
            }
            finally
            {
                _applyingVitalFromPercent = false;
            }
            return max != oldMax;
        }

        /// <summary>Full max of each vital (MaxHealth, MaxNanoEnergy) as of its last rebase.</summary>
        readonly Dictionary<CharacterStat, int> _vitalMaxes = new();

        /// <summary>Sets current vital from an already-resolved 0–100 percent of <paramref name="newMax"/>.</summary>
        protected void ApplyVitalFromPercent(CharacterStat currentStat, int newMax, int percent)
        {
            int clampedPercent = Math.Clamp(percent, 0, 100);
            int value = newMax <= 0 ? 0 : (int)((long)newMax * clampedPercent / 100);
            if (value < 0)
                value = 0;
            else if (value > newMax)
                value = newMax;

            _applyingVitalFromPercent = true;
            try
            {
                Stats.Set(currentStat, value, StatDetail.Base, dirty: true);
            }
            finally
            {
                _applyingVitalFromPercent = false;
            }
        }


        #region Nano casting and buffs

        readonly List<Buff> _buffs = [];
        DateTime _nanoRechargeUntilUtc = DateTime.MinValue;
        int _nextNanoInstance;
        int _lastLandedNanoId;
        int _lastLandedTargetInstance;
        DateTime _lastLandedAtUtc = DateTime.MinValue;

        // Each relayed emote fans out to every nearby client, so cap how often one client can trigger it.
        const int SocialActionMinIntervalMilliseconds = 250;
        DateTime _lastSocialActionUtc = DateTime.MinValue;
        int _lastSocialActionRef;
        bool _hasRelayedSocialRef;

        // SocialActionCmd_t: the client executes only CommandState 1 and accepts AbstractAnimID 1..71.
        const int SocialActionExecuteState = 1;
        const int MinSocialAnimId = 1;
        const int MaxSocialAnimId = 0x47;

        /// <summary>Active NCU entries, oldest first.</summary>
        public IReadOnlyList<Buff> Buffs => _buffs;

        // Resolve only line membership for callers that have no other actor predicates bound.
        internal bool? ResolveNanoLineRequirement(ItemRequirement requirement)
        {
            Operator op = (Operator)requirement.Operator;
            if (op is not (Operator.HasRunningNanoLine or Operator.HasNotRunningNanoLine))
                return null;

            foreach (Buff buff in _buffs)
                if (buff.RequirementLines.Contains(requirement.Value))
                    return op == Operator.HasRunningNanoLine;
            return op == Operator.HasNotRunningNanoLine;
        }

        /// <summary>
        /// Requirement leaves a stat value cannot answer, read from this character's NCU: HasRunningNano /
        /// HasNotRunningNano (Value = nano id) and HasRunningNanoLine / HasNotRunningNanoLine (Value = nano line,
        /// matched against any of the running template's six lines). Null leaves every other leaf to the stat comparison.
        /// </summary>
        public virtual bool? ResolveRequirement(ItemRequirement requirement)
        {
            ArgumentNullException.ThrowIfNull(requirement);

            // Gamecode +68fa reads mode 3, +6f20 reads mode 2. The signed
            // threshold operators still use the caller's effective value.
            var stat = (CharacterStat)requirement.StatNumber;
            if ((Operator)requirement.Operator is Operator.EqualTo or Operator.Unequal
                && SkillCatalog.IsSkill(stat))
            {
                int points = (Operator)requirement.Operator == Operator.EqualTo
                    ? Stats.GetWithoutDerivedBonus(stat)
                    : Stats.Get(stat, StatDetail.Base);
                return ItemTemplate.EvaluateRequirement(StatCollection.Normalize(points), requirement);
            }

            // AMS (22) is not a stored stat: it is the attack rating the wielded weapon gives (Force Opponent 252313
            // picks its DoT tier by "OnCaster AMS GreaterThan 466").
            if (ItemTemplate.IsStatComparison(requirement) && (CharacterStat)requirement.StatNumber == CharacterStat.AMS)
                return ItemTemplate.EvaluateRequirement(DamageCalculator.ResolveAttackRating(this), requirement);

            int value = requirement.Value;
            return (Operator)requirement.Operator switch
            {
                Operator.HasRunningNano => _buffs.Any(buff => buff.Id == value),
                Operator.HasNotRunningNano => !_buffs.Any(buff => buff.Id == value),
                Operator.HasRunningNanoLine or Operator.HasNotRunningNanoLine => ResolveNanoLineRequirement(requirement),
                // Value = nano id among this character's uploaded nanos (a nano crystal's ToUse: HasNotFormula).
                Operator.HasFormula or Operator.HasNotFormula => RequirementPredicates.EvaluateFormula((Operator)requirement.Operator,
                    value, UploadedNanoIds.Contains(value), Playfield?.GetService<IItemTemplateCatalog>()),
                Operator.IsNpc => this is NpcCharacter,
                Operator.IsFlying => Motor.State == MovementState.Fly,
                Operator.IsFalling => Motor.IsFalling,
                RequirementPredicates.NpcFamilyOrFlag => this is NpcCharacter
                    && (Stats.GetOrZero(CharacterStat.NPCFamily, StatDetail.Base) == 90 || (Stats.GetOrZero(CharacterStat.NPCFlags, StatDetail.Base) & 2) != 0),
                RequirementPredicates.LandControlDistrict => DistrictFightModes.HasPositiveLandControlMax(this),
                // Gamecode.dll FUN_100065d8 case 0x70: fails when the playfield forbids flying
                // ("FlyingMustMeAllowedOnThePlayfield"). Hoverboards (Phasefront 281569), Yalmahas, wings. The server also
                // refuses indoors and in the Shadowlands (PlayfieldEntryFlags.IsFlyingAllowed).
                Operator.FlyingAllowed => PlayfieldEntryFlags.IsFlyingAllowed(Playfield?.MetaData),
                Operator.MustBeAbleToTeleport => this is Player player && RequirementPredicates.CanTeleport(player),
                _ => null
            };
        }

        /// <summary>NCU consumed by friendly buffs that use NCU; mirrored into CurrentNCU.</summary>
        public int UsedNcu { get; private set; }

        /// <summary>NCU capacity from MaxNCU. Always enforced for friendly buffs.</summary>
        public int MaxNcu => Stats.GetOrZero(CharacterStat.MaxNCU);

        /// <summary>Cast bar in flight, or null when idle.</summary>
        public PendingNanoCast? PendingCast { get; private set; }

        public bool IsCastingNano => PendingCast != null;

        /// <summary>
        /// CharState (434) as the client's state machine sets it (Gamecode.dll 0x1007c1c6): 0 CharIdle_t, 4 CharMove_t,
        /// 5 CharCastNano_t, 10 CharFight_t, 11 CharDie_t (7 CharTurn_t is not modelled). The client keeps one state
        /// and the latest transition wins; with no event order here, dead beats casting beats fighting beats moving.
        /// Runtime only, never sent: item criteria such as [CharState = 10] read it.
        /// </summary>
        /// <summary>
        /// The stats the client sets for itself on entering a playfield (Gamecode.dll FUN_1005975f), so requirements read
        /// the same values here: PlayfieldProxy (589) = playfield id, PlayfieldType (438) = dungeon | battle-station bits,
        /// ExpansionPlayfield (531) = 1 in the Shadowlands (<see cref="PlayfieldEntryFlags"/>). Runtime only (never
        /// stored) and not sent: the client keeps its own copy.
        /// </summary>
        protected override void OnEnteredPlayfield(ZoneEngine_New.Core.Playfield.Playfield playfield)
        {
            // Finite, non-NCU item hits are scoped to the original encounter.
            _detachedEffects?.RemoveAll(entry => entry.Source != null);
            // The resource playfield: in a proxy instance of a shop the client knows the shop, not the instance id.
            int id = playfield.ResourceId;
            Stats.Set(CharacterStat.PlayfieldProxy, id, StatDetail.Base);
            Stats.Set(CharacterStat.PlayfieldType, PlayfieldEntryFlags.PlayfieldType(id, playfield.MetaData), StatDetail.Base);
            Stats.Set(CharacterStat.ExpansionPlayfield, PlayfieldEntryFlags.ExpansionPlayfield(playfield.MetaData), StatDetail.Base);
        }

        public void SyncCharState()
        {
            int state = IsDead ? 11
                : IsCastingNano ? 5
                : FightingTarget.Instance != 0 ? 10
                : Motor.IsMoving ? 4
                : 0;
            if (Stats.Get(CharacterStat.CharState, StatDetail.Base) != state)
                Stats.Set(CharacterStat.CharState, state, StatDetail.Base);
        }

        /// <summary>
        /// NCU a buff has to fit into. NPCs are uncapped: their equipment and support nanos use catalog
        /// NCU costs larger than their MaxNCU (Uklesh 205608 → 205606), and most NPCs have MaxNCU 0.
        /// </summary>
        public int BuffNcuCapacity => this is NpcCharacter ? int.MaxValue : MaxNcu;

        /// <summary>RestrictAction bit that roots: the character cannot move while a buff carries it.</summary>
        public const int RestrictMovementBit = 4;

        /// <summary>
        /// Held in place: a running root holds RestrictAction with the movement bit (56216), and a running stun holds
        /// the Stun function (53122, no arguments: Neural Stunner 28625, Chains of Iron 30060, Stunned 128221).
        /// </summary>
        public bool IsRooted
            => HasBuffFunction(
                FunctionType.RestrictAction,
                spell => spell.TryReadInt(0, out int restricted) && (restricted & RestrictMovementBit) != 0)
                || HasBuffFunction(FunctionType.Stun);

        /// <summary>
        /// A running buff holds the Stun function (53122: Neural Stunner 28625, 211405): held in place, weapon bars and
        /// queued specials paused where they are, and no nano casts. Items and perks still work. Refreshed when buffs
        /// change (<see cref="OnBuffsChanged"/>, at once) and on every rebase (<see cref="ApplyBuffBonuses"/>, which
        /// covers buffs restored on login and zoning), so a tick reads one field.
        /// </summary>
        public bool IsStunned { get; private set; }

        /// <summary>A running Fear (53121) or Mind Control (53232) has taken the character's controls.</summary>
        public bool IsAiControlled => FearSource != null || HasBuffFunction(FunctionType.MindControl);

        internal Identity? FearSource { get; private set; }

        void RefreshControl()
        {
            IsStunned = HasBuffFunction(FunctionType.Stun);
            FearSource = null;
            for (int i = _buffs.Count - 1; i >= 0; i--)
            {
                var rows = _buffs[i].ModifierSpells;
                for (int j = 0; j < rows.Count; j++)
                    if (rows[j].Is(FunctionType.Fear))
                    {
                        FearSource = _buffs[i].Source;
                        return;
                    }
            }
            if (this is NpcCharacter npc)
                npc.Brain?.EndFlight();
        }

        /// <summary>RestrictAction bit that forbids fighting (e.g. 304935 Immortal).</summary>
        public const int RestrictFightingBit = 2;

        /// <summary>
        /// A running buff or a worn item holds RestrictAction with the fighting bit: this character cannot attack. Others
        /// can still attack it. Flight sets it (hoverboard 281569 and Sparrow Flight on OnUse, Yalmahas on OnWear, all
        /// RestrictAction [2]), as does 304935 Immortal. Refreshed on every rebase (<see cref="ApplyBuffBonuses"/>), which
        /// buff changes and equipping both trigger, so it lifts when the buff ends or the item comes off.
        /// </summary>
        public bool CombatRestricted { get; private set; }

        bool HasCombatRestriction
            => HasBuffFunction(FunctionType.RestrictAction, RestrictsFighting)
                || HasWornFunction(FunctionType.RestrictAction, RestrictsFighting);

        internal static bool RestrictsFighting(ItemSpell spell)
            => spell.TryReadInt(0, out int restricted) && (restricted & RestrictFightingBit) != 0;

        /// <summary>
        /// Percent chance to resist a hostile nano. Add eligible buff, equipment and trained
        /// rank contributions for this strain before clamping the combined result.
        /// </summary>
        public int NanoStrainResistPercent(int strain)
        {
            if (strain <= 0)
                return 0;

            int total = 0;
            for (int i = 0; i < _buffs.Count; i++)
                total += StrainResist(_buffs[i].ModifierSpells, strain);

            if (WornItems() is { } worn)
            {
                foreach (Item item in worn)
                {
                    if (item.SpellList.TryGetValue(EventType.OnWear, out List<ItemSpell>? spells))
                        total += StrainResist(spells, strain);
                }
            }

            if (_fieldModifiers != null && !IsDead && Playfield != null)
                foreach (var entry in _fieldModifiers)
                    if (ReferenceEquals(entry.Key.Source.Playfield, Playfield))
                        total += StrainResist(entry.Value, strain);

            if (this is Player player)
                total += player.TrainedStrainResist(strain);

            return Math.Clamp(total, 0, 100);
        }

        /// <summary>Rolls <see cref="NanoStrainResistPercent"/>: true when a hostile nano of <paramref name="strain"/> is resisted.</summary>
        public bool ResistsNanoStrain(int strain)
            => ResistsNanoStrain(strain, null);

        internal bool ResistsNanoStrain(int strain, Func<int>? roll)
            => ProcRules.RollPercent(NanoStrainResistPercent(strain), roll);

        protected int StrainResist(IReadOnlyList<ItemSpell> spells, int strain)
        {
            int total = 0;
            for (int s = 0; s < spells.Count; s++)
            {
                if (spells[s].Is(FunctionType.ResistNanoStrain)
                    && spells[s].TryReadInt(0, out int resisted) && resisted == strain
                    && spells[s].TryReadInt(1, out int percent)
                    && (spells[s].Requirements.Count == 0
                        || ItemTemplate.MeetsRequirements(spells[s].Requirements, stat => Stats.Get(stat), ResolveRequirement)))
                    total += percent;
            }

            return total;
        }

        /// <summary>Equipped items: a hydrated player's worn items or an NPC's equipment; null for anything else.</summary>
        IEnumerable<Item>? WornItems() => this switch
        {
            Player player when player.Inventory.IsHydrated => player.Inventory.WornItems(),
            NpcCharacter npc => npc.Equipment.Content.Values,
            _ => null
        };

        /// <summary>An equipped item's OnWear holds <paramref name="function"/> (matching <paramref name="match"/>).</summary>
        bool HasWornFunction(FunctionType function, Func<ItemSpell, bool> match)
        {
            IEnumerable<Item>? worn = WornItems();
            if (worn == null)
                return false;

            foreach (Item item in worn)
            {
                if (!item.SpellList.TryGetValue(EventType.OnWear, out List<ItemSpell>? spells))
                    continue;
                for (int s = 0; s < spells.Count; s++)
                {
                    if (spells[s].Is(function) && match(spells[s]))
                        return true;
                }
            }

            return false;
        }

        /// <summary>A running buff holds Pacify (e.g. 100429 Wandering Mind): no aggression, no hate.</summary>
        public bool IsPacified => HasBuffFunction(FunctionType.Pacify);

        bool HasBuffFunction(FunctionType function, Func<ItemSpell, bool>? match = null)
        {
            for (int i = 0; i < _buffs.Count; i++)
            {
                IReadOnlyList<ItemSpell> spells = _buffs[i].ModifierSpells;
                for (int s = 0; s < spells.Count; s++)
                {
                    if (spells[s].Is(function) && (match == null || match(spells[s])))
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Rolls each running buff's break chance for <paramref name="cause"/> and strips the ones that
        /// break: a connecting weapon strike, a hostile nano hit, or a debuff landing (not <paramref name="except"/>).
        /// Breaking anything puts <paramref name="aggressor"/> straight on an NPC's hate list.
        /// </summary>
        public void RollBuffBreaks(BuffBreakCause cause, Character aggressor, Buff? except = null)
            => RollBuffBreaks(cause, aggressor, except, null);

        internal void RollBuffBreaks(BuffBreakCause cause, Character aggressor, Buff? except, Func<int>? roll)
        {
            if (_buffs.Count == 0)
                return;

            CharacterStat chanceStat = cause switch
            {
                BuffBreakCause.Attack => CharacterStat.ChanceOfUse,
                BuffBreakCause.SpellAttack => CharacterStat.ChanceOfBreakOnSpellAttack,
                _ => CharacterStat.ChanceOfBreakOnDebuff
            };

            List<int>? broken = null;
            for (int i = 0; i < _buffs.Count; i++)
            {
                Buff buff = _buffs[i];
                if (ReferenceEquals(buff, except) || !buff.Stats.TryGetValue(chanceStat, out int chance))
                    continue;

                chance = StatCollection.Normalize(chance);
                if (ProcRules.RollPercent(chance, roll))
                    (broken ??= new List<int>()).Add(buff.Id);
            }

            if (broken == null)
                return;

            for (int i = 0; i < broken.Count; i++)
                NanoRuntime.TryStripNano(this, broken[i]);

            if (this is NpcCharacter npc && !ReferenceEquals(aggressor, this) && !aggressor.IsDead)
                npc.Brain?.AddThreatFrom(aggressor, Ai.NpcAiRules.ProximityHate);
        }

        public bool IsInNanoRecharge(DateTime nowUtc) => nowUtc < _nanoRechargeUntilUtc;

        public void BeginNanoCast(PendingNanoCast cast)
        {
            ArgumentNullException.ThrowIfNull(cast);
            PendingCast = cast;
            ResetChargingAttacks();
        }

        /// <summary>
        /// Starting a nano cast empties every attack bar that is charging, as live does: after the cast the weapons charge
        /// a full attack again instead of swinging at once (cast weaving). A bar that is recharging after a swing keeps
        /// its progress.
        /// </summary>
        void ResetChargingAttacks()
        {
            foreach (CharacterWeapon weapon in Weapons.Values)
            {
                if (weapon != null && weapon.State == WeaponState.Attacking)
                    weapon.ResetAttack();
            }
        }

        /// <summary>
        /// Drops a cast bar in flight. An interrupted cast never charges nano and never starts
        /// a recharge lockout, so spam-cancelling a cast buys nothing. Callers that need the
        /// client cast bar cleared should go through <see cref="NanoRuntime.InterruptCast"/>.
        /// </summary>
        public void CancelNanoCast() => PendingCast = null;

        /// <summary>
        /// Post-cast lockout before the next nano. Caster-wide rather than per-nano, a UTC
        /// deadline rather than a countdown, and never persisted: a relog clears it.
        /// It does not gate weapon attacks or specials.
        /// </summary>
        public void StartNanoRecharge(int centiseconds, DateTime nowUtc)
        {
            if (centiseconds <= 0)
                return;

            _nanoRechargeUntilUtc = nowUtc.AddMilliseconds(centiseconds * 10L);
            NanoRechargeLength = TimeSpan.FromMilliseconds(centiseconds * 10L);
        }

        /// <summary>When the running nano recharge ends (in the past when none runs).</summary>
        public DateTime NanoRechargeUntilUtc => _nanoRechargeUntilUtc;

        /// <summary>The length of the last nano recharge started.</summary>
        public TimeSpan NanoRechargeLength { get; private set; }

        public void ClearNanoRecharge()
        {
            // Module API 1.6: a recharge still running (revive) ends Cleared rather than Expired.
            if (_nanoRechargeUntilUtc > DateTime.UtcNow)
                ClearModuleLockEnd(CooldownKind.NanoRecharge, 0);
            _nanoRechargeUntilUtc = DateTime.MinValue;
        }

        /// <summary>
        /// Client often emits CastNano + CastNanoSpell (or duplicates) for one click. A second
        /// land of the same nano on the same target inside this window is treated as a no-op.
        /// </summary>
        public const int DuplicateNanoLandWindowMilliseconds = 500;

        public void RememberNanoLanded(int nanoId, Identity target, DateTime nowUtc)
        {
            _lastLandedNanoId = nanoId;
            _lastLandedTargetInstance = target.Instance == 0 ? Identity.Instance : target.Instance;
            _lastLandedAtUtc = nowUtc;
        }

        public bool IsDuplicateRecentNanoLand(int nanoId, Identity target, DateTime nowUtc)
        {
            if (_lastLandedNanoId != nanoId)
                return false;

            int targetInstance = target.Instance == 0 ? Identity.Instance : target.Instance;
            if (_lastLandedTargetInstance != targetInstance)
                return false;

            return (nowUtc - _lastLandedAtUtc).TotalMilliseconds < DuplicateNanoLandWindowMilliseconds;
        }

        /// <summary>
        /// Claims a nano land for this window. Returns false when the same nano/target already
        /// landed recently so duplicate Complete paths do not spend nano or hit the wire twice.
        /// </summary>
        public bool TryClaimNanoLand(int nanoId, Identity target, DateTime nowUtc)
        {
            if (IsDuplicateRecentNanoLand(nanoId, target, nowUtc))
                return false;

            RememberNanoLanded(nanoId, target, nowUtc);
            return true;
        }

        /// <summary>
        /// Runs the strain / stacking / NCU gate and lands <paramref name="spell"/> when it passes.
        /// <paramref name="replaced"/> lists the entries this buff pushed out (several when it covers more than one
        /// nano line), which the caller still has to announce as removed.
        /// </summary>
        public BuffApplyDecision TryApplyBuff(
            NanoSpell spell,
            Identity source,
            DateTime nowUtc,
            out Buff? applied,
            out IReadOnlyList<Buff> replaced)
            => TryApplyBuff(spell, source, nowUtc, out applied, out replaced, announceAdmission: null);

        /// <summary>Publishes optional cast packets after admission and before applying effects.</summary>
        internal BuffApplyDecision TryApplyBuff(
            NanoSpell spell,
            Identity source,
            DateTime nowUtc,
            out Buff? applied,
            out IReadOnlyList<Buff> replaced,
            Action? announceAdmission,
            Action<IReadOnlyList<ActiveNanoRecord>>? persistAdmission = null)
        {
            ArgumentNullException.ThrowIfNull(spell);

            applied = null;
            if (!Buff.CanBindScaled(spell, this))
            {
                replaced = [];
                return BuffApplyDecision.RefusedInvalidModifier;
            }

            BuffApplyDecision decision = BuffApplyRules.Evaluate(spell, _buffs, BuffNcuCapacity, out replaced);
            if (decision != BuffApplyDecision.Apply && decision != BuffApplyDecision.Replace)
                return decision;

            Buff? prepared = null;
            if (persistAdmission != null)
            {
                prepared = Buff.Create(spell, source, _nextNanoInstance + 1, nowUtc);
                var snapshot = new List<ActiveNanoRecord>(_buffs.Count + 1);
                foreach (Buff buff in _buffs)
                {
                    if (!replaced.Contains(buff))
                        snapshot.Add(ActiveNanoSnapshot(buff, buff.ExpiresAtUtc.Ticks));
                }

                snapshot.Add(ActiveNanoSnapshot(prepared, prepared.ExpiresAtUtc.Ticks));
                persistAdmission(snapshot);
            }

            announceAdmission?.Invoke();
            for (int i = 0; i < replaced.Count; i++)
            {
                _buffs.Remove(replaced[i]);
                RevokeAbsorbs(replaced[i]);
            }

            _nextNanoInstance++;
            applied = prepared ?? Buff.Create(spell, source, _nextNanoInstance, nowUtc);
            AttachBuff(applied, replaced.Count != 0);
            GrantAbsorbs(applied);

            OnBuffsChanged();
            return decision;
        }

        /// <summary>Commits the complete paid basket before changing any live NCU entries.</summary>
        internal bool TryApplyPaidBuffBatch(
            IReadOnlyList<NanoSpell> spells,
            Identity source,
            DateTime nowUtc,
            Action<IReadOnlyList<ActiveNanoRecord>> persistAdmission,
            out IReadOnlyList<(Buff Applied, IReadOnlyList<Buff> Replaced)> changes)
        {
            changes = [];
            if (spells.Count == 0)
                return false;

            var planned = new List<(Buff Applied, IReadOnlyList<Buff> Replaced)>(spells.Count);
            var leaving = new HashSet<Buff>();
            int nextInstance = _nextNanoInstance;
            foreach (NanoSpell spell in spells)
            {
                if (!Buff.CanBindScaled(spell, this))
                    return false;
                if (planned.Any(change => change.Applied.Id == spell.Id || spell.SharesStackingLine(change.Applied)))
                    return false;

                // Check stacking against the original NCU so another purchase cannot clear a stronger running nano.
                // The combined capacity check uses the final NCU set below.
                BuffApplyDecision decision = BuffApplyRules.Evaluate(spell, _buffs, int.MaxValue, out var replaced);
                if (decision is not (BuffApplyDecision.Apply or BuffApplyDecision.Replace))
                    return false;

                var removed = new List<Buff>(replaced.Count);
                foreach (Buff previous in replaced)
                {
                    if (leaving.Add(previous))
                        removed.Add(previous);
                }

                planned.Add((Buff.Create(spell, source, ++nextInstance, nowUtc), removed));
            }

            Buff[] projected = _buffs.Where(buff => !leaving.Contains(buff))
                .Concat(planned.Select(change => change.Applied)).ToArray();
            if (planned.Any(change => change.Applied.ConsumesNcu)
                && projected.Sum(buff => buff.ConsumesNcu ? (long)buff.NcuCost : 0) > BuffNcuCapacity)
                return false;

            persistAdmission(projected.Select(buff => ActiveNanoSnapshot(buff, buff.ExpiresAtUtc.Ticks)).ToArray());

            foreach (Buff previous in leaving)
            {
                _buffs.Remove(previous);
                RevokeAbsorbs(previous);
            }
            foreach (var change in planned)
            {
                AttachBuff(change.Applied, leaving.Count != 0);
                GrantAbsorbs(change.Applied);
            }

            _nextNanoInstance = nextInstance;
            OnBuffsChanged();
            changes = planned;
            return true;
        }

        /// <summary>
        /// Puts a persisted buff back in NCU at login. Skips strain and NCU checks: the set was
        /// already legal when it was stored, and an expired deadline is dropped by the caller.
        /// </summary>
        public Buff? TryRestoreBuff(NanoSpell spell, Identity source, int nanoInstance, DateTime expiresAtUtc)
        {
            ArgumentNullException.ThrowIfNull(spell);

            if (!spell.IsBuff || TryGetBuff(spell.Id, out _))
                return null;

            Buff buff = Buff.Restore(spell, source, nanoInstance, expiresAtUtc);
            if (buff.NeedsModifierSnapshot())
            {
                // The first restored entry can arrive before any equipped/trickle pass.
                RebaseStats();
                if (!Buff.CanBindScaled(spell, this))
                    return null;
            }
            AttachBuff(buff);
            if (nanoInstance > _nextNanoInstance)
                _nextNanoInstance = nanoInstance;

            OnBuffsChanged(restoring: true);
            return buff;
        }

        /// <summary>
        /// Brings <paramref name="buff"/>'s end forward by <paramref name="amount"/> (ReduceNanoStrainDuration). The
        /// caller removes it instead when that would run it out.
        /// </summary>
        public void ShortenBuff(Buff buff, TimeSpan amount)
        {
            ArgumentNullException.ThrowIfNull(buff);
            if (!_buffs.Contains(buff))
                return;

            buff.Shorten(amount);
            OnBuffsChanged();
        }

        public bool TryGetBuff(int nanoId, out Buff? buff)
        {
            for (int i = 0; i < _buffs.Count; i++)
            {
                if (_buffs[i].Id != nanoId)
                    continue;

                buff = _buffs[i];
                return true;
            }

            buff = null;
            return false;
        }

        public BuffRemovalOutcome TryRemoveBuff(int nanoId, BuffRemovalReason reason, out Buff? removed)
        {
            removed = null;
            if (!TryGetBuff(nanoId, out Buff? buff) || buff == null)
                return BuffRemovalOutcome.NotFound;

            if (!buff.TryCancel(reason))
                return BuffRemovalOutcome.NotCancellable;

            _buffs.Remove(buff);
            RevokeAbsorbs(buff);
            removed = buff;
            OnBuffsChanged();
            return BuffRemovalOutcome.Removed;
        }

        /// <summary>
        /// Empties NCU. Used by death and playfield exit, which ignore
        /// <see cref="ItemTemplate.CanCancel"/>.
        /// </summary>
        public List<Buff> RemoveAllBuffs(BuffRemovalReason reason)
        {
            if (_buffs.Count == 0)
                return [];

            var removed = new List<Buff>(_buffs);
            _buffs.Clear();
            for (int i = 0; i < removed.Count; i++)
                RevokeAbsorbs(removed[i]);
            OnBuffsChanged();
            return removed;
        }

        /// <summary>Removes and returns every buff <paramref name="match"/> selects. Ignores <see cref="ItemTemplate.CanCancel"/>.</summary>
        public List<Buff> RemoveBuffs(Func<Buff, bool> match)
        {
            ArgumentNullException.ThrowIfNull(match);
            List<Buff>? removed = null;
            for (int i = _buffs.Count - 1; i >= 0; i--)
            {
                if (!match(_buffs[i]))
                    continue;

                removed ??= [];
                removed.Add(_buffs[i]);
                _buffs.RemoveAt(i);
                RevokeAbsorbs(removed[^1]);
            }

            if (removed == null)
                return [];

            OnBuffsChanged();
            return removed;
        }

        /// <summary>Removes and returns every buff whose deadline has passed.</summary>
        public List<Buff> DrainExpiredBuffs(DateTime nowUtc)
        {
            List<Buff>? expired = null;
            for (int i = _buffs.Count - 1; i >= 0; i--)
            {
                if (!_buffs[i].IsExpired(nowUtc))
                    continue;

                expired ??= [];
                expired.Add(_buffs[i]);
                _buffs.RemoveAt(i);
                RevokeAbsorbs(expired[^1]);
            }

            if (expired == null)
                return [];

            OnBuffsChanged();
            return expired;
        }

        void OnBuffsChanged(bool restoring = false)
        {
            SyncUsedNcu();
            if (this is Player player)
                player.RefreshNanoActions(restoring);
            else if (this is NpcCharacter npc)
                npc.RefreshSpawnProtection();
            bool wasStunned = IsStunned;
            RefreshControl();
            CombatRestricted = HasCombatRestriction;
            // A stun landing ends a cast in flight there and then. Left to run out, the bar's InterruptNanoCasting came
            // during the stun, and the client could stay in the cast animation after it.
            if (IsStunned && !wasStunned)
                NanoRuntime.InterruptCast(this);
            // A root or stun holds the character the moment it lands, not when the queued rebase gets to it: the body
            // would otherwise keep running on the last held input while its client already stands still.
            if (IsRooted)
                StopInPlace();
            _pendingBuffRebase = true;
            MarkRebaseDirty();
            SnapshotActiveNanosForPersistence();
        }

        // Finite rows without an active NCU owner. Only cancellation assignments
        // can outlive an external source.
        List<(ItemTemplate Owner, Buff.PeriodicEffect Effect, WeakReference<Character>? Source)>? _detachedEffects;

        // An item's remaining hits stay on the admitted recipient. A later target switch
        // cannot redirect them. Neither a recycled actor id nor a new zone inherits them.
        internal void ScheduleItemHits(ItemTemplate item, ItemSpell row, Character source, DateTime nowUtc)
        {
            if (IsDead || source.IsDead || Playfield == null || !ReferenceEquals(Playfield, source.Playfield))
                return;
            (_detachedEffects ??= new()).Add((item, new Buff.PeriodicEffect(row, row.TickCount - 1,
                nowUtc.AddTicks(Buff.ModifierIntervalTicks(row))), new WeakReference<Character>(source)));
        }

        internal void ScheduleSpawnAura(ItemTemplate item, ItemSpell row, DateTime nowUtc)
            => (_detachedEffects ??= new()).Add((item, new Buff.PeriodicEffect(row, 1,
                nowUtc.AddTicks(Buff.FirstDelayTicks(row))), new WeakReference<Character>(this)));

        internal void RunCancellationEffects(Buff removed, DateTime nowUtc)
        {
            if (this is not Player player || !removed.SpellList.TryGetValue(EventType.OnCancel, out var rows))
                return;
            if (removed.BonusesApplied)
                SettleBuffBonuses();
            foreach (var row in rows)
            {
                if (row.Is(FunctionType.SystemText))
                {
                    removed.SendEventText(player, row);
                    continue;
                }
                if (!row.Is(FunctionType.Set) || row.TickCount < 1
                    || (ItemTarget)row.Target is not (ItemTarget.User or ItemTarget.Wearer))
                    continue;

                int remaining = row.TickCount;
                long first = Buff.FirstDelayTicks(row);
                if (first == 0)
                {
                    removed.ApplyHolderSet(this, row);
                    remaining--;
                    first = Buff.ModifierIntervalTicks(row);
                }
                if (remaining > 0)
                    (_detachedEffects ??= new()).Add((removed, new Buff.PeriodicEffect(row, remaining,
                        nowUtc.AddTicks(first)), null));
            }
        }

        protected bool HasPendingHealthDamage()
        {
            for (int i = 0; i < _buffs.Count; i++)
                if (_buffs[i].HasPendingHealthDamage())
                    return true;
            if (_detachedEffects != null)
                foreach (var effect in _detachedEffects)
                    if (effect.Source != null && effect.Effect.IsPendingHealthDamage)
                        return true;
            return false;
        }

        internal void ClearDetachedEffects() => _detachedEffects = null;

        internal void TickDetachedEffects(DateTime nowUtc)
        {
            if (_detachedEffects == null)
                return;
            if (IsDead)
            {
                ClearDetachedEffects();
                return;
            }
            var pending = _detachedEffects;
            int count = pending.Count;
            for (int i = 0; i < count; i++)
            {
                var (owner, effect, origin) = pending[i];
                if (effect.NextUtc > nowUtc)
                    continue;
                // Retire missed pulses without bursting them or extending the penalty.
                // A one-shot cast becomes due on the next eligible tick, even if the tick is longer than its delay.
                long interval = owner.SpawnAura == null ? Buff.ModifierIntervalTicks(effect.Spell) : 0;
                long elapsed = interval > 0 ? (nowUtc - effect.NextUtc).Ticks / interval : 0;
                if (elapsed >= effect.Remaining)
                {
                    effect.Remaining = 0;
                    continue;
                }
                if (origin == null)
                    owner.ApplyHolderSet(this, effect.Spell);
                else
                {
                    if (Playfield is not { } field || !origin.TryGetTarget(out var source) || source.IsDead
                        || !ReferenceEquals(field, source.Playfield)
                        || !field.GetRequiredService<DynelRegistry>().TryGet(source.Identity, out var live)
                        || !ReferenceEquals(source, live))
                    {
                        effect.Remaining = 0;
                        continue;
                    }

                    ItemUseFunctions.TryExecute(owner.Id, this, source, effect.Spell,
                        field.GetRequiredService<IInventoryRepository>(), field.GetRequiredService<IItemBuilder>(),
                        isTick: true, sourceTemplate: owner, effectUtc: nowUtc);
                    if (IsDead || !ReferenceEquals(pending, _detachedEffects))
                        return;
                }
                effect.Remaining -= (int)elapsed + 1;
                effect.NextUtc = effect.NextUtc.AddTicks((elapsed + 1) * interval);
            }
            _detachedEffects.RemoveAll(entry => entry.Effect.Remaining == 0);
            if (_detachedEffects.Count == 0)
                ClearDetachedEffects();
        }

        // A playfield queues rebases. A new modifier may need its predecessor's
        // result before that queue drains, especially on a same-line refresh.
        bool _pendingBuffRebase;

        void AttachBuff(Buff buff, bool replacing = false)
        {
            if (buff.NeedsModifierSnapshot())
            {
                if ((_pendingBuffRebase || replacing) && buff.ReadsPriorBonuses())
                    RebaseStats();
                buff.BindModifiers(this);
            }
            _buffs.Add(buff);
            _pendingBuffRebase = true;
        }

        internal void SettleBuffBonuses()
        {
            if (_pendingBuffRebase)
                RebaseStats();
        }

        internal void AdmitTimedModifier(Buff buff, ItemSpell spell)
        {
            // An assignment replaces only this entry's remaining pool.
            if (spell.Is(FunctionType.ChangeVariable) && spell.Requirements.Count == 0
                && spell.TryReadInt(0, out int key) && Buff.IsAbsorbPool((CharacterStat)key)
                && spell.TryReadInt(1, out int amount) && amount > 0)
            {
                AssignAbsorb(buff, (CharacterStat)key, amount);
                return;
            }

            SettleBuffBonuses();
            if (buff.AdmitModifier(this, spell))
            {
                _pendingBuffRebase = true;
                MarkRebaseDirty();
            }
        }

        void SyncUsedNcu()
        {
            int used = 0;
            for (int i = 0; i < _buffs.Count; i++)
            {
                if (_buffs[i].ConsumesNcu)
                    used += _buffs[i].NcuCost;
            }

            if (used == UsedNcu)
                return;

            UsedNcu = used;
            Stats.Set(CharacterStat.CurrentNCU, used, StatDetail.Base, dirty: true);
        }

        readonly object _activeNanoDirtyGate = new();
        List<ActiveNanoRecord>? _dirtyActiveNanos;

        public bool HasDirtyActiveNanos
        {
            get
            {
                lock (_activeNanoDirtyGate)
                    return _dirtyActiveNanos != null;
            }
        }

        /// <summary>
        /// Snapshots NCU for the write-behind flush, which runs off the tick thread and so must
        /// never walk the live buff list. Only players persist NCU.
        /// </summary>
        void SnapshotActiveNanosForPersistence() => SnapshotActiveNanosForPersistence(paused: false);

        /// <summary>Moving to another zone instance: buffs keep running, so NCU is saved with each buff's deadline.</summary>
        public void SnapshotActiveNanosForTransfer() => SnapshotActiveNanosForPersistence(paused: false);

        /// <summary>
        /// Logging out: NCU is saved with each buff's remaining lifetime instead of its deadline, so buffs do not run
        /// while the character is offline (<see cref="ActiveNanoRecord.ResolveExpiry"/>). Call before the final flush.
        /// </summary>
        public void SnapshotActiveNanosForLogout() => SnapshotActiveNanosForPersistence(paused: true);

        void SnapshotActiveNanosForPersistence(bool paused)
        {
            if (this is not Player player)
                return;

            DateTime nowUtc = DateTime.UtcNow;
            var snapshot = new List<ActiveNanoRecord>(_buffs.Count);
            for (int i = 0; i < _buffs.Count; i++)
            {
                Buff buff = _buffs[i];
                if (paused && buff.IsExpired(nowUtc))
                    continue;

                snapshot.Add(ActiveNanoSnapshot(buff, paused
                    ? ActiveNanoRecord.Paused(buff.ExpiresAtUtc - nowUtc)
                    : buff.ExpiresAtUtc.Ticks));
            }

            lock (_activeNanoDirtyGate)
                _dirtyActiveNanos = snapshot;

            Playfield?.GetService<InventoryFlushService>()?.NotifyDirty(player);
        }

        static ActiveNanoRecord ActiveNanoSnapshot(Buff buff, long expiresAtUtcTicks) => new()
        {
            NanoId = buff.Id,
            Strain = buff.NanoStrain,
            NanoInstance = buff.NanoInstance,
            DurationCentiseconds = buff.DurationCentiseconds,
            ExpiresAtUtcTicks = expiresAtUtcTicks
        };

        /// <summary>Takes ownership of the pending NCU snapshot; null when nothing changed.</summary>
        public List<ActiveNanoRecord>? TakeDirtyActiveNanos()
        {
            lock (_activeNanoDirtyGate)
            {
                List<ActiveNanoRecord>? snapshot = _dirtyActiveNanos;
                _dirtyActiveNanos = null;
                return snapshot;
            }
        }

        /// <summary>
        /// Returns a failed snapshot for a later retry. A newer snapshot wins: it already
        /// describes the current NCU set.
        /// </summary>
        public void RestoreDirtyActiveNanos(List<ActiveNanoRecord>? snapshot)
        {
            if (snapshot == null)
                return;

            lock (_activeNanoDirtyGate)
                _dirtyActiveNanos ??= snapshot;
        }

        /// <summary>
        /// NCU entries for a spawn packet, so a client that just gained visibility sees the same
        /// buffs and remaining durations as one that watched them land.
        /// </summary>
        protected ActiveNano[] BuildActiveNanos()
        {
            if (_buffs.Count == 0)
                return [];

            DateTime nowUtc = DateTime.UtcNow;
            var nanos = new ActiveNano[_buffs.Count];
            for (int i = 0; i < _buffs.Count; i++)
            {
                Buff buff = _buffs[i];
                int remaining = buff.RemainingCentiseconds(nowUtc);
                nanos[i] = new ActiveNano
                {
                    NanoIdentity = new Identity
                    {
                        Type = IdentityType.NanoProgram,
                        Instance = buff.Id
                    },
                    NanoInstance = buff.NanoInstance,
                    Time1 = remaining,
                    Time2 = remaining
                };
            }

            return nanos;
        }

        /// <summary>
        /// Adds active buff bonuses. Runs at the end of a rebase, after the equipment pass has
        /// cleared bonuses, so buffs never need an inverse operation when they drop.
        /// </summary>
        protected void ApplyBuffBonuses()
        {
            ApplyBuffStatBonuses(Stats);
            _pendingBuffRebase = false;

            CombatRestricted = HasCombatRestriction;
            RefreshControl();

            // Every buff change rebases, so a root landing stops the character here.
            if (IsRooted)
                StopForRoot();
        }

        // Entries are keyed by the live source, not the template or reusable
        // identity. Keep personal and nearby grants from the same object distinct.
        Dictionary<(StaticDynel Source, EventType Event), ItemSpell[]>? _fieldModifiers;

        internal void HoldField(StaticDynel source, EventType trigger, ItemSpell[] rows)
        {
            if ((_fieldModifiers ??= new()).TryAdd((source, trigger), rows))
                MarkRebaseDirty();
        }

        internal void ReleaseField(StaticDynel source, EventType trigger)
        {
            if (_fieldModifiers?.Remove((source, trigger)) != true)
                return;
            if (_fieldModifiers.Count == 0)
                _fieldModifiers = null;
            MarkRebaseDirty();
        }

        protected void ApplyBuffStatBonuses(StatCollection stats)
        {
            ResetVisualProfession(stats);
            if (_fieldModifiers != null && !IsDead)
                foreach (var entry in _fieldModifiers)
                    if (Playfield != null && ReferenceEquals(entry.Key.Source.Playfield, Playfield))
                        StatModifierSpells.Apply(entry.Value, stats);
            for (int i = 0; i < _buffs.Count; i++)
            {
                StatModifierSpells.Apply(_buffs[i].ModifierSpells, stats);
                if (ReferenceEquals(stats, Stats))
                    _buffs[i].BonusesApplied = true;
            }
        }

        protected Action<StatCollection> CaptureProgressionBonuses()
        {
            var modifiers = _buffs.Select(buff => buff.ModifierSpells.ToArray()).ToArray();
            var timed = _timedEffects.ToArray();
            var fields = _fieldModifiers?.Values.ToArray();
            return stats =>
            {
                ResetVisualProfession(stats);
                if (fields != null)
                    foreach (var rows in fields)
                        StatModifierSpells.Apply(rows, stats);
                foreach (var spells in modifiers)
                    StatModifierSpells.Apply(spells, stats);
                foreach (TimedStatEffect effect in timed)
                    stats.AddBonus(effect.Stat, effect.Amount, dirty: true);
            };
        }

        private static void ResetVisualProfession(StatCollection stats)
        {
            // VisualProfession shows the real profession unless a buff (e.g. False Profession) changes it.
            int profession = stats.GetOrZero(CharacterStat.Profession, StatDetail.Base);
            if (stats.Get(CharacterStat.VisualProfession, StatDetail.Base) != profession)
                stats.Set(CharacterStat.VisualProfession, profession, StatDetail.Base, dirty: true);
        }

        /// <summary>
        /// Wipes movement flags, path and speed. An NPC settles its FollowTarget; a player that was
        /// moving is shown to observers as a full stop at the held position.
        /// </summary>
        void StopForRoot() => StopInPlace();

        /// <summary>
        /// Stops the character where it stands (root, a player's disconnect, a reconnect): no input flags, path or
        /// speed left, and observers see a full stop if it was moving.
        /// </summary>
        public void StopInPlace()
        {
            if (this is NpcCharacter npc)
                npc.Brain?.StopPathing();

            if (!Motor.StopForRoot() || !IsPlayer)
                return;

            Cell?.Announce(
                new CharDCMoveMessage
                {
                    Identity = Identity,
                    Unknown = 0x00,
                    MoveType = (byte)MovementAction.FullStop,
                    Heading = new MsgQuaternion { X = Rotation.xf, Y = Rotation.yf, Z = Rotation.zf, W = Rotation.wf },
                    Coordinates = new MsgVector3 { X = Position.xf, Y = Position.yf, Z = Position.zf },
                    Unknown1 = 0,
                    AuxA = 0,
                    AuxB = 0
                },
                this);
        }

        /// <summary>
        /// Requests a stat rebase at the next safe point in the tick. Batched so a burst of buff
        /// changes recomputes bonuses once. Playfield-less characters rebase inline.
        /// </summary>
        public void MarkRebaseDirty()
        {
            Playfield? playfield = Playfield;
            if (playfield == null)
            {
                RebaseStats();
                return;
            }

            playfield.QueueRebase(this);
        }

        #endregion

        public abstract void Rebase();

        /// <summary>
        /// After a stat rebase: this character's pets take its (possibly changed) run speed. Rebases are where
        /// buffs and equipment land, so that is the only time the owner's speed can change.
        /// </summary>
        protected void SyncPetRunSpeeds()
        {
            foreach (NpcCharacter pet in OwnedPets.All)
            {
                if (Pets.PetService.MatchOwnerRunSpeed(pet, this))
                    pet.FlushDirtyStats();
            }
        }

        /// <summary>
        /// Recomputes the bonus layer and anything derived from it, without touching weapons.
        /// Buff changes take this path: re-arming would reset swing timers mid-fight.
        /// </summary>
        public abstract void RebaseStats();

        public abstract void RebaseWeapons();

        protected static double NormalizeDelayCentisecondsToSeconds(int delayCentiseconds, double fallbackSeconds)
        {
            if (delayCentiseconds <= 0)
                return fallbackSeconds;
            if (delayCentiseconds > 500)
                delayCentiseconds = 100;
            return Math.Max(0.05, delayCentiseconds / 100.0);
        }

        protected void ArmFromItem(WeaponSlot slot, Item item, int wireSlot = -1, string? sawHash = null)
        {
            ArgumentNullException.ThrowIfNull(item);

            var weapon = new CharacterWeapon
            {
                Item = item,
                WireSlot = wireSlot
            };

            if (wireSlot >= 0 && TryPackSawHash(sawHash, out int tag, out string tagName))
            {
                weapon.SawTag = tag;
                weapon.SawTagName = tagName;
            }

            weapon.ConfigureBaseSpeeds(
                NormalizeDelayCentisecondsToSeconds(
                    item.GetStat(CharacterStat.AttackDelay),
                    CharacterWeapon.DefaultAttackSpeedSeconds),
                NormalizeDelayCentisecondsToSeconds(
                    item.GetStat(CharacterStat.RechargeDelay),
                    CharacterWeapon.DefaultRechargeSpeedSeconds));
            SetWeapon(slot, weapon);
        }

        /// <summary>Packs a 4-char SAW hash (e.g. SIW1) into the AttackInfo/SAW int + name.</summary>
        protected static bool TryPackSawHash(string? hash, out int tag, out string tagName)
        {
            tag = 0;
            tagName = string.Empty;
            if (string.IsNullOrWhiteSpace(hash))
                return false;

            tagName = hash.Trim().ToUpperInvariant();
            if (tagName.Length > 4)
                tagName = tagName.Substring(0, 4);
            else if (tagName.Length < 4)
                tagName = tagName.PadRight(4);

            byte[] bytes = Encoding.ASCII.GetBytes(tagName);
            tag = (bytes[0] << 24) | (bytes[1] << 16) | (bytes[2] << 8) | bytes[3];
            return tag != 0;
        }

        protected void ArmMartialArtsFist(IItemBuilder items, WeaponSlot slot)
        {
            ArgumentNullException.ThrowIfNull(items);

            Profession profession = (Profession)Stats.GetOrZero(CharacterStat.Profession);
            int maSkill = Stats.GetOrOne(CharacterStat.MartialArts);

            (int lowId, int highId, int quality) = MartialArtsFistResolver.Resolve(profession, maSkill);
            Item fist = items.Create(lowId, highId, quality, ItemSource.Other);
            ArmFromItem(slot, fist);
            if (Weapons.TryGetValue(slot, out CharacterWeapon? armed) && armed != null)
            {
                armed.IsSyntheticFist = true;
                armed.RefreshEffectiveSpeeds();
            }
        }

        /// <summary>
        /// Shared end of RebaseWeapons after hand slots are considered.
        /// </summary>
        protected void FinishWeaponRebase(IItemBuilder items, bool armedMain, bool armedOff, bool maCombined)
        {
            ArgumentNullException.ThrowIfNull(items);

            if (!armedMain && !armedOff)
            {
                ArmMartialArtsFist(items, WeaponSlot.MainHand);
                ResetAllWeaponAttacks();
                return;
            }

            if (maCombined)
                ArmMartialArtsFist(items, WeaponSlot.CombinedMA);

            ResetAllWeaponAttacks();
        }

        #region Appearance

        /// <summary>VisualFlags bit that shows a worn helmet (HeadMesh); the client's helmet toggle clears it (live
        /// 0x3F -> 0x3B, capture 2026-10-06T19:22:51Z).</summary>
        const int ShowHelmetVisualFlag = 0x04;
        const int ShowSocialVisualFlag = 0x20;
        const int SocialOnlyVisualFlag = 0x40;

        // Shoulder pad toggles (client OptionPanel Root.xml: VisualFlags bits 0, 1, 3 and 4).
        const int ShowRightShoulderVisualFlag = 0x01;
        const int ShowLeftShoulderVisualFlag = 0x02;
        const int DoubleLeftShoulderVisualFlag = 0x08;
        const int DoubleRightShoulderVisualFlag = 0x10;

        /// <summary>Mesh positions of the right and left shoulder attractors.</summary>
        const int RightShoulderPosition = 3;
        const int LeftShoulderPosition = 4;

        /// <summary>
        /// True when worn pieces stack by the player's rules (<see cref="WornMeshSet"/>); otherwise the last mesh at a
        /// position and layer wins, as for an NPC's equipment.
        /// </summary>
        protected virtual bool StacksWornMeshes => false;

        readonly Dictionary<int, int> _spawnTextures = new();
        readonly Dictionary<int, int> _wearTextures = new();
        readonly List<Mesh> _spawnMeshes = new();
        /// <summary>Worn meshes in wire order; a player's attractor pieces stack, several to a position.</summary>
        readonly List<Mesh> _wearMeshes = new();
        readonly Dictionary<int, Mesh> _handMeshes = new();
        readonly List<AOTextures> _textures = new();
        readonly List<Mesh> _meshes = new();
        TextureOverride[]? _textureOverrides;
        bool _appearanceViewStale = true;

        /// <summary>
        /// Texture places on the wire: spawn/template places overlaid by worn cloth.
        /// </summary>
        public IReadOnlyList<AOTextures> Textures
        {
            get
            {
                RefreshAppearanceView();
                return _textures;
            }
        }

        /// <summary>
        /// Meshes on the wire: spawn/template meshes, worn cloth, then hand weapons.
        /// </summary>
        public IReadOnlyList<Mesh> Meshes
        {
            get
            {
                RefreshAppearanceView();
                return _meshes;
            }
        }

        /// <summary>True once the wire appearance changed and no announce has claimed it yet.</summary>
        public bool AppearanceDirty { get; private set; }

        public bool ConsumeAppearanceDirty()
        {
            bool dirty = AppearanceDirty;
            AppearanceDirty = false;
            return dirty;
        }

        /// <summary>
        /// Template or authored-content texture, used by characters whose look is declared rather
        /// than derived from worn items.
        /// </summary>
        public void SetSpawnTexture(int place, int textureId)
        {
            if (place < 0)
                return;

            _spawnTextures[place] = textureId;
            _appearanceViewStale = true;
        }

        /// <summary>Template-authored material texture overrides (SCFU extended textures).</summary>
        public void SetTextureOverrides(IReadOnlyList<TextureOverride>? overrides)
        {
            _textureOverrides = overrides == null || overrides.Count == 0 ? null : CloneTextureOverrides(overrides);
        }

        /// <summary>Template or authored-content mesh.</summary>
        public void AddSpawnMesh(Mesh mesh)
        {
            _spawnMeshes.Add(mesh);
            _appearanceViewStale = true;
        }

        /// <summary>Hand weapon mesh, owned by the weapon pass of a rebase.</summary>
        protected bool SetHandMesh(int position, int meshId, int overrideTextureId, byte layer = (byte)MeshLayer.Equipment)
        {
            var mesh = new Mesh
            {
                Position = (byte)position,
                Id = (uint)meshId,
                OverrideTextureId = overrideTextureId,
                Layer = layer
            };

            if (_handMeshes.TryGetValue(position, out Mesh existing)
                && existing.Id == mesh.Id
                && existing.OverrideTextureId == mesh.OverrideTextureId
                && existing.Layer == mesh.Layer)
            {
                return false;
            }

            _handMeshes[position] = mesh;
            InvalidateAppearance();
            return true;
        }

        protected bool ClearHandMesh(int position)
        {
            if (!_handMeshes.Remove(position))
                return false;

            InvalidateAppearance();
            return true;
        }

        /// <summary>
        /// Pages whose OnWear spells drive this character's look, applied in order so a later page
        /// overrides an earlier one.
        /// </summary>
        protected abstract IEnumerable<Container> AppearanceWearPages { get; }

        protected bool ShowSocialAppearance => (VisualFlagsOrZero() & ShowSocialVisualFlag) != 0;

        /// <summary>A worn helmet shows unless the player turned it off; characters without VisualFlags always show it.</summary>
        bool ShowHelmetAppearance
        {
            get
            {
                int flags = Stats.Get(CharacterStat.VisualFlags);
                return StatCollection.IsUnset(flags) || (flags & ShowHelmetVisualFlag) != 0;
            }
        }

        protected bool SocialOnlyAppearance =>
            ShowSocialAppearance && (VisualFlagsOrZero() & SocialOnlyVisualFlag) != 0;

        int VisualFlagsOrZero()
        {
            int flags = Stats.Get(CharacterStat.VisualFlags);
            return StatCollection.IsUnset(flags) || flags < 0 ? 0 : flags;
        }

        /// <summary>
        /// Recomputes worn textures and meshes from <see cref="AppearanceWearPages"/>. Hand
        /// positions are untouched: those follow weapon stats in <see cref="RebaseWeapons"/>, which
        /// a stats-only rebase does not run.
        /// </summary>
        protected void RebaseWearAppearance()
        {
            var textures = new Dictionary<int, int>();
            var worn = new WornMeshSet(StacksWornMeshes);

            bool robe = false;
            int pageIndex = 0;
            foreach (Container page in AppearanceWearPages)
            {
                if (page == null)
                    continue;

                List<KeyValuePair<int, Item>>? robes = null;
                foreach (KeyValuePair<int, Item> slot in page.EnumerateSlots())
                {
                    ApplyWearAppearance(pageIndex, slot.Key, slot.Value, textures, worn);
                    if (WearsRobe(slot.Value))
                    {
                        robe = true;
                        (robes ??= []).Add(slot);
                    }
                }

                // A robe covers everything under it on its page: its textures win over pieces in later slots (a back
                // slot robe comes before the chest, arms and legs).
                if (robes != null)
                {
                    foreach (KeyValuePair<int, Item> slot in robes)
                        ApplyWearAppearance(pageIndex, slot.Key, slot.Value, textures, worn);
                }

                pageIndex++;
            }

            int utility = 0;
            foreach (Item item in AppearanceBackMeshItems)
                ApplyBackMesh(utility++, item, worn);

            List<Mesh> meshes = worn.Resolve(Stats.Get(CharacterStat.VisualFlags));
            ApplyBuffHeadMeshes(meshes);

            if (robe == _wearRobe && SameWearAppearance(textures, meshes))
                return;

            _wearRobe = robe;

            _wearTextures.Clear();
            foreach (KeyValuePair<int, int> texture in textures)
                _wearTextures[texture.Key] = texture.Value;

            _wearMeshes.Clear();
            _wearMeshes.AddRange(meshes);

            InvalidateAppearance();
        }

        void ApplyBuffHeadMeshes(List<Mesh> meshes)
        {
            // Live AppearanceUpdate (Borealis, 2026-11-03): a buff's HeadMesh occupies the helmet layer;
            // the character's base head remains underneath. Rebuilding restores current equipment when it ends.
            foreach (Buff buff in _buffs)
            {
                foreach (ItemSpell spell in buff.ModifierSpells)
                {
                    if (!spell.Is(FunctionType.HeadMesh)
                        || !ItemTemplate.MeetsRequirements(spell.Requirements, stat => Stats.Get(stat), ResolveRequirement)
                        || !spell.TryReadMesh(out int meshId, out int overrideTextureId) || meshId <= 0)
                        continue;

                    meshes.RemoveAll(mesh => mesh.Position == 0 && mesh.Layer == (byte)MeshLayer.Helmet);
                    int before = meshes.FindIndex(mesh => mesh.Position > 0
                        || (mesh.Position == 0 && mesh.Layer > (byte)MeshLayer.Helmet));
                    meshes.Insert(before < 0 ? meshes.Count : before, new Mesh
                    {
                        Position = 0,
                        Id = (uint)meshId,
                        OverrideTextureId = overrideTextureId,
                        Layer = (byte)MeshLayer.Helmet
                    });
                }
            }
        }

        /// <summary>True when the robe flag is shown for this character's worn look.</summary>
        bool _wearRobe;

        /// <summary>True while a worn robe gives the character the robe body shape.</summary>
        public bool WearsRobeShape => _wearRobe;

        /// <summary>A worn ChangeBodyMesh "robe" whose requirements pass (the robe body shape).</summary>
        bool WearsRobe(Item item)
        {
            foreach (ItemSpell spell in item.WearSpells)
            {
                if (spell.Is(FunctionType.ChangeBodyMesh)
                    && spell.Arguments.Count > 0
                    && string.Equals(spell.Arguments[0]?.ToString()?.TrimEnd('\0'), "robe", StringComparison.OrdinalIgnoreCase)
                    && spell.MeetsRequirements(Stats))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// The wear slot whose mesh placement an item in <paramref name="slot"/> of its page takes; a player's pages
        /// are keyed by wear slot already.
        /// </summary>
        protected virtual int AppearanceWearSlot(int slot, Item item) => slot;

        void ApplyWearAppearance(
            int page,
            int slot,
            Item item,
            Dictionary<int, int> textures,
            WornMeshSet worn)
        {
            slot = AppearanceWearSlot(slot, item);
            int attractor = 0;
            foreach (ItemSpell spell in item.WearSpells)
            {
                if (!spell.MeetsRequirements(Stats))
                    continue;

                if (spell.Is(FunctionType.Texture))
                {
                    if (spell.TryReadTexture(out int place, out int textureId) && place >= 0 && textureId > 0)
                        textures[place] = textureId;

                    continue;
                }

                if (spell.Is(FunctionType.HeadMesh) && !ShowHelmetAppearance)
                    continue;

                if (!TryReadWearMesh(slot, item, spell, out Mesh mesh))
                    continue;

                WornMeshKind kind = spell.Is(FunctionType.AttractorMesh) ? WornMeshKind.Attractor
                    : spell.Is(FunctionType.HeadMesh) ? WornMeshKind.Helmet
                    : WornMeshKind.Piece;
                worn.Add(page, slot, attractor, mesh, kind);
                if (kind == WornMeshKind.Attractor)
                    attractor++;

                // A body item's Shouldermesh dresses both shoulders: live sends it at positions 3 and 4 (tank armor
                // 28735 family, capture 2026-10-06T18:44:27Z).
                if (spell.Is(FunctionType.Shouldermesh) && IsBodySlot(slot))
                    worn.Add(page, slot, 0, WithPosition(mesh, LeftShoulderPosition), kind);
                // A pad that fits either shoulder may also show on the other one (its side's "double" toggle); one
                // made for one side only stays on its side.
                else if (StacksWornMeshes && ShoulderSlotPosition(slot) is int shoulder && mesh.Position == shoulder
                         && FitsBothShoulders(item))
                {
                    int other = shoulder == RightShoulderPosition ? LeftShoulderPosition : RightShoulderPosition;
                    worn.Add(page, slot, attractor, WithPosition(mesh, other), kind, mirrorOf: shoulder);
                }
            }
        }

        static Mesh WithPosition(Mesh mesh, int position) => new()
        {
            Position = (byte)position,
            Id = mesh.Id,
            OverrideTextureId = mesh.OverrideTextureId,
            Layer = mesh.Layer
        };

        /// <summary>The mesh position of a shoulder wear slot (armor 20/22, social 52/54); null for any other slot.</summary>
        static int? ShoulderSlotPosition(int slot) => (slot >= SocialSlotBase ? slot - SocialSlotOffset : slot) switch
        {
            20 => RightShoulderPosition,
            22 => LeftShoulderPosition,
            _ => null
        };

        /// <summary>Placement bits 4 and 6: the item can be worn on the right and the left shoulder.</summary>
        static bool FitsBothShoulders(Item item)
        {
            int placement = StatCollection.Normalize(item.GetStat(CharacterStat.Slot));
            return (placement & (1 << 4)) != 0 && (placement & (1 << 6)) != 0;
        }

        /// <summary>Social wear slots are the armor slots plus 32 (armor 17-31, social 49-63).</summary>
        const int SocialSlotOffset = 32;
        const int SocialSlotBase = 49;

        enum WornMeshKind
        {
            /// <summary>Body, back and shoulder pieces (Mesh, BackMesh, Shouldermesh).</summary>
            Piece,

            /// <summary>AttractorMesh props: eyewear, pads and other pieces hung on an attractor.</summary>
            Attractor,

            /// <summary>HeadMesh: a helmet in place of the head.</summary>
            Helmet
        }

        /// <summary>
        /// The worn meshes of one rebuild, and which of them stack. For a player:
        /// <list type="bullet">
        /// <item>AttractorMesh props stack: an armor and a social pair of glasses both show.</item>
        /// <item>Other pieces stack across slots, but the social item replaces the armor item in the same slot (a social
        /// back item's BackMesh over the armor back item's).</item>
        /// <item>One helmet: the social one wins. A shown helmet hides the head's attractor props.</item>
        /// <item>Shoulders follow the pad toggles: a pad that fits both shoulders also shows on the other one while its
        /// side's "double" toggle is on, and a side's "visible" toggle off hides the item worn in that shoulder slot
        /// (both its meshes).</item>
        /// </list>
        /// Otherwise (an NPC) the last mesh at a position and layer wins.
        /// </summary>
        sealed class WornMeshSet(bool stacks)
        {
            // MirrorOf: the shoulder position a doubled pad comes from (0 for any other mesh). Source: the shoulder slot
            // the item is worn in, as its mesh position (0 for any other slot); both the item's meshes carry it.
            readonly List<(string Key, Mesh Mesh, WornMeshKind Kind, int MirrorOf, int Source)> _entries = new();

            public void Add(int page, int slot, int index, Mesh mesh, WornMeshKind kind, int mirrorOf = 0)
            {
                int source = stacks ? ShoulderSlotPosition(slot) ?? 0 : 0;
                bool mirror = mirrorOf != 0;
                string key;
                if (!stacks)
                    key = mesh.Position + ":" + mesh.Layer;
                else if (kind == WornMeshKind.Attractor)
                    key = "A:" + page + ":" + slot + ":" + mesh.Position + ":" + index + (mirror ? ":m" : string.Empty);
                else if (kind == WornMeshKind.Helmet)
                    key = "H:" + mesh.Position + ":" + mesh.Layer;
                else
                    key = "S:" + (slot >= SocialSlotBase ? slot - SocialSlotOffset : slot) + ":" + mesh.Position + ":"
                          + mesh.Layer + (mirror ? ":m" : string.Empty);

                int existing = _entries.FindIndex(entry => entry.Key == key);
                if (existing >= 0)
                    _entries[existing] = (key, mesh, kind, mirrorOf, source);
                else
                    _entries.Add((key, mesh, kind, mirrorOf, source));
            }

            /// <summary>A utility slot's BackMesh: stacks with every other back piece.</summary>
            public void AddUtility(int utility, Mesh mesh)
                => Add(page: -1, slot: -1 - utility, index: 0, mesh, WornMeshKind.Piece);

            public List<Mesh> Resolve(int visualFlags)
            {
                var meshes = new List<Mesh>(_entries.Count);
                if (!stacks)
                {
                    foreach ((string _, Mesh mesh, WornMeshKind _, int _, int _) in _entries)
                        meshes.Add(mesh);
                    return meshes;
                }

                bool helmet = _entries.Exists(entry => entry.Kind == WornMeshKind.Helmet);
                bool unset = StatCollection.IsUnset(visualFlags);
                bool showRight = unset || (visualFlags & ShowRightShoulderVisualFlag) != 0;
                bool showLeft = unset || (visualFlags & ShowLeftShoulderVisualFlag) != 0;
                // "Double right" lets a right-slot pad that fits both shoulders also show on the left; "double left" the
                // same for a left-slot pad on the right.
                bool doubleRight = unset || (visualFlags & DoubleRightShoulderVisualFlag) != 0;
                bool doubleLeft = unset || (visualFlags & DoubleLeftShoulderVisualFlag) != 0;

                foreach ((string _, Mesh mesh, WornMeshKind kind, int mirrorOf, int source) in _entries)
                {
                    if (helmet && kind == WornMeshKind.Attractor && mesh.Position == 0)
                        continue;
                    if (mirrorOf == RightShoulderPosition && !doubleRight)
                        continue;
                    if (mirrorOf == LeftShoulderPosition && !doubleLeft)
                        continue;

                    // A side's visible toggle off hides the item in that shoulder slot: its own mesh and the copy it
                    // doubles onto the other shoulder.
                    if ((source == RightShoulderPosition && !showRight)
                        || (source == LeftShoulderPosition && !showLeft))
                        continue;

                    meshes.Add(mesh);
                }

                return meshes;
            }
        }

        static bool IsBodySlot(int slot) => slot is 19 or 51;

        /// <summary>
        /// Armor page back slot (ArmorSlots.Back 3 + 16; 20 is the right shoulder). A utility item's BackMesh goes
        /// where a back item's mesh does: position 5.
        /// </summary>
        const int BackSlot = 19;

        /// <summary>Items outside <see cref="AppearanceWearPages"/> whose worn BackMesh still shows (a player's utility slots).</summary>
        protected virtual IEnumerable<Item> AppearanceBackMeshItems => [];

        void ApplyBackMesh(int utility, Item item, WornMeshSet worn)
        {
            foreach (ItemSpell spell in item.WearSpells)
            {
                if (spell.Is(FunctionType.BackMesh) && spell.MeetsRequirements(Stats)
                    && TryReadWearMesh(BackSlot, item, spell, out Mesh mesh))
                    worn.AddUtility(utility, mesh);
            }
        }

        /// <summary>The lowest Texture record id in the resource database (type 1010004); anything below is not a texture.</summary>
        const int LowestTextureRecordId = 5942;

        static bool TryReadWearMesh(int slot, Item item, ItemSpell spell, out Mesh mesh)
        {
            mesh = default;

            MeshLayer layer;
            if (spell.Is(FunctionType.AttractorMesh))
            {
                // Live SCFU stacks an attractor below the head instead of replacing it.
                layer = MeshLayer.Head;
            }
            else if (spell.Is(FunctionType.HeadMesh))
            {
                layer = MeshLayer.Helmet;
            }
            else if (spell.Is(FunctionType.Mesh)
                || spell.Is(FunctionType.BackMesh)
                || spell.Is(FunctionType.Shouldermesh))
            {
                // Body, back and shoulder pieces go on layer 0, listed ahead of the base mesh they cover (live
                // AppearanceUpdate, capture 2026-10-06T18:44:27Z).
                layer = MeshLayer.Head;
            }
            else
            {
                return false;
            }

            if (!spell.TryReadMesh(out int meshId, out int overrideTextureId) || meshId <= 0)
                return false;
            if (!TryResolveMeshPosition(slot, spell, out int position))
                return false;

            // A mesh spell's Texture argument is an override only when it names a texture record. Small values (the
            // ICC Peacekeeper Shoulderpad 286450 carries Texture 2) are not textures, and live sends override 0 for
            // them (retail ICC Shuttle Guard SCFU, capture 2026-10-22T19:17Z: shoulder mesh 286446, override 0).
            if (overrideTextureId > 0 && overrideTextureId < LowestTextureRecordId)
                overrideTextureId = 0;

            if (ItemBehaviorContent.Current.TryResolveWornMeshOverride(
                    item,
                    meshId,
                    overrideTextureId,
                    out int resolvedOverrideTextureId))
            {
                overrideTextureId = resolvedOverrideTextureId;
            }

            mesh = new Mesh
            {
                Position = (byte)position,
                Id = (uint)meshId,
                OverrideTextureId = overrideTextureId,
                Layer = (byte)layer
            };
            return true;
        }

        /// <summary>
        /// Wear page slot numbers are the client placements (armor 17-31, social 49-63), so the slot
        /// gives the mesh position directly. Hands are excluded; weapon stats own those.
        /// </summary>
        static bool TryResolveMeshPosition(int slot, ItemSpell spell, out int position)
        {
            // A hood or helmet sits on the head whichever slot carries it: Reverend Robe (monster wear) 161729 is worn
            // in the body slot 19 and its HeadMesh 161719 is the hood. Hands stay excluded.
            if (slot is not (6 or 8 or 56 or 58) && (spell.Is(FunctionType.HeadMesh) || spell.Is(FunctionType.AttractorMesh)))
            {
                position = 0;
                return true;
            }

            switch (slot)
            {
                case 18:
                case 50:
                    position = 0;
                    return true;
                case 19:
                case 51:
                    // Body slot: the body mesh at 5; its Shouldermesh starts at 3 (and is mirrored to 4).
                    position = spell.Is(FunctionType.Shouldermesh) ? 3 : 5;
                    return true;
                case 20:
                case 52:
                    position = 3;
                    return true;
                case 22:
                case 54:
                    position = 4;
                    return true;
                case 6:
                case 8:
                case 56:
                case 58:
                    position = 0;
                    return false;
                default:
                    if (spell.Is(FunctionType.BackMesh))
                    {
                        position = 5;
                        return true;
                    }

                    if (spell.Is(FunctionType.Shouldermesh))
                    {
                        position = 3;
                        return true;
                    }

                    position = 0;
                    return false;
            }
        }

        bool SameWearAppearance(Dictionary<int, int> textures, List<Mesh> meshes)
        {
            if (textures.Count != _wearTextures.Count || meshes.Count != _wearMeshes.Count)
                return false;

            foreach (KeyValuePair<int, int> texture in textures)
            {
                if (!_wearTextures.TryGetValue(texture.Key, out int current) || current != texture.Value)
                    return false;
            }

            for (int i = 0; i < meshes.Count; i++)
            {
                Mesh current = _wearMeshes[i];
                Mesh next = meshes[i];
                if (current.Position != next.Position || current.Layer != next.Layer
                    || current.Id != next.Id || current.OverrideTextureId != next.OverrideTextureId)
                    return false;
            }

            return true;
        }

        void InvalidateAppearance()
        {
            _appearanceViewStale = true;
            AppearanceDirty = true;
        }

        void RefreshAppearanceView()
        {
            if (!_appearanceViewStale)
                return;

            _appearanceViewStale = false;

            _textures.Clear();
            if (_spawnTextures.Count > 0 || _wearTextures.Count > 0)
            {
                var places = new SortedSet<int>(_spawnTextures.Keys);
                foreach (int place in _wearTextures.Keys)
                    places.Add(place);

                foreach (int place in places)
                {
                    // Exact NPC slots describe the composed appearance, including explicit empty slots.
                    bool measured = this is NpcCharacter { MobTemplate.PreserveEmptyTextureSlots: true };
                    int textureId = measured && _spawnTextures.TryGetValue(place, out int exact)
                        ? exact
                        : _wearTextures.TryGetValue(place, out int worn) ? worn : _spawnTextures[place];
                    _textures.Add(new AOTextures(place, textureId));
                }
            }

            // Live order (AppearanceUpdate, capture 2026-10-06T18:44:27Z): by position; at each position the worn
            // meshes first, then the base meshes, which stay listed underneath on layer 0. On other layers (a helmet
            // over the head) the worn mesh still replaces the base one.
            _meshes.Clear();
            var positions = new SortedSet<int>(_spawnMeshes.Select(mesh => (int)mesh.Position));
            foreach (Mesh worn in _wearMeshes)
                positions.Add(worn.Position);

            foreach (int position in positions)
            {
                // Stable by layer, so stacked pieces keep their wear order.
                foreach (Mesh worn in _wearMeshes.Where(mesh => mesh.Position == position).OrderBy(mesh => mesh.Layer))
                    _meshes.Add(worn);

                foreach (Mesh mesh in _spawnMeshes)
                {
                    if (mesh.Position == position
                        && (mesh.Layer == 0
                            || !_wearMeshes.Exists(worn => worn.Position == mesh.Position && worn.Layer == mesh.Layer)))
                        _meshes.Add(mesh);
                }
            }

            foreach (KeyValuePair<int, Mesh> mesh in _handMeshes.OrderBy(entry => entry.Key))
            {
                int before = this is NpcCharacter { MobTemplate.RightHandLayer: not null }
                    ? _meshes.FindIndex(m => m.Position > mesh.Key) : -1;
                if (before < 0)
                    _meshes.Add(mesh.Value);
                else
                    _meshes.Insert(before, mesh.Value);
            }
        }

        #endregion

        public List<int> UploadedNanoIds { get; } = new();

        readonly List<int> _dirtyUploadedNanoIds = [];
        readonly object _uploadedNanoDirtyGate = new();

        public bool HasDirtyUploadedNanos
        {
            get
            {
                lock (_uploadedNanoDirtyGate)
                    return _dirtyUploadedNanoIds.Count > 0;
            }
        }

        /// <summary>Adds <paramref name="nanoId"/> when missing. Returns false for invalid or duplicate ids.</summary>
        public bool TryAddUploadedNano(int nanoId)
        {
            if (nanoId <= 0 || UploadedNanoIds.Contains(nanoId))
                return false;

            UploadedNanoIds.Add(nanoId);
            return true;
        }

        public void MarkUploadedNanoDirty(int nanoId)
        {
            if (nanoId <= 0)
                return;

            lock (_uploadedNanoDirtyGate)
            {
                if (!_dirtyUploadedNanoIds.Contains(nanoId))
                    _dirtyUploadedNanoIds.Add(nanoId);
            }
        }

        public int[] DrainDirtyUploadedNanos()
        {
            lock (_uploadedNanoDirtyGate)
            {
                if (_dirtyUploadedNanoIds.Count == 0)
                    return [];

                int[] drained = _dirtyUploadedNanoIds.ToArray();
                _dirtyUploadedNanoIds.Clear();
                return drained;
            }
        }

        public void RestoreDirtyUploadedNanos(IReadOnlyList<int> nanoIds)
        {
            ArgumentNullException.ThrowIfNull(nanoIds);

            lock (_uploadedNanoDirtyGate)
            {
                for (int i = 0; i < nanoIds.Count; i++)
                {
                    int nanoId = nanoIds[i];
                    if (nanoId > 0 && !_dirtyUploadedNanoIds.Contains(nanoId))
                        _dirtyUploadedNanoIds.Add(nanoId);
                }
            }
        }

        /// <summary>
        /// Equipped-hand WeaponItemFullUpdate messages for observers (after SCFU).
        /// Default empty; <see cref="Player"/> and <see cref="NpcCharacter"/> override.
        /// </summary>
        public virtual List<WeaponItemFullUpdateMessage> BuildWeaponInstanceMessages()
            => new();

        /// <summary>
        /// The WeaponInstance id a wielded weapon is announced under. A weapon with its own WeaponInstance identity is
        /// announced under it, as retail does (zone-in capture 2026-10-23: WeaponItemFullUpdate C74A:25ED9085 with
        /// Energy 50, then FullCharacter's slot 6 naming the same identity), so the client puts the clip on the weapon its
        /// inventory holds and Reload / AttackInfo update it. Anything else gets an id allocated once per playfield and
        /// reused, so the owner's client never holds an id the server has moved past.
        /// </summary>
        int HandWeaponInstanceId(Item item)
        {
            if (item.Identity.Type == IdentityType.WeaponInstance && item.Identity.Instance > 0)
            {
                item.WeaponInstanceIdentity = item.Identity;
                return item.Identity.Instance;
            }

            if (Playfield == null)
                return item.InstanceId;

            int playfield = Playfield.Identity.Instance;
            if (item.WeaponInstanceIdentity is Identity known && item.WeaponInstancePlayfield == playfield)
                return known.Instance;

            int id = Playfield.AllocateWeaponInstanceId();
            item.WeaponInstanceIdentity = new Identity { Type = IdentityType.WeaponInstance, Instance = id };
            item.WeaponInstancePlayfield = playfield;
            return id;
        }

        /// <summary>
        /// Builds one WeaponInstance for an equipped hand-slot item, or null when it should not be announced.
        /// Require a visible mesh unless the NPC explicitly publishes a meshless attachment.
        /// Fists and invisible NPC tag weapons are omitted — AttackInfo/SAW carry those hits.
        /// </summary>
        protected WeaponItemFullUpdateMessage? TryBuildWeaponItemFullUpdate(
            Item item,
            int equipmentSlot,
            CharacterWeapon? armed = null,
            bool visibleHand = false,
            Identity? carriedIdentity = null)
        {
            var npc = visibleHand ? this as NpcCharacter : null;
            NpcHandPublication? publication = equipmentSlot == (int)WeaponSlots.LeftHand
                ? npc?.MobTemplate?.LeftHand : npc?.MobTemplate?.RightHand;
            if (carriedIdentity != null)
            {
                // A carried (not wielded) weapon announced under its own identity: live sends one per carried weapon
                // before FullCharacter (capture 2026-10-06T21:00:38Z).
                if (!item.IsWieldableCombatWeapon())
                    return null;
            }
            else
            {
                if (publication?.Meshless != true && !AttackInfoRules.HasVisibleWeaponMesh(item, equipmentSlot))
                    return null;
                if (visibleHand && publication == null && !item.IsWieldableCombatWeapon())
                    return null;
                if (!visibleHand && !AttackInfoRules.ShouldAnnounceWeaponItemFullUpdate(item, armed))
                    return null;
            }

            int weaponInstanceId = carriedIdentity?.Instance ?? HandWeaponInstanceId(item);
            int playfieldId = Playfield != null ? Playfield.ClientPlayfieldId : 0;

            // Energy is the clip's rounds (retail: 24 on a part-spent gun). The client only tracks the clip of a weapon
            // that has the stat, and AttackInfo / Reload then keep it current (WeaponAmmo).
            uint energy = this is Player && WeaponAmmo.UsesAmmo(item) ? (uint)WeaponAmmo.Rounds(item) : 0;

            // A declared NPC hand publishes the selected endpoints and display timings.
            // Preserve signed item flags and the current clip across repeated visibility updates.
            int lowId = publication?.LowId ?? item.LowId;
            int highId = publication?.HighId ?? item.HighId;
            int flags = item.Flags > 0 ? item.Flags : 0x403;
            if (publication != null)
            {
                flags = item.Flags | (int)AORebirth.Enums.ItemFlags.NoSelectionIndicator;
                energy = unchecked((uint)npc!.PublishedHandEnergy(item));
            }
            int multipleCount = item.StackCount > 0 ? item.StackCount : 1;
            var stats = new List<GameTuple<CharacterStat, uint>>
            {
                StatTuple(CharacterStat.Flags, (uint)flags),
                StatTuple(CharacterStat.StaticInstance, (uint)lowId),
                StatTuple(CharacterStat.ACGItemLevel, (uint)item.Quality),
                StatTuple(CharacterStat.ACGItemTemplateID, (uint)lowId),
                StatTuple(CharacterStat.ACGItemTemplateID2, (uint)highId),
                StatTuple(CharacterStat.MultipleCount, (uint)multipleCount),
                StatTuple(CharacterStat.Energy, energy)
            };

            int attackDelay = publication?.AttackDelay ?? item.GetStat(CharacterStat.AttackDelay);
            if (attackDelay > 0)
                stats.Add(StatTuple(CharacterStat.AttackDelay, (uint)attackDelay));

            int rechargeDelay = publication?.RechargeDelay ?? item.GetStat(CharacterStat.RechargeDelay);
            if (rechargeDelay > 0)
                stats.Add(StatTuple(CharacterStat.RechargeDelay, (uint)rechargeDelay));

            int damageType = item.GetStat(CharacterStat.DamageType);
            if (publication == null && damageType > 0)
                stats.Add(StatTuple(CharacterStat.DamageType, (uint)damageType));

            return new WeaponItemFullUpdateMessage
            {
                Identity = new Identity
                {
                    Type = IdentityType.WeaponInstance,
                    Instance = weaponInstanceId
                },
                Unknown = 0,
                Unknown1 = 0x0b,
                Owner = new Identity
                {
                    Type = IdentityType.CanbeAffected,
                    Instance = Identity.Instance
                },
                PlayfieldId = playfieldId,
                StateMachine = new Identity
                {
                    Type = (IdentityType)0x000F424F,
                    Instance = 0
                },
                Unknown2 = (short)(0x0100 | (equipmentSlot & 0xff)),
                Stats = stats.ToArray(),
                Unknown3 = 0
            };
        }

        static GameTuple<CharacterStat, uint> StatTuple(CharacterStat stat, uint value)
            => new() { Value1 = stat, Value2 = value };

        /// <summary>
        /// Builds an AppearanceUpdate from current textures, meshes, and visual flags.
        /// </summary>
        public AppearanceUpdateMessage BuildAppearanceUpdateMessage()
        {
            int visualFlags = Stats.Get(CharacterStat.VisualFlags);
            int headMesh = Stats.Get(CharacterStat.HeadMesh);
            bool isNpc = !IsPlayer;
            short wireVisualFlags = StatCollection.IsUnset(visualFlags)
                ? (isNpc ? (short)31 : (short)0)
                : (short)visualFlags;

            return new AppearanceUpdateMessage
            {
                Identity = Identity,
                Unknown = 0,
                Textures = BuildTextures(isNpc),
                Meshes = BuildMeshes(headMesh),
                VisualFlags = wireVisualFlags,
                // 1 while a worn robe (ChangeBodyMesh "robe", e.g. Medical Cloak 120628) shows: live AppearanceUpdate
                // 2026-10-06T19:14:30Z.
                Unknown1 = (byte)(_wearRobe ? 1 : 0)
            };
        }

        /// <summary>
        /// Builds the CharacterAction InfoRequest response for this character.
        /// </summary>
        public abstract InfoPacketMessage BuildInfoPacket();

        protected InfoPacketMessage BuildCharacterInfoPacket(byte n3Unknown, InfoPacketType type, string firstName, string lastName)
        {
            int level = Stats.GetOrOne(CharacterStat.Level);
            // Others see the visual profession (False Profession disguises); it follows Profession when not overridden.
            int visualProfession = ClampProfession(Stats.GetOrZero(CharacterStat.VisualProfession));
            if (visualProfession == 0)
                visualProfession = ClampProfession(Stats.GetOrZero(CharacterStat.Profession));
            int profession = visualProfession;
            int health = Math.Max(0, Stats.GetOrZero(CharacterStat.Health));
            int maxHealth = Math.Max(1, Stats.GetOrZero(CharacterStat.MaxHealth));
            if (health > maxHealth)
                health = maxHealth;

            return new InfoPacketMessage
            {
                Identity = Identity,
                Unknown = n3Unknown,
                Type = type,
                Info = new CharacterInfoPacket
                {
                    Unknown1 = 0x01,
                    Profession = (Profession)profession,
                    Level = ClampToByte(level),
                    TitleLevel = ClampToByte(Stats.GetOrOne(CharacterStat.TitleLevel)),
                    VisualProfession = (Profession)visualProfession,
                    // Retail GUI.dll divides this field by 100 before formatting "%.02f%%".
                    SideXp = IsPlayer ? checked((short)Math.Round(SideXpBonusPercent * 100, MidpointRounding.AwayFromZero)) : (short)0,
                    Health = health,
                    MaxHealth = maxHealth,
                    BreedHostility = 0,
                    FirstName = firstName ?? string.Empty,
                    LastName = lastName ?? string.Empty,
                    LegacyTitle = IsPlayer
                        ? Playfield?.GetService<GameData.PvpLegacyTitleCatalog>()?.TitleFor(Stats.GetOrZero(CharacterStat.PvP_Rating)) ?? string.Empty
                        : string.Empty,
                    PvpTitle = string.Empty,
                    CityPlayfieldId = 0,
                    InvadersKilled = Stats.GetOrZero(CharacterStat.InvadersKilled),
                    KilledByInvaders = Stats.GetOrZero(CharacterStat.KilledByInvaders),
                    AiLevel = Stats.GetOrZero(CharacterStat.AlienLevel),
                    // Retail InfoPacket carries the PvP stats (674..684); the client composes the overhead title from them.
                    PvpDuelWins = Stats.GetOrZero(CharacterStat.PVPDuelKills),
                    PvpDuelLoses = Stats.GetOrZero(CharacterStat.PVPDuelDeaths),
                    PvpProfessionDuelLoses = Stats.GetOrZero(CharacterStat.PVPProfessionDuelKills),
                    PvpSoloKills = Stats.GetOrZero(CharacterStat.PVPRankedSoloKills),
                    PvpTeamKills = Stats.GetOrZero(CharacterStat.PVPRankedTeamKills),
                    PvpSoloScore = Stats.GetOrZero(CharacterStat.PVPSoloScore),
                    PvpTeamScore = Stats.GetOrZero(CharacterStat.PVPTeamScore),
                    PvpDuelScore = Stats.GetOrZero(CharacterStat.PVPDuelScore)
                }
            };
        }

        /// <summary>
        /// The Flags (stat 0) bits every retail NPC spawns with, whatever its template holds: Fragmented Soul, Workman
        /// Striker, Filth Flea, Infector, Redundant Scan and others in a retail capture all send CharacterFlags 0x10081201
        /// = Visible | TellCollision | Stationary | WantCollision | CanBeAttacked, while their templates hold 0.
        /// TellCollision and WantCollision make the client track the NPC's collisions; without them a client never
        /// registers an NPC walking into a door, so the door stays shut on screen. CanBeAttacked is added only for an
        /// attackable NPC (every captured one was a mob).
        /// </summary>
        const int RetailNpcCharacterFlags = (int)(AORebirth.Enums.ItemFlags.Visible
            | AORebirth.Enums.ItemFlags.TellCollision
            | AORebirth.Enums.ItemFlags.Stationary
            | AORebirth.Enums.ItemFlags.WantCollision);

        /// <summary>The complete Flags stat sent to clients, including the NPC spawn defaults.</summary>
        protected int GetClientCharacterFlags(bool publish = true)
        {
            int flags = Stats.Get(CharacterStat.Flags);
            if (this is NpcCharacter npc)
            {
                flags = (StatCollection.IsUnset(flags) ? 0 : flags) | RetailNpcCharacterFlags;
                // Template flags also drive boss and combat policy. Replace only their wire
                // contribution, retaining live changes such as charm, shops and protection.
                if (publish && npc.MobTemplate is { PublishedCharacterFlags: int published } template)
                {
                    int authored = template.Stats.GetValueOrDefault((int)CharacterStat.Flags);
                    int removed = authored & ~published;
                    int added = published & ~authored;
                    flags = (flags & ~removed) | added;
                }
                if (npc.MobTemplate?.SpawnProtection != null)
                {
                    flags &= ~(int)AORebirth.Enums.ItemFlags.CanBeAttacked;
                    if (npc.Attackable)
                        flags &= ~(int)CharacterFlags.HasBlueName;
                    else
                        flags |= (int)CharacterFlags.HasBlueName;
                }
                if (npc.Attackable)
                    flags |= (int)AORebirth.Enums.ItemFlags.CanBeAttacked;
            }
            if (Stats.TryGetValue(CharacterStat.GmLevel, out int gmLevel) && gmLevel > 0)
            {
                flags &= ~(int)CharacterFlags.NpcStyleFlag28;
                flags |= (int)CharacterFlags.HasBlueName;
            }
            return flags;
        }

        /// <summary>
        /// Builds a SimpleCharFullUpdate (SCFU) spawn packet from current character state.
        /// Structure follows ZoneEngine SimpleCharFullUpdate.ConstructMessage without capture/runtime special cases.
        /// </summary>
        public override SimpleCharFullUpdateMessage BuildSpawnMessage()
        {
            int visualFlags = Stats.Get(CharacterStat.VisualFlags);
            // Social cloth/mesh path not implemented yet.
            // bool socialOnly = (visualFlags & 0x40) != 0;
            // bool showSocial = (visualFlags & 0x20) != 0;

            int playfieldId = Playfield != null ? Playfield.ClientPlayfieldId : 0;

            // Predicted movement not implemented; use current transform.
            MsgVector3 coordinates = Position ?? new MsgVector3();
            MsgQuaternion heading = Rotation ?? new MsgQuaternion();

            string? name = Name;
            int characterFlags = GetClientCharacterFlags();

            int maxHealth = Stats.GetOrZero(CharacterStat.MaxHealth);
            int currentHealth = Stats.GetOrZero(CharacterStat.Health);
            int monsterData = Stats.Get(CharacterStat.MonsterData);
            // No Scale stat is full size (100). MonsterScale is at least 1 and fits the wire field: a shrink buff on a small
            // body (Super Cool Lizard 295697, Scale -90 on a base of 50) took it to -40, and the spawn validator refused
            // the player's login over it.
            int scale = Stats.TryGetValue(CharacterStat.Scale, out int heldScale) && !StatCollection.IsUnset(heldScale)
                ? Stats.Get(CharacterStat.Scale)
                : DefaultMonsterScale;
            int monsterScale = Math.Clamp(scale, 1, short.MaxValue);

            int petMasterInstance = Stats.Get(CharacterStat.PetMaster);
            int headMesh = Stats.Get(CharacterStat.HeadMesh);
            int runSpeedBase = Stats.GetOrZero(CharacterStat.RunSpeed, StatDetail.Base);
            int npcFamily = Stats.Get(CharacterStat.NPCFamily);
            int losHeight = Stats.GetOrZero(CharacterStat.LOSHeight);
            // Every non-player gets the NPC character info. NPCFamily 0 is a real family (Newland Militia Guard and
            // 78 other templates); sending those as a PC made the client never show them.
            bool isNpc = !IsPlayer;
            if (StatCollection.IsUnset(npcFamily))
                npcFamily = 0;

            // Unset VisualFlags truncates to 722 on the wire; live NPC SCFUs use 31.
            short wireVisualFlags = StatCollection.IsUnset(visualFlags)
                ? (isNpc ? (short)31 : (short)0)
                : (short)visualFlags;

            int race = Stats.Get(CharacterStat.Race, StatDetail.Base);
            int expansions = Stats.Get(CharacterStat.Expansion);
            if (this is NpcCharacter { MobTemplate.UseOwnerExpansions: true, PetOwner: Player owner }
                && owner.Identity.Instance == petMasterInstance)
                expansions = owner.Stats.GetOrZero(CharacterStat.Expansion);

            var scfu = new SimpleCharFullUpdateMessage
            {
                Identity = Identity,
                Version = 58,
                PlayfieldId = playfieldId,
                Coordinates = coordinates,
                Heading = heading,
                Appearance = new Appearance
                {
                    Side = (Side)Stats.GetOrZero(CharacterStat.Side, StatDetail.Base),
                    Fatness = (Fatness)Stats.GetOrZero(CharacterStat.Fatness, StatDetail.Base),
                    Breed = (Breed)Stats.GetOrZero(CharacterStat.Breed, StatDetail.Base),
                    Gender = (Gender)Stats.GetOrZero(CharacterStat.Sex, StatDetail.Base),
                    // Unset race defaults to 1 (not 0) for a valid Appearance.
                    Race = (uint)(StatCollection.IsUnset(race) ? 1 : race)
                },
                // Legacy display mode: the legacy title prefixes the wire name (validated in game; no retail capture has a non-empty legacy title).
                Name = IsPlayer && !StatCollection.IsUnset(visualFlags) && (visualFlags & 0x180) == 0
                    ? (Playfield?.GetService<GameData.PvpLegacyTitleCatalog>()?.TitleFor(Stats.GetOrZero(CharacterStat.PvP_Rating)) is { Length: > 0 } legacyTitle
                        ? legacyTitle + " " + name
                        : name)
                    : name,
                CharacterFlags = (CharacterFlags)characterFlags,
                AccountFlags = (short)Stats.GetOrZero(CharacterStat.AccountFlags),
                Expansions = StatCollection.IsUnset(expansions)
                    ? (isNpc ? (short)3 : (short)0)
                    : (short)expansions,
                Level = (short)Stats.GetOrZero(CharacterStat.Level),
                MonsterScale = (short)monsterScale,
                VisualFlags = wireVisualFlags,
                // The byte after VisualFlags is the body shape (Gamecode.dll 0x1007813a reads it into SimpleChar+0x208,
                // as AppearanceUpdate's robe byte does in 0x1007199f): 1 while a worn robe shows.
                VisibleTitle = (byte)(_wearRobe ? 1 : 0),
                RunSpeedBase = (short)runSpeedBase,
                Flags2 = 0,
                Unknown2 = 0,
                ActiveNanos = BuildActiveNanos(),
                Waypoints = Motor.CopyRemainingWaypoints(),
                TextureOverrides = CopyTextureOverrides(),
                Textures = BuildTextures(isNpc),
                Meshes = BuildMeshes(headMesh)
            };

            // A pet names its master in the SCFU owner field (Flags2 0x4, HasOwner): the client reads that instance
            // (Gamecode.dll 0x100797d5, into SimpleChar+0x318) and applies it as PetMaster (196) when non-zero
            // (0x10078b54..0x10078b70). Tab targeting counts an NPC whose PetMaster is the player, a teammate or a
            // raid member as friendly (N3Msg_GetCloseTarget 0x1001c49a); without it a teammate's pet tabs as hostile.
            if (!StatCollection.IsUnset(petMasterInstance) && petMasterInstance != 0)
            {
                scfu.Flags2 |= 0x4;
                scfu.OwnerInstance = petMasterInstance;
            }

            if (FightingTarget.Instance != 0)
            {
                scfu.FightingTarget = FightingTarget;
                // A fighting NPC also lists its SAW attack weapons, so a client that arrives mid-fight (and missed the
                // SAW sent when the fight started) shows it attacking (retail ICC Peacekeeper on Doley, capture
                // 2026-10-28T13:37:48Z: RMVI, THCQ).
                if (isNpc)
                    scfu.AttackWeapons = BuildSpecialAttacks();
            }

            if (isNpc)
            {
                scfu.CharacterInfo = new SimpleNpcInfo
                {
                    Family = (short)npcFamily,
                    LosHeight = (short)losHeight
                };

                scfu.AdditionalFlags |= SimpleCharFullUpdateFlags.UnknownDataFlag;
                if (this is not NpcCharacter { MobTemplate.FullUpdateUnknownFlag2: true })
                    scfu.SuppressedFlags |= SimpleCharFullUpdateFlags.UnknownFlag2;
            }
            else
            {
                var pcInfo = new SimplePcInfo
                {
                    CurrentNano = (uint)Stats.GetOrZero(CharacterStat.CurrentNano),
                    // Live zoning SCFU restores the subgroup identity before FullCharacter loads its roster.
                    Team = Stats.GetOrZero(CharacterStat.Team),
                    Swim = 5,
                    StrengthBase = ClampToShort(Stats.GetOrZero(CharacterStat.Strength, StatDetail.Base)),
                    AgilityBase = ClampToShort(Stats.GetOrZero(CharacterStat.Agility, StatDetail.Base)),
                    StaminaBase = ClampToShort(Stats.GetOrZero(CharacterStat.Stamina, StatDetail.Base)),
                    IntelligenceBase = ClampToShort(Stats.GetOrZero(CharacterStat.Intelligence, StatDetail.Base)),
                    SenseBase = ClampToShort(Stats.GetOrZero(CharacterStat.Sense, StatDetail.Base)),
                    PsychicBase = ClampToShort(Stats.GetOrZero(CharacterStat.Psychic, StatDetail.Base))
                };

                // Existing DAO character projection owns these strings. The codec writes
                // both only when HasVisibleName is set; missing names are legitimate empty strings.
                if (this is Player namedPlayer && scfu.CharacterFlags.HasFlag(CharacterFlags.HasVisibleName))
                {
                    pcInfo.FirstName = namedPlayer.FirstName ?? string.Empty;
                    pcInfo.LastName = namedPlayer.LastName ?? string.Empty;
                }
                if (this is Player orgPlayer && orgPlayer.Organization is { } organization)
                {
                    pcInfo.OrgId = organization.Id;
                    pcInfo.OrgName = organization.Name;
                }

                scfu.CharacterInfo = pcInfo;
            }

            scfu.Health = Math.Max(0, maxHealth);
            scfu.HealthDamage = scfu.Health - Math.Clamp(currentHealth, 0, scfu.Health);

            if (Playfield?.GetService<IGameData>()
                    ?.TryGetPlayfieldCharacterAppearanceOverride(playfieldId, out uint appearanceMonsterData) == true)
            {
                scfu.MonsterData = appearanceMonsterData;
            }
            else if (!StatCollection.IsUnset(monsterData) && monsterData != 0)
            {
                scfu.MonsterData = (uint)monsterData;
            }
            else
            {
                scfu.MonsterData = 0;
            }

            scfu.MonsterScale = (short)monsterScale;
            scfu.MovementStatus = Motor.BuildMovementStatus();

            if (!StatCollection.IsUnset(petMasterInstance) && petMasterInstance != 0)
            {
                scfu.AdditionalFlags = SimpleCharFullUpdateFlags.UnknownFlag6
                    | SimpleCharFullUpdateFlags.IsPet
                    | SimpleCharFullUpdateFlags.UnknownDataFlag;
            }

            // These two full-update bits also occur on ownerless NPCs. Only PetMaster
            // supplies the owner identity and the owner field in Flags2.
            if (this is NpcCharacter { MobTemplate.AppearanceFlags: { } bits })
            {
                const SimpleCharFullUpdateFlags mask = SimpleCharFullUpdateFlags.UnknownFlag6 | SimpleCharFullUpdateFlags.IsPet;
                scfu.AdditionalFlags = (scfu.AdditionalFlags & ~mask) | bits;
            }

            if (!StatCollection.IsUnset(headMesh) && headMesh != 0)
            {
                scfu.HeadMesh = (uint)headMesh;
            }

            return scfu;
        }

        internal TextureOverride[]? CopyTextureOverrides()
            => _textureOverrides == null ? null : CloneTextureOverrides(_textureOverrides);

        static TextureOverride[] CloneTextureOverrides(IReadOnlyList<TextureOverride> overrides)
        {
            var copy = new TextureOverride[overrides.Count];
            for (int i = 0; i < copy.Length; i++)
            {
                TextureOverride entry = overrides[i];
                copy[i] = new TextureOverride
                {
                    Material = entry.Material,
                    Texture = entry.Texture,
                    Unknown1 = entry.Unknown1,
                    Unknown2 = entry.Unknown2
                };
            }

            return copy;
        }

        /// <summary>Texture places as they appear on this character's own spawn packet.</summary>
        internal Texture[] BuildWireTextures() => BuildTextures(!IsPlayer);

        private Texture[] BuildTextures(bool isNpc)
        {
            // Live Beach Leet SCFU carries zero textures; five zero placeholders break the tail shape.
            if (Textures.Count == 0)
                return isNpc ? [] : CreateDefaultTextures();

            Texture[] textures = isNpc ? new Texture[Textures.Count] : CreateDefaultTextures();
            if (isNpc)
            {
                for (int i = 0; i < Textures.Count; i++)
                {
                    AOTextures entry = Textures[i];
                    textures[i] = new Texture
                    {
                        Place = entry.place,
                        Id = entry.Texture,
                        Unknown = 0
                    };
                }

                return textures;
            }

            foreach (AOTextures entry in Textures)
            {
                if (entry.place < 0 || entry.place >= textures.Length)
                    continue;

                textures[entry.place] = new Texture
                {
                    Place = entry.place,
                    Id = entry.Texture,
                    Unknown = 0
                };
            }

            return textures;
        }

        private Mesh[] BuildMeshes(int headMesh)
        {
            var meshes = new List<Mesh>(Meshes);

            // The head slot is only filled from the stat when nothing worn occupies it: a helmet
            // mesh must survive, and unequipping it brings the character's own head back.
            if (!StatCollection.IsUnset(headMesh) && headMesh != 0 && !HasHeadSlotMesh(meshes))
            {
                // Listed with the other position-0 meshes, after them (live AppearanceUpdate 2026-10-06T19:14:34Z).
                int after = meshes.FindLastIndex(mesh => mesh.Position == 0);
                meshes.Insert(
                    after + 1,
                    new Mesh
                    {
                        Position = 0,
                        Id = (uint)headMesh,
                        OverrideTextureId = 0,
                        Layer = (byte)MeshLayer.Equipment
                    });
            }

            return meshes.ToArray();
        }

        /// <summary>
        /// The head the character shows: a worn or template head-slot mesh, else the HeadMesh stat. 0 when none.
        /// </summary>
        internal int ResolveShownHeadMesh()
        {
            IReadOnlyList<Mesh> meshes = Meshes;
            for (int i = 0; i < meshes.Count; i++)
            {
                if (meshes[i].Position == 0 && meshes[i].Layer == (byte)MeshLayer.Equipment && meshes[i].Id != 0)
                    return unchecked((int)meshes[i].Id);
            }

            int headMesh = Stats.Get(CharacterStat.HeadMesh);
            return StatCollection.IsUnset(headMesh) ? 0 : headMesh;
        }

        static bool HasHeadSlotMesh(List<Mesh> meshes)
        {
            for (int i = 0; i < meshes.Count; i++)
            {
                if (meshes[i].Position == 0 && meshes[i].Layer == (byte)MeshLayer.Equipment)
                    return true;
            }

            return false;
        }

        protected static byte ClampToByte(int value)
        {
            if (value < 0)
                return 0;
            if (value > byte.MaxValue)
                return byte.MaxValue;
            return (byte)value;
        }

        protected static int ClampProfession(int value)
        {
            if (value < 0)
                return 0;
            if (value > (int)Profession.Shade)
                return (int)Profession.Shade;
            return value;
        }

        private static short ClampToShort(int value) =>
            (short)Math.Clamp(value, short.MinValue, short.MaxValue);

        private static Texture[] CreateDefaultTextures() =>
        [
            new Texture { Place = 0, Id = 0, Unknown = 0 },
            new Texture { Place = 1, Id = 0, Unknown = 0 },
            new Texture { Place = 2, Id = 0, Unknown = 0 },
            new Texture { Place = 3, Id = 0, Unknown = 0 },
            new Texture { Place = 4, Id = 0, Unknown = 0 }
        ];

    }
}
