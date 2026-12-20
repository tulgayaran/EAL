using System.Collections;
using System.Reflection;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Ana ve altyapı dosyalarını ayrı say. Boş hücre bir tercih değildir.
    public static void PreferenceInventory(TextWriter output, string main)
    {
        output.WriteLine("file,players,tagged,activePlayers,label,preference,playersWithLabel");
        foreach (var file in new[] { main, PlayerCsvLoader.AcademyPathBeside(main) })
        {
            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            int rows = 0, tagged = 0, active = 0, col = -1;
            foreach (var row in CsvReader.ReadFile(file))
            {
                if (col < 0)
                {
                    col = Array.IndexOf(row, PlayerCsvLoader.ColTraits);
                    Expect(col >= 0, "missing Traits");
                    continue;
                }
                rows++;
                if (col >= row.Length) continue;
                bool has = false, enabled = false;
                foreach (string value in row[col].Split(';').Select(x => x.Trim()).Distinct(StringComparer.Ordinal))
                {
                    if (value.Length == 0) continue;
                    has = true;
                    enabled |= MatchPreferences.Identify(value) != PlayerPreference.None;
                    counts[value] = counts.GetValueOrDefault(value) + 1;
                }
                if (has) tagged++;
                if (enabled) active++;
            }
            foreach (var (label, n) in counts)
            {
                string escaped = label.Replace("\"", "\"\"");
                output.WriteLine($"{Path.GetFileName(file)},{rows},{tagged},{active},\"{escaped}\",{MatchPreferences.Identify(label)},{n}");
            }
        }
    }

    void CheckPreferenceRules()
    {
        var a = Team(fixtures[0].A);
        var b = Team(fixtures[0].B);
        var source = a.Players.Single(p => a.Lineup.Slots[p.Id] == "MCL");
        string[] labels = { "unknown", "Runs With Ball Often", "Runs With Ball Often", "Tries Killer Balls Often", "Comes Deep To Get Ball" };
        source.PlayStyles.Clear();
        source.PlayStyles.AddRange(labels);
        var copy = source.MatchCopy();
        var mask = PlayerPreference.CarryOften | PlayerPreference.KillerBalls | PlayerPreference.ComeDeep;
        Expect(MatchPreferences.Read(copy) == mask && copy.PlayStyles.SequenceEqual(labels), "identity / duplicate");
        copy.PlayStyles.RemoveRange(1, 4);
        Expect(MatchPreferences.Read(copy) == PlayerPreference.None && source.PlayStyles.Count == 5, "unknown / isolated copy");
        foreach (Attr attr in Enum.GetValues<Attr>())
        {
            var at = new Attributes();
            foreach (var (raw, shown, imported) in new[] { (75,15,15), (76,16,15), (80,16,16), (81,17,16) })
            {
                at[attr] = raw;
                Expect(at.Fm(attr) == shown, $"internal {attr}/{raw}");
                at[attr] = Attributes.FromFmRaw(raw);
                Expect(at.Fm(attr) == imported, $"import {attr}/{raw}");
            }
        }
        var sim = new MatchSim(world);
        sim.Begin(a,b,55501);
        Set(sim,"_tm",20.0);
        Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
        var all = ((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
        object At(string slot) => all.Single(p => (int)Read(p,"Team")==0 && (string)Read(p,"Slot")==slot);
        var h = At("MCL"); var m = At("STC"); var ball = Read(sim,"_b");
        var d = Read(Read(h,"Own"),"D");
        Set(h,"X",52d); Set(h,"Y",34d); Set(m,"X",69d); Set(m,"Y",34d);
        Set(ball,"Holder",h); Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
        Expect((PlayerPreference)Read(h,"Preferences")==mask, "binding at kick-off");
        object Call(string key,params object?[] args) => typeof(MatchSim).GetMethod(key,StateFields)!.Invoke(sim,args)!;
        double Weight(int kind, double role = 1, double chance = 0.91, bool air = false) =>
            (double)Call("PreferenceWeight",h,kind,air,m,chance,role);
        Set(d,"Dribble",0.5); Set(d,"Reception",0.5);
        Expect(Weight(1)>1 && Weight(5)>1 && Weight(0)==1 && Weight(2)==1 && Weight(3)==1 && Weight(4)==1, "only applicable options");
        Expect(Weight(1,air:true)==1 && Weight(5,chance:0.10)==1 && Weight(1,chance:0.2)==1, "forced run or closed lane");
        Set(h,"MustPass",true);
        Expect(Weight(1)==1 && Weight(5)==1, "restart exemption");
        Set(h,"MustPass",false);
        Set(d,"Dribble",0.10); Set(d,"Reception",0.0);
        Expect(Weight(1)==1 && Weight(5)==1, "negative team orders");
        Set(d,"Dribble",0.90); Set(d,"Reception",1.0);
        Expect(Weight(1,1.25)==1.25 && Weight(5,1.20)==1.20 && Weight(5,1.05)*1.3<=1.500001 &&
            Weight(1,0.94)<=1, "stack cap and adverse role");
        Set(m,"Preferences",PlayerPreference.ComeDeep);
        Expect((double)Call("CheckToBall",m,h)==0,"run into space");
        Set(d,"Reception",0.5);
        int slot = Array.FindIndex(Lineup.Pitch, x=>x.Code=="STC");
        var input = (MatchTeamInput)Read(Read(m,"Own"),"In");
        double Deep(PlayerRole role,RoleDuty duty)
        {
            Expect(input.Tactic.Roles.Set(slot,RolePlan.Encode(role,duty)), "role set");
            return (double)Call("CheckToBall",m,h);
        }
        double normal = Deep(PlayerRole.CompleteForward,RoleDuty.Support);
        Expect(normal>0 && Deep(PlayerRole.FalseNine,RoleDuty.Support)<normal &&
            Deep(PlayerRole.CompleteForward,RoleDuty.Attack)<normal &&
            Deep(PlayerRole.Poacher,RoleDuty.Attack)==0, "role and duty");
        Deep(PlayerRole.CompleteForward,RoleDuty.Support);
        Set(m,"RunUntil",21.0);
        Expect((double)Call("CheckToBall",m,h)==0,"active run");
        Set(m,"RunUntil",0.0); Set(m,"X",54d);
        Expect((double)Call("CheckToBall",m,h)==0,"already close");
    }

    public void PlayerProfiles(TextWriter output)
    {
        CheckPreferenceRules();
        output.WriteLine("seed,team,profile,level,metric,x,y,control");
        var sums = new Dictionary<string,double[]>();
        for (int n = 0; n < count; n++)
        {
            int team = n % 2, seed = 510001 + n;
            double X(double x) => team==0 ? x : 105-x;
            double Y(double y) => team==0 ? y : 68-y;
            var a = Team(fixtures[0].A); var b = Team(fixtures[0].B);
            foreach (var p in a.Players.Concat(b.Players)) p.PlayStyles.Clear();
            var sim = new MatchSim(world);
            var all = Array.Empty<object>();
            object h=null!, m=null!, ball=null!, own=null!, opp=null!, d=null!;
            object At(string slot) => all.Single(p=>(int)Read(p,"Team")==team && (string)Read(p,"Slot")==slot);
            object Call(string key,params object?[] args) => typeof(MatchSim).GetMethod(key,StateFields)!.Invoke(sim,args)!;
            double F(object p,string field) => (double)Read(p,field);
            void Place(object p,double x,double y)
            {
                Set(p,"X",X(x));Set(p,"X0",X(x));Set(p,"TX",X(x));Set(p,"Y",Y(y));Set(p,"Y0",Y(y));Set(p,"TY",Y(y));
                Set(p,"VX",0d);Set(p,"VY",0d);Set(p,"Energy",95d);
            }
            void Start()
            {
                sim.Begin(a,b,seed);
                Set(sim,"_tm",20.0);Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                all=((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                foreach (var q in all) Place(q,(int)Read(q,"Team")==team ? 7 : 97,6);
                h=At("MCL");m=At("STC");
                own=Read(h,"Own");opp=((object[])Read(sim,"_t"))[1-team];
                d=Read(own,"D");
                Place(h,46,34); Place(m,66,34);
                Set(h,"ReceivedAt",19.5);Set(h,"NextDecision",21d);
                Set(h,"FaceX",team==0?1d:-1d);Set(h,"FaceY",0d);
                ball=Read(sim,"_b");Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                Set(ball,"Holder",h);Set(ball,"LastTeam",team);Set(ball,"X",X(46));Set(ball,"Y",34d);
                Set(sim,"_rng",new Random(seed+421));
            }
            void Skill(Attr attr,int level)
            {
                var stats = ((Attributes)Read(h,"A")).Clone();
                stats[attr]=Math.Min(99,level*5);
                Set(h,"A",stats);Set(h,"Comp",MatchRatings.Compute((Player)Read(h,"P"),stats));
            }
            void Record(string key,int index,int level,double v,double x,double y,double control)
            {
                Expect(double.IsFinite(v+x+y+control), key);
                if(!sums.TryGetValue(key,out var s))sums[key]=s=new double[4];
                s[index]+=v;
                output.WriteLine(FormattableString.Invariant($"{seed},{team},{key},{level},{v:R},{x:R},{y:R},{control:R}"));
            }
            // İki hazır, görülmüş seçenek. Üretimde kullanılan ağırlıklandırma ve örnekleme ile aynı yol.
            int Choose(int kind, double chance, double otherChance, out double weight)
            {
                var opts=(IList)Read(sim,"_opts"); opts.Clear();
                var tuple=opts.GetType().GetGenericArguments()[0];
                var alt=At("MCR");Place(alt,53,44);
                void Add(int k,object? target,double prob) =>
                    opts.Add(Activator.CreateInstance(tuple,k,target,false,0.46,prob,0.8,0.9)!);
                Add(kind,kind==1?null:m,chance);Add(0,alt,otherChance);
                Call("WeightOptions",h,0.10);
                double U(int i)=>F(opts[i]!,"Item4");
                weight=U(0);
                Expect(F(opts[0]!,"Item5")==chance && F(opts[1]!,"Item5")==otherChance,"chance unchanged");
                return (int)Call("PickOption",h,false,false,Math.Max(weight,U(1)))==0?1:0;
            }
            double priorGap=0,priorTime=0;
            for(int i=0;i<4;i++)
            {
                int level=8+4*i;
                Start(); Skill(Attr.Vision,level); Place(m,65,52); Place(At("MCR"),55,34);
                Set(h,"FaceX",team==0?-1d:1d);
                var sight=((bool player,bool run))Call("PassSight",h,m,Math.Sqrt(685),true,true,false);
                var easy=((bool player,bool run))Call("PassSight",h,At("MCR"),9d,false,false,false);
                Expect(easy.player && easy.run && (!sight.run || sight.player),"sight control");
                Record("Vision",i,level,sight.run?1:0,65,52,sight.player?1:0);
                Start(); Skill(Attr.Decisions,level);
                int decision=Choose(0,0.97,0.64,out double read);
                double expected=0.46*(1+0.09*(0.40+0.60*(level-1)/19.0));
                Expect(Math.Abs(read-expected)<1e-9, "decision reading scale");
                Record("Decisions",i,level,decision,66,34,read);
                Start(); Skill(Attr.Technique,level);Place(m,75,42);
                double placed=(double)typeof(MatchSim).GetMethod("PlacedControl",StateFields|BindingFlags.Static)!.Invoke(null,new[]{h})!;
                Expect(placed==(level+((Attributes)Read(h,"A")).Fm(Attr.Composure))/40.0,"placed control scale");
                Call("Pass",h,m,false,false);
                double x=X(F(ball,"FX1")), y=Y(F(ball,"FY1"));
                double error=Math.Sqrt((x-75)*(x-75)+(y-42)*(y-42));
                Record("Technique",i,level,error,x,y,error<=1.5?1:0);
                Start(); Skill(Attr.FirstTouch,level);
                Set(ball,"FX0",X(27));Set(ball,"FY0",Y(27));Set(ball,"FX1",X(46));Set(ball,"FY1",Y(34));
                Set(ball,"FT0",19d);Set(ball,"FT1",20d);
                Call("FirstContact",h);
                double tx=F(h,"TouchX"),ty=F(h,"TouchY");
                double gap=Math.Sqrt(tx*tx+ty*ty), settle=F(h,"ControlUntil")-20;
                Expect(F(ball,"FX0")==X(27) && F(ball,"FY1")==Y(34) && (i==0 || gap<priorGap && settle<priorTime),"first touch isolation");
                Record("FirstTouch",i,level,gap,X(X(46)+tx),Y(Y(34)+ty),settle);
                priorGap=gap;priorTime=settle;

                // Bu durumlar kısa bir maç örneklemesinde hiç yaşanmayabilir.
                Start(); h=At("DCL"); Skill(Attr.Bravery,level);
                var challenger=all.Single(q=>(int)Read(q,"Team")!=team && (string)Read(q,"Slot")=="STC");
                Place(h,30,33.5); Place(challenger,30,34.5);
                double duel=1-(double)Call("AerialChance",challenger,h,X(30),Y(34),1.0,0.0);
                Record("Bravery",i,level,duel,30,34,F(h,"Energy"));
                Start(); Skill(Attr.Determination,level);
                double feedback=(double)typeof(MatchSim).GetMethod("FeedbackResponse",StateFields|BindingFlags.Static)!.Invoke(null,new[]{h})!;
                Record("Determination",i,level,feedback,46,34,F(h,"Energy"));
                Start(); h=At("GK"); Skill(Attr.Punching,level);
                double punching=1-(double)Call("CatchChoice",h,2);
                Record("Punching",i,level,punching,X(F(h,"X")),Y(F(h,"Y")),((Attributes)Read(h,"A")).Fm(Attr.Handling));
            }
            foreach (var pref in new[]{PlayerPreference.CarryOften,PlayerPreference.KillerBalls,PlayerPreference.ComeDeep})
            {
                (double x,double y,double z) baseline=default;
                for(int i=0;i<=1;i++)
                {
                    Start();
                    var actor=pref==PlayerPreference.ComeDeep?m:h;
                    Set(actor,"Preferences",i==0?PlayerPreference.None:pref);
                    if(pref==PlayerPreference.ComeDeep)
                    {
                        double baseX=59+(n%9),baseY=31+(n%7);
                        Place(m,baseX,baseY);
                        var pitch=own.GetType().GetProperty("Pitch")!.GetValue(own)!;
                        var roles=(IDictionary)Call("SupportRoles",own,h,pitch);
                        bool link=roles.Contains(m) && (int)roles[m]! == 2;
                        double px=baseX,py=baseY;
                        if(link)
                        {
                            (px,py)=((double,double))Call("SupportPoint",m,h,own,opp,baseX,baseY,2,new List<(double,double)>(),85d);
                            Expect(px>46 && px<=84,"support lane");
                        }
                        Record(pref.ToString(),i,i,baseX-px,px,py,link?1:0);
                    }
                    else
                    {
                        int kind=pref==PlayerPreference.CarryOften?1:5;
                        int picked=Choose(kind,kind==1?0.91:0.45,0.88,out double w);
                        Record(pref.ToString(),i,i,picked,66,34,w);
                    }
                    // Aynı vuruşa zorlandığında etiket doğrudan pas isabeti veya hız kazandırmamalı.
                    Place(m,75,42); Set(sim,"_rng",new Random(seed+501));
                    Call("Pass",h,m,false,false);
                    var pass=(F(ball,"FX1"),F(ball,"FY1"),F(ball,"FT1"));
                    if(i==0)baseline=pass;else Expect(pass==baseline,"preference execution "+pref);
                }
            }
        }
        foreach(var (key,s) in sums)
        {
            bool attribute = Enum.TryParse<Attr>(key,out _);
            int levels=attribute?4:2;
            Console.WriteLine(key+" "+string.Join(" ",s.Take(levels).Select(v=>(v/count).ToString("F5"))));
            if(count>=500) for(int i=1;i<levels;i++)
                Expect(key is "FirstTouch" or "Technique" ? s[i]<s[i-1] : s[i]>s[i-1],key+" direction");
        }
    }
}
