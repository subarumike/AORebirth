namespace ZoneEngine_New.Tests;

using System.Linq;
using AORebirth.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.WorldSimulation;
using Vector3 = AORebirth.Core.Vector.Vector3;

[TestClass]
public sealed class CamelotEntryTests
{
    [TestMethod]
    public void AvalonTerminalLandsOnCastleStairsWithoutReroutingTheExit()
    {
        var logger = new StubLogger();
        var root = RequirementMaskTests.Data.RootPath;
        var routes = TeleportDestinationCatalog.Load(root, logger);
        var data = new GameDataStore(logger, routes, root);
        DestinationsCatalog.Instance.ConfigureRoot(root);

        // The terminal and an unrelated door share the same instance in Avalon.
        var entry = TerminalEffect(505, 0xC02501F9);
        Assert.IsTrue(entry.Is(FunctionType.Teleport));
        Assert.IsTrue(PortalDoorLandingResolver.TryParseCoordinateDestination(entry.Arguments, out var target));
        Assert.AreEqual(120, target.PlayfieldId);
        var landing = target.Landing!;
        Assert.IsFalse(routes.SavesOnEffectArrival(505, 120, landing));

        // The original line's four-metre offset climbs the steps but kept the height
        // of the bottom of the flight. Keep its horizontal position to whole units.
        Assert.IsTrue(PortalDoorLandingResolver.TryResolveLineLanding(DestinationsCatalog.Instance, 120, 2, out var original));
        Assert.AreEqual(original.x, landing.x, 0.5);
        Assert.AreEqual(original.z, landing.z, 0.5);
        using var castle = PlayfieldWorldSimulation.Create(120, data.GetPlayfieldGeometry(120),
            data.GetPlayfieldMetaData(120), DestinationsCatalog.Instance, data, logger);
        Assert.IsTrue(castle.TrySnapToFloor(landing, out var floor));
        Assert.IsTrue(castle.TryRaycastDown(new Vector3(landing.x, landing.y + 1, landing.z), 2, out var stair));
        Assert.AreEqual(stair.y, floor.y, 0.01);

        var exit = TerminalEffect(120, 0xC0000078);
        Assert.IsTrue(exit.Is(FunctionType.LineTeleport));
        Assert.IsTrue(PortalDoorLandingResolver.TryParseLineDestination(exit.Arguments, out var back));
        Assert.AreEqual(505, back.PlayfieldId);
        Assert.AreEqual(6, (int)back.DestinationIndex);

        ItemSpell TerminalEffect(int playfield, uint instance)
        {
            var terminal = data.GetPlayfieldGeometry(playfield).Dynels!.Dynels.Single(d =>
                d.IdentityType == (int)IdentityType.Terminal && unchecked((uint)d.IdentityInstance) == instance);
            var template = DynelEventSpells.WithOnUseFromDynel(new ItemTemplate { Id = terminal.TemplateId }, terminal);
            return template.SpellList.Values.SelectMany(spells => spells)
                .Single(spell => spell.Is(FunctionType.Teleport) || spell.Is(FunctionType.LineTeleport));
        }
    }
}
