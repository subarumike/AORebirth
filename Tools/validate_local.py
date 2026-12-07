"""Run the Windows source validation checks locally against an exact proposal."""

import argparse
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import re
import signal
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree as ET


GUARD = "Tools/NewEngineRuntimeContentGuard"
ZONE_TEST_PROJECT = "AORebirth/Server/ZoneEngine_New.Tests/ZoneEngine_New.Tests.csproj"
MISSION_DAO_PROJECT = "Tools/MissionDaoValidation/MissionDaoValidation.csproj"
CATALOG_FIXTURES = (
    "RuntimeCatalogTests.LegacyPvpTitlesResolveTheirTextCategoryAndAuthoredFallback",
    "GameDataContentProviderTests",
    "MissionModuleDispatchTests",
)
QUEST_SUCCESSOR_FIXTURES = ("AuthoredChain", "SuccessorEligibilityPreservesPersistedQuestCodes")
PYTHON_RUNTIME_ENV = {"AO_REBIRTH_PYTHON", "AO_REBIRTH_PYTHON_EXE", "AO_REBIRTH_PYTHON_DIAGNOSTIC_EMITTED"}


def git(root, *arguments):
    return subprocess.check_output(["git", *arguments], cwd=root, text=True, timeout=30).strip()


def exact_revision(value):
    if not re.fullmatch("[0-9a-fA-F]{40}", value) or value == "0" * 40:
        raise argparse.ArgumentTypeError("Supply a full Git commit SHA")
    return value.lower()


def verify_checkout(root, head):
    if Path(git(root, "rev-parse", "--show-toplevel")).resolve() != root:
        raise ValueError("Use the root of the proposal checkout")
    if git(root, "rev-parse", "HEAD") != head:
        raise ValueError("The proposal checkout does not match the selected head")
    if git(root, "status", "--porcelain", "--untracked-files=all"):
        raise ValueError("Use a clean committed proposal checkout")


def run(root, environment, label, command, timeout):
    print(f"LOCAL_VALIDATION_STEP={label} TIMEOUT_SECONDS={timeout}", flush=True)
    started = time.monotonic()
    with subprocess.Popen(command, cwd=root, env=environment,
                          start_new_session=os.name != "nt") as child:
        try:
            status = child.wait(timeout=timeout)
        except (subprocess.TimeoutExpired, KeyboardInterrupt):
            try:
                if child.poll() is None and os.name == "nt":
                    subprocess.run(["taskkill.exe", "/F", "/T", "/PID", str(child.pid)], check=False, timeout=15)
                elif child.poll() is None:
                    os.killpg(child.pid, signal.SIGKILL)
            finally:
                if child.poll() is None:
                    child.kill()
            raise
    if status:
        raise ValueError(f"{label} exited with code {status}")
    print(f"LOCAL_VALIDATION_STEP={label} RESULT=PASS SECONDS={time.monotonic() - started:.2f}", flush=True)


def verify_fixtures(receipt, required, *, by_class):
    tree = ET.parse(receipt)
    counters = tree.find(".//{*}Counters")
    results = tree.findall(".//{*}UnitTestResult")
    if (counters is None or not results or int(counters.get("executed", 0)) != len(results)
            or int(counters.get("passed", 0)) != len(results)
            or any(row.get("outcome") != "Passed" for row in results)):
        raise ValueError("Every selected fixture must execute and pass")
    methods = {}
    for definition in tree.findall(".//{*}UnitTest"):
        method = definition.find("{*}TestMethod")
        if method is not None:
            methods[definition.get("id")] = f"{method.get('className')}.{method.get('name')}"
    passed_methods = [methods.get(row.get("testId"), "") for row in results]
    for fixture in required:
        matched = any(fixture in method for method in passed_methods)
        if by_class and "." not in fixture:
            matched = any(method.rpartition(".")[0] == f"ZoneEngine_New.Tests.{fixture}"
                          for method in passed_methods)
        if not matched:
            raise ValueError(f"Required local test fixture did not execute and pass: {fixture}")


def focused_tests(scratch, step, configuration, fixtures, *, by_class=False):
    name = "focused-fixtures.trx"
    selectors = "|".join(f"FullyQualifiedName~{fixture}" for fixture in fixtures)
    step("focused-windows-fixtures", [
        "dotnet", "test", ZONE_TEST_PROJECT, "-m:1", f"-p:{configuration}=true", "--nologo",
        "--filter", selectors, "--results-directory", str(scratch), "--logger", f"trx;LogFileName={name}",
    ], 420)
    verify_fixtures(scratch / name, fixtures, by_class=by_class)


def validate_content_boundary(root, baseline, scratch, step):
    python = [sys.executable, "-B", "-X", "faulthandler"]
    step("architecture-guard-build",
         ["dotnet", "build", f"{GUARD}/NewEngineRuntimeContentGuard.csproj", "--configuration", "Release", "-m:1"],
         180)
    guard = ["dotnet", f"{GUARD}/bin/Release/net10.0/NewEngineRuntimeContentGuard.dll"]
    step("architecture-guard-self-test", [*guard, "--doa-self-test", str(root)], 180)
    step("proposed-runtime-architecture", [*guard, "--enforce", str(root), baseline], 390)
    tests = [*python, "-m", "unittest", "discover", "-s", "Tools/tests"]
    step("catalog-contract-tests", [*tests, "-p", "test_runtime_catalog_contract.py"], 120)
    step("catalog-admission-and-source-tests", [
        *tests, "-p", "test_windows_release_contract.py",
        "-k", "test_pvp_and_pork_catalog_admission", "-k", "test_authoritative_catalog_validation",
        "-k", "test_hash_bound_prior_checkpoint", "-k", "test_already_present_content",
        "-k", "test_content_source_worktree",
    ], 180)
    step("proposed-catalog-dependencies", [*python, "Tools/runtime_catalog_contract.py", "--base", baseline], 160)
    for policy in ("patch_mode", "deployment_tooling"):
        step(f"{policy}-governance", [*python, f"Tools/tests/test_{policy}_governance.py"], 30)
    focused_tests(scratch, step, "RuntimeCatalogFocusedTests", CATALOG_FIXTURES, by_class=True)


