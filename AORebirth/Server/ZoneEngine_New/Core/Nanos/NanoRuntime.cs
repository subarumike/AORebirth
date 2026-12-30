namespace ZoneEngine_New.Core.Nanos
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    using AORebirth.Enums;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

    using Utility;

    using ZoneEngine_New.Core.Data;
    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.Helpers;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Movement;
    using ZoneEngine_New.Core.Network;
    using ZoneEngine_New.Core.Playfield;
    using ZoneEngine_New.Core.Playfield.Locality;

    using ModuleHooks = ZoneEngine_New.Core.Modules.ModuleHooks;
    using ModuleCooldowns = ZoneEngine_New.Core.Modules.ModuleCooldowns;
    using CooldownKind = AORebirth.Modules.Events.CooldownKind;
    using CooldownKey = AORebirth.Modules.Events.CooldownKey;
    using PlayerActionKind = AORebirth.Modules.Events.PlayerActionKind;
    using PlayerActionOutcome = AORebirth.Modules.Events.PlayerActionOutcome;
    using ActionRefusal = AORebirth.Modules.Events.ActionRefusal;
    using CombatSource = AORebirth.Modules.Events.CombatSource;
    using CombatResult = AORebirth.Modules.Events.CombatResult;

    /// <summary>
    /// Drives nano casts and NCU entries: gates a cast, runs the cast bar, lands or refuses the
    /// buff, starts the recharge lockout, and tells the clients involved.
    /// State lives on <see cref="Character"/>; this type owns the sequencing and the packets.
    /// </summary>
    public static class NanoRuntime
    {
        /// <summary>Advances the cast bar and expires NCU entries. Called from the character tick.</summary>
        public static void Tick(Character character, DateTime nowUtc)
        {
            ArgumentNullException.ThrowIfNull(character);

            PendingNanoCast? cast = character.PendingCast;
            if (cast != null && cast.IsReady(nowUtc))
            {
                // Clear first: the execute-time gate must not see this cast as "already casting".
                character.CancelNanoCast();
                using (ModuleCooldowns.During(PlayerActionKind.NanoCast, cast.Spell.Id))
                    Complete(character, cast, nowUtc);
            }

            character.TickDetachedEffects(nowUtc);
            TickPeriodicEffects(character, nowUtc);

            List<Buff> expired = character.DrainExpiredBuffs(nowUtc);
            for (int i = 0; i < expired.Count; i++)
                AnnounceBuffRemoved(character, expired[i]);
        }

        /// <summary>
        /// Repeated hits and child-nano casts due on this character's buffs. Ticks are collected first: a
        /// killing tick empties NCU, so no buff list is walked while effects run.
        /// </summary>
        static void TickPeriodicEffects(Character character, DateTime nowUtc)
        {
            IReadOnlyList<Buff> buffs = character.Buffs;
            if (buffs.Count == 0 || character.IsDead)
                return;

            List<(Buff Buff, ItemSpell Spell)>? due = null;
            var spells = new List<ItemSpell>();
            for (int i = 0; i < buffs.Count; i++)
            {
                spells.Clear();
                buffs[i].CollectDueTicks(nowUtc, spells);
                for (int s = 0; s < spells.Count; s++)
                    (due ??= new()).Add((buffs[i], spells[s]));
            }

            if (due == null)
                return;

            Playfield? playfield = character.Playfield;
            if (playfield == null)
                return;

            IInventoryRepository inventory = playfield.GetRequiredService<IInventoryRepository>();
            IItemBuilder items = playfield.GetRequiredService<IItemBuilder>();
            DynelRegistry registry = playfield.GetRequiredService<DynelRegistry>();
            for (int i = 0; i < due.Count; i++)
            {
                if (character.IsDead)
                    return;

                (Buff buff, ItemSpell spell) = due[i];
                if (!character.TryGetBuff(buff.Id, out Buff? active) || !ReferenceEquals(buff, active))
                    continue;
                if (Buff.IsScheduledModifier(spell))
                {
                    character.AdmitTimedModifier(buff, spell);
                    continue;
                }
                // A lost external caster cannot be replaced by the owner for a new launch.
                Character? source = registry.TryGet(buff.Source, out Dynel? dynel) && dynel is Character caster
                    ? caster
                    : null;
                if (source != null && (source.IsDead || !ReferenceEquals(source.Playfield, playfield)))
                    source = null;
                buff.ExecutePeriodicSpell(character, source, spell, inventory, items, nowUtc);
            }
        }

        /// <summary>
        /// Death empties NCU, except the <see cref="NanoSpell.SurvivesDeath"/> (DontRemoveOnDeath) entries, and drops a
        /// cast in flight, ignoring CanCancel.
        /// </summary>
        public static void ClearBuffsOnDeath(Character character)
        {
            ArgumentNullException.ThrowIfNull(character);
            character.ClearDetachedEffects();

            PendingNanoCast? cast = character.PendingCast;
            character.CancelNanoCast();
            if (cast != null)
                CastResolved(character, cast, PlayerActionOutcome.Interrupted, detail: "caster died");
            List<Buff> removed = character.RemoveBuffs(static buff => !buff.SurvivesDeath && buff.DeathEffect == null);
            for (int i = 0; i < removed.Count; i++)
                AnnounceBuffRemoved(character, removed[i]);
        }

        /// <summary>
        /// A charm's end empties the released NPC's NCU: buffs its charmer and their friends ran on it while it served
        /// must not stay on a monster that turns back on them. Removed as stripped, so no buff end effect runs.
        /// </summary>
        public static void ClearBuffsOnCharmEnd(Character character)
        {
            ArgumentNullException.ThrowIfNull(character);

            character.CancelNanoCast();
            List<Buff> removed = character.RemoveAllBuffs(BuffRemovalReason.Stripped);
            for (int i = 0; i < removed.Count; i++)
                AnnounceBuffRemoved(character, removed[i]);
        }

        /// <summary>
        /// Up-front gate for a client cast request. On success the cast bar starts and the world
        /// sees CastNanoSpell; the buff itself lands only when the bar finishes.
        /// </summary>
        public static NanoCastRefusal TryStartCast(
            Character caster,
            int nanoId,
            Identity target,
            DateTime nowUtc)
        {
            ArgumentNullException.ThrowIfNull(caster);

            if (nanoId <= 0)
            {
                LogCastRefused(caster, nanoId, target, NanoCastRefusal.NotUploaded, phase: "start", detail: "nanoId<=0");
                return NanoCastRefusal.NotUploaded;
            }

            //This is smelly! - Delmus
            // Same click often delivers two start packets; the second must not refresh/remove.
            // if (caster.IsDuplicateRecentNanoLand(nanoId, target, nowUtc))
            //     return NanoCastRefusal.None;

            if (!TryResolveSpell(caster, nanoId, out NanoSpell? spell) || spell == null)
            {
                LogCastRefused(
                    caster,
                    nanoId,
                    target,
                    NanoCastRefusal.NotUploaded,
                    phase: "start",
                    detail: "spell resolve failed");
                Refuse(caster, NanoCastRefusal.NotUploaded);
                CastAttempted(caster, nanoId, target, NanoCastRefusal.NotUploaded, null, nowUtc);
                return NanoCastRefusal.NotUploaded;
            }

            // A self-only nano lands on the caster whatever the client had targeted.
            if (spell.IsSelfOnly)
                target = caster.Identity;

            Character? recipient = ResolveTarget(caster, spell, target);
            int nanoCost = ResolveNanoCost(caster, spell);
            NanoCastAttempt attempt = BuildAttempt(caster, spell, recipient, nanoCost, nowUtc);
            NanoCastRefusal refusal = NanoCastRules.Evaluate(attempt);
            if (refusal == NanoCastRefusal.None && spell.TravelEffect != null
                && !NanoTravelAnchor.CanExecute(caster, recipient, spell))
                refusal = NanoCastRefusal.InvalidTarget;
            if (refusal == NanoCastRefusal.None && caster is Player)
                refusal = PlayerCastGate(caster, spell, recipient);
            // Start-only: do not begin a cast the target cannot hold. Land-time NCU is checked
            // again in TryApplyBuff; a mid-cast capacity change still finishes the cast.
            if (refusal == NanoCastRefusal.None && !TargetCanHoldBuff(spell, recipient))
                refusal = NanoCastRefusal.NotEnoughNcu;

            // A stronger nano of the same strain already on the target: refused before the cast, so nothing is spent
            // (a lower root on a better-rooted target used to cast, cost its nano and fail on landing).
            if (refusal == NanoCastRefusal.None && TargetRunsBetterNano(spell, recipient))
                refusal = NanoCastRefusal.BetterNanoRunning;

            if (refusal == NanoCastRefusal.None && spell.IsHostile && !IsHostileNanoTarget(caster, recipient))
                refusal = NanoCastRefusal.InvalidTarget;

            if (refusal == NanoCastRefusal.None && !spell.IsHostile)
                refusal = FriendlyNanoTargetRefusal(caster, recipient);

            if (refusal == NanoCastRefusal.None && (IsNoCombat(caster) || IsNoCombat(recipient)))
                refusal = NanoCastRefusal.InvalidTarget;

            // A nano whose SpawnItem can only make a Unique the caster already holds is refused before anything is spent.
            string? heldUnique = null;
            if (refusal == NanoCastRefusal.None && caster is Player uniqueHolder && caster.Playfield is { } castPlayfield
                && Inventory.UniqueSpawnCheck.TryFindHeldUniqueOnly(spell, uniqueHolder,
                    castPlayfield.GetRequiredService<GameData.IGameData>(),
                    castPlayfield.GetRequiredService<Inventory.IItemTemplateCatalog>(), out string uniqueName))
            {
                refusal = NanoCastRefusal.UniqueItemHeld;
                heldUnique = uniqueName;
            }

            if (refusal != NanoCastRefusal.None)
            {
                LogCastRefused(caster, nanoId, target, refusal, phase: "start", attempt: attempt, spell: spell);
                if (heldUnique != null)
                    ClientFeedback.SendFormatted(caster, ClientFeedback.AlreadyHaveUniqueItem, heldUnique);
                else
                    Refuse(caster, refusal);
                CastAttempted(caster, nanoId, target, refusal, spell, nowUtc);
                return refusal;
            }

            int attackTime = NanoDelayCalculator.AttackTimeCentiseconds(
                spell.AttackDelayCentiseconds,
                spell.AttackDelayCapCentiseconds,
                caster.Stats.GetOrZero(CharacterStat.AggDef),
                caster.Stats.GetOrZero(CharacterStat.NanoCInit));

            // A hostile cast at a player, or a friendly one at a PvP-enabled player, flags the caster for PvP.
            if (caster is Player castingPlayer)
            {
                if (spell.IsHostile)
                    PvpAttackerFlag.OnHostileAction(castingPlayer, recipient!);
                else
                    PvpAttackerFlag.OnFriendlyAction(castingPlayer, recipient!);
            }

            // Casting a nano gives a sneaking caster away, as an aimed shot or a sneak attack does.
            caster.BreakSneak();

            Identity resolvedTarget = recipient!.Identity;
            var cast = new PendingNanoCast(spell, resolvedTarget, nanoCost, attackTime, nowUtc)
            {
                RequestTimestamp = ModuleHooks.RequestNow,
                OriginalTravelAnchor = spell.IsRecall ? (caster as Player)?.RecallAnchor : null,
                OriginalTravelTeam = spell.TravelEffect == null ? 0 : NanoTravelAnchor.TeamId(caster)
            };
            caster.BeginNanoCast(cast);

            // The nano cost is paid as the cast starts; an interrupted or refused cast does not refund it.
            if (spell.TravelEffect == null)
                SpendNano(caster, nanoCost);
            AnnounceCastStarted(caster, spell.Id, resolvedTarget);
            CastAttempted(caster, spell.Id, resolvedTarget, NanoCastRefusal.None, spell, nowUtc);

            // Instant nanos have no cast bar; land them in the same tick.
            if (cast.IsReady(nowUtc))
            {
                caster.CancelNanoCast();
                using (ModuleCooldowns.During(PlayerActionKind.NanoCast, spell.Id))
                    Complete(caster, cast, nowUtc);
            }

            return NanoCastRefusal.None;
        }

        /// <summary>Reads a nano template. False when the id is not a template.</summary>
        public static bool TryGetSpell(Character caster, int nanoId, out NanoSpell? spell)
        {
            ArgumentNullException.ThrowIfNull(caster);
            spell = null;
            return nanoId > 0 && TryResolveSpell(caster, nanoId, out spell) && spell != null;
        }

        /// <summary>
        /// The <see cref="TryStartCast"/> gates without refusing, logging or starting anything:
        /// caster state, requirements, nano cost, target NCU and hostile-target legality.
        /// </summary>
        public static bool CanStartCast(Character caster, NanoSpell spell, Character recipient, DateTime nowUtc)
            => PreviewStartCast(caster, spell, recipient, nowUtc) == NanoCastRefusal.None;

        internal static NanoCastRefusal PreviewStartCast(Character caster, NanoSpell spell, Character recipient, DateTime nowUtc)
        {
            ArgumentNullException.ThrowIfNull(caster);
            ArgumentNullException.ThrowIfNull(spell);
            ArgumentNullException.ThrowIfNull(recipient);

            if (IsNoCombat(caster) || IsNoCombat(recipient))
                return NanoCastRefusal.InvalidTarget;

            // A self-only nano would land on the caster instead.
            if (spell.IsSelfOnly && !ReferenceEquals(caster, recipient))
                return NanoCastRefusal.InvalidTarget;

            NanoCastAttempt attempt = BuildAttempt(caster, spell, recipient, ResolveNanoCost(caster, spell), nowUtc);
            NanoCastRefusal refusal = NanoCastRules.Evaluate(attempt);
            if (refusal != NanoCastRefusal.None)
                return refusal;
            if (!TargetCanHoldBuff(spell, recipient))
                return NanoCastRefusal.NotEnoughNcu;
            if (spell.IsHostile)
                return IsHostileNanoTarget(caster, recipient) ? NanoCastRefusal.None : NanoCastRefusal.InvalidTarget;
            return FriendlyNanoTargetRefusal(caster, recipient);
        }

        /// <summary>
        /// Spell removal of one nano id. Absent ids are a successful no-op.
        /// Uncancellable and hostile buffs are removed.
        /// </summary>
        public static bool TryStripNano(Character owner, int nanoId)
        {
            ArgumentNullException.ThrowIfNull(owner);
            if (nanoId <= 0)
                return false;

            if (owner.TryRemoveBuff(nanoId, BuffRemovalReason.Stripped, out Buff? removed)
                == BuffRemovalOutcome.Removed
                && removed != null)
                AnnounceBuffRemoved(owner, removed);

            return true;
        }

        /// <summary>
        /// Spell removal of every buff whose strain matches. Strain 0 is refused so a
        /// strainless buff is not wiped by an empty argument.
        /// </summary>
        public static bool TryStripStrain(Character owner, int strain)
        {
            ArgumentNullException.ThrowIfNull(owner);
            if (strain <= 0)
                return false;

            var matching = new List<int>();
            foreach (Buff buff in owner.Buffs)
            {
                if (buff.NanoStrain == strain)
                    matching.Add(buff.Id);
            }

            for (int i = 0; i < matching.Count; i++)
            {
                if (owner.TryRemoveBuff(matching[i], BuffRemovalReason.Stripped, out Buff? removed)
                    == BuffRemovalOutcome.Removed
                    && removed != null)
                    AnnounceBuffRemoved(owner, removed);
            }

            return true;
        }

        /// <summary>
        /// Native RemoveBuff uses a strict NCU ceiling, a school and a maximum count. The original descriptions
        /// of Minor NCU Crash and NCU Crash establish the ceiling and count. Andrew's Nano Remover uses the
        /// same opcode for both buffs and debuffs.
        /// </summary>
        public static bool TryStripSchool(Character owner, int ncuLimit, int school, int count)
        {
            ArgumentNullException.ThrowIfNull(owner);
            if (ncuLimit <= 0 || school is < 1 or > 5 || count <= 0)
                return false;

            int matches = 0;
            foreach (Buff buff in owner.Buffs)
            {
                if (!InRange(buff))
                    continue;

                // The native selection order and the strip eligibility of protected or zero-cost entries
                // are unknown. Leave this school untouched whenever either could change the result.
                if (buff.NcuCost == 0 || ((NanoFlags)buff.Flags & (NanoFlags.NotRemovable | NanoFlags.NoRemoveNoNCUFriendly)) != 0
                    || (!buff.IsHostile && !buff.CanCancel) || ++matches > count)
                    return false;
            }

            if (matches == 0)
                return true;

            List<Buff> removed = owner.RemoveBuffs(InRange);
            foreach (Buff buff in removed)
                AnnounceBuffRemoved(owner, buff);
            return true;

            bool InRange(Buff buff)
                => buff.NcuCost < ncuLimit && buff.Stats.TryGetValue(CharacterStat.School, out int actual) && actual == school;
        }

        /// <summary>
        /// ReduceNanoStrainDuration: every NCU entry of <paramref name="strain"/> on <paramref name="owner"/> ends
        /// <paramref name="seconds"/> sooner. One that this runs out leaves NCU as a strip does (its OnTerminate runs);
        /// the rest keep running, and the client is told the time they have left.
        /// </summary>
        public static bool ReduceStrainDuration(Character owner, int strain, int seconds)
        {
            ArgumentNullException.ThrowIfNull(owner);
            if (strain <= 0 || seconds <= 0)
                return false;

            DateTime nowUtc = DateTime.UtcNow;
            var amount = TimeSpan.FromSeconds(seconds);
            var matching = new List<Buff>();
            foreach (Buff buff in owner.Buffs)
            {
                if (buff.NanoStrain == strain)
                    matching.Add(buff);
            }

            for (int i = 0; i < matching.Count; i++)
            {
                Buff buff = matching[i];
                if (buff.ExpiresAtUtc - amount <= nowUtc)
                {
                    if (owner.TryRemoveBuff(buff.Id, BuffRemovalReason.Stripped, out Buff? removed)
                        == BuffRemovalOutcome.Removed
                        && removed != null)
                        AnnounceBuffRemoved(owner, removed);
                    continue;
                }

                owner.ShortenBuff(buff, amount);
                SendRemainingDuration(owner, buff, nowUtc);
            }

            return true;
        }

        /// <summary>
        /// A zone transfer ends every <see cref="NanoSpell.RemovesOnZone"/> NCU entry and re-checks every other entry's
        /// PlayShiftRequirements (action 136) against <paramref name="owner"/> where it now stands: one it no longer
        /// meets is removed as a strip removes it (274416 [Level > 200]). Returns how many went.
        /// </summary>
        public static int StripPlayshiftFailures(Character owner)
        {
            ArgumentNullException.ThrowIfNull(owner);
            var failing = new List<int>();
            foreach (Buff buff in owner.Buffs)
            {
                if (buff.RemovesOnZone
                    || !buff.MeetsActionRequirements(stat => owner.Stats.Get(stat), ActionType.PlayShiftRequirements,
                        owner.ResolveRequirement))
                    failing.Add(buff.Id);
            }

            int removed = 0;
            foreach (int nanoId in failing)
            {
                if (StripBuff(owner, nanoId))
                    removed++;
            }

            return removed;
        }

        /// <summary>
        /// Removes one NCU entry whatever its CanCancel says, as a strip does: its OnTerminate runs and observers see
        /// it go. False when <paramref name="owner"/> does not have it.
        /// </summary>
        public static bool StripBuff(Character owner, int nanoId)
        {
            ArgumentNullException.ThrowIfNull(owner);
            if (owner.TryRemoveBuff(nanoId, BuffRemovalReason.Stripped, out Buff? removed) != BuffRemovalOutcome.Removed
                || removed == null)
                return false;

            AnnounceBuffRemoved(owner, removed);
            return true;
        }

        /// <summary>
        /// Removes every NCU entry another character put on <paramref name="owner"/>: debuffs, DoTs and
        /// buffs cast by others. What the owner or its own items cast on it (source = owner) stays, as do
        /// entries with no recorded source.
        /// </summary>
        public static int StripForeignBuffs(Character owner)
        {
            ArgumentNullException.ThrowIfNull(owner);

            Identity self = owner.Identity;
            List<Buff> removed = owner.RemoveBuffs(
                buff => buff.Source.Instance != 0 && buff.Source != self);
            for (int i = 0; i < removed.Count; i++)
                AnnounceBuffRemoved(owner, removed[i]);
            return removed.Count;
        }

        /// <summary>Spell removal of every NCU entry, including uncancellable buffs.</summary>
        public static bool StripAllBuffs(Character owner)
        {
            ArgumentNullException.ThrowIfNull(owner);

            List<Buff> removed = owner.RemoveAllBuffs(BuffRemovalReason.Stripped);
            for (int i = 0; i < removed.Count; i++)
                AnnounceBuffRemoved(owner, removed[i]);
            return true;
        }

        /// <summary>
        /// Owner-driven NCU removal. Refuses buffs that are absent, hostile, or flagged
        /// uncancellable instead of silently dropping the request.
        /// </summary>
        public static BuffRemovalOutcome TryCancelBuff(Character owner, int nanoId)
            => TryCancelBuff(owner, nanoId, DateTime.UtcNow);

        internal static BuffRemovalOutcome TryCancelBuff(Character owner, int nanoId, DateTime nowUtc)
        {
            ArgumentNullException.ThrowIfNull(owner);

            BuffRemovalOutcome outcome = owner.TryRemoveBuff(
                nanoId,
                BuffRemovalReason.Cancelled,
                out Buff? removed);

            switch (outcome)
            {
                case BuffRemovalOutcome.Removed when removed != null:
                    AnnounceBuffRemoved(owner, removed);
                    if (owner is Player player && !player.IsDead)
                        player.RunCancellationEffects(removed, nowUtc);
                    break;

                case BuffRemovalOutcome.NotCancellable:
                    Refuse(owner, "That nano program cannot be cancelled.");
                    break;
            }

            return outcome;
        }

        /// <summary>
        /// Drops a cast bar in flight and tells nearby clients. Successful cast completion
        /// clears via <see cref="Character.CancelNanoCast"/> without this packet.
        /// </summary>
        public static bool InterruptCast(Character character)
        {
            ArgumentNullException.ThrowIfNull(character);

            PendingNanoCast? cast = character.PendingCast;
            if (cast == null)
                return false;

            int nanoId = cast.Spell.Id;
            character.CancelNanoCast();
            AnnounceCastInterrupted(character, nanoId);
            CastResolved(character, cast, PlayerActionOutcome.Interrupted);
            return true;
        }

        /// <summary>
        /// Lands a nano immediately: no cast bar, recharge, nano spend, or upload check.
        /// Buffs occupy NCU; instant nanos just run their OnUse effects. <paramref name="areaSpread"/> (an area nano
        /// catching everything in range): a hostile nano also lands on targets the source could not attack directly,
        /// except pets owned by the source or its team/raid.
        /// </summary>
        public static bool TryApplyImmediate(
            Character source,
            Character target,
            int nanoId,
            IItemBuilder items,
            IInventoryRepository inventory,
            DateTime nowUtc,
            bool gmApply = false,
            bool areaSpread = false,
            bool weaponProc = false)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(items);
            ArgumentNullException.ThrowIfNull(inventory);

            return nanoId > 0 && !target.IsDead && NanoCastFunctions.TryResolveChild(items, nanoId, out var spell)
                && spell != null && ApplyChild(source, target, spell, items, inventory, nowUtc, gmApply, areaSpread, weaponProc);
        }

        internal static bool ApplyChild(Character source, Character target, NanoSpell spell, IItemBuilder items,
            IInventoryRepository inventory, DateTime nowUtc, bool gmApply = false, bool areaSpread = false, bool weaponProc = false,
            bool aggregateArea = false)
        {
            if (target.IsDead || !ReferenceEquals(source.Playfield, target.Playfield))
                return false;
            // Some OnHit rows select the opponent even though their child is solely the wielder's buff (Glory).
            if (weaponProc && spell.IsBuff && !spell.IsHostile && spell.IsSelfOnly
                && spell.SpellList.TryGetValue(EventType.OnUse, out List<ItemSpell>? effects) && effects.Count > 0)
                target = source;

            return LandImmediate(source, target, spell, inventory, items, nowUtc, gmApply, areaSpread,
                aggregateArea: aggregateArea);
        }

        /// <summary>
        /// Lands a friendly paid buff after the caller durably commits its admitted NCU state and payment.
        /// A service NPC supplies the cast, so only the nano's authored recipient requirements apply.
        /// </summary>
        static bool TryApplyPaidBuff(NpcCharacter source, Player target, PaidBuffSelection selection, DateTime nowUtc,
            Action<IReadOnlyList<ActiveNanoRecord>> persistAdmission)
        {
            Playfield? playfield = target.Playfield;
            if (source.IsDead || target.IsDead || playfield == null || !ReferenceEquals(source.Playfield, playfield)
                || playfield.GetService<IItemTemplateCatalog>() is not { } catalog
                || !TryResolvePaidBuff(source, target, catalog, selection, out NanoSpell spell))
                return false;

            return LandImmediate(source, target, spell, playfield.GetRequiredService<IInventoryRepository>(),
                playfield.GetRequiredService<IItemBuilder>(), nowUtc, persistAdmission: persistAdmission);
        }

        internal readonly record struct PaidBuffSelection(int NanoId, bool UsesNativeRecipientRequirements);

        /// <summary>Admits a paid basket, then publishes each cast after the complete NCU state is durable.</summary>
        internal static bool TryApplyPaidBuffs(NpcCharacter source, Player target, IReadOnlyList<PaidBuffSelection> selections,
            DateTime nowUtc, Action<IReadOnlyList<ActiveNanoRecord>> persistAdmission)
        {
            if (selections.Count == 1)
                return TryApplyPaidBuff(source, target, selections[0], nowUtc, persistAdmission);

            Playfield? playfield = target.Playfield;
            if (selections.Count == 0 || source.IsDead || target.IsDead || playfield == null
                || !ReferenceEquals(source.Playfield, playfield)
                || playfield.GetService<IItemTemplateCatalog>() is not { } catalog)
                return false;

            var spells = new List<NanoSpell>(selections.Count);
            foreach (PaidBuffSelection selection in selections)
            {
                if (!TryResolvePaidBuff(source, target, catalog, selection, out NanoSpell spell))
                    return false;

                spells.Add(spell);
            }

            var inventory = playfield.GetRequiredService<IInventoryRepository>();
            var items = playfield.GetRequiredService<IItemBuilder>();
            if (!target.TryApplyPaidBuffBatch(spells, source.Identity, nowUtc, persistAdmission, out var changes))
                return false;

            foreach (var change in changes)
            {
                Buff applied = change.Applied;
                AnnounceCastStarted(source, applied.Id, target.Identity);
                AnnounceCastFinished(source, applied.Id, landed: true);
                AnnounceReplaced(target, change.Replaced, applied);
                SendNanoDuration(source, target, applied);
                FinishPaidBuff(source, target, applied, inventory, items, catalog, nowUtc);
            }

            return true;
        }

        static bool TryResolvePaidBuff(NpcCharacter source, Player target, IItemTemplateCatalog catalog,
            PaidBuffSelection selection, out NanoSpell spell)
        {
            spell = null!;
            if (selection.NanoId <= 0 || !catalog.TryGet(selection.NanoId, out ItemTemplate template) || !template.IsNanoProgram)
                return false;

            spell = NanoSpell.From(template);
            bool valid = selection.UsesNativeRecipientRequirements
                ? IsPaidLinkedRecipient(spell)
                : IsPaidBuffTemplate(catalog, spell);
            return valid && MeetsPaidRecipientRequirements(source, target, spell, selection.UsesNativeRecipientRequirements);
        }

        internal static bool IsPaidBuffTemplate(IItemTemplateCatalog catalog, NanoSpell spell)
            => spell.IsBuff && !spell.IsHostile && !spell.IsSelfOnly && spell.DurationCentiseconds > 0
                && spell.SpellList.TryGetValue(EventType.OnUse, out List<ItemSpell>? effects)
                && effects.Count > 0 && (effects.TrueForAll(effect => ItemTemplate.IsDeferredBuffEffect(effect) || Buff.IsPositivePeriodicVitalHit(effect))
                    || TryGetPaidHealthHeal(catalog, spell, effects, out _));

        // The existing paid path publishes OnUse effects after the durable buff and cash commit.
        // A native max-health buff's one matching heal can run there without adding a side effect at admission.
        static bool TryGetPaidHealthHeal(IItemTemplateCatalog catalog, NanoSpell spell, List<ItemSpell> effects,
            out NanoSpell child)
        {
            child = null!;
            if (spell.SpellList.Count != 1 || effects.Count != 2
                || !IsImmediateTargetEffect(effects[0], FunctionType.Modify)
                || !effects[0].TryReadInt(0, out int maxStat) || maxStat != (int)CharacterStat.MaxHealth
                || !effects[0].TryReadInt(1, out int amount) || amount <= 0
                || !IsImmediateTargetEffect(effects[1], FunctionType.CastNano)
                || !effects[1].TryReadInt(0, out int childId)
                || !catalog.TryGet(childId, out var template) || !template.IsNanoProgram)
                return false;

            child = NanoSpell.From(template);
            return !child.IsBuff && !child.IsHostile && !child.IsSelfOnly && child.DurationCentiseconds == 0
                && child.Actions.Count == 0 && child.SpellList.Count == 1
                && child.SpellList.TryGetValue(EventType.OnUse, out var heal) && heal.Count == 1
                && IsImmediateTargetEffect(heal[0], FunctionType.Hit)
                && heal[0].TryReadInt(0, out int healthStat) && healthStat == (int)CharacterStat.Health
                && heal[0].TryReadInt(1, out int minimum) && minimum == amount
                && heal[0].TryReadInt(2, out int maximum) && maximum == amount;
        }

        static void FinishPaidBuff(Character source, Character target, Buff buff, IInventoryRepository inventory,
            IItemBuilder items, IItemTemplateCatalog catalog, DateTime nowUtc)
        {
            if (buff.SpellList.TryGetValue(EventType.OnUse, out var effects)
                && TryGetPaidHealthHeal(catalog, buff, effects, out var heal))
            {
                LandImmediate(source, target, heal, inventory, items, nowUtc, paidServiceHeal: true);
                return;
            }

            ExecuteOnUseEffects(source, target, buff, skipPassiveModifiers: true, inventory, items, effectUtc: nowUtc);
        }

        static bool IsImmediateTargetEffect(ItemSpell effect, FunctionType function)
            => effect.Is(function) && effect.Target == (int)ItemTarget.Target
                && effect.TickCount == 1 && effect.TickInterval == 0 && effect.Requirements.Count == 0;

        // A verified one-shot delivery wrapper may point to a self-targeted native child.
        // Its passive modifiers already belong to the NCU owner. Recurring effects must hit that same owner.
        internal static bool IsPaidLinkedRecipient(NanoSpell spell)
            => spell.IsBuff && !spell.IsHostile && spell.DurationCentiseconds > 0
                && spell.SpellList.Count == 1 && spell.SpellList.TryGetValue(EventType.OnUse, out var effects)
                && effects.Count > 0 && effects.TrueForAll(effect =>
                    Buff.IsPositivePeriodicVitalHit(effect) || IsPaidLinkedModifier(effect));

        static bool IsPaidLinkedModifier(ItemSpell effect)
            => (effect.Is(FunctionType.Modify) || effect.Is(FunctionType.Skill))
                && effect.Target is (int)ItemTarget.Target or (int)ItemTarget.Wearer or (int)ItemTarget.User
                && effect.TickCount == 1 && effect.TickInterval == 0 && effect.Requirements.Count == 0
                && effect.TryReadInt(0, out int stat)
                && stat is not ((int)CharacterStat.Health or (int)CharacterStat.CurrentNano or (int)CharacterStat.Cash)
                && effect.TryReadInt(1, out int amount) && (amount > 0 || (stat == (int)CharacterStat.NPCostModifier && amount < 0));

        internal static bool MeetsPaidRecipientRequirements(NpcCharacter source, Player target, ItemTemplate template,
            bool usesNativeRecipientRequirements = false)
        {
            if (!template.CanBindUseRequirements(target, source)
                || !template.MeetsActionRequirements(stat => target.Stats.Get(stat), ActionType.PlayShiftRequirements,
                target.ResolveRequirement))
                return false;

            if (usesNativeRecipientRequirements)
                return template.MeetsRecipientRequirements(source, target);

            var recipient = new RequirementSubject(stat => target.Stats.Get(stat),
                ItemTemplate.WithActionTarget(target.ResolveRequirement, source, target));
            var provider = new RequirementSubject(stat => source.Stats.Get(stat),
                ItemTemplate.WithActionTarget(source.ResolveRequirement, source, target));
            return template.MeetsTargetActionRequirements(ActionType.ToUse, provider, recipient);
        }

        /// <summary>Applies a reviewed passive environment effect using existing NCU and announcement machinery.</summary>
        internal static bool TryApplyEnvironmentalPassiveBuff(
            Identity source, Character target, NanoSpell spell, DateTime nowUtc, Action publishTrigger)
        {
            if (source == Identity.None || target.IsDead)
                return false;

            target.TryApplyBuff(spell, source, nowUtc, out Buff? applied, out IReadOnlyList<Buff> replaced);
            if (applied == null)
                return false;

            // The retained Smoke Bomb sequences use the trap for the cast and its instance for CA98.
            Announce(target, new CastNanoSpellMessage
            {
                Identity = target.Identity, NanoId = spell.Id, Target = target.Identity,
                Unknown = 0, Unknown1 = 1, Caster = source
            });
            publishTrigger();
            AnnounceCastFinished(target, spell.Id, landed: true);
            AnnounceReplaced(target, replaced, spell);
            Announce(target, new CharacterActionMessage
            {
                Identity = target.Identity, Unknown = 0, Action = CharacterActionType.SetNanoDuration,
                Target = new Identity { Type = IdentityType.NanoProgram, Instance = spell.Id },
                Parameter1 = source.Instance, Parameter2 = applied.DurationCentiseconds
            });
            return true;
        }

        /// <summary>
        /// Applies a child to a recipient selected by TeamCastNano. The Leadership, Governance and Director children
        /// are positive XP buffs with the hostile bit set. Keep their NCU and cancel semantics while landing them
        /// without hostile combat checks or debuff effects in this fan-out.
        /// </summary>
        internal static bool TryApplyTeamChild(
            Character source,
            Character target,
            NanoSpell spell,
            IItemBuilder items,
            IInventoryRepository inventory,
            DateTime nowUtc)
            => !target.IsDead && ReferenceEquals(source.Playfield, target.Playfield)
                && LandImmediate(source, target, spell, inventory, items, nowUtc,
                beneficialApplication: spell.IsHostile && IsTeamExperienceBonus(spell));

        // A holder-bound proc keeps its original flags and NCU rules. It is not
        // an incoming attack on the wearer and must not break other buffs as a debuff.
        internal static bool TryApplyHolderProc(Character holder, NanoSpell spell, IInventoryRepository inventory,
            IItemBuilder items, DateTime nowUtc)
            => !holder.IsDead && LandImmediate(holder, holder, spell, inventory, items, nowUtc, beneficialApplication: true);

        static bool IsTeamExperienceBonus(NanoSpell spell)
        {
            if (!spell.IsBuff || spell.SpellList.Count != 1
                || !spell.SpellList.TryGetValue(EventType.OnUse, out List<ItemSpell>? effects) || effects.Count != 1)
                return false;

            ItemSpell effect = effects[0];
            return (FunctionType)effect.FunctionType == FunctionType.Modify
                && (ItemTarget)effect.Target is ItemTarget.User or ItemTarget.Wearer
                && effect.TryReadInt(0, out int stat) && stat == (int)CharacterStat.XPModifier
                && effect.TryReadInt(1, out int amount) && amount > 0;
        }

        /// <summary>
        /// Lands <paramref name="spell"/> at once. <paramref name="gmApply"/> (a GM's .give nano): combat legality does
        /// not apply, so a hostile-flagged nano such as PvP Enabled (202732) lands on any living character, and the
        /// target does not treat the GM as an attacker. NCU and strain rules still apply.
        /// </summary>
        static bool LandImmediate(
            Character source,
            Character target,
            NanoSpell spell,
            IInventoryRepository inventory,
            IItemBuilder items,
            DateTime nowUtc,
            bool gmApply = false,
            bool areaSpread = false,
            bool beneficialApplication = false,
            Action<IReadOnlyList<ActiveNanoRecord>>? persistAdmission = null,
            bool paidServiceHeal = false,
            bool aggregateArea = false)
        {
            if (!spell.CanBindUseRequirements(target, source))
                return false;
            bool isHostileApplication = spell.IsHostile && !beneficialApplication;
            if (!gmApply)
            {
                // The paid friendly service has already validated the NPC's interaction and recipient.
                if ((persistAdmission == null && !paidServiceHeal && IsNoCombat(source)) || IsNoCombat(target))
                    return false;

                // An area spread never lands on its source; anything else it reaches must be one the source could attack.
                if (isHostileApplication && (areaSpread
                        ? !NanoCastFunctions.IsCaughtByHostileArea(source, target)
                        : !IsHostileNanoTarget(source, target)))
                    return false;

                if (isHostileApplication && target.IsEvading)
                    return false;

                // A proc or a nano's child resists by strain like a cast does.
                if (isHostileApplication && target.ResistsNanoStrain(spell.NanoStrain))
                    return false;

            }

            if (!TryCommitTravel(source, target, spell, out var committedTravel))
                return false;

            if (!spell.IsBuff)
            {
                AnnounceLand();
                FlagHelper();
                ExecuteOnUseEffects(source, target, spell, skipPassiveModifiers: false, inventory, items,
                    committedTravel, nowUtc);
                return true;
            }

            BuffApplyDecision decision = target.TryApplyBuff(
                spell,
                source.Identity,
                nowUtc,
                out Buff? applied,
                out IReadOnlyList<Buff> replaced,
                AnnounceLand,
                persistAdmission);

            if (applied == null)
            {
                if (source is Player)
                    Refuse(source, decision);
                return false;
            }

            FlagHelper();
            AnnounceReplaced(target, replaced, spell);

            SendNanoDuration(source, target, applied);
            if (persistAdmission != null && target.Playfield?.GetService<IItemTemplateCatalog>() is { } catalog)
                FinishPaidBuff(source, target, applied, inventory, items, catalog, nowUtc);
            else
                ExecuteOnUseEffects(source, target, spell, skipPassiveModifiers: true, inventory, items, effectUtc: nowUtc);
            if (isHostileApplication && !gmApply)
                OnDebuffLanded(source, target, applied);
            return true;

            void FlagHelper()
            {
                if (!gmApply && !spell.IsHostile && source is Player helper)
                    PvpAttackerFlag.OnFriendlyAction(helper, target);
            }

            void AnnounceLand()
            {
                if (aggregateArea)
                    return; // AreaFormula follows the admitted recipients' effects.
                // Only publish after admission (stacking, NCU and persistence).
                if (persistAdmission == null)
                {
                    AnnounceImmediateLand(source, target, spell.Id);
                    return;
                }
                // The service NPC owns the cast animation and its completion. The recipient gets the buff duration.
                AnnounceCastStarted(source, spell.Id, target.Identity);
                AnnounceCastFinished(source, spell.Id, landed: true);
            }
        }

        static void Complete(Character caster, PendingNanoCast cast, DateTime nowUtc)
        {
            NanoSpell spell = cast.Spell;
            Character? recipient = ResolveTarget(caster, spell, cast.Target);

            // Everything the up-front gate checked can have changed while the bar ran. The nano cost was
            // already paid at the start, so it is not checked again.
            NanoCastAttempt attempt = BuildAttempt(caster, spell, recipient,
                nanoCost: spell.TravelEffect == null ? 0 : cast.NanoCost, nowUtc);
            NanoCastRefusal refusal = NanoCastRules.Evaluate(attempt);
            if (refusal == NanoCastRefusal.None && spell.TravelEffect != null
                && (NanoTravelAnchor.TeamId(caster) != cast.OriginalTravelTeam
                    || !NanoTravelAnchor.CanExecute(caster, recipient, spell) || (spell.IsRecall
                    && !ReferenceEquals((caster as Player)?.RecallAnchor, cast.OriginalTravelAnchor))))
                refusal = NanoCastRefusal.InvalidTarget;
            // Cast bar already went out via CastNanoSpell; refusal must clear it.
            if (refusal != NanoCastRefusal.None)
            {
                LogCastRefused(
                    caster,
                    spell.Id,
                    cast.Target,
                    refusal,
                    phase: "complete",
                    attempt: attempt,
                    spell: spell);
                AnnounceCastInterrupted(caster, spell.Id);
                Refuse(caster, refusal);
                CastFailed(caster, cast, refusal, nowUtc);
                return;
            }

            if ((spell.IsHostile && !IsHostileNanoTarget(caster, recipient)) || IsNoCombat(recipient))
            {
                AnnounceCastInterrupted(caster, spell.Id);
                Refuse(caster, NanoCastRefusal.InvalidTarget);
                CastFailed(caster, cast, NanoCastRefusal.InvalidTarget, nowUtc);
                return;
            }

            NanoCastRefusal friendlyRefusal = spell.IsHostile
                ? NanoCastRefusal.None
                : FriendlyNanoTargetRefusal(caster, recipient);
            if (friendlyRefusal != NanoCastRefusal.None)
            {
                AnnounceCastInterrupted(caster, spell.Id);
                Refuse(caster, friendlyRefusal);
                CastFailed(caster, cast, friendlyRefusal, nowUtc);
                return;
            }

            // Duplicate instant-cast packets can both reach Complete before the land window closes.
            if (!caster.TryClaimNanoLand(spell.Id, cast.Target, nowUtc))
            {
                LogUtil.Debug(
                    DebugInfoDetail.Engine,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Nano cast duplicate land suppressed caster={0} nano={1} target={2}",
                        caster.Identity.Instance,
                        spell.Id,
                        cast.Target.Instance));
                CastResolved(caster, cast, PlayerActionOutcome.Failed, ActionRefusal.Other, detail: "duplicate land");
                return;
            }

            // A hostile nano cast on oneself is an area centred on the caster (Active Distributed Entanglement 85222):
            // there is no target to resist it, so the caster's own resists are never rolled. Each character the area
            // catches rolls its own strain resist and nano defense (NanoCastFunctions.AreaCastNano).
            bool rollsRecipient = spell.IsHostile && !ReferenceEquals(caster, recipient);

            // A finished hostile cast pulls the NPC whether it lands, is resisted or is refused; a resetting NPC ignores it.
            if (spell.IsHostile)
                AddHostileThreat(caster, recipient!);

            // The resist rolls come before FinishNanoCasting: its Parameter1 is the client's "landed" flag.
            string? resisted = rollsRecipient ? RollCastResist(caster, recipient!, spell, cast) : null;
            bool landed = resisted == null;
            IReadOnlySet<ItemSpell>? committedTravel = null;
            if (landed && spell.TravelEffect != null)
            {
                if (!TryCommitTravel(caster, recipient!, spell, out committedTravel))
                {
                    AnnounceCastInterrupted(caster, spell.Id);
                    Refuse(caster, NanoCastRefusal.InvalidTarget);
                    CastFailed(caster, cast, NanoCastRefusal.InvalidTarget, nowUtc);
                    return;
                }
                SpendNano(caster, cast.NanoCost);
            }

            AnnounceCastFinished(caster, spell.Id, landed);

            // NoTimerNotify nanos finish with no lockout. Everyone else waits the raw template delay, landed or not.
            int recharge = (spell.Flags & (int)NanoFlags.NoTimerNotify) != 0
                ? 0
                : NanoDelayCalculator.RechargeTimeCentiseconds(spell.RechargeDelayCentiseconds);
            caster.StartNanoRecharge(recharge, nowUtc);
            // Module API 1.6: the client is told nothing of the recharge, so its end is found by the tick.
            if (recharge > 0 && caster is Player)
            {
                ModuleHooks.CooldownStarted(caster, CooldownKind.NanoRecharge, 0, caster.NanoRechargeLength,
                    PlayerActionKind.NanoCast, spell.Id);
                caster.TrackModuleLockEnd(CooldownKind.NanoRecharge, 0, caster.NanoRechargeUntilUtc, caster.NanoRechargeLength);
            }

            // Resisted: the cast is spent and costs only the recharge. The client pushes the nano's own lock and its
            // school locks only for a landed cast (Gamecode 0x1005060e), so the server does not lock the line either.
            if (!landed)
            {
                ClientFeedback.Send(caster, ClientFeedback.TargetResisted);
                CastResolved(caster, cast, PlayerActionOutcome.Resisted, detail: resisted);
                return;
            }

            // A landed nano with a line cooldown (stat 643, or the longer local cooldown 254) locks its strain for the
            // caster. Persisted with an absolute expiry, so it keeps running while the player is logged out, and
            // FullCharacter shows the client what is left after a zone change or login.
            if (spell.NanoLineLockCentiseconds > 0 && spell.NanoStrain > 0)
            {
                int lineSeconds = (int)Math.Ceiling(spell.NanoLineLockCentiseconds / 100.0);
                caster.LockNanoLine(spell.NanoStrain, lineSeconds, nowUtc);
                // The client reads the line cooldown from the nano itself; it is sent no length.
                if (caster is Player)
                {
                    TimeSpan lineLength = TimeSpan.FromSeconds(lineSeconds);
                    ModuleHooks.CooldownStarted(caster, CooldownKind.NanoLine, spell.NanoStrain, lineLength,
                        PlayerActionKind.NanoCast, spell.Id);
                    caster.TrackModuleLockEnd(CooldownKind.NanoLine, spell.NanoStrain, nowUtc + lineLength, lineLength);
                }
            }

            if (!spell.IsBuff)
            {
                ClientFeedback.Send(caster, ClientFeedback.NanoExecutedSuccessfully);
                ExecuteOnUseEffects(caster, recipient!, spell, skipPassiveModifiers: false, committedTravel: committedTravel, effectUtc: nowUtc);
                CastExecuted(caster, cast, nowUtc);
                return;
            }

            BuffApplyDecision decision = recipient!.TryApplyBuff(
                spell,
                caster.Identity,
                nowUtc,
                out Buff? applied,
                out IReadOnlyList<Buff> replaced);

            // Cast already finished and spent nano. Apply refusal (e.g. NCU) does not interrupt it.
            if (applied == null)
            {
                LogUtil.Debug(
                    DebugInfoDetail.Engine,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Nano apply refused caster={0} nano={1} target={2} decision={3} ncu={4}/{5} strain={6} stacking={7} ncuCost={8}",
                        caster.Identity.Instance,
                        spell.Id,
                        recipient.Identity.Instance,
                        decision,
                        recipient.UsedNcu,
                        recipient.MaxNcu,
                        spell.NanoStrain,
                        spell.StackingOrder,
                        spell.NcuCost));
                Refuse(caster, decision);
                // The cast finished and was spent; only the buff did not take (NCU, a better nano running).
                CastResolved(caster, cast, PlayerActionOutcome.Failed, ActionRefusal.Target, detail: "buff not applied");
                return;
            }

            // Player casts use SetNanoDuration for NCU display (legacy never Buff-adds on land).
            // Buff remove is only for a different nano leaving a shared nano line.
            AnnounceReplaced(recipient, replaced, spell);

            ClientFeedback.Send(caster, ClientFeedback.NanoExecutedSuccessfully);
            SendNanoDuration(caster, recipient, applied);
            ExecuteOnUseEffects(caster, recipient, spell, skipPassiveModifiers: true, effectUtc: nowUtc);
            if (spell.IsHostile)
                OnDebuffLanded(caster, recipient, applied, addThreat: false);
            CastExecuted(caster, cast, nowUtc);
            LogUtil.Debug(
                DebugInfoDetail.Engine,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Nano landed caster={0} nano={1} target={2} ncu={3}/{4} duration={5}cs recharge={6}cs",
                    caster.Identity.Instance,
                    spell.Id,
                    recipient.Identity.Instance,
                    recipient.UsedNcu,
                    recipient.MaxNcu,
                    applied.DurationCentiseconds,
                    recharge));
        }

        // ---- module API 1.6: action events (players only) ----

        /// <summary>A player's cast request decided: Started (refusal None) or Refused.</summary>
        static void CastAttempted(Character caster, int nanoId, Identity target, NanoCastRefusal refusal, NanoSpell? spell,
            DateTime nowUtc)
        {
            if (caster is not Player player)
                return;
            if (refusal == NanoCastRefusal.None)
            {
                ModuleHooks.ActionAttempted(player, PlayerActionKind.NanoCast, nanoId, PlayerActionOutcome.Started, target: target);
                return;
            }

            ModuleHooks.ActionAttempted(player, PlayerActionKind.NanoCast, nanoId, PlayerActionOutcome.Refused,
                ModuleRefusal(refusal), target: target, cooldown: LockOf(refusal, spell),
                readyIn: ReadyIn(caster, refusal, spell, nowUtc), detail: NanoCastRules.Describe(refusal));
        }

        /// <summary>
        /// Rolls the target's resists against a finished hostile cast: an evading NPC, the target's Resist Nano for the
        /// strain, then nano defense (DamageCalculator.ResolveNanoLand). Returns the resist reason, or null when it lands.
        /// </summary>
        static string? RollCastResist(Character caster, Character recipient, NanoSpell spell, PendingNanoCast cast)
        {
            // An evading NPC is untouchable on its way home.
            if (recipient.IsEvading)
            {
                LogUtil.Debug(
                    DebugInfoDetail.Engine,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Nano resisted by evading target caster={0} nano={1} target={2}",
                        caster.Identity.Instance,
                        spell.Id,
                        cast.Target.Instance));
                ModuleHooks.CombatResolved(caster, recipient, CombatSource.Nano, spell.Id, CombatResult.Evaded, 0, 0);
                return "target evading";
            }

            // The target's Resist Nano for this strain (e.g. 10% Snare) won the roll.
            if (recipient.ResistsNanoStrain(spell.NanoStrain))
            {
                LogUtil.Debug(
                    DebugInfoDetail.Engine,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Nano resisted by strain caster={0} nano={1} target={2} strain={3} chance={4}%",
                        caster.Identity.Instance,
                        spell.Id,
                        cast.Target.Instance,
                        spell.NanoStrain,
                        recipient.NanoStrainResistPercent(spell.NanoStrain)));
                ModuleHooks.CombatResolved(caster, recipient, CombatSource.Nano, spell.Id, CombatResult.Resisted, 0, 0);
                return "strain resist";
            }

            // The target's nano defense (Nano Resist + Add All Def.) beat the nano's attack skills + Add All Off.
            // The curve may need tuning.
            if (!DamageCalculator.ResolveNanoLand(caster, recipient, spell, out int attackRating, out int defenseRating, out int landChance))
            {
                LogUtil.Debug(
                    DebugInfoDetail.Engine,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Nano resisted caster={0} nano={1} target={2} attack={3} defense={4} landChance={5}%",
                        caster.Identity.Instance,
                        spell.Id,
                        cast.Target.Instance,
                        attackRating,
                        defenseRating,
                        landChance));
                ModuleHooks.CombatResolved(caster, recipient, CombatSource.Nano, spell.Id, CombatResult.Resisted, 0, 0);
                return "nano defense";
            }

            return null;
        }

        static void CastExecuted(Character caster, PendingNanoCast cast, DateTime nowUtc)
        {
            if (caster is Player player && player.Playfield is { } field)
                field.GetService<SpawnService>()?.OnActivityCast(player, cast.Target, cast.Spell.Id);
            if (caster is NpcCharacter npc && cast.Target == caster.Identity)
                npc.Brain?.OnSelfNanoExecuted(cast.Spell.Id, nowUtc);
            CastResolved(caster, cast, PlayerActionOutcome.Executed);
        }

        /// <summary>A started cast ended: <paramref name="outcome"/> with the request it came from.</summary>
        static void CastResolved(Character caster, PendingNanoCast cast, PlayerActionOutcome outcome,
            ActionRefusal refusal = ActionRefusal.None, CooldownKey? cooldown = null, TimeSpan readyIn = default, string detail = "")
        {
            if (caster is Player player)
                ModuleHooks.ActionResolved(player, PlayerActionKind.NanoCast, cast.Spell.Id, outcome, refusal, target: cast.Target,
                    cooldown: cooldown, readyIn: readyIn, detail: detail, requestTimestamp: cast.RequestTimestamp);
        }

        /// <summary>A started cast refused when its bar finished (the gate checked again).</summary>
        static void CastFailed(Character caster, PendingNanoCast cast, NanoCastRefusal refusal, DateTime nowUtc)
        {
            if (caster is Player)
                CastResolved(caster, cast, PlayerActionOutcome.Failed, ModuleRefusal(refusal), LockOf(refusal, cast.Spell),
                    ReadyIn(caster, refusal, cast.Spell, nowUtc), NanoCastRules.Describe(refusal));
        }

        static ActionRefusal ModuleRefusal(NanoCastRefusal refusal) => refusal switch
        {
            NanoCastRefusal.Recharging or NanoCastRefusal.NanoLineLocked => ActionRefusal.Cooldown,
            NanoCastRefusal.AlreadyCasting => ActionRefusal.Busy,
            NanoCastRefusal.NotUploaded or NanoCastRefusal.RequirementsNotMet or NanoCastRefusal.UniqueItemHeld
                or NanoCastRefusal.CantReplaceOther => ActionRefusal.Requirements,
            NanoCastRefusal.NotEnoughNano => ActionRefusal.Resources,
            NanoCastRefusal.NotEnoughNcu or NanoCastRefusal.InvalidTarget or NanoCastRefusal.TargetDead
                or NanoCastRefusal.BetterNanoRunning or NanoCastRefusal.FriendlyOnNpc or NanoCastRefusal.FriendlyOnEnemy
                or NanoCastRefusal.TargetInVehicle => ActionRefusal.Target,
            NanoCastRefusal.OutOfRange => ActionRefusal.Range,
            NanoCastRefusal.NoLineOfSight => ActionRefusal.LineOfSight,
            NanoCastRefusal.CasterDead or NanoCastRefusal.CasterStunned or NanoCastRefusal.CasterInVehicle
                or NanoCastRefusal.MustStandStill or NanoCastRefusal.Swimming or NanoCastRefusal.Crawling
                or NanoCastRefusal.Falling or NanoCastRefusal.MustStandUp => ActionRefusal.State,
            _ => ActionRefusal.Other
        };

        static CooldownKey? LockOf(NanoCastRefusal refusal, NanoSpell? spell) => refusal switch
        {
            NanoCastRefusal.Recharging => new CooldownKey(CooldownKind.NanoRecharge, 0),
            NanoCastRefusal.NanoLineLocked when spell != null => new CooldownKey(CooldownKind.NanoLine, spell.NanoStrain),
            _ => null
        };

        static TimeSpan ReadyIn(Character caster, NanoCastRefusal refusal, NanoSpell? spell, DateTime nowUtc) => refusal switch
        {
            NanoCastRefusal.Recharging => caster.NanoRechargeUntilUtc - nowUtc,
            NanoCastRefusal.NanoLineLocked when spell != null => caster.NanoLineLocks.Remaining(spell.NanoStrain, nowUtc),
            _ => TimeSpan.Zero
        };

        static NanoCastAttempt BuildAttempt(
            Character caster,
            NanoSpell spell,
            Character? recipient,
            int nanoCost,
            DateTime nowUtc)
            => new()
            {
                CasterIsDead = caster.IsDead,
                PlayfieldRestricted = caster.IsPlayer && caster.Playfield?.MetaData?.BlockPlayerNanoCasts == true,
                CasterIsStunned = caster.IsStunned,
                CasterIsCasting = caster.IsCastingNano,
                CasterIsRecharging = caster.IsInNanoRecharge(nowUtc),
                NanoLineLocked = spell.NanoStrain > 0 && caster.NanoLineLocks.IsLocked(spell.NanoStrain, nowUtc),
                // NPC casts are not upload gated; an NPC's list only holds its equipped crystals.
                IsUploaded = !caster.IsPlayer || caster.UploadedNanoIds.Contains(spell.Id),
                // OnTarget leaves the target's stats cannot answer (a running nano line, a perk, a worn item) read the
                // target itself, as item use does: Gallant Slave 230372 needs the charm (line 202) on the target.
                RequirementsMet = spell.MeetsActionRequirements(
                    stat => caster.Stats.Get(stat),
                    ActionType.ToUse,
                    resolve: ItemTemplate.WithActionTarget(
                        caster.ResolveRequirement, caster, recipient),
                    getTargetStat: recipient == null ? null : stat => recipient.Stats.Get(stat),
                    resolveTarget: recipient == null
                        ? null
                        : ItemTemplate.WithActionTarget(recipient.ResolveRequirement, caster, recipient))
                    && (recipient == null || spell.CanBindUseRequirements(recipient, caster)),
                TargetExists = recipient != null,
                TargetIsDead = recipient?.IsDead == true,
                CurrentNano = caster.Stats.GetOrZero(CharacterStat.CurrentNano),
                NanoCost = nanoCost
            };

        /// <summary>
        /// Start-time NCU preview. Instant, hostile, and NoRemoveNoNCUFriendly nanos skip it.
        /// Land still re-checks via <see cref="BuffApplyRules"/>; failure there finishes the
        /// cast without applying.
        /// </summary>
        /// <summary>
        /// A debuff landing can break crowd control already on the target, and a player's debuff
        /// always puts the player on an NPC's hate list, so debuffing an idle mob pulls it.
        /// A pacified NPC still ignores that threat. <paramref name="addThreat"/> is false when the
        /// finished cast already added it.
        /// </summary>
        static void OnDebuffLanded(Character caster, Character recipient, Buff applied, bool addThreat = true)
        {
            // NPC AI self-casts can carry hostile flags. Their state transitions are not incoming debuffs.
            if (caster is NpcCharacter && ReferenceEquals(caster, recipient))
                return;

            recipient.RollBuffBreaks(BuffBreakCause.Debuff, caster, except: applied);
            if (addThreat)
                AddHostileThreat(caster, recipient);
        }

        /// <summary>
        /// A player's hostile nano puts the player on the NPC's hate list (ignored while resetting or pacified). A
        /// player's pet's does the same for the pet, and for its owner (NpcBrain.AddThreatFrom).
        /// </summary>
        static void AddHostileThreat(Character caster, Character recipient)
        {
            if (recipient is NpcCharacter npc && !ReferenceEquals(caster, recipient)
                && (caster.IsPlayer || caster is NpcCharacter { PetOwner: Player }))
                npc.Brain?.AddThreatFrom(caster, Ai.NpcAiRules.ProximityHate);
        }

        /// <summary>Tells the client each buff a landing pushed out; a recast of the same nano is not a removal.</summary>
        static void AnnounceReplaced(Character owner, IReadOnlyList<Buff> replaced, NanoSpell landed)
        {
            for (int i = 0; i < replaced.Count; i++)
            {
                if (replaced[i].Id != landed.Id)
                    AnnounceBuffRemoved(owner, replaced[i]);
            }
        }

        static bool TargetCanHoldBuff(NanoSpell spell, Character? recipient)
        {
            if (recipient == null || !spell.IsBuff || !spell.ConsumesNcu)
                return true;

            // Same cap the landing uses, so a cast is never refused for NCU the buff would not need.
            BuffApplyDecision decision = BuffApplyRules.Evaluate(
                spell,
                recipient.Buffs,
                recipient.BuffNcuCapacity,
                out _);
            return decision != BuffApplyDecision.RefusedNotEnoughNcu;
        }

        /// <summary>The landing's stacking rule, asked up front: a stronger nano of the strain already runs on the target.</summary>
        static bool TargetRunsBetterNano(NanoSpell spell, Character? recipient)
        {
            if (recipient == null || !spell.IsBuff || spell.StackingLines.Count == 0)
                return false;

            return BuffApplyRules.Evaluate(spell, recipient.Buffs, recipient.BuffNcuCapacity, out _)
                == BuffApplyDecision.RefusedStrainStronger;
        }

        static bool TryResolveSpell(Character caster, int nanoId, out NanoSpell? spell)
        {
            spell = null;
            Playfield? playfield = caster.Playfield;
            if (playfield == null)
                return false;

            ItemTemplate template = playfield
                .GetRequiredService<IItemBuilder>()
                .CreateTemplate(nanoId, nanoId, quality: 1);
            if (template.Id != nanoId)
                return false;

            spell = NanoSpell.From(template);
            return true;
        }

        static int ResolveNanoCost(Character caster, NanoSpell spell)
            => NanoCostCalculator.Compute(
                spell.NanoPointCost,
                caster.Stats.GetOrZero(CharacterStat.NPCostModifier),
                (Breed)caster.Stats.GetOrZero(CharacterStat.Breed));

        static void SpendNano(Character caster, int cost)
        {
            if (cost <= 0)
                return;

            int remaining = Math.Max(0, caster.Stats.GetOrZero(CharacterStat.CurrentNano) - cost);
            caster.Stats.Set(CharacterStat.CurrentNano, remaining, StatDetail.Base, dirty: true);
        }

        /// <summary>A NoCombat NPC (not attackable): it neither casts nanos nor has nanos cast on it.</summary>
        static bool IsNoCombat(Character? character) => character is NpcCharacter { Attackable: false };

        /// <summary>
        /// Hostile nanos may land on the caster. Other targets still have to be legal to attack.
        /// </summary>
        static bool IsHostileNanoTarget(Character caster, Character? target)
            => target != null && (ReferenceEquals(caster, target) || CombatRules.CanAttack(caster, target));

        /// <summary>Side (stat 33) of monsters.</summary>
        const int MonsterSide = 3;

        /// <summary>The client's nano range ceiling in metres (Gamecode.dll 1008636b).</summary>
        const int MaxNanoRange = 40;

        /// <summary>
        /// The client's own gates on a player starting a nano (Gamecode.dll 1004f9c4), in its order, so a modified client
        /// cannot skip them: not in a vehicle, standing still, not swimming, crawling or falling, standing up, a target not
        /// in a vehicle, a CannotRefresh nano only when its strain is not already running on the caster (1004f96d), the
        /// target in range (1008636b) and in line of sight (10058c2f). A cast on oneself skips range and line of sight.
        /// </summary>
        static NanoCastRefusal PlayerCastGate(Character caster, NanoSpell spell, Character? recipient)
        {
            if (caster.Stats.GetOrZero(CharacterStat.MechData) != 0)
                return NanoCastRefusal.CasterInVehicle;
            if (caster.Motor.IsMoving)
                return NanoCastRefusal.MustStandStill;

            switch ((MovementState)caster.Stats.GetOrZero(CharacterStat.CurrentMovementMode))
            {
                case MovementState.Swim:
                    return NanoCastRefusal.Swimming;
                case MovementState.Crawl:
                    return NanoCastRefusal.Crawling;
            }

            if (caster.Motor.IsFalling)
                return NanoCastRefusal.Falling;

            switch ((MovementState)caster.Stats.GetOrZero(CharacterStat.CurrentMovementMode))
            {
                case MovementState.Sit:
                case MovementState.RootedCanSit:
                case MovementState.Sleep:
                case MovementState.Lounge:
                    return NanoCastRefusal.MustStandUp;
            }

            if (recipient == null || ReferenceEquals(recipient, caster))
                return recipient == null ? NanoCastRefusal.None : CantReplaceRefusal(caster, spell);
            if (recipient.Stats.GetOrZero(CharacterStat.MechData) != 0)
                return NanoCastRefusal.TargetInVehicle;

            NanoCastRefusal replace = CantReplaceRefusal(caster, spell);
            if (replace != NanoCastRefusal.None)
                return replace;

            if (spell.IsRecall)
                return NanoCastRefusal.None;

            if (Math.Floor(caster.GetEdgeDistanceTo(recipient)) > NanoRange(caster, spell))
                return NanoCastRefusal.OutOfRange;
            if (!caster.HasLineOfSightTo(recipient))
                return NanoCastRefusal.NoLineOfSight;
            return NanoCastRefusal.None;
        }

        /// <summary>A CannotRefresh nano cannot go up while its strain already runs on the caster (client 1004f96d).</summary>
        static NanoCastRefusal CantReplaceRefusal(Character caster, NanoSpell spell)
        {
            if (((NanoFlags)spell.Flags & NanoFlags.CannotRefresh) == 0 || spell.NanoStrain <= 0)
                return NanoCastRefusal.None;
            foreach (Buff running in caster.Buffs)
            {
                if (running.NanoStrain == spell.NanoStrain)
                    return NanoCastRefusal.CantReplaceOther;
            }

            return NanoCastRefusal.None;
        }

        /// <summary>
        /// Client 1008636b: the nano's AttackRange (stat 287) raised by the caster's NanoRange percent (stat 381),
        /// truncated, at most <see cref="MaxNanoRange"/>.
        /// </summary>
        internal static int NanoRange(Character caster, NanoSpell spell)
        {
            int baseRange = spell.Stats.TryGetValue(CharacterStat.AttackRange, out int value)
                ? StatCollection.Normalize(value)
                : 0;
            double range = baseRange + baseRange * caster.Stats.GetOrZero(CharacterStat.NanoRange) / 100.0;
            return Math.Min((int)range, MaxNanoRange);
        }

        /// <summary>
        /// The client's friendly-nano target checks, in its order. Self and the caster's own pets (N3Msg_IsMyPetID's
        /// list) always pass; null (target gone) is left to the other gates.
        /// <list type="number">
        ///   <item>Gamecode.dll 1004f9c4: a player may not run a friendly nano on any other NPC
        ///     ("Feedback_MolecularStructurePreventsUse"). An NPC caster is exempt.</item>
        ///   <item>1004eb0f: nor on a monster-side target unless the caster is monster-side too
        ///     ("Feedback_YouAreNotAllowedToExecuteFriendlyOnEnemy").</item>
        /// </list>
        /// </summary>
        internal static NanoCastRefusal FriendlyNanoTargetRefusal(Character caster, Character? target)
        {
            if (target == null || ReferenceEquals(caster, target)
                || (target is NpcCharacter pet && ReferenceEquals(pet.PetOwner, caster)))
                return NanoCastRefusal.None;
            if (target is NpcCharacter && caster is Player)
                return NanoCastRefusal.FriendlyOnNpc;
            if (target.Stats.GetOrZero(CharacterStat.Side) == MonsterSide
                && caster.Stats.GetOrZero(CharacterStat.Side) != MonsterSide)
                return NanoCastRefusal.FriendlyOnEnemy;
            return NanoCastRefusal.None;
        }

        /// <summary>Self, or a character in the same playfield. Null means the target is gone.</summary>
        static Character? ResolveTarget(Character caster, NanoSpell spell, Identity target)
        {
            if (spell.IsRecall)
                return NanoTravelAnchor.ResolveRecallTarget(caster, target);

            if (target.Instance == 0 || target.Instance == caster.Identity.Instance)
                return caster;

            Playfield? playfield = caster.Playfield;
            if (playfield == null)
                return null;

            return playfield.GetRequiredService<DynelRegistry>().TryGet(target, out Dynel? dynel)
                && dynel is Character character
                ? character
                : null;
        }

        internal static void Refuse(Character caster, NanoCastRefusal refusal)
        {
            switch (refusal)
            {
                case NanoCastRefusal.CasterDead:
                    ClientFeedback.Send(caster, "Feedback_TargetIsAlreadyDead");
                    return;
                case NanoCastRefusal.RequirementsNotMet:
                    ClientFeedback.Send(caster, ClientFeedback.CheckItemRequirements);
                    return;
                case NanoCastRefusal.AlreadyCasting:
                    ClientFeedback.Send(caster, "Feedback_WaitForCurrentNanoprogram");
                    return;
                case NanoCastRefusal.Recharging:
                    ClientFeedback.Send(caster, "Feedback_NanobotsAreRecharging");
                    return;
                case NanoCastRefusal.NotEnoughNano:
                    ClientFeedback.Send(caster, "Feedback_NanoprogramDidNotActivateNotEnoughNanoenergy");
                    return;
                case NanoCastRefusal.NotEnoughNcu:
                    ClientFeedback.Send(caster, ClientFeedback.TargetNotEnoughNcu);
                    return;
                case NanoCastRefusal.InvalidTarget:
                    ClientFeedback.Send(caster, "Feedback_UnableToExecuteOnThisTarget");
                    return;
                case NanoCastRefusal.TargetDead:
                    ClientFeedback.Send(caster, "Feedback_TargetIsAlreadyDead");
                    return;
                case NanoCastRefusal.CasterInVehicle:
                    ClientFeedback.Send(caster, "Feedback_NotInVehicle");
                    return;
                case NanoCastRefusal.MustStandStill:
                    ClientFeedback.Send(caster, "Feedback_UnableToExecuteProgramsMustStandStill");
                    return;
                case NanoCastRefusal.Swimming:
                    ClientFeedback.Send(caster, "Feedback_YouCantExecuteNanoprogramsWhileSwimming");
                    return;
                case NanoCastRefusal.Crawling:
                    ClientFeedback.Send(caster, "Feedback_YouCantExecuteNanoprogramsWhileCrawling");
                    return;
                case NanoCastRefusal.Falling:
                    ClientFeedback.Send(caster, "Feedback_YouCantExecuteNanoprogramsWhileFalling");
                    return;
                case NanoCastRefusal.MustStandUp:
                    ClientFeedback.Send(caster, "Feedback_YouMustBeStandingUpToExecuteNanoprogram");
                    return;
                case NanoCastRefusal.TargetInVehicle:
                    ClientFeedback.Send(caster, "Feedback_YouCantUseOnVehicles");
                    return;
                case NanoCastRefusal.CantReplaceOther:
                    ClientFeedback.Send(caster, "Feedback_NCUErrorNanoprogramCantReplaceOther");
                    return;
                case NanoCastRefusal.OutOfRange:
                    ClientFeedback.Send(caster, "Feedback_TargetOutOfRangeForNanoprogram");
                    return;
                case NanoCastRefusal.NoLineOfSight:
                    ClientFeedback.Send(caster, "Feedback_TargetNotInLineOfSight");
                    return;
                case NanoCastRefusal.FriendlyOnNpc:
                    ClientFeedback.Send(caster, "Feedback_MolecularStructurePreventsUse");
                    return;
                case NanoCastRefusal.FriendlyOnEnemy:
                    ClientFeedback.Send(caster, "Feedback_YouAreNotAllowedToExecuteFriendlyOnEnemy");
                    return;
                case NanoCastRefusal.BetterNanoRunning:
                    // "NCU error: Better nano program already running." then "Unable to execute nano program. You can't
                    // execute this nano on the target." (110/101968183, 110/184471956).
                    ClientFeedback.Send(caster, "Feedback_NCUErrorBetterProgramRunning");
                    ClientFeedback.Send(caster, "Feedback_UnableToExecuteOnThisTarget");
                    return;
                default:
                    Refuse(caster, NanoCastRules.Describe(refusal));
                    return;
            }
        }

        static void Refuse(Character caster, BuffApplyDecision decision)
        {
            switch (decision)
            {
                case BuffApplyDecision.RefusedNotEnoughNcu:
                    ClientFeedback.Send(caster, ClientFeedback.TargetNotEnoughNcu);
                    return;
                case BuffApplyDecision.RefusedStrainStronger:
                    ClientFeedback.Send(caster, "Feedback_NCUErrorBetterProgramRunning");
                    return;
                default:
                    Refuse(caster, "That nano program had no effect.");
                    return;
            }
        }

        static void AnnounceCastStarted(Character caster, int nanoId, Identity target)
            => Announce(
                caster,
                new CastNanoSpellMessage
                {
                    Identity = caster.Identity,
                    // NPC casts leave Caster empty; player casts name themselves.
                    Caster = caster.IsPlayer ? caster.Identity : Identity.None,
                    Target = target,
                    NanoId = nanoId,
                    Unknown = 0,
                    Unknown1 = 0
                });

        /// <summary>
        /// An immediate effect uses Unknown1 = 1. Preserve the recipient subject captured for Impale on a mob
        /// (2026-10-02T03:54:58Z) and Dance of Fools on self (15:12:44Z). For another player the cast must
        /// belong to the source that sends FinishNanoCasting. Gamecode +51c98 queues on the subject, +4f542
        /// releases only that actor's matching cast, and +1675d blocks nano readiness while a cast is queued.
        /// The effect target and the running nano's duration still belong to the recipient.
        /// </summary>
        static void AnnounceImmediateLand(Character source, Character target, int nanoId)
        {
            Character subject = target is Player ? source : target;
            // A grant or team child is not a new cast by the performer. Even a paired local start and
            // finish can trigger recharge (+5060e) or release a pending cast of the same nano.
            bool excludeOwner = source is Player && target is Player && !ReferenceEquals(source, target);
            Announce(
                subject,
                new CastNanoSpellMessage
                {
                    Identity = subject.Identity,
                    NanoId = nanoId,
                    Target = target.Identity,
                    Unknown = 0,
                    Unknown1 = 1,
                    Caster = source.Identity
                },
                excludeOwner);
            AnnounceCastFinished(source, nanoId, landed: true, excludeOwner: excludeOwner);
        }

        /// <summary>
        /// FinishNanoCasting(landed, nano). Parameter1 is the client's "landed" flag (cast record +0x20, stored by
        /// Gamecode 0x1004f542): the client starts the recharge either way, but pushes the nano's own lock (stat 254)
        /// and its school locks only when it is 1 (0x1005060e).
        /// </summary>
        static void AnnounceCastFinished(Character caster, int nanoId, bool landed, bool excludeOwner = false)
            => Announce(
                caster,
                new CharacterActionMessage
                {
                    Identity = caster.Identity,
                    Unknown = 0x00,
                    Action = CharacterActionType.FinishNanoCasting,
                    Unknown1 = 0,
                    Target = Identity.None,
                    Parameter1 = landed ? 1 : 0,
                    Parameter2 = nanoId,
                    Unknown2 = 0
                },
                excludeOwner);

        // Live IN InterruptNanoCasting: Parameter1=nanoId, Parameter2=reason (observed 7 / 4).
        // FinishNanoCasting uses Parameter1=landed (1/0), Parameter2=nanoId — do not reuse that layout here.
        const int DefaultInterruptReason = 7;

        static void AnnounceCastInterrupted(Character caster, int nanoId, int reason = DefaultInterruptReason)
        {
            var message = new CharacterActionMessage
            {
                Identity = caster.Identity,
                Unknown = 0x00,
                Action = CharacterActionType.InterruptNanoCasting,
                Unknown1 = 0,
                Target = Identity.None,
                Parameter1 = nanoId,
                Parameter2 = reason,
                Unknown2 = 0
            };

            // Cast bar lives on the caster client; always deliver there first.
            SessionOf(caster)?.Send(message);

            Cell? cell = caster.Cell;
            if (cell != null)
                cell.Announce(message, exclude: caster);
        }

        static bool TryCommitTravel(Character caster, Character recipient, NanoSpell spell,
            out IReadOnlySet<ItemSpell>? committed)
        {
            committed = null;
            if (spell.TravelEffect is not { } travel)
                return true;
            if (spell.IsBuff || travel.Requirements.Count != 0 || travel.TickCount != 1 || travel.TickInterval != 0
                || !NanoTravelAnchor.Execute(caster, recipient, spell))
                return false;

            committed = new HashSet<ItemSpell> { travel };
            return true;
        }

        static void ExecuteOnUseEffects(
            Character caster,
            Character recipient,
            NanoSpell spell,
            bool skipPassiveModifiers,
            IInventoryRepository? inventory = null,
            IItemBuilder? items = null,
            IReadOnlySet<ItemSpell>? committedTravel = null,
            DateTime? effectUtc = null)
        {
            if (inventory == null || items == null)
            {
                Playfield? playfield = recipient.Playfield ?? caster.Playfield;
                if (playfield == null)
                    return;

                inventory ??= playfield.GetRequiredService<IInventoryRepository>();
                items ??= playfield.GetRequiredService<IItemBuilder>();
            }

            spell.ExecuteOnUseSpells(
                recipient,
                inventory,
                items,
                skipPassiveModifiers,
                source: caster,
                committedProgression: committedTravel,
                effectUtc: effectUtc);
        }

        internal static void ReleaseDeathEffect(NpcCharacter npc, bool combatDeath)
        {
            foreach (Buff buff in npc.RemoveBuffs(static buff => buff.DeathEffect != null))
            {
                var effect = buff.DeathEffect!;
                buff.DeathEffect = null;
                PublishBuffRemoval(npc, buff);
                if (combatDeath && buff.Source == npc.Identity)
                    effect(npc);
            }
        }

        static void ExecuteBuffEnd(Character owner, Buff buff)
        {
            Playfield? playfield = owner.Playfield;
            // A charm lasts as long as its nano: when the nano runs out or is stripped, the NPC is its own again
            // before the nano's OnTerminate runs on it (so its Hit lands on the NPC, not on a pet), and it settles
            // after that Hit has had its say. A charm ended any other way already let go of the NPC.
            Pets.PetService? pets = playfield?.GetService<Pets.PetService>();
            NpcCharacter? released = null;
            if (pets != null && owner is NpcCharacter { Pet.Charm.NanoId: int charmNano } charmed && charmNano == buff.Id)
            {
                pets.EndCharm(charmed, "charm ended", settle: false);
                released = charmed;
            }

            // Stripping, retirement and ordinary expiry never claim a corpse-owned summon.
            if (playfield != null && buff.TerminateSpells is not [{ DeathSummon: not null }])
            {
                IInventoryRepository inventory = playfield.GetRequiredService<IInventoryRepository>();
                IItemBuilder items = playfield.GetRequiredService<IItemBuilder>();
                // Attributed to the caster while it is still here, as each tick is.
                Character? source = playfield.GetRequiredService<DynelRegistry>().TryGet(buff.Source, out Dynel? dynel)
                    && dynel is Character caster
                    ? caster
                    : null;
                buff.ExecuteTerminateSpells(owner, inventory, items, source);
            }

            if (released != null)
                pets!.SettleAfterCharm(released, turnOnOwner: true);

            if (owner is not Player)
                owner.MarkRebaseDirty();

            // NpcScripts: a program may react to one of its nanos running out.
            (owner as NpcCharacter)?.Scripts?.Raise(NpcScripts.NpcScriptTrigger.NanoEnded, buff.Id);
        }

        static void PublishBuffRemoval(Character owner, Buff buff)
        {
            var message = new BuffMessage
            {
                Identity = owner.Identity,
                Action = 0,
                NanoProgram = new Identity
                {
                    Type = IdentityType.NanoProgram,
                    Instance = buff.Id
                }
            };

            SessionOf(owner)?.Send(message);
            // Owner already has the direct copy. Everyone else who can see them needs the clear.
            owner.Cell?.Announce(message, exclude: owner);
        }

        static void AnnounceBuffRemoved(Character owner, Buff buff)
        {
            PublishBuffRemoval(owner, buff);

            // End effects run after the clear: an OnTerminate that recasts the same nano (Minor Regeneration of
            // Health and Nano 291081) lands a fresh copy the client must not then see removed.
            // A source added and removed before the first queue drain never
            // published a bonus. Recomputing unrelated vitals here would be premature.
            if (buff.BonusesApplied && buff.TerminateSpells.Count != 0 && !owner.IsDead)
                owner.SettleBuffBonuses();
            ExecuteBuffEnd(owner, buff);
        }

        /// <summary>
        /// Duration is the buff landing. Caster and owner get a direct copy for NCU.
        /// The owner's cell gets the same packet so other players see the buff.
        /// </summary>
        /// <summary>
        /// A running NCU entry's time changed: the owner and everyone who sees it get SetNanoDuration with what is
        /// left, from now, as a spawn packet's NCU list would carry it.
        /// </summary>
        static void SendRemainingDuration(Character owner, Buff buff, DateTime nowUtc)
        {
            var message = new CharacterActionMessage
            {
                Identity = owner.Identity,
                Unknown = 0x00,
                Action = CharacterActionType.SetNanoDuration,
                Unknown1 = 0,
                Target = new Identity
                {
                    Type = IdentityType.NanoProgram,
                    Instance = buff.Id
                },
                Parameter1 = buff.Source.Instance,
                Parameter2 = buff.RemainingCentiseconds(nowUtc),
                Unknown2 = 0
            };

            SessionOf(owner)?.Send(message);
            owner.Cell?.Announce(message, exclude: owner);
        }

        static void SendNanoDuration(Character caster, Character owner, Buff buff)
        {
            var message = new CharacterActionMessage
            {
                Identity = owner.Identity,
                Unknown = 0x00,
                Action = CharacterActionType.SetNanoDuration,
                Unknown1 = 0,
                Target = new Identity
                {
                    Type = IdentityType.NanoProgram,
                    Instance = buff.Id
                },
                Parameter1 = caster.Identity.Instance,
                Parameter2 = buff.DurationCentiseconds,
                Unknown2 = 0
            };

            SessionOf(caster)?.Send(message);
            if (!ReferenceEquals(caster, owner))
                SessionOf(owner)?.Send(message);

            owner.Cell?.Announce(
                message,
                exclude: owner,
                alsoExclude: ReferenceEquals(caster, owner) ? null : caster);
        }

        static void LogCastRefused(
            Character caster,
            int nanoId,
            Identity target,
            NanoCastRefusal refusal,
            string phase,
            NanoCastAttempt? attempt = null,
            NanoSpell? spell = null,
            string? detail = null)
        {
            string attemptText = attempt is NanoCastAttempt a
                ? string.Format(
                    CultureInfo.InvariantCulture,
                    " dead={0} casting={1} recharging={2} uploaded={3} reqs={4} targetOk={5} targetDead={6} nano={7}/{8}",
                    a.CasterIsDead,
                    a.CasterIsCasting,
                    a.CasterIsRecharging,
                    a.IsUploaded,
                    a.RequirementsMet,
                    a.TargetExists,
                    a.TargetIsDead,
                    a.CurrentNano,
                    a.NanoCost)
                : string.Empty;

            string spellText = spell != null
                ? string.Format(
                    CultureInfo.InvariantCulture,
                    " templateId={0} name={1} actions={2} isBuff={3}",
                    spell.Id,
                    spell.Name ?? string.Empty,
                    spell.Actions.Count,
                    spell.IsBuff)
                : string.Empty;

            string uploadedText = string.Format(
                CultureInfo.InvariantCulture,
                " uploadedCount={0} hasNano={1}",
                caster.UploadedNanoIds.Count,
                caster.UploadedNanoIds.Contains(nanoId));

            string reqDetail = string.Empty;
            if (refusal == NanoCastRefusal.RequirementsNotMet && spell != null)
                reqDetail = DescribeFailedRequirements(caster, spell, ResolveTarget(caster, spell, target));

            LogUtil.Debug(
                DebugInfoDetail.Engine,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Nano cast refused phase={0} caster={1} nano={2} target={3}:{4} reason={5}{6}{7}{8}{9}{10}",
                    phase,
                    caster.Identity.Instance,
                    nanoId,
                    target.Type,
                    target.Instance,
                    refusal,
                    attemptText,
                    spellText,
                    uploadedText,
                    reqDetail,
                    detail != null ? " detail=" + detail : string.Empty));
        }

        /// <summary>Failing leaves, each read from the subject its selector picked (OnTarget: the target).</summary>
        static string DescribeFailedRequirements(Character caster, NanoSpell spell, Character? recipient)
        {
            ItemAction? action = null;
            foreach (ItemAction candidate in spell.Actions)
            {
                if (candidate.ActionType == (int)ActionType.ToUse)
                {
                    action = candidate;
                    break;
                }
            }

            if (action == null)
                return " failedReqs=(no ToUse action)";

            var parts = new List<string>();
            var failed = spell.UnmetActionRequirements(stat => caster.Stats.Get(stat), ActionType.ToUse,
                ItemTemplate.WithActionTarget(caster.ResolveRequirement, caster, recipient),
                recipient == null ? null : stat => recipient.Stats.Get(stat),
                recipient == null ? null : ItemTemplate.WithActionTarget(recipient.ResolveRequirement, caster, recipient));
            foreach (var (requirement, have, onTarget) in failed)
            {
                parts.Add(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "stat={0}({1}) have={2} op={3} need={4} child={5}{6}",
                        (CharacterStat)requirement.StatNumber,
                        requirement.StatNumber,
                        have,
                        requirement.Operator,
                        requirement.Value,
                        requirement.ChildOperator,
                        onTarget ? " onTarget" : string.Empty));
            }

            return parts.Count == 0
                ? " failedReqs=(expression/link fold)"
                : " failedReqs=[" + string.Join("; ", parts) + "]";
        }

        static void Refuse(Character caster, string text)
        {
            if (text.Length == 0)
                return;

            SessionOf(caster)?.Send(
                new ChatTextMessage
                {
                    Identity = caster.Identity,
                    Text = text,
                    Unknown1 = 0,
                    Unknown2 = 0,
                    Unknown3 = 0
                });
        }

        static IZoneSession? SessionOf(Character character)
            => character is Player player ? player.Session : null;

        static void Announce(Character character, MessageBody body, bool excludeOwner = false)
        {
            Cell? cell = character.Cell;
            if (cell != null)
            {
                cell.Announce(body, exclude: excludeOwner ? character : null);
                return;
            }

            if (!excludeOwner)
                SessionOf(character)?.Send(body);
        }
    }
}
