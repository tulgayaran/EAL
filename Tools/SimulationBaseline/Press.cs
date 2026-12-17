using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;
using System.Reflection;

internal sealed partial class MatchAudit
{
    // Aynı eşleşme ve tohumda ilk takımın üç farklı planını karşılaştır.
    public void Press(TextWriter output)
    {
        CheckPress();
        string[] plans={"LowRegroup","ControlPossession","Gegenpress"};
        var games=Enumerable.Range(0,count).Select(n=>
        {
            int seed=n/3;
            var (a,b)=fixtures[seed%fixtures.Length];
            var team=Team(a);
            team.Tactic.Style=n%3==2 ? TacticStyle.Gegenpress : TacticStyle.ControlPossession;
            if(n%3==0)
            {
                team.Tactic.Set(Instruction.Pressing,-2);
                team.Tactic.Set(Instruction.CounterPress,-1);
            }
            var opponent=Team(b);
            opponent.Tactic.Style=TacticStyle.ControlPossession;
            return (team,opponent,seed:51001+seed);
        }).ToArray();
        var metrics=new int[count][];
        Parallel.For(0,count,Workers,n=>
        {
            var g=games[n];
            var sim=new MatchSim(world){KeepFrames=true};
            sim.Play(g.team,g.opponent,g.seed);
            metrics[n]=InspectPress(sim);
        });
        string[] keys={"held","primary","close","support","changes","starts","regain5","centreBack","exposed",
            "nearPassBy","wideHeld","wideClose","pressBroken","goals","against","failed5","stopped"};
        output.WriteLine("plan,seed,"+string.Join(",",keys));
        for(int i=0;i<count;i++) output.WriteLine($"{plans[i%3]},{games[i].seed},"+string.Join(",",metrics[i]));
        Console.WriteLine(string.Join(" ",keys.Select((s,j)=>s+"="+metrics.Sum(row=>row[j]))));
    }

    static int[] InspectPress(MatchSim sim)
    {
        var f=sim.Frames;
        var roster=sim.Report.Players;
        var ids=sim.FrameIds.Select((id,i)=>(id,i)).ToDictionary(p=>p.id,p=>p.i);
        var field=Enumerable.Range(0,roster.Count).Where(i=>roster[i].Team==0 && roster[i].Slot!="GK").ToArray();
        int held=0,press=0,close=0,extra=0,changes=0,cb=0,noCover=0,past=0,wide=0,wideClose=0;
        int last=-1,lastHolder=-1;
        var windows=Shape(sim,false)[0].Windows;
        for(int k=1;k<f.Count;k++)
        {
            var a=f[k-1]; var b=f[k];
            if (a.Dead || b.T-a.T!=MatchSim.Dt) {last=-1;continue;}
            if(!ids.TryGetValue(a.Holder,out int h)) {last=-1;continue;}
            if(roster[h].Team==0)
            {
                last=-1; continue;
            }
            if(roster[h].Slot=="GK" || a.X[h]<0) {last=-1;continue;}
            // Rol bu adımda, karar öncesindeki mesafe bir önceki karede.
            held++;
            bool flank=a.Y[h]<7 || a.Y[h]>61;
            if(flank) wide++;
            int p=-1;
            foreach(int i in field)
            {
                if(a.X[i]<0) continue;
                if(b.Role[i]==1) p=i;
                if(b.Role[i]==2) extra++;
            }
            if(p<0) {last=-1;continue;}
            press++;
            if(last>=0 && lastHolder==h && last!=p) changes++;
            last=p;lastHolder=h;
            double dx=a.X[h]-a.X[p],dy=a.Y[h]-a.Y[p];
            if(dx*dx+dy*dy<=9)
            {
                close++;
                if(flank) wideClose++;
                // İkisi de topun aynı oyuncuda kaldığı adımda birbirini geçti mi?
                if(dx>=0 && b.Holder==a.Holder && b.X[p]>b.X[h] && b.X[p]-a.X[p]>1 && Math.Abs(b.Y[p]-b.Y[h])<3) past++;
            }
            if(!roster[p].Slot.StartsWith("DC",StringComparison.Ordinal)) continue;
            cb++;
            // Stoper en az 4 m öne çıkmayı hedeflerken arkasında 10 m genişlikte destek var mı?
            if(dx<=5 || b.TX[p]-a.X[p]<4 || a.X[h]<22) continue;
            bool cover=false;
            foreach(int j in field)
                if(j!=p && a.X[j]>=0 && a.X[j]<=a.X[p]+1 && Math.Abs(a.Y[j]-a.Y[p])<10
                    && b.Role[j]!=1 && b.Role[j]!=2){cover=true;break;}
            if(!cover) noCover++;
        }
        Expect(held>0 && close<=press && press<=held && noCover<=cb,"Pres ölçümü");
        return new[]{held,press,close,extra,changes,windows.Starts,windows.Won,cb,noCover,past,wide,wideClose,
            sim.PressBreaks[1],sim.Report.HomeGoals,sim.Report.AwayGoals,windows.Failed,windows.Interrupted};
    }

