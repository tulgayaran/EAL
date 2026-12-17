using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Sim.Matches;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// ELEME KURALLARI (karar — gerçek kurallar): berabere biten eleme maçında kazanan o maçta çıkar, yazı-tura yoktur.
    /// FA Cup: her tur ve final tek maç — uzatma, sonra penaltı atışları. Carabao Cup: tek maçlı turlar ve iki ayaklı yarı finalin rövanşı (toplam skor) doğrudan penaltı atışları; final uzatma, sonra
    /// penaltı atışları. Community Shield: doğrudan penaltı atışları. Avrupa kupaları: iki ayaklı turların rövanşında toplam skor eşitse uzatma, sonra penaltı atışları (deplasman golü kuralı yok); final aynı.
    /// Championship play-off'u: yarı finalin rövanşı ve final uzatma, sonra penaltı atışları. Lig maçı, lig evresi, ilk ayak ve hazırlık maçı berabere kalır (kural yok).
    /// Motor kuralı ev sahibinin girdisinden okur (MatchTeamInput.Knockout; GameSession.MatchInputs yazar) — canlı ekran ve gün sonu tekrarı aynı kuralı görür.
    /// </summary>
    public static class Knockouts
    {
        public static bool IsFinal(Match m)
        {
            if (m == null) return false;
            switch (m.Competition)
            {
                case CompetitionKind.FaCup: return m.Round == (int)CupStage.Final;
                case CompetitionKind.LeagueCup: return m.Round == (int)LeagueCupStage.Final;
                case CompetitionKind.Championship: return ChampionshipPlayoff.IsFinal(m);
                case CompetitionKind.CommunityShield: return true;
                case CompetitionKind.ChampionsLeague:
                case CompetitionKind.EuropaLeague: return m.Leg == 3 && m.Round == (int)EuroStage.Final;
                default: return false;
            }
        }

        public static KnockoutRule For(World w, Match m)
        {
            if (w == null || m == null || m.Leg == 0) return null;
            switch (m.Competition)
            {
                case CompetitionKind.FaCup:
                    return m.Leg == 3 ? new KnockoutRule { ExtraTime = true } : null;
                case CompetitionKind.CommunityShield:
                    return m.Leg == 3 ? new KnockoutRule { ExtraTime = false } : null;
                case CompetitionKind.LeagueCup:
                    if (m.Leg == 3) return new KnockoutRule { ExtraTime = m.Round == (int)LeagueCupStage.Final };
                    return m.Leg == 2 ? SecondLeg(TieOf(w, m), m, false) : null;
                case CompetitionKind.ChampionsLeague:
                case CompetitionKind.EuropaLeague:
                    if (m.Leg == 3) return new KnockoutRule { ExtraTime = true };
                    return m.Leg == 2 ? SecondLeg(TieOf(w, m), m, true) : null;
                case CompetitionKind.Championship:
                    if (m.Leg == 3) return new KnockoutRule { ExtraTime = true };
                    return m.Leg == 2 ? SecondLeg(TieOf(w, m), m, true) : null;
                default:
                    return null;
            }
        }

        /// <summary>Rövanşın kuralı: ilk ayakta bu maçın ev sahibinin ve deplasman takımının attığı goller taşınır (ilk ayak oynanmamışsa kural yok).</summary>
        private static KnockoutRule SecondLeg(Tie t, Match m, bool extraTime)
        {
            var f = t?.First; if (f == null || !f.Played || t.Second != m) return null;
            int homeCarry = f.HomeClubId == m.HomeClubId ? f.HomeGoals : f.AwayGoals, awayCarry = f.HomeClubId == m.AwayClubId ? f.HomeGoals : f.AwayGoals;
            return new KnockoutRule { ExtraTime = extraTime, SecondLeg = true, HomeCarry = homeCarry, AwayCarry = awayCarry };
        }

        /// <summary>Maçın eşleşmesi (Carabao Cup, Avrupa kupaları, Championship play-off'u, FA Cup, Community Shield); bulunamazsa null.</summary>
        public static Tie TieOf(World w, Match m)
        {
            if (w == null || m == null) return null;
            bool Has(Tie t) => t != null && (t.First == m || t.Second == m);
            switch (m.Competition)
            {
                case CompetitionKind.LeagueCup: return w.LeagueCup?.Rounds.SelectMany(r => r.Ties).FirstOrDefault(Has);
                case CompetitionKind.ChampionsLeague: return w.ChampionsLeague?.Rounds.SelectMany(r => r.Ties).FirstOrDefault(Has);
                case CompetitionKind.EuropaLeague: return w.EuropaLeague?.Rounds.SelectMany(r => r.Ties).FirstOrDefault(Has);
                case CompetitionKind.Championship: return w.ChampionshipPlayoff?.Ties.FirstOrDefault(Has);
                case CompetitionKind.FaCup: return w.FaCup?.Rounds.SelectMany(r => r.Ties).FirstOrDefault(Has);
                case CompetitionKind.CommunityShield: return Has(w.CommunityShield?.Tie) ? w.CommunityShield.Tie : null;
                default: return null;
            }
        }

        /// <summary>Eşleşmenin penaltı kazananı: belirleyici maçın (rövanş, yoksa tek maç) atış sonucu; atış yoksa null.</summary>
        public static int? ShootoutWinner(Tie t) => (t?.Second ?? t?.First)?.ShootoutWinnerId;
    }
}
