using System;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;

namespace SuperLig.Core.Rating
{
    /// <summary>
    /// Piyasa değeri (bonservis, €) — KARAR: bütün oyuncuların değeri FORMÜLDEN gelir (Transfermarkt ölçeğine ayarlı; tasarım §4.5). Oyun dosyasının Value sütunu (FM27'nin değeri) kullanılmaz.
    /// Dünya kurulurken belirlenir (Assign; U18 listesinin gençleri yüklenirken — PlayerCsvLoader); kayıt değeri olduğu gibi taşır.
    ///   Değer = OVR eğrisi(OVR) × yaş(çarpan) × mevki(çarpan) × (1 ± gürültü) × ValueScale
    ///     OVR eğrisi (OvrValue): 25 yaşında, mevki çarpanı 1,00 olan oyuncunun değeri — GameConfig.ValueCurveOvr düğümlerinde ValueCurveBase (€), arada üstel (log-doğrusal) ara değer,
    ///       uçların dışında ilk / son parçanın eğimi sürer: OVR 60 €0,07M · 65 €0,4M · 70 €2,4M · 75 €13M · 80 €37M · 85 €73M · 90 €140M (OVR başına 70'e kadar ≈ ×1,43, 75–80 ×1,23, 80 üstü ×1,14).
    ///     yaş (ValueAgeFactor, 17 … 38+; 25 = 1,00): 17 ×2,00 · 21 ×1,42 · 29 ×0,55 · 32 ×0,32 · 34 ×0,24 · 38+ ×0,165 (gençlerde potansiyel primi bu tabloda).
    ///     mevki: GK 1,00 · CB 1,37 · bek 1,27 · DM/CM 1,33 · AM 1,28 · RM/LM 1,22 · kanat 1,33 · ST 1,47.
    ///   Formül ayrıca yaz değerlemesinin oranını verir (Sim.Development.Revalue: bugünkü OVR ve yaşın formül değeri / önceki OVR ve yaşınki).
    ///   Yuvarlama: &lt;€100M → €0,1M, üstü → €0,5M (Money.FeeStep); en küçük değer bir adımdır.
    /// </summary>
    public static class MarketValue
    {
        /// <summary>Formül değeri, gürültüsüz ve ölçeksiz: OVR eğrisi × yaş × mevki.</summary>
        public static double Formula(Player p) => FormulaAt(p.Ovr, p.Age, p.Position);

        /// <summary>Formül değeri verilen OVR, yaş ve mevkiyle (yaz değerlemesi iki ucu bununla oranlar — Sim.Development.Revalue).</summary>
        public static double FormulaAt(int ovr, int age, Position pos) => OvrValue(ovr) * AgeFactor(age) * PosFactor(pos);

        /// <summary>OVR eğrisi: 25 yaşında, mevki çarpanı 1,00 olan oyuncunun değeri (€). Düğümler GameConfig.ValueCurveOvr (artan OVR), değerleri ValueCurveBase; iki düğüm arasında
        /// üstel ara değer (değer = v0 × (v1 / v0)^t), ilk düğümün altında ilk parçanın, son düğümün üstünde son parçanın eğimi sürer. Üs DMath ile (her bilgisayarda aynı sonuç).</summary>
        public static double OvrValue(int ovr)
        {
            var c = GameConfig.Current; var k = c.ValueCurveOvr; var v = c.ValueCurveBase;
            int n = Math.Min(k?.Length ?? 0, v?.Length ?? 0);
            if (n == 0) return 0;
            if (n == 1) return v[0];
            int i = 0; while (i < n - 2 && ovr >= k[i + 1]) i++;   // parça [k[i], k[i+1]]
            if (k[i + 1] == k[i] || v[i] <= 0 || v[i + 1] <= 0) return v[i];
            return v[i] * DMath.Pow(v[i + 1] / v[i], (ovr - k[i]) / (double)(k[i + 1] - k[i]));
        }

        public static long Estimate(Player p, int seed = PotentialGenerator.CsvSeed)
        {
            var c = GameConfig.Current;
            double v = Formula(p);
            var rng = new Random(unchecked(seed * 23 + p.Id * 5 + 11));
            double noise = (rng.NextDouble() * 2 - 1) * c.ValueNoisePct / 100.0;
            return Round((long)Math.Round(v * (1 + noise) * c.ValueScale));
        }

        public static double AgeFactor(int age)
        {
            var t = GameConfig.Current.ValueAgeFactor;
            if (t == null || t.Length == 0) return 1;
            int i = Math.Max(0, Math.Min(t.Length - 1, age - 17));
            return t[i];
        }

        public static double PosFactor(Position pos)
        {
            var c = GameConfig.Current;
            return pos switch
            {
                Position.GK => c.ValuePosGK, Position.CB => c.ValuePosCB, Position.RB or Position.LB => c.ValuePosFB,
                Position.CDM => c.ValuePosDM, Position.CM => c.ValuePosCM, Position.CAM => c.ValuePosAM,
                Position.RM or Position.LM => c.ValuePosWM, Position.RW or Position.LW => c.ValuePosW, _ => c.ValuePosST
            };
        }

        /// <summary>Piyasa yuvarlaması = bonservis adımı (Money.RoundFee): &lt;€100M → €0,1M, üstü €0,5M (€0,5M adım herkesi €1,5M yapıyordu; €0,1M ile TM esnemesi 1.4 / 1.5 / 1.6'ya dağılır).</summary>
        public static long Round(long v) => Money.RoundFee(v);

        /// <summary>Herkese değer atar: formül (Estimate) — dosyadaki değer kullanılmaz. Günlüğe formülü ve örnek yazar. Yalnızca dünya kurulurken çağrılır — kayıt, değeri olduğu gibi taşır.</summary>
        public static void Assign(World world, int seed, bool log = true)
        {
            var c = GameConfig.Current;
            foreach (var p in world.Players) p.Value = Estimate(p, seed);
            if (!log) return;
            GameLog.Sub("Piyasa değeri (bonservis)");
            GameLog.Line($"{world.Players.Count} oyuncunun değeri formülden (Transfermarkt ölçeği; dosyadaki değer kullanılmaz); ölçek ×{c.ValueScale:0.##}. " +
                         $"Formül: OVR eğrisi [{string.Join(" · ", (c.ValueCurveOvr ?? new int[0]).Select((o, i) => $"{o}: {Money.Format((long)(i < (c.ValueCurveBase?.Length ?? 0) ? c.ValueCurveBase[i] : 0))}"))}] × yaş × mevki ± %{c.ValueNoisePct:0}. Yuvarlama: <€100M 0,1M, üstü 0,5M.");
            var top = world.Players.OrderByDescending(p => p.Value).Take(8)
                .Select(p => new[] { p.Name, p.Age.ToString(), p.Position.ToString(), p.Ovr.ToString(), Money.Format(p.Value) });
            GameLog.Table(new[] { "Oyuncu", "Yaş", "Mev", "OVR", "Değer" }, top, new[] { false, true, false, true, true });
            var bands = new[] { 1_000_000L, 5_000_000L, 20_000_000L, 50_000_000L, 100_000_000L };
            GameLog.Line("Havuz dağılımı: " + string.Join(" · ", bands.Select(b => $"≤{Money.Format(b)}: {world.Players.Count(p => p.Value <= b)}")) + $" · >{Money.Format(bands[^1])}: {world.Players.Count(p => p.Value > bands[^1])}");
        }
    }
}
