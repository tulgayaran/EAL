using System.Collections;
using System.Reflection;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Tüm koordinatlar hücum yönüne göre. Her deneme maçın kendi oyuncu kopyasında çalışır.
    public void Scoring(TextWriter output) => TechnicalChecks(output,"scoring");
    public void OffsideChecks(TextWriter output) => TechnicalChecks(output,"flags");
    public void TechnicalChecks(TextWriter output, string mode="tech")
    {
        output.WriteLine(mode switch {
            "scoring"=>"team,seed,scene,xg,q,locked,roll,shots,goals,saves,points,keeperPoints,mood,keeperMood",
            "flags"=>"team,seed,scene,flagged,whistles",
            _=>"team,seed,scene,value,other" });
        int[] bothChoices = new int[2];
        double[] flankGain = new double[2], closeGain = new double[2];
        for(int team=0;team<2;team++)
        for(int n=0;n<count;n++)
        {
            int seed=91001+n;
            double dir=team==0?1:-1;
            double X(double x)=>team==0?x:105-x;
            double Y(double y)=>team==0?y:68-y;
            double offset=(n+0.5)/count-0.5;
            var a=Team(fixtures[0].A);var b=Team(fixtures[0].B);
            MatchSim sim=null!;
            object ball=null!,own=null!,opp=null!,plan=null!,h=null!;
            object[] all=Array.Empty<object>();
            object At(string slot,int? who=null)=>all.Single(p=>(int)Read(p,"Team")==(who??team) && (string)Read(p,"Slot")==slot);
            object Call(string method,params object[] args)=>typeof(MatchSim).GetMethod(method,StateFields|BindingFlags.Static)!.Invoke(sim,args)!;
            void Place(object p,double x,double y,double vx=0,double vy=0)
            {
                Set(p,"X",X(x));Set(p,"Y",Y(y));Set(p,"TX",X(x));Set(p,"TY",Y(y));
                Set(p,"X0",X(x));Set(p,"Y0",Y(y));Set(p,"VX",dir*vx);Set(p,"VY",dir*vy);
                Set(p,"SVX",dir*vx);Set(p,"SVY",dir*vy);Set(p,"Energy",95.0);
                Set(p,"NextDecision",21.0);Set(p,"ReqCd",50.0);Set(p,"ShakeCd",50.0);
                Set(p,"NoiseX",0.0);Set(p,"NoiseY",0.0);Set(p,"BeatenUntil",-100.0);
            }
            void Skill(object p,Attr attr,int v)
            {
                var copy=((Attributes)Read(p,"A")).Clone();copy[attr]=5*v;Set(p,"A",copy);
            }
            void Start(double x,double y,double reception=0.5)
            {
                sim=new MatchSim(world);sim.Begin(a,b,seed);
                Set(sim,"_tm",20.0);Set(sim,"_restart",Enum.Parse(Read(sim,"_restart").GetType(),"None"));
                var sides=(object[])Read(sim,"_t");own=sides[team];opp=sides[1-team];plan=Read(own,"D");
                all=((IEnumerable)Read(sim,"_all")).Cast<object>().ToArray();
                foreach(var q in all)Place(q,(int)Read(q,"Team")==team?5:98,5);
                h=At("MCL");Place(h,x,y);Set(h,"ReceivedAt",18.0);
                ball=Read(sim,"_b");Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Held"));
                Set(ball,"Holder",h);Set(ball,"LastTeam",team);Set(ball,"X",X(x));Set(ball,"Y",Y(y));
                Set(plan,"Reception",reception);Set(h,"FaceX",dir);Set(h,"FaceY",0.0);
                Place(At("GK",1-team),103,34);
            }
            var data=new Dictionary<string,(double a,double b)>();
            void Record(string name,double v,double u=0)
            {
                Expect(double.IsFinite(v)&&double.IsFinite(u),name);
                data.Add(name,(v,u));output.WriteLine($"{team},{seed},{name},{v:F8},{u:F8}");
            }

            double F(object player,string key)=>(double)Read(player,key);
            if (mode=="flags")
            {
                foreach (var scene in new[] { "level","ownHalf","behindBall","goalKick","active","passive","loose","defenderControl","delayed" })
                {
                    Start(scene=="behindBall"?66:42,34);
                    double line=scene=="ownHalf"?45:62;
                    foreach(var p in all.Where(p=>(int)Read(p,"Team")!=team)) Place(p,line,12);
                    Place(At("GK",1-team),103,34);
                    var target=At("STC");
                    Place(target,scene=="ownHalf"?51:scene=="level"?62:scene=="delayed"?92:64,34);
                    if(scene=="goalKick") Set(sim,"_gkKick",h);
                    Call("MarkOffside",h,target);
                    bool flagged=scene is "active" or "passive" or "loose" or "defenderControl" or "delayed";
                    Expect(sim.OffsideFlagged[team]==(flagged?1:0) && sim.Report.Stats[team].Offsides==0,scene);
                    if(scene=="delayed")
                    {
                        Call("LateStart");
                        Set(ball,"X",X(92));Set(ball,"Holder",target);
                        Call("Shoot",target,ChanceType.BoxShot,null!); ResolveTestShot(sim);
                        Set(sim,"_tm",25.0);
                        Call("LateOffsideTick");
                        Expect(sim.Report.Stats[team].Shots==0 && sim.Report.Stats[team].Xg==0 &&
                            !sim.Report.Events.Any(e=>e.Type is MatchEventType.Chance or MatchEventType.Goal),scene);
                    }
                    else
                    {
                        if(scene=="loose") Call("Loose",X(64),Y(34),0.0,0.0,team,0.0,0.0,0);
                        var receiver=scene=="passive"?At("MCR"):scene=="defenderControl"?At("DCL",1-team):target;
                        Call("Gain",receiver,scene=="defenderControl",0.0);
                    }
                    int whistles=scene is "active" or "loose" or "delayed"?1:0;
                    Expect(sim.Report.Stats[team].Offsides==whistles && sim.Report.Events.Count(e=>e.Type==MatchEventType.Offside)==whistles &&
                        Read(sim,"_offP")==null && Read(sim,"_lateP")==null,scene);
                    output.WriteLine($"{team},{seed},{scene},{sim.OffsideFlagged[team]},{whistles}");
                }
                // Aynı pas iki yönde. Çizgi ve top vuruş anına, vuruş yeri müdahale anına ait.
                foreach (string scene in new[] { "closeLine","return","onsideRun","deflect","stretch","played","behind",
                    "passiveMiss","challenge","keeperView","clearView","save","post","blocked","newPass","laterPlayer" })
                {
                    Start(48,34);
                    foreach(var q in all.Where(q=>(int)Read(q,"Team")!=team)) Place(q,62,14);
                    var defender=At("DCL",1-team);
                    var keeper=At("GK",1-team);
                    Place(keeper,103,34);
                    var target=At("STC");
                    bool view=scene=="keeperView" || scene=="clearView";
                    double kickX=view?101:scene=="closeLine"?62.1:scene=="onsideRun"?61:64;
                    Place(target,kickX,scene=="clearView"?36:34);
                    if(view)
                    {
                        Place(h,83,34);Set(ball,"X",X(83));
                        Call("Shoot",h,ChanceType.BoxShot,null!); ResolveTestShot(sim);
                    }
                    else
                    {
                        Call("MarkOffside",h,scene=="laterPlayer"?At("MCR"):target);
                        var snapshot=(IList)Read(sim,"_offFrame");
                        Expect(snapshot.Count==22,"Vuruş anında 22 futbolcu");
                        Place(defender,67,15);
                        double meet=scene=="return"?49:66;
                        Place(target,meet,35);
                        Set(sim,"_tm",21.5);
                        Set(ball,"X",X(64));Set(ball,"Y",Y(35));
                        Set(ball,"Passer",h);
                        if(scene=="newPass")
                        {
                            Place(At("MCR"),65,35);
                            Call("MarkOffside",At("MCR"),target);
                        }
                        if(scene=="passiveMiss")
                        {
                            Place(target,67.1,35);
                            Set(ball,"Receiver",target);
                            Set(ball,"FX0",X(48));Set(ball,"FY0",Y(34));
                            Set(ball,"FX1",X(64));Set(ball,"FY1",Y(35));
                            Set(ball,"FT0",20d);Set(ball,"FT1",21.5);
                            Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Flight"));
                            Set(sim,"_segX0",X(61));Set(sim,"_segY0",Y(35));
                            Set(sim,"_segU",1d);Set(sim,"_segU0",0.8);Set(sim,"_flightPending",true);
                            Call("FlightResolve");
                            Expect(Read(ball,"State").ToString()=="Loose","Temassız pas");
                        }
                        else if(scene=="challenge")
                        {
                            Place(defender,64,35);
                            Place(target,64.7,35,-3);
                            Call("Loose",X(64),Y(35),0d,0d,1-team,0d,0d,1);
                            Call("TryLoosePickup");
                        }
                        else
                        {
                            if(scene is "deflect" or "stretch" or "played")
                            {
                                Place(defender,64,35);
                                Call("DefenderContact",defender,scene=="deflect"?0.15:1.5,scene=="stretch"?2d:0.6);
                                Call("Loose",X(64),Y(35),0d,0d,1-team,0d,0d,1);
                            }
                            if(scene=="behind") Call("Clearance",defender);
                            if(scene is "save" or "post" or "blocked")
                            {
                                Set(ball,"IsShot",true);
                                Set(ball,"Outcome",Enum.Parse(Read(ball,"Outcome").GetType(),scene=="save"?"Saved":scene=="post"?"Post":"Blocked"));
                                Set(sim,"_lastShotTeam",team);Set(sim,"_saveKind",2);
                                if(scene=="blocked") Set(sim,"_shotBlocker",defender);
                                if(scene=="post") Call("Loose",X(104.9),Y(37.6),-4d,1d,team,0.5,0d,8);
                                else Call("ShotLanded");
                            }
                            Set(ball,"X",X(meet));Set(ball,"Y",Y(35));
                            Call("Gain",target,false,0d);
                        }
                        if(scene=="return")
                            Expect(Math.Abs(F(sim,"_restartX")-X(49))<1e-6 && Math.Abs(F(sim,"_restartY")-Y(35))<1e-6 &&
                                Math.Abs(sim.Report.Events.Last(e=>e.Type==MatchEventType.Offside).Margin-2)<1e-6,"İhlal yeri ve pas anındaki mesafe");
                    }
                    int whistles=scene is "onsideRun" or "played" or "behind" or "passiveMiss" or "clearView" or "newPass"?0:1;
                    Expect(sim.Report.Stats[team].Offsides==whistles &&
                        sim.Report.Events.Count(e=>e.Type==MatchEventType.Offside)==whistles,"Ofsayt "+scene);
                    output.WriteLine($"{team},{seed},{scene},{sim.OffsideFlagged[team]},{whistles}");
                }
                continue;
            }
            if (mode=="history")
            {
                foreach (var type in new[] { ChanceType.BoxShot, ChanceType.Header, ChanceType.LongShot, ChanceType.Penalty, ChanceType.FreeKick })
                {
                    (double xg, double q) Strike(int goals, int shots)
                    {
                        Start(type==ChanceType.LongShot ? 78 : 90, 34);
                        var prior=(PlayerMatch)Read(h,"Rec");
                        prior.Goals=goals;
                        prior.Shots=shots;
                        (double xg,double q) result=default;
                        sim.OnShotEstimate=(_,_,xg,q,locked,_)=>{
                            Expect(!locked,"Kontrollü vuruş gol aralığına takıldı");
                            result=(xg,q);
                        };
                        Call("Shoot",h,type,null!); ResolveTestShot(sim);
                        Expect(result.q>0, "Vuruş kaydedilmedi");
                        return result;
                    }
                    var first=Strike(0,0);
                    var third=Strike(3,3);
                    var many=Strike(0,9);
                    Expect(first==many,"Önceki şutlar vuruşu etkiledi");
                    Record(type+"Many",many.xg,many.q);
                    Expect(first==third,"Önceki goller vuruşu etkiledi");
                    Record(type+"First",first.xg,first.q);
                    Record(type+"Third",third.xg,third.q);
                }
                Start(89,34);
                double Danger(bool cross=false)=>(double)Call("MarkingDanger",h,16.0,34.0,cross);
                foreach(var attr in new[]{Attr.Finishing,Attr.OffTheBall,Attr.Anticipation,Attr.Pace,Attr.Heading,Attr.JumpingReach})
                    Skill(h,attr,10);
                double zero=Danger();
                for(int i=0;i<8;i++)Call("ObserveChance",h,0.03);
                double distant=Danger();
                Call("ObserveChance",h,0.30);
                Call("ObserveChance",h,0.30);
                double dangerous=Danger();
                Expect(zero==distant && distant<dangerous,"Uzak şut ile net fırsat ayrılmadı");
                Set(sim,"_tm",920.0);
                Expect(Danger()==zero,"Fırsat belleği sönmedi");
                Record("Danger",distant,dangerous);
                Skill(h,Attr.Heading,18);Skill(h,Attr.JumpingReach,18);
                Expect(Danger(true)>Danger(),"Orta tehdidi");
                Record("AerialThreat",Danger(),Danger(true));
                Skill(h,Attr.Finishing,18);Skill(h,Attr.OffTheBall,18);
                double waiting=Danger();
                Place(h,89,34,6);
                Expect(Danger()>waiting && waiting>zero,"Koşu ve bitiricilik tehdidi");
                Record("RunningThreat",waiting,Danger());
                var marker=At("DCL",1-team);
                Skill(marker,Attr.Pace,5);Skill(marker,Attr.JumpingReach,18);
                double fit=(double)Call("MarkerFit",marker,false);
                double aerialFit=(double)Call("MarkerFit",marker,true);
                Expect(aerialFit>fit,"Markaj eşleşmesi");
                Record("MarkerFit",fit,aerialFit);
                // İki takım yönünde aynı stoper. Enine destek diğer koridoru açıyor.
                Start(81,24);
                var nine=At("STC"); Place(nine,90,28);
                var cover=At("DCR",1-team);
                Set(nine,"MarkDanger",0.9);
                double Cover()=>(double)Call("CoverLane",cover,h,15.0,34.0);
                double centre=Cover();
                var marked=Read(opp,"Marked");
                marked.GetType().GetMethod("Add")!.Invoke(marked,new[]{nine});
                double slide=Cover();
                Expect(centre==34 && slide>centre && slide<=centre+2.5 && 40-slide<40-centre &&
                    slide-28>centre-28,"İkinci savunmacının kademe sınırı");
                Record("CoverShift",centre,slide);
                Place(At("MCR"),91,40);
                Expect(Cover()==centre,"Ters taraftaki serbest koşucu");
                Record("OppositeLane",slide,Cover());
                // Aynı iki alıcıdan biri daha iyi vuruş yapıyor. Tek müsait stoper
                // önce o oyuncuyu seçmeli. İkinci turda becerileri yer değiştir.
                double Pick(bool leftStrong)
                {
                    Start(81,34);
                    var left=At("STC");
                    var right=At("MCR");
                    Place(left,90,30);Place(right,90,38);
                    var cb=At("DCL",1-team);
                    Place(cb,92,34);
                    foreach(var attr in new[]{Attr.Finishing,Attr.OffTheBall,Attr.Anticipation,Attr.Pace})
                    {
                        Skill(left,attr,leftStrong?18:8);
                        Skill(right,attr,leftStrong?8:18);
                    }
                    Call("AssignMarkers",opp,false,false,24.0,h,null!,null!,null!,false);
                    var marks=(IDictionary)Read(opp,"Marks");
                    var selected=marks[cb];
                    Expect(selected==(leftStrong?left:right),"Stoper en tehlikeli alıcıyı seçmedi");
                    return F(selected!,"MarkDanger");
                }
                Record("MarkerPick",Pick(true),Pick(false));
                double MarkDistance(int skill,double danger)
                {
                    var cb=At("DCL",1-team);
                    var target=At("MCR");
                    Place(target,90,34);
                    Set(target,"MarkDanger",danger);
                    Skill(cb,Attr.Anticipation,skill);Skill(cb,Attr.Marking,skill);
                    var (x,y)=((double,double))Call("MarkTarget",cb,target,h,20.0,46.0,false,0.5,false,34.0);
                    return Math.Sqrt((x-15)*(x-15)+(y-34)*(y-34));
                }
                double calm=MarkDistance(12,0), slow=MarkDistance(6,0.9), normal=MarkDistance(12,0.9), sharp=MarkDistance(18,0.9);
                Record("TightNormal",calm,normal);
                Record("TightSkills",slow,sharp);
                Expect(calm>slow && slow>normal && normal>sharp,"Markaj mesafesi beceriyle değişmedi");
                // Duran alıcıda yalnızca yakın markaj payını aç/kapat. Aynı pasör,
                // stoper, yön ve koşu fiziğiyle son iki saniyenin gerçek ortalama aralığı.
                foreach (int accuracy in new[]{8,18})
                {
                    Start(48,34);
                    Skill(h,Attr.Passing,accuracy);
                    var runner=At("STC");
                    Place(runner,72,34,5.0);
                    var (lead,_) = ((double,double))Call("ThroughAim",h,runner,0.0,false);
                    Call("ThroughBall",h,runner,false,false);
                    Record("Weight"+accuracy,X(F(ball,"FX1"))-72-lead,lead);
                }
                Expect(Math.Abs(data["Weight8"].a)>0 && Math.Abs(data["Weight18"].a)<=Math.Abs(data["Weight8"].a),
                    "Ara pasın boyuna hatası pas becerisiyle azalmadı");
                double TrackRun(int reading,double speed)
                {
                    Start(73,34);
                    var cb=At("DCL",1-team);
                    var receiver=At("STC");
                    Place(cb,86,34); Place(At("GK",1-team),102,34);
                    Place(receiver,81,34);
                    Set(receiver,"VX",team==0?speed:-speed);
                    Skill(cb,Attr.Anticipation,reading);Skill(cb,Attr.Positioning,reading);
                    var (x,y)=((double,double))Call("MarkTarget",cb,receiver,h,32.0,34.0,false,0.5,false,34.0);
                    return x;
                }
                double early=TrackRun(18,6),late=TrackRun(6,6);
                Expect(early<late && late-early<=3.5,"Koşucuya karşı erken dönüş");
                Expect(TrackRun(18,-3)==TrackRun(6,-3),"Geriye gelen koşucu");
                Record("TrackRun",late,early);
                double Follow(bool tight, bool wide)
                {
                    Start(wide ? 90 : 83,wide ? 9 : 22);
                    var cb=At("DCL",1-team);
                    var target=At("STC");
                    int j=0;
                    foreach (var other in all)
                    {
                        if(other==cb || other==target || other==h)continue;
                        Place(other,10+8*(j%6),8+12*(j/6));
                        j++;
                    }
                    Place(target,90,34);Place(cb,94,34);
                    Skill(cb,Attr.Marking,15);Skill(cb,Attr.Anticipation,15);
                    foreach(var attr in new[]{Attr.Finishing,Attr.OffTheBall,Attr.Anticipation,Attr.Pace})
                        Skill(target,attr,18);
                    Call("ObserveChance",target,0.28);
                    Call("AssignMarkers",opp,false,false,wide ? 15.0 : 22.0,h,null!,null!,null!,false);
                    Expect(((IDictionary)Read(opp,"Marks"))[cb]==target,"Alıcı eşleşmedi");
                    if (!tight) Set(target,"MarkDanger",0.0);
                    double distance=0;
                    for(int step=0;step<10;step++)
                    {
                        Set(sim,"_tm",20.0+step*MatchSim.Dt);
                        var (x,y)=((double,double))Call("MarkTarget",cb,target,h,wide ? 15.0 : 22.0,wide ? 59.0 : 46.0,false,0.5,false,34.0);
                        Call("Target",cb,1-team,x,y,0.0);
                        Call("Move");
                        if (step>=6)
                        {
                            double dx=F(cb,"X")-F(target,"X"),dy=F(cb,"Y")-F(target,"Y");
                            distance+=Math.Sqrt(dx*dx+dy*dy);
                        }
                    }
                    return distance/4;
                }
                double looseGap=Follow(false,false),tightGap=Follow(true,false);
                double looseWide=Follow(false,true),tightWide=Follow(true,true);
                Record("PhysicalGap",looseGap,tightGap);
                Record("FlankGap",looseWide,tightWide);
                // Merkezde iki oyuncu zaten 1,4 m aralıkta olabilir. Rakipleri üst üste
                // bindirmeden mesafeyi kısaltmak için yer olan kanat pasını ayrıca doğrula.
                closeGain[team]+=looseGap-tightGap;
                flankGain[team]+=looseWide-tightWide;
                if (n==count-1)
                    Expect(closeGain[team]>=-1e-6 && flankGain[team]>0.05*count,
                        $"Yakın markaj hareketi {team}: {closeGain[team]} ve {flankGain[team]}");
                // Aynı alanda skor cetvelindeki kişisel geçmiş tek başına kararı değiştiremez.
                (double shot,double pass,int pick) Options(int prior)
                {
                    Start(94,37);
                    Set(h,"NextDecision",0.0);
                    Place(At("STC"),96,31);
                    Place(At("DCL",1-team),96,42);
                    ((PlayerMatch)Read(h,"Rec")).Shots=prior;
                    (double shot,double pass,int pick) seen=(-1,-1,-1);
                    sim.OnDecide=(_,_,_,options,kind)=>seen=(
                        options.Where(x=>x.kind==2).Sum(x=>x.u),
                        options.Where(x=>x.kind==0).Sum(x=>x.u),kind);
                    Call("Decide");
                    return seen;
                }
                bool Header(int prior)
                {
                    Start(85,42);
                    Set(ball,"Lofted",true);
                    ((PlayerMatch)Read(h,"Rec")).Shots=prior;
                    return (bool)Call("HeaderChance",h);
                }
                var before=Options(0);
                var after=Options(9);
                // Görüş kontrolü bazen pası listeden çıkarır. O tohumda da kararın ve
                // bütün seçeneklerin geçmişten bağımsızlığını kontrol et.
                Expect(before.pick>=0 && before.shot>0,$"Şut kararı eksik {team}/{seed} {before}");
                if (before.pass>0) bothChoices[team]++;
                Expect(before==after,$"Şut geçmişi kararları değiştirdi {before}, {after}");
                Expect(Header(0)==Header(9),"Şut geçmişi kafa vuruşu kararını değiştirdi");
                Record("ShotOrPass",before.shot,before.pass);
                if (n==count-1)
                    Expect(bothChoices[team]>0,"Pas ve şutun birlikte görüldüğü örnek yok");
                double Preference(int v,double lane)
                {
                    Skill(h,Attr.Teamwork,v);
                    return (double)Call("BoxPassPreference",h,0.11,0.30,lane,1.0);
                }
                double alone=Preference(4,1),share=Preference(18,1);
                Expect(share>alone && share>Preference(18,0.05),"Takım oyunu ve pas yolu");
                Record("Teamwork",alone,share);
                Skill(h,Attr.Decisions,4);
                double force=(double)Call("ShotPreference",h,23.0,0.04,true);
                Skill(h,Attr.Decisions,18);
                double patient=(double)Call("ShotPreference",h,23.0,0.04,true);
                Expect(patient<force,"Zorlama vuruş");
                Record("Decisions",force,patient);
                double StrikeTest(Attr which,int level,double since)
                {
                    Start(94,34);
                    Set(h,"ReceivedAt",20.0-since);
                    Skill(h,which,level);
                    Set(h,"Comp",MatchRatings.Compute((Player)Read(h,"P"),(Attributes)Read(h,"A")));
                    return (double)Call("ShotSkill",h,ChanceType.BoxShot,0.0,false);
                }
                foreach(var attribute in new[]{Attr.OffTheBall,Attr.Anticipation,Attr.Technique,Attr.FirstTouch,Attr.Finishing})
                {
                    double lo=StrikeTest(attribute,8,0.2),hi=StrikeTest(attribute,18,0.2);
                    Record("Strike"+attribute,lo,hi);
                    if(attribute is Attr.OffTheBall or Attr.Anticipation)
                        Expect(lo==hi,"Aynı vuruşa ikinci kez koşu becerisi eklendi");
                    else Expect(hi>lo,"Teknik beceri etkisi eksik");
                }
                Expect(StrikeTest(Attr.FirstTouch,8,2)==StrikeTest(Attr.FirstTouch,18,2),"Kontrol sonrası ilk dokunuş");
                double previous=0;
                foreach(int level in new[]{ 8,12,15,16,18,20 })
                {
                    Start(89.5,34);
                    foreach(var attr in new[]{Attr.Finishing,Attr.Composure,Attr.Technique,Attr.Anticipation,Attr.Decisions})
                        Skill(h,attr,level);
                    Set(h,"Comp",MatchRatings.Compute((Player)Read(h,"P"),(Attributes)Read(h,"A")));
                    double value=0, quality=0;
                    sim.OnShotEstimate=(_,_,x,q,_,_)=>{quality=x;value=q;};
                    Call("Shoot",h,ChanceType.BoxShot,null!); ResolveTestShot(sim);
                    Expect(value>previous,"Üst düzey beceri sırası");
                    previous=value;
                    Record("Skill"+level,quality,value);
                }


                continue;
            }
            if (mode=="scoring")
            {
                foreach (string scene in new[] { "penaltyLow","penaltyHigh","afterGoal","lateFlag","weakFinish","strongFinish",
                    "footIn","footOut","headerIn","headerOut","cornerIn","cornerOut","longLow","longHigh",
                    "keeperLow","keeperHigh","freeKickLow","freeKickHigh","aerialLow","aerialHigh",
                    "angleSet","angleRush","angleBypassed","angleSide","angleClose",
                    "openPost","openFull","openBlocked","openWide","latePenalty",
                    "strideStraight","strideLow","strideHigh" })
                {
                    bool late=scene=="lateFlag", penalty=scene is "penaltyLow" or "penaltyHigh" or "afterGoal" or "latePenalty";
                    bool inside=scene.EndsWith("In"), edge=inside || scene.EndsWith("Out");
                    bool distant=scene is "longLow" or "longHigh", freeKick=scene.StartsWith("freeKick");
                    bool aerial=scene.StartsWith("aerial");
                    Start(scene.StartsWith("open") ? 96 : edge ? (inside ? 88.51 : 88.49) : distant || freeKick ? 79 : penalty ? 94 : aerial ? 93 : 89.5,scene=="openWide"?44:34);
                    if (edge) Place(At("DCL",1-team),94,40); // Bire bir sınıfına geçmesin, kalenin önünü kapatmasın.
                    var chance = penalty ? ChanceType.Penalty : aerial || scene.StartsWith("header") ? ChanceType.Header :
                        scene.StartsWith("corner") ? ChanceType.Corner : freeKick ? ChanceType.FreeKick : ChanceType.BoxShot;
                    var keeper=At("GK",1-team);
                    // Aynı şut ve aynı kaleci. Kale ağzını daraltan ile gerçekten boşa çıkan ayrılmalı.
                    if(scene=="angleSet") Place(keeper,98,34);
                    if(scene=="angleRush") Place(keeper,98,34,-5);
                    if(scene=="angleBypassed") Place(keeper,88,34,-5);
                    if(scene=="angleSide") Place(keeper,98,45,-5);
                    if(scene=="angleClose") Place(keeper,92,34);
                    if(scene.StartsWith("open")) Place(keeper,103,scene=="openPost"?37.5:22);
                    if(scene=="openBlocked") Place(At("DCL",1-team),100,34);
                    if(scene.StartsWith("stride"))
                    {
                        // Sabit konum ve vuruş yönü. Koşu yönünü ve dengeyi ayrı ayrı değiştir.
                        bool straight=scene=="strideStraight";
                        Place(h,89.5,34,straight?6:0,straight?0:6);
                        Skill(h,Attr.Balance,scene=="strideHigh"?18:4);
                    }
                    if (aerial || scene.StartsWith("keeper"))
                    {
                        Skill(keeper,aerial ? Attr.AerialReach : Attr.Reflexes,scene.EndsWith("Low") ? 4 : 18);
                        Set(keeper,"Comp",MatchRatings.Compute((Player)Read(keeper,"P"),(Attributes)Read(keeper,"A")));
                        if (aerial)
                        {
                            double Reach(double z)=>(double)Call("KeeperReach",keeper,0.45,z,Y(36));
                            data[scene+"Reach"]=(Reach(0.2),Reach(2.15));
                        }
                    }
                    var sr=(PlayerMatch)Read(h,"Rec"); var kr=(PlayerMatch)Read(keeper,"Rec");
                    double sm=F(h,"Mood"), km=F(keeper,"Mood"), sp=sr.Points, kp=kr.Points;
                    if (!edge) Skill(h,penalty ? Attr.PenaltyTaking : freeKick ? Attr.FreeKickTaking : distant ? Attr.LongShots : Attr.Finishing,
                        scene is "penaltyLow" or "weakFinish" or "longLow" or "freeKickLow" ? 4 : 18);
                    Set(h,"Comp",MatchRatings.Compute((Player)Read(h,"P"),(Attributes)Read(h,"A")));
                    if (scene=="afterGoal") Set(sim,"_lastGoalTm",10.0);
                    if (scene=="latePenalty")
                    {
                        Set(sim,"_period",1);
                        sim.Report.TotalSeconds=5640;
                        Set(sim,"_tm",5655.5);
                    }
                    if (late) Set(sim,"_lateP",h);
                    int observed=0; double prob=0, estimate=0; bool locked=false,roll=false;
                    sim.OnShotEstimate=(_,_,x,q,w,g)=>{ observed++; estimate=x; prob=q; locked=w; roll=g; };
                    Call("Shoot",h,chance,null!); ResolveTestShot(sim);
                    if (scene=="latePenalty")
                    {
                        var ev=sim.Report.Events.Last(e=>e.Type is MatchEventType.Goal or MatchEventType.Chance);
                        Expect(ev.Measurement.Intent.KickedAt==5655.5 && ev.At>5655.5 && ev.Second==(int)ev.At,"Tabela süresinden sonra kullanılan penaltı saati");
                    }
                    if (edge) Expect(sim.Report.Events.Last(e=>e.Measurement!=null).Chance==chance,scene);
                    var stats=sim.Report.Stats[team];
                    Expect(observed==(late?0:1) && stats.Shots==observed && sr.Shots==observed &&
                        Math.Abs(stats.Xg-estimate)<1e-9 && !locked && stats.Goals==(roll?1:0),scene);
                    if (late)
                        Expect(sr.Points==sp && kr.Points==kp && F(h,"Mood")==sm && F(keeper,"Mood")==km &&
                            stats.Goals==0 && kr.Saves==0 && stats.OnTarget==0,scene);
                    if (!late && !roll)
                        Expect((F(h,"Mood")<sm)==(estimate>=0.20),"Pozisyon kalitesi ve moral");
                    output.WriteLine(FormattableString.Invariant($"{team},{seed},{scene},{stats.Xg:R},{prob:R},{(locked?1:0)},{(roll?1:0)},{stats.Shots},{stats.Goals},{kr.Saves},{sr.Points-sp:F5},{kr.Points-kp:F5},{F(h,"Mood")-sm:F5},{F(keeper,"Mood")-km:F5}"));
                    data[scene]=(stats.Xg,prob);
                }
                foreach (var (low,high) in new[]{("penaltyLow","penaltyHigh"),("weakFinish","strongFinish"),
                    ("longLow","longHigh"),("freeKickLow","freeKickHigh"),("keeperHigh","keeperLow"),
                    ("aerialHigh","aerialLow"),("aerialLowReach","aerialHighReach")})
                    Expect(data[low].a==data[high].a && data[low].b<data[high].b,low);
                Expect(data["afterGoal"]==data["penaltyHigh"],"Son gol şut tahminlerini değiştirmemeli");
                Expect(data["angleRush"].a<=data["angleSet"].a && data["angleSet"].a<data["strongFinish"].a &&
                    data["angleClose"].a<data["angleSet"].a && data["angleRush"].b<data["angleBypassed"].b &&
                    data["angleSide"].a>data["angleSet"].a,"Kaleci açıyı kapatırken kale boş sayıldı");
                foreach(string k in new[]{"openPost","openBlocked","openWide"})
                    Expect(data[k].a<data["openFull"].a && data[k].b<data["openFull"].b,"Boş kalede açı veya blok etkisi "+k);
                Expect(data["strongFinish"].a>data["strideStraight"].a && data["strideStraight"].a>data["strideLow"].a
                    && data["strideLow"].a==data["strideHigh"].a && data["strideLow"].b<data["strideHigh"].b,
                    "Koşu yönü ve denge vuruşa yansımadı");
                foreach (string label in new[] { "foot","header","corner" })
                {
                    var inner=data[label+"In"]; var outer=data[label+"Out"];
                    Expect(Math.Abs(inner.a-outer.a)<0.002 && Math.Abs(inner.b-outer.b)<0.002,"Ceza alanı çizgisi "+label);
                }
                continue;
            }
            double A(string key)=>data[key].a;
            double B(string key)=>data[key].b;
            foreach(string tag in new[]{"standing","sprint","diagonal","return","feet","space","staticFeet","staticSpace"})
            {
                bool through=tag is "standing" or "sprint" or "diagonal" or "return";
                Start(53,34,through?0.5:tag is "feet" or "staticFeet"?0.1:0.9);
                var target=At("STC");
                double vx=tag.StartsWith("static")||tag=="standing"?0:tag=="return"?-4:tag=="diagonal"?3:5+offset;
                Place(target,71,34,vx,tag=="diagonal"?4:0);
                if(through)Call("ThroughBall",h,target,false,false);
                else Call("Pass",h,target,false,false);
                Record(tag,X(F(ball,"FX1"))-71,Y(F(ball,"FY1"))-34);
            }
            foreach(string tag in new[]{"controlLow","controlHigh","heavy"})
            {
                Start(49,34);Skill(h,Attr.FirstTouch,tag=="controlLow"?4:18);
                Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Flight"));
                Set(ball,"Passer",At("MCR"));Set(ball,"Receiver",h);
                Set(ball,"FX0",X(34));Set(ball,"FY0",Y(34));Set(ball,"FX1",X(49));Set(ball,"FY1",Y(34));
                Set(ball,"FT0",19.1);Set(ball,"FT1",20.0);
                Call("Gain",h,false,tag=="heavy"?0.95:0.0);
                Call("SyncBallPosition");
                Record(tag,F(h,"NextDecision")-20,X(F(ball,"X"))-49);
            }
            foreach(string tag in new[]{"slow","fast","crowd","dribbleLow","dribbleHigh"})
            {
                Start(55,34);Place(h,55,34,tag=="slow"?2:6+offset);
                Set(h,"Carrying",true);
                if(tag=="crowd")Place(At("DCL",1-team),56.8,35);
                Skill(h,Attr.Dribbling,tag=="dribbleLow"?4:tag=="dribbleHigh"?18:12);
                Call("SyncBallPosition");
                Record(tag,X(F(ball,"X"))-55,Y(F(ball,"Y"))-34);
            }
            foreach(int value in new[]{-1,0,1})
            {
                var tactic=new Tactic();tactic.Set(Instruction.Patience,value);
                var d=MatchRatings.DialsOf(tactic);
                Record("patience"+value,d.Shoot,d.CrossFreq);
            }
            foreach(string label in new[]{"lowOpen","lowClosed"})
            {
                Start(92,10);Place(At("STC"),93,34);
                if(label=="lowClosed")Place(At("DCR",1-team),92.5,22);
                Record(label,(double)Call("LowCrossChance",h));
            }
            foreach(var (tag,x,y) in new[]{("centre",94.0,37.0),("early",74.0,7.0),("line",94.0,8.0)})
            foreach(int pat in new[]{-1,0,1})
            {
                Start(x,y);var t=new Tactic();t.Set(Instruction.Patience,pat);
                Set(own,"D",MatchRatings.DialsOf(t));Set(h,"NextDecision",19.0);
                Set(h,"RoundCd",22.0);Place(At("STC"),92,34);Place(At("DCL",1-team),97,30);
                Call("Decide");
                var opts=((IEnumerable)Read(sim,"_opts")).Cast<System.Runtime.CompilerServices.ITuple>().ToList();
                double Score(int kind)=>opts.Where(o=>(int)o[0]! == kind).Sum(o=>(double)o[3]!);
                Record(tag+pat,Score(2),Score(4));
            }
            foreach(string tag in new[]{"strong","weak","both","back","prepared","penaltyLow","penaltyHigh","headerA","headerB"})
            {
                bool penalty=tag.StartsWith("penalty"), header=tag.StartsWith("header");
                Start(94,34);
                var player=((Player)Read(h,"P")).MatchCopy();
                player.PreferredFoot=tag is "strong" or "headerA"?Foot.Left:Foot.Right;
                player.WeakFoot=tag=="both"?5:1;Set(h,"P",player);
                if(penalty)
                {
                    Skill(h,Attr.PenaltyTaking,tag=="penaltyLow"?4:18);
                    Set(h,"Comp",MatchRatings.Compute(player,(Attributes)Read(h,"A")));
                }
                Set(h,"ReceivedAt",tag=="prepared"?16.0:19.9);
                Set(h,"FaceX",tag=="back"?-dir:dir);
                // Vuruş yönüyle birlikte kalecinin açısı da değişmesin. Top sabit, tercih edilen ayak değişiyor.
                Set(ball,"Y",Y(33.3));
                var kind=penalty?ChanceType.Penalty:header?ChanceType.Header:ChanceType.BoxShot;
                double prob=0;
                sim.OnShotEstimate=(_,_,_,q,_,_)=>prob=q;
                double quality=(double)Call("ShotSkill",h,kind,0.0,false);
                Call("Shoot",h,kind,null!); ResolveTestShot(sim);
                Record(tag,quality,prob);
            }
            foreach(bool right in new[]{true,false})
            {
                Start(49,34);Skill(h,Attr.FirstTouch,18);
                Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Flight"));
                Set(ball,"Passer",At("MCR"));Set(ball,"Receiver",h);
                Set(ball,"FX0",X(34));Set(ball,"FY0",Y(34));Set(ball,"FX1",X(49));Set(ball,"FY1",Y(34));
                Set(ball,"FT0",19.1);Set(ball,"FT1",20.0);
                Place(At("DCL",1-team),49,right?36:32);
                Call("Gain",h,false,0.0);Call("SyncBallPosition");
                Record(right?"pressureRight":"pressureLeft",Y(F(ball,"Y"))-34);
            }
            foreach(bool steal in new[]{true,false})
            {
                Start(55,34);Place(h,55,34,6,0);
                Set(h,"Carrying",true);Set(h,"X0",X(52));Call("SyncBallPosition");
                double tap=X(F(ball,"X"));
                Set(sim,"_tm",20.5);Set(h,"X0",X(55));Set(h,"X",X(58));
                var defender=At("DCL",1-team);
                if(steal)Place(defender,tap+3,34);
                Call("SyncBallPosition");
                double advance=X(F(ball,"X"))-tap;
                Call("SyncBallPosition");
                Record(steal?"takeaway":"roll",advance,Read(ball,"Holder")==defender?1:0);
                if(!steal)Expect(Math.Abs(X(F(ball,"X"))-tap-advance)<1e-9,"Aynı adımda iki kez ilerledi");
            }
            foreach(string tag in new[]{"keeperSlow","keeperFast","keeperTired","keeperWrongWay"})
            {
                var pair=team==0?b:a;
                var keeper=pair.Players.Single(q=>q.Id==pair.Lineup.PlayerAt("GK"));
                var old=keeper.Attributes;
                keeper.Attributes=old.Clone();
                keeper.Attributes[Attr.Pace]=tag=="keeperSlow"?20:90;
                try { Start(65,34); } finally { keeper.Attributes=old; }
                var g=At("GK",1-team);
                Place(g,103,34,tag=="keeperWrongWay"?3:0);
                if(tag=="keeperTired")Set(g,"Energy",28.0);
                Record(tag,F(g,"MaxSpeed"),(double)Call("ReachTime",g,X(89),Y(34),1.6));
            }
            foreach(string tag in new[]{"reachLow","reachHigh","shortTime","longTime","highBall","grounded","wrongMomentum","catchLow","catchHigh"})
            {
                Start(89,34);var g=At("GK",1-team);Place(g,103,34,0,tag=="wrongMomentum"?-3:0);
                Skill(g,Attr.Reflexes,tag=="reachLow"?4:18);
                Skill(g,Attr.Handling,tag=="catchLow"?4:18);
                if(tag=="grounded")Set(g,"DownUntil",21.0);
                Record(tag,(double)Call("KeeperReach",g,tag=="shortTime"?0.20:tag=="longTime"?0.75:0.40,tag=="highBall"?2.35:0.8,Y(36)),
                    (double)Call("CatchChance",g,0.5,0.75,23.0));
            }
            Start(88,34);
            var goalie=At("GK",1-team);
            Call("Shoot",h,ChanceType.BoxShot,null!); ResolveTestShot(sim);
            bool saved=Read(ball,"Outcome").ToString()=="Saved";
            var measured=sim.Report.Events.Last(e=>e.Measurement!=null).Measurement;
            Set(goalie,"DownUntil",0.0); // Temastan sonra başlayan yatışı bu ölçüme dahil etme.
            double span=(double)Call("KeeperReach",goalie,measured.Arrival-measured.Intent.KickedAt,measured.ContactZ,measured.ContactY);
            double gap=Math.Abs(measured.ContactY-F(goalie,"Y"));
            Record("saveWindow",saved?1:0,saved?gap/span:0);
            // Denemeler
            Expect(A("space")>0,"Koşan alıcı");
            Expect(A("sprint")>A("standing")+2 && A("standing")>A("return") && B("diagonal")>B("sprint")+1,"Ara pasın yön ve hız uyumu");
            Expect(A("space")>A("feet")+1 && A("staticFeet")==A("staticSpace") && B("staticFeet")==B("staticSpace"),"Ayağa ve boşluğa pas");
            Expect(A("patience-1")==A("patience0") && A("patience1")<A("patience0") && A("centre-1")==A("centre0") && A("centre0")>0,"Erken orta merkez şutunu değiştirdi");
            Expect(B("early-1")>B("early0") && B("line-1")==B("line0") && B("line0")>0,"Çizgi ve erken orta");
            Expect(A("lowOpen")>A("lowClosed"),"Yerden orta koridoru");
            Expect(B("strong")>B("weak") && B("weak")<B("prepared") && B("both")==B("strong") && B("back")<B("weak"),"Vuruş ayağı, süre ve gövde yönü");
            Expect(B("headerA")==B("headerB") && B("penaltyHigh")>B("penaltyLow"),"Kafa vuruşu ve sabit penaltıcı");
            Expect(A("controlHigh")<A("controlLow") && B("controlHigh")<B("controlLow") && B("heavy")>B("controlLow"),"İlk kontrol süresi ve top açıklığı");
            Expect(A("pressureRight")<0 && A("pressureLeft")>0,"Baskıdan uzak ilk dokunuş");
            Expect(A("fast")>A("slow") && A("crowd")<A("fast") && A("dribbleHigh")<A("dribbleLow"),"Sürüş mesafesi ve beceri");
            Expect(A("roll")>2 && Math.Abs(A("roll")-3)>0.001 && B("takeaway")==1 && B("roll")==0,"Bağımsız yuvarlanma ve araya girme");
            Expect(A("keeperFast")>A("keeperSlow") && B("keeperFast")<B("keeperSlow") && B("keeperTired")>B("keeperFast") && B("keeperWrongWay")>B("keeperFast"),"Kalecinin yetişme süresi");
            Expect(A("reachHigh")>A("reachLow") && A("longTime")>A("shortTime") && A("highBall")<A("reachHigh") && A("grounded")<A("reachHigh") && A("wrongMomentum")<A("reachHigh"),"Kaleci uzanma mesafesi");
            Expect(B("catchHigh")>B("catchLow") && B("saveWindow")<=1.000001,"Top tutuşu ve kurtarış sınırı");
            // Kontroller
        }
    }
}
