namespace ZoneEngine_New.Core.Quests.Dungeons;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using AORebirth.Interfaces.Persistence.Missions;
using SmokeLounge.AOtomation.Messaging.GameData;

using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Logging;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;

/// <summary>One accepted mission's frozen population and unique kills, in the existing mission DAO tables.</summary>
public sealed class MissionTokenProgress
{
    const string ObjectiveSlot = "objective:0";

    readonly IMissionDao _dao;
    readonly int _ownerId;
    readonly string _questId;
    readonly long _assignedAtTicks;
    readonly MissionTokenRewardPolicy? _policy;
    readonly TeamMissionSelection? _selection;
    readonly AcceptedMissionTeamRoster? _team;
    readonly Dictionary<string, PopulationBranch[]> _storedPoints;
    readonly Dictionary<string, PopulationBranch> _census = new(StringComparer.Ordinal);
    readonly Dictionary<string, SpawnPoint> _points = new(StringComparer.Ordinal);
    readonly HashSet<string> _killed = new(StringComparer.Ordinal);
    readonly Dictionary<string, long> _deathTimes = new(StringComparer.Ordinal);
    readonly HashSet<string> _recurring = new(StringComparer.Ordinal);
    readonly HashSet<string> _remaining = new(StringComparer.Ordinal);
    readonly HashSet<string> _encounterExtras = new(StringComparer.Ordinal);
    readonly HashSet<string> _grey = new(StringComparer.Ordinal);
    readonly Dictionary<NpcCharacter, string> _slotsByActor = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<string, NpcCharacter> _actorsBySlot = new(StringComparer.Ordinal);
    readonly bool _hasStoredCensus;
    QuestDungeonPlayfield? _world;
    IZoneLogger? _logger;
    bool _sealed;
    bool _excludeObjectiveFromChance;

    public bool RequiresReconstruction { get; private set; }
    internal bool HasStoredCensus => _hasStoredCensus;

    sealed class PopulationBranch
    {
        public PopulationBranch() { }

        public string Point { get; set; } = string.Empty;
        public int Ordinal { get; set; }
        public string FamilyHash { get; set; } = string.Empty;
        public string Hash { get; set; } = string.Empty;
        public int Level { get; set; }

        public string Slot => Point + ":" + Ordinal.ToString(CultureInfo.InvariantCulture);
    }

    internal sealed class SpawnPoint
    {
        public required string Key { get; init; }
        public required string Hash { get; init; }
        public required MobTemplate[] Templates { get; init; }
        public required int Level { get; init; }
    }

    public MissionTokenProgress(IMissionDao dao, int ownerId, string questId, long assignedAtTicks,
        MissionTokenRewardPolicy policy, AcceptedMissionTeamRoster? team = null)
        : this(dao, ownerId, questId, assignedAtTicks, policy ?? throw new ArgumentNullException(nameof(policy)), team, null) { }

    internal MissionTokenProgress(IMissionDao dao, string questId, long assignedAtTicks, TeamMissionSelection selection)
        : this(dao, selection.PullerId, questId, assignedAtTicks, null, null, selection) { }

