using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.WorldGen;

namespace SuperLig.Core.Commands
{
    /// <summary>
    /// SEZON GEÇİŞİ (karar; tasarım §2.9). Biten sezonun ertesi 1 Temmuz'unda — gün o tarihe ilerleyince, günün öteki işlerinden önce — yeni sezon kurulur (<see cref="SeasonRollover"/>):
    /// kulüpler lig değiştirir (Premier League ↔ Championship: Sim.Promotion; Championship ↔ League One ve arka plan ligleri: Sim.LeagueMoves — tasarım §2.11), biten sezon arşive geçer, sezon sayacı
    /// artar, herkes bir yaş büyür, sezon sayaçları sıfırlanır, lig ve Championship fikstürleri, takvim (yaz ve kış pencereleri, maç günleri, sezon sonu), Avrupa kupaları ve FA Cup kurulur,
    /// arka plan liglerinin yeni fikstürü çekilir (WorldGen.LeagueBuilder.NewSeason), menajerlere yeni sezonun mesajları gider. WorldSettings.SeasonStart ilk sezonun başı olarak kalır (gün indeksinin sıfırı); süren sezonun başı
    /// World.SeasonStartDate'tir. Oyuncuların tatili yeni fikstürle kendiliğinden biter (Sim.Holiday).
    /// </summary>
    public sealed partial class GameSession
    {
        /// <summary>Bugün yeni sezonun ilk günü mü (süren sezonun başından bir yıl sonrası).</summary>
        private bool SeasonRolloverDue => World.Draft != null && World.Draft.Resolved && World.Calendar.Today.Date == World.SeasonStartDate.AddYears(1);

        /// <summary>30 HAZİRAN'DA BİTEN SÖZLEŞMELER — YAPAY ZEKÂ KULÜPLERİ (karar; tasarım §2.9; GameConfig.AiRenew*): sözleşmesi bu yaz ya da daha önce biten (ContractUntil ≤ yıl) oyuncunun
        /// sözleşmesi, kulübünün A takımında OVR sırasıyla ilk AiRenewKeepTop içindeyse ya da yaşı AiRenewMaxAge'in altındaysa AiRenewYears yıl uzar (aralıktan kura: dünya seed'i + oyuncu + yıl);
        /// ötekiler serbest kalır (kulüpsüz oyuncu: havuzda, insan menajer doğrudan sözleşme görüşür). Gidişi anlaşılmış, teklifi süren ya da kiralıktaki oyuncu serbest bırakılmaz (bir yıl uzar).
        /// İnsan kulüplerinin oyuncularına dokunulmaz. Menajerlere basın mesajı: serbest kalanların sayısı ve en değerlileri.</summary>
        private void AiContractsExpire(int year)
        {
            var w = World; var c = GameConfig.Current;
            int lo = c.AiRenewYears != null && c.AiRenewYears.Length > 0 ? Math.Max(1, c.AiRenewYears[0]) : 1, hi = c.AiRenewYears != null && c.AiRenewYears.Length > 1 ? Math.Max(lo, c.AiRenewYears[1]) : lo;
            int renewed = 0, kept = 0; var freed = new List<(Player p, Club from)>();
            foreach (var club in w.Clubs)
            {
                if (club.IsHuman) continue;
                var top = new HashSet<int>(w.PlayersOf(club).OrderByDescending(p => p.Ovr).ThenBy(p => p.Id).Take(Math.Max(0, c.AiRenewKeepTop)).Select(p => p.Id));
                foreach (var p in w.PlayersOf(club).Concat(w.YouthOf(club)).ToList())
                {
                    if (p.Retiring) continue;   // bu yaz futbolu bırakıyor (RetirePlayers)
                    if (p.ContractUntil <= 0 || p.ContractUntil > year) continue;
                    foreach (var d in w.Deals.Where(d => d.PlayerId == p.Id && d.PreContract && d.Status == DealStatus.Talks).ToList())
                    {   // imzalanmamış ön sözleşme görüşmesi sözleşmeyle birlikte biter (oyuncu serbest kalırsa serbest oyuncu olarak yeniden görüşülür)
                        d.Status = DealStatus.Cancelled;
                        if (d.Seat >= 0 && d.Seat < World.HumanSeats && SeatOccupied[d.Seat]) Post(d.Seat, InboxKind.Transfer, $"{p.Name}: pre-contract talks over", $"**{p.Name}**'s contract with {club.Name} has run out before you agreed terms — the pre-contract talks are over.", playerId: p.Id);
                    }
                    bool busy = w.Leaving(p) != null || w.LoanLive(p.Id) != null || w.Bids.Any(b => b.PlayerId == p.Id && b.Open) || w.Deals.Any(d => d.PlayerId == p.Id && d.Active);
                    if (busy) { p.ContractUntil = year + 1; kept++; continue; }
                    if (top.Contains(p.Id) || p.Age < c.AiRenewMaxAge)
                    {
                        p.ContractUntil = year + lo + (int)(MoraleModel.Unit(MoraleModel.Salt(w.Settings.Seed, p.Id, year, 77)) * (hi - lo + 1));
                        renewed++; continue;
                    }
                    foreach (var t in club.Tactics) if (t?.Lineup != null && t.Lineup.SlotOf(p.Id) != "-") { t.Lineup.Drop(p.Id); t.Lineup.RenumberBench(); }
                    if (c.AiMarketOn && !club.PoolOnly && club.PlayerIds.Contains(p.Id) && !AiClubs.Trades(w, club)) club.AiBuysLeft++;   // ligi oynanmayan kulüp: A takımından ayrılanın yerine bir alım hakkı (tasarım §9)
                    w.MovePlayer(p, null);
                    p.ContractUntil = 0; p.TransferListed = false; p.AskingPrice = 0; p.LoanListed = false; p.OfferedOn = null; p.OfferPrice = 0; p.Number = 0;
                    freed.Add((p, club));
                }
            }
            GameLog.Line($"Biten sözleşmeler (yapay zekâ kulüpleri, Haziran {year}): uzayan {renewed}, bekleyen işi olduğu için bir yıl uzayan {kept}, serbest kalan {freed.Count}" +
                         (freed.Count > 0 ? $" — yaş {freed.Min(x => x.p.Age)}–{freed.Max(x => x.p.Age)}, OVR ortalaması {freed.Average(x => (double)x.p.Ovr):0.0}; lig ve Championship kulüplerinden {freed.Count(x => x.from.InSuperLig || x.from.InChampionship)}" : ""));
            foreach (var (p, from) in freed.Where(x => x.from.InSuperLig || x.from.InChampionship).OrderByDescending(x => x.p.Ovr).ThenBy(x => x.p.Id))
                GameLog.Line($"  serbest: {p.Name} ({p.Position} {p.Ovr}, {p.Age}) — {from.Name}");
            if (freed.Count == 0) return;
            var best = freed.OrderByDescending(x => x.p.Value).ThenBy(x => x.p.Id).Take(8).ToList();
            string body = $"**{freed.Count} players** are without a club after their contracts ran out on 30 June.\n\n" + string.Join("\n", best.Select(x => $"**{x.p.Name}** ({x.p.Age}) — {x.from.Name}"));
            for (int s = 0; s < World.HumanSeats; s++) if (SeatOccupied[s] && w.GetHumanClub(s) != null) Post(s, InboxKind.Press, $"Contracts run out: {freed.Count} free agents", body);
        }

