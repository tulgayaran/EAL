using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>Oyuncunun kulübündeki yeri — satış direncinin sınıfı (TransferAi.StandingOf). Kayıtta sayı olarak.</summary>
    public enum SquadStanding { NewSigning = 0, Indispensable = 1, Starter = 2, Rotation = 3, Surplus = 4 }

    public enum BidReply { Accept, Reject, Counter }

    /// <summary>
    /// Yapay zekâ kulübünün SATIŞ kararı (kulübüne gelen transfer teklifine yanıt; tasarım §9 "Transfer teklifi — kulüple görüşme").
    /// 1) Oyuncunun yeri (StandingOf): yeni transfer · vazgeçilmez · ilk 11 (yedeği var) · rotasyon · fazla — A takımındaki OVR sırası ile piyasa değeri sırasının iyisinden.
    ///    Sınır zarı (Relaxed): kura sırası başına TransferKeyRelaxPct % olasılıkla kulüp vazgeçilmezlik sınırını düşürür — o değerlendirmede yalnız sırada ilk TransferKeyRankRelaxed
    ///    oyuncu vazgeçilmezdir; ilk 11'in kalanı, yedeği olmasa da, "ilk 11" sayılır.
    /// 2) İlk teklifte "satılık mı" kurası: yere göre ret olasılığı; alıcı kulüp satandan güçlüyse düşer (StrengthCut: en iyi 11 farkının her puanı için TransferRefuseGapCut %),
    ///    teklif piyasa değerini aştıkça düşer (ikisi de yeni transferde işlemez).
    /// 3) İstenen fiyat = piyasa değeri × yerin katsayısı (teklif başına kura). Teklifin DEĞERİ (ValueOf: satan kulübün gözünden — taksit iskontolu, koşullu ödeme olasılıkla,
    ///    satış payı ve geri alma hakkı artı, maaş katkısı eksi) istenen fiyatı karşılarsa kabul; yakınsa yarı yarıya kabul; çok altındaysa ret; arası karşı teklif.
    /// 4) Pazarlık: her yeni teklifte istenen fiyat biraz iner (yedeği olan oyuncuda daha çok), tabanın altına inmez; son turda kulüp son teklifini bildirir.
    /// Ret sonrası bekleme yoktur: alıcı hemen yeni teklif yapar. Yeni teklif öncekilerden yüksek değilse yanıt hep aynıdır (aynı kuralar); kulüp görüşmeye girmeden reddettiyse daha yüksek teklif
    /// yeni kuralarla baştan değerlendirilir; kulüp bir kez fiyat söylediyse o alıcıya fiyatı ve satma isteği sabittir.
    /// Kuralar deterministiktir: oyuncu + alıcı + satan kulüp + kura sırası (+ tur + kalem; MoraleModel.Salt) — her makinede aynı yanıt. Bütün aralıklar GameConfig.Transfer*.
    /// </summary>
    public static class TransferAi
    {
        // kura kalemleri (tuzun son ayırıcısı)
        private const int ItRefuse = 1, ItOverpay = 2, ItAsk = 3, ItFloor = 4, ItRounds = 5, ItNear = 6, ItNearPct = 7, ItInsult = 8, ItDrop = 9, ItDelay = 10, ItSellOnChance = 12, ItRaise = 14, ItSellOnPct = 13,
            ItDisc = 20, ItProb = 21, ItSellOnWorth = 22, ItProfitWorth = 23, ItBuyBackWorth = 24, ItRelax = 25;

        /// <summary>Kuraların tohumu: oyuncu + alıcı kulüp + satan kulüp + kura sırası (TransferBid.Draw). Kulüp görüşmeye girmeden reddettiyse ("not for sale") alıcının yeni teklifi,
        /// son kuranın çekildiği teklifi (TransferBid.DrawBase) en az RedrawRaise kadar aşınca kura sırası artar: değerlendirme baştan, yeni kuralarla yapılır (satılık mı, istenen fiyat,
        /// taban, tur sayısı, kalem değerlemesi). Aşmayan teklif (aynı, düşük ya da az yüksek) aynı kura sırasını taşır: aynı kuralar, aynı teklife hep aynı yanıt.
        /// Kulüp bir kez görüşmeye girdiyse (TransferBid.Talked) sıra artmaz ve "satılık mı" yeniden sorulmaz: söylediği fiyat sabittir.</summary>
        private static long Seed(World w, TransferBid b) => MoraleModel.Salt(BaseSeed(w, b), 0x51, b.Draw);
        private static long BaseSeed(World w, TransferBid b) => MoraleModel.Salt(MoraleModel.Salt(w.Settings.Seed, 0x7B1D, b.PlayerId, b.BuyerClubId), b.SellerClubId);

        /// <summary>Yeni kura için gereken en az artış (€): yeni teklif, son kuranın çekildiği teklifi (TransferBid.DrawBase) en az bu kadar aşarsa yeni kuralarla değerlendirilir —
        /// oyuncunun piyasa değerinin GameConfig.TransferRedrawRaise yüzdesi (aralıktan; o kura sırası için sabit). Küçük adımlarla da büyük sıçramayla da aynı toplam artış aynı sayıda kura verir.</summary>
        public static long RedrawRaise(World w, TransferBid prev, Player p)
            => (long)Math.Round(p.Value * U(GameConfig.Current.TransferRedrawRaise, MoraleModel.Salt(BaseSeed(w, prev), ItRaise, prev.Draw), 7.5) / 100.0);

        /// <summary>Teklifin kura sırasından bağımsız, sabit ölçüsü (€): "yeni teklif öncekinden yüksek mi" karşılaştırması bununla yapılır (yalnız bonservisli teklifte bonservisin kendisi).</summary>
        public static long Worth(World w, TransferBid bid, Player p, BidTerms t) => ValueOf(w, bid, p, t, BaseSeed(w, bid));
        private static double U(double[] range, long salt, double fallback) => MoraleModel.PickD(range, salt, fallback);

        /// <summary>Oyuncunun kulüpteki yeri; covered = mevkisinde yedeği var (aynı mevkiyi oynayan, OVR'ı en çok TransferCoverGap düşük başka A takımı oyuncusu).
        /// Sıra, A takımındaki OVR sırası ile piyasa değeri sırasından İYİ olanıdır: değeri yüksek genç, OVR'ı henüz düşük diye rotasyon ya da fazla sayılmaz
        /// (kulüp kaliteli gencini ilk 11 oyuncusu gibi korur). U21 kadrosundaki oyuncu A takımının değer sırasına göre yerleşir; en kötü rotasyondur.
        /// relaxed = sınır zarı tuttu (Relaxed): vazgeçilmezlik sınırı TransferKeyRank yerine TransferKeyRankRelaxed'dir ve yedeksizlik oyuncuyu vazgeçilmez yapmaz.</summary>
        public static SquadStanding StandingOf(World w, Club club, Player p, out bool covered, bool relaxed = false, Func<Player, int> ovrOf = null)
        {
            var c = GameConfig.Current;
            int Ovr(Player x) => ovrOf != null ? ovrOf(x) : x.Ovr;   // ovrOf: OVR'ı önbellekten veren çağıran (Sim.AiClubs — günde binlerce kez sorulur); sonuç aynıdır
            var squad = w.PlayersOf(club).Select(x => (p: x, ovr: Ovr(x))).OrderByDescending(x => x.ovr).ThenBy(x => x.p.Id).Select(x => x.p).ToList();
            int rank = squad.FindIndex(x => x.Id == p.Id) + 1;   // 0 = A takımında değil (U21)
            int pOvr = Ovr(p);
            covered = squad.Any(x => x.Id != p.Id && (x.Position == p.Position || x.AltPositions.Contains(p.Position)) && Ovr(x) >= pOvr - c.TransferCoverGap);
            if (p.JoinedOn.HasValue && (w.Calendar.Today.Date - p.JoinedOn.Value.Date).TotalDays < c.TransferNewDays) return SquadStanding.NewSigning;
            if (p.TransferListed) return SquadStanding.Surplus;
            bool youth = rank == 0;
            int valueRank = squad.Count(x => x.Id != p.Id && (x.Value > p.Value || x.Value == p.Value && x.Id < p.Id)) + 1;   // A takımında kaç oyuncu ondan değerli (+1)
            int place = youth ? valueRank : Math.Min(rank, valueRank);
            if (place <= (relaxed ? c.TransferKeyRankRelaxed : c.TransferKeyRank)) return SquadStanding.Indispensable;
            if (place <= 11) return covered || relaxed ? SquadStanding.Starter : SquadStanding.Indispensable;   // ilk 11: OVR ya da değer sırasında ilk 11 (kondisyon ve sakatlıktan bağımsız)
            if (youth) return SquadStanding.Rotation;   // U21 kadrosundaki genç: kulüp bırakabilir ama bedavaya vermez
            return place <= c.TransferRotationRank ? SquadStanding.Rotation : SquadStanding.Surplus;
        }

        /// <summary>Sınır zarı: bu kura sırasında kulüp vazgeçilmezlik sınırını düşürdü mü (TransferKeyRelaxPct %). Kura sırasına bağlıdır: aynı kuralarla yinelenen teklifte sonuç aynıdır,
        /// görüşmeye girmeden reddedilip yükseltilen teklifte (yeni kura sırası) zar yeniden atılır.</summary>
        public static bool Relaxed(World w, TransferBid b) => MoraleModel.Unit(MoraleModel.Salt(Seed(w, b), ItRelax, 99)) * 100.0 < GameConfig.Current.TransferKeyRelaxPct;

        /// <summary>Güç farkı indirimi (0–1): alıcı kulübün en iyi 11 ortalaması (Club.Best11) satanınkinden yüksekse farkın her puanı ret olasılığını TransferRefuseGapCut % küçültür
        /// (küçük kulüp güçlü alıcıya direnemez); alıcı güçlü değilse 0.</summary>
        public static double StrengthCut(World w, TransferBid bid)
        {
            var c = GameConfig.Current; var buyer = w.GetClub(bid.BuyerClubId); var seller = w.GetClub(bid.SellerClubId);
            if (buyer == null || seller == null || c.TransferRefuseGapCut <= 0) return 0;
            double gap = buyer.Best11(w) - seller.Best11(w);
            return gap <= 0 ? 0 : Math.Min(1.0, gap * c.TransferRefuseGapCut / 100.0);
        }

        public static string StandingLabel(SquadStanding s) => s switch
        {
            SquadStanding.NewSigning => "new signing", SquadStanding.Indispensable => "indispensable", SquadStanding.Starter => "first team", SquadStanding.Rotation => "rotation", _ => "surplus"
        };

        private static double At(double[] a, int i, double fallback) => a != null && i >= 0 && i < a.Length ? a[i] : fallback;

        /// <summary>Gol kaleminin mevki payı (GameConfig.TransferGoalShare: forvet · kanat / on numara · kenar orta saha · merkez orta saha · savunma ve ön libero · kaleci).</summary>
        private static double GoalShare(Position pos)
        {
            var g = GameConfig.Current.TransferGoalShare;
            switch (pos)
            {
                case Position.ST: case Position.CF: return At(g, 0, 1.0);
                case Position.LW: case Position.RW: case Position.CAM: return At(g, 1, 0.7);
                case Position.LM: case Position.RM: return At(g, 2, 0.5);
                case Position.CM: return At(g, 3, 0.4);
                case Position.GK: return At(g, 5, 0.0);
                default: return At(g, 4, 0.15);
            }
        }

        /// <summary>Sıraya bağlı olasılık: [liderin olasılığı, sıra başına düşüş, taban, sırasız kulüp].</summary>
        private static double RankChance(double[] a, int rank) => rank <= 0 ? At(a, 3, 0.05) : Math.Max(At(a, 2, 0.02), Math.Min(At(a, 0, 0.5), At(a, 0, 0.5) - At(a, 1, 0.08) * (rank - 1)));

        /// <summary>Alan kulübün yarışma başarısı olasılığı (kaba): lig sırasından (TransferTitleChance, TransferTopFourChance); kupa ve Avrupa sabit pay (TransferCupChance). Sözleşmenin yarışma primleri de bununla değerlenir (ContractAi).</summary>
        public static double AchievementChance(World w, int buyerClubId, int achievement)
        {
            var c = GameConfig.Current; int rank = MoraleModel.LeagueRank(w, buyerClubId);
            switch ((BidAchievement)achievement)
            {
                case BidAchievement.LeagueTitle: return RankChance(c.TransferTitleChance, rank);
                case BidAchievement.TopFour: return RankChance(c.TransferTopFourChance, rank);
                case BidAchievement.FaCup: return At(c.TransferCupChance, 0, 0.08);
                default: return At(c.TransferCupChance, 1, 0.05);
            }
        }

        /// <summary>Sayıya bağlı kalemin ölçeği: [başlangıç, bölen, taban] → başlangıç − N / bölen, taban ile 1 arasında (çok maç / gol isteyen kalem daha az eder).</summary>
        private static double CountScale(double[] a, int n, double start, double div, double floor)
        {
            double d = At(a, 1, div); if (d <= 0) return 1;
            return Math.Max(At(a, 2, floor), Math.Min(1.0, At(a, 0, start) - n / d));
        }

        /// <summary>Şartların satan kulüp için değeri (€). Kuralar teklifin kura sırasına özgüdür (tur değişse de aynı): aynı kalem her turda aynı gözle değerlenir.</summary>
        public static long ValueOf(World w, TransferBid bid, Player p, BidTerms t) => ValueOf(w, bid, p, t, Seed(w, bid));

        /// <summary>Şartların ALAN kulübe maliyeti (€) — yapay zekâ alıcı (Sim.SaleAi) karşı teklifi bununla tartar. ValueOf ile aynı hesap, tek farkla: koşullu ödemeler (maç sayısı, maç başı, gol)
        /// gerçekleşecek sayılır — TransferCondProb indirimi yok, yalnız sayıya bağlı ölçek (az maç / gol isteyen kalem tam tutarına yakın) —; kolay koşula bağlanan ödeme kulübe ucuz görünmez.</summary>
        public static long CostOf(World w, TransferBid bid, Player p, BidTerms t) => ValueOf(w, bid, p, t, Seed(w, bid), buyer: true);

        private static long ValueOf(World w, TransferBid bid, Player p, BidTerms t, long seed, bool buyer = false)
        {
            var c = GameConfig.Current; double v = t.Fee;
            foreach (var it in t.Items)
            {
                long s = MoraleModel.Salt(seed, (int)it.Kind);
                double prob = buyer ? 1.0 : U(c.TransferCondProb, MoraleModel.Salt(s, ItProb), 0.6);
                switch (it.Kind)
                {
                    case BidItemKind.Instalments:
                    {
                        double years = (Math.Max(1, it.Months) + 1) / 24.0;   // ortalama vade (yıl)
                        v += it.Amount * Math.Max(c.TransferInstalmentFloor, 1 - U(c.TransferInstalmentDiscount, MoraleModel.Salt(s, ItDisc), 7.5) / 100.0 * years);
                        break;
                    }
                    case BidItemKind.AfterApps: v += it.Amount * prob * CountScale(c.TransferAppsScale, it.N, 1.15, 60, 0.35); break;
                    case BidItemKind.PerApp: v += it.Amount * Math.Max(0, it.N) * prob * c.TransferPerAppShare; break;
                    case BidItemKind.AfterGoals: v += it.Amount * prob * GoalShare(p.Position) * CountScale(c.TransferGoalsScale, it.N, 1.2, 25, 0.2); break;
                    case BidItemKind.CompetitionBonus: v += it.Amount * AchievementChance(w, bid.BuyerClubId, it.Achievement); break;
                    case BidItemKind.NextSalePct: v += p.Value * it.Pct / 100.0 * U(c.TransferSellOnWorth, MoraleModel.Salt(s, ItSellOnWorth), 0.4); break;
                    case BidItemKind.NextProfitPct: v += p.Value * it.Pct / 100.0 * U(c.TransferProfitWorth, MoraleModel.Salt(s, ItProfitWorth), 0.17); break;
                    case BidItemKind.BuyBack: v += Math.Max(0, p.Value * c.TransferBuyBackGrowth - it.Amount) * U(c.TransferBuyBackWorth, MoraleModel.Salt(s, ItBuyBackWorth), 0.3); break;
                    case BidItemKind.WageContribution: v -= p.Wage * it.Pct / 100.0 * Math.Max(0, it.Months) / 12.0; break;
                    case BidItemKind.ExchangePlayer:   // takas oyuncusu: satan kulübün ona biçtiği değer; yapay zekâ alıcıda kendi oyuncusunu vermenin maliyeti
                    {
                        var x = w.GetPlayer(it.N); if (x == null) break;
                        v += buyer ? ExchangeCost(w, w.GetClub(bid.BuyerClubId), x) : ExchangeCredit(w, w.GetClub(bid.SellerClubId), x);
                        break;
                    }
                }
            }
            return (long)Math.Round(v);
        }

        /// <summary>TAKAS — yapay zekâ SATICININ takas oyuncusuna biçtiği değer (€): piyasa değerinin GameConfig.ExchangeCreditPct yüzdesi — oyuncu kulübün A takımında ilk 11'e girerse [0],
        /// rotasyona girerse (TransferRotationRank. sıraya kadar) [1], ikisine de girmezse [2] (0 = kulüp onu istemez: karşı teklifte çıkarır). Yer, OVR sırası ile değer sırasının iyisidir
        /// (değerli genç OVR'ı düşük diye istenmeyen sayılmaz).</summary>
        public static long ExchangeCredit(World w, Club club, Player x)
        {
            if (club == null || x == null) return 0;
            var c = GameConfig.Current; int ovr = 1, val = 1;
            foreach (var q in w.PlayersOf(club)) { if (q.Id == x.Id) continue; if (q.Ovr > x.Ovr) ovr++; if (q.Value > x.Value) val++; }
            return ExchangeCreditAt(x.Value, Math.Min(ovr, val));
        }

        /// <summary>Takas oyuncusuna, satıcının A takımındaki yerine göre biçilen değer (place: OVR sırası ile değer sırasının iyisi — ExchangeCredit'in ölçüsü; Sim.AiClubs kulüp özetinden hesaplar).</summary>
        public static long ExchangeCreditAt(long value, int place)
        {
            var c = GameConfig.Current; int k = place <= 11 ? 0 : place <= c.TransferRotationRank ? 1 : 2;
            double pct = c.ExchangeCreditPct != null && k < c.ExchangeCreditPct.Length ? c.ExchangeCreditPct[k] : 0;
            return (long)Math.Round(value * Math.Max(0, pct) / 100.0);
        }

        /// <summary>TAKAS — yapay zekâ ALICININ kendi oyuncusunu takasa vermesinin maliyeti (€): piyasa değerinin GameConfig.ExchangeOwnCostPct yüzdesi, oyuncunun kulüpteki yerine göre
        /// (StandingOf: yeni transfer / vazgeçilmez [0] · ilk 11 [1] · rotasyon [2] · fazlalık [3]) — vazgeçilmezini vermek kulübe değerinin katlarına mal olur, fazlalığı değerinin altına.</summary>
        public static long ExchangeCost(World w, Club club, Player x)
        {
            if (club == null || x == null) return 0;
            return ExchangeCostAt(x.Value, StandingOf(w, club, x, out _));
        }

        /// <summary>Kulübün kendi oyuncusunu takasa vermesinin maliyeti, oyuncunun kulüpteki yerine göre (ExchangeCost'un ölçüsü; yeri bilen çağıran için).</summary>
        public static long ExchangeCostAt(long value, SquadStanding st)
        {
            int k = st <= SquadStanding.Indispensable ? 0 : st == SquadStanding.Starter ? 1 : st == SquadStanding.Rotation ? 2 : 3;
            var a = GameConfig.Current.ExchangeOwnCostPct; double pct = a != null && k < a.Length ? a[k] : 100;
            return (long)Math.Round(value * Math.Max(0, pct) / 100.0);
        }

        /// <summary>Yanıt süresi (gün; 0 = aynı gün): teklif ve tur başına kura.</summary>
        public static int ReplyDelay(World w, TransferBid bid) => Math.Max(0, MoraleModel.Pick(GameConfig.Current.TransferReplyDays, MoraleModel.Salt(Seed(w, bid), bid.Round, ItDelay)));

        /// <summary>İlk teklifteki ret olasılığı (%): yerin aralığından; alıcı kulüp satandan güçlüyse küçülür (StrengthCut), teklifin değeri piyasa değerini aştıkça düşer (ikisi de yeni transferde işlemez).</summary>
        public static double RefusalPct(World w, TransferBid bid, Player p, SquadStanding st, long offerValue)
        {
            var c = GameConfig.Current; long seed = Seed(w, bid);
            double[] range = st == SquadStanding.NewSigning ? c.TransferRefuseNew : st == SquadStanding.Indispensable ? c.TransferRefuseKey : st == SquadStanding.Starter ? c.TransferRefuseStarter : st == SquadStanding.Rotation ? c.TransferRefuseRotation : null;
            if (range == null) return 0;
            double pct = U(range, MoraleModel.Salt(seed, ItRefuse), 0);
            if (st != SquadStanding.NewSigning) pct *= 1 - StrengthCut(w, bid);
            if (st != SquadStanding.NewSigning && p.Value > 0 && c.TransferOverpayStep > 0)
            {
                double over = (double)offerValue / p.Value - 1.0;
                if (over > 0) pct -= over / c.TransferOverpayStep * U(c.TransferOverpayDrop, MoraleModel.Salt(seed, ItOverpay), 12);
            }
            return Math.Max(0, Math.Min(100, pct));
        }

        /// <summary>İlk değerlendirme: yer, açılış fiyatı, taban, tur sayısı (teklife yazılır).</summary>
        private static void Setup(World w, TransferBid bid, Club seller, Player p)
        {
            var c = GameConfig.Current; long seed = Seed(w, bid);
            var st = StandingOf(w, seller, p, out _, Relaxed(w, bid));
            bid.Standing = (int)st;
            double[] ask = st == SquadStanding.Surplus ? c.TransferAskSurplus : st == SquadStanding.Rotation ? c.TransferAskRotation : st == SquadStanding.Starter ? c.TransferAskStarter : c.TransferAskKey;
            long open = Money.RoundFee((long)Math.Round(p.Value * U(ask, MoraleModel.Salt(seed, ItAsk), 1.0)));
            if (p.TransferListed && p.AskingPrice > 0) open = Math.Min(open, p.AskingPrice);
            bid.OpenAsk = bid.Ask = open;
            bid.AskFloor = (long)Math.Round(open * U(c.TransferAskFloor, MoraleModel.Salt(seed, ItFloor), 0.9));
            bid.MaxRounds = Math.Max(1, MoraleModel.Pick(c.TransferMaxRounds, MoraleModel.Salt(seed, ItRounds)));
        }

        /// <summary>
        /// Yapay zekâ satıcının yanıtı: bid.Offer değerlendirilir; teklifin pazarlık durumu (Standing, Ask, Final, Counter, Response) güncellenir.
        /// Counter dönerse bid.Counter karşı tekliftir (çağıran durumu ve mesajı işler).
        /// </summary>
        public static BidReply Decide(World w, TransferBid bid)
        {
            var c = GameConfig.Current; long seed = Seed(w, bid);
            var p = w.GetPlayer(bid.PlayerId); var seller = w.GetClub(bid.SellerClubId);
            string sur = Negotiator.Surname(p.Name), who = seller.Name;
            if (bid.Standing < 0) Setup(w, bid, seller, p);
            var st = (SquadStanding)bid.Standing;
            StandingOf(w, seller, p, out bool covered);
            var offer = bid.Offer; long v = ValueOf(w, bid, p, offer);

            // 1) satılık mı (yalnız ilk teklifte; kulüp bu alıcıyla daha önce görüşmeye girdiyse sorulmaz)
            if (bid.Round <= 1 && !bid.Talked)
            {
                double refuse = RefusalPct(w, bid, p, st, v);
                if (MoraleModel.Unit(MoraleModel.Salt(seed, ItRefuse, 99)) * 100.0 < refuse)
                {
                    bid.Response = st == SquadStanding.NewSigning ? $"{who} have only just signed {sur} and will not sell him."
                        : st == SquadStanding.Indispensable ? $"{who} consider {sur} indispensable — he is not for sale."
                        : $"{who} are not interested in selling {sur}.";
                    return BidReply.Reject;
                }
            }
            else if (bid.Round > 1)
            {
                // 2) yeni turda kulüp biraz yumuşar (tabanın altına inmez)
                double drop = U(covered ? c.TransferAskDropCovered : c.TransferAskDrop, MoraleModel.Salt(seed, bid.Round, ItDrop), 5) / 100.0;
                bid.Ask = Math.Max(bid.AskFloor, (long)Math.Round(bid.Ask * (1 - drop)));
            }
            bid.Talked = true;   // kulüp görüşmeye girdi: bundan sonra bu alıcıya "satılık değil" demez, kuraları (istediği fiyat) değişmez

            // takas: kulübün istemediği takas oyuncusu (değeri 0) olan teklif olduğu gibi kabul edilmez — kulüp onu çıkarıp karşı teklif verir (son teklifini bildirdiyse reddeder)
            var unwanted = offer.ExchangeIds.Select(w.GetPlayer).Where(x => x == null || ExchangeCredit(w, seller, x) <= 0).ToList();
            string noThanks = unwanted.Count == 0 ? "" : $"{who} are not interested in {string.Join(" or ", unwanted.Select(x => x == null ? "that player" : x.Name))}. ";
            // 3) fiyat
            if (unwanted.Count == 0 && v >= bid.Ask) { bid.Response = $"{who} accept your offer for {sur}."; return BidReply.Accept; }
            double near = U(c.TransferNearAccept, MoraleModel.Salt(seed, bid.Round, ItNear), 0.94);
            if (unwanted.Count == 0 && v >= bid.Ask * near && MoraleModel.Unit(MoraleModel.Salt(seed, bid.Round, ItNearPct, 99)) * 100.0 < U(c.TransferNearAcceptPct, MoraleModel.Salt(seed, bid.Round, ItNearPct), 50))
            { bid.Response = $"{who} accept your offer for {sur}."; return BidReply.Accept; }
            double insult = U(c.TransferInsult, MoraleModel.Salt(seed, bid.Round, ItInsult), 0.35);
            if (v < bid.Ask * insult) { bid.Response = $"{who} dismiss your offer for {sur} as derisory."; return BidReply.Reject; }
            if (bid.Final) { bid.Response = noThanks + $"{who} had made their final offer for {sur} — the talks are over."; return BidReply.Reject; }

            // 4) karşı teklif
            var ct = BuildCounter(w, bid, p, offer, st);
            bid.Final = bid.Round >= bid.MaxRounds;   // son teklif: alıcı kabul eder ya da çekilir (yeni teklif gönderilmez)
            bid.Counter = ct;
            bid.AddStep(w.Calendar.Today, bid.SellerClubId, ct, bid.Final);   // teklif geçmişi: satıcının karşı teklifi
            bid.Response = noThanks + (bid.Final ? $"{who} make their final offer for {sur}: {Describe(ct)}. Take it or leave it."
                : v >= bid.Ask ? $"{who} would accept {Describe(ct)} for {sur}." : $"{who} want more for {sur}: {Describe(ct)}.");
            return BidReply.Counter;
        }

        /// <summary>Karşı teklif: alıcının şartlarından başlar, değeri istenen fiyata tamamlar — kimi zaman sonraki satış payı ister, koşullu ödemeler ağırsa yarısını garantiye çevirir,
        /// kalanı peşin bonservise ekler.</summary>
        private static BidTerms BuildCounter(World w, TransferBid bid, Player p, BidTerms offer, SquadStanding st)
        {
            var c = GameConfig.Current; long seed = Seed(w, bid);
            var ct = offer.Clone();
            // sonraki satış payı isteği (teklif başına bir kez karar verilir; yalnız kadroda yeri olan oyuncuda)
            if (st <= SquadStanding.Starter && ct.Find(BidItemKind.NextSalePct) == null && ct.Find(BidItemKind.NextProfitPct) == null
                && MoraleModel.Unit(MoraleModel.Salt(seed, ItSellOnChance, 99)) * 100.0 < U(c.TransferCounterSellOnChance, MoraleModel.Salt(seed, ItSellOnChance), 40))
            {
                int pct = MoraleModel.Pick(c.TransferCounterSellOn, MoraleModel.Salt(seed, ItSellOnPct)); int step = Math.Max(1, c.TransferSellOnStep); pct = Math.Max(step, (int)Math.Round(pct / (double)step) * step);
                ct.Items.Add(new BidItem { Kind = BidItemKind.NextSalePct, Pct = pct });
            }
            // koşullu ödemeler toplamda TransferCondShareMax payını aşıyorsa TransferCondCut katına indirilir (fark garantiye istenir)
            long cond = ct.ConditionalMax;
            if (cond > 0 && cond > c.TransferCondShareMax * (cond + ct.Guaranteed))
                foreach (var it in ct.Items)
                    if (it.Kind == BidItemKind.AfterApps || it.Kind == BidItemKind.AfterGoals || it.Kind == BidItemKind.CompetitionBonus || it.Kind == BidItemKind.PerApp)
                        it.Amount = Math.Max(Money.FeeStep(it.Amount), Money.RoundFee((long)Math.Round(it.Amount * c.TransferCondCut)));
            { var sellerClub = w.GetClub(bid.SellerClubId); ct.Items.RemoveAll(i => i.Kind == BidItemKind.ExchangePlayer && (w.GetPlayer(i.N) == null || ExchangeCredit(w, sellerClub, w.GetPlayer(i.N)) <= 0)); }   // takas: kulübün istemediği oyuncu karşı teklifte yok
            long need = bid.Ask - ValueOf(w, bid, p, ct);
            if (need <= 0) return ct;
            long fee = Money.RoundFee(ct.Fee + need); if (fee < ct.Fee + need) fee += Money.FeeStep(fee);
            ct.Fee = fee;
            return ct;
        }

        public static string AchievementLabel(int a) => (BidAchievement)a switch
        {
            BidAchievement.LeagueTitle => "winning the league", BidAchievement.TopFour => "a top-four finish", BidAchievement.FaCup => "winning the FA Cup", _ => "winning a European trophy"
        };

        /// <summary>Oyuncu adı çözücüsü (takas kalemlerinin metni için; GameSession kurulurken bağlanır — dünya aynı veriyse her oturumda aynı adı verir).</summary>
        public static Func<int, string> PlayerName;
        public static string NameOf(int playerId) => PlayerName?.Invoke(playerId) ?? "player #" + playerId;

        /// <summary>Kalemin tek satırlık metni (mesajlar ve teklif sayfası).</summary>
        public static string Describe(BidItem it) => it.Kind switch
        {
            BidItemKind.Instalments => $"{Money.Format(it.Amount)} over {it.Months} months",
            BidItemKind.AfterApps => $"{Money.Format(it.Amount)} after {it.N} league appearances",
            BidItemKind.PerApp => $"{Money.Format(it.Amount)} per league appearance (up to {it.N})",
            BidItemKind.AfterGoals => $"{Money.Format(it.Amount)} after {it.N} league goals",
            BidItemKind.CompetitionBonus => $"{Money.Format(it.Amount)} for {AchievementLabel(it.Achievement)}",
            BidItemKind.NextSalePct => $"{it.Pct}% of the next sale",
            BidItemKind.NextProfitPct => $"{it.Pct}% of the profit from the next sale",
            BidItemKind.BuyBack => $"buy-back at {Money.Format(it.Amount)}",
            BidItemKind.WageContribution => $"{it.Pct}% of his wage paid by the selling club for {it.Months} months",
            BidItemKind.ExchangePlayer => $"{NameOf(it.N)} in exchange",
            BidItemKind.ExchangeFor => "part of an exchange deal",
            _ => it.Kind.ToString()
        };

        public static string Describe(BidTerms t)
        {
            var parts = new List<string>();
            if (t.Fee > 0 || !t.Items.Any(i => i.Kind == BidItemKind.ExchangePlayer || i.Kind == BidItemKind.ExchangeFor)) parts.Add(Money.Format(t.Fee) + " up front");   // bonservissiz takasta "€0 up front" yazılmaz
            foreach (var it in t.Items) parts.Add(Describe(it));
            return string.Join(", ", parts);
        }

        /// <summary>Süren yükümlülüğün tek satırlık metni, bakan kulübün gözünden (ödüyorsa "to …", alıyorsa "from …"): oyuncunun Contract sekmesi ve Transfers › Clauses.</summary>
        public static string Describe(World w, TransferObligation o, Club viewer)
        {
            var payer = w.GetClub(o.PayerClubId); var payee = w.GetClub(o.PayeeClubId);
            string who = viewer != null && viewer.Id == o.PayerClubId ? "to " + (payee?.Name ?? "—") : "from " + (payer?.Name ?? "—");
            switch (o.Kind)
            {
                case BidItemKind.Instalments: return $"{Money.Format(o.Amount)} {who} in {o.MonthsLeft} monthly instalment{(o.MonthsLeft == 1 ? "" : "s")}";
                case BidItemKind.AfterApps: return $"{Money.Format(o.Amount)} {who} after {o.N} league appearances ({o.Count} so far)";
                case BidItemKind.PerApp: return $"{Money.Format(o.Amount)} {who} per league appearance ({o.Count} of {o.N})";
                case BidItemKind.AfterGoals: return $"{Money.Format(o.Amount)} {who} after {o.N} league goals ({o.Count} so far)";
                case BidItemKind.CompetitionBonus: return $"{Money.Format(o.Amount)} {who} for {AchievementLabel(o.Achievement)}";
                case BidItemKind.NextSalePct: return $"{o.Pct}% of the next sale {who}";
                case BidItemKind.NextProfitPct: return $"{o.Pct}% of the profit from the next sale {who}";
                case BidItemKind.BuyBack: return $"{payee?.Name ?? "—"} can buy him back for {Money.Format(o.Amount)}";
                default: return $"{payer?.Name ?? "—"} pay {o.Pct}% of his wage for {o.MonthsLeft} more month{(o.MonthsLeft == 1 ? "" : "s")}";
            }
        }

        /// <summary>Kalem sınırları (Normalize ve teklif sayfasının − / + düğmeleri): lig maçı ve gol sayısı, satış / kâr payı %, maaş katkısı % ve ayı. Taksit ayı ayardadır (InstalmentMonths).</summary>
        public const int MaxCount = 100, MaxSharePct = 50, MaxWagePct = 100, MaxWageMonths = 60;

        /// <summary>Taksit süresinin sınırları (ay): GameConfig.TransferInstalmentMonths [en az, en çok].</summary>
        public static (int min, int max) InstalmentMonths()
        {
            var r = GameConfig.Current.TransferInstalmentMonths;
            int lo = r != null && r.Length > 0 ? Math.Max(1, r[0]) : 2, hi = r != null && r.Length > 1 ? r[1] : 12;
            return (lo, Math.Max(lo, hi));
        }

        /// <summary>Şartların doğrulaması ve yuvarlanması (komutta): tutarlar €0,1M adımına, sayılar sınırlarına; aynı türden tek kalem; bonservisi ve kalemi olmayan boş teklif geçersiz. Hata metni ya da null.</summary>
        public static string Normalize(BidTerms t)
        {
            if (t == null) return "invalid offer";
            if (t.Fee < 0) return "invalid fee";
            t.Fee = Money.RoundOffer(t.Fee);
            var seen = new HashSet<BidItemKind>(); var swapped = new HashSet<int>();
            foreach (var it in t.Items)
            {
                if (!Enum.IsDefined(typeof(BidItemKind), it.Kind) || it.Kind == BidItemKind.ExchangeFor) return "unknown clause";
                if (it.Kind == BidItemKind.ExchangePlayer)   // takas oyuncusu: aynı oyuncu bir kez, en çok TransferExchangeMax (oyuncunun uygunluğunu komut denetler — GameSession.ExchangeCheck)
                {
                    it.Amount = 0; it.Pct = 0; it.Months = 0; it.Achievement = 0;
                    if (!swapped.Add(it.N)) return "The same player cannot be added twice.";
                    if (swapped.Count > Math.Max(0, GameConfig.Current.TransferExchangeMax)) return $"No more than {Math.Max(0, GameConfig.Current.TransferExchangeMax)} players can be exchanged in one deal.";
                    continue;
                }
                if (!seen.Add(it.Kind)) return "Each fee or clause can be added only once.";
                switch (it.Kind)
                {
                    case BidItemKind.Instalments: { var (lo, hi) = InstalmentMonths(); it.Amount = Money.RoundOffer(it.Amount); it.Months = Clamp(it.Months, lo, hi); if (it.Amount <= 0) return "Set the instalment amount."; break; }
                    case BidItemKind.AfterApps: it.Amount = Money.RoundOffer(it.Amount); it.N = Clamp(it.N, 1, MaxCount); if (it.Amount <= 0) return "Set the appearance fee."; break;
                    case BidItemKind.PerApp: it.Amount = Math.Max(0, it.Amount / 10_000 * 10_000); it.N = Clamp(it.N, 1, MaxCount); if (it.Amount <= 0) return "Set the fee per appearance."; break;
                    case BidItemKind.AfterGoals: it.Amount = Money.RoundOffer(it.Amount); it.N = Clamp(it.N, 1, MaxCount); if (it.Amount <= 0) return "Set the goal bonus."; break;
                    case BidItemKind.CompetitionBonus: it.Amount = Money.RoundOffer(it.Amount); if (it.Amount <= 0) return "Set the competition bonus."; if (!Enum.IsDefined(typeof(BidAchievement), it.Achievement)) return "Choose the achievement."; break;
                    case BidItemKind.NextSalePct: case BidItemKind.NextProfitPct: it.Pct = Clamp(it.Pct, 1, MaxSharePct); break;
                    case BidItemKind.BuyBack: it.Amount = Money.RoundOffer(it.Amount); if (it.Amount <= 0) return "Set the buy-back price."; break;
                    case BidItemKind.WageContribution: it.Pct = Clamp(it.Pct, 1, MaxWagePct); it.Months = Clamp(it.Months, 1, MaxWageMonths); break;
                }
            }
            if (seen.Contains(BidItemKind.NextSalePct) && seen.Contains(BidItemKind.NextProfitPct)) return "Choose either a percentage of the next sale or of its profit, not both.";
            if (t.Fee <= 0 && t.Items.Count == 0) return "Enter a fee.";   // boş teklif gönderilmez (bonservis kutusu silinmiş, kalem yok)
            return null;
        }
        private static int Clamp(int v, int lo, int hi) => Math.Max(lo, Math.Min(hi, v));
    }
}
