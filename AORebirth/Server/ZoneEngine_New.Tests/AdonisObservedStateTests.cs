namespace ZoneEngine_New.Tests;

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.Characters;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Nanos;
using ZoneEngine_New.Core.Entities;

public sealed partial class AdonisCombatProgressionTests
{
    [TestMethod]
    [TestCategory("AdonisObservedState")]
    [DataRow("MSOR", 0)] [DataRow("MLOE", 0)] [DataRow("MSOD", 0)]
    [DataRow("MSOR", 50000)] [DataRow("MLOE", 50000)] [DataRow("MSOD", 50000)]
    public void ObservedRecipientStateIsolatesFactionBeforeResearch(string hash, int controlFaction)
        => ObservedRecipientCase(hash, controlFaction, false);

    [TestMethod]
    [TestCategory("AdonisObservedModifiers")]
    [DataRow(0)] [DataRow(50000)]
    public void ObservedWornItemsPerksAndPersistedBuffsKeepTheSameFactionGate(int faction)
        => ObservedRecipientCase("MSOR", faction, true);

    static void ObservedRecipientCase(string hash, int controlFaction, bool withEquipment)
    {
        string? path = Environment.GetEnvironmentVariable("AO_REBIRTH_ADONIS_CHARACTER_SNAPSHOT");
        if (string.IsNullOrEmpty(path)) Assert.Inconclusive("Select the authorized private read-only snapshot explicitly.");
        using var snapshot = JsonDocument.Parse(File.ReadAllText(path!));
        var rows = snapshot.RootElement.GetProperty("rows").EnumerateArray()
            .Select(x => JsonDocument.Parse(x.GetString()!)).ToArray();
        try
        {
            using var world = new CombatWorld(Canonical.Value, configured: true);
            ItemBuilder? realItems = withEquipment ? new(new ItemTemplateCatalog(Canonical.Value, new StubLogger()), new StubLogger()) : null;
            var player = world.Player(220, 5, 100, 0, side: 2, profession: 4, expansion: 2047, goal: 0, actualItems: realItems);
            player.Stats.Set(CharacterStat.SK, 0, StatDetail.Base); // An absent persisted balance is zero, not the fixture factory's level floor.
            foreach (var doc in rows.Where(d => d.RootElement.GetProperty("section").GetString() == "stat"))
            {
                var row = doc.RootElement;
                player.Stats.Set((CharacterStat)row.GetProperty("StatId").GetInt32(), row.GetProperty("Value").GetInt32());
            }
            player.TrainedPerks.Restore(rows.Where(d => d.RootElement.GetProperty("section").GetString() == "perk")
                .Select(d => d.RootElement.GetProperty("PacketId").GetInt32()));
            foreach (var doc in rows.Where(d => d.RootElement.GetProperty("section").GetString() == "research"))
                player.Research.Set(doc.RootElement.GetProperty("ResearchId").GetInt32(), doc.RootElement.GetProperty("RemainingXp").GetInt32());
            if (withEquipment)
            {
                var equipped = rows.Where(d => d.RootElement.GetProperty("section").GetString() == "equipment")
                    .Select(d => JsonSerializer.Deserialize<ItemInstanceRecord>(d.RootElement.GetRawText())!).ToArray();
                Assert.AreEqual(39, equipped.Length);
                player.Inventory.Apply(new CharacterHydrationResult { Items = equipped }, player.Identity.Instance, realItems!);
                Assert.AreEqual(39, player.Inventory.Equipment.Content.Count + player.Inventory.Armor.Content.Count
                    + player.Inventory.Implant.Content.Count);
                player.RebasePerkTemplates();
                foreach (var doc in rows.Where(d => d.RootElement.GetProperty("section").GetString() == "nano"))
                {
                    var row = doc.RootElement;
                    long expires = row.GetProperty("ExpiresAtUtcTicks").GetInt64();
                    if (expires <= DateTime.UtcNow.Ticks) continue;
                    int nano = row.GetProperty("NanoId").GetInt32();
                    player.TryRestoreBuff(NanoSpell.From(realItems!.CreateTemplate(nano, nano, 1)),
                        player.Identity, row.GetProperty("NanoInstance").GetInt32(), new DateTime(expires, DateTimeKind.Utc));
                }
            }
            player.Rebase();
            Assert.AreEqual(220, player.Stats.GetOrOne(CharacterStat.Level));
            Assert.AreEqual(2, player.Stats.GetOrZero(CharacterStat.Side));
            Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.OTUnredeemed));
            Assert.AreEqual(0, player.Stats.GetOrZero(CharacterStat.XPModifier, StatDetail.Base));
            Assert.IsTrue(player.Stats.GetOrZero(CharacterStat.XPModifier) > -100);
            if (withEquipment && Environment.GetEnvironmentVariable("AO_REBIRTH_ADONIS_MODIFIER_RESULT") is string result)
                File.WriteAllText(result + "." + controlFaction + ".json", JsonSerializer.Serialize(new
                {
                    XPModifier = player.Stats.GetOrZero(CharacterStat.XPModifier),
                    ActiveBuffs = player.Buffs.Count, Equipped = 39, TrainedPerks = player.TrainedPerks.Snapshot().Count(),
                    Faction = player.Stats.GetOrZero(CharacterStat.OTUnredeemed)
                }));
            Assert.IsFalse(player.IsNormalXpSuppressed);
            int goal = player.Stats.GetOrZero(CharacterStat.PersonalResearchGoal);
            Assert.AreEqual(2456, goal);
            Assert.IsTrue(player.TrySelectPersonalResearch(goal));
            Assert.IsTrue(player.ResearchCatalog.TryGet(goal, out var tier));
            Assert.AreEqual(54000000, tier.Xp);
            Assert.AreEqual(100, player.Stats.GetOrZero(CharacterStat.PersonalResearchLevel));
            var before = player.Research.Snapshot();
            int beforeSk = player.Stats.GetOrZero(CharacterStat.SK);
            // This control changes only the missing faction, in a disposable character.
            player.Stats.Set(CharacterStat.OTUnredeemed, controlFaction);
            var leader = world.Player(219, 0, 100, 50000, instance: 124);
            Join(world.Teams!, leader, player);
            Assert.IsTrue(world.Heckler(hash).ApplyDamage(leader, int.MaxValue / 2, HitType.Normal));
            if (controlFaction == 0)
                CollectionAssert.AreEqual(before, player.Research.Snapshot());
            else
            {
                Assert.IsTrue(player.Research.TryGetRemaining(goal, out int remaining));
                Assert.IsTrue(remaining > 0 && remaining < tier.Xp);
            }
            Assert.AreEqual(220, player.Stats.GetOrOne(CharacterStat.Level));
            Assert.AreEqual(beforeSk, player.Stats.GetOrZero(CharacterStat.SK));
        }
        finally { foreach (var doc in rows) doc.Dispose(); }
    }
}
