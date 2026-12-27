namespace ZoneEngine_New.Tests;

using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Entities;

[TestClass]
public sealed class BeastRegenerationTests
{
    [TestMethod]
    [DataRow(4331)]
    [DataRow(4391)]
    public void BeastRecoversAtCombatAndIdleRates(int playfield)
    {
        var data = RequirementMaskTests.Data;
        var row = data.GetPlayfieldSpawns(playfield).Spawns!.Single(s => s.HashText == "THBA");
        using var world = ShadowlandsRegenerationTests.Area(playfield);
        Assert.IsTrue(data.TryResolveMobTemplate(row.HashText, 300, out var template));
        Assert.AreEqual("The Beast", template.Name);
        var npc = new NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 111 }, new StubItemBuilder())
        {
            Playfield = world.Playfield,
            MobTemplate = template
        };
        foreach (var pair in template.Stats)
            npc.Stats.Set((CharacterStat)pair.Key, pair.Value);
        npc.RebaseStats();
        Assert.AreEqual(7600000, npc.Stats.GetOrZero(CharacterStat.MaxHealth));
        Assert.AreEqual(63333, npc.Stats.GetOrZero(CharacterStat.HealDelta));
        Measure(Identity.None, 63333);
        Measure(world.Second.Identity, 0);
        Measure(Identity.None, 63333);

        void Measure(Identity target, int perTick)
        {
            npc.SetFightingTarget(target);
            npc.Stats.Set(CharacterStat.Health, 1000000);
            for (int quarter = 1; quarter <= 256; quarter++)
            {
                npc.Tick(0.25);
                Assert.AreEqual(target != Identity.None, npc.IsInCombat);
                Assert.AreEqual(1000000 + quarter / 8 * perTick, npc.Stats.GetOrZero(CharacterStat.Health),
                    $"PF {playfield}, combat={npc.IsInCombat}, quarter {quarter}");
            }
        }
    }
}
