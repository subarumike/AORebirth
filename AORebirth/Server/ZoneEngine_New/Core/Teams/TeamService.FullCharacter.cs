namespace ZoneEngine_New.Core.Teams
{
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    using SmokeLounge.AOtomation.Messaging.GameData;

    using ZoneEngine_New.Core.Entities;

    public sealed partial class TeamService
    {
        const int FullCharacterInTeam = 1;
        const int FullCharacterInRaid = 2;
        internal const int TeamMemberLimit = 6;
        const int RaidTeamLists = 6;

        /// <summary>
        /// FullCharacter's team block (Gamecode.dll FUN_10073ba7), read every time the client enters a playfield. Live sends
        /// it filled (capture 2026-10-27T15:40:05Z: flags 3, the leader 50000:71A9545B, raid team 0, then six lists with
        /// the two members in the first), and the client rebuilds its team and raid windows from it; sent empty, a zone
        /// dropped the raid. <paramref name="flags"/>: bit 0 in a team, bit 1 a raid. Empty when not in a team.
        /// </summary>
        public byte[] BuildFullCharacterTeam(Player viewer, out int flags)
        {
            lock (_sync)
            {
                flags = 0;
                if (!_membership.TryGetValue(viewer.Identity.Instance, out Team? team))
                    return [];

                flags = FullCharacterInTeam | (team.IsRaid ? FullCharacterInRaid : 0);
                using var stream = new MemoryStream();
                // Live 20261104T005758Z zoning: another raid subgroup has no ordinary-team leader in this field.
                WriteIdentity(stream, !team.IsRaid || RaidListOf(team, viewer.Identity.Instance) == RaidListOf(team, team.Leader)
                    ? CharacterIdentity(team.Leader) : Identity.None);
                IReadOnlyList<int> roster = ClientRoster(team, viewer.Identity.Instance);
                if (!team.IsRaid)
                {
                    WriteMembers(stream, viewer, roster);
                    return stream.ToArray();
                }

                // A member without a raid team is listed with the first, as live lists an unsorted raid.
                var lists = new List<int>[RaidTeamLists];
                for (int i = 0; i < lists.Length; i++)
                    lists[i] = new List<int>();
                foreach (int id in roster)
                    lists[RaidListOf(team, id)].Add(id);

                WriteInt(stream, RaidListOf(team, viewer.Identity.Instance));
                foreach (List<int> members in lists)
                    WriteMembers(stream, viewer, members);
                return stream.ToArray();
            }
        }

        static int RaidListOf(Team team, int characterId)
            => team.RaidTeamIndex.GetValueOrDefault(characterId, -1) is int index and >= 0 and < RaidTeamLists ? index : 0;

        static int AvailableGroup(Team team)
        {
            if (!team.IsRaid) return team.Members.Count < TeamMemberLimit ? 0 : -1;

            System.Span<int> counts = stackalloc int[RaidTeamLists];
            counts.Clear();
            foreach (int id in team.Members)
                counts[RaidListOf(team, id)]++;
            for (int group = 0; group < counts.Length; group++)
                if (counts[group] < TeamMemberLimit) return group;
            return -1;
        }

        // World can restore a group formed before the limits were enforced. Keep all its members authoritative
        // and transmit at most six rows per subgroup to each viewer, including their own row and the leader.
        static IReadOnlyList<int> ClientRoster(Team team, int viewerId)
        {
            if (team.Members.Count <= TeamMemberLimit) return team.Members;

            System.Span<int> counts = stackalloc int[RaidTeamLists];
            counts.Clear();
            foreach (int id in team.Members)
                counts[team.IsRaid ? RaidListOf(team, id) : 0]++;
            bool oversized = false;
            foreach (int count in counts)
                oversized |= count > TeamMemberLimit;
            if (!oversized) return team.Members;

            counts.Clear();
            counts[team.IsRaid ? RaidListOf(team, viewerId) : 0]++;
            if (team.Leader != viewerId)
                counts[team.IsRaid ? RaidListOf(team, team.Leader) : 0]++;

            var roster = new List<int>();
            foreach (int id in team.Members)
            {
                int group = team.IsRaid ? RaidListOf(team, id) : 0;
                if (id == viewerId || id == team.Leader)
                {
                    roster.Add(id);
                }
                else if (counts[group] < TeamMemberLimit)
                {
                    roster.Add(id);
                    counts[group]++;
                }
            }
            return roster;
        }

        /// <summary>
        /// A 3F1 count, then per member: Identity, short-length name, int organization, byte side, short level, short
        /// profession. The client drops the whole packet for an entry that is not 50000-typed, has no name, a side above 7,
        /// a level above 999 or a profession above 15 (FUN_101260bd), so a member without a known row is left out. Only
        /// the viewer's own organization and side are read here: other members' stats belong to their own playfield.
        /// </summary>
        void WriteMembers(MemoryStream stream, Player viewer, IReadOnlyList<int> members)
        {
            var rows = new List<(int Id, MemberData Data)>();
            foreach (int id in members)
            {
                if (TryLevel(id, out _) && DataOf(id) is { Name.Length: > 0 } data)
                    rows.Add((id, data));
            }

            WriteInt(stream, (rows.Count + 1) * 0x3F1);
            foreach ((int id, MemberData data) in rows)
            {
                bool self = id == viewer.Identity.Instance;
                WriteIdentity(stream, CharacterIdentity(id));
                byte[] name = Encoding.Latin1.GetBytes(data.Name);
                WriteShort(stream, (short)name.Length);
                stream.Write(name);
                WriteInt(stream, self ? viewer.Stats.GetOrZero(CharacterStat.Clan) : 0);
                stream.WriteByte((byte)(self ? System.Math.Clamp(viewer.Stats.GetOrZero(CharacterStat.Side), 0, 7) : 0));
                WriteShort(stream, (short)data.Level);
                WriteShort(stream, (short)data.Profession);
            }
        }

        static void WriteIdentity(MemoryStream stream, Identity identity)
        {
            WriteInt(stream, (int)identity.Type);
            WriteInt(stream, identity.Instance);
        }

        static void WriteInt(MemoryStream stream, int value)
        {
            System.Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(bytes, value);
            stream.Write(bytes);
        }

        static void WriteShort(MemoryStream stream, short value)
        {
            System.Span<byte> bytes = stackalloc byte[2];
            BinaryPrimitives.WriteInt16BigEndian(bytes, value);
            stream.Write(bytes);
        }
    }
}
