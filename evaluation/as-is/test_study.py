"""Run with python -m unittest discover -s evaluation/as-is -v."""
import random
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

from app import Store
from evaluate import markdown, results
from select_cases import GROUPS, available, select_cases
from workflow import lookup, new_run, update, view


class StudyTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.store = Store(Path(self.temp.name))
        self.run = new_run(False, "V01", "AB", "CD")
        self.clock = 0

    def step(self, action, seconds=1, **fields):
        self.clock += seconds * 1000
        update(self.run, dict(action=action, fields=fields), self.clock)

    def registry(self, insurance="AO"):
        self.step("start")
        self.step("next")
        self.step("next", insurance=insurance)

    def test_stratified_selection(self):
        sample = select_cases(random.Random(5))
        self.assertEqual(len(set(sample)), 12)
        self.assertTrue(set(sample) <= set(available("held-out")))
        self.assertTrue({"V31", "V32", "V35", "V36"} <= set(sample))
        for low, high in GROUPS:
            self.assertEqual(sum(low <= int(c[1:]) <= high for c in sample), 2)

    def test_no_held_out_practice_or_report_during_measurement(self):
        with self.assertRaises(ValueError):
            new_run(False, "V32", "a", "b")
        with self.assertRaises(ValueError):
            new_run(False, "V01", " A ", "a")
        with self.assertRaises(ValueError):
            results(self.run)
        self.step("start")
        with self.assertRaises(ValueError):
            self.step("finish", total="1")

    def test_handoff_pause_and_rejection(self):
        self.registry("AO+KASKO")
        with self.assertRaises(ValueError):
            self.step("next", checks="primerjava", risk="ne")
        self.step("handoff", checks="primerjava", risk="ne")
        self.assertNotIn("docs", view(self.run))
        self.step("resume", 700)
        self.step("pause", 7)
        self.step("resume", 900)
        self.step("decide", 3, decision="zavrni_neveljavno", opinion="test")
        row = results(self.run)[0]
        self.assertEqual((row["technician"], row["agentSeconds"], row["activeSeconds"]), (10, 4, 14))
        self.assertFalse(row["correctPremium"])
        self.assertEqual(row["outcome"], "ZAVRNJENA_NEVELJAVNA")

    def test_two_handoffs(self):
        self.run = new_run(False, "V04", "a", "b")
        self.registry("AO+KASKO")
        self.step("handoff", checks="test", risk="ne")
        self.step("resume", 20)
        self.step("decide", 11, decision="potrdi", opinion="test")
        self.assertEqual(view(self.run)["status"], "handoff")
        self.step("resume", 30)
        self.step("next", 5, ao="225,50", casco="632.4")
        self.step("finish", 4, offerAo="225.50", offerCasco="632,40", total="857,90",
                  recipient="a", car="b", coverage="AO+KASKO", message="c")
        row = results(self.run)[0]
        self.assertTrue(row["correctPremium"])
        self.assertEqual(row["activeSeconds"], 23)
        self.assertEqual(row["technician"], 11)
        self.assertIn("dosežen", markdown([row], True, {"V04": 9}))
        with self.assertRaises(ValueError):
            markdown([row], True, {"V01": 0})

    def test_late_documents_are_hidden(self):
        self.run = new_run(False, "V09", "a", "b")
        self.step("start")
        self.assertEqual(len(view(self.run)["docs"]), 3)
        update(self.run, {"action":"request", "reason":"datum"}, 2000)
        self.assertEqual(view(self.run)["docs"][-1]["name"], "sporocilo.txt")
        self.assertEqual(view(self.run)["elapsed"], 1000)

    def test_supplement_limit(self):
        self.run = new_run(False, "V14", "a", "b")
        self.step("start")
        for i in range(3):
            update(self.run, {"action":"request", "reason":"fotografija"}, 2000+i)
        with self.assertRaises(ValueError):
            update(self.run, {"action":"request", "reason":"fotografija"}, 3000)

    def test_search_is_manual(self):
        self.assertEqual(lookup("vehicle", "lj 11-taa"), lookup("vehicle", "SIM00000000000001"))
        self.assertIn("Škoda Octavia", lookup("catalog", "octavia"))
        self.assertIn("S-1001", lookup("claims", "S-1001"))
        self.assertFalse(lookup("claims", "unknown"))

    def test_save_reload_and_version_guard(self):
        s = self.store.api("/api/new", dict(formal=False, practice="V01", agent="a", technician="b"))
        action = dict(key=s["key"], revision=0, action="start")
        self.store.api("/api/action", action)
        with self.assertRaises(ValueError):
            self.store.api("/api/action", action)
        self.store.api("/api/action", dict(action, revision=1, action="save", fields={"notes":"čšž"}))
        self.assertEqual(self.store.api("/api/load", s)["fields"]["notes"], "čšž")
        for path in ("/export/"+s["key"]+"/record.json", "/doc/"+s["key"]+"/1-0", "/doc/../1"):
            with self.assertRaises(ValueError):
                self.store.file(path)

    def test_transcription_and_tariff(self):
        self.step("start")
        self.step("next")
        self.step("next", insurance="AO", vin="SIM00000000000001", registration="lj11-taa",
                  make="RENAULT", model="Clio", first="2019-06-10", power="55", birth="1981-02-03",
                  license="1999-05-20", claims="0", **{"class":"8"})
        self.step("next", checks="OK", risk="ne")
        self.step("next", ao="154", casco="0")
        self.step("finish", offerAo="153.99", offerCasco="0", total="154", recipient="a",
                  car="b", coverage="AO", message="c")
        row = results(self.run)[0]
        self.assertEqual(row["correctFields"], 11)
        self.assertFalse(row["correctPremium"])

    def test_blind_series_with_synthetic_documents(self):
        # Synthetic folders prevent reading any real held-out documents during tests.
        docs = Path(self.temp.name) / "fake"
        sample = select_cases(random.Random(3))
        for code in sample:
            d = docs / "held-out" / code / "submission"
            d.mkdir(parents=True)
            (d / "vloga.txt").write_text("test", encoding="utf-8")
        with patch("workflow.DOCS", docs), patch("workflow.select_cases", return_value=sample):
            params = dict(formal=True, agent="AB", technician="CD")
            resp = self.store.api("/api/new", params)
            with self.assertRaises(ValueError):
                self.store.api("/api/new", params)
            for i, code in enumerate(sample):
                self.assertEqual(resp["done"], i)
                self.assertNotIn("rows", resp)
                resp = self.store.api("/api/action", dict(key="study", revision=resp["revision"], action="start"))
                self.assertEqual(len(resp["docs"]), 2 if code == "V32" else 1)
                self.assertFalse({"id", "order", "expected", "group", "fieldsExpected"} & resp.keys())
                resp = self.store.api("/api/action", dict(key="study", revision=resp["revision"],
                                                          action="request", reason="test"))
            self.assertTrue(resp["finished"])
            self.assertEqual(len(resp["rows"]), 12)
            for name in ("record.json", "report.md", "metrics.csv"):
                self.assertTrue(self.store.file("/export/study/"+name)[0].is_file())
            with self.assertRaises(ValueError):
                self.store.api("/api/action", dict(key="study", revision=resp["revision"], action="start"))

    def test_no_response_or_pending(self):
        with patch("workflow.DOCS", Path(self.temp.name)):
            for code, outcome in (("V13","ZAPRTA_NEPOPOLNA"), ("V15","CAKA_DOPOLNITEV")):
                self.run["order"] = [code]
                self.run["cases"] = []
                self.step("start")
                update(self.run, {"action":"request", "reason":"test"}, self.clock+1000)
                self.assertEqual(self.run["cases"][-1]["outcome"],outcome)


if __name__ == "__main__":
    unittest.main()