    MissionTokenProgress(IMissionDao dao, int ownerId, string questId, long assignedAtTicks,
        MissionTokenRewardPolicy? policy, AcceptedMissionTeamRoster? team, TeamMissionSelection? selection)
    {
        ArgumentNullException.ThrowIfNull(dao);
        _selection = selection;
        if (ownerId <= 0 || string.IsNullOrWhiteSpace(questId) || assignedAtTicks <= 0
            || (selection == null ? policy?.IsValid != true : selection.Dungeon == null)
            || team != null && (!team.IsValid || team.AcceptingCharacterId != ownerId))
            throw new ArgumentException("Mission token progress requires an exact accepted mission and policy.");
        _dao = dao;
        _ownerId = ownerId;
        _questId = questId;
        _assignedAtTicks = assignedAtTicks;
        _policy = policy;
        _team = team;

        MissionCharacterSnapshotData snapshot = _dao.ReadCharacter(ownerId);
        string prefix = RunPrefix(assignedAtTicks);
        _hasStoredCensus = snapshot.Flags.Any(flag => flag.QuestId == questId && flag.FlagKey == prefix + "sealed");
        var storedBranches = new Dictionary<string, PopulationBranch>(StringComparer.Ordinal);
        foreach (MissionFlagData flag in snapshot.Flags.Where(flag => flag.QuestId == questId))
        {
            if (flag.FlagKey.StartsWith(prefix + "spawn:", StringComparison.Ordinal))
            {
                PopulationBranch? branch = JsonSerializer.Deserialize<PopulationBranch>(flag.Value ?? string.Empty);
                if (branch == null || string.IsNullOrEmpty(branch.Point) || branch.Ordinal < 0 || branch.Level <= 0
                    || string.IsNullOrEmpty(branch.Hash) || string.IsNullOrEmpty(branch.FamilyHash)
                    || flag.FlagKey != prefix + "spawn:" + branch.Slot)
                    throw new InvalidDataException("The accepted mission population has an invalid branch.");
                storedBranches.Add(branch.Slot, branch);
            }
            else if (flag.FlagKey.StartsWith(prefix + "dead:", StringComparison.Ordinal) && flag.Value == "1")
            {
                string slot = flag.FlagKey[(prefix.Length + "dead:".Length)..];
                _killed.Add(slot);
                _deathTimes.Add(slot, flag.UpdatedAtUtcTicks);
            }
        }
        if (!_hasStoredCensus && (storedBranches.Count != 0 || _killed.Count != 0))
            throw new InvalidDataException("The accepted mission population was not sealed.");
        if (_killed.Any(slot => !storedBranches.ContainsKey(slot)))
            throw new InvalidDataException("The accepted mission has a kill outside its frozen population.");
        if (_hasStoredCensus)
        {
            MissionObjectiveProgressData? progress = snapshot.Objectives.FirstOrDefault(row =>
                row.QuestId == questId && row.ObjectiveId == prefix + "population");
            if (progress == null || progress.RequiredCount != storedBranches.Count || progress.Progress != _killed.Count)
                throw new InvalidDataException("The accepted mission kill counters do not match its frozen population and kill markers.");
        }
        _storedPoints = storedBranches.Values.GroupBy(branch => branch.Point, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.OrderBy(branch => branch.Ordinal).ToArray(), StringComparer.Ordinal);
    }

    // Never fill a sealed mission back up. A pre-target roster is accepted only
    // when every slot and identity agrees with the original deterministic roll.
    internal DungeonLayout RestoreAssignedRoster(DungeonLayout layout)
    {
        if (!_hasStoredCensus || _selection == null || layout.PopulationProfile is not { FloorTarget: not null } profile)
            return layout;
        var target = layout.SpawnPoints.SingleOrDefault(point => point.Objective);
        bool Matches(IReadOnlyList<AssignedEnemy> roster) => roster.Count == _storedPoints.Count && roster.All(actor =>
            _storedPoints.TryGetValue(target != null && target.RoomIndex == actor.RoomIndex && target.PointIndex == actor.PointIndex
                ? "objective" : FormattableString.Invariant($"r{actor.RoomIndex}p{actor.PointIndex}"), out var slots)
            && slots is [{ Ordinal: 0 } branch] && branch.Hash == actor.Hash
            && branch.FamilyHash == actor.Hash && branch.Level == actor.Level);
        if (Matches(layout.AssignedEnemies))
            return layout;
        if (target != null)
            throw new InvalidDataException("The encounter differs from its frozen roster.");
        var previous = DungeonLayoutGenerator.RollPopulation(layout.SpawnPoints, profile with { FloorTarget = null },
            _selection.Offer, _selection.PullerLevel, layout.Seed);
        if (!Matches(previous))
            throw new InvalidDataException("Frozen assigned roster differs from both supported population rules.");
        return layout with { AssignedEnemies = previous };
    }

    internal void Attach(QuestDungeonPlayfield world, IZoneLogger logger)
    {
        if (_world != null || world.QuestId != _questId)
            throw new InvalidOperationException("Mission token progress already belongs to a dungeon.");
        if (_selection != null && world.Layout.Assignment != _selection.Dungeon)
            throw new InvalidOperationException("Wrong assigned world for the mission census.");
        _world = world;
        _logger = logger;
    }

