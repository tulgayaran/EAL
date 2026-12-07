using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;
using SuperLig.Core.WorldGen;

namespace SuperLig.Core.Commands
{
    /// <summary>
    /// KİRALIK (tasarım §9 "Kiralık"; kararlar Sim.LoanAi). Teklif Model.LoanBid ile yürür (teklif sayfasının Loan Offer sekmesi): alan kulüp şartlarını gönderir (MakeLoanBid), veren kulüp kabul eder,
    /// reddeder ya da karşı teklif verir — yapay zekâ veren LoanReplyDays gün sonra (AiLoanReply → LoanAi.Decide), insan veren gelen kutusundaki yanıt zorunlu soruyla (RespondLoanBid).
    /// Yapay zekâ kulüpleri insan kulüplerinin oyuncularına kiralık isteği getirir (AiLoanOffers: önce ilgi — World.Interests, Loan = true; kadro listesinde Wnt "(Loan)" —, SaleInterestLeadDays gün
    /// sonra teklif; karşı teklifi AiLoanBuyerReply yanıtlar). Yönetim denetimi ve oyuncuyla görüşme yoktur: kulüpler anlaşınca (LoanAgreed) kiralık kurulur (Model.PlayerLoan, Arranged), oyuncu
    /// pencere açıksa o gün, değilse açılışta alan kulübün A takımına geçer (StartLoan), süre dolunca döner (EndLoan; U21 kadrosundan gittiyse oraya).
    /// AY SONU (LoansMonthly, ayın 1'i — biten ayın son günü tarihiyle): ay "oynadı" mı (alan kulübün maçları oynatılıyorsa sayaçlardan — LoansAfterMatch, LoanAi.MonthPlayed; değilse kurayla —
    /// LoanAi.SimPlayed); aylık ücret alan kulüpten verene (Loan Fees / Loan Fees Received), maaş payları iki kulübe (Player Wages; U21'den giden oyuncuda verenin payı Youth Setup, kasayı oynatmaz).
    /// Ay ortasında başlayan / biten kiralıkta tutarlar gün sayısıyla orantılanır. Söz üst üste LoanMissedMonths ay tutulmazsa veren kulüp geri çağırabilir (yapay zekâ LoanRecallPct olasılıkla çağırır).
    /// Kiralık oyuncu: satılamaz, listelenemez, U21'e indirilemez; ona transfer ya da kiralık teklifi yapılamaz; alan kulübün aylık maaş toplamına girmez (payı ayrı satırdır).
    /// Yapay zekâ kulüpleri kendi aralarında da kiralar (GameSession.AiLoansDaily — AiClubs.cs; teklifsiz, PlayerLoan.BidId 0): o kiralıkta para akmaz, ay hesabı günlüğe tek satırda toplanır.
    /// </summary>
    public sealed partial class GameSession
    {
        public const string AskLoan = "loanbid:";
        /// <summary>Kiralık teklifi bağlantısı (InboxMessage.MatchKey "loanlink:&lt;id&gt;"): arayüz mesajın altına teklif sayfasını Loan Offer sekmesiyle açan düğmeyi koyar.</summary>
        public const string LoanLinkPrefix = "loanlink:";
        public static string LoanLinkKey(LoanBid bid) => bid == null ? null : LoanLinkPrefix + bid.Id;

        public LoanBid GetLoanBid(int id) => World.LoanBids.FirstOrDefault(b => b.Id == id);
        /// <summary>Kulübün bu oyuncu için son kiralık teklifi (açık olan öncelikli).</summary>
        public LoanBid LoanBidFor(int buyerClubId, int playerId) => World.LoanBids.LastOrDefault(b => b.BuyerClubId == buyerClubId && b.PlayerId == playerId && b.Open)
                                                                   ?? World.LoanBids.LastOrDefault(b => b.BuyerClubId == buyerClubId && b.PlayerId == playerId);
        public PlayerLoan GetLoan(int id) => World.Loans.FirstOrDefault(l => l.Id == id);
        /// <summary>Kulübün aldığı (in = true) ya da verdiği süren ve gidişi bekleyen kiralıklar.</summary>
        public IEnumerable<PlayerLoan> LoansOf(int clubId, bool incoming) => World.Loans.Where(l => l.Live && (incoming ? l.ToClubId : l.FromClubId) == clubId);
        private bool SeatHere(int seat) => seat >= 0 && seat < World.HumanSeats && SeatOccupied[seat];

        /// <summary>Bu sezon kiralık kurulabilir mi: transfer penceresi açık ya da takvimde açılacak bir pencere var. Son pencere kapandıktan sonra teklif yapılmaz, gelmez; açık teklifler düşer.</summary>
        public bool LoanWindowAhead() { var tw = World.Calendar.TransferWindow(World.Calendar.Today); return tw.open || tw.opens.HasValue; }
        private const string LoanWindowClosed = "The transfer window has closed for the season — no more loans can be arranged.";
        /// <summary>Kiralığın başlayacağı gün: pencere açıksa bugün, değilse açılış.</summary>
        public DateTime LoanStartDate() { var tw = World.Calendar.TransferWindow(World.Calendar.Today); return tw.open ? World.Calendar.Today.Date : (tw.opens ?? World.Calendar.Today).Date; }
        /// <summary>Kış penceresinin açılışı (başlangıçtan sonraki, sezon bitmeden gelen ilk Ocak açılışı); yoksa null — "Until January" yalnız o zaman seçilebilir.</summary>
        public DateTime? LoanJanuary(DateTime start)
        {
            DateTime? best = null; var end = LoanSeasonEnd(start);
            foreach (var e in World.Calendar.Events)
                if (e.Type == CalendarEventType.TransferWindowOpen && e.Date.Date > start.Date && e.Date.Date < end && e.Date.Month == 1 && (best == null || e.Date.Date < best)) best = e.Date.Date;
            return best;
        }
        private DateTime LoanSeasonEnd(DateTime start)
        {
            DateTime? best = null;
            foreach (var e in World.Calendar.Events) if (e.Type == CalendarEventType.SeasonEnd && e.Date.Date > start.Date && (best == null || e.Date.Date < best)) best = e.Date.Date;
            return best ?? new DateTime(start.Month >= 7 ? start.Year + 1 : start.Year, 6, 30);
        }
        /// <summary>Kiralığın biteceği gün: sezon sonu günü ya da kış penceresinin açılışı.</summary>
        public DateTime LoanEndDate(LoanDuration d, DateTime start) => d == LoanDuration.UntilJanuary ? (LoanJanuary(start) ?? LoanSeasonEnd(start)) : LoanSeasonEnd(start);

        /// <summary>Veren kulüp oyuncuyu geri çağırabilir mi: şartlarda geri çağırma hakkı var ya da oynatma sözü üst üste LoanMissedMonths ay tutulmadı.</summary>
        public bool CanRecall(PlayerLoan l) => l != null && l.Status == LoanStatus.Active && (l.Terms.Recall || l.Terms.PlayingTime != LoanPlayingTime.None && l.Missed >= GameConfig.Current.LoanMissedMonths);
        /// <summary>Alan kulüp kiralığı erken bitirebilir mi.</summary>
        public bool CanTerminate(PlayerLoan l) => l != null && l.Status == LoanStatus.Active && !l.Terms.NoTermination;

