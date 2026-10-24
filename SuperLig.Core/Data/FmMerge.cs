using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Data
{
    /// <summary>
    /// FM23 birleştirme (tek seferlik türetme; konsol: <c>SuperLig.Console csv-fm</c>). Kimlik EA 2025'ten (ad, kulüp, lig, yaş, değer), nitelikler FM23'ten:
    ///  1) Eşleştirme: ad (aksan/büyük-küçük duyarsız) + doğum yılı (±1) + uyruk; bulanık ikinci geçiş (soyad + doğum yılı + uyruk).
    ///  2) Eşleşen (2023'te ≥ 24 yaş): FM'in 1–20 değerleri doğrudan (42 görünür + 13 gizli). Genç (2023'te &lt; 24): FM profili korunur,
    ///     seviye bugünkü EA (kalibre) seviyesine kaydırılır (mevki ağırlıklı ortalama farkı kadar; 24–25 yaş yarım).
    ///  3) Eşleşmeyen: EA nitelikleri FM ölçeğine kantil eşlemeyle kalibre edilir (mevki grubu başına, olgun eşleşen çiftlerden);
    ///     EA'da olmayan nitelikler (9 mental, 6 kaleci eki, 13 gizli) eşleşen kümede öğrenilen doğrusal regresyonla + deterministik gürültü.
    ///  4) OVR: RatingCalculator ham puanı (FM ağırlıkları) → kantil eşlemeyle EA OVR dağılımına kalibre (GameConfig.OvrCalib*, JSON'a yazılır).
    ///  5) Potansiyel: FM PA varsa (CA→OVR doğrusal eşlemesiyle), yoksa PotentialGenerator.
    /// Çıktı: TEMİZ FM biçiminde dosya ("Format" = FM20; kimlik + 42 nitelik 1–20 + 13 gizli 1–20 + OVR (yeni) / EA_OVR / potansiyel / değer + FM_* bilgi sütunları) + Markdown rapor.
    /// </summary>
    public static class FmMerge
    {
        private const int EaYear = 2025;          // FC26 yaşları Eylül 2025 itibarıyla
        private const int CsvSeed = 2026;

        // FM sütun kodu → bizim nitelik
        private static readonly (string code, Attr a)[] AttrMap =
        {
            ("Acc", Attr.Acceleration), ("Pac", Attr.SprintSpeed), ("OtB", Attr.Positioning), ("Fin", Attr.Finishing), ("Lon", Attr.LongShots), ("Pen", Attr.Penalties),
            ("Vis", Attr.Vision), ("Cro", Attr.Crossing), ("Fre", Attr.FreeKickAccuracy), ("Pas", Attr.ShortPassing), ("Pas", Attr.LongPassing),
            ("Dri", Attr.Dribbling), ("Agi", Attr.Agility), ("Bal", Attr.Balance), ("Fir", Attr.BallControl), ("Cmp", Attr.Composure),
            ("Hea", Attr.Heading), ("Mar", Attr.Marking), ("Tck", Attr.Tackling), ("Jum", Attr.Jumping), ("Sta", Attr.Stamina), ("Str", Attr.Strength), ("Agg", Attr.Aggression),
            ("Ant", Attr.Anticipation), ("Bra", Attr.Bravery), ("Cnt", Attr.Concentration), ("Dec", Attr.Decisions), ("Det", Attr.Determination), ("Fla", Attr.Flair), ("Ldr", Attr.Leadership), ("Tea", Attr.Teamwork), ("Wor", Attr.WorkRate),
            ("Han", Attr.GkHandling), ("Kic", Attr.GkKicking), ("Pos", Attr.GkPositioning), ("Ref", Attr.GkReflexes),
            ("Aer", Attr.GkAerialReach), ("Com", Attr.GkCommunication), ("Ecc", Attr.GkEccentricity), ("1v1", Attr.GkOneOnOnes), ("Pun", Attr.GkPunching), ("Thr", Attr.GkThrowing),
        };
        private static readonly (string code, HiddenAttr h)[] HiddenMap =
        {
            ("Cons", HiddenAttr.Consistency), ("Imp M", HiddenAttr.ImportantMatches), ("Inj Pr", HiddenAttr.InjuryProneness), ("Vers", HiddenAttr.Versatility), ("Dirt", HiddenAttr.Dirtiness),
            ("Ada", HiddenAttr.Adaptability), ("Amb", HiddenAttr.Ambition), ("Cont", HiddenAttr.Controversy), ("Loy", HiddenAttr.Loyalty), ("Pres", HiddenAttr.Pressure),
            ("Prof", HiddenAttr.Professionalism), ("Spor", HiddenAttr.Sportsmanship), ("Temp", HiddenAttr.Temperament),
        };
        /// <summary>EA'da karşılığı olmayan, regresyonla üretilecek görünür nitelikler.</summary>
        private static readonly Attr[] NotInEa = { Attr.Anticipation, Attr.Bravery, Attr.Concentration, Attr.Decisions, Attr.Determination, Attr.Flair, Attr.Leadership, Attr.Teamwork, Attr.WorkRate,
                                                  Attr.GkAerialReach, Attr.GkCommunication, Attr.GkEccentricity, Attr.GkOneOnOnes, Attr.GkPunching, Attr.GkThrowing };
        private static readonly Attr[] AllAttrs = (Attr[])Enum.GetValues(typeof(Attr));
        private static readonly Attr[] EaAttrs = PlayerCsvLoader.AttrColumns.Select(c => c.a).ToArray();

        private sealed class FmRow
        {
            public string Uid, Name, Norm, NatCode, Club; public int BirthYear, Age2023, Ca, Pa;
            public int[] A = new int[Attributes.Count];        // 1–20, 0 = yok
            public int[] H = new int[HiddenInfo.Count];        // 1–20
            public bool UsedByEa;
        }
        private sealed class EaRow
        {
            public string[] F; public int Id; public string Name, Norm, Norm2, Nation; public int Age, Ovr, BirthYear, HeightCm; public Position Pos; public bool Gk;
            public double[] Ea = new double[Attributes.Count];   // EA 1–99 (yalnızca EaAttrs)
            public int[] Cal = new int[Attributes.Count];        // EA → FM ölçeği (1–20) kalibre
            public int[] A = new int[Attributes.Count];          // sonuç 1–20
            public int[] H = new int[HiddenInfo.Count];          // sonuç 1–20
            public FmRow Fm; public string Match = "-"; public int Shift; public int NewOvr, Potential;
            public PositionGroup Group => Pos.Group();
        }

        public sealed class Result { public int Players, Exact, Fuzzy, Unmatched; public string Report; }

        public static Result Run(string eaPath, string fmBigPath, string fmLimPath, string dstPath, string reportPath, string configPath)
        {
            var inv = CultureInfo.InvariantCulture;
            var rep = new StringBuilder();
            rep.AppendLine("# FM23 birleştirme raporu").AppendLine().AppendLine($"Tarih: {DateTime.Now:yyyy-MM-dd HH:mm}  ·  EA: `{Path.GetFileName(eaPath)}`  ·  FM: `{Path.GetFileName(fmBigPath)}` + `{Path.GetFileName(fmLimPath)}`").AppendLine();

            // ---------- 1) FM dosyaları ----------
            var big = ReadFmBig(fmBigPath);
            ReadFmLimited(fmLimPath, big);
            rep.AppendLine($"FM23: {big.Count} oyuncu; CA/PA bilinen {big.Values.Count(f => f.Ca > 0)}.");

            // Uyruk adı → FM kodu (8 bin dosyadaki tam adlardan öğrenilir)
            var natMap = BuildNationMap(fmLimPath, big);

            // ---------- 2) EA dosyası ----------
            var rows = CsvReader.ReadFile(eaPath).ToList();
            var header = rows[0].Select(h => h.Trim()).ToList();
            var col = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < header.Count; i++) col[header[i]] = i;
            int Idx(string n) => col.TryGetValue(n, out var i) ? i : throw new InvalidOperationException("EA sütunu yok: " + n);
            int iId = Idx("ID"), iName = Idx("Name"), iAge = Idx("Age"), iNat = Idx("Nation"), iOvr = Idx("OVR"), iPos = Idx("Position"), iH = Idx("Height");
            int iTmName = col.TryGetValue("TM_Name", out var itn) ? itn : -1;   // Transfermarkt adı: "Vini Jr." → "Vinicius Junior" gibi ikinci anahtar
            var eaAttrCols = PlayerCsvLoader.AttrColumns.Select(c => (c.a, idx: c.cols.Select(Idx).ToArray())).ToArray();
            var ea = new List<EaRow>();
            for (int r = 1; r < rows.Count; r++)
            {
                var f = rows[r]; if (f.Length < header.Count - 2) continue;
                var e = new EaRow { F = f, Id = Int(f[iId]), Name = f[iName].Trim(), Age = Int(f[iAge]), Nation = f[iNat].Trim(), Ovr = Int(f[iOvr]), HeightCm = LeadingInt(f[iH]) };
                e.Norm = PlayerSearch.Normalize(e.Name).Trim(); e.BirthYear = EaYear - e.Age;
                if (iTmName >= 0 && iTmName < f.Length && !string.IsNullOrWhiteSpace(f[iTmName])) e.Norm2 = PlayerSearch.Normalize(f[iTmName]).Trim();
                PositionExtensions.TryParse(f[iPos], out var pos); e.Pos = pos; e.Gk = pos == Position.GK;
                foreach (var (a, idx) in eaAttrCols) e.Ea[(int)a] = idx.Average(i => (double)Int(f[i]));
                ea.Add(e);
            }
            rep.AppendLine($"EA: {ea.Count} oyuncu.").AppendLine();

            // ---------- 3) Eşleştirme ----------
            var byNorm = new Dictionary<string, List<FmRow>>();
            var bySur = new Dictionary<string, List<FmRow>>();
            foreach (var f in big.Values)
            {
                if (!byNorm.TryGetValue(f.Norm, out var l)) byNorm[f.Norm] = l = new List<FmRow>(); l.Add(f);
                var toks = f.Norm.Split(' ', StringSplitOptions.RemoveEmptyEntries); if (toks.Length == 0) continue;
                string sur = toks[^1]; if (!bySur.TryGetValue(sur, out var l2)) bySur[sur] = l2 = new List<FmRow>(); l2.Add(f);
            }
            int exact = 0, fuzzy = 0;
            foreach (var e in ea)
            {
                natMap.TryGetValue(e.Nation, out var code);
                FmRow pick = null;
                foreach (var key in new[] { e.Norm, e.Norm2 })
                {
                    if (pick != null || string.IsNullOrEmpty(key) || !byNorm.TryGetValue(key, out var cands)) continue;
                    var ok = cands.Where(c => !c.UsedByEa && Math.Abs(c.BirthYear - e.BirthYear) <= 1).ToList();
                    if (ok.Count > 1 && code != null) { var nat = ok.Where(c => c.NatCode == code).ToList(); if (nat.Count > 0) ok = nat; }
                    if (ok.Count > 1) ok = ok.OrderBy(c => Math.Abs(c.BirthYear - e.BirthYear)).Take(1).ToList();
                    if (ok.Count == 1) { pick = ok[0]; e.Match = "exact"; exact++; }
                }
                if (pick == null)
                {
                    var toks = e.Norm.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (toks.Length >= 2 && code != null && bySur.TryGetValue(toks[^1], out var sc))
                    {
                        var ok = sc.Where(c => !c.UsedByEa && Math.Abs(c.BirthYear - e.BirthYear) <= 1 && c.NatCode == code).ToList();
                        if (ok.Count > 1)
                        {
                            var better = ok.Where(c => { var ct = c.Norm.Split(' ', StringSplitOptions.RemoveEmptyEntries); return ct.Length > 0 && ct[0][0] == toks[0][0]; }).ToList();
                            if (better.Count > 0) ok = better;
                        }
                        if (ok.Count == 1) { pick = ok[0]; e.Match = "fuzzy"; fuzzy++; }
                    }
                }
                if (pick != null) { e.Fm = pick; pick.UsedByEa = true; }
            }
            var matched = ea.Where(e => e.Fm != null).ToList();
            int unmatched = ea.Count - matched.Count;
            rep.AppendLine("## Eşleştirme").AppendLine();
            rep.AppendLine($"Tam ad: **{exact}** · bulanık (soyad + doğum yılı + uyruk): **{fuzzy}** · eşleşmeyen: **{unmatched}** (%{100.0 * unmatched / ea.Count:0}).").AppendLine();
            rep.AppendLine("| EA yaş | oyuncu | eşleşen | % |").AppendLine("|---|---|---|---|");
            foreach (var (lo, hi, lbl) in new[] { (0, 21, "≤21"), (22, 25, "22–25"), (26, 29, "26–29"), (30, 99, "30+") })
            {
                var g = ea.Where(e => e.Age >= lo && e.Age <= hi).ToList(); int m = g.Count(e => e.Fm != null);
                rep.AppendLine($"| {lbl} | {g.Count} | {m} | {100.0 * m / Math.Max(1, g.Count):0} |");
            }
            rep.AppendLine();

            // ---------- 4) Kalibrasyon: EA 1–99 → FM 1–20, mevki grubu × nitelik, olgun eşleşen çiftler ----------
            var groups = (PositionGroup[])Enum.GetValues(typeof(PositionGroup));
            var qmap = new Dictionary<(PositionGroup, Attr), QuantileMap>();
            var mature = matched.Where(e => e.Fm.Age2023 >= 24).ToList();
            foreach (var a in EaAttrs)
            {
                var all = mature.Where(e => e.Fm.A[(int)a] > 0).Select(e => (e.Ea[(int)a], (double)e.Fm.A[(int)a])).ToList();
                foreach (var g in groups)
                {
                    var pairs = mature.Where(e => e.Group == g && e.Fm.A[(int)a] > 0).Select(e => (e.Ea[(int)a], (double)e.Fm.A[(int)a])).ToList();
                    qmap[(g, a)] = new QuantileMap(pairs.Count >= 150 ? pairs : all);
                }
            }
            foreach (var e in ea) foreach (var a in EaAttrs) e.Cal[(int)a] = Clamp20((int)Math.Round(qmap[(e.Group, a)].Map(e.Ea[(int)a])));

            rep.AppendLine("## Ölçek kalibrasyonu (eşleşmeyenler için)").AppendLine();
            rep.AppendLine("Olgun eşleşen çiftler (2023'te ≥ 24 yaş): " + mature.Count + ". Ortalama değerler, saha oyuncuları:").AppendLine();
            rep.AppendLine("| nitelik | EA→eski 1–20 | FM23 | EA kalibre |").AppendLine("|---|---|---|---|");
            var matOut = mature.Where(e => !e.Gk).ToList();
            foreach (var a in EaAttrs.Where(a => !AttrInfo.IsGoalkeeperAttr(a)))
                rep.AppendLine($"| {AttrInfo.Name(a)} | {matOut.Average(e => Attributes.ToFm((int)Math.Round(e.Ea[(int)a]))):0.0} | {matOut.Average(e => e.Fm.A[(int)a]):0.0} | {matOut.Average(e => e.Cal[(int)a]):0.0} |");
            rep.AppendLine();

            // ---------- 5) Regresyon: EA'da olmayan nitelikler (kalibre EA + yaş + boy + grup → FM değeri) ----------
            var models = new Dictionary<Attr, Regression>();
            foreach (var a in NotInEa)
            {
                bool gkOnly = AttrInfo.IsGeneratedGkAttr(a);
                var train = matched.Where(e => (!gkOnly || e.Gk) && e.Fm.A[(int)a] > 0).ToList();
                var X = train.Select(Features).ToList(); var y = train.Select(e => (double)e.Fm.A[(int)a]).ToList();
                models[a] = Regression.Fit(X, y, 1.0);
            }
            var hmodels = new Dictionary<HiddenAttr, Regression>();
            foreach (var h in HiddenInfo.All)
            {
                var train = matched.Where(e => e.Fm.H[(int)h] > 0).ToList();
                hmodels[h] = Regression.Fit(train.Select(Features).ToList(), train.Select(e => (double)e.Fm.H[(int)h]).ToList(), 1.0);
            }
            rep.AppendLine("## Regresyon (eşleşmeyenlerde üretilen nitelikler)").AppendLine();
            rep.AppendLine("| nitelik | eğitim n | R² | artık σ |").AppendLine("|---|---|---|---|");
            foreach (var a in NotInEa) rep.AppendLine($"| {AttrInfo.Name(a)} | {models[a].N} | {models[a].R2:0.00} | {models[a].Sigma:0.0} |");
            foreach (var h in HiddenInfo.All) rep.AppendLine($"| {HiddenInfo.Name(h)} (gizli) | {hmodels[h].N} | {hmodels[h].R2:0.00} | {hmodels[h].Sigma:0.0} |");
            rep.AppendLine();

            // ---------- 6) Sonuç nitelikleri ----------
            int shifted = 0; double shiftSum = 0;
            foreach (var e in ea)
            {
                if (e.Fm != null)
                {
                    for (int i = 0; i < Attributes.Count; i++) e.A[i] = e.Fm.A[i] > 0 ? e.Fm.A[i] : Predict(models, (Attr)i, e);
                    for (int i = 0; i < HiddenInfo.Count; i++) e.H[i] = e.Fm.H[i] > 0 ? e.Fm.H[i] : Clamp20((int)Math.Round(hmodels[(HiddenAttr)i].Predict(Features(e), Noise(e.Id, 900 + i))));
                    // Seviye kaydırma (FM profili korunur): bugünkü kalibre EA seviyesi ile FM23 seviyesi farkı (EA'da olan 27 nitelik, mevki ağırlıklı)
                    double rEa = RatingCalculator.RawScore20(a => Array.IndexOf(EaAttrs, a) >= 0 ? e.Cal[(int)a] : (int?)null, e.Pos);
                    double rFm = RatingCalculator.RawScore20(a => Array.IndexOf(EaAttrs, a) >= 0 && e.Fm.A[(int)a] > 0 ? e.Fm.A[(int)a] : (int?)null, e.Pos);
                    if (e.Fm.Age2023 < 26)
                    {
                        // Genç: yukarı ya da aşağı, ≤23 yaş tam, 24–25 yarım
                        double factor = e.Fm.Age2023 <= 23 ? 1.0 : 0.5;
                        int delta = Math.Max(-3, Math.Min(6, (int)Math.Round((rEa - rFm) * factor)));
                        if (delta != 0)
                        {
                            for (int i = 0; i < Attributes.Count; i++) if (!AttrInfo.IsGoalkeeperAttr((Attr)i) || e.Gk) e.A[i] = Clamp20(e.A[i] + delta);
                            e.Shift = delta; shifted++; shiftSum += delta;
                        }
                    }
                    else if (e.Age >= 30)
                    {
                        // Veteran: 2,5 yıl geçti — fiziksel nitelikler yaşa göre düşer (33+: −1, 35+: −2, 37+: −3); EA'nın güncel seviyesi daha da düşükse
                        // fiziksel tam, diğerleri yarım o kadar iner
                        int agePhys = e.Age >= 37 ? -3 : e.Age >= 35 ? -2 : e.Age >= 33 ? -1 : 0;
                        int delta = rEa < rFm - 0.5 ? Math.Max(-4, (int)Math.Round(rEa - rFm)) : 0;
                        if (agePhys != 0 || delta != 0)
                        {
                            for (int i = 0; i < Attributes.Count; i++)
                            {
                                var a = (Attr)i; if (AttrInfo.IsGoalkeeperAttr(a) && !e.Gk) continue;
                                int d = IsPhysical(a) ? Math.Min(agePhys, delta) : (int)Math.Round(delta / 2.0);
                                e.A[i] = Clamp20(e.A[i] + d);
                            }
                            e.Shift = Math.Min(agePhys, delta); shifted++; shiftSum += e.Shift;
                        }
                    }
                }
                else
                {
                    for (int i = 0; i < Attributes.Count; i++)
                    {
                        var a = (Attr)i;
                        if (Array.IndexOf(EaAttrs, a) >= 0) e.A[i] = e.Cal[i];
                        else if (AttrInfo.IsGeneratedGkAttr(a) && !e.Gk) e.A[i] = 2;
                        else e.A[i] = Predict(models, a, e);
                    }
                    for (int i = 0; i < HiddenInfo.Count; i++) e.H[i] = Clamp20((int)Math.Round(hmodels[(HiddenAttr)i].Predict(Features(e), Noise(e.Id, 900 + i))));
                }
                if (!e.Gk) for (int i = 0; i < Attributes.Count; i++) if (AttrInfo.IsGoalkeeperAttr((Attr)i) && e.A[i] == 0) e.A[i] = 1;
            }
            rep.AppendLine($"Genç kaydırma: {shifted} oyuncu, ortalama {(shifted > 0 ? shiftSum / shifted : 0):+0.0;-0.0} basamak.").AppendLine();

            // ---------- 7) OVR: ham puan → EA OVR dağılımına kantil eşleme ----------
            var players = ea.Select(e => (e, p: MakePlayer(e))).ToList();
            var raws = players.Select(x => RatingCalculator.RawScore(x.p.Attributes, x.p.Position)).ToArray();
            var ovrs = ea.Select(e => (double)e.Ovr).ToArray();
            var knots = QuantileKnots(raws, ovrs, 50);
            GameConfig.Current.OvrCalibRaw = knots.Select(k => Math.Round(k.raw, 2)).ToArray();
            GameConfig.Current.OvrCalibOvr = knots.Select(k => Math.Round(k.ovr, 1)).ToArray();
            int clampDelta = GameConfig.Current.OvrEaClampDelta, clamped = 0;
            foreach (var (e, p) in players)
            {
                p.OvrAdjust = 0; e.NewOvr = p.Ovr;
                // EA'ya bağlı sınır: kalibre OVR EA OVR'dan en çok ±delta sapar (nitelikler değişmez; fark oyuncunun kişisel düzeltmesine gider — oyun içinde OvrAdjust yükleyicide CSV OVR'ından türetilir)
                if (clampDelta > 0 && e.Ovr > 0)
                {
                    int lim = Math.Max(e.Ovr - clampDelta, Math.Min(e.Ovr + clampDelta, e.NewOvr));
                    if (lim != e.NewOvr) { p.OvrAdjust = lim - e.NewOvr; e.NewOvr = lim; clamped++; }
                }
            }
            if (!string.IsNullOrEmpty(configPath)) GameConfig.Save(configPath);
            if (clampDelta > 0) rep.AppendLine($"EA sınırı: OVR = kırp(kalibre, EA ± {clampDelta}) — {clamped} oyuncu kırpıldı.").AppendLine();

            rep.AppendLine("## OVR (yeni formül, kalibre)").AppendLine();
            rep.AppendLine("| grup | n | EA OVR ort | yeni OVR ort | korelasyon |").AppendLine("|---|---|---|---|---|");
            foreach (var g in groups)
            {
                var gs = ea.Where(e => e.Group == g).ToList();
                rep.AppendLine($"| {g} | {gs.Count} | {gs.Average(e => e.Ovr):0.0} | {gs.Average(e => e.NewOvr):0.0} | {Corr(gs.Select(e => (double)e.Ovr), gs.Select(e => (double)e.NewOvr)):0.00} |");
            }
            var withCa = ea.Where(e => e.Fm != null && e.Fm.Ca > 0).ToList();
            rep.AppendLine().AppendLine($"FM CA ile korelasyon ({withCa.Count} oyuncu): EA OVR {Corr(withCa.Select(e => (double)e.Ovr), withCa.Select(e => (double)e.Fm.Ca)):0.00} → yeni OVR **{Corr(withCa.Select(e => (double)e.NewOvr), withCa.Select(e => (double)e.Fm.Ca)):0.00}**; " +
                                        $"olgunlarda (2023'te ≥ 26): {Corr(withCa.Where(e => e.Fm.Age2023 >= 26).Select(e => (double)e.NewOvr), withCa.Where(e => e.Fm.Age2023 >= 26).Select(e => (double)e.Fm.Ca)):0.00}.").AppendLine();
            rep.AppendLine("| bant | EA OVR | yeni OVR |").AppendLine("|---|---|---|");
            foreach (var (lo, hi, lbl) in new[] { (86, 99, "A ≥86"), (75, 85, "B 75–85"), (70, 74, "C 70–74"), (60, 69, "D 60–69"), (0, 59, "<60") })
                rep.AppendLine($"| {lbl} | {ea.Count(e => e.Ovr >= lo && e.Ovr <= hi)} | {ea.Count(e => e.NewOvr >= lo && e.NewOvr <= hi)} |");
            rep.AppendLine();

            // ---------- 8) Potansiyel ----------
            var caFit = Regression.Fit(withCa.Where(e => e.Fm.Age2023 >= 24).Select(e => new[] { 1.0, e.Fm.Ca }).ToList(), withCa.Where(e => e.Fm.Age2023 >= 24).Select(e => (double)e.NewOvr).ToList(), 0);
            int potFm = 0, potGen = 0;
            foreach (var (e, p) in players)
            {
                int paEst = e.Fm != null ? PaEstimate(e.Fm.Pa) : 0;
                if (paEst > 0 && e.Fm.Ca > 0)
                {
                    int pot = (int)Math.Round(caFit.Predict(new[] { 1.0, paEst }, 0));
                    e.Potential = Math.Min(96, Math.Max(e.NewOvr, pot)); potFm++;
                }
                else { p.Potential = null; e.Potential = PotentialGenerator.Generate(p, CsvSeed); potGen++; }
                p.Potential = e.Potential;
            }
            rep.AppendLine($"Potansiyel: FM PA'dan {potFm} (CA→OVR: OVR ≈ {caFit.Coef[0]:0.0} + {caFit.Coef[1]:0.000}×CA), üretilen {potGen}.").AppendLine();

            // ---------- 9) Örnekler ----------
            rep.AppendLine("## Örnekler").AppendLine();
            var sampleNames = new[] { "Erling Haaland", "Kylian Mbappé", "Mohamed Salah", "Kevin De Bruyne", "Jude Bellingham", "Gianluigi Donnarumma", "Hakan Çalhanoğlu", "Virgil van Dijk", "Lamine Yamal", "Arda Güler", "Rodri", "Vini Jr.", "Pedri", "Bukayo Saka", "Florian Wirtz", "Kenan Yıldız", "Victor Osimhen", "Alisson", "Declan Rice", "Pau Cubarsí" };
            rep.AppendLine("| oyuncu | yaş | eşleşme | kaydırma | EA OVR → yeni | Pot | Fin | Dri | Pas | Cmp | Hea | Tck | Pac | Str | Ant | Dec | Wor | Det |").AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
            foreach (var nm in sampleNames)
            {
                var e = ea.FirstOrDefault(x => x.Name == nm) ?? ea.FirstOrDefault(x => x.Norm == PlayerSearch.Normalize(nm).Trim()); if (e == null) continue;
                string V(Attr a) => e.A[(int)a].ToString();
                rep.AppendLine($"| {e.Name} | {e.Age} | {e.Match}{(e.Fm != null ? " (" + e.Fm.Age2023 + ")" : "")} | {(e.Shift != 0 ? e.Shift.ToString("+0;-0") : "")} | {e.Ovr} → **{e.NewOvr}** | {e.Potential} | {V(Attr.Finishing)} | {V(Attr.Dribbling)} | {V(Attr.ShortPassing)} | {V(Attr.Composure)} | {V(Attr.Heading)} | {V(Attr.Tackling)} | {V(Attr.SprintSpeed)} | {V(Attr.Strength)} | {V(Attr.Anticipation)} | {V(Attr.Decisions)} | {V(Attr.WorkRate)} | {V(Attr.Determination)} |");
            }
            rep.AppendLine().AppendLine("Yeni OVR'a göre ilk 15: " + string.Join(", ", ea.OrderByDescending(e => e.NewOvr).Take(15).Select(e => $"{e.Name} {e.NewOvr} (EA {e.Ovr})"))).AppendLine();
            rep.AppendLine("Kalibrasyon düğümleri (ham → OVR): " + string.Join(" ", knots.Where((k, i) => i % 5 == 0).Select(k => $"{k.raw:0.0}→{k.ovr:0}"))).AppendLine();

            // ---------- 10) CSV yaz — TEMİZ FM biçimi: kimlik + 42 nitelik (1–20) + 13 gizli (1–20) + OVR/potansiyel/değer + FM bilgi sütunları ----------
            //   EA'nın kart özetleri (PAC…PHY), alınmayan nitelikleri, 1–99 sütunları ve url'leri yok. Yükleyici bu biçimi "Format" sütunundan tanır (PlayerCsvLoader.FmFormat).
            var idCols = new[] { "ID", "Name", "Age", "Nation", "Position", "Alternative positions", "Preferred foot", "Weak foot", "Skill moves", "Height", "Weight", "play style", "Country", "League", "LeagueKey", "Team", "EA_Team", "EA_League", "TM_Value", "TM_Name" };
            var outHeader = new List<string> { "Format" };
            outHeader.AddRange(idCols);
            outHeader.AddRange(new[] { "OVR", "EA_OVR", PlayerCsvLoader.PotentialColumn, PlayerCsvLoader.CaStarsColumn, PlayerCsvLoader.PaStarsColumn });
            outHeader.AddRange(AllAttrs.Select(a => AttrInfo.Name(a)));
            outHeader.AddRange(HiddenInfo.All.Select(h => HiddenInfo.Name(h)));
            outHeader.AddRange(new[] { "FM_UID", "FM_Match", "FM_Age2023", "FM_CA", "FM_PA", "FM_Shift" });
            var idIdx = idCols.Select(c => col.TryGetValue(c, out var i) ? i : -1).ToArray();
            using (var w = new StreamWriter(dstPath, false, new UTF8Encoding(true)))
            {
                w.WriteLine(string.Join(",", outHeader.Select(Quote)));
                foreach (var (e, p) in players)
                {
                    var f = new List<string> { PlayerCsvLoader.FmFormat };
                    foreach (var i in idIdx) f.Add(i >= 0 && i < e.F.Length ? e.F[i] : "");
                    f.Add(e.NewOvr.ToString(inv)); f.Add(e.Ovr.ToString(inv)); f.Add(e.Potential.ToString(inv)); f.Add(p.CurrentStars.ToString("0.0", inv)); f.Add(p.PotentialStars.ToString("0.0", inv));
                    foreach (var a in AllAttrs) f.Add(e.A[(int)a].ToString(inv));
                    foreach (var h in HiddenInfo.All) f.Add(e.H[(int)h].ToString(inv));
                    f.Add(e.Fm?.Uid ?? ""); f.Add(e.Match); f.Add(e.Fm?.Age2023.ToString(inv) ?? ""); f.Add(e.Fm != null && e.Fm.Ca > 0 ? e.Fm.Ca.ToString(inv) : ""); f.Add(e.Fm != null && e.Fm.Pa != 0 ? e.Fm.Pa.ToString(inv) : ""); f.Add(e.Shift != 0 ? e.Shift.ToString(inv) : "");
                    w.WriteLine(string.Join(",", f.Select(Quote)));
                }
            }
            string report = rep.ToString();
            if (!string.IsNullOrEmpty(reportPath)) File.WriteAllText(reportPath, report, new UTF8Encoding(true));
            return new Result { Players = ea.Count, Exact = exact, Fuzzy = fuzzy, Unmatched = unmatched, Report = report };
        }

        // ---------- yardımcılar ----------
        private static bool IsPhysical(Attr a) => a == Attr.Acceleration || a == Attr.SprintSpeed || a == Attr.Stamina || a == Attr.Jumping || a == Attr.Agility || a == Attr.Balance || a == Attr.Strength;
        private static int Internal(int v20) => v20 <= 0 ? 0 : Math.Min(99, 5 * v20 - 2);   // bant ortası; Attributes.ToFm geri verir
        private static int Clamp20(int v) => Math.Max(1, Math.Min(20, v));
        private static int Predict(Dictionary<Attr, Regression> models, Attr a, EaRow e) => Clamp20((int)Math.Round(models[a].Predict(Features(e), Noise(e.Id, (int)a))));

        /// <summary>Regresyon özellikleri: sabit, 27 kalibre EA niteliği, yaş, yaş², boy, grup kuklaları (GK taban).</summary>
        private static double[] Features(EaRow e)
        {
            var x = new List<double> { 1.0 };
            foreach (var a in EaAttrs) x.Add(e.Cal[(int)a]);
            x.Add(e.Age); x.Add(e.Age * e.Age / 100.0); x.Add(e.HeightCm > 0 ? e.HeightCm : 180);
            x.Add(e.Ovr); x.Add(e.Age <= 22 ? e.Ovr : 0);        // genel seviye; genç yıldızların mentali yaşıtlarından yüksek olsun
            x.Add(e.Group == PositionGroup.Defender ? 1 : 0); x.Add(e.Group == PositionGroup.Midfielder ? 1 : 0); x.Add(e.Group == PositionGroup.Forward ? 1 : 0);
            return x.ToArray();
        }

        /// <summary>Deterministik ~N(0,1) gürültü (oyuncu + nitelik).</summary>
        private static double Noise(int id, int salt)
        {
            unchecked
            {
                uint h = 2166136261; h = (h ^ (uint)id) * 16777619; h = (h ^ (uint)salt) * 16777619; h = (h ^ 7919u) * 16777619;
                double u1 = ((h & 0xffff) + 1) / 65537.0; double u2 = (((h >> 16) & 0xffff) + 1) / 65537.0;
                return Math.Sqrt(-2 * Sim.DMath.Log(u1)) * Sim.DMath.Cos(2 * Math.PI * u2);   // platformdan bağımsız (DMath)
            }
        }

        private static Player MakePlayer(EaRow e)
        {
            var p = new Player { Id = e.Id, Name = e.Name, Age = e.Age, Position = e.Pos, HeightCm = e.HeightCm };
            for (int i = 0; i < Attributes.Count; i++) p.Attributes[(Attr)i] = Internal(e.A[i]);
            for (int i = 0; i < HiddenInfo.Count; i++) p.Hidden[(HiddenAttr)i] = Internal(e.H[i]);
            return p;
        }

        /// <summary>FM negatif PA kodları (rastgele aralık) → orta değer; pozitif PA olduğu gibi; bilinmeyen → 0.</summary>
        private static int PaEstimate(int pa)
        {
            if (pa > 0) return pa;
            return pa switch { -10 => 185, -95 => 175, -9 => 165, -85 => 155, -8 => 145, -75 => 135, -7 => 125, -65 => 115, -6 => 105, -55 => 95, -5 => 85, -4 => 65, -3 => 45, -2 => 30, _ => 0 };
        }

        private static List<(double raw, double ovr)> QuantileKnots(double[] raws, double[] ovrs, int n)
        {
            var rs = raws.OrderBy(x => x).ToArray(); var os = ovrs.OrderBy(x => x).ToArray();
            var k = new List<(double, double)>();
            double lastRaw = double.NegativeInfinity;
            var qs = new List<double>();
            for (int i = 0; i <= n; i++) qs.Add((double)i / n);
            qs.AddRange(new[] { 0.002, 0.005, 0.01, 0.99, 0.995, 0.998, 0.999 });      // kuyruklar ince: en iyiler / en zayıflar sıkışmasın
            foreach (double q in qs.Distinct().OrderBy(x => x))
            {
                double r = Quantile(rs, q), o = Quantile(os, q);
                if (r <= lastRaw) continue;                       // düğümler kesin artan olsun
                k.Add((r, o)); lastRaw = r;
            }
            return k;
        }
        private static double Quantile(double[] sorted, double q)
        {
            if (sorted.Length == 0) return 0;
            double pos = q * (sorted.Length - 1); int lo = (int)Math.Floor(pos); int hi = Math.Min(sorted.Length - 1, lo + 1);
            return sorted[lo] + (sorted[hi] - sorted[lo]) * (pos - lo);
        }
        private static double Corr(IEnumerable<double> xs, IEnumerable<double> ys)
        {
            var x = xs.ToArray(); var y = ys.ToArray(); if (x.Length < 3) return 0;
            double mx = x.Average(), my = y.Average(), sxy = 0, sxx = 0, syy = 0;
            for (int i = 0; i < x.Length; i++) { sxy += (x[i] - mx) * (y[i] - my); sxx += (x[i] - mx) * (x[i] - mx); syy += (y[i] - my) * (y[i] - my); }
            return sxx > 0 && syy > 0 ? sxy / Math.Sqrt(sxx * syy) : 0;
        }

        private static Dictionary<string, FmRow> ReadFmBig(string path)
        {
            var rows = CsvReader.ReadFile(path);
            var d = new Dictionary<string, FmRow>();
            string[] header = null; var col = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in rows)
            {
                if (header == null) { header = r; for (int i = 0; i < r.Length; i++) col[r[i].Trim()] = i; continue; }
                if (r.Length < header.Length - 2) continue;
                string G(string n) => col.TryGetValue(n, out var i) && i < r.Length ? r[i].Trim() : "";
                var f = new FmRow { Uid = G("UID"), Name = G("Name"), NatCode = G("Nat"), Club = G("Club") };
                if (string.IsNullOrEmpty(f.Uid) || string.IsNullOrEmpty(f.Name)) continue;
                f.Norm = PlayerSearch.Normalize(f.Name).Trim();
                var dob = G("DOB"); f.BirthYear = YearOf(dob); f.Age2023 = Int(G("Age"));
                if (f.Age2023 <= 0) { int p = dob.IndexOf('('); if (p >= 0) f.Age2023 = LeadingInt(dob.Substring(p + 1)); }
                foreach (var (code, a) in AttrMap) { int v = Int(G(code)); if (v > 0) f.A[(int)a] = Clamp20(v); }
                foreach (var (code, h) in HiddenMap) { int v = Int(G(code)); if (v > 0) f.H[(int)h] = Clamp20(v); }
                d[f.Uid] = f;
            }
            return d;
        }

        private static void ReadFmLimited(string path, Dictionary<string, FmRow> big)
        {
            string[] header = null; var col = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in CsvReader.ReadFile(path))
            {
                if (header == null) { header = r; for (int i = 0; i < r.Length; i++) if (!col.ContainsKey(r[i].Trim())) col[r[i].Trim()] = i; continue; }
                if (r.Length < header.Length - 2) continue;
                string G(string n) => col.TryGetValue(n, out var i) && i < r.Length ? r[i].Trim() : "";
                if (big.TryGetValue(G("UID"), out var f)) { f.Ca = Int(G("ca")); f.Pa = Int(G("pa")); }
            }
        }

        /// <summary>8 bin dosyasındaki tam uyruk adı ↔ 90 bin dosyasındaki 3 harfli kod (UID üzerinden), çoğunluk oyu; EA'nın birkaç farklı adı eklenir.</summary>
        private static Dictionary<string, string> BuildNationMap(string limPath, Dictionary<string, FmRow> big)
        {
            var votes = new Dictionary<string, Dictionary<string, int>>();
            string[] header = null; var col = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in CsvReader.ReadFile(limPath))
            {
                if (header == null) { header = r; for (int i = 0; i < r.Length; i++) if (!col.ContainsKey(r[i].Trim())) col[r[i].Trim()] = i; continue; }
                if (r.Length < header.Length - 2) continue;
                string uid = col.TryGetValue("UID", out var iu) && iu < r.Length ? r[iu].Trim() : ""; string nat = col.TryGetValue("Nationality", out var inat) && inat < r.Length ? r[inat].Trim() : "";
                if (!big.TryGetValue(uid, out var f) || string.IsNullOrEmpty(nat) || string.IsNullOrEmpty(f.NatCode)) continue;
                if (!votes.TryGetValue(nat, out var v)) votes[nat] = v = new Dictionary<string, int>();
                v[f.NatCode] = v.TryGetValue(f.NatCode, out var c) ? c + 1 : 1;
            }
            var map = votes.ToDictionary(kv => kv.Key, kv => kv.Value.OrderByDescending(x => x.Value).First().Key);
            void Alias(string ea, string fm) { if (!map.ContainsKey(ea) && map.TryGetValue(fm, out var c)) map[ea] = c; }
            Alias("Korea Republic", "South Korea"); Alias("Holland", "Netherlands"); Alias("China PR", "China"); Alias("Republic of Ireland", "Ireland"); Alias("Côte d'Ivoire", "Ivory Coast");
            Alias("United States", "U.S.A."); Alias("Bosnia and Herzegovina", "Bosnia & Herzegovina"); Alias("Türkiye", "Turkey"); Alias("Czechia", "Czech Republic"); Alias("DR Congo", "Congo DR");
            return map;
        }

        private static int YearOf(string dob)
        {
            // "10/9/2004 (17 years old)" ya da "1991/6/28"
            foreach (var part in (dob ?? "").Split(new[] { '/', ' ', '(', ')', '-', '.' }, StringSplitOptions.RemoveEmptyEntries))
                if (part.Length == 4 && int.TryParse(part, out var y) && y > 1900 && y < 2030) return y;
            return 0;
        }
        private static int Int(string s)
        {
            s = (s ?? "").Trim(); if (s.Length == 0 || s == "-") return 0;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)) return v;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return (int)Math.Round(d);
            return 0;
        }
        private static int LeadingInt(string s) { int n = 0; bool any = false; foreach (char c in s ?? "") { if (char.IsDigit(c)) { n = n * 10 + (c - '0'); any = true; } else if (any) break; } return n; }
        private static string Quote(string s) => s != null && (s.Contains(',') || s.Contains('"') || s.Contains('\n')) ? "\"" + s.Replace("\"", "\"\"") + "\"" : s ?? "";

        /// <summary>Kantil eşleme: kaynak dağılımdaki konum → hedef dağılımdaki değer (mid-rank; hedef tam sayı basamakları korunur).</summary>
        private sealed class QuantileMap
        {
            private readonly double[] _src, _dst;
            public QuantileMap(List<(double s, double d)> pairs) { _src = pairs.Select(p => p.s).OrderBy(x => x).ToArray(); _dst = pairs.Select(p => p.d).OrderBy(x => x).ToArray(); }
            public double Map(double x)
            {
                if (_src.Length == 0) return Attributes.ToFm((int)Math.Round(x));
                int lo = LowerBound(_src, x), hi = UpperBound(_src, x);
                double rank = (lo + hi) / 2.0;                      // eşit değerlerin ortası
                double q = rank / _src.Length;
                double pos = q * (_dst.Length - 1); int a = (int)Math.Floor(pos); int b = Math.Min(_dst.Length - 1, a + 1);
                return _dst[a] + (_dst[b] - _dst[a]) * (pos - a);
            }
            private static int LowerBound(double[] arr, double x) { int lo = 0, hi = arr.Length; while (lo < hi) { int m = (lo + hi) / 2; if (arr[m] < x) lo = m + 1; else hi = m; } return lo; }
            private static int UpperBound(double[] arr, double x) { int lo = 0, hi = arr.Length; while (lo < hi) { int m = (lo + hi) / 2; if (arr[m] <= x) lo = m + 1; else hi = m; } return lo; }
        }

        /// <summary>En küçük kareler (ridge λ) — normal denklemler, Gauss eliminasyonu.</summary>
        private sealed class Regression
        {
            public double[] Coef; public double Sigma, R2; public int N;
            public static Regression Fit(List<double[]> X, List<double> y, double lambda)
            {
                int n = X.Count; var reg = new Regression { N = n };
                if (n == 0) { reg.Coef = new double[1]; return reg; }
                int k = X[0].Length;
                var A = new double[k, k]; var b = new double[k];
                for (int r = 0; r < n; r++) { var x = X[r]; for (int i = 0; i < k; i++) { b[i] += x[i] * y[r]; for (int j = 0; j < k; j++) A[i, j] += x[i] * x[j]; } }
                for (int i = 1; i < k; i++) A[i, i] += lambda;
                reg.Coef = Solve(A, b, k);
                double ss = 0, st = 0, my = y.Average();
                for (int r = 0; r < n; r++) { double pr = 0; for (int i = 0; i < k; i++) pr += reg.Coef[i] * X[r][i]; ss += (y[r] - pr) * (y[r] - pr); st += (y[r] - my) * (y[r] - my); }
                reg.Sigma = Math.Sqrt(ss / Math.Max(1, n - k)); reg.R2 = st > 0 ? 1 - ss / st : 0;
                return reg;
            }
            public double Predict(double[] x, double noiseZ)
            {
                double s = 0; for (int i = 0; i < Coef.Length && i < x.Length; i++) s += Coef[i] * x[i];
                return s + noiseZ * Sigma * 0.7;
            }
            private static double[] Solve(double[,] A, double[] b, int k)
            {
                var M = new double[k, k + 1];
                for (int i = 0; i < k; i++) { for (int j = 0; j < k; j++) M[i, j] = A[i, j]; M[i, k] = b[i]; }
                for (int c = 0; c < k; c++)
                {
                    int piv = c; for (int r = c + 1; r < k; r++) if (Math.Abs(M[r, c]) > Math.Abs(M[piv, c])) piv = r;
                    if (Math.Abs(M[piv, c]) < 1e-12) continue;
                    if (piv != c) for (int j = 0; j <= k; j++) { var t = M[c, j]; M[c, j] = M[piv, j]; M[piv, j] = t; }
                    for (int r = 0; r < k; r++) { if (r == c) continue; double f = M[r, c] / M[c, c]; if (f == 0) continue; for (int j = c; j <= k; j++) M[r, j] -= f * M[c, j]; }
                }
                var x = new double[k]; for (int i = 0; i < k; i++) x[i] = Math.Abs(M[i, i]) < 1e-12 ? 0 : M[i, k] / M[i, i];
                return x;
            }
        }
    }
}
