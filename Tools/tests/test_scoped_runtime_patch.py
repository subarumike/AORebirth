"""Offline release invariants. Fixtures are never acceptance evidence."""
import importlib.util
from pathlib import Path
import tempfile
import unittest
from unittest.mock import Mock, patch

ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location("contract", ROOT / "tools/windows_release_contract.py")
c = importlib.util.module_from_spec(spec)
spec.loader.exec_module(c)
p = c.runtime_patch()


class ProjectionTests(unittest.TestCase):
    def test_unique_change_retains_other_source(self):
        result = p.replay(b"master\nold\n", b"master\nnew\n", b"installed\nold\n")
        self.assertEqual(b"installed\nnew\n", result)

    def test_conflict_and_ambiguous_text_fail(self):
        for installed in (b"changed\n", b"old\nold\n", b"fold\n", None):
            with self.assertRaises(ValueError):
                p.replay(b"old\n", b"new\n", installed)

    def test_new_file_collision(self):
        self.assertEqual(b"ok", p.replay(None, b"ok", None))
        with self.assertRaises(ValueError):
            p.replay(None, b"ok", b"private")

    def test_shared_dependencies_cannot_escape_projection(self):
        for other in ("AORebirth/Libraries/Enum.cs", "Other.csproj", "database.sql", "Dockerfile"):
            with self.assertRaises(ValueError):
                p.product_paths([p.CORE + "Reader.cs", other])

    def test_project_selects_the_public_commit_including_reviewed_content(self):
        base, authority = "a" * 40, "b" * 40
        source = p.CORE + "Reader.cs"
        delta = [source, "GameData/Side.json"]
        with (patch.object(p, "rev", return_value=base), patch.object(c, "public_ancestor"),
              patch.object(p, "changed", return_value=delta),
              patch.object(p, "git", return_value=b"100644 blob " + b"e" * 40 + b"\tReader.cs")):
            selected = p.project(c, ".", base, authority, authority)
            self.assertEqual(selected["SOURCE"], authority)
            self.assertEqual([row["path"] for row in selected["PATHS"]], [source])
            with self.assertRaisesRegex(ValueError, "Compatibility evidence"):
                p.project(c, ".", base, authority, base)
            delta.append("GameData/unreviewed.json")
            with self.assertRaisesRegex(ValueError, "Unscoped"):
                p.project(c, ".", base, authority, authority)

    def test_status_order_reversal_and_removals(self):
        a, b, d = [c.content_identity(name.encode(), name) for name in ("A", "B", "D")]
        changed = c.content_identity(b"private", "A")
        result = p.compose(c, [[a, b], [changed, b, d], [a, d]])
        self.assertEqual(["M", "A"], [x["STATUS"] for x in result["STEPS"][0]])
        self.assertEqual([("B", "D"), ("D", "A")], [(x["PATH"], x["STATUS"]) for x in result["DELTA"]])
        self.assertEqual(b, result["DELTA"][0]["BEFORE"])
        self.assertIsNone(result["DELTA"][0]["AFTER"])
        with self.assertRaises(ValueError):
            p.compose(c, [[a, b], [a, a], [d]])

    def test_deferred_modifications_require_unchanged_authority(self):
        old, upstream = {"X": 1}, {"X": 2}
        excluded = [{"PATH": "X", "STATUS": "M"}]
        self.assertEqual({"X": 1, "Y": 3}, p.selected_snapshot(c, old, upstream, {"X": 2, "Y": 3}, excluded))
        for current in ({"X": 3}, {}):
            with self.assertRaises(ValueError):
                p.selected_snapshot(c, old, upstream, current, excluded)

    def test_exporter_drift_rejected(self):
        fake = Mock()
        fake.exporter_source_closure.side_effect = (["old"], ["changed"])
        with self.assertRaisesRegex(ValueError, "exporter dependency"):
            p.exporter(fake, ".", {"SOURCE": "projected"}, {"PUBLIC_MASTER_SHA": "original",
                                                            "EXPORTER_SOURCE_CLOSURE": ["old"]})

    def test_file_exchange_drift_and_reversal(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "input"
            p.exchange(path, None, b"before")
            with self.assertRaises(ValueError):
                p.exchange(path, b"other", b"after")
            p.exchange(path, b"before", b"after")
            p.exchange(path, b"after", b"before")
            self.assertEqual(b"before", path.read_bytes())
            p.exchange(path, b"before", None)
            self.assertEqual([], list(Path(folder).iterdir()))


if __name__ == "__main__":
    unittest.main()
