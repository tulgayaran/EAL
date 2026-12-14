using System;
using System.Collections.Generic;
using System.Linq;

namespace SuperLig.Core.Sim
{
    public enum EuroStage { LeaguePhase, Playoffs, RoundOf16, QuarterFinals, SemiFinals, Final, Finished }

    /// <summary>Eleme eşleşmesi: iki ayak (ilk ayak düşük sıralı takımın evinde, rövanş yüksek sıralının); final tek maç (First; Second yok).</summary>
    public sealed class Tie
    {
        public int HighId { get; set; }     // lig evresi sırası daha iyi olan (rövanşı evinde oynar)
        public int LowId { get; set; }
        public Match First { get; set; }
        public Match Second { get; set; }
        public int? WinnerId { get; set; }
        /// <summary>Toplam skor eşitse penaltı atışlarını kazanan (belirleyici maçın atışları — Knockouts.ShootoutWinner).</summary>
        public int? PenaltyWinnerId { get; set; }

        public bool Decided => WinnerId.HasValue;
        public bool Complete => First != null && First.Played && (Second == null || Second.Played);
        public int GoalsOf(int clubId)
        {
            int g = 0;
            foreach (var m in new[] { First, Second }) { if (m == null || !m.Played) continue; g += m.HomeClubId == clubId ? m.HomeGoals : m.AwayGoals; }
            return g;
        }
        /// <summary>Skor (toplam), her zaman LowId – HighId sırasıyla (tek maçlı finalde ev sahibi HighId'dir; ev–deplasman sırası arayüzdeki ad sırasıyla çelişiyordu).</summary>
        public string Aggregate => First != null && First.Played ? $"{GoalsOf(LowId)}-{GoalsOf(HighId)}" : "";
    }

    public sealed class KnockoutRound
    {
        public EuroStage Stage { get; set; }
        public string Name { get; set; }
        public List<Tie> Ties { get; } = new List<Tie>();
        public bool Complete => Ties.All(t => t.Complete);
        public bool Decided => Ties.All(t => t.Decided);
    }

    /// <summary>
    /// Avrupa kupası (Şampiyonlar Ligi ve Avrupa Ligi aynı sınıf): 36 takım, İSVİÇRE USULÜ lig evresi — 4 torba (9'ar; güç sırasına göre), her takım her torbadan
    /// 2 rakiple (1 ev, 1 deplasman) toplam 8 maç, 8 maç günü; tek tablo. İlk 8 doğrudan son 16'ya, 9–24 play-off (9–16 seri başı; rövanş seri başının evinde),
    /// 25–36 elenir. Son 16 · çeyrek · yarı rövanşlı, final tek maç. Tur geçişleri <see cref="TryAdvance"/> ile (maçlar oynandıkça; maç motoru gelince).
    /// Kurulum: <see cref="Create"/> (eşleştirme + maç günlerine dağıtma seed ile deterministik).
    /// </summary>
    public sealed class EuroCompetition
    {
        public const int Teams = 36, Pots = 4, LeagueMatchdays = 8;

        public CompetitionKind Kind { get; set; }
        public string Name { get; set; }
        public string ShortName { get; set; }
        public List<int> ClubIds { get; } = new List<int>();
        /// <summary>Kulüp → torba (1–4).</summary>
        public Dictionary<int, int> Pot { get; } = new Dictionary<int, int>();
        public List<Match> League { get; } = new List<Match>();
        public List<KnockoutRound> Rounds { get; } = new List<KnockoutRound>();
        public EuroStage Stage { get; set; } = EuroStage.LeaguePhase;
        public int? WinnerId { get; set; }
        public EuroDates Dates { get; set; }

        public IEnumerable<Match> AllMatches => League.Concat(Rounds.SelectMany(r => r.Ties).SelectMany(t => new[] { t.First, t.Second }).Where(m => m != null));
        public IEnumerable<Match> MatchesOf(int clubId) => AllMatches.Where(m => m.HomeClubId == clubId || m.AwayClubId == clubId);
        public bool Has(int clubId) => ClubIds.Contains(clubId);
        /// <summary>Kulüp yarışmada yoluna devam ediyor mu: lig evresi sürerken katılan herkes; sonrasında lig evresini ilk 24'te bitirmiş ve hiçbir eşleşmeyi kaybetmemiş kulüp
        /// (ilk sekizde bitirip son 16'yı bekleyen de). Yarışma bittiyse yalnız şampiyon.</summary>
        public bool Alive(int clubId)
        {
            if (!Has(clubId)) return false;
            if (Stage == EuroStage.Finished) return WinnerId == clubId;
            if (Stage == EuroStage.LeaguePhase) return true;
            foreach (var r in Rounds) { var t = r.Ties.FirstOrDefault(x => x.HighId == clubId || x.LowId == clubId); if (t != null && t.Decided && t.WinnerId != clubId) return false; }
            return RankOf(clubId) <= 24;
        }
        public bool LeagueComplete => League.Count > 0 && League.All(m => m.Played);
        public int LeagueMatchdaysPlayed => League.Count == 0 ? 0 : Enumerable.Range(1, LeagueMatchdays).Count(md => League.Where(m => m.Round == md).All(m => m.Played));
        public KnockoutRound CurrentRound => Rounds.LastOrDefault();

