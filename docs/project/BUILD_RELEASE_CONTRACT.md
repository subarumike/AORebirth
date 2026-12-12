# AORebirth Build and Release Contract

Status: Permanent project policy. Apply this contract to every governed release
build, publishing and release attempt. It supersedes older workflow descriptions
that allow unaccepted Linux release work, separate Linux content reconstruction
or moving accepted inputs.
Repository `AGENTS.md` remains the agent-behavior authority.

Ordinary Windows `dotnet build` and Visual Studio Build compile public source
without private release configuration, content access, provenance or acceptance
state. They cannot create release acceptance or authorize publishing/deployment.
Explicit `AORebirthGovernedRelease=true`, active governed build capabilities and
the existing release entrypoints retain private profile validation. Publishing
remains guarded. Production Linux builds run in the configured local Linux
environment. Keep Windows development/test outputs separate.

## PATCH MODE default and FULL RELEASE MODE escalation

<!-- patch-release-policy:start -->
PATCH MODE is the default for routine AORebirth patches. This policy governs
release scope and supersedes older unconditional full-build, full-copy, broad-test
and repeated-baseline-review instructions. It does not change product authority,
input identity, release acceptance, privacy or deployment authorization.

FULL RELEASE MODE is permitted only when Mike explicitly requests it or a
material architecture, schema, build-system, engine-topology or other release-wide
compatibility change actually requires it. Record the changed paths, material
effect and necessary broader work before escalation. Unrelated inherited failures,
a new source SHA, a receipt-format issue or a missing incremental-tooling feature
never silently escalates PATCH MODE.

PATCH MODE follows this sequence:

1. Fetch current public master and record its tip. Record the exact authorized
   public source and verify that it belongs to master history. A governed
   Windows build uses that exact source through its supported selection path.
   Replay the scoped private patch plan from the installed baseline when
   selecting a ZoneEngine-only runtime patch.
2. Check the configured PRIVATE_CONTENT_UPSTREAM on every build. Reconcile only
   actual approved GameData additions, modifications and removals; preserve
   legitimate private runtime repairs and generated runtime content.
3. Validate the affected build and content inputs. Accept either manual in-game
   validation or successful automated validation with explicit project-owner
   release authorization. Existing explicit authorization requirements for
   automated suites and client control still apply.
4. Freeze the selected source SHA, content-dump SHA, GameData manifest and
   hash-bound validation evidence. Reuse evidence only for verified equivalent
   inputs. Keep original validation provenance and bind deployment authority
   to the selected release.
5. Use dependency analysis and incremental detection in the private local Linux
   builder. Build only impacted Linux engines/projects and transitive
   dependencies. Reuse verified unchanged engine outputs. Skip Linux compilation
   when the deployment changes only configuration or data. Keep Windows and
   Linux outputs, intermediates and caches separate. Reject Windows artifacts
   and incompatible Linux artifacts before transfer. Never compile on production.
6. Produce an immutable delta containing changed binaries/dependencies, changed
   configuration or GameData, and explicit removal lists. Do not download or
   reconstruct an entire previous release merely to create a patch.
7. With explicit deployment authorization, use the canonical private deployment
   entrypoint. Select the smallest safe scope: `DATA_ONLY`, `CONFIG_ONLY`,
   `CODE_PATCH`, `DATABASE_MIGRATION` or `FULL_RELEASE`. Stage and validate changes
   before activating them under a deployment lock. Reload GameData where the
   runtime supports it and restart only affected services. Back up the actual
   database and quiesce affected services as required before migrations. Retain
   the established rollback material. Verify required migration state, affected
   and dependent service health, provenance, package integrity and the complete
   live GameData manifest. Roll back release files and services automatically
   on activation or verification failure. Follow the governed migration recovery
   procedure when a schema change is involved.

For a GameData-only release, verify unchanged engine source and dependency
inputs, current runtime requirements, and each retained binary hash. The
manual Windows path uses the governed data-only receipt. Validate changed data
against the reconciled canonical GameData and bind the result to the complete
manifest. Reuse the verified Linux engines when the plan proves unchanged
build inputs. A content-only release with verified reusable Windows and Linux
binaries requires no compilation.

