using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// RAKİP RAPORU (karar; tasarım §9.2 "Rakip raporu"): maç günü mesajının altında çizilen rapor — sıradaki rakibin OYNANMIŞ MAÇLARINDAN çıkar (Match.Summary: ilk 11'ler ve yerleri, oynanan
    /// şekiller, takım sayıları, oyuncu satırları). Saf hesap: dünyayı değiştirmez, zar çekmez; yalnız sahada herkesin gördüğü bilgiyi kullanır — rakibin bugünkü kadrosuna, taktiğine, stiline,
    /// mentalitesine ve talimatlarına BAKMAZ (insan menajerin taktiği gizli kalır; yapay zekâ kulübünün maç günü seçimi de okunmaz).
    ///   KAPSAM: rakibin ligi oyunda oynanıyorsa (Premier League, Championship, kurulumda seçilen öteki ligler) o ligin maçları ve kulüpleri — öteki liglerde yalnız YAYIMLANMIŞ maçlar (sonuçlar
    ///     haftada bir yayımlanır: LeaguePlan.PublishedThrough — sıradaki maçın gününe göre); ligi oynanmıyorsa sıradaki maçın yarışmasındaki maçlar ve o yarışmada oynamış kulüpler.
    ///     Yalnız sıradaki maçın gününden ÖNCE oynanmış, özeti olan resmî maçlar sayılır (eski mesaj açılınca rapor o günkü haliyle kalır).
    ///   DİZİLİŞLER (Shapes): rakibin oynadığı şekiller — süre payı, kaç maça o şekille başladığı, o şekilde bulduğu net pozisyon. Şekil sahadaki on bir yerin maskesidir; adı hazır dizilişse onun adı,
    ///     değilse hatların sayısı ("5-2-2-1": kanat bekler savunmayla sayılır). İnsan kulübünün kayıtlı özel dizilişine verdiği ad yazılmaz. Şekil kaydı olmayan (kayıt 145'ten eski) maçta ilk 11'in
    ///     yerlerinden türetilir (maçın tamamı o şekle yazılır).
    ///   MUHTEMEL 11 (Expected, Eleven): en çok maça başlanan şekil (eşitlikte süresi uzun, sonra en son kullanılan); her yerde o yerde en çok ilk 11 başlayan, bugün oynayabilen oyuncu (sakat, cezalı,
    ///     kiralık gitmiş ve kulüpten ayrılmış olan sayılmaz — eksikler maç günü mesajının "Team news" bölümünde zaten yazar). Boş kalan yere o mevkide en çok süre almış oyuncu; o da yoksa yer boştur.
    ///   SAYILAR (Attack, Defence): rakibin değeri, kapsamdaki kulüplerin ortalaması, kapsamın en iyisi ve en kötüsü, rakibin sırası (1 = en iyi). Şekil kaydı gerektiren satırlar (çalım, müdahale oranı)
    ///     yalnız yeni özetli maçlardan. Arayüz bunları iki RADAR olarak çizer: her satır bir eksen, eksende kapsamın en kötüsü içte en iyisi dışta (StatRow.Scale — "azı iyi" satırlar ters çevrilir).
    ///   ÖZET CÜMLELERİ (AttackNotes, DefenceNotes): sayısız kısa yazılar — başta genel yargı (üst üçte birdeki satırlar alt üçte birdekilerden çoksa "above average", azsa "below average", eşitse
    ///     "around average"), ardından sırası uçta olan en çok MaxNotes satırın cümlesi (üst üçte birde iyi cümlesi, alt üçte birde kötü cümlesi). Üçten az kulüp karşılaştırılıyorsa cümle yoktur.
    ///   DAĞILIMLAR (Charts): kapsamdaki BÜTÜN kulüplerin iki sayıya göre yeri — gol beklentisi (yenilen xG × xG), hücum verimi (gol oranı × şut), savunma verimi (rakibin gol oranı × yenen şut);
    ///     sonuncusu kapsamın FORVETLERİ (ST / CF; kulübünün maçlarının en az üçte biri kadar süre almış): 90 dakikada şut × gol. Çeyrek çizgileri noktaların ortalamasıdır; rakibin (forvetlerde
    ///     rakibin en çok süre almış forvetinin) düştüğü çeyrek yazıyla verilir (Note) ve iki eksende iyi / karışık / kötü diye işaretlenir (Tone). Oyuncu başına xG tutulmaz: forvetlerde şut sayılır.
    ///   ÖNE ÇIKANLAR (Keys): en golcü, en çok asist yapan, maç puanı ortalaması en yüksek oyuncu (bugün kulüpte olanlar).
    /// </summary>
    public sealed class OppositionReport
    {
        public sealed class ShapeRow { public int Mask; public string Name = ""; public int Seconds, Started, BigChances; public double Share; internal DateTime Last; }
        public sealed class Place { public string Slot = ""; public int PlayerId; public int Starts; }
        public sealed class StatRow
        {
            public string Label = "", Short = ""; public double Value, Average, Best, Worst; public bool HigherBetter; public string Format = "0.0", Suffix = ""; public int Rank, Of;
            internal string Good = "", Bad = "";
            /// <summary>Değerin kapsamdaki yeri: 0 = en kötü kulüp, 1 = en iyi kulüp (az olması iyi olan satırda ters — radarın "dışarısı iyi" ölçeği). Kulüplerin hepsi aynıysa orta.</summary>
            public double Scale(double v) => Math.Abs(Best - Worst) < 1e-9 ? 0.5 : Math.Max(0, Math.Min(1, (v - Worst) / (Best - Worst)));
            /// <summary>Sırası kapsamın üst (+1) ya da alt (−1) üçte birinde mi (üçten az kulüpte hep 0).</summary>
            public int Third => Of / 3 <= 0 ? 0 : Rank <= Of / 3 ? 1 : Rank > Of - Of / 3 ? -1 : 0;
        }
        public sealed class KeyPlayer { public string Label = ""; public int PlayerId; public string Value = ""; }
        /// <summary>Dağılım grafiğinin noktası: kulüp grafiğinde ClubId, forvet grafiğinde PlayerId ve oyuncunun (kapsamda en son oynadığı) kulübü.</summary>
        public sealed class Dot { public int ClubId, PlayerId; public double X, Y; }
        /// <summary>Dağılım grafiği: iki eksen (ad, sayı biçimi, çoğu mu iyi), çeyrek yazıları (eksenin yüksek / düşük yarısı), çeyrek çizgileri (noktaların ortalaması) ve noktalar.</summary>
        public sealed class Chart
        {
            public string Title = "", XLabel = "", YLabel = "", XSuffix = "", YSuffix = "", XHigh = "", XLow = "", YHigh = "", YLow = "";
            public bool XHigherBetter, YHigherBetter, Players;
            public double XMid, YMid;
            public List<Dot> Dots = new List<Dot>();
            /// <summary>Rakibin (forvet grafiğinde FocusPlayerId'nin) çeyreği: yazısı ve tonu (+1 iki eksende iyi, −1 iki eksende kötü, 0 karışık). Rakip grafikte yoksa Note boştur.</summary>
            public string Note = ""; public int Tone; public int FocusPlayerId;
            /// <summary>Bir noktanın çeyreğinin tonu (çeyrek yazılarının rengi de bundan).</summary>
            public int ToneOf(bool xHigh, bool yHigh) { bool gx = xHigh == XHigherBetter, gy = yHigh == YHigherBetter; return gx && gy ? 1 : !gx && !gy ? -1 : 0; }
        }

        public int ClubId;
        /// <summary>Kapsamın adı ("Premier League", "Europa League" …), rakibin sayılan maç sayısı ve karşılaştırılan kulüp sayısı.</summary>
        public string Scope = ""; public int Matches, Clubs;
        public List<ShapeRow> Shapes = new List<ShapeRow>();
        public ShapeRow Expected;
        public List<Place> Eleven = new List<Place>();
        public List<StatRow> Attack = new List<StatRow>(), Defence = new List<StatRow>();
        public List<string> AttackNotes = new List<string>(), DefenceNotes = new List<string>();
        public List<Chart> Charts = new List<Chart>();
        public List<KeyPlayer> Keys = new List<KeyPlayer>();
        public bool HasData => Matches > 0;

        /// <summary>Şekil kaydı olmayan (eski) maçta ilk 11'in şekline yazılan süre: doksan dakika.</summary>
        private const int FullMatchSeconds = 90 * 60;
        /// <summary>Özet cümleleri: genel yargıdan sonra en çok bu kadar satırın cümlesi yazılır (yalnız rapor yazısı).</summary>
        private const int MaxNotes = 3;

        // ---------- şekil yardımcıları ----------
        /// <summary>Yer kodlarının maskesi (bit = Lineup.Pitch sırası — maç motorunun maskesiyle aynı).</summary>
        public static int MaskOf(IEnumerable<string> slots)
        {
            int mask = 0;
            foreach (var code in slots) for (int i = 0; i < Lineup.Pitch.Length; i++) if (Lineup.Pitch[i].Code == code) { mask |= 1 << i; break; }
            return mask;
        }
        /// <summary>Maskenin yerleri, kaleciden forvete (Lineup.Order).</summary>
        public static List<PitchSlot> SlotsOf(int mask)
        {
            var list = new List<PitchSlot>();
            for (int i = 0; i < Lineup.Pitch.Length; i++) if ((mask & (1 << i)) != 0) list.Add(Lineup.Pitch[i]);
            return list.OrderBy(s => Lineup.Order(s.Code)).ToList();
        }
        /// <summary>Şeklin adı: hazır dizilişlerden biriyse onun adı; değilse hatların sayısı — savunma (kanat bekler dâhil) · ön libero · orta saha · hücum orta saha · forvet, boş hat yazılmaz.</summary>
        public static string ShapeName(int mask)
        {
            foreach (var (name, slots) in Lineup.Formations) if (MaskOf(slots) == mask) return name;
            int def = 0, dm = 0, mid = 0, am = 0, st = 0;
            foreach (var s in SlotsOf(mask))
            {
                if (s.Code == "GK") continue;
                if (s.Row == 4 || s.Code == "WBL" || s.Code == "WBR") def++; else if (s.Row == 3) dm++; else if (s.Row == 2) mid++; else if (s.Row == 1) am++; else st++;
            }
            return string.Join("-", new[] { def, dm, mid, am, st }.Where(n => n > 0));
        }

        // ---------- takım toplamları ----------
        private sealed class Agg
        {
            public int M, MX, GF, GA, CS, Shots, SoT, Big, Poss, Passes, PassesOk, Corners, Fouls, FoulsWon, TW, Int, ShotsA, OppPasses, Tackles, TWX, Dribbles;
            public double Xg, XgA;
            public void Add(Match m, int side)
            {
                var t = m.Summary.Teams[side]; var o = m.Summary.Teams[1 - side];
                int gf = side == 0 ? m.HomeGoals : m.AwayGoals, ga = side == 0 ? m.AwayGoals : m.HomeGoals;
                M++; GF += gf; GA += ga; if (ga == 0) CS++;
                Shots += t.Shots; SoT += t.OnTarget; Big += t.BigChances; Poss += t.Possession; Passes += t.Passes; PassesOk += t.PassesOk; Corners += t.Corners; Fouls += t.Fouls; FoulsWon += o.Fouls;
                TW += t.TacklesWon; Int += t.Interceptions; ShotsA += o.Shots; OppPasses += o.Passes; Xg += t.Xg; XgA += o.Xg;
                if (m.Summary.Extended) { MX++; Tackles += t.Tackles; TWX += t.TacklesWon; Dribbles += t.Dribbles; }
            }
        }
        private static double Div(double a, double b) => b > 0 ? a / b : double.NaN;

        /// <summary>Sayı satırının tanımı: uzun ad (ipucu), radar ekseninin kısa adı, hesap, çoğu mu iyi, sayı biçimi ve özet cümleleri (sırası üst üçte birdeyse Good, alt üçte birdeyse Bad — sayısız).</summary>
        private sealed class Def { public string Label, Short, Good, Bad; public Func<Agg, double> F; public bool Higher; public string Format = "0.0", Suffix = ""; }
        private static readonly Def[] AttackDefs =
        {
            new Def { Label = "Goals / game", Short = "Goals", F = a => Div(a.GF, a.M), Higher = true, Format = "0.00", Good = "Scores more goals than most teams.", Bad = "Scores fewer goals than most teams." },
            new Def { Label = "xG / game", Short = "xG", F = a => Div(a.Xg, a.M), Higher = true, Format = "0.00", Good = "Creates better chances than most teams.", Bad = "Creates poorer chances than most teams." },
            new Def { Label = "Shots / game", Short = "Shots", F = a => Div(a.Shots, a.M), Higher = true, Good = "Shoots more often than most teams.", Bad = "Shoots less often than most teams." },
            new Def { Label = "Shots on target", Short = "On target", F = a => 100 * Div(a.SoT, a.Shots), Higher = true, Format = "0", Suffix = "%", Good = "Hits the target with a high share of its shots.", Bad = "Hits the target with a low share of its shots." },
            new Def { Label = "Clear-cut chances / game", Short = "Clear chances", F = a => Div(a.Big, a.M), Higher = true, Good = "Creates many clear-cut chances.", Bad = "Creates few clear-cut chances." },
            new Def { Label = "Possession", Short = "Possession", F = a => Div(a.Poss, a.M), Higher = true, Format = "0", Suffix = "%", Good = "Keeps the ball more than most teams.", Bad = "Sees less of the ball than most teams." },
            new Def { Label = "Pass completion", Short = "Pass completion", F = a => 100 * Div(a.PassesOk, a.Passes), Higher = true, Format = "0", Suffix = "%", Good = "Passes accurately.", Bad = "Gives the ball away with loose passing." },
            new Def { Label = "Dribbles / game", Short = "Dribbles", F = a => Div(a.Dribbles, a.MX), Higher = true, Good = "Takes players on more than most teams.", Bad = "Rarely takes players on." },
            new Def { Label = "Corners / game", Short = "Corners", F = a => Div(a.Corners, a.M), Higher = true, Good = "Wins many corners.", Bad = "Wins few corners." },
            new Def { Label = "Fouls won / game", Short = "Fouls won", F = a => Div(a.FoulsWon, a.M), Higher = true, Good = "Draws many fouls.", Bad = "Draws few fouls." },
        };
        private static readonly Def[] DefenceDefs =
        {
            new Def { Label = "Goals conceded / game", Short = "Conceded", F = a => Div(a.GA, a.M), Higher = false, Format = "0.00", Good = "Concedes fewer goals than most teams.", Bad = "Concedes more goals than most teams." },
            new Def { Label = "xG against / game", Short = "xG against", F = a => Div(a.XgA, a.M), Higher = false, Format = "0.00", Good = "Gives away few good chances.", Bad = "Gives away many good chances." },
            new Def { Label = "Shots faced / game", Short = "Shots faced", F = a => Div(a.ShotsA, a.M), Higher = false, Good = "Faces fewer shots than most teams.", Bad = "Faces more shots than most teams." },
            new Def { Label = "Clean sheets", Short = "Clean sheets", F = a => a.M > 0 ? a.CS : double.NaN, Higher = true, Format = "0.#", Good = "Keeps more clean sheets than most teams.", Bad = "Rarely keeps a clean sheet." },
            new Def { Label = "Opposition conversion", Short = "Opp. conversion", F = a => 100 * Div(a.GA, a.ShotsA), Higher = false, Format = "0", Suffix = "%", Good = "Opponents score from few of their shots.", Bad = "Opponents score from a high share of their shots." },
            new Def { Label = "Possession won / game", Short = "Possession won", F = a => Div(a.TW + a.Int, a.M), Higher = true, Good = "Wins the ball back more than most teams.", Bad = "Wins the ball back less than most teams." },
            new Def { Label = "Tackles won", Short = "Tackles won", F = a => 100 * Div(a.TWX, a.Tackles), Higher = true, Format = "0", Suffix = "%", Good = "Wins a high share of its tackles.", Bad = "Loses a high share of its tackles." },
            new Def { Label = "Opposition passes per defensive action", Short = "Passes allowed", F = a => Div(a.OppPasses, a.TW + a.Int + a.Fouls), Higher = false, Good = "Gives opponents little time on the ball.", Bad = "Lets opponents pass freely." },
            new Def { Label = "Fouls made / game", Short = "Fouls made", F = a => Div(a.Fouls, a.M), Higher = false, Good = "Fouls less often than most teams.", Bad = "Fouls more often than most teams." },
        };

        /// <summary>Kulüp dağılımının tanımı: iki eksenin hesabı, adı, biçimi, çoğu mu iyi ve yüksek / düşük yarının çeyrek yazısı.</summary>
        private sealed class ChartDef { public string Title, XLabel, YLabel, XSuffix = "", YSuffix = "", XHigh, XLow, YHigh, YLow; public Func<Agg, double> X, Y; public bool XHigher, YHigher; }
        private static readonly ChartDef[] ClubCharts =
        {
            new ChartDef { Title = "GOAL OUTPUT", XLabel = "xG against / game", YLabel = "xG / game", X = a => Div(a.XgA, a.M), Y = a => Div(a.Xg, a.M), XHigher = false, YHigher = true,
                XHigh = "Poor defending", XLow = "Strong defending", YHigh = "High expected goals", YLow = "Low expected goals" },
            new ChartDef { Title = "ATTACKING EFFICIENCY", XLabel = "Conversion rate", YLabel = "Shots / game", XSuffix = "%", X = a => 100 * Div(a.GF, a.Shots), Y = a => Div(a.Shots, a.M), XHigher = true, YHigher = true,
                XHigh = "Clinical finishing", XLow = "Wasteful finishing", YHigh = "Many shots", YLow = "Few shots" },
            new ChartDef { Title = "DEFENSIVE EFFICIENCY", XLabel = "Opposition conversion rate", YLabel = "Shots faced / game", XSuffix = "%", X = a => 100 * Div(a.GA, a.ShotsA), Y = a => Div(a.ShotsA, a.M), XHigher = false, YHigher = false,
                XHigh = "Leaky defence", XLow = "Tight defence", YHigh = "Busy defence", YLow = "Quiet defence" },
        };

        private static List<StatRow> Rows(Def[] defs, Dictionary<int, Agg> agg, int clubId)
        {
            var rows = new List<StatRow>();
            if (!agg.TryGetValue(clubId, out var mine)) return rows;
            foreach (var d in defs)
            {
                double v = d.F(mine); if (double.IsNaN(v) || double.IsInfinity(v)) continue;
                var all = agg.Values.Select(d.F).Where(x => !double.IsNaN(x) && !double.IsInfinity(x)).ToList();
                rows.Add(new StatRow { Label = d.Label, Short = d.Short, Value = v, Average = all.Average(), Best = d.Higher ? all.Max() : all.Min(), Worst = d.Higher ? all.Min() : all.Max(), HigherBetter = d.Higher,
                    Format = d.Format, Suffix = d.Suffix, Rank = 1 + all.Count(x => d.Higher ? x > v + 1e-9 : x < v - 1e-9), Of = all.Count, Good = d.Good, Bad = d.Bad });
            }
            return rows;
        }

        /// <summary>Özet cümleleri (sayısız): genel yargı + sırası uçta olan en çok MaxNotes satırın cümlesi (en uçtaki önce; eşitlikte tablo sırası). Üçten az kulüpte boş.</summary>
        private static List<string> Notes(string what, List<StatRow> rows)
        {
            var notes = new List<string>();
            if (rows.Count == 0 || rows.All(r => r.Of < 3)) return notes;
            int top = rows.Count(r => r.Third > 0), bottom = rows.Count(r => r.Third < 0);
            notes.Add($"{what} numbers are {(top > bottom ? "above" : top < bottom ? "below" : "around")} average.");
            foreach (var r in rows.Where(r => r.Third != 0).OrderBy(r => r.Third > 0 ? r.Rank - 1 : r.Of - r.Rank).Take(MaxNotes)) notes.Add(r.Third > 0 ? r.Good : r.Bad);
            return notes;
        }

        /// <summary>Çeyrek çizgileri (noktaların ortalaması) ve odaktaki noktanın çeyreği: yazı "dikey eksenin yarısı · yatay eksenin yarısı", ton iki eksene göre.</summary>
        private static void Finish(Chart ch, Dot focus)
        {
            if (ch.Dots.Count == 0) return;
            ch.XMid = ch.Dots.Average(d => d.X); ch.YMid = ch.Dots.Average(d => d.Y);
            if (focus == null) return;
            bool xh = focus.X >= ch.XMid, yh = focus.Y >= ch.YMid;
            ch.Note = (yh ? ch.YHigh : ch.YLow) + "  ·  " + (xh ? ch.XHigh : ch.XLow); ch.Tone = ch.ToneOf(xh, yh);
        }

        // ---------- rapor ----------
        /// <param name="opp">Rakip.</param>
        /// <param name="next">Sıradaki maç: kapsamı (yarışma) ve "önce oynanmış" sınırını (maçın günü) verir.</param>
        public static OppositionReport Build(World w, Club opp, Match next)
        {
            var rep = new OppositionReport { ClubId = opp?.Id ?? 0 };
            if (w == null || opp == null || next == null) return rep;
            IEnumerable<Match> pool; HashSet<int> clubs = null;
            if (w.SuperLigClubIds.Contains(opp.Id)) { pool = w.Fixture.Matches.Where(m => m.Competition == CompetitionKind.SuperLig); clubs = new HashSet<int>(w.SuperLigClubIds); rep.Scope = EuroCompetition.KindName(CompetitionKind.SuperLig); }
            else if (w.ChampionshipFixture != null && w.ChampionshipClubIds.Contains(opp.Id)) { pool = w.ChampionshipFixture.Matches.Where(m => m.Competition == CompetitionKind.Championship); clubs = new HashSet<int>(w.ChampionshipClubIds); rep.Scope = EuroCompetition.KindName(CompetitionKind.Championship); }
            else if (w.LeagueOf(opp.Id) is League lg)
            {   // oyunda oynanan öteki lig: yalnız yayımlanmış maçlar (hafta içinde oynanmış maç pazar gün sonuna kadar ekranda oynanmamış görünür — rapor da onu saymaz)
                var through = LeaguePlan.PublishedThrough(next.Date.Date);
                pool = lg.Fixture.Matches.Where(m => m.Date.Date <= through); clubs = new HashSet<int>(lg.ClubIds); rep.Scope = lg.Name;
            }
            else { var comp = next.Competition; pool = w.MainMatches().Where(m => m.Competition == comp); rep.Scope = EuroCompetition.KindName(comp); }
            var day = next.Date.Date;
            var played = pool.Where(m => m.Played && m.Summary != null && m.Competition != CompetitionKind.Friendly && m.Date.Date < day).OrderBy(m => m.Date).ThenBy(m => m.HomeClubId).ToList();

            // takım toplamları (rakip ve karşılaştırılan kulüpler)
            var agg = new Dictionary<int, Agg>();
            foreach (var m in played)
                for (int side = 0; side < 2; side++)
                {
                    int id = side == 0 ? m.HomeClubId : m.AwayClubId; if (clubs != null && !clubs.Contains(id)) continue;
                    if (!agg.TryGetValue(id, out var a)) agg[id] = a = new Agg();
                    a.Add(m, side);
                }
            var mine = played.Where(m => m.HomeClubId == opp.Id || m.AwayClubId == opp.Id).ToList();
            rep.Matches = mine.Count; rep.Clubs = agg.Count;
            if (mine.Count == 0) return rep;
            rep.Attack = Rows(AttackDefs, agg, opp.Id); rep.Defence = Rows(DefenceDefs, agg, opp.Id);
            rep.AttackNotes = Notes("Attacking", rep.Attack); rep.DefenceNotes = Notes("Defensive", rep.Defence);

            // dağılımlar: kapsamdaki bütün kulüpler (iki sayısı da hesaplanabilenler), kulüp sırasıyla
            foreach (var d in ClubCharts)
            {
                var ch = new Chart { Title = d.Title, XLabel = d.XLabel, YLabel = d.YLabel, XSuffix = d.XSuffix, YSuffix = d.YSuffix, XHigh = d.XHigh, XLow = d.XLow, YHigh = d.YHigh, YLow = d.YLow, XHigherBetter = d.XHigher, YHigherBetter = d.YHigher };
                foreach (var kv in agg.OrderBy(k => k.Key))
                {
                    double x = d.X(kv.Value), y = d.Y(kv.Value); if (double.IsNaN(x) || double.IsInfinity(x) || double.IsNaN(y) || double.IsInfinity(y)) continue;
                    ch.Dots.Add(new Dot { ClubId = kv.Key, X = x, Y = y });
                }
                Finish(ch, ch.Dots.FirstOrDefault(p => p.ClubId == opp.Id));
                if (ch.Dots.Count > 0) rep.Charts.Add(ch);
            }
            // forvetler (ST / CF): oyuncu satırlarından süre, gol, şut — kulübünün (kapsamda en son oynadığı) maçlarının en az üçte biri kadar süre almış olanlar; 90 dakikaya oranlanır
            {
                var fw = new Dictionary<int, (int min, int goals, int shots, int club)>();
                foreach (var m in played)
                    foreach (var p in m.Summary.Players)
                    {
                        int cid = p.Team == 0 ? m.HomeClubId : m.AwayClubId; if (!agg.ContainsKey(cid)) continue;
                        var cur = fw.TryGetValue(p.PlayerId, out var f) ? f : (0, 0, 0, 0);
                        fw[p.PlayerId] = (cur.Item1 + p.Minutes, cur.Item2 + p.Goals, cur.Item3 + p.Shots, cid);
                    }
                var ch = new Chart { Title = "SCORING  ·  FORWARDS", XLabel = "Shots / 90 minutes", YLabel = "Goals / 90 minutes", XHigh = "Many shots", XLow = "Few shots", YHigh = "High scoring", YLow = "Low scoring", XHigherBetter = true, YHigherBetter = true, Players = true };
                Dot focus = null; int focusMin = 0;
                foreach (var kv in fw.OrderBy(k => k.Key))
                {
                    var pl = w.GetPlayer(kv.Key); if (pl == null || (pl.Position != Position.ST && pl.Position != Position.CF)) continue;
                    if (kv.Value.min <= 0 || kv.Value.min * 3 < 90 * agg[kv.Value.club].M) continue;
                    var dot = new Dot { PlayerId = kv.Key, ClubId = kv.Value.club, X = 90.0 * kv.Value.shots / kv.Value.min, Y = 90.0 * kv.Value.goals / kv.Value.min };
                    ch.Dots.Add(dot);
                    if (kv.Value.club == opp.Id && pl.ClubId == opp.Id && kv.Value.min > focusMin) { focus = dot; focusMin = kv.Value.min; }
                }
                ch.FocusPlayerId = focus?.PlayerId ?? 0;
                Finish(ch, focus);
                if (ch.Dots.Count > 0) rep.Charts.Add(ch);
            }

            // dizilişler ve ilk 11 sayımları
            var shapes = new Dictionary<int, ShapeRow>();
            var starts = new List<(int mask, DateTime date, List<(string slot, int id)> xi)>();
            var mins = new Dictionary<int, int>(); var goals = new Dictionary<int, int>(); var assists = new Dictionary<int, int>(); var rating = new Dictionary<int, (double sum, int n)>();
            ShapeRow RowOf(int mask) { if (!shapes.TryGetValue(mask, out var r)) shapes[mask] = r = new ShapeRow { Mask = mask, Name = ShapeName(mask) }; return r; }
            foreach (var m in mine)
            {
                int side = m.HomeClubId == opp.Id ? 0 : 1; var sm = m.Summary;
                var xi = sm.Players.Where(p => p.Team == side && p.Started && Lineup.IsPitchCode(p.Slot)).Select(p => (p.Slot, p.PlayerId)).ToList();
                int startMask;
                if (sm.Shapes[side].Count > 0)
                {
                    startMask = sm.Shapes[side][0].Mask;
                    foreach (var s in sm.Shapes[side]) { var r = RowOf(s.Mask); r.Seconds += s.Seconds; r.BigChances += s.BigChances; if (m.Date > r.Last) r.Last = m.Date; }
                }
                else
                {   // şekil kaydı yok (eski maç): ilk 11'in yerlerinden — maçın tamamı o şekle
                    startMask = MaskOf(xi.Select(x => x.Slot)); if (xi.Count < 11) continue;
                    var r = RowOf(startMask); r.Seconds += FullMatchSeconds; r.BigChances += sm.Teams[side].BigChances; if (m.Date > r.Last) r.Last = m.Date;
                }
                RowOf(startMask).Started++;
                starts.Add((startMask, m.Date, xi));
            }
            foreach (var m in mine)
            {
                int side = m.HomeClubId == opp.Id ? 0 : 1;
                foreach (var p in m.Summary.Players.Where(p => p.Team == side))
                {
                    mins[p.PlayerId] = (mins.TryGetValue(p.PlayerId, out int mn) ? mn : 0) + p.Minutes;
                    if (p.Goals > 0) goals[p.PlayerId] = (goals.TryGetValue(p.PlayerId, out int g) ? g : 0) + p.Goals;
                    if (p.Assists > 0) assists[p.PlayerId] = (assists.TryGetValue(p.PlayerId, out int a) ? a : 0) + p.Assists;
                    if (p.Rating > 0) { var cur = rating.TryGetValue(p.PlayerId, out var rt) ? rt : (0.0, 0); rating[p.PlayerId] = (cur.Item1 + p.Rating, cur.Item2 + 1); }
                }
            }
            double total = shapes.Values.Sum(r => (double)r.Seconds);
            foreach (var r in shapes.Values) r.Share = total > 0 ? r.Seconds / total : 0;
            rep.Shapes = shapes.Values.OrderByDescending(r => r.Seconds).ThenByDescending(r => r.Started).ThenBy(r => r.Mask).ToList();
            rep.Expected = shapes.Values.OrderByDescending(r => r.Started).ThenByDescending(r => r.Seconds).ThenByDescending(r => r.Last).ThenBy(r => r.Mask).FirstOrDefault();

            // bugün oynayabilenler (sakat, cezalı, kiralık gitmiş değil) — eksikler maç günü mesajında zaten yazar
            var squad = w.PlayersOf(opp).Concat(w.YouthOf(opp)).GroupBy(p => p.Id).Select(g => g.First()).ToList();
            var fit = new Dictionary<int, Player>();
            foreach (var p in squad)
            {
                if (p.Injury != null || p.BanFor(next.Competition) > 0) continue;
                if (w.LoanLive(p.Id) is PlayerLoan loan && loan.ToClubId != opp.Id) continue;
                fit[p.Id] = p;
            }

            // muhtemel 11
            if (rep.Expected != null)
            {
                var used = new HashSet<int>(); var places = SlotsOf(rep.Expected.Mask).Select(s => new Place { Slot = s.Code }).ToList();
                void Fill(IEnumerable<(int mask, DateTime date, List<(string slot, int id)> xi)> from)
                {
                    foreach (var pl in places)
                    {
                        if (pl.PlayerId != 0) continue;
                        var best = from.SelectMany(s => s.xi.Where(x => x.slot == pl.Slot).Select(x => (x.id, s.date))).Where(x => fit.ContainsKey(x.id) && !used.Contains(x.id))
                            .GroupBy(x => x.id).Select(g => (id: g.Key, n: g.Count(), last: g.Max(x => x.date))).OrderByDescending(x => x.n).ThenByDescending(x => x.last).ThenBy(x => x.id).FirstOrDefault();
                        if (best.n > 0) { pl.PlayerId = best.id; pl.Starts = best.n; used.Add(best.id); }
                    }
                }
                Fill(starts.Where(s => s.mask == rep.Expected.Mask));   // önce o şekille başlanan maçlar
                Fill(starts);                                           // sonra bütün maçlar
                foreach (var pl in places)
                {   // hâlâ boş yer: o yerin mevkilerinde (tercih sırasıyla) en çok süre almış, oynayabilen oyuncu
                    if (pl.PlayerId != 0) continue; var slot = Lineup.Slot(pl.Slot); if (slot == null) continue;
                    foreach (var pos in slot.Prefs)
                    {
                        var c = fit.Values.Where(p => p.Position == pos && !used.Contains(p.Id) && mins.TryGetValue(p.Id, out int mn) && mn > 0).OrderByDescending(p => mins[p.Id]).ThenBy(p => p.Id).FirstOrDefault();
                        if (c != null) { pl.PlayerId = c.Id; used.Add(c.Id); break; }
                    }
                }
                rep.Eleven = places;
            }

            // öne çıkanlar (bugün kulüpte olanlar)
            bool Here(int id) => w.GetPlayer(id) is Player p && p.ClubId == opp.Id;
            int Min(int id) => mins.TryGetValue(id, out int mn) ? mn : 0;
            var sc = goals.Where(k => Here(k.Key)).OrderByDescending(k => k.Value).ThenBy(k => Min(k.Key)).ThenBy(k => k.Key).FirstOrDefault();
            if (sc.Value > 0) rep.Keys.Add(new KeyPlayer { Label = "Top scorer", PlayerId = sc.Key, Value = sc.Value == 1 ? "1 goal" : $"{sc.Value} goals" });
            var asx = assists.Where(k => Here(k.Key)).OrderByDescending(k => k.Value).ThenBy(k => Min(k.Key)).ThenBy(k => k.Key).FirstOrDefault();
            if (asx.Value > 0) rep.Keys.Add(new KeyPlayer { Label = "Most assists", PlayerId = asx.Key, Value = asx.Value == 1 ? "1 assist" : $"{asx.Value} assists" });
            int need = Math.Max(1, (mine.Count + 2) / 3);   // puan ortalaması: maçların en az üçte birinde oynamış
            var br = rating.Where(k => Here(k.Key) && k.Value.n >= need).Select(k => (id: k.Key, avg: k.Value.sum / k.Value.n)).OrderByDescending(x => x.avg).ThenBy(x => x.id).FirstOrDefault();
            if (br.avg > 0) rep.Keys.Add(new KeyPlayer { Label = "Best average rating", PlayerId = br.id, Value = br.avg.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) });
            return rep;
        }
    }
}
