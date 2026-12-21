using System.Reflection;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;

internal sealed partial class MatchAudit
{
    // Sadece bu süreçte oluşturulan geçici dünyada. Maç, transfer ve kayıt kodları gerçektir.
    public void MarketChecks(TextWriter output)
    {
        var session=StartCareer();
        var mk=AiClubs.Market(world);
        var cfg=GameConfig.Current;
        Expect(mk.Open,"İlk yaz transfer dönemi açılmadı");
        AiClubs.EnsureSeason(world);
        output.WriteLine("seed,case,a,b");
        void Check(string test,bool ok,long a=0,long b=0)
        {
            Expect(ok,"Pazar "+test);
            output.WriteLine($"{world.Settings.Seed},{test},{a},{b}");
            output.Flush();
        }
        var flags=StateFields|BindingFlags.Static;
        object? Call(string method,params object?[] args) =>
            typeof(GameSession).GetMethod(method,StateFields)!.Invoke(session,args);
        var observed=typeof(AiClubs).GetMethod("ObservedPotential",flags)!;
        var fits=typeof(AiClubs).GetMethod("Fits",flags)!;
        var planType=typeof(AiClubs).GetNestedType("CoverPlan",BindingFlags.NonPublic)!;
        var clubs=world.SuperLigClubs.Where(c=>!c.IsHuman && c.PlayerIds.Count>=19 &&
            c.PlayerIds.Count<cfg.AiSquadMax && AiClubs.SellQuota(world,c,mk)>0).OrderBy(c=>c.Id).ToList();
        var x=AiClubs.Ctx.Build(world,mk);
        var club=clubs[0];
        var info=x.Info(club);
        object Plan()=>Activator.CreateInstance(planType,StateFields,null,new object[]{world,club,info},null)!;
        int[] Counts(object plan,string key)=>(int[])Read(plan,key);
        void SetShape(int index,string name)
        {
            var lineup=new Lineup();
            foreach(var pair in Lineup.Formations.Single(f=>f.name==name).slots.Zip(club.PlayerIds))
                lineup.Slots[pair.Second]=pair.First;
            club.Tactics[index].Lineup=lineup;
        }
        var prior=club.Tactics.Select(t=>t.Lineup).ToArray();
        var active=club.ActiveTactic;club.ActiveTactic=0;
        var ids=club.PlayerIds.ToArray();
        var marked=world.PlayersOf(club).Where(p=>p.TransferListed).Select(p=>p.Id).ToArray();
        foreach(var t in club.Tactics)t.Lineup=null!;
        var fallback=Plan();
        Check("fallback",!(bool)Read(fallback,"Tactical") && Counts(fallback,"Targets").Sum()==25);
        SetShape(0,"3-5-2");
        var three=Plan();
        SetShape(1,"4-3-3");var mixed=Plan();
        SetShape(0,"4-3-3");var four=Plan();
        var a=Counts(three,"Starters");var b=Counts(four,"Starters");
        Check("formation",a[1]==3 && b[1]==2 && a[7]==0 && b[7]==2 && a[8]==2 && b[8]==1,a[1],b[1]);
        Check("alternate",Counts(mixed,"Targets")[7]>0 && Counts(three,"Targets")[7]==0 &&
            Counts(mixed,"Minutes")[7]*3==Counts(four,"Minutes")[7] && Counts(mixed,"Targets").Sum()==25);
        var schedule=world.MatchesOf(club.Id).Where(m=>!m.Played).Select(m=>(game:m,prior:m.Date)).ToList();
        var predict=planType.GetMethod("ExpectedMinutes",StateFields)!;
        int Loading(object plan,int pos)=>(int)predict.Invoke(plan,new object[]{pos,99})!;
        try
        {
            for(int i=0;i<schedule.Count;i++)schedule[i].game.Date=world.Calendar.Today.AddDays(i<3 ? i*7 : 28+i);
            SetShape(0,"3-5-2");var busy=Plan();
            Check("minutes",Counts(busy,"Minutes").Sum()==3*990 && Counts(busy,"Minutes")[7]==180 &&
                Enumerable.Range(0,a.Length).All(i=>Loading(busy,i)>=0 && Loading(busy,i)<=270),3,Loading(busy,1));
            schedule[0].game.Date=world.Calendar.Today.AddDays(-1);
            schedule[1].game.Date=world.Calendar.Today.AddDays(28);
            var quiet=Plan();
            Check("minutes-window",Counts(quiet,"Minutes").Sum()==990 && Counts(quiet,"Minutes")[7]==60,1,Loading(quiet,1));
        }
        finally
        {
            foreach(var (game,date) in schedule)game.Date=date;
            SetShape(0,"4-3-3");
        }
        var fill=(List<int>[])Read(four,"Ratings");
        int high=Math.Min(99,(int)Math.Floor(info.Best+cfg.AiBuyFitHigh));
        var winger=world.PlayersOf(club).First(p=>!p.IsGoalkeeper).MatchCopy();
        winger.Position=Position.LW; winger.PositionRatings.Clear();winger.AltPositions.Clear();
        bool Fits()=> (bool)fits.Invoke(null,new object[]{x,club,winger,high})!;
        bool wide=Fits(); SetShape(0,"3-5-2");SetShape(1,"3-5-2");
        Check("winger-order",wide && !Fits(),high,fill[7].Count);
        var original=info.Players;
        try
        {
            info.Players=original.Select(p=>p.MatchCopy()).ToArray();
            foreach(var p in info.Players.Where(p=>!p.IsGoalkeeper))
            {
                p.Position=Position.CM; p.PositionRatings.Clear();p.AltPositions.Clear();
            }
            var utility=info.Players.First(p=>!p.IsGoalkeeper);
            utility.SetPosRating(Position.CB,18);utility.SetPosRating(Position.CDM,17);
            var multi=Plan();
            var ranks=(List<int>[])Read(multi,"Ratings");
            var used=(Dictionary<int,int>)Read(multi,"Assigned");
            Check("single-cover",used.ContainsKey(utility.Id) && used.Count==ranks.Sum(g=>g.Count) &&
                ranks[1].Count+ranks[4].Count==1,used.Count,ranks.Sum(g=>g.Count));
        }
        finally { info.Players=original; }
        for(int i=0;i<prior.Length;i++) club.Tactics[i].Lineup=prior[i];
        club.ActiveTactic=active;
        Check("no-forced-sales",ids.SequenceEqual(club.PlayerIds) &&
            marked.SequenceEqual(world.PlayersOf(club).Where(p=>p.TransferListed).Select(p=>p.Id)));
        double savedLevel=club.ScoutLevel;
        var prospects=world.Players.Where(p=>p.Age<24 && p.Potential>p.Ovr+2).OrderBy(p=>p.Id).Take(300).ToArray();
        int ReadPa(Player p)=>(int)observed.Invoke(null,new object[]{world,club,p,p.Ovr})!;
        club.ScoutLevel=1;
        var low=prospects.Select(ReadPa).ToArray();
        Check("same-observation",prospects.Length>=20 && low.SequenceEqual(prospects.Select(ReadPa)));
        club.ScoutLevel=5;
        var expert=prospects.Select(ReadPa).ToArray();
        int Error(int[] ratings)=>prospects.Zip(ratings).Sum(z=>Math.Abs(z.Second-z.First.Potential!.Value));
        Check("scout",Error(low)>Error(expert) && expert.Zip(prospects).All(z=>z.First>=z.Second.Ovr && z.First<=99),Error(low),Error(expert));
        club.ScoutLevel=savedLevel;

        Player? Offered(Club from,Club to)=>world.PlayersOf(from).Where(p=>!p.Retiring && !p.IsGoalkeeper &&
            p.Age<=cfg.AiBuyMaxAge && world.LoanLive(p.Id)==null && ClubAppeal.Willing(world,p,to)).OrderBy(p=>p.Id).FirstOrDefault();
        var pair=(from seller in clubs from buyer in clubs where seller!=buyer
            let target=Offered(seller,buyer) let swap=Offered(buyer,seller)
            where target!=null && swap!=null select (seller,buyer,target,swap)).First();
        var src=pair.seller;var dst=pair.buyer;var player=pair.target!;var outgoing=pair.swap!;
        dst.AiBudget=12_000_000;src.AiBudget=8_000_000;dst.AiBuysLeft=2;dst.AiWindow=mk.Id;
        var deal=new AiClubs.Deal{P=player,Seller=src,Exchange=outgoing,Price=10_000_000,Fee=7_000_000,Credit=3_000_000};
        var bid=new TransferBid{Id=20011,PlayerId=player.Id,BuyerClubId=clubs.Last().Id,SellerClubId=src.Id,Status=BidStatus.Sent};
        var loanBid=new LoanBid{Id=21011,PlayerId=outgoing.Id,BuyerClubId=clubs.Last().Id,SellerClubId=dst.Id,Status=BidStatus.Sent};
        world.Bids.Add(bid);world.LoanBids.Add(loanBid);
        bool Buy()=>(bool)Call("TryAiPurchase",deal,dst,"audit")!;
        string ClubState(Club c)=>$"{c.Id}:{c.AiBudget}:{c.AiBuysLeft}:{c.Balance}:{c.Ledger.Count}:{string.Join('/',c.PlayerIds)}:{string.Join('/',c.YouthPlayerIds)}:"+
            string.Join('|',c.Tactics.Select(t=>t.Lineup==null?"-":string.Join(' ',t.Lineup.Slots)));
        string State()=>ClubState(src)+ClubState(dst)+string.Join('|',new[]{player,outgoing}.Select(
            p=>$"{p.Id}:{p.ClubId}:{p.Wage}:{p.ContractUntil}:{p.JoinedOn}:{p.Clauses.Count}:{p.Number}:{p.TransferListed}"))+
            $"/{world.AiTransfers.Count}/{world.Loans.Count}/{world.AiMoves.Count}/{world.Deals.Count}/{bid.Status}/{loanBid.Status}/"+
            string.Join('|',world.Obligations.Select(o=>$"{o.Id}:{o.Done}:{o.Amount}"));
        void Reject(string scene)
        {
            var before=State(); Check(scene,!Buy() && State()==before && bid.Open && loanBid.Open);
        }
        deal.Credit++; Reject("inconsistent-price"); deal.Credit--;
        dst.AiBudget=deal.Fee-1;Reject("last-budget");dst.AiBudget=12_000_000;
        var rival=new AiMove{PlayerId=clubs.Last().PlayerIds.First(),BuyerClubId=dst.Id,Fee=6_000_000};
        world.AiMoves.Add(rival);Reject("reserved-budget");world.AiMoves.Remove(rival);
        var duplicate=new AiMove{PlayerId=outgoing.Id,BuyerClubId=clubs.Last().Id,Fee=1_000_000};
        world.AiMoves.Add(duplicate);Reject("pending-swap-player");world.AiMoves.Remove(duplicate);
        foreach(var p in new[]{player,outgoing})
        {
            long pay=p.Wage; p.Wage=-1;
            Reject(p==player?"negative-pay":"negative-pay-reverse");
            p.Wage=long.MaxValue;
            Reject(p==player?"wage-purchase":"wage-reverse");p.Wage=pay;
            var loan=new PlayerLoan{PlayerId=p.Id,FromClubId=p.ClubId!.Value,ToClubId=clubs.Last().Id,Status=LoanStatus.Arranged};
            world.Loans.Add(loan);Reject(p==player?"loan-purchase":"loan-reverse");world.Loans.Remove(loan);
        }
        var obligation=new TransferObligation{Id=3711,PayerClubId=dst.Id,PayeeClubId=src.Id,PlayerId=player.Id,
            Kind=BidItemKind.Instalments,Amount=2_000_000,MonthsLeft=4};
        world.Obligations.Add(obligation);Reject("invalid-schedule");
        obligation.NextDue=world.Calendar.Today.AddMonths(1);
        int max=cfg.AiSquadMax,years=cfg.ContractYearsMax;
        try
        {
            cfg.ContractYearsMax=0;Reject("years");cfg.ContractYearsMax=years;
            cfg.AiSquadMax=dst.PlayerIds.Count-1;Reject("squad-purchase");
            cfg.AiSquadMax=max;
            src.YouthPlayerIds.Add(outgoing.Id);
            try { Reject("squad-reverse"); } finally { src.YouthPlayerIds.Remove(outgoing.Id); }
            var loan=new AiClubs.LoanPick{P=player,From=src,Ovr=player.Ovr};
            cfg.AiSquadMax=dst.PlayerIds.Count;
            string before=State();
            Check("full-loan",!(bool)Call("AiLoanExecute",loan,dst,"audit")! && State()==before && bid.Open && loanBid.Open);
            cfg.AiSquadMax=max;
        }
        finally {cfg.AiSquadMax=max;cfg.ContractYearsMax=years;}
        var price=deal.Price;var credit=deal.Credit;
        deal.Exchange=null;deal.Credit=0;deal.Price=deal.Fee;
        try { cfg.AiSquadMax=dst.PlayerIds.Count; Reject("full-purchase"); }
        finally {cfg.AiSquadMax=max;deal.Exchange=outgoing;deal.Credit=credit;deal.Price=price;}
        int priorCount=world.AiTransfers.Count;
        long oldSrc=src.AiBudget,oldDst=dst.AiBudget;
        Check("swap-complete",Buy() && world.AiTransfers.Count==priorCount+2 && player.ClubId==dst.Id &&
            outgoing.ClubId==src.Id && dst.AiBuysLeft==1 && !bid.Open && !loanBid.Open && !obligation.Done &&
            dst.AiBudget==oldDst-deal.Fee && src.AiBudget==oldSrc+Finance.SaleToBudget(deal.Fee));
        Check("swap-replay",!Buy() && world.AiTransfers.Count==priorCount+2);
        var donor=clubs.First(c=>c!=dst && c!=src && Offered(c,dst)!=null);
        var other=Offered(donor,dst)!;
        var pending=new AiMove{PlayerId=other.Id,BuyerClubId=dst.Id,SellerClubId=donor.Id,Fee=dst.AiBudget,DueOn=world.Calendar.Today};
        world.AiMoves.Add(pending);
        long money=dst.AiBudget;
        dst.AiBudget=money-1;
        Call("PlayerChoice",other.Id);
        Check("expired-reservation",!world.AiMoves.Contains(pending) && dst.AiBudget==money-1 && other.ClubId==donor.Id &&
            world.AiTransfers.Count==priorCount+2 && dst.AiBuysLeft==2);
        dst.AiBudget=money;dst.AiBuysLeft--;
        world.AiMoves.Add(pending);
        Call("PlayerChoice",other.Id);
        Check("exact-reservation",!world.AiMoves.Contains(pending) && dst.AiBudget==0 && other.ClubId==dst.Id &&
            world.AiTransfers.Count==priorCount+3 && dst.AiBuysLeft==1);
        Check("contracts",player.Wage>0 && outgoing.Wage>0 && player.ContractUntil==world.SeasonYear+AiClubs.ContractYears(world,dst,player)
            && outgoing.ContractUntil==world.SeasonYear+AiClubs.ContractYears(world,src,outgoing) &&
            !src.PlayerIds.Contains(player.Id) && !dst.PlayerIds.Contains(outgoing.Id) &&
            dst.PlayerIds.Count(id=>id==player.Id)==1 && src.PlayerIds.Count(id=>id==outgoing.Id)==1);
        var human=world.GetHumanClub(0);
        var older=world.PlayersOf(human).First(q=>!Registration.Exempt(q));
        var list=human.Registered[(int)RegList.League];
        list.Clear();
        foreach(var id in human.PlayerIds.Where(id=>id!=older.Id).Take(Registration.Min))list.Add(id);
        Check("registration-refusal",Registration.Valid(human,RegList.League) &&
            !Registration.Eligible(world,human,older,CompetitionKind.SuperLig));
        list.Add(older.Id);
        Check("registration-accept",Registration.Eligible(world,human,older,CompetitionKind.SuperLig));
        Check("registration-scope",!Registration.Applies(world,dst,RegList.League) &&
            Registration.Applies(world,world.GetHumanClub(0),RegList.League));
        // İzole oturum. Oyunun gerçek komutları kullanılıyor, hiçbir kayıt dosyası yazılmıyor.
        var team=world.SuperLigClubs.Where(z=>!z.IsHuman && z!=src && z!=dst && z!=donor)
            .OrderBy(z=>z.Id).First(z=>world.PlayersOf(z).Count(p=>p.IsGoalkeeper && !p.Retiring && p.AvailableFor(CompetitionKind.SuperLig) && world.LoanLive(p.Id)==null)>=3 &&
                world.PlayersOf(z).Count(p=>!p.IsGoalkeeper && p.AvailableFor(CompetitionKind.SuperLig) && world.LoanLive(p.Id)==null)>=22);
        var squad=world.PlayersOf(team).Where(p=>p.AvailableFor(CompetitionKind.SuperLig) && world.LoanLive(p.Id)==null).OrderByDescending(p=>p.Ovr).ThenBy(p=>p.Id).ToList();
        var keepers=squad.Where(p=>p.IsGoalkeeper && !p.Retiring).Take(3).ToList();
        var field=squad.Where(p=>!p.IsGoalkeeper).Take(22).ToList();
        var stored=team.PlayerIds.ToArray();
        var juniors=team.YouthPlayerIds.ToArray();
        var senior=keepers[0];
        var yearsOld=senior.Age;
        try
        {
            team.YouthPlayerIds.Clear();
            void SelectPool(IEnumerable<Player> ps)
            {
                team.PlayerIds.Clear();
                foreach(var p in ps)team.PlayerIds.Add(p.Id);
            }
            Lineup Pick()=>Lineup.AutoPick(world,team,"4-3-3",comp:CompetitionKind.SuperLig);
            SelectPool(keepers.Concat(field.Take(21)));
            var full=Pick();
            var fieldStar=field.First(p=>full.Slots.TryGetValue(p.Id,out var code) && Lineup.IsPitchCode(code));
            var originalAge=fieldStar.Age;
            var restField=field.Take(21).Where(p=>p!=fieldStar).ToList();
            fieldStar.Age=19;
            Check("F-a19",Lineup.IsPitchCode(Pick().Slots[fieldStar.Id]),fieldStar.Id,fieldStar.Ovr);
            fieldStar.Age=34;
            Check("F-a34",Lineup.IsPitchCode(Pick().Slots[fieldStar.Id]),fieldStar.Id,fieldStar.Ovr);
            fieldStar.Age=19;
            team.YouthPlayerIds.Add(fieldStar.Id);
            SelectPool(keepers.Concat(restField));
            var outside=Pick();
            Check("F-y23",outside.IsStarter(fieldStar.Id),team.PlayerIds.Count,outside.Slots.Count);
            var reserve=keepers.First(t=>t.Id!=full.PlayerAt("GK"));
            SelectPool(keepers.Where(t=>t!=reserve).Concat(restField));
            var inside=Pick();
            Check("F-y22",inside.IsStarter(fieldStar.Id),team.PlayerIds.Count,Lineup.IsPitchCode(inside.Slots[fieldStar.Id])?1:0);
            fieldStar.Age=originalAge;
            team.YouthPlayerIds.Clear();
            SelectPool(keepers.Concat(field.Take(21)));
            var selected=Pick().PlayerAt("GK");
            senior=keepers.Single(p=>p.Id==selected);
            yearsOld=senior.Age;
            senior.Age=19;
            var adult=Pick();
            int gk=senior.Id;
            Check("G-a19",adult.PlayerAt("GK")==gk,gk,senior.Ovr);
            senior.Age=34;
            Check("G-a34",Pick().PlayerAt("GK")==gk,gk,senior.Ovr);
            senior.Age=19;
            var others=keepers.Where(x=>x!=senior).ToArray();
            SelectPool(others.Concat(field.Take(21)));
            team.YouthPlayerIds.Add(gk);
            var at23=Pick();
            Check("G-y23",at23.PlayerAt("GK")==gk,team.PlayerIds.Count,at23.PlayerAt("GK")??-1);
            SelectPool(others.Concat(field.Take(20)));
            var at22=Pick();
            Check("G-y22",at22.PlayerAt("GK")==gk,team.PlayerIds.Count,at22.PlayerAt("GK")??-1);
            SelectPool(others.Take(1).Concat(field));
            var one=Pick();
            Check("G-y23one",one.PlayerAt("GK")==gk,team.PlayerIds.Count,one.PlayerAt("GK")??-1);
        }
        finally
        {
            senior.Age=yearsOld;
            team.YouthPlayerIds.Clear();foreach(var id in juniors)team.YouthPlayerIds.Add(id);
            team.PlayerIds.Clear();foreach(var id in stored)team.PlayerIds.Add(id);
        }
        AcademyChecks(session,Check);
    }

