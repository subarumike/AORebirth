namespace ZoneEngine_New.Core.Entities
{
    using System;

    using AORebirth.Enums;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

    using ZoneEngine_New.Core.GameData;
    using ZoneEngine_New.Core.Inventory;
    using ZoneEngine_New.Core.Trade;

    /// <summary>
    /// Item template spawned into the world from a hash. Sends the world-item stat set seen in retail
    /// SimpleItemFullUpdate captures instead of the full inventory template stats.
    /// </summary>
    public class WorldItem : StaticDynel
    {
        const int WorldItemFlags = (int)(ItemFlags.Visible | ItemFlags.TellCollision | ItemFlags.DisableStatelCollision);

        public WorldItem(Identity identity, ItemTemplate template, int lowId, int highId, int quality)
            : base(identity, template)
        {
            LowId = lowId;
            HighId = highId;
            Quality = quality;
        }

        // The client treats 109 as a literal. Authorize absence only for a world pickup
        // whose own SpawnItem resolves to exactly the Unique named in that condition.
        const int DoesNotHoldReward = 109;
        internal string? UseQuestHash { get; set; }
        internal Func<WorldItem, Player, bool>? EncounterUse { get; set; }

        internal TimeSpan? ExitLifetime { get; init; }

        protected override bool OnUse(Player player)
        {
            if (ExitLifetime.HasValue && Playfield?.GetRequiredService<Playfield.SpawnService>()
                    .CanUseInstanceExit(this, player) != true)
                return false;
            return EncounterUse != null ? EncounterUse(this, player)
                : UseQuestHash is not { } quest ? base.OnUse(player)
                : Playfield?.GetService<Quests.QuestService>()?.TryCollectInspectionItem(player, this, quest) == true;
        }

        public override Func<ItemRequirement, bool?> UseResolver(Player player)
        {
            var resolve = base.UseResolver(player);
            return requirement =>
            {
                if (requirement.Operator != DoesNotHoldReward || SpawnSource != SpawnSource.HashSpawn
                    || requirement.StatNumber != 0 || requirement.Value <= 0
                    || !Template.SpellList.TryGetValue(EventType.OnUse, out var spells)
                    || Playfield?.GetService<IGameData>() is not { } data
                    || Playfield.GetService<IItemTemplateCatalog>() is not { } catalog)
                    return resolve(requirement);

                foreach (var spell in spells)
                    if (spell.Is(FunctionType.SpawnItem) && spell.TryReadString(0, out string hash)
                        && data.TryGetHashInstance(hash, out var reward)
                        && reward.TemplateIds is [var id] && id == requirement.Value
                        && catalog.TryGet(id, out var item) && (item.Flags & (int)ItemFlags.Unique) != 0)
                        return !TradeRules.WouldDuplicateUnique(player, id, id);
                return null;
            };
        }

        public int LowId { get; }

        public int HighId { get; }

        public int Quality { get; }

        /// <summary>
        /// Who may pick it up besides anyone at all: None for a world spawn (Carbonrich Rock), the dropping player for a
        /// dropped item. Pickup also needs the template's Carry flag (<see cref="CanBePickedUpBy"/>).
        /// </summary>
        public Identity Owner { get; init; } = Identity.None;

        public int StackCount { get; init; } = 1;

        /// <summary>When a temporary item (a player drop) leaves the world; null for world spawns.</summary>
        public DateTime? ExpiresAtUtc { get; init; }

        public bool IsExpired(DateTime nowUtc) => ExpiresAtUtc is DateTime expires && nowUtc >= expires;

        /// <summary>Carry-flagged, and either ownerless (world spawn) or owned by <paramref name="player"/> (their drop).</summary>
        public bool CanBePickedUpBy(Player player)
        {
            ArgumentNullException.ThrowIfNull(player);
            CanFlags can = Template.Stats.TryGetValue(CharacterStat.Can, out int value) ? (CanFlags)(uint)value : 0;
            return !ExitLifetime.HasValue && EncounterUse == null && (can & CanFlags.Carry) != 0 && (Owner.Instance == 0 || Owner == player.Identity);
        }

        /// <summary>
        /// The owner fields must be 0:0; the codec only writes Coordinate/Heading for an ownerless item,
        /// and the client has no Dynels.dat position for a runtime instance.
        /// </summary>
        public override MessageBody BuildSpawnMessage()
        {
            var message = (SimpleItemFullUpdateMessage)base.BuildSpawnMessage();
            message.Identitytype = 0;
            message.Instance = 0;
            return message;
        }

        protected override GameTuple<CharacterStat, uint>[] BuildStats()
        {
            if (ExitLifetime is { } lifetime)
                return
                [
                    Stat(CharacterStat.StaticInstance, LowId),
                    Stat(CharacterStat.ACGItemLevel, Quality),
                    Stat(CharacterStat.ACGItemTemplateID, LowId),
                    Stat(CharacterStat.ACGItemTemplateID2, HighId),
                    Stat(CharacterStat.MultipleCount, StackCount),
                    Stat(CharacterStat.TimeExist, checked((int)(lifetime.Ticks / TimeSpan.TicksPerMillisecond / 10))),
                    Stat(CharacterStat.AnimPlay, 2),
                    Stat(CharacterStat.AnimPos, 0)
                ];

            int flags = Template.Stats.TryGetValue(CharacterStat.Flags, out int templateFlags) ? templateFlags : 0;
            return
            [
                Stat(CharacterStat.Flags, flags | WorldItemFlags),
                Stat(CharacterStat.StaticInstance, LowId),
                Stat(CharacterStat.ACGItemLevel, Quality),
                Stat(CharacterStat.ACGItemTemplateID, LowId),
                Stat(CharacterStat.ACGItemTemplateID2, HighId),
                Stat(CharacterStat.MultipleCount, Math.Max(1, StackCount))
            ];
        }

        static GameTuple<CharacterStat, uint> Stat(CharacterStat stat, int value)
            => new() { Value1 = stat, Value2 = (uint)value };
    }
}
