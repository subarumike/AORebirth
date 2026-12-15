namespace ZoneEngine_New.Core.Characters;

using System;
using System.Linq;
using System.Text;

using AORebirth.Interfaces.Persistence.Characters;
using SmokeLounge.AOtomation.Messaging.GameData;

using ZoneEngine_New.Core.Entities;

/// <summary>One observed, eligible FIFO head per player. All access is on the owning tick.</summary>
internal sealed class WorldKillXpDiagnostics
{
    internal const int StallMilliseconds = 60_000;
    private WorldKillXpPending? _head;
    private int _batchRemaining;
    private int _failures;
    private long _since;
    private bool _reported;

    internal bool HasHead => _head != null;

    internal void Observe(WorldKillXpPending head, int batchRemaining, long now)
    {
        if (_head?.QueueId != head.QueueId || _head.OperationId != head.OperationId)
        {
            _since = now;
            _failures = 0;
            _reported = false;
        }
        _head = head;
        _batchRemaining = batchRemaining;
    }

    internal void Reset() => _head = null;

    internal string Failure(Player player, string stage, int attempts, long now)
    {
        _failures += attempts;
        string kind = _failures >= 2 ? "WORLD_KILL_XP_REPEATED_FAILURE" : "WORLD_KILL_XP_FAILURE";
        return Describe(player, kind, stage, now);
    }

    internal string? CheckStall(Player player, bool eligible, long now)
    {
        if (!eligible)
        {
            Reset();
            return null;
        }
        if (_head == null || _reported || now - _since < StallMilliseconds)
            return null;

        _reported = true;
        return Describe(player, "WORLD_KILL_XP_STALLED", "DELIVERY", now);
    }

    private string Describe(Player player, string kind, string stage, long now)
    {
        if (_head is not { } head)
            return $"{kind} stage={stage} character={player.Identity.Instance} head=retired";

        var text = new StringBuilder();
        text.Append($"{kind} stage={stage} character={head.CharacterId} operation={head.OperationId} queueId={head.QueueId} ");
        text.Append($"batchRemaining={_batchRemaining} failures={_failures} eligibleMs={now - _since} ");
        text.Append($"actualLevel={player.Stats.GetOrOne(CharacterStat.Level)} actualXp={player.Stats.GetOrZero(CharacterStat.XP)}");
        if (head.Progression is not { } projected)
            return text.Append(" projection=grants").ToString();

        var level = projected.Stats?.FirstOrDefault(stat => stat?.StatId == (int)CharacterStat.Level);
        if (level != null)
        {
            text.Append($" projectedLevel={level.StatValue} levelGain={projected.LastLevelGain.HasValue}");
        }
        var xp = projected.Stats?.FirstOrDefault(stat => stat?.StatId == (int)CharacterStat.XP);
        if (xp != null)
        {
            text.Append($" projectedXp={xp.StatValue}");
        }
        if (projected.Qualities is { Count: > 0 } qualities)
        {
            // Database conflicts report the locked row separately. This is only the hydrated equipment.
            foreach (ItemQualityData change in qualities.Take(16))
            {
                if (change == null)
                    continue;
                var item = player.Inventory.Armor?.Content.Values.FirstOrDefault(held => held.InstanceId == change.InstanceId);
                text.Append($" armorInstance={change.InstanceId} expectedQl={change.ExpectedQuality} ");
                text.Append($"hydratedQl={item?.Quality.ToString() ?? "missing"} targetQl={change.FinalQuality}");
            }
        }
        return text.ToString();
    }
}