    internal SpawnPoint? ResolvePoint(string key, string familyHash, int level, IGameData gameData,
        NpcTemplateCatalog? retainedTemplates = null, int? selectionSeed = null)
    {
        if (_sealed)
            throw new InvalidOperationException("The mission population is already sealed.");
        if (_points.TryGetValue(key, out SpawnPoint? existing))
            return existing;

        MobTemplate[] templates;
        if (_hasStoredCensus)
        {
            if (!_storedPoints.TryGetValue(key, out PopulationBranch[]? branches))
                return null;
            familyHash = branches[0].FamilyHash;
            level = branches[0].Level;
            templates = new MobTemplate[branches.Length];
            for (int i = 0; i < branches.Length; i++)
            {
                PopulationBranch branch = branches[i];
                bool resolved = retainedTemplates == null
                    ? gameData.TryResolveMobTemplate(branch.Hash, level, out MobTemplate template)
                    : retainedTemplates.TryResolve(branch.Hash, level, out template);
                if (branch.Ordinal != i || branch.Level != level || branch.FamilyHash != familyHash || !resolved
                    || template.Hash != branch.Hash || template.UnresolvedPlaceholder || !NpcTemplateValidation.CanSpawn(template))
                    throw new InvalidDataException("A frozen mission NPC branch is unavailable.");
                templates[i] = template;
            }
        }
        else
        {
            var resolved = new List<MobTemplate>();
            if (retainedTemplates == null)
            {
                gameData.CollectMobSpawns(familyHash, level, resolved);
            }
            else
            {
                retainedTemplates.CollectSpawns(familyHash, level, resolved, selectionSeed is int seed ? new Random(seed) : null);
            }
            templates = resolved.Where(template => !template.UnresolvedPlaceholder && NpcTemplateValidation.CanSpawn(template)).ToArray();
            if (templates.Length == 0)
                return null;
        }

        if (_selection?.TokenReward != null && Character.IsGreyFor(_selection.PullerLevel, level, gameData))
            _grey.Add(Slot(key, 0));
        var point = new SpawnPoint { Key = key, Hash = familyHash, Level = level, Templates = templates };
        _points.Add(key, point);
        return point;
    }

    internal void RegisterPoint(SpawnPoint point)
    {
        for (int i = 0; i < point.Templates.Length; i++)
        {
            var branch = new PopulationBranch
            {
                Point = point.Key, Ordinal = i, FamilyHash = point.Hash, Hash = point.Templates[i].Hash, Level = point.Level
            };
            _census.Add(branch.Slot, branch);
        }
    }

    internal void RegisterObjective(MissionNpcObjectiveBinding binding, IGameData gameData, NpcTemplateCatalog? retainedTemplates = null)
    {
        if (!binding.IsValid || binding.OwnerId != _ownerId || binding.QuestId != _questId)
            throw new InvalidDataException("The mission population's objective binding is invalid.");
        SpawnPoint? point = ResolvePoint("objective", binding.NpcHash, binding.Quality, gameData, retainedTemplates);
        if (point == null || point.Templates.Length != 1 || point.Templates[0].Hash != binding.NpcHash
            || point.Level != binding.Quality)
            throw new InvalidDataException("The exact accepted mission objective NPC is unavailable.");
        RegisterPoint(point);
        _excludeObjectiveFromChance = binding.MissionType == 1;
    }

    internal bool IsKilled(string point, int branch) => _killed.Contains(Slot(point, branch));

    // Successor slots are part of the original sealed census. Activation never performs a database read.
    internal Func<DateTime, bool>? RegisterCondition(string key, string? parent, AssignedEnemy actor)
    {
        string slot = Slot(key, 0);
        if (actor.Remains || actor.RetireWithObjective || actor.Parent != null)
            _encounterExtras.Add(slot);
        if (actor.Remains)
            _remaining.Add(slot);
        if (actor.Repeat > 0)
            _recurring.Add(slot);
        if (parent == null && !actor.RetireWithObjective)
            return null;
        string? prerequisite = parent == null ? null : Slot(parent, 0);
        if (prerequisite != null && !_census.ContainsKey(prerequisite))
            throw new InvalidDataException("Unknown assigned successor prerequisite.");
        return now => !RequiresReconstruction && (!actor.RetireWithObjective || !_killed.Contains(ObjectiveSlot))
            && (prerequisite == null || _deathTimes.TryGetValue(prerequisite, out long death)
                && now.Ticks - death >= TimeSpan.FromSeconds(actor.Delay).Ticks)
            && (!_deathTimes.TryGetValue(slot, out long last) || actor.Repeat > 0
                && now.Ticks - last >= TimeSpan.FromSeconds(actor.Repeat).Ticks);
    }

