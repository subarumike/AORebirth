namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Threading;
using AORebirth.Enums;
using AORebirth.Interfaces.Persistence.Missions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine.Core.Doja;
using ZoneEngine.Core.Missions;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Knubot;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Missions;
using ZoneEngine_New.Core.Mobs;
using ZoneEngine_New.Core.Playfield.Locality;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.Quests;
using ZoneEngine_New.Core.Trade;
using ZoneEngine_New.Core.Teams;
using ZoneEngine_New.Core.Characters;
using DaoState = AORebirth.Interfaces.Persistence.Missions.MissionLifecycleState;

[TestClass]
public sealed class AuthoredQuestTests
{
    [TestMethod]
    [DataRow("NVMW", "Return complete necklace", 102586, "KH1Z", 6, "THOH")]
    [DataRow("CGOO", "Convince Tapiolainen", 102693, "CS8I", 1, "APIO")]
    [DataRow("FVNT", "Convince Tapiolainen", 102693, "CS8I", 1, "APIO")]
    public void UntimedTemplateKeepsItsOwnObjectiveAndJournalLink(
        string hash, string title, int qas, string link, int version, string actor)
    {
        var catalog = new QuestCatalog(RuntimeData.Value, new StubLogger());
        Assert.IsTrue(catalog.TryGet(hash, out var template));
        var quest = new PlayerQuest
        {
            QuestId = hash, Source = QuestSource.Template, AssignedAtUtc = DateTime.UtcNow, Template = template
        };
        var entry = QuestJournal.Build(TestWorld.CreatePlayer(111), quest, false)!.Quests.Single();
        Assert.AreEqual(title, entry.ShortInfo);
        Assert.IsTrue(entry.LongInfo.StartsWith(title + "<BR><BR>", StringComparison.Ordinal));
        Assert.AreEqual(qas, entry.Unknown24);
        Assert.AreEqual(QuestJournal.FourCc(link), entry.Unknown11);
        Assert.AreEqual(link == "CS8I" ? 0 : 220, entry.Unknown14);
        Assert.AreEqual(link == "CS8I" ? 220 : 0, entry.Unknown17);
        Assert.AreEqual((0, 0), (entry.Unknown20, entry.Unknown21));
        var action = entry.QuestActions.Single();
        Assert.AreEqual(version, action.Version);
        Assert.AreEqual(hash == "NVMW" ? 0x48000000 : 0x18000000, action.UnknownId7.Instance ^ entry.UnknownArray1.Single());
        Assert.AreEqual(QuestJournal.FourCc(actor), action.UnknownId2.Instance);
        Assert.AreEqual(new string((char)0, 4), action.UnknownHash1);
        if (hash == "NVMW")
        {
            Assert.AreEqual(QuestJournal.FourCc("NEON"), action.Action.Instance);
            Assert.AreEqual(("ONVH", 500_000, 750_000), (entry.UnknownHash1, entry.CashReward, entry.ExperienceReward));
        }
    }

    [TestMethod]
    public void ActiveQasCannotBecomeAnActionPrerequisite()
    {
        var content = LoadCatalog().Content;
        var data = RuntimeData.Value;
        content.AddGameDataActions(File.ReadAllBytes(Path.Combine(data.RootPath, InteractionContent.OverlayFile)),
            new ItemTemplateCatalog(data, new StubLogger()));
        content.Actions.Values.First().RejectMissions = [new() { Quest = "QAS:104867", States = ["Active"] }];
        var error = Assert.ThrowsExactly<InvalidDataException>(content.Validate);
        StringAssert.Contains(error.Message, "Invalid restore-only QAS journal");
    }

    [TestMethod]
    public void ActiveQasJournalsRestoreOnceWithoutOfferOrGrant()
    {
        var data = RuntimeData.Value;
        var content = LoadCatalog().Content;
        content.AddGameDataActions(File.ReadAllBytes(Path.Combine(data.RootPath, InteractionContent.OverlayFile)),
            new ItemTemplateCatalog(data, new StubLogger()));
        using var w = new World(content: content);
        foreach (string key in new[] { "QAS:104867", "QAS:105269" })
        {
            var definition = w.Catalog.Definitions.Single(d => d.QuestId == key);
            Assert.IsFalse(definition.IsResolved);
            Assert.ThrowsExactly<InvalidOperationException>(() =>
                w.Dao.Execute(111, tx => AuthoredMissionProgression.Offer(tx, definition, w.Now.Ticks)));
            w.Dao.Missions.Add(new(222, key), new() { CharacterId = 222, QuestId = key, State = DaoState.Active });
            w.Dao.Missions.Add(new(111, key), new() { CharacterId = 111, QuestId = key, State = DaoState.Completed });
        }
        w.Service.Restore(w.Player);
        Assert.IsFalse(w.Session.Messages.OfType<QuestFullUpdateMessage>().Any());
        foreach (var state in w.Dao.Missions.Values.Where(q => q.CharacterId == 111))
            state.State = DaoState.Active;
        w.Service.Restore(w.Player);
        w.Service.Restore(w.Player);
        var updates = w.Session.Messages.OfType<QuestFullUpdateMessage>().ToArray();
        Assert.HasCount(2, updates);
        foreach (var update in updates)
        {
            var entry = update.Quests.Single();
            Assert.AreEqual(w.Player.Identity, entry.UnknownId2);
            Assert.AreEqual((byte)0, update.Announcement);
            Assert.AreEqual(QuestJournal.JournalInstance("QAS:" + entry.Unknown24), entry.QuestId.Instance);
            Assert.AreEqual((0, 0), (entry.ExperienceReward, entry.CashReward));
            Assert.AreEqual(entry.Unknown24 == 104867 ? 0x48000000 : 0x18000000,
                entry.QuestActions.Single().UnknownId7.Instance ^ entry.UnknownArray1.Single());
            var action = entry.QuestActions.Single();
            var icon = entry.MissionItemData.Single();
            Assert.AreEqual(1, icon.Ql);
            Assert.AreEqual(icon.LowId, icon.HighId);
            if (entry.Unknown24 == 104867)
            {
                Assert.AreEqual("You've found a special DOJA-...", entry.ShortInfo);
                Assert.AreEqual(w.Player.Identity, entry.UnknownId1);
                Assert.AreEqual(("6FBN", 285612), (entry.UnknownHash1, icon.LowId));
                Assert.AreEqual((24, 104867, 4001), (action.Version, action.UnknownId2.Instance, action.PlayfieldId.Instance));
            }
            else
            {
                Assert.AreEqual(105269, entry.Unknown24);
                Assert.AreEqual("The Purification Ritual - Me...", entry.ShortInfo);
                Assert.AreEqual(("6X6L", 301647), (entry.UnknownHash1, icon.LowId));
                Assert.AreEqual((1, QuestJournal.FourCc("EQ03"), 4605),
                    (action.Version, action.UnknownId2.Instance, action.PlayfieldId.Instance));
            }
        }
        Assert.HasCount(0, w.Dao.Rewards);
        Assert.HasCount(0, w.Dao.Items);
        Assert.IsTrue(w.Dao.Missions.Values.All(m => m.State == DaoState.Active));

        // The count ends at offset 33. Only the complete list carries the announce byte.
        var codec = new ZoneMessageCodec();
        var single = updates.Select(m => codec.Serialize(m, 0, 111)).ToArray();
        var batch = new QuestFullUpdateMessage
        {
            Identity = w.Player.Identity, Unknown = 1, Quests = updates.Select(x => x.Quests.Single()).ToArray(),
            Announcement = 1
        };
        byte[] frame = codec.Serialize(batch, 0, 111);
        CollectionAssert.AreEqual(single[0][33..^1].Concat(single[1][33..^1]).Append((byte)1).ToArray(), frame[33..]);
        var restored = (QuestFullUpdateMessage)codec.Deserialize(frame)!.Body;
        Assert.AreEqual((byte)1, restored.Announcement);
        var one = restored.Quests[0];
        var old = one.Unknown28;
        var forward = new QuestFullUpdateMessage { Announcement = 1, Quests = [one] };
        var reverse = new QuestFullUpdateMessage { Quests = [one], Announcement = 0 };
        Assert.AreEqual((byte)1, forward.Announcement);
        Assert.AreEqual((byte)0, reverse.Announcement);
        Assert.AreEqual(old, one.Unknown28);
        CollectionAssert.AreEqual(batch.Quests.Select(x => x.Unknown24).ToArray(),
            restored.Quests.Select(x => x.Unknown24).ToArray());
        CollectionAssert.AreEqual(frame, codec.Serialize(restored, 0, 111));
    }

    [TestMethod]
    public void DojaTurnInReplaysOnlyTheActiveJournalBeforeExchange()
    {
        using var w = new World(7010);
        var chip = w.Add(284954);
        w.Player.Stats.Set(CharacterStat.Level, 10);
        Assert.IsTrue(w.Service.TryUseItem(w.Player, Slot, chip));
        var accepted = w.Session.Messages.OfType<QuestFullUpdateMessage>().Single().Quests.Single();
        for (int arrival = 0; arrival < 3; arrival++)
        {
            w.Session.Messages.Clear();
            ZoneEngine_New.Core.Quests.QuestJournalPublication.PrepareForReload(w.Player, w.Session);
            w.Service.Restore(w.Player);
            var replay = w.Session.Messages.OfType<QuestFullUpdateMessage>().Single().Quests.Single();
            Assert.AreEqual(accepted.QuestId, replay.QuestId);
            Assert.AreSame(chip, w.Player.Inventory.Inventory.Content[64]);
            Assert.AreEqual(DaoState.Active, w.Dao.GetMission(new(111, DojaChipInteractionRules.QuestTurnIn)).State);
            Assert.AreEqual(0, w.Dao.Rewards.Count);
        }
    }

    [TestMethod]
    public void PackagedAcceptedAuthoredCatalogPreservesExactObjectives()
    {
        var catalog = LoadCatalog();
        Assert.IsTrue(catalog.Definitions.Single(value => value.QuestId == AuthoredQuestFixture.BuyLockpick).Objectives
            .Any(value => value.ObjectiveId == "mission_555BD124_buy_lockpick" && value.RequiredCount == 1 && value.IsResolved));
        Assert.IsTrue(catalog.Definitions.Single(value => value.QuestId == DojaChipInteractionRules.QuestTurnIn).Objectives
            .Any(value => value.ObjectiveId == "mission_55AA2421_turnin" && value.RequiredCount == 1 && value.IsResolved));
    }

