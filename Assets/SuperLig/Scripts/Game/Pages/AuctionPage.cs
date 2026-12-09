using System;
using System.Linq;
using System.Collections.Generic;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using UnityEngine.UIElements;
using Position = SuperLig.Core.Model.Position;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Kuruluş draft'ı — açık artırma. Çakışan oyuncular TEK TEK, değere göre sırayla satılır. Açık usul, sıralı: sırası gelen menajer
    /// ya ARTIRIR (en az güncel teklif + max(değer, güncel teklif)'in %AuctionMinRaisePct'si — %5; ilk teklif = piyasa değeri) ya PAS geçer (kesin).
    /// Lider dışında kimse kalmayınca satılır; kimse teklif vermezse oyuncu vazgeçilmiş sayılır ve tüm listelerden çıkar.
    /// Sol: kürsüdeki oyuncu kartı + teklif geçmişi + hamle; alt: sıradaki oyuncular ve kapananlar. Sağ: bütçe ve durum.
    /// </summary>
    public sealed class AuctionPage : Page
    {
        public override string Id => "auction";
        public override string Title => "Auction";
        public override string Icon => "⚖";

        private string _amount = "";      // €M kutusu (tur değişince sıfırlanır)
        private int _quick = 0;           // seçili kısayol (düğme sırası): 0 ilk düğme (asgari: +5%; ilk teklifte MIN), −1 elle yazıldı
        private int _key = -1;

        public override VisualElement Build(string tab)
        {
            var d = World.Draft; var c = GameConfig.Current; int seat = Boot.LocalSeat;
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1;
            var a = d.CurrentAuction;
            if (!d.Active || d.Stage != DraftStage.Auction || a == null) { page.Add(Placeholder("No auction is running.")); return page; }
            var p = World.GetPlayer(a.PlayerId);
            bool myTurn = d.AuctionTurnSeat == seat;
            int key = d.AuctionIndex * 1000 + a.History.Count * 10 + d.AuctionTurnSeat;
            if (key != _key) { _key = key; _amount = ""; _quick = 0; }
            long min = a.MinBid(Session.AuctionOpen(a));   // açılış fiyatı: piyasa değeri; isteyenlerden biri oyuncuyu liste dışından eklediyse değer aralığının alt sınırı

            var head = new VisualElement(); head.AddToClassList("row"); head.style.alignItems = Align.Center; head.style.marginBottom = 6;
            var title = new Label($"DRAFT — AUCTION · PLAYER {d.AuctionIndex + 1} OF {d.Auction.Count}"); title.AddToClassList("page-title"); title.style.marginBottom = 0; title.style.marginRight = 14; head.Add(title);
            var turnClub = World.GetHumanClub(d.AuctionTurnSeat);
            var info = new Label(myTurn ? "YOUR TURN — raise or pass (passing is final)." : $"{turnClub?.DisplayName} to bid — hand the screen over with the top-right button.");
            info.AddToClassList(myTurn ? "hdr-strong" : "muted"); if (myTurn) info.style.color = AttrMid; head.Add(info);
            page.Add(head);

            var body = new VisualElement(); body.AddToClassList("row"); body.style.flexGrow = 1;
            var left = new VisualElement(); left.style.flexGrow = 1; left.style.marginRight = 10;
            left.Add(PlayerCard(a, p, seat, myTurn, min));
            left.Add(Queue(d, seat));
            body.Add(left);
            body.Add(SummaryPanel(d, a, p, seat, myTurn, min));
            page.Add(body);
            return page;
        }

        // ---------- Kürsüdeki oyuncu ----------
        private VisualElement PlayerCard(AuctionItem a, Player p, int seat, bool myTurn, long min)
        {
            long open = Session.AuctionOpen(a);   // açılış fiyatı (Build'deki asgari teklifin tabanı)
            var w = Widget("UNDER THE HAMMER", out var body, 0f);
            bool involved = a.Bidders.Contains(seat), lead = a.LeaderSeat == seat, passed = a.Passed.Contains(seat);
            var from = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value) : null;

            var top = new VisualElement(); top.AddToClassList("row"); top.style.alignItems = Align.Center;
            var name = new Label(p.Name); name.AddToClassList("auc-big-name"); name.AddToClassList("link"); name.RegisterCallback<ClickEvent>(_ => OpenPlayer(p)); PlayerMenu.Attach(name, p); top.Add(name);
            var pos = new Label(p.Position.ToString()); pos.AddToClassList("auc-pos"); pos.AddToClassList(PosClass(p.Position)); pos.style.marginLeft = 12; top.Add(pos);
            var meta = Muted($"  {p.Age} yrs · "); top.Add(meta); var fl = Flags.Icon(p.Nation); top.Add(fl); top.Add(Muted($" {p.Nation} · {from?.DisplayName ?? "Free agent"}"));
            { var retL = PlayerCols.RetNote(p); if (retL != null) top.Add(retL); }   // bırakacağını açıklamış oyuncu: alan yalnız bu sezon için aldığını bilsin (tam cümle)
            body.Add(top);

            var stats = new VisualElement(); stats.AddToClassList("row"); stats.style.marginTop = 4; stats.style.alignItems = Align.Center;
            var (caLo, caHi) = Knowledge.CaRange(World, MyClub, p); var (paLo, paHi) = Knowledge.PaRange(World, MyClub, p);
            stats.Add(Muted("CA ")); stats.Add(MakeStars(caLo, false, 12, caHi)); stats.Add(Muted("   PA ")); stats.Add(MakeStars(paLo, true, 12, paHi));
            var (vLo, vHi) = Knowledge.ValueRange(World, MyClub, p);   // scout listemizde değilse değeri aralıktır (gerçek değer sızmasın)
            string valueText = vLo == vHi ? Money.Format(vLo) : $"{Money.Format(vLo)} - {Money.Format(vHi)}";
            stats.Add(Muted($"   ·   value {valueText}   ·   wage {Money.Format(p.Wage)} p/a   ·   1y cost {Money.Format(open + p.Wage)}"));   // 1 yıllık maliyet = açılış fiyatı + ilk yıl maaşı; kazanan kendi teklifi + maaşı öder
            body.Add(stats);

            var bidLine = new VisualElement(); bidLine.AddToClassList("row"); bidLine.style.marginTop = 10; bidLine.style.alignItems = Align.Center;
            var cur = new Label(a.LeaderSeat >= 0 ? $"CURRENT BID {Money.Format(a.Bid)}" : "NO BID YET"); cur.AddToClassList("auc-bid"); bidLine.Add(cur);
            var leader = Muted(a.LeaderSeat >= 0 ? $"   led by {World.GetHumanClub(a.LeaderSeat)?.DisplayName}" : $"   opening bid {Money.Format(open)}");
            if (lead) leader.style.color = AttrHigh; bidLine.Add(leader);
            body.Add(bidLine);

            var bidders = new VisualElement(); bidders.AddToClassList("row"); bidders.style.marginTop = 6; bidders.style.flexWrap = Wrap.Wrap;
            bidders.Add(Muted("Bidders: "));
            foreach (int s in a.Bidders)
            {
                var cl = World.GetHumanClub(s);
                var chip = new Label(cl?.DisplayName ?? $"Seat {s + 1}"); chip.AddToClassList("auc-chip");
                if (a.Passed.Contains(s)) { chip.AddToClassList("passed"); chip.text += " · passed"; }
                else if (a.LeaderSeat == s) { chip.AddToClassList("leader"); chip.text += " · leads"; }
                else if (World.Draft.AuctionTurnSeat == s) { chip.AddToClassList("turn"); chip.text += " · to bid"; }
                bidders.Add(chip);
            }
            body.Add(bidders);

            if (a.History.Count > 0)
            {
                // Yalnız son teklif (bütün zincir yazılınca satır uzayıp sayfayı dolduruyordu); kaçıncı teklif olduğu sayıyla
                var last = a.History[a.History.Count - 1]; var prev = a.History.Count >= 2 ? a.History[a.History.Count - 2] : null;
                var hist = Muted($"Last bid: {World.GetHumanClub(last.Seat)?.ShortName} {Money.Format(last.Amount)}" + (prev != null ? $"  (+{Money.Format(last.Amount - prev.Amount)})" : "") + $"  ·  bid {a.History.Count}");
                hist.style.marginTop = 4; hist.style.whiteSpace = WhiteSpace.Normal; body.Add(hist);
            }

            // Hamle
            var act = new VisualElement(); act.AddToClassList("row"); act.style.marginTop = 12; act.style.alignItems = Align.Center;
            if (!involved) act.Add(Muted("You are not bidding for this player."));
            else if (passed) { var l = Line("You passed.", "hdr-strong"); l.style.color = AttrLow; act.Add(l); }
            else if (lead) { var l = Line("You lead — waiting for the others to raise or pass.", "hdr-strong"); l.style.color = AttrHigh; act.Add(l); }
            else if (!myTurn) act.Add(Muted("Waiting for your turn."));
            else
            {
                act.Add(new Label($"Min {Money.Format(min)}   ·   €") { pickingMode = PickingMode.Ignore });
                var amount = new TextField { value = string.IsNullOrEmpty(_amount) ? MoneyText(min) : _amount, tooltip = "e.g. 15.5M or 800K (no suffix = millions)" };
                amount.AddToClassList("draft-search"); amount.AddToClassList("range"); amount.style.width = 90;
                act.Add(amount);
                // Kısayollar teklifi AYARLAR (seçili olan sarı çerçeveli): +5% / +10% / +15% (AuctionQuickRaisePct) = güncel teklif + max(değer, güncel teklif)'in yüzdesi, asgari artışla
                // aynı taban ve yuvarlama (AuctionItem.RaiseTo; +5% = asgari teklif); ilk teklifte önlerinde MIN (= açılış fiyatı). Asgarinin altına düşen tutar asgari olur, aynı tutar
                // iki kez yazılmaz. Elle yazınca seçim kalkar. MAX kısayolu yok (karar): verilebilecek en yüksek teklif sağ panelde yazar ("Max you can bid for …")
                var quick = new System.Collections.Generic.List<(string, long)>();
                if (a.LeaderSeat < 0) quick.Add(("MIN", min));
                foreach (double pct in GameConfig.Current.AuctionQuickRaisePct ?? Array.Empty<double>())
                {
                    long qv = Math.Max(min, a.RaiseTo(open, pct));
                    if (quick.Count == 0 || qv > quick[quick.Count - 1].Item2) quick.Add(($"+{pct:0.#}%", qv));
                }
                if (quick.Count == 0) quick.Add(("MIN", min));
                var quickBtns = new System.Collections.Generic.List<Button>();
                Button raise = null;   // aşağıda kurulur; kısayollar ve canlı denetim bunu açıp kapatır
                for (int qi = 0; qi < quick.Count; qi++)
                {
                    int idx = qi; long v = quick[qi].Item2;
                    var q = new Button(() =>
                    {
                        _quick = idx; _amount = MoneyText(v); amount.SetValueWithoutNotify(_amount);
                        for (int k = 0; k < quickBtns.Count; k++) quickBtns[k].EnableInClassList("active", k == idx);
                        amount.EnableInClassList("invalid", false); raise?.SetEnabled(true);
                    }) { text = quick[qi].Item1, tooltip = Money.Format(v) };
                    q.AddToClassList("tool-btn"); q.EnableInClassList("active", _quick == idx); quickBtns.Add(q); act.Add(q);
                }
                // Elle yazılan tutar CANLI denetlenir: asgarinin (güncel teklif + %AuctionMinRaisePct) altındaysa kutu kırmızı, RAISE kapalı; basınca da bir kez daha denetlenir (çekirdek de reddeder)
                string minMsg = a.LeaderSeat >= 0 ? $"Minimum bid is {Money.Format(min)} (current bid + {GameConfig.Current.AuctionMinRaisePct:0.#}%)" : $"Minimum bid is the opening price {Money.Format(min)}";
                void Validate()
                {
                    long v = Money.RoundFee(ParseMoney(amount.value));
                    bool ok = v >= min;
                    amount.EnableInClassList("invalid", !ok);
                    amount.tooltip = ok ? "e.g. 15.5M or 800K (no suffix = millions)" : minMsg;
                    raise?.SetEnabled(ok);
                }
                amount.RegisterValueChangedCallback(e => { _amount = e.newValue; _quick = -1; foreach (var qb in quickBtns) qb.EnableInClassList("active", false); Validate(); });
                raise = new Button(() =>
                {
                    long v = Money.RoundFee(ParseMoney(amount.value));   // 10K'ya yuvarla (eski €0,5M yuvarlama MIN'i altına düşürüyordu)
                    if (v < min) { UIShell.Instance.Toast(minMsg); Validate(); return; }
                    var r = Boot.Send(new AuctionBidCommand { Amount = v });
                    if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
                    UIShell.Instance.AfterAuctionMove();
                }) { text = "RAISE  ▶" };
                raise.AddToClassList("setup-btn"); raise.style.marginLeft = 10; act.Add(raise);
                Validate();
                var pass = new Button(() =>
                {
                    var r = Boot.Send(new AuctionBidCommand { Pass = true });
                    if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
                    UIShell.Instance.AfterAuctionMove();
                }) { text = "PASS (final)" };
                pass.AddToClassList("setup-btn"); pass.AddToClassList("secondary"); pass.style.marginLeft = 6; act.Add(pass);
            }
            body.Add(act);
            return w;
        }

        // ---------- Sıra ve kapananlar ----------
        private VisualElement Queue(DraftState d, int seat)
        {
            var w = Widget("AUCTION ORDER", out var body, 1f); w.style.marginTop = 10;
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.style.flexGrow = 1;
            var hdr = new VisualElement(); hdr.AddToClassList("row"); hdr.AddToClassList("auc-row"); hdr.AddToClassList("auc-hdr");
            bool wide = PriceTag.AnyRange(World, MyClub, d.Auction.Select(a => World.GetPlayer(a.PlayerId)));   // aralık varsa VALUE sütunu geniş
            hdr.Add(Cell("#", "auc-age")); hdr.Add(Cell("PLAYER", "auc-name")); hdr.Add(Cell("POS", "auc-pos")); hdr.Add(Cell("NAT", "auc-nat")); hdr.Add(PriceTag.Wide(Cell("VALUE", "auc-num"), wide)); hdr.Add(Cell("1Y COST", "auc-num")); hdr.Add(Cell("BIDDERS", "auc-club")); hdr.Add(Cell("RESULT", "auc-club"));
            scroll.Add(hdr);
            for (int i = 0; i < d.Auction.Count; i++)
            {
                var a = d.Auction[i]; var p = World.GetPlayer(a.PlayerId);
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("auc-row");
                if (i == d.AuctionIndex) row.AddToClassList("lead"); else if (a.Closed) row.AddToClassList("closed");
                row.Add(Cell((i + 1).ToString(), "auc-age"));
                var n = Cell(PlayerCols.NameRet(p) + (a.Bidders.Contains(seat) ? "  ★" : ""), "auc-name"); PlayerCols.MarkRet(n, null, p); n.AddToClassList("link"); n.RegisterCallback<ClickEvent>(_ => OpenPlayer(p)); row.Add(n); PlayerMenu.AttachArea(row, p);
                var pos = Cell(p.Position.ToString(), "auc-pos"); pos.AddToClassList(PosClass(p.Position)); row.Add(pos);
                var nat = Flags.WithName(p.Nation, "auc-cell"); nat.AddToClassList("auc-nat"); row.Add(nat);
                row.Add(PriceTag.RowCell(World, MyClub, p, wide));
                row.Add(Cell(Money.Format(Session.AuctionOpen(a) + p.Wage), "auc-num"));   // 1Y COST: açılış fiyatı + ilk yıl maaşı (teklif yükseldikçe artar)
                row.Add(Cell(string.Join(", ", a.Bidders.Select(s => World.GetHumanClub(s)?.ShortName ?? $"S{s + 1}")), "auc-club"));
                string res = i == d.AuctionIndex ? "under the hammer" : a.Sold ? $"{World.GetHumanClub(a.LeaderSeat)?.ShortName} {Money.Format(a.Bid)}" : a.Dropped ? "dropped (no bids)" : "waiting";
                var rc = Cell(res, "auc-club"); if (a.Sold && a.LeaderSeat == seat) rc.style.color = AttrHigh; else if (a.Dropped) rc.style.color = AttrLow; row.Add(rc);
                scroll.Add(row);
            }
            body.Add(scroll);
            var note = Muted("★ = on your list. Most valuable first; the first word rotates between managers. 1Y COST = opening bid + first-year wage; the winner pays his own bid + the wage.");
            note.style.whiteSpace = WhiteSpace.Normal; body.Add(note);
            return w;
        }

        private static Label Cell(string text, string cls) { var l = new Label(text); l.AddToClassList("auc-cell"); l.AddToClassList(cls); return l; }

        // ---------- Sağ: bütçe ve durum ----------
        private VisualElement SummaryPanel(DraftState d, AuctionItem a, Player p, int seat, bool myTurn, long min)
        {
            var club = MyClub;
            var w = Widget("MY AUCTION", out var body, 0f);
            w.style.width = 300; w.style.flexShrink = 0; w.style.flexGrow = 1;
            var mine = d.Auction.Where(x => x.Bidders.Contains(seat)).ToList();
            body.Add(Line($"Contested players on your list: {mine.Count}", "hdr-strong"));
            body.Add(Line($"Won: {mine.Count(x => x.Sold && x.LeaderSeat == seat)}  ·  Lost: {mine.Count(x => x.Sold && x.LeaderSeat != seat)}  ·  Dropped: {mine.Count(x => x.Dropped)}  ·  To come: {mine.Count(x => !x.Closed && d.Auction.IndexOf(x) > d.AuctionIndex)}", "muted"));
            var squad = World.PlayersOf(club).ToList();
            long cash = Session.DraftSpendable(seat);   // transfer bütçesi − imzalananların ilk yıl maaşı (ayrılmış)
            body.Add(DraftBudgetBar(seat, 0, 0));
            body.Add(PositionTiles(squad));
            // SEE YOUR LIST: o andaki listem pick sayfasının tablosuyla (imzalananlar üstte, çizgi, altta listedekiler) — MyDraftListPage; ‹ ile açık artırmaya dönülür
            var see = new Button(() => UIShell.Instance.Open(new MyDraftListPage())) { text = "SEE YOUR LIST  ▶", tooltip = "Your signed players and the players on your list, as on the draft page" };
            see.AddToClassList("tool-btn"); see.style.marginTop = 8; see.style.marginLeft = 0; see.style.marginRight = 0; body.Add(see);
            var bud = Line($"Left to spend: {Money.Format(cash)}", "hdr-strong"); bud.style.marginTop = 8; bud.style.color = AttrHigh; body.Add(bud);
            // Planlanan harcama: şu an önde olduğum açık artırmalar (teklif + ilk yıl maaşı) + listemde kalan çekişmesiz oyuncular (açık artırma sonrası değer + maaşla imza) → bunlardan sonra kalan para
            {
                var st = d.Seats[seat];
                var open = d.Auction.Where(x => !x.Closed).ToList();
                var leading = open.Where(x => x.LeaderSeat == seat).ToList();
                var openIds = new HashSet<int>(open.Select(x => x.PlayerId));
                var direct = (st?.Wish ?? new List<int>()).Where(id => !openIds.Contains(id)).Select(World.GetPlayer).Where(x => x != null).ToList();
                var contested = (st?.Wish ?? new List<int>()).Where(id => openIds.Contains(id) && !leading.Any(x => x.PlayerId == id)).Select(World.GetPlayer).Where(x => x != null).ToList();
                long leadCost = leading.Sum(x => x.Bid + (World.GetPlayer(x.PlayerId)?.Wage ?? 0));
                long directCost = direct.Sum(x => { var (f, wg) = Session.SigningTerms(seat, x.Id); return f + wg; });
                long left = cash - leadCost - directCost;
                body.Add(Line("PLANNED SPEND  (fee + first-year wage)", "tiny-title"));
                body.Add(Line($"Leading now: {leading.Count} · {Money.Format(leadCost)}", "muted"));
                body.Add(Line($"Rest of your list (signed after the auction): {direct.Count} · {Money.Format(directCost)}", "muted"));
                var lf = Line($"Left after these: {(left < 0 ? "−" : "")}{Money.Format(Math.Abs(left))}", "hdr-strong"); lf.style.color = left < 0 ? AttrLow : AttrHigh; body.Add(lf);
                if (contested.Count > 0) body.Add(Line($"Still contested, not leading: {contested.Count} · at least {Money.Format(contested.Sum(x => Session.AuctionOpen(open.FirstOrDefault(i => i.PlayerId == x.Id)) + x.Wage))}", "muted"));
            }
            if (a.Bidders.Contains(seat) && !a.Closed)
            {
                long maxBid = Session.AuctionMaxBid(seat, p.Id);   // harcanabilir − ilk yıl maaşı − kadroyu 25'e tamamlayacak liste oyuncuları (önce yalnız benim listemdekiler, en ucuzdan)
                long reserve = Math.Max(0, cash - p.Wage - maxBid);
                var mx = Line($"Max you can bid for {p.Name}: {Money.Format(Math.Max(0, maxBid))}", "muted"); mx.style.whiteSpace = WhiteSpace.Normal; body.Add(mx);
                var mxn = Line($"Left to spend {Money.Format(cash)} − first-year wage {Money.Format(p.Wage)}" + (reserve > 0 ? $" − {Money.Format(reserve)} kept to complete a squad of {GameConfig.Current.DraftSignMin} from your list" : ""), "muted"); mxn.style.whiteSpace = WhiteSpace.Normal; body.Add(mxn);
                if (myTurn && min > maxBid) { var o = Line(min + p.Wage > cash ? "You cannot afford the minimum raise — pass." : $"The minimum raise would leave too little to complete a squad of {GameConfig.Current.DraftSignMin} — pass.", "hdr-strong"); o.style.color = AttrLow; o.style.whiteSpace = WhiteSpace.Normal; body.Add(o); }
            }
            body.Add(Line($"Remaining on your list after the auction: {d.Seats[seat]?.Wish.Count ?? 0} players → negotiations", "muted"));
            return w;
        }
    }
}
