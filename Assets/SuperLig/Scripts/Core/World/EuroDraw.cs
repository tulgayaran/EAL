using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;

namespace SuperLig.Core.WorldGen
{
    /// <summary>
    /// Avrupa kupalarının kurası — draft kapanınca (insan kadroları belli olunca; güç sırası Best11'e göre). İki kupa, 36'şar takım; bir kulüp yalnızca birinde oynar.
    ///  · Şampiyonlar Ligi: ilk sezon gerçek hayattaki İngiliz katılımcılar (WorldSettings.ChampionsLeagueClubs; insan kulüpleri ilk sezon girmez) + diğer ülkelerin aday lig kulüplerinden en güçlüler (36'ya); sonraki sezonlarda ligin ilk 4'ü — açık nokta.
    ///  · Avrupa Ligi: ligden SuperLigSlots kulüp (sonraki sezonlarda ligin 5–6–7'si + FA Cup şampiyonu); ilk sezonda önceki sezon olmadığından yalnız insan kulüpleri,
    ///    İngiliz yapay zekâ kulübü yok; kalan yerler diğer ülkelerin lig dışı havuzundan GÜÇLÜ–ORTA–ZAYIF 7:6:3 oranıyla (kalan havuz Best11'e göre üçe bölünür).
    ///  · FA Cup: ligin 20 kulübü + İngiltere alt liglerinden 44 (Championship, League One, League Two; lige alınmayan Premier League kulüpleri dâhil).
    /// Torbalar Best11'e göre; takvim: ŞL salı, AL perşembe (FA Cup çarşamba, lig pazar). İnsanların kupasının maç günleri takvime olay olarak girer.
    /// </summary>
    public static class EuroDraw
    {
        /// <summary>Avrupa Ligi'ndeki Süper Lig yeri (5., 6., 7. + FA Cup şampiyonu).</summary>
        public const int SuperLigSlots = 4;
        /// <summary>Lig dışı yerlerin güçlü : orta : zayıf oranı (kura oranıyla aynı, 7:6:3).</summary>
        public static readonly int[] StrengthRatio = { 7, 6, 3 };

