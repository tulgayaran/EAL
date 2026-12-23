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
    /// Oyuncu sayfası (FM "Player › Overview" düzeni, bkz. Şema 12). Herhangi bir listede oyuncuya tıklayınca açılır; "‹" ile geri.
    /// Üst: kimlik kartı · sözleşme kartı · antrenör özeti (CA / PA yıldızı).
    /// Orta: mevki haritası + rol/görev · nitelikler (Teknik / Zihinsel / Fizik; kaleciye Kaleci; FM ölçeği 1–20) · bilgi paneli.
    /// Alt widget'lar: FITNESS · DEVELOPMENT (niteliklerin değişimi; başlığı "DEVELOPMENT ›" tıklanınca grafik penceresi — DevelopmentWindow) · CONTRACT · BANS · FORM · SEASON STATS · TRANSFER STATUS (bizim teklif
    /// görüşmemizin durumu); ilk sezon bitince en altta CAREER (sezon sezon toplamlar).
    /// Alınmayanlar (karar 2026-09-12): Dynamics, Biography, Playing Time Pathway, Plans.
    /// Elimizde olmayan veriler yer tutucu (soluk metin) — ilgili sistem gelince dolacak.
    /// </summary>
    public sealed class PlayerPage : Page
    {
        private readonly Player _p;
        private Position _hlPos;   // Highlight: hangi mevkinin nitelikleri vurgulansın (varsayılan ana mevki)
        private bool _hlWingBack;  // Highlight kanat bekte (WB L/R): _hlPos = LB/RB, kademe ve yıldız kanat bek puanından
        private static bool s_hlOn = false;   // Highlight açık/kapalı (onay kutusu; oturum boyunca hatırlanır) — oyun açılınca KAPALI
        public PlayerPage(Player p) { _p = p; _hlPos = p.Position; }

        public override string Id => "player";
        public override string Title => _p.Name;
        public override string Icon => "☺";
        public override IReadOnlyList<string> Tabs => new[] { "Overview", "Contract", "Compare" };   // üst şerit (FM'in Overview / Contract / … başlıkları); Transfer, Development, Reports… ilgili sistemlerle

        public override VisualElement Build(string tab)
        {
            var club = _p.ClubId.HasValue ? World.GetClub(_p.ClubId.Value) : null;
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.AddToClassList("page");
            var root = scroll.contentContainer;

            // --- Başlık: geri, ad, alt satır (her sekmede) ---
            var head = new VisualElement(); head.AddToClassList("row"); head.AddToClassList("player-head");
            var back = new Button(() => UIShell.Instance.Back()) { text = "‹", tooltip = "Back" }; back.AddToClassList("back-btn");
            head.Add(back);
            if (club != null) { var badge = ClubLogos.Badge(club, 72, 21); badge.style.marginRight = 14; badge.style.alignSelf = Align.Center; head.Add(badge); }
            var titles = new VisualElement();
            var name = new Label(_p.Name); name.AddToClassList("player-name"); titles.Add(name);
            var sub = new Label($"{PositionFormat.Fm(_p.Position, _p.AltPositions)}  ·  {club?.DisplayName ?? (_p.Retired ? "Retired" : "Free agent")}  ·  {_p.Age} years old  ·  {_p.Nation}{PlayerCols.RetInline(_p)}"); sub.AddToClassList("player-sub"); titles.Add(sub);   // bırakacağını açıklamış oyuncu: başlık satırında tam cümle, emeklilik renginde
            head.Add(titles);
            root.Add(head);

            if (tab == "Contract") { root.Add(ContractTab(club)); return scroll; }
            if (tab == "Compare") { root.Add(CompareTab()); return scroll; }

            // --- Üst kartlar ---
            root.Add(Row(IdentityCard(club), ContractCard(club), CoachSummaryCard(club)));

            // --- Orta: mevkiler · nitelikler · bilgi ---
            root.Add(Row(PositionsPanel(), AttributesPanel(), InfoPanel()));

            // --- Widget satırı 1 ---
            root.Add(Row(
                FitnessWidget(),
                DevelopmentWidget(),
                ContractWidget(club),
                PlaceholderWidget("BANS", "No bans", "", "Premier League · FA Cup · UEFA: card counters arrive with the match engine")));

            // --- Widget satırı 2 ---
            root.Add(Row(
                FormWidget(),
                SeasonStatsWidget(),
                TransferStatusWidget()));

            // --- Widget satırı 3: kariyer (arşivde en az bir sezon varken) ---
            if (World.History.Count > 0) root.Add(Row(CareerWidget()));

            return scroll;
        }

        // ---------- Üst kartlar ----------
        private VisualElement IdentityCard(Club club)
        {
            var w = Widget(null, out var body, 1.2f);
            var row = new VisualElement(); row.AddToClassList("row");
            var photo = new Label(Initials(_p.Name)); photo.AddToClassList("photo"); row.Add(photo);
            var col = new VisualElement(); col.style.marginLeft = 10; col.style.justifyContent = Justify.Center;
            col.Add(Flags.WithName(_p.Nation, "hdr-strong", 1.5f));   // bayrak 42×32
            col.Add(Line($"{_p.Age} years old", null));
            col.Add(Line($"{_p.HeightCm} cm", "muted"));
            col.Add(Line("Caps: —", "muted"));
            row.Add(col);
            body.Add(row);
            return w;
        }

        /// <summary>Bu oyuncunun maaşı bana görünüyor mu (Knowledge.WageKnown: draft boyunca herkesinki, sonra yalnız kendi oyuncularımızınki).</summary>
        private bool WageKnown => Knowledge.WageKnown(World, MyClub, _p);

        /// <summary>"Value" + fiyat etiketi (tek değer ya da aralık; Knowledge.ValueRange); veriden gelmeyen tek değerde "(estimated)".</summary>
        private VisualElement ValueRow()
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center; row.style.marginTop = 2; row.style.marginBottom = 2;
            var l = Line("Value", null); l.style.marginRight = 8; row.Add(l);
            row.Add(PriceTag.For(World, MyClub, _p));
            return row;
        }

        private VisualElement ContractCard(Club club)
        {
            var w = Widget(null, out var body, 1.2f);
            body.Add(Line(club != null ? $"Contracted to {club.DisplayName}" : _p.Retired ? "Retired" : "Free agent", "hdr-strong"));
            body.Add(ValueRow());
            body.Add(Line($"Wage: {(WageKnown ? $"{WageModel.Annual(_p.Wage)}  ({WageModel.Weekly(_p.Wage)})" : "unknown")} · contract until: {(_p.ContractUntil > 0 ? "June " + _p.ContractUntil : "—")}", null));
            body.Add(Line("Squad status: —", "muted"));
            return w;
        }

        /// <summary>
        /// CONTRACT sekmesi: sözleşme kartı (FM düzeni, üç sütun; BONUSES sütununda sözleşmenin primleri, CLAUSES sütununda sözleşme maddeleri ve oyuncunun transferinden süren maddeler).
        /// Kendi oyuncumda kadro / liste düğmeleri ve oyuncuya gelen teklifler (ANSWER OFFER → teklif sayfası). Başka kulübün oyuncusunda MAKE A TRANSFER OFFER teklif sayfasını (TransferOfferPage) açar:
        /// önce kulüple anlaşılır; kulüp kabul edince oyuncunun menajeri gelir ve CONTRACT TALKS düğmesi sözleşme sayfasını (ContractOfferPage) açar.
        /// Serbest oyuncuda MAKE AN OFFER görüşmeyi açar (ContractOfferCommand) ve doğrudan sözleşme sayfasına götürür. Pencere kapalıyken de görüşülür: oyuncu imzalayınca garanti bonservis,
        /// imza parası ve menajer ücreti bütçeden ayrılır, oyuncu pencere açılınca katılır. Masadan kalkan menajer o sezon bir daha görüşmez.
        /// </summary>
        private VisualElement ContractTab(Club club)
        {
            var box = new VisualElement();
            box.Add(ContractCardBody(club));
            var my = MyClub; bool own = my != null && _p.ClubId == my.Id;
            var liveLoan = World.LoanLive(_p.Id);
            bool borrowed = own && liveLoan != null && liveLoan.ToClubId == my.Id;   // bana kiralık gelmiş: benim değil — liste / satış / U21 düğmeleri yok
            bool lentOut = my != null && liveLoan != null && liveLoan.Status == LoanStatus.Active && liveLoan.FromClubId == my.Id;   // benim oyuncum, kiralıkta
            if (my != null) LoanRows(box, my, own, liveLoan);
            if (own && !borrowed)
            {
                // Kendi oyuncum: A takımı ↔ U21 (SquadMoveCommand; U21'e inmek için yaş ≤ U21MaxAge)
                bool inYouth = my.YouthPlayerIds.Contains(_p.Id); int maxAge = SuperLig.Core.Model.GameConfig.Current.U21MaxAge;
                var row = new VisualElement(); row.AddToClassList("row"); row.style.marginTop = 10; row.style.alignItems = Align.Center;
                if (inYouth || _p.Age <= maxAge)
                {
                    var mv = new Button(() => { var r = Boot.Send(new SquadMoveCommand { PlayerId = _p.Id, ToYouth = !inYouth }); UIShell.Instance.Toast(r.Message); if (r.Ok) UIShell.Instance.Rebuild(); })
                    { text = inYouth ? "PROMOTE TO FIRST TEAM" : "MOVE TO U21 SQUAD", tooltip = inYouth ? "His wage joins the first-team bill" : "Leaves every tactic's line-up; his wage leaves the first-team bill" };
                    mv.AddToClassList("tool-btn"); mv.style.marginLeft = 0; row.Add(mv);
                }
                row.Add(Muted(inYouth ? "In the U21 squad — trained by the club, outside the first-team squad and wage bill." : _p.Age <= maxAge ? "First-team player." : $"First-team player — only players aged {maxAge} or under can be moved to the U21 squad."));
                box.Add(row);
                // Transfer listesi (TransferListCommand): istenen fiyat kutusu (€M; isteğe bağlı, boş = fiyat yok) + TRANSFER LIST / REMOVE FROM LIST; bonservisi anlaşılmış satışta durum satırı
                // (sözleşme görüşmesinde → onayım bekleniyor → satıldı, gidiş günü)
                var sale = Session.GetSale(Boot.LocalSeat, _p.Id);
                var lrow = new VisualElement(); lrow.AddToClassList("row"); lrow.style.marginTop = 8; lrow.style.alignItems = Align.Center;
                bool sold = sale != null && sale.Status == DealStatus.Agreed;
                if (sale != null && sale.Active)
                {
                    var bc = World.GetClub(sale.BuyerClubId); var saleBid = sale.BidId != 0 ? Session.GetBid(sale.BidId) : null;   // teklifle anlaşılan satışta şartların tamamı yazılır
                    string saleTerms = saleBid?.Agreed != null ? TransferAi.Describe(saleBid.Agreed) : Money.Format(sale.Fee);
                    lrow.Add(Muted(sale.SaleInTalks ? $"Fee agreed with {bc?.DisplayName}: {saleTerms} — he is in contract talks with them."
                                 : sale.SaleAwaitingConfirm ? $"He has agreed a contract with {bc?.DisplayName} ({saleTerms}) — {(Session.SaleConfirmDue(sale) ? "confirm the sale in your inbox" : "awaiting your confirmation")}."
                                 : sold ? $"Sold to {bc?.DisplayName} for {saleTerms} — leaves on {sale.CompletesOn?.ToString("d MMMM", Ui)}." : $"{bc?.DisplayName} have offered {Money.Format(sale.Fee)} — answer in your inbox."));
                }
                else if (_p.TransferListed)
                {
                    var off = new Button(() => { var r = Boot.Send(new TransferListCommand { PlayerId = _p.Id, Listed = false }); UIShell.Instance.Toast(r.Message); if (r.Ok) UIShell.Instance.Rebuild(); }) { text = "REMOVE FROM LIST" };
                    off.AddToClassList("tool-btn"); off.style.marginLeft = 0; lrow.Add(off);
                    lrow.Add(Muted(_p.AskingPrice > 0 ? $"On the transfer list at {Money.Format(_p.AskingPrice)} — clubs come to you with offers (market value {Money.Format(_p.Value)})." : $"On the transfer list — clubs come to you with offers (market value {Money.Format(_p.Value)})."));
                }
                else
                {
                    // Solda TRANSFER LIST düğmesi (alttaki MAKE AVAILABLE FOR LOAN ile aynı hizada), sağında istenen fiyat kutusu (isteğe bağlı; boş = fiyat yok); açıklama notu yok
                    var ask = new TextField { value = "", tooltip = "Asking price (optional) — e.g. 12 or 12M (no suffix = millions)" }; ask.AddToClassList("draft-search"); ask.AddToClassList("range"); ask.style.width = 90; ask.style.flexGrow = 0; ask.style.marginLeft = 8; ask.style.marginRight = 8;
                    var on = new Button(() =>
                    {
                        long v = ParseMoney(ask.value);
                        var r = Boot.Send(new TransferListCommand { PlayerId = _p.Id, Listed = true, AskingPrice = v }); UIShell.Instance.Toast(r.Message); if (r.Ok) UIShell.Instance.Rebuild();
                    }) { text = "TRANSFER LIST" };
                    on.AddToClassList("tool-btn"); on.style.marginLeft = 0; lrow.Add(on);
                    lrow.Add(ask);
                }
                box.Add(lrow);
                // Kulüplere önerme (OfferToClubsCommand): fiyat kutusu (€M; boş = piyasa değeri) + OFFER TO CLUBS; ilgilenen kulüpler birkaç gün içinde teklif getirir. Yanıtlar gelirken ve
                // bekleme süresinde düğme kapalıdır (ipucunda yeniden önerilebileceği gün); satışı anlaşılmış oyuncuda satır yoktur.
                if (!sold)
                {
                    var orow = new VisualElement(); orow.AddToClassList("row"); orow.style.marginTop = 8; orow.style.alignItems = Align.Center;
                    var again = Session.OfferAgainOn(_p);
                    var price = new TextField { value = "", tooltip = "Price (optional) — e.g. 12 or 12M (no suffix = millions); blank = market value" }; price.AddToClassList("draft-search"); price.AddToClassList("range"); price.style.width = 90; price.style.flexGrow = 0; price.style.marginLeft = 8; price.style.marginRight = 8;
                    var ob = new Button(() =>
                    {
                        var r = Boot.Send(new OfferToClubsCommand { PlayerId = _p.Id, Price = ParseMoney(price.value) }); UIShell.Instance.Toast(r.Message); if (r.Ok) UIShell.Instance.Rebuild();
                    }) { text = "OFFER TO CLUBS" };
                    ob.AddToClassList("tool-btn"); ob.style.marginLeft = 0; orow.Add(ob);
                    if (again.HasValue)
                    {
                        ob.SetEnabled(false); ob.tooltip = "Can be offered again on " + again.Value.ToString("d MMMM", Ui);
                        orow.Add(Muted(Session.OfferPending(_p) ? $"Offered to clubs at {Money.Format(_p.OfferPrice)} — awaiting their answers." : $"Offered to clubs at {Money.Format(_p.OfferPrice)} on {_p.OfferedOn?.ToString("d MMMM", Ui)}."));
                    }
                    else { orow.Add(price); orow.Add(Muted($"Price in €M, optional — blank asks the market value ({Money.Format(_p.Value)}).")); }
                    box.Add(orow);
                }
                // Kiralık listesi (TransferListCommand Loan = true): MAKE AVAILABLE FOR LOAN / WITHDRAW; kadro listesinde INF rozeti "Loa"; listedeki oyuncuya kiralık isteği daha sık gelir
                var loanRow = new VisualElement(); loanRow.AddToClassList("row"); loanRow.style.marginTop = 8; loanRow.style.alignItems = Align.Center;
                var lb = new Button(() => { var r = Boot.Send(new TransferListCommand { PlayerId = _p.Id, Listed = !_p.LoanListed, Loan = true }); UIShell.Instance.Toast(r.Message); if (r.Ok) UIShell.Instance.Rebuild(); })
                { text = _p.LoanListed ? "WITHDRAW FROM LOAN LIST" : "MAKE AVAILABLE FOR LOAN" };
                lb.AddToClassList("tool-btn"); lb.style.marginLeft = 0; loanRow.Add(lb);
                loanRow.Add(Muted(_p.LoanListed ? "Available for loan — clubs looking for a loan signing will come to you." : "Offer him out on loan for the season."));
                box.Add(loanRow);
                // Bu oyuncuya gelen teklifler (insan ya da yapay zekâ kulübünden; yanıt teklif sayfasında — kabul / ret / pazarlık). Yapay zekâ kulübüyle anlaşılan satış yukarıdaki satırdadır.
                foreach (var b in World.Bids.Where(b => b.PlayerId == _p.Id && b.SellerClubId == my.Id && (b.Open || b.Status == BidStatus.Accepted && !b.AiBuyer)).OrderByDescending(b => b.Id))
                {
                    var bc = World.GetClub(b.BuyerClubId); int bidId = b.Id; bool answer = b.Status == BidStatus.Sent && b.SellerSeat == Boot.LocalSeat;
                    var brow = new VisualElement(); brow.AddToClassList("row"); brow.style.marginTop = 8; brow.style.alignItems = Align.Center;
                    var ob = new Button(() => UIShell.Instance.Open(new TransferOfferPage(_p, bidId))) { text = answer ? "ANSWER OFFER  ▶" : "VIEW OFFER  ▶" };
                    ob.AddToClassList("tool-btn"); ob.EnableInClassList("active", answer); ob.style.marginLeft = 0; brow.Add(ob);
                    brow.Add(Muted(b.Status == BidStatus.Sent ? $"{bc?.DisplayName} {(b.AiBuyer && b.Final ? "make their final offer:" : "offer")} {TransferAi.Describe(b.Offer)}."
                        : b.Status == BidStatus.Countered ? $"Your terms are with {bc?.DisplayName}: {TransferAi.Describe(b.Counter)}."
                        : $"Fee agreed with {bc?.DisplayName}: {TransferAi.Describe(b.Agreed)} — he is talking to them about a contract."));
                    box.Add(brow);
                }
            }
            if (!own && my != null && !lentOut)
            {
                var deal = Session.GetDeal(Boot.LocalSeat, _p.Id);
                bool free = !_p.ClubId.HasValue;
                var bid = MyBid(my);
                bool talks = deal != null && deal.Talks != null && deal.Status == DealStatus.Talks && deal.Talks.Status == NegotiationStatus.Open;
                bool takenElsewhere = World.Deals.Any(d => d.PlayerId == _p.Id && d.Seat != Boot.LocalSeat && d.Status == DealStatus.Agreed);
                bool refused = my.RefusedPlayerIds.Contains(_p.Id);   // menajeri masadan kalktı ya da transferi onay adımında iptal ettim: bu sezon görüşmez — teklif düğmesi yok
                var row = new VisualElement(); row.AddToClassList("row"); row.style.marginTop = 10; row.style.alignItems = Align.Center;
                bool first = true;
                // Sözleşme görüşmesi sözleşme sayfasında (ContractOfferPage): serbest oyuncuda doğrudan, kulübü olan oyuncuda kulüple anlaşılıp menajeri gelince açılır
                if (talks || (deal != null && deal.Status == DealStatus.Agreed))
                {
                    var ct = new Button(() => UIShell.Instance.Open(new ContractOfferPage(_p))) { text = talks ? "CONTRACT TALKS  ▶" : "VIEW CONTRACT  ▶" };
                    ct.AddToClassList("tool-btn"); ct.EnableInClassList("active", talks); ct.style.marginLeft = 0; row.Add(ct); first = false;
                }
                if (free)
                {
                    if (!talks && (deal == null || deal.Status == DealStatus.Cancelled) && !takenElsewhere && !refused)
                    {
                        var offer = new Button(() =>
                        {
                            var r = Boot.Send(new ContractOfferCommand { PlayerId = _p.Id });   // görüşmeyi açar: menajeri şartlarını masaya koyar
                            if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
                            UIShell.Instance.Open(new ContractOfferPage(_p));
                        }) { text = deal == null ? "MAKE AN OFFER" : "OPEN TALKS AGAIN" }; offer.AddToClassList("tool-btn"); if (first) offer.style.marginLeft = 0; row.Add(offer); first = false;
                    }
                }
                else if ((!takenElsewhere || bid != null) && !refused)
                {
                    // Kulübü olan oyuncu: teklif kulübe gider (teklif sayfası); düğme teklifin durumunu söyler
                    bool counter = bid != null && bid.Status == BidStatus.Countered;
                    string text = bid == null ? "MAKE A TRANSFER OFFER" : bid.Status == BidStatus.Sent ? "VIEW OFFER" : counter ? "ANSWER COUNTER-OFFER"
                                : bid.Status == BidStatus.Accepted || bid.Status == BidStatus.Completed ? "VIEW AGREED TERMS" : "MAKE A NEW TRANSFER OFFER";
                    var offer = new Button(() => UIShell.Instance.Open(new TransferOfferPage(_p))) { text = text + "  ▶" };
                    offer.AddToClassList("tool-btn"); offer.EnableInClassList("active", counter); if (first) offer.style.marginLeft = 0; row.Add(offer); first = false;
                }
                if (!free && !talks && !refused && !takenElsewhere && (deal == null || !deal.Active) && Session.PreContractOpen(_p))
                {   // ön sözleşme: sözleşmesinin son aylarında ve kulübü uzatmayacak — kulübe teklifsiz, bedelsiz görüşme (oyuncu sözleşmesi bitince katılır)
                    var pre = new Button(() =>
                    {
                        var r = Boot.Send(new ContractOfferCommand { PlayerId = _p.Id });
                        if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
                        UIShell.Instance.Open(new ContractOfferPage(_p));
                    }) { text = "PRE-CONTRACT OFFER  ▶", tooltip = "His contract is running out and his club will not renew it: agree terms now, he joins for free when it ends" };
                    pre.AddToClassList("tool-btn"); if (first) pre.style.marginLeft = 0; row.Add(pre); first = false;
                }
                bool listed = my.ShortlistIds.Contains(_p.Id);
                var sl = new Button(() => { var r = Boot.Send(new ShortlistCommand { PlayerId = _p.Id, Add = !listed }); UIShell.Instance.Toast(r.Message); UIShell.Instance.Rebuild(); }) { text = listed ? "REMOVE FROM SHORTLIST" : "ADD TO SHORTLIST" };
                sl.AddToClassList("tool-btn"); if (first) sl.style.marginLeft = 0; row.Add(sl);
                string status = talks ? null : bid != null && (bid.Open || deal == null) ? BidStatusText(bid) : deal != null ? DealStatusText(deal) : null;
                if (status != null) { var bl = Muted(status); bl.style.marginLeft = 12; row.Add(bl); }
                box.Add(row);
                // İlgi: oyuncunun kulübüme gelmeye isteği (görüşme sürerken ya da anlaşılmışken yazılmaz — yanıtını vermiştir)
                var interest = deal != null && deal.Active ? null : InterestLabel(World, my, _p, "Interest: ");
                if (interest != null) { interest.style.marginTop = 6; box.Add(interest); }
            }
            return box;
        }

        /// <summary>Contract sekmesinin KİRALIK satırları (tasarım §9 "Kiralık"): süren / gidişi bekleyen kiralık (bana gelmişse TERMINATE LOAN, benim oyuncumsa RECALL — hak varsa),
        /// oyuncuma gelen kiralık teklifleri (ANSWER LOAN OFFER), başka kulübün oyuncusunda kendi kiralık teklifim (MAKE A LOAN OFFER / VIEW / ANSWER).</summary>
        private void LoanRows(VisualElement box, Club my, bool own, PlayerLoan live)
        {
            if (live != null && (live.FromClubId == my.Id || live.ToClubId == my.Id))
            {
                var from = World.GetClub(live.FromClubId); var to = World.GetClub(live.ToClubId); bool mine = live.FromClubId == my.Id; int loanId = live.Id;
                var r = new VisualElement(); r.AddToClassList("row"); r.style.marginTop = 10; r.style.alignItems = Align.Center;
                if (live.Status == LoanStatus.Active)
                {
                    bool can = mine ? Session.CanRecall(live) : Session.CanTerminate(live);
                    var b = new Button(() => UIShell.Instance.Confirm(mine ? "Recall Player" : "Terminate Loan", mine ? $"Recall {_p.Name} from {to?.DisplayName}?" : $"End {_p.Name}'s loan and send him back to {from?.DisplayName}?", null, () =>
                    {
                        var res = Boot.Send(new LoanEndCommand { LoanId = loanId }); UIShell.Instance.Toast(res.Message); if (res.Ok) UIShell.Instance.Rebuild();
                    })) { text = mine ? "RECALL FROM LOAN" : "TERMINATE LOAN", tooltip = can ? null : mine ? "No recall clause — he can be recalled if the agreed playing time is missed" : "The agreement says the loan cannot be terminated" };
                    b.AddToClassList("tool-btn"); b.style.marginLeft = 0; b.SetEnabled(can); r.Add(b);
                    string use = live.Matches > 0 ? $" This month: started {live.Starts11}, played {live.Apps} of {live.Matches}." : "";
                    r.Add(Muted(mine ? $"On loan at {to?.DisplayName} until {live.Ends.ToString("d MMMM yyyy", Ui)} — {LoanAi.Describe(live.Terms)}.{use}" : $"On loan from {from?.DisplayName} until {live.Ends.ToString("d MMMM yyyy", Ui)} — {LoanAi.Describe(live.Terms)}.{use}"));
                }
                else r.Add(Muted(mine ? $"Joins {to?.DisplayName} on loan on {live.Starts.ToString("d MMMM", Ui)}, until {live.Ends.ToString("d MMMM yyyy", Ui)} — {LoanAi.Describe(live.Terms)}." : $"Arrives on loan from {from?.DisplayName} on {live.Starts.ToString("d MMMM", Ui)}, until {live.Ends.ToString("d MMMM yyyy", Ui)} — {LoanAi.Describe(live.Terms)}."));
                box.Add(r);
            }
            // oyuncuma gelen kiralık teklifleri
            foreach (var b in World.LoanBids.Where(b => b.PlayerId == _p.Id && b.SellerClubId == my.Id && b.Open).OrderByDescending(b => b.Id))
            {
                var bc = World.GetClub(b.BuyerClubId); int bidId = b.Id; bool answer = b.Status == BidStatus.Sent && b.SellerSeat == Boot.LocalSeat;
                var brow = new VisualElement(); brow.AddToClassList("row"); brow.style.marginTop = 8; brow.style.alignItems = Align.Center;
                var ob = new Button(() => UIShell.Instance.Open(new TransferOfferPage(_p, 0, true, bidId))) { text = answer ? "ANSWER LOAN OFFER  ▶" : "VIEW LOAN OFFER  ▶" };
                ob.AddToClassList("tool-btn"); ob.EnableInClassList("active", answer); ob.style.marginLeft = 0; brow.Add(ob);
                brow.Add(Muted(b.Status == BidStatus.Sent ? $"{bc?.DisplayName} {(b.AiBuyer && b.Final ? "make their final loan offer:" : "want him on loan:")} {LoanAi.Describe(b.Offer)}." : $"Your loan terms are with {bc?.DisplayName}: {LoanAi.Describe(b.Counter)}."));
                box.Add(brow);
            }
            // başka kulübün oyuncusu: kendi kiralık teklifim
            if (!own && _p.ClubId.HasValue && live == null && !World.Draft.Active && Session.LoanWindowAhead())
            {
                var lb = Session.LoanBidFor(my.Id, _p.Id);
                if (lb != null && lb.Status != BidStatus.Accepted && lb.Status != BidStatus.Completed && _p.ClubId != lb.SellerClubId) lb = null;
                bool counter = lb != null && lb.Status == BidStatus.Countered;
                string text = lb == null ? "MAKE A LOAN OFFER" : lb.Status == BidStatus.Sent ? "VIEW LOAN OFFER" : counter ? "ANSWER LOAN COUNTER-OFFER" : "MAKE A NEW LOAN OFFER";
                var r = new VisualElement(); r.AddToClassList("row"); r.style.marginTop = 10; r.style.alignItems = Align.Center;
                var go = new Button(() => UIShell.Instance.Open(new TransferOfferPage(_p, 0, true))) { text = text + "  ▶" };
                go.AddToClassList("tool-btn"); go.EnableInClassList("active", counter); go.style.marginLeft = 0; r.Add(go);
                if (lb != null && !string.IsNullOrEmpty(lb.Response) && !lb.Open) { var bl = Muted(ClubNames.Shorten(World, lb.Response)); bl.style.marginLeft = 12; r.Add(bl); }
                else if (lb != null && lb.Open) { var bl = Muted(lb.Status == BidStatus.Sent ? "Loan offer sent — awaiting their reply." : ClubNames.Shorten(World, lb.Response)); bl.style.marginLeft = 12; r.Add(bl); }
                box.Add(r);
            }
        }

        /// <summary>Bu oyuncu için kulübe yaptığım son teklif (oyuncu o kulüpten ayrıldıysa, anlaşılmış / tamamlanmış teklif dışında, yok sayılır).</summary>
        private TransferBid MyBid(Club my)
        {
            if (my == null) return null;
            var bid = Session.BidFor(my.Id, _p.Id);
            return bid != null && bid.Status != BidStatus.Accepted && bid.Status != BidStatus.Completed && _p.ClubId != bid.SellerClubId ? null : bid;
        }

        /// <summary>Teklifimin tek satırlık durumu (Contract sekmesi, TRANSFER STATUS kutusu).</summary>
        private string BidStatusText(TransferBid bid)
        {
            string club = World.GetClub(bid.SellerClubId)?.DisplayName ?? "the club";
            return bid.Status switch
            {
                BidStatus.Sent => $"Offer with {club} — awaiting their reply",
                BidStatus.Countered => $"{club} have answered with their own terms",
                BidStatus.Accepted => $"Fee agreed with {club}",
                BidStatus.Completed => "Transfer completed",
                BidStatus.Rejected => $"{club} rejected your offer",
                BidStatus.Blocked => "Your board blocked the transfer",
                BidStatus.Refused => "He turned the move down",
                BidStatus.Withdrawn => "Offer withdrawn",
                _ => "Offer off the table",
            };
        }

        /// <summary>Sözleşme görüşmemin tek satırlık durumu (Contract sekmesi): imza ve onay bekleyişi, onaylanan transferin katılım günü, iptal, kopma, çekilme.</summary>
        private string DealStatusText(TransferDeal deal)
        {
            var n = deal.Talks;
            string joins = deal.CompletesOn.HasValue && deal.CompletesOn.Value.Date > World.Calendar.Today.Date ? $"he joins when the window opens on {deal.CompletesOn.Value.ToString("d MMMM yyyy", Ui)}" : "he is in your squad";
            return deal.Status switch
            {
                DealStatus.Agreed when !deal.Confirmed => $"Contract agreed on {deal.AgreedOn?.ToString("d MMMM yyyy", Ui)} — {(Session.ConfirmDue(deal) ? "confirm the transfer in your inbox" : Session.Deciding(deal) ? $"he decides on {deal.ConfirmOn?.ToString("d MMMM", Ui)}" : "awaiting your confirmation")}",
                DealStatus.Agreed => $"Contract agreed on {deal.AgreedOn?.ToString("d MMMM yyyy", Ui)} — {joins}",
                DealStatus.Completed => $"Joined on {deal.CompletesOn?.ToString("d MMMM yyyy", Ui)}",
                DealStatus.Failed => "His agent will not talk to you again this season",
                DealStatus.Cancelled => deal.CalledOff ? "Transfer cancelled — he will not talk to you again this season" : n != null && n.Status == NegotiationStatus.Dropped ? "Talks withdrawn" : "He agreed terms with another club",
                _ => "Contract talks open",
            };
        }

        /// <summary>COMPARE sekmesi: karşılaştırılacak oyuncu seçici (kendi kadromuz + U21, kısa liste, scout listesi; ad araması); tıklayınca karşılaştırma sayfası.</summary>
        private VisualElement CompareTab()
        {
            var w = Widget("COMPARE WITH", out var body, 0f); w.style.marginRight = 0;   // grow YOK: sütun düzeninde flexBasis 0 kutuyu 60 px'e sıkıştırıyordu (satırlar üst üste biniyordu)
            body.Add(ComparePage.BuildPicker(_p, other => UIShell.Instance.Open(new ComparePage(_p, other))));
            return w;
        }

        /// <summary>CONTRACT kutusu: maaş (yıllık ve haftalık), bitiş, kısa liste durumu; CONTRACT DETAILS ▶ pencereyi açar.</summary>
        private VisualElement ContractWidget(Club club)
        {
            var w = Widget("CONTRACT", out var body, 1f);
            body.Add(Line(WageKnown ? $"Wage: {WageModel.Annual(_p.Wage)}  ·  {WageModel.Weekly(_p.Wage)}" : "Wage: unknown", null));
            var exp = ContractTerms.Expires(_p);
            body.Add(Line($"Expires: {(exp.HasValue ? exp.Value.ToString("d MMMM yyyy", Ui) + " · " + ContractTerms.MonthsLeftText(_p, World.Calendar.Today) : "—")}", null));
            var my = MyClub;
            body.Add(Line(my != null && my.ShortlistIds.Contains(_p.Id) ? "On your shortlist" : my != null && _p.ClubId == my.Id ? "Your player" : "Not on your shortlist", "muted"));
            var b = new Button(() => UIShell.Instance.Show(this, "Contract")) { text = "CONTRACT DETAILS  ▶" }; b.AddToClassList("tool-btn"); b.style.marginLeft = 0; b.style.marginTop = 6; b.style.alignSelf = Align.FlexStart; body.Add(b);
            return w;
        }

        /// <summary>TRANSFER STATUS kutusu: kendi oyuncumuzda liste durumu ve yanıt bekleyen teklif; başkasının oyuncusunda kulübe teklifimizin (awaiting reply / counter / rejected) ya da
        /// oyuncuyla görüşmemizin durumu (talks / agreed, joins … / withdrawn / over), oyuncunun ilgisi (Interest: Keen to join / Open to a move / Reluctant / Not interested) ve kısa liste. Düğme açık teklifte teklif sayfasına, görüşmede Contract sekmesine gider.</summary>
        private VisualElement TransferStatusWidget()
        {
            var w = Widget("TRANSFER STATUS", out var body, 1f);
            var my = MyClub;
            if (my == null || _p.ClubId == my.Id)
            {
                body.Add(Line(_p.TransferListed ? (_p.AskingPrice > 0 ? $"Transfer listed at {Money.Format(_p.AskingPrice)}" : "Transfer listed") : "Not transfer listed", null));
                if (my != null && Session.OfferPending(_p)) body.Add(Line($"Offered to clubs at {Money.Format(_p.OfferPrice)}", null));
                body.Add(Line(_p.LoanListed ? "Available for loan" : "Not loan listed", "muted"));
                var inc = my == null ? null : Session.IncomingBids(Boot.LocalSeat).FirstOrDefault(b => b.PlayerId == _p.Id);
                if (inc != null)
                {
                    var il = Line($"Offer from {World.GetClub(inc.BuyerClubId)?.DisplayName} — must respond", null); il.style.color = AttrMid; body.Add(il);
                    int incId = inc.Id;
                    var ib = new Button(() => UIShell.Instance.Open(new TransferOfferPage(_p, incId))) { text = "ANSWER OFFER  ▶" }; ib.AddToClassList("tool-btn"); ib.style.marginLeft = 0; ib.style.marginTop = 6; ib.style.alignSelf = Align.FlexStart; body.Add(ib);
                }
                return w;
            }
            var deal = Session.GetDeal(Boot.LocalSeat, _p.Id);
            var bid = MyBid(my);
            // kulübe teklif öndeyse (yanıt bekliyor / karşı teklif / kulüple anlaşıldı, menajer henüz gelmedi / oyuncuyla görüşmeye dönmemiş ret) onun durumu yazılır
            if (bid != null && (bid.Open || bid.Status != BidStatus.Completed && (deal == null || deal.BidId != bid.Id)))
            {
                bool agreed = bid.Status == BidStatus.Accepted;
                var bl = Line(BidStatusText(bid), null); bl.style.color = agreed ? AttrHigh : bid.Open ? AttrMid : AttrLow; body.Add(bl);
                var il = InterestLabel(World, my, _p, "Interest: "); if (il != null) body.Add(il);
                body.Add(Line(my.ShortlistIds.Contains(_p.Id) ? "On your shortlist" : "Not on your shortlist", "muted"));
                var ob = new Button(() => UIShell.Instance.Open(new TransferOfferPage(_p))) { text = (bid.Status == BidStatus.Countered ? "ANSWER COUNTER-OFFER" : bid.Open ? "VIEW OFFER" : agreed ? "VIEW AGREED TERMS" : "MAKE A NEW TRANSFER OFFER") + "  ▶" }; ob.AddToClassList("tool-btn"); ob.style.marginLeft = 0; ob.style.marginTop = 6; ob.style.alignSelf = Align.FlexStart; body.Add(ob);
                return w;
            }
            string st = deal == null ? "No offer made"
                : deal.Status == DealStatus.Talks ? (deal.Talks.Round == 0 ? "Talks open — their terms are on the table" : $"Talks open — round {deal.Talks.Round}, patience {deal.Talks.Mood}%")
                : deal.AwaitingConfirm ? (Session.ConfirmDue(deal) ? "Contract agreed — confirm the transfer in your inbox" : Session.Deciding(deal) ? $"Contract agreed — he decides on {deal.ConfirmOn?.ToString("d MMMM", Ui)}" : "Contract agreed — awaiting your confirmation")
                : deal.Status == DealStatus.Agreed ? $"Agreed — joins {deal.CompletesOn?.ToString("d MMMM", Ui)} for {Money.Format(deal.Fee)} + {Money.Format(deal.Wage)} p/a"
                : deal.Status == DealStatus.Completed ? "Joined your club"
                : deal.Status == DealStatus.Failed ? "Talks over — his agent will not talk to you this season"
                : deal.CalledOff ? "Transfer cancelled — he will not talk to you this season"
                : "Talks withdrawn";
            var l = Line(st, null); l.style.color = deal == null ? new UnityEngine.Color(0.59f, 0.6f, 0.66f) : deal.AwaitingConfirm ? AttrMid : deal.Status == DealStatus.Agreed || deal.Status == DealStatus.Completed ? AttrHigh : deal.Status == DealStatus.Talks ? AttrMid : AttrLow; body.Add(l);
            var il2 = deal != null && deal.Active ? null : InterestLabel(World, my, _p, "Interest: "); if (il2 != null) body.Add(il2);
            body.Add(Line(my.ShortlistIds.Contains(_p.Id) ? "On your shortlist" : "Not on your shortlist", "muted"));
            bool toPage = _p.ClubId.HasValue && (deal == null || !deal.Active);   // kulübü olan oyuncu: teklif sayfası; görüşme sürüyorsa ya da serbest oyuncuysa Contract sekmesi
            var b = new Button(() => { if (toPage) UIShell.Instance.Open(new TransferOfferPage(_p)); else UIShell.Instance.Show(this, "Contract"); }) { text = (deal != null && deal.Active ? "GO TO TALKS" : toPage ? "MAKE A TRANSFER OFFER" : "MAKE AN OFFER") + "  ▶" }; b.AddToClassList("tool-btn"); b.style.marginLeft = 0; b.style.marginTop = 6; b.style.alignSelf = Align.FlexStart; body.Add(b);
            return w;
        }

        /// <summary>Sözleşme kartı (FM düzeni): CONTRACT (kulüp, ücret, tarihler ve kalan ay, maaş payı) · BONUSES (sözleşmenin primleri) · CLAUSES (sözleşme maddeleri + transferden süren maddeler) üç sütun — Contract sekmesinin gövdesi.</summary>
        private VisualElement ContractCardBody(Club club)
        {
            var card = Widget("CONTRACT", out var cbody, 0f); card.style.width = 960; card.AddToClassList("contract-card");
            var cols = new VisualElement(); cols.AddToClassList("row"); cols.style.alignItems = Align.FlexStart; cols.style.marginTop = 4; cbody.Add(cols);

            VisualElement Col(string title, float grow) { var c = new VisualElement(); c.AddToClassList("contract-col"); c.style.flexGrow = grow; c.style.flexBasis = 0; var h = new Label(title); h.AddToClassList("widget-title"); h.style.marginBottom = 8; c.Add(h); cols.Add(c); return c; }
            VisualElement Rule(VisualElement host) { var d = new VisualElement(); d.AddToClassList("contract-rule"); host.Add(d); return d; }

            // CONTRACT
            var c1 = Col("CONTRACT", 1.3f);
            var clubRow = new VisualElement(); clubRow.AddToClassList("row"); clubRow.style.alignItems = Align.Center; clubRow.style.marginBottom = 6;
            if (club != null) { var lg = ClubLogos.Badge(club, 22, 8); lg.style.marginRight = 8; clubRow.Add(lg); }
            var cn = new Label(club?.DisplayName ?? (_p.Retired ? "Retired" : "Free agent")); cn.AddToClassList("hdr-strong"); cn.style.fontSize = 14; clubRow.Add(cn); c1.Add(clubRow);
            Rule(c1);
            c1.Add(Line(club != null ? "Full Time Contract" : "No contract", null));
            var wage = new Label(WageKnown ? WageModel.Annual(_p.Wage) : "Wage unknown"); wage.AddToClassList("contract-wage"); c1.Add(wage);   // başkasının maaşı draft sonrası gizli (pazarlıkta öğrenilir)
            if (WageKnown) c1.Add(Line(WageModel.Weekly(_p.Wage), "muted"));
            Rule(c1);
            var started = ContractTerms.Started(World, _p); var expires = ContractTerms.Expires(_p);
            var dates = new VisualElement(); dates.AddToClassList("row");
            var sl = Line($"Started  {(started.HasValue ? started.Value.ToString("d/M/yyyy", Ui) : "—")}", null); sl.style.flexGrow = 1; sl.style.flexBasis = 0; dates.Add(sl);
            var el = Line($"Expires  {(expires.HasValue ? expires.Value.ToString("d/M/yyyy", Ui) : "—")}", null); el.style.flexGrow = 1; el.style.flexBasis = 0; dates.Add(el);
            c1.Add(dates);
            string left = ContractTerms.MonthsLeftText(_p, World.Calendar.Today);   // "36 months left" · "expires this month" · "expired"
            if (left.Length > 0) { var ll = Line(left, "muted"); ll.style.marginTop = 2; c1.Add(ll); }
            if (WageKnown)
            {
                Rule(c1);
                double share = ContractTerms.WageShare(World, _p);
                var shareRow = new VisualElement(); shareRow.AddToClassList("row"); shareRow.style.alignItems = Align.Center;
                var pct = new Label($"{100 * share:0.0}%"); pct.AddToClassList("contract-k"); pct.style.width = 48; shareRow.Add(pct);
                var bar = new VisualElement(); bar.AddToClassList("contract-bar"); var fill = new VisualElement(); fill.AddToClassList("contract-bar-fill"); fill.style.width = Length.Percent((float)Math.Min(100, 100 * share)); bar.Add(fill); shareRow.Add(bar);
                var st = new Label("of the club's total wage bill"); st.AddToClassList("muted"); st.style.marginLeft = 8; shareRow.Add(st);
                c1.Add(shareRow);
            }

            // BONUSES: sözleşmenin primleri (Player.Clauses — maç başı, gol, asist, yarışma primleri); başkasının oyuncusunda maaş gibi gizlidir
            var c2 = Col("BONUSES", 1f); c2.style.marginLeft = 24;
            var bonuses = WageKnown ? _p.Clauses.Where(i => ContractOffer.IsBonus(i.Kind)).ToList() : new List<ContractItem>();
            if (bonuses.Count == 0) c2.Add(Line(WageKnown ? "No bonuses" : "Unknown", "muted"));
            foreach (var b in bonuses) c2.Add(Line(ContractAi.Describe(b), null));

            // CLAUSES: sözleşme maddeleri (serbest kalma bedeli herkese görünür; maaş maddeleri ve oyuncunun satış payı maaşı bilene) + oyuncunun transferinden süren maddeler
            // (taksit, koşullu ödeme, satış payı, geri alma hakkı, maaş katkısı — ödeyen ve alan kulübe görünür)
            var c3 = Col("CLAUSES", 0.8f); c3.style.marginLeft = 24;
            var viewer = MyClub;
            var own = _p.Clauses.Where(i => !ContractOffer.IsBonus(i.Kind) && (WageKnown || i.Kind == ContractItemKind.ReleaseClause)).ToList();
            var clauses = viewer == null ? new List<TransferObligation>() : World.Obligations.Where(o => !o.Done && o.PlayerId == _p.Id && (o.PayerClubId == viewer.Id || o.PayeeClubId == viewer.Id)).ToList();
            if (own.Count == 0 && clauses.Count == 0) c3.Add(Line("No clauses", "muted"));
            foreach (var i in own) c3.Add(Line(i.Kind == ContractItemKind.WageAfterGames ? $"{ContractAi.Describe(i)} ({i.Count} played)" : ContractAi.Describe(i), null));
            foreach (var o in clauses) c3.Add(Line(ClubNames.Shorten(World, TransferAi.Describe(World, o, viewer)), null));
            return card;
        }

        private VisualElement CoachSummaryCard(Club club)
        {
            var w = Widget(null, out var body, 1.6f);
            body.Add(Line("COACH SUMMARY", "widget-title"));
            var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center; row.style.marginTop = 2;
            var (caLo, caHi) = Knowledge.CaRange(World, MyClub, _p);
            row.Add(MakeStars(caLo, false, 16, caHi));
            var txt = new Label(SummaryText(club)); txt.AddToClassList("hdr-strong"); txt.style.marginLeft = 10; row.Add(txt);
            // Sağda bilgi düzeyi rozeti (renkli): FULL yeşil · GOOD açık yeşil · FAIR sarı · NONE kırmızı — yıldızların yanında, nitelik başlığında ayrıca yazmaz
            var sp = new VisualElement(); sp.style.flexGrow = 1; row.Add(sp);
            // Oyuncuyu scout eden (karar): ona son rapor veren scout (Club.ScoutViews) — rozetin solunda; kendi oyuncumuzda ve kamuca tam bilinen oyuncuda yazmaz
            if (MyClub != null && MyClub.ScoutViews.TryGetValue(_p.Id, out var scoutView) && scoutView != null && Knowledge.InfoLabel(World, MyClub, _p) != "full")
            {
                string scoutName = World.GetStaff(scoutView.ScoutId)?.Name;
                if (!string.IsNullOrEmpty(scoutName)) { var by = Muted($"Scouted by {scoutName}"); by.style.fontSize = 11; by.style.marginRight = 8; row.Add(by); }
            }
            row.Add(ScoutBadge());
            body.Add(row);
            var (paLo, paHi) = Knowledge.PaRange(World, MyClub, _p);
            body.Add(Line("POTENTIAL ABILITY" + (paHi > paLo ? "   (white = uncertain range)" : ""), "tiny-title"));
            var paRow = new VisualElement(); paRow.AddToClassList("row"); paRow.style.alignItems = Align.Center; paRow.style.marginTop = 2;
            paRow.Add(MakeStars(paLo, true, 16, paHi));                 // CA ile aynı boy, sola dayalı (stars kutusu kendi içinde ortalar)
            // Sağda: scout görevi (tam bilinmeyen oyuncu, draft kapalı) — İKİ düğme (karar: üçüncü "1 ay" yıldızları boğuyordu): 1 hafta (bir basamak) / tam rapor
            // (yaklaşık süre bilinmezliğe göre: none ~2 ay, fair ~1 ay, good ~2 hafta; gerçek süre ±1 hafta, kesin gün gösterilmez), ücret kasadan; sürüyorsa yaklaşık kalan
            var my = MyClub;
            if (my != null && !World.Draft.Active && !Knowledge.IsKnown(World, my, _p))
            {
                var sp2 = new VisualElement(); sp2.style.flexGrow = 1; paRow.Add(sp2);
                var c = GameConfig.Current;
                var active = my.ScoutAssignments.FirstOrDefault(a => a.PlayerId == _p.Id);
                if (active != null)
                {
                    int left = Math.Max(0, (active.Due - World.Calendar.Today).Days);
                    string when = !active.Full ? $"in {left} day{(left == 1 ? "" : "s")}" : left <= 5 ? "due any day now" : $"in {GameSession.ApproxDuration(left)}";
                    var onIt = active.ScoutId != 0 ? World.GetStaff(active.ScoutId) : null;   // görevi yapan scout
                    var l = Muted($"Scouting…{(onIt != null ? $" ({onIt.Name})" : "")} · {(active.Full ? "full report" : "report")} {when}"); l.style.fontSize = 11; paRow.Add(l);
                }
                else
                {
                    int level = Knowledge.LevelIndex(World, my, _p);   // 0 poor / none · 1 fair · 2 good
                    Button Btn(string text, ScoutMode mode, string tip)
                    {
                        var b = new Button(() => PlayerMenu.ConfirmScout(_p, mode)) { text = text, tooltip = tip };   // FM'deki gibi onay penceresi (ücret ve süre düğmede değil, pencerede); oyuncu adının sağ tık menüsüyle ortak
                        b.AddToClassList("tool-btn"); b.style.marginLeft = 6; b.style.height = 24; b.style.fontSize = 11;
                        return b;
                    }
                    if (level < 2)   // good'a ulaşmış oyuncuda kısa görev bir şey vermez; yalnızca tam görev
                        paRow.Add(Btn("SCOUT 1 WEEK", ScoutMode.Week, $"A scout follows him for a week. {Money.Format(GameSession.ScoutTerms(ScoutMode.Week, level).fee)} from your cash — you confirm first."));
                    paRow.Add(Btn("SCOUT UNTIL FULL", ScoutMode.Full, $"A scout stays on him until he reports a single value for every attribute: {Money.Format(GameSession.ScoutTerms(ScoutMode.Full, level).fee)}, {GameSession.ApproxDuration(GameSession.ScoutTerms(ScoutMode.Full, level).days)} give or take a week (the less is known, the longer and dearer) — you confirm first."));
                }
            }
            body.Add(paRow);
            return w;
        }

        /// <summary>Bilgi düzeyi rozeti: "SCOUTING · GOOD" gibi, düzeye göre renkli (full yeşil, good açık yeşil, fair sarı, poor turuncu, none kırmızı).</summary>
        private VisualElement ScoutBadge()
        {
            string lbl = Knowledge.InfoLabel(World, MyClub, _p);
            // Görev sürüyorsa rozet "SCOUTING…" (mavi) — karar: Yes denince kartta scouting yazsın; ipucunda rapor ne zaman (tam raporda yaklaşık)
            var active = MyClub?.ScoutAssignments.FirstOrDefault(a => a.PlayerId == _p.Id);
            if (active != null && lbl != "full")
            {
                int left = Math.Max(0, (active.Due - World.Calendar.Today).Days);
                string known = lbl == "none" ? "not scouted yet" : "currently known as " + lbl;
                var sb = new Label("SCOUTING…"); sb.AddToClassList("know-tag"); sb.AddToClassList("wide"); sb.style.backgroundColor = new UnityEngine.Color(0.22f, 0.52f, 0.86f); sb.style.color = UnityEngine.Color.white;
                string who = (active.ScoutId != 0 ? World.GetStaff(active.ScoutId)?.Name : null) ?? "A scout";
                sb.tooltip = active.Full ? $"{who} is on him — the full report should be back {(left <= 5 ? "any day now" : "in " + GameSession.ApproxDuration(left))} ({known})."
                                         : $"{who} is on him — report in {left} day{(left == 1 ? "" : "s")} ({known}).";
                return sb;
            }
            var b = PlayerCols.KnowledgeTag(lbl);   // listelerdeki rozetle aynı
            double caWide = Knowledge.CaWidth(World, MyClub, _p);   // CA aralığı nitelik aralıklarından çıkar: dar nitelikli oyuncuda tek değer olabilir
            string ranges = caWide > 0 ? $"current ability and attributes are shown as ranges (CA range {caWide:0.#}★ wide)" : "attributes are shown as ranges";
            // Oyuncuya son rapor veren scout (Club.ScoutViews): değerler onun inandığı sayılardır — ipucunda adı; yanılıp yanılmadığı ekrandan anlaşılmaz
            string by = MyClub != null && MyClub.ScoutViews.TryGetValue(_p.Id, out var view) && view != null ? World.GetStaff(view.ScoutId)?.Name : null;
            b.tooltip = lbl == "full" ? "Fully known: every value is exact."
                      : lbl == "scouted" ? $"Fully scouted{(by != null ? " by " + by : "")}: the values are {(by != null ? "his" : "your scouts'")} estimates, not exact figures — some attributes may be a point off. Signing the player reveals the real values."
                      : $"{(lbl == "none" ? "Not scouted" : "Known as " + lbl)}{(by != null && lbl != "none" ? $" (scouted by {by})" : "")}: {ranges}. Signing the player reveals everything.";
            return b;
        }

        /// <summary>İlk taslak: kulüp içi OVR sırasına göre rol + potansiyel farkı.</summary>
        private string SummaryText(Club club)
        {
            if (club == null) return _p.Retired ? "Retired" : "Free agent";
            var ordered = World.PlayersOf(club).OrderByDescending(x => x.Ovr).ToList();
            int rank = ordered.FindIndex(x => x.Id == _p.Id) + 1;
            string role = rank <= 11 ? "First-team regular" : rank <= 18 ? "Rotation player" : "Backup";
            double gap = Knowledge.PaRange(World, MyClub, _p).high - Knowledge.CaRange(World, MyClub, _p).low;   // gösterilen değerlere göre (gerçek CA/PA gizli olabilir)
            return role + (gap >= 1.0 ? " who could still improve" : gap >= 0.5 ? " with a little room to improve" : "");
        }

        // ---------- Orta ----------
        private VisualElement PositionsPanel()
        {
            var w = Widget("POSITIONS", out var body, 0f);
            w.AddToClassList("dark-panel");   // zemin siyaha yakın — nitelik paneliyle aynı (karar)
            w.style.width = 230; w.style.flexShrink = 0;
            body.Add(Pitch());
            // Krokinin altında yazı yok: seçili mevkinin adı, kademesi ve yıldızı nitelik başlığındaki Highlight satırında. Roller/görevler Tactics ile gelince buraya gelir.
            return w;
        }

        /// <summary>Kroki ızgarası (FM 2026 gibi satır–sütun, kayıklık yok): sütunlar %18 / %50 / %82; satırlar ST 10 · AM (L/C/R) 26 · M (L/C/R) 42 · WB (L) / DM / WB (R) 58 · D (L/C/R) 74 · GK 90.
        /// CF ayrı satır değildir (FM'de yoktur): ST noktası ST ve CF puanının büyüğünü gösterir. DM satırının kenarlarındaki kanat bek noktaları kanat bek puanını gösterir (PositionFit.WingBackRating: FM27'nin WBL / WBR puanı). Puanı 1–4 olan yerin noktası koyudur (ineffectual).</summary>
        private static readonly Dictionary<Position, (float x, float y)> PosXY = new Dictionary<Position, (float, float)>
        {
            { Position.GK, (50, 90) }, { Position.LB, (18, 74) }, { Position.CB, (50, 74) }, { Position.RB, (82, 74) },
            { Position.CDM, (50, 58) }, { Position.LM, (18, 42) }, { Position.CM, (50, 42) }, { Position.RM, (82, 42) },
            { Position.LW, (18, 26) }, { Position.CAM, (50, 26) }, { Position.RW, (82, 26) }, { Position.ST, (50, 10) },
        };

        /// <summary>Saha krokisi (FM 2026): bizim kale altta; ızgaradaki HER mevki bir nokta, hepsi aynı boyda, renk mevki puanına göre — natural parlak yeşil, accomplished yeşil,
        /// competent sarı, unconvincing turuncu, awkward kırmızıya çalan koyu turuncu, ineffectual (1–4) koyu kahve; kenarlar siyah. Noktaya tıklanınca Highlight o mevkiye geçer (seçili noktanın dışına turuncu halka);
        /// ipucunda kademe, puan ve o mevkideki yıldız.</summary>
        private VisualElement Pitch()
        {
            var pitch = new VisualElement(); pitch.AddToClassList("pitch");
            VisualElement Part(string cls) { var v = new VisualElement(); v.AddToClassList(cls); pitch.Add(v); return v; }
            Part("pitch-half"); Part("pitch-circle"); Part("pitch-box-top"); Part("pitch-box-bottom");
            foreach (var kv in PosXY)
            {
                var pos = kv.Key;
                int r = pos == Position.ST ? Math.Max(_p.PosRating(Position.ST), _p.PosRating(Position.CF)) : _p.PosRating(pos);
                if ((pos == Position.GK) != _p.IsGoalkeeper) r = 1;   // kaleci ↔ saha: hep ineffectual
                var (x, y) = kv.Value;
                bool selected = !_hlWingBack && (_hlPos == Position.CF ? Position.ST : _hlPos) == pos;
                pitch.Add(Dot(x, y, r, PositionFormat.Fm(pos, System.Array.Empty<Position>()), PositionFit.StarsAt(_p, pos), selected,
                    () => { if (_hlPos != pos || _hlWingBack) { _hlPos = pos; _hlWingBack = false; UIShell.Instance.Rebuild(); } }));
            }
            // Kanat bekler (WB L/R): DM satırının kenarları; puan FM27'nin kanat bek puanı (PositionFit.WingBackRating) — Highlight'ta bek ağırlıkları vurgulanır
            foreach (bool right in new[] { false, true })
            {
                int r = PositionFit.WingBackRating(_p, right);
                bool selected = _hlWingBack && _hlPos == (right ? Position.RB : Position.LB);
                pitch.Add(Dot(right ? 82 : 18, 58, r, right ? "WB (R)" : "WB (L)", PositionFit.WingBackStars(_p, right), selected,
                    () => { if (!selected) { _hlPos = right ? Position.RB : Position.LB; _hlWingBack = true; UIShell.Instance.Rebuild(); } }));
            }
            // Seçili (Highlight) mevkinin dışına beyaz halka (FM): noktanın kendi siyah kenarı değişmez
            var hl = _hlPos == Position.CF ? Position.ST : _hlPos;
            float selX = 50, selY = 50; bool hasSel = true;
            if (_hlWingBack) { selX = _hlPos == Position.RB ? 82 : 18; selY = 58; }
            else if (PosXY.TryGetValue(hl, out var sel)) { selX = sel.x; selY = sel.y; }
            else hasSel = false;
            if (hasSel)
            {
                var ring = new VisualElement { pickingMode = PickingMode.Ignore }; ring.AddToClassList("pos-ring");
                ring.style.position = UnityEngine.UIElements.Position.Absolute;
                ring.style.left = Length.Percent(selX); ring.style.top = Length.Percent(selY);
                ring.style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
                pitch.Add(ring);
            }
            return pitch;
        }

        /// <summary>Tıklanmayan küçük kroki (karşılaştırma sayfası): aynı ızgara ve renkler, halka ana mevkide; scale ile boyut (1 = oyuncu sayfasındaki 170×230).</summary>
        internal static VisualElement StaticPitch(Player p, float scale = 1f)
        {
            var pitch = new VisualElement(); pitch.AddToClassList("pitch"); pitch.style.width = 170 * scale; pitch.style.height = 230 * scale;
            VisualElement Part(string cls) { var v = new VisualElement(); v.AddToClassList(cls); pitch.Add(v); return v; }
            Part("pitch-half"); Part("pitch-circle"); Part("pitch-box-top"); Part("pitch-box-bottom");
            VisualElement Dot(float x, float y, int rating, string name, double stars)
            {
                var d = new VisualElement(); d.AddToClassList("pos-dot"); var fam = PositionFit.Of(rating);
                d.AddToClassList(fam == Familiarity.Natural ? "natural" : fam == Familiarity.Accomplished ? "accomplished" : fam == Familiarity.Competent ? "competent" : fam == Familiarity.Unconvincing ? "unconvincing" : fam == Familiarity.Awkward ? "awkward" : "ineffectual");
                d.style.position = UnityEngine.UIElements.Position.Absolute; d.style.left = Length.Percent(x); d.style.top = Length.Percent(y);
                d.style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
                var (sLo, sHi) = SuperLig.Core.Rating.SquadCoverage.StarsRange(GameBootstrap.Instance?.World, GameBootstrap.Instance?.MyClub, p, stars); d.tooltip = $"{name} · {PositionFit.Label(fam)} · " + (sHi > sLo + 1e-9 ? $"{sLo:0.0}–{sHi:0.0}★ (not fully known)" : $"{sLo:0.0}★");
                return d;
            }
            foreach (var kv in PosXY)
            {
                var pos = kv.Key;
                int r = pos == Position.ST ? Math.Max(p.PosRating(Position.ST), p.PosRating(Position.CF)) : p.PosRating(pos);
                if ((pos == Position.GK) != p.IsGoalkeeper) r = 1;
                pitch.Add(Dot(kv.Value.x, kv.Value.y, r, PositionFormat.Fm(pos, System.Array.Empty<Position>()), PositionFit.StarsAt(p, pos)));
            }
            foreach (bool right in new[] { false, true })
                pitch.Add(Dot(right ? 82 : 18, 58, PositionFit.WingBackRating(p, right), right ? "WB (R)" : "WB (L)", PositionFit.WingBackStars(p, right)));
            var main = p.Position == Position.CF ? Position.ST : p.Position;
            if (PosXY.TryGetValue(main, out var sel))
            {
                var ring = new VisualElement { pickingMode = PickingMode.Ignore }; ring.AddToClassList("pos-ring");
                ring.style.position = UnityEngine.UIElements.Position.Absolute; ring.style.left = Length.Percent(sel.x); ring.style.top = Length.Percent(sel.y);
                ring.style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
                pitch.Add(ring);
            }
            return pitch;
        }

        /// <summary>Krokide bir nokta: konum (%), mevki puanı (renk), ipucu adı ve o yerdeki yıldız; tıklanınca Highlight o yere geçer.</summary>
        private VisualElement Dot(float x, float y, int rating, string name, double stars, bool selected, Action onClick)
        {
            var d = new VisualElement(); d.AddToClassList("pos-dot");
            var fam = PositionFit.Of(rating);
            d.AddToClassList(fam == Familiarity.Natural ? "natural" : fam == Familiarity.Accomplished ? "accomplished" : fam == Familiarity.Competent ? "competent" : fam == Familiarity.Unconvincing ? "unconvincing" : fam == Familiarity.Awkward ? "awkward" : "ineffectual");
            d.style.position = UnityEngine.UIElements.Position.Absolute;
            d.style.left = Length.Percent(x); d.style.top = Length.Percent(y);
            d.style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
            var (sLo, sHi) = SuperLig.Core.Rating.SquadCoverage.StarsRange(World, MyClub, _p, stars);   // tanınmayan oyuncuda yıldız aralık (gerçek CA sızmaz)
            d.tooltip = $"{name} · {PositionFit.Label(fam)} · " + (sHi > sLo + 1e-9 ? $"{sLo:0.0}–{sHi:0.0}★ (not fully known)" : $"{sLo:0.0}★") + (selected ? "  (highlighted)" : "  — click to highlight");
            d.RegisterCallback<ClickEvent>(_ => onClick());
            return d;
        }

        private VisualElement AttributesPanel()
        {
            var w = Widget(null, out var body, 1f);
            w.AddToClassList("dark-panel");   // nitelik panelinin zemini siyaha yakın (karar: FM'deki gibi; POSITIONS paneli de aynı, öteki paneller panel renginde)

            // Highlight (FM'deki gibi): sahadaki mevki noktasına tıklanınca o mevkinin OVR'ında kullanılan nitelikler çerçeveyle vurgulanır
            var hl = new VisualElement(); hl.AddToClassList("row"); hl.AddToClassList("hl-row");
            var hlRows = new List<VisualElement>();   // vurgulanabilir satırlar (seçili mevkide ağırlığı > 0); onay kutusu çubuk tonunu yerinde değiştirir
            var check = new VisualElement(); check.AddToClassList("checkbox"); check.EnableInClassList("on", s_hlOn); check.tooltip = "Frame the attributes used in the highlighted position's rating";
            var box = new VisualElement(); box.AddToClassList("box"); var tick = new Label("✓"); tick.AddToClassList("tick"); box.Add(tick); check.Add(box);
            check.RegisterCallback<ClickEvent>(_ => { s_hlOn = !s_hlOn; check.EnableInClassList("on", s_hlOn); foreach (var r in hlRows) ApplyHighlight(r, s_hlOn); });
            hl.Add(check);
            // Highlight: seçili mevkinin uzun adı + o mevkideki yıldız (ipucunda kademe); açıklama notu yok
            var hlPos = _hlPos == Position.CF ? Position.ST : _hlPos;
            // Kanat bek seçiliyse ad "Wing Back (Right/Left)", kademe ve yıldız kanat bek puanından; nitelik ağırlıkları bekinki (WingBackOvr bek ağırlıklarıyla hesaplanır)
            bool wbRight = _hlPos == Position.RB;
            string hlName = _hlWingBack ? (wbRight ? "Wing Back (Right)" : "Wing Back (Left)") : PositionFormat.LongName(hlPos);
            int hlRating = _hlWingBack ? PositionFit.WingBackRating(_p, wbRight) : _p.PosRating(hlPos);
            var hlFam = _hlWingBack ? PositionFit.Of(hlRating) : PositionFit.FamiliarityAt(_p, hlPos);
            double hlStarVal = _hlWingBack ? PositionFit.WingBackStars(_p, wbRight) : PositionFit.StarsAt(_p, hlPos);
            var hlLabel = new Label($"Highlight: {hlName} · {PositionFit.Label(hlFam)}"); hlLabel.AddToClassList("wline"); hlLabel.AddToClassList("hdr-strong"); hl.Add(hlLabel);
            var (hlLo, hlHi) = SuperLig.Core.Rating.SquadCoverage.StarsRange(World, MyClub, _p, hlStarVal);   // tanınmayan oyuncuda aralık: kesin kısım sarı, belirsiz beyaz
            var hlStars = MakeStars(hlLo, false, 12, hlHi > hlLo + 1e-9 ? hlHi : -1); hlStars.style.marginLeft = 10; hlStars.style.flexShrink = 0;
            hlStars.tooltip = (hlHi > hlLo + 1e-9 ? $"{hlLo:0.0}–{hlHi:0.0}★ (not fully known)" : $"{hlLo:0.0}★") + $" at {hlName} · {PositionFit.Label(hlFam)}";
            hl.Add(hlStars);
            body.Add(hl);   // bilgi düzeyi etiketi artık COACH SUMMARY kartında, yıldızların yanında (ScoutBadge)

            var trend = Knowledge.IsKnown(World, MyClub, _p) ? Development.TrendLevels(World, _p) : null;   // eğilim okları: yalnız nitelikleri tam bilinen oyuncuda (DEVELOPMENT kutusu gibi)
            var cols = new VisualElement(); cols.AddToClassList("row");
            // Sütun sırası saha oyuncusunda Technical · Mental · Physical; kalecide Technical'ın yerine (ilk sütun) Goalkeeping gelir
            var groups = AttrInfo.Groups.Where(g => g.name != "Goalkeeping" && g.name != "Technical").ToList();
            groups.Insert(0, AttrInfo.Groups.First(g => g.name == (_p.IsGoalkeeper ? "Goalkeeping" : "Technical")));
            foreach (var (gname, attrs) in groups)
            {
                var col = new VisualElement(); col.AddToClassList("attr-col"); col.AddToClassList("pp-col");   // pp-col: sayılar sütun kenarından içeride, sütunlar arasında düşey beyaz çizgi
                col.Add(Line(gname.ToUpperInvariant(), "attr-title"));
                // Satırlar ada göre sıralı
                // blank: NONE oyuncuda hakkında hiç fikir olmayan nitelik — sayı yerine "-" (Knowledge.AttrHidden)
                var rows = attrs.Select(a => { var (lo, hi) = Knowledge.AttrRange(World, MyClub, _p, a); return (name: AttrInfo.Name(a), code: AttrInfo.Code(a), lo, hi, w: RatingCalculator.WeightOf(_hlPos, a), blank: Knowledge.AttrHidden(World, MyClub, _p, a), dir: trend == null ? (int?)null : trend[(int)a]); }).ToList();
                if (gname == "Goalkeeping")   // kaleci sütununda First Touch ve Passing de (FM'in kaleci profili)
                    rows.AddRange(AttrInfo.GkExtra.Select(a => { var (lo, hi) = Knowledge.AttrRange(World, MyClub, _p, a); return (name: AttrInfo.Name(a), code: AttrInfo.Code(a), lo, hi, w: RatingCalculator.WeightOf(_hlPos, a), blank: Knowledge.AttrHidden(World, MyClub, _p, a), dir: trend == null ? (int?)null : trend[(int)a]); }));
                // Satır zemini iki tonlu (bir koyu gri, bir açık gri — .attr-row / .attr-row.alt): çubuktan kalan yerde satırlar birbirinden ayrılır
                foreach (var r in rows.OrderBy(x => x.name, StringComparer.Ordinal)) { var row = AttrRow(r.name, r.code, r.lo, r.hi, r.w, r.blank, r.dir); if (r.w > 0) hlRows.Add(row); if (col.childCount % 2 == 0) row.AddToClassList("alt"); col.Add(row); }
                if (gname == "Physical") { var hr = PlainRow("Height", _p.HeightCm + " cm"); if (col.childCount % 2 == 0) hr.AddToClassList("alt"); col.Add(hr); }
                cols.Add(col);
            }
            if (cols.childCount > 0) cols[cols.childCount - 1].AddToClassList("last");   // son sütun: çizgi ve dış boşluk yok
            body.Add(cols);
            return w;
        }

        /// <summary>
        /// Nitelik satırı; v = FM ölçeği 1–20. Çubuk ad sütununun altında (20 = tam genişlik), sayı ve çubuk değere göre renkli.
        /// weight &gt; 0 → seçili mevkinin OVR'ında kullanılan nitelik: satır cyan çerçeveli (Highlight onay kutusu açıksa).
        /// </summary>
        /// <summary>Vurgu: seçili mevkinin OVR'ında kullanılan (ağırlık &gt; 0) her niteliğin satırı tek tip cyan çerçeveli (USS .attr-row.hl); ana/ikincil ayrımı yok, ağırlık yalnızca ipucunda.
        /// Nitelik adları her zaman kalın. Denenip vazgeçilenler: beyaz çerçeve, koyu çubuk, yalnızca kalın ad, iki tonlu (cyan/teal) çerçeve.</summary>
        private static void ApplyHighlight(VisualElement row, bool on)
        {
            double w = row.userData is double d ? d : 0;
            row.EnableInClassList("hl", on && w > 0);
        }

        /// <summary>EĞİLİM OKU (karar; tasarım §11.6): dolu yön oku (navigasyon oku biçimi: sivri uç, arkası çentikli). Rengi ve eğimi değişimin büyüklüğünü söyler — çok yükselen dik yukarı yeşil,
        /// yükselen sağ yukarı sarı-yeşil, düşen sağ aşağı turuncu, çok düşen dik aşağı kırmızı; 0: boş yer (sayılar hizalı kalır). Kademe Sim.Development.TrendLevels'tan (+2 … −2) —
        /// DEVELOPMENT grafiğiyle aynı veri. Oyuncu sayfasının nitelik satırları, bireysel antrenmanın sonuç mesajı ve DEVELOPMENT penceresinin listesi kullanır. userData: kademe (SetTrend değiştirir).</summary>
        public static readonly UnityEngine.Color TrendUp = new UnityEngine.Color(0.80f, 0.88f, 0.31f);     // #CCE04F sarı-yeşil: yükselen
        public static readonly UnityEngine.Color TrendDown = new UnityEngine.Color(0.95f, 0.61f, 0.24f);   // #F29B3D turuncu: düşen
        public static VisualElement TrendArrow(int level)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore, userData = level }; e.AddToClassList("attr-trend");
            e.generateVisualContent += ctx =>
            {
                int d = ctx.visualElement.userData is int v ? v : 0; if (d == 0) return;
                var rc = ctx.visualElement.contentRect; float s = UnityEngine.Mathf.Min(rc.width, rc.height) * 0.5f - 0.5f; if (s < 2f) return;
                // okun yönü: çok yükselen 68° yukarı · yükselen 35° yukarı · düşen 35° aşağı · çok düşen 68° aşağı (ekranda y aşağı doğru artar)
                float rad = (d >= 2 ? -68f : d == 1 ? -35f : d == -1 ? 35f : 68f) * UnityEngine.Mathf.Deg2Rad, cs = UnityEngine.Mathf.Cos(rad), sn = UnityEngine.Mathf.Sin(rad);
                var c = rc.center;
                UnityEngine.Vector2 At(float x, float y) => new UnityEngine.Vector2(c.x + s * (x * cs - y * sn), c.y + s * (x * sn + y * cs));
                var p = ctx.painter2D; p.fillColor = d >= 2 ? AttrHigh : d == 1 ? TrendUp : d == -1 ? TrendDown : AttrLow;
                // biçim (uç sağda, birim çemberin içinde): uç · üst kanat · arkadaki çentik · alt kanat
                p.BeginPath(); p.MoveTo(At(1.00f, 0f)); p.LineTo(At(-0.70f, -0.70f)); p.LineTo(At(-0.26f, 0f)); p.LineTo(At(-0.70f, 0.70f)); p.ClosePath(); p.Fill();
            };
            return e;
        }
        public static void SetTrend(VisualElement arrow, int level) { arrow.userData = level; arrow.MarkDirtyRepaint(); }

        private static VisualElement AttrRow(string attrName, string code, int lo, int hi, double weight = 0, bool blank = false, int? trend = null)
        {
            if (blank) { lo = 0; hi = 0; }   // "-": hiç fikir yok — çubuk boş, sayı yerine çizgi
            bool range = hi > lo;
            int mid = (lo + hi + 1) / 2;
            var c = AttrColor(range ? mid : lo);
            var row = new VisualElement(); row.AddToClassList("attr-row");
            row.userData = weight;
            if (weight > 0) row.tooltip = "Used in this position's rating";   // ağırlığın sayısı yazılmaz (gizli rakam)
            var box = new VisualElement(); box.AddToClassList("attr-namebox");
            var fill = new VisualElement(); fill.AddToClassList("attr-fill");
            // Kısmen tanınan oyuncu: çubuk alt sınıra kadar dolu (belirsiz bölge çizilmez; aralık sağdaki rakamda görünür)
            fill.style.width = Length.Percent(lo * 100f / Attributes.FmMax);
            fill.style.backgroundColor = BarColor(c);
            box.Add(fill);
            var name = new Label(attrName); name.AddToClassList("attr-name"); name.tooltip = code;
            box.Add(name);
            if (weight > 0 && s_hlOn) ApplyHighlight(row, true);
            var val = new Label(blank ? "-" : range ? $"{lo}–{hi}" : lo.ToString()); val.AddToClassList("attr-val");
            if (blank) val.AddToClassList("dim"); else val.style.color = AttrNumColor(range ? mid : lo);   // sayı parlak ton; çubuk c (soluk ton); çizgi soluk
            if (range) val.AddToClassList("range");                       // aynı font boyu ve kalınlık; yalnızca daha geniş kutu
            row.Add(box); if (trend.HasValue) row.Add(TrendArrow(trend.Value)); row.Add(val);
            // Highlight çerçevesi ayrı katman (satırın üstüne çizilir): değer çubuğu satırı üstten alta doldurur, satırın kendi çerçevesi yok (USS .attr-col.pp-col > .attr-row)
            var frame = new VisualElement { pickingMode = PickingMode.Ignore }; frame.AddToClassList("attr-hl-frame"); row.Add(frame);
            return row;
        }

        /// <summary>Nitelik panelinin zemini (USS .widget.dark-panel ile aynı renk) — değer çubuğunun opak rengi bundan hesaplanır.</summary>
        private static readonly UnityEngine.Color PanelDark = new UnityEngine.Color(12f / 255f, 12f / 255f, 14f / 255f);
        /// <summary>Değer çubuğunun rengi: sınıf renginin (AttrColor) panel zemini üstündeki %28 saydam görünüşü, OPAK olarak — satır zemini iki tonlu olduğundan saydam çubuğun tonu
        /// satırdan satıra değişirdi (karar: çubukların rengi aynı kalır). Karışım doğrusal renk uzayındadır (proje Linear: arayüz saydamlığı doğrusal uzayda karıştırır).</summary>
        private static UnityEngine.Color BarColor(UnityEngine.Color c)
        {
            var lin = UnityEngine.Color.Lerp(PanelDark.linear, c.linear, 0.28f); lin.a = 1f;
            return lin.gamma;
        }

        /// <summary>Nitelik sütunları — oyuncu sayfasının nitelik panelindeki üç sütun (kalecide ilk sütun Goalkeeping), vurgu şeridi olmadan; gelen kutusundaki scout raporu ve bireysel antrenmanın sonuç mesajı kullanır.
        /// Değerler izleyen kulübün bilgi derecesiyledir (aralık ya da scout tahmini), günün bilgisiyle. Nitelikleri tam bilinen oyuncuda eğilim okları; mark: çerçevelenen nitelik (çalışılan).</summary>
        public static VisualElement AttributeColumns(World world, Club viewer, Player p, Attr? mark = null)
        {
            var trend = Knowledge.IsKnown(world, viewer, p) ? Development.TrendLevels(world, p) : null;
            var cols = new VisualElement(); cols.AddToClassList("row"); cols.AddToClassList("mail-attrs");
            var groups = AttrInfo.Groups.Where(g => g.name != "Goalkeeping" && g.name != "Technical").ToList();
            groups.Insert(0, AttrInfo.Groups.First(g => g.name == (p.IsGoalkeeper ? "Goalkeeping" : "Technical")));
            foreach (var (gname, attrs) in groups)
            {
                var col = new VisualElement(); col.AddToClassList("attr-col"); col.AddToClassList("pp-col");
                col.Add(Line(gname.ToUpperInvariant(), "attr-title"));
                var list = attrs.ToList(); if (gname == "Goalkeeping") list.AddRange(AttrInfo.GkExtra);
                foreach (var a in list.OrderBy(x => AttrInfo.Name(x), StringComparer.Ordinal))
                {
                    var (lo, hi) = Knowledge.AttrRange(world, viewer, p, a);
                    var row = AttrRow(AttrInfo.Name(a), AttrInfo.Code(a), lo, hi, 0, Knowledge.AttrHidden(world, viewer, p, a), trend == null ? (int?)null : trend[(int)a]); if (col.childCount % 2 == 0) row.AddToClassList("alt"); col.Add(row);
                    if (mark == a) row.AddToClassList("hl");
                }
                if (gname == "Physical") { var hr = PlainRow("Height", p.HeightCm + " cm"); if (col.childCount % 2 == 0) hr.AddToClassList("alt"); col.Add(hr); }
                cols.Add(col);
            }
            if (cols.childCount > 0) cols[cols.childCount - 1].AddToClassList("last");
            return cols;
        }

        private static VisualElement PlainRow(string k, string v)
        {
            var row = new VisualElement(); row.AddToClassList("attr-row");
            var box = new VisualElement(); box.AddToClassList("attr-namebox");
            var name = new Label(k); name.AddToClassList("attr-name"); box.Add(name);
            var val = new Label(v); val.AddToClassList("attr-val"); val.AddToClassList("dim");
            row.Add(box); row.Add(val);
            return row;
        }

        /// <summary>AYAK (FM'deki gibi; karar): ayağın adı, altında gücünün sözle derecesi, altında altı parçalı çubuk — derece kadar parça yanar. Dereceler: Very Weak 1 · Weak 2 · Reasonable 3 ·
        /// Fairly Strong 4 · Strong 5 · Very Strong 6. Tercih edilen ayak Very Strong'dur (verideki bütün oyuncularda güçlü ayak 20); öteki ayak zayıf ayak yıldızından (Player.WeakFoot 1–5 → derece 1–5).
        /// Renk oyunun nitelik renkleriyle (AttrNumColor): 1–2 kırmızı, 3–4 sarı, 5–6 yeşil. Sayı yazılmaz.</summary>
        private static readonly string[] FootWords = { "Very Weak", "Weak", "Reasonable", "Fairly Strong", "Strong", "Very Strong" };
        private VisualElement FootBar(string title, int level)
        {
            level = Math.Max(1, Math.Min(6, level));
            var col = new VisualElement(); col.style.flexGrow = 1; col.style.flexBasis = 0;
            col.Add(Line(title, "tiny-title"));
            col.Add(Line(FootWords[level - 1], null));
            var bar = new VisualElement(); bar.AddToClassList("row"); bar.style.marginTop = 3; bar.style.marginBottom = 2;
            var on = AttrNumColor(level <= 2 ? 5 : level <= 4 ? 12 : 18);
            for (int i = 0; i < 6; i++)
            {
                var seg = new VisualElement(); seg.style.width = 11; seg.style.height = 4; seg.style.marginRight = 3;
                seg.style.borderTopLeftRadius = seg.style.borderTopRightRadius = seg.style.borderBottomLeftRadius = seg.style.borderBottomRightRadius = 2;
                seg.style.backgroundColor = i < level ? on : new UnityEngine.Color(1f, 1f, 1f, 0.16f);
                bar.Add(seg);
            }
            col.Add(bar);
            return col;
        }

        private VisualElement InfoPanel()
        {
            var w = Widget(null, out var body, 0f);
            w.style.width = 210; w.style.flexShrink = 0;
            {   // LEFT FOOT · RIGHT FOOT: yan yana iki sütun (FootBar)
                bool leftPref = _p.PreferredFoot == Foot.Left; int weak = Math.Max(1, Math.Min(5, _p.WeakFoot));
                var feet = new VisualElement(); feet.AddToClassList("row");
                feet.Add(FootBar("LEFT FOOT", leftPref ? 6 : weak)); feet.Add(FootBar("RIGHT FOOT", leftPref ? weak : 6));
                body.Add(feet);
            }
            body.Add(Line("REPUTATION", "tiny-title"));
            body.Add(Line("— (reputation system later)", "muted"));
            body.Add(Line("PERSONALITY", "tiny-title"));
            body.Add(Line("— (personality system later)", "muted"));
            body.Add(Line("MEDIA DESCRIPTION", "tiny-title"));
            body.Add(Line("—", "muted"));
            body.Add(Line("PLAYER TRAITS", "tiny-title"));
            if (_p.PlayStyles.Count == 0) body.Add(Line("None", "muted"));
            foreach (var s in _p.PlayStyles) body.Add(Line("• " + s, null));
            return w;
        }

        // ---------- Alt widget'lar ----------
        /// <summary>FITNESS kutusu: sağlam oyuncuda başlık (Fully fit / Needs a rest …), Condition ve Match sharpness çubukları, Injury risk; sakatta başlık "Injured — …" (enjeksiyon hakkı varsa
        /// yanında beyaz çerçeveli "Ijc", üstüne gelince açıklaması), altında "Out for … · … injury, since …", sonra iki çubuk. Satır sayısı ikisinde aynıdır ve yazılar tek satırdır (sığmayan
        /// üç noktayla kesilir, tamamı üstüne gelince): sayfa her oyuncuda aynı boyda kalır, kaydırma çıkmaz.</summary>
        private VisualElement FitnessWidget()
        {
            var w = Widget("FITNESS", out var body, 1f);
            var inj = _p.Injury;
            if (inj == null) body.Add(OneLine(SuperLig.Core.Sim.Fitness.Headline(_p.Condition, _p.Sharpness), "hdr-strong"));
            else
            {
                var head = new VisualElement(); head.AddToClassList("row"); head.style.alignItems = Align.Center;
                var hl = OneLine($"Injured — {inj.Name}", "hdr-strong"); hl.style.flexShrink = 1; head.Add(hl);
                if (MyClub != null && _p.ClubId == MyClub.Id && SuperLig.Core.Sim.Injuries.InjectionMatch(World, _p) != null)
                {   // enjeksiyon hakkı (sıradaki resmî maç): maç ekranındaki "Ijc" rozeti; açıklaması üstüne gelince
                    var ijc = new Label("Ijc"); ijc.AddToClassList("pp-ijc"); string tip = SuperLig.Core.Sim.Injuries.InjectionHint();
                    ijc.RegisterCallback<MouseEnterEvent>(_ => UIShell.Instance?.ShowHover(ijc, tip)); ijc.RegisterCallback<MouseLeaveEvent>(_ => UIShell.Instance?.HideHover());
                    head.Add(ijc);
                }
                body.Add(head);
                body.Add(OneLine($"Out for {SuperLig.Core.Sim.Injuries.Label(inj, World.Calendar.Today)} · {SuperLig.Core.Sim.Injuries.SeverityLabel(inj.Severity).ToLowerInvariant()} injury, since {inj.Start:d MMM}", "attr-lo"));   // kesin süre yok: aralık, zamanla daralır
            }
            body.Add(Meter("Condition", _p.Condition, SuperLig.Core.Sim.Fitness.ConditionText(_p.Condition)));      // yüzde yok: söz + çubuk (yüzde hiçbir yerde yazılmaz — gizli rakam)
            body.Add(Meter("Match sharpness", _p.Sharpness, SuperLig.Core.Sim.Fitness.SharpnessText(_p.Sharpness)));
            if (inj == null) body.Add(Line("Injury risk: —", "muted"));   // sakatta bu satırın yerini "Out for …" alır (satır sayısı aynı)
            return w;
        }

        /// <summary>Tek satırlık yazı: sığmazsa üç noktayla kesilir; kesildiyse üstüne gelince tamamı (UIShell.ShowHover).</summary>
        private static Label OneLine(string text, string cls)
        {
            var l = Line(text, cls);
            l.style.whiteSpace = WhiteSpace.NoWrap; l.style.overflow = Overflow.Hidden; l.style.textOverflow = TextOverflow.Ellipsis;
            l.RegisterCallback<MouseEnterEvent>(_ =>
            {
                float need = l.MeasureTextSize(text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x;
                if (need > l.contentRect.width + 0.5f) UIShell.Instance?.ShowHover(l, text);
            });
            l.RegisterCallback<MouseLeaveEvent>(_ => UIShell.Instance?.HideHover());
            return l;
        }

        /// <summary>DEVELOPMENT (karar; tasarım §11.6): niteliklerin eğilimi (Sim.Development.Trend — nitelik satırlarındaki oklarla aynı) — iki satır: "Last month" ve "12 months", her birinde yükselen nitelik sayısı (yeşil ▲ n)
        /// ve düşen nitelik sayısı (kırmızı ▼ n); 12 months satırı sayfadaki okların sayısıdır. Veri Sim.Development.History (gelişim kaydı + dalgalanma). Yalnız başlık ("DEVELOPMENT ›") tıklanır: grafik penceresi açılır (DevelopmentWindow); kutunun gövdesi tıklanmaz, üstüne gelince yanmaz.
        /// Nitelikleri tam bilinmeyen oyuncuda (Knowledge.IsKnown değil) "Not fully known" yazar ve pencere açılmaz — geçmiş kesin değerleri gösterirdi. İlk aylık adımdan önce satırlar "—"
        /// (pencere yine açılır: bugünkü değerler tek noktayla).</summary>
        private VisualElement DevelopmentWidget()
        {
            var w = Widget("DEVELOPMENT", out var body, 1f);
            if (!Knowledge.IsKnown(World, MyClub, _p)) { body.Add(Line("Not fully known", "muted")); return w; }
            var (first, vals) = Development.History(World, _p);
            int n = vals.Length;
            var shown = new HashSet<Attr>(AttrInfo.Groups.Where(g => g.name != (_p.IsGoalkeeper ? "Technical" : "Goalkeeping")).SelectMany(g => g.attrs)); if (_p.IsGoalkeeper) foreach (var a in AttrInfo.GkExtra) shown.Add(a);   // sayfada görünen nitelikler
            VisualElement DevRow(string label, int back)
            {
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("stat-row");
                var l = new Label(label); l.AddToClassList("stat-cell"); l.style.flexGrow = 1; row.Add(l);
                if (n < 2) { var none = new Label("—"); none.AddToClassList("stat-cell"); none.AddToClassList("num"); none.style.width = 96; row.Add(none); return row; }
                var dirs = Development.Trend(World, _p, first, vals, back); int up = 0, down = 0;
                foreach (var a in shown) { int d = dirs[(int)a]; if (d > 0) up++; else if (d < 0) down++; }
                var u = new Label($"▲ {up}"); u.AddToClassList("stat-cell"); u.AddToClassList("num"); u.style.width = 48; if (up > 0) u.style.color = AttrHigh; else u.AddToClassList("muted"); row.Add(u);
                var dn = new Label($"▼ {down}"); dn.AddToClassList("stat-cell"); dn.AddToClassList("num"); dn.style.width = 48; if (down > 0) dn.style.color = AttrLow; else dn.AddToClassList("muted"); row.Add(dn);
                return row;
            }
            body.Add(DevRow("Last month", 1));
            body.Add(DevRow("12 months", Development.TrendMonths));
            var head = w.Q<Label>(className: "widget-title");
            if (head != null)
            {   // yalnız başlık tıklanır (öteki kutuların "BAŞLIK ›" düzeni): turuncu, üstüne gelince beyaz
                head.text = "DEVELOPMENT  ›"; head.AddToClassList("link"); head.tooltip = "Attribute changes month by month";
                head.RegisterCallback<ClickEvent>(_ => DevelopmentWindow.Show(World, _p));
            }
            return w;
        }

        private VisualElement FormWidget()
        {
            var w = Widget("FORM", out var body, 1f);
            var last = _p.RecentRatings.Skip(Math.Max(0, _p.RecentRatings.Count - 10)).ToList();
            if (last.Count == 0) body.Add(Line("No matches played yet", "muted"));
            else
            {
                var bars = new VisualElement(); bars.AddToClassList("form-bars");
                foreach (var r in last)
                {
                    var b = new VisualElement(); b.AddToClassList("bar");
                    b.style.height = 4f + (float)(Math.Max(0, Math.Min(10, r)) / 10.0) * 36f;
                    b.EnableInClassList("good", r >= 7.0); b.EnableInClassList("bad", r < 6.0);
                    b.tooltip = r.ToString("0.0");
                    bars.Add(b);
                }
                body.Add(bars);
            }
            body.Add(Line($"Av. rating {(_p.RecentRatings.Count == 0 ? "—" : _p.AvgRating.ToString("0.00"))}  ·  {_p.Goals} goals  ·  {_p.Assists} assists", "muted"));
            return w;
        }

        /// <summary>SEASON STATS: süren sezonun yarışma başına istatistikleri (Player.CompStats) — oyuncunun maça çıktığı yarışmalar, lig başta (lig, FA Cup, Avrupa kupaları; hazırlık maçları yok):
        /// APPS (ilk 11 (yedekten)) · GLS · AST · AV RAT; birden çok yarışmada oynadıysa altta Total. Hiç maça çıkmadıysa "No matches played yet".</summary>
        private VisualElement SeasonStatsWidget()
        {
            var w = Widget("SEASON STATS", out var body, 1.6f);
            body.Add(StatRow("COMPETITION", "APPS", "GLS", "AST", "AV RAT", true));
            int n = 0;
            foreach (var kind in SeasonArchive.Kinds)
            {
                var c = _p.StatsIn((int)kind); if (c == null || c.Played == 0) continue; n++;
                string kname = kind == CompetitionKind.League ? (_p.ClubId.HasValue ? World.LeagueOf(_p.ClubId.Value)?.Name : null) ?? "League" : EuroCompetition.KindName(kind);   // arka plan ligi: ligin kendi adı
                body.Add(StatRow(kname, AppsText(c), c.Goals.ToString(), c.Assists.ToString(), RatingText(c), false, kind));
            }
            if (n == 0) body.Add(Line("No matches played yet", "muted"));
            else if (n > 1) { var t = SeasonTotal(_p.StatsIn); body.Add(StatRow("Total", AppsText(t), t.Goals.ToString(), t.Assists.ToString(), RatingText(t), false, CompetitionKind.Friendly)); }   // Total: logosuz boş yuva (adlar hizalı)
            return w;
        }

        private static string AppsText(CompStats c) => c.SubApps > 0 ? $"{c.Apps} ({c.SubApps})" : c.Apps.ToString();
        private static string RatingText(CompStats c) => c.Rated == 0 ? "—" : c.AvgRating.ToString("0.00");

        /// <summary>Bir sezonun toplamı: istatistiği arşive giren yarışmaların (SeasonArchive.Kinds — lig, Championship, FA Cup, Avrupa kupaları, arka plan ligi; hazırlık maçları yok) sayaçları toplanır;
        /// puan ortalaması bütün puanlanmış maçların ortalamasıdır.</summary>
        private static CompStats SeasonTotal(Func<int, CompStats> statsIn)
        {
            var t = new CompStats();
            foreach (var kind in SeasonArchive.Kinds)
            {
                var c = statsIn((int)kind); if (c == null) continue;
                t.Apps += c.Apps; t.SubApps += c.SubApps; t.Goals += c.Goals; t.Assists += c.Assists; t.MotM += c.MotM; t.Yellows += c.Yellows; t.Reds += c.Reds;
                t.CleanSheets += c.CleanSheets; t.Shots += c.Shots; t.Minutes += c.Minutes; t.Rated += c.Rated; t.RatingSum += c.RatingSum;
            }
            return t;
        }

        /// <summary>CAREER (karar; tasarım §11.6): ilk sezon bitince sayfanın en altında, tam en. Satır başına bir sezon — süren sezon başta, ardından biten sezonlar yeniden eskiye
        /// (arşiv: World.History, tasarım §2.10; oyuncunun hiç maça çıkmadığı biten sezonun satırı yoktur). Sayılar o sezonun lig, FA Cup ve Avrupa maçlarının toplamıdır (SeasonTotal).</summary>
        private VisualElement CareerWidget()
        {
            var w = Widget("CAREER", out var body, 1f);
            body.Add(CareerRow("SEASON", null, null));
            body.Add(CareerRow(World.SeasonLabel, _p.ClubId.HasValue ? World.GetClub(_p.ClubId.Value) : null, SeasonTotal(_p.StatsIn)));
            for (int i = World.History.Count - 1; i >= 0; i--)
            {
                var a = World.History[i]; var ps = a.Of(_p.Id); if (ps == null) continue;
                body.Add(CareerRow(a.Label, ps.ClubId >= 0 ? World.GetClub(ps.ClubId) : null, SeasonTotal(ps.StatsIn)));
            }
            return w;
        }

        /// <summary>CAREER satırı (s null: başlık satırı): SEASON · CLUB (amblem + ad, esner; tıklayınca kulüp sayfası — biten sezonda o sezonun son günündeki kulübü; insan kulübü mor) ·
        /// APPS (ilk 11 (yedekten)) · GLS · AST · CS (yalnız kalecide; ötekilerde "—") · POM · YEL · RED · AV RAT (puanlanmış maçı yoksa "—").</summary>
        private VisualElement CareerRow(string season, Club club, CompStats s)
        {
            bool head = s == null;
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("stat-row"); if (head) row.AddToClassList("head");
            Label Cell(string t, float wdt, bool num) { var l = new Label(t); l.AddToClassList("stat-cell"); if (num) l.AddToClassList("num"); l.style.width = wdt; l.style.flexShrink = 0; return l; }
            row.Add(Cell(season, 90, false));
            var cl = new VisualElement(); cl.AddToClassList("row"); cl.AddToClassList("career-club");
            if (head) { var h = new Label("CLUB"); h.AddToClassList("stat-cell"); cl.Add(h); }
            else
            {
                if (club != null) { var bd = ClubLogos.Badge(club, 16); bd.style.flexShrink = 0; bd.style.marginRight = 6; cl.Add(bd); }
                var n = new Label(club?.DisplayName ?? "No club"); n.AddToClassList("stat-cell"); n.AddToClassList("career-club-name");
                if (club != null) { n.AddToClassList("link"); n.EnableInClassList("human", club.IsHuman); var c0 = club; n.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(c0)); }
                cl.Add(n);
            }
            row.Add(cl);
            string[] v = head ? new[] { "APPS", "GLS", "AST", "CS", "POM", "YEL", "RED", "AV RAT" }
                : new[] { AppsText(s), s.Goals.ToString(), s.Assists.ToString(), _p.Position == Position.GK ? s.CleanSheets.ToString() : "—", s.MotM.ToString(), s.Yellows.ToString(), s.Reds.ToString(), RatingText(s) };
            float[] wd = { 76, 52, 52, 52, 52, 52, 52, 68 };
            for (int i = 0; i < v.Length; i++) row.Add(Cell(v[i], wd[i], true));
            return row;
        }

        /// <param name="kind">Yarışma satırı: adın solunda 16 px'lik logo yuvası (yarışmanın logosu, beyaz; logosuz yarışmada boş — adlar hizalı kalır). null: başlık satırı (yuvasız).</param>
        private static VisualElement StatRow(string a, string b, string c, string d, string e, bool header, CompetitionKind? kind = null)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("stat-row"); if (header) row.AddToClassList("head");
            Label L(string t, float wdt, bool num) { var l = new Label(t); l.AddToClassList("stat-cell"); if (num) l.AddToClassList("num"); if (wdt > 0) l.style.width = wdt; else l.style.flexGrow = 1; return l; }
            if (kind.HasValue)
            {
                var slot = new VisualElement(); slot.AddToClassList("stat-logo"); var ic = CompLogos.Icon(kind.Value, 16); if (ic != null) slot.Add(ic); row.Add(slot);
            }
            row.Add(L(a, 0, false)); row.Add(L(b, 56, true)); row.Add(L(c, 44, true)); row.Add(L(d, 44, true)); row.Add(L(e, 60, true));
            return row;
        }

        // ---------- Yardımcılar (Widget/Row/Line/PlaceholderWidget: Page tabanında) ----------
        private static VisualElement Meter(string label, int pct, string text = null)
        {
            var row = new VisualElement(); row.AddToClassList("meter-row");
            var l = new Label(text != null ? $"{label}  ·  {text}" : $"{label}  {pct}%"); l.AddToClassList("wline"); row.Add(l);
            var m = new VisualElement(); m.AddToClassList("meter");
            var f = new VisualElement(); f.AddToClassList("meter-fill"); f.style.width = Length.Percent(pct);
            f.AddToClassList(pct >= 75 ? "fill-hi" : pct >= 50 ? "fill-mid" : "fill-lo");
            m.Add(f); row.Add(m);
            return row;
        }

        private static string Initials(string name)
        {
            var parts = (name ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return "?";
            return parts.Length == 1 ? parts[0].Substring(0, 1).ToUpperInvariant() : (parts[0].Substring(0, 1) + parts[parts.Length - 1].Substring(0, 1)).ToUpperInvariant();
        }
    }
}
