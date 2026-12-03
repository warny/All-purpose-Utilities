"""Compares two advprobe outputs (mission OCE), ignoring allocation counts."""
import re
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
                scenarios[current][key] = re.sub(r" alloc=\d+", "", value)
    return scenarios, order


base, order = load(sys.argv[1])
other, _ = load(sys.argv[2])
for name in order:
    a, b = base[name], other[name]
    diffs = [k for k in a if a.get(k) != b.get(k)]
    if not diffs:
        continue
    print(f"## {name}: {', '.join(diffs)}")
    for k in diffs:
        print(f"   {k}: {a[k][:160]}")
        print(f"   {' ' * len(k)}  {b[k][:160]}")
