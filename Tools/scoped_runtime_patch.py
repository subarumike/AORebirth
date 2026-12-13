"""Windows ZoneEngine projection from a reviewed master transition and an installed checkpoint."""
import difflib
import os
from pathlib import Path
import subprocess
import tempfile
import time
import uuid


CORE = "AORebirth/Server/ZoneEngine_New/Core/"
TESTS = "AORebirth/Server/ZoneEngine_New.Tests/"
TOOL_FILES = {"tools/windows_release_contract.py", "Tools/scoped_runtime_patch.py",
              "Tools/tests/test_scoped_runtime_patch.py", "start-engines.ps1"}


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


def replay(old, new, installed):
    """Only exact, unique old text can be substituted across a context conflict."""
    if installed == old:
        return new
    require(None not in (installed, old, new), "Conflicting addition or removal")
    left, right = old.splitlines(True), new.splitlines(True)
    edits = []
    for tag, i, j, k, m in difflib.SequenceMatcher(None, left, right, autojunk=False).get_opcodes():
        if tag == "equal":
            continue
        lo, hi = i, j
        while True:
            needle = b"".join(left[lo:hi])
            count = installed.count(needle) if needle else 2
            if count == 1:
                break
            require(count and (lo or hi < len(left)), "Ambiguous or missing patch context")
            lo, hi = max(0, lo - 1), min(len(left), hi + 1)
        at = installed.index(needle) + sum(map(len, left[lo:i]))
        end = at + sum(map(len, left[i:j]))
        require((at == 0 or installed[at-1:at] == b"\n") and
                (not edits or edits[-1][1] <= at), "Patch is not an ordered full-line change")
        edits.append((at, end, b"".join(right[k:m])))
    for start, end, data in reversed(edits):
        installed = installed[:start] + data + installed[end:]
    return installed


def product_paths(paths):
    result = []
    for name in paths:
        if name.startswith(CORE) and name.endswith(".cs"):
            result.append(name)
        elif not (name.startswith(TESTS) and name.endswith((".cs", ".csproj")) or
                  name.startswith("AORebirth/Schemas/") and name.endswith(".schema.json") or
                  name.startswith("docs/") and name.endswith(".md") or
                  name.startswith("Tools/ZoneEngineSchemaValidation/") and name.endswith(".cs") or
                  name in ("Tools/runtime_catalog_contract.py", "tools/windows_release_contract.py")):
            raise ValueError("Unscoped project, migration or dependency: " + name)
    require(result, "Empty runtime patch")
    return sorted(result)


def git(source, *args, data=None, env=None):
    return subprocess.run(["git", "--no-replace-objects", *args], cwd=source, input=data, env=env,
                          capture_output=True, check=True, timeout=60).stdout


def rev(source, name):
    return git(source, "rev-parse", "--verify", name).decode().strip()


def changed(source, start, end):
    return git(source, "diff", "--no-renames", "--name-only", "-z", start, end, "--").decode().split("\0")[:-1]


def project(c, source, base, authority, fixture):
    parent = rev(source, authority + "^1")
    c.public_ancestor(source, base, parent)
    c.public_ancestor(source, base, fixture)
    names = product_paths(changed(source, parent, authority))
    require(names == product_paths(changed(source, base, fixture)), "Compatibility inputs differ")
    # Compare *every* product byte, including retained project files, against the
    # successful test commit. No test, exporter, portal or shared-project overlay.
    def payload(ref, name):
        entry = git(source, "ls-tree", ref, "--", name)
        if not entry:
            return None
        require(entry.startswith(b"100644 blob "), "Only regular source files can be selected")
        return git(source, "show", ref + ":" + name)
    with tempfile.TemporaryDirectory() as scratch:
        env = dict(os.environ, GIT_INDEX_FILE=str(Path(scratch) / "index"))
        git(source, "read-tree", base, env=env)
        rows = []
        for name in names:
            old, new, installed = (payload(ref, name) for ref in (parent, authority, base))
            selected = replay(old, new, installed)
            require(selected != installed and selected == payload(fixture, name),
                    "Selected source differs from compatibility evidence: " + name)
            if selected is None:
                git(source, "update-index", "--force-remove", "--", name, env=env)
            else:
                oid = git(source, "hash-object", "-w", "--stdin", data=selected).decode().strip()
                git(source, "update-index", "--add", "--cacheinfo", "100644," + oid + "," + name, env=env)
            rows.append({"path": name, "blobs": [None if x is None else c.blob(x)
                                                for x in (old, new, installed, selected)]})
        tree = git(source, "write-tree", env=env).decode().strip()
        require(sorted(changed(source, base, tree)) == names, "Projection escaped ZoneEngine")
        stamp = git(source, "show", "-s", "--format=%cI", authority).decode().strip()
        for role in ("AUTHOR", "COMMITTER"):
            env.update({"GIT_" + role + "_NAME": "AORebirth Windows release",
                        "GIT_" + role + "_EMAIL": "windows@localhost", "GIT_" + role + "_DATE": stamp})
        commit = git(source, "commit-tree", tree, "-p", base, "-m", "Project ZoneEngine from " + authority,
                     env=env).decode().strip()
    return {"BASE": base, "PARENT": parent, "AUTHORITY": authority, "SOURCE": commit,
            "TREE": tree, "PATHS": rows, "COMPATIBILITY_SOURCE": fixture}


