using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Üretim kodunda ilk dört adayı ayıran dizi ve sıralama kalmadı.
    // Eski davranışı aynı tipte liste ve aynı kararlı sıralama ile burada ölç.
    private static Action<int> LegacyPassLimit<T>(IList source)
    {
        var options=(List<(int kind,T who,bool lofted,double u,double chance,double open,double recv)>)source;
        var sort=typeof(MatchSim).GetMethod("SortByKey",StateFields|BindingFlags.Static)!
            .MakeGenericMethod(typeof(int)).CreateDelegate<Action<List<int>,List<double>>>();
        var indices=new List<int>(16);
        var keys=new List<double>(16);
        var drop=new bool[32];
        return limit=>{
            if(options.Count<=limit)return;
            indices.Clear();keys.Clear();
            for(int i=0;i<options.Count;i++)
                if(options[i].kind is 0 or 5){indices.Add(i);keys.Add(-options[i].u);}
            if(indices.Count<=limit)return;
            sort(indices,keys);
            if(drop.Length<options.Count)drop=new bool[options.Count*2];
            Array.Clear(drop,0,options.Count);
            for(int k=limit;k<indices.Count;k++)drop[indices[k]]=true;
            int pos=0;
            for(int i=0;i<options.Count;i++)if(!drop[i])options[pos++]=options[i];
            options.RemoveRange(pos,options.Count-pos);
        };
    }

    // Aynı menü, sıcaklık ve çekiliş. Tekrarlar ana motorun rastgele sayı dizisine dokunmaz.
    public void OptionLimits(TextWriter file)
    {
        const int repeats=16;
        file.WriteLine("seed,limit,menus,eligible,kept,passes,through,unique,changed,nsPerDraw,dribbles,softened,meanChance,capNs");
        int total=0,duels=0;
        for(int n=0;n<count;n++)
        {
            var (a,b,seed)=MethodFixture(n);
            var sim=new MatchSim(world);
            var opts=(IList)Read(sim,"_opts");
            T Bind<T>(string name) where T:Delegate =>
                typeof(MatchSim).GetMethod(name,StateFields)!.CreateDelegate<T>(sim);
            var playerType=opts.GetType().GetGenericArguments()[0].GetGenericArguments()[1];
            var trim=(Action<int>)typeof(MatchAudit).GetMethod(nameof(LegacyPassLimit),BindingFlags.Static|BindingFlags.NonPublic)!
                .MakeGenericMethod(playerType).Invoke(null,new object[]{opts})!;
            var filter=Bind<Func<double>>("FilterOptions");
            var pick=Bind<Func<double,double,double,int>>("DrawOption");
            var cap=typeof(MatchSim).GetMethod("CapDribble",StateFields|BindingFlags.Static)!
                .CreateDelegate<Func<double,double,double>>();
            int[] limits={4,6,int.MaxValue};
            double[] caps={0.70,0.85,1};
            var times=new long[3];var capped=new int[3];var means=new double[3];
            var passes=new int[3];var thru=new int[3];var kept=new int[3];
            var unique=new int[3];var changed=new int[3];
            int menus=0,eligible=0;
            var raw=new List<double>();
            sim.OnDribbleEstimate=raw.Add;
            sim.OnPassMenu=temp=>{
                int Kind(object row)=>(int)((ITuple)row)[0]!;
                var saved=opts.Cast<object>().ToArray();
                if(saved.Count(o=>Kind(o) is 0 or 5)<=4)return;
                var same=new object[3,repeats];
                void Restore(){opts.Clear();foreach(var item in saved)opts.Add(item);}
                menus++;
                for(int round=0;round<repeats;round++)
                for(int offset=0;offset<3;offset++)
                {
                    int k=(offset+round+n)%3;
                    Restore();
                    long start=Stopwatch.GetTimestamp();
                    trim(limits[k]);
                    double best=filter();
                    int choice=pick(temp,best,(round+0.5)/repeats);
                    times[k]+=Stopwatch.GetTimestamp()-start;
                    object chosen=opts[choice]!;
                    same[k,round]=chosen;
                    if(Kind(chosen) is 0 or 5)passes[k]++;
                    if(Kind(chosen)==5)thru[k]++;
                    if(round==0)
                    {
                        int retained=opts.Cast<object>().Count(o=>Kind(o) is 0 or 5);
                        if(k==2 && retained>4)eligible++;
                        Expect(retained<=limits[k],"Aday sınırı");
                        kept[k]+=retained;
                    }
                }
                Restore();
                for(int k=0;k<3;k++)
                {
                    var players=new HashSet<object>();
                    for(int j=0;j<repeats;j++)
                    {
                        var item=(ITuple)same[k,j];
                        if(!same[k,j].Equals(same[0,j]))changed[k]++;
                        if((int)item[0]! is 0 or 5 && item[1]!=null)players.Add(item[1]!);
                    }
                    unique[k]+=players.Count;
                }
            };
            var r=sim.Play(a,b,seed);
            // Aynı maç ölçüm kancaları kapalıyken birebir tekrarlanmalı.
            var (a2,b2,_)=MethodFixture(n);
            Expect(hash(r)==hash(new MatchSim(world).Play(a2,b2,seed)),"Menü deneyi maçı etkiledi");
            total+=menus;duels+=raw.Count;
            for(int k=0;k<3;k++)
            {
                long start=Stopwatch.GetTimestamp();
                double sum=0;
                for(int rep=0;rep<128;rep++)foreach(double p in raw)sum+=cap(p,caps[k]);
                long ticks=Stopwatch.GetTimestamp()-start;
                foreach(double p in raw)
                {
                    double value=cap(p,caps[k]);
                    Expect(value<=p+1e-12 && value<=caps[k] && value>=0,"Çalım olasılığı");
                    if(p-value>1e-8)capped[k]++;
                }
                means[k]=sum/Math.Max(1,raw.Count*128);
                double ns=1e9/Stopwatch.Frequency;
                file.WriteLine($"{seed},{(k==2?"all":limits[k])},{menus},{eligible},{kept[k]},{passes[k]},{thru[k]},{unique[k]},{changed[k]},{times[k]*ns/Math.Max(1,menus*repeats):F2},{raw.Count},{capped[k]},{means[k]:F8},{ticks*ns/Math.Max(1,raw.Count*128):F3}");
            }
            Expect(kept[0]<=kept[1] && kept[1]<=kept[2] && means[0]<=means[1]+1e-10 && means[1]<=means[2]+1e-10,"Sınır karşılaştırması");
        }
        Expect(total>0 && duels>0,"Menü ve çalım örnekleri");
    }
}
