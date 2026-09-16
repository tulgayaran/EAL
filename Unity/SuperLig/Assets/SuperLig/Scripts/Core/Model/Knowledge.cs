using System;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Oyuncu bilgisi (FM'deki scouting bilgisi gibi). Tam tanınan oyuncu: kendi kadrosu, scout'ların draft listesi, scout raporu alınanlar
    /// (Club.KnownPlayerIds). Kalanlar KISMEN tanınır; belirsizlik kulübün <see cref="Club.ScoutLevel"/> seviyesine bağlıdır (1–5, scout bütçesinden):
    /// CA yıldız aralığı 1,5★ → 0,5★, PA aralığına ek pay 1★ → 0, nitelik aralığı 6 → 2 basamak (GameConfig.Know*).
    /// Aralık içindeki gerçek konum oyuncu + kulübe göre deterministik (yeniden bakınca değişmez). Arama ile bulunan oyuncular böyle görünür —
    /// tam tanımadan almak menajerin riskidir; çok scout bütçesi ayıran tüm oyun boyunca daha net görür.
    /// </summary>
    public static class Knowledge
    {
        public static bool IsKnown(World world, Club viewer, Player p)
        {
            if (viewer == null || p == null) return true;
            if (p.ClubId.HasValue && p.ClubId.Value == viewer.Id) return true;
            return viewer.KnownPlayerIds.Contains(p.Id);
        }

        /// <summary>Seviyeye göre doğrusal ara değer (1 → a, 5 → b).</summary>
        private static double Lerp(double level, double a, double b) => a + (b - a) * Math.Max(0, Math.Min(1, (level - 1) / 4.0));
        private static double Level(Club viewer) => viewer?.ScoutLevel ?? 3;

        /// <summary>CA yıldız aralığı genişliği (yarım yıldız adımlı, en az ½).</summary>
        public static double CaWidth(Club viewer) => Math.Max(0.5, Math.Round(Lerp(Level(viewer), GameConfig.Current.KnowCaWidthLv1, GameConfig.Current.KnowCaWidthLv5) * 2) / 2.0);
        /// <summary>PA aralığına eklenen pay (her uca; yarım yıldız adımlı).</summary>
        public static double PaExtra(Club viewer) => Math.Max(0, Math.Round(Lerp(Level(viewer), GameConfig.Current.KnowPaExtraLv1, GameConfig.Current.KnowPaExtraLv5) * 2) / 2.0);
        /// <summary>Nitelik aralığı genişliği (1–20 ölçeğinde, en az 1).</summary>
        public static int AttrWidth(Club viewer) => Math.Max(1, (int)Math.Round(Lerp(Level(viewer), GameConfig.Current.KnowAttrWidthLv1, GameConfig.Current.KnowAttrWidthLv5)));

        /// <summary>CA yıldız aralığı: tam tanınıyorsa (ca, ca); değilse seviyeye göre genişlik, gerçek değer içinde deterministik konumda.</summary>
        public static (double low, double high) CaRange(World world, Club viewer, Player p)
        {
            double ca = p.CurrentStars;
            if (IsKnown(world, viewer, p)) return (ca, ca);
            double w = CaWidth(viewer);
            int steps = (int)Math.Round(w * 2);                         // yarım yıldız adım sayısı
            int r = Hash(p.Id, viewer?.Id ?? 0, 1) % (steps + 1);       // gerçek değerin aralık içindeki konumu
            double low = Math.Max(0.5, ca - 0.5 * r), high = Math.Min(5.0, low + w);
            if (high - low < w) low = Math.Max(0.5, high - w);
            return (low, high);
        }

        /// <summary>PA aralığı: tam tanınıyorsa oyuncunun kendi (belirsiz) aralığı; değilse seviyeye göre daha geniş.</summary>
        public static (double low, double high) PaRange(World world, Club viewer, Player p)
        {
            var (lo, hi) = p.PotentialRange;
            if (IsKnown(world, viewer, p)) return (lo, hi);
            double e = PaExtra(viewer);
            return (Math.Max(0.5, lo - e), Math.Min(5.0, hi + e));
        }

        /// <summary>Nitelik aralığı (1–20): tam tanınıyorsa (v, v); değilse seviyeye göre genişlik, gerçek değer içinde deterministik konumda.</summary>
        public static (int low, int high) AttrRange(World world, Club viewer, Player p, Attr a)
        {
            int v = p.Attributes.Fm(a);
            if (IsKnown(world, viewer, p)) return (v, v);
            int w = AttrWidth(viewer);
            int r = Hash(p.Id, viewer?.Id ?? 0, 100 + (int)a) % (w + 1);
            int low = Math.Max(1, v - r), high = Math.Min(20, low + w);
            if (high - low < w) low = Math.Max(1, high - w);
            return (low, high);
        }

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
