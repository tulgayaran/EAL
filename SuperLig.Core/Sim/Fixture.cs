using System;
using System.Collections.Generic;
using System.Linq;

namespace SuperLig.Core.Sim
{
    /// <summary>Lig fikstürü: 20 takım, çift devreli, 38 tur (round-robin, Berger tablosu).</summary>
    public sealed class Fixture
    {
        public List<Match> Matches { get; } = new List<Match>();

        public IEnumerable<Match> Round(int round) => Matches.Where(m => m.Round == round);
        public IEnumerable<Match> Of(int clubId) => Matches.Where(m => m.HomeClubId == clubId || m.AwayClubId == clubId);
        public int RoundCount => Matches.Count == 0 ? 0 : Matches.Max(m => m.Round);

        /// <summary>
        /// Çift devreli fikstür üretir. Sıra seed ile karıştırılır; ikinci devre ilkin ev/deplasman tersidir.
        /// Tarihler <paramref name="firstMatchDay"/>'den itibaren haftalık (cumartesi).
        /// </summary>
        public static Fixture Generate(IList<int> clubIds, Random rng, DateTime firstMatchDay)
        {
            int n = clubIds.Count;
            if (n % 2 != 0) throw new ArgumentException("takım sayısı çift olmalı");
            var ids = clubIds.OrderBy(_ => rng.Next()).ToList();
            var f = new Fixture();
            int rounds = n - 1;
            var rot = ids.Skip(1).ToList();    // ilk takım sabit, diğerleri döner
            for (int r = 0; r < rounds; r++)
            {
                var order = new List<int> { ids[0] }; order.AddRange(rot);
                for (int i = 0; i < n / 2; i++)
                {
                    int a = order[i], b = order[n - 1 - i];
                    bool swap = (r % 2 == 1) ^ (i == 0 && r % 2 == 0);   // ev/deplasman dengesi
                    int home = swap ? b : a, away = swap ? a : b;
                    f.Matches.Add(new Match { Round = r + 1, HomeClubId = home, AwayClubId = away, Date = firstMatchDay.AddDays(7 * r) });
                    f.Matches.Add(new Match { Round = r + 1 + rounds, HomeClubId = away, AwayClubId = home, Date = firstMatchDay.AddDays(7 * (r + rounds) + 14) }); // devre arası ~2 hafta
                }
                // döndür
                rot.Insert(0, rot[rot.Count - 1]); rot.RemoveAt(rot.Count - 1);
            }
            f.Matches.Sort((x, y) => x.Round != y.Round ? x.Round.CompareTo(y.Round) : x.HomeClubId.CompareTo(y.HomeClubId));
            return f;
        }
    }

    public sealed class Match
    {
        public int Round { get; set; }
        public DateTime Date { get; set; }
        public int HomeClubId { get; set; }
        public int AwayClubId { get; set; }
        public bool Played { get; set; }
        public int HomeGoals { get; set; }
        public int AwayGoals { get; set; }
        public override string ToString() => $"R{Round} {Date:dd.MM} {HomeClubId} v {AwayClubId}" + (Played ? $" {HomeGoals}-{AwayGoals}" : "");
    }
}
