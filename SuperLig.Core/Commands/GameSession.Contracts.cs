using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;
using SuperLig.Core.WorldGen;

namespace SuperLig.Core.Commands
{
    /// <summary>
    /// Oyuncuyla sözleşme görüşmesi (FM düzeni; tasarım §9 "Sözleşme ekranı"; Sim.ContractAi): teklif turu, menajerin şartlarını kabul, imza — transfer bütçesinden garanti bonservis,
    /// imza parası ve menajer ücreti ayrılır —, imzalanan sözleşmenin primleri (lig maçından sonra, sezon sonu gününde) ve maddeleri (N maçtan sonra maaş, yıllık artış, oyuncunun satış payı;
    /// serbest kalma bedeli kulübe teklifte işler — GameSession.Bids SendBid).
    /// </summary>
    public sealed partial class GameSession
    {
        /// <summary>Görüşmenin açılış şartları: bonservis sabit (kulüple anlaşılan; serbest oyuncuda yok), oyuncunun menajeri istediklerini masaya koyar (deal.Counter).
        /// Daha az çekici kulübe gelen oyuncu maaş isteğini artırır (ClubAppeal.WagePremium: gözündeki fark puanı başına JoinWagePremium %).</summary>
        private void SetOpeningTerms(TransferDeal deal, Club club, Player p)
        {
            var n = deal.Talks; bool free = deal.FreeSigning;
            n.Patience = ContractAi.PatienceOf(World, club, p);   // sözleşme görüşmesinin sabır türü (draft pazarlığınınkinden ayrı aralık)
            double premium = ClubAppeal.WagePremium(World, p, club);
            if (premium > 1) n.WageAsk = n.OpenWageAsk = WageModel.Round((long)Math.Round(n.WageAsk * premium));   // yumuşama tabanı da artmış istekten
            n.FeeAsk = n.OpenFeeAsk = n.CounterFee = n.LastFee = deal.Fee; n.ClubAgreed = true; n.ClubLine = free || deal.Renewal ? "" : $"agreed {Money.Format(deal.Fee)}";
            if (deal.Renewal && n.WageAsk < p.Wage) n.WageAsk = n.OpenWageAsk = p.Wage;   // yenileme: oyuncu bugünkü maaşının altını istemez (altındaki teklif de reddedilir — ContractOffer)
            deal.YearsAsk = ContractAi.YearsAsk(World, club, p); deal.YearsPush = 0; deal.YearsDrops = 0;   // oyuncunun süre isteği: bundan kısa sözleşmeyi imzalamaz
            deal.Counter = ContractAi.Opening(World, club, p, n, free, deal.YearsAsk);
            deal.AgentAsk = deal.Counter.AgentFee; deal.AgentDrops = 0;
            n.CounterWage = deal.Counter.Wage;
            string ask = ContractAi.Describe(deal.Counter, false);
            n.PlayerLine = $"wants {ask}"; n.LastResponse = $"{Surname(p.Name)}'s agent wants {ask}.";
        }

