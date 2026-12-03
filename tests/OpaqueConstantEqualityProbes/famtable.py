"""Tabulates the family measurements of several runs (mission OCE): visits, comparer simplifications, user calls, bytes, time."""
import json
import os
import sys

runs = sys.argv[2:]
families = sys.argv[1].split(',')
data = {}
stopped = {}
for run in runs:
    path = os.path.join('E:/projets/oce-audit', 'fam-' + run, 'measure.jsonl')
    data[run] = {}
    if os.path.exists(path):
        for line in open(path, encoding='utf-8-sig'):
            if line.strip():
                r = json.loads(line)
                data[run][(r['family'], r['n'])] = r
    sp = os.path.join('E:/projets/oce-audit', 'fam-' + run, 'stopped.txt')
    stopped[run] = open(sp, encoding='utf-8-sig').read().strip().replace('\n', '; ') if os.path.exists(sp) else ''

for family in families:
    sizes = sorted({n for run in runs for (f, n) in data[run] if f == family})
    if not sizes:
        continue
    print(f'### {family}')
    print('| n | ' + ' | '.join(f'{r} visits / cmp / calls / KB' for r in runs) + ' |')
    print('|---|' + '---|' * len(runs))
    for n in sizes:
        cells = []
        for run in runs:
            r = data[run].get((family, n))
            if r is None:
                cells.append('—')
            else:
                cells.append(f"{r['visits']:,} / {r['comparerSimplifications']:,} / {r['userCalls']:,} / {r['bytesPerOp'] // 1024:,}" + ('' if r['outcome'] == 'ok' else ' ' + r['outcome']))
        print(f'| {n} | ' + ' | '.join(cells) + ' |')
    print()
for run in runs:
    if stopped[run]:
        print(f'stopped {run}: {stopped[run]}')
