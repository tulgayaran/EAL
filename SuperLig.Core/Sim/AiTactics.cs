using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using SuperLig.Core.Sim.Matches;

namespace SuperLig.Core.Sim
{
    /// <summary>Yapay zekâ menajer karakteri: her kulübe sabit (dünya seed'i + kulüp kimliğinden; kayda girmez) — kararların eşiklerini kaydırır (tasarım §9.3).</summary>
    public enum AiProfile { Cautious, Balanced, Bold }

    /// <summary>
    /// Maç hazırlığında menajer rakibin tamamlanmış maçlarını ve genel gücünü görebilir.
    /// Bugünkü rakip talimatları ve ilk on biri gizlidir. Kendi dizilişi ve ilk on biri seçildikten
    /// sonra stil, mentalite, roller ve talimatlar bu kadroya göre belirlenir.
    /// Aynı girdilerde canlı maç ve gün sonu tekrarı aynı planı üretir.
    /// Yönetim modülü (transfer, kadro yenileme) ayrıdır ve sonra gelir.
    /// </summary>
    public static class AiTactics
    {
        /// <summary>Kulübün menajer karakteri: seed ve kulüp kimliğinden sabit — %30 temkinli, %40 dengeli, %30 cesur.</summary>
        public static AiProfile ProfileOf(World world, Club club)
        {
            if (club == null) return AiProfile.Balanced;
            uint h = (uint)(world.Settings.Seed * 2654435761u) ^ (uint)(club.Id * 40503u + 7); h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
            int r = (int)(h % 10);
            return r < 3 ? AiProfile.Cautious : r < 7 ? AiProfile.Balanced : AiProfile.Bold;
        }
        public static string ProfileLabel(AiProfile p) => p switch { AiProfile.Cautious => "Cautious", AiProfile.Bold => "Bold", _ => "Balanced" };

        /// <summary>Kadro profilinden stil — LİGE GÖRE: ilk 11'in kaleci dışı bileşik ortalamaları (kurma, pres, hız, orta, hava, yaratıcılık) ligin kulüplerinin ortalamasına ve sapmasına göre z-puanına çevrilir
        /// (ham toplamla her kulüp Gegenpress çıkıyordu: pres + ½ hız hep en büyüktü), stil puanı: Gegenpress z(pres) + ½ z(hız) · Control Possession z(kurma) + ½ z(yaratıcılık) · Wing Play z(orta) + ½ z(hız)
        /// · Counter Attack z(hız) + ½ z(hava) − ½ z(kurma); kademe payı: Top → Gegenpress / Control Possession +0,3; Mid → Wing Play / Counter Attack +0,2; Low → Counter Attack +0,5, Wing Play +0,2, Gegenpress −0,5
        /// (zayıf takım yüksek basmaz). Puanlar olasılığa çevrilir (softmax, sıcaklık AiStyleTemperature: 1 puan önde olan stil ~%75) ve kulübün o sezonki zarı (seed + kulüp + sezon; sezon boyunca sabit, her sezon yeniden)
        /// stili seçer — en uygun stil en olası olandır, kesin değil: aynı kadroyla iki menajer iki ayrı stil oynayabilir. Deterministik: ağda her uçta aynı. Lig referansı dünya başına bir kez hesaplanır.
        /// Rakibin stilini kestirmek için de kullanılır (rakibin hazırlığına bakılmaz: döngü olmaz).</summary>
        public static TacticStyle BaseStyle(World world, Club club, Lineup lineup = null)
        {
            var w = StyleWeights(world, club, lineup);
            double u = StyleRoll(world, club), acc = 0;
            for (int i = 0; i < StyleOrder.Length; i++) { acc += w[i]; if (u < acc) return StyleOrder[i]; }
            return StyleOrder[StyleOrder.Length - 1];
        }