def validate_quest_successors(root, environment, scratch, step):
    fixture_source = (root / "Tools/MissionDaoValidation/Program.cs").read_text(encoding="utf-8-sig")
    image = re.search(r'private const string Image = "(mysql@sha256:[0-9a-f]{64})";', fixture_source)
    if not image or '"--quest-successor-only"' not in fixture_source:
        raise ValueError("The selected checkout does not implement the pinned disposable quest successor fixture")
    endpoint = environment.get("DOCKER_HOST")
    if environment.get("DOCKER_CONTEXT") or not endpoint:
        endpoint = subprocess.check_output(
            ["docker", "context", "inspect", "--format", "{{.Endpoints.docker.Host}}"],
            cwd=root, env=environment, text=True, timeout=20).strip()
    if not endpoint.startswith(("npipe:////./pipe/", "unix:///")):
        raise ValueError("The disposable quest successor fixture requires a local Docker endpoint")
    focused_tests(scratch, step, "MissionDestinationFocusedTests", QUEST_SUCCESSOR_FIXTURES)
    if subprocess.run(["docker", "image", "inspect", image[1]], cwd=root, env=environment,
                      stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=25).returncode:
        step("disposable-mysql-image", ["docker", "pull", image[1]], 600)
    environment["AO_REBIRTH_ALLOW_DISPOSABLE_MISSION_DAO_VALIDATION"] = "1"
    step("disposable-mysql-quest-successors", [
        "dotnet", "run", "--project", MISSION_DAO_PROJECT, "--configuration", "Release",
        "-p:IsolatedMissionSources=true", "-p:LangVersion=latest", "--", "--run-disposable",
        "--quest-successor-only",
    ], 720)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--gate", choices=("content-boundary", "quest-successor"), default="content-boundary")
    parser.add_argument("--base", type=exact_revision, help="exact ancestor commit for the content-boundary gate")
    parser.add_argument("--head", type=exact_revision, help="full proposal commit SHA")
    parser.add_argument("--checkout", type=Path, default=Path(__file__).resolve().parents[1],
                        help="owning proposal checkout when using this launcher from another worktree")
    parser.add_argument("--receipt", type=Path, help="optional new path for the local success receipt")
    args = parser.parse_args()
    if (args.gate == "content-boundary" and not args.base
            or args.gate == "quest-successor" and (not args.head or args.base)):
        parser.error("The content-boundary gate needs --base SHA. The quest-successor gate needs --head SHA.")
    try:
        if any(os.environ.get(key) for key in ("AO_REBIRTH_BUILD_TOKEN", "AO_REBIRTH_BUILD_STATE",
                                               "AORebirthGovernedRelease")):
            raise ValueError("Run local source validation outside an active governed release build")
        root = args.checkout.resolve(strict=True)
        launcher_checkout = Path(__file__).resolve().parents[1]
        if (root != launcher_checkout
                and git(root, "rev-parse", "--path-format=absolute", "--git-common-dir")
                != git(launcher_checkout, "rev-parse", "--path-format=absolute", "--git-common-dir")):
            raise ValueError("A separate proposal checkout must belong to the launcher's Git repository")
        head = args.head or git(root, "rev-parse", "HEAD")
        verify_checkout(root, head)
        if args.base and git(root, "merge-base", args.base, head) != args.base:
            raise ValueError("The selected proposal base is not an ancestor of the proposal")
        environment = {
            name: value for name, value in os.environ.items()
            if (not name.startswith("AO_REBIRTH_") or name in PYTHON_RUNTIME_ENV)
            and name not in ("GH_TOKEN", "GITHUB_TOKEN", "DATABASE_URL", "MYSQL_PWD", "MYSQL_HOST", "MYSQL_TCP_PORT")
        }
        environment["MSBUILDDISABLENODEREUSE"] = "1"
        scratch_parent = root / ".local"
        scratch_parent.mkdir(exist_ok=True)
        print(f"LOCAL_VALIDATION_GATE={args.gate} HEAD={head} BASE={args.base or 'not-applicable'}", flush=True)

        def step(label, command, timeout):
            run(root, environment, label, command, timeout)

        with tempfile.TemporaryDirectory(prefix="source-validation-", dir=scratch_parent) as directory:
            if args.gate == "content-boundary":
                validate_content_boundary(root, args.base, Path(directory), step)
            else:
                validate_quest_successors(root, environment, Path(directory), step)
            verify_checkout(root, head)
        if args.receipt:
            with args.receipt.open("x", encoding="utf-8") as receipt:
                json.dump(dict(LOCAL_VALIDATION="PASS", GATE=args.gate, BASE=args.base, HEAD=head, DEPLOYABLE=False,
                               COMPLETED_UTC=datetime.now(timezone.utc).isoformat()), receipt, indent=2)
                receipt.write("\n")
        print(f"LOCAL_VALIDATION=PASS GATE={args.gate} HEAD={head} BASE={args.base or 'not-applicable'}")
        return 0
    except (OSError, ValueError, subprocess.SubprocessError, ET.ParseError) as error:
        print(f"LOCAL_VALIDATION=FAIL: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
