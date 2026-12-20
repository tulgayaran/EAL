using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Commands;
using SuperLig.Core.Save;

internal sealed partial class MatchAudit
{
    // Puanları her kulübün skorlarından bağımsız kur. Oyunun sıralama veya lig
    // değişimi yöntemleri beklenen sonuç için kullanılmaz.
    private sealed record Standing(int Id, int W, int D, int L, int GF, int GA)
    {
        public int Pts => 3 * W + D;
        public int GD => GF - GA;
    }

    private static void CheckFixture(int[] ids, Fixture fixture, bool played)
    {
        var games = fixture.Matches;
        var teamIds = ids.ToHashSet();
        Expect(teamIds.Count == ids.Length && games.Count == ids.Length * (ids.Length - 1), "Fikstür uzunluğu");
        Expect(games.All(m => m.Played == played && m.HomeClubId != m.AwayClubId &&
            teamIds.Contains(m.HomeClubId) && teamIds.Contains(m.AwayClubId) &&
            m.HomeGoals >= 0 && m.AwayGoals >= 0), "Lig üyeliği veya maç durumu");
        Expect(games.Select(m => (m.HomeClubId, m.AwayClubId)).Distinct().Count() == games.Count,
            "Aynı ev sahibi ve konuk iki kere oynuyor");
        Expect(fixture.RoundCount == 2 * (ids.Length - 1) &&
            Enumerable.Range(1, fixture.RoundCount).All(r => fixture.Round(r)
            .SelectMany(m => new[] { m.HomeClubId, m.AwayClubId }).Distinct().Count() == ids.Length),
            "Eksik fikstür turu");
    }

    private Standing[] FinalTable(int[] ids, Fixture fixture, List<int> archived)
    {
        CheckFixture(ids, fixture, true);
        var ranked = ids.Select(id =>
        {
            var scores = fixture.Of(id).Select(m => m.HomeClubId == id ?
                (m.HomeGoals, m.AwayGoals) : (m.AwayGoals, m.HomeGoals)).ToArray();
            return new Standing(id, scores.Count(x => x.Item1 > x.Item2), scores.Count(x => x.Item1 == x.Item2),
                scores.Count(x => x.Item1 < x.Item2), scores.Sum(x => x.Item1), scores.Sum(x => x.Item2));
        }).OrderByDescending(x => x.Pts).ThenByDescending(x => x.GD).ThenByDescending(x => x.GF)
            .ThenBy(x => world.GetClub(x.Id).Name, StringComparer.Ordinal).ThenBy(x => x.Id).ToArray();
        Expect(archived.SequenceEqual(ranked.Select(x => x.Id)), "Arşiv sıralaması");
        var table = LeagueMoves.Table(world, ids, fixture.Matches);
        Expect(table.Count == ranked.Length, "Tablo uzunluğu");
        for (int i = 0; i < ranked.Length; i++)
        {
            var r = ranked[i];
            var game = table[i];
            Expect((game.ClubId, game.W, game.D, game.L, game.GF, game.GA, game.Pts, game.GD, game.P) ==
                (r.Id, r.W, r.D, r.L, r.GF, r.GA, r.Pts, r.GD, 2 * (ids.Length - 1)), $"Puan tablosu {r.Id}");
        }
        return ranked;
    }

    // Normal kariyerin sonucu ne olursa olsun insan takımını son sırada da dene.
    // Yalnız deneme dünyasında, takvimi ilerletmeden geçici fikstür kullan.
    private void CheckRelegationBoundary()
    {
        var original = world.Fixture;
        var human = world.GetHumanClub(0).Id;
        var ai = world.SuperLigClubIds.Where(id => id != human).ToArray();
        try
        {
            foreach (bool last in new[] { true, false })
            {
                var order = last ? ai.Append(human).ToArray() : ai.Prepend(human).ToArray();
                world.Fixture = new Fixture();
                for (int i = 0; i < order.Length; i++)
                for (int j = 0; j < order.Length; j++)
                    if (i != j) world.Fixture.Matches.Add(new Match
                    {
                        HomeClubId = order[i], AwayClubId = order[j], Played = true,
                        HomeGoals = i < j ? 1 : 0, AwayGoals = i > j ? 1 : 0
                    });
                Expect(Promotion.LeagueOrder(world).SequenceEqual(order) &&
                    Promotion.RelegatedIds(world).SequenceEqual(ai.TakeLast(3)), "İnsan takımı ve düşme sınırı");
            }
        }
        finally { world.Fixture = original; }
    }

    private static int PlayoffWinner(Tie tie)
    {
        var games = tie.Second == null ? new[] { tie.First } : new[] { tie.First, tie.Second };
        Expect(games.All(m => m.Played), "Oynanmamış play-off");
        int diff = games.Sum(m => (m.HomeClubId == tie.HighId ? 1 : -1) * (m.HomeGoals - m.AwayGoals));
        int winner = diff == 0 ? games[^1].ShootoutWinnerId ?? -1 : diff > 0 ? tie.HighId : tie.LowId;
        Expect(winner >= 0 && winner == tie.WinnerId, "Play-off skorları");
        return winner;
    }

