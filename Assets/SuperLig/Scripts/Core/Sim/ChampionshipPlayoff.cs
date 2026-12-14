using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>Championship play-off'unun evresi. Sayılar kayıtta ve Match.Round'da.</summary>
    public enum PlayoffStage { SemiFinals = 1, Final = 2, Finished = 3 }

    /// <summary>
    /// LİGE ÇIKMA VE LİGDEN DÜŞME (karar; tasarım §2.7): Premier League'in son sırasından yukarı doğru ilk <see cref="Relegated"/> YAPAY ZEKÂ kulübü Championship'e düşer —
    /// insan menajerin kulübü hiçbir sırada düşmez, yeri bir üstündeki yapay zekâ kulübüne geçer. Championship'in ilk <see cref="Direct"/> kulübü doğrudan çıkar; sonraki
    /// <see cref="ChampionshipPlayoff.Teams"/> kulüp play-off oynar (<see cref="ChampionshipPlayoff"/>), kazanan üçüncü çıkan kulüptür. Sıralar kayıtta tutulmaz: oynanmış maçlardan
    /// her seferinde hesaplanır (puan, averaj, atılan gol, ad) — ağda her makinede aynı çıkar. Değişim sezon geçişinde (1 Temmuz) uygulanır; sezon bitene kadar listeler karardır.
    /// </summary>
    public static class Promotion
    {
        /// <summary>Doğrudan çıkan kulüp sayısı (Championship 1. ve 2.) ve düşen kulüp sayısı.</summary>
        public const int Direct = 2, Relegated = 3;

        /// <summary>Lig sırası (en iyi önce): puan, averaj, atılan gol, ad. Yalnız verilen kulüplerin kendi aralarındaki oynanmış maçlar sayılır.</summary>
        public static List<int> Order(World w, IEnumerable<int> clubIds, IEnumerable<Match> matches)
        {
            var rows = clubIds.ToDictionary(id => id, id => (pts: 0, gd: 0, gf: 0));
            foreach (var m in matches)
            {
                if (!m.Played || !rows.ContainsKey(m.HomeClubId) || !rows.ContainsKey(m.AwayClubId)) continue;
                var h = rows[m.HomeClubId]; var a = rows[m.AwayClubId];
                int hp = m.HomeGoals > m.AwayGoals ? 3 : m.HomeGoals == m.AwayGoals ? 1 : 0, ap = m.AwayGoals > m.HomeGoals ? 3 : m.HomeGoals == m.AwayGoals ? 1 : 0;
                rows[m.HomeClubId] = (h.pts + hp, h.gd + m.HomeGoals - m.AwayGoals, h.gf + m.HomeGoals);
                rows[m.AwayClubId] = (a.pts + ap, a.gd + m.AwayGoals - m.HomeGoals, a.gf + m.AwayGoals);
            }
            return rows.OrderByDescending(kv => kv.Value.pts).ThenByDescending(kv => kv.Value.gd).ThenByDescending(kv => kv.Value.gf)
                .ThenBy(kv => w.GetClub(kv.Key)?.Name ?? "", StringComparer.Ordinal).ThenBy(kv => kv.Key).Select(kv => kv.Key).ToList();
        }

        public static List<int> LeagueOrder(World w) => Order(w, w.SuperLigClubIds, w.Fixture.Matches);
        public static List<int> ChampionshipOrder(World w) => w.ChampionshipFixture == null ? new List<int>() : Order(w, w.ChampionshipClubIds, w.ChampionshipFixture.Matches);

        /// <summary>Lig bitti mi (bütün maçları oynandı).</summary>
        public static bool LeagueOver(World w) => w.Fixture.Matches.Count > 0 && w.Fixture.Matches.All(m => m.Played);
        /// <summary>Championship'in lig maçları bitti mi (play-off hariç).</summary>
        public static bool ChampionshipOver(World w) => w.ChampionshipFixture != null && w.ChampionshipFixture.Matches.Count > 0 && w.ChampionshipFixture.Matches.All(m => m.Played);

        /// <summary>Düşecek kulüpler, lig sırasıyla (üstteki önce): son sıradan yukarı doğru ilk <see cref="Relegated"/> yapay zekâ kulübü. Championship kurulmamışsa boş.</summary>
        public static List<int> RelegatedIds(World w)
        {
            var res = new List<int>();
            if (w.ChampionshipFixture == null) return res;
            var order = LeagueOrder(w);
            for (int i = order.Count - 1; i >= 0 && res.Count < Relegated; i--) { var c = w.GetClub(order[i]); if (c != null && !c.IsHuman) res.Insert(0, order[i]); }
            return res;
        }

        /// <summary>Doğrudan çıkan kulüpler (Championship 1. ve 2.), sırayla.</summary>
        public static List<int> DirectIds(World w) => ChampionshipOrder(w).Take(Direct).ToList();

        /// <summary>Çıkan kulüpler: doğrudan çıkanlar + play-off kazananı (belli olduysa).</summary>
        public static List<int> PromotedIds(World w)
        {
            var res = DirectIds(w);
            var po = w.ChampionshipPlayoff;
            if (po != null && po.WinnerId.HasValue && !res.Contains(po.WinnerId.Value)) res.Add(po.WinnerId.Value);
            return res;
        }
    }

    /// <summary>
    /// CHAMPIONSHIP PLAY-OFF'U (karar; tasarım §2.7): Championship'in lig maçları bitince 3.–6. sıradaki dört kulüp üçüncü çıkma yeri için oynar. Yarı finaller iki ayak — 3. v 6. ve 4. v 5.;
    /// ilk maç alt sıradaki kulübün evinde, rövanş üst sıradakinin (<see cref="Tie.HighId"/>). Final tek maç, Wembley'de (tarafsız saha — <see cref="DomesticCup.IsNeutral"/>); sıralamada
    /// "ev sahibi" üst sıradaki finalisttir. Toplam skor (finalde skor) eşitse uzatma, sonra penaltı atışları — maç motoru (Knockouts; Avrupa kupaları ve FA Cup ile aynı).
    /// Günler son lig turuna göre: ilk maçlar <see cref="FirstLegDays"/>, rövanşlar <see cref="SecondLegDays"/>, final <see cref="FinalDays"/> gün sonra (çarşamba · pazartesi · cumartesi;
    /// final sezon sonu gününün arifesi). Maçlar Competition = Championship, Round = <see cref="PlayoffStage"/>, Leg 1 / 2 (yarı final) ve 3 (final) ile kurulur; lig tablosuna girmez
    /// (tablo yalnız World.ChampionshipFixture'dan hesaplanır), World.AllMatches'tedir — gün sonunda öteki maçlarla aynı motorla oynanır.
    /// </summary>
    public sealed class ChampionshipPlayoff
    {
        public const int Teams = 4;
        public const int FirstLegDays = 4, SecondLegDays = 9, FinalDays = 14;
        public const string Name = "Championship play-offs";

        /// <summary>Lig sırasıyla 3.–6. kulüp.</summary>
        public List<int> SeedIds { get; } = new List<int>();
        public List<Tie> SemiFinals { get; } = new List<Tie>();
        /// <summary>Yarı finaller bitince kurulur.</summary>
        public Tie Final { get; set; }
        public PlayoffStage Stage { get; set; } = PlayoffStage.SemiFinals;
        public int? WinnerId { get; set; }
        /// <summary>[0] yarı final ilk maçları, [1] rövanşlar, [2] final.</summary>
        public DateTime[] Dates { get; set; }

        public IEnumerable<Tie> Ties => Final != null ? SemiFinals.Concat(new[] { Final }) : SemiFinals;
        public IEnumerable<Match> AllMatches => Ties.SelectMany(t => new[] { t.First, t.Second }).Where(m => m != null);
        public IEnumerable<Match> MatchesOf(int clubId) => AllMatches.Where(m => m.HomeClubId == clubId || m.AwayClubId == clubId);
        public Tie TieOf(Match m) => Ties.FirstOrDefault(t => t.First == m || t.Second == m);
        public bool Has(int clubId) => SeedIds.Contains(clubId);
        /// <summary>Kulüp play-off'ta yoluna devam ediyor mu (katılıyor ve hiçbir eşleşmeyi kaybetmedi); play-off bittiyse yalnız kazanan.</summary>
        public bool Alive(int clubId)
        {
            if (!Has(clubId)) return false;
            if (Stage == PlayoffStage.Finished) return WinnerId == clubId;
            return !Ties.Any(t => (t.HighId == clubId || t.LowId == clubId) && t.Decided && t.WinnerId != clubId);
        }

        /// <summary>Maç play-off maçı mı (Championship'in lig maçında Leg 0'dır).</summary>
        public static bool IsPlayoff(Match m) => m != null && m.Competition == CompetitionKind.Championship && m.Leg != 0;
        /// <summary>Play-off finali mi (Wembley, tarafsız saha).</summary>
        public static bool IsFinal(Match m) => IsPlayoff(m) && m.Leg == 3;

        public static string StageName(PlayoffStage s) => s == PlayoffStage.SemiFinals ? "Semi-finals" : s == PlayoffStage.Final ? "Final" : "Finished";
        /// <summary>Maçın etiketi: "Play-off semi-final · 1st leg", "Play-off final · Wembley".</summary>
        public static string MatchLabel(Match m) => m.Leg == 3 ? "Play-off final · Wembley" : $"Play-off semi-final · {(m.Leg == 1 ? "1st" : "2nd")} leg";

        public static DateTime[] DefaultDates(DateTime lastLeagueRound) => new[] { lastLeagueRound.Date.AddDays(FirstLegDays), lastLeagueRound.Date.AddDays(SecondLegDays), lastLeagueRound.Date.AddDays(FinalDays) };

        /// <summary>Yarı finalleri kurar: seeds = lig sırasıyla 3.–6. (dört kulüp); 3. v 6. ve 4. v 5.</summary>
        public static ChampionshipPlayoff Create(IList<int> seeds, DateTime[] dates)
        {
            if (seeds.Count != Teams) throw new ArgumentException($"{Teams} kulüp gerekir, {seeds.Count} verildi");
            var p = new ChampionshipPlayoff { Dates = dates };
            p.SeedIds.AddRange(seeds);
            for (int i = 0; i < Teams / 2; i++)
            {
                int high = seeds[i], low = seeds[Teams - 1 - i];
                var t = new Tie { HighId = high, LowId = low };
                t.First = new Match { Competition = CompetitionKind.Championship, Round = (int)PlayoffStage.SemiFinals, Leg = 1, Date = dates[0], HomeClubId = low, AwayClubId = high };
                t.Second = new Match { Competition = CompetitionKind.Championship, Round = (int)PlayoffStage.SemiFinals, Leg = 2, Date = dates[1], HomeClubId = high, AwayClubId = low };
                p.SemiFinals.Add(t);
            }
            return p;
        }

        /// <summary>Maçlar oynandıkça çağrılır (her gün): yarı finaller bitti → kazananlar belirlenir, final kurulur; final bitti → kazanan çıkar.</summary>
        public bool TryAdvance(Random rng, List<string> log = null)
        {
            if (Stage == PlayoffStage.Finished) return false;
            if (Stage == PlayoffStage.SemiFinals)
            {
                if (!SemiFinals.All(t => t.Complete)) return false;
                foreach (var t in SemiFinals) if (!t.Decided) Decide(t, rng);
                // Finalde sıralamadaki "ev sahibi" lig sırası daha iyi olan finalisttir (saha tarafsız)
                var w = SemiFinals.Select(t => t.WinnerId.Value).OrderBy(id => SeedIds.IndexOf(id)).ToList();
                Final = new Tie { HighId = w[0], LowId = w[1] };
                Final.First = new Match { Competition = CompetitionKind.Championship, Round = (int)PlayoffStage.Final, Leg = 3, Date = Dates[2], HomeClubId = w[0], AwayClubId = w[1] };
                Stage = PlayoffStage.Final;
                log?.Add($"{Name}: yarı finaller bitti → final kuruldu ({w[0]} v {w[1]}, {Dates[2]:dd.MM.yyyy})");
                return true;
            }
            if (Final == null || !Final.Complete) return false;
            if (!Final.Decided) Decide(Final, rng);
            WinnerId = Final.WinnerId; Stage = PlayoffStage.Finished;
            log?.Add($"{Name}: final bitti, lige çıkan {WinnerId}");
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
