using System;
using System.Collections.Generic;
using System.Linq;

namespace SuperLig.Core.Sim
{
    public enum CupStage { Round1 = 1, Round2, Round3, QuarterFinals, SemiFinals, Final, Finished }

    public sealed class CupRound
    {
        public CupStage Stage { get; set; }
        public string Name { get; set; }
        public List<Tie> Ties { get; } = new List<Tie>();
        public bool Complete => Ties.All(t => t.Complete);
        public bool Decided => Ties.All(t => t.Decided);
    }

    /// <summary>
    /// Yerli kupa (FA Cup): 64 takım, TEK MAÇ eleme (1. tur 64→32, 2. tur 32→16, 3. tur 16→8, çeyrek 8→4), yarı final RÖVANŞLI, final tek maç.
    /// Her turun kurası bir önceki tur bitince çekilir (gerçek FA Cup gibi; ilk çekilen ev sahibi). Tek maçta beraberlik → uzatma/penaltı (maç motoru; yoksa yazı-tura).
    /// Katılımcılar: bütün Süper Lig + lig dışı havuzdan 44 (bkz. EuroDraw.RunFaCup). Bütün turlar ÇARŞAMBA (final dahil). Şampiyon bir sonraki sezon Avrupa Ligi'ne gider.
    /// </summary>
    public sealed class DomesticCup
    {
        public const int Teams = 64;
        public CompetitionKind Kind { get; set; } = CompetitionKind.FaCup;
        public string Name { get; set; } = "FA Cup";
        public List<int> ClubIds { get; } = new List<int>();
        public List<CupRound> Rounds { get; } = new List<CupRound>();
        public CupStage Stage { get; set; } = CupStage.Round1;
        public int? WinnerId { get; set; }
        /// <summary>Tur tarihleri: [0..3] 1.–3. tur ve çeyrek (tek maç), [4],[5] yarı final ayakları, [6] final.</summary>
        public DateTime[] Dates { get; set; }

        public CupRound CurrentRound => Rounds.LastOrDefault();
        public IEnumerable<Match> AllMatches => Rounds.SelectMany(r => r.Ties).SelectMany(t => new[] { t.First, t.Second }).Where(m => m != null);
        public IEnumerable<Match> MatchesOf(int clubId) => AllMatches.Where(m => m.HomeClubId == clubId || m.AwayClubId == clubId);
        public bool Has(int clubId) => ClubIds.Contains(clubId);
        /// <summary>Kulüp hâlâ kupada mı (elenmediyse).</summary>
        public bool Alive(int clubId)
        {
            if (!Has(clubId)) return false;
            if (Stage == CupStage.Finished) return WinnerId == clubId;
            return KnockedOut(clubId) == null;
        }
        /// <summary>Kulübün elendiği tur ve eleyen (null = hâlâ kupada ya da şampiyon).</summary>
        public (CupRound round, Tie tie)? KnockedOut(int clubId)
        {
            foreach (var r in Rounds) { var t = r.Ties.FirstOrDefault(x => x.HighId == clubId || x.LowId == clubId); if (t != null && t.Decided && t.WinnerId != clubId) return (r, t); }
            return null;
        }

        public static string StageName(CupStage s) => s switch
        {
            CupStage.Round1 => "First round", CupStage.Round2 => "Second round", CupStage.Round3 => "Third round", CupStage.QuarterFinals => "Quarter-finals",
            CupStage.SemiFinals => "Semi-finals", CupStage.Final => "Final", _ => "Finished"
        };

        public static string MatchLabel(Match m)
        {
            var stage = (CupStage)m.Round;
            if (stage == CupStage.SemiFinals) return $"Semi-final · {(m.Leg == 1 ? "1st" : "2nd")} leg";
            return stage == CupStage.QuarterFinals ? "Quarter-final" : StageName(stage);
        }

