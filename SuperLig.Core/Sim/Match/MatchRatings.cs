using System;
using System.Collections.Generic;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    /// <summary>
    /// Maç motorunun sayısal temeli (§9): oyuncu bileşik puanları (niteliklerden, 1–20), taktik düğmeleri (stil + mentalite + aşinalık → 0–1 ayarlar),
    /// yer kodlarının koridor ağırlıkları ve evre katılım ağırlıkları (dizilişin etkisi). Talimatlar gelince aynı düğmelere bağlanır.
    /// </summary>
    public static class MatchRatings
    {
        // ---------- Bileşik puanlar ----------
        /// <summary>Oyuncunun 17 bileşik puanı (1–20). Kalecide saha puanları da hesaplanır (kaleye geçen saha oyuncusu için tersine değil: GkStop sabit düşük).</summary>
        public static double[] Compute(Player p) => Compute(p, p.Attributes);

        /// <summary>Bileşik puanlar verilen niteliklerle: maç motoru kalite kontrastının kaydırılmış kopyasını verir (MatchSim.QualityAttrs); boy oyuncudan okunur.</summary>
        public static double[] Compute(Player p, Attributes a)
        {
            double F(Attr x) => a.Fm(x);
            var c = new double[(int)Comp.Count];
            c[(int)Comp.BuildUp] = .40 * F(Attr.Passing) + .15 * F(Attr.FirstTouch) + .15 * F(Attr.Vision) + .15 * F(Attr.Decisions) + .15 * F(Attr.Composure);
            c[(int)Comp.Carry] = .30 * F(Attr.Dribbling) + .20 * F(Attr.Acceleration) + .15 * F(Attr.Pace) + .10 * F(Attr.Agility) + .15 * F(Attr.FirstTouch) + .10 * F(Attr.Flair);
            c[(int)Comp.Create] = .30 * F(Attr.Vision) + .25 * F(Attr.Passing) + .10 * F(Attr.Crossing) + .20 * F(Attr.Decisions) + .15 * F(Attr.Flair);
            c[(int)Comp.Cross] = .55 * F(Attr.Crossing) + .20 * F(Attr.Vision) + .15 * F(Attr.FirstTouch) + .10 * F(Attr.Decisions);
            c[(int)Comp.Finish] = .40 * F(Attr.Finishing) + .20 * F(Attr.Composure) + .25 * F(Attr.OffTheBall) + .15 * F(Attr.Anticipation);
            c[(int)Comp.LongShot] = .55 * F(Attr.LongShots) + .15 * F(Attr.Finishing) + .15 * F(Attr.FirstTouch) + .15 * F(Attr.Composure);
            double height = Math.Max(-1.5, Math.Min(1.5, (p.HeightCm - 181) / 8.0));
            c[(int)Comp.Heading] = .50 * F(Attr.Heading) + .25 * F(Attr.JumpingReach) + .15 * F(Attr.Strength) + .10 * F(Attr.Bravery) + height;
            c[(int)Comp.Defend] = .25 * F(Attr.Tackling) + .22 * F(Attr.Marking) + .18 * F(Attr.Anticipation) + .10 * F(Attr.Concentration) + .10 * F(Attr.Strength) + .08 * F(Attr.Aggression) + .07 * F(Attr.Decisions);
            c[(int)Comp.Press] = .30 * F(Attr.WorkRate) + .20 * F(Attr.Stamina) + .15 * F(Attr.Acceleration) + .15 * F(Attr.Aggression) + .10 * F(Attr.Teamwork) + .10 * F(Attr.Tackling);
            c[(int)Comp.Aerial] = .40 * F(Attr.Heading) + .30 * F(Attr.JumpingReach) + .20 * F(Attr.Strength) + .10 * F(Attr.Bravery) + height;
            c[(int)Comp.Pace] = .50 * F(Attr.Acceleration) + .50 * F(Attr.Pace);
            c[(int)Comp.FreeKick] = .60 * F(Attr.FreeKickTaking) + .25 * F(Attr.LongShots) + .15 * F(Attr.Composure);
            c[(int)Comp.Penalty] = .60 * F(Attr.PenaltyTaking) + .25 * F(Attr.Composure) + .15 * F(Attr.Finishing);
            c[(int)Comp.Corner] = .60 * F(Attr.Corners) + .25 * F(Attr.Crossing) + .15 * F(Attr.Vision);   // korner vuruşu: ortanın isabeti ve korner tehlikesi (MatchSim.Cross)
            if (p.IsGoalkeeper)
            {
                c[(int)Comp.GkStop] = .35 * F(Attr.Reflexes) + .20 * F(Attr.Handling) + .20 * F(Attr.Positioning) + .15 * F(Attr.OneOnOnes) + .10 * F(Attr.Agility);
                c[(int)Comp.GkAerial] = .60 * F(Attr.AerialReach) + .40 * F(Attr.Handling) + height;
                c[(int)Comp.GkDist] = .50 * F(Attr.Kicking) + .30 * F(Attr.Throwing) + .20 * F(Attr.Composure);
            }
            else { c[(int)Comp.GkStop] = 4; c[(int)Comp.GkAerial] = 5; c[(int)Comp.GkDist] = 6; }
            for (int i = 0; i < c.Length; i++) c[i] = Math.Max(1, Math.Min(20, c[i]));
            return c;
        }

        /// <summary>Duran top vurucusunun bileşiğine giren nitelikler, ağırlık sırasıyla (Compute'taki Penalty / FreeKick / Corner ile aynı liste — bileşik değişirse burası da): Squad › Set Pieces'ın
        /// listeleri her oyuncunun satırında bunları gösterir (sütun olarak, renkli; bileşik puanın kendisi gösterilmez).</summary>
        public static Attr[] SetPieceAttrs(SetPieceKind kind) => kind switch
        {
            SetPieceKind.Penalty => new[] { Attr.PenaltyTaking, Attr.Composure, Attr.Finishing },
            SetPieceKind.FreeKick => new[] { Attr.FreeKickTaking, Attr.LongShots, Attr.Composure },
            _ => new[] { Attr.Corners, Attr.Crossing, Attr.Vision },
        };

        /// <summary>Mevki aşinalığı çarpanı (yerinde oynamayan oyuncu bileşiklerinden kaybeder): natural 1,00 · accomplished 0,96 · competent 0,90 · unconvincing 0,82 · awkward ve ineffectual 0,72
        /// (kademe eşikleri FM27'ninki, Rating.PositionFit.Of).</summary>
        public static double FamiliarityFactor(Familiarity f) => f switch
        {
            Familiarity.Natural => 1.00, Familiarity.Accomplished => 0.96, Familiarity.Competent => 0.90, Familiarity.Unconvincing => 0.82, _ => 0.72,
        };

        /// <summary>Kondisyon/enerji çarpanı: 100 → 1,00 · 70 → 0,91 · 50 → 0,85 · 0 → 0,70.</summary>
        public static double EnergyFactor(double energy) => 1.0 - 0.30 * (1.0 - Math.Max(0, Math.Min(100, energy)) / 100.0);

        public static double SharpnessFactor(int sharpness) => 0.97 + 0.06 * Math.Max(0, Math.Min(100, sharpness)) / 100.0;
        /// <summary>Ritim açığının enerji maliyeti 85 ve üzerinde sıfır, en fazla %18.
        /// MatchSim zamanlamayı teknik hareketin kendi koşullarında değerlendirir.</summary>
        public static double SharpnessTire(int sharpness) => 1.0 + 0.18 * Math.Max(0, 85 - Math.Max(0, Math.Min(100, sharpness))) / 85.0;

        /// <summary>Moralin nitelik çarpanı: kademenin aralığından (GameConfig.MoraleFactorMin … MoraleFactorMax) u ∈ [0, 1] ile — maç motoru oyuncu başına, maç başına bir kez çeker (MatchSim.Build).
        /// Ortalamalar: Very Poor 0,97 · Poor 0,985 · Okay 0,995 · Good 1,00 · Very Good 1,01 · Superb 1,02; aralıklar komşu kademeyle örtüşür (morali bozuk oyuncu bazı günler olağan oynar).</summary>
        public static double MoraleFactor(Morale m, double u) { var c = GameConfig.Current; return MoraleModel.Band(c.MoraleFactorMin, c.MoraleFactorMax, m, u, 1.0); }
        /// <summary>Kademenin ortalama çarpanı (aralığın ortası; eski motor ve ölçüm araçları).</summary>
        public static double MoraleFactor(Morale m) => MoraleFactor(m, 0.5);

        // Son beş puanlı resmî maç tam, önceki beş yarım ağırlık taşır.
        // Her not yalnız bir kez kullanılır. Uzun ara sonrası eski notlar ekranda kalabilir.
        public const double FormCenter = 6.8, FormPerPoint = 0.02, FormMaxDiff = 0.8;
        public static double FormFactor(Player p)
        {
            int n = FormStars.Window(p);
            if (n < 2) return 1;
            double expected = FormStars.Expected(p, p.Ovr);
            double sum = 0;
            for (int i = 0; i < n; i++)
            {
                double difference = p.RecentRatings[p.RecentRatings.Count - 1 - i] - expected;
                sum += Math.Max(-FormMaxDiff, Math.Min(FormMaxDiff, difference)) * (i < 5 ? 1 : 0.5);
            }
            return 1 + FormPerPoint * sum / 5;
        }

        // İstikrar bireysel dağılımı daraltır. Takım günü ortak bir sapmadır.
        // İki sapma aynı yöndeyken birbirini çarparak büyütmez.
        internal static double MatchDay(double individual, double team) =>
            Math.Max(0.85, Math.Min(1.15, 1 + (individual - 1) + (team - 1)));

        // ---------- Taktik düğmeleri ----------
        /// <summary>0–1 ayarlar: tempo, direktlik, genişlik, pres yüksekliği, risk, ileri çıkan sayı.</summary>
        public sealed class Dials
        {
            public double Tempo, Direct, Width, Press, Risk, Forward;
            /// <summary>Talimat düğmeleri (0,5 nötr): savunma hattı yüksekliği, çalım isteği, müdahale sertliği, zaman geçirme.</summary>
            public double Line = 0.5, Dribble = 0.5, Tackle = 0.5, TimeWaste = 0.5;
            /// <summary>Kontra isteği ve karşı pres stil tabanı + talimat; ötekiler yalnız talimattan (0,5 nötr): sabır (0 erken orta … 1 topu ceza sahasına kadar işle — Patience talimatı), şut seçimi (0 ceza sahasına kadar taşı … 1 gör-vur; sabırdan türer),
            /// orta sıklığı (sabırdan türer), markaj sıkılığı.</summary>
            public double Counter = 0.5, Patience = 0.5, Shoot = 0.5, CrossFreq = 0.5, Mark = 0.5, CounterPress = 0.5;
            /// <summary>Pas alımı (Pass reception): 0 ayağa (Pass to feet) · 0,5 dengeli · 1 boşluğa (Pass into space) — ara pas ve koşucu sayısı, pas sapması, rakip bloğunun sıkışması.</summary>
            public double Reception = 0.5;
            /// <summary>Uzaktan şut (Shots from distance): 0 Discourage · 0,5 Balanced · 1 Encourage — ceza sahası dışından (18–34 m) şut seçimi; ceza sahası içi şut seçimi sabırdan (Shoot).</summary>
            public double LongShot = 0.5;
            /// <summary>Hücum odağı: FocusSide −1 sol … +1 sağ (0 yok); FocusWide +1 kanatlar, −1 orta, 0 karışık.</summary>
            public double FocusSide, FocusWide;
            public Dials Clone() => (Dials)MemberwiseClone();
        }

        /// <summary>Stil tabanı; mentalite kaydırır; aşinalık düşükse düğmeler nötre (0,5) çekilir.</summary>
        public static Dials DialsOf(Tactic t)
        {
            var d = t.Style switch
            {
                TacticStyle.Gegenpress => new Dials { Tempo = .60, Direct = .45, Width = .50, Press = .70, Risk = .50, Forward = .60, Counter = .60, CounterPress = .85 },   // P .80 / T .65 / R .55 idi: aynası 23–26 şut, maç başına 4 gol (gerçek pres takımı ~15 şut)
                TacticStyle.ControlPossession => new Dials { Tempo = .40, Direct = .25, Width = .45, Press = .55, Risk = .40, Forward = .55, Counter = .35, CounterPress = .60 },
                TacticStyle.WingPlay => new Dials { Tempo = .55, Direct = .50, Width = .80, Press = .50, Risk = .50, Forward = .60, Counter = .50, CounterPress = .50 },
                TacticStyle.CounterAttack => new Dials { Tempo = .50, Direct = .70, Width = .55, Press = .30, Risk = .55, Forward = .45, Counter = .85, CounterPress = .35 },
                _ => new Dials { Tempo = .40, Direct = .60, Width = .40, Press = .20, Risk = .30, Forward = .30, Counter = .65, CounterPress = .25 },
            };   // Counter (geçiş): stilin tabanı — Counter Attack 0,85 (kontra), Park the Bus 0,65, Gegenpress 0,60, Wing Play 0,50, Control Possession 0,35 (topu tut); eskiden yalnız talimattan (0 / 0,5 / 1): Counter Attack stili kontra atmıyordu
            // CounterPress (karşı pres): stilin tabanı — Gegenpress 0,85 (topu kaybettiği yerde geri ister), Control Possession 0,60, Wing Play 0,50, Counter Attack 0,35, Park the Bus 0,25 (şekle döner); talimat ±0,35 (Regroup / Counter-press). Eskiden yalnız talimattan: Gegenpress stili karşı pres yapmıyordu.
            int m = (int)t.Mentality - 2;   // −2 … +2
            d.Tempo += .05 * m; d.Risk += .10 * m; d.Forward += .10 * m; d.Press += .05 * m; d.Direct += .03 * m; d.Counter += .05 * m; d.CounterPress += .05 * m;   // savunma geçişi de mentaliteyle: Standard "mentaliteye göre" (Very Attacking +0,10 karşı pres)   // geçiş de mentaliteyle: Very Attacking +0,10 (Standard "mentaliteye göre" kontra sıklığı)
            double fam = Math.Max(0, Math.Min(100, t.Familiarity)) / 100.0, k = 0.5 + 0.5 * fam;
            d.Tempo = .5 + (d.Tempo - .5) * k; d.Direct = .5 + (d.Direct - .5) * k; d.Width = .5 + (d.Width - .5) * k;
            d.Press = .5 + (d.Press - .5) * k; d.Risk = .5 + (d.Risk - .5) * k; d.Forward = .5 + (d.Forward - .5) * k; d.Counter = .5 + (d.Counter - .5) * k; d.CounterPress = .5 + (d.CounterPress - .5) * k;
            // Maç talimatları aşinalıktan sonra, kademe başına: genişlik / tempo / direktlik / pres ±0,12 (iki kademe ±0,24 — stiller arası farkın yarısı), savunma hattı / çalım / müdahale ±0,20, zaman geçirme ±0,25
            var ins = t.Instr ?? new int[Tactic.InstructionCount];
            d.Width += 0.12 * ins[(int)Instruction.Width]; d.Tempo += 0.12 * ins[(int)Instruction.Tempo]; d.Direct += 0.12 * ins[(int)Instruction.Directness]; d.Press += 0.12 * ins[(int)Instruction.Pressing];
            d.Line = 0.5 + 0.20 * ins[(int)Instruction.DefensiveLine] + 0.05 * m; d.Dribble = 0.5 + 0.40 * ins[(int)Instruction.Dribbling];   // savunma hattı: kademe ±0,20 + mentalite ±0,05 m (Standard "mentaliteye göre": Very Attacking +0,10 = +1,2 m)
            d.Tackle = 0.5 + 0.40 * ins[(int)Instruction.Tackling];   // müdahale üç kademeli (Stay on feet / Standard / Get stuck in): 0,1 / 0,5 / 0,9 — eski beş kademenin uçları
            d.TimeWaste = ins[(int)Instruction.TimeWasting] > 0 ? 1.0 : ins[(int)Instruction.TimeWasting] < 0 ? Math.Min(0.5, 0.5 - 0.08 * m) : 0.5 - 0.08 * m;   // zaman geçirme üç kademeli: More often 1 (olabildiğince), Never en çok 0,5 (hiç oyalanmaz — 0,5 nötr; hücum mentalitesinde Standard gibi biraz acele; eski Less often 0 oyunu yapay olarak hızlandırıyordu), Standard mentaliteye göre 0,5 − 0,08 m (Very Defensive 0,66 … Very Attacking 0,34); maç durumuna göre payı motorda (MatchSim.Tw)   // çalım üç kademeli (Discourage / Balanced / Encourage): 0,1 / 0,5 / 0,9
            // Yeni düğmeler: beş kademeliler 0,5 ± 0,20 / kademe, üç kademeliler 0 / 0,5 / 1
            // Erken orta, merkezdeki şut kararını değiştirmez. Sabırlı oyun zayıf şutu azaltır.
            int pat = ins[(int)Instruction.Patience];
            d.Patience = 0.5 + 0.5 * pat;
            d.Shoot = 0.5 - 0.40 * Math.Max(0, pat);
            d.CrossFreq = 0.5 - 0.40 * pat;
            d.Mark = 0.5 + 0.20 * ins[(int)Instruction.Marking];
            d.Reception = 0.5 + 0.5 * ins[(int)Instruction.PassReception];   // pas alımı üç kademeli: Pass to feet 0 · Balanced 0,5 · Pass into space 1
            d.LongShot = 0.5 + 0.5 * ins[(int)Instruction.LongShots];   // uzaktan şut üç kademeli: Discourage 0 · Balanced 0,5 · Encourage 1
            // Açık hücum geçiş emri, stilin ters yönlü temel eğilimine üstün gelir.
            int attack = ins[(int)Instruction.CounterAttack];
            if (attack < 0) d.Counter = Math.Min(0.30, d.Counter - 0.35);
            if (attack > 0) d.Counter = Math.Max(0.60, d.Counter + 0.35);
            // Açık geçiş talimatının yönünü stil ve mentalite değiştiremez.
            // Nötr seçimde aynı stil, mentalite ve aşinalık bileşimi korunur.
            int transition = ins[(int)Instruction.CounterPress];
            if (transition < 0) d.CounterPress = Math.Min(0.40, d.CounterPress - 0.35);
            if (transition > 0) d.CounterPress = Math.Max(0.60, d.CounterPress + 0.35);
            int f = ins[(int)Instruction.Focus]; d.FocusSide = f == -2 ? -1 : f == 2 ? 1 : 0; d.FocusWide = f == -1 ? 1 : f == 1 ? -1 : 0;
            d.Tempo = C(d.Tempo); d.Direct = C(d.Direct); d.Width = C(d.Width); d.Press = C(d.Press); d.Risk = C(d.Risk); d.Forward = C(d.Forward);
            d.Line = C(d.Line); d.Dribble = C(d.Dribble); d.Tackle = C(d.Tackle); d.TimeWaste = C(d.TimeWaste);
            d.Patience = C(d.Patience); d.Reception = C(d.Reception); d.LongShot = C(d.LongShot); d.Shoot = C(d.Shoot); d.CrossFreq = C(d.CrossFreq); d.Mark = C(d.Mark); d.Counter = C(d.Counter); d.CounterPress = C(d.CounterPress);
            return d;
        }
        private static double C(double v) => Math.Max(0, Math.Min(1, v));

        // ---------- Koridor ve evre ağırlıkları (dizilişin etkisi) ----------
        /// <summary>Yer kodunun koridor ağırlıkları (sol, orta, sağ).</summary>
        public static double[] LaneWeights(string code) => code switch
        {
            "DL" => new[] { 1.0, 0.15, 0.0 }, "WBL" => new[] { 1.0, 0.15, 0.0 }, "DCL" => new[] { 0.35, 0.80, 0.0 }, "DC" => new[] { 0.0, 1.0, 0.0 },
            "DCR" => new[] { 0.0, 0.80, 0.35 }, "DR" => new[] { 0.0, 0.15, 1.0 }, "WBR" => new[] { 0.0, 0.15, 1.0 },
            "DML" => new[] { 0.40, 0.80, 0.0 }, "DMC" => new[] { 0.0, 1.0, 0.0 }, "DMR" => new[] { 0.0, 0.80, 0.40 },
            "ML" => new[] { 1.0, 0.20, 0.0 }, "MCL" => new[] { 0.30, 0.80, 0.0 }, "MC" => new[] { 0.0, 1.0, 0.0 }, "MCR" => new[] { 0.0, 0.80, 0.30 }, "MR" => new[] { 0.0, 0.20, 1.0 },
            "WL" => new[] { 1.0, 0.15, 0.0 }, "AMCL" => new[] { 0.30, 0.80, 0.0 }, "AMC" => new[] { 0.0, 1.0, 0.0 }, "AMCR" => new[] { 0.0, 0.80, 0.30 }, "WR" => new[] { 0.0, 0.15, 1.0 },
            "STL" => new[] { 0.40, 0.80, 0.0 }, "STC" => new[] { 0.0, 1.0, 0.0 }, "STR" => new[] { 0.0, 0.80, 0.40 },
            _ => new[] { 0.0, 0.0, 0.0 },
        };

        /// <summary>Hücum eden takımın evre katılımı, satıra göre (0 forvet … 4 defans, 5 kaleci). wide: koridor kanat mı (bekler kanattan yükselir).</summary>
        public static double AttackWeight(MatchPhase phase, int row, bool wide) => phase switch
        {
            MatchPhase.BuildUp => row switch { 4 => 1.0, 3 => 1.0, 2 => 0.6, 1 => 0.2, 0 => 0.05, _ => 0.3 },
            MatchPhase.Progress => row switch { 2 => 1.0, 3 => 0.8, 1 => 0.8, 4 => wide ? 0.5 : 0.15, 0 => 0.3, _ => 0.0 },
            _ => row switch { 1 => 1.0, 0 => 1.0, 2 => 0.6, 3 => wide ? 0.5 : 0.2, 4 => wide ? 0.35 : 0.05, _ => 0.0 },
        };

        /// <summary>Savunan takımın evre katılımı (evre hücum edenin evresi): kurmaya karşı forvetler pres yapar, ilerlemeye orta saha, yaratmaya defans.</summary>
        public static double DefendWeight(MatchPhase phase, int row) => phase switch
        {
            MatchPhase.BuildUp => row switch { 0 => 1.0, 1 => 0.9, 2 => 0.5, 3 => 0.2, _ => 0.0 },
            MatchPhase.Progress => row switch { 2 => 1.0, 3 => 1.0, 1 => 0.5, 4 => 0.5, 0 => 0.15, _ => 0.0 },
            _ => row switch { 4 => 1.0, 3 => 1.0, 2 => 0.5, 1 => 0.15, _ => 0.0 },
        };

        /// <summary>Evrede hücum edenin kullandığı bileşik (kanatta yaratma = orta + yaratıcılık).</summary>
        public static double AttackComp(double[] c, MatchPhase phase, bool wide, bool gk) => phase switch
        {
            MatchPhase.BuildUp => gk ? c[(int)Comp.GkDist] : c[(int)Comp.BuildUp],
            MatchPhase.Progress => 0.5 * c[(int)Comp.Carry] + 0.5 * c[(int)Comp.BuildUp],
            _ => wide ? 0.5 * c[(int)Comp.Create] + 0.5 * c[(int)Comp.Cross] : c[(int)Comp.Create],
        };

        /// <summary>Evrede savunanın kullandığı bileşik.</summary>
        public static double DefendComp(double[] c, MatchPhase phase, bool wide) => phase switch
        {
            MatchPhase.BuildUp => c[(int)Comp.Press],
            MatchPhase.Progress => 0.6 * c[(int)Comp.Defend] + 0.4 * c[(int)Comp.Press],
            _ => wide ? 0.7 * c[(int)Comp.Defend] + 0.3 * c[(int)Comp.Pace] : c[(int)Comp.Defend],
        };

        public static double Logistic(double x) => 1.0 / (1.0 + DMath.Exp(-x));
        public static double Logit(double p) => DMath.Log(p / (1 - p));
    }
}
