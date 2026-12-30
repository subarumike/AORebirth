namespace ZoneEngine_New.Core.Mobs
{
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using System.Text.Json;
    using System.Text.Json.Serialization;

    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

    public readonly record struct DistinctLootItem(int TemplateId, int Weight);

    public sealed class MobItemTableEntry
    {
        public string Hash { get; set; } = string.Empty;

        public int Repeats { get; set; }

        public int Chance { get; set; }

        // Use measured counts without rounding to integer percentages.
        public int ChanceOutOf { get; set; } = 100;

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? FixedQuality { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? QualityRadius { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool WeightedPool { get; set; }

        /// <summary>One chance roll for a batch of individual fixed-quality items.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool RollTogether { get; set; }

        // Keep interpolated pairs between template QLs. At a real endpoint the corpse
        // carries the single matching template in both ID fields.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool UseExactTemplateAtQuality { get; set; }

        public int LevelMod { get; set; }

        /// <summary>Fixed item templates drawn without replacement. Repeats is the guaranteed quantity.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public ImmutableArray<DistinctLootItem> DistinctItems { get; set; }
    }

    /// <summary>
    /// Presentation of one hand at one NPC level. Delays are the values advertised
    /// to observers, independent of combat scheduling. An attachment has no gameplay slot.
    /// </summary>
    internal sealed record NpcHandPublication(
        int LowId, int HighId, int AttackDelay, int RechargeDelay, int? AttachmentQuality = null, bool Meshless = false)
    {
        public bool Matches(int low, int high) => HighId == high && (LowId == low || LowId == high);
    }

    /// <summary>
    /// Resolved NPC template used at spawn. Materialized from NpcTemplates.json.
    /// </summary>
    public sealed class MobTemplate
    {
        public bool HasHeadMesh { get; set; }

        public string Hash { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public int TemplateId { get; set; }

        /// <summary>
        /// Placeholder leaf used when a spawn hash is not in <c>NpcTemplates.json</c>.
        /// </summary>
        public const string FallbackHash = "AAAA";

        /// <summary>Per-band stats copied from NpcTemplates.json.</summary>
        public Dictionary<int, int> Stats { get; set; } = new();

        public NpcSpawnProtection? SpawnProtection { get; init; }

        public NpcHealthRegenerationPolicy HealthRegeneration { get; init; } = NpcHealthRegenerationPolicy.Compatibility;

        internal int? TeamWeaponNano { get; init; }
        internal double FlatHitFactor { get; init; } = 1;
        internal MonsterTimedReinforcement? Reinforcement { get; init; }

        /// <summary>
        /// Behaviour switches from the level entry's "Features" (plus NoCombat for the unresolved placeholder and for
        /// blue-named NPCs).
        /// </summary>
        public HashSet<NpcFeature> Features { get; set; } = new();

        public bool Has(NpcFeature feature) => Features.Contains(feature);

        public int MinLevel { get; set; }

        public int MaxLevel { get; set; }

        /// <summary>Historical evidence metadata is preserved but does not authorize runtime activation.</summary>
        [System.Text.Json.Serialization.JsonPropertyName("ContentAcceptance")]
        public JsonElement? ContentProvenance { get; set; }

        public bool UnresolvedPlaceholder { get; set; }

        public List<NpcWeaponVariant> WeaponVariants { get; set; } = new();

        /// <summary>Per-slot AOID lists from the template Equipment jagged array.</summary>
        public List<List<int>> Equipment { get; set; } = new();

        public GameData.FixedShopDefinition? FixedShop { get; set; }

        /// <summary>SCFU texture overrides keyed by place. Empty omits the texture block.</summary>
        public Dictionary<int, int> Textures { get; set; } = new();

        // Explicitly authored empty slots are distinct on the wire from an absent texture list.
        internal bool PreserveEmptyTextureSlots { get; set; }
        // Version 58 NPC full-update field only. No combat or movement semantics are implied.
        internal bool FullUpdateUnknownFlag2 { get; set; }

        internal SimpleCharFullUpdateFlags? AppearanceFlags { get; set; }
        internal int? PublishedCharacterFlags { get; set; }
        internal bool UseOwnerExpansions { get; set; }
        internal NpcHandPublication? RightHand { get; set; }
        internal byte? RightHandLayer { get; set; }
        internal NpcHandPublication? LeftHand { get; set; }
        internal byte? LeftHandLayer { get; set; }
        internal ImmutableArray<string> PublishedWeaponTags { get; set; } = [];

        public List<Mesh> Meshes { get; set; } = new();

        /// <summary>Opaque SCFU extended texture override payload copied from template data.</summary>
        public List<TextureOverride> TextureOverrides { get; set; } = new();

        /// <summary>Optional raw CorpseFullUpdate template for NPCs whose corpse visuals are not codec-representable.</summary>
        public MobCorpseFullUpdateTemplate? CorpseFullUpdateTemplate { get; set; }

        public int KnuBotId { get; set; }

        public List<MobItemTableEntry> ItemTable { get; set; } = new();

        public string BinaryListData { get; set; } = string.Empty;

        public JsonElement? BinaryList { get; set; }
    }

    public sealed class MobCorpseFullUpdateTemplate
    {
        public byte[] PacketTemplate { get; set; } = [];

        public int MessageId { get; set; }

        public int MessageIdOffset { get; set; } = -1;

        public int PacketLengthOffset { get; set; } = -1;

        public int SenderInstanceOffset { get; set; } = -1;

        public int ReceiverInstanceOffset { get; set; } = -1;

        public int CorpseInstanceOffset { get; set; } = -1;

        public int PositionXOffset { get; set; } = -1;

        public int PositionYOffset { get; set; } = -1;

        public int PositionZOffset { get; set; } = -1;

        public int PlayfieldIdOffset { get; set; } = -1;

        public int DeadNpcInstanceOffset { get; set; } = -1;

        public int CatMeshOffset { get; set; } = -1;

        public int CashOffset { get; set; } = -1;

        public int MonsterDataOffset { get; set; } = -1;

        public int TailDeadNpcInstanceOffset { get; set; } = -1;
    }
}
