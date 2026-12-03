"""Compares the converge campaign of two runs (mission OCE): categories and first results."""
import glob
import json
import sys


def load(directory):
    path = glob.glob(directory + '/s5/*/converge.jsonl')[0]
    return {json.loads(l)['label']: json.loads(l) for l in open(path, encoding='utf-8-sig') if l.strip()}


b, k = load(sys.argv[1]), load(sys.argv[2])
verbose = len(sys.argv) > 3
ok = ('fixed@0', 'fixed@1')
k = {l: v for l, v in k.items() if l in b}
new = [l for l in k if k[l]['category'] not in ok and b[l]['category'] in ok]
gone = [l for l in k if b[l]['category'] not in ok and k[l]['category'] in ok]
chg = [l for l in k if b[l]['category'] != k[l]['category']]
first = [l for l in k if b[l]['first'] != k[l]['first']]
print('cases', len(k), 'new multi', len(new), 'removed', len(gone), 'category changed', len(chg), 'first pass changed', len(first))
for l in new:
    print('NEW', k[l]['category'], '|', l[:90], '|', k[l]['first'][:140])
for l in gone:
    print('GONE', b[l]['category'], '->', k[l]['category'], '|', l[:90])
if verbose:
    families = {}
    for l in first:
        families.setdefault(l.split(' ')[0].split('#')[0], []).append(l)
    for f, ls in sorted(families.items()):
        print('FIRST', f, len(ls), '|', ls[0][:80], '|', b[ls[0]]['first'][:110], '->', k[ls[0]]['first'][:110])
