import os,sys,subprocess as sp,time,json,shutil,hashlib,platform,datetime,concurrent.futures as cf, pathlib,csv
from pathlib import Path
HERE=Path(__file__).resolve().parent
def stamp():return datetime.datetime.now().astimezone().isoformat(timespec='seconds')
def hashf(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def dump(p,x):p.write_text(json.dumps(x,ensure_ascii=False,indent=2),encoding='utf-8')
def read(p):return json.loads(p.read_text('utf-8-sig'))
def paths(root):
    for folder in ['SuperLig.Core','Tools/SimulationBaseline','Assets/SuperLig/Scripts/Core']:
        for base,ds,fs in os.walk(root/folder):
            ds[:]=[d for d in ds if d.lower() not in ('bin','obj','design','.git','.vs')]
            for f in fs:
                if f.endswith(('.cs','.csproj','.asmdef')) or f=='BlindProfiles.html':yield (Path(base)/f).relative_to(root)
    for f in ['GameConfig.json','FM27_Oyun.dat','FM27_Ligler.csv','FM27_U18.dat','FM27_Kulupler.dat','FM27_Personel.dat']:
        yield Path('Assets/StreamingAssets')/f
    yield Path('ProjectSettings/ProjectVersion.txt')
def init(root):
    if work.exists() or root in work.parents:raise SystemExit("Use a NEW destination outside the project")
    assert (root/'Tools/SimulationBaseline/SimulationBaseline.csproj').is_file()
    out.mkdir(parents=True);snap.mkdir()
    inventory={}
    for rel in sorted(paths(root)):
        p=root/rel
        q=snap/rel;q.parent.mkdir(exist_ok=True,parents=True);shutil.copyfile(p,q)
        inventory[rel.as_posix()]=hashf(q)
        assert hashf(p)==inventory[rel.as_posix()]
    dump(out/'files.json',inventory)
    unity='Assets/SuperLig/Scripts/Core/'
    cs=[k for k in inventory if k.startswith(unity) and k.endswith('.cs')]
    dif=[k for k in cs if inventory[k]!=inventory.get('SuperLig.Core/'+k[len(unity):])]
    def cmd(*a):
        try:return sp.check_output(a,cwd=root,env=env,encoding='utf-8',errors='replace',stderr=sp.STDOUT).strip()
        except Exception:return 'unavailable'
    meta=dict(start=stamp(),head=cmd('git','--no-optional-locks','rev-parse','HEAD'),source='local working tree, including untracked files',unityCount=len(cs),differences=dif,os=platform.platform(),cpu=os.environ.get('PROCESSOR_IDENTIFIER'),logical=os.cpu_count(),python=platform.python_version(),sdk=cmd('dotnet','--version'),runtimes=cmd('dotnet','--list-runtimes'),inventoryHash=hashf(out/'files.json'),unity=(snap/'ProjectSettings/ProjectVersion.txt').read_text().strip(),worldSeed=2026)
    dump(out/'manifest.json',meta)
    if dif or not cs:raise SystemExit(f'Core mismatch: {dif}')
    (snap/'NuGet.Config').write_text('<configuration><packageSources><clear/></packageSources></configuration>')
    print('snapshot',len(inventory),len(cs),'matching C# files',flush=True)
def run(label,args,outputs=None):
    if not label.replace('_','').isalnum():raise ValueError(label)
    log=out/(label+'.log');info=out/(label+'.json')
    if log.exists() or info.exists():raise FileExistsError(label)
    start=stamp();t=time.monotonic()
    with log.open('xb') as stream:
        proc=sp.run(args,env=env,cwd=snap,stdout=stream,stderr=sp.STDOUT)
    vals=dict(start=start,finish=stamp(),elapsed_s=round(time.monotonic()-t,3),args=args,exit=proc.returncode)
    if outputs and outputs.is_file():vals.update(bytes=outputs.stat().st_size,sha256=hashf(outputs))
    dump(info,vals);print(label,'exit',proc.returncode,vals['elapsed_s'],'s',flush=True)
    if proc.returncode:print(log.read_text('utf-8',errors='replace')[-1100:],flush=True)
    return proc.returncode
def build(project,tag):
    return run(tag,['dotnet','build',project,'-c','Release','--nologo','-v:q','-p:NuGetAudit=false','-p:UseSharedCompilation=false','--configfile','NuGet.Config'])
def stock(x):
    name,count,mode=x;file=out/(name+('.html' if mode=='blind51' else '.csv'))
    return run(name,['dotnet','Tools/SimulationBaseline/bin/Release/net8.0/SimulationBaseline.dll',str(count),'--'+mode,'../results/'+file.name],file)
def group(items,jobs):
    with cf.ThreadPoolExecutor(max_workers=jobs) as pool:
        return sum(bool(f) for f in pool.map(stock,items))
def verify(root):
    before=read(out/'files.json')
    current={k.as_posix():hashf(root/k) for k in sorted(paths(root))}
    dif=[k for k in set(before)|set(current) if before.get(k)!=current.get(k)]
    snapdiff=[k for k in before if hashf(snap/k)!=before[k]]
    dump(out/'verification.json',dict(at=stamp(),changed=sorted(dif),snapshotChanges=snapdiff))
    print('original differences',dif,'snapshot differences',snapdiff)
    return bool(dif or snapdiff)
if __name__=='__main__':
    if len(sys.argv)<3:raise SystemExit("run.py init NEW_RUN_DIR PROJECT_ROOT | stock RUN_DIR LABEL COUNT MODE | verify RUN_DIR PROJECT_ROOT")
    task=sys.argv[1];work=Path(sys.argv[2]).resolve();snap=work/'snapshot';out=work/'results'
    if task!='init' and not (out/'files.json').is_file():raise SystemExit('Stage0 snapshot missing')
    env=dict(os.environ,DOTNET_CLI_TELEMETRY_OPTOUT='1',DOTNET_NOLOGO='1',DOTNET_CLI_HOME=str(work/'cli'),DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1',DOTNET_CLI_UI_LANGUAGE='en-US',DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='1',NUGET_PACKAGES=str(work/'packages'))
    code=0
    if task=='init':
        init(Path(sys.argv[3]).resolve())
        code=build('Tools/SimulationBaseline/SimulationBaseline.csproj','build')
    elif task=='unitysources':
        project=snap/'Assets/SuperLig/Scripts/Core/Stage0.UnitySourceCheck.csproj'
        if project.exists():raise FileExistsError(project)
        shutil.copyfile(snap/'SuperLig.Core/SuperLig.Core.csproj',project)
        code=build(project.relative_to(snap).as_posix(),'unitysources')
    elif task=='traceinit':
        folder=snap/'Tools/Stage0/Trace'
        folder.mkdir(exist_ok=True,parents=True)
        for p in ['Program.cs','Trace.csproj']:shutil.copyfile(HERE/'Trace'/p,folder/p)
        code=build('Tools/Stage0/Trace/Trace.csproj','traceBuild'+sys.argv[3])
    elif task=='trace':
        label=sys.argv[3];target=out/(label+'.jsonl.gz')
        code=run(label,['dotnet','Tools/Stage0/Trace/bin/Release/net8.0/Trace.dll','../results/'+target.name,*sys.argv[4:6]],target)
    elif task=='probeinit':
        folder=snap/'Tools/Stage0'
        folder.mkdir(exist_ok=True)
        for p in ['Probe.cs','Probe.csproj']:shutil.copyfile(HERE/p,folder/p)
        code=build('Tools/Stage0/Probe.csproj','probeBuild'+sys.argv[3])
    elif task=='probe':
        label=sys.argv[3]
        code=run(label,['dotnet','Tools/Stage0/bin/Release/net8.0/Probe.dll','../results/'+label,*sys.argv[4:6]])
    elif task=='stock':code=stock((sys.argv[3],int(sys.argv[4]),sys.argv[5]))
    elif task=='verify':code=verify(Path(sys.argv[3]).resolve())
    elif task=='standard':
        jobs=[(f'{mode.replace("-","")}{j}',n,mode) for j in range(1,4) for mode,n in [('integrity',12),('reuse',12),('network',3),('network-delay',3)]]
        code=group(jobs,2)
    elif task=='sample':code=group([('xg',int(sys.argv[3]),'xg'),('balance',int(sys.argv[4]),'balance')],2)
    else:raise ValueError(task)
    sys.exit(code)
