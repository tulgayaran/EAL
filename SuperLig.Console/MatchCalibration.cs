using System;
using System.Collections.Generic;
using System.IO;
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

        /// <summary>GOL DAĞILIMI ve HAREKET YAYILIMI — SuperLig.Console gol-dagilim [csv] [maç] [seed]: rastgele eşleşmelerde (bütün kademeler) gollerin ve şutların yer satırına göre payı
        /// (ST · AM/kanat · orta · DM/kanat bek · defans · kaleci), penaltı / kafa / uzaktan payı, kulüp başına en golcünün payı (yoğunlaşma); hareket: her oyuncunun maç boyunca x/y
        /// sapması (m), gezdiği 5×5 m hücre sayısı (≥ %0,5 zaman), yer satırına göre ortalama. Motor değişikliklerinin önce/sonra ölçüsü.</summary>
        public static void GoalDistribution(string csv, int n, int seed)
        {
            var settings = new WorldSettings { Seed = seed };
            var world = WorldBuilder.Build(CsvReader.ReadFile(csv), settings, out _);
            GameLog.Close();
            var clubs = world.SuperLigClubs.Where(c => !c.IsHuman && c.PlayerIds.Count >= 14).ToList();
            var engine = new MatchSim(world) { KeepFrames = true };
            var rng = new Random(seed * 31 + 7);
            MatchTeamInput Team(Club c, bool home) => new MatchTeamInput { Club = c, Name = c.Name, Home = home, Crowd = 1.0, Lineup = Lineup.AutoPick(world, c), Tactic = new Tactic { Style = TacticStyle.ControlPossession, Mentality = Mentality.Balanced, Familiarity = 100 } };
            string[] grp = { "ST", "AM/W", "M", "DM/WB", "DEF", "GK/?" };
            int Grp(string slot) { var sl = Lineup.Slot(slot); return sl == null ? 5 : sl.Row == 5 ? 5 : sl.Row; }
            var goals = new int[6]; var shots = new int[6]; var xg = new double[6];
            int pens = 0, headers = 0, longs = 0, total = 0, cornerGoals = 0, cutBacks = 0, oneOnOnes = 0, cornersAll = 0; var shotType = new int[8]; var shotTypeXg = new double[8];
            var byClubPlayer = new Dictionary<int, Dictionary<int, int>>(); var clubGoals = new Dictionary<int, int>();
            var bySlot = new Dictionary<string, int>();
            // hareket
            var sdX = new List<double>[6]; var sdY = new List<double>[6]; var cells = new List<double>[6]; for (int g = 0; g < 6; g++) { sdX[g] = new List<double>(); sdY[g] = new List<double>(); cells[g] = new List<double>(); }
            // Rol başına boyuna konum (takım bakışı, m): topa sahipken / değilken ortalama x ve rakip yarı sahasında geçen zaman payı — "bek hep orta çizgide" tipi sorunlar için
            string[] roleName = { "FB", "CB", "WB/DM", "CM", "W", "AM", "ST" };
            int RoleOf(PitchSlot sl) => sl.Row == 4 ? (sl.Col == 0 || sl.Col == 4 ? 0 : 1) : sl.Row == 3 ? 2 : sl.Row == 2 ? 3 : sl.Row == 1 ? (sl.Col == 0 || sl.Col == 4 ? 4 : 5) : 6;
            var posSum = new double[7, 2]; var posN = new int[7, 2]; var oppHalf = new int[7, 2];
            var binSum = new double[7, 11]; var binN = new int[7, 11]; var binT = new double[7, 11]; var binTN = new int[7, 11]; var binD = new double[7, 11]; var binDN = new int[7, 11]; var ballD = new int[11];   // topa sahipken: topun x'ine (10 m'lik dilim) göre rolün ortalama x'i
            var lagSum = new double[7]; var lagN = new int[7]; var heat = new long[7, 21, 14]; var fbHist = new long[3, 11];   // bek x dağılımı (10 m): hücumda / savunmada / top boşta-uçarken   // rol ısı haritası (takım bakışı, 5 m hücre) — SUPERLIG_HEAT_DIR verilirse CSV yazılır   // topa sahipken, top 60 m'den ilerideyken hedef x − yer x (takım bakışı): hedef mi geride, oyuncu mu yetişemiyor
            double sumG = 0; int matches = 0;
            for (int i = 0; i < n; i++)
            {
                var a = clubs[rng.Next(clubs.Count)]; Club b; do b = clubs[rng.Next(clubs.Count)]; while (b == a);
                var r = engine.Play(Team(a, true), Team(b, false), rng.Next()); matches++; sumG += r.HomeGoals + r.AwayGoals;
                var slotOf = r.Players.ToDictionary(pm => pm.PlayerId, pm => pm.Slot);
                int corners = r.Stats[0].Corners + r.Stats[1].Corners; cornersAll += corners;
                foreach (var e in r.Events)
                {
                    if (e.Type == MatchEventType.Substitution && e.PlayerId >= 0 && e.OtherId >= 0 && slotOf.TryGetValue(e.OtherId, out var outSlot)) slotOf[e.PlayerId] = outSlot;   // yedek, çıkanın yerini alır (gol o yere yazılır)
                    if (e.Type == MatchEventType.Goal)
                    {
                        string sl = slotOf.TryGetValue(e.PlayerId, out var s0) ? s0 : "-"; int g = Grp(sl); goals[g]++; total++;
                        bySlot[sl] = bySlot.TryGetValue(sl, out var c0) ? c0 + 1 : 0 + 1;
                        if (e.Chance == ChanceType.Penalty) pens++; if (e.Chance == ChanceType.Header) headers++; if (e.Chance == ChanceType.LongShot) longs++; if (e.Chance == ChanceType.Corner) cornerGoals++; if (e.Chance == ChanceType.CutBack) cutBacks++; if (e.Chance == ChanceType.OneOnOne) oneOnOnes++;
                        int clubId = e.Team == 0 ? a.Id : b.Id;
                        if (!byClubPlayer.TryGetValue(clubId, out var d)) byClubPlayer[clubId] = d = new Dictionary<int, int>();
                        d[e.PlayerId] = d.TryGetValue(e.PlayerId, out var c1) ? c1 + 1 : 1; clubGoals[clubId] = clubGoals.TryGetValue(clubId, out var c2) ? c2 + 1 : 1;
                    }
                    else if (e.Type == MatchEventType.Chance && e.PlayerId >= 0) { string sl = slotOf.TryGetValue(e.PlayerId, out var s1) ? s1 : "-"; int g = Grp(sl); shots[g]++; xg[g] += e.Xg; shotType[(int)e.Chance]++; shotTypeXg[(int)e.Chance] += e.Xg; }
                }
                // hareket: ilk 11 (maç boyu sahada kalanlar), kare kare
                var fr = engine.Frames; if (fr.Count > 100)
                {
                    for (int k = 0; k < r.Players.Count; k++)
                    {
                        var pm = r.Players[k]; if (!pm.Started || pm.OffSecond >= 0 || Lineup.Slot(pm.Slot) == null) continue;
                        int g = Grp(pm.Slot); if (g == 5) continue;
                        double sx = 0, sy = 0, sxx = 0, syy = 0; int cnt = 0; var cellCount = new Dictionary<int, int>();
                        int role = RoleOf(Lineup.Slot(pm.Slot)); var teamOf = r.Players.ToDictionary(q => q.PlayerId, q => q.Team);
                        foreach (var f in fr)
                        {
                            if (f.Dead) continue; float x = f.X[k], y = f.Y[k]; if (x < 0) continue; sx += x; sy += y; sxx += x * x; syy += y * y; cnt++; int cell = (int)(x / 5) * 100 + (int)(y / 5); cellCount[cell] = cellCount.TryGetValue(cell, out var cc) ? cc + 1 : 1;
                            double tx = pm.Team == 0 ? x : 105 - x; int pid = f.Holder >= 0 ? f.Holder : f.Receiver >= 0 ? f.Receiver : f.Kicker; int poss = pid >= 0 && teamOf.TryGetValue(pid, out var ht) ? (ht == pm.Team ? 0 : 1) : -1;   // pas havadayken sahiplik pası atan / alacak olanın takımında
                            { double tyv = pm.Team == 0 ? y : 68 - y; heat[role, Math.Max(0, Math.Min(20, (int)(tx / 5))), Math.Max(0, Math.Min(13, (int)(tyv / 5)))]++; }
                            if (poss >= 0) { posSum[role, poss] += tx; posN[role, poss]++; if (tx > 52.5) oppHalf[role, poss]++; }
                            if (role == 0) fbHist[poss < 0 ? 2 : poss, Math.Max(0, Math.Min(10, (int)(tx / 10)))]++;
                            if (poss == 1) { double bxT = pm.Team == 0 ? f.BallX : 105 - f.BallX; int bin = Math.Max(0, Math.Min(10, (int)(bxT / 10))); binD[role, bin] += tx; binDN[role, bin]++; if (role == 0) ballD[bin]++; }
                            if (poss == 0) { double bxT = pm.Team == 0 ? f.BallX : 105 - f.BallX; int bin = Math.Max(0, Math.Min(10, (int)(bxT / 10))); binSum[role, bin] += tx; binN[role, bin]++; if (f.TX != null) { binT[role, bin] += pm.Team == 0 ? f.TX[k] : 105 - f.TX[k]; binTN[role, bin]++; } if (bxT > 60 && f.TX != null) { double ttx = pm.Team == 0 ? f.TX[k] : 105 - f.TX[k]; lagSum[role] += ttx - tx; lagN[role]++; } }
                        }
                        if (cnt < 100) continue;
                        double mx = sx / cnt, my = sy / cnt; sdX[g].Add(Math.Sqrt(Math.Max(0, sxx / cnt - mx * mx))); sdY[g].Add(Math.Sqrt(Math.Max(0, syy / cnt - my * my)));
                        cells[g].Add(cellCount.Count(kv => kv.Value >= cnt * 0.005));
                    }
                }
            }
            var heatDir = Environment.GetEnvironmentVariable("SUPERLIG_HEAT_DIR");
            if (!string.IsNullOrEmpty(heatDir)) for (int ro = 0; ro < 7; ro++) File.WriteAllLines(Path.Combine(heatDir, $"heat_{roleName[ro].Replace('/', '-')}.csv"), Enumerable.Range(0, 14).Select(yy => string.Join(",", Enumerable.Range(0, 21).Select(xx => heat[ro, xx, yy].ToString()))));
            Console.WriteLine($"GOL DAĞILIMI ({matches} maç, {total} gol, maç başına {sumG / Math.Max(1, matches):0.00}):");
            Console.WriteLine("  grup     gol    pay   şut   pay   xG/şut");
            for (int g = 0; g < 6; g++) Console.WriteLine($"  {grp[g],-7} {goals[g],4}  %{100.0 * goals[g] / Math.Max(1, total),4:0}  {shots[g],5}  %{100.0 * shots[g] / Math.Max(1, shots.Sum()),4:0}   {(shots[g] > 0 ? xg[g] / shots[g] : 0):0.000}");
            Console.WriteLine($"  tür: penaltı %{100.0 * pens / Math.Max(1, total):0} · kafa (açık oyun) %{100.0 * headers / Math.Max(1, total):0} · korner %{100.0 * cornerGoals / Math.Max(1, total):0} (korner {(double)cornersAll / Math.Max(1, matches):0.0}/maç → gol %{100.0 * cornerGoals / Math.Max(1, cornersAll):0.0}) · kesme pası %{100.0 * cutBacks / Math.Max(1, total):0} · bire bir %{100.0 * oneOnOnes / Math.Max(1, total):0} · uzaktan %{100.0 * longs / Math.Max(1, total):0}");
            Console.WriteLine("  şut türleri (sayı · xG/şut): " + string.Join(" · ", Enumerable.Range(0, 8).Where(k => shotType[k] > 0).Select(k => $"{(ChanceType)k} {shotType[k]} ({shotTypeXg[k] / shotType[k]:0.000})")));
            Console.WriteLine("  yere göre: " + string.Join(" · ", bySlot.OrderByDescending(kv => kv.Value).Take(14).Select(kv => $"{kv.Key} {kv.Value}")));
            // yoğunlaşma: kulüp başına en golcünün payı (≥ 8 gol atan kulüpler)
            var conc = byClubPlayer.Where(kv => clubGoals[kv.Key] >= 8).Select(kv => (club: world.GetClub(kv.Key), top: kv.Value.OrderByDescending(x => x.Value).First(), tot: clubGoals[kv.Key], scorers: kv.Value.Count)).ToList();
            Console.WriteLine($"  en golcünün kulüp gollerindeki payı: ortalama %{(conc.Count > 0 ? conc.Average(c => 100.0 * c.top.Value / c.tot) : 0):0} · gol atan oyuncu sayısı ort. {(conc.Count > 0 ? conc.Average(c => c.scorers) : 0):0.0} · " + string.Join(" · ", conc.OrderByDescending(c => (double)c.top.Value / c.tot).Take(5).Select(c => $"{c.club.ShortName} {Sur(world, c.top.Key)} {c.top.Value}/{c.tot}")));
            Console.WriteLine($"HAREKET YAYILIMI (ilk 11, maç boyu; m) — serbest hareket uygulanan oyuncu-adım payı %{100.0 * MatchSim.DbgDriftOn / Math.Max(1, MatchSim.DbgDriftAll):0}:");
            Console.WriteLine("  grup     sd x   sd y   hücre(5×5, ≥%0,5)");
            for (int g = 0; g < 5; g++) if (sdX[g].Count > 0) Console.WriteLine($"  {grp[g],-7} {sdX[g].Average(),5:0.0}  {sdY[g].Average(),5:0.0}   {cells[g].Average(),5:0.0}");
            Console.WriteLine("  rol      topa sahipken: ort. x  rakip yarı %   ·  savunmada: ort. x  rakip yarı %   (takım bakışı; kendi kale 0, rakip kale 105)");
            for (int ro = 0; ro < 7; ro++) if (posN[ro, 0] > 0) Console.WriteLine($"  {roleName[ro],-7} {posSum[ro, 0] / posN[ro, 0],22:0.0}  {100.0 * oppHalf[ro, 0] / posN[ro, 0],10:0}%   ·  {posSum[ro, 1] / Math.Max(1, posN[ro, 1]),10:0.0}  {100.0 * oppHalf[ro, 1] / Math.Max(1, posN[ro, 1]),10:0}%");
            Console.WriteLine("  topa sahipken topun x'ine göre rolün ort. x'i (top 0-10 · 10-20 · … · 90-100 m):");
            for (int ro = 0; ro < 7; ro++) if (posN[ro, 0] > 0)
            {
                Console.WriteLine($"  {roleName[ro],-7} " + string.Join(" ", Enumerable.Range(0, 10).Select(b => binN[ro, b] > 0 ? $"{binSum[ro, b] / binN[ro, b],5:0}" : "    -")) + $"   hedef − yer (top 60 m+): {(lagN[ro] > 0 ? lagSum[ro] / lagN[ro] : 0):+0.0;-0.0} m");
                Console.WriteLine($"   hedef  " + string.Join(" ", Enumerable.Range(0, 10).Select(b => binTN[ro, b] > 0 ? $"{binT[ro, b] / binTN[ro, b],5:0}" : "    -")));
            }
            Console.WriteLine("  savunmada topun x'ine göre rolün ort. x'i:");
            for (int ro = 0; ro < 7; ro++) if (posN[ro, 1] > 0) Console.WriteLine($"  {roleName[ro],-7} " + string.Join(" ", Enumerable.Range(0, 10).Select(b => binDN[ro, b] > 0 ? $"{binD[ro, b] / binDN[ro, b],5:0}" : "    -")));
            { double tt = ballD.Sum(); Console.WriteLine($"  top %   " + string.Join(" ", Enumerable.Range(0, 10).Select(b => $"{100.0 * ballD[b] / Math.Max(1, tt),5:0}"))); }
            for (int ph = 0; ph < 3; ph++) { double tt = Enumerable.Range(0, 11).Sum(b => fbHist[ph, b]); Console.WriteLine($"  bek x dağılımı ({(ph == 0 ? "hücumda" : ph == 1 ? "savunmada" : "top boşta")}, %{100 * tt / Math.Max(1, Enumerable.Range(0, 3).Sum(q => Enumerable.Range(0, 11).Sum(b => fbHist[q, b]))):0} zaman): " + string.Join(" ", Enumerable.Range(0, 10).Select(b => $"{100.0 * fbHist[ph, b] / Math.Max(1, tt),4:0}"))); }
            { int tot = Enumerable.Range(0, 10).Sum(b => binN[0, b]); if (tot > 0) Console.WriteLine($"  top %   " + string.Join(" ", Enumerable.Range(0, 10).Select(b => $"{100.0 * binN[0, b] / tot,5:0}")) + $"   (topa sahipken topun bulunduğu dilim payı; ort. x {Enumerable.Range(0, 10).Sum(b => binN[0, b] * (b * 10 + 5.0)) / tot:0.0} m)"); }
        }

        private static string Sur(World w, int id) { var p = w.GetPlayer(id); if (p == null) return "?"; int i = p.Name.LastIndexOf(' '); return i < 0 ? p.Name : p.Name.Substring(i + 1); }
    }
}