        /// <summary>Sözleşme teklifi (ContractOfferCommand): Terms = teklif turu; AcceptCounter = menajerin masadaki şartlarını aynen kabul; ikisi de yoksa serbest oyuncuyla görüşmeyi açar.
        /// Pencere kapalıyken de görüşülür. İmza: garanti bonservis (kulüple anlaşılan peşin + taksitler), imza parası ve menajer ücreti transfer bütçesinden (sınır) o an ayrılır — sığmıyorsa teklif
        /// gönderilmez —; oyuncu pencere açılınca katılır (pencere açıksa hemen), paralar o gün kasadan çıkar.</summary>
        private CommandResult ContractOffer(int seat, ContractOfferCommand cmd)
        {
            var club = World.GetHumanClub(seat); if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
            if (World.Draft != null && World.Draft.Active && !World.Draft.Resolved) return CommandResult.Fail("Offers open when the draft is over.");
            var p = World.GetPlayer(cmd.PlayerId); if (p == null) return CommandResult.Fail("player not found");
            string sur = Surname(p.Name); var today = World.Calendar.Today;
            if (p.Retired) return CommandResult.Fail($"{sur} has retired.");
            if (p.Retiring) return CommandResult.Fail($"{sur} is retiring at the end of the season.");   // emeklilik: yeni sözleşme ve yenileme yok
            bool renewal = p.ClubId == club.Id;   // kendi oyuncum: sözleşme yenileme (anlaşınca hemen geçerli)
            if (renewal)
            {
                var onLoan = World.LoanLive(p.Id);
                if (onLoan != null && onLoan.ToClubId == club.Id) return CommandResult.Fail($"{sur} is here on loan — his contract is with {World.GetClub(onLoan.FromClubId)?.Name}.");
                if (World.Leaving(p) != null) return CommandResult.Fail($"{sur} is leaving — his transfer is agreed.");
            }
            bool pre = !renewal && PreContractOpen(p);   // sözleşmesinin son aylarındaki, kulübünün uzatmayacağı oyuncu: kulübe teklifsiz, bedelsiz ön sözleşme
            if (!renewal && DraftGenerator.StarLocked(World, p)) return CommandResult.Fail($"{sur} is a superstar — out of reach in your first season.");
            if (club.RefusedPlayerIds.Contains(p.Id)) return CommandResult.Fail($"{sur}'s agent will not talk to you again this season.");
            var other = World.Deals.FirstOrDefault(d => d.PlayerId == p.Id && d.Seat != seat && d.Bound);   // oyuncu başka kulübe bağlandı (seçti / onaylandı); imzalı ama seçilmemiş anlaşma engel değildir
            if (other != null) return CommandResult.Fail($"{sur} has already agreed to join {World.GetClub(other.BuyerClubId)?.Name}.");
            var deal = World.Deals.LastOrDefault(d => !d.Sale && d.Seat == seat && d.PlayerId == p.Id && d.Active);
            if (deal != null && deal.Status == DealStatus.Agreed) return CommandResult.Fail(deal.Confirmed ? "Already agreed — he joins when the window opens." : "Contract agreed — the transfer awaits your confirmation.");
            // kulübü olan oyuncu: önce kulüple anlaşılır (TransferBid → BidAgreed; görüşme 1–2 gün sonra OpenContractTalks ile açılır); serbest oyuncuyla doğrudan görüşülür
            bool direct = renewal || pre || (deal != null && deal.PreContract && deal.Status == DealStatus.Agreed);   // kulüple bonservis anlaşması gerekmeyen görüşme
            if (p.ClubId.HasValue && !direct && (deal == null || deal.BidId == 0) && World.Bids.Any(b => b.BuyerClubId == club.Id && b.PlayerId == p.Id && b.Status == BidStatus.Accepted && b.TalksOn.HasValue))
                return CommandResult.Fail($"Fee agreed — {sur}'s agent will be in touch to discuss terms.");
            if (p.ClubId.HasValue && !direct && (deal == null || deal.BidId == 0))
            {
                if (deal != null && deal.PreContract) { deal.Status = DealStatus.Cancelled; return CommandResult.Fail($"{sur} is no longer available on a pre-contract — the talks are over."); }   // kulübü sözleşmesini uzattı / başka kulübe geçti
                return CommandResult.Fail($"Agree a fee with {World.GetClub(p.ClubId.Value)?.Name} first — make them an offer.");
            }
            var bid = deal != null && deal.BidId != 0 ? GetBid(deal.BidId) : null;
            if (deal == null)
            {
                if (!renewal && !ClubAppeal.Willing(World, p, club))   // serbest oyuncu da kulübü tartar: gelmek istemiyorsa görüşme açılmaz (kendi oyuncum her zaman görüşür)
                {
                    GameLog.Event(today, $"sözleşme görüşmesi açılmadı — oyuncu gelmek istemedi ({club.Name} ← {p.Name}): {ClubAppeal.Describe(World, p, club)}");
                    return CommandResult.Fail($"{sur} does not want to join {club.Name}.");
                }
                deal = new TransferDeal { Id = World.Deals.Count + 1, PlayerId = p.Id, Seat = seat, BuyerClubId = club.Id, SellerClubId = renewal ? club.Id : pre ? p.ClubId : null, Opened = today, Talks = Negotiator.Open(World, seat, p) };
                SetOpeningTerms(deal, club, p);
                World.Deals.Add(deal);
                GameLog.Event(today, $"sözleşme görüşmesi açıldı ({club.Name} → {p.Name}, {(renewal ? "yenileme" : pre ? $"ön sözleşme — {World.GetClub(p.ClubId.Value)?.Name}" : "serbest")}): menajer {ContractAi.Describe(deal.Counter, false)} istiyor");
                if (!renewal && !pre) AiRivalDraw(p, club, null, 0);   // serbest oyuncu: görüşme açılınca kurayla yapay zekâ talibi
            }
            var n = deal.Talks;
            if (cmd.Terms == null && !cmd.AcceptCounter) return CommandResult.Success(n.LastResponse);   // yalnızca aç
            if (n.Status != NegotiationStatus.Open) return CommandResult.Fail("These talks are over.");
            ContractOffer terms;
            if (cmd.AcceptCounter) { if (deal.Counter == null) return CommandResult.Fail("There are no terms on the table to accept."); terms = deal.Counter.Clone(); }
            else terms = cmd.Terms.Clone();
            string err = ContractAi.Normalize(terms); if (err != null) return CommandResult.Fail(err);
            if (deal.Renewal)
            {   // yenileme: maaş bugünkünden az olamaz, yeni bitiş eskisinden önce olamaz, imza parası ve menajer ücreti transfer bütçesinden hemen ödenir
                if (terms.Wage < p.Wage) return CommandResult.Fail($"{sur} will not sign for less than he earns now ({Money.Format(p.Wage)} a year).");
                if (World.SeasonYear + terms.Years < p.ContractUntil) return CommandResult.Fail($"The new contract cannot end before his current one (June {p.ContractUntil}).");
                if (terms.OnSigning > club.TransferBudget) return CommandResult.Fail($"Your transfer budget is {Money.Format(terms.OnSigning - club.TransferBudget)} short for the signing-on and agent fees.");
            }
            long fee = bid?.Agreed != null ? bid.Agreed.Guaranteed : 0;   // kulüple anlaşılan garanti bonservis: peşin + taksitler
            long reserve = fee + terms.OnSigning;   // onay günü transfer bütçesinden ayrılacak tutar; imzada bütçe aranmaz (ConfirmTransfer)
            NegOutcome outcome;
            if (cmd.AcceptCounter)
            {
                // menajerin kendi şartları: kurasız imza
                n.Round++; n.LastWage = (long)Math.Round(ContractAi.PackageValue(World, club, p, terms)); n.LastFee = deal.Fee;
                n.Status = NegotiationStatus.Agreed; n.PlayerAgreed = true; n.ClubAgreed = true; n.CounterWage = 0; n.CounterFee = 0;
                deal.Offer = terms.Clone(); deal.Counter = null;
                n.PlayerLine = "happy with the terms ✓"; n.LastResponse = $"DEAL! {p.Name} signs: {ContractAi.Describe(terms, false)}.";
                GameLog.Event(today, $"sözleşme ANLAŞMA ({club.Name} ← {p.Name}) tur {n.Round}: menajerin şartları kabul edildi — {ContractAi.Describe(terms, true)}");
                outcome = NegOutcome.Agreed;
            }
            else outcome = ContractAi.Offer(World, seat, club, p, deal, terms, out _);
            if (outcome == NegOutcome.WalkedAway)
            {
                deal.Status = DealStatus.Failed; club.RefusedPlayerIds.Add(p.Id);
                if (bid != null)
                {
                    bid.Status = BidStatus.Lapsed; bid.ClosedOn = today;
                    if (bid.SellerSeat >= 0 && bid.SellerSeat < World.HumanSeats && SeatOccupied[bid.SellerSeat]) Post(bid.SellerSeat, InboxKind.Transfer, $"{p.Name} stays: no contract with {club.Name}", $"**{p.Name}** could not agree a contract with **{club.Name}** — the transfer is off.", playerId: p.Id);
                }
                return CommandResult.Success(n.LastResponse);
            }
            if (outcome != NegOutcome.Agreed) return CommandResult.Success(n.LastResponse);
            if (deal.Renewal) return CompleteRenewal(seat, club, p, deal, terms);
            // İMZA: para ayrılmaz, oyuncu gelmez, oyuncu bağlanmaz — soru günü oyuncunun KARAR GÜNÜdür: süren yarışı varsa (yapay zekâ talibi ya da başka kulüple imzalı anlaşma) onun günü, yoksa
            // TransferConfirmDays gün sonra. O gün oyuncu anlaştığı kulüplerden birini seçer (PlayerChoice); soru seçilen kulübün menajerine gelir (AskTransferConfirms → ConfirmTransfer).
            // Erteleme hakkı TransferConfirmDelays aralığından, anlaşma başına kura.
            deal.Agreed = terms.Clone(); deal.Wage = terms.Wage; deal.Years = terms.Years; deal.Status = DealStatus.Agreed; deal.AgreedOn = today;
            deal.Confirmed = false; deal.CalledOff = false; deal.CompletesOn = null; deal.Chosen = false;
            deal.DelaysLeft = Math.Max(0, MoraleModel.Pick(GameConfig.Current.TransferConfirmDelays, MoraleModel.Salt(ConfirmSeed(deal), 1)));
            deal.ConfirmOn = ChoiceDay(p.Id, deal.Id) ?? today.Date.AddDays(Math.Max(1, MoraleModel.Pick(GameConfig.Current.TransferConfirmDays, MoraleModel.Salt(ConfirmSeed(deal), 2))));
            if (DeadlineRush) deal.ConfirmOn = today;   // pencerenin son günü: oyuncu hemen karar verir, onay sorusu hemen gelir (aşağıda)
            LapseBids(p.Id, deal.BidId, $"{p.Name} has agreed terms elsewhere", $"**{p.Name}** has agreed to join **{club.Name}**; your offer for him is off the table.", aiOnly: true);   // yapay zekâ alıcıların teklifleri (insan satıcının oyuncusu); insan kulüplerinin teklifleri ve görüşmeleri karar gününe kadar sürer
            var rivals = ChoiceRivals(deal); string decides = deal.ConfirmOn.Value.ToString("d MMMM", GameConfig.Culture);
            if (!DeadlineRush)
                foreach (int s in AiHumanSeats(p))   // oyuncuyla işi süren öteki menajerler: karar gününe kadar anlaşan seçime girer
                    if (s != seat) Post(s, InboxKind.Transfer, $"{club.Name} agree terms with {p.Name}", $"**{p.Name}** has agreed terms with **{club.Name}**. He will decide on **{decides}** between the clubs he has agreed terms with.", playerId: p.Id);
            string seller = deal.SellerClubId.HasValue ? World.GetClub(deal.SellerClubId.Value)?.Name : null;
            string money = (seller != null ? $"**{Money.Format(fee)}** to {seller}, " : "") + $"**{Money.Format(terms.Wage)}** a year to the player"
                         + (terms.SigningFee > 0 ? $", a **{Money.Format(terms.SigningFee)}** signing-on fee" : "") + (terms.AgentFee > 0 ? $", **{Money.Format(terms.AgentFee)}** to his agent" : "");
            string extras = terms.Items.Count > 0 ? " Bonuses and clauses: " + string.Join("; ", terms.Items.Select(ContractAi.Describe)) + "." : "";
            Post(seat, InboxKind.Transfer, $"Contract agreed: {p.Name}", $"**{p.Name}** ({PositionFormat.Fm(p.Position, p.AltPositions)}, {p.Age}) has agreed a **{deal.Years}-year** contract: {money}.{extras}\n\nNothing is paid yet — {(rivals.Count > 0 && !DeadlineRush ? $"he will decide between you and {ClubNames(rivals)} on **{decides}**." : "you will be asked to confirm the transfer.")}", playerId: p.Id);
            GameLog.Event(today, $"sözleşme İMZA ({club.Name} ← {p.Name}): bonservis {Money.Format(fee)}; {ContractAi.Describe(terms, true)}; onayda ayrılacak {Money.Format(reserve)}; karar ve onay sorusu {deal.ConfirmOn:dd.MM.yyyy}{(rivals.Count > 0 ? " (rakip: " + string.Join(", ", rivals.Select(c => c.Name)) + ")" : "")}, erteleme hakkı {deal.DelaysLeft}");
            if (DeadlineRush) { PlayerChoice(p.Id); AskTransferConfirms(); }
            return CommandResult.Success(n.LastResponse);
        }

