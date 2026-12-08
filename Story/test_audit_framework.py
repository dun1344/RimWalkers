"""Audit regression tests; in-memory fixtures only, no story writes or game runtime."""
import contextlib
import copy
import io
import json
import unittest
from pathlib import Path
from unittest.mock import patch

import audit_framework as audit


class AuditRegressionTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.data = json.loads((audit.ROOT / "Story/Story_Milira.json").read_text(encoding="utf-8"))

    def run_audit(self, data):
        original = Path.read_text

        def read_fixture(path, *args, **kwargs):
            if path == audit.ROOT / "Story/Story_Milira.json":
                return json.dumps(data, ensure_ascii=True)
            return original(path, *args, **kwargs)

        output = io.StringIO()
        with patch.object(Path, "read_text", read_fixture), contextlib.redirect_stdout(output):
            code = audit.main()
        return code, json.loads(output.getvalue())["errors"]

    def test_current_story_passes(self):
        code, errors = self.run_audit(self.data)
        self.assertEqual((code, errors), (0, []))

    def test_missing_prerequisite_fails(self):
        data = copy.deepcopy(self.data)
        data["milestones"][1].pop("requireNode")
        code, errors = self.run_audit(data)
        self.assertEqual(code, 1)
        self.assertIn("Chapter prerequisite mismatch: m_act2_daily", errors)

    def test_duplicate_milestone_fails(self):
        data = copy.deepcopy(self.data)
        data["milestones"].append(copy.deepcopy(data["milestones"][1]))
        code, errors = self.run_audit(data)
        self.assertEqual(code, 1)
        self.assertIn("Duplicate milestone IDs", errors)

    def test_literal_node_newline_fails(self):
        data = copy.deepcopy(self.data)
        data["nodes"]["act1_03"]["text"] += "\\n"
        code, errors = self.run_audit(data)
        self.assertEqual(code, 1)
        self.assertIn("Literal newline escapes remain in node text", errors)

    def test_literal_letter_newline_fails(self):
        data = copy.deepcopy(self.data)
        data["milestones"][1]["letterText"] += "\\n"
        code, errors = self.run_audit(data)
        self.assertEqual(code, 1)
        self.assertIn("Literal newline escape in letter: m_act2_daily", errors)

    def test_wrong_day_threshold_fails(self):
        data = copy.deepcopy(self.data)
        data["milestones"][2]["condition"]["value"] = 1
        code, errors = self.run_audit(data)
        self.assertEqual(code, 1)
        self.assertIn("Chapter day threshold mismatch: m_act3_eve", errors)


if __name__ == "__main__":
    unittest.main()
