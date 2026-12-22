namespace ZoneEngine_New.Core.Mobs;

using System;
using System.Collections.Generic;
using System.Linq;
using AORebirth.Core.GameData;
using AORebirth.Interfaces.Persistence.Shops;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Knubot;
using ZoneEngine_New.Core.Logging;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Trade;

/// <summary>Capabilities belong to a complete loaded content placement, never to an actor name.</summary>
internal sealed record NpcContentBinding(string PlacementIdentity, string SourceIdentity,
    string ContentNpcIdentity, int PlayfieldId, bool HasVendor, KnubotScript? NanoServiceScript = null);

internal sealed record ShopContentBinding(string PlacementIdentity, string SourceIdentity, int PlayfieldId);

/// <summary>One owner per playfield. Runtime identity reuse cannot inherit a placement's capabilities.</summary>
internal sealed class NpcContentActivationService(Playfield playfield, DynelRegistry registry,
    PlayfieldLocality locality, IItemBuilder items, IItemTemplateCatalog catalog, IGameData? gameData = null,
    IShopDao? shopDao = null)
{
    readonly Dictionary<NpcCharacter, NpcContentBinding> _bindings = new();
    readonly Dictionary<VendingMachine, ShopContentBinding> _standaloneShops = new();
    readonly HashSet<string> _activated = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> _unavailableVendorEndpoints = new(StringComparer.Ordinal);
    internal IReadOnlyDictionary<string, string> UnavailableVendorEndpoints => _unavailableVendorEndpoints;
    readonly Dictionary<string, WorldNpcDefinition> _vendorPoints = new(StringComparer.Ordinal);
    bool _stopped;

    internal bool TryGetStandaloneShop(string key, out VendingMachine shop)
    {
        foreach (var (machine, binding) in _standaloneShops)
        {
            if (!string.Equals(key, binding.PlacementIdentity, StringComparison.Ordinal))
                continue;
            shop = machine;
            return true;
        }
        shop = null!;
        return false;
    }

    internal void Activate()
    {
        if (_stopped) return;
        // Content is authored per resource playfield; every proxy instance of a shop places the same NPCs.
        PlayfieldNpcContentCatalog playfieldContent = gameData?.GetPlayfieldNpcs(playfield.ResourceId)
            ?? PlayfieldNpcContentCatalog.Load(GameDataPaths.ResolveRuntimeRoot(), playfield.ResourceId);

        // Spawns.json owns actors. Index only explicit capabilities, including for later respawns.
        _vendorPoints.Clear();
        foreach (var npc in playfieldContent.Npcs)
            if (npc.VendorSpawnPoint is { } point)
                _vendorPoints.Add(point, npc);
        ActivateStandaloneShops(playfieldContent);
        ActivateDatabaseShops();
    }

    void ActivateStandaloneShops(PlayfieldNpcContentCatalog playfieldContent)
    {
        foreach (var definition in playfieldContent.StandaloneShops)
        {
            if (_activated.Contains(definition.Key)) continue;
            if (!WorldNpcFactory.TryCreateShop(definition.Vendor, catalog, out var shop, out string failure))
            {
                _unavailableVendorEndpoints[definition.Key] = failure;
                continue;
            }

            shop.Playfield = playfield;
            shop.Position = new(definition.Position[0], definition.Position[1], definition.Position[2]);
            shop.Rotation = new(definition.Rotation[0], definition.Rotation[1], definition.Rotation[2], definition.Rotation[3]);

            bool registered = false;
            VendingMachine bound = shop;
            if (definition.NativeInstance is int instance)
            {
                var candidates = registry.Dynels().OfType<VendingMachine>()
                    .Where(x => x.SpawnSource == SpawnSource.StaticDynel && x.PlacementIdentity.Instance == instance)
                    .Take(2).ToArray();
                if (candidates.Length != 1 || candidates[0].OwnerNpc != null || !ReferenceEquals(candidates[0].Playfield, playfield)
                    || candidates[0].Template.Id != shop.Template.Id || candidates[0].Stock.IsConfiguredSnapshot
                    || candidates[0].Position.xf != shop.Position.xf || candidates[0].Position.yf != shop.Position.yf
                    || candidates[0].Position.zf != shop.Position.zf)
                {
                    _unavailableVendorEndpoints[definition.Key] = "Missing, conflicting or ambiguous native shop placement.";
                    continue;
                }
                bound = candidates[0];
                bound.Stock.SetConfiguredSnapshot(ToStockSlots(definition.Vendor.Stock));
                if (definition.Vendor.SellModifier is int modifier)
                    bound.Stats.Set(CharacterStat.SellModifier, modifier);
                _unavailableVendorEndpoints.Remove(definition.Key);
            }
            else if (registry.TryGet(shop.Identity, out var current))
            {
                if (current is not VendingMachine existing || !ReferenceEquals(existing.Playfield, playfield)
                    || existing.Template.Id != definition.Vendor.TemplateId || existing.OwnerNpc != null)
                    throw new InvalidOperationException("Standalone shop identity collision: " + definition.Key);

                bound = existing;
                bound.Position = shop.Position;
                bound.Rotation = shop.Rotation;
                if (!bound.Stock.IsConfiguredSnapshot)
                    bound.Stock.SetConfiguredSnapshot(ToStockSlots(definition.Vendor.Stock));
            }
            else
            {
                if (!registry.TryRegister(shop))
                    throw new InvalidOperationException("Standalone shop identity collision: " + definition.Key);
                registered = true;
            }

            try
            {
                if (registered)
                    locality.RegisterDynel(bound);
                _standaloneShops.Add(bound, new ShopContentBinding(definition.Key, definition.Provenance, definition.PlayfieldId));
                _activated.Add(definition.Key);
            }
            catch
            {
                _standaloneShops.Remove(bound);
                if (registered)
                {
                    locality.UnregisterDynel(bound);
                    registry.UnregisterExact(bound);
                }
                throw;
            }
        }
    }

    static ShopStockSlot[] ToStockSlots(IEnumerable<WorldVendorStock> stock)
        => stock.Select(row => new ShopStockSlot(row.LowId, row.HighId, row.Quality)).ToArray();

    void ActivateDatabaseShops()
    {
        if (shopDao == null || gameData == null) return;

        int playfieldId = playfield.ResourceId;
        bool preferDatabaseStock = playfield.GetService<ZoneEngine_New.Core.Configuration.GameplaySettings>()?.Shops.PreferDatabaseStock ?? true;
        Dictionary<int, VendingMachine[]> machinesByVendorId = registry.Dynels()
            .OfType<VendingMachine>()
            .Where(machine => machine.SpawnSource == SpawnSource.StaticDynel && machine.OwnerNpc == null)
            .GroupBy(machine => DatabaseVendorId(playfieldId, machine.PlacementIdentity.Instance))
            .ToDictionary(group => group.Key, group => group.ToArray());

        foreach (ShopVendorData vendor in shopDao.ListForPlayfield(playfieldId))
        {
            string key = "database:" + vendor.VendorId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!machinesByVendorId.TryGetValue(vendor.VendorId, out VendingMachine[]? candidates)
                || candidates.Length != 1)
            {
                _unavailableVendorEndpoints[key] = candidates == null
                    ? "No exact static vending-machine identity matched database vendor " + vendor.VendorId + "."
                    : "Multiple static vending machines matched database vendor " + vendor.VendorId + ".";
                continue;
            }

            VendingMachine machine = candidates[0];
            if (machine.Stock.IsConfiguredSnapshot)
            {
                // An exact accepted content binding already owns this runtime endpoint.
                continue;
            }

            // The shop's own record carries its stock list; the database row stands in only while
            // Gameplay.json shops.preferDatabaseStock holds (the vetted set until the record lists are checked).
            if (machine.Template.ShopInventory.Count > 0 && !preferDatabaseStock)
            {
                _unavailableVendorEndpoints[key] = "Database vendor " + vendor.VendorId
                    + " not applied: shops.preferDatabaseStock is off and template " + machine.Template.Id
                    + " carries its own ShopInventory.";
                continue;
            }

            machine.BindDatabaseDefinition(
                vendor.VendorId,
                vendor.VendorTemplateHash,
                vendor.StockGroupHash,
                vendor.PricingSkill);

            if (machine.Template.Id != vendor.PlacedTemplateId)
            {
                string failure = "Static template " + machine.Template.Id + " does not match database template "
                    + vendor.PlacedTemplateId + ".";
                machine.Stock.SetConfigurationUnavailable(failure);
                _unavailableVendorEndpoints[key] = failure;
                continue;
            }

            if (!TryBuildDatabaseStock(vendor, gameData, catalog, out ShopStockRange[] ranges, out string failureReason))
            {
                machine.Stock.SetConfigurationUnavailable(failureReason);
                _unavailableVendorEndpoints[key] = failureReason;
                continue;
            }

            machine.Stats.Set(CharacterStat.BuyModifier, (int)(vendor.BuyModifier * 100.0f));
            machine.Stats.Set(CharacterStat.SellModifier, (int)(vendor.SellModifier * 100.0f));
            machine.Stock.SetConfiguredRanges(ranges, Random.Shared);
            _standaloneShops.Add(machine, new ShopContentBinding(
                key,
                "database:vendor=" + vendor.VendorId + ";template=" + vendor.VendorTemplateHash
                    + ";shopInvHash=" + vendor.StockGroupHash,
                playfieldId));
        }
    }

    internal static int DatabaseVendorId(int playfieldId, int vendingMachineInstance)
        => checked((playfieldId << 16) | ((vendingMachineInstance >> 16) & 0xff));

    internal static bool TryBuildDatabaseStock(
        ShopVendorData vendor,
        IGameData gameData,
        IItemTemplateCatalog catalog,
        out ShopStockRange[] ranges,
        out string failure)
    {
        ArgumentNullException.ThrowIfNull(vendor);
        ArgumentNullException.ThrowIfNull(gameData);
        ArgumentNullException.ThrowIfNull(catalog);

        var built = new List<ShopStockRange>(vendor.Stock.Count);
        foreach (ShopStockData row in vendor.Stock)
        {
            if (!string.Equals(row.StockGroupHash, vendor.StockGroupHash, StringComparison.Ordinal))
            {
                ranges = [];
                failure = "Stock row " + row.StockRowId + " does not retain ShopInvHash " + vendor.StockGroupHash + ".";
                return false;
            }
            string assignedHash = string.Empty;
            if (gameData.TryGetAssignedItemHash(row.LowId, row.HighId, out string correlatedHash)
                && gameData.TryGetHashInstance(correlatedHash, out HashInstance assigned)
                && ExactPair(assigned, row.LowId, row.HighId))
                assignedHash = correlatedHash;
            if (!catalog.TryGet(row.LowId, out ItemTemplate low) || !catalog.TryGet(row.HighId, out ItemTemplate high))
            {
                ranges = [];
                failure = "Stock row " + row.StockRowId + " references unavailable item templates "
                    + row.LowId + "/" + row.HighId + ".";
                return false;
            }
            if (row.EffectiveMinimumQuality <= 0 || row.EffectiveMaximumQuality < row.EffectiveMinimumQuality)
            {
                ranges = [];
                failure = "Stock row " + row.StockRowId + " has an invalid effective QL range.";
                return false;
            }

            // A row's QL range can run past its template pair (Newcomer's Boots 248269/248270, a QL 1-15 pair, is stocked
            // at QL 1-109). Live only offers QLs the pair covers (capture 2026-10-27T14:40:22Z: that pair at QL 8 and 10,
            // 248270/297651 at 29-107); outside it the client extrapolates the price and the bought item is clamped to
            // another QL. A row whose range misses the pair altogether is left out.
            int minimumQuality = Math.Max(row.EffectiveMinimumQuality, Math.Min(low.Quality, high.Quality));
            int maximumQuality = Math.Min(row.EffectiveMaximumQuality, Math.Max(low.Quality, high.Quality));
            if (minimumQuality > maximumQuality)
                continue;

            built.Add(new ShopStockRange(
                assignedHash,
                row.LowId,
                row.HighId,
                minimumQuality,
                maximumQuality));
        }

        if (built.Count == 0)
        {
            ranges = [];
            failure = "ShopInvHash " + vendor.StockGroupHash + " has no active stock rows in the vendor QL range.";
            return false;
        }

        ranges = built.ToArray();
        failure = string.Empty;
        return true;
    }

    static bool ExactPair(HashInstance instance, int lowId, int highId)
        => instance.TemplateIds.Length == 1
            ? instance.TemplateIds[0] == lowId && lowId == highId
            : instance.TemplateIds.Length == 2
                && instance.TemplateIds[0] == lowId && instance.TemplateIds[1] == highId;
    internal bool TryPreparePlacementShop(NpcCharacter npc, out NpcContentBinding? binding)
    {
        binding = null;
        if (_stopped || npc.SpawnSource != SpawnSource.HashSpawn || npc.SpawnPointKey is not { } point
            || !_vendorPoints.TryGetValue(point, out var definition))
            return false;

        // A rejected binding must not fall through to another source of stock.
        if (npc.Name != definition.Name
            || npc.Stats.GetOrZero(CharacterStat.MonsterData) != definition.Stats[(int)CharacterStat.MonsterData])
        {
            _unavailableVendorEndpoints[definition.Key] = "Spawn identity does not match this vendor.";
            return true;
        }
        if (!WorldNpcFactory.TryCreateShop(definition.Vendor!, catalog, out var shop, out string failure,
            registry.AllocateVendingMachineIdentity()))
        {
            _unavailableVendorEndpoints[definition.Key] = failure;
            return true;
        }
        shop.Playfield = playfield;
        shop.Position = npc.Position;
        shop.Rotation = npc.Rotation;
        npc.AttachShop(shop);
        _unavailableVendorEndpoints.Remove(definition.Key);
        binding = new NpcContentBinding($"hash:{point}:{npc.Identity.Instance}", definition.Key,
            npc.SpawnHash ?? string.Empty, playfield.ResourceId, HasVendor: true);
        return true;
    }

    /// <summary>Prepares the NPC's native shop before the NPC's first appearance is sent.</summary>
    internal bool TryPrepareNanoServiceShop(NpcCharacter npc, out NpcContentBinding? binding)
    {
        binding = null;
        if (npc.SpawnSource != SpawnSource.HashSpawn || playfield.GetService<KnubotCatalog>() is not { } knubot
            || !knubot.TryResolve(npc, out var script)
            || (script.NanoServiceShop == null && script.NanoServiceShops.Count == 0))
            return false;

        if (script.NanoServiceShop is { } definition)
        {
            if (!TryBuildNanoServiceShop(npc, definition, script.Id, out var shop))
                return true;
            npc.AttachShop(shop);
        }
        else
        {
            var shops = new Dictionary<string, VendingMachine>(StringComparer.Ordinal);
            foreach (var (category, stock) in script.NanoServiceShops)
            {
                if (!TryBuildNanoServiceShop(npc, stock, script.Id + "/" + category, out var shop))
                    return true;
                shops.Add(category, shop);
            }
            npc.AttachNanoServiceShops(shops);
        }

        binding = new NpcContentBinding(
            $"hash:{npc.SpawnPointKey}:{npc.Identity.Instance}", script.Id, npc.SpawnHash ?? string.Empty,
            playfield.ResourceId, HasVendor: true, NanoServiceScript: script);
        return true;
    }

    bool TryBuildNanoServiceShop(NpcCharacter npc, WorldVendorDefinition definition, string source, out VendingMachine shop)
    {
        if (!WorldNpcFactory.TryCreateShop(definition, catalog, out shop, out string failure,
            optionalIdentity: registry.AllocateVendingMachineIdentity(), allowNanoServices: true))
        {
            playfield.GetRequiredService<IZoneLogger>().Warn($"Knubot {source} nano service shop rejected: {failure}");
            return false;
        }

        shop.Playfield = playfield;
        shop.Position = npc.Position;
        shop.Rotation = npc.Rotation;
        return true;
    }

    // Loaded NPC spawn construction binds capabilities. Packet handlers only query them.
    internal void Bind(NpcCharacter npc, NpcContentBinding binding)
    {
        if (_stopped || binding.PlayfieldId != playfield.ResourceId
            || string.IsNullOrWhiteSpace(binding.PlacementIdentity)
            || !IsCurrent(npc)
            || _bindings.Values.Any(existing => existing.PlacementIdentity == binding.PlacementIdentity))
            throw new InvalidOperationException("Content NPC binding is incomplete, duplicate, or no longer current.");
        _bindings.Add(npc, binding);
    }

    internal bool TryGetBinding(NpcCharacter npc, out NpcContentBinding binding)
    {
        binding = null!;
        return !_stopped && IsCurrent(npc) && _bindings.TryGetValue(npc, out binding!);
    }

    bool IsCurrent(NpcCharacter npc) => !playfield.IsDisposed && npc != null && !npc.IsDead && ReferenceEquals(npc.Playfield, playfield)
        && registry.TryGet(npc.Identity, out var current) && ReferenceEquals(current, npc);

    internal bool TryGetShopBinding(VendingMachine shop, out ShopContentBinding binding)
    {
        binding = null!;
        if (_stopped || shop == null || !ReferenceEquals(shop.Playfield, playfield) || !shop.Stock.IsConfiguredSnapshot) return false;
        if (shop.OwnerNpc is { } owner)
        {
            if (!owner.OwnsShop(shop) || !TryGetBinding(owner, out var npcBinding) || !npcBinding.HasVendor) return false;
            if (npcBinding.NanoServiceScript is { } acceptedScript &&
                (playfield.GetService<KnubotCatalog>() is not { } knubot || !knubot.TryResolve(owner, out var script)
                    || !ReferenceEquals(acceptedScript, script)))
                return false;
            binding = new(npcBinding.PlacementIdentity, npcBinding.SourceIdentity, npcBinding.PlayfieldId);
            return true;
        }
        return registry.TryGet(shop.Identity, out var current) && ReferenceEquals(current, shop)
            && _standaloneShops.TryGetValue(shop, out binding!);
    }

    internal void Tick()
    {
        // Dead actors retain the death subscription until the shared corpse swap fires. Gone entries are gathered
        // first (removal mutates the maps) into lists made only when there are any: this runs every tick.
        List<NpcCharacter>? detached = null;
        foreach (NpcCharacter npc in _bindings.Keys)
        {
            if (!IsCurrent(npc) && (!npc.IsDead
                || !registry.TryGet(npc.Identity, out var current) || !ReferenceEquals(current, npc)))
                (detached ??= []).Add(npc);
        }
        if (detached != null)
            foreach (NpcCharacter npc in detached)
                Detached(npc);

        List<VendingMachine>? goneShops = null;
        foreach (VendingMachine shop in _standaloneShops.Keys)
        {
            if (!ReferenceEquals(shop.Playfield, playfield)
                || !registry.TryGet(shop.Identity, out var current) || !ReferenceEquals(current, shop))
                (goneShops ??= []).Add(shop);
        }
        if (goneShops != null)
            foreach (VendingMachine shop in goneShops)
                _standaloneShops.Remove(shop);
    }

    internal void Detached(NpcCharacter npc)
    {
        if (!_bindings.Remove(npc)) return;
        npc.Died -= OnDied;
        DetachShops(npc, "content vendor despawned");
    }

    void DetachShops(NpcCharacter npc, string reason)
    {
        foreach (var shop in npc.OwnedShops())
        {
            playfield.GetRequiredService<IShopTradeLifecycle>().CloseMachine(shop, reason);
            shop.Playfield = null;
        }
    }

    void OnDied(Character character)
    {
        if (character is not NpcCharacter npc) return;
        npc.Died -= OnDied;
        _bindings.Remove(npc);
        DetachShops(npc, "content vendor died");
        registry.UnregisterExact(npc);
        if (ReferenceEquals(npc.Playfield, playfield))
        {
            locality.UnregisterDynel(npc);
            npc.Playfield = null;
        }
    }

    internal void Shutdown()
    {
        _stopped = true;
        foreach (var npc in _bindings.Keys)
        {
            npc.Died -= OnDied;
            DetachShops(npc, "playfield shutdown");
        }
        _bindings.Clear();
        foreach (var shop in _standaloneShops.Keys)
        {
            playfield.GetRequiredService<IShopTradeLifecycle>().CloseMachine(shop, "playfield shutdown");
            shop.Playfield = null;
        }
        _standaloneShops.Clear();
        _unavailableVendorEndpoints.Clear();
    }
}
