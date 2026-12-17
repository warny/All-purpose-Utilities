import json, sys
rs = [json.loads(l) for l in open(sys.argv[1], encoding='utf-8')]
rs.sort(key=lambda r: (r['family'], r['label']))
for r in rs:
    print('|'.join([r['label'], r['category'], r['rule'], r['family'][:110], str(r.get('reduced'))[:120], str(r['first'])[:150], str(r['second'])[:150], str(r.get('rules'))[:120], str(r.get('sizes'))]))