        /// <summary>SÖZLEŞME YENİLEME — İMZA (karar; tasarım §9 "Sözleşme yenileme"): kendi oyuncumla anlaşılınca yeni sözleşme HEMEN yürürlüğe girer — maaş, bitiş yılı (süren sezonun
        /// yılı + süre), primler ve maddeler yenisiyle değişir (eski sözleşmenin kalemleri kapanır); imza parası ve menajer ücreti o gün kasadan ve transfer bütçesinden ödenir.
        /// Onay adımı, katılım günü ve imza haberi yoktur; görüşme kaydı tamamlanmış olarak kapanır.</summary>
        private CommandResult CompleteRenewal(int seat, Club club, Player p, TransferDeal deal, ContractOffer terms)
        {
            var today = World.Calendar.Today; long oldWage = p.Wage; int oldUntil = p.ContractUntil;
            p.Wage = terms.Wage; p.ContractUntil = World.SeasonYear + terms.Years;
            p.Clauses = terms.Items.Select(i => i.Clone()).ToList();
            if (terms.SigningFee > 0) Finance.BookTransfer(club, today, FinanceKind.TransferFees, -terms.SigningFee, p.Name + " (signing-on fee, new contract)");
            if (terms.AgentFee > 0) Finance.BookTransfer(club, today, FinanceKind.TransferFees, -terms.AgentFee, p.Name + " (agent fee, new contract)");
            deal.Agreed = terms.Clone(); deal.Wage = terms.Wage; deal.Years = terms.Years; deal.AgreedOn = today; deal.Confirmed = true; deal.CompletesOn = today; deal.ConfirmOn = null;
            deal.Status = DealStatus.Completed; deal.ReplacementId = -1;
            string extras = terms.Items.Count > 0 ? " Bonuses and clauses: " + string.Join("; ", terms.Items.Select(ContractAi.Describe)) + "." : "";
            Post(seat, InboxKind.Transfer, $"New contract: {p.Name}", $"**{p.Name}** has signed a new contract until **June {p.ContractUntil}** on **{Money.Format(p.Wage)}** a year (was {Money.Format(oldWage)}, until June {oldUntil})"
                + (terms.OnSigning > 0 ? $"; **{Money.Format(terms.OnSigning)}** paid in signing-on and agent fees" : "") + $".{extras}", playerId: p.Id);
            GameLog.Event(today, $"sözleşme YENİLENDİ ({club.Name} — {p.Name}): {ContractAi.Describe(terms, true)}; maaş {Money.Format(oldWage)} → {Money.Format(p.Wage)}, bitiş {oldUntil} → {p.ContractUntil}; ödenen {Money.Format(terms.OnSigning)}");
            return CommandResult.Success($"{Surname(p.Name)} has signed until June {p.ContractUntil}.");
        }

