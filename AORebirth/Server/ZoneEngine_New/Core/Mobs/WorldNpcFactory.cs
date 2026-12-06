namespace ZoneEngine_New.Core.Mobs;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AORebirth.Core.Textures;
using AORebirth.Enums;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using SmokeLounge.AOtomation.Messaging.Messages;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Trade;

/// <summary>Projects validated editable actor content through ordinary runtime mechanics.</summary>
public static class WorldNpcFactory
{
    public static NpcCharacter Create(WorldNpcDefinition definition, IItemBuilder items, Identity? optionalIdentity = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var npc = new ContentNpcCharacter(definition, optionalIdentity ?? new Identity
            { Type = IdentityType.CanbeAffected, Instance = definition.InstanceId }, items)
        {
            Name = definition.Name, SpawnSource = SpawnSource.ContentPlacement,
            // Blue-named NPCs are friendly, non-combat NPCs and cannot be attacked.
            Attackable = definition.Attackable
                && !(definition.Stats.TryGetValue((int)CharacterStat.Flags, out int flags) && Helpers.CombatRules.IsBlueNameNpc(flags)),
            Position = new(definition.Position[0], definition.Position[1], definition.Position[2]),
            Rotation = new(definition.Rotation[0], definition.Rotation[1], definition.Rotation[2], definition.Rotation[3])
        };
        foreach (var stat in definition.Stats) npc.Stats.Set((CharacterStat)stat.Key, stat.Value);
        foreach (var texture in definition.Textures) npc.SetSpawnTexture(texture.Place, texture.Id);
        foreach (var mesh in definition.Meshes) npc.AddSpawnMesh(Clone(mesh));
        npc.Motor.RefreshFromStats();
        return npc;
    }
    public static bool TryCreateShop(WorldVendorDefinition definition, IItemTemplateCatalog catalog,
        out VendingMachine shop, out string failure, Identity? optionalIdentity = null)
        => TryCreateShop(definition, catalog, out shop, out failure, optionalIdentity, allowNanoServices: false);

