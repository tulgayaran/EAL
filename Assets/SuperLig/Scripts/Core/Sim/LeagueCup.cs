using System;
using System.Collections.Generic;
using System.Linq;

namespace SuperLig.Core.Sim
{
    /// <summary>Lig kupası (Carabao Cup) turları. Sayılar kayda ve Match.Round'a girer.</summary>
    public enum LeagueCupStage { FirstRound = 1, SecondRound, ThirdRound, FourthRound, QuarterFinals, SemiFinals, Final, Finished }

    public sealed class LeagueCupRound
    {
        public LeagueCupStage Stage { get; set; }
        public string Name { get; set; }
        public List<Tie> Ties { get; } = new List<Tie>();
        /// <summary>Bu turda maç oynamadan bir sonraki tura geçen kulüpler (kurayla): tur sayıları 3. turun 32 kulübüne denkleşsin diye; olağan alanda boştur.</summary>
        public List<int> Byes { get; } = new List<int>();
        public bool Complete => Ties.All(t => t.Complete);
        public bool Decided => Ties.All(t => t.Decided);
    }

    /// <summary>
    /// LİG KUPASI — CARABAO CUP (karar; tasarım §2.5). Gerçek 2026–27 biçimi: Premier League, Championship, League One ve League Two kulüpleri.
    ///  · 1. tur: Championship (Premier League'den düşen iki kulüp hariç), League One ve League Two kulüpleri.
    ///  · 2. tur: 1. turun kazananları + Avrupa kupasında oynamayan Premier League kulüpleri + Premier League'den düşen iki kulüp (Championship'te ilk sezon: kadro gücü en yüksek iki kulüp).
    ///  · 3. tur: 2. turun kazananları + Avrupa kupasında oynayan kulüpler + İNSAN KULÜPLERİ (insan kulübü her sezon 3. turda girer). 3. tur her zaman 32 kulüptür: alan buna göre
    ///    denkleşir — 1. turda fazla kulüp varsa en zayıfları (kadro gücü) kupaya katılmaz, eksikse kurayla bay geçen olur (Byes).
    ///  · 4. tur 16, çeyrek final 8, yarı final 4 kulüp, final.
    /// Her tur TEK MAÇ (kurada ilk çekilen ev sahibi), yarı final İKİ AYAKLI (toplam skor; ilk ayak ilk çekilenin evinde), final TEK MAÇ Wembley'de (tarafsız saha — DomesticCup.IsNeutral).
    /// Beraberlik (yarı finalde toplamda eşitlik) → doğrudan penaltı atışları; finalde uzatma, sonra penaltı atışları (maç motoru; Knockouts). Seri başı ve bölge ayrımı yok; her turun kurası bir önceki tur bitince çekilir (GameSession.AdvanceLeagueCup).
    /// Turlar ÇARŞAMBA, Avrupa haftaları ve FA Cup çarşambaları dışında (DefaultDates). Şampiyon ödül parası ve menajer başarı puanı alır, Avrupa'ya gitmez.
    /// Kurulum: EuroDraw.RunLeagueCup (draft kapanışı ve sezon geçişi).
    /// </summary>
    public sealed class LeagueCup
    {
        public const int ThirdRoundTeams = 32;
        public const string DefaultName = "Carabao Cup";
        public CompetitionKind Kind => CompetitionKind.LeagueCup;
        public string Name { get; set; } = DefaultName;
        /// <summary>Kupadaki bütün kulüpler (alan denkleşirken katılmayan en zayıflar burada yoktur).</summary>
        public List<int> ClubIds { get; } = new List<int>();
        /// <summary>2. turda giren kulüpler.</summary>
        public List<int> SecondRoundEntrants { get; } = new List<int>();
        /// <summary>3. turda giren kulüpler (Avrupa kupasındakiler ve insan kulüpleri).</summary>
        public List<int> ThirdRoundEntrants { get; } = new List<int>();
        public List<LeagueCupRound> Rounds { get; } = new List<LeagueCupRound>();
        public LeagueCupStage Stage { get; set; } = LeagueCupStage.FirstRound;
        public int? WinnerId { get; set; }
        /// <summary>Tarihler: [0] 1. tur · [1] 2. tur · [2] 3. tur · [3] 4. tur · [4] çeyrek final · [5] yarı final 1. ayak · [6] yarı final 2. ayak · [7] final.</summary>
        public DateTime[] Dates { get; set; }

