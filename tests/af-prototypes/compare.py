"""Mission FLATTEN-MULT-GLOBAL: compares the stability anomalies (cases not stable after one call) of two campaign runs, free and bound.

Usage: python compare.py <base run dir> <other run dir>
Prints the categories, the new and removed multi-pass labels and the families of the new ones.
"""
import collections, json, os, sys

def load(path):
    if not os.path.exists(path):
        return {}
    with open(path, encoding='utf-8') as f:
        return {r['label']: r for r in (json.loads(line) for line in f if line.strip())}

base, other = sys.argv[1], sys.argv[2]
for part in ('stability', 'stabilitybind'):
    b = load(os.path.join(base, 'camp', part, 'stability-anomalies.jsonl'))
    o = load(os.path.join(other, 'camp', part, 'stability-anomalies.jsonl'))
    new = sorted(set(o) - set(b))
    gone = sorted(set(b) - set(o))
    cycles_b = sum(1 for r in b.values() if 'cycle' in r['category'])
    cycles_o = sum(1 for r in o.values() if 'cycle' in r['category'])
    print(f'== {part}: base {len(b)} not stable ({cycles_b} cycles), other {len(o)} ({cycles_o} cycles); new {len(new)}, removed {len(gone)}')
    fams = collections.Counter(o[l]['family'] for l in new)
    for fam, n in fams.most_common(40):
        ex = next(o[l] for l in new if o[l]['family'] == fam)
        print(f'   {n:4d}  {fam[:150]}')
        print(f'         e.g. {ex["label"][:100]}  reduced: {ex.get("reduced")}  first: {str(ex.get("reducedFirst"))[:100]}')
    if gone:
        fams_g = collections.Counter(b[l]['family'] for l in gone)
        print('   removed families:')
        for fam, n in fams_g.most_common(15):
            print(f'   {n:4d}  {fam[:150]}')
