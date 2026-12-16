"""Regressions for map selection and the independent referee."""
import unittest
from stress import board_groups, evaluate, ids_checked, sample


class StressTests(unittest.TestCase):
    def test_coverage(self):
        ids = sample(316, 6000)
        self.assertEqual(len(set(ids)), 12000)
        self.assertEqual(["A"+x for x in ids[:6000]], ids[6000:])
        self.assertEqual(sample(316, 24)[24:], ids[6000:6024])
        for variant in range(12):
            self.assertEqual(500, sum(int(x[1:])%12 == variant for x in ids[6000:]))

    def test_ids(self):
        self.assertEqual(ids_checked(["1", "A1"]), ["1", "A1"])
        for ids in (["1", "1"], ["0"], ["A-42"], ["01"], ["A1000000000"], [".."]):
            with self.assertRaises(ValueError):
                ids_checked(ids)
        self.assertEqual(list(board_groups(["A3","4","6","A7"])), [["4","6"],["A3","A7"]])

    def test_referee(self):
        good = dict(driver="C++ OpenCV / LA464", status="done", phase="Done", pieces="18",
                    presses="6", beacons="6", T2="0", T3="0", T4="0",
                    dark_before="0|1|0|1|0|0", dark_pending="0", dark_total="2")
        def score(audit=("5","0"), **kwargs):
            return evaluate(dict(good, **kwargs), dict(samples="100",status="Done"), audit)
        self.assertEqual(score(), "done")
        self.assertEqual(score(dark_before="0|2|0|0|0|0"), "dark")
        self.assertEqual(score(dark_before="0|2|0|0|0|0", T4="30"), "T4")
        self.assertEqual(score(T3="30"), "T3")
        self.assertEqual(score(status="timeout", phase="Exit"), "Exit")
        self.assertEqual(score(("1","1")), "vision")
        self.assertEqual(score(("0","0")), "vision")
        self.assertIn("presses", score(presses="5"))
