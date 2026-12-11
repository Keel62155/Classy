# SPDX-License-Identifier: GPL-3.0-or-later
"""Analyze native *application* present windows. Never synthesize generated FPS.

Native release logs report P99 for each approximately five-second window, not
raw intervals. We report those windows, not a fabricated capture-wide P99.
"""
import argparse
import datetime as dt
import json
from pathlib import Path
import re
import statistics


def utc(text):
    return dt.datetime.fromisoformat(text.replace("Z", "+00:00"))


def parse(text):
    rows, timing = [], None
    for line in text.splitlines():
        stamp = re.search(r"\d{4}-\d\d-\d\dT[\d:.]+Z", line)
        if not stamp:
            continue
        end = utc(stamp.group())
        interval = re.search(r"times between presents over (\d+) frames: shortest ([\d.]+) ms, median ([\d.]+), 95th percentile ([\d.]+), 99th ([\d.]+), longest ([\d.]+)", line)
        if interval:
            timing = (end, [float(x) for x in interval.groups()])
        headline = re.search(r"([\d.]+) fps, ([\d.]+) ms/frame \(([\d.]+) ms preparing: copies ([\d.]+) ms ([\d.]+) MB; ([\d.]+) ms on the GPU; ([\d.]+) ms copying back ([\d.]+) MB\), ([\d.]+) draws/frame; dropped per frame: ([\d.]+).*?, ([\d.]+) indirect executions; the card about ([\d.]+)% busy", line)
        if not headline or timing is None or abs((end-timing[0]).total_seconds()) > 1:
            continue
        fps, ms, prep, copies, copy_mb, wait, back, back_mb, draws, dropped, indirect, busy = map(float, headline.groups())
        n, shortest, median, p95, p99, longest = timing[1]
        if fps <= 0:
            continue
        start = end-dt.timedelta(seconds=n/fps)
        rows.append(dict(start=start.isoformat(), end=end.isoformat(), frames=int(n), fps=fps,
                         approximate_seconds=n/fps, median_ms=median, p95_ms=p95, p99_ms=p99,
                         longest_ms=longest, prep_ms=prep, submission_wait_ms=wait,
                         copies_ms=copies, copyback_ms=back, draws=draws,
                         dropped_draws=dropped, dropped_indirect=indirect, busy_percent=busy))
        timing = None
    return rows


def select(rows, since, until):
    # Require the entire application-present window inside the visually
    # verified capture, not a loading/menu window that merely ends inside it.
    return [r for r in rows if utc(r["start"]) >= since and utc(r["end"]) <= until and r["draws"] >= 500]


def summarize(rows):
    if len(rows) < 2:
        raise ValueError("Insufficient full gameplay windows; do not substitute menu FPS")
    seconds = sum(r["approximate_seconds"] for r in rows)
    frames = sum(r["frames"] for r in rows)
    return dict(window_count=len(rows), application_frames=frames, approximate_seconds=seconds,
                application_fps=frames/seconds,
                mean_cpu_preparation_ms=sum(r["prep_ms"]*r["frames"] for r in rows)/frames,
                mean_submission_wait_ms=sum(r["submission_wait_ms"]*r["frames"] for r in rows)/frames,
                mean_copyback_ms=sum(r["copyback_ms"]*r["frames"] for r in rows)/frames,
                window_p99_median_ms=statistics.median(r["p99_ms"] for r in rows),
                window_p99_worst_ms=max(r["p99_ms"] for r in rows),
                capture_wide_p99="Unavailable without raw frame intervals",
                generated_fps="Not measured", displayed_fps="Not measured", windows=rows)


def selftest():
    source = "2026-12-11T12:00:05.000000Z INFO: times between presents over 100 frames: shortest 30.0 ms, median 50.0, 95th percentile 60.0, 99th 75.0, longest 90.0\n2026-12-11T12:00:05.000001Z INFO: 20.0 fps, 50.0 ms/frame (6.0 ms preparing: copies 0.1 ms 0.3 MB; 0.2 ms on the GPU; 0.1 ms copying back 0.0 MB), 5000 draws/frame; dropped per frame: 0 without a host pipeline (0 being made), 0 indirect executions; the card about 90% busy\n"
    rows = parse(source)
    assert len(rows) == 1 and rows[0]["frames"] == 100 and rows[0]["p99_ms"] == 75
    assert not select(rows, utc("2026-12-11T12:00:01Z"), utc("2026-12-11T12:00:06Z"))
    assert not select([dict(rows[0], draws=1)], utc("2026-12-11T11:59:59Z"), utc("2026-12-11T12:00:06Z"))
    result = summarize(rows*2)
    assert result["application_fps"] == 20 and result["generated_fps"] == "Not measured"
    print("PASS: native parsing, partial-window exclusion, menu rejection, application-only FPS")


if __name__ == "__main__":
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--selftest", action="store_true")
    ap.add_argument("--log", type=Path)
    ap.add_argument("--since")
    ap.add_argument("--until")
    ap.add_argument("--capture-summary", type=Path, help="Use exact UTC strings without shell date coercion")
    ap.add_argument("--trim-start", type=float, default=0, help="Equal settling interval discarded from both captures")
    ap.add_argument("--out", type=Path)
    args = ap.parse_args()
    if args.selftest:
        selftest()
    else:
        if args.capture_summary:
            capture = json.loads(args.capture_summary.read_text(encoding="utf-8-sig"))
            args.since, args.until = capture["StartUtc"], capture["EndUtc"]
        since = utc(args.since)+dt.timedelta(seconds=args.trim_start)
        result = summarize(select(parse(args.log.read_text(encoding="utf-8-sig", errors="replace")), since, utc(args.until)))
        result.update(selection_start_utc=since.isoformat(), selection_end_utc=args.until, discarded_initial_seconds=args.trim_start)
        args.out.write_text(json.dumps(result, indent=2)+"\n", encoding="utf-8")
        print(json.dumps({k:v for k,v in result.items() if k != "windows"}, indent=2))
