namespace ZoneEngine_New.Tests
{
    using System;
    using System.Linq;
    using System.Security.Cryptography;
    using AORebirth.Core.GameData;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using SmokeLounge.AOtomation.Messaging.GameData;
    using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
    using Utility.GameData.Missions;
    using ZoneEngine.Core.Missions;
    using ZoneEngine_New.Core.Missions;

    [TestClass]
    public sealed class TeamMissionRollTests
    {
        private static readonly Identity Owner = new() { Type = IdentityType.CanbeAffected, Instance = 990101 };

        private static QuestAlternativeMessage Request() => new()
        {
            Identity = Owner,
            LevelSlider = 1,
            MissionTerminalIdentity = new Identity { Type = (IdentityType)0xDAC1, Instance = 12345 },
            QuestInfos = []
        };

        [TestMethod]
        [DataRow(85302, 1, false)]
        [DataRow(85303, 2, true)]
        [DataRow(85306, 3, false)]
        [DataRow(85305, 4, true)]
        [DataRow(85307, 5, false)]
        [DataRow(85304, 6, true)]
        public void TerminalOriginatorSelectsIndividualOrTeamRequest(int id, int selector, bool team)
        {
            var terminal = RequirementMaskTests.Catalog.Require(id);
            var request = Request();
            request.Unknown5 = checked((byte)terminal.Stats[CharacterStat.OriginatorType]);
            var body = GeneratedMissionWire.Write(request);
            Assert.AreEqual((byte)selector, body[25]);
            var decoded = GeneratedMissionWire.Read(body);
            Assert.IsTrue(GeneratedMissionWire.TryNormalizeTerminalRequest(decoded, selector, out var mode));
            Assert.IsTrue(GeneratedMissionWire.TryReadRequestMode(decoded, out var rollMode));
            Assert.AreEqual(mode, rollMode);
            Assert.AreEqual(team ? GeneratedMissionMode.Team : GeneratedMissionMode.Solo, mode);
        }

        [TestMethod]
        [DataRow(2)]
        [DataRow(4)]
        public void TeamOfferPreservesOriginalSelectorFlagsAndChoiceCount(int rosterCount)
        {
            QuestAlternativeMessage request = Request();
            request.Unknown5 = (byte)GeneratedMissionMode.Team;
            request.GoodBadSlider = 156;
            request.OpenHiddenSlider = 12;
            int next = 0x55569000;
            var destinations = MissionDestinationCatalog.Load(GameDataPaths.ResolveRuntimeRoot());
            var response = GeneratedMissionRollService.Generate(request, Owner, 60, 710, 500, 500,
                MissionLocationSide.Omni, 1201445827, 1234, 4567, () => next++, destinations, 1, 15,
                out var entrances, rosterCount);
            var batch = GeneratedMissionRollProjection.Create(request, response, 710, 60, 1234, 4567,
                DateTime.UtcNow, entrances);

            // The serialized N3 body starts at captured packet byte 16.
            byte[] body = GeneratedMissionWire.Write(response);
            Assert.AreEqual((byte)2, body[25]);
            Assert.AreEqual(request.LevelSlider, response.LevelSlider);
            Assert.AreEqual(-100, batch.GoodBadSlider);
            Assert.AreEqual(12, batch.OpenHiddenSlider);
            Assert.AreEqual(5, batch.Offers.Count);
            for (int i = 0; i < batch.Offers.Count; i++)
            {
                var live = response.QuestInfos[i];
                Assert.AreEqual(QuestInfo.TeamMissionFlag, live.Unknown4);
                Assert.AreEqual(rosterCount, live.ItemRewards.Length);
                Assert.AreEqual(0, batch.Offers[i].RewardCount);
                Assert.IsTrue(GeneratedMissionWire.TryReadOfferMode(batch.Offers[i], out var mode));
                Assert.AreEqual(GeneratedMissionMode.Team, mode);
                Assert.IsTrue(GeneratedMissionWire.TryReadTeamRewardChoices(batch.Offers[i], out var choices));
                CollectionAssert.AreEqual(
                    live.ItemRewards.Select(x => (x.LowId, x.HighId, x.Quality, x.Unknown1)).ToArray(),
                    choices.Select(x => (x.LowId, x.HighId, x.Quality, x.Unknown1)).ToArray());
            }

            var selected = batch.Offers[0];
            selected.OfferInstance++;
            Assert.IsFalse(GeneratedMissionWire.TryReadOfferMode(selected, out _));
            selected.OfferInstance--;
            selected.FrozenWireBody[25] = 3;
            Assert.IsFalse(GeneratedMissionWire.TryReadOfferMode(selected, out _));
            selected.FrozenWireSha256 = Convert.ToHexStringLower(SHA256.HashData(selected.FrozenWireBody));
            Assert.IsFalse(GeneratedMissionWire.TryReadOfferMode(selected, out _));
        }

        [TestMethod]
        public void SoloOfferKeepsExistingResponseWhenPartySizeIsAvailable()
        {
            var destinations = MissionDestinationCatalog.Load(GameDataPaths.ResolveRuntimeRoot());
            var request = Request();
            int next = 0x55569000;
            var standalone = GeneratedMissionRollService.Generate(request, Owner, 60, 710, 500, 500,
                MissionLocationSide.Omni, 1201445827, 1234, 4567, () => next++, destinations, 1, 15, out _);
            request.Unknown5 = (byte)GeneratedMissionMode.Solo;
            next = 0x55569000;
            var grouped = GeneratedMissionRollService.Generate(request, Owner, 60, 710, 500, 500,
                MissionLocationSide.Omni, 1201445827, 1234, 4567, () => next++, destinations, 1, 15, out var entrances, 4);
            var batch = GeneratedMissionRollProjection.Create(request, grouped, 710, 60, 1234, 4567,
                DateTime.UtcNow, entrances);

            CollectionAssert.AreEqual(GeneratedMissionWire.Write(standalone), GeneratedMissionWire.Write(grouped));
            foreach (var offer in batch.Offers)
            {
                Assert.IsTrue(GeneratedMissionWire.TryReadOfferMode(offer, out var mode));
                Assert.AreEqual(GeneratedMissionMode.Solo, mode);
                Assert.AreEqual(1, offer.RewardCount);
                Assert.IsFalse(GeneratedMissionWire.TryReadTeamRewardChoices(offer, out _));
            }
        }

        [TestMethod]
        public void TeamOfferRequiresTeamContextBeforeReservingWireIdentities()
        {
            var request = Request();
            request.Unknown5 = (byte)GeneratedMissionMode.Team;
            var destinations = MissionDestinationCatalog.Load(GameDataPaths.ResolveRuntimeRoot());
            Assert.ThrowsException<ArgumentException>(() => GeneratedMissionRollService.Generate(
                request, Owner, 60, 710, 500, 500, MissionLocationSide.Omni, 1201445827, 1234, 4567,
                () => throw new InvalidOperationException("Invalid roll reserved an identity."), destinations, 1, 15, out _));
        }
    }
}
