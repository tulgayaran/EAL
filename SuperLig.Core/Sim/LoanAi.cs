using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>Oyuncunun veren kulüpteki kiralık sınıfı (LoanAi.ClassOf). Kayıtta sayı olarak.
    /// Key = verilmez (yeni transfer, sırada ilk TransferKeyRank, yedeği olmayan ilk 11) · Starter = ilk 11 (yedeği var) · Rotation = rotasyon (TransferRotationRank. sıraya kadar) ·
    /// Reserve = kullanılmayan yedek (sonrası) · Youth = genç (U21MaxAge yaş ve altı; U21 kadrosunda ya da A takımında ilk 11'in dışında).</summary>
    public enum LoanClass { Key = 0, Starter = 1, Rotation = 2, Reserve = 3, Youth = 4 }

    /// <summary>
    /// KİRALIK kararları (tasarım §9 "Kiralık"; akış GameSession.Loans.cs — buradakiler saf hesaptır).
    /// VEREN YAPAY ZEKÂ KULÜBÜ (Decide — insan kulübü kiralamak isteyince):
    /// 1) Sınıf (ClassOf): A takımındaki OVR sırasından ve yaştan. Key hiç verilmez.
    /// 2) "Kiralık mı" kurası (oyuncu + alan kulüp + sezon; aynı teklife hep aynı yanıt): ret olasılığı sınıfın aralığından (LoanRefuseStarter / Rotation / Reserve / Youth); teklif istenen paketi
    ///    aştıkça düşer (LoanOverpayStep başına LoanOverpayDrop). Kulüp bir kez şart söylediyse (Talked) yeniden sorulmaz.
    /// 3) İstenen AYLIK PAKET = aylık ücret (piyasa değerinin LoanAskFeePct — ilk 11 ve rotasyonda LoanAskFeeKeyPct — yüzdesi) + maaşın LoanAskWagePct yüzdesi. Teklifin değeri (Value) oynadığı ve
    ///    oynamadığı ayın paketlerinden DÜŞÜĞÜDÜR (oynamadığı ayı boş bırakan teklif değersizdir). Zorunlular: maaş payı tabanı (LoanWageFloorPct), gençte en az Squad Player sözü,
    ///    aynı ligdeki kulüpte "kendi kulübüne karşı oynayamaz". Geri çağırma hakkı pazarlığa açıktır: ilk 11 / rotasyonda teklif hakkı vermiyorsa istek LoanRecallPremium % büyür (RecallPremium). Değer isteği (× LoanNearAccept) karşılıyor ve zorunlular tamamsa kabul; ikinci ve sonraki
    ///    turda isteğin LoanInsult oranının altındaysa ret (ilk teklifte kulüp istediğini söyler); arası karşı teklif (BuildCounter: gençte oynamadığı ayın paketi × LoanUnusedMarkup — kulüp oynamasını ister).
    /// 4) Pazarlık: her yeni teklifte istek LoanAskDrop % iner, tabanın (LoanAskFloor) altına inmez; LoanMaxRounds. turda son teklif.
    /// ALAN YAPAY ZEKÂ KULÜBÜ (insan kulübünün oyuncusuna istek):
    /// 5) Kim istenir (Wanted): genç — U21MaxAge yaş ve altı, ilk 11'imde olmayan; normal — A takımında ilk 11'in dışındaki 21 üstü oyuncu (daha seyrek). Kiralık listesindeki oyuncu (LoanListed)
    ///    her sırada istenir (yaşına bakılmadan en az normal oyuncu olasılığının LoanListedBoost katı). Günlük olasılık (ApproachRoll): LoanApproachDailyPct[genç · normal] %; gençte bu, kulübün potansiyeli EN YÜKSEK gencinin olasılığıdır —
    ///    gençler potansiyele göre sıralanır (TalentOrder), her sıra olasılığı LoanTalentDecay ile çarpar (TalentWeight): istekler kadronun en yetenekli birkaç gencinde toplanır;
    ///    takvim transferle aynı — oyuncuların SaleApproachYearRoundPct yüzdesi yıl boyu (pencere dönemi dışında × LoanApproachYearRoundK), kalanı yalnız pencere açıkken ve açılıştan önceki
    ///    SaleApproachLeadDays günde.
    /// 6) Kim ister (Borrowers): oyuncuyu oynatacak (uyum = OVR − kulübün Best11'i, LoanFitLow … LoanFitHigh) ve benden zayıf (Best11'i en az LoanLowerGap düşük) kulüpler, sezonluk sabit sırayla.
    /// 7) Teklif (BuildOffer): aylık ücret değerin LoanOfferFeePct yüzdesi, maaşın LoanOfferWagePct yüzdesi (kulübün en yüksek maaşını aşmaz), sezon sonuna kadar, uyum ≥ LoanStarterFit ise
    ///    Regular Starter yoksa Squad Player sözü. Gizli tavan = açılış paketinin LoanCeilingMult katı.
    /// 8) Karşı teklife yanıt (Reply): paketin büyüğü (Cost) tavanı aşmıyor ve söz tutulabilir düzeydeyse kabul; aşıyorsa açılış–tavan farkının LoanRaise yüzdesi kadar yükseltir (FitTo);
    ///    LoanRounds yükseltmeden sonuncusu son tekliftir; hakkı bittiyse çekilir.
    /// MAÇLARI OYNANMAYAN KULÜPTE AY (SimPlayed): kiralık başına sabit bir oynama olasılığı (uyuma göre LoanSimPlayLow / Mid / High), her ay kura.
    /// Kuralar deterministiktir (oyuncu + kulüp + sezon; MoraleModel.Salt) — her makinede aynı. Bütün aralıklar GameConfig.Loan*.
    /// </summary>
    public static class LoanAi
    {
        private const int ItRefuse = 1, ItOver = 2, ItFee = 3, ItWage = 4, ItFloor = 5, ItWageFloor = 6, ItRounds = 7, ItNear = 8, ItInsult = 9, ItDrop = 10, ItDelay = 11, ItMarkup = 13,
            ItOrder = 20, ItType = 21, ItLead = 22, ItRoll = 23, ItOfferFee = 24, ItOfferWage = 25, ItCeil = 26, ItBuyRounds = 27, ItRaise = 28, ItSim = 29, ItSimRoll = 30, ItSimApps = 31, ItRecall = 32, ItInterest = 33, ItTalent = 34, ItRecallPrem = 35, ItNoFee = 36;

        private static long Seed(World w, Player p) => MoraleModel.Salt(w.Settings.Seed, 0x10A7, p.Id, w.Calendar.Season);
        private static long Seed(World w, Player p, int clubId) => MoraleModel.Salt(Seed(w, p), 0xC1B, clubId);
        private static double U(double[] range, long salt, double fallback) => MoraleModel.PickD(range, salt, fallback);
        private static double At(double[] a, int i, double fallback) => a != null && i >= 0 && i < a.Length ? a[i] : fallback;
        private static int Round10(double v) => (int)Math.Max(0, Math.Min(100, Math.Round(v / 10.0) * 10));
        private static int Floor10(double v) => (int)Math.Max(0, Math.Min(100, Math.Floor(v / 10.0) * 10));

        /// <summary>Aylık ücret adımı (€): 100 binin altı 1.000, üstü 5.000. Teklif kutuları ve komutlar bu adıma yuvarlar.</summary>
        public static long FeeStep(long v) => v < 100_000 ? 1_000 : 5_000;
        public static long RoundFee(long v) { if (v <= 0) return 0; long s = FeeStep(v); return Math.Max(s, (long)Math.Round(v / (double)s) * s); }
        private static long RoundUp(long v) { if (v <= 0) return 0; long s = FeeStep(v); return (v + s - 1) / s * s; }
        private static long RoundDown(long v) { if (v <= 0) return 0; long s = FeeStep(v); return v / s * s; }

        /// <summary>Kulübün lig maçları oynatılıyor mu (Premier League, Championship ya da arka plan ligi — World.LeagueOf): kiralık oyuncunun ayı gerçek maçlardan sayılır; değilse kurayla (SimPlayed).</summary>
        public static bool Tracked(World w, Club c) => c != null && (c.InSuperLig || w.ChampionshipClubIds.Contains(c.Id) || w.LeagueOf(c.Id) != null);
        /// <summary>İki kulüp resmî maçta karşılaşabilir mi (ikisi de İngiltere'nin oynanan liglerinde: Premier League ya da Championship — lig ya da FA Cup) — "kendi kulübüne karşı oynayabilir" seçeneği yalnız o zaman anlam taşır.</summary>
        public static bool Meets(World w, Club a, Club b) => a != null && b != null && (a.InSuperLig || w.ChampionshipClubIds.Contains(a.Id)) && (b.InSuperLig || w.ChampionshipClubIds.Contains(b.Id));

        /// <summary>Teklifin değeri, veren kulübün gözünden (€ / ay): oynadığı ve oynamadığı ayın paketlerinden düşüğü.</summary>
        public static long Value(LoanTerms t, Player p) => Math.Min(t.PlayingPackage(p.Wage), t.UnusedPackage(p.Wage));
        /// <summary>Teklifin maliyeti, alan kulübün gözünden (€ / ay): iki paketin büyüğü.</summary>
        public static long Cost(LoanTerms t, Player p) => Math.Max(t.PlayingPackage(p.Wage), t.UnusedPackage(p.Wage));

        /// <summary>Oyuncunun veren kulüpteki kiralık sınıfı: A takımındaki OVR sırası ve yaş (piyasa değeri sırası sayılmaz — değerli genç kiralığa verilebilir).</summary>
        public static LoanClass ClassOf(World w, Club club, Player p)
        {
            var c = GameConfig.Current;
            if (p.JoinedOn.HasValue && (w.Calendar.Today.Date - p.JoinedOn.Value.Date).TotalDays < c.TransferNewDays) return LoanClass.Key;
            var squad = w.PlayersOf(club).OrderByDescending(x => x.Ovr).ThenBy(x => x.Id).ToList();
            int rank = squad.FindIndex(x => x.Id == p.Id) + 1;   // 0 = A takımında değil (U21 kadrosu)
            bool young = p.Age <= c.U21MaxAge;
            if (rank == 0) return LoanClass.Youth;
            if (rank <= c.TransferKeyRank) return LoanClass.Key;
            if (rank <= 11)
            {
                bool covered = squad.Any(x => x.Id != p.Id && (x.Position == p.Position || x.AltPositions.Contains(p.Position)) && x.Ovr >= p.Ovr - c.TransferCoverGap);
                return covered ? LoanClass.Starter : LoanClass.Key;
            }
            if (young) return LoanClass.Youth;
            return rank <= c.TransferRotationRank ? LoanClass.Rotation : LoanClass.Reserve;
        }

        public static string ClassLabel(LoanClass k) => k switch { LoanClass.Key => "key player", LoanClass.Starter => "first team", LoanClass.Rotation => "rotation", LoanClass.Reserve => "unused reserve", _ => "youngster" };

        public static string PlayingTimeLabel(LoanPlayingTime t) => t switch
        {
            LoanPlayingTime.ImportantPlayer => "Important Player", LoanPlayingTime.RegularStarter => "Regular Starter", LoanPlayingTime.SquadPlayer => "Squad Player", LoanPlayingTime.ImpactSub => "Impact Sub", _ => "None Selected"
        };

        /// <summary>Sözün gerektirdiği pay (kulübün o ayki resmî maçlarının oranı) ve neyin sayıldığı (starts: ilk 11'de başladığı maçlar; değilse oynadığı maçlar). Söz yoksa bir maçta oynaması yeter.</summary>
        public static (double share, bool starts) Promise(LoanPlayingTime t)
        {
            var a = GameConfig.Current.LoanPlayingShare;
            switch (t)
            {
                case LoanPlayingTime.ImportantPlayer: return (At(a, 0, 0.75), true);
                case LoanPlayingTime.RegularStarter: return (At(a, 1, 0.60), true);
                case LoanPlayingTime.SquadPlayer: return (At(a, 2, 0.45), false);
                case LoanPlayingTime.ImpactSub: return (At(a, 3, 0.25), false);
                default: return (0, false);
            }
        }

        /// <summary>Ay "oynadı" mı: kulübün o ayki resmî maçı yoksa evet (söz bozulmaz); söz yoksa en az bir maçta oynadıysa; söz varsa payı tutturduysa.</summary>
        public static bool MonthPlayed(PlayerLoan l)
        {
            if (l.Matches <= 0) return true;
            var (share, starts) = Promise(l.Terms.PlayingTime);
            if (share <= 0) return l.Apps > 0;
            return (starts ? l.Starts11 : l.Apps) >= share * l.Matches - 1e-9;
        }

        // =====================================================================
        // Veren yapay zekâ kulübü
        // =====================================================================
        public static int ReplyDelay(World w, LoanBid bid) { var p = w.GetPlayer(bid.PlayerId); return Math.Max(0, MoraleModel.Pick(GameConfig.Current.LoanReplyDays, MoraleModel.Salt(Seed(w, p, bid.BuyerClubId), ItDelay, bid.Id, bid.Round))); }

        private static void Setup(World w, LoanBid bid, Club seller, Player p)
        {
            var c = GameConfig.Current; long seed = Seed(w, p, bid.BuyerClubId);
            var cls = ClassOf(w, seller, p); bid.Class = (int)cls;
            double feePct = U(cls == LoanClass.Starter || cls == LoanClass.Rotation || cls == LoanClass.Key ? c.LoanAskFeeKeyPct : c.LoanAskFeePct, MoraleModel.Salt(seed, ItFee), 0.3);
            long fee = RoundFee((long)Math.Round(p.Value * feePct / 100.0));
            int wagePct = Round10(U(c.LoanAskWagePct, MoraleModel.Salt(seed, ItWage), 100));
            bid.OpenAsk = bid.Ask = fee + p.Wage / 12 * wagePct / 100;
            bid.AskFloor = (long)Math.Round(bid.OpenAsk * U(c.LoanAskFloor, MoraleModel.Salt(seed, ItFloor), 0.75));
            bid.WageFloor = Math.Min(wagePct, Round10(U(c.LoanWageFloorPct, MoraleModel.Salt(seed, ItWageFloor), 60)));
            bid.MaxRounds = Math.Max(1, MoraleModel.Pick(c.LoanMaxRounds, MoraleModel.Salt(seed, ItRounds)));
        }

        /// <summary>Geri çağırma hakkının fiyatı: ilk 11 ve rotasyon oyuncusunda teklif hakkı vermiyorsa istenen paket bu oran kadar büyür (LoanRecallPremium %; alan kulüp + oyuncu başına sezonluk kura).
        /// Hak pazarlığa açıktır — zorunlu değildir; öteki sınıflarda ve hakkı veren teklifte 0.</summary>
        public static double RecallPremium(World w, LoanBid bid, Player p, LoanClass cls, LoanTerms t)
            => (cls == LoanClass.Starter || cls == LoanClass.Rotation) && t != null && !t.Recall
               ? Math.Max(0, U(GameConfig.Current.LoanRecallPremium, MoraleModel.Salt(Seed(w, p, bid.BuyerClubId), ItRecallPrem), 25)) / 100.0 : 0;

        /// <summary>"Kiralık mı" kurasının ret olasılığı (%): sınıfın aralığından; teklifin değeri istenen paketi (geri çağırma hakkı yoksa primiyle — premium) aştıkça düşer.</summary>
        public static double RefusalPct(World w, LoanBid bid, Player p, LoanClass cls, long value, double premium = 0)
        {
            var c = GameConfig.Current; long seed = Seed(w, p, bid.BuyerClubId);
            double[] range = cls == LoanClass.Starter ? c.LoanRefuseStarter : cls == LoanClass.Rotation ? c.LoanRefuseRotation : cls == LoanClass.Reserve ? c.LoanRefuseReserve : cls == LoanClass.Youth ? c.LoanRefuseYouth : null;
            if (range == null) return 100;
            double pct = U(range, MoraleModel.Salt(seed, ItRefuse), 50);
            if (bid.OpenAsk > 0 && c.LoanOverpayStep > 0)
            {
                double over = (double)value / (bid.OpenAsk * (1 + premium)) - 1.0;
                if (over > 0) pct -= over / c.LoanOverpayStep * U(c.LoanOverpayDrop, MoraleModel.Salt(seed, ItOver), 15);
            }
            return Math.Max(0, Math.Min(100, pct));
        }

        /// <summary>Veren yapay zekâ kulübünün yanıtı: bid.Offer değerlendirilir; pazarlık durumu (Class, Ask, Final, Counter, Response) güncellenir. Counter dönerse bid.Counter karşı tekliftir.</summary>
        public static BidReply Decide(World w, LoanBid bid)
        {
            var c = GameConfig.Current;
            var p = w.GetPlayer(bid.PlayerId); var seller = w.GetClub(bid.SellerClubId); var buyer = w.GetClub(bid.BuyerClubId);
            long seed = Seed(w, p, bid.BuyerClubId);
            string sur = Negotiator.Surname(p.Name), who = seller.Name;
            if (bid.Class < 0) Setup(w, bid, seller, p);
            var cls = (LoanClass)bid.Class; var t = bid.Offer;
            if (cls == LoanClass.Key) { bid.Response = $"{who} will not let {sur} leave on loan — he is a key part of their first team."; return BidReply.Reject; }
            double fit = p.Ovr - (buyer?.Best11(w) ?? p.Ovr);
            long v = Value(t, p);
            double prem = RecallPremium(w, bid, p, cls, t);   // ilk 11 / rotasyonda geri çağırma hakkı vermeyen teklif daha pahalıdır

            // 1) kiralık mı (kulüp bu alıcıyla görüşmeye girdiyse sorulmaz)
            if (!bid.Talked)
            {
                double refuse = RefusalPct(w, bid, p, cls, v, prem);
                if (MoraleModel.Unit(MoraleModel.Salt(seed, ItRefuse, 99)) * 100.0 < refuse)
                {
                    bid.Response = cls == LoanClass.Starter || cls == LoanClass.Rotation
                        ? $"{who} are reluctant to let {sur} leave on loan because of his first-team commitments. A better offer might change their mind."
                        : $"{who} are not looking to loan {sur} out at the moment.";
                    return BidReply.Reject;
                }
            }
            else if (bid.Round > 1)
            {
                double drop = U(c.LoanAskDrop, MoraleModel.Salt(seed, bid.Round, ItDrop), 8) / 100.0;   // yeni turda kulüp biraz yumuşar (tabanın altına inmez)
                bid.Ask = Math.Max(bid.AskFloor, (long)Math.Round(bid.Ask * (1 - drop)));
            }
            bid.Talked = true;

            // 2) şartlar
            bool sameComp = Meets(w, seller, buyer);
            bool needPlay = cls == LoanClass.Youth && (t.PlayingTime == LoanPlayingTime.None || t.PlayingTime == LoanPlayingTime.ImpactSub);
            bool needOwn = sameComp && t.AgainstOwnTeam;
            bool wageLow = t.PlayingWagePct < bid.WageFloor || t.UnusedWagePct < bid.WageFloor;
            bool termsOk = !(needPlay || needOwn || wageLow);
            long ask = (long)Math.Round(bid.Ask * (1 + prem));   // bugünkü istek (geri çağırma hakkı yoksa primiyle)
            double near = U(c.LoanNearAccept, MoraleModel.Salt(seed, bid.Round, ItNear), 0.95);
            if (termsOk && v >= ask * near) { bid.Response = $"{who} accept your loan offer for {sur}."; return BidReply.Accept; }
            double insult = U(c.LoanInsult, MoraleModel.Salt(seed, bid.Round, ItInsult), 0.3);
            if (bid.Round > 1 && v < ask * insult) { bid.Response = $"{who} dismiss your loan offer for {sur} as far too low."; return BidReply.Reject; }   // ilk teklifte kulüp istediğini söyler (karşı teklif); sonraki turda hâlâ çok düşükse görüşmeyi keser
            if (bid.Final) { bid.Response = $"{who} had made their final offer for {sur} — the talks are over."; return BidReply.Reject; }

            // 3) karşı teklif
            var ct = BuildCounter(w, bid, p, t, cls, fit, sameComp, ask);
            bid.Final = bid.Round >= bid.MaxRounds;
            bid.Counter = ct;
            bid.AddStep(w.Calendar.Today, bid.SellerClubId, ct, bid.Final);   // teklif geçmişi: verenin karşı teklifi
            bid.Response = bid.Final ? $"{who} make their final offer for {sur}: {Describe(ct)}. Take it or leave it." : $"{who} want different terms for {sur}: {Describe(ct)}.";
            return BidReply.Counter;
        }

        /// <summary>Karşı teklif: alıcının şartlarından başlar — maaş payını tabana çıkarır, zorunlu sözleri ve seçenekleri ekler, oynadığı ayın paketini isteğe (ask: geri çağırma hakkı yoksa primli istek)
        /// tamamlar; gençte oynamadığı ayın paketi isteğin LoanUnusedMarkup katıdır (kulüp oynamasını ister), ötekilerde isteğin kendisi. Alıcının geri çağırma seçimini korur (hak pazarlığa açıktır).
        /// Alıcının verdiği ücreti düşürmez.</summary>
        private static LoanTerms BuildCounter(World w, LoanBid bid, Player p, LoanTerms offer, LoanClass cls, double fit, bool sameComp, long ask)
        {
            var c = GameConfig.Current; long seed = Seed(w, p, bid.BuyerClubId);
            var ct = offer.Clone();
            ct.PlayingWagePct = Math.Max(ct.PlayingWagePct, bid.WageFloor); ct.UnusedWagePct = Math.Max(ct.UnusedWagePct, bid.WageFloor);
            if (cls == LoanClass.Youth && (ct.PlayingTime == LoanPlayingTime.None || ct.PlayingTime == LoanPlayingTime.ImpactSub)) ct.PlayingTime = fit >= 0 ? LoanPlayingTime.RegularStarter : LoanPlayingTime.SquadPlayer;
            if (sameComp) ct.AgainstOwnTeam = false;
            long monthly = p.Wage / 12;
            ct.PlayingFee = Math.Max(offer.PlayingFee, RoundUp(Math.Max(0, ask - monthly * ct.PlayingWagePct / 100)));
            long unusedTarget = cls == LoanClass.Youth ? (long)Math.Round(ask * U(c.LoanUnusedMarkup, MoraleModel.Salt(seed, ItMarkup), 1.4)) : ask;
            ct.UnusedFee = Math.Max(offer.UnusedFee, RoundUp(Math.Max(0, unusedTarget - monthly * ct.UnusedWagePct / 100)));
            return ct;
        }

        // =====================================================================
        // Alan yapay zekâ kulübü
        // =====================================================================
        /// <summary>Kiralık isteği gelebilecek oyuncu mu (insan kulübünün oyuncusu): genç — U21MaxAge yaş ve altı, ilk 11'de olmayan; normal — A takımında ilk 11'in dışında, 21 üstü.
        /// Kiralık listesindeki oyuncu sırasına bakılmadan istenir. rank: A takımındaki OVR sırası (0 = U21 kadrosu).</summary>
        public static bool Wanted(Player p, int rank, out bool youth)
        {
            youth = p.Age <= GameConfig.Current.U21MaxAge;
            if (p.LoanListed) return true;
            if (rank == 0) return youth;
            return rank > 11;
        }

        /// <summary>Kulübün gençlerinin yetenek sırası (oyuncu kimlikleri): potansiyeli en yüksek olan başta; eşitlikte OVR'si yüksek olan.</summary>
        public static List<int> TalentOrder(IEnumerable<Player> youngsters) => youngsters.OrderByDescending(p => p.Potential ?? p.Ovr).ThenByDescending(p => p.Ovr).ThenBy(p => p.Id).Select(p => p.Id).ToList();

        /// <summary>Gençte yetenek payı: sıranın başındaki (paRank 0) 1; her sıra olasılığı LoanTalentDecay ile çarpar (çarpan oyuncuya göre sezonluk kura) — sıra kulübün kendi gençleri arasındadır,
        /// potansiyelin mutlak düzeyi önemli değildir. Sırada olmayan oyuncuda (paRank &lt; 0) 0.</summary>
        public static double TalentWeight(World w, Player p, int paRank)
            => paRank < 0 ? 0.0 : paRank == 0 ? 1.0 : DMath.Pow(Math.Max(0, Math.Min(1, U(GameConfig.Current.LoanTalentDecay, MoraleModel.Salt(Seed(w, p), ItTalent), 0.75))), paRank);

        /// <summary>Bugün bu oyuncuya kiralık ilgisi doğar mı. Takvim transferle aynı: oyuncuların SaleApproachYearRoundPct yüzdesi yıl boyu dener (pencere dönemi dışında × LoanApproachYearRoundK),
        /// kalanı yalnız transfer penceresi açıkken ve açılışından önceki SaleApproachLeadDays günde. Gençte yetenek payı (TalentWeight; paRank: kulübün gençleri arasındaki potansiyel sırası, 0 = en yüksek).
        /// Kiralık listesindeki oyuncunun olasılığı, yaşına ve sırasına bakılmadan, en az normal oyuncu olasılığının LoanListedBoost katıdır (sıradaki olasılığı daha yüksekse o geçerlidir).</summary>
        public static bool ApproachRoll(World w, Player p, bool youth, int paRank)
        {
            var c = GameConfig.Current; long seed = MoraleModel.Salt(Seed(w, p), 0xA991); var today = w.Calendar.Today;
            bool yearRound = MoraleModel.Unit(MoraleModel.Salt(seed, ItType)) * 100.0 < c.SaleApproachYearRoundPct;
            var tw = w.Calendar.TransferWindow(today);
            int lead = MoraleModel.Pick(c.SaleApproachLeadDays, MoraleModel.Salt(seed, ItLead));
            bool active = tw.open || tw.opens.HasValue && (tw.opens.Value.Date - today.Date).TotalDays <= lead;
            if (!active && !yearRound) return false;
            double pct = At(c.LoanApproachDailyPct, youth ? 0 : 1, youth ? 2.0 : 0.18);
            if (youth) pct *= TalentWeight(w, p, paRank);
            if (p.LoanListed) pct = Math.Max(pct, At(c.LoanApproachDailyPct, 1, 0.18) * c.LoanListedBoost);   // kiralık listesi: yaşına ve sırasına bakılmadan en az normal oyuncu olasılığının LoanListedBoost katı
            if (!active) pct *= c.LoanApproachYearRoundK;
            return MoraleModel.Unit(MoraleModel.Salt(seed, ItRoll, w.Calendar.DayIndex)) * 100.0 < pct;
        }

        /// <summary>Oyuncuyu kiralayabilecek kulüpler, sezonluk sabit sırayla: oynatacak (uyum LoanFitLow … LoanFitHigh) ve veren kulüpten zayıf (Best11'i en az LoanLowerGap düşük).</summary>
        public static List<(Club club, double fit)> Borrowers(World w, Player p, double sellerBest, Dictionary<int, (double best, long value)> stats)
        {
            var c = GameConfig.Current; long seed = Seed(w, p);
            var list = new List<(Club club, double fit, double h)>();
            foreach (var b in w.Clubs)
            {
                if (b.IsHuman || !stats.TryGetValue(b.Id, out var st) || st.best <= 0) continue;
                double fit = p.Ovr - st.best;
                if (fit < c.LoanFitLow || fit > c.LoanFitHigh || st.best > sellerBest - c.LoanLowerGap) continue;
                list.Add((b, fit, MoraleModel.Unit(MoraleModel.Salt(seed, ItOrder, b.Id))));
            }
            return list.OrderBy(x => x.h).ThenBy(x => x.club.Id).Select(x => (x.club, x.fit)).ToList();
        }

        /// <summary>İlgiden teklife geçen süre (gün; SaleInterestLeadDays — transferle aynı).</summary>
        public static int InterestLead(World w, Player p, Club buyer) => Math.Max(0, MoraleModel.Pick(GameConfig.Current.SaleInterestLeadDays, MoraleModel.Salt(Seed(w, p, buyer.Id), ItInterest, w.Calendar.DayIndex)));
        /// <summary>Karşı teklife yanıt süresi (gün; SaleReplyDays — transferle aynı).</summary>
        public static int BuyerReplyDelay(World w, LoanBid bid, Player p) => Math.Max(1, MoraleModel.Pick(GameConfig.Current.SaleReplyDays, MoraleModel.Salt(Seed(w, p, bid.BuyerClubId), ItDelay, bid.Id, bid.Round)));

        /// <summary>Alan kulübün verebileceği en yüksek oynatma sözü (uyuma göre): uyum ≥ 2 × LoanStarterFit → Important Player, ≥ 0 → Regular Starter, altı → Squad Player.</summary>
        public static LoanPlayingTime MaxPromise(double fit) => fit >= 2 * GameConfig.Current.LoanStarterFit ? LoanPlayingTime.ImportantPlayer : fit >= 0 ? LoanPlayingTime.RegularStarter : LoanPlayingTime.SquadPlayer;

        /// <summary>Alan yapay zekâ kulübünün açılış teklifi; teklifin gizli tavanı ve yükseltme hakkı da yazılır. Aylık ücret LoanOfferNoFeePct olasılıkla açılışta önerilmez (0 — pazarlık payı;
        /// tavan ücretli paketten hesaplanır).</summary>
        public static LoanTerms BuildOffer(World w, LoanBid bid, Player p, Club buyer, Club seller, double fit)
        {
            var c = GameConfig.Current; long seed = MoraleModel.Salt(Seed(w, p, buyer.Id), bid.Id);
            var t = new LoanTerms();
            long fee = RoundFee((long)Math.Round(p.Value * U(c.LoanOfferFeePct, MoraleModel.Salt(seed, ItOfferFee), 0.2) / 100.0));
            int wagePct = Round10(U(c.LoanOfferWagePct, MoraleModel.Salt(seed, ItOfferWage), 80));
            long top = 0; foreach (var q in w.PlayersOf(buyer)) if (q.Wage > top) top = q.Wage;   // kulübün maaş gücü: en yüksek maaşını aşan payı ödemez
            if (p.Wage > 0 && top > 0 && p.Wage * wagePct / 100 > top) wagePct = Math.Max(10, Floor10(100.0 * top / p.Wage));
            t.PlayingFee = t.UnusedFee = fee; t.PlayingWagePct = t.UnusedWagePct = wagePct;
            t.Duration = LoanDuration.EndOfSeason;
            t.PlayingTime = fit >= c.LoanStarterFit ? LoanPlayingTime.RegularStarter : LoanPlayingTime.SquadPlayer;
            t.CupMatches = true; t.AgainstOwnTeam = false; t.Recall = false; t.NoTermination = false; t.PreferredPosition = -1;
            bid.Ceiling = RoundUp((long)Math.Round(Math.Max(Cost(t, p), FeeStep(0)) * U(c.LoanCeilingMult, MoraleModel.Salt(seed, ItCeil), 1.6)));
            bid.MaxRounds = Math.Max(0, MoraleModel.Pick(c.LoanRounds, MoraleModel.Salt(seed, ItBuyRounds)));
            // Aylık ücret her teklifte önerilmez (kura: LoanOfferNoFeePct): açılışta ücret 0 yazılır — pazarlık payı. Gizli tavan yukarıda ÜCRETLİ paketten hesaplandı, yani veren menajer
            // karşı teklifte ücret isterse kulüp tavanına kadar yükseltir; istemezse ücretsiz gider.
            if (MoraleModel.Unit(MoraleModel.Salt(seed, ItNoFee)) * 100.0 < c.LoanOfferNoFeePct) t.PlayingFee = t.UnusedFee = 0;
            return t;
        }

        /// <summary>Şartları hedef aylık maliyete indirir: verenin yapısını (maaş payları, sözler, seçenekler) korur; maaş payı tek başına hedefi aşıyorsa payı düşürür, ücretleri kalana sığdırır.
        /// Oynatma sözü kulübün verebileceğini (MaxPromise) aşıyorsa ona iner.</summary>
        public static LoanTerms FitTo(LoanTerms counter, Player p, long target, double fit)
        {
            var t = counter.Clone(); long monthly = Math.Max(1, p.Wage / 12);
            int maxPct = Floor10(100.0 * target / monthly);
            t.PlayingWagePct = Math.Min(t.PlayingWagePct, Math.Max(0, maxPct)); t.UnusedWagePct = Math.Min(t.UnusedWagePct, Math.Max(0, maxPct));
            t.PlayingFee = Math.Min(t.PlayingFee, RoundDown(Math.Max(0, target - monthly * t.PlayingWagePct / 100)));
            t.UnusedFee = Math.Min(t.UnusedFee, RoundDown(Math.Max(0, target - monthly * t.UnusedWagePct / 100)));
            var cap = MaxPromise(fit);
            if (t.PlayingTime != LoanPlayingTime.None && (int)t.PlayingTime < (int)cap) t.PlayingTime = cap;
            return t;
        }

        /// <summary>Alan yapay zekâ kulübünün karşı teklife yanıtı (bid.Counter verenin şartları). Raise: bid.Offer yükseltilmiş yeni teklif olur, tur artar, hakkı bittiyse Final.</summary>
        public static SaleReply Reply(World w, LoanBid bid)
        {
            var c = GameConfig.Current; var p = w.GetPlayer(bid.PlayerId); var buyer = w.GetClub(bid.BuyerClubId);
            long seed = MoraleModel.Salt(Seed(w, p, bid.BuyerClubId), bid.Id);
            var ct = bid.Counter; double fit = p.Ovr - (buyer?.Best11(w) ?? p.Ovr);
            bool promiseOk = ct.PlayingTime == LoanPlayingTime.None || (int)ct.PlayingTime >= (int)MaxPromise(fit);
            if (promiseOk && Cost(ct, p) <= bid.Ceiling) return SaleReply.Accept;
            if (bid.Final || bid.Round > bid.MaxRounds) return SaleReply.Withdraw;
            long mine = Cost(bid.Offer, p);
            long target = Math.Min(bid.Ceiling, mine + (long)Math.Round((bid.Ceiling - mine) * U(c.LoanRaise, MoraleModel.Salt(seed, ItRaise, bid.Round), 55) / 100.0));
            var next = FitTo(ct, p, Math.Max(target, mine), fit);
            if (next.Same(bid.Offer) && !promiseOk) return SaleReply.Withdraw;   // yükseltecek yeri yok ve söz verilemez
            bid.Previous = bid.Offer; bid.Offer = next; bid.Round++;
            bid.Final = bid.Round > bid.MaxRounds;
            bid.AddStep(w.Calendar.Today, bid.BuyerClubId, next, bid.Final);   // teklif geçmişi: yükseltilmiş teklif
            return SaleReply.Raise;
        }

        /// <summary>Maçları oynanmayan kulüpte ay "oynadı" mı: kiralık başına sabit olasılık (uyuma göre aralıktan), her ay kura. apps: o ay çıktığı maç (yalnız gösterim).</summary>
        public static bool SimPlayed(World w, PlayerLoan loan, Player p, DateTime monthEnd, out int apps)
        {
            var c = GameConfig.Current; var buyer = w.GetClub(loan.ToClubId);
            long seed = MoraleModel.Salt(w.Settings.Seed, 0x51A7, loan.Id, p.Id);
            double fit = p.Ovr - (buyer?.Best11(w) ?? p.Ovr);
            double[] r = fit >= c.LoanStarterFit ? c.LoanSimPlayHigh : fit >= 0 ? c.LoanSimPlayMid : c.LoanSimPlayLow;
            double pct = U(r, MoraleModel.Salt(seed, ItSim), 75);
            long month = monthEnd.Year * 12L + monthEnd.Month;
            bool played = MoraleModel.Unit(MoraleModel.Salt(seed, ItSimRoll, month)) * 100.0 < pct;
            apps = played ? Math.Max(1, MoraleModel.Pick(c.LoanSimApps, MoraleModel.Salt(seed, ItSimApps, month))) : 0;
            return played;
        }

        /// <summary>Söz üst üste tutulmayınca veren yapay zekâ kulübü oyuncuyu geri çağırır mı (LoanRecallPct; kiralık ve ay başına kura).</summary>
        public static bool RecallRoll(World w, PlayerLoan loan, DateTime monthEnd)
        {
            long seed = MoraleModel.Salt(w.Settings.Seed, 0x51A8, loan.Id, monthEnd.Year * 12L + monthEnd.Month);
            return MoraleModel.Unit(MoraleModel.Salt(seed, ItRecall, 99)) * 100.0 < U(GameConfig.Current.LoanRecallPct, MoraleModel.Salt(seed, ItRecall), 65);
        }

        // =====================================================================
        // Metin ve doğrulama
        // =====================================================================
        public static string DurationLabel(LoanDuration d) => d == LoanDuration.UntilJanuary ? "Until January" : "End Of Season";

        /// <summary>Şartların tek satırlık özeti (mesaj ve yanıt metinleri).</summary>
        public static string Describe(LoanTerms t)
        {
            if (t == null) return "-";
            var parts = new List<string>();
            parts.Add(t.PlayingFee == t.UnusedFee ? (t.PlayingFee > 0 ? $"{Money.Format(t.PlayingFee)} a month" : "no monthly fee") : $"{Money.Format(t.PlayingFee)} a month ({Money.Format(t.UnusedFee)} when unused)");
            parts.Add(t.PlayingWagePct == t.UnusedWagePct ? $"{t.PlayingWagePct}% of his wages" : $"{t.PlayingWagePct}% of his wages ({t.UnusedWagePct}% when unused)");
            parts.Add(t.Duration == LoanDuration.UntilJanuary ? "until January" : "until the end of the season");
            if (t.PlayingTime != LoanPlayingTime.None) parts.Add(PlayingTimeLabel(t.PlayingTime).ToLowerInvariant());
            if (t.PreferredPosition >= 0) parts.Add("plays as " + PositionFormat.Fm((Position)t.PreferredPosition, Array.Empty<Position>()));
            if (!t.CupMatches) parts.Add("no cup matches");
            if (t.AgainstOwnTeam) parts.Add("can face his own club");
            if (t.Recall) parts.Add("can be recalled");
            if (t.NoTermination) parts.Add("cannot be terminated");
            return string.Join(", ", parts);
        }

        /// <summary>Şartları geçerli kılar (yuvarlar); hata varsa İngilizce mesaj, yoksa null. Ücret 0 … aylık üst sınır (oyuncunun yıllık maaşının iki katı, en az €1M), maaş payı 0–100 (%10'luk adım).</summary>
        public static string Normalize(LoanTerms t, Player p)
        {
            if (t == null) return "No terms.";
            long cap = Math.Max(1_000_000, (p?.Wage ?? 0) * 2);
            if (t.PlayingFee < 0 || t.UnusedFee < 0) return "The monthly fee cannot be negative.";
            if (t.PlayingFee > cap || t.UnusedFee > cap) return $"The monthly fee cannot exceed {Money.Format(cap)}.";
            t.PlayingFee = RoundFee(t.PlayingFee); t.UnusedFee = RoundFee(t.UnusedFee);
            if (t.PlayingWagePct < 0 || t.PlayingWagePct > 100 || t.UnusedWagePct < 0 || t.UnusedWagePct > 100) return "The wage percentage must be between 0 and 100.";
            t.PlayingWagePct = Round10(t.PlayingWagePct); t.UnusedWagePct = Round10(t.UnusedWagePct);
            if (!Enum.IsDefined(typeof(LoanPlayingTime), t.PlayingTime)) t.PlayingTime = LoanPlayingTime.None;
            if (!Enum.IsDefined(typeof(LoanDuration), t.Duration)) t.Duration = LoanDuration.EndOfSeason;
            if (t.PreferredPosition >= 0 && (p == null || !Enum.IsDefined(typeof(Position), t.PreferredPosition) || ((Position)t.PreferredPosition != p.Position && !p.AltPositions.Contains((Position)t.PreferredPosition)))) t.PreferredPosition = -1;
            if (t.PreferredPosition < -1) t.PreferredPosition = -1;
            return null;
        }
    }
}
