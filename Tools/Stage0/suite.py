"""Referans koşusunu yeni bir dizinde uçtan uca başlatır."""
import argparse
import hashlib
import json
import subprocess
import sys
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor

HERE=Path(__file__).resolve().parent

def main():
    parser=argparse.ArgumentParser(description="SuperLig, Aşama 0 referans testi")
    parser.add_argument('project',type=Path)
    parser.add_argument('workdir',type=Path,help='Proje dışında, daha önce oluşturulmamış dizin')
    parser.add_argument('--against',type=Path,help='Daha eski paketin results dizini')
    args=parser.parse_args()
    root=args.project.resolve()
    job=args.workdir.resolve()
    if job.exists() or root in job.parents or root==job:
        parser.error('Proje dışında yeni bir çalışma dizini seçin.')
    if not (root/'Tools/SimulationBaseline/SimulationBaseline.csproj').is_file():
        parser.error('SuperLig proje kökü bulunamadı.')
    if args.against and not (args.against/'checks.json').is_file():
        parser.error('Karşılaştırma için checks.json içeren results dizinini seçin.')
    def call(file,*parts):
        subprocess.run([sys.executable,'-B',str(HERE/file),*map(str,parts)],check=True)
    def run(mode,*parts):
        call('run.py',mode,job,*parts)
    try:
        run('init',root)
        run('unitysources')
        run('probeinit',1)
        run('traceinit',2)
        def series(mode,count=0):
            for i in [1,2,3]:
                if mode=='probe':
                    run('probe',f'probe{i}',256,12)
                elif mode=='trace':
                    run('trace',f'goal{i}','xg',110002)
                    run('trace',f'frame{i}','integrity',0)
                else:
                    run('stock',mode+('' if i==1 else str(i)),count,mode)
        with ThreadPoolExecutor(max_workers=3) as pool:
            jobs=[pool.submit(run,'standard')]
            jobs.extend(pool.submit(series,*parts) for parts in [('probe',),('xg',256),('league',1),('balance',16),('trace',)])
            for jobTask in jobs:jobTask.result()
    finally:
        if (job/'results/files.json').is_file():
            run('verify',root)
    res=job/'results'
    files=['suite.py','run.py','check.py','compare.py','Probe.cs','Probe.csproj','Trace/Trace.csproj','Trace/Program.cs']
    with (res/'testSources.json').open('x',encoding='utf-8') as f:
        json.dump({n:hashlib.sha256((HERE/n).read_bytes()).hexdigest() for n in files},f,indent=2)
    call('check.py',res)
    if args.against:
        call('compare.py',args.against,res,job/'comparison.json')

if __name__=='__main__':
    main()