def compose(c, manifests):
    """Retain each verified step, including reversals. Ship only the net A/M/D."""
    require(len(manifests) >= 2, "Missing checkpoint")
    def delta(left, right):
        old, new = ({row["path"]: row for row in rows} for rows in (left, right))
        return [{"PATH": path, "STATUS": status, "BEFORE": old.get(path), "AFTER": new.get(path)}
                for path, status in c.changes(old, new)]
    return {"MANIFESTS": [c.validate_manifest(rows) for rows in manifests],
            "STEPS": [delta(a, b) for a, b in zip(manifests, manifests[1:])],
            "DELTA": delta(manifests[0], manifests[-1])}


def selected_snapshot(c, previous, authority, current, deferred):
    drift = [{"PATH": p, "STATUS": s} for p, s in c.changes(previous, authority)]
    require(drift == deferred, "Prior deferred selection changed")
    selected = dict(current)
    for row in drift:
        path = row["PATH"]
        require(authority.get(path) == current.get(path), "Deferred path changed upstream: " + path)
        if path in previous:
            selected[path] = previous[path]
        else:
            selected.pop(path, None)
    return selected


def exporter(c, build, projection, accepted):
    # A compiled reader can retain an independently versioned exporter. Never
    # assert equivalence to the rest of master, or regenerate the protected file.
    items = {k: v for k, v in accepted.items() if k != "QUALIFIED_REUSE"}
    original = c.exporter_source_closure(build, items["PUBLIC_MASTER_SHA"], verify_working_tree=False)
    selected = c.exporter_source_closure(build, projection["SOURCE"])
    require(original == items["EXPORTER_SOURCE_CLOSURE"] == selected, "Projected exporter dependency changed")
    if items["PUBLIC_MASTER_SHA"] != projection["AUTHORITY"]:
        items["QUALIFIED_REUSE"] = {"REQUESTING_PUBLIC_MASTER_SHA": projection["AUTHORITY"],
            "EXPORTER_SOURCE_CLOSURE_SHA256": c.digest(c.encoded(original)),
            "ORIGINAL_PROVENANCE_SHA256": c.digest(c.encoded(items))}
    c.validate_generated_items_provenance(items, projection["AUTHORITY"])
    return items


def bound(c, path, expected):
    require(c.digest(path.read_bytes()) == expected, "Changed evidence: " + path.name)
    return c.read_json(path)


