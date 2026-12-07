using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>Yapay zekâ alıcının karşı teklife yanıtı (SaleAi.Reply).</summary>
    public enum SaleReply { Accept, Raise, Withdraw }

    /// <summary>
    /// Yapay zekâ kulübünün ALIM kararı — insan kulübünün oyuncusuna teklif (tasarım §9 "Oyuncu satışı"). Akışı GameSession.Sales.cs yürütür; buradakiler saf hesaptır.
    /// 0) ÖNCE İLGİ, SONRA TEKLİF: listedeki ve liste dışı oyuncuda kurayı tutturan kulüp teklifini hemen getirmez — ilgilenmeye başlar (Model.SaleInterest; kadro listesinde Wnt) ve teklifini
    ///    SaleInterestLeadDays gün sonra getirir (InterestLead). Kulüplere önermede bekleme yoktur (menajer kendisi sordu).
    /// 1) İLGİ LİSTESİ (Interested): oyuncuya uygun kulüpler — OVR'ı kulübün Best11'ine göre SaleFitLow … SaleFitHigh, kadro değeri oyuncunun değerinin SaleBuyerValueRatio katı — sezonluk sabit bir sıraya dizilir;
    ///    ilk SaleInterestClubs tanesi ilgilenir. Oyuncunun gitmeye razı olmadığı kulüp (ClubAppeal.Willing) teklif getirmez.
    /// 2) TAVAN (Ceiling; gizli; yalnız pazarlığın sınırı): değerin SaleCeilingListed yüzdesi (listedeki / kulüplere önerilen oyuncu) ya da SaleCeilingUnlisted yüzdesi (listede olmayan oyuncuya kendiliğinden gelen teklif);
    ///    oyuncu kulübün ilk 11'inden en az SaleNeedFit iyi ise + SaleNeedBonus; kadro değerinin 1 / SaleBuyerValueRatio'sunu aşmaz. Aynı oyuncuya başka kulübün açık teklifi varken bir kez + SaleRivalBonus (Rival).
    /// 3) AÇILIŞ (OpenValue, BuildOffer): piyasa değerinin SaleOpenListed / SaleOpenUnlisted yüzdesi (tavanı aşmaz) — kulüp ucuzdan açar, tavanına ancak satıcı direnirse çıkar; şartlar SaleMixPct olasılıklarıyla tamamı peşin, peşin + taksit ya da peşin + maç sayısı primi,
    ///    genç oyuncuda kimi zaman sonraki satış payı — toplam maliyet hedefi aşmaz.
    /// 4) PAZARLIK (Reply): satıcının karşı teklifinin maliyeti (TransferAi.CostOf: koşullu ödemeler gerçekleşecek sayılır) tavanı aşmıyorsa kabul. Aşıyorsa kulüp kendi teklifi ile tavan arasındaki farkın
    ///    SaleRaise yüzdesi kadar yükseltir: satıcının şartlarının yapısını korur, tutarlarını hedef maliyete indirir (FitTo). SaleRounds yükseltmeden sonuncusu son tekliftir (Final);
    ///    yükseltme hakkı bittiyse çekilir.
    /// 5) DÜZ RET (CanReturn, ReturnDelay, Return): reddedilen kulüp SaleRejectReturnDays gün sonra geri döner — teklifi ile üst sınırı (tavan; yazılmış fiyat) arasındaki farkın SaleRejectRaise yüzdesi kadar
    ///    yükseltilmiş teklifle (karşı tekliften az artırır). Her geri dönüş bir yükseltme hakkı harcar (karşı tekliflerle ortak); sonuncusu son tekliftir. Hakkı bitmiş ya da üst sınırına gelmiş kulüp dönmez.
    /// Kuralar deterministiktir (oyuncu + kulüp + sezon; MoraleModel.Salt) — her makinede aynı. Bütün aralıklar GameConfig.Sale*.
    /// </summary>
    public static class SaleAi
    {
        // kura kalemleri (tuzun ayırıcısı)
        private const int ItOrder = 1, ItCount = 2, ItCeil = 3, ItNeed = 4, ItOpen = 5, ItRival = 6, ItRaise = 7, ItRounds = 8, ItDelay = 9, ItMix = 10, ItUpFront = 11, ItMonths = 12, ItBonus = 13, ItApps = 14,
            ItSellOn = 15, ItSellOnPct = 16, ItType = 17, ItLead = 18, ItRoll = 19, ItOtcDay = 20, ItOtcTake = 21, ItListRoll = 22, ItInterest = 23, ItReturn = 24, ItRejRaise = 25, ItFade = 26, ItExch = 27;

        /// <summary>Tohum: oyuncu + sezon (ilgi listesi, liste dışı yuvaları); kulüp eklenince o kulübün bu oyuncuya bakışı (tavan, yanıt günü).</summary>
        private static long Seed(World w, Player p) => MoraleModel.Salt(w.Settings.Seed, 0x5A1E, p.Id, w.Calendar.Season);
        private static long Seed(World w, Player p, int buyerClubId) => MoraleModel.Salt(Seed(w, p), 0xB1D, buyerClubId);
        private static double At(double[] a, int i, double fallback) => a != null && i >= 0 && i < a.Length ? a[i] : fallback;
        /// <summary>Bonservis adımına aşağı yuvarlar (en az bir adım): kulübün teklifi hedefi yuvarlamayla aşmaz.</summary>
        private static long Down(long v) { if (v <= 0) return 0; long s = Money.FeeStep(v); return Math.Max(s, v / s * s); }

        /// <summary>Yapay zekâ kulüplerinin gücü ve kadro değeri (kulüp id → Best11 ortalaması, A takımı değerleri toplamı; en az 11 oyunculu kulüpler). Günlük akış bir kez kurar, bütün oyunculara aynısını verir.
        /// Havuz kulübü (Club.PoolOnly) listede yoktur: oyuncu almaz, kiralamaz.</summary>
        public static Dictionary<int, (double best, long value)> ClubStats(World w)
        {
            var d = new Dictionary<int, (double best, long value)>();
            foreach (var c in w.Clubs) if (!c.IsHuman && !c.PoolOnly && c.PlayerIds.Count >= 11) d[c.Id] = (c.Best11(w), w.PlayersOf(c).Sum(q => q.Value));
            return d;
        }

        /// <summary>İlgilenen kulüpler, sezonluk sırasıyla (fit = oyuncunun OVR'ı − kulübün Best11'i; value = kulübün kadro değeri). Sıra oyuncu + kulüp + sezon karmasıdır: gün değişse de aynı kalır.</summary>
        public static List<(Club club, double fit, long value)> Interested(World w, Player p, Dictionary<int, (double best, long value)> stats)
        {
            var c = GameConfig.Current; long seed = Seed(w, p);
            int n = Math.Max(0, MoraleModel.Pick(c.SaleInterestClubs, MoraleModel.Salt(seed, ItCount)));
            var list = new List<(Club club, double fit, long value, double h)>();
            foreach (var b in w.Clubs)
            {
                if (b.IsHuman || !stats.TryGetValue(b.Id, out var st)) continue;
                double fit = p.Ovr - st.best;
                if (fit < c.SaleFitLow || fit > c.SaleFitHigh || st.value < p.Value * c.SaleBuyerValueRatio) continue;
                list.Add((b, fit, st.value, MoraleModel.Unit(MoraleModel.Salt(seed, ItOrder, b.Id))));
            }
            return list.OrderBy(x => x.h).ThenBy(x => x.club.Id).Take(n).Select(x => (x.club, x.fit, x.value)).ToList();
        }

        /// <summary>En çok kaç kulüp ilgilenir (liste dışı yuvalarının sayısı).</summary>
        public static int MaxInterested() { var r = GameConfig.Current.SaleInterestClubs; return r == null || r.Length == 0 ? 0 : Math.Max(r[0], r.Length > 1 ? r[1] : r[0]); }

        /// <summary>Kulübün bu oyuncu için gizli tavanı (€). listed: oyuncu listede ya da kulüplere önerildi (satan taraf istekli); değilse kulüp kendiliğinden geldi.</summary>
        public static long Ceiling(World w, Player p, Club buyer, double fit, long squadValue, bool listed)
        {
            var c = GameConfig.Current; long seed = Seed(w, p, buyer.Id);
            double k = MoraleModel.PickD(listed ? c.SaleCeilingListed : c.SaleCeilingUnlisted, MoraleModel.Salt(seed, ItCeil, listed ? 1 : 0), listed ? 100 : 130) / 100.0;
            if (fit >= c.SaleNeedFit) k += MoraleModel.PickD(c.SaleNeedBonus, MoraleModel.Salt(seed, ItNeed), 7.5) / 100.0;
            double v = p.Value * k;
            if (c.SaleBuyerValueRatio > 0) v = Math.Min(v, squadValue / c.SaleBuyerValueRatio);
            return (long)Math.Round(v);
        }

        /// <summary>Rakip primi: aynı oyuncuya başka kulübün açık teklifi varsa tavan bir kez yükselir. Dönüş: yükseltildi mi.</summary>
        public static bool Rival(World w, TransferBid bid)
        {
            if (bid.Bumped || !w.Bids.Any(b => b.Id != bid.Id && b.PlayerId == bid.PlayerId && b.Open && b.BuyerClubId != bid.BuyerClubId)) return false;
            var p = w.GetPlayer(bid.PlayerId); if (p == null) return false;
            bid.Ceiling = (long)Math.Round(bid.Ceiling * (1 + MoraleModel.PickD(GameConfig.Current.SaleRivalBonus, MoraleModel.Salt(Seed(w, p, bid.BuyerClubId), ItRival), 7.5) / 100.0));
            bid.Bumped = true;
            return true;
        }

        /// <summary>Açılış teklifinin hedef maliyeti: piyasa değerinin SaleOpenListed / SaleOpenUnlisted yüzdesi, tavanı aşmaz (teklif başına kura — geri dönen kulüp yeniden çeker).</summary>
        public static long OpenValue(World w, TransferBid bid, Player p, bool listed)
        {
            var c = GameConfig.Current;
            double pct = MoraleModel.PickD(listed ? c.SaleOpenListed : c.SaleOpenUnlisted, MoraleModel.Salt(Seed(w, p, bid.BuyerClubId), ItOpen, bid.Id), listed ? 70 : 90);
            return Math.Min(bid.Ceiling, (long)Math.Round(p.Value * pct / 100.0));
        }

        /// <summary>Kulübün yükseltme hakkı (SaleRounds; teklif başına kura).</summary>
        public static int Rounds(World w, TransferBid bid, Player p) => Math.Max(0, MoraleModel.Pick(GameConfig.Current.SaleRounds, MoraleModel.Salt(Seed(w, p, bid.BuyerClubId), ItRounds, bid.Id)));

        /// <summary>Karşı teklife yanıt süresi (gün; en az 1): teklif ve tur başına kura.</summary>
        public static int ReplyDelay(World w, TransferBid bid, Player p) => Math.Max(1, MoraleModel.Pick(GameConfig.Current.SaleReplyDays, MoraleModel.Salt(Seed(w, p, bid.BuyerClubId), ItDelay, bid.Id, bid.Round)));

        /// <summary>Açılış teklifinin şartları: hedef maliyet kadar. SaleMixPct [tamamı peşin · peşin + taksit · peşin + maç sayısı primi]; yaşı en çok SaleSellOnMaxAge olan oyuncuda
        /// SaleSellOnChance olasılıkla sonraki satış payı (payın maliyeti peşin bonservisten düşülür). Maliyet (TransferAi.CostOf) hedefi aşmaz.
        /// Maç sayısı primini yalnız ligimizin kulübü önerir (lig maçları oynatılır, kalem işler); lig dışındaki kulüpte o pay taksitli teklife geçer.</summary>
        public static BidTerms BuildOffer(World w, TransferBid bid, Player p, long target)
        {
            var c = GameConfig.Current; long seed = MoraleModel.Salt(Seed(w, p, bid.BuyerClubId), 0x0FFE, bid.Id);
            var t = new BidTerms(); long fee = target;
            double all = At(c.SaleMixPct, 0, 55), inst = At(c.SaleMixPct, 1, 30), bonus = At(c.SaleMixPct, 2, 15), sum = all + inst + bonus;
            double u = MoraleModel.Unit(MoraleModel.Salt(seed, ItMix)) * (sum > 0 ? sum : 1);
            var buyer = w.GetClub(bid.BuyerClubId); bool tracked = buyer != null && buyer.InSuperLig;   // maç sayısı primi yalnız lig maçları oynatılan kulüpte işler
            if (sum > 0 && u >= all && (u < all + inst || !tracked))
            {
                var (lo, hi) = TransferAi.InstalmentMonths();
                int months = Math.Max(lo, Math.Min(hi, MoraleModel.Pick(c.SaleInstalmentMonths, MoraleModel.Salt(seed, ItMonths))));
                long up = Down((long)Math.Round(target * MoraleModel.PickD(c.SaleUpFrontPct, MoraleModel.Salt(seed, ItUpFront), 60) / 100.0)), rest = Down(target - up);
                if (up > 0 && rest > 0) { fee = up; t.Items.Add(new BidItem { Kind = BidItemKind.Instalments, Amount = rest, Months = months }); }
            }
            else if (sum > 0 && u >= all + inst && tracked)
            {
                long b = Down((long)Math.Round(target * MoraleModel.PickD(c.SaleBonusPct, MoraleModel.Salt(seed, ItBonus), 10) / 100.0));
                int apps = Math.Max(1, Math.Min(TransferAi.MaxCount, MoraleModel.Pick(c.SaleBonusApps, MoraleModel.Salt(seed, ItApps))));
                if (b > 0 && b < target) { fee = target - b; t.Items.Add(new BidItem { Kind = BidItemKind.AfterApps, Amount = b, N = apps }); }
            }
            if (p.Age <= c.SaleSellOnMaxAge && MoraleModel.Unit(MoraleModel.Salt(seed, ItSellOn)) * 100.0 < c.SaleSellOnChance)
            {
                int step = Math.Max(1, c.TransferSellOnStep);
                int pct = (int)Math.Round(MoraleModel.PickD(c.SaleSellOnPct, MoraleModel.Salt(seed, ItSellOnPct), 15) / step) * step;
                t.Items.Add(new BidItem { Kind = BidItemKind.NextSalePct, Pct = Math.Max(1, Math.Min(TransferAi.MaxSharePct, pct)) });
            }
            t.Fee = Down(fee);
            long over = TransferAi.CostOf(w, bid, p, t) - target;   // satış payı ve yuvarlama: fazlası peşinden düşer
            if (over > 0) t.Fee = Down(Math.Max(1, t.Fee - over));
            return t;
        }

        /// <summary>TAKASLI TEKLİF (karar): kulüp teklifine kendi oyuncusunu ekler mi — teklif başına kura (GameConfig.SaleExchangePct %). Aday: kulübün rotasyon ya da fazlalık oyuncusu
        /// (TransferAi.StandingOf), değeri hedefin SaleExchangeShare payları arasında, kiralıkta değil, futbolu bırakmıyor, başka bir işi yok (uygun: çağıranın süzgeci — GameSession.OpenAiBid)
        /// ve satan kulübe gitmeye razı (ClubAppeal.Willing). Önce satılan oyuncuyla aynı mevkidekiler, sonra değeri yüksek olan. Kalemi döndürür; yoksa null.</summary>
        public static BidItem ExchangeOffer(World w, TransferBid bid, Player p, Club seller, long target, Func<Player, bool> free)
        {
            var c = GameConfig.Current; var buyer = w.GetClub(bid.BuyerClubId); if (buyer == null || seller == null || c.TransferExchangeMax <= 0) return null;
            if (MoraleModel.Unit(MoraleModel.Salt(Seed(w, p, bid.BuyerClubId), ItExch, bid.Id)) * 100.0 >= c.SaleExchangePct) return null;
            double lo = target * At(c.SaleExchangeShare, 0, 0.15), hi = target * At(c.SaleExchangeShare, 1, 0.60);
            Player best = null;
            foreach (var y in w.PlayersOf(buyer).OrderByDescending(q => q.Position == p.Position ? 1 : 0).ThenByDescending(q => q.Value).ThenBy(q => q.Id))
            {
                if (y.Value < lo || y.Value > hi || y.Retiring || y.Retired || w.LoanLive(y.Id) != null || (free != null && !free(y))) continue;
                if (TransferAi.StandingOf(w, buyer, y, out _) < SquadStanding.Rotation) continue;
                if (!ClubAppeal.Willing(w, y, seller)) continue;
                best = y; break;
            }
            return best == null ? null : new BidItem { Kind = BidItemKind.ExchangePlayer, N = best.Id };
        }

        private static bool IsMoney(BidItemKind k) => k == BidItemKind.Instalments || k == BidItemKind.AfterApps || k == BidItemKind.PerApp || k == BidItemKind.AfterGoals || k == BidItemKind.CompetitionBonus;

        /// <summary>Satıcının karşı teklifini hedef maliyete indirir: yapısı (kalemler, sayılar, süreler) korunur; peşin bonservis ve ek ödemeler aynı oranda küçülür.
        /// Maddelerin (satış / kâr payı, geri alma hakkı) maliyeti tek başına hedefi aşıyorsa o maddeler çıkarılır.</summary>
        public static BidTerms FitTo(World w, TransferBid bid, Player p, BidTerms counter, long target)
        {
            var t = counter.Clone();
            if (TransferAi.CostOf(w, bid, p, t) <= target) return t;
            long Clauses() { var x = new BidTerms(); foreach (var it in t.Items) if (!IsMoney(it.Kind)) x.Items.Add(it); return TransferAi.CostOf(w, bid, p, x); }
            long clauses = Clauses();
            if (clauses >= target) { t.Items.RemoveAll(it => it.Kind == BidItemKind.NextSalePct || it.Kind == BidItemKind.NextProfitPct || it.Kind == BidItemKind.BuyBack); clauses = Clauses(); }
            long money = TransferAi.CostOf(w, bid, p, t) - clauses;
            double f = money > 0 ? Math.Max(0, Math.Min(1, (double)(target - clauses) / money)) : 0;
            t.Fee = Down((long)(t.Fee * f));
            foreach (var it in t.Items)
                if (IsMoney(it.Kind)) it.Amount = it.Kind == BidItemKind.PerApp ? (long)(it.Amount * f) / 10_000 * 10_000 : Down((long)(it.Amount * f));
            t.Items.RemoveAll(it => IsMoney(it.Kind) && it.Amount <= 0);
            for (int i = 0; i < 20 && t.Fee > 0 && TransferAi.CostOf(w, bid, p, t) > target; i++) t.Fee = Math.Max(0, t.Fee - Money.FeeStep(t.Fee));   // yuvarlama payı
            if (t.Fee <= 0 && t.Items.Count == 0) t.Fee = Down(Math.Max(1, target));
            return t;
        }

        /// <summary>
        /// Karşı teklife yanıt (bid.Counter = satıcının şartları, bid.Offer = kulübün son teklifi). Rakip primi burada işlenir. Raise dönerse bid.Offer yeni teklif, bid.Previous satıcının şartları,
        /// bid.Round bir artmış, son yükseltmedeyse bid.Final işaretlidir; her durumda bid.Response yanıtın cümlesidir (durumu ve mesajı çağıran işler).
        /// </summary>
        public static SaleReply Reply(World w, TransferBid bid)
        {
            var c = GameConfig.Current; var p = w.GetPlayer(bid.PlayerId); var buyer = w.GetClub(bid.BuyerClubId);
            string sur = Negotiator.Surname(p.Name), who = buyer.Name;
            Rival(w, bid);
            long cost = TransferAi.CostOf(w, bid, p, bid.Counter);
            if (cost <= bid.Ceiling) { bid.Response = $"{who} accept your terms for {sur}."; return SaleReply.Accept; }
            if (bid.Round - 1 >= bid.MaxRounds) { bid.Response = $"{who} have pulled out of the talks for {sur}."; return SaleReply.Withdraw; }
            long cur = TransferAi.CostOf(w, bid, p, bid.Offer);
            BidTerms next;
            if (bid.Ceiling - cur < Money.FeeStep(Math.Max(1, cur))) { next = bid.Offer.Clone(); bid.Final = true; }   // tavanına gelmiş: aynı teklif, son söz
            else
            {
                double pct = MoraleModel.PickD(c.SaleRaise, MoraleModel.Salt(Seed(w, p, bid.BuyerClubId), ItRaise, bid.Id, bid.Round), 55) / 100.0;
                long target = Math.Min(bid.Ceiling, cur + (long)Math.Round((bid.Ceiling - cur) * pct));
                next = FitTo(w, bid, p, bid.Counter, target);
            }
            bid.Previous = bid.Counter; bid.Offer = next; bid.Round++;
            if (bid.Round - 1 >= bid.MaxRounds) bid.Final = true;
            bid.AddStep(w.Calendar.Today, bid.BuyerClubId, next, bid.Final);   // teklif geçmişi: yükseltilmiş teklif
            bid.Response = bid.Final ? $"{who} make their final offer for {sur}: {TransferAi.Describe(next)}." : $"{who} improve their offer for {sur}: {TransferAi.Describe(next)}.";
            return SaleReply.Raise;
        }

        // ---------- düz ret: kulüp geri döner (GameSession.RespondAiBid, AiBuyerReturn) ----------

        /// <summary>Reddedilen kulübün üst sınırı: tavanı; oyuncu fiyatla listedeyse (cap > 0) yazılmış fiyatı da aşmaz.</summary>
        private static long Top(TransferBid bid, long cap) => cap > 0 ? Math.Min(bid.Ceiling, cap) : bid.Ceiling;

        /// <summary>Reddedilen kulüp geri gelebilir mi: teklifi son teklif değil, yükseltme hakkı duruyor ve üst sınırının altında en az bir bonservis adımı payı var.</summary>
        public static bool CanReturn(World w, TransferBid bid, Player p, long cap)
        {
            if (bid.Final || bid.Round - 1 >= bid.MaxRounds) return false;
            long cur = TransferAi.CostOf(w, bid, p, bid.Offer);
            return Top(bid, cap) - cur >= Money.FeeStep(Math.Max(1, cur));
        }

        /// <summary>Geri dönüş günü (ret gününden kaç gün sonra; SaleRejectReturnDays; en az 1): teklif ve tur başına kura.</summary>
        public static int ReturnDelay(World w, TransferBid bid, Player p) => Math.Max(1, MoraleModel.Pick(GameConfig.Current.SaleRejectReturnDays, MoraleModel.Salt(Seed(w, p, bid.BuyerClubId), ItReturn, bid.Id, bid.Round)));

        /// <summary>
        /// Düz redden sonra geri dönüş teklifi: kulüp kendi teklifi ile üst sınırı (tavan; yazılmış fiyat) arasındaki farkın SaleRejectRaise yüzdesi kadar yükseltir — en az bir bonservis adımı, üst sınırı aşmaz.
        /// Şartların yapısı korunur: satıcı daha önce karşı teklif verdiyse onun şartları hedef maliyete indirilir (FitTo), vermediyse kulübün kendi açılış yapısı (BuildOffer: teklif başına kura).
        /// Rakip primi burada da işlenir. true: bid.Previous eski teklif, bid.Offer yeni teklif, bid.Round bir artmış, son haktaysa bid.Final, bid.Response cümlesi. false: yükseltemiyor (teklif değişmez).
        /// </summary>
        public static bool Return(World w, TransferBid bid, long cap)
        {
            var c = GameConfig.Current; var p = w.GetPlayer(bid.PlayerId); var buyer = w.GetClub(bid.BuyerClubId);
            Rival(w, bid);
            if (!CanReturn(w, bid, p, cap)) return false;
            long cur = TransferAi.CostOf(w, bid, p, bid.Offer), top = Top(bid, cap), step = Money.FeeStep(Math.Max(1, cur));
            double pct = MoraleModel.PickD(c.SaleRejectRaise, MoraleModel.Salt(Seed(w, p, bid.BuyerClubId), ItRejRaise, bid.Id, bid.Round), 22.5) / 100.0;
            long target = Math.Min(top, Math.Max(cur + step, cur + (long)Math.Round((top - cur) * pct)));
            BidTerms next = null;
            for (int i = 0; i < 6; i++)   // yuvarlama payı: yeni teklif eskisini geçene kadar hedef bir adım büyür (üst sınırı aşmaz)
            {
                if (bid.Counter == null && bid.Offer.HasExchange) { next = bid.Offer.Clone(); next.Fee = Down(Math.Max(next.Fee + step, next.Fee + (target - cur))); }   // takaslı teklif: yapı korunur, peşin bonservis yükselir
                else next = bid.Counter != null ? FitTo(w, bid, p, bid.Counter, target) : BuildOffer(w, bid, p, target);
                if (TransferAi.CostOf(w, bid, p, next) > cur || target >= top) break;
                target = Math.Min(top, target + step);
            }
            if (TransferAi.CostOf(w, bid, p, next) <= cur) return false;
            bid.Previous = bid.Offer; bid.Offer = next; bid.Round++;
            if (bid.Round - 1 >= bid.MaxRounds) bid.Final = true;
            bid.AddStep(w.Calendar.Today, bid.BuyerClubId, next, bid.Final);   // teklif geçmişi: geri dönüş teklifi
            string sur = Negotiator.Surname(p.Name), who = buyer.Name;
            bid.Response = bid.Final ? $"{who} come back with their final offer for {sur}: {TransferAi.Describe(next)}." : $"{who} come back with an improved offer for {sur}: {TransferAi.Describe(next)}.";
            return true;
        }

        // ---------- günlük kuralar (GameSession.AiSaleOffers) ----------

        /// <summary>İlgiden teklife geçen süre (gün; SaleInterestLeadDays): ilginin doğduğu gün başına kura. Kulüp önce ilgilenir (kadro listesinde Wnt), teklifini bu kadar gün sonra getirir.</summary>
        public static int InterestLead(World w, Player p, Club buyer) => Math.Max(0, MoraleModel.Pick(GameConfig.Current.SaleInterestLeadDays, MoraleModel.Salt(Seed(w, p, buyer.Id), ItInterest, w.Calendar.DayIndex)));

        /// <summary>İlgi teklif getirmeden söner mi (SaleInterestFadePct %; olasılık ilgi başına aralıktan çekilir): kulüp ilgilenmiş ama teklif getirmekten vazgeçmiştir — teklif günü bakılır,
        /// tutarsa teklif açılmaz ve oyuncunun Wnt rozetinden o kulüp düşer. Transfer ve kiralık ilgisinde aynı kural (ayrı kura). Kura ilginin oyuncusuna, kulübüne ve doğduğu güne bağlıdır.</summary>
        public static bool InterestFades(World w, SaleInterest it)
        {
            long s = MoraleModel.Salt(MoraleModel.Salt(w.Settings.Seed, 0x5A1E, it.PlayerId, it.BuyerClubId), ItFade, it.Since.Date.Ticks / TimeSpan.TicksPerDay, it.Loan ? 1 : 0);
            return MoraleModel.Unit(MoraleModel.Salt(s, 99)) * 100.0 < MoraleModel.PickD(GameConfig.Current.SaleInterestFadePct, s, 0);
        }

        /// <summary>Listedeki oyuncuya bugün teklif gelir mi (SaleOfferDailyPct).</summary>
        public static bool ListedRoll(World w, Player p) => MoraleModel.Unit(MoraleModel.Salt(Seed(w, p), ItListRoll, w.Calendar.DayIndex)) * 100.0 < GameConfig.Current.SaleOfferDailyPct;

        /// <summary>Liste dışı: ilgi listesinin slot. sırasındaki kulüp bugün ilgilenmeye başlar mı. Bir pencere kapandıktan sonra (pencere kapalı): kulübün pazarı açıksa — çağıran bakar, MarketOpen —
        /// günlük SaleApproachDailyPct[1] %. Pencere açıkken ve kuruluş sezonunun ilk penceresinden önce: yuvaların SaleApproachYearRoundPct yüzdesi her gün dener (günlük SaleApproachDailyPct[0] %),
        /// kalanı yalnız pencere açıkken ve açılışından önceki SaleApproachLeadDays günde (günlük SaleApproachDailyPct[1] %).</summary>
        public static bool ApproachRoll(World w, Player p, int slot)
        {
            var c = GameConfig.Current; long seed = MoraleModel.Salt(Seed(w, p), 0xA990, slot); var today = w.Calendar.Today;
            var tw = w.Calendar.TransferWindow(today);
            if (!tw.open && LastClose(w, today.Date).HasValue) return MoraleModel.Unit(MoraleModel.Salt(seed, ItRoll, w.Calendar.DayIndex)) * 100.0 < At(c.SaleApproachDailyPct, 1, 0.4);
            bool yearRound = MoraleModel.Unit(MoraleModel.Salt(seed, ItType)) * 100.0 < c.SaleApproachYearRoundPct;
            if (!yearRound)
            {
                int lead = MoraleModel.Pick(c.SaleApproachLeadDays, MoraleModel.Salt(seed, ItLead));
                if (!tw.open && !(tw.opens.HasValue && (tw.opens.Value.Date - today.Date).TotalDays <= lead)) return false;
            }
            return MoraleModel.Unit(MoraleModel.Salt(seed, ItRoll, w.Calendar.DayIndex)) * 100.0 < At(c.SaleApproachDailyPct, yearRound ? 0 : 1, yearRound ? 0.1 : 0.4);
        }

        // ---------- Pazar takvimi (karar): pencere kapandıktan sonra yapay zekâ teklif getirmez; sıradaki pencerenin hazırlığına her kulüp kendi gününde başlar ----------
        /// <summary>day gününe kadarki son pencere kapanışı (takvim olayı); hiç pencere kapanmadıysa null (kuruluş sezonunun başı).</summary>
        public static DateTime? LastClose(World w, DateTime day)
        {
            DateTime? best = null;
            foreach (var e in w.Calendar.Events) if (e.Type == CalendarEventType.TransferWindowClose && e.Date.Date <= day.Date && (best == null || e.Date.Date > best)) best = e.Date.Date;
            return best;
        }
        /// <summary>Kulübün, closed günü kapanan pencereden sonra pazara döndüğü gün (kulüp ve sezon başına kura — sezon boyunca sabit). Kış penceresi kapandıysa (yılın ilk yarısı): yaz hazırlığı,
        /// GameConfig.TransferSummerStart aralığından (1 Nisan – 31 Mayıs) eşit olasılıkla bir gün. Yaz penceresi kapandıysa: kış penceresinin açılışından (opens; takvimde yoksa 1 Ocak) SaleApproachLeadDays
        /// aralığından çekilen gün kadar önce.</summary>
        public static DateTime MarketStart(World w, Club buyer, DateTime closed, DateTime? opens)
        {
            var c = GameConfig.Current; long seed = MoraleModel.Salt(w.Settings.Seed, 0x3A4B, buyer.Id, w.Calendar.Season);
            if (closed.Month <= 6)
            {
                var (from, to) = SummerRange(closed.Year);
                int span = Math.Max(0, (int)(to - from).TotalDays);
                return from.AddDays(Math.Min(span, (int)(MoraleModel.Unit(MoraleModel.Salt(seed, 1)) * (span + 1))));
            }
            return (opens ?? new DateTime(closed.Year + 1, 1, 1)).Date.AddDays(-Math.Max(0, MoraleModel.Pick(c.SaleApproachLeadDays, MoraleModel.Salt(seed, 2))));
        }
        /// <summary>Yaz hazırlığının başlangıç aralığı (GameConfig.TransferSummerStart: ay, gün – ay, gün).</summary>
        private static (DateTime from, DateTime to) SummerRange(int year)
        {
            var r = GameConfig.Current.TransferSummerStart;
            int m0 = r != null && r.Length > 0 ? r[0] : 4, d0 = r != null && r.Length > 1 ? r[1] : 1, m1 = r != null && r.Length > 2 ? r[2] : 5, d1 = r != null && r.Length > 3 ? r[3] : 31;
            DateTime D(int m, int d) { m = Math.Max(1, Math.Min(12, m)); return new DateTime(year, m, Math.Max(1, Math.Min(DateTime.DaysInMonth(year, m), d))); }
            var a = D(m0, d0); var b = D(m1, d1);
            return b < a ? (a, a) : (a, b);
        }
        /// <summary>Kulüp bugün insan kulüplerinin oyuncularıyla ilgilenir / teklif getirir mi: pencere açıkken ve henüz hiçbir pencere kapanmadıysa evet; bir pencere kapandıktan sonra ancak kendi günü
        /// gelince (MarketStart). Transfer listesi, liste dışı ilgi, kulüplere önermenin yanıtı ve reddedilen kulübün geri dönüşü buna bakar (GameSession.AiSaleOffers, AiBuyerReturn).</summary>
        public static bool MarketOpen(World w, Club buyer)
        {
            var today = w.Calendar.Today.Date; var tw = w.Calendar.TransferWindow(today);
            if (tw.open) return true;
            var closed = LastClose(w, today); if (!closed.HasValue) return true;
            return today >= MarketStart(w, buyer, closed.Value, tw.opens);
        }
        /// <summary>Pazar şu an bütün kulüplere kapalıysa en erken açılacağı gün (yaz hazırlığında aralığın başı; kış hazırlığında açılıştan en uzun hazırlık süresi kadar önce); en az bir kulüp için açılmış olabiliyorsa null.</summary>
        public static DateTime? MarketOpensFrom(World w)
        {
            var today = w.Calendar.Today.Date; var tw = w.Calendar.TransferWindow(today);
            if (tw.open) return null;
            var closed = LastClose(w, today); if (!closed.HasValue) return null;
            DateTime first;
            if (closed.Value.Month <= 6) first = SummerRange(closed.Value.Year).from;
            else { var r = GameConfig.Current.SaleApproachLeadDays; int lead = r == null || r.Length == 0 ? 0 : Math.Max(r[0], r[r.Length - 1]); first = (tw.opens ?? new DateTime(closed.Value.Year + 1, 1, 1)).Date.AddDays(-lead); }
            return today >= first ? (DateTime?)null : first;
        }

        /// <summary>Kulüplere önerme: kulübün yanıt günü (önermeden kaç gün sonra; SaleOfferToClubsDays) ve fiyatın karşılaması gereken payı (SaleOfferToClubsTake) — önerme günü başına kura.</summary>
        public static int OfferReplyDay(World w, Player p, Club buyer, DateTime offeredOn) => Math.Max(1, MoraleModel.Pick(GameConfig.Current.SaleOfferToClubsDays, MoraleModel.Salt(Seed(w, p, buyer.Id), ItOtcDay, offeredOn.Ticks / TimeSpan.TicksPerDay)));
        public static double OfferTake(World w, Player p, Club buyer, DateTime offeredOn) => MoraleModel.PickD(GameConfig.Current.SaleOfferToClubsTake, MoraleModel.Salt(Seed(w, p, buyer.Id), ItOtcTake, offeredOn.Ticks / TimeSpan.TicksPerDay), 90) / 100.0;
        /// <summary>Kulüplere önermede yanıtların geldiği son gün (önermeden sonraki gün sayısı).</summary>
        public static int OfferLastDay() { var r = GameConfig.Current.SaleOfferToClubsDays; return r == null || r.Length == 0 ? 1 : Math.Max(1, Math.Max(r[0], r.Length > 1 ? r[1] : r[0])); }
    }
}