    [TestMethod]
    public void LockpickGrantRetirementAndMissionHandoffShareOneCommit()
    {
        using var w = new World(); w.Activate(AuthoredQuestFixture.BuyLockpick); var sealedItem = w.Add(295999);
        bool checkedBefore = false, isolated = false, fullPlan = false;
        w.Dao.BeforeCommit = working => { checkedBefore = true; isolated = w.Player.Inventory.Inventory.Content[64] == sealedItem && w.Session.Messages.Count == 0;
            fullPlan = working.Items[10].ContainerType == 0 && working.Items.Values.Any(value => value.LowId == 95577)
                && working.GetMission(new(111, AuthoredQuestFixture.BuyLockpick)).State == DaoState.Completed
                && working.GetMission(new(111, AuthoredQuestFixture.Strongbox)).State == DaoState.Active; };
        Assert.IsTrue(w.Service.TryUseItem(w.Player, Slot, sealedItem));
        Assert.IsTrue(checkedBefore && isolated && fullPlan); Assert.AreEqual(1, w.Dao.Calls);
        Assert.IsFalse(w.Player.Inventory.Inventory.Content.ContainsKey(64));
        Assert.AreEqual(95577, w.Player.Inventory.Inventory.Content.Values.Single().LowId);
        Assert.IsTrue(w.Session.Messages[0] is TemplateActionMessage { Action: TemplateActionType.Overflow });
        Assert.IsTrue(w.Session.Messages[1] is ContainerAddItemMessage);
        Assert.IsTrue(w.Session.Messages[2] is TemplateActionMessage { Action: TemplateActionType.Use });
        Assert.IsTrue(w.Session.Messages[3] is CharacterActionMessage { Action: CharacterActionType.DeleteItem });
        Assert.AreEqual(1, w.Session.Messages.OfType<CharacterActionMessage>()
            .Count(message => message.Action == CharacterActionType.MissionAccomplished));
        Assert.AreEqual(2, w.Session.Messages.OfType<QuestMessage>().Count(message => message.Action == QuestAction.Delete));
        Assert.IsTrue(w.Session.Messages.OfType<QuestFullUpdateMessage>().Single().Quests.Single().QuestId.Instance == unchecked((int)0x555BE9C5));
        Assert.IsFalse(w.Service.TryUseItem(w.Player, Slot, sealedItem));
    }

    [TestMethod]
    public void FailedLockpickCommitPreservesSourceMissionInventoryAndNoAcknowledgement()
    {
        using var w = new World(); w.Activate(AuthoredQuestFixture.BuyLockpick); var item = w.Add(295999);
        w.Dao.Failure = new InvalidOperationException("late mission write failure");
        Assert.IsFalse(w.Service.TryUseItem(w.Player, Slot, item));
        Assert.AreSame(item, w.Player.Inventory.Inventory.Content[64]); Assert.AreEqual(104, w.Dao.Items[10].ContainerType);
        Assert.AreEqual(1, w.Dao.Items.Count); Assert.AreEqual(DaoState.Active, w.Dao.GetMission(new(111, AuthoredQuestFixture.BuyLockpick)).State);
        Assert.IsNull(w.Dao.GetMission(new(111, AuthoredQuestFixture.Strongbox))); Assert.AreEqual(0, w.Session.Messages.Count);
        Assert.IsFalse(w.Player.IsPersistenceQuarantined);
    }

    [DataTestMethod]
    [DataRow("accepted")]
    [DataRow("overflow")]
    [DataRow("rollback")]
    [DataRow("unknown")]
    public void InventoryUsePacketRoutesAuthoredItemsWithoutFallingThroughOnFailure(string outcome)
    {
        using var w = new World();
        w.Activate(AuthoredQuestFixture.BuyLockpick);
        var item = w.Add(295999);
        // A full inventory is no refusal: the reward waits in overflow.
        if (outcome == "overflow") TestWorld.FillInventory(w.Player);
        item.Definition.Stats[CharacterStat.Can] = (int)(CanFlags.Use | CanFlags.Consume);
        item.SpellList[EventType.OnUse] = [new ItemSpell
        {
            FunctionType = (int)FunctionType.Set, Target = (int)ItemTarget.User,
            Arguments = [(int)CharacterStat.Cash, 777]
        }];
        if (outcome == "rollback") w.Dao.Failure = new InvalidOperationException("late mission write failure");
        w.Dao.UnknownCommit = outcome == "unknown";
        w.Dao.BeforeCommit = _ =>
        {
            Assert.AreSame(item, w.Player.Inventory.Inventory.Content[64]);
            Assert.AreEqual(0, w.Session.Messages.Count);
        };
        var handler = new GenericCmdMessageHandler(new StubInventoryRepository(), new StubItemBuilder(), w.Service);
        handler.Handle(new GenericCmdMessage
        {
            Identity = w.Player.Identity, Action = GenericCmdAction.Use, User = w.Player.Identity, Target = [Slot]
        }, w.Session);

        Assert.AreNotEqual(777, w.Player.Stats.GetOrZero(CharacterStat.Cash));
        if (outcome == "accepted")
        {
            Assert.IsFalse(w.Player.Inventory.Inventory.Content.ContainsKey(64));
            Assert.AreEqual(95577, w.Player.Inventory.Inventory.Content.Values.Single().LowId);
            Assert.AreEqual(DaoState.Completed, w.Dao.GetMission(new(111, AuthoredQuestFixture.BuyLockpick)).State);
            Assert.AreEqual(1, w.Session.Messages.OfType<GenericCmdMessage>().Single().Temp1);
        }
        else if (outcome == "overflow")
        {
            Assert.IsFalse(w.Player.Inventory.Inventory.Content.Values.Contains(item));
            Assert.AreEqual(95577, w.Player.Inventory.Overflow.Content.Values.Single().LowId);
            Assert.AreEqual(DaoState.Completed, w.Dao.GetMission(new(111, AuthoredQuestFixture.BuyLockpick)).State);
            Assert.AreEqual(1, w.Session.Messages.OfType<GenericCmdMessage>().Single().Temp1);
        }
        else
        {
            Assert.AreSame(item, w.Player.Inventory.Inventory.Content[64]);
            Assert.AreEqual(1, item.StackCount);
            if (outcome == "unknown")
            {
                Assert.IsTrue(w.Player.IsPersistenceQuarantined);
                Assert.AreEqual(SessionState.Closed, w.Session.State);
                Assert.AreEqual(0, w.Session.Messages.Count);
            }
            else Assert.AreEqual(2, w.Session.Messages.OfType<GenericCmdMessage>().Single().Temp1);
        }
    }

    [TestMethod]
    public void UnknownAuthoredCommitQuarantinesWithoutMemoryReplayOrSuccessFrames()
    {
        using var w = new World(); w.Activate(AuthoredQuestFixture.BuyLockpick); var item = w.Add(295999); w.Dao.UnknownCommit = true;
        Assert.IsFalse(w.Service.TryUseItem(w.Player, Slot, item)); Assert.IsTrue(w.Player.IsPersistenceQuarantined);
        Assert.AreEqual(SessionState.Closed, w.Session.State); Assert.AreSame(item, w.Player.Inventory.Inventory.Content[64]);
        Assert.AreEqual(0, w.Session.Messages.Count); Assert.AreEqual(0, w.Dao.Items[10].ContainerType);
        int calls = w.Dao.Calls; Assert.IsFalse(w.Service.TryUseItem(w.Player, Slot, item)); Assert.AreEqual(calls, w.Dao.Calls);
    }

    [TestMethod]
    public void MarcoContentsTipRewardAndLiveStatsCommitTogetherWithoutLosingUnsnapshottedValues()
    {
        using var w = new World(); w.Activate(AuthoredQuestFixture.BuyNano); var item = w.Add(248258);
        w.Player.Stats.Set(CharacterStat.Cash, 123); w.Player.Stats.Set(CharacterStat.XP, 300);
        w.Dao.Stats[(int)CharacterStat.Cash] = 1; w.Dao.Stats[(int)CharacterStat.XP] = 2;
        bool isolated = false;
        w.Dao.BeforeCommit = working => isolated = w.Player.Stats.GetOrZero(CharacterStat.Cash) == 123
            && w.Session.Messages.Count == 0 && working.Items.Values.Count(value => value.ContainerType == 104) == 6
            && working.Stats[(int)CharacterStat.Cash] == 1363 && working.Rewards.Count == 1;
        Assert.IsTrue(w.Service.TryUseItem(w.Player, Slot, item)); Assert.IsTrue(isolated);
        Assert.AreEqual(6, w.Player.Inventory.Inventory.Content.Count); Assert.AreEqual(1363, w.Player.Stats.GetOrZero(CharacterStat.Cash));
        Assert.AreEqual(2869, w.Player.Stats.GetOrZero(CharacterStat.XP));
        CollectionAssert.AreEqual(new[] { 43384, 42423, 99589, 43960, 43978, 223373 },
            w.Session.Messages.OfType<TemplateActionMessage>().Where(value => value.Action == TemplateActionType.Overflow).Select(value => value.ItemLowId).ToArray());
        Assert.AreEqual(DaoState.Completed, w.Dao.GetMission(new(111, AuthoredQuestFixture.BuyNano)).State);
        Assert.AreEqual(1, w.Dao.Calls);
    }

    [TestMethod]
    public void LateMarcoFailureRollsBackEveryGrantSourceMissionAndRewardStat()
    {
        using var w = new World(); w.Activate(AuthoredQuestFixture.BuyNano); var item = w.Add(248258);
        w.Player.Stats.Set(CharacterStat.Cash, 123); w.Dao.Stats[(int)CharacterStat.Cash] = 123;
        w.Dao.Failure = new InvalidOperationException("late insert failure");
        Assert.IsFalse(w.Service.TryUseItem(w.Player, Slot, item)); Assert.AreEqual(1, w.Dao.Items.Count);
        Assert.AreEqual(0, w.Dao.Rewards.Count); Assert.AreEqual(123L, w.Dao.Stats[(int)CharacterStat.Cash]);
        Assert.AreEqual(123, w.Player.Stats.GetOrZero(CharacterStat.Cash)); Assert.AreSame(item, w.Player.Inventory.Inventory.Content[64]);
        Assert.AreEqual(DaoState.Active, w.Dao.GetMission(new(111, AuthoredQuestFixture.BuyNano)).State); Assert.AreEqual(0, w.Session.Messages.Count);
    }

