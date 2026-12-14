using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;

namespace SuperLig.Core.Commands
{
    /// <summary>
    /// SCOUT İŞLERİ (karar; tasarım §5.4 "Scout işleri"; kurallar Sim.ScoutJobs): komut (ScoutJobCommand), işin bitirilmesi (EndScoutJob), günlük adım (ScoutJobsDaily — oyun başı ataması,
    /// ayrılan scoutun işi, talimatlı aramanın haftaları ve sonu) ve aramanın sonucunun teslimi (DeliverSearch). Rakip analizindeki scout rakip raporunu hazırlar: rapor maç günü
    /// mesajıyla gelir (InboxMessage.OppositionReport), günlük işi yoktur.
    /// </summary>
    public sealed partial class GameSession
    {
        /// <summary>Scoutun işinin yazısı (ret ve uyarı metinleri): "is watching Kane", "is on a search (…)", "is preparing your opposition reports".</summary>
        public string ScoutJobText(Club club, Staff scout)
        {
            switch (ScoutJobs.KindOf(club, scout.Id))
            {
                case ScoutJobKind.Player: { var a = ScoutJobs.PlayerJobOf(club, scout.Id); var p = a != null ? World.GetPlayer(a.PlayerId) : null; return $"is watching {(p != null ? Surname(p.Name) : "a player")}"; }
                case ScoutJobKind.Search: { var s = ScoutJobs.SearchOf(club, scout.Id); return $"is on a search ({(s != null ? ScoutJobs.Describe(World, s) : "")})"; }
                case ScoutJobKind.Opposition: return "is preparing your opposition reports";
                default: return "is on general scouting";
            }
        }

        private CommandResult ScoutJob(int seat, ScoutJobCommand cmd)
        {
            var club = World.GetHumanClub(seat); var c = GameConfig.Current;
            if (club == null) return CommandResult.Fail("no club");
            if (World.Draft != null && World.Draft.Active) return CommandResult.Fail("Scouting assignments open once the draft is over");
            var scout = StaffEffects.Scouts(World, club).FirstOrDefault(x => x.Id == cmd.ScoutId);
            if (scout == null) return CommandResult.Fail("That scout is not on your staff");
            var kind = ScoutJobs.KindOf(club, scout.Id);
            var today = World.Calendar.Today;
            switch (cmd.Job)
            {
                case ScoutJobAction.General:
                {
                    if (kind == ScoutJobKind.General) return CommandResult.Success($"{scout.Name} is already on general scouting");
                    string ended = EndScoutJob(seat, club, scout, "you moved him to general scouting");
                    return CommandResult.Success($"{scout.Name} is back on general scouting{ended}");
                }
                case ScoutJobAction.Opposition:
                {
                    if (kind == ScoutJobKind.Opposition) return CommandResult.Success($"{scout.Name} is already preparing your opposition reports");
                    if (kind != ScoutJobKind.General && !cmd.Replace) return CommandResult.Fail($"{scout.Name} {ScoutJobText(club, scout)}");
                    string ended = kind != ScoutJobKind.General ? EndScoutJob(seat, club, scout, "you gave him a new job") : "";
                    var prev = club.OppositionScoutId != 0 ? World.GetStaff(club.OppositionScoutId) : null;
                    club.OppositionScoutId = scout.Id;   // bundan sonra gelen maç günü mesajları raporu taşır
                    GameLog.Event(today, $"scout işi ({club.Name}): {scout.Name} rakip analizine{(prev != null ? $" ({prev.Name} genel taramaya)" : "")}");
                    return CommandResult.Success($"{scout.Name} will prepare your opposition reports{(prev != null && prev.Id != scout.Id ? $" — {prev.Name} goes back to general scouting" : "")}{ended}");
                }
                default:
                {
                    // TALİMATLI ARAMA: ölçütler ve bölge doğrulanır, ücret (haftalık × hafta) kasadan düşer
                    var weeks = c.ScoutSearchWeeks ?? new[] { 4 };
                    if (!weeks.Contains(cmd.Weeks)) return CommandResult.Fail("Choose how many weeks the search lasts");
                    if (cmd.AgeMin < 15 || cmd.AgeMax > 45 || cmd.AgeMin > cmd.AgeMax) return CommandResult.Fail("Check the age range");
                    if (cmd.MaxFee < 0) return CommandResult.Fail("Check the maximum fee");
                    var region = (ScoutSearchRegion)cmd.Region;
                    if (!Enum.IsDefined(typeof(ScoutSearchRegion), region) || !Enum.IsDefined(typeof(ScoutSearchContract), (ScoutSearchContract)cmd.Contract)) return CommandResult.Fail("Unknown search setting");
                    if (!ScoutJobs.ValidStars(cmd.CaMin, cmd.CaMax) || !ScoutJobs.ValidStars(cmd.PaMin, cmd.PaMax)) return CommandResult.Fail("Check the star range");
                    string key = region == ScoutSearchRegion.World ? "" : cmd.RegionKey ?? "";
                    if (region == ScoutSearchRegion.Continent && !ScoutJobs.Continents.Contains(key)) return CommandResult.Fail("Choose a continent");
                    if (region == ScoutSearchRegion.Country && !World.Clubs.Any(x => x.Country == key)) return CommandResult.Fail("Choose a country");
                    if (region == ScoutSearchRegion.League && !World.Clubs.Any(x => x.LeagueKey == key)) return CommandResult.Fail("Choose a league");
                    if (kind != ScoutJobKind.General && !cmd.Replace) return CommandResult.Fail($"{scout.Name} {ScoutJobText(club, scout)}");
                    string ended = kind != ScoutJobKind.General ? EndScoutJob(seat, club, scout, "you gave him a new job") : "";
                    var s = new ScoutSearch { Id = ++club.ScoutSearchSeq, ScoutId = scout.Id, Start = today.Date, Weeks = cmd.Weeks, WeekFee = ScoutJobs.WeekFee(region), AgeMin = cmd.AgeMin, AgeMax = cmd.AgeMax,
                        CaMin = cmd.CaMin, CaMax = cmd.CaMax, PaMin = cmd.PaMin, PaMax = cmd.PaMax, MaxFee = cmd.MaxFee, Contract = (ScoutSearchContract)cmd.Contract, Region = region, RegionKey = key };
                    foreach (int pi in cmd.Positions ?? new int[0]) if (Enum.IsDefined(typeof(Position), (Position)pi) && !s.Positions.Contains((Position)pi)) s.Positions.Add((Position)pi);
                    long fee = s.Fee;
                    club.ScoutSearches.Add(s);
                    club.Balance -= fee; club.ScoutingSpent += fee; Finance.Log(club, today, FinanceKind.Scouting, -fee, null, $"search: {scout.Name}");   // işletme gideri: genel bakiyeden (eksiye düşebilir)
                    GameLog.Event(today, $"scout araması ({club.Name}): {scout.Name} ({scout.Stars:0.#}★, JA {scout[StaffAttr.JudgingAbility]} / JP {scout[StaffAttr.JudgingPotential]}, uyruk {scout.Nation}) — {ScoutJobs.Describe(World, s)}; {s.Weeks} hafta, {Money.Format(fee)}; bitiş {s.Due:dd.MM.yyyy}; haftada beklenen {ScoutJobs.PerWeek(World, scout, s):0.00}");
                    return CommandResult.Success($"{scout.Name} starts the search — report in {s.Weeks} week{(s.Weeks == 1 ? "" : "s")} ({Money.Format(fee)} paid){ended}");
                }
            }
        }

