"""Aşama 0. Tekrarları saymadan veriyi sınar ve özetler. Harici paket gerektirmez."""
import csv, gzip, hashlib, json, sys
from itertools import zip_longest
from statistics import mean, stdev
from collections import Counter
from pathlib import Path

def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def j(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))

def read_csv(path):
    with path.open(encoding="utf-8-sig", newline="") as f:
        return list(csv.DictReader(f))

def lines(path):
    if path.suffix=='.csv':
        yield from read_csv(path)
    else:
        with (gzip.open if path.suffix=='.gz' else open)(path,'rt',encoding='utf-8-sig') as f:
            for row in f:
                yield json.loads(row)

def diff(a,b):
    for n,(x,y) in enumerate(zip_longest(lines(a),lines(b))):
        if x!=y:
            left=x or {}
            right=y or {}
            return dict(row0=n,firstAt=left.get('At',right.get('At')),expected=x,actual=y,
                        fields=sorted(k for k in set(left)|set(right) if left.get(k)!=right.get(k)))
    return None

def shot_table(ss):
    n=len(ss)
    return dict(n=n,goals=sum(s['goal'] for s in ss),xg=sum(s['Xg'] for s in ss),q=sum(s['q'] for s in ss),
                xgot=sum(s['Xgot'] or 0 for s in ss),target=sum(s['Xgot'] is not None for s in ss),
                locked=sum(s['locked'] for s in ss),denied=sum(s['locked'] and s['roll'] for s in ss),
                brierXg=mean((s['Xg']-s['goal'])**2 for s in ss) if n else None,
                brierQ=mean((s['q']-s['goal'])**2 for s in ss) if n else None)

def sample(ms,ss):
    counts=[sum(t['Goals'] for t in m['Stats']) for m in ms]
    score=Counter(m['Score'] for m in ms)
    stats=[t for m in ms for t in m['Stats']]
    sums={k:sum(t[k] for t in stats) for k in stats[0]}
    wins=Counter('A' if x>y else 'B' if x<y else 'draw' for x,y in (map(int,m['Score'].split('-')) for m in ms))
    return dict(matches=len(ms),pairs=len({(m['a'],m['b']) for m in ms}),outcomes=wins,
                goals=Counter(counts),mean=mean(counts),sd=stdev(counts),common=score.most_common(10),
                totals=sums,averages={k:v/len(ms) for k,v in sums.items()},passPct=100*sums['PassesOk']/sums['Passes'],
                shot=shot_table(ss),types={k:shot_table([s for s in ss if s['type']==k]) for k in sorted(set(s['type'] for s in ss))},
                outcomesShot=Counter(s['outcome'] for s in ss),window=shot_table([s for s in ss if s['locked']]),
                prevented=Counter(s['outcome'] for s in ss if s['locked'] and s['roll']),
                minimumGap=min(s['gap'] for s in ss if s['goal'] and s['gap'] is not None),
                bins=[dict(lo=l,hi=h,**shot_table([s for s in ss if l<=s['Xg']<h])) for l,h in [(0,.05),(.05,.1),(.1,.2),(.2,.4),(.4,1.01)]])

