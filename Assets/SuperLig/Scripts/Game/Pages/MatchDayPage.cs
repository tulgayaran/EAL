using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Maç günü (§11.15): günün bütün maçları FM'in Fixtures & Results düzeninde — saat, lig sıraları, amblemler, "v" kutusu; yarışmaya göre gruplu (önce kendi maçımın yarışması; grupta önce kendi maçım, sonra insan menajerlerin maçları), insan kulüpleri vurgulu, adlar tıklanır, her maçın seyircisi (sabah kesinleşir) — ve sağda ilgili ligin puan tablosu
    /// (kendi maçım lig / Championship ise o lig; değilse Premier League). Maç günü akışı: CONTINUE → bu sayfa → CONTINUE → Tactics (maç kadrosu ve WIN BONUS — maçtan önceki son ekran; başlığındaki ‹ MATCH DAY düğmesi
    /// buraya döndürür, akış adımı değişmez) → GO TO MATCH (çevrimiçi oyunda herkes basınca maç ekranları birlikte açılır). Menüde yalnızca maç olan günlerde görünür.
    /// </summary>
    public sealed class MatchDayPage : Page
    {
        public override string Id => "matchday";
        public override string Title => "Match Day";
        public override string Icon => "⚽";

        public override VisualElement Build(string tab)
        {
            var audio = MatchAudio.Ensure();   // maç sesleri ve yarışma müziği maç günü sayfası açılırken yüklenmeye başlar: maç ekranı açıldığında müzik gecikmeden çalar
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1;
            var today = World.Calendar.Today; var club = MyClub;
            var matches = Session.MainMatchesOn(today).Where(m => !m.Played).ToList();
            var mine = club == null ? null : matches.FirstOrDefault(m => m.HomeClubId == club.Id || m.AwayClubId == club.Id);
            if (mine != null) audio?.PreloadIntro(MatchAudio.IntroMusicName(mine.Competition));   // günün maçının seremoni müziği (yarışmaya göre)

            var head = new VisualElement(); head.AddToClassList("row"); head.style.alignItems = Align.Center; head.style.marginBottom = 6;
            var title = new Label($"MATCH DAY — {today.ToString("dddd d MMMM yyyy", Ui).ToUpperInvariant()}"); title.AddToClassList("page-title"); title.style.marginBottom = 0; title.style.marginRight = 14; head.Add(title);
            if (mine != null)
            {
                var opp = World.GetClub(mine.HomeClubId == club.Id ? mine.AwayClubId : mine.HomeClubId);
                var info = new Label($"{GameSession.CompetitionLabel(mine.Competition)}  ·  {(mine.HomeClubId == club.Id ? "v" : "at")} {opp?.DisplayName}  ·  {(mine.HomeClubId == club.Id ? "HOME" : "AWAY")}" + (mine.Attendance > 0 ? $"  ·  Attendance {mine.Attendance:N0}" : "")); info.AddToClassList("muted"); head.Add(CompLogos.Prefix(mine.Competition, info, 18));   // seyirci sabah kesinleşir (Sim.Attendance); başta yarışmanın logosu
            }
            page.Add(head);
            if (matches.Count == 0) { page.Add(Placeholder("No matches today.")); return page; }

            var body = new VisualElement(); body.AddToClassList("row"); body.style.flexGrow = 1; body.style.alignItems = Align.FlexStart;

            // Sol: günün maçları FM'in Fixtures & Results düzeninde — saat rozeti · ev sahibinin sırası · ev sahibi + amblem · "v" kutusu · amblem + deplasman · deplasmanın sırası · seyirci; yarışmaya göre
            // (kendi maçımın yarışması en üstte); kendi maçım en üstte, ad sırası. Liste kalan eni alır, sağda puan tablosu
            var left = new VisualElement(); left.style.flexGrow = 1; left.style.flexBasis = 0; left.style.alignSelf = Align.Stretch; left.style.marginRight = 10;
            var plTable = LeagueTable.Compute(World, club?.Id ?? -1);
            var chTable = World.ChampionshipFixture != null ? LeagueTable.Compute(World, club?.Id ?? -1, World.ChampionshipClubs, World.ChampionshipFixture.Matches) : null;
            string PosOf(int id) { var r = plTable.FirstOrDefault(x => x.ClubId == id) ?? chTable?.FirstOrDefault(x => x.ClubId == id); return r == null ? "" : Ordinal(r.Rank); }
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.style.flexGrow = 1;
            var order = new List<CompetitionKind> { CompetitionKind.SuperLig, CompetitionKind.ChampionsLeague, CompetitionKind.EuropaLeague, CompetitionKind.FaCup, CompetitionKind.LeagueCup, CompetitionKind.CommunityShield, CompetitionKind.Championship, CompetitionKind.Friendly };
            if (mine != null) { order.Remove(mine.Competition); order.Insert(0, mine.Competition); }
            foreach (var kind in order)
            {
                var list = matches.Where(m => m.Competition == kind).OrderBy(m => mine != null && m == mine ? 0 : 1).ThenBy(m => LatestScoresPage.ListRank(World, m)).ThenBy(m => World.GetClub(m.HomeClubId)?.DisplayName).ToList();   // kendi maçım, insan menajerlerin maçları (her yarışmada), sonra ev sahibinin adına göre
                if (list.Count == 0) continue;
                var w = Widget($"{GameSession.CompetitionLabel(kind).ToUpperInvariant()}  ·  {list.Count} {(list.Count == 1 ? "MATCH" : "MATCHES")}", out var wb, 0f); w.style.marginRight = 0; CompLogos.WidgetIcon(w, kind);   // başlıkta yarışmanın logosu
                foreach (var m in list)
                {
                    var h = World.GetClub(m.HomeClubId); var a = World.GetClub(m.AwayClubId);
                    var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("fx-row"); row.AddToClassList("md-row"); if (mine != null && m == mine) row.AddToClassList("md-mine");
                    var time = new Label(m.IsLeague ? "15:00" : "20:00"); time.AddToClassList("md-time"); row.Add(time);
                    var hp = new Label(PosOf(m.HomeClubId)); hp.AddToClassList("md-pos"); hp.AddToClassList("home"); row.Add(hp);
                    var hl = ClubLogos.NameWithLogo(h, h?.DisplayName, 26, true, "fx-home"); Mark(hl.Q<Label>(), h); row.Add(hl);
                    var sc = new Label("v"); sc.AddToClassList("md-v"); row.Add(sc);
                    var al = ClubLogos.NameWithLogo(a, a?.DisplayName, 26, false, "fx-away"); Mark(al.Q<Label>(), a); row.Add(al);
                    var ap = new Label(PosOf(m.AwayClubId)); ap.AddToClassList("md-pos"); ap.AddToClassList("away"); row.Add(ap);
                    var att = new Label(m.Attendance > 0 ? m.Attendance.ToString("N0") : ""); att.AddToClassList("fx-att"); att.tooltip = "Attendance"; row.Add(att);
                    var note = new Label(h != null && a != null && (h.IsHuman || a.IsHuman) ? (h.IsHuman && a.IsHuman ? "manager v manager" : "manager") : ""); note.AddToClassList("fx-note"); row.Add(note);
                    wb.Add(row);
                }
                scroll.Add(w);
            }
            left.Add(scroll);
            body.Add(left);

            // Sağ: kendi maçımın yarışmasının puan tablosu (LeagueTable.ForDay: lig, Championship ya da Avrupa kupasının lig evresi; değilse Premier League). WIN BONUS Tactics sayfasındadır (GO TO MATCH'ten önceki son ekran)
            var right = new VisualElement(); right.style.width = LeagueTable.PanelWidth; right.style.flexShrink = 0;   // tam tablo sığar (LATEST SCORES ile aynı düzen)
            right.style.alignSelf = Align.Stretch;
            var (ttl, euro, tClubs, tMatches) = LeagueTable.ForDay(World, mine);   // kendi maçımın yarışması: lig, Championship ya da Avrupa kupasının lig evresi (eskiden Avrupa günü de Premier League)
            var tw = Widget(ttl, out var tb, 0f); tw.style.marginRight = 0; tw.style.flexShrink = 1; tw.style.maxHeight = Length.Percent(100); tb.style.flexShrink = 1;
            CompLogos.WidgetIcon(tw, euro != null ? euro.Kind : mine != null && mine.Competition == CompetitionKind.Championship ? CompetitionKind.Championship : CompetitionKind.SuperLig);   // tablonun yarışmasının logosu
            var tsv = new ScrollView(ScrollViewMode.Vertical); tsv.style.flexShrink = 1; tb.Add(tsv);   // Avrupa lig evresi 36 satır: kayar
            tsv.Add(euro != null ? EuroTable.Build(World, euro, club?.Id ?? -1, false, null, fill: true) : LeagueTable.Build(World, club?.Id ?? -1, false, tClubs, tMatches, 0, fill: true));
            right.Add(tw);
            body.Add(right);
            page.Add(body);
            return page;
        }

        private static string Ordinal(int n) => n + (n % 100 >= 11 && n % 100 <= 13 ? "th" : n % 10 == 1 ? "st" : n % 10 == 2 ? "nd" : n % 10 == 3 ? "rd" : "th");

        private void Mark(VisualElement l, Club c)
        {
            if (l == null || c == null) return;
            if (c.IsHuman) l.AddToClassList("human");
            if (MyClub != null && c.Id == MyClub.Id) l.AddToClassList("mine");
            l.AddToClassList("link"); l.pickingMode = PickingMode.Position; var cc = c; l.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(cc));
        }
    }
}