        private void DropFromLineups(Club club, Player p)
        {
            if (club?.Tactics == null) return;
            foreach (var t in club.Tactics) if (t.Lineup != null && t.Lineup.SlotOf(p.Id) != "-") { t.Lineup.Drop(p.Id); t.Lineup.RenumberBench(); }
        }

        /// <summary>Oyuncunun kiralanmasına engel durum (İngilizce mesaj; yoksa null): süren ya da anlaşılmış kiralığı, anlaşılmış / imzalanmış transferi.</summary>
        private string LoanBlock(Player p)
        {
            string sur = Surname(p.Name);
            if (p.Retired) return $"{sur} has retired.";
            if (p.Retiring) return $"{sur} is retiring at the end of the season.";   // emeklilik: kiralık verilmez, alınmaz
            var live = World.LoanLive(p.Id);
            if (live != null) return live.Status == LoanStatus.Active ? $"{sur} is on loan at {World.GetClub(live.ToClubId)?.Name} until {live.Ends:d MMMM}." : $"{sur} has already agreed to join {World.GetClub(live.ToClubId)?.Name} on loan.";
            if (World.Deals.Any(d => d.PlayerId == p.Id && (d.Status == DealStatus.Agreed || d.Sale && d.Status == DealStatus.Talks)) || World.Bids.Any(b => b.PlayerId == p.Id && b.Status == BidStatus.Accepted))
                return $"{sur}'s transfer is being finalised.";
            return null;
        }

        // =====================================================================
        // Teklif (alan insan kulübü)
        // =====================================================================
        private CommandResult MakeLoanBid(int seat, LoanBidCommand cmd)
        {
            var club = World.GetHumanClub(seat); if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
            if (World.Draft != null && World.Draft.Active && !World.Draft.Resolved) return CommandResult.Fail("Offers open when the draft is over.");
            if (!LoanWindowAhead()) return CommandResult.Fail(LoanWindowClosed);
            var p = World.GetPlayer(cmd.PlayerId); if (p == null) return CommandResult.Fail("player not found");
            string sur = Surname(p.Name);
            if (p.ClubId == club.Id) return CommandResult.Fail($"{sur} is already your player.");
            if (!p.ClubId.HasValue) return CommandResult.Fail($"{sur} is a free agent — he cannot be loaned.");
            string block = LoanBlock(p); if (block != null) return CommandResult.Fail(block);
            var seller = World.GetClub(p.ClubId.Value);
            if (DraftGenerator.StarLocked(World, p)) return CommandResult.Fail($"{sur} is a superstar — out of reach in your first season.");
            if (World.Bids.Any(b => b.BuyerClubId == club.Id && b.PlayerId == p.Id && b.Open)) return CommandResult.Fail($"You have a transfer offer in for {sur} — withdraw it first.");
            var today = World.Calendar.Today; var c = GameConfig.Current;
            var bid = World.LoanBids.LastOrDefault(b => b.BuyerClubId == club.Id && b.PlayerId == p.Id && b.Open);
            if (bid != null && bid.SellerClubId != seller.Id) { bid.Status = BidStatus.Lapsed; bid.ClosedOn = today; bid = null; }

            if (cmd.AcceptCounter)
            {
                if (bid == null || bid.Status != BidStatus.Countered || bid.Counter == null) return CommandResult.Fail("There is no counter-offer to accept.");
                return LoanAgreed(bid, bid.Counter) ? CommandResult.Success($"You accepted {seller.Name}'s terms for {sur}.") : CommandResult.Fail(bid.Response);
            }
            int have = World.Loans.Count(l => l.Live && l.ToClubId == club.Id);
            if (have >= c.LoanMaxIn) return CommandResult.Fail($"You already have {have} players on loan — the limit is {c.LoanMaxIn}.");
            if (cmd.Terms == null) return CommandResult.Fail("No terms.");
            var terms = cmd.Terms.Clone();
            string err = LoanAi.Normalize(terms, p); if (err != null) return CommandResult.Fail(err);
            if (terms.Duration == LoanDuration.UntilJanuary && LoanJanuary(LoanStartDate()) == null) return CommandResult.Fail("\"Until January\" is only available for a loan that starts before the winter window.");
            if (bid == null)
            {
                var prev = World.LoanBids.LastOrDefault(b => b.BuyerClubId == club.Id && b.PlayerId == p.Id && b.SellerClubId == seller.Id);
                bid = new LoanBid { Id = World.LoanBids.Count + 1, PlayerId = p.Id, BuyerClubId = club.Id, SellerClubId = seller.Id, BuyerSeat = seat, SellerSeat = seller.IsHuman ? seller.Seat : -1, Opened = today, Round = 1, Offer = terms, Status = BidStatus.Sent };
                if (prev != null) bid.Talked = prev.Talked;   // kulüp bu alıcıya daha önce şart söylediyse "kiralık değil" demez
                World.LoanBids.Add(bid);
                if (prev == null) Rumour(p, club, seller, loan: true, talks: false, null);   // bu oyuncuya ilk kiralık teklifim: sızabilir
            }
            else
            {
                if (bid.Status == BidStatus.Sent) return CommandResult.Fail($"{seller.Name} have not answered yet — wait for their reply or withdraw the offer.");
                if (bid.Final && bid.Counter != null) return CommandResult.Fail($"{seller.Name}'s offer is final — accept it or withdraw.");
                bid.Previous = bid.Counter ?? bid.Offer; bid.Offer = terms; bid.Round++; bid.Status = BidStatus.Sent;
            }
            bid.AddStep(today, club.Id, terms);   // teklif geçmişi
            GameLog.Event(today, $"kiralık teklifi ({club.Name} → {seller.Name}, {p.Name}; tur {bid.Round}): {LoanAi.Describe(terms)}; değer {Money.Format(p.Value)}, maaş {Money.Format(p.Wage)}");
            if (seller.IsHuman)
            {
                bid.ReplyOn = null;
                if (!SeatHere(seller.Seat) || SeatAway(seller.Seat))
                {
                    bid.Response = $"{seller.Name} are not loaning anyone out while their manager is away.";
                    RejectLoanBid(bid, club, seller, p);
                    return CommandResult.Success($"Loan offer sent to {seller.Name}.");
                }
                AskLoanBid(bid, club, seller, p, raised: false);
                return CommandResult.Success($"Loan offer sent to {seller.Name} — {(string.IsNullOrEmpty(seller.ManagerName) ? "their manager" : seller.ManagerName)} has to answer it.");
            }
            int delay = LoanAi.ReplyDelay(World, bid);
            bid.ReplyOn = today.AddDays(delay);
            if (delay == 0) AiLoanReply(bid);   // aynı gün yanıt: o da gelen kutusuna mesaj olarak gelir
            return CommandResult.Success($"Loan offer sent to {seller.Name}.");
        }

        /// <summary>Veren insan kulübüne yanıt zorunlu soru.</summary>
        private void AskLoanBid(LoanBid bid, Club buyer, Club seller, Player p, bool raised)
        {
            string head = raised ? $"**{buyer.Name}** have improved their loan offer for **{p.Name}**" : $"**{buyer.Name}** would like to take **{p.Name}** ({PositionFormat.Fm(p.Position, p.AltPositions)}, {p.Age}) on loan";
            Ask(seller.Seat, InboxKind.Transfer, raised ? $"{buyer.Name} improve their loan offer for {p.Name}" : $"Loan offer for {p.Name} from {buyer.Name}",
                $"{head}: **{LoanAi.Describe(bid.Offer)}**.{(bid.Final && bid.AiBuyer ? " This is their **final offer**." : "")}",
                AskLoan + bid.Id, playerId: p.Id);
        }

