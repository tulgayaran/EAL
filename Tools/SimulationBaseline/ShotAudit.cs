using System.Collections;
using SuperLig.Core.Model;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Yalnız denetim aracında, vuruştan hemen önceki konumları al. Maç raporuna alan ekleme.
    sealed class ShotAudit
    {
        public const string Header="round,seed,club,hash,minute,phase,chance,goal,dist,xg,id,slot,finish,offball,pace,q,locked,x,y,near,ahead,mark,hold,gain,carry,beat,gkDist,sourceX,sourceY,passAge,passNear,passSide,passLine,passRole,passTarget,passOffset,passSpread,passLoft";
        readonly List<(int id, string fields)> shots = new();
        readonly Dictionary<int,int> seen = new();
        public ShotAudit(MatchSim sim)
        {
            static double D(object a,string key)=>(double)Read(a,key);
            static IEnumerable<object> Pitch(object a) => ((IEnumerable)a.GetType().GetProperty("Pitch",StateFields)!.GetValue(a)!).Cast<object>();
            sim.KeepFrames=true;
            sim.OnShotEstimate=(side,geo,xg,q,locked,roll)=>{
                var teams=(object[])Read(sim,"_t");
                var def=teams[1-side];
                var s=Pitch(teams[side]).Single(o=>{
                    var rec=(PlayerMatch)Read(o,"Rec");
                    return rec.Shots>seen.GetValueOrDefault(rec.PlayerId);
                });
                var player=(Player)Read(s,"P");
                int id=player.Id;
                seen[id]=seen.GetValueOrDefault(id)+1;
                double X(object o)=>side==0?D(o,"X"):105-D(o,"X");
                double Y(object o)=>side==0?D(o,"Y"):68-D(o,"Y");
                double x=X(s),y=Y(s);
                double Dist(object o)=>Math.Sqrt(Math.Pow(x-X(o),2)+Math.Pow(y-Y(o),2));
                var others=Pitch(def).Where(o=>!(bool)Read(o,"_gk")).ToArray();
                double close=others.Select(Dist).DefaultIfEmpty(105).Min();
                double gk=Pitch(def).Where(o=>(bool)Read(o,"_gk")).Select(Dist).DefaultIfEmpty(105).Min();
                int ahead=others.Count(o=>X(o)>=x-0.25 && Math.Abs(Y(o)-y)<=4);
                var marks=(IDictionary)Read(def,"Marks");
                double marker=marks.Keys.Cast<object>().Where(o=>marks[o]==s).Select(Dist).DefaultIfEmpty(-1).Min();
                double hold=D(sim,"_tm")-D(s,"ReceivedAt");
                int gain=(int)Read(s,"GainKind"),beat=(int)Read(s,"BeatN");
                var attr=player.Attributes;
                // Pasın çıktığı ilk karedeki en yakın rakip ve ona verilmiş görev.
                // Şut anında topa sahip oyuncu, topsuz oyuncuların markaj listesinde bulunmayabilir.
                string route="-1,-1,-1,-1,-1,-1,-1,-1,-1";
                if(sim.Frames.Count>0)
                {
                    var ids=sim.FrameIds;
                    int st=ids.ToList().IndexOf(id);
                    double now=D(sim,"_tm");
                    for(int j=sim.Frames.Count-1;j>=0;j--)
                    {
                        var f=sim.Frames[j];
                        if(now-f.T>6 || f.Dead || f.IsShot)break;
                        if(f.Receiver!=id || f.BallState!=1)continue;
                        if(j>0 && sim.Frames[j-1].Receiver==id && sim.Frames[j-1].BallState==1)continue;
                        var start=j>0?sim.Frames[j-1]:f;
                        if(!Present(start,st))break;
                        var ds=others.Select(o=>(int)Read(o,"Idx")).Where(k=>Present(start,k)).ToArray();
                        if(ds.Length==0)break;
                        double Range(int k)=>Math.Sqrt(Math.Pow(start.X[st]-start.X[k],2)+Math.Pow(start.Y[st]-start.Y[k],2));
                        int near=ds.MinBy(Range),sign=side==0?1:-1;
                        double goalSide=sign*(start.X[near]-start.X[st]);
                        double line=ds.Max(k=>sign*(start.X[k]-start.X[st]));
                        double offset=sign*(start.TX[near]-start.X[st]);
                        double advance=sign*(f.BallX-start.X[st]);
                        double spread=ds.Where(k=>k!=near).Select(k=>Math.Sqrt(Math.Pow(start.X[near]-start.X[k],2)+Math.Pow(start.Y[near]-start.Y[k],2))).DefaultIfEmpty(105).Min();
                        route=FormattableString.Invariant($"{now-f.T:F1},{Range(near):F2},{goalSide:F2},{line:F2},{start.Role[near]},{offset:F2},{advance:F2},{spread:F2},{(f.Lofted?1:0)}");
                        break;
                    }
                }
                shots.Add((id,FormattableString.Invariant($"{id},{Read(s,"Slot")},{attr.Fm(Attr.Finishing)},{attr.Fm(Attr.OffTheBall)},{attr.Fm(Attr.Pace)},{q:F6},{(locked?1:0)},{x:F2},{y:F2},{close:F2},{ahead},{marker:F2},{hold:F1},{gain},{D(s,"CarryM"):F2},{beat},{gk:F2},{D(s,"AssistFromX"):F2},{D(s,"AssistFromY"):F2},{route}")));
            };
        }
        public string Lines(MatchReport r,int round,int seed,int home,int away,string hash)
        {
            var events=r.Events.Where(e=>e.Type is MatchEventType.Chance or MatchEventType.Goal).ToList();
            Expect(events.Count==shots.Count,"Vuruş sayısı");
            return string.Join(Environment.NewLine,events.Select((e,i)=>{
                Expect(shots[i].id==e.PlayerId,"Şut sahibi");
                return FormattableString.Invariant($"{round},{seed},{(e.Team==0?home:away)},{hash},{e.Minute},{e.Phase},{e.Chance},{(e.Type==MatchEventType.Goal?1:0)},{e.Dist:F3},{e.Xg:F6},{shots[i].fields}");
            }));
        }
    }
}
