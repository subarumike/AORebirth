# Linux development and release scope

The official repository supplies all four engines, runtime GameData and packed
navigation meshes. Commit dependent gameplay code and content as one change.
Follow the [canonical import workflow](../docs/project/CANONICAL_GAMEDATA.md)
for reviewing generated candidates and preserving manual corrections.

## Local development

Use a case-sensitive Linux Git checkout, Bash, Python 3.11 or newer and the
.NET SDK selected by `LinuxBuild/global.json`. Keep the Linux build and intermediate
directories separate from Windows outputs. Run from the repository root.

```sh
python3 -B Tools/canonical_gamedata.py prepare
export AO_REBIRTH_GAMEDATA_PATH="$PWD/GameData"
unset AO_REBIRTH_GAMEDATA_OVERRIDE_PATH AO_REBIRTH_KNUBOT_PATH
bash LinuxBuild/build-linux.sh
```

The script checks the tracked source inventory, runs the backend guard, builds
the four engines and runs compatibility checks. Chat and Login import the same
source lists as Windows from `SharedBuild/source-inventory`. World and
ZoneEngine_New use their shared SDK projects directly. Keep source names and
directory casing exact. The inventory guard requires Git metadata.

For local startup, supply local configuration and credentials through the
process environment. Set `AO_REBIRTH_CONFIG_PATH` to the local configuration
file. Set `AO_REBIRTH_REQUIRED_SQL_TYPE=MySql`, `AO_REBIRTH_MYSQL_CONNECTION`
and the matching `AO_REBIRTH_EXPECTED_DATABASE` for the database-backed engines.
Keep these settings outside Git. Use `--validate-startup` with each engine to
check its offline startup path. A connected check also needs a prepared local
database and a running World service before Zone registration.

The development build selects `AORebirthLinuxDevelopment=true` for compilation.
It grants no publish permission or release acceptance. The offline packaging
tests run with `python3 -B LinuxBuild/deployment/production-release/tests/test-package-release.py`.
They exercise synthetic artifacts and a small tracked mesh fixture. They cannot
certify real deployment artifacts, service health or production readiness.

## Four-engine candidate

In a fresh Linux x86-64 checkout, run the following **before** a separate build.
Choose a new archive path outside the checkout. The command runs the development
build above and needs the same tools. It prepares missing meshes and checks any
existing ones against their committed hashes.

```sh
bash LinuxBuild/accept-linux-sha.sh --expected-sha "$(git rev-parse HEAD)" \
  --candidate-output "$PWD/../aorebirth-candidate.tar.gz"
```

The candidate path runs the Linux source identity, placement parity, content,
engine retirement and package regression checks. It verifies the checkout at
the SHA supplied by the caller. For public master verification, fetch and
compare the remote commit before running this offline check.

The archive includes framework-dependent Linux apphosts for Login, Chat, World
and Zone, their dependencies and default configuration, and the full runtime
GameData tree under Zone. The checker compares Login and Chat subsets with the
same tree, streams every archived payload through SHA-256 and checks paths and
modes. It extracts the binaries and runs offline startup checks for each engine
against the verified checkout data. It reports the canonical inventory digest
using the Windows release contract. Compare this digest directly with
`WINDOWS_GAMEDATA_MANIFEST` for the same revision.

The candidate requires the .NET 10 and ASP.NET Core runtimes. Its manifest
identifies it as a candidate without deployment authorization. The check
does not start services, open a database connection or grant acceptance.

## Source acceptance and deployment scope

Follow the [build and release contract](../docs/project/BUILD_RELEASE_CONTRACT.md)
for governed releases. The selected public master revision supplies both code
and content. Verify the full Windows, Linux and live manifests, including the
[restored meshes](../docs/project/PLAYFIELD_PACKAGE_SUPPLY.md). Preserve release
authorization, source provenance, service configuration and rollback material.

The public `run-native-content-acceptance.sh` script fetches GitHub master and
requires an exact commit match. It cannot validate an unpublished local branch.
The historical two-service transaction uses its own LoginEngine and
ZoneEngine_New manifest. It cannot promote a four-engine candidate.

Production builds and packaging use the governed local Linux builder. Keep
environment files, secrets, host settings and service overrides private.
Only deploy through the approved deployment workflow with explicit authorization.
