using System;
using System.IO;
using System.Linq;
using System.Text;
using SuperLig.Core.Commands;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using SuperLig.Core.Save;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;
using SuperLig.Core.WorldGen;

namespace SuperLig.ConsoleApp
{
    /// <summary>Çekirdeği Unity olmadan denemek için konsol: dünya kur, listele, birkaç gün ilerlet, kaydet/yükle.</summary>
    internal static class Program
    {
        /// <summary>Test yardımcısı: koltuğun bu haftası (bugün → pazar) dolu değilse hafta içi şablonuyla doldurur (menajer gibi) — pazartesi kilidi açılır.</summary>
        static void FillTrainingWeek(GameSession ses, World w, int seat)
        {
            var hc = w.GetHumanClub(seat); if (hc == null || ses.TrainingWeekFilled(hc)) return;
            int start = w.Calendar.DayIndex, end = start + (6 - (((int)w.Calendar.Today.DayOfWeek + 6) % 7));
            var days = new System.Collections.Generic.List<int>(); var am = new System.Collections.Generic.List<TrainingSession>(); var pm = new System.Collections.Generic.List<TrainingSession>();
            for (int d = start; d <= end; d++) { if (ses.IsMatchDay(hc.Id, d)) continue; var t = TrainingSchedule.DefaultFor(w.Settings.SeasonStart.AddDays(d).DayOfWeek); days.Add(d); am.Add(t.am); pm.Add(t.pm); }
            if (days.Count > 0) ses.Execute(new TrainingCommand { Seat = seat, Days = days.ToArray(), Am = am.ToArray(), Pm = pm.ToArray() });
        }

        /// <summary>Test yardımcısı: koltukların haftasını doldurup Continue der.</summary>
        static System.Collections.Generic.List<string> LeagueTop(World w, int n)
        {
            var pts = w.SuperLigClubs.ToDictionary(c => c.Id, c => (p: 0, gd: 0, pl: 0));
            foreach (var m in w.Fixture.Matches.Where(m => m.Played))
            {
                var h = pts[m.HomeClubId]; var a = pts[m.AwayClubId];
                int hp = m.HomeGoals > m.AwayGoals ? 3 : m.HomeGoals == m.AwayGoals ? 1 : 0, ap = m.AwayGoals > m.HomeGoals ? 3 : m.HomeGoals == m.AwayGoals ? 1 : 0;
                pts[m.HomeClubId] = (h.p + hp, h.gd + m.HomeGoals - m.AwayGoals, h.pl + 1); pts[m.AwayClubId] = (a.p + ap, a.gd + m.AwayGoals - m.HomeGoals, a.pl + 1);
            }
            return pts.OrderByDescending(k => k.Value.p).ThenByDescending(k => k.Value.gd).Take(n).Select((k, i) => $"{i + 1}. {w.GetClub(k.Key).Name} {k.Value.p}p ({k.Value.pl} maç, {k.Value.gd:+0;-0})").ToList();
        }

        static void Cont(GameSession ses, World w, params int[] seats)
        {
            foreach (int s in seats) FillTrainingWeek(ses, w, s);
            foreach (int s in seats) if (ses.LineupProblem(s) != null) ses.Execute(new LineupCommand { Seat = s, Op = LineupOp.AutoPick });   // maç günü kadro sorunu (sakat / cezalı) gün kilidi: denemede otomatik seçim
            foreach (int s in seats) ses.Execute(new ContinueCommand { Seat = s });
        }