    internal static bool TryCreateShop(WorldVendorDefinition definition, IItemTemplateCatalog catalog,
        out VendingMachine shop, out string failure, Identity? optionalIdentity, bool allowNanoServices)
    {
        shop = null!; failure = string.Empty;
        PlayfieldNpcContentCatalog.RequireVendor(definition);
        if (!catalog.TryGet(definition.TemplateId, out var template))
        { failure = "Missing vendor template " + definition.TemplateId; return false; }
        var slots = new List<ShopStockSlot>(definition.Stock.Length);
        foreach (var row in definition.Stock)
        {
            if (!catalog.TryGet(row.LowId, out var low) || !catalog.TryGet(row.HighId, out var high))
            {
                failure = "Missing vendor item template at slot " + row.Slot;
                return false;
            }

            bool usesNativeRecipientRequirements = false;
            if (row.ServiceNanoId > 0 && (!allowNanoServices
                || !IsValidNanoService(catalog, row, low, high, out usesNativeRecipientRequirements)
                || row.Quality < Math.Min(low.Quality, high.Quality) || row.Quality > Math.Max(low.Quality, high.Quality)
                || TradeRules.ItemValue(catalog, row.LowId, row.HighId, row.Quality) <= 0))
            {
                failure = "NPC nano service requires a priced crystal and a matching recipient effect at slot " + row.Slot;
                return false;
            }

            slots.Add(new ShopStockSlot(row.LowId, row.HighId, row.Quality, serviceNanoId: row.ServiceNanoId,
                crystalNanoId: row.CrystalNanoId ?? 0, minimumRecipientLevel: row.MinimumRecipientLevel ?? 0,
                usesNativeRecipientRequirements: usesNativeRecipientRequirements));
        }

        var machine = new VendingMachine(optionalIdentity ?? new Identity
            { Type = IdentityType.VendingMachine, Instance = definition.InstanceId }, template);
        if (definition.SellModifier is int sellModifier)
            machine.Stats.Set(CharacterStat.SellModifier, sellModifier);

        if (slots.Any(slot => slot.ServiceNanoId > 0) && (machine.CurrencyStat != CharacterStat.Cash || machine.SellModifier <= 0))
        {
            failure = "NPC nano services require a vendor that charges credits.";
            return false;
        }

        machine.Stock.SetConfiguredSnapshot(slots);
        shop = machine;
        return true;
    }
    static bool IsValidNanoService(IItemTemplateCatalog catalog, WorldVendorStock row, ItemTemplate low,
        ItemTemplate high, out bool usesNativeRecipientRequirements)
    {
        usesNativeRecipientRequirements = false;
        int crystalNanoId = row.CrystalNanoId ?? row.ServiceNanoId;
        if (!low.UploadedNanoIds().Contains(crystalNanoId) || !high.UploadedNanoIds().Contains(crystalNanoId)
            || !catalog.TryGet(row.ServiceNanoId, out var template) || !template.IsNanoProgram)
            return false;

        NanoSpell recipient = NanoSpell.From(template);
        if (row.CrystalNanoId == null)
            return NanoRuntime.IsPaidBuffTemplate(catalog, recipient);
        if (!catalog.TryGet(crystalNanoId, out var originalTemplate) || !originalTemplate.IsNanoProgram)
            return false;

        NanoSpell original = NanoSpell.From(originalTemplate);
        if (NanoRuntime.IsPaidLinkedRecipient(recipient) && IsOriginalRecipientDelivery(original, recipient.Id))
        {
            usesNativeRecipientRequirements = true;
            return true;
        }
        if (!NanoRuntime.IsPaidBuffTemplate(catalog, recipient) || !original.IsBuff || original.IsHostile || original.IsSelfOnly
            || original.DurationCentiseconds != recipient.DurationCentiseconds
            || original.NcuCost != recipient.NcuCost || original.ConsumesNcu != recipient.ConsumesNcu
            || original.StackingOrder != recipient.StackingOrder || !original.StackingLines.SequenceEqual(recipient.StackingLines)
            || original.CanCancel != recipient.CanCancel || original.RemovesOnZone != recipient.RemovesOnZone
            || original.SurvivesDeath != recipient.SurvivesDeath
            || !original.SpellList.TryGetValue(EventType.OnUse, out var originalEffects)
            || !recipient.SpellList.TryGetValue(EventType.OnUse, out var recipientEffects))
            return false;

        // The native alternative must preserve all target effects. Only an original hostile
        // nano cast on the Trader can be omitted from this recipient-only service.
        int matched = 0;
        bool omittedCasterPenalty = false;
        foreach (ItemSpell effect in originalEffects)
        {
            if (effect.Is(FunctionType.CastNano) && effect.Target == (int)ItemTarget.User
                && effect.TryReadInt(0, out int penaltyId) && catalog.TryGet(penaltyId, out var penalty)
                && penalty.IsNanoProgram && NanoSpell.From(penalty).IsHostile)
            {
                omittedCasterPenalty = true;
                continue;
            }

            if (effect.Target != (int)ItemTarget.Target || matched == recipientEffects.Count
                || !MatchesRecipientEffect(effect, recipientEffects[matched++]))
                return false;
        }

        return omittedCasterPenalty && matched == recipientEffects.Count;
    }

    // A one-shot delivery wrapper must point only to this exact native child.
    // The paid service executes the child on the buyer and never runs the team wrapper.
    static bool IsOriginalRecipientDelivery(NanoSpell original, int recipientNanoId)
        => !original.IsHostile && original.SpellList.Count == 1
            && original.SpellList.TryGetValue(EventType.OnUse, out var effects) && effects.Count == 1
            && effects[0].Is(FunctionType.TeamCastNano)
            && effects[0].Target is (int)ItemTarget.User or (int)ItemTarget.Wearer or (int)ItemTarget.Target
            && effects[0].TickCount == 1 && effects[0].TickInterval == 0 && effects[0].Requirements.Count == 0
            && effects[0].TryReadInt(0, out int childId) && childId == recipientNanoId;

    static bool MatchesRecipientEffect(ItemSpell original, ItemSpell recipient)
        => original.FunctionType == recipient.FunctionType && original.Target == recipient.Target
            && original.TickCount == recipient.TickCount && original.TickInterval == recipient.TickInterval
            && original.Arguments.SequenceEqual(recipient.Arguments)
            && original.Requirements.Select(RequirementKey).SequenceEqual(recipient.Requirements.Select(RequirementKey));

    static (int Operator, int Child, int Stat, int Target, int Value) RequirementKey(ItemRequirement requirement)
        => (requirement.Operator, requirement.ChildOperator, requirement.StatNumber, requirement.Target, requirement.Value);