        // DialsOf her iki menajer için aynı stil tabanını kurar. Bunlar YZ'nin
        // ek tercihleri için sınırlar. Nötr bir kademeyi kendiliğinden etkinleştirmez.
        private static void PreserveStyle(TacticStyle style, int[] levels)
        {
            void Range(Instruction order, int lo, int hi)
            {
                int i = (int)order;
                levels[i] = Math.Min(hi, Math.Max(lo, levels[i]));
            }
            switch (style)
            {
                case TacticStyle.Gegenpress:
                    Range(Instruction.Pressing, 0, 1);
                    Range(Instruction.CounterPress, 0, 1);
                    break;
                case TacticStyle.ControlPossession:
                    Range(Instruction.Directness, -1, 0);
                    Range(Instruction.PassReception, -1, 0);
                    break;
                case TacticStyle.WingPlay:
                    Range(Instruction.Width, 0, 1);
                    if (levels[(int)Instruction.Focus] == 1) levels[(int)Instruction.Focus] = 0;
                    break;
                case TacticStyle.CounterAttack:
                    Range(Instruction.CounterAttack, 0, 1);
                    Range(Instruction.Directness, 0, 1);
                    break;
                case TacticStyle.ParkTheBus:
                    Range(Instruction.DefensiveLine, -1, 0);
                    Range(Instruction.Pressing, -1, 0);
                    break;
            }
        }
        private static readonly (Instruction ins, int lv)[][] Customary =
        {
            new[] { (Instruction.Tempo, 1) },
            new[] { (Instruction.Tempo, -1), (Instruction.Patience, 1), (Instruction.LongShots, -1) },
            new (Instruction ins, int lv)[0],
            new[] { (Instruction.DefensiveLine, -1), (Instruction.PassReception, 1), (Instruction.Pressing, -1), (Instruction.Tempo, 1) },
            new[] { (Instruction.Directness, 1), (Instruction.CounterAttack, 1), (Instruction.Width, -1), (Instruction.Marking, 1) },
        };
        /// <summary>Serbest talimatın KADRO UYUMU: [talimat, Instruction sırasıyla] → kadro profilinin göreli z-puanlarına ağırlık ([0] kurma · [1] pres · [2] hız · [3] orta · [4] hava · [5] yaratıcılık); artı puan kademeyi
        /// yukarı çeker. Orta iyi → geniş; hızlı → yüksek tempo, yüksek hat, kontra, boşluğa pas, çalım; pres iyi → pres, karşı pres, sert müdahale; hava iyi ve kurma zayıf → direkt; yaratıcı → topu ceza sahasına işler,
        /// ortacı / havacı → erken orta. Hücum odağı kategoriktir: puan "kanat eğilimi"dir (orta − yaratıcılık). Zaman geçirme, markaj ve uzaktan şut kadroya bakmaz.</summary>
        private static readonly double[][] Fit =
        {
            new[] { 0, 0, 0, 1.0, 0, 0 },          // Width
            new[] { 0, 0, 1.0, 0, 0, 0 },          // Tempo
            new[] { 0, 0, 0, 0, 0, 0.0 },          // TimeWasting (maç öncesi seçilmez)
            new[] { 0, 0, 0.5, 0, 0, 0.5 },        // Dribbling
            new[] { -0.5, 0, 0, 0, 0.5, 0 },       // Directness
            new[] { 0, 1.0, 0, 0, 0, 0 },          // Tackling
            new[] { 0, 0, 1.0, 0, 0, 0 },          // DefensiveLine
            new[] { 0, 1.0, 0, 0, 0, 0 },          // Pressing
            new[] { -0.5, 0, 1.0, 0, 0, 0 },       // CounterAttack
            new[] { 0, 0, 0, -0.5, -0.5, 1.0 },    // Patience
            new[] { 0, 0, 0, 0.5, 0, -0.5 },       // Focus (kanat eğilimi)
            new[] { 0, 0, 0, 0, 0, 0.0 },          // Marking
            new[] { 0, 1.0, 0, 0, 0, 0 },          // CounterPress
            new[] { -0.5, 0, 0.5, 0, 0, 0 },       // PassReception
            new[] { 0, 0, 0, 0, 0, 0.0 },          // LongShots
        };
        /// <summary>Bağlamla (güç farkı, ev / deplasman, tablo) bir kademe oynayan serbest talimatlar; karakter payı bunlara ve müdahaleye girer (cesur yukarı, temkinli aşağı).</summary>
        private static readonly Instruction[] ContextSet = { Instruction.Pressing, Instruction.DefensiveLine, Instruction.Tempo };
        private static readonly Instruction[] ProfileSet = { Instruction.Pressing, Instruction.DefensiveLine, Instruction.Tempo, Instruction.Tackling };

        /// <summary>Stil tabanından ayrı, kadro ve menajere bağlı ek emirler.
        /// Takım bilinmiyorsa stilin doğal değerlerini değiştiren emir yoktur.</summary>
        public static int[] SeasonInstructions(World world, Club club, TacticStyle style, Lineup lineup = null)
        {
            var r = new int[Tactic.InstructionCount];
            if (world == null || club == null) return r;
            var c = GameConfig.Current; var z = SquadZ(world, club, lineup); var profile = ProfileOf(world, club);
            var lean = new double[r.Length];
            foreach (var (ins, lv) in Customary[(int)style]) lean[(int)ins] = lv * c.AiInstrStyleLean;
            double pl = profile == AiProfile.Bold ? c.AiInstrProfileLean : profile == AiProfile.Cautious ? -c.AiInstrProfileLean : 0;
            if (pl != 0) foreach (var ins in ProfileSet) lean[(int)ins] += pl;
            for (int i = 0; i < r.Length; i++)
            {
                if (i == (int)Instruction.TimeWasting) continue;
                double fit = 0; var w = Fit[i]; for (int k = 0; k < w.Length && k < z.Length; k++) fit += w[k] * z[k];
                double x = lean[i] + c.AiInstrFit * fit + c.AiInstrSpread * InstrRoll(world, club, i);
                int rg = Tactic.Range((Instruction)i);
                int lv = i == (int)Instruction.Focus ? (x >= 0.5 ? -1 : x <= -0.5 ? 1 : 0)   // hücum odağı kategorik: kanat eğilimi yüksekse iki kanat, düşükse orta; tek kanat seçilmez
                    : (int)Math.Round(x, MidpointRounding.AwayFromZero);
                r[i] = Math.Max(-rg, Math.Min(rg, lv));
            }
            PreserveStyle(style, r);
            return r;
        }
        /// <summary>Beş stilin her biri için kulübün talimatları ([stil] → kademeler): maç girdisine yazılır (MatchTeamInput.StyleInstr) — maç içinde stil değişince taban buradan alınır, motor dünyaya bakmaz.</summary>
        public static int[][] SeasonInstructionsAll(World world, Club club, Lineup lineup = null)
        {
            int n = Tactic.Styles.Length;
            var all = new int[n][];
            if (world == null || club == null)
            {
                for (int i = 0; i < n; i++) all[i] = new int[Tactic.InstructionCount];
                return all;
            }
            lineup ??= Lineup.AutoPick(world, club);
            for (int i = 0; i < n; i++) all[i] = SeasonInstructions(world, club, (TacticStyle)i, lineup);
            return all;
        }
        /// <summary>Kadronun GÖRELİ profili: olağan ilk 11'in bileşik z-puanları (lig ölçüsüne göre) eksi kendi ortalaması — takımın genel gücü değil, hangi yanının öne çıktığı; ±AiInstrZCap'e kırpılır.</summary>
        private static double[] SquadZ(World world, Club club, Lineup lineup)
        {
            lineup ??= Lineup.AutoPick(world, club);
            var prof = Profile(world, lineup); var (mean, sd) = LeagueReference(world); int n = prof.Length; var z = new double[n]; double avg = 0;
            for (int k = 0; k < n; k++) { z[k] = k >= sd.Length || sd[k] <= 1e-6 ? 0 : (prof[k] - mean[k]) / sd[k]; avg += z[k] / n; }
            double cap = GameConfig.Current.AiInstrZCap;
            for (int k = 0; k < n; k++) z[k] = Math.Max(-cap, Math.Min(cap, z[k] - avg));
            return z;
        }
        /// <summary>Kulübün o talimattaki sezon zarı (≈ standart normal: dört düzgün zarın toplamından; üstel işlev yok — her makinede bit bit aynı): seed + kulüp + sezon + talimat.</summary>
        private static double InstrRoll(World world, Club club, int instr)
        {
            double s = 0;
            for (int k = 0; k < 4; k++)
            {
                uint h = (uint)(world.Settings.Seed * 2246822519u) ^ (uint)(club.Id * 3266489917u + 668265263u * (uint)world.Calendar.Season) ^ (uint)((instr * 4 + k + 1) * 374761393u);
                h ^= h >> 15; h *= 0x85ebca6b; h ^= h >> 13; h *= 0xc2b2ae35; h ^= h >> 16;
                s += (h & 0xFFFFFF) / 16777216.0;
            }
            return (s - 2.0) * Math.Sqrt(3.0);
        }

