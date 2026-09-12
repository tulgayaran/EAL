using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SuperLig.Core.Data;
using SuperLig.Core.Model;

namespace SuperLig.Core.Rating
{
    /// <summary>
    /// Gizli potansiyel (EA verisinde yok). KARAR (2026-09-12): bir kez üretilip CSV'ye yazılır
    /// (sütunlar: Potansiyel, CA_Yildiz, PA_Yildiz — konsol: <c>SuperLig.Console potansiyel-yaz</c>); oyun başında CSV'den okunur.
    /// Sütun yoksa ya da bir oyuncuda boşsa aynı formülle burada üretilir (yedek yol).
    ///
    /// Formül (ilk taslak, ayarlanacak) — yaşa göre büyüme aralığı [min,max], oyuncu id'sine bağlı deterministik rastgele:
    ///   17: +12…+20  18: +10…+18  19: +8…+16  20: +6…+13  21: +5…+11  22: +4…+9  23: +3…+7
    ///   24: +2…+5    25: +1…+3    26: +0…+2   27+: 0
    /// Potansiyel = min(94, OVR + büyüme). Gelişim motoru oyuncuyu bu tavana doğru götürür.
    /// </summary>
    public static class PotentialGenerator
    {
        /// <summary>CSV'ye yazarken kullanılan sabit tohum (herkes aynı potansiyelleri görsün).</summary>
        public const int CsvSeed = 2026;

        private static readonly (int age, int min, int max)[] Growth =
        {
            (17, 12, 20), (18, 10, 18), (19, 8, 16), (20, 6, 13), (21, 5, 11), (22, 4, 9), (23, 3, 7), (24, 2, 5), (25, 1, 3), (26, 0, 2)
        };

        public static int Generate(Player p, int seed)
        {
            var rng = new Random(unchecked(seed * 31 + p.Id));   // oyuncu başına deterministik
            var g = Growth.FirstOrDefault(x => x.age == Math.Max(17, p.Age));
            int growth = p.Age >= 27 ? 0 : rng.Next(g.min, g.max + 1);
            return Math.Min(94, p.Ovr + growth);   // tavan 94 (EA en yüksek 91)
        }

        /// <summary>Potansiyeli olmayan oyunculara üretir; günlüğe kaynak (CSV / üretim) ve örnek tablo yazar.</summary>
        public static void Assign(World world, int seed)
        {
            int fromCsv = world.Players.Count(p => p.Potential.HasValue), generated = 0;
            foreach (var p in world.Players)
            {
                if (p.Potential.HasValue) continue;
                p.Potential = Generate(p, seed);
                generated++;
            }
            GameLog.Sub("Potansiyel");
            GameLog.Line(fromCsv > 0
                ? $"{fromCsv} oyuncunun potansiyeli CSV'den okundu (sütun '{PlayerCsvLoader.PotentialColumn}'); {generated} oyuncuya üretildi (sütun boştu)."
                : $"CSV'de potansiyel sütunu yok — {generated} oyuncuya üretildi (seed {seed}). Kalıcı olması için: SuperLig.Console potansiyel-yaz");
            var sample = world.Players.Where(p => p.Age <= 21 && p.Ovr >= 70).OrderByDescending(p => p.Potential - p.Ovr).Take(8)
                .Select(p => new[] { p.Name, p.Age.ToString(), p.Ovr.ToString(), p.Potential.ToString(), StarRating.Text(p.CurrentStars), StarRating.Text(p.PotentialStars) });
            GameLog.Table(new[] { "Oyuncu", "Yaş", "OVR", "Pot", "CA", "PA" }, sample, new[] { false, true, true, true, false, false });
        }

        /// <summary>
        /// CSV'yi okuyup türetilmiş sütunları ekleyerek (varsa üzerine yazarak) yeni dosyaya yazar:
        /// Potansiyel / CA_Yildiz / PA_Yildiz ve her nitelik için FM ölçeği "&lt;ad&gt;_20" (Attributes.ToFm).
        /// Mevcut potansiyel değerleri korunur (elle düzenlenmişse kaybolmasın); boş olanlar üretilir. Satır sayısı döner.
        /// </summary>
        public static int WriteCsv(string srcPath, string dstPath, int seed = CsvSeed)
        {
            // 1) Oyuncuları yükle (OVR/yaş için)
            var world = new World();
            PlayerCsvLoader.Load(world, CsvReader.ReadFile(srcPath));
            var byId = world.Players.ToDictionary(p => p.Id);
            foreach (var p in world.Players) if (!p.Potential.HasValue) p.Potential = Generate(p, seed);

            // 2) Satırları kopyala, üç sütunu ekle/güncelle
            var rows = CsvReader.ReadFile(srcPath).ToList();
            var header = rows[0].Select(h => h.Trim()).ToList();
            int iId = header.FindIndex(h => h.Equals("ID", StringComparison.OrdinalIgnoreCase));
            int Ensure(string name) { int i = header.FindIndex(h => h.Equals(name, StringComparison.OrdinalIgnoreCase)); if (i < 0) { header.Add(name); i = header.Count - 1; } return i; }
            int iPot = Ensure(PlayerCsvLoader.PotentialColumn), iCa = Ensure(PlayerCsvLoader.CaStarsColumn), iPa = Ensure(PlayerCsvLoader.PaStarsColumn);
            var fmCols = PlayerCsvLoader.AttrColumns.Select(c => (c.a, idx: Ensure(c.col + PlayerCsvLoader.FmSuffix))).ToArray();

            var inv = CultureInfo.InvariantCulture;
            using var w = new StreamWriter(dstPath, false, new UTF8Encoding(true));
            w.WriteLine(string.Join(",", header.Select(Quote)));
            int n = 0;
            for (int r = 1; r < rows.Count; r++)
            {
                var f = rows[r].ToList();
                if (f.Count == 1 && string.IsNullOrWhiteSpace(f[0])) continue;
                while (f.Count < header.Count) f.Add("");
                if (iId >= 0 && int.TryParse(f[iId].Trim(), out var id) && byId.TryGetValue(id, out var p))
                {
                    f[iPot] = p.Potential.Value.ToString(inv);
                    f[iCa] = p.CurrentStars.ToString("0.0", inv);
                    f[iPa] = p.PotentialStars.ToString("0.0", inv);
                    foreach (var (a, idx) in fmCols) f[idx] = p.Attributes.Fm(a).ToString(inv);
                }
                w.WriteLine(string.Join(",", f.Select(Quote)));
                n++;
            }
            return n;
        }

        private static string Quote(string s)
        {
            s ??= "";
            return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }
    }
}
