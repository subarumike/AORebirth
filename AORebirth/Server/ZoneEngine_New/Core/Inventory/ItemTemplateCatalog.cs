namespace ZoneEngine_New.Core.Inventory
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;

    using AORebirth.Core.GameData;

    using ZoneEngine_New.Core.GameData;
    using ZoneEngine_New.Core.Inventory.Dat;
    using ZoneEngine_New.Core.Logging;

    public sealed class ItemTemplateCatalog : IItemTemplateCatalog
    {
        private readonly Dictionary<int, ItemTemplate> _templates;
        private readonly Dictionary<(int LowId, int HighId), int> _tradableLootEndpointRepairQualities;

        /// <summary>Loads item templates from GameData items.dat and validates optional nano metadata.</summary>
        public ItemTemplateCatalog(IGameData gameData, IZoneLogger logger)
        {
            ArgumentNullException.ThrowIfNull(gameData);
            ArgumentNullException.ThrowIfNull(logger);
            string path = Path.Combine(gameData.RootPath, GameDataPaths.ItemsFileName);
            _templates = LoadItemsDat(path, out int loadedCount);
            ItemBehaviorContent behavior = ItemBehaviorContent.LoadForItemTemplates(gameData.RootPath);
            foreach (var program in behavior.PetShellPrograms)
                program.Bind(_templates);
            behavior.ApplyUseBindings(_templates);
            behavior.ApplyNanoOverrides(_templates);
            _tradableLootEndpointRepairQualities = behavior.ResolveTradableLootEndpointRepairs(_templates);

            logger.Info(string.Format(CultureInfo.InvariantCulture,
                "Loaded {0} item templates from {1}", loadedCount, path));
            logger.Info(string.Format(CultureInfo.InvariantCulture,
                "ItemTemplateCatalog ready with {0} templates", _templates.Count));
        }

        public IReadOnlyCollection<ItemTemplate> Templates => _templates.Values;

        public bool IsTradableLootEndpointRepair(int lowId, int highId, int quality)
            => _tradableLootEndpointRepairQualities.TryGetValue((lowId, highId), out int expected) && expected == quality;

        public bool TryGet(int aoid, out ItemTemplate template)
            => _templates.TryGetValue(aoid, out template!);

        public ItemTemplate Require(int aoid)
        {
            if (TryGet(aoid, out ItemTemplate template))
                return template;

            throw new KeyNotFoundException(
                string.Format(CultureInfo.InvariantCulture, "Item template {0} not found", aoid));
        }

        private static Dictionary<int, ItemTemplate> LoadItemsDat(string path, out int loadedCount)
        {
            try
            {
                List<DatItemTemplate> loaded = ItemsDatReader.Read(path);
                if (loaded.Count == 0)
                    throw new InvalidDataException("The catalog contains no item templates.");

                var templates = new Dictionary<int, ItemTemplate>(loaded.Count);
                foreach (DatItemTemplate dat in loaded)
                {
                    if (dat == null)
                        throw new InvalidDataException("The catalog contains a null item template.");
                    templates[dat.ID] = DatItemMapper.ToTemplate(dat, dat.Name ?? string.Empty);
                }

                loadedCount = loaded.Count;
                return templates;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                or InvalidDataException or ArgumentException)
            {
                throw new InvalidDataException($"Could not load required GameData item catalog '{path}': {exception.Message}", exception);
            }
        }
    }
}