    internal void BindActor(string point, NpcCharacter actor, int branch, bool assistObjective = false)
    {
        string slot = Slot(point, branch);
        if (!_census.ContainsKey(slot) || (_killed.Contains(slot) && !_recurring.Contains(slot)) || !ReferenceEquals(actor.Playfield, _world))
            throw new InvalidOperationException("An NPC does not belong to an available mission population slot.");
        if (_actorsBySlot.TryGetValue(slot, out NpcCharacter? previous))
        {
            _slotsByActor.Remove(previous);
        }
        _actorsBySlot[slot] = actor;
        if (assistObjective)
            actor.EncounterLeader = () => _actorsBySlot.GetValueOrDefault(ObjectiveSlot);
        _slotsByActor[actor] = slot;
    }

    /// <summary>Persist the complete census before the playfield starts its heartbeat or admits a player.</summary>
    internal void Seal()
    {
        if (_sealed)
            throw new InvalidOperationException("The mission population is already sealed.");
        string fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            JsonSerializer.Serialize(_census.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value)))));
        try { _dao.Execute(_ownerId, Persist); }
        catch (System.Data.Common.DbException error) when (_selection != null && error.SqlState == "40001")
        {
            // Two first entries can contend on the same empty flag index range.
            // Retry only a rolled-back serialization failure, in a fresh transaction.
            _dao.Execute(_ownerId, Persist);
        }
        _sealed = true;

        bool Persist(IMissionDaoTransaction tx)
        {
            CharacterQuestCompletionSnapshotData quest = RequireQuest(tx);
            var key = new MissionKeyData(_ownerId, _questId);
            if (_selection != null && (quest.State != (int)QuestState.Active || quest.Progress >= quest.RequiredCount
                || Expired(quest.ExpiresAtUtcTicks)))
                throw new InvalidDataException("The assigned mission ended before population could be restored.");
            string prefix = RunPrefix(_assignedAtTicks);
            MissionFlagData? sealedFlag = tx.GetFlag(key, prefix + "sealed");
            if (sealedFlag != null)
            {
                (int killed, int total) = ReadCounts(tx, _questId, _assignedAtTicks);
                if (sealedFlag.Value != fingerprint || total != _census.Count)
                    throw new InvalidDataException("The rebuilt mission population differs from its frozen census.");
                if (killed != _killed.Count)
                    throw new InvalidDataException("The accepted mission recorded a kill during population reconstruction. Retry entry to restore current progress.");
                return true;
            }
            if (quest.State != (int)QuestState.Active || quest.Progress >= quest.RequiredCount || Expired(quest.ExpiresAtUtcTicks))
                throw new InvalidOperationException("The mission can no longer initialize token progress.");
            long now = DateTime.UtcNow.Ticks;
            foreach ((string slot, PopulationBranch branch) in _census)
            {
                SaveFlag(tx, key, prefix + "spawn:" + slot, JsonSerializer.Serialize(branch), now);
            }
            tx.SaveObjective(new MissionObjectiveKeyData(key, prefix + "population"), new MissionObjectiveProgressData
            {
                CharacterId = _ownerId, QuestId = _questId, ObjectiveId = prefix + "population",
                Progress = 0, RequiredCount = _census.Count, CreatedAtUtcTicks = now, UpdatedAtUtcTicks = now
            });
            SaveFlag(tx, key, prefix + "sealed", fingerprint, now);
            return true;
        }
    }

    NpcCharacter? _defeatedTarget;
    int[] _credited = [];

    internal bool DefeatedAssignedTarget(NpcCharacter actor, int recipient) =>
        _selection != null && ReferenceEquals(actor, _defeatedTarget) && _credited.Contains(recipient) && _killed.Contains(ObjectiveSlot);

    public bool RecordKill(NpcCharacter npc, IReadOnlyList<Player> recipients)
    {
        if (RequiresReconstruction)
            return false;
        if (!_sealed || _world == null || !npc.IsDead || !ReferenceEquals(npc.Playfield, _world)
            || !_slotsByActor.TryGetValue(npc, out string? slot))
            return true;
        var registry = _world.GetRequiredService<DynelRegistry>();
        if (!registry.TryGet(npc.Identity, out Dynel? registered) || !ReferenceEquals(registered, npc))
            return true;
        bool afterObjective = _remaining.Contains(slot) && _killed.Contains(ObjectiveSlot);
        long deathTicks = DateTime.UtcNow.Ticks;
        Player? recipient = recipients.FirstOrDefault(player => player.Identity.Instance == _ownerId
            && !player.IsDead && ReferenceEquals(player.Playfield, _world));
        if (!IsActiveRecipient(recipient))
        {
            recipient = recipients.FirstOrDefault(player =>
                (_team?.Includes(player.Identity.Instance) == true || _selection?.CharacterIds.Contains(player.Identity.Instance) == true)
                && IsActiveRecipient(player));
        }
        if (recipient == null)
            return true;

        bool raisesChance = _selection?.TokenReward != null && !afterObjective
            && !_encounterExtras.Contains(slot) && !_grey.Contains(slot);
        int teamTotal = _census.Count - _encounterExtras.Count;
        int eligibleKills = _selection?.TokenReward == null ? 0
            : _killed.Count(key => !_encounterExtras.Contains(key) && !_grey.Contains(key)) + (raisesChance ? 1 : 0);
        bool acceptingRecipient = recipient.Identity.Instance == _ownerId;
        lock (recipient.PersistenceGate)
        {
            if (!IsActiveRecipient(recipient))
                return true;

            int[] credited = _selection != null && slot == ObjectiveSlot
                ? recipients.Where(p => _selection.CharacterIds.Contains(p.Identity.Instance) && IsActiveRecipient(p))
                    .Select(p => p.Identity.Instance).Distinct().ToArray()
                : [];
            bool added;
            IList<MissionRetiredDungeonItem> retired = Array.Empty<MissionRetiredDungeonItem>();
            int killed;
            int total;
            try
            {
                (added, killed, total) = _dao.Execute(_ownerId, tx =>
                {
                    CharacterQuestCompletionSnapshotData quest = RequireQuest(tx);
                    (int previous, int censusTotal) = ReadCounts(tx, _questId, _assignedAtTicks);
                    if (Expired(quest.ExpiresAtUtcTicks) || (!afterObjective
                        && (quest.State != (int)QuestState.Active || quest.Progress >= quest.RequiredCount)))
                        return (false, previous, censusTotal);
                    string prefix = RunPrefix(_assignedAtTicks);
                    var key = new MissionKeyData(_ownerId, _questId);
                    if (tx.GetFlag(key, prefix + "dead:" + slot) is { } prior)
                    {
                        // Refresh only the cooldown. A replacement cannot earn another census kill.
                        if (!_recurring.Contains(slot) || !_deathTimes.TryGetValue(slot, out long last)
                            || prior.UpdatedAtUtcTicks != last)
                            return (false, previous, censusTotal);
                        prior.UpdatedAtUtcTicks = deathTicks;
                        tx.SaveFlag(key, prior);
                        return (true, previous, censusTotal);
                    }
                    if (tx.GetFlag(key, prefix + "spawn:" + slot) == null || previous >= censusTotal)
                        throw new InvalidDataException("The killed NPC is outside the sealed mission population.");
                    long now = deathTicks;
                    bool observed = tx.TryAddObservation(new MissionObjectiveObservationData
                    {
                        CharacterId = _ownerId, QuestId = _questId, ObjectiveId = prefix + "population", ObservationKey = slot,
                        EventType = "MissionNpcKilled", SourceIdentity = recipient.Identity.Instance.ToString(CultureInfo.InvariantCulture),
                        TargetIdentity = npc.Identity.Instance.ToString(CultureInfo.InvariantCulture), ObservedAtUtcTicks = now
                    });
                    if (!observed)
                        throw new InvalidDataException("A mission kill observation has no matching durable kill marker.");
                    MissionObjectiveKeyData objectiveKey = new(key, prefix + "population");
                    MissionObjectiveProgressData progress = tx.GetObjective(objectiveKey);
                    progress.Progress++;
                    progress.LastObservationKey = slot;
                    progress.UpdatedAtUtcTicks = now;
                    tx.SaveObjective(objectiveKey, progress);
                    SaveFlag(tx, key, prefix + "dead:" + slot, "1", now);
                    if (_selection != null && slot == ObjectiveSlot)
                    {
                        var journal = recipient.QuestLog!.Quests[_questId];
                        var service = _world.GetRequiredService<QuestService>();
                        // Count the frozen floor population and objective. Optional objects and
                        // renewable helpers cannot reduce or inflate the team's chance.
                        var decisions = _selection.TokenReward is { } policy
                            ? credited.ToDictionary(id => id, id => service.TokenDecision(
                                recipients.First(p => p.Identity.Instance == id), _questId,
                                _assignedAtTicks, policy, eligibleKills, teamTotal))
                            : null;
                        var earned = service.EarnWithToken(tx, (ICharacterQuestCompletionTransaction)tx, recipient, journal, new()
                        {
                            QuestId = _questId, AssignedAtUtcTicks = _assignedAtTicks, NowUtcTicks = now,
                            TeamRecipientIds = credited,
                            TeamRewardFlags = decisions,
                            ExpectedDefinitionJson = quest.DefinitionJson,
                            ExpectedAcgBuildingGeneratorJson = quest.AcgBuildingGeneratorJson
                        });
                        if (earned.Status != CharacterQuestCompletionStatus.Earned)
                            throw new InvalidOperationException("Unable to earn the assigned objective. " + earned.Reason);
                        retired = earned.RetiredDungeonItems;
                    }
                    if (_team != null && acceptingRecipient && slot == ObjectiveSlot)
                    {
                        // A shared death marker also covers teammates' kills. Only the acceptor's own credit may resume payout.
                        SaveFlag(tx, key, prefix + "accepting-objective-kill", "1", now);
                    }
                    return (true, progress.Progress, progress.RequiredCount);
                });
            }
            catch (Exception exception)
            {
                // A killed actor cannot safely retry an unknown transaction outcome or complete from stale odds.
                RequiresReconstruction = true;
                recipient.QuarantinePersistence();
                recipient.Session?.Close();
                _logger?.Error(exception, "Mission kill progress could not be reconciled; reconnect required for " + _questId);
                return false;
            }
            if (!added)
                return true;
            _killed.Add(slot);
            _slotsByActor.Remove(npc);
            _deathTimes[slot] = deathTicks;
            if (_selection != null && slot == ObjectiveSlot)
            {
                _defeatedTarget = npc;
                _credited = credited;
                _world!.PublishObjectiveReturn();
                _world.GetRequiredService<QuestService>().PublishAssignedObjective(_questId, _selection, _assignedAtTicks, credited, retired);
            }
            _actorsBySlot.Remove(slot);
            if (raisesChance && _selection?.TokenReward is { } teamPolicy
                && eligibleKills >= teamPolicy.FeedbackStartingKill && teamTotal > 0)
            {
                foreach (Player member in recipients.DistinctBy(p => p.Identity.Instance))
                {
                    if (!_selection.CharacterIds.Contains(member.Identity.Instance) || !IsActiveRecipient(member)
                        || !teamPolicy.SidedItems.ContainsKey(member.Stats.GetOrZero(CharacterStat.Side)))
                        continue;
                    try
                    {
                        ClientFeedback.SendFormatted(member, teamPolicy.FeedbackMessageId, (float)(100.0 * eligibleKills / teamTotal));
                    }
                    catch (Exception exception)
                    {
                        _logger?.Error(exception, "Team token feedback failed after commit for " + _questId);
                    }
                }
            }
            (int eligibleKilled, int eligibleTotal) = EligibleCounts(killed, total, _excludeObjectiveFromChance, _killed.Contains(ObjectiveSlot));
            _logger?.Info("Mission token progress quest=" + _questId + " killed=" + killed + " total=" + total
                + " eligibleKilled=" + eligibleKilled + " eligibleTotal=" + eligibleTotal);
            if (_policy != null && _team == null && !(_excludeObjectiveFromChance && slot == ObjectiveSlot)
                && eligibleKilled >= _policy.FeedbackStartingKill && eligibleTotal > 0
                && _policy.SidedItems.ContainsKey(recipient.Stats.GetOrZero(CharacterStat.Side)))
            {
                try
                {
                    ClientFeedback.SendFormatted(recipient, _policy.FeedbackMessageId, (float)(100.0 * eligibleKilled / eligibleTotal));
                }
                catch (Exception exception)
                {
                    _logger?.Error(exception, "Mission token feedback failed after durable progress for " + _questId);
                }
            }
            return true;
        }

        bool IsActiveRecipient(Player? player) => player != null && !player.IsDead && !player.IsPersistenceQuarantined
            && ReferenceEquals(player.Playfield, _world) && player.Session?.State == SessionState.InPlay
            && (_selection == null || player.Session is { IsClosed: false, IsTransferring: false }
                && ReferenceEquals(player.Session.Player, player))
            && (_selection == null || afterObjective && _selection.CharacterIds.Contains(player.Identity.Instance)
                || (player.QuestLog?.Quests.TryGetValue(_questId, out var journal) == true
                    && journal.IsActive && !journal.IsRewardPending && journal.AssignedAtUtc.Ticks == _assignedAtTicks
                    && journal.Template.TeamSelection?.Dungeon == _selection.Dungeon))
            && registry.TryGet(player.Identity, out Dynel? registeredPlayer) && ReferenceEquals(registeredPlayer, player);
    }

    public static (int Killed, int Total) ReadCounts(IMissionDaoTransaction tx, string questId, long assignedAtTicks)
    {
        var key = new MissionKeyData(tx.CharacterId, questId);
        string prefix = RunPrefix(assignedAtTicks);
        MissionObjectiveProgressData? progress = tx.GetObjective(new MissionObjectiveKeyData(key, prefix + "population"));
        if (tx.GetFlag(key, prefix + "sealed") == null || progress == null || progress.Progress < 0
            || progress.RequiredCount < 0 || progress.Progress > progress.RequiredCount)
            throw new InvalidDataException("The mission has no valid sealed token population.");
        return (progress.Progress, progress.RequiredCount);
    }

    /// <summary>Finding a person leaves that objective alive; it is not an enemy required for full clearance.</summary>
    public static (int Killed, int Total) ReadEligibleCounts(IMissionDaoTransaction tx, string questId, long assignedAtTicks,
        QuestDungeonParameters parameters)
    {
        (int killed, int total) = ReadCounts(tx, questId, assignedAtTicks);
        if (parameters.MissionType != 1 || parameters.ObjectiveNpc is not { MissionType: 1 } binding)
            return (killed, total);
        if (!binding.IsValid || binding.OwnerId != tx.CharacterId || binding.QuestId != questId)
            throw new InvalidDataException("The Find Person token objective binding is invalid.");
        MissionFlagData? flag = tx.GetFlag(new MissionKeyData(tx.CharacterId, questId),
            RunPrefix(assignedAtTicks) + "spawn:" + ObjectiveSlot);
        PopulationBranch? objective = flag == null ? null : JsonSerializer.Deserialize<PopulationBranch>(flag.Value ?? string.Empty);
        if (objective == null || objective.Slot != ObjectiveSlot || objective.Hash != binding.NpcHash || objective.Level != binding.Quality)
            throw new InvalidDataException("The Find Person objective is absent from the frozen population.");
        return EligibleCounts(killed, total, excludeObjective: true, IsObjectiveKilled(tx, questId, assignedAtTicks));
    }

    static (int Killed, int Total) EligibleCounts(int killed, int total, bool excludeObjective, bool objectiveKilled)
    {
        if (excludeObjective)
        {
            total--;
            if (objectiveKilled)
            {
                killed--;
            }
        }
        if (killed < 0 || total < 0 || killed > total)
            throw new InvalidDataException("The mission token eligibility counts are invalid.");
        return (killed, total);
    }

    public static bool IsObjectiveKilled(IMissionDaoTransaction tx, string questId, long assignedAtTicks)
        => tx.GetFlag(new MissionKeyData(tx.CharacterId, questId), RunPrefix(assignedAtTicks) + "dead:" + ObjectiveSlot)?.Value == "1";

    internal static bool HasAcceptingObjectiveKill(IMissionDaoTransaction tx, string questId, long assignedAtTicks)
        => tx.GetFlag(new MissionKeyData(tx.CharacterId, questId), RunPrefix(assignedAtTicks) + "accepting-objective-kill")?.Value == "1";

    bool Expired(long ticks) => (_selection == null || ticks != 0) && ticks <= DateTime.UtcNow.Ticks;

    CharacterQuestCompletionSnapshotData RequireQuest(IMissionDaoTransaction tx)
    {
        if (tx is not ICharacterQuestCompletionTransaction completion)
            throw new InvalidOperationException("The mission DAO cannot validate accepted quest ownership.");
        CharacterQuestCompletionSnapshotData? quest = completion.ReadCharacterQuest(_questId);
        if (_selection != null)
        {
            var template = QuestService.Deserialize(quest?.DefinitionJson);
            if (quest == null || quest.CharacterId != _ownerId || quest.Source != (int)QuestSource.Generated
                || quest.OwnerType != (int)QuestOwnerType.Team || quest.OwnerId != _ownerId
                || quest.AssignedAtUtcTicks != _assignedAtTicks || quest.AcgBuildingGeneratorJson != null
                || template?.TeamSelection is not { } storedSelection || !storedSelection.Offer.Supports(template, assigned: true)
                || storedSelection.Offer != _selection.Offer || storedSelection.Dungeon != _selection.Dungeon
                || !SamePolicy(storedSelection.TokenReward, _selection.TokenReward)
                || storedSelection.PullerId != _ownerId || storedSelection.PullerLevel != _selection.PullerLevel
                || storedSelection.TeamId != _selection.TeamId || storedSelection.LeaderId != _selection.LeaderId
                || !storedSelection.CharacterIds.SequenceEqual(_selection.CharacterIds))
                throw new InvalidOperationException("The accepted mission assignment changed.");
            return quest;
        }
        if (quest == null || quest.CharacterId != _ownerId || quest.Source != (int)QuestSource.Generated || quest.OwnerType != (int)QuestOwnerType.Character
            || quest.OwnerId != _ownerId || quest.AssignedAtUtcTicks != _assignedAtTicks)
            throw new InvalidOperationException("The accepted mission ownership changed.");
        if (_team != null && (!QuestDungeonParameters.TryParse(quest.AcgBuildingGeneratorJson, out var dungeon)
            || dungeon.TeamRoster is not { } stored || stored.TeamId != _team.TeamId
            || stored.AcceptingCharacterId != _team.AcceptingCharacterId
            || !stored.CharacterIds.SequenceEqual(_team.CharacterIds) || !stored.KeyInstanceIds.SequenceEqual(_team.KeyInstanceIds)))
            throw new InvalidOperationException("The accepted mission roster changed.");
        return quest;
    }

    static bool SamePolicy(MissionTokenRewardPolicy? stored, MissionTokenRewardPolicy? accepted) =>
        stored == null ? accepted == null : accepted != null && stored.IsValid && accepted.IsValid
            && stored.ItemQuality == accepted.ItemQuality
            && stored.FeedbackStartingKill == accepted.FeedbackStartingKill
            && stored.FeedbackMessageId == accepted.FeedbackMessageId
            && stored.SidedItems.All(p => accepted.SidedItems.GetValueOrDefault(p.Key) == p.Value);

    static void SaveFlag(IMissionDaoTransaction tx, MissionKeyData key, string flagKey, string value, long now)
        => tx.SaveFlag(key, new MissionFlagData
        {
            CharacterId = key.CharacterId, QuestId = key.QuestId, FlagKey = flagKey, Value = value,
            CreatedAtUtcTicks = now, UpdatedAtUtcTicks = now
        });

    static string RunPrefix(long assignedAtTicks) => "mission-token:" + assignedAtTicks.ToString(CultureInfo.InvariantCulture) + ":";
    static string Slot(string point, int branch) => point + ":" + branch.ToString(CultureInfo.InvariantCulture);
}