        /// <summary>30 HAZİRAN'DA BİTEN SÖZLEŞMELER — İNSAN KULÜPLERİ (karar: süresi biten oyuncu serbest kalır; tasarım §2.9): A takımının ve U21'in sözleşmesi bu yaz ya da daha önce biten
        /// (ContractUntil ≤ yıl) oyuncusu kulüpsüz kalır — taktik kadrolarından ve kayıt listelerinden çıkar, süren yenileme görüşmesi, satış görüşmesi ve ona gelen açık teklifler düşer.
        /// Satışı onaylanmış (bugün ayrılan) ya da kiralığı ayarlanmış / süren oyuncunun sözleşmesi bir yıl uzar; bana kiralık gelmiş oyuncuya dokunulmaz. Menajere giden oyuncuların listesi gelir.</summary>
        private void HumanContractsExpire(int year)
        {
            var w = World; var today = w.Calendar.Today;
            foreach (var club in w.Clubs.Where(c => c.IsHuman).ToList())
            {
                var gone = new List<Player>();
                foreach (var p in w.PlayersOf(club).Concat(w.YouthOf(club)).ToList())
                {
                    if (p.Retiring) continue;   // bu yaz futbolu bırakıyor (RetirePlayers)
                    if (p.ContractUntil <= 0 || p.ContractUntil > year) continue;
                    var loan = w.LoanLive(p.Id);
                    if (loan != null && loan.ToClubId == club.Id) continue;   // bana kiralık gelmiş: sözleşmesi sahibinde
                    if (loan != null || w.Leaving(p) != null) { p.ContractUntil = year + 1; continue; }
                    foreach (var d in w.Deals.Where(d => d.PlayerId == p.Id && d.Active && (d.Renewal || d.Sale)).ToList()) d.Status = DealStatus.Cancelled;
                    foreach (var b in w.Bids.Where(b => b.PlayerId == p.Id && b.Open && b.SellerClubId == club.Id).ToList()) { b.Status = BidStatus.Lapsed; b.ClosedOn = today; }
                    foreach (var t in club.Tactics) if (t?.Lineup != null && t.Lineup.SlotOf(p.Id) != "-") { t.Lineup.Drop(p.Id); t.Lineup.RenumberBench(); }
                    Registration.Remove(club, p.Id);
                    w.MovePlayer(p, null);
                    p.ContractUntil = 0; p.Clauses = new List<ContractItem>(); p.TransferListed = false; p.AskingPrice = 0; p.LoanListed = false; p.OfferedOn = null; p.OfferPrice = 0; p.Number = 0;
                    gone.Add(p);
                }
                if (gone.Count == 0) continue;
                GameLog.Line($"Biten sözleşmeler ({club.Name}): serbest kalan {gone.Count} — {string.Join(", ", gone.Select(p => $"{p.Name} ({p.Position} {p.Ovr}, {p.Age})"))}");
                if (club.Seat >= 0 && club.Seat < World.HumanSeats && SeatOccupied[club.Seat])
                    Post(club.Seat, InboxKind.Transfer, gone.Count == 1 ? $"{gone[0].Name} leaves: contract expired" : $"Contracts expired: {gone.Count} players leave",
                        $"{(gone.Count == 1 ? "His contract" : "Their contracts")} ran out on 30 June and {(gone.Count == 1 ? "he is" : "they are")} now without a club:\n" + string.Join("\n", gone.OrderByDescending(p => p.Ovr).ThenBy(p => p.Id).Select(p => $"**{p.Name}** ({PositionFormat.Fm(p.Position, p.AltPositions)}, {p.Age})")));
            }
        }

        /// <summary>30 HAZİRAN'DA BİTEN TEKNİK EKİP SÖZLEŞMELERİ — insan kulüpleri (karar; tasarım §7.0): sözleşmesi bu yaz ya da daha önce biten personel havuza döner (sözleşmesiz);
        /// menajere mesaj. Menajeri o gün yoksa (boş koltuk, vekil, tatil — tatili o sabah biten de) yardımcı sözleşmeleri kalite sırasıyla yeniler — zamlı maaş personel bütçesine sığdıkça; sığmayan ayrılır.
        /// Yapay zekâ kulüplerinin personeline dokunulmaz.</summary>
        private void HumanStaffContractsExpire(int year)
        {
            var w = World;
            foreach (var club in w.Clubs)
            {
                if (!club.IsHuman) continue;
                var due = w.StaffOf(club).Where(x => x.ContractUntil > 0 && x.ContractUntil <= year).OrderByDescending(x => x.Quality).ThenBy(x => x.Id).ToList();
                if (due.Count == 0) continue;
                var hol = club.MgrHoliday; var today = w.Calendar.Today.Date;
                bool away = club.Seat < 0 || club.Seat >= World.HumanSeats || !SeatOccupied[club.Seat] || SeatAi[club.Seat] || hol.On || hol.Until.HasValue && hol.Until.Value.Date == today;   // tatili bu sabah biten menajer de yoktu
                var gone = new List<Staff>(); int renewed = 0;
                foreach (var x in due)
                {
                    long wage = StaffPool.RenewWage(w, x);
                    if (away && wage - x.Wage <= StaffEffects.BudgetLeft(w, club)) { x.Wage = wage; x.ContractUntil = year + Math.Max(1, GameConfig.Current.StaffContractYears); renewed++; continue; }
                    club.StaffIds.Remove(x.Id); x.ClubId = null; x.ContractUntil = 0; gone.Add(x);
                }
                StaffEffects.Refresh(w, club);
                GameLog.Line($"Biten personel sözleşmeleri ({club.Name}): ayrılan {gone.Count}{(gone.Count > 0 ? " — " + string.Join(", ", gone.Select(x => $"{x.Name} ({Staff.RoleShort(x.Role).ToLowerInvariant()}, kalite {x.Quality})")) : "")}{(renewed > 0 ? $"; yardımcının yenilediği {renewed}" : "")}");
                if (gone.Count > 0 && SeatHere(club.Seat))
                    Post(club.Seat, InboxKind.Board, gone.Count == 1 ? $"{gone[0].Name} has left: contract over" : $"Staff contracts over: {gone.Count} have left",
                        string.Join("\n", gone.Select(x => $"**{x.Name}** ({Staff.RoleLabel(x.Role)})")));
            }
        }

