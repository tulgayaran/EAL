using System;
using System.Collections.Generic;
using System.Linq;

namespace SuperLig.Core.Sim
{
    /// <summary>FA Cup turları (3. turdan başlar: Premier League ve Championship kulüpleri gerçek FA Cup'ta 3. turda girer). Sayılar kayıtta ve Match.Round'da.</summary>
    public enum CupStage { ThirdRound = 1, FourthRound, FifthRound, QuarterFinals, SemiFinals, Final, Finished }

    public sealed class CupRound
    {
        public CupStage Stage { get; set; }
        public string Name { get; set; }
        public List<Tie> Ties { get; } = new List<Tie>();
        public bool Complete => Ties.All(t => t.Complete);
        public bool Decided => Ties.All(t => t.Decided);
    }

    /// <summary>
    /// Yerli kupa (FA Cup), gerçek FA Cup biçimi: 64 takım 3. turdan (3. tur 64→32, 4. tur 32→16, 5. tur 16→8, çeyrek 8→4, yarı 4→2, final), HER TUR TEK MAÇ — tekrar maçı yok,
    /// beraberlik → uzatma, sonra penaltı atışları (maç motoru; Knockouts). Yarı finaller ve final TARAFSIZ sahada (Wembley, 90.000; ev sahibi avantajı yok, hasılat ikiye bölünür).
    /// Her turun kurası bir önceki tur bitince çekilir, seri başı yok, ilk çekilen ev sahibi. Katılımcılar: verinin Premier League ve Championship kulüpleri + League One ve League Two'dan kurayla 20 (bkz. EuroDraw.FaCupReal, RunFaCup).
    /// Turlar ÇARŞAMBA, Avrupa maçı olmayan haftalarda (RoundDates — gerçek FA Cup hafta sonlarının yakınında; lig pazar, Championship cumartesi oynar), final son lig haftasından sonraki cumartesi.
    /// Şampiyon bir sonraki sezon Avrupa Ligi'ne gider.
    /// </summary>
    public sealed class DomesticCup
    {
        public const int Teams = 64;
        public CompetitionKind Kind { get; set; } = CompetitionKind.FaCup;
        public string Name { get; set; } = "FA Cup";
        public List<int> ClubIds { get; } = new List<int>();
        public List<CupRound> Rounds { get; } = new List<CupRound>();
        public CupStage Stage { get; set; } = CupStage.ThirdRound;
        public int? WinnerId { get; set; }
        /// <summary>Tur tarihleri: [0..3] 3.–5. tur ve çeyrek, [4] yarı final, [5] final (hepsi tek maç).</summary>
        public DateTime[] Dates { get; set; }

        /// <summary>Tarafsız saha (yarı finaller ve final): Wembley.</summary>
        public const string NeutralVenue = "Wembley Stadium";
        public const int NeutralCapacity = 90000;
        private static Model.Stadium _neutral;
        public static Model.Stadium NeutralStadium => _neutral ??= Model.Stadium.Default(NeutralCapacity);
        /// <summary>Maç tarafsız sahada mı (FA Cup yarı final ve final, Championship play-off finali, Carabao Cup finali, Community Shield): ev sahibi avantajı yok, seyirci Wembley'e göre, hasılat iki kulübe yarı yarıya.</summary>
        public static bool IsNeutral(Match m) => m != null && (m.Competition == CompetitionKind.FaCup && m.Round >= (int)CupStage.SemiFinals || ChampionshipPlayoff.IsFinal(m) || LeagueCup.IsNeutral(m) || CommunityShield.IsNeutral(m));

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
            CupStage.ThirdRound => "Third round", CupStage.FourthRound => "Fourth round", CupStage.FifthRound => "Fifth round", CupStage.QuarterFinals => "Quarter-finals",
            CupStage.SemiFinals => "Semi-finals", CupStage.Final => "Final", _ => "Finished"
        };

