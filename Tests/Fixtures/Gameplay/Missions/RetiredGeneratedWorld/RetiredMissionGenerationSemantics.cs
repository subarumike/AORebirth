namespace SmokeLounge.AOtomation.Messaging.Tests
{
    using System;
    using Microsoft.VisualStudio.TestTools.UnitTesting;
    using ZoneEngine.Core.Missions;

    [TestClass]
    public sealed class RetiredMissionGenerationSemantics
    {
        [TestMethod]
        public void AcgNpcDifficultyReusesStableMissionQualityPolicy()
        {
            var first = new Random(0x12345678);
            var second = new Random(0x12345678);

            int firstLevel = MissionGenerationSettings.Current.Level.Sample(2, first);
            int firstHealth = MissionGenerationSettings.Current.Health.Sample(firstLevel, first);
            int secondLevel = MissionGenerationSettings.Current.Level.Sample(2, second);
            int secondHealth = MissionGenerationSettings.Current.Health.Sample(secondLevel, second);

            Assert.AreEqual(firstLevel, secondLevel);
            Assert.AreEqual(firstHealth, secondHealth);
            Assert.IsTrue(firstLevel >= 1 && firstLevel <= 4);
            Assert.IsTrue(firstHealth >= 50 && firstHealth <= 100);
            Assert.AreNotEqual(38, firstLevel);
            Assert.AreNotEqual(1221, firstHealth);
        }
    }
}