        public LeagueCupRound CurrentRound => Rounds.LastOrDefault();
        public IEnumerable<Match> AllMatches => Rounds.SelectMany(r => r.Ties).SelectMany(t => new[] { t.First, t.Second }).Where(m => m != null);
        public IEnumerable<Match> MatchesOf(int clubId) => AllMatches.Where(m => m.HomeClubId == clubId || m.AwayClubId == clubId);
        public bool Has(int clubId) => ClubIds.Contains(clubId);
        /// <summary>Kulübün kupaya girdiği tur.</summary>
        public LeagueCupStage EntersAt(int clubId) => ThirdRoundEntrants.Contains(clubId) ? LeagueCupStage.ThirdRound : SecondRoundEntrants.Contains(clubId) ? LeagueCupStage.SecondRound : LeagueCupStage.FirstRound;
        /// <summary>Kulüp hâlâ kupada mı (elenmediyse; girdiği tur henüz gelmediyse de).</summary>
        public bool Alive(int clubId)
        {
            if (!Has(clubId)) return false;
            if (Stage == LeagueCupStage.Finished) return WinnerId == clubId;
            return KnockedOut(clubId) == null;
        }
        /// <summary>Kulübün elendiği tur ve eleyen (null = hâlâ kupada ya da şampiyon).</summary>
        public (LeagueCupRound round, Tie tie)? KnockedOut(int clubId)
        {
            foreach (var r in Rounds) { var t = r.Ties.FirstOrDefault(x => x.HighId == clubId || x.LowId == clubId); if (t != null && t.Decided && t.WinnerId != clubId) return (r, t); }
            return null;
        }
        /// <summary>Kulübün bu turdaki eşleşmesi (yoksa null).</summary>
        public Tie TieOf(LeagueCupRound r, int clubId) => r?.Ties.FirstOrDefault(t => t.HighId == clubId || t.LowId == clubId);

        /// <summary>Tarafsız saha: final (Wembley).</summary>
        public static bool IsNeutral(Match m) => m != null && m.Competition == CompetitionKind.LeagueCup && m.Round == (int)LeagueCupStage.Final;

        public static string StageName(LeagueCupStage s) => s switch
        {
            LeagueCupStage.FirstRound => "First round", LeagueCupStage.SecondRound => "Second round", LeagueCupStage.ThirdRound => "Third round", LeagueCupStage.FourthRound => "Fourth round",
            LeagueCupStage.QuarterFinals => "Quarter-finals", LeagueCupStage.SemiFinals => "Semi-finals", LeagueCupStage.Final => "Final", _ => "Finished"
        };

        public static string MatchLabel(Match m)
        {
            var stage = (LeagueCupStage)m.Round;
            if (stage == LeagueCupStage.SemiFinals) return $"Semi-final · {(m.Leg == 2 ? "2nd" : "1st")} leg";
            if (stage == LeagueCupStage.Final) return "Final · Wembley";
            return stage == LeagueCupStage.QuarterFinals ? "Quarter-final" : StageName(stage);
        }

        /// <summary>Turun (ve ayağın) günü.</summary>
        public DateTime DateOf(LeagueCupStage s, int leg = 1)
        {
            int i = s == LeagueCupStage.SemiFinals ? (leg == 2 ? 6 : 5) : s == LeagueCupStage.Final ? 7 : (int)s - 1;
            return Dates != null && i >= 0 && i < Dates.Length ? Dates[i] : DateTime.MinValue;
        }

        /// <summary>
        /// TAKVİM (karar: hiçbir kulüp iki gün üst üste oynamaz): bütün turlar ÇARŞAMBA; "boş" çarşambalara düşer — haftasında (pazartesi–pazar) Champions League (salı) ya da Europa League (perşembe)
        /// maçı olmayan ve FA Cup turu olmayan çarşamba (Avrupa takvimi EuroDates — iki kupa aynı haftada —, FA Cup DomesticCup.RoundDates). 3. tur iki Avrupa kupasının lig evresi
        /// 1. haftasından önceki son boş çarşamba, 2. tur ondan iki, 1. tur dört hafta önce; 4. tur lig evresinin 3. haftasından, çeyrek final 6. haftasından sonraki ilk boş çarşamba; yarı final
        /// 1. ayak FA Cup 3. turundan önceki son boş çarşamba, 2. ayak lig evresinin 8. haftasından sonraki ilk boş çarşamba; final son 16 rövanşlarından sonraki ilk boş çarşamba (Wembley).
        /// 2026–27: 12 Ağustos · 26 Ağustos · 9 Eylül · 28 Ekim · 16 Aralık · 6 Ocak · 3 Şubat · 24 Mart.
        /// </summary>
        public static DateTime[] DefaultDates(int seasonStartYear)
        {
            var cl = EuroDates.For(seasonStartYear, LeaguePlan.ChampionsLeagueDay); var el = EuroDates.For(seasonStartYear, LeaguePlan.EuropaLeagueDay);
            DateTime Monday(DateTime t) => t.Date.AddDays(-(((int)t.DayOfWeek + 6) % 7));
            IEnumerable<DateTime> All(EuroDates e) => e.League.Concat(e.Playoff).Concat(e.R16).Concat(e.QF).Concat(e.SF).Append(e.Final);
            var euroWeeks = new HashSet<DateTime>(All(cl).Concat(All(el)).Select(Monday));
            var fa = DomesticCup.RoundDates(seasonStartYear);
            bool Free(DateTime t) => t.DayOfWeek == DayOfWeek.Wednesday && !euroWeeks.Contains(Monday(t)) && !fa.Contains(t.Date);
            DateTime After(DateTime a, DateTime b) { var t = (a > b ? a : b).Date.AddDays(1); while (!Free(t)) t = t.AddDays(1); return t; }   // ikisinden de sonraki ilk boş çarşamba
            DateTime Before(DateTime a) { var t = a.Date.AddDays(-1); while (!Free(t)) t = t.AddDays(-1); return t; }                         // öncesindeki son boş çarşamba
            var r3 = Before(cl.League[0] < el.League[0] ? cl.League[0] : el.League[0]);
            return new[] { r3.AddDays(-28), r3.AddDays(-14), r3, After(cl.League[2], el.League[2]), After(cl.League[5], el.League[5]), Before(fa[0]), After(cl.League[7], el.League[7]), After(cl.R16[1], el.R16[1]) };
        }