        public static string StageName(EuroStage s) => s switch
        {
            EuroStage.LeaguePhase => "League phase", EuroStage.Playoffs => "Knockout play-offs", EuroStage.RoundOf16 => "Round of 16",
            EuroStage.QuarterFinals => "Quarter-finals", EuroStage.SemiFinals => "Semi-finals", EuroStage.Final => "Final", _ => "Finished"
        };

        /// <summary>Maçın etiketi (fikstür listesi): "Matchday 3", "Play-off · 1st leg", "Final"; Championship play-off'unda "Play-off semi-final · 1st leg", "Play-off final · Wembley".</summary>
        public static string MatchLabel(Match m)
        {
            if (ChampionshipPlayoff.IsPlayoff(m)) return ChampionshipPlayoff.MatchLabel(m);
            if (m.Competition == CompetitionKind.SuperLig || m.Competition == CompetitionKind.Championship || m.Competition == CompetitionKind.League) return $"Matchday {m.Round}";   // lig maçı (Championship de: eskiden "League phase · Matchday" çıkıyordu)
            if (m.Competition == CompetitionKind.FaCup) return DomesticCup.MatchLabel(m);
            if (m.Competition == CompetitionKind.LeagueCup) return LeagueCup.MatchLabel(m);
            if (m.Competition == CompetitionKind.CommunityShield) return CommunityShield.MatchLabel(m);
            if (m.Competition == CompetitionKind.Friendly) return "Friendly";
            if (m.Leg == 0) return $"League phase · Matchday {m.Round}";
            var stage = (EuroStage)m.Round;
            if (stage == EuroStage.Final) return "Final";
            return $"{StageName(stage)} · {(m.Leg == 1 ? "1st" : "2nd")} leg";
        }

        public static string KindName(CompetitionKind k) => k switch { CompetitionKind.ChampionsLeague => "Champions League", CompetitionKind.EuropaLeague => "Europa League", CompetitionKind.FaCup => "FA Cup", CompetitionKind.LeagueCup => LeagueCup.DefaultName, CompetitionKind.CommunityShield => CommunityShield.DefaultName, CompetitionKind.Friendly => "Friendly", CompetitionKind.Championship => "Championship", CompetitionKind.League => "League", _ => "Premier League" };
        /// <summary>Maçın yarışmasının adı; arka plan liginde ligin kendi adı ("Bundesliga").</summary>
        public static string KindName(Model.World w, Match m) => m.Competition == CompetitionKind.League ? (w?.LeagueOf(m.HomeClubId)?.Name ?? "League") : KindName(m.Competition);

        // ---------- Kurulum ----------
        /// <summary>
        /// 36 kulüp güç sırasıyla verilir (en güçlü önce); torbalar 9'ar. Eşleştirme: torba içi rastgele bir çevrim (k → k+1'i ağırlar, k−1'e gider);
        /// torbalar arası iki rastgele eşleme (biri ev, biri deplasman; aynı rakip iki kez olmaz). Aynı ülkeden eşleşme olmasın diye 200 deneme, en azı alınır.
        /// Sonra 144 maç 8 maç gününe dağıtılır: her maç gününde herkes tam bir kez oynar (rastgele sıralı geri izlemeli tam eşleme).
        /// </summary>
        public static EuroCompetition Create(CompetitionKind kind, IList<int> clubsByStrength, Func<int, string> countryOf, EuroDates dates, Random rng, List<string> log = null)
        {
            if (clubsByStrength.Count != Teams) throw new ArgumentException($"{Teams} kulüp gerekir, {clubsByStrength.Count} verildi");
            var c = new EuroCompetition { Kind = kind, Name = KindName(kind), ShortName = kind == CompetitionKind.ChampionsLeague ? "CL" : kind == CompetitionKind.EuropaLeague ? "EL" : kind.ToString(), Dates = dates };
            c.ClubIds.AddRange(clubsByStrength);
            for (int i = 0; i < Teams; i++) c.Pot[clubsByStrength[i]] = i / (Teams / Pots) + 1;

            List<(int home, int away)> best = null; int bestClash = int.MaxValue;
            for (int attempt = 0; attempt < 200 && bestClash > 0; attempt++)
            {
                var pairs = Pairings(c, rng);
                int clash = pairs.Count(p => countryOf(p.home) != null && countryOf(p.home) == countryOf(p.away));
                if (clash < bestClash) { bestClash = clash; best = pairs; }
            }
            log?.Add($"{c.Name}: eşleştirme — aynı ülke eşleşmesi {bestClash}");

            List<Match> matches = null;
            for (int attempt = 0; attempt < 300 && matches == null; attempt++) matches = AssignMatchdays(best, c.ClubIds, rng);
            if (matches == null) throw new InvalidOperationException("maç günü dağıtımı başarısız");
            foreach (var m in matches) { m.Competition = kind; m.Date = dates.League[m.Round - 1]; }
            c.League.AddRange(matches.OrderBy(m => m.Round).ThenBy(m => m.HomeClubId));
            return c;
        }

