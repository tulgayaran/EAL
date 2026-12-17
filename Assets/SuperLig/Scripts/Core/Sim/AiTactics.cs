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
    /// Yapay zekâ kulüplerinin maç günü hazırlığı (tasarım §9.3): menajer karakteri, diziliş (hazır dizilişlerden kadroya en çok puan vereni), kadro (Quick Pick; yoğun fikstürde ve önemsiz maçta
    /// yorgunlar dinlenir), stil (kadro profilinden), mentalite (rakiple Best11 farkı + ev / deplasman + karakter), maç talimatları (stilin çekirdeği + kulübün kadrosuna ve sezon zarına göre seçtiği serbest talimatlar; bağlama göre bir kademe). BİLGİ KURALI (karar): yapay zekâ rakibin stilini, mentalitesini ve talimatlarını BİLMEZ — rakip insan da olsa yapay zekâ da olsa; herkes rakibinde ne görüyorsa onu bilir (kulüp sayfası yalnız son maçın dizilişini gösterir). Hazırlık kendi kadrosuna, kadro gücü farkına, ev / deplasmana ve tabloya bakar. Yapay zekâ taktiği her stile tam aşina DEĞİLDİR: aşinalık kulübün o stildeki değeridir (Club.AiStyleFam — kendi stili 80–100, öteki stiller 50–80 kurayla; her hafta bir stil gelişir).
    /// Deterministiktir (aynı kadro, aynı rakip, aynı gün → aynı taktik) ve tekrar çağrılınca aynı sonucu verir: aşinalık (100) stil, mentalite ve diziliş YAZILDIKTAN SONRA yazılır — aşinalık stile bağlı
    /// öğrenilmiş değerden türer (Tactic.Familiarity); önce yazılınca canlı ekran (ilk çağrı) ile gün sonu tekrarı (ikinci çağrı) farklı girdiyle oynuyordu. Maç içi yönetim motordadır (MatchSim.AiManage).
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

        // ---------- Maç talimatları: stilin çekirdeği + kulübün serbest talimatları ----------
        /// <summary>Stilin ÇEKİRDEK talimatları (karar: stili o stil yapan iki talimat — stil seçilince her kulüpte aynıdır; öbür talimatlar serbesttir, SeasonInstructions): [stil] → (talimat, kademe).</summary>
        private static readonly (Instruction ins, int lv)[][] Core =
        {
            new[] { (Instruction.Pressing, 1), (Instruction.CounterPress, 1) },          // Gegenpress
            new[] { (Instruction.Directness, -1), (Instruction.PassReception, -1) },      // Control Possession
            new[] { (Instruction.Width, 1), (Instruction.Focus, -1) },                    // Wing Play
            new[] { (Instruction.CounterAttack, 1), (Instruction.Directness, 1) },        // Counter Attack
            new[] { (Instruction.DefensiveLine, -2), (Instruction.Pressing, -2) },        // Park the Bus
        };
        /// <summary>Stilin ALIŞILMIŞ serbest kademeleri: çekirdek değildir — o stili oynayan kulüplerin çoğu seçer (GameConfig.AiInstrStyleLean kademe eğilim), kadrosu ya da zarı başka yöne çeken kulüp seçmez.</summary>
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

        /// <summary>Talimat o stilin çekirdeği mi.</summary>
        public static bool IsCore(TacticStyle style, Instruction ins) { foreach (var c in Core[(int)style]) if (c.ins == ins) return true; return false; }

        /// <summary>KULÜBÜN O STİLDEKİ MAÇ TALİMATLARI (karar: paket sabit değildir — stilin çekirdeği her kulüpte aynı, serbest talimatları kulüp kendi seçer; aynı stili oynayan iki kulüp farklı oynar).
        /// Çekirdek yazılır; kalan her talimat için puan = stilin alışılmış kademesi × AiInstrStyleLean + karakter payı (ProfileSet: cesur +AiInstrProfileLean, temkinli −) + kadro uyumu × AiInstrFit + sezon zarı ×
        /// AiInstrSpread; kademe = puanın en yakın tam sayısı (talimatın aralığına kırpılır) — kadroya uyan ayar en olası olandır, kesin değil. Sezon zarı seed + kulüp + sezon + talimattan: sezon boyunca sabit, her sezon
        /// yeniden (kadro değişirse uyum payı da değişir). Zaman geçirme maç öncesi seçilmez (yalnız maç içinde, öndeyken — MatchSim.AiManage). Rakibe bakmaz (bilgi kuralı). Kulüp verilmezse (araç, deneme)
        /// çekirdek + alışılmış kademeler döner. Deterministik: her uçta aynı.</summary>
        public static int[] SeasonInstructions(World world, Club club, TacticStyle style, Lineup lineup = null)
        {
            var r = new int[Tactic.InstructionCount]; var core = new bool[r.Length];
            foreach (var (ins, lv) in Core[(int)style]) { r[(int)ins] = lv; core[(int)ins] = true; }
            if (world == null || club == null) { foreach (var (ins, lv) in Customary[(int)style]) r[(int)ins] = lv; return r; }
            var c = GameConfig.Current; var z = SquadZ(world, club, lineup); var profile = ProfileOf(world, club);
            var lean = new double[r.Length];
            foreach (var (ins, lv) in Customary[(int)style]) lean[(int)ins] = lv * c.AiInstrStyleLean;
            double pl = profile == AiProfile.Bold ? c.AiInstrProfileLean : profile == AiProfile.Cautious ? -c.AiInstrProfileLean : 0;
            if (pl != 0) foreach (var ins in ProfileSet) lean[(int)ins] += pl;
            for (int i = 0; i < r.Length; i++)
            {
                if (core[i] || i == (int)Instruction.TimeWasting) continue;
                double fit = 0; var w = Fit[i]; for (int k = 0; k < w.Length && k < z.Length; k++) fit += w[k] * z[k];
                double x = lean[i] + c.AiInstrFit * fit + c.AiInstrSpread * InstrRoll(world, club, i);
                int rg = Tactic.Range((Instruction)i);
                int lv = i == (int)Instruction.Focus ? (x >= 0.5 ? -1 : x <= -0.5 ? 1 : 0)   // hücum odağı kategorik: kanat eğilimi yüksekse iki kanat, düşükse orta; tek kanat seçilmez
                    : (int)Math.Round(x, MidpointRounding.AwayFromZero);
                r[i] = Math.Max(-rg, Math.Min(rg, lv));
            }
            return r;
        }
        /// <summary>Beş stilin her biri için kulübün talimatları ([stil] → kademeler): maç girdisine yazılır (MatchTeamInput.StyleInstr) — maç içinde stil değişince taban buradan alınır, motor dünyaya bakmaz.</summary>
        public static int[][] SeasonInstructionsAll(World world, Club club)
        {
            int n = Core.Length; var all = new int[n][]; if (world == null || club == null) { for (int i = 0; i < n; i++) all[i] = SeasonInstructions(null, null, (TacticStyle)i); return all; }
            var usual = Lineup.AutoPick(world, club);
            for (int i = 0; i < n; i++) all[i] = SeasonInstructions(world, club, (TacticStyle)i, usual);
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

        // ---------- Stil başına aşinalık (Club.AiStyleFam) ----------
        /// <summary>Kulübün verilen stildeki taktik aşinalığı: kuruluysa stil değeri, değilse (önceki sürümün kaydı, kadrosu eksik kulüp) 100.</summary>
        public static double FamiliarityOf(Club club, TacticStyle style) => club != null && club.AiStyleFamSet ? Math.Max(0, Math.Min(100, club.AiStyleFam[(int)style])) : 100;
        /// <summary>Motor girdisi için stil başına aşinalık dizisi (kopya); kurulmamışsa null.</summary>
        public static double[] StyleFamiliarityOf(Club club) => club != null && club.AiStyleFamSet ? (double[])club.AiStyleFam.Clone() : null;

        /// <summary>KURULUM (dünya kurulurken; önceki sürümün kaydına konsol yamasıyla): yapay zekâ kulübünün stil aşinalıkları kurayla — kendi stili (BaseStyle) AiStyleFamMain bandından (80–100),
        /// öteki stiller AiStyleFamOther bandından (50–80). Kura dünya seed'i ve kulüp kimliğinden: aynı dünyada hep aynı değerler. Kadrosu 11'den az kulüp atlanır (kurulmamış kalır: 100).</summary>
        public static void InitStyleFamiliarity(World world, Club club)
        {
            if (club == null || club.IsHuman || club.PlayerIds.Count < 11) return;
            var c = GameConfig.Current; var rng = new Random(unchecked(world.Settings.Seed * 31 + club.Id * 7919 + 0x51F));
            int own = (int)BaseStyle(world, club);
            for (int i = 0; i < club.AiStyleFam.Length; i++)
            {
                var band = i == own ? c.AiStyleFamMain : c.AiStyleFamOther; double lo = band != null && band.Length > 0 ? band[0] : 50, hi = band != null && band.Length > 1 ? band[1] : lo;
                club.AiStyleFam[i] = Math.Round(lo + rng.NextDouble() * Math.Max(0, hi - lo), 1);
            }
            if (club.AiStyleFam[own] <= 0) club.AiStyleFam[own] = 1;   // bant 0'dan başlasa da "kurulmuş" sayılsın
        }
        /// <summary>Kurulmamış bütün yapay zekâ kulüplerini kurar; kurulan kulüp sayısını döner.</summary>
        public static int InitStyleFamiliarity(World world)
        {
            int n = 0;
            foreach (var club in world.Clubs) { if (club.IsHuman || club.AiStyleFamSet) continue; InitStyleFamiliarity(world, club); if (club.AiStyleFamSet) n++; }
            return n;
        }

        /// <summary>HAFTALIK ÇALIŞMA (pazartesi, gün ilerleyişinde): her yapay zekâ kulübü bir stil geliştirir — kendi stili (o günkü sezon stili: BaseStyle) 100'ün altındaysa %AiStyleFamTrainOwnPct ile onu,
        /// değilse öteki stillerden rastgele birini; seçilen stil + AiStyleFamWeeklyGain (kendi stili en çok 100, ötekiler en çok bandın üstü). Çalışılmayan öteki stiller − AiStyleFamWeeklyDecay (bandın altına inmez);
        /// kendi stili erimez (her hafta oynanıyor). Sezon stili değişen kulüp (yeni sezon, kadro değişimi) yeni stilini bulunduğu değerden yukarı çalışır, eski stili haftada bir erir.
        /// Çalışma LİG KULÜPLERİNDE işler (Premier League ve Championship); öteki kulüpler (kupa ve Avrupa rakipleri) kurulum değerlerinde kalır — yüzlerce kulübün sezon stilini her hafta
        /// yeniden hesaplamak pazartesi günü ilerleyişini yavaşlatır. Kura dünya seed'i, kulüp ve günden: her makinede aynı. Kurulmamış kulüp atlanır.</summary>
        public static void WeeklyStyleTraining(World world) => WeeklyStyleTraining(world, null);
        /// <summary>tacticalSessions: kulübün geçen haftaki Tactical seans sayısı (GameSession.AiTacticalSessions — antrenman programından, Sim.AiTraining). Kazanç seans sayısıyla orantılıdır:
        /// AiStyleFamWeeklyGain × seans / AiStyleFamGainSessions (2 seans = tam kazanç, 1 = yarısı, 3 = bir buçuk katı; seanssız hafta kazanç yok). null → tam kazanç.</summary>
        public static void WeeklyStyleTraining(World world, Func<Club, int> tacticalSessions)
        {
            var c = GameConfig.Current; double lo = c.AiStyleFamOther != null && c.AiStyleFamOther.Length > 0 ? c.AiStyleFamOther[0] : 50, hi = c.AiStyleFamOther != null && c.AiStyleFamOther.Length > 1 ? c.AiStyleFamOther[1] : 80;
            var league = new HashSet<int>(world.SuperLigClubIds); foreach (int id in world.ChampionshipClubIds) league.Add(id);
            foreach (var club in world.Clubs)
            {
                if (!league.Contains(club.Id) || club.IsHuman || !club.AiStyleFamSet || club.PlayerIds.Count < 11) continue;
                var rng = new Random(unchecked(world.Settings.Seed * 131 + club.Id * 7919 + world.Calendar.DayIndex * 104729));
                var f = club.AiStyleFam; int own = (int)BaseStyle(world, club), pick;
                if (f[own] < 100 && rng.NextDouble() * 100 < c.AiStyleFamTrainOwnPct) pick = own;
                else { pick = rng.Next(f.Length - 1); if (pick >= own) pick++; }
                double gain = c.AiStyleFamWeeklyGain * (tacticalSessions == null ? 1.0 : Math.Max(0, tacticalSessions(club)) / Math.Max(1.0, c.AiStyleFamGainSessions));   // kazanç geçen haftanın Tactical seans sayısıyla orantılı
                for (int i = 0; i < f.Length; i++)
                {
                    if (i == pick) f[i] = Math.Min(i == own ? 100 : Math.Max(hi, f[i]), f[i] + gain);   // öteki stil bandın üstünü aşmaz (zaten üstündeyse — eski kendi stili — olduğu yerde kalır)
                    else if (i != own) f[i] = f[i] <= lo ? f[i] : Math.Max(lo, f[i] - c.AiStyleFamWeeklyDecay);
                }
            }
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

        public static void Prepare(World world, Club club, Club opponent) => Prepare(world, club, opponent, null, null);
        /// <summary>target verilirse taktik oraya yazılır (otomatik oynatmada insan kulübü: kulübün kayıtlı yuvalarına dokunulmaz); yoksa kulübün 1. yuvasına, etkin yuva 1 olur. ctx yoksa ev sahibi lig maçı sayılır.</summary>
        public static void Prepare(World world, Club club, Club opponent, Tactic target, Context ctx)
        {
            Tactic t; if (target != null) t = target; else { t = club.Tactics[0]; club.ActiveTactic = 0; }
            ctx ??= new Context { Date = world.Calendar.Today };
            var profile = ProfileOf(world, club);
            double gap = opponent == null ? 0 : club.Best11(world) - opponent.Best11(world);

            // Rotasyon: yoğun fikstür (önceki maç 3 gün içinde) → kondisyonu 78'in altındakiler dinlenir; önemsiz maç (kupanın ilk iki turu ya da 10+ zayıf rakip) → 85'in altındakiler (ikinci 11'e şans);
            // kadro yetmezse (14'ten az oyuncu / 2'den az kaleci) eşik düşer. Cesur menajer biraz daha az dinlendirir, temkinli biraz daha çok.
            bool congested = world.MatchesOf(club.Id).Any(m => m.Played && m.Date.Date < ctx.Date.Date && m.Date.Date >= ctx.Date.Date.AddDays(-3) && (m.HomeClubId == club.Id || m.AwayClubId == club.Id));
            bool lowKey = (ctx.Competition == CompetitionKind.FaCup && ctx.CupRound > 0 && ctx.CupRound <= 2) || (ctx.Competition == CompetitionKind.LeagueCup && ctx.CupRound > 0 && ctx.CupRound <= (int)LeagueCupStage.FourthRound) || gap >= 10;   // kupanın ilk turları: FA Cup 3.–4. tur, Carabao Cup 1.–4. tur
            int rest = lowKey ? 85 : congested ? 78 : 0; if (rest > 0) rest += profile == AiProfile.Cautious ? 3 : profile == AiProfile.Bold ? -3 : 0;

            // Menajer hatası: her maçta yeniden çekilen isabet %80–95 (seed + tarih + kulüp + rakip; deterministik — canlı ekran ve gün sonu tekrarı aynı) → her oyuncunun her yerdeki OVR'ına σ = (1 − isabet) × 20 (1–4 OVR) Gauss sapması:
            // kadro en iyi kadro değil, menajerin gördüğü en iyi kadro — benzer oyuncular arasında seçim maçtan maça değişir, kadro çeşitlenir
            var (noiseSeed, accuracy) = Judgement(world, club, opponent, ctx.Date);
            double sigma = (1 - accuracy) * 20;

            // Diziliş: her hazır dizilişte Quick Pick (dinlenme eşiği ve algı sapmasıyla) ile ilk 11'in yerdeki GERÇEK OVR toplamı
            // Aynı kondisyonla sık oynayan oyuncu ile dinlenmiş alternatif arasında
            // menajer, maçın önemi ve yakın fikstüre göre tercih yapar.
            var loads = Fitness.RecentLoads(world, ctx.Date, new HashSet<int>(club.PlayerIds));
            bool soon = world.MatchesOf(club.Id).Any(m => !m.Played && m.Date.Date > ctx.Date.Date && m.Date.Date <= ctx.Date.Date.AddDays(3));
            double caution = profile == AiProfile.Cautious ? 1.15 : profile == AiProfile.Bold ? 0.85 : 1;
            double rotation = (lowKey ? 7 : congested || soon ? 5 : 3) * caution;
            double RotationCost(Player p) => loads.TryGetValue(p.Id, out var load) ? rotation * load.Fatigue : 0;
            string bestName = Lineup.DefaultFormation; double best = double.MinValue; Lineup bestLineup = null;
            foreach (var (name, _) in Lineup.Formations)
            {
                var lu = Lineup.AutoPick(world, club, name, rest, noiseSeed, sigma, ctx.Competition, oppClubId: opponent?.Id ?? 0, rotationCost: RotationCost);   // insan kulübü otomatik oynatmada: yalnız o yarışmaya kayıtlı oyuncular
                double sum = 0;
                foreach (var kv in lu.Slots)
                {
                    if (!Lineup.IsPitchCode(kv.Value)) continue;
                    var p = world.GetPlayer(kv.Key); if (p == null) continue;
                    sum += PositionFit.BestAtSlot(p, kv.Value).ovr - RotationCost(p);
                }
                if (sum > best + 0.5) { best = sum; bestName = name; bestLineup = lu; }
            }
            t.Lineup = bestLineup ?? Lineup.AutoPick(world, club);
            var usual = Lineup.AutoPick(world, club);   // olağan ilk 11 (Quick Pick): sezon stili ve serbest talimatların kadro uyumu buradan
            t.Style = BaseStyle(world, club, usual);   // sezon stili: kulübün olağan ilk 11'inden (Quick Pick; o maçın rotasyonlu / sapmalı kadrosundan değil — yoksa stil haftadan haftaya kayıyordu)
            var seasonStyle = t.Style;

            // Mentalite: Best11 farkı + ev (+1) / deplasman (−1) + karakter (cesur +2, temkinli −2) + puan tablosu payı (lig maçında, 5. haftadan sonra: sıra farkı × 3 / (kulüp − 1) — dipteki takım liderin evine giderken −3):
            // ≥ 14 Very Attacking · ≥ 5 Attacking · > −5 Balanced · > −12 Defensive · altı Very Defensive
            double tableTerm = TableTerm(world, club, opponent, ctx);
            double g = gap + (ctx.Home ? 1 : -1) + (profile == AiProfile.Bold ? 2 : profile == AiProfile.Cautious ? -2 : 0) + tableTerm;
            t.Mentality = g >= 14 ? Mentality.VeryAttacking : g >= 5 ? Mentality.Attacking : g > -5 ? Mentality.Balanced : g > -12 ? Mentality.Defensive : Mentality.VeryDefensive;
            // Bağlama göre stil: çok güçlü rakibe (g ≤ −10) otobüs; güçlü rakibe (g ≤ −7) kontra — kendi stili (Gegenpress, Control Possession, Wing Play) o maçta bırakılır
            if (g <= -10) { t.Style = TacticStyle.ParkTheBus; if (t.Mentality > Mentality.Defensive) t.Mentality = Mentality.Defensive; }
            else if (g <= -7 && t.Style != TacticStyle.CounterAttack && t.Style != TacticStyle.ParkTheBus) t.Style = TacticStyle.CounterAttack;

            // Maç talimatları: stilin çekirdeği + kulübün serbest talimatları (SeasonInstructions: kadro uyumu + sezon zarı + karakter payı). BAĞLAM: g ≥ +AiInstrContextGap ise pres, savunma hattı ve tempo
            // (çekirdek olmayanları) bir kademe yukarı, g ≤ −AiInstrContextGap ise bir kademe aşağı — zayıf rakibe / evde daha cesur, güçlü rakibe / deplasmanda daha temkinli. Rakibin stiline göre düzeltme
            // YOKTUR: yapay zekâ rakibin stilini bilmez (bilgi kuralı)
            var si = SeasonInstructions(world, club, t.Style, usual);
            for (int i = 0; i < t.Instr.Length && i < si.Length; i++) t.Instr[i] = si[i];
            double cg = GameConfig.Current.AiInstrContextGap; int shift = g >= cg ? 1 : g <= -cg ? -1 : 0;
            if (shift != 0) foreach (var ins in ContextSet) if (!IsCore(t.Style, ins)) Bump(t, ins, shift);
            t.Familiarity = FamiliarityOf(club, t.Style);
            if (!club.IsHuman || target != null && !club.Tactics.Contains(target))
                t.Roles = AssignRoles(world, club, t);   // en sonda: kulübün o stildeki aşinalığı (Club.AiStyleFam; kurulmamışsa 100) — alışılan = bugünkü, çağrı sayısından bağımsız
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
                    var w = StyleWeights(world, club);
                    var ins = new List<string>();
                    for (int i = 0; i < Tactic.InstructionCount; i++) if (t.Instr[i] != 0) ins.Add($"{Tactic.InstructionLabel((Instruction)i)} {Tactic.LevelLabel((Instruction)i, t.Instr[i])}");
                    Data.GameLog.Ai($"[{ctx.Date:dd.MM.yyyy}] {(ctx.Round > 0 ? ctx.Round + ". hafta  " : "")}{club.Name}{(target != null ? " (oto)" : "")} ({(ctx.Home ? "ev" : "dep")}) v {opponent?.Name ?? "?"}: diziliş {t.Lineup?.FormationName ?? "?"}, stil {Tactic.StyleLabel(t.Style)}"
                        + (t.Style != seasonStyle ? $" (sezon stili {Tactic.StyleLabel(seasonStyle)}; bağlam)" : "") + $" [GP {w[0] * 100:0} / CP {w[1] * 100:0} / WP {w[2] * 100:0} / CA {w[3] * 100:0}], mentalite {Tactic.MentalityLabel(t.Mentality)}"
                        + $" (g {g:+0.0;-0.0} = Best11 {gap:+0.0;-0.0} {(ctx.Home ? "+ ev 1" : "− dep 1")} {(profile == AiProfile.Bold ? "+ cesur 2" : profile == AiProfile.Cautious ? "− temkinli 2" : "+ dengeli 0")} {(tableTerm >= 0 ? "+" : "−")} tablo {Math.Abs(tableTerm):0.0}), dinlenme {(rest > 0 ? rest.ToString() : "yok")}, talimatlar: {(ins.Count == 0 ? "yok" : string.Join(", ", ins))}");
                }
            }
        }
        // A manager first picks a shape and a team plan. Duties then depend on cover,
        // team style and what this particular XI can execute.
        internal static RolePlan AssignRoles(World world, Club club, Tactic t)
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
                var player = world.GetPlayer(id.Value);
                if (player == null) continue;
                double gain = RolePlan.Fit(player, cover) - 0.6 * RolePlan.Fit(player, line);
                if (gain > advantage) { recovery = i; advantage = gain; }
            }
            bool overlap = false, creator = false, stopper = false;
            for (int i = 0; i < Lineup.Pitch.Length; i++)
            {
                var slot = Lineup.Pitch[i];
                int? id = shape.PlayerAt(slot.Code);
                if (!id.HasValue) continue;
                var p = world.GetPlayer(id.Value);
                if (p == null) continue;
                bool side = slot.Col == 0 || slot.Col == 4;
                bool back = side && slot.Row >= 3;
                bool wideForward = side && !back;
                bool pair = slot.Row == 0 && slot.Col == 1 && shape.PlayerAt("STR").HasValue;
                bool screen = !side && (slot.Row == 3 || (!pivot && slot.Row == 2 && slot.Col == 1));
                RoleDuty duty = RoleDuty.Support;
                if (screen || slot.IsGk && !press || back && cautious) duty = RoleDuty.Defend;
                else if (slot.Row == 0 && !pair || wideForward && !cautious && (slot.Col == 0 || push)
                    || back && !overlap && (pivot || slot.Row == 3) && (wide || push)
                    || slot.Row == 1 && !side && push) duty = RoleDuty.Attack;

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
                    double score = RolePlan.Fit(p, value) + (task == duty ? 2.1 : 0) + 0.006 * club.Familiarity.Practice(p.Id, value);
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
