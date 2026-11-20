using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// Maç günü gelen kutusu mesajı (takvim olayları MatchDay / EuroMatchDay / CupMatchDay; günün başında, maç oynanmadan): kulübün o günkü maçı — iki takım, yarışma ve tur,
    /// saat, stad ve kesinleşen seyirci; aynı ligdeyseler iki tarafın sırası ve puanı; iki tarafın son beş resmî maçının formu (her takım kendi satırında: "<Kulüp> form: W D L W W" — arayüz
    /// harfleri renkli kutu çizer); bu sezonki önceki karşılaşmalar; iki tarafın eksikleri (sakat: sakatlık ve kalan süre, cezalı: kaç maç) — "Team news" başlığı kendi satırında, altında kendi kulübüm,
    /// bir satır boşluktan sonra rakip kendi paragrafında. Günün öbür maçları yazılmaz (maç günü akışının bir sonraki sayfası zaten onlar); kulüp o gün oynamıyorsa yalnız günün maçları tablosu.
    /// </summary>
    public static class MatchDayPreview
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private const int MaxNews = 6;   // taraf başına yazılan eksik sayısı; fazlası "+n more"

        /// <param name="m">Kulübün bugünkü maçı (null: bugün maçı yok).</param>
        /// <param name="others">Günün maçları (lig haftası) — yalnız kulüp o gün oynamıyorsa tablo olarak yazılır.</param>
        public static (string title, string body) Build(World world, Club hc, CalendarEvent e, Match m, IEnumerable<Match> others)
        {
            var sb = new StringBuilder();
            var rest = (others ?? Enumerable.Empty<Match>()).Where(x => x != m).ToList();
            if (m == null)
            {
                sb.Append($"No match for {hc.Name} today.");
                if (rest.Count > 0) sb.Append("\n\n").Append(Table(world, $"{e.Text} fixtures", rest));
                return (e.Text, sb.ToString());
            }
            var home = world.GetClub(m.HomeClubId); var away = world.GetClub(m.AwayClubId);
            var opp = m.HomeClubId == hc.Id ? away : home;
            bool neutral = DomesticCup.IsNeutral(m);
            string venue = neutral ? DomesticCup.NeutralVenue + " (neutral)" : string.IsNullOrEmpty(home.StadiumName) ? home.Name + " Arena" : home.StadiumName;
            int cap = neutral ? DomesticCup.NeutralCapacity : home.Stadium?.Capacity ?? 0;
            string crowd = m.Attendance > 0 ? $"{m.Attendance.ToString("N0", Inv)} expected" : $"capacity {cap.ToString("N0", Inv)}";
            sb.Append($"**{home.Name} v {away.Name}** — {EuroCompetition.KindName(m.Competition)}, {EuroCompetition.MatchLabel(m)}. {m.Date.ToString("dddd d MMMM yyyy", Inv)}, {(m.IsLeague ? "15:00" : "20:00")} at {venue} ({crowd}).");

            // İki takımın bilgisi yan yana yazılmaz (karar): form her takım kendi satırında, eksikler her takım kendi paragrafında. Sıra: lig sırası ve puan (aynı ligde) · form · bu sezonki önceki karşılaşmalar · eksikler
            var sh = Standing(world, home.Id); var sa = Standing(world, away.Id);
            if (sh.rank > 0 && sa.rank > 0 && sh.league == sa.league && sh.played + sa.played > 0)   // ilk haftada (kimse oynamamış) sıra anlamsız
                sb.Append($"\n\n{home.Name} are {Ordinal(sh.rank)} with {sh.pts} {(sh.pts == 1 ? "point" : "points")}, {away.Name} {Ordinal(sa.rank)} with {sa.pts}.");
            string fh = Form(world, home.Id), fa = Form(world, away.Id);
            if (fh.Length > 0 || fa.Length > 0) sb.Append($"\n\n{home.Name} form: {(fh.Length > 0 ? fh : "—")}\n{away.Name} form: {(fa.Length > 0 ? fa : "—")}");   // tek satır sonu: iki satır, aynı paragraf
            var met = world.MatchesOf(hc.Id).Where(x => x.Played && (x.HomeClubId == opp.Id || x.AwayClubId == opp.Id)).OrderBy(x => x.Date).ToList();
            if (met.Count > 0)
                sb.Append("\n\nEarlier this season: " + string.Join(", ", met.Select(x => $"{world.GetClub(x.HomeClubId)?.Name} {x.HomeGoals}-{x.AwayGoals} {world.GetClub(x.AwayClubId)?.Name} ({EuroCompetition.KindName(x.Competition)}, {x.Date.ToString("d MMM", Inv)})")) + ".");

            // Eksikler: "Team news" başlığı kendi satırında (tek satır sonu: aynı paragrafın alt satırı), altında kendi kulübüm; rakibinki bir satır boşluktan sonra kendi paragrafında
            string mine = News(world, hc, m.Competition), theirs = News(world, opp, m.Competition);
            sb.Append("\n\n**Team news**\n");
            if (mine == null && theirs == null) sb.Append("No injuries or suspensions on either side.");
            else sb.Append($"{hc.Name}: {mine ?? "no absentees"}.\n\n{opp.Name}: {theirs ?? "no absentees"}.");

            return ($"{e.Text}: {home.Name} v {away.Name}", sb.ToString());
        }

        /// <summary>Takvim olaylarının öbür türleri için gövde (SeasonStart, TransferWindowOpen/Close, SeasonEnd; diğerleri olayın metni).</summary>
        public static string EventBody(World world, CalendarEvent e)
        {
            switch (e.Type)
            {
                case CalendarEventType.SeasonStart: return "The new season starts today.";
                case CalendarEventType.SeasonEnd: return "The season is over.";
                case CalendarEventType.TransferWindowOpen:
                {
                    var close = world.Calendar.Events.Where(x => x.Type == CalendarEventType.TransferWindowClose && x.Date > e.Date).OrderBy(x => x.Date).FirstOrDefault();
                    return "Clubs can buy and sell players" + (close != null ? $" until the window closes on **{close.Date.ToString("d MMMM", Inv)}**." : ".");
                }
                case CalendarEventType.TransferWindowClose: return "The window has closed — no more transfers until it opens again.";
                default: return e.Text;
            }
        }

        /// <summary>Günün maçları tablosu: başlık satırı (ilk hücre başlık), sonra ev sahibi · deplasman.</summary>
        private static string Table(World world, string title, List<Match> ms)
        {
            var sb = new StringBuilder(); sb.Append($"| {title} | |");
            foreach (var x in ms.OrderBy(x => world.GetClub(x.HomeClubId)?.Name)) sb.Append($"\n| {world.GetClub(x.HomeClubId)?.Name} | {world.GetClub(x.AwayClubId)?.Name} |");
            return sb.ToString();
        }

        /// <summary>Kulübün eksikleri: sakatlar (sakatlık adı, görünen kalan süre) ve bu maçın yarışma grubunda cezalılar (kaç maç — Suspension); yoksa null.</summary>
        private static string News(World world, Club c, CompetitionKind comp)
        {
            var today = world.Calendar.Today;
            var items = new List<string>();
            foreach (var p in world.PlayersOf(c).OrderBy(p => p.Name))
            {
                if (p.Injury != null) items.Add($"{p.Name} out ({(string.IsNullOrEmpty(p.Injury.Name) ? "" : p.Injury.Name + ", ")}{Injuries.Label(p.Injury, today)})");
                else if (p.BanFor(comp) > 0) items.Add($"{p.Name} suspended ({p.BanFor(comp)} {(p.BanFor(comp) == 1 ? "match" : "matches")})");
            }
            if (items.Count == 0) return null;
            return string.Join(", ", items.Take(MaxNews)) + (items.Count > MaxNews ? $" +{items.Count - MaxNews} more" : "");
        }

        /// <summary>Son beş resmî maçın sonuçları eskiden yeniye ("W D L W W"); hazırlık maçı sayılmaz; maç yoksa boş.</summary>
        private static string Form(World world, int clubId)
        {
            var last = world.MatchesOf(clubId).Where(x => x.Played && x.Competition != CompetitionKind.Friendly).OrderByDescending(x => x.Date).Take(5).Reverse();
            return string.Join(" ", last.Select(x =>
            {
                int gf = x.HomeClubId == clubId ? x.HomeGoals : x.AwayGoals, ga = x.HomeClubId == clubId ? x.AwayGoals : x.HomeGoals;
                return gf > ga ? "W" : gf == ga ? "D" : "L";
            }));
        }

        /// <summary>Kulübün ligindeki sırası, puanı ve oynadığı maç sayısı (Premier League ya da Championship; puan, averaj, atılan gol, ad). Ligde değilse rank 0.</summary>
        private static (int rank, int pts, int played, CompetitionKind league) Standing(World world, int clubId)
        {
            Fixture fx; List<int> ids; CompetitionKind league;
            if (world.SuperLigClubIds.Contains(clubId)) { fx = world.Fixture; ids = world.SuperLigClubIds; league = CompetitionKind.SuperLig; }
            else if (world.ChampionshipClubIds.Contains(clubId) && world.ChampionshipFixture != null) { fx = world.ChampionshipFixture; ids = world.ChampionshipClubIds; league = CompetitionKind.Championship; }
            else return (0, 0, 0, CompetitionKind.Friendly);
            var t = ids.ToDictionary(id => id, id => (p: 0, gd: 0, gf: 0, n: 0));
            foreach (var x in fx.Matches)
            {
                if (!x.Played || !t.ContainsKey(x.HomeClubId) || !t.ContainsKey(x.AwayClubId)) continue;
                var h = t[x.HomeClubId]; var a = t[x.AwayClubId];
                int hp = x.HomeGoals > x.AwayGoals ? 3 : x.HomeGoals == x.AwayGoals ? 1 : 0, ap = x.AwayGoals > x.HomeGoals ? 3 : x.HomeGoals == x.AwayGoals ? 1 : 0;
                t[x.HomeClubId] = (h.p + hp, h.gd + x.HomeGoals - x.AwayGoals, h.gf + x.HomeGoals, h.n + 1);
                t[x.AwayClubId] = (a.p + ap, a.gd + x.AwayGoals - x.HomeGoals, a.gf + x.AwayGoals, a.n + 1);
            }
            var order = t.OrderByDescending(kv => kv.Value.p).ThenByDescending(kv => kv.Value.gd).ThenByDescending(kv => kv.Value.gf).ThenBy(kv => world.GetClub(kv.Key)?.Name).Select(kv => kv.Key).ToList();
            return (order.IndexOf(clubId) + 1, t[clubId].p, t[clubId].n, league);
        }

        private static string Ordinal(int n) => n + (n % 100 >= 11 && n % 100 <= 13 ? "th" : n % 10 == 1 ? "st" : n % 10 == 2 ? "nd" : n % 10 == 3 ? "rd" : "th");
    }
}
