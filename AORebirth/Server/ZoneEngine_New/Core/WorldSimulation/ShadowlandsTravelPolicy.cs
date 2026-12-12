namespace ZoneEngine_New.Core.WorldSimulation;

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

using AORebirth.Enums;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;

using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;

internal enum ShadowlandsTravelMode { Strict, OpenTravel }

internal enum ShadowlandsTravelActivation { RingGateUse, MissionGatedVicinity }

internal enum ShadowlandsTravelExemption { UsedItemTemplate, GuardianFaction, ActiveMission }

internal sealed record ShadowlandsTravelRule(
    int TemplateId,
    ShadowlandsTravelActivation Activation,
    int ExpansionMask,
    FunctionType Effect,
    ImmutableArray<int> Arguments,
    ImmutableHashSet<ShadowlandsTravelExemption> Exemptions)
{
    // The authored active-mission atom carries its mission identity in Value.
    const Operator ActiveMissionOperator = (Operator)117;

    internal bool Matches(ItemSpell spell)
    {
        if (!spell.Is(Effect) || spell.ArgumentCount != Arguments.Length)
            return false;

        for (int i = 0; i < Arguments.Length; i++)
            if (!spell.TryReadInt(i, out int argument) || argument != Arguments[i])
                return false;

        return true;
    }

    internal bool OmitsRequirement(ItemRequirement requirement)
        => ((Operator)requirement.Operator, (CharacterStat)requirement.StatNumber) switch
        {
            (Operator.EqualTo, CharacterStat.SecondaryItemTemplate)
                => Exemptions.Contains(ShadowlandsTravelExemption.UsedItemTemplate),
            (Operator.GreaterThan, CharacterStat.GOS)
                => Exemptions.Contains(ShadowlandsTravelExemption.GuardianFaction),
            (ActiveMissionOperator, (CharacterStat)0) when requirement.Value != 0
                => Exemptions.Contains(ShadowlandsTravelExemption.ActiveMission),
            _ => false
        };
}

/// <summary>Selects the exact authored portal effects eligible for the temporary OpenTravel policy.</summary>
internal sealed class ShadowlandsTravelPolicy
{
    internal const string FileName = "ShadowlandsTravel.json";
    internal const string ModuleId = "ShadowlandsTravel";
    const int SchemaVersion = 1;

    static readonly ConditionalWeakTable<GameDataContentProvider, Lazy<ContentSlot<ShadowlandsTravelPolicy>>> Slots = new();
    static readonly JsonSerializerOptions JsonOptions = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    readonly ImmutableDictionary<(int Playfield, Identity Target), ShadowlandsTravelRule> _routes;

    ShadowlandsTravelPolicy(ShadowlandsTravelMode mode,
        ImmutableDictionary<(int Playfield, Identity Target), ShadowlandsTravelRule> routes)
    {
        Mode = mode;
        _routes = routes;
    }

    internal ShadowlandsTravelMode Mode { get; }

    internal static ContentSlot<ShadowlandsTravelPolicy> Register(GameDataContentProvider provider)
        => Slots.GetValue(provider, static owner => new(() => owner.Register(new ContentModule<ShadowlandsTravelPolicy>(
            ModuleId, SchemaVersion, [new(FileName, Required: true, AllowOverride: true)], [], Load)))).Value;

    internal static ShadowlandsTravelPolicy LoadForBaseRoot(string root)
        => Register(GameDataContentProvider.ForBaseRoot(root)).Current.Value;

    internal bool TryGetOpenRule(int playfieldId, Identity target, int templateId, out ShadowlandsTravelRule rule)
    {
        if (Mode == ShadowlandsTravelMode.OpenTravel
            && _routes.TryGetValue((playfieldId, target), out ShadowlandsTravelRule? configured)
            && configured.TemplateId == templateId)
        {
            rule = configured;
            return true;
        }

        rule = null!;
        return false;
    }

