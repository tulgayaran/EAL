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

        /// <summary>Verilen tarih listesiyle çift devreli fikstür (Championship: 24 takım, 46 tur; tur r → dates[r−1]). Tarih sayısı tur sayısından azsa son tarih haftalık sürer.</summary>
        public static Fixture Generate(IList<int> clubIds, Random rng, IList<DateTime> dates, CompetitionKind kind)
        {
            int rounds = 2 * (clubIds.Count - 1);
            DateTime DateOf(int r) => r < dates.Count ? dates[r] : dates[dates.Count - 1].AddDays(7 * (r - dates.Count + 1));
            var f = GenerateOnce(clubIds, rng, DateTime.MinValue, DateOf);
            foreach (var m in f.Matches) m.Competition = kind;
            return f;
        }

        private static Fixture GenerateOnce(IList<int> clubIds, Random rng, DateTime firstMatchDay, Func<int, DateTime> dateOf = null)
        {
            int n = clubIds.Count;
            dateOf ??= r => r < n - 1 ? firstMatchDay.AddDays(7 * r) : firstMatchDay.AddDays(7 * r + 14);   // lig: haftalık, devre arası ~2 hafta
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
                    f.Matches.Add(new Match { Round = r + 1, HomeClubId = home, AwayClubId = away, Date = dateOf(r) });
                    f.Matches.Add(new Match { Round = r + 1 + rounds, HomeClubId = away, AwayClubId = home, Date = dateOf(r + rounds) });
                }
                // döndür
                rot.Insert(0, rot[rot.Count - 1]); rot.RemoveAt(rot.Count - 1);
            }
            f.Matches.Sort((x, y) => x.Round != y.Round ? x.Round.CompareTo(y.Round) : x.HomeClubId.CompareTo(y.HomeClubId));
            return f;
        }
    }

    /// <summary>Turnuva: lig (Premier League; ad tarihsel), iki Avrupa kupası, yerli kupa, hazırlık, Championship (bir alt lig; yalnız yapay zekâ, arka planda oynanır).</summary>
    public enum CompetitionKind { SuperLig, ChampionsLeague, EuropaLeague, FaCup, Friendly, Championship }

    /// <summary>KART CEZASI GRUPLARI (Player.Bans / GroupYellows). Karar: ceza ve sarı kart sayacı her grupta ayrı tutulur; bir grupta alınan ceza yalnız o grubun maçlarında düşer — Premier League'de
    /// cezalı oyuncu Avrupa maçında oynayabilir ve ceza o maçla azalmaz. Grup 0 yurt içi: lig (Premier League ya da Championship) + FA Cup; grup 1 Avrupa: Champions League + Europa League (UEFA gibi tek
    /// grup — kulüp aynı sezonda ikisinde birden oynamaz). Hazırlık maçı hiçbir gruba girmez (−1): kart cezası vermez, cezayı düşürmez.</summary>
    public static class Suspension
    {
        public const int Groups = 2;
        public static int Group(CompetitionKind k) => k switch
        {
            CompetitionKind.SuperLig => 0, CompetitionKind.Championship => 0, CompetitionKind.FaCup => 0,
            CompetitionKind.ChampionsLeague => 1, CompetitionKind.EuropaLeague => 1,
            _ => -1
        };
        /// <summary>Grubun ekran adı ("2 league &amp; FA Cup matches", "1 European match").</summary>
        public static string Label(int g) => g == 0 ? "league & FA Cup" : "European";
        /// <summary>Bir sarı daha görse ceza alacağı gruplar (grubun sarı sayacı SuspensionYellowLimit − 1 ya da üstü): INF sütunundaki "Yel" rozeti. Sınır 1 ise (her sarı ceza) yoktur.</summary>
        public static List<int> OneYellowFromBan(Model.Player p)
        {
            var r = new List<int>(); int lim = Model.GameConfig.Current.SuspensionYellowLimit;
            if (lim < 2) return r;
            for (int g = 0; g < Groups; g++) if (p.GroupYellows[g] >= lim - 1) r.Add(g);
            return r;
        }
        /// <summary>"Yel" rozetinin açıklaması: "3 yellow cards in league &amp; FA Cup matches — one more means a one-match ban" (gruplar " · " ile).</summary>
        public static string YellowText(Model.Player p)
        {
            var parts = new List<string>();
            foreach (int g in OneYellowFromBan(p)) parts.Add($"{p.GroupYellows[g]} yellow cards in {Label(g)} matches");
            return parts.Count == 0 ? "" : string.Join(" · ", parts) + " — one more means a one-match ban";
        }
        /// <summary>Oyuncunun bütün cezaları tek satırda: "2 league &amp; FA Cup matches · 1 European match" (cezası yoksa boş).</summary>
        public static string Text(Model.Player p)
        {
            var parts = new List<string>();
            for (int g = 0; g < Groups; g++) { int b = p.Bans[g]; if (b > 0) parts.Add($"{b} {Label(g)} match{(b == 1 ? "" : "es")}"); }
            return string.Join(" · ", parts);
        }
    }

    /// <summary>Gol: gösterim dakikası (süren dakika; uzatma Added ile "45+2") — MatchEvent.Minute/Added ile aynı.</summary>
    public sealed class MatchGoal { public int Minute; public int Added; public int PlayerId; public int ClubId; public bool Penalty; public int AssistId = -1; public string MinuteText => Added > 0 ? $"{Minute}+{Added}" : Minute.ToString(); }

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
        /// <summary>Seyirci sayısı ve bilet geliri (€): maç gününün başında Sim.Attendance ile kesinleşir (0 = henüz hesaplanmadı); motorun ev sahibi çarpanı dolulukla, Gate Receipts bununla.</summary>
        public int Attendance { get; set; }
        public long Gate { get; set; }
        /// <summary>Galibiyet primi (€, iki taraf için ayrı): menajerin MATCH DAY sayfasında bu maç için vadettiği toplam para (MatchBonusCommand). Kazanılırsa maç sonunda Bonuses kalemiyle kasadan düşer;
        /// motorda takımı canlandırır (aylık maaş yüküne oranla, bkz. MatchSim.Build). 0 = prim yok.</summary>
        public long HomeBonus { get; set; }
        public long AwayBonus { get; set; }
        /// <summary>Kilitlenmiş maç seed'i (0 = henüz yok): bir insan menajer GO TO MATCH deyince (MatchReadyCommand) o anki seed buraya yazılır ve kayda girer — canlı izlenen maç ile gün sonu yeniden oynatması
        /// arada kayıt / yükleme (maç tuzu yenilenir) olsa da aynı seed'le koşar; izlenen 2-1, puan tablosunda 3-1 olmaz.</summary>
        public int Seed { get; set; }
        public override string ToString() => $"{Competition} R{Round}{(Leg > 0 ? "L" + Leg : "")} {Date:dd.MM} {HomeClubId} v {AwayClubId}" + (Played ? $" {HomeGoals}-{AwayGoals}" : "");
    }
}
