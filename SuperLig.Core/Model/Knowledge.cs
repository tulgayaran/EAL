using System;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Oyuncu bilgisi (FM'deki scouting bilgisi gibi). Tam tanınan oyuncu: kendi kadrosu, scout'ların draft listesi, scout raporu alınanlar
    /// (Club.KnownPlayerIds). Kalanlar KISMEN tanınır: CA yıldızı ±½ aralık, nitelikler ±2 aralık (1–20), PA aralığı ½ daha geniş.
    /// Aralık içindeki gerçek konum oyuncu + kulübe göre deterministik (yeniden bakınca değişmez). Arama ile bulunan oyuncular böyle görünür —
    /// tam tanımadan almak menajerin riskidir.
    /// </summary>
    public static class Knowledge
    {
        public static bool IsKnown(World world, Club viewer, Player p)
        {
            if (viewer == null || p == null) return true;
            if (p.ClubId.HasValue && p.ClubId.Value == viewer.Id) return true;
            return viewer.KnownPlayerIds.Contains(p.Id);
        }

        /// <summary>CA yıldız aralığı: tam tanınıyorsa (ca, ca); değilse 1 yıldız genişlik, gerçek değer içinde deterministik konumda.</summary>
        public static (double low, double high) CaRange(World world, Club viewer, Player p)
        {
            double ca = p.CurrentStars;
            if (IsKnown(world, viewer, p)) return (ca, ca);
            int r = Hash(p.Id, viewer?.Id ?? 0, 1) % 3;           // 0, 1, 2 → gerçek değer aralığın altında/ortasında/üstünde
            double low = Math.Max(0.5, ca - 0.5 * r), high = Math.Min(5.0, low + 1.0);
            if (high - low < 1.0) low = Math.Max(0.5, high - 1.0);
            return (low, high);
        }

        /// <summary>PA aralığı: tam tanınıyorsa oyuncunun kendi (belirsiz) aralığı; değilse ½ daha geniş.</summary>
        public static (double low, double high) PaRange(World world, Club viewer, Player p)
        {
            var (lo, hi) = p.PotentialRange;
            if (IsKnown(world, viewer, p)) return (lo, hi);
            return (Math.Max(0.5, lo - 0.5), Math.Min(5.0, hi + 0.5));
        }

        /// <summary>Nitelik aralığı (1–20): tam tanınıyorsa (v, v); değilse 4 basamak genişlik, gerçek değer içinde deterministik konumda.</summary>
        public static (int low, int high) AttrRange(World world, Club viewer, Player p, Attr a)
        {
            int v = p.Attributes.Fm(a);
            if (IsKnown(world, viewer, p)) return (v, v);
            int r = 1 + Hash(p.Id, viewer?.Id ?? 0, 100 + (int)a) % 3;   // 1..3
            int low = Math.Max(1, v - r), high = Math.Min(20, low + 4);
            if (high - low < 4) low = Math.Max(1, high - 4);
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
