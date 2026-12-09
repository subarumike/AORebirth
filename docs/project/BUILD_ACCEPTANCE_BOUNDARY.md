# Build and acceptance boundary

Public master owns the shared gameplay source. Windows remains the development
platform and the private Linux repository owns the derived Linux build and
deployment tooling. Record the selected public revision, derived source,
operations tooling and package revisions separately.

SharedBuild contains Windows-required compatibility adapters, source inventories
and test fixtures. Windows validation can establish compiled metadata, source
completeness and durable-state behavior. Preserve the input identities and
measured results so equivalent releases can reuse valid evidence.

Release acceptance can use manual in-game validation or successful automated
validation with explicit owner authorization. The Linux build independently
verifies target-platform compatibility, package integrity, canonical content
and readiness. Production activation requires authority for the selected
release and uses the existing verification and rollback safeguards. Running
services are unchanged by repository maintenance.

Operational records, secrets and server-specific configuration remain external.
Historical source identities and prior releases are preserved for rollback.
No private application patch or assembled source commit may enter a release.
