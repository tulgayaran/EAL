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
    /// (sütunlar: Potansiyel, CA_Yildiz, PA_Yildiz — konsol: <c>SuperLig.Console csv-turet</c>); oyun başında CSV'den okunur.
    /// Ekranda gerçek PA değil, belirsizlik aralığı gösterilir (AssignUncertainty; CSV'deki PA_Yildiz gerçek değerdir).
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

        /// <summary>Potansiyeli olmayan oyunculara üretir, herkese gösterim belirsizliği atar; günlüğe kaynak ve örnek tablo yazar.</summary>
        public static void Assign(World world, int seed)
        {
            int fromCsv = world.Players.Count(p => p.Potential.HasValue), generated = 0;
            foreach (var p in world.Players)
            {
                if (p.Potential.HasValue) continue;
                p.Potential = Generate(p, seed);
                generated++;
            }
            foreach (var p in world.Players) AssignUncertainty(p, seed);

            GameLog.Sub("Potansiyel");
            GameLog.Line(fromCsv > 0
                ? $"{fromCsv} oyuncunun potansiyeli CSV'den okundu (sütun '{PlayerCsvLoader.PotentialColumn}'); {generated} oyuncuya üretildi (sütun boştu)."
                : $"CSV'de potansiyel sütunu yok — {generated} oyuncuya üretildi (seed {seed}). Kalıcı olması için: SuperLig.Console csv-turet");
            GameLog.Line("Gösterim: gerçek PA gizli; menajer alt–üst yıldız aralığı görür (alt sınıra kadar mavi, arası beyaz). Genişlik oyuncu başına rastgele: " +
                         "≤26 yaş ½–2★, 27–29 yaş 0–1★, 30+ kesin; gerçek değer aralığın içinde rastgele bir yerde (seed'e bağlı). " +
                         "Tavana çarpan aralık aşağı kayar; tam 5★ hiç gösterilmez (en fazla 4½ + ½ beyaz).");
            var sample = world.Players.Where(p => p.Age <= 21 && p.Ovr >= 70).OrderByDescending(p => p.Potential - p.Ovr).Take(8)
                .Select(p => new[] { p.Name, p.Age.ToString(), p.Ovr.ToString(), p.Potential.ToString(), StarRating.Text(p.CurrentStars), StarRating.Text(p.PotentialStars), RangeText(p) });
            GameLog.Table(new[] { "Oyuncu", "Yaş", "OVR", "Pot", "CA", "PA (gerçek)", "PA (gösterilen)" }, sample, new[] { false, true, true, true, false, false, false });
        }

        /// <summary>Gösterim aralığı: genişlik w (yarım adımlı), gerçek PA aralık içinde rastgele konumda; alt ≥ CA, üst ≤ 5; tam 5 gösterilmez.</summary>
        public static void AssignUncertainty(Player p, int seed)
        {
            var rng = new Random(unchecked(seed * 17 + p.Id * 3 + 101));
            double truth = p.PotentialStars, ca = p.CurrentStars;
            int maxHalf = p.Age >= 30 ? 0 : p.Age >= 27 ? 2 : 4;            // en fazla 0 / 1 / 2 yıldız genişlik
            int minHalf = p.Age >= 27 ? 0 : 1;                               // gençlerde en az ½
            int wHalf = maxHalf == 0 ? 0 : rng.Next(minHalf, maxHalf + 1);
            double w = wHalf * 0.5;
            double offset = wHalf == 0 ? 0 : rng.Next(0, wHalf + 1) * 0.5;   // gerçek değerin aralık içindeki yeri
            double low = truth - offset, high = low + w;
            if (high > 5.0) { double shift = high - 5.0; high = 5.0; low -= shift; }   // tavana çarpınca aralık aşağı kayar (genişlik korunur)
            if (low < ca) { low = ca; high = Math.Max(high, truth); }
            if (low > truth) low = truth;
            if (high < truth) high = truth;
            // Tam 5★ hiç gösterilmez: gerçek PA 5 olsa bile en fazla 4½ mavi + ½ beyaz (CA zaten 5 olan oyuncu hariç)
            if (high >= 5.0 && low >= 5.0) low = Math.Max(ca, 4.5);
            p.PaLow = low; p.PaHigh = high;
        }

        public static string RangeText(Player p)
        {
            var (lo, hi) = p.PotentialRange;
            return lo == hi ? StarRating.Text(lo) : $"{StarRating.Text(lo)} – {StarRating.Text(hi)}";
        }

        /// <summary>
        /// CSV'yi okuyup türetilmiş sütunları ekleyerek (varsa üzerine yazarak) yeni dosyaya yazar:
        /// Potansiyel / CA_Yildiz / PA_Yildiz, Tackling (1–99), üretilen 6 kaleci niteliği (1–99, yalnızca kalecilerde; bkz. GkAttributeGenerator),
        /// FM'in 13 gizli niteliği (1–99; bkz. HiddenAttributeGenerator) ve her görünür nitelik için FM ölçeği "&lt;bizim ad&gt;_20" (Attributes.ToFm).
        /// Mevcut potansiyel ve kaleci değerleri korunur (elle düzenlenmişse kaybolmasın); boş olanlar üretilir. Satır sayısı döner.
        /// </summary>
        public static int WriteCsv(string srcPath, string dstPath, int seed = CsvSeed)
        {
            // 1) Oyuncuları yükle (OVR/yaş için)
            var world = new World();
            PlayerCsvLoader.Load(world, CsvReader.ReadFile(srcPath));
            var byId = world.Players.ToDictionary(p => p.Id);
            foreach (var p in world.Players) if (!p.Potential.HasValue) p.Potential = Generate(p, seed);
            GkAttributeGenerator.Assign(world, seed, log: false);
            HiddenAttributeGenerator.Assign(world, seed, log: false);
            PositionRatingGen.AssignMissing(world, seed);   // Positions_FM: sütun varsa okunmuştur (elle düzenleme korunur), yoksa üretilir

            // 2) Satırları kopyala, üç sütunu ekle/güncelle
            var rows = CsvReader.ReadFile(srcPath).ToList();
            var header = rows[0].Select(h => h.Trim()).ToList();
            int iId = header.FindIndex(h => h.Equals("ID", StringComparison.OrdinalIgnoreCase));
            int Ensure(string name) { int i = header.FindIndex(h => h.Equals(name, StringComparison.OrdinalIgnoreCase)); if (i < 0) { header.Add(name); i = header.Count - 1; } return i; }
            // Eski türetilmiş sütunları at (ad değişti / birleşti): "<EA adı>_20" biçimindekiler
            var obsolete = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Heading Accuracy_20", "Def Awareness_20", "Standing Tackle_20", "Sliding Tackle_20",
                "Shot Power_20", "Volleys_20", "Curve_20", "Reactions_20", "Interceptions_20", "GK Diving_20" };   // alınmayan EA nitelikleri
            var removeIdx = header.Select((h, i) => (h, i)).Where(x => obsolete.Contains(x.h)).Select(x => x.i).OrderByDescending(i => i).ToList();
            int iPot = Ensure(PlayerCsvLoader.PotentialColumn), iCa = Ensure(PlayerCsvLoader.CaStarsColumn), iPa = Ensure(PlayerCsvLoader.PaStarsColumn);
            int iTck = Ensure("Tackling");   // 1–99: Standing + Sliding ortalaması (bizim tek nitelik)
            var gkCols = GkAttributeGenerator.Generated.Select(a => (a, idx: Ensure(PlayerCsvLoader.GeneratedGkColumn(a)))).ToArray();   // 1–99, yalnızca kaleci
            var fmCols = ((Attr[])Enum.GetValues(typeof(Attr))).Select(a => (a, idx: Ensure(AttrInfo.Name(a) + PlayerCsvLoader.FmSuffix))).ToArray();
            var hidCols = HiddenInfo.All.Select(h => (h, idx: Ensure(HiddenInfo.Name(h)))).ToArray();   // gizli nitelikler 1–99 (ekranda yok, _20 yazılmaz)
            var phCols = AttrInfo.Placeholder.Select(a => (a, idx: Ensure(AttrInfo.Name(a)))).ToArray();   // yer tutucu Mental nitelikleri 1–99 (şimdilik 1)
            int iPosR = Ensure(PositionRatingGen.CsvColumn);   // mevki puanları "CB:20;LB:17;CDM:13"

            var inv = CultureInfo.InvariantCulture;
            using var w = new StreamWriter(dstPath, false, new UTF8Encoding(true));
            IEnumerable<string> Strip(IList<string> f) { var l = f.ToList(); foreach (var i in removeIdx) if (i < l.Count) l.RemoveAt(i); return l; }
            w.WriteLine(string.Join(",", Strip(header).Select(Quote)));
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
                    f[iTck] = p.Attributes[Attr.Tackling].ToString(inv);
                    foreach (var (a, idx) in gkCols) f[idx] = p.IsGoalkeeper ? p.Attributes[a].ToString(inv) : "";
                    foreach (var (a, idx) in fmCols)
                        f[idx] = AttrInfo.IsGeneratedGkAttr(a) && !p.IsGoalkeeper ? "" : p.Attributes.Fm(a).ToString(inv);
                    foreach (var (h, idx) in hidCols) f[idx] = p.Hidden[h].ToString(inv);
                    foreach (var (a, idx) in phCols) f[idx] = p.Attributes[a].ToString(inv);
                    f[iPosR] = PositionRatingGen.ToCsv(p);
                }
                w.WriteLine(string.Join(",", Strip(f).Select(Quote)));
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
