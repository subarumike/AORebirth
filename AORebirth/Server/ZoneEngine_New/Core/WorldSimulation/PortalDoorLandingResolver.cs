namespace ZoneEngine_New.Core.WorldSimulation
{
    using System;
    using System.Collections;
    using System.Collections.Generic;

    using AODB.Common.RDBObjects;

    using AORebirth.Core.GameData;
    using AORebirth.Enums;

    using SmokeLounge.AOtomation.Messaging.GameData;

    using ZoneEngine_New.Core.Entities;
    using ZoneEngine_New.Core.GameData;

    using AodbEventType = AODB.Common.Enums.EventType;
    using AodbFunctionOperator = AODB.Common.Enums.FunctionOperator;
    using AodbFunctionType = AODB.Common.Enums.FunctionType;
    using Quaternion = AORebirth.Core.Vector.Quaternion;
    using Vector3 = AORebirth.Core.Vector.Vector3;

    /// <summary>How a portal's landing coordinate is looked up in the destination playfield.</summary>
    public enum PortalLandingKind
    {
        /// <summary>Stand in front of a specific door dynel. Used by TeleportProxy.</summary>
        DoorDynel,

        /// <summary>Stand beside a numbered line in Destinations.dat. Used by LineTeleport.</summary>
        DestinationLine,

        /// <summary>Stand on a numbered line in Destinations.dat with optional clearance. Used by TeleportProxy2.</summary>
        DestinationMidpoint,

        /// <summary>Stand at the coordinates the function names. Used by Teleport.</summary>
        Coordinates,

        /// <summary>Stand in front of the door whose placement owns the destination ExitInstance.</summary>
        ExitSlot
    }

    /// <summary>
    /// The door a character walked in through, so an exit proxy can send them back out of it. This
    /// is the pair of return stats legacy keeps on the character rather than anything static.
    /// </summary>
    public readonly record struct ProxyReturn
    {
        public int PlayfieldId { get; init; }

        public int DoorInstance { get; init; }

        public bool IsSet => PlayfieldId > 0 && DoorInstance != 0;

        internal void Apply(Player player)
        {
            player.Stats.Set(CharacterStat.ExternalPlayfieldInstance, PlayfieldId, StatDetail.Base, dirty: true);
            player.Stats.Set(CharacterStat.ExternalDoorInstance, DoorInstance, StatDetail.Base, dirty: true);
            player.SaveState.MarkDirty();
        }
    }

    /// <summary>Where a portal sends a character, as read out of Dynels.dat.</summary>
    public readonly record struct PortalDestination
    {
        /// <summary>Destination playfield, or 0 meaning the door's own playfield.</summary>
        public int PlayfieldId { get; init; }

        public PortalLandingKind Kind { get; init; }

        /// <summary>The authored slot number, separate from the destination model and door identity.</summary>
        public int ExitSlot { get; init; }

        /// <summary>Target door instance when <see cref="Kind"/> is DoorDynel.</summary>
        public int DoorInstance { get; init; }

        /// <summary>Destinations.dat key when <see cref="Kind"/> is DestinationLine.</summary>
        public byte DestinationIndex { get; init; }

        /// <summary>
        /// LineTeleport's packed Destinations.dat key, <c>(index &lt;&lt; 16) | playfieldId</c>, as it
        /// appears in the function arguments. The intrazone N3Teleport echoes it in Playfield2.
        /// </summary>
        public int DestinationKey { get; init; }

        /// <summary>How far in front of the target door to place the character.</summary>
        public float DoorClearance { get; init; }

        /// <summary>Where the character lands when <see cref="Kind"/> is Coordinates.</summary>
        public Vector3? Landing { get; init; }

        /// <summary>
        /// True when the destination door becomes a way back out. Only TeleportProxy does this;
        /// TeleportProxy2 clears the return instead, so its destinations are one-way.
        /// </summary>
        public bool RecordsReturn { get; init; }
    }

    /// <summary>
    /// Reads playfield-to-playfield door portals out of Dynels.dat and resolves where they land.
    /// <para>
    /// The two teleport functions a walk-in door can carry resolve their landing from entirely
    /// different data, so the function type decides the lookup:
    /// </para>
    /// <list type="bullet">
    /// <item><b>TeleportProxy</b> / <b>TeleportProxy2</b> name a door directly:
    /// <c>{IdentityType.PlayfieldDoor, destPlayfieldId, destDoorIndex, sourceDoorInstance}</c>. The
    /// target is the dynel <c>0xC0000000 | destPlayfieldId | (destDoorIndex &lt;&lt; 16)</c> in the
    /// destination playfield, and the character is placed
    /// <see cref="ProxyEntryDoorClearance"/> (or <see cref="Proxy2EntryDoorClearance"/>) units in
    /// front of it along its heading — landing on the door itself puts you inside its frame. A
    /// TeleportProxy2 whose full argument list names a destination line lands on that line's
    /// midpoint with the destination's configured normal clearance.</item>
    /// <item><b>LineTeleport</b> names a <em>destination line</em>, not a door:
    /// <c>{IdentityType.Playfield3, packed, destPlayfieldId}</c>, where the Destinations.dat key is
    /// <c>packed &gt;&gt; 16</c> and a <c>destPlayfieldId</c> of 0 means the door's own playfield.
    /// The landing is offset to the left of the midpoint by the configured clearance,
    /// defaulting to <see cref="LineLandingOffset"/>.</item>
    /// <item><b>Teleport</b> names the landing outright: <c>{x, y, z, destPlayfieldId}</c>.</item>
    /// </list>
    /// <para>
    /// The low 16 bits of <c>packed</c> happen to repeat the destination playfield, which makes the
    /// two layouts look interchangeable on most records; they are not, because the index means a
    /// door in one and a destination line in the other. Any other destination type (whompas,
    /// apartments) is resolved from server state at runtime and is not baked as a static portal.
    /// </para>
    /// </summary>
    public static class PortalDoorLandingResolver
    {
        /// <summary>Forward clearance TeleportProxy leaves in front of the destination door.</summary>
        public const float ProxyEntryDoorClearance = 5.0f;

        /// <summary>TeleportProxy2 uses a tighter clearance than TeleportProxy.</summary>
        public const float Proxy2EntryDoorClearance = 2.5f;

        /// <summary>Clearance an exit proxy leaves in front of the door it puts you back out of.</summary>
        public const float ExitDoorClearance = 2.5f;

        /// <summary>Sideways offset LineTeleport leaves from its destination line.</summary>
        public const float LineLandingOffset = 4.0f;

        /// <summary>Events raised when a character walks into a door rather than using it.</summary>
        static readonly AodbEventType[] WalkInEvents = [AodbEventType.OnEnter, AodbEventType.OnCollide];

        static readonly (AodbFunctionType Function, float Clearance, bool RecordsReturn)[] ProxyFunctions =
        [
            (AodbFunctionType.TeleportProxy, ProxyEntryDoorClearance, true),
            (AodbFunctionType.TeleportProxy2, Proxy2EntryDoorClearance, false)
        ];

        /// <summary>
        /// Reads the static playfield portal a dynel exposes on walk-in, if it has one.
        /// </summary>
        public static bool TryReadPortal(PlayfieldDynel? dynel, out PortalDestination destination)
        {
            destination = default;
            if (dynel?.Modifiers == null)
                return false;

            for (int i = 0; i < WalkInEvents.Length; i++)
            {
                if (!dynel.Modifiers.TryGetValue(WalkInEvents[i], out Modifier? modifier)
                    || modifier?.Modifiers == null)
                    continue;

                if (TryReadProxyPortal(modifier, allowExitSlot: true, out destination)
                    || TryReadLinePortal(modifier, out destination)
                    || TryReadCoordinatePortal(modifier, out destination))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Reads a TeleportProxy a door carries on <see cref="AodbEventType.OnTargetInVicinity"/> instead of walk-in
        /// (566 door C0070236 into 1137, 655 door C000028F into 1702). Such a door is not a walk-in portal: it fires
        /// through its vicinity pad, but it records a return and so leads into a per-door interior instance exactly
        /// as a walk-in TeleportProxy does.
        /// </summary>
        public static bool TryReadVicinityProxy(PlayfieldDynel? dynel, out PortalDestination destination)
        {
            destination = default;
            return dynel?.Modifiers != null
                && dynel.Modifiers.TryGetValue(AodbEventType.OnTargetInVicinity, out Modifier? modifier)
                && modifier?.Modifiers != null
                && TryReadProxyPortal(modifier, allowExitSlot: false, out destination);
        }

        /// <summary>
        /// Reads a TeleportProxy / TeleportProxy2 argument list of the form
        /// <c>{PlayfieldDoor, destPlayfieldId, destDoorIndex, ...}</c>. A list that continues
        /// <c>{..., Playfield3, (destinationIndex &lt;&lt; 16) | destPlayfieldId, ...}</c> names a
        /// Destinations.dat line in the destination playfield, which is where the character lands
        /// instead of the door. A line landing has no door to walk back out of, so it never
        /// records a return.
        /// </summary>
        public static bool TryParseProxyDestination(
            IList? arguments,
            float clearance,
            bool recordsReturn,
            out PortalDestination destination)
        {
            destination = default;
            if (arguments == null
                || arguments.Count < 3
                || ToInt(arguments[0]) != (int)IdentityType.PlayfieldDoor)
                return false;

            int playfieldId = ToInt(arguments[1]);
            int doorIndex = ToInt(arguments[2]);
            if (!IsAddressable(playfieldId, doorIndex) || playfieldId <= 0)
                return false;

            bool namesLine = TryReadProxyDestinationLine(arguments, playfieldId, out byte lineIndex);
            destination = new PortalDestination
            {
                PlayfieldId = playfieldId,
                Kind = namesLine ? PortalLandingKind.DestinationMidpoint : PortalLandingKind.DoorDynel,
                DoorInstance = ToDoorInstance(playfieldId, doorIndex),
                DestinationIndex = lineIndex,
                DestinationKey = namesLine ? ToInt(arguments[5]) : 0,
                DoorClearance = clearance,
                RecordsReturn = recordsReturn && !namesLine
            };
            return true;
        }

        static bool TryReadProxyDestinationLine(IList arguments, int playfieldId, out byte lineIndex)
        {
            lineIndex = 0;
            if (arguments.Count < 6 || ToInt(arguments[4]) != (int)IdentityType.Playfield3)
                return false;

            uint packed = unchecked((uint)ToInt(arguments[5]));
            uint index = packed >> 16;
            if ((packed & 0xFFFFu) != (uint)playfieldId || index < 1 || index > byte.MaxValue)
                return false;

            lineIndex = (byte)index;
            return true;
        }

        internal static bool TryParseExitSlotDestination(IList? arguments, out PortalDestination destination)
        {
            destination = default;
            if (arguments?.Count != 6
                || arguments[0] is not int modelType || modelType != (int)IdentityType.Playfield1
                || arguments[1] is not int playfieldId
                || arguments[2] is not 0 || arguments[3] is not 0
                || arguments[4] is not int localizerType || localizerType != (int)IdentityType.PlayfieldExitSlot
                || arguments[5] is not int slot)
                return false;

            // Invalid numbers still identify this format. They must not fall through to a recorded return.
            destination = new PortalDestination
            {
                PlayfieldId = playfieldId,
                Kind = PortalLandingKind.ExitSlot,
                ExitSlot = slot,
                DoorClearance = ExitDoorClearance
            };
            return true;
        }

        /// <summary>Reads the entrance number registered by the door's own placement.</summary>
        internal static int ReadExitSlot(PlayfieldDynel door)
        {
            if (door.Blob == null || door.Blob.Length <= 12)
                return 0;

            try
            {
                DynelBlob blob = new ItemBase().ReadDynelBlob(door.Blob);
                foreach (KeyValuePair<int, int> stat in blob.AppliedStats)
                {
                    if (stat.Key == (int)CharacterStat.ExitInstance)
                        return stat.Value;
                }
            }
            catch (Exception)
            {
                // An unreadable placement contributes no entrance number.
            }

            return 0;
        }

        internal static bool TryResolveExitSlotLanding(
            PlayfieldGeometryData geometry, int slot, float clearance,
            out int doorInstance, out Vector3 landing, out Quaternion heading, out string? failure)
        {
            doorInstance = 0;
            landing = default!;
            heading = default!;
            if (slot <= 0)
            {
                failure = "exit slot must be positive";
                return false;
            }

            PlayfieldDynel? anchor = null;
            if (geometry.Dynels?.Dynels is { } dynels)
            {
                foreach (PlayfieldDynel dynel in dynels)
                {
                    if (dynel.IdentityType != (int)IdentityType.Door || ReadExitSlot(dynel) != slot)
                        continue;

                    if (anchor != null)
                    {
                        failure = $"multiple destination doors ({anchor.IdentityInstance:X8}, {dynel.IdentityInstance:X8})";
                        return false;
                    }

                    anchor = dynel;
                }
            }

            if (anchor == null)
            {
                failure = "no destination door with this placed ExitInstance";
                return false;
            }

            ReadDoorPose(anchor, clearance, out landing, out heading);
            if (!float.IsFinite(landing.xf) || !float.IsFinite(landing.yf) || !float.IsFinite(landing.zf)
                || !float.IsFinite(heading.xf) || !float.IsFinite(heading.yf)
                || !float.IsFinite(heading.zf) || !float.IsFinite(heading.wf)
                || (heading.xf == 0 && heading.yf == 0 && heading.zf == 0 && heading.wf == 0))
            {
                failure = $"door {anchor.IdentityInstance:X8} has an invalid landing pose";
                return false;
            }

            failure = null;
            doorInstance = anchor.IdentityInstance;
            return true;
        }

        /// <summary>
        /// Finds the destination door in <paramref name="geometry"/> and reports where it puts the
        /// arriving character: <paramref name="clearance"/> units out along the door's heading. A
        /// dynel instance is only unique per identity type — playfield 3084 has a Terminal, a
        /// MailTerminal and a Door all numbered <c>0xC0010C0C</c> — so only
        /// <see cref="IdentityType.Door"/> is considered, matching the legacy door lookup.
        /// </summary>
        public static bool TryResolveDoorLanding(
            PlayfieldGeometryData? geometry,
            int doorInstance,
            float clearance,
            out Vector3 landing)
            => TryResolveLandingForType(
                geometry,
                doorInstance,
                (int)IdentityType.Door,
                clearance,
                out landing,
                out _);

        /// <summary>
        /// Resolves a TeleportProxy2 OnUse landing. Grid enter terminals pack a PlayfieldDoor
        /// destination instance that is often a <see cref="IdentityType.Terminal"/> on the
        /// destination playfield (not a Door), so Terminal is tried after Door.
        /// </summary>
        public static bool TryResolveProxyLanding(
            PlayfieldGeometryData? geometry,
            int destinationInstance,
            float clearance,
            out Vector3 landing,
            out Quaternion heading)
        {
            if (TryResolveLandingForType(
                    geometry,
                    destinationInstance,
                    (int)IdentityType.Door,
                    clearance,
                    out landing,
                    out heading))
                return true;

            return TryResolveLandingForType(
                geometry,
                destinationInstance,
                (int)IdentityType.Terminal,
                clearance,
                out landing,
                out heading);
        }

        /// <summary>
        /// Places the character <paramref name="clearance"/> units in front of an anchor along its
        /// heading (Z-forward). Used by door and terminal proxy landings.
        /// </summary>
        public static Vector3 LandingInFront(Vector3 position, Quaternion heading, float clearance)
        {
            var forward = (Vector3)heading.RotateVector3(Vector3.AxisZ);
            return new Vector3(
                position.x + (forward.x * clearance),
                position.y,
                position.z + (forward.z * clearance));
        }

        public static bool TryResolveDoorLanding(PlayfieldGeometryData? geometry, int doorInstance,
            float clearance, out Vector3 landing, out Quaternion heading)
            => TryResolveLandingForType(geometry, doorInstance, (int)IdentityType.Door, clearance, out landing, out heading);

        static bool TryResolveLandingForType(
            PlayfieldGeometryData? geometry,
            int destinationInstance,
            int identityType,
            float clearance,
            out Vector3 landing,
            out Quaternion heading)
        {
            landing = default!;
            heading = default!;
            List<PlayfieldDynel>? dynels = geometry?.Dynels?.Dynels;
            if (dynels == null)
                return false;

            for (int i = 0; i < dynels.Count; i++)
            {
                PlayfieldDynel dynel = dynels[i];
                if (dynel.IdentityInstance != destinationInstance || dynel.IdentityType != identityType)
                    continue;

                ReadDoorPose(dynel, clearance, out landing, out heading);
                return true;
            }

            return false;
        }

        static void ReadDoorPose(PlayfieldDynel dynel, float clearance, out Vector3 landing, out Quaternion heading)
        {
            heading = new Quaternion(dynel.Heading.X, dynel.Heading.Y, dynel.Heading.Z, dynel.Heading.W);
            var position = new Vector3(dynel.Position.X, dynel.Position.Y, dynel.Position.Z);
            landing = LandingInFront(position, heading, clearance);
        }

        /// <summary>
        /// Resolves a LineTeleport landing: the midpoint of the destination line, offset to its left
        /// so the character does not stand on the line itself. Y comes from the line rather than the
        /// character, because a LineTeleport can change floor height.
        /// </summary>
        public static bool TryResolveLineLanding(
            DestinationsCatalog destinations,
            int playfieldId,
            byte destinationIndex,
            out Vector3 landing)
            => TryResolveLineLanding(destinations, playfieldId, destinationIndex, out landing, out _);

        /// <summary>Faces an explicit LineTeleport arrival along its existing offset away from the line.</summary>
        public static bool TryResolveLineLanding(
            DestinationsCatalog destinations,
            int playfieldId,
            byte destinationIndex,
            out Vector3 landing,
            out Quaternion heading,
            PlayfieldMetaData? metadata = null)
            => TryResolveLine(destinations, playfieldId, destinationIndex, LineLandingOffset, metadata, out landing, out heading);

        /// <summary>
        /// Resolves a TeleportProxy2 destination line landing: use the configured normal clearance
        /// from the midpoint, facing the same way a LineTeleport arrival would.
        /// </summary>
        public static bool TryResolveMidpointLanding(
            DestinationsCatalog destinations,
            int playfieldId,
            byte destinationIndex,
            out Vector3 landing,
            out Quaternion heading,
            PlayfieldMetaData? metadata = null)
            => TryResolveLine(destinations, playfieldId, destinationIndex, 0f, metadata, out landing, out heading);

        static bool TryResolveLine(
            DestinationsCatalog destinations,
            int playfieldId,
            byte destinationIndex,
            float offset,
            PlayfieldMetaData? metadata,
            out Vector3 landing,
            out Quaternion heading)
        {
            ArgumentNullException.ThrowIfNull(destinations);
            landing = default!;
            heading = default!;
            if (!destinations.TryGetDestination(playfieldId, destinationIndex, out PlayfieldDestination? line)
                || line == null)
                return false;

            if (metadata?.DestinationLineClearances is { } configured
                && configured.TryGetValue(destinationIndex, out float clearance))
            {
                // The index is local to this destination. A different resource's line cannot authorize a landing.
                if (metadata.PlayfieldId != playfieldId || line.DestinationId != ((destinationIndex << 16) | playfieldId)
                    || !float.IsFinite(clearance) || clearance < 0f)
                    return false;
                offset = clearance;
            }

            float spanX = line.EndX - line.StartX;
            float spanZ = line.EndZ - line.StartZ;
            float newX = (spanX * 0.5f) + line.StartX;
            float newZ = (spanZ * 0.5f) + line.StartZ;

            float length = MathF.Sqrt((spanX * spanX) + (spanZ * spanZ));
            if (length <= 1e-4f)
                return false;

            newX -= spanZ / length * offset;
            newZ += spanX / length * offset;

            landing = new Vector3(newX, line.EndY, newZ);
            // Match CharacterMotor's yaw convention: local +Z faces the destination-line normal.
            float halfYaw = MathF.Atan2(-spanZ, spanX) * 0.5f;
            heading = new Quaternion(0, MathF.Sin(halfYaw), 0, MathF.Cos(halfYaw));
            return true;
        }

        static bool TryReadProxyPortal(Modifier modifier, bool allowExitSlot, out PortalDestination destination)
        {
            destination = default;
            for (int i = 0; i < ProxyFunctions.Length; i++)
            {
                (AodbFunctionType function, float clearance, bool recordsReturn) = ProxyFunctions[i];
                if (!TryGetArgumentSets(modifier, function, out List<Dictionary<AodbFunctionOperator, object>>? sets))
                    continue;

                for (int s = 0; s < sets!.Count; s++)
                {
                    if (!TryGetArgumentList(sets[s], out IList? values))
                        continue;

                    if (TryParseProxyDestination(values, clearance, recordsReturn, out destination)
                        || (allowExitSlot && function == AodbFunctionType.TeleportProxy
                            && TryParseExitSlotDestination(values, out destination)))
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Reads a LineTeleport argument list of the form
        /// <c>{Playfield3, packed, destPlayfieldId}</c>. A playfield of 0 means the dynel's own
        /// playfield. The destination line index is <c>packed &gt;&gt; 16</c>.
        /// </summary>
        public static bool TryParseLineDestination(IList? arguments, out PortalDestination destination)
        {
            destination = default;
            if (arguments == null
                || arguments.Count < 3
                || ToInt(arguments[0]) != (int)IdentityType.Playfield3)
                return false;

            uint packed = unchecked((uint)ToInt(arguments[1]));
            int playfieldId = ToInt(arguments[2]);
            if (playfieldId < 0)
                return false;

            destination = new PortalDestination
            {
                PlayfieldId = playfieldId,
                Kind = PortalLandingKind.DestinationLine,
                DestinationIndex = (byte)(packed >> 16),
                DestinationKey = unchecked((int)packed)
            };
            return true;
        }

        static bool TryReadLinePortal(Modifier modifier, out PortalDestination destination)
        {
            destination = default;
            if (!TryGetArgumentSets(
                    modifier,
                    AodbFunctionType.LineTeleport,
                    out List<Dictionary<AodbFunctionOperator, object>>? sets))
                return false;

            for (int s = 0; s < sets!.Count; s++)
            {
                if (!TryGetArgumentList(sets[s], out IList? values))
                    continue;

                if (TryParseLineDestination(values, out destination))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Reads a Teleport argument list of the form <c>{x, y, z, destPlayfieldId}</c>, as on 7013's "Exit to
        /// Borealis" door: <c>{685, 67, 590, 800}</c>. Only a named other playfield is a portal; a playfield of 0
        /// (this one) moves within the zone and is not baked.
        /// </summary>
        public static bool TryParseCoordinateDestination(IList? arguments, out PortalDestination destination)
        {
            destination = default;
            if (arguments == null || arguments.Count < 4)
                return false;

            int playfieldId = ToInt(arguments[3]);
            if (playfieldId <= 0 || playfieldId > 0xFFFF)
                return false;

            destination = new PortalDestination
            {
                PlayfieldId = playfieldId,
                Kind = PortalLandingKind.Coordinates,
                Landing = new Vector3(ToInt(arguments[0]), ToInt(arguments[1]), ToInt(arguments[2]))
            };
            return true;
        }

        static bool TryReadCoordinatePortal(Modifier modifier, out PortalDestination destination)
        {
            destination = default;
            if (!TryGetArgumentSets(
                    modifier,
                    AodbFunctionType.Teleport,
                    out List<Dictionary<AodbFunctionOperator, object>>? sets))
                return false;

            for (int s = 0; s < sets!.Count; s++)
            {
                if (!TryGetArgumentList(sets[s], out IList? values))
                    continue;

                if (TryParseCoordinateDestination(values, out destination))
                    return true;
            }

            return false;
        }

        static bool TryGetArgumentSets(
            Modifier modifier,
            AodbFunctionType function,
            out List<Dictionary<AodbFunctionOperator, object>>? sets)
            => modifier.Modifiers.TryGetValue(function, out sets) && sets != null;

        static bool TryGetArgumentList(Dictionary<AodbFunctionOperator, object>? arguments, out IList? values)
        {
            values = null;
            if (arguments == null || !arguments.TryGetValue(AodbFunctionOperator.Arg1, out object? raw))
                return false;

            values = raw as IList;
            return values != null;
        }

        // The door instance packs the playfield id into the low 16 bits and the index above it, so
        // anything wider than that is not a playfield id.
        static bool IsAddressable(int playfieldId, int index)
            => playfieldId >= 0 && playfieldId <= 0xFFFF && index >= 0 && index <= 0xFF;

        static int ToDoorInstance(int playfieldId, int index)
            => unchecked((int)(0xC0000000u | (uint)playfieldId | ((uint)index << 16)));

        static int ToInt(object? raw)
        {
            return raw switch
            {
                int i => i,
                short s => s,
                long l => (int)l,
                byte b => b,
                uint u => unchecked((int)u),
                float f => (int)f,
                _ => 0
            };
        }
    }
}
