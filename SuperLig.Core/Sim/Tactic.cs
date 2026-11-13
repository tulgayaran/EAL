using System;
using System.Collections.Generic;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>Taktik stili (FM'deki ön ayarlar gibi): takımın oyun planı. Maç motoru gelince etkileri buradan; şimdilik seçim + aşinalık.</summary>
    public enum TacticStyle { Gegenpress, ControlPossession, WingPlay, CounterAttack, ParkTheBus }

    /// <summary>Mentalite: ne kadar risk, ne kadar ileri.</summary>
    public enum Mentality { VeryDefensive, Defensive, Balanced, Attacking, VeryAttacking }

    /// <summary>Maç talimatları (FM'deki takım talimatları gibi). Topa sahipken: genişlik, tempo, zaman geçirme, çalım, pas uzunluğu, geçiş, sabır (son üçlük), hücum odağı, pas alımı (ayağa / boşluğa);
    /// top rakipteyken: müdahale sertliği, savunma hattı, pres, markaj, karşı pres.
    /// Beş ya da üç kademe (−2 … +2 / −1 … +1; 0 = stilin varsayılanı). Stil ve mentaliteden türeyen düğmeleri kaydırır ya da kendi düğmesini kurar (MatchRatings.DialsOf). Sıra kayıt ve ağ paketinin sırasıdır: yeni talimat sona eklenir.</summary>
    public enum Instruction { Width, Tempo, TimeWasting, Dribbling, Directness, Tackling, DefensiveLine, Pressing, CounterAttack, Patience, Focus, Marking, CounterPress, PassReception, LongShots }   // rakip kaleciye baskı (eski 13.) kaldırıldı: eski kayıt ve paket açılırken düşer;   // LongShots (16., Shots from distance) sona eklendi: eski 15 kademelik kayıt ve paket açılırken 16. Balanced (0);   // PassReception (15.) sona eklendi: eski kayıt ve komut paketi 14 kademeyle açılır, 15. Balanced (0) olur; kaldırılanlar eski kayıt ve komut kaydı yüklenirken düşer (SaveGame): kaleci dağıtımı (eski 12.), orta türü (eski 11.), korner (eski 13.), orta sıklığı (eski 10.); Patience eski Shooting'in yeridir (işareti ters: Work ball into box +1)

    /// <summary>
    /// Bir taktik: stil + mentalite + diziliş/kadro (Lineup) + aşinalık. Kulübün 3 taktik yuvası vardır (FM gibi); biri etkindir, maçta o oynanır.
    /// Aşinalık 0–100, ÖĞRENİLENDEN türetilir: yuva her stil için (StyleFam) ve her mentalite için (MentFam) ayrı bir öğrenilmiş değer ve takımın alıştığı dizilişi (TrainedFormation) tutar;
    /// görünen aşinalık = 0,7 × seçili stilin değeri + 0,3 × seçili mentalitenin değeri − (diziliş alışılandan farklıysa 15). Stil, mentalite ya da diziliş DEĞİŞTİRMEK öğrenileni silmez:
    /// aynı gün geri dönülürse eski değer olduğu gibi döner. Yeni oyunda bütün değerler (3 yuva × 5 stil + 5 mentalite) ayrı ayrı 30–35 arası rastgele başlar ve bu başlangıç değeri o değerin
    /// TABANIDIR: erime ve diziliş cezası hiçbir değeri tabanının altına indiremez (hiçbir stil ya da mentalite sıfıra inmez). Gün biterken (DayTick) alışılmamış dizilişin cezası öğrenilene işlenir
    /// (stil ve mentalite değerinden 15, tabana kadar), diziliş alışılan olur, sonra günlük değişim: çalışılan / oynanan stil ve mentalite artar, diğerleri −0,25 erir.
    /// </summary>
    public sealed class Tactic
    {
        public TacticStyle Style { get; set; } = TacticStyle.ControlPossession;
        public Mentality Mentality { get; set; } = Mentality.Balanced;
        /// <summary>Stil başına öğrenilmiş aşinalık (0–100; dizin = TacticStyle sayısı).</summary>
        public double[] StyleFam { get; } = new double[5];
        /// <summary>Mentalite başına öğrenilmiş aşinalık (0–100; dizin = Mentality sayısı).</summary>
        public double[] MentFam { get; } = new double[5];
        /// <summary>Tabanlar: yeni oyunda çekilen başlangıç değerleri (30–35) — erime ve diziliş cezası değeri bunun altına indiremez.</summary>
        public double[] StyleFloor { get; } = new double[5];
        public double[] MentFloor { get; } = new double[5];
        /// <summary>Takımın alıştığı diziliş (null = henüz alışılan diziliş yok, ceza yok). Gün biterken o günkü değer olur.</summary>
        public string TrainedFormation { get; set; }
        /// <summary>Görünen aşinalıkta stilin ve mentalitenin payı.</summary>
        public const double StyleWeight = 0.7, MentalityWeight = 0.3;
        /// <summary>Öğrenilen: 0,7 × seçili stil + 0,3 × seçili mentalite.</summary>
        public double Learned => StyleWeight * StyleFam[(int)Style] + MentalityWeight * MentFam[(int)Mentality];
        /// <summary>Görünen aşinalık 0–100: öğrenilen − diziliş cezası. Yazmak = takım bugünkü stil, mentalite ve dizilişi bu düzeyde biliyor (stil ve mentalite değeri bu olur, alışılan diziliş = bugünkü).</summary>
        public double Familiarity
        {
            get => Math.Max(0, Math.Min(100, Learned - (TrainedFormation != null && Lineup != null && Lineup.FormationName != TrainedFormation ? FormationChangePenalty : 0)));
            set { double v = Math.Max(0, Math.Min(100, value)); StyleFam[(int)Style] = v; MentFam[(int)Mentality] = v; TrainedFormation = Lineup?.FormationName; }
        }
        /// <summary>Stil s olsaydı görünen aşinalık (mentalite ve diziliş bugünkü): maç içinde stil değişince takım GEÇTİĞİ STİLİN öğrenilmiş değeriyle oynar — stil değişiminde yarılanma yoktur
        /// (MatchTeamInput.StyleFamiliarity; MatchSim.ApplyTactic).</summary>
        public double FamiliarityIn(TacticStyle s)
            => Math.Max(0, Math.Min(100, StyleWeight * StyleFam[(int)s] + MentalityWeight * MentFam[(int)Mentality] - (TrainedFormation != null && Lineup != null && Lineup.FormationName != TrainedFormation ? FormationChangePenalty : 0)));
        public Lineup Lineup { get; set; }
        /// <summary>Maç talimatları: Instruction sırasıyla kademeler (−2 … +2 ya da −1 … +1). Aşinalığı etkilemez; maç içinde değişince 3–5 dakikada yerleşir.</summary>
        public int[] Instr { get; set; } = new int[InstructionCount];
        public const int InstructionCount = 15;   // 15: rakip kaleciye baskı kaldırıldı (eski 16 kademelik kayıt ve paketten 13. düşer); 16: uzaktan şut (Shots from distance) sona eklendi (eski 15 kademelik kayıt ve paket açılırken 16. = 0); 15: pas alımı (Pass reception) sona eklendi (eski 14 kademelik kayıt ve paket açılırken 15. = 0); 14: orta sıklığı kaldırıldı (15 kademeden 10. düşer — SaveGame); 15: orta türü ve korner kaldırıldı (17 kademeden 11. ve 13. düşer); 17: kaleci dağıtımı kaldırıldı (18 kademeden 12. düşer); 18: ofsayt tuzağı kaldırıldı (19 kademeden 15. düşer)
        public int Get(Instruction i) => Instr[(int)i];
        public void Set(Instruction i, int level) { int r = Range(i); Instr[(int)i] = Math.Max(-r, Math.Min(r, level)); }
        /// <summary>Kademe yarıçapı: beş kademeli talimatta 2, üç kademeli (geçiş, zaman geçirme, sabır, pas alımı, uzaktan şut, karşı pres, çalım, müdahale) 1.</summary>
        public static int Range(Instruction i) => i == Instruction.CounterAttack || i == Instruction.TimeWasting || i == Instruction.Patience || i == Instruction.PassReception || i == Instruction.LongShots || i == Instruction.CounterPress || i == Instruction.Dribbling || i == Instruction.Tackling ? 1 : 2;
        /// <summary>Kademeyi talimatın yarıçapına kırpar (eski kayıt / komut kaydında beş kademeliyken ±2 yazılmış şut ve orta kademeleri ±1 olur).</summary>
        public static int Clamp(Instruction i, int level) { int r = Range(i); return Math.Max(-r, Math.Min(r, level)); }
        /// <summary>Bütün kademeleri tek sayıya sıkıştırır (5 tabanı, InstructionCount basamak; komut kaydı ve ağ için): 0 … 5¹⁵ (long).</summary>
        public long PackInstructions() { long v = 0; for (int i = InstructionCount - 1; i >= 0; i--) v = v * 5 + (Instr[i] + 2); return v; }
        public static int[] UnpackInstructions(long packed) { var a = new int[InstructionCount]; for (int i = 0; i < InstructionCount; i++) { a[i] = Clamp((Instruction)i, (int)(packed % 5) - 2); packed /= 5; } return a; }
        public int[] InstrCopy() => (int[])Instr.Clone();
        /// <summary>Mentalitenin zaman geçirme talimatı (karar): Balanced ve üstü Never (−1), Defensive Standard (0), Very Defensive More often (+1). Menajer takımında mentalite değişince talimat buna kendiliğinden
        /// ayarlanır (GameSession.TacticMove; yuva kurulunca da) — kilit yok: menajer sonra elle değiştirebilir, seçtiği değer maça öyle gider. Eski kayıtta Standard kalmış talimat yüklenince buna çekilir (kayıt v81).</summary>
        public static int AutoTimeWasting(Mentality m) => m >= Mentality.Balanced ? -1 : m == Mentality.Defensive ? 0 : 1;
        /// <summary>Ekran sırası: topa sahipken (genişlik … hücum odağı), sonra top rakipteyken (pres … markaj).</summary>
        public static readonly Instruction[] Instructions =
        {
            Instruction.Width, Instruction.Tempo, Instruction.Directness, Instruction.Dribbling, Instruction.TimeWasting, Instruction.CounterAttack, Instruction.Patience, Instruction.LongShots, Instruction.PassReception, Instruction.Focus,
            Instruction.Pressing, Instruction.CounterPress, Instruction.DefensiveLine, Instruction.Tackling, Instruction.Marking,
        };
        public static bool InPossession(Instruction i) => !(i == Instruction.Tackling || i == Instruction.DefensiveLine || i == Instruction.Pressing || i == Instruction.Marking || i == Instruction.CounterPress);
        public static string InstructionLabel(Instruction i) => i switch
        {
            Instruction.Width => "Attacking width", Instruction.Tempo => "Tempo", Instruction.TimeWasting => "Time wasting", Instruction.Dribbling => "Dribbling", Instruction.Directness => "Passing directness",
            Instruction.CounterAttack => "Attacking transition", Instruction.Patience => "Patience", Instruction.PassReception => "Pass reception", Instruction.LongShots => "Shots from distance",
            Instruction.Focus => "Attacking focus",
            Instruction.Tackling => "Tackling", Instruction.DefensiveLine => "Defensive line", Instruction.Pressing => "Pressing", Instruction.Marking => "Marking",
            _ => "Defensive transition"
        };
        /// <summary>Kademe adı (−2 … +2 ya da −1 … +1).</summary>
        public static string LevelLabel(Instruction i, int level)
        {
            int r = Range(i); int k = Math.Max(-r, Math.Min(r, level)) + r;
            string[] a = i switch
            {
                Instruction.Width => new[] { "Very narrow", "Narrow", "Normal", "Wide", "Very wide" },
                Instruction.Tempo => new[] { "Much lower", "Lower", "Standard", "Higher", "Much higher" },
                Instruction.TimeWasting => new[] { "Never", "Standard", "More often" },   // Never: hiç zaman geçirmez (eski "Less often")
                Instruction.Dribbling => new[] { "Discourage", "Balanced", "Encourage" },
                Instruction.Directness => new[] { "Much shorter", "Shorter", "Standard", "More direct", "Much more direct" },
                Instruction.CounterAttack => new[] { "Hold shape", "Standard", "Counter-attack" },
                Instruction.Patience => new[] { "Hit early crosses", "Standard", "Work ball into box" },
                Instruction.PassReception => new[] { "Pass to feet", "Balanced", "Pass into space" },
                Instruction.LongShots => new[] { "Discourage", "Balanced", "Encourage" },
                Instruction.Focus => new[] { "Left wing", "Both wings", "Mixed", "Through the middle", "Right wing" },
                Instruction.Tackling => new[] { "Stay on feet", "Standard", "Get stuck in" },
                Instruction.DefensiveLine => new[] { "Much lower", "Lower", "Standard", "Higher", "Much higher" },
                Instruction.Marking => new[] { "Zonal", "Looser", "Normal", "Tighter", "Man-to-man" },
                Instruction.CounterPress => new[] { "Regroup", "Standard", "Counter-press" },
                _ => new[] { "Much less", "Less", "Normal", "More", "Much more" },
            };
            return a[k];
        }

        public string StyleName => StyleLabel(Style);
        public string MentalityName => MentalityLabel(Mentality);
        public string FamiliarityLabel => Familiarity >= 90 ? "Fluid" : Familiarity >= 70 ? "Accomplished" : Familiarity >= 45 ? "Competent" : Familiarity >= 20 ? "Awkward" : "Unfamiliar";

        // Aşinalık dinamiği: çalışılan taktiğin seçili stili ve mentalitesi her Tactical antrenman seansında +1,5 (iki seans → +3/gün; hafta içi şablonu 3 seans → haftada +3,5 ≈ bir sezonda tam,
        // her gün iki taktik seansı → haftada +14,5 ≈ 7 haftada tam); taktik seansı olmayan gün etkin taktik −0,25 (maç günü oynanan +0,5), etkin olmayan taktikler, seçili olmayan stiller ve
        // mentaliteler her gün −0,25 — hepsi tabanlarına kadar; diziliş farklı −15 (görünen aşinalıktan; gün biterken öğrenilene işlenir). Maç içi stil değişiminde ceza yoktur: takım geçtiği stilin kendi değeriyle oynar (FamiliarityIn).
        public const double SessionGain = 1.5, DecayPerDay = 0.25, FormationChangePenalty = 15, StartMin = 30, StartMax = 35;

        /// <summary>Günlük değişim: çalışılan taktik (antrenmanda seçilen yuva) ve o gün k taktik seansı → +1,5k; yoksa −0,25.</summary>
        public static double DailyChange(bool trained, double tacticalSessions) => DailyChange(trained, tacticalSessions, 1.0);
        /// <summary>Günlük değişim: çalışılan yuvada seans kazancı × antrenör çarpanı (TeamTraining.CoachFactor; yalnız kazanç — erime ve maç kazancı çarpılmaz), değilse −DecayPerDay.</summary>
        public static double DailyChange(bool trained, double tacticalSessions, double coach) => trained && tacticalSessions > 0 ? SessionGain * tacticalSessions * coach : -DecayPerDay;   // birim: Tactical 1, Match Practice 1/3
        /// <summary>Maç gününde oynanan (etkin) taktik: +0,5 (oynamak da öğretir; çalışılmayan etkin taktik maç günü erimez).</summary>
        public const double MatchGain = 0.5;
        /// <summary>Yeni oyun (insan kulübü, her yuva): 5 stilin ve 5 mentalitenin her biri ayrı ayrı 30–35 arası rastgele; bu değerler aynı zamanda tabanlardır. Alışılan diziliş = bugünkü.</summary>
        public void InitFamiliarity(Random rnd)
        {
            for (int i = 0; i < StyleFam.Length; i++) StyleFam[i] = StyleFloor[i] = StartMin + rnd.NextDouble() * (StartMax - StartMin);
            for (int i = 0; i < MentFam.Length; i++) MentFam[i] = MentFloor[i] = StartMin + rnd.NextDouble() * (StartMax - StartMin);
            TrainedFormation = Lineup?.FormationName;
        }

        /// <summary>Değeri d kadar değiştirir: 0–100 içinde, düşüşte tabanın altına inmez (zaten altındaysa olduğu yerde kalır).</summary>
        private static double Step(double v, double d, double floor) => d >= 0 ? Math.Min(100, v + d) : v <= floor ? v : Math.Max(floor, v + d);

        /// <summary>Görünen aşinalığın projeksiyonu (ekranlar): toplam değişim d (günlük DailyChange / MatchGain toplamı) bugünkü değere uygulanır — alışılmamış diziliş cezası önce işlenir (DayTick'teki gibi, tabana kadar),
        /// seçili stil ve mentalite tabanlarının altına inmez, 100'ü aşmaz. Günlük adımların toplamı tek seferde uygulanır (hep aynı yönlü değişimde gün gün hesapla aynı).</summary>
        public double ProjectFamiliarity(double d)
        {
            int s = (int)Style, m = (int)Mentality;
            double pen = TrainedFormation != null && Lineup != null && Lineup.FormationName != TrainedFormation ? FormationChangePenalty : 0;
            double st = Step(Step(StyleFam[s], -pen, StyleFloor[s]), d, StyleFloor[s]), mt = Step(Step(MentFam[m], -pen, MentFloor[m]), d, MentFloor[m]);
            return Math.Max(0, Math.Min(100, StyleWeight * st + MentalityWeight * mt));
        }

        public void DayTick(bool trained, double tacticalSessions) => DayTick(trained, tacticalSessions, false, 1.0);
        public void DayTick(bool trained, double tacticalSessions, bool playedMatch) => DayTick(trained, tacticalSessions, playedMatch, 1.0);
        /// <param name="coach">Antrenör çarpanı (TeamTraining.CoachFactor): seans kazancını çarpar.</param>
        public void DayTick(bool trained, double tacticalSessions, bool playedMatch, double coach)
        {
            int s = (int)Style, m = (int)Mentality;
            // Alışma: alışılmamış dizilişle biten günün cezası öğrenilene işlenir (stil ve mentalite değerinden 15, tabana kadar), diziliş artık alışılan
            if (TrainedFormation != null && Lineup != null && Lineup.FormationName != TrainedFormation)
            {
                StyleFam[s] = Step(StyleFam[s], -FormationChangePenalty, StyleFloor[s]); MentFam[m] = Step(MentFam[m], -FormationChangePenalty, MentFloor[m]);
            }
            if (Lineup != null) TrainedFormation = Lineup.FormationName;
            double d = playedMatch && tacticalSessions == 0 ? MatchGain : DailyChange(trained, tacticalSessions, coach);
            StyleFam[s] = Step(StyleFam[s], d, StyleFloor[s]); MentFam[m] = Step(MentFam[m], d, MentFloor[m]);
            for (int i = 0; i < StyleFam.Length; i++) if (i != s) StyleFam[i] = Step(StyleFam[i], -DecayPerDay, StyleFloor[i]);   // seçili olmayan stiller erir (tabana kadar)
            for (int i = 0; i < MentFam.Length; i++) if (i != m) MentFam[i] = Step(MentFam[i], -DecayPerDay, MentFloor[i]);   // seçili olmayan mentaliteler de
        }

        /// <summary>Eski kayıt (mentalite aşinalığı yoktu): tabanlar 30–35 rastgele, stiller en az tabanları; mentaliteler tabanları, alışılan mentalite = seçili stilin değeri (görünen aşinalık değişmez).</summary>
        public void MigrateFamiliarity(Random rnd, Mentality trainedMentality)
        {
            double cur = StyleFam[(int)Style];
            for (int i = 0; i < StyleFam.Length; i++) { StyleFloor[i] = StartMin + rnd.NextDouble() * (StartMax - StartMin); StyleFam[i] = Math.Max(StyleFam[i], StyleFloor[i]); }
            for (int i = 0; i < MentFam.Length; i++) MentFam[i] = MentFloor[i] = StartMin + rnd.NextDouble() * (StartMax - StartMin);
            MentFam[(int)trainedMentality] = Math.Max(MentFloor[(int)trainedMentality], Math.Max(cur, StyleFam[(int)Style]));
        }

        public static readonly TacticStyle[] Styles = { TacticStyle.Gegenpress, TacticStyle.ControlPossession, TacticStyle.WingPlay, TacticStyle.CounterAttack, TacticStyle.ParkTheBus };
        public static readonly Mentality[] Mentalities = { Mentality.VeryDefensive, Mentality.Defensive, Mentality.Balanced, Mentality.Attacking, Mentality.VeryAttacking };

        public static string StyleLabel(TacticStyle s) => s switch
        {
            TacticStyle.Gegenpress => "Gegenpress", TacticStyle.ControlPossession => "Control Possession", TacticStyle.WingPlay => "Wing Play",
            TacticStyle.CounterAttack => "Counter Attack", _ => "Park the Bus"
        };
        public static string MentalityLabel(Mentality m) => m switch
        {
            Mentality.VeryDefensive => "Very Defensive", Mentality.Defensive => "Defensive", Mentality.Balanced => "Balanced", Mentality.Attacking => "Attacking", _ => "Very Attacking"
        };
        public static bool TryParseStyle(string label, out TacticStyle s)
        {
            foreach (var x in Styles) if (string.Equals(StyleLabel(x), label, StringComparison.OrdinalIgnoreCase) || string.Equals(x.ToString(), label, StringComparison.OrdinalIgnoreCase)) { s = x; return true; }
            s = default; return false;
        }
        public static bool TryParseMentality(string label, out Mentality m)
        {
            foreach (var x in Mentalities) if (string.Equals(MentalityLabel(x), label, StringComparison.OrdinalIgnoreCase) || string.Equals(x.ToString(), label, StringComparison.OrdinalIgnoreCase)) { m = x; return true; }
            m = default; return false;
        }
    }
}
