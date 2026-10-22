using System.Collections.Generic;
using System.Linq;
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
                case CompetitionKind.Championship:
                    s.Add(("FORMAT", $"{world.ChampionshipClubIds.Count} clubs, home and away — {world.ChampionshipFixture?.RoundCount ?? 0} matchdays, Saturdays at 15:00 with a few Tuesday rounds. AI clubs only: the Premier League clubs left out of the league this season and the strongest clubs of the second tier."));
                    s.Add(("PROMOTION", "The top two go up to the Premier League; 3rd–6th play off for the third place. The bottom three of the Premier League go down. Human clubs' status is settled at the end of the season."));
                    s.Add(("WHO PLAYS", string.Join(", ", world.ChampionshipClubs.OrderBy(c => c.Name).Select(c => c.Name))));
                    break;
                case CompetitionKind.SuperLig:
                    s.Add(("FORMAT", $"20 clubs, home and away — {world.Fixture.RoundCount} matchdays, Sundays at 15:00. Three points for a win, one for a draw. Ties are split by goal difference, then goals scored. Human clubs do not meet in the first {world.Settings.NoHumanClashRounds} rounds. The Championship (the clubs left out of the league this season) runs in the background; promotion and relegation between the two divisions are settled at the end of the season."));
                    s.Add(("EUROPE NEXT SEASON", "1st–4th: Champions League.\n5th–7th: Europa League.\nFA Cup winner: Europa League. If the cup winner has already qualified through the league (the champions, for instance), that place passes to 8th."));
                    s.Add(("EUROPE THIS SEASON", $"There is no previous season, so this year's European places are special: every human club plays in the Europa League; the Champions League takes the English clubs that qualified in real life ({string.Join(", ", world.Settings.ChampionsLeagueClubs)}) plus the strongest clubs from the other leagues (Spain, Germany, Italy, France, Netherlands, Portugal). No other English club is in Europe."));
                    s.Add(("FA CUP", "All 20 clubs enter the FA Cup in the first round, alongside 44 clubs from the lower divisions."));
                    break;
                case CompetitionKind.ChampionsLeague:
                case CompetitionKind.EuropaLeague:
                    bool cl = kind == CompetitionKind.ChampionsLeague;
                    s.Add(("LEAGUE PHASE", $"36 clubs in one table. The clubs are split into four pots of nine by strength; each club meets two clubs from every pot — one at home, one away — for 8 matches over 8 matchdays ({(cl ? "Tuesdays" : "Thursdays")} at 20:00). Never the same opponent twice."));
                    s.Add(("KNOCKOUT", "1st–8th go straight to the round of 16.\n9th–24th play a two-legged knockout play-off: 9 v 24, 10 v 23 … 16 v 17, the higher-ranked club at home in the second leg.\n25th–36th are out.\nRound of 16: the top eight meet the play-off winners, 1st against the lowest-ranked winner and so on. Quarter-finals and semi-finals over two legs, the final a single match. Level on aggregate: extra time, then penalties."));
                    s.Add(("WHO PLAYS", cl ? $"This season: the English clubs that qualified in real life ({string.Join(", ", world.Settings.ChampionsLeagueClubs)}) plus the strongest clubs from the other leagues, 36 in all; no human club. From next season: the Premier League's top four join the strongest clubs from abroad. A club plays in only one European competition a season."
                                        : $"From the Premier League: this season only the human clubs (no other English club is in Europe); from next season {EuroDraw.SuperLigSlots} places — 5th, 6th and 7th and the FA Cup winner (8th if the winner already qualified). The remaining places go to clubs from the other leagues in a {EuroDraw.StrengthRatio[0]} : {EuroDraw.StrengthRatio[1]} : {EuroDraw.StrengthRatio[2]} strong : mid : weak ratio, after the Champions League has taken its 36. A club plays in only one European competition a season."));
                    break;
                default:
                    s.Add(("WHO PLAYS", $"{DomesticCup.Teams} clubs: all 20 Premier League clubs and 44 from the lower divisions (Championship and below, including the Premier League clubs left out of the league) — {EuroDraw.FaCupStrong} strong, then {EuroDraw.FaCupMidShare * 100:0}% mid-table and {(1 - EuroDraw.FaCupMidShare) * 100:0}% weaker clubs."));
                    s.Add(("FORMAT", "Single-match knockout, all rounds on Wednesdays at 20:00. First round 64 → 32, second round 32 → 16, third round 16 → 8, quarter-finals 8 → 4. The semi-finals are played over two legs; the final is a single match on the first Wednesday after the last league round. A draw goes to extra time and penalties."));
                    s.Add(("THE DRAW", "Each round is drawn once the previous round is complete; the first club drawn plays at home. There is no seeding — anyone can meet anyone."));
                    s.Add(("REWARD", "The winner plays in next season's Europa League. If the winner has already qualified through the league, the place passes to 8th in the Premier League."));
                    break;
            }
            return s;
        }
    }
}
