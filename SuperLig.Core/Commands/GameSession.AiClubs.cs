using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using SuperLig.Core.Sim;
using SuperLig.Core.WorldGen;

namespace SuperLig.Core.Commands
{
    /// <summary>
    /// YAPAY ZEKÂ KULÜPLERİNİN PAZARI — günlük akış (karar; tasarım §9 "Yapay zekâ kulüplerinin pazarı"; kurallar Sim.AiClubs). Her gün ilerleyişinde (AiClubsDaily):
    ///   1) sanal bütçesi bu sezon için kurulmamış kulüplerin bütçesi kurulur (AiClubs.EnsureSeason);
    ///   2) karar günü gelen oyuncular seçer (PlayerChoicesDaily — aşağıda "Oyuncunun seçimi");
    ///   3) pazar açıksa alım hakkı olan her kulüp kurayla pazara çıkar (ligi oynanan kulüp dönem hakkıyla; ligi oynanmayan kulüp yalnız ayrılanın yerine — satılan, bırakılan ve futbolu bırakan
    ///      her A takım oyuncusu bir hak; önce serbest oyuncu arar): bulduğu oyuncuyu o gün alır (AiTransfer); oyuncuyla bir insan menajerin teklifi ya da görüşmesi sürüyorsa transfer
    ///      beklemeye alınır (World.AiMoves — yapay zekâ talibi), o menajerlere haber gider ve oyuncu karar günü seçer.
    /// OYUNCUNUN SEÇİMİ (karar; tasarım §9 "Oyuncunun seçimi"): imza oyuncuyu bağlamaz. Karar günü (ChoiceDay: yapay zekâ talibinin günü ya da imzalı anlaşmanın soru günü — aynı oyuncunun bütün
    /// taliplerinde aynı gün) oyuncu o güne kadar anlaştığı kulüpler arasında seçer (PlayerChoice): puan = −fark + maaş puanı + kura (ClubAppeal.ChoiceScore). İnsan kulübünü seçerse anlaşma
    /// Chosen olur, onay sorusu o menajere gelir, ötekilerin anlaşması, teklifi ve görüşmesi düşer; yapay zekâ kulübünü seçerse transfer o gün gerçekleşir. Rakip yoksa oyuncu tek talibini seçer.
    /// O güne kadar imzalayamayan menajer seçime giremez. YAPAY ZEKÂ TALİBİ iki yoldan çıkar: kulübün pazar kurası menajerin peşindeki oyuncuya denk gelir, ya da menajer yapay zekâ kulübüyle
    /// bonserviste anlaşınca (serbest oyuncuda görüşme açılınca) kurayla (AiRivalDraw: AiRivalPct, oyuncu + pazar dönemi başına tek kura; talip aynı bonservisi verir, alım hakkından düşer).
    /// Görüşme, onay adımı ve imza haberi yoktur; transferler Transfer News'e girer (World.AiTransfers). Para kasadan değil sanal bütçeden akar. İnsan kulübünün oyuncusunu yapay zekâ kulübü
    /// yine teklifle alır (GameSession.Sales) — teklifin tavanı kullanılabilir bütçeyi aşmaz, tamamlanan alım bütçeden düşer (AiBoughtFromHuman); insan kulübüne satış bütçeye eklenir ve kulüp
    /// yerine alım yapmak için bir hak kazanır (AiSoldToHuman).
    /// </summary>
    public sealed partial class GameSession
    {
        /// <summary>Oyuncuyla işi süren insan menajerlerin koltukları: açık ya da kulüple anlaşılmış transfer teklifi, süren sözleşme görüşmesi ya da onaylanmamış anlaşma (ön sözleşme dâhil), açık kiralık teklifi.</summary>
        private List<int> AiHumanSeats(Player p)
        {
            var seats = new List<int>();
            void Add(int s) { if (SeatHere(s) && !seats.Contains(s)) seats.Add(s); }
            foreach (var b in World.Bids) if (b.PlayerId == p.Id && b.BuyerSeat >= 0 && (b.Open || b.Status == BidStatus.Accepted)) Add(b.BuyerSeat);
            foreach (var d in World.Deals) if (d.PlayerId == p.Id && !d.Sale && !d.Renewal && d.Active && !d.Confirmed) Add(d.Seat);
            foreach (var b in World.LoanBids) if (b.PlayerId == p.Id && b.BuyerSeat >= 0 && b.Open) Add(b.BuyerSeat);
            return seats;
        }

        /// <summary>Yapay zekâ kulübü insan kulübüne oyuncu sattı (transfer tamamlandı): garanti bonservisin SaleToTransferBudgetPct'si sanal bütçesine girer; kulüp yerine oyuncu almak için
        /// bir hak kazanır — ligi oynanmayan, tam kadroyla yüklü kulüp de (sattığının yerine alır; pazar kapalıysa hak sıradaki döneme kalır). Havuz kulübü (Club.PoolOnly) hak kazanmaz: satar, almaz.</summary>
        private void AiSoldToHuman(Club seller, Player p, long fee)
        {
            if (seller == null || seller.IsHuman) return;
            seller.AiBudget += Finance.SaleToBudget(fee);
            bool right = GameConfig.Current.AiMarketOn && !seller.PoolOnly;
            if (right) seller.AiBuysLeft++;
            GameLog.Event(World.Calendar.Today, $"yapay zekâ pazarı — insan kulübüne satış ({seller.Name}, {p.Name}): bütçe +{Money.Format(Finance.SaleToBudget(fee))} → {Money.Format(seller.AiBudget)}{(right ? $"; alım hakkı {seller.AiBuysLeft}" : "")}");
        }

        /// <summary>Yapay zekâ kulübü insan kulübünden oyuncu aldı (satış tamamlandı): garanti bonservis sanal bütçesinden düşer, dönemin alım hakkından biri kullanılmış sayılır.</summary>
        private void AiBoughtFromHuman(Club buyer, Player p, long fee)
        {
            if (buyer == null || buyer.IsHuman) return;
            buyer.AiBudget -= fee;
            if (buyer.AiBuysLeft > 0) buyer.AiBuysLeft--;
            GameLog.Event(World.Calendar.Today, $"yapay zekâ pazarı — insan kulübünden alım ({buyer.Name}, {p.Name}): bütçe −{Money.Format(fee)} → {Money.Format(buyer.AiBudget)}; alım hakkı {buyer.AiBuysLeft}");
        }

        private readonly AiClubs.OvrCache _aiOvr = new AiClubs.OvrCache();   // pazarın OVR önbelleği (oturum boyunca; her soruluşta doğrulanır)