        public static DateTime[] DefaultDates(int seasonStartYear, DateTime leagueLastMatch)
        {
            DateTime Snap(int y, int mo, int d, DayOfWeek day) { var t = new DateTime(y, mo, d); while (t.DayOfWeek != day) t = t.AddDays(1); return t; }
            int y0 = seasonStartYear, y1 = seasonStartYear + 1;
            // Hep ÇARŞAMBA (final dahil: son lig haftasından sonraki çarşamba); Avrupa haftalarıyla (salı/perşembe) çakışmayan haftalar
            var d = DayOfWeek.Wednesday;
            var final = leagueLastMatch.AddDays(1); while (final.DayOfWeek != d) final = final.AddDays(1);   // son lig maçından sonraki ilk çarşamba
            return new[] { Snap(y0, 10, 5, d), Snap(y0, 12, 14, d), Snap(y1, 2, 1, d), Snap(y1, 3, 22, d), Snap(y1, 4, 19, d), Snap(y1, 5, 10, d), final };
        }

        /// <summary>64 kulüple kurar ve 1. tur kurasını çeker.</summary>
        public static DomesticCup Create(IList<int> clubIds, DateTime[] dates, Random rng)
        {
            if (clubIds.Count != Teams) throw new ArgumentException($"{Teams} kulüp gerekir, {clubIds.Count} verildi");
            var c = new DomesticCup { Dates = dates };
            c.ClubIds.AddRange(clubIds);
            c.Draw(CupStage.Round1, clubIds.ToList(), rng);
            return c;
        }

        private void Draw(CupStage stage, List<int> clubs, Random rng)
        {
            var order = clubs.OrderBy(_ => rng.Next()).ToList();
            var round = new CupRound { Stage = stage, Name = StageName(stage) };
            for (int i = 0; i + 1 < order.Count; i += 2)
            {
                int home = order[i], away = order[i + 1];
                var t = new Tie { HighId = away, LowId = home };
                if (stage == CupStage.SemiFinals)
                {
                    t.First = new Match { Competition = Kind, Round = (int)stage, Leg = 1, Date = Dates[4], HomeClubId = home, AwayClubId = away };
                    t.Second = new Match { Competition = Kind, Round = (int)stage, Leg = 2, Date = Dates[5], HomeClubId = away, AwayClubId = home };
                }
                else
                {
                    var date = stage == CupStage.Final ? Dates[6] : Dates[(int)stage - 1];
                    t.First = new Match { Competition = Kind, Round = (int)stage, Leg = 3, Date = date, HomeClubId = home, AwayClubId = away };
                }
                round.Ties.Add(t);
            }
            Rounds.Add(round); Stage = stage;
        }

        /// <summary>Tur bitince kazananlar belirlenir ve sonraki turun kurası çekilir; final bitince şampiyon.</summary>
        public bool TryAdvance(Random rng, List<string> log = null)
        {
            var round = CurrentRound;
            if (Stage == CupStage.Finished || round == null || !round.Complete) return false;
            foreach (var t in round.Ties) if (!t.Decided) Decide(t, rng);
            if (Stage == CupStage.Final)
            {
                WinnerId = round.Ties[0].WinnerId; Stage = CupStage.Finished;
                log?.Add($"{Name}: final bitti, şampiyon {WinnerId}");
                return true;
            }
            var winners = round.Ties.Select(t => t.WinnerId.Value).ToList();
            Draw(Stage + 1, winners, rng);
            log?.Add($"{Name}: {round.Name} bitti → {CurrentRound.Name} kurası çekildi ({CurrentRound.Ties.Count} maç)");
            return true;
        }

        private static void Decide(Tie t, Random rng)
        {
            int gl = t.GoalsOf(t.LowId), gh = t.GoalsOf(t.HighId);
            if (gl != gh) { t.WinnerId = gl > gh ? t.LowId : t.HighId; return; }
            if (!t.PenaltyWinnerId.HasValue) t.PenaltyWinnerId = rng.Next(2) == 0 ? t.LowId : t.HighId;
            t.WinnerId = t.PenaltyWinnerId;
        }
    }
}
