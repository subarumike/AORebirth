namespace ZoneEngine_New.Tests;

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

using AORebirth.Core.GameData;
using AORebirth.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Entities;
using ZoneEngine_New.Core.GameData;
using ZoneEngine_New.Core.Helpers;
using ZoneEngine_New.Core.Inventory;
using ZoneEngine_New.Core.MessageHandlers;
using ZoneEngine_New.Core.Movement;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.Playfield;
using ZoneEngine_New.Core.WorldSimulation;
using Quaternion = AORebirth.Core.Vector.Quaternion;
using Vector3 = AORebirth.Core.Vector.Vector3;

[TestClass]
public sealed class StealthMultiplierAndSpecialAttackTests
{
    [TestMethod]
    public void MissingStealthMultiplierIsRejectedAndDoesNotCacheAnEmptyTable()
    {
        string staged = RuntimeCatalogTests.StagedRoot();
        DirectoryInfo root = Directory.CreateTempSubdirectory("stealth-missing-");
        try
        {
            string path = Path.Combine(root.FullName, StealthMultiplierTable.FileName);
            AssertRejected(path, () => StealthMultiplierTable.Validate(root.FullName));
            AssertRejected(path, () => StealthMultiplierTable.Roll(root.FullName, 1000, 0));
            File.Copy(Path.Combine(staged, StealthMultiplierTable.FileName), path);
            StealthMultiplierTable.Validate(root.FullName);
            Assert.AreEqual(2, StealthMultiplierTable.Roll(root.FullName, 1000, 0));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [TestMethod]
    public void ZonePackagePreflightRejectsMissingStealthMultiplier()
    {
        AssertNoGameDataOverride();
        DirectoryInfo package = Directory.CreateTempSubdirectory("stealth-package-");
        try
        {
            string root = Path.Combine(package.FullName, "GameData");
            Directory.CreateDirectory(Path.Combine(root, "Playfields"));
            foreach (string file in new[] { "ItemTemplates.json", "VendingMachines.json", "MonsterData.json", "Xp.json", "AlienXp.json" })
                File.WriteAllText(Path.Combine(root, file), "{}");
            File.WriteAllBytes(Path.Combine(root, "items.dat"), [1]);

            AssertRejected(Path.Combine(root, StealthMultiplierTable.FileName),
                () => RuntimeStartup.ValidatePackage(package.FullName, skipPlayfieldPackagePin: true));
        }
        finally
        {
            package.Delete(recursive: true);
        }
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("{")]
    [DataRow("null")]
    [DataRow("{\"rows\":[]}")]
    [DataRow("{\"rows\":[{\"skill\":100,\"weights\":[]}]}")]
    [DataRow("{\"rows\":[{\"skill\":100,\"weights\":[1,-0.1]}]}")]
    [DataRow("{\"rows\":[{\"skill\":100,\"weights\":[1.1]}]}")]
    [DataRow("{\"rows\":[{\"skill\":100,\"weights\":[0,0]}]}")]
    [DataRow("{\"rows\":[{\"skill\":100,\"weights\":[1e400]}]}")]
    [DataRow("{\"rows\":[{\"skill\":-1,\"weights\":[1]}]}")]
    [DataRow("{\"rows\":[{\"skill\":100,\"weights\":[1]},{\"skill\":100,\"weights\":[0,1]}]}")]
    public void InvalidStealthMultiplierReportsEffectivePathAndReason(string contents)
        => CheckRejectedCatalog(path => File.WriteAllText(path, contents));

    [TestMethod]
    public void UnreadableStealthMultiplierReportsEffectivePathAndReason()
        => CheckRejectedCatalog(path => Directory.CreateDirectory(path));

    [TestMethod]
    [DataRow(0, 100, HitType.Normal)]
    [DataRow(100, 140, HitType.Critical)]
    public void AimedShotKeepsWeaponMaximumAndExistingCriticalBonus(int criticalChance, int expectedDamage, HitType expectedHitType)
    {
        using var fight = new SpecialAttackFight(RuntimeCatalogTests.StagedRoot(), maxDamage: 100, attackRating: 0,
            criticalChance: criticalChance);
        fight.Attacker.Stats.Set(CharacterStat.AimedShot, 99);
        fight.Fire(CharacterStat.AimedShot);
        Assert.AreEqual(expectedDamage, fight.DamageToTarget);
        Assert.AreEqual<HitType?>(expectedHitType, fight.Target.LastHitType);
        Assert.AreEqual(9, WeaponAmmo.Rounds(fight.Weapon));
    }

    [TestMethod]
    public void ShadeCanBackstabThroughSneakAttackBehindAnEngagedOpponent()
    {
        using var fight = new SpecialAttackFight(RuntimeCatalogTests.StagedRoot(), maxDamage: 100,
            attackRating: 1000, criticalChance: 0, specials: CanFlags.SneakAttack);
        fight.Attacker.Stats.Set(CharacterStat.Profession, (int)Profession.Shade);
        fight.Attacker.Stats.Set(CharacterStat.SneakAttack, 101);
        fight.Target.Rotation = new AORebirth.Core.Vector.Quaternion(0, 0, 0, 1);
        fight.Target.Position = new(0, 0, 1);
        fight.Attacker.Position = new(0, 0, 0);
        fight.Target.SetFightingTarget(new Identity { Type = IdentityType.CanbeAffected, Instance = 333 });
        fight.Fire(CharacterStat.SneakAttack);
    }

    [TestMethod]
    public void HighSkillAimedShotAppliesItsExistingCapBeforeAbsorb()
    {
        using var fight = new SpecialAttackFight(RuntimeCatalogTests.StagedRoot(), maxDamage: 7000, attackRating: 0, criticalChance: 0);
        fight.Attacker.Stats.Set(CharacterStat.AimedShot, 1000);
        fight.Target.Stats.Set(CharacterStat.AbsorbProjectileAC, 1800);

        // All positive bands at 1000 skill are at least 2x, so even the smallest roll reaches the existing 13000 cap.
        fight.Fire(CharacterStat.AimedShot);
        Assert.AreEqual(11200, fight.DamageToTarget);
        Assert.AreEqual(0, fight.Target.Stats.GetOrZero(CharacterStat.AbsorbProjectileAC));
        Assert.AreEqual<HitType?>(HitType.Normal, fight.Target.LastHitType);
    }

    [TestMethod]
    [DataRow(CharacterStat.FlingShot, 0, 20, 9)]
    [DataRow(CharacterStat.Burst, 100, 60, 7)]
    public void OtherRangedSpecialsRetainArmorAmmoAndBurstCriticalRules(CharacterStat special, int criticalChance,
        int expectedDamage, int expectedRounds)
    {
        AssertNoGameDataOverride();
        DirectoryInfo root = Directory.CreateTempSubdirectory("ordinary-special-");
        try
        {
            using var fight = new SpecialAttackFight(root.FullName, maxDamage: 100, attackRating: 400,
                criticalChance: criticalChance);
            fight.Fire(special);
            Assert.AreEqual(expectedDamage, fight.DamageToTarget);
            Assert.AreEqual<HitType?>(HitType.Normal, fight.Target.LastHitType);
            Assert.AreEqual(expectedRounds, WeaponAmmo.Rounds(fight.Weapon));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    static void CheckRejectedCatalog(Action<string> write)
    {
        AssertNoGameDataOverride();
        DirectoryInfo root = Directory.CreateTempSubdirectory("stealth-invalid-");
        try
        {
            string path = Path.Combine(root.FullName, StealthMultiplierTable.FileName);
            write(path);
            AssertRejected(path, () => StealthMultiplierTable.Validate(root.FullName));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    // #197 characterizes the current server contract. Which client message, if any, grants
    // a separate icon remains unverified. These tests make no assertion about the rendered UI.
    [TestMethod]
    [DataRow(Profession.Shade, 99, -1, 3, false)]
    [DataRow(Profession.Shade, 100, -1, 3, true)]
    [DataRow(Profession.Adventurer, 349, -1, 3, false)]
    [DataRow(Profession.Adventurer, 350, -1, 3, true)]
    [DataRow(Profession.Agent, 500, -1, 3, false)]
    [DataRow(Profession.Shade, 100, 1, 3, false)]
    [DataRow(Profession.Shade, 100, -1, 0, false)]
    [DataRow(Profession.Shade, 100, -1, 1, false)]
    public void BackstabChecksProfessionSkillFacingAndOtherOpponent(
        Profession profession, int skill, int z, int opponent, bool allowed)
    {
        using var fight = BackstabFight();
        Player player = fight.Attacker;
        player.Stats.Set(CharacterStat.Profession, (int)profession);
        player.Stats.Set(CharacterStat.SneakAttack, skill);
        player.Position = new Vector3(0, 0, z);
        fight.Target.SetFightingTarget(opponent == 0
            ? Identity.None : new Identity { Type = IdentityType.CanbeAffected, Instance = opponent });

        var result = SpecialAttacks.TryFire(player, fight.Target, CharacterStat.SneakAttack);
        Assert.AreEqual(allowed ? SpecialAttacks.FireResult.Fired : SpecialAttacks.FireResult.Dropped, result);
        Assert.AreEqual(allowed, player.SkillLocks.IsLocked((int)CharacterStat.SneakAttack, DateTime.UtcNow));
    }

    [TestMethod]
    public void BackstabRechecksEquippedHandBeforeFiring()
    {
        using var fight = BackstabFight();
        Player player = fight.Attacker;
        Assert.AreSame(fight.Weapon, player.Inventory.Equipment.Remove((int)WeaponSlots.Righthand));
        var ordinary = TestWorld.CreateItem(lowId: 1001, highId: 1001, instanceId: 2);
        ordinary.Definition.Stats[CharacterStat.ItemClass] = (int)ItemClass.Weapon;
        Assert.IsTrue(player.Inventory.Equipment.Add((int)WeaponSlots.Righthand, ordinary));
        player.RebaseWeapons();
        Assert.AreEqual(SpecialAttacks.FireResult.Dropped, SpecialAttacks.TryFire(player, fight.Target, CharacterStat.SneakAttack));
        Assert.IsFalse(player.SkillLocks.IsLocked((int)CharacterStat.SneakAttack, DateTime.UtcNow));

        Assert.IsTrue(player.Inventory.Equipment.Add((int)WeaponSlots.LeftHand, fight.Weapon));
        player.RebaseWeapons();
        Assert.AreEqual(SpecialAttacks.FireResult.Fired, SpecialAttacks.TryFire(player, fight.Target, CharacterStat.SneakAttack));
    }

    [TestMethod]
    public void BackstabExistingRequestAndWorldEntryPacketsCarrySneakAttackAndItsCooldown()
    {
        using var fight = BackstabFight();
        Player player = fight.Attacker;
        Playfield field = player.Playfield!;
        field.GetRequiredService<DynelRegistry>().Register(fight.Target);
        var codec = new ZoneMessageCodec();
        var handler = new CharSecSpecAttackMessageHandler();
        var original = Attach();
        var before = WorldEntry(original);
        var buttonStat = (int)CharacterStat.SneakAttack;
        Assert.AreEqual(100u, before.Stats2.Single(s => s.Value1 == buttonStat).Value2);
        Assert.AreEqual((uint)Profession.Shade, before.Stats2.Single(s => s.Value1 == (int)CharacterStat.Profession).Value2);
        Assert.AreEqual(fight.Weapon.LowId, before.InventorySlots.Single(s => s.Placement == (int)WeaponSlots.Righthand).ItemLowId);
        Assert.AreEqual(0, before.Unknown4.Length);

        // A synthetic 489 request is echoed but cannot execute. The actual client request
        // for Backstab on an eligible Shade has not been captured.
        Request(CharacterStat.Backstab);
        Assert.AreEqual(1, original.Sent.OfType<CharSecSpecAttackMessage>().Count());
        Assert.IsFalse(original.Sent.OfType<CharacterActionMessage>().Any(m => m.Action == CharacterActionType.SpecialUsed));
        Assert.AreEqual(0, fight.DamageToTarget);
        Request(CharacterStat.SneakAttack);
        Request(CharacterStat.SneakAttack);
        var used = original.Sent.OfType<CharacterActionMessage>().Single(m => m.Action == CharacterActionType.SpecialUsed);
        Assert.AreEqual(buttonStat, used.Parameter1);
        Assert.AreEqual(19, used.Parameter2);
        Assert.IsFalse(player.HasQueuedSpecial(CharacterStat.SneakAttack));

        // Both zone and reconnect use the same completion block. Exercise it again on
        // a replacement session and verify FullCharacter restores the existing lock.
        original.UnbindPlayer();
        var replacement = Attach();
        var restored = WorldEntry(replacement).Unknown4.Single();
        Assert.AreEqual(buttonStat, restored.Unknown2.Instance);
        Assert.AreEqual(used.Parameter2, restored.Unknown3);
        Assert.IsTrue(restored.Unknown4 > 0 && restored.Unknown4 <= restored.Unknown3);
        Assert.IsFalse(replacement.Sent.OfType<CharacterActionMessage>().Any(m => m.Action == CharacterActionType.SpecialUsed));

        RecordingZoneSession Attach()
        {
            var session = new RecordingZoneSession { State = SessionState.InPlay };
            session.BindPlayer(player);
            player.Session = session;
            return session;
        }

        void Request(CharacterStat stat)
        {
            var request = new CharSecSpecAttackMessage { Identity = player.Identity, Target = fight.Target.Identity, Stat = (int)stat };
            handler.Handle(codec.Deserialize(codec.Serialize(request, 1, 0))!.Body, original);
        }

        FullCharacterMessage WorldEntry(RecordingZoneSession session)
        {
            var full = player.BuildFullCharacterMessage();
            session.Send(full);
            const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
            var spawn = (SpawnService)RuntimeHelpers.GetUninitializedObject(typeof(SpawnService));
            typeof(SpawnService).GetField("_playfield", Private)!.SetValue(spawn, field);
            typeof(SpawnService).GetMethod("SendRetailWorldEntryCompletion", Private)!.Invoke(spawn, [session, player]);
            var message = session.Sent.OfType<SpecialAttackWeaponMessage>().Single();
            var wire = (SpecialAttackWeaponMessage)codec.Deserialize(codec.Serialize(message, 0, 1))!.Body;
            CollectionAssert.AreEquivalent(new[] { "MAAT", "DIIT", "BRAW" }, wire.Specials.Select(s => s.Unknown4).ToArray());
            return full;
        }
    }

    static SpecialAttackFight BackstabFight()
    {
        var fight = new SpecialAttackFight(GameDataPaths.ResolveRuntimeRoot(), maxDamage: 100, attackRating: 0, criticalChance: 0);
        Player player = fight.Attacker;
        player.Stats.Set(CharacterStat.Profession, (int)Profession.Shade);
        player.Stats.Set(CharacterStat.SneakAttack, 100);
        player.Position = new Vector3(0, 0, -1);
        fight.Target.Position = new Vector3(0, 0, 0);
        fight.Target.Rotation = new Quaternion(0, 0, 0, 1);
        fight.Target.SetFightingTarget(new Identity { Type = IdentityType.CanbeAffected, Instance = 3 });
        fight.Weapon.Definition.Stats[CharacterStat.Can] = (int)CanFlags.SneakAttack;
        fight.Weapon.Definition.Stats[CharacterStat.ItemClass] = (int)ItemClass.Weapon;
        fight.Weapon.Definition.Stats[CharacterStat.MaxEnergy] = 0;
        fight.Weapon.Definition.Stats[CharacterStat.AmmoType] = 0;
        fight.Weapon.Definition.Stats[CharacterStat.DamageType] = (int)CharacterStat.MeleeAC;
        Assert.IsTrue(player.Inventory.Equipment.Add((int)WeaponSlots.Righthand, fight.Weapon));
        player.RebaseWeapons();
        player.SetFightingTarget(fight.Target.Identity);
        return fight;
    }

    static void AssertRejected(string path, Action validate)
    {
        InvalidDataException error = Assert.ThrowsExactly<InvalidDataException>(validate);
        StringAssert.Contains(error.Message, path);
        Assert.IsNotNull(error.InnerException);
        Assert.IsFalse(string.IsNullOrWhiteSpace(error.InnerException.Message));
        StringAssert.Contains(error.Message, error.InnerException.Message);
    }

    static void AssertNoGameDataOverride()
        => Assert.IsTrue(string.IsNullOrEmpty(Environment.GetEnvironmentVariable(GameDataPaths.OverrideEnvironmentVariableName)));

    sealed class SpecialAttackFight : IDisposable
    {
        const int TargetHealth = 20000;
        readonly ServiceProvider _services;

        internal Player Attacker { get; }
        internal DamageTarget Target { get; }
        internal Item Weapon { get; }
        internal int DamageToTarget => TargetHealth - Target.Stats.GetOrZero(CharacterStat.Health);

        internal SpecialAttackFight(string root, int maxDamage, int attackRating, int criticalChance,
            CanFlags specials = CanFlags.AimedShot | CanFlags.FlingShot | CanFlags.Burst)
        {
            _services = new ServiceCollection()
                .AddSingleton<IGameData>(new StubGameData(HashItemCatalog.Parse("{}"), rootPath: root))
                .AddSingleton<DynelRegistry>()
                .AddSingleton<WorldSimulationAccess>()
                .BuildServiceProvider();
            var playfield = (Playfield)RuntimeHelpers.GetUninitializedObject(typeof(Playfield));
            const BindingFlags InstancePrivate = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(Playfield).GetField("_serviceProvider", InstancePrivate)!.SetValue(playfield, _services);
            typeof(Playfield).GetField("<FightModes>k__BackingField", InstancePrivate)!
                .SetValue(playfield, DistrictFightModes.None);

            Attacker = TestWorld.CreatePlayer(1);
            Attacker.Playfield = playfield;
            Attacker.Stats.Set(CharacterStat.AMSModifier, attackRating);
            Attacker.Stats.Set(CharacterStat.CriticalIncrease, criticalChance);
            Attacker.Stats.Set(CharacterStat.ProjectileDamageModifier, 0);
            Attacker.Stats.Set(CharacterStat.DamageOverrideType, 0);
            Attacker.Stats.Set(CharacterStat.Concealment, 500);
            Target = new DamageTarget { Playfield = playfield };
            Target.Stats.Set(CharacterStat.MaxHealth, TargetHealth);
            Target.Stats.Set(CharacterStat.Health, TargetHealth);
            Target.Stats.Set(CharacterStat.Perception, 1);
            Target.Stats.Set(CharacterStat.DMSModifier, 0);
            Target.Stats.Set(CharacterStat.CritialResistance, 0);
            Target.Stats.Set(CharacterStat.ProjectileAC, 10000);

            Weapon = TestWorld.CreateItem(can: specials);
            Weapon.Definition.Stats[CharacterStat.MinDamage] = 10;
            Weapon.Definition.Stats[CharacterStat.MaxDamage] = maxDamage;
            Weapon.Definition.Stats[CharacterStat.DamageBonus] = 40;
            Weapon.Definition.Stats[CharacterStat.DamageType] = (int)CharacterStat.ProjectileAC;
            Weapon.Definition.Stats[CharacterStat.MaxEnergy] = 10;
            Weapon.Definition.Stats[CharacterStat.AmmoType] = (int)AmmoType.Bullets;
            Attacker.Weapons[WeaponSlot.MainHand] = new CharacterWeapon { Item = Weapon, Wielder = Attacker, LogicalSlot = WeaponSlot.MainHand };
        }

        internal void Fire(CharacterStat special)
        {
            if (special == CharacterStat.AimedShot)
                Assert.IsTrue(Attacker.Motor.ApplyAction(MovementAction.SwitchToSneak));
            Attacker.SetFightingTarget(Target.Identity);
            Assert.AreEqual(SpecialAttacks.FireResult.Fired, SpecialAttacks.TryFire(Attacker, Target, special));
        }

        public void Dispose() => _services.Dispose();
    }

    sealed class DamageTarget() : NpcCharacter(new Identity { Type = IdentityType.CanbeAffected, Instance = 2 }, new StubItemBuilder())
    {
        internal HitType? LastHitType { get; private set; }

        protected override void OnDamaged(Character attacker, int hpRemoved, HitType hitType)
            => LastHitType = hitType;
    }
}
