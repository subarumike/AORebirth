namespace ZoneEngine_New.Core.Data
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using AORebirth.Interfaces.Persistence.Characters;
    using SmokeLounge.AOtomation.Messaging.GameData;
    using static SharedCharacterPersistence;
    public sealed class MySqlTradePersistence : ITradePersistence
    {
        readonly ICharacterPersistenceDao _persistence;
        public MySqlTradePersistence(MySqlInventoryRepository inventory, MySqlUploadedNanoRepository nanos)
        {
            ArgumentNullException.ThrowIfNull(nanos);
            _persistence = (inventory ?? throw new ArgumentNullException(nameof(inventory))).Persistence;
        }
        public void Persist(TradePersistenceBatch batch)
        {
            if (batch.Characters.Any(c => c.MissionFlags.HasValue))
            {
                if (batch.Characters.Count != 1 || batch.Characters[0] is not { MissionFlags: { } flags, CurrencyStat: 0, ActiveNanos: null } payer
                    || payer.Cash < 0)
                    throw new ArgumentException("A paid mission permission needs a single payer.", nameof(batch));
                // A mission-bit register can use its sign bit. Persist the base stat as a bitfield, not a currency.
                Run(() => _persistence.CommitInventoryMutation(new CharacterInventoryMutationData
                {
                    CharacterId = payer.CharacterId,
                    Inserts = batch.Inserts.Select(Map).ToArray(),
                    Locations = batch.Updates.Select(Map).ToArray(),
                    UploadedNanoIds = payer.UploadedNanoIds.ToArray(),
                    FinalStats = [
                        new CharacterStatData { StatId = (int)CharacterStat.Cash, StatValue = payer.Cash },
                        new CharacterStatData { StatId = (int)flags.Stat, StatValue = flags.Value }
                    ]
                }));
                return;
            }
            if (batch.Characters.Any(c => c.ActiveNanos != null))
            {
                PersistCreditsForBuff(batch);
                return;
            }

            Run(() => _persistence.CommitItemCredits(new ItemCreditMutationData
            {
                Inserts = batch.Inserts.Select(Map).ToArray(), Locations = batch.Updates.Select(Map).ToArray(),
                Characters = batch.Characters.Select(c => new CharacterCreditData
                {
                    CharacterId = c.CharacterId, Cash = c.Cash, UploadedNanoIds = c.UploadedNanoIds.ToArray(),
                    Currencies = c.CurrencyStat != 0
                        ? new[] { new CharacterStatData { StatId = c.CurrencyStat, StatValue = c.CurrencyValue } }
                        : Array.Empty<CharacterStatData>()
                }).ToArray()
            }));
        }

        void PersistCreditsForBuff(TradePersistenceBatch batch)
        {
            if (batch.Inserts.Count != 0 || batch.Updates.Count != 0 || batch.Characters.Count != 1)
                throw new ArgumentException("An active nano trade requires a single cash-only character write.", nameof(batch));
            TradeCharacterWrite character = batch.Characters[0];
            if (character.ActiveNanos is not { } nanos || character.CurrencyStat != 0
                || character.UploadedNanoIds.Count != 0 || character.Cash < 0)
                throw new ArgumentException("An active nano trade requires cash and its prepared NCU snapshot.", nameof(batch));

            Run(() => _persistence.CommitActiveNanos(
            [
                new CharacterActiveNanoData
                {
                    CharacterId = character.CharacterId,
                    BaseStats =
                    [
                        new CharacterStatData
                        {
                            StatId = (int)CharacterStat.Cash,
                            StatValue = character.Cash
                        }
                    ],
                    ActiveNanos = nanos.Select(v => new PersistedActiveNanoData
                    {
                        NanoId = v.NanoId,
                        Strain = v.Strain,
                        NanoInstance = v.NanoInstance,
                        DurationCentiseconds = v.DurationCentiseconds,
                        ExpiresAtUtcTicks = v.ExpiresAtUtcTicks
                    }).ToArray()
                }
            ]));
        }
    }
}
