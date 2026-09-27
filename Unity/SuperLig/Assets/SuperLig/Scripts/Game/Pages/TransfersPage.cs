using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// TRANSFERS › Transfer Centre: üstte transfer penceresi durumu (OPEN / CLOSED, kapanış ya da açılış tarihi) ve transfer bütçesi; solda transfer hareketleri
    /// (teklif/karşı teklif sistemi gelince dolar; şimdilik boş), sağda KISA LİSTE (oyuncu sayfasındaki ACTIONS › Add to shortlist ile; ✕ ile çıkarılır, ad tıklanınca oyuncu).
    /// Kuruluş sezonunda yaz penceresi yoktur: oyun açılınca pencere KAPALI görünür ve 1 Ocak'taki açılış yazılır. Clauses sekmesi madde sistemiyle gelecek.
    /// </summary>
    public sealed class TransfersPage : Page
    {
        public override string Id => "transfers";
        public override string Title => "Transfers";
        public override string Icon => "⇄";
        public override IReadOnlyList<string> Tabs => new[] { "Transfer Centre", "Clauses" };

        public override VisualElement Build(string tab)
        {
            if (tab == "Clauses") return Placeholder("Clauses — the clause system (sell-on, option, instalments) comes with the transfer decision");
            var club = MyClub;
            var page = new VisualElement(); page.AddToClassList("page");
            var tw = World.Calendar.TransferWindow(World.Calendar.Today);

            // Başlık şeridi: pencere durumu + tarih; sağda transfer bütçesi
            var head = new VisualElement(); head.AddToClassList("row"); head.AddToClassList("tools"); head.style.alignItems = Align.Center;
            var title = new Label("TRANSFER CENTRE"); title.AddToClassList("page-title"); title.style.marginBottom = 0; title.style.marginRight = 14; head.Add(title);
            var chip = new Label(tw.open ? "TRANSFER WINDOW · OPEN" : "TRANSFER WINDOW · CLOSED"); chip.AddToClassList("neg-tag"); chip.AddToClassList(tw.open ? "deal" : "over"); head.Add(chip);
            string when = tw.open
                ? (tw.closes.HasValue ? $"closes {tw.closes.Value.ToString("d MMMM yyyy", Ui)}  ({Days(tw.closes.Value)})" : "")
                : (tw.opens.HasValue ? $"opens {tw.opens.Value.ToString("d MMMM yyyy", Ui)}  ({Days(tw.opens.Value)})" : "no window scheduled");
            var wl = new Label(when); wl.AddToClassList("hdr-strong"); head.Add(wl);
            // Kuruluş sezonu: yaz penceresi yok (kadrolar draft'la kuruldu) — kışa kadar kapalı olduğunu not düş
            bool firstSeasonNoSummer = !tw.open && World.Calendar.Season == 1 && tw.opens.HasValue && tw.opens.Value.Month == 1;
            if (firstSeasonNoSummer) { var note = new Label("new game · first season: squads were built in the draft, no summer window"); note.AddToClassList("muted"); note.style.marginLeft = 12; head.Add(note); }
            var sp = new VisualElement(); sp.AddToClassList("grow"); head.Add(sp);
            if (club != null)
            {
                var bl = new Label("TRANSFER BUDGET"); bl.AddToClassList("panel-title"); bl.style.marginBottom = 0; bl.style.marginRight = 8; head.Add(bl);
                var bv = new Label(Money.Format(club.TransferBudget)); bv.AddToClassList("budget-big"); head.Add(bv);
            }
            page.Add(head);

            var body = new VisualElement(); body.AddToClassList("row"); body.style.flexGrow = 1;

            // Sol: transfer hareketleri (şimdilik boş)
            var act = Panel("TRANSFER ACTIVITY", out var ab); act.style.flexGrow = 1; act.style.flexBasis = 0; act.style.marginRight = 10;
            ab.Add(Muted(tw.open ? "No transfer activity." : $"No transfer activity — the window is closed{(tw.opens.HasValue ? " until " + tw.opens.Value.ToString("d MMMM", Ui) : "")}."));
            body.Add(act);

            // Sağ: kısa liste
            var sl = Panel("SHORTLIST", out var sb); sl.style.flexGrow = 1.4f; sl.style.flexBasis = 0; sl.style.marginRight = 0;
            var rows = club == null ? new List<Player>() : club.ShortlistIds.Select(World.GetPlayer).Where(p => p != null).OrderByDescending(p => p.Value).ThenBy(p => p.Name).ToList();
            if (rows.Count == 0) sb.Add(Muted("Your shortlist is empty — use ACTIONS › Add to shortlist on a player's page."));
            else
            {
                var cols = new Columns();
                cols.Add(RemoveCol(rows));
                cols.Add(PlayerCols.Name(rows, 200));
                cols.Add(SquadPage.TextCol(rows, "pos", "POSITION", 110, p => PositionFormat.Fm(p.Position, p.AltPositions)));
                cols.Add(SquadPage.TextCol(rows, "age", "AGE", 44, p => p.Age.ToString(), center: true));
                cols.Add(PlayerCols.Ca(rows));
                cols.Add(PlayerCols.Pa(rows));
                cols.Add(SquadPage.TextCol(rows, "val", "VALUE", 76, p => Money.Format(p.Value), p => "num", center: true));
                cols.Add(SquadPage.TextCol(rows, "wage", "WAGE P/A", 88, p => Money.Format(p.Wage), p => "num", center: true));
                cols.Add(SquadPage.TextCol(rows, "club", "CLUB", 170, p => p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).Name : "Free agent", p => "dim"));
                cols.Add(PlayerCols.Info(rows));
                var lv = SquadPage.MakeList(rows, cols, openOnClick: false);
                lv.style.flexGrow = 1;
                sb.Add(lv);
            }
            body.Add(sl);
            page.Add(body);
            return page;
        }

        private string Days(DateTime d)
        {
            int n = (d.Date - World.Calendar.Today.Date).Days;
            return n <= 0 ? "today" : n == 1 ? "tomorrow" : $"in {n} days";
        }

        /// <summary>✕ sütunu: kısa listeden çıkarır (ShortlistCommand Add=false).</summary>
        private Column RemoveCol(List<Player> rows)
        {
            var c = new Column { name = "rm", title = "", width = 34, resizable = false, sortable = false }; SquadPage.LeftHeader(c);
            c.makeCell = () =>
            {
                var b = new Button { text = "✕", tooltip = "Remove from shortlist" }; b.AddToClassList("draft-btn"); b.AddToClassList("remove"); b.style.width = 26; b.style.paddingLeft = 0; b.style.paddingRight = 0;
                b.clicked += () =>
                {
                    if (!(b.userData is Player p)) return;
                    var r = Boot.Send(new ShortlistCommand { PlayerId = p.Id, Add = false });
                    UIShell.Instance.Toast(r.Message);
                    UIShell.Instance.Rebuild();
                };
                return b;
            };
            c.bindCell = (e, i) => { ((Button)e).userData = rows[i]; };
            return c;
        }
    }
}
