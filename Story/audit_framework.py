"""Read-only graph/asset audit. Run with Python 3; no RimWorld runtime required."""
import json
import re
import sys
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CG_ANCHORS = {
    "act1_cure_04": "Story/cg_treatment",
    "act2_rain_06": "Story/cg_rain_hold",
    "act3_night_05": "Story/cg_promise",
    "be1_end_03": "Story/cg_be1_hero_death",
    "be2_end_03": "Story/cg_be2_heroine_fade",
    "ge_end_05": "Story/cg_ge_dawn",
}

def unique_dict(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError("Duplicate JSON key: " + key)
        result[key] = value
    return result


def main():
    data = json.loads((ROOT / "Story/Story_Milira.json").read_text(encoding="utf-8-sig"), object_pairs_hook=unique_dict)
    nodes = data["nodes"]
    manifest = (ROOT / "Story/CG_MANIFEST.md").read_text(encoding="utf-8-sig")
    errors = []
    edges = {}
    usage = defaultdict(list)
    newlines = defaultdict(int)
    for key, node in nodes.items():
        choices = node.get("choices", [])
        edges[key] = [c.get("next", "") for c in choices] if choices else [node.get("next", "")]
        for target in edges[key]:
            if target and target not in nodes:
                errors.append("Broken edge: " + key + " -> " + target)
        for field in ("background", "portrait"):
            resource = node.get(field)
            if resource:
                usage[resource].append(key)
                if "`" + resource + "`" not in manifest:
                    errors.append("Unregistered asset: " + resource)
        text = node.get("text", "")
        newlines["actual_newline_nodes"] += int("\n" in text)
        newlines["literal_slash_n_nodes"] += int("\\n" in text)
        newlines["double_slash_n_nodes"] += int("\\\\n" in text)
    milestones = data.get("milestones", [])
    milestone_ids = [m.get("id") for m in milestones]
    if len(milestone_ids) != len(set(milestone_ids)):
        errors.append("Duplicate milestone IDs")
    expected_prerequisites = {
        "m_act2_daily": ("act2_01", "act1_end", 7),
        "m_act3_eve": ("act3_01", "act2_end", 14),
        "m_act4_final": ("act4_01", "act3_end", 20),
    }
    by_id = {m.get("id"): m for m in milestones}
    for milestone_id, (target, required, day) in expected_prerequisites.items():
        mile = by_id.get(milestone_id, {})
        condition = mile.get("condition", {})
        if mile.get("node") != target or mile.get("requireNode") != required:
            errors.append("Chapter prerequisite mismatch: " + milestone_id)
        if condition.get("type") != "daysPassed" or condition.get("value") != day:
            errors.append("Chapter day threshold mismatch: " + milestone_id)
    for mile in milestones:
        required = mile.get("requireNode")
        if required and required not in nodes:
            errors.append("Missing prerequisite node: " + str(required))
        if "\\n" in mile.get("letterText", ""):
            errors.append("Literal newline escape in letter: " + str(mile.get("id")))
    if newlines["literal_slash_n_nodes"]:
        errors.append("Literal newline escapes remain in node text")
    roots = [data.get("startNode"), data.get("prologueStart")]
    roots += [m.get("node") for m in milestones]
    seen = set()
    def visit(key):
        if not key or key in seen:
            return
        if key not in nodes:
            errors.append("Missing root: " + key)
            return
        seen.add(key)
        for target in edges[key]:
            visit(target)
    for root in roots:
        visit(root)
    orphaned = sorted(set(nodes) - seen)
    if orphaned:
        errors.append("Orphaned nodes: " + ", ".join(orphaned))
    colors = {}
    def cycle(key):
        if colors.get(key) == 1:
            errors.append("Cycle at " + key)
            return
        if colors.get(key) == 2 or key not in nodes:
            return
        colors[key] = 1
        for target in edges[key]:
            if target:
                cycle(target)
        colors[key] = 2
    for key in nodes:
        cycle(key)
    ending_reach = {}
    for choice in nodes["choice_climax"]["choices"]:
        branch_seen = set()
        stack = [choice["next"]]
        while stack:
            key = stack.pop()
            if key in branch_seen or key not in nodes:
                continue
            branch_seen.add(key)
            stack.extend(target for target in edges[key] if target)
        ending_reach[choice["next"]] = sorted(key for key in branch_seen if not any(edges[key]))
    expected_endings = {"be1_start": ["be1_end"], "be2_start": ["be2_end"], "ge_start": ["ge_end"]}
    if ending_reach != expected_endings:
        errors.append("Unexpected ending reachability")
    for key, resource in CG_ANCHORS.items():
        if nodes.get(key, {}).get("background") != resource:
            errors.append("CG anchor mismatch: " + key)
        rows = [row for row in manifest.splitlines() if row.startswith("|") and "`" + resource + "`" in row]
        if not any("`" + key + "`" in row for row in rows):
            errors.append("CG manifest anchor mismatch: " + key)
    registered = {}
    for row in manifest.splitlines():
        columns = [c.strip() for c in row.split("|")]
        if len(columns) < 6:
            continue
        if columns[1] in ("背景", "立绘"):
            resource_tokens = re.findall(r"`([^`]+)`", columns[2])
            bound = re.findall(r"`([^`]+)`", columns[4])
            file_tokens = re.findall(r"`([^`]+)`", columns[3])
        elif columns[2] == "CG":
            resource_tokens = re.findall(r"`([^`]+)`", columns[3])
            bound = re.findall(r"`([^`]+)`", columns[5])
            file_tokens = re.findall(r"`([^`]+)`", columns[4])
        else:
            continue
        if len(resource_tokens) != 1:
            errors.append("Malformed manifest resource row")
            continue
        resource = resource_tokens[0]
        if resource in registered:
            errors.append("Duplicate manifest resource: " + resource)
        registered[resource] = set(bound)
        if file_tokens != ["Textures/" + resource + ".png"]:
            errors.append("Wrong manifest file path: " + resource)
    if set(registered) != set(usage):
        errors.append("Manifest/JSON asset sets differ")
    for resource in set(registered) | set(usage):
        if registered.get(resource, set()) != set(usage.get(resource, [])):
            errors.append("Manifest/JSON node sets differ: " + resource)
    summary = {
        "nodes": len(nodes),
        "milestones": [{"id": m["id"], "node": m.get("node"), "requireNode": m.get("requireNode"), "condition": m.get("condition")} for m in milestones],
        "choices": [key for key, value in nodes.items() if value.get("choices")],
        "terminals": [key for key in nodes if not any(edges[key])],
        "ending_reach": ending_reach,
        "assets": [{"resource": resource, "present": (ROOT / ("Textures/" + resource + ".png")).is_file(), "nodes": keys} for resource, keys in sorted(usage.items())],
        "newline_counts": dict(newlines),
        "newline_samples": {key: nodes[key]["text"] for key in ("route_ground", "act1_03", "ge_end")},
        "errors": errors,
        "scope": "Static graph and asset registration only; NOT a test of in-game chapter sequencing or rendering.",
    }
    if "--full" not in sys.argv:
        summary["assets"] = [{"resource": a["resource"], "present": a["present"], "node_count": len(a["nodes"])} for a in summary["assets"]]
        summary.pop("newline_samples")
    print(json.dumps(summary, ensure_ascii=True, indent=2))
    return 1 if errors else 0

if __name__ == "__main__":
    raise SystemExit(main())