    [TestMethod]
    public void FullInventoryRewardIsSavedInOverflow()
    {
        using var w = new World(); w.Activate(AuthoredQuestFixture.BuyLockpick); var item = w.Add(295999); TestWorld.FillInventory(w.Player);
        Assert.IsTrue(w.Service.TryUseItem(w.Player, Slot, item));
        Assert.AreEqual(DaoState.Completed, w.Dao.GetMission(new(111, AuthoredQuestFixture.BuyLockpick)).State);
        Item reward = w.Player.Inventory.Overflow.Content.Values.Single();
        Assert.AreEqual(95577, reward.LowId);
        Assert.IsTrue(reward.IsPersisted);
        Assert.IsTrue(w.Dao.Items.Values.Any(row => row.LowId == 95577 && row.ContainerType == (int)IdentityType.OverflowWindow));
    }

    [TestMethod]
    public void StaleRowsCannotConsumeOrAdvanceQuest()
    {
        using var stale = new World(); stale.Activate(AuthoredQuestFixture.BuyLockpick); var moved = stale.Add(295999);
        stale.Dao.Items[10].ContainerPlacement = 65;
        Assert.IsFalse(stale.Service.TryUseItem(stale.Player, Slot, moved)); Assert.AreEqual(0, stale.Session.Messages.Count);
        Assert.IsNull(stale.Dao.GetMission(new(111, AuthoredQuestFixture.Strongbox)));
    }

    [TestMethod]
    public void DojaUseAcceptsWithoutConsumingAndReplayDoesNotDuplicateJournal()
    {
        using var w = new World(); var item = w.Add(284954); w.Player.Stats.Set(CharacterStat.Level, 10);
        Assert.IsTrue(w.Service.TryUseItem(w.Player, Slot, item)); Assert.AreSame(item, w.Player.Inventory.Inventory.Content[64]);
        Assert.AreEqual(104, w.Dao.Items[10].ContainerType); Assert.AreEqual(DaoState.Active, w.Dao.GetMission(new(111, DojaChipInteractionRules.QuestTurnIn)).State);
        Assert.IsTrue(w.Session.Messages[0] is TemplateActionMessage { Action: TemplateActionType.Use });
        var expected = DojaChipPacketSender.CreateJournalPacketAtClientTime(111, DojaChipInteractionRules.QuestTurnIn,
            60, GameClock.UnixSeconds(w.Now));
        CollectionAssert.AreEqual(expected[16..], JournalBody((QuestFullUpdateMessage)w.Session.Messages[1]));
        int sent = w.Session.Messages.Count; Assert.IsTrue(w.Service.TryUseItem(w.Player, Slot, item)); Assert.AreEqual(sent, w.Session.Messages.Count);
        Assert.AreEqual(0, w.Session.Messages.OfType<CharacterActionMessage>().Count());
    }

    [TestMethod]
    public void DojaTurnInCommitsChipFullLevelTokensAndAccountCooldownBeforePublication()
    {
        using var w = new World(7010); var chip = w.Add(284954); w.Activate(DojaChipInteractionRules.QuestTurnIn);
        w.Player.Stats.Set(CharacterStat.Level, 2); w.Player.Stats.Set(CharacterStat.XP, 1500);
        w.Player.Stats.Set(CharacterStat.Side, 1); w.Player.Stats.Set((CharacterStat)62, 7);
        w.Player.Stats.Set(CharacterStat.UnsavedXP, 5000); w.Player.Stats.Set(CharacterStat.IP, 1500);
        int accepted = 0;
        long queued = 0;
        w.Dao.BeforeCommit = pending =>
        {
            queued = w.Player.SaveState.NextSequence();
            Assert.IsTrue(w.Player.SaveState.IsNewerThanCommitted(queued));
            Assert.AreEqual(0, accepted); Assert.AreEqual(0, w.Session.Messages.Count);
            Assert.AreSame(chip, w.Player.Inventory.Inventory.Content[64]);
            Assert.AreEqual(2, w.Player.Stats.GetOrOne(CharacterStat.Level));
            Assert.AreEqual(0, pending.Items[10].ContainerType); Assert.AreEqual(4100L, pending.Stats[(int)CharacterStat.XP]);
            Assert.AreEqual(9L, pending.Stats[62]); Assert.AreEqual(2, pending.Rewards.Count);
        };
        Assert.IsTrue(w.Service.TryTurnInDoja(w.Player, Slot, chip, () =>
        {
            Assert.IsFalse(w.Player.SaveState.IsNewerThanCommitted(queued));
            Assert.AreEqual(0, w.Session.Messages.Count);
            accepted++;
        }), w.Logger.LastError);
        Assert.AreEqual(0, w.Player.SaveState.ChangedSincePersisted([
            new StatRecord { StatId = (int)CharacterStat.XP, StatValue = 4100 },
            new StatRecord { StatId = (int)CharacterStat.Level, StatValue = 3 },
            new StatRecord { StatId = 62, StatValue = 9 }]).Count);
        Assert.AreEqual(1, accepted); Assert.AreEqual(3, w.Player.Stats.GetOrOne(CharacterStat.Level));
        Assert.AreEqual(4100, w.Player.Stats.GetOrZero(CharacterStat.XP)); Assert.AreEqual(5000, w.Player.Stats.GetOrZero(CharacterStat.UnsavedXP));
        Assert.AreEqual(9, w.Player.Stats.GetOrZero((CharacterStat)62)); Assert.IsFalse(w.Player.Inventory.Inventory.Content.ContainsKey(64));
        Assert.AreEqual(DaoState.Completed, w.Dao.GetMission(new(111, DojaChipInteractionRules.QuestTurnIn)).State);
        Assert.AreEqual(DaoState.Active, w.Dao.GetMission(new(111, DojaChipInteractionRules.QuestCooldown)).State);
        var flag = w.Dao.GetAccountFlag("account", DojaChipInteractionRules.CooldownFlag);
        Assert.AreEqual(w.Now.AddHours(18), DateTime.Parse(flag.Value, null, System.Globalization.DateTimeStyles.RoundtripKind));
        int sent = w.Session.Messages.Count; int calls = w.Dao.Calls;
        Assert.IsFalse(w.Service.TryTurnInDoja(w.Player, Slot, chip, () => accepted++));
        Assert.AreEqual(1, accepted); Assert.AreEqual(sent, w.Session.Messages.Count); Assert.AreEqual(calls + 1, w.Dao.Calls);
    }

