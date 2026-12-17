# AORebirth Development Authority

Status: Permanent project policy.

## Authority

AORebirth has one authoritative gameplay source tree and one authoritative codebase.
The official `subarumike/AORebirth` repository owns engine source and runtime
GameData. Commit gameplay corrections to its root `GameData/` tree. Navigation
meshes use the tracked `GameData.Packed/` archives and index described in the
[playfield guide](PLAYFIELD_PACKAGE_SUPPLY.md). The private content-dump
repository is limited to research and extraction. Bring reviewed results into
the official repository before using them as runtime content.

Public GitHub `master` is the release authority. The private Linux
checkout owns the derived Linux source/build/package and required Linux-only
adaptations, infrastructure and deployment tooling. It records the exact accepted
public source SHA without becoming an independent product implementation.
Windows is the development/integration platform; public GitHub master is the
only product/runtime source of truth. The local checkout never becomes an
independent product authority. Linux is the production deployment platform.

There is no separate Linux implementation and no separate Windows
implementation. Linux hosts builds produced from the same AORebirth source tree;
it must never diverge into an independent implementation.

This policy governs future AI agents, developers, contributors, validation, and
production promotion. It complements the system description in
`docs/project/ARCHITECTURE.md` and the approved commands in
`docs/ai/WORKFLOW.md`.

The permanent [build/release contract](BUILD_RELEASE_CONTRACT.md) defines the
mandatory source/content checks, manual or automated acceptance, explicit owner
release authorization, frozen inputs, a local production Linux builder and an
identical canonical/Linux/live GameData manifest. Verify selected inputs under
the contract before each release and record the fetched public tip separately.
For new releases, the compatibility field `CONTENT_DUMP_SHA` equals the
selected `PUBLIC_MASTER_SHA`. Earlier receipts retain their original identities.
Exact private infrastructure and tooling bindings remain in private governance.

PATCH MODE is the default under that contract. Scope compilation, publication,
validation and transfer to the changed inputs and their impacted dependency
closure; retain verified unchanged artifacts with their original provenance and
the required current derived receipt. FULL RELEASE MODE is limited to the
contract's explicit conditions, not a routine response to a small patch or an
unrelated inherited failure. The complete GameData manifest is a logical result
of the verified checkpoint and accepted delta, including removals; completeness
does not require copying or transferring the whole tree again. These scope and
reuse rules preserve fresh source/content intake, verified acceptance, frozen
inputs, local Linux publication and explicit deployment authority.

## Checkout ownership and deployment-tooling access

<!-- deployment-tooling-access:start -->
Normal source work stays in its owning checkout: PUBLIC_PRODUCT_CHECKOUT owns
Windows/public product source; PRIVATE_LINUX_CHECKOUT owns the private derived
Linux source, build and package; APPROVED_DEPLOYMENT_TOOLING_ROOT supplies only
the established production deployment tooling. Exact private role bindings stay
in private governance, never in public commits.

Never silently edit product/runtime source in another checkout. The deployment
tooling checkout is not product authority. Linux adaptations, infrastructure,
history, configuration, credentials and operational records remain private.

Explicit deployment authorization itself is sufficient authorization to use
APPROVED_DEPLOYMENT_TOOLING_ROOT; no additional checkout-root waiver is required.
It permits reading the launcher and required supporting deployment scripts and
manifests, executing the approved deployment workflow, and using the existing
production SSH target and credentials already authorized for that deployment.
Do not ask again for a tooling-checkout waiver or an already-authorized connection.

This read/execute exception is limited to the approved tooling directory and
required supporting files that resolve within it. It grants no access through
parent traversal, sibling directories or symlink escapes. It does not permit
product/runtime edits, product rebuilds, unrelated file changes, or treating the
tooling checkout as product authority. Tooling edits require their own task
authorization. Existing workflow approval and private publication rules remain
in force; this exception does not revive retired deployment workflows.

