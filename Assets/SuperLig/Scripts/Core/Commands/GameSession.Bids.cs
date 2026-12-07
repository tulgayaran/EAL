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
    /// Kulübe transfer teklifi (FM düzeni; tasarım §9 "Transfer teklifi — kulüple görüşme"): teklif, yapay zekâ / insan satıcının yanıtı, karşı teklif, kulüple anlaşma → oyuncuyla sözleşme görüşmesi
    /// (TransferDeal.BidId; ContractOffer — GameSession.Contracts.cs), tamamlanan transferin yükümlülükleri (taksit, koşullu ödeme, satış payı, geri alma hakkı, maaş katkısı).
    /// </summary>
    public sealed partial class GameSession
    {
        public const string AskBid = "bid:";
        /// <summary>Sözleşme sorusu (ActionKey "contract:&lt;teklif id&gt;"): kulüple anlaşıldıktan 1–2 gün sonra oyuncunun menajeri gelir — yanıt zorunlu; sözleşme sayfasında
        /// (ContractOfferPage) görüşülür, görüşme bitince (anlaşma, kopma, çekilme) mesaj kendiliğinden kapanır.</summary>
        public const string AskContract = "contract:";
        /// <summary>Teklif bağlantısı anahtarı (InboxMessage.MatchKey "bidlink:&lt;id&gt;"): arayüz mesajın altına teklif sayfasını açan düğmeyi koyar (karşı teklif, kabul, ret).</summary>
        public const string BidLinkPrefix = "bidlink:";
        public static string BidLinkKey(TransferBid bid) => bid == null ? null : BidLinkPrefix + bid.Id;

        public TransferBid GetBid(int id) => World.Bids.FirstOrDefault(b => b.Id == id);
        /// <summary>Kulübün bu oyuncu için son teklifi (açık olan öncelikli).</summary>
        public TransferBid BidFor(int buyerClubId, int playerId) => World.Bids.LastOrDefault(b => b.BuyerClubId == buyerClubId && b.PlayerId == playerId && b.Open)
                                                                    ?? World.Bids.LastOrDefault(b => b.BuyerClubId == buyerClubId && b.PlayerId == playerId);
        /// <summary>İnsan satıcının yanıtını bekleyen teklifler.</summary>
        public IEnumerable<TransferBid> IncomingBids(int seat) => World.Bids.Where(b => b.SellerSeat == seat && b.Status == BidStatus.Sent);
        /// <summary>Oyuncu için yapılmış teklif sayısı ve açık teklifi olan kulüp sayısı (teklif sayfasındaki Bids Made / Clubs Interested).</summary>
        public int BidsMade(int playerId) => World.Bids.Count(b => b.PlayerId == playerId);
        public int ClubsInterested(int playerId) => World.Bids.Where(b => b.PlayerId == playerId && b.Open).Select(b => b.BuyerClubId).Distinct().Count();

        /// <summary>Teklif (yeni ya da karşı teklife yeniden) ve karşı teklifi kabul. Teklif transfer bütçesiyle sınırlı değildir (menajer satış bekliyor olabilir):
        /// garanti bonservis (peşin + taksitler) oyuncu sözleşmeyi imzalarken bütçeye sığmalıdır ve o an ayrılır (ContractOffer).</summary>
        private CommandResult MakeBid(int seat, TransferBidCommand cmd)
        {
            var club = World.GetHumanClub(seat); if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
            if (World.Draft != null && World.Draft.Active && !World.Draft.Resolved) return CommandResult.Fail("Offers open when the draft is over.");
            var p = World.GetPlayer(cmd.PlayerId); if (p == null) return CommandResult.Fail("player not found");
            string sur = Surname(p.Name);
            if (p.Retired) return CommandResult.Fail($"{sur} has retired.");
            if (p.Retiring) return CommandResult.Fail($"{sur} is retiring at the end of the season.");   // emeklilik: bırakacak oyuncu için teklif yapılmaz
            if (p.ClubId == club.Id) return CommandResult.Fail($"{sur} is already your player.");
            if (!p.ClubId.HasValue) return CommandResult.Fail($"{sur} is a free agent — talk to the player directly.");
            { var ln = World.LoanLive(p.Id); if (ln != null) return CommandResult.Fail(ln.Status == LoanStatus.Active ? $"{sur} is on loan at {World.GetClub(ln.ToClubId)?.Name} until {ln.Ends:d MMMM} — no offers can be made for him." : $"{sur} has agreed to join {World.GetClub(ln.ToClubId)?.Name} on loan — no offers can be made for him."); }
            if (World.LoanBids.Any(b => b.BuyerClubId == club.Id && b.PlayerId == p.Id && b.Open)) return CommandResult.Fail($"You have a loan offer in for {sur} — withdraw it first.");
            var seller = World.GetClub(p.ClubId.Value);
            if (DraftGenerator.StarLocked(World, p)) return CommandResult.Fail($"{sur} is a superstar — out of reach in your first season.");
            if (club.RefusedPlayerIds.Contains(p.Id)) return CommandResult.Fail($"{sur} will not talk to you again this season.");   // menajeri masadan kalktı ya da transferi onay adımında iptal edildi
            var other = World.Deals.FirstOrDefault(d => d.PlayerId == p.Id && d.Seat != seat && d.Bound);   // oyuncu başka kulübe bağlandı (seçti / onaylandı); imzalı ama seçilmemiş anlaşma engel değildir
            if (other != null) return CommandResult.Fail($"{sur} has already agreed to join {World.GetClub(other.BuyerClubId)?.Name}.");
            var mine = World.Deals.LastOrDefault(d => !d.Sale && d.Seat == seat && d.PlayerId == p.Id && d.Active && (d.BidId != 0 || d.Status == DealStatus.Agreed));   // kulüple anlaşılmış (ya da imzalanmış) görüşme sürerken yeni teklif yok
            if (mine != null) return CommandResult.Fail(mine.Status == DealStatus.Agreed ? (mine.Confirmed ? "Already agreed — he joins when the window opens." : "Contract agreed — the transfer awaits your confirmation.") : $"You have agreed a fee with {seller.Name} — finish the contract talks with {sur}.");
            if (World.Bids.Any(b => b.BuyerClubId == club.Id && b.PlayerId == p.Id && b.Status == BidStatus.Accepted && b.TalksOn.HasValue))   // kulüple anlaşıldı, menajeri henüz gelmedi
                return CommandResult.Fail($"You have agreed a fee with {seller.Name} — {sur}'s agent will be in touch to discuss terms.");
            var today = World.Calendar.Today;
            var bid = World.Bids.LastOrDefault(b => b.BuyerClubId == club.Id && b.PlayerId == p.Id && b.Open);
            if (bid != null && bid.SellerClubId != seller.Id) { bid.Status = BidStatus.Lapsed; bid.ClosedOn = today; bid = null; }

            if (cmd.AcceptCounter)
            {
                if (bid == null || bid.Status != BidStatus.Countered || bid.Counter == null) return CommandResult.Fail("There is no counter-offer to accept.");
                { string xe = ExchangeCheck(club, seller, bid.Counter, p, bid.Id); if (xe != null) return CommandResult.Fail(xe); }   // takas: karşı teklifteki oyuncularım hâlâ uygun mu
                BidAgreed(bid, bid.Counter);   // kurul bakar; sonuç (kulüple anlaşma ya da kurul engeli) gelen kutusuna mesaj olarak gelir
                return CommandResult.Success($"You accepted {seller.Name}'s terms for {sur}.");
            }

            string err = TransferAi.Normalize(cmd.Terms); if (err != null) return CommandResult.Fail(err);
            err = ExchangeCheck(club, seller, cmd.Terms, p, bid?.Id ?? 0); if (err != null) return CommandResult.Fail(err);   // takas oyuncuları: benim oyuncularım, uygun, başka işte değil
            var terms = cmd.Terms.Clone();
            if (bid == null)
            {
                var prev = World.Bids.LastOrDefault(b => b.BuyerClubId == club.Id && b.PlayerId == p.Id && b.SellerClubId == seller.Id);   // bu kulübe bu oyuncu için önceki teklifim
                bid = new TransferBid { Id = World.Bids.Count + 1, PlayerId = p.Id, BuyerClubId = club.Id, SellerClubId = seller.Id, BuyerSeat = seat, SellerSeat = seller.IsHuman ? seller.Seat : -1, Opened = today, Round = 1, Offer = terms, Status = BidStatus.Sent };
                // Kulüp görüşmeye girmeden reddettiyse, son kuranın çekildiği teklifimi en az TransferRedrawRaise (değerin yüzdesi) kadar aşan teklif yeni kuralarla baştan değerlendirilir;
                // aşmıyorsa aynı kuralar — aynı yanıt. Kulüp bir kez görüşmeye girdiyse (fiyat söyledi) kuralar değişmez: fiyatı sabittir, yeniden "satılık değil" demez.
                long worth = TransferAi.Worth(World, bid, p, terms);
                if (prev != null)
                {
                    bool redraw = !prev.Talked && prev.Status == BidStatus.Rejected && worth >= prev.DrawBase + TransferAi.RedrawRaise(World, prev, p);
                    bid.Talked = prev.Talked; bid.Draw = redraw ? prev.Draw + 1 : prev.Draw; bid.DrawBase = redraw ? worth : prev.DrawBase;
                }
                else bid.DrawBase = worth;
                World.Bids.Add(bid);
                if (prev == null) Rumour(p, club, seller, loan: false, talks: false, terms);   // bu oyuncuya bu kulüpten ilk teklifim: sızabilir
            }
            else
            {
                if (bid.Status == BidStatus.Sent) return CommandResult.Fail($"{seller.Name} have not answered yet — wait for their reply or withdraw the offer.");
                if (bid.Final && bid.Counter != null) return CommandResult.Fail($"{seller.Name}'s offer is final — accept it or withdraw.");
                bid.Previous = bid.Counter ?? bid.Offer; bid.Offer = terms; bid.Round++; bid.Status = BidStatus.Sent;
            }
            bid.AddStep(today, club.Id, terms);   // teklif geçmişi
            GameLog.Event(today, $"transfer teklifi ({club.Name} → {seller.Name}, {p.Name}; tur {bid.Round}): {TransferAi.Describe(terms)}; değer {Money.Format(p.Value)}; kura sırası {bid.Draw} (tabanı {Money.Format(bid.DrawBase)})");
            return SendBid(bid, club, seller, p);
        }

        /// <summary>Teklifi satıcıya ulaştırır: oyuncunun serbest kalma bedelini (sözleşme maddesi) ya da alıcının geri alma hakkını karşılayan teklif hemen kabul — satan kulüp reddedemez —;
        /// insan satıcıya yanıt zorunlu soru; yapay zekâ TransferReplyDays gün sonra yanıtlar (0 = aynı gün).
        /// Komutun sonucu yalnız "Offer sent" der: yanıt — aynı gün gelse de — alıcının gelen kutusuna mesaj olarak düşer.</summary>
        /// <summary>TRANSFER SÖYLENTİSİ (karar: insan kulübünün transfer hareketi arada dışarı sızar). İnsan kulübünün alıcı ya da satıcı olduğu transfer / kiralık girişimi — oyuncu + alan kulüp + veren kulüp,
        /// sezon başına tek kura — GameConfig.TransferRumourPct olasılıkla (%; girişim başına aralıktan çekilir) sızar: oturan BÜTÜN menajerlere "Transfer rumours" mesajı (Press). Sızan girişimin
        /// TransferRumourOfferPct yüzdesi DOĞRUDAN TEKLİF olarak sızar — ilk teklif verildiği gün, garanti bonservisiyle ("have offered €X for …"); kalanı GÖRÜŞME olarak — kulüpler ilk kez pazarlığa
        /// girdiğinde (ilk karşı teklif) ya da teklif karşı teklifsiz kabul edildiğinde ("are in talks to sign … from …"; RumourTalks). Kiralıkta tek an vardır: ilk teklif (iki metinden biri).
        /// Girişim başına en çok bir mesaj; kura deterministiktir (her makinede aynı).</summary>
        private void Rumour(Player p, Club buyer, Club seller, bool loan, bool talks, BidTerms offer)
        {
            if (p == null || buyer == null || seller == null || !buyer.IsHuman && !seller.IsHuman) return;
            var c = GameConfig.Current;
            long s = MoraleModel.Salt(MoraleModel.Salt(World.Settings.Seed, 0x7A11, p.Id, buyer.Id), seller.Id, World.Calendar.Season, loan ? 1 : 0);
            if (MoraleModel.Unit(MoraleModel.Salt(s, 1)) * 100.0 >= MoraleModel.PickD(c.TransferRumourPct, MoraleModel.Salt(s, 2), 0)) return;   // sızmadı
            bool direct = MoraleModel.Unit(MoraleModel.Salt(s, 3)) * 100.0 < c.TransferRumourOfferPct;
            if (!loan && direct == talks) return;   // transferde teklif sızıntısı teklif anında, görüşme sızıntısı görüşme başlayınca çıkar
            long amount = offer?.Guaranteed ?? 0;
            string body = loan ? (direct ? $"**{buyer.Name}** have made a loan offer for **{p.Name}** of **{seller.Name}**." : $"**{buyer.Name}** are in talks to take **{p.Name}** on loan from **{seller.Name}**.")
                : direct ? (amount > 0 ? $"**{buyer.Name}** have offered **{Money.Format(amount)}** for **{p.Name}** of **{seller.Name}**." : $"**{buyer.Name}** have made an offer for **{p.Name}** of **{seller.Name}**.")
                : $"**{buyer.Name}** are in talks to sign **{p.Name}** from **{seller.Name}**.";
            for (int seat = 0; seat < World.HumanSeats; seat++) if (SeatOccupied[seat]) Post(seat, InboxKind.Press, $"Transfer rumours: {p.Name}", body, playerId: p.Id);
            GameLog.Event(World.Calendar.Today, $"transfer söylentisi ({buyer.Name} → {seller.Name}, {p.Name}; {(loan ? "kiralık" : "transfer")}, {(direct ? "teklif" : "görüşme")}): herkese mesaj");
        }

        /// <summary>Görüşme söylentisinin anı: bu girişimde kulüpler İLK KEZ pazarlığa giriyor (teklifin ilk turu; aynı oyuncu + alıcı + satıcının önceki tekliflerinde karşı teklif ya da anlaşma yok).</summary>
        private void RumourTalks(TransferBid bid, Player p, Club buyer, Club seller)
        {
            if (bid.Round != 1) return;
            if (World.Bids.Any(b => b != bid && b.PlayerId == bid.PlayerId && b.BuyerClubId == bid.BuyerClubId && b.SellerClubId == bid.SellerClubId && (b.Counter != null || b.Agreed != null))) return;
            Rumour(p, buyer, seller, loan: false, talks: true, null);
        }

        /// <summary>İMZA HABERİ (GameConfig.TransferSigningNews; Tasarım §9): transfer imzalandı (menajer onayladı — alımda ConfirmTransfer, satışta ConfirmSale; tek bedelli satış teklifinin kabulü) —
        /// imza günü bitince, yani ertesi gün (PostOn: ileri tarihli mesaj, gün ilerleyince görünür), oturan bütün menajerlerin gelen kutusuna haber düşer: alan kulüp, oyuncu, geldiği kulüp
        /// (serbest oyuncuda yok), bonservis (TransferNews.FeeOf — Transfer News sekmesindeki tutar) ve oyuncu pencere açılışını bekliyorsa katılacağı gün. Onay anında düşen transfer
        /// (oyuncu kulüp değiştirmiş — Cancelled) haber olmaz. Kiralıklar haber olmaz.</summary>
        private void SigningNews(TransferDeal deal)
        {
            if (!GameConfig.Current.TransferSigningNews || deal == null || deal.Status == DealStatus.Cancelled) return;
            var p = World.GetPlayer(deal.PlayerId); var buyer = World.GetClub(deal.BuyerClubId); if (p == null || buyer == null) return;
            var seller = deal.SellerClubId.HasValue ? World.GetClub(deal.SellerClubId.Value) : null;
            var today = World.Calendar.Today.Date; long fee = TransferNews.FeeOf(World, deal);
            string from = seller != null ? $" from **{seller.Name}**" : "";
            string price = fee > 0 ? $" for **{Money.Format(fee)}**" : seller != null ? " on a free transfer" : " as a free agent";
            {   // takas: bacakta "… takasının parçası", ana teklifte bonservise ek olarak verilen oyuncular
                var sb = deal.BidId != 0 ? GetBid(deal.BidId) : null; int parent = ExchangeParentId(sb);
                if (parent != 0) price = $" as part of the exchange for **{World.GetPlayer(GetBid(parent)?.PlayerId ?? 0)?.Name}**";
                else if (sb?.Agreed != null && sb.Agreed.HasExchange)
                {
                    string given = string.Join(" and ", sb.Agreed.ExchangeIds.Select(i => "**" + World.GetPlayer(i)?.Name + "**"));
                    price = fee > 0 ? $" for **{Money.Format(fee)}** plus {given}" : $" in exchange for {given}";
                }
            }
            string joins = deal.Status != DealStatus.Completed && deal.CompletesOn.HasValue && deal.CompletesOn.Value.Date > today ? $" He joins on {deal.CompletesOn.Value.ToString("d MMMM", GameConfig.Culture)}." : "";
            string body = $"**{buyer.Name}** have signed **{p.Name}**{from}{price}.{joins}";
            for (int seat = 0; seat < World.HumanSeats; seat++) if (SeatOccupied[seat]) PostOn(seat, today.AddDays(1), InboxKind.Press, $"{buyer.Name} sign {p.Name}", body, playerId: p.Id);
            GameLog.Event(World.Calendar.Today, $"imza haberi ({buyer.Name} ← {p.Name}, {seller?.Name ?? "serbest"}; {Money.Format(fee)}): yarın herkese mesaj");
        }

        private CommandResult SendBid(TransferBid bid, Club buyer, Club seller, Player p)
        {
            var today = World.Calendar.Today; string sur = Surname(p.Name);
            var bb = World.Obligations.FirstOrDefault(o => !o.Done && o.Kind == BidItemKind.BuyBack && o.PlayerId == p.Id && o.PayeeClubId == buyer.Id && o.PayerClubId == seller.Id);
            if (bb != null && bid.Offer.Fee >= bb.Amount)
            {
                if (BidAgreed(bid, bid.Offer)) bid.Response = $"Buy-back clause triggered: {seller.Name} must accept {Money.Format(bid.Offer.Fee)} for {sur}.";
                return CommandResult.Success($"Offer sent to {seller.Name}.");
            }
            var rc = p.Clause(ContractItemKind.ReleaseClause);   // serbest kalma bedeli: peşin bonservisi bedeli karşılayan teklif reddedilemez
            if (rc != null && bid.Offer.Fee >= rc.Amount)
            {
                GameLog.Event(today, $"serbest kalma bedeli ({p.Name}, {seller.Name}): {Money.Format(rc.Amount)} — {buyer.Name} {Money.Format(bid.Offer.Fee)} ile karşıladı");
                if (BidAgreed(bid, bid.Offer, releaseClause: true)) bid.Response = $"Release clause met: {seller.Name} cannot refuse {Money.Format(bid.Offer.Fee)} for {sur}.";
                return CommandResult.Success($"Offer sent to {seller.Name}.");
            }
            if (seller.IsHuman)
            {
                bid.ReplyOn = null;
                if (seller.Seat < 0 || !SeatOccupied[seller.Seat] || SeatAway(seller.Seat))   // menajer yok / vekilde / tatilde: öbür menajere oyuncu satılmaz
                {
                    bid.Response = $"{seller.Name} are not selling anyone while their manager is away.";
                    RejectBid(bid, buyer, seller, p);
                    return CommandResult.Success($"Offer sent to {seller.Name}.");
                }
                Ask(seller.Seat, InboxKind.Transfer, $"Offer for {p.Name} from {buyer.Name}",
                    $"**{buyer.Name}** have made an offer for **{p.Name}** ({PositionFormat.Fm(p.Position, p.AltPositions)}, {p.Age}; market value {Money.Format(p.Value)}): **{TransferAi.Describe(bid.Offer)}**.",
                    AskBid + bid.Id, playerId: p.Id);
                return CommandResult.Success($"Offer sent to {seller.Name} — {(string.IsNullOrEmpty(seller.ManagerName) ? "their manager" : seller.ManagerName)} has to answer it.");
            }
            if (DeadlineDay)   // pencerenin son günü: yanıt bu akşam gelir (TransferDeadlineEvening) — transfer bu pencereye yetişmez; anlaşılırsa oyuncu sıradaki açılışta katılır
            {
                bid.ReplyOn = today;
                return CommandResult.Success($"Offer sent to {seller.Name} — too late for this window: if a deal is agreed, {sur} joins on {NextWindowOpening().ToString("d MMMM", GameConfig.Culture)}.");
            }
            int delay = TransferAi.ReplyDelay(World, bid);
            bid.ReplyOn = today.AddDays(delay);
            if (delay == 0) AiBidReply(bid);   // aynı gün yanıt: o da gelen kutusuna mesaj olarak gelir (komutun sonucu yanıtı söylemez)
            return CommandResult.Success($"Offer sent to {seller.Name}.");
        }

        /// <summary>Yapay zekâ satıcının yanıtı (Sim.TransferAi.Decide): kabul → kurul denetimi ve kulüple anlaşma; ret → teklif kapanır (bekleme yok); karşı teklif → alıcının yanıtı beklenir.
        /// Yanıt her zaman alıcının gelen kutusuna mesaj olarak gelir (teklif sayfasını açan düğmeyle), aynı gün verilse de.</summary>
        private void AiBidReply(TransferBid bid)
        {
            var today = World.Calendar.Today;
            var p = World.GetPlayer(bid.PlayerId); var buyer = World.GetClub(bid.BuyerClubId); var seller = World.GetClub(bid.SellerClubId);
            if (p == null || buyer == null || seller == null || p.ClubId != seller.Id) { bid.Status = BidStatus.Lapsed; bid.ClosedOn = today; return; }
            var reply = TransferAi.Decide(World, bid);
            bool seat = bid.BuyerSeat >= 0 && bid.BuyerSeat < World.HumanSeats && SeatOccupied[bid.BuyerSeat];
            GameLog.Event(today, $"transfer teklifine yanıt ({seller.Name} → {buyer.Name}, {p.Name}; tur {bid.Round}): {reply} — yer {TransferAi.StandingLabel((SquadStanding)bid.Standing)}{(TransferAi.Relaxed(World, bid) ? " (sınır zarı tuttu)" : "")}, güç farkı indirimi %{TransferAi.StrengthCut(World, bid) * 100:0}, istenen {Money.Format(bid.Ask)} (açılış {Money.Format(bid.OpenAsk)}, taban {Money.Format(bid.AskFloor)}), teklifin değeri {Money.Format(TransferAi.ValueOf(World, bid, p, bid.Offer))}{(reply == BidReply.Counter ? "; karşı teklif " + TransferAi.Describe(bid.Counter) + (bid.Final ? " [son]" : "") : "")}");
            switch (reply)
            {
                case BidReply.Accept: BidAgreed(bid, bid.Offer); break;
                case BidReply.Reject: RejectBid(bid, buyer, seller, p); break;
                default:
                    bid.Previous = bid.Offer; bid.Status = BidStatus.Countered;
                    RumourTalks(bid, p, buyer, seller);
                    if (seat) Post(bid.BuyerSeat, InboxKind.Transfer, $"{seller.Name} negotiate over {p.Name}", bid.Response, BidLinkKey(bid), playerId: p.Id);
                    break;
            }
        }

        /// <summary>Ret: teklif kapanır. Bekleme süresi yoktur — alıcı hemen yeni teklif yapabilir (yeterince yüksek değilse aynı yanıtı alır; kulüp görüşmeye girmeden reddettiyse en az TransferRedrawRaise kadar yüksek teklif
        /// yeni kuralarla değerlendirilir; MakeBid, Sim.TransferAi).</summary>
        private void RejectBid(TransferBid bid, Club buyer, Club seller, Player p)
        {
            var today = World.Calendar.Today;
            bid.Status = BidStatus.Rejected; bid.ClosedOn = today;
            CloseBidQuestion(bid);
            if (bid.BuyerSeat >= 0 && bid.BuyerSeat < World.HumanSeats && SeatOccupied[bid.BuyerSeat])
                Post(bid.BuyerSeat, InboxKind.Transfer, $"{seller.Name} reject your offer for {p.Name}", bid.Response, BidLinkKey(bid), playerId: p.Id);
        }

        /// <summary>
        /// KURUL DENETİMİ — satan kulüp kabul edince alıcı kulübün kurulu transferi onaylar ya da engeller (teklif transfer bütçesiyle sınırlı olmadığı için uçuk anlaşmayı kurul durdurur).
        /// Teklifin tutarı = peşin + taksitler + koşullu ödemelerin en çoğu (maddeler sayılmaz). İki sınırdan biri aşılırsa engel:
        ///   1) DEĞER: tutar, oyuncunun alıcının gördüğü değerinin (değer aralığının ortası) TransferBoardValueLimit katını aşıyor — tutar TransferBoardValueFloor'un altındaysa bakılmaz (ucuz oyuncuda kat anlamsız);
        ///   2) PARA: tutar, (transfer bütçesi + anlaşılmış ama parası gelmemiş satışların bonservisi + kasanın TransferBoardCashPct yüzdesi) × TransferBoardFundsMultiple'ı aşıyor.
        /// Katsayılar aralıktan, alıcı kulüp + oyuncu başına deterministik kurayla çekilir: aynı anlaşma yine engellenir, daha düşüğü geçebilir; para sınırı bütçe ve kasa değiştikçe değişir.
        /// Dönüş: engel sebebi (1 değer · 2 para) ya da 0.
        /// </summary>
        private int BoardVerdict(Club buyer, Player p, BidTerms terms, out long total)
        {
            var c = GameConfig.Current;
            total = terms.Guaranteed + terms.ConditionalMax;
            long seed = MoraleModel.Salt(World.Settings.Seed, 0xB0A2D, buyer.Id, p.Id);
            long value = Knowledge.ValueEstimate(World, buyer, p);
            double floor = MoraleModel.PickD(c.TransferBoardValueFloor, MoraleModel.Salt(seed, 1), 0);
            double valueLimit = value * MoraleModel.PickD(c.TransferBoardValueLimit, MoraleModel.Salt(seed, 2), 3.0);
            // kesinleşmiş, parası henüz gelmemiş satışlar: yapay zekâ kulübüne onayladığım satış (peşin bonservis) + insan alıcısının onayladığı transferler (peşin kısım)
            long pending = World.Deals.Where(d => d.Sale && d.Seat == buyer.Seat && d.Status == DealStatus.Agreed && d.CompletesOn.HasValue).Sum(d => d.Fee)
                         + World.Bids.Where(b => b.SellerClubId == buyer.Id && b.Status == BidStatus.Accepted && b.Agreed != null && World.Deals.Any(d => !d.Sale && d.BidId == b.Id && d.Status == DealStatus.Agreed && d.Confirmed)).Sum(b => b.Agreed.Fee);
            double cash = Math.Max(0, buyer.Balance) * MoraleModel.PickD(c.TransferBoardCashPct, MoraleModel.Salt(seed, 3), 10) / 100.0;
            double fundsLimit = (buyer.TransferBudget + pending + cash) * MoraleModel.PickD(c.TransferBoardFundsMultiple, MoraleModel.Salt(seed, 4), 4.0);
            long swap = terms.ExchangeIds.Select(World.GetPlayer).Where(x => x != null).Sum(x => x.Value);   // takas oyuncularının değeri: "değerinin çok üstünde" denetimine girer, para denetimine girmez
            int verdict = total + swap > floor && total + swap > valueLimit ? 1 : total > fundsLimit ? 2 : 0;
            if (verdict == 1) total += swap;
            GameLog.Event(World.Calendar.Today, $"kurul denetimi ({buyer.Name}, {p.Name}): tutar {Money.Format(total)} · değer sınırı {Money.Format((long)valueLimit)} (değer {Money.Format(value)}; {Money.Format((long)floor)} altına bakılmaz) · para sınırı {Money.Format((long)fundsLimit)} (bütçe {Money.Format(buyer.TransferBudget)} + bekleyen satış {Money.Format(pending)} + kasadan {Money.Format((long)cash)}) → {(verdict == 0 ? "onay" : verdict == 1 ? "ENGEL (değer)" : "ENGEL (para)")}");
            return verdict;
        }

        /// <summary>Kulüple anlaşma: önce alıcının kurulu bakar (BoardVerdict) — engellerse teklif Blocked olur (false döner). Onaylarsa şartlar kesinleşir; oyuncuyla sözleşme görüşmesi
        /// TransferContractDelayDays gün sonra açılır (TalksOn → OpenContractTalks: yanıt zorunlu mesaj, bonservis sabit). Transfer bütçesi oyuncu imzalayınca ayrılır.</summary>
        private bool BidAgreed(TransferBid bid, BidTerms terms, bool releaseClause = false)
        {
            var today = World.Calendar.Today;
            var p = World.GetPlayer(bid.PlayerId); var buyer = World.GetClub(bid.BuyerClubId); var seller = World.GetClub(bid.SellerClubId);
            int verdict = BoardVerdict(buyer, p, terms, out long total);
            if (verdict != 0)
            {
                bid.Status = BidStatus.Blocked; bid.ClosedOn = today;
                CloseBidQuestion(bid);
                bid.Response = verdict == 1 ? $"Your board has blocked the transfer of {p.Name}: {Money.Format(total)} is far beyond his value."
                                            : $"Your board has blocked the transfer of {p.Name}: the club cannot afford a {Money.Format(total)} deal.";
                if (bid.BuyerSeat >= 0 && bid.BuyerSeat < World.HumanSeats && SeatOccupied[bid.BuyerSeat])
                    Post(bid.BuyerSeat, InboxKind.Transfer, $"Board blocks the {p.Name} transfer", $"**{seller.Name}** accepted your offer for **{p.Name}**, but {(verdict == 1 ? $"your board has blocked the transfer: **{Money.Format(total)}** is far beyond his value." : $"your board has blocked the transfer: the club cannot afford a **{Money.Format(total)}** deal.")}", BidLinkKey(bid), playerId: p.Id);
                if (bid.SellerSeat >= 0 && bid.SellerSeat < World.HumanSeats && SeatOccupied[bid.SellerSeat])
                    Post(bid.SellerSeat, InboxKind.Transfer, $"{p.Name} stays: {buyer.Name}'s board blocks the deal", $"**{buyer.Name}**'s board has blocked their transfer of **{p.Name}** — he stays.", playerId: p.Id);
                return false;
            }
            string exWhy = ExchangeBlocker(bid, terms);   // takas: takas oyuncusu artık yok ya da satan kulübe gitmek istemiyor — anlaşma kurulmaz
            if (exWhy != null)
            {
                bid.Status = BidStatus.Refused; bid.ClosedOn = today; CloseBidQuestion(bid);
                bid.Response = exWhy + " The exchange is off.";
                if (bid.BuyerSeat >= 0 && bid.BuyerSeat < World.HumanSeats && SeatOccupied[bid.BuyerSeat])
                    Post(bid.BuyerSeat, InboxKind.Transfer, $"Exchange deal off: {p.Name}", $"**{seller.Name}** accepted your offer for **{p.Name}**, but {exWhy} The exchange is off.", BidLinkKey(bid), playerId: p.Id);
                if (bid.SellerSeat >= 0 && bid.SellerSeat < World.HumanSeats && SeatOccupied[bid.SellerSeat])
                    Post(bid.SellerSeat, InboxKind.Transfer, $"Exchange deal off: {p.Name}", $"The exchange with **{buyer.Name}** for **{p.Name}** is off: {exWhy}", playerId: p.Id);
                return false;
            }
            if (bid.Counter == null) RumourTalks(bid, p, buyer, seller);   // karşı teklifsiz kabul: kulüp oyuncuyla görüşmeye geçiyor (karşı teklif olduysa söylenti o an değerlendirildi)
            bid.Status = BidStatus.Accepted; bid.Agreed = terms.Clone(); bid.ClosedOn = today;
            CloseBidQuestion(bid);
            string sur = Surname(p.Name), what = TransferAi.Describe(bid.Agreed);
            bid.Response = $"{seller.Name} accept your offer for {sur}.";
            // oyuncunun menajeri TransferContractDelayDays gün sonra gelir: o gün sözleşme görüşmesi açılır ve yanıt zorunlu mesaj düşer (OpenContractTalks)
            int delay = Math.Max(1, MoraleModel.Pick(GameConfig.Current.TransferContractDelayDays, MoraleModel.Salt(World.Settings.Seed, 0xC0DE, bid.Id)));
            bid.TalksOn = today.AddDays(delay);
            ExchangeCreate(bid);   // takas: her takas oyuncusu için bacak — oyuncu satan kulüple sözleşme görüşür (GameSession.Exchange.cs)
            GameLog.Event(today, $"transfer — kulüple ANLAŞMA ({buyer.Name} ← {seller.Name}, {p.Name}): {what}; sözleşme görüşmesi {bid.TalksOn:dd.MM.yyyy}");
            if (bid.BuyerSeat >= 0 && bid.BuyerSeat < World.HumanSeats && SeatOccupied[bid.BuyerSeat])
                Post(bid.BuyerSeat, InboxKind.Transfer, $"{seller.Name} accept your offer for {p.Name}",
                    $"**{seller.Name}** have accepted your offer for **{p.Name}**: **{what}**.", BidLinkKey(bid), playerId: p.Id);
            if (bid.SellerSeat >= 0 && bid.SellerSeat < World.HumanSeats && SeatOccupied[bid.SellerSeat])
                Post(bid.SellerSeat, InboxKind.Transfer, releaseClause ? $"{p.Name}: release clause met by {buyer.Name}" : $"{p.Name}: fee agreed with {buyer.Name}",
                    releaseClause ? $"**{buyer.Name}** have met **{p.Name}**'s release clause with **{what}** — you cannot refuse the offer. The move goes through if he agrees a contract with them."
                                  : $"You have agreed **{what}** with **{buyer.Name}** for **{p.Name}**. The move goes through if he agrees a contract with them.", playerId: p.Id);
            if (bid.BuyerSeat >= 0 && !bid.AiBuyer && !bid.Agreed.HasExchange) AiRivalDraw(p, buyer, seller, bid.Agreed.Guaranteed);   // insan alıcı yapay zekâ kulübüyle anlaştı: kurayla yapay zekâ talibi (aynı bonservisle)
            if (DeadlineRush) OpenContractTalks(bid);   // pencerenin son günü: oyuncunun menajeri hemen gelir
            return true;
        }

        /// <summary>İnsan satıcının yanıtı: 1 kabul · 2 ret · 3 karşı teklif. Alıcı yapay zekâ kulübüyse RespondAiBid (GameSession.Sales.cs).</summary>
        private CommandResult RespondBid(int seat, TransferBidRespondCommand cmd)
        {
            var bid = GetBid(cmd.BidId);
            if (bid == null || bid.SellerSeat != seat || bid.Status != BidStatus.Sent) return CommandResult.Fail("This offer is no longer open.");
            var p = World.GetPlayer(bid.PlayerId); var buyer = World.GetClub(bid.BuyerClubId); var seller = World.GetClub(bid.SellerClubId);
            if (p == null || buyer == null || seller == null || p.ClubId != seller.Id) { bid.Status = BidStatus.Lapsed; bid.ClosedOn = World.Calendar.Today; CloseBidQuestion(bid); return CommandResult.Fail("This offer is no longer open."); }
            if (bid.AiBuyer) return RespondAiBid(bid, cmd, p, buyer, seller);   // yapay zekâ alıcı: yönetim ve sözleşme görüşmesi yok (GameSession.Sales.cs)
            string sur = Surname(p.Name);
            switch (cmd.Action)
            {
                case 1:
                    GameLog.Event(World.Calendar.Today, $"transfer teklifine yanıt ({seller.Name} → {buyer.Name}, {p.Name}): KABUL (menajer)");
                    if (!BidAgreed(bid, bid.Offer)) return CommandResult.Success(bid.Status == BidStatus.Refused ? $"Accepted — but the deal is off: {bid.Response}" : $"Accepted — but {buyer.Name}'s board has blocked the transfer. {sur} stays.");
                    return CommandResult.Success($"Accepted — {buyer.Name} will now talk to {sur} about a contract.");
                case 2:
                    GameLog.Event(World.Calendar.Today, $"transfer teklifine yanıt ({seller.Name} → {buyer.Name}, {p.Name}): RET (menajer)");
                    bid.Response = $"{seller.Name} reject your offer for {sur}.";
                    RejectBid(bid, buyer, seller, p);
                    return CommandResult.Success($"Offer from {buyer.Name} rejected.");
                case 3:
                {
                    string err = TransferAi.Normalize(cmd.Terms); if (err != null) return CommandResult.Fail(err);
                    err = ExchangeCheck(buyer, seller, cmd.Terms, p, bid.Id); if (err != null) return CommandResult.Fail(err);   // takas: alıcının oyuncuları istenebilir
                    var ct = cmd.Terms.Clone();
                    bid.Previous = bid.Offer; bid.Counter = ct; bid.Status = BidStatus.Countered;
                    bid.AddStep(World.Calendar.Today, seller.Id, ct);   // teklif geçmişi: satıcının karşı teklifi
                    RumourTalks(bid, p, buyer, seller);
                    bid.Response = $"{seller.Name} want different terms for {sur}: {TransferAi.Describe(ct)}.";
                    CloseBidQuestion(bid);
                    GameLog.Event(World.Calendar.Today, $"transfer teklifine yanıt ({seller.Name} → {buyer.Name}, {p.Name}): KARŞI TEKLİF (menajer) {TransferAi.Describe(ct)}");
                    if (bid.BuyerSeat >= 0 && bid.BuyerSeat < World.HumanSeats && SeatOccupied[bid.BuyerSeat])
                        Post(bid.BuyerSeat, InboxKind.Transfer, $"{seller.Name} negotiate over {p.Name}", bid.Response, BidLinkKey(bid), playerId: p.Id);
                    return CommandResult.Success($"Counter-offer sent to {buyer.Name}.");
                }
                default: return CommandResult.Fail("invalid answer");
            }
        }

        private CommandResult WithdrawBid(int seat, TransferBidWithdrawCommand cmd)
        {
            var bid = GetBid(cmd.BidId);
            if (bid == null || bid.BuyerSeat != seat || !bid.Open) return CommandResult.Fail("This offer is no longer open.");
            var p = World.GetPlayer(bid.PlayerId); var buyer = World.GetClub(bid.BuyerClubId); var seller = World.GetClub(bid.SellerClubId);
            bool waiting = bid.Status == BidStatus.Sent;
            bid.Status = BidStatus.Withdrawn; bid.ClosedOn = World.Calendar.Today; bid.Response = "You withdrew the offer.";
            CloseBidQuestion(bid);
            if (waiting && bid.SellerSeat >= 0 && bid.SellerSeat < World.HumanSeats && SeatOccupied[bid.SellerSeat])
                Post(bid.SellerSeat, InboxKind.Transfer, $"{buyer?.Name} withdraw their offer for {p?.Name}", $"**{buyer?.Name}** have withdrawn their offer for **{p?.Name}**.", playerId: p?.Id ?? 0);
            GameLog.Event(World.Calendar.Today, $"transfer teklifi geri çekildi ({buyer?.Name} → {seller?.Name}, {p?.Name})");
            return CommandResult.Success($"Offer for {Surname(p?.Name ?? "the player")} withdrawn.");
        }

        /// <summary>Kulüple anlaşmadan 1–2 gün sonra: oyuncunun menajeri gelir — sözleşme görüşmesi açılır (bonservis kulüple anlaşıldığı için sabit; menajer açılış şartlarını masaya koyar — SetOpeningTerms)
        /// ve alıcının gelen kutusuna yanıt zorunlu mesaj düşer (AskContract; GO TO CONTRACT sözleşme sayfasını açar). Oyuncu bu arada kulüp değiştirdiyse ya da teklif düştüyse açılmaz.
        /// Önce oyuncunun isteği sorulur (ClubAppeal.Willing: bulunduğu kulüple alıcıyı karşılaştırır): gelmek istemiyorsa görüşme açılmaz, teklif Refused olur ve iki tarafa mesaj düşer.</summary>
        private void OpenContractTalks(TransferBid bid)
        {
            var today = World.Calendar.Today; bid.TalksOn = null;
            var p = World.GetPlayer(bid.PlayerId); var buyer = World.GetClub(bid.BuyerClubId); var seller = World.GetClub(bid.SellerClubId);
            if (p == null || buyer == null || seller == null || p.ClubId != seller.Id || bid.Agreed == null) { bid.Status = BidStatus.Lapsed; bid.ClosedOn = today; return; }
            if (!ClubAppeal.Willing(World, p, buyer))
            {
                bid.Status = BidStatus.Refused; bid.ClosedOn = today;
                bid.Response = $"{p.Name} does not want to join {buyer.Name}.";
                GameLog.Event(today, $"transfer — oyuncu gelmek istemedi ({buyer.Name} ← {seller.Name}, {p.Name}): {ClubAppeal.Describe(World, p, buyer)}");
                if (bid.BuyerSeat >= 0 && bid.BuyerSeat < World.HumanSeats && SeatOccupied[bid.BuyerSeat])
                    Post(bid.BuyerSeat, InboxKind.Transfer, $"{p.Name} turns down {buyer.Name}", $"**{seller.Name}** accepted your offer, but **{p.Name}** does not want to join **{buyer.Name}**. The transfer is off.", BidLinkKey(bid), playerId: p.Id);
                if (bid.SellerSeat >= 0 && bid.SellerSeat < World.HumanSeats && SeatOccupied[bid.SellerSeat])
                    Post(bid.SellerSeat, InboxKind.Transfer, $"{p.Name} stays: he turns down {buyer.Name}", $"**{p.Name}** does not want to join **{buyer.Name}** — he stays.", playerId: p.Id);
                return;
            }
            var deal = new TransferDeal { Id = World.Deals.Count + 1, PlayerId = p.Id, Seat = bid.BuyerSeat, BuyerClubId = buyer.Id, SellerClubId = seller.Id, Opened = today, Talks = Negotiator.Open(World, bid.BuyerSeat, p), BidId = bid.Id, Fee = bid.Agreed.Fee };
            SetOpeningTerms(deal, buyer, p);
            string ask = ContractAi.Describe(deal.Counter, false);
            World.Deals.Add(deal);
            GameLog.Event(today, $"transfer — sözleşme görüşmesi açıldı ({buyer.Name} ← {p.Name}): oyuncunun menajeri {ask} istiyor");
            if (bid.BuyerSeat >= 0 && bid.BuyerSeat < World.HumanSeats)
                Ask(bid.BuyerSeat, InboxKind.Transfer, $"Contract talks: {p.Name}",
                    $"**{p.Name}**'s agent is ready to discuss personal terms with **{buyer.Name}**. He wants **{ask}**.",
                    AskContract + bid.Id, playerId: p.Id);
        }

        /// <summary>Sözleşme sorularını kapatır: teklifin oyuncuyla görüşmesi bittiyse (anlaşma, kopma, çekilme, başka kulüple anlaşma) ya da teklif düştüyse mesaj yanıtlanmış sayılır.</summary>
        private void CloseContractQuestions()
        {
            for (int s = 0; s < World.HumanSeats && s < Inbox.Length; s++)
                foreach (var m in Inbox[s].Where(m => m.Answer == null && m.ActionKey != null && m.ActionKey.StartsWith(AskContract)))
                {
                    int id = int.TryParse(m.ActionKey.Substring(AskContract.Length), out var v) ? v : -1;
                    var deal = World.Deals.LastOrDefault(d => d.BidId == id);
                    if (deal == null || deal.Status != DealStatus.Talks) { m.Answer = true; m.Read = true; }
                }
        }

        /// <summary>Satıcının gelen kutusundaki yanıt sorusunu kapatır (yanıt verildi, teklif çekildi ya da düştü).</summary>
        private void CloseBidQuestion(TransferBid bid)
        {
            if (bid.SellerSeat < 0 || bid.SellerSeat >= World.HumanSeats) return;
            string key = AskBid + bid.Id;
            foreach (var m in Inbox[bid.SellerSeat].Where(m => m.ActionKey == key && m.Answer == null)) { m.Answer = true; m.Read = true; }
        }

        /// <summary>Oyuncu bir kulübe bağlanınca (ya da kulüp değiştirince) öteki teklifler düşer; kulüple anlaşmış ama oyuncuyla görüşmesi süren teklifin görüşmesi çağıranca kapatılır.
        /// aiOnly: yalnız yapay zekâ alıcıların teklifleri (imzada — insan kulüplerinin teklifleri oyuncunun karar gününe kadar sürer).</summary>
        private void LapseBids(int playerId, int exceptBidId, string title, string body, bool aiOnly = false)
        {
            foreach (var b in World.Bids.Where(b => b.PlayerId == playerId && b.Id != exceptBidId && (!aiOnly || b.AiBuyer) && (b.Open || b.Status == BidStatus.Accepted)).ToList())
            {
                bool tell = b.Open || b.Status == BidStatus.Accepted && b.TalksOn.HasValue;   // açık teklif ya da kulüple anlaşılmış, oyuncunun menajeri henüz gelmemiş teklif (görüşmesi açılmış teklifin haberi görüşmeyle gider)
                b.Status = BidStatus.Lapsed; b.ClosedOn = World.Calendar.Today; CloseBidQuestion(b);
                if (tell && b.BuyerSeat >= 0 && b.BuyerSeat < World.HumanSeats && SeatOccupied[b.BuyerSeat]) Post(b.BuyerSeat, InboxKind.Transfer, title, body, playerId: playerId);
            }
        }

        /// <summary>PENCERENİN SON GÜNÜ — SABAH (karar; FinishAdvanceDay, takvim son güne geçince): yapay zekânın beklettiği her şey bugüne çekilir — teklif ve karşı teklif yanıtları, reddedilen alıcının geri dönüşü,
        /// oyuncunun menajerinin gelişi (TalksOn), alımın ve satışın onay sorusu, satışta oyuncunun sözleşme sonucu (ConfirmOn), kiralık yanıtları, bekleyen ilgilerin teklif günü (BidOn). Olağan günlük işlemler
        /// (ProcessBids, AskTransferConfirms, SaleConfirmsDaily, AiSaleOffers, LoansDaily, AiLoanOffers) aynı sabah hepsini işler; menajer son gün yalnız kendi kararlarını verir.</summary>
        private void DeadlinePullForward()
        {
            if (!DeadlineDay) return;
            var today = World.Calendar.Today.Date;
            GameLog.Event(today, "transfer penceresinin SON GÜNÜ: bekleyen yanıt, görüşme, onay ve ilgi günleri bugüne çekildi");
            foreach (var b in World.Bids)
            {
                if (b.Status == BidStatus.Accepted && b.TalksOn.HasValue && b.TalksOn.Value.Date > today) b.TalksOn = today;
                if ((b.Open || b.Returning) && b.ReplyOn.HasValue && b.ReplyOn.Value.Date > today) b.ReplyOn = today;
            }
            foreach (var d in World.Deals) if ((d.AwaitingConfirm || d.SalePending) && d.ConfirmOn.HasValue && d.ConfirmOn.Value.Date > today) d.ConfirmOn = today;
            foreach (var b in World.LoanBids) if (b.Open && b.ReplyOn.HasValue && b.ReplyOn.Value.Date > today) b.ReplyOn = today;
            foreach (var i in World.Interests) if (i.BidOn.Date > today) i.BidOn = today;
        }

        /// <summary>PENCERENİN SON GÜNÜ — AKŞAM (karar; FinishAdvanceDay, günün maçlarından sonra ve takvim ilerlemeden — pencere hâlâ açık): (1) kiralık tekliflerinin bekleyen yapay zekâ yanıtları gelir,
        /// anlaşılan kiralık bugün başlar (DeadlineLoanReplies); (2) insan kulübünün bugün yapay zekâ kulübüne verdiği teklif / karşı teklif bu akşam yanıtlanır — transfer bu pencereye yetişmez, anlaşılırsa oyuncu
        /// sıradaki açılışta katılır; (3) yapay zekâ alıcıların açık teklifleri düşer, reddedilenlerin geri dönüşü iptal olur, bekleyen transfer ilgileri söner — pencere kapanınca yapay zekâ teklif getirmez
        /// (SaleAi.MarketOpen). Gün içi kısaltmalar (DeadlineRush) bu işlem sırasında işlemez.</summary>
        private void TransferDeadlineEvening()
        {
            if (!DeadlineDay) return;
            var today = World.Calendar.Today; _deadlineClosing = true;
            try
            {
                GameLog.Event(today, "transfer penceresi bu akşam kapanıyor: bekleyen yanıtlar geliyor, yapay zekâ alıcıların açık işleri kapanıyor");
                DeadlineLoanReplies();
                foreach (var bid in World.Bids.Where(b => b.Status == BidStatus.Sent && b.SellerSeat < 0 && b.BuyerSeat >= 0).ToList())
                {
                    var p = World.GetPlayer(bid.PlayerId);
                    if (p == null || p.ClubId != bid.SellerClubId) { bid.Status = BidStatus.Lapsed; bid.ClosedOn = today; continue; }
                    AiBidReply(bid);
                }
                foreach (var bid in World.Bids.Where(b => b.AiBuyer && (b.Open || b.Returning)).ToList())
                {
                    if (bid.Returning) { bid.ReplyOn = null; continue; }
                    var p = World.GetPlayer(bid.PlayerId); var buyer = World.GetClub(bid.BuyerClubId); var seller = World.GetClub(bid.SellerClubId);
                    bid.Status = BidStatus.Lapsed; bid.ClosedOn = today; bid.ReplyOn = null; CloseBidQuestion(bid);
                    bid.Response = $"The transfer window has closed — {buyer?.Name}'s offer has lapsed.";
                    if (p != null && buyer != null && bid.SellerSeat < World.HumanSeats && SeatOccupied[bid.SellerSeat])
                        Post(bid.SellerSeat, InboxKind.Transfer, $"{p.Name}: {buyer.Name}'s offer has lapsed", $"The transfer window has closed — **{buyer.Name}**'s offer for **{p.Name}** has lapsed.", BidLinkKey(bid), playerId: p.Id);
                    GameLog.Event(today, $"satış teklifi düştü — pencere kapandı ({buyer?.Name} → {seller?.Name}, {p?.Name})");
                }
                int faded = World.Interests.RemoveAll(i => !i.Loan);
                if (faded > 0) GameLog.Event(today, $"pencere kapandı: bekleyen {faded} transfer ilgisi söndü");
            }
            finally { _deadlineClosing = false; }
        }

        /// <summary>Her gün: yanıt günü gelen yapay zekâ yanıtları (satıcı kulübün teklife, alıcı kulübün karşı teklife yanıtı; reddedilen alıcı kulübün geri dönüşü); oyuncusu kulüpten ayrılmış açık teklifler düşer;
        /// menajeri ayrılmış / vekile bırakmış insan satıcıda bekleyen teklif reddedilir.</summary>
        private void ProcessBids()
        {
            var today = World.Calendar.Today;
            foreach (var bid in World.Bids.Where(b => b.Status == BidStatus.Accepted && b.TalksOn.HasValue && b.TalksOn.Value.Date <= today.Date).ToList()) OpenContractTalks(bid);
            CloseContractQuestions();
            foreach (var bid in World.Bids.Where(b => b.Returning && b.ReplyOn.Value.Date <= today.Date).ToList()) AiBuyerReturn(bid);   // reddedilen yapay zekâ alıcı yükseltilmiş teklifle geri döner
            foreach (var bid in World.Bids.Where(b => b.Open).ToList())
            {
                var p = World.GetPlayer(bid.PlayerId);
                if (p == null || p.ClubId != bid.SellerClubId) { bid.Status = BidStatus.Lapsed; bid.ClosedOn = today; CloseBidQuestion(bid); continue; }
                if (bid.Status == BidStatus.Sent && bid.AiBuyer && bid.SellerSeat < World.HumanSeats && SeatOccupied[bid.SellerSeat] && !SeatAi[bid.SellerSeat] && OnHoliday(bid.SellerSeat))
                {
                    // menajer tatilde: tatilden önce gelmiş, yanıt bekleyen yapay zekâ teklifini yardımcı seçeneğe göre yanıtlar (tatilde gelenler açılırken yanıtlanır — AskBidOrHoliday)
                    HolidayAnswerBid(bid, p, World.GetClub(bid.BuyerClubId), World.GetClub(bid.SellerClubId));
                    continue;
                }
                if (bid.Status == BidStatus.Sent && bid.SellerSeat >= 0 && bid.SellerSeat < World.HumanSeats && (!SeatOccupied[bid.SellerSeat] || SeatAway(bid.SellerSeat)))
                {
                    // satıcının menajeri yanıt vermeden ayrıldı / kulübü vekile bıraktı: bekleyen teklif reddedilir (vekil oyuncu satmaz)
                    var buyer = World.GetClub(bid.BuyerClubId); var seller = World.GetClub(bid.SellerClubId);
                    bid.Response = $"{seller?.Name} are not selling anyone while their manager is away.";
                    RejectBid(bid, buyer, seller, p);
                    continue;
                }
                if (bid.Status == BidStatus.Sent && bid.SellerSeat < 0 && bid.ReplyOn.HasValue && bid.ReplyOn.Value.Date <= today.Date) AiBidReply(bid);
                if (bid.Status == BidStatus.Countered && bid.AiBuyer)
                {
                    // yapay zekâ alıcı karşı teklifi yanıtlar; satıcının menajeri bu arada ayrıldıysa / kulübü vekile bıraktıysa teklif düşer (vekil oyuncu satmaz)
                    if (!SeatOccupied[bid.SellerSeat] || SeatAi[bid.SellerSeat]) { bid.Status = BidStatus.Lapsed; bid.ClosedOn = today; }
                    else if (bid.ReplyOn.HasValue && bid.ReplyOn.Value.Date <= today.Date) AiBuyerReply(bid);
                }
            }
        }

        // ---------- Yükümlülükler (tamamlanan transferin ek kalemleri) ----------

        private void PayTransfer(Club payer, Club payee, long amount, string note)
        {
            if (amount <= 0) return; var today = World.Calendar.Today;
            if (payer != null) Finance.BookTransfer(payer, today, FinanceKind.TransferFees, -amount, note, limit: false);   // kasadan; transfer bütçesi (sınır) oynamaz
            if (payee != null) Finance.BookTransfer(payee, today, FinanceKind.PlayersSold, amount, note);
        }

        private void TellClubs(TransferObligation o, string title, string body)
        {
            foreach (int id in new[] { o.PayerClubId, o.PayeeClubId })
            {
                var c = World.GetClub(id);
                if (c != null && c.IsHuman && c.Seat >= 0 && c.Seat < World.HumanSeats && SeatOccupied[c.Seat]) Post(c.Seat, InboxKind.Transfer, title, body, playerId: o.PlayerId);
            }
        }

        /// <summary>Katılım günü: anlaşılan şartların ek kalemleri yükümlülüğe çevrilir (alan kulüp öder; maaş katkısında satan kulüp öder; geri alma hakkı satan kulübündür).</summary>
        private void CreateObligations(TransferBid bid, Player p, Club buyer, Club seller)
        {
            var today = World.Calendar.Today;
            foreach (var it in bid.Agreed.Items)
            {
                if (it.Kind == BidItemKind.ExchangePlayer || it.Kind == BidItemKind.ExchangeFor) continue;   // takas kalemi yükümlülük değildir
                var o = new TransferObligation { Id = World.Obligations.Count + 1, Kind = it.Kind, PlayerId = p.Id, PayerClubId = buyer.Id, PayeeClubId = seller.Id, Amount = it.Amount, N = it.N, Pct = it.Pct, Achievement = it.Achievement, BaseFee = bid.Agreed.Guaranteed, Start = today };
                if (it.Kind == BidItemKind.Instalments) { o.MonthsLeft = Math.Max(1, it.Months); o.NextDue = today.AddMonths(1); }
                if (it.Kind == BidItemKind.WageContribution) { o.PayerClubId = seller.Id; o.PayeeClubId = buyer.Id; o.MonthsLeft = Math.Max(1, it.Months); o.NextDue = today.AddMonths(1); }
                World.Obligations.Add(o);
            }
        }

        /// <summary>Her gün: vadesi gelen taksit ve maaş katkısı (aylık).</summary>
        private void ObligationsDaily()
        {
            var today = World.Calendar.Today;
            foreach (var o in World.Obligations.Where(o => !o.Done && o.NextDue.HasValue && o.NextDue.Value.Date <= today.Date).ToList())
            {
                var p = World.GetPlayer(o.PlayerId); var payer = World.GetClub(o.PayerClubId); var payee = World.GetClub(o.PayeeClubId);
                if (o.Kind == BidItemKind.Instalments)
                {
                    long pay = o.MonthsLeft <= 1 ? o.Amount : Money.RoundFee(o.Amount / o.MonthsLeft); pay = Math.Min(pay, o.Amount);
                    PayTransfer(payer, payee, pay, (p?.Name ?? "player") + " (instalment)");
                    o.Amount -= pay; o.MonthsLeft--; o.NextDue = o.NextDue.Value.AddMonths(1);
                    if (o.MonthsLeft <= 0 || o.Amount <= 0) o.Done = true;
                }
                else if (o.Kind == BidItemKind.WageContribution)
                {
                    if (p == null || p.ClubId != o.PayeeClubId) { o.Done = true; continue; }   // oyuncu alan kulüpten ayrıldı: katkı biter
                    long pay = (long)Math.Round(p.Wage * o.Pct / 100.0 / 12.0 / 1000.0) * 1000;
                    if (pay > 0) { if (payer != null) Finance.Book(payer, today, FinanceKind.Wages, -pay, null, p.Name + " (wage contribution)"); if (payee != null) Finance.Book(payee, today, FinanceKind.Wages, pay, null, p.Name + " (wage contribution)"); }
                    o.MonthsLeft--; o.NextDue = o.NextDue.Value.AddMonths(1);
                    if (o.MonthsLeft <= 0) o.Done = true;
                }
            }
        }

        /// <summary>Lig maçından sonra: maç sayısı ve gol kalemleri (oyuncu alan kulüpte ve o maçta oynadıysa).</summary>
        private void ObligationsAfterMatch(Match m, MatchReport r)
        {
            if (!m.IsLeague || World.Obligations.Count == 0) return;
            foreach (var o in World.Obligations.Where(o => !o.Done && (o.Kind == BidItemKind.AfterApps || o.Kind == BidItemKind.PerApp || o.Kind == BidItemKind.AfterGoals) && (o.PayerClubId == m.HomeClubId || o.PayerClubId == m.AwayClubId)).ToList())
            {
                var p = World.GetPlayer(o.PlayerId);
                if (p == null || p.ClubId != o.PayerClubId) { o.Done = true; continue; }
                var pm = r.Players.FirstOrDefault(x => x.PlayerId == p.Id && x.Played); if (pm == null) continue;
                var payer = World.GetClub(o.PayerClubId); var payee = World.GetClub(o.PayeeClubId);
                switch (o.Kind)
                {
                    case BidItemKind.AfterApps:
                        o.Count++;
                        if (o.Count >= o.N) { PayTransfer(payer, payee, o.Amount, p.Name + $" ({o.N} league appearances)"); o.Done = true; TellClubs(o, $"{p.Name}: appearance fee due", $"**{p.Name}** has made **{o.N}** league appearances for {payer?.Name}: **{Money.Format(o.Amount)}** is paid to {payee?.Name}."); }
                        break;
                    case BidItemKind.PerApp:
                        o.Count++; PayTransfer(payer, payee, o.Amount, p.Name + " (league appearance)");
                        if (o.Count >= o.N) o.Done = true;
                        break;
                    case BidItemKind.AfterGoals:
                        o.Count += pm.Goals;
                        if (o.Count >= o.N) { PayTransfer(payer, payee, o.Amount, p.Name + $" ({o.N} league goals)"); o.Done = true; TellClubs(o, $"{p.Name}: goal bonus due", $"**{p.Name}** has scored **{o.N}** league goals for {payer?.Name}: **{Money.Format(o.Amount)}** is paid to {payee?.Name}."); }
                        break;
                }
            }
        }

        /// <summary>Sezon sonu günü: yarışma başarısı kalemi (alan kulüp başardıysa ve oyuncu hâlâ ondaysa ödenir); kalem o sezonla kapanır.</summary>
        private void ObligationsSeasonEnd()
        {
            foreach (var o in World.Obligations.Where(o => !o.Done && o.Kind == BidItemKind.CompetitionBonus).ToList())
            {
                o.Done = true;
                var p = World.GetPlayer(o.PlayerId); if (p == null || p.ClubId != o.PayerClubId) continue;
                int rank = MoraleModel.LeagueRank(World, o.PayerClubId);
                bool won = (BidAchievement)o.Achievement == BidAchievement.LeagueTitle ? rank == 1
                    : (BidAchievement)o.Achievement == BidAchievement.TopFour ? rank >= 1 && rank <= 4
                    : (BidAchievement)o.Achievement == BidAchievement.FaCup ? World.FaCup != null && World.FaCup.WinnerId == o.PayerClubId
                    : World.EuroCompetitions.Any(e => e.WinnerId == o.PayerClubId);
                if (!won) continue;
                var payer = World.GetClub(o.PayerClubId); var payee = World.GetClub(o.PayeeClubId);
                PayTransfer(payer, payee, o.Amount, p.Name + " (competition bonus)");
                TellClubs(o, $"{p.Name}: competition bonus due", $"{payer?.Name} achieved **{TransferAi.AchievementLabel(o.Achievement)}**: **{Money.Format(o.Amount)}** is paid to {payee?.Name} under the terms of **{p.Name}**'s transfer.");
            }
        }

        /// <summary>Oyuncu from kulübünden bonservisle ayrılırken: önceki transferinin satış payı / kâr payı ödenir; o transferin oyuncuya bağlı öteki kalemleri (maç, gol, başarı, geri alma hakkı) kapanır.</summary>
        private void ObligationsOnSale(Player p, Club from, long fee)
        {
            if (p == null || from == null) return;
            foreach (var o in World.Obligations.Where(o => !o.Done && o.PlayerId == p.Id && o.PayerClubId == from.Id && o.Kind != BidItemKind.Instalments).ToList())
            {
                var payee = World.GetClub(o.PayeeClubId);
                long due = o.Kind == BidItemKind.NextSalePct ? (long)Math.Round(fee * o.Pct / 100.0) : o.Kind == BidItemKind.NextProfitPct ? (long)Math.Round(Math.Max(0, fee - o.BaseFee) * o.Pct / 100.0) : 0;
                due = due / 10_000 * 10_000;
                if (due > 0)
                {
                    PayTransfer(from, payee, due, p.Name + " (sell-on)");
                    TellClubs(o, $"{p.Name}: sell-on fee", $"**{p.Name}** has been sold by {from.Name} for {Money.Format(fee)}: **{Money.Format(due)}** ({o.Pct}%{(o.Kind == BidItemKind.NextProfitPct ? " of the profit" : "")}) goes to {payee?.Name}.");
                }
                o.Done = true;
            }
        }
    }
}
