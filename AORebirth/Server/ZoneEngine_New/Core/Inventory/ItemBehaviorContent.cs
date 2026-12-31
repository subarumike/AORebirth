namespace ZoneEngine_New.Core.Inventory;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using AORebirth.Core.GameData;
using AORebirth.Enums;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Nanos;

/// <summary>Editable item mechanic bindings. Identity/loot/curve values are content;
/// inventory ownership, transactions and packet semantics remain runtime services.</summary>
public sealed class ItemBehaviorContent
{
    const string FileName = "ItemBehavior.json";
    static readonly Lazy<ItemBehaviorContent> Runtime = new(() => Load());

    public static ItemBehaviorContent Current => Runtime.Value;
    public ContactReplacement[] ContactReplacements { get; init; } = [];
    public int[] TargetSummonNanos { get; init; } = [];
    public NpcDeathSummon[] NpcDeathSummons { get; init; } = [];
    public NpcSpawnAura[] NpcSpawnAuras { get; init; } = [];
    public int[] ProtectedItems { get; set; } = [];
    public ItemPackageContent[] Packages { get; set; } = [];
    public ItemUseBinding[] UseBindings { get; set; } = [];
    public VitalItemContent[] VitalItems { get; set; } = [];
    public FistWeaponContent[] FistWeapons { get; set; } = [];

    /// <summary>Brawl Item template pairs by Brawl skill tier; rows carry no profession.</summary>
    public FistWeaponContent[] BrawlWeapons { get; set; } = [];

    /// <summary>Dimach Item template pairs by profession (null = everyone else) and Dimach skill tier.</summary>
    public FistWeaponContent[] DimachWeapons { get; set; } = [];
    public WornMeshOverrideContent[] WornMeshOverrides { get; set; } = [];
    public NanoStackingOverrideContent[] NanoStackingOverrides { get; set; } = [];
    public HolderProcContent[] HolderProcs { get; set; } = [];
    public TradableLootEndpointRepair[] TradableLootEndpointRepairs { get; set; } = [];
    public int[] NcuExemptServiceNanos { get; set; } = [];
    public ServiceDurationText[] ServiceDurationMessages { get; set; } = [];
    public PetShellProgram[] PetShellPrograms { get; set; } = [];
    public string[] Provenance { get; set; } = [];

    public static ItemBehaviorContent Load(string? gameDataRoot = null)
        => Parse(File.ReadAllText(Path.Combine(gameDataRoot ?? GameDataPaths.ResolveRuntimeRoot(), FileName)));

