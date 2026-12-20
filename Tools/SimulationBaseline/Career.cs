using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;
using SuperLig.Core.WorldGen;

internal sealed partial class MatchAudit
{
    // Yeni, geçici dünya. Normal gün sonu, takvim, kadro seçimi ve diğer yarışmalar açık.
    // Yalnız ana ligin sonuçları sayılır. Bir sonraki sezon aynı oturumda devam eder.
    private GameSession StartCareer()
    {
        // WorldBuilder her kurulumda farklı bir MatchSalt üretir. Tekrarlanabilir
        // karşılaştırma için yalnız bu geçici dünyada aynı başlangıç değerini seç.
        world.MatchSalt=world.Settings.Seed;
        var session=new GameSession(world,occupiedSeats:1);
        void Run(CommandResult result) => Expect(result.Ok,result.Message??"Kariyer komutu reddedildi");
        Run(session.Execute(new SetManagerNameCommand { Seat=0, ManagerName="Test",ClubName="Test United" }));
        Run(session.Execute(new SetBudgetCommand { Seat=0,Staff=25_000_000 }));
        Run(session.Execute(new SetupDoneCommand {Seat=0}));
        if(!world.Draft.Seats[0].PicksSubmitted)Run(session.Execute(new DraftPicksSubmitCommand {Seat=0}));
        var seat=world.Draft.Seats[0];
        var offered=seat.Offered.Select(world.GetPlayer).Where(x=>session.DraftAvailable(x.Id) && !DraftGenerator.StarLocked(world,x))
            .OrderBy(x=>x.Value+x.Wage).ToList();
        foreach(var player in offered.Where(x=>x.IsGoalkeeper).Take(3).Concat(offered.Where(x=>!x.IsGoalkeeper).Take(GameConfig.Current.DraftWishMin-3)))
            Run(session.Execute(new DraftToggleCommand { Seat=0,PlayerId=player.Id }));
        Run(session.Execute(new DraftSubmitCommand { Seat=0 }));
        Run(session.Execute(new SignSubmitCommand { Seat=0 }));
        if(world.Draft.Stage==DraftStage.Staff)
        {
            foreach(var s in StaffDraft.AutoPickOrder(world,world.GetHumanClub(0),seat))
                session.Execute(new StaffCommand { Seat=0, Op=StaffOp.Toggle, StaffId=s.Id });
            Run(session.Execute(new StaffCommand {Seat=0,Op=StaffOp.Submit}));
        }
        Expect(world.GetHumanClub(0).PlayerIds.Count>=11,"Deneme kadrosu eksik");
        Run(session.Execute(new AutoPlayCommand {Seat=0,On=true}));
        return session;
    }