        /// <summary>Her gün ilerleyişinde: yapay zekâ kulüplerinin sanal bütçesi, bekleyen alımları ve pazarı (sınıf özetine bakın). Maçsız kuru çalıştırma araçları da çağırır.</summary>
        public void AiClubsDaily()
        {
            var w = World; var cfg = GameConfig.Current;
            if (w.Draft != null && !w.Draft.Resolved) return;
            var today = w.Calendar.Today.Date; int day = w.Calendar.DayIndex;
            int set = AiClubs.EnsureSeason(w);
            if (set > 0)
            {
                var keepFrom = w.SeasonStartDate.AddYears(-1);   // süren ve bir önceki sezonun transferleri tutulur
                w.AiTransfers.RemoveAll(t => t.Date.Date < keepFrom);
                GameLog.Event(today, $"yapay zekâ pazarı — sezon {w.Calendar.Season} bütçeleri: {set} kulüp, toplam {Money.Format(w.Clubs.Where(c => !c.IsHuman).Sum(c => c.AiBudget))}");
            }
            PlayerChoicesDaily();   // karar günü gelen oyuncular (gün ilerleyişinde onay sorularından önce de çağrılır; ikinci çağrı boş geçer)
            var mk = AiClubs.Market(w);
            if (!cfg.AiMarketOn) return;
            AiClubs.Ctx ctx = null; int tried = 0, done = 0, waiting = 0, swaps = 0;
            foreach (var club in w.Clubs)
            {
                if (club.IsHuman || club.PoolOnly) continue;   // havuz kulübü (oyunda yalnız kaliteli oyuncuları olan kulüp) oyuncu almaz, fazla listelemez
                if (!mk.Open)
                {
                    if (club.AiWindow != 0) { club.AiWindow = 0; club.AiBuysLeft = 0; foreach (var q in w.PlayersOf(club)) q.TransferListed = false; }   // dönem kapandı: kullanılmayan hak yanar, transfer listesi boşalır
                    continue;
                }
                bool trades = AiClubs.Trades(w, club);
                if (!trades && club.AiBuysLeft <= 0) continue;   // ligi oynanmayan kulüp: dönem hakkı yoktur, yalnız sattığının yerine alır (satışta kazandığı hak)
                if (club.AiWindow != mk.Id)
                {
                    club.AiWindow = mk.Id;   // dönem kapanınca kullanılmayan hak yanar (yukarıda)
                    if (trades)
                    {
                        club.AiBuysLeft += AiClubs.Quota(w, club, mk);   // dönemin hakkı (pazar kapalıyken kazanılan haklar üstüne)
                        var excess = AiClubs.Excess(w, club);   // kalabalık kadro: fazlalar transfer listesine
                        foreach (var q in excess) q.TransferListed = true;
                        if (excess.Count > 0) GameLog.Event(today, $"yapay zekâ pazarı — {club.Name}: kadro {club.PlayerIds.Count} (sınır {cfg.AiSquadMax}); transfer listesine {string.Join(", ", excess.Select(q => $"{q.Name} ({q.Position} {q.Ovr}, {q.Age})"))}");
                    }
                }
                if (club.AiBuysLeft <= 0 || club.PlayerIds.Count >= cfg.AiSquadMax) continue;   // hakkı yok ya da kadrosu dolu (satana kadar almaz)
                int daysLeft = Math.Max(1, (int)(mk.Closes - today).TotalDays);
                if (MoraleModel.Unit(MoraleModel.Salt(w.Settings.Seed, club.Id, day, AiClubs.ItDay)) * daysLeft >= club.AiBuysLeft) continue;   // bugün pazara çıkmıyor
                if (ctx == null) ctx = AiClubs.Ctx.Build(w, mk, _aiOvr);
                tried++;
                Func<Player, DateTime?> decision = p => AiHumanSeats(p).Count > 0 ? AiDecisionDay(club, p) : (DateTime?)null;
                string log = null; AiClubs.Deal deal = null;
                if (!trades) deal = AiClubs.FindDeal(ctx, club, mk, decision, out log, freeOnly: true);   // ligi oynanmayan kulüp: ayrılanın yerine önce serbest oyuncu
                if (deal == null) deal = AiClubs.FindDeal(ctx, club, mk, decision, out log);
                if (deal == null) { GameLog.Event(today, $"yapay zekâ pazarı — {club.Name}: {log}"); continue; }
                var seats = AiHumanSeats(deal.P);
                if (seats.Count > 0)
                {
                    if (MarketCheck(deal.P, deal.Seller, club, deal.Fee, null, null, out _) != null) continue;
                    club.AiBuysLeft--;
                    AiRivalAdd(deal.P, club, deal.Seller, deal.Fee, AiDecisionDay(club, deal.P), seats, log);
                    ctx.Blocked.Add(deal.P.Id); waiting++;
                    continue;
                }
                if (!TryAiPurchase(deal, club, log)) continue;
                if (deal.Exchange != null) { ctx.Moved(deal.Exchange, club, deal.Seller); swaps++; }
                ctx.Moved(deal.P, deal.Seller, club); done++;
            }
            if (tried > 0) GameLog.Event(today, $"yapay zekâ pazarı: pazara çıkan {tried} kulüp, transfer {done}{(swaps > 0 ? $" ({swaps} takaslı)" : "")}, bekleyen {waiting}");
            AiLoansDaily(mk, ref ctx);   // yapay zekâ kulüpleri arasında kiralık (alımlardan sonra: bugün kulüp değiştiren oyuncu kiralanmaz)
            AiTransferNewsDaily();
        }

        /// <summary>Transferi haber olan kulüpler — BÜYÜK LİGLERİN BÜYÜK KULÜPLERİ (karar; GameConfig.NewsPremierClubs / NewsBigLeagues / NewsBigClubs): Premier League'in en itibarlı
        /// NewsPremierClubs kulübü ve öteki büyük liglerin en itibarlı NewsBigClubs'ar kulübü (ligin itibar sırası; ClubAppeal.RepOvr — FM27'nin itibarı). İnsan kulübü sıraya girmez
        /// (onun transferi imza haberidir).</summary>
        private HashSet<int> NewsClubIds()
        {
            var w = World; var cfg = GameConfig.Current; var set = new HashSet<int>();
            foreach (var c in w.Clubs.Where(c => !c.IsHuman && c.InSuperLig).OrderByDescending(c => ClubAppeal.RepOvr(w, c)).ThenBy(c => c.Id).Take(Math.Max(0, cfg.NewsPremierClubs))) set.Add(c.Id);
            if (cfg.NewsBigLeagues != null && cfg.NewsBigClubs > 0)
                foreach (string key in cfg.NewsBigLeagues)
                    foreach (var c in w.Clubs.Where(c => !c.IsHuman && c.LeagueKey == key).OrderByDescending(c => ClubAppeal.RepOvr(w, c)).ThenBy(c => c.Id).Take(cfg.NewsBigClubs)) set.Add(c.Id);   // itibar sırası (FM27; verisi olmayan kulüp Best XI'iyle)
            return set;
        }