    static ShadowlandsTravelPolicy Load(ContentInputs inputs)
    {
        var document = JsonSerializer.Deserialize<PolicyDocument>(inputs.Required(FileName).Span, JsonOptions)
            ?? throw new InvalidDataException($"{FileName} is empty.");
        if (document.SchemaVersion != SchemaVersion
            || document.ExpansionMask <= 0 || (document.ExpansionMask & Player.ShadowlandsExpansionBit) == 0
            || document.Routes is not { Length: > 0 })
        {
            throw new InvalidDataException($"{FileName} has an unsupported schema, expansion mask, or empty route list.");
        }

        var ringGateExemptions = ReadExemptions(document.RingGateExemptions, nameof(document.RingGateExemptions),
            ShadowlandsTravelExemption.UsedItemTemplate, ShadowlandsTravelExemption.GuardianFaction);
        var missionGateExemptions = ReadExemptions(document.MissionGateExemptions, nameof(document.MissionGateExemptions),
            ShadowlandsTravelExemption.ActiveMission);
        var routes = ImmutableDictionary.CreateBuilder<(int, Identity), ShadowlandsTravelRule>();
        foreach (RouteDocument? row in document.Routes)
        {
            if (row is null || row.Playfield is <= 0 or > ushort.MaxValue
                || row.IdentityType is not (IdentityType.Terminal or IdentityType.Door)
                || row.IdentityInstance == 0 || row.TemplateId <= 0 || !HasValidEffect(row))
            {
                throw new InvalidDataException($"{FileName} has an invalid route for playfield {row?.Playfield}, instance {row?.IdentityInstance:X8}.");
            }

            var target = new Identity { Type = row.IdentityType, Instance = unchecked((int)row.IdentityInstance) };
            var exemptions = row.Activation == ShadowlandsTravelActivation.RingGateUse
                ? ringGateExemptions : missionGateExemptions;
            var rule = new ShadowlandsTravelRule(row.TemplateId, row.Activation, document.ExpansionMask, row.Effect,
                ImmutableArray.CreateRange(row.Arguments!), exemptions);
            if (!routes.TryAdd((row.Playfield, target), rule))
                throw new InvalidDataException($"{FileName} lists the same typed portal twice in playfield {row.Playfield}: {row.IdentityType} 0x{row.IdentityInstance:X8}.");
        }

        return new ShadowlandsTravelPolicy(document.Mode, routes.ToImmutable());
    }

    static ImmutableHashSet<ShadowlandsTravelExemption> ReadExemptions(
        ShadowlandsTravelExemption[]? configured, string field, params ShadowlandsTravelExemption[] supported)
    {
        if (configured is null)
            throw new InvalidDataException($"{FileName} requires {field}.");

        var exemptions = configured.ToImmutableHashSet();
        if (exemptions.Count != configured.Length || !exemptions.IsSubsetOf(supported))
            throw new InvalidDataException($"{FileName} has duplicate or unsupported exemptions in {field}.");

        return exemptions;
    }

    static bool HasValidEffect(RouteDocument row) => (row.Activation, row.Effect) switch
    {
        (ShadowlandsTravelActivation.RingGateUse, FunctionType.Teleport) => row.Arguments is { Length: 4 }
            && PortalDoorLandingResolver.TryParseCoordinateDestination(row.Arguments, out _),
        (ShadowlandsTravelActivation.MissionGatedVicinity, FunctionType.TeleportProxy2) => row.Arguments is { Length: 7 }
            && PortalDoorLandingResolver.TryParseProxyDestination(row.Arguments,
                PortalDoorLandingResolver.Proxy2EntryDoorClearance, false, out PortalDestination destination)
            && destination.Kind == PortalLandingKind.DestinationMidpoint,
        _ => false
    };

    sealed class PolicyDocument
    {
        public required int SchemaVersion { get; init; }
        public required ShadowlandsTravelMode Mode { get; init; }
        public required int ExpansionMask { get; init; }
        public required ShadowlandsTravelExemption[]? RingGateExemptions { get; init; }
        public required ShadowlandsTravelExemption[]? MissionGateExemptions { get; init; }
        public required RouteDocument?[]? Routes { get; init; }
    }

    sealed class RouteDocument
    {
        public required int Playfield { get; init; }
        public required IdentityType IdentityType { get; init; }
        public required uint IdentityInstance { get; init; }
        public required int TemplateId { get; init; }
        public required ShadowlandsTravelActivation Activation { get; init; }
        public required FunctionType Effect { get; init; }
        public required int[]? Arguments { get; init; }
    }
}