        private void CloseLoanQuestion(LoanBid bid)
        {
            if (bid.SellerSeat < 0 || bid.SellerSeat >= World.HumanSeats) return;
            string key = AskLoan + bid.Id;
            foreach (var m in Inbox[bid.SellerSeat].Where(m => m.ActionKey == key && m.Answer == null)) { m.Answer = true; m.Read = true; }
        }

        private void RejectLoanBid(LoanBid bid, Club buyer, Club seller, Player p)
        {
            bid.Status = BidStatus.Rejected; bid.ClosedOn = World.Calendar.Today; CloseLoanQuestion(bid);
            GameLog.Event(World.Calendar.Today, $"kiralık teklifi RET ({buyer?.Name} → {seller?.Name}, {p.Name}): {bid.Response}");
            if (SeatHere(bid.BuyerSeat)) Post(bid.BuyerSeat, InboxKind.Transfer, $"{seller?.Name} reject your loan offer for {p.Name}", bid.Response, LoanLinkKey(bid), playerId: p.Id);
        }

        /// <summary>Veren yapay zekâ kulübünün yanıtı (LoanAi.Decide): kabul → kiralık kurulur; ret → teklif kapanır; karşı teklif → alıcının yanıtı beklenir. Sonuç alıcının gelen kutusuna mesaj olarak gelir.</summary>
        private void AiLoanReply(LoanBid bid)
        {
            var p = World.GetPlayer(bid.PlayerId); var buyer = World.GetClub(bid.BuyerClubId); var seller = World.GetClub(bid.SellerClubId);
            if (p == null || buyer == null || seller == null) { bid.Status = BidStatus.Lapsed; bid.ClosedOn = World.Calendar.Today; return; }
            var reply = LoanAi.Decide(World, bid);
            GameLog.Event(World.Calendar.Today, $"kiralık yanıtı ({seller.Name}, {p.Name} ← {buyer.Name}): {reply} — sınıf {LoanAi.ClassLabel((LoanClass)Math.Max(0, bid.Class))}, istenen aylık paket {Money.Format(bid.Ask)} (açılış {Money.Format(bid.OpenAsk)}, taban {Money.Format(bid.AskFloor)}), teklifin değeri {Money.Format(LoanAi.Value(bid.Offer, p))}, tur {bid.Round}/{bid.MaxRounds}");
            switch (reply)
            {
                case BidReply.Accept: LoanAgreed(bid, bid.Offer); break;
                case BidReply.Reject: RejectLoanBid(bid, buyer, seller, p); break;
                default:
                    bid.Status = BidStatus.Countered; bid.ReplyOn = null;
                    if (SeatHere(bid.BuyerSeat)) Post(bid.BuyerSeat, InboxKind.Transfer, $"{seller.Name} answer your loan offer for {p.Name}", bid.Response, LoanLinkKey(bid), playerId: p.Id);
                    break;
            }
        }

        // =====================================================================
        // Yanıt (veren insan kulübü) ve geri çekme
        // =====================================================================
        private CommandResult RespondLoanBid(int seat, LoanBidRespondCommand cmd)
        {
            var bid = GetLoanBid(cmd.BidId);
            if (bid == null || bid.SellerSeat != seat || bid.Status != BidStatus.Sent) return CommandResult.Fail("That loan offer is no longer waiting for your answer.");
            var p = World.GetPlayer(bid.PlayerId); var buyer = World.GetClub(bid.BuyerClubId); var seller = World.GetClub(bid.SellerClubId);
            if (p == null || buyer == null || seller == null || p.ClubId != seller.Id) { bid.Status = BidStatus.Lapsed; bid.ClosedOn = World.Calendar.Today; CloseLoanQuestion(bid); return CommandResult.Fail("That loan offer is off the table."); }
            string sur = Surname(p.Name); var today = World.Calendar.Today;
            switch (cmd.Action)
            {
                case 1:
                    return LoanAgreed(bid, bid.Offer) ? CommandResult.Success($"Agreed — {sur} goes on loan to {buyer.Name}.") : CommandResult.Fail(bid.Response);
                case 2:
                    bid.Response = $"{seller.Name} have turned down the loan offer for {sur}.";
                    RejectLoanBid(bid, buyer, seller, p);
                    return CommandResult.Success($"{buyer.Name} have been told no.");
                case 3:
                {
                    if (bid.AiBuyer && bid.Final) return CommandResult.Fail($"{buyer.Name}'s offer is final — accept it or reject it.");
                    if (cmd.Terms == null) return CommandResult.Fail("No terms.");
                    var terms = cmd.Terms.Clone();
                    string err = LoanAi.Normalize(terms, p); if (err != null) return CommandResult.Fail(err);
                    if (terms.Duration == LoanDuration.UntilJanuary && LoanJanuary(LoanStartDate()) == null) return CommandResult.Fail("\"Until January\" is only available for a loan that starts before the winter window.");
                    if (terms.Same(bid.Offer)) return CommandResult.Fail("Change the terms first — or accept the offer.");
                    bid.Counter = terms; bid.Status = BidStatus.Countered; CloseLoanQuestion(bid);
                    bid.AddStep(today, seller.Id, terms);   // teklif geçmişi: verenin karşı teklifi
                    GameLog.Event(today, $"kiralık karşı teklifi ({seller.Name} → {buyer.Name}, {p.Name}): {LoanAi.Describe(terms)}");
                    if (bid.AiBuyer) bid.ReplyOn = today.AddDays(LoanAi.BuyerReplyDelay(World, bid, p));
                    else
                    {
                        bid.ReplyOn = null; bid.Response = $"{seller.Name} want different terms for {sur}: {LoanAi.Describe(terms)}.";
                        if (SeatHere(bid.BuyerSeat)) Post(bid.BuyerSeat, InboxKind.Transfer, $"{seller.Name} answer your loan offer for {p.Name}", bid.Response, LoanLinkKey(bid), playerId: p.Id);
                    }
                    return CommandResult.Success($"Your terms are with {buyer.Name}.");
                }
                default: return CommandResult.Fail("unknown answer");
            }
        }

        private CommandResult WithdrawLoanBid(int seat, LoanBidWithdrawCommand cmd)
        {
            var bid = GetLoanBid(cmd.BidId);
            if (bid == null || bid.BuyerSeat != seat || !bid.Open) return CommandResult.Fail("There is no open loan offer to withdraw.");
            var p = World.GetPlayer(bid.PlayerId); var seller = World.GetClub(bid.SellerClubId); var buyer = World.GetClub(bid.BuyerClubId);
            bid.Status = BidStatus.Withdrawn; bid.ClosedOn = World.Calendar.Today; bid.Response = "You withdrew the loan offer."; CloseLoanQuestion(bid);
            if (SeatHere(bid.SellerSeat) && p != null) Post(bid.SellerSeat, InboxKind.Transfer, $"{buyer?.Name} withdraw their loan offer for {p.Name}", $"**{buyer?.Name}** have withdrawn their loan offer for **{p.Name}**.", playerId: p.Id);
            GameLog.Event(World.Calendar.Today, $"kiralık teklifi geri çekildi ({buyer?.Name} → {seller?.Name}, {p?.Name})");
            return CommandResult.Success("Loan offer withdrawn.");
        }