        /// <summary>TRANSFER HABERİ (karar; GameConfig.AiTransferNews): yapay zekâ kulüplerinin BUGÜNKÜ transferlerinden haber değeri olanlar — ALAN kulüp büyük liglerin büyük
        /// kulüplerinden biri (NewsClubIds) VE bonservis NewsMinFee ve üstü (bedelsiz ve küçük alım haber olmaz; takasta nakit kısmı sayılır); bonservisi NewsAnyClubFee ve üstü olan
        /// transfer KULÜBE BAKILMADAN haberdir (karar). Büyük kulübün satışı kendi başına haber olmaz — oturan bütün menajerlerin gelen kutusuna tek mesajda düşer (bonservis sırasıyla; tek transferde başlık imza haberininki gibidir).
        /// Takasta iki oyuncu tek satırda yazılır ("… for €X plus Y" / "… in exchange for Y").
        /// Öteki transferler gelen kutusuna gelmez; hepsi Transfers › Transfer News sekmesindedir.</summary>
        private void AiTransferNewsDaily()
        {
            var w = World; var cfg = GameConfig.Current; if (!cfg.AiTransferNews) return;
            var today = w.Calendar.Today.Date;
            var todays = w.AiTransfers.Where(t => t.Date.Date == today).ToList(); if (todays.Count == 0) return;
            var big = NewsClubIds();
            var news = todays.Where(t => big.Contains(t.ToClubId) && t.Fee >= cfg.NewsMinFee || cfg.NewsAnyClubFee > 0 && t.Fee >= cfg.NewsAnyClubFee)
                .OrderByDescending(t => t.Fee).ThenBy(t => t.Id).ToList();   // büyük kulübün eşiğin üstündeki alımı (satışı haber olmaz) ya da kim alırsa alsın çok büyük transfer
            if (news.Count == 0) return;
            var lines = new List<string>(); string title = null; int onlyPlayer = 0; var told = new HashSet<int>();
            foreach (var t in news)
            {
                if (told.Contains(t.Id)) continue;   // takasın öteki oyuncusu: aynı satırda yazıldı
                var p = w.GetPlayer(t.PlayerId); var to = w.GetClub(t.ToClubId); var from = t.FromClubId != 0 ? w.GetClub(t.FromClubId) : null; if (p == null || to == null) continue;
                var other = from == null ? null : TransferNews.ExchangePartner(w.AiTransfers, w.AiTransfers.IndexOf(t));   // takas: karşı yöne geçen oyuncu (ardışık kayıt)
                var op = other != null ? w.GetPlayer(other.PlayerId) : null;
                if (op != null)
                {
                    told.Add(other.Id);
                    lines.Add(t.Fee > 0 ? $"**{to.Name}** have signed **{p.Name}** from {from.Name} for {Money.Format(t.Fee)} plus **{op.Name}**."
                            : other.Fee > 0 ? $"**{to.Name}** have signed **{p.Name}** from {from.Name} in part-exchange for **{op.Name}**."
                            : $"**{to.Name}** have signed **{p.Name}** from {from.Name} in exchange for **{op.Name}**.");
                }
                else lines.Add($"**{to.Name}** have signed **{p.Name}**{(from != null ? $" from {from.Name}" : "")}{(t.Fee > 0 ? $" for {Money.Format(t.Fee)}" : from != null ? " on a free transfer" : " as a free agent")}.");
                if (title == null) { title = $"{to.Name} sign {p.Name}"; onlyPlayer = p.Id; }
            }
            if (lines.Count == 0) return;
            if (lines.Count > 1) { title = $"Transfer news: {lines.Count} deals"; onlyPlayer = 0; }
            string body = string.Join("\n", lines);
            for (int seat = 0; seat < World.HumanSeats; seat++) if (SeatOccupied[seat]) Post(seat, InboxKind.Press, title, body, playerId: onlyPlayer);
            GameLog.Event(today, $"transfer haberi: bugünkü {todays.Count} yapay zekâ transferinden {lines.Count} tanesi gelen kutusuna (haber kulübü {big.Count})");
        }

        // ---------- Yapay zekâ kulüpleri arasında kiralık ----------

        /// <summary>İnsan menajerlerin peşinde olduğu oyuncular: açık ya da kulüple anlaşılmış transfer teklifi, açık ya da anlaşılmış kiralık teklifi, süren sözleşme görüşmesi ya da anlaşma, kısa liste.
        /// Yapay zekâ kulüpleri bu oyuncuları birbirine kiralamaz (karar: kiralıktaki oyuncuya teklif yapılamaz — menajerin peşindeki oyuncu sezon boyu kapanmasın).</summary>
        private HashSet<int> HumanChased()
        {
            var set = new HashSet<int>();
            foreach (var b in World.Bids) if (b.BuyerSeat >= 0 && (b.Open || b.Status == BidStatus.Accepted)) set.Add(b.PlayerId);
            foreach (var b in World.LoanBids) if (b.BuyerSeat >= 0 && (b.Open || b.Status == BidStatus.Accepted)) set.Add(b.PlayerId);
            foreach (var d in World.Deals) if (!d.Sale && !d.Renewal && d.Active) set.Add(d.PlayerId);
            foreach (var hc in World.Clubs) if (hc.IsHuman) set.UnionWith(hc.ShortlistIds);
            return set;
        }