        private static List<(int home, int away)> Pairings(EuroCompetition c, Random rng)
        {
            var pots = Enumerable.Range(1, Pots).Select(p => c.ClubIds.Where(id => c.Pot[id] == p).OrderBy(_ => rng.Next()).ToList()).ToList();
            var pairs = new List<(int, int)>();
            // torba içi: çevrim
            foreach (var pot in pots) for (int k = 0; k < pot.Count; k++) pairs.Add((pot[k], pot[(k + 1) % pot.Count]));
            // torbalar arası: iki eşleme (ev + deplasman), ikinci eşleme ilkinden farklı rakip
            for (int i = 0; i < Pots; i++)
                for (int j = i + 1; j < Pots; j++)
                {
                    var a = pots[i]; var b = pots[j]; int n = a.Count;
                    var s1 = Enumerable.Range(0, n).OrderBy(_ => rng.Next()).ToArray();   // a[k] ev sahibi, b[s1[k]] konuk
                    int[] s2;
                    do { s2 = Enumerable.Range(0, n).OrderBy(_ => rng.Next()).ToArray(); } while (Enumerable.Range(0, n).Any(k => s2[k] == s1[k]));
                    for (int k = 0; k < n; k++) { pairs.Add((a[k], b[s1[k]])); pairs.Add((b[s2[k]], a[k])); }
                }
            return pairs;
        }

        /// <summary>144 eşleşmeyi 8 maç gününe dağıtır: her gün 18 maç, herkes bir kez. Başarısız olursa null (yeniden denenir).</summary>
        private static List<Match> AssignMatchdays(List<(int home, int away)> pairs, List<int> clubs, Random rng)
        {
            var remaining = pairs.OrderBy(_ => rng.Next()).ToList();
            var result = new List<Match>();
            for (int md = 1; md <= LeagueMatchdays; md++)
            {
                var chosen = new List<(int home, int away)>();
                var used = new HashSet<int>();
                var order = clubs.OrderBy(_ => rng.Next()).ToList();
                if (!Matching(order, remaining, used, chosen, 0)) return null;
                foreach (var p in chosen) { remaining.Remove(p); result.Add(new Match { Round = md, HomeClubId = p.home, AwayClubId = p.away }); }
            }
            return result;
        }

        private static bool Matching(List<int> order, List<(int home, int away)> remaining, HashSet<int> used, List<(int home, int away)> chosen, int idx)
        {
            while (idx < order.Count && used.Contains(order[idx])) idx++;
            if (idx >= order.Count) return true;
            int club = order[idx];
            foreach (var p in remaining)
            {
                if (chosen.Contains(p)) continue;
                int other = p.home == club ? p.away : p.away == club ? p.home : -1;
                if (other < 0 || used.Contains(other)) continue;
                used.Add(club); used.Add(other); chosen.Add(p);
                if (Matching(order, remaining, used, chosen, idx + 1)) return true;
                used.Remove(club); used.Remove(other); chosen.RemoveAt(chosen.Count - 1);
            }
            return false;
        }

        // ---------- Puan durumu ----------
        public sealed class Standing
        {
            public int Rank; public int ClubId; public int P, W, D, L, GF, GA, Pts; public int GD => GF - GA;
            /// <summary>1 = ilk 8 (son 16), 2 = 9–24 (play-off), 3 = 25–36 (elendi).</summary>
            public int Zone => Rank <= 8 ? 1 : Rank <= 24 ? 2 : 3;
        }