def analyse(r):
    p=r/'probe1'
    M,S,C=[list(lines(p/(f+'.jsonl'))) for f in ('matches','shots','controls')]
    B,L,N,I,U,X=[read_csv(r/(f+'.csv')) for f in ('balance','league','network1','integrity1','reuse1','xg')]
    checks={}
    def check(label,test):
        checks[label]=bool(test)
    manifest=j(r/'manifest.json')
    check('sources',not manifest['differences'] and manifest['unityCount']>0 and sha(r/'files.json')==manifest['inventoryHash'])
    v=j(r/'verification.json')
    check('endVerification',not v['changed'] and not v['snapshotChanges'])
    repetitions={}
    groups={k:[r/(k+('' if i==1 and k in ('balance','league','xg') else str(i))+'.csv') for i in (1,2,3)]
           for k in ('balance','league','xg','network','networkdelay','integrity','reuse')}
    for name in ['frame','goal']:
        groups[name]=[r/f'{name}{i}.jsonl.gz' for i in range(1,4)]
    for name in sorted(p.glob('*.jsonl')):
        groups[name.name]=[r/f'probe{i}'/name.name for i in range(1,4)]
    groups['delay_vs_direct']=[r/'network1.csv',r/'networkdelay1.csv']
    mismatch={}
    for name,paths in groups.items():
        hashes=[sha(f) for f in paths]
        repetitions[name]=hashes
        check('repeat/'+name,len(set(hashes))==1)
        for f,h in zip(paths[1:],hashes[1:]):
            if h!=hashes[0]:
                mismatch[name]=dict(left=str(paths[0].relative_to(r)),right=str(f.relative_to(r)),difference=diff(paths[0],f))
                break
    expected=['build','unitysources','probeBuild1','traceBuild2'] + [f'probe{i}' for i in (1,2,3)]
    expected += [f.name.split('.')[0] for g in groups.values() for f in g if f.parent==r]
    runs={name:j(r/(name+'.json')) for name in sorted(set(expected))}
    check('processes',all(v['exit']==0 for v in runs.values()))
    check('runOutputHashes',all(sha(r/Path(v['args'][-1] if v['args'][-1].endswith('.csv') else v['args'][2]).name)==v['sha256']
                              for v in runs.values() if 'sha256' in v))
    check('network',len(N)==3 and all(len({q[x] for x in ('hostState','clientState','localState','reloadState')})==1 and
          q['resumedChain']=='5' and q['resumedClock']=='300' and q['resync']=='0' and int(q['seq'])==7*i for i,q in enumerate(N,1)))
    check('integrity',len(I)==12 and all(int(q['frames'])>0 for q in I))
    check('reuse',len(U)==12 and all(q['stalePasses']==q['staleDecisions']=='0' and q['sameReport']==q['okPassCounts']=='1' for q in U))
    check('sets',len(M)==512 and [m['seed'] for m in M]==[base+i for base in (110001,120001) for i in range(256)] and
          [(m['a'],m['b']) for m in M[:256]]==[(m['a'],m['b']) for m in M[256:]] and len(C)==12)
    bySeed={m['seed']:m for m in M}
    check('rosters',len(list(lines(p/'rosters.jsonl')))==16)
    def same(s,x):
        m=bySeed[s['seed']]
        return (s['seed'],m['a'],m['b'],s['n'],s['Team'],s['type'],s['Xg'],s['q'],s['locked'],s['roll'],s['goal'])==(
            int(x['seed']),int(x['club']),int(x['opponent']),int(x['shot']),int(x['team']),x['type'],float(x['xg']),float(x['q']),
            int(x['locked']),int(x['roll']),int(x['goal']))
    check('independentShots',len(X)==len(S)==sum(t['Shots'] for m in M for t in m['Stats']) and all(same(s,x) for s,x in zip(S,X)))
    check('scoreAndEvents',all(m['roundTrip'] and m['scoreOk'] and m['statsOk'] and m['eventsOk'] for m in M))
    check('baseShape',all(m['starts']==[0,0] and m['duration']==[m['TotalSeconds']]*2 for m in M))
    check('controlEvents',all(c[t]['sameReport'] and c[t]['firstEventChange'] is None for c in C for t in ['finished','rewind']))
    check('leaguePairs',len(L)==len({(v['home'],v['away']) for v in L})==240)
    check('balance',len(B)==80 and len({b['seed'] for b in B})==16)
    traces={}
    for name in ('frame','goal'):
        for row in lines(groups[name][0]):pass
        traces[name]=row
    check('integrityTrace',traces['frame']['reportHash']==I[0]['report'] and traces['frame']['frames']==int(I[0]['frames']))
    check('goalTrace',traces['goal']['digest']==bySeed[110002]['codecHash'])
    totals=[(m,t,u) for m in M for t,u in zip(m['Stats'],m['sides'])]
    allcards=[t for m in M for t in m['cards']]
    allinj=[t for m in M for t in m['injuries']]
    d=[sum(t['PossessionSeconds'] for t in m['Stats'])-m['InPlaySeconds'] for m in M]
    issues=dict(
        firstGoalWindowRoll=next((s for s in S if s['locked'] and s['roll']),None),
        protectedSaves=sum(s['ProtectedSave'] for s in S),
        prematureArrival=sum(s['Arrival']>s['At'] for s in S if s['goal']),
        arrivalMean=mean(s['Arrival']-s['At'] for s in S if s['goal']),
        wireMeasureCount=sum(m['wireMeasures'] for m in M),
        missingFinish=sum(u['finish'] is not None and u['wireFinish'] is None for m,t,u in totals),
        missingXgot=sum(u['target'] is not None and u['wireTarget'] is None for m,t,u in totals),
        missingShape=sum(v==-1 for m in M for v in m['wireStarts']),emptyShapeSeconds=sum(v==0 for m in M for v in m['wireDuration']),
        controls={name:sum(c[name]['starts']!=[0,0] for c in C) for name in ['finished','rewind']},
        immediateSub=sum(c['sub'].get('ok',False) and c['sub'].get('immediate',False) for c in C),
        contacts=sum(m['contacts'] for m in M),cards=len(allcards),injuries=len(allinj),firstCard=min(allcards),firstInjury=min(allinj),
        cardsBefore=sum(t<m['CardFromSecond'] for m in M for t in m['cards']),
        injuriesBefore=sum(t<m['InjuryFromSecond'] for m in M for t in m['injuries']),
        totalTime=mean(m['TotalSeconds'] for m in M),inPlay=mean(m['InPlaySeconds'] for m in M),
        possDiff=mean(d),possPositive=sum(t>0 for t in d),possRange=[min(d),max(d)],
        tackleComparisons=len(totals),attemptDifference=sum(u['summaryTackles']-t['Tackles'] for m,t,u in totals),
        attemptMismatch=sum(u['summaryTackles']!=t['Tackles'] for m,t,u in totals),
        wonMismatch=sum(u['summaryWon']!=t['TacklesWon'] for m,t,u in totals),
        wonDifference=sum(u['summaryWon']-t['TacklesWon'] for m,t,u in totals))
    cases={mode:[b for b in B if b['mode']==mode] for mode in sorted({b['mode'] for b in B})}
    balance={k:{f:sum(float(v[f]) for v in values) for f in ('goals','against','stShots','stGoals','stXg','stQ','locked','lockedRolls')} for k,values in cases.items()}
    check('balanceHashes',all([b['hash'] for b in cases[k]]==[b['hash'] for b in cases['Star']] for k in ('NoBrakes','NoShotBrake','NoGoalBrake')))
    league={k:sum(float(v[k]) for v in L) for k in ['goals','against','shots','oppShots','onTarget','oppTarget','xg','oppXg','passes','completed','fouls','yellow','red','offside','injuries']}
    league.update(wdl=Counter('home' if x>y else 'away' if x<y else 'draw' for x,y in ((int(l['goals']),int(l['against'])) for l in L)),
                  styles=Counter(v[k] for v in L for k in ['homeStyle','awayStyle']))
    samples={name:sample(mm,[s for s in S if lo<=s['seed']<hi]) for name,mm,lo,hi in [
        ('calibration',M[:256],110001,120001),('validation',M[256:],120001,130001),('all',M,110001,130001)]}
    return dict(checks=checks,failed=[k for k,x in checks.items() if not x],firstDifferences=mismatch,
        issues=issues,samples=samples,league=league,balance=balance,frames=sum(int(x['frames']) for x in I),traces=traces,
        workersSeconds={name:v['elapsed_s'] for name,v in runs.items()},repetitions=repetitions)

if __name__=='__main__':
    if sys.argv[1]=='diff':
        result=diff(Path(sys.argv[2]),Path(sys.argv[3]))
        print(json.dumps(result,ensure_ascii=False,indent=2))
        sys.exit(int(result is not None))
    out=Path(sys.argv[1])
    report=analyse(out)
    dest=Path(sys.argv[2]) if len(sys.argv)>2 else out/'checks.json'
    with dest.open('x',encoding='utf-8') as f:
        json.dump(report,f,ensure_ascii=False,indent=2)
    print(len(report['checks']),'measurement checks, failed:',report['failed'])
    print('Observed game behavior is separate. See issues in',dest)
    sys.exit(int(bool(report['failed'])))
