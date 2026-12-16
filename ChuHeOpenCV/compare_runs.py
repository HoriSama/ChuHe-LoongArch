"""Pair F4 runs by map seed. Accept both local and LA464 results."""
import csv
import json
from urllib.parse import quote
from pathlib import Path
from statistics import mean
import sys

ROOT = Path(__file__).resolve().parent
LOG = ROOT / "Logs"
metrics = ("elapsed_s", "explore_s", "collect_s", "score_s", "distance_m")

def read(paths, driver):
    data = {}
    for path in paths:
        with path.open(encoding="utf-8-sig") as f:
            for r in csv.DictReader(f):
                seed = int(r["seed"])
                if seed in data or r["driver"] != driver:
                    raise ValueError((path, seed, r["driver"]))
                if (r["status"] != "done" or r["beacons"] != r["presses"]
                        or any(float(r[k]) for k in ("T2", "T3", "T4"))):
                    raise ValueError(("review failed or penalized run before comparing", path, seed))
                data[seed] = r
    return data

def compare(driver, name, board, reports):
    previous = read([LOG / f"{key}-{driver}.csv" for key in ("before", "held-before")], driver)
    latest = read([LOG / f"{name}-{driver}.csv"], driver)
    line = next(x for x in board.splitlines() if x.startswith(driver+" "))
    results = Path(line.split(" ", 2)[2])
    if not results.exists():
        results = ROOT / "Build" / "Captures" / "Batch" / results.parent.name / "results.csv"
    reports[driver] = "../" + quote(results.with_name("report.html").relative_to(ROOT).as_posix())
    guest = read([results], driver+" / LA464")
    if not previous or previous.keys() != latest.keys() or previous.keys() != guest.keys():
        raise ValueError("Unpaired seeds")
    rows = []
    for seed in sorted(previous):
        entries = [table[seed] for table in (previous, latest, guest)]
        if len({(r["pieces"], r["beacons"]) for r in entries}) != 1:
            raise ValueError(("field mismatch", seed))
        row = dict(driver=driver, seed=seed)
        for metric in metrics:
            a, b, c = [float(r[metric]) for r in entries]
            row.update({f"before_{metric}": a, f"after_{metric}": b,
                        f"saved_{metric}": round(a-b, 3), f"LA464_{metric}": c})
        rows.append(row)
    print(driver, len(rows), "paired, penalty-free. LA464", results.parent.name)
    print("metric            before   after   saved     pct     LA464  faster  worst seed & change")
    for metric in metrics:
        a,b,delta,c = [mean(r[f"{prefix}_{metric}"] for r in rows)
                       for prefix in ("before","after","saved","LA464")]
        wins = sum(r["saved_"+metric] > 0 for r in rows)
        worst = min(rows,key=lambda r:r["saved_"+metric])
        print(f"{metric:14} {a:8.2f} {b:7.2f} {delta:7.2f} {100*delta/a:6.2f}% {c:8.2f} {wins:5}   {worst['seed']} {worst['saved_'+metric]:+.2f}")
    return rows

if __name__ == "__main__":
    name = sys.argv[1] if len(sys.argv)>1 else "final12"
    raw = (LOG / f"{name}-board.txt").read_bytes()
    # Windows PowerShell redirects native command output as UTF-16 by default.
    board = raw.decode("utf-16" if raw[:2] in (b"\xff\xfe", b"\xfe\xff") else "utf-8-sig")
    if "BOARD_SERIES_PASS" not in board:
        raise ValueError("LA464 batch has not passed")
    reports = {}
    rows = [r for driver in ("C#", "OpenCV") for r in compare(driver,name,board,reports)]
    with (LOG / f"{name}-paired.csv").open("w", newline="", encoding="utf-8-sig") as f:
        out = csv.DictWriter(f, fieldnames=list(rows[0]))
        out.writeheader()
        out.writerows(rows)
    page = (ROOT / "Tests/comparison.html").read_text(encoding="utf-8")
    page = page.replace("__DATA__", json.dumps(rows)).replace("__CSV__", quote(f"{name}-paired.csv"))
    page = page.replace("__CS__", reports["C#"]).replace("__CV__",reports["OpenCV"])
    (LOG / f"{name}-comparison.html").write_text(page, encoding="utf-8")
