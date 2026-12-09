using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Açık artırma öncesi ARA SAYFA (toplantı kararı 2026-09-21; `DraftStage.AuctionPrep`): listeler gelince çakışan oyuncular (birden çok listede) burada
    /// gösterilir ve her menajere TEK TEK kredi sorulur — toplam limit başlangıç bütçesinin %LoanMaxPct'i (€85M), kalan limit kadar; kredi anında
    /// transfer bütçesine (kasaya) girer, geri ödeme/faiz finans sistemiyle. Herkes yanıtlayınca açık artırma açılır (sıcak koltukta sıradaki yanıtlamamış menajere devir).
    /// Her açık artırmada (2., 3. liste turu) yeniden sorulur.
    /// </summary>
    public sealed class AuctionPrepPage : Page
    {
        public override string Id => "auction-prep";
        public override string Title => "Auction";
        public override string Icon => "⚖";

        private string _amount = ""; private int _term;   // kredi vadesi (ay; 0 = varsayılan)

        public override VisualElement Build(string tab)
        {
            var d = World.Draft; int seat = Boot.LocalSeat; var st = d.Seats[seat]; var club = MyClub; var c = GameConfig.Current;
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1;
            if (!d.Active || d.Stage != DraftStage.AuctionPrep || st == null) { page.Add(Placeholder("No auction is being prepared.")); return page; }

            int mine = d.Auction.Count(a => a.Bidders.Contains(seat));
            var head = new VisualElement(); head.AddToClassList("row"); head.style.alignItems = Align.Center; head.style.marginBottom = 6;
            var title = new Label($"AUCTION AHEAD — ROUND {d.ListRound}"); title.AddToClassList("page-title"); title.style.marginBottom = 0; title.style.marginRight = 14; head.Add(title);
            var info = new Label($"{d.Auction.Count} players are on more than one list — {mine} of them on yours (listed below). They will be auctioned one by one, most valuable first. Before the bidding starts, every manager answers the loan question below.");
            info.AddToClassList("muted"); head.Add(info);
            page.Add(head);

            // Ana sütun: üstte bu ana kadar imzalananlar (liste — çekişmesiz ön seçimler, herkes listesini gönderince açık artırmadan hemen önce imzalanır; önceki turların açık artırma kazançları),
            // altında bu menajerin listesindeki çekişmeli oyuncular; sağ sütunda yalnız kredi sorusu
            var body = new VisualElement(); body.AddToClassList("row"); body.style.flexGrow = 1;
            var left = new VisualElement(); left.style.flexGrow = 1; left.style.flexBasis = 0; left.style.minWidth = 0; left.style.marginRight = 10;
            left.Add(SignedList(seat));
            left.Add(ContestedList(seat));
            body.Add(left);
            var right = new VisualElement(); right.style.width = 340; right.style.flexShrink = 0;
            right.Add(LoanPanel(st, club));
            body.Add(right);
            page.Add(body);
            return page;
        }

        /// <summary>İmzalananlar listesi (ana sütunun üstünde): önceki turların açık artırma kazançları (✓ auction); sütunlar çekişmeli listeyle aynı düzende (oyuncu, mevki, yaş, uyruk, bonservis, maaş,
        /// 1 yıllık maliyet, nasıl). Çekişmesiz oyuncular (scout listesinden ya da arayarak eklenen) burada yoktur — onlar draft'ın en sonunda imza sayfasında imzalanır.</summary>
        private VisualElement SignedList(int seat)
        {
            var d = World.Draft;
            var mine = d.Transfers.Where(t => t.Seat == seat).Select(t => (t, p: World.GetPlayer(t.PlayerId))).Where(x => x.p != null).ToList();
            var w = Widget("SIGNED SO FAR", out var body, 0f); w.style.marginBottom = 10; w.style.flexShrink = 0;
            if (mine.Count == 0) { body.Add(Muted("Nothing signed yet. Uncontested players are signed at the end of the draft.")); return w; }
            long fees = mine.Sum(x => x.t.Fee), wages = mine.Sum(x => x.p.Wage);
            body.Add(Line($"{mine.Count} signed · total {Money.Format(fees + wages)}", "hdr-strong"));   // toplam: bonservis + ilk yıl maaşı (ayrıntı satırlarda)
            var left = Line($"Transfer budget left: {Money.Format(Session.DraftSpendable(seat))}", "hdr-strong"); left.style.color = AttrHigh; left.style.marginBottom = 4; body.Add(left);   // kasa − imzalananların ilk yıl maaşı (bonservis kasadan zaten düştü)
            var scroll = new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden }; scroll.style.maxHeight = 250;   // ~7 satır; fazlası kayar, çekişmeli liste aşağıda görünür kalır
            var hdr = new VisualElement(); hdr.AddToClassList("row"); hdr.AddToClassList("auc-row"); hdr.AddToClassList("auc-hdr");
            hdr.Add(Cell("PLAYER", "auc-name")); hdr.Add(Cell("POS", "auc-pos")); hdr.Add(Cell("AGE", "auc-age")); hdr.Add(Cell("NAT", "auc-nat")); hdr.Add(Cell("FEE", "auc-num")); hdr.Add(Cell("WAGE P/A", "auc-num")); hdr.Add(Cell("1Y COST", "auc-num")); hdr.Add(Cell("SIGNED", "auc-club"));
            body.Add(hdr);
            foreach (var (t, p) in mine.OrderByDescending(x => x.t.Fee + x.p.Wage))
            {
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("auc-row");
                var n = Cell(PlayerCols.NameRet(p), "auc-name"); PlayerCols.MarkRet(n, null, p); n.AddToClassList("link"); var pp = p; n.RegisterCallback<ClickEvent>(_ => OpenPlayer(pp)); row.Add(n); PlayerMenu.AttachArea(row, pp);
                var pos = Cell(p.Position.ToString(), "auc-pos"); pos.AddToClassList(PosClass(p.Position)); row.Add(pos);
                { var ag = Cell(p.Age.ToString(), "auc-age"); PlayerCols.MarkRet(null, ag, p); row.Add(ag); }   // bırakacak oyuncunun yaşı emeklilik renginde
                var nat = Flags.WithName(p.Nation, "auc-cell"); nat.AddToClassList("auc-nat"); row.Add(nat);
                row.Add(Cell(Money.Format(t.Fee), "auc-num"));
                row.Add(Cell(Money.Format(p.Wage), "auc-num"));
                row.Add(Cell(Money.Format(t.Fee + p.Wage), "auc-num"));
                var src = Cell(t.Auction ? "✓ auction" : "✓ signed", "auc-club"); src.style.color = AttrHigh; row.Add(src);
                scroll.Add(row);
            }
            body.Add(scroll);
            body.Add(Muted("Uncontested players are signed at the very end of the draft."));
            return w;
        }

        /// <summary>Çakışma listesi — yalnızca BU menajerin listesindeki çakışanlar (başkalarının arasındaki çakışma onu ilgilendirmez): sıra (açık artırma sırası), oyuncu, mevki, yaş, uyruk, değer, maaş, isteyenler.</summary>
        private VisualElement ContestedList(int seat)
        {
            var d = World.Draft;
            var w = Widget("CONTESTED PLAYERS ON YOUR LIST", out var body, 1f); w.style.minHeight = 160;
            var hdr = new VisualElement(); hdr.AddToClassList("row"); hdr.AddToClassList("auc-row"); hdr.AddToClassList("auc-hdr");
            bool wide = PriceTag.AnyRange(World, MyClub, d.Auction.Where(a => a.Bidders.Contains(seat)).Select(a => World.GetPlayer(a.PlayerId)));   // aralık varsa VALUE sütunu geniş
            hdr.Add(Cell("#", "auc-age")); hdr.Add(Cell("PLAYER", "auc-name")); hdr.Add(Cell("POS", "auc-pos")); hdr.Add(Cell("AGE", "auc-age")); hdr.Add(Cell("NAT", "auc-nat")); hdr.Add(PriceTag.Wide(Cell("VALUE", "auc-num"), wide)); hdr.Add(Cell("WAGE P/A", "auc-num")); hdr.Add(Cell("WANTED BY", "auc-club"));
            body.Add(hdr);   // başlık kaymaz, satırlar kayar
            var scroll = new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden }; scroll.style.flexGrow = 1; scroll.style.minHeight = 0;
            int mine = 0;
            for (int i = 0; i < d.Auction.Count; i++)
            {
                var a = d.Auction[i];
                if (!a.Bidders.Contains(seat)) continue;
                mine++;
                var p = World.GetPlayer(a.PlayerId);
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("auc-row");
                row.Add(Cell((i + 1).ToString(), "auc-age"));   // açık artırma sırası (tüm çakışanlar içinde)
                var n = Cell(PlayerCols.NameRet(p), "auc-name"); PlayerCols.MarkRet(n, null, p); n.AddToClassList("link"); n.RegisterCallback<ClickEvent>(_ => OpenPlayer(p)); row.Add(n); PlayerMenu.AttachArea(row, p);
                var pos = Cell(p.Position.ToString(), "auc-pos"); pos.AddToClassList(PosClass(p.Position)); row.Add(pos);
                { var ag = Cell(p.Age.ToString(), "auc-age"); PlayerCols.MarkRet(null, ag, p); row.Add(ag); }   // bırakacak oyuncunun yaşı emeklilik renginde
                var nat = Flags.WithName(p.Nation, "auc-cell"); nat.AddToClassList("auc-nat"); row.Add(nat);
                row.Add(PriceTag.RowCell(World, MyClub, p, wide));
                row.Add(Cell(Money.Format(p.Wage), "auc-num"));
                row.Add(Cell(string.Join(", ", a.Bidders.Select(s => World.GetHumanClub(s)?.ShortName ?? $"S{s + 1}")), "auc-club"));
                scroll.Add(row);
            }
            if (mine == 0) scroll.Add(Muted("None of the contested players is on your list — you only answer the loan question."));
            body.Add(scroll);
            long mineValue = d.Auction.Where(a => a.Bidders.Contains(seat)).Sum(a => Session.AuctionOpen(a));   // açılış fiyatları: piyasa değeri; liste dışından eklenen oyuncuda değer aralığının alt sınırı
            body.Add(Muted($"{mine} of the {d.Auction.Count} contested players are on your list ({Money.Format(mineValue)} at opening bids); # = auction order. The winner pays their own bid."));
            return w;
        }

        /// <summary>Kredi sorusu: kalan limit, kasa; tutar kutusu (€M) + hızlı düğmeler + vade düğmeleri (GameConfig.LoanTermMonths; FM gibi vadeli kredi, Finans §3); TAKE LOAN / NO LOAN.</summary>
        private VisualElement LoanPanel(DraftSeatState st, Club club)
        {
            var c = GameConfig.Current;
            var w = Widget("LOAN BEFORE THE AUCTION", out var body, 0f);
            long limit = Session.LoanLimit(), remaining = Session.LoanRemaining(Boot.LocalSeat);
            body.Add(Line($"Transfer budget left: {Money.Format(Session.DraftSpendable(Boot.LocalSeat))}", "hdr-strong"));   // draft boyunca harcanabilir: kasa − imzalananların ilk yıl maaşı (bonservis kasadan düştü) — SIGNED SO FAR'daki rakamla aynı
            body.Add(Line($"Loan limit {Money.Format(limit)} ({c.LoanMaxPct:0}% of the starting budget)  ·  taken so far {Money.Format(club.Loan)}{(club.Loan > 0 ? $" ({Money.Format(club.LoanNextPayment())} a month)" : "")}  ·  available {Money.Format(remaining)}", "muted"));
            if (_term <= 0 || Array.IndexOf(GameSession.LoanTerms(), _term) < 0) _term = GameSession.DefaultLoanTerm();
            if (st.LoanDecided)
            {
                var ok = Line("✓ ANSWERED — waiting for the other managers. The auction opens when everyone has answered.", "hdr-strong"); ok.style.color = AttrHigh; ok.style.marginTop = 10; ok.style.whiteSpace = WhiteSpace.Normal; body.Add(ok);
                return w;
            }
            var note = Line($"A loan goes straight into your transfer budget and can be used for bids and signings. It is repaid in monthly instalments over the term you choose plus {c.LoanInterestMonthlyPct:0.#}% interest a month on the outstanding amount, from your overall balance on the 1st of every month. You can pay off the rest at any time on the Finances page, and borrow more there up to the same overall limit.", "muted");
            note.style.whiteSpace = WhiteSpace.Normal; note.style.marginTop = 6; body.Add(note);
            if (remaining <= 0)
            {
                var full = Line("You have used your full loan limit.", "muted"); full.style.marginTop = 8; body.Add(full);
                var cont = new Button(() => Decide(0)) { text = "CONTINUE TO THE AUCTION  ▶" }; cont.AddToClassList("setup-btn"); cont.style.marginTop = 8; body.Add(cont);
                return w;
            }
            // Tutar satırı: etiket + kutu (kalan genişliği alır); kısayollar ALT satırda üç eşit düğme — tek satırda MAX panelden sağa taşıyordu (panel 340 px)
            var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center; row.style.marginTop = 10;
            row.Add(new Label("Amount €") { pickingMode = PickingMode.Ignore });
            var amount = new TextField { value = _amount, tooltip = "e.g. 25 or 25M (no suffix = millions)" }; amount.AddToClassList("draft-search"); amount.AddToClassList("range"); amount.style.flexGrow = 1; amount.style.flexShrink = 1; amount.style.width = StyleKeyword.Auto;
            row.Add(amount);
            body.Add(row);
            var quick = new VisualElement(); quick.AddToClassList("row"); quick.style.marginTop = 6;
            int qi = 0;
            foreach (var q in new[] { 0.25, 0.5, 1.0 })
            {
                long v = Money.RoundStep((long)Math.Round(remaining * q));
                var b = new Button(() => { _amount = MoneyText(v); amount.SetValueWithoutNotify(_amount); }) { text = q >= 1 ? "MAX  " + Money.Format(v) : Money.Format(v) };
                b.AddToClassList("tool-btn"); b.style.flexGrow = 1; b.style.flexBasis = 0; b.style.marginLeft = qi++ == 0 ? 0 : 6; quick.Add(b);
            }
            body.Add(quick);
            var terms = new VisualElement(); terms.AddToClassList("row"); terms.style.marginTop = 6; var termBtns = new List<Button>(); int ti = 0;
            var err = Line("", "muted"); err.style.color = AttrLow; err.style.whiteSpace = WhiteSpace.Normal;
            void Refresh() { long v = ParseMoney(_amount); long inst = Math.Max(1, v / _term), intr = (long)Math.Round(v * c.LoanInterestMonthlyPct / 100.0); err.text = v > remaining ? $"At most {Money.Format(remaining)}" : v > 0 ? $"{Money.Format(inst + intr)} a month over {_term} months (instalment {Money.Format(inst)} + interest {Money.Format(intr)} at first)" : ""; err.style.color = v > remaining ? AttrLow : AttrMid; }
            foreach (var t in GameSession.LoanTerms())
            {
                int term = t;
                var b = new Button() { text = $"{term} MONTHS" }; b.AddToClassList("tool-btn"); b.EnableInClassList("active", term == _term); b.style.flexGrow = 1; b.style.flexBasis = 0; b.style.marginLeft = ti++ == 0 ? 0 : 6;
                b.clicked += () => { _term = term; foreach (var tb in termBtns) tb.EnableInClassList("active", tb == b); Refresh(); };
                termBtns.Add(b); terms.Add(b);
            }
            body.Add(terms);
            body.Add(err);
            amount.RegisterValueChangedCallback(e => { _amount = e.newValue; Refresh(); });
            foreach (var qb in quick.Children().OfType<Button>()) qb.clicked += Refresh;   // kısayol düğmesi kutuyu doldurunca bilgi satırı da yenilensin
            var take = new Button(() =>
            {
                long v = Money.RoundStep(ParseMoney(_amount));
                if (v <= 0) { UIShell.Instance.Toast("Enter an amount, or choose NO LOAN"); return; }
                Decide(v);
            }) { text = "TAKE THE LOAN  ▶" };
            take.AddToClassList("setup-btn"); take.style.marginTop = 8; body.Add(take);
            var no = new Button(() => Decide(0)) { text = "NO LOAN — CONTINUE  ▶" }; no.AddToClassList("tool-btn"); no.style.marginTop = 6; no.style.height = 28; body.Add(no);
            return w;
        }

        private void Decide(long amount)
        {
            var r = Boot.Send(new LoanDecideCommand { Amount = amount, Term = _term });
            if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
            UIShell.Instance.Toast(r.Message);
            _amount = "";
            UIShell.Instance.AfterLoanDecided();
        }

        private static Label Cell(string text, string cls) { var l = new Label(text); l.AddToClassList("auc-cell"); l.AddToClassList(cls); return l; }
    }
}