        /// <summary>SCOUTUN İŞİNİ BİTİRİR (yeni iş, genel taramaya alma, kulüpten ayrılma): oyuncu izleme düşer — tam haftalarından kalanların ücreti geri gelir; talimatlı arama o ana kadar
        /// bulduklarıyla teslim edilir (DeliverSearch) — başlamamış haftaların ücreti geri gelir; rakip analizi boşalır. Dönüş: sonuç cümlesinin eki ("" ya da " — … refunded").</summary>
        private string EndScoutJob(int seat, Club club, Staff scout, string why)
        {
            var today = World.Calendar.Today; long refund = 0;
            switch (ScoutJobs.KindOf(club, scout.Id))
            {
                case ScoutJobKind.Player:
                {
                    var a = ScoutJobs.PlayerJobOf(club, scout.Id); if (a == null) break;
                    refund = ScoutJobs.PlayerJobRefund(a, today);
                    club.ScoutAssignments.Remove(a);
                    var p = World.GetPlayer(a.PlayerId);
                    GameLog.Event(today, $"scout görevi bırakıldı ({club.Name}): {scout.Name} — {p?.Name} ({why}); iade {Money.Format(refund)}");
                    break;
                }
                case ScoutJobKind.Search:
                {
                    var s = ScoutJobs.SearchOf(club, scout.Id); if (s == null) break;
                    refund = ScoutJobs.UnstartedWeeks(s, today) * s.WeekFee;
                    DeliverSearch(seat, club, s, why);
                    break;
                }
                case ScoutJobKind.Opposition:
                    club.OppositionScoutId = 0;
                    GameLog.Event(today, $"rakip analizi boşaldı ({club.Name}): {scout.Name} ({why})");
                    break;
            }
            if (refund > 0) { club.Balance += refund; club.ScoutingSpent -= refund; Finance.Log(club, today, FinanceKind.Scouting, refund, null, $"refund: {scout.Name}"); }
            return refund > 0 ? $" — {Money.Format(refund)} refunded" : "";
        }