        /// <summary>ÖN SÖZLEŞME (karar; tasarım §9 "Ön sözleşme"; GameConfig.PreContractMonths): yapay zekâ kulübünün oyuncusu sözleşmesinin son PreContractMonths ayındaysa (bitiş bu Haziran;
        /// 6 ay: 1 Ocak'tan itibaren) ve kulübü sözleşmesini uzatmayacaksa (AiWouldRenew değil — A takımında ilk AiRenewKeepTop dışında ve yaşı AiRenewMaxAge ve üstü) insan menajer kulübe
        /// teklif yapmadan oyuncuyla doğrudan görüşür; anlaşma bedelsizdir, oyuncu sözleşmesi bitince (sıradaki sezonun ilk günü) katılır. Kiralıktaki oyuncu ve insan kulübünün oyuncusu açık değildir.</summary>
        public bool PreContractOpen(Player p)
        {
            if (p == null || !p.ClubId.HasValue) return false;
            int months = GameConfig.Current.PreContractMonths; if (months <= 0) return false;
            var club = World.GetClub(p.ClubId.Value); if (club == null || club.IsHuman) return false;
            if (World.Draft != null && World.Draft.Active && !World.Draft.Resolved) return false;
            var end = World.SeasonStartDate.AddYears(1);   // sözleşmenin bittiği günün ertesi (1 Temmuz)
            if (p.ContractUntil <= 0 || p.ContractUntil > end.Year) return false;
            var today = World.Calendar.Today.Date; if (today < end.AddMonths(-months) || today >= end) return false;
            if (World.LoanLive(p.Id) != null) return false;
            return !AiWouldRenew(club, p);
        }