    public static ItemBehaviorContent Parse(string json)
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        options.Converters.Add(new JsonStringEnumConverter());
        var result = JsonSerializer.Deserialize<ItemBehaviorContent>(json, options)
            ?? throw new InvalidDataException("Item behavior content is empty.");
        if (result.UseBindings == null || result.UseBindings.Any(binding => binding?.TemplateIds is not { Length: > 0 }
                || binding.TemplateIds.Any(id => id <= 0) || !Enum.IsDefined(binding.Policy) || binding.Policy == ItemUsePolicy.Default)
            || result.UseBindings.SelectMany(binding => binding.TemplateIds).Distinct().Count()
                != result.UseBindings.Sum(binding => binding.TemplateIds.Length))
            throw new InvalidDataException("Invalid or duplicate item use binding.");
        if (result.TargetSummonNanos == null || result.TargetSummonNanos.Any(id => id <= 0)
            || result.TargetSummonNanos.Distinct().Count() != result.TargetSummonNanos.Length)
            throw new InvalidDataException("Invalid or duplicate targeted summon program.");
        if (result.ContactReplacements == null || result.NpcSpawnAuras == null
            || result.ContactReplacements.Any(x => x == null || x.SourceId <= 0 || x.RunningId <= 0 || x.ResultId <= 0)
            || result.NpcSpawnAuras.Any(x => x == null || x.SourceId <= 0 || x.ControllerId <= 0 || x.PulseId <= 0)
            || result.ContactReplacements.Select(x => x.SourceId).Concat(result.NpcSpawnAuras.Select(x => x.SourceId))
                .Distinct().Count()
                != result.ContactReplacements.Length + result.NpcSpawnAuras.Length)
            throw new InvalidDataException("Invalid or duplicate native cast source.");
        if (result.ProtectedItems.Any(id => id <= 0) || result.Packages.Any(p => p.SourceIds.Length == 0
            || p.SourceIds.Any(id => id <= 0) || p.ProductLowId <= 0 || p.ProductHighId <= 0 || p.Quality <= 0)
            || result.VitalItems.Any(v => v.TemplateIds.Length == 0 || v.TemplateIds.Any(id => id <= 0)
                || !Enum.IsDefined(v.LockStat) || v.LockSeconds <= 0 || v.MinimumQuality < 1 || v.MaximumQuality < v.MinimumQuality
                || v.MinimumRestore < 0 || v.MaximumRestore < v.MinimumRestore)
            || result.Packages.SelectMany(p => p.SourceIds).Distinct().Count() != result.Packages.Sum(p => p.SourceIds.Length)
            || result.VitalItems.SelectMany(v => v.TemplateIds).Distinct().Count() != result.VitalItems.Sum(v => v.TemplateIds.Length))
            throw new InvalidDataException("Invalid or ambiguous item behavior content.");
        if (result.FistWeapons.Any(value => value.Tier <= 0 || value.LowId <= 0 || value.HighId <= 0
                || value.MidId < 0 || (value.MidId > 0) != (value.MidQuality > 0)
                || value.Profession.HasValue && !Enum.IsDefined(value.Profession.Value))
            || result.FistWeapons.Select(value => (value.Profession, value.Tier)).Distinct().Count() != result.FistWeapons.Length)
            throw new InvalidDataException("Invalid or ambiguous unarmed weapon assignment.");
        if (result.BrawlWeapons.Any(value => value.Tier <= 0 || value.LowId <= 0 || value.HighId <= 0
                || value.Profession.HasValue || value.MidId < 0 || (value.MidId > 0) != (value.MidQuality > 0))
            || result.BrawlWeapons.Select(value => value.Tier).Distinct().Count() != result.BrawlWeapons.Length)
            throw new InvalidDataException("Invalid or ambiguous brawl item assignment.");
        if (result.DimachWeapons.Any(value => value.Tier <= 0 || value.LowId <= 0 || value.HighId <= 0
                || value.MidId < 0 || (value.MidId > 0) != (value.MidQuality > 0)
                || value.Profession.HasValue && !Enum.IsDefined(value.Profession.Value))
            || result.DimachWeapons.Select(value => (value.Profession, value.Tier)).Distinct().Count() != result.DimachWeapons.Length)
            throw new InvalidDataException("Invalid or ambiguous dimach item assignment.");
        if (result.WornMeshOverrides.Any(value => value.TemplateIds.Length == 0
                || value.TemplateIds.Any(id => id <= 0)
                || value.MeshId <= 0
                || value.OverrideTextureId <= 0)
            || result.WornMeshOverrides.SelectMany(value => value.TemplateIds.Select(id => (id, value.MeshId)))
                .Distinct().Count() != result.WornMeshOverrides.Sum(value => value.TemplateIds.Length))
            throw new InvalidDataException("Invalid or ambiguous worn mesh override content.");
        if (result.NanoStackingOverrides == null
            || result.NanoStackingOverrides.Any(value => value == null || value.NanoId <= 0 || value.ExcludedLine <= 0)
            || result.NanoStackingOverrides.Select(value => value.NanoId).Distinct().Count() != result.NanoStackingOverrides.Length)
            throw new InvalidDataException("Invalid or ambiguous nano stacking override content.");
        if (result.HolderProcs == null
            || result.HolderProcs.Any(row => row == null || row.BuffId <= 0 || row.ProcId <= 0)
            || result.HolderProcs.DistinctBy(row => (row.BuffId, row.ProcId)).Count() != result.HolderProcs.Length)
            throw new InvalidDataException("Invalid or ambiguous holder proc registration.");
        if (result.TradableLootEndpointRepairs == null
            || result.TradableLootEndpointRepairs.Any(row => row == null || row.LowId <= 0 || row.HighId <= 0 || row.LowId == row.HighId)
            || result.TradableLootEndpointRepairs.DistinctBy(row => (row.LowId, row.HighId)).Count()
                != result.TradableLootEndpointRepairs.Length)
            throw new InvalidDataException("Invalid or ambiguous tradable loot endpoint repair.");
        if (result.NcuExemptServiceNanos == null || result.NcuExemptServiceNanos.Any(id => id <= 0)
            || result.NcuExemptServiceNanos.Distinct().Count() != result.NcuExemptServiceNanos.Length)
            throw new InvalidDataException("Invalid or duplicate NCU-exempt service nano.");
        if (result.ServiceDurationMessages == null || result.ServiceDurationMessages.Any(message => message == null
                || message.TemplateId <= 0 || !result.NcuExemptServiceNanos.Contains(message.NanoId)
                || string.IsNullOrWhiteSpace(message.ExpectedText) || message.Text?.Contains("{minutes}", StringComparison.Ordinal) != true)
            || result.ServiceDurationMessages.Select(message => message.TemplateId).Distinct().Count() != result.ServiceDurationMessages.Length)
            throw new InvalidDataException("Invalid or duplicate service duration message.");
        return result;
    }

    internal static ItemBehaviorContent LoadForItemTemplates(string gameDataRoot)
        => File.Exists(Path.Combine(gameDataRoot, FileName)) ? Load(gameDataRoot) : new();

    internal void ApplyUseBindings(IReadOnlyDictionary<int, ItemTemplate> templates)
    {
        foreach (var binding in UseBindings)
        foreach (int id in binding.TemplateIds)
        {
            if (!templates.TryGetValue(id, out var item) || item.IsNanoProgram
                || !item.SpellList.TryGetValue(EventType.OnUse, out var rows)
                || !rows.TrueForAll(row => row.Target == (int)ItemTarget.Wearer && row.TickCount == 1 && row.TickInterval == 0))
                throw new InvalidDataException($"Item {id} requires an immediate self-use program.");

            bool consumes = (UseTargetRules.CanOf(item) & CanFlags.Consume) != 0;
            bool valid = binding.Policy switch
            {
                ItemUsePolicy.InventoryBundle => rows.Count >= (consumes ? 1 : 2) && (UseTargetRules.CanOf(item) & CanFlags.Stackable) == 0
                    && (consumes || rows[^1].Is(FunctionType.DestroyItem)
                        && rows[^1].ArgumentCount == 0 && rows[^1].Requirements.Count == 0)
                    && rows.Take(consumes ? rows.Count : rows.Count - 1).All(row => row.Is(FunctionType.SpawnItem)
                        && row.TryReadInt(3, out int lifetime) && lifetime is 0 or -1
                        && ItemUseFunctions.TryReadInventoryExchangeReward(row, out _, out _, lifetime)),
                ItemUsePolicy.ClientHeadText => rows.Count == 1 && rows[0].Is(FunctionType.HeadText)
                    && rows[0].TryReadString(0, out string text) && text.Length > 0 && rows[0].TryReadInt(1, out _),
                ItemUsePolicy.TemporaryToy => !consumes && rows.Count == 3 && rows[0].Is(FunctionType.SpawnMonster2)
                    && rows[0].TryReadInt(2, out int seconds) && seconds > 0
                    && rows[1].Is(FunctionType.LockSkill) && rows[2].Is(FunctionType.SystemText),
                ItemUsePolicy.ReusableInventoryGrant => !consumes && rows.Count == 2 && rows[0].Is(FunctionType.LockSkill)
                    && rows[1].Is(FunctionType.SpawnItem) && rows.TrueForAll(row => row.Requirements.Count == 0)
                    && ItemUseFunctions.TryReadInventoryExchangeReward(rows[1], out _, out _, -1),
                _ => false
            };
            if (!valid)
                throw new InvalidDataException($"Item {id} is incompatible with use policy {binding.Policy}.");
            // A native grant key can mean something else in a quest. Bind only this
            // item's validated OnUse row so preflight and execution see the same reward.
            if (binding.SingleGrant is { } grant)
            {
                if (binding.TemplateIds.Length != 1 || binding.Policy != ItemUsePolicy.InventoryBundle
                    || consumes || rows.Count != 2 || rows[0].Requirements.Count != 0
                    || !ItemUseFunctions.TryReadInventoryExchangeReward(rows[0], out string key, out int quality)
                    || key != grant.NativeHash || string.IsNullOrWhiteSpace(grant.RewardHash)
                    || grant.RewardHash == key || quality != item.Quality)
                    throw new InvalidDataException($"Item {id} does not match its native grant.");
                rows[0].Arguments[0] = grant.RewardHash;
            }
            item.UsePolicy = binding.Policy;
        }
    }

    internal Dictionary<(int LowId, int HighId), int> ResolveTradableLootEndpointRepairs(
        IReadOnlyDictionary<int, ItemTemplate> templates)
    {
        var qualities = new Dictionary<(int LowId, int HighId), int>();
        foreach (TradableLootEndpointRepair repair in TradableLootEndpointRepairs)
        {
            if (!templates.TryGetValue(repair.LowId, out ItemTemplate? low)
                || !templates.TryGetValue(repair.HighId, out ItemTemplate? high)
                || low.Quality <= 0 || low.Quality != high.Quality || low.Name != high.Name || low.ItemType != high.ItemType
                || (low.Flags & (int)ItemFlags.NoDrop) != 0 || high.Flags != (low.Flags | (int)ItemFlags.NoDrop))
                throw new InvalidDataException($"Tradable loot endpoint repair {repair.LowId}/{repair.HighId} expects matching tradable and NoDrop templates.");
            qualities.Add((repair.LowId, repair.HighId), low.Quality);
        }
        return qualities;
    }

    internal void ApplyNanoOverrides(IReadOnlyDictionary<int, ItemTemplate> templates)
    {
        foreach (int id in NcuExemptServiceNanos)
        {
            if (!templates.TryGetValue(id, out ItemTemplate? template) || !template.IsNanoProgram)
                throw new InvalidDataException($"Service nano {id} does not resolve to a nano program.");
            NanoSpell nano = NanoSpell.From(template);
            if (!nano.IsBuff || !nano.RemovesOnZone || !nano.IsSelfOnly
                || nano.DurationCentiseconds <= 0 || template.Actions.Count != 0)
                throw new InvalidDataException($"Service nano {id} must be a zone-bound self buff without item actions.");
            template.IsNcuExemptServiceNano = true;
        }

        foreach (ServiceDurationText message in ServiceDurationMessages)
        {
            if (!templates.TryGetValue(message.TemplateId, out ItemTemplate? service)
                || !service.SpellList.TryGetValue(EventType.OnUse, out var effects)
                || !effects.Any(spell => spell.Is(FunctionType.CastNano)
                    && spell.TryReadInt(0, out int id) && id == message.NanoId))
                throw new InvalidDataException($"Service template {message.TemplateId} must cast the configured duration nano.");

            ItemSpell[] notices = effects.Where(spell => spell.Is(FunctionType.SystemText)
                && spell.TryReadString(0, out string text) && text == message.ExpectedText).ToArray();
            if (notices.Length != 1)
                throw new InvalidDataException($"Service template {message.TemplateId} requires exactly one matching duration message.");

            decimal minutes = NanoSpell.From(templates[message.NanoId]).DurationCentiseconds / 6000m;
            notices[0].Arguments[0] = message.Text.Replace("{minutes}", minutes.ToString("0.##", CultureInfo.InvariantCulture),
                StringComparison.Ordinal);
        }

        foreach (int id in TargetSummonNanos)
        {
            if (!templates.TryGetValue(id, out var program) || !program.IsNanoProgram
                || !program.SpellList.TryGetValue(EventType.OnUse, out var rows)
                || !rows.Exists(row => row.Is(FunctionType.SpawnMonster2)))
                throw new InvalidDataException($"Missing targeted summon program {id}.");
            foreach (var row in rows.Where(row => row.Is(FunctionType.SpawnMonster2)))
            {
                if (row.TargetSummonPlacement == null || !row.TryReadString(0, out string hash)
                    || string.IsNullOrWhiteSpace(hash) || !row.TryReadInt(1, out int level) || level <= 0)
                    throw new InvalidDataException($"Missing native summon placement for {id}.");
                row.UseTargetSummonPlacement = true;
            }
        }

        foreach (var replacement in ContactReplacements)
            replacement.Bind(templates);
        if (NpcDeathSummons == null || NpcDeathSummons.Any(entry => entry == null)
            || NpcDeathSummons.Select(entry => entry.HolderId).Distinct().Count() != NpcDeathSummons.Length)
            throw new InvalidDataException("Invalid or duplicate NPC death summon.");
        foreach (var summon in NpcDeathSummons)
            summon.Bind(templates);

        foreach (var aura in NpcSpawnAuras)
            aura.Bind(templates);
        foreach (NanoStackingOverrideContent value in NanoStackingOverrides)
        {
            if (!templates.TryGetValue(value.NanoId, out ItemTemplate? template))
                throw new InvalidDataException($"Nano stacking override requires missing item template {value.NanoId}.");

            NanoSpell nano = NanoSpell.From(template);
            if (!nano.IsBuff || !nano.StackingLines.Contains(value.ExcludedLine))
                throw new InvalidDataException($"Nano stacking override for {value.NanoId} expects authored line {value.ExcludedLine}.");

            template.ExcludedNanoStackingLine = value.ExcludedLine;
        }

        foreach (HolderProcContent row in HolderProcs)
        {
            // Keep the original hostility and cancellation flags. Only the named registration changes
            // recipient, and only while its child still grants exclusively positive wearer bonuses.
            var trigger = row.OnWear ? EventType.OnWear : EventType.OnUse;
            var function = row.Defensive ? FunctionType.AddDefProc : FunctionType.AddOffProc;
            if (!templates.TryGetValue(row.BuffId, out ItemTemplate? parent)
                || !parent.SpellList.TryGetValue(trigger, out var registrations)
                || !templates.TryGetValue(row.ProcId, out ItemTemplate? child)
                || !NanoSpell.From(child).IsBuff || child.SpellList.Count != 1
                || !child.SpellList.TryGetValue(EventType.OnUse, out var effects) || effects.Count == 0
                || !effects.TrueForAll(effect => (effect.Is(FunctionType.Skill) || effect.Is(FunctionType.Modify))
                    && (ItemTarget)effect.Target is ItemTarget.Wearer or ItemTarget.User
                    && effect.TryReadInt(1, out int amount) && amount > 0))
                throw new InvalidDataException($"Invalid holder proc {row.BuffId} -> {row.ProcId}.");

            var matches = registrations.FindAll(spell => spell.Is(function)
                && spell.Target == (int)ItemTarget.Wearer && spell.TryReadInt(1, out int id) && id == row.ProcId);
            if (matches.Count != 1)
                throw new InvalidDataException($"Expected one {function} registration for {row.BuffId} -> {row.ProcId}.");
            matches[0].ProcOnHolder = true;
        }
    }

    public ItemPackageContent? FindPackage(Item item) => Packages.SingleOrDefault(p => p.SourceIds.Contains(item.LowId) || p.SourceIds.Contains(item.HighId));
    public VitalItemContent? FindVitalItem(Item item) => VitalItems.SingleOrDefault(v => v.TemplateIds.Contains(item.LowId) || v.TemplateIds.Contains(item.HighId));
    public bool IsProtected(Item item) => ProtectedItems.Contains(item.LowId) || ProtectedItems.Contains(item.HighId);
    public bool TryResolveWornMeshOverride(Item item, int meshId, int overrideTextureId, out int resolvedOverrideTextureId)
    {
        resolvedOverrideTextureId = overrideTextureId;
        WornMeshOverrideContent? found = WornMeshOverrides.SingleOrDefault(
            value => value.MeshId == meshId
                && value.OnlyWhenOverrideTextureId == overrideTextureId
                && (value.TemplateIds.Contains(item.LowId) || value.TemplateIds.Contains(item.HighId)));
        if (found == null)
            return false;

        resolvedOverrideTextureId = found.OverrideTextureId;
        return true;
    }
}

