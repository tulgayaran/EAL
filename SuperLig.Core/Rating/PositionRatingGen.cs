using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Rating
{
    /// <summary>
    /// MEVKİ PUANLARI (1–20). Oyuncunun mevki puanları FM27 verisinden gelir (oyun dosyasının Positions_FM sütunu: FM'in mevki yatkınlıkları, oyunun mevki kodlarıyla —
    /// "CB:20;LB:17;CDM:13;WBL:15"; Parse okur; WBL / WBR kanat bek puanıdır) ve olduğu gibi kullanılır. Kademeler FM27'nin eşikleriyledir (PositionFit.Of). Bu sınıfın üretim kuralları yedek yoldur: dosyada mevki puanı olmayan oyuncuya uygulanır (AssignMissing).
    /// ÜRETİM — ana mevki 20; ikincil mevkiler (AltPositions) 15–17 (accomplished);
    /// TOPLAM mevki sayısı (ana + ikincil + ekler; puansız mevkiler sayılmaz) oyuncu başına dağılımdan çekilir (TotalDist: 2 → %8, 3 → %36, 4 → %34, 5 → %14, 6 → %6, 7 → %2;
    /// Versatility 15+ → +1, 6 ve altı → −1) — çoğu oyuncu 3–4 mevki, 5 az, 6 daha az, 7 çok az; ekler = toplam − eldeki mevkiler (oyuncunun 4 mevkisi varsa ek gelmeyebilir).
    /// Ekler: oynadığı mevkilere mevki HARİTASINDA BİTİŞİK olanlar (PositionFit.MapNeighbours: krokide yan yana / alt alta hücreler + aynalar; çapraz atlama yok — RW'den ST'ye ancak CAM üzerinden,
    /// RB'den CDM'ye CB üzerinden) 12–14 (competent); oyuncuların yarısında eklerden biri seçilmiş bir ekin bitişiğinden 9–11 (unconvincing). Böylece oynanan mevkiler krokide hep bitişik bir bölgedir;
    /// İkincil mevki ana mevkiye bitişik değilse aradaki hücreler köprü olarak eklenir (Connect: uygun hücre competent 12–14, uygun olmayan unconvincing 9–11), bağı kopuk üretilmiş ek silinir.
    /// Uygunluk: mevkinin anahtar niteliklerinden 2'den fazlası kırmızıysa (&lt;10) o mevki verilmez (Eligible) — stoper nitelikli bir oyuncu forvet almaz. Kaleci ek mevki almaz, saha oyuncusu kaleci olmaz.
    /// Kanat tutarlılığı: ek kanat mevkileri oyuncunun KENDİ kanadında kalır (solda oynayan M (L) competent iken AM (R) competent çıkmaz) — kanadı, oynadığı mevkilerin kanatları belirler;
    /// hiç kanadı olmayan orta oyuncuda tercih ayağı seçer (sol ayak → sol). Kanat oyuncusunun karşı kanattaki aynası (RM → LM) komşu olarak gelebilir (iki kanadı da oynar), ama iki adım
    /// uzaktan karşı kanat verilmez.
    /// Oyuncu numarası + seed ile deterministik. Bireysel antrenmanla öğrenilen mevki bölgeye bitişik değilse aradaki hücreler köprü olur (Bridge; Sim.IndividualTraining); oyuncunun öteki mevki puanlarına dokunulmaz.
    /// </summary>
    public static class PositionRatingGen
    {
        public const string CsvColumn = "Positions_FM";

        public static void Generate(Player p, int seed)
        {
            p.PositionRatings.Clear();
            p.PositionRatings[p.Position] = 20;
            var rng = new Random(unchecked(seed * 13 + p.Id * 7 + 5));
            foreach (var a in p.AltPositions.ToList()) if (a != p.Position) p.PositionRatings[a] = PositionFit.AccomplishedMin + rng.Next(3);
            if (p.IsGoalkeeper) return;

            var owned = new HashSet<Position>(p.AltPositions) { p.Position };
            var all = ((Position[])Enum.GetValues(typeof(Position))).Where(x => x != Position.GK && x != Position.CF).ToList();   // CF ayrı mevki değil (ST ile bir)
            // Kanat tutarlılığı: oyuncunun kanatları (oynadığı mevkilerden; yoksa tercih ayağı) — ek kanat mevkileri bu kanatta kalır, aynası (RM ↔ LM) yalnızca komşu adımında
            var sides = new HashSet<int>(owned.Select(Side).Where(sd => sd != 0));
            if (sides.Count == 0) sides.Add(p.PreferredFoot == Foot.Left ? -1 : 1);
            var strong = new HashSet<Position>(owned);   // ayna kuralı yalnız güçlü mevkilere (ana + ikincil) bakar: köprü hücresinin aynası verilmez
            bool SideOk(Position x, bool mirrorOk) => Side(x) == 0 || sides.Contains(Side(x)) || (mirrorOk && strong.Contains(Mirror(x)));
            // Uygunluk kuralı: mevkinin anahtar niteliklerinden (OVR ağırlığı olanlar) 2'den fazlası kırmızıysa (<10) o mevki bu oyuncuya verilmez
            // İkinciller ana mevkiye haritada bağlı değilse köprü hücreler eklenir (ST + CM → CAM); köprüler toplam sayıdan düşer
            int bridges = Connect(p);
            owned = new HashSet<Position>(p.PositionRatings.Keys);
            var first = all.Where(x => !owned.Contains(x) && SideOk(x, true) && Eligible(p, x) && owned.Any(o => PositionFit.AreMapNeighbours(o, x))).OrderBy(_ => rng.Next()).ToList();

            int v = p.Hidden[HiddenAttr.Versatility] == 0 ? 10 : p.Hidden.Fm(HiddenAttr.Versatility);
            int total = DrawTotal(rng);                    // toplam mevki sayısı (ana + ikincil + köprüler + ekler)
            if (v >= 15) total = Math.Min(MaxTotal, total + 1); else if (v <= 6) total = Math.Max(MinTotal, total - 1);
            int ownedCount = owned.Select(x => x == Position.CF ? Position.ST : x).Distinct().Count();
            int n = Math.Max(0, total - ownedCount);       // ek mevki sayısı
            if (n == 0) return;
            int bonus = v >= 15 ? 1 : 0;
            int far = first.Count > 0 && n >= 2 ? rng.Next(2) : 0;   // yarı yarıya: ek mevkilerden biri seçilmiş bir ekin bitişiğinden (unconvincing) — renk çeşitliliği
            int near = n - far;
            var picked = new List<Position>();
            foreach (var x in first) { if (near <= 0) break; p.PositionRatings[x] = Math.Min(PositionFit.AccomplishedMin - 1, PositionFit.CompetentMin + rng.Next(3) + bonus); picked.Add(x); near--; }
            if (far > 0 && picked.Count > 0)
            {   // iki adım uzaktaki ek: seçilmiş bir ekin haritada bitişiği (bölge kopmaz), kendi kanadında, uygun
                var second = all.Where(x => !p.PositionRatings.ContainsKey(x) && SideOk(x, false) && Eligible(p, x) && picked.Any(f => PositionFit.AreMapNeighbours(f, x))).OrderBy(_ => rng.Next()).ToList();
                if (second.Count > 0) p.PositionRatings[second[0]] = PositionFit.UnconvincingMin + rng.Next(3);
            }
        }

        /// <summary>Oynanan mevkiler krokide bitişik bir bölge olsun (yedek üretim — Generate; eski kayıt): ana mevkiden harita komşuluğuyla ulaşılamayan mevkilerden güçlü olanlara (≥ 15: ikincil) en kısa yol
        /// üzerindeki hücreler köprü olarak eklenir, zayıf olanlar (üretilmiş ekler) silinir. Döndürdüğü sayı eklenen köprü. Dosyadan gelen (FM27) mevki puanlarına uygulanmaz; mevki öğrenmede Bridge kullanılır.</summary>
        public static int Connect(Player p)
        {
            if (p.IsGoalkeeper || p.PositionRatings.Count <= 1) return 0;
            int added = 0;
            var reach = Reach(p);
            foreach (var strong in p.PositionRatings.Where(kv => kv.Value >= PositionFit.AccomplishedMin && kv.Key != Position.GK).OrderByDescending(kv => kv.Value).Select(kv => MapCell(kv.Key)).Distinct().ToList())
            {
                if (reach.Contains(strong)) continue;
                added += AddBridge(p, reach, strong);
                reach = Reach(p);
            }
            foreach (var weak in p.PositionRatings.Where(kv => kv.Value < PositionFit.AccomplishedMin && kv.Key != Position.GK && !reach.Contains(MapCell(kv.Key))).Select(kv => kv.Key).ToList()) p.PositionRatings.Remove(weak);
            return added;
        }

        /// <summary>Öğrenilen mevkinin köprüsü (Sim.IndividualTraining): öğrenilen mevki, ana mevkiden harita komşuluğuyla ulaşılan bölgeye bitişik değilse aradaki en kısa yolun hücreleri eklenir
        /// (uygun hücre competent 12–14, uygun olmayan unconvincing 9–11; oyuncu + mevkiden deterministik). Oyuncunun öteki mevki puanlarına dokunmaz: puan silinmez, değişmez, başka mevki için köprü kurulmaz.
        /// Döndürdüğü sayı eklenen köprü.</summary>
        public static int Bridge(Player p, Position learned)
        {
            if (p.IsGoalkeeper || learned == Position.GK) return 0;
            var reach = Reach(p); var target = MapCell(learned);
            return reach.Contains(target) ? 0 : AddBridge(p, reach, target);
        }

        private static Position MapCell(Position x) => x == Position.CF ? Position.ST : x;

        /// <summary>Ana mevkiden, oyuncunun puanı olan hücreler üzerinden harita komşuluğuyla ulaşılan bölge.</summary>
        private static HashSet<Position> Reach(Player p)
        {
            var present = new HashSet<Position>(p.PositionRatings.Keys.Where(k => k != Position.GK).Select(MapCell));
            var seen = new HashSet<Position> { MapCell(p.Position) }; var q = new Queue<Position>(seen);
            while (q.Count > 0) { var x = q.Dequeue(); foreach (var y in PositionFit.MapNeighboursOf(x)) if (present.Contains(y) && seen.Add(y)) q.Enqueue(y); }
            return seen;
        }

        /// <summary>Bölgeden hedefe en kısa yol (BFS, bütün saha hücreleri); aradaki puansız hücreler eklenir. Döndürdüğü sayı eklenen hücre.</summary>
        private static int AddBridge(Player p, HashSet<Position> reach, Position target)
        {
            var prev = new Dictionary<Position, Position>(); var q = new Queue<Position>(); foreach (var r in reach) { prev[r] = r; q.Enqueue(r); }
            while (q.Count > 0 && !prev.ContainsKey(target)) { var x = q.Dequeue(); foreach (var y in PositionFit.MapNeighboursOf(x)) if (!prev.ContainsKey(y)) { prev[y] = x; q.Enqueue(y); } }
            if (!prev.ContainsKey(target)) return 0;
            int added = 0;
            for (var x = prev[target]; !reach.Contains(x); x = prev[x])
                if (!p.PositionRatings.ContainsKey(x)) { p.PositionRatings[x] = (Eligible(p, x) ? PositionFit.CompetentMin : PositionFit.UnconvincingMin) + (p.Id + (int)x) % 3; added++; }
            return added;
        }

        /// <summary>Bütün oyunculara Connect (kayıt / CSV yüklenirken; idempotent): dönen değer değişen oyuncu sayısı.</summary>
        public static int ApplyConnectivity(World world)
        {
            int n = 0;
            foreach (var p in world.Players) { int before = p.PositionRatings.Count; int added = Connect(p); if (added > 0 || p.PositionRatings.Count != before) n++; }
            return n;
        }

        /// <summary>Kanat: −1 sol (LB/LM/LW), +1 sağ (RB/RM/RW), 0 orta.</summary>
        public static int Side(Position pos) => pos == Position.LB || pos == Position.LM || pos == Position.LW ? -1 : pos == Position.RB || pos == Position.RM || pos == Position.RW ? 1 : 0;
        public static Position Mirror(Position pos) => pos switch { Position.LB => Position.RB, Position.RB => Position.LB, Position.LM => Position.RM, Position.RM => Position.LM, Position.LW => Position.RW, Position.RW => Position.LW, _ => pos };

        /// <summary>Kanat kuralını çiğneyen oyuncu: üretilmiş ek kanat mevkisi (puan ≤ 14) kendi kanadında değil ve aynası değil.</summary>
        public static bool SideConsistent(Player p)
        {
            var owned = new HashSet<Position>(p.PositionRatings.Where(kv => kv.Value >= 15).Select(kv => kv.Key)) { p.Position };
            var sides = new HashSet<int>(owned.Select(Side).Where(sd => sd != 0));
            if (sides.Count == 0) sides.Add(p.PreferredFoot == Foot.Left ? -1 : 1);
            return p.PositionRatings.All(kv => kv.Value >= 15 || Side(kv.Key) == 0 || sides.Contains(Side(kv.Key)) || owned.Contains(Mirror(kv.Key)));
        }

        /// <summary>Herkesi yeniden üretir (kural değişikliği / eski kayıt): antrenmanla 20'ye çıkmış mevkiler korunur, diğer öğrenilmiş mevkiler accomplished kalır.</summary>
        public static int Regenerate(World world, int seed)
        {
            int n = 0;
            foreach (var p in world.Players)
            {
                var natural = p.PositionRatings.Where(kv => kv.Key != p.Position && kv.Value >= 20).Select(kv => kv.Key).ToList();
                Generate(p, seed);
                foreach (var pos in natural) p.SetPosRating(pos, 20);
                Connect(p);   // öğrenilmiş mevki bölgeye bağlı değilse köprü
                n++;
            }
            return n;
        }

        public const int MinTotal = 2, MaxTotal = 7;
        /// <summary>Toplam mevki sayısı dağılımı (yüzde): oyuncuların çoğu 3–4 mevkide oynar, 5 az, 6 daha az, 7 çok az. Versatility ±1 kaydırır.</summary>
        public static readonly (int total, int pct)[] TotalDist = { (2, 8), (3, 36), (4, 34), (5, 14), (6, 6), (7, 2) };
        private static int DrawTotal(Random rng) { int r = rng.Next(100), acc = 0; foreach (var (t, pct) in TotalDist) { acc += pct; if (r < acc) return t; } return 4; }

        public const int MaxRedKeyAttrs = 2;

        /// <summary>Mevki bu oyuncuya verilebilir mi: mevkinin anahtar niteliklerinden (OVR ağırlığı olanlar — oyuncu sayfasında çerçevelenenler) en çok MaxRedKeyAttrs tanesi kırmızı (&lt;10) olabilir.</summary>
        public static bool Eligible(Player p, Position pos)
        {
            int red = 0;
            foreach (var (a, _) in RatingCalculator.WeightsOf(pos)) if (p.Attributes.Fm(a) < 10 && ++red > MaxRedKeyAttrs) return false;
            return true;
        }

        public static int RedKeyAttrs(Player p, Position pos) { int red = 0; foreach (var (a, _) in RatingCalculator.WeightsOf(pos)) if (p.Attributes.Fm(a) < 10) red++; return red; }

        /// <summary>Kayıtlı puanlara uygunluk kuralını uygular (eski kayıt / kural değişikliği): üretilmiş ek mevkiler (puan ≤ 14) kuralı geçemiyorsa silinir; ana ve ikincil mevkiler (≥ 15) dokunulmaz.</summary>
        public static int ApplyEligibility(World world)
        {
            int removed = 0;
            foreach (var p in world.Players)
            {
                if (p.PositionRatings.Count == 0) continue;
                foreach (var pos in p.PositionRatings.Where(kv => kv.Key != p.Position && kv.Value <= 14 && !Eligible(p, kv.Key)).Select(kv => kv.Key).ToList()) { p.PositionRatings.Remove(pos); removed++; }
            }
            return removed;
        }

        /// <summary>Puanı olmayan (sözlüğü boş) oyunculara üretir.</summary>
        public static int AssignMissing(World world, int seed)
        {
            int n = 0;
            foreach (var p in world.Players) if (p.PositionRatings.Count == 0) { Generate(p, seed); n++; }
            return n;
        }

        /// <summary>Oyun dosyasındaki kanat bek girdilerinin kodları (FM27'nin WBR / WBL mevkileri; oyunun 12 mevkisinden biri değildir, Player.WingBackR / WingBackL'ye yazılır).</summary>
        public const string WingBackRightCode = "WBR", WingBackLeftCode = "WBL";

        public static string ToCsv(Player p) =>
            string.Join(";", p.PositionRatings.OrderByDescending(kv => kv.Value).ThenBy(kv => (int)kv.Key).Select(kv => $"{kv.Key}:{kv.Value.ToString(CultureInfo.InvariantCulture)}")
                .Concat(new[] { (WingBackRightCode, p.WingBackR), (WingBackLeftCode, p.WingBackL) }.Where(x => x.Item2 >= 2).Select(x => $"{x.Item1}:{x.Item2.ToString(CultureInfo.InvariantCulture)}")));

        /// <summary>"CB:20;LB:17;CDM:13;WBL:15" → sözlük (ve ≥ 15 olanlar ikincil mevki listesine) ve kanat bek puanları. Boş/bozuk ise false. Metni okunan oyuncunun kanat bek puanı
        /// veriden gelir: WBR / WBL girdisi yoksa 1'dir (FM'de puanı olmayan mevki); metni olmayan oyuncuda 0 kalır ve türetilir.</summary>
        public static bool Parse(Player p, string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            var parsed = new List<(Position pos, int r)>(); int wbR = 1, wbL = 1;
            foreach (var part in text.Split(';'))
            {
                var kv = part.Split(':'); if (kv.Length != 2) continue;
                if (!int.TryParse(kv[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int r)) continue;
                r = Math.Max(1, Math.Min(20, r));
                string code = kv[0].Trim();
                if (code.Equals(WingBackRightCode, StringComparison.OrdinalIgnoreCase)) { wbR = r; continue; }
                if (code.Equals(WingBackLeftCode, StringComparison.OrdinalIgnoreCase)) { wbL = r; continue; }
                if (!Enum.TryParse(code, true, out Position pos) && !PositionExtensions.TryParse(code, out pos)) continue;
                parsed.Add((pos, r));
            }
            if (parsed.Count == 0) return false;
            p.PositionRatings.Clear();
            p.PositionRatings[p.Position] = 20;
            foreach (var (pos, r) in parsed) if (pos != p.Position) p.SetPosRating(pos, r);
            p.WingBackR = p.IsGoalkeeper ? 1 : wbR; p.WingBackL = p.IsGoalkeeper ? 1 : wbL;
            return true;
        }

        /// <summary>Kademe adı (FM27): 18–20 natural · 15–17 accomplished · 12–14 competent · 9–11 unconvincing · 5–8 awkward · 1–4 ineffectual.</summary>
        public static string Level(int rating) => PositionFit.Label(PositionFit.Of(rating));
    }
}