Prepare routine rollback from the verified installed baseline. Retain the
exact previous releases, including modified and deleted files, and reuse
verified unchanged files and immutable GameData. Verify contents, ownership
and modes, and keep the active and immediately previous generations under
bounded retention. Keep disaster-recovery backup creation and retention
independent of routine deployment rollback. Ordinary incremental patches must
never create a full rollback archive or recompress unchanged GameData.

Before compiling or packaging an authorized live release, run the canonical
private deployment preflight against the exact authorized release inputs and the
actual installed production baseline. It checks source, GameData, binary reuse,
the local Linux environment, connectivity, effective configuration, required
restarts, migration privileges and recovery, disk space, lock availability
and existing authorization. Reuse verified evidence, resolve routine prerequisites
through the existing authorized mechanisms, and report all independently checkable
blockers together. Repeat live invariants under the existing activation lock.
Explicit deployment authorization for the exact validated release covers
these prerequisites and the resulting bound package within that scope.

Ordinary code, configuration and GameData patches use verified incremental
application rollback. Schema-changing releases also require an independent
verified application recovery archive and a backup of the actual database
proven by isolated restoration before live migrations. Retire the schema
archive requirement only after a recovery rehearsal demonstrates equivalent
recovery of the exact prior application and immutable GameData from independent
storage. Verify previous-runtime schema compatibility and use the governed
database recovery procedure after traffic resumes.

Treat each engine's effective production configuration and service environment
as protected deployment inputs. Keep packaged defaults separate and preserve
the existing settings, secrets and database connections automatically. Reject
unexpected differences before activation. Apply intentional changes only
through explicit authenticated deployment inputs and verify the effective
selections again after startup.

Target under 15 seconds for routine rollback preparation and preserve the
approximately 10-second warm single-engine publication. Record rollback
preparation, transfer, staging, activation, service restart and health
verification separately. Skip release database operations for patches
unrelated to schema and report timing targets that have not yet been measured
in production.

Whole-tree manifest consistency describes the complete logical target, not a
requirement to copy or reconstruct every file. Derive the target deterministically
from a verified base plus the accepted delta and removal list; reuse validated
unchanged entries/assets. Require Windows == Linux == live complete GameData
manifests. Never preserve an unexplained Linux-only overlay, omit a removal,
prune unrelated private content or substitute an unchecked cache for authority.

Record a known baseline failure once with its subsystem/input fingerprint,
failure signature and evidence. Reuse that record when the subsystem and relevant
inputs are unchanged. Do not rerun unrelated inherited failures, investigate them
as new regressions, or use them to justify broad gameplay/cave/client suites.
PATCH MODE fails only for:

| Failure condition | PATCH MODE result |
| --- | --- |
| NEW_FAILURE | FAIL |
| CHANGED_BASELINE_FAILURE | FAIL |
| FAILURE_IN_PATCH_TOUCHED_CODE_OR_DATA | FAIL |
| REQUIRED_RELEASE_CONTRACT_FAILURE | FAIL |
| UNCHANGED_UNRELATED_BASELINE_FAILURE | RECORD_AND_CONTINUE |

Declare an explicit test/check timeout before execution, using the check's
expected workload. Silence is not a hang. Do not interrupt a quiet test before
its declared timeout expires. On expiry retain diagnostics and stop only the
owned process. Broad suites require patch relevance and existing authorization;
FULL RELEASE MODE does not erase baseline classifications or timeout discipline.

Canonical GameData admits only explicitly identified runtime-consumed content:
loader/configuration/schema-backed paths and reviewed generated runtime outputs.
An extension such as JSON alone is not proof of runtime use. Cache, research
output, reports, documentation/README files, screenshots, temporary exports,
build artifacts, logs, backups and other non-runtime material must fail admission
or be deterministically excluded BEFORE manifest/package generation. Unknown or
unclassified paths fail closed; reject path/symlink escapes. Excluded material
stays outside canonical GameData. Do not silently delete unique evidence or
rewrite an accepted package; any cleanup delta uses normal governed ownership,
review and an explicit removal list.

