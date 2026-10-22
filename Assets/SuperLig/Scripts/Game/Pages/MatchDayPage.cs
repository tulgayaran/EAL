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
    /// Maç günü (§11.15): günün bütün maçları FM'in Fixtures & Results düzeninde — saat, lig sıraları, amblemler, "v" kutusu; yarışmaya göre gruplu (önce kendi maçımın yarışması), insan kulüpleri vurgulu, adlar tıklanır, her maçın seyircisi (sabah kesinleşir) — ve sağda ilgili ligin puan tablosu
    /// (kendi maçım lig / Championship ise o lig; değilse Premier League) ile WIN BONUS kutusu. Maç günü akışı: CONTINUE → bu sayfa → CONTINUE → Tactics (maç kadrosu; başlığındaki ‹ MATCH DAY düğmesi
    /// buraya döndürür, akış adımı değişmez) → GO TO MATCH (çevrimiçi oyunda herkes basınca maç ekranları birlikte açılır). Menüde yalnızca maç olan günlerde görünür.
    /// </summary>
    public sealed class MatchDayPage : Page
    {
        public override string Id => "matchday";
        public override string Title => "Match Day";
        public override string Icon => "⚽";

        public override VisualElement Build(string tab)
        {
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1;
            var today = World.Calendar.Today; var club = MyClub;
            var matches = Session.MatchesOn(today).Where(m => !m.Played).ToList();
            var mine = club == null ? null : matches.FirstOrDefault(m => m.HomeClubId == club.Id || m.AwayClubId == club.Id);

            var head = new VisualElement(); head.AddToClassList("row"); head.style.alignItems = Align.Center; head.style.marginBottom = 6;
            var title = new Label($"MATCH DAY — {today.ToString("dddd d MMMM yyyy", Ui).ToUpperInvariant()}"); title.AddToClassList("page-title"); title.style.marginBottom = 0; title.style.marginRight = 14; head.Add(title);
            if (mine != null)
            {
                var opp = World.GetClub(mine.HomeClubId == club.Id ? mine.AwayClubId : mine.HomeClubId);
                var info = new Label($"{GameSession.CompetitionLabel(mine.Competition)}  ·  {(mine.HomeClubId == club.Id ? "v" : "at")} {opp?.Name}  ·  {(mine.HomeClubId == club.Id ? "HOME" : "AWAY")}" + (mine.Attendance > 0 ? $"  ·  Attendance {mine.Attendance:N0}" : "")); info.AddToClassList("muted"); head.Add(info);   // seyirci sabah kesinleşir (Sim.Attendance)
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
            var order = new List<CompetitionKind> { CompetitionKind.SuperLig, CompetitionKind.ChampionsLeague, CompetitionKind.EuropaLeague, CompetitionKind.FaCup, CompetitionKind.Championship, CompetitionKind.Friendly };
            if (mine != null) { order.Remove(mine.Competition); order.Insert(0, mine.Competition); }
            foreach (var kind in order)
            {
                var list = matches.Where(m => m.Competition == kind).OrderBy(m => mine != null && m == mine ? 0 : 1).ThenBy(m => World.GetClub(m.HomeClubId)?.Name).ToList();
                if (list.Count == 0) continue;
                var w = Widget($"{GameSession.CompetitionLabel(kind).ToUpperInvariant()}  ·  {list.Count} {(list.Count == 1 ? "MATCH" : "MATCHES")}", out var wb, 0f); w.style.marginRight = 0;
                foreach (var m in list)
                {
                    var h = World.GetClub(m.HomeClubId); var a = World.GetClub(m.AwayClubId);
                    var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("fx-row"); row.AddToClassList("md-row"); if (mine != null && m == mine) row.AddToClassList("md-mine");
                    var time = new Label(m.IsLeague ? "15:00" : "20:00"); time.AddToClassList("md-time"); row.Add(time);
                    var hp = new Label(PosOf(m.HomeClubId)); hp.AddToClassList("md-pos"); hp.AddToClassList("home"); row.Add(hp);
                    var hl = ClubLogos.NameWithLogo(h, h?.Name, 26, true, "fx-home"); Mark(hl.Q<Label>(), h); row.Add(hl);
                    var sc = new Label("v"); sc.AddToClassList("md-v"); row.Add(sc);
                    var al = ClubLogos.NameWithLogo(a, a?.Name, 26, false, "fx-away"); Mark(al.Q<Label>(), a); row.Add(al);
                    var ap = new Label(PosOf(m.AwayClubId)); ap.AddToClassList("md-pos"); ap.AddToClassList("away"); row.Add(ap);
                    var att = new Label(m.Attendance > 0 ? m.Attendance.ToString("N0") : ""); att.AddToClassList("fx-att"); att.tooltip = "Attendance"; row.Add(att);
                    var note = new Label(h != null && a != null && (h.IsHuman || a.IsHuman) ? (h.IsHuman && a.IsHuman ? "manager v manager" : "manager") : ""); note.AddToClassList("fx-note"); row.Add(note);
                    wb.Add(row);
                }
                scroll.Add(w);
            }
            left.Add(scroll);
            body.Add(left);

            // Sağ: ilgili ligin puan tablosu (kendi maçım lig / Championship ise o lig; değilse Premier League) + maç günü adımları
            var right = new VisualElement(); right.style.width = 520; right.style.flexShrink = 0;
            bool champ = mine != null && mine.Competition == CompetitionKind.Championship && World.ChampionshipFixture != null;
            var tw = Widget(champ ? "CHAMPIONSHIP TABLE" : "PREMIER LEAGUE TABLE", out var tb, 0f); tw.style.marginRight = 0;
            tb.Add(champ ? LeagueTable.Build(World, club?.Id ?? -1, false, World.ChampionshipClubs, World.ChampionshipFixture.Matches, 0) : LeagueTable.Build(World, club?.Id ?? -1, false));
            right.Add(tw);
            if (mine != null) { var bw = BonusWidget(club, mine); bw.style.marginTop = 8; right.Add(bw); }
            body.Add(right);
            page.Add(body);
            return page;
        }

        private static string Ordinal(int n) => n + (n % 100 >= 11 && n % 100 <= 13 ? "th" : n % 10 == 1 ? "st" : n % 10 == 2 ? "nd" : n % 10 == 3 ? "rd" : "th");

        private string _bonusText = "";

        /// <summary>WIN BONUS: bu maç için takıma vadedilen toplam para (MatchBonusCommand) — tutar kutusu, kısa yol düğmeleri (€250K · €500K · €1M · €2M; yönetimin üst sınırını aşanlar kapalı), SET ve NONE; GO TO MATCH'ten sonra kilitlenir. Üst sınır GameSession.BonusCap (kasa ve sezon kârına göre, en az €250K).
        /// Kazanılırsa maç sonunda Bonuses kalemiyle kasadan düşer; motordaki etkisi gösterilmez.</summary>
        private VisualElement BonusWidget(Club club, Match m)
        {
            var w = Widget("WIN BONUS", out var body, 0f); w.style.marginRight = 0;
            long cur = m.HomeClubId == club.Id ? m.HomeBonus : m.AwayBonus; long cap = Session.BonusCap(club);
            bool locked = Session.MatchReady(Boot.LocalSeat);
            body.Add(Line(cur > 0 ? $"Promised to the squad for this match: {Money.Format(cur)}" : "No bonus promised for this match.", "hdr-strong"));
            body.Add(Line($"Board limit {Money.Format(cap)}  ·  paid from the transfer budget if you win; nothing on a draw or a defeat.", "muted"));
            if (locked) { body.Add(Line("Locked — the squad is already on its way to the match.", "muted")); return w; }
            var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center; row.style.marginTop = 6;
            var tf = new TextField { value = _bonusText }; tf.AddToClassList("draft-search"); tf.style.width = 120; tf.tooltip = "Total bonus, e.g. 500K or 1.5M";
            tf.RegisterValueChangedCallback(e => _bonusText = e.newValue); row.Add(tf);
            void Send(long v)
            {
                var r = Boot.Send(new MatchBonusCommand { Amount = v });
                UIShell.Instance.Toast(r.Message);
                if (r.Ok) _bonusText = "";
                UIShell.Instance.Rebuild();
            }
            var set = new Button(() => { long v = ParseMoney(_bonusText); if (v <= 0) { UIShell.Instance.Toast("Enter an amount"); return; } Send(v); }) { text = "SET  ▶" }; set.AddToClassList("tool-btn"); row.Add(set);
            var none = new Button(() => Send(0)) { text = "NONE" }; none.AddToClassList("tool-btn"); none.SetEnabled(cur > 0); row.Add(none);
            body.Add(row);
            var quick = new VisualElement(); quick.AddToClassList("row"); quick.style.marginTop = 6;
            int qi = 0;
            foreach (long v in new[] { 250_000L, 500_000L, 1_000_000L, 2_000_000L })
            {
                var b = new Button(() => Send(v)) { text = Money.Format(v) }; b.AddToClassList("tool-btn"); b.EnableInClassList("active", cur == v); if (qi++ == 0) b.style.marginLeft = 0; b.SetEnabled(v <= cap); quick.Add(b);
            }
            body.Add(quick);
            return w;
        }

        private void Mark(VisualElement l, Club c)
        {
            if (l == null || c == null) return;
            if (c.IsHuman) l.AddToClassList("human");
            if (MyClub != null && c.Id == MyClub.Id) l.AddToClassList("mine");
            l.AddToClassList("link"); l.pickingMode = PickingMode.Position; var cc = c; l.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(cc));
        }
    }
}