        // İnsan ve YZ aynı seçenekleri aynı dağılımdan öğrenir. Eski YZ
        // kayıtlarında yalnız beş stil vardır. Geçişte bu puanları koru.
        private static void SeedFamiliarity(World world, Club club, TacticFamiliarity fam)
        {
            fam.Init(new Random(unchecked(world.Settings.Seed * 31 + club.Id * 7919 + 0x51F)));
            if (club.IsHuman || !club.AiStyleFamSet) return;
            for (int i = 0; i < fam.Style.Length; i++)
                if (club.AiStyleFam[i] > 0)
                    fam.Style[i] = Math.Max(fam.StyleFloor[i], Math.Min(100, club.AiStyleFam[i]));
        }

        // Önizleme ve maç hazırlığı kulübün kayıtlı puanlarını değiştirmez.
        internal static TacticFamiliarity MatchFamiliarity(World world, Club club)
        {
            var fam = club.Familiarity;
            if (fam.IsSet) return fam;
            var initial = fam.Clone();
            SeedFamiliarity(world, club, initial);
            return initial;
        }

        internal static void SyncStyleFamiliarity(Club club)
        {
            if (!club.IsHuman)
                Array.Copy(club.Familiarity.Style, club.AiStyleFam, club.AiStyleFam.Length);
        }

        public static void InitStyleFamiliarity(World world, Club club)
        {
            if (club == null || club.Familiarity.IsSet) return;
            SeedFamiliarity(world, club, club.Familiarity);
            SyncStyleFamiliarity(club);
        }

        public static int InitStyleFamiliarity(World world)
        {
            int n = 0;
            foreach (var club in world.Clubs)
            {
                if (club.IsHuman || club.Familiarity.IsSet || club.PlayerIds.Count < 11) continue;
                InitStyleFamiliarity(world, club);
                n++;
            }
            return n;
        }

        /// <summary>Stil seçiminin sırası (StyleWeights ile aynı): Gegenpress, Control Possession, Wing Play, Counter Attack.</summary>
        public static readonly TacticStyle[] StyleOrder = { TacticStyle.Gegenpress, TacticStyle.ControlPossession, TacticStyle.WingPlay, TacticStyle.CounterAttack };

        /// <summary>Stil olasılıkları (StyleOrder sırasıyla, toplam 1): kadro uyumu z-puanları + kademe payı → softmax(puan / AiStyleTemperature).</summary>
        public static double[] StyleWeights(World world, Club club, Lineup lineup = null)
        {
            lineup ??= Lineup.AutoPick(world, club);
            var prof = Profile(world, lineup); var (mean, sd) = LeagueReference(world);
            double Z(int k) => sd[k] <= 1e-6 ? 0 : (prof[k] - mean[k]) / sd[k];
            double gp = Z(1) + 0.5 * Z(2), cp = Z(0) + 0.5 * Z(5), wp = Z(3) + 0.5 * Z(2), ca = Z(2) + 0.5 * Z(4) - 0.5 * Z(0);
            switch (club?.Tier)
            {
                case Tier.Top: gp += 0.3; cp += 0.3; break;
                case Tier.Mid: wp += 0.2; ca += 0.2; break;
                case Tier.Low: ca += 0.5; wp += 0.2; gp -= 0.5; break;
            }
            double tau = Math.Max(0.05, GameConfig.Current.AiStyleTemperature);
            var sc = new[] { gp, cp, wp, ca }; double mx = sc.Max(), sum = 0;
            var w = new double[sc.Length];
            for (int i = 0; i < sc.Length; i++) { w[i] = DMath.Exp((sc[i] - mx) / tau); sum += w[i]; }
            for (int i = 0; i < sc.Length; i++) w[i] /= sum;
            return w;
        }

        /// <summary>Kulübün sezonluk stil zarı [0, 1): seed, kulüp kimliği ve sezon numarasından sabit — sezon içinde stil maçtan maça değişmez, yeni sezonda yeniden çekilir.</summary>
        private static double StyleRoll(World world, Club club)
        {
            uint h = (uint)(world.Settings.Seed * 2246822519u) ^ (uint)((club?.Id ?? 0) * 3266489917u + 668265263u * (uint)world.Calendar.Season);
            h ^= h >> 15; h *= 0x85ebca6b; h ^= h >> 13; h *= 0xc2b2ae35; h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777216.0;
        }

