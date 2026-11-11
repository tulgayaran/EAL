using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;

namespace SuperLig.Core.WorldGen
{
    /// <summary>
    /// Avrupa kupalarının kurası — draft kapanınca (insan kadroları belli olunca; torbalar Best11'e göre). İki kupa, 36'şar takım; bir kulüp yalnızca birinde oynar.
    ///  · İlk sezon katılımcılar GERÇEK 2025–26 lig evresinin kulüpleridir (veri seti EA FC 26 = 2025–26 kadroları): Şampiyonlar Ligi'nin 36'sı (ChampionsLeague2025; insan kulüpleri ilk sezon girmez)
    ///    ve Avrupa Ligi'nin 36'sı (EuropaLeague2025) — Avrupa Ligi'nde insan kulübü sayısı kadar EN ZAYIF gerçek katılımcı (Best11) çıkar, yerlerine insan kulüpleri girer.
    ///  · Veri setinde olmayan gerçek katılımcının yerine: aynı ülkeden veri setindeki en güçlü kulüp (iki kupada da değilse), yoksa 2025–26 Konferans Ligi lig evresinden veri setindeki en güçlü
    ///    (İngiliz olmayan) kulüp (ConferenceLeague2025), o da yoksa aday liglerin en güçlü katılmayanı. Gerçek İngiliz katılımcılar ligimizde olmasa da (Championship'te) katılır.
    ///  · Sonraki sezonlarda: Şampiyonlar Ligi ligin ilk 4'ü, Avrupa Ligi 5–6–7 + FA Cup şampiyonu (SuperLigSlots) — açık nokta.
    ///  · FA Cup: ligin 20 kulübü + İngiltere alt liglerinden 44 (Championship, League One, League Two; lige alınmayan Premier League kulüpleri dâhil).
    /// Takvim: ŞL salı, AL perşembe (FA Cup çarşamba, lig pazar). İnsanların kupasının maç günleri takvime olay olarak girer.
    /// </summary>
    public static class EuroDraw
    {
        /// <summary>Avrupa Ligi'ndeki Süper Lig yeri (5., 6., 7. + FA Cup şampiyonu) — sonraki sezonlar için.</summary>
        public const int SuperLigSlots = 4;

