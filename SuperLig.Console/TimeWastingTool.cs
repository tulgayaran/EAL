using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;
using SuperLig.Core.WorldGen;

namespace SuperLig.ConsoleApp
{
    internal static partial class Program
    {
        /// <summary>
        /// Araç: ZAMAN GEÇİRME ölçüsü — SuperLig.Console zaman [csv] [maç=120] [seed=7] [Anahtar=Değer …]: eşit takımlar (aynı kulüp kendine karşı, tarafsız saha, Control Possession / Balanced,
        /// iki takım da menajerli sayılır — yapay zekânın maç içi paketi talimatı ezmesin), A takımı Never / Standard / More often, rakip Standard; aynı seed'ler.
        /// Çıktı (maç başına): topun oyunda olduğu süre ve maçın süresi, A'nın ve rakibin şutu / xG'si / golü, A'nın topa sahip olma payı, geciktirme kartı, W-D-L;
        /// ayrıca "75. dakikada bir farkla öndeyken": maç sayısı, galibiyetle bitenlerin payı, 75'ten sonra rakibin şutu ve golü (Standard'ın maç durumu payı burada görünür).
        /// Zaman geçirmenin gücünü ayarlamak için (GameConfig.MatchTimeWaste*); Anahtar=Değer o koşu için alanı değiştirir.
        /// </summary>
        private static int TimeWastingTool(string src, int n, int seed)
        {
            var world = WorldBuilder.Build(CsvReader.ReadFile(src), new WorldSettings { Seed = seed }, out _);
            GameLog.Close();
            var clubs = world.SuperLigClubs.Where(c => !c.IsHuman && c.PlayerIds.Count >= 14).ToList();
            var same = clubs.Where(c => c.Tier == Tier.Mid).DefaultIfEmpty(clubs[0]).First();
            var engine = new MatchSim(world);
            MatchTeamInput Team(int level, Mentality ment)
            {
                var t = new Tactic { Style = TacticStyle.ControlPossession, Mentality = ment, Familiarity = 100 }; t.Set(Instruction.TimeWasting, level);
                return new MatchTeamInput { Club = same, Name = same.Name, Home = false, Human = true, Crowd = 0, Lineup = Lineup.AutoPick(world, same), Tactic = t };
            }
            var seeds = new int[n]; var rng = new Random(seed * 131 + 5); for (int i = 0; i < n; i++) seeds[i] = rng.Next();
            Console.WriteLine($"ZAMAN GEÇİRME ({same.Name} v kendisi, tarafsız saha, {n} maç / kademe; rakip Standard) — restart ×{1 + GameConfig.Current.MatchTimeWasteRestart:0.0#}, kaleci +{GameConfig.Current.MatchTimeWasteKeeperSec:0.#} sn, top tutma ×{1 + GameConfig.Current.MatchTimeWasteHold:0.0#}, eklenen süre %{GameConfig.Current.MatchTimeWasteAddedPct:0}, geciktirme kartı %{GameConfig.Current.MatchDelayYellowPct:0.##}");
            Console.WriteLine("  kademe       oyunda sn  maç sn   A şut  R şut   A xG   R xG   A gol  R gol   top%A  kart   W-D-L %     | 75'te +1: maç  galibiyet%  R şut 75+  R gol 75+");
            (double inPlay, double oppShots) baseRow = (0, 0);
            foreach (var (lvl, ment) in new[] { (-1, Mentality.Balanced), (0, Mentality.Balanced), (1, Mentality.Balanced) })
            {
                double inPlay = 0, total = 0, sa = 0, sb = 0, xa = 0, xb = 0, ga = 0, gb = 0, poss = 0, cards = 0; int w = 0, d = 0, l = 0;
                int lead = 0, leadWin = 0; double leadOppShots = 0, leadOppGoals = 0;
                foreach (int sd in seeds)
                {
                    var rep = engine.Play(Team(lvl, ment), Team(0, Mentality.Balanced), sd);
                    inPlay += engine.InPlaySeconds; total += rep.TotalSeconds;
                    sa += rep.Stats[0].Shots; sb += rep.Stats[1].Shots; xa += rep.Stats[0].Xg; xb += rep.Stats[1].Xg; ga += rep.HomeGoals; gb += rep.AwayGoals;
                    poss += rep.Stats[0].PossessionPct(rep.Stats[1]);
                    cards += rep.Events.Count(e => e.Type == MatchEventType.YellowCard && e.Team == 0 && (e.Text ?? "").Contains("delaying"));
                    if (rep.HomeGoals > rep.AwayGoals) w++; else if (rep.HomeGoals == rep.AwayGoals) d++; else l++;
                    int t75 = rep.FirstHalfSeconds + 30 * 60;
                    int a75 = rep.Events.Count(e => e.Type == MatchEventType.Goal && e.Team == 0 && e.Second < t75), b75 = rep.Events.Count(e => e.Type == MatchEventType.Goal && e.Team == 1 && e.Second < t75);
                    if (a75 - b75 == 1)
                    {
                        lead++; if (rep.HomeGoals > rep.AwayGoals) leadWin++;
                        leadOppGoals += rep.AwayGoals - b75;
                        leadOppShots += rep.Chains.Count(c => c.Team == 1 && c.Shot && c.StartSecond >= t75);
                    }
                }
                if (lvl == 0) baseRow = (inPlay / n, sb / n);
                Console.WriteLine($"  {Tactic.LevelLabel(Instruction.TimeWasting, lvl),-11} {inPlay / n,9:0}  {total / n,6:0}  {sa / n,6:0.0} {sb / n,6:0.0}  {xa / n,5:0.00}  {xb / n,5:0.00}  {ga / n,6:0.00} {gb / n,6:0.00}  {poss / n,6:0.0}  {cards / n,4:0.00}   {100.0 * w / n,2:0}-{100.0 * d / n,2:0}-{100.0 * l / n,2:0}"
                    + $"     | {lead,13}  {(lead > 0 ? 100.0 * leadWin / lead : 0),9:0}  {(lead > 0 ? leadOppShots / lead : 0),9:0.00}  {(lead > 0 ? leadOppGoals / lead : 0),9:0.00}");
            }
            // Determinizm: bilerek geçirilen süre devreyi / maçı uzatır (MatchTimeWasteAddedPct) — aynı seed aynı maçı vermeli (canlı ekran = gün sonu tekrarı)
            var r1 = engine.Play(Team(1, Mentality.Balanced), Team(0, Mentality.Balanced), seeds[0]); int ev1 = r1.Events.Count; string sc1 = r1.Score; int t1 = r1.TotalSeconds, h1 = r1.FirstHalfSeconds;
            var r2 = engine.Play(Team(1, Mentality.Balanced), Team(0, Mentality.Balanced), seeds[0]);
            Console.WriteLine($"  determinizm (More often, aynı seed): skor {sc1} / {r2.Score}, olay {ev1} / {r2.Events.Count}, devre {h1} / {r2.FirstHalfSeconds} sn, maç {t1} / {r2.TotalSeconds} sn → {(sc1 == r2.Score && ev1 == r2.Events.Count && t1 == r2.TotalSeconds && h1 == r2.FirstHalfSeconds ? "TAMAM" : "HATA")}");
            return 0;
        }
    }
}
