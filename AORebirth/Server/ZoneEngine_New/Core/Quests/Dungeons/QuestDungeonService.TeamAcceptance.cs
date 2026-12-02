namespace ZoneEngine_New.Core.Quests.Dungeons;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using AORebirth.Database.Domain.Quests;
using AORebirth.Enums;
using AORebirth.Interfaces.Persistence.Missions;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Playfield;

public sealed partial class QuestDungeonService
{
    sealed record PlannedTeamGrant(Player Member, Item Key, Item? SourceItem, InventoryGrantPlan Plan);

    string? CommitTeamOffer(Player player, GeneratedMissionOffer offer, string questId, QuestTemplate template,
        QuestDungeonParameters parameters, string serialized, DateTime assigned, DateTime expires,
        MissionTeamAcceptance team, IReadOnlyList<(Player Member, Item Key)> keys)
    {
        if (!Monitor.IsEntered(player.PersistenceGate))
            throw new InvalidOperationException("Team mission acceptance requires the accepting player's persistence gate.");
        if (keys.Any(grant => !Monitor.IsEntered(grant.Member.PersistenceGate)))
            throw new InvalidOperationException("Team mission acceptance requires every grant recipient's persistence gate.");

        var grants = new List<PlannedTeamGrant>(keys.Count);
        var assignments = new List<TeamMissionAssignment>(keys.Count);
        QuestDungeonKeyItemRow? sourceRow = null;
        bool committed = false;
        bool uncertain = false;
        try
        {
            foreach (var (member, key) in keys)
            {
                _flush.HardFlush(member);
                MissionItemObjectiveBinding? binding = ReferenceEquals(member, player) ? parameters.ObjectiveTool : null;
                Item? source = binding == null ? null : _items.Create(binding.LowId, binding.HighId,
                    binding.Quality, ItemSource.Quest, 1, binding.Instance, binding.Identity);
                if (!InventoryGrantPlan.TryCreate(member, source == null ? [key] : [source, key], out var plan))
                    return "A teammate has no room for the mission items.";

                grants.Add(new PlannedTeamGrant(member, key, source, plan));
                assignments.Add(new TeamMissionAssignment
                {
                    CharacterQuest = new CharacterQuestRow
                    {
                        CharacterId = member.Identity.Instance, QuestId = questId,
                        Source = (int)QuestSource.Generated, State = (int)QuestState.Active,
                        Progress = 0, RequiredCount = template.RequiredCount,
                        AssignedAtUtcTicks = assigned.Ticks, UpdatedAtUtcTicks = assigned.Ticks
                    },
                    Key = KeyRow(plan.Rows[source == null ? 0 : 1], assigned)
                });
                if (source != null)
                    sourceRow = KeyRow(plan.Rows[0], assigned);
            }

            if (!team.CanCommit())
                return "Your team changed or a teammate is no longer eligible.";

            int owner = player.Identity.Instance;
            var quest = new GeneratedQuestRow
            {
                QuestId = questId, OwnerType = (int)QuestOwnerType.Character, OwnerId = owner,
                DefinitionJson = JsonSerializer.Serialize(template, QuestTemplate.JsonOptions),
                AcgBuildingGeneratorJson = serialized, CreatedAtUtcTicks = assigned.Ticks,
                UpdatedAtUtcTicks = assigned.Ticks, ExpiresAtUtcTicks = expires.Ticks
            };
            try
            {
                committed = _store.TryAcceptTeamOfferQuest(owner, offer.OfferType, offer.OfferInstance,
                    quest, assignments, sourceRow, DateTime.UtcNow.Ticks);
            }
            catch (Exception exception) when (exception is DatabaseCommitOutcomeUnknownException or MissionCommitOutcomeUnknownException)
            {
                uncertain = true;
                TeamMissionAcceptanceCommitState outcome = _store.ReadTeamOfferAcceptance(owner, offer.OfferType,
                    offer.OfferInstance, quest, assignments, sourceRow);
                if (outcome == TeamMissionAcceptanceCommitState.Inconsistent)
                    throw;
                committed = outcome == TeamMissionAcceptanceCommitState.Committed;
                uncertain = false;
            }
            if (!committed)
                return "That mission is no longer offered.";

            _dungeons[questId] = new CachedDungeon(parameters, expires.Ticks,
                parameters.ObjectiveNpc == null ? KillTarget(template) : null, OwnerId: owner,
                AssignedAtUtcTicks: assigned.Ticks, FrozenJson: serialized);
            foreach (PlannedTeamGrant grant in grants)
                grant.Plan.PublishAfterCommit(notify: false);

            foreach (PlannedTeamGrant grant in grants)
                PublishTeamGrant(grant, grants, template, questId, parameters, serialized, assigned, expires);
            _logger.Info($"Team dungeon quest accepted char={owner} quest={questId} team={team.Team.TeamId} dungeon={parameters.DungeonPlayfield}");
            return null;
        }
        catch (Exception exception)
        {
            if (!committed && !uncertain && exception is not (DatabaseCommitOutcomeUnknownException or MissionCommitOutcomeUnknownException))
            {
                _logger.Error(exception, $"Team mission acceptance failed for quest {questId}");
                return "Team mission acceptance failed.";
            }

            foreach (var (member, _) in keys)
                Quarantine(member, exception);
            return "Team mission acceptance needs to be reconciled. Please reconnect.";
        }
    }

    void PublishTeamGrant(PlannedTeamGrant grant, IReadOnlyList<PlannedTeamGrant> grants, QuestTemplate template,
        string questId, QuestDungeonParameters parameters, string serialized, DateTime assigned, DateTime expires)
    {
        Player member = grant.Member;
        var session = member.Session;
        if (session == null || member.Playfield is not Playfield playfield)
            return;
        playfield.DispatchPlayerProjection(member, () =>
        {
            lock (member.PersistenceGate)
            {
                if (!ReferenceEquals(member.Session, session) || member.IsPersistenceQuarantined)
                    return;
                try
                {
                    if (grant.SourceItem is { } tool)
                        SendOwnedTeamItem(member, tool, tool.Name);
                    SendOwnedTeamItem(member, grant.Key, _keys.NamePrefix + parameters.EntranceName);
                    foreach (PlannedTeamGrant other in grants)
                    {
                        if (!ReferenceEquals(other.Member, member))
                            SendNamedMissionItem(member, other.Key, _keys.NamePrefix + parameters.EntranceName,
                                OverflowSlot, other.Member.Identity);
                    }
                    _quests.AdoptGenerated(member, questId, template, assigned, expires, serialized);
                }
                catch (Exception exception)
                {
                    Quarantine(member, exception);
                }
            }
        });
    }

    static void SendOwnedTeamItem(Player player, Item item, string name)
    {
        SendNamedMissionItem(player, item, name, OverflowSlot);
        player.Session?.Send(new ContainerAddItemMessage
        {
            Identity = player.Identity,
            SourceContainer = new Identity { Type = IdentityType.OverflowWindow },
            Target = new Identity { Type = IdentityType.OverflowWindow, Instance = player.Identity.Instance },
            TargetPlacement = OverflowSlot
        });
    }
}