        /// <summary>2025–26 UEFA Şampiyonlar Ligi lig evresi (36; veri setindeki adlarla — Wikipedia "2025–26 UEFA Champions League"). (ad, ülke): ülke yerine geçecek kulüp için.</summary>
        public static readonly (string name, string country)[] ChampionsLeague2025 =
        {
            ("Arsenal", "England"), ("Liverpool", "England"), ("Manchester City", "England"), ("Chelsea", "England"), ("Newcastle United", "England"), ("Tottenham Hotspur", "England"),
            ("Real Madrid", "Spain"), ("FC Barcelona", "Spain"), ("Atlético de Madrid", "Spain"), ("Athletic Bilbao", "Spain"), ("Villarreal CF", "Spain"),
            ("FC Bayern München", "Germany"), ("Bayer Leverkusen", "Germany"), ("Borussia Dortmund", "Germany"), ("Eintracht Frankfurt", "Germany"),
            ("Inter", "Italy"), ("Napoli", "Italy"), ("Atalanta", "Italy"), ("Juventus", "Italy"),
            ("Paris Saint-Germain", "France"), ("Olympique Marseille", "France"), ("AS Monaco", "France"),
            ("PSV Eindhoven", "Netherlands"), ("Ajax", "Netherlands"), ("Benfica", "Portugal"), ("Sporting CP", "Portugal"),
            ("Club Brugge", "Belgium"), ("Union Saint-Gilloise", "Belgium"), ("Galatasaray", "Turkey"), ("Slavia Praha", "Czech Republic"), ("FC København", "Denmark"),
            ("Olympiacos FC", "Greece"), ("FK Bodø/Glimt", "Norway"), ("Qarabağ FK", "Azerbaijan"), ("Pafos", "Cyprus"), ("Kairat", "Kazakhstan"),
        };
        /// <summary>2025–26 UEFA Avrupa Ligi lig evresi (36; Wikipedia "2025–26 UEFA Europa League league phase").</summary>
        public static readonly (string name, string country)[] EuropaLeague2025 =
        {
            ("Aston Villa", "England"), ("Nottingham Forest", "England"), ("Roma", "Italy"), ("Bologna", "Italy"), ("Olympique Lyon", "France"), ("Lille", "France"), ("OGC Nice", "France"),
            ("Real Betis", "Spain"), ("Celta Vigo", "Spain"), ("SC Freiburg", "Germany"), ("VfB Stuttgart", "Germany"), ("Porto", "Portugal"), ("Braga", "Portugal"),
            ("Feyenoord", "Netherlands"), ("FC Utrecht", "Netherlands"), ("Go Ahead Eagles", "Netherlands"), ("KRC Genk", "Belgium"), ("Fenerbahçe", "Turkey"),
            ("PAOK FC", "Greece"), ("Panathinaikos", "Greece"), ("Celtic", "Scotland"), ("Rangers", "Scotland"), ("SK Sturm Graz", "Austria"), ("RB Salzburg", "Austria"),
            ("FC Basel 1893", "Switzerland"), ("BSC Young Boys", "Switzerland"), ("FC Midtjylland", "Denmark"), ("Malmö FF", "Sweden"), ("SK Brann", "Norway"),
            ("Viktoria Plzeň", "Czech Republic"), ("Ferencvárosi TC", "Hungary"), ("Dinamo Zagreb", "Croatia"), ("FCSB", "Romania"),
            ("Red Star Belgrade", "Serbia"), ("Ludogorets Razgrad", "Bulgaria"), ("Maccabi Tel Aviv", "Israel"),
        };
        /// <summary>Yedek havuz: 2025–26 UEFA Konferans Ligi lig evresinin veri setinde olan, İngiliz olmayan kulüpleri (Wikipedia "2025–26 UEFA Conference League league phase").</summary>
        public static readonly string[] ConferenceLeague2025 =
        {
            "Fiorentina", "AZ Alkmaar", "Shakhtar Donetsk", "SK Rapid", "Legia Warszawa", "Sparta Praha", "Dynamo Kyiv", "Lech Poznań", "Rayo Vallecano", "Shamrock Rovers", "1. FSV Mainz 05",
            "RC Strasbourg", "Jagiellonia", "AEK Athens", "Aberdeen", "Samsunspor", "Raków Częstochowa", "BK Häcken", "Lausanne-Sport", "Universitatea Craiova", "Shelbourne",
        };

