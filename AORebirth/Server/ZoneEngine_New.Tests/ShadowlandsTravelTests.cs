namespace ZoneEngine_New.Tests;

using System.Collections.Generic;

using AODB.Common.RDBObjects;
using AODB.Common.Structs;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.WorldSimulation;

using AodbEvent = AODB.Common.Enums.EventType;
using AodbFunction = AODB.Common.Enums.FunctionType;
using AodbFunctionOperator = AODB.Common.Enums.FunctionOperator;
using AodbOperator = AODB.Common.Enums.Operator;

[TestClass]
public sealed class ShadowlandsTravelTests
{
    const int ActiveMissionOperator = 117;

    [TestMethod]
    public void Placement_only_item_on_target_list_retains_its_authored_teleport_and_criteria()
    {
        PlayfieldDynel placement = ItemOnTargetPlacement();
        var baseTemplate = new ItemTemplate { Id = 1 };

        ItemTemplate merged = DynelEventSpells.WithOnUseFromDynel(baseTemplate, placement);

        Assert.IsFalse(baseTemplate.SpellList.ContainsKey(EventType.OnUseItemOn));
        Assert.IsFalse(merged.SpellList.ContainsKey(EventType.OnUse));
        Assert.HasCount(1, merged.SpellList[EventType.OnUseItemOn]);
        ItemSpell teleport = merged.SpellList[EventType.OnUseItemOn][0];
        Assert.IsTrue(teleport.Is(FunctionType.Teleport));
        Assert.IsTrue(teleport.TryReadInt(3, out int destination));
        Assert.AreEqual(50, destination);
        Assert.HasCount(1, teleport.Requirements);
        Assert.AreEqual((int)CharacterStat.SecondaryItemTemplate, teleport.Requirements[0].StatNumber);
        Assert.AreEqual((int)Operator.EqualTo, teleport.Requirements[0].Operator);
        Assert.AreEqual(123, teleport.Requirements[0].Value);
    }

    [TestMethod]
    public void A_template_with_an_authored_item_on_target_list_does_not_add_a_second_teleport()
    {
        var authored = new ItemSpell { FunctionType = (int)FunctionType.Teleport, Arguments = [1, 2, 3, 51] };
        var baseTemplate = new ItemTemplate { Id = 1, SpellList = new() { [EventType.OnUseItemOn] = [authored] } };

        ItemTemplate merged = DynelEventSpells.WithOnUseFromDynel(baseTemplate, ItemOnTargetPlacement());

        Assert.HasCount(1, merged.SpellList[EventType.OnUseItemOn]);
        Assert.AreSame(authored, merged.SpellList[EventType.OnUseItemOn][0]);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Omitting_a_mission_branch_preserves_raid_eligibility_through_or_and_not(bool negateMission)
    {
        var requirements = new List<ItemRequirement> { new() { Operator = ActiveMissionOperator } };
        if (negateMission)
            requirements.Add(new ItemRequirement { Operator = (int)Operator.Not });
        requirements.Add(new ItemRequirement { Operator = (int)Operator.MustBeInRaid });
        requirements.Add(new ItemRequirement { Operator = (int)Operator.Or });
        var template = new ItemTemplate
        {
            Id = 1,
            Actions = [new ItemAction { ActionType = (int)ActionType.UseItemOnItem, Requirements = requirements }]
        };

        int missionReads = 0;
        RequirementSubject Subject(bool inRaid) => new(_ => 0, requirement =>
        {
            if (requirement.Operator != ActiveMissionOperator)
                return requirement.Operator == (int)Operator.MustBeInRaid ? inRaid : null;
            missionReads++;
            return false;
        });

        Assert.AreEqual(negateMission, ItemTemplate.MeetsRequirements(requirements, Subject(false), user: null, target: null));
        Assert.AreEqual(1, missionReads);
        Assert.IsFalse(template.MeetsTravelActionRequirements(ActionType.UseItemOnItem, Subject(false), OmitMission));
        Assert.IsTrue(template.MeetsTravelActionRequirements(ActionType.UseItemOnItem, Subject(true), OmitMission));
        Assert.AreEqual(1, missionReads);
    }

    static bool OmitMission(ItemRequirement requirement) => requirement.Operator == ActiveMissionOperator;

    static PlayfieldDynel ItemOnTargetPlacement()
    {
        var placement = new PlayfieldDynel();
        var actions = new global::Modifier();
        actions.Modifiers[AodbFunction.Teleport] =
        [
            new Dictionary<AodbFunctionOperator, object>
            {
                [AodbFunctionOperator.Arg1] = new[] { 10, 20, 30, 50 },
                [AodbFunctionOperator.Criteria] = new[]
                {
                    new RequirementCriterion((int)CharacterStat.SecondaryItemTemplate, 123, (AodbOperator)Operator.EqualTo)
                }
            }
        ];
        placement.Modifiers[AodbEvent.OnUseItemOn] = actions;
        return placement;
    }
}