Without explicit deployment authorization, this exception grants no deployment
tooling access or production connection use. Build/package approval, historical
deployment approval and mere possession of credentials are insufficient. A
current instruction not to deploy takes precedence. Separately authorized
governance/tooling maintenance does not authorize a deployment.

The following access contract governs only this deployment exception:

| Action | EXPLICIT_DEPLOYMENT_AUTHORIZATION | NO_DEPLOYMENT_AUTHORIZATION |
| --- | --- | --- |
| READ_LAUNCHER | ALLOW | DENY |
| READ_REQUIRED_SUPPORTING_DEPLOYMENT_FILES | ALLOW | DENY |
| EXECUTE_APPROVED_DEPLOYMENT_WORKFLOW | ALLOW | DENY |
| USE_EXISTING_AUTHORIZED_PRODUCTION_SSH | ALLOW | DENY |
| READ_OUTSIDE_APPROVED_TOOLING_ROOT | DENY | DENY |
| EDIT_PRODUCT_RUNTIME_SOURCE_IN_TOOLING_CHECKOUT | DENY | DENY |
| REBUILD_PRODUCT_SOURCE_IN_TOOLING_CHECKOUT | DENY | DENY |
| MODIFY_UNRELATED_FILES_IN_TOOLING_CHECKOUT | DENY | DENY |
| EDIT_DEPLOYMENT_TOOLING_WITHOUT_SEPARATE_TASK_AUTHORIZATION | DENY | DENY |
| TREAT_TOOLING_CHECKOUT_AS_PRODUCT_AUTHORITY | DENY | DENY |
| PUBLISH_PRIVATE_LINUX_MATERIAL_PUBLICLY | DENY | DENY |
<!-- deployment-tooling-access:end -->

Validate this governance contract with
Tools/tests/test_deployment_tooling_governance.py; it reads policy only and never
executes deployment tooling or contacts production.

## Windows authority

All development work originates on Windows, including:

- architecture and design;
- programming and debugging;
- unit and integration testing;
- regression verification;
- acceptance testing;
- approval of work for deployment.

All feature work originates in public master through Windows development. For
governed Windows release builds, use freshly fetched master or the exact
approved ancestor verified by the ZoneEngine-only patch selection contract.
Use the complete GameData from that revision. The ZoneEngine-only runtime
patch path requires unchanged GameData. For manual acceptance, stop at
Windows readiness for Mike's in-game test. For automated acceptance, bind
successful validation and explicit owner release authorization to the same
revision and manifest. Record the actual manual-test status in either case.

## Linux role

Linux exists to:

- host production services;
- execute validated builds;
- run production infrastructure;
- perform deployment verification;
- perform platform-compatibility validation.

Linux is not the primary development or implementation environment. Linux
verification is an additional production gate, not a replacement for Windows
development, testing, or acceptance.

Linux-specific work must remain limited to operating-system concerns such as
deployment, hosting, packaging, service management, monitoring, permissions,
filesystem layout, and platform integration. It must not create Linux-only core
behavior.

## Listener exposure

Behavior belongs to source. Reachability belongs to explicit deployment
configuration.

LoginEngine and ZoneEngine_New use the governed `AO_REBIRTH_BIND_MODE`
configuration owner for client listener exposure. Accepted values are
`Loopback` and `Public`. An absent setting selects `Loopback`, which binds
`127.0.0.1`; `Public` binds `0.0.0.0`. Invalid or whitespace-only values fail
startup. Linux does not automatically mean public exposure, and Windows does
not automatically mean loopback beyond the same default policy. Validation
environments must remain loopback unless a focused test explicitly selects
`Public`.

When LoginEngine runs in `Loopback` mode, its advertised `ZoneIP` must remain a
loopback address. When LoginEngine runs in `Public` mode, `ZoneIP` must be a
concrete non-loopback address so the official client receives a usable
ZoneEngine_New handoff target. `0.0.0.0` is a listener bind address, not an
advertised client destination.