        public static string MatchLabel(Match m)
        {
            var stage = (CupStage)m.Round;
            if (stage == CupStage.SemiFinals) return m.Leg == 1 || m.Leg == 2 ? $"Semi-final · {(m.Leg == 1 ? "1st" : "2nd")} leg" : "Semi-final · Wembley";   // iki ayaklı yarı final eski kayıtta kalabilir
            if (stage == CupStage.Final) return "Final · Wembley";
            return stage == CupStage.QuarterFinals ? "Quarter-final" : StageName(stage);
        }

        /// <summary>3. turdan yarı finale tur günleri (DefaultDates'in ilk beş tarihi; çarşamba). KARAR: hiçbir kulüp iki gün üst üste oynamaz — tur, haftasında Avrupa kupası maçı (salı / perşembe)
        /// OLMAYAN bir çarşambadadır: 3. tur Avrupa lig evresinin 7. haftasından, 4. tur play-off'tan, 5. tur son 16'dan, çeyrek final Avrupa çeyrek finalinden, yarı final Avrupa yarı finalinden
        /// önceki son boş çarşamba (gerçek FA Cup hafta sonlarının — 9 Ocak, 13 Şubat, 6 Mart, 3 Nisan, 24 Nisan 2027 — birkaç gün yakını). 2026–27: 13 Ocak · 10 Şubat · 3 Mart · 31 Mart · 21 Nisan.
        /// Carabao Cup takvimi bu günlere düşmez (LeagueCup.DefaultDates).</summary>
        public static DateTime[] RoundDates(int seasonStartYear)
        {
            var e = EuroDates.For(seasonStartYear, LeaguePlan.ChampionsLeagueDay);   // salı; Europa League aynı haftanın perşembesi
            DateTime Monday(DateTime t) => t.Date.AddDays(-(((int)t.DayOfWeek + 6) % 7));
            var euroWeeks = new HashSet<DateTime>(e.League.Concat(e.Playoff).Concat(e.R16).Concat(e.QF).Concat(e.SF).Append(e.Final).Select(Monday));
            DateTime Before(DateTime euroTuesday) { var t = euroTuesday.Date.AddDays(-6); while (euroWeeks.Contains(Monday(t))) t = t.AddDays(-7); return t; }   // önceki haftanın çarşambası; o hafta da Avrupa haftasıysa daha geri
            return new[] { Before(e.League[6]), Before(e.Playoff[0]), Before(e.R16[0]), Before(e.QF[0]), Before(e.SF[0]) };
        }

        public static DateTime[] DefaultDates(int seasonStartYear, DateTime leagueLastMatch)
        {
            var r = RoundDates(seasonStartYear);
            var final = leagueLastMatch.AddDays(1); while (final.DayOfWeek != DayOfWeek.Saturday) final = final.AddDays(1);   // final son lig haftasından sonraki CUMARTESİ (Wembley)
            return new[] { r[0], r[1], r[2], r[3], r[4], final };
        }

        /// <summary>64 kulüple kurar ve 3. tur kurasını çeker.</summary>
        public static DomesticCup Create(IList<int> clubIds, DateTime[] dates, Random rng)
        {
            if (clubIds.Count != Teams) throw new ArgumentException($"{Teams} kulüp gerekir, {clubIds.Count} verildi");
            var c = new DomesticCup { Dates = dates };
            c.ClubIds.AddRange(clubIds);
            c.Draw(CupStage.ThirdRound, clubIds.ToList(), rng);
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
                // Her tur tek maç (Leg 3): ilk çekilen ev sahibi; yarı final ve finalde saha tarafsız (IsNeutral — ilk çekilen yalnız sıralama için "ev sahibi")
                t.First = new Match { Competition = Kind, Round = (int)stage, Leg = 3, Date = Dates[(int)stage - 1], HomeClubId = home, AwayClubId = away };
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
            if (!t.PenaltyWinnerId.HasValue) t.PenaltyWinnerId = Knockouts.ShootoutWinner(t) ?? (rng.Next(2) == 0 ? t.LowId : t.HighId);   // atışları kazanan (motor — Knockouts); atışı olmayan berabere eşleşme yalnız eski kayıtta (152 öncesi oynanmış maç) kalır: onda kura
            t.WinnerId = t.PenaltyWinnerId;
        }
    }
}