        /// <summary>Kupayı kurar ve 1. tur kurasını çeker. first: 1. turda giren kulüpler (alan denkleşmiş — en çok 2 × 1. turdan çıkacak kulüp sayısı), second / third: 2. ve 3. turda girenler.</summary>
        public static LeagueCup Create(IList<int> first, IList<int> second, IList<int> third, DateTime[] dates, Random rng)
        {
            var c = new LeagueCup { Dates = dates };
            c.ClubIds.AddRange(first); c.ClubIds.AddRange(second); c.ClubIds.AddRange(third);
            c.SecondRoundEntrants.AddRange(second); c.ThirdRoundEntrants.AddRange(third);
            c.Draw(LeagueCupStage.FirstRound, first.ToList(), FirstRoundTarget(second.Count, third.Count), rng);
            return c;
        }

        /// <summary>2. turdan çıkması gereken kulüp sayısı: 3. turu 32'ye tamamlayan.</summary>
        public static int SecondRoundTarget(int thirdEntrants) => Math.Max(0, ThirdRoundTeams - thirdEntrants);
        /// <summary>1. turdan çıkması gereken kulüp sayısı (bay geçenler dâhil): 2. turu (2. turda girenlerle) çift sayıda, 2. turdan çıkacak sayının iki katına tamamlayan.</summary>
        public static int FirstRoundTarget(int secondEntrants, int thirdEntrants) => Math.Max(0, 2 * SecondRoundTarget(thirdEntrants) - secondEntrants);

        /// <summary>Tur kurası: havuz karışır, gereken kadar kulüp bay geçer (havuz − 2 × eşleşme), kalanlar ikişer eşleşir — ilk çekilen ev sahibi. target: turdan çıkacak kulüp sayısı
        /// (havuzun yarısı ile tamamı arasına çekilir).</summary>
        private void Draw(LeagueCupStage stage, List<int> pool, int target, Random rng)
        {
            int n = pool.Count;
            target = Math.Max((n + 1) / 2, Math.Min(n, target));
            int ties = n - target, byes = n - 2 * ties;
            var order = pool.OrderBy(_ => rng.Next()).ToList();
            var round = new LeagueCupRound { Stage = stage, Name = StageName(stage) };
            round.Byes.AddRange(order.Take(byes));
            for (int i = byes; i + 1 < order.Count; i += 2)
            {
                int home = order[i], away = order[i + 1];
                var t = new Tie { LowId = home, HighId = away };
                if (stage == LeagueCupStage.SemiFinals)
                {
                    t.First = new Match { Competition = CompetitionKind.LeagueCup, Round = (int)stage, Leg = 1, Date = DateOf(stage, 1), HomeClubId = home, AwayClubId = away };
                    t.Second = new Match { Competition = CompetitionKind.LeagueCup, Round = (int)stage, Leg = 2, Date = DateOf(stage, 2), HomeClubId = away, AwayClubId = home };
                }
                else t.First = new Match { Competition = CompetitionKind.LeagueCup, Round = (int)stage, Leg = 3, Date = DateOf(stage), HomeClubId = home, AwayClubId = away };
                round.Ties.Add(t);
            }
            Rounds.Add(round); Stage = stage;
        }

