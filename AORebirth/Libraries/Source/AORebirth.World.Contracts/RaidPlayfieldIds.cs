namespace AORebirth.World.Contracts;

/// <summary>Maps a private raid's persisted playfield identity to its native client resource.</summary>
public static class RaidPlayfieldIds
{
    private const int First = 0x00010000;
    public const int MaximumResource = 8192;
    public const int SlotsPerResource = 128;

    public static bool TryGetResource(int identity, out int resource)
    {
        if (identity < First || identity >= First + MaximumResource * SlotsPerResource)
        {
            resource = 0;
            return false;
        }

        resource = (identity - First) / SlotsPerResource + 1;
        return true;
    }

    public static int Create(int resource, int slot) => First + (resource - 1) * SlotsPerResource + slot;

    public static int ToClientId(int identity) => TryGetResource(identity, out int resource) ? resource : identity;
}