Public mode changes listener reachability only. It does not authorize packet,
gameplay, authentication, database schema, or database exposure changes. MySQL,
ISCom, validation, debug, and management listeners remain private unless a
separate audited policy explicitly changes them.

## Authoritative workflow

```text
Fetch public master and record its tip
        |
Verify the selected public revision and prepare its complete GameData
        |
Validate affected inputs or verify reusable evidence and the complete GameData manifest
        |
Bind manual or automated validation and explicit owner authorization
        |
Freeze PUBLIC_MASTER_SHA, matching CONTENT_DUMP_SHA and canonical GameData manifest
        |
Private local Linux build when required and delta package with verified reuse
        |
Linux/package validation and equality with the canonical manifest
        |
Scope-verified authorized deployment of the complete accepted result
        |
Verify live GameData against the accepted canonical manifest
```

Every production deployment requires validated authoritative source, the
complete canonical GameData and explicit owner authorization. Run test suites
within the scope authorized under `AGENTS.md`. Treat Linux deployment
verification as an independent requirement.

## High-concurrency source synchronization

AORebirth uses one authoritative product history for Windows and Linux. Private
Linux adaptation history remains in its owning repository. Developers may work on
many short-lived branches, but Linux synchronization consumes integrated
`master` commits, not developer workspaces and not copied directories.

The required source identity chain is:

```text
developer branch
        |
        v
Windows validation and review
        |
        v
master integration commit
        |
        v
exact source SHA
        |
        v
Manual or automated validation and owner release authorization
        |
        v
frozen public revision and complete GameData manifest
        |
        v
controlled Linux build workspace
        |
        v
Linux acceptance artifact
        |
        v
SHA-gated deployment
```

The invariant for the public product source recorded by a cross-platform
acceptance event is:

```text
ACCEPTED_PUBLIC_MASTER_SHA == LINUX_PUBLIC_SOURCE_SHA == PACKAGE_PUBLIC_SOURCE_SHA
PUBLIC_MASTER_SHA == CONTENT_DUMP_SHA
accepted canonical GameData manifest == LINUX_GAMEDATA_MANIFEST == LIVE_GAMEDATA_MANIFEST
```

For a release, record the authoritative public source SHA separately from the
derived private Linux source and package SHAs. Runtime source must match that
accepted public source, with only documented Linux build/platform adaptations.
Build/package and running-engine receipts must identify the exact accepted
inputs and distinguish newly executed builds from verified unchanged-artifact
reuse. A derived receipt binds retained output to the current accepted input
closure; it must not relabel an old build or validation as newly executed.
Keep server secrets and active host configuration private; product/runtime
repairs go through public master first. The tooling checkout supplies operational
files only and never changes the accepted product source authority.

Linux acceptance workspaces may perform destructive checkout cleanup only when
they are explicitly controlled build workspaces. Normal Windows developer
worktrees must never be reset or cleaned by synchronization tooling.

Production Linux source mutation is forbidden. Production consumes an accepted
artifact with provenance and an exact source SHA; it is not a development
workstation and must not become the authority for source edits.

Generated source remains governed by its explicit ownership model. Committed
generated artifacts are accepted as source only after their repository-owned
generator and validation workflow has produced the checked-in output. Linux
consumes those committed generated files from the exact Git SHA. Generated
artifacts that are intentionally produced during a build must be deterministic
from tracked inputs and must be covered by the relevant build provenance.

If Linux exposes a platform-specific defect, the repair path is:

```text
Linux finding
        |
        v
normal Windows source repair
        |
        v
Windows validation
        |
        v
master integration commit
        |
        v
Linux consumes new exact SHA
```

Direct source edits on Linux followed by later copy-back are not an accepted
synchronization model.

## Permanent rules

1. Windows is the authoritative development platform.
2. Linux is the production deployment target.
3. All feature work begins on Windows.
4. A bug discovered on Linux must be corrected in the Windows source tree first,
   unless evidence proves it is exclusively a Linux deployment or hosting issue.
