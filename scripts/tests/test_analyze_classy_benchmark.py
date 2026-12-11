# SPDX-License-Identifier: GPL-3.0-or-later
import importlib.util
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location("benchmark", Path(__file__).parents[1] / "analyze-classy-benchmark.py")
benchmark = importlib.util.module_from_spec(spec)
spec.loader.exec_module(benchmark)


class BenchmarkTests(unittest.TestCase):
    def test_weighted_fps_and_low_are_not_mean_instantaneous_fps(self):
        result = benchmark.summarize([10.] * 198 + [50., 150.])
        self.assertAlmostEqual(result["average_fps"], 200000 / 2180)
        self.assertEqual(result["one_percent_low_fps"], 10.)
        self.assertAlmostEqual(result["p99_ms"], 10.4)

    def test_invalid_and_empty_captures_cannot_pass(self):
        for intervals in [[], [0.], [-1.], [float("nan")], [float("inf")]]:
            with self.assertRaises(ValueError):
                benchmark.summarize(intervals)

    def test_filter_separates_application_and_generated_rows(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "capture.csv"
            path.write_text("FrameType,Interval\nApplication,40\nGenerated,20\nApplication,NaN\nApplication,50\n", encoding="utf-8")
            values, invalid = benchmark.read_intervals(path, "Interval", {"FrameType": "Application"})
            self.assertEqual(values, [40., 50.])
            self.assertEqual(invalid, 1)
            with self.assertRaises(ValueError):
                benchmark.read_intervals(path, "Unknown", {})


if __name__ == "__main__":
    unittest.main()