    [TestMethod]
    [DataRow("accepted")]
    [DataRow("immediate")]
    [DataRow("declined")]
    [DataRow("wrong-item")]
    [DataRow("credits")]
    [DataRow("stale-row")]
    [DataRow("changed-owner")]
    [DataRow("retired")]
    [DataRow("rollback")]
    [DataRow("unknown-commit")]
    [DataRow("reloaded")]
    public void DojaScarlettHandlersCommitOrReturnTheExactOfferedChip(string result)
    {
        using var w = new World(DojaChipInteractionRules.ScarlettPlayfieldId, allowOfferParking: true);
        Item chip = w.Add(DojaChipInteractionRules.NascenseChipItemId);
        w.Activate(DojaChipInteractionRules.QuestTurnIn);
        w.Player.Stats.Set(CharacterStat.Level, 2);
        w.Player.Stats.Set(CharacterStat.XP, 1500);
        w.Player.Stats.Set(CharacterStat.Side, 1);
        NpcCharacter npc = w.AddNpc(DojaChipInteractionRules.ScarlettIdentityText, instance: DojaChipInteractionRules.ScarlettInstance);
        NpcCharacter otherActor = w.AddNpc("fixture:other-actor");
        var data = new StubGameData(HashItemCatalog.Parse("{}"), rootPath: Path.Combine(AppContext.BaseDirectory, "DojaGameData"));
        var catalog = new TemplateCatalog();
        var items = new StubItemBuilder();
        var minter = new HashItemMinter(data, catalog, items);
        var ids = new Ids();
        var persistence = new NoIndependentTrade();
        var trades = new TradeService(w.Logger, data, catalog, minter, ids, w.Flush, persistence);
        var actions = new InventoryActionService(persistence, w.Flush, ids, w.Logger);
        var quests = new QuestCatalog(data, w.Logger);
        // This dialogue uses the authored ledger. Accidental use of the ordinary quest service fails the fixture.
        var questService = (QuestService)RuntimeHelpers.GetUninitializedObject(typeof(QuestService));
        long time = 100;
        var scripts = new KnubotCatalog(data, quests, catalog, w.Logger, w.Catalog);
        var knubot = new KnubotService(scripts,
            new KnubotEffectServices(questService, minter, w.Flush, trades, actions, w.Service), w.Logger, () => time);
        void TickDialogue()
        {
            for (int i = 0; i < 5; i++)
            {
                time += 20;
                knubot.Tick(w.Player.Playfield!);
            }
        }
        new KnuBotStartTradeMessageHandler(knubot).Handle(new KnuBotStartTradeMessage { Target = npc.Identity }, w.Session);
        Assert.IsFalse(w.Session.Messages.OfType<KnuBotStartTradeMessage>().Any());
        var open = new KnuBotOpenChatWindowMessageHandler(knubot);
        open.Handle(new KnuBotOpenChatWindowMessage { Target = otherActor.Identity }, w.Session);
        Assert.AreEqual(0, w.Session.Messages.Count);
        open.Handle(new KnuBotOpenChatWindowMessage { Target = npc.Identity }, w.Session);
        TickDialogue();
        var reply = w.Session.Messages.OfType<KnuBotAnswerListMessage>().Single();
        Assert.AreEqual("I have found a DOJA Chip in Nascense.", reply.DialogOptions[0].Text);
        w.Session.Messages.Clear();
        new KnuBotAnswerMessageHandler(knubot).Handle(new KnuBotAnswerMessage { Target = npc.Identity, Answer = 0 }, w.Session);
        TickDialogue();
        var start = w.Session.Messages.OfType<KnuBotStartTradeMessage>().Single();
        Assert.AreEqual(1, start.NumberOfItemSlotsInTradeWindow);
        Assert.AreEqual("Drag and drop the item(s) you want to give to Scarlett Dalquist into one of the slots available and press \"accept\"",
            start.Message);
        Assert.IsFalse(w.Session.Messages.OfType<KnuBotAnswerListMessage>().Any());

        Item offered = chip;
        Identity offeredSlot = Slot;
        if (result == "wrong-item")
        {
            offered = w.Add(95577, placement: 65, instanceId: 11);
            offeredSlot = new Identity { Type = IdentityType.Inventory, Instance = 65 };
        }
        var offer = new KnuBotTradeMessageHandler(knubot);
        var add = new KnuBotTradeMessage { Target = npc.Identity, Action = KnuBotTradeAction.Add, Container = offeredSlot };
        Identity otherSlot = new() { Type = IdentityType.Inventory, Instance = 65 };
        if (result == "accepted")
        {
            // An item with no durable row cannot occupy the offer.
            var other = TestWorld.CreateItem(instanceId: 0, persisted: false);
            Assert.IsTrue(w.Player.Inventory.Inventory.Add(otherSlot.Instance, other));
            offer.Handle(new KnuBotTradeMessage { Target = npc.Identity, Action = KnuBotTradeAction.Add, Container = otherSlot }, w.Session);
            Assert.IsFalse(other.Locked);
            Assert.IsTrue(trades.TryGetSession(w.Player, out TradeSession openTrade));
            Assert.AreEqual(0, openTrade.InitiatorOffer.Count);
            Assert.AreSame(other, w.Player.Inventory.Inventory.Remove(otherSlot.Instance));
        }
        offer.Handle(add, w.Session);
        Assert.IsFalse(w.Player.Inventory.Inventory.Content.ContainsKey(offeredSlot.Instance));
        Assert.IsTrue(offered.Locked);
        if (result != "immediate")
        {
            w.Flush.HardFlush(w.Player);
            Assert.AreEqual((int)IdentityType.OverflowWindow, w.Dao.Items[offered.InstanceId].ContainerType);
            Assert.AreEqual(offered.InstanceId, w.Dao.Items[offered.InstanceId].ContainerPlacement);
        }
        Item? interleavedGrant = null;
        if (result is "accepted" or "rollback")
        {
            interleavedGrant = TestWorld.CreateItem(lowId: 95577, highId: 95577, instanceId: 11, persisted: false);
            lock (w.Player.PersistenceGate)
            {
                Assert.IsTrue(InventoryGrantPlan.TryCreate(w.Player, [interleavedGrant], out var grant));
                var row = grant.Rows.Single();
                Assert.AreEqual(Slot.Instance, row.ContainerPlacement, "The normal grant reuses the slot freed by the offer.");
                w.Dao.Execute(111, tx =>
                {
                    ((IMissionInventoryMutationTransaction)tx).ApplyInventoryMutation([new()
                    {
                        InstanceId = row.InstanceId, ContainerType = row.ContainerType, ContainerInstance = row.ContainerInstance,
                        ContainerPlacement = row.ContainerPlacement, ItemType = row.ItemType, LowId = row.LowId, HighId = row.HighId,
                        Quality = row.Quality, StackCount = row.StackCount, Source = (byte)row.Source
                    }], []);
                    return true;
                });
                Assert.IsTrue(grant.PublishAfterCommit());
            }
            Assert.AreEqual(interleavedGrant.LowId, w.Session.Messages.OfType<AddTemplateMessage>().Single().LowId);
        }

        w.Session.Messages.Clear();
        w.Dao.BeforeCommit = pending =>
        {
            Assert.AreEqual(0, w.Session.Messages.Count);
            Assert.AreEqual(0, pending.Items[chip.InstanceId].ContainerType);
        };
        if (result == "rollback")
            w.Dao.Failure = new InvalidOperationException("Injected authored trade failure.");
        if (result == "stale-row")
            w.Dao.Items[chip.InstanceId].ContainerPlacement++;
        if (result == "changed-owner")
            w.Dao.Items[chip.InstanceId].ContainerInstance = 222;
        if (result == "retired")
            w.Dao.Items[chip.InstanceId].ContainerType = 0;
        if (result == "reloaded")
            Assert.AreEqual(0, scripts.Reload().Problems.Count);
        w.Dao.UnknownCommit = result == "unknown-commit";
        var finish = new KnuBotFinishTradeMessageHandler(knubot);
        var message = new KnuBotFinishTradeMessage
            { Target = npc.Identity, Decline = result == "declined" ? 1 : 0, Amount = result == "credits" ? 1 : 0 };
        finish.Handle(new KnuBotFinishTradeMessage { Target = otherActor.Identity }, w.Session);
        Assert.AreEqual(0, w.Session.Messages.Count);
        Assert.IsTrue(offered.Locked);
        finish.Handle(message, w.Session);
        Assert.IsFalse(trades.TryGetSession(w.Player, out _));
        Assert.IsFalse(offered.Locked);
        int messages = w.Session.Messages.Count;
        int calls = w.Dao.Calls;
        finish.Handle(message, w.Session);
        Assert.AreEqual(messages, w.Session.Messages.Count);
        Assert.AreEqual(calls, w.Dao.Calls);

        if (result is "accepted" or "immediate")
        {
            Assert.AreEqual(0, ((KnuBotRejectedItemsMessage)w.Session.Messages[0]).Items.Length);
            Assert.IsFalse(w.Session.Messages.OfType<CharacterActionMessage>().Any(packet => packet.Action == CharacterActionType.DeleteItem));
            if (result == "accepted")
            {
                Assert.AreSame(interleavedGrant, w.Player.Inventory.Inventory.Content[Slot.Instance]);
                Assert.AreEqual(104, w.Dao.Items[interleavedGrant!.InstanceId].ContainerType);
                Assert.AreEqual(Slot.Instance, w.Dao.Items[interleavedGrant.InstanceId].ContainerPlacement);
            }
            else
            {
                Assert.IsFalse(w.Player.Inventory.Inventory.Content.ContainsKey(Slot.Instance));
            }
            Assert.AreEqual(0, w.Dao.Items[chip.InstanceId].ContainerType);
            Assert.AreEqual(DaoState.Completed, w.Dao.GetMission(new(111, DojaChipInteractionRules.QuestTurnIn)).State);
            Assert.AreEqual(DaoState.Active, w.Dao.GetMission(new(111, DojaChipInteractionRules.QuestCooldown)).State);
            Assert.AreEqual(2, w.Dao.Rewards.Count);
            TickDialogue();
            Assert.AreEqual("Goodbye", w.Session.Messages.OfType<KnuBotAnswerListMessage>().Single().DialogOptions[0].Text);
        }
        else if (result is "stale-row" or "changed-owner" or "retired")
        {
            Assert.IsTrue(w.Player.IsPersistenceQuarantined);
            Assert.AreEqual(SessionState.Closed, w.Session.State);
            Assert.AreEqual(0, messages);
            Assert.AreEqual(0, w.Dao.Rewards.Count);
            Assert.IsFalse(w.Player.Inventory.Inventory.Content.Values.Contains(offered));
            var retained = w.Dao.Items[chip.InstanceId];
            Assert.AreEqual(result == "retired" ? 0 : (int)IdentityType.OverflowWindow, retained.ContainerType);
            Assert.AreEqual(result == "changed-owner" ? 222 : 111, retained.ContainerInstance);
            Assert.AreEqual(chip.InstanceId + (result == "stale-row" ? 1 : 0), retained.ContainerPlacement);
        }
        else if (result == "unknown-commit")
        {
            Assert.IsTrue(w.Player.IsPersistenceQuarantined);
            Assert.AreEqual(SessionState.Closed, w.Session.State);
            Assert.AreEqual(0, messages);
            Assert.AreEqual(0, w.Dao.Items[chip.InstanceId].ContainerType);
            TickDialogue();
            Assert.AreEqual(0, w.Session.Messages.Count);
            Assert.IsFalse(knubot.HasSession(w.Player));
        }
        else
        {
            var returned = w.Session.Messages.OfType<KnuBotRejectedItemsMessage>().Single().Items.Single();
            Assert.AreEqual(offered.LowId, returned.LowId);
            int returnedSlot = interleavedGrant == null ? offeredSlot.Instance : otherSlot.Instance;
            Assert.AreSame(interleavedGrant ?? chip, w.Player.Inventory.Inventory.Content[Slot.Instance]);
            Assert.AreSame(offered, w.Player.Inventory.Inventory.Content[returnedSlot]);
            w.Flush.HardFlush(w.Player);
            Assert.AreEqual(104, w.Dao.Items[offered.InstanceId].ContainerType);
            Assert.AreEqual(returnedSlot, w.Dao.Items[offered.InstanceId].ContainerPlacement);
            Assert.AreEqual(DaoState.Active, w.Dao.GetMission(new(111, DojaChipInteractionRules.QuestTurnIn)).State);
            Assert.AreEqual(0, w.Dao.Rewards.Count);
            TickDialogue();
            if (result == "reloaded")
            {
                Assert.IsFalse(w.Session.Messages.OfType<KnuBotAnswerListMessage>().Any());
                Assert.IsFalse(knubot.HasSession(w.Player));
            }
            else
            {
                Assert.AreEqual("I have found a DOJA Chip in Nascense.",
                    w.Session.Messages.OfType<KnuBotAnswerListMessage>().Single().DialogOptions[0].Text);
                if (result is "declined" or "rollback")
                {
                    w.Dao.BeforeCommit = null;
                    w.Dao.Failure = null;
                    w.Session.Messages.Clear();
                    new KnuBotAnswerMessageHandler(knubot).Handle(new KnuBotAnswerMessage { Target = npc.Identity, Answer = 0 }, w.Session);
                    TickDialogue();
                    Assert.AreEqual(1, w.Session.Messages.OfType<KnuBotStartTradeMessage>().Single().NumberOfItemSlotsInTradeWindow);
                }
            }
        }
    }

