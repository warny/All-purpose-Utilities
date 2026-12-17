import re, sys
def load(p):
    out = {}; cur = None
    for line in open(p, encoding='utf-8-sig'):
        line = line.rstrip('\n')
        m = re.match(r'### `(.*)`', line)
        if m: cur = m.group(1); out[cur] = []; continue
        if cur and line.strip().startswith('pass'): out[cur].append(line.strip().split(': ',1)[1])
    return out
ref = load(sys.argv[1])
for p in sys.argv[2:]:
    o = load(p); print('==', p)
    for k in ref:
        a, b = ref[k], o.get(k, [])
        if a != b:
            print(f'  {k}\n     ref ({len(a)-1 if len(a)>1 else 1} calls): {a[0]}  ->  {a[-1]}\n     new ({len(b)-1 if len(b)>1 else 1} calls): {b[0] if b else None}  ->  {b[-1] if b else None}')
