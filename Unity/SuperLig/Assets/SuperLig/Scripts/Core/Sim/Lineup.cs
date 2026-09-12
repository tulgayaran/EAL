using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// Kadro seçimi: 11 slot (etiketleri FM gibi: GK, DR, DCR, DCL, DL, MCR, MCL, AMR, AMC, AML, STC) + 9 yedek (S1…S9).
    /// İskelet: sabit 4-2-3-1 şablonu ve OVR'a göre otomatik seçim (Quick Pick). Tactics ekranı gelince formasyon/rol buradan yönetilir.
    /// </summary>
    public sealed class Lineup
    {
        public const int BenchSize = 9;

        /// <summary>Slot etiketi → tercih edilen mevkiler (sırayla; ilk uygun oyuncu alınır).</summary>
        public static readonly (string label, Position[] prefs)[] Template433 =
        {
            ("GK",  new[] { Position.GK }),
            ("DR",  new[] { Position.RB, Position.RM, Position.CB }),
            ("DCR", new[] { Position.CB, Position.CDM }),
            ("DCL", new[] { Position.CB, Position.LB, Position.CDM }),
            ("DL",  new[] { Position.LB, Position.LM, Position.CB }),
            ("MCR", new[] { Position.CDM, Position.CM }),
            ("MCL", new[] { Position.CM, Position.CDM, Position.CAM }),
            ("AMR", new[] { Position.RW, Position.RM, Position.CAM }),
            ("AMC", new[] { Position.CAM, Position.CM, Position.CF }),
            ("AML", new[] { Position.LW, Position.LM, Position.CAM }),
            ("STC", new[] { Position.ST, Position.CF, Position.CAM }),
        };

        /// <summary>playerId → slot etiketi ("GK", "DCR", "S1"…). Listede olmayanlar kadro dışı ("-").</summary>
        public Dictionary<int, string> Slots { get; } = new Dictionary<int, string>();

        public string SlotOf(int playerId) => Slots.TryGetValue(playerId, out var s) ? s : "-";
        public bool IsStarter(int playerId) => Slots.TryGetValue(playerId, out var s) && !s.StartsWith("S");

        /// <summary>Quick Pick: her slota, tercih sırasına göre oynayabilen en yüksek OVR'lı oyuncu; sonra 9 yedek OVR'a göre (en az 1 kaleci).</summary>
        public static Lineup AutoPick(World world, Club club)
        {
            var lineup = new Lineup();
            var pool = world.PlayersOf(club).Where(p => !p.Injured).ToList();
            var used = new HashSet<int>();
            foreach (var (label, prefs) in Template433)
            {
                Player pick = null;
                foreach (var pos in prefs)
                {
                    pick = pool.Where(p => !used.Contains(p.Id) && p.CanPlay(pos)).OrderByDescending(p => p.OvrAt(pos)).FirstOrDefault();
                    if (pick != null) break;
                }
                if (pick == null) pick = pool.Where(p => !used.Contains(p.Id) && (label == "GK") == p.IsGoalkeeper).OrderByDescending(p => p.Ovr).FirstOrDefault();
                if (pick == null) continue;
                used.Add(pick.Id); lineup.Slots[pick.Id] = label;
            }
            // Yedekler: bir kaleci + en iyi 8
            var bench = new List<Player>();
            var gk = pool.Where(p => !used.Contains(p.Id) && p.IsGoalkeeper).OrderByDescending(p => p.Ovr).FirstOrDefault();
            if (gk != null) { bench.Add(gk); used.Add(gk.Id); }
            bench.AddRange(pool.Where(p => !used.Contains(p.Id)).OrderByDescending(p => p.Ovr).Take(BenchSize - bench.Count));
            for (int i = 0; i < bench.Count; i++) lineup.Slots[bench[i].Id] = "S" + (i + 1);
            return lineup;
        }
    }
}
