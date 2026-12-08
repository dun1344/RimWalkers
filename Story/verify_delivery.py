"""Verify replay on owned temporary copies only; never run injection on live story.

This is an offline engineering check, not a RimWorld/Scribe/UI integration test.
"""
import copy
import hashlib
import json
import os
import subprocess
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
STORY = ROOT / "Story/Story_Milira.json"
INJECTOR = Path("E:/DSH WorkShop/_tools/inject_story_acts.py")
SIMULATOR = Path("E:/DSH WorkShop/_tools/sim_requirenode.py")


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def check():
    before = STORY.read_bytes()
    live = json.loads(before)
    base = copy.deepcopy(live)
    base["nodes"] = {
        key: node for key, node in base["nodes"].items()
        if not key.startswith(("act", "be", "ge", "choice"))
    }
    for node in ("route_ground_2", "route_care_2"):
        base["nodes"][node]["next"] = ""
    base["milestones"] = [m for m in base["milestones"] if not m["id"].startswith("m_act")]
    with tempfile.TemporaryDirectory(prefix="rimwalker-delivery-") as folder:
        target = Path(folder) / "story-copy.json"
        require(target.resolve() != STORY.resolve(), "Replay target must not be live story")
        target.write_text(json.dumps(base, ensure_ascii=True), encoding="utf-8")
        env = dict(os.environ, STORY_JSON_PATH=str(target), PYTHONIOENCODING="utf-8")
        versions = []
        for _ in range(2):
            subprocess.run([sys.executable, "-B", str(INJECTOR)], env=env,
                           capture_output=True, text=True, encoding="utf-8", check=True)
            versions.append(json.loads(target.read_text(encoding="utf-8")))
        require(versions[0] == versions[1], "Replay changed content on second execution")
        require(versions[1] == live, "Replay content differs from current story")
        ids = [m["id"] for m in versions[1]["milestones"]]
        require(len(ids) == len(set(ids)), "Duplicate milestone IDs")
        for node in versions[1]["nodes"].values():
            require("\\n" not in node.get("text", ""), "Literal node newline remains")
        for milestone in versions[1]["milestones"]:
            require("\\n" not in milestone.get("letterText", ""), "Literal letter newline remains")
    require(STORY.read_bytes() == before, "Live story bytes changed during copy replay")

    # Execute the reviewed pure-Python model with its output suppressed, then
    # assert outcomes. Supplying restored state is NOT a serialization test.
    import contextlib
    import io
    import runpy
    with contextlib.redirect_stdout(io.StringIO()):
        state = runpy.run_path(str(SIMULATOR))
    sim = state["simulate"]
    for day in (0, 7, 14, 20, 100):
        require(sim([], [], [], day) == "m_meteor", "Initial letter missing")
        require(sim([], [], ["m_meteor"], day) is None, "Chapter bypasses postponed meeting")
    require(state["ok"], "Sequential model scenario failed")
    # Postponed act 2 remains pending even after day 20; no act 3/4 yet.
    for day in (7, 14, 20, 100):
        require(sim(["act1_end"], ["m_meteor"], ["m_act2_daily"], day) is None,
                "Later chapter bypasses pending act 2")
    restored = json.loads(json.dumps({"visited": ["act1_end"],
                                     "triggered": ["m_meteor", "m_act2_daily"]}))
    require(sim(restored["visited"], restored["triggered"], [], 20) is None,
            "Supplied restored state skips act 2")
    restored["visited"].append("act2_end")
    require(sim(restored["visited"], restored["triggered"], [], 20) == "m_act3_eve",
            "Act 3 not unlocked in supplied restored state")
    print(json.dumps({"copy_replay_full_content_equal": True,
                      "copy_replay_matches_current_story": True,
                      "live_story_bytes_unchanged": True,
                      "nodes": len(live["nodes"]), "milestones": len(live["milestones"]),
                      "postponed_and_sequential_model_assertions": "PASS",
                      "state_roundtrip": "Python JSON only; NOT RimWorld Scribe",
                      "story_sha256": hashlib.sha256(before).hexdigest()}, indent=2))


if __name__ == "__main__":
    check()