        private static int Main(string[] args)
        {

            Console.OutputEncoding = Encoding.UTF8;

            // Araç: türetilmiş sütunları CSV'ye yaz — potansiyel, CA/PA yıldızı, niteliklerin FM ölçeği (_20) (bir kez; oyun CSV'den okur)
            //   SuperLig.Console csv-turet [kaynak.csv] [hedef.csv]   (hedef verilmezse kaynağın üzerine yazar)
            if (args.Length > 0 && (args[0].Equals("csv-turet", StringComparison.OrdinalIgnoreCase) || args[0].Equals("potansiyel-yaz", StringComparison.OrdinalIgnoreCase)))
            {
                string src = args.Length > 1 ? args[1] : FindCsv();
                if (src == null || !File.Exists(src)) { Console.Error.WriteLine("CSV bulunamadı."); return 1; }
                string dst = args.Length > 2 ? args[2] : src;
                string tmp = dst + ".tmp";
                int n = PotentialGenerator.WriteCsv(src, tmp, PotentialGenerator.CsvSeed);
                File.Copy(tmp, dst, true); File.Delete(tmp);
                Console.WriteLine($"{n} satır yazıldı → {dst}  (sütunlar: {PlayerCsvLoader.PotentialColumn}, {PlayerCsvLoader.CaStarsColumn}, {PlayerCsvLoader.PaStarsColumn}, Tackling, " +
                                  $"{GkAttributeGenerator.Generated.Length} kaleci ek niteliği, {HiddenInfo.Count} gizli nitelik, {Attributes.Count}× *{PlayerCsvLoader.FmSuffix}; seed {PotentialGenerator.CsvSeed})");
                return 0;
            }

            // Araç: MAÇ MOTORU KALİBRASYONU — SuperLig.Console mac-kalibrasyon [kaynak.csv] [maç sayısı] [seed]
            //   Kademe eşleşmeleri (üst/orta/alt), ev sahibi avantajı, stil matrisi, skor dağılımı, örnek maç haylaytları. Hedefler §9.
            if (args.Length > 0 && args[0].Equals("mac-kalibrasyon", StringComparison.OrdinalIgnoreCase))
            {
                string src = args.Length > 1 ? args[1] : FindCsv();
                if (src == null || !File.Exists(src)) { Console.Error.WriteLine("CSV bulunamadı."); return 1; }
                int n = args.Length > 2 && int.TryParse(args[2], out var nn) ? nn : 300;
                int sd = args.Length > 3 && int.TryParse(args[3], out var ss) ? ss : 7;
                MatchCalibration.Run(src, n, sd);
                return 0;
            }

            // Araç: GOL DAĞILIMI ve HAREKET YAYILIMI — SuperLig.Console gol-dagilim [kaynak.csv] [maç sayısı] [seed]
            if (args.Length > 0 && args[0].Equals("gol-dagilim", StringComparison.OrdinalIgnoreCase))
            {
                string src = args.Length > 1 ? args[1] : FindCsv();
                if (src == null || !File.Exists(src)) { Console.Error.WriteLine("CSV bulunamadı."); return 1; }
                int n = args.Length > 2 && int.TryParse(args[2], out var nn) ? nn : 60;
                int sd = args.Length > 3 && int.TryParse(args[3], out var ss) ? ss : 7;
                MatchCalibration.GoalDistribution(src, n, sd);
                return 0;
            }

            // Araç: bir oyuncunun mevki tablosu — SuperLig.Console mevki-bak <ad parçası> [kaynak.csv]
            //   Her mevki için: mevki puanı ve kademe, o mevkinin ağırlıklarıyla ham OVR, aşinalık cezası, yerdeki OVR ve yıldız; kanat bekler de. Yıldız neden farklı diye bakmak için.
            if (args.Length > 1 && args[0].Equals("mevki-bak", StringComparison.OrdinalIgnoreCase))
            {
                string src = args.Length > 2 ? args[2] : FindCsv();
                if (src == null || !File.Exists(src)) { Console.Error.WriteLine("CSV bulunamadı."); return 1; }
                var pw = new World();
                PlayerCsvLoader.Load(pw, CsvReader.ReadFile(src));
                HiddenAttributeGenerator.Assign(pw, PotentialGenerator.CsvSeed, log: false);
                PositionRatingGen.AssignMissing(pw, PotentialGenerator.CsvSeed);
                foreach (var p in pw.Players.Where(x => x.Name.IndexOf(args[1], StringComparison.OrdinalIgnoreCase) >= 0).Take(5))
                {
                    Console.WriteLine($"{p.Name} ({PositionFormat.Fm(p.Position, p.AltPositions)}, {p.Age}, {(p.PreferredFoot == Foot.Left ? "sol" : "sağ")} ayak) OVR {p.Ovr} = {p.CurrentStars:0.0}★ · doğal tavan {PositionFit.NaturalCeiling(p)} · {PositionRatingGen.ToCsv(p)}");
                    Console.WriteLine("  mevki      puan  kademe        ham OVR  ceza  OVR  yıldız  anahtar nitelikler (kırmızı)   (natural olmayan mevkide ham OVR doğal tavanla sınırlı)");
                    foreach (Position pos in Enum.GetValues(typeof(Position)))
                    {
                        if (pos == Position.CF) continue;
                        int rt = (pos == Position.GK) != p.IsGoalkeeper ? 1 : p.PosRating(pos);
                        var red = RatingCalculator.WeightsOf(pos).Where(w => p.Attributes.Fm(w.a) < 10).Select(w => $"{AttrInfo.Code(w.a)} {p.Attributes.Fm(w.a)}").ToList();
                        Console.WriteLine($"  {PositionFormat.Fm(pos, Array.Empty<Position>()),-9} {rt,4}  {PositionRatingGen.Level(rt),-12} {p.OvrAt(pos),7}  {PositionFit.Penalty(p, pos),4}  {PositionFit.OvrAt(p, pos),3}  {PositionFit.StarsAt(p, pos),5:0.0}★  {string.Join(", ", red)}");
                    }
                    foreach (bool right in new[] { false, true })
                    {
                        int rt = PositionFit.WingBackRating(p, right);
                        Console.WriteLine($"  {(right ? "WB (R)" : "WB (L)"),-9} {rt,4}  {PositionRatingGen.Level(rt),-12} {p.OvrAt(right ? Position.RB : Position.LB),7}  {PositionFit.Penalty(rt),4}  {PositionFit.WingBackOvr(p, right),3}  {PositionFit.WingBackStars(p, right),5:0.0}★");
                    }
                    Console.WriteLine();
                }
                return 0;
            }

            // Araç: mevki puanları sütununu yaz — SuperLig.Console mevki-yaz [kaynak.csv] [hedef.csv]
            //   Yalnızca Positions_FM sütununu ekler/günceller, diğer sütunlara DOKUNMAZ (csv-turet EA formatı içindir; FM dosyasına uygulanmaz). Var olan elle düzenlemeler korunur; "yeniden" eklenirse hepsi baştan üretilir.
            if (args.Length > 0 && args[0].Equals("mevki-yaz", StringComparison.OrdinalIgnoreCase))
            {
                string src = args.Length > 1 ? args[1] : FindCsv();
                if (src == null || !File.Exists(src)) { Console.Error.WriteLine("CSV bulunamadı."); return 1; }
                string dst = args.Length > 2 ? args[2] : src;
                var pw = new World();
                PlayerCsvLoader.Load(pw, CsvReader.ReadFile(src));
                HiddenAttributeGenerator.Assign(pw, PotentialGenerator.CsvSeed, log: false);   // Versatility (CSV'de varsa oradan)
                bool redo = args.Any(a => a.Equals("yeniden", StringComparison.OrdinalIgnoreCase));   // "yeniden": sütundaki değerleri atıp hepsini baştan üret
                if (redo) foreach (var p in pw.Players) p.PositionRatings.Clear();
                int gen = PositionRatingGen.AssignMissing(pw, PotentialGenerator.CsvSeed);
                var byId = pw.Players.ToDictionary(p => p.Id);
                var rows = CsvReader.ReadFile(src).ToList();
                var header = rows[0].Select(h => h.Trim()).ToList();
                int iId = header.FindIndex(h => h.Equals("ID", StringComparison.OrdinalIgnoreCase));
                int iCol = header.FindIndex(h => h.Equals(PositionRatingGen.CsvColumn, StringComparison.OrdinalIgnoreCase));
                if (iCol < 0) { header.Add(PositionRatingGen.CsvColumn); iCol = header.Count - 1; }
                string Q(string v) { v ??= ""; return v.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v; }
                string tmp = dst + ".tmp"; int n = 0;
                using (var w = new StreamWriter(tmp, false, new UTF8Encoding(true)))
                {
                    w.WriteLine(string.Join(",", header.Select(Q)));
                    for (int r = 1; r < rows.Count; r++)
                    {
                        var f = rows[r].ToList();
                        if (f.Count == 1 && string.IsNullOrWhiteSpace(f[0])) continue;
                        while (f.Count < header.Count) f.Add("");
                        if (iId >= 0 && int.TryParse(f[iId].Trim(), out var id) && byId.TryGetValue(id, out var p)) f[iCol] = PositionRatingGen.ToCsv(p);
                        w.WriteLine(string.Join(",", f.Select(Q))); n++;
                    }
                }
                File.Copy(tmp, dst, true); File.Delete(tmp);
                Console.WriteLine($"{n} satır yazıldı → {dst}  (Positions_FM: {gen} oyuncuya üretildi, {pw.Players.Count - gen} oyuncuda sütundan korundu)");
                return 0;
            }

            // Araç: ad araması denemesi — SuperLig.Console ara "kyl mba" gundogan ...  (PlayerSearch: aksan/büyük-küçük duyarsız, parçalı)
            if (args.Length > 1 && args[0].Equals("ara", StringComparison.OrdinalIgnoreCase))
            {
                string src = FindCsv(); if (src == null) { Console.Error.WriteLine("CSV bulunamadı."); return 1; }
                var w = new World(); PlayerCsvLoader.Load(w, CsvReader.ReadFile(src));
                foreach (var q in args.Skip(1))
                    Console.WriteLine($"{q,-14} → {string.Join(", ", PlayerSearch.Find(w.Players, q, 5).Select(p => $"{p.Name} ({p.SourceOvr})"))}");
                return 0;
            }

            // Araç: benzer oyuncu — SuperLig.Console benzer <ad> [<ad> …]: ikame mantığının (SquadFiller.Distance) en yakın 6 adayı (aynı mevki, OVR ±3, yaş ±6 gevşetilerek)
            if (args.Length > 1 && args[0].Equals("benzer", StringComparison.OrdinalIgnoreCase))
            {
                string src = FindCsv(); if (src == null) { Console.Error.WriteLine("CSV bulunamadı."); return 1; }
                GameConfig.Load(Path.Combine(Path.GetDirectoryName(src), GameConfig.FileName));
                var w = new World(); PlayerCsvLoader.Load(w, CsvReader.ReadFile(src));
                foreach (var q in args.Skip(1))
                {
                    var p = PlayerSearch.Find(w.Players, q, 1).FirstOrDefault(); if (p == null) { Console.WriteLine($"{q}: bulunamadı"); continue; }
                    Console.WriteLine($"{p.Name} ({p.Position} {p.Ovr}, {p.Age}, {(p.ClubId.HasValue ? w.GetClub(p.ClubId.Value).Name : "serbest")}):");
                    var list = w.Players.Where(x => x.Id != p.Id && x.Position == p.Position && Math.Abs(x.Ovr - p.Ovr) <= 3 && Math.Abs(x.Age - p.Age) <= 6)
                        .Select(x => (x, dist: SquadFiller.Distance(p, x, p.Position)))
                        .OrderBy(t => t.dist + 0.6 * Math.Abs(t.x.Ovr - p.Ovr) + 0.15 * Math.Abs(t.x.Age - p.Age)).Take(6);
                    foreach (var (x, dist) in list) Console.WriteLine($"   {dist,5:0.00}  {x.Name,-26} {x.Position} {x.Ovr} {x.Age,3}  {(x.ClubId.HasValue ? w.GetClub(x.ClubId.Value).Name : "serbest")}");
                }
                return 0;
            }

            // Araç: FM23 birleştirme — SuperLig.Console csv-fm [EA.csv] [FM2023_players.csv] ["FM 2023_limited.csv"] [hedef.csv]
            //   Kimlik EA'dan, nitelikler FM23'ten (eşleşen), kalibre EA (eşleşmeyen); OVR yeniden (kalibrasyon GameConfig.json'a yazılır); rapor Data/FM_Birlestirme_Raporu.md
            if (args.Length > 0 && args[0].Equals("csv-fm", StringComparison.OrdinalIgnoreCase))
            {
                string eaCsv = args.Length > 1 ? args[1] : FindEaCsv(); if (eaCsv == null || !File.Exists(eaCsv)) { Console.Error.WriteLine("EA CSV bulunamadı."); return 1; }
                string dir = Path.GetDirectoryName(Path.GetFullPath(eaCsv));
                string fmBig = args.Length > 2 ? args[2] : Path.Combine(dir, "FM2023_players.csv");
                string fmLim = args.Length > 3 ? args[3] : Path.Combine(dir, "FM 2023_limited.csv");
                string dst = args.Length > 4 ? args[4] : Path.Combine(dir, PlayerCsvLoader.MergedFileName);
                if (!File.Exists(fmBig) || !File.Exists(fmLim)) { Console.Error.WriteLine($"FM dosyaları bulunamadı: {fmBig} / {fmLim}"); return 1; }
                string cfg = Path.Combine(dir, GameConfig.FileName);
                GameConfig.Load(cfg);
                var sw0 = System.Diagnostics.Stopwatch.StartNew();
                var res = FmMerge.Run(eaCsv, fmBig, fmLim, dst, Path.Combine(dir, "FM_Birlestirme_Raporu.md"), cfg);
                Console.WriteLine($"{res.Players} oyuncu; eşleşme tam {res.Exact} + bulanık {res.Fuzzy}, eşleşmeyen {res.Unmatched} ({sw0.ElapsedMilliseconds} ms)");
                Console.WriteLine($"→ {dst}\n→ rapor: {Path.Combine(dir, "FM_Birlestirme_Raporu.md")}\n→ OVR kalibrasyonu: {cfg}");
                return 0;
            }

            // Araç: tek kişilik akış denemesi — SuperLig.Console tek [csv]: 1 insan + 19 gerçek kulüp; draft'ta açık artırma olmaz, doğrudan pazarlık
            if (args.Length > 0 && args[0].Equals("tek", StringComparison.OrdinalIgnoreCase))
            {
                string src = args.Length > 1 ? args[1] : FindCsv(); if (src == null) { Console.Error.WriteLine("CSV bulunamadı."); return 1; }
                GameConfig.Load(Path.Combine(Path.GetDirectoryName(src), GameConfig.FileName));
                GameLog.Start(Path.Combine(AppContext.BaseDirectory, "SuperLig-tek.log"), "tek kişilik deneme");
                var st1 = new WorldSettings { Seed = 7, HumanCount = 1 };
                var w1 = WorldBuilder.Build(CsvReader.ReadFile(src), st1, out var rep1);
                Console.WriteLine($"Tek kişilik: insan {w1.HumanCount}, Süper Lig kulüp {w1.SuperLigClubs.Count()} (gerçek {w1.SuperLigClubs.Count(c => !c.IsHuman)}); kura: {rep1.Log.First(l => l.StartsWith("Kura"))}");
                var ses = new GameSession(w1, occupiedSeats: 1);
                ses.Execute(new SetManagerNameCommand { Seat = 0, ManagerName = "Tulga", ClubName = "Yeşilköy SK" });
                ses.Execute(new SetBudgetCommand { Seat = 0, Facilities = 20_000_000, Scout = 12_500_000, Coach = 17_500_000, Youth = 25_000_000 });
                DraftGenerator.Start(w1, ses.SeatOccupied, 7);
                var d1 = w1.Draft.Seats[0];
                Console.WriteLine("Ön seçim gönder: " + (ses.Execute(new DraftPicksSubmitCommand { Seat = 0 }).Message ?? "ok") + $" → liste {d1.Offered.Count}");
                var gks = d1.Offered.Where(id => w1.GetPlayer(id).Position == Position.GK).Take(2);
                foreach (var id in gks.Concat(d1.Offered.Where(id => w1.GetPlayer(id).Position != Position.GK).Take(18))) ses.Execute(new DraftToggleCommand { Seat = 0, PlayerId = id });
                Console.WriteLine($"Liste gönder: {(ses.Execute(new DraftSubmitCommand { Seat = 0 }).Message ?? "ok")} → evre {w1.Draft.Stage} (açık artırma {w1.Draft.Auction.Count} oyuncu), istek {d1.Wish.Count}");
                var first = d1.Wish.First(); var n1 = ses.GetNegotiation(0, first);
                Console.WriteLine("  pazarlık: " + ses.Execute(new NegotiateOfferCommand { Seat = 0, PlayerId = first, Fee = n1.FeeAsk, Wage = n1.WageAsk }).Message);
                Console.WriteLine("Pazarlık bitir: " + (ses.Execute(new NegotiationDoneCommand { Seat = 0 }).Message ?? "ok") + $" → evre {w1.Draft.Stage}, kadro {w1.GetHumanClub(0).PlayerIds.Count} + U21 {w1.GetHumanClub(0).YouthPlayerIds.Count}, transfer {w1.Draft.Transfers.Count}");
                int q1 = ses.Inbox[0].FindIndex(m => m.Pending && m.ActionKey == GameSession.AskAssistantFriendlies); if (q1 >= 0) ses.Execute(new InboxReplyCommand { Seat = 0, MessageIndex = q1, Yes = false });
                for (int i = 0; i < 3; i++) Cont(ses, w1, 0);
                Console.WriteLine($"3 Continue: {w1.Calendar.Today:dd.MM.yyyy}");
                return 0;
            }

            // Araç: ağ denemesi — SuperLig.Console net [csv] [port]: aynı süreçte host + 2 TCP istemci (loopback); Hello/Welcome anlık görüntü, kurulum komutları ağdan,
            //   durum özeti (hash) karşılaştırması, red yolu, kopma + aynı token ile geri dönme, draft ön seçimleri ve Continue
            if (args.Length > 0 && args[0].Equals("net", StringComparison.OrdinalIgnoreCase))
            {
                string src = args.Length > 1 ? args[1] : FindCsv(); if (src == null) { Console.Error.WriteLine("CSV bulunamadı."); return 1; }
                int port = args.Length > 2 && int.TryParse(args[2], out var pp) ? pp : 7799;
                return NetTest.Run(src, port);
            }

            string csv = args.Length > 0 ? args[0] : FindCsv();
            if (csv == null || !File.Exists(csv)) { Console.Error.WriteLine("CSV bulunamadı. Kullanım: SuperLig.Console <FC26_Oyuncular_Duzeltilmis.csv> [seed]"); return 1; }
            Console.WriteLine("Ayar: " + GameConfig.Load(Path.Combine(Path.GetDirectoryName(csv), GameConfig.FileName)) + " → " + GameConfig.Current);
            int seed = args.Length > 1 && int.TryParse(args[1], out var s) ? s : 2026;
            if (seed == 0) seed = Environment.TickCount & 0x7fffffff;   // 0 = her çalıştırmada yeni kura
            // HIZLI MOD (SuperLig.Console <csv> hizli): kural denemeleri (draft, imza, maç günü, finans, sakatlık, kadro, kayıt) koşar; lig maçlarıyla dolu uzun bölümler (sezon günleri, ay sonu faizi, Ocak pencere açılışı) atlanır — ~1–2 dk. Tam deneme motor / sezon akışı değişince.
            bool quick = args.Any(a => a.Equals("hizli", StringComparison.OrdinalIgnoreCase));
            if (quick) Console.WriteLine("HIZLI MOD: sezon günleri 40'a iner (lig maçı yok), ay sonu faizi ve Ocak pencere açılışı atlanır");

            // Günlük: konsolun kendi bin klasörüne (proje klasörlerini kirletmesin); oyunda proje kökü / exe yanı
            string logPath = Path.Combine(AppContext.BaseDirectory, "SuperLig.log");
            GameLog.Start(logPath, "SuperLig günlüğü — konsol testi");
            Console.WriteLine("Günlük: " + GameLog.Path);

            // DMATH: platformdan bağımsız matematik — bu makinede System.Math ile karşılaştırma (göreli hata ≤ 1e-13; determinizm bit bit, platformlar arası)
            {
                var r0 = new Random(5); double eExp = 0, eLog = 0, eSin = 0, eCos = 0, eAtan = 0, ePow = 0;
                for (int i = 0; i < 200000; i++)
                {
                    double x = (r0.NextDouble() - 0.5) * 1400; eExp = Math.Max(eExp, Math.Abs(DMath.Exp(x) - Math.Exp(x)) / Math.Max(1e-300, Math.Exp(x)));
                    double y = Math.Exp((r0.NextDouble() - 0.5) * 1380); eLog = Math.Max(eLog, Math.Abs(DMath.Log(y) - Math.Log(y)) / Math.Max(1e-12, Math.Abs(Math.Log(y))));
                    double a = (r0.NextDouble() - 0.5) * 2000; eSin = Math.Max(eSin, Math.Abs(DMath.Sin(a) - Math.Sin(a))); eCos = Math.Max(eCos, Math.Abs(DMath.Cos(a) - Math.Cos(a)));
                    double ya = (r0.NextDouble() - 0.5) * 200, xa = (r0.NextDouble() - 0.5) * 200; eAtan = Math.Max(eAtan, Math.Abs(DMath.Atan2(ya, xa) - Math.Atan2(ya, xa)));
                    double b = r0.NextDouble() * 50 + 0.01, c = (r0.NextDouble() - 0.5) * 20; ePow = Math.Max(ePow, Math.Abs(DMath.Pow(b, c) - Math.Pow(b, c)) / Math.Pow(b, c));
                }
                bool ok = eExp < 1e-13 && eLog < 1e-13 && eSin < 1e-13 && eCos < 1e-13 && eAtan < 1e-13 && ePow < 1e-12 && DMath.Atan2(0, 0) == 0 && DMath.Exp(0) == 1 && DMath.Log(1) == 0 && DMath.Sin(0) == 0 && DMath.Cos(0) == 1;
                Console.WriteLine($"DMath (System.Math'e göre en büyük hata): exp {eExp:0.0e0} · log {eLog:0.0e0} · sin {eSin:0.0e0} · cos {eCos:0.0e0} · atan2 {eAtan:0.0e0} · pow {ePow:0.0e0} → {(ok ? "OK" : "HATA")}");
            }
            var settings = new WorldSettings { Seed = seed, HumanCount = 2 };   // ana deneme iki menajerle (boş koltuk kulübü kalmasın)
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var world = WorldBuilder.Build(CsvReader.ReadFile(csv), settings, out var report);
            Console.WriteLine($"Dünya kuruldu ({sw.ElapsedMilliseconds} ms), seed {seed}");
            foreach (var l in report.Log) Console.WriteLine("  " + l);
            Console.WriteLine();

            // 20 takım
            Console.WriteLine("SÜPER LİG");
            foreach (var c in world.SuperLigClubs.OrderBy(c => c.IsHuman).ThenBy(c => c.Tier).ThenByDescending(c => c.Best11(world)))
                Console.WriteLine($"  {c.Name,-22} {c.Country,-10} {(c.IsHuman ? "İNSAN" : c.Tier.ToString()),-6} Best11 {c.Best11(world),5:0.0}  kadro {c.PlayerIds.Count}");
            Console.WriteLine();

            // Örnek kadro
            var sample = world.SuperLigClubs.First(c => !c.IsHuman);
            Console.WriteLine($"KADRO: {sample.Name}  (OVR yalnızca burada kontrol için görünür; nitelikler 1–20)");
            var show = new[] { Attr.Finishing, Attr.ShortPassing, Attr.Dribbling, Attr.Tackling, Attr.SprintSpeed, Attr.Strength, Attr.GkReflexes };
            Console.WriteLine($"  {"Ad",-24} {"Yaş",3} {"Mev",-4} {"Alt",-10} {string.Join(" ", show.Select(a => $"{AttrInfo.Code(a),3}"))}  CA   OVR(CSV)");
            foreach (var p in world.PlayersOf(sample).OrderBy(p => p.Position).ThenByDescending(p => p.Ovr))
            {
                string alt = string.Join("/", p.AltPositions);
                string vals = string.Join(" ", show.Select(a => $"{p.Attributes.Fm(a),3}"));
                Console.WriteLine($"  {p.Name,-24} {p.Age,3} {p.Position,-4} {alt,-10} {vals}  {StarRating.Text(p.CurrentStars),-5} {p.Ovr,3}({p.SourceOvr})");
            }
            Console.WriteLine();

            // Havuz özeti
            var pool = world.TransferPool.ToList();
            Console.WriteLine($"Transfer havuzu: {pool.Count} oyuncu; ≤21 yaş & OVR<70: {pool.Count(p => p.Age <= 21 && p.Ovr < 70)}");
            Console.WriteLine();

            // Oturum: 2 insan koltuğu (draft + açık artırma denemesi), birkaç gün ilerlet
            var session = new GameSession(world, occupiedSeats: 2);
            session.Execute(new SetManagerNameCommand { Seat = 0, ManagerName = "Tulga", ClubName = "Yeşilköy SK" });
            session.Execute(new SetBudgetCommand { Seat = 0, Facilities = 20_000_000, Scout = 12_500_000, Coach = 17_500_000, Youth = 17_500_000 });   // varsayılanlar (orta nokta)
            session.Execute(new SetManagerNameCommand { Seat = 1, ManagerName = "Mehmet", ClubName = "Florya FK" });
            session.Execute(new SetBudgetCommand { Seat = 1, Facilities = 30_000_000, Scout = 20_000_000, Coach = 25_000_000, Youth = 30_000_000 });   // üst sınırlar
            // Hazır amblem: ilk seçen alır, aynı amblem ikinci koltukta reddedilir; başka amblem kabul
            var b1 = session.Execute(new SetupClubCommand { Seat = 0, ManagerName = "Tulga", ClubName = "Yeşilköy SK", ShortName = "YSK", PrimaryColor = "#C0262E", SecondaryColor = "#FFFFFF", StadiumName = "", BadgeId = "crest01" });
            var b2 = session.Execute(new SetupClubCommand { Seat = 1, ManagerName = "Mehmet", ClubName = "Florya FK", ShortName = "FLO", PrimaryColor = "#1F4FBF", SecondaryColor = "#FFFFFF", StadiumName = "", BadgeId = "crest01" });
            var b3 = session.Execute(new SetupClubCommand { Seat = 1, ManagerName = "Mehmet", ClubName = "Florya FK", ShortName = "FLO", PrimaryColor = "#1F4FBF", SecondaryColor = "#FFFFFF", StadiumName = "", BadgeId = "crest02" });
            Console.WriteLine($"Amblem: koltuk 0 crest01 ok={b1.Ok} · koltuk 1 aynı amblem ok={b2.Ok} ({b2.Message}) · koltuk 1 crest02 ok={b3.Ok} → {world.GetHumanClub(0).BadgeId}/{world.GetHumanClub(1).BadgeId}");
            DraftGenerator.Start(world, session.SeatOccupied, seed);
            var dl = world.Draft.Seats[0];
            // 1) Ön seçim: arama ile 3 oyuncu (2'si A bandından → scout listesinden düşer, 1'i B bandından → yerine aynı banttan başkası)
            var picks = world.Players.Where(p => p.Ovr >= 86 && !(p.ClubId.HasValue && world.GetClub(p.ClubId.Value).IsHuman)).OrderByDescending(p => p.Value).Take(2)
                .Concat(world.Players.Where(p => p.Ovr == 80 && p.Age > 21).OrderByDescending(p => p.Value).Take(1)).ToList();
            foreach (var p in picks) Console.WriteLine("  ön seçim: " + session.Execute(new DraftToggleCommand { Seat = 0, PlayerId = p.Id }).Message + $" — {p.Name} {p.Ovr} {Money.Format(p.Value)}");
            Console.WriteLine("Ön seçim gönder: " + (session.Execute(new DraftPicksSubmitCommand { Seat = 0 }).Message ?? "ok") + $" → adım {dl.Phase}");
            Console.WriteLine($"Scout listesi: {dl.Offered.Count} oyuncu (A {dl.BandCounts[0]}, B {dl.BandCounts[1]}, C {dl.BandCounts[2]}, D {dl.BandCounts[3]}; A'dan düşen ön seçim {dl.ReplacedInBandA}); " +
                              $"ön seçimler listede mi: {picks.Any(p => dl.IsOffered(p.Id))}; ilk 5: " +
                              string.Join(", ", dl.Offered.Take(5).Select(id => { var p = world.GetPlayer(id); return $"{p.Name} {p.Ovr} {Money.Format(p.Value)}"; })));
            // Bilgi dereceleri: listeden örnekler (herkese aynı görünür; imza açar)
            var hk = world.GetHumanClub(0);
            Console.WriteLine("Bilgi örnekleri (INFO · CA aralığı · Finishing aralığı): " + string.Join(" | ", dl.Offered.Take(10).Select(id =>
            {
                var p = world.GetPlayer(id); var ca = Knowledge.CaRange(world, hk, p); var fr = Knowledge.AttrRange(world, hk, p, Attr.Finishing);
                return $"{p.Name.Split(' ').Last()} {Knowledge.InfoLabel(world, hk, p)} {ca.low:0.#}–{ca.high:0.#}★ {fr.low}–{fr.high}";
            })));
            {
                var fp = dl.Offered.Select(world.GetPlayer).First(p => Knowledge.InfoLabel(world, hk, p) == "fair");
                Console.WriteLine($"Nitelik sapması ({fp.Name}, fair, temel sınıf {Knowledge.AttrClass(world, hk, fp)}): " + string.Join(" ", new[] { Attr.Finishing, Attr.ShortPassing, Attr.Dribbling, Attr.Tackling, Attr.SprintSpeed, Attr.Strength, Attr.Stamina, Attr.Heading, Attr.LongPassing, Attr.Vision }
                    .Select(a => { var (lo, hi) = Knowledge.AttrRange(world, hk, fp, a); return $"{AttrInfo.Code(a)} {lo}–{hi}"; })));
                var allAttrs = AttrInfo.Groups.SelectMany(g => g.attrs).ToList();
                foreach (var lbl in new[] { "good", "fair", "vague" })
                {
                    var ps = dl.Offered.Select(world.GetPlayer).Where(p => Knowledge.InfoLabel(world, hk, p) == lbl).ToList();
                    var cnt = new int[Knowledge.AttrClasses + 1];
                    foreach (var p in ps) foreach (var a in allAttrs) cnt[Knowledge.AttrClass(world, hk, p, a)]++;
                    int tot = cnt.Sum();
                    Console.WriteLine($"  {lbl,-5} ({ps.Count} oyuncu) nitelik sınıfı dağılımı: " + string.Join("  ", Enumerable.Range(1, Knowledge.AttrClasses).Select(k => $"S{k} %{100.0 * cnt[k] / Math.Max(1, tot):0}")));
                }
            }
            // 2) Scout listesinden tamamla (liste dışı deneme reddedilmeli)
            var outsider = world.Players.First(p => p.Ovr == 78 && !dl.IsOffered(p.Id) && !(p.ClubId.HasValue && world.GetClub(p.ClubId.Value).IsHuman));
            Console.WriteLine("  liste dışı ekleme: " + session.Execute(new DraftToggleCommand { Seat = 0, PlayerId = outsider.Id }).Message);
            foreach (var id in dl.Offered.Where(id => world.GetPlayer(id).Ovr < 80).Take(23)) session.Execute(new DraftToggleCommand { Seat = 0, PlayerId = id });
            foreach (var id in dl.Offered.Where(id => world.GetPlayer(id).IsGoalkeeper && !dl.InWish(id)).Take(2)) session.Execute(new DraftToggleCommand { Seat = 0, PlayerId = id });
            Console.WriteLine("Draft gönder (0): " + (session.Execute(new DraftSubmitCommand { Seat = 0 }).Message ?? "ok") + $" — adım {dl.Phase}, liste {dl.Wish.Count} (ön seçim {dl.PrePicks.Count})");
            // Koltuk 1: ön seçim bütçe sınırı (bütçeyi aşan ön seçim reddedilir), sonra koltuk 0'ın üçüncü ön seçimini (Fermín) kendi ön seçimi yapar → çekişmeli: herkes gönderince
            // koltuk 0'ın çekişmesiz 2 ön seçimi hemen imzalanır, çekişmeli olan iki listede kalır (açık artırmaya gider); scout listesinden 25 oyuncu, bunların 6'sı koltuk 0'ın listesinden
            {
                var hc1 = world.GetHumanClub(1); long budget1 = hc1.TransferBudget;
                var expensive = world.Players.Where(p => !(p.ClubId.HasValue && world.GetClub(p.ClubId.Value).IsHuman) && !dl.InWish(p.Id)).OrderByDescending(p => p.Value + p.Wage).ToList();
                long acc = 0; int added = 0; CommandResult refused = null;
                foreach (var p in expensive) { var r = session.Execute(new DraftToggleCommand { Seat = 1, PlayerId = p.Id }); if (r.Ok) { acc += p.Value + p.Wage; added++; } else { refused = r; break; } }
                bool capOk = refused != null && acc <= budget1 && refused.Message.Contains("own picks must fit");
                Console.WriteLine($"Ön seçim bütçe sınırı (koltuk 1, bütçe {Money.Format(budget1)}): {added} pahalı ön seçim sığdı ({Money.Format(acc)}), sonraki reddedildi: {refused?.Message ?? "REDDEDİLMEDİ"} → {(capOk ? "OK" : "HATA")}");
                foreach (var id in world.Draft.Seats[1].PrePicks.ToList()) session.Execute(new DraftToggleCommand { Seat = 1, PlayerId = id });   // temizle
            }
            var contestedPick = picks[2]; Console.WriteLine("  koltuk 1 çekişmeli ön seçim: " + session.Execute(new DraftToggleCommand { Seat = 1, PlayerId = contestedPick.Id }).Message + $" — {contestedPick.Name}");
            long budget0Before = hk.TransferBudget; long uncontestedCost = picks.Take(2).Sum(p => p.Value); int wish0Before = dl.Wish.Count;
            session.Execute(new DraftPicksSubmitCommand { Seat = 1 });
            bool ownOk = hk.PlayerIds.Count == 2 && dl.PrePicks.Count == 1 && dl.InWish(contestedPick.Id) && dl.Wish.Count == wish0Before - 2 && hk.TransferBudget == budget0Before - uncontestedCost && hk.PlayerIds.All(id => !dl.InWish(id)) && world.Draft.Stage == DraftStage.Lists;
            Console.WriteLine($"Ön seçim çözümü: koltuk 0 kadro {hk.PlayerIds.Count} (ön seçim 3, çekişmeli 1 listede kaldı), kasa {Money.Format(budget0Before)} → {Money.Format(hk.TransferBudget)} (bonservis {Money.Format(uncontestedCost)}), liste {wish0Before} → {dl.Wish.Count}; evre {world.Draft.Stage} → {(ownOk ? "OK" : "HATA")}");
            var d2 = world.Draft.Seats[1];
            foreach (var id in dl.Wish.Where(id => d2.IsOffered(id)).Take(6)) session.Execute(new DraftToggleCommand { Seat = 1, PlayerId = id });
            foreach (var id in d2.Offered.Where(id => world.GetPlayer(id).IsGoalkeeper && !d2.InWish(id) && !dl.InWish(id)).Take(2)) session.Execute(new DraftToggleCommand { Seat = 1, PlayerId = id });
            foreach (var id in d2.Offered.Where(id => !d2.InWish(id) && !dl.InWish(id) && world.GetPlayer(id).Ovr < 82).Take(25 - d2.Wish.Count)) session.Execute(new DraftToggleCommand { Seat = 1, PlayerId = id });
            bool dotsBefore0 = session.SeatDone(0), dotsBefore1 = session.SeatDone(1);   // hazır noktaları: liste evresinde gönderene göre (koltuk 0 gönderdi, 1 henüz değil)
            Console.WriteLine("Draft gönder (1): " + (session.Execute(new DraftSubmitCommand { Seat = 1 }).Message ?? "ok") + $" — liste {d2.Wish.Count}; evre {world.Draft.Stage}, çakışan {world.Draft.Auction.Count}, sıra koltuk {world.Draft.AuctionTurnSeat}");
            bool dotsOk = dotsBefore0 && !dotsBefore1 && (world.Draft.Stage != DraftStage.AuctionPrep || (!session.SeatDone(0) && !session.SeatDone(1)));
            Console.WriteLine($"  hazır noktaları (SeatDone): liste evresi 0={dotsBefore0} 1={dotsBefore1}; {world.Draft.Stage} evresi 0={session.SeatDone(0)} 1={session.SeatDone(1)} → {(dotsOk ? "OK" : "HATA")}");
            // KREDİ (açık artırma öncesi ara sayfa): koltuk 0 önce limit üstü dener (60M → red), 30M alır; koltuk 1 kredi almaz → herkes yanıtlayınca açık artırma açılır
            void Loans(long a0, long a1)
            {
                if (world.Draft.Stage != DraftStage.AuctionPrep) { Console.WriteLine($"  kredi sorusu yok (evre {world.Draft.Stage})"); return; }
                var bad = session.Execute(new LoanDecideCommand { Seat = 0, Amount = 60_000_000 });
                var r0 = session.Execute(new LoanDecideCommand { Seat = 0, Amount = a0 }); var r1 = session.Execute(new LoanDecideCommand { Seat = 1, Amount = a1 });
                Console.WriteLine($"  kredi: limit {Money.Format(session.LoanLimit())}; 60M denemesi: {bad.Message}; koltuk 0 → {r0.Message}; koltuk 1 → {r1.Message}; toplam kredi {Money.Format(world.GetHumanClub(0).Loan)} / {Money.Format(world.GetHumanClub(1).Loan)}; evre {world.Draft.Stage}, sıra koltuk {world.Draft.AuctionTurnSeat}");
            }
            Loans(30_000_000, 0);
            // Açık artırma (tek tek): koltuk 0 ilk 3 oyuncuda 3 kez artırır, sonra pas; koltuk 1 ilk oyuncuda 2 kez artırır, ikincide hiç teklif vermez (0 da vermezse → vazgeçildi), gerisine ilk teklifi verir
            int guard = 0;
            while (world.Draft.Stage == DraftStage.Auction && guard++ < 200)
            {
                var a = world.Draft.CurrentAuction; int t = world.Draft.AuctionTurnSeat; var p = world.GetPlayer(a.PlayerId);
                int idx = world.Draft.AuctionIndex, myBids = a.History.Count(h => h.Seat == t);
                bool raise = t == 0 ? (idx == 1 ? false : myBids < 3) : (idx == 0 ? myBids < 2 : idx == 1 ? false : myBids < 1);
                var cmd = raise ? new AuctionBidCommand { Seat = t, Amount = a.MinBid(p.Value) } : new AuctionBidCommand { Seat = t, Pass = true };
                var r = session.Execute(cmd);
                if (!r.Ok) { Console.WriteLine($"  {p.Name}: koltuk {t} RED {r.Message}"); break; }
                Console.WriteLine($"  {idx + 1}. {p.Name,-20} koltuk {t}: {(raise ? Money.Format(cmd.Amount) : "pas")}{(a.Closed ? (a.Sold ? "  → SATILDI" : "  → VAZGEÇİLDİ") : "")}");
            }
            foreach (var a in world.Draft.Auction) Console.WriteLine($"  {world.GetPlayer(a.PlayerId).Name,-22} değer {Money.Format(world.GetPlayer(a.PlayerId).Value),-8} → {(a.Sold ? $"{world.GetHumanClub(a.LeaderSeat).Name} {Money.Format(a.Bid)}" : "vazgeçildi")}  ({a.History.Count} teklif)");
            Console.WriteLine($"Evre {world.Draft.Stage}; kadro 0: {world.GetHumanClub(0).PlayerIds.Count} (bütçe {Money.Format(world.GetHumanClub(0).TransferBudget)}), kadro 1: {world.GetHumanClub(1).PlayerIds.Count} (bütçe {Money.Format(world.GetHumanClub(1).TransferBudget)}); kalan istek 0/1: {dl.Wish.Count}/{d2.Wish.Count}");
            // 2. LİSTE TURU (toplantı kararı): açık artırmadan sonra listeler yeniden açılır — onaylılar kilitli, satılanlar eklenemez; koltuk 0 koltuk 1'in onaylı bir oyuncusunu da ister (çakışma → 2. açık artırma)
            if (world.Draft.Stage == DraftStage.Lists && world.Draft.ListRound == 2)
            {
                Console.WriteLine($"Liste turu 2: koltuk 0 onaylı {dl.Confirmed.Count} (liste {dl.Wish.Count}, kadro {world.GetHumanClub(0).PlayerIds.Count}), koltuk 1 onaylı {d2.Confirmed.Count}; satılan {world.Draft.SoldPlayerIds.Count}");
                var sold = world.Draft.SoldPlayerIds.First();
                Console.WriteLine("  satılanı ekleme: " + session.Execute(new DraftToggleCommand { Seat = 0, PlayerId = sold }).Message + "; onaylıyı çıkarma (serbest): " + session.Execute(new DraftToggleCommand { Seat = 0, PlayerId = dl.Confirmed.First() }).Message);
                var steal = d2.Wish.First(id => dl.IsOffered(id) && session.DraftAvailable(id));
                session.Execute(new DraftToggleCommand { Seat = 0, PlayerId = steal });
                foreach (var id in dl.Offered.Where(id => !dl.InWish(id) && !d2.InWish(id) && session.DraftAvailable(id) && world.GetPlayer(id).Ovr < 78).Take(2)) session.Execute(new DraftToggleCommand { Seat = 0, PlayerId = id });
                Console.WriteLine("  gönder (0): " + (session.Execute(new DraftSubmitCommand { Seat = 0 }).Message ?? "ok") + $" — liste {dl.Wish.Count} (+{dl.Wish.Count - dl.Confirmed.Count})");
                foreach (var id in d2.Offered.Where(id => !d2.InWish(id) && !dl.InWish(id) && session.DraftAvailable(id) && world.GetPlayer(id).Ovr < 78).Take(1)) session.Execute(new DraftToggleCommand { Seat = 1, PlayerId = id });
                Console.WriteLine("  gönder (1): " + (session.Execute(new DraftSubmitCommand { Seat = 1 }).Message ?? "ok") + $" — liste {d2.Wish.Count}; evre {world.Draft.Stage}, çakışan {world.Draft.Auction.Count} ({world.GetPlayer(steal).Name} ikisinde)");
                Loans(30_000_000, 10_000_000);   // koltuk 0'ın kalan limiti 20M: 30M red → aşağıda düzeltilir
                if (world.Draft.Stage == DraftStage.AuctionPrep) { var r = session.Execute(new LoanDecideCommand { Seat = 0, Amount = 20_000_000 }); Console.WriteLine($"  kredi (0, kalan limit): {r.Message}; evre {world.Draft.Stage}"); }
                guard = 0;
                while (world.Draft.Stage == DraftStage.Auction && guard++ < 50)
                {
                    var a = world.Draft.CurrentAuction; int t = world.Draft.AuctionTurnSeat; var p = world.GetPlayer(a.PlayerId);
                    bool raise = a.History.Count(h => h.Seat == t) < (t == 0 ? 2 : 1);
                    var cmd = raise ? new AuctionBidCommand { Seat = t, Amount = a.MinBid(p.Value) } : new AuctionBidCommand { Seat = t, Pass = true };
                    var r = session.Execute(cmd);
                    if (!r.Ok) { Console.WriteLine($"  {p.Name}: koltuk {t} RED {r.Message}"); break; }
                    Console.WriteLine($"  2. açık artırma {p.Name,-20} koltuk {t}: {(raise ? Money.Format(cmd.Amount) : "pas")}{(a.Closed ? (a.Sold ? $"  → SATILDI ({world.GetHumanClub(a.LeaderSeat).Name})" : "  → VAZGEÇİLDİ") : "")}");
                }
                Console.WriteLine($"Evre {world.Draft.Stage} (liste turu {world.Draft.ListRound}); kadro 0: {world.GetHumanClub(0).PlayerIds.Count}, kadro 1: {world.GetHumanClub(1).PlayerIds.Count}; kalan istek 0/1: {dl.Wish.Count}/{d2.Wish.Count}");
                // 3. tur ve sonrası: çakışma olduğu sürece listeler yeniden açılır; kimse değiştirmezse çakışma yok → imza
                int extra = 0;
                while (world.Draft.Stage == DraftStage.Lists && world.Draft.ListRound >= 3 && extra++ < 5)
                {
                    // Menajer gibi: açık artırmada kalecisi gidip listesinde 2 kaleci kalmayan koltuk listesinden bir kaleci daha ekler (listede kaleci azdır)
                    int added = 0;
                    foreach (var (seat, stx) in new[] { (0, dl), (1, d2) })
                    {
                        int gks = stx.Wish.Count(id => world.GetPlayer(id).IsGoalkeeper) + world.GetHumanClub(seat).PlayerIds.Count(id => world.GetPlayer(id).IsGoalkeeper);
                        foreach (var id in stx.Offered.Where(id => world.GetPlayer(id).IsGoalkeeper && !stx.InWish(id) && session.DraftAvailable(id)).Take(Math.Max(0, GameConfig.Current.DraftMinGoalkeepers - gks)))
                            if (session.Execute(new DraftToggleCommand { Seat = seat, PlayerId = id }).Ok) added++;
                    }
                    var r0 = session.Execute(new DraftSubmitCommand { Seat = 0 }); var r1 = session.Execute(new DraftSubmitCommand { Seat = 1 });
                    Console.WriteLine($"  liste turu {world.Draft.ListRound}: {(added > 0 ? $"kaleci eklendi {added}" : "değişiklik yok")}, gönder (0) {r0.Message ?? "ok"} / (1) {r1.Message ?? "ok"} → evre {world.Draft.Stage}");
                }
            }
            var hc0 = world.GetHumanClub(0);
            if (GameConfig.Current.DraftDirectSigning)
            {
                // DOĞRUDAN İMZA (pazarlık yok): herkes seçili gelir; bütçeyi aşıyorsa en pahalı seçilenden başlayarak çıkar; sözleşme yılı örnekleri; SUBMIT → herkes gönderince kapanış
                for (int seat = 0; seat < 2; seat++)
                {
                    var st = world.Draft.Seats[seat]; var hcS = world.GetHumanClub(seat);
                    var (f0, w0) = session.SigningTotals(seat);
                    Console.WriteLine($"  imza koltuk {seat} {hcS.Name}: listede {st.Wish.Count}, seçili {st.Picks.Count}, en az {session.SigningNeed(seat)}; toplam {Money.Format(f0)} + {Money.Format(w0)} = {Money.Format(f0 + w0)} / kasa {Money.Format(hcS.TransferBudget)}; engeller: {string.Join(" | ", session.SigningProblems(seat))}");
                    // Bütçeyi aşıyorsa: hepsini bırak, en ucuzdan başlayarak sığdığı kadar seç (menajerin ekranda yapacağı şey)
                    int removed = 0;
                    if (session.SigningProblems(seat).Any(x => x.StartsWith("Over budget")))
                    {
                        foreach (var id in st.Wish.Where(st.Picks.Contains).ToList()) { session.Execute(new SignToggleCommand { Seat = seat, PlayerId = id }); removed++; }
                        foreach (var id in st.Wish.OrderBy(id => { var (f, w) = session.SigningTerms(seat, id); return f + w; }).ToList())
                        {
                            session.Execute(new SignToggleCommand { Seat = seat, PlayerId = id });
                            if (session.SigningProblems(seat).Any(x => x.StartsWith("Over budget"))) { session.Execute(new SignToggleCommand { Seat = seat, PlayerId = id }); break; }
                            removed--;
                        }
                    }
                    if (st.Wish.Count > 0) session.Execute(new SignYearsCommand { Seat = seat, PlayerId = st.Wish[0], Years = 1 });
                    if (st.Wish.Count > 1) session.Execute(new SignYearsCommand { Seat = seat, PlayerId = st.Wish[1], Years = 5 });
                    var bad = session.Execute(new SignYearsCommand { Seat = seat, PlayerId = st.Wish.Count > 0 ? st.Wish[0] : 0, Years = 9 });
                    var (f1, w1) = session.SigningTotals(seat);
                    Console.WriteLine($"     bütçe için dışarıda kalan {removed} → seçili {st.Picks.Count}, toplam {Money.Format(f1 + w1)}; 9 yıl denemesi: {bad.Message}; engeller: {(session.SigningProblems(seat).Count == 0 ? "yok" : string.Join(" | ", session.SigningProblems(seat)))}");
                    var r = session.Execute(new SignSubmitCommand { Seat = seat });
                    Console.WriteLine($"     SUBMIT: {(r.Ok ? r.Message : "HATA " + r.Message)} → kadro {hcS.PlayerIds.Count}, kasa {Money.Format(hcS.TransferBudget)}, sözleşmeler: " + string.Join(", ", world.PlayersOf(hcS).Take(4).Select(p => $"{p.Name} {p.ContractUntil}")));
                }
                Console.WriteLine($"İmza evresi bitti → evre {world.Draft.Stage}, transfer {world.Draft.Transfers.Count}, ikame {world.Draft.Transfers.Count(t => t.ReplacementId.HasValue)}");
            }
            else
            {

                // Pazarlık: koltuk 0 — ilk 3 oyuncuya değer/maaş teklif (çoğu karşı teklif), 4.'ye absürt (%50) teklif → masadan kalkmalı; karşı teklifleri kabul ederek imzala; kalanına DONE
                int negIdx = 0;
                foreach (var id in dl.Wish.Take(4).ToList())
                {
                    var p = world.GetPlayer(id); bool absurd = negIdx++ == 3;
                    var n0 = session.GetNegotiation(0, id);
                    Console.WriteLine($"  açılış {p.Name}: {n0.LastResponse} [{n0.ClubLine} | {n0.PlayerLine}]");
                    var r = session.Execute(new NegotiateOfferCommand { Seat = 0, PlayerId = id, Fee = absurd ? p.Value / 2 : p.Value, Wage = absurd ? p.Wage / 2 : p.Wage });
                    Console.WriteLine($"  pazarlık {p.Name} ({Money.Format(p.Value)}/{Money.Format(p.Wage)}): {r.Message}");
                    var n = session.GetNegotiation(0, id);
                    for (int k = 0; k < 6 && n.Status == NegotiationStatus.Open; k++)
                    {
                        r = session.Execute(new NegotiateOfferCommand { Seat = 0, PlayerId = id, Fee = n.CounterFee > 0 ? n.CounterFee : n.LastFee, Wage = n.CounterWage > 0 ? n.CounterWage : n.LastWage });
                        Console.WriteLine($"     tur {n.Round}: {r.Message}");
                    }
                }
                // Koltuk 1 — 1. oyuncu: inatçı düşük teklif (%80 bonservis + %80 maaş, hep aynı): menajerin sabrı erimeli, masadan kalkmalı (ya da şanslı kabul);
                //            2. oyuncu: maaş tam, bonservis %80 hep aynı: kulüp kalkmaz, sabır düşmez, her tur kendi fiyatını tekrarlar (~%40 diretir, kalanında %2 ama en az €0,5M iner; taban açılışın ~%90'ı → "final price");
                //            3. oyuncu (en sabırlı menajer): bonservis tam, maaş açılış beklentisinin %92'sinden her tur +%1 artarak: menajer DİRETMELİ (çoğu turda aynı rakam, en çok %2 yumuşama, açılışın %90'ı taban)
                int stub = 0;
                var stubIds = d2.Wish.Take(2).ToList();
                stubIds.Add(d2.Wish.Skip(2).OrderByDescending(id => session.GetNegotiation(1, id).Patience).First());   // 3. oyuncu: en sabırlı menajer (diretme görünsün)
                foreach (var id in stubIds)
                {
                    var p = world.GetPlayer(id); int mode = stub++; bool wageOk = mode == 1, creep = mode == 2;
                    var n0 = session.GetNegotiation(1, id);
                    Console.WriteLine($"  {(creep ? "menajere yavaş artan maaş" : wageOk ? "kulüple ısrar" : "menajerle ısrar")} {p.Name} ({Money.Format(p.Value)}/{Money.Format(p.Wage)}; açılış {Money.Format(n0.FeeAsk)}/{Money.Format(n0.WageAsk)}; diretme kulüp %{n0.ClubHoldPct:0} / menajer %{n0.PlayerHoldPct:0}, taban %{n0.ClubFloorPct:0} / %{n0.PlayerFloorPct:0}):");
                    long openW = n0.WageAsk, openF = n0.FeeAsk;
                    for (int k = 0; k < 8; k++)
                    {
                        var r = session.Execute(new NegotiateOfferCommand { Seat = 1, PlayerId = id, Fee = creep ? openF : Money.RoundFee(p.Value * 8 / 10), Wage = creep ? WageModel.Round((long)(openW * (0.92 + 0.01 * k))) : wageOk ? p.Wage * 2 : p.Wage * 8 / 10 });
                        var n = session.GetNegotiation(1, id);
                        Console.WriteLine($"     tur {n.Round} sabır {n.Mood,3} [{n.ClubLine} | {n.PlayerLine}]{(creep && n.CounterWage > 0 ? $" beklenti açılışın %{100.0 * n.CounterWage / openW:0}'i" : "")}: {r.Message}");
                        if (n.Status != NegotiationStatus.Open) break;
                    }
                }
                Console.WriteLine("Pazarlık bitir (0): " + (session.Execute(new NegotiationDoneCommand { Seat = 0 }).Message ?? "ok") + $"; (1): " + (session.Execute(new NegotiationDoneCommand { Seat = 1 }).Message ?? "ok") + $" → evre {world.Draft.Stage}, transfer {world.Draft.Transfers.Count}, ikame {world.Draft.Transfers.Count(t => t.ReplacementId.HasValue)}");
            }
            Console.WriteLine($"Kadro 0: {hc0.PlayerIds.Count} oyuncu, kasa {Money.Format(hc0.TransferBudget)}; reddedenler {hc0.RefusedPlayerIds.Count}");
            // SEZON ÖNCESİ SORUSU: yanıt gelmeden Continue reddedilir; koltuk 0 YES (yardımcı antrenör hazırlık maçlarını ayarlar), koltuk 1 NO
            {
                int q0 = session.Inbox[0].FindIndex(m => m.Pending && m.ActionKey == GameSession.AskAssistantFriendlies), qq1 = session.Inbox[1].FindIndex(m => m.Pending && m.ActionKey == GameSession.AskAssistantFriendlies);
                var blocked = session.Execute(new ContinueCommand { Seat = 0 });
                var yes = session.Execute(new InboxReplyCommand { Seat = 0, MessageIndex = q0, Yes = true });
                var no = session.Execute(new InboxReplyCommand { Seat = 1, MessageIndex = qq1, Yes = false });
                var again = session.Execute(new InboxReplyCommand { Seat = 0, MessageIndex = q0, Yes = false });
                var pre = world.Friendlies.Where(m => m.HomeClubId == hc0.Id || m.AwayClubId == hc0.Id).ToList();
                Console.WriteLine($"Sezon öncesi sorusu: soru var={q0 >= 0}/{qq1 >= 0} · yanıtsız Continue ok={blocked.Ok} ({blocked.Message}) · YES: {yes.Message} · NO: {no.Message} · ikinci yanıt ok={again.Ok}");
                // HAFTALIK ANTRENMAN: ilk gün takvim boş → mesaj (RESPONSE REQUIRED) + Continue kilidi; hafta doldurulunca mesaj kapanır, gün ilerler
                int tq = session.Inbox[0].FindIndex(m => m.ActionKey == GameSession.AskTrainingWeek);
                bool tPending = tq >= 0 && session.Inbox[0][tq].Pending;
                var tBlocked = session.Execute(new ContinueCommand { Seat = 0 });
                var tReply = session.Execute(new InboxReplyCommand { Seat = 0, MessageIndex = tq, Yes = true });
                bool wasEmpty = !hc0.Training.IsSet(world.Calendar.DayIndex);
                FillTrainingWeek(session, world, 0);
                Console.WriteLine($"Haftalık antrenman: mesaj var={tq >= 0} (bekliyor={tPending}) · boş takvimle Continue ok={tBlocked.Ok} ({tBlocked.Message}) · yes/no ile kapanmaz: {tReply.Message} · ilk gün boştu={wasEmpty} · hafta dolduruldu → dolu={session.TrainingWeekFilled(hc0)}, mesaj kapandı={(tq >= 0 && !session.Inbox[0][tq].Pending)}");
                Console.WriteLine($"  yardımcı antrenör: {pre.Count} hazırlık maçı → " + string.Join(" · ", pre.Select(m => $"{m.Date:dd.MM} {(m.HomeClubId == hc0.Id ? "v" : "at")} {world.GetClub(m.HomeClubId == hc0.Id ? m.AwayClubId : m.HomeClubId).Name} ({world.GetClub(m.HomeClubId == hc0.Id ? m.AwayClubId : m.HomeClubId).Best11(world):0})")) + $"; bekleyen yanıt={session.PendingResponse(0)}/{session.PendingResponse(1)}");
            }
            // TRANSFER PENCERESİ + KISA LİSTE + SÖZLEŞME: kuruluş sezonunda pencere kapalı (1 Ocak'ta açılır); kısa listeye ekle/çıkar; sözleşme kalemleri
            {
                var tw = world.Calendar.TransferWindow(world.Calendar.Today);
                var jan = world.Calendar.TransferWindow(new DateTime(settings.SeasonStart.Year + 1, 1, 15));
                var feb = world.Calendar.TransferWindow(new DateTime(settings.SeasonStart.Year + 1, 2, 1));
                Console.WriteLine($"Transfer penceresi: bugün açık={tw.open} (açılış {tw.opens:dd.MM.yyyy}) · 15 Ocak açık={jan.open} (kapanış {jan.closes:dd.MM.yyyy}) · 1 Şubat açık={feb.open} (sonraki açılış {(feb.opens.HasValue ? feb.opens.Value.ToString("dd.MM.yyyy") : "yok")})");
                var target = world.Players.First(p => p.ClubId.HasValue && !world.GetClub(p.ClubId.Value).IsHuman);
                var own = world.PlayersOf(hc0).First();
                var a1 = session.Execute(new ShortlistCommand { Seat = 0, PlayerId = target.Id, Add = true });
                var a2 = session.Execute(new ShortlistCommand { Seat = 0, PlayerId = target.Id, Add = true });
                var a3 = session.Execute(new ShortlistCommand { Seat = 0, PlayerId = own.Id, Add = true });
                var a4 = session.Execute(new ShortlistCommand { Seat = 0, PlayerId = target.Id, Add = false });
                Console.WriteLine($"Kısa liste: ekle ok={a1.Ok} ({a1.Message}) · tekrar ok={a2.Ok} ({a2.Message}) · kendi oyuncusu ok={a3.Ok} · çıkar ok={a4.Ok} → {hc0.ShortlistIds.Count} oyuncu");
                session.Execute(new ShortlistCommand { Seat = 0, PlayerId = target.Id, Add = true });   // kayıt testine 1 oyuncuyla girer
                var ai = world.Players.Where(p => p.ClubId.HasValue && !world.GetClub(p.ClubId.Value).IsHuman).ToList();
                Console.WriteLine($"Sözleşme: {own.Name} maaş {Money.Format(own.Wage)} p/a = {Money.Format(ContractTerms.Weekly(own.Wage))} p/w · görünme {Money.Format(ContractTerms.AppearanceFee(own.Wage))} · gol {Money.Format(ContractTerms.GoalBonus(own.Wage))} · asist {Money.Format(ContractTerms.AssistBonus(own.Wage))} · yedek {Money.Format(ContractTerms.UnusedSubFee(own.Wage))} · başlangıç {ContractTerms.Started(world, own):dd.MM.yyyy} · bitiş {ContractTerms.Expires(own):dd.MM.yyyy} · maaş payı %{100 * ContractTerms.WageShare(world, own):0.0}; yapay zekâ oyuncularında bitiş yılı dağılımı " + string.Join(", ", ai.GroupBy(p => p.ContractUntil).OrderBy(g => g.Key).Select(g => $"{g.Key}: {g.Count()}")));
            }
            // SEZON İÇİ TRANSFER TEKLİFİ: pencere kapalıyken görüşme açılır (kulüp fiyatı + menajer maaşı), çekilme → yeniden açma, ikinci koltuk aynı oyuncuyla görüşür;
            // şartları karşılayınca ANLAŞMA: bonservis kasadan hemen ayrılır (bakiye katılımda düşer), oyuncu eski kulübünde kalır, katılım 1 Ocak (pencere açılışı); ötekinin görüşmesi düşer, yeni teklifi reddedilir
            {
                var t = world.Players.Where(p => p.ClubId.HasValue && !world.GetClub(p.ClubId.Value).IsHuman && world.GetClub(p.ClubId.Value).InSuperLig).OrderBy(p => p.Value).First(p => p.Value >= 2_000_000);
                var fromClub = world.GetClub(t.ClubId.Value); long fromBal = fromClub.Balance, cash0 = hc0.TransferBudget, bal0 = hc0.Balance;
                var o1 = session.Execute(new TransferOfferCommand { Seat = 0, PlayerId = t.Id, Fee = -1 });
                var dl1 = session.GetDeal(0, t.Id); var st1 = dl1?.Status;
                var wd = session.Execute(new TransferWithdrawCommand { Seat = 0, PlayerId = t.Id });
                var o2 = session.Execute(new TransferOfferCommand { Seat = 0, PlayerId = t.Id, Fee = -1 });
                var dl2 = session.GetDeal(0, t.Id);
                var o3 = session.Execute(new TransferOfferCommand { Seat = 1, PlayerId = t.Id, Fee = -1 });
                var own0 = session.Execute(new TransferOfferCommand { Seat = 0, PlayerId = world.PlayersOf(hc0).First().Id, Fee = -1 });
                var tooMuch = session.Execute(new TransferOfferCommand { Seat = 0, PlayerId = t.Id, Fee = hc0.TransferBudget, Wage = 1_000_000, Years = 3 });
                Console.WriteLine($"Transfer teklifi ({t.Name}, {fromClub.Name}, değer {Money.Format(t.Value)}): aç ok={o1.Ok} → {st1} (kulüp {Money.Format(dl1?.Talks.CounterFee ?? 0)}, menajer {Money.Format(dl1?.Talks.CounterWage ?? 0)}/yıl) · çekil: {wd.Message} → {dl1?.Status} · yeniden aç ok={o2.Ok} → yeni görüşme={(dl2 != null && dl2 != dl1)} · koltuk 1 aç ok={o3.Ok} · kendi oyuncusu ok={own0.Ok} ({own0.Message}) · bütçe üstü ok={tooMuch.Ok} ({tooMuch.Message})");
                var agree = session.Execute(new TransferOfferCommand { Seat = 0, PlayerId = t.Id, Fee = dl2.Talks.CounterFee, Wage = dl2.Talks.CounterWage, Years = 4 });
                var dl1b = session.GetDeal(1, t.Id);
                var late = session.Execute(new TransferOfferCommand { Seat = 1, PlayerId = t.Id, Fee = dl1b.Talks.CounterFee, Wage = dl1b.Talks.CounterWage, Years = 2 });
                var again = session.Execute(new TransferOfferCommand { Seat = 0, PlayerId = t.Id, Fee = -1 });
                bool budgetOk = hc0.TransferBudget == cash0 - dl2.Fee, stillThere = t.ClubId == fromClub.Id && !hc0.PlayerIds.Contains(t.Id), balUnchanged = hc0.Balance == bal0 && fromClub.Balance == fromBal;
                Console.WriteLine($"  şartlarını karşıla (4 yıl): {agree.Message}");
                Console.WriteLine($"  → durum {dl2.Status}, katılım {dl2.CompletesOn:dd.MM.yyyy}, kasa {Money.Format(cash0)} → {Money.Format(hc0.TransferBudget)} (ayrılan bonservis {Money.Format(dl2.Fee)}) doğru={budgetOk} · oyuncu hâlâ {fromClub.Name}'de={stillThere} · bakiyeler değişmedi={balUnchanged} · koltuk 1 görüşmesi {dl1b.Status}, geç teklifi ok={late.Ok} ({late.Message}) · tekrar aç ok={again.Ok} ({again.Message}) · gelen kutusu: {session.Inbox[0].Last(m => m.Kind == InboxKind.Transfer).Title} / {session.Inbox[1].Last(m => m.Kind == InboxKind.Transfer).Title}");
                var rt = (TransferOfferCommand)SuperLig.Core.Net.CommandCodec.Decode(SuperLig.Core.Net.CommandCodec.Encode(new TransferOfferCommand { Seat = 1, PlayerId = t.Id, Fee = 2_050_000, Wage = 100_000, Years = 4 }));
                var rt2 = SuperLig.Core.Net.CommandCodec.Decode(SuperLig.Core.Net.CommandCodec.Encode(new TransferWithdrawCommand { Seat = 1, PlayerId = t.Id })) as TransferWithdrawCommand;
                bool codecOk = rt.Seat == 1 && rt.PlayerId == t.Id && rt.Fee == 2_050_000 && rt.Wage == 100_000 && rt.Years == 4 && rt2 != null && rt2.PlayerId == t.Id && rt2.Seat == 1;
                Console.WriteLine((o1.Ok && wd.Ok && o2.Ok && o3.Ok && !own0.Ok && !tooMuch.Ok && dl2.Status == DealStatus.Agreed && budgetOk && stillThere && balUnchanged && dl1b.Status == DealStatus.Cancelled && !late.Ok && !again.Ok && codecOk) ? "  transfer teklifi: OK (komut kodeği OK)" : $"  transfer teklifi: HATA (kodek {codecOk})");
            }
            // MEVKİ AŞİNALIĞI: yerdeki yıldız = OvrAt(mevki) − ceza (ana 0 · ikincil 2 · komşu 6 · uzak 12)
            {
                var samples = new[] { world.PlayersOf(hc0).FirstOrDefault(p => p.Position == Position.CB), world.PlayersOf(hc0).FirstOrDefault(p => p.Position == Position.ST), world.PlayersOf(hc0).FirstOrDefault(p => p.Position == Position.RB) }.Where(p => p != null).ToList();
                foreach (var p in samples)
                    Console.WriteLine($"Mevki aşinalığı: {p.Name} ({PositionFormat.Fm(p.Position, p.AltPositions)}, CA {p.CurrentStars:0.0}★) → " + string.Join(" · ", new[] { Position.CB, Position.LB, Position.CDM, Position.CM, Position.RW, Position.ST }.Select(pos => $"{PositionFormat.Fm(pos, Array.Empty<Position>())} {PositionFit.StarsAt(p, pos):0.0}★ ({PositionFit.Label(PositionFit.FamiliarityAt(p, pos)).ToLowerInvariant()}, OVR {p.OvrAt(pos)}→{PositionFit.OvrAt(p, pos)})")));
                // Kanat bek (WB L/R): türetilmiş puan = 0,6 × bek + 0,4 × kanat orta saha — D (R) + M (R) → natural, salt bek → competent 13, salt kanat → unconvincing 9
                var wbSamples = new[] { world.Players.FirstOrDefault(p => p.Position == Position.RB && p.PosRating(Position.RM) >= 15), world.Players.FirstOrDefault(p => p.Position == Position.RB && p.PosRating(Position.RM) < 5), world.Players.FirstOrDefault(p => p.Position == Position.RM && p.PosRating(Position.RB) < 5) }.Where(p => p != null).ToList();
                foreach (var p in wbSamples)
                    Console.WriteLine($"Kanat bek: {p.Name} ({PositionFormat.Fm(p.Position, p.AltPositions)}; D (R) {p.PosRating(Position.RB)}, M (R) {p.PosRating(Position.RM)}) → WB (R) {PositionFit.WingBackRating(p, true)} {PositionFit.Label(PositionFit.Of(PositionFit.WingBackRating(p, true))).ToLowerInvariant()} {PositionFit.WingBackStars(p, true):0.0}★ (yer WBR {PositionFit.StarsAtSlot(p, "WBR"):0.0}★, {PositionFit.Label(PositionFit.FamiliarityAtSlot(p, "WBR")).ToLowerInvariant()}) · WB (L) {PositionFit.WingBackRating(p, false)}");
                // Kanat tutarlılığı: ek kanat mevkileri oyuncunun kendi kanadında (orta oyuncuda ayağına göre); kuralı çiğneyen 0 olmalı
                int sideBad = world.Players.Count(p => !p.IsGoalkeeper && !PositionRatingGen.SideConsistent(p));
                var dr = world.Players.FirstOrDefault(p => p.Name.Contains("Driussi")) ?? world.Players.First(p => p.Position == Position.CM && p.AltPositions.Contains(Position.CAM));
                Console.WriteLine($"Kanat tutarlılığı: kuralı çiğneyen {sideBad} oyuncu · {dr.Name} ({(dr.PreferredFoot == Foot.Left ? "sol" : "sağ")} ayak): {PositionRatingGen.ToCsv(dr)}");
                var lu = Lineup.AutoPick(world, hc0);
                int natural = 0, other = 0;
                foreach (var kv in lu.Slots) { if (Lineup.IsBenchCode(kv.Value)) continue; var pl = world.GetPlayer(kv.Key); if (PositionFit.FamiliarityAtSlot(pl, kv.Value) == Familiarity.Natural) natural++; else other++; }
                Console.WriteLine($"Quick Pick: ilk 11'de doğal mevkide {natural}, başka rolde {other}");
            }
            Console.WriteLine("Başlangıç morali: " + string.Join(", ", world.Players.GroupBy(p => p.Morale).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}")));
            // SEZON BAŞI SAKATLIKLARI: bütün insan kulüplerine tek planla 4–5 sakat (bir ağır 2–3 ay, 1–2 çok hafif 1–3 hf, kalan hafif 3–6 / orta 6–9 hf; yuva başına ortak hedef yıldız → kulüpler arasında dengeli); gösterim aralığı gün geçtikçe daralır, gerçek gün hep içinde
            {
                var hurt = world.PlayersOf(hc0).Where(p => p.Injury != null).OrderBy(p => p.Injury.Severity).ToList();
                Console.WriteLine($"Sakatlıklar ({hc0.Name}, seeded={world.InjuriesSeeded}): {hurt.Count} oyuncu · kadroda sakat başlayan {hc0.Tactics.Count(t => t.Lineup != null && hurt.Any(p => t.Lineup.Slots.ContainsKey(p.Id)))} taktik (0 olmalı)");
                bool rangeOk = true;
                foreach (var p in hurt)
                {
                    var inj = p.Injury; var steps = new System.Collections.Generic.List<string>();
                    for (int d = 0; d <= inj.TotalDays; d += Math.Max(1, inj.TotalDays / 5))
                    {
                        var day = world.Calendar.Today.AddDays(d); var (lo, hi) = Injuries.Range(inj, day); int left = inj.DaysLeft(day);
                        if (left > 0 && (left < lo || left > hi)) rangeOk = false;
                        steps.Add($"g{d}: {Injuries.Label(inj, day)} [{lo}–{hi}, gerçek {left}]");
                    }
                    Console.WriteLine($"  {p.Name} ({PositionFormat.Fm(p.Position, System.Array.Empty<Position>())}): {inj.Name}, {Injuries.SeverityLabel(inj.Severity).ToLowerInvariant()}, gizli {inj.TotalDays} gün, CON {p.Condition} ({Fitness.ConditionText(p.Condition)}) SHP {p.Sharpness} ({Fitness.SharpnessText(p.Sharpness)}) → " + string.Join(" · ", steps));
                }
                Console.WriteLine($"  aralık her gün gerçeği kapsıyor: {rangeOk}");
                // Denge: her insan kulübünün sakatları yıldızlarıyla; ağırlık başına kulüpler arası en büyük yıldız farkı (hedef ortak olduğundan küçük kalmalı)
                var humans = world.Clubs.Where(c => c.IsHuman).OrderBy(c => c.Seat).ToList();
                foreach (var c in humans)
                    Console.WriteLine($"  {c.Name}: " + string.Join(", ", world.PlayersOf(c).Where(p => p.Injury != null).OrderByDescending(p => p.Injury.Severity).Select(p => $"{p.Name} {StarRating.Text(p.CurrentStars)} {Injuries.SeverityLabel(p.Injury.Severity).ToLowerInvariant()} ({Injuries.Label(p.Injury, world.Calendar.Today)})")));
                double worst = 0; int nmin = int.MaxValue, nmax = 0;
                foreach (var c in humans) { int k = world.PlayersOf(c).Count(p => p.Injury != null); nmin = Math.Min(nmin, k); nmax = Math.Max(nmax, k); }
                foreach (var sv in new[] { InjurySeverity.Serious, InjurySeverity.Minor })
                {
                    var stars = humans.Select(c => world.PlayersOf(c).Where(p => p.Injury != null && p.Injury.Severity == sv).Select(p => p.CurrentStars).DefaultIfEmpty(0).Max()).ToList();
                    if (stars.Count > 1) worst = Math.Max(worst, stars.Max() - stars.Min());
                }
                Console.WriteLine($"  sakatlık dengesi: kulüp başına sakat {nmin}–{nmax} (eşit olmalı), ağır/çok hafif yuvalarında kulüpler arası en büyük yıldız farkı {worst:0.0}★ (≤ 1 olmalı): {(nmin == nmax && worst <= 1.0 ? "OK" : "HATA")}");
            }
            // Sezon bilgi modeli: scout listesi (draft'ta sunulan 250) derecesiyle, diğer herkes vague
            var scoutedLabels = hc0.ScoutedPlayerIds.Select(id => Knowledge.InfoLabel(world, hc0, world.GetPlayer(id))).GroupBy(l => l).ToDictionary(g => g.Key, g => g.Count());
            var othersLabels = world.Players.Where(p => !hc0.ScoutedPlayerIds.Contains(p.Id) && p.ClubId != hc0.Id).Select(p => Knowledge.InfoLabel(world, hc0, p)).GroupBy(l => l).ToDictionary(g => g.Key, g => g.Count());
            Console.WriteLine($"Scout listesi ({hc0.ScoutedPlayerIds.Count}): " + string.Join(", ", scoutedLabels.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value}")) + "  ·  liste dışı: " + string.Join(", ", othersLabels.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value}")));
            Console.WriteLine($"Takvim: {world.Calendar.Today:dd.MM.yyyy}; ilk maç {settings.FirstMatchDay:dd.MM.yyyy}");
            // Değer çeşitliliği: aynı değerde en çok kaç oyuncu var (TM kaba basamakları + esneme payı sonrası)
            var valGroups = world.Players.GroupBy(p => p.Value).OrderByDescending(g => g.Count()).Take(3).ToList();
            Console.WriteLine($"Değer çeşitliliği: {world.Players.Select(p => p.Value).Distinct().Count()} farklı değer / {world.Players.Count} oyuncu; en kalabalık: " + string.Join(", ", valGroups.Select(g => $"{Money.Format(g.Key)} × {g.Count()}")) + "; örnek: " + string.Join(", ", world.Players.Where(p => p.Value >= 1_300_000 && p.Value <= 1_700_000).Take(8).Select(p => Money.Format(p.Value))));
            // Scout görevi: liste dışı üç oyuncu — 1 hafta (bir basamak), 1 hafta + 1 hafta (iki basamak → good), tam rapor (vague ~60 ± 7 gün); günler ilerleyince rapor
            var targets = world.Players.Where(p => p.ClubId.HasValue && !hc0.ScoutedPlayerIds.Contains(p.Id) && p.ClubId != hc0.Id && world.GetClub(p.ClubId.Value).InSuperLig).OrderByDescending(p => p.Value).Take(3).ToList();
            foreach (var (t, mode) in new[] { (targets[0], ScoutMode.Week), (targets[1], ScoutMode.Week), (targets[2], ScoutMode.Full) })
            {
                var r = session.Execute(new ScoutPlayerCommand { Seat = 0, PlayerId = t.Id, Mode = mode });
                Console.WriteLine($"  scout {t.Name} ({Knowledge.InfoLabel(world, hc0, t)}) {mode}: {r.Message}");
            }
            string Lbls() => string.Join(", ", targets.Select(t => $"{t.Name} → {Knowledge.InfoLabel(world, hc0, t)}"));
            long finCash0 = hc0.TransferBudget; int finN0 = hc0.Ledger.Count;
            bool matchTested = false; int matchDays = 0;
            for (int day = 0; day < (quick ? 40 : 70); day++)
            {
                // MAÇ GÜNÜ: insan kulübünün ilk maçında canlı ekranın yapacağı gibi rapor önceden hesaplanır (aynı seed + kayıtlı değişiklik komutu), gün ilerleyince gün sonu simülasyonuyla aynı olmalı
                var todayMatch = session.MatchToday(hc0.Id);
                if (todayMatch != null) matchDays++;
                if (todayMatch != null && !matchTested)
                {
                    matchTested = true;
                    // Galibiyet primi: maçtan önce €1M vadedilir; kazanılırsa deftere Bonuses −€1M düşer, yoksa düşmez (prim motora girer: önceden hesaplanan rapor da aynı girdiyle)
                    long bonusCap = session.BonusCap(hc0);
                    var bonusBig = session.Execute(new MatchBonusCommand { Seat = 0, Amount = bonusCap + 5_000_000 });   // yönetim sınırının üstü reddedilir
                    long bonusAmt = Math.Min(1_000_000, bonusCap);   // yönetim sınırı kasaya bağlı (ön seçim imzaları kasayı düşürür): sınırın altında kal
                    var bonusR = session.Execute(new MatchBonusCommand { Seat = 0, Amount = bonusAmt });
                    var luIn = session.MatchInputs(todayMatch); var lu = todayMatch.HomeClubId == hc0.Id ? luIn.home.Lineup : luIn.away.Lineup;
                    var starter = lu.Slots.Where(kv => Lineup.IsPitchCode(kv.Value) && kv.Value != "GK").Select(kv => kv.Key).First();
                    var benchP = lu.Slots.Where(kv => Lineup.IsBenchCode(kv.Value)).Select(kv => world.GetPlayer(kv.Key)).First(pp => !pp.IsGoalkeeper).Id;
                    var subR = session.Execute(new MatchSubCommand { Seat = 0, MatchKey = todayMatch.Key, Chain = 50, OutId = starter, InId = benchP });
                    var bad = session.Execute(new MatchSubCommand { Seat = 1, MatchKey = todayMatch.Key, Chain = 50, OutId = starter, InId = benchP });
                    // mevki değişikliği: giren oyuncu 60. sahiplikte boş bir yere (ilk 11'de dolu olmayan ilk saha oyuncusu yeri) taşınır — önceden hesaplanan rapor ve gün sonu aynı olmalı
                    var emptySlot = Lineup.Pitch.First(sl => !sl.IsGk && !lu.PlayerAt(sl.Code).HasValue).Code;
                    var mvR = session.Execute(new MatchMoveCommand { Seat = 0, MatchKey = todayMatch.Key, Chain = 60, PlayerId = benchP, Slot = emptySlot });
                    // Kilit adım ilerleme bildirimi: koltuğun maçı için saklanır, geriye gitmez, başkasının maçı reddedilir (dünyayı ve özeti değiştirmez)
                    long hashBefore = session.StateHash();
                    var pg1 = session.Execute(new MatchProgressCommand { Seat = 0, MatchKey = todayMatch.Key, Chain = 7 });
                    var pg2 = session.Execute(new MatchProgressCommand { Seat = 0, MatchKey = todayMatch.Key, Chain = 3 });
                    var pg3 = session.Execute(new MatchProgressCommand { Seat = 1, MatchKey = todayMatch.Key, Chain = 9 });
                    bool progOk = pg1.Ok && pg2.Ok && !pg3.Ok && session.MatchProgress(0, todayMatch.Key) == 7 && session.MatchProgress(1, todayMatch.Key) == -1 && session.StateHash() == hashBefore;
                    Console.WriteLine($"  maç ilerlemesi (kilit adım): 7 → {session.MatchProgress(0, todayMatch.Key)}, 3 geriye götürmedi, başkasının maçı: {pg3.Message} ({(progOk ? "OK" : "HATA")})");
                    // GO TO MATCH'ten sonra Tactics / Squad komutları kilitli (canlı maç ile gün sonu yeniden oynatması aynı girdiyi kullanmalı); maç ekranı komutları serbest
                    var ready = session.Execute(new MatchReadyCommand { Seat = 0 });
                    var lockedLu = session.Execute(new LineupCommand { Seat = 0, Op = LineupOp.AutoPick });
                    var lockedTc = session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.Select, Slot = 1 });
                    var liveOk = session.Execute(new MatchMoveCommand { Seat = 0, MatchKey = todayMatch.Key, Chain = 70, PlayerId = benchP, Slot = emptySlot });
                    bool lockOk = ready.Ok && !lockedLu.Ok && !lockedTc.Ok && lockedLu.Message == GameSession.MatchLockedMessage && liveOk.Ok;
                    Console.WriteLine($"  GO TO MATCH kilidi: hazır={ready.Ok} · kadro komutu reddedildi={!lockedLu.Ok} · taktik komutu reddedildi={!lockedTc.Ok} · maç içi komut kabul={liveOk.Ok} → {(lockOk ? "OK" : "HATA")}");
                    // Hazır noktaları maç günü: GO TO MATCH diyen yeşil, demeyen (maçı olan) gri; maçı olmayan koltuk CONTINUE'ya göre
                    bool m1 = session.MatchToday(world.GetHumanClub(1).Id) != null;
                    Console.WriteLine($"  hazır noktaları (maç günü): koltuk 0 GO TO MATCH → {session.SeatDone(0)} (beklenen True) · koltuk 1 (maçı {(m1 ? "var" : "yok")}) → {session.SeatDone(1)} (beklenen False) · bekleyenler: {string.Join(",", session.MatchWaitingSeats())} → {(session.SeatDone(0) && !session.SeatDone(1) ? "OK" : "HATA")}");
                    var (hIn, aIn, mseed) = session.MatchInputs(todayMatch);
                    var pre = new MatchSim(world).Play(hIn, aIn, mseed, session.MatchCommandsFor(todayMatch));
                    // Paralel oynatma determinizmi: günün bütün maçları önce sırayla (tek motor), sonra iki iş parçacığıyla ayrı motorlarda — skorlar ve olay sayıları bire bir aynı olmalı
                    {
                        var firstRound = world.Fixture.Matches.Where(x => !x.Played).OrderBy(x => x.Date).FirstOrDefault()?.Date ?? world.Calendar.Today;
                        var dayList = session.MatchesOn(firstRound).Where(x => !x.Played).ToList();   // ilk lig günü (10 maç): paralel yolu gerçek yükle sınar
                        var ins = dayList.Select(x => { var (h2, a2, sd2) = session.MatchInputs(x); return (h2, a2, sd2, cmds: session.MatchCommandsFor(x).ToList()); }).ToList();
                        var seqE = new MatchSim(world); var seq = ins.Select(z => seqE.Play(z.h2, z.a2, z.sd2, z.cmds)).Select(r => (r.HomeGoals, r.AwayGoals, r.Events.Count, r.Players.Sum(pp => pp.Points))).ToList();
                        var par = new (int, int, int, double)[ins.Count];
                        System.Threading.Tasks.Parallel.For(0, ins.Count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 2 }, i => { var r = new MatchSim(world).Play(ins[i].h2, ins[i].a2, ins[i].sd2, ins[i].cmds); par[i] = (r.HomeGoals, r.AwayGoals, r.Events.Count, r.Players.Sum(pp => pp.Points)); });
                        bool parOk = seq.Count == par.Length && seq.Select((z, i) => z.Equals(par[i])).All(b => b);
                        Console.WriteLine($"  paralel oynatma: {ins.Count} maç sıralı = 2 iş parçacığı → {(parOk ? "OK" : "HATA")} ({string.Join(" ", seq.Select(z => $"{z.HomeGoals}-{z.AwayGoals}"))})");
                    }
                    bool subApplied = pre.Events.Any(e => e.Type == MatchEventType.Substitution && e.PlayerId == benchP && e.OtherId == starter)
                        && mvR.Ok && pre.Events.Any(e => e.Type == MatchEventType.Substitution && e.PlayerId == benchP && (e.Text ?? "").Contains("moves to " + emptySlot));
                    // Gösterim dakikası: süren dakika; ikinci yarıda 45 + ikinci yarının saniyesi (ilk yarının uzatması sayılmaz); 45 / 90 üstü uzatma ("45+2"); devre düdüğü ilk yarıya yazılır
                    bool minOk = true; string minBad = "";
                    foreach (var ev in pre.Events)
                    {
                        bool second = ev.Second >= pre.FirstHalfSeconds && ev.Type != MatchEventType.HalfTime;
                        int want = second ? 45 + (ev.Second - pre.FirstHalfSeconds) / 60 + 1 : ev.Second / 60 + 1, cap = second ? 90 : 45;
                        int wantMin = Math.Min(want, cap), wantAdd = Math.Max(0, want - cap);
                        if (ev.Minute != wantMin || ev.Added != wantAdd) { minOk = false; minBad = $"{ev.Type} sn {ev.Second}: {ev.MinuteText} (beklenen {wantMin}+{wantAdd})"; break; }
                    }
                    var ht = pre.Events.First(ev => ev.Type == MatchEventType.HalfTime); var ft = pre.Events.Last(ev => ev.Type == MatchEventType.FullTime);
                    var secondHalf = pre.Events.Where(ev => ev.Second > pre.FirstHalfSeconds).Take(3).Select(ev => $"{ev.MinuteText}' @ {ev.Second / 60}:{ev.Second % 60:00}");
                    Console.WriteLine($"  olay dakikaları: devre {ht.MinuteText}' (ilk yarı {pre.FirstHalfSeconds / 60}:{pre.FirstHalfSeconds % 60:00}), bitiş {ft.MinuteText}' (toplam {pre.TotalSeconds / 60}:{pre.TotalSeconds % 60:00}); ikinci yarı ilk olaylar " + string.Join(", ", secondHalf) + $" → {(minOk ? "OK" : "HATA " + minBad)}");
                    Cont(session, world, 0, 1);
                    bool same = todayMatch.Played && todayMatch.HomeGoals == pre.HomeGoals && todayMatch.AwayGoals == pre.AwayGoals && todayMatch.Goals.Count == pre.Goals.Count();
                    bool won = (todayMatch.HomeClubId == hc0.Id ? todayMatch.HomeGoals > todayMatch.AwayGoals : todayMatch.AwayGoals > todayMatch.HomeGoals);
                    var bonusRow = hc0.Ledger.LastOrDefault(e => e.Kind == FinanceKind.Bonuses);
                    bool bonusOk = bonusR.Ok && !bonusBig.Ok && bonusCap >= 250_000 && (won ? bonusRow != null && bonusRow.Amount == -bonusAmt && bonusRow.Date == todayMatch.Date.Date : bonusRow == null);
                    Console.WriteLine($"  galibiyet primi (yönetim sınırı {Money.Format(bonusCap)}; üstü: {bonusBig.Message}): {bonusR.Message} → {(won ? "kazanıldı" : "kazanılmadı")}, defter: {(bonusRow == null ? "yok" : Money.Format(bonusRow.Amount))} ({(bonusOk ? "OK" : "HATA")})");
                    var msg = session.Inbox[0].LastOrDefault(mm => mm.Kind == InboxKind.Match);
                    var top = LeagueTop(world, 3);
                    Console.WriteLine($"Maç günü ({todayMatch.Date:dd.MM.yyyy}, {todayMatch.Competition}): {world.GetClub(todayMatch.HomeClubId).Name} v {world.GetClub(todayMatch.AwayClubId).Name} → önceden {pre.Score}, gün sonu {todayMatch.HomeGoals}-{todayMatch.AwayGoals}, aynı={same} · değişiklik komutu ok={subR.Ok}, başkasının maçı ok={bad.Ok}, tekrarda uygulandı={subApplied} · goller {string.Join(", ", todayMatch.Goals.Select(g => $"{world.GetPlayer(g.PlayerId)?.Name} {g.Minute}'"))} · mesaj: {msg?.Title}");
                    var played = world.PlayersOf(hc0).Where(pp => pp.Apps + pp.SubApps > 0).ToList();
                    Console.WriteLine($"  oyuncular: {played.Count} oynadı; kondisyon {played.Min(pp => pp.Condition)}–{played.Max(pp => pp.Condition)}, form {played.Min(pp => pp.Sharpness)}–{played.Max(pp => pp.Sharpness)}; puanlar " + string.Join(", ", played.OrderByDescending(pp => pp.AvgRating).Take(4).Select(pp => $"{pp.Name} #{pp.Number} {pp.AvgRating:0.0}")) + $"; numaralar 1–11 dolu={world.PlayersOf(hc0).Count(pp => pp.Number >= 1 && pp.Number <= 11) == 11}, komut kaydı temizlendi={world.MatchCommands.Count == 0}");
                    Console.WriteLine((same && subR.Ok && !bad.Ok && subApplied && played.Count >= 11 && bonusOk && progOk && minOk && lockOk) ? "  maç günü: OK" : "  maç günü: HATA");
                    continue;
                }
                try { Cont(session, world, 0, 1); }
                catch (Exception ex) { Console.WriteLine($"HATA gün {world.Calendar.Today:dd.MM}: " + string.Join(" · ", session.MatchesOn(world.Calendar.Today).Where(m => !m.Played).Select(m => $"{m.Competition} {world.GetClub(m.HomeClubId)?.Name}({world.GetClub(m.HomeClubId)?.PlayerIds.Count}) v {world.GetClub(m.AwayClubId)?.Name}({world.GetClub(m.AwayClubId)?.PlayerIds.Count})")) + " — " + ex.Message); throw; }
                if (day == 6) { Console.WriteLine($"  {day + 1}. gün: {Lbls()}"); var r2 = session.Execute(new ScoutPlayerCommand { Seat = 0, PlayerId = targets[1].Id, Mode = ScoutMode.Week }); Console.WriteLine($"  scout {targets[1].Name} ikinci hafta: {r2.Message}"); }
                if (day == 13 || day == 52) Console.WriteLine($"  {day + 1}. gün: {Lbls()}; süren görev {hc0.ScoutAssignments.Count}");
            }
            {
                var played = world.Fixture.Matches.Where(m => m.Played).ToList();
                // MORAL: lider, orta sıra ve sonuncu kulübün moral ortalaması ve kademe dağılımı (MoraleModel: sonuç, tablo, seri, kişisel maç, kadro dışı)
                var ranked = world.SuperLigClubIds.OrderBy(id => MoraleModel.LeagueRank(world, id)).ToList();
                string MorOf(int id) { var c = world.GetClub(id); var ps = world.PlayersOf(c).ToList(); return $"{c.Name} ({MoraleModel.LeagueRank(world, id)}.) ort {ps.Average(p => p.MoralePts):0} [{string.Join(" ", ps.GroupBy(p => p.Morale).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}"))}] oynama: {string.Join(" ", ps.GroupBy(p => p.PlayingTimeHappiness).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}"))}"; }
                Console.WriteLine("  moral: " + MorOf(ranked[0]) + " · " + MorOf(ranked[ranked.Count / 2]) + " · " + MorOf(ranked[ranked.Count - 1]));
                Console.WriteLine($"Lig ({played.Count} maç oynandı, {matchDays} maç günü): " + string.Join(" · ", LeagueTop(world, 5)) + $"; gol/maç {(played.Count > 0 ? played.Average(m => m.HomeGoals + m.AwayGoals) : 0):0.00}, ev galibiyeti %{(played.Count > 0 ? 100.0 * played.Count(m => m.HomeGoals > m.AwayGoals) / played.Count : 0):0}; Avrupa oynanan {world.EuroCompetitions.Sum(c => c.League.Count(m => m.Played))}, hazırlık {world.Friendlies.Count(m => m.Played)}; cezalı {world.Players.Count(pp => pp.BanMatches > 0)}, sakat (maçtan) {world.SuperLigClubs.SelectMany(c => world.PlayersOf(c)).Count(pp => pp.Injured && pp.Injury.Start > settings.SeasonStart.AddDays(20))}");
            }
            Console.WriteLine($"  70. gün: {Lbls()}; scout harcaması {Money.Format(hc0.ScoutingSpent)}, kasa {Money.Format(hc0.TransferBudget)}; süren görev {hc0.ScoutAssignments.Count}");
            // FİNANS DEFTERİ: 70 günde kasa değişimi = defterdeki yeni satırların toplamı (gelirler +, scout/faiz −); kalem dağılımı; aylık toplamlar
            {
                var fresh = hc0.Ledger.Skip(finN0).ToList();
                long sum = fresh.Sum(e => e.Amount);
                bool cashOk = hc0.TransferBudget == finCash0 + sum;
                var byKind = fresh.GroupBy(e => e.Kind).OrderBy(g => (int)g.Key).Select(g => $"{FinanceInfo.Label(g.Key)} {g.Count()}× {Money.Format(g.Sum(e => e.Amount))}");
                var months = FinanceInfo.Monthly(hc0.Ledger, e => FinanceInfo.IsIncome(e.Kind), settings.SeasonStart, 12);
                var tv = fresh.Where(e => e.Kind == FinanceKind.TvRevenue).GroupBy(e => e.Competition).Select(g => $"{FinanceInfo.Label(g.Key.Value)} {g.Count()}");
                Console.WriteLine($"Finans defteri ({hc0.Name}): {fresh.Count} satır, kasa {Money.Format(finCash0)} → {Money.Format(hc0.TransferBudget)} (Σ defter {Money.Format(sum)}) tutarlı={cashOk}");
                Console.WriteLine("  kalemler: " + string.Join(" · ", byKind));
                Console.WriteLine("  TV maçları: " + string.Join(", ", tv) + "; ev maçı bilet satırları " + fresh.Count(e => e.Kind == FinanceKind.GateReceipts) + ", maç günü = %" + GameConfig.Current.IncomeMatchDayPct + " → " + (fresh.Where(e => e.Kind == FinanceKind.MatchDayIncome).Sum(e => e.Amount) == (long)Math.Round(fresh.Where(e => e.Kind == FinanceKind.GateReceipts).Sum(e => e.Amount) * GameConfig.Current.IncomeMatchDayPct / 100.0)));
                Console.WriteLine("  aylık gelir: " + string.Join(" · ", months.Select((v, i) => $"{settings.SeasonStart.AddMonths(i):MMM} {Money.Format(v)}")));
                var wageRows = fresh.Where(e => e.Kind == FinanceKind.Wages).ToList();
                long wageNow = world.PlayersOf(hc0).Sum(p => p.Wage) / 12;
                var alloc = hc0.Ledger.Where(e => e.Note.EndsWith("season allocation")).ToList();
                Console.WriteLine($"  giderler: maaş {wageRows.Count}× (son {Money.Format(-wageRows.LastOrDefault()?.Amount ?? 0)} = kadro yıllık/12 {Money.Format(wageNow)}: {(wageRows.Count > 0 && -wageRows.Last().Amount == wageNow)}) · yol {fresh.Count(e => e.Kind == FinanceKind.TravelCosts)}× {Money.Format(-fresh.Where(e => e.Kind == FinanceKind.TravelCosts).Sum(e => e.Amount))} · maç günü gideri {fresh.Count(e => e.Kind == FinanceKind.MatchDayExpenses)}× (%{GameConfig.Current.ExpenseMatchDayPct} bilet: {(-fresh.Where(e => e.Kind == FinanceKind.MatchDayExpenses).Sum(e => e.Amount) == (long)Math.Round(fresh.Where(e => e.Kind == FinanceKind.GateReceipts).Sum(e => e.Amount) * GameConfig.Current.ExpenseMatchDayPct / 100.0))}) · sezon başı yatırım satırları {alloc.Count}: " + string.Join(", ", alloc.Select(e => $"{FinanceInfo.Label(e.Kind)} {Money.Format(-e.Amount)}")));
                var spend = FinanceInfo.Monthly(hc0.Ledger, e => FinanceInfo.IsExpense(e.Kind), settings.SeasonStart, 12);
                Console.WriteLine("  aylık gider: " + string.Join(" · ", spend.Select((v, i) => $"{settings.SeasonStart.AddMonths(i):MMM} {Money.Format(-v)}").Take(4)));
                bool tickets = fresh.Any(e => e.Kind == FinanceKind.SeasonTickets && e.Date.Month == settings.FirstMatchDay.Month && e.Date.Day == 1);
                bool monthly = fresh.Where(e => e.Kind == FinanceKind.Sponsorship).All(e => e.Date.Day == 1) && fresh.Count(e => e.Kind == FinanceKind.Sponsorship) >= 2;
                bool expOk = wageRows.Count >= 2 && wageRows.All(e => e.Date.Day == 1) && alloc.Count == 4 && fresh.Any(e => e.Kind == FinanceKind.TravelCosts) && fresh.Any(e => e.Kind == FinanceKind.MatchDayExpenses);
                if (quick) Console.WriteLine((cashOk && alloc.Count == 4 && fresh.Any(e => e.Kind == FinanceKind.GateReceipts) && fresh.Any(e => e.Kind == FinanceKind.TravelCosts)) ? "  finans defteri: OK (hızlı mod: tek ay)" : "  finans defteri: HATA");   // 40 günde ikinci ay başı yok
                else Console.WriteLine((cashOk && tickets && monthly && expOk && fresh.Any(e => e.Kind == FinanceKind.GateReceipts)) ? "  finans defteri: OK" : "  finans defteri: HATA");
            }
            // SEYİRCİ: oynanmış her maçın seyircisi ve bilet geliri var; defterdeki bilet satırı = maçın Gate; başarıya göre doluluk; bilet fiyatı komutu ve tahmin
            {
                var pl = world.Fixture.Matches.Where(m => m.Played).ToList();
                bool allAtt = pl.Count > 0 && pl.All(m => m.Attendance > 0 && m.Gate > 0 && m.Attendance <= world.GetClub(m.HomeClubId).Stadium.Capacity);
                double avgFill = pl.Count > 0 ? pl.Average(m => Attendance.Fill(world, m)) : 0;
                var ranked2 = world.SuperLigClubIds.OrderBy(id => MoraleModel.LeagueRank(world, id)).ToList();
                string FillOf(int id) { var hm = pl.Where(m => m.HomeClubId == id).ToList(); return hm.Count == 0 ? "—" : $"{hm.Average(m => m.Attendance):N0} ({Attendance.Success(world, world.GetClub(id)):0.00})"; }
                var myHome = pl.Where(m => m.HomeClubId == hc0.Id).ToList();
                bool gateRows = myHome.All(m => hc0.Ledger.Any(e => e.Kind == FinanceKind.GateReceipts && e.Date.Date == m.Date.Date && e.Amount == m.Gate));
                var next = world.MatchesOf(hc0.Id).Where(m => !m.Played && m.HomeClubId == hc0.Id).OrderBy(m => m.Date).FirstOrDefault();
                var exp0 = next != null ? Attendance.Expected(world, next) : (0, 0L);
                var r1 = session.Execute(new TicketPriceCommand { Seat = 0, Section = "NL", Price = 220 });   // taban 110 → 2 katı: talep düşmeli
                var r2 = session.Execute(new TicketPriceCommand { Seat = 0, Section = "NL", Price = 1000 });
                var r3 = session.Execute(new TicketPriceCommand { Seat = 0, Section = "XX", Price = 50 });
                var exp1 = next != null ? Attendance.Expected(world, next) : (0, 0L);
                session.Execute(new TicketPriceCommand { Seat = 0, Section = "NL", Price = 110 });   // tabana geri
                bool priceOk = r1.Ok && !r2.Ok && !r3.Ok && hc0.Stadium.Section("NL").Price == 110 && (next == null || exp1.Item1 < exp0.Item1);
                Console.WriteLine($"Seyirci ({pl.Count} lig maçı): ortalama doluluk %{avgFill * 100:0}; lider {world.GetClub(ranked2[0]).Name} {FillOf(ranked2[0])} · orta {world.GetClub(ranked2[ranked2.Count / 2]).Name} {FillOf(ranked2[ranked2.Count / 2])} · sonuncu {world.GetClub(ranked2[ranked2.Count - 1]).Name} {FillOf(ranked2[ranked2.Count - 1])} (parantez: başarı)");
                Console.WriteLine($"  {hc0.Name} ev maçları: " + string.Join(" · ", myHome.Select(m => $"{m.Attendance:N0} {Money.Format(m.Gate)}")) + $"; defter satırları eşleşti={gateRows}" + (next != null ? $"; sonraki ev maçı tahmini {exp0.Item1:N0} / {Money.Format(exp0.Item2)} → NL €220 ile {exp1.Item1:N0} / {Money.Format(exp1.Item2)}" : ""));
                Console.WriteLine(quick && pl.Count == 0 ? "  seyirci: atlandı (hızlı mod, lig maçı oynanmadı)" : (allAtt && gateRows && priceOk) ? "  seyirci: OK" : "  seyirci: HATA");
            }
            // SCOUT TAHMİNİ: tam raporlu oyuncu "scouted" görünür; değerler tek sayı ama seviyeye göre sapmalı; seviye 5'te tam; deterministik; imzalanınca gerçek
            {
                var t2 = targets[2];
                var attrs = Enum.GetValues(typeof(Attr)).Cast<Attr>().Where(a => t2.Attributes[a] > 0).ToList();
                int Dev(Club v) => attrs.Count(a => Knowledge.AttrRange(world, v, t2, a).low != t2.Attributes.Fm(a));
                int dev1 = Dev(hc0), dev1b = Dev(hc0);
                var (eca, _) = Knowledge.CaRange(world, hc0, t2); var (epa, _) = Knowledge.PaRange(world, hc0, t2);
                long saveScout = hc0.Budget.Scout; long total = hc0.Budget.Total;
                hc0.Budget.Scout = GameConfig.Current.ScoutMax; int dev5 = Dev(hc0);
                hc0.Budget.Scout = GameConfig.Current.ScoutMin; int devMin = Dev(hc0);
                int maxAbs = attrs.Max(a => Math.Abs(Knowledge.AttrRange(world, hc0, t2, a).low - t2.Attributes.Fm(a)));
                hc0.Budget.Scout = saveScout;
                var hc1 = world.GetHumanClub(1); hc1.KnownPlayerIds.Add(t2.Id); int devOther = Dev(hc1); bool sameAsMine = attrs.All(a => Knowledge.AttrRange(world, hc1, t2, a).low == Knowledge.AttrRange(world, hc0, t2, a).low); hc1.KnownPlayerIds.Remove(t2.Id);
                Console.WriteLine($"  scout tahmini ({t2.Name}, {Knowledge.InfoLabel(world, hc0, t2)}, seviye {hc0.ScoutLevel:0.0}): {attrs.Count} nitelikten {dev1} sapmalı (tekrar {dev1b}) · CA tahmin {eca:0.0}★ gerçek {t2.CurrentStars:0.0}★ · PA tahmin {epa:0.0} gerçek {t2.PotentialRange.low:0.0} · seviye 5 sapma={dev5} · seviye 1 sapma={devMin} (en büyük ±{maxAbs}) · başka kulüp (seviye {hc1.ScoutLevel:0.0}, listesinde={hc1.ScoutedPlayerIds.Contains(t2.Id)}) sapma={devOther}, bizimle aynı={sameAsMine}");
                bool okEst = dev1 == dev1b && dev5 == 0 && devMin >= dev1 && maxAbs <= 2;
                Console.WriteLine(quick && Knowledge.InfoLabel(world, hc0, t2) != "scouted" ? "  scout tahmini: atlandı (hızlı mod: tam rapor henüz gelmedi)" : okEst ? "  scout tahmini: OK" : "  scout tahmini: HATA");
            }
            Console.WriteLine($"70 gün sonrası: {world.Calendar.Today:dd.MM.yyyy} (gün {world.Calendar.DayIndex})");
            Console.WriteLine("Gelen kutusu:");
            foreach (var m in session.Inbox[0]) Console.WriteLine($"  {m.Date:dd.MM} [{m.Kind}] {m.Title}");
            Console.WriteLine();

            // AVRUPA KUPALARI: draft kapanışında kurulmuş olmalı; yapı denetimi + rastgele sonuçlarla tur geçişleri (maç motoru yerine)
            Console.WriteLine("AVRUPA KUPALARI");
            {
                var el = world.EuropaLeague; var cl = world.ChampionsLeague;
                Console.WriteLine(el == null ? "  HATA: Avrupa Ligi kurulmamış" : $"  {el.Name}: {el.ClubIds.Count} takım, {el.League.Count} lig maçı; {cl.Name}: {cl.ClubIds.Count} takım, {cl.League.Count} maç");
                if (el != null)
                {
                    bool ok = true;
                    foreach (var comp in new[] { el, cl })
                    {
                        foreach (var id in comp.ClubIds)
                        {
                            var ms = comp.League.Where(m => m.HomeClubId == id || m.AwayClubId == id).ToList();
                            int home = ms.Count(m => m.HomeClubId == id);
                            var opps = ms.Select(m => m.HomeClubId == id ? m.AwayClubId : m.HomeClubId).ToList();
                            var potCounts = Enumerable.Range(1, 4).Select(p => opps.Count(o => comp.Pot[o] == p)).ToList();
                            if (ms.Count != 8 || home != 4 || opps.Distinct().Count() != 8 || potCounts.Any(k => k != 2) || ms.Select(m => m.Round).Distinct().Count() != 8) { ok = false; Console.WriteLine($"  HATA {comp.ShortName} {world.GetClub(id).Name}: {ms.Count} maç, {home} ev, {opps.Distinct().Count()} farklı rakip, torba {string.Join("/", potCounts)}"); }
                        }
                        for (int md = 1; md <= 8; md++) if (comp.League.Count(m => m.Round == md) != 18) { ok = false; Console.WriteLine($"  HATA {comp.ShortName} maç günü {md}: {comp.League.Count(m => m.Round == md)} maç"); }
                        int sameCountry = comp.League.Count(m => world.GetClub(m.HomeClubId).Country == world.GetClub(m.AwayClubId).Country);
                        Console.WriteLine($"  {comp.ShortName}: her takım 8 maç (4 ev/4 dep, her torbadan 2), 8 maç günü × 18 maç → {(ok ? "OK" : "HATA")}; aynı ülke eşleşmesi {sameCountry}; torba 1: {string.Join(", ", comp.ClubIds.Where(i => comp.Pot[i] == 1).Take(5).Select(i => world.GetClub(i).Name))}…");
                    }
                    var h0 = world.GetHumanClub(0);
                    Console.WriteLine($"  {h0.Name} (torba {el.Pot[h0.Id]}): " + string.Join(" · ", el.League.Where(m => m.HomeClubId == h0.Id || m.AwayClubId == h0.Id).OrderBy(m => m.Round).Select(m => $"MD{m.Round} {m.Date:dd.MM} {(m.HomeClubId == h0.Id ? "v" : "at")} {world.GetClub(m.HomeClubId == h0.Id ? m.AwayClubId : m.HomeClubId).Name}")));
                    Console.WriteLine($"  takvimde Avrupa Ligi olayı: {world.Calendar.Events.Count(e => e.Type == SuperLig.Core.Sim.CalendarEventType.EuroMatchDay)}; ilk: {world.Calendar.Events.First(e => e.Type == SuperLig.Core.Sim.CalendarEventType.EuroMatchDay)}");
                    Console.WriteLine($"  gelen kutusu: {(session.Inbox[0].Any(m => m.Title.StartsWith("Europa League draw")) ? "kura mesajı var" : "kura mesajı YOK")}");
                    // Rastgele sonuçlarla evre geçişleri (maç motoru gelene kadar deneme): lig evresi → play-off → son 16 → çeyrek → yarı → final
                    var rr = new Random(5); var randomly = new System.Collections.Generic.List<SuperLig.Core.Sim.Match>();
                    void Play(SuperLig.Core.Sim.Match m) { if (m != null && !m.Played) { m.Played = true; m.HomeGoals = rr.Next(4); m.AwayGoals = rr.Next(4); randomly.Add(m); } }
                    var sim = new Random(9);
                    foreach (var m in el.League) Play(m);
                    var stLog = new System.Collections.Generic.List<string>();
                    int guard2 = 0;
                    while (el.Stage != SuperLig.Core.Sim.EuroStage.Finished && guard2++ < 12)
                    {
                        if (!el.TryAdvance(sim, stLog)) { foreach (var t in el.CurrentRound.Ties) { Play(t.First); Play(t.Second); } }
                    }
                    var st = el.Standings();
                    Console.WriteLine($"  lig evresi (rastgele): 1. {world.GetClub(st[0].ClubId).Name} {st[0].Pts} p, 8. {world.GetClub(st[7].ClubId).Name} {st[7].Pts} p, 24. {world.GetClub(st[23].ClubId).Name} {st[23].Pts} p, 36. {world.GetClub(st[35].ClubId).Name}; {h0.Name} {el.RankOf(h0.Id)}. sıra");
                    foreach (var l in stLog) Console.WriteLine("  " + l);
                    Console.WriteLine($"  turlar: {string.Join(" → ", el.Rounds.Select(r => $"{r.Name} ({r.Ties.Count})"))}; şampiyon {world.GetClub(el.WinnerId ?? 0)?.Name}; final {el.Rounds.Last().Ties[0].First.Date:dd.MM.yyyy} {el.Rounds.Last().Ties[0].Aggregate}");
                    // Geri al (kayıt testi temiz kalsın): sonuçları sil, turları boşalt
                    foreach (var m in randomly) { m.Played = false; m.HomeGoals = m.AwayGoals = 0; }   // yalnızca rastgele oynatılanlar (motorun gerçek sonuçları kalır)
                    el.Rounds.Clear(); el.Stage = SuperLig.Core.Sim.EuroStage.LeaguePhase; el.WinnerId = null;

                    // FA CUP: 64 takım (20 lig + 44), tek maç eleme; rastgele sonuçlarla finale kadar
                    var fa = world.FaCup;
                    Console.WriteLine(fa == null ? "  HATA: FA Cup kurulmamış" : $"  {fa.Name}: {fa.ClubIds.Count} takım (Süper Lig {fa.ClubIds.Count(id => world.GetClub(id).InSuperLig)}), 1. tur {fa.Rounds[0].Ties.Count} maç {fa.Rounds[0].Ties[0].First.Date:ddd dd.MM.yyyy}; final {fa.Dates[6]:ddd dd.MM.yyyy}");
                    if (fa != null)
                    {
                        var ft = fa.Rounds[0].Ties.First(t => t.LowId == h0.Id || t.HighId == h0.Id);
                        Console.WriteLine($"  {h0.Name} 1. tur: {world.GetClub(ft.LowId).Name} v {world.GetClub(ft.HighId).Name}; takvimde FA Cup olayı {world.Calendar.Events.Count(e => e.Type == SuperLig.Core.Sim.CalendarEventType.CupMatchDay)}; kura mesajı {(session.Inbox[0].Any(m => m.Title.StartsWith("FA Cup first round draw")) ? "var" : "YOK")}");
                        var faLog = new System.Collections.Generic.List<string>(); var faSim = new Random(13); int g3 = 0;
                        while (fa.Stage != SuperLig.Core.Sim.CupStage.Finished && g3++ < 20)
                        {
                            if (!fa.TryAdvance(faSim, faLog)) foreach (var t in fa.CurrentRound.Ties) { Play(t.First); Play(t.Second); }
                        }
                        Console.WriteLine("  " + string.Join(" → ", fa.Rounds.Select(r => $"{r.Name} ({r.Ties.Count}{(r.Stage == SuperLig.Core.Sim.CupStage.SemiFinals ? ", rövanşlı" : "")})")) + $"; şampiyon {world.GetClub(fa.WinnerId ?? 0)?.Name}; penaltıyla biten {fa.Rounds.Sum(r => r.Ties.Count(t => t.PenaltyWinnerId.HasValue))}");
                        var ko = fa.KnockedOut(h0.Id);
                        Console.WriteLine($"  {h0.Name}: {(ko == null ? "şampiyon" : $"{ko.Value.round.Name} turunda {world.GetClub(ko.Value.tie.WinnerId.Value).Name} tarafından elendi ({ko.Value.tie.Aggregate})")}");
                        // Geri al
                        fa.Rounds.RemoveRange(1, fa.Rounds.Count - 1); fa.Stage = SuperLig.Core.Sim.CupStage.Round1; fa.WinnerId = null;
                        foreach (var t in fa.Rounds[0].Ties) { if (!randomly.Contains(t.First)) continue; t.WinnerId = null; t.PenaltyWinnerId = null; t.First.Played = false; t.First.HomeGoals = t.First.AwayGoals = 0; }
                    }
                }
                Console.WriteLine();
            }

            // Kadro / diziliş (Tactics): otomatik seçim, diziliş değişimi, yer değiştirme, boş yere taşıma, kadro dışı
            Console.WriteLine("KADRO / DİZİLİŞ");
            {
                string Show(SuperLig.Core.Sim.Lineup lu) => $"{lu.FormationName}: " + string.Join(" ", SuperLig.Core.Sim.Lineup.Pitch.Where(sl => lu.PlayerAt(sl.Code).HasValue).Select(sl => $"{sl.Code}={world.GetPlayer(lu.PlayerAt(sl.Code).Value).Name.Split(' ').Last()}")) + $" | yedek {lu.BenchCount}" + (lu.Problems(world).Count > 0 ? " | uyarı: " + string.Join(", ", lu.Problems(world)) : "");
                session.Execute(new LineupCommand { Seat = 0, Op = LineupOp.AutoPick });
                var lu0 = hc0.Lineup; Console.WriteLine("  auto: " + Show(lu0));
                session.Execute(new LineupCommand { Seat = 0, Op = LineupOp.SetFormation, Formation = "4-4-2" }); Console.WriteLine("  4-4-2: " + Show(hc0.Lineup));
                session.Execute(new LineupCommand { Seat = 0, Op = LineupOp.SetFormation, Formation = "3-5-2" }); Console.WriteLine("  3-5-2: " + Show(hc0.Lineup));
                var lu = hc0.Lineup; int stl = lu.PlayerAt("STL").Value, s1 = lu.PlayerAt("S1").Value;
                Console.WriteLine("  swap STL↔S1: " + session.Execute(new LineupCommand { Seat = 0, Op = LineupOp.Swap, PlayerId = stl, OtherId = s1 }).Ok + " → " + lu.SlotOf(stl) + "/" + lu.SlotOf(s1));
                int str = lu.PlayerAt("STR").Value;
                Console.WriteLine("  STR → AMC (boş): " + (session.Execute(new LineupCommand { Seat = 0, Op = LineupOp.MoveTo, PlayerId = str, Slot = "AMC" }).Message ?? "ok") + " → " + Show(lu));
                int s2 = lu.PlayerAt("S2").Value;
                Console.WriteLine("  S2 → STR (saha dolu, red beklenir): " + session.Execute(new LineupCommand { Seat = 0, Op = LineupOp.MoveTo, PlayerId = s2, Slot = "STR" }).Message);
                Console.WriteLine("  AMC oyuncusu kadro dışı: " + session.Execute(new LineupCommand { Seat = 0, Op = LineupOp.Drop, PlayerId = str }).Ok + " → " + Show(lu));
                Console.WriteLine("  S2 → STR (şimdi 10 var): " + (session.Execute(new LineupCommand { Seat = 0, Op = LineupOp.MoveTo, PlayerId = s2, Slot = "STR" }).Message ?? "ok") + " → " + Show(lu));
                // Taktik yuvaları: aşinalık 70 gün sonra (etkin yuva 1), yuva 2 seçimi (kadro kopyası), stil/mentalite değişimi
                var t1 = hc0.Tactics[0];
                Console.WriteLine($"  taktik 1: {t1.StyleName} / {t1.MentalityName}, aşinalık {t1.Familiarity:0} ({t1.FamiliarityLabel})");
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.Select, Slot = 1 });
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.SetStyle, Slot = 1, Style = "Gegenpress" });
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.SetMentality, Slot = 1, Mentality = "Attacking" });
                var t2 = hc0.Tactics[1];
                Console.WriteLine($"  taktik 2 (etkin {hc0.ActiveTactic + 1}): {t2.StyleName} / {t2.MentalityName} / {t2.Lineup?.FormationName}, aşinalık {t2.Familiarity:0}; kadro kopyalandı: {t2.Lineup?.StarterCount}");
                // Gezinti öğrenileni silmez: stil değiştir (diğer stilin hafızası: başlangıçta yarısı) → geri dön (aynı değer); mentalite değiştir (−10) → geri dön; diziliş değiştir (−15) → geri dön
                double famBefore = t1.Familiarity; string style0 = t1.StyleName, ment0 = t1.MentalityName, form0 = t1.Lineup.FormationName;
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.SetStyle, Slot = 0, Style = "Park the Bus" }); double famOther = t1.Familiarity;
                for (int k = 0; k < 6; k++) { session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.SetStyle, Slot = 0, Style = k % 2 == 0 ? "Wing Play" : "Park the Bus" }); }   // stilleri gez
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.SetStyle, Slot = 0, Style = style0 }); double famBack = t1.Familiarity;
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.SetMentality, Slot = 0, Mentality = "Very Attacking" }); double famMent = t1.Familiarity;
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.SetMentality, Slot = 0, Mentality = ment0 }); double famMentBack = t1.Familiarity;
                string otherForm = Lineup.Formations.First(f => f.name != form0).name;
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.Select, Slot = 0 });   // diziliş komutu etkin yuvanın kadrosuna işler
                t1.TrainedFormation = form0;   // kadro bu denemede yeni kuruldu (alışılan diziliş yok → ceza yok); bir gün geçmiş gibi alışılanı yaz
                session.Execute(new LineupCommand { Seat = 0, Op = LineupOp.SetFormation, Formation = otherForm }); double famForm = t1.Familiarity;
                session.Execute(new LineupCommand { Seat = 0, Op = LineupOp.SetFormation, Formation = form0 }); double famFormBack = t1.Familiarity;
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.Select, Slot = 1 });
                bool browseOk = famOther > 0 && famOther < famBefore && Math.Abs(famBack - famBefore) < 0.01 && Math.Abs(famMent - (famBefore - Tactic.MentalityChangePenalty)) < 0.01 && Math.Abs(famMentBack - famBefore) < 0.01
                    && Math.Abs(famForm - (famBefore - Tactic.FormationChangePenalty)) < 0.01 && Math.Abs(famFormBack - famBefore) < 0.01;
                Console.WriteLine($"  taktik 1 gezinti: {famBefore:0.0} → Park the Bus {famOther:0.0} (o stilin hafızası) → 6 değişim → {style0} {famBack:0.0}; Very Attacking {famMent:0.0} → geri {famMentBack:0.0}; {otherForm} {famForm:0.0} → geri {famFormBack:0.0} (alışılan diziliş {t1.TrainedFormation ?? "yok"}) → {(browseOk ? "OK" : "HATA")}");
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.SetStyle, Slot = 0, Style = "Park the Bus" });
                Console.WriteLine($"  taktik 1 stil değişti: {t1.StyleName}, aşinalık {t1.Familiarity:0} (o stilin hafızası)");
                Cont(session, world, 0, 1);
                Console.WriteLine($"  bir gün sonra (varsayılan takvim, {world.Calendar.Today:ddd}): taktik 1 {t1.Familiarity:0.0}, taktik 2 {t2.Familiarity:0.0}");
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.Select, Slot = 0 });
                // ANTRENMAN TAKVİMİ: yarın iki Tactical seans → etkin taktik +1,5; ertesi gün Rest/Rest → −0,25; maç günü ve geçmiş gün kilitli
                int d0 = world.Calendar.DayIndex;
                var tc = new TrainingCommand { Seat = 0, Days = new[] { d0 - 1, d0 + 1, d0 + 2 }, Am = new[] { TrainingSession.Rest, TrainingSession.Tactical, TrainingSession.Rest }, Pm = new[] { TrainingSession.Rest, TrainingSession.Tactical, TrainingSession.Rest } };
                Console.WriteLine("  antrenman takvimi: " + session.Execute(tc).Message + $" (geçmiş gün {d0 - 1} atlandı: {!hc0.Training.IsSet(d0 - 1)})");
                bool md1 = session.IsMatchDay(hc0.Id, d0 + 1), md2 = session.IsMatchDay(hc0.Id, d0 + 2);
                Cont(session, world, 0, 1);   // d0 biter (varsayılan), d0+1'e gelinir
                double f1 = t1.Familiarity, f2 = t2.Familiarity; var dayT = world.Calendar.Today;
                Cont(session, world, 0, 1);   // d0+1 biter: Tactical×2
                Console.WriteLine($"  Tactical×2 günü ({dayT:ddd dd.MM}{(md1 ? ", MAÇ GÜNÜ" : "")}) bitti: taktik 1 {f1:0.0} → {t1.Familiarity:0.0} ({t1.Familiarity - f1:+0.00;-0.00}), taktik 2 {f2:0.0} → {t2.Familiarity:0.0} ({t2.Familiarity - f2:+0.00;-0.00})");
                f1 = t1.Familiarity; dayT = world.Calendar.Today;
                Cont(session, world, 0, 1);   // d0+2 biter: Rest×2
                Console.WriteLine($"  Rest×2 günü ({dayT:ddd dd.MM}{(md2 ? ", MAÇ GÜNÜ" : "")}) bitti: taktik 1 {f1:0.0} → {t1.Familiarity:0.0} ({t1.Familiarity - f1:+0.00;-0.00})");
                // A TAKIMI ↔ U21: en iyi genç yükseltilir (kadro +1, U21 −1), A takımından genç biri (yaşı uygun) U21'e iner (taktik kadrosundan çıkar), yaşı büyük olana ret; kodek turu
                {
                    var hcU = hc0; int a0 = hcU.PlayerIds.Count, y0 = hcU.YouthPlayerIds.Count;
                    var best = world.YouthOf(hcU).OrderByDescending(x => x.Ovr).FirstOrDefault();
                    var young = world.PlayersOf(hcU).Where(x => x.Age <= GameConfig.Current.U21MaxAge).OrderBy(x => x.Ovr).FirstOrDefault();
                    var old = world.PlayersOf(hcU).Where(x => x.Age > GameConfig.Current.U21MaxAge).OrderByDescending(x => x.Age).FirstOrDefault();
                    var up = best != null ? session.Execute(new SquadMoveCommand { Seat = 0, PlayerId = best.Id, ToYouth = false }) : null;
                    bool upOk = up != null && up.Ok && hcU.PlayerIds.Contains(best.Id) && !hcU.YouthPlayerIds.Contains(best.Id) && hcU.PlayerIds.Count == a0 + 1;
                    string inLineupBefore = young != null ? hcU.Lineup.SlotOf(young.Id) : "-";
                    var down = young != null ? session.Execute(new SquadMoveCommand { Seat = 0, PlayerId = young.Id, ToYouth = true }) : null;
                    bool downOk = down != null && down.Ok && hcU.YouthPlayerIds.Contains(young.Id) && !hcU.PlayerIds.Contains(young.Id) && hcU.Lineup.SlotOf(young.Id) == "-";
                    var tooOld = old != null ? session.Execute(new SquadMoveCommand { Seat = 0, PlayerId = old.Id, ToYouth = true }) : null;
                    var rtc = (SquadMoveCommand)SuperLig.Core.Net.CommandCodec.Decode(SuperLig.Core.Net.CommandCodec.Encode(new SquadMoveCommand { Seat = 1, PlayerId = 4242, ToYouth = true }));
                    bool codecOk = rtc.Seat == 1 && rtc.PlayerId == 4242 && rtc.ToYouth;
                    Console.WriteLine($"  A takımı ↔ U21: {best?.Name} ({best?.Age}) yükseltildi ok={up?.Ok} · {young?.Name} ({young?.Age}, kadro yeri {inLineupBefore}) U21'e ok={down?.Ok} → yeri {(young != null ? hcU.Lineup.SlotOf(young.Id) : "-")} · {old?.Name} ({old?.Age}) U21'e: {tooOld?.Message} · A takımı {a0} → {hcU.PlayerIds.Count}, U21 {y0} → {hcU.YouthPlayerIds.Count} · kodek {(codecOk ? "OK" : "HATA")} → {(upOk && downOk && tooOld != null && !tooOld.Ok && codecOk ? "OK" : "HATA")}");
                    if (young != null) session.Execute(new SquadMoveCommand { Seat = 0, PlayerId = young.Id, ToYouth = false });   // geri (sonraki denemeler aynı kadroyla)
                    if (best != null) session.Execute(new SquadMoveCommand { Seat = 0, PlayerId = best.Id, ToYouth = true });
                }
                // BİREYSEL ANTRENMAN: bir saha oyuncusuna yeni mevki; 3 gün ilerleme; kaleciye ve sahip olduğu mevkiye ret; başka kulübün oyuncusuna ret
                var learner = world.PlayersOf(hc0).FirstOrDefault(x => x.Position != Position.CB && !x.AltPositions.Contains(Position.CB) && x.Position != Position.GK);
                var keeper = world.PlayersOf(hc0).FirstOrDefault(x => x.Position == Position.GK);
                if (learner != null)
                {
                    var r1 = session.Execute(new IndividualTrainingCommand { Seat = 0, PlayerId = learner.Id, NewPosition = Position.CB });
                    Console.WriteLine($"  bireysel: {learner.Name} ({PositionFormat.Fm(learner.Position, learner.AltPositions)}, {learner.Age}, Versatility {learner.Hidden.Fm(HiddenAttr.Versatility)}) → CB: {r1.Message} [günlük {IndividualTraining.DailyRate(learner):0.00}]");
                    var rOwn = session.Execute(new IndividualTrainingCommand { Seat = 0, PlayerId = learner.Id, NewPosition = learner.Position });
                    var rGk = keeper != null ? session.Execute(new IndividualTrainingCommand { Seat = 0, PlayerId = keeper.Id, NewPosition = Position.CB }) : null;
                    var other = world.PlayersOf(world.GetHumanClub(1)).First();
                    var rOther = session.Execute(new IndividualTrainingCommand { Seat = 0, PlayerId = other.Id, NewPosition = Position.CB });
                    Console.WriteLine($"  ret kontrolleri: kendi mevkisi ok={rOwn.Ok} · kaleci ok={rGk?.Ok} · başka kulüp ok={rOther.Ok}");
                    for (int i = 0; i < 3; i++) { Cont(session, world, 0, 1); }
                    Console.WriteLine($"  3 gün sonra: ilerleme {learner.LearningProgress:0.0}% (kalan ~{IndividualTraining.DaysLeft(learner)} gün)");
                    learner.LearningProgress = 99.5;   // tamamlanmayı test et
                    int inboxBefore = session.Inbox[0].Count;
                    Cont(session, world, 0, 1);
                    Console.WriteLine($"  tamamlandı: CB oynayabilir={learner.CanPlay(Position.CB)} · odak temiz={learner.LearningPosition == null} · mesaj={(session.Inbox[0].Skip(inboxBefore).FirstOrDefault(m => m.Title.StartsWith(learner.Name))?.Title ?? "YOK")}");
                    var r2 = session.Execute(new IndividualTrainingCommand { Seat = 0, PlayerId = learner.Id, NewPosition = Position.CB });
                    Console.WriteLine($"  tekrar CB: ok={r2.Ok} ({r2.Message})");
                }
                // EK ODAK (nitelik): seçenekler (saha/kaleci), başlat, ilerleme, ikisi birlikte ×0,75, basamak atlama mesajı, ekran-20 nitelik reddi, tavan
                if (learner != null)
                {
                    var opts = IndividualTraining.FocusOptions(learner).ToList();
                    var gkOpts = keeper != null ? IndividualTraining.FocusOptions(keeper).ToList() : new System.Collections.Generic.List<Attr>();
                    Console.WriteLine($"  ek odak seçenekleri: {learner.Name} {opts.Count} nitelik ({string.Join(", ", opts.Take(3).Select(a => AttrInfo.Name(a)))}…) · kaleci {gkOpts.Count} ({string.Join(", ", gkOpts.Take(3).Select(a => AttrInfo.Name(a)))}…) · kalecide GK niteliği var={gkOpts.Any(a => AttrInfo.IsGoalkeeperAttr(a))} · sahada GK niteliği var={opts.Any(a => AttrInfo.IsGoalkeeperAttr(a))}");
                    var fa = opts.OrderBy(a => learner.Attributes[a]).First(a => learner.Attributes[a] >= 40);   // düşükçe bir nitelik: gelişim hızlı görünür
                    int fmBefore = learner.Attributes.Fm(fa), rawBefore = learner.Attributes[fa];
                    double rateAlone = 0;
                    learner.FocusAttr = fa; rateAlone = IndividualTraining.FocusDailyRate(learner); learner.FocusAttr = null;
                    var rf = session.Execute(new IndividualTrainingCommand { Seat = 0, PlayerId = learner.Id, Target = IndividualTarget.Attribute, FocusAttr = fa });
                    Console.WriteLine($"  ek odak: {learner.Name} ({learner.Age}, Prof {learner.Hidden.Fm(HiddenAttr.Professionalism)}) → {AttrInfo.Name(fa)} {fmBefore} (iç {rawBefore}): {rf.Message} ok={rf.Ok} · günlük {IndividualTraining.FocusDailyRate(learner):0.00} (tek başına {rateAlone:0.00}; mevki dolu={learner.LearningPosition != null}) · basamağa {IndividualTraining.PointsToNextStep(learner)} iç puan, ~{IndividualTraining.FocusDaysToNextStep(learner)} gün, %{IndividualTraining.FocusStepPercent(learner):0}");
                    var maxAttr = Enum.GetValues(typeof(Attr)).Cast<Attr>().FirstOrDefault(a => learner.Attributes[a] >= IndividualTraining.FocusListCeiling);
                    var rMax = learner.Attributes[maxAttr] >= IndividualTraining.FocusListCeiling ? session.Execute(new IndividualTrainingCommand { Seat = 0, PlayerId = learner.Id, Target = IndividualTarget.Attribute, FocusAttr = maxAttr }) : null;
                    var rGkA = keeper != null ? session.Execute(new IndividualTrainingCommand { Seat = 0, PlayerId = keeper.Id, Target = IndividualTarget.Attribute, FocusAttr = Attr.Finishing }) : null;
                    Console.WriteLine($"  ret kontrolleri: ekran-20 nitelik ok={rMax?.Ok} · kaleciye Finishing ok={rGkA?.Ok} · odak korunuyor={learner.FocusAttr == fa}");
                    for (int i = 0; i < 3; i++) { Cont(session, world, 0, 1); }
                    Console.WriteLine($"  3 gün sonra: odak ilerleme {learner.FocusProgress:0.0} (iç {learner.Attributes[fa]}, ekran {learner.Attributes.Fm(fa)})");
                    learner.Attributes[fa] = 5 * fmBefore; learner.FocusProgress = 99.5;   // bandın son iç puanı + dolmak üzere → bir sonraki gün ekran basamağı atlar
                    int inboxB = session.Inbox[0].Count;
                    for (int i = 0; i < 4 && learner.Attributes[fa] == 5 * fmBefore; i++) { Cont(session, world, 0, 1); }   // maç gününde durur → ilk maçsız gün
                    var stepMsg = session.Inbox[0].Skip(inboxB).FirstOrDefault(m => m.Title.StartsWith(learner.Name + ":"));
                    Console.WriteLine($"  basamak: {AttrInfo.Name(fa)} {fmBefore} → {learner.Attributes.Fm(fa)} (iç {learner.Attributes[fa]}) · mesaj={(stepMsg?.Title ?? "YOK")} · odak sürüyor={learner.FocusAttr == fa}");
                    learner.Attributes[fa] = 98; learner.FocusProgress = 99.9; inboxB = session.Inbox[0].Count;
                    for (int i = 0; i < 4 && learner.FocusAttr != null; i++) { Cont(session, world, 0, 1); }
                    Console.WriteLine($"  tavan: iç {learner.Attributes[fa]} · odak temiz={learner.FocusAttr == null} · mesaj={(session.Inbox[0].Skip(inboxB).FirstOrDefault(m => m.Title.Contains("maximum"))?.Title ?? "YOK")}");
                    learner.Attributes[fa] = rawBefore;   // testi geri al
                    var rClr = session.Execute(new IndividualTrainingCommand { Seat = 0, PlayerId = learner.Id, Target = IndividualTarget.Attribute, FocusAttr = null });
                    Console.WriteLine($"  temizle: {rClr.Message} ok={rClr.Ok}");
                    // ikisi birlikte: mevki + odak → her biri ×0,75
                    var pos2 = IndividualTraining.Options(learner).FirstOrDefault();
                    session.Execute(new IndividualTrainingCommand { Seat = 0, PlayerId = learner.Id, NewPosition = pos2 });
                    double posAlone = IndividualTraining.DailyRate(learner);
                    session.Execute(new IndividualTrainingCommand { Seat = 0, PlayerId = learner.Id, Target = IndividualTarget.Attribute, FocusAttr = fa });
                    Console.WriteLine($"  birlikte: mevki {posAlone:0.00} → {IndividualTraining.DailyRate(learner):0.00} · odak {rateAlone:0.00} → {IndividualTraining.FocusDailyRate(learner):0.00} (×{IndividualTraining.SharedFactor}); kayıt testine odak {AttrInfo.Name(fa)} ile girer");
                }
                // HAZIRLIK MAÇI: 30 aday (karışık güç), boş bir güne ayarla; geçmiş gün, maç günü, aynı rakip, iptal
                {
                    var cands = Friendlies.CandidatesFor(world, hc0, world.Calendar.DayIndex * 31 + hc0.Id);
                    Console.WriteLine($"  hazırlık adayları: {cands.Count} kulüp, Best11 {cands.Min(c => c.Best11(world)):0.0}–{cands.Max(c => c.Best11(world)):0.0} (bize göre: {string.Join(", ", cands.Take(4).Select(c => $"{c.Name} {Friendlies.Strength(world, hc0, c).label}"))}; dağılım {string.Join("/", cands.GroupBy(c => Friendlies.Strength(world, hc0, c).label).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}"))})");
                    int today = world.Calendar.DayIndex; int free = today + 1;
                    while (session.IsMatchDay(hc0.Id, free)) free++;
                    int busy = Enumerable.Range(today + 1, 60).First(d => session.IsMatchDay(hc0.Id, d));
                    var opp = cands[0];
                    var fr1 = session.Execute(new FriendlyCommand { Seat = 0, OpponentClubId = opp.Id, Day = free, Home = true });
                    var fPast = session.Execute(new FriendlyCommand { Seat = 0, OpponentClubId = cands[1].Id, Day = today - 1 });
                    var fBusy = session.Execute(new FriendlyCommand { Seat = 0, OpponentClubId = cands[1].Id, Day = busy });
                    var fDup = session.Execute(new FriendlyCommand { Seat = 0, OpponentClubId = opp.Id, Day = free + 1 });
                    Console.WriteLine($"  hazırlık: {fr1.Message} ok={fr1.Ok} · geçmiş ok={fPast.Ok} · maç günü ok={fBusy.Ok} ({fBusy.Message}) · aynı rakip ok={fDup.Ok}");
                    Console.WriteLine($"  fikstürde: {world.MatchesOf(hc0.Id).Count(m => m.Competition == CompetitionKind.Friendly)} hazırlık maçı, o gün maç günü={session.IsMatchDay(hc0.Id, free)}");
                    var fc = session.Execute(new FriendlyCommand { Seat = 0, Day = free, Cancel = true });
                    Console.WriteLine($"  iptal: {fc.Message} ok={fc.Ok} → kalan {world.Friendlies.Count}; yeniden ayarla ok={session.Execute(new FriendlyCommand { Seat = 0, OpponentClubId = opp.Id, Day = free, Home = false }).Ok}");
                }
            }
            Console.WriteLine();

            // İlk hafta fikstürü
            Console.WriteLine("1. HAFTA");
            foreach (var m in world.Fixture.Round(1))
                Console.WriteLine($"  {world.GetClub(m.HomeClubId).Name,-22} v {world.GetClub(m.AwayClubId).Name}");
            Console.WriteLine();

            // KREDİ (oyunun her anında, FINANCES): limit üstü red, al, öde; ay başında faiz kasadan düşer
            {
                Console.WriteLine("KREDİ");
                var c0 = world.GetHumanClub(0); long before = c0.TransferBudget;
                Console.WriteLine($"  limit {Money.Format(session.LoanLimit())}, alınmış {Money.Format(c0.Loan)}, kalan {Money.Format(session.LoanRemaining(0))}; kasa {Money.Format(before)}");
                Console.WriteLine("  limit üstü: " + session.Execute(new LoanCommand { Seat = 0, Op = LoanOp.Take, Amount = 100_000_000 }).Message);
                Console.WriteLine("  20M öde: " + session.Execute(new LoanCommand { Seat = 0, Op = LoanOp.Repay, Amount = 20_000_000 }).Message);
                Console.WriteLine("  10M al: " + session.Execute(new LoanCommand { Seat = 0, Op = LoanOp.Take, Amount = 10_000_000 }).Message);
                Console.WriteLine("  90M öde (fazla): " + session.Execute(new LoanCommand { Seat = 0, Op = LoanOp.Repay, Amount = 90_000_000 }).Message);
                Console.WriteLine("  4M öde: " + session.Execute(new LoanCommand { Seat = 0, Op = LoanOp.Repay, Amount = 4_000_000 }).Message);
                Console.WriteLine($"  → kredi {Money.Format(c0.Loan)}, kasa {Money.Format(c0.TransferBudget)} (fark {Money.Format(c0.TransferBudget - before)}), aylık faiz {Money.Format(GameSession.LoanMonthlyInterest(c0))} (%{GameConfig.Current.LoanInterestMonthlyPct})");
                long cashBefore = c0.TransferBudget; int inboxBefore = session.Inbox[0].Count; int days = 0;
                if (!quick) while (world.Calendar.Today.Day != 1 && days++ < 40) { Cont(session, world, 0, 1); }   // hızlı modda ay sonuna gidilmez (lig maçları)
                var msg = session.Inbox[0].Skip(inboxBefore).FirstOrDefault(m => m.Title == "Loan interest");
                Console.WriteLine($"  {world.Calendar.Today:dd.MM.yyyy}: kasa {Money.Format(cashBefore)} → {Money.Format(c0.TransferBudget)} (faiz {Money.Format(cashBefore - c0.TransferBudget)}); mesaj: {(msg != null ? "var — " + msg.Body.Split('.')[0] : "YOK")}");
                Console.WriteLine();
            }

            // Kaydet / yükle: TAM kayıt (ikili + gzip), dünya dosyadan gelir (CSV/seed gerekmez)
            string savePath = Path.Combine(Path.GetTempPath(), "superlig_test" + SaveGame.Extension);
            var swSave = System.Diagnostics.Stopwatch.StartNew();
            SaveGame.WriteFile(savePath, session, 0);
            long saveMs = swSave.ElapsedMilliseconds; swSave.Restart();
            var hdr = SaveGame.ReadHeader(savePath);
            var restored = SaveGame.ReadFile(savePath, out int localSeat);
            var hc = restored.World.GetHumanClub(0);
            var rd = restored.World.Draft.Seats[0];
            var chk = restored.World.GetPlayer(world.Players.First(x => x.ClubId == hc.Id).Id);
            Console.WriteLine($"Kayıttan Avrupa: {restored.World.EuropaLeague?.Name} {restored.World.EuropaLeague?.ClubIds.Count} takım, {restored.World.EuropaLeague?.League.Count} maç, evre {restored.World.EuropaLeague?.Stage}; {restored.World.ChampionsLeague?.Name} {restored.World.ChampionsLeague?.League.Count} maç; kulüp maçları (lig+Avrupa+FA Cup+hazırlık) {restored.World.MatchesOf(hc.Id).Count()} (hazırlık {restored.World.Friendlies.Count}); FA Cup {restored.World.FaCup?.ClubIds.Count} takım, evre {restored.World.FaCup?.Stage}");
            Console.WriteLine($"Kayıttan kısa liste: {hc.ShortlistIds.Count} oyuncu; pencere açık={restored.World.Calendar.TransferWindow(restored.World.Calendar.Today).open}");
            { var fp = restored.World.PlayersOf(hc).FirstOrDefault(x => x.FocusAttr != null); Console.WriteLine($"Kayıttan bireysel: mevki öğrenen {restored.World.PlayersOf(hc).Count(x => x.LearningPosition != null)}, ek odak {restored.World.PlayersOf(hc).Count(x => x.FocusAttr != null)}{(fp != null ? $" ({fp.Name}: {AttrInfo.Name(fp.FocusAttr.Value)} %{fp.FocusProgress:0.0}, mevki {fp.LearningPosition})" : "")}"); }
            var hcOrig = world.GetHumanClub(0);
            bool tacSame = hc.Tactics.Select((t, i) => (t, o: hcOrig.Tactics[i])).All(x => Math.Abs(x.t.Familiarity - x.o.Familiarity) < 1e-9 && x.t.StyleFam.SequenceEqual(x.o.StyleFam) && x.t.TrainedMentality == x.o.TrainedMentality && x.t.TrainedFormation == x.o.TrainedFormation);
            Console.WriteLine($"Kayıttan taktikler: etkin {hc.ActiveTactic + 1}; " + string.Join(" · ", hc.Tactics.Select((t, i) => $"{i + 1}: {t.StyleName}/{t.MentalityName}/{t.Lineup?.FormationName ?? "-"} aş.{t.Familiarity:0} (stiller {string.Join("/", t.StyleFam.Select(f => f.ToString("0")))}, alışılan {t.TrainedMentality}/{t.TrainedFormation ?? "-"})")) + $" → {(tacSame ? "OK" : "HATA (orijinalden farklı)")}");
            Console.WriteLine($"Kayıt: {new FileInfo(savePath).Length / 1024} KB, yazma {saveMs} ms, okuma {swSave.ElapsedMilliseconds} ms · başlık: \"{hdr.Description}\" → oyuncu {restored.World.Players.Count}, kulüp {restored.World.Clubs.Count}, " +
                              $"{restored.World.Calendar.Today:dd.MM.yyyy}, {hc.Name} / {hc.ManagerName}, kadro {hc.PlayerIds.Count} + U21 {hc.YouthPlayerIds.Count}, kasa {Money.Format(hc.TransferBudget)}, inbox {restored.Inbox[0].Count}, koltuk {localSeat}, " +
                              $"draft {restored.World.Draft.Stage} (transfer {restored.World.Draft.Transfers.Count}, açık artırma {restored.World.Draft.Auction.Count}), tanınan {hc.KnownPlayerIds.Count}; örnek {chk.Name} OVR {chk.Ovr} maaş {Money.Format(chk.Wage)} = orijinal {world.GetPlayer(chk.Id).Ovr}/{Money.Format(world.GetPlayer(chk.Id).Wage)}");
            Console.WriteLine($"Kayıttan defter: {hc.Ledger.Count} satır = orijinal {world.GetHumanClub(0).Ledger.Count}, Σ {Money.Format(hc.Ledger.Sum(e => e.Amount))} = {Money.Format(world.GetHumanClub(0).Ledger.Sum(e => e.Amount))}; son satır: {hc.Ledger.LastOrDefault()?.Date:dd.MM} {hc.Ledger.LastOrDefault()?.Kind} {hc.Ledger.LastOrDefault()?.Note} {Money.Format(hc.Ledger.LastOrDefault()?.Amount ?? 0)}");
            Console.WriteLine($"Kayıttan transferler: {restored.World.Deals.Count} görüşme (anlaşma {restored.World.Deals.Count(d => d.Status == DealStatus.Agreed)}, düşen {restored.World.Deals.Count(d => d.Status == DealStatus.Cancelled)})");
            if (quick) Console.WriteLine("  pencere açılışı: atlandı (hızlı mod)");
            else
            // PENCERE AÇILIŞI: kayıttan devam, 1 Ocak'a kadar ilerle → anlaşılan oyuncu kadroya girer, bonservis satan kulübe geçer (bakiye), sözleşme SeasonStart + yıl, maaş anlaşılan
            {
                var rw = restored.World; var deal = rw.Deals.FirstOrDefault(d => d.Seat == 0 && d.Status == DealStatus.Agreed);
                if (deal != null)
                {
                    var rhc = rw.GetHumanClub(0); var seller = rw.GetClub(deal.SellerClubId.Value); long sellerBal = seller.Balance, buyerBal = rhc.Balance, cash = rhc.TransferBudget; int gd = 0, lb = rhc.Ledger.Count, ls = seller.Ledger.Count;
                    while (rw.Calendar.Today.Date < deal.CompletesOn.Value.Date && gd++ < 200) Cont(restored, rw, 0, 1);
                    var rp = rw.GetPlayer(deal.PlayerId);
                    long flowB = rhc.Ledger.Skip(lb).Sum(e => e.Amount), flowS = seller.Ledger.Skip(ls).Sum(e => e.Amount);   // aradaki gelirler, faiz ve katılım günü bonservis satırı (defter)
                    bool moved = rp.ClubId == rhc.Id && rhc.PlayerIds.Contains(rp.Id) && !seller.PlayerIds.Contains(rp.Id);
                    bool feeLogged = rhc.Ledger.Skip(lb).Any(e => e.Kind == FinanceKind.TransferFees && e.Amount == -deal.Fee && e.Date.Date == deal.CompletesOn.Value.Date);
                    bool money = feeLogged && rhc.Balance == buyerBal + flowB && rhc.TransferBudget == cash + flowB + deal.Fee && seller.Balance == sellerBal + flowS + deal.Fee;   // kasa: bonservis anlaşmada düşmüştü, defter satırı katılımda → çift sayılmaz
                    bool terms = rp.Wage == deal.Wage && rp.ContractUntil == rw.Settings.SeasonStart.Year + deal.Years;
                    Console.WriteLine($"Pencere açılışı ({rw.Calendar.Today:dd.MM.yyyy}, {gd} gün): {rp.Name} durum {deal.Status} · kadroda={moved} · bakiye alıcı {Money.Format(buyerBal)}→{Money.Format(rhc.Balance)}, satıcı {Money.Format(sellerBal)}→{Money.Format(seller.Balance)} (aradaki defter akışı alıcı {Money.Format(flowB)}, satıcı {Money.Format(flowS)}), para tutarlı={money} · maaş {Money.Format(rp.Wage)}, sözleşme {rp.ContractUntil} (yıl {deal.Years}) · mesaj: {restored.Inbox[0].LastOrDefault(m => m.Kind == InboxKind.Transfer)?.Title}");
                    Console.WriteLine(deal.Status == DealStatus.Completed && moved && money && terms ? "  pencere açılışı: OK" : "  pencere açılışı: HATA");
                }
            }
            GameLog.Close();
            return 0;
        }

        /// <summary>Oyun verisi: FM23 ile birleştirilmiş dosya (FC26_Oyuncular_FM.csv) varsa o; yoksa EA kaynağı. csv-fm/csv-turet için kaynak: FindEaCsv.</summary>
        private static string FindCsv() => FindData(PlayerCsvLoader.MergedFileName) ?? FindData(PlayerCsvLoader.SourceFileName);
        private static string FindEaCsv() => FindData(PlayerCsvLoader.SourceFileName);
        private static string FindData(string name)
        {
            var dir = AppContext.BaseDirectory;
            for (int i = 0; i < 6 && dir != null; i++)
            {
                var p = Path.Combine(dir, "Data", name);
                if (File.Exists(p)) return p;
                dir = Path.GetDirectoryName(dir);
            }
            return null;
        }
    }
}
