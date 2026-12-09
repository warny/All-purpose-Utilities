import json,sys
def load(p):
    d={}
    for l in open(p,encoding='utf-8-sig'):
        l=l.strip()
        if not l.startswith('{'): continue
        r=json.loads(l); d[(r['family'],r['n'])]=r
    return d
a=load(sys.argv[1]); b=load(sys.argv[2])
for k in sorted(set(a)|set(b), key=lambda k:(k[0],k[1])):
    ra=a.get(k,{}); rb=b.get(k,{})
    va,vb=ra.get('visits'),rb.get('visits'); ca,cb=ra.get('comparerSimplifications'),rb.get('comparerSimplifications'); oa,ob=ra.get('outputNodes'),rb.get('outputNodes'); ba,bb=ra.get('bytesPerOp'),rb.get('bytesPerOp')
    flag='' if (va==vb and ca==cb and oa==ob) else ' *'
    print(f"{k[0]:<14}{k[1]:>4}  visits {va} -> {vb}  cmp {ca} -> {cb}  out {oa} -> {ob}  bytes {ba} -> {bb}  {ra.get('outcome')}/{rb.get('outcome')}{flag}")