    // Son kontroller bağımsız, eş güçte kadrolar kurar. Bu dünya diske kaydedilmez.
    private void AcademyChecks(GameSession session,Action<string,bool,long,long> verify)
    {
        void Check(string test,bool ok,long a=0,long b=0) => verify("academy-"+test,ok,a,b);
        var review=typeof(GameSession).GetMethod("ReviewAcademy",StateFields)!;
        (int up,int released,int overAge) Review(Club c,int intake=0) =>
            ((int,int,int))review.Invoke(session,new object[]{c,intake})!;
        int next=world.NextPlayerId();
        Player Add(Club c,Position position,int strength,bool youth=false,int attr=60)
        {
            var p=new Player{Id=next++,Name="U21 deneme",Age=youth?19:28,Position=position,
                Condition=100,ContractUntil=world.SeasonYear+2,Wage=20000,Number=next%99+1};
            for(int i=0;i<Attributes.Count;i++)p.Attributes[(Attr)i]=attr;
            p.OvrAdjust=strength-p.Ovr;
            Expect(p.Ovr==strength,"Deneme oyuncusunun OVR değeri yanlış");
            world.AddPlayer(p);
            if(youth) world.MoveToYouth(p,c); else world.MovePlayer(p,c);
            return p;
        }
        Club Build(int size=23)
        {
            var c=new Club{Id=world.NextClubId(),Name="U21 deneme"};
            world.AddClub(c);
            var codes=Lineup.FormationSlots("4-3-3");
            c.Tactic.Lineup=new Lineup();
            for(int i=0;i<size;i++)
            {
                var code=codes[i%11];
                var p=Add(c,i>=22?Position.CM:Lineup.Slot(code).Prefs[0],i<11?80:70);
                if(i<11)c.Tactic.Lineup.Slots[p.Id]=code;
            }
            return c;
        }
        Lineup Pick(Club c,int rest=0,int against=0,CompetitionKind comp=CompetitionKind.SuperLig) =>
            Lineup.AutoPick(world,c,"4-3-3",rest,comp:comp,oppClubId:against);
        foreach(var pos in new[]{Position.GK,Position.CB,Position.ST})
        foreach(int n in new[]{22,23})
        {
            var c=Build(n);
            var star=Add(c,pos,92,true);
            var weak=Add(c,pos,44,true);weak.Potential=99;
            var tag=pos.ToString()+"-"+n;
            var lu=Pick(c);
            Check(tag+"-match",lu.IsStarter(star.Id) && !lu.Slots.ContainsKey(weak.Id) &&
                Lineup.Slot(lu.SlotOf(star.Id)).Prefs.Contains(pos),c.PlayerIds.Count,lu.StarterCount);
            var repeat=Pick(c);
            Check(tag+"-repeat",lu.Slots.OrderBy(q=>q.Key).SequenceEqual(repeat.Slots.OrderBy(q=>q.Key)));
            star.Injury=new Injury{TotalDays=5};
            Check(tag+"-injury",!Pick(c).Slots.ContainsKey(star.Id));
            star.Injury=null!;
            star.Bans[Suspension.Group(CompetitionKind.SuperLig)]=1;
            Check(tag+"-ban",!Pick(c).Slots.ContainsKey(star.Id));
            Array.Clear(star.Bans);
            star.Condition=70;
            Check(tag+"-rest",!Pick(c,85).IsStarter(star.Id));
            star.Condition=100;
            var loan=new PlayerLoan{PlayerId=star.Id,Status=LoanStatus.Active,FromClubId=1,ToClubId=c.Id};
            loan.Terms.CupMatches=false;world.Loans.Add(loan);
            Check(tag+"-loan",!Pick(c,against:1).Slots.ContainsKey(star.Id) && Pick(c,against:2).IsStarter(star.Id)
                && !Pick(c,comp:CompetitionKind.FaCup).Slots.ContainsKey(star.Id));
            world.Loans.Remove(loan);
            var contract=(star.Wage,star.ContractUntil,star.Number);
            var result=Review(c);
            Check(tag+"-no-intake",result==(1,0,0) && c.YouthPlayerIds.SequenceEqual(new[]{weak.Id}) &&
                c.PlayerIds.Count(id=>id==star.Id)==1 && star.ClubId==c.Id &&
                (star.Wage,star.ContractUntil,star.Number)==contract,result.up,result.released);
        }

        var senior=Build();
        var ready=Add(senior,Position.ST,74,true);
        var junior=Add(senior,Position.CB,48,true);
        junior.Potential=99;
        var old=Add(senior,Position.GK,43,true);old.Age=22;
        old.TransferListed=true;old.LoanListed=true;old.AskingPrice=500;
        senior.Tactic.Lineup.Slots[old.Id]="S1";
        var both=Review(senior,2);
        Check("split",both==(1,1,1) && senior.PlayerIds.Contains(ready.Id) && senior.YouthPlayerIds.Contains(junior.Id)
            && old.ClubId==null && old.Number==0 && old.ContractUntil==0 && !old.LoanListed && !old.TransferListed
            && old.AskingPrice==0 && !senior.Tactic.Lineup.Slots.ContainsKey(old.Id),both.up,both.released);
        var compete=Build();
        var gks=new[]{75,79,76}.Select(ovr=>Add(compete,Position.GK,ovr,true)).ToArray();
        Check("one-place",Review(compete,1)==(1,0,0) && compete.PlayerIds.Contains(gks[1].Id) && compete.YouthPlayerIds.Count==2);
        var cap=Build(GameConfig.Current.AiSquadMax);
        var blocked=Add(cap,Position.CB,96,true);
        Check("max",Review(cap)==(0,0,0) && cap.YouthPlayerIds.Contains(blocked.Id) && Pick(cap).IsStarter(blocked.Id));
        var human=Build();human.IsHuman=true;
        var h=Add(human,Position.ST,97,true);
        Check("human",Review(human,1)==(0,0,0) && human.YouthPlayerIds.Contains(h.Id) && !Pick(human).Slots.ContainsKey(h.Id));

        var role=Build();
        var striker=Add(role,Position.ST,70,true,90);
        Check("equal",Review(role)==(0,0,0));
        int index=Array.FindIndex(Lineup.Pitch,s=>s.Code=="STC");
        Expect(role.Tactic.Roles.Set(index,RolePlan.Encode(PlayerRole.AdvancedForward,RoleDuty.Attack)),"STC rolü atanamadı");
        Check("role",Review(role)==(1,0,0) && role.PlayerIds.Contains(striker.Id));
        var ages=Build();
        var limit=Add(ages,Position.GK,92,true);
        limit.Age=GameConfig.Current.U21MaxAge;
        Check("age-limit",Pick(ages).IsStarter(limit.Id));
        limit.Age++;
        Check("over-age",!Pick(ages).Slots.ContainsKey(limit.Id));
        world.MovePlayer(world.PlayersOf(ages).First(p=>p.IsGoalkeeper),null);
        Check("emergency",Pick(ages).IsStarter(limit.Id));
        var limited=Build(GameConfig.Current.AiSquadMax-1);
        var second=Add(limited,Position.ST,72,true);
        var first=Add(limited,Position.GK,90,true);
        Check("last-place",Review(limited)==(1,0,0) && limited.PlayerIds.Contains(first.Id) &&
            limited.YouthPlayerIds.Contains(second.Id) && limited.PlayerIds.Count==GameConfig.Current.AiSquadMax);
        var multi=Build();
        var versatile=Add(multi,Position.CB,93,true);versatile.AltPositions.Add(Position.CM);
        var other=Add(multi,Position.ST,82,true);
        Check("above-intake",Review(multi,1)==(2,0,0) && multi.PlayerIds.Count(id=>id==versatile.Id)==1 &&
            multi.PlayerIds.Contains(other.Id) && multi.YouthPlayerIds.Count==0);
        var rotation=Build();
        var runner=Add(rotation,Position.ST,81,true);
        var today=world.Calendar.Today;
        foreach(int days in new[]{1,3,5})
        {
            var game=new Match{Competition=CompetitionKind.Friendly,Played=true,Date=today.AddDays(-days),
                HomeClubId=rotation.Id,AwayClubId=human.Id,Summary=new MatchSummary()};
            game.Summary.Players.Add(new MatchPlayerLine{PlayerId=runner.Id,Slot="STC",Started=true,Minutes=90});
            world.Friendlies.Add(game);
        }
        var matchLoad=Fitness.RecentLoads(world,today)[runner.Id];
        Check("load",matchLoad.WeekMinutes==270 && matchLoad.Fatigue>0 && Pick(rotation).IsStarter(runner.Id) &&
            !Lineup.AutoPick(world,rotation,"4-3-3",comp:CompetitionKind.SuperLig,
                rotationCost:p=>p==runner?5*matchLoad.Fatigue:0).IsStarter(runner.Id),matchLoad.WeekMinutes);
        // Aynı kimlik, rakip, tarih, kondisyon ve yük. Tek fark A takıma kaydedilmesi.
        var ctx=new AiTactics.Context{Competition=CompetitionKind.SuperLig,Date=today};
        var youthPick=new Tactic();
        AiTactics.Prepare(world,rotation,human,youthPick,ctx);
        world.MovePlayer(runner,rotation);
        var seniorPick=new Tactic();
        AiTactics.Prepare(world,rotation,human,seniorPick,ctx);
        Check("ai-rotation",youthPick.Lineup.SlotOf(runner.Id)==seniorPick.Lineup.SlotOf(runner.Id),
            youthPick.Lineup.IsStarter(runner.Id)?1:0,seniorPick.Lineup.IsStarter(runner.Id)?1:0);
        var crowded=Build();
        var group=Enumerable.Range(0,6).Select(_=>Add(crowded,Position.ST,95,true)).ToArray();
        group[0].Retiring=true;
        world.LoanBids.Add(new LoanBid{PlayerId=group[1].Id,Status=BidStatus.Sent});
        world.Bids.Add(new TransferBid{PlayerId=group[2].Id,Status=BidStatus.Countered});
        world.AiMoves.Add(new AiMove{PlayerId=group[3].Id});
        world.Deals.Add(new TransferDeal{PlayerId=group[4].Id,Status=DealStatus.Talks});
        world.Loans.Add(new PlayerLoan{PlayerId=group[5].Id,Status=LoanStatus.Arranged});
        Check("pending",Review(crowded,6)==(0,0,0) && group.All(p=>p.ClubId==crowded.Id && crowded.YouthPlayerIds.Contains(p.Id)));
    }
}