        /// <param name="live">Canlı skorlar (LATEST SCORES): lig evresinin günün henüz işlenmemiş maçları o anki skorlarıyla, sanki bitmiş gibi sayılır (lig tablosundaki canlı kuralla aynı). null = yalnız oynanmışlar.</param>
        public List<Standing> Standings(Func<int, string> nameOf = null, IEnumerable<(int home, int away, int hg, int ag)> live = null)
        {
            var rows = ClubIds.ToDictionary(id => id, id => new Standing { ClubId = id });
            void Add(int hId, int aId, int hg, int ag)
            {
                if (!rows.TryGetValue(hId, out var h) || !rows.TryGetValue(aId, out var a)) return;
                h.P++; a.P++; h.GF += hg; h.GA += ag; a.GF += ag; a.GA += hg;
                if (hg > ag) { h.W++; a.L++; h.Pts += 3; }
                else if (hg < ag) { a.W++; h.L++; a.Pts += 3; }
                else { h.D++; a.D++; h.Pts++; a.Pts++; }
            }
            foreach (var m in League.Where(m => m.Played)) Add(m.HomeClubId, m.AwayClubId, m.HomeGoals, m.AwayGoals);
            if (live != null) foreach (var (hId, aId, hg, ag) in live) Add(hId, aId, hg, ag);
            // eşitlik: puan, averaj, atılan gol, güç sırası (kulüp listesindeki yer)
            var list = rows.Values.OrderByDescending(r => r.Pts).ThenByDescending(r => r.GD).ThenByDescending(r => r.GF).ThenBy(r => ClubIds.IndexOf(r.ClubId)).ToList();
            for (int i = 0; i < list.Count; i++) list[i].Rank = i + 1;
            return list;
        }

        public int RankOf(int clubId) => Standings().First(s => s.ClubId == clubId).Rank;

        // ---------- Eleme turları ----------
        /// <summary>Maçlar oynandıkça çağrılır (her gün): lig evresi bitti → play-off; tur bitti → kazananlar belirlenir, sonraki tur kurulur; final bitti → şampiyon.</summary>
        public bool TryAdvance(Random rng, List<string> log = null)
        {
            if (Stage == EuroStage.Finished) return false;
            if (Stage == EuroStage.LeaguePhase)
            {
                if (!LeagueComplete) return false;
                BuildPlayoffs();
                log?.Add($"{Name}: lig evresi bitti → play-off kuruldu ({Rounds.Last().Ties.Count} eşleşme)");
                return true;
            }
            var round = CurrentRound;
            if (round == null || !round.Complete) return false;
            foreach (var t in round.Ties) if (!t.Decided) Decide(t, rng);
            if (Stage == EuroStage.Final)
            {
                WinnerId = round.Ties[0].WinnerId; Stage = EuroStage.Finished;
                log?.Add($"{Name}: final bitti, şampiyon {WinnerId}");
                return true;
            }
            BuildNextRound(round);
            log?.Add($"{Name}: {round.Name} bitti → {CurrentRound.Name} kuruldu");
            return true;
        }

        private void Decide(Tie t, Random rng)
        {
            int gl = t.GoalsOf(t.LowId), gh = t.GoalsOf(t.HighId);
            if (gl != gh) { t.WinnerId = gl > gh ? t.LowId : t.HighId; return; }
            if (!t.PenaltyWinnerId.HasValue) t.PenaltyWinnerId = Knockouts.ShootoutWinner(t) ?? (rng.Next(2) == 0 ? t.LowId : t.HighId);   // atışları kazanan (motor — Knockouts); atışı olmayan berabere eşleşme yalnız eski kayıtta (152 öncesi oynanmış maç) kalır: onda kura
            t.WinnerId = t.PenaltyWinnerId;
        }

        private void BuildPlayoffs()
        {
            var st = Standings();
            var round = new KnockoutRound { Stage = EuroStage.Playoffs, Name = StageName(EuroStage.Playoffs) };
            // 9 v 24, 10 v 23, … 16 v 17 (seri başı 9–16 rövanşı evinde)
            for (int i = 0; i < 8; i++)
            {
                int high = st[8 + i].ClubId, low = st[23 - i].ClubId;
                round.Ties.Add(MakeTie(high, low, EuroStage.Playoffs, Dates.Playoff));
            }
            Rounds.Add(round); Stage = EuroStage.Playoffs;
        }

