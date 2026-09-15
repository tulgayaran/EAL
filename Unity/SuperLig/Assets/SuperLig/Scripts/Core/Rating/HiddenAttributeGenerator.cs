using System;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;

namespace SuperLig.Core.Rating
{
    /// <summary>
    /// FM'in 13 gizli niteliğini (HiddenAttr) EA verisinden + seed'li kişilik gürültüsünden üretir. Potansiyel gibi BİR KEZ üretilip CSV'ye yazılır
    /// (konsol: <c>SuperLig.Console csv-turet</c>; 1–99 sütun adı = FM adı); CSV'de yoksa burada aynı formülle üretilir. Ekranda hiç görünmez.
    ///
    /// Formüller (İLK TASLAK, ayarlanacak). İç ölçek 1–99 (ekran karşılığı 1–20). Gürültü ±n üçgen dağılımlı (iki zarın ortalaması; çoğu oyuncu
    /// ortada), oyuncu id'sine bağlı deterministik. comp = Composure (kalecide 40 + 0.6·Composure — kalecilerde Composure düşük gelir).
    ///   Consistency        = 45 + .3·(comp − 60) + 1.2·min(10, max(0, yaş − 22))                     ±15   (deneyimle artar)
    ///   Important Matches  = 45 + .3·(comp − 60) + .3·(OVR − 65)                                       ±15   (büyük maç oyuncuları üst kulüplerde)
    ///   Injury Proneness   = 40 + 2.5·max(0, yaş − 28)                                                  ±18   (yüksek = sakatlanmaya yatkın)
    ///   Versatility        = alternatif mevki sayısına göre 0→30, 1→50, 2→68, 3+→84                     ±8    (EA verisinden)
    ///   Dirtiness          = 30 + .5·(Aggression − 60)                                                  ±15
    ///   Adaptability       = 50 (+12 yabancı: uyruk ≠ ligin ülkesi)                                     ±18
    ///   Ambition           = 50 + 1.5·(Potansiyel − OVR)                                                ±18   (genç ve yüksek potansiyelli → hırslı)
    ///   Controversy        = 28 + .3·(Aggression − 60)                                                  ±18
    ///   Loyalty            = 52                                                                         ±20
    ///   Pressure           = 45 + .5·(comp − 60)                                                        ±15
    ///   Professionalism    = 50 + .3·(OVR − 65) + 1.0·min(10, max(0, yaş − 24))                        ±18
    ///   Sportsmanship      = 58 − .4·(Aggression − 60)                                                  ±18
    ///   Temperament        = 55 − .4·(Aggression − 60)                                                  ±18   (yüksek = soğukkanlı)
    /// </summary>
    public static class HiddenAttributeGenerator
    {
        public static bool HasValues(Player p) => !p.Hidden.IsEmpty;

        /// <param name="clubCountry">Oyuncunun kulübünün ülkesi (Adaptability için; null = bilinmiyor/serbest).</param>
        public static void Generate(Player p, int seed, string clubCountry)
        {
            var at = p.Attributes;
            var rng = new Random(unchecked(seed * 19 + p.Id * 11 + 3));
            int Noise(int n) => (rng.Next(-n, n + 1) + rng.Next(-n, n + 1)) / 2;   // üçgen dağılım
            double comp = p.IsGoalkeeper ? 40 + 0.6 * at[Attr.Composure] : at[Attr.Composure];
            double agg = at[Attr.Aggression];
            int ovr = p.Ovr, pot = Math.Max(ovr, p.Potential ?? ovr);
            bool foreign = !string.IsNullOrEmpty(clubCountry) && clubCountry != "South America" &&
                           !string.Equals(p.Nation, clubCountry, StringComparison.OrdinalIgnoreCase);
            int alts = p.AltPositions.Count;

            var h = p.Hidden;
            h[HiddenAttr.Consistency] = To99(45 + .3 * (comp - 60) + 1.2 * Math.Min(10, Math.Max(0, p.Age - 22)) + Noise(15));
            h[HiddenAttr.ImportantMatches] = To99(45 + .3 * (comp - 60) + .3 * (ovr - 65) + Noise(15));
            h[HiddenAttr.InjuryProneness] = To99(40 + 2.5 * Math.Max(0, p.Age - 28) + Noise(18));
            h[HiddenAttr.Versatility] = To99((alts == 0 ? 30 : alts == 1 ? 50 : alts == 2 ? 68 : 84) + Noise(8));
            h[HiddenAttr.Dirtiness] = To99(30 + .5 * (agg - 60) + Noise(15));
            h[HiddenAttr.Adaptability] = To99(50 + (foreign ? 12 : 0) + Noise(18));
            h[HiddenAttr.Ambition] = To99(50 + 1.5 * (pot - ovr) + Noise(18));
            h[HiddenAttr.Controversy] = To99(28 + .3 * (agg - 60) + Noise(18));
            h[HiddenAttr.Loyalty] = To99(52 + Noise(20));
            h[HiddenAttr.Pressure] = To99(45 + .5 * (comp - 60) + Noise(15));
            h[HiddenAttr.Professionalism] = To99(50 + .3 * (ovr - 65) + 1.0 * Math.Min(10, Math.Max(0, p.Age - 24)) + Noise(18));
            h[HiddenAttr.Sportsmanship] = To99(58 - .4 * (agg - 60) + Noise(18));
            h[HiddenAttr.Temperament] = To99(55 - .4 * (agg - 60) + Noise(18));
        }

