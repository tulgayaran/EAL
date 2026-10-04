using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// Forma numaraları. Draft kapanınca (ve eski kayıt yüklenince) her Süper Lig kulübüne verilir: Quick Pick ilk 11'i klasik numaraları alır
    /// (1 kaleci · 2 sağ bek · 3 sol bek · 4 DM/stoper · 5–6 stoperler · 7 sağ kanat · 8 orta · 9 forvet · 10 hücum ortası · 11 sol kanat), kalanlar
    /// OVR sırasıyla 12'den başlar. Sonradan gelen oyuncu ilk boş numarayı alır; numara sezon boyunca değişmez.
    /// </summary>
    public static class SquadNumbers
    {
        private static readonly Dictionary<string, int[]> Classic = new Dictionary<string, int[]>
        {
            ["GK"] = new[] { 1 }, ["DR"] = new[] { 2 }, ["WBR"] = new[] { 2 }, ["DL"] = new[] { 3 }, ["WBL"] = new[] { 3 },
            ["DMC"] = new[] { 4, 6 }, ["DML"] = new[] { 6, 4 }, ["DMR"] = new[] { 4, 6 }, ["DC"] = new[] { 5, 4 }, ["DCR"] = new[] { 5, 4 }, ["DCL"] = new[] { 6, 5 },
            ["WR"] = new[] { 7 }, ["MR"] = new[] { 7 }, ["MC"] = new[] { 8, 6 }, ["MCR"] = new[] { 8, 4 }, ["MCL"] = new[] { 6, 8 },
            ["STC"] = new[] { 9 }, ["STR"] = new[] { 9, 7 }, ["STL"] = new[] { 10, 11 }, ["AMC"] = new[] { 10 }, ["AMCR"] = new[] { 10, 7 }, ["AMCL"] = new[] { 10, 11 },
            ["WL"] = new[] { 11 }, ["ML"] = new[] { 11 },
        };

        /// <summary>Kulübün numarasız oyuncularına numara verir (force: hepsini yeniden dağıtır).</summary>
        public static void Assign(World world, Club club, bool force = false)
        {
            var players = world.PlayersOf(club).ToList();
            if (players.Count == 0) return;
            if (force) foreach (var p in players) p.Number = 0;
            var used = new HashSet<int>(players.Where(p => p.Number > 0).Select(p => p.Number));
            if (players.All(p => p.Number > 0)) return;
            var lineup = Lineup.AutoPick(world, club);
            foreach (var kv in lineup.Slots.OrderBy(k => Lineup.Order(k.Value)))
            {
                if (!Lineup.IsPitchCode(kv.Value)) continue;
                var p = players.FirstOrDefault(x => x.Id == kv.Key); if (p == null || p.Number > 0) continue;
                if (Classic.TryGetValue(kv.Value, out var prefs)) foreach (int n in prefs) if (!used.Contains(n)) { p.Number = n; used.Add(n); break; }
            }
            foreach (var p in players.Where(x => x.Number == 0).OrderByDescending(x => x.IsGoalkeeper ? 0 : 1).ThenByDescending(x => x.Ovr))
            {
                // yedek kaleci 12 ya da ilk boş 1–11 dışı
                p.Number = NextFree(used, p.IsGoalkeeper ? 12 : 12); used.Add(p.Number);
            }
        }

        /// <summary>Kadroya katılan oyuncu: ilk boş numara (12'den; 1–11 boşsa mevkisine uyanı).</summary>
        public static void AssignOne(World world, Club club, Player p)
        {
            var used = new HashSet<int>(world.PlayersOf(club).Where(x => x != p && x.Number > 0).Select(x => x.Number));
            p.Number = NextFree(used, 12);
            foreach (int n in new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 }) if (!used.Contains(n) && Fits(p, n)) { p.Number = n; break; }
        }

        private static bool Fits(Player p, int n) => n == 1 ? p.IsGoalkeeper : !p.IsGoalkeeper;
        private static int NextFree(HashSet<int> used, int from) { int n = from; while (used.Contains(n)) n++; return n; }
    }
}
