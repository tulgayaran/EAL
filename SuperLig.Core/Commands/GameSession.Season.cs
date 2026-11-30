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
    /// kulüpler lig değiştirir (Sim.Promotion), sezon sayacı artar, herkes bir yaş büyür, sezon sayaçları sıfırlanır, lig ve Championship fikstürleri, takvim (yaz ve kış pencereleri, maç günleri,
    /// sezon sonu), Avrupa kupaları ve FA Cup kurulur, menajerlere yeni sezonun mesajları gider. WorldSettings.SeasonStart ilk sezonun başı olarak kalır (gün indeksinin sıfırı); süren sezonun başı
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

        /// <summary>SÖZLEŞME HATIRLATMALARI (karar; tasarım §9): ön sözleşme döneminin açıldığı gün (sözleşme bitiminden PreContractMonths ay önce — 6 ay: 1 Ocak) ve 1 Haziran'da her menajere
        /// sözleşmesi bu yaz biten kendi oyuncularının listesi (A takımı ve U21; yenilenmezse 30 Haziran'da serbest kalırlar). Dönemin açıldığı gün ayrıca ön sözleşmeye açık oyuncuların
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

        private void SeasonRollover()
        {
            var w = World; var today = w.Calendar.Today.Date; int oldSeason = w.Calendar.Season;
            string N(int id) => w.GetClub(id)?.Name;
            int unplayed = w.AllMatches().Count(m => !m.Played);
            GameLog.Section($"SEZON GEÇİŞİ — sezon {oldSeason} → {oldSeason + 1} ({today:dd.MM.yyyy})");
            if (unplayed > 0) GameLog.Line($"UYARI: biten sezondan oynanmamış {unplayed} maç kaldı — fikstürle birlikte silinir");

            // Arşiv için: oyuncuların sezonun son günündeki kulüpleri — sözleşmesi biten oyuncu aşağıda kulüpsüz kalır, arşivde oynadığı kulüple durur
            var seasonClubs = w.Players.Where(p => p.ClubId.HasValue).ToDictionary(p => p.Id, p => p.ClubId.Value);

            // 0) 30 Haziran'da biten sözleşmeler (yapay zekâ ve insan kulüpleri): yaş artmadan ve kulüpler lig değiştirmeden
            AiContractsExpire(today.Year);
            HumanContractsExpire(today.Year);

            // 1) Biten sezonun sonuçları: kulüpler lig değiştirmeden ve fikstür silinmeden okunur
            var leagueOrder = Promotion.LeagueOrder(w);
            int? cupWinner = w.FaCup?.WinnerId;
            var down = Promotion.RelegatedIds(w); var up = Promotion.PromotedIds(w);
            int n = Math.Min(down.Count, up.Count);   // düşen kadar çıkan: play-off bitmediyse iki kulüp
            down = down.Skip(down.Count - n).ToList(); up = up.Take(n).ToList();
            string champion = leagueOrder.Count > 0 ? N(leagueOrder[0]) : null;

            // 1b) Arşiv (tasarım §2.10): biten sezonun kulüpleri, sıraları, fikstürleri, kupaları ve oyuncu istatistikleri — kulüpler lig değiştirmeden, sayaçlar sıfırlanmadan ve yeni fikstürler kurulmadan
            var archive = SeasonArchive.Capture(w, down, up, seasonClubs);
            w.History.Add(archive);
            GameLog.Line($"Arşiv: sezon {archive.Season} ({archive.Label}) — {archive.AllMatches().Count()} maç ({archive.AllMatches().Count(m => m.Summary != null)} özetli), {archive.Players.Count} oyuncunun istatistiği");

            // 2) Lig değişimi
            foreach (int id in down) { var c = w.GetClub(id); c.InSuperLig = false; w.SuperLigClubIds.Remove(id); c.InChampionship = true; if (!w.ChampionshipClubIds.Contains(id)) w.ChampionshipClubIds.Add(id); }
            foreach (int id in up) { var c = w.GetClub(id); c.InChampionship = false; w.ChampionshipClubIds.Remove(id); c.InSuperLig = true; if (!w.SuperLigClubIds.Contains(id)) w.SuperLigClubIds.Add(id); }
            GameLog.Line($"Şampiyon {champion ?? "—"}; düşen {(down.Count == 0 ? "—" : string.Join(", ", down.Select(N)))}; çıkan {(up.Count == 0 ? "—" : string.Join(", ", up.Select(N)))}; lig {w.SuperLigClubIds.Count} kulüp, Championship {w.ChampionshipClubIds.Count}");

            // 3) Sezon sayacı, yaş (yalnız yaş: nitelikler değişmez), sezon sayaçları
            w.Calendar.Season = oldSeason + 1;
            foreach (var p in w.Players)
            {
                p.Age++;
                p.CompStats.Clear(); p.Apps = 0; p.SubApps = 0; p.Goals = 0; p.Assists = 0;
                for (int g = 0; g < p.GroupYellows.Length; g++) p.GroupYellows[g] = 0;   // sarı kart sayaçları sıfırlanır; verilmiş cezalar (Bans) yeni sezona taşınır
            }
            foreach (var st in w.Staff) st.Age++;
            { var (vu, vd) = Development.Revalue(w); GameLog.Line($"Yaz değerlemesi: değeri artan {vu}, düşen {vd} oyuncu"); }   // piyasa değeri: yeni OVR ve yeni yaşla (tasarım §9 "Gelişim ve yaşlanma")
            foreach (var c in w.Clubs) c.RefusedPlayerIds.Clear();   // "bu sezon bir daha görüşmez" yeni sezonda kalkar
            w.MatchCommands.Clear(); w.Friendlies.Clear(); w.ChampionshipPlayoff = null;

            // 4) Fikstürler ve takvim
            var rng = new Random(unchecked(w.Settings.Seed * 7919 + w.Calendar.Season * 104729 + 31));
            var first = w.Settings.FirstMatchDay.Date.AddYears(1); while (first.DayOfWeek != DayOfWeek.Sunday) first = first.AddDays(-1);   // lig pazar oynanır: geçen sezonun ilk maç gününün yıl dönümünden önceki pazar
            w.Settings.FirstMatchDay = first;
            var humanIds = new HashSet<int>(w.Clubs.Where(c => c.IsHuman).Select(c => c.Id));
            var fixtureLog = new List<string>();
            w.Fixture = Fixture.Generate(w.SuperLigClubIds, rng, first, humanIds, w.Settings.NoHumanClashRounds, fixtureLog);
            foreach (var l in fixtureLog) GameLog.Line(l);
            var lastLeague = w.Fixture.Matches.Max(m => m.Date);
            w.ChampionshipFixture = null;
            if (w.ChampionshipClubIds.Count >= 4)
            {   // Championship: cumartesileri (lig pazarının bir gün öncesi) ve yetmeyince eşit aralıklı salı günleri — kuruluştaki kuralın aynısı (WorldBuilder)
                int cRounds = 2 * (w.ChampionshipClubIds.Count - 1);
                var sats = new List<DateTime>();
                for (var d = first.AddDays(-1); d <= lastLeague; d = d.AddDays(7)) sats.Add(d);
                var cDates = new List<DateTime>(sats);
                int extra = cRounds - sats.Count;
                if (extra > 0) { double step = sats.Count / (double)(extra + 1); for (int i = 1; i <= extra; i++) cDates.Add(sats[Math.Min(sats.Count - 1, (int)Math.Round(i * step))].AddDays(3)); }
                cDates.Sort();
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

            // 5) Kupalar: Avrupa (lig sırası + FA Cup şampiyonu) ve FA Cup; haberler sırayla sonraki günlere düşer (kuruluştaki gibi: +1 gün lig fikstürü, +2 FA Cup, +3 Avrupa)
            EuroDraw.RunSeason(w, leagueOrder, cupWinner, (seat, title, body, key) => PostOn(seat, today.AddDays(3), InboxKind.Board, title, body, key), w.Settings.Seed);
            EuroDraw.RunFaCup(w, (seat, title, body, key) => PostOn(seat, today.AddDays(2), InboxKind.Board, title, body, key), w.Settings.Seed);
            // Sezon sonu günü: son lig haftasından iki hafta sonra; bir final daha geç düşüyorsa (tarihler haftanın gününe çekilir) onun ertesi günü — sezon bütün finaller oynanınca kapanır
            var seasonEnd = lastLeague.Date.AddDays(14);
            foreach (var e in w.EuroCompetitions) if (e.Dates.Final.Date >= seasonEnd) seasonEnd = e.Dates.Final.Date.AddDays(1);
            if (w.FaCup != null && w.FaCup.Dates[w.FaCup.Dates.Length - 1].Date >= seasonEnd) seasonEnd = w.FaCup.Dates[w.FaCup.Dates.Length - 1].Date.AddDays(1);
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
                PostFixturesNews(s, today.AddDays(1));
            }
            EnsurePreSeasonQuestion();
            OpenSeasonTicketSales();
            AskTrainingWeeks();
            GameLog.Event(today, $"sezon geçişi tamam: sezon {w.Calendar.Season} ({label}); şampiyon {champion ?? "—"}; düşen {string.Join(", ", down.Select(N))}; çıkan {string.Join(", ", up.Select(N))}; ilk lig maçı {first:dd.MM.yyyy}");
        }
    }
}
