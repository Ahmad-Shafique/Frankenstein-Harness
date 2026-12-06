import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "scripts"))
from roles import resolve, selection


class RoleTests(unittest.TestCase):
    def test_independent_rankings_and_effort_scales(self):
        best = {"id": "planner", "levels": ["low", "medium", "high", "extra", "max"]}
        small = {"id": "workhorse", "levels": ["lite", "normal", "deep"]}
        catalog = dict(planners_best_first=[best, small], workhorses_lowest_first=[small, best])
        roles = resolve(catalog, "high")
        self.assertEqual([(v["model"], v["effort"]) for v in roles.values()],
                         [("planner", "max"), ("planner", "medium"),
                          ("workhorse", "normal"), ("workhorse", "deep")])

    def test_three_levels_two_levels_and_named_alias(self):
        for levels, expected in [(["a", "b", "c"], "b"), (["low", "high"], "high"),
                                 (["min", "mid", "strong", "max"], "mid")]:
            model = dict(id="test", levels=levels)
            if len(levels) == 4:
                model["medium"] = "mid"
            self.assertEqual(selection(model, "medium")["effort"], expected)

    def test_fixed_effort_is_flagged_and_missing_data_rejected(self):
        model = dict(id="test", levels=["fixed"])
        roles = resolve(dict(planners_best_first=[model], workhorses_lowest_first=[]))
        self.assertTrue(roles["strategist"]["fixed"])
        self.assertNotIn("executor", roles)
        with self.assertRaises(ValueError):
            selection(dict(id="test", levels=[]), "medium")

    def test_native_case_and_invalid_alias_order(self):
        model = dict(id="m", levels=["Low", "Medium", "High", "Max"])
        self.assertEqual(selection(model, "medium")["effort"], "Medium")
        self.assertEqual(selection(model, "high")["effort"], "High")
        with self.assertRaises(ValueError):
            selection(dict(id="m", levels=list("abcd"), medium="d", high="a"), "high")