        /// <summary>Yapay zekâ kulübü bu oyuncunun biten sözleşmesini uzatır mı: A takımında OVR sırasıyla ilk AiRenewKeepTop içinde ya da yaşı AiRenewMaxAge'in altında (AiContractsExpire ile aynı kural).</summary>
        public bool AiWouldRenew(Club club, Player p)
        {
            var c = GameConfig.Current; if (club == null || p == null) return false;
            if (p.Age < c.AiRenewMaxAge) return true;
            return World.PlayersOf(club).OrderByDescending(x => x.Ovr).ThenBy(x => x.Id).Take(Math.Max(0, c.AiRenewKeepTop)).Any(x => x.Id == p.Id);
        }

        // ---------- Alımın onay adımı ----------
        /// <summary>Onay sorusu (ActionKey "confirm:&lt;anlaşma id&gt;"): sözleşmesi imzalanmış alımda — ve oyuncusu alıcı kulüple anlaşmış satışta (GameSession.Sales.cs SaleConfirmsDaily) — menajere yanıt zorunlu soru;
        /// gelen kutusunda ACCEPT / DELAY / CANCEL (TransferConfirmCommand).</summary>
        public const string AskConfirm = "confirm:";
        private long ConfirmSeed(TransferDeal deal) => MoraleModel.Salt(World.Settings.Seed, 0xC0F1, deal.Id, deal.PlayerId);

        /// <summary>Onayda transfer bütçesinden ayrılacak tutar: garanti bonservis (peşin + taksitler) + imza parası + menajer ücreti.</summary>
        public long ConfirmCost(TransferDeal deal)
        {
            var bid = deal.BidId != 0 ? GetBid(deal.BidId) : null;
            return (bid?.Agreed != null ? bid.Agreed.Guaranteed : deal.Fee) + (deal.Agreed?.OnSigning ?? 0);
        }

        /// <summary>Koltuğun onay bekleyen alımı (sözleşme imzalandı, menajer henüz onaylamadı); yoksa null.</summary>
        public TransferDeal PendingConfirm(int seat, int playerId) => World.Deals.LastOrDefault(d => d.Seat == seat && d.PlayerId == playerId && d.AwaitingConfirm);
        /// <summary>Onay sorusu geldi mi (oyuncu bu kulübü seçti ve soru günü geçti): ACCEPT / DELAY / CANCEL ancak bundan sonra verilir.</summary>
        public bool ConfirmDue(TransferDeal deal) => deal != null && deal.AwaitingConfirm && deal.Chosen && deal.ConfirmOn.HasValue && deal.ConfirmOn.Value.Date <= World.Calendar.Today.Date;

