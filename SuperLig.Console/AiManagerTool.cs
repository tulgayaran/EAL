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
    /// Araç: YAPAY ZEKÂ MENAJERİN MAÇ İÇİ KARARLARI — SuperLig.Console ai-menajer [csv] [maç] [seed]. Ligin yapay zekâ kulüpleri kendi taktikleriyle (AiTactics) oynar.
    /// (1) KIRMIZI KART: kaybedilen yere göre (stoper · bek · merkez orta saha · hücum ortası / kanat · tek forvet) ev sahibinin o yerdeki oyuncusu 30. dakikada atılır. Kararların dağılımı
    ///     (değişiklik / kaydırma / dokunma), karardan sonraki dizilişler ve karttan sonra atılan – yenen gol; aynı maçlar menajer hiç dokunmazken (ağırlıklar "dokunma"ya çekilir) yeniden oynanır — fark.
    ///     EKSİK KALINCA STİL: on kişi kalan takımın stil kurası (AiManDownStyle) — maç başındaki stile göre geçilen stil ve geçişteki aşinalık (kulübün o stildeki değeri; yarılanma yok).
    /// (2) SKORA GÖRE HAMLELER: olağan maçlarda gerideyken / öndeyken diziliş kuraları, stil değişimi ve rakip eksik kararı (taktik kaydından), takım-maç başına.
    /// </summary>
    public static class AiManagerTool
    {
        private sealed class Run { public MatchTeamInput H, A; public int Seed; public string Cat; }
        private sealed class Res { public string Cat, Decision = "—", Shape = "—", Slot = "—", Style0 = "—", Style1 = "—"; public int GfAfter, GaAfter, Pts; public bool Sent; public double Fam0, Fam1; }

        public static void Go(string csv, int n, int seed, bool onlyScore = false, bool onlyCard = false, bool quick = false)
        {
            var world = WorldBuilder.Build(CsvReader.ReadFile(csv), new WorldSettings { Seed = seed }, out _);
            GameLog.Close();
            var clubs = world.SuperLigClubs.Where(c => !c.IsHuman && c.PlayerIds.Count >= 14).ToList();
            var cfg = GameConfig.Current;
            Console.WriteLine($"YAPAY ZEKÂ MENAJER — {clubs.Count} kulüp, kategori başına {n} maç, seed {seed}");

            (MatchTeamInput h, MatchTeamInput a) Inputs(Club h, Club a)
            {
                var ctxH = new AiTactics.Context { Home = true, Date = world.Calendar.Today, OpponentStyle = AiTactics.BaseStyle(world, a) }; var ctxA = new AiTactics.Context { Home = false, Date = world.Calendar.Today, OpponentStyle = AiTactics.BaseStyle(world, h) };
                AiTactics.Prepare(world, h, a, null, ctxH); var th = h.Tactics[0]; var tacH = new Tactic { Style = th.Style, Mentality = th.Mentality, Familiarity = th.Familiarity, Instr = th.InstrCopy() }; var luH = th.Lineup;
                AiTactics.Prepare(world, a, h, null, ctxA); var ta = a.Tactics[0]; var tacA = new Tactic { Style = ta.Style, Mentality = ta.Mentality, Familiarity = ta.Familiarity, Instr = ta.InstrCopy() }; var luA = ta.Lineup;
                return (new MatchTeamInput { Club = h, Name = h.Name, Home = true, Crowd = 1.0, Lineup = luH, Tactic = tacH, StyleFamiliarity = AiTactics.StyleFamiliarityOf(h), AiProfile = AiTactics.ProfileOf(world, h) },
                        new MatchTeamInput { Club = a, Name = a.Name, Home = false, Crowd = 1.0, Lineup = luA, Tactic = tacA, StyleFamiliarity = AiTactics.StyleFamiliarityOf(a), AiProfile = AiTactics.ProfileOf(world, a) });
            }
            // yer kategorisi: sahadaki yer kodlarından ilk uyan
            static string PickSlot(List<string> slots, string cat)
            {
                bool Is(string code)
                {
                    var s = Lineup.Slot(code); if (s == null) return false; bool wide = s.Col == 0 || s.Col == 4;
                    return cat switch
                    {
                        "stoper" => s.Row == 4 && !wide, "bek" => s.Row == 4 && wide || s.Row == 3 && wide, "orta saha" => (s.Row == 2 || s.Row == 3) && !wide,
                        "hücum ortası / kanat" => s.Row == 1, "tek forvet" => s.Row == 0 && slots.Count(x => Lineup.Slot(x)?.Row == 0) == 1, _ => false
                    };
                }
                return slots.FirstOrDefault(Is);
            }
            string[] cats = { "stoper", "bek", "orta saha", "hücum ortası / kanat", "tek forvet" };
            var rng = new Random(seed);
            var runs = new List<Run>();
            foreach (var cat in cats)
                for (int i = 0; i < n; i++)
                {
                    var h = clubs[rng.Next(clubs.Count)]; Club a; do { a = clubs[rng.Next(clubs.Count)]; } while (a == h);
                    var (hi, ai) = Inputs(h, a); runs.Add(new Run { H = hi, A = ai, Seed = rng.Next(), Cat = cat });
                }

            Res[] Play(bool react, bool restyle = true)
            {
                // tepkisiz koşu: eksik kalınca hep "dokunma" (aynı seed'ler; yapay zekâ zarı ayrı akış olduğundan kart anına kadar maç aynıdır)
                var keepDef = cfg.AiRedDefender; var keepMid = cfg.AiRedMidfield; double keepPush = cfg.AiRedPushUpPct; var keepStyle = cfg.AiManDownStyle;
                if (!react) { cfg.AiRedDefender = new double[] { 0, 0, 1 }; cfg.AiRedMidfield = new double[] { 0, 0, 1 }; cfg.AiRedPushUpPct = 0; cfg.AiManDownStyle = new double[5]; }
                else if (!restyle) cfg.AiManDownStyle = new double[5];   // kadro kararı var, stil kurası kapalı (stilin payını ayırmak için)
                var res = new Res[runs.Count];
                System.Threading.Tasks.Parallel.For(0, runs.Count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount) }, i =>
                {
                    var r = runs[i]; var e = new MatchSim(world); e.Begin(r.H, r.A, r.Seed);
                    while (!e.Done && e.Clock < 30 * 60) e.Step();
                    var x = new Res { Cat = r.Cat, Style0 = Tactic.StyleLabel(e.TacticOf(0).Style), Fam0 = e.TacticOf(0).Familiarity };
                    string slot = PickSlot(e.SlotsOf(0), r.Cat);
                    int gf0 = e.Report.HomeGoals, ga0 = e.Report.AwayGoals;
                    if (slot != null && e.DebugSendOffSlot(0, slot))
                    {
                        x.Sent = true; x.Slot = slot;
                        while (!e.Done && e.Clock < 40 * 60) e.Step();
                        x.Shape = e.ShapeOf(0);
                        x.Style1 = Tactic.StyleLabel(e.TacticOf(0).Style); x.Fam1 = e.TacticOf(0).Familiarity;
                        var log = e.Report.TacticLog.FirstOrDefault(l => l.Team == 0 && l.Kind == "MAN DOWN" && !l.Text.StartsWith("style for ten men"));
                        x.Decision = log == null ? "karar yok" : log.Text.Contains("substitution to restore") ? "değişiklik" : log.Text.Contains("reshuffle") ? "kaydırma" : log.Text.Contains("no striker left") ? "forvete çıkarma" : "dokunma";
                    }
                    while (!e.Done) e.Step();
                    x.GfAfter = e.Report.HomeGoals - gf0; x.GaAfter = e.Report.AwayGoals - ga0;
                    x.Pts = e.Report.HomeGoals > e.Report.AwayGoals ? 3 : e.Report.HomeGoals == e.Report.AwayGoals ? 1 : 0;
                    res[i] = x;
                });
                cfg.AiRedDefender = keepDef; cfg.AiRedMidfield = keepMid; cfg.AiRedPushUpPct = keepPush; cfg.AiManDownStyle = keepStyle;
                return res;
            }
            if (!onlyScore)
            {
                var with = Play(true); var noStyle = Play(true, false); var without = quick ? noStyle : Play(false);   // "hizli": menajer hiç dokunmazken koşusu atlanır (o sütunlar stil kurası kapalı koşuyu gösterir)
                Console.WriteLine();
                Console.WriteLine("KIRMIZI KART (30. dakika, ev sahibi) — karar · sonraki diziliş · karttan sonra atılan–yenen gol ve maç puanı; parantez: aynı maçlar menajer dokunmazken");
                foreach (var cat in cats)
                {
                    var w = with.Where(x => x.Cat == cat && x.Sent).ToList(); var o = without.Where(x => x.Cat == cat && x.Sent).ToList();
                    if (w.Count == 0) { Console.WriteLine($"  {cat,-22} o yerde oyuncu yok"); continue; }
                    string dec = string.Join(" · ", w.GroupBy(x => x.Decision).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} %{100.0 * g.Count() / w.Count:0}"));
                    string shapes = string.Join(", ", w.GroupBy(x => x.Shape).OrderByDescending(g => g.Count()).Take(4).Select(g => $"{g.Key} ×{g.Count()}"));
                    string shapes0 = string.Join(", ", o.GroupBy(x => x.Shape).OrderByDescending(g => g.Count()).Take(3).Select(g => $"{g.Key} ×{g.Count()}"));
                    Console.WriteLine($"  {cat,-22} {w.Count} maç: {dec}");
                    Console.WriteLine($"  {"",-22} diziliş: {shapes}   (dokunmazken: {shapes0})");
                    Console.WriteLine($"  {"",-22} gol {w.Average(x => x.GfAfter):0.00}–{w.Average(x => x.GaAfter):0.00}, puan {w.Average(x => x.Pts):0.00}   (dokunmazken: gol {o.Average(x => x.GfAfter):0.00}–{o.Average(x => x.GaAfter):0.00}, puan {o.Average(x => x.Pts):0.00})");
                    Console.WriteLine($"  {"",-22} karara göre: " + string.Join(" | ", w.GroupBy(x => x.Decision).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} ({g.Count()}) gol {g.Average(x => x.GfAfter):0.00}–{g.Average(x => x.GaAfter):0.00}, puan {g.Average(x => x.Pts):0.00}")));
                }
                { var w = with.Where(x => x.Sent).ToList();
                  Console.WriteLine($"  {"KARARA GÖRE",-22} " + string.Join(" | ", w.GroupBy(x => x.Decision).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} ({g.Count()}) gol {g.Average(x => x.GfAfter):0.00}–{g.Average(x => x.GaAfter):0.00}, puan {g.Average(x => x.Pts):0.00}"))); }
                { var w = with.Where(x => x.Sent).ToList(); var o = without.Where(x => x.Sent).ToList();
                  Console.WriteLine($"  {"TOPLAM",-22} {w.Count} maç: gol {w.Average(x => x.GfAfter):0.00}–{w.Average(x => x.GaAfter):0.00}, puan {w.Average(x => x.Pts):0.00}   (dokunmazken: gol {o.Average(x => x.GfAfter):0.00}–{o.Average(x => x.GaAfter):0.00}, puan {o.Average(x => x.Pts):0.00})"); }
                {   // eksik kalınca stil: maç başındaki stile göre 40. dakikadaki stil ve aşinalık
                    var w = with.Where(x => x.Sent).ToList();
                    Console.WriteLine();
                    Console.WriteLine($"EKSİK KALINCA STİL ({w.Count} maç; kart 30', bakış 40') — geçilen stil: " + string.Join(" · ", w.GroupBy(x => x.Style1).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} %{100.0 * g.Count() / w.Count:0.0}")));
                    foreach (var g0 in w.GroupBy(x => x.Style0).OrderByDescending(g => g.Count()))
                        Console.WriteLine($"  {g0.Key,-20} {g0.Count(),4} maç (aşinalık {g0.Average(x => x.Fam0):0}) → " + string.Join(" · ", g0.GroupBy(x => x.Style1).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} %{100.0 * g.Count() / g0.Count():0} (aşinalık {g.Average(x => x.Fam1):0})")));
                    var ch = w.Where(x => x.Style1 != x.Style0).ToList();
                    {   // stilin payı: aynı maçlar kadro kararı aynı kurallarla, stil kurası kapalıyken
                        var o = noStyle.Where(x => x.Sent).ToList(); var z = without.Where(x => x.Sent).ToList();
                        Console.WriteLine($"  karttan sonra gol–yenen gol · puan: stil kurasıyla {w.Average(x => x.GfAfter):0.00}–{w.Average(x => x.GaAfter):0.00} · {w.Average(x => x.Pts):0.00} | stil kurası kapalı {o.Average(x => x.GfAfter):0.00}–{o.Average(x => x.GaAfter):0.00} · {o.Average(x => x.Pts):0.00} | menajer hiç dokunmazken {z.Average(x => x.GfAfter):0.00}–{z.Average(x => x.GaAfter):0.00} · {z.Average(x => x.Pts):0.00}");
                        Console.WriteLine("  geçilen stile göre (stil kurasıyla): " + string.Join(" | ", w.GroupBy(x => x.Style1).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} ({g.Count()}) {g.Average(x => x.GfAfter):0.00}–{g.Average(x => x.GaAfter):0.00} · {g.Average(x => x.Pts):0.00}")));
                    }
                    if (ch.Count > 0) Console.WriteLine($"  stil değiştiren {ch.Count} (%{100.0 * ch.Count / w.Count:0}): aşinalık {ch.Average(x => x.Fam0):0.0} → {ch.Average(x => x.Fam1):0.0} (en az {ch.Min(x => x.Fam1):0}, en çok {ch.Max(x => x.Fam1):0}); yarılansaydı {ch.Average(x => x.Fam0) / 2:0.0}");
                }
            }

            if (onlyCard) return;
            // (2) olağan maçlar: skora göre hamleler — aynı maçlar yeni kararlarla ve eski davranışla (diziliş / stil / rakip eksik / eksik kalınca kuraları kapalı, eşik sapması 0)
            var normal = new List<Run>();
            for (int i = 0; i < n * 4; i++) { var h = clubs[rng.Next(clubs.Count)]; Club a; do { a = clubs[rng.Next(clubs.Count)]; } while (a == h); var (hi, ai) = Inputs(h, a); normal.Add(new Run { H = hi, A = ai, Seed = rng.Next() }); }
            (MatchReport rep, int h70, int a70)[] PlayNormal(bool newAi)
            {
                var k1 = cfg.AiChaseShape; var k2 = cfg.AiProtectShape; var k3 = cfg.AiRedDefender; var k4 = cfg.AiRedMidfield; var k10 = cfg.AiManDownStyle; double k5 = cfg.AiStyleChasePct, k6 = cfg.AiStyleProtectPct, k7 = cfg.AiManUpPushPct, k8 = cfg.AiRedPushUpPct, k9 = cfg.AiJitterMinutes;
                if (!newAi) { cfg.AiChaseShape = new double[] { 0, 0, 0, 1 }; cfg.AiProtectShape = new double[] { 0, 0, 0, 1 }; cfg.AiRedDefender = new double[] { 0, 0, 1 }; cfg.AiRedMidfield = new double[] { 0, 0, 1 }; cfg.AiManDownStyle = new double[5]; cfg.AiStyleChasePct = 0; cfg.AiStyleProtectPct = 0; cfg.AiManUpPushPct = -100; cfg.AiRedPushUpPct = 0; cfg.AiJitterMinutes = 0; }
                var res = new (MatchReport, int, int)[normal.Count];
                System.Threading.Tasks.Parallel.For(0, normal.Count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount) }, i =>
                {
                    var e = new MatchSim(world); e.Begin(normal[i].H, normal[i].A, normal[i].Seed);
                    while (!e.Done && e.Clock < 70 * 60) e.Step();
                    int h70 = e.Report.HomeGoals, a70 = e.Report.AwayGoals;
                    while (!e.Done) e.Step();
                    res[i] = (e.Report, h70, a70);
                });
                cfg.AiChaseShape = k1; cfg.AiProtectShape = k2; cfg.AiRedDefender = k3; cfg.AiRedMidfield = k4; cfg.AiManDownStyle = k10; cfg.AiStyleChasePct = k5; cfg.AiStyleProtectPct = k6; cfg.AiManUpPushPct = k7; cfg.AiRedPushUpPct = k8; cfg.AiJitterMinutes = k9;
                return res;
            }
            string Summary((MatchReport rep, int h70, int a70)[] rs)
            {
                int goals = 0, shots = 0, reds = 0, subs = 0, late = 0, behind = 0, back = 0, turned = 0, hw = 0, dr = 0;
                foreach (var (r, h70, a70) in rs)
                {
                    goals += r.HomeGoals + r.AwayGoals; shots += r.Stats[0].Shots + r.Stats[1].Shots; reds += r.Stats[0].Reds + r.Stats[1].Reds; late += r.HomeGoals + r.AwayGoals - h70 - a70;
                    subs += r.Events.Count(e => e.Type == MatchEventType.Substitution && e.OtherId >= 0);
                    if (r.HomeGoals > r.AwayGoals) hw++; else if (r.HomeGoals == r.AwayGoals) dr++;
                    if (h70 != a70) { behind++; bool homeBehind = h70 < a70; int fin = homeBehind ? r.HomeGoals - r.AwayGoals : r.AwayGoals - r.HomeGoals; if (fin >= 0) back++; if (fin > 0) turned++; }
                }
                double m = rs.Length;
                return $"maç başına gol {goals / m:0.00} · şut {shots / m:0.0} · kırmızı {reds / m:0.00} · değişiklik {subs / m:0.0} · 70'ten sonra gol {late / m:0.00} · W/D/L %{100 * hw / m:0}/{100 * dr / m:0}/{100 * (m - hw - dr) / m:0} · 70'te geride olan {behind}: puan kurtaran %{100.0 * back / Math.Max(1, behind):0}, maçı çeviren %{100.0 * turned / Math.Max(1, behind):0}";
            }
            var nNew = PlayNormal(true); var nOld = PlayNormal(false);
            var count = new Dictionary<string, int>();
            void Add(string k) => count[k] = (count.TryGetValue(k, out var v) ? v : 0) + 1;
            foreach (var (r, _, _) in nNew)
                foreach (var l in r.TacticLog)
                {
                    if (l.Kind == "SHAPE")
                        Add(l.Text.StartsWith("behind — extra forward") ? "geride: forvet girer" : l.Text.StartsWith("behind — defender off") ? "geride: savunmacı çıkar, forvet girer" : l.Text.StartsWith("behind — shape kept") ? "geride: dokunma"
                          : l.Text.StartsWith("behind") ? "geride: öne çıkarma" : l.Text.StartsWith("ahead — extra centre-back") ? "önde: stoper girer" : l.Text.StartsWith("ahead — holding") ? "önde: ön libero girer"
                          : l.Text.StartsWith("ahead — shape kept") ? "önde: dokunma" : "önde: geri çekme");
                    else if (l.Kind == "MAN DOWN" && l.Text.StartsWith("style for ten men")) Add("eksik stil: " + (l.Text.Contains(" → ") ? "→ " + l.Text.Substring(l.Text.IndexOf(" → ", StringComparison.Ordinal) + 3) : "kalır"));
                    else if (l.Kind == "MAN DOWN") Add("eksik: " + (l.Text.Contains("substitution to restore") ? "değişiklik" : l.Text.Contains("reshuffle") ? "kaydırma" : l.Text.Contains("no striker left") ? "forvete çıkarma" : "dokunma"));
                    else if (l.Kind == "MAN UP") Add(l.Text.Contains("pushes on") ? "rakip eksik: baskı" : "rakip eksik: dokunma");
                    else if (l.Kind == "TACTIC" && l.Who == "AI" && l.Text.StartsWith("style ") && l.Text.Contains(" → ") && l.Text.IndexOf(" → ", StringComparison.Ordinal) < l.Text.IndexOf(", mentality", StringComparison.Ordinal)) Add("stil değişimi");
                }
            Console.WriteLine();
            Console.WriteLine($"OLAĞAN MAÇLAR ({nNew.Length} maç, aynı seed'ler):");
            Console.WriteLine("  yeni kararlar : " + Summary(nNew));
            Console.WriteLine("  eski davranış : " + Summary(nOld));
            Console.WriteLine("  karar (100 takım-maç başına): " + string.Join(" · ", count.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key} {100.0 * kv.Value / (2.0 * nNew.Length):0.0}")));
        }
    }
}
