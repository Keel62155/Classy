#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Summarize explicitly identified frame intervals; never infer real FPS from FG output."""
import argparse
import csv
import json
import math
from pathlib import Path


def percentile(values, fraction):
    ordered = sorted(values)
    position = (len(ordered) - 1) * fraction
    lo = int(position)
    hi = min(lo + 1, len(ordered) - 1)
    return ordered[lo] + (ordered[hi] - ordered[lo]) * (position - lo)


def summarize(intervals):
    if not intervals or any(not math.isfinite(x) or x <= 0 for x in intervals):
        raise ValueError("Frame intervals must be finite, positive and nonempty")
    worst = sorted(intervals, reverse=True)[:max(1, math.ceil(len(intervals) * .01))]
    return {
        "frames": len(intervals), "duration_seconds": sum(intervals) / 1000,
        "average_fps": 1000 * len(intervals) / sum(intervals),
        "one_percent_low_fps": 1000 * len(worst) / sum(worst),
        "p95_ms": percentile(intervals, .95), "p99_ms": percentile(intervals, .99),
        "one_percent_low_definition": "reciprocal of mean slowest ceil(1%) frame intervals",
    }


def read_intervals(path, column, filters):
    kept, rejected = [], 0
    with path.open(encoding="utf-8-sig", newline="") as stream:
        reader = csv.DictReader(stream)
        required = {column, *filters}
        if not required.issubset(reader.fieldnames or []):
            raise ValueError("Missing CSV columns: " + ", ".join(sorted(required - set(reader.fieldnames or []))))
        for row in reader:
            if any(row[key] != value for key, value in filters.items()):
                continue
            try:
                value = float(row[column])
            except (ValueError, TypeError):
                rejected += 1
                continue
            if not math.isfinite(value) or value <= 0:
                rejected += 1
                continue
            kept.append(value)
    return kept, rejected


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("csv", type=Path)
    parser.add_argument("--column", required=True, help="Explicit millisecond interval column")
    parser.add_argument("--cadence", required=True, choices=["title", "displayed"])
    parser.add_argument("--fg", required=True, choices=["off", "dlss2x", "mfg", "fsr", "optical-flow"])
    parser.add_argument("--filter", action="append", default=[], metavar="COLUMN=VALUE")
    parser.add_argument("--label", required=True)
    parser.add_argument("--out", type=Path)
    args = parser.parse_args()
    filters = {}
    for item in args.filter:
        key, sep, value = item.partition("=")
        if not sep or not key:
            parser.error("--filter requires COLUMN=VALUE")
        filters[key] = value
    intervals, rejected = read_intervals(args.csv, args.column, filters)
    result = {"label": args.label, "cadence": args.cadence, "fg": args.fg,
              "interval_column": args.column, "filters": filters, "invalid_rows": rejected,
              **summarize(intervals)}
    # Naming deliberately follows the user's explicit cadence. Displayed counts
    # cannot establish retention or be relabelled title/real by dividing by 2.
    result["fps_counter"] = "real/title" if args.cadence == "title" else "displayed (may include generated)"
    text = json.dumps(result, indent=2, allow_nan=False) + "\n"
    if args.out:
        args.out.write_text(text, encoding="utf-8")
    print(text, end="")


if __name__ == "__main__":
    main()
