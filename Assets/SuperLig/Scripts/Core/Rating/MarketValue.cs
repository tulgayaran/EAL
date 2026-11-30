using System;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;

namespace SuperLig.Core.Rating
{
    /// <summary>
    /// Piyasa değeri (bonservis, €). Oyun başında hesaplanır, CSV'ye yazılmaz (katsayılar GameConfig.json'da; değişince yeniden yüklemek yeter).
    ///   1) CSV'de Transfermarkt değeri (TM_Value, Haziran 2026) olan oyuncu → o değer × ValueScale; ALT SINIR: formül değerinin (gürültüsüz) oyuncu başına deterministik
    ///      bir payının (GameConfig.ValueDataFloor aralığından; ValueDataFloorOldAge yaş ve üstünde ValueDataFloorOld aralığından) altına inemez — nitelikleri yüksek ama gerçek
    ///      piyasası düşmüş oyuncu (ve Transfermarkt'ın çok ucuz saydığı yaşlı yıldız) yok pahasına gitmez, kelepir yine kalır.
    ///   2) Yoksa formül (Transfermarkt'a en küçük kareler ile kalibre; tipik hata ×1,65):
    ///        Değer = Baz × PerOvr^(OVR − 70) × yaş(çarpan) × mevki(çarpan) × (1 ± gürültü) × ValueScale
    ///        Baz €2,3M (25 yaş, orta saha, OVR 70); PerOvr 1,24 (her OVR puanı +%24);
    ///        yaş: 17–18 ×4,0 · 21 ×1,95 · 25 ×1,00 · 29 ×0,56 · 32 ×0,27 · 34 ×0,14 · 37 ×0,06 (gençlerde potansiyel primi bu tabloda);
    ///        mevki: GK 1,00 · CB 1,37 · bek 1,27 · DM/CM 1,33 · AM 1,28 · RM/LM 1,22 · kanat 1,33 · ST 1,47.
    ///   Yuvarlama: &lt;€100M → €0,1M, üstü → €0,5M (Money.FeeStep).
    /// </summary>
    public static class MarketValue
    {
        /// <summary>Formül değeri, gürültüsüz ve ölçeksiz: Baz × PerOvr^(OVR − 70) × yaş × mevki.</summary>
        public static double Formula(Player p) => FormulaAt(p.Ovr, p.Age, p.Position);

