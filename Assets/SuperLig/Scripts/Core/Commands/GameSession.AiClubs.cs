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
            AiClubs.Ctx ctx = null; int tried = 0, done = 0, waiting = 0;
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
                club.AiBuysLeft--;
                var seats = AiHumanSeats(deal.P);
                if (seats.Count > 0)
                {
                    AiRivalAdd(deal.P, club, deal.Seller, deal.Fee, AiDecisionDay(club, deal.P), seats, log);
                    ctx.Blocked.Add(deal.P.Id); waiting++;
                    continue;
                }
                AiTransferExecute(deal.P, deal.Seller, club, deal.Fee, log);
                ctx.Moved(deal.P, deal.Seller, club); done++;
            }
            if (tried > 0) GameLog.Event(today, $"yapay zekâ pazarı: pazara çıkan {tried} kulüp, transfer {done}, bekleyen {waiting}");
            AiTransferNewsDaily();
        }

        /// <summary>Transferi haber olan kulüpler (GameConfig.NewsBigLeagues / NewsBigClubs): Premier League kulüpleri ve öteki büyük liglerin en itibarlı kulüpleri (ligin itibar sırasıyla ilk NewsBigClubs; ClubAppeal.RepOvr — FM27'nin itibarı).</summary>
        private HashSet<int> NewsClubIds()
        {
            var w = World; var cfg = GameConfig.Current; var set = new HashSet<int>();
            foreach (var c in w.Clubs) if (c.InSuperLig) set.Add(c.Id);
            if (cfg.NewsBigLeagues != null && cfg.NewsBigClubs > 0)
                foreach (string key in cfg.NewsBigLeagues)
                    foreach (var c in w.Clubs.Where(c => !c.IsHuman && c.LeagueKey == key).OrderByDescending(c => ClubAppeal.RepOvr(w, c)).ThenBy(c => c.Id).Take(cfg.NewsBigClubs)) set.Add(c.Id);   // itibar sırası (FM27; verisi olmayan kulüp Best XI'iyle)
            return set;
        }

        /// <summary>TRANSFER HABERİ (karar; GameConfig.AiTransferNews): yapay zekâ kulüplerinin BUGÜNKÜ transferlerinden haber değeri olanlar — ALAN kulüp Premier League kulübü ya da
        /// büyük liglerin büyük kulüplerinden biri (NewsClubIds); satışları haber olmaz — oturan bütün menajerlerin gelen kutusuna tek mesajda düşer (bonservis sırasıyla; tek transferde başlık imza haberininki gibidir).
        /// Öteki transferler gelen kutusuna gelmez; hepsi Transfers › Transfer News sekmesindedir.</summary>
        private void AiTransferNewsDaily()
        {
            var w = World; var cfg = GameConfig.Current; if (!cfg.AiTransferNews) return;
            var today = w.Calendar.Today.Date;
            var todays = w.AiTransfers.Where(t => t.Date.Date == today).ToList(); if (todays.Count == 0) return;
            var big = NewsClubIds();
            var news = todays.Where(t => big.Contains(t.ToClubId)).OrderByDescending(t => t.Fee).ThenBy(t => t.Id).ToList();   // yalnız alımlar (karar): büyük kulübün satışı haber olmaz
            if (news.Count == 0) return;
            var lines = new List<string>(); string title = null; int onlyPlayer = 0;
            foreach (var t in news)
            {
                var p = w.GetPlayer(t.PlayerId); var to = w.GetClub(t.ToClubId); var from = t.FromClubId != 0 ? w.GetClub(t.FromClubId) : null; if (p == null || to == null) continue;
                lines.Add($"**{to.Name}** have signed **{p.Name}**{(from != null ? $" from {from.Name}" : "")}{(t.Fee > 0 ? $" for {Money.Format(t.Fee)}" : from != null ? " on a free transfer" : " as a free agent")}.");
                if (title == null) { title = $"{to.Name} sign {p.Name}"; onlyPlayer = p.Id; }
            }
            if (lines.Count == 0) return;
            if (lines.Count > 1) { title = $"Transfer news: {lines.Count} deals"; onlyPlayer = 0; }
            string body = string.Join("\n", lines);
            for (int seat = 0; seat < World.HumanSeats; seat++) if (SeatOccupied[seat]) Post(seat, InboxKind.Press, title, body, playerId: onlyPlayer);
            GameLog.Event(today, $"transfer haberi: bugünkü {todays.Count} yapay zekâ transferinden {lines.Count} tanesi gelen kutusuna (haber kulübü {big.Count})");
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
            foreach (var m in moves.ToList())
            {
                var buyer = w.GetClub(m.BuyerClubId);
                string why = p == null || buyer == null ? "oyuncu ya da kulüp yok"
                           : p.Retiring ? "oyuncu futbolu bırakıyor"
                           : (p.ClubId ?? 0) != m.SellerClubId ? "oyuncu kulüp değiştirdi"
                           : w.Deals.Any(d => d.PlayerId == p.Id && d.Status == DealStatus.Agreed && (d.Sale ? d.CompletesOn.HasValue : d.Bound)) ? "oyuncu başka kulübe bağlandı"
                           : w.LoanLive(p.Id) != null ? "kiralığı anlaşıldı" : null;
                if (why == null) continue;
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
                AiTransferExecute(p, only.SellerClubId != 0 ? w.GetClub(only.SellerClubId) : null, w.GetClub(only.BuyerClubId), only.Fee, "bekleyen alım — karar günü anlaşmış başka kulüp yok");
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
            AiTransferExecute(p, win.move.SellerClubId != 0 ? w.GetClub(win.move.SellerClubId) : null, win.club, win.move.Fee, "oyuncunun seçimi");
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

        /// <summary>Yapay zekâ kulüpleri arasındaki transferi (ya da serbest oyuncu imzasını) gerçekleştirir: insan menajerlerin bu oyuncudaki teklifleri, görüşmeleri, onaylanmamış anlaşmaları ve kiralık teklifleri düşer (mesajla);
        /// bonservis alıcının sanal bütçesinden çıkar, SaleToTransferBudgetPct'si satanınkine girer; satan kulübün bu oyuncudaki sonraki satış payı borcu ödenir (ObligationsOnSale); oyuncu kadroya
        /// geçer (bütün dizilişlerden çıkar, ligde forma numarası alır), yeni sözleşmesi AiContractYears yıl, maaşı en az maaş modelinin değeridir; kayıt World.AiTransfers'a yazılır. Kadrosu
        /// AiSquadMax'a varan alıcı, gelen oyuncunun mevki sınıfı şablonun hedef sayısını aştıysa o sınıfın en zayıf oyuncusunu transfer listesine koyar (AiClubs.Surplus).</summary>
        private void AiTransferExecute(Player p, Club seller, Club buyer, long fee, string note)
        {
            var w = World; var today = w.Calendar.Today.Date;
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
            if (seller != null && GameConfig.Current.AiMarketOn && !seller.PoolOnly && !AiClubs.Trades(w, seller)) seller.AiBuysLeft++;   // ligi oynanmayan kulüp: sattığının yerine bir alım hakkı (dönem hakkı yoktur)
            int ovr = p.Ovr, age = p.Age; long value = p.Value;
            SquadFiller.Move(w, p, buyer, number: true);
            p.Clauses = new List<ContractItem>();
            p.ContractUntil = w.SeasonYear + AiClubs.ContractYears(w, buyer, p);
            p.Wage = Math.Max(p.Wage, WageModel.Estimate(p, w.Settings.Seed));
            w.AiTransfers.Add(new AiTransfer { Id = w.AiTransfers.Count == 0 ? 1 : w.AiTransfers[w.AiTransfers.Count - 1].Id + 1, PlayerId = p.Id, FromClubId = seller?.Id ?? 0, ToClubId = buyer.Id, Fee = fee, Date = today });
            var listed = AiClubs.Surplus(w, buyer, p);
            if (listed != null) listed.TransferListed = true;
            GameLog.Event(today, $"yapay zekâ pazarı — TRANSFER ({buyer.Name} ← {p.Name}, {seller?.Name ?? "serbest"}): {p.Position} {ovr}, {age} yaş, değer {Money.Format(value)}, bonservis {Money.Format(fee)}; sözleşme {p.ContractUntil}; bütçe {Money.Format(buyer.AiBudget)}" +
                                 $"{(seller != null ? $", satanın bütçesi {Money.Format(seller.AiBudget)}" : "")}; kadro {buyer.PlayerIds.Count}{(listed != null ? $"; transfer listesine {listed.Name} ({listed.Position} {listed.Ovr})" : "")} — {note}");
        }
    }
}
