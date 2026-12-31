namespace SmokeLounge.AOtomation.Messaging.Tests
{
    #region Usings ...

    using System;
    using System.IO;
    using System.Linq;

    using AORebirth.Core.Playfields;

    using Microsoft.VisualStudio.TestTools.UnitTesting;

    using SmokeLounge.AOtomation.Messaging.GameData;

    using ZoneEngine.Core.Playfields;
    using ZoneEngine.Core.Subway.Quests;

    #endregion

    /// <summary>
    /// Acceptance-level guards for the complete capture-backed PF127 Subway
    /// surface. These checks bind accepted evidence to compiled production
    /// owners and to the focused behavioral suites that exercise them.
    /// </summary>
    [TestClass]
    public class SubwayAcceptanceMatrixTests
    {
        [TestMethod]
        public void AllSupportedOrdinaryActorsReconcileThroughProductionOwners()
        {
            var catalog = new OrdinaryEnemyCatalog(
                new CapturedSubwayContentProvider(),
                new CapturedSubwayOrdinaryContentProvider());
            OrdinaryEnemySpawnDefinition[] spawns = catalog.GetSpawns();

            Assert.AreEqual(322, spawns.Length);
            Assert.AreEqual(
                322,
                spawns.Count(value => value.Disposition == OrdinaryEnemyRuntimeDisposition.Active));
            Assert.AreEqual(
                0,
                spawns.Count(value => value.Disposition == OrdinaryEnemyRuntimeDisposition.Quarantined));
            Assert.AreEqual(322, spawns.Select(value => value.SpawnKey).Distinct().Count());
            Assert.IsTrue(spawns.All(value => value.LevelDefinition.IsValid));

            AssertFileContainsAll(
                @"AORebirth\Libraries\Source\AOtomation\AOtomation.Messaging\src\SmokeLounge.AOtomation.Messaging.Tests\CapturedEnemyCombatProfileCatalogTests.cs",
                "complete PF127 combat resolution",
                "FinalOrdinaryDungeonCombatCompletionReconcilesAllTwentyFiveActorsAndAll489Resolve",
                "ActiveSubwayAndTempleSpawnsAreEitherExactSourceCertifiedOrFailClosed",
                "DiscardedPetUsesReusableNaturalArchetypeAcrossAllActiveLevels",
                "WorkmanStrikerEveryActiveAtomicGenerationResolvesItsCapturedWeaponArchetype");
        }

        [TestMethod]
        public void ProductionOwnersAreCompiledAndReachableFromThePlayfieldLifecycle()
        {

            AssertFileContainsAll(
                @"Tests\Fixtures\Gameplay\Playfields\CapturedSubwayRetaliationEligibilityResolver.cs",
                "exact PF127 retaliation eligibility owner",
                "class CapturedSubwayRetaliationEligibilityResolver",
                "TryResolveExact(",
                "DiscardedPetRetaliationEvidence",
                "MuggerRetaliationEvidence");
        }

        [TestMethod]
        public void PopulationMovementAggroCombatAndLifecycleHaveFocusedCoverage()
        {
            AssertFileContainsAll(
                @"AORebirth\Libraries\Source\AOtomation\AOtomation.Messaging\src\SmokeLounge.AOtomation.Messaging.Tests\WorldPopulationFoundationTests.cs",
                "ordinary population and lifecycle tests",
                "CapturedOrdinaryExceptionsAndPopulationBoundaryRemainStable",
                "PopulationControllerPreventsDuplicateAndStaleGenerationRespawnRequests",
                "NewGenerationClearsPriorDeathCorpseFailureAndScheduleState",
                "VisibilityCombatCorpseAndNavigationOwnersCannotSelectOrAdvanceLevels");

            AssertFileContainsAll(
                @"AORebirth\Libraries\Source\AOtomation\AOtomation.Messaging\src\SmokeLounge.AOtomation.Messaging.Tests\NpcChaseNavigationTests.cs",
                "PF127 chase, LOS, leash, interruption, and fallback tests",
                "SubwayLeashResetsWhenNpcOrTargetLeavesHomeBoundary",
                "StuckRouteInvalidatesWithinBoundedTime",
                "Pf127CapturedWallBlocksAttackLine",
                "Pf127PlansCollisionValidRouteAroundRepresentativeVergilWall",
                "Pf127ReturnToHomeUsesSharedCollisionValidRouting",
                "PlayfieldResetAndRuntimeDisposalClearAllRoutes");

            AssertFileContainsAll(
                @"AORebirth\Libraries\Source\AOtomation\AOtomation.Messaging\src\SmokeLounge.AOtomation.Messaging.Tests\PlayfieldLifecycleTraceTests.cs",
                "captured patrol and lifecycle wiring tests",
                "NpcPatrolReplayCoordinator",
                "CapturedSubwayContentProvider",
                "NpcPatrolReplayCoordinatorAssignsCapturedReplaySegmentsFromProvider");
        }

        [TestMethod]
        public void NamedDeathRespawnCorpseAndLootOwnersHaveFocusedCoverage()
        {
            AssertFileContainsAll(
                @"AORebirth\Libraries\Source\AOtomation\AOtomation.Messaging\src\SmokeLounge.AOtomation.Messaging.Tests\AbmouthEncounterRuntimeServiceTests.cs",
                "PF127 named encounter tests",
                "DedicatedEncounterOwnsAbmouthAndOrdinaryPopulationRejectsBossesAndSummons",
                "StrikeForemanUsesCapturedSpawnExactCombatAndSharedNamedLifecycle",
                "EumenidesCorpseEvidenceReplaysExactCapturedShapeAndTwoAtomicItemLootSnapshots");

            AssertFileContainsAll(
                @"AORebirth\Libraries\Source\AOtomation\AOtomation.Messaging\src\SmokeLounge.AOtomation.Messaging.Tests\DungeonNamedLifecycleCompletionTests.cs",
                "named lifecycle tests",
                "Pf127AndPf1931SchedulesRemainIndependent",
                "StrikeForemanLifecycleContractRemainsExact");

            AssertFileContainsAll(
                @"AORebirth\Libraries\Source\AOtomation\AOtomation.Messaging\src\SmokeLounge.AOtomation.Messaging.Tests\SubwayEnemyLootEvidenceTests.cs",
                "ordinary corpse and loot tests",
                "DisobedientBotUsesOnlyStrictlyProvenObservedItems",
                "BloodcreeperUsesFourReviewedOpensAndKeepsItsPoolIncomplete",
                "OfficialDeathLinkedCorpseEvidenceReachesEveryAuditedOrdinaryProfile",
                "AmbiguousOrUnresolvedLinkageCannotBecomeActiveLoot");

            AssertFileContainsAll(
                @"AORebirth\Libraries\Source\AOtomation\AOtomation.Messaging\src\SmokeLounge.AOtomation.Messaging.Tests\GlobalLootFoundationTests.cs",
                "global atomic loot tests",
                "VergilObservedCorpseSnapshotsGenerateOnlyExactLinkedBundles",
                "StrikeForemanObservedSnapshotsUseEnemyLevelWithinItemQlBounds",
                "ObservedCorpseSnapshotsRejectIndependentProbabilityDefinitions");
        }

        [TestMethod]
        public void VendorDialogueQuestAndGatewayOwnersAreCompiledAndFocused()
        {

            AssertFileContainsAll(
                @"AORebirth\Libraries\Source\AOtomation\AOtomation.Messaging\src\SmokeLounge.AOtomation.Messaging.Tests\SubwayVendorContentTests.cs",
                "vendor and Tailor tests",
                "CaptureDefinesSixNpcOwnersAndSixResolvedShopEndpoints",
                "CapturedShopStocksPreserveAll202RowsAndContiguousSlots",
                "CapturedShopStockFingerprintMatchesAuthoritativeCsv",
                "AlternateCapturedShopSnapshotIsAtomicAndMatchesAuthoritativeCsv",
                "AlternateCapturedSnapshotDoesNotReplaceCanonicalRuntimeStock",
                "CapturedSnapshotResolutionFailsClosedOutsideExactEvidence",
                "TailorMeasurementChoicesMapToEightCapturedQlOneItems",
                "TailorFirstOpenAndReopenResolveToCapturedGreetingNodes");

            AssertFileContainsAll(
                @"AORebirth\Libraries\Source\AOtomation\AOtomation.Messaging\src\SmokeLounge.AOtomation.Messaging.Tests\QuestNpcOutboundTransportDiagnosticsTests.cs",
                "Karrec visibility tests",
                "FilterAcceptsOnlyTheThreePf655QuestNpcVisibilityPackets");
            // Dialogue now resolves through Knubot. A quest pack alone cannot authorize a conversation.
            AssertFileContainsAll(
                @"AORebirth\Server\ZoneEngine_New\Core\Knubot\KnubotCatalog.cs",
                "dialogue identity resolution",
                "TryGetBinding(npc, out NpcContentBinding binding)",
                "Find(byNpc, binding.ContentNpcIdentity, out script)",
                "FindOrdinary(byNpc, npc.SpawnHash, out script)",
                "FindOrdinary(byNpc, npc.MobTemplate?.Hash, out script)");
            AssertFileContainsAll(
                @"AORebirth\Server\ZoneEngine_New\Core\Knubot\KnubotService.cs",
                "dialogue dispatch",
                "!catalog.TryResolve(npc, out KnubotScript script)");
            AssertFileContainsAll(
                @"AORebirth\Libraries\Source\AOtomation\AOtomation.Messaging\src\SmokeLounge.AOtomation.Messaging.Tests\WindcallerKarrecInteractionRulesTests.cs",
                "Karrec interaction tests",
                "ExactPlayerPlayfieldNpcStateAndTwoOfferingsAreRequired",
                "WrongNpcAndWrongItemCombinationsFailClosed",
                "GatewayRequiresExactTerminalIdentityTypeAndInstance");
        }

        [TestMethod]
        public void CapturedPf655ActorsKeepTheirIdentitiesPatrolsAndPlayfieldOwnership()
        {
            var definitions = WindcallerKarrecNpcContent.Definitions;
            CollectionAssert.AreEqual(
                new[] { "SimpleChar:796360BB", "SimpleChar:796360BD", "SimpleChar:796360BC" },
                definitions.Select(actor => actor.SourceNpcIdentity).ToArray());
            CollectionAssert.AreEqual(
                new[] { "Windcaller Karrec", "Annoying Dude", "Maddy Cardile" },
                definitions.Select(actor => actor.DisplayName).ToArray());
            CollectionAssert.AreEqual(
                new[] { WindcallerKarrecNpcContent.KarrecAppearanceEvidence, WindcallerKarrecNpcContent.Evidence,
                    WindcallerKarrecNpcContent.Evidence }, definitions.Select(actor => actor.Evidence).ToArray());
            CollectionAssert.AreEqual(new[] { 0, 16, 19 }, definitions.Select(actor => actor.PatrolSegments.Count).ToArray());
            Assert.IsTrue(definitions.SelectMany(actor => actor.PatrolSegments).All(segment => segment.MoveMode == 24));
            CollectionAssert.AreEqual(
                new[] { false, true, true }, definitions.Select(actor => actor.HasPatrol).ToArray());
            Assert.IsTrue(definitions.All(actor => actor.PlayfieldId == 655));
            Assert.IsFalse(WindcallerKarrecNpcContent.TryGetBySourceInstance(12345, out _));

            var field = new Identity { Type = IdentityType.Playfield, Instance = 655 };
            var other = new Identity { Type = IdentityType.Playfield, Instance = 127 };
            try
            {
                for (int index = 0; index < definitions.Count; index++)
                {
                    var identity = new Identity { Type = IdentityType.CanbeAffected, Instance = 1000000 + index };
                    var actor = new WindcallerKarrecNpcRuntimeDefinition(field, identity, definitions[index]);
                    WindcallerKarrecNpcRuntimeRegistry.Register(actor);
                    WindcallerKarrecNpcRuntimeRegistry.Register(actor);
                    Assert.IsTrue(WindcallerKarrecNpcRuntimeRegistry.TryGet(field, identity, out var registered));
                    Assert.AreSame(actor, registered);
                    Assert.IsTrue(WindcallerKarrecNpcRuntimeRegistry.TryGet(identity.Instance, out var byInstance));
                    Assert.AreSame(definitions[index], byInstance.Content);
                    Assert.IsFalse(WindcallerKarrecNpcRuntimeRegistry.TryGet(field,
                        new Identity { Type = IdentityType.Terminal, Instance = identity.Instance }, out _));
                    Assert.IsFalse(WindcallerKarrecNpcRuntimeRegistry.TryGet(other, identity, out _));
                }
                Assert.AreEqual(3, WindcallerKarrecNpcRuntimeRegistry.CountForPlayfield(field));
                Assert.IsTrue(WindcallerKarrecNpcRuntimeRegistry.ContainsPlayfield(field));
                Assert.IsFalse(WindcallerKarrecNpcRuntimeRegistry.ContainsPlayfield(other));
            }
            finally
            {
                WindcallerKarrecNpcRuntimeRegistry.RemoveForPlayfield(field);
            }
            Assert.IsFalse(WindcallerKarrecNpcRuntimeRegistry.ContainsPlayfield(field));
            Assert.AreEqual(0, WindcallerKarrecNpcRuntimeRegistry.CountForPlayfield(field));
        }

        [TestMethod]
        public void KarrecQuestPackBindsBothOfferingsToTheCapturedActor()
        {
            const string content = @"AORebirth\Server\ZoneEngine_New\Content\";
            const string karrec = content + @"Subway\windcaller-karrec\";
            AssertFileContainsAll(content + @"Runtime\interactions.json", "runtime manifests",
                "Subway/windcaller-karrec/manifest.json");
            AssertFileContainsAll(karrec + "manifest.json", "Karrec quest manifest",
                "quests/windcaller-karrec.quests.json");
            string target = WindcallerKarrecNpcContent.Karrec.SourceNpcIdentity;
            AssertFileContainsAll(karrec + @"quests\windcaller-karrec.quests.json", "Karrec offering contract",
                "\"QuestId\": \"Mission:55579381\"",
                "\"SourceNpcIdentity\": \"" + target + "\"",
                "\"TargetIdentity\": \"" + target + "\"",
                "\"RequiredCount\": 2",
                "\"burgerItemId\": \"" + WindcallerKarrecInteractionRules.BurgerItemId + "\"",
                "\"creditCardItemId\": \"" + WindcallerKarrecInteractionRules.CreditCardItemId + "\"");
        }

        [TestMethod]
        public void PlayfieldGeometryZoningAndTeardownHaveFocusedCoverage()
        {
            AssertFileContainsAll(
                @"AORebirth\Libraries\Source\AOtomation\AOtomation.Messaging\src\SmokeLounge.AOtomation.Messaging.Tests\PlayfieldCollisionGeometryTests.cs",
                "PF127 geometry and attack-line tests",
                "ReviewedPf127AssetLoadsAndReplaysCapturedVergilClearAndBlockedSegments",
                "ActivatedSafetyPolicyCoversVergilAndExplicitContractOptInsOnly",
                "CombatWiringGatesNormalAndParallelDamageWithoutClearingAggro");
            AssertFileContainsAll(
                @"AORebirth\Libraries\Source\AOtomation\AOtomation.Messaging\src\SmokeLounge.AOtomation.Messaging.Tests\TempleDoorStatusRuntimeTests.cs",
                "PF127 captured door snapshot tests",
                "SubwayDoorEvidencePreservesExactCapturedIdentityAndStateCoverage",
                "SubwayExternalArrivalEvidenceMapsExactlySixOfficialStatels");

            AssertFileContainsAll(
                @"docs\evidence\SUBWAY_FULL_CORPUS_COMPLETION_20260731.md",
                "authoritative Subway evidence boundary",
                "322/322",
                "Explicit non-blocking evidence gaps",
                "PF127 dynamic door transitions",
                "No available evidence was ignored");
        }

        private static void AssertFileContainsAll(
            string relativePath,
            string owner,
            params string[] values)
        {
            string source = Read(relativePath);
            foreach (string value in values)
            {
                StringAssert.Contains(source, value, owner + " is missing " + value + ".");
            }
        }

        private static string Read(string relativePath)
        {
            string path = Path.Combine(FindRepositoryRoot(), relativePath);
            Assert.IsTrue(File.Exists(path), "Missing acceptance owner or focused test: " + relativePath);
            return File.ReadAllText(path);
        }

        private static string FindRepositoryRoot()
        {
            DirectoryInfo current = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (current != null)
            {
                if (File.Exists(Path.Combine(current.FullName, "AI_START_HERE.md")))
                {
                    return current.FullName;
                }

                current = current.Parent;
            }

            throw new DirectoryNotFoundException("Repository root not found.");
        }
    }
}
