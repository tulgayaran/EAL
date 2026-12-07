using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using SuperLig.Core.Sim;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// TRANSFERS › Transfer Centre (FM düzeni, tek sütun). Üst şerit tek satır: TRANSFER WINDOW (OPEN / CLOSED, kapanış ya da açılış tarihi ve kaç gün kaldı), SCOUTING CENTRE (dar — yalnız
    /// bağlantı: Scouting sayfasına gider), TRANSFER BUDGET REMAINING ve sağında aynı genişlikte üç kutu (FinanceBoxes): SIGNED IN (onaylanmış, pencereyi bekleyen
    /// gelişlerin toplam maliyeti), SIGNED OUT (onaylanmış, pencereyi bekleyen gidişlerin bonservis geliri), POTENTIAL COST (süren gelişlerin — teklif, pazarlık, onay bekleyen sözleşme — maliyeti). Altında TRANSFER ACTIVITY: All / In / Out (gelen oyuncular — kulübe tekliflerim ve
    /// oyuncuyla görüşmelerim; giden oyuncular — oyuncularıma gelen teklifler ve satışlarım), Hide Inactive Deals ve FILTER (PlayerFilter); tablo mevki gruplarına bölünür (GOALKEEPERS ·
    /// DEFENDERS · MIDFIELDERS · FORWARDS), her grupta süren işler üstte, sonra en yeni. Satırda oyuncu kartının bilgisi (CardCols: mevki haritası, mevkiler, yaş, CA, PA, uyruk, bilgi düzeyi). Bir oyuncu tek satırdır: seçili sekmede (All / In / Out) oyuncunun yalnız son durumu — süren iş varsa
    /// onun en yenisi, yoksa en yeni kapanmış iş; aynı iki kulüp arasında yalnız en yeni teklif ve onun sözleşme görüşmesi sayılır — önceki teklifler, öteki kulüplerin teklifleri, karşı teklifler ve düşen
    /// görüşmeler satır olmaz (teklif panelinin ◀ ▶ geçmişinde, gelen teklifler gelen kutusunda). Üst şeridin parası ve alt şerit bütün işlerden sayılır. Satır: NAME (ad — tıklanınca oyuncu, sağ tık menüsü; yaş ve transfer türü), CLUB (karşı kulüp;
    /// amblem, tıklanınca kulüp), POSITION (mini mevki haritası, FM mevki yazımı, mevkinin adı), STATUS kutusu (kısa durum + COST: bonservis ve yıllık maaş + ›; ipucunda uzun durum
    /// cümlesi) ve süren işimde ✕ (geri çekil: kulübe teklif ya da sözleşme görüşmesi; onaylı). Satıra tıklayınca teklif sayfası (TransferOfferPage) ya da sözleşme sayfası
    /// (ContractOfferPage); katılan oyuncuda ve satışta oyuncunun Contract sekmesi. Altta: Potential Cost of Wages Offered (süren gelişlerin yıllık maaşları) · Potential Total Transfer
    /// Cost (garanti bonservis + imza parası + menajer ücreti; parantezde koşullu ödemelerin hepsiyle).
    /// Clauses sekmesi: kulübün taraf olduğu, süren transfer maddeleri (World.Obligations) — oyuncu, karşı kulüp, madde; yükümlü olduğum sarı, lehime olan yeşil.
    /// Transfer News sekmesi: sezonun imzalanmış transferleri, bütün kulüpler (Sim.TransferNews.Season; kiralıklar yazılmaz) — DATE · PLAYER · POS · AGE · FROM · TO · FEE; serbest oyuncuda "Free";
    /// imzalanmış ama pencere açılışını bekleyen transferde DATE "Joins <gün>" (turuncu). Sütunlu liste, her sütun başlığa tıklanınca sıralanır (varsayılan yeniden eskiye); satıra tıklayınca oyuncu, kulüp adına tıklayınca kulüp.
    /// Kısa liste Scouting sayfasının Shortlist sekmesindedir.
    /// </summary>
    public sealed class TransfersPage : Page
    {
        public override string Id => "transfers";
        public override string Title => "Transfers";
        public override string Icon => "⇄";
        public override IReadOnlyList<string> Tabs => new[] { "Transfer Centre", "Clauses", "Transfer News" };
        private readonly PlayerFilter _filter = new PlayerFilter();   // hareket listesinin FILTER penceresi
        private int _dir;                // 0 All · 1 In · 2 Out
        private bool _hideInactive;      // Hide Inactive Deals

        /// <summary>Hareket satırı: kulübe teklif (TransferBid) ya da oyuncuyla görüşme / satış (TransferDeal).</summary>
        private sealed class Item
        {
            public Player P; public bool Out; public Club Other; public string Kind;
            public string Status, Long, Tone;   // kısa durum · ipucundaki uzun durum · renk: live (süren) · act (yanıt bende) · ok (anlaşıldı) · off (kapandı)
            public long Fee, Wage, OnSigning, Cond;
            public bool Active, Done; public DateTime Date; public int Id;   // Done: onaylanmış alım (imzalandı, pencereyi bekliyor) — POTENTIAL COST'a girmez, SIGNED IN kutusundadır
            public Action Open, Withdraw;
        }

        public override VisualElement Build(string tab)
        {
            var club = MyClub;
            if (tab == "Clauses") return ClausesTab(club);
            if (tab == "Transfer News") return NewsTab();
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1;
            var tw = World.Calendar.TransferWindow(World.Calendar.Today);

            // --- Üst şerit, tek satır: pencere · scouting centre (dar: yalnız bağlantı) · transfer bütçesi · imzalanmış / süren işlerin parası (FinanceBoxes) ---
            var strip = new VisualElement(); strip.AddToClassList("row"); strip.AddToClassList("tc-strip");
            var wBox = StripBox("TRANSFER WINDOW", tw.open ? "OPEN" : "CLOSED",
                tw.open ? (tw.closes.HasValue ? $"closes {tw.closes.Value.ToString("d MMMM yyyy", Ui)} · {Days(tw.closes.Value)}" : "")
                        : (tw.opens.HasValue ? $"opens {tw.opens.Value.ToString("d MMMM yyyy", Ui)} · {Days(tw.opens.Value)}" : "no window scheduled"));
            wBox.Q<Label>(className: "tc-box-value").AddToClassList(tw.open ? "open" : "closed");
            wBox.AddToClassList("tc-window"); wBox.tooltip = wBox.Q<Label>(className: "tc-box-sub").text;   // alt satır sığmazsa "…" ile kesilir, tamamı ipucunda
            wBox.style.borderLeftWidth = 0;   // ilk kutunun sol çizgisi yok (USS'de :first-child yok)
            strip.Add(wBox);
            var sBox = StripBox("SCOUTING CENTRE  ›", "—", ""); sBox.AddToClassList("link"); sBox.AddToClassList("tc-scout"); sBox.tooltip = "Open the Scouting page";
            sBox.RegisterCallback<ClickEvent>(_ => UIShell.Instance.ShowPage("scouting")); strip.Add(sBox);
            var bBox = StripBox("TRANSFER BUDGET REMAINING", club != null ? Money.Format(club.TransferBudget) : "—", ""); bBox.AddToClassList("tc-money"); strip.Add(bBox);
            var all = club == null ? new List<Item>() : Items(club);
            if (club != null) FinanceBoxes(strip, club, all);
            page.Add(strip);

            // --- TRANSFER ACTIVITY: All / In / Out · Hide Inactive Deals · FILTER ---
            var sec = new Label("TRANSFER ACTIVITY"); sec.AddToClassList("tc-section"); page.Add(sec);
            var tools = new VisualElement(); tools.AddToClassList("row"); tools.AddToClassList("tc-tools");
            string[] dirs = { "All", "In", "Out" };
            for (int i = 0; i < dirs.Length; i++)
            {
                int k = i;
                var b = new Button(() => { _dir = k; UIShell.Instance.Rebuild(); }) { text = dirs[i] }; b.AddToClassList("tab"); b.AddToClassList("tc-dir"); b.EnableInClassList("active", _dir == k);
                tools.Add(b);
            }
            tools.Add(Grow());
            var hide = new Toggle { text = "Hide Inactive Deals", value = _hideInactive }; hide.AddToClassList("setup-toggle"); hide.AddToClassList("tc-hide");
            hide.RegisterValueChangedCallback(e => { _hideInactive = e.newValue; UIShell.Instance.Rebuild(); });
            tools.Add(hide);
            tools.Add(_filter.MakeButton(() => UIShell.Instance.Rebuild(), "Filter the deals by player — positions, age, status, knowledge, value, cost, ability"));
            page.Add(tools);

            // Bir oyuncu tek satırdır (karar): sekmede oyuncunun yalnız son durumu — süren iş varsa onun en yenisi, yoksa en yeni kapanmış iş (öteki kulüplerin eski teklifleri satır olmaz)
            var shown = all.Where(x => (_dir == 0 || (_dir == 2) == x.Out) && (!_hideInactive || x.Active) && _filter.Match(x.P))
                           .GroupBy(x => x.P.Id).Select(g => g.OrderByDescending(x => x.Active).ThenByDescending(x => x.Date).ThenByDescending(x => x.Id).First()).ToList();

            var hdr = new VisualElement(); hdr.AddToClassList("row"); hdr.AddToClassList("tc-hdr");
            hdr.Add(Hdr("NAME", "tc-name")); hdr.Add(Hdr("CLUB", "tc-club"));
            foreach (var c in CardCols(new List<Player>()))   // oyuncu kartının sütunları: başlık ve genişlik sütundan
            { var h = Hdr(c.title, "tc-card-h"); h.style.width = c.width.value; if (c.name == "age" || c.name == "ca" || c.name == "pa" || c.name == "kn") h.AddToClassList("center"); hdr.Add(h); }
            var stH = new VisualElement(); stH.AddToClassList("row"); stH.AddToClassList("tc-status"); stH.Add(Hdr("STATUS", "tc-st-label")); stH.Add(Hdr("COST", "tc-st-cost")); hdr.Add(stH);
            hdr.Add(Hdr("", "tc-x"));
            page.Add(hdr);

            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.AddToClassList("tc-list"); scroll.style.flexGrow = 1; scroll.style.minHeight = 0;
            if (shown.Count == 0) { var none = Muted(all.Count == 0 ? "No transfer activity" : "No deals match"); none.AddToClassList("tc-none"); scroll.Add(none); }
            foreach (var g in shown.GroupBy(x => Lineup.NaturalGroup(x.P.Position)).OrderBy(g => (int)g.Key))
            {
                var gl = new Label(GroupName(g.Key)); gl.AddToClassList("tc-group"); scroll.Add(gl);
                foreach (var x in g.OrderByDescending(x => x.Active).ThenByDescending(x => x.Date).ThenByDescending(x => x.Id)) scroll.Add(Row(x));
            }
            page.Add(scroll);

            // --- Alt şerit: süren gelişlerin maaşları ve toplam maliyeti ---
            if (club != null)
            {
                var live = all.Where(x => !x.Out && x.Active && !x.Done).ToList();   // onaylanmış alım (pencereyi bekliyor) süren iş değildir: üstteki SIGNED IN kutusunda
                long wages = live.Sum(x => x.Wage), cost = live.Sum(x => x.Fee + x.OnSigning), max = cost + live.Sum(x => x.Cond);
                var foot = new VisualElement(); foot.AddToClassList("row"); foot.AddToClassList("tc-foot");
                foot.tooltip = "Players you are signing: wages on the table, and fee + signing-on fee + agent fee (in brackets: with every conditional fee paid)";
                foot.Add(Grow());
                foot.Add(FootPart("Potential Cost of Wages Offered:", WageModel.Annual(wages)));
                foot.Add(FootPart("Potential Total Transfer Cost:", $"{Money.Format(cost)} ({Money.Format(max)})"));
                page.Add(foot);
            }
            return page;
        }

        /// <summary>Hareketler: kulübe tekliflerim (anlaşılmış teklif, oyuncunun menajeri gelince görüşme satırına döner), oyuncularıma gelen teklifler, görüşmelerim ve satışlarım.
        /// Bir transferin yalnız son durumu: aynı oyuncu + alıcı + satıcı için en yeni transfer teklifi (kiralıkta en yeni kiralık teklifi); sözleşme görüşmesi teklifi en yeniyse ve aynı oyuncu + kulüpler için
        /// en yeni görüşmeyse görünür — önceki hâller teklif panelinin geçmişinde (TransferOfferPage ◀ ▶).</summary>
        private List<Item> Items(Club club)
        {
            var list = new List<Item>();
            var lastBid = new Dictionary<(int, int, int), int>(); foreach (var b in World.Bids) { var k = (b.PlayerId, b.BuyerClubId, b.SellerClubId); if (!lastBid.TryGetValue(k, out int id) || b.Id > id) lastBid[k] = b.Id; }
            bool LatestBid(TransferBid b) => lastBid.TryGetValue((b.PlayerId, b.BuyerClubId, b.SellerClubId), out int id) && id == b.Id;
            var lastLoan = new Dictionary<(int, int, int), int>(); foreach (var b in World.LoanBids) { var k = (b.PlayerId, b.BuyerClubId, b.SellerClubId); if (!lastLoan.TryGetValue(k, out int id) || b.Id > id) lastLoan[k] = b.Id; }
            var lastDeal = new Dictionary<(int, int, int, bool), int>(); foreach (var d in World.Deals) { var k = (d.PlayerId, d.BuyerClubId, d.SellerClubId ?? -1, d.Sale); if (!lastDeal.TryGetValue(k, out int id) || d.Id > id) lastDeal[k] = d.Id; }
            foreach (var b in World.Bids.Where(b => LatestBid(b) && (b.BuyerClubId == club.Id && (b.Status != BidStatus.Accepted && b.Status != BidStatus.Completed || b.Status == BidStatus.Accepted && b.TalksOn.HasValue) || b.SellerClubId == club.Id)))
            {
                var p = World.GetPlayer(b.PlayerId); if (p == null) continue;
                bool outgoing = b.SellerClubId == club.Id; int bidId = b.Id;
                var terms = b.Status == BidStatus.Countered ? b.Counter : b.Status == BidStatus.Accepted || b.Status == BidStatus.Completed ? b.Agreed : b.Offer;
                var x = new Item { P = p, Out = outgoing, Other = World.GetClub(outgoing ? b.BuyerClubId : b.SellerClubId), Kind = "Transfer", Id = b.Id,
                                   Active = b.Open || b.Status == BidStatus.Accepted, Date = b.ClosedOn ?? b.Opened,
                                   Fee = terms?.Guaranteed ?? 0, Cond = terms?.ConditionalMax ?? 0 };
                if (outgoing)
                {
                    var sale = b.AiBuyer ? World.Deals.LastOrDefault(d => d.Sale && d.BidId == b.Id) : null;   // yapay zekâ alıcı: bonservis anlaşınca satış kurulur — oyuncu sözleşme görüşmesinde → onayım bekleniyor → onayladım (gidiş günü)
                    if (sale != null && sale.CompletesOn.HasValue) x.Date = sale.CompletesOn.Value;
                    (x.Status, x.Tone, x.Long) = b.Status switch
                    {
                        BidStatus.Sent => (b.AiBuyer && b.Final ? "Final Offer" : "Offer Received", "act", $"offer {Short(b.Offer)} — answer required"),
                        BidStatus.Countered => ("Counter Sent", "live", $"you asked {Short(b.Counter)} — awaiting their answer"),
                        BidStatus.Accepted when b.AiBuyer && sale != null && sale.SaleInTalks => ("Fee Agreed", "ok", $"fee agreed {Short(b.Agreed)} — player in contract talks"),
                        BidStatus.Accepted when b.AiBuyer && sale != null && sale.SaleAwaitingConfirm => Session.SaleConfirmDue(sale) ? ("Confirm", "act", "contract agreed — accept, delay or cancel the sale in your inbox")
                                                                                                                                 : ("Contract Agreed", "live", "contract agreed — awaiting your confirmation"),
                        BidStatus.Accepted when b.AiBuyer => ("Sold", "ok", $"sold · {Short(b.Agreed)} · leaves {sale?.CompletesOn?.ToString("d MMMM", Ui)}"),
                        BidStatus.Accepted => ("Fee Agreed", "ok", $"fee agreed {Short(b.Agreed)} — player in contract talks"),
                        BidStatus.Completed => ("Sold", "ok", $"sold · {Short(b.Agreed)}"),
                        BidStatus.Rejected when sale != null && sale.CalledOff => ("Cancelled", "off", "you called the sale off"),
                        BidStatus.Rejected => ("Rejected", "off", "you rejected the offer"),
                        BidStatus.Blocked => ("Board Blocked", "off", "blocked by their board"),
                        BidStatus.Refused when sale != null => ("No Contract", "off", "he could not agree a contract with them"),
                        BidStatus.Refused => ("Player Refused", "off", "he does not want to join them"),
                        BidStatus.Withdrawn => ("Withdrawn", "off", "offer withdrawn"),
                        _ => ("Expired", "off", "offer off the table"),
                    };
                    x.Open = () => UIShell.Instance.Open(new TransferOfferPage(p, bidId));
                }
                else
                {
                    (x.Status, x.Tone, x.Long) = b.Status switch
                    {
                        BidStatus.Sent => ("Offer Sent", "live", $"offer {Short(b.Offer)} — awaiting reply"),
                        BidStatus.Countered => (b.Final ? "Final Offer" : "Counter-Offer", "act", $"they ask {Short(b.Counter)} — your answer"),
                        BidStatus.Accepted => ("Fee Agreed", "ok", $"fee agreed {Short(b.Agreed)} — his agent comes to talk"),
                        BidStatus.Rejected => ("Rejected", "off", "offer rejected"),
                        BidStatus.Blocked => ("Board Blocked", "off", "blocked by your board"),
                        BidStatus.Refused => ("Player Refused", "off", "he does not want to join you"),
                        BidStatus.Withdrawn => ("Withdrawn", "off", "offer withdrawn"),
                        _ => ("Expired", "off", "offer off the table"),
                    };
                    x.Open = () => UIShell.Instance.Open(new TransferOfferPage(p, 0));
                    if (b.Open) x.Withdraw = () => Confirm($"Withdraw your offer for {p.Name}?", new TransferBidWithdrawCommand { BidId = bidId });
                }
                list.Add(x);
            }
            // Kiralık teklifleri ve kiralıklar (tasarım §9 "Kiralık"): tür "Loan"; COST sütununda oynadığı ayın ücreti (aylık)
            foreach (var b in World.LoanBids.Where(b => (b.BuyerClubId == club.Id || b.SellerClubId == club.Id) && lastLoan.TryGetValue((b.PlayerId, b.BuyerClubId, b.SellerClubId), out int lid) && lid == b.Id))
            {
                var p = World.GetPlayer(b.PlayerId); if (p == null) continue;
                bool outgoing = b.SellerClubId == club.Id; int bidId = b.Id;
                var terms = b.Status == BidStatus.Countered ? b.Counter : b.Status == BidStatus.Accepted || b.Status == BidStatus.Completed ? b.Agreed : b.Offer;
                var loan = World.Loans.LastOrDefault(l => l.BidId == b.Id);
                var other = World.GetClub(outgoing ? b.BuyerClubId : b.SellerClubId);
                var x = new Item { P = p, Out = outgoing, Other = other, Kind = "Loan", Id = b.Id, Active = b.Open || loan != null && loan.Live, Date = loan != null ? loan.Starts : b.ClosedOn ?? b.Opened, Fee = terms?.PlayingFee ?? 0 };
                string what = terms == null ? "" : LoanAi.Describe(terms);
                if (loan != null && (b.Status == BidStatus.Accepted || b.Status == BidStatus.Completed))
                    (x.Status, x.Tone, x.Long) = loan.Status switch
                    {
                        LoanStatus.Arranged => ("Loan Agreed", "ok", $"{(outgoing ? "joins " + other?.DisplayName : "arrives")} on {loan.Starts.ToString("d MMMM", Ui)} · until {loan.Ends.ToString("d MMMM yyyy", Ui)}"),
                        LoanStatus.Active => ("On Loan", "ok", $"{(outgoing ? "at " : "from ") + other?.DisplayName} until {loan.Ends.ToString("d MMMM yyyy", Ui)} · {what}"),
                        LoanStatus.Ended => ("Loan Ended", "off", $"ended {loan.Ends.ToString("d MMMM yyyy", Ui)} · {loan.TotalApps} appearance{(loan.TotalApps == 1 ? "" : "s")}"),
                        _ => ("Loan Off", "off", "the loan fell through"),
                    };
                else if (outgoing)
                    (x.Status, x.Tone, x.Long) = b.Status switch
                    {
                        BidStatus.Sent => (b.AiBuyer && b.Final ? "Final Loan Offer" : "Loan Offer Received", "act", $"{what} — answer required"),
                        BidStatus.Countered => ("Counter Sent", "live", $"you asked {what} — awaiting their answer"),
                        BidStatus.Rejected => ("Rejected", "off", "you rejected the loan offer"),
                        BidStatus.Withdrawn => ("Withdrawn", "off", "loan offer withdrawn"),
                        _ => ("Expired", "off", "loan offer off the table"),
                    };
                else
                    (x.Status, x.Tone, x.Long) = b.Status switch
                    {
                        BidStatus.Sent => ("Loan Offer Sent", "live", $"{what} — awaiting reply"),
                        BidStatus.Countered => (b.Final ? "Final Offer" : "Counter-Offer", "act", $"they ask {what} — your answer"),
                        BidStatus.Rejected => ("Rejected", "off", "loan offer rejected"),
                        BidStatus.Withdrawn => ("Withdrawn", "off", "loan offer withdrawn"),
                        _ => ("Expired", "off", "loan offer off the table"),
                    };
                x.Open = () => UIShell.Instance.Open(new TransferOfferPage(p, 0, true, bidId));
                if (!outgoing && b.Open) x.Withdraw = () => Confirm($"Withdraw your loan offer for {p.Name}?", new LoanBidWithdrawCommand { BidId = bidId });
                list.Add(x);
            }
            foreach (var d in World.Deals.Where(d => d.Seat == Boot.LocalSeat && !d.Renewal))   // sözleşme yenileme transfer değildir
            {
                var p = World.GetPlayer(d.PlayerId); if (p == null) continue;
                var n = d.Talks;
                var x = new Item { P = p, Out = d.Sale, Id = d.Id, Active = d.Active, Done = !d.Sale && d.Status == DealStatus.Agreed && d.Confirmed, Date = d.CompletesOn ?? d.AgreedOn ?? d.Opened };
                if (d.Sale && d.BidId != 0) continue;   // teklifle anlaşılan satış: teklifin satırı gösterir
                if (lastDeal.TryGetValue((d.PlayerId, d.BuyerClubId, d.SellerClubId ?? -1, d.Sale), out int did) && did != d.Id) continue;   // aynı transferin daha yeni görüşmesi var
                if (d.BidId != 0 && Session.GetBid(d.BidId) is TransferBid db && !LatestBid(db)) continue;   // görüşme düştü, kulübe yeniden teklif yapıldı: son durum yeni teklifin satırı
                if (d.Sale)
                {
                    x.Other = World.GetClub(d.BuyerClubId); x.Kind = "Transfer"; x.Fee = d.Fee;
                    (x.Status, x.Tone, x.Long) = d.Status switch
                    {
                        DealStatus.Talks => ("Offer Received", "act", $"offer {Money.Format(d.Fee)} — answer in your inbox"),
                        DealStatus.Agreed => ("Sold", "ok", $"sold for {Money.Format(d.Fee)} · leaves {d.CompletesOn?.ToString("d MMMM", Ui)}"),
                        DealStatus.Completed => ("Sold", "ok", $"sold {d.CompletesOn?.ToString("d MMMM", Ui)} · {Money.Format(d.Fee)} received"),
                        _ => ("Turned Down", "off", "offer turned down"),
                    };
                    x.Open = () => UIShell.Instance.Open(new PlayerPage(p), "Contract");
                    list.Add(x); continue;
                }
                bool free = !d.SellerClubId.HasValue;
                x.Other = free ? null : World.GetClub(d.SellerClubId.Value); x.Kind = free ? "Free Transfer" : "Transfer";
                var bid = d.BidId != 0 ? Session.GetBid(d.BidId) : null;
                x.Fee = bid?.Agreed?.Guaranteed ?? d.Fee; x.Cond = bid?.Agreed?.ConditionalMax ?? 0;
                var terms = d.Status == DealStatus.Agreed || d.Status == DealStatus.Completed ? d.Agreed : d.Offer ?? d.Counter;   // görüşmede son teklifim, teklif yoksa menajerin isteği
                x.Wage = d.Status == DealStatus.Agreed || d.Status == DealStatus.Completed ? d.Wage : terms?.Wage ?? 0;
                x.OnSigning = terms?.OnSigning ?? 0;
                (x.Status, x.Tone, x.Long) = d.Status switch
                {
                    DealStatus.Talks => ("Contract", n != null && n.Round > 0 && d.Counter != null ? "act" : "live",
                                         n == null || n.Round == 0 ? $"contract talks · agent wants {ContractAi.Describe(d.Counter, false)}"
                                                                   : $"contract talks · round {n.Round} · " + (d.Counter != null ? $"agent asks {ContractAi.Describe(d.Counter, false)}" : "offer rejected")),
                    DealStatus.Agreed when !d.Confirmed => Session.ConfirmDue(d) ? ("Confirm", "act", "contract agreed — accept, delay or cancel the transfer in your inbox")
                                                         : Session.Deciding(d) ? ("Deciding", "live", $"contract agreed — he decides on {d.ConfirmOn?.ToString("d MMMM", Ui)} · {string.Join(", ", Session.ChoiceRivals(d).Select(c => c.DisplayName))} also want him")
                                                                                 : ("Contract Agreed", "live", "contract agreed — awaiting your confirmation"),
                    DealStatus.Agreed => ("Agreed", "ok", $"agreed {Money.Format(d.Fee)} + {Money.Format(d.Wage)} p/a · {d.Years} yrs · joins {d.CompletesOn?.ToString("d MMMM", Ui)}"),
                    DealStatus.Completed => ("Joined", "ok", $"joined {d.CompletesOn?.ToString("d MMMM", Ui)} · {Money.Format(d.Fee)} + {Money.Format(d.Wage)} p/a · {d.Years} yrs"),
                    DealStatus.Failed => ("Talks Over", "off", "talks over — agent walked away"),
                    _ => d.CalledOff ? ("Cancelled", "off", "you called the transfer off") : n != null && n.Status == NegotiationStatus.Dropped ? ("Withdrawn", "off", "withdrawn") : ("Signed Elsewhere", "off", "agreed terms with another club"),
                };
                bool mine = p.ClubId != MyClub?.Id;   // katılmadıysa sözleşme sayfası, katıldıysa oyuncunun Contract sekmesi
                x.Open = () => { if (mine) UIShell.Instance.Open(new ContractOfferPage(p)); else UIShell.Instance.Open(new PlayerPage(p), "Contract"); };
                if (d.Status == DealStatus.Talks && n != null && n.Status == NegotiationStatus.Open)
                    x.Withdraw = () => Confirm($"Walk away from the contract talks with {p.Name}?", new TransferWithdrawCommand { PlayerId = p.Id });
                list.Add(x);
            }
            return list;
        }

        /// <summary>Hareket satırı: NAME · CLUB · POSITION · STATUS kutusu · ✕.</summary>
        private VisualElement Row(Item x)
        {
            var p = x.P;
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("tc-row");
            if (!x.Active) row.AddToClassList("closed");
            row.RegisterCallback<ClickEvent>(_ => x.Open?.Invoke()); PlayerMenu.AttachArea(row, p);   // satırın her yerinde sağ tık

            var nc = new VisualElement(); nc.AddToClassList("tc-name");
            var nm = new Label(p.Name); nm.AddToClassList("tc-pname"); nm.RegisterCallback<ClickEvent>(e => { e.StopPropagation(); OpenPlayer(p); }); PlayerMenu.Attach(nm, p); nc.Add(nm);
            var sub = new Label($"{x.Kind} · {PositionFormat.LongName(p.Position)}"); sub.AddToClassList("tc-sub"); nc.Add(sub);   // yaş AGE sütununda
            row.Add(nc);

            var cc = new VisualElement(); cc.AddToClassList("row"); cc.AddToClassList("tc-club");
            if (x.Other != null)
            {
                var bd = ClubLogos.Badge(x.Other, 22); bd.style.flexShrink = 0; bd.style.marginRight = 8; cc.Add(bd);
                var cn = new Label(x.Other.DisplayName); cn.AddToClassList("tc-cname"); var oc = x.Other; cn.RegisterCallback<ClickEvent>(e => { e.StopPropagation(); UIShell.Instance.OpenClub(oc); }); cc.Add(cn);
            }
            else { var fa = new Label("Free agent"); fa.AddToClassList("tc-sub"); cc.Add(fa); }
            row.Add(cc);

            // oyuncu kartının bilgisi (gelen kutusundaki oyuncu şeridiyle aynı hücreler): mevki haritası · mevkiler · yaş · CA · PA · uyruk · bilgi düzeyi
            var one = new List<Player> { p };
            foreach (var c in CardCols(one))
            {
                var cell = c.makeCell(); c.bindCell(cell, 0);
                var box = new VisualElement(); box.AddToClassList("tc-card-cell"); box.style.width = c.width.value; box.Add(cell);
                row.Add(box);
            }

            var st = new VisualElement(); st.AddToClassList("row"); st.AddToClassList("tc-status"); st.AddToClassList("tc-st"); st.tooltip = x.Long;
            var sl = new Label(x.Status); sl.AddToClassList("tc-st-label"); sl.AddToClassList(x.Tone); st.Add(sl);
            var cost = new VisualElement(); cost.AddToClassList("tc-st-cost");
            var fl = new Label(x.Fee > 0 ? Money.Format(x.Fee) : x.Kind == "Free Transfer" ? "Free" : "—"); fl.AddToClassList("tc-fee"); cost.Add(fl);
            if (x.Wage > 0) { var wl = new Label(WageModel.Annual(x.Wage)); wl.AddToClassList("tc-sub"); cost.Add(wl); }
            st.Add(cost);
            var ar = new Label("›"); ar.AddToClassList("tc-arrow"); st.Add(ar);
            row.Add(st);

            var xc = new VisualElement(); xc.AddToClassList("tc-x");
            if (x.Withdraw != null)
            {
                var wb = new Button { text = "✕", tooltip = "Withdraw" }; wb.AddToClassList("tc-x-btn");
                wb.RegisterCallback<ClickEvent>(e => { e.StopPropagation(); x.Withdraw(); });
                xc.Add(wb);
            }
            row.Add(xc);
            return row;
        }

        /// <summary>Geri çekilme onayı; Yes → komut, sonuç bildirimde.</summary>
        private void Confirm(string question, Command cmd)
        {
            UIShell.Instance.Confirm("Withdraw", question, null, () =>
            {
                var r = Boot.Send(cmd);
                UIShell.Instance.Toast(r.Message);
                if (r.Ok) { UIShell.Instance.Rebuild(); UIShell.Instance.RefreshTopbarPublic(); }
            });
        }

        private static string GroupName(PositionGroup g) => g switch
        {
            PositionGroup.Goalkeeper => "GOALKEEPERS", PositionGroup.Defender => "DEFENDERS", PositionGroup.Midfielder => "MIDFIELDERS", _ => "FORWARDS"
        };

        /// <summary>Üst şeritte bütçenin sağında, onunla aynı genişlikte üç kutu: SIGNED IN — onaylanmış, pencere açılışında katılacak gelişler (garanti bonservis + imza parası + menajer ücreti — tutar
        /// bütçeden ayrılmıştır —; altında oyuncu sayısı ve yıllık maaşları, koşullu ödemeler varsa hepsiyle toplam) · SIGNED OUT — onaylanmış, pencere açılışında gidecek oyuncularım (yapay zekâ
        /// ya da insan alıcıyla; garanti bonservis geliri, altında oyuncu sayısı ve düşecek yıllık maaş) · POTENTIAL COST — süren gelişler (teklif, kulüple anlaşma, sözleşme görüşmesi, onay
        /// bekleyen sözleşme; alttaki şeridin toplamı: bonservis + imza parası + menajer ücreti, altında koşullu ödemelerle toplam ve yıllık maaşlar). Pencere açıkken onaylanan iş o gün tamamlanır.</summary>
        private void FinanceBoxes(VisualElement row, Club club, List<Item> all)
        {
            string N(int n) => n == 1 ? "1 player" : $"{n} players";
            // gelişler: kulübümün onaylanmış, tamamlanmamış alımları (serbest oyuncu dâhil)
            var ins = World.Deals.Where(d => !d.Sale && d.BuyerClubId == club.Id && d.Status == DealStatus.Agreed && d.Confirmed).ToList();
            long inCost = ins.Sum(d => Session.ConfirmCost(d)), inWage = ins.Sum(d => d.Wage), inCond = ins.Sum(d => d.BidId != 0 ? Session.GetBid(d.BidId)?.Agreed?.ConditionalMax ?? 0 : 0);
            // gidişler: oyuncumun onaylanmış, tamamlanmamış satışı — yapay zekâ alıcı (Sale) ya da insan alıcının onaylanmış alımı
            var outs = World.Deals.Where(d => d.SellerClubId == club.Id && d.Status == DealStatus.Agreed && d.Confirmed).ToList();
            long outFee = outs.Sum(d => d.BidId != 0 && Session.GetBid(d.BidId)?.Agreed is BidTerms t ? t.Guaranteed : d.Fee), outWage = outs.Sum(d => World.GetPlayer(d.PlayerId)?.Wage ?? 0);
            // süren gelişler (alttaki şerit)
            var live = all.Where(x => !x.Out && x.Active && !x.Done).ToList();
            long pCost = live.Sum(x => x.Fee + x.OnSigning), pMax = pCost + live.Sum(x => x.Cond), pWage = live.Sum(x => x.Wage);

            var bIn = StripBox("SIGNED IN", ins.Count == 0 ? "—" : Money.Format(inCost), ins.Count == 0 ? "" : $"{N(ins.Count)} · {WageModel.Annual(inWage)}");
            bIn.AddToClassList("tc-money"); if (ins.Count > 0) bIn.Q<Label>(className: "tc-box-value").AddToClassList("spend");
            bIn.tooltip = "Confirmed signings waiting for the transfer window: fee, signing-on and agent fees (already taken from the budget), their wages"
                        + (inCond > 0 ? $" — up to {Money.Format(inCost + inCond)} with every conditional fee paid" : "")
                        + (ins.Count > 0 ? "\n" + string.Join("\n", ins.Select(d => $"{World.GetPlayer(d.PlayerId)?.Name} — {Money.Format(Session.ConfirmCost(d))}")) : "");
            row.Add(bIn);
            var bOut = StripBox("SIGNED OUT", outs.Count == 0 ? "—" : Money.Format(outFee), outs.Count == 0 ? "" : $"{N(outs.Count)} · −{WageModel.Annual(outWage)}");
            bOut.AddToClassList("tc-money"); if (outs.Count > 0) bOut.Q<Label>(className: "tc-box-value").AddToClassList("earn");
            bOut.tooltip = "Confirmed sales waiting for the transfer window: the fee you receive and the wages you save"
                         + (outs.Count > 0 ? "\n" + string.Join("\n", outs.Select(d => $"{World.GetPlayer(d.PlayerId)?.Name} → {World.GetClub(d.BuyerClubId)?.DisplayName}")) : "");
            row.Add(bOut);
            var bPot = StripBox("POTENTIAL COST", live.Count == 0 ? "—" : Money.Format(pCost), live.Count == 0 ? "" : $"{(pMax > pCost ? $"up to {Money.Format(pMax)} · " : "")}{WageModel.Annual(pWage)}");
            bPot.AddToClassList("tc-money");
            bPot.tooltip = "Signings in progress (offers, talks, contracts awaiting your confirmation): fee, signing-on and agent fees; with every conditional fee paid; their wages";
            row.Add(bPot);
        }

        private static VisualElement StripBox(string title, string value, string sub)
        {
            var b = new VisualElement(); b.AddToClassList("tc-box");
            var t = new Label(title); t.AddToClassList("tc-box-title"); b.Add(t);
            var v = new Label(value); v.AddToClassList("tc-box-value"); b.Add(v);
            var s = new Label(sub); s.AddToClassList("tc-box-sub"); b.Add(s);
            return b;
        }

        private static Label Hdr(string text, string cls) { var l = new Label(text); l.AddToClassList("tc-h"); l.AddToClassList(cls); return l; }

        /// <summary>Hareket satırında oyuncu kartının sütunları — gelen kutusundaki oyuncu şeridinin (InboxPage.PlayerStrip) kurucuları (PlayerCols), değer ve kulüp sütunu olmadan:
        /// mevki haritası · POSITION (FM yazımı) · AGE · CA · PA (başkasının oyuncusunda bilgiye göre aralık) · NAT (bayrak + ülke) · INFO (bilgi düzeyi rozeti — FULL, SCOUTED…).</summary>
        private static List<Column> CardCols(List<Player> rows) => new List<Column>
        {
            PlayerCols.PosMapCol(rows),
            SquadPage.TextCol(rows, "pos", "POSITION", 120, x => PositionFormat.Fm(x.Position, x.AltPositions)),
            SquadPage.TextCol(rows, "age", "AGE", 44, x => x.Age.ToString(), center: true),
            PlayerCols.Ca(rows),
            PlayerCols.Pa(rows),
            PlayerCols.Nat(rows, 130),
            PlayerCols.Info(rows),
        };
        private static VisualElement Grow() { var s = new VisualElement(); s.AddToClassList("grow"); return s; }

        private static VisualElement FootPart(string label, string value)
        {
            var r = new VisualElement(); r.AddToClassList("row"); r.AddToClassList("tc-foot-part");
            var l = new Label(label); l.AddToClassList("tc-foot-label"); r.Add(l);
            var v = new Label(value); v.AddToClassList("tc-foot-value"); r.Add(v);
            return r;
        }

        private static Label Cell(string text, string cls) { var l = new Label(text); l.AddToClassList("auc-cell"); l.AddToClassList(cls); return l; }

        /// <summary>Şartların kısa yazımı (hareket satırı): peşin bonservis + ek kalem sayısı.</summary>
        private static string Short(BidTerms t) => t == null ? "—" : Money.Format(t.Fee) + (t.Items.Count > 0 ? $" + {t.Items.Count} extra{(t.Items.Count == 1 ? "" : "s")}" : "");

        /// <summary>CLAUSES sekmesi: kulübün taraf olduğu, süren transfer maddeleri (taksit, koşullu ödeme, satış payı, geri alma hakkı, maaş katkısı) — oyuncu, karşı kulüp, madde.</summary>
        private VisualElement ClausesTab(Club club)
        {
            var page = new VisualElement(); page.AddToClassList("page");
            var panel = Panel("TRANSFER CLAUSES", out var body); panel.style.flexGrow = 1; panel.style.marginRight = 0;
            var obs = club == null ? new List<TransferObligation>() : World.Obligations.Where(o => !o.Done && (o.PayerClubId == club.Id || o.PayeeClubId == club.Id)).OrderBy(o => o.PlayerId).ThenBy(o => o.Id).ToList();
            if (obs.Count == 0) body.Add(Muted("No active clauses"));
            else
            {
                var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.style.flexGrow = 1; scroll.style.minHeight = 0;
                var hdr = new VisualElement(); hdr.AddToClassList("row"); hdr.AddToClassList("auc-row"); hdr.AddToClassList("auc-hdr");
                hdr.Add(Cell("PLAYER", "auc-name")); hdr.Add(Cell("POS", "auc-pos")); hdr.Add(Cell("WITH", "auc-club")); hdr.Add(Cell("CLAUSE", "auc-act"));
                scroll.Add(hdr);
                foreach (var o in obs)
                {
                    var p = World.GetPlayer(o.PlayerId); if (p == null) continue;
                    bool pay = o.PayerClubId == club.Id;
                    var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("auc-row");
                    row.RegisterCallback<ClickEvent>(_ => UIShell.Instance.Open(new PlayerPage(p), "Contract")); PlayerMenu.AttachArea(row, p);
                    var nm = Cell(p.Name, "auc-name"); nm.AddToClassList("link"); PlayerMenu.Attach(nm, p); row.Add(nm);
                    var pos = Cell(p.Position.ToString(), "auc-pos"); pos.AddToClassList(PosClass(p.Position)); row.Add(pos);
                    row.Add(Cell(World.GetClub(pay ? o.PayeeClubId : o.PayerClubId)?.DisplayName ?? "—", "auc-club"));
                    var cl = Cell(ClubNames.Shorten(World, TransferAi.Describe(World, o, club)), "auc-act");
                    cl.style.color = pay ? AttrMid : AttrHigh;   // yükümlü olduğum madde sarı, lehime olan yeşil
                    row.Add(cl);
                    scroll.Add(row);
                }
                body.Add(scroll);
            }
            page.Add(panel);
            return page;
        }

        /// <summary>Transfer News sıralaması (başlığa tıklanınca; sekme yeniden çizilince korunur). Varsayılan: tarih, yeniden eskiye.</summary>
        private sealed class NewsSort { public string Column = "date"; public bool Descending = true; }
        private readonly NewsSort _newsSort = new NewsSort();

        /// <summary>Transfer News: sezonun imzalanmış transferleri (Sim.TransferNews.Season — bütün kulüpler; tamamlananlar ve onaylanıp pencere açılışını bekleyenler). **Kiralıklar yazılmaz** (karar:
        /// yalnız transferler). Öteki listeler gibi sütunlu liste (MultiColumnListView), **her sütun başlığa tıklanınca sıralanır** (ilk tık azalan, ikinci artan; eşitlikte tarih yeniden eskiye):
        /// DATE (katılım günü; bekleyende "Joins <gün>", turuncu) · PLAYER (tıklanır → oyuncu sayfası) · POS · AGE · FROM · TO (amblem ve ad, tıklanınca kulüp; serbest oyuncuda "Free agent") ·
        /// FEE (garanti bonservis; serbestte "Free"; takasın bonservissiz satırında "Exchange" — TransferNewsItem.Exchange). Satıra tıklayınca oyuncu sayfası; satırın her yerinde sağ tık oyuncu menüsü.</summary>
        private VisualElement NewsTab()
        {
            var page = new VisualElement(); page.AddToClassList("page");
            var panel = Panel("TRANSFER NEWS", out var body); panel.style.flexGrow = 1; panel.style.marginRight = 0;
            var rows = TransferNews.Season(World).Where(x => !x.Loan).ToList();   // kiralıklar haberde yok
            if (rows.Count == 0) { body.Add(Muted("No transfers this season")); page.Add(panel); return page; }
            var keys = new Dictionary<string, Func<TransferNewsItem, IComparable>>
            {
                ["date"] = x => x.Date, ["name"] = x => x.Player.Name, ["pos"] = x => (int)x.Player.Position, ["age"] = x => x.Player.Age,
                ["from"] = x => x.From?.DisplayName ?? "", ["to"] = x => x.To?.DisplayName ?? "", ["fee"] = x => x.Fee,
            };
            var cols = new Columns();
            Column Text(string name, string title, float w, Func<TransferNewsItem, string> text, Action<Label, TransferNewsItem> style = null, bool center = false)
            {
                var c = new Column { name = name, title = title, width = w, resizable = true };
                if (center) SquadPage.CenterHeader(c); else SquadPage.LeftHeader(c);
                c.makeCell = () =>
                {
                    var l = new Label(); l.AddToClassList("cell"); if (center) l.AddToClassList("num");
                    l.RegisterCallback<ClickEvent>(_ => { if (l.userData is Player pp) OpenPlayer(pp); });   // satıra tıklayınca oyuncu sayfası (kulüp hücresi hariç)
                    return l;
                };
                c.bindCell = (e, i) => { var l = (Label)e; l.text = text(rows[i]); l.userData = rows[i].Player; style?.Invoke(l, rows[i]); };
                return c;
            }
            Column ClubCol(string name, string title, Func<TransferNewsItem, Club> club)
            {
                var c = new Column { name = name, title = title, width = 240, minWidth = 140, resizable = true, stretchable = true }; SquadPage.LeftHeader(c);
                c.makeCell = () =>
                {
                    var w = new VisualElement(); w.AddToClassList("row"); w.AddToClassList("tn-club");
                    var bd = new VisualElement(); bd.AddToClassList("tn-badge"); w.Add(bd);
                    var l = new Label(); l.AddToClassList("cell"); l.AddToClassList("tn-cname"); w.Add(l);
                    w.RegisterCallback<ClickEvent>(_ => { if (l.userData is Club cc) UIShell.Instance.OpenClub(cc); });   // kulüp hücresi: kulüp sayfası
                    return w;
                };
                c.bindCell = (e, i) =>
                {
                    var cl = club(rows[i]); var bd = e[0]; var l = (Label)e[1];
                    bd.Clear(); if (cl != null) { var b = ClubLogos.Badge(cl, 18); b.style.flexShrink = 0; bd.Add(b); }
                    l.text = cl != null ? cl.DisplayName : "Free agent"; l.userData = cl; l.EnableInClassList("tn-free", cl == null);
                };
                return c;
            }
            cols.Add(Text("date", "DATE", 150, x => x.Pending ? "Joins " + x.Date.ToString("d MMMM", Ui) : x.Date.ToString("d MMMM", Ui), (l, x) => { l.EnableInClassList("pending", x.Pending); l.EnableInClassList("tn-date-cell", true); }));
            {
                var c = new Column { name = "name", title = "PLAYER", width = 230, resizable = true }; SquadPage.LeftHeader(c);
                c.makeCell = () =>
                {
                    var l = new Label(); l.AddToClassList("cell"); l.AddToClassList("link"); l.AddToClassList("tn-pname");
                    l.RegisterCallback<ClickEvent>(_ => { if (l.userData is Player pp) OpenPlayer(pp); });
                    PlayerMenu.AttachCell(l);
                    return l;
                };
                c.bindCell = (e, i) => { var l = (Label)e; l.text = rows[i].Player.Name; l.userData = rows[i].Player; };
                cols.Add(c);
            }
            cols.Add(Text("pos", "POS", 54, x => x.Player.Position.ToString(), (l, x) => { foreach (var g in new[] { "gk", "def", "mid", "fwd" }) l.RemoveFromClassList(g); l.AddToClassList(PosClass(x.Player.Position)); l.AddToClassList("tn-pos"); }, true));
            cols.Add(Text("age", "AGE", 50, x => x.Player.Age.ToString(), (l, x) => l.AddToClassList("dim"), true));
            cols.Add(ClubCol("from", "FROM", x => x.From));
            cols.Add(ClubCol("to", "TO", x => x.To));
            cols.Add(Text("fee", "FEE", 120, x => x.Fee > 0 ? Money.Format(x.Fee) : x.Exchange ? "Exchange" : "Free", (l, x) => l.AddToClassList("tn-fee-cell"), true));   // takasla giden oyuncu: bonservis yok, "Exchange"

            void Apply()
            {
                IOrderedEnumerable<TransferNewsItem> o = _newsSort.Column != null && keys.TryGetValue(_newsSort.Column, out var k)
                    ? (_newsSort.Descending ? rows.OrderByDescending(k) : rows.OrderBy(k)).ThenByDescending(x => x.Date)
                    : rows.OrderByDescending(x => x.Date);
                var sorted = o.ThenByDescending(x => x.Id).ToList(); rows.Clear(); rows.AddRange(sorted);
            }
            Apply();
            var lv = new MultiColumnListView(cols)
            {
                itemsSource = rows, fixedItemHeight = 30, showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly,
                selectionType = SelectionType.None, sortingMode = ColumnSortingMode.Custom,   // seçim yok: hücreye tıklayınca oyuncu (kulüp hücresinde kulüp)
            };
            lv.style.flexGrow = 1;
            SquadPage.FixHeader(lv);
            foreach (var col in lv.columns) col.sortable = keys.ContainsKey(col.name);
            if (_newsSort.Column != null) lv.sortColumnDescriptions.Add(new SortColumnDescription(_newsSort.Column, _newsSort.Descending ? SortDirection.Descending : SortDirection.Ascending));
            lv.columnSortingChanged += () =>
            {
                var d = lv.sortedColumns.FirstOrDefault();
                if (d == null || !keys.ContainsKey(d.columnName)) { _newsSort.Column = "date"; _newsSort.Descending = true; }
                else { _newsSort.Column = d.columnName; _newsSort.Descending = d.direction == SortDirection.Descending; }
                Apply(); lv.RefreshItems();
            };
            PlayerMenu.AttachList(lv, o => (o as TransferNewsItem)?.Player);   // satırın her yerinde sağ tık: oyuncu menüsü
            body.Add(lv);
            page.Add(panel);
            return page;
        }

        private string Days(DateTime d)
        {
            int n = (d.Date - World.Calendar.Today.Date).Days;
            return n <= 0 ? "today" : n == 1 ? "tomorrow" : $"in {n} days";
        }
    }
}