        /// <summary>
        /// YAPAY ZEKÂ KULÜPLERİ ARASINDA KİRALIK — her gün, pazar açıkken (karar; tasarım §9 "Yapay zekâ kulüpleri arasında kiralık"; GameConfig.AiLoanOn). Ligi oynanan yapay zekâ kulübü
        /// (AiClubs.Borrows) dönemin kiralama hakkından (AiClubs.LoanQuota; bu dönemde kiraladıkları düşülür) kalanı varsa, A takımı AiSquadMax'ın ve kiralık oyuncusu LoanMaxIn'in altındaysa
        /// her gün kalan hak ÷ dönemin kalan günü olasılıkla dener (dönemin son günü kalan hakkıyla dener): AiClubs.FindLoan oyuncuyu bulursa kiralık o gün başlar (AiLoanExecute).
        /// Sayaçlar World.Loans'tan kurulur — kayda yeni alan girmez.
        /// </summary>
        private void AiLoansDaily(AiClubs.MarketState mk, ref AiClubs.Ctx ctx)
        {
            var w = World; var cfg = GameConfig.Current;
            if (!cfg.AiLoanOn || !mk.Open) return;
            var today = w.Calendar.Today.Date; int day = w.Calendar.DayIndex, daysLeft = Math.Max(1, (int)(mk.Closes - today).TotalDays);
            var since = AiClubs.MarketStart(w, mk);
            var liveIn = new Dictionary<int, int>(); var liveOut = new Dictionary<int, int>(); var taken = new Dictionary<int, int>();
            void Inc(Dictionary<int, int> d, int id) { d[id] = (d.TryGetValue(id, out int n) ? n : 0) + 1; }
            int Get(Dictionary<int, int> d, int id) => d.TryGetValue(id, out int n) ? n : 0;
            foreach (var l in w.Loans)
            {
                if (l.Live) { Inc(liveIn, l.ToClubId); Inc(liveOut, l.FromClubId); }
                if (l.Status != LoanStatus.Cancelled && l.AgreedOn.Date >= since) Inc(taken, l.ToClubId);   // bu dönemde kiraladıkları (insan kulübünden kiraladığı da sayılır)
            }
            HashSet<int> chased = null; int tried = 0, done = 0;
            foreach (var club in w.Clubs)
            {
                if (!AiClubs.Borrows(w, club)) continue;
                int left = AiClubs.LoanQuota(w, club, mk) - Get(taken, club.Id);
                if (left <= 0 || club.PlayerIds.Count >= cfg.AiSquadMax || Get(liveIn, club.Id) >= cfg.LoanMaxIn) continue;
                if (MoraleModel.Unit(MoraleModel.Salt(w.Settings.Seed, club.Id, day, AiClubs.ItLoanDay)) * daysLeft >= left) continue;   // bugün denemiyor
                if (ctx == null) ctx = AiClubs.Ctx.Build(w, mk, _aiOvr);
                if (chased == null) chased = HumanChased();
                tried++;
                var pick = AiClubs.FindLoan(ctx, club, c => Get(liveOut, c.Id), p => chased.Contains(p.Id), out string log);
                if (pick == null) { GameLog.Event(today, $"yapay zekâ kiralığı — {club.Name}: {log}"); continue; }
                if (!AiLoanExecute(pick, club, log)) continue;
                ctx.Loaned(pick.P, pick.From, club);
                Inc(liveIn, club.Id); Inc(liveOut, pick.From.Id); Inc(taken, club.Id); done++;
            }
            if (tried > 0) GameLog.Event(today, $"yapay zekâ kiralığı: deneyen {tried} kulüp, kiralık {done}");
        }

        /// <summary>Yapay zekâ kulüpleri arasındaki kiralığı kurar ve başlatır: teklif kaydı yoktur (PlayerLoan.BidId 0), para akmaz (LoanSettle). Şartlar: sezon sonuna kadar; uyum ≥ LoanStarterFit ise
        /// Regular Starter, değilse Squad Player sözü; kupa maçında oynar, sahibine karşı oynamaz; geri çağırma hakkı yoktur — söz üst üste tutulmazsa veren kulüp kurayla çağırır (LoansMonthly).
        /// Oyuncu bugün kiralayan kulübün A takımına geçer (StartLoan); kiralık Transfer News'e World.Loans'tan girer.</summary>
        private bool AiLoanExecute(AiClubs.LoanPick pick, Club to, string note)
        {
            var w = World; var today = w.Calendar.Today.Date; var c = GameConfig.Current; var p = pick.P; var from = pick.From;
            if (p.ClubId != from.Id || to == from || to.IsHuman || from.IsHuman || !AiClubs.Market(w).Open ||
                !from.PlayerIds.Contains(p.Id) && !from.YouthPlayerIds.Contains(p.Id) ||
                to.PlayerIds.Count >= c.AiSquadMax || to.PlayerIds.Contains(p.Id) || w.LoanLive(p.Id) != null ||
                w.Loans.Count(l => l.Live && l.ToClubId == to.Id) >= c.LoanMaxIn ||
                w.Loans.Count(l => l.Live && l.FromClubId == from.Id) >= c.AiLoanMaxOut ||
                w.AiMoves.Any(m => m.PlayerId == p.Id) || w.Deals.Any(d => d.PlayerId == p.Id && d.Bound)) return false;
            bool youth = from.YouthPlayerIds.Contains(p.Id);
            var terms = new LoanTerms { PlayingWagePct = 100, UnusedWagePct = 100, Duration = LoanDuration.EndOfSeason, CupMatches = true, AgainstOwnTeam = false,
                                        PlayingTime = pick.Fit >= c.LoanStarterFit ? LoanPlayingTime.RegularStarter : LoanPlayingTime.SquadPlayer };
            var loan = new PlayerLoan { Id = w.Loans.Count + 1, PlayerId = p.Id, FromClubId = from.Id, ToClubId = to.Id, Terms = terms, Status = LoanStatus.Arranged, AgreedOn = today, Starts = today, Ends = LoanEndDate(terms.Duration, today) };
            w.Loans.Add(loan);
            StartLoan(loan);
            if (loan.Status != LoanStatus.Active) return false;
            GameLog.Event(today, $"yapay zekâ kiralığı — KİRALIK ({to.Name} ← {p.Name}, {from.Name}{(youth ? " U21" : "")}): {p.Position} {pick.Ovr}, {p.Age} yaş, tahmin {AiClubs.ObservedPotential(w, to, p, pick.Ovr)}; uyum {pick.Fit:+0.0;-0.0;0.0}, söz {LoanAi.PlayingTimeLabel(terms.PlayingTime)}; dönüş {loan.Ends:dd.MM.yyyy}; kadro {to.PlayerIds.Count} — {note}");
            return true;
        }

        // ---------- Oyuncunun seçimi ----------

        /// <summary>Oyuncunun karar günü: yapay zekâ talibinin günü ya da imzalanmış, oyuncunun henüz seçmediği anlaşmaların en erken soru günü; yarış yoksa null. exceptDealId: sayılmayacak anlaşma.</summary>
        public DateTime? ChoiceDay(int playerId, int exceptDealId = 0)
        {
            DateTime? d = null;
            foreach (var m in World.AiMoves) if (m.PlayerId == playerId && (d == null || m.DueOn.Date < d.Value)) d = m.DueOn.Date;
            foreach (var x in World.Deals)
                if (x.PlayerId == playerId && x.Id != exceptDealId && x.AwaitingConfirm && !x.Chosen && x.ConfirmOn.HasValue && (d == null || x.ConfirmOn.Value.Date < d.Value)) d = x.ConfirmOn.Value.Date;
            return d;
        }

