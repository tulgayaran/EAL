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
    /// <summary>
    /// Maç motoru kalibrasyonu: dünya kurulur (Süper Lig'in yapay zekâ kulüpleri, kademeleriyle), kadrolar Quick Pick, taktik varsayılan;
    /// kademe eşleşmeleri, ev sahibi avantajı (aynı takım kendine karşı), stil matrisi (eşit takımlar), mentalite, skor dağılımı ve örnek maç.
    /// Hedefler (§9): eşit takımlar ~1,4–1,4 gol, beraberlik ~%26, ev %45; üst–alt ~2,6–0,8, üst kazanır ~%70; şut 10–16, isabet ~%35, top %35–65.
    /// </summary>
    public static class MatchCalibration
    {
        private sealed class Agg
        {
            public int N, W, D, L; public double GA, GB, SA, SB, TA, TB, XA, XB, PA, CA, CB, FA, YA, RA, BA, BB, InjA, LongA, CntA;
            public Dictionary<string, int> Scores = new Dictionary<string, int>(); public double PassA, PassOk;
            public void Add(MatchReport r)
            {
                N++; if (r.HomeGoals > r.AwayGoals) W++; else if (r.HomeGoals == r.AwayGoals) D++; else L++;
                GA += r.HomeGoals; GB += r.AwayGoals; SA += r.Stats[0].Shots; SB += r.Stats[1].Shots; TA += r.Stats[0].OnTarget; TB += r.Stats[1].OnTarget;
                XA += r.Stats[0].Xg; XB += r.Stats[1].Xg; PA += r.Stats[0].PossessionPct(r.Stats[1]); CA += r.Stats[0].Corners; CB += r.Stats[1].Corners;
                FA += r.Stats[0].Fouls + r.Stats[1].Fouls; YA += r.Stats[0].Yellows + r.Stats[1].Yellows; RA += r.Stats[0].Reds + r.Stats[1].Reds;
                BA += r.Stats[0].BigChances; BB += r.Stats[1].BigChances; InjA += r.Players.Count(p => p.Injury != null); LongA += r.Stats[0].LongBalls; CntA += r.Stats[0].Counters;
                string k = $"{r.HomeGoals}-{r.AwayGoals}"; Scores[k] = Scores.TryGetValue(k, out var c) ? c + 1 : 1;
            }
            public string Line() => $"G {GA / N:0.00}–{GB / N:0.00} · pas {PassA / N / 2:0} (%{(PassA > 0 ? 100 * PassOk / PassA : 0):0}) · W/D/L %{100.0 * W / N:0}/{100.0 * D / N:0}/{100.0 * L / N:0} · şut {SA / N:0.0}–{SB / N:0.0} (isabet {TA / N:0.0}–{TB / N:0.0}) · xG {XA / N:0.00}–{XB / N:0.00} · top %{PA / N:0} · büyük poz. {BA / N:0.0}–{BB / N:0.0} · korner {CA / N:0.0}–{CB / N:0.0} · faul {FA / N:0.0} sarı {YA / N:0.00} kırmızı {RA / N:0.000} · sakatlık {InjA / N:0.00} · uzun top {LongA / N:0.0} kontra {CntA / N:0.0}";
        }

        public static void Run(string csv, int n, int seed)
        {
            var settings = new WorldSettings { Seed = seed };
            var world = WorldBuilder.Build(CsvReader.ReadFile(csv), settings, out var report);
            GameLog.Close();
            var clubs = world.SuperLigClubs.Where(c => !c.IsHuman && c.PlayerIds.Count >= 14).ToList();
            var byTier = new Dictionary<Tier, List<Club>>();
            foreach (var t in new[] { Tier.Top, Tier.Mid, Tier.Low }) byTier[t] = clubs.Where(c => c.Tier == t).ToList();
            Console.WriteLine($"Kulüpler: " + string.Join(" · ", new[] { Tier.Top, Tier.Mid, Tier.Low }.Select(t => $"{t} {byTier[t].Count} ({string.Join(", ", byTier[t].Select(c => $"{c.Name} {c.Best11(world):0.0}"))})")));
            var engine = new MatchSim(world); var swm = System.Diagnostics.Stopwatch.StartNew(); int played = 0;
            var rng = new Random(seed * 31 + 1);

            MatchTeamInput Team(Club c, bool home, TacticStyle style = TacticStyle.ControlPossession, Mentality ment = Mentality.Balanced)
                => new MatchTeamInput { Club = c, Name = c.Name, Home = home, Crowd = 1.0, Lineup = Lineup.AutoPick(world, c), Tactic = new Tactic { Style = style, Mentality = ment, Familiarity = 100 } };

            // 1) Kademe eşleşmeleri (ev sahibi ilk kademe)
            Console.WriteLine();
            Console.WriteLine($"KADEME EŞLEŞMELERİ (ev sahibi = ilk; {n} maç, Control Possession / Balanced, Quick Pick):");
            foreach (var (ta, tb) in new[] { (Tier.Top, Tier.Top), (Tier.Mid, Tier.Mid), (Tier.Low, Tier.Low), (Tier.Top, Tier.Mid), (Tier.Top, Tier.Low), (Tier.Mid, Tier.Low), (Tier.Low, Tier.Top) })
            {
                if (byTier[ta].Count == 0 || byTier[tb].Count == 0) continue;
                var agg = new Agg();
                for (int i = 0; i < n; i++)
                {
                    var a = byTier[ta][rng.Next(byTier[ta].Count)]; var b = byTier[tb][rng.Next(byTier[tb].Count)];
                    if (a == b && byTier[tb].Count > 1) { do b = byTier[tb][rng.Next(byTier[tb].Count)]; while (b == a); }
                    agg.Add(engine.Play(Team(a, true), Team(b, false), rng.Next())); { var ps0 = engine.PassStats(0); var ps1 = engine.PassStats(1); agg.PassA += ps0.passes + ps1.passes; agg.PassOk += ps0.ok + ps1.ok; played++; }
                }
                Console.WriteLine($"  {ta,-3} v {tb,-3}: {agg.Line()}");
            }

            // 2) Ev sahibi avantajı ve rastgelelik: aynı kulüp kendine karşı
            Console.WriteLine();
            var same = byTier[Tier.Mid].Count > 0 ? byTier[Tier.Mid][0] : clubs[0];
            var eq = new Agg();
            for (int i = 0; i < n; i++) eq.Add(engine.Play(Team(same, true), Team(same, false), rng.Next())); { var ps0 = engine.PassStats(0); var ps1 = engine.PassStats(1); eq.PassA += ps0.passes + ps1.passes; eq.PassOk += ps0.ok + ps1.ok; played++; }
            Console.WriteLine($"EŞİT TAKIMLAR ({same.Name} v kendisi, {n} maç): {eq.Line()}");
            Console.WriteLine("  skor dağılımı: " + string.Join(" · ", eq.Scores.OrderByDescending(k => k.Value).Take(10).Select(k => $"{k.Key} %{100.0 * k.Value / eq.N:0}")));
            var neutral = new Agg();
            for (int i = 0; i < n; i++) { var h = Team(same, true); h.Crowd = 0; h.Home = false; neutral.Add(engine.Play(h, Team(same, false), rng.Next())); { var ps0 = engine.PassStats(0); var ps1 = engine.PassStats(1); neutral.PassA += ps0.passes + ps1.passes; neutral.PassOk += ps0.ok + ps1.ok; played++; } }
            Console.WriteLine($"  tarafsız saha (ev çarpanı yok): W/D/L %{100.0 * neutral.W / neutral.N:0}/{100.0 * neutral.D / neutral.N:0}/{100.0 * neutral.L / neutral.N:0}, gol {neutral.GA / neutral.N:0.00}–{neutral.GB / neutral.N:0.00}");

            // 3) Stil matrisi (eşit takımlar, tarafsız): satır = A'nın stili, sütun = B'nin stili → A'nın kazanma yüzdesi (gol farkı)
            Console.WriteLine();
            Console.WriteLine($"STİL MATRİSİ (eşit takımlar, tarafsız saha, {n / 2} maç/hücre) — A için W-D-L % (gol A–B, top %A):");
            var styles = Tactic.Styles;
            Console.Write("  " + "".PadRight(20)); foreach (var sb in styles) Console.Write(Tactic.StyleLabel(sb).PadRight(22)); Console.WriteLine();
            foreach (var sa in styles)
            {
                Console.Write("  " + Tactic.StyleLabel(sa).PadRight(20));
                foreach (var sb in styles)
                {
                    var g = new Agg();
                    for (int i = 0; i < n / 2; i++) { var h = Team(same, false, sa); h.Crowd = 0; g.Add(engine.Play(h, Team(same, false, sb), rng.Next())); { var ps0 = engine.PassStats(0); var ps1 = engine.PassStats(1); g.PassA += ps0.passes + ps1.passes; g.PassOk += ps0.ok + ps1.ok; played++; } }
                    Console.Write($"{100.0 * g.W / g.N:0}-{100.0 * g.D / g.N:0}-{100.0 * g.L / g.N:0} {g.GA / g.N:0.0}–{g.GB / g.N:0.0} t{g.PA / g.N:0}".PadRight(22));
                }
                Console.WriteLine();
            }
            // Mentalite
            Console.WriteLine();
            Console.WriteLine("MENTALİTE (eşit takımlar, tarafsız, Control Possession):");
            foreach (var (ma, mb) in new[] { (Mentality.VeryAttacking, Mentality.Balanced), (Mentality.VeryAttacking, Mentality.VeryDefensive), (Mentality.Attacking, Mentality.Defensive), (Mentality.VeryDefensive, Mentality.Balanced) })
            {
                var g = new Agg();
                for (int i = 0; i < n / 2; i++) { var h = Team(same, false, TacticStyle.ControlPossession, ma); h.Crowd = 0; g.Add(engine.Play(h, Team(same, false, TacticStyle.ControlPossession, mb), rng.Next())); { var ps0 = engine.PassStats(0); var ps1 = engine.PassStats(1); g.PassA += ps0.passes + ps1.passes; g.PassOk += ps0.ok + ps1.ok; played++; } }
                Console.WriteLine($"  {Tactic.MentalityLabel(ma),-15} v {Tactic.MentalityLabel(mb),-15}: {g.Line()}");
            }
            // Aşinalık
            {
                var g = new Agg();
                for (int i = 0; i < n / 2; i++) { var h = Team(same, false, TacticStyle.Gegenpress); h.Crowd = 0; h.Tactic.Familiarity = 0; g.Add(engine.Play(h, Team(same, false, TacticStyle.Gegenpress), rng.Next())); { var ps0 = engine.PassStats(0); var ps1 = engine.PassStats(1); g.PassA += ps0.passes + ps1.passes; g.PassOk += ps0.ok + ps1.ok; played++; } }
                Console.WriteLine($"  Aşinalık 0 v 100 (Gegenpress): {g.Line()}");
            }

            // 4) Örnek maç: üst v alt, haylaytlar ve oyuncu puanları
            Console.WriteLine();
            var top = byTier[Tier.Top].Count > 0 ? byTier[Tier.Top][0] : clubs[0]; var low = byTier[Tier.Low].Count > 0 ? byTier[Tier.Low][0] : clubs[clubs.Count - 1];
            var rep = engine.Play(Team(top, true, TacticStyle.Gegenpress, Mentality.Attacking), Team(low, false, TacticStyle.ParkTheBus, Mentality.Defensive), 12345);
            Console.WriteLine($"ÖRNEK MAÇ: {rep.HomeName} {rep.Score} {rep.AwayName} (seed {rep.Seed}) · şut {rep.Stats[0].Shots}/{rep.Stats[1].Shots} isabet {rep.Stats[0].OnTarget}/{rep.Stats[1].OnTarget} xG {rep.Stats[0].Xg:0.00}/{rep.Stats[1].Xg:0.00} top %{rep.Stats[0].PossessionPct(rep.Stats[1]):0} korner {rep.Stats[0].Corners}/{rep.Stats[1].Corners} faul {rep.Stats[0].Fouls}/{rep.Stats[1].Fouls} · sahiplik {rep.Chains.Count}, olay {rep.Events.Count}, süre {rep.TotalSeconds / 60}'");
            foreach (var h in rep.Highlights(6))
            {
                var last = h.Events.LastOrDefault(e => e.Type == MatchEventType.Goal || e.Type == MatchEventType.Chance);
                var steps = h.Events.Where(e => e.Type == MatchEventType.Step || e.Type == MatchEventType.LongBall).Select(e => $"{Sur(world, e.PlayerId)}{(e.Success ? ">" : "x")}{Sur(world, e.OtherId)}");
                Console.WriteLine($"  {h.StartSecond / 60 + 1,2}' [{(h.Goal ? "GOL" : h.Highlight == 3 ? "BÜYÜK" : "poz")}] {(h.Team == 0 ? rep.HomeName : rep.AwayName)} {h.Events[0].Lane}{(h.Counter ? " kontra" : "")}: {string.Join(" ", steps)} → {last?.Text}");
            }
            var others = rep.Events.Where(e => e.Type == MatchEventType.YellowCard || e.Type == MatchEventType.RedCard || e.Type == MatchEventType.Injury || e.Type == MatchEventType.Substitution).ToList();
            Console.WriteLine("  olaylar: " + string.Join(" · ", others.Select(e => $"{e.MinuteText}' {e.Text}")));
            Console.WriteLine($"  süre: {played} maç, maç başına {swm.ElapsedMilliseconds / Math.Max(1, played)} ms");
            foreach (int t in new[] { 0, 1 })
                Console.WriteLine($"  puanlar {(t == 0 ? rep.HomeName : rep.AwayName)}: " + string.Join(", ", rep.Players.Where(p => p.Team == t && p.Rating > 0).OrderByDescending(p => p.Rating).Select(p => $"{Sur(world, p.PlayerId)} {p.Slot} {p.Rating:0.0}{(p.Goals > 0 ? " ⚽" + p.Goals : "")}{(p.Assists > 0 ? " A" + p.Assists : "")}")));
            // Determinizm
            var rep2 = engine.Play(Team(top, true, TacticStyle.Gegenpress, Mentality.Attacking), Team(low, false, TacticStyle.ParkTheBus, Mentality.Defensive), 12345);
            Console.WriteLine($"  determinizm: aynı seed → aynı skor {rep2.Score == rep.Score}, aynı olay sayısı {rep2.Events.Count == rep.Events.Count}, aynı xG {Math.Abs(rep2.Stats[0].Xg - rep.Stats[0].Xg) < 1e-9}");
        }

        private static string Sur(World w, int id) { var p = w.GetPlayer(id); if (p == null) return "?"; int i = p.Name.LastIndexOf(' '); return i < 0 ? p.Name : p.Name.Substring(i + 1); }
    }
}
