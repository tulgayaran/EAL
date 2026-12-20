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

        /// <summary>
        /// CHAMPIONSHIP'İN TUR GÜNLERİ (dünya kurulurken ve sezon geçişinde): lig pazarının bir gün öncesi CUMARTESİLERİ (ilk lig haftasından son lig haftasına) ve yetmeyen turlar için eşit aralıklı
        /// SALI günleri (cumartesi + 3). KARAR: hiçbir kulüp iki gün üst üste oynamaz — salı turu, ertesi günü (ya da kendisi, bir gün öncesi) yerli kupa günü olan haftaya konmaz (cupDays: FA Cup ve
        /// Carabao Cup tur günleri; Championship kulüpleri Avrupa'da oynamaz, Avrupa haftası salıya engel değildir). Uygun salı yetmezse kalan turlar eski kuralla (kupa gününe bakmadan) yerleşir.
        /// </summary>
        public static List<DateTime> ChampionshipDates(DateTime firstLeagueSunday, DateTime lastLeagueMatch, int rounds, ICollection<DateTime> cupDays)
        {
            var sats = new List<DateTime>();
            for (var d = firstLeagueSunday.Date.AddDays(-1); d <= lastLeagueMatch; d = d.AddDays(7)) sats.Add(d);
            var dates = new List<DateTime>(sats);
            int extra = rounds - sats.Count;
            if (extra > 0 && sats.Count > 0)
            {
                var cups = new HashSet<DateTime>((cupDays ?? new DateTime[0]).Select(x => x.Date));
                bool Clear(DateTime t) => !cups.Contains(t) && !cups.Contains(t.AddDays(1)) && !cups.Contains(t.AddDays(-1));
                var cand = sats.Take(sats.Count - 1).Select(s => s.AddDays(3)).Where(Clear).ToList();   // son cumartesiden sonraya salı konmaz
                var used = new HashSet<DateTime>();
                for (int i = 1; i <= extra && cand.Count > 0; i++)
                {
                    int k = Math.Max(0, Math.Min(cand.Count - 1, (int)Math.Round(i * cand.Count / (double)(extra + 1))));
                    int pick = -1;
                    for (int off = 0; off < cand.Count && pick < 0; off++)   // en yakın kullanılmamış uygun salı (önce sonraki, sonra önceki)
                    {
                        if (k + off < cand.Count && !used.Contains(cand[k + off])) pick = k + off;
                        else if (k - off >= 0 && !used.Contains(cand[k - off])) pick = k - off;
                    }
                    if (pick < 0) break;
                    used.Add(cand[pick]); dates.Add(cand[pick]);
                }
                // güvence (uygun salı yetmedi — olağan takvimde olmaz): kalan turlar kupa gününe bakılmadan, kullanılmamış salılara eşit aralıkla
                var rest = sats.Take(sats.Count - 1).Select(s => s.AddDays(3)).Where(t => !used.Contains(t)).ToList();
                int left = rounds - dates.Count;
                for (int i = 1; i <= left && rest.Count > 0; i++) { int k = Math.Max(0, Math.Min(rest.Count - 1, (int)Math.Round(i * rest.Count / (double)(left + 1)))); dates.Add(rest[k]); rest.RemoveAt(k); }
            }
            dates.Sort();
            return dates;
        }

        /// <summary>
        /// YENİ SEZONUN İLK LİG MAÇI GÜNÜ (sezon geçişi): sezon başından (1 Temmuz) geçen sezonla aynı sayıda hafta sonrasına en yakın PAZAR — geçen sezonun ilk maçı sezon başından kaç hafta sonraysa
        /// (en yakın tam hafta). Tarih yıldan yıla kaymaz (16–22 Ağustos arasında kalır): Avrupa ve kupa takvimleri sabit ay / gün çapalarına göre kurulur, lig onlara göre yerinde durur.
        /// </summary>
        public static DateTime NextFirstMatchDay(DateTime prevFirst, DateTime prevSeasonStart, DateTime newSeasonStart)
        {
            int weeks = (int)Math.Round((prevFirst.Date - prevSeasonStart.Date).TotalDays / 7.0);
            var t = newSeasonStart.Date.AddDays(7 * weeks);
            int back = (int)t.DayOfWeek;   // pazardan beri geçen gün
            return back <= 3 ? t.AddDays(-back) : t.AddDays(7 - back);
        }

        /// <summary>Sezonun yerli kupa günleri (FA Cup'ın hafta içi turları ve Carabao Cup): Championship'in salı turları bu günlerin komşusuna konmaz.</summary>
        public static List<DateTime> DomesticCupDays(int seasonStartYear) => DomesticCup.RoundDates(seasonStartYear).Concat(LeagueCup.DefaultDates(seasonStartYear)).ToList();

        /// <summary>k devreli lig fikstürü (arka plan ligleri — Sim.LeaguePlan): her devre tek devreli daire şablonudur, çift numaralı devreler bir öncekinin ev / deplasman tersidir.
        /// Kulüp sayısı tekse her turda bir kulüp boş geçer (tur sayısı devre × kulüp). Tur r → dates[r − 1]; tarih sayısı tur sayısından azsa son tarih haftalık sürer.</summary>
        public static Fixture GenerateLegs(IList<int> clubIds, Random rng, IList<DateTime> dates, int legs, CompetitionKind kind)
        {
            var f = new Fixture();
            int n = clubIds.Count; if (n < 2 || legs < 1 || dates == null || dates.Count == 0) return f;
            const int Bye = int.MinValue;
            var ids = clubIds.OrderBy(_ => rng.Next()).ToList(); if (n % 2 == 1) ids.Add(Bye);
            int size = ids.Count, perLeg = size - 1;
            DateTime DateOf(int r) => r < dates.Count ? dates[r] : dates[dates.Count - 1].AddDays(7 * (r - dates.Count + 1));
            var rot = ids.Skip(1).ToList();    // ilk takım sabit, diğerleri döner
            for (int r = 0; r < perLeg; r++)
            {
                var order = new List<int> { ids[0] }; order.AddRange(rot);
                for (int i = 0; i < size / 2; i++)
                {
                    int a = order[i], b = order[size - 1 - i]; if (a == Bye || b == Bye) continue;
                    bool swap = i == 0 ? r % 2 == 1 : i % 2 == 0;   // sabit takımın eşleşmesi turdan tura, öteki eşleşmeler sıra numarasına göre ev / deplasman değiştirir: tek devrede ev – deplasman farkı en çok 1
                    for (int leg = 0; leg < legs; leg++)
                    {
                        bool flip = swap ^ (leg % 2 == 1); int round = leg * perLeg + r;
                        f.Matches.Add(new Match { Round = round + 1, HomeClubId = flip ? b : a, AwayClubId = flip ? a : b, Date = DateOf(round), Competition = kind });
                    }
                }
                rot.Insert(0, rot[rot.Count - 1]); rot.RemoveAt(rot.Count - 1);
            }
            f.Matches.Sort((x, y) => x.Round != y.Round ? x.Round.CompareTo(y.Round) : x.HomeClubId.CompareTo(y.HomeClubId));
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

    /// <summary>Yarışma türleri: lig (Premier League; ad tarihsel), iki Avrupa kupası, FA Cup, hazırlık, Championship (bir alt lig; yalnız yapay zekâ), arka plan ligi, lig kupası (Carabao Cup — Sim.LeagueCup),
    /// Community Shield. League: arka plan ligi (Sim.League — kurulumda seçilen, Premier League ve Championship dışındaki ligler); hangi lig olduğu kulüpten bulunur (World.LeagueOf).
    /// Sıra kayda ve ağ biçimine girer: yeni tür sona eklenir.</summary>
    public enum CompetitionKind { SuperLig, ChampionsLeague, EuropaLeague, FaCup, Friendly, Championship, League, LeagueCup, CommunityShield }

    /// <summary>KART CEZASI GRUPLARI (Player.Bans / GroupYellows). Karar: ceza ve sarı kart sayacı her grupta ayrı tutulur; bir grupta alınan ceza yalnız o grubun maçlarında düşer — Premier League'de
    /// cezalı oyuncu Avrupa maçında oynayabilir ve ceza o maçla azalmaz. Grup 0 yurt içi: lig (Premier League ya da Championship) + FA Cup + Carabao Cup + Community Shield; grup 1 Avrupa: Champions League + Europa League (UEFA gibi tek
    /// grup — kulüp aynı sezonda ikisinde birden oynamaz). Hazırlık maçı hiçbir gruba girmez (−1): kart cezası vermez, cezayı düşürmez.</summary>
    public static class Suspension
    {
        public const int Groups = 2;
        public static int Group(CompetitionKind k) => k switch
        {
            CompetitionKind.SuperLig => 0, CompetitionKind.Championship => 0, CompetitionKind.FaCup => 0, CompetitionKind.League => 0, CompetitionKind.LeagueCup => 0, CompetitionKind.CommunityShield => 0,
            CompetitionKind.ChampionsLeague => 1, CompetitionKind.EuropaLeague => 1,
            _ => -1
        };
        /// <summary>Grubun ekran adı ("2 domestic matches", "1 European match").</summary>
        public static string Label(int g) => g == 0 ? "domestic" : "European";
        /// <summary>Grupta bir sarı daha görse ceza alır mı (grubun sarı sayacı SuspensionYellowLimit − 1 ya da üstü): INF sütunundaki "Yel" rozeti. Sınır 1 ise (her sarı ceza) hayır.</summary>
        public static bool OneYellowFromBan(Model.Player p, int g)
        {
            int lim = Model.GameConfig.Current.SuspensionYellowLimit;
            return lim >= 2 && g >= 0 && g < Groups && p.GroupYellows[g] >= lim - 1;
        }
        /// <summary>"Yel" rozetinin açıklaması (sayı yazılmaz): "One more yellow card in domestic matches means a one-match ban".</summary>
        public static string YellowText(int g) => $"One more yellow card in {Label(g)} matches means a one-match ban";
        /// <summary>Gruptaki ceza: "2 domestic matches" (cezası yoksa boş).</summary>
        public static string BanText(Model.Player p, int g) { int b = g >= 0 && g < Groups ? p.Bans[g] : 0; return b > 0 ? $"{b} {Label(g)} match{(b == 1 ? "" : "es")}" : ""; }

        // NextGroup önbelleği: dünya ve gün başına kulüp → grup (liste satırları ve sıralama her oyuncu için sorar)
        private static Model.World _ngWorld; private static DateTime _ngDay; private static readonly Dictionary<int, int> _ngCache = new Dictionary<int, int>();
        /// <summary>Kulübün sıradaki RESMÎ maçının kart grubu (hazırlık atlanır; bugünün oynanmamış maçı dâhil): INF sütununun Sus / Yel rozetleri bu gruba göredir — sıradaki maç Avrupa maçıysa
        /// Avrupa cezası ve sarıları, lig ya da FA Cup maçıysa yurt içininkiler. Sıradaki resmî maç yoksa (sezon arası, kulüpsüz oyuncu) yurt içi (0).</summary>
        public static int NextGroup(Model.World w, int? clubId)
        {
            if (w == null || !clubId.HasValue) return 0;
            var today = w.Calendar.Today.Date;
            if (_ngWorld != w || _ngDay != today) { _ngWorld = w; _ngDay = today; _ngCache.Clear(); }
            if (_ngCache.TryGetValue(clubId.Value, out int g)) return g;
            var m = w.MatchesOf(clubId.Value).Where(x => !x.Played && x.Date.Date >= today && Group(x.Competition) >= 0).OrderBy(x => x.Date).FirstOrDefault();
            g = m == null ? 0 : Group(m.Competition);
            _ngCache[clubId.Value] = g;
            return g;
        }
        /// <summary>Oyuncunun bütün cezaları tek satırda: "2 domestic matches · 1 European match" (cezası yoksa boş).</summary>
        public static string Text(Model.Player p)
        {
            var parts = new List<string>();
            for (int g = 0; g < Groups; g++) { int b = p.Bans[g]; if (b > 0) parts.Add($"{b} {Label(g)} match{(b == 1 ? "" : "es")}"); }
            return string.Join(" · ", parts);
        }
    }

    /// <summary>Gol: gösterim dakikası (süren dakika; uzatma Added ile "45+2") — MatchEvent.Minute/Added ile aynı.</summary>
    public sealed class MatchGoal { public int Minute; public int Added; public int PlayerId; public int ClubId; public bool Penalty; public bool OwnGoal, NonShotGoal; public int AssistId = -1; public string MinuteText => Added > 0 ? $"{Minute}+{Added}" : Minute.ToString(); }

    /// <summary>Maç sonu özeti — takım satırı: maç sonu penceresinin çubuklarındaki sayılar (top yüzde; müdahale = kazanılan).</summary>
    public sealed class MatchTeamLine
    {
        public int Shots, OnTarget, BigChances, Possession, Passes, PassesOk, Corners, Fouls, TacklesWon, Interceptions, Yellows, Reds; public double Xg;
        /// <summary>Kayıt v145'ten beri (rakip raporu; eski maçta 0): savunurken girilen ikili mücadele (TacklesWon bunun kazanılanı), hücumda kazanılan ikili mücadele (çalım), ofsayt, bloke edilen şut.</summary>
        public int Tackles, Dribbles, Offsides, Blocked;
        public double ControlSeconds = -1;   // v156 ve öncesinde yalnız yüzde var
    }

    /// <summary>Maç sonu özeti — takımın maçta oynadığı ŞEKİL (rakip raporu): sahadaki on bir yerin maskesi (bit = Lineup.Pitch sırası), o şekille oynanan süre (saniye) ve o sürede bulunan net pozisyon
    /// (xG ≥ 0,20). Sahada herkesin gördüğü bilgidir; stil, mentalite ve talimat yazılmaz.</summary>
    public sealed class MatchShapeLine { public int Mask, Seconds, BigChances; }

    /// <summary>Maç sonu özeti — oynayan oyuncunun satırı (Team 0 ev sahibi / 1 deplasman; Slot: oynadığı yer, sonradan girende yedek kodu).</summary>
    public sealed class MatchPlayerLine { public int PlayerId; public int Team; public string Slot = ""; public bool Started, Yellow, Red; public Matches.DismissalKind Dismissal; public int Minutes, Goals, Assists, Shots; public double Rating;
        // Eski kayıt ve yalnız dakika üreten özetlerde aralık bilinmiyor.
        public double OnSecond = -1, OffSecond = -1;
        public bool HasInterval => OnSecond >= 0 && OffSecond >= OnSecond;

        public static double SharedSeconds(MatchPlayerLine a, MatchPlayerLine b, int legacyLength, out bool estimated)
        {
            estimated = !a.HasInterval || !b.HasInterval;
            if (!estimated) return Math.Max(0, Math.Min(a.OffSecond, b.OffSecond) - Math.Max(a.OnSecond, b.OnSecond));
            int minutes = a.Started && b.Started ? Math.Min(a.Minutes, b.Minutes)
                : Math.Max(0, a.Minutes + b.Minutes - legacyLength);
            return minutes * 60.0;
        }
    }

    /// <summary>
    /// MAÇ SONU ÖZETİ (Match.Summary): iki takımın sayıları ve oynayan oyuncuların satırları — maç oynanınca motor raporundan yazılır (GameSession.ApplyResult), kayda girer (v105).
    /// Fikstürde oynanmış maçın satırına tıklayınca açılan pencere bunu gösterir (maç sonu penceresiyle aynı sayılar: şut, isabet, xG, net pozisyon, top, pas, korner, faul, kazanılan müdahale,
    /// pas kesme, kart; oyuncularda dakika, gol, asist, şut, kart, puan). Rapor tutulmaz: gün bitince yalnız bu özet kalır.
    /// </summary>
    public sealed class MatchSummary
    {
        public double NeutralSeconds = -1;
        public double PossessionPercent(int team)
        {
            var a = Teams[team]; var b = Teams[1 - team];
            if (a.ControlSeconds < 0 || b.ControlSeconds < 0) return a.Possession;
            double total = a.ControlSeconds + b.ControlSeconds;
            return total > 0 ? 100 * a.ControlSeconds / total : -1;
        }

        /// <summary>0 ev sahibi, 1 deplasman.</summary>
        public MatchTeamLine[] Teams { get; } = { new MatchTeamLine(), new MatchTeamLine() };
        /// <summary>Önce ev sahibi, sonra deplasman; takım içinde ilk 11 diziliş sırasıyla, sonradan girenler giriş sırasıyla.</summary>
        public List<MatchPlayerLine> Players { get; } = new List<MatchPlayerLine>();
        /// <summary>Takımların maçta oynadığı şekiller (0 ev sahibi, 1 deplasman; ilk kayıt maça çıkılan şekil; kayıt v145'ten beri — eski maçta boş: rakip raporu ilk 11'in yerlerinden türetir).</summary>
        public List<MatchShapeLine>[] Shapes { get; } = { new List<MatchShapeLine>(), new List<MatchShapeLine>() };
        /// <summary>Özet yeni sayıları (şekiller, Tackles, Dribbles, Offsides, Blocked) taşıyor mu.</summary>
        public bool Extended => Shapes[0].Count > 0 || Shapes[1].Count > 0;

        /// <summary>Raporun maç sonu sayıları — maç sonu penceresiyle aynı kurallar (MatchPage.StatsFrom): şut = pozisyon + gol olayları, isabet = gol ya da kurtarılan, net pozisyon = xG ≥ 0,20,
        /// kazanılan müdahale = savunanın aldığı ikili mücadele, top = sahiplik sürelerinin payı.</summary>
        public static MatchSummary From(Matches.MatchReport rep)
        {
            var s = new MatchSummary();
            if (rep == null) return s;
            foreach (var e in rep.Events)
            {
                if (e.Team != 0 && e.Team != 1) continue;
                var t = s.Teams[e.Team]; var o = s.Teams[1 - e.Team];
                switch (e.Type)
                {
                    case Matches.MatchEventType.Chance: case Matches.MatchEventType.Goal:
                        t.Shots++; t.Xg += e.Xg; if (e.Xg >= 0.2) t.BigChances++;
                        if (e.Type == Matches.MatchEventType.Goal || e.Outcome == Matches.ShotOutcome.Saved) t.OnTarget++;
                        break;
                    case Matches.MatchEventType.Corner: t.Corners++; break;
                    case Matches.MatchEventType.Foul: t.Fouls++; t.Tackles++; break;   // faullü deneme, kazanım yok
                    case Matches.MatchEventType.YellowCard: t.Yellows++; break;
                    case Matches.MatchEventType.RedCard: t.Reds++; break;
                    case Matches.MatchEventType.Tackle: o.Tackles++; if (!e.Success) o.TacklesWon++; else t.Dribbles++; break;   // olayın takımı topu taşıyan: savunan (rakibi) topu aldıysa müdahale, taşıyan geçtiyse çalım
                    case Matches.MatchEventType.Offside: t.Offsides++; break;
                    case Matches.MatchEventType.Interception: o.Interceptions++; break;
                }
            }
            var time = rep.Possession;
            s.NeutralSeconds = time.Neutral;
            s.Teams[0].ControlSeconds = time.Home; s.Teams[1].ControlSeconds = time.Away;
            s.Teams[0].Possession = time.Percent(0); s.Teams[1].Possession = time.Percent(1);
            for (int i = 0; i < 2; i++) { s.Teams[i].Passes = rep.Stats[i].Passes; s.Teams[i].PassesOk = rep.Stats[i].PassesOk; s.Teams[i].Blocked = rep.Stats[i].Blocked; }
            for (int i = 0; i < 2; i++)
            {   // şekiller: günlüğün her dilimi (şekil değişiminden sonrakine; sonuncusu maç sonuna) kendi maskesinin satırına — süre ve o dilimde bulunan net pozisyonlar
                var log = rep.Usage[i].ShapeLog;
                for (int k = 0; k < log.Count; k++)
                {
                    bool last = k + 1 == log.Count; int from = log[k].second, to = last ? Math.Max(from, rep.TotalSeconds) : log[k + 1].second, mask = log[k].mask;
                    var line = s.Shapes[i].FirstOrDefault(x => x.Mask == mask); if (line == null) { line = new MatchShapeLine { Mask = mask }; s.Shapes[i].Add(line); }
                    line.Seconds += Math.Max(0, to - from);
                    foreach (var e in rep.Events)
                        if (e.Team == i && (e.Type == Matches.MatchEventType.Chance || e.Type == Matches.MatchEventType.Goal) && e.Xg >= 0.2 && e.Second >= from && (last || e.Second < to)) line.BigChances++;
                }
            }
            int end = rep.ShootoutSeconds > 0 ? Math.Min(rep.ShootoutSeconds, rep.TotalSeconds) : rep.TotalSeconds;
            foreach (var r in rep.Players.Where(r => r.Played).OrderBy(r => r.Team).ThenBy(r => r.Started ? 0 : 1).ThenBy(r => r.Started ? Lineup.Order(r.Slot) : r.OnSecond))
                s.Players.Add(new MatchPlayerLine { PlayerId = r.PlayerId, Team = r.Team, Slot = r.Slot ?? "", Started = r.Started, Yellow = r.Yellow > 0, Red = r.Red, Dismissal = r.Dismissal, OnSecond = r.OnTime, OffSecond = r.ExitTime(end), Minutes = r.MinutesPlayed(end), Goals = r.Goals, Assists = r.Assists, Shots = r.Shots, Rating = r.Rating });
            return s;
        }
    }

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
        /// <summary>Maç sonu özeti (takım sayıları ve oyuncu satırları; MatchSummary) — maç oynanınca yazılır; null: özet tutulmamış (bu alan eklenmeden önce oynanmış maç, oynanmamış maç).</summary>
        public MatchSummary Summary { get; set; }
        /// <summary>Uzatma oynandı mı ve penaltı atışlarının skoru (ev – deplasman; −1 = atış yok) — motorun raporundan (MatchReport.ExtraTime / PensHome / PensAway). Skor (HomeGoals / AwayGoals) uzatma
        /// gollerini içerir, atış gollerini içermez.</summary>
        public bool ExtraTime { get; set; }
        public int PensHome { get; set; } = -1;
        public int PensAway { get; set; } = -1;
        public bool HasShootout => PensHome >= 0 && PensAway >= 0 && PensHome != PensAway;
        /// <summary>Atışları kazanan kulüp (atış yoksa null).</summary>
        public int? ShootoutWinnerId => HasShootout ? (PensHome > PensAway ? HomeClubId : AwayClubId) : (int?)null;
        /// <summary>Skorun eki (ekranlar): atışla bitti " (4-3 p)" — atış skoru maçın ev – deplasman sırasıyla; uzatmayla bitti " aet"; değilse boş.</summary>
        public string ResultNote => HasShootout ? $" ({PensHome}-{PensAway} p)" : ExtraTime ? " aet" : "";
        public override string ToString() => $"{Competition} R{Round}{(Leg > 0 ? "L" + Leg : "")} {Date:dd.MM} {HomeClubId} v {AwayClubId}" + (Played ? $" {HomeGoals}-{AwayGoals}{ResultNote}" : "");
    }
}