        /// <summary>Anlaşmanın rakipleri (arayüz ve mesajlar): oyuncunun henüz seçmediği imzalı anlaşmada, onunla anlaşmış öteki kulüpler — insan kulüpleri ve yapay zekâ talibi. Yoksa boş.</summary>
        public List<Club> ChoiceRivals(TransferDeal deal)
        {
            var list = new List<Club>();
            if (deal == null || !deal.AwaitingConfirm || deal.Chosen) return list;
            foreach (var x in World.Deals)
                if (x.PlayerId == deal.PlayerId && x.Id != deal.Id && x.AwaitingConfirm && !x.Chosen) { var c = World.GetClub(x.BuyerClubId); if (c != null && !list.Contains(c)) list.Add(c); }
            foreach (var m in World.AiMoves) if (m.PlayerId == deal.PlayerId) { var c = World.GetClub(m.BuyerClubId); if (c != null && !list.Contains(c)) list.Add(c); }
            return list;
        }

        /// <summary>Oyuncu karar aşamasında mı (arayüz): anlaşma imzalı, oyuncu henüz seçmedi ve en az bir rakip kulüp var — karar günü anlaşmanın soru günüdür (ConfirmOn).</summary>
        public bool Deciding(TransferDeal deal) => deal != null && deal.AwaitingConfirm && !deal.Chosen && ChoiceRivals(deal).Count > 0;

        /// <summary>Kulüp adları tek cümlede, kalın: "**A**", "**A** and **B**", "**A**, **B** and **C**".</summary>
        private static string ClubNames(IEnumerable<Club> clubs)
        {
            var n = clubs.Select(c => $"**{c.Name}**").ToList();
            return n.Count == 0 ? "" : n.Count == 1 ? n[0] : string.Join(", ", n.Take(n.Count - 1)) + " and " + n[n.Count - 1];
        }

        /// <summary>Yapay zekâ talibinin karar günü: oyuncunun süren yarışı varsa onun günü, yoksa AiSnatchWarnDays gün sonra.</summary>
        private DateTime AiDecisionDay(Club buyer, Player p) => ChoiceDay(p.Id) ?? World.Calendar.Today.Date.AddDays(AiClubs.WarnDays(World, buyer, p));

        /// <summary>Yapay zekâ talibini kaydeder (World.AiMoves) ve oyuncuyla işi süren menajerlere haber verir.</summary>
        private void AiRivalAdd(Player p, Club buyer, Club seller, long fee, DateTime due, List<int> seats, string log)
        {
            var w = World; var today = w.Calendar.Today.Date;
            w.AiMoves.Add(new AiMove { PlayerId = p.Id, BuyerClubId = buyer.Id, SellerClubId = seller?.Id ?? 0, Fee = fee, Since = today, DueOn = due });
            string when = due.ToString("d MMMM", GameConfig.Culture);
            string body = (seller != null ? $"**{buyer.Name}** have agreed a fee with {seller.Name} for **{p.Name}**." : $"**{buyer.Name}** have offered **{p.Name}** a contract.")
                        + $" He will decide on **{when}** between the clubs he has agreed terms with.";
            foreach (int s in seats) Post(s, InboxKind.Transfer, $"{buyer.Name} want {p.Name}", body, playerId: p.Id);
            GameLog.Event(today, $"yapay zekâ pazarı — TALİP ({buyer.Name} ← {p.Name}, {seller?.Name ?? "serbest"}; {Money.Format(fee)}): insan menajerin işi sürüyor (koltuk {string.Join(", ", seats)}), karar günü {due:dd.MM.yyyy}; {log}");
        }

        /// <summary>YAPAY ZEKÂ TALİBİ — KURA: insan menajer yapay zekâ kulübüyle bonserviste anlaştı (seller, fee) ya da serbest oyuncuyla görüşmeye başladı (seller null). Pazar açıksa ve oyuncunun
        /// talibi yoksa, oyuncu + pazar dönemi başına tek kura AiRivalPct olasılıkla tutar; tutarsa uygun kulüp aranır (AiClubs.FindRival) — bulunursa alım hakkından biri düşer, transfer karar
        /// gününe kadar bekler. Karar günü döneme sığmıyorsa talip çıkmaz. İnsan kulübünün oyuncusunda talip çıkmaz (yapay zekâ kulübü onu teklifle alır — GameSession.Sales).</summary>
        private void AiRivalDraw(Player p, Club human, Club seller, long fee)
        {
            var w = World; var cfg = GameConfig.Current; var today = w.Calendar.Today.Date;
            if (!cfg.AiMarketOn || cfg.AiRivalPct <= 0 || p == null || seller != null && seller.IsHuman) return;
            var mk = AiClubs.Market(w); if (!mk.Open) return;
            if (w.AiMoves.Any(m => m.PlayerId == p.Id) || w.Deals.Any(d => d.PlayerId == p.Id && d.Bound)) return;
            long salt = MoraleModel.Salt(w.Settings.Seed, p.Id, mk.Id, AiClubs.ItRival);
            double roll = MoraleModel.Unit(salt) * 100;
            if (roll >= cfg.AiRivalPct) { GameLog.Event(today, $"yapay zekâ talibi — kura tutmadı ({p.Name}; {human?.Name}): zar {roll:0} ≥ %{cfg.AiRivalPct:0}"); return; }
            var rival = AiClubs.FindRival(w, mk, _aiOvr, p, seller, fee, salt, out int n);
            if (rival == null) { GameLog.Event(today, $"yapay zekâ talibi — uygun kulüp yok ({p.Name}; {human?.Name}; bonservis {Money.Format(fee)})"); return; }
            var due = AiDecisionDay(rival, p);
            if (due >= mk.Closes) { GameLog.Event(today, $"yapay zekâ talibi — karar günü döneme sığmıyor ({rival.Name} ← {p.Name}; {due:dd.MM.yyyy})"); return; }
            if (MarketCheck(p, seller, rival, fee, null, null, out _) != null) return;
            rival.AiBuysLeft--;
            AiRivalAdd(p, rival, seller, fee, due, AiHumanSeats(p), $"kurayla talip (zar {roll:0} < %{cfg.AiRivalPct:0}; aday {n}); alım hakkı {rival.AiBuysLeft}");
        }

