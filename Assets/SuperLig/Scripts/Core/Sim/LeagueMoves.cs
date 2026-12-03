using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>Puan tablosunun bir satırı (bitiş sırasıyla saklanır: SeasonArchive.Leagues).</summary>
    public sealed class LeagueRow
    {
        public int ClubId, P, W, D, L, GF, GA, Pts;
        public int GD => GF - GA;
    }

    /// <summary>
    /// ÇIKMA VE DÜŞME — ARKA PLAN LİGLERİ VE CHAMPIONSHIP ↔ LEAGUE ONE (karar; tasarım §2.11). Sezon geçişinde (GameSession.SeasonRollover) biten sezonun tablolarından hesaplanır
    /// (<see cref="Compute"/>), arşive yazılır (SeasonArchive.Leagues) ve uygulanır (<see cref="Apply"/>); ardından WorldGen.LeagueBuilder.NewSeason yeni kulüplerle fikstürü çeker.
    ///  · KİMLER: aynı ülkenin OYNANAN ardışık iki kademesi (kademe t ve t + 1) arasında. Alt kademesi oynanmayan ligden düşen, üst kademesi oynanmayan ligden çıkan olmaz.
    ///    Ligimizin ülkesinde Championship (kademe 2) ile bir altındaki arka plan ligi (League One) da böyle bağlanır; Premier League ↔ Championship kendi kuralıyla sürer (Sim.Promotion).
    ///  · KAÇ KULÜP: üst kademenin FM kuralındaki düşen sayısı (League.Relegation; kademede birden çok lig varsa toplamı). Üstte kural yoksa alt kademenin kuralından: doğrudan çıkan sayısı +
    ///    play-off'u olan her lig için bir yer (League.Promotion, League.Playoff). İkisinde de kural yoksa GameConfig.LeagueDefaultMoves. Sayı, iki kademeden küçüğünün kulüp sayısının yarısını aşmaz.
    ///  · DÜŞENLER: üst ligin son sıraları (kademede birden çok lig varsa her ligden kendi düşen sayısı kadar; kural yoksa eşit bölünür).
    ///  · ÇIKANLAR: play-off oynanmaz — yer sıradaki kulübe geçer. Alt kademenin bütün kulüpleri kendi ligindeki sırasına, eşit sırada maç başına puana, maç başına averaja, maç başına gole,
    ///    ada göre dizilir; ilk n kulüp çıkar (tek ligde ilk n; iki grupta dört yer → her grubun ilk ikisi; üç grupta üç yer → üç grup birincisi).
    ///  · NEREYE: her lig verdiği kadar kulüp alır — ligin kulüp sayısı değişmez. Kademede birden çok lig (grup) varsa gelen kulüp o an en çok açığı olan gruba yazılır (eşitlikte anahtar sırası).
    /// Sıra Sim.Promotion.Order ile aynıdır (puan, averaj, atılan gol, ad). Hepsi dünyadan deterministiktir: her kopya aynı kulüpleri taşır.
    /// </summary>
    public static class LeagueMoves
    {
        /// <summary>Ligimizin ülkesinde Championship'in kademesi (Premier League 1).</summary>
        public const int ChampionshipTier = 2;

        /// <summary>Bir kulübün lig değişimi. Anahtar Championship'in anahtarı olabilir (<see cref="Plan.ChampionshipKey"/>): o lig World.Leagues'te değildir.</summary>
        public sealed class Move
        {
            public int ClubId; public string FromKey = "", ToKey = ""; public bool Up;
        }

        /// <summary>Biten sezonun planı: liglerin son tabloları ve kulüp hareketleri.</summary>
        public sealed class Plan
        {
            public string ChampionshipKey = "";
            /// <summary>Lig anahtarı → son tablo (bitiş sırasıyla).</summary>
            public Dictionary<string, List<LeagueRow>> Tables { get; } = new Dictionary<string, List<LeagueRow>>(StringComparer.Ordinal);
            public List<Move> Moves { get; } = new List<Move>();
            public IEnumerable<int> UpFrom(string key) => Moves.Where(m => m.Up && m.FromKey == key).Select(m => m.ClubId);
            public IEnumerable<int> DownFrom(string key) => Moves.Where(m => !m.Up && m.FromKey == key).Select(m => m.ClubId);
        }

        /// <summary>Puan tablosu, bitiş sırasıyla (Sim.Promotion.Order ile aynı sıra: puan, averaj, atılan gol, ad, numara). Yalnız verilen kulüplerin kendi aralarındaki oynanmış maçlar sayılır.</summary>
        public static List<LeagueRow> Table(World w, IEnumerable<int> clubIds, IEnumerable<Match> matches)
        {
            var rows = new Dictionary<int, LeagueRow>(); foreach (int id in clubIds) rows[id] = new LeagueRow { ClubId = id };
            foreach (var m in matches)
            {
                if (!m.Played || !rows.TryGetValue(m.HomeClubId, out var h) || !rows.TryGetValue(m.AwayClubId, out var a)) continue;
                h.P++; a.P++; h.GF += m.HomeGoals; h.GA += m.AwayGoals; a.GF += m.AwayGoals; a.GA += m.HomeGoals;
                if (m.HomeGoals > m.AwayGoals) { h.W++; a.L++; h.Pts += 3; }
                else if (m.HomeGoals < m.AwayGoals) { a.W++; h.L++; a.Pts += 3; }
                else { h.D++; a.D++; h.Pts++; a.Pts++; }
            }
            return rows.Values.OrderByDescending(r => r.Pts).ThenByDescending(r => r.GD).ThenByDescending(r => r.GF)
                .ThenBy(r => w.GetClub(r.ClubId)?.Name ?? "", StringComparer.Ordinal).ThenBy(r => r.ClubId).ToList();
        }

        /// <summary>İki kademe arasında yer değiştiren kulüp sayısı (bkz. sınıf özeti). upper null: üst lig Championship (kuralı alt ligden okunur).</summary>
        public static int Count(IList<League> upper, int upperClubs, IList<League> lower)
        {
            int n = upper?.Sum(l => l.Relegation) ?? 0;
            if (n <= 0) n = lower.Sum(l => l.Promotion + (l.Playoff > 0 ? 1 : 0));
            if (n <= 0) n = GameConfig.Current.LeagueDefaultMoves;
            int cap = Math.Min(upperClubs, lower.Sum(l => l.ClubIds.Count)) / 2;
            return Math.Max(0, Math.Min(n, cap));
        }

        /// <summary>Biten sezonun planı. keep: yerinden oynatılmayacak kulüpler (Championship'ten Premier League'e çıkanlar).</summary>
        public static Plan Compute(World w, IEnumerable<int> keep = null)
        {
            var plan = new Plan { ChampionshipKey = (w.Settings.LeagueCountry ?? "") + " - Championship" };
            var fixedIds = new HashSet<int>(keep ?? Enumerable.Empty<int>());
            foreach (var lg in w.Leagues) plan.Tables[lg.Key] = Table(w, lg.ClubIds, lg.Fixture.Matches);
            foreach (var country in w.Leagues.Where(l => l.Tier > 0).GroupBy(l => l.Country ?? "", StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var byTier = country.GroupBy(l => l.Tier).ToDictionary(g => g.Key, g => g.OrderBy(l => l.Key, StringComparer.Ordinal).ToList());
                foreach (int tier in byTier.Keys.OrderBy(t => t).ToList())
                    if (byTier.TryGetValue(tier + 1, out var lower)) Exchange(w, plan, byTier[tier], lower, fixedIds);
                // Ligimizin ülkesi: Championship ↔ bir altındaki arka plan ligi
                if (country.Key == (w.Settings.LeagueCountry ?? "") && w.ChampionshipFixture != null && w.ChampionshipClubIds.Count > 0 && byTier.TryGetValue(ChampionshipTier + 1, out var below))
                    Exchange(w, plan, null, below, fixedIds);
            }
            return plan;
        }

        private static void Exchange(World w, Plan plan, List<League> upper, List<League> lower, HashSet<int> fixedIds)
        {
            // Üst kademenin tabloları (Championship: kendi fikstüründen)
            var upTables = new List<(string key, List<LeagueRow> rows, int rule)>();
            if (upper == null) upTables.Add((plan.ChampionshipKey, Table(w, w.ChampionshipClubIds, w.ChampionshipFixture.Matches), 0));
            else foreach (var l in upper) upTables.Add((l.Key, plan.Tables[l.Key], l.Relegation));
            int n = Count(upper, upTables.Sum(t => t.rows.Count), lower);
            if (n <= 0) return;

            // Düşenler: her üst ligden kendi kuralı kadar (toplam n'e uyuyorsa), yoksa eşit pay; ligin son sıralarından
            var share = new int[upTables.Count];
            if (upTables.Sum(t => t.rule) == n) for (int i = 0; i < share.Length; i++) share[i] = upTables[i].rule;
            else for (int i = 0; i < n; i++) share[i % share.Length]++;
            var down = new List<(int id, string from)>();
            for (int i = 0; i < upTables.Count; i++)
            {
                var rows = upTables[i].rows; var picked = new List<int>();
                for (int k = rows.Count - 1; k >= 0 && picked.Count < share[i]; k--) if (!fixedIds.Contains(rows[k].ClubId)) picked.Insert(0, rows[k].ClubId);
                foreach (int id in picked) down.Add((id, upTables[i].key));
            }

            // Çıkanlar: alt kademenin kulüpleri — ligindeki sıra, sonra maç başına puan, averaj, gol, ad
            var cand = new List<(int id, string from, int rank, double ppg, double gdpg, double gfpg, string name)>();
            foreach (var l in lower)
            {
                var rows = plan.Tables[l.Key];
                for (int k = 0; k < rows.Count; k++)
                {
                    var r = rows[k]; double p = Math.Max(1, r.P);
                    cand.Add((r.ClubId, l.Key, k + 1, r.Pts / p, r.GD / p, r.GF / p, w.GetClub(r.ClubId)?.Name ?? ""));
                }
            }
            var up = cand.OrderBy(c => c.rank).ThenByDescending(c => c.ppg).ThenByDescending(c => c.gdpg).ThenByDescending(c => c.gfpg)
                .ThenBy(c => c.name, StringComparer.Ordinal).ThenBy(c => c.id).Take(Math.Min(n, down.Count)).ToList();
            if (up.Count < down.Count) down = down.Skip(down.Count - up.Count).ToList();   // düşen kadar çıkan
            if (up.Count == 0) return;

            // Hedef lig: her lig verdiği kadar kulüp alır (kulüp sayısı değişmez). Gelen kulüp, o an en çok açığı olan lige (eşitlikte anahtar sırasıyla) yazılır
            var gap = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var t in upTables) gap[t.key] = 0;
            foreach (var l in lower) gap[l.Key] = 0;
            foreach (var d in down) gap[d.from]++;
            foreach (var u in up) gap[u.from]++;
            string Neediest(IEnumerable<string> keys) => keys.OrderByDescending(k => gap[k]).ThenBy(k => k, StringComparer.Ordinal).First();
            foreach (var d in down) { string to = Neediest(lower.Select(l => l.Key)); gap[to]--; plan.Moves.Add(new Move { ClubId = d.id, FromKey = d.from, ToKey = to, Up = false }); }
            foreach (var u in up) { string to = Neediest(upTables.Select(t => t.key)); gap[to]--; plan.Moves.Add(new Move { ClubId = u.id, FromKey = u.from, ToKey = to, Up = true }); }
        }

        /// <summary>Planı uygular: kulübün ligi (Club.LeagueKey / LeagueName) ve ligin kulüp listesi değişir; Championship'e çıkan ve Championship'ten düşen kulüpte Club.InChampionship ve
        /// World.ChampionshipClubIds. Fikstürler yenilenmeden önce çağrılır (arka plan liglerinin kulüpleri LeagueBuilder.NewSeason'da kulübün liginden yeniden okunur).</summary>
        public static void Apply(World w, Plan plan)
        {
            if (plan == null || plan.Moves.Count == 0) return;
            string champName = Name(plan.ChampionshipKey);
            foreach (var m in plan.Moves)
            {
                var c = w.GetClub(m.ClubId); if (c == null) continue;
                if (m.FromKey == plan.ChampionshipKey) { c.InChampionship = false; w.ChampionshipClubIds.Remove(c.Id); }
                else w.GetLeague(m.FromKey)?.ClubIds.Remove(c.Id);
                if (m.ToKey == plan.ChampionshipKey)
                {
                    c.InChampionship = true; if (!w.ChampionshipClubIds.Contains(c.Id)) w.ChampionshipClubIds.Add(c.Id);
                    c.LeagueKey = plan.ChampionshipKey; c.LeagueName = champName;
                }
                else
                {
                    var to = w.GetLeague(m.ToKey);
                    if (to != null && !to.ClubIds.Contains(c.Id)) to.ClubIds.Add(c.Id);
                    c.LeagueKey = m.ToKey; c.LeagueName = to?.Name ?? Name(m.ToKey);
                }
            }
            w.LeaguesChanged();
        }

        /// <summary>Lig anahtarından ligin adı ("England - Championship" → "Championship").</summary>
        public static string Name(string key) { int sep = (key ?? "").IndexOf(" - ", StringComparison.Ordinal); return sep >= 0 ? key.Substring(sep + 3) : key ?? ""; }
    }
}
