# Editable content acceptance

The exact public-master source commit supplies runtime content and Linux build
tools. `accept-linux-sha.sh` verifies that commit in an isolated workspace and
prepares the navigation meshes under `GameData/Playfields` using
`GameData.Packed/index.json` and its tracked archives.

The ZoneEngine offline check selects the checkout's `GameData` through
`AO_REBIRTH_GAMEDATA_PATH` with overrides disabled. The build inventory binds
the published Content and the complete runtime GameData to that source revision.
A second GameData tree in the ZoneEngine publish output fails validation.
The release builder rechecks the manifest before streaming GameData into its
standalone package. Package verification uses the enclosed copies and hashes.

Fresh zone builds contain only NewEngine. Historical recovery helpers, provenance
validation and the recovery unit remain for existing backups. They do not build
or publish the retired engine. Release format 3 uses editable content integrity;
historical format 2 retains its original placement validation.

Run the commands in `README.md`. Do not assemble private source, apply patches,
rewrite manifest source identities or create a separate Linux commit. Both platform
acceptances and the transactional deployment gates remain required.