def prior_checkpoint(c, root, profile, request):
    state = Path(profile["STATE_ROOT"]).resolve()
    active = state / "canonical-state.json"
    checkpoint = bound(c, active, request["STATE_SHA256"])
    old = Path(checkpoint["APPLIED_RECONCILIATION_BUNDLE"]).resolve(strict=True)
    require(old.parent == state, "Intermediate checkpoint escaped state")
    plan = bound(c, old / "reconciliation.json", checkpoint["APPLIED_RECONCILIATION_SHA256"])
    before = c.read_json(old / "build-attempt.json")
    startup = bound(c, old / "windows-receipt.json", request["STARTUP_SHA256"])
    rows, summary = c.require_successful_attempt(old, before, repository_root=root)
    c.validate_startup(old, startup, before)
    require(summary["LOCAL_REPLAY_SHA256"] == c.digest(c.encoded(plan)) and
            all(before[k] == plan[k] == checkpoint[k] for k in c.TUPLE), "Broken checkpoint chain")
    proof = plan["SCOPED_DATA_ONLY"]
    prior = c.load_accepted_release(root, Path(request["ACCEPTANCE"]), selected_checkpoint=True)
    require(c.digest(Path(request["ACCEPTANCE"]).read_bytes()) == proof["BASELINE"]["ACCEPTANCE"]["SHA256"]
            == request["ACCEPTANCE_SHA256"] and prior["manifest"] ==
            c.read_json(c.load_descriptor(old, proof["BASELINE_MANIFEST"])), "Wrong installed baseline")
    require(c.measured_binaries(root, c.OUTPUTS) == before["BINARIES"], "Installed engine drift")
    canonical = Path(profile["CANONICAL_GAMEDATA_ROOT"])
    states = c.read_json(c.load_descriptor(old, before["SCOPED_CANONICAL_FILE_STATES"]))
    check_content(c, canonical, rows, states)
    return old, plan, prior["manifest"], rows, states


def check_content(c, canonical, rows, states):
    actual, _ = c.content_states(canonical)
    require(set(actual) == {row["path"] for row in rows}, "Canonical file set changed")
    for row in rows:
        name = row["path"]
        if list(actual[name]) != states.get(name):
            require(c.content_identity(c.checked(canonical, name).read_bytes(), name) == row,
                    "Canonical drift: " + name)
    return actual


def prepare_content(c, root, profile, source, build, bundle, request, projection, previous):
    old, prior, installed, before, states = previous
    canonical = Path(profile["CANONICAL_GAMEDATA_ROOT"])
    scope = prior["SCOPED_DATA_ONLY"]
    rows = {row["path"]: row for row in before}
    items = exporter(c, build, projection, prior["GENERATED_ITEMS_PROVENANCE"])
    receipt = c.ignored_content_evidence(root, request["ITEMS_RECEIPT"])
    bound(c, receipt, items["LOCAL_RECEIPT_SHA256"])
    plan = {"FORMAT_VERSION": 1, **{key: request[key] for key in c.TUPLE},
            "CANONICAL_BEFORE_MANIFEST": c.validate_manifest(before),
            "BEFORE_MANIFEST": c.stash(bundle, "before-manifest.json", c.encoded(before)),
            "PROTECTED_GENERATED_FILES": prior["PROTECTED_GENERATED_FILES"],
            "GENERATED_ITEMS_PROVENANCE": items,
            "GENERATED_ITEMS_LOCAL_RECEIPT": c.stash(bundle, "generated-items.json", receipt.read_bytes()),
            "PRIOR_LOCAL_RECONCILIATION": {"STATE_ROOT": str(old.parent),
                "RECONCILIATION": c.descriptor(old.parent, old / "reconciliation.json")},
            "CHANGES": [], "SOURCE_SNAPSHOTS": {}}
    seen = {}
    for role, key in (("PRIVATE_CONTENT_UPSTREAM", "CONTENT_DUMP_SHA"), ("PUBLIC_PRODUCT_DATA", "PUBLIC_MASTER_SHA")):
        prior_files = prior["SOURCE_SNAPSHOTS"][role]["AFTER"]
        files = selected_snapshot(c, prior_files, scope["SOURCE_AUTHORITY_SNAPSHOTS"][role],
                                  c.tree_files(source, profile, role, request[key]), scope["DEFERRED_SOURCE_CHANGES"][role])
        plan["SOURCE_SNAPSHOTS"][role] = {"BASE_SHA": prior[key], "CURRENT_SHA": request[key],
                                          "BEFORE": prior_files, "AFTER": files}
        for path, status in c.changes(prior_files, files):
            require(path in request["CONTENT_PATHS"] and path not in seen and c.runtime_content_path(path)
                    and path not in plan["PROTECTED_GENERATED_FILES"], "Unexpected content delta: " + path)
            base, incoming = (c.source_blob(source, profile, role, mapping[path]["blob"]) if path in mapping else None
                              for mapping in (prior_files, files))
            local = c.checked(canonical, path).read_bytes() if path in rows else None
            result = c.merge_bytes(base, incoming, local, {})
            seen[path] = c.digest(result) if result is not None else None
            if result is None:
                del rows[path]
            else:
                rows[path] = c.content_identity(result, path)
            parts = dict(UPSTREAM_BEFORE=base, UPSTREAM_AFTER=incoming, CANONICAL_BEFORE=local, CANONICAL_AFTER=result)
            plan["CHANGES"].append({"AUTHORITY": role, "STATUS": status, "PATH": path, "RESOLUTIONS": {},
                **{field: c.stash(bundle, "payload/" + c.digest(data), data) if data is not None else None
                   for field, data in parts.items()}})
    require(seen and seen == request["CONTENT_PATHS"], "Selection does not cover the exact approved delta")
    after = sorted(rows.values(), key=lambda r: r["path"])
    require(c.validate_manifest(after) == request["WINDOWS_GAMEDATA_MANIFEST"], "Candidate manifest mismatch")
    plan["CANONICAL_MANIFEST"] = c.stash(bundle, "manifest.json", c.encoded(after))
    c.write_json(bundle / "reconciliation.json", plan, exclusive=True)
    summary = c.summarize_reconciliation(bundle, plan)
    c.write_json(bundle / "reconciliation-summary.json", summary, exclusive=True)
    combined = compose(c, [installed, before, after])
    c.write_json(bundle / "composed-delta.json", combined, exclusive=True)
    c.write_json(bundle / "previous-state.json", c.read_json(old.parent / "canonical-state.json"), exclusive=True)
    return plan, after


