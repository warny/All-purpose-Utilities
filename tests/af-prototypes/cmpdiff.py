import json, sys
def load(p):
    d = {}
    for l in open(p, encoding='utf-8'):
        r = json.loads(l); d[r['seed']] = r
    return d
a, b = load(sys.argv[1]), load(sys.argv[2])
n = 0
for s in sorted(a):
    if a[s].get('worst') != b[s].get('worst') or a[s].get('simplified') != b[s].get('simplified'):
        n += 1
        if a[s].get('worst') != b[s].get('worst'):
            print(s, a[s].get('type'), a[s].get('worst'), '->', b[s].get('worst'), '|', a[s].get('source')[:120], '|', str(a[s].get('simplified'))[:100], '|', str(b[s].get('simplified'))[:100])
print('changed simplified:', n)
