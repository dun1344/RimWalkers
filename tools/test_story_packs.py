"""在临时目录运行真实校验器，覆盖多剧本绑定和单文件模式。"""
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest


class StoryPackTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        tools = self.root / "tools"
        tools.mkdir()
        shutil.copyfile(Path(__file__).with_name("check_story.py"), tools / "check_story.py")
        scenarios = self.root / "Defs" / "Scenarios"
        scenarios.mkdir(parents=True)
        (scenarios / "examples.xml").write_text(
            "<Defs><ScenarioDef><defName>First</defName></ScenarioDef>"
            "<ScenarioDef><defName>Second</defName></ScenarioDef></Defs>", encoding="utf-8")
        self.first = self.pack("first", "First")

    def pack(self, pack_id, scenario, story_id=None):
        folder = self.root / "Story" / "packs" / pack_id
        folder.mkdir(parents=True)
        meta = dict(id=pack_id, name=pack_id, scenarioDefName=scenario, story="story.json")
        story = dict(id=story_id or pack_id, title=pack_id, startNode="opening",
                     nodes={"opening": {"text": "序章"}}, milestones=[])
        (folder / "pack.json").write_text(json.dumps(meta), encoding="utf-8")
        path = folder / "story.json"
        path.write_text(json.dumps(story), encoding="utf-8")
        return path

    def check(self, *args, error=None):
        run = subprocess.run([sys.executable, "tools/check_story.py", *args],
                             cwd=self.root, capture_output=True, encoding="utf-8")
        self.assertEqual(run.returncode, 1 if error else 0, run.stdout + run.stderr)
        if error:
            self.assertIn(error, run.stdout)

    def test_two_independent_packs(self):
        self.pack("second", "Second")
        self.check()

    def test_conflicting_scenario(self):
        self.pack("second", "First")
        self.check(error="scenarioDefName")

    def test_conflicting_pack_ids_ignore_case(self):
        other = self.pack("second", "Second", "FIRST")
        meta = other.with_name("pack.json")
        data = json.loads(meta.read_text(encoding="utf-8"))
        data["id"] = "FIRST"
        meta.write_text(json.dumps(data), encoding="utf-8")
        self.check(error="pack id=")

    def test_story_id_must_match(self):
        self.pack("second", "Second", "first")
        self.check(error="正文 id=")

    def test_missing_story_id(self):
        data = json.loads(self.first.read_text(encoding="utf-8"))
        del data["id"]
        self.first.write_text(json.dumps(data), encoding="utf-8")
        self.check(error="正文 id=")

    def test_standalone_does_not_check_other_packs(self):
        self.pack("second", "First")
        self.check("--path", str(self.first))


if __name__ == "__main__":
    unittest.main()
