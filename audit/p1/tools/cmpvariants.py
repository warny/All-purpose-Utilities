import json,sys,os
d='E:/projets/p1/variants-measure'
vs=['ref','A','B','C','B_W']
data={}
for v in vs:
    data[v]={}
    for line in open(os.path.join(d,v+'.jsonl'),encoding='utf-8-sig'):
        line=line.strip()
        if not line.startswith('{'): continue
        r=json.loads(line); data[v][(r['family'],r['n'])]=r
keys=sorted(data['ref'])
print('family n | visits ref A B C BW | comparer ref A B C BW | bytes ref B | same result A/B/C/BW')
diffres=0
for k in keys:
    row=[data[v].get(k,{}) for v in vs]
    vis=[r.get('visits') for r in row]; cmp=[r.get('comparerSimplifications') for r in row]
    same=all(r.get('result')==row[2].get('result') for r in row[1:])
    if not same: diffres+=1
    if len(set(vis))>1 or len(set(cmp))>1 or not same:
        print(k[0],k[1],'|',*vis,'|',*cmp,'|',row[0].get('bytesPerOp'),row[2].get('bytesPerOp'),'|',same)
print('points',len(keys),'result differences among A/B/C/BW:',diffres)