        /// <summary>Her gün (oyuncuların seçiminden sonra — PlayerChoicesDaily): oyuncunun seçtiği, soru günü gelen, onay bekleyen alımlar için menajere yanıt zorunlu soru (yanıtlanmadan gün ilerlemez).
        /// Menajeri olmayan ya da vekildeki kulüpte soru menajer dönünce sorulur.</summary>
        private void AskTransferConfirms()
        {
            foreach (var deal in World.Deals.Where(d => ConfirmDue(d)).ToList())
            {
                if (deal.Seat < 0 || deal.Seat >= World.HumanSeats || !SeatOccupied[deal.Seat] || SeatAway(deal.Seat)) continue;   // vekil / tatil: alımın onayı menajer dönünce sorulur
                string key = AskConfirm + deal.Id;
                if (Inbox[deal.Seat].Any(m => m.ActionKey == key && m.Answer == null)) continue;
                var p = World.GetPlayer(deal.PlayerId); if (p == null) continue;
                string from = deal.SellerClubId.HasValue ? World.GetClub(deal.SellerClubId.Value)?.Name : null;
                Ask(deal.Seat, InboxKind.Transfer, $"Confirm the transfer: {p.Name}",
                    $"**{p.Name}** ({PositionFormat.Fm(p.Position, p.AltPositions)}, {p.Age}) is ready to complete his move{(from != null ? $" from **{from}**" : "")}: **{Money.Format(ConfirmCost(deal))}** from your transfer budget.",   // kalan erteleme hakkı gizlidir
                    key, playerId: p.Id);
            }
        }

        private void CloseConfirmQuestion(TransferDeal deal)
        {
            if (deal.Seat < 0 || deal.Seat >= World.HumanSeats) return;
            string key = AskConfirm + deal.Id;
            foreach (var m in Inbox[deal.Seat].Where(m => m.ActionKey == key && m.Answer == null)) { m.Answer = true; m.Read = true; }
        }

