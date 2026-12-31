@echo off
setlocal EnableExtensions DisableDelayedExpansion
pushd "%~dp0.." >nul
if errorlevel 1 exit /b 1

rem Capture writes create-only snapshots. Replay requires the original snapshots and a different testhost PID.
rem Keep the stage selector on both halves. Any capture failure or empty selection fails the stage.
if not "%~2"=="" goto :fail
set "SCOPE="
if /i "%~1"=="--missions-only" set "SCOPE=FullyQualifiedName~Mission&"
if not "%~1"=="" if not defined SCOPE goto :fail
set "SNAPSHOTS=%TEMP%\aorebirth-dungeon-%RANDOM%-%RANDOM%"
mkdir "%SNAPSHOTS%" || goto :fail
set "AO_REBIRTH_DUNGEON_REPLAY_SNAPSHOT_ROOT=%SNAPSHOTS%"
set "AO_REBIRTH_DUNGEON_DOOR_REPLAY_SNAPSHOT_ROOT=%SNAPSHOTS%"
set "AO_REBIRTH_DUNGEON_CHEST_LOCK_REPLAY_SNAPSHOT_ROOT=%SNAPSHOTS%"
set "AO_REBIRTH_DUNGEON_TRAP_REPLAY_SNAPSHOT_ROOT=%SNAPSHOTS%"
set "CAPTURE=TestCategory=MissionDungeonProcessReplayCapture|TestCategory=MissionDungeonDoorProcessCapture|TestCategory=MissionDungeonChestLockProcessCapture|TestCategory=MissionDungeonTrapProcessCapture|TestCategory=MissionPhase5GameDataCapture"
rem Derive the exact complement from the same list, including tests with no category.
set "REMAINING=%CAPTURE:|=&%"
set "REMAINING=%REMAINING:TestCategory=TestCategory!%"

dotnet test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj --configuration Debug --nologo --settings Tools\required-tests.runsettings --filter "%SCOPE%(%CAPTURE%)"
if errorlevel 1 goto :fail
dotnet test AORebirth\Server\ZoneEngine_New.Tests\ZoneEngine_New.Tests.csproj --configuration Debug --nologo --settings Tools\required-tests.runsettings --no-build --filter "%SCOPE%(%REMAINING%)"
if errorlevel 1 goto :fail
if defined SCOPE goto :passed

rem Offline packaged-content/configuration checks never connect to a database or bind a listener.
AORebirth\Built\Debug\ZoneEngine_New\ZoneEngine_New.exe --validate-startup
if errorlevel 1 goto :fail

:passed
echo [ZoneEngine_New Acceptance] PASS
popd >nul
exit /b 0

:fail
echo [ZoneEngine_New Acceptance] FAIL
popd >nul
exit /b 1
