using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using AORebirth.Database.Dao;
using AORebirth.Interfaces.Persistence.Accounts;
using AORebirth.Interfaces.Persistence.Characters;
using AORebirth.World.Contracts;
using AORebirth.World.Contracts.V1;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SmokeLounge.AOtomation.Messaging.Messages.SystemMessages;
using Utility.Config;
using WorldEngine;
using WorldEngine.Services;
using WorldEngine.State;
using WorldEngine.Teams;
using ZoneEngine_New.Core.Accounts;
using ZoneEngine_New.Core.Data;
using ZoneEngine_New.Core.Logging;
using ZoneEngine_New.Core.Network;
using ZoneEngine_New.Core.World;
using Directory = System.IO.Directory;

namespace ZoneEngine_New.Tests;

[TestClass]
[DoNotParallelize]
public sealed class CharacterDaoConsumerTests
{
    [TestMethod]
    public Task AdmissionUsesCurrentDirectoryOwnerAndRetainsReplayProtection()
    {
        return WithIsolatedWorld(async (world, link, gate, directory) =>
        {
            var message = Issue(world);
            directory.Owner = "accountB";
            Assert.AreEqual("account_mismatch", (await gate.ClaimAsync(message)).Reason);
            Assert.IsFalse(link.OwnsLease(101));
            directory.Missing = true;
            Assert.AreEqual("account_mismatch", (await gate.ClaimAsync(Issue(world))).Reason);
            Assert.IsFalse(link.OwnsLease(101));
            directory.Missing = false;
            directory.Owner = "accountA";
            message = Issue(world);
            Assert.IsTrue((await gate.ClaimAsync(message)).Accepted);
            Assert.AreEqual("unknown_handoff", (await gate.ClaimAsync(message)).Reason);
            Assert.AreEqual(101, directory.LastLookup);
        });
    }

    [TestMethod]
    public Task DirectoryFailureCannotAdmitAndFreshHandoffRemainsPossible()
    {
        return WithIsolatedWorld(async (world, _, gate, directory) =>
        {
            var message = Issue(world);
            directory.FailLookup = true;
            await Assert.ThrowsExactlyAsync<IOException>(async () => { await gate.ClaimAsync(message); });
            directory.FailLookup = false;
            // World consumes a ticket before the zone performs its DAO lookup.
            Assert.AreEqual("unknown_handoff", (await gate.ClaimAsync(message)).Reason);
            Assert.IsTrue((await gate.ClaimAsync(Issue(world))).Accepted);
        });
    }

    [TestMethod]
    public void OnlineAdapterPreservesOwnershipOrderingAndAffectedRowFailure()
    {
        WithIsolatedConfiguration(() =>
        {
            var directory = new DirectoryFake();
            var repository = new MySqlCharacterRepository(new QuietLogger(), directory);
            using (CharacterOnlineOwnershipGuard.AcquireZoneOwnership(101, repository.SetOnline))
            {
                Assert.AreEqual(1, directory.Online);
                Assert.AreEqual(LoginOwnedOnlineCleanupResult.ZoneOwned,
                    CharacterOnlineOwnershipGuard.TryClearLoginOwnership(101, repository.SetOffline));
                Assert.AreEqual(0, directory.OfflineCalls);
            }
            Assert.AreEqual(LoginOwnedOnlineCleanupResult.Cleared,
                CharacterOnlineOwnershipGuard.TryClearLoginOwnership(101, repository.SetOffline));
            Assert.AreEqual(0, directory.Online);
            Assert.AreEqual(1, directory.OnlineCalls);
            Assert.AreEqual(1, directory.OfflineCalls);
            directory.Affected = 0;
            Assert.ThrowsExactly<InvalidOperationException>(() => repository.SetOnline(101));
            Assert.ThrowsExactly<InvalidOperationException>(() => repository.SetOffline(101));
        });
    }

