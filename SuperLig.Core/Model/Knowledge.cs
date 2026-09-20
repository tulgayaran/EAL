using System;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Oyuncu bilgisi (FM'deki scouting bilgisi gibi). Her oyuncunun HERKESE AYNI görünen bir tanınırlık derecesi vardır:
    ///   - oyuncuların %KnowPublicPct'i TAM (derece 1: her şey kesin; isteğe bağlı bant A yıldızları da, KnowPublicBandA);
    ///   - kalanlar full ile partial ARASINDA: paylar %KnowGoodPct good / %KnowFairPct fair / kalan vague; belirsizlik çarpanı
    ///     f ∈ [KnowMinFactor, 1] bandın içinde doğrusal, oyuncu + seed ile deterministik (f küçük → dar aralık). Aynı oyuncu herkese aynı görünür.
    /// CA/PA aralığı = f × azami genişlik. Nitelikler 4 genişlik sınıfında (1 = KESİN, 2 = dar %30, 3 = orta %65, 4 = azami): oyuncunun temel sınıfı
    /// good → 2, fair → 3, vague → 4; her nitelik ondan −2…+2 sapar (%10/15/50/15/10; sınır dışı pay sınır sınıfa eklenir) — good oyuncuda niteliklerin %25'i kesin. Azami genişlik: DRAFT boyunca herkese aynı (sabit seviye KnowDraftLevel = 3: CA 1★, PA +½★,
    /// nitelik 4 basamak); oyun başlayınca kulübün <see cref="Club.ScoutLevel"/> seviyesine göre (1–5): CA 1,5★ → 0,5★, PA +1★ → 0, nitelik 6 → 2.
    /// Kulüp bilgisi: kendi kadrosu + Club.KnownPlayerIds (imzalananlar, ileride scout raporları) tam. Aralık içindeki gerçek konum
    /// oyuncu + seed ile deterministik (herkese aynı; yeniden bakınca değişmez). Tam tanımadan almak menajerin riskidir; imza açar.
    /// </summary>
    public static class Knowledge
    {
        /// <summary>INFO eşikleri: çarpan &lt; GoodMax → good, &lt; FairMax → fair, üstü vague.</summary>
        public const double GoodMax = 0.45, FairMax = 0.75;

        /// <summary>Oyuncunun kamu belirsizlik çarpanı: 0 = herkese tam; yoksa paylara göre (KnowPublicPct full / KnowGoodPct good / KnowFairPct fair / kalan vague)
        /// bandın içinde doğrusal: good [KnowMinFactor, GoodMax), fair [GoodMax, FairMax), vague [FairMax, 1]. Oyuncu + seed ile deterministik, herkese aynı.</summary>
        public static double PublicFactor(World world, Player p)
        {
            if (p == null) return 0;
            var c = GameConfig.Current;
            if (c.KnowPublicBandA && p.Ovr >= c.DraftBandA) return 0;
            int seed = world?.Settings?.Seed ?? 0;
            double u = (Hash(p.Id, seed, 7) % 10000) / 10000.0;           // [0,1)
            double full = Pct(c.KnowPublicPct), good = Pct(c.KnowGoodPct), fair = Pct(c.KnowFairPct);
            double min = Math.Max(0.05, Math.Min(GoodMax, c.KnowMinFactor));
            if (u < full) return 0;
            if (u < full + good) return min + (GoodMax - min) * (u - full) / Math.Max(1e-9, good);
            if (u < full + good + fair) return GoodMax + (FairMax - GoodMax) * (u - full - good) / Math.Max(1e-9, fair);
            double vague = Math.Max(1e-9, 1 - full - good - fair);
            return Math.Min(1, FairMax + (1 - FairMax) * (u - full - good - fair) / vague);
        }
        private static double Pct(double v) => Math.Max(0, Math.Min(100, v)) / 100.0;

        /// <summary>Herkesin tam tanıdığı oyuncu (bant A ya da kamu payı).</summary>
        public static bool IsPublic(World world, Player p) => PublicFactor(world, p) <= 0;

        /// <summary>Bu menajer için tam mı: kendi kadrosu, imzaladığı / raporladığı (KnownPlayerIds) ya da kamuya tam.</summary>
        public static bool IsKnown(World world, Club viewer, Player p)
        {
            if (viewer == null || p == null) return true;
            if (p.ClubId.HasValue && p.ClubId.Value == viewer.Id) return true;
            if (!DraftPhase(world) && viewer.KnownPlayerIds.Contains(p.Id)) return true;   // draft'ta kulüp bilgisi yok (imzalananlar zaten kadroda)
            return IsPublic(world, p);
        }

        /// <summary>Etkin belirsizlik çarpanı bu menajer için: 0 = tam, yoksa kamu çarpanı.</summary>
        public static double Factor(World world, Club viewer, Player p) => IsKnown(world, viewer, p) ? 0 : PublicFactor(world, p);

        /// <summary>Tanınırlık derecesi 0–1 (1 = tam) — sıralama ve INFO sütunu için.</summary>
        public static double Degree(World world, Club viewer, Player p) => 1 - Factor(world, viewer, p);

        /// <summary>INFO etiketi: full / good / fair / vague.</summary>
        public static string InfoLabel(World world, Club viewer, Player p)
        {
            double f = Factor(world, viewer, p);
            return f <= 0 ? "full" : f < GoodMax ? "good" : f < FairMax ? "fair" : "vague";
        }

        /// <summary>Draft sürüyor mu: o zaman azami genişlik herkes için sabit.</summary>
        public static bool DraftPhase(World world) => world?.Draft != null && world.Draft.Active;

        /// <summary>Etkin scout seviyesi (1–5): draft boyunca sabit KnowDraftLevel, sonra kulübün ScoutLevel'ı (AI / yok → 3).</summary>
        public static double Level(World world, Club viewer) => DraftPhase(world) ? GameConfig.Current.KnowDraftLevel : viewer?.ScoutLevel ?? 3;

        private static double Lerp(double level, double a, double b) => a + (b - a) * Math.Max(0, Math.Min(1, (level - 1) / 4.0));
        private static double Half(double x) => Math.Round(x * 2) / 2.0;

        // ---- Azami genişlikler (en belirsiz oyuncu için; ekran açıklamaları) ----
        public static double CaWidth(World world, Club viewer) => Math.Max(0.5, Half(Lerp(Level(world, viewer), GameConfig.Current.KnowCaWidthLv1, GameConfig.Current.KnowCaWidthLv5)));
        public static double PaExtra(World world, Club viewer) => Math.Max(0, Half(Lerp(Level(world, viewer), GameConfig.Current.KnowPaExtraLv1, GameConfig.Current.KnowPaExtraLv5)));
        public static int AttrWidth(World world, Club viewer) => Math.Max(1, (int)Math.Round(Lerp(Level(world, viewer), GameConfig.Current.KnowAttrWidthLv1, GameConfig.Current.KnowAttrWidthLv5)));

        // ---- Oyuncuya özel genişlikler = çarpan × azami ----
        public static double CaWidth(World world, Club viewer, Player p) => Math.Max(0.5, Half(CaWidth(world, viewer) * Factor(world, viewer, p)));
        public static double PaExtra(World world, Club viewer, Player p) => Math.Max(0, Half(PaExtra(world, viewer) * Factor(world, viewer, p)));
        /// <summary>Oyuncunun tipik nitelik genişliği (temel sınıfına göre; nitelik başına sapma için AttrWidth(…, a)).</summary>
        public static int AttrWidth(World world, Club viewer, Player p) { int k = AttrClass(world, viewer, p); return k <= 0 ? 0 : ClassWidth(world, viewer, k); }

        /// <summary>CA yıldız aralığı: tam tanınıyorsa (ca, ca); değilse oyuncunun derecesine göre genişlik, gerçek değer içinde deterministik konumda (herkese aynı).</summary>
        public static (double low, double high) CaRange(World world, Club viewer, Player p)
        {
            double ca = p.CurrentStars;
            if (IsKnown(world, viewer, p)) return (ca, ca);
            double w = CaWidth(world, viewer, p);
            int steps = (int)Math.Round(w * 2);                         // yarım yıldız adım sayısı
            int r = Hash(p.Id, Seed(world), 1) % (steps + 1);           // gerçek değerin aralık içindeki konumu
            double low = Math.Max(Rating.StarRating.Min, ca - 0.5 * r), high = Math.Min(5.0, low + w);
            if (high - low < w) low = Math.Max(Rating.StarRating.Min, high - w);
            return (low, high);
        }

        /// <summary>PA aralığı: tam tanınıyorsa oyuncunun kendi (belirsiz) aralığı; değilse derecesine göre daha geniş.</summary>
        public static (double low, double high) PaRange(World world, Club viewer, Player p)
        {
            var (lo, hi) = p.PotentialRange;
            if (IsKnown(world, viewer, p)) return (lo, hi);
            double e = PaExtra(world, viewer, p);
            return (Math.Max(Rating.StarRating.Min, lo - e), Math.Min(5.0, hi + e));
        }

        /// <summary>Nitelik genişlik sınıfı sayısı: 1 = KESİN (tam), 2 = dar, 3 = orta, 4 = azami genişlik.</summary>
        public const int AttrClasses = 4;
        /// <summary>Sınıfın genişliği, azami genişliğin payı olarak (sınıf 1 = 0 → kesin; draft'ta azami 4 → 0 / 1 / 3 / 4 basamak).</summary>
        private static readonly double[] ClassFrac = { 0.0, 0.3, 0.65, 1.0 };

        /// <summary>Oyuncunun temel nitelik sınıfı: good → 2, fair → 3, vague → 4; 0 = tam tanınıyor.</summary>
        public static int AttrClass(World world, Club viewer, Player p)
        {
            double f = Factor(world, viewer, p);
            if (f <= 0) return 0;
            return f < GoodMax ? 2 : f < FairMax ? 3 : 4;
        }

        /// <summary>Nitelik başına sınıf: oyuncunun temel sınıfından −2…+2 sapma, dağılım KnowAttrSpread (% −2, −1, 0, +1, +2; örn. 10/15/50/15/10);
        /// 1–4 dışına düşen pay sınır sınıfa eklenir — good (2) oyuncuda %25 kesin / %50 dar / %15 orta / %10 geniş; fair (3): %10 kesin / %15 dar / %50 orta / %25 geniş;
        /// vague (4): %10 dar / %15 orta / %75 geniş. Nitelik + oyuncu + seed ile deterministik, herkese aynı.</summary>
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

        /// <summary>Sınıf → genişlik (basamak): sınıf 1 = 0 (kesin), diğerleri azami × pay (en az 1).</summary>
        private static int ClassWidth(World world, Club viewer, int cls)
        {
            if (cls <= 1) return 0;
            return Math.Max(1, (int)Math.Round(AttrWidth(world, viewer) * ClassFrac[Math.Min(AttrClasses, cls) - 1]));
        }

        /// <summary>Nitelik başına genişlik; 0 = kesin (tam tanınan oyuncu ya da sınıf 1'e düşen nitelik).</summary>
        public static int AttrWidth(World world, Club viewer, Player p, Attr a)
        {
            int cls = AttrClass(world, viewer, p, a);
            return cls <= 0 ? 0 : ClassWidth(world, viewer, cls);
        }

        /// <summary>Nitelik aralığı (1–20): tam tanınıyorsa (v, v); değilse nitelik başına genişlik (bkz. AttrWidth(…, a)), gerçek değer içinde deterministik konumda (herkese aynı).</summary>
        public static (int low, int high) AttrRange(World world, Club viewer, Player p, Attr a)
        {
            int v = p.Attributes.Fm(a);
            if (IsKnown(world, viewer, p)) return (v, v);
            int w = AttrWidth(world, viewer, p, a);
            if (w <= 0) return (v, v);
            int r = Hash(p.Id, Seed(world), 100 + (int)a) % (w + 1);
            int low = Math.Max(1, v - r), high = Math.Min(20, low + w);
            if (high - low < w) low = Math.Max(1, high - w);
            return (low, high);
        }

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