        /// <summary>Formül değeri verilen OVR, yaş ve mevkiyle (yaz değerlemesi iki ucu bununla oranlar — Sim.Development.Revalue).</summary>
        public static double FormulaAt(int ovr, int age, Position pos)
        {
            var c = GameConfig.Current;
            return c.ValueBaseAt70 * DMath.Pow(c.ValuePerOvr, ovr - 70) * AgeFactor(age) * PosFactor(pos);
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

        /// <summary>Transfermarkt değerine oyuncu başına deterministik esneme payı (± ValueDataJitterPct) — TM değerleri kaba basamaklı (€1,5M · €2M …), bir sürü oyuncu aynı fiyattaydı;
        /// karar: "1.44 · 1.42 · 1.53 gibi paylı olsun".</summary>
        public static long Jitter(long v, int playerId, int seed)
        {
            var c = GameConfig.Current;
            if (c.ValueDataJitterPct <= 0) return v;
            var rng = new Random(unchecked(seed * 23 + playerId * 5 + 17));
            return (long)Math.Round(v * (1 + (rng.NextDouble() * 2 - 1) * c.ValueDataJitterPct / 100.0));
        }

        /// <summary>Transfermarkt değerinin alt sınırı (€, ölçekli): formül değeri × oyuncu başına deterministik pay (GameConfig.ValueDataFloor [alt, üst] aralığından; oyuncu + seed).
        /// ValueDataFloorOldAge yaş ve üstünde ValueDataFloorOld aralığı kullanılır (Transfermarkt otuzunu geçmiş yıldıza çok düşük değer biçer). Aralık yoksa ya da üst ucu 0 ise sınır yok (0 döner).</summary>
        public static long DataFloor(Player p, int seed)
        {
            var c = GameConfig.Current; var r = c.ValueDataFloorOldAge > 0 && p.Age >= c.ValueDataFloorOldAge && c.ValueDataFloorOld != null && c.ValueDataFloorOld.Length >= 2 ? c.ValueDataFloorOld : c.ValueDataFloor;
            if (r == null || r.Length < 2 || r[1] <= 0) return 0;
            var rng = new Random(unchecked(seed * 23 + p.Id * 5 + 19));
            double share = r[0] + (r[1] - r[0]) * rng.NextDouble();
            return (long)Math.Round(Formula(p) * share * c.ValueScale);
        }

        /// <summary>Herkese değer atar: TM varsa (ve ayar açıksa) onu (alt sınırıyla), yoksa formülü. Günlüğe kaynak/örnek yazar. Yalnızca dünya kurulurken çağrılır — kayıt, değeri olduğu gibi taşır.</summary>
        public static void Assign(World world, int seed, bool log = true)
        {
            var c = GameConfig.Current;
            int fromData = 0, formula = 0, floored = 0;
            foreach (var p in world.Players)
            {
                if (c.UseTransfermarktValues && p.ValueFromData && p.Value > 0)
                {
                    long v = Jitter((long)Math.Round(p.Value * c.ValueScale), p.Id, seed), floor = DataFloor(p, seed);
                    if (floor > v) { v = floor; floored++; }
                    p.Value = Round(v); fromData++;
                }
                else { p.Value = Estimate(p, seed); p.ValueFromData = false; formula++; }
            }
            if (!log) return;
            GameLog.Sub("Piyasa değeri (bonservis)");
            string floorTxt = c.ValueDataFloor != null && c.ValueDataFloor.Length >= 2 && c.ValueDataFloor[1] > 0 ? $"{floored} tanesi alt sınıra çekildi: formülün %{c.ValueDataFloor[0] * 100:0}–{c.ValueDataFloor[1] * 100:0}'i" + (c.ValueDataFloorOldAge > 0 && c.ValueDataFloorOld != null && c.ValueDataFloorOld.Length >= 2 ? $", {c.ValueDataFloorOldAge} yaş ve üstünde %{c.ValueDataFloorOld[0] * 100:0}–{c.ValueDataFloorOld[1] * 100:0}'i" : "") : "alt sınır yok";
            GameLog.Line($"{fromData} oyuncu Transfermarkt değeriyle (CSV TM_Value; oyuncu başına deterministik esneme ±%{c.ValueDataJitterPct:0.#}, seed {seed}; {floorTxt}), {formula} oyuncu formülle; ölçek ×{c.ValueScale:0.##}. " +
                         $"Formül: {Money.Format((long)c.ValueBaseAt70)} × {c.ValuePerOvr}^(OVR−70) × yaş × mevki ± %{c.ValueNoisePct:0}. Yuvarlama: <€100M 0,1M, üstü 0,5M.");
            var top = world.Players.OrderByDescending(p => p.Value).Take(8)
                .Select(p => new[] { p.Name, p.Age.ToString(), p.Position.ToString(), p.Ovr.ToString(), Money.Format(p.Value), p.ValueFromData ? "TM" : "formül" });
            GameLog.Table(new[] { "Oyuncu", "Yaş", "Mev", "OVR", "Değer", "Kaynak" }, top, new[] { false, true, false, true, true, false });
            var bands = new[] { 1_000_000L, 5_000_000L, 20_000_000L, 50_000_000L, 100_000_000L };
            GameLog.Line("Havuz dağılımı: " + string.Join(" · ", bands.Select(b => $"≤{Money.Format(b)}: {world.Players.Count(p => p.Value <= b)}")) + $" · >{Money.Format(bands[^1])}: {world.Players.Count(p => p.Value > bands[^1])}");
        }
    }
}
