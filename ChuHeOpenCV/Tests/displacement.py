"""Run a real LA464 audit or verify an existing displacement replay without starting a VM."""
import json, math, os, re, subprocess, sys, webbrowser
from pathlib import Path

root = Path(__file__).resolve().parents[1]
os.chdir(root)

def record():
    env = dict(os.environ, CHUHE_DISPLACEMENT_DEMO="1", CHUHE_KING="", CHUHE_NAV="v36")
    proc = subprocess.run([sys.executable, "-B", "-X", "utf8", "launch.py", "loongcv", "audit", "seed", "42"],
                          env=env, stdout=subprocess.PIPE, encoding="utf8")
    print(proc.stdout, flush=True)
    proc.check_returncode()
    name = re.search(r"Unity-\d+\.txt", proc.stdout)[0]
    log = (root / "Logs" / name).read_text(encoding="utf8")
    if "DEMO displacement" not in log or "AUDIT_END Done" not in log:
        raise ValueError(name)
    return Path(re.search(r"^REPLAY_DIR (.+)$", log, re.M)[1].strip())

def validate(folder):
    def read(name):
        return (folder / name).read_text(encoding="utf8").strip()[:-2]
    meta = json.loads(read("state.js").split("(", 1)[1])
    if meta["status"] != "done" or meta["seed"] != 42 or "LA464" not in meta["driver"]:
        raise ValueError(meta)
    rows = [row for i in range(meta["chunks"]) for row in json.loads(read(f"part{i}.js").split(",", 1)[1])]
    if len(rows) != meta["frames"] or rows[-1]["pressed"] != 6 or rows[-1]["collision"] or rows[-1]["violation"]:
        raise ValueError("Race did not finish cleanly")
    step = next(i for i,r in enumerate(rows) if r["t"] >= 9.999)
    start = rows[step]
    offset = lambda r: math.hypot(r["px"] - r["x"], r["pz"] - r["z"])
    if offset(start) < .5 or start["action"] != "核对位置":
        raise ValueError("Expected a displacement followed by immediate position check")
    end = next(i for i in range(step+1, len(rows)) if rows[i]["action"] == "定位恢复")
    stopped = rows[step+1:end+1]  # the injection frame still describes the preceding chassis tick
    recovered = rows[end]
    if any(abs(r["cmd"]) > .0001 or r["known"] != start["known"] for r in stopped):
        raise ValueError("Motion command or map update during search")
    if offset(recovered) >= .012 or abs(math.remainder(recovered["heading"]-recovered["yaw"],360)) >= 1.5:
        raise ValueError("Inaccurate recovery")
    print(f'PASS {len(rows)} frames, moved {offset(start):.3f} m, fixed at {recovered["t"]:.2f} s, error {offset(recovered)*1000:.2f} mm')
    print((folder / "index.html").resolve())

if __name__ == "__main__":
    fresh = len(sys.argv) == 1
    folder = record() if fresh else Path(sys.argv[1])
    validate(folder)
    if fresh:
        webbrowser.open((folder / "index.html").resolve().as_uri()+"#t=9.6")