        /// <summary>SÖZLEŞME HATIRLATMALARI (karar; tasarım §9): ön sözleşme döneminin açıldığı gün (sözleşme bitiminden PreContractMonths ay önce — 6 ay: 1 Ocak) ve 1 Haziran'da her menajere
        /// sözleşmesi bu yaz biten kendi oyuncularının listesi (A takımı ve U21; yenilenmezse 30 Haziran'da serbest kalırlar) ve — ayrı mesajla, aynı iki günde — sözleşmesi bu sezon biten
        /// TEKNİK EKİBİNİN listesi (son altı ayın uyarısı ve 1 Haziran'daki son hatırlatma; yenilenmeyen 30 Haziran'da ayrılır). Dönemin açıldığı gün ayrıca ön sözleşmeye açık oyuncuların
        /// sayısı ve en değerli onu (yaşı ve kulübüyle) basın mesajı olarak gelir.</summary>
        private void ContractReminders()
        {
            var w = World; if (w.Draft == null || !w.Draft.Resolved) return;
            var today = w.Calendar.Today.Date; var end = w.SeasonStartDate.AddYears(1); int months = GameConfig.Current.PreContractMonths;
            bool opening = months > 0 && today == end.AddMonths(-months), june = today == end.AddMonths(-1);
            if (!opening && !june) return;
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue; var hc = w.GetHumanClub(s); if (hc == null) continue;
                {   // teknik ekip: sözleşmesi bu sezon bitenler (karar) — oyuncularla aynı iki günde (son altı ayın başı ve 1 Haziran); Staff sayfasında yenilenir, yenilenmeyen 30 Haziran'da ayrılır
                    var st = w.StaffOf(hc).Where(x => StaffPool.Expiring(w, x)).OrderByDescending(x => x.Quality).ThenBy(x => x.Id).ToList();
                    if (st.Count > 0)
                        Post(s, InboxKind.Board, st.Count == 1 ? $"Staff contract running out: {st[0].Name}" : $"Staff contracts running out: {st.Count}",
                            $"{(st.Count == 1 ? "This contract ends" : "These contracts end")} on **30 June**. Renew on the Staff page or {(st.Count == 1 ? "he leaves" : "they leave")}:\n"
                            + string.Join("\n", st.Select(x => $"**{x.Name}** ({Staff.RoleLabel(x.Role)}) — {Money.Format(StaffPool.RenewWage(w, x))} p/a to renew (now {Money.Format(x.Wage)})")));
                }
                var exp = w.PlayersOf(hc).Concat(w.YouthOf(hc)).Where(p => p.ContractUntil > 0 && p.ContractUntil <= end.Year && !(w.LoanLive(p.Id) is PlayerLoan l && l.ToClubId == hc.Id)).OrderByDescending(p => p.Ovr).ThenBy(p => p.Id).ToList();
                if (exp.Count == 0) continue;
                Post(s, InboxKind.Board, exp.Count == 1 ? $"Contract running out: {exp[0].Name}" : $"Contracts running out: {exp.Count} players",
                    $"{(exp.Count == 1 ? "This contract ends" : "These contracts end")} on **30 June**. Without a new contract {(exp.Count == 1 ? "he leaves" : "they leave")} for nothing:\n" + string.Join("\n", exp.Select(p => $"**{p.Name}** ({PositionFormat.Fm(p.Position, p.AltPositions)}, {p.Age}) — {Money.Format(p.Wage)} a year")));
            }
            if (!opening) return;
            var pre = w.Players.Where(PreContractOpen).OrderByDescending(p => p.Value).ThenBy(p => p.Id).ToList();
            GameLog.Event(w.Calendar.Today, $"ön sözleşme dönemi açıldı: {pre.Count} oyuncu" + (pre.Count > 0 ? $" (yaş {pre.Min(p => p.Age)}–{pre.Max(p => p.Age)}, OVR ortalaması {pre.Average(p => (double)p.Ovr):0.0})" : ""));
            if (pre.Count == 0) return;
            string body = $"**{pre.Count} players** are in the last {months} months of their contracts and will not be offered a new one by their clubs. Agree terms with them now and they join on **{end:d MMMM}** without a fee.\n\n"
                + string.Join("\n", pre.Take(10).Select(p => $"**{p.Name}** ({p.Age}) — {w.GetClub(p.ClubId.Value)?.Name}"));
            for (int s = 0; s < World.HumanSeats; s++) if (SeatOccupied[s] && w.GetHumanClub(s) != null) Post(s, InboxKind.Press, $"Pre-contracts: {pre.Count} players available", body);
        }

        /// <summary>AYLIK GELİŞİM (karar; tasarım §9.4; Sim.Development): her ayın 1'inde, gün o tarihe ilerleyince — 1 Temmuz'da sezon geçişinden önce (biten sezonun dakikaları ve yaşıyla).
        /// Bütün oyunculara bir aylık adım uygulanır. Menajere mesaj gitmez: değişimler oyuncu sayfasındaki sayılarda ve DEVELOPMENT grafiğinde görünür (tasarım §11.6).</summary>
        private void MonthlyDevelopment()
        {
            var w = World; if (w.Draft == null || !w.Draft.Resolved || w.Calendar.Today.Day != 1) return;
            var res = Development.MonthlyStep(w);
            GameLog.Event(w.Calendar.Today, $"aylık gelişim: +{res.Up} iç puan ({res.Grew} oyuncu), −{res.Down} iç puan ({res.Declined} oyuncu); dalgalanan nitelik {res.Waved}");
        }

        /// <summary>EMEKLİLİK — 30 Haziran'da bırakacakların listesi (Sim.Retirement.Due): bırakacağını açıklamış olanlar. Transferi anlaşılmış ya da kiralığı süren oyuncu bu yaz
        /// bırakmaz: açıklaması düşer (yaşı son sezonunu geçtiğinden yeni sezonun başında yeniden açıklar). Listedekiler Retiring işaretlidir — sözleşme bitişleri onları atlar.</summary>
        private List<Player> RetireList(int year)
        {
            var w = World; var res = new List<Player>();
            foreach (var p in Retirement.Due(w))
            {
                if (w.Leaving(p) != null || w.LoanLive(p.Id) != null) { p.Retiring = false; continue; }
                p.Retiring = true; res.Add(p);
            }
            return res;
        }