def verify_tools(c, source, authority, tooling):
    require(c.patch_hash(tooling, 40) and rev(source, "HEAD") == tooling, "Release tooling changed")
    c.public_ancestor(source, authority, tooling)
    require(set(changed(source, authority, tooling)) <= TOOL_FILES, "Non-tooling changes in Windows overlay")
    require(not git(source, "status", "--porcelain"), "Release tooling worktree is dirty")


def verify_compatibility(c, proof, build, prior):
    feature = proof["FEATURE_SOURCE"]
    require(proof["BUILD_PURPOSE"] == "FEATURE_VALIDATION" and proof["VALIDATION_RESULT"] == "PASS"
            and proof["EXIT_CODE"] == 0 and "ZoneEngine_New" in proof["PRODUCT_COMPILER_HOOKS"]
            and proof["COMMAND"][1] == "test" and proof["SELECTED_GAMEDATA_MANIFEST"] == prior
            and not feature["UNTRACKED_SOURCE"] and feature["TRACKED_DIFF_SHA256"] == c.digest(b"")
            and c.patch_hash(feature["HEAD"], 40), "No equivalent clean compatibility run")
    return feature["HEAD"]


def validate(c, bundle, attempt, rows, summary):
    projection = attempt["WINDOWS_RUNTIME_PROJECTION"]
    request = c.read_json(c.load_descriptor(bundle, projection["REQUEST"]))
    require(all(request[k] == attempt[k] for k in c.TUPLE) and
            projection["SOURCE"] == attempt["LOCAL_WINDOWS_SOURCE_SHA"] and
            projection["AUTHORITY"] == attempt["PUBLIC_MASTER_SHA"] and
            projection["BASE"] == summary["PRIOR_CHECKPOINT"]["PUBLIC_MASTER_SHA"] and
            "WINDOWS_PATCH_SELECTION" not in attempt and "WINDOWS_BUILD_METHOD" not in attempt,
            "Projected release tuple changed")
    previous = c.read_json(c.load_descriptor(bundle, projection["PREVIOUS"]))
    require(c.digest(c.encoded(previous)) == request["STATE_SHA256"], "Wrong previous state")
    old = Path(previous["APPLIED_RECONCILIATION_BUNDLE"]).resolve(strict=True)
    require(old.parent == bundle.resolve().parent and old != bundle, "Checkpoint outside release state")
    raw = bound(c, old / "reconciliation.json", previous["APPLIED_RECONCILIATION_SHA256"])
    require(summary["PRIOR_CHECKPOINT"]["LOCAL_REPLAY_SHA256"] == c.digest(c.encoded(raw)) and
            all(raw[k] == previous[k] == summary["PRIOR_CHECKPOINT"][k] for k in c.TUPLE),
            "Broken intermediate checkpoint")
    baseline = raw["SCOPED_DATA_ONLY"]
    installed = c.read_json(c.load_descriptor(old, baseline["BASELINE_MANIFEST"]))
    intermediate = c.read_json(c.load_descriptor(old, raw["CANONICAL_MANIFEST"]))
    require(c.validate_manifest(intermediate) == summary["CANONICAL_BEFORE_MANIFEST"] and
            c.read_json(c.load_descriptor(bundle, projection["COMPOSITION"])) == compose(c, [installed, intermediate, rows]),
            "Composed checkpoint changed")
    startup = bound(c, old / "windows-receipt.json", request["STARTUP_SHA256"])
    previous_build = c.read_json(c.load_descriptor(old, startup["BUILD_ATTEMPT_RECEIPT"]))
    require(all(Path(row["path"]).parent == Path(c.PATCH_OUTPUTS[0]).parent and
                Path(row["path"]).suffix in (".exe", ".dll", ".pdb", ".json") for row in projection["ZONE_OUTPUTS"])
            and [r["path"] for r in projection["ZONE_OUTPUTS"]] == [r["path"] for r in projection["INSTALLED_OUTPUTS"]]
            and all(r in projection["ZONE_OUTPUTS"] for r in attempt["BINARIES"] if r["path"] in c.PATCH_OUTPUTS),
            "Invalid binary closure")
    require(previous_build["BINARIES"] == projection["BEFORE_BINARIES"] and all(
        row in attempt["BINARIES"] for row in previous_build["BINARIES"] if row["path"] not in c.PATCH_OUTPUTS),
        "Reused binary identity changed")
    local = c.read_json(c.load_descriptor(bundle, projection["PLAN"]))
    require(c.digest(c.encoded(local)) == summary["LOCAL_REPLAY_SHA256"] and
            local["CHANGES"] and local["SOURCE_SNAPSHOTS"] == summary["SOURCE_SNAPSHOTS"] and
            {x["PATH"]: (x["CANONICAL_AFTER"] or {}).get("sha256") for x in summary["CHANGES"]} ==
            request["CONTENT_PATHS"], "Scoped patch content changed")
    original = raw["GENERATED_ITEMS_PROVENANCE"]
    require({k: v for k, v in summary["GENERATED_ITEMS_PROVENANCE"].items() if k != "QUALIFIED_REUSE"} ==
            {k: v for k, v in original.items() if k != "QUALIFIED_REUSE"} and original["OUTPUT"] in rows,
            "Accepted exporter provenance changed")
    return request