public sealed record TradableLootEndpointRepair(int LowId, int HighId);

public sealed class FistWeaponContent
{
    public Profession? Profession { get; set; }
    public int Tier { get; set; }
    public int LowId { get; set; }
    public int HighId { get; set; }

    /// <summary>Optional intermediate template at <see cref="MidQuality"/>; 0 when the tier is one pair.</summary>
    public int MidId { get; set; }

    public int MidQuality { get; set; }
}

public enum ItemUsePolicy { Default, InventoryBundle, ClientHeadText, TemporaryToy, ReusableInventoryGrant }

public sealed class ItemUseBinding
{
    public int[] TemplateIds { get; set; } = [];
    public ItemUsePolicy Policy { get; set; }
    public SingleInventoryGrant? SingleGrant { get; set; }
}

public sealed record SingleInventoryGrant(string NativeHash, string RewardHash);

public sealed class ItemPackageContent
{
    public int[] SourceIds { get; set; } = [];
    public int ProductLowId { get; set; }
    public int ProductHighId { get; set; }
    public int Quality { get; set; }
    public bool Unique { get; set; }
}

public sealed class VitalItemContent
{
    public int[] TemplateIds { get; set; } = [];
    public bool Consumed { get; set; }
    public CharacterStat LockStat { get; set; }
    public int LockSeconds { get; set; }
    public int MinimumQuality { get; set; }
    public int MaximumQuality { get; set; }
    public int MinimumRestore { get; set; }
    public int MaximumRestore { get; set; }
    public int RestoreAt(int quality)
    {
        quality = Math.Clamp(quality, MinimumQuality, MaximumQuality);
        return MaximumQuality == MinimumQuality ? MinimumRestore
            : checked((int)(MinimumRestore + (long)(MaximumRestore - MinimumRestore) * (quality - MinimumQuality) / (MaximumQuality - MinimumQuality)));
    }
}

