using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// Hazırlık maçları (SCHEDULE › Fixtures › ARRANGE FRIENDLY). Menajer, karışık güçte 30 aday kulüp arasından ya da aramayla bütün kulüpler arasından (Eligible) birini ve
    /// serbest bir tarih seçer; maç fikstüre girer (Match.Competition = Friendly, Round 0), takvimde maç günü sayılır (o gün antrenman yok). Kurallar: rakip çağrılabilir olmalı
    /// (insan menajerin kulübü değil, 11'ini çıkarabiliyor; iki kulüp de tatilde değil — Sim.Holiday); tarih yarından itibaren ve sezon sonundan önce; iki kulübün de o gün maçı olmamalı; aynı sezonda aynı rakiple bir kez;
    /// kulüp başına en çok MaxPerSeason hazırlık maçı. Aday listesi güne göre sabit (seed = gün + kulüp) ve yalnızca ekranda üretilir — çekirdeğe yalnızca seçilen rakip gider.
    /// Ev/deplasman menajerin seçimi. Sonuç ve gelir maç motoruyla.
    /// </summary>
    public static class Friendlies
    {
        public const int Candidates = 30;
        public const int MaxPerSeason = 12;
        public const int WindowDays = 90;   // ekranda sunulan tarih penceresi (yarından itibaren)
        public const int AssistantMax = 4;               // yardımcı antrenörün sezon öncesi ayarlayacağı en çok maç
        public const int AssistantMinDaysBeforeSeason = 7;   // ilk lig maçına bundan az kaldıysa soru sorulmaz

        /// <summary>Yardımcı antrenör sezon öncesini doldurur: bugün+3'ten ilk lig maçının 3 gün öncesine kadar 7 gün arayla en çok AssistantMax maç; rakipler aday listesinden,
        /// zayıftan güçlüye (kamp mantığı); ev/deplasman sırayla, ilki evde. Uygun olmayan tarih/rakip atlanır.</summary>
        public static List<Match> AssistantPreSeason(World world, Club mine, int seed)
        {
            var result = new List<Match>();
            var cands = CandidatesFor(world, mine, seed).OrderBy(c => c.Best11(world)).ToList();   // zayıftan güçlüye
            var first = world.Settings.FirstMatchDay.Date; var today = world.Calendar.Today.Date;
            var dates = new List<DateTime>();
            for (var d = today.AddDays(3); d <= first.AddDays(-3) && dates.Count < AssistantMax; d = d.AddDays(7)) dates.Add(d);
            if (dates.Count == 0 || cands.Count == 0) return result;
            // Adaylar zayıf→güçlü dizisinde eşit aralıklı seçilir (4 maç: en zayıf, orta-alt, orta-üst, en güçlü)
            int k = 0; bool home = true;
            for (int i = 0; i < dates.Count; i++)
            {
                int target = (int)Math.Round((double)i * (cands.Count - 1) / Math.Max(1, dates.Count - 1));
                Club opp = null;
                for (int j = 0; j < cands.Count; j++)   // hedef sıradan başlayıp uygun ilk rakip
                {
                    var c = cands[Math.Min(cands.Count - 1, target + j)];
                    if (Validate(world, mine, c, dates[i]) == null) { opp = c; break; }
                }
                if (opp == null) continue;
                result.Add(Arrange(world, mine, opp, dates[i], home)); home = !home; k++;
            }
            return result;
        }

        /// <summary>Karışık güçte aday kulüpler: Süper Lig dışındaki, 11 kişilik kadrosu olan kulüpler Best11'e göre üçe bölünür, her dilimden 10 (güçlü / orta / zayıf), listede karışık sırada.</summary>
        public static List<Club> CandidatesFor(World world, Club mine, int seed)
        {
            var rng = new Random(seed);
            var pool = world.Clubs.Where(c => c.Id != mine.Id && !c.InSuperLig && !c.PoolOnly && c.PlayerIds.Count >= 11)
                                  .Select(c => (club: c, s: c.Best11(world))).Where(x => x.s > 0).OrderByDescending(x => x.s).Select(x => x.club).ToList();
            var picks = new List<Club>();
            if (pool.Count == 0) return picks;
            int third = Math.Max(1, pool.Count / 3), per = Candidates / 3;
            var bands = new[] { pool.Take(third).ToList(), pool.Skip(third).Take(third).ToList(), pool.Skip(2 * third).ToList() };
            foreach (var band in bands) picks.AddRange(band.OrderBy(_ => rng.Next()).Take(per));
            return picks.OrderBy(_ => rng.Next()).ToList();
        }

        /// <summary>Hazırlık maçına çağrılabilir kulüp (ARRANGE FRIENDLY araması bunlarda arar): kendi kulübüm değil, insan menajerin kulübü değil (karar: öteki menajere sormadan
        /// maç yazılmaz), havuz kulübü değil (Club.PoolOnly — kadrosu oyunda eksiktir), 11'ini çıkarabiliyor (Best11 &gt; 0). Lig, ülke ve güç sınırı yok — Premier League kulüpleri de çağrılabilir.</summary>
        public static bool Eligible(World world, Club mine, Club c) => c != null && mine != null && c.Id != mine.Id && !c.IsHuman && !c.PoolOnly && c.Best11(world) > 0;

        /// <summary>Rakibin bize göre gücü: Best11 farkı ≥ +5 "Much stronger", +2…+5 "Stronger", ±2 "Similar", −5…−2 "Weaker", &lt; −5 "Much weaker" (seviye −2…+2).
        /// Kendi kadromuz henüz ölçülemiyorsa (Best11 = 0) mutlak: ≥ 76 güçlü, ≥ 70 orta, altı zayıf.</summary>
        public static (string label, int level) Strength(World world, Club mine, Club opp)
        {
            double m = mine.Best11(world), o = opp.Best11(world);
            if (m <= 0) return o >= 76 ? ("Strong", 1) : o >= 70 ? ("Moderate", 0) : ("Weak", -1);
            double d = o - m;
            return d >= 5 ? ("Much stronger", 2) : d >= 2 ? ("Stronger", 1) : d > -2 ? ("Similar", 0) : d > -5 ? ("Weaker", -1) : ("Much weaker", -2);
        }

        /// <summary>Rakip ve tarih uygun mu: rakip çağrılabilir (Eligible), tarih yarın ve sonrası, sezon sonundan önce, iki kulübün de o gün maçı yok.</summary>
        public static string Validate(World world, Club mine, Club opp, DateTime date)
        {
            if (opp == null || opp.Id == mine.Id) return "Pick an opponent.";
            if (opp.IsHuman) return $"{opp.Name} are managed by another manager.";
            if (opp.Best11(world) <= 0) return $"{opp.Name} cannot field a team.";
            if (Holiday.On(world, mine.Id)) return "The players are on holiday.";   // tatilde hazırlık maçı ayarlanmaz (Sim.Holiday)
            if (Holiday.On(world, opp.Id)) return $"{opp.Name} are on holiday.";
            var d = date.Date;
            if (d <= world.Calendar.Today.Date) return "The date must be after today.";
            var end = world.Calendar.Events.Where(e => e.Type == CalendarEventType.SeasonEnd).Select(e => e.Date).DefaultIfEmpty(DateTime.MaxValue).Min();
            if (d >= end.Date) return "The date must be inside the season.";
            if (world.MatchesOf(mine.Id).Any(m => m.Date.Date == d)) return "You already have a match that day.";
            if (world.MatchesOf(opp.Id).Any(m => m.Date.Date == d)) return $"{opp.Name} already have a match that day.";
            if (world.Friendlies.Any(m => (m.HomeClubId == mine.Id || m.AwayClubId == mine.Id) && (m.HomeClubId == opp.Id || m.AwayClubId == opp.Id))) return $"You already have a friendly against {opp.Name} this season.";
            if (world.Friendlies.Count(m => m.HomeClubId == mine.Id || m.AwayClubId == mine.Id) >= MaxPerSeason) return $"No more than {MaxPerSeason} friendlies a season.";
            return null;
        }

        public static Match Arrange(World world, Club mine, Club opp, DateTime date, bool home)
        {
            var m = new Match { Competition = CompetitionKind.Friendly, Round = 0, Leg = 3, Date = date.Date, HomeClubId = home ? mine.Id : opp.Id, AwayClubId = home ? opp.Id : mine.Id };
            world.Friendlies.Add(m);
            world.Friendlies.Sort((a, b) => a.Date.CompareTo(b.Date));
            return m;
        }

        /// <summary>Menajerin ayarladığı, henüz oynanmamış hazırlık maçını iptal eder.</summary>
        public static bool Cancel(World world, Club mine, DateTime date)
        {
            var m = world.Friendlies.FirstOrDefault(x => x.Date.Date == date.Date && (x.HomeClubId == mine.Id || x.AwayClubId == mine.Id) && !x.Played);
            if (m == null) return false;
            world.Friendlies.Remove(m); return true;
        }
    }
}