def source_check(c, root, profile, bundle, attempt):
    projection = attempt["WINDOWS_RUNTIME_PROJECTION"]
    source = c.canonical_content_source_worktree(root, attempt["CONTENT_SOURCE_WORKTREE"])
    public, private, _, _ = c.fresh_sources(source, profile, runtime_tool=projection["TOOL"])
    require(public == attempt["PUBLIC_MASTER_SHA"] and private == attempt["CONTENT_DUMP_SHA"],
            "Release authority advanced")
    request = c.read_json(c.load_descriptor(bundle, projection["REQUEST"]))
    build = Path(request["BUILD_ROOT"]).resolve(strict=True)
    compat = bound(c, Path(request["COMPATIBILITY"]), request["COMPATIBILITY_SHA256"])
    fixture = verify_compatibility(c, compat, build, c.read_json(
        c.load_descriptor(bundle, projection["PREVIOUS"]))["WINDOWS_GAMEDATA_MANIFEST"])
    expected = project(c, source, projection["BASE"], public, fixture)
    require(all(projection[k] == v for k, v in expected.items()), "Runtime projection changed")
    c.source_exact(build, projection["SOURCE"], (), projection["BASE"])
    plan = c.read_json(c.load_descriptor(bundle, projection["PLAN"]))
    require(exporter(c, build, projection, plan["GENERATED_ITEMS_PROVENANCE"]) ==
            plan["GENERATED_ITEMS_PROVENANCE"], "Retained exporter dependency changed")
    return build


