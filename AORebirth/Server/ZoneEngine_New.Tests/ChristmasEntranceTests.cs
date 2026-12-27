namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.WorldSimulation;

[TestClass]
public sealed class ChristmasEntranceTests
{
    [TestMethod]
    [DataRow("8HQ8", 565, 6028)]
    [DataRow("H03B", 665, 8070)]
    [DataRow("1YRS", 791, 8080)]
    public void OnlyTheActiveJournalEntryPassesTheOriginalDoorProgram(string key, int field, int destination)
    {
        var data = RequirementMaskTests.Data;
        var templates = QuestDungeonDestinationTests.RuntimeItems.Value;
        var logger = new StubLogger();
        var items = new ItemBuilder(templates, new StubInstanceIdAllocator(), logger);
        using var world = new TriggerTestWorld(items: items, data: data, templates: templates, playfieldId: field);
        var catalog = new QuestCatalog(data, logger, new HashItemMinter(data, templates, items));
        Assert.IsTrue(catalog.TryGet(key, out var template));
        Assert.AreEqual(field, template.Waypoint!.Playfield);
        Assert.AreEqual(destination, template.Objective.Playfield);
        var doors = data.GetPlayfieldGeometry(field).Dynels!.Dynels
            .SelectMany(d => (DynelEventSpells.ReadWalkIn(d) ?? new List<ItemSpell>())
                .Concat(DynelEventSpells.WithOnUseFromDynel(new ItemTemplate(), d).SpellList.Values.SelectMany(rows => rows)))
            .Where(row => row.Is(FunctionType.TeleportProxy2) && row.TryReadInt(1, out int to) && to == destination)
            .ToArray();
        Assert.IsTrue(doors.Length > 0);
        var actor = world.First;
        actor.QuestLog = new QuestLog();
        bool Admitted() => doors.All(door => ItemTemplate.MeetsRequirements(door.Requirements,
            stat => actor.Stats.Get(stat), actor.ResolveRequirement));
        Assert.IsFalse(Admitted());
        var now = DateTime.UtcNow;
        var entry = new PlayerQuest
        {
            QuestId = key, Template = template, Source = QuestSource.Template, AssignedAtUtc = now,
            RequiredCount = template.RequiredCount, ExpiresAtUtc = template.ExpiresAt(now)
        };
        actor.QuestLog.Quests.Add(key, entry);
        Assert.IsNull(actor.ResolveRequirement(new ItemRequirement
            { Operator = (int)RequirementPredicates.ActiveQuest, Value = QuestJournal.FourCc("ZZZZ") }));
        Assert.IsNull(actor.QuestLog.HasEntrance(QuestJournal.FourCc(key), destination, now));
        entry.Progress = entry.RequiredCount;
        Assert.IsFalse(Admitted());
        entry.Progress = 0;
        if (key == "8HQ8") Assert.AreEqual(now.AddHours(24), entry.ExpiresAtUtc);
        Assert.IsTrue(Admitted(), string.Join(",", doors.SelectMany(d => d.Requirements)
            .Select(r => $"{r.Operator}/{r.StatNumber}/{r.Value}/{r.Target}")));
        entry.State = QuestState.Abandoned;
        Assert.IsFalse(Admitted());
        entry.State = QuestState.Active;
        entry.ExpiresAtUtc = now.AddSeconds(-1);
        Assert.IsFalse(Admitted());
    }
}
