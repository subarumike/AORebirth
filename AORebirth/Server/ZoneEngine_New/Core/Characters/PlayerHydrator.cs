namespace ZoneEngine_New.Core.Characters
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;

    using SmokeLounge.AOtomation.Messaging.GameData;

    using ZoneEngine_New.Core.Data;
    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.GameData;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Nanos;

    using Quaternion = AORebirth.Core.Vector.Quaternion;
    using Vector3 = AORebirth.Core.Vector.Vector3;

    public sealed class PlayerHydrator
    {
        private readonly IItemBuilder _items;
        private readonly IGameData _gameData;

        public PlayerHydrator(IItemBuilder items, IGameData gameData)
        {
            ArgumentNullException.ThrowIfNull(items);
            ArgumentNullException.ThrowIfNull(gameData);
            _items = items;
            _gameData = gameData;
        }

        public void Apply(Player player, CharacterHydrationResult hydration)
        {
            ArgumentNullException.ThrowIfNull(player);
            ArgumentNullException.ThrowIfNull(hydration);

            CharacterHydrationValidator.RequireValid(hydration);

            CharacterRecord character = hydration.Character;
            player.Name = character.Name;
            player.FirstName = character.FirstName ?? string.Empty;
            player.LastName = character.LastName ?? string.Empty;
            player.Position = new Vector3(character.X, character.Y, character.Z);
            player.Rotation = new Quaternion(
                character.HeadingX,
                character.HeadingY,
                character.HeadingZ,
                character.HeadingW);

            foreach (StatRecord stat in hydration.Stats)
            {
                // Runtime-only stats are rebuilt by rebase; a stale stored Pets would block every summon.
                if (StatCollection.IsRuntimeOnly((CharacterStat)stat.StatId))
                    continue;

                player.Stats.Set((CharacterStat)stat.StatId, stat.StatValue, StatDetail.Base);
            }

            // The fresh motor starts standing; a saved movement mode belongs to the previous body.
            player.Stats.Set(CharacterStat.CurrentMovementMode, (int)player.Motor.State, StatDetail.Base);

            // The account owns AccountFlags: refreshed from login.AccountFlags on every zone-in. Left unset, requirement
            // checks read the Unset sentinel, whose bits fail "NOT (AccountFlags & n)" gates such as zone doors.
            player.Stats.Set(CharacterStat.AccountFlags, character.AccountFlags, StatDetail.Base);

            // The account also owns GmLevel (login.GM): refreshed on every zone-in, so a promotion or demotion applies
            // at the next login instead of only to characters created afterwards.
            player.Stats.Set(CharacterStat.GmLevel, character.GmLevel, StatDetail.Base);

            ApplyXpThresholds(player);

            player.Inventory.Apply(hydration, character.Id, _items,
                (row, item) => CheckLevelingArmor(player, row, item));

            player.UploadedNanoIds.Clear();
            foreach (int nanoId in hydration.UploadedNanoIds)
                player.TryAddUploadedNano(nanoId);

            player.LoadTrainedPerks(hydration.TrainedPerkIds);
            player.LoadResearch(hydration.Research);
            RestoreActiveNanos(player, hydration);

            DateTime nowUtc = DateTime.UtcNow;
            foreach (SkillLockRecord record in hydration.SkillLocks)
                player.SkillLocks.Restore(record.StatId, new DateTime(record.ExpiresAtUtcTicks, DateTimeKind.Utc), nowUtc);
            foreach (SkillLockRecord record in hydration.PerkLocks)
                player.PerkLocks.Restore(record.StatId, new DateTime(record.ExpiresAtUtcTicks, DateTimeKind.Utc), nowUtc);
            foreach (SkillLockRecord record in hydration.NanoLineLocks)
                player.NanoLineLocks.Restore(record.StatId, new DateTime(record.ExpiresAtUtcTicks, DateTimeKind.Utc), nowUtc);
            player.PetNames.Restore(hydration.PetNames);
            player.Organization = hydration.Organization;
        }

        void CheckLevelingArmor(Player player, ItemInstanceRecord row, Item item)
        {
            if (!item.IsPersisted || item.InstanceId <= 0 || item.Locked || !InventoryMoveService.IsLevelingItem(item))
                return;

            int level = player.Stats.GetOrOne(CharacterStat.Level);
            // Hydration already clamped item.Quality. The next guarded write compares against the raw row.
            int expected = item.Quality == level ? level : _items.CreateTemplate(item.LowId, item.HighId, level).Quality;
            if (row.Quality == expected)
                return;

            player.Logger.Warn(string.Format(CultureInfo.InvariantCulture,
                "LEVELING_ARMOR_QL_MISMATCH character={0} instance={1} low={2} high={3} slot={4} level={5} actualQl={6} expectedQl={7} hydratedQl={8}",
                player.Identity.Instance, item.InstanceId, item.LowId, item.HighId, row.ContainerPlacement,
                level, row.Quality, expected, item.Quality));
        }

        /// <summary>
        /// Puts stored NCU back. A buff saved at logout resumes with the time it had left; one saved with a deadline
        /// (the character never logged out cleanly) keeps it, and is not restored once that has passed. The next flush
        /// drops the rows of buffs that were not restored.
        /// </summary>
        void RestoreActiveNanos(Player player, CharacterHydrationResult hydration)
        {
            DateTime nowUtc = DateTime.UtcNow;
            var instances = new HashSet<int>();
            int invalid = 0;
            // Persistence groups by strain. Owner contributions and pool debits
            // follow application order, including across different strains.
            foreach (ActiveNanoRecord record in hydration.ActiveNanos.OrderBy(r => r?.NanoInstance))
            {
                if (record == null || !record.HasValidPersistenceFields || instances.Contains(record.NanoInstance))
                {
                    invalid++;
                    continue;
                }

                if (record.ExpiresAtUtcTicks == 0)
                    continue;

                DateTime expiresAtUtc = record.ResolveExpiry(nowUtc);
                if (expiresAtUtc <= nowUtc)
                    continue;

                NanoSpell spell = NanoSpell.From(
                    _items.CreateTemplate(record.NanoId, record.NanoId, quality: 1));
                if (player.TryRestoreBuff(spell, player.Identity, record.NanoInstance, expiresAtUtc) != null)
                    instances.Add(record.NanoInstance);
            }

            if (invalid > 0)
                player.Logger.Warn(string.Format(CultureInfo.InvariantCulture,
                    "Ignored {0} malformed active nano rows for character {1} during login", invalid, player.Identity.Instance));

            // The absorb pools came back with the stats; hand them to the buffs that grant them, and drop the rest.
            player.ReconcileAbsorbs();
        }

        void ApplyXpThresholds(Player player)
        {
            int level = player.Stats.GetOrOne(CharacterStat.Level);
            player.Stats.Set(CharacterStat.NextXP, GetNextXp(level), StatDetail.Base);
            player.Stats.Set(CharacterStat.LastXP, level > 1 ? GetNextXp(level - 1) : 0, StatDetail.Base);

            // AlienXP is progress inside the alien level; AlienNextXP is the AlienXp.json step out of it.
            // A character that never earned alien XP has neither stored, and Unset would reach the client.
            if (StatCollection.IsUnset(player.Stats.Get(CharacterStat.AlienLevel)))
                player.Stats.Set(CharacterStat.AlienLevel, 0, StatDetail.Base);
            if (StatCollection.IsUnset(player.Stats.Get(CharacterStat.AlienXP)))
                player.Stats.Set(CharacterStat.AlienXP, 0, StatDetail.Base);

            int alienLevel = player.Stats.GetOrZero(CharacterStat.AlienLevel);
            int alienNext = _gameData.TryGetAlienXpLevel(alienLevel + 1, out AlienXpLevelEntry step) && step.NextLevelXp > 0
                ? step.NextLevelXp
                : 0;
            player.Stats.Set(CharacterStat.AlienNextXP, alienNext, StatDetail.Base);
        }

        int GetNextXp(int level)
        {
            if (!_gameData.TryGetXpLevel(level, out XpLevelEntry entry) || entry.NextLevelXp <= 0)
                return 0;

            return entry.FloorXp + entry.NextLevelXp;
        }
    }
}