        /// <summary>İlk 11'in (kaleci dışı) bileşik ortalamaları: [0] kurma · [1] pres · [2] hız · [3] orta · [4] hava · [5] yaratıcılık.</summary>
        private static double[] Profile(World world, Lineup lineup)
        {
            var xi = lineup.Slots.Where(kv => Lineup.IsPitchCode(kv.Value)).Select(kv => world.GetPlayer(kv.Key)).Where(p => p != null && !p.IsGoalkeeper).ToList();
            var comps = new[] { Comp.BuildUp, Comp.Press, Comp.Pace, Comp.Cross, Comp.Aerial, Comp.Create };
            var r = new double[comps.Length];
            if (xi.Count == 0) { for (int k = 0; k < r.Length; k++) r[k] = 10; return r; }
            foreach (var p in xi) { var c = MatchRatings.Compute(p); for (int k = 0; k < comps.Length; k++) r[k] += c[(int)comps[k]]; }
            for (int k = 0; k < r.Length; k++) r[k] /= xi.Count;
            return r;
        }

        /// <summary>Ligin kulüplerinin (Quick Pick ilk 11) profil ortalaması ve standart sapması — DÜNYADA saklanan değer (World.AiLeagueMean / AiLeagueSd: pazartesi yenilenir, kayda ve anlık görüntüye girer;
        /// her bilgisayarda aynı). Henüz saklanmamışsa (yeni dünyanın ilk günü) o anki dünyadan hesaplanır, saklanmaz. Tek kulüplü ligde sapma 0 → z 0 (Gegenpress varsayılan değil: ilk eşit stil).</summary>
        private static (double[] mean, double[] sd) LeagueReference(World world)
            => world.AiLeagueMean != null && world.AiLeagueSd != null ? (world.AiLeagueMean, world.AiLeagueSd) : ComputeLeagueReference(world);

        /// <summary>Stil ölçüsünü o anki dünyadan yeniden hesaplar ve dünyaya yazar. Yalnız her kopyada aynı anda işleyen yerlerden çağrılır: gün ilerleyişi (pazartesi ya da değer yokken — GameSession)
        /// ve diskten yükleme (değeri olmayan eski kayıt — SaveGame.ReadFile; istemciler değeri host'un anlık görüntüsünden alır).</summary>
        public static void RefreshLeagueReference(World world)
        {
            var (mean, sd) = ComputeLeagueReference(world);
            world.AiLeagueMean = mean; world.AiLeagueSd = sd;
        }

        private static (double[] mean, double[] sd) ComputeLeagueReference(World world)
        {
            var rows = world.SuperLigClubs.Where(c => c.PlayerIds.Count >= 11).Select(c => Profile(world, Lineup.AutoPick(world, c))).ToList();
            var mean = new double[6]; var sd = new double[6];
            if (rows.Count > 0)
            {
                for (int k = 0; k < 6; k++) { mean[k] = rows.Average(r => r[k]); sd[k] = Math.Sqrt(rows.Average(r => (r[k] - mean[k]) * (r[k] - mean[k]))); }
            }
            return (mean, sd);
        }

        /// <summary>Puan tablosu payı: lig maçında, iki kulüp de en az 5 maç oynamışsa (rakip sırası − kendi sırası) × 3 / (kulüp sayısı − 1) — lider dipteki takıma karşı +3, dipteki lidere karşı −3; başka yarışmada ve sezon başında 0.</summary>
        public static double TableTerm(World world, Club club, Club opponent, Context ctx)
        {
            if (club == null || opponent == null || ctx == null || ctx.Competition != CompetitionKind.SuperLig) return 0;
            var ranks = LeagueRanks(world);
            if (!ranks.TryGetValue(club.Id, out var mine) || !ranks.TryGetValue(opponent.Id, out var theirs) || mine.played < 5 || theirs.played < 5 || ranks.Count < 2) return 0;
            return (theirs.rank - mine.rank) * 3.0 / (ranks.Count - 1);
        }

        /// <summary>Lig sırası (puan, averaj, atılan gol, ad) ve oynanan maç — oynanmış lig maçlarından (`World.Fixture`), her çağrıda hesaplanır (16 kulüp, 240 maç: ucuz).</summary>
        public static Dictionary<int, (int rank, int played)> LeagueRanks(World world)
        {
            var rows = world.SuperLigClubs.ToDictionary(c => c.Id, c => (pts: 0, gd: 0, gf: 0, p: 0, name: c.Name));
            foreach (var m in world.Fixture.Matches)
            {
                if (!m.Played || !rows.ContainsKey(m.HomeClubId) || !rows.ContainsKey(m.AwayClubId)) continue;
                var h = rows[m.HomeClubId]; var a = rows[m.AwayClubId];
                int hp = m.HomeGoals > m.AwayGoals ? 3 : m.HomeGoals == m.AwayGoals ? 1 : 0, ap = m.AwayGoals > m.HomeGoals ? 3 : m.HomeGoals == m.AwayGoals ? 1 : 0;
                rows[m.HomeClubId] = (h.pts + hp, h.gd + m.HomeGoals - m.AwayGoals, h.gf + m.HomeGoals, h.p + 1, h.name);
                rows[m.AwayClubId] = (a.pts + ap, a.gd + m.AwayGoals - m.HomeGoals, a.gf + m.AwayGoals, a.p + 1, a.name);
            }
            var order = rows.OrderByDescending(kv => kv.Value.pts).ThenByDescending(kv => kv.Value.gd).ThenByDescending(kv => kv.Value.gf).ThenBy(kv => kv.Value.name, StringComparer.Ordinal).ToList();
            var res = new Dictionary<int, (int, int)>();
            for (int i = 0; i < order.Count; i++) res[order[i].Key] = (i + 1, order[i].Value.p);
            return res;
        }

        /// <summary>Maç bağlamı: ev / deplasman, yarışma, kupa turu, lig haftası, tarih. Rakibin taktiğine dair hiçbir bilgi taşımaz (bilgi kuralı — sınıf özeti).</summary>
        public sealed class Context
        {
            public bool Home = true; public CompetitionKind Competition = CompetitionKind.SuperLig; public DateTime Date; public int CupRound, Round;   // Round: lig haftası (günlük için)
        }

