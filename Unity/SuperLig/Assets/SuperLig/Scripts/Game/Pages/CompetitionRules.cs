using System.Collections.Generic;
using SuperLig.Core.Sim;
using SuperLig.Core.WorldGen;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Turnuva kuralları penceresi (RULES düğmesi — Competitions sütun başlıkları ve turnuva sayfası). Metin tek yerde durur; format ve katılım kuralları
    /// çekirdekteki sabitlerden (EuroDraw, DomesticCup, EuroCompetition) okunur ki kod değişince pencere de değişsin.
    /// </summary>
    public static class CompetitionRules
    {
        public static void Show(CompetitionKind kind, Core.Model.World world) => UIShell.Instance.Info(EuroCompetition.KindName(kind).ToUpperInvariant() + " — RULES", Sections(kind, world));

        public static List<(string head, string text)> Sections(CompetitionKind kind, Core.Model.World world)
        {
            var s = new List<(string, string)>();
            switch (kind)
            {
                case CompetitionKind.SuperLig:
                    s.Add(("FORMAT", $"20 clubs, home and away — {world.Fixture.RoundCount} matchdays, Sundays at 15:00. Three points for a win, one for a draw. Ties are split by goal difference, then goals scored. Human clubs do not meet in the first {world.Settings.NoHumanClashRounds} rounds. No relegation."));
                    s.Add(("EUROPE NEXT SEASON", "1st–4th: Champions League.\n5th–7th: Europa League.\nFA Cup winner: Europa League. If the cup winner has already qualified through the league (the champions, for instance), that place passes to 8th."));
                    s.Add(("EUROPE THIS SEASON", $"There is no previous season, so the Europa League takes {EuroDraw.SuperLigSlots} Süper Lig clubs: every human manager, the rest filled from mid-table AI clubs. The Champions League is the strongest 36 clubs outside the league."));
                    s.Add(("FA CUP", "All 20 clubs enter the FA Cup in the first round, alongside 44 clubs from outside the league."));
                    break;
                case CompetitionKind.ChampionsLeague:
                case CompetitionKind.EuropaLeague:
                    bool cl = kind == CompetitionKind.ChampionsLeague;
                    s.Add(("LEAGUE PHASE", $"36 clubs in one table. The clubs are split into four pots of nine by strength; each club meets two clubs from every pot — one at home, one away — for 8 matches over 8 matchdays ({(cl ? "Tuesdays" : "Thursdays")} at 20:00). Never the same opponent twice."));
                    s.Add(("KNOCKOUT", "1st–8th go straight to the round of 16.\n9th–24th play a two-legged knockout play-off: 9 v 24, 10 v 23 … 16 v 17, the higher-ranked club at home in the second leg.\n25th–36th are out.\nRound of 16: the top eight meet the play-off winners, 1st against the lowest-ranked winner and so on. Quarter-finals and semi-finals over two legs, the final a single match. Level on aggregate: extra time, then penalties."));
                    s.Add(("WHO PLAYS", cl ? $"This season: the strongest 36 clubs outside the Süper Lig. From next season: the Süper Lig's top four join the strongest clubs from outside the league. A club plays in only one European competition a season."
                                        : $"{EuroDraw.SuperLigSlots} clubs from the Süper Lig — this season every human manager plus mid-table AI clubs; from next season 5th, 6th and 7th and the FA Cup winner (8th if the winner already qualified). The remaining places go to clubs from outside the league in a {EuroDraw.StrengthRatio[0]} : {EuroDraw.StrengthRatio[1]} : {EuroDraw.StrengthRatio[2]} strong : mid : weak ratio, after the Champions League has taken its 36. A club plays in only one European competition a season."));
                    break;
                default:
                    s.Add(("WHO PLAYS", $"{DomesticCup.Teams} clubs: all 20 Süper Lig clubs and 44 from outside the league — {EuroDraw.FaCupStrong} strong, then {EuroDraw.FaCupMidShare * 100:0}% mid-table and {(1 - EuroDraw.FaCupMidShare) * 100:0}% weaker clubs."));
                    s.Add(("FORMAT", "Single-match knockout, all rounds on Wednesdays at 20:00. First round 64 → 32, second round 32 → 16, third round 16 → 8, quarter-finals 8 → 4. The semi-finals are played over two legs; the final is a single match on the first Wednesday after the last league round. A draw goes to extra time and penalties."));
                    s.Add(("THE DRAW", "Each round is drawn once the previous round is complete; the first club drawn plays at home. There is no seeding — anyone can meet anyone."));
                    s.Add(("REWARD", "The winner plays in next season's Europa League. If the winner has already qualified through the league, the place passes to 8th in the Süper Lig."));
                    break;
            }
            return s;
        }
    }
}
