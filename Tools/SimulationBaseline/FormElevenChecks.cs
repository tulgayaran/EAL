using System.Collections;
using System.Reflection;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    public void FormEleven(TextWriter output)
    {
        output.WriteLine("scene,seed,case,a,b,c,d");
        void Log(string scene,int seed,string row,double a,double b,double c=0,double d=0)
        {
            Expect(double.IsFinite(a+b+c+d),scene);
            output.WriteLine(FormattableString.Invariant($"{scene},{seed},{row},{a:F9},{b:F9},{c:F9},{d:F9}"));
        }
        bool Near(double a,double b)=>Math.Abs(a-b)<1e-9;
        world.MatchSalt=world.Settings.Seed;
        var (home,away)=fixtures[0];
        MatchSim engine=null!;
        void Start(int seed,Action<MatchTeamInput,MatchTeamInput>? edit=null)
        {
            var a=Team(home);var b=Team(away);edit?.Invoke(a,b);
            engine=new MatchSim(world);engine.Begin(a,b,seed);
        }
        object At(int team=0,string slot="MCR")=>((IEnumerable)Read(engine,"_all")).Cast<object>()
            .Single(x=>(int)Read(x,"Team")==team && (string)Read(x,"Slot")==slot);
        object Call(string method,params object[] args)=>typeof(MatchSim).GetMethod(method,StateFields|BindingFlags.Static)!.Invoke(engine,args)!;
        double V(object p,string key)=>(double)Read(p,key);
        void Profile(Player player,int older,int recent,int star)
        {
            player.FormStar=0;
            double expected=FormStars.Expected(player);
            player.RecentRatings.Clear();
            player.RecentRatings.AddRange(Enumerable.Repeat(expected+older,5));
            player.RecentRatings.AddRange(Enumerable.Repeat(expected+recent,5));
            player.FormRated=10;player.FormStar=star;
        }
        foreach(var p in Eleven(Team(home)))
        {
            double F(int older,int recent,int star=0)
            {
                Profile(p,older,recent,star);
                return MatchRatings.FormFactor(p);
            }
            double up=F(1,1,1),down=F(-1,-1,-1),recent=F(0,1),old=F(1,0);
            Expect(Near(up,1.024)&&Near(down,.976)&&Near(recent,1.016)&&Near(old,1.008),"unique rating weights");
            Expect(Near(F(1,1,-1),up)&&Near(F(-1,1),1.008)&&Near(F(1,-1),.992),"star independence and reversal");
            Log("form",p.Id,p.Position.ToString(),up,down,recent,old);
            var today=world.Calendar.Today;
            Profile(p,1,1,0);p.FormRated=6;p.LastRatedOn=today;
            FormStars.AfterRating(p,today);Expect(p.FormStar==0,"not enough history");
            FormStars.AfterRating(p,today);Expect(p.FormStar==1,"sustained form");
            int days=GameConfig.Current.FormStarIdleDays;
            Expect(!FormStars.Idle(p,today.AddDays(days))&&FormStars.Idle(p,today.AddDays(days+1)),"idle boundary");
            Expect(p.FormStar==0&&MatchRatings.FormFactor(p)==1,"old ratings after idle");
            p.FormRated=1;Expect(MatchRatings.FormFactor(p)==1,"one match");
            p.FormRated=2;Expect(Near(MatchRatings.FormFactor(p),1.0064),"two matches");
        }
        for(int i=0;i<count;i++)
        {
            int seed=87001+i;
            Start(seed,(a,b)=>{
                foreach(var team in new[]{a,b}) foreach(var p in team.Players)
                {
                    p.Hidden[HiddenAttr.Consistency]=team==a?20:90;
                    Profile(p,1,1,team==a?1:-1);
                }
            });
            for(int side=0;side<=1;side++)
            {
                var q=At(side);var team=Read(q,"Own");
                Expect(Near(V(q,"Form"),1.024),"no extra star multiplier");
                double noise=V(q,"Noise"),day=V(team,"DayForm");
                double measured=(double)Call("Adjusted",q,12.0,1.0);
                Set(q,"Noise",1.0);Set(team,"DayForm",1.0);Set(q,"Form",1.0);
                double neutral=(double)Call("Adjusted",q,12.0,1.0);
                Expect(Near(measured/neutral,1.024*Math.Clamp(noise+day-1,.85,1.15)),"applied once");
                Log("day",seed,side==0?"4":"18",noise,day,measured/neutral/1.024,measured/neutral);
                foreach(double s in new[]{-1.0,1.0})
                {
                    Set(q,"Noise",1+s*.30);Set(team,"DayForm",1+s*.12);
                    Expect(Near((double)Call("Adjusted",q,12.0,1.0)/neutral,1+s*.15),"day tail");
                }
            }
        }
        PlayerMatch Rec(object actor)=>(PlayerMatch)Read(actor,"Rec");
        foreach(int total in new[]{5400,7200})
        foreach(string slot in new[]{"GK","DCL","MCR","STC"})
        foreach(int side in new[]{0,1})
        {
            Start(88101);
            var q=At(side,slot);var r=Rec(q);
            engine.Report.TotalSeconds=total;
            bool defence=slot=="GK"||slot=="DCL";
            double Rate(int on,int off,double defenceTime,int now,double events=0)
            {
                r.OnSecond=on;r.OffSecond=off;r.Points=events;Set(q,"DefensiveSeconds",defenceTime);
                Set(engine,"_tm",(double)now);Call("RefreshResultPts");return r.Points+r.ResultPts;
            }
            const int duration=35*60;
            double clean=defence?duration:0;
            double early=Rate(0,duration,clean,duration);
            double late=Rate(total-duration,-1,clean,total);
            Expect(Near(early,late)&&Near(early,(defence?.08:-.12)*duration/total),"identical minutes");
            double mixed=Rate(0,duration,duration/2,total);
            Expect(Near(mixed,-.02*duration/total),"switch role");
            double a=Rate(0,1799,0,1799,.2),b=Rate(0,1800,0,1800,.2);
            Expect(Math.Abs(a-b)<.001,"minute cliff");
            r.Goals=1;Expect(Near(Rate(total-60,-1,0,total,.5),.5-.12*60/total),"late goal");
            r.Goals=0;r.Red=true;Expect(Near(Rate(0,60,0,total,-.6),-.6-.12*60/total),"early red");
            Expect(FormStars.CountsForForm(r,1),"decisive cameo");
            r.Red=false;r.Points=0;
            Expect(!FormStars.CountsForForm(r,14)&&FormStars.CountsForForm(r,15),"quiet cameo");
            q.GetType().GetProperty("OnPitch")!.SetValue(q,false);Call("RecordScoreForRatings",1-side);
            double frozen=Rate(0,duration,clean,total);
            Expect(Near(frozen,early)&&r.RatingAt(.4)==r.RatingAt(1),"events after exit");
            q.GetType().GetProperty("OnPitch")!.SetValue(q,true);Call("RecordScoreForRatings",1-side);
            double conceded=Rate(0,duration,clean,total);
            Expect(Near(conceded,-.27*duration/total),"goal on pitch");
            q.GetType().GetProperty("OnPitch")!.SetValue(q,false);
            double live=r.RatingAt(1);Call("Finish");
            Expect(r.Rating==live&&Near(r.Points,conceded)&&r.ResultPts==0,"final continuity");
            Log("time",total,slot+side,early,late,mixed,conceded);
        }
        {
            Start(88102);
            var outgoing=At();var team=Read(outgoing,"Own");
            var sub=((IEnumerable)Read(engine,"_all")).Cast<object>()
                .First(q=>(int)Read(q,"Team")==0&&!Rec(q).Played&&!((Player)Read(q,"P")).IsGoalkeeper);
            Call("RecordScoreForRatings",1);
            Set(engine,"_tm",2100.0);Call("Substitute",team,outgoing,sub,"MCR");
            Call("RecordScoreForRatings",0);
            Expect(Rec(sub).Slot=="MCR" && Rec(sub).OnSecond==2100 && Rec(outgoing).OffSecond==2100,"sub position");
            Expect((int)Read(sub,"GoalsAgainst")==0&&(int)Read(outgoing,"GoalsFor")==0,"only own stint");
            Log("sub",88102,"MCR",Rec(outgoing).OffSecond,Rec(sub).OnSecond);
        }
        void Place(object p,int side,double x,double y)
        {
            Set(p,"X",side==0?x:105-x);Set(p,"Y",side==0?y:68-y);
        }
        for(int side=0;side<2;side++)
        {
            Start(88401+side);Set(engine,"_tm",120.0);
            foreach(var q in ((IEnumerable)Read(engine,"_all")).Cast<object>())Place(q,side,42,10);
            var holder=At(side);var forward=At(side,"STC");var back=At(side,"DCL");
            var cover=At(1-side,"DCL");var beaten=At(1-side);
            Place(holder,side,74,34);Place(cover,side,81,38);
            Place(At(1-side,"GK"),side,104,34);Place(At(1-side,"DCR"),side,92,50);
            Call("StartChain",side);
            double Points()=>Rec(cover).Points;
            void Lane()=>Call("CreditClosedLane",holder,back);
            Place(forward,side,88,34);Lane();Expect(Points()==0,"away from lane");
            Place(cover,side,81,34);Place(forward,side,94,34);Lane();Expect(Points()==0,"offside");
            Place(forward,side,88,34);Call("CreditClosedLane",holder,forward);Expect(Points()==0,"progressive pass");
            Lane();double closed=Points();Lane();Expect(closed>0&&Points()==closed,"closed lane once");
            Call("StartChain",side);
            Set(holder,"LastChallenge",119.0);Set(beaten,"FollowOf",holder);Set(beaten,"FollowUntil",123.0);
            Call("CreditCover",cover,holder);Expect(Points()==closed,"distant duel");
            Place(beaten,side,72,34);Place(cover,side,75,34);
            Call("CreditCover",cover,holder);double covered=Points();
            Expect(covered>closed&&Rec(beaten).Points==0&&Rec(cover).Goals+Rec(cover).Assists==0,"cover attribution");
            for(int j=0;j<10;j++){ Call("StartChain",side);Call("CreditCover",cover,holder); }
            Expect(Near(Points(),.18),"bounded positional credit");
            Log("defence",88401+side,"events",closed,covered-closed,Points());
        }
        int lanes=0,covers=0;
        for(int i=0;i<Math.Min(count,24);i++)
        {
            var (a,b)=fixtures[i%4];var left=Team(a);var right=Team(b);
            left.Human=right.Human=false;
            int lane=0,cover=0;var credits=new Dictionary<int,double>();
            engine=new MatchSim(world);
            engine.OnSkillSample=(id,kind,value)=>{
                if(kind=="ClosedLane")lane++;else if(kind=="CoverWon")cover++;else return;
                credits[id]=credits.GetValueOrDefault(id)+value;
            };
            var report=engine.Play(left,right,88501+i);
            foreach(var r in report.Players.Where(x=>x.Played))
                Expect(Lineup.IsPitchCode(r.Slot)&&r.Rating>=3&&r.Rating<=10&&r.RatingAt(1)==r.Rating,"match rating");
            Expect(credits.Values.All(x=>x<=.1800001),"match credit limit");
            int quiet=report.Players.Count(x=>credits.ContainsKey(x.PlayerId)&&x.Goals+x.Assists==0);
            Log("live",88501+i,"defence",lane,cover,quiet,credits.Count);
            lanes+=lane;covers+=cover;
        }
        if(count>=24)Expect(lanes>0&&covers>0,"live lane and cover samples");
        double ShotRating(double difficulty,bool save,bool exposed=false) =>
            (double)Call("KeeperShotPoints",difficulty,save,exposed);
        foreach(double x in new[]{.05,.20,.40,.60,.80,.95})
        {
            double save=ShotRating(x,true),goal=ShotRating(x,false);
            Expect(Near((1-x)*save+x*goal,0)&&Near(save-goal,.4),"balanced shot rating");
            Expect(ShotRating(x,false,true)<=goal,"exposed keeper");
            Log("keeper",0,"difficulty",x,save,goal,ShotRating(x,false,true));
        }
        double onTarget(double offset,double height,double speed)=>
            MatchSim.ExpectedOnTarget(.15,ChanceType.BoxShot,offset,height,speed)!.Value;
        double centre=onTarget(0,1,18),sideShot=onTarget(3,1,18),high=onTarget(3,2.2,18),fast=onTarget(3,2.2,28);
        Expect(centre<sideShot&&sideShot<high&&high<fast,"placement and speed");
        Log("keeper",1,"trajectory",centre,sideShot,high,fast);
        int savedShots=0,goalsAllowed=0;
        for(int i=0;i<count;i++)
        {
            int seed=89801+i,side=i%2;
            (ShotOutcome outcome,double credit) baseline=default;
            foreach(bool recent in new[]{false,true})
            {
                Start(seed);Set(engine,"_tm",30.0);
                Set(engine,"_restart",Enum.Parse(Read(engine,"_restart").GetType(),"None"));
                var ball=Read(engine,"_b");var striker=At(side,"STC");var keeper=At(1-side,"GK");
                foreach(var q in ((IEnumerable)Read(engine,"_all")).Cast<object>())Place(q,side,45,9);
                Place(striker,side,94,34);Place(keeper,side,104.3,34);
                Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                Set(ball,"Holder",striker);Set(ball,"LastTeam",side);Set(ball,"X",V(striker,"X"));Set(ball,"Y",34.0);
                Set(engine,"_lastGoalTm",recent?29.0:-1000.0);
                double value=-1,difficulty=-1;bool scored=false;
                engine.OnShotEstimate=(_,_,xg,_,window,roll)=>{value=xg;Expect(!window,"unexpected goal lock");scored=roll;};
                engine.OnTargetTrajectory=(y,z,s,_)=>difficulty=MatchSim.ExpectedOnTarget(value,ChanceType.Penalty,y,z,s)!.Value;
                Call("Shoot",striker,ChanceType.Penalty,null!); ResolveTestShot(engine);
                var outcome=(ShotOutcome)Read(ball,"Outcome");
                var credit=Rec(keeper).Points;
                if(outcome==ShotOutcome.Saved||outcome==ShotOutcome.Goal)
                {
                    bool save=outcome==ShotOutcome.Saved;
                    Expect(difficulty>0 && Near(credit,ShotRating(difficulty,save)),"single keeper credit");
                    if(save)savedShots++;else goalsAllowed++;
                }
                else Expect(credit==0,"off target");
                Expect(value>=0 && scored==(outcome==ShotOutcome.Goal),"shot roll");
                if(!recent)baseline=(outcome,credit);
                else Expect(baseline==(outcome,credit),"recent goal changed keeper credit or outcome");
                Log("strike",seed,recent?"recent":"open",(int)outcome,difficulty,credit,0);
            }
        }
        if(count>=96)Expect(savedShots>0&&goalsAllowed>0,"all shot cases");
    }
}