    public void Standings(TextWriter output)
    {
        var session = StartCareer();
        CheckRelegationBoundary();
        output.WriteLine("season,division,rank,club,human,wins,draws,losses,gf,ga,gd,points,movement");
        for (int run = 0; run < count; run++)
        {
            int year = world.Calendar.Season;
            int[] upper = world.SuperLigClubIds.ToArray(), lower = world.ChampionshipClubIds.ToArray();
            Expect(upper.Length == 20 && lower.Length == 24, "Lig boyutu");
            for (int day = 0; day < 400 && world.Calendar.Season == year; day++)
            {
                var today = world.Calendar.Today;
                var result = session.Execute(new ContinueCommand { Seat = 0 });
                Expect(result.Ok, result.Message ?? "Gün ilerletilemedi");
                session.FinishDayEndIfPending();
                Expect(world.Calendar.Today > today, "Takvim durdu");
            }
            Expect(world.Calendar.Season == year + 1, "Sezon değişmedi");
            var archive = world.History.Single(x => x.Season == year);
            Expect(upper.SequenceEqual(archive.SuperLigClubIds) && lower.SequenceEqual(archive.ChampionshipClubIds),
                "Biten sezonun kulüpleri");
            var table = FinalTable(upper, archive.Fixture, archive.LeagueOrder);
            var second = FinalTable(lower, archive.ChampionshipFixture, archive.ChampionshipOrder);
            var po = archive.ChampionshipPlayoff;
            Expect(po.Stage == PlayoffStage.Finished && po.SeedIds.SequenceEqual(second.Skip(2).Take(4).Select(x => x.Id))
                && po.AllMatches.Count() == 5 && po.SemiFinals.Count == 2, "Play-off katılımı");
            var finalists = po.SemiFinals.Select(PlayoffWinner).ToHashSet();
            Expect(finalists.SetEquals(new[] { po.Final.HighId, po.Final.LowId }), "Finalistler");
            int winner = PlayoffWinner(po.Final);
            var down = table.Where(x => !world.GetClub(x.Id).IsHuman).TakeLast(3).Select(x => x.Id).ToArray();
            var up = new[] { second[0].Id, second[1].Id, winner };
            Expect(winner == po.WinnerId && archive.PromotedIds.SequenceEqual(up)
                && archive.RelegatedIds.SequenceEqual(down), "Çıkan ve düşen kulüpler");
            var next = upper.Except(down).Concat(up).ToHashSet();
            var nextLower = world.ChampionshipClubIds.ToArray();
            Expect(next.SetEquals(world.SuperLigClubIds) && world.SuperLigClubIds.Count == upper.Length &&
                nextLower.Length == lower.Length && !next.Overlaps(nextLower) && down.All(nextLower.Contains) &&
                lower.Except(up).Except(archive.ChampionshipRelegatedIds).All(nextLower.Contains),
                "Yeni sezonun lig üyeliği");
            Expect(next.All(id => world.GetClub(id).InSuperLig && !world.GetClub(id).InChampionship) &&
                nextLower.All(id => world.GetClub(id).InChampionship && !world.GetClub(id).InSuperLig), "Kulüp lig işareti");
            CheckFixture(next.ToArray(), world.Fixture, false);
            CheckFixture(nextLower, world.ChampionshipFixture, false);

            var loaded = SaveGame.FromBytes(SaveGame.ToBytes(session, 0), out _).World;
            var saved = loaded.History.Single(x => x.Season == year);
            Expect(saved.LeagueOrder.SequenceEqual(archive.LeagueOrder) &&
                saved.ChampionshipOrder.SequenceEqual(archive.ChampionshipOrder) &&
                saved.PromotedIds.SequenceEqual(up) && saved.RelegatedIds.SequenceEqual(down) &&
                next.SetEquals(loaded.SuperLigClubIds) && nextLower.SequenceEqual(loaded.ChampionshipClubIds),
                "Yeniden yüklenen arşiv ve ligler");
            foreach (var list in new[] { table, second })
            for (int i = 0; i < list.Length; i++)
            {
                var r = list[i];
                var change = down.Contains(r.Id) ? "down" : winner == r.Id ? "playoff" :
                    up.Contains(r.Id) ? "direct" : archive.ChampionshipRelegatedIds.Contains(r.Id) ? "lower" : "stay";
                int human = world.GetClub(r.Id).IsHuman ? 1 : 0;
                output.WriteLine($"{year},{(list == table ? 1 : 2)},{i+1},{r.Id},{human},{r.W},{r.D},{r.L},{r.GF},{r.GA},{r.GD},{r.Pts},{change}");
            }
            output.Flush();
            Console.WriteLine($"Sezon {year} geçti, düşen {string.Join(",", down)}, çıkan {string.Join(",", up)}");
        }
    }
}
