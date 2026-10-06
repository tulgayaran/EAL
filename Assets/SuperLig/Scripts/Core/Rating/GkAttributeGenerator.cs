using System;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;

namespace SuperLig.Core.Rating
{
    /// <summary>
    /// FM'de olup EA'da olmayan 6 kaleci niteliği: Aerial Reach, Communication, Eccentricity, One on Ones, Punching, Throwing.
    /// (Rushing Out alınmadı; Command of Area ≈ GK Positioning.) Potansiyel gibi BİR KEZ üretilip CSV'ye yazılır
    /// (konsol: <c>SuperLig.Console csv-turet</c>; 1–99 sütun adı = ekran adı, yanında "_20"); CSV'de yoksa burada aynı formülle üretilir.
    /// Yalnızca kalecilerde; saha oyuncusunda 0. OVR'a girmez (GK OVR ağırlıkları EA'nın 4 GK niteliği: Handling, Kicking, Positioning, Reflexes).
    ///
    /// Formüller (İLK TASLAK, ayarlanacak; ölçek EA GK nitelikleriyle aynı: ortalama kaleci ≈ 63, en iyiler 85–90). Sabitler veriden:
    /// kalecilerde Composure ortalaması 39 (max 70), Long Passing 29, Jumping 56, Strength 60, boy 189 cm.
    ///   cScore  = 40 + 0.6·Composure                (39 → 63)          pScore = 40 + 0.9·Long Passing (29 → 66)
    ///   hScore  = 65 + 1.8·(Boy − 189), 30…95       ageScore = 35 + 3.5·(Yaş − 18), 35…90
    ///   Aerial Reach  = .50·GK Positioning + .20·GK Handling + .15·Jumping + .15·hScore  + Cross Claimer/Far Reach +5 (+8 ile "+")   ±4
    ///   One on Ones   = .45·GK Reflexes + .35·GK Positioning + .20·cScore               + Rush Out +4 (+6)                            ±4
    ///   Throwing      = .40·GK Kicking + .25·Strength + .35·pScore                       + Far Throw +6 (+9)                           ±4
    ///   Communication = .45·GK Positioning + .10·GK Handling + .20·cScore + .25·ageScore                                               ±8
    ///   Punching (eğilim: yüksek = yumruklamayı tercih eder) = 50 − .5·(GK Handling − 63) + Deflector +18 (+22)                        ±12
    ///   Eccentricity (eğilim: kaleden çıkma/riskli oyun)     = 40 − .3·(cScore − 63) + Footwork +8 + Rush Out +10 (+14)                ±15
    /// Gürültü (±n) oyuncu id'sine bağlı deterministik; sonuç 1–99'a kırpılır.
    /// </summary>
    public static class GkAttributeGenerator
    {
        public static readonly Attr[] Generated =
        {
            Attr.GkAerialReach, Attr.GkCommunication, Attr.GkEccentricity, Attr.GkOneOnOnes, Attr.GkPunching, Attr.GkThrowing
        };

        /// <summary>Kalecinin üretilen nitelikleri dolu mu (CSV'den okundu ya da üretildi)?</summary>
        public static bool HasValues(Player p) => Generated.Any(a => p.Attributes[a] > 0);

        public static void Generate(Player p, int seed)
        {
            if (!p.IsGoalkeeper) return;
            var at = p.Attributes;
            var rng = new Random(unchecked(seed * 13 + p.Id * 7 + 5));   // oyuncu başına deterministik
            int Noise(int n) => rng.Next(-n, n + 1);
            int Style(string name) => p.PlayStyles.Any(s => s == name + "+") ? 2 : p.PlayStyles.Any(s => s == name) ? 1 : 0;
            int Bonus(string name, int normal, int plus) { int s = Style(name); return s == 2 ? plus : s == 1 ? normal : 0; }

            double cScore = 40 + 0.6 * at[Attr.Composure];
            double pScore = 40 + 0.9 * at[Attr.LongPassing];
            double hScore = Clamp(65 + 1.8 * (p.HeightCm - 189), 30, 95);
            double ageScore = Clamp(35 + 3.5 * (p.Age - 18), 35, 90);

            double aerial = .50 * at[Attr.GkPositioning] + .20 * at[Attr.GkHandling] + .15 * at[Attr.Jumping] + .15 * hScore
                            + Math.Max(Bonus("Cross Claimer", 5, 8), Bonus("Far Reach", 5, 8)) + Noise(4);
            double oneOnOnes = .45 * at[Attr.GkReflexes] + .35 * at[Attr.GkPositioning] + .20 * cScore + Bonus("Rush Out", 4, 6) + Noise(4);
            double throwing = .40 * at[Attr.GkKicking] + .25 * at[Attr.Strength] + .35 * pScore + Bonus("Far Throw", 6, 9) + Noise(4);
            double communication = .45 * at[Attr.GkPositioning] + .10 * at[Attr.GkHandling] + .20 * cScore + .25 * ageScore + Noise(8);
            double punching = 50 - .5 * (at[Attr.GkHandling] - 63) + Bonus("Deflector", 18, 22) + Noise(12);
            double eccentricity = 40 - .3 * (cScore - 63) + Bonus("Footwork", 8, 8) + Bonus("Rush Out", 10, 14) + Noise(15);

            at[Attr.GkAerialReach] = To99(aerial);
            at[Attr.GkOneOnOnes] = To99(oneOnOnes);
            at[Attr.GkThrowing] = To99(throwing);
            at[Attr.GkCommunication] = To99(communication);
            at[Attr.GkPunching] = To99(punching);
            at[Attr.GkEccentricity] = To99(eccentricity);
        }

        /// <summary>Değeri olmayan kalecilere üretir (CSV'de sütun yoksa); günlüğe kaynak ve örnek tablo yazar.</summary>
        public static void Assign(World world, int seed, bool log = true)
        {
            int fromCsv = 0, generated = 0;
            foreach (var p in world.Players)
            {
                if (!p.IsGoalkeeper) continue;
                if (HasValues(p)) { fromCsv++; continue; }
                Generate(p, seed);
                generated++;
            }
            if (!log) return;
            GameLog.Sub("Kaleci nitelikleri (FM ekleri: Aerial Reach, Communication, Eccentricity, One on Ones, Punching, Throwing)");
            GameLog.Line(generated == 0
                ? $"{fromCsv} kalecinin üretilen nitelikleri CSV'den okundu."
                : $"{fromCsv} kaleci CSV'den, {generated} kaleciye üretildi (CSV'de sütun yoktu/boştu; seed {seed}). Kalıcı olması için: SuperLig.Console csv-turet");
            var sample = world.Players.Where(p => p.IsGoalkeeper).OrderByDescending(p => p.Ovr).Take(6)
                .Select(p => new[] { p.Name, p.Age.ToString(), p.Ovr.ToString() }
                    .Concat(Generated.Select(a => $"{p.Attributes[a]} ({p.Attributes.Fm(a)})")).ToArray());
            GameLog.Table(new[] { "Kaleci", "Yaş", "OVR" }.Concat(Generated.Select(AttrInfo.Name)).ToArray(), sample,
                          new[] { false, true, true }.Concat(Generated.Select(_ => true)).ToArray());
        }

        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
        private static int To99(double v) => (int)Math.Round(Clamp(v, 1, 99), MidpointRounding.AwayFromZero);
    }
}