Use persistent local Linux caches for package restore, build intermediates,
unchanged private assets and unchanged GameData. Cache keys/provenance must bind
relevant source/dependency/content identities and reject stale or corrupt reuse.
Automatically derive impact, manifests, source audits and receipt metadata from
verified inputs and actual execution. Do not stage policy/receipt files manually
outside the governed pipeline or fabricate approvals, hashes, measurements or
acceptance. Fresh upstream checks, source parity and trust-boundary validation
remain mandatory even on a cache hit.

Optimize the shortest safe path: validated release -> local incremental Linux
build when required -> delta package -> deployment. Record phase timings and
cache decisions automatically and bound retries to the affected operation.
Reuse unchanged verified evidence. Broader FULL RELEASE work must remain tied
to its recorded material trigger or Mike's explicit request.

Use GitHub for source control, pull requests, collaboration and repository
history. Keep GitHub Actions disabled in both repositories and exclude hosted
checks from branch protection. Run the applicable architecture, governance,
catalog and runtime checks using the canonical local validation commands before
merging changes they govern. Record the exact base, candidate and actual result
in the pull request. Repeat validation when its inputs change. Keep private
validation inputs and logs in the owning checkout.

Use content identities for no-change decisions. Bind reuse to the exact
accepted source and content, the verified installed baseline, the build inputs
of each affected engine, and the toolchain and runtime identity. Return a
measured no-op when these checks prove no work is needed. Skip source copying,
dependency restore, compilation, publication, manifest regeneration and
packaging when the inputs and verified outputs for those steps are unchanged.
For ordinary C# patches with unchanged GameData or Git LFS assets, reuse their
verified identities and protected storage. Use a complete verified file set
and identity-bound file states to detect drift without rereading unchanged
payload bytes. On a cache miss or unexpected state, verify the affected inputs
before use. File names or timestamps alone cannot prove content equality.

Configure a measured storage budget for persistent caches and enforce the
documented free-space reserves. Automatically retire obsolete, reproducible
cache entries and owned scratch when unused. Preserve useful build and restore
caches, canonical inputs, active jobs, accepted artifacts, installed-baseline
evidence and required rollback material. Record measured cache size, reuse,
invalidations and cleanup. After a repeatable failure, retain diagnostics and
stop retrying that operation.

Target under 5 seconds for a no-change build, under 30 seconds for a
GameData-only deployment, under 2 minutes for a minor Linux code patch and
under 5 minutes for a standard Linux deployment. Measure actual elapsed time
and record build, GameData processing, delta generation, transfer, service
restart and health verification separately where performed. Record processes
that were skipped, approval waits and the measured bottleneck when a target is
missed. Apply existing verification and rollback requirements at every target.

These are governance requirements, not a claim that every existing wrapper
already implements selective execution, caching or runtime-content filtering.
If an entrypoint cannot satisfy PATCH MODE, identify its exact limitation and
the smallest required tooling correction; do not bypass a release gate, invent
unsupported switches, silently perform heavyweight work or relabel it FULL.
<!-- patch-release-policy:end -->

## Authorities and roles

| Role | Authority and permitted responsibility |
| --- | --- |
| Public product source | `https://github.com/subarumike/AORebirth`, branch `master`, is the only product/runtime source authority. |
| `PUBLIC_PRODUCT_CHECKOUT` | The configured local Windows integration/build checkout; synchronize it from public master before each Windows build. Local edits do not create a competing product authority. |
| `PRIVATE_CONTENT_UPSTREAM` | The configured private upstream authority for private GameData/content changes. Its exact repository binding stays in private governance. |
| `CANONICAL_WINDOWS_GAMEDATA` | The reconciled private dataset used by Windows, including required coexisting private/generated content and canonical repairs. A cached tree is not upstream authority. |
| `PRIVATE_LINUX_CHECKOUT` / `PRIVATE_LINUX_REPOSITORY` | The private derived source, allowlisted Linux build/packaging/service adaptations, tooling and release provenance. They do not own independent product behavior or content. |
| `LOCAL_LINUX_BUILDER` | The private production build workflow in a persistent WSL2-backed Linux environment with its own Linux outputs, intermediates and caches. |