        public static void Run(World world, Func<int, bool> seatOccupied, Action<int, string, string, string> post, int seed)
        {
            var rng = new Random(unchecked(seed * 977 + 4242));
            var settings = world.Settings;
            GameLog.Section("Avrupa kupaları kurası (draft kapanışı) — gerçek 2025–26 lig evreleri");
            var humans = world.Clubs.Where(c => c.IsHuman).OrderByDescending(c => c.Best11(world)).ToList();
            var used = new HashSet<int>();
            Club Find(string name) => world.Clubs.FirstOrDefault(c => !c.IsHuman && c.PlayerIds.Count >= 11 && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
            var subLog = new List<string>();
            // Yerine geçen: aynı ülkeden en güçlü katılmayan → Konferans Ligi'nin en güçlü katılmayanı → aday liglerin en güçlü katılmayanı (İngiliz kulübü yerine geçmez)
            Club Substitute((string name, string country) want)
            {
                bool Free(Club c) => c != null && !c.IsHuman && !used.Contains(c.Id) && c.PlayerIds.Count >= 11 && c.Country != settings.LeagueCountry;
                var pick = world.Clubs.Where(c => Free(c) && c.Country == want.country).OrderByDescending(c => c.Best11(world)).ThenBy(c => c.Id).FirstOrDefault()
                        ?? ConferenceLeague2025.Select(Find).Where(Free).OrderByDescending(c => c.Best11(world)).ThenBy(c => c.Id).FirstOrDefault()
                        ?? world.Clubs.Where(c => Free(c) && c.Tier.HasValue).OrderByDescending(c => c.Best11(world)).ThenBy(c => c.Id).FirstOrDefault();
                subLog.Add($"{want.name} ({want.country}) veri setinde yok → {pick?.Name ?? "—"}{(pick != null ? $" ({pick.Country}, {pick.Best11(world):0.0})" : "")}");
                return pick;
            }
            List<Club> Field((string name, string country)[] list)
            {
                var res = new List<Club>(); var missing = new List<(string, string)>();
                foreach (var w in list) { var c = Find(w.name); if (c != null && used.Add(c.Id)) res.Add(c); else missing.Add(w); }
                foreach (var w in missing) { var c = Substitute(w); if (c != null && used.Add(c.Id)) res.Add(c); }
                return res;
            }
            var cl = Field(ChampionsLeague2025);   // önce Şampiyonlar Ligi: yerine geçenlerin en güçlüsü ona
            var elReal = Field(EuropaLeague2025);
            // Avrupa Ligi: insan kulübü sayısı kadar en zayıf gerçek katılımcı çıkar (Best11), yerlerine insan kulüpleri
            int drop = Math.Min(humans.Count, elReal.Count);
            var dropped = elReal.OrderBy(c => c.Best11(world)).ThenBy(c => c.Id).Take(drop).ToList();
            var el = elReal.Except(dropped).Concat(humans).OrderByDescending(c => c.Best11(world)).ToList();
            foreach (var l in subLog) GameLog.Line(l);
            GameLog.Line($"Şampiyonlar Ligi: {cl.Count} kulüp (gerçek 2025–26 lig evresi; İngiltere'den {string.Join(", ", cl.Where(c => c.Country == settings.LeagueCountry).Select(c => c.Name))})");
            GameLog.Line($"Avrupa Ligi: gerçek {elReal.Count} − en zayıf {drop} ({string.Join(", ", dropped.Select(c => $"{c.Name} {c.Best11(world):0.0}"))}) + {humans.Count} insan kulübü = {el.Count}; iki kupada ortak kulüp yok: {(!cl.Intersect(el).Any() ? "doğru" : "HATA")}");
            if (cl.Count != EuroCompetition.Teams || el.Count != EuroCompetition.Teams) { GameLog.Line($"UYARI: kupa takım sayısı {cl.Count} / {el.Count}, {EuroCompetition.Teams} gerekir — kura atlandı"); return; }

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
                string opps = string.Join("\n", mine.Select(m => { bool home = m.HomeClubId == h.Id; var o = world.GetClub(home ? m.AwayClubId : m.HomeClubId); return $"MD{m.Round} · {m.Date:ddd d MMM} · {(home ? "v" : "at")} **{o.Name}** (pot {e.Pot[o.Id]})"; }));   // her maç kendi satırında
                post(h.Seat, $"{e.Name} draw — pot {e.Pot[h.Id]}",
                    $"**{h.Name}** are in the {e.Name} league phase: 36 clubs, one table, 8 matches against 8 different opponents (two from each pot, one home and one away). " +
                    $"The top 8 go straight to the round of 16, 9th–24th play a two-legged play-off, 25th–36th are out. Matches are on Thursdays (Champions League Tuesdays, FA Cup Wednesdays, league Sundays).\n\n**Your fixtures:**\n{opps}\n\nSee Competitions.",
                    Commands.GameSession.CompBannerKey(e.Kind));
            }
            GameLog.Event(world.Calendar.Today, $"Avrupa kupaları kuruldu (gerçek 2025–26 lig evreleri): {world.ChampionsLeague.Name} 36 kulüp, {world.EuropaLeague.Name} 36 kulüp ({humans.Count} insan; çıkan en zayıf gerçek katılımcılar: {string.Join(", ", dropped.Select(c => c.Name))})");
        }

