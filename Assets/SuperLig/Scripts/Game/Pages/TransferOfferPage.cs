using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using SuperLig.Core.Sim;
using UnityEngine.UIElements;
using Position = SuperLig.Core.Model.Position;   // UIElements.Position ile çakışmayı önler

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// KULÜBE TRANSFER TEKLİFİ sayfası (FM "Transfer Offer" düzeni; tasarım §9 "Transfer teklifi — kulüple görüşme"). Oyuncu sayfasının Contract sekmesinden (MAKE AN OFFER),
    /// Transfers › Transfer Activity satırından ya da gelen kutusundaki teklif mesajından açılır; "‹" ile geri.
    /// Sol sütun: oyuncu kartı (maaş, transfer değeri, liste durumu, yapılan teklif sayısı, ilgilenen kulüp sayısı) ve bütçe kutusu.
    /// Sağ: teklif — yanıt şeridi, TRANSFER FEE, ADDITIONAL FEES ve ADDITIONAL CLAUSES ("+ ADD" listesinden eklenen kalemler; her kalemin kutuları ve ✕'i); her tutar ve sayı kutusunun
    /// iki yanında − / + düğmesi (kalem tutarları bonservis satırının adımıyla, sayılar GameConfig.TransferOfferSteps ile; kutuya elle de yazılır),
    /// altında CONDITIONAL / JOINS özeti ve düğmeler. GEÇMİŞ: başlığın sağındaki büyük ◀ ▶ okları bu transferin bütün hâllerini gezer — aynı oyuncu için aynı iki kulüp arasındaki her teklif ve karşı teklif
    /// (TransferBid.Steps; reddedilip yeniden yapılan teklifler dâhil), sırayla; en sağdaki bugünkü durumdur (düğmeler yalnız onda), öncekiler salt okunur (bir önceki adıma göre değişen kalem vurgulu).
    /// GÖMÜLÜ KİP (embedded): gelen kutusunda teklif ve karşı teklif mesajının altında aynı panel — geri düğmesi ve Transfer / Loan seçimi yok; yanıt verilince sayfa kapanmaz, gelen kutusu yeniden çizilir.
    /// Kulüp kabul edince alıcının kurulu uçuk anlaşmayı engelleyebilir (BOARD BLOCKED şeridi; yeni, daha düşük teklif yazılır).
    /// Kipler (teklifin durumuna göre): yeni teklif · yanıt bekleniyor (WITHDRAW) · karşı teklif (ACCEPT THEIR TERMS / MAKE NEW OFFER / WITHDRAW; son teklifte yalnız kabul ya da çekilme) ·
    /// kulüple anlaşıldı (düğme yok — sözleşme görüşmesi 1–2 gün sonra gelen kutusundan açılır) · satıcı yanıtı (ACCEPT / NEGOTIATE / REJECT — bana gelen teklif).
    /// Bana gelen teklif insan kulübünden de yapay zekâ kulübünden de olabilir (oyuncu satışı; tasarım §9 "Oyuncu satışı"). Yapay zekâ alıcıda: karşı teklifimi birkaç gün sonra yanıtlar
    /// (şerit AWAITING REPLY), yükselttiği teklif yeniden yanıt bekler, son teklifinde (FINAL OFFER) yalnız ACCEPT / REJECT vardır ve şartlar düzenlenmez; anlaşınca şerit SOLD ve gidiş günü.
    /// Ligimizde oynamayan alıcıyla maç sayısı, gol ve yarışma başarısı ödemesi eklenemez ("+ ADD FEE" listesinde yalnız Instalments).
    /// Komutlar: TransferBidCommand (teklif, karşı teklifi kabul), TransferBidWithdrawCommand, TransferBidRespondCommand (1 kabul · 2 ret · 3 karşı teklif).
    /// KİRALIK: sağ panelin üstündeki Transfer Offer | Loan Offer düğmeleri kiralık kipine geçer (TransferOfferPage.Loan.cs — FM'in Loan Offer sekmesi).
    /// Teklif gönderilince ya da yanıt verilince sayfa kapanır; karşı tarafın yanıtı ve kurulun kararı gelen kutusuna mesaj olarak gelir (panel mesajın altındadır).
    /// </summary>
    public sealed partial class TransferOfferPage : Page
    {
        private readonly Player _p;
        private readonly int _bidId;      // 0 = bu oyuncu için benim teklifim (alıcı); değilse belirli bir teklif (bana gelen teklif)
        private BidItemKind[] _feeKinds = FeeKinds;   // "+ ADD FEE" listesinin kalemleri (Build'de kurulur)
        private BidTerms _draft;          // düzenlenen şartlar
        private string _draftKey;         // taslağın ait olduğu teklif durumu (durum değişince taslak yenilenir)
        private readonly bool _embedded;  // gelen kutusundaki mesajın altında (ayrı sayfa değil)
        private int _hist = -1;           // geçmişte gösterilen adım (−1 = bugünkü durum)
        private VisualElement _host;      // gömülü kipte panelin kabı (Redraw yalnız onu yeniden çizer)

        /// <param name="loan">Kiralık kipiyle (Loan Offer) açılır.</param>
        /// <param name="loanBidId">Belirli bir kiralık teklifi (bana gelen); 0 = bu oyuncu için benim kiralık teklifim.</param>
        /// <param name="embedded">Gelen kutusunda mesajın altında gösterilir (Embed).</param>
        public TransferOfferPage(Player p, int bidId = 0, bool loan = false, int loanBidId = 0, bool embedded = false)
        {
            _p = p; _bidId = bidId; _loanBidId = loanBidId; _embedded = embedded;
            if (loan || loanBidId != 0) { _loan = true; _kindChosen = true; }
            if (embedded) _kindChosen = true;   // mesajın paneli mesajın teklif türünde kalır (açık kiralık teklifime göre kip değiştirmez)
        }

        /// <summary>Gömülü panel (gelen kutusu): kabı kurar ve içini çizer; ileri / geri ve taslak düzenlemesi yalnız kabı yeniden çizer.</summary>
        public VisualElement Embed() { _host = new VisualElement(); _host.AddToClassList("offer-embed"); _host.Add(Build(null)); return _host; }
        /// <summary>Paneli yeniden çizer: gömülü kipte yalnız kabı, sayfada bütün sayfayı.</summary>
        private void Redraw() { if (_embedded && _host != null) { _host.Clear(); _host.Add(Build(null)); } else UIShell.Instance.Rebuild(); }

        public override string Id => "transfer-offer";
        public override string Title => "Transfer Offer";
        public override string Icon => "⇄";
        public override IReadOnlyList<string> Tabs => null;   // önceki hâller sekme değil: başlıktaki ◀ ▶ okları

        private enum Mode { Compose, Waiting, Countered, FinalCounter, Agreed, Respond, RespondFinal, View }

        private static readonly BidItemKind[] FeeKinds = { BidItemKind.Instalments, BidItemKind.AfterApps, BidItemKind.PerApp, BidItemKind.AfterGoals, BidItemKind.CompetitionBonus };
        private static readonly BidItemKind[] ClauseKinds = { BidItemKind.NextSalePct, BidItemKind.NextProfitPct, BidItemKind.BuyBack, BidItemKind.WageContribution };
        private static readonly string[] AchievementNames = { "League title", "Top-four finish", "FA Cup win", "European trophy" };

        private static string KindLabel(BidItemKind k) => k switch
        {
            BidItemKind.Instalments => "Instalments",
            BidItemKind.AfterApps => "After League Appearances",
            BidItemKind.PerApp => "Per League Appearance",
            BidItemKind.AfterGoals => "After League Goals",
            BidItemKind.CompetitionBonus => "Bonus After Competition Achievement",
            BidItemKind.NextSalePct => "Percentage Of Next Sale",
            BidItemKind.NextProfitPct => "Percentage Of Profit From Next Sale",
            BidItemKind.BuyBack => "Buy Back Price",
            _ => "Selling Team Wage Contribution",
        };

        public override VisualElement Build(string tab)
        {
            var my = MyClub;
            ChooseKind(my);
            if (_loan) return BuildLoan(tab);   // kiralık kipi (TransferOfferPage.Loan.cs)
            var bid = _bidId != 0 ? Session.GetBid(_bidId) : my == null ? null : Session.BidFor(my.Id, _p.Id);
            if (bid != null && _bidId == 0 && bid.Status != BidStatus.Accepted && bid.Status != BidStatus.Completed && _p.ClubId != bid.SellerClubId) bid = null;   // oyuncu kulüp değiştirdi: eski teklif bu kulüple değil
            bool selling = bid != null && my != null && bid.SellerClubId == my.Id;
            var seller = bid != null ? World.GetClub(bid.SellerClubId) : _p.ClubId.HasValue ? World.GetClub(_p.ClubId.Value) : null;
            var buyer = bid != null ? World.GetClub(bid.BuyerClubId) : my;
            var mode = ModeOf(bid, my, selling);
            // geçmiş: bu transferin bütün adımları; bugünkü durum son adımdır (yeni teklif yazılıyorsa onun ardından bir konum daha)
            var hist = History(bid);
            int live = hist.Count == 0 ? -1 : mode == Mode.Compose ? hist.Count : hist.Count - 1;
            int pos = live < 0 ? -1 : _hist < 0 || _hist > live ? live : _hist;
            bool past = pos >= 0 && pos < live;

            VisualElement outer, root;
            if (_embedded) outer = root = new VisualElement();
            else { var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.AddToClassList("page"); outer = scroll; root = scroll.contentContainer; }

            // --- Başlık: geri, karşı kulübün amblemi, oyuncu adı; sağda geçmişin okları ---
            var head = new VisualElement(); head.AddToClassList("row"); head.AddToClassList("player-head");
            if (!_embedded) { var back = new Button(() => UIShell.Instance.Back()) { text = "‹", tooltip = "Back" }; back.AddToClassList("back-btn"); head.Add(back); }
            var other = selling ? buyer : seller;
            if (other != null) { var badge = ClubLogos.Badge(other, 72, 21); badge.style.marginRight = 14; badge.style.alignSelf = Align.Center; head.Add(badge); }
            var titles = new VisualElement();
            var name = new Label(_p.Name); name.AddToClassList("player-name"); titles.Add(name);
            var sub = new Label(selling ? $"Transfer offer from {buyer?.DisplayName}" : $"Transfer offer to {seller?.DisplayName ?? "—"}"); sub.AddToClassList("player-sub"); titles.Add(sub);
            head.Add(titles);
            if (live >= 0)
            {
                var hsp = new VisualElement(); hsp.AddToClassList("grow"); head.Add(hsp);
                string cap = pos < hist.Count ? StepCaption(hist[pos].Step.ClubId, hist[pos].Step.ClubId == hist[pos].Bid.BuyerClubId, hist[pos].Step.Final, hist[pos].Step.Date) : "New offer";
                head.Add(HistNav(pos, live + 1, cap));
            }
            root.Add(head);

            // --- Gösterilecek şartlar ---
            BidTerms terms; bool editable = false; BidTerms compare = null;
            if (past) { terms = hist[pos].Step.Terms; compare = pos > 0 ? hist[pos - 1].Step.Terms : null; mode = Mode.View; }
            else
            {
                string key = $"{bid?.Id ?? 0}:{bid?.Round ?? 0}:{(bid == null ? -1 : (int)bid.Status)}";
                switch (mode)
                {
                    case Mode.Compose:
                        if (_draft == null || _draftKey != key) { _draft = bid != null ? bid.Offer.Clone() : new BidTerms { Fee = Money.RoundOffer(Knowledge.ValueRange(World, my, _p).low) }; _draftKey = key; }   // yeni teklif: bonservis kutusunda oyuncunun gördüğüm değer aralığının alt ucu (tek değerde değerin kendisi); retten sonra son teklifim
                        terms = _draft; editable = true; break;
                    case Mode.Countered:
                        if (_draft == null || _draftKey != key) { _draft = bid.Counter.Clone(); _draftKey = key; }
                        terms = _draft; editable = true; compare = bid.Offer;
                        break;
                    case Mode.Respond:
                        if (_draft == null || _draftKey != key) { _draft = bid.Offer.Clone(); _draftKey = key; }
                        terms = _draft; editable = true;
                        break;
                    case Mode.Waiting: terms = bid.Offer; break;
                    case Mode.RespondFinal: terms = bid.Offer; break;   // yapay zekâ alıcının son teklifi: düzenlenmez
                    case Mode.FinalCounter: terms = bid.Counter; compare = bid.Offer; break;
                    case Mode.Agreed: terms = bid.Agreed ?? bid.Table; break;
                    default: terms = bid?.Table; break;
                }
            }

            // --- Sağ: teklif ---
            var offer = Widget(selling ? $"OFFER FROM {(buyer?.DisplayName ?? "—").ToUpperInvariant()}" : $"TRANSFER OFFER · {(seller?.DisplayName ?? "—").ToUpperInvariant()}", out var ob, 1f);
            var kinds = _embedded || past ? null : KindToggle(my); if (kinds != null) ob.Add(kinds);   // Transfer Offer | Loan Offer
            var banner = past ? PastBanner(hist[pos].Step.ClubId == hist[pos].Bid.BuyerClubId, hist[pos].Step.Final, hist[pos].Step.ClubId, hist[pos].Step.Date, LastOfClosed(hist, pos) ? hist[pos].Bid.Status : (BidStatus?)null)
                       : Banner(bid, mode, selling, buyer, seller);
            if (banner != null) ob.Add(banner);

            long market = selling ? _p.Value : Knowledge.ValueEstimate(World, my, _p);
            // ligimizde oynamayan yapay zekâ alıcıda maç sayısı / gol / başarı ödemesi işlemez: eklenebilen ek ödeme yalnız taksit
            _feeKinds = selling && bid != null && bid.AiBuyer && !GameSession.TrackedBuyer(buyer) ? new[] { BidItemKind.Instalments } : FeeKinds;
            Label cVal = null; Button negBtn = null;
            bool buying = !selling && my != null;
            Action refresh = () =>
            {
                if (negBtn != null) { bool ch = NegChanged(bid); negBtn.SetEnabled(ch); negBtn.EnableInClassList("ready", ch); }   // NEGOTIATE: şartlar değiştiyse açık ve turuncu, değişmediyse gri ve kapalı
                if (terms == null || cVal == null) return;
                long c = terms.ConditionalMax;
                cVal.text = c > 0 ? "up to " + Money.Format(c) : "—";
            };

            if (terms == null) ob.Add(Muted("No offer on the table."));
            else
            {
                ob.Add(TermsView(terms, editable, compare, market, refresh, buyer));

                // Özet: koşullu ödemelerin en çoğu (maç, gol, başarı) · katılım günü
                var sum = new VisualElement(); sum.AddToClassList("row"); sum.AddToClassList("bid-sum");
                var cBox = SumBox("CONDITIONAL", out cVal, out _); cBox.style.marginLeft = 0; cBox.tooltip = "The most the appearance, goal and competition payments can add up to"; sum.Add(cBox);
                var tw = World.Calendar.TransferWindow(World.Calendar.Today);
                // Pencerenin son günü (GameSession.DeadlineDay): yapay zekâ kulübünün yanıtını bekleyecek alım bu pencereye yetişmez — yanıt akşam gelir, anlaşılırsa oyuncu sıradaki açılışta katılır;
                // kulübün masadaki şartlarını kabul etmek (Countered) yetişir. Yapay zekâ alıcının teklifine son gün karşı teklif verilmez (kabul ya da ret).
                bool deadline = Session.DeadlineDay;
                bool late = deadline && !selling && seller != null && !seller.IsHuman && (mode == Mode.Compose || mode == Mode.Waiting || mode == Mode.Countered);
                var jBox = SumBox(selling ? "LEAVES" : "JOINS", out var jVal, out var jNote); jVal.style.width = StyleKeyword.Auto;
                jVal.text = bid != null && bid.Status == BidStatus.Completed ? "completed" : tw.open && !(late && mode != Mode.Countered) ? "at once — window open" : Session.NextWindowOpening().ToString("d MMMM yyyy", Ui);
                if (late) { jNote.text = mode == Mode.Countered ? "deadline day — a new offer will miss this window" : "deadline day — too late for this window"; jNote.style.color = AttrLow; }
                else if (deadline && selling && bid != null && bid.AiBuyer && mode == Mode.Respond) { jNote.text = "deadline day — no time for a counter-offer"; jNote.style.color = AttrLow; }
                sum.Add(jBox);
                ob.Add(sum);
            }

            // --- Düğmeler (yalnız bugünkü durumda) ---
            if (!past)
            {
                var act = new VisualElement(); act.AddToClassList("row"); act.AddToClassList("neg-actions"); act.AddToClassList("bid-actions");
                var sp = new VisualElement(); sp.AddToClassList("grow"); act.Add(sp);
                switch (mode)
                {
                    case Mode.Compose:
                    {
                        act.Add(Primary("MAKE OFFER  ▶", () => Send(new TransferBidCommand { PlayerId = _p.Id, Terms = _draft.Clone() })));   // retten sonra da hemen yeni teklif yapılır (bekleme süresi yok)
                        if (!_embedded) act.Add(Tool("CANCEL", () => UIShell.Instance.Back()));
                        break;
                    }
                    case Mode.Waiting:
                        act.Add(Tool("WITHDRAW OFFER", () => Send(new TransferBidWithdrawCommand { BidId = bid.Id }, close: false), danger: true));
                        break;
                    case Mode.Countered:
                    {
                        var acc = Primary("ACCEPT THEIR TERMS", () => Send(new TransferBidCommand { PlayerId = _p.Id, AcceptCounter = true }));
                        act.Add(acc);
                        act.Add(Tool("MAKE NEW OFFER  ▶", () => Send(new TransferBidCommand { PlayerId = _p.Id, Terms = _draft.Clone() })));
                        act.Add(Tool("WITHDRAW", () => Send(new TransferBidWithdrawCommand { BidId = bid.Id }, close: false), danger: true));
                        break;
                    }
                    case Mode.FinalCounter:
                    {
                        var acc = Primary("ACCEPT", () => Send(new TransferBidCommand { PlayerId = _p.Id, AcceptCounter = true }));
                        act.Add(acc);
                        act.Add(Tool("WITHDRAW", () => Send(new TransferBidWithdrawCommand { BidId = bid.Id }, close: false), danger: true));
                        break;
                    }
                    case Mode.Agreed: break;   // sözleşme görüşmesi buradan açılmaz: oyuncunun menajeri 1–2 gün sonra gelir, gelen kutusundaki yanıt zorunlu mesaj Contract sekmesine götürür
                    case Mode.RespondFinal:
                        act.Add(Primary("ACCEPT", () => Send(new TransferBidRespondCommand { BidId = bid.Id, Action = 1 })));
                        act.Add(Tool("REJECT", () => Send(new TransferBidRespondCommand { BidId = bid.Id, Action = 2 }), danger: true));
                        break;
                    case Mode.Respond:
                    {
                        act.Add(Primary("ACCEPT", () => Send(new TransferBidRespondCommand { BidId = bid.Id, Action = 1 })));
                        var neg = Tool("NEGOTIATE  ▶", () =>
                        {
                            if (!NegChanged(bid)) return;
                            Send(new TransferBidRespondCommand { BidId = bid.Id, Action = 3, Terms = _draft.Clone() });
                        });
                        neg.AddToClassList("bid-neg"); negBtn = neg;
                        if (!(Session.DeadlineDay && bid.AiBuyer)) act.Add(neg);   // pencerenin son günü yapay zekâ alıcıya karşı teklif verilmez: kabul ya da ret
                        act.Add(Tool("REJECT", () => Send(new TransferBidRespondCommand { BidId = bid.Id, Action = 2 }), danger: true));
                        break;
                    }
                }
                ob.Add(act);
            }
            refresh();

            // --- Sol sütun: oyuncu kartı + bütçe ---
            var left = Stack(0f, PlayerCard(my), buying ? BudgetCard(my) : ClubCard(selling ? buyer : seller));
            left.style.width = 300; left.style.flexShrink = 0;
            root.Add(Row(left, offer));
            return outer;
        }

        // ---------- Geçmiş (ileri / geri) ----------

        /// <summary>Bu transferin geçmişi: aynı oyuncu için aynı alıcı ile satıcı arasındaki bütün transfer teklifleri (sırayla) ve her birinin adımları — reddedilip yeniden yapılan teklif dâhil.</summary>
        private List<(TransferBid Bid, BidStep Step)> History(TransferBid bid)
            => bid == null ? new List<(TransferBid, BidStep)>()
             : World.Bids.Where(b => b.PlayerId == bid.PlayerId && b.BuyerClubId == bid.BuyerClubId && b.SellerClubId == bid.SellerClubId).OrderBy(b => b.Id).SelectMany(b => b.Steps.Select(s => (b, s))).ToList();

        /// <summary>Adım kendi teklifinin son adımı ve o teklif kapanmış mı (sonucu — ret, çekilme, anlaşma… — geçmiş şeridinde yazar).</summary>
        private static bool LastOfClosed<TBid, TStep>(List<(TBid Bid, TStep Step)> hist, int pos) where TBid : class
            => pos + 1 >= hist.Count || !ReferenceEquals(hist[pos + 1].Bid, hist[pos].Bid);

        /// <summary>Okların ortasındaki açıklama: adımın türü (teklif · karşı teklif · son teklif), öneren kulüp ve günü.</summary>
        private string StepCaption(int clubId, bool byBuyer, bool final, DateTime date)
            => $"{(final ? "Final offer" : byBuyer ? "Offer" : "Counter-offer")} · {World.GetClub(clubId)?.DisplayName ?? "—"} · {date.ToString("d MMM yyyy", Ui)}";

        /// <summary>Geçmişin okları (başlığın sağında, büyük): ◀ önceki hâl · konum / toplam ve adımın açıklaması · ▶ sonraki hâl. En sağdaki bugünkü durumdur.</summary>
        private VisualElement HistNav(int pos, int total, string caption)
        {
            var nav = new VisualElement(); nav.AddToClassList("row"); nav.AddToClassList("hist-nav");
            var prev = new Button(() => { _hist = Math.Max(0, pos - 1); Redraw(); }) { text = "◀", tooltip = "Earlier" }; prev.AddToClassList("hist-btn"); prev.SetEnabled(pos > 0); nav.Add(prev);
            var mid = new VisualElement(); mid.AddToClassList("hist-mid");
            var n = new Label($"{pos + 1} / {total}"); n.AddToClassList("hist-pos"); mid.Add(n);
            var c = new Label(ClubNames.Shorten(World, caption)); c.AddToClassList("hist-caption"); mid.Add(c);
            nav.Add(mid);
            var next = new Button(() => { _hist = pos + 1 >= total - 1 ? -1 : pos + 1; Redraw(); }) { text = "▶", tooltip = pos + 1 >= total - 1 ? "Now" : "Later" }; next.AddToClassList("hist-btn"); next.SetEnabled(pos < total - 1); nav.Add(next);
            return nav;
        }

        /// <summary>Geçmiş adımın şeridi: türü, kimin ve ne zaman; teklifin son adımıysa sonucu (accepted · rejected · withdrawn …).</summary>
        private VisualElement PastBanner(bool byBuyer, bool final, int clubId, DateTime date, BidStatus? outcome)
        {
            string tag = final ? "FINAL OFFER" : byBuyer ? "OFFER" : "COUNTER-OFFER";
            string res = outcome switch
            {
                BidStatus.Accepted => "accepted", BidStatus.Completed => "accepted", BidStatus.Rejected => "rejected", BidStatus.Withdrawn => "withdrawn",
                BidStatus.Blocked => "blocked by the board", BidStatus.Refused => "the player refused", BidStatus.Lapsed => "fell through", _ => null,
            };
            string kind = outcome == BidStatus.Accepted || outcome == BidStatus.Completed ? "deal" : outcome == BidStatus.Rejected || outcome == BidStatus.Blocked || outcome == BidStatus.Refused ? "over" : "dropped";
            var box = new VisualElement(); box.AddToClassList("row"); box.AddToClassList("bid-banner"); box.AddToClassList(kind);
            var t = new Label(tag); t.AddToClassList("neg-tag"); t.AddToClassList(kind); box.Add(t);
            var l = new Label(ClubNames.Shorten(World, $"{World.GetClub(clubId)?.DisplayName ?? "—"} · {date.ToString("d MMMM yyyy", Ui)}{(res != null ? " — " + res : "")}")); l.AddToClassList("bid-banner-text"); box.Add(l);
            return box;
        }

        private Mode ModeOf(TransferBid bid, Club my, bool selling)
        {
            if (my == null) return Mode.View;
            if (bid == null) return _p.ClubId.HasValue && _p.ClubId != my.Id ? Mode.Compose : Mode.View;
            if (selling) return bid.Status == BidStatus.Sent && bid.SellerSeat == Boot.LocalSeat ? (bid.AiBuyer && bid.Final ? Mode.RespondFinal : Mode.Respond) : bid.Status == BidStatus.Accepted || bid.Status == BidStatus.Completed ? Mode.Agreed : Mode.View;
            if (bid.BuyerClubId != my.Id) return Mode.View;
            switch (bid.Status)
            {
                case BidStatus.Sent: return Mode.Waiting;
                case BidStatus.Countered: return bid.Counter == null ? Mode.View : bid.Final ? Mode.FinalCounter : Mode.Countered;   // kulübün son teklifi: kabul ya da çekilme
                case BidStatus.Accepted: case BidStatus.Completed: return Mode.Agreed;
                default: return _p.ClubId == bid.SellerClubId ? Mode.Compose : Mode.View;   // reddedildi / çekildi / düştü: yeni teklif yazılabilir
            }
        }

        /// <summary>Komutu gönderir. close: başarılıysa sayfa kapanır (önceki sayfaya dönülür) — teklif gönderildi ya da yanıt verildi; sonuç (kabul, ret, karşı teklif, kurul engeli)
        /// gelen kutusuna mesaj olarak gelir, FM'deki gibi. Geri çekmede sayfa açık kalır (şartlar yeniden yazılabilir).</summary>
        private void Send(Command cmd, bool close = true)
        {
            var r = Boot.Send(cmd);
            UIShell.Instance.Toast(r.Message);
            if (!r.Ok) return;
            _draftKey = null; _hist = -1;
            if (close && !_embedded) UIShell.Instance.Back(); else UIShell.Instance.Rebuild();   // gömülü: gelen kutusu yeniden çizilir (mesaj yanıtlandı, panel yeni durumu gösterir)
            UIShell.Instance.RefreshTopbarPublic();
        }

        /// <summary>Karşı teklif taslağı gelen tekliften farklı mı (NEGOTIATE yalnız o zaman açık).</summary>
        private bool NegChanged(TransferBid bid) => bid != null && _draft != null && TransferAi.Describe(_draft) != TransferAi.Describe(bid.Offer);
        private static Button Primary(string text, Action click) { var b = new Button(click) { text = text }; b.AddToClassList("setup-btn"); b.AddToClassList("compact"); b.style.marginLeft = 8; return b; }
        private static Button Tool(string text, Action click, bool danger = false) { var b = new Button(click) { text = text }; b.AddToClassList("tool-btn"); if (danger) b.AddToClassList("danger"); b.style.marginLeft = 8; return b; }

        /// <summary>Yanıt şeridi: durum etiketi + son yanıtın cümlesi (karşı teklifte kulübün istediği şartlar; yeni teklifte şerit yok).</summary>
        private VisualElement Banner(TransferBid bid, Mode mode, bool selling, Club buyer, Club seller)
        {
            if (bid == null) return null;
            string kind, tag, text;
            if (selling)
            {
                switch (bid.Status)
                {
                    case BidStatus.Sent: kind = "counter"; tag = mode == Mode.RespondFinal ? "FINAL OFFER" : "MUST RESPOND"; text = bid.AiBuyer && bid.Round > 1 ? bid.Response : $"{buyer?.DisplayName} offer {TransferAi.Describe(bid.Offer)}."; break;
                    case BidStatus.Countered: kind = "counter"; tag = "AWAITING REPLY"; text = $"Your terms are with {buyer?.DisplayName}."; break;
                    case BidStatus.Accepted when bid.AiBuyer:   // yapay zekâ alıcı: bonservis anlaşıldı — oyuncu sözleşme görüşmesinde → onayım bekleniyor (gelen kutusu) → onayladım: gidiş günü
                    {
                        var sale = World.Deals.LastOrDefault(d => d.Sale && d.BidId == bid.Id);
                        if (sale != null && sale.SaleInTalks) { kind = "deal"; tag = "FEE AGREED"; text = $"He is in contract talks with {buyer?.DisplayName}."; }
                        else if (sale != null && sale.SaleAwaitingConfirm) { kind = "counter"; tag = "AWAITING CONFIRMATION"; text = Session.SaleConfirmDue(sale) ? "Accept, delay or cancel the sale in your inbox." : $"He has agreed a contract with {buyer?.DisplayName}."; }
                        else { kind = "deal"; tag = "SOLD"; text = sale?.CompletesOn != null ? $"He leaves for {buyer?.DisplayName} on {sale.CompletesOn.Value.ToString("d MMMM", Ui)}." : $"He leaves for {buyer?.DisplayName}."; }
                        break;
                    }
                    case BidStatus.Accepted: kind = "deal"; tag = "FEE AGREED"; text = $"{buyer?.DisplayName} are now talking to the player about a contract."; break;
                    case BidStatus.Completed: kind = "deal"; tag = "COMPLETED"; text = $"Sold to {buyer?.DisplayName}."; break;
                    case BidStatus.Rejected when bid.AiBuyer && World.Deals.Any(d => d.Sale && d.BidId == bid.Id && d.CalledOff): kind = "over"; tag = "CANCELLED"; text = "You called the sale off."; break;   // onay adımında iptal ettim
                    case BidStatus.Rejected: kind = "over"; tag = "REJECTED"; text = "You turned the offer down."; break;
                    case BidStatus.Blocked: kind = "over"; tag = "BOARD BLOCKED"; text = $"{buyer?.DisplayName}'s board blocked the transfer."; break;
                    case BidStatus.Refused when bid.AiBuyer && World.Deals.Any(d => d.Sale && d.BidId == bid.Id): kind = "over"; tag = "NO CONTRACT"; text = $"He could not agree a contract with {buyer?.DisplayName}."; break;   // sözleşme görüşmesinde anlaşamadı
                    case BidStatus.Refused: kind = "over"; tag = "PLAYER REFUSED"; text = $"He does not want to join {buyer?.DisplayName}."; break;
                    case BidStatus.Withdrawn: kind = "dropped"; tag = "WITHDRAWN"; text = bid.AiBuyer ? $"{buyer?.DisplayName} pulled out of the talks." : $"{buyer?.DisplayName} withdrew the offer."; break;
                    default: kind = "dropped"; tag = "OFF"; text = "The offer is off the table."; break;
                }
            }
            else
            {
                switch (bid.Status)
                {
                    case BidStatus.Sent: kind = "counter"; tag = "AWAITING REPLY"; text = bid.SellerSeat >= 0 ? $"{(string.IsNullOrEmpty(seller?.ManagerName) ? seller?.DisplayName : seller.ManagerName)} has to answer." : $"Sent on {bid.Opened.ToString("d MMMM", Ui)} — no answer yet."; break;
                    case BidStatus.Countered: kind = "counter"; tag = mode == Mode.FinalCounter ? "FINAL OFFER" : "COUNTER-OFFER"; text = bid.Response; break;   // etiket + kulübün yanıtı (istediği şartlar)
                    case BidStatus.Accepted: kind = "deal"; tag = "FEE AGREED"; text = bid.Response; break;
                    case BidStatus.Completed: kind = "deal"; tag = "COMPLETED"; text = "The transfer is complete."; break;
                    case BidStatus.Rejected: kind = "over"; tag = "REJECTED"; text = bid.Response; break;
                    case BidStatus.Blocked: kind = "over"; tag = "BOARD BLOCKED"; text = bid.Response; break;   // kulüp kabul etti, kurulum engelledi: daha düşük teklif yapılabilir
                    case BidStatus.Refused: kind = "over"; tag = "PLAYER REFUSED"; text = bid.Response; break;   // kulüp kabul etti, oyuncu gelmek istemedi
                    case BidStatus.Withdrawn: kind = "dropped"; tag = "WITHDRAWN"; text = bid.Response; break;
                    default: kind = "dropped"; tag = "OFF"; text = "The offer is off the table."; break;
                }
            }
            var box = new VisualElement(); box.AddToClassList("row"); box.AddToClassList("bid-banner"); box.AddToClassList(kind);
            var t = new Label(tag); t.AddToClassList("neg-tag"); t.AddToClassList(kind); box.Add(t);
            if (!string.IsNullOrEmpty(text)) { var l = new Label(ClubNames.Shorten(World, text)); l.AddToClassList("bid-banner-text"); box.Add(l); }
            return box;
        }

        private static VisualElement SumBox(string title, out Label value, out Label note)
        {
            var box = new VisualElement(); box.AddToClassList("neg-total");
            var t = new Label(title); t.AddToClassList("neg-total-title"); box.Add(t);
            value = new Label(); value.AddToClassList("neg-total-value"); box.Add(value);
            note = new Label(); note.AddToClassList("neg-total-note"); box.Add(note);
            return box;
        }

        // ---------- Şartlar ----------

        /// <summary>Şartların gövdesi: TRANSFER FEE satırı, ADDITIONAL FEES, ADDITIONAL CLAUSES ve PLAYERS TO EXCHANGE bölümleri. editable: kutular ve "+ ADD" listeleri açık;
        /// compare: önceki teklifim — karşı teklifte değişen kalem vurgulanır. exFrom: takas oyuncularını veren kulüp (teklifin alıcısı) — düzenlemede "+ ADD PLAYER" listesi onun kadrosudur.</summary>
        private VisualElement TermsView(BidTerms t, bool editable, BidTerms compare, long market, Action changed, Club exFrom = null)
        {
            var box = new VisualElement(); box.AddToClassList("bid-terms");
            var d = GameConfig.Current.TransferOfferDefaults;

            // TRANSFER FEE
            box.Add(Section("TRANSFER FEE", null));
            var fr = ItemRow("Transfer Fee", compare != null && compare.Fee != t.Fee ? $"You offered {Money.Format(compare.Fee)}" : null);
            if (editable)
            {
                long step = FeeStepOf(market);
                TextField feeBox = null;
                var minus = new Button(() => { t.Fee = Math.Max(0, t.Fee - step); feeBox.SetValueWithoutNotify(BoxText(t.Fee)); changed(); }) { text = "−" }; minus.AddToClassList("tool-btn"); minus.AddToClassList("bid-step"); fr.Add(minus);
                feeBox = MoneyBox(t.Fee, 96, v => { t.Fee = v; changed(); }, null); feeBox.tooltip = "Paid on the day he joins. No suffix = millions (12 = €12M), or 540K"; fr.Add(feeBox);
                var plus = new Button(() => { t.Fee += step; feeBox.SetValueWithoutNotify(BoxText(t.Fee)); changed(); }) { text = "+" }; plus.AddToClassList("tool-btn"); plus.AddToClassList("bid-step"); fr.Add(plus);
                fr.Add(Txt("up front"));
            }
            else
            {
                var v = new Label(Money.Format(t.Fee)); v.AddToClassList("bid-val"); fr.Add(v);
                fr.Add(Txt("up front"));
            }
            box.Add(fr);

            foreach (var (title, kinds, add) in new[] { ("ADDITIONAL FEES", FeeKinds, "+ ADD FEE"), ("ADDITIONAL CLAUSES", ClauseKinds, "+ ADD CLAUSE") })
            {
                box.Add(Section(title, editable ? AddMenu(add, t, kinds == FeeKinds ? _feeKinds : kinds, market) : null));
                var items = t.Items.Where(i => kinds.Contains(i.Kind)).ToList();
                if (items.Count == 0) { var none = Muted("None"); none.AddToClassList("bid-none"); box.Add(none); }
                foreach (var it in items)
                {
                    var was = compare?.Find(it.Kind);
                    string note = compare == null ? null : was == null ? "Added by them" : TransferAi.Describe(was) != TransferAi.Describe(it) ? "You offered " + TransferAi.Describe(was) : null;
                    var row = ItemRow(KindLabel(it.Kind), note);
                    if (editable)
                    {
                        Editors(row, it, market, changed);
                        row.Add(Grow());
                        var item = it;
                        var rm = new Button(() => { t.Items.Remove(item); Redraw(); }) { text = "✕", tooltip = "Remove" }; rm.AddToClassList("tool-btn"); rm.AddToClassList("bid-step"); row.Add(rm);
                    }
                    else
                    {
                        var v = new Label(TransferAi.Describe(it)); v.AddToClassList("bid-val"); row.Add(v);
                    }
                    box.Add(row);
                }
            }
            // PLAYERS TO EXCHANGE (takas; karar): alıcı kulübün teklife eklenen oyuncuları — satırda ad, mevki ve yaş, VIEW oyuncu sayfasını açar; düzenlemede ✕ ve "+ ADD PLAYER" (en çok TransferExchangeMax)
            {
                int max = Math.Max(0, GameConfig.Current.TransferExchangeMax);
                var ex = t.Items.Where(i => i.Kind == BidItemKind.ExchangePlayer).ToList();
                bool canAdd = editable && exFrom != null && max > 0;
                if (canAdd || ex.Count > 0)
                {
                    box.Add(Section("PLAYERS TO EXCHANGE", canAdd ? ExchangeMenu(t, exFrom, max) : null));
                    if (ex.Count == 0) { var none = Muted("None"); none.AddToClassList("bid-none"); box.Add(none); }
                    foreach (var it in ex)
                    {
                        var x = World.GetPlayer(it.N);
                        bool was = compare == null || compare.Items.Any(i => i.Kind == BidItemKind.ExchangePlayer && i.N == it.N);
                        var row = ItemRow(x?.Name ?? "—", was ? null : "Added by them");
                        var v = new Label(x == null ? "" : $"{PositionFormat.Fm(x.Position, x.AltPositions)}, {x.Age}"); v.AddToClassList("bid-val"); row.Add(v);
                        if (x != null) { var px = x; var view = new Button(() => OpenPlayer(px)) { text = "VIEW" }; view.AddToClassList("tool-btn"); view.style.marginLeft = 8; row.Add(view); }
                        if (editable)
                        {
                            row.Add(Grow());
                            var item = it;
                            var rm = new Button(() => { t.Items.Remove(item); Redraw(); }) { text = "✕", tooltip = "Remove" }; rm.AddToClassList("tool-btn"); rm.AddToClassList("bid-step"); row.Add(rm);
                        }
                        box.Add(row);
                    }
                    if (compare != null)
                        foreach (var gone in compare.Items.Where(i => i.Kind == BidItemKind.ExchangePlayer && !ex.Any(e => e.N == i.N)))
                        { var m = Muted($"{World.GetPlayer(gone.N)?.Name ?? "—"} — taken out by them"); m.AddToClassList("bid-none"); box.Add(m); }
                }
            }
            return box;
        }

        /// <summary>"+ ADD PLAYER" listesi (takas): veren kulübün A takımı ve U21 oyuncuları — teklifin oyuncusu, eklenmişler, kiralık işi olan ve futbolu bırakan hariç —, mevki ve ad sırasıyla
        /// (güce göre sıralanmaz: başka kulübün kadrosunda gizli bilgi sızmaz). Sınır dolunca kapalı. Seçilen oyuncu teklife eklenir; uygunluğunu komut denetler.</summary>
        private VisualElement ExchangeMenu(BidTerms t, Club from, int max)
        {
            var have = new HashSet<int>(t.ExchangeIds);
            var pool = World.PlayersOf(from).Concat(World.YouthOf(from)).Where(x => x.Id != _p.Id && !have.Contains(x.Id) && !x.Retiring && !x.Retired && World.LoanLive(x.Id) == null)
                .GroupBy(x => x.Id).Select(g => g.First()).OrderBy(x => (int)x.Position).ThenBy(x => x.Name).ToList();
            var choices = new List<string> { "+ ADD PLAYER" }; choices.AddRange(pool.Select(x => $"{x.Name} ({PositionFormat.Fm(x.Position, x.AltPositions)}, {x.Age})"));
            var dd = new DropdownField(choices, 0); dd.AddToClassList("years-dd"); dd.AddToClassList("bid-add");
            dd.SetEnabled(have.Count < max && pool.Count > 0);
            dd.RegisterValueChangedCallback(e =>
            {
                int i = dd.index - 1; if (i < 0 || i >= pool.Count) return;
                t.Items.Add(new BidItem { Kind = BidItemKind.ExchangePlayer, N = pool[i].Id });
                Redraw();
            });
            return dd;
        }

        private static int Def(int[] d, int i, int fallback) => d != null && i < d.Length ? d[i] : fallback;
        /// <summary>Bonservis kutusunun ve kalem tutarlarının − / + adımı: piyasa değerinin TransferOfferDefaults[5] yüzdesi, bonservis adımına yuvarlanır.</summary>
        private static long FeeStepOf(long market) => Math.Max(Money.FeeStep(Math.Max(1, market)), Money.RoundFee(market * Def(GameConfig.Current.TransferOfferDefaults, 5, 5) / 100));
        /// <summary>Maç başı ödemenin yuvarlama birimi (TransferAi.Normalize ile aynı).</summary>
        private const long PerAppUnit = 10_000;

        private static VisualElement Section(string title, VisualElement right)
        {
            var r = new VisualElement(); r.AddToClassList("row"); r.AddToClassList("bid-section");
            var l = new Label(title); l.AddToClassList("bid-section-title"); r.Add(l);
            r.Add(Grow());
            if (right != null) r.Add(right);
            return r;
        }

        private static VisualElement ItemRow(string title, string note)
        {
            var r = new VisualElement(); r.AddToClassList("row"); r.AddToClassList("bid-row");
            var l = new Label(title); l.AddToClassList("bid-row-title"); r.Add(l);
            if (note != null) { r.AddToClassList("changed"); r.tooltip = note; }
            return r;
        }

        private static VisualElement Grow() { var s = new VisualElement(); s.AddToClassList("grow"); return s; }
        private static Label Txt(string text) { var l = new Label(text); l.AddToClassList("bid-txt"); return l; }
        /// <summary>Tutar kutusunun yazısı: sıfır boş görünür (ön değer yok).</summary>
        private static string BoxText(long v) => v > 0 ? MoneyText(v) : "";

        private TextField MoneyBox(long value, float width, Action<long> set, Func<string, long> parse)
        {
            var ps = parse ?? new Func<string, long>(ParseMoney);
            var f = new TextField { value = BoxText(value) }; f.AddToClassList("draft-search"); f.AddToClassList("range"); f.AddToClassList("bid-box"); f.style.width = width;
            f.RegisterValueChangedCallback(e => set(ps(e.newValue)));
            return f;
        }

        private static TextField IntBox(int value, Action<int> set)
        {
            var f = new TextField { value = value.ToString() }; f.AddToClassList("draft-search"); f.AddToClassList("range"); f.AddToClassList("bid-box"); f.style.width = 52;
            f.RegisterValueChangedCallback(e => { if (int.TryParse((e.newValue ?? "").Trim(), out int v)) set(Math.Max(0, v)); });
            return f;
        }

        /// <summary>Maç başı ödeme kutusu: ek yoksa BİN sayılır ("20" → €20K).</summary>
        private static long ParsePerApp(string text)
        {
            string t = (text ?? "").Trim();
            return t.Length > 0 && (char.IsDigit(t[t.Length - 1]) || t[t.Length - 1] == '.') ? ParseMoney(t.TrimEnd('.') + "K") : ParseMoney(t);
        }

        /// <summary>Kalemin kutuları (türüne göre): tutar, sayı, yüzde, ay, başarı — tutar ve sayı kutuları − / + düğmeli (ContractOfferPage.MoneyStepper / IntStepper).
        /// Tutar adımı bonservis satırınınki (FeeStepOf); maç başı ödemede bunun ön değerdeki maç sayısına bölümü. Sayı adımları GameConfig.TransferOfferSteps [lig maçı, gol, yüzde,
        /// maaş katkısı ayı, taksit ayı]. Sayı kutuları sınırlıdır (TransferAi: taksit süresi InstalmentMonths — en çok 12 ay —, MaxCount, MaxSharePct, MaxWagePct, MaxWageMonths):
        /// − / + sınırda durur, elle yazılan sayı üst sınıra çekilir, ipucunda aralık yazar.</summary>
        private void Editors(VisualElement row, BidItem it, long market, Action changed)
        {
            var st = GameConfig.Current.TransferOfferSteps;
            long step = FeeStepOf(market);
            int apps = Math.Max(1, Def(st, 0, 5)), goals = Math.Max(1, Def(st, 1, 1)), pct = Math.Max(1, Def(st, 2, 5)), months = Math.Max(1, Def(st, 3, 6)), instStep = Math.Max(1, Def(st, 4, 3));
            var (instMin, instMax) = TransferAi.InstalmentMonths();   // taksit süresi sınırları (ay)
            Action<long> amount = v => { it.Amount = v; changed(); };
            Func<long> money = () => step;
            switch (it.Kind)
            {
                case BidItemKind.Instalments:
                    ContractOfferPage.MoneyStepper(row, it.Amount, 84, amount, ParseMoney, money); row.Add(Txt("over")); ContractOfferPage.IntStepper(row, it.Months, v => it.Months = v, instStep, instMin, instMax); row.Add(Txt("months"));
                    break;
                case BidItemKind.AfterApps:
                    ContractOfferPage.MoneyStepper(row, it.Amount, 84, amount, ParseMoney, money); row.Add(Txt("after")); ContractOfferPage.IntStepper(row, it.N, v => it.N = v, apps, 1, TransferAi.MaxCount); row.Add(Txt("league apps"));
                    break;
                case BidItemKind.PerApp:
                {
                    long each = ContractOfferPage.NiceStep(step / (double)Math.Max(1, Def(GameConfig.Current.TransferOfferDefaults, 1, 20)), PerAppUnit);
                    ContractOfferPage.MoneyStepper(row, it.Amount, 84, amount, ParsePerApp, () => each); row.Add(Txt("each, up to")); ContractOfferPage.IntStepper(row, it.N, v => { it.N = v; changed(); }, apps, 1, TransferAi.MaxCount); row.Add(Txt("league apps"));
                    break;
                }
                case BidItemKind.AfterGoals:
                    ContractOfferPage.MoneyStepper(row, it.Amount, 84, amount, ParseMoney, money); row.Add(Txt("after")); ContractOfferPage.IntStepper(row, it.N, v => it.N = v, goals, 1, TransferAi.MaxCount); row.Add(Txt("league goals"));
                    break;
                case BidItemKind.CompetitionBonus:
                {
                    ContractOfferPage.MoneyStepper(row, it.Amount, 84, amount, ParseMoney, money); row.Add(Txt("for"));
                    var dd = new DropdownField(AchievementNames.ToList(), Math.Max(0, Math.Min(AchievementNames.Length - 1, it.Achievement - 1))); dd.AddToClassList("years-dd"); dd.style.width = 170;
                    dd.RegisterValueChangedCallback(e => it.Achievement = dd.index + 1);
                    row.Add(dd);
                    break;
                }
                case BidItemKind.NextSalePct:
                    ContractOfferPage.IntStepper(row, it.Pct, v => it.Pct = v, pct, 1, TransferAi.MaxSharePct); row.Add(Txt("% of the next transfer fee"));
                    break;
                case BidItemKind.NextProfitPct:
                    ContractOfferPage.IntStepper(row, it.Pct, v => it.Pct = v, pct, 1, TransferAi.MaxSharePct); row.Add(Txt("% of the profit from the next sale"));
                    break;
                case BidItemKind.BuyBack:
                    ContractOfferPage.MoneyStepper(row, it.Amount, 84, v => it.Amount = v, ParseMoney, money); row.Add(Txt("buy-back price for the selling club"));
                    break;
                default:
                    ContractOfferPage.IntStepper(row, it.Pct, v => it.Pct = v, pct, 1, TransferAi.MaxWagePct); row.Add(Txt("% of his wage for")); ContractOfferPage.IntStepper(row, it.Months, v => it.Months = v, months, 1, TransferAi.MaxWageMonths); row.Add(Txt("months"));
                    break;
            }
        }

        /// <summary>"+ ADD" listesi: şartlarda olmayan kalemler; seçilince ön değerleriyle eklenir (GameConfig.TransferOfferDefaults). Satış payı ile kâr payı birlikte eklenemez.</summary>
        private VisualElement AddMenu(string caption, BidTerms t, BidItemKind[] kinds, long market)
        {
            bool Free(BidItemKind k) => t.Find(k) == null
                && !(k == BidItemKind.NextSalePct && t.Find(BidItemKind.NextProfitPct) != null) && !(k == BidItemKind.NextProfitPct && t.Find(BidItemKind.NextSalePct) != null);
            var free = kinds.Where(Free).ToList();
            var choices = new List<string> { caption }; choices.AddRange(free.Select(KindLabel));
            var dd = new DropdownField(choices, 0); dd.AddToClassList("years-dd"); dd.AddToClassList("bid-add");
            dd.SetEnabled(free.Count > 0);
            dd.RegisterValueChangedCallback(e =>
            {
                int i = dd.index - 1; if (i < 0 || i >= free.Count) return;
                t.Items.Add(NewItem(free[i], market));
                Redraw();
            });
            return dd;
        }

        private BidItem NewItem(BidItemKind k, long market)
        {
            var d = GameConfig.Current.TransferOfferDefaults;
            long amount = Money.RoundOffer(market * Def(d, 0, 10) / 100);
            int apps = Math.Max(1, Def(d, 1, 20)), goals = Math.Max(1, Def(d, 2, 10)), months = Math.Max(2, Def(d, 3, 12)), pct = Math.Max(1, Def(d, 4, 10));
            var it = new BidItem { Kind = k };
            switch (k)
            {
                case BidItemKind.Instalments: { var (lo, hi) = TransferAi.InstalmentMonths(); it.Amount = amount; it.Months = Math.Max(lo, Math.Min(hi, months)); break; }   // ön değer sınırların içinde
                case BidItemKind.AfterApps: it.Amount = amount; it.N = apps; break;
                case BidItemKind.PerApp: it.Amount = Math.Max(PerAppUnit, amount / apps / PerAppUnit * PerAppUnit); it.N = apps; break;
                case BidItemKind.AfterGoals: it.Amount = amount; it.N = goals; break;
                case BidItemKind.CompetitionBonus: it.Amount = amount; it.Achievement = (int)BidAchievement.TopFour; break;
                case BidItemKind.NextSalePct: case BidItemKind.NextProfitPct: it.Pct = pct; break;
                case BidItemKind.BuyBack: it.Amount = Money.RoundOffer((long)Math.Round(market * GameConfig.Current.TransferBuyBackGrowth)); break;
                default: it.Pct = pct; it.Months = months; break;
            }
            return it;
        }

        // ---------- Sol sütun ----------

        private VisualElement PlayerCard(Club my)
        {
            var w = Widget("PLAYER", out var body, 0f);
            var nm = new Label(_p.Name); nm.AddToClassList("bid-name"); nm.AddToClassList("link"); nm.RegisterCallback<ClickEvent>(_ => OpenPlayer(_p)); PlayerMenu.Attach(nm, _p); body.Add(nm);
            var l2 = new VisualElement(); l2.AddToClassList("row"); l2.style.alignItems = Align.Center; l2.style.marginTop = 2; l2.style.marginBottom = 4;
            var pos = new Label(_p.Position.ToString()); pos.AddToClassList("auc-pos"); pos.AddToClassList(PosClass(_p.Position)); l2.Add(pos);
            l2.Add(Muted($"{_p.Age} yrs · ")); l2.Add(Flags.Icon(_p.Nation)); l2.Add(Muted($" {_p.Nation}"));
            body.Add(l2);
            var stars = new VisualElement(); stars.AddToClassList("row"); stars.style.alignItems = Align.Center; stars.style.marginBottom = 6;
            var (caLo, caHi) = Knowledge.CaRange(World, my, _p); var (paLo, paHi) = Knowledge.PaRange(World, my, _p);
            stars.Add(Muted("CA ")); stars.Add(MakeStars(caLo, false, 11, caHi)); stars.Add(Muted("  PA ")); stars.Add(MakeStars(paLo, true, 11, paHi));
            body.Add(stars);

            var tag = PriceTag.For(World, my, _p); tag.style.width = Knowledge.ValueIsRange(World, my, _p) ? 140 : 96;
            body.Add(Kv("TRANSFER VALUE", tag));
            body.Add(Kv("WAGE", Knowledge.WageKnown(World, my, _p) ? WageModel.Annual(_p.Wage) : "unknown"));
            var exp = ContractTerms.Expires(_p);
            body.Add(Kv("CONTRACT", exp.HasValue ? "until " + exp.Value.ToString("MMMM yyyy", Ui) : "—"));
            body.Add(Kv("TRANSFER STATUS", _p.TransferListed ? (_p.AskingPrice > 0 ? "Listed · " + Money.Format(_p.AskingPrice) : "Listed") : Session.OfferPending(_p) ? "Offered · " + Money.Format(_p.OfferPrice) : "Not listed"));
            var ln = World.LoanLive(_p.Id);
            body.Add(Kv("LOAN STATUS", ln != null ? (ln.Status == LoanStatus.Active ? $"On loan from {World.GetClub(ln.FromClubId)?.DisplayName}" : $"Joins {World.GetClub(ln.ToClubId)?.DisplayName} on loan") : _p.LoanListed ? "Available for loan" : "Not listed"));
            body.Add(Kv("BIDS MADE", Session.BidsMade(_p.Id).ToString()));
            body.Add(Kv("CLUBS INTERESTED", Session.ClubsInterested(_p.Id).ToString()));
            var interest = InterestLabel(World, my, _p);   // oyuncunun kulübüme gelmeye isteği (kendi oyuncuma gelen teklifte yok)
            if (interest != null) { interest.AddToClassList("bid-v"); body.Add(Kv("INTEREST", interest)); }
            return w;
        }

        private VisualElement BudgetCard(Club my)
        {
            var w = Widget("BUDGET", out var body, 0f);
            var v = new Label(Money.Format(my.TransferBudget)); v.AddToClassList("budget-big"); v.style.marginRight = 0;
            body.Add(Kv("TRANSFER BUDGET", v));
            long wages = my.PlayerIds.Concat(my.YouthPlayerIds).Select(World.GetPlayer).Where(x => x != null).Sum(x => x.Wage);   // A takımı + U21
            body.Add(Kv("WAGE BILL", WageModel.Annual(wages)));
            return w;
        }

        private VisualElement ClubCard(Club club)
        {
            var w = Widget("CLUB", out var body, 0f);
            if (club == null) { body.Add(Muted("—")); return w; }
            var r = new VisualElement(); r.AddToClassList("row"); r.style.alignItems = Align.Center;
            var lg = ClubLogos.Badge(club, 28, 10); lg.style.marginRight = 8; r.Add(lg);
            var n = Line(club.DisplayName, "hdr-strong"); n.AddToClassList("link"); n.style.marginBottom = 0; n.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(club)); r.Add(n);
            body.Add(r);
            if (!string.IsNullOrEmpty(club.ManagerName)) { var m = Line("Manager: " + club.ManagerName, "muted"); m.style.marginTop = 4; body.Add(m); }
            return w;
        }

        private static VisualElement Kv(string k, VisualElement v)
        {
            var r = new VisualElement(); r.AddToClassList("row"); r.AddToClassList("bid-kv");
            var kl = new Label(k); kl.AddToClassList("bid-k"); r.Add(kl);
            r.Add(Grow()); r.Add(v);
            return r;
        }
        private static VisualElement Kv(string k, string v) { var vl = new Label(v); vl.AddToClassList("bid-v"); return Kv(k, vl); }
    }
}
