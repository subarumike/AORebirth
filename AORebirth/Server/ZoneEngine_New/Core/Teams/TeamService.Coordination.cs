namespace ZoneEngine_New.Core.Teams
{
    using System;
    using System.Linq;

    using ZoneEngine_New.Core.Entities;

    public sealed partial class TeamService
    {
        readonly Func<long> _coordinationClock;

        // World owns ranks when connected. The local authority exists for standalone development and tools.
        internal void AdvanceTeamLevels()
        {
            if (_world != null) return;

            lock (_sync)
            {
                if (_stopped) return;
                long now = _coordinationClock();
                foreach (Team team in _membership.Values.Distinct())
                {
                    if (!team.Coordination.Advance(now)) continue;
                    foreach (int id in team.Members)
                        if (_players.TryGetValue(id, out Player? viewer)) QueueRoster(viewer);
                }
            }
        }
    }
}