        // Yalnız tamamlanmış maçların özetleri kullanılır. Yeni seçilen taktik,
        // gizli roller ve rakibin bugünkü kadrosu gözlem değildir.
        private readonly struct Opposition
        {
            // Sol ve sağ bizim hücum yönümüze göre.
            public readonly double Left, Right, Between, Screen;

            public Opposition(double left, double right, double between, double screen)
            {
                Left = left; Right = right; Between = between; Screen = screen;
            }

            public static Opposition Observe(World world, Club rival, DateTime date)
            {
                if (rival == null) return default;
                int samples = 0, left = 0, right = 0, between = 0, screen = 0;
                foreach (var match in world.MatchesOf(rival.Id)
                    .Where(m => m.Played && m.Summary != null && m.Date.Date < date.Date &&
                        (date.Date - m.Date.Date).TotalDays <= 60)
                    .OrderByDescending(m => m.Date).ThenBy(m => m.Key, StringComparer.Ordinal).Take(5))
                {
                    int side = match.HomeClubId == rival.Id ? 0 : 1;
                    var report = match.Summary;
                    if (report.Teams[0].Reds + report.Teams[1].Reds > 0) continue;
                    int starters = 0;
                    bool pivot = false, highLeft = false, highRight = false, threat = false;
                    foreach (var player in report.Players)
                    {
                        if (!player.Started || player.Team != side || player.Minutes < 45) continue;
                        var slot = Lineup.Slot(player.Slot);
                        if (slot == null) continue;
                        starters++;
                        bool active = player.Shots > 0 || player.Assists > 0 || player.Goals > 0;
                        if (slot.Row == 3 && slot.Col > 0 && slot.Col < 4) pivot = true;
                        // Şut ve asist, bekin ileri çıktığına dair dolaylı işaretlerdir.
                        if (active && (player.Slot == "DL" || player.Slot == "WBL")) highLeft = true;
                        if (active && (player.Slot == "DR" || player.Slot == "WBR")) highRight = true;
                        if (active && slot.Row == 1 && slot.Col > 0 && slot.Col < 4) threat = true;
                    }
                    if (starters < 8) continue;
                    samples++;
                    if (highRight) left++;
                    if (highLeft) right++;
                    if (!pivot && report.Teams[1 - side].BigChances >= 2) between++;
                    if (threat) screen++;
                }
                // Tek bir maçla plan değiştirme. İki gözlem henüz tam güven vermez.
                double Confidence(int n) => n < 2 ? 0 : (double)n / Math.Max(4, samples);
                return new Opposition(Confidence(left), Confidence(right), Confidence(between), Confidence(screen));
            }

            // Gözlemden yön seçmek için o koridora gerçekten koşabilecek bir oyuncu gerekir.
            public void ChooseFocus(World world, Tactic plan)
            {
                if (Left + Right + Between == 0) return;
                bool Outlet(string high, string mid)
                {
                    var id = plan.Lineup.PlayerAt(high) ?? plan.Lineup.PlayerAt(mid);
                    var a = id.HasValue ? world.GetPlayer(id.Value)?.Attributes : null;
                    return a != null && a.Fm(Attr.Pace) + a.Fm(Attr.Acceleration) + a.Fm(Attr.OffTheBall) >= 33;
                }
                bool left = Left >= 0.5 && Outlet("WL", "ML");
                bool right = Right >= 0.5 && Outlet("WR", "MR");
                if (left || right)
                    plan.Set(Instruction.Focus, left && right ? -1 : left ? -2 : 2);
                else if (Between >= 0.5 && plan.Lineup.PlayerAt("AMC").HasValue && plan.Style != TacticStyle.WingPlay)
                    plan.Set(Instruction.Focus, 1);
            }

            // Sadece aday dizilişler arasındaki seçime katılır. Maç motoruna puan taşınmaz.
            public double Fit(World world, Lineup lineup)
            {
                if (Left + Right + Between + Screen == 0 || lineup.StarterCount < 11) return 0;
                double left = 0, right = 0, between = 0, screen = 0;
                foreach (var kv in lineup.Slots)
                {
                    var slot = Lineup.Slot(kv.Value);
                    if (slot == null || slot.IsGk) continue;
                    var player = world.GetPlayer(kv.Key);
                    if (player == null) continue;
                    double Quality(Attr a, Attr b, Attr c) =>
                        Math.Min(1, Math.Max(0, (player.Attributes.Fm(a) + player.Attributes.Fm(b) + player.Attributes.Fm(c) - 18) / 30.0));
                    if (slot.Col == 0 || slot.Col == 4)
                    {
                        double pace = Quality(Attr.Pace, Attr.Acceleration, Attr.OffTheBall);
                        double outlet = pace * (slot.Row == 1 ? 1 : slot.Row == 2 ? 0.60 : slot.Row == 3 ? 0.25 : 0);
                        if (slot.Col == 0) left = Math.Max(left, outlet);
                        else right = Math.Max(right, outlet);
                    }
                    else if (slot.Row == 1)
                        between = Math.Max(between, Quality(Attr.OffTheBall, Attr.Passing, Attr.Decisions));
                    else if (slot.Row == 3)
                        screen = Math.Max(screen, Quality(Attr.Positioning, Attr.Anticipation, Attr.Marking));
                }
                return Math.Min(6, 3 * (Left * left + Right * right) + 4 * (Between * between + Screen * screen));
            }
        }