        /// <summary>Değeri olmayan oyunculara üretir (CSV'de sütun yoksa); günlüğe kaynak, dağılım ve örnek tablo yazar.</summary>
        public static void Assign(World world, int seed, bool log = true)
        {
            int fromCsv = 0, generated = 0;
            foreach (var p in world.Players)
            {
                if (HasValues(p)) { fromCsv++; continue; }
                Generate(p, seed, p.ClubId.HasValue ? world.GetClub(p.ClubId.Value)?.Country : null);
                generated++;
            }
            if (!log) return;
            GameLog.Sub("Gizli nitelikler (FM: Consistency, Important Matches, Injury Proneness, Versatility, Dirtiness; kişilik: Adaptability, Ambition, Controversy, Loyalty, Pressure, Professionalism, Sportsmanship, Temperament)");
            GameLog.Line(generated == 0
                ? $"{fromCsv} oyuncunun gizli nitelikleri CSV'den okundu. Ekranda görünmezler; maç/sakatlık/transfer/moral sistemleri kullanacak."
                : $"{fromCsv} oyuncu CSV'den, {generated} oyuncuya üretildi (CSV'de sütun yoktu/boştu; seed {seed}). Kalıcı olması için: SuperLig.Console csv-turet");
            var all = world.Players.ToList();
            GameLog.Line("Ortalama (1–20): " + string.Join(" · ", HiddenInfo.All.Select(h => $"{HiddenInfo.Name(h)} {all.Average(p => p.Hidden.Fm(h)):0.0}")));
            var sample = all.OrderByDescending(p => p.Ovr).Take(6)
                .Select(p => new[] { p.Name, p.Age.ToString() }.Concat(HiddenInfo.All.Select(h => p.Hidden.Fm(h).ToString())).ToArray());
            GameLog.Table(new[] { "Oyuncu", "Yaş" }.Concat(HiddenInfo.All.Select(Abbrev)).ToArray(), sample,
                          new[] { false, true }.Concat(HiddenInfo.All.Select(_ => true)).ToArray());
        }

        private static string Abbrev(HiddenAttr h) => h switch
        {
            HiddenAttr.Consistency => "Cons", HiddenAttr.ImportantMatches => "ImpM", HiddenAttr.InjuryProneness => "Inj", HiddenAttr.Versatility => "Vers",
            HiddenAttr.Dirtiness => "Dirt", HiddenAttr.Adaptability => "Adap", HiddenAttr.Ambition => "Amb", HiddenAttr.Controversy => "Cont",
            HiddenAttr.Loyalty => "Loy", HiddenAttr.Pressure => "Pres", HiddenAttr.Professionalism => "Prof", HiddenAttr.Sportsmanship => "Spor",
            _ => "Temp"
        };

        private static int To99(double v) => (int)Math.Round(v < 1 ? 1 : v > 99 ? 99 : v, MidpointRounding.AwayFromZero);
    }
}
