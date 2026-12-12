"""Migrate an existing Tradeskills.json to the explicit rule schema."""

import argparse
from collections import Counter
import hashlib
import json
import math
from pathlib import Path
import re


# These values are the old behavior to translate. Runtime reads the emitted profile.
PROFILE = "implant-ql"
IMPLANT_TIERS = ((1, 0), (50, 1), (100, 2), (150, 3), (201, 4), (250, 5))
NANO_PROGRAMMING = 160
LEGACY_QL_MAX = 500


def compact(value):
    return json.dumps(value, ensure_ascii=False, separators=(",", ":"), allow_nan=False).encode("utf-8")


def uses_extended_rules(recipe):
    return (
        any(recipe.get(name) is not None for name in ("Priority", "SourceQuantity", "TargetQuantity", "ResultQuantity"))
        or any(recipe.get(name, 0) != 0 for name in ("MinSourceQl", "MaxSourceQl", "MaxTargetQl"))
        or bool(recipe.get("RelativeQl"))
        or recipe.get("QualityFormula") is not None
        or bool(recipe.get("FieldEvidence"))
        or any(
            skill.get("QlBasis", "Target") != "Target" or skill.get("Rounding", "Ceiling") != "Ceiling"
            for skill in recipe.get("Skills", ())
        )
    )


def migrate_recipe(original, counts):
    recipe = dict(original)
    if "ResultQl" not in recipe:
        recipe["ResultQl"] = "Target"
        counts["explicit_result_bases"] += 1
    for name in ("ConsumeSource", "ConsumeTarget"):
        if name not in recipe:
            recipe[name] = False
            counts["explicit_consumption_flags"] += 1
    if "AnyOrder" not in recipe:
        recipe["AnyOrder"] = False
        counts["explicit_directions"] += 1
    if recipe["ResultQl"] == "Fixed":
        recipe.setdefault("FixedQl", 1)
        recipe["ClampFixedQl"] = uses_extended_rules(original)
        counts["explicit_fixed_clamps"] += 1

    if "QlRangePercent" in recipe:
        percent = recipe.pop("QlRangePercent")
        if type(percent) is not int or not 0 <= percent <= 100:
            raise ValueError(f"{recipe['Key']}: invalid legacy QL percentage")
        if percent == 0:
            counts["removed_noop_relative_rules"] += 1
        else:
            minimum = 100 if percent == 1 else 100 - percent
            rule = {"Input": "Source", "Percent": minimum, "Rounding": "Ceiling"}
            recipe["RelativeQl"] = [rule, *recipe.get("RelativeQl", [])]
            counts["migrated_relative_rules"] += 1
            if percent == 1:
                counts["same_quality_rules"] += 1
        if "QlRangePercent" in recipe.get("FieldEvidence", {}):
            evidence = recipe["FieldEvidence"]
            if "RelativeQl" in evidence and evidence["RelativeQl"] != evidence["QlRangePercent"]:
                raise ValueError(f"{recipe['Key']}: conflicting relative QL evidence")
            recipe["FieldEvidence"] = {
                ("RelativeQl" if key == "QlRangePercent" else key): value
                for key, value in evidence.items()
            }
            counts["moved_relative_evidence"] += 1

    skills = [dict(skill) for skill in recipe.get("Skills", [])]
    for skill in skills:
        if "QlBasis" not in skill:
            skill["QlBasis"] = "Target"
            counts["explicit_skill_bases"] += 1
        if "Rounding" not in skill:
            skill["Rounding"] = "Ceiling"
            counts["explicit_skill_rounding"] += 1
    recipe["Skills"] = skills
    implant = recipe.pop("Implant", False)
    np_only = implant and any(
        skill["Stat"] == NANO_PROGRAMMING
        and skill.get("PerBump", 0) > 0 and skill.get("Value", 0) <= 0
        for skill in skills
    )
    if implant:
        recipe["BumpProfile"] = PROFILE
        if recipe.get("MaxBump", 0) <= 0:
            recipe.pop("MaxBump", None)
        counts["profile_references"] += 1
    else:
        # The old non-profile formula had a cap of zero when no positive limit was supplied.
        if recipe.get("MaxBump", 0) <= 0 and any(skill.get("PerBump", 0) > 0 for skill in skills):
            recipe["MaxBump"] = 0
        elif recipe.get("MaxBump", 0) < 0:
            recipe["MaxBump"] = 0
    if any(skill.get("PerBump", 0) > 0 for skill in skills):
        for skill in skills:
            if skill.get("PerBump", 0) > 0 and (
                skill["Stat"] <= 0 or skill.get("Value", 0) > 0
                or (np_only and skill["Stat"] != NANO_PROGRAMMING)
            ):
                skill["PerBump"] = 0
                counts["eligibility_only_skill_entries"] += 1
        recipe["Skills"] = skills
        if any(skill.get("PerBump", 0) > 0 for skill in skills):
            recipe["BumpAggregation"] = "Minimum"
            counts["explicit_bump_aggregations"] += 1
    return recipe