        /// <summary>
        /// Onay sorusunun yanıtı (TransferConfirmCommand; yalnız soru geldikten sonra):
        ///   1 ACCEPT — ConfirmCost transfer bütçesinden (sınır) ayrılır; bütçe yetmiyorsa reddedilir. Oyuncu ilk açık transfer gününde katılır (pencere açıksa o an — CompleteDeal); para katılım günü kasadan çıkar.
        ///   2 DELAY — kalan hak varsa soru TransferConfirmDelayDays gün (tam 1 hafta) ertelenir; hak bittiyse reddedilir ("… will not wait any longer"). Kalan hak menajere gösterilmez.
        ///   3 CANCEL — anlaşma düşer (Cancelled + CalledOff), kulüple anlaşılan teklif düşer, satan insan menajere haber gider; oyuncu o sezon bu kulüple bir daha görüşmez (Club.RefusedPlayerIds).
        /// </summary>
        private CommandResult ConfirmTransfer(int seat, TransferConfirmCommand cmd)
        {
            var club = World.GetHumanClub(seat); if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
            var deal = PendingConfirm(seat, cmd.PlayerId);
            if (deal == null) { var sale = PendingSaleConfirm(seat, cmd.PlayerId); if (sale != null) return ConfirmSale(seat, sale, cmd); }   // kendi oyuncumun satışı: aynı komut, satışın onay adımı (GameSession.Sales.cs)
            if (deal == null) return CommandResult.Fail("There is no transfer to confirm.");
            if (!ConfirmDue(deal)) return CommandResult.Fail("The transfer is not ready to be confirmed yet.");
            var today = World.Calendar.Today; var p = World.GetPlayer(deal.PlayerId); if (p == null) return CommandResult.Fail("player not found");
            string sur = Surname(p.Name); var bid = deal.BidId != 0 ? GetBid(deal.BidId) : null; long cost = ConfirmCost(deal);
            switch (cmd.Action)
            {
                case 1:
                {
                    if (cost > club.TransferBudget) return CommandResult.Fail($"Your transfer budget is {Money.Format(cost - club.TransferBudget)} short.");
                    club.TransferBudget -= cost; deal.Confirmed = true; deal.ConfirmOn = null;
                    deal.CompletesOn = deal.PreContract && PreContractOpen(p) ? World.SeasonStartDate.AddYears(1) : TransferJoinDate();   // pencere açıksa bugün, değilse sıradaki açılış; ön sözleşmede oyuncunun sözleşmesi bitince (sıradaki sezonun ilk günü)
                    CloseConfirmQuestion(deal);
                    GameLog.Event(today, $"transfer ONAY ({club.Name} ← {p.Name}): bütçeden ayrılan {Money.Format(cost)} (kalan {Money.Format(club.TransferBudget)}); katılım {deal.CompletesOn:dd.MM.yyyy}");
                    if (ExchangeLeg(deal))   // takas: tek başına tamamlanmaz — bütün bacaklar hazır olunca birlikte (ExchangeSweep, bu komutun ardından); katılım gününü o yazar
                    {
                        deal.CompletesOn = null;
                        return CommandResult.Success($"Confirmed — {sur} moves as soon as every part of the exchange is ready.");
                    }
                    if (deal.CompletesOn.Value.Date <= today.Date) { CompleteDeal(deal); SigningNews(deal); return CommandResult.Success($"Confirmed — {sur} has joined {club.Name}."); }
                    SigningNews(deal);   // imza haberi: ertesi gün herkese
                    Post(seat, InboxKind.Transfer, $"Transfer confirmed: {p.Name}", $"{(cost > 0 ? $"**{Money.Format(cost)}** is set aside from your transfer budget ({Money.Format(club.TransferBudget)} left) and leaves the overall balance when he joins. " : "")}**{p.Name}** joins when the transfer window opens on **{deal.CompletesOn.Value:d MMMM}**.", playerId: p.Id);
                    return CommandResult.Success($"Confirmed — {sur} joins on {deal.CompletesOn.Value:d MMMM}.");
                }
                case 2:
                    if (DeadlineDay) return CommandResult.Fail("Deadline day — the window closes tonight: confirm the transfer or cancel it.");   // pencerenin son günü erteleme yok
                    if (deal.DelaysLeft <= 0)   // kalan hak menajere gösterilmez: hak bitince DELAY reddedilir
                    {
                        var sellerC = bid != null ? World.GetClub(bid.SellerClubId) : null;
                        return CommandResult.Fail($"{(sellerC != null ? sellerC.Name : sur + "'s agent")} will not wait any longer — confirm the transfer or cancel it.");
                    }
                    deal.DelaysLeft--;
                    deal.ConfirmOn = today.AddDays(Math.Max(1, MoraleModel.Pick(GameConfig.Current.TransferConfirmDelayDays, MoraleModel.Salt(ConfirmSeed(deal), 3, deal.DelaysLeft))));
                    CloseConfirmQuestion(deal);
                    GameLog.Event(today, $"transfer ERTELENDİ ({club.Name} ← {p.Name}): soru {deal.ConfirmOn:dd.MM.yyyy}, kalan hak {deal.DelaysLeft}");
                    return CommandResult.Success($"Decision on {sur} delayed until {deal.ConfirmOn.Value.ToString("d MMMM", GameConfig.Culture)}.");
                case 3:
                    deal.Status = DealStatus.Cancelled; deal.CalledOff = true; deal.ConfirmOn = null; club.RefusedPlayerIds.Add(p.Id);
                    CloseConfirmQuestion(deal);
                    if (bid != null)
                    {
                        bid.Status = BidStatus.Lapsed; bid.ClosedOn = today;
                        if (bid.SellerSeat >= 0 && bid.SellerSeat < World.HumanSeats && SeatOccupied[bid.SellerSeat]) Post(bid.SellerSeat, InboxKind.Transfer, $"{p.Name} stays: {club.Name} call the transfer off", $"**{club.Name}** have called off their transfer of **{p.Name}** — he stays.", playerId: p.Id);
                    }
                    GameLog.Event(today, $"transfer İPTAL ({club.Name} ← {p.Name}): menajer onay adımında vazgeçti; oyuncu bu sezon görüşmez");
                    return CommandResult.Success($"Transfer of {sur} cancelled.");
                default: return CommandResult.Fail("invalid answer");
            }
        }

        // ---------- İmzalanmış sözleşmenin primleri ve maddeleri ----------

        private bool HumanSeat(Club c) => c != null && c.IsHuman && c.Seat >= 0 && c.Seat < World.HumanSeats && SeatOccupied[c.Seat];

        /// <summary>Lig maçından sonra: maça çıkan (ilk 11 ya da oyuna giren) oyuncuların maç başı, gol ve asist primleri — kulüp başına tek defter satırı (Bonuses, kasadan);
        /// N lig maçından sonra maaş maddesi sayılır, sayıya ulaşınca oyuncunun maaşı yeni tutara çıkar ve madde kapanır.</summary>
        private void ContractsAfterMatch(Match m, MatchReport r)
        {
            if (!m.IsLeague) return;
            var today = World.Calendar.Today;
            foreach (int clubId in new[] { m.HomeClubId, m.AwayClubId })
            {
                var club = World.GetClub(clubId); if (club == null) continue;
                long total = 0;
                foreach (var pm in r.Players)
                {
                    if (!pm.Played) continue;
                    var p = World.GetPlayer(pm.PlayerId); if (p == null || p.ClubId != clubId || p.Clauses.Count == 0) continue;
                    foreach (var it in p.Clauses.ToList())
                    {
                        switch (it.Kind)
                        {
                            case ContractItemKind.AppearanceFee: total += it.Amount; break;
                            case ContractItemKind.GoalBonus: total += it.Amount * pm.Goals; break;
                            case ContractItemKind.AssistBonus: total += it.Amount * pm.Assists; break;
                            case ContractItemKind.WageAfterGames:
                                it.Count++;
                                if (it.Count < it.N) break;
                                p.Clauses.Remove(it);
                                if (it.Amount <= p.Wage) break;
                                long old = p.Wage; p.Wage = it.Amount;
                                GameLog.Event(today, $"sözleşme maddesi ({club.Name}, {p.Name}): {it.N} lig maçı → maaş {Money.Format(old)} → {Money.Format(p.Wage)}");
                                if (HumanSeat(club)) Post(club.Seat, InboxKind.Player, $"{p.Name}: wage rise", $"**{p.Name}** has played **{it.N}** league games under his contract: his wage rises from {Money.Format(old)} to **{Money.Format(p.Wage)}** a year.");
                                break;
                        }
                    }
                }
                if (total <= 0) continue;
                var opp = World.GetClub(clubId == m.HomeClubId ? m.AwayClubId : m.HomeClubId);
                Finance.Book(club, today, FinanceKind.Bonuses, -total, m.Competition, $"appearance and goal bonuses {(clubId == m.HomeClubId ? "v" : "at")} {opp?.Name}");
                GameLog.Event(today, $"sözleşme primleri ({club.Name}): {Money.Format(total)} (maç başı, gol, asist)");
            }
        }

        /// <summary>Sezon sonu günü: yarışma primleri (kulüp başardıysa, oyuncu kulüpteyse — kasadan, Bonuses) ve yıllık maaş artışı (sözleşmesi sonraki sezona süren oyuncuda);
        /// insan menajere kulüp başına tek mesaj.</summary>
        private void ContractsSeasonEnd()
        {
            var today = World.Calendar.Today; var c = GameConfig.Current;
            foreach (var club in World.Clubs.OrderBy(x => x.Id))
            {
                var players = club.PlayerIds.Concat(club.YouthPlayerIds).Select(World.GetPlayer).Where(p => p != null && p.Clauses.Count > 0).OrderBy(p => p.Id).ToList();
                if (players.Count == 0) continue;
                int rank = MoraleModel.LeagueRank(World, club.Id);
                bool title = rank == 1, topFour = rank >= 1 && rank <= 4, cup = World.FaCup != null && World.FaCup.WinnerId == club.Id, euro = World.EuroCompetitions.Any(e => e.WinnerId == club.Id);
                long total = 0; var lines = new List<string>();
                foreach (var p in players)
                {
                    foreach (var it in p.Clauses)
                    {
                        bool won = it.Kind == ContractItemKind.LeagueTitleBonus ? title : it.Kind == ContractItemKind.TopFourBonus ? topFour : it.Kind == ContractItemKind.FaCupBonus ? cup : it.Kind == ContractItemKind.EuropeanCupBonus && euro;
                        if (won) { total += it.Amount; lines.Add($"**{p.Name}** — {ContractAi.Describe(it)}"); }
                    }
                    var rise = p.Clause(ContractItemKind.YearlyWageRise);
                    if (rise != null && p.ContractUntil > today.Year)
                    {
                        long old = p.Wage, step = Math.Max(1, c.ContractFeeStep);
                        p.Wage = (long)Math.Round(p.Wage * (1 + rise.N / 100.0) / step) * step;
                        lines.Add($"**{p.Name}** — wage rises {rise.N}%: {Money.Format(old)} to {Money.Format(p.Wage)} a year");
                        GameLog.Event(today, $"sözleşme maddesi ({club.Name}, {p.Name}): yıllık artış %{rise.N} → maaş {Money.Format(old)} → {Money.Format(p.Wage)}");
                    }
                }
                if (total > 0)
                {
                    Finance.Book(club, today, FinanceKind.Bonuses, -total, null, "competition bonuses (player contracts)");
                    GameLog.Event(today, $"sözleşme primleri ({club.Name}): yarışma primleri {Money.Format(total)}");
                }
                if (lines.Count > 0 && HumanSeat(club))
                    Post(club.Seat, InboxKind.Player, "Contracts: season-end bonuses and wage rises", string.Join("\n\n", lines) + (total > 0 ? $"\n\nCompetition bonuses paid: **{Money.Format(total)}**." : ""));
            }
        }

        /// <summary>Oyuncu from kulübünden bonservisle ayrılırken: eski sözleşmesindeki satış payı (SellOnPct) oyuncuya ödenir — satan kulübün kasasından (Transfer Fees).</summary>
        private void ContractSellOn(Player p, Club from, long fee, List<ContractItem> clauses)
        {
            if (p == null || from == null || fee <= 0 || clauses == null) return;
            var so = clauses.FirstOrDefault(i => i.Kind == ContractItemKind.SellOnPct); if (so == null) return;
            long step = Math.Max(1, GameConfig.Current.ContractFeeStep);
            long due = (long)Math.Round(fee * so.N / 100.0) / step * step; if (due <= 0) return;
            Finance.Book(from, World.Calendar.Today, FinanceKind.TransferFees, -due, null, p.Name + " (player's share of the fee)");
            GameLog.Event(World.Calendar.Today, $"sözleşme maddesi ({from.Name}, {p.Name}): oyuncunun satış payı %{so.N} → {Money.Format(due)}");
            if (HumanSeat(from)) Post(from.Seat, InboxKind.Transfer, $"{p.Name}: his share of the fee", $"**{p.Name}** takes **{Money.Format(due)}** ({so.N}%) of his {Money.Format(fee)} transfer fee under the terms of his contract.", playerId: p.Id);
        }
    }
}
