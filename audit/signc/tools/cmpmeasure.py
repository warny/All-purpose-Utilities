"""Compares two measure.jsonl files point by point on the deterministic work counters (mission SIGN-C)."""
import json, sys
def load(p):
    out = {}
    for line in open(p, encoding='utf-8-sig'):
        if line.strip():
            r = json.loads(line)
            out[(r.get('family'), r.get('n'))] = r
    return out
b, o = load(sys.argv[1]), load(sys.argv[2])
keys = [k for k in b if k in o]
counters = [c for c in ['visits', 'structuralVisits', 'comparerSimplifications', 'ruleApplications', 'userCalls', 'outputNodes', 'outcome', 'result', 'opaqueCalls', 'maxDepth'] if any(c in b[k] for k in keys)]
same = lower = higher = 0
rows = []
for k in sorted(keys, key=lambda k: (str(k[0]), k[1] or 0)):
    diff = {c: (b[k].get(c), o[k].get(c)) for c in counters if b[k].get(c) != o[k].get(c)}
    if not diff:
        same += 1
        continue
    v = diff.get('visits')
    if v and isinstance(v[0], (int, float)) and isinstance(v[1], (int, float)):
        if v[1] < v[0]: lower += 1
        elif v[1] > v[0]: higher += 1
    rows.append((k, diff))
print('points', len(keys), 'identical', same, 'visits lower', lower, 'higher', higher, 'only base', len([k for k in b if k not in o]), 'only other', len([k for k in o if k not in b]))
for k, d in rows:
    print(' ', k, d)
