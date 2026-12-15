namespace ZoneEngine_New.Tests;

using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using SmokeLounge.AOtomation.Messaging.GameData;

using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Logging;

[TestClass]
public sealed class LevelingArmorHydrationTests
{
    [TestMethod]
    [DataRow(59, 57, 57, 59)]
    [DataRow(59, 61, 61, 59)]
    [DataRow(205, 201, 200, 200)]
    public void Hydration_reports_raw_quality_without_repairing_the_item(int level, int stored, int hydrated, int expected)
    {
        var row = Armor(17, stored);
        var (player, log) = Hydrate(level, row);

        Assert.AreEqual($"LEVELING_ARMOR_QL_MISMATCH character=501 instance=1017 low=11 high=12 slot=17 level={level} " +
            $"actualQl={stored} expectedQl={expected} hydratedQl={hydrated}", log.Warnings.Single());
        Assert.AreEqual(stored, row.Quality);
        Assert.AreEqual(hydrated, player.Inventory.Armor.Content[17].Quality);
        Assert.IsNull(player.Inventory.TakeDirty());
    }

    [TestMethod]
    [DataRow(59, 59)]
    [DataRow(5, 10)]
    [DataRow(220, 200)]
    public void Matching_capped_and_fixed_armor_and_unworn_items_do_not_warn(int level, int quality)
    {
        var (player, log) = Hydrate(level,
            Armor(17, quality), Armor(18, 30, 13, 13), Armor(19, 20, 14, 15),
            Armor(64, 45, page: IdentityType.Inventory), Armor(49, 45, page: IdentityType.SocialPage));

        Assert.AreEqual(3, player.Inventory.Armor.Content.Count);
        Assert.AreEqual(0, log.Warnings.Count);
        Assert.IsNull(player.Inventory.TakeDirty());
    }

    static ItemInstanceRecord Armor(int slot, int quality, int low = 11, int high = 12, IdentityType page = IdentityType.ArmorPage)
        => new()
        {
            InstanceId = 1000 + slot, ContainerType = (int)page, ContainerInstance = 501, ContainerPlacement = slot,
            LowId = low, HighId = high, Quality = quality, StackCount = 1
        };

    static (Player, WarningLog) Hydrate(int level, params ItemInstanceRecord[] items)
    {
        var log = new WarningLog();
        var catalog = new StubCatalog().Add(11, 10).Add(12, 200).Add(13, 30)
            .Add(14, 1, flags: 0x800).Add(15, 200, flags: 0x800);
        foreach (int id in new[] { 11, 12, 13 })
        {
            catalog.Require(id).Stats[CharacterStat.MoreFlags] = 0x800;
        }
        var builder = new ItemBuilder(catalog, log);
        var data = new StubGameData(HashItemCatalog.Parse("{}")) { AllowMissingXpLevels = true };
        var player = new Player(new Identity { Type = IdentityType.CanbeAffected, Instance = 501 }, log, builder);
        new PlayerHydrator(builder, data).Apply(player, new CharacterHydrationResult
        {
            Character = new CharacterRecord { Id = 501, Name = "ArmorTest", Playfield = 1, HeadingW = 1 },
            Stats = CharacterHydrationValidator.RequiredSpawnStats.Select(stat => new StatRecord
            {
                StatId = (int)stat, StatValue = stat switch { CharacterStat.Level => level, CharacterStat.Flags => 0, _ => 1 }
            }).ToArray(),
            Items = items
        });
        return (player, log);
    }

    sealed class WarningLog : IZoneLogger
    {
        public List<string> Warnings { get; } = [];
        public void Warn(string message) => Warnings.Add(message);
        public void Debug(string message) { }
        public void Info(string message) { }
        public void Error(string message) => Assert.Fail(message);
        public void Error(Exception exception, string message) => Assert.Fail(message + exception);
        public IZoneLogger CreateForPlayfield(int playfieldId) => this;
    }
}