    private static ZoneLoginMessage Issue(WorldState world)
    {
        var ticket = world.SelectCharacter(new SelectCharacterRequest
        {
            Account = "accountA", Generation = world.BeginLogin("accountA"), CharacterId = 101, StoredPlayfield = 6553
        });
        Assert.IsTrue(ticket.Accepted, ticket.Reason);
        return new ZoneLoginMessage { CharacterId = 101, Cookie1 = ticket.Cookie1, Cookie2 = ticket.Cookie2 };
    }

    internal static Task WithClaimedWorld(Action<WorldLink, int> action)
        => WithIsolatedWorld(async (world, link, gate, _) =>
        {
            var message = Issue(world);
            Assert.IsTrue((await gate.ClaimAsync(message)).Accepted);
            action(link, message.CharacterId);
        });

    private static async Task WithIsolatedWorld(Func<WorldState, WorldLink, ZoneAdmissionGate, DirectoryFake, Task> action)
    {
        var options = new WorldOptions
        {
            LeaseTtl = TimeSpan.FromMinutes(2), LeaseGrace = TimeSpan.FromSeconds(5),
            HandoffLifetime = TimeSpan.FromSeconds(30), Heartbeat = TimeSpan.FromSeconds(1),
            ListenAddress = IPAddress.Loopback, Port = 1, StatusPort = 0, Token = string.Empty
        };
        long now = 0;
        var world = new WorldState(options, NullLogger<WorldState>.Instance, () => now);
        now = (long)options.RecoveryWindow.TotalMilliseconds + 1;
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(server =>
            server.Listen(IPAddress.Loopback, 0, listener => listener.Protocols = HttpProtocols.Http2));
        builder.Services.AddSingleton(world);
        builder.Services.AddSingleton(new TeamRegistry(world, NullLogger<TeamRegistry>.Instance, () => now));
        builder.Services.AddGrpc();
        await using var app = builder.Build();
        app.MapGrpcService<RegistryService>();
        app.MapGrpcService<LeasesService>();
        using var startup = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await app.StartAsync(startup.Token);

        var config = ConfigReadWrite.Instance.CurrentConfig;
        var previousWorld = config.World;
        var previousIp = config.ZoneIP;
        var instanceField = typeof(ZoneInstanceOptions).GetField("_current", BindingFlags.NonPublic | BindingFlags.Static)!;
        var previousInstance = instanceField.GetValue(null);
        var previousToken = Environment.GetEnvironmentVariable(WorldChannel.TokenVariable);
        try
        {
            Environment.SetEnvironmentVariable(WorldChannel.TokenVariable, "test-loopback");
            config.World = new WorldSettings { Url = System.Linq.Enumerable.Single(app.Urls) };
            config.ZoneIP = IPAddress.Loopback.ToString();
            ZoneInstanceOptions.Configure(["--instance", "dao-consumer-fixture", "--zone-port", "7501"]);
            var directory = new DirectoryFake();
            var logger = new QuietLogger();
            using var link = new WorldLink(logger);
            using var sanctions = new AccountSanctionService(new NoSanctions(), new(() => throw new NotSupportedException()), logger);
            link.Start();
            Assert.IsTrue(link.WaitUntilRegistered(TimeSpan.FromSeconds(8)), link.FatalRegistrationError);
            await action(world, link, new ZoneAdmissionGate(directory, link, new ZoneRedirects(), sanctions), directory);
        }
        finally
        {
            config.World = previousWorld;
            config.ZoneIP = previousIp;
            instanceField.SetValue(null, previousInstance);
            Environment.SetEnvironmentVariable(WorldChannel.TokenVariable, previousToken);
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await app.StopAsync(stop.Token);
        }
    }