    void CheckPress()
    {
        foreach(var style in Enum.GetValues<TacticStyle>())
        foreach(var mentality in Enum.GetValues<Mentality>())
        foreach(int fam in new[]{0,50,100})
        {
            var tactic=new Tactic {Style=style,Mentality=mentality,Familiarity=fam};
            double normal=MatchRatings.DialsOf(tactic).CounterPress;
            tactic.Set(Instruction.CounterPress,-1);
            double regroup=MatchRatings.DialsOf(tactic).CounterPress;
            tactic.Set(Instruction.CounterPress,1);
            double counter=MatchRatings.DialsOf(tactic).CounterPress;
            tactic.Set(Instruction.CounterPress,0);
            Expect(regroup<0.5 && counter>=0.6 && regroup<normal && normal<counter
                && MatchRatings.DialsOf(tactic).CounterPress==normal,$"Geçiş emri {style} {mentality} {fam}");
            double original=MatchRatings.DialsOf(tactic).Counter;
            tactic.Set(Instruction.CounterAttack,-1);
            double hold=MatchRatings.DialsOf(tactic).Counter;
            tactic.Set(Instruction.CounterAttack,1);
            double direct=MatchRatings.DialsOf(tactic).Counter;
            tactic.Set(Instruction.CounterAttack,0);
            Expect(hold<=0.3 && hold<original && direct>=0.6 && direct>original &&
                MatchRatings.DialsOf(tactic).Counter==original,$"Hücum geçiş emri {style} {mentality} {fam}");
        }
        for(int t=0;t<2;t++)
        {
            var sim=new MatchSim(world);
            sim.Begin(Team(fixtures[0].A),Team(fixtures[0].B),51001);
            var all=((System.Collections.IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
            var teams=(object[])Read(sim,"_t");
            var team=teams[t]; var plan=Read(team,"D"); var ball=Read(sim,"_b");
            object At(int side,string slot)=>all.Single(p=>(int)Read(p,"Team")==side && (string)Read(p,"Slot")==slot);
            double X(double x)=>t==0?x:105-x;
            double Y(double y)=>t==0?y:68-y;
            object Call(string key,params object[] args)=>typeof(MatchSim).GetMethod(key,StateFields|BindingFlags.Static)!.Invoke(sim,args)!;
            void Place(object p,double x,double y,double vx=0,double vy=0)
            {
                Set(p,"X",X(x)); Set(p,"Y",Y(y)); Set(p,"VX",t==0?vx:-vx); Set(p,"VY",t==0?vy:-vy);
                Set(p,"SVX",Read(p,"VX")); Set(p,"SVY",Read(p,"VY")); Set(p,"Energy",100.0);
                Set(p,"TX",X(x)); Set(p,"TY",Y(y)); Set(p,"BeatenUntil",-100.0);
            }
            void State(string state)=>Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),state));
            var h=At(1-t,"MCL"); var ch=At(t,"MCR");
            foreach(var q in all) Place(q,9,6);
            void Held(double x,double y,double vx=0,double vy=0)
            {
                Place(h,x,y,vx,vy); State("Held");
                Set(ball,"LastTeam",1-t); Set(ball,"Holder",h); Set(ball,"X",X(x)); Set(ball,"Y",Y(y));
            }
            object Primary()
            {
                Set(team,"Press1",null!);
                Call("Behave");
                return Read(team,"Press1");
            }
            Set(sim,"_tm",20.0); Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
            Set(plan,"Press",0.5); Set(plan,"CounterPress",0.5);
            Held(70,34); Place(ch,57,34);
            Set(h,"ReceivedAt",19.5); Set(h,"ReceivedFrom",7);
            double Exposure(double gap,double skill)=>(double)Call("TouchExposure",gap,skill,1.0,0.0);
            Expect(Exposure(0.05,6)>Exposure(0.05,18) && Exposure(0.4,6)==0,"İlk kontrol becerisi ve kontrol payı");
            Set(h,"HeavyTouch",0.0);
            Expect(Primary()==null,"Temiz kontrolde uzak pres");
            Set(h,"HeavyTouch",1.0);
            Expect(Primary()==ch,"Açılan topa pres");
            Set(h,"ReceivedAt",18.5);
            Expect(Primary()==null && (double)Call("TouchCue",h)==0,"Eski kontrol hatası");
            Set(h,"HeavyTouch",0.0);
            Set(h,"ReceivedAt",19.5); Set(h,"AssistFromX",17.0); Set(h,"AssistFromY",34.0);
            Expect((double)Call("BackToGoal",h)>0.9 && Primary()==ch,"Kaleye sırtı dönük alıcı");
            Held(70,34,-3);
            Expect((double)Call("BackToGoal",h)==0 && Primary()==null,"Kaleye doğru hareketli alıcı");
            Held(70,34); Set(h,"AssistFromX",46.0);
            Expect((double)Call("BackToGoal",h)==0 && Primary()==null,"Geriden değil ileriden gelen pas");
            Set(h,"AssistFromX",-1.0); Set(h,"ReceivedAt",17.0);
            var exit=At(1-t,"MCR");
            foreach(double y in new[]{2.0,66.0})
            {
                Held(70,y); Place(ch,58,y);
                Expect(Primary()==ch,"Çizgide kapalı çıkış");
                Place(exit,68,y<34?13:55);
                Expect(Primary()==null,"Çizgiden içeriye açık pas");
                Place(exit,9,6); Held(70,y,0,y<34?4:-4);
                Expect(Primary()==null,"Çizgiden merkeze hızlanma");
            }
            Held(70,34);
            State("Flight"); Set(ball,"Holder",null!); Set(ball,"Receiver",h);
            Set(ball,"X",X(80)); Set(ball,"FX0",X(90)); Set(ball,"FX1",X(60));
            Set(ball,"FY0",Y(34)); Set(ball,"FY1",Y(34)); Set(ball,"IsShot",false);
            Set(ball,"Lofted",false); Set(ball,"Throw",false); Set(ball,"Chip",false);
            Place(ch,64.5,34);
            Set(ball,"FT0",19.5); Set(ball,"FT1",21.0);
            Expect(Primary()==null,"Hızlı pasa uzaktan çıkış");
            Set(ball,"FT0",19.0); Set(ball,"FT1",22.0);
            Expect(Primary()==ch,"Yavaş pasın önüne pres");
            foreach(var flag in new[]{"IsShot","Lofted","Chip","Throw","IsCross"})
            {
                Set(ball,flag,true);
                Expect((double)Call("SlowPassCue")==0,$"{flag} yavaş yerden pas değil");
                Set(ball,flag,false);
            }
            Set(ball,"Receiver",null!); Held(70,34);
            var centre=At(t,"DCL"); var partner=At(t,"DCR");
            Place(ch,9,6); Held(40,34); Place(centre,32,34);
            Expect(Primary()==null,"Kademesiz stoper");
            Place(partner,30,42);
            Expect(Primary()==centre && !(bool)Read(partner,"Pressing"),"Tek kademe ikinci presçi olamaz");
            Place(exit,32,34,-4);
            Expect(Primary()==null,"Boşalan koridora koşan rakip");
            Place(exit,9,6); Place(partner,9,6);
            Held(34,34);
            Expect(Primary()==centre,"Yakın tehlikede stoper müdahalesi");
            Place(centre,9,6); Held(70,34);
            double Eta(object p)=>(double)Call("PressTime",p,X(70),Y(34));
            var far=At(t,"MCL");
            Place(ch,65,34,-4); Place(far,63,34,5);
            Expect(Eta(far)<Eta(ch) && Primary()==far,"Daha uzaktan önce yetişen oyuncu");
            Place(ch,65,34,4); Place(far,63,34,-4);
            Expect(Primary()==ch,"Hareket yönüne göre pres seçimi");
            double fresh=Eta(ch); Set(ch,"Energy",25.0);
            Expect(Eta(ch)>fresh,"Yorgunluk ve varış süresi");
            Place(far,9,6); Place(ch,9,6);
            Held(70,34,-5); Place(ch,65,34); Place(far,72,34,-4);
            Expect(Primary()==ch,"Top sahibinin önündeki oyuncu");
            double sign=t==0?1:-1;
            (double x,double y) Approach() => ((double,double))Call("Contain",ch,h,6*sign,2*sign);
            var closing=Approach();
            Held(70,34,5); var away=Approach();
            Expect(sign*closing.x<sign*away.x && closing.y==away.y,"Rakibin hızına göre fren ve yanal takip");
            Expect(Primary()==far,"Ters yöne koşan top sahibi");
            Held(70,34); Place(far,64,34); Place(ch,64,34); Set(team,"Press1",ch);
            Call("Behave"); Expect(Read(team,"Press1")==ch,"Yakın sürelerde presçi değişimi");
            Place(far,9,6); Place(ch,9,6);
            var wing=At(1-t,"WL");
            // Önceki pozisyonun adam paylaşımını taşıma. Burada iki alıcı da serbest.
            var marked=Read(team,"Marked");
            marked.GetType().GetMethod("Clear")!.Invoke(marked,null);
            Place(ch,65,39); Place(far,65,29); Place(exit,63,43); Place(wing,63,25);
            object? Screen(object q,object? taken=null)=>Read(Call("ScreenOutlet",q,h,taken!),"Item1");
            Expect(Screen(ch)==exit,"İlk çıkış pasını kapatma");
            Expect(Screen(far,exit)==wing,"İkinci çıkış pasını kapatma");
            marked.GetType().GetMethod("Add")!.Invoke(marked,new[]{wing});
            Expect(Screen(far,exit)==null,"Markaj altındaki oyuncuya tekrar çıkma");
            marked.GetType().GetMethod("Clear")!.Invoke(marked,null);
            Place(wing,62,44);
            Expect(Screen(far,exit)==null,"Aynı kanalı iki kez kapatma");
            Place(wing,9,6); Place(exit,9,6);
            Set(plan,"Press",0.70); Set(plan,"CounterPress",0.85); Set(sim,"_turnoverAt",19.5);
            Set(plan,"Width",0.5); Set(plan,"Line",0.5);
            Held(50,34); Place(ch,22,34); Place(far,9,6);
            Expect(Primary()==null,"Desteksiz kayıpta 28 metre uzaktan tek başına pres");
            Place(ch,46,34);
            Expect(Primary()==ch,"Yakın tehlikeye ilk müdahale engellendi");
            Held(70,34); Set(plan,"Width",0.20); Place(ch,53,34);
            Expect(Primary()==null,"Yakında destek yokken dar takımın sahte pres avantajı");
            Set(plan,"Width",0.5);
            Place(ch,55,34); Place(far,55,42);
            Expect(Primary()!=null,"Yerel desteği olan karşı pres");
            Set(far,"Energy",20.0);
            Expect(Primary()==null,"Uzak ve bitkin oyuncu yakın destek sayılmamalı");
            Set(far,"Energy",100.0); Set(far,"BeatenUntil",21.0);
            Expect(Primary()==null,"Geçilmiş oyuncu yakın destek sayılmamalı");
            bool Supported()=>(bool)Call("CounterSupport",team,X(70),Y(34));
            Expect(!Supported(),"Geçilen oyuncu müdahale desteği sağlamaz");
            Place(far,67,35); Set(far,"Energy",20.0);
            Expect(Supported(),"Yakın yorgun oyuncu erişebildiği alanda destek verebilir");
            Place(far,55,42); Set(far,"Energy",20.0);
            Expect(!Supported(),"Yorgun oyuncunun destek mesafesi");
            var retreat=new Tactic{Style=TacticStyle.Gegenpress,Mentality=Mentality.VeryAttacking};
            retreat.Set(Instruction.CounterPress,-1);
            Set(team,"D",MatchRatings.DialsOf(retreat));
            Place(ch,68,34); Place(far,64,32);
            Primary();
            Expect((bool)Read(team,"Regrouping") && !(bool)Read(far,"Pressing"),"Gegenpress ve geri çekilme emri");
            var attack=new Tactic{Style=TacticStyle.ParkTheBus,Mentality=Mentality.VeryDefensive};
            attack.Set(Instruction.CounterPress,1);
            Set(team,"D",MatchRatings.DialsOf(attack));
            Primary();
            Expect(!(bool)Read(team,"Regrouping") && (bool)Read(far,"Pressing"),"Derin savunma ve karşı pres emri");
            var input=(MatchTeamInput)Read(team,"In");
            var counterPlan=new Tactic { Style=TacticStyle.CounterAttack,Mentality=Mentality.VeryAttacking };
            input.Tactic=counterPlan;
            foreach(int instruction in new[]{-1,0,1})
            {
                counterPlan.Set(Instruction.CounterAttack,instruction);
                Set(team,"D",MatchRatings.DialsOf(counterPlan));
                Held(50,34); Place(ch,45,34);
                Set(ball,"Holder",ch); Set(ball,"LastTeam",t); Set(ball,"X",X(45));
                Set(sim,"_pressBrokenAt",19.5); Set(sim,"_pressBrokenTeam",t); Set(sim,"_pressBrokenFor",4.0);
                Expect((bool)Call("CounterActive",t)==(instruction>=0) &&
                    (bool)Call("BreakTrigger",ch)==(instruction>=0),"Geçiş kararı ve açık kontra alanı");
            }
        } // iki hücum yönü
    }
}