    [TestMethod]
    public void TimedTurnInScriptRequiresResolvedNpcRuleAndExplicitEntryPolicy()
    {
        using var w = new World();
        string root = Path.Combine(AppContext.BaseDirectory, "DojaGameData");
        var data = new StubGameData(HashItemCatalog.Parse("{}"), rootPath: root);
        var scripts = new KnubotCatalog(data, new QuestCatalog(data, w.Logger), new TemplateCatalog(), w.Logger, w.Catalog);
        string json = File.ReadAllText(Path.Combine(root, "Knubot", "ScarlettDalquist.json"));
        Assert.AreEqual(0, scripts.Check("fixture", json).Count);
        Assert.IsTrue(scripts.Check("fixture", json.Replace("doja-nascense", "missing-rule", StringComparison.Ordinal))
            .Any(error => error.Contains("unknown authored rule", StringComparison.Ordinal)));
        Assert.IsTrue(scripts.Check("fixture", json.Replace(DojaChipInteractionRules.ScarlettIdentityText,
            "fixture:unresolved-npc", StringComparison.Ordinal))
            .Any(error => error.Contains("exact selected content identity", StringComparison.Ordinal)));
        JsonObject withoutEntryPolicy = JsonNode.Parse(json)!.AsObject();
        Assert.IsTrue(withoutEntryPolicy.Remove("DialogueTradeOnly"));
        Assert.IsTrue(scripts.Check("fixture", withoutEntryPolicy.ToJsonString())
            .Any(error => error.Contains("explicit DialogueTradeOnly", StringComparison.Ordinal)));

        NpcCharacter misplaced = w.AddNpc(DojaChipInteractionRules.ScarlettIdentityText,
            instance: DojaChipInteractionRules.ScarlettInstance);
        Assert.IsFalse(scripts.TryResolve(misplaced, out _), "The same content identity on an unauthorized playfield is not a timed turn-in.");
    }

    [TestMethod]
    public void DojaLateFailureRollsBackChipProgressionBothLedgersAndAccountFlags()
    {
        using var w = new World(7010); var chip = w.Add(284954); w.Activate(DojaChipInteractionRules.QuestTurnIn);
        w.Player.Stats.Set(CharacterStat.Level, 2); w.Player.Stats.Set(CharacterStat.XP, 1500); w.Player.Stats.Set(CharacterStat.Side, 1);
        w.Dao.Failure = new InvalidOperationException("late commit failure"); int accepted = 0;
        Assert.IsFalse(w.Service.TryTurnInDoja(w.Player, Slot, chip, () => accepted++));
        Assert.AreEqual(0, accepted); Assert.AreEqual(0, w.Session.Messages.Count); Assert.AreEqual(0, w.Dao.Rewards.Count);
        Assert.AreEqual(0, w.Dao.AccountFlags.Count); Assert.AreEqual(104, w.Dao.Items[10].ContainerType);
        Assert.AreEqual(DaoState.Active, w.Dao.GetMission(new(111, DojaChipInteractionRules.QuestTurnIn)).State);
        Assert.IsNull(w.Dao.GetMission(new(111, DojaChipInteractionRules.QuestCooldown)));
        Assert.AreSame(chip, w.Player.Inventory.Inventory.Content[64]); Assert.AreEqual(2, w.Player.Stats.GetOrOne(CharacterStat.Level));
        Assert.AreEqual(1500, w.Player.Stats.GetOrZero(CharacterStat.XP)); Assert.IsFalse(w.Player.IsPersistenceQuarantined);
    }

    [TestMethod]
    public void DojaUnknownCommitQuarantinesWithoutPublishingOrRetryingRewards()
    {
        using var w = new World(7010); var chip = w.Add(284954); w.Activate(DojaChipInteractionRules.QuestTurnIn);
        w.Player.Stats.Set(CharacterStat.Level, 1); w.Player.Stats.Set(CharacterStat.XP, 0);
        w.Dao.UnknownCommit = true; int accepted = 0;
        Assert.IsFalse(w.Service.TryTurnInDoja(w.Player, Slot, chip, () => accepted++));
        Assert.IsTrue(w.Player.IsPersistenceQuarantined, w.Logger.LastError); Assert.AreEqual(SessionState.Closed, w.Session.State);
        Assert.AreEqual(0, accepted); Assert.AreEqual(0, w.Session.Messages.Count); Assert.AreEqual(0, w.Dao.Items[10].ContainerType);
        Assert.AreEqual(DaoState.Completed, w.Dao.GetMission(new(111, DojaChipInteractionRules.QuestTurnIn)).State);
        Assert.AreEqual(1, w.Player.Stats.GetOrOne(CharacterStat.Level)); Assert.AreSame(chip, w.Player.Inventory.Inventory.Content[64]);
        int calls = w.Dao.Calls; Assert.IsFalse(w.Service.TryTurnInDoja(w.Player, Slot, chip, () => accepted++)); Assert.AreEqual(calls, w.Dao.Calls);
    }

    [TestMethod]
    public void DojaAccountCooldownBlocksUseAndRestoreRetainsExactRemainingExpiry()
    {
        using var w = new World(7010); var chip = w.Add(284954); w.Player.Stats.Set(CharacterStat.Level, 2);
        w.Dao.AccountFlags["account|" + DojaChipInteractionRules.CooldownFlag] = new() { AccountKey = "account",
            FlagKey = DojaChipInteractionRules.CooldownFlag, Value = w.Now.AddHours(1).ToString("o"), Version = 1 };
        Assert.IsTrue(w.Service.TryUseItem(w.Player, Slot, chip)); Assert.IsNull(w.Dao.GetMission(new(111, DojaChipInteractionRules.QuestTurnIn)));
        Assert.AreSame(chip, w.Player.Inventory.Inventory.Content[64]); Assert.AreEqual(1, w.Session.Messages.OfType<ChatTextMessage>().Count());
        w.Activate(DojaChipInteractionRules.QuestCooldown);
        var key = new MissionKeyData(111, DojaChipInteractionRules.QuestCooldown);
        var flag = new MissionFlagData { CharacterId = 111, QuestId = key.QuestId, FlagKey = DojaChipInteractionRules.CooldownFlag,
            Value = w.Now.AddHours(1).ToString("o"), Version = 1 };
        w.Dao.Flags[key + "|" + flag.FlagKey] = flag;
        w.Session.Messages.Clear(); w.Service.Restore(w.Player);
        Assert.AreEqual(1, w.Session.Messages.Count);
        var expected = DojaChipPacketSender.CreateJournalPacketAtClientTime(111, key.QuestId, 3600, GameClock.UnixSeconds(w.Now));
        CollectionAssert.AreEqual(expected[16..], JournalBody((QuestFullUpdateMessage)w.Session.Messages[0]));
        Assert.AreEqual(flag.Value, w.Dao.GetFlag(key, flag.FlagKey).Value);
    }

    [TestMethod]
    public void AuthoredJournalSendsCapturedDeleteBodiesInOrder()
    {
        using var w = new World();
        foreach (string quest in w.Catalog.Content.Journals.Keys)
        {
            w.Session.Messages.Clear();
            AuthoredQuestJournal.Delete(w.Player, quest, w.Catalog.Content);

            byte[][] captured = DojaChipPacketSender.CreateDeletePackets(w.Player.Identity.Instance, quest);
            bool doja = quest is DojaChipInteractionRules.QuestTurnIn or DojaChipInteractionRules.QuestCooldown;
            Assert.AreEqual(doja ? 2 : 3, w.Session.Messages.Count, quest);
            CollectionAssert.AreEqual(captured[0][16..], JournalBody((CharacterActionMessage)w.Session.Messages[0]), quest);
            CollectionAssert.AreEqual(captured[1][16..], JournalBody((QuestMessage)w.Session.Messages[1]), quest);
            if (!doja)
                CollectionAssert.AreEqual(captured[1][16..], JournalBody((QuestMessage)w.Session.Messages[2]), quest);
        }
    }

    [TestMethod]
    public void DojaJournalExpiryUsesSynchronizedSessionClockAndAuthoredDuration()
    {
        using var w = new World(7010);
        const int clockSeconds = 1_203_456_789;
        const int elapsedSeconds = 15;
        string quest = DojaChipInteractionRules.QuestCooldown;
        w.Session.RecordGameTimeSynchronization(w.Now.AddSeconds(-elapsedSeconds), clockSeconds);
        Assert.IsTrue(AuthoredQuestJournal.Send(w.Player, quest, w.Now, w.Catalog.Content, int.MaxValue));
        var expected = DojaChipPacketSender.CreateJournalPacketAtClientTime(111, quest, int.MaxValue,
            clockSeconds + elapsedSeconds);
        CollectionAssert.AreEqual(expected[16..], JournalBody(w.Session.Messages.OfType<QuestFullUpdateMessage>().Single()));
    }

    [TestMethod]
    public void CommonMissionServiceDoesNotReactivateCompletedDojaAfterCooldown()
    {
        using var w = new World(7010); w.Activate(DojaChipInteractionRules.QuestTurnIn);
        var key = new MissionKeyData(111, DojaChipInteractionRules.QuestTurnIn);
        var completed = w.Dao.Missions[key]; completed.State = DaoState.Completed;
        completed.CompletedAtUtcTicks = w.Now.AddDays(-2).Ticks;
        long version = completed.Version, acceptedAt = completed.AcceptedAtUtcTicks, updatedAt = completed.UpdatedAtUtcTicks;
        var definition = w.Catalog.Definitions.Single(value => value.QuestId == key.QuestId);
        Assert.IsFalse(w.Dao.Execute(111, tx => AuthoredMissionProgression.Offer(tx, definition, w.Now.Ticks)));
        Assert.IsFalse(w.Dao.Execute(111, tx => AuthoredMissionProgression.Accept(tx, definition, w.Now.Ticks)));
        Assert.AreEqual(DaoState.Completed, w.Dao.GetMission(key).State);
        var after = w.Dao.GetMission(key);
        Assert.AreEqual(version, after.Version); Assert.AreEqual(acceptedAt, after.AcceptedAtUtcTicks);
        Assert.AreEqual(updatedAt, after.UpdatedAtUtcTicks); Assert.AreEqual(completed.CompletedAtUtcTicks, after.CompletedAtUtcTicks);
        Assert.AreEqual(0, w.Dao.Rewards.Count); Assert.AreEqual(0, w.Session.Messages.Count);
    }