        /// <summary>Gerçek 2025–26 FA Cup 3. turunun 64 kulübü (kura 1 Aralık 2025; 2. tur sonuçlarıyla): 20 Premier League + 24 Championship + 2. turdan gelen 20 (League One, League Two ve lig dışı:
        /// Boreham Wood, Weston-super-Mare, Macclesfield). Veri setinde olmayan kulübün yerine aynı ülkenin en güçlü katılmayan League Two kulübü, yoksa en güçlü katılmayan alt lig kulübü.</summary>
        public static readonly string[] FaCup2025 =
        {
            "Arsenal", "Aston Villa", "AFC Bournemouth", "Brentford", "Brighton & Hove Albion", "Burnley", "Chelsea", "Crystal Palace", "Everton", "Fulham",
            "Leeds United", "Liverpool", "Manchester City", "Manchester United", "Newcastle United", "Nottingham Forest", "Sunderland", "Tottenham Hotspur", "West Ham United", "Wolverhampton Wanderers",
            "Birmingham City", "Blackburn Rovers", "Bristol City", "Charlton Athletic", "Coventry City", "Derby County", "Hull City", "Ipswich Town", "Leicester City", "Middlesbrough", "Millwall", "Norwich City",
            "Oxford United", "Portsmouth", "Preston North End", "Queens Park Rangers", "Sheffield United", "Sheffield Wednesday", "Southampton", "Stoke City", "Swansea City", "Watford", "West Bromwich Albion", "Wrexham",
            "Barnsley", "Blackpool", "Burton Albion", "Cambridge United", "Cheltenham Town", "Doncaster Rovers", "Exeter City", "Fleetwood Town", "Grimsby Town", "Mansfield Town",
            "MK Dons", "Port Vale", "Salford City", "Shrewsbury Town", "Swindon Town", "Walsall", "Wigan Athletic", "Boreham Wood", "Weston-super-Mare", "Macclesfield FC",
        };