        // =====================================================================
        // Anlaşma, başlangıç, bitiş
        // =====================================================================
        /// <summary>Kulüpler anlaştı: kiralık kurulur (Arranged), oyuncuya açık öteki teklifler ve bekleyen ilgiler düşer; pencere açıksa oyuncu bugün gider. Engel varsa (oyuncunun transferi kesinleşti,
        /// alan insan kulübü sınırda) teklif düşer, false döner (bid.Response nedeni taşır).</summary>
        private bool LoanAgreed(LoanBid bid, LoanTerms terms)
        {
            var p = World.GetPlayer(bid.PlayerId); var buyer = World.GetClub(bid.BuyerClubId); var seller = World.GetClub(bid.SellerClubId);
            var today = World.Calendar.Today; var c = GameConfig.Current;
            string block = p == null || buyer == null || seller == null || p.ClubId != seller?.Id ? "The loan is off — the player has moved on." : !LoanWindowAhead() ? LoanWindowClosed : LoanBlock(p);
            if (block == null && buyer.IsHuman && World.Loans.Count(l => l.Live && l.ToClubId == buyer.Id) >= c.LoanMaxIn) block = $"{buyer.Name} already have {c.LoanMaxIn} players on loan — the limit.";
            if (block != null)
            {
                bid.Status = BidStatus.Lapsed; bid.ClosedOn = today; bid.Response = block; CloseLoanQuestion(bid);
                if (SeatHere(bid.BuyerSeat) && p != null) Post(bid.BuyerSeat, InboxKind.Transfer, $"{p.Name}: loan off", block, playerId: p.Id);
                return false;
            }
            bid.Status = BidStatus.Accepted; bid.Agreed = terms.Clone(); bid.ClosedOn = today; CloseLoanQuestion(bid);
            var start = LoanStartDate();
            var loan = new PlayerLoan { Id = World.Loans.Count + 1, PlayerId = p.Id, FromClubId = seller.Id, ToClubId = buyer.Id, BidId = bid.Id, Terms = terms.Clone(), Status = LoanStatus.Arranged, AgreedOn = today, Starts = start, Ends = LoanEndDate(terms.Duration, start) };
            World.Loans.Add(loan);
            string what = LoanAi.Describe(loan.Terms);
            bid.Response = $"Loan agreed between {seller.Name} and {buyer.Name} for {Surname(p.Name)}: {what}.";
            foreach (var o in World.LoanBids.Where(b => b.PlayerId == p.Id && b.Id != bid.Id && b.Open).ToList())
            {
                o.Status = BidStatus.Lapsed; o.ClosedOn = today; CloseLoanQuestion(o);
                if (SeatHere(o.BuyerSeat)) Post(o.BuyerSeat, InboxKind.Transfer, $"{p.Name} is going out on loan", $"**{p.Name}** is joining **{buyer.Name}** on loan; your loan offer for him is off the table.", playerId: p.Id);
            }
            LapseBids(p.Id, 0, $"{p.Name} is going out on loan", $"**{p.Name}** is joining **{buyer.Name}** on loan; your offer for him is off the table.");
            World.Interests.RemoveAll(i => i.PlayerId == p.Id);
            foreach (var o in World.Bids.Where(b => b.PlayerId == p.Id && b.Returning)) o.ReplyOn = null;
            GameLog.Event(today, $"kiralık ANLAŞMA ({seller.Name} → {buyer.Name}, {p.Name}): {what}; gidiş {loan.Starts:dd.MM.yyyy}, dönüş {loan.Ends:dd.MM.yyyy}");
            if (loan.Starts.Date <= today.Date) { StartLoan(loan); return true; }
            string when = $"when the transfer window opens on **{loan.Starts:d MMMM}**";
            if (SeatHere(seller.Seat) && seller.IsHuman) Post(seller.Seat, InboxKind.Transfer, $"{p.Name}: loan agreed with {buyer.Name}", $"**{p.Name}** joins **{buyer.Name}** on loan {when}, until **{loan.Ends:d MMMM yyyy}**: {what}.", LoanLinkKey(bid), playerId: p.Id);
            if (SeatHere(buyer.Seat) && buyer.IsHuman) Post(buyer.Seat, InboxKind.Transfer, $"{p.Name}: loan agreed with {seller.Name}", $"**{p.Name}** arrives on loan from **{seller.Name}** {when}, until **{loan.Ends:d MMMM yyyy}**: {what}.", LoanLinkKey(bid), playerId: p.Id);
            return true;
        }