        public static void Run(World world, Func<int, bool> seatOccupied, Action<int, string, string> post, int seed)
        {
            var rng = new Random(unchecked(seed * 977 + 4242));
            var settings = world.Settings;
            GameLog.Section("Avrupa kupaları kurası (draft kapanışı)");
            var humans = world.Clubs.Where(c => c.IsHuman).OrderByDescending(c => c.Best11(world)).ToList();
            var pool = world.Clubs.Where(c => c.Tier.HasValue && !c.InSuperLig && !c.InChampionship && !c.IsHuman && c.PlayerIds.Count >= 11)   // lig dışı aday lig kulüpleri; Championship'tekiler (lige alınmayan İngiliz kulüpleri) Avrupa'ya girmez
                .OrderByDescending(c => c.Best11(world)).ToList();
            if (pool.Count < 2 * EuroCompetition.Teams) { GameLog.Line($"UYARI: havuz {pool.Count} kulüp, iki kupa için {2 * EuroCompetition.Teams} gerekir — kura atlandı"); return; }

            // Şampiyonlar Ligi: ilk sezon gerçek hayattaki İngiliz katılımcılar (settings.ChampionsLeagueClubs; ligdeyse ve insan değilse) + diğer ülkelerden en güçlüler → 36
            var clEng = settings.ChampionsLeagueClubs.Select(n => world.Clubs.FirstOrDefault(c => !c.IsHuman && c.InSuperLig && string.Equals(c.Name, n, StringComparison.OrdinalIgnoreCase))).Where(c => c != null).Distinct().ToList();
            var cl = clEng.Concat(pool.Take(EuroCompetition.Teams - clEng.Count)).ToList();
            var rest = pool.Skip(EuroCompetition.Teams - clEng.Count).ToList();

            // Avrupa Ligi — ligden yalnız insan kulüpleri (ilk sezon: önceki sezon sırası yok; İngiliz yapay zekâ kulüpleri ilk sezon Avrupa'da oynamaz — ligin Avrupa yerleri sonraki sezon lig sırasına bağlanır)
            var fromLeague = new List<Club>(humans);
            // Avrupa Ligi — lig dışı: kalan havuz güç sırasına göre üçe bölünür, yerler 7:6:3 dağıtılır
            int need = EuroCompetition.Teams - fromLeague.Count;
            int ratioSum = StrengthRatio.Sum();
            int strong = (int)Math.Round(need * StrengthRatio[0] / (double)ratioSum), midN = (int)Math.Round(need * StrengthRatio[1] / (double)ratioSum), weak = need - strong - midN;
            var thirds = new[] { rest.Take(rest.Count / 3).ToList(), rest.Skip(rest.Count / 3).Take(rest.Count / 3).ToList(), rest.Skip(2 * (rest.Count / 3)).ToList() };
            var picked = new List<Club>();
            picked.AddRange(thirds[0].OrderBy(_ => rng.Next()).Take(strong));
            picked.AddRange(thirds[1].OrderBy(_ => rng.Next()).Take(midN));
            picked.AddRange(thirds[2].OrderBy(_ => rng.Next()).Take(weak));
            var el = fromLeague.Concat(picked).OrderByDescending(c => c.Best11(world)).ToList();
            GameLog.Line($"Avrupa Ligi katılımcıları: ligden {fromLeague.Count} insan kulübü (İngiliz yapay zekâ kulübü yok); diğer ülkelerden {need} = güçlü {strong} / orta {midN} / zayıf {weak} (kalan havuz {rest.Count} kulüp, üçe bölündü)");
            GameLog.Line($"Şampiyonlar Ligi katılımcıları: İngiltere'den {clEng.Count} ({string.Join(", ", clEng.Select(c => c.Name))}) + diğer ülkelerden en güçlü {cl.Count - clEng.Count}; iki kupada ortak kulüp yok: {(!cl.Intersect(el).Any() ? "doğru" : "HATA")}");

            var log = new List<string>();
            world.ChampionsLeague = EuroCompetition.Create(CompetitionKind.ChampionsLeague, cl.Select(c => c.Id).ToList(), id => world.GetClub(id)?.Country, EuroDates.For(settings.SeasonStart.Year, DayOfWeek.Tuesday), rng, log);
            world.EuropaLeague = EuroCompetition.Create(CompetitionKind.EuropaLeague, el.Select(c => c.Id).ToList(), id => world.GetClub(id)?.Country, EuroDates.For(settings.SeasonStart.Year, DayOfWeek.Thursday), rng, log);
            foreach (var l in log) GameLog.Line(l);

            foreach (var comp in new[] { world.ChampionsLeague, world.EuropaLeague })
            {
                GameLog.Sub($"{comp.Name} — 36 takım, torbalar (Best11'e göre)");
                for (int p = 1; p <= EuroCompetition.Pots; p++)
                    GameLog.Line($"Torba {p}: " + string.Join(", ", comp.ClubIds.Where(id => comp.Pot[id] == p).Select(id => { var c = world.GetClub(id); return $"{c.Name} ({c.Country}, {c.Best11(world):0.0}){(c.IsHuman ? " [insan]" : "")}"; })));
                GameLog.Sub($"{comp.Name} — lig evresi maç günleri");
                for (int md = 1; md <= EuroCompetition.LeagueMatchdays; md++)
                {
                    var ms = comp.League.Where(m => m.Round == md).ToList();
                    GameLog.Line($"{md}. maç günü {ms[0].Date:ddd dd.MM.yyyy}: " + string.Join(" · ", ms.Select(m => $"{world.GetClub(m.HomeClubId).Name} v {world.GetClub(m.AwayClubId).Name}")));
                }
                GameLog.Line($"Eleme: play-off {comp.Dates.Playoff[0]:dd.MM}/{comp.Dates.Playoff[1]:dd.MM} · son 16 {comp.Dates.R16[0]:dd.MM}/{comp.Dates.R16[1]:dd.MM} · çeyrek {comp.Dates.QF[0]:dd.MM}/{comp.Dates.QF[1]:dd.MM} · yarı {comp.Dates.SF[0]:dd.MM}/{comp.Dates.SF[1]:dd.MM} · final {comp.Dates.Final:dd.MM.yyyy}");
            }

            // Takvim: insanların kupası (Avrupa Ligi) maç günleri ve eleme tarihleri
            var e = world.EuropaLeague;
            for (int md = 1; md <= EuroCompetition.LeagueMatchdays; md++)
                world.Calendar.Events.Add(new CalendarEvent { Date = e.Dates.League[md - 1], Type = CalendarEventType.EuroMatchDay, Round = md, Text = $"{e.Name} — Matchday {md}" });
            void Ko(string name, DateTime[] d) { world.Calendar.Events.Add(new CalendarEvent { Date = d[0], Type = CalendarEventType.EuroMatchDay, Text = $"{e.Name} — {name}, 1st leg" }); world.Calendar.Events.Add(new CalendarEvent { Date = d[1], Type = CalendarEventType.EuroMatchDay, Text = $"{e.Name} — {name}, 2nd leg" }); }
            Ko("Knockout play-offs", e.Dates.Playoff); Ko("Round of 16", e.Dates.R16); Ko("Quarter-finals", e.Dates.QF); Ko("Semi-finals", e.Dates.SF);
            world.Calendar.Events.Add(new CalendarEvent { Date = e.Dates.Final, Type = CalendarEventType.EuroMatchDay, Text = $"{e.Name} — Final" });
            world.Calendar.Events.Sort((a, b) => a.Date.CompareTo(b.Date));

            // Gelen kutusu: her insan menajere kendi rakipleri
            foreach (var h in humans)
            {
                var mine = e.League.Where(m => m.HomeClubId == h.Id || m.AwayClubId == h.Id).OrderBy(m => m.Round).ToList();
                string opps = string.Join("; ", mine.Select(m => { bool home = m.HomeClubId == h.Id; var o = world.GetClub(home ? m.AwayClubId : m.HomeClubId); return $"MD{m.Round} {m.Date:d MMM} {(home ? "v" : "at")} {o.Name} (pot {e.Pot[o.Id]})"; }));
                post(h.Seat, $"{e.Name} draw — pot {e.Pot[h.Id]}",
                    $"**{h.Name}** are in the {e.Name} league phase: 36 clubs, one table, 8 matches against 8 different opponents (two from each pot, one home and one away). " +
                    $"The top 8 go straight to the round of 16, 9th–24th play a two-legged play-off, 25th–36th are out. Matches are on Thursdays (Champions League Tuesdays, FA Cup Wednesdays, league Sundays).\n\n**Your fixtures:** {opps}. See Competitions.");
            }
            GameLog.Event(world.Calendar.Today, $"Avrupa kupaları kuruldu: {world.ChampionsLeague.Name} 36 kulüp ({clEng.Count} İngiliz, yapay zekâ), {world.EuropaLeague.Name} 36 kulüp ({humans.Count} insan)");
        }

