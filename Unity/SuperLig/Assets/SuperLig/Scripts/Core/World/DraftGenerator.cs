using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;

namespace SuperLig.Core.WorldGen
{
    /// <summary>
    /// Her insan koltuğuna sunulacak draft listesini üretir (GameConfig: DraftListSize, bantlar, karışım çapaları).
    ///   • Bant A (OVR ≥ DraftBandA) HERKESE tam verilir — en iyi oyuncular herkesin listesinde olsun (adalet).
    ///   • Kalan yerler B / C / D bantlarına, koltuğun scout bütçesi yüzdesine göre paylaştırılır: üç çapa (min / standart / max karışım)
    ///     arasında doğrusal ara değer — kademe yok, slider sürekli.
    ///   • Her bantta mevki dengesi: GK %10 · D %35 · M %35 · F %20 (havuz oranı), seed'li rastgele (seed + koltuk).
    ///   • U21 listesine düşenler (yaş ≤ 21 ve OVR &lt; 70) draft listesine girmez. Lig kulüplerinin oyuncuları girer (ikame kuralı).
    /// </summary>
    public static class DraftGenerator
    {
        private static readonly double[] GroupShare = { 0.10, 0.35, 0.35, 0.20 };   // GK, D, M, F

        public static void Generate(World world, int seat, double scoutPct, int seed)
        {
            var c = GameConfig.Current;
            var st = new DraftSeatState { Seat = seat, ScoutPct = scoutPct };
            var rng = new Random(unchecked(seed * 7919 + seat * 131 + 17));

            bool Eligible(Player p) => !(p.Age <= c.U21MaxAge && p.Ovr < c.U21MaxOvr) && p.Ovr >= c.DraftBandD && !(p.ClubId.HasValue && world.GetClub(p.ClubId.Value).IsHuman);
            var pool = world.Players.Where(Eligible).ToList();

            // Bant A: herkese tam
            var bandA = pool.Where(p => p.Ovr >= c.DraftBandA).OrderByDescending(p => p.Value).ToList();
            st.Offered.AddRange(bandA.Select(p => p.Id));
            st.BandCounts[0] = bandA.Count;

            // B/C/D karışımı (yüzde): scout yüzdesine göre çapalar arasında ara değer
            double[] mix = Interpolate(scoutPct, c.ScoutMinPct, c.ScoutDefaultPct, c.ScoutMaxPct, c.DraftMixMin, c.DraftMixStd, c.DraftMixMax);
            int remaining = Math.Max(0, c.DraftListSize - bandA.Count);
            var bands = new[]
            {
                (lo: c.DraftBandB, hi: c.DraftBandA - 1), (lo: c.DraftBandC, hi: c.DraftBandB - 1), (lo: c.DraftBandD, hi: c.DraftBandC - 1)
            };
            for (int b = 0; b < 3; b++)
            {
                int quota = (int)Math.Round(remaining * mix[b] / 100.0);
                var inBand = pool.Where(p => p.Ovr >= bands[b].lo && p.Ovr <= bands[b].hi).ToList();
                var picked = new List<Player>();
                for (int g = 0; g < 4; g++)
                {
                    int gq = (int)Math.Round(quota * GroupShare[g]);
                    var cand = inBand.Where(p => (int)p.Position.Group() == g).OrderBy(_ => rng.Next()).Take(gq);
                    picked.AddRange(cand);
                }
                // Yuvarlama açığı: bandın kalanından tamamla
                var extra = inBand.Except(picked).OrderBy(_ => rng.Next()).Take(Math.Max(0, quota - picked.Count));
                picked.AddRange(extra);
                st.Offered.AddRange(picked.OrderByDescending(p => p.Value).Select(p => p.Id));
                st.BandCounts[b + 1] = picked.Count;
            }
            world.Draft.Seats[seat] = st;
        }

        /// <summary>Üç çapa arasında parça parça doğrusal ara değer (x &lt; min → min karışımı, x &gt; max → max karışımı).</summary>
        public static double[] Interpolate(double x, double xMin, double xStd, double xMax, double[] mMin, double[] mStd, double[] mMax)
        {
            int n = Math.Min(mMin.Length, Math.Min(mStd.Length, mMax.Length));
            var r = new double[n];
            double t; double[] a, b;
            if (x <= xStd) { t = xStd > xMin ? Math.Max(0, (x - xMin) / (xStd - xMin)) : 1; a = mMin; b = mStd; }
            else { t = xMax > xStd ? Math.Min(1, (x - xStd) / (xMax - xStd)) : 0; a = mStd; b = mMax; }
            for (int i = 0; i < n; i++) r[i] = a[i] + (b[i] - a[i]) * t;
            double sum = r.Sum(); if (sum > 0) for (int i = 0; i < n; i++) r[i] = r[i] * 100.0 / sum;
            return r;
        }

        /// <summary>Tüm dolu koltuklara liste üretir ve draft'ı açar; günlüğe yazar.</summary>
        public static void Start(World world, bool[] occupied, int seed)
        {
            var c = GameConfig.Current;
            world.Draft = new DraftState { Active = true };
            GameLog.Section("Kuruluş draft'ı — sunulan listeler");
            GameLog.Line($"Liste {c.DraftListSize} oyuncu; bant A ≥ {c.DraftBandA} herkese tam; B {c.DraftBandB}–{c.DraftBandA - 1}, C {c.DraftBandC}–{c.DraftBandB - 1}, D {c.DraftBandD}–{c.DraftBandC - 1}; " +
                         $"karışım çapaları (B/C/D %): min {Fmt(c.DraftMixMin)} · standart {Fmt(c.DraftMixStd)} · max {Fmt(c.DraftMixMax)}; istek {c.DraftWishMin}–{c.DraftWishMax}, liste dışı en çok {c.DraftWildcards}");
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!occupied[s]) continue;
                var club = world.GetHumanClub(s);
                double pct = club != null && club.Budget.Total > 0 ? 100.0 * club.Budget.Scout / club.Budget.Total : c.ScoutDefaultPct;
                Generate(world, s, pct, seed);
                var st = world.Draft.Seats[s];
                if (club != null) foreach (var id in st.Offered) club.KnownPlayerIds.Add(id);   // scout listesi = tam tanınan oyuncular
                var mix = Interpolate(pct, c.ScoutMinPct, c.ScoutDefaultPct, c.ScoutMaxPct, c.DraftMixMin, c.DraftMixStd, c.DraftMixMax);
                GameLog.Line($"Koltuk {s} {club?.Name}: scout %{pct:0.#} → B/C/D {Fmt(mix)} → liste {st.Offered.Count} (A {st.BandCounts[0]}, B {st.BandCounts[1]}, C {st.BandCounts[2]}, D {st.BandCounts[3]}); " +
                             $"toplam değer {Money.Format(st.Offered.Sum(id => world.GetPlayer(id).Value))}");
            }
        }

        private static string Fmt(double[] m) => string.Join("/", m.Select(v => v.ToString("0")));
    }
}
