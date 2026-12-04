"""Compares two callprobe outputs scenario by scenario (mission OCE)."""
import sys


def load(path):
    scenarios, order, current = {}, [], None
    with open(path, encoding="utf-8") as handle:
        for line in handle.read().split("\n"):
            if line.startswith("## "):
                current = line[3:]
                order.append(current)
                scenarios[current] = {}
            elif current and "=" in line:
                key, value = line.split("=", 1)
                scenarios[current][key] = value
    return scenarios, order


def calls(record):
    return int(record["calls"].split()[0])


def main():
    base, order = load(sys.argv[1])
    other, _ = load(sys.argv[2])
    verbose = len(sys.argv) > 3
    stats = dict(identical=0, log=0, fewer=0, more=0, exception=0, inner=0, tree=0, value=0)
    for name in order:
        a, b = base[name], other[name]
        if a == b:
            stats["identical"] += 1
            continue
        diffs = []
        if a["log"] != b["log"]:
            stats["log"] += 1
            diffs.append("log")
            if calls(b) < calls(a):
                stats["fewer"] += 1
            elif calls(b) > calls(a):
                stats["more"] += 1
        a_exc, b_exc = a["result"].startswith("!"), b["result"].startswith("!")
        if (a_exc or b_exc) and a["result"] != b["result"]:
            stats["exception"] += 1
            diffs.append("exception")
        if a["inner"] != b["inner"]:
            stats["inner"] += 1
            diffs.append("inner")
        if not a_exc and not b_exc and a["result"] != b["result"]:
            stats["tree"] += 1
            diffs.append("tree")
        if a["value"].split(" (")[0] != b["value"].split(" (")[0] and not (a_exc or b_exc):
            stats["value"] += 1
            diffs.append("VALUE")
        if verbose:
            print(f"{name}: {','.join(diffs)} calls {a['calls'].split()[0]} -> {b['calls'].split()[0]}"
                  f" | {a['result'][:90]} -> {b['result'][:90]} | {a['value'][:40]} -> {b['value'][:40]}")
    print(" ".join(f"{k}={v}" for k, v in stats.items()))


main()