    public void Career(TextWriter output,TextWriter? growth=null)
    {
        var session = StartCareer();
        // Aynı geçici kadrolarla birden çok fikstür. Normal kariyer ve kayıt akışına dokunmaz.
        var salt = Environment.GetEnvironmentVariable("EAL_TEST_MATCH_SALT");
        if (!string.IsNullOrEmpty(salt)) world.MatchSalt = int.Parse(salt, System.Globalization.CultureInfo.InvariantCulture);
        // Oturumun ürettiği sonuç paketini yalnız bellekte oku. Oyun kaydı veya
        // bağlantı açmadan özet ile pozisyonların ve xG'nin uyuştuğunu doğrula.
        var reports=new Dictionary<string,MatchReport>();
        session.DayEndSimulated+=(_,pack)=>{
            if(!world.Fixture.Matches.Any(m=>m.Date.Date==world.Calendar.Today.Date))return;
            var (keys,values)=SuperLig.Core.Net.MatchReportCodec.DecodeDay(pack());
            for(int j=0;j<keys.Length;j++)reports[keys[j]]=values[j];
        };
        output.WriteLine("season,date,round,club,opponent,score,against,xg,shots,id,slot,starter,minutes,goals,attempts,condition,sharpness,afterCondition,afterSharpness,playerXg,chances,matchSalt,matchSeed,returnBefore,returnAfter,injury,cause,days,injuryName,otherId,yellow,red,moraleBefore,moraleAfter,benchBefore,benchAfter,absentHurt,absentBanned,availableOmitted,unhappyOmitted,rating,assists,saves,won,lost,created,formStar,formCount,formFactor,role,ovr,setPieces14,goalkeeping14");
        var first=world.Calendar.Season;
        int done=0;
        growth?.WriteLine("season,stage,club,id,age,position,u21,ovr,pa,minutes,physical,mental,total,condition,sharpness");
        void Snapshot(int season,string phase)
        {
            if(growth==null)return;
            foreach(var c in world.SuperLigClubs.OrderBy(x=>x.Id))
            foreach(var q in world.PlayersOf(c).Concat(world.YouthOf(c)).OrderBy(x=>x.Id))
            {
                int physical=q.Attributes[Attr.Pace]+q.Attributes[Attr.Acceleration]+q.Attributes[Attr.Stamina];
                int mental=q.Attributes[Attr.Decisions]+q.Attributes[Attr.Anticipation]+q.Attributes[Attr.Positioning];
                int n=Development.WaveAttrs(q).Sum(k=>q.Attributes[k]);
                growth.WriteLine(FormattableString.Invariant($"{season},{phase},{c.Id},{q.Id},{q.Age},{q.Position},{(c.YouthPlayerIds.Contains(q.Id)?1:0)},{q.Ovr},{q.Potential},{Development.SeasonMinutes(q)},{physical},{mental},{n},{q.Condition},{q.Sharpness}"));
            }
            growth.Flush();
        }
        int sampled=0;
        for(int day=0;day<count*400;day++)
        {
            var date=world.Calendar.Today;
            int year=world.Calendar.Season;
            if(sampled!=year){Snapshot(year,"start");sampled=year;}
            var all=world.Fixture.Matches;
            var games=all.Where(m=>m.Date.Date==date.Date&&!m.Played).ToList();
            var before=games.SelectMany(m=>new[]{m.HomeClubId,m.AwayClubId}).Distinct()
                .SelectMany(cid=>world.PlayersOf(world.GetClub(cid)).Concat(world.YouthOf(world.GetClub(cid))))
                .DistinctBy(x=>x.Id).ToDictionary(x=>x.Id,x=>(x.Condition,x.Sharpness,x.BackFromInjury));
            var baseline=games.SelectMany(m=>new[]{m.HomeClubId,m.AwayClubId}).Distinct()
                .SelectMany(id=>world.PlayersOf(world.GetClub(id)).Select(p=>(club:id,p)))
                .ToDictionary(x=>x.p.Id,x=>(x.club,x.p.MoralePts,x.p.BenchRun,x.p.PlayingTimeHappiness,
                    x.p.Injured,ban:x.p.BanFor(CompetitionKind.SuperLig)));
            reports.Clear();
            var result = session.Execute(new ContinueCommand {Seat=0});
            Expect(result.Ok, result.Message ?? "Kariyer komutu reddedildi");
            session.FinishDayEndIfPending();
            Expect(world.Calendar.Today>date,"Takvim ilerlemedi");
            foreach(var m in games)
            {
                Expect(m.Played && m.Summary!=null,"Maç oynanmadı");
                var s=m.Summary!;
                var report=reports[m.Key];
                var shots=report.Events.Where(e=>e.Type is MatchEventType.Goal or MatchEventType.Chance).ToArray();
                Expect(shots.Length==s.Teams.Sum(t=>t.Shots) && Math.Abs(shots.Sum(e=>e.Xg)-s.Teams.Sum(t=>t.Xg))<1e-4,"Maç xG kontrolü");
                Expect(s.Players.Sum(x=>x.Goals)==m.HomeGoals+m.AwayGoals,"Lig gol sayısı");
                // İlk oyuncu satırına iki takımın toplamlarını bir kez yaz. Maçtan
                // sonra iyileşenler ve son cezasını çekenler için maç önü geçerlidir.
                int hurt=0,banned=0,available=0,unhappy=0;
                var played=s.Players.Select(x=>x.PlayerId).ToHashSet();
                foreach(int clubId in new[]{m.HomeClubId,m.AwayClubId})
                foreach(var q in world.PlayersOf(world.GetClub(clubId)))
                {
                    if(played.Contains(q.Id)||!baseline.TryGetValue(q.Id,out var start)||start.club!=clubId)continue;
                    if(start.Injured || start.ban>0)
                    {
                        if(start.Injured)hurt++;else banned++;
                        Expect(q.BenchRun==start.BenchRun && q.PlayingTimeHappiness==start.PlayingTimeHappiness,
                            $"forced absence {clubId}/{q.Id}/{date} {start.BenchRun} to {q.BenchRun}");
                    }
                    else
                    {
                        available++;
                        Expect(q.BenchRun==start.BenchRun+1,"genuine omission "+q.Id);
                        if(q.PlayingTimeHappiness==Happiness.Unhappy)unhappy++;
                    }
                }
                // Son iki haftada takvimdeki gerçek uzmanlık seansları. Yeni
                // güne girilince veya fikstür güncellenince maç günü sayılmasın.
                int on=(date.Date-world.Settings.SeasonStart.Date).Days;
                int[] pieces=new int[2],keepers=new int[2];
                for(int side=0;side<2;side++)
                {
                    var team=world.GetClub(side==0?m.HomeClubId:m.AwayClubId);
                    for(int d=Math.Max(0,on-14);d<on;d++)
                    {
                        if(!team.Training.TryGet(d,out var slot)||session.IsMatchDay(team.Id,d))continue;
                        foreach(var item in new[]{slot.am,slot.pm})
                        {
                            if(item==TrainingSession.SetPieces)pieces[side]++;
                            if(item==TrainingSession.Goalkeeping)keepers[side]++;
                        }
                    }
                }
                foreach(var pm in s.Players)
                {
                    var player=world.GetPlayer(pm.PlayerId);
                    var prior=before.GetValueOrDefault(pm.PlayerId,(-1,-1,false));
                    bool tracked=baseline.TryGetValue(pm.PlayerId,out var state);
                    Expect(player.MoralePts>=0 && player.MoralePts<=100 && player.Morale==MoraleModel.Of(player.MoralePts),"morale band");
                    var rec=report.Players.Single(x=>x.PlayerId==pm.PlayerId);
                    var hit=report.Events.FirstOrDefault(e=>e.PlayerId==pm.PlayerId && e.Type==MatchEventType.Injury);
                    var cause=Injuries.MatchCause(report,pm.PlayerId);
                    Expect(rec.Injury.HasValue==(hit!=null),"injury report");
                    if(hit!=null)
                    {
                        Expect(player.Injured && !player.BackFromInjury && player.Injury.TotalDays>0,"injury applied");
                        if(hit.OtherId>=0)
                            Expect(report.Events.Any(e=>e.Second==hit.Second && (e.Type is MatchEventType.Tackle or MatchEventType.Foul)
                                && (e.PlayerId==hit.OtherId && e.OtherId==hit.PlayerId || e.OtherId==hit.OtherId && e.PlayerId==hit.PlayerId)),"duel identity");
                    }
                    int t=pm.Team;
                    var stats=s.Teams[t];
                    var attempts=shots.Where(e=>e.PlayerId==pm.PlayerId).ToArray();
                    Expect(attempts.Length==pm.Shots && attempts.Count(e=>e.Type==MatchEventType.Goal)==pm.Goals,"Oyuncu şut ve gol sayıları");
                    string list=string.Join("|",attempts.Select(e=>FormattableString.Invariant($"{e.Minute}:{e.Chance}:{e.Xg:F6}:{e.Dist:F2}:{(e.Type==MatchEventType.Goal?1:0)}")));
                    output.WriteLine(FormattableString.Invariant($"{year},{date:yyyy-MM-dd},{m.Round},{(t==0?m.HomeClubId:m.AwayClubId)},{(t==0?m.AwayClubId:m.HomeClubId)},{(t==0?m.HomeGoals:m.AwayGoals)},{(t==0?m.AwayGoals:m.HomeGoals)},{stats.Xg:F6},{stats.Shots},{pm.PlayerId},{pm.Slot},{(pm.Started?1:0)},{pm.Minutes},{pm.Goals},{pm.Shots},{prior.Item1},{prior.Item2},{player.Condition},{player.Sharpness},{attempts.Sum(e=>e.Xg):F6},{list},{world.MatchSalt},{report.Seed},{(prior.Item3?1:0)},{(player.BackFromInjury?1:0)},{rec.Injury},{cause},{(rec.Injury.HasValue?player.Injury.TotalDays:0)},{(rec.Injury.HasValue?player.Injury.Name:"")},{hit?.OtherId??-1},{rec.Yellow},{(rec.Red?1:0)},{(tracked?state.MoralePts:-1)},{player.MoralePts},{(tracked?state.BenchRun:-1)},{player.BenchRun},{hurt},{banned},{available},{unhappy},{rec.Rating:F1},{rec.Assists},{rec.Saves},{rec.DuelsWon},{rec.DuelsLost},{rec.ChancesCreated},{player.FormStar},{player.FormRated},{MatchRatings.FormFactor(player):F6},{Lineup.Slot(pm.Slot)?.Row ?? -1},{player.Ovr},{pieces[t]},{keepers[t]}"));
                    hurt=banned=available=unhappy=0;
                }
                done++;
            }
            if(games.Count>0){output.Flush();Console.WriteLine($"{date:yyyy-MM-dd} {year} lig maçları {done}");}
            if(games.Count>0 && all.Count>0 && all.All(m=>m.Played))
            {
                Snapshot(year,"end");
                if(year==first+count-1)return;
            }
        }
        throw new InvalidDataException("Takvim tamamlanmadı");
    }
}