public sealed class WornMeshOverrideContent
{
    public int[] TemplateIds { get; set; } = [];
    public int MeshId { get; set; }
    public int OnlyWhenOverrideTextureId { get; set; }
    public int OverrideTextureId { get; set; }
}

public sealed class HolderProcContent
{
    public int BuffId { get; set; }
    public int ProcId { get; set; }
    public bool OnWear { get; set; }
    public bool Defensive { get; set; }
}

public sealed class NanoStackingOverrideContent
{
    public int NanoId { get; set; }
    public int ExcludedLine { get; set; }
}

public sealed record ServiceDurationText(int TemplateId, int NanoId, string ExpectedText, string Text);

/// <summary>Recover a missing pair of native build programs from an equivalent pair and the source shell.</summary>
public sealed record PetShellProgram(int SourceShell, int ReturnedShell, string PetHash, string ReturnHash,
    int BuildNano, string BuildName, int BuildDonor, int RestrictionNano, string RestrictionName, int RestrictionDonor)
{
    internal void Bind(Dictionary<int, ItemTemplate> templates)
    {
        if (!templates.TryGetValue(SourceShell, out var shell) || shell.IsNanoProgram
            || !templates.TryGetValue(ReturnedShell, out var returned) || returned.IsNanoProgram
            || !returned.SpellList.TryGetValue(EventType.OnUse, out var use)
            || !Casts(use, BuildNano) || !Casts(use, RestrictionNano)
            || !shell.SpellList.TryGetValue(EventType.OnUse, out var effects)
            || effects.Where(row => row.Is(FunctionType.SummonPet)).ToArray() is not [var pet]
            || !pet.TryReadString(0, out var hash) || hash != PetHash
            || !pet.TryReadInt(1, out var level) || level != returned.Quality
            || effects.Where(row => row.Is(FunctionType.SpawnItem)).ToArray() is not [var grant]
            || !grant.TryReadString(0, out var reward) || reward != ReturnHash
            || !grant.TryReadInt(1, out var quality) || quality != returned.Quality
            || !grant.TryReadInt(3, out var lifetime) || lifetime <= 0
            || !templates.TryGetValue(BuildDonor, out var build) || !build.IsNanoProgram
            || build.SpellList.Count != 1 || !build.SpellList.TryGetValue(EventType.OnTerminate, out var end)
            || end is not [var summon, var restore] || !summon.Is(FunctionType.SummonPet)
            || !restore.Is(FunctionType.SpawnItem)
            || !templates.TryGetValue(RestrictionDonor, out var restriction) || !restriction.IsNanoProgram
            || restriction.SpellList.Count != 1 || !restriction.SpellList.TryGetValue(EventType.OnUse, out var start)
            || start is not [var action] || !action.Is(FunctionType.RestrictAction)
            || !action.TryReadInt(0, out var mask) || mask != ZoneEngine_New.Core.Entities.Character.RestrictMovementBit
            || BuildNano <= 0 || RestrictionNano <= 0 || BuildNano == RestrictionNano
            || templates.ContainsKey(BuildNano) || templates.ContainsKey(RestrictionNano)
            || string.IsNullOrWhiteSpace(BuildName) || string.IsNullOrWhiteSpace(RestrictionName))
            throw new InvalidDataException($"Invalid pet shell program or conflicting native nano for {ReturnedShell}.");

        var count = shell.Actions.Where(a => a.ActionType == (int)ActionType.ToUse)
            .SelectMany(a => a.Requirements).Where(row => row.Operator == (int)Operator.TestNumPets).ToArray();
        if (count is not [var slot] || !returned.Actions.Where(a => a.ActionType == (int)ActionType.ToUse)
            .SelectMany(a => a.Requirements).Any(r => r.Operator == slot.Operator && r.Value == slot.Value))
            throw new InvalidDataException($"Mismatched pet slots for shell {ReturnedShell}.");

        var spawn = pet.Copy();
        spawn.Requirements = [slot.Copy()];
        var replacement = grant.Copy();
        // The original shell checks the playfield. The child runs after the timed build.
        replacement.Requirements.Clear();
        templates.Add(BuildNano, Program(build, BuildNano, BuildName, EventType.OnTerminate, [spawn, replacement]));
        templates.Add(RestrictionNano, Program(restriction, RestrictionNano, RestrictionName, EventType.OnUse, [action.Copy()]));
    }

    static bool Casts(List<ItemSpell> rows, int id)
        => rows.Count(row => row.Is(FunctionType.CastNano) && row.TryReadInt(0, out var child) && child == id) == 1;

    static ItemTemplate Program(ItemTemplate donor, int id, string name, EventType when, List<ItemSpell> effects)
        => new()
        {
            Id = id, Name = name, IsNanoProgram = true, ItemType = donor.ItemType, DynelType = donor.DynelType,
            Quality = donor.Quality, Flags = donor.Flags, Stats = new(donor.Stats),
            SpellList = new() { [when] = effects }
        };
}