Private repository bindings, infrastructure, credentials, protected GameData,
build artifacts and release receipts remain private. Public documentation uses
the role names above instead of publishing those private details. Existing
deployment-tooling access and publication rules remain in force.

## Admitting a new runtime catalog

Land the production reader, its content validation and schema, and the exact
path in the release contract's runtime admission table through source review.
Check that the reader owns the path and rejects invalid content. Test the
complete Windows manifest and its portable reconciliation summary. The Linux
package verifier uses the runtime admission contract for the selected source.
Keep unclassified paths denied.

Review protected content in the configured private upstream. Publish approved
data only after the authoritative intake can admit the path. If the upstream
already contains the file from a previously denied projection, the existing
`REQUIRED_CURRENT_CATALOGS` mapping can restore an absent canonical file from
that exact source snapshot. Apply the measured, approved reconciliation and
validate the installed file through its production reader.

For NPC pet summons, the exact path is `NpcPetSummons.json`. ZoneEngine's
`NpcPetSummonProfile` owns loading and reference validation. A source change
that uses this optional catalog for an encounter must require and validate it
before enabling the authored policy.

## Source and canonical content preparation

1. Fetch public master and record its exact tip. Record the authoritative
   public-master revision selected for the release as `PUBLIC_MASTER_SHA`.
   Verify the selected revision in the fetched history. Keep the observed tip
   and selected revision distinct in provenance.
2. For an explicitly selected ZoneEngine-only runtime or mixed patch, require the
   approved SHA-256 of the existing private planner JSON. Recompute the plan
   from the installed baseline, verify the selected source is an ancestor of
   the fetched tip, and verify the exact Zone-only dependency closure and
   unchanged schema. A runtime-only patch requires an unchanged canonical
   GameData manifest. A mixed patch requires both a changed authenticated
   private dump and a changed reconciled canonical manifest. Retain the complete
   Git source delta, including tracked public GameData projections. Verify each
   projection against the runtime admission policy and match its Git blob
   additions, modifications and removals to the validated public authority
   snapshots. Protected canonical content retains its independent private
   provenance through reconciliation. Record the selected SHA as
   `PUBLIC_MASTER_SHA` and retain the fetched tip and plan separately.
   Require `LOCAL_WINDOWS_SOURCE_SHA == PUBLIC_MASTER_SHA` and no unapproved
   checkout changes before compilation. Record verified reuse of unchanged
   engine binaries separately from fresh compilation.
3. Fetch/check `PRIVATE_CONTENT_UPSTREAM` and record `CONTENT_DUMP_SHA` on every
   build/release attempt. Missing access or an unknown current upstream SHA
   fails closed, even when a cached content tree exists.
4. Compare the fetched dump content and SHA with the recorded basis of canonical
   Windows GameData. Reconcile every approved addition, modification and removal
   before building Windows. Apply upstream-owned removals against their recorded
   ownership/basis; do not prune unrelated private/generated content. Preserve
   legitimate coexisting content and canonical repairs. An unexplained conflict,
   stale replacement or unreviewed content delta blocks the build.
5. Produce the deterministic complete `WINDOWS_GAMEDATA_MANIFEST` using the
   shared inventory/hash algorithm. Cover the complete selected dataset, not
   only the files changed in this release. Record content reconciliation and
   source provenance without publishing protected content.