5. Linux must never become the primary implementation environment.
6. Authentication logic must remain functionally identical across platforms.
7. Gameplay behavior must remain functionally identical across platforms.
8. Packet behavior must remain functionally identical across platforms.
9. Database behavior must remain functionally identical across platforms unless
   a proven platform-specific infrastructure requirement applies.
10. Linux-specific source changes are restricted to deployment, hosting,
    packaging, service management, monitoring, permissions, filesystem layout,
    and other operating-system boundaries.
11. The production Linux server must never diverge into an independent
    implementation.
12. Every production deployment requires validated authoritative source and
    canonical GameData, plus explicit owner authorization.
13. Use manual in-game acceptance or successful automated validation with
    explicit owner release authorization. Preserve the validation method and
    actual manual-test status.
14. Require Linux compatibility and readiness verification for either method.
15. Product/runtime source fixes required by a Linux deployment must originate
    in the authoritative Windows source tree. Private Linux build, packaging and
    infrastructure-only corrections stay in their owning private checkout.
16. AORebirth shall retain exactly one authoritative codebase.
17. Linux build and deployment tooling must use explicit source SHAs, not
    implicit moving branch tips.
18. Deployment must refuse new production artifacts whose accepted Linux
    provenance does not match the requested source SHA.
19. Destructive checkout/reset/clean operations are permitted only inside
    controlled Linux acceptance workspaces, never arbitrary developer
    worktrees.
20. Select runtime content and engine source from the same official revision.
    Validate all admitted files and restored meshes, including every approved
    addition, modification and removal.
21. Freeze the authorized revision and manifest. Record newer public tips as
    provenance. Reuse valid evidence only for verified equivalent inputs.
22. Build production binaries and packages through the configured private local
    Linux workflow. Use the production Linux architecture and runtime. Keep
    Linux and Windows output/cache roots separate. Production never compiles
    its binaries. Run the applicable local validation gates before merging.
23. Supply Linux with the validated canonical data and require the same
    complete deterministic manifest through canonical, Linux and live trees.
24. Deploy the complete accepted content delta, including removals; fail closed
    on missing authority, access, acceptance, provenance, content or manifest
    equality.

Platform-specific adapters are permitted only when required by the operating
system. They must implement the same shared contracts and preserve observable
authentication, gameplay, packet, and database semantics.

## Linux issue classification

When Linux verification fails, first classify the failure using evidence:

- A deployment-only issue may be corrected in Linux packaging, configuration,
  service management, permissions, monitoring, or filesystem layout.
- A compatibility defect requiring source code must be repaired in the
  authoritative Windows source tree, validated on Windows, rebuilt for Linux,
  and verified again on Linux.
- A behavior difference in authentication, gameplay, packets, or database
  semantics is a cross-platform defect, not an acceptable Linux variation.

Production hot-fixes must not create an untracked Linux-only source fork. Any
emergency deployment change must be represented in the authoritative source
tree and pass the normal gates before it becomes the maintained solution.

## Guidance for AI agents

All AI assistants working on AORebirth must follow this policy. They must:

- implement product/runtime changes in the authoritative Windows source tree;
- validate the affected inputs through approved workflows;
- verify the manual or automated acceptance method and owner release authority;
- promote only the authorized frozen source and canonical GameData;
- treat Linux checks as deployment and compatibility verification;
- keep platform-specific code narrow and contract-compatible;
- return product/runtime fixes to the Windows source tree first; keep permitted
  Linux infrastructure-only work in its owning private checkout.

AI assistants must not:

- create Linux-only implementations of core systems;
- treat Linux as the authoritative environment;
- introduce separate Windows and Linux behavior;
- bypass required validation or treat automated results as manual client tests;
- maintain production-only source edits outside the authoritative repository.

## Change control

This is a permanent project-governance policy. Changes to it must be deliberate,
documentation-only governance changes approved by the project owner. Runtime or
deployment work must not silently weaken, reinterpret, or bypass it.