        /// <summary>Her gün (onay sorularından önce): karar günü gelen oyuncular seçer — bekleyen yapay zekâ alımının günü ya da imzalı, henüz seçilmemiş anlaşmanın soru günü geldiyse (PlayerChoice).</summary>
        private void PlayerChoicesDaily()
        {
            var w = World; if (w.AiMoves.Count == 0 && !w.Deals.Any(d => d.AwaitingConfirm && !d.Chosen)) return;
            var today = w.Calendar.Today.Date; var ids = new SortedSet<int>();
            foreach (var m in w.AiMoves) if (m.DueOn.Date <= today) ids.Add(m.PlayerId);
            foreach (var d in w.Deals) if (d.AwaitingConfirm && !d.Chosen && d.ConfirmOn.HasValue && d.ConfirmOn.Value.Date <= today) ids.Add(d.PlayerId);
            foreach (int id in ids) PlayerChoice(id);
        }

        /// <summary>
        /// OYUNCUNUN SEÇİMİ: oyuncu, anlaştığı kulüpler arasında karar verir. Talipler: sözleşmesi imzalanmış, henüz seçilmemiş insan anlaşmaları ve bekleyen yapay zekâ alımı (geçersiz kalan —
        /// oyuncu kulüp değiştirdi, futbolu bırakıyor, kiralığı anlaşıldı, başka kulübe bağlandı — önce düşer, kulübün hakkı geri gelir).
        ///   · tek talip: insan anlaşmasıysa oyuncu onu seçer (PlayerChose); yapay zekâ alımıysa transfer gerçekleşir (imzaya yetişemeyen menajerlerin teklifleri ve görüşmeleri düşer);
        ///   · birden çok talip: puanı en yüksek kulüp (ClubAppeal.ChoiceScore; eşitlikte küçük kulüp id'si) — insan kulübüyse PlayerChose, yapay zekâ kulübüyse AiTransferExecute.
        /// </summary>
        private void PlayerChoice(int playerId)
        {
            var w = World; var today = w.Calendar.Today.Date; var p = w.GetPlayer(playerId);
            var moves = w.AiMoves.Where(m => m.PlayerId == playerId).OrderBy(m => m.BuyerClubId).ToList();
            var approved = new Dictionary<AiMove, MarketLeg>();
            foreach (var m in moves.ToList())
            {
                var buyer = w.GetClub(m.BuyerClubId);
                var seller = m.SellerClubId == 0 ? null : w.GetClub(m.SellerClubId);
                string why = MarketCheck(p, seller, buyer, m.Fee, null, m, out var leg);
                if (m.SellerClubId != 0 && seller == null) why = "satıcı bulunamadı";
                if (why == null) { approved.Add(m, leg); continue; }
                w.AiMoves.Remove(m); moves.Remove(m);
                if (buyer != null && buyer.AiWindow != 0) buyer.AiBuysLeft++;
                GameLog.Event(today, $"yapay zekâ pazarı — bekleyen alım DÜŞTÜ ({buyer?.Name} ← {p?.Name}): {why}");
            }
            if (p == null) return;
            var deals = w.Deals.Where(d => d.PlayerId == playerId && d.AwaitingConfirm && !d.Chosen && w.GetClub(d.BuyerClubId) != null).OrderBy(d => d.Id).ToList();
            if (deals.Count + moves.Count == 0) return;
            if (deals.Count + moves.Count == 1)
            {
                if (deals.Count == 1) { PlayerChose(deals[0], p, null); return; }
                var only = moves[0]; w.AiMoves.Remove(only);
                AiTransferExecute(approved[only], "bekleyen alım — karar günü anlaşmış başka kulüp yok");
                return;
            }
            long market = ClubAppeal.MarketWage(w, p);
            var rows = new List<(Club club, TransferDeal deal, AiMove move, double score, string text)>();
            foreach (var d in deals)
            {
                var c = w.GetClub(d.BuyerClubId); double pack = d.Agreed != null ? ContractAi.PackageValue(w, c, p, d.Agreed) : d.Wage;
                double sc = ClubAppeal.ChoiceScore(w, p, c, pack, out double gap, out double wp, out double nz);
                rows.Add((c, d, null, sc, $"{c.Name} {sc:+0.0;-0.0} (fark {gap:+0.0;-0.0}, paket {Money.Format((long)pack)} → {wp:+0.0;-0.0}, kura {nz:+0.0;-0.0})"));
            }
            foreach (var m in moves)
            {
                var c = w.GetClub(m.BuyerClubId);
                double sc = ClubAppeal.ChoiceScore(w, p, c, market, out double gap, out double wp, out double nz);
                rows.Add((c, null, m, sc, $"{c.Name} [yapay zekâ] {sc:+0.0;-0.0} (fark {gap:+0.0;-0.0}, kura {nz:+0.0;-0.0})"));
            }
            var win = rows.OrderByDescending(r => r.score).ThenBy(r => r.club.Id).First();
            GameLog.Event(today, $"OYUNCUNUN SEÇİMİ ({p.Name}; piyasa maaşı {Money.Format(market)}): {string.Join(" · ", rows.Select(r => r.text))} → {win.club.Name}");
            if (win.deal != null) { PlayerChose(win.deal, p, rows.Where(r => r.club.Id != win.club.Id).Select(r => r.club).ToList()); return; }
            foreach (var m in moves)
            {
                w.AiMoves.Remove(m);
                if (m != win.move) { var b = w.GetClub(m.BuyerClubId); if (b != null && b.AiWindow != 0) b.AiBuysLeft++; }
            }
            AiTransferExecute(approved[win.move], "oyuncunun seçimi");
        }