        public static void Prepare(World world, Club club, Club opponent) => Prepare(world, club, opponent, null, null);
        /// <summary>target verilirse taktik oraya yazılır (otomatik oynatmada insan kulübü: kulübün kayıtlı yuvalarına dokunulmaz); yoksa kulübün 1. yuvasına, etkin yuva 1 olur. ctx yoksa ev sahibi lig maçı sayılır.</summary>
        public static void Prepare(World world, Club club, Club opponent, Tactic target, Context ctx)
        {
            Tactic t; if (target != null) t = target; else { t = club.Tactics[0]; club.ActiveTactic = 0; }
            ctx ??= new Context { Date = world.Calendar.Today };
            var profile = ProfileOf(world, club);

            // Rotasyon: yoğun fikstür (önceki maç 3 gün içinde) → kondisyonu 78'in altındakiler dinlenir; önemsiz maç (kupanın ilk iki turu ya da 10+ zayıf rakip) → 85'in altındakiler (ikinci 11'e şans);
            // kadro yetmezse (14'ten az oyuncu / 2'den az kaleci) eşik düşer. Cesur menajer biraz daha az dinlendirir, temkinli biraz daha çok.
            bool congested = world.MatchesOf(club.Id).Any(m => m.Played && m.Date.Date < ctx.Date.Date && m.Date.Date >= ctx.Date.Date.AddDays(-3) && (m.HomeClubId == club.Id || m.AwayClubId == club.Id));
            double rivalStrength = opponent?.Best11(world) ?? 0;
            bool lowKey = (ctx.Competition == CompetitionKind.FaCup && ctx.CupRound > 0 && ctx.CupRound <= 2) || (ctx.Competition == CompetitionKind.LeagueCup && ctx.CupRound > 0 && ctx.CupRound <= (int)LeagueCupStage.FourthRound) || (opponent != null && club.Best11(world) - rivalStrength >= 10);   // kupanın ilk turları: FA Cup 3.–4. tur, Carabao Cup 1.–4. tur
            int rest = lowKey ? 85 : congested ? 78 : 0; if (rest > 0) rest += profile == AiProfile.Cautious ? 3 : profile == AiProfile.Bold ? -3 : 0;

            // Menajer hatası: her maçta yeniden çekilen isabet %80–95 (seed + tarih + kulüp + rakip; deterministik — canlı ekran ve gün sonu tekrarı aynı) → her oyuncunun her yerdeki OVR'ına σ = (1 − isabet) × 20 (1–4 OVR) Gauss sapması:
            // kadro en iyi kadro değil, menajerin gördüğü en iyi kadro — benzer oyuncular arasında seçim maçtan maça değişir, kadro çeşitlenir
            var (noiseSeed, accuracy) = Judgement(world, club, opponent, ctx.Date);
            double sigma = (1 - accuracy) * 20;

            // Diziliş değerlendirmesinde kondisyon, maç yükü ve gözlenen rakip davranışı birlikte ele alınır.
            // Aynı kondisyonla sık oynayan oyuncu ile dinlenmiş alternatif arasında
            // menajer, maçın önemi ve yakın fikstüre göre tercih yapar.
            var selection = new HashSet<int>(club.PlayerIds);
            if (!club.IsHuman) selection.UnionWith(club.YouthPlayerIds);
            var loads = Fitness.RecentLoads(world, ctx.Date, selection);
            bool soon = world.MatchesOf(club.Id).Any(m => !m.Played && m.Date.Date > ctx.Date.Date && m.Date.Date <= ctx.Date.Date.AddDays(3));
            double caution = profile == AiProfile.Cautious ? 1.15 : profile == AiProfile.Bold ? 0.85 : 1;
            double rotation = (lowKey ? 7 : congested || soon ? 5 : 3) * caution;
            double RotationCost(Player p) => loads.TryGetValue(p.Id, out var load) ? rotation * load.Fatigue : 0;
            var observation = Opposition.Observe(world, opponent, ctx.Date);
            double best = double.MinValue; Lineup bestLineup = null;
            foreach (var (name, _) in Lineup.Formations)
            {
                var lu = Lineup.AutoPick(world, club, name, rest, noiseSeed, sigma, ctx.Competition, oppClubId: opponent?.Id ?? 0, rotationCost: RotationCost);   // insan kulübü otomatik oynatmada: yalnız o yarışmaya kayıtlı oyuncular
                double sum = 0;
                foreach (var kv in lu.Slots)
                {
                    if (!Lineup.IsPitchCode(kv.Value)) continue;
                    var p = world.GetPlayer(kv.Key); if (p == null) continue;
                    sum += PositionFit.BestAtSlot(p, kv.Value).ovr - RotationCost(p)
                        - Lineup.ConditionPenalty * Math.Max(0, Lineup.ConditionFull - p.Condition);
                }
                sum += accuracy * observation.Fit(world, lu);
                if (sum > best + 0.5) { best = sum; bestLineup = lu; }
            }
            t.Lineup = bestLineup ?? Lineup.AutoPick(world, club);
            t.Style = BaseStyle(world, club, t.Lineup);
            var selectedStyle = t.Style;

            // Best11 ile aynı OVR ölçeği. Rakibin gizli maç kadrosuna bakılmaz.
            double ownStrength = 0;
            foreach (var kv in t.Lineup.Slots)
                if (Lineup.IsPitchCode(kv.Value)) ownStrength += world.GetPlayer(kv.Key)?.Ovr ?? 0;
            double gap = opponent == null ? 0 : ownStrength / 11.0 - rivalStrength;
            // ≥ 14 Very Attacking · ≥ 5 Attacking · > −5 Balanced · > −12 Defensive · altı Very Defensive
            double tableTerm = TableTerm(world, club, opponent, ctx);
            double g = gap + (ctx.Home ? 1 : -1) + (profile == AiProfile.Bold ? 2 : profile == AiProfile.Cautious ? -2 : 0) + tableTerm;
            t.Mentality = g >= 14 ? Mentality.VeryAttacking : g >= 5 ? Mentality.Attacking : g > -5 ? Mentality.Balanced : g > -12 ? Mentality.Defensive : Mentality.VeryDefensive;
            // Bağlama göre stil: çok güçlü rakibe (g ≤ −10) otobüs; güçlü rakibe (g ≤ −7) kontra — kendi stili (Gegenpress, Control Possession, Wing Play) o maçta bırakılır
            if (g <= -10) { t.Style = TacticStyle.ParkTheBus; if (t.Mentality > Mentality.Defensive) t.Mentality = Mentality.Defensive; }
            else if (g <= -7 && t.Style != TacticStyle.CounterAttack && t.Style != TacticStyle.ParkTheBus) t.Style = TacticStyle.CounterAttack;

            // YZ ek emirlerini kendi kadrosu, maç bağlamı ve geçmiş gözlemlerinden seçer.
            t.Instr = SeasonInstructions(world, club, t.Style, t.Lineup);
            t.Set(Instruction.TimeWasting, Tactic.AutoTimeWasting(t.Mentality));
            double cg = GameConfig.Current.AiInstrContextGap;
            int shift = g >= cg ? 1 : g <= -cg ? -1 : 0;
            if (shift != 0) foreach (var ins in ContextSet) Bump(t, ins, shift);
            PreserveStyle(t.Style, t.Instr);
            observation.ChooseFocus(world, t);
            t.Familiarity = MatchFamiliarity(world, club).Of(t);
            if (!club.IsHuman || target != null && !club.Tactics.Contains(target))
                t.Roles = AssignRoles(world, club, t);
            // Günlük (yalnız lig maçı; ana günlük açıksa): aynı maç için ikinci hazırlık (canlı ekran + gün sonu tekrarı) yazılmaz
            if (ctx.Competition == CompetitionKind.SuperLig && Data.GameLog.IsOpen)
            {
                string key = $"{club.Id}|{opponent?.Id ?? -1}";
                lock (_logKeys)
                {
                    if (_logDate != ctx.Date.Date) { _logDate = ctx.Date.Date; _logKeys.Clear(); }
                    if (!_logKeys.Add(key)) return;
                }
                {
                    var w = StyleWeights(world, club, t.Lineup);
                    var ins = new List<string>();
                    for (int i = 0; i < Tactic.InstructionCount; i++) if (t.Instr[i] != 0) ins.Add($"{Tactic.InstructionLabel((Instruction)i)} {Tactic.LevelLabel((Instruction)i, t.Instr[i])}");
                    Data.GameLog.Ai($"[{ctx.Date:dd.MM.yyyy}] {(ctx.Round > 0 ? ctx.Round + ". hafta  " : "")}{club.Name}{(target != null ? " (oto)" : "")} ({(ctx.Home ? "ev" : "dep")}) v {opponent?.Name ?? "?"}: diziliş {t.Lineup?.FormationName ?? "?"}, stil {Tactic.StyleLabel(t.Style)}"
                        + (t.Style != selectedStyle ? $" (ilk 11 tercihi {Tactic.StyleLabel(selectedStyle)}; bağlam)" : "") + $" [GP {w[0] * 100:0} / CP {w[1] * 100:0} / WP {w[2] * 100:0} / CA {w[3] * 100:0}], mentalite {Tactic.MentalityLabel(t.Mentality)}"
                        + $" (g {g:+0.0;-0.0} = seçili kadro farkı {gap:+0.0;-0.0} {(ctx.Home ? "+ ev 1" : "− dep 1")} {(profile == AiProfile.Bold ? "+ cesur 2" : profile == AiProfile.Cautious ? "− temkinli 2" : "+ dengeli 0")} {(tableTerm >= 0 ? "+" : "−")} tablo {Math.Abs(tableTerm):0.0}), dinlenme {(rest > 0 ? rest.ToString() : "yok")}, talimatlar: {(ins.Count == 0 ? "yok" : string.Join(", ", ins))}");
                }
            }
        }
        // A manager first picks a shape and a team plan. Duties then depend on cover,
        // team style and what this particular XI can execute.
        internal static RolePlan AssignRoles(World world, Club club, Tactic t)
        {
            return RolesFor(t, id => world.GetPlayer(id), (id, job) => club.Familiarity.Practice(id, job));
        }