        /// <summary>Kiralık başlar: oyuncu veren kulübün bütün kadrolarından çıkar, alan kulübün A takımına geçer (sözleşmesi ve maaşı veren kulüpte kalır), forma numarası verilir; teklif Completed olur.</summary>
        private void StartLoan(PlayerLoan loan)
        {
            var p = World.GetPlayer(loan.PlayerId); var from = World.GetClub(loan.FromClubId); var to = World.GetClub(loan.ToClubId); var today = World.Calendar.Today;
            var bid = GetLoanBid(loan.BidId);
            if (p == null || from == null || to == null || p.ClubId != from.Id)
            {
                loan.Status = LoanStatus.Cancelled; if (bid != null) bid.Status = BidStatus.Lapsed;
                if (p != null) foreach (var cl in new[] { from, to }) if (cl != null && cl.IsHuman && SeatHere(cl.Seat)) Post(cl.Seat, InboxKind.Transfer, $"{p.Name}: loan off", $"**{p.Name}** is no longer a {from?.Name} player — the agreed loan is off.", playerId: p.Id);
                return;
            }
            DropFromLineups(from, p);
            loan.FromYouth = from.YouthPlayerIds.Contains(p.Id);
            World.MovePlayer(p, to);
            p.TransferListed = false; p.AskingPrice = 0; p.LoanListed = false; p.OfferedOn = null; p.OfferPrice = 0; p.Number = 0;
            SquadNumbers.AssignOne(World, to, p);
            if (to.IsHuman) { to.KnownPlayerIds.Add(p.Id); to.ShortlistIds.Remove(p.Id); }
            loan.Status = LoanStatus.Active; loan.Starts = today.Date; loan.Matches = loan.Apps = loan.Starts11 = 0;
            if (bid != null) bid.Status = BidStatus.Completed;
            string what = LoanAi.Describe(loan.Terms);
            if (from.IsHuman && SeatHere(from.Seat)) Post(from.Seat, InboxKind.Transfer, $"{p.Name} joins {to.Name} on loan", $"**{p.Name}** has joined **{to.Name}** on loan until **{loan.Ends:d MMMM yyyy}**: {what}.", playerId: p.Id);
            if (to.IsHuman && SeatHere(to.Seat)) Post(to.Seat, InboxKind.Transfer, $"{p.Name} arrives on loan", $"**{p.Name}** has arrived on loan from **{from.Name}** until **{loan.Ends:d MMMM yyyy}**: {what}. Register him on the Squad › Registration page before he can play.", playerId: p.Id);
            GameLog.Event(today, $"kiralık BAŞLADI ({from.Name} → {to.Name}, {p.Name}{(loan.FromYouth ? ", U21'den" : "")}): dönüş {loan.Ends:dd.MM.yyyy}");
        }

        /// <summary>Kiralık biter (reason: "expired" süre doldu · "recalled" veren kulüp geri çağırdı · "terminated" alan kulüp erken bitirdi): süren ayın ücreti ve maaş payları gün sayısıyla kapatılır,
        /// oyuncu alan kulübün kadrolarından çıkar ve veren kulübe döner (U21'den gittiyse ve yaşı tutuyorsa U21 kadrosuna).</summary>
        private void EndLoan(PlayerLoan loan, string reason)
        {
            var p = World.GetPlayer(loan.PlayerId); var from = World.GetClub(loan.FromClubId); var to = World.GetClub(loan.ToClubId); var today = World.Calendar.Today;
            if (loan.Status != LoanStatus.Active) return;
            if (p != null && from != null && to != null && today.Day != 1) LoanSettle(loan, today.AddDays(-1).Date, closing: true, report: null);   // ayın 1'inde biten kiralığın ayı LoansMonthly'de kapanmıştır
            loan.Status = LoanStatus.Ended; loan.EndReason = reason; if (today.Date < loan.Ends.Date) loan.Ends = today.Date;
            if (p == null || from == null || to == null) return;
            if (p.ClubId == to.Id)
            {
                DropFromLineups(to, p);
                bool youth = loan.FromYouth && p.Age <= GameConfig.Current.U21MaxAge;
                if (youth) World.MoveToYouth(p, from); else World.MovePlayer(p, from);
                p.Number = 0; if (!youth) SquadNumbers.AssignOne(World, from, p);
            }
            string why = reason == "recalled" ? $"**{from.Name}** have recalled him" : reason == "terminated" ? $"**{to.Name}** have ended the loan early" : "the loan has run its course";
            string stats = $"{loan.MonthsPlayed} month{(loan.MonthsPlayed == 1 ? "" : "s")} played, {loan.MonthsUnused} unused; {loan.TotalApps} appearance{(loan.TotalApps == 1 ? "" : "s")}";
            if (from.IsHuman && SeatHere(from.Seat)) Post(from.Seat, InboxKind.Transfer, $"{p.Name} returns from {to.Name}", $"**{p.Name}** is back from his loan at **{to.Name}** — {why} ({stats}).", playerId: p.Id);
            if (to.IsHuman && SeatHere(to.Seat)) Post(to.Seat, InboxKind.Transfer, $"{p.Name} returns to {from.Name}", $"**{p.Name}** has gone back to **{from.Name}** — {why} ({stats}).", playerId: p.Id);
            GameLog.Event(today, $"kiralık BİTTİ ({to.Name} → {from.Name}, {p.Name}): {reason}; {stats}");
        }

        /// <summary>Veren kulüp geri çağırır / alan kulüp erken bitirir (LoanEndCommand).</summary>
        private CommandResult LoanEnd(int seat, LoanEndCommand cmd)
        {
            var club = World.GetHumanClub(seat); if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
            var loan = GetLoan(cmd.LoanId); if (loan == null || loan.Status != LoanStatus.Active) return CommandResult.Fail("That loan is not running.");
            var p = World.GetPlayer(loan.PlayerId); var from = World.GetClub(loan.FromClubId); var to = World.GetClub(loan.ToClubId);
            if (p == null || from == null || to == null) return CommandResult.Fail("That loan is not running.");
            string sur = Surname(p.Name);
            if (to.IsHuman && to.Seat >= 0 && to.Seat < World.HumanSeats && _matchReady[to.Seat] && to.Tactics.Any(t => t.Lineup != null && t.Lineup.SlotOf(p.Id) != "-"))
                return CommandResult.Fail(club.Id == to.Id ? MatchLockedMessage : $"{to.Name} are about to play with {sur} in their squad — try again after the match.");
            if (club.Id == loan.FromClubId)
            {
                if (!CanRecall(loan)) return CommandResult.Fail($"There is no recall clause in {sur}'s loan.");
                EndLoan(loan, "recalled");
                return CommandResult.Success($"{sur} recalled from {to.Name}.");
            }
            if (club.Id == loan.ToClubId)
            {
                if (!CanTerminate(loan)) return CommandResult.Fail($"{sur}'s loan cannot be terminated — it is in the agreement.");
                EndLoan(loan, "terminated");
                return CommandResult.Success($"{sur}'s loan ended — he returns to {from.Name}.");
            }
            return CommandResult.Fail("Not your loan.");
        }

        // =====================================================================
        // Günlük ve aylık işleyiş
        // =====================================================================
        /// <summary>Her gün: gidiş günü gelen kiralıklar başlar, süresi dolanlar biter; ayın 1'inde biten ayın hesabı (LoansMonthly); kiralık tekliflerinin yanıtları (ProcessLoanBids).</summary>
        private void LoansDaily()
        {
            var today = World.Calendar.Today;
            if (today.Day == 1 && today.AddDays(-1).Date >= World.Settings.SeasonStart.Date) LoansMonthly(today.AddDays(-1).Date);
            foreach (var l in World.Loans.Where(l => l.Status == LoanStatus.Active && l.Ends.Date <= today.Date).ToList()) EndLoan(l, "expired");
            foreach (var l in World.Loans.Where(l => l.Status == LoanStatus.Arranged && l.Starts.Date <= today.Date).ToList()) StartLoan(l);
            ProcessLoanBids();
        }

        /// <summary>Her gün: yanıt günü gelen yapay zekâ yanıtları (veren kulübün teklife, alan kulübün karşı teklife yanıtı); oyuncusu kulüpten ayrılmış ya da kiralığı / transferi kesinleşmiş açık teklifler düşer;
        /// menajeri ayrılmış / vekile bırakmış insan veren kulüpte bekleyen teklif reddedilir.</summary>
        private void ProcessLoanBids()
        {
            var today = World.Calendar.Today; bool ahead = LoanWindowAhead();
            foreach (var bid in World.LoanBids.Where(b => b.Open).ToList())
            {
                var p = World.GetPlayer(bid.PlayerId); var buyer = World.GetClub(bid.BuyerClubId); var seller = World.GetClub(bid.SellerClubId);
                if (p == null || buyer == null || seller == null || p.ClubId != bid.SellerClubId || LoanBlock(p) != null) { bid.Status = BidStatus.Lapsed; bid.ClosedOn = today; CloseLoanQuestion(bid); continue; }
                if (!ahead)
                {   // son pencere kapandı: açık kiralık teklifi düşer
                    bid.Status = BidStatus.Lapsed; bid.ClosedOn = today; bid.Response = LoanWindowClosed; CloseLoanQuestion(bid);
                    if (SeatHere(bid.BuyerSeat)) Post(bid.BuyerSeat, InboxKind.Transfer, $"{p.Name}: loan offer lapsed", $"The transfer window has closed — your loan offer for **{p.Name}** has lapsed.", playerId: p.Id);
                    continue;
                }
                if (bid.SellerSeat >= 0 && bid.SellerSeat < World.HumanSeats && (!SeatOccupied[bid.SellerSeat] || SeatAway(bid.SellerSeat)))
                {
                    if (bid.AiBuyer) { bid.Status = BidStatus.Lapsed; bid.ClosedOn = today; CloseLoanQuestion(bid); }
                    else if (bid.Status == BidStatus.Sent) { bid.Response = $"{seller.Name} are not loaning anyone out while their manager is away."; RejectLoanBid(bid, buyer, seller, p); }
                    continue;
                }
                if (bid.Status == BidStatus.Sent && bid.SellerSeat < 0 && bid.ReplyOn.HasValue && bid.ReplyOn.Value.Date <= today.Date) AiLoanReply(bid);
                else if (bid.Status == BidStatus.Countered && bid.AiBuyer && bid.ReplyOn.HasValue && bid.ReplyOn.Value.Date <= today.Date) AiLoanBuyerReply(bid);
            }
        }

        /// <summary>Pencerenin son günü akşamı (GameSession.TransferDeadlineEvening; pencere hâlâ açık): kiralık tekliflerinin bekleyen yapay zekâ yanıtları yanıt gününe bakılmadan gelir — veren kulübün teklife,
        /// alan kulübün karşı teklife yanıtı; kulüpler anlaşırsa kiralık bugün başlar (LoanAgreed → StartLoan). Yanıtı karşı teklif olan ya da menajerin yanıtını bekleyen teklif ertesi gün düşer (ProcessLoanBids).</summary>
        private void DeadlineLoanReplies()
        {
            foreach (var bid in World.LoanBids.Where(b => b.Open).ToList())
            {
                var p = World.GetPlayer(bid.PlayerId); var buyer = World.GetClub(bid.BuyerClubId); var seller = World.GetClub(bid.SellerClubId);
                if (p == null || buyer == null || seller == null || p.ClubId != bid.SellerClubId || LoanBlock(p) != null) continue;
                if (bid.SellerSeat >= 0 && bid.SellerSeat < World.HumanSeats && (!SeatOccupied[bid.SellerSeat] || SeatAway(bid.SellerSeat))) continue;
                if (bid.Status == BidStatus.Sent && bid.SellerSeat < 0) AiLoanReply(bid);
                else if (bid.Status == BidStatus.Countered && bid.AiBuyer) AiLoanBuyerReply(bid);
            }
        }

        /// <summary>Resmî maçtan sonra (hazırlık maçı sayılmaz): alan kulübü bu maçı oynayan süren kiralıkların ay sayaçları — kulübün maçı, oyuncunun oynadığı ve ilk 11'de başladığı maç.
        /// Tercih edilen mevki seçildiyse ilk 11'de başka mevkide başladığı maç oynanmış sayılmaz (sonradan girdiği maç sayılır).</summary>
        private void LoansAfterMatch(Match m, MatchReport r)
        {
            if (World.Loans.Count == 0 || m.Competition == CompetitionKind.Friendly) return;
            foreach (var l in World.Loans)
            {
                if (l.Status != LoanStatus.Active || (l.ToClubId != m.HomeClubId && l.ToClubId != m.AwayClubId)) continue;
                l.Matches++;
                var pm = r.Players.FirstOrDefault(x => x.PlayerId == l.PlayerId && x.Played); if (pm == null) continue;
                if (l.Terms.PreferredPosition >= 0 && pm.Started)
                {
                    var slot = Lineup.Slot(pm.Slot);
                    if (slot != null && slot.Prefs != null && !slot.Prefs.Contains((Position)l.Terms.PreferredPosition)) continue;
                }
                l.Apps++; l.TotalApps++; if (pm.Started) l.Starts11++;
            }
        }

        /// <summary>Bir kiralığın ay hesabı (monthEnd: ayın son günü ya da kiralığın bittiği günden önceki gün): ay "oynadı" mı, ücret, maaş payları, söz sayacı; sayaçlar sıfırlanır.
        /// Ay içinde başlayan / biten kiralıkta tutarlar gün sayısıyla orantılanır. report: insan kulüplerinin aylık kiralık raporunun satırları (koltuk → satırlar); null = yazılmaz.</summary>
        private void LoanSettle(PlayerLoan loan, DateTime monthEnd, bool closing, Dictionary<int, List<string>> report)
        {
            var p = World.GetPlayer(loan.PlayerId); var from = World.GetClub(loan.FromClubId); var to = World.GetClub(loan.ToClubId);
            if (p == null || from == null || to == null) return;
            var mStart = new DateTime(monthEnd.Year, monthEnd.Month, 1);
            var a = loan.Starts.Date > mStart ? loan.Starts.Date : mStart;
            int days = (monthEnd.Date - a).Days + 1;
            if (days <= 0) { loan.Matches = loan.Apps = loan.Starts11 = 0; return; }
            double frac = Math.Min(1.0, days / (double)DateTime.DaysInMonth(monthEnd.Year, monthEnd.Month));
            bool tracked = to.IsHuman || LoanAi.Tracked(World, to);
            bool played; int matches = loan.Matches, apps = loan.Apps, starts = loan.Starts11;
            if (tracked) played = LoanAi.MonthPlayed(loan);
            else { played = LoanAi.SimPlayed(World, loan, p, monthEnd, out int sim); loan.TotalApps += sim; apps = sim; }
            var t = loan.Terms;
            long fee = (long)Math.Round((played ? t.PlayingFee : t.UnusedFee) * frac);
            int pct = played ? t.PlayingWagePct : t.UnusedWagePct;
            long monthly = (long)Math.Round(p.Wage / 12.0 * frac), toShare = monthly * pct / 100, fromShare = monthly - toShare;
            bool aiOnly = !from.IsHuman && !to.IsHuman;   // yapay zekâ kulüpleri arasında kiralık (GameSession.AiLoansDaily): para akmaz, deftere yazılmaz
            if (aiOnly) { fee = 0; toShare = 0; fromShare = 0; }
            string month = monthEnd.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture);
            if (fee > 0)
            {
                Finance.Book(to, monthEnd, FinanceKind.LoanFees, -fee, null, $"{p.Name} (on loan from {from.Name}) · {month}");
                Finance.Book(from, monthEnd, FinanceKind.LoanFeesReceived, fee, null, $"{p.Name} (on loan at {to.Name}) · {month}");
            }
            if (toShare > 0) Finance.Book(to, monthEnd, FinanceKind.Wages, -toShare, null, $"{p.Name} (on loan, {pct}% of wages) · {month}");
            if (fromShare > 0)
            {
                if (loan.FromYouth) Finance.LogNoCash(from, monthEnd, FinanceKind.YouthSetup, -fromShare, $"{p.Name} (out on loan, {100 - pct}% of wages) · {month}");
                else Finance.Book(from, monthEnd, FinanceKind.Wages, -fromShare, null, $"{p.Name} (out on loan, {100 - pct}% of wages) · {month}");
            }
            bool promise = t.PlayingTime != LoanPlayingTime.None;
            if (played) { loan.MonthsPlayed++; loan.Missed = 0; } else { loan.MonthsUnused++; if (promise) loan.Missed++; }
            loan.Matches = loan.Apps = loan.Starts11 = 0;
            if (!aiOnly) GameLog.Event(World.Calendar.Today, $"kiralık ay hesabı ({p.Name}, {from.Name} → {to.Name}; {month}, {days} gün): {(played ? "OYNADI" : "oynamadı")}{(tracked ? $" ({apps} maç, {starts} ilk 11 / kulübün {matches} maçı)" : $" (kura; {apps} maç)")}; ücret {Money.Format(fee)}, maaş payı alan %{pct} = {Money.Format(toShare)}, veren {Money.Format(fromShare)}{(promise ? $"; söz tutulmayan ay {loan.Missed}" : "")}");
            if (report == null) return;
            string use = tracked ? (matches > 0 ? $"started {starts}, played {apps} of {matches} match{(matches == 1 ? "" : "es")}" : "no matches") : (played ? $"played ({apps} match{(apps == 1 ? "" : "es")})" : "did not play");
            string kept = !promise ? "" : played ? " — playing time as agreed" : $" — **below the agreed playing time** ({LoanAi.PlayingTimeLabel(t.PlayingTime)}; {loan.Missed} month{(loan.Missed == 1 ? "" : "s")} running)";
            if (from.IsHuman && SeatHere(from.Seat)) Line(report, from.Seat, $"- **{p.Name}** at {to.Name}: {use}{kept}; {Money.Format(fee)} fee received, they pay {pct}% of his wages.{(CanRecall(loan) && !t.Recall ? " You may **recall** him." : "")}");
            if (to.IsHuman && SeatHere(to.Seat)) Line(report, to.Seat, $"- **{p.Name}** from {from.Name}: {use}{kept}; {Money.Format(fee)} fee and {pct}% of his wages paid ({Money.Format(toShare)}).{(promise && !played && loan.Missed >= GameConfig.Current.LoanMissedMonths ? $" {from.Name} may now **recall** him." : "")}");
        }
        /// <summary>Yapay zekâ kulüpleri arasındaki kiralık mı (iki kulüp de insan değil).</summary>
        private bool AiOnlyLoan(PlayerLoan l) { var a = World.GetClub(l.FromClubId); var b = World.GetClub(l.ToClubId); return a != null && b != null && !a.IsHuman && !b.IsHuman; }
        private static void Line(Dictionary<int, List<string>> report, int seat, string line) { if (!report.TryGetValue(seat, out var l)) report[seat] = l = new List<string>(); l.Add(line); }