        private void BuildNextRound(KnockoutRound prev)
        {
            var st = Standings(); int Rank(int id) => st.First(s => s.ClubId == id).Rank;
            var next = new KnockoutRound();
            if (prev.Stage == EuroStage.Playoffs)
            {
                // Son 16: ilk 8 (seri başı) v play-off kazananları — 1. en düşük sıralı kazananla, 2. bir sonrakiyle…
                next.Stage = EuroStage.RoundOf16;
                var seeds = st.Take(8).Select(s => s.ClubId).ToList();
                var winners = prev.Ties.Select(t => t.WinnerId.Value).OrderByDescending(Rank).ToList();   // en düşük sıralı önce
                for (int i = 0; i < 8; i++) next.Ties.Add(MakeTie(seeds[i], winners[i], EuroStage.RoundOf16, Dates.R16));
            }
            else
            {
                next.Stage = prev.Stage + 1;
                var w = prev.Ties.Select(t => t.WinnerId.Value).ToList();
                if (next.Stage == EuroStage.Final)
                {
                    int a = w[0], b = w[1]; int high = Rank(a) <= Rank(b) ? a : b, low = high == a ? b : a;
                    var t = new Tie { HighId = high, LowId = low, First = new Match { Competition = Kind, Round = (int)EuroStage.Final, Leg = 3, Date = Dates.Final, HomeClubId = high, AwayClubId = low } };
                    next.Ties.Add(t);
                }
                else
                {
                    var dates = next.Stage == EuroStage.QuarterFinals ? Dates.QF : Dates.SF;
                    for (int i = 0; i < w.Count / 2; i++)
                    {
                        int a = w[i], b = w[w.Count - 1 - i]; int high = Rank(a) <= Rank(b) ? a : b, low = high == a ? b : a;
                        next.Ties.Add(MakeTie(high, low, next.Stage, dates));
                    }
                }
            }
            next.Name = StageName(next.Stage);
            Rounds.Add(next); Stage = next.Stage;
        }

        private Tie MakeTie(int high, int low, EuroStage stage, DateTime[] dates) => new Tie
        {
            HighId = high, LowId = low,
            First = new Match { Competition = Kind, Round = (int)stage, Leg = 1, Date = dates[0], HomeClubId = low, AwayClubId = high },
            Second = new Match { Competition = Kind, Round = (int)stage, Leg = 2, Date = dates[1], HomeClubId = high, AwayClubId = low }
        };
    }

    /// <summary>Avrupa kupası takvimi: lig evresi 8 hafta (Eylül–Ocak), play-off Şubat, son 16 Mart, çeyrek Nisan, yarı Nisan/Mayıs, final Mayıs sonu (lig bittikten sonra).
    /// Hepsi hafta içi: Şampiyonlar Ligi SALI, Avrupa Ligi PERŞEMBE — lig pazarlarıyla çakışmaz. İki kupa HER ZAMAN AYNI HAFTADA oynar (karar: perşembe, salının iki gün sonrasıdır):
    /// Avrupa haftası olmayan haftaların çarşambası yerli kupalara kalır (DomesticCup.RoundDates, LeagueCup.DefaultDates) — hiçbir kulüp iki gün üst üste oynamaz.</summary>
    public sealed class EuroDates
    {
        public DateTime[] League { get; set; }
        public DateTime[] Playoff { get; set; }
        public DateTime[] R16 { get; set; }
        public DateTime[] QF { get; set; }
        public DateTime[] SF { get; set; }
        public DateTime Final { get; set; }

        /// <summary>Sezon başlangıç yılına göre; verilen ay/gün çapaları o gün ya da sonraki ilk SALIYA çekilir (Şampiyonlar Ligi'nin günü), istenen gün o haftanın günüdür
        /// (perşembe = salı + 2): iki kupa aynı haftada.</summary>
        public static EuroDates For(int seasonStartYear, DayOfWeek day)
        {
            int shift = ((int)day - (int)DayOfWeek.Tuesday + 7) % 7;
            DateTime Snap(int y, int m, int d) { var t = new DateTime(y, m, d); while (t.DayOfWeek != DayOfWeek.Tuesday) t = t.AddDays(1); return t.AddDays(shift); }
            int y0 = seasonStartYear, y1 = seasonStartYear + 1;
            return new EuroDates
            {
                League = new[] { Snap(y0, 9, 14), Snap(y0, 9, 28), Snap(y0, 10, 19), Snap(y0, 11, 2), Snap(y0, 11, 23), Snap(y0, 12, 7), Snap(y1, 1, 18), Snap(y1, 1, 25) },
                Playoff = new[] { Snap(y1, 2, 15), Snap(y1, 2, 22) },
                R16 = new[] { Snap(y1, 3, 8), Snap(y1, 3, 15) },
                QF = new[] { Snap(y1, 4, 5), Snap(y1, 4, 12) },
                SF = new[] { Snap(y1, 4, 26), Snap(y1, 5, 3) },
                Final = Snap(y1, 5, 24)
            };
        }
    }
}