    public static bool TryAttachShop(NpcCharacter npc, WorldVendorDefinition definition, IItemTemplateCatalog catalog,
        out string failure, Identity? optionalIdentity = null)
    {
        failure = string.Empty;
        if (npc is not ContentNpcCharacter content || !ReferenceEquals(content.Definition.Vendor, definition)
            || npc.IsDead || npc.Shop != null) { failure = "NPC shop definition is unbound, already attached, or actor is dead."; return false; }
        if (!TryCreateShop(definition, catalog, out var shop, out failure, optionalIdentity)) return false;
        shop.Playfield = npc.Playfield; shop.Position = npc.Position; shop.Rotation = npc.Rotation;
        int flags = npc.Stats.GetOrZero(CharacterStat.Flags);
        npc.AttachShop(shop); npc.Stats.Set(CharacterStat.Flags, flags);
        return true;
    }
    static Mesh Clone(Mesh mesh) => new() { Position = mesh.Position, Id = mesh.Id, Layer = mesh.Layer, OverrideTextureId = mesh.OverrideTextureId };

    internal static WorldNpcDefinition? DefinitionFor(NpcCharacter npc) => (npc as ContentNpcCharacter)?.Definition;

    sealed class ContentNpcCharacter(WorldNpcDefinition definition, Identity identity, IItemBuilder items) : NpcCharacter(identity, items)
    {
        internal WorldNpcDefinition Definition => definition;
        protected override bool UsesPassiveRegen => definition.PassiveRegen;
        public override void Rebase() { if (!definition.Passive) base.Rebase(); }
        public override void RebaseWeapons() { if (!definition.Passive) base.RebaseWeapons(); }
        public override void StartFighting(Identity target, byte action) { if (!definition.Passive) base.StartFighting(target, action); }
        protected override void TickCombat(double deltaTime) { if (!definition.Passive) base.TickCombat(deltaTime); }
        public override void Tick(double deltaTime) { if (definition.TickLiving || IsDead) base.Tick(deltaTime); }
        public override IEnumerable<MessageBody> BuildSpawnCompanionMessages()
        {
            if (definition.Vendor?.CompanionPacket is not { } packet)
            {
                foreach (var message in base.BuildSpawnCompanionMessages()) yield return message;
                yield break;
            }
            if (Shop is not { } shop || IsDead || Playfield == null) yield break;
            var projection = packet.Deserialize<VendingMachineFullUpdateMessage>(new JsonSerializerOptions
                { PropertyNameCaseInsensitive = true, IncludeFields = true })
                ?? throw new InvalidOperationException("Invalid vendor companion packet.");
            projection.Identity = shop.Identity; projection.NpcIdentity = Identity; projection.PlayfieldId = Playfield.ClientPlayfieldId;
            yield return projection;
            if (BuildKnubotStatMessage() is { } knubot) yield return knubot;
        }
        public override SimpleCharFullUpdateMessage BuildSpawnMessage()
        {
            var result = base.BuildSpawnMessage(); var view = definition.Presentation;
            if (view.AppearanceValue is { } appearance) result.Appearance.Value = appearance;
            if (view.Family is { } family) result.CharacterInfo = new SimpleNpcInfo { Family = family, LosHeight = view.LosHeight ?? 0 };
            if (view.Flags is { } flags) { result.AdditionalFlags = (SimpleCharFullUpdateFlags)flags; result.SuppressedFlags = ~(SimpleCharFullUpdateFlags)flags; }
            if (view.Flags2 is { } flags2) result.Flags2 = flags2;
            if (view.Unknown1 != null) result.Unknown1 = view.Unknown1.ToArray();
            if (view.Unknown2 is { } unknown2) result.Unknown2 = unknown2;
            if (view.VisibleTitle is { } title) result.VisibleTitle = title;
            if (view.Textures != null) result.Textures = view.Textures.Select(t => new Texture { Place = t.Place, Id = t.Id, Unknown = t.Unknown }).ToArray();
            if (view.Meshes != null) result.Meshes = view.Meshes.Select(Clone).ToArray();
            if (view.Waypoints != null) result.Waypoints = view.Waypoints.Select(p => new Vector3 { X = p.X, Y = p.Y, Z = p.Z }).ToArray();
            return result;
        }
    }
}