        /// <summary>FA Cup kurulumu (draft kapanışı): gerçek 2025–26 3. tur alanı (FaCup2025, veri setinde olmayanın yerine en güçlü katılmayan League Two kulübü) + ligimizin alanda olmayan kulüpleri
        /// (insan kulüpleri ve lige alınmış öteki kulüpler); 64'ü aşan kadar en zayıf (Best11) lig dışı gerçek katılımcı düşer — insan kulübü yerine zayıflardan çıkarılır. Seri başı yok: 3. tur kurası
        /// hemen çekilir, sonraki turlar bir önceki tur bitince. Tur günleri takvim olayı (herkes kupada).</summary>
        public static void RunFaCup(World world, Action<int, string, string, string> post, int seed)
        {
            var rng = new Random(unchecked(seed * 613 + 777));
            GameLog.Section("FA Cup kurası (draft kapanışı) — gerçek 2025–26 3. tur alanı");
            string country = world.Settings.LeagueCountry ?? "";
            var used = new HashSet<int>(); var field = new List<Club>(); var subLog = new List<string>();
            Club Find(string name) => world.Clubs.FirstOrDefault(c => !c.IsHuman && c.PlayerIds.Count >= 11 && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
            bool Free(Club c) => c != null && !c.IsHuman && !used.Contains(c.Id) && c.PlayerIds.Count >= 11 && c.LeagueKey != null && c.LeagueKey.StartsWith(country) && !c.InSuperLig;
            var missing = new List<string>();
            foreach (var n in FaCup2025) { var c = Find(n); if (c != null && used.Add(c.Id)) field.Add(c); else missing.Add(n); }
            foreach (var n in missing)
            {
                var pick = world.Clubs.Where(c => Free(c) && c.LeagueKey.EndsWith("League Two")).OrderByDescending(c => c.Best11(world)).ThenBy(c => c.Id).FirstOrDefault()
                        ?? world.Clubs.Where(Free).OrderBy(c => c.Best11(world)).ThenBy(c => c.Id).FirstOrDefault();
                subLog.Add($"{n} veri setinde yok → {pick?.Name ?? "—"}{(pick != null ? $" ({pick.LeagueKey}, {pick.Best11(world):0.0})" : "")}");
                if (pick != null && used.Add(pick.Id)) field.Add(pick);
            }
            // Ligimizin alanda olmayan kulüpleri (insanlar; lige alınmış ama gerçek alanda olmayan kulüp) girer; fazlalık kadar en zayıf lig dışı gerçek katılımcı düşer
            var league = world.SuperLigClubs.ToList();
            var added = league.Where(c => used.Add(c.Id)).ToList(); field.AddRange(added);
            var dropped = new List<Club>();
            while (field.Count > DomesticCup.Teams)
            {
                var weakest = field.Where(c => !c.IsHuman && !c.InSuperLig).OrderBy(c => c.Best11(world)).ThenBy(c => c.Id).FirstOrDefault();
                if (weakest == null) break;
                field.Remove(weakest); dropped.Add(weakest);
            }
            if (field.Count < DomesticCup.Teams)   // veri değişirse: en güçlü katılmayan alt lig kulüpleriyle tamamlanır
                foreach (var c in world.Clubs.Where(Free).OrderByDescending(c => c.Best11(world)).ThenBy(c => c.Id)) { if (field.Count >= DomesticCup.Teams) break; if (used.Add(c.Id)) field.Add(c); }
            if (field.Count != DomesticCup.Teams) { GameLog.Line($"UYARI: alan {field.Count} kulüp, {DomesticCup.Teams} gerekir — FA Cup atlandı"); return; }
            var dates = DomesticCup.DefaultDates(world.Settings.SeasonStart.Year, world.Fixture.Matches.Max(m => m.Date));
            world.FaCup = DomesticCup.Create(field.Select(c => c.Id).ToList(), dates, rng);
            foreach (var l in subLog) GameLog.Line(l);
            GameLog.Line($"Katılımcılar: gerçek alan {FaCup2025.Length} ({missing.Count} yerine geçen); lige alınan ve alanda olmayan {added.Count} ({string.Join(", ", added.Select(c => c.Name))}); " +
                         $"düşen en zayıf {dropped.Count} ({string.Join(", ", dropped.Select(c => $"{c.Name} {c.Best11(world):0.0}"))}); {world.Settings.LeagueName} {league.Count}, Championship {field.Count(c => c.InChampionship)}, diğer {field.Count(c => !c.InSuperLig && !c.InChampionship)}");
            GameLog.Line($"Tur günleri: 3. tur {dates[0]:dd.MM.yyyy} · 4. tur {dates[1]:dd.MM} · 5. tur {dates[2]:dd.MM} · çeyrek {dates[3]:dd.MM} · yarı {dates[4]:dd.MM} (Wembley) · final {dates[5]:dd.MM.yyyy} (Wembley, cumartesi)");
            GameLog.Sub("3. tur kurası");
            foreach (var t in world.FaCup.Rounds[0].Ties) GameLog.Line($"{world.GetClub(t.LowId).Name} v {world.GetClub(t.HighId).Name}");
            // Takvim
            string[] names = { "Third round", "Fourth round", "Fifth round", "Quarter-finals", "Semi-finals (Wembley)", "Final (Wembley)" };
            for (int i = 0; i < names.Length; i++) world.Calendar.Events.Add(new CalendarEvent { Date = dates[i], Type = CalendarEventType.CupMatchDay, Round = i + 1, Text = $"{world.FaCup.Name} — {names[i]}" });
            world.Calendar.Events.Sort((a, b) => a.Date.CompareTo(b.Date));
            // Gelen kutusu
            foreach (var h in world.Clubs.Where(c => c.IsHuman))
            {
                var t = world.FaCup.Rounds[0].Ties.First(x => x.LowId == h.Id || x.HighId == h.Id);
                bool home = t.LowId == h.Id; var opp = world.GetClub(home ? t.HighId : t.LowId);
                post(h.Seat, $"{world.FaCup.Name} third round draw: {(home ? "v" : "at")} {opp.Name}",
                    $"64 clubs enter at the third round — the real 2025–26 field: all of the Premier League, the Championship and the 20 clubs that came through the second round, the weakest making way for the clubs in our league. " +
                    $"Every round is a single match, no replays — extra time and penalties if level. The semi-finals and the final are played at Wembley (neutral venue), the final on {dates[5]:d MMMM}.\n\n" +
                    $"Third round on **{t.First.Date:d MMMM}**: **{world.GetClub(t.LowId).Name} v {world.GetClub(t.HighId).Name}**. Each round is drawn after the previous one; the first club drawn plays at home. The winner goes into next season's Europa League.",
                    Commands.GameSession.CompBannerKey(CompetitionKind.FaCup));
            }
            GameLog.Event(world.Calendar.Today, $"FA Cup kuruldu: 64 kulüp (gerçek 2025–26 alanı), 3. tur {dates[0]:dd.MM.yyyy}");
        }
    }
}
