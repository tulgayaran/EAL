"""İki aşama 0 sonuç dizinini, çalışma sürelerini dışarıda bırakarak karşılaştır."""
import json
import sys
from pathlib import Path
from check import sha,diff,j

def compare(a,b):
    base=['integrity1.csv','reuse1.csv','xg.csv','league.csv','balance.csv','network1.csv','networkdelay1.csv',
          'frame1.jsonl.gz','goal1.jsonl.gz']
    extra={str(f.relative_to(x).as_posix()) for x in (a,b) for f in (x/'probe1').glob('*.jsonl')}
    changes={}
    for name in base+sorted(extra):
        l,r=a/name,b/name
        if not l.exists() or not r.exists():
            changes[name]=dict(missingLeft=not l.exists(),missingRight=not r.exists())
        elif sha(l)!=sha(r):
            d=diff(l,r)
            if d is not None:changes[name]=d
    def changed(name):
        l,r=j(a/name),j(b/name)
        return sorted(x for x in set(l)|set(r) if l.get(x)!=r.get(x))
    return dict(inputsChanged=changed('files.json'),testsChanged=changed('testSources.json'),
                checksFailed=[j(x/'checks.json')['failed'] for x in (a,b)],
                firstDifferences=changes)

if __name__=='__main__':
    a,b,dest=map(Path,sys.argv[1:4])
    result=compare(a,b)
    with dest.open('x',encoding='utf-8') as f:
        json.dump(result,f,ensure_ascii=False,indent=2)
    print(len(result['firstDifferences']),'different outputs,',len(result['inputsChanged']),'changed inputs',dest)
    sys.exit(int(bool(result['firstDifferences'] or any(result['checksFailed']))))