        /// <summary>TALİMATLI ARAMANIN TESLİMİ: arama listeden düşer (scout genel taramaya döner), bulunan oyuncular kulübe yazılır (tam → KnownPlayerIds, good → ScoutReports; görüş ve rapor tarihi),
        /// gelen kutusuna listeli Scout mesajı. early: yarıda bırakıldı (neden yazılır).</summary>
        private void DeliverSearch(int seat, Club club, ScoutSearch s, string early)
        {
            club.ScoutSearches.Remove(s);
            var scout = World.GetStaff(s.ScoutId); var today = World.Calendar.Today; var items = new List<int>(); int full = 0;
            foreach (var (id, level) in s.Found)
            {
                var p = World.GetPlayer(id); if (p == null || p.Retired || p.ClubId == club.Id) continue;
                if (level >= 3) { club.KnownPlayerIds.Add(id); full++; } else club.ScoutReports[id] = Math.Max(club.ScoutReports.TryGetValue(id, out int old) ? old : 0, level);
                StaffEffects.RecordView(club, id, scout); ScoutAge.Stamp(World, club, id);
                items.Add(id);
            }
            string who = scout?.Name ?? "Your scout", what = ScoutJobs.Describe(World, s);
            GameLog.Event(today, $"scout araması bitti ({club.Name}): {who} — {what}; {s.WeeksDone}/{s.Weeks} hafta{(early != null ? $" (yarıda: {early})" : "")}; {items.Count} oyuncu ({full} tam, {items.Count - full} good)" +
                (items.Count > 0 ? ": " + string.Join(", ", items.Select(id => { var p = World.GetPlayer(id); return $"{p.Name} ({p.Position} {p.Ovr}, {p.Age})"; })) : ""));
            if (!SeatHere(seat)) return;
            string head = early != null ? $"**{who}** stopped his search early ({early})." : $"**{who}** has finished his search.";
            string body = items.Count == 0
                ? $"{head} He found nobody who fits.\n\n{what}"
                : $"{head} He recommends **{items.Count} player{(items.Count == 1 ? "" : "s")}**" + (full > 0 && full < items.Count ? $": **{full} fully scouted**, **{items.Count - full} GOOD**." : full > 0 ? ": all **fully scouted**." : ": all **GOOD**.") + $"\n\n{what}";
            Post(seat, InboxKind.Scout, items.Count == 0 ? $"Scouting search: nothing found" : $"Scouting search — {items.Count} player{(items.Count == 1 ? "" : "s")}", body, items.Count > 0 ? ScoutReportPrefix + string.Join(",", items) : null);
        }

        /// <summary>Her gün (gün ilerleyince; insan kulüpleri, koltuğu dolu olan): oyun başı ataması (ScoutJobs.EnsureDefaults); kulüpten ayrılan scoutun işi biter (arama bulduklarıyla gelir, ücret
        /// iadesi); talimatlı aramanın haftaları — her haftanın sonunda scout bulduklarını ekler (ScoutJobs.Week), süre bitince liste gelir. Rakip analizinin günlük işi yoktur:
        /// rapor maç günü mesajıyla gelir (mesaj düştüğünde görevde scout varsa — MatchDay önizlemesi, InboxMessage.OppositionReport).</summary>
        private void ScoutJobsDaily()
        {
            if (World.Draft == null || !World.Draft.Resolved) return;
            var today = World.Calendar.Today.Date;
            for (int seat = 0; seat < World.HumanSeats; seat++)
            {
                if (!SeatOccupied[seat]) continue;
                var club = World.GetHumanClub(seat); if (club == null) continue;
                ScoutJobs.EnsureDefaults(World, club);
                var mine = new HashSet<int>(club.StaffIds);
                // ayrılan scout: arama bulduklarıyla gelir (başlamamış haftalar iade), rakip analizi boşalır
                foreach (var s in club.ScoutSearches.Where(x => !mine.Contains(x.ScoutId)).ToList())
                {
                    long refund = ScoutJobs.UnstartedWeeks(s, today) * s.WeekFee;
                    DeliverSearch(seat, club, s, "he has left the club");
                    if (refund > 0) { club.Balance += refund; club.ScoutingSpent -= refund; Finance.Log(club, today, FinanceKind.Scouting, refund, null, "refund: search"); }
                }
                if (club.OppositionScoutId != 0 && !mine.Contains(club.OppositionScoutId)) club.OppositionScoutId = 0;
                // talimatlı aramalar: biten haftalar
                foreach (var s in club.ScoutSearches.ToList())
                {
                    var scout = World.GetStaff(s.ScoutId);
                    while (s.WeeksDone < s.Weeks && today >= s.Start.Date.AddDays(7 * (s.WeeksDone + 1)))
                    {
                        var got = ScoutJobs.Week(World, club, s, scout, s.WeeksDone + 1, out int pool);
                        s.Found.AddRange(got); s.WeeksDone++;
                        GameLog.Event(World.Calendar.Today, $"scout araması ({club.Name}, {scout?.Name}): hafta {s.WeeksDone}/{s.Weeks} — havuz {pool}, bulunan {got.Count}{(got.Count > 0 ? ": " + string.Join(", ", got.Select(g => $"{World.GetPlayer(g.playerId)?.Name} ({(g.level >= 3 ? "tam" : "good")})")) : "")}");
                    }
                    if (s.WeeksDone >= s.Weeks) DeliverSearch(seat, club, s, null);
                }
            }
        }
    }
}
