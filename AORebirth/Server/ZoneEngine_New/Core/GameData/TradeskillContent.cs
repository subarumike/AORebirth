namespace ZoneEngine_New.Core.GameData;

using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.Json;

using AORebirth.Core.GameData;

using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Tradeskills;

internal sealed record TradeskillContent(TradeskillCatalog Catalog, ClientStatNames StatNames)
{
    internal static ContentSlot<TradeskillContent> Register(GameDataContentProvider provider, Func<int, bool>? templateExists)
    {
        ItemTemplateContentDependency.Register(provider);
        ClientStatNames.Register(provider);
        return provider.Register(new ContentModule<TradeskillContent>(TradeskillCatalog.ReloadName, 1,
            [new(TradeskillCatalog.FileName, AllowOverride: true)],
            [ItemTemplateContentDependency.ModuleId, ClientStatNames.ModuleId],
            inputs => new(TradeskillCatalog.Parse(GameDataContentProvider.DecodeText(inputs.Required(TradeskillCatalog.FileName)), templateExists),
                inputs.RequireDependency<ClientStatNames>(ClientStatNames.ModuleId).Value)));
    }

    internal static TradeskillCatalog LoadCatalog(string gameDataRoot, Action<string>? log, Func<int, bool>? templateExists)
    {
        var provider = GameDataContentProvider.ForValidationRoot(gameDataRoot);
        ContentSnapshot<TradeskillContent> snapshot = Register(provider, templateExists).Current;
        log?.Invoke(TradeskillCatalog.FileName + ": " + snapshot.Value.Catalog.Count + " recipes (" + snapshot.Identity + ")");
        return snapshot.Value.Catalog;
    }
}

internal sealed class ClientStatNames(FrozenDictionary<int, string> names)
{
    internal const string ModuleId = "ClientStatNames";
    static readonly ConditionalWeakTable<GameDataContentProvider, Lazy<ContentSlot<ClientStatNames>>> Slots = new();

    internal static ClientStatNames Empty { get; } = new(FrozenDictionary<int, string>.Empty);
    internal bool TryGet(int stat, out string? name) => names.TryGetValue(stat, out name);

    internal static ContentSlot<ClientStatNames> Register(GameDataContentProvider provider)
        => Slots.GetValue(provider, static owner => new(() => owner.Register(new ContentModule<ClientStatNames>(ModuleId, 1,
            [new(GameDataPaths.TextFileName, Required: false)], [], Load)))).Value;

    static ClientStatNames Load(ContentInputs inputs)
    {
        if (inputs.Optional(GameDataPaths.TextFileName) is not { } text)
            return Empty;

        var names = new Dictionary<int, string>();
        using JsonDocument document = JsonDocument.Parse(GameDataContentProvider.DecodeText(text));
        foreach (JsonElement entry in document.RootElement.EnumerateArray())
        {
            if (entry.TryGetProperty("category", out var category) && category.GetInt32() == ClientFeedback.StatNameCategory
                && entry.TryGetProperty("id", out var id) && entry.TryGetProperty("text", out var label)
                && label.GetString() is { Length: > 0 } name)
                names.TryAdd(id.GetInt32(), name);
        }
        return new(names.ToFrozenDictionary());
    }
}

/// <summary>The item-template loader continues to own its existing files and validation.</summary>
internal static class ItemTemplateContentDependency
{
    internal const string ModuleId = "ItemTemplates";
    static readonly ConditionalWeakTable<GameDataContentProvider, Lazy<bool>> Registrations = new();

    internal static void Register(GameDataContentProvider provider)
        => _ = Registrations.GetValue(provider, static owner => new(() =>
        {
            owner.RegisterCompatibility(new(ModuleId, nameof(ItemTemplateCatalog) + " / " + nameof(GameDataStore), null,
                [GameDataPaths.ItemsFileName, "ItemBehavior.json", "ItemTemplates.json"], []));
            return true;
        })).Value;
}
