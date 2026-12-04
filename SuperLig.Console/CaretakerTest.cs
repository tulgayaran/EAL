using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using SuperLig.Core.Commands;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Net;
using SuperLig.Core.Save;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;
using SuperLig.Core.WorldGen;

namespace SuperLig.ConsoleApp
{
    /// <summary>
    /// Araç: VEKİL YÖNETİM denemesi — SuperLig.Console vekil [csv] [port]: üç menajerli çevrimiçi oyun (host Tulga, Mehmet, Ali), draft ayrık listelerle hızlıca kapatılır, sonra sezon içinde:
    /// devir kuralları (yalnız host, yalnız draft'tan sonra, yalnız dolu koltuk), vekildeki koltuğun beklenmemesi (gün ve maç), vekil maçının kilidi ve girdisi (menajerin taktiği, vekil kadrosu, motor yapay zekâ),
    /// canlı hesap = gün sonu tekrarı, soruların sorulmaması, kadro kaydı, satış teklifi gelmemesi, geri dönüş (maça giden olmadan / olduktan sonra), anlık görüntü ve disk yüklemesi, vekil kadrosu (Lineup.Caretaker),
    /// ve ağ döngüsü (ada göre koltuk, host devri, Welcome maskesi, dönen menajerin koltuğunu geri alması).
    /// </summary>
    internal static partial class Program
    {
        static int CaretakerTool(string src, int port)
        {
            GameConfig.Load(Path.Combine(Path.GetDirectoryName(src), GameConfig.FileName));
            GameConfig.Current.ListTalkChancePct = new[] { 0, 0 };   // listeye konan oyuncu konuşmaya gelmez: yanıt zorunlu sorusu denemenin gün akışını kilitlemez
            GameConfig.Current.PlayTalkChancePct = new[] { 0.0, 0.0 };   // oynamayan mutsuz oyuncu da gelmez (aynı gerekçe)
            GameLog.Start(Path.Combine(AppContext.BaseDirectory, "SuperLig-vekil.log"), "vekil yönetim denemesi");
            int fail = 0;
            void Check(bool ok, string what) { System.Console.WriteLine($"  [{(ok ? "OK " : "HATA")}] {what}"); if (!ok) fail++; }

            var st = new WorldSettings { Seed = 7, HumanCount = 3 };
            var w = WorldBuilder.Build(CsvReader.ReadFile(src), st, out var rep);
            StaffCsvLoader.LoadInto(w, StaffCsvLoader.PathBeside(src));
            ClubCsvLoader.LoadInto(w, ClubCsvLoader.PathBeside(src));
            PlayerCsvLoader.LoadAcademyInto(w, PlayerCsvLoader.AcademyPathBeside(src));
            var ses = new GameSession(w, occupiedSeats: 3) { Online = true };
            string[] managers = { "Tulga", "Mehmet", "Ali" }, clubs = { "Yeşilköy SK", "Florya FK", "Kadıköy Gücü" };
            for (int s = 0; s < 3; s++)
            {
                ses.Execute(new SetManagerNameCommand { Seat = s, ManagerName = managers[s], ClubName = clubs[s] });
                ses.Execute(new SetBudgetCommand { Seat = s, Staff = 25_000_000 });
                ses.Execute(new SetupDoneCommand { Seat = s });
            }

            // ---- 1) draft sürerken vekil yok; draft ayrık listelerle kapanır
            System.Console.WriteLine("1) DRAFT");
            Check(!ses.Execute(new SeatAiCommand { Seat = 0, TargetSeat = 2, On = true }).Ok, "draft sürerken vekil reddedilir");
            for (int s = 0; s < 3; s++) ses.Execute(new DraftPicksSubmitCommand { Seat = s });
            bool Other(int seat, int id) => Enumerable.Range(0, 3).Any(x => x != seat && w.Draft.Seats[x].InWish(id));
            for (int s = 0; s < 3; s++)
            {
                var d = w.Draft.Seats[s];
                var free = d.Offered.Where(id => ses.DraftAvailable(id) && !Other(s, id) && !DraftGenerator.StarLocked(w, w.GetPlayer(id))).ToList();
                foreach (var id in free.Where(id => w.GetPlayer(id).IsGoalkeeper).Take(2).Concat(free.Where(id => !w.GetPlayer(id).IsGoalkeeper).OrderBy(id => w.GetPlayer(id).Value).Take(GameConfig.Current.DraftWishMin - 2)))
                    ses.Execute(new DraftToggleCommand { Seat = s, PlayerId = id });
                FitBudget(ses, w, s);
            }
            int guard = 0;
            while (w.Draft.Active && !w.Draft.Resolved && guard++ < 400)
            {
                var dr = w.Draft; bool moved = false;
                for (int s = 0; s < 3; s++)
                {
                    var d = dr.Seats[s];
                    if (dr.Stage == DraftStage.Lists && !d.Submitted)
                    {
                        if (d.Phase == DraftPhase.PrePicks) { moved |= ses.Execute(new DraftPicksSubmitCommand { Seat = s }).Ok; continue; }
                        FitBudget(ses, w, s);
                        var r = ses.Execute(new DraftSubmitCommand { Seat = s });
                        if (!r.Ok)
                        {   // eksik liste: kimsenin listesinde olmayan en ucuzlarla tamamla
                            foreach (var id in d.Offered.Where(id => !d.InWish(id) && ses.DraftAvailable(id) && !Other(s, id)).OrderBy(id => w.GetPlayer(id).Value).Take(4)) ses.Execute(new DraftToggleCommand { Seat = s, PlayerId = id });
                            r = ses.Execute(new DraftSubmitCommand { Seat = s });
                            if (!r.Ok) System.Console.WriteLine($"    liste (koltuk {s}): {r.Message}");
                        }
                        moved |= r.Ok;
                    }
                    else if (dr.Stage == DraftStage.AuctionPrep && !d.LoanDecided) moved |= ses.Execute(new LoanDecideCommand { Seat = s, Amount = 0 }).Ok;
                    else if (dr.Stage == DraftStage.Auction && dr.AuctionTurnSeat == s) moved |= ses.Execute(new AuctionBidCommand { Seat = s, Pass = true }).Ok;
                    else if (dr.Stage == DraftStage.Negotiation && !d.NegotiationDone)
                    {
                        var r = GameConfig.Current.DraftDirectSigning ? ses.Execute(new SignSubmitCommand { Seat = s }) : ses.Execute(new NegotiationDoneCommand { Seat = s });
                        if (!r.Ok) System.Console.WriteLine($"    imza (koltuk {s}): {r.Message} — {string.Join(" | ", ses.SigningProblems(s))}");
                        moved |= r.Ok;
                    }
                    else if (dr.Stage == DraftStage.Staff && !d.StaffDone) { PickStaff(ses, w, s); moved = true; }
                    if (!w.Draft.Active || w.Draft.Resolved) break;
                }
                if (!moved) { System.Console.WriteLine($"    draft ilerlemiyor: evre {w.Draft.Stage}"); break; }
            }
            var c0 = w.GetHumanClub(0); var c1 = w.GetHumanClub(1); var c2 = w.GetHumanClub(2);
            Check(w.Draft.Resolved && c0.PlayerIds.Count >= 20 && c1.PlayerIds.Count >= 20 && c2.PlayerIds.Count >= 20, $"draft kapandı ({guard} tur): kadrolar {c0.PlayerIds.Count} / {c1.PlayerIds.Count} / {c2.PlayerIds.Count}; bugün {w.Calendar.Today:dd.MM.yyyy}");
            if (!w.Draft.Resolved) return 2;

            // ---- 2) devir kuralları
            System.Console.WriteLine("2) DEVİR KURALLARI");
            foreach (int s in new[] { 0, 1 }) { int q = ses.Inbox[s].FindIndex(m => m.Pending && m.ActionKey == GameSession.AskAssistantFriendlies); if (q >= 0) ses.Execute(new InboxReplyCommand { Seat = s, MessageIndex = q, Yes = false }); }
            Check(!ses.Execute(new SeatAiCommand { Seat = 1, TargetSeat = 2, On = true }).Ok, "host olmayan koltuk devredemez");
            Check(!ses.Execute(new SeatAiCommand { Seat = 0, TargetSeat = 0, On = true }).Ok && !ses.Execute(new SeatAiCommand { Seat = 0, TargetSeat = 4, On = true }).Ok, "host'un kendi koltuğu ve boş koltuk devredilemez");
            ses.Online = false; Check(!ses.Execute(new SeatAiCommand { Seat = 0, TargetSeat = 2, On = true }).Ok, "çevrimdışı oyunda vekil yok"); ses.Online = true;
            Check(!ses.Execute(new SeatAiCommand { Seat = 0, TargetSeat = 2, On = false }).Ok, "vekilde olmayan koltuk geri alınamaz");

            // Ali hiç taktik kurmadan vekile geçer: maç girdisi yapay zekâ hazırlığıyla (kayıtlı yuvalar boş kalır)
            int inbox2 = ses.Inbox[2].Count;
            var on = ses.Execute(new SeatAiCommand { Seat = 0, TargetSeat = 2, On = true });
            Check(on.Ok && ses.SeatAi[2] && ses.IsReady(2) && ses.SeatDone(2) && ses.Inbox[2].Count == inbox2 + 1 && ses.Inbox[2].Last().Title == "The assistant is running the club", $"Ali'nin kulübü vekilde: {on.Message}");
            Check(!ses.Execute(new SeatAiCommand { Seat = 0, TargetSeat = 2, On = true }).Ok, "ikinci devir reddedilir");
            {
                var m0 = w.AllMatches().Where(x => !x.Played && (x.HomeClubId == c2.Id || x.AwayClubId == c2.Id)).OrderBy(x => x.Date).First();
                w.MatchCommands.Add(new MatchCommandRecord { MatchKey = m0.Key, Chain = 0, ClubId = c2.Id, Kind = GameSession.MatchCmdTakeover, A = GameSession.CaretakerMark });   // kilit elle (maç günü değil): yalnız girdi denenir
                var (h, a, _) = ses.MatchInputs(m0); var mine = m0.HomeClubId == c2.Id ? h : a;
                Check(!mine.Human && mine.Lineup != null && mine.Lineup.StarterCount == 11 && !GameSession.TacticCreated(c2), $"taktiği kurulmamış vekil kulübü: girdi yapay zekâ hazırlığıyla (ilk 11 {mine.Lineup?.StarterCount}, diziliş {mine.Lineup?.FormationName}), yuvalar boş kaldı");
                w.MatchCommands.RemoveAll(k => k.MatchKey == m0.Key);
            }
            // geri alınınca taktik sorusu gelir (vekildeyken sorulmamıştı ya da zaten bekliyordu); Ali taktiğini kurar, haftasını boş bırakır, bir oyuncusunu satışa koyar
            var off = ses.Execute(new SeatAiCommand { Seat = 0, TargetSeat = 2, On = false });
            Check(off.Ok && !ses.SeatAi[2] && !ses.IsReady(2) && ses.Inbox[2].Any(m => m.Pending && m.ActionKey == GameSession.AskTactics), $"geri alındı: {off.Message}; taktik sorusu bekliyor");
            SetTacticsIfAsked(ses, w, 2); SellSeasonTicketsIfAsked(ses, 2);
            { int q = ses.Inbox[2].FindIndex(m => m.Pending && m.ActionKey == GameSession.AskAssistantFriendlies); if (q >= 0) ses.Execute(new InboxReplyCommand { Seat = 2, MessageIndex = q, Yes = false }); }
            var listed = w.PlayersOf(c2).OrderBy(p => p.Ovr).First();
            ses.Execute(new TransferListCommand { Seat = 2, PlayerId = listed.Id, Listed = true });
            string savedLineup = string.Join(",", c2.Tactic.Lineup.Slots.OrderBy(kv => kv.Key).Select(kv => kv.Key + ":" + kv.Value));
            var savedStyle = c2.Tactic.Style;

            // ---- 3) sezon: Ali vekilde, host ve Mehmet oynar
            System.Console.WriteLine("3) SEZON (Ali vekilde)");
            Check(ses.Execute(new SeatAiCommand { Seat = 0, TargetSeat = 2, On = true }).Ok, "Ali'nin kulübü yeniden vekilde");
            int trainingAsks2 = ses.Inbox[2].Count(m => m.ActionKey == GameSession.AskTrainingWeek), played2 = 0, days = 0, liveSame = 0, liveDiff = 0, vsHuman = 0, rested = 0, waited = 0;
            bool inputsOk = true, latchOk = true, advanceOk = true;
            while (played2 < 4 && days++ < 120)
            {
                var today = w.Calendar.Today; var m = ses.MatchToday(c2.Id);
                (int hg, int ag)? live = null;
                if (m != null)
                {
                    latchOk &= ses.CaretakerMatch(m, c2) && ses.MatchReady(2) && !ses.MatchWaitingSeats().Contains(2) && ses.MatchProgress(2, m.Key) == int.MaxValue && m.Seed != 0;
                    var (h, a, seed) = ses.MatchInputs(m); var mine = m.HomeClubId == c2.Id ? h : a; var lu = mine.Lineup;
                    var starters = lu.Slots.Where(kv => Lineup.IsPitchCode(kv.Value)).Select(kv => w.GetPlayer(kv.Key)).ToList();
                    inputsOk &= !mine.Human && lu.StarterCount == 11 && starters.All(p => p.Available && p.ClubId == c2.Id) && mine.Tactic.Style == savedStyle && lu.Problems(w, c2, m.Competition).Count == 0;
                    if (c2.Tactic.Lineup.Slots.Where(kv => Lineup.IsPitchCode(kv.Value)).Any(kv => !lu.IsStarter(kv.Key))) rested++;
                    System.Console.WriteLine($"    {today:dd.MM} {m.Competition} v {w.GetClub(m.HomeClubId == c2.Id ? m.AwayClubId : m.HomeClubId).Name}: çıkanlar " + string.Join(", ", c2.Tactic.Lineup.Slots.Where(kv => Lineup.IsPitchCode(kv.Value) && !lu.IsStarter(kv.Key)).Select(kv => { var p = w.GetPlayer(kv.Key); return $"{p.Name} ({kv.Value}; kond {p.Condition}{(p.Available ? "" : ", oynayamaz")}{(Registration.Eligible(w, c2, p, m.Competition) ? "" : ", kayıtsız")}) → {w.GetPlayer(lu.PlayerAt(kv.Value) ?? 0)?.Name}"; })));
                    var opp = w.GetClub(m.HomeClubId == c2.Id ? m.AwayClubId : m.HomeClubId); if (opp.IsHuman) vsHuman++;
                    var rl = new MatchSim(w).Play(h, a, seed, ses.MatchCommandsFor(m).ToList()); live = (rl.HomeGoals, rl.AwayGoals);   // canlı ekranın hesabı (gün içinde)
                }
                if (ses.MatchWaitingSeats().Contains(2)) waited++;
                Cont(ses, w, 0, 1);
                advanceOk &= w.Calendar.Today > today;
                if (m != null) { played2++; if (m.Played && live.Value.hg == m.HomeGoals && live.Value.ag == m.AwayGoals) liveSame++; else liveDiff++; }
            }
            Check(advanceOk && days < 120, $"gün yalnız host ve Mehmet'in CONTINUE'suyla ilerledi ({days} gün, bugün {w.Calendar.Today:dd.MM.yyyy}); Ali için maç beklenen gün {waited}");
            Check(latchOk && played2 == 4, $"Ali'nin {played2} maçı kilitlendi (kayıt + GO TO MATCH sayıldı + seed), insan rakibe karşı {vsHuman}");
            Check(inputsOk, $"vekil maç girdisi: motor yapay zekâ, ilk 11 tam ve oynayabilir, stil menajerin ({Tactic.StyleLabel(savedStyle)}); kadroda değişiklik yapılan maç {rested}");
            Check(liveSame == 4 && liveDiff == 0, $"canlı hesap = gün sonu tekrarı: {liveSame} / {liveSame + liveDiff}");
            Check(string.Join(",", c2.Tactic.Lineup.Slots.OrderBy(kv => kv.Key).Select(kv => kv.Key + ":" + kv.Value)) == savedLineup && c2.Tactic.Style == savedStyle, "menajerin kayıtlı kadrosu ve taktiği değişmedi");
            Check(ses.Inbox[2].Count(m => m.ActionKey == GameSession.AskTrainingWeek) == trainingAsks2 && !ses.TrainingWeekFilled(c2), "vekildeyken haftalık antrenman sorusu sorulmadı (boş günler şablonla)");
            Check(!w.Deals.Any(dl => dl.Sale && dl.Seat == 2) && !w.Bids.Any(b => b.AiBuyer && b.PlayerId == listed.Id) && w.GetPlayer(listed.Id).ClubId == c2.Id && !ses.Inbox[2].Any(m => m.ActionKey != null && m.ActionKey.StartsWith(GameSession.AskSaleOffer)), $"satışa konan {listed.Name} için teklif gelmedi, oyuncu kulüpte");
            Check(ses.Inbox[2].Any(m => m.Kind == InboxKind.Match), "maç sonuçları Ali'nin gelen kutusuna düştü");
            {
                var dl = Registration.Deadline(w, c2, RegList.League);
                bool past = dl != null && w.Calendar.Today.Date > dl.Value.Date;
                Check(!past || (Registration.Valid(c2, RegList.League) && !ses.RegistrationPending(2, RegList.League)), past ? $"lig kadro kaydı son gününde kendiliğinden doldu ({Registration.Count(c2, RegList.League)} oyuncu), soru yok" : "lig kadro kaydı son günü henüz gelmedi");
            }

            // ---- 4) vekil kadrosu (Lineup.Caretaker): şekil korunur, yorgun / oynayamayan yerine o yerin en iyisi
            System.Console.WriteLine("4) VEKİL KADROSU");
            {
                var src0 = c2.Tactic.Lineup; int rest = GameConfig.Current.CaretakerRestCondition;
                var keepCond = w.PlayersOf(c2).ToDictionary(p => p.Id, p => p.Condition);
                foreach (var p in w.PlayersOf(c2)) p.Condition = 95;
                var same = Lineup.Caretaker(w, c2, src0, rest, null);
                var fit = src0.Slots.Where(kv => Lineup.IsPitchCode(kv.Value) && w.GetPlayer(kv.Key).Available).ToList(); int outN = src0.StarterCount - fit.Count;   // oynayabilen ilk 11 oyuncuları (sakat / cezalı olanların yeri dolar)
                Check(fit.All(kv => same.SlotOf(kv.Key) == kv.Value) && same.StarterCount == 11 && new HashSet<string>(same.OccupiedCodes).SetEquals(src0.OccupiedCodes) && same.Problems(w).Count == 0,
                      $"herkes dinç: menajerin oynayabilen {fit.Count} oyuncusu yerinde, oynayamayan {outN} oyuncunun yeri doldu");
                var tired = w.GetPlayer(fit.First(kv => !w.GetPlayer(kv.Key).IsGoalkeeper).Key); string code = src0.SlotOf(tired.Id);
                tired.Condition = 40;
                var lu = Lineup.Caretaker(w, c2, src0, rest, null); var inP = lu.PlayerAt(code);
                Check(inP.HasValue && inP.Value != tired.Id && w.GetPlayer(inP.Value).Condition >= rest && !lu.IsStarter(tired.Id) && new HashSet<string>(lu.OccupiedCodes).SetEquals(src0.OccupiedCodes)
                      && fit.Where(kv => kv.Key != tired.Id).All(kv => lu.SlotOf(kv.Key) == kv.Value) && lu.Problems(w).Count == 0,
                      $"yorgun {tired.Name} ({code}) dinlendi, yerine {(inP.HasValue ? w.GetPlayer(inP.Value).Name : "?")}; ötekiler ve şekil aynı");
                // hazır olmayan şekil: bir oyuncu boş bir yere taşınır — vekil kadrosu o şekli korur (AutoPick varsayılan dizilişe dönerdi)
                var custom = new Lineup(); foreach (var kv in src0.Slots) custom.Slots[kv.Key] = kv.Value;
                var mover = custom.Slots.First(kv => Lineup.IsPitchCode(kv.Value) && !w.GetPlayer(kv.Key).IsGoalkeeper && kv.Key != tired.Id && w.GetPlayer(kv.Key).Available).Key;
                string freeCode = Lineup.Pitch.Select(ps => ps.Code).First(cd => cd != "GK" && !custom.PlayerAt(cd).HasValue);
                custom.MoveTo(mover, freeCode);
                bool preset = Lineup.Formations.Any(f => f.name == custom.FormationName);
                var lu2 = Lineup.Caretaker(w, c2, custom, rest, null);
                Check(new HashSet<string>(lu2.OccupiedCodes).SetEquals(custom.OccupiedCodes) && lu2.StarterCount == 11, $"taşınarak kurulmuş şekil ({custom.FormationName}{(preset ? "" : ", hazır diziliş değil")}) korunur");
                foreach (var p in w.PlayersOf(c2)) p.Condition = keepCond[p.Id];
            }

            // ---- 5) geri dönüş
            System.Console.WriteLine("5) GERİ DÖNÜŞ");
            {   // (a) maç günü, kimse maça gitmeden: kilit kalkar, Ali maçını kendi oynar
                int g = 0; while (ses.MatchToday(c2.Id) == null && g++ < 40) Cont(ses, w, 0, 1);
                var m = ses.MatchToday(c2.Id);
                bool had = m != null && ses.CaretakerMatch(m, c2);
                var r = ses.Execute(new SeatAiCommand { Seat = 0, TargetSeat = 2, On = false });
                Check(had && r.Ok && !ses.CaretakerMatch(m, c2) && !ses.MatchReady(2) && ses.MatchWaitingSeats().Contains(2) && ses.MatchInputs(m) is var inp && (m.HomeClubId == c2.Id ? inp.home : inp.away).Human,
                      "maç günü kimse maça gitmeden dönüş: kilit kalktı, Ali beklenir, maç onun (insan girdisi)");
                {
                    bool filled = ses.TrainingWeekFilled(c2), asked = ses.Inbox[2].Any(x => x.Pending && x.ActionKey == GameSession.AskTrainingWeek);
                    Check(asked == !filled, $"dönüşte antrenman sorusu: hafta {(filled ? "dolu (kalan günler maç) → soru yok, devirden önceki eski soru kapandı" : "boş → soru geldi")}");
                }
                // (b) yeniden vekil; host maça gittikten sonra dönüş: kilit kalır, maçı vekil bitirir
                Check(ses.Execute(new SeatAiCommand { Seat = 0, TargetSeat = 2, On = true }).Ok && ses.CaretakerMatch(m, c2), "aynı gün yeniden vekil: kilit yeniden kuruldu");
                var m0 = ses.MatchToday(c0.Id);
                if (m0 != null)
                {
                    SetTacticsIfAsked(ses, w, 0); if (ses.LineupProblem(0) != null) ses.Execute(new LineupCommand { Seat = 0, Op = LineupOp.AutoPick });
                    var go = ses.Execute(new MatchReadyCommand { Seat = 0 });
                    var back = ses.Execute(new SeatAiCommand { Seat = 0, TargetSeat = 2, On = false });
                    var lk = ses.Execute(new LineupCommand { Seat = 2, Op = LineupOp.AutoPick });
                    var sub = ses.Execute(new MatchTacticCommand { Seat = 2, MatchKey = m.Key, Chain = 3, Style = 0, Mentality = 0 });
                    Check(go.Ok && back.Ok && !ses.SeatAi[2] && ses.CaretakerMatch(m, c2) && ses.MatchReady(2) && !lk.Ok && lk.Message == GameSession.MatchLockedMessage && !sub.Ok && sub.Message == GameSession.TakenOverMessage,
                          "host maça gittikten sonra dönüş: kilit kaldı (maçı vekil bitirir), Ali'nin kadro komutu ve maç komutu reddedilir");
                    var (h, a, seed) = ses.MatchInputs(m); var rl = new MatchSim(w).Play(h, a, seed, ses.MatchCommandsFor(m).ToList());
                    FillTrainingWeek(ses, w, 2);
                    Cont(ses, w, 0, 1, 2);
                    Check(m.Played && m.HomeGoals == rl.HomeGoals && m.AwayGoals == rl.AwayGoals && !w.MatchCommands.Any(k => k.MatchKey == m.Key), $"o maçın canlı hesabı = gün sonu ({m.HomeGoals}-{m.AwayGoals}); kilit kaydı günle birlikte silindi");
                }
                else { Check(true, "(host'un o gün maçı yok: 'maça gidildikten sonra dönüş' adımı atlandı)"); ses.Execute(new SeatAiCommand { Seat = 0, TargetSeat = 2, On = false }); FillTrainingWeek(ses, w, 2); Cont(ses, w, 0, 1, 2); }
                var before = w.Calendar.Today; Cont(ses, w, 0, 1);
                Check(w.Calendar.Today == before && !ses.IsReady(2), "Ali döndükten sonra gün onu bekler");
                Cont(ses, w, 2); Check(w.Calendar.Today > before, "Ali de CONTINUE deyince gün ilerledi");
            }

            // ---- 6) herkes beklerken devir: gün hemen ilerler; anlık görüntü ve disk yüklemesi
            System.Console.WriteLine("6) BEKLERKEN DEVİR · ANLIK GÖRÜNTÜ");
            {
                int g = 0; while (ses.MatchToday(c2.Id) != null && g++ < 10) Cont(ses, w, 0, 1, 2);   // maçsız bir gün
                var before = w.Calendar.Today; Cont(ses, w, 0, 1);
                var r = ses.Execute(new SeatAiCommand { Seat = 0, TargetSeat = 2, On = true });
                Check(r.Ok && w.Calendar.Today > before, "host ve Mehmet beklerken Ali vekile verildi: gün hemen ilerledi");
                g = 0; while (ses.MatchToday(c2.Id) == null && g++ < 40) Cont(ses, w, 0, 1);
                var m = ses.MatchToday(c2.Id);
                var copy = SaveGame.FromBytes(SaveGame.ToBytes(ses, 0), out _); copy.Online = true;
                var cm = copy.MatchToday(copy.World.GetHumanClub(2).Id);
                bool snap = cm != null && copy.CaretakerMatch(cm, copy.World.GetHumanClub(2)) && copy.MatchReady(2) && !copy.SeatAi[2];
                for (int s = 0; s < World.HumanSeats; s++) copy.SeatAi[s] = ses.SeatAi[s];   // Welcome maskesi (NetClient)
                Check(m != null && snap && copy.StateHash() == ses.StateHash(), "anlık görüntü: kilit ve maç bayrakları taşındı, vekil maskesiyle durum özeti eşit");
                copy.ResetTurnFlags();
                Check(!copy.SeatAi[2] && !copy.CaretakerMatch(cm, copy.World.GetHumanClub(2)) && !copy.MatchReady(2) && copy.MatchWaitingSeats().Contains(2), "diskten yükleme: vekil sıfırlanır, kilit silinir, koltuk yine menajerin");
            }

            // ---- 7) ağ: ada göre koltuk, host devri, Welcome maskesi, dönen menajer
            System.Console.WriteLine("7) AĞ");
            {
                ses.Execute(new SeatAiCommand { Seat = 0, TargetSeat = 2, On = false });
                // ağdan önce (istemci yokken, doğrudan oturuma): host ve Ali'nin bekleyen işleri — ağ bölümünde yalnız Submit kullanılır (yayınsız komut kopyaları ayırırdı)
                foreach (int s in new[] { 0, 2 }) { SetTacticsIfAsked(ses, w, s); FillTrainingWeek(ses, w, s); SellSeasonTicketsIfAsked(ses, s); AnswerSaleOffers(ses, s, false); RegisterIfAsked(ses, s); if (ses.LineupProblem(s) != null) ses.Execute(new LineupCommand { Seat = s, Op = LineupOp.AutoPick }); }
                var host = new NetHost(ses, TcpTransport.Host(port), "Tulga");
                var clients = new List<NetClient>();
                NetClient Join(string name, string token)
                {
                    var c = new NetClient(TcpTransport.Connect("127.0.0.1", port, 3000), name, token) { WhileWaiting = () => { host.Poll(); foreach (var o in clients) if (o.Connected) o.Poll(); } };
                    clients.Add(c); return c;
                }
                void Pump(int ms = 150) { var sw = Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < ms) { host.Poll(); foreach (var c in clients) if (c.Connected) c.Poll(); Thread.Sleep(3); } }
                bool Same(NetClient c) => c.Joined && c.Connected && c.Session.StateHash() == host.Session.StateHash() && c.Seq == host.Seq;

                var ali = Join("ali", "tok-yeni-1"); Check(ali.WaitJoin(8000) && ali.Seat == 2, $"yüklenen oyunda ilk katılan Ali (yeni kimlik) ADIYLA kendi koltuğuna oturdu → koltuk {ali.Seat} (eskiden sıradaki boş koltuk: 1)");
                Pump();
                Check(host.MissingSeats().SequenceEqual(new[] { 1 }), "eksik koltuk: yalnız Mehmet (1)");
                var (n, err) = host.AiForMissing(); Pump();
                Check(n == 1 && err == null && ses.SeatAi[1] && ali.Session.SeatAi[1] && Same(ali), "host AI TAKES OVER: Mehmet'in kulübü vekilde, Ali'nin kopyasında da; durum özeti eşit");
                Check(host.MissingSeats().Count == 0 && host.AiForMissing().count == 0, "eksik kalmadı (ikinci basış hiçbir şey yapmaz)");
                // Ali ve host oynar: gün Mehmet'i beklemeden ilerler
                var before = w.Calendar.Today;
                var hr = host.Submit(new ContinueCommand()); Pump();
                var ar = ali.Submit(new ContinueCommand()); Pump(400);
                Check(hr.Ok && ar.Ok && w.Calendar.Today > before && Same(ali), $"host ve Ali CONTINUE: gün ilerledi ({w.Calendar.Today:dd.MM}), Mehmet beklenmedi; durum özeti eşit");
                // Ali koparken vekil sürüyor: yeniden bağlanınca Welcome maskesi vekili taşır
                ali.Dispose(); clients.Remove(ali); Pump(200);
                var ali2 = Join("Ali", "tok-yeni-2"); Check(ali2.WaitJoin(8000) && ali2.Seat == 2 && ali2.Session.SeatAi[1] && !ali2.Session.SeatAi[2], "yeniden bağlanan Ali'nin anlık görüntüsünde Mehmet'in koltuğu vekilde (Welcome maskesi)");
                Pump(); Check(Same(ali2), "durum özeti eşit");
                // Mehmet döner: host koltuğu kendiliğinden geri verir
                var meh = Join("Mehmet", "tok-yeni-3"); Check(meh.WaitJoin(8000) && meh.Seat == 1, $"Mehmet bağlandı → koltuk {meh.Seat}");
                Pump();
                Check(!ses.SeatAi[1] && !meh.Session.SeatAi[1] && !ali2.Session.SeatAi[1] && Same(meh) && Same(ali2), "Mehmet'in kulübü kendiliğinden geri verildi (üç kopyada); durum özeti eşit");
                Check(meh.Session.Inbox[1].Any(m => m.Title == "The assistant is running the club"), "Mehmet'in gelen kutusunda vekil notu");
                // host vazgeçer: WAIT FOR THEM AGAIN
                meh.Dispose(); clients.Remove(meh); Pump(200);
                host.AiForMissing(); Pump(); int rel = host.ReleaseAi(); Pump();
                Check(rel == 1 && !ses.SeatAi[1] && !ali2.Session.SeatAi[1] && Same(ali2), "host vazgeçti (WAIT FOR THEM AGAIN): koltuk yeniden beklenir");
                foreach (var c in clients) c.Dispose();
                host.Dispose();
            }

            System.Console.WriteLine(fail == 0 ? "\nVEKİL DENEMESİ: hepsi geçti" : $"\nVEKİL DENEMESİ: {fail} hata");
            GameLog.Close();
            return fail == 0 ? 0 : 2;
        }
    }
}
