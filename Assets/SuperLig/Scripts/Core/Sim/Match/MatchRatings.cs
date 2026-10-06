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
        /// <summary>Oyuncunun 16 bileşik puanı (1–20). Kalecide saha puanları da hesaplanır (kaleye geçen saha oyuncusu için tersine değil: GkStop sabit düşük).</summary>
        public static double[] Compute(Player p)
        {
            var a = p.Attributes;
            double F(Attr x) => a.Fm(x);
            var c = new double[(int)Comp.Count];
            c[(int)Comp.BuildUp] = .30 * F(Attr.ShortPassing) + .15 * F(Attr.BallControl) + .15 * F(Attr.Vision) + .15 * F(Attr.Decisions) + .15 * F(Attr.Composure) + .10 * F(Attr.LongPassing);
            c[(int)Comp.Carry] = .30 * F(Attr.Dribbling) + .20 * F(Attr.Acceleration) + .15 * F(Attr.SprintSpeed) + .10 * F(Attr.Agility) + .15 * F(Attr.BallControl) + .10 * F(Attr.Flair);
            c[(int)Comp.Create] = .30 * F(Attr.Vision) + .15 * F(Attr.ShortPassing) + .10 * F(Attr.Crossing) + .10 * F(Attr.LongPassing) + .20 * F(Attr.Decisions) + .15 * F(Attr.Flair);
            c[(int)Comp.Cross] = .55 * F(Attr.Crossing) + .20 * F(Attr.Vision) + .15 * F(Attr.BallControl) + .10 * F(Attr.Decisions);
            c[(int)Comp.Finish] = .40 * F(Attr.Finishing) + .20 * F(Attr.Composure) + .25 * F(Attr.Positioning) + .15 * F(Attr.Anticipation);
            c[(int)Comp.LongShot] = .55 * F(Attr.LongShots) + .15 * F(Attr.Finishing) + .15 * F(Attr.BallControl) + .15 * F(Attr.Composure);
            double height = Math.Max(-1.5, Math.Min(1.5, (p.HeightCm - 181) / 8.0));
            c[(int)Comp.Heading] = .50 * F(Attr.Heading) + .25 * F(Attr.Jumping) + .15 * F(Attr.Strength) + .10 * F(Attr.Bravery) + height;
            c[(int)Comp.Defend] = .25 * F(Attr.Tackling) + .22 * F(Attr.Marking) + .18 * F(Attr.Anticipation) + .10 * F(Attr.Concentration) + .10 * F(Attr.Strength) + .08 * F(Attr.Aggression) + .07 * F(Attr.Decisions);
            c[(int)Comp.Press] = .30 * F(Attr.WorkRate) + .20 * F(Attr.Stamina) + .15 * F(Attr.Acceleration) + .15 * F(Attr.Aggression) + .10 * F(Attr.Teamwork) + .10 * F(Attr.Tackling);
            c[(int)Comp.Aerial] = .40 * F(Attr.Heading) + .30 * F(Attr.Jumping) + .20 * F(Attr.Strength) + .10 * F(Attr.Bravery) + height;
            c[(int)Comp.Pace] = .50 * F(Attr.Acceleration) + .50 * F(Attr.SprintSpeed);
            c[(int)Comp.FreeKick] = .60 * F(Attr.FreeKickAccuracy) + .25 * F(Attr.LongShots) + .15 * F(Attr.Composure);
            c[(int)Comp.Penalty] = .60 * F(Attr.Penalties) + .25 * F(Attr.Composure) + .15 * F(Attr.Finishing);
            if (p.IsGoalkeeper)
            {
                c[(int)Comp.GkStop] = .35 * F(Attr.GkReflexes) + .20 * F(Attr.GkHandling) + .20 * F(Attr.GkPositioning) + .15 * F(Attr.GkOneOnOnes) + .10 * F(Attr.Agility);
                c[(int)Comp.GkAerial] = .40 * F(Attr.GkAerialReach) + .20 * F(Attr.GkCommunication) + .15 * F(Attr.GkPunching) + .25 * F(Attr.GkHandling) + height;
                c[(int)Comp.GkDist] = .50 * F(Attr.GkKicking) + .30 * F(Attr.GkThrowing) + .20 * F(Attr.Composure);
            }
            else { c[(int)Comp.GkStop] = 4; c[(int)Comp.GkAerial] = 5; c[(int)Comp.GkDist] = 6; }
            for (int i = 0; i < c.Length; i++) c[i] = Math.Max(1, Math.Min(20, c[i]));
            return c;
        }

        /// <summary>Mevki aşinalığı çarpanı (yerinde oynamayan oyuncu bileşiklerinden kaybeder).</summary>
        public static double FamiliarityFactor(Familiarity f) => f switch
        {
            Familiarity.Natural => 1.00, Familiarity.Accomplished => 0.96, Familiarity.Competent => 0.90, Familiarity.Unconvincing => 0.82, _ => 0.72,
        };

        /// <summary>Kondisyon/enerji çarpanı: 100 → 1,00 · 70 → 0,91 · 50 → 0,85 · 0 → 0,70.</summary>
        public static double EnergyFactor(double energy) => 1.0 - 0.30 * (1.0 - Math.Max(0, Math.Min(100, energy)) / 100.0);

        public static double SharpnessFactor(int sharpness) => 0.97 + 0.06 * Math.Max(0, Math.Min(100, sharpness)) / 100.0;

        public static double MoraleFactor(Morale m) => m switch
        {
            Morale.VeryPoor => 0.95, Morale.Poor => 0.97, Morale.Okay => 0.99, Morale.Good => 1.00, Morale.VeryGood => 1.01, _ => 1.02,
        };

        // ---------- Taktik düğmeleri ----------
        /// <summary>0–1 ayarlar: tempo, direktlik, genişlik, pres yüksekliği, risk, ileri çıkan sayı.</summary>
        public sealed class Dials
        {
            public double Tempo, Direct, Width, Press, Risk, Forward;
            public Dials Clone() => (Dials)MemberwiseClone();
        }

        /// <summary>Stil tabanı; mentalite kaydırır; aşinalık düşükse düğmeler nötre (0,5) çekilir.</summary>
        public static Dials DialsOf(Tactic t)
        {
            var d = t.Style switch
            {
                TacticStyle.Gegenpress => new Dials { Tempo = .65, Direct = .45, Width = .50, Press = .80, Risk = .55, Forward = .60 },
                TacticStyle.ControlPossession => new Dials { Tempo = .40, Direct = .25, Width = .45, Press = .55, Risk = .40, Forward = .55 },
                TacticStyle.WingPlay => new Dials { Tempo = .55, Direct = .50, Width = .80, Press = .50, Risk = .50, Forward = .60 },
                TacticStyle.CounterAttack => new Dials { Tempo = .50, Direct = .70, Width = .55, Press = .30, Risk = .55, Forward = .45 },
                _ => new Dials { Tempo = .40, Direct = .60, Width = .40, Press = .20, Risk = .30, Forward = .30 },
            };
            int m = (int)t.Mentality - 2;   // −2 … +2
            d.Tempo += .05 * m; d.Risk += .10 * m; d.Forward += .10 * m; d.Press += .05 * m; d.Direct += .03 * m;
            double fam = Math.Max(0, Math.Min(100, t.Familiarity)) / 100.0, k = 0.5 + 0.5 * fam;
            d.Tempo = .5 + (d.Tempo - .5) * k; d.Direct = .5 + (d.Direct - .5) * k; d.Width = .5 + (d.Width - .5) * k;
            d.Press = .5 + (d.Press - .5) * k; d.Risk = .5 + (d.Risk - .5) * k; d.Forward = .5 + (d.Forward - .5) * k;
            d.Tempo = C(d.Tempo); d.Direct = C(d.Direct); d.Width = C(d.Width); d.Press = C(d.Press); d.Risk = C(d.Risk); d.Forward = C(d.Forward);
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

        public static double Logistic(double x) => 1.0 / (1.0 + Math.Exp(-x));
        public static double Logit(double p) => Math.Log(p / (1 - p));
    }
}