        // Maç içinde yalnız maçın dondurulmuş oyuncu ve çalışma bilgilerini kullan.
        internal static RolePlan RolesFor(Tactic t, Func<int, Player> playerAt, Func<int, int, int> practice)
        {
            var result = new RolePlan();
            var shape = t.Lineup;
            if (shape == null) return result;
            bool pivot = shape.OccupiedCodes.Any(s => s.StartsWith("DM", StringComparison.Ordinal));
            bool cautious = t.Mentality <= Mentality.Defensive, push = t.Mentality >= Mentality.Attacking;
            bool wide = t.Style == TacticStyle.WingPlay;
            bool possession = t.Style == TacticStyle.ControlPossession;
            bool press = t.Style == TacticStyle.Gegenpress;
            bool direct = t.Style == TacticStyle.CounterAttack || t.Style == TacticStyle.ParkTheBus;
            // Only one covering defender. Compare each centre-back with his alternative
            // job so the player who is needed most in the line can stay there.
            int recovery = -1;
            double advantage = double.MinValue;
            int cover = RolePlan.Encode(PlayerRole.Cover, RoleDuty.Defend);
            int line = RolePlan.Encode(PlayerRole.CentralDefender, RoleDuty.Defend);
            for (int i = 0; i < Lineup.Pitch.Length; i++)
            {
                if (!RolePlan.Accepts(i, cover)) continue;
                int? id = shape.PlayerAt(Lineup.Pitch[i].Code);
                if (!id.HasValue) continue;
                var player = playerAt(id.Value);
                if (player == null) continue;
                double gain = RolePlan.Fit(player, cover) - 0.6 * RolePlan.Fit(player, line);
                if (gain > advantage) { recovery = i; advantage = gain; }
            }
            // Ön liberosuz, asimetrik dizilişte de bir merkez oyuncusu geride kalsın.
            string guard = null;
            if (!pivot)
                foreach (var code in new[] { "MCL", "MC", "MCR" })
                    if (shape.PlayerAt(code).HasValue) { guard = code; break; }
            // BİR MERKEZ ORTA SAHA HÜCUMA KATILIR (karar, MatchMidAttack[6]): temkinli olmayan takımda, ön libero / geride kalan oyuncu dışındaki merkez orta sahalardan hücum görevine en uygun olanı
            // Attack görevi alır — maçta ceza sahasına girer (MatchSim.MidAttacker). Kapalıyken merkez orta sahaya hücum görevi verilmez.
            int runner = -1; double runnerFit = double.MinValue;
            var maCfg = GameConfig.Current.MatchMidAttack;
            if (maCfg[0] > 0 && maCfg[6] > 0 && !cautious)
                for (int i = 0; i < Lineup.Pitch.Length; i++)
                {
                    var rs = Lineup.Pitch[i];
                    if (rs.Row != 2 || rs.Col == 0 || rs.Col == 4 || rs.Code == guard) continue;
                    int? rid = shape.PlayerAt(rs.Code);
                    var rp = rid.HasValue ? playerAt(rid.Value) : null;
                    if (rp == null) continue;
                    double rf = RolePlan.Fit(rp, RolePlan.Encode(PlayerRole.CentralMidfielder, RoleDuty.Attack));
                    if (rf > runnerFit) { runner = i; runnerFit = rf; }
                }
            bool overlap = false, creator = false, stopper = false;
            for (int i = 0; i < Lineup.Pitch.Length; i++)
            {
                var slot = Lineup.Pitch[i];
                int? id = shape.PlayerAt(slot.Code);
                if (!id.HasValue) continue;
                var p = playerAt(id.Value);
                if (p == null) continue;
                bool side = slot.Col == 0 || slot.Col == 4;
                bool back = side && slot.Row >= 3;
                bool wideForward = side && !back;
                bool pair = slot.Row == 0 && slot.Col == 1 && shape.PlayerAt("STR").HasValue;
                bool screen = !side && (slot.Row == 3 || slot.Code == guard);
                RoleDuty duty = RoleDuty.Support;
                if (screen || slot.IsGk && !press || back && cautious) duty = RoleDuty.Defend;
                else if (slot.Row == 0 && !pair || wideForward && !cautious && (slot.Col == 0 || push)
                    || back && !overlap && (pivot || slot.Row == 3) && (wide || push)
                    || slot.Row == 1 && !side && push || i == runner) duty = RoleDuty.Attack;

                double best = double.MinValue;
                int choice = 0;
                foreach (int value in RolePlan.Choices(i))
                {
                    if (value == 0) continue;
                    var job = RolePlan.Role(value);
                    var task = RolePlan.Duty(value);
                    if (back && overlap && task == RoleDuty.Attack || stopper && job == PlayerRole.Stopper) continue;
                    if (job == PlayerRole.Cover && i != recovery) continue;
                    if (screen && task != RoleDuty.Defend) continue;
                    bool maker = job == PlayerRole.AdvancedPlaymaker || job == PlayerRole.DeepLyingPlaymaker ||
                        job == PlayerRole.WidePlaymaker;
                    double score = RolePlan.Fit(p, value) + (task == duty ? 2.1 : 0) + 0.006 * practice(p.Id, value);
                    if (maker && creator) score -= 2.1;
                    if (press && (job == PlayerRole.PressingForward || job == PlayerRole.BallWinningMidfielder ||
                        job == PlayerRole.SweeperKeeper || job == PlayerRole.BoxToBox)) score += 2.3;
                    if (possession && (maker || job == PlayerRole.BallPlayingDefender || job == PlayerRole.FalseNine ||
                        job == PlayerRole.InvertedFullBack)) score += 1.7;
                    if (wide && (job == PlayerRole.Winger || job == PlayerRole.WingBack || job == PlayerRole.TargetForward)) score += 2.1;
                    if (direct && (job == PlayerRole.AdvancedForward || job == PlayerRole.Anchor || job == PlayerRole.Cover ||
                        job == PlayerRole.Goalkeeper || job == PlayerRole.FullBack)) score += 1.8;
                    if (pair && task == RoleDuty.Support) score += 1.3;
                    if (score > best) { choice = value; best = score; }
                }
                result.Set(i, choice);
                overlap |= back && RolePlan.Duty(choice) == RoleDuty.Attack;
                stopper |= RolePlan.Role(choice) == PlayerRole.Stopper;
                var role = RolePlan.Role(choice);
                creator |= role == PlayerRole.AdvancedPlaymaker || role == PlayerRole.DeepLyingPlaymaker || role == PlayerRole.WidePlaymaker;
            }
            return result;
        }