Approved authored runtime catalogs use the existing reconciliation helper's
private `PRIVATE_CATALOG_ADOPTIONS` profile mapping. The three chest runtime paths
`Loot/MissionChestRKAllowlist.json`, `Loot/MissionChestSeasonalExclusions.json` and
`Loot/MissionChestSpecialExclusions.json` remain eligible together;
`QuestRewards.json`, `ObjectStateMachines.json` and runtime-consumed
`Playfields/{numeric-id}/Spawns.json` are independently eligible. Each row binds
`PATH`, an owning-checkout ignored `STAGED_PATH`, its approved `SHA256`, and
`APPROVAL` containing `BY=Mike`, ignored `INSTRUCTION_PATH`, the actual user
instruction's `INSTRUCTION_SHA256`, and a literal `TEXT` excerpt naming the
policy. Use private paths only in the ignored profile. Normal preparation and
hash-approved reconciliation adopt these bytes after upstream merging. Chest and
object-state-machine catalogs replace only absent/empty public placeholders or
retain identical approved bytes; quest rewards preserve every existing table.
Spawn repairs require approval naming the complete relative path and an existing
nonempty valid spawn catalog; they may add dictionary fields only, preserving
every prior field, scalar type/value, list length and placement order. Reject
unexplained private changes and empty replacement catalogs. Local replay
retains exact instruction/before/after payloads; portable evidence carries bounded
identities only. Never reset canonical state or copy policies directly into the
selected data tree to bypass reconciliation. Generated-items, source verification
and the release validation requirements below still apply.
An already-present owner-approved modification can be recognized through
`--already-present-content` on `prepare-build` and `reconcile-content`.
Use an ignored JSON request with `FORMAT_VERSION=1`, `FILES` rows containing
`PATH` and `SHA256`, and `APPROVAL` containing `BY=Mike`, the ignored
`INSTRUCTION_PATH`, its `INSTRUCTION_SHA256`, and a literal `TEXT` excerpt
that names every exact path and approved hash. Each changed path must exist
at the applied checkpoint, be admitted runtime content, and match the exact
bytes of a freshly authenticated private upstream addition or modification.
Replay reverses only these measured rows to verify the previous applied
manifest. The separate measured plan hash is required before applying the
plan. Applying preserves the already-present bytes and records the verified
full checkpoint.

Content preparation and reconciliation may select `--content-source-worktree`
when the owning checkout has unrelated source work. Run the selected clean
linked worktree's tracked contract command with `--repository-root` referring
to the owner of the existing canonical GameData, private profile and state.
The source view must be ignored inside that owning checkout, share its Git
common directory and match freshly fetched public master. This option is
limited to content operations. Build and release acceptance still require
their existing source, content and startup evidence.

## Release validation and owner authorization

Choose one of two validation methods for the release.

- **Manual in-game acceptance.** Prepare the applicable Windows build and
  startup from the selected source and complete canonical GameData. Record
  `WINDOWS_USER_ACCEPTED=YES` after Mike explicitly accepts that tested build.
  Preserve the measured build/startup receipt, its original source and content
  provenance, and the user evidence. Mike operates the AO client unless the
  current task explicitly authorizes client control.
- **Automated acceptance.** Verify passing automated evidence for the affected
  source, runtime and content inputs. Bind that evidence to explicit project-owner
  authorization for the intended release and record the actual validation method.
  Preserve measured check results, input identities and artifact hashes. Preserve
  the actual manual-test status in any Windows evidence.

For both methods, validate affected dependencies when source or build inputs
change. Validate the affected content when deployable GameData changes. Determine
equivalence from verified build-input fingerprints, canonical manifests and
artifact hashes. Documentation, capture evidence and other files outside those
inputs do not invalidate matching validation. Matching verified GameData
`Output/` trees prove upstream content equivalence. The complete canonical
manifest additionally proves the selected runtime data, including coexisting
private repairs and generated files. Attach a derived evidence record when
reusing validation under a different commit and retain the original revisions.

Use the canonical private release authorization record for both methods. Bind
the attributable original owner instruction and the verified validation evidence
to the selected release and its deployment scope. The builder, verifier and
installer must use the same authorized decision and reject stale, missing or
mismatched evidence. An instruction that explicitly authorizes the intended
deployment covers building, packaging, and activation within its recorded scope.
Request a new authorization only when authority is missing for the selected release.

## Freeze the accepted release

Freeze the selected source/dump/manifest tuple and its hash-bound evidence and
authorization. Record `ACCEPTED_PUBLIC_MASTER_SHA` as the selected public source
identity, and preserve the distinct derived Linux/package source SHAs and the
original revisions of any reused evidence.

Fetch and record newer tips without changing the frozen release. An authorized
provenance-only change may reuse validation after proving input equivalence.
Refresh the affected validation and obtain authorization for any selected
deployable change outside the recorded scope.

