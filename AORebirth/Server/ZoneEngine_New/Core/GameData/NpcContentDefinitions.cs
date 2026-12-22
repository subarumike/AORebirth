namespace ZoneEngine_New.Core.GameData;

using System.Collections.Generic;
using System.Text.Json;

using SmokeLounge.AOtomation.Messaging.GameData;

public sealed class WorldNpcDefinition
{
    public string Key { get; set; } = string.Empty;
    /// <summary>Informational provenance; never used to grant runtime permission.</summary>
    public string Provenance { get; set; } = string.Empty;
    public string ContentNpcIdentity { get; set; } = string.Empty;
    /// <summary>Zero denotes a template instantiated by a mechanic rather than world activation.</summary>
    public int PlayfieldId { get; set; }
    public int InstanceId { get; set; }
    public string Name { get; set; } = string.Empty;
    public float[] Position { get; set; } = [];
    public float[] Rotation { get; set; } = [];
    public Dictionary<int, int> Stats { get; set; } = new();
    public WorldTexture[] Textures { get; set; } = [];
    public Mesh[] Meshes { get; set; } = [];
    public bool Passive { get; set; }
    public bool PassiveRegen { get; set; } = true;
    public bool Attackable { get; set; }
    public bool TickLiving { get; set; } = true;
    public WorldNpcPresentation Presentation { get; set; } = new();
    /// <summary>Attach this vendor to one existing hash spawn, never a second actor.</summary>
    public string? VendorSpawnPoint { get; set; }
    public WorldVendorDefinition? Vendor { get; set; }
}

public sealed class WorldStandaloneShopDefinition
{
    public string Key { get; set; } = string.Empty;
    /// <summary>Informational provenance; never used to grant runtime permission.</summary>
    public string Provenance { get; set; } = string.Empty;
    public int PlayfieldId { get; set; }
    public float[] Position { get; set; } = [];
    public float[] Rotation { get; set; } = [];
    /// <summary>Original placement instance from Dynels.dat. Runtime machine identities are allocated separately.</summary>
    public int? NativeInstance { get; set; }
    public WorldVendorDefinition Vendor { get; set; } = new();
}

public sealed class WorldTexture
{
    public int Place { get; set; }
    public int Id { get; set; }
}

public sealed class WorldNpcPresentation
{
    public uint? AppearanceValue { get; set; }
    public short? Family { get; set; }
    public short? LosHeight { get; set; }
    public uint? Flags { get; set; }
    public int? Flags2 { get; set; }
    public byte[]? Unknown1 { get; set; }
    public byte? Unknown2 { get; set; }
    public byte? VisibleTitle { get; set; }
    public Texture[]? Textures { get; set; }
    public Mesh[]? Meshes { get; set; }
    public Vector3[]? Waypoints { get; set; }
}

public sealed class WorldVendorDefinition
{
    public int InstanceId { get; set; }
    public int TemplateId { get; set; }
    /// <summary>Optional sale price percentage applied to this machine's existing SellModifier stat.</summary>
    public int? SellModifier { get; set; }

    public WorldVendorStock[] Stock { get; set; } = [];
    public JsonElement? CompanionPacket { get; set; }
}

public sealed class WorldVendorStock
{
    public int Slot { get; set; }
    public int LowId { get; set; }
    public int HighId { get; set; }
    public int Quality { get; set; }
    /// <summary>When positive, an NPC purchase applies the nano uploaded by this crystal.</summary>
    public int ServiceNanoId { get; set; }

    /// <summary>The original nano uploaded by the crystal when the service applies its native recipient variant.</summary>
    public int? CrystalNanoId { get; set; }

    /// <summary>Optional shop requirement in addition to the nano's native recipient requirements.</summary>
    public int? MinimumRecipientLevel { get; set; }
}
