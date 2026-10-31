using System;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Sim.Matches;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// Oyuncu morali: gizli 0–100 puan (Player.MoralePts), kademe (Player.Morale) bundan türer — Superb ≥ 88 · Very Good ≥ 74 · Good ≥ 58 · Okay ≥ 42 · Poor ≥ 26 · Very Poor altı.
    /// Her resmî maçtan sonra kulübün bütün oyuncuları (oynamayan dâhil) sonuçtan etkilenir: galibiyet +4, beraberlik 0, mağlubiyet −5; 3+ farkla +1 / −2 ek;
    /// lig maçından sonra puan tablosundaki yer: son 4 −2, 15.–16. −1, ilk 4 +1; üst üste 3+ resmî mağlubiyette her mağlubiyete −1 daha (çöküş).
    /// Kişisel (20 dk+ oynayan): puan ≥ 7,5 +2, ≥ 7,0 +1, ≤ 6,2 −1; gol ya da asist +1. Oynamayan 22 yaş ve üstü: üst üste 3+ maç kadroda yer bulamayınca her maç −1.
    /// Hazırlık maçı yalnız ±1 (tablo ve seri etkisi yok). Her 3 günde 1 puan 62'ye (Good'un ortası) doğru gevşer: seri bitince moral kendiliğinden toparlanır, galibiyet serisi de sonsuza dek kalmaz.
    /// Ölçek: 6 maçta 1G 2B 3M ve 16. sıra → Good'dan Okay'e (~45); üst üste 4 mağlubiyetle sonuncu → Poor (~38); 4 galibiyetle lider → Very Good (~80). İlk ayar (galibiyet +6 / mağlubiyet −9, tablo −3) 4 maçta lideri 93'e, sonuncuyu 17'ye götürüyordu — çok hızlı.
    /// Oynama süresi mutluluğu (Player.PlayingTimeHappiness) kadro dışı kalma serisinden türer: 0 → Happy (ilk 11'de başladıysa Very Happy), 1–2 → Satisfied, 3–5 → Concerned, 6+ → Unhappy (21 yaş ve altı bir kademe yumuşak).
    /// </summary>
    public static class MoraleModel
    {
        public const int Center = 62;

        public static Morale Of(int pts) => pts >= 88 ? Morale.Superb : pts >= 74 ? Morale.VeryGood : pts >= 58 ? Morale.Good : pts >= 42 ? Morale.Okay : pts >= 26 ? Morale.Poor : Morale.VeryPoor;
        /// <summary>Eski kayıt / kademeden puana: kademenin ortası.</summary>
        public static int PtsOf(Morale m) => m switch { Morale.Superb => 94, Morale.VeryGood => 80, Morale.Good => 65, Morale.Okay => 50, Morale.Poor => 33, _ => 15 };

        public static void Set(Player p, int pts) { p.MoralePts = Math.Max(0, Math.Min(100, pts)); p.Morale = Of(p.MoralePts); }

        /// <summary>Süper Lig'de oynanmış maçlara göre sıra (1 = lider): puan, averaj, atılan gol, ad. Ligde değilse 0.</summary>
        public static int LeagueRank(World w, int clubId)
        {
            if (!w.SuperLigClubIds.Contains(clubId)) return 0;
            var pts = w.SuperLigClubIds.ToDictionary(id => id, id => (p: 0, gd: 0, gf: 0));
            foreach (var m in w.Fixture.Matches)
            {
                if (!m.Played || !pts.ContainsKey(m.HomeClubId) || !pts.ContainsKey(m.AwayClubId)) continue;
                var h = pts[m.HomeClubId]; var a = pts[m.AwayClubId];
                int hp = m.HomeGoals > m.AwayGoals ? 3 : m.HomeGoals == m.AwayGoals ? 1 : 0, ap = m.AwayGoals > m.HomeGoals ? 3 : m.HomeGoals == m.AwayGoals ? 1 : 0;
                pts[m.HomeClubId] = (h.p + hp, h.gd + m.HomeGoals - m.AwayGoals, h.gf + m.HomeGoals);
                pts[m.AwayClubId] = (a.p + ap, a.gd + m.AwayGoals - m.HomeGoals, a.gf + m.AwayGoals);
            }
            var order = pts.OrderByDescending(kv => kv.Value.p).ThenByDescending(kv => kv.Value.gd).ThenByDescending(kv => kv.Value.gf).ThenBy(kv => w.GetClub(kv.Key)?.Name).Select(kv => kv.Key).ToList();
            return order.IndexOf(clubId) + 1;
        }

        /// <summary>Maç sonucu işlendikten sonra (maç Played, skor yazılmış) iki kulübün oyuncularının moralini günceller.</summary>
        public static void AfterMatch(World w, Match m, MatchReport r)
        {
            bool friendly = m.Competition == CompetitionKind.Friendly;
            for (int team = 0; team < 2; team++)
            {
                var club = w.GetClub(team == 0 ? m.HomeClubId : m.AwayClubId); if (club == null) continue;
                int gf = team == 0 ? r.HomeGoals : r.AwayGoals, ga = team == 0 ? r.AwayGoals : r.HomeGoals, diff = gf - ga;
                int res = friendly ? (diff > 0 ? 1 : diff < 0 ? -1 : 0) : diff > 0 ? 4 + (diff >= 3 ? 1 : 0) : diff == 0 ? 0 : -5 - (diff <= -3 ? 2 : 0);
                int table = 0;
                if (m.Competition == CompetitionKind.SuperLig)
                {
                    int rank = LeagueRank(w, club.Id), n = w.SuperLigClubIds.Count;
                    if (rank > 0) table = rank >= n - 3 ? -2 : rank >= n - 5 ? -1 : rank <= 4 ? 1 : 0;
                }
                if (!friendly) club.LossRun = diff < 0 ? club.LossRun + 1 : 0;
                int streak = !friendly && diff < 0 && club.LossRun >= 3 ? -1 : 0;
                var played = r.Players.Where(pm => pm.Team == team).ToDictionary(pm => pm.PlayerId);
                foreach (var p in w.PlayersOf(club))
                {
                    int d = res + table + streak;
                    bool has = played.TryGetValue(p.Id, out var pm) && pm.Played;
                    int mins = has ? pm.MinutesPlayed(r.TotalSeconds) : 0;
                    if (mins >= 20)
                    {
                        if (!friendly) { d += pm.Rating >= 7.5 ? 2 : pm.Rating >= 7.0 ? 1 : pm.Rating <= 6.2 ? -1 : 0; d += Math.Min(1, pm.Goals + pm.Assists); d += Math.Sign(r.ShoutScore[team]); }   // menajerin bağırışları: olumlu karşılananlar olumsuzlardan çoksa +1, azsa −1 (MatchSim.ApplyShout)
                        p.BenchRun = 0;
                        p.PlayingTimeHappiness = pm.Started ? Happiness.VeryHappy : Happiness.Happy;
                    }
                    else if (!friendly)
                    {
                        p.BenchRun++;
                        if (p.BenchRun >= 3 && p.Age >= 22) d -= 1;
                        int run = p.Age <= 21 ? Math.Max(0, p.BenchRun - 2) : p.BenchRun;
                        p.PlayingTimeHappiness = run >= 6 ? Happiness.Unhappy : run >= 3 ? Happiness.Concerned : Happiness.Satisfied;
                    }
                    Set(p, p.MoralePts + d);
                }
            }
        }

        /// <summary>Günlük gevşeme: 3 günde 1 puan merkeze (62) doğru.</summary>
        public static void Daily(Player p, int dayIndex)
        {
            if (dayIndex % 3 != 0 || p.MoralePts == Center) return;
            Set(p, p.MoralePts + (p.MoralePts < Center ? 1 : -1));
        }
    }
}