    [TestMethod]
    public void CompletedDojaCycleCannotPublishFalseFreshAcceptanceOrConsumeAnotherChip()
    {
        using var w = new World(7010); var chip = w.Add(284954); w.Player.Stats.Set(CharacterStat.Level, 2);
        w.Activate(DojaChipInteractionRules.QuestTurnIn);
        var key = new MissionKeyData(111, DojaChipInteractionRules.QuestTurnIn);
        w.Dao.Missions[key].State = DaoState.Completed;
        Assert.IsFalse(w.Service.TryUseItem(w.Player, Slot, chip));
        Assert.AreEqual(DaoState.Completed, w.Dao.GetMission(key).State);
        Assert.AreEqual(0, w.Session.Messages.Count); Assert.AreEqual(0, w.Dao.Rewards.Count);
        Assert.AreEqual(104, w.Dao.Items[10].ContainerType); Assert.AreSame(chip, w.Player.Inventory.Inventory.Content[64]);
        Assert.IsFalse(w.Player.IsPersistenceQuarantined);
    }

    [TestMethod]
    public void StrongboxAndThiefFailureNeverAcknowledgeOrPublishPartialGrant()
    {
        using (var w = new World())
        {
            var lockpick = w.Add(95577); w.Activate(AuthoredQuestFixture.Strongbox); int ack = 0;
            w.Dao.Failure = new InvalidOperationException("late Strongbox handoff failure");
            Assert.IsFalse(w.Service.TryUseLockpickOnStrongbox(w.Player, Slot, lockpick, () => ack++));
            Assert.AreEqual(0, ack); Assert.AreEqual(0, w.Session.Messages.Count);
            Assert.AreSame(lockpick, w.Player.Inventory.Inventory.Content[64]); Assert.AreEqual(1, w.Dao.Items.Count);
            Assert.IsNull(w.Dao.GetMission(new(111, AuthoredQuestFixture.DeliverFactory)));
            w.Dao.Failure = null;
            w.Dao.BeforeCommit = pending => Assert.AreEqual(0, ack);
            Assert.IsTrue(w.Service.TryUseLockpickOnStrongbox(w.Player, Slot, lockpick, () => ack++), w.Logger.LastError);
            Assert.AreEqual(1, ack); Assert.AreEqual(2, w.Dao.Items.Count);
        }
        using (var w = new World())
        {
            w.Activate(AuthoredQuestFixture.FindThief); int ack = 0;
            w.Dao.Failure = new InvalidOperationException("late thief handoff failure");
            Assert.IsFalse(w.Service.TryUseShopThiefRemains(w.Player, () => ack++));
            Assert.AreEqual(0, ack); Assert.AreEqual(0, w.Session.Messages.Count); Assert.AreEqual(0, w.Dao.Items.Count);
            Assert.AreEqual(DaoState.Active, w.Dao.GetMission(new(111, AuthoredQuestFixture.FindThief)).State);
            Assert.IsNull(w.Dao.GetMission(new(111, AuthoredQuestFixture.DeliverArmor)));
            Assert.IsFalse(w.Player.IsPersistenceQuarantined);
        }
    }

    [TestMethod]
    public void CompletedFactoryAndArmorCannotRegenerateUnfinishableQuestItems()
    {
        using (var w = new World())
        {
            var lockpick = w.Add(95577); w.Activate(AuthoredQuestFixture.DeliverFactory);
            w.Dao.Missions[new(111, AuthoredQuestFixture.DeliverFactory)].State = DaoState.Completed;
            int ack = 0;
            Assert.IsFalse(w.Service.TryUseLockpickOnStrongbox(w.Player, Slot, lockpick, () => ack++));
            Assert.AreEqual(0, ack); Assert.AreEqual(0, w.Session.Messages.Count); Assert.AreEqual(1, w.Dao.Items.Count);
            Assert.AreSame(lockpick, w.Player.Inventory.Inventory.Content[64]);
        }
        using (var w = new World())
        {
            w.Activate(AuthoredQuestFixture.DeliverArmor);
            w.Dao.Missions[new(111, AuthoredQuestFixture.DeliverArmor)].State = DaoState.Completed;
            int ack = 0;
            Assert.IsFalse(w.Service.TryUseShopThiefRemains(w.Player, () => ack++));
            Assert.AreEqual(0, ack); Assert.AreEqual(0, w.Session.Messages.Count); Assert.AreEqual(0, w.Dao.Items.Count);
            Assert.AreEqual(DaoState.Completed, w.Dao.GetMission(new(111, AuthoredQuestFixture.DeliverArmor)).State);
        }
    }

