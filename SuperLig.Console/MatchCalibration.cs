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
            public int N, W, D, L; public double GA, GB, SA, SB, TA, TB, XA, XB, PA, CA, CB, FA, YA, RA, BA, BB, InjA, LongA, CntA, OffA, NoGoalA;   // OffA: ofsayt düdüğü (iki takım toplamı); NoGoalA: ofsayttan iptal edilen gol
            public Dictionary<string, int> Scores = new Dictionary<string, int>(); public double PassA, PassOk;
            public double Icpt, Tck, TckWon;   // pas kesme, ikili mücadele (iki takım toplamı)
            public double[] ChN = new double[8], ChX = new double[8]; public long[] Ic0;   // pozisyon türüne göre şut ve xG; kesme kaynağı sayaçlarının küme başındaki değeri
            public double[,] Zone = new double[6, 5]; public double Pens;   // şut bölgesi (0 altıpas < 6 m · 1 yakın 6–11 · 2 ceza sahası 11–16,5 · 3 yay 16,5–20 · 4 uzak 20–25 · 5 çok uzak 25+) × sonuç (ShotOutcome); penaltı ayrı
            public long[] Fl = new long[6]; public double OppAtCtrl; public long OppAtCtrlN;   // yerden pasın sonu: 0 kontrol · 3 kesildi · 4 boşa · diğer; kontrol anında en yakın rakibin uzaklığı
            public void Add(MatchReport r)
            {
                N++; if (r.HomeGoals > r.AwayGoals) W++; else if (r.HomeGoals == r.AwayGoals) D++; else L++;
                GA += r.HomeGoals; GB += r.AwayGoals; SA += r.Stats[0].Shots; SB += r.Stats[1].Shots; TA += r.Stats[0].OnTarget; TB += r.Stats[1].OnTarget;
                XA += r.Stats[0].Xg; XB += r.Stats[1].Xg; PA += r.Stats[0].PossessionPct(r.Stats[1]); CA += r.Stats[0].Corners; CB += r.Stats[1].Corners;
                FA += r.Stats[0].Fouls + r.Stats[1].Fouls; YA += r.Stats[0].Yellows + r.Stats[1].Yellows; RA += r.Stats[0].Reds + r.Stats[1].Reds;
                BA += r.Stats[0].BigChances; BB += r.Stats[1].BigChances; OffA += r.Stats[0].Offsides + r.Stats[1].Offsides; NoGoalA += r.Events.Count(e => e.Type == MatchEventType.Offside && e.Success); InjA += r.Players.Count(p => p.Injury != null); LongA += r.Stats[0].LongBalls; CntA += r.Stats[0].Counters;
                string k = $"{r.HomeGoals}-{r.AwayGoals}"; Scores[k] = Scores.TryGetValue(k, out var c) ? c + 1 : 1;
                foreach (var e in r.Events) if (e.Type == MatchEventType.Chance || e.Type == MatchEventType.Goal)
                {
                    ChN[(int)e.Chance]++; ChX[(int)e.Chance] += e.Xg;
                    if (e.Chance == ChanceType.Penalty) { Pens++; continue; }
                    if (e.Type == MatchEventType.Chance && e.Outcome == ShotOutcome.Goal) continue;   // ofsayttan iptal edilen gol: şut sayılmadı
                    Zone[e.Dist < 6 ? 0 : e.Dist < 11 ? 1 : e.Dist < 16.5 ? 2 : e.Dist < 20 ? 3 : e.Dist < 25 ? 4 : 5, (int)e.Outcome]++;
                }
                Icpt += r.Stats[0].Interceptions + r.Stats[1].Interceptions; Tck += r.Stats[0].Tackles + r.Stats[1].Tackles; TckWon += r.Stats[0].TacklesWon + r.Stats[1].TacklesWon;
            }
            /// <summary>Pozisyon türleri (maç başına şut / xG) ve kesmenin kaynağı (maç başına).</summary>
            public string Chances()
            {
                string[] nm = { "kafa", "bire bir", "kesme pası", "ceza sahası", "uzaktan", "penaltı", "frikik", "korner" };
                var ic = MatchSim.DbgIcpt; long I(int k) => ic[k] - (Ic0 == null ? 0 : Ic0[k]);
                return "pozisyon (şut / xG): " + string.Join(" · ", Enumerable.Range(0, 8).Select(k => $"{nm[k]} {ChN[k] / N:0.0}/{ChX[k] / N:0.00}"))
                    + $"\n             kesme kaynağı: gövde {I(0) / (double)N:0.0} · uzanarak {I(1) / (double)N:0.0} · son uzanış {I(2) / (double)N:0.0} · varışta ayağına {I(3) / (double)N:0.0} · varışta en yakın {I(4) / (double)N:0.0} · uzanma denemesi {I(5) / (double)N:0.0} (pası okuyan {I(6) / (double)N:0.0}, kestiği {I(7) / (double)N:0.0})";
            }
            /// <summary>Şutların bölgelere ve sonuçlara dağılımı (penaltı hariç): bölge başına maç başı şut ve gol / kurtarış / blok / dışarı (direk dâhil) yüzdeleri; altta toplam isabet, blok, dışarı payları ve
            /// dışarı giden şutların ne kadarının ceza sahası dışından (16,5 m+) atıldığı.</summary>
            public string Zones()
            {
                string[] zn = { "altıpas <6", "yakın 6–11", "c.sahası 11–16,5", "yay 16,5–20", "uzak 20–25", "çok uzak 25+" };
                var parts = new List<string>(); double tot = 0, on = 0, bl = 0, off = 0, offOut = 0, offFar = 0, outN = 0, farN = 0;
                for (int z = 0; z < 6; z++)
                {
                    double g = Zone[z, (int)ShotOutcome.Goal], sv = Zone[z, (int)ShotOutcome.Saved], b = Zone[z, (int)ShotOutcome.Blocked], m = Zone[z, (int)ShotOutcome.Missed] + Zone[z, (int)ShotOutcome.Post], n = g + sv + b + m;
                    tot += n; on += g + sv; bl += b; off += m; if (z >= 3) { offOut += m; outN += n; } if (z >= 4) { offFar += m; farN += n; }
                    parts.Add($"{zn[z]} {n / N:0.0} (%{(n > 0 ? 100 * g / n : 0):0}/{(n > 0 ? 100 * sv / n : 0):0}/{(n > 0 ? 100 * b / n : 0):0}/{(n > 0 ? 100 * m / n : 0):0})");
                }
                return "şut bölgesi (maç başı; gol/kurtarış/blok/dışarı %): " + string.Join(" · ", parts)
                    + $"\n             toplam {tot / N:0.0} + penaltı {Pens / N:0.00}: isabet %{100 * on / Math.Max(1, tot):0} ({on / N:0.0}) · blok %{100 * bl / Math.Max(1, tot):0} · dışarı %{100 * off / Math.Max(1, tot):0} ({off / N:0.0}) — dışarı gidenlerin %{100 * offOut / Math.Max(1, off):0}'i 16,5 m+, %{100 * offFar / Math.Max(1, off):0}'i 20 m+ · şut payı 16,5 m+ %{100 * outN / Math.Max(1, tot):0}, 20 m+ %{100 * farN / Math.Max(1, tot):0} · altıpastan dışarı {(Zone[0, (int)ShotOutcome.Missed] + Zone[0, (int)ShotOutcome.Post]) / N:0.00}/maç, 11 m içinden dışarı {(Zone[0, (int)ShotOutcome.Missed] + Zone[0, (int)ShotOutcome.Post] + Zone[1, (int)ShotOutcome.Missed] + Zone[1, (int)ShotOutcome.Post]) / N:0.00}/maç";
            }
            /// <summary>Savunma satırı: pas kesme, yerden pasın sonu, kontrol anında rakip uzaklığı, şutun gole dönüşü.</summary>
            public string Defence()
            {
                double fl = Math.Max(1, Fl.Sum()), sh = Math.Max(1, SA + SB), ot = Math.Max(1, TA + TB), xg = Math.Max(0.01, XA + XB);
                return $"pas kesme {Icpt / N:0.0} · yerden pas {fl / N:0}: kontrol %{100 * Fl[0] / fl:0.0} kesildi %{100 * Fl[3] / fl:0.0} boşa %{100 * Fl[4] / fl:0.0} · kontrolde rakip {OppAtCtrl / Math.Max(1, OppAtCtrlN):0.00} m · müdahale {Tck / N:0.0} (kazanılan %{100 * TckWon / Math.Max(1, Tck):0}) · gol/şut %{100 * (GA + GB) / sh:0.0} gol/isabet %{100 * (GA + GB) / ot:0.0} gol/xG {(GA + GB) / xg:0.00}";
            }
            public string Line() => $"G {GA / N:0.00}–{GB / N:0.00} · pas {PassA / N / 2:0} (%{(PassA > 0 ? 100 * PassOk / PassA : 0):0}) · W/D/L %{100.0 * W / N:0}/{100.0 * D / N:0}/{100.0 * L / N:0} · şut {SA / N:0.0}–{SB / N:0.0} (isabet {TA / N:0.0}–{TB / N:0.0}) · xG {XA / N:0.00}–{XB / N:0.00} · top %{PA / N:0} · büyük poz. {BA / N:0.0}–{BB / N:0.0} · korner {CA / N:0.0}–{CB / N:0.0} · faul {FA / N:0.0} sarı {YA / N:0.00} kırmızı {RA / N:0.000} · sakatlık {InjA / N:0.00} · ofsayt {OffA / N:0.00} (gol iptal {NoGoalA / N:0.000}) · uzun top {LongA / N:0.0} kontra {CntA / N:0.0}";
        }

        public static void Run(string csv, int n, int seed, bool quick = false)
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
            if (quick) MatchSim.Diag = true;   // kesme kaynağı sayaçları
            Agg cur = null;   // yerden pasın sonu o an ölçülen kümeye yazılır
            engine.OnFlightEnd = (lofted, dist, row, dr, dopp, code, kind, x0, x1, y1, y0) =>
            {
                if (cur == null || lofted || kind == 1) return;
                cur.Fl[code >= 0 && code < 5 ? code : 5]++;
                if (code == 0 && dopp >= 0 && dopp < 50) { cur.OppAtCtrl += dopp; cur.OppAtCtrlN++; }
            };

            MatchTeamInput Team(Club c, bool home, TacticStyle style = TacticStyle.ControlPossession, Mentality ment = Mentality.Balanced)
                => new MatchTeamInput { Club = c, Name = c.Name, Home = home, Crowd = 1.0, Lineup = Lineup.AutoPick(world, c), Tactic = new Tactic { Style = style, Mentality = ment, Familiarity = 100 } };

            // 1) Kademe eşleşmeleri (ev sahibi ilk kademe)
            Console.WriteLine();
            Console.WriteLine($"KADEME EŞLEŞMELERİ (ev sahibi = ilk; {n} maç, Control Possession / Balanced, Quick Pick):");
            foreach (var (ta, tb) in new[] { (Tier.Top, Tier.Top), (Tier.Mid, Tier.Mid), (Tier.Low, Tier.Low), (Tier.Top, Tier.Mid), (Tier.Top, Tier.Low), (Tier.Mid, Tier.Low), (Tier.Low, Tier.Top) })
            {
                if (byTier[ta].Count == 0 || byTier[tb].Count == 0) continue;
                var agg = new Agg { Ic0 = (long[])MatchSim.DbgIcpt.Clone() }; cur = agg;
                for (int i = 0; i < n; i++)
                {
                    var a = byTier[ta][rng.Next(byTier[ta].Count)]; var b = byTier[tb][rng.Next(byTier[tb].Count)];
                    if (a == b && byTier[tb].Count > 1) { do b = byTier[tb][rng.Next(byTier[tb].Count)]; while (b == a); }
                    agg.Add(engine.Play(Team(a, true), Team(b, false), rng.Next())); { var ps0 = engine.PassStats(0); var ps1 = engine.PassStats(1); agg.PassA += ps0.passes + ps1.passes; agg.PassOk += ps0.ok + ps1.ok; played++; }
                }
                Console.WriteLine($"  {ta,-3} v {tb,-3}: {agg.Line()}");
                Console.WriteLine($"             {agg.Defence()}"); Console.WriteLine($"             {agg.Chances()}"); Console.WriteLine($"             {agg.Zones()}");
            }

            // 2) Ev sahibi avantajı ve rastgelelik: aynı kulüp kendine karşı
            Console.WriteLine();
            var same = byTier[Tier.Mid].Count > 0 ? byTier[Tier.Mid][0] : clubs[0];
            var eq = new Agg { Ic0 = (long[])MatchSim.DbgIcpt.Clone() }; cur = eq;
            for (int i = 0; i < n; i++) { eq.Add(engine.Play(Team(same, true), Team(same, false), rng.Next())); var ps0 = engine.PassStats(0); var ps1 = engine.PassStats(1); eq.PassA += ps0.passes + ps1.passes; eq.PassOk += ps0.ok + ps1.ok; played++; }
            Console.WriteLine($"EŞİT TAKIMLAR ({same.Name} v kendisi, {n} maç): {eq.Line()}");
            Console.WriteLine($"             {eq.Defence()}"); Console.WriteLine($"             {eq.Chances()}"); Console.WriteLine($"             {eq.Zones()}");
            Console.WriteLine("  skor dağılımı: " + string.Join(" · ", eq.Scores.OrderByDescending(k => k.Value).Take(10).Select(k => $"{k.Key} %{100.0 * k.Value / eq.N:0}")));
            var neutral = new Agg(); cur = neutral;
            for (int i = 0; i < n; i++) { var h = Team(same, true); h.Crowd = 0; h.Home = false; neutral.Add(engine.Play(h, Team(same, false), rng.Next())); { var ps0 = engine.PassStats(0); var ps1 = engine.PassStats(1); neutral.PassA += ps0.passes + ps1.passes; neutral.PassOk += ps0.ok + ps1.ok; played++; } }
            Console.WriteLine($"  tarafsız saha (ev çarpanı yok): W/D/L %{100.0 * neutral.W / neutral.N:0}/{100.0 * neutral.D / neutral.N:0}/{100.0 * neutral.L / neutral.N:0}, gol {neutral.GA / neutral.N:0.00}–{neutral.GB / neutral.N:0.00}");

            cur = null;
            if (quick) { Console.WriteLine($"  süre: {played} maç, maç başına {swm.ElapsedMilliseconds / Math.Max(1, played)} ms"); return; }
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
        /// <summary>Sezon simülasyonu: lig kulüpleri (insan yok) çift devreli lig oynar, yapay zekâ taktikleriyle (AiTactics.Prepare); sezon sonu tablo (gol attı / yedi / puan), 100 ve 90 golü geçen takım sayısı,
        /// gol kralı listesi, bir oyuncunun maçta attığı en çok gol, hat-trick / 4+ gol sayısı, maç başına gol. "4–5 takım 100 golü geçiyor, yıldız forvet maçta 5 gol atıyor" raporunu ölçmek için.</summary>
        public static void SeasonSim(string csv, int seasons, int seed)
        {
            MatchSim.Diag = true;   // ölçüm sayaçları (kanat / forvet şut dökümü)
            var settings = new WorldSettings { Seed = seed };
            var world = WorldBuilder.Build(CsvReader.ReadFile(csv), settings, out _);
            GameLog.Close();
            var clubs = world.SuperLigClubs.Where(c => !c.IsHuman && c.PlayerIds.Count >= 14).ToList();
            Console.WriteLine($"SEZON SİMÜLASYONU: {clubs.Count} kulüp, {seasons} sezon, seed {seed}");
            for (int sn = 0; sn < seasons; sn++)
            {
                world.Calendar.Season = sn + 1;   // yapay zekâ stil zarı sezon başına (AiTactics.BaseStyle)
                string Lb(TacticStyle st) => st switch { TacticStyle.Gegenpress => "GP", TacticStyle.ControlPossession => "CP", TacticStyle.WingPlay => "WP", TacticStyle.CounterAttack => "CA", _ => "PB" };
                Console.WriteLine($"  yapay zekâ stilleri: {string.Join(", ", clubs.Select(c => $"{c.Name.Substring(0, Math.Min(3, c.Name.Length))} {Lb(AiTactics.BaseStyle(world, c))}"))}");
                var fixtures = new List<(Club h, Club a)>();
                foreach (var h in clubs) foreach (var a in clubs) if (h != a) fixtures.Add((h, a));
                var inputs = new List<(MatchTeamInput h, MatchTeamInput a, int seed)>();
                int useOwn = 0, useCa = 0, usePb = 0;   // bağlama göre stil kullanımı: kendi stili / kontraya dönüş / otobüs (puan tablosu payı bu araçta 0: maçlar birlikte kurulur)
                void Use(Club c, Tactic t0) { var own = AiTactics.BaseStyle(world, c); if (t0.Style == own) useOwn++; else if (t0.Style == TacticStyle.ParkTheBus) usePb++; else useCa++; }
                foreach (var (h, a) in fixtures)
                {
                    var ctxH = new AiTactics.Context { Home = true, Date = world.Calendar.Today, OpponentStyle = AiTactics.BaseStyle(world, a) }; var ctxA = new AiTactics.Context { Home = false, Date = world.Calendar.Today, OpponentStyle = AiTactics.BaseStyle(world, h) };
                    AiTactics.Prepare(world, h, a, null, ctxH); var th = h.Tactics[0]; var luH = th.Lineup; var tacH = new Tactic { Style = th.Style, Mentality = th.Mentality, Familiarity = th.Familiarity, Instr = th.InstrCopy() }; Use(h, th);
                    AiTactics.Prepare(world, a, h, null, ctxA); var ta = a.Tactics[0]; var luA = ta.Lineup; var tacA = new Tactic { Style = ta.Style, Mentality = ta.Mentality, Familiarity = ta.Familiarity, Instr = ta.InstrCopy() }; Use(a, ta);
                    inputs.Add((new MatchTeamInput { Club = h, Name = h.Name, Home = true, Crowd = 1.0, Lineup = luH, Tactic = tacH, StyleFamiliarity = AiTactics.StyleFamiliarityOf(h), AiProfile = AiTactics.ProfileOf(world, h) }, new MatchTeamInput { Club = a, Name = a.Name, Home = false, Crowd = 1.0, Lineup = luA, Tactic = tacA, StyleFamiliarity = AiTactics.StyleFamiliarityOf(a), AiProfile = AiTactics.ProfileOf(world, a) }, unchecked(seed * 7919 + sn * 100003 + inputs.Count * 131)));
                }
                var reps = new MatchReport[inputs.Count];
                System.Threading.Tasks.Parallel.For(0, inputs.Count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount) }, i => reps[i] = new MatchSim(world).Play(inputs[i].h, inputs[i].a, inputs[i].seed));
                var gf = clubs.ToDictionary(c => c.Id, c => 0); var ga = clubs.ToDictionary(c => c.Id, c => 0); var pts = clubs.ToDictionary(c => c.Id, c => 0);
                var scorer = new Dictionary<int, int>(); var shotsOf = new Dictionary<int, int>(); var appsOf = new Dictionary<int, int>(); int maxInMatch = 0; string maxWho = ""; int hat = 0, four = 0, totalGoals = 0;
                long teamShots = 0, teamShotsN = 0; double topShare = 0; int topShareN = 0; var rowShots = new long[6]; int stStarts = 0;
                for (int i = 0; i < inputs.Count; i++)
                {
                    var r = reps[i]; var h = inputs[i].h.Club; var a = inputs[i].a.Club;
                    gf[h.Id] += r.HomeGoals; ga[h.Id] += r.AwayGoals; gf[a.Id] += r.AwayGoals; ga[a.Id] += r.HomeGoals; totalGoals += r.HomeGoals + r.AwayGoals;
                    if (r.HomeGoals > r.AwayGoals) pts[h.Id] += 3; else if (r.HomeGoals < r.AwayGoals) pts[a.Id] += 3; else { pts[h.Id]++; pts[a.Id]++; }
                    for (int tt = 0; tt < 2; tt++) { int ts = r.Stats[tt].Shots; teamShots += ts; teamShotsN++; int mx = r.Players.Where(pm => pm.Team == tt).Select(pm => pm.Shots).DefaultIfEmpty(0).Max(); if (ts > 0) { topShare += (double)mx / ts; topShareN++; } }
                    foreach (var pm in r.Players) { var sl = Lineup.Slot(pm.Slot); rowShots[sl == null ? 5 : Math.Min(5, sl.Row)] += pm.Shots; if (sl != null && sl.Row == 0 && pm.Started) stStarts++; }
                    foreach (var pm in r.Players)
                    {
                        if (pm.Played) { shotsOf[pm.PlayerId] = (shotsOf.TryGetValue(pm.PlayerId, out var s0) ? s0 : 0) + pm.Shots; appsOf[pm.PlayerId] = (appsOf.TryGetValue(pm.PlayerId, out var a0) ? a0 : 0) + 1; }
                        if (pm.Goals <= 0) continue;
                        scorer[pm.PlayerId] = (scorer.TryGetValue(pm.PlayerId, out var g0) ? g0 : 0) + pm.Goals;
                        if (pm.Goals >= 3) hat++; if (pm.Goals >= 4) four++;
                        if (pm.Goals > maxInMatch) { maxInMatch = pm.Goals; maxWho = $"{world.GetPlayer(pm.PlayerId)?.Name} ({(pm.Team == 0 ? h.Name : a.Name)}, {r.HomeName} {r.Score} {r.AwayName})"; }
                    }
                }
                var table = clubs.OrderByDescending(c => pts[c.Id]).ThenByDescending(c => gf[c.Id] - ga[c.Id]).ToList();
                {   // penaltı ve duran top sayısı: maç başına (gerçek Premier League ≈ 0,25–0,30 penaltı / maç, ~%75–80'i gol)
                    int pen = 0, penG = 0, fk = 0, fkG = 0;
                    for (int i = 0; i < inputs.Count; i++) foreach (var e in reps[i].Events) { if (e.Type != MatchEventType.Chance && e.Type != MatchEventType.Goal) continue; if (e.Chance == ChanceType.Penalty) { pen++; if (e.Type == MatchEventType.Goal) penG++; } else if (e.Chance == ChanceType.FreeKick) { fk++; if (e.Type == MatchEventType.Goal) fkG++; } }
                    Console.WriteLine($"  penaltı {pen} ({(double)pen / inputs.Count:0.00}/maç, gol {penG}) · doğrudan serbest vuruş {fk} ({(double)fk / inputs.Count:0.00}/maç, gol {fkG})");
                }
                Console.WriteLine($"Sezon {sn + 1}: {inputs.Count} maç, maç başına {(double)totalGoals / inputs.Count:0.00} gol · 100+ gol atan {clubs.Count(c => gf[c.Id] >= 100)}, 90+ {clubs.Count(c => gf[c.Id] >= 90)}, en çok {gf.Values.Max()} · hat-trick {hat}, 4+ gol {four}, maçta en çok {maxInMatch} ({maxWho})");
                Console.WriteLine("  " + string.Join(" · ", table.Take(8).Select((c, i) => $"{i + 1}. {c.Name} {pts[c.Id]}p {gf[c.Id]}-{ga[c.Id]}")));
                { double tu = Math.Max(1, useOwn + useCa + usePb); Console.WriteLine($"  stil kullanımı (takım-maç): kendi stili %{100 * useOwn / tu:0} · kontraya dönüş %{100 * useCa / tu:0} · otobüs %{100 * usePb / tu:0}"); }
                {   // gol aralığı: aynı maçta ardışık iki gol arasındaki süre (dk) — en küçük, 3 dk altı sayısı, dağılım
                    double minGap = 999; int under3 = 0, gaps = 0; var hist = new int[6];
                    for (int i = 0; i < inputs.Count; i++) { double last = -1; foreach (var e in reps[i].Events) { if (e.Type != MatchEventType.Goal) continue; if (last >= 0) { double g = (e.Second - last) / 60.0; gaps++; if (g < minGap) minGap = g; if (g < 3) under3++; hist[Math.Min(5, (int)(g / 3))]++; } last = e.Second; } }
                        {   // yorgunluk: 90 dakika oynayan saha oyuncularının maç sonu enerjisi, maç formuna göre (MatchRatings.SharpnessTire); yorgunluk değişikliği sayısı
                            var buckets = new (string n, int lo, int hi)[] { ("<60", 0, 59), ("60–84", 60, 84), ("85+", 85, 100) };
                            var full = new List<(int sh, double en)>(); int subs = 0;
                            foreach (var rr in reps) foreach (var pm in rr.Players) { if (pm.Started && pm.Slot != "GK" && pm.OffSecond < 0 && pm.Played) { var pl = world.GetPlayer(pm.PlayerId); if (pl != null) full.Add((pl.Sharpness, pm.EnergyEnd)); } if (!pm.Started && pm.Played) subs++; }
                            if (full.Count > 0) Console.WriteLine($"  maç sonu enerji (90 dk saha oyuncusu): ort. {full.Average(f => f.en):0.0} · " + string.Join(" · ", buckets.Select(bk => { var l = full.Where(f => f.sh >= bk.lo && f.sh <= bk.hi).ToList(); return $"maç formu {bk.n}: {(l.Count == 0 ? "—" : l.Average(f => f.en).ToString("0.0"))} ({l.Count})"; })) + $" · takım-maç başına giren yedek {subs / (2.0 * reps.Length):0.00}");
                        }
                        { var dm = MatchSim.DbgMood; long tot = dm.Sum(); if (tot > 0) Console.WriteLine("  ruh hali dağılımı (30 sn örnek, oyuncu-örnek %): " + string.Join(" · ", Enumerable.Range(0, 9).Select(k => $"{Shouts.MoodLabel(k - 3)} {100.0 * dm[k] / tot:0.0}"))); }
                    Console.WriteLine($"  gol aralığı ({gaps} ardışık gol çifti): en kısa {minGap:0.0} dk, 3 dk altı {under3} · dağılım 0–3 {hist[0]} · 3–6 {hist[1]} · 6–9 {hist[2]} · 9–12 {hist[3]} · 12–15 {hist[4]} · 15+ {hist[5]}");
                }
                Console.WriteLine($"  takım başına {(double)teamShots / Math.Max(1, teamShotsN):0.0} şut / maç, en çok şut atanın payı %{100 * topShare / Math.Max(1, topShareN):0} · takım-maçta {stStarts / (double)Math.Max(1, teamShotsN):0.00} forvet, forvet başına {rowShots[0] / (double)Math.Max(1, stStarts):0.0} şut · şut dağılımı ST %{100.0 * rowShots[0] / Math.Max(1, rowShots.Sum()):0} AM/W %{100.0 * rowShots[1] / Math.Max(1, rowShots.Sum()):0} M %{100.0 * rowShots[2] / Math.Max(1, rowShots.Sum()):0} DM %{100.0 * rowShots[3] / Math.Max(1, rowShots.Sum()):0} DEF %{100.0 * rowShots[4] / Math.Max(1, rowShots.Sum()):0}");
                {   // şut xG dağılımı (takım-maç başına): <0,05 · 0,05–0,10 · 0,10–0,20 · 0,20+ ve gol payları
                    var hb = new int[4]; var hg = new int[4]; double xgAll = 0; var lowType = new Dictionary<ChanceType, int>();
                    for (int i = 0; i < inputs.Count; i++) foreach (var e in reps[i].Events) if (e.Type == MatchEventType.Chance || e.Type == MatchEventType.Goal) { int b = e.Xg < 0.05 ? 0 : e.Xg < 0.10 ? 1 : e.Xg < 0.20 ? 2 : 3; hb[b]++; if (e.Type == MatchEventType.Goal) hg[b]++; xgAll += e.Xg; if (b == 0) lowType[e.Chance] = (lowType.TryGetValue(e.Chance, out var c0) ? c0 : 0) + 1; }
                    double tm = Math.Max(1, inputs.Count * 2);
                    Console.WriteLine("  xG<0,05 şutların türleri (takım-maç başına): " + string.Join(" · ", lowType.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value / tm:0.0}")));
                    Console.WriteLine($"  şut xG dilimleri (takım-maç başına şut / gol): <0,05 {hb[0] / tm:0.0}/{hg[0] / tm:0.00} · 0,05–0,10 {hb[1] / tm:0.0}/{hg[1] / tm:0.00} · 0,10–0,20 {hb[2] / tm:0.0}/{hg[2] / tm:0.00} · 0,20+ {hb[3] / tm:0.0}/{hg[3] / tm:0.00} · toplam xG {xgAll / tm:0.00}");
                }
                {   // kanat hücumcusunun son üçlükteki kararları
                    var w = MatchSim.DbgWing; string[] zn = { "kenar", "yarı alan", "orta" }; string[] kn = { "pas", "taşıma", "şut", "bekleme", "orta", "ara pas" }; double tm2 = Math.Max(1, inputs.Count * 2);
                    var sbw = new System.Text.StringBuilder();
                    for (int z = 0; z < 3; z++) { long tot = 0; for (int k = 0; k < 6; k++) tot += w[z * 6 + k]; sbw.Append($" · {zn[z]} {tot / tm2:0.0}/maç ("); sbw.Append(string.Join(" ", Enumerable.Range(0, 6).Select(k => $"{kn[k]} %{100 * w[z * 6 + k] / Math.Max(1, tot)}"))); sbw.Append($", şut seçeneği %{100 * w[18 + z] / Math.Max(1, tot)}, baskı %{100 * w[21 + z] / Math.Max(1, tot)})"); }
                    Console.WriteLine($"  kanat hücumcusu son üçlükte (takım-maç başına karar): ceza sahası içinde {w[24] / tm2:0.0}" + sbw);
                    Console.WriteLine($"  kanat (satır ≤ 1) kararlar kenar/yarı alan/orta {w[32] / tm2:0.0}/{w[33] / tm2:0.0}/{w[34] / tm2:0.0}, şut {w[38] / tm2:0.00}/{w[39] / tm2:0.00}/{w[40] / tm2:0.00}, ort. x {w[45] / (double)Math.Max(1, w[32] + w[33] + w[34]):0.0} · kanat orta sahası (satır 2) {w[35] / tm2:0.0}/{w[36] / tm2:0.0}/{w[37] / tm2:0.0}, şut {w[41] / tm2:0.00}/{w[42] / tm2:0.00}/{w[43] / tm2:0.00}, ort. x {w[44] / (double)Math.Max(1, w[35] + w[36] + w[37]):0.0}");
                    Console.WriteLine($"  kanat şutu yeri: ort. uzaklık {w[47] / 10.0 / Math.Max(1, w[46]):0.0} m, orta çizgiye {w[48] / 10.0 / Math.Max(1, w[46]):0.0} m, blok {w[49] / 10.0 / Math.Max(1, w[46]):0.00}, markajcı 2,5 m'de %{100 * w[50] / Math.Max(1, w[46])}, ceza sahası içinde %{100 * w[52] / Math.Max(1, w[46])}, tek dokunuş %{100 * w[53] / Math.Max(1, w[46])}, ort. xG {w[51] / 1000.0 / Math.Max(1, w[46]):0.000}");
                    Console.WriteLine($"  içeri kırma: yarı alanda 78 m+ baskısız karar {w[27] / tm2:0.0}/maç, kaleye 14–26 m {w[28] / tm2:0.0}, koşul tam {w[25] / tm2:0.0}, şut seçildi {w[26] / tm2:0.0} · ort. şut faydası {w[29] / 100.0 / Math.Max(1, w[25]):0.00}, en iyi seçenek {w[30] / 100.0 / Math.Max(1, w[25]):0.00}");
                    Array.Clear(w, 0, w.Length);
                }
                { var d = MatchSim.DbgShot; if (d[1] > 0) Console.WriteLine($"  forvet şutları {d[1]} / {d[0]} (%{100 * d[1] / Math.Max(1, d[0])}): pasla %{100 * d[2] / d[1]} · kendi şutundan dönen %{100 * d[3] / d[1]} · orta sonrası boş top %{100 * d[4] / d[1]} · öteki boş top %{100 * d[5] / d[1]} · kapma %{100 * d[6] / d[1]} · altıpas %{100 * d[8] / d[1]} · xG<0,08 %{100 * d[9] / d[1]} · alalı<1 sn %{100 * d[10] / d[1]} · 5 m+ sürüş %{100 * d[11] / d[1]} · kafa %{100 * d[12] / d[1]} · önceki şuttan 5 sn içinde %{100 * d[13] / d[1]} · forvet top alışı {d[14] / (double)inputs.Count / 2:0.0} / maç, ceza sahasında {d[15] / (double)inputs.Count / 2:0.0} (boş top {d[7] / (double)inputs.Count / 2:0.0})"); Array.Clear(d, 0, d.Length); var d2 = MatchSim.DbgShot2; string[] srcN = { "?", "kesme sekmesi", "hava düellosu", "varışta kesme", "kontrol kaçtı", "adressiz top", "çizgi arkasına sapan", "müdahale", "direk", "yumruk", "blok", "-" }; Console.WriteLine("  forvetin boş toptan şutlarının kaynağı (takım-maç başına): " + string.Join(" · ", Enumerable.Range(0, 11).Where(i => d2[i] > 0).OrderByDescending(i => d2[i]).Select(i => $"{srcN[i]} {d2[i] / (double)inputs.Count / 2:0.00}"))); Array.Clear(d2, 0, d2.Length); }
                {   // kanat hücumcularının (satır ≤ 2, sütun 0/4) şutları: tür, xG, gol
                    var wt = new Dictionary<ChanceType, (int n, double xg, int g)>(); int wn = 0;
                    for (int i = 0; i < inputs.Count; i++) { var slotOf = reps[i].Players.ToDictionary(pm => pm.PlayerId, pm => pm.Slot); foreach (var e in reps[i].Events) if ((e.Type == MatchEventType.Chance || e.Type == MatchEventType.Goal) && slotOf.TryGetValue(e.PlayerId, out var sl0)) { var sl = Lineup.Slot(sl0); if (sl == null || sl.Row > 2 || (sl.Col != 0 && sl.Col != 4)) continue; var v = wt.TryGetValue(e.Chance, out var v0) ? v0 : (0, 0, 0); wt[e.Chance] = (v.n + 1, v.xg + e.Xg, v.g + (e.Type == MatchEventType.Goal ? 1 : 0)); wn++; } }
                    Console.WriteLine($"  kanat hücumcusu şutları ({wn / (double)Math.Max(1, inputs.Count * 2):0.0} / takım-maç, gol %{100.0 * wt.Values.Sum(v => v.g) / Math.Max(1, wn):0}): " + string.Join(" · ", wt.OrderByDescending(kv => kv.Value.n).Select(kv => $"{kv.Key} {kv.Value.n / (double)Math.Max(1, inputs.Count * 2):0.0} (xG {kv.Value.xg / kv.Value.n:0.000}, gol %{100.0 * kv.Value.g / kv.Value.n:0})")));
                }
                foreach (var c in table.Take(2))
                {   // en iyi iki kulübün şut / gol dağılımı (oyuncu başına, maç başına)
                    var per = new Dictionary<int, (int sh, int g, int ap, string slot)>();
                    for (int i = 0; i < inputs.Count; i++) { int tt = inputs[i].h.Club == c ? 0 : inputs[i].a.Club == c ? 1 : -1; if (tt < 0) continue; foreach (var pm in reps[i].Players) if (pm.Team == tt && pm.Played) { (int sh, int g, int ap, string slot) v = per.TryGetValue(pm.PlayerId, out var v0) ? v0 : (0, 0, 0, pm.Slot); per[pm.PlayerId] = (v.sh + pm.Shots, v.g + pm.Goals, v.ap + 1, pm.Slot); } }
                    Console.WriteLine($"  {c.Name}: " + string.Join(" · ", per.OrderByDescending(kv => kv.Value.sh).Take(7).Select(kv => $"{world.GetPlayer(kv.Key)?.Name} ({kv.Value.slot}) {kv.Value.sh / (double)kv.Value.ap:0.0} şut {kv.Value.g} gol")));
                }
                {   // golcü çeşitliliği: kulüp başına farklı golcü sayısı, en golcünün takım gollerindeki payı, gollerin yer satırına ve mevki grubuna payı, ilk 11'e giren farklı oyuncu sayısı
                    var scorersOf = clubs.ToDictionary(c => c.Id, c => new Dictionary<int, int>()); var startersOf = clubs.ToDictionary(c => c.Id, c => new HashSet<int>()); var rowG = new long[6]; var grpG = new long[4]; long allG = 0;
                    for (int i = 0; i < inputs.Count; i++)
                    {
                        var r = reps[i];
                        foreach (var pm in r.Players)
                        {
                            var c = pm.Team == 0 ? inputs[i].h.Club : inputs[i].a.Club;
                            if (pm.Started) startersOf[c.Id].Add(pm.PlayerId);
                            if (pm.Goals <= 0) continue;
                            var d0 = scorersOf[c.Id]; d0[pm.PlayerId] = (d0.TryGetValue(pm.PlayerId, out var g1) ? g1 : 0) + pm.Goals;
                            var sl = Lineup.Slot(pm.Slot); rowG[sl == null ? 5 : Math.Min(5, sl.Row)] += pm.Goals; allG += pm.Goals;
                            var pl = world.GetPlayer(pm.PlayerId); if (pl != null) grpG[(int)pl.Position.Group()] += pm.Goals;
                        }
                    }
                    var cnts = clubs.Select(c => scorersOf[c.Id].Count).ToList();
                    var topShareG = clubs.Select(c => { var d0 = scorersOf[c.Id]; int tot = d0.Values.Sum(); return tot == 0 ? 0 : (double)d0.Values.Max() / tot; }).ToList();
                    var top3Share = clubs.Select(c => { var d0 = scorersOf[c.Id]; int tot = d0.Values.Sum(); return tot == 0 ? 0 : (double)d0.Values.OrderByDescending(v => v).Take(3).Sum() / tot; }).ToList();
                    Console.WriteLine($"  farklı golcü / kulüp: ort. {cnts.Average():0.0} (en az {cnts.Min()}, en çok {cnts.Max()}) · en golcünün payı %{100 * topShareG.Average():0} · ilk üçün payı %{100 * top3Share.Average():0} · ilk 11'e giren farklı oyuncu {startersOf.Values.Average(h => h.Count):0.0}");
                    Console.WriteLine($"  gollerin satır payı: forvet %{100.0 * rowG[0] / Math.Max(1, allG):0} · hücum ortası/kanat %{100.0 * rowG[1] / Math.Max(1, allG):0} · orta saha %{100.0 * rowG[2] / Math.Max(1, allG):0} · DM/kanat bek %{100.0 * rowG[3] / Math.Max(1, allG):0} · defans %{100.0 * rowG[4] / Math.Max(1, allG):0} · yedek/diğer %{100.0 * rowG[5] / Math.Max(1, allG):0} — mevki grubu: F %{100.0 * grpG[(int)PositionGroup.Forward] / Math.Max(1, allG):0} · M %{100.0 * grpG[(int)PositionGroup.Midfielder] / Math.Max(1, allG):0} · D %{100.0 * grpG[(int)PositionGroup.Defender] / Math.Max(1, allG):0} · GK %{100.0 * grpG[(int)PositionGroup.Goalkeeper] / Math.Max(1, allG):0}");
                    var ex = table[0]; var dx = scorersOf[ex.Id];
                    Console.WriteLine($"  {ex.Name} golcüleri: " + string.Join(", ", dx.OrderByDescending(kv => kv.Value).Select(kv => $"{world.GetPlayer(kv.Key)?.Name} {kv.Value}")));
                }
                Console.WriteLine("  gol kralı: " + string.Join(", ", scorer.OrderByDescending(kv => kv.Value).Take(6).Select(kv => $"{world.GetPlayer(kv.Key)?.Name} {kv.Value} ({appsOf[kv.Key]} maç, {(double)shotsOf[kv.Key] / Math.Max(1, appsOf[kv.Key]):0.0} şut/maç, %{100.0 * kv.Value / Math.Max(1, shotsOf[kv.Key]):0})")));
                {   // ilk üç golcü + en golcü takımın forveti: şutların kaynağı (oyuncu başına Diag sayaçları, maç başına)
                    var kings = scorer.OrderByDescending(kv => kv.Value).Take(3).Select(kv => kv.Key).ToList();
                    foreach (int pid in kings)
                    {
                        if (!MatchSim.DbgPlayer.TryGetValue(pid, out var a) || !appsOf.TryGetValue(pid, out var ap0) || ap0 == 0) continue; double ap = ap0;
                        Console.WriteLine($"  {world.GetPlayer(pid)?.Name} ({ap0} maç): şut {a[0] / ap:0.0}/maç — pasla {a[1] / ap:0.0} · boş top/asistsiz {a[2] / ap:0.0} · 5 m+ sürüşten {a[3] / ap:0.0} · alalı<1 sn {a[4] / ap:0.0} · bire bir {a[5] / ap:0.0} · duran top {a[6] / ap:0.0} · altıpas seçeneği {a[11] / ap:0.0} · kesme/bırakma gelişi {a[12] / ap:0.0} · fren uygulanan seçenek {a[13] / ap:0.0} · kafa {a[14] / ap:0.0}; top alışı {a[8] / ap:0.0}/maç (ceza sahasında {a[7] / ap:0.0}); çalım {a[9] / ap:0.0}/maç, başarılı {a[10] / ap:0.0} (%{100.0 * a[10] / Math.Max(1, a[9]):0})");
                    }
                    MatchSim.DbgPlayer.Clear();
                }
                {   // gol kralının şutları: tür ve kaynak (pas aldı / boş top), ortalama xG
                    int king = scorer.OrderByDescending(kv => kv.Value).First().Key; var byType = new Dictionary<ChanceType, (int n, double xg, int g)>(); int fromLoose = 0, total = 0; double xgSum = 0;
                    for (int i = 0; i < inputs.Count; i++) foreach (var e in reps[i].Events) if ((e.Type == MatchEventType.Chance || e.Type == MatchEventType.Goal) && e.PlayerId == king) { var v = byType.TryGetValue(e.Chance, out var v0) ? v0 : (0, 0, 0); byType[e.Chance] = (v.n + 1, v.xg + e.Xg, v.g + (e.Type == MatchEventType.Goal ? 1 : 0)); total++; xgSum += e.Xg; if (e.OtherId < 0) fromLoose++; }
                    Console.WriteLine($"  {world.GetPlayer(king)?.Name} şutları ({total}, ort. xG {xgSum / Math.Max(1, total):0.000}, asistsiz %{100 * fromLoose / Math.Max(1, total):0}): " + string.Join(" · ", byType.OrderByDescending(kv => kv.Value.n).Select(kv => $"{kv.Key} {kv.Value.n} (xG {kv.Value.xg / kv.Value.n:0.00}, gol {kv.Value.g})")));
                }
            }
        }

        public static void GoalDistribution(string csv, int n, int seed)
        {
            MatchSim.Diag = true;   // ölçüm sayaçları (bire bir dökümü, ofsayt, serbest hareket)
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
            int pens = 0, headers = 0, longs = 0, total = 0, cornerGoals = 0, cutBacks = 0, oneOnOnes = 0, cornersAll = 0; var shotType = new int[8]; var shotTypeXg = new double[8]; var shotTypeGoal = new int[8];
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
            double sumG = 0; int matches = 0, offsidesAll = 0;
            for (int i = 0; i < n; i++)
            {
                var a = clubs[rng.Next(clubs.Count)]; Club b; do b = clubs[rng.Next(clubs.Count)]; while (b == a);
                var r = engine.Play(Team(a, true), Team(b, false), rng.Next()); matches++; sumG += r.HomeGoals + r.AwayGoals;
                var slotOf = r.Players.ToDictionary(pm => pm.PlayerId, pm => pm.Slot);
                int corners = r.Stats[0].Corners + r.Stats[1].Corners; cornersAll += corners; offsidesAll += r.Stats[0].Offsides + r.Stats[1].Offsides;
                foreach (var e in r.Events)
                {
                    if (e.Type == MatchEventType.Substitution && e.PlayerId >= 0 && e.OtherId >= 0 && slotOf.TryGetValue(e.OtherId, out var outSlot)) slotOf[e.PlayerId] = outSlot;   // yedek, çıkanın yerini alır (gol o yere yazılır)
                    if (e.Type == MatchEventType.Goal)
                    {
                        string sl = slotOf.TryGetValue(e.PlayerId, out var s0) ? s0 : "-"; int g = Grp(sl); goals[g]++; total++;
                        bySlot[sl] = bySlot.TryGetValue(sl, out var c0) ? c0 + 1 : 0 + 1;
                        shotTypeGoal[(int)e.Chance]++;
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
            Console.WriteLine($"  ofsayt {(double)offsidesAll / Math.Max(1, matches):0.0} / maç · ileri pas kontrolü {MatchSim.DbgOne[10] / Math.Max(1, matches):0.0} / maç, alıcı − hat ort. {MatchSim.DbgOne[11] / Math.Max(1, MatchSim.DbgOne[10]):0.0} m, hattın 2 m içinde %{100 * MatchSim.DbgOne[12] / Math.Max(1, MatchSim.DbgOne[10]):0}, ofsayt %{100 * MatchSim.DbgOne[13] / Math.Max(1, MatchSim.DbgOne[10]):0}");
            { var o = MatchSim.DbgOne; if (o[0] > 0) Console.WriteLine($"  bire bir dökümü ({o[0]:0}): ort. uzaklık {o[1] / o[0]:0.0} m · alalı < 1 sn %{100 * o[2] / o[0]:0} · arkadan gelen pasla (8 m+) %{100 * o[3] / o[0]:0} · 5 m+ sürmüş %{100 * o[4] / o[0]:0} · kenardan (12 m+) %{100 * o[5] / o[0]:0} · pas almadan (boş top / kapma) %{100 * o[6] / o[0]:0} · çizgi dibi / kanat kaynaklı %{100 * o[8] / o[0]:0} · 94 m+ %{100 * o[9] / o[0]:0}"); }
            Console.WriteLine("  şut türleri (sayı · xG/şut · gol/şut %): " + string.Join(" · ", Enumerable.Range(0, 8).Where(k => shotType[k] > 0).Select(k => $"{(ChanceType)k} {shotType[k]} ({shotTypeXg[k] / shotType[k]:0.000} · %{100.0 * shotTypeGoal[k] / Math.Max(1, shotType[k] + shotTypeGoal[k]):0})")));   // Chance olayı gol olmayan şutlar; gol ayrı olay → şut toplamı = Chance + Goal
            { var dd = MatchSim.DbgDist; string[] bn = { "0–6", "6–11", "11–16,5", "16,5–20", "20–25", "25+" }; long ts = 0; for (int k = 0; k < 6; k++) ts += dd[k]; Console.WriteLine("  şut uzaklığı (şut payı · gol/şut % · forvet payı · orta saha+ payı): " + string.Join(" · ", Enumerable.Range(0, 6).Select(k => $"{bn[k]} %{100.0 * dd[k] / Math.Max(1, ts):0} ({100.0 * dd[6 + k] / Math.Max(1, dd[k]):0.0}% · F %{100.0 * dd[12 + k] / Math.Max(1, dd[k]):0} · M+ %{100.0 * dd[18 + k] / Math.Max(1, dd[k]):0})"))); }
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