    private static void WithIsolatedConfiguration(Action action)
    {
        string root = Path.Combine(Path.GetTempPath(), "aorebirth-dao-consumer-" + Guid.NewGuid().ToString("N"));
        string? priorOwnership = Environment.GetEnvironmentVariable("AO_REBIRTH_SESSION_OWNERSHIP_DIR");
        string? priorConnection = Environment.GetEnvironmentVariable("AO_REBIRTH_MYSQL_CONNECTION");
        Directory.CreateDirectory(root);
        try
        {
            Environment.SetEnvironmentVariable("AO_REBIRTH_SESSION_OWNERSHIP_DIR", root);
            // The injected DAO is the only online-state persistence path; no connection is opened.
            Environment.SetEnvironmentVariable("AO_REBIRTH_MYSQL_CONNECTION", "Server=127.0.0.1;Database=dao_consumer_unused;User ID=unused");
            action();
        }
        finally
        {
            Environment.SetEnvironmentVariable("AO_REBIRTH_SESSION_OWNERSHIP_DIR", priorOwnership);
            Environment.SetEnvironmentVariable("AO_REBIRTH_MYSQL_CONNECTION", priorConnection);
            Directory.Delete(root, true);
        }
    }

    private sealed class NoSanctions : IAccountDao
    {
        public GameAccountAuthenticationData LoadForAuthentication(string username) => throw new NotSupportedException();
        public GameAccountData LoadByUsername(string username) => throw new NotSupportedException();
        public GameAccountLookupResult LoadByCharacterId(int characterId) => throw new NotSupportedException();
        public long CountRegisteredAccounts() => throw new NotSupportedException();
        public bool UsernameExists(string username) => throw new NotSupportedException();
        public int CreateGameAccount(NewGameAccountData account) => throw new NotSupportedException();
        public int ChangePassword(string username, string passwordHash) => throw new NotSupportedException();
        public int SetExpansions(string username, int expansions) => throw new NotSupportedException();
        public IReadOnlyList<AccountBlock> Blocked(IReadOnlyCollection<string> accounts) => [];
        public AccountDetails? Details(string account, int characterType, int levelStatId, int professionStatId) => throw new NotSupportedException();
        public AccountSanction? Issue(string account, long? seconds, string issuedBy, string reason) => throw new NotSupportedException();
        public SanctionLift Lift(string account, string liftedBy, string reason) => throw new NotSupportedException();
        public IReadOnlyList<AccountSanction> History(string account, int limit) => throw new NotSupportedException();
        public string? FindAccount(string account) => throw new NotSupportedException();
        public string? FindAccountOfCharacter(string characterName) => throw new NotSupportedException();
    }

    private sealed class DirectoryFake : ICharacterDao
    {
        internal string Owner = "accountA";
        internal bool Missing, FailLookup;
        internal int LastLookup, Online, OnlineCalls, OfflineCalls;
        internal int Affected = 1;
        public CharacterDirectoryData LoadById(int id)
        {
            LastLookup = id;
            if (FailLookup) throw new IOException("Injected directory read failure.");
            return Missing ? null! : new CharacterDirectoryData { CharacterId = id, AccountUsername = Owner };
        }
        public int MarkOnline(int id) { OnlineCalls++; Online = 1; return Affected; }
        public int MarkOffline(int id) { OfflineCalls++; Online = 0; return Affected; }
        public CharacterDirectoryData LoadByName(string name) => throw new NotSupportedException();
        public IList<CharacterDirectoryData> ListForAccount(string account) => throw new NotSupportedException();
        public IList<CharacterDirectoryData> ListLoggedIn() => throw new NotSupportedException();
        public IReadOnlyDictionary<int, long> CountOnlineByOrganization(IReadOnlyCollection<int> excludedCharacterIds) => throw new NotSupportedException();
        public bool IsOwnedByAccount(string account, uint id) => throw new NotSupportedException();
        public StaleOnlineRecoveryData RecoverStaleOnline(string expectedDatabase) => throw new NotSupportedException();
    }

    private sealed class QuietLogger : IZoneLogger
    {
        public void Debug(string message) { }
        public void Info(string message) { }
        public void Warn(string message) { }
        public void Error(string message) { }
        public void Error(Exception exception, string message) { }
        public IZoneLogger CreateForPlayfield(int playfieldId) => this;
    }
}
