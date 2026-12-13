# Workflow

This document defines approved command forms; it does not authorize actions by
itself. Run automated fixture, unit, regression, smoke, or acceptance suites
only when Mike explicitly requests them. A section described as mandatory is
mandatory only for an explicitly requested workflow or acceptance event within
that section's scope.

## Local validation before merge

Run the applicable checks in the owning checkout before merging. GitHub stores
source, reviews and history. Its Actions service is disabled in both
repositories, so PR authors record the exact candidate, reviewed base and
actual local result in the PR. Re-run the affected gate after either commit or
another checked input changes. A failing required local check blocks the merge.

Run the public-source gate from the owning Windows product checkout with the
exact base commit of the proposed change. Keep its diagnostics and test results
in the local ignored workspace.

```cmd
cmd /d /c tools\validate_local.cmd --base <exact-base-sha>
```

This runs the architecture mutation and changed-source checks, public catalog
and governance checks, and the focused runtime fixtures. Use the
[private catalog review](../project/ARCHITECTURE.md#data-oriented-gameplay) when
the result flags authoritative private content. Private Linux operations
validation uses `aorebirth.py validate-local` in its pinned local WSL2
environment. These checks authorize neither a production release nor client
control.

## First Checks

### Scoped DATA_ONLY preparation and checkpoint recovery

Use `--scoped-data-only <ignored-selection.json>` with the existing
`prepare-build`, `reconcile-content` and `reuse-data-only` commands when an
explicitly approved content closure retains an older accepted runtime. Supply
`--content-source-worktree <clean-linked-source-view>` when the canonical
checkout contains another owner's active development. The running contract
must belong to that clean view and the same Git common directory.

The selection names its hash-bound prior Windows acceptance, exact content paths
and expected upstream blob identities, reviewed unchanged consumer source paths,
approved public additions already present in canonical data, and the actual
owner instruction. An optional verified private Git object cache supplies bytes
only after fresh authenticated upstream tree lookup. It cannot replace authority.
The helper generates all reconciliation, recovery and binary reuse receipts.
The existing monitored runner may allocate a fresh empty `attempt-<uuid>` output
inside release state and pass `--scoped-state-bundle` to `prepare-build`. Keep
that reservation through preparation and activation, and promote the output
after its applied canonical checkpoint has been verified. This does not move
historical release evidence into disposable ownership.

Recovery verifies the complete observed dataset against the accepted manifest
plus exact current public additions. It retains the recorded checkpoint and
actual drift before-images. No receipt is rewritten. Reconciliation changes only
the selected paths, records every deferred authority change, preserves unrelated
file identities, and restores changed files after failed activation. Later
ordinary reconciliation still sees the deferred content, including catalogs
awaiting their corresponding runtime release.

The resulting `PUBLIC_MASTER_SHA` identifies the retained accepted runtime;
`PUBLIC_FETCH.TIP_SHA` and the scoped content proof identify current repository
authority. All retained binaries are measured. Changed runtime consumers,
selected content drift, incomplete selection, unexplained canonical differences
or changed authorization reject reuse. No compiler is invoked.

For release startup from the clean source view, set the process-local
`AO_REBIRTH_STARTUP_REPOSITORY_ROOT` to the canonical owning checkout and invoke
that source view's existing `start-engines.cmd -ReleaseBuildAttempt <receipt>`.
The launcher requires the governed attempt and a shared Git common directory,
uses the owning checkout's database preflight and installed binaries, and calls
the source view's matching contract verifier. This preserves other owners' work.
Record the actual startup normally and stop for fresh owner acceptance; prior
acceptance proves binary lineage and cannot accept the new content/startup.

### Manual Windows GameData-only acceptance

After governed reconciliation, prepare a reuse attempt against a prior
exact accepted Windows bundle. Use the actual acceptance receipt path and
SHA-256. The wrapper measures the retained binaries and rejects changed
engine inputs or an unmatched runtime before permitting startup.

```cmd
cmd /d /c tools\windows_release_contract.cmd reuse-data-only --data-only-windows-baseline <prior-acceptance.json> --data-only-windows-baseline-sha256 <sha256>
cmd /d /c start-engines.cmd -ReleaseBuildAttempt <new-build-attempt-receipt>
```

Use canonical GameData for the governed startup. Run the targeted reader
checks for the changed files, record the actual startup receipt with the
existing `record-startup` command, and get Mike's explicit acceptance with
`accept-windows` for that exact tuple. The earlier acceptance establishes
binary provenance. The new receipt establishes readiness for the changed
GameData.

### Historical Legacy-retirement validation

This subsection records the completed retirement workflow. It is not a routine
first check and does not redefine the active task. `ZoneEngine_New` is the only
supported zone runtime.

NewEngine is the only supported zone runtime. Mike authorized retirement of the
old engine after the content cleanup reached master. Preserve all durable-state
and schema checks; do not change production or the developer branch as part of
source retirement. Full gameplay parity is not the operational gate.

After the normal NewEngine Debug build, generate/check the source inventory:

```cmd
cmd /d /c Tools\generate_newengine_cutover_inventory.cmd --write
cmd /d /c Tools\generate_newengine_cutover_inventory.cmd --check
```

The Roslyn tool reads the NewEngine project-reference graph and source; it does
not load engine code, access a database, or modify gameplay. It requires the
normal Debug reference assemblies. Dependency symbols are compiler-resolved;
DAO method/table candidates retain explicit static-analysis limits.

For disposable schema/transaction/restart validation use the existing wrapper
with its required explicit engine path:

```cmd
cmd /d /c Tools\run_zoneengine_schema_validation.cmd --run-disposable --engine <absolute-built-ZoneEngine_New.dll>
```

This fixture accepts no application connection string and creates its own
labelled loopback MySQL. It includes exact item/credit/location fresh-repository
reloads across engine restarts and a Legacy-table staleness check. Its
`LOGIN_WIRE_ACCEPTANCE=NOT_EXERCISED` result must never be relabelled full
account-login/character-selection/reconnect acceptance. See the operational
report for that evidence boundary.

For real LoginEngine authentication, character selection, NewEngine TCP entry,
inventory mutation, reconnect, distinct-process restart, nano/morph/quest reload,
morph cancellation and negative admission tests:

```cmd
cmd /d /c Tools\run_newengine_connected_acceptance.cmd --engine <absolute-built-ZoneEngine_New.dll> --login-engine <absolute-built-LoginEngine.exe-or-dll>
```

Use the normal Windows build's `AORebirth\Built\Debug\ZoneEngine_New\ZoneEngine_New.dll`
and `AORebirth\Built\Debug\LoginEngine.exe` for an exact-source acceptance run.
This synthetic client uses AOtomation codecs and the existing login-key encoder;
it does not start the AO client. Setup writes finish before engine startup.
After startup only network actions mutate state; SQL/DAO access is read-only.
The fixture creates and removes its own labelled loopback MySQL/network and
processes, records source/binary provenance, and returns nonzero if zone admission
accepts an unauthenticated character. Positive lifecycle PASS does not override
that negative gate. Retain the console log under `build-verify` and link the
actual SHA in `NEWENGINE_CUTOVER_VALIDATION_RECEIPT.md`.

For current generated mission chest acceptance, use the same disposable fixture:

```cmd
cmd /d /c Tools\run_newengine_connected_acceptance.cmd --engine <absolute-built-ZoneEngine_New.dll> --login-engine <absolute-built-LoginEngine.exe-or-dll> --chests-only --world-engine <absolute-built-WorldEngine.dll>
```

This opt-in cohort compiles the current chest path and existing shared wire,
authentication, process and database helpers. The default cohort still reports
its older fixture API failures. Set the existing `AO_REBIRTH_GAMEDATA_PATH` to
the complete dataset. The chest cohort rolls/accepts through TCP and checks
opening, transfers, authenticated reconnect and distinct-process restart using
its own labelled database and WorldEngine on a fresh loopback endpoint, with a
fixture-only token and the World status listener disabled. The World binary is
required; this cohort never falls back to the normal World endpoint. Indoor positioning uses direct-control packets;
this does not establish original-client visuals or player walking. Preserve
running outputs by using separate standard MSBuild `OutDir` paths when needed.

When migrations are prohibited, set `AO_REBIRTH_CHEST_FIXTURE_SCHEMA_PATH` to a
current schema-only SQL snapshot containing the existing schema migration ledger
and allocator metadata, with no player, inventory or mission rows. The chest
cohort imports it only into its newly created disposable database, seeds the
canonical teleport definitions there, and checks schema readiness without
executing migrations. Keep this snapshot private under ignored `build-verify`.

For an isolated startup/stop comparison against an exact baseline binary, replace
`--chests-only` with `--lifecycle-only`, retaining all three binary arguments.
This mode requires the empty snapshot, starts only its owned World/Login/Zone,
and stops after readiness without character setup or gameplay. Stop records each
process's binary hash, numeric exit and ordered shutdown failure types; every
nonzero exit remains a failure.

Only chest acceptance may opt in with
`AO_REBIRTH_CHEST_ALLOW_PROVEN_SHUTDOWN_BASELINE=1` after an exact current public-source
baseline reproduction. Supply its actual immutable proof using
`AO_REBIRTH_CHEST_SHUTDOWN_BASELINE_PATH` and the measured
`AO_REBIRTH_CHEST_SHUTDOWN_BASELINE_SHA256`; the fixture verifies the proof hash,
source identity and natural-stop metadata before acceptance. The logged baseline
source/proof identity comes from that record, never a historical hardcoded label.
This permits only Zone exit `3` with exactly the ordered failure types
`NotSupportedException,ObjectDisposedException`. The actual exit/signature remain
logged and the final result becomes `PASS_WITH_PROVEN_BASELINE_EXCEPTIONS` if used.
The flag is cleared from child environments; lifecycle/default modes, Login/World,
other exits and other signatures remain strict.

Run:

```cmd
git status --short --branch
```

Identify dirty files before editing. Do not revert user or previous-agent work unless Mike explicitly asks.

## Git Pull Safety (subsystems)

- Commit subsystem work **before** pulling. Uncommitted Mail/Pets/etc. gets dropped by rebase.
- Always merge:

```cmd
git pull --no-rebase origin master
```

- Never `git pull --rebase` when you have local gameplay subsystem commits.
- See `docs/project/SUBSYSTEMS.md`.

## Known Workflow First

- Before exploratory commands, check the project AI docs for the documented workflow.
- For known workflows, use the documented command first.
- If a wrapper exists, use the wrapper.
- Do not bypass wrappers with hand-rolled command chains unless the wrapper itself is broken and the task is specifically to repair it.
- If no wrapper exists for a recurring task, create the smallest practical `cmd.exe` wrapper only when that is within the task scope, then document that wrapper as the approved entrypoint.
- If the documented command is missing, ambiguous, or outdated, stop and report the documentation gap. Do not improvise a discovery session.

## Command Syntax Safety

- Do not improvise shell syntax. Use repository-approved command forms, documented wrappers, and simple shell-safe commands. Malformed command syntax is an agent workflow violation and must be prevented, not merely corrected after failure.
- Agents must not run probe commands, line-count probes, empty-pattern commands, placeholder commands, or shell-syntax experiments unless Mike explicitly requests that investigation. Required file inspection must use known-good targeted read commands only. A malformed probe command is an agent workflow violation even if it causes no repo change. Reporting the bad command afterward is not enough; prevention is required.
- Do not run line-count probes just to prove a file exists or estimate file size.
- Do not run `find`, `findstr`, `rg`, `grep`, `dir`, or similar commands with empty patterns, placeholder arguments, or syntax experiments.
- Required workflow-doc reads must use known-good targeted read commands only.
- If a file needs to be inspected, read the relevant section directly using a known-good command form.
- A malformed probe command is still an agent workflow violation even if it caused no repo change.
- Malformed command syntax is an agent workflow violation and an agent execution error, not a project blocker. Malformed search, find, rg, grep, dir, or line-count commands are agent execution errors, not project blockers. If a command fails because of quoting, shell syntax, escaped characters, regex syntax, or path quoting, immediately rerun the task once with a simpler command form.
- Search commands must be shell-safe. For ripgrep on Windows/cmd workflows, prefer repeated `-e` patterns instead of complex quoted regex strings.
- Good:

```bat
cmd /d /c rg -n -e "PatternOne" -e "PatternTwo" AORebirth\Server
```

- Bad:

```bat
rg -n 'PatternOne|PatternTwo' "AORebirth/Server"
rg -n "(PatternOne|PatternTwo)" "path with nested quoting"
```

- Do not combine fragile quoting with paths containing spaces. Use simpler searches, narrower paths, or multiple safe commands instead.
- Keep output compact. Do not dump full files, full logs, broad recursive output, or noisy command output into chat or the context window. Use targeted searches, line-numbered snippets, and concise summaries.
- If a malformed command happened, final reporting must include the failed command category, the corrected safe command form used, and confirmation that the malformed command did not change repo state. This reporting is required after prevention failed, but it does not excuse the workflow violation. Do not paste a giant output dump.

## Small Task Discipline

For small docs-only or workflow-rule edits, use the smallest sufficient action. If the prompt names the exact target files, do not rediscover them; inspect only the named files and the smallest relevant sections.

For small scoped tasks:

- Use at most three pre-edit commands.
- Use at most two validation commands.
- Use at most one final status command.
- Do not search memory files, generated docs, project state, or the broader repo.
- Do not inspect source code, build scripts, logs, captures, or unrelated docs.
- Do not build, launch the game, start live capture, start or stop engines, or use PowerShell.

Progress update discipline:

- Use at most one short pre-edit progress line and one compact final response.
- Do not narrate obvious steps such as staging, validation starting, commit starting, push starting, or final status checking unless something fails or user action is needed.

Stop-after-success rule:

- Once the requested change is made, validation passes, and the commit/push is complete, stop. Do not perform extra audits, cleanup, refactoring, project-state edits, generated-doc updates, exploratory searches, or additional verification not requested by the task.

## Command Budget And Context Protection

- Protect the context window as a project resource.
- For known workflow startup, use at most one command to start the tool.
- Use at most one optional command to verify expected output only if required.
- Use at most one optional command to inspect a targeted failure log only if the start command fails.
- Do not rediscover known commands with repo-wide searches, directory sweeps, process sweeps, tasklist sweeps, repeated log reads, or source-code inspection.
- Prefer exact known paths over discovery commands.
- Prefer targeted file reads over broad searches.
- Do not paste large command output, long transcripts, repeated directory listings, tasklist output, full logs, or broad search results into chat.
- When a command is expected to be noisy, redirect output to a local log file and summarize only the result, exact command, relevant path, or smallest relevant error.

## Command Permissions

- Run shell, Git, build, test, validation, and capture commands normally first.
- PowerShell is disallowed for AORebirth build, launch, validation, and live capture workflows.
- `.ps1` wrappers are deprecated for Codex AORebirth workflows. Use `cmd.exe` or Git Bash.
- Do not set `sandbox_permissions` or use `require_escalated` unless the normal command has already failed with a real OS permission error.
- Before retrying with escalation, stop and report the exact command, working directory, target path, and full error text.
- Do not use admin elevation or machine-wide policy changes for routine repo work.

## Build And Engines

### Permanent build/release contract

Ordinary Windows development can use Visual Studio Build or, with the .NET 10 SDK:

```cmd
dotnet build AORebirth\Server\ZoneEngine_New\ZoneEngine_New.csproj
```

This source compilation needs no private release profile/content/provenance or
acceptance state, including when using the Release configuration. Publishing is
still guarded. `AORebirthGovernedRelease=true` explicitly requires the existing
release guard; an active wrapper capability cannot opt out of that validation.
The existing `tools\build_aorebirth_debug.cmd` and
`tools\windows_release_contract.cmd` release commands remain governed and fail
closed without their required private configuration. The helper's
`verify-build-token --developer-build` checks only ordinary compilation scope;
it rejects release arguments/active capabilities and creates no release state.

Follow [BUILD_RELEASE_CONTRACT.md](../project/BUILD_RELEASE_CONTRACT.md) before
every governed release attempt. Fetch and record the public-master tip and
verify the exact authorized revision. The governed Windows path uses the
selected source and its supported patch selection for scoped builds. Check the
configured private content upstream every attempt. Reconcile approved additions,
modifications and removals and preserve legitimate canonical repairs and
private/generated content.

PATCH MODE is the default; FULL RELEASE MODE is permitted only under the
conditions in the build/release contract. Record the code/content impact and
dependency closure before selecting build, publish, validation and transfer
work. Build impacted engines and dependencies through the existing supported
workflow; reuse verified unchanged outputs with their original provenance and
the required current derived receipt. The full-engine commands documented below
describe their existing scope, not an instruction to rebuild every engine for
every patch. This policy does not introduce undocumented command switches or
waive a current source/content, acceptance or publication check.

The public Windows contract entrypoint is:

```cmd
cmd /d /c tools\windows_release_contract.cmd --help
```

Its `prepare-build` operation records fresh source/content intake and the complete
canonical GameData manifest. `reconcile-content` applies only approved content
decisions. The normal product build wrapper enforces the same pre-build intake;
direct product builds must not bypass it. Private role bindings and canonical
data remain in the configured private intake settings.

For a governed Windows build of a selected ZoneEngine-only runtime patch, pass
the existing planner JSON through `--patch-selection` and its approved digest through
`--approved-patch-selection-sha256`. Use the owning private profile and
provide the hash-bound prior Windows acceptance bundle for unchanged engine
artifacts. The release wrapper records the freshly fetched authority tip
separately from the selected checkout source. Use the measured startup and
Mike's explicit in-game acceptance when choosing the manual release path.

When changed inputs or an explicit fresh-data instruction require renewed item data, build the current
Tools/RDBDataExtractor/RDBDataExtractor.csproj from that exact public SHA and
run its existing items-only extraction into a new Git-ignored staging directory.
Record the actual successful build/extraction commands and UTC times, complete
source and tool-output identities, stable RDB index/shard inputs, staged
items.dat identity and current compiled ItemsDatReader results in the ignored
version-1 generated-items receipt. Do not substitute an unproven older catalog or build.
Set REQUIRE_GENERATED_ITEMS in the ignored release profile for this requirement.

Pass that receipt through the existing content-plan approval flow:

```cmd
cmd /d /c tools\windows_release_contract.cmd prepare-build --generated-items-receipt "<ignored-receipt>"
cmd /d /c tools\windows_release_contract.cmd reconcile-content --generated-items-receipt "<ignored-receipt>" --approved-plan-sha256 "<measured-plan-sha256>"
```

Generated-items adoption is limited to protected items.dat, together with the
ordinary approved additions/modifications/removals. For reviewed playfield
surfaces, the same two commands accept `--generated-surfaces-receipt
"<ignored-surface-receipt>"`. Its version-1 receipt references the measured
generated-items receipt for the same exporter build, source closure and RDB
inputs, and binds each actual playfield export and compiled reader observation.
The helper parses the complete binary layout and permits only a missing cell 0
whose nonempty payload matches its header-stripped SurfaceResource body. Every
existing nonzero cell remains byte-identical; an existing cell 0 is never replaced.
Raw stages, RDB paths and replay payloads remain ignored/local; portable evidence
contains only bounded identities and measurements. Later unchanged intake uses
the applied canonical checkpoint without repeating generation.

When fresh regeneration is required,
a byte-identical export still needs its measured new provenance. An unrelated
product SHA change alone does not require regeneration: qualified cache or
derived-receipt reuse must prove the relevant source/tool/input closure and
output hashes unchanged under the contract, preserving the original execution
identity rather than claiming another export. An explicitly approved
REQUIRED_CURRENT_CATALOGS profile mapping may restore an absent required catalog
from its exact current public or private source; it never replaces present
private content. For `PUBLIC_PRODUCT_DATA` / `ItemTemplates.json` only, an explicit
`ENTRIES` list may restore missing hash keys from the current source snapshot.
Present keys retain their complete private values and aliases. Local replay binds
the source and before/after payloads; portable evidence contains only their
identities, selected-entry hashes and measured preservation counts and hashes.
The next normal build carries these measured bindings without
another exporter run. Raw catalogs, client inputs and exporter binaries stay
local; portable acceptance contains bounded identities and measurements only.
Current ItemTemplateCatalog loading is validated after the real Windows build
by its fresh startup log, including decoded and distinct template counts and
the exact canonical items.dat path. It is not a prerequisite for adopting the
new file before compilation.

For manual Windows release startup, pass the completed build-attempt receipt
to the existing CMD launcher:

```cmd
cmd /d /c start-engines.cmd -ReleaseBuildAttempt "<build-attempt-receipt-path>"
```

This opt-in release mode records the actual launched process generation and
selected data root against the measured build attempt. Ordinary testing starts
without that option remain unchanged. After the existing startup/status checks,
use `record-startup` with the exact build/startup receipt and its captured release
startup evidence. This records readiness with user acceptance still
`NO`. Stop and hand the build to Mike for testing. Only after his explicit
acceptance may `accept-windows` bind that user evidence to the exact public SHA,
dump SHA, canonical manifest and Windows receipt hash. Command-specific required
arguments are described by the entrypoint help; do not manufacture acceptance
evidence or treat a successful build as Mike's approval.

For automated release acceptance, use the canonical private release entrypoint
with the owner instruction and the passing, hash-bound validation evidence.
Verify evidence coverage for the affected source and content. Preserve measured
Windows results as evidence when applicable and retain the original commit and
artifact identities. Existing results can be reused when the relevant build
inputs and canonical data are verified identical. Documentation and capture-only
changes do not trigger a rebuild or fresh gameplay acceptance. A feature
validation or local-startup receipt alone grants no release authority.

Freeze the authorized selection for Linux. Record new upstream tips separately.
Use the canonical entrypoint in private Linux operations to prepare the local
incremental build or reuse verified outputs. Keep Linux outputs and
intermediates separate from Windows. Use the same release authorization for the
build, verification and deployment when it includes all three operations.
Require identical complete canonical, Linux and live GameData manifests.
Derive the result from the verified checkpoint plus every accepted addition,
modification and removal. Exclude research, raw evidence, caches and temporary
build material from runtime payloads.

### Editable NewEngine content

NPC, vendor, quest and dialogue definitions live in the validated editable
GameData and NewEngine content sources. Do not regenerate compiled Accepted
catalogs or evidence-based spawn authorization.
When Mike explicitly requests the applicable automated suite, run
`dotnet test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj`
for NPC composition, content boundary, weapon selection and nano cancellation gates.
The established exact-source and connected acceptance wrappers remain required.

Historical capture and binding ledgers remain offline evidence. The retired
Legacy executable and compiled NPC catalogs are not required to edit or validate
NewEngine content.

After code changes that affect server binaries, apply the recorded impact scope:

1. Stop engines if running processes are locking build outputs.
2. Build the impacted dependency closure using the supported governed path.
3. Restart affected engines and required runtime dependencies through the existing supported lifecycle workflow; use the full restart wrapper only when its complete scope is required.
4. Check engine status and expected ports only through the existing quick wrapper output.
5. Do not start WebEngine unless explicitly needed.

Stop engines through an approved `cmd.exe` or Git Bash workflow only. Do not run `stop-engines.ps1` from Codex.

Build:

```cmd
cmd /d /c tools\build_aorebirth_debug.cmd
```

The normal build wrapper delegates to `NewZoneEngineBuild\build.cmd`, which
builds the existing .NET 10 ChatEngine/LoginEngine project graph and
`ZoneEngine_New`. It resolves Visual Studio MSBuild through `vswhere.exe`,
restores SDK package references and enforces `ACTIVE_CHECKOUT_WINS` before
building. It also builds the read-only .NET Framework DatabasePreflight into
`AORebirth/Built/Debug/DatabasePreflight` with isolated referenced assemblies;
optional WebEngine is outside this normal core-engine build.
The retained mixed-framework auxiliary implementation below
the forwarding wrapper is historical and does not run.

Do not use raw AORebirth MSBuild validation with `/m` or MSBuild node reuse.
The current wrapper builds with:

```cmd
MSBuild.exe <project> /t:Build /p:Configuration=Debug /m:1 /nr:false /v:minimal
```

Build-time NuGet restore through `.nuget\NuGet.targets` was removed from project
files. The database preflight's .NET Framework references still require the
existing packages.config folders. When those are missing, the wrapper restores
them explicitly through the solution before building the isolated preflight:

```cmd
MSBuild.exe AORebirth\AORebirth.sln /t:Restore /p:RestorePackagesConfig=true /m:1 /nr:false /v:minimal
```

Do not reintroduce project-level `RestorePackages` targets or `.nuget\NuGet.targets` imports.

If a Codex shell command times out during build validation, do not treat timeout exit code `124` as a build failure until checking for orphaned build child processes and stopping them.

Start engines, stop engines, and check engine status through approved `cmd.exe`
or Git Bash workflows only. Use the read-only root wrapper below for status:

```cmd
cmd /d /c status-engines.cmd
```

### Cross-checkout engine ownership (`ACTIVE_CHECKOUT_WINS`)

Before a governed core-engine build, start, or restart, the lifecycle workflow
enumerates LoginEngine, ChatEngine, and ZoneEngine_New processes, records each
accessible executable path and owning checkout, and stops every positively
identified AORebirth instance. Another AORebirth checkout is stale development
state for this operation and does not require separate permission from Mike.

Identification requires the exact process name and complete canonical suffix
under `AORebirth\Built\Debug`; a port number or process name alone is never
sufficient. Shutdown first signals the identified process through its owning
checkout, then tries its window-close path, and force-stops only that confirmed
PID after the existing bounded timeout. The workflow waits for exit and for all
governed ports to be released. An unknown, inaccessible, or unverified port
owner is never killed and blocks the build/start with its ownership failure.

Read-only identification without stopping a process is available through:

```cmd
cmd /d /c stop-engines.cmd -CoreOnly -IdentifyOnly
```

The status wrapper reads configured ports, resolves listener PIDs through
Windows CIM, and correlates each listener with the exact canonical executable
under `AORebirth\Built\Debug`. It fails closed on missing processes or ports,
wrong owners, multiple listener PIDs, split multi-port ownership, duplicate
engine instances, or unavailable executable ownership. Verified mappings are
ChatEngine `6996` and `7012`, LoginEngine `7500`, ZoneEngine_New `7501`, and optional
WebEngine `8181`. An absent WebEngine with a closed port is healthy; any partial
or conflicting optional-Web state fails.

Useful read-only modes are:

```cmd
cmd /d /c status-engines.cmd --core
cmd /d /c status-engines.cmd --web-required
cmd /d /c status-engines.cmd --prestart WebEngine
```

Before database-dependent startup, run the read-only preflight:

```cmd
cmd /d /c preflight-database.cmd
```

It requires `AO_REBIRTH_MYSQL_CONNECTION` in the current CMD process, opens
through the production MySQL configuration/connector path, requires
`cellao_codex_clean`, verifies all 34 required tables and read access, and fails
if any `characters.Online` value is nonzero. It performs no writes, migrations,
resets, or schema repair.

For a governed rebuild and restart, use:

```cmd
cmd /d /c restart-engines.cmd
```

`restart-engines.cmd` validates database/schema readiness, stops all positively
identified AORebirth core engines and verifies released ports, builds the active
checkout, then starts only those fresh outputs. `start-engines.cmd` removes
positively identified stale-checkout engines before its normal exact-owner
prestart checks. Startup verifies exact launched-PID ownership and rolls back
only processes launched by that invocation. Managed shutdown trusts either
validated active-checkout PID metadata or exact canonical AORebirth engine
identity; it never kills by process name or port alone.

The existing full core-engine build includes `ZoneEngine_New`, the only zone
backend. It does not authorize automated suites. Build the full core-engine set
without starting it, when that scope is required, with:

```cmd
cmd /d /c NewZoneEngineBuild\build.cmd
```

This governed build also produces the current DatabaseMigrationTool in Release
configuration without executing it. Separate operator commands use that exact
artifact with `dotnet run --no-build --configuration Release`; schema writes
still require their own approval and the documented backup/stop acknowledgements.

To stop, rebuild, and start ChatEngine, LoginEngine, and `ZoneEngine_New` in the
governed order, use:

```cmd
cmd /d /c restart-engines.cmd
```

Legacy engine selectors are rejected before startup or shutdown. `-NewZoneEngine`
remains a redundant compatibility alias for the sole zone runtime.
New startup requires schema-current readiness before services are stopped or
started. No engine startup can migrate the database. `--validate-startup` checks
configuration and the packaged world without opening the database;
`--validate-database` performs read-only schema readiness. Neither is a migration.
The separate operator command and production boundary are documented in
`docs/project/ZONEENGINE_NEW_TRANSITION_PLAN.md`.

Clean checkouts must explicitly import the pinned offline Playfields archive
using `docs/project/PLAYFIELD_PACKAGE_SUPPLY.md` before offline startup acceptance.
Repository acceptance does not deploy production. Keep content/schema validation;
do not start a partially packaged world or substitute test fixture content.
Production promotion requires its separately authorized exact-source workflow.

WebEngine remains excluded from normal startup. Its explicit optional workflow
is:

```cmd
cmd /d /c start-web-engine.cmd
cmd /d /c stop-web-engine.cmd
```

Web startup requires database and stopped-state preflights, the built binary,
the complete manifest-bound PHP 8.5.9 runtime, and the final patched WebCore
tree. It performs no PHP or WebCore download. The wrapper validates, in order,
the database, binary, PHP manifest, complete runtime/modules/INI/real-CGI
contract, WebCore base and compatibility/final manifests, complete final tree,
and process/port ownership before launch and launched-PID verification. The
process validates the configured DB fields without connecting, acquires PHP
then WebCore leases, repeats both full validations before synchronously binding
the listener, and retains both leases for its lifetime.

WebCore uses an offline-only operator import. The only accepted upstream pin is
`765c3850767b63af1cd259bab7f2f7ca3e97adf9`; supply its exact ZIP from a local
path and run from a CMD rooted at the repository:

```cmd
cmd /d /c stop-web-engine.cmd
cmd /d /c import-php-runtime.cmd "C:\local-only\php-8.5.9-nts-Win32-vs17-x64.zip" 8.5.9
cmd /d /c import-webcore-assets.cmd "C:\local-only\CellAO-WebCore-765c3850767b63af1cd259bab7f2f7ca3e97adf9.zip" 765c3850767b63af1cd259bab7f2f7ca3e97adf9
cmd /d /c validate-php-runtime.cmd
cmd /d /c validate-webcore-assets.cmd
cmd /d /c validate-webcore-php.cmd
cmd /d /c Tools\run_web_engine_security_tests.cmd
```

WebEngine must be fully stopped for import. The wrapper enforces the exact
WebEngine stopped-state preflight, and the importer holds an exclusive
runtime/import lease through validation and activation. The command does not
acquire the ZIP and has no URL fallback. The pinned
archive SHA-256 is
`ef297e623040b375e64c543568ca94e44ed7cc59de6fe826ed5e42db95c020ab`;
the expected archive root is
`CellAO-WebCore-765c3850767b63af1cd259bab7f2f7ca3e97adf9`. Import validates the
base 7,140-file tree, applies the exact hash-bound compatibility overlay, and
validates the complete final manifest before activation. See
`docs/project/WEBCORE_ASSET_SUPPLY.md` and
`docs/project/PHP_RUNTIME_SUPPLY.md`.

The selected official runtime is PHP 8.5.9 Windows x64 NTS VS17, archive
SHA-256 `516c2d72231bd035c8a910120834add0ad208098b790b4909b2cbeb93ce135fc`.
All 25 patched PHP files must lint under that exact runtime. Unsafe historical
admin/member/authentication/mutation routes are denied by the host policy.
WebEngine remains development-only: no valid MySQL credential was available
for live semantics, transport is plaintext, and upstream licensing is
unresolved.

## Generated combat cohort

Git LFS is retained for exactly one current tracked artifact:
`docs/generated/capture_backed_npc_combat_inventory.json`. The accepted inventory
is 124,999,078 bytes, exceeding GitHub's normal 100 MiB blob limit. It is an
offline evidence/reproducibility input used by the cohort validator and retained
combat fixtures; it is not production GameData or a core-engine build input.
Do not remove its LFS rule or replace its pointer with ordinary Git content.

In a checkout created with LFS smudging disabled, materialize that exact tracked
artifact before Windows acceptance, generated-combat checks, or the mandatory
integration gate. From repository root, use the existing LFS mechanism:

```cmd
git lfs fetch origin --include=docs/generated/capture_backed_npc_combat_inventory.json --exclude=
git lfs checkout docs/generated/capture_backed_npc_combat_inventory.json
git lfs fsck --objects --pointers HEAD
```

The fetch is scoped to the current inventory; no published history or tracking
rules are rewritten. Checkout uses the fetched object and leaves the committed
pointer intact. `--check` below verifies the materialized bytes against the
committed cohort manifest. Do not regenerate the inventory merely to resolve a
missing LFS payload, and do not prune LFS objects required by other worktrees or
retained source history.

The generated combat inventory, runtime catalog, exact-byte fixtures, active
coverage, formula dataset, and generation manifest are one governed cohort.
Never edit a generated member by hand and never invoke a component generator
against its governed output. Use the coordinator wrapper:

```cmd
cmd /d /c Tools\generate_capture_backed_npc_combat_inventory.cmd --check
cmd /d /c Tools\generate_capture_backed_npc_combat_inventory.cmd --write
cmd /d /c Tools\generate_capture_backed_npc_combat_inventory.cmd --validate-current
cmd /d /c Tools\generate_capture_backed_npc_combat_inventory.cmd --validate-legacy-baseline
cmd /d /c Tools\generate_capture_backed_npc_combat_inventory.cmd --audit-scoped-raw-captures --capture-root "<capture-folder>"
cmd /d /c Tools\generate_capture_backed_npc_combat_inventory.cmd --audit-scoped-raw-captures --capture-root "<capture-folder>" --require-promotable-captures
cmd /d /c Tools\generate_capture_backed_npc_combat_inventory.cmd --audit-combat-capture-readiness
cmd /d /c Tools\generate_capture_backed_npc_combat_inventory.cmd --self-test-governance
```

With no argument, the wrapper performs `--check`. `--write` takes the exclusive
generated-artifact lease, captures immutable primary and auxiliary inputs,
builds the complete candidate, converges active coverage and formula data,
validates every byte/hash/count/identity, then publishes all five artifacts and
the manifest as one recoverable transaction. The manifest is the commit marker
and is replaced last. A changed input before publication or before commit aborts
and preserves or restores the prior complete cohort.

`--check` validates the committed accepted generated-combat artifacts without
reading historical raw captures. `--write` regenerates and publishes generated
artifacts from capture evidence. `--validate-current` remains the strict
historical raw validator and must not be weakened to pass when required capture
roots are unavailable. Use `--validate-legacy-baseline` only as a forensic audit
of the immutable legacy cohort; it may run with zero, some, or all historical
raw roots present and reports the observed availability.
Use
`--audit-combat-capture-readiness` before new combat recapture planning; it is a
non-mutating instrumentation readiness report and must distinguish
`CAPTURE_READY`, `ANALYZER_READY`, and `NOT_PROTOCOL_PROVEN` without claiming a
future capture has already proven values. Use
`--audit-scoped-raw-captures` only with explicit capture roots; it validates the
selected roots, requires validator-grade raw files, rejects sentinel combat
fields, reports `RAW_REVALIDATABLE`, `NEW_RAW_VERIFIED`, or
`BLOCKED_INSUFFICIENT_EVIDENCE`, and does not mutate the legacy cohort. Add
`--require-promotable-captures` when a scoped run is intended to gate promotion;
that flag fails closed on any blocked selected combat candidate. The scoped
audit reports all observed cohorts separately from combat promotion candidates
and does not treat social/vendor-only evidence as ordinary enemy combat. See
`docs/evidence/CAPTURE_BACKED_COMBAT_GOVERNANCE_20260819.md`.

Current-cohort validation and the normal server build use the tracked analyzer
source identity and do not require ignored `bin`/`obj` output from another
checkout. Before `--check` or `--write`, build `AOSharpCaptureAnalyzer` with the
documented command in the Captures section; generation requires the executable,
while validation of the checked-in cohort does not.

Supported build, AOtomation, and mandatory-gate readers route themselves through
the shared generated-artifact read lease. Direct active-coverage and formula
reads of governed inputs do the same and validate a live same-checkout delegated
lease. Do not bypass the lease with copied environment variables or a second
checkout.

Run the focused fault, recovery, delegation, timeout, path-independence, and
fixture-contention suite with:

```cmd
cmd /d /c Tools\run_generated_combat_concurrency_tests.cmd
```

Run the complete clean-worktree sequential/concurrent matrix with:

```cmd
cmd /d /c Tools\stress_generated_combat_pipeline.cmd
```

The stress runner performs two real sequential checks under distinct hash seeds,
two simultaneous real checks, and a held-reader/two-writer transactional fixture.
It fails on artifact drift, generation-identity drift, Git drift, timeout, or
lease/staging/transaction residue. See
`docs/project/GENERATED_COMBAT_PIPELINE.md` for the complete contract.

## Mandatory local integration gate

When Mike explicitly requests this acceptance event, run the complete
deterministic gate from a clean worktree:

```cmd
cmd /d /c tools\run_mandatory_integration_gate.cmd
```

Prerequisites are CMD, Git with Git LFS, Python, the repository package cache or
normal NuGet restore access, and the .NET Framework build toolchain used by the
approved build wrapper. The gate fails closed on a missing prerequisite,
deterministic engine-management contract failure, generated drift, any
AOtomation or playfield acceptance failure, mission drift, LFS failure, build
failure, or final dirty worktree. Mandatory stage 12 covers offline PHP supply,
WebCore compatibility generation, exact manifests, import/rollback leases,
request/CGI hardening, and conditional real-runtime lint when the ignored local
runtime and payload are installed. It runs with outbound proxy variables directed to a denied loopback
endpoint for proxy-aware clients, and a separate source contract bans network
APIs and acquisition commands from the WebCore asset manager. This is a
deterministic no-network-dependency contract, not an OS-level egress sandbox.
Engine-management tests use injected snapshots, fake database sources, and
temporary PHP/WebCore fixtures; they do not start the AO client, capture
tooling, production engines, access a live database, or require network access.
The checked-in gate requires no real PHP binary or WebCore payload; when both
validated local artifacts are present, the stage additionally runs all 25
syntax lints.

`restart-engines.cmd` is the repo-owned Codex restart entrypoint. Preserve its
preflight-before-stop ordering and do not bypass it with direct lifecycle
script invocation.

### Official Mission-Level Graph

Regenerate the compiled graph from the canonical checked-in CSV with:

```cmd
cmd /d /c tools\generate_mission_level_graph.cmd
```

Verify byte-for-byte reproducibility without writing with:

```cmd
cmd /d /c tools\generate_mission_level_graph.cmd --check
```

The upstream ODS is provenance only because its mission cells after level 133
were precision-coerced. Do not generate the complete graph from that ODS and do
not make production depend on either spreadsheet file.

## Historical: Retired ZoneEngine Official Playfield Placement Import

This retained workflow governs offline placement evidence from the retired
ZoneEngine era. `ZoneEngine_New` does not compile or load the generated official
placement catalog, and the current derived Linux inventory rejects that obsolete
runtime corpus. This section does not define current runtime content validation.

Import the verified official type-`1000014` placement corpus from the read-only
offline extraction under ignored `.local/official-playfield-placement-inputs`
inside this checkout with:

```cmd
cmd /d /c Tools\import_official_playfield_placements.cmd --write
```

Validate every pinned source artifact and shard, then verify the checked-in
normalized cohort byte-for-byte without writing with:

```cmd
cmd /d /c Tools\import_official_playfield_placements.cmd --check
cmd /d /c Tools\import_official_playfield_placements.cmd --test
```

The importer verifies all six global source hashes and all 630 source-shard
hashes before rendering. It preserves 32,805 independent official placement
records, including duplicate positions and exact duplicate records, and emits
one normalized shard per resource instance under
`docs\generated\playfields\placements`. The wrapper then regenerates or checks
the offline AORebirth representation/reconciliation inventory across the
official index, `Playfields.xml`, compiled registered content, bounded dynamic
descriptors, and exact PF4582 bridge. Counts that cannot be enumerated offline
remain null. Resources 103, 615, and 4805 remain explicit parser-limited shards
with zero synthetic placements.

The offline AORebirth inventory is declared in
`docs\reference\playfields\aorebirth-playfield-representation-manifest.json`
and rendered to
`docs\generated\playfields\official-playfield-reconciliation.json`. A null
count means the adapter cannot honestly enumerate that dynamic or external
representation offline; it must not be treated as zero.

The generated corpus remains an offline evidence layer and never authorizes
identity or behavior. It is not a `ZoneEngine_New` build input, packaged runtime
catalog, or validation contract. `ResourceInstance -> PlayfieldId` was accepted
only within this evidence corpus, with the original resource instance retained.
The source build label `18.8.62_EP1` means the official old-graphics-client
extraction source; it is not a gameplay-content or spawn-content partition.

## Historical: Retired ZoneEngine PF4582 Placement Import

These retained commands and generated-C# targets describe the retired
ZoneEngine. They are provenance only and do not define or validate
`ZoneEngine_New` runtime content.

Regenerate the normalized ICC Shuttleport placement catalog and audit report
from the checked-in authoritative source and runtime evidence map with:

```cmd
cmd /d /c Tools\generate_pf4582_placements.cmd
```

Verify byte-for-byte reproducibility, strict source validation, duplicate-position
retention, and fail-closed runtime activation with:

```cmd
cmd /d /c Tools\run_pf4582_placement_tests.cmd
```

The general official placement shard is the authoritative static official
source for PF4582. The specialized PF4582 source, reconciliation report, and
overlay remain the governed `SourceNpcId` crosswalk and historical evidence
layer and must agree with the general shard record-for-record.

The accepted placement source proves 206 placement records. `NpcId` is the
stable AORebirth source-placement key, not a proven native Funcom field.
Candidate respawn timing, names, flags, and unknown fields remain metadata; they
do not authorize movement, combat, loot, scripts, or runtime activation. Only
explicitly mapped existing runtime definitions may be active.

Audit all 38 numeric PF4582 `TemplateHash` groups against the governed evidence
ledger without changing runtime activation:

```cmd
cmd /d /c Tools\audit_pf4582_template_hashes.cmd
cmd /d /c Tools\audit_pf4582_template_hashes.cmd --check
cmd /d /c Tools\audit_pf4582_template_hashes.cmd --test
```

The audit pins its structured inputs, emits deterministic JSON and Markdown, and
fails closed on drift or conflicting evidence. The 24 baseline-unresolved hashes
account for 171 blocked placements. Ten additional blocked Island Reet rows use
the baseline-mapped ISRE hash, so the complete runtime blocked count remains 181.
Its accepted enemy-dossier projection is tracked under `docs/reference/pf4582`
and is tied to the complete raw dossier by SHA-256, allowing `--check` and
`--test` to run in clean or linked worktrees without the ignored capture folder.
Refresh that projection only when a newly accepted complete dossier supersedes
the current source:

```cmd
cmd /d /c Tools\audit_pf4582_template_hashes.cmd --refresh-capture-fixture-from "<accepted-enemy-dossier.json>"
```

No audit classification authorizes activation; promotion requires a separate
task with a stable source key to AO identity/profile bridge. `TemplateHash` is a
legacy AORebirth field name. Official EP1 evidence proves that the represented
value is a packed four-byte `ACGHash_t` scalar/tag, not a cryptographic hash or
a terminal mob-template identity.

Import reconciliation against the governed local 207-record official snapshot,
including the additional blocked `NCNN` record, is generated and checked with:

```cmd
cmd /d /c Tools\reconcile_pf4582_official_source.cmd
cmd /d /c Tools\reconcile_pf4582_official_source.cmd --check
cmd /d /c Tools\reconcile_pf4582_official_source.cmd --test
```

The generated official overlay and `IccShuttleportOfficialPlacementCatalog*.cs`
are retired-engine evidence/future-generation layers only. They were not
consumed by `IccShuttleportSpawn`; the retired-engine baseline was 206 records,
25 active, and 181 blocked. `NCNN` had no `SourceNpcId`, profile, or activation.

Regenerate and test the corrected structural bridge report with:

```cmd
cmd /d /c Tools\analyze_pf4582_template_identity_bridge.cmd
cmd /d /c Tools\analyze_pf4582_template_identity_bridge.cmd --check
cmd /d /c Tools\analyze_pf4582_template_identity_bridge.cmd --test
```

The current outcome is `STRUCTURAL_SOURCE_AND_CONSUMER_FOUND`, superseding the
historical `NO_BRIDGE_LOCATED` result. This proves the official source record,
parser/native consumer, field locations, vector, and accessors. It does not
prove an `ACGHash_t`-to-mob-template, `MonsterData`, dynel, or AORebirth profile
join. Do not call `GetHash` or `GetHashSpawnPoints` terminal identity consumers.

## Login Character Creation Tests

When Mike explicitly requests character-creation regression coverage, run:

```cmd
cmd /d /c dotnet test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj --configuration Debug --nologo -p:LoginCharacterCreationFocusedTests=true
cmd /d /c Tools\run_zoneengine_schema_validation.cmd --run-character-creation
```

The focused configurations reference the actual LoginEngine assembly and its
full DAO dependencies. The second command uses the existing labeled, loopback
disposable MySQL fixture, accepts no database connection or engine arguments,
and checks actual creation/rollback without starting backend engines or reading
application database settings. Default test configurations are unchanged.

## AOtomation Messaging Tests

Build and run the legacy MSTest assembly through the repo-owned wrapper:

```cmd
cmd /d /c tools\run_aotomation_messaging_tests.cmd
```

Pass a Visual Studio Test Platform filter directly to run a focused test first:

```cmd
cmd /d /c tools\run_aotomation_messaging_tests.cmd /TestCaseFilter:"FullyQualifiedName=SmokeLounge.AOtomation.Messaging.Tests.PlayfieldLifecycleTraceTests.SubwayThiefCombatContractPreservesLiveEnvelopeMovementAndDeathOrder"
```

The wrapper builds the test project with the repository's single-node MSBuild settings, locates `vstest.console.exe` through Visual Studio Installer's `vswhere.exe`, and then runs the generated .NET Framework 4.8 test assembly. Do not substitute `dotnet test` for this legacy project.

### Ordinary Enemy Level And Respawn Foundation

Run the deterministic shared-model, policy-resolution, scheduler, generation,
exception, exclusion, and population-boundary suite with:

```cmd
cmd /d /c tools\run_aotomation_messaging_tests.cmd /TestCaseFilter:"FullyQualifiedName~SmokeLounge.AOtomation.Messaging.Tests.WorldPopulationFoundationTests"
```

Then run the affected ordinary lifecycle tests with individual focused filters
before the established broader regression suites. Do not combine multiple
filters with an unescaped command-shell pipe.

Eligible PF127 ordinary rows inherit the documented 240-second private-project
policy unless explicit spawn/archetype or group data overrides it. Thief remains
60 seconds; Filth Flea and Bloodcreeper remain explicit 240-second policies.
Future live respawn captures identify exceptions or disputed timing; they are
not required once per ordinary enemy to re-prove the project default. Named,
boss, scripted, summon, pet, temporary-add, vendor, static, container, and
quest-owned content must stay with their explicit owners and cannot inherit the
ordinary policy.

### Historical retired-ZoneEngine chase validation

This subsection documents retained Legacy fixture coverage. It does not define
an active `ZoneEngine_New` runtime owner and is not a current-engine test
requirement.

Run the focused shared/PF127 navigation suite first:

```cmd
cmd /d /c tools\run_aotomation_messaging_tests.cmd /TestCaseFilter:"FullyQualifiedName~SmokeLounge.AOtomation.Messaging.Tests.NpcChaseNavigationTests"
```

The historical owner was `ZoneEngine.Core.Navigation`. PF127 was the first enabled provider and Vergil was its representative end-to-end case; no capture launcher or client injection was part of this deterministic validation. This retained procedure does not authorize adding Legacy providers or changing `ZoneEngine_New`.

## Database

- Use only `cellao_codex_clean`; this is the active legacy database name retained for local compatibility.
- Keep `AORebirth\Config\Config.xml` free of real credentials. Its checked-in connection string is a non-secret placeholder.
- Supply the local MySQL connection string to each engine with the `AO_REBIRTH_MYSQL_CONNECTION` environment variable. The environment value overrides only `MysqlConnection` after normal XML deserialization.
- The override must exist before the CMD process begins because configuration
  and connector state are cached per engine process.
- Run `cmd /d /c preflight-database.cmd` before startup. Exit codes are `10`
  missing override, `11` invalid format, `12` network failure, `13`
  authentication failure, `14` wrong database, `15` missing schema, `16` read
  failure, `17` online characters present, and `18` internal contract failure.
- Run `cmd /d /c Tools\scan_secrets.cmd` before committing configuration or workflow changes. It reports locations, never captured values.
- Do not change schemas without explicit approval.
- Do not wipe or mass-edit data without explicit approval.
- Treat checked-in SQL and runtime DB changes as separate surfaces.

## Captures

- Use AOSharp capture tooling for live packet/data truth.
- Codex runs tools, builds, servers, and captures.
- Mike performs live client playtests.
- Do not ask Mike to run commands inside the game when Codex can run external tooling.
- Do not run PowerShell or `.ps1` live capture wrappers from Codex; use `cmd.exe` or Git Bash workflows.
- Never launch the AO game/client automatically unless Mike explicitly instructs it in the current task.
- Live game testing is manual by Mike. Codex may build, validate, inspect files, or prepare capture tools only within the documented workflow.

### AOSharp Live Capture Startup

Approved startup command:

```cmd
cmd /d /c tools-temp\start-aosharp-live-capture.cmd --title "<AO window title>"
```

Alternative when Mike provides the client process id:

```cmd
cmd /d /c tools-temp\start-aosharp-live-capture.cmd --pid <ao-client-pid>
```

For a one-enemy ten-corpse loot sample, Codex arms validation through the same approved launcher; Mike does not type an in-game capture command:

```cmd
cmd /d /c tools-temp\start-aosharp-live-capture.cmd --title "<AO window title>" --loot-10
```

This wrapper is the only approved Codex startup command for AOSharp live capture. It starts the existing AOSharp injector against an already-running AO client and reports only the exact injector command, success or failure, capture output path, and failure log path. It does not launch the AO game/client. Before target selection it runs a fail-closed capture-safe contract check against the deployed injector and Bootstrap pair. A stale or unsafe binary cannot proceed to injection.

New captures are stored in the repository-level `Captures` folder. The live AO playfield name and resource ID lead each human-readable session folder, while the final compact timestamp remains the unique analyzer-facing capture ID. Example: `Captures\ICC Shuttleport [PF 4582] - 20260818-143201`. The launcher writes the absolute capture root contract before injection. Direct plugin loads without that contract retain the legacy plugin-local `captures` fallback.

Build the capture plugin after capture-tool source changes with:

```cmd
cmd /d /c MSBuild.exe tools-temp\AOSharpLiveCapture\AOSharpLiveCapture.csproj /t:Build /p:Configuration=Debug /m:1 /nr:false /v:minimal
```

For Mike's multi-plugin legacy AOSharp runtime, build the dedicated x86
compatibility plugin directly against that installation's existing
`AOSharp.Core.dll` and `AOSharp.Common.dll`:

```cmd
set MIKE_AOSHARP_RUNTIME=<exact legacy AOSharp runtime directory>
cmd /d /c MSBuild.exe tools-temp\AOSharpLiveCapture\AOSharpLiveCapture.Mike2022.csproj /t:Build /p:Configuration=Release /m:1 /nr:false /v:minimal
```

For the separate manual NPC Inspect plugin, use the build and offline test
commands in [NPC Inspect Probe](../../Tools/aosharp_npc_inspect/README.md#rebuild-and-checks-no-client-execution).
Its package is `.local/npc-inspect-probe/package/NpcInspectProbe.dll`.
It targets the same installed runtime without replacing AOSharp assemblies;
native Inspect and in-game behavior still require Mike's manual validation.

For Mike2022 spawn-stat health changes, keep the same `MIKE_AOSHARP_RUNTIME`
setting and run the offline CSV export regression:

```cmd
cmd /d /c MSBuild.exe tools-temp\AOSharpLiveCapture\Tests\Mike2022HealthExportTests.csproj /t:Build /p:Configuration=Release /m:1 /nr:false /v:minimal
cmd /d /c tools-temp\AOSharpLiveCapture\Tests\bin\Release\Mike2022HealthExportTests.exe
cmd /d /c python tools-temp\AOSharpLiveCapture\validate_mike2022_projection_guards.py
```

The test invokes the compiled CSV writer without starting the plugin or client.
Stat 1 (`Life`) is the full health pool; stat 27 (`Health`) is the pool minus
health damage, clamped to zero.

Load `AOSharpLiveCapture.Mike2022.dll` in the same assembly selection as the
other plugins. Do not also load `AOSharpLiveCapture.dll`. The compatibility
plugin registers `/aocap start|stop|status|flush|mark|snapshot` plus
`/aocap auto on|off|status`. It loads idle so it can coexist with other plugins
without creating capture folders until requested. `/aocap start` begins a manual,
crash-recoverable session and disables automatic continuation. `/aocap stop`
drains and finalizes the current folder, writes `capture-validation.json`, and
stays stopped. Every evidence row is auto-flushed and an atomic checkpoint is
written every two seconds. `/aocap auto on` is the explicit opt-in for immediate
continuous capture and playfield-change rotation; `/aocap auto off` leaves the
current session running until `/aocap stop`.

The plugin retains the complete inbound and outbound raw stream in
`packets.hex.log` and `raw-packets.csv`. It directly projects raw
`FollowTarget`, `SetPos`, `StopMovingCmd`, and `CharDCMove` packets into
`movement-packets.csv`, raw `SimpleCharFullUpdate` packets into
`scfu-appearance.csv`, current AOSharp dynels plus exact raw entity/corpse
evidence into `world-snapshot.csv`, and decoded spawn/death plus live observations
into `enemy-state.csv`. The fourteen stat fields carried by each NPC SCFU are
normalized into `enemy-stat-snapshots.csv` with `transmitted` presence. Every
additional actual entry exposed by an NPC's AOSharp `Stats` collection is written
to the same file with `runtime-entry` presence
and source provenance. When that legacy collection is unavailable, the plugin
enumerates the installed runtime's `GetStat` enum once per NPC and records every
result as `runtime-query`. A zero in such a row is an AOSharp API result, not proof
that the server transmitted the stat. `unavailable` is used only when neither
read path exists; an omitted stat is never silently converted to zero. Decoded network
`StatMessage` tuples are kept separately in `enemy-stat-updates.csv` with
`transmitted` presence, while decoded attack, hit, and miss messages are written
to `enemy-combat.csv` with source/target roles and all exposed packet fields.
The plugin also writes player position/stats/evades/armor/buffs/
weapons into `player-combat-context.csv`, and attack-boundary distance evidence
into `aggro-observations.csv`. Every live visibility sample also preserves the
entity heading quaternion and derived horizontal forward vector. Before an
attack boundary can update or turn the NPC, the plugin retains the immediately
preceding source/target sample; each aggro row includes that pre-aggro heading,
positions, distance, sample age, and relative approach angle alongside the
event-time heading. Unprovoked aggro without this pre-aggro heading correlation
validates incomplete. Capture start/end, manual marks/snapshots, and
opened-container updates write the main inventory plus every loaded open
backpack into `inventory-snapshots.csv`, including the complete slot and unique
identities, low/high template IDs, QL, name, charges, and container provenance.
For every outbound item-slot `GenericCmd Use`, `item-use-observations.csv`
resolves that exact slot before a consumable can be deleted, then correlates the
server acknowledgment and `DeleteItem` by complete identity. An unresolved item
use is retained explicitly and makes validation incomplete without changing raw
recapture policy. Items may be used normally from an open backpack; moving them
to the main inventory is not required. While a session is active, the compatibility
plugin samples the AOSharp live dynel set every 500 milliseconds and writes
baseline, appeared, and disappeared observations with player/entity position
brackets and distances to `visibility-observations.csv`. For every non-local
character in the installed runtime's `DynelManager.Characters` set, each complete
sample writes a `CLIENT_STATE` row containing the native-client
`SimpleChar.IsInLineOfSight` and `SimpleChar.IsInPlay` values. It also emits
`LOS_GAINED`, `LOS_LOST`, `INPLAY_GAINED`, or `INPLAY_LOST` when either value
changes. Raw Despawn rows preserve the packet identity without presenting stale
coordinates as current evidence. These are three separate evidence channels:
gamecode line-of-sight/in-play state, AOSharp dynel-set presence, and server
removal packets. AOSharp does not expose a per-dynel renderer/frustum visibility
property, so none of these rows alone proves that pixels were drawn.
Stop-time validation reports coverage for raw,
spawn identity, NPC runtime stats, decoded combat, enemy state, world/player
context, periodic presence, LOS/in-play state,
movement, combat start, NPC-to-player and unprovoked aggro, death/corpse, and
identity-linked loot. A projection gap with an intact raw stream remains an
offline-decode issue rather than an automatic recapture request. The packet log
uses the canonical format consumed by the repository decoders. The legacy 2022
runtime still lacks newer AOSharp APIs required by the remaining optional
in-process geometry projections; the repository analyzer remains responsible
for those projections.

Build the injector and its capture-safe Bootstrap only through:

```cmd
cmd /d /c tools-temp\build-aosharp-live-injector.cmd
```

Capture-safe injection installs one isolated chat-input hook only after acquiring the per-client duplicate-injection guard. It recognizes only `/aocap` and `/aosmoke`, passes every other command to the client unchanged, and does not use AOSharp's native 131-byte GUI rewrite or its `GetCommand` hook. The native `StdString` allocation is fixed at the required 24-byte layout and deterministically disposed after every typed line. AOSharpLiveCapture itself signals readiness only after initialization and both command registrations succeed; the injector fails on a bounded readiness timeout instead of reporting a half-loaded capture, and disconnect unloads an unready Bootstrap so a retry is not blocked. Comprehensive capture starts automatically, and Mike can control it directly in game with:

```text
/aocap start
/aocap stop
```

The remaining typed commands are `/aocap mark <text>`, `/aocap status`, `/aocap flush`, `/aocap snapshot`, `/aocap dynels [force]`, and `/aocap fight start|stop|auto on|auto off|status`. `/aosmoke` commands are also available. The external request wrapper remains an offline fallback and must not be used to launch the AO client:

```cmd
cmd /d /c tools-temp\control-aosharp-live-capture.cmd start
cmd /d /c tools-temp\control-aosharp-live-capture.cmd stop
cmd /d /c tools-temp\control-aosharp-live-capture.cmd mark "respawn-start"
cmd /d /c tools-temp\control-aosharp-live-capture.cmd flush
cmd /d /c tools-temp\control-aosharp-live-capture.cmd snapshot
```

The wrapper writes a same-directory temporary request and atomically moves it into place. It refuses to overwrite a pending or in-process request. The capture launcher clears stale control artifacts only immediately before a fresh injection.

The default capture always records the comprehensive raw packet superset in independently auto-flushed `packets.hex.log` and `raw-packets.csv`; it never narrows recording by focus, enemy type, marker, or validation mode. Either raw sink, or their complete union, is sufficient for offline recovery. It also directly decodes raw `SimpleCharFullUpdate` packets into reusable SCFU evidence and promotes NPC evidence into `enemy-full-updates.csv`, `enemy-state.csv`, `enemy-dossier.json`, `enemy-movement.csv`, `movement-packets.csv`, `enemy-combat.csv`, `enemy-stat-updates.csv`, `npc-lifecycle.csv`, `corpse-full-updates.csv`, `enemy-respawns.csv`, `inventory-updates.csv`, and `corpse-loot-observations.csv`. `enemy-state.csv` rows include source direction, packet sequence, message type, and evidence source. Loot reconstruction canonicalizes padded and unpadded numeric corpse identities before joining inventory, transfer, lifecycle, and generation evidence. External markers such as `control-aosharp-live-capture.cmd mark "respawn-start"` and launcher modes such as `--loot-10` only label the session or add acceptance requirements; they must never filter, suppress, or narrow captured evidence. A marked respawn capture validates incomplete unless the required respawn is correlated. A `--loot-10` capture validates incomplete if fewer than ten initial corpse snapshots or more than one enemy type is present, while still recording the same comprehensive superset. Final capture validation must report incomplete when corpse presence or inventory was observed without a successfully decoded identity-linked `CorpseFullUpdate`.

If either raw sink contains the raw packet but a decoder, identity join, or promoted export fails, the gameplay capture remains intact. Treat an incomplete projection as an offline-reconstruction task whenever `recaptureRequired=false`, including when `processingAllowed=false` or `offlineDecodeRequired=true`; repair and rerun the offline decoder instead of asking Mike to repeat gameplay. Recapture only when the raw evidence itself is missing or incomplete, including an undrained teardown boundary.

For the current Subway loot boundary, no new capture is requested. If later sampling is approved, the remaining corpus-wide minimum is eight strict complete Bloodcreeper loot outcomes and three strict complete Disobedient Bot loot outcomes. Open every corpse, retain every item transfer and complete empty inventory, and keep the capture loot-only: do not repeat combat, geometry, LOS, navigation, chase, leash, or respawn evidence. A session-local `--loot-10` target exceeds these corpus-wide minimums unless a separately bounded target requires it.

Existing capture folders can be retro-decoded without repeating gameplay:

```cmd
cmd /d /c MSBuild.exe tools-temp\AOSharpCaptureAnalyzer\AOSharpCaptureAnalyzer.csproj /t:Build /p:Configuration=Debug /m:1 /nr:false /v:minimal
cmd /d /c tools-temp\AOSharpCaptureAnalyzer\bin\Debug\AOSharpCaptureAnalyzer.exe --self-test
cmd /d /c python tools-temp\AOSharpLiveCapture\decode_npc_lifecycle_capture.py --self-test
cmd /d /c tools-temp\AOSharpCaptureAnalyzer\bin\Debug\AOSharpCaptureAnalyzer.exe "<capture-folder>"
cmd /d /c tools-temp\AOSharpCaptureAnalyzer\bin\Debug\AOSharpCaptureAnalyzer.exe --decode-loot "<capture-folder>"
cmd /d /c python tools-temp\AOSharpLiveCapture\decode_npc_lifecycle_capture.py <capture-folder>
cmd /d /c python tools-temp\AOSharpLiveCapture\decode_movement_capture.py <capture-folder>
```

Run the analyzer first to recover direct SCFU evidence from raw packets, run
`--decode-loot` to recover raw inventory snapshots and item transfers, then run
the lifecycle decoder to rebuild correlated NPC lifecycle and corpse-loot outputs.
Run the movement decoder when movement, idle paths, chase, or range evidence is
needed. It reconciles the packet log and `raw-packets.csv`, so Mike captures whose
packet log uses the alternate line format still retain their movement evidence.
The analyzer also writes `scfu-acg-correlation.csv` by joining NPC SCFUs to the
integrity-validated official placement corpus only when captured and official X/Z
are identical IEEE-754 float32 values. A unique record exposes its four-character
`CanonicalAcgHashText` and exact official record provenance. Duplicate records may
expose only a common hash; different-hash collisions and non-exact coordinates
remain unresolved. Names, `MonsterData`, and proximity are never used as the join.
These statuses describe the analyzer's exact-coordinate join. For authoring a
spawn binding, follow the [capture-backed NPC spawn workflow](../../AGENTS.md#capture-backed-npc-spawn-authoring)
and evaluate position and time alongside corroborating NPC and lifecycle evidence.

For mission-terminal and mission-lifecycle **analyze and implement**, **ALWAYS**
use the dedicated x86 mission analyzer:

`tools-temp\AOSharpMissionCaptureAnalyzer\bin\Debug\AOSharpMissionCaptureAnalyzer.exe`

Do not substitute ad-hoc Python/log greps, the geometry `AOSharpCaptureAnalyzer`,
or the legacy server mission decoder as the first analysis step. When Mike hands
a mission capture folder, run this analyzer immediately, then ground implementation
in `mission-flow.replay.log` (and errors log if non-empty).

It shares the live plugin's `MissionFlowCapture` extractor and the current AOSharp
serializer, preserving the 64-bit geometry analyzer's existing architecture:

```cmd
cmd /d /c MSBuild.exe tools-temp\AOSharpMissionCaptureAnalyzer\AOSharpMissionCaptureAnalyzer.csproj /t:Build /p:Configuration=Debug /m:1 /nr:false /v:minimal
cmd /d /c tools-temp\AOSharpMissionCaptureAnalyzer\bin\Debug\AOSharpMissionCaptureAnalyzer.exe --self-test
cmd /d /c tools-temp\AOSharpMissionCaptureAnalyzer\bin\Debug\AOSharpMissionCaptureAnalyzer.exe "<capture-folder>"
```

The analyzer writes `mission-flow.replay.log` and
`mission-flow.replay.errors.log` into the capture folder. A successful replay
has zero errors and retains the raw global ordinal, raw directional sequence,
captured timestamp, direction, and mission identities on every promoted
mission-flow row.

After adding a finalized capture to the Subway enemy combat-contract input list,
regenerate the versioned evidence contract through the repository wrapper:

```cmd
cmd /d /c tools\generate_subway_enemy_combat_contracts.cmd
```

Before running the wrapper, do not run `rg`, `dir`, `tasklist`, recursive searches, process sweeps, source inspection, build-folder enumeration, or old-log scraping to rediscover how capture startup works. Use the wrapper directly.

Do not inspect AOSharp capture source code, search for command names, enumerate build folders, or read old capture logs unless the wrapper fails or Mike explicitly asks for investigation.

If the wrapper fails, run at most one targeted failure-log inspection command, summarize the smallest relevant failure, identify the likely broken doc, wrapper, missing build output, or runtime prerequisite, then stop unless Mike asked for repair. The approved targeted failure check is:

```cmd
cmd /d /c findstr /C:"ERROR:" tools-temp\AOSharpLiveInjector\bin\Debug\AOSharpLiveInjector-start.log
```

## Live Client Behavior Bugs

For AORebirth bugs involving current AO client behavior, packet flow, UI actions, item movement, inventory, bank, backpacks, shops, trade, missions, NPC interactions, pets, combat actions, or other client/server behavior:

- Treat the live AO client as the authoritative protocol source.
- Treat legacy server code as a partially-correct reference, not proof.
- Do not rely on static audit alone when packet behavior is involved.
- Start with live capture or existing capture review whenever feasible.
- User should only perform in-game actions; Codex must inspect logs/captures itself.
- If capture is not possible, explicitly say so and explain the fallback evidence.
- Repairs must be based on confirmed live packet/message behavior when available.

## Capture-Derived Content

These rules apply to NPC, mob, statel, static dynel, vendor, quest, item, and playfield reconstruction.

For official NPC placement hashes, the [capture-backed spawn authoring workflow](../../AGENTS.md#capture-backed-npc-spawn-authoring)
governs the placement-to-template assignment. The captured identity remains
the key for evidence about the observed NPC. Record a supported assignment in
canonical GameData even when the retail mapping is unavailable.

- Identity first. The captured AO identity is the primary key.
- Do not choose or replace an object based only on display name, item name, screenshot appearance, nearby objects, spatial proximity, visual similarity, assumed mesh, or guessed relationship.
- Search the complete relevant capture set for the exact identity before declaring evidence missing. Include `events.log`, `packets.hex.log`, `system-messages.log`, `npc-interactions.log`, `inventory-updates.csv`, `enemy-state.csv`, `enemy-state.json`, `vendor-full-updates.csv`, `shop-updates.csv`, and decoded full-update outputs.
- Separate interaction evidence from definition evidence. `GenericCmd Action=Use -> Terminal:56D9B4AF` proves only that the identity was used; template, mesh, name, position, rotation, stat blob, and event configuration require a full-update packet or another source tied to the same identity.
- Use the evidence hierarchy from `docs/project/KNOWN_DECISIONS.md`: exact identity-linked full-update, exact identity-linked stat/update, exact identity-linked interaction, decoded logs, extracted analysis, screenshots, then names/proximity/nearby objects.
- For an individual captured object, require explicit capture evidence before
  copying template, mesh, stat blob, position, rotation, or events from a nearby
  identity.
- Do not test alternate templates or mesh overrides because the current object looks wrong. Stop, search all captures for the exact identity, locate full-update/stat evidence, and rebuild from that evidence.
- Keep evidence extraction, data creation, visual smoke, use/interact routing, objective progression, mission completion, and rewards as separate tasks.
- For reconstruction of an individual captured object, fail closed when exact
  identity evidence or required full-update fields are missing, conflicting,
  unknown, or only supported by name or appearance. For a spawn placement
  assignment, apply the evidence standard in the spawn authoring workflow above.

Before editing SQL or runtime data, state:

- exact captured identity;
- capture folders searched;
- full-update evidence found;
- fields that are confirmed;
- fields that remain unresolved;
- files and rows that will change.

Also provide this evidence table before any SQL or game-data edit:

| Field | Proposed value | Exact identity | Capture folder | Packet/log source | Confidence |
| --- | --- | --- | --- | --- | --- |

Local SQL/data patches must include exact rows affected, pre-apply verification query, apply command, post-apply verification query, rollback query, and confirmation that no unrelated rows changed.

## Evidence

Historical capture-era research scripts, retired Legacy projects and external
extraction paths are not prerequisites for normal development, engine builds,
private GameData selection or Linux delivery. Current runtime inputs resolve
from the selected GameData tree. Retained offline research workflows run only
when separately requested; their historical references do not restore authority.

Use this source order:

1. Official live capture.
2. Private-server capture as shape/reference evidence.
3. AO stripdown source/contracts.
4. Local code facts.

Do not patch packet-sensitive behavior from visual symptoms alone.

## Capture Evidence Fixtures

Tracked capture fixtures are derived evidence packages under
`docs/reference/captures`. They intentionally do not vendor the ignored raw
capture folders.

Validate the tracked fixture set before using it as the basis for a gameplay
change:

```cmd
cmd /d /c tools\validate_capture_evidence_fixtures.cmd
```

This is a Windows-lane gate. After it passes, the same tracked fixture files can
be reconciled into the Linux branch before any gameplay code is promoted.

### Raw capture retention authority

`docs/evidence/aosharp_capture_retention.csv` is the tracked source of truth for
whether accepted AOSharp raw evidence must be retained. Its synchronized report
is `docs/generated/aosharp_capture_retention.md`.

Normal inventory regeneration appends every newly accepted capture as
`retain/unreviewed`; it preserves reviewed records and fills a previously blank
digest only when the accepted inventory proves that identity. An identity or
digest mismatch fails closed. A local capture that is absent from the accepted
inventory or retention report is still retained by default.

Only `discard_approved` is discard authority. It requires an evidence digest,
complete analysis and evidence coverage, tracked `used_by` paths, an immutable
raw archive path plus SHA-256 or complete tracked derived artifacts, and an
approval name, date, and reason. Repository references, generated inventory
rows, implementation references, or fixture existence alone are not discard
authority.

Regenerate and validate with:

```cmd
cmd /d /c python Tools\inventory_aosharp_captures.py
cmd /d /c python Tools\inventory_aosharp_captures.py --validate-current
```

The generator has no prune or delete operation. Raw-folder removal is never an
inventory side effect and must not be automated from inferred usage.

## Windows/Linux server repair parity

Server repairs are Windows-authoritative first and Linux-deployed second.

Required workflow for every server repair or gameplay/runtime source change:

1. Land the repair in Windows `master` as committed source.
2. Deploy Linux server binaries only from an exact committed Windows `master`
   SHA.
3. Record the deployed Linux release name and exact source SHA in repository
   evidence or project-state documentation.
4. Before using live Linux behavior as evidence for a repair, compare the exact
   Windows source under investigation with the active Linux release source SHA.
5. Claim live acceptance only for the installed release. Each new release
   requires fresh intake, applicable validated evidence and owner authorization.
   Preserve the authorized selection when upstream changes are pending.

Client-patch-only and docs-only commits after a deployed server SHA do not
require a Linux server redeploy, but they must be explicitly identified as
non-server changes before declaring Windows/Linux server parity.

## SHA-gated Windows/Linux synchronization

AORebirth has one authoritative source history. Windows remains the development
platform. Public `master` is the integrated source authority. Linux consumes
selected authoritative revisions from controlled build workspaces.

For Windows integration evidence after a commit is on the intended integration
line, run:

```cmd
cmd /d /c Tools\accept_windows_source.cmd --expected-sha <sha>
```

Add `--mandatory-gate` only when the full mandatory integration gate is required
for that acceptance event. The wrapper fails closed on a source SHA mismatch,
tracked-source dirt, `git diff --check`, build failure, or mandatory-gate
failure. It writes non-secret evidence under ignored `build-verify`.
The wrapper also validates raw-independent accepted generated-combat integrity
with `--check`; it must not call the strict historical `--validate-current` gate.

Production build, packaging, target-platform acceptance and deployment commands
are maintained in the owning private Linux repository. They consume the selected
owner-authorized public-master SHA and validated canonical GameData. The private
derived commit may include explicit Linux build/packaging/service adaptations;
it is recorded separately from the public base SHA and must retain
`PUBLIC_RUNTIME_DIFFS=0`. Do not merge private Linux history or infrastructure
into public Git. Server-specific configuration remains private and external.
NewEngine content architecture validation replaces the historical official
placement allowlist; Legacy/offline evidence validation remains separate.
Public Windows validation verifies applicable Windows metadata and build/startup
contracts. Run suites within the authorized scope. The automated acceptance
route requires a separate record of owner authority and still verifies Linux
production compatibility before deployment. See
`docs/project/BUILD_ACCEPTANCE_BOUNDARY.md`.
