using System.Collections;
using System.Text.Json;
using SuperLig.Core.Model;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Kör çalışma için bağımsız bir sıra tohumu. Sonucu değişmeyen çiftler de sunulur.
    public void BlindProfiles(TextWriter output)
    {
        string[] profiles = { "Vision", "Decisions", "Technique", "FirstTouch", "CarryOften", "KillerBalls", "ComeDeep" };
        var random = new Random(51302);
        var clips = new List<(int key,object data)>();
        int pairs = 0;
        foreach (var profile in profiles)
        {
            int different = 0, eligible = 0, close = 0, selectedA = 0, selectedB = 0;
            int size = count + Math.Max(1,count/5);
            var order=Enumerable.Range(0,count).Select(i=>i%2).OrderBy(_=>random.Next()).ToArray();
            for (int n=0;n<size;n++)
            {
                bool neutral = n>=count;
                int seed = 517001 + pairs++;
                var (left,right)=fixtures[n%fixtures.Length];
                var a=Team(left);var b=Team(right);
                foreach (var p in a.Players.Concat(b.Players)) p.PlayStyles.Clear();
                int target=-1;
                List<double[]> Run(bool high, bool wing = false)
                {
                    var sim=new MatchSim(world){KeepFrames=true};
                    sim.Begin(a,b,seed);sim.Frames.Clear();
                    var all=((IEnumerable)Read(sim,"_all")).Cast<object>().Where(p=>(bool)p.GetType().GetProperty("OnPitch")!.GetValue(p)!)
                        .OrderBy(p=>(int)Read(p,"Team")).ThenBy(p=>(string)Read(p,"Slot"),StringComparer.Ordinal).ToArray();
                    Expect(all.Length==22,"blind lineup");
                    object At(int side,string slot)=>all.Single(p=>(int)Read(p,"Team")==side && (string)Read(p,"Slot")==slot);
                    void Call(string key,params object[] args)=>typeof(MatchSim).GetMethod(key,StateFields)!.Invoke(sim,args);
                    var h=At(0,"MCL");var m=At(0,"STC");var ball=Read(sim,"_b");
                    var focus=profile=="ComeDeep"?m:h;
                    target=Array.IndexOf(all,focus);
                    if(Enum.TryParse<Attr>(profile,out var skill))
                    {
                        var attrs=((Attributes)Read(h,"A")).Clone();
                        attrs[skill]=neutral?60:high?99:40;
                        Set(h,"A",attrs);Set(h,"Comp",MatchRatings.Compute((Player)Read(h,"P"),attrs));
                    }
                    else if(high)Set(focus,"Preferences",Enum.Parse<PlayerPreference>(profile));
                    Set(sim,"_tm",60.0); Set(sim,"_kickOffWalk",false);
                    Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                    Set(sim,"_taker",null!);
                    void Place(object p,double x,double y,double v=0)
                    {
                        Set(p,"X",x);Set(p,"Y",y);Set(p,"TX",x);Set(p,"TY",y);Set(p,"VX",v);Set(p,"VY",0d);
                        Set(p,"X0",x);Set(p,"Y0",y);Set(p,"FaceX",(int)Read(p,"Team")==0?1d:-1d);
                        Set(p,"FaceY",0d);Set(p,"NextDecision",60d);Set(p,"Energy",95d);
                    }
                    var layout=new Random(seed);
                    double Shift()=>layout.NextDouble()*4-2;
                    double side=n%2==0?1:-1;
                    double hx=48+Shift(), hy=34+5*side+Shift();
                    foreach(var p in all)
                    {
                        bool home=(int)Read(p,"Team")==0;
                        double x=(int)Read(p,"Row") switch {0=>66,1=>60,2=>43,3=>34,4=>24,_=>4};
                        double y=10+12*(int)Read(p,"Col");
                        if((string)Read(p,"Slot")=="GK"){Place(p,home?4:101,34);continue;}
                        Place(p,home?x+Shift():105-x+Shift(),home?y+Shift():68-y+Shift());
                    }
                    Place(h,hx,hy);
                    bool run=profile is "Vision" or "KillerBalls";
                    Place(m,run?77:profile=="Technique"?hx+29:hx+16+Shift(),hy-7*side+Shift(),run?4.5:0);
                    Place(At(0,"MCR"),hx+6+Shift(),hy-13*side);
                    Place(At(1,"DCL"),80,47+Shift());
                    Place(At(1,"DCR"),80,21+Shift());
                    Place(At(1,"MCR"),hx+Shift(),hy+side*(profile=="FirstTouch"?2.7:5));
                    Place(At(1,"DMC"),hx+12+Shift(),hy+7*side);
                    if(wing)
                    {
                        // İkinci kesitte santrfor stoperi sabit tutar, kanat onun arkasına koşar.
                        Place(h,hx+=8,hy);
                        Place(m,74,34+side*7);
                        Place(At(0,side>0?"WL":"WR"),78+Shift()*0.4,34-side*7+Shift(),5);
                        Place(At(1,"DMC"),hx+3,hy+side*2);
                        Place(At(1,"DCL"),80,50);
                        Place(At(1,"DCR"),80,18);
                        Place(At(1,"MCL"),50,34-side*12);
                        Place(At(1,"DL"),79,8);
                        Place(At(1,"DR"),79,60);
                    }
                    if(profile=="Vision")Set(h,"FaceX",-1d);
                    Set(h,"ReceivedAt",59.5);Set(h,"MustPass",false); Set(h,"RoundCd",65d);
                    Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                    Set(ball,"Holder",h);Set(ball,"LastTeam",0);Set(ball,"X",hx);Set(ball,"Y",hy);
                    if(profile=="FirstTouch")
                    {
                        Set(h,"ReceivedFrom",((Player)Read(m,"P")).Id);Set(h,"ReceivedAt",60d);
                        Set(h,"NextDecision",60.5);
                        Set(ball,"FX0",hx-19);Set(ball,"FY0",hy-7*side);Set(ball,"FX1",hx);Set(ball,"FY1",hy);
                        Set(ball,"FT0",59d);Set(ball,"FT1",60d);
                        Call("FirstContact",h);Call("SyncBallPosition");
                    }
                    else if(profile=="Technique")Call("Pass",h,m,false,false);
                    else if(profile=="ComeDeep")Set(h,"NextDecision",62d);
                    else
                    {
                        Call("Decide");
                        if(!neutral && profile is ("KillerBalls" or "CarryOften"))
                        {
                            int kind=profile=="KillerBalls"?5:1;
                            var options=Choices(sim).ToArray();
                            var offered=options.Where(o=>(int)o[0]! == kind && (kind==5 || !(bool)o[2]!)).ToArray();
                            if(!high && offered.Length>0)
                            {
                                eligible++;
                                if(options.Max(o=>(double)o[3]!)-offered.Max(o=>(double)o[3]!)<=0.2)close++;
                            }
                            if(sim.Decisions.LastOrDefault()?.Kind==kind)
                            {if(high)selectedB++;else selectedA++;}
                        }
                    }
                    Call("Record");
                    for(int i=0;i<8;i++)sim.Step();
                    var frames = new List<double[]>();
                    foreach(var f in sim.Frames)
                    {
                        var frame = new List<double>{f.BallX,f.BallY,f.BallZ};
                        foreach(var p in all){int idx=(int)Read(p,"Idx");frame.Add(f.X[idx]);frame.Add(f.Y[idx]);}
                        Expect(frame.All(double.IsFinite),"finite blind sample");
                        frames.Add(frame.Select(v=>Math.Round(v,3)).ToArray());
                    }
                    return frames;
                }
                var low=Run(false);var high=Run(!neutral);
                if(profile=="KillerBalls")
                {
                    low.AddRange(Run(false,true));high.AddRange(Run(!neutral,true));
                }
                bool same=low.Count==high.Count && low.Zip(high).All(pair=>pair.First.SequenceEqual(pair.Second));
                if(neutral) Expect(same,"neutral pair "+profile);
                else if(!same)different++;
                int key=neutral?2:order[n];
                clips.Add((random.Next(),new{profile,target,key,a=key==0?high:low,b=key==0?low:high}));
            }
            Console.WriteLine($"Blind {profile}: {count} pairs, {size-count} controls, {different} different traces. Offered {eligible}, near best {close}, selected {selectedA} vs {selectedB}");
        }
        var template=File.ReadAllText(Path.Combine("Tools","SimulationBaseline","BlindProfiles.html"));
        output.Write(template.Replace("__MATCH_CLIPS__",JsonSerializer.Serialize(clips.OrderBy(c=>c.key).Select(c=>c.data))));
    }
}