        /// <summary>Ayın 1'i: süren bütün kiralıkların biten ay hesabı; insan kulüplerine tek mesajda aylık kiralık raporu; sözü üst üste tutulmayan kiralıkta veren yapay zekâ kulübü oyuncuyu
        /// geri çağırabilir (LoanAi.RecallRoll).</summary>
        private void LoansMonthly(DateTime monthEnd)
        {
            var active = World.Loans.Where(l => l.Status == LoanStatus.Active).ToList(); if (active.Count == 0) return;
            var report = new Dictionary<int, List<string>>();
            int aiN = 0, aiPlayed = 0, aiUnused = 0, aiRecalled = 0;   // yapay zekâ kulüpleri arasındaki kiralıklar: günlüğe tek satır
            foreach (var l in active)
            {
                int played = l.MonthsPlayed, unused = l.MonthsUnused;
                LoanSettle(l, monthEnd, closing: false, report: report);
                if (!AiOnlyLoan(l)) continue;
                aiN++; if (l.MonthsPlayed > played) aiPlayed++; else if (l.MonthsUnused > unused) aiUnused++;
            }
            string month = monthEnd.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture);
            foreach (var kv in report.OrderBy(k => k.Key)) Post(kv.Key, InboxKind.Transfer, $"Loan report: {month}", string.Join("\n", kv.Value));
            int limit = GameConfig.Current.LoanMissedMonths;
            foreach (var l in active)
            {
                if (l.Status != LoanStatus.Active || l.Terms.PlayingTime == LoanPlayingTime.None || l.Missed < limit) continue;
                var from = World.GetClub(l.FromClubId); if (from == null || from.IsHuman) continue;   // insan veren kulüp kendisi karar verir (raporda "You may recall him")
                if (LoanAi.RecallRoll(World, l, monthEnd)) { if (AiOnlyLoan(l)) aiRecalled++; EndLoan(l, "recalled"); }
            }
            if (aiN > 0) GameLog.Event(World.Calendar.Today, $"kiralık ay hesabı — yapay zekâ kulüpleri arasında {aiN} kiralık ({month}): oynadı {aiPlayed}, oynamadı {aiUnused}, geri çağrılan {aiRecalled}");
        }

