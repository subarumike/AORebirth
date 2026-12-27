namespace ZoneEngine_New.Core.GameData
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Text.Json;
    using System.Text.Json.Serialization;

    /// <summary>
    /// How a stock entry's <see cref="VendingMachineStockEntry.Hash"/> is turned into shop slots.
    /// </summary>
    public enum StockExpansion
    {
        /// <summary>Roll one random item out of the bucket (honours Repeats and Chance).</summary>
        RandomOne = 0,

        /// <summary>Stock every leaf item in the bucket, one slot each. Repeats and Chance are ignored.</summary>
        ExpandAll = 1
    }

    /// <summary>One line of a vending machine's stock table in GameData/VendingMachines.json.</summary>
    public sealed class VendingMachineStockEntry
    {
        public string Hash { get; set; } = string.Empty;

        public int MinLevel { get; set; }

        public int MaxLevel { get; set; }

        public int Repeats { get; set; }

        public int Chance { get; set; }

        /// <summary>0 rolls one random item; any other value stocks the whole bucket.</summary>
        public int Flags { get; set; }

        /// <summary>Price of this line as a percentage of the item's normal shop price; 100 (the default) is normal.</summary>
        public int PricePercent { get; set; } = 100;

        [JsonIgnore]
        public StockExpansion Expansion => Flags == 0 ? StockExpansion.RandomOne : StockExpansion.ExpandAll;
    }

    /// <summary>A fixed-QL item added to a shop's native stock after its normal rolls.</summary>
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed record NativeShopStockItem(int TemplateId, int Quality);

    /// <summary>Additional NPC shop stock selected by resource playfield.</summary>
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    public sealed class NativeShopStockSupplement
    {
        public required int[] Playfields { get; init; }
        public required NativeShopStockItem[] Items { get; init; }

        /// <summary>Refuse a purchase containing these lines if it would retire an existing overflow item.</summary>
        public bool ProtectOverflow { get; init; }

        internal void Validate(int shopTemplate)
        {
            if (Playfields is not { Length: > 0 } || Playfields.Any(id => id <= 0)
                || Playfields.Distinct().Count() != Playfields.Length
                || Items is not { Length: > 0 and <= 16 }
                || Items.Any(item => item == null || item.TemplateId <= 0 || item.Quality is < 1 or > 999)
                || Items.Distinct().Count() != Items.Length)
                throw new JsonException($"Invalid native NPC shop stock supplement for template {shopTemplate}.");
        }
    }

    /// <summary>
    /// Stock table for one vending machine template id, as stored in GameData/VendingMachines.json.
    /// </summary>
    public sealed class VendingMachineDefinition
    {
        public List<VendingMachineStockEntry> Inventory { get; set; } = new();

        public NativeShopStockSupplement? NativeStockSupplement { get; init; }

        /// <summary>
        /// Upper bound on generated slots. The client shop pane is a fixed grid, and
        /// <see cref="StockExpansion.ExpandAll"/> over a large category can produce far more
        /// entries than it can show.
        /// </summary>
        public const int MaxSlots = 64;

        public IEnumerable<VendingMachineStockEntry> UsableEntries()
        {
            List<VendingMachineStockEntry> entries = Inventory;
            for (int i = 0; i < entries.Count; i++)
            {
                VendingMachineStockEntry entry = entries[i];
                if (entry == null || string.IsNullOrEmpty(entry.Hash))
                    continue;

                if (entry.Expansion == StockExpansion.RandomOne && entry.Repeats <= 0)
                    continue;

                yield return entry;
            }
        }

        /// <summary>Inclusive quality band for an entry, normalized so Min &lt;= Max and both &gt;= 1.</summary>
        public static (int Min, int Max) QualityBand(VendingMachineStockEntry entry)
        {
            ArgumentNullException.ThrowIfNull(entry);

            int min = entry.MinLevel;
            int max = entry.MaxLevel;
            if (max < min)
                (min, max) = (max, min);

            return (Math.Max(1, min), Math.Max(1, max));
        }
    }
}