def output_files(c, root):
    folder = Path(c.PATCH_OUTPUTS[0]).parent
    files = sorted(p.relative_to(root).as_posix() for p in (root / folder).iterdir()
                   if p.is_file() and (p.suffix in {".dll", ".exe", ".pdb"} or
                                       p.name.endswith((".runtimeconfig.json", ".deps.json"))))
    return c.measured_binaries(root, files)


def run(c, root, profile, args):
    t = time.monotonic()
    start = c.now()
    source = c.canonical_content_source_worktree(root, Path(__file__).resolve().parents[1])
    state = Path(profile["STATE_ROOT"]).resolve()
    if args.mode == "build-projection":
        bundle = args.scoped_state_bundle.resolve(strict=True)
        require(bundle.parent == state and bundle.name.startswith("attempt-") and not any(bundle.iterdir()),
                "Fresh monitored release directory required")
    request_path = c.ignored_content_evidence(root, args.runtime_request)
    request = bound(c, request_path, args.approved_plan_sha256)
    build = Path(request["BUILD_ROOT"]).resolve(strict=True)
    require(build not in (root, source) and git(source, "rev-parse", "--path-format=absolute", "--git-common-dir") ==
            git(build, "rev-parse", "--path-format=absolute", "--git-common-dir"), "Isolated product checkout required")
    public, private, pub, dump = c.fresh_sources(source, profile, runtime_tool=args.runtime_tool)
    require((public, private) == (request["PUBLIC_MASTER_SHA"], request["CONTENT_DUMP_SHA"]), "Authority mismatch")
    previous = prior_checkpoint(c, root, profile, request)
    old, prior, _, before, states = previous
    feature_path = Path(request["COMPATIBILITY"]).resolve(strict=True)
    build_profile = c.profile_for(build)
    require(feature_path.is_relative_to(Path(build_profile["STATE_ROOT"]).resolve()) and
            Path(build_profile["CANONICAL_GAMEDATA_ROOT"]).resolve() == Path(profile["CANONICAL_GAMEDATA_ROOT"]).resolve(),
            "Build or compatibility evidence belongs to another workspace")
    fixture = verify_compatibility(c, bound(c, feature_path, request["COMPATIBILITY_SHA256"]), build,
                                   prior["WINDOWS_GAMEDATA_MANIFEST"])
    projection = project(c, source, prior["PUBLIC_MASTER_SHA"], public, fixture)
    require(not git(build, "status", "--porcelain") and rev(build, "HEAD") in
            (request["BEFORE_HEAD"], projection["SOURCE"]), "Build worktree is in use or has changed")
    # The monitored compiler snapshots project/restore inputs when its Job opens.
    # Select the tree in a separate operation before acquiring that snapshot.
    if args.mode == "select-projection":
        if rev(build, "HEAD") != projection["SOURCE"]:
            git(build, "switch", "--detach", projection["SOURCE"])
        c.source_exact(build, projection["SOURCE"], (), projection["BASE"])
        print("LOCAL_WINDOWS_SOURCE_SHA=" + projection["SOURCE"])
        return
    require(rev(build, "HEAD") == projection["SOURCE"], "Run select-projection before the monitored build")
    c.source_exact(build, projection["SOURCE"], (), projection["BASE"])
    times = {"SCOPE_SECONDS": round(time.monotonic() - t, 3)}
    t = time.monotonic()
    plan, rows = prepare_content(c, root, profile, source, build, bundle, request, projection, previous)
    projection.update(REQUEST=c.stash(bundle, "request.json", request_path.read_bytes()), TOOL=args.runtime_tool,
                      BEFORE_BINARIES=c.measured_binaries(root, c.OUTPUTS),
                      PREVIOUS=c.descriptor(bundle, bundle / "previous-state.json"),
                      COMPOSITION=c.descriptor(bundle, bundle / "composed-delta.json"),
                      PLAN=c.descriptor(bundle, bundle / "reconciliation.json"))
    aid = uuid.uuid4().hex
    pub["ATTEMPT_ID"] = dump["ATTEMPT_ID"] = aid
    required = c.release_catalog_contract().verify_runtime_catalogs(build, None, c.runtime_content_path)
    attempt = {"FORMAT_VERSION": 1, "ATTEMPT_ID": aid, "ATTEMPT_STARTED_UTC": start, "CREATED_UTC": c.now(),
               **{k: plan[k] for k in c.TUPLE}, "LOCAL_WINDOWS_SOURCE_SHA": projection["SOURCE"],
               "PUBLIC_FETCH": pub, "CONTENT_DUMP_FETCH": dump, "CONTENT_SOURCE_WORKTREE": str(source),
               "WINDOWS_RUNTIME_PROJECTION": projection, "PHASE_TIMINGS": times,
               "CANONICAL_MANIFEST": plan["CANONICAL_MANIFEST"], "WINDOWS_USER_ACCEPTED": "NO", "DEPLOYABLE": "NO",
               "WINDOWS_RUNTIME_CATALOG_VALIDATION": c.catalog_manifest_validation(required, rows, plan),
               "LAUNCHER_SHA256": c.digest((source / "start-engines.ps1").read_bytes())}
    canonical = Path(profile["CANONICAL_GAMEDATA_ROOT"])
    current = check_content(c, canonical, before, states)
    c.write_json(bundle / "before-states.json", current, exclusive=True)
    projection["STATES"] = c.descriptor(bundle, bundle / "before-states.json")
    times["COMPOSITION_SECONDS"] = round(time.monotonic() - t, 3)
    print("Preflight complete", times, flush=True)
    compiler = Path(build_profile["STATE_ROOT"]) / ("attempt-" + aid)
    compiler.mkdir()
    try:
        c.compile_projection(build, build_profile, compiler, attempt, current, projection["BASE"])
    finally:
        if (compiler / "build-observations").is_dir():
            for event in (compiler / "build-observations").glob("*.json"):
                c.stash(bundle, "build-observations/" + event.name, event.read_bytes())
                event.unlink()
            (compiler / "build-observations").rmdir()
        compiler.rmdir()
    check_content(c, canonical, before, states)
    require(c.measured_binaries(root, c.OUTPUTS) == projection["BEFORE_BINARIES"], "Runtime changed during build")
    projection["INSTALLED_OUTPUTS"] = output_files(c, root)
    compiled = {row["path"]: row for row in output_files(c, build)}
    require(compiled.keys() <= {row["path"] for row in projection["INSTALLED_OUTPUTS"]},
            "New binary dependencies need an explicit deployment plan")
    projection["ZONE_OUTPUTS"] = [compiled.get(row["path"], row) for row in projection["INSTALLED_OUTPUTS"]]
    attempt["BINARIES"] = [r for r in projection["BEFORE_BINARIES"] if r["path"] not in c.PATCH_OUTPUTS]
    attempt["BINARIES"] += c.measured_binaries(build, c.PATCH_OUTPUTS)
    attempt["RECONCILIATION"] = c.descriptor(bundle, bundle / "reconciliation-summary.json")
    attempt["WINDOWS_CONTENT_VALIDATION"] = {"METHOD": "LOCAL_GUARDED_REPLAY_AND_WHOLE_TREE_MEASUREMENT",
        "SUMMARY_SHA256": attempt["RECONCILIATION"]["SHA256"], "LOCAL_REPLAY_SHA256": c.digest(c.encoded(plan)),
        "CANONICAL_MANIFEST": attempt["WINDOWS_GAMEDATA_MANIFEST"], "VALIDATED_AT_UTC": c.now()}
    c.require_successful_attempt(bundle, attempt, repository_root=root)
    c.write_json(bundle / "build-attempt.json", attempt, exclusive=True)
    print("BUILD_ATTEMPT_RECEIPT=" + str(bundle / "build-attempt.json"))
    print("WINDOWS_USER_ACCEPTED=NO")