        /// <summary>EMEKLİLİK — bırakma (karar; tasarım §2.9): listedeki her oyuncunun süren görüşmeleri, teklifleri ve ilgi kayıtları kapanır, kulübünün dizilişlerinden ve duran top
        /// listelerinden çıkar, dünyadan emekliler deposuna geçer (World.Retire); bütün kulüplerin scout, kısa liste ve bilgi kayıtlarından silinir. İnsan kulübüne kendi bırakanları,
        /// herkese basın mesajı (sayı ve en güçlü sekizi).</summary>
        private void RetirePlayers(List<Player> list, DateTime today)
        {
            var w = World;
            if (list.Count == 0) { GameLog.Line("Emeklilik: bırakan yok"); return; }
            var ids = new HashSet<int>(list.Select(p => p.Id));
            var from = new Dictionary<int, Club>(); var byClub = new Dictionary<int, List<Player>>();
            foreach (var p in list)
            {
                var club = p.ClubId.HasValue ? w.GetClub(p.ClubId.Value) : null;
                if (club != null) { from[p.Id] = club; if (!byClub.TryGetValue(club.Id, out var l)) byClub[club.Id] = l = new List<Player>(); l.Add(p); }
                foreach (var d in w.Deals.Where(d => d.PlayerId == p.Id && d.Active).ToList()) d.Status = DealStatus.Cancelled;
                foreach (var b in w.Bids.Where(b => b.PlayerId == p.Id && b.Open).ToList()) { b.Status = BidStatus.Lapsed; b.ClosedOn = today; }
                foreach (var b in w.LoanBids.Where(b => b.PlayerId == p.Id && b.Open).ToList()) { b.Status = BidStatus.Lapsed; b.ClosedOn = today; }
                w.Interests.RemoveAll(i => i.PlayerId == p.Id);
                if (club != null)
                {
                    foreach (var t in club.Tactics) if (t?.Lineup != null && t.Lineup.SlotOf(p.Id) != "-") { t.Lineup.Drop(p.Id); t.Lineup.RenumberBench(); }
                    foreach (var spl in club.SetPieceTakers) spl.Remove(p.Id);
                    if (!club.IsHuman && !club.PoolOnly && GameConfig.Current.AiMarketOn && club.PlayerIds.Contains(p.Id) && !AiClubs.Trades(w, club)) club.AiBuysLeft++;   // ligi oynanmayan kulüp: futbolu bırakanın yerine bir alım hakkı
                }
                p.ContractUntil = 0; p.Clauses = new List<ContractItem>(); p.TransferListed = false; p.AskingPrice = 0; p.LoanListed = false; p.OfferedOn = null; p.OfferPrice = 0; p.Number = 0;
                w.Retire(p);
            }
            foreach (var c in w.Clubs)
            {
                c.KnownPlayerIds.ExceptWith(ids); c.ScoutedPlayerIds.ExceptWith(ids); c.ShortlistIds.ExceptWith(ids); c.RefusedPlayerIds.ExceptWith(ids);
                foreach (int id in ids) { c.ScoutReports.Remove(id); c.ScoutViews.Remove(id); c.ScoutStamps.Remove(id); }
                c.ScoutAssignments.RemoveAll(a => ids.Contains(a.PlayerId));
            }
            GameLog.Line($"Emeklilik (30 Haziran {today.Year}): bırakan {list.Count} oyuncu — kulüplü {from.Count} ({byClub.Count} kulüpten), kulüpsüz {list.Count - from.Count}; yaş {list.Min(p => p.Age)}–{list.Max(p => p.Age)}, kaleci {list.Count(p => p.IsGoalkeeper)}; lig ve Championship kulüplerinden {from.Values.Count(c => c.InSuperLig || c.InChampionship)}");
            foreach (var p in list.Where(p => from.TryGetValue(p.Id, out var c) && (c.InSuperLig || c.InChampionship)).OrderByDescending(p => p.Ovr).ThenBy(p => p.Id))
                GameLog.Line($"  emekli: {p.Name} ({p.Position} {p.Ovr}, {p.Age}) — {from[p.Id].Name}");
            var best = list.OrderByDescending(p => p.Ovr).ThenBy(p => p.Id).Take(8).ToList();
            string press = $"**{list.Count} players** have retired from football.\n\n" + string.Join("\n", best.Select(p => $"**{p.Name}** ({p.Age})" + (from.TryGetValue(p.Id, out var c) ? $" — {c.Name}" : "")));
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue; var hc = w.GetHumanClub(s); if (hc == null) continue;
                if (byClub.TryGetValue(hc.Id, out var mine))
                    Post(s, InboxKind.Player, mine.Count == 1 ? $"{mine[0].Name} retires" : $"{mine.Count} players retire",
                        $"{(mine.Count == 1 ? "He has" : "They have")} played {(mine.Count == 1 ? "his" : "their")} last match and left the club:\n" + string.Join("\n", mine.OrderByDescending(p => p.Ovr).ThenBy(p => p.Id).Select(p => $"**{p.Name}** ({PositionFormat.Fm(p.Position, p.AltPositions)}, {p.Age})")));
                Post(s, InboxKind.Press, $"{list.Count} players retire", press);
            }
        }

        // Yeni kuşağın büyüklüğü yalnız yer açma sayısını belirler. Terfi değerlendirmesi bağımsızdır.
        private (int up, int released, int overAge) ReviewAcademy(Club club, int intake)
        {
            var w = World; var c = GameConfig.Current;
            if (club.IsHuman || club.YouthPlayerIds.Count == 0) return (0, 0, 0);
            var eligible = w.YouthOf(club).Where(p => !p.Retiring && w.Leaving(p) == null && w.LoanLive(p.Id) == null
                && !w.Bids.Any(b => b.PlayerId == p.Id && b.Open) && !w.LoanBids.Any(b => b.PlayerId == p.Id && b.Open)
                && !w.Deals.Any(d => d.PlayerId == p.Id && d.Active) && !w.AiMoves.Any(m => m.PlayerId == p.Id)).ToList();
            var up = AiClubs.AcademyPromotions(w, club, eligible);
            var outList = eligible.Except(up).OrderBy(p => p.Age > c.U21MaxAge ? 0 : 1)
                .ThenBy(p => AiClubs.ObservedPotential(w, club, p, p.Ovr)).ThenBy(p => p.Ovr)
                .ThenByDescending(p => p.Age).ThenBy(p => p.Id).Take(Math.Max(0, intake - up.Count)).ToList();
            // Havuz kulübü tam kadro tutmaz. Burada eski genel güç kıyasını koru.
            if (club.PoolOnly && outList.Count > 0)
            {
                var ovrs = w.PlayersOf(club).Select(p => p.Ovr).OrderByDescending(v => v).ToList();
                int keep = Math.Max(1, c.AiRenewKeepTop);
                foreach (var p in outList.OrderByDescending(x => x.Ovr).ThenBy(x => x.Id))
                {
                    if (ovrs.Count >= keep && p.Ovr <= ovrs[keep - 1]) break;
                    up.Add(p);
                    int at = ovrs.FindIndex(v => v < p.Ovr);
                    if (at < 0) ovrs.Add(p.Ovr); else ovrs.Insert(at, p.Ovr);
                }
                outList.RemoveAll(up.Contains);
            }
            foreach (var p in up)
            {
                w.MovePlayer(p, club);
                if (club.InSuperLig) GameLog.Line($"  {club.Name} U21 → A takım: {p.Name} ({p.Position}, {p.Age}, OVR {p.Ovr})");
            }
            foreach (var p in outList)
            {
                foreach (var t in club.Tactics)
                    if (t?.Lineup != null && t.Lineup.SlotOf(p.Id) != "-") { t.Lineup.Drop(p.Id); t.Lineup.RenumberBench(); }
                w.MovePlayer(p, null);
                p.ContractUntil = 0; p.TransferListed = false; p.AskingPrice = 0; p.LoanListed = false; p.OfferedOn = null; p.OfferPrice = 0; p.Number = 0;
            }
            return (up.Count, outList.Count, up.Concat(outList).Count(p => p.Age > c.U21MaxAge));
        }

        private (int up, int released, int overAge) ReviewAcademies(Dictionary<int, List<Player>> joined)
        {
            int promoted = 0, released = 0, overAge = 0;
            foreach (var club in World.Clubs)
            {
                if (club.IsHuman || club.YouthPlayerIds.Count == 0) continue;
                int intake = joined.TryGetValue(club.Id, out var incoming) ? incoming.Count : 0;
                if (club.PoolOnly && intake == 0) continue;
                var result = ReviewAcademy(club, intake);
                promoted += result.up; released += result.released; overAge += result.overAge;
            }
            return (promoted, released, overAge);
        }

        /// <summary>YILLIK GENÇ GİRİŞİ (karar; tasarım §8 "Yıllık genç girişi"; World.Academy — FM27_U18.dat). Sezon geçişinde o yılın U18 kuşağı listeden alınır:
        /// (1) İNSAN KULÜPLERİ — her birine U18ClassSize toplamı kadar (8) genç, eşit dağıtım (YouthAcademy.DistributeIntake). Havuz: kulübü hiçbir yarışmada oynamayan ya da dünyada
        ///     olmayan gençler; seviye ölçüsü o yıl ligin yapay zekâ kulüplerine giren gençlerdir.
        /// (2) YAPAY ZEKÂ KULÜPLERİ — kalan gençlerden kulübü dünyada olan kendi kulübünün U21 kadrosuna girer (gençlik sözleşmesiyle); kulübü dünyada olmayan oyuna girmez.
        ///     Havuz kulübüne (Club.PoolOnly) yalnız havuz süzgecini geçen genç girer (Club.PoolQuality — genç yetenek); ötekiler oyuna girmez.
        /// (3) Yapay zekâ kulüplerinde önce A takımda oynayabilecek gençleri belirle. Yeni giriş sayısından
        ///     terfileri düş, kalan yerleri yaş sınırı ve gözlenen potansiyele göre aç. Havuz kulüpleri özel durumdur.
        /// İnsan kulübünün U21'ine dokunulmaz. Listenin kuşağı girerken kalıbı saklanır; listede o yılın kuşağı yoksa kuşak kalıptan üretilir (WorldGen.YouthGen — "Üretilmiş gençler").
        /// Giren her gence gösterilen potansiyel aralığı atanır. Listesi ve kalıbı olmayan kayıtta giriş olmaz.</summary>
        private void YouthIntake()
        {
            var w = World; var c = GameConfig.Current; int year = w.SeasonYear;
            var cohort = w.TakeAcademy(year); bool generated = false;
            if (cohort.Count > 0) YouthGen.Capture(w, cohort, year);   // listenin kuşağı: girişteki hâli kalıp olarak saklanır (üretilmiş gençlerin kaynağı)
            else { cohort = YouthGen.Generate(w, year, w.Settings.Seed); generated = true; }   // liste bitti: kuşak kalıptan üretilir
            if (cohort.Count == 0) { ReviewAcademies(new Dictionary<int, List<Player>>()); GameLog.Line($"Genç girişi {year}: U18 listesinde bu yılın kuşağı yok, kalıp da yok"); return; }
            foreach (var p in cohort) Rating.PotentialGenerator.AssignUncertainty(p, w.Settings.Seed);   // gösterilen potansiyel aralığı girişteki CA ve yaşla atanır
            GameLog.Sub(generated ? $"Genç girişi {year} — kalıptan üretilen kuşak {cohort.Count} genç ({YouthGen.TemplateYearFor(w, year)} kuşağının kalıbı)"
                                  : $"Genç girişi {year} — U18 kuşağı {cohort.Count} genç (listede kalan {w.AcademyCount})");
            var entrants = EuroDraw.Entrants(w);
            Club ClubOf(Player p) => p.ClubId.HasValue ? w.GetClub(p.ClubId.Value) : null;

            // 1) İnsan kulüpleri: eşit dağıtım
            var seats = new List<int>(); var humans = new List<Club>();
            for (int s = 0; s < World.HumanSeats; s++) { var hc = SeatOccupied[s] ? w.GetHumanClub(s) : null; if (hc != null) { seats.Add(s); humans.Add(hc); } }
            var pool = cohort.Where(p => { var cl = ClubOf(p); return cl == null || (!cl.IsHuman && !entrants.Contains(cl.Id)); }).ToList();
            var reference = cohort.Where(p => { var cl = ClubOf(p); return cl != null && cl.InSuperLig && !cl.IsHuman; }).ToList();
            var dist = YouthAcademy.DistributeIntake(w, humans, pool, reference, year, w.Settings.Seed);
            var given = new HashSet<int>(dist.Values.SelectMany(r => r.Players).Select(p => p.Id));

            // 2) Yapay zekâ kulüpleri: kendi gençleri
            var joined = new Dictionary<int, List<Player>>(); int dropped = 0;
            foreach (var p in cohort)
            {
                if (given.Contains(p.Id)) continue;
                var cl = ClubOf(p);
                if (cl == null || cl.IsHuman) { dropped++; continue; }
                if (cl.PoolOnly && !Club.PoolQuality(p.Ovr, p.Potential ?? p.Ovr, p.Age)) { dropped++; continue; }   // havuz kulübü: yalnız kaliteli genç oyuna girer
                w.AddPlayer(p); w.MoveToYouth(p, cl); YouthAcademy.YouthContract(w, p);
                if (!joined.TryGetValue(cl.Id, out var l)) joined[cl.Id] = l = new List<Player>();
                l.Add(p);
            }

            var (promoted, released, overAge) = ReviewAcademies(joined);
            var ai = joined.Values.SelectMany(l => l).ToList();
            GameLog.Line($"Genç girişi {year}: insan kulüplerine {given.Count} ({humans.Count} kulüp), yapay zekâ kulüplerine {ai.Count} ({joined.Count} kulüp" + (ai.Count > 0 ? $"; yaş ort {ai.Average(p => (double)p.Age):0.0}, OVR ort {ai.Average(p => (double)p.Ovr):0.0}" : "") + $"), kulübü dünyada olmadığı için oyuna girmeyen {dropped}; U21'den ayrılan {promoted + released} (yaşı {c.U21MaxAge}'i geçen {overAge}; A takıma {promoted}, serbest {released})");
            foreach (var club in w.SuperLigClubs.Where(x => !x.IsHuman).OrderBy(x => x.Id))
                if (joined.TryGetValue(club.Id, out var l)) GameLog.Line($"  {club.Name}: {l.Count} genç — {string.Join(", ", l.OrderByDescending(p => p.PotentialStars).ThenByDescending(p => p.Ovr).ThenBy(p => p.Id).Take(6).Select(p => $"{p.Name} ({p.Position} {p.Ovr}, {p.Age}, PA {p.PotentialStars:0.#}★)"))}; U21 {club.YouthPlayerIds.Count}");

            for (int i = 0; i < seats.Count; i++)
            {
                var mine = dist[humans[i].Id].Players; if (mine.Count == 0) continue;
                var top = mine.OrderByDescending(p => p.PotentialStars).ThenByDescending(p => p.Ovr).ThenBy(p => p.Id).Take(3).ToList();
                Post(seats[i], InboxKind.Scout, $"Youth intake — {mine.Count} youngsters",
                    $"**{mine.Count} players** aged {mine.Min(p => p.Age)}–{mine.Max(p => p.Age)} have joined your U21 squad from the academy.\n\n" +
                    $"Brightest prospects: **{string.Join(", ", top.Select(p => $"{p.Name} ({PositionFormat.Fm(p.Position, System.Array.Empty<Position>())}, {p.Age})"))}**. See Squad › U21.");
            }
        }

        /// <summary>Sezon başında (ilk sezonda draft kapanışında) menajere: kendi oyuncularından bırakacağını açıklayanlar.</summary>
        private void PostRetiringNotice(int seat, Club club, List<Player> mine)
        {
            if (mine == null || mine.Count == 0) return;
            GameLog.Line($"Emeklilik açıklaması ({club.Name}): {string.Join(", ", mine.Select(p => $"{p.Name} ({p.Position} {p.Ovr}, {p.Age})"))}");
            Post(seat, InboxKind.Player, mine.Count == 1 ? $"{mine[0].Name} to retire" : $"{mine.Count} players to retire",
                $"{(mine.Count == 1 ? "He" : "They")} will retire at the **end of the season**:\n" + string.Join("\n", mine.OrderByDescending(p => p.Ovr).ThenBy(p => p.Id).Select(p => $"**{p.Name}** ({PositionFormat.Fm(p.Position, p.AltPositions)}, {p.Age})")));
        }

        private void SeasonRollover()
        {
            var w = World; var today = w.Calendar.Today.Date; int oldSeason = w.Calendar.Season;
            string N(int id) => w.GetClub(id)?.Name;
            int unplayed = w.AllMatches().Count(m => !m.Played);
            GameLog.Section($"SEZON GEÇİŞİ — sezon {oldSeason} → {oldSeason + 1} ({today:dd.MM.yyyy})");
            if (unplayed > 0) GameLog.Line($"UYARI: biten sezondan oynanmamış {unplayed} maç kaldı — fikstürle birlikte silinir");

            // Arşiv için: oyuncuların sezonun son günündeki kulüpleri — sözleşmesi biten oyuncu aşağıda kulüpsüz kalır, arşivde oynadığı kulüple durur
            var seasonClubs = w.Players.Where(p => p.ClubId.HasValue).ToDictionary(p => p.Id, p => p.ClubId.Value);

            // 0) Emeklilik (karar; Sim.Retirement): bu yaz bırakacaklar belirlenir — açıklamış olanlar ve kurası çıkan kulüpsüzler; arşivden sonra dünyadan çıkarlar (1c)
            var retiring = RetireList(today.Year);
            // 0b) 30 Haziran'da biten sözleşmeler (yapay zekâ ve insan kulüpleri): yaş artmadan ve kulüpler lig değiştirmeden; bırakacak oyuncu atlanır
            AiContractsExpire(today.Year);
            HumanContractsExpire(today.Year);
            HumanStaffContractsExpire(today.Year);   // teknik ekip: yenilenmeyen sözleşmeler

            // 1) Biten sezonun sonuçları: kulüpler lig değiştirmeden ve fikstür silinmeden okunur
            var leagueOrder = Promotion.LeagueOrder(w);
            int? cupWinner = w.FaCup?.WinnerId;
            var down = Promotion.RelegatedIds(w); var up = Promotion.PromotedIds(w);
            int n = Math.Min(down.Count, up.Count);   // düşen kadar çıkan: play-off bitmediyse iki kulüp
            down = down.Skip(down.Count - n).ToList(); up = up.Take(n).ToList();
            string champion = leagueOrder.Count > 0 ? N(leagueOrder[0]) : null;
            // Arka plan ligleri ve Championship ↔ League One (tasarım §2.11): son tablolar ve yer değiştirecek kulüpler; Premier League'e çıkan kulüp Championship'ten düşmez
            var moves = LeagueMoves.Compute(w, up);

            // 1b) Arşiv (tasarım §2.10): biten sezonun kulüpleri, sıraları, fikstürleri, kupaları ve oyuncu istatistikleri — kulüpler lig değiştirmeden, sayaçlar sıfırlanmadan ve yeni fikstürler kurulmadan
            var archive = SeasonArchive.Capture(w, down, up, seasonClubs, moves);
            w.History.Add(archive);
            w.SeasonPreview = null;   // biten sezonun önizlemesi arşive geçti (Capture); yenisi ilk lig maçından önce yayımlanır
            GameLog.Line($"Arşiv: sezon {archive.Season} ({archive.Label}) — {archive.AllMatches().Count()} maç ({archive.AllMatches().Count(m => m.Summary != null)} özetli), {archive.Players.Count} oyuncunun istatistiği, {archive.Leagues.Count} arka plan liginin son tablosu");

            // 1c) Emeklilik: bırakanlar dünyadan çıkar (istatistikleri arşive girdi; numaralarıyla bulunurlar)
            RetirePlayers(retiring, today);

            // 2) Lig değişimi
            // Kulübün ligi (Club.LeagueKey / LeagueName) oynadığı ligi gösterir: düşen ve çıkan kulüpte de değişir
            foreach (int id in down) { var c = w.GetClub(id); c.InSuperLig = false; w.SuperLigClubIds.Remove(id); c.InChampionship = true; if (!w.ChampionshipClubIds.Contains(id)) w.ChampionshipClubIds.Add(id); c.LeagueKey = moves.ChampionshipKey; c.LeagueName = LeagueMoves.Name(moves.ChampionshipKey); }
            foreach (int id in up) { var c = w.GetClub(id); c.InChampionship = false; w.ChampionshipClubIds.Remove(id); c.InSuperLig = true; if (!w.SuperLigClubIds.Contains(id)) w.SuperLigClubIds.Add(id); c.LeagueKey = w.Settings.LeagueKey; c.LeagueName = w.Settings.LeagueName; }
            GameLog.Line($"Şampiyon {champion ?? "—"}; düşen {(down.Count == 0 ? "—" : string.Join(", ", down.Select(N)))}; çıkan {(up.Count == 0 ? "—" : string.Join(", ", up.Select(N)))}; lig {w.SuperLigClubIds.Count} kulüp, Championship {w.ChampionshipClubIds.Count}");
            // 2b) Arka plan ligleri ve Championship ↔ League One: şampiyonlar günlüğe, kulüpler yeni liglerine
            foreach (var ls in archive.Leagues) GameLog.Line($"{ls.Key}: şampiyon {(ls.ChampionId.HasValue ? N(ls.ChampionId.Value) : "—")}{(ls.PromotedIds.Count > 0 ? "; çıkan " + string.Join(", ", ls.PromotedIds.Select(N)) : "")}{(ls.RelegatedIds.Count > 0 ? "; düşen " + string.Join(", ", ls.RelegatedIds.Select(N)) : "")}");
            if (archive.ChampionshipRelegatedIds.Count > 0) GameLog.Line($"Championship'ten düşen {string.Join(", ", archive.ChampionshipRelegatedIds.Select(N))}");
            LeagueMoves.Apply(w, moves);
            GameLog.Line($"Arka plan ligleri: {moves.Moves.Count(m => m.Up)} kulüp çıktı, {moves.Moves.Count(m => !m.Up)} kulüp düştü; Championship {w.ChampionshipClubIds.Count} kulüp");

            // 3) Sezon sayacı, yaş (yalnız yaş: nitelikler değişmez), sezon sayaçları
            w.Calendar.Season = oldSeason + 1;
            foreach (var p in w.Players)
            {
                p.Age++;
                p.CompStats.Clear(); p.Apps = 0; p.SubApps = 0; p.Goals = 0; p.Assists = 0;
                for (int g = 0; g < p.GroupYellows.Length; g++) p.GroupYellows[g] = 0;   // sarı kart sayaçları sıfırlanır; verilmiş cezalar (Bans) yeni sezona taşınır
            }
            foreach (var st in w.Staff) st.Age++;
            foreach (var p in w.AcademyPlayers) p.Age++;   // U18 listesinin sırası gelmemiş gençleri de büyür
            var announced = Retirement.Announce(w);   // 34'üne girenler son sezonlarının yaşını çeker; yeni sezonun sonunda bırakacaklar açıklar (yaşlar arttıktan sonra)
            GameLog.Line($"Emeklilik açıklamaları (sezon sonunda bırakacak): {announced.Count} oyuncu" + (announced.Count > 0 ? $" — yaş {announced.Min(p => p.Age)}–{announced.Max(p => p.Age)}, kaleci {announced.Count(p => p.IsGoalkeeper)}" : ""));
            { var (vu, vd) = Development.Revalue(w); GameLog.Line($"Yaz değerlemesi: değeri artan {vu}, düşen {vd} oyuncu"); }   // piyasa değeri: yeni OVR ve yeni yaşla (tasarım §9 "Gelişim ve yaşlanma")
            foreach (var c in w.Clubs) c.RefusedPlayerIds.Clear();   // "bu sezon bir daha görüşmez" yeni sezonda kalkar
            w.MatchCommands.Clear(); w.Friendlies.Clear(); w.ChampionshipPlayoff = null;

            // 4) Fikstürler ve takvim
            var rng = new Random(unchecked(w.Settings.Seed * 7919 + w.Calendar.Season * 104729 + 31));
            var first = Fixture.NextFirstMatchDay(w.Settings.FirstMatchDay, w.SeasonStartDate.AddYears(-1), w.SeasonStartDate);   // lig pazar oynanır: sezon başından geçen sezonla aynı sayıda hafta sonrasına en yakın pazar (yıldan yıla kaymaz)
            w.Settings.FirstMatchDay = first;
            var humanIds = new HashSet<int>(w.Clubs.Where(c => c.IsHuman).Select(c => c.Id));
            var fixtureLog = new List<string>();
            w.Fixture = Fixture.Generate(w.SuperLigClubIds, rng, first, humanIds, w.Settings.NoHumanClashRounds, fixtureLog);
            foreach (var l in fixtureLog) GameLog.Line(l);
            var lastLeague = w.Fixture.Matches.Max(m => m.Date);
            w.ChampionshipFixture = null;
            if (w.ChampionshipClubIds.Count >= 4)
            {   // Championship: cumartesileri (lig pazarının bir gün öncesi) ve yetmeyince eşit aralıklı, yerli kupa günlerine komşu olmayan salı günleri — kuruluştaki kuralın aynısı (WorldBuilder; Fixture.ChampionshipDates)
                int cRounds = 2 * (w.ChampionshipClubIds.Count - 1);
                var cDates = Fixture.ChampionshipDates(first, lastLeague, cRounds, Fixture.DomesticCupDays(w.SeasonYear));
                w.ChampionshipFixture = Fixture.Generate(w.ChampionshipClubIds, rng, cDates, CompetitionKind.Championship);
            }
            int year = w.SeasonYear;
            var ev = w.Calendar.Events; ev.Clear();   // biten sezonun olayları kalkar; pencere durumu yeni olaylardan okunur (yaz penceresi bugün açılır)
            ev.Add(new CalendarEvent { Date = today, Type = CalendarEventType.SeasonStart, Text = "Season start" });
            ev.Add(new CalendarEvent { Date = today, Type = CalendarEventType.TransferWindowOpen, Text = "Summer transfer window opens" });
            ev.Add(new CalendarEvent { Date = new DateTime(year, 9, 1), Type = CalendarEventType.TransferWindowClose, Text = "Summer transfer window closes" });
            ev.Add(new CalendarEvent { Date = new DateTime(year + 1, 1, 1), Type = CalendarEventType.TransferWindowOpen, Text = "Winter transfer window opens" });
            ev.Add(new CalendarEvent { Date = new DateTime(year + 1, 2, 1), Type = CalendarEventType.TransferWindowClose, Text = "Winter transfer window closes" });
            foreach (var r in Enumerable.Range(1, w.Fixture.RoundCount)) ev.Add(new CalendarEvent { Date = w.Fixture.Round(r).First().Date, Type = CalendarEventType.MatchDay, Round = r, Text = $"Matchday {r}" });
            ev.Sort((a, b) => a.Date.CompareTo(b.Date));
            GameLog.Line($"Fikstür: lig {w.Fixture.RoundCount} tur ({first:dd.MM.yyyy} → {lastLeague:dd.MM.yyyy}); Championship {w.ChampionshipFixture?.RoundCount ?? 0} tur; yaz penceresi {today:dd.MM} – {new DateTime(year, 9, 1):dd.MM}, kış 01.01 – 01.02");

            // 5) Kupalar: Avrupa (lig sırası + FA Cup şampiyonu), FA Cup, Carabao Cup ve Community Shield; haberler sırayla sonraki günlere düşer (kuruluştaki gibi: +1 gün lig fikstürü, +2 FA Cup, +3 Avrupa, +4 Carabao Cup ve Community Shield)
            EuroDraw.RunSeason(w, leagueOrder, cupWinner, (seat, title, body, key) => PostOn(seat, today.AddDays(3), InboxKind.Board, title, body, key), w.Settings.Seed);
            EuroDraw.RunFaCup(w, (seat, title, body, key) => PostOn(seat, today.AddDays(2), InboxKind.Board, title, body, key), w.Settings.Seed);
            EuroDraw.RunLeagueCup(w, down, (seat, title, body, key) => PostOn(seat, today.AddDays(4), InboxKind.Board, title, body, key), w.Settings.Seed);   // Carabao Cup: düşenlerden ligi en iyi bitirenler 2. turda (kayıtlı oyunda kupa ilk burada kurulur)
            EuroDraw.RunCommunityShield(w, leagueOrder, cupWinner, (seat, title, body, key) => PostOn(seat, today.AddDays(4), InboxKind.Board, title, body, key));   // lig şampiyonu – FA Cup şampiyonu (ya da ligin ikincisi)
            YouthIntake();   // yıllık genç girişi (U18 listesi): yeni sezonun yarışma kulüpleri belli olduktan sonra, ligler yeniden kurulmadan önce
            {   // Kaleci tabanı (karar: kalecisiz takım olmaz): sözleşmesi biten kalecisi giden arka plan ligi kulübüne kaleci gelir — kulüp elenmez, ligin kulüp sayısı korunur
                var donorK = SquadSources(out var takenK); var kfMissing = new List<string>();
                var rngK = new Random(unchecked(w.Settings.Seed * 29 + w.Calendar.DayIndex * 131 + 19));
                foreach (var (kc, kp) in SquadFiller.KeeperFloor(w, takenK, rngK, donorK, number: false, kfMissing)) GameLog.Line($"Kaleci tabanı ({kc.Name}): {kp.Name} ({kp.Position} {kp.Ovr}, {kp.Age})");
                foreach (var l in kfMissing) GameLog.Line($"Kaleci tabanı: {l}");
            }
            LeagueBuilder.NewSeason(w);   // arka plan ligleri: aynı ligler, kulüpler çıkma ve düşmeden sonraki hâliyle (Sim.LeagueMoves), günler yeni kupa kulüplerine göre, yeni fikstür (tasarım §2.11)
            // Sezon sonu günü: son lig haftasından iki hafta sonra; bir final daha geç düşüyorsa (tarihler haftanın gününe çekilir) onun ertesi günü — sezon bütün finaller oynanınca kapanır
            var seasonEnd = lastLeague.Date.AddDays(14);
            foreach (var e in w.EuroCompetitions) if (e.Dates.Final.Date >= seasonEnd) seasonEnd = e.Dates.Final.Date.AddDays(1);
            if (w.FaCup != null && w.FaCup.Dates[w.FaCup.Dates.Length - 1].Date >= seasonEnd) seasonEnd = w.FaCup.Dates[w.FaCup.Dates.Length - 1].Date.AddDays(1);
            if (w.LeagueCup != null && w.LeagueCup.Dates[w.LeagueCup.Dates.Length - 1].Date >= seasonEnd) seasonEnd = w.LeagueCup.Dates[w.LeagueCup.Dates.Length - 1].Date.AddDays(1);
            if (w.ChampionshipFixture != null) { var pf = ChampionshipPlayoff.DefaultDates(w.ChampionshipFixture.Matches.Max(m => m.Date))[2]; if (pf >= seasonEnd) seasonEnd = pf.AddDays(1); }
            ev.Add(new CalendarEvent { Date = seasonEnd, Type = CalendarEventType.SeasonEnd, Text = "Season end" });
            ev.Sort((a, b) => a.Date.CompareTo(b.Date));
            GameLog.Line($"Sezon sonu günü {seasonEnd:dd.MM.yyyy}");

            // 6) Kulüpler: lige çıkanların forma numaraları, stil ölçüsü (ligin kulüpleri değişti)
            foreach (var c in w.SuperLigClubs) SquadNumbers.Assign(w, c);
            AiTactics.RefreshLeagueReference(w);
            foreach (var c in w.Clubs.Where(x => x.IsHuman)) Registration.Prune(c);

            // 7) Menajerlere: yeni sezon mesajı, fikstür haberi, sezon öncesi hazırlık maçı sorusu, kombine satışı, haftalık antrenman takvimi
            string Names(IEnumerable<int> ids) { var l = ids.Select(N).ToList(); return l.Count == 0 ? "" : l.Count == 1 ? $"**{l[0]}**" : $"**{string.Join("**, **", l.Take(l.Count - 1))}** and **{l[l.Count - 1]}**"; }
            string label = $"{year}/{(year + 1) % 100:00}";
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue; var hc = w.GetHumanClub(s); if (hc == null) continue;
                var euro = w.EuroCompetitions.FirstOrDefault(e => e.Has(hc.Id));
                string body = $"The players are back from their holidays and the **{label}** season is under way. The first league match is on **{first:d MMMM}**."
                    + (up.Count > 0 ? $"\n\nPromoted to the {CompetitionLabel(CompetitionKind.SuperLig)}: {Names(up)}.\nRelegated: {Names(down)}." : "")
                    + (w.ChampionsLeague != null && w.EuropaLeague != null ? $"\n\n{w.ChampionsLeague.Name}: {string.Join(", ", leagueOrder.Where(id => w.ChampionsLeague.Has(id)).Select(N))}.\n{w.EuropaLeague.Name}: {string.Join(", ", w.EuropaLeague.ClubIds.Where(id => w.GetClub(id)?.Country == w.Settings.LeagueCountry).Select(N))}." : "")
                    + (euro != null ? $"\n\n**{hc.Name}** play in the **{euro.Name}**." : "")
                    + $"\n\nThe summer transfer window is open until **{new DateTime(year, 9, 1).AddDays(-1):d MMMM}**.";
                Post(s, InboxKind.Board, $"The {label} season begins", body, ClubCardPrefix + hc.Id);
                PostRetiringNotice(s, hc, announced.Where(p => p.ClubId == hc.Id).ToList());
                PostFixturesNews(s, today.AddDays(1));
            }
            EnsurePreSeasonQuestion();
            OpenSeasonTicketSales();
            AskTrainingWeeks();
            GameLog.Event(today, $"sezon geçişi tamam: sezon {w.Calendar.Season} ({label}); şampiyon {champion ?? "—"}; düşen {string.Join(", ", down.Select(N))}; çıkan {string.Join(", ", up.Select(N))}; ilk lig maçı {first:dd.MM.yyyy}");
        }
    }
}