        /// <summary>Tur bitince kazananlar belirlenir ve sonraki turun kurası çekilir (bay geçenler ve o turda girenler havuza eklenir); final bitince şampiyon.</summary>
        public bool TryAdvance(Random rng, List<string> log = null)
        {
            var round = CurrentRound;
            if (Stage == LeagueCupStage.Finished || round == null || !round.Complete) return false;
            foreach (var t in round.Ties) if (!t.Decided) Decide(t, rng);
            if (Stage == LeagueCupStage.Final)
            {
                WinnerId = round.Ties.Count > 0 ? round.Ties[0].WinnerId : round.Byes.FirstOrDefault();
                Stage = LeagueCupStage.Finished;
                log?.Add($"{Name}: final bitti, şampiyon {WinnerId}");
                return true;
            }
            var next = round.Ties.Select(t => t.WinnerId.Value).Concat(round.Byes).ToList();
            if (Stage == LeagueCupStage.FirstRound) next.AddRange(SecondRoundEntrants);
            else if (Stage == LeagueCupStage.SecondRound) next.AddRange(ThirdRoundEntrants);
            var ns = Stage + 1;
            int target = ns == LeagueCupStage.SecondRound ? SecondRoundTarget(ThirdRoundEntrants.Count) : (next.Count + 1) / 2;
            Draw(ns, next, target, rng);
            log?.Add($"{Name}: {round.Name} bitti → {CurrentRound.Name} kurası çekildi ({CurrentRound.Ties.Count} maç{(CurrentRound.Byes.Count > 0 ? $", {CurrentRound.Byes.Count} bay" : "")})");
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

    /// <summary>
    /// COMMUNITY SHIELD (karar; tasarım §2.5): Premier League şampiyonu ile FA Cup şampiyonu arasında tek maç (kupayı da lig şampiyonu aldıysa rakibi ligin ikincisi), Wembley'de (tarafsız),
    /// sezonun ilk lig maçından önceki PAZAR. Beraberlik → doğrudan penaltı atışları (maç motoru). Ödül parası yok; kazanan menajer başarı puanı alır (GameConfig.SuccessCommunityShield).
    /// İlk sezon gerçek 2026 eşleşmesi: Arsenal (2025–26 lig şampiyonu) – Manchester City (FA Cup şampiyonu). Kurulum: EuroDraw.RunCommunityShield.
    /// </summary>
    public sealed class CommunityShield
    {
        public const string DefaultName = "Community Shield";
        public CompetitionKind Kind => CompetitionKind.CommunityShield;
        public string Name { get; set; } = DefaultName;
        /// <summary>Maç: LowId lig şampiyonu (adı önce yazılır), HighId kupa şampiyonu ya da ligin ikincisi.</summary>
        public Tie Tie { get; set; }
        public int? WinnerId { get; set; }
        public bool Finished => WinnerId.HasValue;
        public DateTime Date => Tie?.First?.Date ?? DateTime.MinValue;
        public IEnumerable<Match> AllMatches { get { if (Tie?.First != null) yield return Tie.First; } }
        public IEnumerable<Match> MatchesOf(int clubId) => AllMatches.Where(m => m.HomeClubId == clubId || m.AwayClubId == clubId);
        public bool Has(int clubId) => Tie != null && (Tie.LowId == clubId || Tie.HighId == clubId);
        /// <summary>Tarafsız saha (Wembley): her zaman.</summary>
        public static bool IsNeutral(Match m) => m != null && m.Competition == CompetitionKind.CommunityShield;
        public static string MatchLabel(Match m) => "Wembley";

        public static CommunityShield Create(int championId, int otherId, DateTime date) => new CommunityShield
        {
            Tie = new Tie { LowId = championId, HighId = otherId, First = new Match { Competition = CompetitionKind.CommunityShield, Round = 1, Leg = 3, Date = date, HomeClubId = championId, AwayClubId = otherId } }
        };

        /// <summary>Maç oynanınca kazanan belirlenir (beraberlikte penaltı atışlarını kazanan).</summary>
        public bool TryAdvance(Random rng)
        {
            if (Finished || Tie == null || !Tie.Complete) return false;
            int gl = Tie.GoalsOf(Tie.LowId), gh = Tie.GoalsOf(Tie.HighId);
            if (gl != gh) Tie.WinnerId = gl > gh ? Tie.LowId : Tie.HighId;
            else { if (!Tie.PenaltyWinnerId.HasValue) Tie.PenaltyWinnerId = Knockouts.ShootoutWinner(Tie) ?? (rng.Next(2) == 0 ? Tie.LowId : Tie.HighId); Tie.WinnerId = Tie.PenaltyWinnerId; }   // atışları kazanan (motor — Knockouts); atışı olmayan berabere eşleşme yalnız eski kayıtta (152 öncesi oynanmış maç) kalır: onda kura
            WinnerId = Tie.WinnerId;
            return true;
        }
    }
}