    [TestMethod]
    public void Albtraum_yutto_accepts_the_hunt_and_turns_in_only_the_complete_earned_set()
    {
        using var w = new World(4005, allowOfferParking: true);
        var data = RequirementMaskTests.Data;
        var catalog = RequirementMaskTests.Catalog;
        var items = new StubItemBuilder();
        var minter = new HashItemMinter(data, catalog, items);
        var quests = new QuestCatalog(data, w.Logger, minter);
        var store = new QuestDungeonDestinationTests.QuestStore { TemplateAssignments = [] };
        var snapshotStore = new PlayfieldTransferTests.SnapshotStore();
        using var snapshot = new CharacterSnapshotService(snapshotStore, snapshotStore, w.Logger);
        var rewards = new QuestRewardTable(data, minter, w.Logger);
        var journal = new QuestService(quests, store, items, w.Flush, w.Logger, () => w.Now, w.Dao, snapshot, rewards);
        var ids = new Ids();
        var persistence = new NoIndependentTrade();
        var trades = new TradeService(w.Logger, data, catalog, minter, ids, w.Flush, persistence);
        var scripts = new KnubotCatalog(data, quests, catalog, w.Logger);
        long time = 100;
        var service = new KnubotService(scripts,
            new KnubotEffectServices(journal, minter, w.Flush, trades, new InventoryActionService(persistence, w.Flush, ids, w.Logger)),
            w.Logger, () => time);
        const string outside = "THOH", inside = "TWOO";
        NpcCharacter npc = w.AddNpc(outside, accepted: false, spawnHash: outside);
        NpcCharacter next = w.AddNpc(inside, accepted: false, instance: 223, spawnHash: inside);
        var open = new KnuBotOpenChatWindowMessageHandler(service);
        var answer = new KnuBotAnswerMessageHandler(service);
        var offer = new KnuBotTradeMessageHandler(service);
        var finish = new KnuBotFinishTradeMessageHandler(service);
        const string turnIn = "QJ6Q";
        (string Quest, string Target, int Kills, int Reward)[] objectives =
        [
            ("VRXD", "SKEE", 4, 260654), ("AQSN", "KGBP", 12, 260653),
            ("6WZE", "SHWN", 15, 260652), ("ACSQ", "VAHO", 20, 260655)
        ];

        TickOpen(npc);
        Assert.HasCount(0, w.Session.Messages.OfType<KnuBotAnswerListMessage>().SelectMany(p => p.DialogOptions));
        Assert.HasCount(0, journal.GetLog(w.Player).Quests);
        service.TryClose(w.Session, npc.Identity);
        var teammate = TestWorld.CreatePlayer(112);
        teammate.Name = "Teammate";
        teammate.Stats.Set(CharacterStat.Level, 200);
        w.Player.Stats.Set(CharacterStat.Level, 200);
        teammate.Playfield = w.Player.Playfield;
        teammate.Position = w.Player.Position;
        teammate.Session = new Session();
        teammate.Session.BindPlayer(teammate);
        w.Player.Name = "Tester";
        w.Teams.AttachPlayer(w.Player);
        w.Teams.AttachPlayer(teammate);
        TeamAction(w.Player, teammate, CharacterActionType.TeamRequestInvite);
        TeamAction(teammate, w.Player, CharacterActionType.TeamRequestReply);
        Assert.IsNotNull(w.Teams.GetMissionTeam(w.Player));
        Choose(npc, "Start or resume Finding answers.");
        Assert.HasCount(4, journal.GetLog(w.Player).Quests);
        Assert.HasCount(4, w.Session.Messages.OfType<QuestFullUpdateMessage>().SelectMany(p => p.Quests));
        long firstAssigned = Get(objectives[0].Quest).AssignedAtUtc.Ticks;
        Assert.IsTrue(journal.TryAbandon(w.Player, QuestJournal.JournalInstance(objectives[1].Quest)));
        w.Now = w.Now.AddSeconds(1);
        Choose(npc, "Start or resume Finding answers.");
        Assert.AreEqual(firstAssigned, Get(objectives[0].Quest).AssignedAtUtc.Ticks);
        Assert.AreEqual(w.Now, Get(objectives[1].Quest).AssignedAtUtc);

        for (int i = 0; i < objectives.Length; i++)
        {
            var objective = objectives[i];
            NpcCharacter target = w.AddNpc(objective.Target, accepted: false, instance: 230 + i, spawnHash: objective.Target);
            for (int kill = 1; kill < objective.Kills; kill++)
                journal.OnNpcKilled(target, [w.Player]);
            Assert.AreEqual(objective.Kills - 1, Get(objective.Quest).Progress);
            Assert.IsFalse(Has(objective.Reward));
            SelectDurableRun(objective.Quest);
            journal.OnNpcKilled(target, [w.Player]);
            Assert.AreEqual(QuestState.Completed, Get(objective.Quest).State, w.Logger.LastError);
            Assert.IsTrue(Has(objective.Reward));
            MirrorDurableRow(objective.Quest);
        }

        w.Player.QuestLog = null;
        journal.Restore(w.Player);
        Assert.IsTrue(objectives.All(obj => Get(obj.Quest).State == QuestState.Completed));
        Choose(npc, "Hand in the four samples.");
        Assert.AreEqual(4, w.Session.Messages.OfType<KnuBotStartTradeMessage>().Single().NumberOfItemSlotsInTradeWindow);
        Offer(objectives[2].Reward);
        Finish();
        Assert.IsTrue(Has(objectives[2].Reward));
        Assert.IsTrue(Get(turnIn).IsActive);
        Assert.IsFalse(w.Dao.Rewards.Values.Any(value => value.QuestId == turnIn));
        Choose(npc, "Hand in the four samples.");
        foreach (var objective in objectives)
            Offer(objective.Reward);
        SelectDurableRun(turnIn);
        w.Dao.Failure = new InvalidOperationException("Fixture rejects the whole hand-in transaction.");
        Finish();
        w.Dao.Failure = null;
        Assert.IsTrue(objectives.All(obj => Has(obj.Reward)));
        Assert.IsTrue(Get(turnIn).IsActive);
        Assert.IsFalse(w.Dao.Rewards.Values.Any(value => value.QuestId == turnIn));

        Choose(npc, "Hand in the four samples.");
        foreach (var objective in objectives)
            Offer(objective.Reward);
        Finish();
        Assert.AreEqual(QuestState.Completed, Get(turnIn).State, w.Logger.LastError);
        Assert.IsTrue(MissionBits.Has(w.Player.Stats, 146));
        Assert.IsTrue(objectives.All(obj => !Has(obj.Reward)));
        Assert.HasCount(1, w.Dao.Rewards.Values.Where(value => value.QuestId == turnIn));
        Assert.IsTrue(Get("4D58").IsActive);
        Finish();
        Assert.HasCount(1, w.Dao.Rewards.Values.Where(value => value.QuestId == turnIn));

        SelectDurableRun("4D58");
        // This exchange fixture has no private playfield. The encounter acceptance test reaches this handoff through dialogue.
        Assert.IsTrue(journal.TryComplete(w.Player, "4D58", out _));
        Assert.AreEqual(QuestState.Completed, Get("4D58").State, w.Logger.LastError);
        Assert.IsTrue(Get("R0A7").IsActive);

        // Seed the native components to exercise the exchange and reward capacity independently of combat.
        w.Add(260525, placement: 64, instanceId: 41);
        w.Add(260526, placement: 65, instanceId: 42);
        w.Add(260527, placement: 66, instanceId: 43);
        Choose(npc, "Hand in the bomb components.");
        foreach (int component in new[] { 260525, 260526, 260527 })
            Offer(component);
        SelectDurableRun("R0A7");
        foreach (var page in new[] { w.Player.Inventory.Inventory, w.Player.Inventory.Overflow })
            for (int slot = page.Offset; slot < page.Offset + page.Capacity; slot++)
                Assert.IsTrue(page.Add(slot, TestWorld.CreateItem()));
        Assert.IsFalse(w.Player.Inventory.HasRoomFor(1));
        int cash = w.Player.Stats.GetOrZero(CharacterStat.Cash);
        Finish();
        Assert.IsTrue(Get("R0A7").IsRewardPending, w.Logger.LastError);
        Assert.IsFalse(Has(260523));
        Assert.AreEqual(cash, w.Player.Stats.GetOrZero(CharacterStat.Cash));
        Assert.AreEqual(0, w.Dao.Items[41].ContainerType);
        Assert.AreEqual(0, w.Dao.Items[42].ContainerType);
        Assert.AreEqual(0, w.Dao.Items[43].ContainerType);
        Finish();
        Assert.HasCount(1, w.Dao.Rewards.Values.Where(value => value.QuestId == "R0A7"));

        MirrorDurableRow("R0A7");
        w.Player.QuestLog = null;
        w.Player.Inventory.Inventory.Remove(w.Player.Inventory.Inventory.Offset);
        journal.Restore(w.Player);
        Assert.AreEqual(QuestState.Completed, Get("R0A7").State, w.Logger.LastError);
        Assert.AreEqual(cash + 400_000, w.Player.Stats.GetOrZero(CharacterStat.Cash));
        Assert.HasCount(1, w.Player.Inventory.Inventory.Content.Values.Where(item => item.LowId == 260523 && item.Quality == 1));
        Assert.IsTrue(Get("FPIA").IsActive);

        PlayerQuest Get(string hash) => journal.GetLog(w.Player).Quests[hash];
        bool Has(int id) => w.Player.Inventory.Inventory.Content.Values.Any(item => item.LowId == id);
        void TeamAction(Player actor, Player target, CharacterActionType action) =>
            Assert.IsTrue(w.Teams.TryHandle(actor, new CharacterActionMessage
            { Identity = actor.Identity, Action = action, Target = target.Identity, Parameter2 = 1 }));
        void SelectDurableRun(string hash)
        {
            var row = store.TemplateAssignments![(w.Player.Identity.Instance, hash)];
            w.Dao.CharacterQuest = new CharacterQuestCompletionSnapshotData
            {
                CharacterId = row.CharacterId, QuestId = hash, Source = row.Source, State = row.State,
                AssignedAtUtcTicks = row.AssignedAtUtcTicks, UpdatedAtUtcTicks = row.UpdatedAtUtcTicks,
                RequiredCount = row.RequiredCount, Progress = row.Progress
            };
        }
        void MirrorDurableRow(string hash)
        {
            var stored = store.TemplateAssignments![(w.Player.Identity.Instance, hash)];
            stored.Progress = w.Dao.CharacterQuest!.Progress;
            stored.State = w.Dao.CharacterQuest.State;
            stored.UpdatedAtUtcTicks = w.Dao.CharacterQuest.UpdatedAtUtcTicks;
        }
        void Tick()
        {
            for (int i = 0; i < 12; i++)
            {
                time += 25;
                service.Tick(w.Player.Playfield!);
            }
        }
        void TickOpen(NpcCharacter actor)
        {
            service.TryClose(w.Session, npc.Identity);
            service.TryClose(w.Session, next.Identity);
            w.Session.Messages.Clear();
            open.Handle(new KnuBotOpenChatWindowMessage { Target = actor.Identity }, w.Session);
            Tick();
        }
        void Choose(NpcCharacter actor, string text)
        {
            TickOpen(actor);
            var frame = w.Session.Messages.OfType<KnuBotAnswerListMessage>().Single();
            int index = Array.FindIndex(frame.DialogOptions.ToArray(), reply => reply.Text == text);
            Assert.IsTrue(index >= 0, text);
            w.Session.Messages.Clear();
            answer.Handle(new KnuBotAnswerMessage { Target = actor.Identity, Answer = index }, w.Session);
            Tick();
        }
        void Offer(int itemId)
        {
            int slot = w.Player.Inventory.Inventory.Content.Single(pair => pair.Value.LowId == itemId).Key;
            offer.Handle(new KnuBotTradeMessage
            {
                Target = npc.Identity, Action = KnuBotTradeAction.Add,
                Container = new Identity { Type = IdentityType.Inventory, Instance = slot }
            }, w.Session);
        }
        void Finish()
        {
            finish.Handle(new KnuBotFinishTradeMessage { Target = npc.Identity }, w.Session);
            Tick();
        }
    }

    [TestMethod]
    public void SarahRestoreUsesExistingExactJournalBuildersForOnlyActiveMissions()
    {
        using var w = new World(); w.Activate(AuthoredQuestFixture.DeliverArmor);
        w.Service.Restore(w.Player);
        var tip = w.Session.Messages.OfType<QuestFullUpdateMessage>().Single().Quests.Single();
        Assert.AreEqual(unchecked((int)0x555BE9F6), tip.QuestId.Instance); Assert.AreEqual(158429, tip.MissionIconId);
        Assert.AreEqual(unchecked((int)0x78E0FC69), tip.UnknownId1.Instance);
        w.Session.Messages.Clear(); w.Dao.Missions[new(111, AuthoredQuestFixture.DeliverArmor)].State = DaoState.Completed;
        w.Service.Restore(w.Player); Assert.AreEqual(0, w.Session.Messages.Count);
    }

    [TestMethod]
    public void StrongboxPreservesLockpickAndFactoryTurnInPublishesOnlyAfterCommit()
    {
        using var w = new World(); var lockpick = w.Add(95577); w.Activate(AuthoredQuestFixture.Strongbox);
        Assert.IsTrue(w.Service.TryUseLockpickOnStrongbox(w.Player, Slot, lockpick));
        Assert.AreSame(lockpick, w.Player.Inventory.Inventory.Content[64]); Assert.AreEqual(104, w.Dao.Items[10].ContainerType);
        Assert.AreEqual(DaoState.Completed, w.Dao.GetMission(new(111, AuthoredQuestFixture.Strongbox)).State);
        Assert.AreEqual(DaoState.Active, w.Dao.GetMission(new(111, AuthoredQuestFixture.DeliverFactory)).State);
        var factory = w.Player.Inventory.Inventory.Content.Single(pair => pair.Value.LowId == 248306);
        w.Session.Messages.Clear(); w.Player.Stats.Set(CharacterStat.Cash, 20); int accepted = 0;
        w.Dao.BeforeCommit = pending => { Assert.AreEqual(0, accepted); Assert.AreEqual(0, w.Session.Messages.Count); Assert.AreEqual(20, w.Player.Stats.GetOrZero(CharacterStat.Cash)); };
        Assert.IsTrue(w.Service.TryTurnInFactory(w.Player, new() { Type = IdentityType.Inventory, Instance = factory.Key }, factory.Value, () => accepted++));
        Assert.AreEqual(1, accepted); Assert.AreEqual(1260, w.Player.Stats.GetOrZero(CharacterStat.Cash));
        Assert.AreEqual(DaoState.Completed, w.Dao.GetMission(new(111, AuthoredQuestFixture.DeliverFactory)).State);
        Assert.AreEqual(DaoState.Active, w.Dao.GetMission(new(111, AuthoredQuestFixture.TalkSarah)).State);
        Assert.AreEqual(DaoState.Active, w.Dao.GetMission(new(111, AuthoredQuestFixture.BuyNano)).State);
        Assert.IsTrue(w.Player.Inventory.Inventory.Content.Values.Any(item => item.LowId == 296572));
    }

