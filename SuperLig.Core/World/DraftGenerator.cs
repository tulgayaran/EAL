using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;

namespace SuperLig.Core.WorldGen
{
    /// <summary>
    /// Her insan koltuğuna sunulacak scout listesini üretir (GameConfig: DraftListSize, bantlar, karışım çapaları).
    ///   • Liste, menajer ÖN SEÇİMİNİ (arama ile en çok DraftPrePicks oyuncu) gönderince üretilir; ön seçimler havuzdan çıkarılır —
    ///     B/C/D bantlarında yerlerine aynı banttan başka oyuncu gelir; A bandı herkese tam verildiğinden A'daki ön seçimin yeri B/C/D karışımına eklenir.
    ///   • Bant A (OVR ≥ DraftBandA) HERKESE tam verilir — en iyi oyuncular herkesin listesinde olsun (adalet).
    ///   • Kalan yerler B / C / D bantlarına, koltuğun scout bütçesi yüzdesine göre paylaştırılır: üç çapa (min / standart / max karışım)
    ///     arasında doğrusal ara değer — kademe yok, slider sürekli.
    ///   • Her bantta mevki dengesi: GK %10 · D %35 · M %35 · F %20 (havuz oranı), seed'li rastgele (seed + koltuk).
    ///   • U21 listesine düşenler (yaş ≤ 21 ve OVR &lt; 70) draft listesine girmez. Lig kulüplerinin oyuncuları girer (ikame kuralı).
    /// </summary>
    public static class DraftGenerator
    {
        private static readonly double[] GroupShare = { 0.10, 0.35, 0.35, 0.20 };   // GK, D, M, F

        /// <summary>Koltuğun scout listesini üretir (ön seçim gönderilince). Var olan istek listesi / ön seçimler korunur; sunulanlar tanınan oyunculara eklenir.</summary>
        public static void Generate(World world, int seat, int seed)
        {
            var c = GameConfig.Current;
            var st = world.Draft.Seats[seat];
            var club = world.GetHumanClub(seat);
            var rng = new Random(unchecked(seed * 7919 + seat * 131 + 17));
            st.Offered.Clear();

            bool Eligible(Player p) => !(p.Age <= c.U21MaxAge && p.Ovr < c.U21MaxOvr) && p.Ovr >= c.DraftBandD
                                       && !(p.ClubId.HasValue && world.GetClub(p.ClubId.Value).IsHuman) && !st.PrePicks.Contains(p.Id);
            var pool = world.Players.Where(Eligible).ToList();

            // Bant A: herkese tam (ön seçimler hariç — yerleri B/C/D'ye gider)
            var bandA = pool.Where(p => p.Ovr >= c.DraftBandA).OrderByDescending(p => p.Value).ToList();
            st.Offered.AddRange(bandA.Select(p => p.Id));
            st.BandCounts[0] = bandA.Count;
            st.ReplacedInBandA = st.PrePicks.Count(id => world.GetPlayer(id)?.Ovr >= c.DraftBandA);

            // B/C/D karışımı (yüzde): scout yüzdesine göre çapalar arasında ara değer
            double[] mix = Interpolate(st.ScoutPct, c.ScoutMinPct, c.ScoutDefaultPct, c.ScoutMaxPct, c.DraftMixMin, c.DraftMixStd, c.DraftMixMax);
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

            // Bilgi: scout listesi KnownPlayerIds'e yazılmaz — draft boyunca herkes aynı bilgiyle görür (Knowledge: kamu payı herkese tam, gerisi
            // sabit belirsizlikle kısmi). Veri yalnızca imzayla açılır. Bütçe farkı oyun başlayınca (kulübün ScoutLevel'ı) devreye girer.
            int full = st.Offered.Count(id => Knowledge.IsPublic(world, world.GetPlayer(id)));
            GameLog.Line($"Koltuk {seat} {club?.Name}: scout %{st.ScoutPct:0.#} (seviye {club?.ScoutLevel:0.0}) → B/C/D {Fmt(mix)} → liste {st.Offered.Count} (A {st.BandCounts[0]}, B {st.BandCounts[1]}, C {st.BandCounts[2]}, D {st.BandCounts[3]}); " +
                         $"kamu bilgisi tam {full} / dereceli {st.Offered.Count - full}; ön seçim {st.PrePicks.Count} (A bandından {st.ReplacedInBandA}); toplam değer {Money.Format(st.Offered.Sum(id => world.GetPlayer(id).Value))}");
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

        /// <summary>Draft'ı açar: her dolu koltuğa ön seçim adımı (scout listesi ön seçim gönderilince üretilir); günlüğe yazar.</summary>
        public static void Start(World world, bool[] occupied, int seed)
        {
            var c = GameConfig.Current;
            world.Draft = new DraftState { Active = true };
            GameLog.Section("Kuruluş draft'ı");
            GameLog.Line($"1) Ön seçim: arama ile en çok {c.DraftPrePicks} oyuncu. 2) Scout listesi {c.DraftListSize} oyuncu; bant A ≥ {c.DraftBandA} herkese tam; bilgi draft boyunca herkese eşit: %{c.KnowPublicPct} kamu tam{(c.KnowPublicBandA ? " + bant A" : "")}, gerisi full–partial arası derecede (çarpan {c.KnowMinFactor}–1 × sabit seviye {c.KnowDraftLevel}); imza açar; " +
                         $"B {c.DraftBandB}–{c.DraftBandA - 1}, C {c.DraftBandC}–{c.DraftBandB - 1}, D {c.DraftBandD}–{c.DraftBandC - 1}; karışım çapaları (B/C/D %): min {Fmt(c.DraftMixMin)} · standart {Fmt(c.DraftMixStd)} · max {Fmt(c.DraftMixMax)}; " +
                         $"istek toplam {c.DraftWishMin}–{c.DraftWishMax}, en az {c.DraftMinGoalkeepers} kaleci; Σ bonservis + Σ yıllık maaş ≤ transfer bütçesi");
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!occupied[s]) continue;
                var club = world.GetHumanClub(s);
                double pct = club != null && club.Budget.Total > 0 ? 100.0 * club.Budget.Scout / club.Budget.Total : c.ScoutDefaultPct;
                world.Draft.Seats[s] = new DraftSeatState { Seat = s, ScoutPct = pct, Phase = DraftPhase.PrePicks };
                GameLog.Line($"Koltuk {s} {club?.Name}: ön seçim adımı açıldı (scout %{pct:0.#})");
            }
        }

        private static string Fmt(double[] m) => string.Join("/", m.Select(v => v.ToString("0")));
    }
}
