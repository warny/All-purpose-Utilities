"""Compares the S5 campaigns of two runs of drive.ps1 (mission SIGN-C): anomaly sets record by record, converge first results,
stability categories (free and bound), the signs records and the reference summary.

Usage: cmpcamp.py <base camp dir> <other camp dir> [-v]
"""
import glob
import json
import os
import sys


def jsonl(path):
    """Loads a JSON-lines file (BOM tolerated); an absent file is an empty list."""
    if not path or not os.path.exists(path):
        return []
    return [json.loads(line) for line in open(path, encoding='utf-8-sig') if line.strip()]


def first(pattern):
    """The first file matching a glob pattern, or None."""
    found = sorted(glob.glob(pattern))
    return found[-1] if found else None


def key(record):
    """A stable key of an anomaly record: its label (or index) and its kind."""
    label = record.get('label') or record.get('case') or record.get('seed') or record.get('index')
    kind = record.get('kind') or record.get('category') or record.get('anomaly') or ''
    return json.dumps([label, kind], ensure_ascii=False)


def compare_sets(name, base, other, verbose):
    """Prints the records present on one side only."""
    b = {key(r): r for r in base}
    o = {key(r): r for r in other}
    added = [k for k in o if k not in b]
    removed = [k for k in b if k not in o]
    print(f'{name}: base {len(b)} other {len(o)} added {len(added)} removed {len(removed)}')
    if verbose:
        for k in added[:40]:
            print('   + ', k[:200])
        for k in removed[:40]:
            print('   - ', k[:200])
    return added, removed


def main():
    base, other = sys.argv[1], sys.argv[2]
    verbose = '-v' in sys.argv
    for campaign in ['terminate', 'inventory', 'converge', 'canon', 'comparer', 'diff', 'effects', 's3']:
        compare_sets(campaign, jsonl(first(f'{base}/s5/*/{campaign}-anomalies.jsonl')), jsonl(first(f'{other}/s5/*/{campaign}-anomalies.jsonl')), verbose)

    # converge: first results and categories.
    cb = {r['label']: r for r in jsonl(first(f'{base}/s5/*/converge.jsonl'))}
    co = {r['label']: r for r in jsonl(first(f'{other}/s5/*/converge.jsonl'))}
    ok = ('fixed@0', 'fixed@1')
    common = [l for l in co if l in cb]
    new = [l for l in common if co[l]['category'] not in ok and cb[l]['category'] in ok]
    gone = [l for l in common if cb[l]['category'] not in ok and co[l]['category'] in ok]
    changed_first = [l for l in common if cb[l].get('first') != co[l].get('first')]
    print(f'converge cases {len(common)} first changed {len(changed_first)} new multi-pass {len(new)} removed multi-pass {len(gone)}')
    for l in new:
        print('   NEW', co[l]['category'], '|', l[:100], '|', str(co[l].get('first'))[:160])
    for l in gone:
        print('   GONE', cb[l]['category'], '->', co[l]['category'], '|', l[:100])

    for step in ['stability', 'stabilitybind']:
        sb = {r['label']: r for r in jsonl(first(f'{base}/{step}/stability-anomalies.jsonl'))}
        so = {r['label']: r for r in jsonl(first(f'{other}/{step}/stability-anomalies.jsonl'))}
        added = [l for l in so if l not in sb or sb[l]['category'] != so[l]['category']]
        removed = [l for l in sb if l not in so]
        cats = {}
        for r in so.values():
            cats[r['category']] = cats.get(r['category'], 0) + 1
        catb = {}
        for r in sb.values():
            catb[r['category']] = catb.get(r['category'], 0) + 1
        print(f'{step}: base {dict(sorted(catb.items()))} other {dict(sorted(cats.items()))} new/changed {len(added)} removed {len(removed)}')
        for l in added:
            print('   +', so[l]['category'], '|', l[:110], '|', str(so[l].get('first'))[:120], '->', str(so[l].get('second'))[:120])
        for l in removed:
            print('   -', sb[l]['category'], '|', l[:110])

    sgb = jsonl(first(f'{base}/signs/signs-anomalies.jsonl'))
    sgo = jsonl(first(f'{other}/signs/signs-anomalies.jsonl'))
    compare_sets('signs anomalies', sgb, sgo, True)
    rb = jsonl(first(f'{base}/signs/signs.jsonl'))
    ro = jsonl(first(f'{other}/signs/signs.jsonl'))
    def sk(r):
        return json.dumps([r.get('set'), r.get('bound'), r.get('placement'), r.get('kind')], ensure_ascii=False)
    db = {sk(r): r for r in rb}
    do = {sk(r): r for r in ro}
    print(f'signs records base {len(db)} other {len(do)} added {len([k for k in do if k not in db])} removed {len([k for k in db if k not in do])}')
    for k in [k for k in do if k not in db]:
        print('   + ', k, str(do[k].get('forms'))[:300])
    for k in [k for k in db if k not in do]:
        print('   - ', k)
    bound_dep = [k for k in do if do[k].get('bound') and do[k].get('kind') == 'ASSOCIATION']
    print('signs bound association-dependent placements (other):', len(bound_dep))
    for name in ['signs']:
        s2 = first(f'{other}/{name}/{name}-summary.md')
        if s2:
            text = open(s2, encoding='utf-8-sig').read()
            print([l for l in text.splitlines() if l.startswith('| **total**')])
    for name in ['reference']:
        s = first(f'{other}/{name}/{name}-summary.md')
        if s:
            print(f'--- {name} summary (other)')
            print(open(s, encoding='utf-8-sig').read()[:3000])


if __name__ == '__main__':
    main()