def exchange(path, before, after):
    require((path.read_bytes() if path.exists() else None) == before, "File drift before exchange: " + path.name)
    if after is None:
        path.unlink()
        return
    tmp = path.with_name(path.name + "." + uuid.uuid4().hex + ".new")
    try:
        with tmp.open("xb") as stream:
            stream.write(after)
            stream.flush()
            os.fsync(stream.fileno())
        os.replace(tmp, path)
    finally:
        tmp.unlink(missing_ok=True)


def activate(c, root, profile, args, undo=False):
    attempt_path = c.checked(root, args.build_attempt)
    bundle = attempt_path.parent
    state = Path(profile["STATE_ROOT"]).resolve()
    require(bundle.parent == state and attempt_path.name == "build-attempt.json", "Invalid build attempt path")
    attempt = bound(c, attempt_path, args.approved_plan_sha256)
    c.require_successful_attempt(bundle, attempt, repository_root=root)
    projection = attempt["WINDOWS_RUNTIME_PROJECTION"]
    request = c.read_json(c.load_descriptor(bundle, projection["REQUEST"]))
    plan = c.read_json(c.load_descriptor(bundle, projection["PLAN"]))
    canonical = Path(profile["CANONICAL_GAMEDATA_ROOT"])
    before = c.read_json(c.load_descriptor(bundle, plan["BEFORE_MANIFEST"]))
    after = c.read_json(c.load_descriptor(bundle, plan["CANONICAL_MANIFEST"]))
    states = c.read_json(c.load_descriptor(bundle, projection["STATES"]))
    old_state = c.load_descriptor(bundle, projection["PREVIOUS"]).read_bytes()
    new_state = c.encoded({**{k: attempt[k] for k in c.TUPLE}, "APPLIED_RECONCILIATION_BUNDLE": str(bundle),
                           "APPLIED_RECONCILIATION_SHA256": projection["PLAN"]["SHA256"]})
    checkpoint = state / "canonical-state.json"
    require(checkpoint.read_bytes() == (new_state if undo else old_state), "Canonical checkpoint changed")
    build = Path(request["BUILD_ROOT"])
    if not undo:
        source_check(c, root, profile, bundle, attempt)
        compiled = {row["path"]: row for row in output_files(c, build)}
        require([compiled.get(row["path"], row) for row in projection["INSTALLED_OUTPUTS"]] ==
                projection["ZONE_OUTPUTS"], "Compiler outputs changed")
        require(c.summarize_reconciliation(bundle, plan) == c.read_json(c.load_descriptor(bundle, attempt["RECONCILIATION"])),
                "Applied reconciliation differs")
    check_content(c, canonical, after if undo else before, states)
    expected = "ZONE_OUTPUTS" if undo else "INSTALLED_OUTPUTS"
    require(output_files(c, root) == projection[expected] and c.measured_binaries(root, c.OUTPUTS) ==
            (attempt["BINARIES"] if undo else projection["BEFORE_BINARIES"]), "Installed binary drift")
    operations = []
    for change in plan["CHANGES"]:
        operations.append((c.checked(canonical, change["PATH"], exists=False),
                           c.load_optional(bundle, change["CANONICAL_BEFORE"]),
                           c.load_optional(bundle, change["CANONICAL_AFTER"])))
    installed, target = ({row["path"]: row for row in projection[k]} for k in ("INSTALLED_OUTPUTS", "ZONE_OUTPUTS"))
    require(installed.keys() == target.keys(), "Scoped build changed runtime dependency layout")
    for name, row in target.items():
        if row == installed[name]:
            continue
        path = c.checked(root, name)
        backup = bundle / "rollback" / path.name
        if not undo:
            c.stash(bundle, "rollback/" + path.name, path.read_bytes())
        prior, selected = backup.read_bytes(), c.checked(build, name).read_bytes()
        require(c.digest(prior) == installed[name]["sha256"] and c.digest(selected) == row["sha256"],
                "Rollback or compiler bytes changed")
        operations.append((path, prior, selected))
    operations.append((checkpoint, old_state, new_state))
    if undo:
        operations = [(p, y, x) for p, x, y in reversed(operations)]
    applied = []
    try:
        for path, left, right in operations:
            exchange(path, left, right)
            applied.append((path, left, right))
        check_content(c, canonical, before if undo else after, states)
        require(output_files(c, root) == projection["INSTALLED_OUTPUTS" if undo else "ZONE_OUTPUTS"],
                "Final ZoneEngine bytes differ")
        if not undo:
            required = c.release_catalog_contract().verify_runtime_catalogs(build, canonical, c.runtime_content_path)
            require(c.catalog_manifest_validation(required, after, plan) == attempt["WINDOWS_RUNTIME_CATALOG_VALIDATION"],
                    "Activated catalog scope changed")
    except BaseException:
        for path, left, right in reversed(applied):
            exchange(path, right, left)
        raise
    print("RESTORED_PREVIOUS_CHECKPOINT=YES" if undo else "CANONICAL_GAMEDATA_RECONCILED=YES")
