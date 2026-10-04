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
        /// Çift devreli fikstür üretir (daire/Berger şablonu). Takımlar seed ile karıştırılıp şablon koltuklarına dizilir;
        /// ikinci devre ilkin ev/deplasman tersidir. Tarihler <paramref name="firstMatchDay"/>'den itibaren haftalık.
        /// Kural: <paramref name="humanIds"/> verilmişse ilk <paramref name="noHumanClashRounds"/> haftada insan–insan maçı olmaz;
        /// şablon bunu sağlayana kadar takım sırası yeniden karıştırılır (deneme sayısı <paramref name="attempts"/>'a yazılır).
        /// </summary>
        public static Fixture Generate(IList<int> clubIds, Random rng, DateTime firstMatchDay, ISet<int> humanIds = null, int noHumanClashRounds = 0, List<string> attempts = null)
        {
            for (int attempt = 1; attempt <= 500; attempt++)
            {
                var f = GenerateOnce(clubIds, rng, firstMatchDay);
                if (humanIds == null || noHumanClashRounds <= 0) return f;
                var clashes = f.Matches.Where(m => m.Round <= noHumanClashRounds && humanIds.Contains(m.HomeClubId) && humanIds.Contains(m.AwayClubId)).ToList();
                attempts?.Add($"Deneme {attempt}: ilk {noHumanClashRounds} haftada insan–insan maçı {clashes.Count}" +
                              (clashes.Count == 0 ? " → GEÇERLİ" : " (" + string.Join(", ", clashes.Select(c => $"{c.Round}. hafta")) + ") → yeniden"));
                if (clashes.Count == 0) return f;
            }
            throw new InvalidOperationException("fikstür kuralı sağlanamadı");
        }

        private static Fixture GenerateOnce(IList<int> clubIds, Random rng, DateTime firstMatchDay)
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
                    bool swap = r % 2 == 1;   // tur tek/çift → ev/deplasman değişir (sabit takım dahil)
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

    /// <summary>Turnuva: lig, iki Avrupa kupası, yerli kupa (ileride).</summary>
    public enum CompetitionKind { SuperLig, ChampionsLeague, EuropaLeague, FaCup, Friendly }

    public sealed class MatchGoal { public int Minute; public int PlayerId; public int ClubId; public bool Penalty; public int AssistId = -1; }

    public sealed class Match
    {
        public int Round { get; set; }
        public DateTime Date { get; set; }
        public int HomeClubId { get; set; }
        public int AwayClubId { get; set; }
        public bool Played { get; set; }
        public int HomeGoals { get; set; }
        public int AwayGoals { get; set; }
        /// <summary>Hangi turnuva (varsayılan lig).</summary>
        public CompetitionKind Competition { get; set; } = CompetitionKind.SuperLig;
        /// <summary>0 = lig / lig evresi, 1–2 = eleme turu ayağı, 3 = tek maçlık final.</summary>
        public int Leg { get; set; }
        public bool IsLeague => Competition == CompetitionKind.SuperLig;
        /// <summary>Maç anahtarı (komut kayıtları ve seed): yarışma, tur, ayak, kulüpler.</summary>
        public string Key => $"{(int)Competition}:{Round}:{Leg}:{HomeClubId}:{AwayClubId}";
        /// <summary>Goller (dakika, oyuncu, kulüp; penaltı) — maç motorundan; fikstür ve sonuç ekranları için.</summary>
        public List<MatchGoal> Goals { get; } = new List<MatchGoal>();
        public override string ToString() => $"{Competition} R{Round}{(Leg > 0 ? "L" + Leg : "")} {Date:dd.MM} {HomeClubId} v {AwayClubId}" + (Played ? $" {HomeGoals}-{AwayGoals}" : "");
    }
}
