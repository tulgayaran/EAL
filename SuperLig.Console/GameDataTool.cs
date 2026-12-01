using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.ConsoleApp
{
    internal static partial class Program
    {
        /// <summary>
        /// Araç: OYUN VERİSİ — SuperLig.Console oyun-verisi [Data klasörü] [ayarsiz]
        /// FM27 verisinden (Data/Oyun: Oyuncular.csv, Kulupler.csv, Ligler.csv, LigUyelik.csv; tasarım §3.10) oyunun yüklediği oyuncu dosyasını (FM27_Oyun.csv) ve lig kataloğunu
        /// (FM27_Ligler.csv) üretir, OVR kalibrasyonunu (GameConfig.OvrCalibRaw / OvrCalibOvr) GameConfig.json'a yazar ("ayarsiz" verilirse ayar dosyasına dokunmaz). Üç dosya da oyunun okuduğu
        /// klasördedir (Assets/StreamingAssets — Data klasörünün yanındaki Unity projesi; oyun dosyaları tek kopyadır). Rapor: Data/Oyun/FM27_Oyun_Rapor.md.
        ///   Kapsam       lig kataloğundaki liglerin (Ligler.csv: Type = lig) kulüpleri ve seçilebilir liglerin dışındaki kupa kulüpleri
        ///                (Data/FM27/duzeltme/kupa_kulupleri.csv): A takım oyuncuları (Squad = A) ve alt takım oyuncuları (Squad = B; U18 takımları dışında). Kiralık oyuncu oynadığı kulübün satırındadır.
        ///                Ligde oynayan alt takımlar ayrı kulüp değildir: oyuncuları üst kulübün alt takımındadır.
        ///   Lig kataloğu her lig bir satır: anahtar, ülke, ad, kademe, tür (required: her oyunda yüklenir · optional: kurulumda seçilir · cup: yalnız kupa kulübü), kulüp, A takım ve alt takım
        ///                oyuncu sayıları; ligin kupa kulüpleri (WorldGen.EuroDraw.CupClubNames — lig seçilmese de yüklenenler) ve oyuncuları.
        ///   ID           oyuncunun oyundaki numarası: Data/Oyun'un bütün oyuncuları (Oyuncular + Serbest + U18) FM numarasına göre sıralanır, sıra numarası ID olur
        ///                (kapsam değişse de oyuncunun numarası değişmez). FM'in numarası FM_UID sütununda durur.
        ///   Mevki        FM'in 15 mevkisi oyunun 12 mevkisine: GK→GK · DR→RB · DL→LB · DC, SW→CB · DM→CDM · MC→CM · AMC→CAM · MR→RM · ML→LM · AMR→RW · AML→LW · STC→ST
        ///                (iki FM mevkisi bir mevkiye düşerse yüksek olan puan). FM'de natural olan mevki (puan 18–20) oyunda 20 yazılır; öteki puanlar olduğu gibi.
        ///                Kanat bek (WBR, WBL) oyunun 12 mevkisinden biri değildir: puanı Positions_FM sütununa kendi koduyla yazılır (2 ve üstü; "WBR:20") ve bek puanına katılmaz.
        ///                Ana mevkisi FM'de kanat bek olan oyuncunun oyundaki ana mevkisi aynı kanadın bekidir. Kaleci ile saha mevkileri arasındaki puanlar yazılmaz.
        ///   Nitelikler   FM'in 47 niteliği ham ölçekte (1–100), 13 gizli nitelik 1–20 — değiştirilmeden.
        ///   Değer        FM'in kaydındaki değer (€). Kayıtta değeri yazılmamış oyuncuya tahmin (ValueSource = est): değeri yazılı oyunculardan kendisine en yakın 12'sinin
        ///                değerlerinin ortancası (yakınlık: CA, yaş, tanınırlık, mevki grubu, maaş, sözleşmenin kalan yılı, PA).
        ///   Maaş         FM'in haftalık maaşının yıllık karşılığı (€); kayıtta yoksa boş (oyun formülle verir).
        ///   Sözleşme     bitiş yılı (sezon sonu): bitiş tarihi Haziran sonuna kadarsa o yıl, sonrasındaysa ertesi yıl; sezon başından önce bitiyorsa boş.
        ///   Kalibrasyon  ham mevki puanı (RatingCalculator.RawScore) → OVR tablosu, kantil eşleme: dosyadaki oyuncuların ham puan dağılımı → CA'dan çıkan OVR'ın
        ///                (GameConfig.OvrCaBase + OvrCaSlope × CA) dağılımı.
        /// </summary>
        private static int GameDataTool(string dataDir, string gameDir, bool writeConfig)
        {
            var inv = CultureInfo.InvariantCulture;
            string oyun = Path.Combine(dataDir, "Oyun");
            string pPlayers = Path.Combine(oyun, "Oyuncular.csv"), pClubs = Path.Combine(oyun, "Kulupler.csv"), pLeagues = Path.Combine(oyun, "Ligler.csv"), pMembers = Path.Combine(oyun, "LigUyelik.csv");
            string pCup = Path.Combine(dataDir, "FM27", "duzeltme", "kupa_kulupleri.csv");
            foreach (var need in new[] { pPlayers, pClubs, pLeagues, pMembers, pCup }) if (!File.Exists(need)) { Console.Error.WriteLine($"Bulunamadı: {need}"); return 1; }
            string cfgPath = Path.Combine(gameDir, GameConfig.FileName);
            string Shown(string path) => "Assets/StreamingAssets/" + Path.GetFileName(path);   // raporda proje içi yol
            if (!File.Exists(cfgPath) || !GameConfig.LoadJson(File.ReadAllText(cfgPath))) { Console.Error.WriteLine($"Ayar dosyası okunamadı: {cfgPath}"); return 1; }   // LoadJson dosyaya dokunmaz
            var rep = new StringBuilder();
            void Out(string s = "") { Console.WriteLine(s); rep.AppendLine(s); }

            // ---- Kulüpler ----
            var clubRows = CsvReader.ReadFile(pClubs).ToList();
            var ch = Cols(clubRows[0]);
            var clubs = new Dictionary<string, string[]>();
            foreach (var r in clubRows.Skip(1)) if (r.Length >= clubRows[0].Length) clubs[r[ch["ClubUID"]]] = r;
            // ---- Kapsam: lig kataloğu (fm27_ligler.py) + seçilebilir liglerin dışındaki kupa kulüpleri (elle) ----
            var leagues = new Dictionary<string, (string country, string name, int tier, string kind)>(StringComparer.Ordinal);   // lig anahtarı → ülke, ad, kademe, tür
            var required = new HashSet<string>(new WorldSettings().RequiredLeagues(), StringComparer.Ordinal);
            {
                var lr0 = CsvReader.ReadFile(pLeagues).ToList(); var lh = Cols(lr0[0]);
                foreach (var r in lr0.Skip(1))
                    if (r.Length >= lr0[0].Length && r[lh["Type"]] == "lig")
                        leagues[r[lh["LeagueKey"]]] = (r[lh["Country"]], r[lh["League"]], I(r[lh["Tier"]]), required.Contains(r[lh["LeagueKey"]]) ? LeagueInfo.Required : LeagueInfo.Optional);
            }
            foreach (var k in required) if (!leagues.ContainsKey(k)) { Console.Error.WriteLine($"Zorunlu lig katalogda yok: {k}"); return 1; }
            var clubLeague = new Dictionary<string, string>();   // kulüp numarası → lig anahtarı
            {
                var mr = CsvReader.ReadFile(pMembers).ToList(); var mh = Cols(mr[0]);
                foreach (var r in mr.Skip(1))
                    if (r.Length >= mr[0].Length && r[mh["Type"]] == "lig" && r[mh["Team"]] == "A" && leagues.ContainsKey(r[mh["LeagueKey"]]) && clubs.ContainsKey(r[mh["ClubUID"]]))
                        clubLeague[r[mh["ClubUID"]]] = r[mh["LeagueKey"]];
                var cr = CsvReader.ReadFile(pCup).ToList(); var ck = Cols(cr[0]);
                foreach (var r in cr.Skip(1))
                {
                    if (r.Length < cr[0].Length) continue;
                    string uid = r[ck["ClubUID"]], key = r[ck["Country"]] + " - " + r[ck["League"]];
                    if (!clubs.ContainsKey(uid)) { Console.Error.WriteLine($"kupa_kulupleri.csv: kulüp oyuncu verisinde yok: {uid} {r[ck["Club"]]}"); return 1; }
                    if (clubLeague.ContainsKey(uid)) continue;   // ligi katalogda: zaten kapsamda
                    if (leagues.TryGetValue(key, out var ex) && ex.kind != LeagueInfo.Cup) { Console.Error.WriteLine($"kupa_kulupleri.csv: {key} seçilebilir bir ligin anahtarı"); return 1; }
                    leagues[key] = (r[ck["Country"]], r[ck["League"]], I(r[ck["Tier"]]), LeagueInfo.Cup); clubLeague[uid] = key;
                }
            }
            var selClubs = new HashSet<string>(clubLeague.Keys);
            // Aynı ligde aynı adı taşıyan iki kulüp tek kulüp olarak yüklenirdi; kupa kulübü adı dosyada iki kulübe uyarsa ikisi de yüklenirdi: denetle
            var dupNames = selClubs.GroupBy(u => (clubLeague[u], clubs[u][ch["Name"]])).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            if (dupNames.Count > 0) { Console.Error.WriteLine("Aynı ligde aynı adlı kulüpler: " + string.Join(", ", dupNames.Select(d => d.Item1 + " / " + d.Item2))); return 1; }
            var cupNames = SuperLig.Core.WorldGen.EuroDraw.CupClubNames();
            var dupCup = selClubs.Where(u => cupNames.Contains(clubs[u][ch["Name"]])).GroupBy(u => clubs[u][ch["Name"]], StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            if (dupCup.Count > 0) { Console.Error.WriteLine("Kupa kulübü adı birden çok kulüpte: " + string.Join(", ", dupCup)); return 1; }

            // ---- ID: Data/Oyun'un bütün oyuncuları FM numarasına göre ----
            var uids = new SortedSet<long>();
            foreach (var f in new[] { "Oyuncular.csv", "Serbest.csv", "U18.csv" })
            {
                string path = Path.Combine(oyun, f); if (!File.Exists(path)) continue;
                int iu = -1;
                foreach (var r in CsvReader.ReadFile(path)) { if (iu < 0) { iu = Array.IndexOf(r, "UID"); continue; } if (iu < r.Length && long.TryParse(r[iu], NumberStyles.Integer, inv, out var u)) uids.Add(u); }
            }
            var idOf = new Dictionary<long, int>(); { int k = 0; foreach (var u in uids) idOf[u] = ++k; }

            // ---- Oyuncular ----
            var rows = CsvReader.ReadFile(pPlayers).ToList();
            var ph = Cols(rows[0]);
            var attrs = (Attr[])Enum.GetValues(typeof(Attr));
            foreach (var a in attrs) if (!ph.ContainsKey(AttrInfo.Name(a))) { Console.Error.WriteLine($"Oyuncular.csv'de nitelik sütunu yok: {AttrInfo.Name(a)}"); return 1; }
            foreach (var x in HiddenInfo.All) if (!ph.ContainsKey(HiddenInfo.Name(x))) { Console.Error.WriteLine($"Oyuncular.csv'de gizli nitelik sütunu yok: {HiddenInfo.Name(x)}"); return 1; }
            int seasonYear = new WorldSettings().SeasonStart.Year;
            var sel = rows.Skip(1).Where(r => r.Length >= rows[0].Length && (r[ph["Squad"]] == PlayerCsvLoader.SquadFirst || r[ph["Squad"]] == PlayerCsvLoader.SquadYouth) && selClubs.Contains(r[ph["ClubUID"]])).ToList();

            // Değer tahmini (kayıtta değeri yazılmamış oyuncu): değeri yazılı en yakın ValueK oyuncunun değerlerinin ortancası.
            // Uzaklık = |CA farkı| / 4 + |yaş farkı| / 0,5 + |tanınırlık farkı| / 300 + (mevki grubu farklıysa 1) + |ln maaş farkı| / 0,5 + |sözleşmenin kalan yılı farkı| / 2 + |PA farkı| / 6
            const int ValueK = 12;
            double[] Feat(string[] r)
            {
                int ca = I(r[ph["CA"]]), end = ContractYear(r[ph["ContractEnd"]], seasonYear);
                return new[] { ca / 4.0, I(r[ph["Age"]]) / 0.5, I(r[ph["Reputation"]]) / 300.0, (double)(int)MapPos(r[ph["Position"]]).Group(), Math.Log(Math.Max(1, L(r[ph["Wage"]]))) / 0.5,
                               (end > 0 ? Math.Min(6, end - seasonYear) : 2) / 2.0, Math.Max(ca, I(r[ph["PA"]])) / 6.0 };
            }
            var valued = sel.Where(r => L(r[ph["Value"]]) > 0).ToList();
            var vFeat = valued.Select(Feat).ToArray(); var vLog = valued.Select(r => Math.Log(L(r[ph["Value"]]))).ToArray();
            double Estimate(double[] x, int skip)
            {
                var best = new List<(double d, double y)>(ValueK + 1);
                for (int i = 0; i < vFeat.Length; i++)
                {
                    if (i == skip) continue;
                    var f = vFeat[i];
                    double d = Math.Abs(f[0] - x[0]) + Math.Abs(f[1] - x[1]) + Math.Abs(f[2] - x[2]) + (f[3] != x[3] ? 1 : 0) + Math.Abs(f[4] - x[4]) + Math.Abs(f[5] - x[5]) + Math.Abs(f[6] - x[6]);
                    if (best.Count == ValueK && d >= best[best.Count - 1].d) continue;
                    int at = best.Count; while (at > 0 && best[at - 1].d > d) at--;
                    best.Insert(at, (d, vLog[i])); if (best.Count > ValueK) best.RemoveAt(ValueK);
                }
                var ys = best.Select(t => t.y).OrderBy(v => v).ToList();
                return Math.Exp(ys.Count % 2 == 1 ? ys[ys.Count / 2] : (ys[ys.Count / 2 - 1] + ys[ys.Count / 2]) / 2);
            }
            {   // modelin denetimi: değeri yazılı her 4. oyuncu, kendisi dışarıda bırakılarak tahmin edilir
                var err = new List<double>();
                for (int i = 0; i < vFeat.Length; i += 4) err.Add(Math.Abs(Math.Log(Estimate(vFeat[i], i)) - vLog[i]));
                err.Sort();
                Out($"Değer tahmini: en yakın {ValueK} oyuncunun ortancası ({valued.Count} oyuncu arasından). Denetim ({err.Count} oyuncu, kendisi dışarıda): tipik hata ×{Math.Exp(err[err.Count / 2]):0.00} (ortanca), ×{Math.Exp(err[(int)(err.Count * 0.9)]):0.00} (%90).");
            }

            string dst = Path.Combine(gameDir, PlayerCsvLoader.GameFileName);
            var header = PlayerCsvLoader.Header();
            var caOf = new Dictionary<int, int>();
            int nEst = 0, nNoWage = 0, nNoEnd = 0, nNatural = 0, nCross = 0, nWb = 0, nWbMain = 0;
            using (var w = new StreamWriter(dst, false, new UTF8Encoding(true)))
            {
                w.NewLine = "\n";
                w.WriteLine(string.Join(",", header.Select(Q)));
                foreach (var r in sel.OrderBy(r => idOf[long.Parse(r[ph["UID"]], inv)]))
                {
                    var club = clubs[r[ph["ClubUID"]]];
                    int id = idOf[long.Parse(r[ph["UID"]], inv)];
                    // Mevki puanları
                    var rat = new Dictionary<Position, int>(); int wbR = 0, wbL = 0;
                    foreach (var part in r[ph["Positions"]].Split(';'))
                    {
                        var kv = part.Split(':'); if (kv.Length != 2) continue;
                        int v = I(kv[1]); if (v >= PositionFit.NaturalMin) v = 20;
                        string code = kv[0].Trim().ToUpperInvariant();
                        if (code == PositionRatingGen.WingBackRightCode) { wbR = v; continue; }   // kanat bek puanı ayrı yazılır; bek puanına katılmaz
                        if (code == PositionRatingGen.WingBackLeftCode) { wbL = v; continue; }
                        var gp = MapPos(code);
                        if (!rat.TryGetValue(gp, out var old) || v > old) rat[gp] = v;
                    }
                    string fmMain = r[ph["Position"]].Trim().ToUpperInvariant();
                    if (fmMain == PositionRatingGen.WingBackRightCode || fmMain == PositionRatingGen.WingBackLeftCode) nWbMain++;
                    var main = MapPos(fmMain);
                    rat[main] = 20;
                    // Kaleci ile saha mevkileri arasında puan yazılmaz (oyunda kaleci saha oyuncusu, saha oyuncusu kaleci olmaz)
                    foreach (var k in rat.Keys.Where(k => (k == Position.GK) != (main == Position.GK)).ToList()) { rat.Remove(k); nCross++; }
                    nNatural += rat.Count(kv => kv.Value >= 20) - 1;
                    if (main == Position.GK) { wbR = 0; wbL = 0; }
                    if (wbR >= 2) nWb++; if (wbL >= 2) nWb++;
                    string posText = string.Join(";", rat.OrderByDescending(kv => kv.Key == main).ThenByDescending(kv => kv.Value).ThenBy(kv => (int)kv.Key).Select(kv => $"{kv.Key}:{kv.Value}")
                        .Concat(new[] { (PositionRatingGen.WingBackRightCode, wbR), (PositionRatingGen.WingBackLeftCode, wbL) }.Where(x => x.Item2 >= 2).Select(x => $"{x.Item1}:{x.Item2}")));
                    long val = L(r[ph["Value"]]); string src = PlayerCsvLoader.ValueFromFm;
                    if (val <= 0) { val = (long)Math.Round(Estimate(Feat(r), -1) / 1000.0) * 1000; src = PlayerCsvLoader.ValueEstimated; nEst++; }
                    long wage = L(r[ph["Wage"]]); if (wage <= 0) nNoWage++;
                    int end = ContractYear(r[ph["ContractEnd"]], seasonYear); if (end <= 0) nNoEnd++;
                    string traits = string.Join(";", r[ph["Traits"]].Split(';').Select(t => t.Trim()).Where(t => t.Length > 0).Select(TraitName));
                    int ca = I(r[ph["CA"]]); caOf[id] = ca;
                    string lkey = clubLeague[r[ph["ClubUID"]]]; var lg = leagues[lkey];
                    var f = new List<string>
                    {
                        PlayerCsvLoader.FormatTag, id.ToString(inv), r[ph["UID"]], r[ph["Name"]], r[ph["BirthDate"]], r[ph["Age"]], r[ph["Nation"]], r[ph["Height"]], r[ph["LeftFoot"]], r[ph["RightFoot"]],
                        main.ToString(), posText, club[ch["Name"]], r[ph["Squad"]], lg.name, lg.country, lkey, ca.ToString(inv), r[ph["PA"]],
                        val.ToString(inv), src, wage > 0 ? wage.ToString(inv) : "", end > 0 ? end.ToString(inv) : "", traits
                    };
                    foreach (var a in attrs) f.Add(r[ph[AttrInfo.Name(a)]]);
                    foreach (var x in HiddenInfo.All) f.Add(r[ph[HiddenInfo.Name(x)]]);
                    w.WriteLine(string.Join(",", f.Select(Q)));
                }
            }
            int nYouth = sel.Count(r => r[ph["Squad"]] == PlayerCsvLoader.SquadYouth);
            Out($"Oyun dosyası: {Shown(dst)} — {sel.Count} oyuncu (A takım {sel.Count - nYouth}, alt takım {nYouth}), {sel.Select(r => r[ph["ClubUID"]]).Distinct().Count()} kulüp, {sel.Select(r => clubLeague[r[ph["ClubUID"]]]).Distinct().Count()} lig; {header.Length} sütun; {new FileInfo(dst).Length / 1e6:0.0} MB.");

            // ---- Lig kataloğu (oyunun kurulum ekranı okur) ----
            string dstCat = Path.Combine(gameDir, LeagueCatalog.FileName);
            var perLeague = sel.GroupBy(r => clubLeague[r[ph["ClubUID"]]]).ToDictionary(g => g.Key, g => g.ToList());
            bool IsCup(string[] r) => cupNames.Contains(clubs[r[ph["ClubUID"]]][ch["Name"]]);
            using (var w = new StreamWriter(dstCat, false, new UTF8Encoding(true)))
            {
                w.NewLine = "\n";
                w.WriteLine(string.Join(",", LeagueCatalog.Header.Select(Q)));
                foreach (var kv in leagues.OrderBy(k => k.Value.country, StringComparer.Ordinal).ThenBy(k => k.Value.tier).ThenBy(k => k.Key, StringComparer.Ordinal))
                {
                    var lp = perLeague.TryGetValue(kv.Key, out var l0) ? l0 : new List<string[]>();
                    var cup = lp.Where(IsCup).ToList();
                    w.WriteLine(string.Join(",", new[]
                    {
                        kv.Key, kv.Value.country, kv.Value.name, kv.Value.tier.ToString(inv), kv.Value.kind,
                        lp.Select(r => r[ph["ClubUID"]]).Distinct().Count().ToString(inv), lp.Count(r => r[ph["Squad"]] == PlayerCsvLoader.SquadFirst).ToString(inv), lp.Count(r => r[ph["Squad"]] == PlayerCsvLoader.SquadYouth).ToString(inv),
                        cup.Select(r => r[ph["ClubUID"]]).Distinct().Count().ToString(inv), cup.Count(r => r[ph["Squad"]] == PlayerCsvLoader.SquadFirst).ToString(inv), cup.Count(r => r[ph["Squad"]] == PlayerCsvLoader.SquadYouth).ToString(inv)
                    }.Select(Q)));
                }
            }
            {
                var cat = LeagueCatalog.Load(CsvReader.ReadFile(dstCat));
                var none = LeagueCatalog.Totals(cat, new List<string>()); var all = LeagueCatalog.Totals(cat, cat.Where(x => x.IsSelectable).Select(x => x.Key).ToList());
                Out($"Lig kataloğu: {Shown(dstCat)} — {cat.Count} satır: zorunlu {cat.Count(x => x.IsRequired)}, seçmeli {cat.Count(x => x.IsSelectable)}, yalnız kupa kulübü {cat.Count(x => x.Kind == LeagueInfo.Cup)}; {cat.Select(x => x.Country).Distinct().Count()} ülke.");
                Out($"  En küçük dünya (yalnız zorunlu ligler + kupa kulüpleri): {none.clubs} kulüp, A takım {none.players} + alt takım {none.youth} = {none.players + none.youth} oyuncu.");
                Out($"  En büyük dünya (bütün ligler): {all.leagues} lig, {all.clubs} kulüp, A takım {all.players} + alt takım {all.youth} = {all.players + all.youth} oyuncu.");
                var found = new HashSet<string>(sel.Select(r => clubs[r[ph["ClubUID"]]][ch["Name"]]), StringComparer.OrdinalIgnoreCase);
                var missingCup = cupNames.Where(n => !found.Contains(n)).OrderBy(n => n, StringComparer.Ordinal).ToList();
                Out($"  Kupa kulübü adları: {cupNames.Count}; dosyada bulunan {cupNames.Count - missingCup.Count}; bulunmayan {missingCup.Count}" + (missingCup.Count > 0 ? " (" + string.Join(", ", missingCup) + ")" : "") + ".");
            }
            Out($"Değer: FM'den {sel.Count - nEst}, tahmin {nEst}. Maaşı boş {nNoWage}, sözleşme bitişi boş {nNoEnd}. Ana mevkinin yanında natural (FM 18–20) mevki: {nNatural}; yazılmayan kaleci ↔ saha puanı: {nCross}. Kanat bek puanı (WBR / WBL, 2 ve üstü): {nWb} yer; ana mevkisi FM'de kanat bek olan {nWbMain} oyuncu (oyunda ana mevkisi bek).");

            // ---- Kalibrasyon: ham puan → CA'dan çıkan OVR (kantil eşleme) ----
            var world = new World(); PlayerCsvLoader.Load(world, CsvReader.ReadFile(dst));
            var raws = world.Players.Select(p => RatingCalculator.RawScore(p.Attributes, p.Position)).ToArray();
            var targets = world.Players.Select(p => RatingCalculator.OvrFromCaExact(caOf[p.Id])).ToArray();
            var knots = QuantileKnots(raws, targets, 50);
            GameConfig.Current.OvrCalibRaw = knots.Select(k => Math.Round(k.raw, 2)).ToArray();
            GameConfig.Current.OvrCalibOvr = knots.Select(k => Math.Round(k.ovr, 1)).ToArray();
            if (writeConfig) { GameConfig.Save(cfgPath); Out($"Kalibrasyon: {knots.Count} düğüm → {Shown(cfgPath)}"); }
            else Out($"Kalibrasyon: {knots.Count} düğüm (ayar dosyasına yazılmadı).");
            Out("  OvrCalibRaw=" + string.Join(",", GameConfig.Current.OvrCalibRaw.Select(v => v.ToString("0.##", inv))));
            Out("  OvrCalibOvr=" + string.Join(",", GameConfig.Current.OvrCalibOvr.Select(v => v.ToString("0.#", inv))));

            // ---- Denetim: dosya yeniden yüklenir (yeni kalibrasyonla) ----
            world = new World(); var lr = PlayerCsvLoader.Load(world, CsvReader.ReadFile(dst));
            Out("Yükleme: " + lr);
            foreach (var wn in lr.Warnings.Take(10)) Out("  uyarı: " + wn);
            var ps = world.Players.ToList();
            Out($"OVR = CA'nın karşılığı ({GameConfig.Current.OvrCaBase:0.##} + {GameConfig.Current.OvrCaSlope:0.###} × CA). Niteliklerden hesaplanan OVR ile farkı (kişisel düzeltme): ortalama mutlak {ps.Average(p => Math.Abs((double)p.OvrAdjust)):0.00}; " +
                $"|fark| ≤ 2: %{100.0 * ps.Count(p => Math.Abs(p.OvrAdjust) <= 2) / ps.Count:0.0}, ≤ 4: %{100.0 * ps.Count(p => Math.Abs(p.OvrAdjust) <= 4) / ps.Count:0.0}; en büyük {ps.Max(p => Math.Abs(p.OvrAdjust))}.");
            Out("  mevki   oyuncu  ort. fark  ort. mutlak");
            foreach (var g in ps.GroupBy(p => p.Position).OrderBy(g => (int)g.Key))
                Out($"  {g.Key,-6} {g.Count(),6}  {g.Average(p => (double)p.OvrAdjust),9:+0.00;-0.00}  {g.Average(p => Math.Abs((double)p.OvrAdjust)),10:0.00}");
            Out("Yıldız dağılımı (oyun başı; CA / gerçek PA):");
            for (double s = 5.0; s >= 1.0; s -= 0.5)
                Out($"  {s:0.0}★  CA {ps.Count(p => Math.Abs(p.BaseStars - s) < 1e-9),6}   PA {ps.Count(p => Math.Abs(p.PotentialStars - s) < 1e-9),6}");
            Out("En yüksek 15 (OVR · CA · potansiyel · değer · yıllık maaş):");
            foreach (var p in ps.OrderByDescending(p => p.Ovr).ThenByDescending(p => caOf[p.Id]).Take(15))
                Out($"  {p.Name,-26} {p.Position,-4} {p.Age,3}  OVR {p.Ovr}  CA {caOf[p.Id]}  pot {p.Potential}  {StarRating.Text(p.BaseStars),-5} {Money.Format(p.Value),10} {(p.ValueFromData ? "" : "(tahmin)"),-8} {Money.Format(p.Wage),9}");
            Out("Ligler (kulüp · A takım oyuncusu · alt takım oyuncusu · A takım ortalama OVR · A takım toplam değer · A takım toplam yıllık maaş):");
            foreach (var g in world.Clubs.GroupBy(c => c.LeagueKey).OrderByDescending(g => g.SelectMany(world.PlayersOf).Average(p => (double)p.Ovr)))
            {
                var lp = g.SelectMany(world.PlayersOf).ToList();
                Out($"  {g.Key,-46} {g.Count(),3} {lp.Count,5} {g.Sum(c => c.YouthPlayerIds.Count),5}  {lp.Average(p => (double)p.Ovr),5:0.0}  {Money.Format(lp.Sum(p => p.Value)),10}  {Money.Format(lp.Sum(p => p.Wage)),10}");
            }
            {
                var ys = world.Clubs.Where(c => c.YouthPlayerIds.Count > 0).Select(c => c.YouthPlayerIds.Count).OrderBy(n => n).ToList(); var yp = world.Clubs.SelectMany(world.YouthOf).ToList();
                Out($"Alt takımlar: {ys.Count} kulüpte (toplam {world.Clubs.Count}); kulüp başına ortanca {ys[ys.Count / 2]}, en çok {ys[ys.Count - 1]}; oyuncuların ortalama yaşı {yp.Average(p => (double)p.Age):0.0}, ortalama OVR {yp.Average(p => (double)p.Ovr):0.0}; {GameConfig.Current.U21MaxAge} yaşından büyük {yp.Count(p => p.Age > GameConfig.Current.U21MaxAge)}.");
            }
            File.WriteAllText(Path.Combine(oyun, "FM27_Oyun_Rapor.md"), "# FM27_Oyun.csv — üretim raporu\n\n```\n" + rep.ToString().Replace("\r", "") + "```\n", new UTF8Encoding(false));
            return 0;
        }

        private static Dictionary<string, int> Cols(string[] header) { var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); for (int i = 0; i < header.Length; i++) d[header[i].Trim()] = i; return d; }
        private static int I(string s) { s = (s ?? "").Trim(); return s.Length == 0 ? 0 : int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : (int)Math.Round(double.Parse(s, CultureInfo.InvariantCulture)); }
        private static long L(string s) { s = (s ?? "").Trim(); return s.Length == 0 ? 0 : long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : (long)Math.Round(double.Parse(s, CultureInfo.InvariantCulture)); }
        private static string Q(string v) { v ??= ""; return v.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v; }

        /// <summary>FM'in mevki kodu → oyunun mevkisi.</summary>
        private static Position MapPos(string fm)
        {
            switch ((fm ?? "").Trim().ToUpperInvariant())
            {
                case "GK": return Position.GK;
                case "DR": case "WBR": return Position.RB;
                case "DL": case "WBL": return Position.LB;
                case "DC": case "SW": return Position.CB;
                case "DM": return Position.CDM;
                case "MC": return Position.CM;
                case "AMC": return Position.CAM;
                case "MR": return Position.RM;
                case "ML": return Position.LM;
                case "AMR": return Position.RW;
                case "AML": return Position.LW;
                case "STC": return Position.ST;
                default: throw new FormatException($"bilinmeyen FM mevkisi: '{fm}'");
            }
        }

        /// <summary>Sözleşme bitiş tarihi ("2029-06-30") → bitiş yılı (sezon sonu): Haziran sonuna kadar o yıl, sonrası ertesi yıl; sezon başı yılından büyük değilse 0 (yok).</summary>
        private static int ContractYear(string date, int seasonYear)
        {
            if (!DateTime.TryParseExact((date ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return 0;
            int y = d.Month <= 6 ? d.Year : d.Year + 1;
            return y > seasonYear ? y : 0;
        }

        /// <summary>"runs_with_ball_often" → "Runs With Ball Often" (FM'in yazımı).</summary>
        private static string TraitName(string key) => string.Join(" ", key.Split('_').Where(x => x.Length > 0).Select(x => char.ToUpperInvariant(x[0]) + x.Substring(1)));

        /// <summary>Kantil düğümleri: iki dağılımın aynı kantilleri eşlenir (0…1 arası n eşit adım + ince kuyruklar); ham puan düğümleri kesin artandır.</summary>
        private static List<(double raw, double ovr)> QuantileKnots(double[] raws, double[] ovrs, int n)
        {
            var rs = raws.OrderBy(x => x).ToArray(); var os = ovrs.OrderBy(x => x).ToArray();
            var k = new List<(double, double)>(); double lastRaw = double.NegativeInfinity;
            var qs = new List<double>(); for (int i = 0; i <= n; i++) qs.Add((double)i / n);
            qs.AddRange(new[] { 0.002, 0.005, 0.01, 0.99, 0.995, 0.998, 0.999 });   // kuyruklar ince: en iyiler / en zayıflar sıkışmasın
            foreach (double q in qs.Distinct().OrderBy(x => x))
            {
                double r = Quant(rs, q), o = Quant(os, q);
                if (r <= lastRaw) continue;
                k.Add((r, o)); lastRaw = r;
            }
            return k;
        }
        private static double Quant(double[] sorted, double q)
        {
            if (sorted.Length == 0) return 0;
            double pos = q * (sorted.Length - 1); int lo = (int)Math.Floor(pos), hi = Math.Min(sorted.Length - 1, lo + 1);
            return sorted[lo] + (sorted[hi] - sorted[lo]) * (pos - lo);
        }
    }
}
