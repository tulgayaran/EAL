using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.WorldGen;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Turnuva kuralları penceresi (RULES düğmesi — Competitions sütun başlıkları ve turnuva sayfası). Metin tek yerde durur; format ve katılım kuralları
    /// çekirdekteki sabitlerden (EuroDraw, DomesticCup, LeagueCup, EuroCompetition) okunur ki kod değişince pencere de değişsin.
    /// </summary>
    public static class CompetitionRules
    {
        public static void Show(CompetitionKind kind, Core.Model.World world) => UIShell.Instance.Info(EuroCompetition.KindName(kind).ToUpperInvariant() + " — RULES", Sections(kind, world));

        public static List<(string head, string text)> Sections(CompetitionKind kind, Core.Model.World world)
        {
            var s = new List<(string, string)>();
            // İngiltere'nin Avrupa yerleri (EuroDraw.Quota — her sezon aynı): Champions League ilk qc sıra; Europa League FA Cup şampiyonu ve ligde sıradaki qe − 1 kulüp
            var (qc, qe) = EuroDraw.Quota(world.Settings.LeagueCountry);
            string leagueEl = Range(qc + 1, qc + qe - 1), nextEl = Ord(qc + qe);
            switch (kind)
            {
                case CompetitionKind.Championship:
                    s.Add(("FORMAT", $"{world.ChampionshipClubIds.Count} clubs, home and away — {world.ChampionshipFixture?.RoundCount ?? 0} matchdays, Saturdays at 15:00 with a few Tuesday rounds. AI clubs only: the Premier League clubs left out of the league this season and the strongest clubs of the second tier."));
                    s.Add(("PROMOTION", "The top two go up to the Premier League. 3rd–6th play off for the third place: semi-finals over two legs (3rd v 6th, 4th v 5th; second leg at the higher-placed club), final at Wembley. The three lowest-placed AI clubs of the Premier League come down; a human manager's club is never relegated."));
                    s.Add(("RELEGATION", "The bottom three go down to League One; League One's top three come up."));
                    s.Add(("WHO PLAYS", string.Join(", ", world.ChampionshipClubs.OrderBy(c => c.DisplayName).Select(c => c.DisplayName))));
                    break;
                case CompetitionKind.SuperLig:
                    s.Add(("FORMAT", $"20 clubs, home and away — {world.Fixture.RoundCount} matchdays, Sundays at 15:00. Three points for a win, one for a draw. Ties are split by goal difference, then goals scored.{(world.Settings.NoHumanClashRounds > 0 ? $" Human clubs do not meet in the first {world.Settings.NoHumanClashRounds} rounds." : "")} The Championship runs in the background."));
                    s.Add(("RELEGATION", "The three lowest-placed AI clubs go down to the Championship; a human manager's club is never relegated. The Championship's top two and its play-off winners come up."));
                    s.Add(("EUROPE NEXT SEASON", $"1st–{Ord(qc)}: Champions League.\n{leagueEl}: Europa League.\nFA Cup winner: Europa League. If the cup winner has already qualified through the league (the champions, for instance), that place passes to {nextEl}."));
                    if (world.Calendar.Season <= 1) s.Add(("EUROPE THIS SEASON", $"There is no previous season, so this year both European competitions are the real 2026–27 league phases: the Champions League's 36 clubs (from England {EnglishIn(EuroDraw.ChampionsLeagueReal)}) and the Europa League's 36 (from England {EnglishIn(EuroDraw.EuropaLeagueReal)}) — except that in the Europa League the weakest real entrants give their places to the human clubs, one for each. Every human club plays in the Europa League."));
                    s.Add(("FA CUP", "All 20 clubs enter the FA Cup at the third round, in a field of 64."));
                    break;
                case CompetitionKind.ChampionsLeague:
                case CompetitionKind.EuropaLeague:
                    bool cl = kind == CompetitionKind.ChampionsLeague;
                    s.Add(("LEAGUE PHASE", $"36 clubs in one table. The clubs are split into four pots of nine by strength; each club meets two clubs from every pot — one at home, one away — for 8 matches over 8 matchdays ({(cl ? "Tuesdays" : "Thursdays")} at 20:00). Never the same opponent twice."));
                    s.Add(("KNOCKOUT", "1st–8th go straight to the round of 16.\n9th–24th play a two-legged knockout play-off: 9 v 24, 10 v 23 … 16 v 17, the higher-ranked club at home in the second leg.\n25th–36th are out.\nRound of 16: the top eight meet the play-off winners, 1st against the lowest-ranked winner and so on. Quarter-finals and semi-finals over two legs, the final a single match. Level on aggregate: extra time, then penalties."));
                    if (world.Calendar.Season > 1)
                        s.Add(("WHO PLAYS", cl ? $"From England: the top {qc} of last season's Premier League. Every country has the same number of places each season. Abroad they go by last season's league table where that league is played in this save; elsewhere they are drawn among the country's strongest clubs. A club plays in only one European competition a season."
                                            : $"From England: {qe} clubs — last season's {leagueEl} in the Premier League and the FA Cup winners (the next club in the league if the winners had already qualified). Every country has the same number of places each season. Abroad they go by last season's league table, after the Champions League places, where that league is played in this save; elsewhere they are drawn among the country's strongest clubs. A club plays in only one European competition a season."));
                    else
                    s.Add(("WHO PLAYS", cl ? $"This season: the 36 clubs of the real 2026–27 league phase — from England {EnglishIn(EuroDraw.ChampionsLeagueReal)}; no human club. Clubs that are not in the game's database are replaced by the strongest club from the same country, or else by the strongest 2026–27 Conference League club ({Replaced(world, EuroDraw.ChampionsLeagueReal)}). From next season: the Premier League's top {qc}; abroad every country keeps its 2026–27 number of places — filled by league position where the league is played in this save, by a draw among its strongest clubs elsewhere. A club plays in only one European competition a season."
                                        : $"This season: the 36 clubs of the real 2026–27 league phase — from England {EnglishIn(EuroDraw.EuropaLeagueReal)} — but the weakest real entrants (squad strength) drop out, one for each human club, and every human club takes a place. Clubs that are not in the game's database are replaced by the strongest club from the same country, or else by the strongest 2026–27 Conference League club ({Replaced(world, EuroDraw.EuropaLeagueReal)}). From next season the Premier League has {qe} places — {leagueEl} and the FA Cup winner ({nextEl} if the winner already qualified). A club plays in only one European competition a season."));
                    break;
                case CompetitionKind.LeagueCup:
                {
                    var lc = world.LeagueCup; var d = lc?.Dates ?? LeagueCup.DefaultDates(world.SeasonYear);
                    string D(int i) => d[i].ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture);
                    s.Add(("WHO PLAYS", $"The Premier League, Championship, League One and League Two clubs. First round: the Championship clubs (except the {GameConfig.Current.LeagueCupRelegatedByes} relegated from the Premier League with the best finish), League One and League Two. Second round: the first-round winners, the Premier League clubs not in Europe and those relegated clubs. Third round: the second-round winners, the clubs playing in Europe and every human club."));
                    s.Add(("FORMAT", $"The third round always has {LeagueCup.ThirdRoundTeams} clubs: when there are too many entrants the weakest first-round clubs (squad strength) are left out; when there are too few, some clubs are drawn to go through without playing. Single matches, a draw goes straight to penalties; the semi-finals are over two legs (aggregate, then penalties). The final is at Wembley, a neutral venue: no home advantage, gate receipts shared."));
                    s.Add(("DATES", $"Wednesdays at 20:00, away from European weeks and FA Cup rounds: first round {D(0)}, second round {D(1)}, third round {D(2)}, fourth round {D(3)}, quarter-finals {D(4)}, semi-finals {D(5)} and {D(6)}, final {D(7)}."));
                    s.Add(("THE DRAW", "Each round is drawn once the previous round is complete; the first club drawn plays at home. No seeding and no regional split."));
                    s.Add(("REWARD", "Prize money for every round won, and for the runners-up; no European place."));
                    break;
                }
                case CompetitionKind.CommunityShield:
                    s.Add(("WHO PLAYS", "Last season's Premier League champions against the FA Cup winners. If the champions also won the cup, the league runners-up take the other place." + (world.Calendar.Season <= 1 ? " This season it is the real 2026 pairing: Arsenal against Manchester City." : "")));
                    s.Add(("FORMAT", "A single match at Wembley (neutral venue) on the Sunday before the first league match. A draw goes straight to penalties."));
                    s.Add(("REWARD", "No prize money; the winning manager earns ranking points."));
                    break;
                default:
                    s.Add(("WHO PLAYS", $"{DomesticCup.Teams} clubs enter at the third round: the Premier League and Championship clubs, and 20 clubs drawn from League One and League Two. Every club in our league takes part; for each of them that is not in that field, the weakest entrant from outside our league (squad strength) drops out."));
                    s.Add(("FORMAT", "Single-match knockout in every round — no replays: a draw goes to extra time and penalties. Third round 64 → 32, fourth round 32 → 16, fifth round 16 → 8, quarter-finals 8 → 4, semi-finals 4 → 2, final. Rounds are played on Wednesdays (20:00), in weeks without European matches; the final is on the Saturday after the last league round. The semi-finals and the final are played at Wembley — a neutral venue (90,000): no home advantage, gate receipts shared."));
                    s.Add(("THE DRAW", "Each round is drawn once the previous round is complete; the first club drawn plays at home (at Wembley the first drawn is only listed first). There is no seeding — anyone can meet anyone."));
                    s.Add(("REWARD", $"The winner plays in next season's Europa League. If the winner has already qualified through the league, the place passes to {nextEl} in the Premier League."));
                    break;
            }
            return s;
        }

        private static string Ord(int n) => n + (n % 100 >= 11 && n % 100 <= 13 ? "th" : n % 10 == 1 ? "st" : n % 10 == 2 ? "nd" : n % 10 == 3 ? "rd" : "th");
        /// <summary>Sıra aralığı: "6th–7th"; tek sıraysa "6th".</summary>
        private static string Range(int from, int to) => to <= from ? Ord(from) : $"{Ord(from)}–{Ord(to)}";

        private static string EnglishIn((string name, string country)[] list) => string.Join(", ", list.Where(x => x.country == "England").Select(x => x.name));

        /// <summary>Veri setinde olmayan gerçek katılımcılar ("NK Celje, Hapoel Be'er-Sheva …").</summary>
        private static string Replaced(Core.Model.World world, (string name, string country)[] list)
        {
            var miss = list.Where(x => !world.Clubs.Any(c => string.Equals(c.Name, x.name, System.StringComparison.OrdinalIgnoreCase))).Select(x => x.name).ToList();
            return miss.Count == 0 ? "none this season" : string.Join(", ", miss) + " are replaced";
        }
    }
}