    [TestMethod]
    public void AuthoredCarriedRulesIncludeItemsInsideCarriedBags()
    {
        const int questItemId = 900010;
        const int bagSlot = 65;
        const int itemSlot = 3;
        var content = new InteractionContent
        {
            Actions =
            {
                ["offer"] = new() { RejectCarried = [questItemId] },
                ["inspect"] = new() { AnyCarried = [questItemId] },
                ["recover"] = new() { Grants = [new() { ItemId = questItemId, SkipIfCarried = true }] }
            }
        };
        using var w = new World(content: content);
        var item = w.Add(questItemId);
        Assert.IsTrue(w.Player.Inventory.Inventory.Content.Remove(Slot.Instance));
        var bag = TestWorld.CreateItem(instanceId: 11);
        bag.Identity = new Identity { Type = IdentityType.Container, Instance = 11 };
        Assert.IsTrue(w.Player.Inventory.Inventory.Add(bagSlot, bag));
        var page = w.Player.Inventory.GetOrCreateBackpackPage(bag, bag.Identity,
            new Identity { Type = IdentityType.Inventory, Instance = bagSlot });
        Assert.IsTrue(page.Add(itemSlot, item));
        page.IsHydrated = true;
        var row = w.Dao.Items[item.InstanceId];
        row.ContainerType = (int)page.Identity.Type;
        row.ContainerInstance = page.Identity.Instance;
        row.ContainerPlacement = itemSlot;

        Assert.IsFalse(w.Service.TryExecuteAction(w.Player, "offer"));
        Assert.IsTrue(w.Service.TryExecuteAction(w.Player, "inspect"));
        Assert.IsTrue(w.Service.TryExecuteAction(w.Player, "recover"));
        Assert.IsTrue(w.Service.TryExecuteAction(w.Player, "recover"));
        Assert.AreSame(item, page.Content[itemSlot]);
        Assert.AreEqual(1, w.Dao.Items.Values.Count(x => x.LowId == questItemId));
        Assert.AreEqual(1, w.Player.Inventory.EnumerateHeldItems().Count(x => x.LowId == questItemId));
    }

    static Identity Slot => new() { Type = IdentityType.Inventory, Instance = 64 };
    static AuthoredQuestCatalog LoadCatalog() => AuthoredQuestCatalog.Load(Path.Combine(AppContext.BaseDirectory, "Content"));
    static byte[] JournalBody(MessageBody message) => new ZoneMessageCodec().Serialize(message, 0, 111)[16..];

    static readonly Lazy<IGameData> RuntimeData = new(() => new GameDataStore(new StubLogger()));

    internal sealed class World : IDisposable
    {
        internal readonly Player Player = TestWorld.CreatePlayer(111);
        internal readonly Session Session = new();
        internal readonly AuthoredMissionTestDao Dao = new();
        internal readonly AuthoredQuestCatalog Catalog;
        internal readonly AuthoredQuestService Service;
        internal readonly ErrorLogger Logger = new();
        internal readonly DynelRegistry Registry = new();
        internal readonly NpcContentActivationService Npcs;
        internal readonly TeamService Teams = new(dispatchOnOwner: (_, action) => action());
        internal DateTime Now = new(2026, 9, 8, 12, 0, 0, DateTimeKind.Utc);
        readonly InventoryFlushService _flush;
        internal InventoryFlushService Flush => _flush;
        readonly ServiceProvider _services;
        internal World(int playfield = 6553, InteractionContent? content = null, bool allowOfferParking = false)
        {
            Catalog = content == null ? LoadCatalog() : new(content);
            Player.Session = Session; Session.BindPlayer(Player);
            Player.Playfield = (Playfield)RuntimeHelpers.GetUninitializedObject(typeof(Playfield));
            typeof(Playfield).GetField("<Identity>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Player.Playfield, new Identity { Type = IdentityType.Playfield, Instance = playfield });
            typeof(Playfield).GetField("<ResourceId>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Player.Playfield, playfield);
            var locality = new PlayfieldLocality(playfield, null);
            Npcs = new(Player.Playfield, Registry, locality, new StubItemBuilder(), new TemplateCatalog());
            typeof(Playfield).GetField("_lifecycleSync", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Player.Playfield, new Lock());
            typeof(Playfield).GetField("_tickSync", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Player.Playfield, new Lock());
            typeof(Playfield).GetField("_pendingStatRebases", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Player.Playfield,
                new System.Collections.Concurrent.ConcurrentDictionary<Character, byte>());
            _services = new ServiceCollection().AddSingleton<IGameData>(_ => RuntimeData.Value).AddSingleton(locality).AddSingleton(Registry).AddSingleton(Npcs).AddSingleton(Teams).BuildServiceProvider();
            typeof(Playfield).GetField("_serviceProvider", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Player.Playfield, _services);
            Registry.Register(Player);
            var manager = (PlayfieldManager)RuntimeHelpers.GetUninitializedObject(typeof(PlayfieldManager));
            typeof(PlayfieldManager).GetField("_sync", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(manager, new Lock());
            typeof(PlayfieldManager).GetField("_playersByCharacterId", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(manager, new Dictionary<int, Player>());
            _flush = new(new Lazy<PlayfieldManager>(() => manager),
                allowOfferParking ? new OfferParkingFlush(Dao) : new NoIndependentFlush(), new StubLogger());
            Service = new(Dao, _flush, new StubItemBuilder(), new TemplateCatalog(), new Ids(), Catalog, Logger, () => Now);
        }
        internal void Activate(string quest)
        {
            var definition = Catalog.Definitions.Single(value => value.QuestId == quest);
            Assert.IsTrue(Dao.Execute(111, tx => AuthoredMissionProgression.Offer(tx, definition, Now.Ticks)));
            Assert.IsTrue(Dao.Execute(111, tx => AuthoredMissionProgression.Accept(tx, definition, Now.Ticks))); Dao.Calls = 0;
        }
        internal Item Add(int template, int placement = 64, int instanceId = 10)
        {
            var item = TestWorld.CreateItem(lowId: template, highId: template, instanceId: instanceId);
            Player.Inventory.Inventory.Add(placement, item);
            Dao.Items.Add(instanceId, new() { InstanceId = instanceId, ContainerType = 104, ContainerInstance = 111, ContainerPlacement = placement,
                ItemType = item.Identity.Type != IdentityType.None ? (int)item.Identity.Type : item.Definition.ItemType,
                LowId = template, HighId = template, Quality = 1, StackCount = 1, Source = (byte)item.Source });
            return item;
        }
        internal NpcCharacter AddNpc(string contentIdentity, bool accepted = true, bool vendor = false, int instance = 222, string? spawnHash = null)
        {
            var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = instance }, new StubItemBuilder())
            { Playfield = Player.Playfield, Position = Player.Position, Name = "Fixture accepted actor", SpawnHash = spawnHash };
            Registry.Register(npc);
            if (accepted) Npcs.Bind(npc, new("fixture:" + instance, "accepted-test-contract", contentIdentity,
                Player.Playfield!.Identity.Instance, vendor));
            return npc;
        }
        public void Dispose() { _flush.Dispose(); _services.Dispose(); }
    }
    sealed class Ids : IItemInstanceIdAllocator { int _next = 1000; public int Allocate() => _next++; }
    internal sealed class ErrorLogger : ZoneEngine_New.Core.Logging.IZoneLogger
    {
        internal string LastError = string.Empty;
        public void Debug(string message) { }
        public void Info(string message) { }
        public void Warn(string message) { }
        public void Error(string message) => LastError = message;
        public void Error(Exception exception, string message) => LastError = message + " " + exception;
        public ZoneEngine_New.Core.Logging.IZoneLogger CreateForPlayfield(int playfieldId) => this;
    }
    sealed class TemplateCatalog : IItemTemplateCatalog
    {
        public bool TryGet(int id, out ItemTemplate template) { template = Require(id); return true; }
        public ItemTemplate Require(int id) => new() { Id = id, Quality = 1 };
    }
    sealed class NoIndependentFlush : ICharacterCoalesceCommit
    { public void Persist(IReadOnlyList<ItemInstanceRecord> inserts, IReadOnlyList<ItemLocationUpdate> updates, int owner, IReadOnlyList<int> nanos, IReadOnlyList<ActiveNanoRecord>? activeNanos, IReadOnlyList<SkillLockRecord>? skillLocks) => throw new InvalidOperationException("No independent item transaction expected."); }
    sealed class OfferParkingFlush(AuthoredMissionTestDao dao) : ICharacterCoalesceCommit
    {
        public void Persist(IReadOnlyList<ItemInstanceRecord> inserts, IReadOnlyList<ItemLocationUpdate> updates, int owner,
            IReadOnlyList<int> nanos, IReadOnlyList<ActiveNanoRecord>? activeNanos, IReadOnlyList<SkillLockRecord>? skillLocks)
        {
            Assert.AreEqual(0, inserts.Count);
            foreach (ItemLocationUpdate location in updates)
            {
                Assert.AreEqual(owner, location.ContainerInstance);
                var row = dao.Items[location.InstanceId];
                row.ContainerType = location.ContainerType;
                row.ContainerInstance = location.ContainerInstance;
                row.ContainerPlacement = location.ContainerPlacement;
                row.StackCount = location.StackCount ?? row.StackCount;
            }
        }
    }
    sealed class NoIndependentTrade : ITradePersistence, IInventoryMutationPersistence
    {
        public void Persist(TradePersistenceBatch batch) => throw new InvalidOperationException("The authored mission owns this trade.");
        public void Persist(InventoryMutationBatch batch) => throw new InvalidOperationException("No independent inventory mutation expected.");
    }
    internal sealed class Session : IZoneSession, IGameTimeSession
    {
        internal readonly List<object> Messages = [];
        public SessionState State { get; set; } = SessionState.InPlay;
        public Player? Player { get; private set; }
        public void BindPlayer(Player player) => Player = player;
        public void UnbindPlayer() => Player = null;
        public bool TransferToPlayfield(Playfield destination, AORebirth.Core.Vector.Vector3 landing) => throw new NotSupportedException();
        public DateTime? GameTimeSynchronizedAtUtc { get; private set; }
        public int GameTimeServerSeconds { get; private set; }
        public void RecordGameTimeSynchronization(DateTime utcNow, int serverSeconds)
        {
            GameTimeSynchronizedAtUtc = utcNow;
            GameTimeServerSeconds = serverSeconds;
        }
        public void Send(byte[] packet) => Messages.Add(packet);
        public void Send(Message message) => Messages.Add(message.Body);
        public void Send(MessageBody body) => Messages.Add(body);
        public void Send(MessageBody body, int sender, int receiver) => Send(body);
        public void SendInitiateCompression() => throw new NotSupportedException();
        public void Close() => State = SessionState.Closed;
    }
}
