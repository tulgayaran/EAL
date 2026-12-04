using System;
using System.Collections.Generic;
using System.Linq;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Oyuncu bilgisi (FM'deki scouting bilgisi gibi). Her oyuncunun HERKESE AYNI görünen bir tanınırlık derecesi vardır:
    ///   - oyuncuların %KnowPublicPct'i TAM (derece 1: her şey kesin; isteğe bağlı bant A yıldızları da, KnowPublicBandA);
    ///   - kalanlar full ile partial ARASINDA: paylar %KnowGoodPct good / %KnowFairPct fair / kalan none; belirsizlik çarpanı
    ///     f ∈ [KnowMinFactor, 1] bandın içinde doğrusal, oyuncu + seed ile deterministik (f küçük → dar aralık). Aynı oyuncu herkese aynı görünür.
    /// CA aralığının genişliği (CaWidth): good KnowCaWidthLv1 → Lv5, fair + KnowCaWidthStep, none + 2 × adım — adım 0'dır (karar): her derecede aynı, seviye 3'te 1★; PA payı = f × azami pay. Nitelikler 4 genişlik sınıfında (1 = KESİN, 2 = dar %30, 3 = orta %65, 4 = azami): oyuncunun temel sınıfı
    /// good → 2, fair → 3, none → 4; her nitelik ondan −2…+2 sapar (%10/15/50/15/10; sınır dışı pay sınır sınıfa eklenir) — good oyuncuda niteliklerin %25'i kesin. Azami genişlik: DRAFT boyunca herkese aynı (sabit seviye KnowDraftLevel = 3: CA 1★ — her derecede —, PA +½★,
    /// nitelik 4 basamak); oyun başlayınca kulübün <see cref="Club.ScoutLevel"/> seviyesine göre (1–5): CA aralığı seviye 2'nin altında ½★ geniş, 4'ün üstünde ½★ dar; PA +1★ → 0, nitelik 5 → 3.
    /// Kulüp bilgisi: kendi kadrosu + Club.KnownPlayerIds (imzalananlar, ileride scout raporları) tam. Aralık içindeki gerçek konum
    /// oyuncu + seed ile deterministik (herkese aynı; yeniden bakınca değişmez). Tam tanımadan almak menajerin riskidir; imza açar.
    /// SEZON (karar, 2026-09-20): draft kapanınca kulübün scout listesi (Club.ScoutedPlayerIds = draft'ta sunulan 250) sabitlenir; listedekiler draft'taki
    /// derecesiyle görünür (good good kalır; genişlikler kulübün scout seviyesine göre daralır), listede OLMAYAN herkes — bant A dahil, kulüp sayfası ya da
    /// arama fark etmez — NONE ve **scout bütçesinden bağımsız** sabit (draft) genişlikte (KnowDraftLevel; kamu payı sezon içinde geçmez).
    /// Scout'lar zamanla listeyi genişletir (scout raporu sistemi sonra) — bütçe farkı orada (hız/sayı), aralıkta değil.
    /// </summary>
    public static class Knowledge
    {
        /// <summary>INFO eşikleri: çarpan &lt; GoodMax → good, &lt; FairMax → fair, üstü none.</summary>
        public const double GoodMax = 0.45, FairMax = 0.75;

        /// <summary>Oyuncunun kamu belirsizlik çarpanı: 0 = herkese tam; yoksa paylara göre (KnowPublicPct full / KnowGoodPct good / KnowFairPct fair / kalan none)
        /// bandın içinde doğrusal: good [KnowMinFactor, GoodMax), fair [GoodMax, FairMax), none [FairMax, 1]. Oyuncu + seed ile deterministik, herkese aynı.</summary>
        public static double PublicFactor(World world, Player p)
        {
            if (p == null) return 0;
            var c = GameConfig.Current;
            int seed = world?.Settings?.Seed ?? 0;
            double u = (Hash(p.Id, seed, 7) % 10000) / 10000.0;           // [0,1)
            double min = Math.Max(0.05, Math.Min(GoodMax, c.KnowMinFactor));
            if (c.KnowPublicBandA && p.Ovr >= c.DraftBandA && world != null)
            {
                // BANT A (karar 2026-09-22): en ünlü KnowBandAFull (30, OVR sırasıyla) herkese tam; kalan yıldızlar deterministik karışık sırayla
                // KnowBandAGood good / KnowBandAFair fair / gerisi none (~65 yıldızda 30 / 15 / 10 / 10). Eskiden bandın tamamı (65–71 oyuncu) tamdı — çok fazlaydı.
                var (rank, slot) = BandAPlace(world, p);
                if (rank < c.KnowBandAFull) return 0;
                if (slot < c.KnowBandAGood) return min + (GoodMax - min) * u;
                if (slot < c.KnowBandAGood + c.KnowBandAFair) return GoodMax + (FairMax - GoodMax) * u;
                return Math.Min(1, FairMax + (1 - FairMax) * u);
            }
            double full = Pct(c.KnowPublicPct), good = Pct(c.KnowGoodPct), fair = Pct(c.KnowFairPct);
            if (u < full) return 0;
            if (u < full + good) return min + (GoodMax - min) * (u - full) / Math.Max(1e-9, good);
            if (u < full + good + fair) return GoodMax + (FairMax - GoodMax) * (u - full - good) / Math.Max(1e-9, fair);
            double none = Math.Max(1e-9, 1 - full - good - fair);
            return Math.Min(1, FairMax + (1 - FairMax) * (u - full - good - fair) / none);
        }
        private static double Pct(double v) => Math.Max(0, Math.Min(100, v)) / 100.0;

        // Bant A sıralaması (önbellek): rank = OVR ↓, değer ↓, id sırası; slot = tam olmayanların seed'e göre karışık sırası (kotalar için).
        // Sıra dünyanın bütün oyuncularının OVR'ına bakar (66 bin oyuncuda bir tarama pahalıdır): yalnız girdileri değişince yeniden kurulur — dünyanın oyuncu listesi (üye girip çıkınca
        // World.Players yeni liste nesnesidir), oyuncu sürümü (Attributes.Version: nitelik, ana mevki, kişisel düzeltme ya da değer yazılınca artar), ayar nesnesi, eşik ve tam sayısı, seed.
        // Girdiler aynıyken sonuç doğrudan hesapla aynıdır; önbellek tek nesnedir ve tek atamayla değişir (arayüz ile gün sonu iş parçacığı aynı anda sorabilir).
        private sealed class BandACache
        {
            public object Players; public GameConfig Config; public int Seed, Threshold, Full, Version;
            public Dictionary<int, (int rank, int slot)> Map;
        }
        private static BandACache _bandACache;
        private static (int rank, int slot) BandAPlace(World world, Player p)
        {
            var c = GameConfig.Current; int seed = world.Settings?.Seed ?? 0;
            var players = world.Players;
            int version = Attributes.Version;   // taramadan önce okunur: tarama sürerken yazılan nitelik sürümü ilerletir, sıradaki soru yeniden kurar
            var k = _bandACache;
            if (k == null || !ReferenceEquals(k.Players, players) || !ReferenceEquals(k.Config, c) || k.Seed != seed || k.Threshold != c.DraftBandA || k.Full != c.KnowBandAFull || k.Version != version)
            {
                var ordered = players.Where(x => x.Ovr >= c.DraftBandA).OrderByDescending(x => x.Ovr).ThenByDescending(x => x.Value).ThenBy(x => x.Id).ToList();
                var map = new Dictionary<int, (int, int)>();
                for (int i = 0; i < ordered.Count; i++) map[ordered[i].Id] = (i, int.MaxValue);
                var rest = ordered.Skip(c.KnowBandAFull).OrderBy(x => Hash(x.Id, seed, 13)).ThenBy(x => x.Id).ToList();
                for (int i = 0; i < rest.Count; i++) map[rest[i].Id] = (map[rest[i].Id].Item1, i);
                k = new BandACache { Players = players, Config = c, Seed = seed, Threshold = c.DraftBandA, Full = c.KnowBandAFull, Version = version, Map = map };
                _bandACache = k;
            }
            return k.Map.TryGetValue(p.Id, out var v) ? v : (int.MaxValue, int.MaxValue);
        }

        /// <summary>Herkesin tam tanıdığı oyuncu (bant A ya da kamu payı).</summary>
        public static bool IsPublic(World world, Player p) => PublicFactor(world, p) <= 0;

        /// <summary>Kamu bilgi etiketi (herkese aynı; draft boyunca görünen derece, günlük için): full / good / fair / none.</summary>
        public static string PublicLabel(World world, Player p) => LabelOf(PublicFactor(world, p));
        /// <summary>Çarpan → etiket.</summary>
        public static string LabelOf(double f) => f <= 0 ? "full" : f < GoodMax ? "good" : f < FairMax ? "fair" : "none";
        /// <summary>Etiket sırası (full, scouted, good, fair, none) — günlük tabloları ve filtreler için.</summary>
        public static readonly string[] Labels = { "full", "scouted", "good", "fair", "none" };

        // ---- Scout tahmini: tam rapor sonrası tek değer, ama scout seviyesine göre sapmalı ----

        /// <summary>Scout tahminiyle mi görünüyor: tam raporla tanınan (KnownPlayerIds) ama kendi kulübünden olmayan ve kamuca tam bilinmeyen oyuncu (sezonda, insan kulübü).
        /// Değerler tek sayıdır, gerçek değerden EstimateDev kadar sapabilir; oyuncu imzalanınca gerçek değerler açılır.</summary>
        public static bool IsScouted(World world, Club viewer, Player p)
        {
            if (viewer == null || p == null || !viewer.IsHuman || DraftPhase(world)) return false;
            if (p.ClubId.HasValue && p.ClubId.Value == viewer.Id) return false;
            if (!viewer.KnownPlayerIds.Contains(p.Id)) return false;
            return !(IsPublic(world, p) && viewer.ScoutedPlayerIds.Contains(p.Id));   // kamu tam bilgisi kesindir
        }

        /// <summary>Seviyeye göre (tam %, ±1 %) — tam sayı seviyeler arasında doğrusal.</summary>
        private static (double exact, double one) ScoutOdds(double level)
        {
            var c = GameConfig.Current;
            var ex = c.KnowScoutExactPct ?? new double[] { 25, 40, 60, 80, 100 }; var on = c.KnowScoutOnePct ?? new double[] { 50, 45, 35, 20, 0 };
            double t = Math.Max(0, Math.Min(4, level - 1)); int i0 = Math.Min(3, (int)Math.Floor(t)); double f = t - i0;
            double At(double[] arr, int i) => arr[Math.Min(arr.Length - 1, i)];
            return (At(ex, i0) + (At(ex, i0 + 1) - At(ex, i0)) * f, At(on, i0) + (At(on, i0 + 1) - At(on, i0)) * f);
        }

        /// <summary>Niteliğin scout sapması (−2…+2, ekran ölçeği): kulübün seviyesine göre olasılık; (kulüp, oyuncu, nitelik, seed) ile deterministik.</summary>
        public static int EstimateDev(World world, Club viewer, Player p, Attr a)
        {
            var (pe, p1) = ScoutOdds(viewer?.ScoutLevel ?? 3);
            int key = Seed(world) * 31 + (viewer?.Id ?? 0);
            double roll = (Hash(p.Id, key, 900 + (int)a) % 10000) / 100.0;
            int mag = roll < pe ? 0 : roll < pe + p1 ? 1 : 2;
            if (mag == 0) return 0;
            return ((Hash(p.Id, key, 1300 + (int)a) & 1) == 0 ? -1 : 1) * mag;
        }

        /// <summary>Scout tahmini (1–20): gerçek ekran değeri + sapma; değeri 0 olan (oyuncuda bulunmayan) nitelik 0 kalır.</summary>
        public static int EstimateAttr(World world, Club viewer, Player p, Attr a)
        {
            int v = p.Attributes.Fm(a);
            if (p.Attributes[a] <= 0) return v;
            return Math.Max(1, Math.Min(Attributes.FmMax, v + EstimateDev(world, viewer, p, a)));
        }

        /// <summary>Tahmini niteliklerden CA yıldızı: her nitelik iç ölçekte sapma × 5 kaydırılır, OVR yeniden hesaplanır (tahminler tutarlı: nitelikler ne diyorsa CA odur).</summary>
        public static double EstimateCaStars(World world, Club viewer, Player p)
        {
            var at = p.Attributes.Clone();
            foreach (Attr a in Enum.GetValues(typeof(Attr)))
            {
                if (at[a] <= 0) continue;
                int d = EstimateDev(world, viewer, p, a); if (d != 0) at.Add(a, d * 5);
            }
            int ovr = Attributes.Clamp(Rating.RatingCalculator.RawOvr(at, p.Position, p.IsGoalkeeper) + p.OvrAdjust + p.FormOvr);   // form yıldızı tahmine de girer (Player.CurrentStars ile aynı kural)
            return Rating.StarRating.FromOvr(ovr);
        }

        /// <summary>PA tahmini: (100 − tam%) olasılıkla ±½★ kaydırılmış potansiyel aralığı.</summary>
        public static (double low, double high) EstimatePaRange(World world, Club viewer, Player p)
        {
            var (lo, hi) = p.PotentialRange;
            var (pe, _) = ScoutOdds(viewer?.ScoutLevel ?? 3);
            int key = Seed(world) * 31 + (viewer?.Id ?? 0);
            double roll = (Hash(p.Id, key, 1700) % 10000) / 100.0;
            if (roll < pe) return (lo, hi);
            double d = (Hash(p.Id, key, 1701) & 1) == 0 ? -0.5 : 0.5;
            return (Math.Max(Rating.StarRating.Min, lo + d), Math.Min(5.0, hi + d));
        }

        /// <summary>Bu menajer için tam mı: kendi kadrosu (U21 dahil), imzaladığı / raporladığı (KnownPlayerIds) ya da kamuya tam — sezonda kamu payı yalnızca scout listesindekiler için geçer.</summary>
        public static bool IsKnown(World world, Club viewer, Player p)
        {
            if (viewer == null || p == null) return true;
            if (p.ClubId.HasValue && p.ClubId.Value == viewer.Id) return true;
            if (!DraftPhase(world) && viewer.KnownPlayerIds.Contains(p.Id)) return true;   // draft'ta kulüp bilgisi yok (imzalananlar zaten kadroda)
            return IsPublic(world, p) && (DraftPhase(world) ? DraftListed(world, viewer, p) : (!viewer.IsHuman || viewer.ScoutedPlayerIds.Contains(p.Id)));
        }

        /// <summary>Scout listesinde mi (sezonda bilgi derecesi buna bağlı; draft'ta liste = sunulan 250, herkes kamu derecesiyle görür).</summary>
        public static bool OnScoutList(World world, Club viewer, Player p) => viewer != null && p != null && viewer.ScoutedPlayerIds.Contains(p.Id);

        /// <summary>Etkin belirsizlik çarpanı bu menajer için: 0 = tam; draft'ta kamu çarpanı; sezonda scout listesindekiler kamu çarpanı, diğer herkes none bandı;
        /// scout raporu (Club.ScoutReports: 1 fair / 2 good) varsa çarpan o bandın üstüne çıkamaz (düzey = max(liste, rapor)).</summary>
        public static double Factor(World world, Club viewer, Player p)
        {
            if (IsKnown(world, viewer, p)) return 0;
            double f;
            // Draft'ta scout listesindeki oyuncu kamu derecesiyle, liste dışındaki (arayarak bulunan) oyuncu none bandında; sezonda scout listesindekiler kamu derecesiyle, ötekiler none
            bool listed = DraftPhase(world) ? DraftListed(world, viewer, p) : (viewer == null || !viewer.IsHuman || viewer.ScoutedPlayerIds.Contains(p.Id));
            f = listed ? PublicFactor(world, p) : VagueFactor(world, p);
            if (viewer != null && !DraftPhase(world) && viewer.ScoutReports.TryGetValue(p.Id, out int rep) && rep > 0) f = Math.Min(f, BandFactor(rep, p, world));
            if (viewer != null && !DraftPhase(world) && viewer.ScoutFactors.TryGetValue(p.Id, out double sf)) f = Math.Min(f, sf);   // bir haftalık görevlerin vardığı yer
            return f;
        }

        /// <summary>Rapor düzeyi → bandın içinde deterministik çarpan: 1 fair [GoodMax, FairMax), 2 good [KnowMinFactor, GoodMax); 3+ → 0 (tam).</summary>
        public static double BandFactor(int level, Player p, World world)
        {
            if (level >= 3) return 0;
            double u = (Hash(p.Id, Seed(world), 11) % 10000) / 10000.0;
            double min = Math.Max(0.05, Math.Min(GoodMax, GameConfig.Current.KnowMinFactor));
            return level == 2 ? min + (GoodMax - min) * u : GoodMax + (FairMax - GoodMax) * u;
        }

        private static double MinFactor() => Math.Max(0.05, Math.Min(GoodMax, GameConfig.Current.KnowMinFactor));

        /// <summary>Çarpan → kesirli kademe: 0 none bandının başı (çarpan 1) · 1 fair'in başı (FairMax) · 2 good'un başı (GoodMax) · 3 good'un sonu (KnowMinFactor); tam bilinen (çarpan 0) 3.
        /// Bir haftalık scout görevi oyuncuyu bu ölçekte ilerletir (GameSession.CompleteScoutAssignments; GameConfig.ScoutWeekGain).</summary>
        public static double LevelOf(double f)
        {
            if (f <= 0) return 3;
            if (f >= FairMax) return Math.Max(0, (1 - f) / (1 - FairMax));
            if (f >= GoodMax) return 1 + (FairMax - f) / (FairMax - GoodMax);
            return 2 + Math.Min(1, (GoodMax - f) / Math.Max(1e-9, GoodMax - MinFactor()));
        }

        /// <summary>Kesirli kademe → çarpan (LevelOf'un tersi). Kademe sınırına varan değer bandın içine düşer (1 → fair, 2 → good): sınırdaki çarpan bir üst bandındır.</summary>
        public static double FactorOf(double level)
        {
            if (level <= 0) return 1;
            double f = level < 1 ? 1 - level * (1 - FairMax) : level < 2 ? FairMax - (level - 1) * (FairMax - GoodMax) : Math.Max(MinFactor(), GoodMax - (level - 2) * (GoodMax - MinFactor()));
            if (level >= 2) f = Math.Min(f, GoodMax - 1e-9); else if (level >= 1) f = Math.Min(f, FairMax - 1e-9);
            return f;
        }

        /// <summary>Bilgi düzeyi sayı olarak: 0 none, 1 fair, 2 good, 3 full.</summary>
        public static int LevelIndex(World world, Club viewer, Player p)
        {
            double f = Factor(world, viewer, p);
            return f <= 0 ? 3 : f < GoodMax ? 2 : f < FairMax ? 1 : 0;
        }

        /// <summary>None bandında deterministik çarpan [FairMax, 1] (listede olmayan oyuncu; oyuncu + seed).</summary>
        public static double VagueFactor(World world, Player p)
        {
            double u = (Hash(p.Id, Seed(world), 9) % 10000) / 10000.0;
            return FairMax + (1 - FairMax) * u;
        }

        /// <summary>Tanınırlık derecesi 0–1 (1 = tam) — sıralama ve INFO sütunu için.</summary>
        public static double Degree(World world, Club viewer, Player p) => 1 - Factor(world, viewer, p);

        /// <summary>INFO etiketi: full / good / fair / none.</summary>
        public static string InfoLabel(World world, Club viewer, Player p)
        {
            if (IsScouted(world, viewer, p)) return "scouted";
            return LabelOf(Factor(world, viewer, p));
        }

        /// <summary>Draft sürüyor mu: o zaman azami genişlik herkes için sabit.</summary>
        public static bool DraftPhase(World world) => world?.Draft != null && world.Draft.Active;

        /// <summary>Etkin scout seviyesi (1–5): draft boyunca sabit KnowDraftLevel, sonra kulübün ScoutLevel'ı (AI / yok → 3).</summary>
        public static double Level(World world, Club viewer) => DraftPhase(world) ? GameConfig.Current.KnowDraftLevel : viewer?.ScoutLevel ?? 3;

        /// <summary>Oyuncuya göre seviye: scout listesinde OLMAYAN oyuncu sezonda da sabit draft seviyesinde görünür (bütçeden bağımsız — karar); listedekiler kulübün seviyesinde.</summary>
        public static double Level(World world, Club viewer, Player p)
        {
            if (!DraftPhase(world) && viewer != null && viewer.IsHuman && p != null && !viewer.ScoutedPlayerIds.Contains(p.Id) && !IsKnown(world, viewer, p))
                return GameConfig.Current.KnowDraftLevel;
            return Level(world, viewer);
        }

        private static double Lerp(double level, double a, double b) => a + (b - a) * Math.Max(0, Math.Min(1, (level - 1) / 4.0));
        private static double Half(double x) => Math.Round(x * 2) / 2.0;

        // ---- CA aralığının genişliği: dereceden (0 good · 1 fair · 2 none) — good'un genişliği seviyeye göre (KnowCaWidthLv1 → Lv5), her alt derece KnowCaWidthStep kadar geniş ----
        private static int Grade(double f) => f < GoodMax ? 0 : f < FairMax ? 1 : 2;
        private static double CaWidthAt(double level, int grade) => Math.Max(0.5, Half(Lerp(level, GameConfig.Current.KnowCaWidthLv1, GameConfig.Current.KnowCaWidthLv5))) + grade * Half(Math.Max(0, GameConfig.Current.KnowCaWidthStep));
        // ---- Azami genişlikler seviyeye göre (en belirsiz oyuncu için) ----
        private static double PaExtraAt(double level) => Math.Max(0, Half(Lerp(level, GameConfig.Current.KnowPaExtraLv1, GameConfig.Current.KnowPaExtraLv5)));
        private static int AttrWidthAt(double level) => Math.Max(1, (int)Math.Round(Lerp(level, GameConfig.Current.KnowAttrWidthLv1, GameConfig.Current.KnowAttrWidthLv5)));
        // ---- Ekran açıklamaları (kulübün seviyesi) ----
        /// <summary>Kulübün seviyesinde en geniş CA aralığı (none).</summary>
        public static double CaWidth(World world, Club viewer) => CaWidthAt(Level(world, viewer), 2);
        public static double PaExtra(World world, Club viewer) => PaExtraAt(Level(world, viewer));
        public static int AttrWidth(World world, Club viewer) => AttrWidthAt(Level(world, viewer));

        // ---- Oyuncuya özel genişlikler (oyuncunun seviyesinde): CA dereceden, PA payı ve nitelik çarpandan ----
        /// <summary>Oyuncunun CA aralığının genişliği (yıldız): derecesinden — good / fair / none; tam tanınan oyuncuda 0.</summary>
        public static double CaWidth(World world, Club viewer, Player p) { double f = Factor(world, viewer, p); return f <= 0 ? 0 : CaWidthAt(Level(world, viewer, p), Grade(f)); }
        public static double PaExtra(World world, Club viewer, Player p) => Math.Max(0, Half(PaExtraAt(Level(world, viewer, p)) * Factor(world, viewer, p)));
        /// <summary>Oyuncunun tipik nitelik genişliği (temel sınıfına göre; nitelik başına sapma için AttrWidth(…, a)).</summary>
        public static int AttrWidth(World world, Club viewer, Player p) { int k = AttrClass(world, viewer, p); return k <= 0 ? 0 : ClassWidth(Level(world, viewer, p), k); }

        /// <summary>CA yıldız aralığı: tam tanınıyorsa (ca, ca); değilse oyuncunun derecesine göre genişlik, gerçek değer içinde deterministik konumda (herkese aynı).</summary>
        public static (double low, double high) CaRange(World world, Club viewer, Player p)
        {
            if (IsScouted(world, viewer, p)) { double e = EstimateCaStars(world, viewer, p); return (e, e); }
            double ca = p.CurrentStars;
            if (IsKnown(world, viewer, p)) return (ca, ca);
            double w = CaWidth(world, viewer, p);
            int steps = (int)Math.Round(w * 2);                         // yarım yıldız adım sayısı
            int r = Hash(p.Id, Seed(world), 1) % (steps + 1);           // gerçek değerin aralık içindeki konumu
            double low = Math.Max(Rating.StarRating.Min, ca - 0.5 * r), high = Math.Min(5.0, low + w);
            if (high - low < w) low = Math.Max(Rating.StarRating.Min, high - w);
            return (low, high);
        }

        /// <summary>PA aralığı: tam tanınıyorsa oyuncunun kendi (belirsiz) aralığı; scout tahminiyse ±½ kaymış aralık; değilse derecesine göre daha geniş.
        /// Her yolda üç değişmez: PA aralığının alt sınırı gösterilen CA aralığının alt sınırından, üst sınırı CA'nın üst sınırından küçük olamaz (potansiyel mevcut yeteneğin altında görünmez);
        /// PA aralığı CA aralığından DAR olamaz (potansiyel, mevcut yetenekten iyi bilinmez — karar): dar kalan aralığın eksiği yarım yıldız adımlarıyla alt ve üst uca dağıtılır
        /// (oyuncu + seed ile deterministik, herkese aynı; alt uç CA aralığının alt ucunun altına, üst uç 5★'ın üstüne çıkmaz — sığmayan adım öteki uca geçer);
        /// 30+ yaşta PA = CA — aynı aralık (belirsiz CA'da da PA onunla birebir aynı görünür).</summary>
        public static (double low, double high) PaRange(World world, Club viewer, Player p)
        {
            var (caLo, caHi) = CaRange(world, viewer, p);
            if (p.Age >= Player.PaCertainAge) return (caLo, caHi);
            double lo, hi;
            if (IsScouted(world, viewer, p)) (lo, hi) = EstimatePaRange(world, viewer, p);
            else
            {
                (lo, hi) = p.PotentialRange;
                if (!IsKnown(world, viewer, p)) { double e = PaExtra(world, viewer, p); lo = Math.Max(Rating.StarRating.Min, lo - e); hi = Math.Min(5.0, hi + e); }
            }
            lo = Math.Max(lo, caLo); hi = Math.Max(Math.Max(hi, caHi), lo);
            int steps = (int)Math.Round(((caHi - caLo) - (hi - lo)) * 2);   // CA aralığından dar kalan yarım yıldız adımı
            if (steps > 0)
            {
                int maxDown = Math.Max(0, (int)Math.Round((lo - caLo) * 2)), maxUp = Math.Max(0, (int)Math.Round((5.0 - hi) * 2));
                int down = Math.Min(maxDown, Hash(p.Id, Seed(world), 3) % (steps + 1)), up = steps - down;
                if (up > maxUp) { up = maxUp; down = Math.Min(maxDown, steps - up); }
                lo -= 0.5 * down; hi += 0.5 * up;
            }
            return (lo, hi);
        }

        /// <summary>Nitelik genişlik sınıfı sayısı: 1 = KESİN (tam), 2 = dar, 3 = orta, 4 = azami genişlik.</summary>
        public const int AttrClasses = 4;
        /// <summary>Sınıfın genişliği, azami genişliğin payı olarak (sınıf 1 = 0 → kesin; draft'ta azami 4 → 0 / 1 / 3 / 4 basamak).</summary>
        private static readonly double[] ClassFrac = { 0.0, 0.3, 0.65, 1.0 };

        /// <summary>Oyuncunun temel nitelik sınıfı: good → 2, fair → 3, none → 4; 0 = tam tanınıyor.</summary>
        public static int AttrClass(World world, Club viewer, Player p)
        {
            double f = Factor(world, viewer, p);
            if (f <= 0) return 0;
            return f < GoodMax ? 2 : f < FairMax ? 3 : 4;
        }

        /// <summary>Nitelik başına sınıf: oyuncunun temel sınıfından −2…+2 sapma, dağılım KnowAttrSpread (% −2, −1, 0, +1, +2; örn. 10/15/50/15/10);
        /// 1–4 dışına düşen pay sınır sınıfa eklenir — good (2) oyuncuda %25 kesin / %50 dar / %15 orta / %10 geniş; fair (3): %10 kesin / %15 dar / %50 orta / %25 geniş;
        /// none (4): %10 dar / %15 orta / %75 geniş. Nitelik + oyuncu + seed ile deterministik, herkese aynı.</summary>
        public static int AttrClass(World world, Club viewer, Player p, Attr a)
        {
            int k = AttrClass(world, viewer, p);
            if (k <= 0) return 0;
            var sp = GameConfig.Current.KnowAttrSpread; if (sp == null || sp.Length == 0) return k;
            double total = 0; foreach (var v in sp) total += Math.Max(0, v);
            if (total <= 0) return k;
            double roll = (Hash(p.Id, Seed(world), 500 + (int)a) % 10000) / 10000.0 * total, acc = 0;
            int half = sp.Length / 2, off = sp.Length - 1 - half;               // 5 giriş → −2…+2
            for (int i = 0; i < sp.Length; i++) { acc += Math.Max(0, sp[i]); if (roll < acc) { off = i - half; break; } }
            return Math.Max(1, Math.Min(AttrClasses, k + off));
        }

        /// <summary>Sınıf → genişlik (basamak): sınıf 1 = 0 (kesin), diğerleri seviyenin azamisi × pay (en az 1).</summary>
        private static int ClassWidth(double level, int cls)
        {
            if (cls <= 1) return 0;
            return Math.Max(1, (int)Math.Round(AttrWidthAt(level) * ClassFrac[Math.Min(AttrClasses, cls) - 1]));
        }

        /// <summary>Nitelik başına genişlik; 0 = kesin (tam tanınan oyuncu ya da sınıf 1'e düşen nitelik).</summary>
        public static int AttrWidth(World world, Club viewer, Player p, Attr a)
        {
            int cls = AttrClass(world, viewer, p, a);
            return cls <= 0 ? 0 : ClassWidth(Level(world, viewer, p), cls);
        }

        /// <summary>Nitelik aralığı (1–20): tam tanınıyorsa (v, v); değilse nitelik başına genişlik (bkz. AttrWidth(…, a)), gerçek değer içinde deterministik konumda (herkese aynı).</summary>
        public static (int low, int high) AttrRange(World world, Club viewer, Player p, Attr a)
        {
            if (IsScouted(world, viewer, p)) { int e = EstimateAttr(world, viewer, p, a); return (e, e); }
            int v = p.Attributes.Fm(a);
            if (IsKnown(world, viewer, p)) return (v, v);
            int w = AttrWidth(world, viewer, p, a);
            if (w <= 0) return (v, v);
            int r = Hash(p.Id, Seed(world), 100 + (int)a) % (w + 1);
            int low = Math.Max(1, v - r), high = Math.Min(20, low + w);
            if (high - low < w) low = Math.Max(1, high - w);
            return (low, high);
        }

        // ---- Değer ve maaş görünümü (başkasının oyuncusu: değer aralık; draft kapandıktan sonra maaş gizli) ----

        /// <summary>VALUE aralık mı görünüyor (karar): insan menajere başka kulübün ve serbest oyuncunun değeri her zaman aralıktır. Tek değer: kendi oyuncularımız (A takımı + U21), DRAFT BOYUNCA
        /// scout listemizdekiler (<see cref="DraftListed"/> — o fiyattan imzalanır; liste dışından eklediğimiz oyuncunun değeri aralıktır) ve izleyicisiz / yapay zekâ.</summary>
        public static bool ValueIsRange(World world, Club viewer, Player p)
        {
            if (viewer == null || !viewer.IsHuman || p == null || p.Value <= 0) return false;
            if (p.ClubId.HasValue && p.ClubId.Value == viewer.Id) return false;
            return !(DraftPhase(world) && DraftListed(world, viewer, p));
        }

        /// <summary>DRAFT'TA SCOUT LİSTESİ (karar): oyuncu bu menajerin scout'larının sunduğu listede mi (DraftSeatState.Offered). İzleyici yoksa ya da yapay zekâysa true (kamu bilgisi).
        /// Draft boyunca bilgi ve fiyat buna bağlıdır: listedeki oyuncu kamu derecesiyle görünür (full / good / fair — listede none yoktur) ve değeri tek rakamdır; liste dışındaki —
        /// arayarak bulunan — oyuncu NONE görünür ve değeri aralıktır (listeye alınsa da; GameSession.DraftFee: bütçede ve açık artırmada aralığın alt sınırı).</summary>
        public static bool DraftListed(World world, Club viewer, Player p)
        {
            if (viewer == null || !viewer.IsHuman || p == null) return true;
            var d = world?.Draft; int s = viewer?.Seat ?? -1;
            var st = d != null && d.Seats != null && s >= 0 && s < d.Seats.Length ? d.Seats[s] : null;
            return st != null && st.Offered.Contains(p.Id);
        }

        /// <summary>VALUE (low, high): tek değerde low == high == p.Value. Aralıkta genişlik değerin %ValueRangeMinPct–%ValueRangeMaxPct'i, gerçek değerin aralıktaki yeri kenarlardan en az %ValueRangeEdgePct
        /// (ikisi de oyuncu + seed ile deterministik, herkese aynı; değer değişince aralık onunla ölçeklenir). Uçlar okunaklı adıma yuvarlanır — alt aşağı, üst yukarı (RangeStep): "€4M - €5.8M".</summary>
        public static (long low, long high) ValueRange(World world, Club viewer, Player p)
        {
            if (p == null) return (0, 0);
            if (!ValueIsRange(world, viewer, p)) return (p.Value, p.Value);
            return RangeOf(world, p);
        }

        /// <summary>Oyuncunun değer aralığı, kime göründüğüne bakılmadan (ValueRange'in aralık hesabı; herkese aynı). Draft'ta liste dışı oyuncunun bonservisi bunun alt sınırıdır (GameSession.DraftFee).</summary>
        public static (long low, long high) RangeOf(World world, Player p)
        {
            if (p == null) return (0, 0);
            var c = GameConfig.Current;
            double u1 = (Hash(p.Id, Seed(world), 211) % 10000) / 10000.0, u2 = (Hash(p.Id, Seed(world), 937) % 10000) / 10000.0;
            double wMin = Math.Max(0, c.ValueRangeMinPct), wMax = Math.Max(wMin, c.ValueRangeMaxPct);
            double width = (wMin + (wMax - wMin) * u1) / 100.0;
            double edge = Math.Max(0, Math.Min(50, c.ValueRangeEdgePct)) / 100.0;
            double pos = edge + (1 - 2 * edge) * u2;   // gerçek değerin aralıktaki yeri: 0 alt uç, 1 üst uç
            double v = p.Value;
            long lo = (long)Math.Floor(v * (1 - width * pos)), hi = (long)Math.Ceiling(v * (1 + width * (1 - pos)));
            long sLo = RangeStep(lo), sHi = RangeStep(hi);
            lo = Math.Max(sLo, lo / sLo * sLo); hi = (hi + sHi - 1) / sHi * sHi;
            if (hi <= lo) hi = lo + sHi;
            return (lo, hi);
        }

        /// <summary>Aralık uçlarının adımı: &lt; €1M → €10K, &lt; €10M → €0,1M, &lt; €50M → €0,5M, üstü €1M (yuvarlama aralığı en çok iki adım, ≈ değerin %20'si kadar genişletir).</summary>
        public static long RangeStep(long v) => v < 1_000_000 ? 10_000 : v < 10_000_000 ? 100_000 : v < 50_000_000 ? 500_000 : 1_000_000;

        /// <summary>Sıralama ve FILTER için değer: aralığın ortası (gerçek değer sızmasın); tek değerde değerin kendisi.</summary>
        public static long ValueEstimate(World world, Club viewer, Player p) { var (lo, hi) = ValueRange(world, viewer, p); return (lo + hi) / 2; }

        /// <summary>Maaş görünüyor mu: draft boyunca herkesinki (bütçe kuralı bonservis + ilk yıl maaşı), sonra yalnız kendi oyuncularımızınki — başkasının maaşı gizlidir, pazarlıkta öğrenilir.</summary>
        public static bool WageKnown(World world, Club viewer, Player p)
            => viewer == null || !viewer.IsHuman || p == null || DraftPhase(world) || (p.ClubId.HasValue && p.ClubId.Value == viewer.Id);

        private static int Seed(World world) => world?.Settings?.Seed ?? 0;

        private static int Hash(int a, int b, int c)
        {
            unchecked
            {
                uint h = 2166136261;
                h = (h ^ (uint)a) * 16777619; h = (h ^ (uint)b) * 16777619; h = (h ^ (uint)c) * 16777619;
                return (int)(h & 0x7fffffff);
            }
        }
    }
}