        private static readonly HashSet<string> _logKeys = new HashSet<string>(); private static DateTime _logDate = DateTime.MinValue;   // günlük: aynı gün aynı maç için ikinci hazırlık yazılmaz

        private static void Bump(Tactic t, Instruction i, int d) => t.Set(i, t.Get(i) + d);

        /// <summary>Yapay zekâ menajerin bu maçtaki kadro isabeti (%80–95 arası düzgün dağılım) ve algı gürültüsünün tohumu: seed + maç günü + kulüp + rakipten, deterministik (her maç yeni değer).</summary>
        public static (int seed, double accuracy) Judgement(World world, Club club, Club opponent, DateTime date)
        {
            uint h = (uint)(world.Settings.Seed * 2654435761u) ^ (uint)((date.Ticks / TimeSpan.TicksPerDay) * 40503L) ^ (uint)(club.Id * 97 + (opponent?.Id ?? 0) * 7919 + 5);
            h ^= h >> 15; h *= 2246822519u; h ^= h >> 13; h *= 3266489917u; h ^= h >> 16;
            return ((int)h, AccuracyMin + (AccuracyMax - AccuracyMin) * (h % 10007) / 10006.0);
        }
        public const double AccuracyMin = 0.80, AccuracyMax = 0.95;

    }
}