## Linux and live-server package

1. Verify release validation, owner authorization and the frozen inputs before
   Linux release work. Reconcile Linux product source to the exact selected
   public SHA. Inventory all differences and allow only explicit Linux
   build/packaging/service adaptations that preserve public product semantics.
2. Require `LINUX_PUBLIC_BASE_SHA == ACCEPTED_PUBLIC_MASTER_SHA` and
   `PUBLIC_RUNTIME_DIFFS=0`. Private derived commits do not make Linux an
   independent product authority; runtime equality is not waived by tooling or
   content allowances.
3. Supply the accepted canonical GameData result through only its
   actual delta and explicit removal list. Reuse verified unchanged content;
   do not recopy/reconstruct the entire tree or create a separate Linux dataset.
4. Use the configured private local Linux builder with the SDK, runtime
   identifier and native dependencies required by production. Publish Linux
   executables and dependencies from the frozen inputs. Validate platform and
   runtime compatibility before transfer. Reject Windows artifacts. Keep
   Windows and Linux outputs and intermediates separate. Production receives
   validated artifacts and never compiles them. GitHub remains source control.
   Use the local validation gate in the workflow instructions for applicable changes.
5. Produce `LINUX_GAMEDATA_MANIFEST` with the same complete deterministic
   algorithm and require equality with the accepted canonical manifest.
6. Build/publish only the impacted engine/project dependency closure. Reuse
   verified unchanged engine outputs and evidence. Skip compilation for data-only
   and configuration-only releases. Validate complete target inventory, package
   integrity, affected and dependent service readiness, provenance and GameData.
   Include WorldEngine when the current topology requires it. Apply the PATCH
   MODE baseline and touched-failure rules.
7. Push source and tooling changes only to the verified private Linux
   destination. Keep build outputs, caches and acceptance evidence private.
   Stop before production access unless deployment is explicitly authorized.

## Authorized deployment and live verification

Verify that the release authorization includes deployment before activation.
Use the canonical entrypoint and approved tooling-access rules documented in
private operations.
Stage and validate the incremental release before taking live activation steps.
The installed result must match the complete accepted inputs, including the
exact approved Linux binaries, configuration, required migrations and all
GameData additions, modifications and removals. Limit transfer to the changed
and required files. Hold the deployment lock through verification or rollback.
Rehearse destructive and failure-injection cases in isolated staging.

After deployment, compute `LIVE_GAMEDATA_MANIFEST` from the complete actual
selected live dataset using the same deterministic algorithm. Require:

```text
LINUX_PUBLIC_BASE_SHA == ACCEPTED_PUBLIC_MASTER_SHA
PUBLIC_RUNTIME_DIFFS=0
accepted canonical GameData manifest == LINUX_GAMEDATA_MANIFEST == LIVE_GAMEDATA_MANIFEST
```

Keep the accepted inputs and resulting source/content manifests in private
provenance. An old package, deployment checkout or running release does not
redefine product/content authority. Mike performs final live client acceptance.

## Fail-closed validation

Refuse the affected build, Linux release or deployment when:

- public master cannot be fetched, the selected commit cannot be verified, or
  a new governed Windows build does not use its selected source;
- private content upstream is inaccessible, its current SHA is unknown, or its
  approved changes have not been reconciled before Windows build;
- required canonical private/generated content or a repair would be silently
  lost, or a content conflict/removal has no approved ownership decision;
- release validation or owner authorization is missing, corrupted, stale or
  fails to cover the selected source, deployable content or intended operation;
- Linux product source differs from the accepted public master or has an
  unexplained/unallowlisted adaptation;
- Linux consumes a different GameData manifest or an independently reconstructed
  dataset;
- production code was compiled outside the configured local Linux builder, or
  the artifacts do not match the production Linux architecture and runtime;
- a deployment lacks explicit authorization or would omit an accepted content
  addition, modification or removal;
- the computed live manifest differs from the accepted canonical/Linux manifest.

Use the existing repository-owned gates and their regression checks. Never
manufacture a receipt, relabel historical evidence, suppress an unknown mismatch
or change product behavior merely to satisfy a release validator.
