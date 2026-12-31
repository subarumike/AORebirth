namespace AORebirth.Tools.CharacterDaoValidation
{
    using System;
    using System.Data;
    using System.IO;
    using AORebirth.Database;
    using AORebirth.Database.Dao;
    using AORebirth.SharedBuild.Stage8OfflineSmokeTests;
    using LoginEngine.CoreClient;
    using SmokeLounge.AOtomation.Messaging.Tests;

    internal static partial class Program
    {
        // Execute the linked tests and current transfer contract. This is bounded offline/source
        // compatibility evidence, not full MSTest execution or engine acceptance.
        private static void OfflineChecks()
        {
            string repositoryRoot = Stage8RepositoryRootResolver.ResolveExplicit(Directory.GetCurrentDirectory());
            Func<IDbConnection> previousFactory = Connector.TestConnectionFactory;
            int connectionAttempts = 0;
            Connector.TestConnectionFactory = () =>
            {
                connectionAttempts++;
                throw new InvalidOperationException("Offline compatibility tests must not acquire a database connection.");
            };
            try
            {
                RunOfflineCase(
                    () => StaleOnlineRecoveryTests.Run(repositoryRoot),
                    "stale-online-recovery-and-migrated-schema-11-cases");
                RunOfflineCase(
                    LoginHandoffLifecycleTests.Run,
                    "unchanged-login-handoff-lifecycle-13-cases");

                var hydration = new LoginSessionHydrationSafetyContractTests();
                RunOfflineCase(
                    hydration.InventoryHydrationStateDistinguishesLoadedEmptyFromFailed,
                    "hydration-loaded-empty-versus-failure-source-contract");
                RunOfflineCase(
                    hydration.InventoryPersistenceFailsClosedBeforeDestructiveRewrite,
                    "hydration-destructive-rewrite-fail-closed-source-contract");
                RunOfflineCase(
                    hydration.GmiMissingOptionalSchemaSkipsLoginPendingWithdrawalProcessing,
                    "hydration-optional-gmi-schema-source-contract");
                RunOfflineCase(
                    () => VerifyTransferSession(repositoryRoot),
                    "hydration-transfer-aware-session-source-contract");
                RunOfflineCase(
                    hydration.CrashReconnectCancelsLogoutTimerBeforeInventoryReloadAndRejectsZombieInventory,
                    "hydration-reconnect-ownership-source-contract");
                Require(connectionAttempts == 0, "offline-compatibility-no-database-acquisition");
            }
            finally
            {
                Connector.TestConnectionFactory = previousFactory;
            }
            Console.WriteLine("CHARACTER_DAO_LEGACY_OFFLINE_CASES=29");
            Console.WriteLine("CHARACTER_DAO_HYDRATION_VALIDATION=FOUR_UNCHANGED_SOURCE_CONTRACTS_AND_TRANSFER_HANDOFF_NOT_FULL_MSTEST");
        }

        private static void VerifyTransferSession(string repositoryRoot)
        {
            // A late login disconnect must never reclaim a character the zone accepted.
            var handoff = new LoginHandoffLifecycle(new CharacterDaoLoginHandoffOnlineStore(), null);
            handoff.MarkOnline(101);
            handoff.StartHandoff();
            handoff.RecordZoneAccepted("transfer");
            if (handoff.CleanupLoginOwnership("late disconnect") != LoginOwnedOnlineCleanupResult.ZoneOwned
                || handoff.CleanupLoginOwnership("duplicate disconnect") != LoginOwnedOnlineCleanupResult.ZoneOwned
                || handoff.State != LoginHandoffState.ZoneAccepted)
            {
                throw new InvalidOperationException("Login reclaimed a zone-owned handoff.");
            }

            // The zone is not linked into this offline host. Check the ordering at each current owner.
            string core = Path.Combine(repositoryRoot, "AORebirth", "Server", "ZoneEngine_New", "Core");
            void Ordered(string owner, params string[] anchors)
            {
                string source = File.ReadAllText(Path.Combine(core, owner));
                int cursor = 0;
                foreach (string anchor in anchors)
                {
                    int found = source.IndexOf(anchor, cursor, StringComparison.Ordinal);
                    if (found < 0)
                        throw new InvalidOperationException("Transfer contract missing or out of order in " + owner);
                    cursor = found + anchor.Length;
                }
            }

            Ordered("Network/ZoneAdmissionGate.cs",
                "ClaimKind.ClaimTransfer => ZoneAdmissionKind.Transfer",
                "new ZoneAdmission(true, reply.Reason, kind, reply.Envelope, reply.Account)");
            Ordered("MessageHandlers/ZoneLoginHandler.cs",
                "claim = await _admission.ClaimAsync(message)", "if (!claim.Accepted)",
                "zoneSession.BindZoneHandoff(", "LoadHydrationAsync(session, characterId)",
                "EnqueueSpawn(session, playfield, hydration, claim.Kind == ZoneAdmissionKind.Transfer ? claim.Envelope : null);",
                "private async Task<CharacterHydrationResult?> LoadHydrationAsync(",
                "SynchronizeBeforeHydration(characterId);", "return _hydration.LoadForLogin(characterId);");
            Ordered("Characters/PlayerHydrator.cs",
                "ApplyXpThresholds(player);", "player.Inventory.Apply(hydration, character.Id, _items,");
            Ordered("Playfield/SpawnService.cs",
                "public Player SpawnPlayer(", "_snapshot.AcquireOnlineOwnership(characterId);",
                "GetRequiredService<PlayerHydrator>().Apply(player, hydration);",
                "private void CompletePendingSpawnCore(", "Player player = SpawnPlayer(session, command.Hydration);",
                "if (command.Envelope != null)", "_playfield.RebasePendingStats(player);",
                "FullCharacterMessage full = player.BuildFullCharacterMessage();",
                "PlayerSpawnPayloadValidator.RequireValidMessages(spawn, full, player.IsGm);",
                "session.Send(spawn);", "player.Inventory.ResetClientWeaponBindings(full.InventorySlots);",
                "session.Send(full);", "player.MarkServerInPlay(DateTime.UtcNow);",
                "session.State = SessionState.InPlay;", "SendRetailWorldEntryCompletion(session, player);");
            Ordered("Network/ZoneSession.cs",
                "internal void FinishTransfer(PlayfieldTransfer transfer, bool playerStays)",
                "if (!ReferenceEquals(_transfer, transfer))", "_transfer = null;",
                "playerStays && !_closed && State == SessionState.Loading", "ReferenceEquals(player.Session, this)",
                "State = SessionState.InPlay;", "internal void AbortRemoteTransfer()",
                "_remoteTransfer = false;", "if (!_closed && Player != null) State = SessionState.InPlay;");
        }

        private static void RunOfflineCase(Action test, string name)
        {
            try
            {
                test();
            }
            catch (Exception exception)
            {
                // Keep labels useful without printing provider/configuration details.
                throw new CheckFailure(category + ":" + name + ":" + exception.GetType().Name);
            }
            Require(true, name);
        }
    }
}

// Minimal test-host compatibility for the unchanged source-contract methods above.
// These are real throwing assertions, not substitutes for any production behavior.
// No MSTest discovery, lifecycle, or runner equivalence is claimed.
namespace Microsoft.VisualStudio.TestTools.UnitTesting
{
    using System;

    [AttributeUsage(AttributeTargets.Class)]
    internal sealed class TestClassAttribute : Attribute
    {
    }

    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class TestMethodAttribute : Attribute
    {
    }

    internal static class Assert
    {
        internal static void IsTrue(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }
    }

    internal static class StringAssert
    {
        internal static void Contains(string value, string substring)
        {
            if (value == null || substring == null || value.IndexOf(substring, StringComparison.Ordinal) < 0)
                throw new InvalidOperationException("Expected source text was not found.");
        }
    }
}