        /// <summary>Oyuncu insan kulübünü seçti (beaten: geride kalan talipler; rakipsiz seçimde null): anlaşma Chosen olur, soru günü bugündür (onay sorusu aynı sabah gelir — AskTransferConfirms).
        /// Öteki kulüplerin teklifleri düşer, imzalı anlaşmaları ve süren görüşmeleri kapanır (mesajla); bekleyen yapay zekâ alımı düşer ve kulübün hakkı geri gelir.</summary>
        private void PlayerChose(TransferDeal win, Player p, List<Club> beaten)
        {
            var w = World; var today = w.Calendar.Today.Date; var club = w.GetClub(win.BuyerClubId);
            win.Chosen = true;
            if (!win.ConfirmOn.HasValue || win.ConfirmOn.Value.Date > today) win.ConfirmOn = today;
            foreach (var m in w.AiMoves.Where(m => m.PlayerId == p.Id).ToList())
            {
                w.AiMoves.Remove(m);
                var b = w.GetClub(m.BuyerClubId); if (b != null && b.AiWindow != 0) b.AiBuysLeft++;
                GameLog.Event(today, $"yapay zekâ pazarı — bekleyen alım DÜŞTÜ ({b?.Name} ← {p.Name}): oyuncu {club.Name} kulübünü seçti");
            }
            LapseBids(p.Id, win.BidId, $"{p.Name} has agreed terms elsewhere", $"**{p.Name}** has agreed to join **{club.Name}**; your offer for him is off the table.");
            foreach (var o in w.Deals.Where(d => !d.Sale && d.PlayerId == p.Id && d.Id != win.Id && d.Active && !d.Confirmed).ToList())
            {
                bool signed = o.Status == DealStatus.Agreed;
                o.Status = DealStatus.Cancelled; o.ConfirmOn = null; CloseConfirmQuestion(o);
                if (!SeatHere(o.Seat)) continue;
                if (signed) Post(o.Seat, InboxKind.Transfer, $"{p.Name} chooses {club.Name}", $"**{p.Name}** has chosen **{club.Name}** ahead of **{w.GetClub(o.BuyerClubId)?.Name}**; your agreement with him is off.", playerId: p.Id);
                else Post(o.Seat, InboxKind.Transfer, $"{p.Name} has agreed terms elsewhere", $"**{p.Name}** has agreed to join **{club.Name}**; your talks with him are over.", playerId: p.Id);
            }
            CloseContractQuestions();
            if (beaten != null && beaten.Count > 0 && SeatHere(win.Seat))
                Post(win.Seat, InboxKind.Transfer, $"{p.Name} chooses {club.Name}", $"**{p.Name}** has chosen **{club.Name}** ahead of {ClubNames(beaten)}.", playerId: p.Id);
            GameLog.Event(today, $"oyuncu seçti ({p.Name} → {club.Name}){(beaten != null && beaten.Count > 0 ? ": geride kalan " + string.Join(", ", beaten.Select(c => c.Name)) : ": rakip yok")}; onay sorusu {win.ConfirmOn:dd.MM.yyyy}");
        }

        // İki yönü de hareketsiz doğrula. İmzadan önce bütçe kesintisi, oyuncu taşıma,
        // kiralık iptali, bildirim veya teklif kapatma yapılmaz.
        private sealed class MarketLeg
        {
            internal Player Player;
            internal Club Seller, Buyer;
            internal long Fee, Wage, Instalments;
            internal int Years;
        }

        private string MarketCheck(Player p, Club from, Club to, long fee, Player leaving,
            AiMove reserved, out MarketLeg leg)
        {
            leg = null;
            var w = World;
            var cfg = GameConfig.Current;
            var mk = AiClubs.Market(w);
            if (!mk.Open || !cfg.AiMarketOn) return "pencere kapalı";
            if (p == null || w.GetPlayer(p.Id) != p || p.Retiring || p.Age > cfg.AiBuyMaxAge) return "oyuncu uygun değil";
            if (to == null || to.IsHuman || to.PoolOnly || w.GetClub(to.Id) != to || from == to ||
                from != null && (from.IsHuman || w.GetClub(from.Id) != from)) return "kulüp uygun değil";
            if (p.ClubId != from?.Id || from != null && !from.PlayerIds.Contains(p.Id) && !from.YouthPlayerIds.Contains(p.Id))
                return "oyuncunun kulübü değişti";
            if (w.LoanLive(p.Id) != null || w.Deals.Any(d => d.PlayerId == p.Id && d.Status == DealStatus.Agreed &&
                (d.Sale ? d.CompletesOn.HasValue : d.Bound))) return "bağlayıcı sözleşme veya kiralık";
            if (reserved == null && w.AiMoves.Any(m => m.PlayerId == p.Id)) return "bekleyen anlaşma";
            if (to.PlayerIds.Contains(p.Id) || to.YouthPlayerIds.Contains(p.Id) ||
                to.PlayerIds.Count - (leaving != null && to.PlayerIds.Contains(leaving.Id) ? 1 : 0) >= cfg.AiSquadMax)
                return "kadroda yer yok";
            if (from != null)
            {
                if (w.AiTransfers.Count(t => t.FromClubId == from.Id && t.Date.Date >= AiClubs.MarketStart(w, mk))
                    >= AiClubs.SellQuota(w, from, mk)) return "satış kotası";
                if (!from.PoolOnly && from.PlayerIds.Contains(p.Id))
                {
                    if (leaving == null && !AiClubs.Floored(w, from) && from.PlayerIds.Count <= cfg.AiSquadDonorKeep)
                        return "satıcı kadrosu eksik";
                    if (p.IsGoalkeeper && leaving?.IsGoalkeeper != true &&
                        w.PlayersOf(from).Count(q => q.IsGoalkeeper) <= cfg.AiSquadDonorKeepGk) return "kaleci sınırı";
                }
            }
            if (reserved != null && (!w.AiMoves.Contains(reserved) || reserved.BuyerClubId != to.Id ||
                reserved.PlayerId != p.Id || reserved.Fee != fee)) return "rezervasyon değişti";
            long other = AiClubs.Reserved(w, to) - (reserved?.Fee ?? 0);
            if (fee < 0 || from == null && fee != 0 || other < 0 || other > to.AiBudget || fee > to.AiBudget - other) return "bütçe yetersiz";
            if (!ClubAppeal.Willing(w, p, to)) return "oyuncu istemiyor";

            int years = AiClubs.ContractYears(w, to, p);
            long wage = ClubAppeal.MarketWage(w, p);
            if (years < 1 || years > cfg.ContractYearsMax) return "sözleşme süresi";
            if (p.Wage < 0 || wage < cfg.WageMin || wage <= 0 || wage > (long.MaxValue - fee) / years)
                return "geçersiz ücret taahhüdü";
            // Taksitler kasadan ödenir, bonservis rezervinden ikinci kez düşülmez.
            long due = 0;
            foreach (var o in w.Obligations)
            {
                if (o.Done) continue;
                if (o.PayerClubId == to.Id && o.Kind == BidItemKind.Instalments)
                {
                    if (o.Amount < 0 || o.MonthsLeft <= 0 || !o.NextDue.HasValue ||
                        o.Amount > long.MaxValue - due || w.GetClub(o.PayeeClubId) == null) return "taksit kaydı";
                    due += o.Amount;
                }
                if (o.PlayerId == p.Id && o.PayerClubId == from?.Id &&
                    (o.Kind == BidItemKind.NextSalePct || o.Kind == BidItemKind.NextProfitPct) &&
                    (o.Pct < 0 || o.Pct > 100 || o.BaseFee < 0 || w.GetClub(o.PayeeClubId) == null))
                    return "satış payı kaydı";
            }
            if (due > long.MaxValue - fee - wage * years) return "taahhüt taşması";
            leg = new MarketLeg { Player = p, Seller = from, Buyer = to, Fee = fee, Wage = wage, Years = years, Instalments = due };
            return null;
        }

