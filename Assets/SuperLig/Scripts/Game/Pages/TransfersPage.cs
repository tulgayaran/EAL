using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// TRANSFERS › Transfer Centre: üstte transfer penceresi durumu (OPEN / CLOSED, kapanış ya da açılış tarihi) ve transfer bütçesi; solda TRANSFER ACTIVITY —
    /// benim teklif görüşmelerim ve satışlarım (World.Deals, en yeni üstte): oyuncu, mevki, kulüp (satışta "→ alıcı"), bonservis + maaş, durum (TALKS tur/sabır · AGREED katılım tarihi · JOINED · WITHDRAWN · OVER; satışta teklif / sold / received / turned down),
    /// satıra tıklayınca oyuncunun Contract sekmesi (teklif kartı). Sağda KISA LİSTE (oyuncu sayfasındaki Add to shortlist ile; ✕ ile çıkarılır, ad tıklanınca oyuncu).
    /// Kuruluş sezonunda yaz penceresi yoktur: oyun açılınca pencere KAPALI görünür ve 1 Ocak'taki açılış yazılır; teklif pencere kapalıyken de yapılır. Clauses sekmesi madde sistemiyle gelecek.
    /// </summary>
    public sealed class TransfersPage : Page
    {
        public override string Id => "transfers";
        public override string Title => "Transfers";
        public override string Icon => "⇄";
        public override IReadOnlyList<string> Tabs => new[] { "Transfer Centre", "Clauses" };
        private readonly PlayerFilter _filter = new PlayerFilter();   // kısa liste FILTER penceresi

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

            // Sol: transfer hareketleri — benim görüşmelerim (en yeni üstte)
            var act = Panel("TRANSFER ACTIVITY", out var ab); act.style.flexGrow = 1; act.style.flexBasis = 0; act.style.marginRight = 10;
            var deals = club == null ? new List<TransferDeal>() : World.Deals.Where(d => d.Seat == Boot.LocalSeat).OrderByDescending(d => d.Active).ThenByDescending(d => d.Id).ToList();
            if (deals.Count == 0) ab.Add(Muted("No transfer activity — open a player's page and use MAKE AN OFFER (their players) or TRANSFER LIST (yours) on the Contract tab. Deals are struck while the window is closed; players move when it opens."));
            else
            {
                var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.style.flexGrow = 1; scroll.style.minHeight = 0;
                var hdr = new VisualElement(); hdr.AddToClassList("row"); hdr.AddToClassList("auc-row"); hdr.AddToClassList("auc-hdr");
                hdr.Add(Cell("PLAYER", "auc-name")); hdr.Add(Cell("POS", "auc-pos")); hdr.Add(Cell("CLUB", "auc-club")); hdr.Add(Cell("STATUS", "auc-act"));
                scroll.Add(hdr);
                foreach (var d in deals)
                {
                    var p = World.GetPlayer(d.PlayerId); if (p == null) continue;
                    var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("auc-row");
                    if (!d.Active) row.AddToClassList("closed");
                    row.RegisterCallback<ClickEvent>(_ => UIShell.Instance.Open(new PlayerPage(p), "Contract"));
                    var nm = Cell(p.Name, "auc-name"); nm.AddToClassList("link"); row.Add(nm);
                    var pos = Cell(p.Position.ToString(), "auc-pos"); pos.AddToClassList(PosClass(p.Position)); row.Add(pos);
                    row.Add(Cell(d.Sale ? "→ " + (World.GetClub(d.BuyerClubId)?.Name ?? "—") : d.SellerClubId.HasValue ? World.GetClub(d.SellerClubId.Value)?.Name ?? "—" : "Free agent", "auc-club"));   // satışta alıcı kulüp (ok işaretli)
                    var n = d.Talks;
                    string status = d.Sale ? d.Status switch
                    {
                        DealStatus.Talks => $"offer {Money.Format(d.Fee)} — answer in your inbox",
                        DealStatus.Agreed => $"✓ sold for {Money.Format(d.Fee)} · leaves {d.CompletesOn?.ToString("d MMMM", Ui)}",
                        DealStatus.Completed => $"✓ sold {d.CompletesOn?.ToString("d MMMM", Ui)} · {Money.Format(d.Fee)} received",
                        _ => "✗ offer turned down",
                    } : d.Status switch
                    {
                        DealStatus.Talks => n == null || n.Round == 0 ? $"talks open · their terms {Money.Format(n?.CounterFee ?? 0)} + {Money.Format(n?.CounterWage ?? 0)} p/a"
                                                                     : $"round {n.Round} · " + (n.CounterFee > 0 ? $"club wants {Money.Format(n.CounterFee)}" : "fee ok") + " · " + (n.CounterWage > 0 ? $"player asks {Money.Format(n.CounterWage)}" : "wage ok") + $" · patience {n.Mood}%",
                        DealStatus.Agreed => $"✓ agreed {Money.Format(d.Fee)} + {Money.Format(d.Wage)} p/a · {d.Years} yrs · joins {d.CompletesOn?.ToString("d MMMM", Ui)}",
                        DealStatus.Completed => $"✓ joined {d.CompletesOn?.ToString("d MMMM", Ui)} · {Money.Format(d.Fee)} + {Money.Format(d.Wage)} p/a · {d.Years} yrs",
                        DealStatus.Failed => "✗ talks over — agent walked away",
                        _ => n != null && n.Status == NegotiationStatus.Dropped ? "withdrawn" : "✗ agreed terms with another club",
                    };
                    var sc = Cell(status, "auc-act");
                    sc.style.color = d.Status == DealStatus.Agreed || d.Status == DealStatus.Completed ? AttrHigh : d.Status == DealStatus.Talks ? AttrMid : AttrLow;
                    row.Add(sc);
                    scroll.Add(row);
                }
                ab.Add(scroll);
            }
            body.Add(act);

            // Sağ: kısa liste
            var sl = Panel("SHORTLIST", out var sb); sl.style.flexGrow = 1.4f; sl.style.flexBasis = 0; sl.style.marginRight = 0;
            var all = club == null ? new List<Player>() : club.ShortlistIds.Select(World.GetPlayer).Where(p => p != null).OrderByDescending(p => p.Value).ThenBy(p => p.Name).ToList();
            var rows = _filter.Apply(all);
            if (all.Count > 0) { var ft = new VisualElement(); ft.AddToClassList("row"); ft.AddToClassList("tools"); ft.Add(Muted($"{rows.Count} of {all.Count}")); var fsp = new VisualElement(); fsp.AddToClassList("grow"); ft.Add(fsp); ft.Add(_filter.MakeButton(() => UIShell.Instance.Rebuild())); sb.Add(ft); }
            if (all.Count == 0) sb.Add(Muted("Your shortlist is empty — use ADD TO SHORTLIST on a player's Contract tab."));
            else if (rows.Count == 0) sb.Add(Muted("No shortlisted player matches the filter."));
            else
            {
                var cols = new Columns();
                cols.Add(RemoveCol(rows));
                cols.Add(PlayerCols.NameSub(rows, p => $"{p.Age}-year-old {PositionFormat.LongName(p.Position).ToLowerInvariant()}", 200));   // Scouting ile aynı satır
                cols.Add(PlayerCols.PosMapCol(rows));
                cols.Add(SquadPage.TextCol(rows, "pos", "POSITION", 110, p => PositionFormat.Fm(p.Position, p.AltPositions)));
                cols.Add(SquadPage.TextCol(rows, "age", "AGE", 44, p => p.Age.ToString(), center: true));
                cols.Add(PlayerCols.Ca(rows));
                cols.Add(PlayerCols.Pa(rows));
                PlayerCols.AddMoneyCols(cols, rows);   // VALUE € · WAGE P/A € · 1Y COST € (€ yalnız başlıkta)
                cols.Add(SquadPage.TextCol(rows, "club", "CLUB", 170, p => p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).Name : "Free agent", p => "dim"));
                cols.Add(PlayerCols.Info(rows));
                var lv = SquadPage.MakeList(rows, cols, openOnClick: false, rowHeight: PlayerCols.MapRowHeight);
                lv.style.flexGrow = 1;
                sb.Add(lv);
            }
            body.Add(sl);
            page.Add(body);
            return page;
        }

        private static Label Cell(string text, string cls) { var l = new Label(text); l.AddToClassList("auc-cell"); l.AddToClassList(cls); return l; }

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