        /// <summary>Lig dışı yerlerin güçlü : orta : zayıf dağılımı (FA Cup): güçlü sabit 4, kalanın %70'i orta, %30'u zayıf.</summary>
        public const int FaCupStrong = 4;
        public const double FaCupMidShare = 0.70;

        /// <summary>
        /// FA Cup kurası (draft kapanışı): bütün Süper Lig (20) + lig dışı havuzdan 44 — ağırlık orta takımlarda: güçlü 4 (havuzun üst üçte birinden), kalan 40'ın %70'i orta
        /// üçte birden, %30'u alt üçte birden. 1. tur kurası hemen çekilir; sonraki turlar bir önceki tur bitince. Tur günleri takvim olayı (herkes kupada).
        /// </summary>
        public static void RunFaCup(World world, Action<int, string, string> post, int seed)
        {
            var rng = new Random(unchecked(seed * 613 + 777));
            GameLog.Section("FA Cup kurası (draft kapanışı)");
            var league = world.SuperLigClubs.ToList();
            int need = DomesticCup.Teams - league.Count;
            // Havuz: ligin ülkesindeki alt lig kulüpleri (Championship, League One, League Two — lige alınmayan Premier League kulüpleri dâhil); yetmezse aday liglerin lig dışı kulüpleri
            string country = world.Settings.LeagueCountry ?? "";
            var pool = world.Clubs.Where(c => !c.InSuperLig && !c.IsHuman && c.PlayerIds.Count >= 11 && c.LeagueKey != null && c.LeagueKey.StartsWith(country)).OrderByDescending(c => c.Best11(world)).ToList();
            bool domestic = pool.Count >= need;
            if (!domestic) { GameLog.Line($"UYARI: ülke içi alt lig kulübü {pool.Count} < {need}; eksik yerler aday liglerden tamamlanır"); pool.AddRange(world.Clubs.Where(c => c.Tier.HasValue && !c.InSuperLig && !c.IsHuman && c.PlayerIds.Count >= 11 && !pool.Contains(c)).OrderByDescending(c => c.Best11(world))); }
            if (pool.Count < need) { GameLog.Line($"UYARI: havuz {pool.Count} kulüp, {need} gerekir — FA Cup atlandı"); return; }
            var thirds = new[] { pool.Take(pool.Count / 3).ToList(), pool.Skip(pool.Count / 3).Take(pool.Count / 3).ToList(), pool.Skip(2 * (pool.Count / 3)).ToList() };
            int strong = Math.Min(FaCupStrong, need), midN = (int)Math.Round((need - strong) * FaCupMidShare), weak = need - strong - midN;
            var picked = new List<Club>();
            picked.AddRange(thirds[0].OrderBy(_ => rng.Next()).Take(strong));
            picked.AddRange(thirds[1].OrderBy(_ => rng.Next()).Take(midN));
            picked.AddRange(thirds[2].OrderBy(_ => rng.Next()).Take(weak));
            if (picked.Count < need) picked.AddRange(pool.Except(picked).OrderBy(_ => rng.Next()).Take(need - picked.Count));   // küçük havuzda (ülke içi 74 kulüp) dilim yetmezse kalan havuzdan tamamlanır
            var all = league.Concat(picked).ToList();
            var dates = DomesticCup.DefaultDates(world.Settings.SeasonStart.Year, world.Fixture.Matches.Max(m => m.Date));
            world.FaCup = DomesticCup.Create(all.Select(c => c.Id).ToList(), dates, rng);
            GameLog.Line($"Katılımcılar: {world.Settings.LeagueName} {league.Count} + lig dışı {need} ({(domestic ? "ülke içi alt ligler" : "aday ligler")}; güçlü {strong}: {string.Join(", ", picked.Take(strong).Select(c => c.Name))}; orta {midN}, zayıf {weak}); havuz {pool.Count} kulüp üçe bölündü");
            GameLog.Line($"Tur günleri: 1. tur {dates[0]:dd.MM.yyyy} · 2. tur {dates[1]:dd.MM} · 3. tur {dates[2]:dd.MM} · çeyrek {dates[3]:dd.MM} · yarı {dates[4]:dd.MM}/{dates[5]:dd.MM} · final {dates[6]:dd.MM.yyyy} (tek maç; yarı final rövanşlı)");
            GameLog.Sub("1. tur kurası");
            foreach (var t in world.FaCup.Rounds[0].Ties) GameLog.Line($"{world.GetClub(t.LowId).Name} v {world.GetClub(t.HighId).Name}");
            // Takvim
            string[] names = { "First round", "Second round", "Third round", "Quarter-finals", "Semi-finals, 1st leg", "Semi-finals, 2nd leg", "Final" };
            for (int i = 0; i < names.Length; i++) world.Calendar.Events.Add(new CalendarEvent { Date = dates[i], Type = CalendarEventType.CupMatchDay, Round = i + 1, Text = $"{world.FaCup.Name} — {names[i]}" });
            world.Calendar.Events.Sort((a, b) => a.Date.CompareTo(b.Date));
            // Gelen kutusu
            foreach (var h in world.Clubs.Where(c => c.IsHuman))
            {
                var t = world.FaCup.Rounds[0].Ties.First(x => x.LowId == h.Id || x.HighId == h.Id);
                bool home = t.LowId == h.Id; var opp = world.GetClub(home ? t.HighId : t.LowId);
                post(h.Seat, $"{world.FaCup.Name} first round draw: {(home ? "v" : "at")} {opp.Name}",
                    $"64 clubs — all of the Premier League and 44 from the lower divisions. Single-match knockout up to the quarter-finals, two-legged semi-finals, one-off final on {dates[6]:d MMMM}.\n\n" +
                    $"First round on **{t.First.Date:d MMMM}**: **{world.GetClub(t.LowId).Name} v {world.GetClub(t.HighId).Name}**. Each round is drawn after the previous one. The winner goes into next season's Europa League.");
            }
            GameLog.Event(world.Calendar.Today, $"FA Cup kuruldu: 64 kulüp, 1. tur {dates[0]:dd.MM.yyyy}");
        }
    }
}
