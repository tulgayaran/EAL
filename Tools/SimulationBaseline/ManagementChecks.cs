using System.Collections;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Aynı maçları sürümler arasında karşılaştırmak için menajer planlarını tek iş parçacığında hazırla.
    public void ManagementMatches(TextWriter output)
    {
        var clubs=world.SuperLigClubs.Where(c=>!c.IsHuman && c.PlayerIds.Count>=14).OrderBy(c=>c.Id).ToArray();
        MatchTeamInput Prepare(Club club, Club rival, bool home)
        {
            var plan=new Tactic();
            AiTactics.Prepare(world,club,rival,plan,new AiTactics.Context { Home=home, Date=world.Settings.FirstMatchDay });
            var t=Team(club,plan.Lineup);
            t.Home=home; t.Crowd=1; t.Tactic=plan; t.Human=false;
            t.AiProfile=AiTactics.ProfileOf(world,club);
            t.StyleInstr=AiTactics.SeasonInstructionsAll(world,club,t.Lineup);
            t.Fam=club.Familiarity.Clone();
            return t;
        }
        var names=(from a in clubs from b in clubs where a!=b select (a,b)).ToArray();
        var jobs=Enumerable.Range(0,count).Select(i=>{
            var (a,b)=names[i%names.Length];
            return (home:Prepare(a,b,true),away:Prepare(b,a,false));
        }).ToArray();
        var rows=new List<string>[count];
        Parallel.For(0,count,Workers,i=>{
            int seed=720001+i;
            var sim=new MatchSim(world);
            var r=sim.Play(jobs[i].home,jobs[i].away,seed);
            CheckStats(r,seed);
            rows[i]=new List<string>();
            for(int side=0;side<2;side++)
            {
                var log=r.TacticLog.Where(l=>l.Team==side).ToList();
                var subs=r.Events.Where(e=>e.Team==side && e.Type==MatchEventType.Substitution && e.OtherId>0).ToList();
                int left=sim.SubsLeft(side), windows=sim.SubWindowsLeft(side);
                Expect(left>=0 && windows>=0 && subs.Count+left==GameConfig.Current.MatchSubs,"Değişiklik bütçesi "+seed);
                Expect(subs.Select(q=>q.PlayerId).Distinct().Count()==subs.Count,"İkinci kez giriş "+seed);
                var slots=sim.SlotsOf(side);
                Expect(slots.Distinct().Count()==slots.Count && slots.All(Lineup.IsPitchCode),"Diziliş "+seed);
                string prefix=$"{seed},{side},{(side==0?r.HomeGoals:r.AwayGoals)},{subs.Count},{left},{windows},{log.Sum(l=>l.Text.Length)}";
                rows[i].Add(prefix+",-1,summary");
                foreach(var e in subs)
                {
                    var entry=log.LastOrDefault(l=>Math.Abs(l.At-e.At)<0.1 && l.Kind=="SUB");
                    string reason=entry==null?"other":entry.Text.StartsWith("fatigue")?"fatigue":
                        entry.Text.StartsWith("second yellow")?"card":"tactical";
                    double min=e.At<=r.FirstHalfSeconds?e.At/60.0:45+(e.At-r.FirstHalfSeconds)/60.0;
                    rows[i].Add(prefix+FormattableString.Invariant($",{min:F3},{reason}"));
                }
            }
        });
        output.WriteLine("seed,team,goals,subs,left,windows,logChars,minute,reason");
        foreach(var row in rows.SelectMany(t=>t)) output.WriteLine(row);
    }
    public void ManagerDecisions(TextWriter output)
    {
        output.WriteLine("seed,side,scenario,margin,subsLeft,windowsLeft,reviews");
        for(int n=0;n<count;n++)
        for(int side=0;side<2;side++)
        foreach(string scene in new[]{"poacher","creator","rested","unfamiliar","lowQuality","lowEnergy","second","secondWeak",
            "lastDefend","lastChase","aggregate","levelET","late","severe","event","cooldown","forward","red","coast","human","support","defend"})
        {
            int seed=720100+n;
            var c=new ScoreCase(this,side,seed,scene=="human"?null:AiProfile.Balanced);
            var t=c.Squad; var sim=c.Sim;
            var all=((IEnumerable)Read(t,"All")).Cast<object>().ToArray();
            bool On(object p)=>(bool)Read(p,"_on");
            Player Who(object p)=>(Player)Read(p,"P");
            string Slot(object p)=>(string)Read(p,"Slot");
            object At(string slot)=>all.Single(p=>On(p) && Slot(p)==slot);
            var bench=all.Where(p=>!On(p) && !Who(p).IsGoalkeeper).ToList();
            var h=At("STC");var cb=At("DCL");var fin=bench[0];var play=bench[1];var back=bench[2];
            void Profile(object p,Position pos,int value)
            {
                var player=Who(p);
                player.Position=pos; player.PositionRatings.Clear(); player.AltPositions.Clear();
                foreach(var a in Enum.GetValues<Attr>()) player.Attributes[a]=5*value;
            }
            foreach(var p in all)
            {
                Set(p,"Energy",On(p)?90d:95d);
                Set(p,"Load",default(Fitness.MatchLoad)); Set(p,"ReturnLoad",0d);
            }
            foreach(var p in bench) Profile(p,Position.LB,6);
            Profile(h,Position.ST,13); Profile(fin,Position.ST,6); Profile(play,Position.ST,13);
            Profile(cb,Position.CB,14); Profile(back,Position.CB,16);
            foreach(var attr in new[]{Attr.Finishing,Attr.OffTheBall,Attr.Composure,Attr.Anticipation})
                Who(fin).Attributes[attr]=90;
            foreach(var attr in new[]{Attr.Passing,Attr.Vision,Attr.FirstTouch,Attr.Teamwork})
                Who(play).Attributes[attr]=95;
            int code=scene=="creator"?RolePlan.Encode(PlayerRole.FalseNine,RoleDuty.Support):RolePlan.Encode(PlayerRole.Poacher,RoleDuty.Attack);
            Expect(c.Input.Tactic.Roles.Set(Array.FindIndex(Lineup.Pitch,q=>q.Code=="STC"),code),"Forvet görevi");
            int minute=scene=="late"?93:scene=="severe"?51:scene=="forward"?85:79;
            int margin=scene is "lastDefend" or "aggregate" or "red"?1:scene is "levelET" or "second" or "secondWeak"?0:-1;
            c.At(minute,margin);
            if(scene is "aggregate" or "red" or "levelET")
                Set(sim,"_ko",new KnockoutRule{ExtraTime=true,SecondLeg=true,HomeCarry=side==1 && margin==1?3:0,AwayCarry=side==0 && margin==1?3:0});
            if(scene is "lastDefend" or "lastChase" or "aggregate" or "levelET")
            {
                Set(t,"SubsLeft",1);Set(t,"WindowsLeft",1);
                var rec=(PlayerMatch)Read(cb,"Rec");rec.Yellow=1;rec.Fouls=3;
                if(scene=="levelET")Set(cb,"Energy",54d);
            }
            else if(scene is "support" or "defend")
            {
                var mid=At("MCL"); Profile(mid,Position.CM,13); Set(mid,"Energy",50d);
                Profile(fin,Position.CM,15); Profile(play,Position.CM,15);
                Who(fin).Attributes[Attr.Teamwork]=95; Who(play).Attributes[Attr.Positioning]=95;
                int job=RolePlan.Encode(PlayerRole.DeepLyingPlaymaker,scene=="support"?RoleDuty.Support:RoleDuty.Defend);
                Expect(c.Input.Tactic.Roles.Set(Array.FindIndex(Lineup.Pitch,q=>q.Code=="MCL"),job),"Merkez görevi");
                c.Call("AutoSubs");
                Expect(!On(mid) && On(scene=="support"?fin:play),"Yalnız görev değişti "+scene);
            }
            else if(scene=="red")
            {
                Expect((int)c.Call("ScoreMargin",side)! == -2 && sim.DebugSendOffSlot(side,"DCL"),"İkinci maçta ihraç");
                c.Call("AiManage");
                Expect(c.Input.Tactic.Mentality>Mentality.Balanced && sim.SlotsOf(side).Count==9,"Toplam skorda geride");
                Expect(sim.Report.TacticLog.Any(l=>l.Kind=="MAN DOWN" && l.Team==side),"Boş mevki kararı");
            }
            else if(scene=="coast")
            {
                Set(t,"CoastDrawn",true);Set(t,"CoastPick",true);
                int threshold=GameConfig.Current.MatchCoastLead;
                // Kenar bağırışı bağımsız bir geçici tempo etkisidir. Yalnız skoru değiştir.
                Set(t,"ShoutAt",3900d); Set(t,"ShoutCd",900d);
                c.At(68,threshold-1);
                double normal=c.D.Tempo;
                c.At(68,threshold);c.Call("AiManage");
                Expect((bool)Read(t,"CoastOn") && c.D.Tempo<normal,"Üstünlükte tempo");
                Set(sim,"_ko",new KnockoutRule{SecondLeg=true,HomeCarry=side==1?threshold:0,AwayCarry=side==0?threshold:0});
                c.At(68,threshold);c.Call("AiManage");
                Expect(!(bool)Read(t,"CoastOn") && c.D.Tempo==normal &&
                    sim.Report.TacticLog.Count(l=>l.Team==side && l.Text.Contains("ease off"))==2,"Toplam skora dön");
            }
            else if(scene=="forward")
            {
                Set(t,"AiAttSubs",1); Set(t,"AiShape",1);
                c.Call("AiManage");
                Expect(On(fin) && Slot(fin)=="STL" && On(h) && c.Input.Tactic.Roles.At("STL")!=0,"Ek forvet mevki ve görevi");
                Expect(sim.SlotsOf(side).Count(s=>s is "DCL" or "DCR" or "DC")>=2,"Stoper dengesi");
            }
            else
            {
                Set(h,"Energy",scene=="rested"?84d:scene=="severe"?39d:52d);
                if(scene is "second" or "secondWeak") Set(cb,"Energy",46d);
                if(scene is "lowQuality" or "secondWeak") {Profile(fin,Position.ST,4);Profile(play,Position.ST,5);}
                if(scene=="unfamiliar") Profile(fin,Position.LB,19);
                if(scene=="lowEnergy") {Set(fin,"Energy",45d);Set(play,"Energy",48d);}
                if(scene is "event" or "cooldown")
                {
                    Set(t,"LastSubCheck",sim.Time-(scene=="event"?60d:15d));
                    Set(t,"ReviewMargin",0);
                }
            }
            if(scene is not ("forward" or "red" or "coast" or "support" or "defend"))
            {
                c.Call("AutoSubs");
                int left=sim.SubsLeft(side); c.Call("AutoSubs");
                Expect(left==sim.SubsLeft(side),"Aynı duruş iki kez işlendi");
                bool replace=scene is "poacher" or "creator" or "second" or "late" or "severe" or "event" or "unfamiliar";
                Expect(On(h)!=replace && On(cb)!=(scene is "lastDefend" or "second" or "secondWeak"),scene+" değişiklik");
                if(replace)
                {
                    Expect(On(scene is "creator" or "unfamiliar"?play:fin),scene+" yedek");
                    var review=sim.Report.TacticLog.First(l=>l.Team==side && l.Kind=="SUB REVIEW" && l.Text.Contains(" STC "));
                    Expect(review.Text.Contains(Who(fin).Id+"/") && review.Text.Contains(Who(play).Id+"/"),"Alternatifler");
                }
                if(scene=="secondWeak")Expect(sim.Report.TacticLog.Any(l=>l.Text.Contains(" STC ") && l.Text.Contains("/quality")),"İkinci adayın kalitesi");
                if(scene=="lastDefend")Expect(left==0 && sim.SubWindowsLeft(side)==0 && On(back),"Son hak");
                if(scene=="second")Expect(left==GameConfig.Current.MatchSubs-2 && sim.SubWindowsLeft(side)==GameConfig.Current.MatchSubWindows-1,"Çift değişiklik");
                if(scene=="human")Expect(sim.Report.TacticLog.All(l=>l.Team!=side),"İnsan yönetimi");
            }
            var occupied=all.Where(On).Select(Slot).ToList();
            Expect(occupied.Distinct().Count()==occupied.Count && occupied.Count(s=>s=="GK")==1,"Çakışan mevki");
            if(scene is "red" or "forward")
            {
                var roles=c.Input.Tactic.Roles;
                Expect(roles.Selected().All(i=>occupied.Contains(Lineup.Pitch[i].Code) && RolePlan.Accepts(i,roles[i])) &&
                    occupied.All(s=>roles.At(s)!=0),"Rol ve mevki eşleşmesi");
            }
            int reviews=sim.Report.TacticLog.Count(l=>l.Team==side && l.Kind=="SUB REVIEW");
            output.WriteLine($"{seed},{side},{scene},{c.Call("ScoreMargin",side)},{sim.SubsLeft(side)},{sim.SubWindowsLeft(side)},{reviews}");
        }
    }
}
