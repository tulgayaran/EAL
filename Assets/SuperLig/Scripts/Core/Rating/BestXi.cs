using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;

namespace SuperLig.Core.Rating
{
    /// <summary>
    /// Best XI (Squad › Squad Planner): seçilen hazır dizilişin 11 yerine kadrodan, YERDEKİ YILDIZ TOPLAMINI en büyük yapan oyuncu dağılımı. Yerdeki yıldız = PositionFit.StarsAtSlot
    /// (yerin ağırlıklarıyla OVR − aşinalık cezası → yıldız; forvet yeri ST / CF'nin yükseği, kanat bek yerinde kanat bek puanı). Quick Pick (Lineup.AutoPick) yerleri sırayla doldurur ve iki yerde de en iyi olan
    /// oyuncuyu ilk gelen yere verir; burada 11 yer × kadro bir ATAMA problemi olarak bütünüyle çözülür (Macar algoritması — her dallanma örtük olarak denenir, en iyi toplam kesin bulunur):
    /// ölçüt önce yıldız toplamı, eşitlikte yerdeki OVR toplamı. Kaleci yerine yalnız kaleci, saha yerine yalnız saha oyuncusu (kaleci yoksa en az cezalı saha oyuncusu). Herkes hesaba girer
    /// (sakat ve cezalı da — plan görünümü; Tactics'e yazarken yalnız oynayabilenler). Her oyuncu için "o olmazsa": oyuncu çıkarılıp yeniden çözülür, değişen yerler kaydedilir (yerine kim gelir,
    /// kim kayar). Deterministiktir (havuz kimlik sırasıyla).
    /// </summary>
    public static class BestXi
    {
        public sealed class Pick
        {
            public string Slot; public PitchSlot PitchSlot; public Player Player; public int Ovr; public double Stars; public Position Pos; public Familiarity Fam;
            /// <summary>Bu oyuncu olmazsa yeniden çözülen 11'de değişen yerler: (yer, yeni oyuncu — null = boş).</summary>
            public List<(string slot, Player player)> IfOut = new List<(string, Player)>();
        }
        public sealed class Result
        {
            public string Formation; public List<Pick> Picks = new List<Pick>();
            public double TotalStars; public int TotalOvr; public int Filled;
            /// <summary>11 dışında kalanlar: dizilişin yerlerindeki en iyi yıldızına göre azalan (yer: en iyi olduğu yer).</summary>
            public List<(Player player, string slot, double stars)> Rest = new List<(Player, string, double)>();
            public double AverageStars => Filled == 0 ? 0 : TotalStars / Filled;
        }

        /// <summary>Oyuncunun yerdeki puanı: yıldız × 1000 + yerdeki OVR (önce yıldız, eşitlikte OVR); kaleci ↔ saha uyumsuzsa yasak (−1).
        /// ovrAt verilirse yerdeki OVR'ı o hesaplar (Lineup.AutoPick: kondisyon cezası ve yapay zekânın algı sapması) — yıldız yuvarlanmış değerden, kesir eşitlik bozucu.</summary>
        public static double Score(Player p, PitchSlot slot) => Score(p, slot, null);
        public static double Score(Player p, PitchSlot slot, Func<Player, PitchSlot, double> ovrAt)
        {
            if (p == null || slot == null || slot.IsGk != p.IsGoalkeeper) return -1;
            double ovr = ovrAt != null ? ovrAt(p, slot) : PositionFit.BestAtSlot(p, slot).ovr;
            int o = (int)Math.Round(Math.Max(1, Math.Min(99, ovr)));
            return StarRating.FromOvr(o) * 1000 + Math.Max(0, Math.Min(99, ovr));
        }

        public static Result Solve(IEnumerable<Player> players, string formation, bool withCover = true) => Solve(players, formation, null, withCover);
        /// <summary>ovrAt: yerdeki algılanan OVR (null = gerçek, PositionFit.BestAtSlot). Sonuçtaki yıldız ve OVR hep gerçek değerlerdir.</summary>
        /// <param name="customCodes">Verilirse hazır diziliş yerine bu yerler çözülür (kulübün kayıtlı özel dizilişi).</param>
        public static Result Solve(IEnumerable<Player> players, string formation, Func<Player, PitchSlot, double> ovrAt, bool withCover, string[] customCodes = null)
        {
            var pool = players.Where(p => p != null).OrderBy(p => p.Id).ToList();
            var codes = customCodes ?? Lineup.FormationSlots(formation);
            var slots = codes.Select(Lineup.Slot).Where(s => s != null).ToList();
            var res = new Result { Formation = Lineup.Formations.Any(f => string.Equals(f.name, formation, StringComparison.OrdinalIgnoreCase)) ? Lineup.Formations.First(f => string.Equals(f.name, formation, StringComparison.OrdinalIgnoreCase)).name : Lineup.DefaultFormation };
            var assign = Assign(pool, slots, ovrAt);
            var inXi = new HashSet<int>();
            for (int i = 0; i < slots.Count; i++)
            {
                var pk = new Pick { Slot = slots[i].Code, PitchSlot = slots[i] };
                var p = assign[i];
                if (p != null)
                {
                    var (pos, ovr) = PositionFit.BestAtSlot(p, slots[i]);
                    pk.Player = p; pk.Pos = pos; pk.Ovr = ovr; pk.Stars = StarRating.FromOvr(ovr); pk.Fam = PositionFit.FamiliarityAtSlot(p, slots[i]);
                    res.TotalStars += pk.Stars; res.TotalOvr += ovr; res.Filled++; inXi.Add(p.Id);
                }
                res.Picks.Add(pk);
            }
            foreach (var p in pool.Where(p => !inXi.Contains(p.Id)))
            {
                string best = null; double bs = -1;
                foreach (var s in slots) { double sc = Score(p, s); if (sc > bs) { bs = sc; best = s.Code; } }
                if (best != null) res.Rest.Add((p, best, StarRating.FromOvr(PositionFit.BestAtSlot(p, best).ovr)));
            }
            res.Rest = res.Rest.OrderByDescending(x => x.stars).ThenByDescending(x => PositionFit.BestAtSlot(x.player, x.slot).ovr).ThenBy(x => x.player.Name).ToList();
            if (withCover)
            {
                foreach (var pk in res.Picks)
                {
                    if (pk.Player == null) continue;
                    var without = Assign(pool.Where(p => p.Id != pk.Player.Id).ToList(), slots, ovrAt);
                    for (int i = 0; i < slots.Count; i++)
                    {
                        var before = assign[i]; var after = without[i];
                        if ((before?.Id ?? -1) != (after?.Id ?? -1)) pk.IfOut.Add((slots[i].Code, after));
                    }
                }
            }
            return res;
        }

