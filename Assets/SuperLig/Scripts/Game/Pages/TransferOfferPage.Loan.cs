using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.UIElements;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using Position = SuperLig.Core.Model.Position;   // UIElements.Position ile çakışmayı önler

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Teklif sayfasının KİRALIK kipi (FM "Loan Offer" sekmesi; tasarım §9 "Kiralık"). Sağ panelin üstündeki Transfer Offer | Loan Offer düğmeleri iki kip arasında geçer (yalnız kendi teklifimi
    /// yazarken; bana gelen teklifte tek kip). Satırlar: Playing / Unused Monthly Fee (− / + düğmeli kutu; ek yoksa bin: "20" = €20K), Playing / Unused Wage Percentage (%0–100, onluk adım),
    /// Duration (End Of Season; yaz döneminde Until January); LOAN CLAUSES — Agreed Playing Time, Preferred Position (oyuncunun mevkileri), Preferred Role (kapalı: oyunda rol yok);
    /// LOAN OPTIONS — Can play in cup matches, Can play against own team, Can be recalled, Loan cannot be terminated (işaret kutuları). Altında MONTHLY (oynadığı / oynamadığı ayın paketi:
    /// ücret + maaş payı), JOINS / LEAVES ve RETURNS özeti. Kipler ve düğmeler transfer teklifindekiyle aynı (yeni teklif · yanıt bekleniyor · karşı teklif · son teklif · anlaşıldı · veren kulübün
    /// yanıtı). Komutlar: LoanBidCommand, LoanBidWithdrawCommand, LoanBidRespondCommand.
    /// </summary>
    public sealed partial class TransferOfferPage
    {
        private bool _loan;               // kiralık kipi (Loan Offer)
        private readonly int _loanBidId;  // 0 = bu oyuncu için benim kiralık teklifim; değilse belirli bir teklif (bana gelen)
        private bool _kindChosen;         // kip bir kez seçildi (ilk çizimde açık kiralık teklifime göre)
        private LoanTerms _loanDraft; private string _loanDraftKey;

        private static readonly LoanPlayingTime[] PlayingTimes = { LoanPlayingTime.None, LoanPlayingTime.ImportantPlayer, LoanPlayingTime.RegularStarter, LoanPlayingTime.SquadPlayer, LoanPlayingTime.ImpactSub };

        /// <summary>İlk çizimde kip: belirli bir kiralık teklifi açıldıysa ya da bu oyuncu için açık kiralık teklifim varken açık transfer teklifim yoksa kiralık.</summary>
        private void ChooseKind(Club my)
        {
            if (_kindChosen) return; _kindChosen = true;
            if (_loanBidId != 0) { _loan = true; return; }
            if (_bidId != 0 || my == null) return;
            var lb = Session.LoanBidFor(my.Id, _p.Id); var tb = Session.BidFor(my.Id, _p.Id);
            if (lb != null && lb.Open && (tb == null || !tb.Open)) _loan = true;
        }

        /// <summary>Transfer Offer | Loan Offer düğmeleri (yalnız başka kulübün oyuncusuna kendi teklifimi yazarken).</summary>
        private VisualElement KindToggle(Club my)
        {
            if (my == null || _bidId != 0 || _loanBidId != 0 || !_p.ClubId.HasValue || _p.ClubId == my.Id) return null;
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("offer-kind");
            Button B(string text, bool active, bool loan)
            {
                var b = new Button(() => { if (_loan != loan) { _loan = loan; _hist = -1; Redraw(); } }) { text = text };
                b.AddToClassList("offer-kind-btn"); b.EnableInClassList("active", active); return b;
            }
            row.Add(B("Transfer Offer", !_loan, false)); row.Add(B("Loan Offer", _loan, true));
            return row;
        }

        private Mode LoanModeOf(LoanBid bid, Club my, bool selling)
        {
            if (my == null) return Mode.View;
            bool free = _p.ClubId.HasValue && _p.ClubId != my.Id && World.LoanLive(_p.Id) == null;
            if (bid == null) return free ? Mode.Compose : Mode.View;
            if (selling) return bid.Status == BidStatus.Sent && bid.SellerSeat == Boot.LocalSeat ? (bid.AiBuyer && bid.Final ? Mode.RespondFinal : Mode.Respond) : bid.Status == BidStatus.Accepted || bid.Status == BidStatus.Completed ? Mode.Agreed : Mode.View;
            if (bid.BuyerClubId != my.Id) return Mode.View;
            switch (bid.Status)
            {
                case BidStatus.Sent: return Mode.Waiting;
                case BidStatus.Countered: return bid.Counter == null ? Mode.View : bid.Final ? Mode.FinalCounter : Mode.Countered;
                case BidStatus.Accepted: case BidStatus.Completed: return Mode.Agreed;
                default: return free && _p.ClubId == bid.SellerClubId ? Mode.Compose : Mode.View;
            }
        }

        private VisualElement BuildLoan(string tab)
        {
            var my = MyClub;
            var bid = _loanBidId != 0 ? Session.GetLoanBid(_loanBidId) : my == null ? null : Session.LoanBidFor(my.Id, _p.Id);
            if (bid != null && _loanBidId == 0 && bid.Status != BidStatus.Accepted && bid.Status != BidStatus.Completed && _p.ClubId != bid.SellerClubId) bid = null;   // oyuncu kulüp değiştirdi
            bool selling = bid != null && my != null && bid.SellerClubId == my.Id;
            var seller = bid != null ? World.GetClub(bid.SellerClubId) : _p.ClubId.HasValue ? World.GetClub(_p.ClubId.Value) : null;
            var buyer = bid != null ? World.GetClub(bid.BuyerClubId) : my;
            var mode = LoanModeOf(bid, my, selling);
            // geçmiş: bu kiralığın bütün adımları (TransferOfferPage.History'nin kiralık karşılığı)
            var hist = LoanHistory(bid);
            int live = hist.Count == 0 ? -1 : mode == Mode.Compose ? hist.Count : hist.Count - 1;
            int pos = live < 0 ? -1 : _hist < 0 || _hist > live ? live : _hist;
            bool past = pos >= 0 && pos < live;

            VisualElement outer, root;
            if (_embedded) outer = root = new VisualElement();
            else { var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.AddToClassList("page"); outer = scroll; root = scroll.contentContainer; }

            var head = new VisualElement(); head.AddToClassList("row"); head.AddToClassList("player-head");
            if (!_embedded) { var back = new Button(() => UIShell.Instance.Back()) { text = "‹", tooltip = "Back" }; back.AddToClassList("back-btn"); head.Add(back); }
            var other = selling ? buyer : seller;
            if (other != null) { var badge = ClubLogos.Badge(other, 72, 21); badge.style.marginRight = 14; badge.style.alignSelf = Align.Center; head.Add(badge); }
            var titles = new VisualElement();
            var name = new Label(_p.Name); name.AddToClassList("player-name"); titles.Add(name);
            var sub = new Label(selling ? $"Loan offer from {buyer?.DisplayName}" : $"Loan offer to {seller?.DisplayName ?? "—"}"); sub.AddToClassList("player-sub"); titles.Add(sub);
            head.Add(titles);
            if (live >= 0)
            {
                var hsp = new VisualElement(); hsp.AddToClassList("grow"); head.Add(hsp);
                string cap = pos < hist.Count ? StepCaption(hist[pos].Step.ClubId, hist[pos].Step.ClubId == hist[pos].Bid.BuyerClubId, hist[pos].Step.Final, hist[pos].Step.Date) : "New offer";
                head.Add(HistNav(pos, live + 1, cap));
            }
            root.Add(head);

            LoanTerms terms; bool editable = false; LoanTerms compare = null;
            if (past) { terms = hist[pos].Step.Terms; compare = pos > 0 ? hist[pos - 1].Step.Terms : null; mode = Mode.View; }
            else
            {
                string key = $"L{bid?.Id ?? 0}:{bid?.Round ?? 0}:{(bid == null ? -1 : (int)bid.Status)}";
                switch (mode)
                {
                    case Mode.Compose:
                        if (_loanDraft == null || _loanDraftKey != key) { _loanDraft = bid != null ? bid.Offer.Clone() : new LoanTerms { PlayingWagePct = 100, UnusedWagePct = 100 }; _loanDraftKey = key; }   // yeni teklif: maaşın tamamı, ücretsiz
                        terms = _loanDraft; editable = true; break;
                    case Mode.Countered:
                        if (_loanDraft == null || _loanDraftKey != key) { _loanDraft = bid.Counter.Clone(); _loanDraftKey = key; }
                        terms = _loanDraft; editable = true; compare = bid.Offer;
                        break;
                    case Mode.Respond:
                        if (_loanDraft == null || _loanDraftKey != key) { _loanDraft = bid.Offer.Clone(); _loanDraftKey = key; }
                        terms = _loanDraft; editable = true;
                        break;
                    case Mode.Waiting: terms = bid.Offer; break;
                    case Mode.RespondFinal: terms = bid.Offer; break;
                    case Mode.FinalCounter: terms = bid.Counter; compare = bid.Offer; break;
                    case Mode.Agreed: terms = bid.Agreed ?? bid.Table; break;
                    default: terms = bid?.Table; break;
                }
            }

            var offer = Widget(selling ? $"LOAN OFFER FROM {(buyer?.DisplayName ?? "—").ToUpperInvariant()}" : $"LOAN OFFER · {(seller?.DisplayName ?? "—").ToUpperInvariant()}", out var ob, 1f);
            var kinds = _embedded || past ? null : KindToggle(my); if (kinds != null) ob.Add(kinds);
            var banner = past ? PastBanner(hist[pos].Step.ClubId == hist[pos].Bid.BuyerClubId, hist[pos].Step.Final, hist[pos].Step.ClubId, hist[pos].Step.Date, LastOfClosed(hist, pos) ? hist[pos].Bid.Status : (BidStatus?)null)
                       : LoanBanner(bid, mode, selling, buyer, seller);
            if (banner != null) ob.Add(banner);
            var liveLoan = World.LoanLive(_p.Id);
            if (bid == null && liveLoan != null) ob.Add(Muted(liveLoan.Status == LoanStatus.Active ? $"{_p.Name} is on loan at {World.GetClub(liveLoan.ToClubId)?.DisplayName} until {liveLoan.Ends.ToString("d MMMM yyyy", Ui)}." : $"{_p.Name} has agreed to join {World.GetClub(liveLoan.ToClubId)?.DisplayName} on loan."));

            Label pVal = null, uVal = null; Button negBtn = null;
            bool buying = !selling && my != null;
            Action refresh = () =>
            {
                if (negBtn != null) { bool ch = bid != null && _loanDraft != null && !_loanDraft.Same(bid.Offer); negBtn.SetEnabled(ch); negBtn.EnableInClassList("ready", ch); }
                if (terms == null || pVal == null) return;
                bool wageKnown = selling || Knowledge.WageKnown(World, my, _p);
                pVal.text = wageKnown ? Money.Format(terms.PlayingPackage(_p.Wage)) : Money.Format(terms.PlayingFee) + " + wages";
                uVal.text = wageKnown ? Money.Format(terms.UnusedPackage(_p.Wage)) : Money.Format(terms.UnusedFee) + " + wages";
            };

            if (terms == null) { if (bid != null || liveLoan == null) ob.Add(Muted("No offer on the table.")); }
            else
            {
                ob.Add(LoanTermsView(terms, editable, compare, refresh));
                var sum = new VisualElement(); sum.AddToClassList("row"); sum.AddToClassList("bid-sum");
                var pBox = SumBox("MONTHLY · PLAYING", out pVal, out _); pBox.style.marginLeft = 0; pBox.tooltip = "Monthly fee plus the share of his wages the borrowing club pays, in a month he plays as agreed"; sum.Add(pBox);
                var uBox = SumBox("UNUSED", out uVal, out _); uBox.tooltip = "The same in a month he does not play as agreed"; sum.Add(uBox);
                var start = bid != null && bid.Status == BidStatus.Completed ? (DateTime?)null : Session.LoanStartDate();
                var tw = World.Calendar.TransferWindow(World.Calendar.Today);
                var jBox = SumBox(selling ? "LEAVES" : "JOINS", out var jVal, out _); jVal.style.width = StyleKeyword.Auto;
                jVal.text = start == null ? "completed" : tw.open ? "at once — window open" : tw.opens.HasValue ? tw.opens.Value.ToString("d MMMM yyyy", Ui) : "no window left";
                sum.Add(jBox);
                var rBox = SumBox("RETURNS", out var rVal, out _); rVal.style.width = StyleKeyword.Auto;
                var loanOfBid = bid == null ? null : World.Loans.LastOrDefault(l => l.BidId == bid.Id);
                rVal.text = (loanOfBid != null ? loanOfBid.Ends : Session.LoanEndDate(terms.Duration, Session.LoanStartDate())).ToString("d MMMM yyyy", Ui);
                sum.Add(rBox);
                ob.Add(sum);
            }

            if (!past)
            {
                var act = new VisualElement(); act.AddToClassList("row"); act.AddToClassList("neg-actions"); act.AddToClassList("bid-actions");
                var sp = new VisualElement(); sp.AddToClassList("grow"); act.Add(sp);
                switch (mode)
                {
                    case Mode.Compose:
                        act.Add(Primary("MAKE LOAN OFFER  ▶", () => SendLoan(new LoanBidCommand { PlayerId = _p.Id, Terms = _loanDraft.Clone() })));
                        if (!_embedded) act.Add(Tool("CANCEL", () => UIShell.Instance.Back()));
                        break;
                    case Mode.Waiting:
                        act.Add(Tool("WITHDRAW OFFER", () => SendLoan(new LoanBidWithdrawCommand { BidId = bid.Id }, close: false), danger: true));
                        break;
                    case Mode.Countered:
                        act.Add(Primary("ACCEPT THEIR TERMS", () => SendLoan(new LoanBidCommand { PlayerId = _p.Id, AcceptCounter = true })));
                        act.Add(Tool("MAKE NEW OFFER  ▶", () => SendLoan(new LoanBidCommand { PlayerId = _p.Id, Terms = _loanDraft.Clone() })));
                        act.Add(Tool("WITHDRAW", () => SendLoan(new LoanBidWithdrawCommand { BidId = bid.Id }, close: false), danger: true));
                        break;
                    case Mode.FinalCounter:
                        act.Add(Primary("ACCEPT", () => SendLoan(new LoanBidCommand { PlayerId = _p.Id, AcceptCounter = true })));
                        act.Add(Tool("WITHDRAW", () => SendLoan(new LoanBidWithdrawCommand { BidId = bid.Id }, close: false), danger: true));
                        break;
                    case Mode.RespondFinal:
                        act.Add(Primary("ACCEPT", () => SendLoan(new LoanBidRespondCommand { BidId = bid.Id, Action = 1 })));
                        act.Add(Tool("REJECT", () => SendLoan(new LoanBidRespondCommand { BidId = bid.Id, Action = 2 }), danger: true));
                        break;
                    case Mode.Respond:
                    {
                        act.Add(Primary("ACCEPT", () => SendLoan(new LoanBidRespondCommand { BidId = bid.Id, Action = 1 })));
                        var neg = Tool("NEGOTIATE  ▶", () =>
                        {
                            if (_loanDraft == null || _loanDraft.Same(bid.Offer)) return;
                            SendLoan(new LoanBidRespondCommand { BidId = bid.Id, Action = 3, Terms = _loanDraft.Clone() });
                        });
                        neg.AddToClassList("bid-neg"); negBtn = neg;
                        act.Add(neg);
                        act.Add(Tool("REJECT", () => SendLoan(new LoanBidRespondCommand { BidId = bid.Id, Action = 2 }), danger: true));
                        break;
                    }
                }
                ob.Add(act);
            }
            refresh();

            var left = Stack(0f, PlayerCard(my), buying ? LoanBudgetCard(my) : ClubCard(selling ? buyer : seller));
            left.style.width = 300; left.style.flexShrink = 0;
            root.Add(Row(left, offer));
            return outer;
        }

        /// <summary>Bu kiralığın geçmişi: aynı oyuncu için aynı alan ile veren kulüp arasındaki bütün kiralık teklifleri (sırayla) ve her birinin adımları.</summary>
        private List<(LoanBid Bid, LoanStep Step)> LoanHistory(LoanBid bid)
            => bid == null ? new List<(LoanBid, LoanStep)>()
             : World.LoanBids.Where(b => b.PlayerId == bid.PlayerId && b.BuyerClubId == bid.BuyerClubId && b.SellerClubId == bid.SellerClubId).OrderBy(b => b.Id).SelectMany(b => b.Steps.Select(s => (b, s))).ToList();

        private void SendLoan(Command cmd, bool close = true)
        {
            var r = Boot.Send(cmd);
            UIShell.Instance.Toast(r.Message);
            if (!r.Ok) return;
            _loanDraftKey = null; _hist = -1;
            if (close && !_embedded) UIShell.Instance.Back(); else UIShell.Instance.Rebuild();   // gömülü: gelen kutusu yeniden çizilir
            UIShell.Instance.RefreshTopbarPublic();
        }

        private VisualElement LoanBanner(LoanBid bid, Mode mode, bool selling, Club buyer, Club seller)
        {
            if (bid == null) return null;
            string kind, tag, text;
            var loan = World.Loans.LastOrDefault(l => l.BidId == bid.Id);
            string agreed = loan == null ? bid.Response : loan.Status == LoanStatus.Active ? $"On loan at {buyer?.DisplayName} until {loan.Ends.ToString("d MMMM yyyy", Ui)}."
                : loan.Status == LoanStatus.Arranged ? $"He joins {buyer?.DisplayName} on loan on {loan.Starts.ToString("d MMMM", Ui)}, until {loan.Ends.ToString("d MMMM yyyy", Ui)}."
                : loan.Status == LoanStatus.Ended ? $"The loan at {buyer?.DisplayName} ended on {loan.Ends.ToString("d MMMM yyyy", Ui)}." : "The loan fell through.";
            if (selling)
            {
                switch (bid.Status)
                {
                    case BidStatus.Sent: kind = "counter"; tag = mode == Mode.RespondFinal ? "FINAL OFFER" : "MUST RESPOND"; text = bid.AiBuyer && bid.Round > 1 ? bid.Response : $"{buyer?.DisplayName} want to take him on loan: {LoanAi.Describe(bid.Offer)}."; break;
                    case BidStatus.Countered: kind = "counter"; tag = "AWAITING REPLY"; text = $"Your terms are with {buyer?.DisplayName}."; break;
                    case BidStatus.Accepted: case BidStatus.Completed: kind = "deal"; tag = "LOAN AGREED"; text = agreed; break;
                    case BidStatus.Rejected: kind = "over"; tag = "REJECTED"; text = "You turned the offer down."; break;
                    case BidStatus.Withdrawn: kind = "dropped"; tag = "WITHDRAWN"; text = bid.AiBuyer ? $"{buyer?.DisplayName} pulled out of the talks." : $"{buyer?.DisplayName} withdrew the offer."; break;
                    default: kind = "dropped"; tag = "OFF"; text = string.IsNullOrEmpty(bid.Response) ? "The offer is off the table." : bid.Response; break;
                }
            }
            else
            {
                switch (bid.Status)
                {
                    case BidStatus.Sent: kind = "counter"; tag = "AWAITING REPLY"; text = bid.SellerSeat >= 0 ? $"{(string.IsNullOrEmpty(seller?.ManagerName) ? seller?.DisplayName : seller.ManagerName)} has to answer your offer." : $"{seller?.DisplayName} will answer{(bid.ReplyOn.HasValue ? " by " + bid.ReplyOn.Value.ToString("d MMMM", Ui) : " soon")}."; break;
                    case BidStatus.Countered: kind = "counter"; tag = mode == Mode.FinalCounter ? "FINAL OFFER" : "COUNTER-OFFER"; text = bid.Response; break;
                    case BidStatus.Accepted: case BidStatus.Completed: kind = "deal"; tag = "LOAN AGREED"; text = agreed; break;
                    case BidStatus.Rejected: kind = "over"; tag = "REJECTED"; text = bid.Response; break;
                    case BidStatus.Withdrawn: kind = "dropped"; tag = "WITHDRAWN"; text = bid.Response; break;
                    default: kind = "dropped"; tag = "OFF"; text = string.IsNullOrEmpty(bid.Response) ? "The offer is off the table." : bid.Response; break;
                }
            }
            var box = new VisualElement(); box.AddToClassList("row"); box.AddToClassList("bid-banner"); box.AddToClassList(kind);
            var t = new Label(tag); t.AddToClassList("neg-tag"); t.AddToClassList(kind); box.Add(t);
            if (!string.IsNullOrEmpty(text)) { var l = new Label(ClubNames.Shorten(World, text)); l.AddToClassList("bid-banner-text"); box.Add(l); }
            return box;
        }

        /// <summary>Kiralık şartlarının gövdesi (görseldeki sıra). editable: kutular açık; compare: önceki teklifim — karşı teklifte değişen satır vurgulanır.</summary>
        private VisualElement LoanTermsView(LoanTerms t, bool editable, LoanTerms compare, Action changed)
        {
            var box = new VisualElement(); box.AddToClassList("bid-terms");

            void FeeRow(string title, long value, long was, Func<long> get, Action<long> set, string tip)
            {
                var r = ItemRow(title, compare != null && was != value ? $"You offered {Money.Format(was)}" : null);
                r.Add(Grow());
                if (editable) { var b = ContractOfferPage.MoneyStepper(r, value, 96, v => { set(v); changed(); }, ParsePerApp, () => LoanAi.FeeStep(Math.Max(1, get()))); b.tooltip = tip; }
                else { var v = new Label(Money.Format(value)); v.AddToClassList("bid-val"); r.Add(v); }
                r.Add(Txt("a month"));
                box.Add(r);
            }
            void PctRow(string title, int value, int was, Action<int> set, string tip)
            {
                var r = ItemRow(title, compare != null && was != value ? $"You offered {was}%" : null);
                r.Add(Grow());
                if (editable)
                {
                    var choices = Enumerable.Range(0, 11).Select(i => (i * 10) + "%").ToList();
                    var dd = new DropdownField(choices, Math.Max(0, Math.Min(10, value / 10))) { tooltip = tip }; dd.AddToClassList("years-dd"); dd.AddToClassList("loan-dd");
                    dd.RegisterValueChangedCallback(e => { set(Math.Max(0, choices.IndexOf(e.newValue)) * 10); changed(); });
                    r.Add(dd);
                }
                else { var v = new Label(value + "%"); v.AddToClassList("bid-val"); r.Add(v); }
                r.Add(Txt("of his wages"));
                box.Add(r);
            }
            void ChoiceRow(string title, List<string> choices, int index, bool wasDifferent, string wasText, Action<int> set, bool enabled, string tip)
            {
                var r = ItemRow(title, compare != null && wasDifferent ? "You offered " + wasText : null);
                r.Add(Grow());
                if (editable || !enabled)
                {
                    var dd = new DropdownField(choices, Math.Max(0, Math.Min(choices.Count - 1, index))) { tooltip = tip }; dd.AddToClassList("years-dd"); dd.AddToClassList("loan-dd"); dd.AddToClassList("wide");
                    dd.SetEnabled(enabled && editable);
                    if (enabled && editable) dd.RegisterValueChangedCallback(e => { set(Math.Max(0, choices.IndexOf(e.newValue))); changed(); });
                    r.Add(dd);
                }
                else { var v = new Label(choices[Math.Max(0, Math.Min(choices.Count - 1, index))]); v.AddToClassList("bid-val"); r.Add(v); }
                box.Add(r);
            }
            void OptionRow(string title, bool value, bool was, Action<bool> set, string tip)
            {
                var r = ItemRow(title, compare != null && was != value ? (was ? "You offered: yes" : "You offered: no") : null); if (string.IsNullOrEmpty(r.tooltip)) r.tooltip = tip;
                r.Add(Grow());
                if (editable)
                {
                    var tg = new Toggle { value = value }; tg.AddToClassList("setup-toggle"); tg.AddToClassList("loan-toggle");
                    tg.RegisterValueChangedCallback(e => { set(e.newValue); changed(); });
                    r.Add(tg);
                }
                else { var v = new Label(value ? "Yes" : "No"); v.AddToClassList("bid-val"); if (!value) v.AddToClassList("muted"); r.Add(v); }
                box.Add(r);
            }

            box.Add(Section("LOAN FEES AND WAGES", null));
            FeeRow("Playing Monthly Fee", t.PlayingFee, compare?.PlayingFee ?? 0, () => t.PlayingFee, v => t.PlayingFee = v, "Paid to his club for every month he plays as agreed. No suffix = thousands (20 = €20K)");
            FeeRow("Unused Monthly Fee", t.UnusedFee, compare?.UnusedFee ?? 0, () => t.UnusedFee, v => t.UnusedFee = v, "Paid to his club for every month he does not play as agreed. No suffix = thousands (20 = €20K)");
            PctRow("Playing Wage Percentage", t.PlayingWagePct, compare?.PlayingWagePct ?? 0, v => t.PlayingWagePct = v, "Share of his wages the borrowing club pays in a month he plays as agreed");
            PctRow("Unused Wage Percentage", t.UnusedWagePct, compare?.UnusedWagePct ?? 0, v => t.UnusedWagePct = v, "Share of his wages the borrowing club pays in a month he does not play as agreed");
            {
                bool jan = Session.LoanJanuary(Session.LoanStartDate()) != null || t.Duration == LoanDuration.UntilJanuary;
                var durations = jan ? new List<string> { "End Of Season", "Until January" } : new List<string> { "End Of Season" };
                ChoiceRow("Duration", durations, t.Duration == LoanDuration.UntilJanuary ? 1 : 0, compare != null && compare.Duration != t.Duration, compare == null ? "" : LoanAi.DurationLabel(compare.Duration),
                    i => t.Duration = i == 1 ? LoanDuration.UntilJanuary : LoanDuration.EndOfSeason, true, "He returns on the last day of the season" + (jan ? ", or when the winter window opens" : ""));
            }

            box.Add(Section("LOAN CLAUSES", null));
            {
                var names = PlayingTimes.Select(LoanAi.PlayingTimeLabel).ToList();
                ChoiceRow("Agreed Playing Time", names, Array.IndexOf(PlayingTimes, t.PlayingTime), compare != null && compare.PlayingTime != t.PlayingTime, compare == null ? "" : LoanAi.PlayingTimeLabel(compare.PlayingTime),
                    i => t.PlayingTime = PlayingTimes[i], true, PromiseTip());
                var positions = new List<Position> { _p.Position }; foreach (var a in _p.AltPositions) if (!positions.Contains(a)) positions.Add(a);
                var posNames = new List<string> { "None Selected" }; posNames.AddRange(positions.Select(PositionFormat.LongName));
                int pi = t.PreferredPosition < 0 ? 0 : Math.Max(0, positions.IndexOf((Position)t.PreferredPosition) + 1);
                ChoiceRow("Preferred Position", posNames, pi, compare != null && compare.PreferredPosition != t.PreferredPosition, compare == null || compare.PreferredPosition < 0 ? "none" : PositionFormat.LongName((Position)compare.PreferredPosition),
                    i => t.PreferredPosition = i <= 0 ? -1 : (int)positions[i - 1], true, "If set, a match he starts in another position does not count towards the agreed playing time");
                ChoiceRow("Preferred Role", new List<string> { "None Selected" }, 0, false, "", _ => { }, false, "Player roles are not part of the game");
            }

            box.Add(Section("LOAN OPTIONS", null));
            OptionRow("Can play in cup matches", t.CupMatches, compare?.CupMatches ?? false, v => t.CupMatches = v, "Off: he cannot be picked for FA Cup matches");
            OptionRow("Can play against own team", t.AgainstOwnTeam, compare?.AgainstOwnTeam ?? false, v => t.AgainstOwnTeam = v, "Off: he cannot be picked against the club that owns him");
            OptionRow("Can be recalled", t.Recall, compare?.Recall ?? false, v => t.Recall = v, "On: his club can call him back at any time");
            OptionRow("Loan cannot be terminated", t.NoTermination, compare?.NoTermination ?? false, v => t.NoTermination = v, "On: the borrowing club cannot send him back early");
            return box;
        }

        /// <summary>Oynatma sözlerinin ipucu: sözün gerektirdiği pay (GameConfig.LoanPlayingShare) ve tutulmazsa olanlar.</summary>
        private static string PromiseTip()
        {
            string P(LoanPlayingTime t) { var (share, starts) = LoanAi.Promise(t); return $"{LoanAi.PlayingTimeLabel(t)}: {(starts ? "starts" : "plays in")} {Math.Round(share * 100)}% of the club's matches"; }
            return $"A month counts as played when he gets the agreed share of that month's official matches.\n{P(LoanPlayingTime.ImportantPlayer)}\n{P(LoanPlayingTime.RegularStarter)}\n{P(LoanPlayingTime.SquadPlayer)}\n{P(LoanPlayingTime.ImpactSub)}\nNone: one appearance is enough.\nMissed {GameConfig.Current.LoanMissedMonths} months running, his club may recall him.";
        }

        /// <summary>Sol alt kutu (kiralarken): kasa, kiraladığım oyuncu sayısı / sınır, aylık kiralık giderim.</summary>
        private VisualElement LoanBudgetCard(Club my)
        {
            var w = Widget("LOANS", out var body, 0f);
            var loans = Session.LoansOf(my.Id, true).ToList();
            body.Add(Kv("PLAYERS ON LOAN", $"{loans.Count} / {GameConfig.Current.LoanMaxIn}"));
            long monthly = 0; foreach (var l in loans) { var q = World.GetPlayer(l.PlayerId); if (q != null) monthly += l.Terms.PlayingPackage(q.Wage); }
            body.Add(Kv("MONTHLY COST", Money.Format(monthly)));
            var v = new Label(Money.Format(my.Balance)); v.AddToClassList("bid-v");
            body.Add(Kv("OVERALL BALANCE", v));
            return w;
        }
    }
}
