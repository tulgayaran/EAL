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
    /// TRANSFERS › Transfer Centre (FM düzeni, tek sütun). Üst şerit üç kutu: TRANSFER WINDOW (OPEN / CLOSED, kapanış ya da açılış tarihi ve kaç gün kaldı), SCOUTING CENTRE (Scouting
    /// sayfasına gider; öneriler sonraki etapla gelir — şimdilik boş), TRANSFER BUDGET REMAINING. Altında TRANSFER ACTIVITY: All / In / Out (gelen oyuncular — kulübe tekliflerim ve
    /// oyuncuyla görüşmelerim; giden oyuncular — oyuncularıma gelen teklifler ve satışlarım), Hide Inactive Deals ve FILTER (PlayerFilter); tablo mevki gruplarına bölünür (GOALKEEPERS ·
    /// DEFENDERS · MIDFIELDERS · FORWARDS), her grupta süren işler üstte, sonra en yeni. Satır: NAME (ad — tıklanınca oyuncu, sağ tık menüsü; yaş ve transfer türü), CLUB (karşı kulüp;
    /// amblem, tıklanınca kulüp), POSITION (mini mevki haritası, FM mevki yazımı, mevkinin adı), STATUS kutusu (kısa durum + COST: bonservis ve yıllık maaş + ›; ipucunda uzun durum
    /// cümlesi) ve süren işimde ✕ (geri çekil: kulübe teklif ya da sözleşme görüşmesi; onaylı). Satıra tıklayınca teklif sayfası (TransferOfferPage) ya da sözleşme sayfası
    /// (ContractOfferPage); katılan oyuncuda ve satışta oyuncunun Contract sekmesi. Altta: Potential Cost of Wages Offered (süren gelişlerin yıllık maaşları) · Potential Total Transfer
    /// Cost (garanti bonservis + imza parası + menajer ücreti; parantezde koşullu ödemelerin hepsiyle).
    /// Clauses sekmesi: kulübün taraf olduğu, süren transfer maddeleri (World.Obligations) — oyuncu, karşı kulüp, madde; yükümlü olduğum sarı, lehime olan yeşil.
    /// Kısa liste Scouting sayfasının Shortlist sekmesindedir.
    /// </summary>
    public sealed class TransfersPage : Page
    {
        public override string Id => "transfers";
        public override string Title => "Transfers";
        public override string Icon => "⇄";
        public override IReadOnlyList<string> Tabs => new[] { "Transfer Centre", "Clauses" };
        private readonly PlayerFilter _filter = new PlayerFilter();   // hareket listesinin FILTER penceresi
        private int _dir;                // 0 All · 1 In · 2 Out
        private bool _hideInactive;      // Hide Inactive Deals

        /// <summary>Hareket satırı: kulübe teklif (TransferBid) ya da oyuncuyla görüşme / satış (TransferDeal).</summary>
        private sealed class Item
        {
            public Player P; public bool Out; public Club Other; public string Kind;
            public string Status, Long, Tone;   // kısa durum · ipucundaki uzun durum · renk: live (süren) · act (yanıt bende) · ok (anlaşıldı) · off (kapandı)
            public long Fee, Wage, OnSigning, Cond;
            public bool Active; public DateTime Date; public int Id;
            public Action Open, Withdraw;
        }

        public override VisualElement Build(string tab)
        {
            var club = MyClub;
            if (tab == "Clauses") return ClausesTab(club);
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1;
            var tw = World.Calendar.TransferWindow(World.Calendar.Today);

            // --- Üst şerit: pencere · scouting centre · transfer bütçesi ---
            var strip = new VisualElement(); strip.AddToClassList("row"); strip.AddToClassList("tc-strip");
            var wBox = StripBox("TRANSFER WINDOW", tw.open ? "OPEN" : "CLOSED",
                tw.open ? (tw.closes.HasValue ? $"closes {tw.closes.Value.ToString("d MMMM yyyy", Ui)} · {Days(tw.closes.Value)}" : "")
                        : (tw.opens.HasValue ? $"opens {tw.opens.Value.ToString("d MMMM yyyy", Ui)} · {Days(tw.opens.Value)}" : "no window scheduled"));
            wBox.Q<Label>(className: "tc-box-value").AddToClassList(tw.open ? "open" : "closed");
            wBox.style.borderLeftWidth = 0;   // ilk kutunun sol çizgisi yok (USS'de :first-child yok)
            strip.Add(wBox);
            var sBox = StripBox("SCOUTING CENTRE  ›", "—", ""); sBox.AddToClassList("link"); sBox.RegisterCallback<ClickEvent>(_ => UIShell.Instance.ShowPage("scouting")); strip.Add(sBox);
            strip.Add(StripBox("TRANSFER BUDGET REMAINING", club != null ? Money.Format(club.TransferBudget) : "—", ""));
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

            var all = club == null ? new List<Item>() : Items(club);
            var shown = all.Where(x => (_dir == 0 || (_dir == 2) == x.Out) && (!_hideInactive || x.Active) && _filter.Match(x.P)).ToList();

            var hdr = new VisualElement(); hdr.AddToClassList("row"); hdr.AddToClassList("tc-hdr");
            hdr.Add(Hdr("NAME", "tc-name")); hdr.Add(Hdr("CLUB", "tc-club")); hdr.Add(Hdr("POSITION", "tc-pos"));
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
                var live = all.Where(x => !x.Out && x.Active).ToList();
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

        /// <summary>Hareketler: kulübe tekliflerim (anlaşılmış teklif, oyuncunun menajeri gelince görüşme satırına döner), oyuncularıma gelen teklifler, görüşmelerim ve satışlarım.</summary>
        private List<Item> Items(Club club)
        {
            var list = new List<Item>();
            foreach (var b in World.Bids.Where(b => b.BuyerClubId == club.Id && (b.Status != BidStatus.Accepted && b.Status != BidStatus.Completed || b.Status == BidStatus.Accepted && b.TalksOn.HasValue) || b.SellerClubId == club.Id))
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
            foreach (var b in World.LoanBids.Where(b => b.BuyerClubId == club.Id || b.SellerClubId == club.Id))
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
                        LoanStatus.Arranged => ("Loan Agreed", "ok", $"{(outgoing ? "joins " + other?.Name : "arrives")} on {loan.Starts.ToString("d MMMM", Ui)} · until {loan.Ends.ToString("d MMMM yyyy", Ui)}"),
                        LoanStatus.Active => ("On Loan", "ok", $"{(outgoing ? "at " : "from ") + other?.Name} until {loan.Ends.ToString("d MMMM yyyy", Ui)} · {what}"),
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
            foreach (var d in World.Deals.Where(d => d.Seat == Boot.LocalSeat))
            {
                var p = World.GetPlayer(d.PlayerId); if (p == null) continue;
                var n = d.Talks;
                var x = new Item { P = p, Out = d.Sale, Id = d.Id, Active = d.Active, Date = d.CompletesOn ?? d.AgreedOn ?? d.Opened };
                if (d.Sale && d.BidId != 0) continue;   // teklifle anlaşılan satış: teklifin satırı gösterir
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
            row.RegisterCallback<ClickEvent>(_ => x.Open?.Invoke());

            var nc = new VisualElement(); nc.AddToClassList("tc-name");
            var nm = new Label(p.Name); nm.AddToClassList("tc-pname"); nm.RegisterCallback<ClickEvent>(e => { e.StopPropagation(); OpenPlayer(p); }); PlayerMenu.Attach(nm, p); nc.Add(nm);
            var sub = new Label($"{p.Age} years old · {x.Kind}"); sub.AddToClassList("tc-sub"); nc.Add(sub);
            row.Add(nc);

            var cc = new VisualElement(); cc.AddToClassList("row"); cc.AddToClassList("tc-club");
            if (x.Other != null)
            {
                var bd = ClubLogos.Badge(x.Other, 22); bd.style.flexShrink = 0; bd.style.marginRight = 8; cc.Add(bd);
                var cn = new Label(x.Other.Name); cn.AddToClassList("tc-cname"); var oc = x.Other; cn.RegisterCallback<ClickEvent>(e => { e.StopPropagation(); UIShell.Instance.OpenClub(oc); }); cc.Add(cn);
            }
            else { var fa = new Label("Free agent"); fa.AddToClassList("tc-sub"); cc.Add(fa); }
            row.Add(cc);

            var pc = new VisualElement(); pc.AddToClassList("row"); pc.AddToClassList("tc-pos");
            var map = PlayerCols.PosMap(p, 5, 1, 4); map.style.flexShrink = 0; map.style.marginRight = 8; pc.Add(map);
            var pt = new VisualElement(); pt.style.flexShrink = 1; pt.style.minWidth = 0;
            var pf = new Label(PositionFormat.Fm(p.Position, p.AltPositions)); pf.AddToClassList("tc-ptext"); pt.Add(pf);
            var pl = new Label(PositionFormat.LongName(p.Position)); pl.AddToClassList("tc-sub"); pt.Add(pl);
            pc.Add(pt);
            row.Add(pc);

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

        private static VisualElement StripBox(string title, string value, string sub)
        {
            var b = new VisualElement(); b.AddToClassList("tc-box");
            var t = new Label(title); t.AddToClassList("tc-box-title"); b.Add(t);
            var v = new Label(value); v.AddToClassList("tc-box-value"); b.Add(v);
            var s = new Label(sub); s.AddToClassList("tc-box-sub"); b.Add(s);
            return b;
        }

        private static Label Hdr(string text, string cls) { var l = new Label(text); l.AddToClassList("tc-h"); l.AddToClassList(cls); return l; }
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
                    row.RegisterCallback<ClickEvent>(_ => UIShell.Instance.Open(new PlayerPage(p), "Contract"));
                    var nm = Cell(p.Name, "auc-name"); nm.AddToClassList("link"); PlayerMenu.Attach(nm, p); row.Add(nm);
                    var pos = Cell(p.Position.ToString(), "auc-pos"); pos.AddToClassList(PosClass(p.Position)); row.Add(pos);
                    row.Add(Cell(World.GetClub(pay ? o.PayeeClubId : o.PayerClubId)?.Name ?? "—", "auc-club"));
                    var cl = Cell(TransferAi.Describe(World, o, club), "auc-act");
                    cl.style.color = pay ? AttrMid : AttrHigh;   // yükümlü olduğum madde sarı, lehime olan yeşil
                    row.Add(cl);
                    scroll.Add(row);
                }
                body.Add(scroll);
            }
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