        private bool TryAiPurchase(AiClubs.Deal deal, Club buyer, string note)
        {
            var target = deal.P;
            var seller = deal.Seller;
            var swap = deal.Exchange;
            if (buyer.AiBuysLeft <= 0 || swap == target || swap == null && (deal.Price != deal.Fee || deal.Credit != 0) ||
                swap != null && (seller == null ||
                deal.Credit <= 0 || deal.Credit > deal.Price || deal.Price - deal.Credit != deal.Fee)) return false;
            var reason = MarketCheck(target, seller, buyer, deal.Fee, swap, null, out var purchase);
            MarketLeg reverse = null;
            if (reason == null && swap != null) reason = MarketCheck(swap, buyer, seller, 0, target, null, out reverse);
            if (reason != null)
            {
                GameLog.Event(World.Calendar.Today, $"yapay zekâ pazarı — {buyer.Name} işlem iptali: {reason}");
                return false;
            }
            buyer.AiBuysLeft--;
            if (reverse != null)
                AiTransferExecute(reverse, $"takas: {target.Name} karşılığı (sayılan {Money.Format(deal.Credit)})", true, false);
            AiTransferExecute(purchase, note, reverse != null);
            return true;
        }

        /// <summary>Yapay zekâ kulüpleri arasındaki transferi (ya da serbest oyuncu imzasını) gerçekleştirir: insan menajerlerin bu oyuncudaki teklifleri, görüşmeleri, onaylanmamış anlaşmaları ve kiralık teklifleri düşer (mesajla);
        /// bonservis alıcının sanal bütçesinden çıkar, SaleToTransferBudgetPct'si satanınkine girer; satan kulübün bu oyuncudaki sonraki satış payı borcu ödenir (ObligationsOnSale); oyuncu kadroya
        /// geçer (bütün dizilişlerden çıkar, ligde forma numarası alır), yeni sözleşmesi AiContractYears yıl, maaşı en az maaş modelinin değeridir; kayıt World.AiTransfers'a yazılır. Kadrosu
        /// AiSquadMax'a varan alıcı, gelen oyuncunun mevki sınıfı şablonun hedef sayısını aştıysa o sınıfın en zayıf oyuncusunu transfer listesine koyar (AiClubs.Surplus).
        /// exchange: transfer bir TAKASIN parçası (AiClubs.Deal.Exchange — iki oyuncu karşılıklı geçer): ligi oynanmayan satan kulüp yerine alım hakkı kazanmaz; listSurplus false ise fazla listelenmez.</summary>
        private void AiTransferExecute(MarketLeg leg, string note, bool exchange = false, bool listSurplus = true)
        {
            var w = World; var today = w.Calendar.Today.Date;
            var p = leg.Player; var buyer = leg.Buyer; var seller = leg.Seller; long fee = leg.Fee;
            string moved = $"**{p.Name}** has joined **{buyer.Name}**{(seller != null ? $" from {seller.Name}" : "")}{(fee > 0 ? $" for {Money.Format(fee)}" : "")}";
            string title = $"{p.Name} joins {buyer.Name}";
            LapseBids(p.Id, 0, title, moved + "; your offer for him is off the table.");
            foreach (var o in w.Deals.Where(d => !d.Sale && !d.Renewal && d.PlayerId == p.Id && d.Active && !d.Confirmed).ToList())
            {
                bool signed = o.Status == DealStatus.Agreed;   // imzalı anlaşma: oyuncu öteki kulübü seçti
                o.Status = DealStatus.Cancelled; o.ConfirmOn = null; CloseConfirmQuestion(o);
                if (!SeatHere(o.Seat)) continue;
                if (signed) Post(o.Seat, InboxKind.Transfer, $"{p.Name} chooses {buyer.Name}", $"**{p.Name}** has chosen **{buyer.Name}** ahead of **{w.GetClub(o.BuyerClubId)?.Name}**; your agreement with him is off.", playerId: p.Id);
                else Post(o.Seat, InboxKind.Transfer, title, moved + "; your talks with him are over.", playerId: p.Id);
            }
            CloseContractQuestions();
            foreach (var o in w.LoanBids.Where(b => b.PlayerId == p.Id && b.Open).ToList())
            {
                o.Status = BidStatus.Lapsed; o.ClosedOn = today; CloseLoanQuestion(o);
                if (SeatHere(o.BuyerSeat)) Post(o.BuyerSeat, InboxKind.Transfer, title, moved + "; your loan offer for him is off the table.", playerId: p.Id);
            }
            buyer.AiBudget -= fee;
            if (seller != null) { seller.AiBudget += Finance.SaleToBudget(fee); ObligationsOnSale(p, seller, fee); }
            if (!exchange && seller != null && GameConfig.Current.AiMarketOn && !seller.PoolOnly && !AiClubs.Trades(w, seller)) seller.AiBuysLeft++;   // ligi oynanmayan kulüp: sattığının yerine bir alım hakkı (dönem hakkı yoktur; takasta yerine oyuncu aldı — hak yok)
            int ovr = p.Ovr, age = p.Age; long value = p.Value;
            SquadFiller.Move(w, p, buyer, number: true);
            p.Clauses = new List<ContractItem>();
            p.ContractUntil = w.SeasonYear + leg.Years;
            p.Wage = leg.Wage;
            w.AiTransfers.Add(new AiTransfer { Id = w.AiTransfers.Count == 0 ? 1 : w.AiTransfers[w.AiTransfers.Count - 1].Id + 1, PlayerId = p.Id, FromClubId = seller?.Id ?? 0, ToClubId = buyer.Id, Fee = fee, Date = today });
            var listed = listSurplus ? AiClubs.Surplus(w, buyer, p) : null;   // takasın ilk adımında bakılmaz: alan kulübün kadrosu asıl oyuncu gidince eski sayısına döner
            if (listed != null) listed.TransferListed = true;
            GameLog.Event(today, $"yapay zekâ pazarı — TRANSFER ({buyer.Name} ← {p.Name}, {seller?.Name ?? "serbest"}): {p.Position} {ovr}, {age} yaş, değer {Money.Format(value)}, bonservis {Money.Format(fee)}; sözleşme {p.ContractUntil}; ücret {Money.Format(leg.Wage)} × {leg.Years}, mevcut taksitler {Money.Format(leg.Instalments)}; bütçe {Money.Format(buyer.AiBudget)}" +
                                 $"{(seller != null ? $", satanın bütçesi {Money.Format(seller.AiBudget)}" : "")}; kadro {buyer.PlayerIds.Count}{(listed != null ? $"; transfer listesine {listed.Name} ({listed.Position} {listed.Ovr})" : "")} — {note}");
        }
    }
}