def render(source, counts):
    root = json.loads(source)
    if not isinstance(root, dict) or set(root) - {"_comment", "Recipes"}:
        raise ValueError("Expected an unmigrated Tradeskills.json catalog.")
    recipes = root["Recipes"]
    keys = [row["Key"] for row in recipes]
    if len(set(keys)) != len(keys):
        raise ValueError("Recipe keys must be unique for migration.")

    profiles = {}
    if any(row.get("Implant", False) for row in recipes):
        profiles[PROFILE] = {
            "Basis": "Target",
            "Tiers": [{"MinQl": minimum, "MaxBump": limit} for minimum, limit in IMPLANT_TIERS],
        }
    # The checked-in and staged catalogs use one recipe per line. Preserve every
    # untouched line byte-for-byte, including its delimiters and formatting.
    lines = source.splitlines(keepends=True)
    recipe_header = next(
        (index for index, line in enumerate(lines) if re.fullmatch(rb'[ \t]*"Recipes"[ \t]*:[ \t]*\[[ \t]*\r?\n', line)),
        None,
    )
    if recipe_header is None:
        raise ValueError("Expected the catalog's one-recipe-per-line layout.")
    header = lines[recipe_header]
    newline = b"\r\n" if header.endswith(b"\r\n") else b"\n"
    indent = header[:len(header) - len(header.lstrip(b" \t"))]
    output = [*lines[:recipe_header], indent + b'"BumpProfiles":' + compact(profiles) + b"," + newline, header]
    start = recipe_header + 1
    migrated = []
    for line, original in zip(lines[start:start + len(recipes)], recipes, strict=True):
        match = re.fullmatch(rb"([ \t]*)(\{.*\})(,?[ \t]*\r?\n)", line)
        if match is None or json.loads(match[2]) != original:
            raise ValueError(f"{original['Key']}: expected an intact recipe line.")
        recipe = migrate_recipe(original, counts)
        if recipe == original:
            output.append(line)
        else:
            output.append(match[1] + compact(recipe) + match[3])
            counts["changed_rows"] += 1
        migrated.append(recipe)
    output.extend(lines[start + len(recipes):])
    payload = b"".join(output)
    if json.loads(payload) != {**root, "Recipes": migrated, "BumpProfiles": profiles}:
        raise ValueError("Migration output failed catalog round-trip validation.")
    return payload, recipes, migrated, profiles


def verify_percentage_boundaries(percentages):
    comparisons = 0
    for percent in percentages:
        for target in range(1, LEGACY_QL_MAX + 1):
            minimum_percent = 100 if percent == 1 else 100 - percent
            required = (target * minimum_percent + 99) // 100
            legacy_feedback = max(1, target if percent == 1 else math.ceil(target - percent * target / 100.0))
            if max(1, required) != legacy_feedback:
                raise ValueError(f"Legacy and explicit diagnostics differ for {percent}% and QL {target}")
            for source in range(1, LEGACY_QL_MAX + 1):
                legacy = source >= target if percent == 1 else (target - float(source)) / target <= percent / 100.0
                if legacy != (source >= required):
                    raise ValueError(f"Legacy and explicit QL differ for {percent}%, {source} and {target}")
                comparisons += 1
    return comparisons