        // =====================================================================
        // Yapay zekâ kulüplerinin kiralık istekleri (insan kulüplerinin oyuncularına)
        // =====================================================================
        /// <summary>Kulüp bu oyuncuya kiralık teklifi getirebilir mi: açık / anlaşılmış kiralık teklifi yok, son teklifi kapanalı SaleRebidDays gün geçti; transfer teklifi getirebilme koşulu da tutuyor (CanBid).</summary>
        private bool CanLoanBid(Club buyer, Player p)
        {
            var today = World.Calendar.Today; int wait = GameConfig.Current.SaleRebidDays;
            if (World.LoanBids.Any(b => b.BuyerClubId == buyer.Id && b.PlayerId == p.Id && (b.Open || b.Status == BidStatus.Accepted || b.ClosedOn.HasValue && (today.Date - b.ClosedOn.Value.Date).TotalDays < wait))) return false;
            return CanBid(buyer, p);
        }

        /// <summary>
        /// Her gün: insan kulüplerinin oyuncularına kiralık ilgisi ve teklifi (menajeri olmayan / vekildeki kulübe gelmez; kiralık gelmiş, kiralığı ya da satışı anlaşılmış oyuncuya gelmez).
        ///   1) İLGİ — istenebilecek oyuncu (LoanAi.Wanted) günlük kurayı tutturursa (LoanAi.ApproachRoll; gençte olasılık kulübün gençleri arasındaki potansiyel sırasına bağlı — LoanAi.TalentOrder) onu oynatacak, benden zayıf kulüplerden sıradaki (LoanAi.Borrowers; teklif getirebilen,
        ///      bekleyen ilgisi olmayan) ilgilenmeye başlar: World.Interests (Loan = true; kadro listesinde Wnt "(Loan)"), teklif günü SaleInterestLeadDays gün sonra.
        ///   2) TEKLİF GÜNÜ GELEN İLGİLER — koşullar bugünkü durumla yeniden bakılır (uyum, zayıf kulüp, oyuncu hâlâ istenebilir, teklif getirebilir); tutuyorsa teklif açılır (OpenAiLoanBid), tutmuyorsa söner.
        /// </summary>
        private void AiLoanOffers()
        {
            if (World.Draft != null && World.Draft.Active && !World.Draft.Resolved) return;
            if (!LoanWindowAhead()) { World.Interests.RemoveAll(i => i.Loan); return; }   // son pencere kapandı: kiralık isteği gelmez
            var c = GameConfig.Current; var today = World.Calendar.Today;
            Dictionary<int, (double best, long value)> stats = null;
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s] || SeatAway(s)) continue;   // vekilde / tatilde kiralık ilgisi doğmaz
                var club = World.GetHumanClub(s); if (club == null) continue;
                var squad = World.PlayersOf(club).OrderByDescending(x => x.Ovr).ThenBy(x => x.Id).ToList();
                double myBest = club.Best11(World);
                // gençlerin yetenek sırası: istenebilir (kiralığı / satışı anlaşılmamış) gençler, potansiyele göre
                var talent = LoanAi.TalentOrder(club.PlayerIds.Concat(club.YouthPlayerIds).Select(World.GetPlayer).Where(q => q != null && LoanBlock(q) == null && LoanAi.Wanted(q, squad.FindIndex(x => x.Id == q.Id) + 1, out bool y) && y));
                foreach (var pid in club.PlayerIds.Concat(club.YouthPlayerIds).ToList())
                {
                    var p = World.GetPlayer(pid); if (p == null) continue;
                    if (LoanBlock(p) != null) { World.Interests.RemoveAll(i => i.Loan && i.PlayerId == p.Id); continue; }
                    int rank = squad.FindIndex(x => x.Id == p.Id) + 1;
                    bool wanted = LoanAi.Wanted(p, rank, out bool youth);
                    if (wanted && LoanAi.ApproachRoll(World, p, youth, youth ? talent.IndexOf(p.Id) : -1))
                        foreach (var x in LoanAi.Borrowers(World, p, myBest, stats ?? (stats = SaleAi.ClubStats(World))))
                        {
                            if (!CanLoanBid(x.club, p) || InterestOf(x.club, p) != null) continue;
                            int lead = LoanAi.InterestLead(World, p, x.club);
                            World.Interests.Add(new SaleInterest { PlayerId = p.Id, BuyerClubId = x.club.Id, SellerClubId = club.Id, Since = today, BidOn = today.AddDays(lead), Loan = true });
                            GameLog.Event(today, $"kiralık ilgisi ({x.club.Name} → {club.Name}, {p.Name}; {(youth ? "genç" : "normal")}, uyum {x.fit:0.0}): teklif günü {today.AddDays(lead):dd.MM.yyyy} ({lead} gün sonra)");
                            break;
                        }
                    foreach (var it in World.Interests.Where(i => i.Loan && i.PlayerId == p.Id && i.BidOn.Date <= today.Date).ToList())
                    {
                        World.Interests.Remove(it);
                        var buyer = World.GetClub(it.BuyerClubId); if (buyer == null) continue;
                        if (SaleAi.InterestFades(World, it)) { GameLog.Event(today, $"kiralık ilgisi söndü ({buyer.Name} → {club.Name}, {p.Name}): kulüp teklif getirmekten vazgeçti (kura)"); continue; }
                        string why = null; double fit = 0; (double best, long value) st = default;
                        if (!(stats ?? (stats = SaleAi.ClubStats(World))).TryGetValue(buyer.Id, out st)) why = "kulüp uygun değil";
                        else if ((fit = p.Ovr - st.best) < c.LoanFitLow || fit > c.LoanFitHigh || st.best > myBest - c.LoanLowerGap) why = "uyum tutmuyor";
                        else if (!wanted) why = "oyuncu artık ilk 11'de";
                        else if (!CanLoanBid(buyer, p)) why = "teklif getiremez (açık teklif ya da bekleme süresi)";
                        if (why != null) { GameLog.Event(today, $"kiralık ilgisi söndü ({buyer.Name} → {club.Name}, {p.Name}): {why}"); continue; }
                        OpenAiLoanBid(buyer, club, p, fit);
                    }
                }
            }
        }

        /// <summary>Yapay zekâ kulübünün kiralık teklifini açar: şartlar LoanAi.BuildOffer (gizli tavan ve yükseltme hakkı teklife yazılır); veren insan kulübüne yanıt zorunlu soru.</summary>
        private void OpenAiLoanBid(Club buyer, Club seller, Player p, double fit)
        {
            var today = World.Calendar.Today;
            var bid = new LoanBid { Id = World.LoanBids.Count + 1, PlayerId = p.Id, BuyerClubId = buyer.Id, SellerClubId = seller.Id, BuyerSeat = -1, SellerSeat = seller.Seat, Opened = today, Round = 1, Status = BidStatus.Sent };
            bid.Offer = LoanAi.BuildOffer(World, bid, p, buyer, seller, fit);
            bid.AddStep(today, buyer.Id, bid.Offer, bid.Final);   // teklif geçmişi
            bool firstBid = !World.LoanBids.Any(b => b.PlayerId == p.Id && b.BuyerClubId == buyer.Id && b.SellerClubId == seller.Id);
            World.LoanBids.Add(bid);
            if (firstBid) Rumour(p, buyer, seller, loan: true, talks: false, null);   // kulübün bu oyuncuya ilk kiralık teklifi: sızabilir
            GameLog.Event(today, $"kiralık teklifi — yapay zekâ ({buyer.Name} → {seller.Name}, {p.Name}; uyum {fit:0.0}): {LoanAi.Describe(bid.Offer)}; aylık paket {Money.Format(LoanAi.Cost(bid.Offer, p))}, tavan {Money.Format(bid.Ceiling)}, yükseltme hakkı {bid.MaxRounds}");
            AskLoanBid(bid, buyer, seller, p, raised: false);
        }

        /// <summary>Alan yapay zekâ kulübünün karşı teklife yanıtı (LoanAi.Reply): kabul → kiralık kurulur; yükseltme → yeni teklif, veren kulübe yeniden yanıt zorunlu soru (son teklifse yalnız kabul ya da ret);
        /// çekilme → teklif kapanır, veren kulübe mesaj.</summary>
        private void AiLoanBuyerReply(LoanBid bid)
        {
            var p = World.GetPlayer(bid.PlayerId); var buyer = World.GetClub(bid.BuyerClubId); var seller = World.GetClub(bid.SellerClubId); var today = World.Calendar.Today;
            if (p == null || buyer == null || seller == null) { bid.Status = BidStatus.Lapsed; bid.ClosedOn = today; return; }
            var reply = LoanAi.Reply(World, bid);
            GameLog.Event(today, $"kiralık — yapay zekâ alıcının yanıtı ({buyer.Name}, {p.Name}): {reply}; karşı teklifin aylık paketi {Money.Format(LoanAi.Cost(bid.Counter, p))}, tavan {Money.Format(bid.Ceiling)}, tur {bid.Round}/{bid.MaxRounds + 1}");
            switch (reply)
            {
                case SaleReply.Accept:
                    LoanAgreed(bid, bid.Counter);
                    break;
                case SaleReply.Raise:
                    bid.Status = BidStatus.Sent; bid.ReplyOn = null; bid.Counter = null;
                    bid.Response = $"{buyer.Name} come back with {(bid.Final ? "their final offer" : "an improved offer")} for {Surname(p.Name)}: {LoanAi.Describe(bid.Offer)}.";
                    AskLoanBid(bid, buyer, seller, p, raised: true);
                    break;
                default:
                    bid.Status = BidStatus.Withdrawn; bid.ClosedOn = today; bid.Response = $"{buyer.Name} cannot meet your terms for {Surname(p.Name)} and have pulled out.";
                    if (SeatHere(bid.SellerSeat)) Post(bid.SellerSeat, InboxKind.Transfer, $"{buyer.Name} pull out of the loan talks for {p.Name}", $"**{buyer.Name}** cannot meet your terms for **{p.Name}** and have withdrawn their loan offer.", LoanLinkKey(bid), playerId: p.Id);
                    break;
            }
        }
    }
}