        /// <summary>Tactics'e yazılacak yedekler (en çok 9): 11 dışında kalan oynayabilenlerden önce bir kaleci (11'de kaleci varsa ve başka kaleci varsa), sonra OVR'a göre (Lineup.AutoPick'in yedek kuralı).</summary>
        public static List<Player> Bench(Result r, IEnumerable<Player> pool)
        {
            var xi = new HashSet<int>(r.Picks.Where(p => p.Player != null).Select(p => p.Player.Id));
            var rest = pool.Where(p => p != null && p.Available && !xi.Contains(p.Id)).ToList();
            var bench = new List<Player>();
            var gk = rest.Where(p => p.IsGoalkeeper).OrderByDescending(p => p.Ovr).FirstOrDefault();
            if (gk != null) bench.Add(gk);
            foreach (var p in rest.OrderByDescending(p => p.Ovr).ThenBy(p => p.Name)) { if (bench.Count >= Lineup.BenchSize) break; if (!bench.Contains(p)) bench.Add(p); }
            return bench;
        }

        /// <summary>Atama: her yere en çok bir oyuncu, her oyuncu en çok bir yere, toplam puan en büyük (Macar algoritması, en küçük maliyet biçiminde). Oyuncu yetmezse kalan yerler boş.</summary>
        private static Player[] Assign(List<Player> pool, List<PitchSlot> slots, Func<Player, PitchSlot, double> ovrAt)
        {
            int n = slots.Count, m = pool.Count;
            var result = new Player[n];
            if (n == 0 || m == 0) return result;
            int cols = Math.Max(n, m);   // oyuncu yetmezse kukla sütunlar (boş yer)
            const double Forbidden = 1e6, Dummy = 2e6, Base = 6000;   // gerçek maliyet 6000 − puan (puan ≤ 5099): hep Forbidden'dan küçük; kukla en pahalı
            var cost = new double[n, cols];
            for (int i = 0; i < n; i++)
                for (int j = 0; j < cols; j++)
                {
                    if (j >= m) { cost[i, j] = Dummy; continue; }
                    double sc = Score(pool[j], slots[i], ovrAt);
                    cost[i, j] = sc < 0 ? Forbidden : Base - sc;
                }
            var row = Hungarian(cost, n, cols);
            for (int i = 0; i < n; i++) if (row[i] >= 0 && row[i] < m && cost[i, row[i]] < Dummy) result[i] = pool[row[i]];
            return result;
        }

        /// <summary>Macar algoritması (Kuhn–Munkres, potansiyellerle; n ≤ m): satır i → sütun. O(n²·m).</summary>
        private static int[] Hungarian(double[,] a, int n, int m)
        {
            const double Inf = double.MaxValue / 4;
            var u = new double[n + 1]; var v = new double[m + 1]; var p = new int[m + 1]; var way = new int[m + 1];
            for (int i = 1; i <= n; i++)
            {
                p[0] = i; int j0 = 0;
                var minv = new double[m + 1]; for (int j = 0; j <= m; j++) minv[j] = Inf;
                var used = new bool[m + 1];
                do
                {
                    used[j0] = true; int i0 = p[j0]; double delta = Inf; int j1 = 0;
                    for (int j = 1; j <= m; j++)
                    {
                        if (used[j]) continue;
                        double cur = a[i0 - 1, j - 1] - u[i0] - v[j];
                        if (cur < minv[j]) { minv[j] = cur; way[j] = j0; }
                        if (minv[j] < delta) { delta = minv[j]; j1 = j; }
                    }
                    for (int j = 0; j <= m; j++) { if (used[j]) { u[p[j]] += delta; v[j] -= delta; } else minv[j] -= delta; }
                    j0 = j1;
                } while (p[j0] != 0);
                do { int j1 = way[j0]; p[j0] = p[j1]; j0 = j1; } while (j0 != 0);
            }
            var ans = new int[n]; for (int i = 0; i < n; i++) ans[i] = -1;
            for (int j = 1; j <= m; j++) if (p[j] > 0) ans[p[j] - 1] = j - 1;
            return ans;
        }
    }
}