def verify_rules(before, after, profiles, counts):
    percentages = set()
    bump_limit_shapes = set()
    migrated_fields = {
        "AnyOrder", "BumpAggregation", "BumpProfile", "ClampFixedQl", "ConsumeSource", "ConsumeTarget",
        "FieldEvidence", "FixedQl", "Implant", "MaxBump", "QlRangePercent", "RelativeQl", "ResultQl", "Skills",
    }
    for old, new in zip(before, after, strict=True):
        identity = old["Key"]
        if {k: v for k, v in old.items() if k not in migrated_fields} != {
            k: v for k, v in new.items() if k not in migrated_fields
        }:
            raise ValueError(f"{identity}: changed data outside the migrated rules")
        evidence = old.get("FieldEvidence", {})
        expected_evidence = {
            ("RelativeQl" if key == "QlRangePercent" and "QlRangePercent" in old else key): value
            for key, value in evidence.items()
        }
        if new.get("FieldEvidence", {}) != expected_evidence:
            raise ValueError(f"{identity}: changed evidence classifications")
        if any(name in new for name in ("Implant", "QlRangePercent")):
            raise ValueError(f"{identity}: legacy runtime rule remains")
        if not new.get("ResultQl") or any(name not in new for name in ("ConsumeSource", "ConsumeTarget", "AnyOrder")):
            raise ValueError(f"{identity}: outcome or consumption is implicit")
        if new["ResultQl"] != old.get("ResultQl", "Target"):
            raise ValueError(f"{identity}: changed result basis")
        if new["ResultQl"] == "Fixed" and (
            new["FixedQl"] != old.get("FixedQl", 1) or new["ClampFixedQl"] != uses_extended_rules(old)
        ):
            raise ValueError(f"{identity}: changed fixed QL")
        if any(new[name] != old.get(name, False) for name in ("ConsumeSource", "ConsumeTarget", "AnyOrder")):
            raise ValueError(f"{identity}: changed ingredient consumption or direction")
        percent = old.get("QlRangePercent", 0)
        relative = old.get("RelativeQl", [])
        if percent:
            percentages.add(percent)
            complement = 100 if percent == 1 else 100 - percent
            relative = [{"Input": "Source", "Percent": complement, "Rounding": "Ceiling"}, *relative]
        if new.get("RelativeQl", []) != relative:
            raise ValueError(f"{identity}: changed relative QL rule")

        old_skills = old.get("Skills", [])
        new_skills = new.get("Skills", [])
        qualified = [
            i for i, skill in enumerate(old_skills)
            if skill["Stat"] > 0 and skill.get("PerBump", 0) > 0 and skill.get("Value", 0) <= 0
        ]
        nano_only = old.get("Implant", False) and any(old_skills[i]["Stat"] == NANO_PROGRAMMING for i in qualified)
        if nano_only:
            qualified = [i for i in qualified if old_skills[i]["Stat"] == NANO_PROGRAMMING]
        if any(
            {"QlBasis": "Target", "Rounding": "Ceiling", **{k: v for k, v in left.items() if k != "PerBump"}}
            != {k: v for k, v in right.items() if k != "PerBump"}
            or right.get("PerBump", 0) != (left.get("PerBump", 0) if i in qualified else 0)
            for i, (left, right) in enumerate(zip(old_skills, new_skills, strict=True))
        ):
            raise ValueError(f"{identity}: changed skill eligibility or bump contribution")
        counts["skill_entries_compared"] += len(old_skills)
        if qualified:
            if new.get("BumpAggregation") != "Minimum":
                raise ValueError(f"{identity}: changed skill bump aggregation")
            bump_limit_shapes.add((
                old.get("Implant", False), old.get("MaxBump", 0), new.get("BumpProfile"), new.get("MaxBump"),
            ))

    counts["relative_ql_comparisons"] = verify_percentage_boundaries(percentages)
    for implant, old_limit, profile, new_limit in bump_limit_shapes:
        for ql in range(1, LEGACY_QL_MAX + 1):
            if implant:
                # Evaluate the previous runtime formula independently from the emitted table.
                old_tier = 5 if ql >= 250 else 4 if ql >= 201 else 3 if ql >= 150 else 2 if ql >= 100 else 1 if ql >= 50 else 0
                limit = min(old_tier, old_limit) if old_limit > 0 else old_tier
            else:
                limit = max(old_limit, 0)
            actual = new_limit
            if profile:
                definition = profiles[profile]
                if definition["Basis"] != "Target":
                    raise ValueError("Bump limit basis changed.")
                tier = next(row["MaxBump"] for row in reversed(definition["Tiers"]) if ql >= row["MinQl"])
                actual = tier if actual is None else min(actual, tier)
            if limit != actual:
                raise ValueError(f"Effective QL bump cap changed at QL {ql}")
            counts["bump_cap_comparisons"] += 1


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("destination", type=Path)
    parser.add_argument("--check", action="store_true", help="Verify an existing output instead of creating it.")
    args = parser.parse_args()
    source = args.source.read_bytes()
    counts = Counter()
    payload, before, after, profiles = render(source, counts)
    verify_rules(before, after, profiles, counts)
    if args.check:
        if args.destination.read_bytes() != payload:
            raise ValueError("Existing catalog does not match a deterministic migration of the supplied source.")
    else:
        with args.destination.open("xb") as destination:
            destination.write(payload)
    print(json.dumps({
        "recipes": len(before),
        "source_sha256": hashlib.sha256(source).hexdigest(),
        "destination_sha256": hashlib.sha256(payload).hexdigest(),
        **dict(sorted(counts.items())),
    }, indent=2))


if __name__ == "__main__":
    main()
