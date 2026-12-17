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
    internal static partial class Program
    {
        /// <summary>Test yardımcısı: koltuğun bu haftası (bugün → pazar) dolu değilse hafta içi şablonuyla doldurur (menajer gibi) — pazartesi kilidi açılır.</summary>
        static void FillTrainingWeek(GameSession ses, World w, int seat)
        {
            var hc = w.GetHumanClub(seat); if (hc == null) return;
            if (!ses.TrainingWeekFilled(hc))
            {
                int start = w.Calendar.DayIndex, end = start + (6 - (((int)w.Calendar.Today.DayOfWeek + 6) % 7));
                var days = new System.Collections.Generic.List<int>(); var am = new System.Collections.Generic.List<TrainingSession>(); var pm = new System.Collections.Generic.List<TrainingSession>();
                for (int d = start; d <= end; d++) { if (ses.IsMatchDay(hc.Id, d) || hc.Training.IsSet(d)) continue; var t = TrainingSchedule.DefaultFor(w.Settings.SeasonStart.AddDays(d).DayOfWeek); days.Add(d); am.Add(t.am); pm.Add(t.pm); }   // yalnız boş günler (ayarlanmış günler ezilmez)
                if (days.Count > 0) ses.Execute(new TrainingCommand { Seat = seat, Days = days.ToArray(), Am = am.ToArray(), Pm = pm.ToArray() });
            }
            FillTacticalPlans(ses, w, seat);
        }

        /// <summary>Test yardımcısı: bugünden pazara, çalışması seçilmemiş Tactical seanslarının iki çalışmasına etkin taktiğin dizilişi / stili / mentalitesi yazılır (menajer gibi) — bugünün ayarsız
        /// Tactical seansı gün kilididir (GameSession.TacticalPlanProblem).</summary>
        static void FillTacticalPlans(GameSession ses, World w, int seat)
        {
            var hc = w.GetHumanClub(seat); if (hc == null) return;
            var t = hc.Tactic; int form = Math.Max(0, hc.Familiarity.IndexOf(t?.Lineup)), st = t == null ? 0 : (int)t.Style, mn = t == null ? (int)Mentality.Balanced : (int)t.Mentality;
            int start = w.Calendar.DayIndex, end = start + (6 - (((int)w.Calendar.Today.DayOfWeek + 6) % 7));
            for (int d = start; d <= end; d++)
            {
                if (ses.IsMatchDay(hc.Id, d)) continue;
                var (am, pm) = hc.Training.Get(d, w.Settings.SeasonStart.AddDays(d).DayOfWeek, template: false);
                for (int half = 0; half < 2; half++)
                    if ((half == 0 ? am : pm) == TrainingSession.Tactical && !hc.Training.PlanComplete(d, half))
                        for (int k = 0; k < TrainingSchedule.WorksPerSession; k++) ses.Execute(new TrainingPlanCommand { Seat = seat, Day = d, Half = half, Work = k, Form = form, Style = st, Ment = mn });
            }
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

        /// <summary>Menajer gibi: liste bütçe içinde kadroyu 25'e tamamlayamıyorsa (DraftOutlook) en pahalı oyuncuyu (keep ve ön seçim hariç) scout listesindeki en ucuz boş oyuncuyla değiştirir; margin: en ucuz 25'ten sonra kalması istenen para. Döner: değişim sayısı.</summary>
        static int FitBudget(GameSession ses, World w, int seat, System.Collections.Generic.ICollection<int> keep = null, long margin = 0)
        {
            var st = w.Draft.Seats[seat]; int swaps = 0;
            long ListCost() => st.Wish.Sum(id => w.GetPlayer(id).Value + w.GetPlayer(id).Wage);
            bool Fine() { var o = ses.DraftOutlook(seat); return o.Ok && o.Cash - o.Cost >= margin && ListCost() <= ses.DraftSpendable(seat); }
            bool Other(int id) => Enumerable.Range(0, World.HumanSeats).Any(x => x != seat && w.Draft.Seats[x] != null && w.Draft.Seats[x].InWish(id));
            while (!Fine() && swaps < 80)
            {
                var o = ses.DraftOutlook(seat);
                bool gkShort = o.GkHave + o.GkGot < o.GkTarget;
                if (o.Ok && o.Cash - o.Cost >= margin && st.Wish.Count + w.GetHumanClub(seat).PlayerIds.Count > GameConfig.Current.DraftWishMin)
                {   // kadro 25'e yetiyor ama listenin tamamı bütçeyi aşıyor: en pahalı fazlalığı çıkar (ekleme yok)
                    var dropX = st.Wish.Where(id => !st.PrePicks.Contains(id) && (keep == null || !keep.Contains(id)) && !(gkShort && w.GetPlayer(id).IsGoalkeeper)).OrderByDescending(id => w.GetPlayer(id).Value + w.GetPlayer(id).Wage).FirstOrDefault();
                    if (dropX == 0 || !ses.Execute(new DraftToggleCommand { Seat = seat, PlayerId = dropX }).Ok) break;
                    swaps++; continue;
                }
                var add = st.Offered.Where(id => !st.InWish(id) && ses.DraftAvailable(id) && !Other(id) && !DraftGenerator.StarLocked(w, w.GetPlayer(id)) && (!gkShort || w.GetPlayer(id).IsGoalkeeper))
                                    .OrderBy(id => w.GetPlayer(id).Value + w.GetPlayer(id).Wage).FirstOrDefault();
                if (add == 0) break;
                int over = st.Wish.Count + w.GetHumanClub(seat).PlayerIds.Count >= GameConfig.Current.DraftWishMax ? 1 : 0;
                var drop = st.Wish.Where(id => !st.PrePicks.Contains(id) && (keep == null || !keep.Contains(id)) && !(gkShort && w.GetPlayer(id).IsGoalkeeper))
                                  .OrderByDescending(id => w.GetPlayer(id).Value + w.GetPlayer(id).Wage).FirstOrDefault();
                if (drop != 0 && (st.Wish.Count >= GameConfig.Current.DraftWishMax || w.GetPlayer(drop).Value + w.GetPlayer(drop).Wage > w.GetPlayer(add).Value + w.GetPlayer(add).Wage)) ses.Execute(new DraftToggleCommand { Seat = seat, PlayerId = drop });
                if (!ses.Execute(new DraftToggleCommand { Seat = seat, PlayerId = add }).Ok) break;
                swaps++;
            }
            return swaps;
        }

        static void SellSeasonTicketsIfAsked(GameSession ses, int seat)
        {
            if (ses.Inbox[seat].Any(m => m.Pending && m.ActionKey == GameSession.AskSeasonTickets)) ses.Execute(new SeasonTicketCommand { Seat = seat, DiscountPct = GameConfig.Current.SeasonTicketDefaultDiscountPct });
        }

        /// <summary>Bekleyen satış tekliflerini yanıtlar (denemede menajer yerine): yapay zekâ kulübünün teklifi (TransferBid; teklif sayfasında yanıtlanır) listedeki oyuncuda yes ise kabul edilir,
        /// listede olmayan oyuncuya kendiliğinden gelen teklif her zaman reddedilir; yanıt bekleyen tek bedelli Yes / No teklifi yes ile yanıtlanır.</summary>
        static void AnswerSaleOffers(GameSession ses, int seat, bool yes)
        {
            for (int i = 0; i < ses.Inbox[seat].Count; i++) { var m = ses.Inbox[seat][i]; if (m.Pending && m.ActionKey != null && m.ActionKey.StartsWith(GameSession.AskSaleOffer)) ses.Execute(new InboxReplyCommand { Seat = seat, MessageIndex = i, Yes = yes }); }
            foreach (var b in ses.IncomingBids(seat).Where(b => b.AiBuyer).ToList()) { var bp = ses.World.GetPlayer(b.PlayerId); ses.Execute(new TransferBidRespondCommand { Seat = seat, BidId = b.Id, Action = yes && bp != null && bp.TransferListed ? 1 : 2 }); }
        }

        /// <summary>Bekleyen alım onayı sorusu varsa yanıtlanır (denemede menajer yerine): bütçe yetiyorsa onay, yetmiyorsa erteleme, hak kalmadıysa iptal. Kendi oyuncusunun satışının onay sorusu onaylanır.</summary>
        static void ConfirmTransfersIfAsked(GameSession ses, int seat)
        {
            var club = ses.World.GetHumanClub(seat); if (club == null) return;
            foreach (var d in ses.World.Deals.Where(d => d.Seat == seat && ses.ConfirmDue(d)).ToList())
                ses.Execute(new TransferConfirmCommand { Seat = seat, PlayerId = d.PlayerId, Action = ses.ConfirmCost(d) <= club.TransferBudget ? 1 : d.DelaysLeft > 0 ? 2 : 3 });
            foreach (var d in ses.World.Deals.Where(d => d.Seat == seat && ses.SaleConfirmDue(d)).ToList())
                ses.Execute(new TransferConfirmCommand { Seat = seat, PlayerId = d.PlayerId, Action = 1 });
        }

        /// <summary>Bekleyen kadro kaydı sorusu varsa liste kendiliğinden doldurulur (denemede menajer yerine).</summary>
        static void RegisterIfAsked(GameSession ses, int seat)
        {
            foreach (var l in Registration.All) if (ses.RegistrationPending(seat, l)) ses.Execute(new RegistrationCommand { Seat = seat, List = (int)l, AutoFill = true });
        }

        /// <summary>Draft'ın personel adımı: koltuk otomatik sırayla (StaffDraft.AutoPickOrder) komutla seçer ve gönderir; dönüş: seçilen koç / scout sayısı ve yıllık maaş (adım yoksa 0).</summary>
        static (int coaches, int scouts, long wages, int rejected) PickStaff(GameSession ses, World w, int seat)
        {
            var d = w.Draft; if (d == null || d.Stage != DraftStage.Staff || d.Seats[seat] == null) return (0, 0, 0, 0);
            var st = d.Seats[seat]; int rejected = 0;
            foreach (var x in StaffDraft.AutoPickOrder(w, w.GetHumanClub(seat), st)) if (!ses.Execute(new StaffCommand { Seat = seat, Op = StaffOp.Toggle, StaffId = x.Id }).Ok) rejected++;
            long wages = StaffDraft.PickedWages(w, st); int nc = StaffDraft.CoachCount(w, st), ns = StaffDraft.ScoutCount(w, st);
            ses.Execute(new StaffCommand { Seat = seat, Op = StaffOp.Submit });
            return (nc, ns, wages, rejected);
        }

        /// <summary>Oyun başında hiç taktik kurulmamışsa ("Set your tactics") etkin yuva AUTO PICK ile kurulur (denemede menajer yerine).</summary>
        static void SetTacticsIfAsked(GameSession ses, World w, int seat)
        {
            var hc = w.GetHumanClub(seat); if (hc != null && hc.PlayerIds.Count >= 11 && !GameSession.TacticCreated(hc)) ses.Execute(new LineupCommand { Seat = seat, Op = LineupOp.AutoPick });
        }

        static void Cont(GameSession ses, World w, params int[] seats)
        {
            foreach (int s in seats) { SetTacticsIfAsked(ses, w, s); FillTrainingWeek(ses, w, s); SellSeasonTicketsIfAsked(ses, s); AnswerSaleOffers(ses, s, true); ConfirmTransfersIfAsked(ses, s); RegisterIfAsked(ses, s); }
            foreach (int s in seats) if (ses.LineupProblem(s) != null) ses.Execute(new LineupCommand { Seat = s, Op = LineupOp.AutoPick });   // maç günü kadro sorunu (sakat / cezalı) gün kilidi: denemede otomatik seçim
            foreach (int s in seats) ses.Execute(new ContinueCommand { Seat = s });
        }

        private static int Main(string[] args)
        {
            GameConfig.ApplyCulture();   // oyunla aynı: ondalık nokta, İngilizce tarih (bölge ayarından bağımsız)

            Console.OutputEncoding = Encoding.UTF8;

            // Araç: OYUN VERİSİ — SuperLig.Console oyun-verisi [Data klasörü] [ayarsiz]
            //   FM27 verisinden (Data/Oyun) oyunun oyuncu dosyasını ve lig kataloğunu üretir, OVR kalibrasyonunu GameConfig.json'a yazar; üçü de Assets/StreamingAssets'tedir (GameDataTool.cs; tasarım §3.3)
            if (args.Length > 0 && args[0].Equals("oyun-verisi", StringComparison.OrdinalIgnoreCase))
            {
                string dataDir = args.Skip(1).FirstOrDefault(x => !x.Equals("ayarsiz", StringComparison.OrdinalIgnoreCase)) ?? FindDataDir();
                if (dataDir == null || !Directory.Exists(dataDir)) { Console.Error.WriteLine("Data klasörü bulunamadı."); return 1; }
                string gameDir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dataDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)), "Assets", "StreamingAssets");
                if (!Directory.Exists(gameDir)) { Console.Error.WriteLine($"Oyun dosyalarının klasörü bulunamadı: {gameDir}"); return 1; }
                return GameDataTool(dataDir, gameDir, !args.Any(x => x.Equals("ayarsiz", StringComparison.OrdinalIgnoreCase)));
            }

            // Araç: MAÇ MOTORU KALİBRASYONU — SuperLig.Console mac-kalibrasyon [kaynak.csv] [maç sayısı] [seed]
            //   Kademe eşleşmeleri (üst/orta/alt), ev sahibi avantajı, stil matrisi, skor dağılımı, örnek maç haylaytları. Hedefler §9.
            if (args.Length > 0 && args[0].Equals("mac-kalibrasyon", StringComparison.OrdinalIgnoreCase))
            {
                string src = args.Length > 1 ? args[1] : FindCsv();
                if (src == null || !File.Exists(src)) { Console.Error.WriteLine("CSV bulunamadı."); return 1; }
                int n = args.Length > 2 && int.TryParse(args[2], out var nn) ? nn : 300;
                int sd = args.Length > 3 && int.TryParse(args[3], out var ss) ? ss : 7;
                // ek argümanlar: "kisa" (yalnız kademe eşleşmeleri + eşit takımlar) · "Anahtar=Değer" (GameConfig alanını bu koşu için değiştirir: önce / sonra karşılaştırması)
                bool kalQuick = false;
                for (int ai = 4; ai < args.Length; ai++)
                {
                    if (args[ai].Equals("kisa", StringComparison.OrdinalIgnoreCase)) { kalQuick = true; continue; }
                    int eqi = args[ai].IndexOf('='); if (eqi <= 0) continue;
                    var fld = typeof(GameConfig).GetField(args[ai].Substring(0, eqi));
                    if (fld == null) { Console.Error.WriteLine($"GameConfig alanı yok: {args[ai].Substring(0, eqi)}"); return 1; }
                    string val = args[ai].Substring(eqi + 1);
                    fld.SetValue(GameConfig.Current, fld.FieldType == typeof(int) ? (object)int.Parse(val, System.Globalization.CultureInfo.InvariantCulture) : double.Parse(val, System.Globalization.CultureInfo.InvariantCulture));
                    Console.WriteLine($"[ayar] {fld.Name} = {val}");
                }
                MatchCalibration.Run(src, n, sd, kalQuick);
                return 0;
            }

            // Araç: ZAMAN GEÇİRME ölçüsü — SuperLig.Console zaman [kaynak.csv] [maç sayısı] [seed] [Anahtar=Değer …] (TimeWastingTool; GameConfig Data klasöründen okunur, Anahtar=Değer o koşu için değiştirir)
            if (args.Length > 0 && args[0].Equals("zaman", StringComparison.OrdinalIgnoreCase))
            {
                string src = args.Length > 1 ? args[1] : FindCsv();
                if (src == null || !File.Exists(src)) { Console.Error.WriteLine("CSV bulunamadı."); return 1; }
                int n = args.Length > 2 && int.TryParse(args[2], out var nn) ? nn : 120;
                int sd = args.Length > 3 && int.TryParse(args[3], out var ss) ? ss : 7;
                GameConfig.Load(Path.Combine(Path.GetDirectoryName(src), GameConfig.FileName), writeDefaultIfMissing: false);
                for (int ai = 4; ai < args.Length; ai++)
                {
                    int eqi = args[ai].IndexOf('='); if (eqi <= 0) continue;
                    var fld = typeof(GameConfig).GetField(args[ai].Substring(0, eqi));
                    if (fld == null) { Console.Error.WriteLine($"GameConfig alanı yok: {args[ai].Substring(0, eqi)}"); return 1; }
                    string val = args[ai].Substring(eqi + 1);
                    fld.SetValue(GameConfig.Current, fld.FieldType == typeof(int) ? (object)int.Parse(val, System.Globalization.CultureInfo.InvariantCulture) : double.Parse(val, System.Globalization.CultureInfo.InvariantCulture));
                }
                return TimeWastingTool(src, n, sd);
            }

            // Araç: GOL DAĞILIMI ve HAREKET YAYILIMI — SuperLig.Console gol-dagilim [kaynak.csv] [maç sayısı] [seed]
            if (args.Length > 0 && args[0].Equals("sezon", StringComparison.OrdinalIgnoreCase))
            {
                string src = args.Length > 1 ? args[1] : FindCsv();
                if (src == null || !File.Exists(src)) { Console.Error.WriteLine("CSV bulunamadı."); return 1; }
                int n = args.Length > 2 && int.TryParse(args[2], out var nn) ? nn : 1; int sd = args.Length > 3 && int.TryParse(args[3], out var ss) ? ss : 1;
                // ek argümanlar: "Anahtar=Değer" (GameConfig alanı bu koşu için; dizi alanında değerler "/" ile: AiStyleFamMain=100/100)
                for (int ai = 4; ai < args.Length; ai++)
                {
                    int eqi = args[ai].IndexOf('='); if (eqi <= 0) continue;
                    var fld = typeof(GameConfig).GetField(args[ai].Substring(0, eqi));
                    if (fld == null) { Console.Error.WriteLine($"GameConfig alanı yok: {args[ai].Substring(0, eqi)}"); return 1; }
                    string val = args[ai].Substring(eqi + 1); var inv = System.Globalization.CultureInfo.InvariantCulture;
                    fld.SetValue(GameConfig.Current, fld.FieldType == typeof(double[]) ? val.Split('/').Select(x => double.Parse(x, inv)).ToArray() : fld.FieldType == typeof(int) ? (object)int.Parse(val, inv) : double.Parse(val, inv));
                    Console.WriteLine($"[ayar] {fld.Name} = {val}");
                }
                MatchCalibration.SeasonSim(src, n, sd);
                return 0;
            }
            // Araç: YAPAY ZEKÂ MENAJERİN MAÇ İÇİ KARARLARI — SuperLig.Console ai-menajer [kaynak.csv] [kategori başına maç] [seed]: kırmızı kartta karar dağılımı (değişiklik / kaydırma / dokunma),
            //   sonraki dizilişler ve tepkisiz oyuna göre fark; olağan maçlarda skora göre diziliş / stil kuraları (AiManagerTool.cs)
            if (args.Length > 0 && args[0].Equals("ai-menajer", StringComparison.OrdinalIgnoreCase))
            {
                string src = args.Length > 1 ? args[1] : FindCsv();
                if (src == null || !File.Exists(src)) { Console.Error.WriteLine("CSV bulunamadı."); return 1; }
                int n = args.Length > 2 && int.TryParse(args[2], out var nn) ? nn : 60; int sd = args.Length > 3 && int.TryParse(args[3], out var ss) ? ss : 7;
                // ek argümanlar: "skor" (kırmızı kart bölümü atlanır) · "kart" (yalnız kırmızı kart bölümü) · "hizli" (kırmızı kartta "menajer hiç dokunmazken" koşusu atlanır) · "Anahtar=Değer" (GameConfig alanı bu koşu için; dizi alanında değerler "/" ile: AiChaseShape=0/0/0/1)
                bool onlyScore = false, onlyCard = false, quickAi = false;
                for (int ai = 4; ai < args.Length; ai++)
                {
                    if (args[ai].Equals("skor", StringComparison.OrdinalIgnoreCase)) { onlyScore = true; continue; }
                    if (args[ai].Equals("kart", StringComparison.OrdinalIgnoreCase)) { onlyCard = true; continue; }
                    if (args[ai].Equals("hizli", StringComparison.OrdinalIgnoreCase)) { quickAi = true; continue; }
                    int eqi = args[ai].IndexOf('='); if (eqi <= 0) continue;
                    var fld = typeof(GameConfig).GetField(args[ai].Substring(0, eqi));
                    if (fld == null) { Console.Error.WriteLine($"GameConfig alanı yok: {args[ai].Substring(0, eqi)}"); return 1; }
                    string val = args[ai].Substring(eqi + 1); var inv = System.Globalization.CultureInfo.InvariantCulture;
                    fld.SetValue(GameConfig.Current, fld.FieldType == typeof(double[]) ? val.Split('/').Select(x => double.Parse(x, inv)).ToArray() : fld.FieldType == typeof(int) ? (object)int.Parse(val, inv) : double.Parse(val, inv));
                    Console.WriteLine($"[ayar] {fld.Name} = {val}");
                }
                AiManagerTool.Go(src, n, sd, onlyScore, onlyCard, quickAi);
                return 0;
            }
            if (args.Length > 0 && args[0].Equals("gol-dagilim", StringComparison.OrdinalIgnoreCase))
            {
                string src = args.Length > 1 ? args[1] : FindCsv();
                if (src == null || !File.Exists(src)) { Console.Error.WriteLine("CSV bulunamadı."); return 1; }
                int n = args.Length > 2 && int.TryParse(args[2], out var nn) ? nn : 60;
                int sd = args.Length > 3 && int.TryParse(args[3], out var ss) ? ss : 7;
                MatchCalibration.GoalDistribution(src, n, sd);
                return 0;
            }

            // Araç: PAKETLİ OYUN DOSYASINI AÇ — SuperLig.Console oyun-ac [paketli dosya] [çıktı.csv]
            //   Oyunun oyuncu dosyasını (FM27_Oyun.dat: sıkıştırılmış + şifreli — Core.Data.GameDataFile) düz CSV olarak yazar (Excel'le bakmak için). Dosya verilmezse oyunun dosyası;
            //   çıktı verilmezse çalışma dizininde FM27_Oyun_acik.csv. Çıktı oyun klasörüne (StreamingAssets) yazılmaz: derlemeye düz metin girmesin.
            if (args.Length > 0 && args[0].Equals("oyun-ac", StringComparison.OrdinalIgnoreCase))
            {
                string src = args.Length > 1 ? args[1] : FindCsv();
                if (src == null || !File.Exists(src)) { Console.Error.WriteLine("Oyun dosyası bulunamadı."); return 1; }
                string dst = args.Length > 2 ? args[2] : Path.Combine(Directory.GetCurrentDirectory(), Path.GetFileNameWithoutExtension(src) + "_acik.csv");
                if (Path.GetFullPath(dst).Replace('\\', '/').Contains("/StreamingAssets/")) { Console.Error.WriteLine("Çıktı oyun klasörüne (StreamingAssets) yazılmaz — başka bir yer ver."); return 1; }
                var raw = File.ReadAllBytes(src);
                if (!GameDataFile.IsPacked(raw)) { Console.Error.WriteLine($"{src} paketli değil (düz dosya)."); return 1; }
                var plain = GameDataFile.Unpack(raw); File.WriteAllBytes(dst, plain);
                Console.WriteLine($"{src} ({raw.Length / 1e6:0.0} MB, paketli) → {dst} ({plain.Length / 1e6:0.0} MB, düz CSV)");
                return 0;
            }
            // Araç: DÜZ CSV'Yİ PAKETLE — SuperLig.Console oyun-paketle <girdi.csv> [çıktı.dat]
            //   Elle düzenlenmiş düz oyun dosyasını paketler; çıktı verilmezse oyunun dosyasının üstüne yazar (Assets/StreamingAssets/FM27_Oyun.dat). Yazdığını yeniden açıp girdiyle karşılaştırır.
            if (args.Length > 1 && args[0].Equals("oyun-paketle", StringComparison.OrdinalIgnoreCase))
            {
                string src = args[1];
                if (!File.Exists(src)) { Console.Error.WriteLine($"{src} bulunamadı."); return 1; }
                string gd = FindGameDir();
                string dst = args.Length > 2 ? args[2] : gd != null ? Path.Combine(gd, PlayerCsvLoader.GameFileName) : null;
                if (dst == null) { Console.Error.WriteLine("Oyun klasörü bulunamadı — çıktı yolunu ver."); return 1; }
                var plain = File.ReadAllBytes(src);
                if (GameDataFile.IsPacked(plain)) { Console.Error.WriteLine($"{src} zaten paketli."); return 1; }
                GameDataFile.WritePacked(dst, plain);
                var back = GameDataFile.Unpack(File.ReadAllBytes(dst));
                bool same = back.Length == plain.Length; for (int i = 0; same && i < plain.Length; i++) if (back[i] != plain[i]) same = false;
                Console.WriteLine($"{src} ({plain.Length / 1e6:0.0} MB) → {dst} ({new FileInfo(dst).Length / 1e6:0.0} MB, paketli); geri açılan içerik {(same ? "aynı" : "FARKLI")}");
                return same ? 0 : 1;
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

            // Araç: tek kişilik akış denemesi — SuperLig.Console tek [csv]: 1 insan + 19 gerçek kulüp; draft'ta açık artırma olmaz, doğrudan pazarlık
            if (args.Length > 0 && args[0].Equals("tek", StringComparison.OrdinalIgnoreCase))
            {
                string src = args.Length > 1 ? args[1] : FindCsv(); if (src == null) { Console.Error.WriteLine("CSV bulunamadı."); return 1; }
                GameConfig.Load(Path.Combine(Path.GetDirectoryName(src), GameConfig.FileName));
                GameLog.Start(Path.Combine(AppContext.BaseDirectory, "SuperLig-tek.log"), "tek kişilik deneme");
                var st1 = new WorldSettings { Seed = 7, HumanCount = 1 };
                var w1 = WorldBuilder.Build(CsvReader.ReadFile(src), st1, out var rep1);
                StaffCsvLoader.LoadInto(w1, StaffCsvLoader.PathBeside(src));
                ClubCsvLoader.LoadInto(w1, ClubCsvLoader.PathBeside(src));
                PlayerCsvLoader.LoadAcademyInto(w1, PlayerCsvLoader.AcademyPathBeside(src));
                Console.WriteLine($"Tek kişilik: insan {w1.HumanCount}, Süper Lig kulüp {w1.SuperLigClubs.Count()} (gerçek {w1.SuperLigClubs.Count(c => !c.IsHuman)}); kura: {rep1.Log.First(l => l.StartsWith("Kura"))}");
                var ses = new GameSession(w1, occupiedSeats: 1) { SetupReport = string.Join("\n", rep1.Log) };   // Unity ile aynı: kurulum raporu mesajı
                ses.Execute(new SetManagerNameCommand { Seat = 0, ManagerName = "Tulga", ClubName = "Yeşilköy SK" });
                ses.Execute(new SetBudgetCommand { Seat = 0, Staff = 25_000_000 });
                ses.Execute(new SetupDoneCommand { Seat = 0 });   // Unity ile aynı yol: FinishSetup → karşılama, rapor, draft (önce oyuncular, sonra personel adımı)
                var d1 = w1.Draft.Seats[0];
                Console.WriteLine("Ön seçim gönder: " + (ses.Execute(new DraftPicksSubmitCommand { Seat = 0 }).Message ?? "ok") + $" → liste {d1.Offered.Count}");
                var gks = d1.Offered.Where(id => w1.GetPlayer(id).Position == Position.GK).Take(2);
                foreach (var id in gks.Concat(d1.Offered.Where(id => w1.GetPlayer(id).Position != Position.GK).Take(GameConfig.Current.DraftWishMin - 2))) ses.Execute(new DraftToggleCommand { Seat = 0, PlayerId = id });
                FitBudget(ses, w1, 0);
                Console.WriteLine($"Liste gönder: {(ses.Execute(new DraftSubmitCommand { Seat = 0 }).Message ?? "ok")} → evre {w1.Draft.Stage} (açık artırma {w1.Draft.Auction.Count} oyuncu), istek {d1.Wish.Count}");
                if (GameConfig.Current.DraftDirectSigning) Console.WriteLine("İmzalar: " + ses.Execute(new SignSubmitCommand { Seat = 0 }).Message);   // Unity varsayılanı: doğrudan imza
                else { var first = d1.Wish.First(); var n1 = ses.GetNegotiation(0, first); Console.WriteLine("  pazarlık: " + ses.Execute(new NegotiateOfferCommand { Seat = 0, PlayerId = first, Fee = n1.FeeAsk, Wage = n1.WageAsk }).Message); ses.Execute(new NegotiationDoneCommand { Seat = 0 }); }
                if (w1.Draft.Stage == DraftStage.Staff)   // personel listesi: rol başına yıldız dağılımı
                    Console.WriteLine("Personel listesi: " + string.Join(" · ", Staff.AllRoles.Select(r => { var xs = w1.Draft.Seats[0].StaffList.Select(w1.GetStaff).Where(x => x != null && x.Role == r).ToList();
                        return $"{Staff.RoleShort(r).ToLowerInvariant()} {xs.Count}: " + string.Join(" ", xs.GroupBy(x => x.Stars).OrderByDescending(g => g.Key).Select(g => $"{g.Key:0.#}★×{g.Count()}")) + $" (ort {xs.Average(x => x.Stars):0.00}★, maaş ort {Money.Format((long)xs.Average(x => x.Wage))})"; })));
                { long sp = w1.GetHumanClub(0).StaffBudget; var ps1 = PickStaff(ses, w1, 0); Console.WriteLine($"Personel (imzalardan sonra): personel bütçesi {Money.Format(sp)}/yıl → {ps1.coaches} koç + {ps1.scouts} scout, yıllık {Money.Format(ps1.wages)} (bütçe yetmeyen {ps1.rejected}); transfer bütçesi {Money.Format(w1.GetHumanClub(0).TransferBudget)} → evre {w1.Draft.Stage}"); }
                Console.WriteLine("Draft bitti" + $" → evre {w1.Draft.Stage}, kadro {w1.GetHumanClub(0).PlayerIds.Count} + U21 {w1.GetHumanClub(0).YouthPlayerIds.Count}, transfer {w1.Draft.Transfers.Count}");
                void DumpInbox(string head) { Console.WriteLine(head); for (int i = 0; i < ses.Inbox[0].Count; i++) { var m = ses.Inbox[0][i]; Console.WriteLine($"  {i + 1,2}. {m.Date:dd.MM} [{m.Kind}] {m.Title}{(m.RequiresResponse ? "  · RESPONSE" : "")}{(m.Date.Date > w1.Calendar.Today.Date ? "  · (henüz görünmüyor)" : "")}{(m.MatchKey != null ? "  · kart " + m.MatchKey : "")}"); } }
                DumpInbox("Draft bitince gelen kutusu (eskiden yeniye):");
                {   // draft mesajı gelmez (karar); eski kayıtta kalanlar yüklenirken silinir
                    bool none = !ses.Inbox[0].Any(GameSession.IsDraftMessage);
                    int n0 = ses.Inbox[0].Count;
                    ses.Inbox[0].Add(new InboxMessage { Date = w1.Calendar.Today, Kind = InboxKind.Transfer, Title = "Draft: auction finished", Body = "eski" });
                    ses.Inbox[0].Add(new InboxMessage { Date = w1.Calendar.Today, Kind = InboxKind.Transfer, Title = "Auction won: X", Body = "eski" });
                    var back = SaveGame.FromBytes(SaveGame.ToBytes(ses, 0), out _);
                    ses.Inbox[0].RemoveRange(n0, 2);
                    Console.WriteLine($"Draft mesajı: draft boyunca gelen {(none ? 0 : ses.Inbox[0].Count(GameSession.IsDraftMessage))}; eski kayıttaki 2 draft mesajı yüklenince silindi={back.Inbox[0].Count == n0 && !back.Inbox[0].Any(GameSession.IsDraftMessage)} → {(none && back.Inbox[0].Count == n0 ? "OK" : "HATA")}");
                }
                {   // FA Cup için ayrı kadro listesi yok (karar): listeler lig (+ Avrupa), kupa maçında uygunluk lig listesinden; kupa listesi komutu reddedilir; eski kayıttaki bekleyen kupa sorusu yüklenince kapanır
                    var hcR = w1.GetHumanClub(0);
                    var lists = Registration.All.Where(l => Registration.Applies(w1, hcR, l)).Select(l => Registration.Name(w1, hcR, l)).ToList();
                    bool noCup = !Registration.Applies(w1, hcR, RegList.Cup) && Registration.ListFor(CompetitionKind.FaCup) == RegList.League;
                    var rej = ses.Execute(new RegistrationCommand { Seat = 0, List = (int)RegList.Cup, AutoFill = true });
                    var keep = new System.Collections.Generic.HashSet<int>(hcR.Registered[(int)RegList.League]);
                    var ids = Registration.AutoFillIds(w1, hcR); hcR.Registered[(int)RegList.League].Clear(); foreach (var id in ids.Take(Registration.Min)) hcR.Registered[(int)RegList.League].Add(id);   // geçerli lig listesi (20): listede olmayan muaf olmayanlar uygun değil
                    bool same = w1.PlayersOf(hcR).All(p => Registration.Eligible(w1, hcR, p, CompetitionKind.FaCup) == Registration.Eligible(w1, hcR, p, CompetitionKind.SuperLig));
                    int outN = w1.PlayersOf(hcR).Count(p => !Registration.Eligible(w1, hcR, p, CompetitionKind.FaCup));
                    hcR.Registered[(int)RegList.League].Clear(); foreach (var id in keep) hcR.Registered[(int)RegList.League].Add(id);
                    ses.Inbox[0].Add(new InboxMessage { Date = w1.Calendar.Today, Kind = InboxKind.Board, Title = "Squad registration needed — FA Cup", Body = "eski", ActionKey = GameSession.RegistrationKey(RegList.Cup) });
                    var back = SaveGame.FromBytes(SaveGame.ToBytes(ses, 0), out _);
                    ses.Inbox[0].RemoveAt(ses.Inbox[0].Count - 1);
                    bool closed = !back.Inbox[0].Any(m => m.Pending && m.ActionKey == GameSession.RegistrationKey(RegList.Cup));
                    Console.WriteLine($"Kadro kaydı listeleri: {string.Join(" · ", lists)}; FA Cup uygunluğu = lig uygunluğu ({w1.PlayersOf(hcR).Count()} oyuncu, listede olmayan {outN}) {same}; kupa listesi yok={noCup}, kupa listesi komutu ret={!rej.Ok}; eski kayıttaki kupa sorusu yüklenince kapandı={closed} → {(same && outN > 0 && noCup && !rej.Ok && closed ? "OK" : "HATA")}");
                }
                { var hcT = w1.GetHumanClub(0); var tb = ses.Execute(new ContinueCommand { Seat = 0 }); Console.WriteLine($"Taktik: yuvalar {string.Join(" ", hcT.Tactics.Select((t, i) => t.Lineup == null ? "+" : (i + 1).ToString()))} · Continue ok={tb.Ok} ({tb.Message})"); }
                int q1 = ses.Inbox[0].FindIndex(m => m.Pending && m.ActionKey == GameSession.AskAssistantFriendlies); if (q1 >= 0) ses.Execute(new InboxReplyCommand { Seat = 0, MessageIndex = q1, Yes = false });
                for (int i = 0; i < 3; i++) Cont(ses, w1, 0);
                Console.WriteLine($"3 Continue: {w1.Calendar.Today:dd.MM.yyyy}");
                DumpInbox("3 Continue sonra gelen kutusu (eskiden yeniye):");
                var hc1 = w1.GetHumanClub(0);   // finans defteri dökümü (kasa = Cash satırları)
                Console.WriteLine($"Kasa {Money.Format(hc1.Balance)} · transfer bütçesi {Money.Format(hc1.TransferBudget)} · Σ Cash {Money.Format(hc1.Ledger.Where(e => e.Cash).Sum(e => e.Amount))}");
                foreach (var e in hc1.Ledger) Console.WriteLine($"  {e.Date:dd.MM.yyyy} {FinanceInfo.Label(e.Kind),-22} {Money.Format(e.Amount),12} {(e.Cash ? "kasa" : "    ")} {e.Note}");
                {   // GİDERLER: Coaching kalemi yok (teknik ekip Staff Wages); scoutların ay sonu yol / otel / yemek masrafı Scouting kalemine — scout başına ScoutExpenseMonthlyMin…Max, deterministik
                    var cp = SaveGame.FromBytes(SaveGame.ToBytes(ses, 0), out _); var cw = cp.World; var cc = cw.GetHumanClub(0);
                    var day1 = new DateTime(cw.Calendar.Today.Year, cw.Calendar.Today.Month, 1).AddMonths(1); var mEnd = day1.AddDays(-1);
                    int n0 = cc.Ledger.Count; Finance.Daily(cw, cc, day1);
                    var sc = cc.Ledger.Skip(n0).Where(e => e.Kind == FinanceKind.Scouting).ToList();
                    var scouts = cw.StaffOf(cc).Where(x => x.Role == StaffRole.Scout).ToList();
                    var per = scouts.Select(x => Finance.ScoutMonthlyCost(cw, cc, x, mEnd)).ToList();
                    var again = scouts.Select(x => Finance.ScoutMonthlyCost(cw, cc, x, mEnd)).ToList();
                    var nextM = scouts.Select(x => Finance.ScoutMonthlyCost(cw, cc, x, mEnd.AddMonths(1))).ToList();
                    long lo = GameConfig.Current.ScoutExpenseMonthlyMin, hi = GameConfig.Current.ScoutExpenseMonthlyMax;
                    bool ok = scouts.Count > 0 && sc.Count == 1 && -sc[0].Amount == per.Sum() && sc[0].Cash && per.All(v => v >= lo && v <= hi && v % 100 == 0) && per.SequenceEqual(again) && !per.SequenceEqual(nextM)
                              && !FinanceInfo.ExpenseKinds.Contains(FinanceKind.Coaching) && !cc.Ledger.Skip(n0).Any(e => e.Kind == FinanceKind.Coaching);
                    Console.WriteLine($"Scout gideri ({mEnd:MMMM}): {scouts.Count} scout → {string.Join(" + ", per.Select(Money.Format))} = {Money.Format(per.Sum())} (\"{(sc.Count > 0 ? sc[0].Note : "-")}\"); sonraki ay {string.Join(" + ", nextM.Select(Money.Format))}; Coaching kalemi yok → {(ok ? "OK" : "HATA")}");
                }
                {   // ZAMAN GEÇİRME: menajer takımında mentalite değişince kendiliğinden (Balanced+ Never, Defensive Standard, Very Defensive More often; TacticCommand SetMentality) — kilit yok: elle seçilen değer
                    // maça öyle gider (MatchInputs ezmez); eski kayıtta Standard kalmış talimat yüklenince mentaliteye çekilir (v81). Never hiç oyalanmaz (düğme ≤ 0,5);
                    // etki: aynı maç, ev sahibi Very Defensive — Never / Standard / More often arasında sahiplik sayısı, topa sahip olma ve geciktirme kartı (12 seed)
                    var cpW = SaveGame.FromBytes(SaveGame.ToBytes(ses, 0), out _); var wW = cpW.World;
                    var hcW = wW.GetHumanClub(0); var mW = wW.Fixture.Matches.Where(x => !x.Played && (x.HomeClubId == hcW.Id || x.AwayClubId == hcW.Id)).OrderBy(x => x.Date).First();
                    var tW = hcW.Tactic; int slotW = hcW.ActiveTactic;
                    var autoOk = new System.Collections.Generic.List<string>();
                    foreach (Mentality mm in new[] { Mentality.VeryDefensive, Mentality.Defensive, Mentality.Balanced, Mentality.Attacking, Mentality.VeryAttacking })
                    {
                        cpW.Execute(new TacticCommand { Seat = 0, Op = TacticOp.SetMentality, Slot = slotW, Mentality = Tactic.MentalityLabel(mm) });
                        int lv = tW.Get(Instruction.TimeWasting); autoOk.Add($"{mm} {Tactic.LevelLabel(Instruction.TimeWasting, lv)}");
                        if (lv != Tactic.AutoTimeWasting(mm)) autoOk.Add("HATA");
                    }
                    cpW.Execute(new TacticCommand { Seat = 0, Op = TacticOp.SetInstruction, Slot = slotW, Instr = (int)Instruction.TimeWasting, Level = 1 });   // Very Attacking'te elle More often
                    var (hiW, aiW, _) = cpW.MatchInputs(mW); var mineW = mW.HomeClubId == hcW.Id ? hiW : aiW;
                    bool manualKept = mineW.ForEngine().Tactic.Get(Instruction.TimeWasting) == 1;
                    cpW.Execute(new TacticCommand { Seat = 0, Op = TacticOp.SetMentality, Slot = slotW, Mentality = Tactic.MentalityLabel(Mentality.VeryAttacking) });   // aynı mentalite: elle seçilen korunur
                    bool sameKept = tW.Get(Instruction.TimeWasting) == 1;
                    tW.Mentality = Mentality.Balanced; tW.Set(Instruction.TimeWasting, 0);   // eski kayıt (v80 gibi): Standard kalmış → yüklenince Never
                    bool untouched = true;
                    { var back = SaveGame.FromBytes(SaveGame.ToBytes(cpW, 0), out _); untouched = back.World.GetHumanClub(0).Tactic.Get(Instruction.TimeWasting) == 0; }   // aynı sürüm: dokunulmaz (göç yalnız v80 ve öncesine)
                    var nv = new Tactic { Style = TacticStyle.ParkTheBus, Mentality = Mentality.VeryDefensive, Familiarity = 100 }; nv.Set(Instruction.TimeWasting, -1);
                    var st = new Tactic { Style = TacticStyle.ParkTheBus, Mentality = Mentality.VeryDefensive, Familiarity = 100 };
                    double dNever = SuperLig.Core.Sim.Matches.MatchRatings.DialsOf(nv).TimeWaste, dStd = SuperLig.Core.Sim.Matches.MatchRatings.DialsOf(st).TimeWaste;
                    var mAi = w1.Fixture.Matches.First(x => !x.Played && !w1.GetClub(x.HomeClubId).IsHuman && !w1.GetClub(x.AwayClubId).IsHuman);
                    var (hA, aA, _) = ses.MatchInputs(mAi);
                    (double chains, double cards, double goals, double poss, double shots) Run(int lvl)
                    {
                        double ch = 0, cd = 0, gl = 0, ps = 0, sh = 0; const int N = 12;
                        for (int k = 0; k < N; k++)
                        {
                            var hx = hA.ForEngine(); hx.Human = true; hx.Tactic.Mentality = Mentality.VeryDefensive; hx.Tactic.Set(Instruction.TimeWasting, lvl);   // menajerli sayılır: yapay zekânın maç içi paketi (öndeyken zaman geçirme) seçilen kademeyi ezmesin — yoksa Never'da da geciktirme kartı çıkabilir
                            var rep = new MatchSim(w1).Play(hx, aA, 1000 + k);
                            ch += rep.Chains.Count; gl += rep.HomeGoals + rep.AwayGoals;
                            double p0 = rep.Chains.Where(c => c.Team == 0).Sum(c => (double)(c.EndSecond - c.StartSecond)), p1 = rep.Chains.Where(c => c.Team == 1).Sum(c => (double)(c.EndSecond - c.StartSecond));
                            ps += p0 / Math.Max(1, p0 + p1); sh += rep.Stats[0].Shots + rep.Stats[1].Shots;
                            cd += rep.Events.Count(e => e.Type == MatchEventType.YellowCard && e.Team == 0 && (e.Text ?? "").Contains("delaying"));
                        }
                        return (ch / N, cd / N, gl / N, 100 * ps / N, sh / N);
                    }
                    var rN = Run(-1); var rS = Run(0); var rM = Run(1);
                    bool effOk = rN.cards == 0 && rM.poss > rN.poss;
                    Console.WriteLine($"Zaman geçirme (mentaliteyle): {string.Join(" · ", autoOk)}; elle seçilen maça gider={manualKept}, aynı mentalite seçilince korunur={sameKept}, v81 kaydı yüklenince dokunulmaz={untouched}; Very Defensive düğme Never {dNever:0.00} / Standard {dStd:0.00}; "
                        + $"etki (12 maç, Very Defensive ev sahibi; sahiplik · topa sahip olma · şut · geciktirme kartı · gol): "
                        + string.Join(" | ", new[] { ("Never", rN), ("Standard", rS), ("More often", rM) }.Select(z => $"{z.Item1} {z.Item2.chains:0} · %{z.Item2.poss:0.0} · {z.Item2.shots:0.0} · {z.Item2.cards:0.00} · {z.Item2.goals:0.00}"))
                        + $" → {(!autoOk.Contains("HATA") && untouched && manualKept && sameKept && dNever <= 0.5 && dStd > 0.5 && effOk ? "TAMAM" : "HATA")}");
                }
                {   // CLEAR NEXT WEEK: gelecek haftanın (bugünden sonraki ilk pazartesi–pazar) maçsız günleri iki seans None ile gönderilir → kayıttan düşer (IsSet yok, şablona döner); maç günü ve bu hafta dokunulmaz; o pazartesi hafta dolu değil → gün kilidi mesajı
                    var cp = SaveGame.FromBytes(SaveGame.ToBytes(ses, 0), out _); var cw = cp.World; var cc = cw.GetHumanClub(0);
                    var today = cw.Calendar.Today; int t0 = cw.Calendar.DayIndex;
                    int first = t0 + 7 - (((int)today.DayOfWeek + 6) % 7), last = first + 6;
                    var all = Enumerable.Range(t0, last - t0 + 1).Where(d => !cp.IsMatchDay(cc.Id, d)).ToArray();
                    cp.Execute(new TrainingCommand { Seat = 0, Days = all, Am = all.Select(_ => TrainingSession.Tactical).ToArray(), Pm = all.Select(_ => TrainingSession.Rest).ToArray() });
                    var nw = Enumerable.Range(first, 7).Where(d => !cp.IsMatchDay(cc.Id, d)).ToArray();
                    var r = cp.Execute(new TrainingCommand { Seat = 0, Days = nw, Am = nw.Select(_ => TrainingSession.None).ToArray(), Pm = nw.Select(_ => TrainingSession.None).ToArray() });
                    bool cleared = nw.All(d => !cc.Training.IsSet(d) && !cc.Training.Entries.Any(e => e.day == d)) && nw.All(d => cc.Training.Get(d, cw.Settings.SeasonStart.AddDays(d).DayOfWeek) == TrainingSchedule.DefaultFor(cw.Settings.SeasonStart.AddDays(d).DayOfWeek));
                    bool thisWeek = Enumerable.Range(t0, first - t0).Where(d => !cp.IsMatchDay(cc.Id, d)).All(d => cc.Training.IsSet(d));
                    for (int g = 0; g < 10 && cw.Calendar.DayIndex < first; g++) Cont(cp, cw, 0);
                    bool asked = cp.Inbox[0].Any(m => m.Pending && m.ActionKey == GameSession.AskTrainingWeek) && !cp.Execute(new ContinueCommand { Seat = 0 }).Ok;
                    Console.WriteLine($"CLEAR NEXT WEEK ({cw.Settings.SeasonStart.AddDays(first):dd.MM}–{cw.Settings.SeasonStart.AddDays(last):dd.MM}, {nw.Length} maçsız gün): \"{r.Message}\"; boşaldı (şablona döner)={cleared}, bu hafta dokunulmadı={thisWeek}, pazartesi hafta istenir + gün kilidi={asked} → {(cleared && thisWeek && asked ? "TAMAM" : "HATA")}");
                }
                {   // AI devralma (motor yolu): insan kulübünün ilk maçı, 40. sahiplikten Kind 5 — olay akışında "takes charge", sonrasında taktik kaydında AI satırları; devralmasız oyunla aynı seed farklı akar
                    var mT = w1.Fixture.Matches.Where(x => !x.Played && (x.HomeClubId == hc1.Id || x.AwayClubId == hc1.Id)).OrderBy(x => x.Date).First();
                    var (hT, aT, sdT) = ses.MatchInputs(mT); int myT = mT.HomeClubId == hc1.Id ? 0 : 1;
                    var cmds = new[] { new MatchCommandRecord { MatchKey = mT.Key, Chain = 40, ClubId = hc1.Id, Kind = GameSession.MatchCmdTakeover } };
                    var rT = new MatchSim(w1).Play(hT, aT, sdT, cmds); var r0 = new MatchSim(w1).Play(hT, aT, sdT, Array.Empty<MatchCommandRecord>());
                    var ev = rT.Events.FirstOrDefault(e => e.Type == MatchEventType.Substitution && e.Team == myT && (e.Text ?? "").Contains("takes charge"));
                    int aiLines = rT.TacticLog.Count(tl => tl.Team == myT && tl.Who == "AI"), aiSubs = rT.Events.Count(e => e.Type == MatchEventType.Substitution && e.Team == myT && e.PlayerId >= 0 && e.OtherId >= 0);
                    Console.WriteLine($"AI devralma (motor): {rT.HomeName} {rT.Score} {rT.AwayName} (devralmasız {r0.Score}); olay {(ev != null ? ev.MinuteText + "' " + ev.Text : "YOK")}; AI taktik kaydı {aiLines} satır, AI değişikliği {aiSubs} → {(ev != null && aiLines >= 1 ? "OK" : "HATA")}");
                }
                {   // EKRAN SANİYESİ (skor tabloları golü menajerin ekranında olduktan sonra gösterir): MatchProgressCommand.Clock paketle gidip gelir; oturum koltuğun o maçtaki saniyesini tutar (geriye gitmez, başka maçta −1),
                    // sahiplik bildirimi küçülmez; kayda / durum özetine girmez
                    var pc0 = (MatchProgressCommand)SuperLig.Core.Net.CommandCodec.Decode(SuperLig.Core.Net.CommandCodec.Encode(new MatchProgressCommand { Seat = 0, MatchKey = "k", Chain = 7, Clock = 1234 }));
                    var cpC = SaveGame.FromBytes(SaveGame.ToBytes(ses, 0), out _); var wC = cpC.World; var hcC = wC.GetHumanClub(0);
                    var mC = wC.Fixture.Matches.Where(x => !x.Played && (x.HomeClubId == hcC.Id || x.AwayClubId == hcC.Id)).OrderBy(x => x.Date).First();
                    for (int g = 0; g < 60 && wC.Calendar.Today.Date < mC.Date.Date; g++) Cont(cpC, wC, 0);
                    bool onDay = wC.Calendar.Today.Date == mC.Date.Date; long h0 = cpC.StateHash();
                    cpC.Execute(new MatchProgressCommand { Seat = 0, MatchKey = mC.Key, Chain = 5, Clock = 300 });
                    cpC.Execute(new MatchProgressCommand { Seat = 0, MatchKey = mC.Key, Chain = 5, Clock = 250 });   // geriye gitmez
                    cpC.Execute(new MatchProgressCommand { Seat = 0, MatchKey = mC.Key, Chain = 3, Clock = 420 });   // yalnız saniye ilerler (golü geçtim), sahiplik küçülmez
                    int clk = cpC.MatchClock(0, mC.Key), prg = cpC.MatchProgress(0, mC.Key), other = cpC.MatchClock(0, "x");
                    var snap = SaveGame.FromBytes(SaveGame.ToBytes(cpC, 0), out _);
                    Console.WriteLine($"Ekran saniyesi: paket {pc0.Chain}/{pc0.Clock}; maç günü={onDay}; oturum saniye {clk} (420), sahiplik {prg} (5), başka maç {other} (−1); anlık görüntüde saniye {snap.MatchClock(0, mC.Key)} (−1: taşınmaz), sahiplik {snap.MatchProgress(0, mC.Key)} "
                        + $"→ {(pc0.Chain == 7 && pc0.Clock == 1234 && onDay && clk == 420 && prg == 5 && other == -1 && snap.MatchClock(0, mC.Key) == -1 ? "TAMAM" : "HATA")}");
                    // DURAKLAMA ("Waiting for <menajer>…"; maç seyretme): MatchProgressCommand.Paused paketle gidip gelir; her bildirim o anki durumu taşır (durdur → sürdür), başka maçta ve maç bitince (sonsuz sahiplik) yok;
                    // yalnız gösterim — durum özeti değişmez, anlık görüntüye taşınmaz
                    var pp0 = (MatchProgressCommand)SuperLig.Core.Net.CommandCodec.Decode(SuperLig.Core.Net.CommandCodec.Encode(new MatchProgressCommand { Seat = 0, MatchKey = "k", Chain = 2, Clock = 9, Paused = true, ScreenMs = 9750, Rate = 1.2f }));
                    bool pz0 = cpC.MatchPaused(0, mC.Key);
                    cpC.Execute(new MatchProgressCommand { Seat = 0, MatchKey = mC.Key, Chain = 5, Clock = 430, Paused = true });
                    bool pz1 = cpC.MatchPaused(0, mC.Key), pzX = cpC.MatchPaused(0, "x"), pzSnap = SaveGame.FromBytes(SaveGame.ToBytes(cpC, 0), out _).MatchPaused(0, mC.Key);
                    cpC.Execute(new MatchProgressCommand { Seat = 0, MatchKey = mC.Key, Chain = 5, Clock = 431 });
                    bool pz2 = cpC.MatchPaused(0, mC.Key);
                    cpC.Execute(new MatchProgressCommand { Seat = 0, MatchKey = mC.Key, Chain = int.MaxValue, Clock = 432, Paused = true });
                    // EKRANIN TAM ANI VE HIZI (seyirci menajerin ekranını birebir izler): ScreenMs / Rate paketle gidip gelir; oturum son bildirimi tutar, başka maçta yok, bildirilmemişse (−1) eskisi kalır
                    bool scr0 = cpC.MatchScreen(0, mC.Key, out _, out _);
                    cpC.Execute(new MatchProgressCommand { Seat = 0, MatchKey = mC.Key, Chain = 5, Clock = 431, ScreenMs = 432500, Rate = 60f });
                    cpC.Execute(new MatchProgressCommand { Seat = 0, MatchKey = mC.Key, Chain = 5, Clock = 431 });
                    bool scr1 = cpC.MatchScreen(0, mC.Key, out double scC, out double scR), scrX = cpC.MatchScreen(0, "x", out _, out _);
                    bool scrOk = pp0.ScreenMs == 9750 && Math.Abs(pp0.Rate - 1.2f) < 1e-6 && pc0.ScreenMs == -1 && !scr0 && scr1 && Math.Abs(scC - 432.5) < 1e-9 && Math.Abs(scR - 60) < 1e-9 && !scrX;
                    bool pz3 = cpC.MatchPaused(0, mC.Key), sameHash = cpC.StateHash() == h0;
                    Console.WriteLine($"Maç duraklaması: paket {pp0.Paused}/{pc0.Paused} (True/False); önce {pz0}, durdur {pz1}, başka maç {pzX}, anlık görüntü {pzSnap}, sürdür {pz2}, maç bitti {pz3}; ekran anı {scC:0.0} sn hız {scR:0} (432,5 / 60; paket {pp0.ScreenMs} ms) → {(scrOk ? "ok" : "HATA")}; durum özeti aynı={sameHash} "
                        + $"→ {(pp0.Paused && !pc0.Paused && pp0.Clock == 9 && !pz0 && pz1 && !pzX && !pzSnap && !pz2 && !pz3 && scrOk && sameHash ? "TAMAM" : "HATA")}");
                }
                {   // DEVRE ARASI DEĞİŞİKLİĞİ: canlı yol — motor devre adımında bekletilir, komut o adımın sahipliğiyle (CurrentChain) damgalanıp hemen uygulanır; ikinci yarıya giren oyuncu sahada, çıkan dışarıda başlar
                    // (başlama vuruşu dizilişinde, taç çizgisinde değil); gün sonu yolu (aynı komut kayıttan) aynı maçı verir; eski damga (NextChain) değişikliği ikinci yarının ilk sahipliğine bırakırdı
                    var mH = w1.Fixture.Matches.Where(x => !x.Played && (x.HomeClubId == hc1.Id || x.AwayClubId == hc1.Id)).OrderBy(x => x.Date).First();
                    var (hH, aH, sdH) = ses.MatchInputs(mH); int myH = mH.HomeClubId == hc1.Id ? 0 : 1;
                    var live = new MatchSim(w1) { KeepFrames = true }; live.Begin(hH, aH, sdH);
                    while (!live.HalfTimeReached && live.Step()) { }
                    bool pending = live.HalfBreakPending; int chainH = live.CurrentChain, lastRec = live.Report.Chains.Count > 0 ? live.Report.Chains[live.Report.Chains.Count - 1].Index : 0;
                    int halfBase = live.Report.Chains.Where(c => c.Index < live.HalfChain).Select(c => c.Index).DefaultIfEmpty(0).Max();   // devre arasından önce başlamış son sahiplik (başlama vuruşu başka takımdaysa onun sahipliği devre adımında başlar: CurrentChain = HalfChain + 1)
                    var lv = live.Live(myH).ToList();
                    var outP = lv.Where(x => x.OnPitch && !x.Gk).OrderBy(x => x.Energy).First(); var inP = lv.First(x => !x.OnPitch && !x.Used && !w1.GetPlayer(x.PlayerId).IsGoalkeeper);
                    bool ok1 = live.ApplySub(myH, outP.PlayerId, inP.PlayerId, out string errH);
                    int idxIn = live.FrameIds.ToList().IndexOf(inP.PlayerId), idxOut = live.FrameIds.ToList().IndexOf(outP.PlayerId); var fH = live.Frames[live.Frames.Count - 1];
                    bool frameOk = idxIn >= 0 && fH.X[idxIn] >= 0 && fH.Y[idxIn] > 1 && fH.Y[idxIn] < 67 && fH.X[idxOut] < 0;   // devre arası karesi: giren sahada (çizgide değil), çıkan yok
                    int windows = live.SubWindowsLeft(myH);
                    while (live.Step()) { }
                    var repL = live.Report;
                    var cmdH = new[] { new MatchCommandRecord { MatchKey = mH.Key, Chain = chainH, ClubId = hc1.Id, Kind = GameSession.MatchCmdSub, A = outP.PlayerId, B = inP.PlayerId } };
                    var repR = new MatchSim(w1).Play(hH, aH, sdH, cmdH);
                    var evS = repL.Events.FirstOrDefault(e => e.Type == MatchEventType.Substitution && e.Team == myH && e.PlayerId == inP.PlayerId);
                    bool same = repL.Score == repR.Score && repL.Events.Count == repR.Events.Count && repL.TotalSeconds == repR.TotalSeconds;
                    bool before = evS != null && evS.Second <= repL.FirstHalfSeconds + 1;   // devre arasında (ikinci yarının ilk saniyesinden önce)
                    Console.WriteLine($"Devre arası değişikliği: aralık açık={pending}, devre arası sahipliği {live.HalfChain} (önceki {halfBase}), komut sahipliği {chainH} (son kayıtlı {lastRec}); {(ok1 ? "uygulandı" : "RED: " + errH)} — olay {(evS != null ? evS.MinuteText + "' " + evS.Text : "YOK")} ({evS?.Second} sn; devre {repL.FirstHalfSeconds} sn → devre arasında={before}); "
                        + $"devre karesinde giren sahada / çıkan yok={frameOk}; duraklama hakkı {windows} (harcanmadı={windows == GameConfig.Current.MatchSubWindows}); canlı {repL.Score} = gün sonu {repR.Score}, olay {repL.Events.Count}/{repR.Events.Count}={same} "
                        + $"→ {(pending && ok1 && live.HalfChain == halfBase + 1 && chainH >= live.HalfChain && chainH <= live.HalfChain + 1 && before && frameOk && windows == GameConfig.Current.MatchSubWindows && same ? "TAMAM" : "HATA")}");
                }
                {   // YAŞ YÜKÜ: çarpanlar, maç sonrası toparlanma (90 dk oynayıp 58'e inen oyuncu, gün gün) ve maç içi yorulma (aynı maç, aynı seed: kulübün ilk 11'i 8 yaş yaşlandırılınca maç sonu enerjisi)
                    string Fac(int age) { var q = new Player { Age = age, Position = Position.CM }; return $"{age}: toparlanma ×{Fitness.AgeRecovery(q):0.00} · yorulma ×{Fitness.AgeFatigue(q):0.00} · sakatlık ×{Fitness.AgeInjuryRisk(q):0.00} · iyileşme ×{Fitness.AgeHeal(q):0.00}"; }
                    Console.WriteLine("Yaş yükü çarpanları — " + string.Join(" | ", new[] { 28, 31, 34, 37, 40 }.Select(Fac)) + $" | kaleci 36: toparlanma ×{Fitness.AgeRecovery(new Player { Age = 36, Position = Position.GK }):0.00}");
                    string Rec(int age) { var q = new Player { Age = age, Position = Position.CM, Condition = 58 }; var seq = new System.Collections.Generic.List<int>(); for (int d = 0; d < 7; d++) { q.Condition = Math.Min(100, q.Condition + Fitness.ExpectedRecovery(q, 1.0)); seq.Add(q.Condition); } return $"{age} yaş: {string.Join(" → ", seq)}"; }
                    Console.WriteLine($"Toparlanma (58'den, 7 gün; seans etkisi yok; aralıkların ortasıyla — taban {string.Join("–", GameConfig.Current.ConditionRecoverBase)}, açığın %{string.Join("–", GameConfig.Current.ConditionRecoverPct)}'i, oyuncu başına her gün kurayla): " + string.Join(" | ", new[] { 28, 34, 37 }.Select(Rec)));
                    var mA = w1.Fixture.Matches.Where(x => !x.Played && (x.HomeClubId == hc1.Id || x.AwayClubId == hc1.Id)).OrderBy(x => x.Date).First();
                    var (hA, aA, sdA) = ses.MatchInputs(mA); int myA = mA.HomeClubId == hc1.Id ? 0 : 1; var luA = (myA == 0 ? hA : aA).Lineup;
                    var xi = hc1.PlayerIds.Select(w1.GetPlayer).Where(q => q != null && luA.IsStarter(q.Id) && !q.IsGoalkeeper).ToList();
                    double EndEnergy() { var en = new System.Collections.Generic.List<double>(); for (int k = 0; k < 8; k++) { var r = new MatchSim(w1).Play(hA, aA, sdA + k * 7919, Array.Empty<MatchCommandRecord>()); en.AddRange(r.Players.Where(pm => pm.Team == myA && pm.Started && pm.MinutesPlayed(r.TotalSeconds) >= 85 && xi.Any(q => q.Id == pm.PlayerId)).Select(pm => pm.EnergyEnd)); } return en.Count == 0 ? 0 : en.Average(); }   // 8 seed ortalaması (tek maç kaotik: yaşlıda daha az koşu yapılan maçta sonuç tersine dönebiliyordu)
                    double e0 = EndEnergy(); double avgAge = xi.Average(q => q.Age);
                    foreach (var q in xi) q.Age += 8; double e8 = EndEnergy(); foreach (var q in xi) q.Age -= 8;
                    Console.WriteLine($"Maç içi yorulma (aynı maç, 8 seed ortalaması; ilk 11 saha oyuncuları, 85+ dk oynayanlar): yaş ort {avgAge:0.0} → maç sonu enerji {e0:0.0}; 8 yaş yaşlı ({avgAge + 8:0.0}) → {e8:0.0} → {(e8 < e0 ? "OK" : "HATA")}");
                }
                {   // OFSAYT: pas oynanır, ofsayttaki alıcı topla buluşunca düdük (Offside olayı) ve rakibe alıcının pas anındaki yerinden serbest vuruş; top ona ulaşmazsa oyun sürer. Kılpayı: hattın ötesindeki pay küçük.
                    // Geç bayrak: bir kısmında oyun sürer — gol olursa top ağlara gider, sonra düdük (gol iptal: skor değişmez). İnsan kulübünün sıradaki maçı, 80 seed
                    var mO = w1.Fixture.Matches.Where(x => !x.Played && (x.HomeClubId == hc1.Id || x.AwayClubId == hc1.Id)).OrderBy(x => x.Date).First();
                    var (hO, aO, sdO) = ses.MatchInputs(mO); const int nO = 80;
                    int called = 0, flagged = 0, badO = 0, noGoal = 0; var margins = new System.Collections.Generic.List<double>(); var delays = new System.Collections.Generic.List<double>(); var netToWhistle = new System.Collections.Generic.List<double>(); var perMatch = new System.Collections.Generic.List<int>(); string sampleO = null, sampleG = null;
                    for (int k = 0; k < nO; k++)
                    {
                        var sim = new MatchSim(w1) { KeepFrames = k < 6 }; var rp = sim.Play(hO, aO, sdO + k * 7919, Array.Empty<MatchCommandRecord>());
                        var offs = rp.Events.Where(e => e.Type == MatchEventType.Offside).ToList(); called += offs.Count; flagged += sim.OffsideFlagged[0] + sim.OffsideFlagged[1]; perMatch.Add(offs.Count);
                        if (rp.Stats[0].Offsides + rp.Stats[1].Offsides != offs.Count) badO++;
                        if (rp.Events.Count(e => e.Type == MatchEventType.Goal) != rp.HomeGoals + rp.AwayGoals) badO++;   // skor = sayılan goller (iptal edilen sayılmaz)
                        foreach (var e in offs)
                        {
                            margins.Add(e.Margin);
                            // düdükten sonra: o sahiplik biter (golsüz), sıradaki sahiplik rakibindir (serbest vuruş)
                            var ch = rp.Chains.FirstOrDefault(c => c.Index == e.Chain); var nx = rp.Chains.Where(c => c.StartSecond >= e.Second && c.Index > e.Chain).OrderBy(c => c.Index).FirstOrDefault();
                            // düdük ofsayta düşen takımın sahipliğindeyse o sahiplik orada biter (golsüz) ve sıradaki rakibindir; geç bayrakta düdük rakibin sahipliğine de düşebilir (rakip topu uzaklaştırdı, top öldü — serbest vuruş onun sahipliğini sürdürür)
                            bool own = ch != null && ch.Team == e.Team;
                            if (ch == null || (own && (ch.Goal || ch.EndSecond > e.Second + 1 || (nx != null && nx.Team != 1 - e.Team))) || e.PlayerId < 0 || e.Margin < 0.29 || e.Margin > GameConfig.Current.MatchOffsideMaxMargin + 0.01) badO++;
                            if (e.Success)
                            {   // gol iptal: hemen öncesinde ağlara giden şut (Chance, sonuç Goal) var; top ağa girdikten sonra düdük
                                noGoal++; var shot = rp.Events.LastOrDefault(x => x.Type == MatchEventType.Chance && x.Outcome == ShotOutcome.Goal && x.Team == e.Team && x.At <= e.At && e.At - x.At < 8);
                                if (shot == null) badO++; else netToWhistle.Add(e.At - shot.At);
                                if (sampleG == null) sampleG = $"{e.MinuteText}' {shot?.Text} → {e.Text} (skor {rp.Score})";
                            }
                            if (sim.KeepFrames && !e.Success && e.OtherId >= 0)
                            {   // kare kaydı: pasın çıkışından (pası verenin topu tuttuğu son kare) düdüğe geçen süre
                                var fr = sim.Frames; int i0 = sim.FrameIndexAfter(e.At) - 1; while (i0 > 0 && fr[i0].Holder != e.OtherId && e.At - fr[i0].T < 12) i0--;
                                if (i0 > 0 && fr[i0].Holder == e.OtherId) delays.Add(e.At - fr[i0].T);
                                if (sampleO == null) sampleO = $"{e.MinuteText}' {e.Text} (hattın {e.Margin:0.0} m ötesinde; pası veren {w1.GetPlayer(e.OtherId)?.Name.Split(' ').Last() ?? "-"})";
                            }
                        }
                    }
                    margins.Sort(); double med = margins.Count > 0 ? margins[margins.Count / 2] : 0, mx = margins.Count > 0 ? margins[margins.Count - 1] : 0;
                    Console.WriteLine($"Ofsayt ({nO} maç): pas anında yakalanan {(double)flagged / nO:0.00} / maç → düdük {(double)called / nO:0.00} / maç (%{(flagged > 0 ? 100.0 * called / flagged : 0):0}; kalanında top alıcıya ulaşmadı ya da geç bayrakta rakip kaptı — oyun sürdü); ofsaytsız maç {perMatch.Count(x => x == 0)}, en çok {perMatch.Max()}; "
                        + $"hattın ötesindeki pay {(margins.Count > 0 ? margins[0] : 0):0.00}–{mx:0.00} m (ortanca {med:0.00}); pastan düdüğe {(delays.Count > 0 ? delays.Average() : 0):0.0} sn; iptal edilen gol {noGoal} ({nO} maçta; top ağda → düdük {(netToWhistle.Count > 0 ? netToWhistle.Average() : 0):0.0} sn); kural tutmayan {badO} → {(badO == 0 && called > 0 ? "TAMAM" : "HATA")}");
                    if (sampleO != null) Console.WriteLine("  örnek — " + sampleO);
                    if (sampleG != null) Console.WriteLine("  gol iptal örneği — " + sampleG);
                }
                {   // MAÇIN İLK DAKİKALARI: sakatlık ve kart o maçın eşiğinden önce çıkmaz (eşik maç başına rastgele, GameConfig.MatchInjuryFrom* / MatchCardFrom* dakika — 10 … 15); eşik kapalıyken (0 / 0) ilk dakikalarda da çıkar. İnsan kulübünün sıradaki maçı, 40 seed
                    var mE = w1.Fixture.Matches.Where(x => !x.Played && (x.HomeClubId == hc1.Id || x.AwayClubId == hc1.Id)).OrderBy(x => x.Date).First();
                    var (hE, aE, sdE) = ses.MatchInputs(mE); var cfgE = GameConfig.Current; const int nE = 40;
                    bool IsCard(MatchEvent e) => e.Type == MatchEventType.YellowCard || e.Type == MatchEventType.RedCard;
                    (int injEarly, int cardEarly, int injBefore, int cardBefore, double inj, double yel, double red, double fromLo, double fromHi, int firstInj, int firstCard, int distinct) RunE()
                    {
                        int injEarly = 0, cardEarly = 0, injBefore = 0, cardBefore = 0, firstInj = int.MaxValue, firstCard = int.MaxValue; double inj = 0, yel = 0, red = 0, lo = double.MaxValue, hi = 0; var seen = new System.Collections.Generic.HashSet<int>();
                        for (int k = 0; k < nE; k++)
                        {
                            var sim = new MatchSim(w1); var rp = sim.Play(hE, aE, sdE + k * 7919, Array.Empty<MatchCommandRecord>());
                            lo = Math.Min(lo, Math.Min(sim.InjuryFromSecond, sim.CardFromSecond)); hi = Math.Max(hi, Math.Max(sim.InjuryFromSecond, sim.CardFromSecond)); seen.Add((int)sim.InjuryFromSecond); seen.Add((int)sim.CardFromSecond);
                            foreach (var e in rp.Events)
                            {
                                if (e.Type == MatchEventType.Injury) { inj++; if (e.Second < 600) injEarly++; if (e.Second < sim.InjuryFromSecond) injBefore++; firstInj = Math.Min(firstInj, e.Second); }
                                else if (IsCard(e)) { if (e.Type == MatchEventType.YellowCard) yel++; else red++; if (e.Second < 600) cardEarly++; if (e.Second < sim.CardFromSecond) cardBefore++; firstCard = Math.Min(firstCard, e.Second); }
                            }
                        }
                        return (injEarly, cardEarly, injBefore, cardBefore, inj / nE, yel / nE, red / nE, lo, hi, firstInj, firstCard, seen.Count);
                    }
                    var on = RunE();
                    double i0 = cfgE.MatchInjuryFromMin, i1 = cfgE.MatchInjuryFromMax, c0 = cfgE.MatchCardFromMin, c1 = cfgE.MatchCardFromMax;
                    cfgE.MatchInjuryFromMin = cfgE.MatchInjuryFromMax = cfgE.MatchCardFromMin = cfgE.MatchCardFromMax = 0; var off = RunE();
                    cfgE.MatchInjuryFromMin = i0; cfgE.MatchInjuryFromMax = i1; cfgE.MatchCardFromMin = c0; cfgE.MatchCardFromMax = c1;
                    var simA = new MatchSim(w1); simA.Play(hE, aE, sdE, Array.Empty<MatchCommandRecord>()); var simB = new MatchSim(w1); simB.Play(hE, aE, sdE, Array.Empty<MatchCommandRecord>());   // aynı seed aynı eşik (canlı ekran = gün sonu tekrarı)
                    bool detE = simA.InjuryFromSecond == simB.InjuryFromSecond && simA.CardFromSecond == simB.CardFromSecond && simA.Report.Events.Count == simB.Report.Events.Count;
                    bool okE = on.injBefore == 0 && on.cardBefore == 0 && on.injEarly == 0 && on.cardEarly == 0 && on.fromLo >= i0 * 60 - 0.01 && on.fromHi <= Math.Max(i1, c1) * 60 + 0.01 && on.distinct > nE && off.injEarly + off.cardEarly > 0 && off.fromHi == 0 && detE;
                    Console.WriteLine($"Maçın ilk dakikaları ({nE} maç): eşikler {on.fromLo / 60:0.0}–{on.fromHi / 60:0.0} dk ({on.distinct} ayrı değer); eşikten önce sakatlık {on.injBefore}, kart {on.cardBefore}; ilk sakatlık {on.firstInj / 60 + 1}', ilk kart {on.firstCard / 60 + 1}'; "
                        + $"maç başı sakatlık {on.inj:0.00} · sarı {on.yel:0.00} · kırmızı {on.red:0.00} | eşik kapalı (0 / 0): ilk 10 dakikada sakatlık {off.injEarly}, kart {off.cardEarly}; maç başı sakatlık {off.inj:0.00} · sarı {off.yel:0.00} · kırmızı {off.red:0.00}; aynı seed aynı eşik={detE} → {(okE ? "TAMAM" : "HATA")}");
                }
                {   // MAÇ İÇİNDE HAZIR TAKTİK (1 · 2 · 3): kulübün taktik yuvasına geçiş — stil ve mentalite yuvanınki, aşinalık kulübün o seçeneklerdeki BİRLEŞİK puanı (oynanan diziliş %40 + stil %40 + mentalite %20), talimatlar 3–5 dk sonra;
                    // ELLE STİL / MENTALİTE DEĞİŞİMİ: aynı hesap — eski seçime dönünce eski değer (kayıp yok); oynanan seçeneklerin süreleri rapora yazılır (MatchReport.Usage: alanların toplamı maçın süresi);
                    // komut (MatchTacticCommand.Preset) paketle gidip gelir, kayda tür 6 girer, kurulmamış yuva reddedilir; aynı girdi + aynı komutla iki motor aynı maçı oynar (canlı = gün sonu tekrarı)
                    var cpP = SaveGame.FromBytes(SaveGame.ToBytes(ses, 0), out _); var wP = cpP.World; var hcP = wP.GetHumanClub(0);
                    var mP = wP.Fixture.Matches.Where(x => !x.Played && (x.HomeClubId == hcP.Id || x.AwayClubId == hcP.Id)).OrderBy(x => x.Date).First();
                    for (int g = 0; g < 60 && wP.Calendar.Today.Date < mP.Date.Date; g++) Cont(cpP, wP, 0);
                    // ikinci yuva: başka stil, başka mentalite, kendi aşinalığı, bir talimatı farklı; üçüncü yuva kurulmamış
                    var t0 = hcP.Tactics[hcP.ActiveTactic]; int s2 = (hcP.ActiveTactic + 1) % 3, s3 = (hcP.ActiveTactic + 2) % 3; var t2 = hcP.Tactics[s2];
                    if (t2.Lineup == null) t2.Lineup = Lineup.AutoPick(wP, hcP, "4-4-2");
                    t2.Style = t0.Style == TacticStyle.CounterAttack ? TacticStyle.WingPlay : TacticStyle.CounterAttack; t2.Mentality = t0.Mentality == Mentality.Defensive ? Mentality.Attacking : Mentality.Defensive;
                    t2.Set(Instruction.Tempo, t0.Get(Instruction.Tempo) >= 1 ? -1 : 1);
                    hcP.Tactics[s3].Lineup = null;
                    var (hP, aP, sdP) = cpP.MatchInputs(mP); int tmP = mP.HomeClubId == hcP.Id ? 0 : 1; var inP = tmP == 0 ? hP : aP;
                    var pk = (MatchTacticCommand)SuperLig.Core.Net.CommandCodec.Decode(SuperLig.Core.Net.CommandCodec.Encode(new MatchTacticCommand { Seat = 0, MatchKey = "k", Chain = 9, Preset = 2 }));
                    var pk0 = (MatchTacticCommand)SuperLig.Core.Net.CommandCodec.Decode(SuperLig.Core.Net.CommandCodec.Encode(new MatchTacticCommand { Seat = 0, MatchKey = "k", Chain = 9, Style = 1, Mentality = 3 }));
                    var rBad = cpP.Execute(new MatchTacticCommand { Seat = 0, MatchKey = mP.Key, Chain = 40, Preset = s3 });
                    var rOk = cpP.Execute(new MatchTacticCommand { Seat = 0, MatchKey = mP.Key, Chain = 40, Preset = s2 });
                    var recs = cpP.MatchCommandsFor(mP).ToList();
                    // motor: 40. sahipliğe kadar oyna, hazır taktik uygulanınca bak
                    var eP = new MatchSim(wP); eP.Begin(hP, aP, sdP);
                    var famP = hcP.Familiarity; int f0 = eP.FormationOf(tmP);
                    int pre0 = eP.PresetOf(tmP); double fam0 = eP.TacticOf(tmP).Familiarity; var st0 = eP.TacticOf(tmP).Style;
                    bool startOk = f0 >= 0 && f0 == famP.IndexOf(inP.Lineup) && Math.Abs(fam0 - famP.Combined(f0, t0.Style, t0.Mentality)) < 0.01 && Math.Abs(fam0 - famP.Of(t0)) < 0.01;   // maç başı: oynanan diziliş + stil + mentalitenin birleşik puanı
                    while (!eP.Done && eP.CurrentChain < 40) eP.Step();
                    eP.ApplyPreset(tmP, s2); var tA = eP.TacticOf(tmP); double famA = tA.Familiarity, famAExp = famP.Combined(eP.FormationOf(tmP), t2.Style, t2.Mentality); int preA = eP.PresetOf(tmP); long instrA = tA.PackInstructions();
                    bool instrLater = instrA == t0.PackInstructions();   // talimatlar hemen değişmez
                    for (int g = 0; g < 2000 && !eP.Done && eP.TacticOf(tmP).PackInstructions() == instrA; g++) eP.Step();
                    bool instrSettled = eP.TacticOf(tmP).PackInstructions() == t2.PackInstructions();
                    eP.ApplyTactic(tmP, t0.Style, t2.Mentality); double famH = eP.TacticOf(tmP).Familiarity, famHExp = famP.Combined(eP.FormationOf(tmP), t0.Style, t2.Mentality); int preH = eP.PresetOf(tmP);   // elle stil değişimi: oynanan diziliş + o stil + o mentalitenin birleşik puanı, hazır taktik değil
                    var eR = new MatchSim(wP); eR.Begin(hP, aP, sdP); var stOther = Tactic.Styles.First(x => x != t0.Style); var mnOther = Tactic.Mentalities.First(x => x != t0.Mentality);   // taze motor: stil ve mentalite ayrı ayrı; geri dönünce eski değer
                    eR.ApplyTactic(tmP, stOther, t0.Mentality); double famO = eR.TacticOf(tmP).Familiarity, famOExp = famP.Combined(f0, stOther, t0.Mentality);
                    eR.ApplyTactic(tmP, stOther, mnOther); double famM = eR.TacticOf(tmP).Familiarity, famMExp = famP.Combined(f0, stOther, mnOther);
                    eR.ApplyTactic(tmP, t0.Style, t0.Mentality); double famBackR = eR.TacticOf(tmP).Familiarity;
                    bool noHalf = Math.Abs(famH - famHExp) < 0.01 && Math.Abs(famO - famOExp) < 0.01 && Math.Abs(famM - famMExp) < 0.01 && Math.Abs(famBackR - fam0) < 0.01 && inP.Fam != null && inP.StyleFamiliarity == null;
                    var eQ = new MatchSim(wP); eQ.Begin(hP, aP, sdP); bool noPre = !eQ.ApplyPreset(1 - tmP, 0) && eQ.PresetOf(1 - tmP) == -1;   // yapay zekâ takımında hazır taktik yok
                    var r1 = new MatchSim(wP).Play(hP, aP, sdP, recs); var r2 = new MatchSim(wP).Play(hP, aP, sdP, recs); var rN = new MatchSim(wP).Play(hP, aP, sdP, Array.Empty<MatchCommandRecord>());
                    bool sameP = r1.HomeGoals == r2.HomeGoals && r1.AwayGoals == r2.AwayGoals && r1.Events.Count == r2.Events.Count, evP = r1.Events.Any(x => x.Text != null && x.Text.Contains($"tactic {s2 + 1} —"));
                    // oynanan seçeneklerin süreleri: üç alanın toplamı maçın süresi; komutlu maçta iki stil de oynandı, komutsuzda yalnız başlangıç stili; yapay zekâ takımının süreleri de tutulur (kazanç yalnız insan kulübüne yazılır)
                    var uP = r1.Usage[tmP]; var uN = rN.Usage[tmP]; var uA = r1.Usage[1 - tmP];
                    bool useP = uP.TotalSec > 5000 && Math.Abs(uP.FormSec.Sum() + uP.OtherFormSec - uP.TotalSec) < 0.01 && Math.Abs(uP.StyleSec.Sum() - uP.TotalSec) < 0.01 && Math.Abs(uP.MentSec.Sum() - uP.TotalSec) < 0.01
                        && uP.StyleSec[(int)t0.Style] > 0 && uP.StyleSec[(int)t2.Style] > 0 && uP.MentSec[(int)t2.Mentality] > 0 && uN.StyleSec[(int)t2.Style] == 0 && Math.Abs(uN.StyleSec[(int)t0.Style] - uN.TotalSec) < 0.01 && Math.Abs(uA.TotalSec - uP.TotalSec) < 0.01;
                    bool okP = pk.Preset == 2 && pk0.Preset == -1 && pk0.Style == 1 && pk0.Mentality == 3 && !rBad.Ok && rOk.Ok && recs.Count == 1 && recs[0].Kind == GameSession.MatchCmdPreset && recs[0].A == s2
                        && inP.Presets != null && inP.Presets[s3] == null && inP.ActivePreset == hcP.ActiveTactic && pre0 == hcP.ActiveTactic && preA == s2 && tA.Style == t2.Style && tA.Mentality == t2.Mentality && Math.Abs(famA - famAExp) < 0.01
                        && startOk && instrLater && instrSettled && noHalf && preH == -1 && noPre && sameP && evP && useP;
                    Console.WriteLine($"Hazır taktik (maç içi): paket yuva {pk.Preset} / {pk0.Preset}; kurulmamış yuva: {rBad.Message}; kayıt tür {(recs.Count > 0 ? recs[0].Kind : -1)} yuva {(recs.Count > 0 ? recs[0].A + 1 : 0)}; başlangıç yuva {pre0 + 1} ({TacticFamiliarity.OptionLabel(FamArea.Formation, f0)} / {Tactic.StyleLabel(st0)}, aşinalık {fam0:0.0} = birleşik {startOk}) → yuva {preA + 1} ({Tactic.StyleLabel(tA.Style)} / {Tactic.MentalityLabel(tA.Mentality)}, aşinalık {famA:0.0} — beklenen {famAExp:0.0}); "
                        + $"talimatlar sonradan={instrLater}, yerleşti={instrSettled}; elle stil değişimi: aşinalık {famH:0.0} (beklenen {famHExp:0.0}), yuva {preH}; taze motorda {Tactic.StyleLabel(t0.Style)} {fam0:0.0} → {Tactic.StyleLabel(stOther)} {famO:0.0} (beklenen {famOExp:0.0}) → {Tactic.MentalityLabel(mnOther)} {famM:0.0} (beklenen {famMExp:0.0}) → geri {famBackR:0.0}; hepsi birleşik puan={noHalf}; AI takımında yok={noPre}; tekrar aynı={sameP} ({r1.Score}; komutsuz {rN.Score}), olay={evP}; "
                        + $"oynanan süreler ({uP.TotalSec / 60:0.0} dk): {string.Join(" · ", Tactic.Styles.Where(x => uP.StyleSec[(int)x] > 0).Select(x => $"{Tactic.StyleLabel(x)} {uP.StyleSec[(int)x] / 60:0.0}"))}; hazır diziliş dışı {uP.OtherFormSec / 60:0.0} dk; toplamlar tutuyor={useP} → {(okP ? "TAMAM" : "HATA")}");
                }
                {   // TAŞINAN SAKATLIK AĞIRLAŞIR: çok hafif / hafif sakatlıkla oynamayı sürdüren oyuncunun sakatlığı sahada kaldıkça orta / ağıra dönebilir (GameConfig.MatchInjuryWorsen*) — oyuncu o an oyundan çıkar,
                    // kayıttaki derece orta / ağır olur; ağırlaşan her oyuncu önce o maçta sakatlanmıştır; oran kapalıyken (0) hiç olmaz, yüksekken çok olur. İki takım da insan sayılır (hafif sakat oyunda kalır), 120 seed
                    var mW = w1.Fixture.Matches.Where(x => !x.Played && (x.HomeClubId == hc1.Id || x.AwayClubId == hc1.Id)).OrderBy(x => x.Date).First();
                    var (hW, aW, sdW) = ses.MatchInputs(mW); var cfgW = GameConfig.Current; const int nW = 120; bool hH = hW.Human, aH = aW.Human; hW.Human = aW.Human = true;
                    (int carried, int worse, int bad, int serious, double mins) RunW()
                    {
                        int carried = 0, worse = 0, bad = 0, serious = 0; double mins = 0;
                        for (int k = 0; k < nW; k++)
                        {
                            var rp = new MatchSim(w1).Play(hW, aW, sdW + k * 104729, Array.Empty<MatchCommandRecord>());
                            var hurt = new System.Collections.Generic.Dictionary<int, int>();   // oyuncu → ilk sakatlığının saniyesi (oyunda kaldıysa)
                            foreach (var e in rp.Events)
                            {
                                if (e.Type != MatchEventType.Injury || e.PlayerId < 0) continue;
                                var rec = rp.Players.First(x => x.PlayerId == e.PlayerId);
                                if (e.Text.Contains("has got worse"))
                                {
                                    worse++; if (rec.Injury == InjurySeverity.Serious) serious++;
                                    if (!hurt.TryGetValue(e.PlayerId, out int s0) || rec.OffSecond != e.Second || rec.Injury == null || rec.Injury.Value < InjurySeverity.Medium) bad++; else mins += (e.Second - s0) / 60.0;
                                }
                                else if (rec.OffSecond != e.Second && !hurt.ContainsKey(e.PlayerId)) { hurt[e.PlayerId] = e.Second; carried++; }
                            }
                        }
                        return (carried, worse, bad, serious, worse > 0 ? mins / worse : 0);
                    }
                    var onW = RunW();
                    double wm0 = cfgW.MatchInjuryWorsenMinorPerMille, wl0 = cfgW.MatchInjuryWorsenLightPerMille;
                    cfgW.MatchInjuryWorsenMinorPerMille = cfgW.MatchInjuryWorsenLightPerMille = 0; var offW = RunW();
                    cfgW.MatchInjuryWorsenMinorPerMille = cfgW.MatchInjuryWorsenLightPerMille = 60; var hiW = RunW();
                    cfgW.MatchInjuryWorsenMinorPerMille = wm0; cfgW.MatchInjuryWorsenLightPerMille = wl0; hW.Human = hH; aW.Human = aH;
                    bool okW = onW.carried > 20 && onW.worse > 0 && onW.worse < onW.carried * 0.4 && onW.bad == 0 && offW.worse == 0 && offW.carried > 20 && hiW.worse > onW.worse * 3 && hiW.bad == 0;
                    Console.WriteLine($"Taşınan sakatlık ({nW} maç, iki takım insan): oyunda kalan sakat {onW.carried} → ağırlaşan {onW.worse} (%{100.0 * onW.worse / Math.Max(1, onW.carried):0}; ağır {onW.serious}; sakatlıktan ortalama {onW.mins:0} dk sonra), kural dışı {onW.bad}; "
                        + $"oran 0: {offW.worse}/{offW.carried}; oran 60‰: {hiW.worse}/{hiW.carried} (kural dışı {hiW.bad}) → {(okW ? "TAMAM" : "HATA")}");
                }
                {   // BİLET: KARŞILIKLI TRİBÜNLER SİMETRİK (kuzey ↔ güney, batı ↔ doğu) — şablonda eş bölümlerin taban fiyatı eşit (bütün kulüpler); bilet fiyatı komutu bölümün eşine de yazılır, öteki gruplara dokunmaz; dört fiyat grubu
                    bool Sym(Stadium st) => st.Sections.All(x => { var t = st.Mirror(x); return t != null && t.BasePrice == x.BasePrice && t.Price == x.Price; });
                    int symClubs = w1.Clubs.Count(c => c.Stadium != null && Sym(c.Stadium)), allClubs = w1.Clubs.Count(c => c.Stadium != null);
                    var stT = hc1.Stadium; string Prices() => string.Join(" ", stT.Sections.Select(x => $"{x.Code} {x.Price}"));
                    string before = Prices(); int nl0 = stT.Section("NL").Price, wu0 = stT.Section("WU").Price;
                    var t1 = ses.Execute(new TicketPriceCommand { Seat = 0, Section = "SL", Price = nl0 + 25 });   // güney alt → kuzey alt da
                    bool pairNS = stT.Section("SL").Price == nl0 + 25 && stT.Section("NL").Price == nl0 + 25 && stT.Section("NU").Price == stT.Section("NU").BasePrice && stT.Section("SU").Price == stT.Section("SU").BasePrice && stT.Section("WL").Price == stT.Section("WL").BasePrice;
                    var t2 = ses.Execute(new TicketPriceCommand { Seat = 0, Section = "EU", Price = wu0 + 10 });   // doğu üst → batı üst de
                    bool pairWE = stT.Section("EU").Price == wu0 + 10 && stT.Section("WU").Price == wu0 + 10 && stT.Section("EL").Price == stT.Section("EL").BasePrice && stT.Section("NL").Price == nl0 + 25;
                    string after = Prices(); int groups = stT.Sections.Count(x => Stadium.IsPairLead(x.Code));
                    ses.Execute(new TicketPriceCommand { Seat = 0, Section = "NL", Price = nl0 }); ses.Execute(new TicketPriceCommand { Seat = 0, Section = "WU", Price = wu0 });   // geri
                    bool names = Stadium.PairName("SL") == "North & South Lower" && Stadium.PairName("EU") == "West & East Upper" && Stadium.MirrorCode("NU") == "SU" && Stadium.MirrorCode("WL") == "EL" && Stadium.MirrorCode("XX") == null;
                    Console.WriteLine($"Bilet — simetrik tribünler: eşleri eşit kulüp {symClubs}/{allClubs}; {hc1.Name} taban: {string.Join(" · ", stT.Sections.Where(x => Stadium.IsPairLead(x.Code)).Select(x => $"{Stadium.PairName(x.Code)} €{x.BasePrice}"))} (ortalama €{stT.Sections.Sum(x => (double)x.Capacity * x.BasePrice) / stT.Capacity:0.0}, dolu stad {Money.Format(stT.Sections.Sum(x => (long)x.Capacity * x.BasePrice))}); "
                        + $"SL €{nl0 + 25} + EU €{wu0 + 10}: {before} → {after} ({t1.Message}); grup {groups}; geri alındı={Prices() == before} → {(symClubs == allClubs && t1.Ok && t2.Ok && pairNS && pairWE && groups == 4 && names && Prices() == before ? "TAMAM" : "HATA")}");
                }
                {   // BAŞKA KULÜBÜN FİKSTÜRÜ (kulüp sayfasındaki Fixtures sekmesi — World.MatchesOf): sekme oyunda maçı olan her kulüpte çıkar; Championship maçının tur etiketi "Matchday N"
                    int plN = w1.SuperLigClubs.Count(c => w1.MatchesOf(c.Id).Any()), chN = w1.ChampionshipClubs.Count(c => w1.MatchesOf(c.Id).Any());
                    var domestic = new System.Collections.Generic.HashSet<int>(w1.SuperLigClubIds.Concat(w1.ChampionshipClubIds));
                    var foreign = w1.EuroCompetitions.SelectMany(e => e.League).SelectMany(m => new[] { m.HomeClubId, m.AwayClubId }).Distinct().Where(id => !domestic.Contains(id)).ToList();
                    string Kinds(Club c) => string.Join(" · ", w1.MatchesOf(c.Id).GroupBy(m => m.Competition).Select(g => $"{EuroCompetition.KindName(g.Key)} {g.Count()}"));
                    var plC = w1.SuperLigClubs.First(c => !c.IsHuman); var chC = w1.ChampionshipClubs.FirstOrDefault(); var chM = chC == null ? null : w1.MatchesOf(chC.Id).FirstOrDefault(m => m.Competition == CompetitionKind.Championship);
                    var frC = foreign.Count > 0 ? w1.GetClub(foreign[0]) : null;
                    bool fxOk = plN == w1.SuperLigClubIds.Count && chN == w1.ChampionshipClubIds.Count && chM != null && EuroCompetition.MatchLabel(chM) == $"Matchday {chM.Round}"
                        && w1.MatchesOf(plC.Id).Zip(w1.MatchesOf(plC.Id).Skip(1), (x, y) => x.Date <= y.Date).All(x => x);
                    Console.WriteLine($"Başka kulübün fikstürü: maçı olan Premier League kulübü {plN}/{w1.SuperLigClubIds.Count}, Championship {chN}/{w1.ChampionshipClubIds.Count}, Avrupa kupasındaki yabancı kulüp {foreign.Count}; "
                        + $"{plC.Name}: {Kinds(plC)} | {chC?.Name}: {(chC != null ? Kinds(chC) : "-")} (tur etiketi \"{(chM != null ? EuroCompetition.MatchLabel(chM) : "-")}\") | {frC?.Name ?? "yabancı kulüp yok"}{(frC != null ? ": " + Kinds(frC) : "")} → {(fxOk ? "TAMAM" : "HATA")}");
                }
                {   // LATEST SCORES OLAYLARI (MatchSim.ScoreItems): penaltı golü, kırmızı kart, sakatlanıp çıkan — insan kulübünün sıradaki maçı, 80 seed (insan takımında orta / ağır sakat boşluk bırakıp çıkar, hafif sakat oynamayı sürdürür;
                    // yapay zekâ her sakatı — yedeği ve hakkı varsa — o anda değiştirir). Kural: hafif sakatlıkta oyuncu değişikliğiyle çıkan YAZILMAZ (yapay zekânın o andaki değişikliği de, menajerin sonradan oyundan alması da).
                    var mS = w1.Fixture.Matches.Where(x => !x.Played && (x.HomeClubId == hc1.Id || x.AwayClubId == hc1.Id)).OrderBy(x => x.Date).First();
                    var (hS, aS, sdS) = ses.MatchInputs(mS); int myS = mS.HomeClubId == hc1.Id ? 0 : 1;
                    int nS = 80, lsGoals = 0, lsPens = 0, lsMiss = 0, lsReds = 0, injEv = 0, injHeavy = 0, injLightOff = 0, injLightSub = 0, injOn = 0, lsBad = 0, penFoul = 0, penKick = 0, penBad = 0, penIntr = 0, penMoving = 0, penBack = 0, penFramed = 0; double penDurSum = 0, penDurMin = 1e9, penDurMax = 0; string penSample = null; string lsSample = null; int candSeed = 0, candPid = -1; string candMin = "";
                    bool LsLight(PlayerMatch pm) => pm.Injury == null || pm.Injury.Value <= InjurySeverity.Light;
                    for (int k = 0; k < nS; k++)
                    {
                        var lsSim = new MatchSim(w1) { KeepFrames = k < 40 };   /* kareler yalnız ilk 40 maçta (penaltı kurulumu kontrolü): hepsinde tutmak kontrolü iki katına uzatıyordu */ var lsRep = lsSim.Play(hS, aS, sdS + k * 7919, Array.Empty<MatchCommandRecord>()); var lsIt = lsSim.ScoreItems();
                        lsGoals += lsIt.Count(x => x.IsGoal); lsPens += lsIt.Count(x => x.Kind == ScoreItemKind.PenaltyGoal); lsMiss += lsIt.Count(x => x.Kind == ScoreItemKind.PenaltyMissed); lsReds += lsIt.Count(x => x.Kind == ScoreItemKind.RedCard);
                        var lsOff = lsIt.Where(x => x.Kind == ScoreItemKind.InjuredOff).ToList(); bool lsInj = true;
                        foreach (var e in lsRep.Events.Where(e => e.Type == MatchEventType.Injury && e.PlayerId >= 0))
                        {
                            injEv++; var pm = lsRep.Players.First(q => q.PlayerId == e.PlayerId);
                            bool left = pm.OffSecond == e.Second, subbed = lsRep.Events.Any(x => x.Type == MatchEventType.Substitution && x.Second == e.Second && x.OtherId == e.PlayerId), listed = lsOff.Any(x => x.PlayerId == e.PlayerId && x.Second == e.Second);
                            if (!left) { injOn++; if (candPid < 0 && e.Team == myS && pm.OffSecond < 0 && e.Second < lsRep.FirstHalfSeconds && !w1.GetPlayer(e.PlayerId).IsGoalkeeper) { candSeed = sdS + k * 7919; candPid = e.PlayerId; candMin = e.MinuteText; } }
                            else if (!LsLight(pm)) injHeavy++; else if (subbed) injLightSub++; else injLightOff++;
                            if (listed != (left && !pm.Red && (!LsLight(pm) || !subbed))) lsInj = false;   // yazılan = o anda çıkan orta / ağır sakat + hafif sakatlıkta yerine kimse giremeden çıkan
                        }
                        // kurallar: goller skorla, penaltılar ve kırmızılar olaylarla aynı; sakatlık satırları yukarıdaki kuralla (fazlası yok); zaman sırası; yarıya kadarki liste = tam listenin o saniyeye kadarki kısmı
                        var lsHalf = lsSim.ScoreItems(lsRep.FirstHalfSeconds);
                        bool lsOk = lsIt.Count(x => x.IsGoal && x.Team == 0) == lsRep.HomeGoals && lsIt.Count(x => x.IsGoal && x.Team == 1) == lsRep.AwayGoals
                            && lsIt.Count(x => x.Kind == ScoreItemKind.PenaltyGoal) == lsRep.Events.Count(e => e.Type == MatchEventType.Goal && e.Chance == ChanceType.Penalty)
                            && lsIt.Count(x => x.Kind == ScoreItemKind.RedCard) == lsRep.Events.Count(e => e.Type == MatchEventType.RedCard && e.PlayerId >= 0)
                            && lsIt.Count(x => x.Kind == ScoreItemKind.PenaltyMissed) == lsRep.Events.Count(e => e.Type == MatchEventType.Chance && e.Chance == ChanceType.Penalty && e.Outcome != ShotOutcome.Goal)   // kaçan penaltı: gol olmayan her penaltı vuruşu
                            && lsIt.Count(x => x.Kind == ScoreItemKind.PenaltyGoal) + lsIt.Count(x => x.Kind == ScoreItemKind.PenaltyMissed) == lsRep.Events.Count(e => (e.Type == MatchEventType.Goal || e.Type == MatchEventType.Chance) && e.Chance == ChanceType.Penalty)
                            && lsIt.Where(x => x.Kind == ScoreItemKind.PenaltyMissed).All(x => !x.IsGoal && x.Suffix == " (missed P)")
                            && lsInj && lsOff.All(x => lsRep.Events.Any(e => e.Type == MatchEventType.Injury && e.PlayerId == x.PlayerId && e.Second == x.Second)) && lsOff.Select(x => x.PlayerId).Distinct().Count() == lsOff.Count
                            && lsIt.Zip(lsIt.Skip(1), (x, y) => x.Second <= y.Second).All(x => x)
                            && lsHalf.Select(x => (x.Second, x.PlayerId, x.Kind)).SequenceEqual(lsIt.Where(x => x.Second <= lsRep.FirstHalfSeconds).Select(x => (x.Second, x.PlayerId, x.Kind)));
                        if (!lsOk) lsBad++;
                        // PENALTI KURULUMU (MatchSim.BeginPenalty / PenaltyTick): her Penalty olayından sonra o takım penaltıyı kullanır (45 sn içinde) ve her penaltı vuruşunun önünde bir Penalty olayı var; vuruştan önceki son karede
                        // yasak bölgede (ceza sahası + noktanın 9,15 m'si) yalnız vurucu ve çizgisindeki kaleci var; vurucu vuruştan önce gerilmiş (son 10 sn'de noktadan en az 3 m uzaklaşmış) ve vuruş anında topun 2 m içinde
                        var pAw = lsRep.Events.Where(e => e.Type == MatchEventType.Penalty).ToList();
                        var pKicks = lsRep.Events.Where(e => (e.Type == MatchEventType.Goal || e.Type == MatchEventType.Chance) && e.Chance == ChanceType.Penalty).ToList();
                        penFoul += pAw.Count; penKick += pKicks.Count; bool penOk = pAw.Count == pKicks.Count; var fIds = lsSim.FrameIds;
                        foreach (var aw in pAw)
                        {
                            var kick = pKicks.FirstOrDefault(x => x.Team == aw.Team && x.At >= aw.At && x.At <= aw.At + 45);
                            if (kick == null) { penOk = false; Console.WriteLine($"  [penaltı tanı] verildi {aw.Second} sn ({aw.MinuteText}'), vuruş yok; ilk yarı {lsRep.FirstHalfSeconds}, toplam {lsRep.TotalSeconds}"); continue; }
                            double dur = kick.At - aw.At; penDurSum += dur; penDurMin = Math.Min(penDurMin, dur); penDurMax = Math.Max(penDurMax, dur);
                            if (lsSim.Frames.Count == 0) continue;   // kare tutulmayan maç: yalnız olay kontrolü
                            penFramed++;
                            bool right = aw.Team == 0; double spotX = right ? 94 : MatchSim.L - 94, goalX = right ? MatchSim.L : 0;
                            bool Zone(double x, double y) { double ax = right ? x : MatchSim.L - x; return ax > 88.5 && Math.Abs(y - 34) < 20.16 || Math.Sqrt((ax - 94) * (ax - 94) + (y - 34) * (y - 34)) < 9.15; }
                            var fLast = lsSim.FrameAt(kick.At - 0.25, out _); int ti = -1; for (int q = 0; q < fIds.Count; q++) if (fIds[q] == kick.PlayerId) ti = q;
                            int intr = 0, moving = 0; var fPrev = lsSim.FrameAt(kick.At - 0.75, out _);
                            for (int q = 0; q < fIds.Count; q++)
                            {
                                if (fLast.X[q] < 0 || q == ti) continue;
                                if (fPrev != null && fPrev.X[q] >= 0 && Math.Sqrt(Math.Pow(fLast.X[q] - fPrev.X[q], 2) + Math.Pow(fLast.Y[q] - fPrev.Y[q], 2)) / 0.5 > 0.6) moving++;
                                if (!Zone(fLast.X[q], fLast.Y[q])) continue;
                                if (Math.Sqrt(Math.Pow(fLast.X[q] - goalX, 2) + Math.Pow(fLast.Y[q] - 34, 2)) < 2.5) continue;   // çizgisindeki kaleci
                                intr++;
                            }
                            penIntr += intr; penMoving += moving;
                            double far = 0, atKick = ti >= 0 && fLast.X[ti] >= 0 ? Math.Sqrt(Math.Pow(fLast.X[ti] - spotX, 2) + Math.Pow(fLast.Y[ti] - 34, 2)) : 99;
                            for (double tt = Math.Max(aw.At, kick.At - 10); tt < kick.At; tt += 0.5) { var ff = lsSim.FrameAt(tt, out _); if (ff != null && ti >= 0 && ff.X[ti] >= 0) far = Math.Max(far, Math.Sqrt(Math.Pow(ff.X[ti] - spotX, 2) + Math.Pow(ff.Y[ti] - 34, 2))); }
                            if (far >= 3.0 && atKick <= 2.0) penBack++; else Console.WriteLine($"  [penaltı tanı] vurucu gerilmedi / topa gelmedi: en uzak {far:0.0} m, vuruşta {atKick:0.0} m ({aw.MinuteText}', süre {dur:0.0} sn)");
                            if (intr > 0) Console.WriteLine($"  [penaltı tanı] vuruşta yasak bölgede {intr} oyuncu ({aw.MinuteText}', süre {dur:0.0} sn)");
                            if (penSample == null)
                            {   // örnek akış: 2 sn'de bir yasak bölgedeki oyuncu sayısı (vurucu ve kaleci dâhil) ve vurucunun noktaya uzaklığı
                                var sb = new StringBuilder();
                                for (double tt = aw.At; tt < kick.At; tt += 2.0)
                                {
                                    var ff = lsSim.FrameAt(tt, out _); int inZ = 0; for (int q = 0; q < fIds.Count; q++) if (ff.X[q] >= 0 && Zone(ff.X[q], ff.Y[q])) inZ++;
                                    double td = ti >= 0 && ff.X[ti] >= 0 ? Math.Sqrt(Math.Pow(ff.X[ti] - spotX, 2) + Math.Pow(ff.Y[ti] - 34, 2)) : -1;
                                    sb.Append($" +{tt - aw.At:0}sn {inZ} kişi/vurucu {td:0.0} m ·");
                                }
                                penSample = $"{aw.MinuteText}' ({dur:0.0} sn):" + sb.ToString().TrimEnd('·');
                            }
                        }
                        if (!penOk) penBad++;
                        if (lsSample == null && lsOff.Count > 0 && lsIt.Any(x => x.Kind == ScoreItemKind.RedCard || x.Kind == ScoreItemKind.PenaltyGoal))
                            lsSample = lsRep.Score + ": " + string.Join(", ", lsIt.Select(x => $"{(x.Team == 0 ? "E" : "D")} {w1.GetPlayer(x.PlayerId)?.Name.Split(' ').Last()} {x.Minute}'{x.Suffix}{(x.Kind == ScoreItemKind.RedCard ? " [kırmızı]" : "")}"));
                    }
                    // Menajer hafif sakatı SONRADAN oyundan alır (canlı motor, aynı seed: sakatlıktan sonraki sahiplikte değişiklik): oyuncu listeye yazılmaz
                    string lsLate = "hafif sakatı sonradan oyundan alma: aday maç YOK"; bool lsLateOk = false;
                    if (candPid >= 0)
                    {
                        var lsLive = new MatchSim(w1); lsLive.Begin(hS, aS, candSeed);
                        while (!lsLive.Report.Events.Any(e => e.Type == MatchEventType.Injury && e.PlayerId == candPid) && lsLive.Step()) { }
                        int ch0 = lsLive.CurrentChain; while (lsLive.CurrentChain == ch0 && lsLive.Step()) { }
                        var lsIn = lsLive.Live(myS).First(x => !x.OnPitch && !x.Used && !w1.GetPlayer(x.PlayerId).IsGoalkeeper);
                        bool okS = lsLive.ApplySub(myS, candPid, lsIn.PlayerId, out string errS);
                        while (lsLive.Step()) { }
                        var evS2 = lsLive.Report.Events.FirstOrDefault(e => e.Type == MatchEventType.Substitution && e.OtherId == candPid);
                        bool lsListed = lsLive.ScoreItems().Any(x => x.Kind == ScoreItemKind.InjuredOff && x.PlayerId == candPid);
                        lsLateOk = okS && evS2 != null && !lsListed;
                        lsLate = $"hafif sakatı sonradan oyundan alma: {w1.GetPlayer(candPid)?.Name.Split(' ').Last()} {candMin}' sakatlandı, {(okS ? (evS2 != null ? evS2.MinuteText + "' oyundan alındı" : "değişiklik olayı YOK") : "RED: " + errS)} → listede {(lsListed ? "VAR" : "yok")}";
                    }
                    Console.WriteLine($"LATEST SCORES olayları ({nS} maç): gol {lsGoals} (penaltıdan {lsPens}), kaçan penaltı {lsMiss}, kırmızı kart {lsReds}, sakatlık {injEv} → (inj) yazılan {injHeavy + injLightOff} (orta / ağır {injHeavy}, hafif ama yerine kimse giremeden çıkan {injLightOff}); "
                        + $"yazılmayan: hafif sakatlıkta oyuncu değişikliğiyle çıkan {injLightSub}, oynamayı sürdüren {injOn}; kural tutmayan maç {lsBad}; {lsLate} → {(lsBad == 0 && lsPens > 0 && lsReds > 0 && injHeavy > 0 && injLightSub > 0 && lsLateOk ? "TAMAM" : "HATA")}");
                    Console.WriteLine($"Penaltı kurulumu ({nS} maç): verilen penaltı {penFoul}, vuruş {penKick}, tutmayan maç {penBad}; düdükten vuruşa {(penFoul > 0 ? penDurSum / penFoul : 0):0.0} sn (en az {penDurMin:0.0}, en çok {penDurMax:0.0}); kareli {penFramed} penaltıda: vuruşta yasak bölgede (vurucu ve kaleci dışında) {penIntr} oyuncu; "
                        + $"gerilip topa gelen vurucu {penBack}/{penFramed}; vuruş anında hâlâ yürüyen oyuncu ort. {(penFramed > 0 ? (double)penMoving / penFramed : 0):0.0}; örnek {penSample} → {(penFoul > 0 && penFramed > 0 && penBad == 0 && penIntr == 0 && penBack == penFramed ? "TAMAM" : "HATA")}");
                    if (lsSample != null) Console.WriteLine("  örnek — " + lsSample);
                }
                // --- Menajer başarı sıralaması (Sim.ManagerRanking; Home › MANAGER RANKING): lig sırası puanı (canlı), menajerler arası fark, kupada ulaşılan tur ---
                // Dünyanın kopyasında denenir (sonraki denetimlere dokunmaz): dört yapay zekâ kulübü insan sayılır (beş menajer), lig maçı yoksa ilk üç hafta uydurma skorla oynanmış sayılır,
                // kupa turları elle kurulur. Beklenen değerler burada bağımsız hesaplanır.
                {
                    var cfgR = GameConfig.Current;
                    var wR = SaveGame.FromBytes(SaveGame.ToBytes(ses, 0), out _).World;
                    if (!wR.Fixture.Matches.Any(m => m.Played)) foreach (var m in wR.Fixture.Matches.Where(m => m.Round <= 3)) { m.Played = true; m.HomeGoals = (m.HomeClubId + m.Round) % 4; m.AwayGoals = (m.AwayClubId + 2 * m.Round) % 3; }
                    var tblR = wR.SuperLigClubs.ToDictionary(c => c.Id, c => new int[4]);   // P · puan · averaj · atılan
                    foreach (var m in wR.Fixture.Matches.Where(m => m.Played))
                    {
                        var h = tblR[m.HomeClubId]; var a = tblR[m.AwayClubId]; h[0]++; a[0]++; h[2] += m.HomeGoals - m.AwayGoals; a[2] += m.AwayGoals - m.HomeGoals; h[3] += m.HomeGoals; a[3] += m.AwayGoals;
                        if (m.HomeGoals > m.AwayGoals) h[1] += 3; else if (m.HomeGoals < m.AwayGoals) a[1] += 3; else { h[1]++; a[1]++; }
                    }
                    var ordR = wR.SuperLigClubs.OrderByDescending(c => tblR[c.Id][1]).ThenByDescending(c => tblR[c.Id][2]).ThenByDescending(c => tblR[c.Id][3]).ThenBy(c => c.Name).ToList();
                    int nR = ordR.Count; int seatR = 1;
                    foreach (int pos in new[] { 1, 4, 10, nR - 1 }) { var c = ordR[pos - 1]; if (c.IsHuman) c = ordR[pos]; c.IsHuman = true; c.Seat = seatR; c.ManagerName = "Manager " + seatR; seatR++; }
                    var rowsR = ManagerRanking.Compute(wR);
                    bool okR = rowsR.Count == 5 && rowsR.Select(r => r.Rank).SequenceEqual(Enumerable.Range(1, 5)) && rowsR.Zip(rowsR.Skip(1), (x, y) => x.Total >= y.Total).All(b => b);
                    foreach (var r in rowsR)
                    {
                        int pos = ordR.FindIndex(c => c.Id == r.ClubId) + 1; int pts = tblR[r.ClubId][1];
                        int lge = pos <= 6 ? new[] { 100, 60, 45, 30, 20, 10 }[pos - 1] : pos > nR - 3 ? -100 : 0;
                        int gap = rowsR.Where(o => tblR[o.ClubId][1] < pts).Sum(o => pts - tblR[o.ClubId][1]);
                        okR &= r.LeaguePos == pos && r.LeaguePts == pts && r.League == lge && r.Gap == gap && r.Europe == 0 && r.Cup == 0 && r.Total == lge + gap;
                    }
                    okR &= rowsR.OrderBy(r => r.LeaguePts).First().Gap == 0;
                    string lgeMap = string.Join("/", Enumerable.Range(1, nR).Select(p => ManagerRanking.LeaguePoints(p, nR)));
                    okR &= lgeMap == "100/60/45/30/20/10/0/0/0/0/0/0/0/0/0/0/0/-100/-100/-100";
                    // maç oynanmadan: sıra puanı yok (tablo ada göre dizilir)
                    var w0 = SaveGame.FromBytes(SaveGame.ToBytes(ses, 0), out _).World; foreach (var m in w0.Fixture.Matches) m.Played = false;
                    bool zeroOk = ManagerRanking.Compute(w0).All(r => r.League == 0 && r.Gap == 0);
                    // kupalar: tura çıkınca hemen, en ileri tur (toplanmaz)
                    var topR = rowsR[0]; var other = wR.SuperLigClubs.First(c => !c.IsHuman);
                    int CupNow() => ManagerRanking.Compute(wR).First(r => r.ClubId == topR.ClubId).Cup;
                    int EurNow(int clubId) => ManagerRanking.Compute(wR).First(r => r.ClubId == clubId).Europe;
                    var cupPts = new System.Collections.Generic.List<int>(); var cupR = wR.FaCup;
                    foreach (var stg in new[] { CupStage.FifthRound, CupStage.QuarterFinals, CupStage.SemiFinals, CupStage.Final })
                    {
                        var cupRd = new CupRound { Stage = stg, Name = DomesticCup.StageName(stg) }; cupRd.Ties.Add(new Tie { HighId = other.Id, LowId = topR.ClubId, First = new Match { Competition = CompetitionKind.FaCup, Round = (int)stg, Leg = 3, HomeClubId = topR.ClubId, AwayClubId = other.Id } });
                        cupR.Rounds.Add(cupRd); cupR.Stage = stg; if (!cupR.ClubIds.Contains(topR.ClubId)) cupR.ClubIds.Add(topR.ClubId); cupPts.Add(CupNow());
                    }
                    cupR.WinnerId = topR.ClubId; cupR.Stage = CupStage.Finished; cupPts.Add(CupNow());
                    var eurPts = new System.Collections.Generic.List<int>(); var clPts = new System.Collections.Generic.List<int>();
                    var elR = wR.EuropaLeague; var clR = wR.ChampionsLeague;
                    var elClub = rowsR.Select(r => r.ClubId).First(id => elR.Has(id));
                    var clClub = wR.Clubs.First(c => clR.Has(c.Id) && c.InSuperLig && !c.IsHuman); clClub.IsHuman = true; clClub.Seat = 5 % World.HumanSeats; clClub.ManagerName = "Manager CL";
                    foreach (var stg in new[] { EuroStage.RoundOf16, EuroStage.QuarterFinals, EuroStage.SemiFinals, EuroStage.Final })
                    {
                        var r1 = new KnockoutRound { Stage = stg, Name = EuroCompetition.StageName(stg) }; r1.Ties.Add(new Tie { HighId = elClub, LowId = other.Id }); elR.Rounds.Add(r1); eurPts.Add(EurNow(elClub));
                        var r2 = new KnockoutRound { Stage = stg, Name = EuroCompetition.StageName(stg) }; r2.Ties.Add(new Tie { HighId = clClub.Id, LowId = other.Id }); clR.Rounds.Add(r2); clPts.Add(EurNow(clClub.Id));
                    }
                    elR.WinnerId = elClub; eurPts.Add(EurNow(elClub)); clR.WinnerId = clClub.Id; clPts.Add(EurNow(clClub.Id));
                    bool cupOk = cupPts.SequenceEqual(new[] { 0, 10, 20, 30, 60 }) && eurPts.SequenceEqual(new[] { 0, 10, 30, 60, 80 }) && clPts.SequenceEqual(new[] { 0, 25, 50, 90, 125 });
                    // sezon sonu: puan kulübe işlenir (sezon başına bir kez), grafik serisi birikimlidir (süren sezon canlı), kayıtta kalır; takvimdeki SeasonEnd günü kendiliğinden yazar
                    var sesH = SaveGame.FromBytes(SaveGame.ToBytes(ses, 0), out _); var wH = sesH.World; var meH = wH.GetHumanClub(0);
                    if (!wH.Fixture.Matches.Any(m => m.Played)) foreach (var m in wH.Fixture.Matches.Where(m => m.Round <= 3)) { m.Played = true; m.HomeGoals = (m.HomeClubId + m.Round) % 4; m.AwayGoals = (m.AwayClubId + 2 * m.Round) % 3; }
                    int liveH = ManagerRanking.Compute(wH).First(r => r.ClubId == meH.Id).Total;
                    var h0 = ManagerRanking.History(wH).First(x => x.ClubId == meH.Id);
                    bool histOk = h0.Live && h0.Totals.SequenceEqual(new[] { liveH }) && h0.Seasons.SequenceEqual(new[] { liveH }) && meH.SuccessSeasons.Count == 0;
                    int wrote1 = ManagerRanking.CloseSeason(wH).Count, wrote2 = ManagerRanking.CloseSeason(wH).Count;
                    var h1 = ManagerRanking.History(wH).First(x => x.ClubId == meH.Id);
                    histOk &= wrote1 == wH.Clubs.Count(c => c.IsHuman) && wrote2 == 0 && meH.SuccessSeasons.SequenceEqual(new[] { liveH }) && !h1.Live && h1.Totals.SequenceEqual(new[] { liveH });
                    var backH = SaveGame.FromBytes(SaveGame.ToBytes(sesH, 0), out _).World.GetHumanClub(0);
                    histOk &= backH.SuccessSeasons.SequenceEqual(new[] { liveH });
                    wH.Calendar.Season = 2;   // ikinci sezon sürerken: birinci sezonun puanı + canlı puan
                    var h2 = ManagerRanking.History(wH).First(x => x.ClubId == meH.Id);
                    histOk &= h2.Live && h2.Totals.SequenceEqual(new[] { liveH, 2 * liveH }) && h2.Seasons.SequenceEqual(new[] { liveH, liveH });
                    // gün ilerleyişindeki kanca: kopyada SeasonEnd yarına çekilir, CONTINUE ile gün ilerler → puan yazılmış olmalı (CONTINUE o gün engelliyse kanca denenemez — yazılır, hata sayılmaz)
                    var sesE = SaveGame.FromBytes(SaveGame.ToBytes(ses, 0), out _); var wE = sesE.World; var meE = wE.GetHumanClub(0);
                    foreach (var ev in wE.Calendar.Events.Where(e => e.Type == CalendarEventType.SeasonEnd)) ev.Date = wE.Calendar.Today.AddDays(1);
                    var dayE = wE.Calendar.Today; var resE = sesE.Execute(new ContinueCommand { Seat = 0 }); sesE.FinishDayEndIfPending();
                    bool advE = wE.Calendar.Today > dayE; int expE = advE ? ManagerRanking.Compute(wE).First(r => r.ClubId == meE.Id).Total : 0;
                    string hookE = !advE ? $"denenemedi ({resE.Message})" : meE.SuccessSeasons.SequenceEqual(new[] { expE }) ? $"yazıldı ({expE})" : "YAZILMADI";
                    histOk &= !advE || meE.SuccessSeasons.SequenceEqual(new[] { expE });
                    Console.WriteLine($"Menajer sıralaması: lig sırası puanı {lgeMap}; maç oynanmadan 0={zeroOk}; beş menajer (lig sırası · lig puanı → sıra + fark = toplam): "
                        + string.Join(" | ", rowsR.Select(r => $"{r.Rank}. {r.Manager} {r.LeaguePos}. {r.LeaguePts}p → {r.League} + {r.Gap} = {r.Total}"))
                        + $"; FA Cup 5. tur / çeyrek / yarı / final / şampiyon {string.Join("/", cupPts)}; Europa League son 16 / çeyrek / yarı / final / şampiyon {string.Join("/", eurPts)}; Champions League {string.Join("/", clPts)}"
                        + $"; sezon sonu: canlı {liveH} → yazılan kulüp {wrote1}, ikinci çağrı {wrote2}, kayıtta [{string.Join(", ", backH.SuccessSeasons)}], ikinci sezonda sezon puanları [{string.Join(", ", h2.Seasons)}] birikimli [{string.Join(", ", h2.Totals)}], SeasonEnd günü kancası {hookE}"
                        + $" → {(okR && zeroOk && cupOk && histOk ? "TAMAM" : "HATA")}");
                }
                // --- Yapay zekâ menajer eksik kalınca (MatchSim.AiCoverHole): stoperi 30. dakikada atılan yapay zekâ takımı ilk ölü topta karar verir — değişiklik / kaydırma / dokunma (kura) ---
                // Aynı eşleşme 40 seed'le: üç karar da görülmeli; değişiklik ve kaydırmada boşalan yer dolmalı, takım 10 kişi ve yerler tekil kalmalı; aynı seed aynı kararı ve skoru vermeli (canlı maç = gün sonu).
                {
                    var mRc = w1.Fixture.Matches.First(x => !x.Played && !w1.GetClub(x.HomeClubId).IsHuman && !w1.GetClub(x.AwayClubId).IsHuman);
                    var (hRc, aRc, _) = ses.MatchInputs(mRc);
                    (string dec, string slot, bool filled, int men, bool unique, string score, string shape, string style, bool famOk) RunRc(int seedRc)
                    {
                        var e = new MatchSim(w1); e.Begin(hRc.ForEngine(), aRc.ForEngine(), seedRc);
                        while (!e.Done && e.Clock < 30 * 60) e.Step();
                        string slot = e.SlotsOf(0).FirstOrDefault(c => { var sl = Lineup.Slot(c); return sl != null && sl.Row == 4 && sl.Col >= 1 && sl.Col <= 3; });
                        if (slot == null || !e.DebugSendOffSlot(0, slot)) return ("yok", "-", false, 0, false, "", "", "-", true);
                        while (!e.Done && e.Clock < 40 * 60) e.Step();
                        var slots = e.SlotsOf(0); string shape = e.ShapeOf(0);
                        // eksik kalınca stil kurası: 40. dakikadaki stil; stil değiştiyse aşinalık kulübün o stildeki değeri (yarılanma yok)
                        var tac40 = e.TacticOf(0); bool famOk = tac40.Style == hRc.Tactic.Style ? Math.Abs(tac40.Familiarity - hRc.Tactic.Familiarity) < 0.01 : hRc.StyleFamiliarity != null && Math.Abs(tac40.Familiarity - hRc.StyleFamiliarity[(int)tac40.Style]) < 0.01;
                        while (!e.Done) e.Step();
                        var lg = e.Report.TacticLog.FirstOrDefault(l => l.Team == 0 && l.Kind == "MAN DOWN" && !l.Text.StartsWith("style for ten men"));
                        string dec = lg == null ? "karar yok" : lg.Text.Contains("substitution to restore") ? "değişiklik" : lg.Text.Contains("reshuffle") ? "kaydırma" : "dokunma";
                        return (dec, slot, slots.Contains(slot), slots.Count + 1, slots.Distinct().Count() == slots.Count, e.Report.Score, shape, Tactic.StyleLabel(tac40.Style), famOk);
                    }
                    var rcs = Enumerable.Range(0, 40).Select(k => RunRc(5000 + k)).ToList();
                    int nSub = rcs.Count(x => x.dec == "değişiklik"), nMove = rcs.Count(x => x.dec == "kaydırma"), nStay = rcs.Count(x => x.dec == "dokunma"), nNone = rcs.Count - nSub - nMove - nStay;
                    bool fillOk = rcs.Where(x => x.dec == "değişiklik" || x.dec == "kaydırma").All(x => x.filled) && rcs.Where(x => x.dec == "dokunma").All(x => !x.filled);
                    bool menOk = rcs.Where(x => x.dec != "yok").All(x => x.men <= 10 && x.unique);
                    var again = Enumerable.Range(0, 6).Select(k => RunRc(5000 + k)).ToList();
                    bool sameRc = again.Select((x, k) => x.dec == rcs[k].dec && x.score == rcs[k].score && x.shape == rcs[k].shape && x.style == rcs[k].style).All(b => b);
                    var sent = rcs.Where(x => x.dec != "yok").ToList(); int nBack = sent.Count(x => x.style == "Counter Attack" || x.style == "Park the Bus"), nGp = sent.Count(x => x.style == "Gegenpress"); bool styleOk = sent.All(x => x.famOk) && nBack * 10 >= sent.Count * 6 && nGp * 10 <= sent.Count * 2;
                    Console.WriteLine($"Yapay zekâ menajer eksik kalınca (stoper 30'da atılır, 40 maç): değişiklik {nSub} · kaydırma {nMove} · dokunma {nStay} · karar yok {nNone}; boşalan yer doldu / dokunulmayınca boş={fillOk}; 10 kişi ve yerler tekil={menOk}; "
                        + $"sonraki dizilişler {string.Join(", ", rcs.GroupBy(x => x.shape).OrderByDescending(g => g.Count()).Take(4).Select(g => $"{g.Key} ×{g.Count()}"))}; aynı seed aynı karar ve skor={sameRc}; "
                        + $"eksik kalınca stil (maç başı {Tactic.StyleLabel(hRc.Tactic.Style)}, aşinalık {hRc.Tactic.Familiarity:0}; kulübün stilleri {(hRc.StyleFamiliarity == null ? "-" : string.Join("/", hRc.StyleFamiliarity.Select(v => v.ToString("0"))))}): {string.Join(", ", sent.GroupBy(x => x.style).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} ×{g.Count()}"))}; aşinalık geçilen stilin değeri={sent.All(x => x.famOk)}"
                        + $" → {(nSub > 0 && nMove > 0 && nSub + nMove > nStay && nNone <= 2 && fillOk && menOk && sameRc && styleOk ? "TAMAM" : "HATA")}");
                }
                // --- Yapay zekâ kulüplerinin stil aşinalığı (Club.AiStyleFam): kurulum bantları, maç girdisi, kayıt, haftalık çalışma ---
                {
                    var cfgF = GameConfig.Current; double mLo = cfgF.AiStyleFamMain[0], mHi = cfgF.AiStyleFamMain[1], oLo = cfgF.AiStyleFamOther[0], oHi = cfgF.AiStyleFamOther[1];
                    // taze dünya: kendi stili (BaseStyle) ana bantta, ötekiler orta bantta; insan kulübü kurulmaz
                    var wF = WorldBuilder.Build(CsvReader.ReadFile(src), new WorldSettings { Seed = 4242 }, out _);
                    var aiF = wF.Clubs.Where(c => !c.IsHuman && c.PlayerIds.Count >= 11).ToList(); int setF = aiF.Count(c => c.AiStyleFamSet), bandBad = 0; double ownAvg = 0, othAvg = 0;
                    foreach (var c in aiF)
                    {
                        int own = (int)AiTactics.BaseStyle(wF, c);
                        for (int i = 0; i < 5; i++) { double v = c.AiStyleFam[i]; if (i == own) { ownAvg += v; if (v < mLo - 0.01 || v > mHi + 0.01) bandBad++; } else { othAvg += v / 4; if (v < oLo - 0.01 || v > oHi + 0.01) bandBad++; } }
                    }
                    ownAvg /= Math.Max(1, aiF.Count); othAvg /= Math.Max(1, aiF.Count);
                    bool humF = wF.Clubs.Where(c => c.IsHuman).All(c => !c.AiStyleFamSet);
                    // oyundaki dünya (draft sonrası): maç girdisi kulübün değerlerini taşır; sezon stili kurulumdaki "kendi" stilinden ayrılan kulüp sayısı (bilgi)
                    var aiL = w1.SuperLigClubs.Where(c => !c.IsHuman && c.AiStyleFamSet).ToList();
                    int moved = aiL.Count(c => { int own = (int)AiTactics.BaseStyle(w1, c); return c.AiStyleFam.Select((v, i) => (v, i)).OrderByDescending(x => x.v).First().i != own; });
                    var mF = w1.Fixture.Matches.First(x => !x.Played && !w1.GetClub(x.HomeClubId).IsHuman && !w1.GetClub(x.AwayClubId).IsHuman); var (hF, aF, _) = ses.MatchInputs(mF); var hcF = w1.GetClub(mF.HomeClubId);
                    bool inOk = hF.StyleFamiliarity != null && hF.StyleFamiliarity.SequenceEqual(hcF.AiStyleFam) && Math.Abs(hF.Tactic.Familiarity - hcF.AiStyleFam[(int)hF.Tactic.Style]) < 0.01;
                    // kayıt: değerler aynen gidip gelir
                    var cpF = SaveGame.FromBytes(SaveGame.ToBytes(ses, 0), out _); var wC = cpF.World;
                    bool saveOk = w1.Clubs.All(c => wC.GetClub(c.Id) != null && wC.GetClub(c.Id).AiStyleFam.SequenceEqual(c.AiStyleFam));
                    // haftalık çalışma (lig kulüpleri: Premier League + Championship): kulüp başına en çok bir stil artar (en çok kazanım kadar), kendi stili erimez, ötekiler en çok erime kadar iner ve bandın altına inmez;
                    // lig dışı kulüpler ve insan kulüpleri değişmez; ikinci kopyada aynı (deterministik)
                    var before = wC.Clubs.ToDictionary(c => c.Id, c => (double[])c.AiStyleFam.Clone());
                    AiTactics.WeeklyStyleTraining(wC);
                    var cpG = SaveGame.FromBytes(SaveGame.ToBytes(ses, 0), out _); AiTactics.WeeklyStyleTraining(cpG.World);
                    int gainers = 0, ruleBad = 0, aiN = 0; bool detF = wC.Clubs.All(c => cpG.World.GetClub(c.Id).AiStyleFam.SequenceEqual(c.AiStyleFam));
                    var leagueF = new System.Collections.Generic.HashSet<int>(wC.SuperLigClubIds); foreach (int idF in wC.ChampionshipClubIds) leagueF.Add(idF);
                    bool othersSame = wC.Clubs.Where(c => !leagueF.Contains(c.Id)).All(c => c.AiStyleFam.SequenceEqual(before[c.Id]));
                    foreach (var c in wC.Clubs.Where(c => leagueF.Contains(c.Id) && !c.IsHuman && c.AiStyleFamSet && c.PlayerIds.Count >= 11))
                    {
                        aiN++; var b = before[c.Id]; int own = (int)AiTactics.BaseStyle(wC, c), up = 0;
                        for (int i = 0; i < 5; i++)
                        {
                            double d = c.AiStyleFam[i] - b[i];
                            if (d > 1e-9) { up++; if (d > cfgF.AiStyleFamWeeklyGain + 1e-9 || c.AiStyleFam[i] > (i == own ? 100 : Math.Max(oHi, b[i])) + 1e-9) ruleBad++; }
                            else if (d < -1e-9) { if (i == own || -d > cfgF.AiStyleFamWeeklyDecay + 1e-9 || c.AiStyleFam[i] < oLo - 1e-9) ruleBad++; }
                        }
                        if (up > 1) ruleBad++; if (up == 1) gainers++;
                    }
                    bool humSame = wC.Clubs.Where(c => c.IsHuman).All(c => c.AiStyleFam.SequenceEqual(before[c.Id]));
                    // gün ilerleyişi: bir hafta içinde (pazartesi) değerler değişir
                    var cpH = SaveGame.FromBytes(SaveGame.ToBytes(ses, 0), out _); var wH = cpH.World; var beforeH = wH.Clubs.ToDictionary(c => c.Id, c => (double[])c.AiStyleFam.Clone()); int mondays = 0;
                    for (int g = 0; g < 8; g++) { Cont(cpH, wH, 0); if (wH.Calendar.Today.DayOfWeek == DayOfWeek.Monday) mondays++; }
                    int changedH = wH.Clubs.Count(c => !c.AiStyleFam.SequenceEqual(beforeH[c.Id]));
                    bool okF = setF == aiF.Count && bandBad == 0 && humF && inOk && saveOk && ruleBad == 0 && gainers * 2 >= aiN && detF && humSame && othersSame && changedH > 0 && changedH <= leagueF.Count;
                    Console.WriteLine($"Yapay zekâ stil aşinalığı: taze dünyada kurulan {setF}/{aiF.Count} kulüp, bant dışı {bandBad} (kendi stili ort. {ownAvg:0.0} — bant {mLo:0}–{mHi:0}; öteki stiller ort. {othAvg:0.0} — bant {oLo:0}–{oHi:0}); insan kulübü kurulmaz={humF}; "
                        + $"maç girdisi kulübün değerleri={inOk} ({hcF.Name}: {Tactic.StyleLabel(hF.Tactic.Style)} {hF.Tactic.Familiarity:0}; stiller {string.Join("/", hcF.AiStyleFam.Select(v => v.ToString("0")))}); ligde sezon stili en aşina stilinden ayrı kulüp {moved}/{aiL.Count}; kayıt gidip gelir={saveOk}; "
                        + $"haftalık çalışma: {aiN} lig kulübünden {gainers} bir stil geliştirdi, kural dışı {ruleBad}, iki kopyada aynı={detF}, insan kulübü değişmez={humSame}, lig dışı kulüpler değişmez={othersSame}; 8 gün ilerleyince ({mondays} pazartesi) değişen kulüp {changedH}"
                        + $" → {(okF ? "TAMAM" : "HATA")}");
                }
                // --- Moral: puanlar aralıktan, oyuncu başına kura (MoraleModel.Pick); maça etkisi oyuncu başına kura (MatchRatings.MoraleFactor) ---
                {
                    var cfgM = GameConfig.Current;
                    // (1) kura: aralığın bütün değerleri çıkar, dışına çıkmaz; aynı tuz aynı değer
                    bool pickOk = true; string pickTxt = "";
                    foreach (var (nm, rg) in new[] { ("win", cfgM.MoraleWin), ("draw", cfgM.MoraleDraw), ("loss", cfgM.MoraleLoss), ("bottom", cfgM.MoraleTableBottom), ("relax", cfgM.MoraleRelax) })
                    {
                        var cnt = new System.Collections.Generic.SortedDictionary<int, int>();
                        for (int k = 0; k < 600; k++) { int v = MoraleModel.Pick(rg, MoraleModel.Salt(7, k, 3)); cnt[v] = cnt.TryGetValue(v, out var cv) ? cv + 1 : 1; }
                        if (cnt.Keys.Min() < rg[0] || cnt.Keys.Max() > rg[1] || cnt.Count != rg[1] - rg[0] + 1 || cnt.Values.Min() < 600 / cnt.Count / 2) pickOk = false;
                        pickTxt += $"{nm} [{rg[0]}…{rg[1]}] " + string.Join("/", cnt.Select(kv => $"{kv.Key}×{kv.Value}")) + " · ";
                    }
                    bool pickSame = MoraleModel.Pick(cfgM.MoraleLoss, MoraleModel.Salt(7, 11, 3)) == MoraleModel.Pick(cfgM.MoraleLoss, MoraleModel.Salt(7, 11, 3));
                    // (2) maç sonrası: yapay zekâ kulüplerinin bir lig maçı oynanır, sonuç iki kopyaya işlenir — oyuncular farklı puan alır, hepsi sınırlar içinde, iki kopyada aynı
                    int loB = cfgM.MoraleLoss[0] + cfgM.MoraleBigLoss[0] + cfgM.MoraleTableBottom[0] + cfgM.MoraleLossStreak[0] + cfgM.MoraleRatingLow[0] - cfgM.MoraleShout[1] + cfgM.MoraleBench[0];
                    int hiB = cfgM.MoraleWin[1] + cfgM.MoraleBigWin[1] + cfgM.MoraleTableTop[1] + cfgM.MoraleRatingHigh[1] + cfgM.MoraleGoalAssist[1] + cfgM.MoraleShout[1];
                    (System.Collections.Generic.Dictionary<int, int> d, string txt, int distinctMin, bool inB, MatchReport r, Match m) RunM()
                    {
                        var cp = SaveGame.FromBytes(SaveGame.ToBytes(ses, 0), out _); var w = cp.World;
                        var m = w.Fixture.Matches.First(x => !x.Played && !w.GetClub(x.HomeClubId).IsHuman && !w.GetClub(x.AwayClubId).IsHuman);
                        var (h, a, sd) = cp.MatchInputs(m); var r = new MatchSim(w).Play(h, a, sd, Array.Empty<MatchCommandRecord>());
                        var before = w.Players.ToDictionary(x => x.Id, x => x.MoralePts);
                        m.Played = true; m.HomeGoals = r.HomeGoals; m.AwayGoals = r.AwayGoals; MoraleModel.AfterMatch(w, m, r);
                        var d = new System.Collections.Generic.Dictionary<int, int>(); string txt = ""; int distinctMin = 99; bool inB = true;
                        foreach (int cid in new[] { m.HomeClubId, m.AwayClubId })
                        {
                            var c = w.GetClub(cid); var ds = w.PlayersOf(c).Where(x => before[x.Id] > 12 && before[x.Id] < 88).Select(x => { int dv = x.MoralePts - before[x.Id]; d[x.Id] = dv; return dv; }).ToList();
                            if (ds.Count == 0) continue;
                            distinctMin = Math.Min(distinctMin, ds.Distinct().Count()); if (ds.Min() < loB || ds.Max() > hiB) inB = false;
                            txt += $"{c.Name} ({(cid == m.HomeClubId ? r.HomeGoals : r.AwayGoals)} gol): {ds.Min():+0;-0;0}…{ds.Max():+0;-0;0}, ort. {ds.Average():+0.0;-0.0}, {ds.Distinct().Count()} ayrı değer · ";
                        }
                        return (d, txt, distinctMin, inB, r, m);
                    }
                    var m1 = RunM(); var m2 = RunM();
                    bool sameM = m1.d.Count == m2.d.Count && m1.d.All(kv => m2.d.TryGetValue(kv.Key, out var v2) && v2 == kv.Value);
                    // (3) gevşeme: merkeze doğru, merkezi aşmaz, adımlar aralıkta
                    bool relaxOk = true; int relaxSteps = 0, relaxMoved = 0;
                    foreach (int start in new[] { 20, 50, 61, 63, 80, 95 })
                    {
                        var q = new Player { Id = 4242 + start }; MoraleModel.Set(q, start);
                        for (int day = 0; day < 60; day++)
                        {
                            int b0 = q.MoralePts; MoraleModel.Daily(q, day, 7); int st = Math.Abs(q.MoralePts - b0);
                            if (day % cfgM.MoraleRelaxDays != 0 && st != 0) relaxOk = false;
                            if (st > cfgM.MoraleRelax[1] || Math.Sign(b0 - MoraleModel.Center) * Math.Sign(q.MoralePts - MoraleModel.Center) < 0 || Math.Abs(q.MoralePts - MoraleModel.Center) > Math.Abs(b0 - MoraleModel.Center)) relaxOk = false;
                            if (day % cfgM.MoraleRelaxDays == 0 && b0 != MoraleModel.Center) { relaxSteps++; if (st > 0) relaxMoved++; }
                        }
                    }
                    // (4) maça etki: kademe başına çarpan aralıkta, ortalaması aralığın ortasında; komşu kademelerle sıralı
                    bool facOk = true; string facTxt = "";
                    foreach (Morale mo in Enum.GetValues(typeof(Morale)))
                    {
                        var fs = Enumerable.Range(0, 400).Select(k => MatchRatings.MoraleFactor(mo, MoraleModel.Unit(MoraleModel.Salt(99, k, (int)mo)))).ToList();
                        double fmin = cfgM.MoraleFactorMin[(int)mo], fmax = cfgM.MoraleFactorMax[(int)mo];
                        if (fs.Min() < fmin - 1e-9 || fs.Max() > fmax + 1e-9 || Math.Abs(fs.Average() - (fmin + fmax) / 2) > 0.002 || fs.Max() - fs.Min() < (fmax - fmin) * 0.8) facOk = false;
                        facTxt += $"{mo} {fs.Min():0.000}–{fs.Max():0.000} (ort. {fs.Average():0.000}) · ";
                    }
                    bool okM = pickOk && pickSame && m1.distinctMin >= 3 && m1.inB && sameM && relaxOk && relaxMoved > 0 && relaxMoved < relaxSteps && facOk;
                    Console.WriteLine($"Moral — aralıktan kura: {pickTxt}aynı tuz aynı değer={pickSame}; maç sonrası ({m1.r.Score}): {m1.txt}sınır [{loB}…{hiB}] içinde={m1.inB}, iki kopyada aynı={sameM}; "
                        + $"gevşeme: merkeze doğru ve aşmadan={relaxOk}, {relaxSteps} adımın {relaxMoved}'i oynadı (0…{cfgM.MoraleRelax[1]} kura); maça etki çarpanı: {facTxt}"
                        + $"→ {(okM ? "TAMAM" : "HATA")}");
                }
                {   // UZATMA TABELASI (MatchReport.AddedFirst / AddedSecond): 45' / 90' öncesinde MatchAddedBoardLead dakika kala yazılır, en az uzatmadır (gerçek uzatma tabeladan kısa değil), tabela zar çekmez (aynı seed aynı maç)
                    var mB = w1.Fixture.Matches.First(x => !x.Played && !w1.GetClub(x.HomeClubId).IsHuman && !w1.GetClub(x.AwayClubId).IsHuman); var (hB, aB, sdB) = ses.MatchInputs(mB);
                    double leadB = 60 * GameConfig.Current.MatchAddedBoardLead; int nB = 30, badB = 0; var a1 = new System.Collections.Generic.List<int>(); var a2 = new System.Collections.Generic.List<int>(); var real1 = new System.Collections.Generic.List<double>(); var real2 = new System.Collections.Generic.List<double>();
                    for (int k = 0; k < nB; k++)
                    {
                        var e = new MatchSim(w1); e.Begin(hB.ForEngine(), aB.ForEngine(), sdB + k * 7919); int before1 = -1, before2 = -1; bool at1 = false, at2 = false;
                        while (!e.Done)
                        {
                            double t0 = e.Time; e.Step(); var r = e.Report;
                            if (t0 < 45 * 60 - leadB - 1 && r.AddedFirst != 0) before1 = r.AddedFirst;   // erken yazıldı
                            if (!at1 && r.AddedFirst > 0) { at1 = true; if (Math.Abs(e.Time - (45 * 60 - leadB)) > 1) badB++; }
                            if (!at2 && r.AddedSecond > 0) { at2 = true; if (Math.Abs(e.Time - (r.FirstHalfSeconds + 45 * 60 - leadB)) > 1) badB++; }
                        }
                        var rp = e.Report; double s1 = (rp.FirstHalfSeconds - 2700) / 60.0, s2 = (rp.TotalSeconds - rp.FirstHalfSeconds - 2700) / 60.0;
                        if (before1 >= 0 || rp.AddedFirst < 1 || rp.AddedSecond < 1 || rp.AddedFirst > s1 + 1e-9 || rp.AddedSecond > s2 + 1e-9) badB++;
                        a1.Add(rp.AddedFirst); a2.Add(rp.AddedSecond); real1.Add(s1); real2.Add(s2);
                    }
                    var rA = new MatchSim(w1).Play(hB, aB, sdB, Array.Empty<MatchCommandRecord>()); var rB = new MatchSim(w1).Play(hB, aB, sdB, Array.Empty<MatchCommandRecord>());
                    bool sameB = rA.Score == rB.Score && rA.Events.Count == rB.Events.Count && rA.AddedFirst == rB.AddedFirst && rA.AddedSecond == rB.AddedSecond;
                    Console.WriteLine($"Uzatma tabelası ({nB} maç, {GameConfig.Current.MatchAddedBoardLead:0} dk kala): ilk yarı tabela {string.Join("/", a1.GroupBy(x => x).OrderBy(g => g.Key).Select(g => $"+{g.Key}×{g.Count()}"))} (gerçek uzatma ort. {real1.Average():0.0} dk), "
                        + $"ikinci yarı {string.Join("/", a2.GroupBy(x => x).OrderBy(g => g.Key).Select(g => $"+{g.Key}×{g.Count()}"))} (gerçek ort. {real2.Average():0.0} dk); erken / geç yazılan ya da gerçekten uzun tabela {badB}; aynı seed aynı maç={sameB} → {(badB == 0 && sameB ? "TAMAM" : "HATA")}");
                }
                {   // TAKTİK AŞİNALIĞI (kulüp başına üç alan — diziliş / stil / mentalite; yuva 1-2-3'ün aşinalıkla ilgisi yok):
                    // yeni oyunda bütün değerler 40–45 (taban = başlangıç; yapay zekâ kulüplerinde tablo yok); birleşik puan %40 / %40 / %20 (hazır diziliş dışı şekil 40 sayılır);
                    // ANTRENMAN: Tactical seansının tek çalışması ayarlanır, günü gelene kadar değiştirilebilir (o andaki ayar işlenir); ayarı eksik seans gün kilidi; kazanç seans başına FamSessionGain (üç alana ayrı ayrı);
                    // DÜŞME: çalışılmayan ve oynanmayan her seçenek günde FamDecayPerDay (tabanın altına inmez); MAÇ: alan başına FamMatchGain, oynanan sürelerle paylaşılır (hazır diziliş dışı süre dizilişte boş);
                    // motor: eksik adamla aynı şekil o diziliş, elle kaydırma hazır diziliş dışı (aşinalık anında birleşik puanla yenilenir); kayıt gidip gelir
                    var cfgF = GameConfig.Current; double loF = cfgF.FamStart[0], hiF = cfgF.FamStart[1], wsum = cfgF.FamWeights.Sum(); int nVal = TacticFamiliarity.Areas.Sum(a => TacticFamiliarity.Count(a));
                    var wN = WorldBuilder.Build(CsvReader.ReadFile(src), new WorldSettings { Seed = 11, HumanCount = 2 }, out _); var hN = wN.Clubs.Where(c => c.IsHuman).ToList();
                    bool freshOk = hN.Count == 2 && hN.All(c => c.Familiarity.IsSet && TacticFamiliarity.Areas.All(a => c.Familiarity.Values(a).Select((v, i) => v >= loF && v <= hiF && v == c.Familiarity.Floors(a)[i]).All(x => x)))
                        && !hN[0].Familiarity.Form.SequenceEqual(hN[1].Familiarity.Form) && wN.Clubs.Where(c => !c.IsHuman).All(c => !c.Familiarity.IsSet);
                    var cpF = SaveGame.FromBytes(SaveGame.ToBytes(ses, 0), out _); var wF = cpF.World; var hcF = wF.GetHumanClub(0); var fam = hcF.Familiarity; var famO = w1.GetHumanClub(0).Familiarity;
                    bool saveOk = TacticFamiliarity.Areas.All(a => fam.Values(a).SequenceEqual(famO.Values(a)) && fam.Floors(a).SequenceEqual(famO.Floors(a))) && cpF.StateHash() == ses.StateHash()
                        && hcF.Training.PlanCount == w1.GetHumanClub(0).Training.PlanCount && hcF.Training.PlanCount > 0;
                    double comb = fam.Combined(2, TacticStyle.WingPlay, Mentality.Attacking), combExp = (cfgF.FamWeights[0] * fam.Form[2] + cfgF.FamWeights[1] * fam.Style[(int)TacticStyle.WingPlay] + cfgF.FamWeights[2] * fam.Ment[(int)Mentality.Attacking]) / wsum;
                    double unk = fam.Combined(-1, TacticStyle.WingPlay, Mentality.Attacking), unkExp = (cfgF.FamWeights[0] * cfgF.FamUnknownFormation + cfgF.FamWeights[1] * fam.Style[(int)TacticStyle.WingPlay] + cfgF.FamWeights[2] * fam.Ment[(int)Mentality.Attacking]) / wsum;
                    bool combOk = Math.Abs(comb - combExp) < 1e-9 && Math.Abs(unk - unkExp) < 1e-9 && Math.Abs(fam.Of(hcF.Tactic) - fam.Combined(fam.IndexOf(hcF.Tactic.Lineup), hcF.Tactic.Style, hcF.Tactic.Mentality)) < 1e-9;
                    // antrenman: maçsız iki gün — bugün Tactical / Tactical, yarın Rest / Rest
                    for (int g = 0; g < 40 && (cpF.IsMatchDay(hcF.Id, wF.Calendar.DayIndex) || cpF.IsMatchDay(hcF.Id, wF.Calendar.DayIndex + 1)); g++) Cont(cpF, wF, 0);
                    int dF = wF.Calendar.DayIndex;
                    SetTacticsIfAsked(cpF, wF, 0); FillTrainingWeek(cpF, wF, 0); SellSeasonTicketsIfAsked(cpF, 0); AnswerSaleOffers(cpF, 0, true); RegisterIfAsked(cpF, 0);
                    cpF.Execute(new TrainingCommand { Seat = 0, Days = new[] { dF, dF + 1 }, Am = new[] { TrainingSession.Tactical, TrainingSession.Rest }, Pm = new[] { TrainingSession.Tactical, TrainingSession.Rest } });
                    for (int h = 0; h < 2; h++) for (int k = 0; k < TrainingSchedule.WorksPerSession; k++) cpF.Execute(new TrainingPlanCommand { Seat = 0, Day = dF, Half = h, Work = k });   // ayarı sil (üçü de −1)
                    string p0 = cpF.TacticalPlanProblem(0); var c0 = cpF.Execute(new ContinueCommand { Seat = 0 });
                    int fA = 1, fB = 5; var sA = TacticStyle.WingPlay; var sB = TacticStyle.CounterAttack; var mA = Mentality.Attacking; var mB = Mentality.Defensive;
                    CommandResult Plan(int half, int work, int f, TacticStyle st, Mentality mn) => cpF.Execute(new TrainingPlanCommand { Seat = 0, Day = dF, Half = half, Work = work, Form = f, Style = (int)st, Ment = (int)mn });
                    bool cmdOk = Plan(0, 0, fA, sA, mA).Ok; string p1 = cpF.TacticalPlanProblem(0);                                              // sabah tam, öğleden sonra boş
                    cmdOk &= cpF.Execute(new TrainingPlanCommand { Seat = 0, Day = dF, Half = 1, Work = 0, Form = fB, Style = (int)sB }).Ok; string p2 = cpF.TacticalPlanProblem(0);   // öğleden sonranın mentalitesi eksik
                    cmdOk &= Plan(1, 0, fA, sB, mB).Ok; string p3 = cpF.TacticalPlanProblem(0);                                                // fikir değişti: günü gelmeden değiştirilir, o andaki ayar işlenir
                    var pk = (TrainingPlanCommand)SuperLig.Core.Net.CommandCodec.Decode(SuperLig.Core.Net.CommandCodec.Encode(new TrainingPlanCommand { Seat = 0, Day = 123, Half = 1, Work = 0, Form = 7, Style = -1, Ment = 4, Src = 2 }));
                    var pkP = (TrainingPlanCommand)SuperLig.Core.Net.CommandCodec.Decode(SuperLig.Core.Net.CommandCodec.Encode(new TrainingPlanCommand { Seat = 0, Day = 5, Src = TacticalWork.SrcPrev }));
                    bool lockOk = p0 != null && p0.Contains("morning") && !c0.Ok && c0.Message == p0 && p1 != null && p1.Contains("afternoon") && p2 != null && p3 == null && cmdOk
                        && !Plan(0, 0, 99, sA, mA).Ok && !cpF.Execute(new TrainingPlanCommand { Seat = 0, Day = dF + 1, Half = 0, Work = 0, Form = 0, Style = 0, Ment = 0 }).Ok   // geçersiz diziliş; Rest seansına çalışma yazılmaz
                        && !Plan(0, 1, fA, sA, mA).Ok && !cpF.Execute(new TrainingPlanCommand { Seat = 0, Day = dF, Half = 0, Work = 0, Form = fA, Style = (int)sA, Ment = (int)mA, Src = 9 }).Ok   // ikinci çalışma yok; geçersiz kaynak
                        && pk.Day == 123 && pk.Half == 1 && pk.Work == 0 && pk.Form == 7 && pk.Style == -1 && pk.Ment == 4 && pk.Src == 2 && pkP.Src == TacticalWork.SrcPrev;
                    double coachT = StaffEffects.TacticalFactor(wF, hcF), gW = cfgF.FamSessionGain / TrainingSchedule.WorksPerSession * coachT, dec = cfgF.FamDecayPerDay;
                    double Diff(TacticFamiliarity a, TacticFamiliarity b) => TacticFamiliarity.Areas.Max(ar => a.Values(ar).Select((v, i) => Math.Abs(v - b.Values(ar)[i])).Max());
                    TacticFamiliarity Decayed(TacticFamiliarity from, System.Collections.Generic.HashSet<(FamArea, int)> used) { var e = from.Clone(); foreach (var ar in TacticFamiliarity.Areas) for (int i = 0; i < e.Values(ar).Length; i++) if (!used.Contains((ar, i))) e.Values(ar)[i] = Math.Max(e.Floors(ar)[i], Math.Min(e.Values(ar)[i], Math.Max(e.Floors(ar)[i], e.Values(ar)[i] - dec))); return e; }
                    // » (haftayı tekrarla): bu haftanın Tactical ayarları sonraki haftaların aynı gün / aynı yarıdaki Tactical seanslarına kopyalanır (öğleden sonrası Rest olan güne yalnız sabah); 7 günlük projeksiyon = gerçek gidiş
                    int wkF = 1; while (wkF < 5 && cpF.IsMatchDay(hcF.Id, dF + 7 * wkF)) wkF++; int dR = dF + 7 * wkF, monF = dF - (((int)wF.Calendar.Today.DayOfWeek + 6) % 7);
                    cpF.Execute(new TrainingCommand { Seat = 0, Days = new[] { dR }, Am = new[] { TrainingSession.Tactical }, Pm = new[] { TrainingSession.Rest } });
                    bool repBefore = hcF.Training.Plan(dR, 0) == null; var rRep = cpF.Execute(new TrainingPlanRepeatCommand { Seat = 0, WeekStart = monF });
                    var pkR = (TrainingPlanRepeatCommand)SuperLig.Core.Net.CommandCodec.Decode(SuperLig.Core.Net.CommandCodec.Encode(new TrainingPlanRepeatCommand { Seat = 0, WeekStart = -3 }));
                    var wS = hcF.Training.Plan(dF, 0); var wT = hcF.Training.Plan(dR, 0);
                    bool repOk = repBefore && rRep.Ok && pkR.WeekStart == -3 && wT != null && hcF.Training.PlanComplete(dR, 0) && Enumerable.Range(0, wS.Length).All(k => wS[k].Form == wT[k].Form && wS[k].Style == wT[k].Style && wS[k].Ment == wT[k].Ment) && hcF.Training.Plan(dR, 1) == null;
                    var proj1 = cpF.ProjectFamiliarity(hcF, 1); var proj2 = cpF.ProjectFamiliarity(hcF, 2);
                    var fb1 = fam.Clone(); Cont(cpF, wF, 0);   // Tactical × 2 günü biter
                    bool projOk = TacticFamiliarity.Areas.All(ar => fam.Values(ar).Select((v, i) => Math.Abs(v - proj1.Values(ar)[i]) < 1e-9).All(x => x));
                    var use1 = new System.Collections.Generic.HashSet<(FamArea, int)> { (FamArea.Formation, fA), (FamArea.Style, (int)sA), (FamArea.Style, (int)sB), (FamArea.Mentality, (int)mA), (FamArea.Mentality, (int)mB) };
                    var e1 = Decayed(fb1, use1); e1.Form[fA] += 2 * gW; e1.Style[(int)sA] += gW; e1.Style[(int)sB] += gW; e1.Ment[(int)mA] += gW; e1.Ment[(int)mB] += gW;
                    bool trainOk = Diff(fam, e1) < 1e-9; double gainA = fam.Form[fA] - fb1.Form[fA], gainSum = TacticFamiliarity.Areas.Sum(ar => fam.Values(ar).Select((v, i) => Math.Max(0, v - fb1.Values(ar)[i])).Sum());
                    var fb2 = fam.Clone(); Cont(cpF, wF, 0);   // Rest × 2 günü biter: tabanının üstündeki her değer düşer
                    projOk &= TacticFamiliarity.Areas.All(ar => fam.Values(ar).Select((v, i) => Math.Abs(v - proj2.Values(ar)[i]) < 1e-9).All(x => x));
                    var e2 = Decayed(fb2, new System.Collections.Generic.HashSet<(FamArea, int)>()); int above = TacticFamiliarity.Areas.Sum(ar => fb2.Values(ar).Where((v, i) => v > fb2.Floors(ar)[i] + 1e-9).Count());
                    bool decayOk = Diff(fam, e2) < 1e-9 && above >= 6 && Math.Abs((fb2.Form[fA] - fam.Form[fA]) - dec) < 1e-9 && TacticFamiliarity.Areas.All(ar => fam.Values(ar).Select((v, i) => v >= fam.Floors(ar)[i] - 1e-12).All(x => x));
                    // maç: sıradaki maçın günü biter — oynanan seçenekler süreleriyle kazanır, ötekiler düşer
                    var mF = wF.MatchesOf(hcF.Id).Where(x => !x.Played).OrderBy(x => x.Date).First(); int sideF = mF.HomeClubId == hcF.Id ? 0 : 1;
                    for (int g = 0; g < 60 && wF.Calendar.Today.Date < mF.Date.Date; g++) Cont(cpF, wF, 0);
                    var fb3 = fam.Clone(); Cont(cpF, wF, 0); var repF = cpF.LastReport(mF.Key); var uF = repF?.Usage[sideF];
                    bool matchOk = false; double fGain = 0, sGain = 0, mGain = 0;
                    if (uF != null && uF.TotalSec > 0)
                    {
                        var use3 = new System.Collections.Generic.HashSet<(FamArea, int)>(); var e3 = fb3.Clone();
                        for (int i = 0; i < uF.FormSec.Length; i++) if (uF.FormSec[i] > 0) { use3.Add((FamArea.Formation, i)); e3.Form[i] += cfgF.FamMatchGain * uF.FormSec[i] / uF.TotalSec; }
                        for (int i = 0; i < 5; i++) { if (uF.StyleSec[i] > 0) { use3.Add((FamArea.Style, i)); e3.Style[i] += cfgF.FamMatchGain * uF.StyleSec[i] / uF.TotalSec; } if (uF.MentSec[i] > 0) { use3.Add((FamArea.Mentality, i)); e3.Ment[i] += cfgF.FamMatchGain * uF.MentSec[i] / uF.TotalSec; } }
                        e3 = Decayed(e3, use3);
                        fGain = fam.Form.Select((v, i) => Math.Max(0, v - fb3.Form[i])).Sum(); sGain = fam.Style.Select((v, i) => Math.Max(0, v - fb3.Style[i])).Sum(); mGain = fam.Ment.Select((v, i) => Math.Max(0, v - fb3.Ment[i])).Sum();
                        matchOk = mF.Played && Diff(fam, e3) < 1e-9 && Math.Abs(sGain - cfgF.FamMatchGain) < 1e-9 && Math.Abs(mGain - cfgF.FamMatchGain) < 1e-9 && Math.Abs(fGain - cfgF.FamMatchGain * (1 - uF.OtherFormSec / uF.TotalSec)) < 1e-9;
                    }
                    // paylaşım kuralı (birim): 20 dk hazır diziliş + 70 dk başka şekil → diziliş kazancı gain × 20 / 90; stil iki parçaya süreyle
                    var fz = fam.Clone(); var uz = new TacticUsage { TotalSec = 5400, OtherFormSec = 4200 }; uz.FormSec[0] = 1200; uz.StyleSec[1] = 3420; uz.StyleSec[3] = 1980; uz.MentSec[2] = 5400; var z0 = fz.Clone(); fz.AddMatch(uz, 0.5);
                    bool shareOk = Math.Abs(fz.Form[0] - z0.Form[0] - 0.5 * 20 / 90) < 1e-9 && Math.Abs(fz.Form.Sum() - z0.Form.Sum() - 0.5 * 20 / 90) < 1e-9 && Math.Abs(fz.Style[1] - z0.Style[1] - 0.5 * 57 / 90) < 1e-9 && Math.Abs(fz.Style[3] - z0.Style[3] - 0.5 * 33 / 90) < 1e-9 && Math.Abs(fz.Ment[2] - z0.Ment[2] - 0.5) < 1e-9;
                    // motor: elle kaydırma hazır diziliş dışı (aşinalık anında birleşik puanla düşer), geri dönünce eski değer; kırmızı kartla eksilen takım dizilişinde kalır (birim: maske)
                    var mE = wF.MatchesOf(hcF.Id).Where(x => !x.Played).OrderBy(x => x.Date).First(); for (int g = 0; g < 60 && wF.Calendar.Today.Date < mE.Date.Date; g++) Cont(cpF, wF, 0);
                    SetTacticsIfAsked(cpF, wF, 0); if (cpF.LineupProblem(0) != null) cpF.Execute(new LineupCommand { Seat = 0, Op = LineupOp.AutoPick });
                    var (hE, aE, sdE) = cpF.MatchInputs(mE); int tmE = mE.HomeClubId == hcF.Id ? 0 : 1; var inE = tmE == 0 ? hE : aE;
                    var eE = new MatchSim(wF); eE.Begin(hE, aE, sdE); int fE0 = eE.FormationOf(tmE); double famE0 = eE.TacticOf(tmE).Familiarity; var tE = eE.TacticOf(tmE);
                    for (int g = 0; g < 200; g++) eE.Step();
                    var used = new System.Collections.Generic.HashSet<string>(eE.Live(tmE).Where(lp => lp.OnPitch).Select(lp => lp.Slot)); var mover = eE.Live(tmE).First(lp => lp.OnPitch && !lp.Gk); string home = mover.Slot;
                    string odd = Lineup.Pitch.Select(ps => ps.Code).First(cd => cd != "GK" && !used.Contains(cd) && !Lineup.Formations.Any(f => new System.Collections.Generic.HashSet<string>(f.slots).SetEquals(used.Where(u => u != home).Append(cd))));
                    bool mv1 = eE.ApplyMove(tmE, mover.PlayerId, odd); eE.Step(); int fE1 = eE.FormationOf(tmE); double famE1 = eE.TacticOf(tmE).Familiarity, famE1Exp = inE.Fam.Combined(-1, eE.TacticOf(tmE).Style, eE.TacticOf(tmE).Mentality);
                    bool mv2 = eE.ApplyMove(tmE, mover.PlayerId, home); eE.Step(); int fE2 = eE.FormationOf(tmE); double famE2 = eE.TacticOf(tmE).Familiarity;
                    while (!eE.Done) eE.Step(); var uE = eE.Report.Usage[tmE];
                    bool engOk = fE0 >= 0 && mv1 && fE1 == -1 && Math.Abs(famE1 - famE1Exp) < 1e-9 && mv2 && fE2 == fE0 && Math.Abs(famE2 - famE0) < 1e-9 && uE.OtherFormSec > 0 && uE.OtherFormSec < 5 && Math.Abs(uE.FormSec.Sum() + uE.OtherFormSec - uE.TotalSec) < 0.01
                        && inE.Fam != null && (tmE == 0 ? aE : hE).Fam == null;
                    // ÖZEL DİZİLİŞ KAYDI (Tactics › REGISTER): bir oyuncu boş yere taşınınca şekil kayıtsızdır (dizin −1, diziliş payı 40); kayıtla kulübün dizilişlerine eklenir (hazır dizilişlerden sonraki dizin,
                    // değeri 40–45 = tabanı); boş / uzun / hazır diziliş adı ve aynı şekil reddedilir; Tactical çalışmasında seçilir; adıyla yeniden kurulur, AUTO PICK şekli korur; kayıt gidip gelir;
                    // maçta oynanan süre o dizilişe yazılır ve süreyle kazanır
                    int nPre = Lineup.Formations.Length; var luC = hcF.Lineup; var occC = new System.Collections.Generic.HashSet<string>(luC.OccupiedCodes);
                    int moverC = luC.Slots.First(kv => Lineup.IsPitchCode(kv.Value) && kv.Value != "GK").Key; string homeC = luC.SlotOf(moverC);
                    string oddC = Lineup.Pitch.Select(ps => ps.Code).First(cd => cd != "GK" && !occC.Contains(cd) && !Lineup.Formations.Any(f => new System.Collections.Generic.HashSet<string>(f.slots).SetEquals(occC.Where(u => u != homeC).Append(cd))));
                    string preName = fam.FormationLabel(luC); double ofPre = fam.Of(hcF.Tactic);
                    var mvC = cpF.Execute(new LineupCommand { Seat = 0, Op = LineupOp.MoveTo, PlayerId = moverC, Slot = oddC });
                    bool unregOk = mvC.Ok && fam.IndexOf(hcF.Lineup) == -1 && Math.Abs(fam.Of(hcF.Tactic) - fam.Combined(-1, hcF.Tactic.Style, hcF.Tactic.Mentality)) < 1e-9;
                    string rowName = hcF.Lineup.FormationName; double ofUnreg = fam.Of(hcF.Tactic);
                    var rEmpty = cpF.Execute(new RegisterFormationCommand { Seat = 0, Name = "  " }); var rPreset = cpF.Execute(new RegisterFormationCommand { Seat = 0, Name = "4-4-2" });
                    var rLong = cpF.Execute(new RegisterFormationCommand { Seat = 0, Name = new string('x', cfgF.FamCustomNameMax + 1) });
                    var pkC = (RegisterFormationCommand)SuperLig.Core.Net.CommandCodec.Decode(SuperLig.Core.Net.CommandCodec.Encode(new RegisterFormationCommand { Seat = 0, Name = "Çift Kanat" }));
                    var rReg = cpF.Execute(new RegisterFormationCommand { Seat = 0, Name = " My Shape " }); int ciC = fam.IndexOf(hcF.Lineup);
                    var rAgain = cpF.Execute(new RegisterFormationCommand { Seat = 0, Name = "Other" });
                    bool regOk = !rEmpty.Ok && !rPreset.Ok && !rLong.Ok && pkC.Name == "Çift Kanat" && rReg.Ok && !rAgain.Ok && ciC == nPre && fam.FormCount == nPre + 1 && fam.Customs.Count == 1 && fam.Customs[0].Name == "My Shape"
                        && fam.Customs[0].Slots.Length == 11 && fam.Customs[0].Mask == hcF.Lineup.PitchMask && fam.Form[ciC] >= loF && fam.Form[ciC] <= hiF && fam.FormFloor[ciC] == fam.Form[ciC]
                        && fam.FormationLabel(hcF.Lineup) == "My Shape" && fam.OptionName(FamArea.Formation, ciC) == "My Shape" && Math.Abs(fam.Of(hcF.Tactic) - fam.Combined(ciC, hcF.Tactic.Style, hcF.Tactic.Mentality)) < 1e-9
                        && !wF.Clubs.Any(c => c != hcF && c.Familiarity.Customs.Count > 0);
                    // adıyla yeniden kurma ve AUTO PICK
                    bool backOk = cpF.Execute(new LineupCommand { Seat = 0, Op = LineupOp.SetFormation, Formation = "4-4-2" }).Ok && fam.IndexOf(hcF.Lineup) == TacticFamiliarity.FormationIndex("4-4-2")
                        && cpF.Execute(new LineupCommand { Seat = 0, Op = LineupOp.SetFormation, Formation = "My Shape" }).Ok && fam.IndexOf(hcF.Lineup) == ciC
                        && cpF.Execute(new LineupCommand { Seat = 0, Op = LineupOp.AutoPick }).Ok && fam.IndexOf(hcF.Lineup) == ciC && hcF.Lineup.StarterCount == 11
                        && !cpF.Execute(new LineupCommand { Seat = 0, Op = LineupOp.SetFormation, Formation = "No Such" }).Ok;
                    // Tactical çalışmasında seçilir (maçsız ilk gün); listede olmayan dizin reddedilir
                    int dC = wF.Calendar.DayIndex + 1; while (cpF.IsMatchDay(hcF.Id, dC)) dC++;
                    cpF.Execute(new TrainingCommand { Seat = 0, Days = new[] { dC }, Am = new[] { TrainingSession.Tactical }, Pm = new[] { TrainingSession.Rest } });
                    bool planC = cpF.Execute(new TrainingPlanCommand { Seat = 0, Day = dC, Half = 0, Work = 0, Form = ciC + 1, Style = 0, Ment = 2 }).Ok == false
                        && cpF.Execute(new TrainingPlanCommand { Seat = 0, Day = dC, Half = 0, Work = 0, Form = ciC, Style = 0, Ment = 2, Src = 1 }).Ok && hcF.Training.Work(dC, 0, 0).Form == ciC;
                    // kayıt gidip gelir
                    var cpC = SaveGame.FromBytes(SaveGame.ToBytes(cpF, 0), out _); var famB = cpC.World.GetHumanClub(0).Familiarity;
                    bool saveC = famB.Customs.Count == 1 && famB.Customs[0].Name == "My Shape" && famB.Customs[0].Slots.SequenceEqual(fam.Customs[0].Slots) && famB.Customs[0].Mask == fam.Customs[0].Mask && famB.Form.SequenceEqual(fam.Form)
                        && famB.FormFloor.SequenceEqual(fam.FormFloor) && cpC.StateHash() == cpF.StateHash() && cpC.World.GetHumanClub(0).Training.Work(dC, 0, 0).Form == ciC && cpC.World.GetHumanClub(0).Training.Work(dC, 0, 0).Src == 1 && famB.IndexOf(cpC.World.GetHumanClub(0).Lineup) == ciC;
                    // maç: kayıtlı şekille oynanır — süre o dizilişe yazılır, kazanç süreyle
                    var fbC = fam.Clone(); string regLabel = fam.FormationLabel(hcF.Lineup); Cont(cpF, wF, 0); var repC = cpF.LastReport(mE.Key); var uC = repC?.Usage[tmE];
                    bool matchC = uC != null && uC.FormSec.Length == nPre + 1 && uC.FormSec[ciC] > 0.9 * uC.TotalSec && Math.Abs(fam.Form[ciC] - fbC.Form[ciC] - cfgF.FamMatchGain * uC.FormSec[ciC] / uC.TotalSec) < 1e-9
                        && Math.Abs(uC.FormSec.Sum() + uC.OtherFormSec - uC.TotalSec) < 0.01;
                    Console.WriteLine($"Özel diziliş kaydı: {preName} ({ofPre:0.0}) → {homeC}→{oddC}: \"{rowName}\" kayıtsız, dizin −1, aşinalık {ofUnreg:0.0}={unregOk}; ret: \"{rEmpty.Message}\" · \"{rPreset.Message}\" · \"{rLong.Message}\" · aynı şekil \"{rAgain.Message}\"; "
                        + $"kayıt: {rReg.Message} dizin {ciC} (hazır {nPre} + 1), değer {fam.FormFloor[ciC]:0.0} = taban, ad \"{regLabel}\"={regOk}; 4-4-2 → adıyla geri → AUTO PICK şekli korudu={backOk}; Tactical çalışmasında seçildi={planC}; kayıt gidip geldi={saveC}; "
                        + $"maç ({repC?.HomeName} {repC?.HomeGoals}-{repC?.AwayGoals} {repC?.AwayName}): {(uC == null ? 0 : uC.FormSec[ciC] / 60):0.0} / {(uC == null ? 0 : uC.TotalSec / 60):0.0} dk kayıtlı şekilde, kazanç +{fam.Form[ciC] - fbC.Form[ciC]:0.000}={matchC} → {(unregOk && regOk && backOk && planC && saveC && matchC ? "TAMAM" : "HATA")}");
                    Console.WriteLine($"Taktik aşinalığı: yeni oyun {nVal} değer {hN.SelectMany(c => TacticFamiliarity.Areas.SelectMany(a => c.Familiarity.Values(a))).Min():0.0}–{hN.SelectMany(c => TacticFamiliarity.Areas.SelectMany(a => c.Familiarity.Values(a))).Max():0.0} (taban = başlangıç, AI kulübünde tablo yok)={freshOk}; kayıt gidip geldi={saveOk}; "
                        + $"birleşik {comb:0.00} (beklenen {combExp:0.00}), hazır diziliş dışı {unk:0.00} (beklenen {unkExp:0.00})={combOk}; gün kilidi: \"{p0}\" → sabah dolunca öğleden sonra={p1 != null && p1.Contains("afternoon")}, yarım={p2 != null}, tam={p3 == null}; paket / ret={lockOk}; "
                        + $"Tactical × 2 (antrenör ×{coachT:0.00}, çalışma başına +{gW:0.000}): {TacticFamiliarity.OptionLabel(FamArea.Formation, fA)} +{gainA:0.000} (2 seans), toplam kazanç {gainSum:0.00} (= 2 seans × 3 alan × {gW:0.000})={trainOk}; » ayarları {wkF} hafta sonraya kopyaladı={repOk}; 1 ve 2 günlük projeksiyon = gerçek={projOk}; "
                        + $"Rest günü: tabanının üstündeki {above} değer −{dec} (tabanın altına inen yok)={decayOk}; maç ({repF?.HomeName} {repF?.HomeGoals}-{repF?.AwayGoals} {repF?.AwayName}): diziliş +{fGain:0.000} (hazır diziliş dışı {(uF == null ? 0 : uF.OtherFormSec / 60):0.0} dk), stil +{sGain:0.000}, mentalite +{mGain:0.000}={matchOk}; "
                        + $"paylaşım 20 / 70 dk ve 57 / 33 dk={shareOk}; motor: {TacticFamiliarity.OptionLabel(FamArea.Formation, fE0)} {famE0:0.0} → {mover.Slot}→{odd} hazır diziliş dışı {famE1:0.0} (beklenen {famE1Exp:0.0}) → geri {famE2:0.0}, dışarıda {uE.OtherFormSec:0.0} sn={engOk} "
                        + $"→ {(freshOk && saveOk && combOk && lockOk && trainOk && repOk && projOk && decayOk && matchOk && shareOk && engOk ? "TAMAM" : "HATA")}");
                }
                return 0;
            }

            // Araç: menajer başarı sıralaması — SuperLig.Console basari <kayıt.slsave> [GameConfig.json]: kayıt dosyasını açar (yazmaz) ve Home › MANAGER RANKING tablosunu yazar
            //   (Sim.ManagerRanking — kayıtta tutulmaz, dünyanın durumundan hesaplanır; eski kayıtta da çıkar)
            if (args.Length > 0 && args[0].Equals("basari", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length < 2 || !File.Exists(args[1])) { Console.Error.WriteLine("Kullanım: basari <kayıt.slsave> [GameConfig.json]"); return 1; }
                string cfgB = args.Length > 2 ? args[2] : (FindData(GameConfig.FileName) ?? GameConfig.FileName);
                if (File.Exists(cfgB)) GameConfig.Load(cfgB, writeDefaultIfMissing: false);
                var sesB = SaveGame.FromBytes(File.ReadAllBytes(args[1]), out int seatB); var wB = sesB.World;
                Console.WriteLine($"{Path.GetFileName(args[1])}: {wB.Calendar.Today:dd.MM.yyyy}, sezon {wB.Calendar.Season}, menajer {wB.HumanCount}, lig maçı {wB.Fixture.Matches.Count(m => m.Played)}/{wB.Fixture.Matches.Count}");
                Console.WriteLine($"{"POS",-4}{"MANAGER",-14}{"CLUB",-20}{"LEAGUE",-12}{"PL",5}{"TP",5}{"EUR",5}{"CUP",5}{"PTS",6}");
                foreach (var r in ManagerRanking.Compute(wB))
                    Console.WriteLine($"{r.Rank,-4}{r.Manager,-14}{r.Club,-20}{(r.LeaguePos > 0 ? $"{r.LeaguePos}. · {r.LeaguePts} pts" : "—"),-12}{r.League,5}{r.Gap,5}{r.Europe,5}{r.Cup,5}{r.Total,6}");
                Console.WriteLine("Puan tablosu (pencerenin sol altı): PL " + string.Join(" · ", ManagerRanking.LeagueTable(wB.SuperLigClubs.Count()).Select(x => $"{x.Label}: {x.Points}")));
                foreach (var cupB in ManagerRanking.CupTable()) Console.WriteLine($"    {cupB.Name,-18}{string.Join("", cupB.Points.Select(v => (v == 0 ? "–" : v.ToString()).PadLeft(5)))}{(cupB.Active ? "" : "   (oyunda henüz yok)")}");
                Console.WriteLine("Grafik (sezon: o sezonun puanı / birikimli toplam; * = süren sezon, canlı):");
                foreach (var hs in ManagerRanking.History(wB)) Console.WriteLine($"    {hs.Manager,-14}{string.Join("  ", hs.Totals.Select((v, i) => $"S{i + 1} {hs.Seasons[i]} / {v}{(hs.Live && i == hs.Totals.Count - 1 ? "*" : "")}"))}");
                return 0;
            }

            // Araç: kayıt yaması — SuperLig.Console kayit-yama <kayıt.slsave> [çıktı.slsave] [GameConfig.json]: önceki sürümün kaydını açar, yapay zekâ kulüplerinin stil aşinalığını kurar
            //   (AiTactics.InitStyleFamiliarity — yeni oyunda dünya kurulurken yapılan kurulumun aynısı; kurulmuş kulübe dokunmaz) ve bugünkü kayıt sürümüyle yazar. Oyun kayıt açarken kurulum YAPMAZ:
            //   yamalanmamış kayıtta yapay zekâ kulüpleri her stilde 100 aşinalıkla oynar. Çıktı verilmezse dosyanın üstüne yazar (önce <ad>.bak kopyası alınır).
            if (args.Length > 0 && args[0].Equals("kayit-yama", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length < 2 || !File.Exists(args[1])) { Console.Error.WriteLine("Kullanım: kayit-yama <kayıt.slsave> [çıktı.slsave] [GameConfig.json]"); return 1; }
                string outY = args.Length > 2 ? args[2] : args[1]; string cfgY = args.Length > 3 ? args[3] : (FindData(GameConfig.FileName) ?? GameConfig.FileName);
                if (File.Exists(cfgY)) GameConfig.Load(cfgY, writeDefaultIfMissing: false);
                var bytesY = File.ReadAllBytes(args[1]); var sesY = SaveGame.FromBytes(bytesY, out int seatY); var wY = sesY.World;
                int verY = SaveGame.ReadHeader(args[1]).Version;
                int alreadyY = wY.Clubs.Count(c => !c.IsHuman && c.AiStyleFamSet), setY = AiTactics.InitStyleFamiliarity(wY);
                // İnsan kulüplerinin taktik aşinalığı (kayıt v84 öncesi): tablo kurulmamışsa yeni oyundaki gibi kurulur — bütün dizilişler, stiller ve mentaliteler 40–45 (WorldBuilder ile aynı kura: seed × 31 + koltuk × 7 + 11);
                // eski yuva başına değerler okunurken atıldı. Takvimdeki Tactical seanslarının çalışması boş kalır (menajer Training sayfasında seçer).
                int famSetY = 0;
                for (int sY = 0; sY < wY.HumanCount; sY++) { var hcY = wY.GetHumanClub(sY); if (hcY == null || hcY.Familiarity.IsSet) continue; hcY.Familiarity.Init(new Random(unchecked(wY.Settings.Seed * 31 + sY * 7 + 11))); famSetY++; }
                Console.WriteLine($"taktik aşinalığı: kurulan insan kulübü {famSetY} / {wY.HumanCount}");
                for (int sY = 0; sY < wY.HumanCount; sY++) { var hcY = wY.GetHumanClub(sY); if (hcY == null) continue; Console.WriteLine($"    {hcY.Name} ({hcY.ManagerName}): {hcY.Familiarity.Dump()}"); foreach (var tY in hcY.Tactics.Where(t => t.Lineup != null)) Console.WriteLine($"        {hcY.Familiarity.FormationLabel(tY.Lineup)}{(hcY.Familiarity.IndexOf(tY.Lineup) < 0 ? " (kayıtsız özel şekil)" : "")} [{string.Join(" ", Lineup.Pitch.Select(ps => ps.Code).Where(cd => tY.Lineup.OccupiedCodes.Contains(cd)))}] / {tY.StyleName} / {tY.MentalityName} → {hcY.Familiarity.Of(tY):0.0} ({TacticFamiliarity.Label(hcY.Familiarity.Of(tY))})"); }
                Console.WriteLine($"{Path.GetFileName(args[1])}: {wY.Calendar.Today:dd.MM.yyyy}, sezon {wY.Calendar.Season}, menajer {wY.HumanCount}; stil aşinalığı kurulu {alreadyY} kulüp, şimdi kurulan {setY} (insan kulübü ve kadrosu 11'den az kulüp kurulmaz)");
                foreach (var c in wY.SuperLigClubs.Where(c => !c.IsHuman && c.AiStyleFamSet).OrderBy(c => c.Name))
                    Console.WriteLine($"    {c.Name,-24}{Tactic.StyleLabel(AiTactics.BaseStyle(wY, c)),-20}" + string.Join("  ", Tactic.Styles.Select(st => $"{Tactic.StyleLabel(st)} {c.AiStyleFam[(int)st]:0}")));
                if (outY == args[1]) File.WriteAllBytes(args[1] + ".bak", bytesY);
                var outBytes = SaveGame.ToBytes(sesY, seatY); File.WriteAllBytes(outY, outBytes);
                var backY = SaveGame.FromBytes(outBytes, out int seatBack);   // yazılan açılıyor mu, değerler ve koltuk aynı mı
                bool okY = seatBack == seatY && wY.Clubs.All(c => backY.World.GetClub(c.Id) != null && backY.World.GetClub(c.Id).AiStyleFam.SequenceEqual(c.AiStyleFam)) && backY.World.Calendar.Today == wY.Calendar.Today
                    && wY.Clubs.Where(c => c.IsHuman).All(c => c.Familiarity.IsSet && TacticFamiliarity.Areas.All(a => backY.World.GetClub(c.Id).Familiarity.Values(a).SequenceEqual(c.Familiarity.Values(a)) && backY.World.GetClub(c.Id).Familiarity.Floors(a).SequenceEqual(c.Familiarity.Floors(a))))
                    && backY.StateHash() == sesY.StateHash();
                Console.WriteLine($"yazıldı: {outY} ({outBytes.Length:N0} bayt; önceki {bytesY.Length:N0}), kayıt sürümü {verY} → {SaveGame.ReadHeader(outY).Version}; yeniden açıldı ve değerler aynı={okY}");
                return okY ? 0 : 1;
            }

            // Araç: TAKTİK AŞİNALIĞININ GİDİŞİ — SuperLig.Console asinalik <kayıt.slsave> [gün] [GameConfig.json]: kayıt açılır (tablo kurulmamışsa kayit-yama gibi kurulur; dosyaya yazılmaz), otomatik oynatmayla
            //   gün gün ilerlenir (vekil gibi: kayıttaki takvim, boş günde şablon; ayarsız Tactical seansı etkin taktiğin dizilişini / stilini / mentalitesini çalışır; maçı yapay zekâ oynar). Haftada bir satır:
            //   etkin taktiğin birleşik aşinalığı ve üç seçeneğinin değerleri, o haftaki Tactical seansı ve maç sayısı, çalışılmayan en yüksek seçeneğin düşüşü. Günlük: SuperLig-asinalik-Familiarity.log
            if (args.Length > 0 && args[0].Equals("asinalik", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length < 2 || !File.Exists(args[1])) { Console.Error.WriteLine("Kullanım: asinalik <kayıt.slsave> [gün] [GameConfig.json]"); return 1; }
                int nDays = args.Length > 2 && int.TryParse(args[2], out var ndA) ? ndA : 84; string cfgA = args.Length > 3 ? args[3] : (FindData(GameConfig.FileName) ?? GameConfig.FileName);
                if (File.Exists(cfgA)) GameConfig.Load(cfgA, writeDefaultIfMissing: false);
                GameLog.Start(Path.Combine(AppContext.BaseDirectory, "SuperLig-asinalik.log"), "aşinalık ölçümü");
                var sesA = SaveGame.FromBytes(File.ReadAllBytes(args[1]), out int seatA); var wA = sesA.World; var cfgG = GameConfig.Current;
                for (int sA = 0; sA < wA.HumanCount; sA++) { var hcI = wA.GetHumanClub(sA); if (hcI != null && !hcI.Familiarity.IsSet) hcI.Familiarity.Init(new Random(unchecked(wA.Settings.Seed * 31 + sA * 7 + 11))); }
                var hcA = wA.GetHumanClub(seatA) ?? wA.GetHumanClub(0); var famA = hcA.Familiarity; var start = famA.Clone();
                Console.WriteLine($"{Path.GetFileName(args[1])}: {hcA.Name} ({hcA.ManagerName}), {wA.Calendar.Today:dd.MM.yyyy}; seans +{cfgG.FamSessionGain} (× antrenör {StaffEffects.TacticalFactor(wA, hcA):0.00}, iki çalışmaya eşit), maç +{cfgG.FamMatchGain}, düşme −{cfgG.FamDecayPerDay}/gün, ağırlık {string.Join("/", cfgG.FamWeights.Select(x => x.ToString("0")))}");
                sesA.Execute(new AutoPlayCommand { Seat = seatA, On = true });
                int tacN = 0, matchN = 0, tacAll = 0, matchAll = 0, daysDone = 0;
                for (int d = 0; d <= nDays; d++)
                {
                    if (d % 7 == 0 || d == nDays)
                    {
                        var tA = hcA.Tactic; int fiA = famA.IndexOf(tA?.Lineup); double cb = famA.Of(tA);
                        Console.WriteLine($"  hafta {d / 7,2} · {wA.Calendar.Today:dd.MM}: birleşik {cb,5:0.0} ({TacticFamiliarity.Label(cb),-12}) = {(fiA >= 0 ? famA.OptionName(FamArea.Formation, fiA) : "kayıtsız özel şekil")} {(fiA >= 0 ? famA.Form[fiA] : cfgG.FamUnknownFormation),5:0.0} · {tA?.StyleName} {famA.Style[(int)tA.Style],5:0.0} · {tA?.MentalityName} {famA.Ment[(int)tA.Mentality],5:0.0}"
                            + (d > 0 ? $"   | bu hafta Tactical {tacN}, maç {matchN}" : ""));
                        tacN = 0; matchN = 0;
                    }
                    if (d == nDays) break;
                    int diA = wA.Calendar.DayIndex;
                    if (sesA.IsMatchDay(hcA.Id, diA)) { matchN++; matchAll++; }
                    else { var (amA, pmA) = hcA.Training.Get(diA, wA.Calendar.Today.DayOfWeek, template: true); int k = (amA == TrainingSession.Tactical ? 1 : 0) + (pmA == TrainingSession.Tactical ? 1 : 0); tacN += k; tacAll += k; }
                    var rA = sesA.Execute(new ContinueCommand { Seat = seatA }); if (!rA.Ok) { Console.WriteLine("  CONTINUE reddedildi: " + rA.Message); break; }
                    daysDone++;
                }
                // özet: en çok kazanan ve hiç dokunulmayan seçenekler
                var rows = TacticFamiliarity.Areas.SelectMany(a => famA.Values(a).Select((v, i) => (a, i, v, d: v - start.Values(a)[i]))).ToList();
                Console.WriteLine($"  {daysDone} gün: Tactical seansı {tacAll}, maç {matchAll}; değişenler: " + string.Join(" · ", rows.Where(x => Math.Abs(x.d) > 1e-9).OrderByDescending(x => x.d).Select(x => $"{famA.OptionName(x.a, x.i)} {start.Values(x.a)[x.i]:0.0} → {x.v:0.0} ({x.d:+0.0;-0.0})")));
                Console.WriteLine($"  hiç değişmeyen {rows.Count(x => Math.Abs(x.d) <= 1e-9)} / {rows.Count} seçenek (tabanında); tabanının altına inen {TacticFamiliarity.Areas.Sum(a => famA.Values(a).Where((v, i) => v < famA.Floors(a)[i] - 1e-9).Count())}");
                return 0;
            }

            // Araç: vekil yönetim denemesi — SuperLig.Console vekil [csv] [port]: üç menajerli çevrimiçi oyun, sezon içinde host bir koltuğu yapay zekâya emanet eder (CaretakerTest.cs)
            if (args.Length > 0 && args[0].Equals("vekil", StringComparison.OrdinalIgnoreCase))
            {
                string src = args.Length > 1 ? args[1] : FindCsv(); if (src == null) { Console.Error.WriteLine("CSV bulunamadı."); return 1; }
                int port = args.Length > 2 && int.TryParse(args[2], out var pv) ? pv : 7812;
                return CaretakerTool(src, port);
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
            if (csv == null || !File.Exists(csv)) { Console.Error.WriteLine("CSV bulunamadı. Kullanım: SuperLig.Console <FM27_Oyun.dat> [seed]  (dosyayı oyun-verisi komutu üretir)"); return 1; }
            Console.WriteLine("Ayar: " + GameConfig.Load(Path.Combine(Path.GetDirectoryName(csv), GameConfig.FileName)) + " → " + GameConfig.Current);
            GameConfig.Current.TransferRumourPct = new[] { 0.0, 0.0 };   // denemede transfer söylentisi çıkmaz: gelen kutusu sayımları sabit kalır
            GameConfig.Current.TransferSigningNews = false;              // imza haberi de çıkmaz (aynı gerekçe)
            GameConfig.Current.ListTalkChancePct = new[] { 0, 0 };       // listeye konan oyuncu konuşmaya gelmez: yanıt zorunlu sorusu günü kilitlemez, gelen kutusu sayımları sabit kalır
            GameConfig.Current.PlayTalkChancePct = new[] { 0.0, 0.0 };   // oynamayan mutsuz oyuncu da gelmez (aynı gerekçe)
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
            {   // Talimat → düğme: her talimatın iki ucu (−r / +r) en az bir düğmeyi değiştirmeli; uçta beklenen düğme beklenen yöne gitmeli (bir satırın yorumu sonraki atamaları yutmuştu — müdahale ve zaman geçirme ölü kalmıştı)
                var dialFields = typeof(SuperLig.Core.Sim.Matches.MatchRatings.Dials).GetFields().Where(f => f.FieldType == typeof(double) || f.FieldType == typeof(int)).ToList();
                string Sig(SuperLig.Core.Sim.Matches.MatchRatings.Dials dd) => string.Join(",", dialFields.Select(f => Convert.ToDouble(f.GetValue(dd)).ToString("0.000")));
                var dead = new System.Collections.Generic.List<string>();
                foreach (Instruction ins in Enum.GetValues(typeof(Instruction)))
                {
                    int r = Tactic.Range(ins); var lo = new Tactic { Style = TacticStyle.ControlPossession, Familiarity = 100 }; var hi = new Tactic { Style = TacticStyle.ControlPossession, Familiarity = 100 };
                    lo.Set(ins, -r); hi.Set(ins, r);
                    if (Sig(SuperLig.Core.Sim.Matches.MatchRatings.DialsOf(lo)) == Sig(SuperLig.Core.Sim.Matches.MatchRatings.DialsOf(hi))) dead.Add(ins.ToString());
                }
                var tk = new Tactic { Style = TacticStyle.ControlPossession, Familiarity = 100 }; tk.Set(Instruction.Tackling, 2); var tw = new Tactic { Style = TacticStyle.ControlPossession, Familiarity = 100 }; tw.Set(Instruction.TimeWasting, 2);
                bool dirOk = SuperLig.Core.Sim.Matches.MatchRatings.DialsOf(tk).Tackle > 0.85 && SuperLig.Core.Sim.Matches.MatchRatings.DialsOf(tw).TimeWaste > 0.95;
                Console.WriteLine($"Talimat → düğme: {Enum.GetValues(typeof(Instruction)).Length} talimat, etkisiz {dead.Count}{(dead.Count > 0 ? " (" + string.Join(", ", dead) + ")" : "")}; Tackling +2 → Tackle, Time wasting +2 → TimeWaste yönü={dirOk} → {(dead.Count == 0 && dirOk ? "OK" : "HATA")}");
            }
            var settings = new WorldSettings { Seed = seed, HumanCount = 2 };   // ana deneme iki menajerle (boş koltuk kulübü kalmasın)
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var world = WorldBuilder.Build(CsvReader.ReadFile(csv), settings, out var report);
            int staffN = StaffCsvLoader.LoadInto(world, StaffCsvLoader.PathBeside(csv));
            ClubCsvLoader.LoadInto(world, ClubCsvLoader.PathBeside(csv));   // kulüp dosyası: FM27'nin itibarı ve stad kapasitesi
            PlayerCsvLoader.LoadAcademyInto(world, PlayerCsvLoader.AcademyPathBeside(csv));   // U18 listesi (yıllık genç girişi)
            Console.WriteLine($"Dünya kuruldu ({sw.ElapsedMilliseconds} ms), seed {seed}; personel havuzu {staffN} kişi");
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
            var show = new[] { Attr.Finishing, Attr.Passing, Attr.Dribbling, Attr.Tackling, Attr.Pace, Attr.Strength, Attr.Reflexes };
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
            session.Execute(new SetBudgetCommand { Seat = 0, Staff = 25_000_000 });   // varsayılanlar (orta nokta)
            session.Execute(new SetManagerNameCommand { Seat = 1, ManagerName = "Mehmet", ClubName = "Florya FK" });
            session.Execute(new SetBudgetCommand { Seat = 1, Staff = 40_000_000 });   // üst sınırlar
            // Hazır amblem: ilk seçen alır, aynı amblem ikinci koltukta reddedilir; başka amblem kabul
            var b1 = session.Execute(new SetupClubCommand { Seat = 0, ManagerName = "Tulga", ClubName = "Yeşilköy SK", ShortName = "YSK", PrimaryColor = "#C0262E", SecondaryColor = "#FFFFFF", StadiumName = "", BadgeId = "crest01" });
            var b2 = session.Execute(new SetupClubCommand { Seat = 1, ManagerName = "Mehmet", ClubName = "Florya FK", ShortName = "FLO", PrimaryColor = "#1F4FBF", SecondaryColor = "#FFFFFF", StadiumName = "", BadgeId = "crest01" });
            var b3 = session.Execute(new SetupClubCommand { Seat = 1, ManagerName = "Mehmet", ClubName = "Florya FK", ShortName = "FLO", PrimaryColor = "#1F4FBF", SecondaryColor = "#FFFFFF", StadiumName = "", BadgeId = "crest02" });
            Console.WriteLine($"Amblem: koltuk 0 crest01 ok={b1.Ok} · koltuk 1 aynı amblem ok={b2.Ok} ({b2.Message}) · koltuk 1 crest02 ok={b3.Ok} → {world.GetHumanClub(0).BadgeId}/{world.GetHumanClub(1).BadgeId}");
            DraftGenerator.Start(world, session.SeatOccupied, seed);
            Console.WriteLine($"Draft açıldı → evre {world.Draft.Stage} (personel adımı oyuncu draft'ından sonra)");
            var dl = world.Draft.Seats[0];
            // 1) Ön seçim: arama ile 3 oyuncu (2'si A bandından → scout listesinden düşer, 1'i B bandından → yerine aynı banttan başkası)
            var picks = world.Players.Where(p => p.Ovr >= 86 && !DraftGenerator.Superstar(p) && !(p.ClubId.HasValue && world.GetClub(p.ClubId.Value).IsHuman)).OrderByDescending(p => p.Value).Take(2)   // süperstarlar (hücum, OVR ≥ 88) ilk sezon alınamaz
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
                Console.WriteLine($"Nitelik sapması ({fp.Name}, fair, temel sınıf {Knowledge.AttrClass(world, hk, fp)}): " + string.Join(" ", new[] { Attr.Finishing, Attr.Passing, Attr.Dribbling, Attr.Tackling, Attr.Pace, Attr.Strength, Attr.Stamina, Attr.Heading, Attr.Technique, Attr.Vision }
                    .Select(a => { var (lo, hi) = Knowledge.AttrRange(world, hk, fp, a); return $"{AttrInfo.Code(a)} {lo}–{hi}"; })));
                var allAttrs = AttrInfo.Groups.SelectMany(g => g.attrs).ToList();
                foreach (var lbl in new[] { "good", "fair", "poor" })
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
            {
                // BÜTÇE ENGELİ: pahalı ön seçimler (zorunlu imza) + scout listesinin pahalıları → en ucuz 25 bile sığmaz → gönderilemez; ucuzlarla değiştirince gönderilir
                var o0 = session.DraftOutlook(0); var r0 = session.Execute(new DraftSubmitCommand { Seat = 0 });
                bool refusedOk = !r0.Ok && r0.Message.StartsWith("Over budget by") && dl.Phase == DraftPhase.Scouting;
                Console.WriteLine($"Bütçe engeli (koltuk 0): ön seçimler ({Money.Format(session.DraftSpendable(0) - o0.Cash)}) zorunlu, kalan {Money.Format(o0.Cash)}, ulaşılabilir {o0.Reachable}/{o0.Target}, kaleci {o0.GkHave + o0.GkGot}/{o0.GkTarget}; gönder: {r0.Message ?? "ok"} → {(refusedOk ? "OK" : "HATA")}");
                int swp = FitBudget(session, world, 0, null, 60_000_000);
                var o1 = session.DraftOutlook(0);
                Console.WriteLine($"  {swp} pahalı oyuncu ucuzla değişti → ulaşılabilir {o1.Reachable}/{o1.Target} (en ucuz {o1.Need}: {Money.Format(o1.Cost)} / harcanabilir {Money.Format(o1.Cash)}), liste {dl.Wish.Count}");
            }
            Console.WriteLine("Draft gönder (0): " + (session.Execute(new DraftSubmitCommand { Seat = 0 }).Message ?? "ok") + $" — adım {dl.Phase}, liste {dl.Wish.Count} (ön seçim {dl.PrePicks.Count})");
            // Koltuk 1: ön seçim bütçe sınırı (bütçeyi aşan ön seçim reddedilir), sonra koltuk 0'ın üçüncü ön seçimini (Fermín) kendi ön seçimi yapar → çekişmeli: herkes gönderince
            // koltuk 0'ın çekişmesiz 2 ön seçimi hemen imzalanır, çekişmeli olan iki listede kalır (açık artırmaya gider); scout listesinden 25 oyuncu, bunların 6'sı koltuk 0'ın listesinden
            {
                var hc1 = world.GetHumanClub(1); long budget1 = hc1.TransferBudget;
                var star = world.Players.Where(p => DraftGenerator.Superstar(p) && !(p.ClubId.HasValue && world.GetClub(p.ClubId.Value).IsHuman)).OrderByDescending(p => p.Ovr).First();
                var starR = session.Execute(new DraftToggleCommand { Seat = 1, PlayerId = star.Id });
                int starsListed = Enumerable.Range(0, World.HumanSeats).Where(sx => world.Draft.Seats[sx] != null).Sum(sx => world.Draft.Seats[sx].Offered.Count(id => DraftGenerator.Superstar(world.GetPlayer(id))));
                var stars = world.Players.Where(DraftGenerator.Superstar).OrderByDescending(p => p.Ovr).ToList();
                Console.WriteLine($"Süperstar kilidi (ilk sezon; ad listesi): {stars.Count} oyuncu ({string.Join(", ", stars.Select(p => $"{p.Name} {p.Ovr}"))}) · listelerde {starsListed} · ön seçim denemesi {star.Name}: {starR.Message} → {(!starR.Ok && starsListed == 0 && starR.Message.Contains("superstar") ? "OK" : "HATA")}");
                var expensive = world.Players.Where(p => !(p.ClubId.HasValue && world.GetClub(p.ClubId.Value).IsHuman) && !dl.InWish(p.Id) && !DraftGenerator.Superstar(p)).OrderByDescending(p => p.Value + p.Wage).ToList();
                long acc = 0; int added = 0; CommandResult refused = null;
                foreach (var p in expensive) { var r = session.Execute(new DraftToggleCommand { Seat = 1, PlayerId = p.Id }); if (r.Ok) { acc += p.Value + p.Wage; added++; } else { refused = r; break; } }
                bool capOk = refused != null && acc <= budget1 && refused.Message.Contains("own picks must fit");
                Console.WriteLine($"Ön seçim bütçe sınırı (koltuk 1, bütçe {Money.Format(budget1)}): {added} pahalı ön seçim sığdı ({Money.Format(acc)}), sonraki reddedildi: {refused?.Message ?? "REDDEDİLMEDİ"} → {(capOk ? "OK" : "HATA")}");
                foreach (var id in world.Draft.Seats[1].PrePicks.ToList()) session.Execute(new DraftToggleCommand { Seat = 1, PlayerId = id });   // temizle
            }
            var contestedPick = picks[2]; Console.WriteLine("  koltuk 1 çekişmeli ön seçim: " + session.Execute(new DraftToggleCommand { Seat = 1, PlayerId = contestedPick.Id }).Message + $" — {contestedPick.Name}");
            long budget0Before = hk.TransferBudget; long uncontestedCost = picks.Take(2).Sum(p => p.Value); int wish0Before = dl.Wish.Count;
            long left0Before = session.DraftSpendable(0) - dl.Wish.Sum(id => world.GetPlayer(id).Value + world.GetPlayer(id).Wage);   // draft özetindeki LEFT (imzadan önce)
            session.Execute(new DraftPicksSubmitCommand { Seat = 1 });
            // Ön seçimler ön seçim adımında İMZALANMAZ (herkes son listesini gönderince, açık artırmadan hemen önce): kadro 0, liste değişmez, kasa değişmez
            bool noEarly = hk.PlayerIds.Count == 0 && dl.PrePicks.Count == 3 && dl.Wish.Count == wish0Before && hk.TransferBudget == budget0Before && world.Draft.Stage == DraftStage.Lists;
            Console.WriteLine($"Ön seçim adımı bitti (iki koltuk): koltuk 0 kadro {hk.PlayerIds.Count}, ön seçim {dl.PrePicks.Count}, liste {dl.Wish.Count}, kasa {Money.Format(hk.TransferBudget)} — henüz imza yok → {(noEarly ? "OK" : "HATA")}");
            var d2 = world.Draft.Seats[1];
            foreach (var id in dl.Wish.Where(id => d2.IsOffered(id) && !dl.PrePicks.Contains(id)).Take(6)) session.Execute(new DraftToggleCommand { Seat = 1, PlayerId = id });   // koltuk 0'ın listesinden 6 (ön seçimleri hariç: çekişmesiz kalıp imzalansınlar)
            foreach (var id in d2.Offered.Where(id => world.GetPlayer(id).IsGoalkeeper && !d2.InWish(id) && !dl.InWish(id)).Take(2)) session.Execute(new DraftToggleCommand { Seat = 1, PlayerId = id });
            foreach (var id in d2.Offered.Where(id => !d2.InWish(id) && !dl.InWish(id) && world.GetPlayer(id).Ovr < 82).Take(25 - d2.Wish.Count)) session.Execute(new DraftToggleCommand { Seat = 1, PlayerId = id });
            FitBudget(session, world, 1, d2.Wish.Where(dl.InWish).ToList(), 60_000_000);   // çekişmeliler (koltuk 0'ın listesinden 6 + ön seçim) kalır
            bool dotsBefore0 = session.SeatDone(0), dotsBefore1 = session.SeatDone(1);   // hazır noktaları: liste evresinde gönderene göre (koltuk 0 gönderdi, 1 henüz değil)
            Console.WriteLine("Draft gönder (1): " + (session.Execute(new DraftSubmitCommand { Seat = 1 }).Message ?? "ok") + $" — liste {d2.Wish.Count}; evre {world.Draft.Stage}, çakışan {world.Draft.Auction.Count}, sıra koltuk {world.Draft.AuctionTurnSeat}");
            // Herkes son listesini gönderdi → çekişmesiz ön seçimler (2) açık artırmadan önce imzalandı, çekişmeli olan (koltuk 1'in de ön seçimi) açık artırmada; scout listesinden hiçbiri imzalanmadı
            bool ownOk = hk.PlayerIds.Count == 2 && dl.PrePicks.Count == 1 && dl.InWish(contestedPick.Id) && dl.Wish.Count == wish0Before - 2 && hk.TransferBudget == budget0Before - uncontestedCost && hk.PlayerIds.All(id => !dl.InWish(id))
                         && world.Draft.Transfers.All(t => !t.Auction && picks.Take(2).Any(p => p.Id == t.PlayerId)) && world.Draft.Auction.Any(a => a.PlayerId == contestedPick.Id);
            Console.WriteLine($"Ön seçim çözümü (listeler gönderilince): koltuk 0 kadro {hk.PlayerIds.Count} (ön seçim 3, çekişmeli 1 açık artırmada), kasa {Money.Format(budget0Before)} → {Money.Format(hk.TransferBudget)} (bonservis {Money.Format(uncontestedCost)}), liste {wish0Before} → {dl.Wish.Count}; imzalanan hepsi ön seçim → {(ownOk ? "OK" : "HATA")}");
            {
                // İmzalananların ilk yıl maaşı ayrılmış kalır: LEFT (harcanabilir − listenin bonservis + maaşı) imzadan sonra artmaz; imzalananların bonservis + maaşı özetten kaybolmaz
                var (sn, sf, sgw) = session.DraftSigned(0);
                long wagesSigned = picks.Take(2).Sum(p => p.Wage);
                long left0After = session.DraftSpendable(0) - dl.Wish.Sum(id => world.GetPlayer(id).Value + world.GetPlayer(id).Wage);
                bool keepOk = sn == 2 && sf == uncontestedCost && sgw == wagesSigned && session.DraftSpendable(0) == hk.TransferBudget - wagesSigned && left0After == left0Before;
                Console.WriteLine($"İmza sonrası bütçe: imzalanan {sn} ({Money.Format(sf)} + {Money.Format(sgw)}/yıl ayrılmış), harcanabilir {Money.Format(session.DraftSpendable(0))} (kasa {Money.Format(hk.TransferBudget)}); LEFT {Money.Format(left0Before)} → {Money.Format(left0After)} → {(keepOk ? "OK" : "HATA")}");
            }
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
            if (world.Draft.Stage == DraftStage.Auction)
            {
                // TEKLİF SINIRI: kadroyu bütçe içinde 25'e tamamlatmayacak teklif reddedilir (en yüksek = harcanabilir − maaş − kalan ihtiyacın en ucuz maliyeti)
                var a = world.Draft.CurrentAuction; int t = world.Draft.AuctionTurnSeat; var p = world.GetPlayer(a.PlayerId);
                long max = session.AuctionMaxBid(t, p.Id); long over = Math.Max(a.MinBid(p.Value), Money.RoundOffer(max + Money.FeeStep(Math.Max(1, max)) * 2));
                var rb = session.Execute(new AuctionBidCommand { Seat = t, Amount = over });
                bool capOk = !rb.Ok && rb.Message.Contains("complete a squad") && over + p.Wage <= session.DraftSpendable(t);
                Console.WriteLine($"Teklif sınırı (koltuk {t}, {p.Name}): harcanabilir {Money.Format(session.DraftSpendable(t))}, en yüksek teklif {Money.Format(max)}; {Money.Format(over)} denemesi: {rb.Message ?? "KABUL"} → {(capOk || over + p.Wage > session.DraftSpendable(t) ? "OK" : "HATA")}");
            }
            // Açık artırma (tek tek): koltuk 0 ilk 3 oyuncuda 3 kez artırır, sonra pas; koltuk 1 ilk oyuncuda 2 kez artırır, ikincide hiç teklif vermez (0 da vermezse → vazgeçildi), gerisine ilk teklifi verir
            var draftNotices = new System.Collections.Generic.List<string>(); session.DraftNotice += (st, title, text) => draftNotices.Add($"koltuk {st}: {title} — {text}");   // ekrandaki pencere (gelen kutusu yok)
            int guard = 0;
            while (world.Draft.Stage == DraftStage.Auction && guard++ < 200)
            {
                var a = world.Draft.CurrentAuction; int t = world.Draft.AuctionTurnSeat; var p = world.GetPlayer(a.PlayerId);
                int idx = world.Draft.AuctionIndex, myBids = a.History.Count(h => h.Seat == t);
                bool raise = t == 0 ? (idx == 1 ? false : myBids < 3) : (idx == 0 ? myBids < 2 : idx == 1 ? false : myBids < 1);
                if (raise && a.MinBid(p.Value) > session.AuctionMaxBid(t, p.Id)) raise = false;   // sınırın üstü: menajer pas geçer
                var cmd = raise ? new AuctionBidCommand { Seat = t, Amount = a.MinBid(p.Value) } : new AuctionBidCommand { Seat = t, Pass = true };
                var r = session.Execute(cmd);
                if (!r.Ok) { Console.WriteLine($"  {p.Name}: koltuk {t} RED {r.Message}"); break; }
                Console.WriteLine($"  {idx + 1}. {p.Name,-20} koltuk {t}: {(raise ? Money.Format(cmd.Amount) : "pas")}{(a.Closed ? (a.Sold ? "  → SATILDI" : "  → VAZGEÇİLDİ") : "")}");
            }
            Console.WriteLine($"  draft uyarıları (tek istekli, parası yetmeyen → ekranda pencere): {draftNotices.Count}{(draftNotices.Count > 0 ? " — " + string.Join(" | ", draftNotices) : "")}; gelen kutusunda draft mesajı {session.Inbox[0].Count(GameSession.IsDraftMessage) + session.Inbox[1].Count(GameSession.IsDraftMessage)} (beklenen 0)");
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
                // yem: koltuk 1'in scout listesinde de olan (ama listesinde olmayan) ucuz bir oyuncu — tamamlama turunda koltuk 1 bunu ekleyemez (başkasının listesinde)
                int bait = dl.Offered.Where(id => d2.IsOffered(id) && !d2.InWish(id) && !dl.InWish(id) && session.DraftAvailable(id) && !DraftGenerator.StarLocked(world, world.GetPlayer(id))).OrderBy(id => world.GetPlayer(id).Value).FirstOrDefault();
                if (bait != 0) session.Execute(new DraftToggleCommand { Seat = 0, PlayerId = bait });
                FitBudget(session, world, 0, new[] { steal, bait });
                int roundsMax = GameConfig.Current.DraftListRoundsMax; GameConfig.Current.DraftListRoundsMax = 2;   // tamamlama turu denemesi: en çok 2 liste turu (2. turdaki açık artırmada kalecisini kaybeden koltuk 1 kısa kalır)
                Console.WriteLine("  gönder (0): " + (session.Execute(new DraftSubmitCommand { Seat = 0 }).Message ?? "ok") + $" — liste {dl.Wish.Count} (+{dl.Wish.Count - dl.Confirmed.Count})");
                int need1 = Math.Max(1, GameConfig.Current.DraftWishMin - d2.Wish.Count - world.GetHumanClub(1).PlayerIds.Count);   // en az bir ekleme; liste + kadro en az DraftWishMin
                foreach (var id in d2.Offered.Where(id => !d2.InWish(id) && !dl.InWish(id) && session.DraftAvailable(id) && world.GetPlayer(id).Ovr < 78).Take(need1)) session.Execute(new DraftToggleCommand { Seat = 1, PlayerId = id });
                FitBudget(session, world, 1, new[] { steal });
                Console.WriteLine("  gönder (1): " + (session.Execute(new DraftSubmitCommand { Seat = 1 }).Message ?? "ok") + $" — liste {d2.Wish.Count}; evre {world.Draft.Stage}, çakışan {world.Draft.Auction.Count} ({world.GetPlayer(steal).Name} ikisinde)");
                Loans(30_000_000, 10_000_000);   // koltuk 0'ın kalan limiti 20M: 30M red → aşağıda düzeltilir
                if (world.Draft.Stage == DraftStage.AuctionPrep) { var r = session.Execute(new LoanDecideCommand { Seat = 0, Amount = 20_000_000 }); Console.WriteLine($"  kredi (0, kalan limit): {r.Message}; evre {world.Draft.Stage}"); }
                guard = 0;
                while (world.Draft.Stage == DraftStage.Auction && guard++ < 50)
                {
                    var a = world.Draft.CurrentAuction; int t = world.Draft.AuctionTurnSeat; var p = world.GetPlayer(a.PlayerId);
                    bool raise = a.History.Count(h => h.Seat == t) < (t == 0 ? 2 : 1) && a.MinBid(p.Value) <= session.AuctionMaxBid(t, p.Id);
                    var cmd = raise ? new AuctionBidCommand { Seat = t, Amount = a.MinBid(p.Value) } : new AuctionBidCommand { Seat = t, Pass = true };
                    var r = session.Execute(cmd);
                    if (!r.Ok) { Console.WriteLine($"  {p.Name}: koltuk {t} RED {r.Message}"); break; }
                    Console.WriteLine($"  2. açık artırma {p.Name,-20} koltuk {t}: {(raise ? Money.Format(cmd.Amount) : "pas")}{(a.Closed ? (a.Sold ? $"  → SATILDI ({world.GetHumanClub(a.LeaderSeat).Name})" : "  → VAZGEÇİLDİ") : "")}");
                }
                Console.WriteLine($"Evre {world.Draft.Stage} (liste turu {world.Draft.ListRound}); kadro 0: {world.GetHumanClub(0).PlayerIds.Count}, kadro 1: {world.GetHumanClub(1).PlayerIds.Count}; kalan istek 0/1: {dl.Wish.Count}/{d2.Wish.Count}");
                // TAMAMLAMA TURU: son liste turundan sonra kadrosu bütçe içinde 25'e yetmeyen koltuk listesini düzeltir (yalnız kimsenin listesinde olmayanlar; açık artırma yok), diğeri bekler
                {
                    var o0 = session.DraftOutlook(0); var o1 = session.DraftOutlook(1);
                    int claimed = dl.InWish(bait) ? bait : 0;
                    var rc = claimed == 0 ? null : session.Execute(new DraftToggleCommand { Seat = 1, PlayerId = claimed });
                    bool compOk = session.DraftCompletionRound && world.Draft.ListRound == 3 && dl.Submitted && !d2.Submitted && o0.Ok && !o1.Ok && (rc == null || (!rc.Ok && rc.Message.Contains("completion round")));
                    Console.WriteLine($"Tamamlama turu (en çok 2 liste turu): tur {world.Draft.ListRound}, tamamlama={session.DraftCompletionRound}; koltuk 0 {(dl.Submitted ? "bekliyor" : "AÇIK")} (ulaşılabilir {o0.Reachable}/{o0.Target}), koltuk 1 {(d2.Submitted ? "BEKLİYOR" : "açık")} (ulaşılabilir {o1.Reachable}/{o1.Target}, kaleci {o1.GkHave + o1.GkGot}/{o1.GkTarget}); " +
                                      $"koltuk 0'ın listesindekini ekleme: {(rc == null ? "ortak oyuncu yok" : rc.Message)} → {(compOk ? "OK" : "HATA")}");
                }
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
                        // ve açık artırmada kaybedip en az sayının altına düşen koltuk listesini tamamlar
                        int short0 = GameConfig.Current.DraftWishMin - stx.Wish.Count - world.GetHumanClub(seat).PlayerIds.Count;
                        foreach (var id in stx.Offered.Where(id => !stx.InWish(id) && session.DraftAvailable(id) && world.GetPlayer(id).Ovr < 78).Take(Math.Max(0, short0)))
                            if (session.Execute(new DraftToggleCommand { Seat = seat, PlayerId = id }).Ok) added++;
                    }
                    if (world.Draft.Seats[0].Phase == DraftPhase.Scouting) added += FitBudget(session, world, 0);
                    if (world.Draft.Seats[1].Phase == DraftPhase.Scouting) added += FitBudget(session, world, 1);
                    bool comp = session.DraftCompletionRound; int round = world.Draft.ListRound;
                    var r0 = world.Draft.Seats[0].Submitted ? null : session.Execute(new DraftSubmitCommand { Seat = 0 }); var r1 = world.Draft.Seats[1].Submitted ? null : session.Execute(new DraftSubmitCommand { Seat = 1 });
                    Console.WriteLine($"  liste turu {round}{(comp ? " (tamamlama)" : "")}: {(added > 0 ? $"eklendi {added}" : "değişiklik yok")}, gönder (0) {(r0 == null ? "bekliyor" : r0.Message ?? "ok")} / (1) {(r1 == null ? "bekliyor" : r1.Message ?? "ok")} → evre {world.Draft.Stage}" +
                                      (comp ? $"; koltuk 1 ulaşılabilir {session.DraftOutlook(1).Reachable}/25 → {(world.Draft.Stage != DraftStage.Lists && session.DraftOutlook(1).Ok ? "OK" : "HATA")}" : ""));
                }
                GameConfig.Current.DraftListRoundsMax = roundsMax;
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
            {   // PERSONEL ADIMI (DraftStage.Staff) — oyuncu draft'ından SONRA: herkes imzalayınca açılır; iki koltuğun listeleri ayrık ve aynı büyüklükte, kalite dilimleri eşit; sınırlar;
                // yıllık maaşlar toplamı personel bütçesine (Budget.Staff) sığar, transfer bütçesi değişmez; draft sürerken scout seviyesi 3; herkes gönderince draft kapanır, scout seviyesi scoutlardan
                bool atStaff = world.Draft.Stage == DraftStage.Staff && world.Draft.Active && !world.Draft.Resolved;
                var s0 = world.Draft.Seats[0]; var s1 = world.Draft.Seats[1]; var c = GameConfig.Current;
                int expect = c.StaffListCoaches + c.StaffListGkCoaches + c.StaffListFitnessCoaches + c.StaffListPhysios + c.StaffListScouts;
                bool disjoint = !s0.StaffList.Intersect(s1.StaffList).Any();
                int Elite(DraftSeatState st, StaffRole r) => st.StaffList.Select(world.GetStaff).Count(x => x != null && x.Role == r && x.Quality >= 130);
                bool fair = Math.Abs(Elite(s0, StaffRole.Coach) - Elite(s1, StaffRole.Coach)) <= 1 && Math.Abs(Elite(s0, StaffRole.Scout) - Elite(s1, StaffRole.Scout)) <= 1;
                var hcA = world.GetHumanClub(0); long tbBefore = hcA.TransferBudget, spendBefore = session.DraftSpendable(0);
                var over = session.Execute(new StaffCommand { Seat = 0, Op = StaffOp.Toggle, StaffId = -1 });
                var r0 = PickStaff(session, world, 0);
                double scoutDuring = hcA.ScoutLevel;
                bool budget = hcA.TransferBudget == tbBefore && r0.wages <= hcA.StaffBudget && StaffEffects.BudgetLeft(world, hcA) == hcA.StaffBudget - r0.wages && session.DraftSpendable(0) == spendBefore && hcA.StaffIds.Count == r0.coaches + r0.scouts && r0.coaches <= c.StaffCoachMax && r0.scouts <= c.StaffScoutMax && r0.coaches + r0.scouts > 0;
                bool stillStaff = world.Draft.Stage == DraftStage.Staff;
                var extra = session.Execute(new StaffCommand { Seat = 0, Op = StaffOp.Toggle, StaffId = s0.StaffList[0] });   // gönderdikten sonra değişmez
                var r1 = PickStaff(session, world, 1);
                var hcB = world.GetHumanClub(1);
                var f0 = StaffEffects.CoachFactors(world, hcA);
                bool staffOk = atStaff && world.Draft.Resolved && world.Draft.Stage == DraftStage.Done && stillStaff && disjoint && fair && budget && scoutDuring == 3 && !over.Ok && !extra.Ok && s0.StaffList.Count == expect && s1.StaffList.Count == expect && expect == 126
                               && hcA.StaffIds.All(id => world.GetStaff(id)?.ClubId == hcA.Id) && (r0.scouts == 0 || hcA.ScoutLevel > 1) && hcA.ScoutLevel <= 5 && f0.All(f => f >= 1.0 && f <= GameConfig.Current.StaffTrainingMax) && StaffEffects.ScoutCapacity(world, hcA) == r0.scouts
                               && !world.Draft.Seats[0].StaffList.Select(world.GetStaff).Any(x => x == null);
                Console.WriteLine($"PERSONEL ADIMI (imzalardan sonra; açıldı={atStaff}): liste {s0.StaffList.Count}/{expect} kişi (ayrık={disjoint}, elit koç {Elite(s0, StaffRole.Coach)}/{Elite(s1, StaffRole.Coach)}, elit scout {Elite(s0, StaffRole.Scout)}/{Elite(s1, StaffRole.Scout)}); koltuk 0: personel bütçesi {Money.Format(hcA.StaffBudget)} → {r0.coaches} koç + {r0.scouts} scout, yıllık {Money.Format(r0.wages)} (bütçe yetmeyen {r0.rejected}); " +
                                  $"draft'ta scout seviyesi {scoutDuring:0.0}; listede olmayan: {over.Message}; gönderim sonrası: {extra.Message}; koltuk 1: {r1.coaches}+{r1.scouts} {Money.Format(r1.wages)}; scout seviyesi {hcA.ScoutLevel:0.0} / {hcB.ScoutLevel:0.0}, antrenman çarpanları {string.Join("/", f0.Select(f => f.ToString("0.00")))}, toparlanma ×{StaffEffects.RecoveryFactor(world, hcA):0.00}, sakatlık riski ×{StaffEffects.InjuryRiskFactor(world, hcA):0.00}, tedavi ×{StaffEffects.Treatment(world, hcA).rate:0.00} ({StaffEffects.Treatment(world, hcA).patients} sakat) → evre {world.Draft.Stage} → {(staffOk ? "OK" : "HATA")}");
            }
            Console.WriteLine($"Kadro 0: {hc0.PlayerIds.Count} oyuncu, transfer bütçesi {Money.Format(hc0.TransferBudget)}; reddedenler {hc0.RefusedPlayerIds.Count}");
            {   // DRAFT KAPANIŞI — FM: açılış bakiyesi = yönetimin sabit parası (GameConfig.StartCash; Start-up Funds, Cash), kalan transfer bütçesi kasaya girmez;
                // transfer bütçesi (sınır) = kalan (kuruluş − draft bonservisleri + draft kredisi) − draft'ta imzalananların ilk yıl maaşları; draft bonservisleri ve draft kredisi kasayı oynatmaz (Cash = false)
                var dep = hc0.Ledger.LastOrDefault(e => e.Kind == FinanceKind.StartFunds);
                long fees = -hc0.Ledger.Where(e => e.Kind == FinanceKind.StartUp).Sum(e => e.Amount), dloan = hc0.Ledger.Where(e => e.Kind == FinanceKind.LoanTaken && !e.Cash).Sum(e => e.Amount);
                long dwages = world.Draft.Transfers.Where(t => t.Seat == 0).Select(t => world.GetPlayer(t.PlayerId)).Where(p => p != null && p.ClubId == hc0.Id).Sum(p => p.Wage);
                long staffLeft = Math.Max(0, hc0.StaffBudget - StaffEffects.YearlyWages(world, hc0));   // personel bütçesi ayrı durur (Club.StaffBudget); kullanılmayanı transfer bütçesine yalnız kaydırıcıyla geçer
                long left = hc0.Budget.Transfer - fees + dloan;
                bool depOk = (GameConfig.Current.StartCash == 0 ? dep == null : dep != null && dep.Cash && dep.Amount == GameConfig.Current.StartCash) && dwages > 0 && hc0.TransferBudget == left - dwages
                             && hc0.Ledger.Where(e => e.Kind == FinanceKind.StartUp).All(e => !e.Cash) && hc0.Balance == hc0.Ledger.Where(e => e.Cash).Sum(e => e.Amount) && hc0.Balance == (dep?.Amount ?? 0);   // açılış parası 0 ise Start-up Funds satırı yazılmaz, kasa 0
                Console.WriteLine($"  draft kapanışı — açılış bakiyesi (yönetim) {Money.Format(dep?.Amount ?? 0)} = kasa {Money.Format(hc0.Balance)}; transfer bütçesi (sınır) = kuruluş {Money.Format(hc0.Budget.Transfer)} (personel bütçesinden kullanılmayan {Money.Format(staffLeft)} ayrı durur) − bonservis {Money.Format(fees)} + draft kredisi {Money.Format(dloan)} − ayrılmış maaş {Money.Format(dwages)} = {Money.Format(hc0.TransferBudget)} → {(depOk ? "OK" : "HATA")}");
            }
            {   // DEĞER ARALIĞI ve GİZLİ MAAŞ (draft kapandıktan sonra): kendi oyuncum tek değer, maaşı açık; başka kulübün / serbest oyuncunun değeri aralık — gerçek değer içinde, genişlik
                // menajerin oyuncudaki bilgi basamağının (Knowledge.ValueBand: none · poor · fair · good) en çok genişliğini (%ValueRangeInfoMaxPct + yuvarlama, en çok ≈ %20) aşmaz; basamak arttıkça aralık
                // öncekinin içinde daralır; aynı oyuncu her bakışta aynı aralık; maaşı gizli
                var vc = GameConfig.Current; var own = world.PlayersOf(hc0).First();
                var others = world.Players.Where(p => p.Value > 0 && p.ClubId != hc0.Id).ToList();
                var r0 = Knowledge.ValueRange(world, hc0, own);
                bool ownVal = r0.low == own.Value && r0.high == own.Value && Knowledge.WageKnown(world, hc0, own) && !Knowledge.ValueIsRange(world, hc0, own);
                int bad = 0; double wMin = 9, wMax = 0;
                foreach (var p in others)
                {
                    var (lo, hi) = Knowledge.ValueRange(world, hc0, p); double wd = (hi - lo) / (double)p.Value;
                    wMin = Math.Min(wMin, wd); wMax = Math.Max(wMax, wd);
                    int band = Knowledge.ValueBand(world, hc0, p); bool nested = true;
                    for (int b = 1; b < Knowledge.ValueBands; b++) { var r1 = Knowledge.RangeOf(world, p, b - 1); var r2 = Knowledge.RangeOf(world, p, b); if (r2.low < r1.low || r2.high > r1.high) nested = false; }
                    if (!(0 < lo && lo <= p.Value && p.Value <= hi && lo < hi) || wd > vc.ValueRangeInfoMaxPct[band] / 100.0 + 0.2 + 1e-9 || !nested || Knowledge.ValueRange(world, hc0, p) != (lo, hi) || Knowledge.WageKnown(world, hc0, p)) bad++;
                }
                var ex = others.OrderBy(p => Math.Abs(p.Value - 4_800_000)).First(); var exr = Knowledge.ValueRange(world, hc0, ex);
                bool vOk = ownVal && bad == 0;
                Console.WriteLine($"Değer aralığı (draft sonrası): kendi oyuncum {own.Name} {Money.Format(own.Value)} tek değer, maaşı açık; başkalarının {others.Count} oyuncusu aralıkta, genişlik %{100 * wMin:0}–%{100 * wMax:0} (ayar none %{vc.ValueRangeInfoMinPct[0]:0}–%{vc.ValueRangeInfoMaxPct[0]:0} … good %{vc.ValueRangeInfoMinPct[3]:0}–%{vc.ValueRangeInfoMaxPct[3]:0}), örnek {ex.Name} {Money.Format(ex.Value)} → {Money.Format(exr.low)} - {Money.Format(exr.high)}; maaşları gizli; hatalı {bad} → {(vOk ? "OK" : "HATA")}");
            }
            // TAKTİK KURULUMU: oyun başında üç yuva kurulmamış ("+"); MUST RESPOND "Set your tactics" yanıt bekleyenlerin ilki; kurulmadan Continue kilitli, yes/no ile kapanmaz;
            // kurulmamış yuvayı seçmek kurmaz; diziliş seçmek o dizilişle kurar ve mesajı kapatır; boş UNDO yuvayı yeniden "+" yapar
            {
                int tq0 = session.Inbox[0].FindIndex(m => m.ActionKey == GameSession.AskTactics), firstResp = session.Inbox[0].FindIndex(m => m.RequiresResponse);
                bool allBlank = world.Clubs.Where(c => c.IsHuman).All(c => c.Tactics.All(t => t.Lineup == null));
                var tcBlocked = session.Execute(new ContinueCommand { Seat = 0 });
                var tcReply = session.Execute(new InboxReplyCommand { Seat = 0, MessageIndex = tq0, Yes = true });
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.Select, Slot = 2 });
                bool selBlank = hc0.ActiveTactic == 2 && hc0.Tactics[2].Lineup == null;
                var tcUndo = session.Execute(new LineupCommand { Seat = 0, Op = LineupOp.Restore, Slot = "" });
                bool undoBlank = tcUndo.Ok && hc0.Tactics[2].Lineup == null;
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.Select, Slot = 1 });
                var tcForm = session.Execute(new LineupCommand { Seat = 0, Op = LineupOp.SetFormation, Formation = "4-4-2" });
                var t1 = hc0.Tactics[1].Lineup;
                bool made = tcForm.Ok && t1 != null && t1.FormationName == "4-4-2" && t1.StarterCount == 11 && hc0.Tactics[0].Lineup == null && hc0.Tactics[2].Lineup == null;
                bool closed = tq0 >= 0 && !session.Inbox[0][tq0].Pending;
                var after = session.Execute(new ContinueCommand { Seat = 0 });
                SetTacticsIfAsked(session, world, 1);
                bool tOk = tq0 >= 0 && tq0 == firstResp && allBlank && !tcBlocked.Ok && tcBlocked.Message.Contains("tactics") && !tcReply.Ok && selBlank && undoBlank && made && closed
                           && after.Message?.Contains("tactics") != true && GameSession.TacticCreated(world.GetHumanClub(1));
                Console.WriteLine($"Taktik kurulumu: mesaj {tq0 + 1}. (ilk yanıt bekleyen {firstResp + 1}.) · yuvalar boş={allBlank} · Continue ok={tcBlocked.Ok} ({tcBlocked.Message}) · yes: {tcReply.Message} · boş yuva seçimi kurmadı={selBlank} · boş UNDO={undoBlank} · 4-4-2 → yuva 2 {t1?.FormationName} {t1?.StarterCount} kişi, öbürleri boş={made} · mesaj kapandı={closed} · sonra Continue: {after.Message} → {(tOk ? "OK" : "HATA")}");
            }
            // KOMBİNE: draft kapanınca insan kulübüne MUST RESPOND (fiyat teyidi + indirim); yanıtsız Continue kilitli; indirim sınırı; satış → bölüm bölüm adet, gelir = Σ adet × indirimli fiyat × ev lig maçı,
            // defterde Season Tickets satırı, soru kapanır, tablo mesajı; yapay zekâ kulüpleri hemen satmış; ilk lig ev maçında kombineli koltuk baştan dolu, bilet geliri yalnız kalan koltuklardan
            {
                var hc1 = world.GetHumanClub(1); var cfg0 = GameConfig.Current;
                int sq0 = session.Inbox[0].FindIndex(m => m.Pending && m.ActionKey == GameSession.AskSeasonTickets);
                var sBlocked = session.Execute(new ContinueCommand { Seat = 0 });
                var sBad = session.Execute(new SeasonTicketCommand { Seat = 0, DiscountPct = cfg0.SeasonTicketDiscountMax + 5 });
                long cash0 = hc0.Balance, tb0 = hc0.TransferBudget; int ledger0 = hc0.Ledger.Count; int inbox0 = session.Inbox[0].Count;   // kombine geliri genel bakiyeye (transfer bütçesi değişmez)
                var sPrev = SeasonTickets.Preview(world, hc0, 20);
                var sOk = session.Execute(new SeasonTicketCommand { Seat = 0, DiscountPct = 20 });
                var sTwice = session.Execute(new SeasonTicketCommand { Seat = 0, DiscountPct = 10 });
                var st0 = hc0.Stadium; int sold = st0.Sections.Sum(x => x.SeasonTickets); long rev = st0.Sections.Sum(x => (long)x.SeasonTickets * SeasonTickets.PricePerMatch(x, 20) * SeasonTickets.HomeMatches(world));
                double S0 = SeasonTickets.Score(hc0);
                bool bounds = st0.Sections.All(x => { double lo = cfg0.SeasonTicketShareMin[0] + (cfg0.SeasonTicketShareMin[1] - cfg0.SeasonTicketShareMin[0]) * S0, hi = cfg0.SeasonTicketShareMax[0] + (cfg0.SeasonTicketShareMax[1] - cfg0.SeasonTicketShareMax[0]) * S0;
                    double pf = Attendance.PriceFactor((double)SeasonTickets.PricePerMatch(x, 20) / x.BasePrice, S0); double share = (double)x.SeasonTickets / x.Capacity; return share >= lo * pf - 0.005 && share <= Math.Min(cfg0.SeasonTicketMaxShare, hi * pf) + 0.005; });
                var row = hc0.Ledger.LastOrDefault(e => e.Kind == FinanceKind.SeasonTickets); var msg = session.Inbox[0].LastOrDefault(m => m.Title.StartsWith("Season tickets:"));
                var firstHome = world.Fixture.Matches.Where(m => m.HomeClubId == hc0.Id).OrderBy(m => m.Date).First();
                var (expAtt, expGate) = Attendance.Expected(world, firstHome); var perS = Attendance.PerSection(world, firstHome, st0);
                bool reserved = perS.Select((a, i) => a >= st0.Sections[i].SeasonTickets).All(x => x) && expAtt >= sold && expGate == perS.Select((a, i) => (long)(a - st0.Sections[i].SeasonTickets) * st0.Sections[i].Price).Sum();
                int aiSold = world.SuperLigClubs.Count(c => !c.IsHuman && c.SeasonTicketSeason == world.Calendar.Season && c.SeasonTicketsSold > 0), aiN = world.SuperLigClubs.Count(c => !c.IsHuman);
                bool stOk = sq0 >= 0 && !sBlocked.Ok && !sBad.Ok && sOk.Ok && !sTwice.Ok && sold > 0 && sold == hc0.SeasonTicketsSold && rev == hc0.SeasonTicketRevenue && hc0.Balance == cash0 + rev && hc0.TransferBudget == tb0 && row != null && row.Amount == rev && row.Cash
                    && bounds && !session.Inbox[0][sq0].Pending && msg != null && msg.Body.Contains("| Total |") && session.Execute(new ContinueCommand { Seat = 0 }).Message?.Contains("Season tickets") != true
                    && reserved && aiSold == aiN && hc1.SeasonTicketSeason != world.Calendar.Season && sPrev.Sold > 0 && Math.Abs(sPrev.Sold - sold) < 0.25 * sold;
                Console.WriteLine($"Kombine: soru var={sq0 >= 0} · yanıtsız Continue ok={sBlocked.Ok} ({sBlocked.Message}) · %{cfg0.SeasonTicketDiscountMax + 5}: {sBad.Message} · %20: {sOk.Message} · ikinci satış ok={sTwice.Ok}; {sold:N0} adet (beklenen {sPrev.Sold:N0}; puan {S0:0.00}), aralık içinde={bounds}, gelir {Money.Format(rev)} = defter {Money.Format(row?.Amount ?? 0)}, genel bakiye +{Money.Format(hc0.Balance - cash0)} (transfer bütçesi değişmedi={hc0.TransferBudget == tb0}); tablo mesajı={msg != null}; ilk ev maçı beklenen {expAtt:N0} seyirci (kombine {sold:N0}), maç bileti {Money.Format(expGate)}, kombineli koltuklar dolu={reserved}; yapay zekâ sattı {aiSold}/{aiN}; koltuk 1 bekliyor={hc1.SeasonTicketSeason != world.Calendar.Season} → {(stOk ? "OK" : "HATA")}");
                Console.WriteLine("  " + string.Join(" · ", st0.Sections.Select(x => $"{x.Code} {x.SeasonTickets:N0}/{x.Capacity:N0} €{SeasonTickets.PricePerMatch(x, 20)}")));
                if (!session.Inbox[0].Any(m => m.Pending && m.ActionKey == GameSession.AskSeasonTickets)) { }   // koltuk 1 Cont içinde satar
            }
            // SEZON ÖNCESİ SORUSU: yanıt gelmeden Continue reddedilir; koltuk 0 YES (yardımcı antrenör hazırlık maçlarını ayarlar), koltuk 1 NO
            {
                int q0 = session.Inbox[0].FindIndex(m => m.Pending && m.ActionKey == GameSession.AskAssistantFriendlies), qq1 = session.Inbox[1].FindIndex(m => m.Pending && m.ActionKey == GameSession.AskAssistantFriendlies);
                var blocked = session.Execute(new ContinueCommand { Seat = 0 });
                var yes = session.Execute(new InboxReplyCommand { Seat = 0, MessageIndex = q0, Yes = true });
                var no = session.Execute(new InboxReplyCommand { Seat = 1, MessageIndex = qq1, Yes = false });
                var again = session.Execute(new InboxReplyCommand { Seat = 0, MessageIndex = q0, Yes = false });
                var pre = world.Friendlies.Where(m => m.HomeClubId == hc0.Id || m.AwayClubId == hc0.Id).ToList();
                Console.WriteLine($"Sezon öncesi sorusu: soru var={q0 >= 0}/{qq1 >= 0} · yanıtsız Continue ok={blocked.Ok} ({blocked.Message}) · YES: {yes.Message} · NO: {no.Message} · ikinci yanıt ok={again.Ok}");
                // HAFTALIK ANTRENMAN: ilk gün takvim boş → mesaj (MUST RESPOND) + Continue kilidi; hafta doldurulunca mesaj kapanır, gün ilerler
                int tq = session.Inbox[0].FindIndex(m => m.ActionKey == GameSession.AskTrainingWeek);
                bool tPending = tq >= 0 && session.Inbox[0][tq].Pending;
                var tBlocked = session.Execute(new ContinueCommand { Seat = 0 });
                var tReply = session.Execute(new InboxReplyCommand { Seat = 0, MessageIndex = tq, Yes = true });
                bool wasEmpty = !hc0.Training.IsSet(world.Calendar.DayIndex);
                FillTrainingWeek(session, world, 0);
                Console.WriteLine($"Haftalık antrenman: mesaj var={tq >= 0} (bekliyor={tPending}) · boş takvimle Continue ok={tBlocked.Ok} ({tBlocked.Message}) · yes/no ile kapanmaz: {tReply.Message} · ilk gün boştu={wasEmpty} · hafta dolduruldu → dolu={session.TrainingWeekFilled(hc0)}, mesaj kapandı={(tq >= 0 && !session.Inbox[0][tq].Pending)}");
                Console.WriteLine($"  yardımcı antrenör: {pre.Count} hazırlık maçı → " + string.Join(" · ", pre.Select(m => $"{m.Date:dd.MM} {(m.HomeClubId == hc0.Id ? "v" : "at")} {world.GetClub(m.HomeClubId == hc0.Id ? m.AwayClubId : m.HomeClubId).Name} ({world.GetClub(m.HomeClubId == hc0.Id ? m.AwayClubId : m.HomeClubId).Best11(world):0})")) + $"; bekleyen yanıt={session.PendingResponse(0)}/{session.PendingResponse(1)}");
            }
            // OYUNCU SATIŞI: transfer listesi (fiyatsız), yapay zekâ kulübünün teklifi (TransferBid; satıcıya yanıt zorunlu soru — yanıtsız Continue kilitli), RET → o kulüp 21 gün gelmez;
            // ikinci kulübe tavanın çok üstünde KARŞI TEKLİF → kulüp yükseltir (maliyeti açılışın üstünde, tavanın altında), tavanı aşmayan karşı teklif → KABUL → bonservis anlaşması: oyuncu sözleşme görüşmesine gider, görüşme bitince satan menajere onay sorusu (ACCEPT / DELAY / CANCEL) — ACCEPT → pencere kapalı: 1 Ocak'ta gider;
            // açılış istenen fiyatı ve tavanı aşmaz, alıcı uyumu (OVR − Best11) aralıkta; başkasının oyuncusu listelenemez / önerilemez; kulüplere önerme 30 günde bir. Satışın tamamlanması tam testte (pencere açılışı).
            {
                var cfgS = GameConfig.Current; double keepPct = cfgS.SaleOfferDailyPct; var keepClubs = cfgS.SaleInterestClubs; var keepLead = cfgS.SaleInterestLeadDays; var keepFade = cfgS.SaleInterestFadePct; cfgS.SaleOfferDailyPct = 100; cfgS.SaleInterestClubs = new[] { 8, 8 }; cfgS.SaleInterestLeadDays = new[] { 0, 0 }; cfgS.SaleInterestFadePct = new[] { 0.0, 0.0 };   // denemede her gün teklif, geniş ilgi listesi, ilgi süresi 0 (ilgi doğduğu gün teklife döner), ilgi sönmez
                var keepTalks = cfgS.SaleTalksDays; var keepFail = cfgS.SaleTalksFailPct; cfgS.SaleTalksDays = new[] { 1, 1 }; cfgS.SaleTalksFailPct = new[] { 0.0, 0.0 };   // denemede sözleşme görüşmesi 1 gün, hep anlaşır
                var sellP = world.PlayersOf(hc0).Where(p => !p.IsGoalkeeper).OrderBy(p => p.Value).First(p => p.Value >= 1_000_000);
                var foreign = world.Players.First(p => p.ClubId.HasValue && !world.GetClub(p.ClubId.Value).IsHuman);
                var lBad = session.Execute(new TransferListCommand { Seat = 0, PlayerId = foreign.Id, Listed = true });
                var lOk = session.Execute(new TransferListCommand { Seat = 0, PlayerId = sellP.Id, Listed = true, AskingPrice = 0 });
                long ask0 = sellP.AskingPrice;
                // koltuk 0 bir gün ilerler; yanıt bekleyen öteki yapay zekâ teklifleri (denenen dışında) reddedilir
                void Day0(int keepBid) { foreach (var ob in session.IncomingBids(0).Where(x => x.AiBuyer && x.Id != keepBid).ToList()) session.Execute(new TransferBidRespondCommand { Seat = 0, BidId = ob.Id, Action = 2 }); Cont(session, world, 1); FillTrainingWeek(session, world, 0); session.Execute(new ContinueCommand { Seat = 0 }); }
                Day0(0);   // bir gün: teklif gelir
                var sb1 = world.Bids.LastOrDefault(x => x.AiBuyer && x.PlayerId == sellP.Id && x.Status == BidStatus.Sent);
                bool asked1 = sb1 != null && session.Inbox[0].Any(m => m.Pending && m.ActionKey == GameSession.AskBid + sb1.Id);
                var buyer1 = sb1 != null ? world.GetClub(sb1.BuyerClubId) : null; double fit1 = buyer1 != null ? sellP.Ovr - buyer1.Best11(world) : 99;
                long open1 = sb1 != null ? TransferAi.CostOf(world, sb1, sellP, sb1.Offer) : 0;
                bool openOk = sb1 != null && open1 > 0 && open1 <= sb1.Ceiling + 100_000 && ask0 == 0;   // fiyatsız liste: açılış yalnız tavanla sınırlı
                var oBlocked = session.Execute(new ContinueCommand { Seat = 0 });
                var no = sb1 != null ? session.Execute(new TransferBidRespondCommand { Seat = 0, BidId = sb1.Id, Action = 2 }) : CommandResult.Fail("teklif yok");
                bool rejected = sb1 != null && sb1.Status == BidStatus.Rejected && !session.Inbox[0].Any(m => m.Pending && m.ActionKey == GameSession.AskBid + sb1.Id);
                // ikinci kulüp (reddedilen 21 gün gelmez): tavanın çok üstünde karşı teklif → yükseltme; tavanı aşmayan karşı teklif → kabul
                TransferBid sb2 = null; int guardS = 0;
                while (sb2 == null && guardS++ < 5) { Day0(0); sb2 = world.Bids.LastOrDefault(x => x.AiBuyer && x.PlayerId == sellP.Id && x.Status == BidStatus.Sent); }
                bool differentBuyer = sb1 != null && sb2 != null && sb1.BuyerClubId != sb2.BuyerClubId;
                long open2 = sb2 != null ? TransferAi.CostOf(world, sb2, sellP, sb2.Offer) : 0; long raised = 0; bool raiseOk = false, final2 = false;
                var high = sb2 != null ? session.Execute(new TransferBidRespondCommand { Seat = 0, BidId = sb2.Id, Action = 3, Terms = new BidTerms { Fee = Money.RoundOffer(sb2.Ceiling * 2) } }) : CommandResult.Fail("teklif yok");
                bool countered = sb2 != null && sb2.Status == BidStatus.Countered && sb2.ReplyOn.HasValue;
                for (int g = 0; sb2 != null && sb2.Status == BidStatus.Countered && g <= GameConfig.Current.SaleReplyDays[1]; g++) Day0(sb2.Id);   // yanıt en geç SaleReplyDays üst ucunda
                if (sb2 != null && sb2.Status == BidStatus.Sent) { raised = TransferAi.CostOf(world, sb2, sellP, sb2.Offer); final2 = sb2.Final; raiseOk = sb2.Round == 2 && raised <= sb2.Ceiling && (raised > open2 || sb2.Ceiling - open2 < 100_000); }
                long fair = sb2 != null ? Math.Max(100_000, sb2.Ceiling / 100_000 * 100_000) : 0;
                var low = sb2 == null ? CommandResult.Fail("teklif yok") : final2 ? session.Execute(new TransferBidRespondCommand { Seat = 0, BidId = sb2.Id, Action = 1 })
                                                                              : session.Execute(new TransferBidRespondCommand { Seat = 0, BidId = sb2.Id, Action = 3, Terms = new BidTerms { Fee = fair } });
                for (int g = 0; sb2 != null && sb2.Status == BidStatus.Countered && g <= GameConfig.Current.SaleReplyDays[1]; g++) Day0(sb2.Id);   // yanıt en geç SaleReplyDays üst ucunda
                var dS2 = sb2 != null ? world.Deals.LastOrDefault(d => d.Sale && d.BidId == sb2.Id) : null;
                // bonservis anlaşması: oyuncu gitmez — alıcı kulüple sözleşme görüşmesinde (gidiş günü yazılmadı, erteleme hakkı 2–3); soru gelmeden onay reddedilir
                bool inTalks = sb2 != null && sb2.Status == BidStatus.Accepted && dS2 != null && dS2.SaleInTalks && !dS2.CompletesOn.HasValue && dS2.ConfirmOn.HasValue && dS2.DelaysLeft >= 2 && dS2.DelaysLeft <= 3 && sellP.ClubId == hc0.Id
                               && (final2 || sb2.Agreed.Fee == fair) && dS2.Fee == sb2.Agreed.Fee && world.Leaving(sellP) == null;
                var earlyConfirm = session.Execute(new TransferConfirmCommand { Seat = 0, PlayerId = sellP.Id, Action = 1 });
                var relist = session.Execute(new TransferListCommand { Seat = 0, PlayerId = sellP.Id, Listed = false });   // bonservisi anlaşılmış satışta değişmez
                // SATIŞIN ONAYI: görüşme günü dolunca oyuncu anlaşır, satan menajere yanıt zorunlu soru (gün ilerlemez); ACCEPT → gidiş pencere açılışında (1 Ocak), Trn
                for (int g = 0; dS2 != null && !session.SaleConfirmDue(dS2) && dS2.Status == DealStatus.Agreed && g < 3; g++) Day0(0);
                bool asked2 = dS2 != null && dS2.SaleAwaitingConfirm && session.Inbox[0].Any(m => m.Pending && m.ActionKey == GameSession.AskConfirm + dS2.Id);
                var cBlocked = session.Execute(new ContinueCommand { Seat = 0 });
                var confirmS = session.Execute(new TransferConfirmCommand { Seat = 0, PlayerId = sellP.Id, Action = 1 });
                bool confirmed = dS2 != null && dS2.Status == DealStatus.Agreed && dS2.Confirmed && dS2.CompletesOn.HasValue && dS2.CompletesOn.Value.Month == 1 && dS2.CompletesOn.Value.Day == 1 && sellP.ClubId == hc0.Id
                                 && world.Leaving(sellP) == dS2 && !session.Inbox[0].Any(m => m.Pending && m.ActionKey == GameSession.AskConfirm + dS2.Id);
                bool agreed = inTalks && !earlyConfirm.Ok && asked2 && !cBlocked.Ok && confirmS.Ok && confirmed;
                // KULÜPLERE ÖNERME: kendi oyuncusu (fiyat boş = piyasa değeri), başkasının oyuncusu red, 30 gün dolmadan yeniden red, satışı anlaşılmış oyuncu red
                var otcP = world.PlayersOf(hc0).First(x => x.Id != sellP.Id && !x.IsGoalkeeper);
                var o1 = session.Execute(new OfferToClubsCommand { Seat = 0, PlayerId = otcP.Id }); bool otcSet = otcP.OfferedOn.HasValue && otcP.OfferPrice == otcP.Value && session.OfferPending(otcP);
                var o2 = session.Execute(new OfferToClubsCommand { Seat = 0, PlayerId = otcP.Id });
                var o3 = session.Execute(new OfferToClubsCommand { Seat = 0, PlayerId = foreign.Id });
                var o4 = session.Execute(new OfferToClubsCommand { Seat = 0, PlayerId = sellP.Id });
                bool otcOk = o1.Ok && otcSet && !o2.Ok && !o3.Ok && !o4.Ok;
                foreach (var ob in session.IncomingBids(0).Where(x => x.AiBuyer).ToList()) session.Execute(new TransferBidRespondCommand { Seat = 0, BidId = ob.Id, Action = 2 });
                cfgS.SaleOfferDailyPct = keepPct; cfgS.SaleInterestClubs = keepClubs; cfgS.SaleInterestLeadDays = keepLead; cfgS.SaleInterestFadePct = keepFade; cfgS.SaleTalksDays = keepTalks; cfgS.SaleTalksFailPct = keepFail;
                foreach (var rb in world.Bids.Where(x => x.Returning)) rb.ReplyOn = null;   // denemede reddedilen kulüpler geri dönmesin (sonraki bölümlerde yanıt zorunlu soru açmasın)
                bool saleOk = !lBad.Ok && lOk.Ok && ask0 == 0 && sb1 != null && asked1 && !oBlocked.Ok && no.Ok && rejected && fit1 >= cfgS.SaleFitLow && fit1 <= cfgS.SaleFitHigh && openOk && sb2 != null && differentBuyer
                              && high.Ok && countered && raiseOk && low.Ok && agreed && !relist.Ok && otcOk;
                {   // KİRALIK LİSTESİ (TransferListCommand Loan = true): işaret açılır / kapanır, başkasının oyuncusunda red; INF rozeti Loa (arayüz), kayıt v70
                    var loanP = world.PlayersOf(hc0).First(x => x.Id != sellP.Id);
                    var l1 = session.Execute(new TransferListCommand { Seat = 0, PlayerId = loanP.Id, Listed = true, Loan = true }); bool on = loanP.LoanListed;
                    var l2 = session.Execute(new TransferListCommand { Seat = 0, PlayerId = foreign.Id, Listed = true, Loan = true });
                    var l3 = session.Execute(new TransferListCommand { Seat = 0, PlayerId = loanP.Id, Listed = false, Loan = true }); bool off = !loanP.LoanListed;
                    var l4 = session.Execute(new TransferListCommand { Seat = 0, PlayerId = loanP.Id, Listed = true, Loan = true });   // kayıt testi için açık kalır
                    Console.WriteLine($"  kiralık listesi: {loanP.Name} aç ({l1.Message}) açık={on} · başkasının oyuncusu ok={l2.Ok} · kapat ({l3.Message}) kapalı={off} · yeniden açık={loanP.LoanListed} → {(l1.Ok && on && !l2.Ok && l3.Ok && off && l4.Ok && loanP.LoanListed ? "OK" : "HATA")}");
                }
                Console.WriteLine($"Oyuncu satışı: {sellP.Name} (değer {Money.Format(sellP.Value)}, OVR {sellP.Ovr}) listede ({lOk.Message}); başkasının oyuncusu ok={lBad.Ok} · teklif 1: {buyer1?.Name} {(sb1 != null ? TransferAi.Describe(sb1.Offer) : "-")} (maliyet {Money.Format(open1)}, tavan {Money.Format(sb1?.Ceiling ?? 0)}, uyum {fit1:+0.0;-0.0}), soru={asked1}, yanıtsız Continue ok={oBlocked.Ok}, RET → kapandı={rejected} · teklif 2: {(sb2 != null ? world.GetClub(sb2.BuyerClubId)?.Name : "-")} açılış {Money.Format(open2)} tavan {Money.Format(sb2?.Ceiling ?? 0)} ({guardS} gün), yüksek karşı teklif ({high.Message}) → yükseltme {Money.Format(raised)}{(final2 ? " [son]" : "")} ok={raiseOk}, {(final2 ? "kabul" : "karşı teklif " + Money.Format(fair))} ({low.Message}) → sözleşme görüşmesinde={inTalks}, soru gelmeden onay ok={earlyConfirm.Ok}, onay sorusu={asked2}, yanıtsız Continue ok={cBlocked.Ok}, ACCEPT ({confirmS.Message}) → gidiş {dS2?.CompletesOn:dd.MM.yyyy} onaylandı={confirmed}, farklı kulüp={differentBuyer}; anlaşmadan sonra liste değişmez={!relist.Ok} · kulüplere önerme: {o1.Message} / yeniden ok={o2.Ok} ({o2.Message}) / başkasının ok={o3.Ok} / satılmış ok={o4.Ok} → {(saleOk ? "OK" : "HATA")}");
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
                Console.WriteLine($"Sözleşme: {own.Name} maaş {Money.Format(own.Wage)} p/a = {Money.Format(ContractTerms.Weekly(own.Wage))} p/w · kalan {ContractTerms.MonthsLeftText(own, world.Calendar.Today)} · başlangıç {ContractTerms.Started(world, own):dd.MM.yyyy} · bitiş {ContractTerms.Expires(own):dd.MM.yyyy} · maaş payı %{100 * ContractTerms.WageShare(world, own):0.0}; yapay zekâ oyuncularında bitiş yılı dağılımı " + string.Join(", ", ai.GroupBy(p => p.ContractUntil).OrderBy(g => g.Key).Select(g => $"{g.Key}: {g.Count()}")));
            }
            // SÖZLEŞME TEKLİFİ KOMUTU (ContractOfferCommand): kodek gidiş-dönüşü; kendi oyuncusuna ve kulüple anlaşılmamış oyuncuya sözleşme teklifi reddedilir
            // (kulübe teklif, sözleşme görüşmesi ve imza akışı ayrı denemelerle ölçülür — tasarım §9)
            {
                var t = world.Players.Where(p => p.ClubId.HasValue && !world.GetClub(p.ClubId.Value).IsHuman && world.GetClub(p.ClubId.Value).InSuperLig).OrderBy(p => p.Value).First(p => p.Value >= 2_000_000);
                var terms = new ContractOffer { Wage = 1_200_000, Years = 4, SigningFee = 250_000, AgentFee = 120_000 };
                terms.Items.Add(new ContractItem { Kind = ContractItemKind.AppearanceFee, Amount = 15_000 });
                terms.Items.Add(new ContractItem { Kind = ContractItemKind.WageAfterGames, Amount = 1_500_000, N = 20 });
                var rt = (ContractOfferCommand)SuperLig.Core.Net.CommandCodec.Decode(SuperLig.Core.Net.CommandCodec.Encode(new ContractOfferCommand { Seat = 1, PlayerId = t.Id, Terms = terms }));
                var rtA = (ContractOfferCommand)SuperLig.Core.Net.CommandCodec.Decode(SuperLig.Core.Net.CommandCodec.Encode(new ContractOfferCommand { Seat = 1, PlayerId = t.Id, AcceptCounter = true }));
                var rt2 = SuperLig.Core.Net.CommandCodec.Decode(SuperLig.Core.Net.CommandCodec.Encode(new TransferWithdrawCommand { Seat = 1, PlayerId = t.Id })) as TransferWithdrawCommand;
                bool codecOk = rt.Seat == 1 && rt.PlayerId == t.Id && rt.Terms != null && rt.Terms.Wage == 1_200_000 && rt.Terms.Years == 4 && rt.Terms.SigningFee == 250_000
                    && rt.Terms.AgentFee == 120_000 && rt.Terms.Items.Count == 2 && rt.Terms.Items[0].Kind == ContractItemKind.AppearanceFee && rt.Terms.Items[0].Amount == 15_000
                    && rt.Terms.Items[1].Kind == ContractItemKind.WageAfterGames && rt.Terms.Items[1].Amount == 1_500_000 && rt.Terms.Items[1].N == 20
                    && rtA.AcceptCounter && rtA.Terms == null && rt2 != null && rt2.PlayerId == t.Id && rt2.Seat == 1;
                var own0 = session.Execute(new ContractOfferCommand { Seat = 0, PlayerId = world.PlayersOf(hc0).First().Id });
                var noFee = session.Execute(new ContractOfferCommand { Seat = 0, PlayerId = t.Id, Terms = terms });
                Console.WriteLine($"Sözleşme teklifi komutu ({t.Name}): kendi oyuncusu ok={own0.Ok} ({own0.Message}) · kulüple anlaşmadan ok={noFee.Ok} ({noFee.Message})");
                Console.WriteLine((!own0.Ok && !noFee.Ok && codecOk) ? "  sözleşme teklifi: OK (komut kodeği OK)" : $"  sözleşme teklifi: HATA (kodek {codecOk})");
            }
            // MEVKİ AŞİNALIĞI: yerdeki yıldız = OvrAt(mevki) − ceza (ana 0 · ikincil 2 · komşu 6 · uzak 12)
            {
                var samples = new[] { world.PlayersOf(hc0).FirstOrDefault(p => p.Position == Position.CB), world.PlayersOf(hc0).FirstOrDefault(p => p.Position == Position.ST), world.PlayersOf(hc0).FirstOrDefault(p => p.Position == Position.RB) }.Where(p => p != null).ToList();
                foreach (var p in samples)
                    Console.WriteLine($"Mevki aşinalığı: {p.Name} ({PositionFormat.Fm(p.Position, p.AltPositions)}, CA {p.CurrentStars:0.0}★) → " + string.Join(" · ", new[] { Position.CB, Position.LB, Position.CDM, Position.CM, Position.RW, Position.ST }.Select(pos => $"{PositionFormat.Fm(pos, Array.Empty<Position>())} {PositionFit.StarsAt(p, pos):0.0}★ ({PositionFit.Label(PositionFit.FamiliarityAt(p, pos)).ToLowerInvariant()}, OVR {p.OvrAt(pos)}→{PositionFit.OvrAt(p, pos)})")));
                // Kanat bek (WB L/R): puan FM27'nin WBL / WBR puanı (PositionFit.WingBackRating); verisi olmayan oyuncuda türetilir (0,6 × bek + 0,4 × kanat orta saha)
                var wbSamples = new[] { world.Players.FirstOrDefault(p => p.Position == Position.RB && p.PosRating(Position.RM) >= 15), world.Players.FirstOrDefault(p => p.Position == Position.RB && p.PosRating(Position.RM) < 5), world.Players.FirstOrDefault(p => p.Position == Position.RM && p.PosRating(Position.RB) < 5) }.Where(p => p != null).ToList();
                foreach (var p in wbSamples)
                    Console.WriteLine($"Kanat bek: {p.Name} ({PositionFormat.Fm(p.Position, p.AltPositions)}; D (R) {p.PosRating(Position.RB)}, M (R) {p.PosRating(Position.RM)}) → WB (R) {PositionFit.WingBackRating(p, true)} {PositionFit.Label(PositionFit.Of(PositionFit.WingBackRating(p, true))).ToLowerInvariant()} {PositionFit.WingBackStars(p, true):0.0}★ (yer WBR {PositionFit.StarsAtSlot(p, "WBR"):0.0}★, {PositionFit.Label(PositionFit.FamiliarityAtSlot(p, "WBR")).ToLowerInvariant()}) · WB (L) {PositionFit.WingBackRating(p, false)}");
                // Kanat tutarlılığı: ek kanat mevkileri oyuncunun kendi kanadında (orta oyuncuda ayağına göre); kuralı çiğneyen 0 olmalı
                int sideBad = world.Players.Count(p => !p.IsGoalkeeper && !PositionRatingGen.SideConsistent(p));
                foreach (var p in world.Players.Where(p => !p.IsGoalkeeper && !PositionRatingGen.SideConsistent(p)).Take(6)) Console.WriteLine($"  kanat kuralı: {p.Name} ({p.Position}, {(p.PreferredFoot == Foot.Left ? "sol" : "sağ")}): {PositionRatingGen.ToCsv(p)}");
                var dr = world.Players.FirstOrDefault(p => p.Name.Contains("Driussi")) ?? world.Players.First(p => p.Position == Position.CM && p.AltPositions.Contains(Position.CAM));
                Console.WriteLine($"Kanat tutarlılığı: kuralı çiğneyen {sideBad} oyuncu · {dr.Name} ({(dr.PreferredFoot == Foot.Left ? "sol" : "sağ")} ayak): {PositionRatingGen.ToCsv(dr)}");
                // Harita bitişikliği: oynanan mevkiler krokide bitişik bölge (ana mevkiden yan yana / alt alta hücrelerle ulaşılır; aynalar sayılır) — kopuk küme 0 olmalı; EA ikincili uzaksa köprü (ST + CM → CAM)
                bool MapConnected(Player p)
                {
                    var present = new System.Collections.Generic.HashSet<Position>(p.PositionRatings.Keys.Where(k => k != Position.GK).Select(k => k == Position.CF ? Position.ST : k));
                    var seen = new System.Collections.Generic.HashSet<Position> { p.Position == Position.CF ? Position.ST : p.Position }; var q = new System.Collections.Generic.Queue<Position>(seen);
                    while (q.Count > 0) { var x = q.Dequeue(); foreach (var y in PositionFit.MapNeighboursOf(x)) if (present.Contains(y) && seen.Add(y)) q.Enqueue(y); }
                    return seen.Count == present.Count;
                }
                int mapBad = world.Players.Count(p => !p.IsGoalkeeper && !MapConnected(p));
                var bridgeEx = world.Players.FirstOrDefault(p => p.Position == Position.ST && p.PosRating(Position.CM) >= 15 && p.PosRating(Position.CAM) >= 5 && p.PosRating(Position.CAM) < 15);
                var cntDist = world.Players.Where(p => !p.IsGoalkeeper).GroupBy(p => Math.Min(7, p.PositionRatings.Count)).OrderBy(g => g.Key).Select(g => $"{g.Key}: %{100.0 * g.Count() / world.Players.Count(x => !x.IsGoalkeeper):0}");
                Console.WriteLine($"Harita bitişikliği: kopuk {mapBad} oyuncu · mevki sayısı {string.Join(" · ", cntDist)}" + (bridgeEx != null ? $" · köprü örneği {bridgeEx.Name}: {PositionRatingGen.ToCsv(bridgeEx)}" : "") + $" → {(mapBad == 0 && sideBad == 0 ? "OK" : "HATA")}");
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
            // Sezon bilgi modeli: scout listesi (draft'ta sunulan liste) derecesiyle, diğer herkes none
            var scoutedLabels = hc0.ScoutedPlayerIds.Select(id => Knowledge.InfoLabel(world, hc0, world.GetPlayer(id))).GroupBy(l => l).ToDictionary(g => g.Key, g => g.Count());
            var othersLabels = world.Players.Where(p => !hc0.ScoutedPlayerIds.Contains(p.Id) && p.ClubId != hc0.Id).Select(p => Knowledge.InfoLabel(world, hc0, p)).GroupBy(l => l).ToDictionary(g => g.Key, g => g.Count());
            Console.WriteLine($"Scout listesi ({hc0.ScoutedPlayerIds.Count}): " + string.Join(", ", scoutedLabels.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value}")) + "  ·  liste dışı: " + string.Join(", ", othersLabels.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value}")));
            Console.WriteLine($"Takvim: {world.Calendar.Today:dd.MM.yyyy}; ilk maç {settings.FirstMatchDay:dd.MM.yyyy}");
            // Değer çeşitliliği: aynı değerde en çok kaç oyuncu var (TM kaba basamakları + esneme payı sonrası)
            var valGroups = world.Players.GroupBy(p => p.Value).OrderByDescending(g => g.Count()).Take(3).ToList();
            Console.WriteLine($"Değer çeşitliliği: {world.Players.Select(p => p.Value).Distinct().Count()} farklı değer / {world.Players.Count} oyuncu; en kalabalık: " + string.Join(", ", valGroups.Select(g => $"{Money.Format(g.Key)} × {g.Count()}")) + "; örnek: " + string.Join(", ", world.Players.Where(p => p.Value >= 1_300_000 && p.Value <= 1_700_000).Take(8).Select(p => Money.Format(p.Value))));
            // Scout görevi: liste dışı üç oyuncu — 1 hafta (bir basamak), 1 hafta + 1 hafta (iki basamak → good), tam rapor (none ~60 ± 7 gün); günler ilerleyince rapor
            var targets = world.Players.Where(p => p.ClubId.HasValue && !hc0.ScoutedPlayerIds.Contains(p.Id) && p.ClubId != hc0.Id && world.GetClub(p.ClubId.Value).InSuperLig).OrderByDescending(p => p.Value).Take(3).ToList();
            foreach (var (t, mode) in new[] { (targets[0], ScoutMode.Week), (targets[1], ScoutMode.Week), (targets[2], ScoutMode.Full) })
            {
                var r = session.Execute(new ScoutPlayerCommand { Seat = 0, PlayerId = t.Id, Mode = mode });
                Console.WriteLine($"  scout {t.Name} ({Knowledge.InfoLabel(world, hc0, t)}) {mode}: {r.Message}");
            }
            string Lbls() => string.Join(", ", targets.Select(t => $"{t.Name} → {Knowledge.InfoLabel(world, hc0, t)}"));
            long Pending0() => world.Deals.Where(d => d.Seat == 0 && !d.Sale && d.Status == DealStatus.Agreed && d.Confirmed).Sum(d => d.Fee);   // onaylanmış, tamamlanmamış bonservis: transfer bütçesinden onay günü ayrıldı, defterde katılım günü
            long finCash0 = hc0.Balance, finTb0 = hc0.TransferBudget, finPend0 = Pending0(); int finN0 = hc0.Ledger.Count;   // tek kasa (genel bakiye) + transfer bütçesi (harcama sınırı)
            bool matchTested = false; int matchDays = 0;
            for (int day = 0; day < (quick ? 40 : 70); day++)
            {
                // MAÇ GÜNÜ: insan kulübünün ilk maçında canlı ekranın yapacağı gibi rapor önceden hesaplanır (aynı seed + kayıtlı değişiklik komutu), gün ilerleyince gün sonu simülasyonuyla aynı olmalı
                var todayMatch = session.MatchToday(hc0.Id);
                if (todayMatch != null) matchDays++;
                if (todayMatch != null && !matchTested)
                {
                    matchTested = true;
                    // Maç girdileri tekrar çağrılınca aynı (canlı ekran günün İLK çağrısını, gün sonu İKİNCİSİNİ kullanır): yapay zekâ kulüplerinin yuvası önce bozulur (önceki maçtan kalan başka stil / mentalite) —
                    // aşinalık stil / mentalite / dizilişten önce yazılınca ilk çağrı 88–98, ikinci 100 veriyordu: izlenen maç ile fikstürdeki skor tutmuyordu
                    bool inputsOk;
                    {
                        var dayMs = session.MatchesOn(world.Calendar.Today).Where(x => !x.Played).ToList();
                        foreach (var x in dayMs) foreach (var cid in new[] { x.HomeClubId, x.AwayClubId }) { var c = world.GetClub(cid); if (c != null && !c.IsHuman) { var t0 = c.Tactics[0]; t0.Style = (TacticStyle)(((int)t0.Style + 1) % 5); t0.Mentality = Mentality.Defensive; } }
                        string Sig(MatchTeamInput t) => string.Join(",", t.Lineup.Slots.OrderBy(kv => kv.Key).Select(kv => kv.Key + ":" + kv.Value)) + "|" + t.Tactic.Style + "|" + t.Tactic.Mentality + "|" + t.Tactic.Familiarity.ToString("0.00") + "|" + t.Crowd.ToString("0.000") + "|" + t.BonusRatio.ToString("0.000");
                        var first = dayMs.Select(x => { var (h, a, sd) = session.MatchInputs(x); return Sig(h) + "#" + Sig(a) + "#" + sd; }).ToList();
                        var second = dayMs.Select(x => { var (h, a, sd) = session.MatchInputs(x); return Sig(h) + "#" + Sig(a) + "#" + sd; }).ToList();
                        int badIn = first.Where((f, i) => f != second[i]).Count(); inputsOk = badIn == 0 && dayMs.Count > 0;
                        Console.WriteLine($"  maç girdileri tekrar çağrıda aynı (canlı ekran = gün sonu): {dayMs.Count} maç, farklı {badIn} → {(inputsOk ? "OK" : "HATA")}");
                    }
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
                    // Maç seed'i kilidi: GO TO MATCH'ten sonra kayıt → yükleme (maç tuzu yenilenir) → aynı maçın seed'i değişmez (izlenen maç ile gün sonu tekrarı aynı)
                    {
                        var (_, _, seedA) = session.MatchInputs(todayMatch);
                        var copy = SaveGame.FromBytes(SaveGame.ToBytes(session, 0), out _); copy.World.Reseed();
                        var mCopy = copy.MatchesOn(copy.World.Calendar.Today).First(x => x.Key == todayMatch.Key); var (_, _, seedB) = copy.MatchInputs(mCopy);
                        var other = copy.MatchesOn(copy.World.Calendar.Today).FirstOrDefault(x => x.Key != todayMatch.Key); int seedO1 = other != null ? MatchSim.SeedFor(session.World, session.MatchesOn(world.Calendar.Today).First(x => x.Key == other.Key)) : 0, seedO2 = other != null ? MatchSim.SeedFor(copy.World, other) : 0;
                        Console.WriteLine($"  maç seed kilidi: GO TO MATCH sonrası kayıt/yükleme → seed {seedA} = {seedB} ({(seedA == seedB && todayMatch.Seed != 0 ? "OK" : "HATA")}); kilitsiz başka maçın seed'i tuzla değişti={(other != null ? (seedO1 != seedO2).ToString() : "başka maç yok")}");
                    }
                    Console.WriteLine($"  GO TO MATCH kilidi: hazır={ready.Ok} · kadro komutu reddedildi={!lockedLu.Ok} · taktik komutu reddedildi={!lockedTc.Ok} · maç içi komut kabul={liveOk.Ok} → {(lockOk ? "OK" : "HATA")}");
                    // Hazır noktaları maç günü: GO TO MATCH diyen yeşil, demeyen (maçı olan) gri; maçı olmayan koltuk CONTINUE'ya göre
                    bool m1 = session.MatchToday(world.GetHumanClub(1).Id) != null;
                    Console.WriteLine($"  hazır noktaları (maç günü): koltuk 0 GO TO MATCH → {session.SeatDone(0)} (beklenen True) · koltuk 1 (maçı {(m1 ? "var" : "yok")}) → {session.SeatDone(1)} (beklenen False) · bekleyenler: {string.Join(",", session.MatchWaitingSeats())} → {(session.SeatDone(0) && !session.SeatDone(1) ? "OK" : "HATA")}");
                    var (hIn, aIn, mseed) = session.MatchInputs(todayMatch);
                    // Yer değiştirme + değişiklik aynı sahiplikte (maç ekranı CONFIRM sırası): değişiklik, sonra sahadakinin mevkisi, sonra GİRENİN mevkisi — giren çıkanın o anki yerine girer, taslaktaki yere taşınır; aynı yerde iki oyuncu kalmaz
                    {
                        var eng = new MatchSim(world); eng.Begin(hIn, aIn, mseed);
                        var tm0 = hIn.Club == hc0 ? 0 : 1; var pitch0 = eng.Live(tm0).Where(x => x.OnPitch && !x.Gk).Take(2).ToList();
                        var benchP0 = eng.Live(tm0).First(x => !x.OnPitch && !x.Used && !world.GetPlayer(x.PlayerId).IsGoalkeeper).PlayerId;
                        int idA = pitch0[0].PlayerId, idB = pitch0[1].PlayerId; string sA = pitch0[0].Slot, sB = pitch0[1].Slot;
                        bool okSub = eng.ApplySub(tm0, idA, benchP0, out var subErr); bool okB = eng.ApplyMove(tm0, idB, sA); bool okC = eng.ApplyMove(tm0, benchP0, sB);
                        var after = eng.Live(tm0).Where(x => x.OnPitch).ToList(); var slots = after.Select(x => x.Slot).ToList();
                        bool swapSubOk = okSub && okB && okC && slots.Distinct().Count() == slots.Count && after.First(x => x.PlayerId == idB).Slot == sA && after.First(x => x.PlayerId == benchP0).Slot == sB && after.All(x => x.PlayerId != idA);
                        Console.WriteLine($"  yer değiştirme + değişiklik: {world.GetPlayer(idA)?.Name} ({sA}) çıktı → {world.GetPlayer(benchP0)?.Name} {sB}'ye, {world.GetPlayer(idB)?.Name} {sA}'ya; sahada {after.Count}, yerler tekil={slots.Distinct().Count() == slots.Count} → {(swapSubOk ? "OK" : "HATA " + subErr)}");
                    }
                    // aynı değerli tekrar komut: stil A → B → A aynı sahiplikte — canlı ekran komutları kayıt sırasıyla izler (eskiden değerle izleyip üçüncüyü atlıyor, gün sonu uyguluyordu)
                    session.Execute(new MatchTacticCommand { Seat = 0, MatchKey = todayMatch.Key, Chain = 80, Style = (int)TacticStyle.Gegenpress, Mentality = (int)Mentality.Attacking });
                    session.Execute(new MatchTacticCommand { Seat = 0, MatchKey = todayMatch.Key, Chain = 80, Style = (int)TacticStyle.CounterAttack, Mentality = (int)Mentality.Defensive });
                    session.Execute(new MatchTacticCommand { Seat = 0, MatchKey = todayMatch.Key, Chain = 80, Style = (int)TacticStyle.Gegenpress, Mentality = (int)Mentality.Attacking });
                    // bağırışlar: 40. sahiplikte Encourage, 42'de Praise (bekleme süresinde: dinlenmez), 150'de Berate (ikinci yarı) — canlı ve gün sonu aynı anda uygular
                    var sh1 = session.Execute(new MatchShoutCommand { Seat = 0, MatchKey = todayMatch.Key, Chain = 40, Shout = (int)Shout.Encourage });
                    var sh2 = session.Execute(new MatchShoutCommand { Seat = 0, MatchKey = todayMatch.Key, Chain = 42, Shout = (int)Shout.Praise });
                    var sh3 = session.Execute(new MatchShoutCommand { Seat = 0, MatchKey = todayMatch.Key, Chain = 150, Shout = (int)Shout.Berate });
                    var shBad = session.Execute(new MatchShoutCommand { Seat = 0, MatchKey = todayMatch.Key, Chain = 160, Shout = 9 });
                    // AI devralma (menajer çevrimdışı): maça gitmemiş koltuk reddedilir; koltuk 0 (GO TO MATCH dedi, ilerlemesi 7) → sahiplik en az 8; sonra o maça komut alınmaz, ilerlemesi sonsuz (beklenmez), gelen kutusuna not; ikinci devralma reddedilir;
                    // motor: devralmadan sonra takım AI gibi yönetilir (olay akışında "takes charge"), ekibin maç başı Human girdisi değişmez (gün sonu tekrarı aynı komutla aynı yere gelir); paket gidip gelir
                    {
                        var tkNot = session.Execute(new MatchTakeoverCommand { Seat = 1, MatchKey = todayMatch.Key, Chain = 5 });   // koltuk 1 bu maçta değil ya da maça gitmedi
                        int inbox0 = session.Inbox[0].Count;
                        var tk = session.Execute(new MatchTakeoverCommand { Seat = 0, MatchKey = todayMatch.Key, Chain = 100 });
                        var tkRec = session.MatchCommandsFor(todayMatch).FirstOrDefault(c => c.Kind == GameSession.MatchCmdTakeover);
                        var afterSub = session.Execute(new MatchShoutCommand { Seat = 0, MatchKey = todayMatch.Key, Chain = 170, Shout = (int)Shout.Encourage });
                        var tkAgain = session.Execute(new MatchTakeoverCommand { Seat = 0, MatchKey = todayMatch.Key, Chain = 120 });
                        var tkRt = SuperLig.Core.Net.CommandCodec.Decode(SuperLig.Core.Net.CommandCodec.Encode(new MatchTakeoverCommand { Seat = 0, MatchKey = todayMatch.Key, Chain = 100 })) as MatchTakeoverCommand;
                        bool tkOk = !tkNot.Ok && tk.Ok && tkRec != null && tkRec.Chain == 100 && tkRec.ClubId == hc0.Id && !afterSub.Ok && afterSub.Message == GameSession.TakenOverMessage && !tkAgain.Ok
                                    && session.MatchProgress(0, todayMatch.Key) == int.MaxValue && session.TakenOver(todayMatch.Key, hc0.Id) && session.Inbox[0].Count == inbox0 + 1 && tkRt != null && tkRt.MatchKey == todayMatch.Key && tkRt.Chain == 100;
                        Console.WriteLine($"  AI devralma: maça gitmeyen ret={!tkNot.Ok}, kabul={tk.Ok} (sahiplik {tkRec?.Chain}), sonraki komut ret={!afterSub.Ok}, ikinci devralma ret={!tkAgain.Ok}, ilerleme ∞={session.MatchProgress(0, todayMatch.Key) == int.MaxValue}, not={session.Inbox[0].Count == inbox0 + 1}, paket={tkRt?.Chain} → {(tkOk ? "OK" : "HATA")}");
                    }
                    var pre = new MatchSim(world).Play(hIn, aIn, mseed, session.MatchCommandsFor(todayMatch));
                    {
                        int myT0 = hIn.Club == hc0 ? 0 : 1; var tkEv = pre.Events.FirstOrDefault(e => e.Type == MatchEventType.Substitution && e.Team == myT0 && (e.Text ?? "").Contains("takes charge"));
                        int aiAfter = pre.TacticLog.Count(tl => tl.Team == myT0 && tl.Who == "AI"), aiBefore = pre.TacticLog.Count(tl => tl.Team == myT0 && tl.Who == "manager" && tl.Kind != "TAKEOVER");
                        Console.WriteLine($"  AI devralma motorda: olay {(tkEv != null ? tkEv.MinuteText + "' " + tkEv.Text : "YOK")}; taktik kaydı menajer {aiBefore} / AI {aiAfter} satır; girdi Human kaldı={(hIn.Club == hc0 ? hIn : aIn).Human} → {(tkEv != null && (hIn.Club == hc0 ? hIn : aIn).Human ? "OK" : "HATA")}");
                    }
                    {
                        int myT = hIn.Club == hc0 ? 0 : 1; var shEv = pre.Events.Where(e => e.Type == MatchEventType.Shout && e.Team == myT).ToList(); var aiEv = pre.Events.Where(e => e.Type == MatchEventType.Shout && e.Team != myT).ToList(); int aiShouts = aiEv.Count;   // rakip (yapay zekâ) kendi bağırır (MatchSim.AiShout: insanla aynı hak — sayı sınırı yok, yalnız bekleme süresi)
                        // bekleme süresi iki takımda da aynı: aynı devrede iki bağırış arası en az 15 dk (devre arası sayacı sıfırlar; devre arası konuşması ayrı). Menajerin takımı devralmadan (sahiplik 100) sonra yardımcıyla bağırır — sayı beklenmez.
                        bool GapOk(System.Collections.Generic.List<MatchEvent> l) { for (int q = 1; q < l.Count; q++) if (!l[q].Text.Contains("at half-time") && (l[q].Minute <= 45) == (l[q - 1].Minute <= 45) && l[q].At - l[q - 1].At < 900) return false; return true; }
                        bool gapOk = GapOk(shEv) && GapOk(aiEv);
                        bool shOk = sh1.Ok && sh2.Ok && sh3.Ok && !shBad.Ok && shEv.Count >= 1 && shEv[0].Text.Contains("Encourage") && gapOk;
                        var moods = new MatchSim(world); moods.Begin(hIn, aIn, mseed); var tally = new System.Collections.Generic.Dictionary<int, int>(); double nextSample = 0;
                        while (!moods.Done) { moods.Step(); if (moods.Time >= nextSample) { nextSample += 30; for (int tt = 0; tt < 2; tt++) foreach (var x in moods.LiveAt(tt, moods.Time)) if (x.OnPitch) tally[x.Mood] = (tally.TryGetValue(x.Mood, out var cnt) ? cnt : 0) + 1; } }   // 30 sn'de bir örnek: durum dağılımı (Angry 4, Distracted 5 görülmeli)
                        var states = moods.Live(myT).Where(x => x.OnPitch).Select(x => x.Mood).ToList();
                        Console.WriteLine($"  bağırışlar: {shEv.Count} uygulandı (ilki Encourage; Praise bekleme süresinde, 9 numaralı reddedildi={!shBad.Ok}; devralmadan sonrakiler yardımcıdan; iki takımda da aynı devrede iki bağırış arası en az 15 dk={gapOk}; rakip yapay zekânın bağırışı {aiShouts}) — {string.Join(" | ", shEv.Select(e => e.MinuteText + "' " + e.Text))}; bağırış dengesi {pre.ShoutScore[myT]}; maç sonu ruh halleri {string.Join(",", states)} → {(shOk ? "OK" : "HATA")}");
                        { int aiTac = pre.Events.Count(e => e.Type == MatchEventType.Substitution && e.Team != myT && e.PlayerId < 0 && !(e.Text ?? "").Contains("instructions")), aiIns = pre.Events.Count(e => e.Type == MatchEventType.Substitution && e.Team != myT && (e.Text ?? "").Contains("instructions")), aiSub = pre.Events.Count(e => e.Type == MatchEventType.Substitution && e.Team != myT && e.PlayerId >= 0 && e.OtherId >= 0);
                          Console.WriteLine($"  yapay zekâ menajer (rakip, {AiTactics.ProfileLabel(AiTactics.ProfileOf(world, hIn.Club == hc0 ? aIn.Club : hIn.Club))}): maç başı {(hIn.Club == hc0 ? aIn : hIn).Tactic.StyleName} / {(hIn.Club == hc0 ? aIn : hIn).Tactic.MentalityName}, talimat {(hIn.Club == hc0 ? aIn : hIn).Tactic.Instr.Count(x => x != 0)} · maç içi: mentalite değişikliği {aiTac}, talimat paketi {aiIns}, değişiklik {aiSub}, bağırış {aiShouts} — {string.Join(" | ", pre.Events.Where(e => e.Team != myT && (e.Type == MatchEventType.Shout || e.Type == MatchEventType.Substitution)).Select(e => e.MinuteText + "' " + e.Text))}"); }
                        Console.WriteLine($"  taktik kaydı ({pre.TacticLog.Count} satır; maç kaydı dosyasına TAC satırları):"); foreach (var tl in pre.TacticLog) Console.WriteLine($"    {tl.Minute}' [{(tl.Team == 0 ? "E" : "D")}] {tl.Kind} ({tl.Who}): {tl.Text}");
                        Console.WriteLine($"  ruh hali dağılımı (iki takım, 30 sn örnek, oyuncu-örnek): {string.Join(" · ", tally.OrderBy(kv => kv.Key).Select(kv => $"{Shouts.MoodLabel(kv.Key)} {kv.Value}"))}");
                    }
                    bool liveSame;
                    {   // canlı ekran yolu (MatchPage.ApplyNewCommands): motor dışarıdan, komut sahipliği gelince kayıt sırasıyla uygulanır — gün sonu tekrarıyla aynı sonuç
                        var eL = new MatchSim(world); eL.Begin(hIn, aIn, mseed); var appl = new System.Collections.Generic.HashSet<int>();
                        while (!eL.Done)
                        {
                            foreach (var (seq, c) in session.MatchCommandsIndexed(todayMatch))
                            {
                                if (appl.Contains(seq) || c.Chain > eL.CurrentChain) continue; appl.Add(seq); int tm = c.ClubId == todayMatch.HomeClubId ? 0 : 1;
                                if (c.Kind == 0) eL.ApplySub(tm, c.A, c.B, out _); else if (c.Kind == 2) eL.ApplyInstructions(tm, c.A, c.B); else if (c.Kind == 3) eL.ApplyMove(tm, c.A, Lineup.Pitch[c.B].Code); else if (c.Kind == 4) eL.ApplyShout(tm, (Shout)c.A); else if (c.Kind == 5) eL.ApplyTakeover(tm); else if (c.Kind == 6) eL.ApplyPreset(tm, c.A); else eL.ApplyTactic(tm, (TacticStyle)c.A, (Mentality)c.B);
                            }
                            eL.Step();
                        }
                        liveSame = eL.Report.HomeGoals == pre.HomeGoals && eL.Report.AwayGoals == pre.AwayGoals && eL.Report.Events.Count == pre.Events.Count;
                        Console.WriteLine($"  canlı ekran yolu (komutlar kayıt sırasıyla, stil A→B→A tekrarı dahil, {session.MatchCommandsFor(todayMatch).Count()} komut): {eL.Report.Score} / {eL.Report.Events.Count} olay = önceden {pre.Score} / {pre.Events.Count} → {(liveSame ? "OK" : "HATA")}");
                    }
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
                    // Arka planda gün sonu (Unity yolu): aynı kayıttan iki kopya — biri senkron, biri DeferDayEnd ile. Ertelenen kopyada Continue günü ilerletmez (DayEndPending, tarih aynı), araya giren komut
                    // bekleyip gün sonunu bitirir, PumpDayEnd ile gün ilerler; ikisinin durum özeti ve skorları bire bir aynı olmalı
                    {
                        var bytes = SaveGame.ToBytes(session, 0);
                        var syncS = SaveGame.FromBytes(bytes, out _); var defS = SaveGame.FromBytes(bytes, out _); defS.DeferDayEnd = true;
                        var day0 = defS.World.Calendar.Today;
                        Cont(syncS, syncS.World, 0, 1);
                        Cont(defS, defS.World, 0, 1);
                        bool pending = defS.DayEndPending && defS.World.Calendar.Today == day0 && !defS.IsReady(0);
                        var swD = System.Diagnostics.Stopwatch.StartNew(); int pumps = 0; bool advanced = false;
                        while (swD.ElapsedMilliseconds < 60000) { pumps++; if (defS.PumpDayEnd()) { advanced = true; break; } System.Threading.Thread.Sleep(5); }
                        bool dayOk = advanced && !defS.DayEndPending && defS.World.Calendar.Today == syncS.World.Calendar.Today && defS.World.Calendar.Today > day0;
                        bool hashOk = defS.StateHash() == syncS.StateHash();
                        // araya giren komut: ertelenmiş gün sonu sürerken gelen komut önce günü bitirir
                        var defS2 = SaveGame.FromBytes(bytes, out _); defS2.DeferDayEnd = true; var syncS2 = SaveGame.FromBytes(bytes, out _);
                        Cont(defS2, defS2.World, 0, 1); Cont(syncS2, syncS2.World, 0, 1);
                        bool pend2 = defS2.DayEndPending;
                        var rA = defS2.Execute(new TacticCommand { Seat = 0, Op = TacticOp.Select, Slot = 1 }); var rB = syncS2.Execute(new TacticCommand { Seat = 0, Op = TacticOp.Select, Slot = 1 });
                        bool interOk = pend2 && !defS2.DayEndPending && rA.Ok == rB.Ok && defS2.World.Calendar.Today == syncS2.World.Calendar.Today && defS2.StateHash() == syncS2.StateHash();
                        Console.WriteLine($"  arka planda gün sonu: Continue sonrası bekliyor={pending} · {pumps} kare sonra gün ilerledi={dayOk} ({swD.ElapsedMilliseconds} ms) · özet senkronla aynı={hashOk} · araya giren komut günü bitirdi={interOk} → {(pending && dayOk && hashOk && interOk ? "OK" : "HATA")}");
                    }
                    Cont(session, world, 0, 1);
                    bool same = todayMatch.Played && todayMatch.HomeGoals == pre.HomeGoals && todayMatch.AwayGoals == pre.AwayGoals && todayMatch.Goals.Count == pre.Goals.Count();
                    bool won = (todayMatch.HomeClubId == hc0.Id ? todayMatch.HomeGoals > todayMatch.AwayGoals : todayMatch.AwayGoals > todayMatch.HomeGoals);
                    var bonusRow = hc0.Ledger.LastOrDefault(e => e.Kind == FinanceKind.Bonuses);
                    bool bonusOk = bonusR.Ok && !bonusBig.Ok && bonusCap >= 250_000 && (won ? bonusRow != null && bonusRow.Amount == -bonusAmt && bonusRow.Date == todayMatch.Date.Date : bonusRow == null);
                    Console.WriteLine($"  galibiyet primi (yönetim sınırı {Money.Format(bonusCap)}; üstü: {bonusBig.Message}): {bonusR.Message} → {(won ? "kazanıldı" : "kazanılmadı")}, defter: {(bonusRow == null ? "yok" : Money.Format(bonusRow.Amount))} ({(bonusOk ? "OK" : "HATA")})");
                    var msg = session.Inbox[0].LastOrDefault(mm => mm.Kind == InboxKind.Match && !(mm.MatchKey ?? "").StartsWith(GameSession.CompBannerPrefix));   // kendi maçımın sonucu (yarışmanın sonuç mesajı — Şampiyonlar Ligi — değil)
                    var top = LeagueTop(world, 3);
                    Console.WriteLine($"Maç günü ({todayMatch.Date:dd.MM.yyyy}, {todayMatch.Competition}): {world.GetClub(todayMatch.HomeClubId).Name} v {world.GetClub(todayMatch.AwayClubId).Name} → önceden {pre.Score}, gün sonu {todayMatch.HomeGoals}-{todayMatch.AwayGoals}, aynı={same} · değişiklik komutu ok={subR.Ok}, başkasının maçı ok={bad.Ok}, tekrarda uygulandı={subApplied} · goller {string.Join(", ", todayMatch.Goals.Select(g => $"{world.GetPlayer(g.PlayerId)?.Name} {g.Minute}'"))} · mesaj: {msg?.Title}");
                    int tmc = (int)todayMatch.Competition;   // hazırlık maçı genel sayaçlara yazılmaz: oynayanlar ve puanlar maçın yarışma kaydından
                    var played = world.PlayersOf(hc0).Where(pp => (pp.StatsIn(tmc)?.Played ?? 0) > 0).ToList();
                    Console.WriteLine($"  oyuncular: {played.Count} oynadı; kondisyon {played.Min(pp => pp.Condition)}–{played.Max(pp => pp.Condition)}, form {played.Min(pp => pp.Sharpness)}–{played.Max(pp => pp.Sharpness)}; puanlar " + string.Join(", ", played.OrderByDescending(pp => pp.StatsIn(tmc).AvgRating).Take(4).Select(pp => $"{pp.Name} #{pp.Number} {pp.StatsIn(tmc).AvgRating:0.0}")) + $"; genel APPS (hazırlıkta artmaz) {played.Sum(pp => pp.Apps + pp.SubApps)}" + $"; numaralar 1–11 dolu={world.PlayersOf(hc0).Count(pp => pp.Number >= 1 && pp.Number <= 11) == 11}, komut kaydı temizlendi={world.MatchCommands.Count == 0}");
                    Console.WriteLine((same && subR.Ok && !bad.Ok && subApplied && played.Count >= 11 && bonusOk && progOk && minOk && lockOk && inputsOk && liveSame) ? "  maç günü: OK" : "  maç günü: HATA");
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
                Console.WriteLine($"Lig ({played.Count} maç oynandı, {matchDays} maç günü): " + string.Join(" · ", LeagueTop(world, 5)) + $"; gol/maç {(played.Count > 0 ? played.Average(m => m.HomeGoals + m.AwayGoals) : 0):0.00}, ev galibiyeti %{(played.Count > 0 ? 100.0 * played.Count(m => m.HomeGoals > m.AwayGoals) / played.Count : 0):0}; Avrupa oynanan {world.EuroCompetitions.Sum(c => c.League.Count(m => m.Played))}, hazırlık {world.Friendlies.Count(m => m.Played)}; cezalı {world.Players.Count(pp => pp.Suspended)}, sakat (maçtan) {world.SuperLigClubs.SelectMany(c => world.PlayersOf(c)).Count(pp => pp.Injured && pp.Injury.Start > settings.SeasonStart.AddDays(20))}");
            }
            Console.WriteLine($"  70. gün: {Lbls()}; scout harcaması {Money.Format(hc0.ScoutingSpent)}, genel bakiye {Money.Format(hc0.Balance)}; süren görev {hc0.ScoutAssignments.Count}");
            // FİNANS DEFTERİ: 70 günde kasanın değişimi = kasayı oynatan yeni satırların toplamı (gelirler +, maaş / scout / faiz / bonservis −; aylık işletme payları Cash = false); kasa = oyun başından beri Cash satırlarının toplamı;
            // transfer bütçesi (sınır): yeni bonservis anlaşmaları (ayrılmış) düşer, satış ve kredi ekler; kalem dağılımı; aylık toplamlar
            {
                var fresh = hc0.Ledger.Skip(finN0).ToList();
                long sum = fresh.Where(e => e.Cash).Sum(e => e.Amount);
                long tsum = fresh.Where(e => e.Cash && e.Kind == FinanceKind.LoanTaken).Sum(e => e.Amount) + fresh.Where(e => e.Cash && e.Kind == FinanceKind.PlayersSold).Sum(e => Finance.SaleToBudget(e.Amount));   // sınıra eklenenler: kredi tam, satış yüzdesi (bonservis sınırdan onay günü düşer: Pending0)
                long reservedNow = Pending0(), completed = fresh.Where(e => e.Kind == FinanceKind.TransferFees).Sum(e => -e.Amount);
                bool cashOk = hc0.Balance == finCash0 + sum && hc0.Balance == hc0.Ledger.Where(e => e.Cash).Sum(e => e.Amount)
                              && hc0.TransferBudget + reservedNow + completed == finTb0 + finPend0 + tsum;   // ayrılan bonservis tamamlanınca kasadan çıkar, sınır o gün değişmez
                var byKind = fresh.GroupBy(e => e.Kind).OrderBy(g => (int)g.Key).Select(g => $"{FinanceInfo.Label(g.Key)} {g.Count()}× {Money.Format(g.Sum(e => e.Amount))}");
                var months = FinanceInfo.Monthly(hc0.Ledger, e => FinanceInfo.IsIncome(e.Kind), settings.SeasonStart, 12);
                var tv = fresh.Where(e => e.Kind == FinanceKind.TvRevenue).GroupBy(e => e.Competition).Select(g => $"{FinanceInfo.Label(g.Key.Value)} {g.Count()}");
                var gateDates = fresh.Where(e => e.Kind == FinanceKind.GateReceipts || e.Kind == FinanceKind.MatchDayIncome).Select(e => e.Date.Date).Distinct().ToList();
                var myHomeAtt = session.AllMatches().Where(m => m.Played && gateDates.Contains(m.Date.Date) && (m.HomeClubId == hc0.Id || (m.AwayClubId == hc0.Id && DomesticCup.IsNeutral(m)))).Select(m => DomesticCup.IsNeutral(m) ? m.Attendance / 2 : m.Attendance).ToList();   // maç günü geliri / gideri seyirci başına (tarafsız sahada yarısı)
                Console.WriteLine($"Finans defteri ({hc0.Name}): {fresh.Count} satır, genel bakiye {Money.Format(finCash0)} → {Money.Format(hc0.Balance)} (Σ işletme {Money.Format(sum)}), transfer bütçesi {Money.Format(finTb0)} → {Money.Format(hc0.TransferBudget)} (Σ satış+kredi {Money.Format(tsum)}, tamamlanan bonservis {Money.Format(completed)}, ayrılmış {Money.Format(reservedNow)}) tutarlı={cashOk}");
                Console.WriteLine("  kalemler: " + string.Join(" · ", byKind));
                Console.WriteLine("  TV maçları: " + string.Join(", ", tv) + "; ev maçı bilet satırları " + fresh.Count(e => e.Kind == FinanceKind.GateReceipts) + ", maç günü = seyirci × €" + GameConfig.Current.IncomeMatchDayPerHead + " → " + (fresh.Where(e => e.Kind == FinanceKind.MatchDayIncome).Sum(e => e.Amount) == myHomeAtt.Sum(a => (long)Math.Round(a * GameConfig.Current.IncomeMatchDayPerHead))));
                Console.WriteLine("  aylık gelir: " + string.Join(" · ", months.Select((v, i) => $"{settings.SeasonStart.AddMonths(i):MMM} {Money.Format(v)}")));
                var wageRows = fresh.Where(e => e.Kind == FinanceKind.Wages).ToList();
                long wageNow = world.PlayersOf(hc0).Sum(p => p.Wage) / 12;
                // Sezon başı dağılımının aylık işletme payları: her ay sonu (biten ayın son günü) iki satır (Facilities payın 1/12'si, Youth Setup = U21 maaşı/12), kasayı oynatmaz; dağılımın toplamı ve draft bonservisleri (StartUp) gider değildir.
                // Teknik ekip ve scout maaşları (Staff Wages) ay sonu kasadan: yıllık toplamın 1/12'si
                var alloc = fresh.Where(e => !e.Cash).ToList(); var bud = hc0.Budget; long u21Wage = hc0.YouthPlayerIds.Select(world.GetPlayer).Where(p => p != null).Sum(p => p.Wage) / 12;
                int monthStarts = alloc.Select(e => e.Date).Distinct().Count();
                var staffRows = fresh.Where(e => e.Kind == FinanceKind.StaffWages).ToList(); long staffWage = StaffEffects.YearlyWages(world, hc0) / 12;
                bool allocOk = monthStarts >= 1 && alloc.All(e => e.Date.AddDays(1).Day == 1) && alloc.Count == 2 * monthStarts
                    && alloc.Where(e => e.Kind == FinanceKind.Facilities).All(e => -e.Amount == (long)Math.Round(bud.Facilities * GameConfig.Current.FacilitiesMonthlyPct / 100.0)) && alloc.Where(e => e.Kind == FinanceKind.YouthSetup).All(e => -e.Amount == u21Wage)
                    && !hc0.Ledger.Any(e => e.Note.EndsWith("season allocation")) && hc0.Ledger.Any(e => e.Kind == FinanceKind.StartUp) && !hc0.Ledger.Any(e => e.Kind == FinanceKind.TransferFees && e.Date.Date == settings.SeasonStart.Date)
                    && staffRows.Count == monthStarts && staffRows.All(e => e.Cash && -e.Amount == staffWage && e.Date.AddDays(1).Day == 1) && staffWage > 0;
                Console.WriteLine($"  dağılım payları: {alloc.Count} satır / {monthStarts} ay sonu (facilities %{GameConfig.Current.FacilitiesMonthlyPct} {Money.Format((long)Math.Round(bud.Facilities * GameConfig.Current.FacilitiesMonthlyPct / 100.0))} · U21 maaşı {Money.Format(u21Wage)} aylık); personel maaşı {staffRows.Count}× {Money.Format(staffWage)} (kasadan); kuruluş bonservisi {hc0.Ledger.Count(e => e.Kind == FinanceKind.StartUp)} satır {Money.Format(-hc0.Ledger.Where(e => e.Kind == FinanceKind.StartUp).Sum(e => e.Amount))} (gider değil): {allocOk}");
                Console.WriteLine($"  giderler: maaş {wageRows.Count}× (son {Money.Format(-wageRows.LastOrDefault()?.Amount ?? 0)} = kadro yıllık/12 {Money.Format(wageNow)}: {(wageRows.Count > 0 && -wageRows.Last().Amount == wageNow)}) · yol {fresh.Count(e => e.Kind == FinanceKind.TravelCosts)}× {Money.Format(-fresh.Where(e => e.Kind == FinanceKind.TravelCosts).Sum(e => e.Amount))} · maç günü gideri {fresh.Count(e => e.Kind == FinanceKind.MatchDayExpenses)}× (seyirci × €{GameConfig.Current.ExpenseMatchDayPerHead}: {(-fresh.Where(e => e.Kind == FinanceKind.MatchDayExpenses).Sum(e => e.Amount) == myHomeAtt.Sum(a => (long)Math.Round(a * GameConfig.Current.ExpenseMatchDayPerHead)))}) · sezon başı yatırım satırları {alloc.Count}: " + string.Join(", ", alloc.Select(e => $"{FinanceInfo.Label(e.Kind)} {Money.Format(-e.Amount)}")));
                var spend = FinanceInfo.Monthly(hc0.Ledger, e => FinanceInfo.IsExpense(e.Kind), settings.SeasonStart, 12);
                Console.WriteLine("  aylık gider: " + string.Join(" · ", spend.Select((v, i) => $"{settings.SeasonStart.AddMonths(i):MMM} {Money.Format(-v)}").Take(4)));
                bool tickets = hc0.Ledger.Any(e => e.Kind == FinanceKind.SeasonTickets && e.Amount == hc0.SeasonTicketRevenue && hc0.SeasonTicketRevenue > 0) && !fresh.Any(e => e.Kind == FinanceKind.SeasonTickets);   // kombine satış günü tek satır (draft kapanışı), sonra yok
                bool monthly = fresh.Where(e => e.Kind == FinanceKind.Sponsorship).All(e => e.Date.AddDays(1).Day == 1) && fresh.Count(e => e.Kind == FinanceKind.Sponsorship) >= 2;   // ay sonu
                bool expOk = wageRows.Count >= 2 && wageRows.All(e => e.Date.AddDays(1).Day == 1) && allocOk && fresh.Any(e => e.Kind == FinanceKind.TravelCosts) && fresh.Any(e => e.Kind == FinanceKind.MatchDayExpenses);
                if (quick) Console.WriteLine((cashOk && allocOk && fresh.Any(e => e.Kind == FinanceKind.GateReceipts) && fresh.Any(e => e.Kind == FinanceKind.TravelCosts)) ? "  finans defteri: OK (hızlı mod: tek ay)" : "  finans defteri: HATA");   // 40 günde ikinci ay başı yok
                else Console.WriteLine((cashOk && tickets && monthly && expOk && fresh.Any(e => e.Kind == FinanceKind.GateReceipts)) ? "  finans defteri: OK" : "  finans defteri: HATA");
                {   // sponsorluk formülü: taban × (%60 … %150) başarıya göre; başarı parçaları 0–1 (lig sırası şampiyon 1 · sonuncu 0, Avrupa merdiveni, FA Cup kazanılan tur / 6)
                    var (scQ, lQ, eQ, cQ, tQ) = Finance.SeasonSuccess(world, hc0); long f0 = Finance.SponsorshipFor(0), f1 = Finance.SponsorshipFor(1), fh = Finance.SponsorshipFor(0.5);
                    bool spQ = f0 == (long)Math.Round(GameConfig.Current.IncomeSponsorshipMonthly * GameConfig.Current.SponsorFloorPct / 100.0) && f1 == (long)Math.Round(GameConfig.Current.IncomeSponsorshipMonthly * GameConfig.Current.SponsorCeilPct / 100.0) && fh > f0 && fh < f1
                        && scQ >= 0 && scQ <= 1 && lQ >= 0 && lQ <= 1 && eQ >= 0 && eQ <= 1 && cQ >= 0 && cQ <= 1 && Finance.SponsorshipOf(world, hc0) == GameConfig.Current.IncomeSponsorshipMonthly;
                    Console.WriteLine($"  sponsorluk: aralık {Money.Format(f0)}–{Money.Format(f1)}/ay (orta {Money.Format(fh)}); {hc0.Name} şu an puan {scQ:0.00} = lig {lQ:0.00} × %{GameConfig.Current.SponsorLeaguePct:0} + Avrupa {eQ:0.00} × %{GameConfig.Current.SponsorEuroPct:0} + kupa {cQ:0.00} × %{GameConfig.Current.SponsorCupPct:0} ({tQ}); ilk sezon taban {Money.Format(Finance.SponsorshipOf(world, hc0))} → {(spQ ? "OK" : "HATA")}");
                }
                {   // AYLIK FİNANS RAPORU: geçilen her ayın 1'inde biten ayın raporu (Finance türü), başlık ay adıyla; gelir / gider toplamları defterle aynı, tabloların Total satırı tutarlı
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    var reps = session.Inbox[0].Where(m => m.Kind == InboxKind.Finance).ToList();
                    int firsts = Enumerable.Range(1, (world.Calendar.Today - settings.SeasonStart).Days).Count(i => settings.SeasonStart.AddDays(i).Day == 1);
                    bool repOk = reps.Count == firsts && firsts >= 1 && reps.All(m => m.Date.Day == 1 && m.Title == "Finance report: " + m.Date.AddMonths(-1).ToString("MMMM yyyy", inv) && m.Body.Contains("| Income |") && m.Body.Contains("| Expenditure |"));
                    var r0 = reps.FirstOrDefault(); string sumTxt = "";
                    if (r0 != null)
                    {
                        var mm0 = r0.Date.AddMonths(-1); var ml = hc0.Ledger.Where(e => e.Date.Year == mm0.Year && e.Date.Month == mm0.Month).ToList();
                        long inc = ml.Where(e => FinanceInfo.IsIncome(e.Kind)).Sum(e => e.Amount), exp = -ml.Where(e => FinanceInfo.IsExpense(e.Kind)).Sum(e => e.Amount);
                        var (_, body, ri, re) = Finance.MonthReport(world, hc0, mm0);
                        var totals = body.Split('\n').Where(l => l.StartsWith("| Total |")).ToList();
                        repOk &= ri == inc && re == exp && totals.Count == 2 && totals[0].Contains(inc == 0 ? "—" : Money.Format(inc)) && totals[1].Contains(exp == 0 ? "—" : Money.Format(exp)) && r0.Body.Split('\n').Count(l => l.StartsWith("| Total |")) == 2;   // gönderilen mesajın kendisi (bakiye satırı o günkü)
                        sumTxt = $"{mm0:MMMM}: gelir {Money.Format(inc)}, gider {Money.Format(exp)}, kâr/zarar {Money.Format(inc - exp)}; {body.Split('\n').Count(l => l.StartsWith("|"))} tablo satırı";
                    }
                    Console.WriteLine($"  aylık finans raporu: {reps.Count} rapor / {firsts} ay başı; {sumTxt} → {(repOk ? "OK" : "HATA")}");
                }
                {   // MAÇ GÜNÜ MESAJI: geçilen her lig haftasının başında takvim mesajı — başlık "Matchday n: Ev v Deplasman", gövdede iki takım ve yarışma, eksikler (Team news); günün öbür maçları tablosu YOK; eski tek kelimelik gövde ("MatchDay") yok
                    var cal = session.Inbox[0].Where(m => m.Kind == InboxKind.Calendar).ToList();
                    var md = cal.Where(m => m.Title.StartsWith("Matchday ")).ToList();
                    int rounds = world.Fixture.Matches.Where(m => m.Date.Date <= world.Calendar.Today.Date && m.Date.Date > settings.SeasonStart.Date).Select(m => m.Round).Distinct().Count();
                    bool mdOk = md.Count == rounds && (rounds >= 1 || quick) && md.All(m => m.Title.Contains(" v ") && m.Title.Contains(hc0.Name) && m.Body.Contains("**Team news**") && m.Body.Contains("Premier League, Matchday ") && !m.Body.Contains("Also today") && !m.Body.Split('\n').Any(l => l.StartsWith("| ")));   // günün öbür maçları yazılmaz (bir sonraki sayfa zaten onlar)
                    bool noRaw = !cal.Any(m => m.Body == "MatchDay" || m.Body == "EuroMatchDay" || m.Body == "CupMatchDay" || m.Body == "SeasonStart" || m.Body == "TransferWindowOpen" || m.Body == "TransferWindowClose" || m.Body == "SeasonEnd");
                    var other = cal.Where(m => m.Title.StartsWith("FA Cup —") || m.Title.Contains("League — Matchday") || m.Title.Contains("League — ")).ToList();   // Avrupa ve kupa günleri: yalnız oynadığımız günler, başlıkta eşleşme
                    bool otherOk = other.All(m => m.Title.Contains(": ") && m.Title.Contains(" v ") && m.Body.Contains("**Team news**"));
                    var res = session.Inbox[0].Where(m => m.Kind == InboxKind.Match && !(m.MatchKey ?? "").StartsWith(GameSession.CompBannerPrefix)).ToList();   // maç kartı anahtarı: önizleme ve sonuç mesajlarında Match.Key, dünyadaki bir maça çözülür
                    bool keyOk = md.Concat(other).Concat(res).All(m => m.MatchKey != null && world.AllMatches().Any(x => x.Key == m.MatchKey)) && res.Count >= Math.Min(rounds, 1);
                    var m0 = md.FirstOrDefault(); string first = m0 == null ? "" : m0.Body.Split(new[] { "\n\n" }, StringSplitOptions.None)[0];
                    Console.WriteLine($"  maç günü mesajı: {md.Count} lig haftası / {rounds}, Avrupa+kupa {other.Count}, maç anahtarlı sonuç mesajı {res.Count}; " + (m0 == null ? "lig henüz başlamadı" : $"ilk: \"{m0.Title}\" — {first}") + $" → {(mdOk && noRaw && otherOk && keyOk ? "OK" : "HATA")}");
                    var m1 = md.Skip(1).FirstOrDefault(); if (m1 != null) foreach (var l in m1.Body.Split('\n')) Console.WriteLine("      " + l);
                    // YEDEK SINIRI sıradaki maça göre (Tactics şeridi): sıradaki maç = kulübün en erken oynanmamış maçı; Avrupa maçıysa 12, değilse 9
                    var nx = session.NextMatch(hc0.Id); int bl = session.BenchLimit(hc0.Id);
                    var earliest = world.AllMatches().Where(x => !x.Played && x.Date.Date >= world.Calendar.Today.Date && (x.HomeClubId == hc0.Id || x.AwayClubId == hc0.Id)).Select(x => x.Date).DefaultIfEmpty(DateTime.MaxValue).Min();
                    bool euroNext = nx != null && (nx.Competition == CompetitionKind.ChampionsLeague || nx.Competition == CompetitionKind.EuropaLeague);
                    bool blOk = (nx == null ? earliest == DateTime.MaxValue && bl == 9 : nx.Date == earliest && bl == (euroNext ? 12 : 9));
                    Console.WriteLine($"  yedek sınırı (sıradaki maç): {(nx == null ? "maç yok" : $"{EuroCompetition.KindName(nx.Competition)} {nx.Date:dd.MM}")} → {bl} yedek → {(blOk ? "OK" : "HATA")}");
                }
                {   // KADRO KAYDI (Registration): lig (FA Cup da) / Avrupa listeleri, 20–25, 21 yaş ve altı muaf; son gün ilk maçtan bir gün önce; son günde geçersiz liste → MUST RESPOND + gün kilidi;
                    // sonra yalnız pencere açıkken ya da soru beklerken düzenlenir; kayıtsız oyuncu kadro sorunu, AUTO PICK yalnız uygunları seçer; satılan / U21'e inen listeden düşer
                    var lists = Registration.All.Where(l => Registration.Applies(world, hc0, l)).ToList();
                    var rdl = lists.ToDictionary(l => l, l => Registration.Deadline(world, hc0, l).Value);
                    var fm = lists.ToDictionary(l => l, l => Registration.FirstMatch(world, hc0, l).Value);
                    bool dlOk = lists.Count >= 1 && lists.All(l => rdl[l] == fm[l].AddDays(-1)) && rdl[RegList.League] == world.Fixture.Of(hc0.Id).Min(m => m.Date.Date).AddDays(-1)
                                && !lists.Contains(RegList.Cup) && !Registration.Applies(world, hc0, RegList.Cup) && Registration.ListFor(CompetitionKind.FaCup) == RegList.League   // kupa için ayrı liste yok: FA Cup lig listesiyle
                                && !Registration.Applies(world, world.SuperLigClubs.First(c => !c.IsHuman), RegList.League);
                    Console.WriteLine($"  kadro kaydı listeleri: {string.Join(" · ", lists.Select(l => $"{Registration.Name(world, hc0, l)} (ilk maç {fm[l]:dd.MM}, son gün {rdl[l]:dd.MM})"))}; yapay zekâda yok → {(dlOk ? "OK" : "HATA")}");
                    bool passed = world.Calendar.Today.Date > rdl[RegList.League].Date;
                    var seniors = world.PlayersOf(hc0).Where(p => !Registration.Exempt(p)).OrderByDescending(p => p.CurrentStars).ToList();
                    var young = world.PlayersOf(hc0).FirstOrDefault(p => Registration.Exempt(p));
                    if (!passed)
                    {   // hızlı deneme: son gün gelmedi → liste düzenlenir; 19 geçersiz, 20 geçerli, 26. reddedilir; U21 oyuncusu / başka kulübün oyuncusu reddedilir
                        var set = hc0.Registered[0]; set.Clear();
                        var res = seniors.Concat(world.PlayersOf(hc0).Where(p => Registration.Exempt(p))).Take(Registration.Max).Select(p => session.Execute(new RegistrationCommand { Seat = 0, List = 0, PlayerId = p.Id, Register = true })).ToList();
                        bool v19 = false, v20 = false; var ids = set.ToList();
                        if (ids.Count >= Registration.Min) { set.Clear(); foreach (var id in ids.Take(Registration.Min - 1)) set.Add(id); v19 = !Registration.Valid(hc0, RegList.League); set.Add(ids[Registration.Min - 1]); v20 = Registration.Valid(hc0, RegList.League); foreach (var id in ids) set.Add(id); }
                        var extra = world.PlayersOf(hc0).FirstOrDefault(p => !set.Contains(p.Id));
                        var rFull = extra != null && set.Count >= Registration.Max ? session.Execute(new RegistrationCommand { Seat = 0, List = 0, PlayerId = extra.Id, Register = true }) : null;
                        var youthP = world.YouthOf(hc0).FirstOrDefault(); var rYouth = youthP != null ? session.Execute(new RegistrationCommand { Seat = 0, List = 0, PlayerId = youthP.Id, Register = true }) : null;
                        var rOther = session.Execute(new RegistrationCommand { Seat = 0, List = 0, PlayerId = world.PlayersOf(world.GetHumanClub(1)).First().Id, Register = true });
                        bool editOk = res.All(r => r.Ok) && v19 && v20 && Registration.Valid(hc0, RegList.League) && (rFull == null || !rFull.Ok) && (rYouth == null || !rYouth.Ok) && !rOther.Ok && session.RegistrationEditable(0, RegList.League) && !session.PendingResponse(0);
                        Console.WriteLine($"  kadro kaydı (son gün öncesi): {res.Count} yazıldı, 19 geçersiz={v19}, 20 geçerli={v20}, 26. ret={(rFull == null ? "-" : (!rFull.Ok).ToString())}, U21 ret={(rYouth == null ? "-" : (!rYouth.Ok).ToString())}, başka kulüp ret={!rOther.Ok}; listede {Registration.Count(hc0, RegList.League)} → {(editOk ? "OK" : "HATA")}");
                        // SUBMIT (arayüzün yolu): bütün liste tek komutla — 19 ret, 26 ret, başka kulübün oyuncusu ret, 20–25 kabul (liste tam değişir, gelen kutusuna onay düşer); paket gidip gelince aynı
                        if (seniors.Count >= Registration.Max + 1)
                        {
                            int inbox0 = session.Inbox[0].Count;
                            var r19 = session.Execute(new RegistrationCommand { Seat = 0, List = 0, Ids = seniors.Take(Registration.Min - 1).Select(p => p.Id).ToArray() });
                            var r26 = session.Execute(new RegistrationCommand { Seat = 0, List = 0, Ids = seniors.Take(Registration.Max + 1).Select(p => p.Id).ToArray() });
                            var rX = session.Execute(new RegistrationCommand { Seat = 0, List = 0, Ids = seniors.Take(Registration.Min - 1).Select(p => p.Id).Append(world.PlayersOf(world.GetHumanClub(1)).First().Id).ToArray() });
                            var want = seniors.Skip(1).Take(Registration.Min + 2).Select(p => p.Id).ToArray();
                            var r22 = session.Execute(new RegistrationCommand { Seat = 0, List = 0, Ids = want });
                            var rt = SuperLig.Core.Net.CommandCodec.Decode(SuperLig.Core.Net.CommandCodec.Encode(new RegistrationCommand { Seat = 0, List = 0, Ids = want })) as RegistrationCommand;
                            bool subOk = !r19.Ok && !r26.Ok && !rX.Ok && r22.Ok && hc0.Registered[0].SetEquals(want) && session.Inbox[0].Count == inbox0 + 1 && session.Inbox[0].Last().Title.Contains("submitted")
                                         && rt != null && rt.Ids != null && rt.Ids.SequenceEqual(want) && (SuperLig.Core.Net.CommandCodec.Decode(SuperLig.Core.Net.CommandCodec.Encode(new RegistrationCommand { Seat = 0, List = 0, AutoFill = true })) as RegistrationCommand)?.Ids == null;
                            Console.WriteLine($"  kadro kaydı SUBMIT: 19 ret={!r19.Ok}, 26 ret={!r26.Ok}, başka kulüp ret={!rX.Ok}, 22 kabul={r22.Ok} (listede {Registration.Count(hc0, RegList.League)}), onay mesajı={session.Inbox[0].Count == inbox0 + 1}, paket={rt?.Ids?.Length} → {(subOk ? "OK" : "HATA")}");
                        }
                    }
                    else
                    {   // tam deneme: son gün geçti — Cont yardımcısı soruyu kendiliğinden doldurdu (geçerli); şimdi kilitli (pencere kapalı); liste boşaltılıp sorulunca gün kilitlenir, soru beklerken düzenlenir, dolunca açılır
                        bool filled = lists.Where(l => world.Calendar.Today.Date > rdl[l].Date).All(l => Registration.Valid(hc0, l));
                        bool locked = !session.RegistrationEditable(0, RegList.League) && !session.Execute(new RegistrationCommand { Seat = 0, List = 0, PlayerId = seniors[0].Id, Register = false }).Ok;
                        var keep = hc0.Registered[0].ToList(); hc0.Registered[0].Clear();
                        session.AskRegistrations();
                        bool asked = session.RegistrationPending(0, RegList.League);
                        var rc = session.Execute(new ContinueCommand { Seat = 0 }); bool blocked = !rc.Ok && rc.Message.Contains("registration");
                        var r1 = session.Execute(new RegistrationCommand { Seat = 0, List = 0, PlayerId = seniors[0].Id, Register = true });
                        var rA = session.Execute(new RegistrationCommand { Seat = 0, List = 0, AutoFill = true });
                        bool resolved = rA.Ok && Registration.Valid(hc0, RegList.League) && !session.RegistrationPending(0, RegList.League) && !session.PendingResponse(0);
                        hc0.Registered[0].Clear(); foreach (var id in keep) hc0.Registered[0].Add(id);
                        Console.WriteLine($"  kadro kaydı (son gün sonrası): listeler dolu={filled} ({string.Join(" · ", lists.Select(l => $"{Registration.Name(world, hc0, l)} {Registration.Count(hc0, l)}"))}), kilitli={locked}, boşaltınca soru={asked}, Continue engeli={blocked}, soru beklerken yazma={r1.Ok}, otomatik dolunca kapandı={resolved} → {(filled && locked && asked && blocked && r1.Ok && resolved ? "OK" : "HATA")}");
                    }
                    // UYGUNLUK: listede olmayan muaf olmayan oyuncu lig maçında uygun değil (hazırlıkta uygun), muaf olan uygun; AUTO PICK onu seçmez; kadroda olursa sorun yazılır
                    var outP = seniors.FirstOrDefault(p => !hc0.Registered[0].Contains(p.Id)) ?? seniors.Last();
                    bool removed = hc0.Registered[0].Remove(outP.Id);
                    var lineupR = Lineup.AutoPick(world, hc0, comp: CompetitionKind.SuperLig);
                    var withP = Lineup.AutoPick(world, hc0); bool inPlain = withP.SlotOf(outP.Id) != "-";
                    var probs = withP.Problems(world, hc0, CompetitionKind.SuperLig);
                    bool elOk = !Registration.Eligible(world, hc0, outP, CompetitionKind.SuperLig) && Registration.Eligible(world, hc0, outP, CompetitionKind.Friendly) && (young == null || Registration.Eligible(world, hc0, young, CompetitionKind.SuperLig))
                                && lineupR.SlotOf(outP.Id) == "-" && lineupR.StarterCount == 11 && (!inPlain || probs.Any(x => x.Contains("not registered")));
                    if (removed) hc0.Registered[0].Add(outP.Id);
                    Console.WriteLine($"  uygunluk: {outP.Name} ({outP.Age}) listesiz → lig uygun değil, hazırlık uygun; {(young == null ? "muaf yok" : $"{young.Name} ({young.Age}) muaf")}; AUTO PICK dışarıda bıraktı={lineupR.SlotOf(outP.Id) == "-"}, 11 dolu={lineupR.StarterCount == 11}{(inPlain ? $", kadroya girince sorun=\"{probs.FirstOrDefault(x => x.Contains("not registered"))}\"" : "")} → {(elOk ? "OK" : "HATA")}");   // ikinci hafta: sıra, form, önceki karşılaşma ve eksikler görünsün
                }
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
                int nlBase = hc0.Stadium.Section("NL").BasePrice;
                var r1 = session.Execute(new TicketPriceCommand { Seat = 0, Section = "NL", Price = nlBase * 2 });   // tabanın 2 katı: talep düşmeli; fiyat eşine (SL) de yazılır — karşılıklı tribünler simetrik
                bool twinOk = hc0.Stadium.Section("SL").Price == nlBase * 2 && hc0.Stadium.Section("NU").Price == hc0.Stadium.Section("NU").BasePrice && hc0.Stadium.Section("WL").Price == hc0.Stadium.Section("WL").BasePrice;
                var r2 = session.Execute(new TicketPriceCommand { Seat = 0, Section = "NL", Price = 1000 });
                var r3 = session.Execute(new TicketPriceCommand { Seat = 0, Section = "XX", Price = 50 });
                var exp1 = next != null ? Attendance.Expected(world, next) : (0, 0L);
                session.Execute(new TicketPriceCommand { Seat = 0, Section = "SL", Price = nlBase });   // tabana geri (eşinden: SL → NL de)
                bool priceOk = r1.Ok && !r2.Ok && !r3.Ok && twinOk && hc0.Stadium.Section("NL").Price == nlBase && hc0.Stadium.Section("SL").Price == nlBase && (next == null || exp1.Item1 < exp0.Item1);
                Console.WriteLine($"Seyirci ({pl.Count} lig maçı): ortalama doluluk %{avgFill * 100:0}; lider {world.GetClub(ranked2[0]).Name} {FillOf(ranked2[0])} · orta {world.GetClub(ranked2[ranked2.Count / 2]).Name} {FillOf(ranked2[ranked2.Count / 2])} · sonuncu {world.GetClub(ranked2[ranked2.Count - 1]).Name} {FillOf(ranked2[ranked2.Count - 1])} (parantez: başarı)");
                Console.WriteLine($"  {hc0.Name} ev maçları: " + string.Join(" · ", myHome.Select(m => $"{m.Attendance:N0} {Money.Format(m.Gate)}")) + $"; defter satırları eşleşti={gateRows}" + (next != null ? $"; sonraki ev maçı tahmini {exp0.Item1:N0} / {Money.Format(exp0.Item2)} → NL + SL €{nlBase * 2} ile {exp1.Item1:N0} / {Money.Format(exp1.Item2)}" : ""));
                Console.WriteLine(quick && pl.Count == 0 ? "  seyirci: atlandı (hızlı mod, lig maçı oynanmadı)" : (allAtt && gateRows && priceOk) ? "  seyirci: OK" : "  seyirci: HATA");
            }
            // STADLAR: yapay zekâ kulüpleri gerçek stad (ad + kapasite) ya da kadro değerinden üretilen; insan kulüpleri ayardaki kapasite; hiçbir maç tam dolu değil (doluysa 5–50 boş)
            {
                var ai = world.Clubs.Where(c => !c.IsHuman).ToList();
                int real = ai.Count(c => SuperLig.Core.Data.StadiumData.TryGet(c, out _, out var cap0) && c.Stadium.Capacity == cap0);
                var mu = world.Clubs.FirstOrDefault(c => c.Name == "Manchester United");
                bool humansOk = world.Clubs.Where(c => c.IsHuman).All(c => c.Stadium.Capacity == GameConfig.Current.StadiumCapacity);
                var gc = new Club { Id = 999999, Name = "Test Generated FC", LeagueKey = "Nowhere - Test" };
                int g1 = SuperLig.Core.Data.StadiumData.Generate(world, gc), g2 = SuperLig.Core.Data.StadiumData.Generate(world, gc);
                bool genOk = g1 == g2 && g1 % 100 == 0 && g1 >= GameConfig.Current.StadiumGenRange[0] && g1 <= GameConfig.Current.StadiumGenRange[1];
                var played = world.AllMatches().Where(m => m.Played && m.Attendance > 0).ToList();
                int full = played.Count(m => m.Attendance >= (world.GetClub(m.HomeClubId)?.Stadium.Capacity ?? int.MaxValue));
                var near = played.Select(m => (world.GetClub(m.HomeClubId)?.Stadium.Capacity ?? 0) - m.Attendance).Where(d => d > 0 && d <= 50).ToList();
                bool nearOk = near.All(d => d >= 5);
                var bySize = ai.OrderByDescending(c => c.Stadium.Capacity).ToList();
                // eski kayıt göçü: hepsi 50.000 olan yapay zekâ stadı yeniden verilir
                var probe = mu ?? ai[0]; var keep = probe.Stadium; string keepName = probe.StadiumName;
                probe.Stadium = Stadium.Default(50000); SuperLig.Core.Data.StadiumData.Assign(world); bool migr = probe.Stadium.Capacity == keep.Capacity && probe.StadiumName == keepName;
                Console.WriteLine($"Stadlar: {ai.Count} yapay zekâ kulübü — {real} gerçek (tablo {SuperLig.Core.Data.StadiumData.Count}), {ai.Count - real} üretilen; " +
                    (mu != null ? $"{mu.Name} {mu.StadiumName} {mu.Stadium.Capacity:N0}; " : "") + $"en büyük {bySize[0].Name} {bySize[0].Stadium.Capacity:N0}, en küçük {bySize[^1].Name} {bySize[^1].Stadium.Capacity:N0}; " +
                    $"farklı kapasite {ai.Select(c => c.Stadium.Capacity).Distinct().Count()}; üretilen örnek {g1:N0}; oynanmış {played.Count} maç: tam dolu {full}, 5–50 eksik dolu {near.Count}");
                Console.WriteLine(real == ai.Count && humansOk && genOk && full == 0 && nearOk && migr && mu?.Stadium.Capacity == 74244 ? "  stadlar: OK" : "  stadlar: HATA");
            }
            // KULÜP RENKLERİ: yapay zekâ kulüpleri gerçek renkleriyle (tablo), tabloda olmayanlar paletten (varsayılan mavi-beyaz kalmaz); lig ve Avrupa kupası kulüplerinin hepsi tabloda; eski kayıt göçü
            {
                var ai = world.Clubs.Where(c => !c.IsHuman).ToList();
                int real = ai.Count(c => SuperLig.Core.Data.ClubColors.TryGet(c.Name, out _, out _));
                var leagueAi = world.SuperLigClubs.Where(c => !c.IsHuman).ToList();
                var euro = world.EuroCompetitions.SelectMany(e => e.ClubIds).Distinct().Select(world.GetClub).Where(c => c != null && !c.IsHuman).ToList();
                var cup = (world.FaCup?.ClubIds ?? Enumerable.Empty<int>()).Select(world.GetClub).Where(c => c != null && !c.IsHuman).ToList();
                int leagueReal = leagueAi.Count(c => SuperLig.Core.Data.ClubColors.TryGet(c.Name, out _, out _)), euroReal = euro.Count(c => SuperLig.Core.Data.ClubColors.TryGet(c.Name, out _, out _)), cupReal = cup.Count(c => SuperLig.Core.Data.ClubColors.TryGet(c.Name, out _, out _));
                bool noneDefault = ai.All(c => !(c.PrimaryColor == "#3B5BDB" && c.SecondaryColor == "#FFFFFF"));
                int distinct = ai.Select(c => c.PrimaryColor + c.SecondaryColor).Distinct().Count();
                var fb = world.Clubs.FirstOrDefault(c => c.Name == "Fenerbahçe"); var hum = world.GetHumanClub(0); string hp = hum.PrimaryColor, hs = hum.SecondaryColor;
                var probe = ai[0]; string keepP = probe.PrimaryColor, keepS = probe.SecondaryColor; probe.PrimaryColor = "#3B5BDB"; probe.SecondaryColor = "#FFFFFF";
                SuperLig.Core.Data.ClubColors.Assign(world); bool migr = probe.PrimaryColor == keepP && probe.SecondaryColor == keepS && hum.PrimaryColor == hp && hum.SecondaryColor == hs;
                Console.WriteLine($"Kulüp renkleri: {ai.Count} yapay zekâ kulübü — {real} tablodan (tablo {SuperLig.Core.Data.ClubColors.Count}), {ai.Count - real} paletten; lig {leagueReal}/{leagueAi.Count}, Avrupa {euroReal}/{euro.Count}, FA Cup {cupReal}/{cup.Count}; " +
                    $"farklı çift {distinct}; {(fb != null ? $"{fb.Name} {fb.PrimaryColor}/{fb.SecondaryColor}; " : "")}eski kayıt göçü={migr}, insan kulübü değişmedi={hum.PrimaryColor == hp}");
                Console.WriteLine(noneDefault && leagueReal == leagueAi.Count && euroReal == euro.Count && cupReal == cup.Count && migr && fb?.PrimaryColor == "#0A2240" ? "  kulüp renkleri: OK" : "  kulüp renkleri: HATA");
            }
            // HAZIRLIK MAÇI SAYAÇLARI ve MAÇ FORMU YORGUNLUĞU: genel sayaçlar (Apps, SubApps, Goals, Assists) = resmî yarışma kayıtlarının toplamı (hazırlık yalnız kendi kaydında); SharpnessTire ölçeği
            {
                int fr = (int)CompetitionKind.Friendly, bad = 0, withFr = 0;
                foreach (var p in world.Players)
                {
                    var off = p.CompStats.Where(kv => kv.Key != fr).Select(kv => kv.Value).ToList();
                    if (p.StatsIn(fr) != null) withFr++;
                    if (p.Apps != off.Sum(c => c.Apps) || p.SubApps != off.Sum(c => c.SubApps) || p.Goals != off.Sum(c => c.Goals) || p.Assists != off.Sum(c => c.Assists)) bad++;
                }
                int playedFr = world.AllMatches().Count(m => m.Played && m.Competition == CompetitionKind.Friendly);
                double t85 = MatchRatings.SharpnessTire(85), t70 = MatchRatings.SharpnessTire(70), t50 = MatchRatings.SharpnessTire(50), t0 = MatchRatings.SharpnessTire(0), t100 = MatchRatings.SharpnessTire(100);
                bool tireOk = t100 == 1.0 && t85 == 1.0 && t70 > 1.03 && t70 < 1.04 && t50 > 1.07 && t50 < 1.08 && Math.Abs(t0 - 1.18) < 1e-9;
                Console.WriteLine($"Hazırlık sayaçları: oynanmış hazırlık maçı {playedFr}, hazırlık kaydı olan oyuncu {withFr}, genel sayacı resmî toplamdan farklı {bad} · maç formu yorgunluğu ×{t100:0.00} (100) ×{t85:0.00} (85) ×{t70:0.00} (70) ×{t50:0.00} (50) ×{t0:0.00} (0)");
                Console.WriteLine(bad == 0 && tireOk ? "  hazırlık sayaçları / maç formu yorgunluğu: OK" : "  hazırlık sayaçları / maç formu yorgunluğu: HATA");
            }
            // SCOUT TAHMİNİ: tam raporlu oyuncu "scouted" görünür; değerler tek sayı ama seviyeye göre sapmalı; seviye 5'te tam; deterministik; imzalanınca gerçek
            {
                var t2 = targets[2];
                var attrs = Enum.GetValues(typeof(Attr)).Cast<Attr>().Where(a => t2.Attributes[a] > 0).ToList();
                int Dev(Club v) => attrs.Count(a => Knowledge.AttrRange(world, v, t2, a).low != t2.Attributes.Fm(a));
                int dev1 = Dev(hc0), dev1b = Dev(hc0);
                var (eca, _) = Knowledge.CaRange(world, hc0, t2); var (epa, _) = Knowledge.PaRange(world, hc0, t2);
                double saveLevel = hc0.ScoutLevel;   // scout seviyesi artık personelden (StaffEffects); deneme için doğrudan yazılır, sonra geri
                hc0.ScoutLevel = 5; int dev5 = Dev(hc0);
                hc0.ScoutLevel = 1; int devMin = Dev(hc0);
                int maxAbs = attrs.Max(a => Math.Abs(Knowledge.AttrRange(world, hc0, t2, a).low - t2.Attributes.Fm(a)));
                hc0.ScoutLevel = saveLevel;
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
                if (el != null && cl != null)
                {   // katılımcılar: gerçek 2026–27 lig evreleri — ŞL'nin veri setinde olan 34'ü + yerine geçen 2; AL'nin veri setinde olan 33'ü (insan sayısı kadar en zayıfı çıkmış) + yerine geçen 3 + insanlar
                    var clNames = new System.Collections.Generic.HashSet<string>(cl.ClubIds.Select(id => world.GetClub(id).Name)); var elNames = new System.Collections.Generic.HashSet<string>(el.ClubIds.Select(id => world.GetClub(id).Name));
                    int clReal = SuperLig.Core.WorldGen.EuroDraw.ChampionsLeagueReal.Count(x => clNames.Contains(x.name)), elReal = SuperLig.Core.WorldGen.EuroDraw.EuropaLeagueReal.Count(x => elNames.Contains(x.name));
                    int clInData = SuperLig.Core.WorldGen.EuroDraw.ChampionsLeagueReal.Count(x => world.Clubs.Any(c => c.Name == x.name)), elInData = SuperLig.Core.WorldGen.EuroDraw.EuropaLeagueReal.Count(x => world.Clubs.Any(c => c.Name == x.name));
                    int humansN = world.Clubs.Count(c => c.IsHuman); var subsCl = cl.ClubIds.Select(id => world.GetClub(id)).Where(c => !SuperLig.Core.WorldGen.EuroDraw.ChampionsLeagueReal.Any(x => x.name == c.Name)).Select(c => c.Name).ToList();
                    var subsEl = el.ClubIds.Select(id => world.GetClub(id)).Where(c => !c.IsHuman && !SuperLig.Core.WorldGen.EuroDraw.EuropaLeagueReal.Any(x => x.name == c.Name)).Select(c => c.Name).ToList();
                    bool humansInEl = world.Clubs.Where(c => c.IsHuman).All(c => el.ClubIds.Contains(c.Id)) && !world.Clubs.Any(c => c.IsHuman && cl.ClubIds.Contains(c.Id));
                    bool fieldOk = clReal == clInData && clNames.Count == 36 && elNames.Count == 36 && humansInEl && !clNames.Overlaps(elNames) && elReal + subsEl.Count == 36 - humansN && clNames.Contains("Pafos") == false;
                    Console.WriteLine($"  katılımcılar (gerçek 2026–27): ŞL {clReal}/{clInData} gerçek + yerine {string.Join(", ", subsCl)}; AL {elReal} gerçek (veri setinde {elInData} + yerine geçen 3 = 36, en zayıf {humansN} çıktı; kalan yerine geçen: {string.Join(", ", subsEl)}) + {humansN} insan; çıkanlar: {string.Join(", ", SuperLig.Core.WorldGen.EuroDraw.EuropaLeagueReal.Where(x => world.Clubs.Any(c => c.Name == x.name) && !elNames.Contains(x.name)).Select(x => x.name))} → {(fieldOk ? "OK" : "HATA")}");
                }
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
                    {   // eleme skoru her zaman LowId – HighId: kazanan skorda önde (penaltı hariç) — tek maçlı finalde ev sahibi HighId, skor eskiden ev–deplasman sırasıyla yazılıp kazananla çelişiyordu
                        var ties = el.Rounds.SelectMany(r => r.Ties).Where(t => t.Decided).ToList();
                        bool aggOk = ties.Count > 0 && ties.All(t => { var g = t.Aggregate.Split('-'); int gl = int.Parse(g[0]), gh = int.Parse(g[1]); return t.PenaltyWinnerId.HasValue ? gl == gh : (t.WinnerId == t.LowId) == (gl > gh); });
                        var fin = el.Rounds.Last().Ties[0];
                        Console.WriteLine($"  eleme skoru yönü: {ties.Count} eşleşme; final {world.GetClub(fin.LowId)?.Name} {fin.Aggregate} {world.GetClub(fin.HighId)?.Name} (ev sahibi {world.GetClub(fin.First.HomeClubId)?.Name}) → şampiyon {world.GetClub(el.WinnerId ?? 0)?.Name} → {(aggOk ? "OK" : "HATA")}");
                    }
                    // Geri al (kayıt testi temiz kalsın): sonuçları sil, turları boşalt
                    foreach (var m in randomly) { m.Played = false; m.HomeGoals = m.AwayGoals = 0; }   // yalnızca rastgele oynatılanlar (motorun gerçek sonuçları kalır)
                    el.Rounds.Clear(); el.Stage = SuperLig.Core.Sim.EuroStage.LeaguePhase; el.WinnerId = null;

                    // FA CUP: 3. tur alanı — verinin Premier League ve Championship kulüpleri + alt liglerden kurayla 20 (64; ligimizin kulüpleri girer, en zayıflar düşer), her tur tek maç, yarı final ve final Wembley; rastgele sonuçlarla finale kadar
                    var fa = world.FaCup;
                    Console.WriteLine(fa == null ? "  HATA: FA Cup kurulmamış" : $"  {fa.Name}: {fa.ClubIds.Count} takım (Süper Lig {fa.ClubIds.Count(id => world.GetClub(id).InSuperLig)}, Championship {fa.ClubIds.Count(id => world.GetClub(id).InChampionship)}), 3. tur {fa.Rounds[0].Ties.Count} maç {fa.Rounds[0].Ties[0].First.Date:ddd dd.MM.yyyy}; yarı {fa.Dates[4]:ddd dd.MM}; final {fa.Dates[5]:ddd dd.MM.yyyy}");
                    if (fa != null)
                    {
                        int realIn = EuroDraw.FaCupReal(world, new System.Collections.Generic.HashSet<int>(), null).Count(c => fa.ClubIds.Contains(c.Id)), humansIn = fa.ClubIds.Count(id => world.GetClub(id).IsHuman), leagueIn = fa.ClubIds.Count(id => world.GetClub(id).InSuperLig);
                        bool fieldOk = fa.ClubIds.Count == 64 && leagueIn == world.SuperLigClubIds.Count && realIn >= 64 - 3 - humansIn - (world.SuperLigClubIds.Count - leagueIn) && fa.Rounds[0].Ties.All(t => t.Second == null)
                                    && fa.Dates.Length == 6 && fa.Dates[5].DayOfWeek == DayOfWeek.Saturday && fa.Dates[5] > world.Fixture.Matches.Max(m => m.Date) && fa.Dates.Take(5).All(d => d.DayOfWeek == DayOfWeek.Wednesday);
                        Console.WriteLine($"  alan: kuralın verdiği 64 kulüpten {realIn}'i alanda, insan {humansIn}, ligin tamamı {leagueIn}/{world.SuperLigClubIds.Count}; hepsi tek maç; final cumartesi ligden sonra → {(fieldOk ? "OK" : "HATA")}");
                        var ft = fa.Rounds[0].Ties.First(t => t.LowId == h0.Id || t.HighId == h0.Id);
                        Console.WriteLine($"  {h0.Name} 3. tur: {world.GetClub(ft.LowId).Name} v {world.GetClub(ft.HighId).Name}; takvimde FA Cup olayı {world.Calendar.Events.Count(e => e.Type == SuperLig.Core.Sim.CalendarEventType.CupMatchDay)}; kura mesajı {(session.Inbox[0].Any(m => m.Title.StartsWith("FA Cup third round draw")) ? "var" : "YOK")}");
                        var faLog = new System.Collections.Generic.List<string>(); var faSim = new Random(13); int g3 = 0;
                        while (fa.Stage != SuperLig.Core.Sim.CupStage.Finished && g3++ < 20)
                        {
                            if (!fa.TryAdvance(faSim, faLog)) foreach (var t in fa.CurrentRound.Ties) { Play(t.First); Play(t.Second); }
                        }
                        var sfm = fa.Rounds.First(r => r.Stage == SuperLig.Core.Sim.CupStage.SemiFinals).Ties[0].First; var fnm = fa.Rounds.First(r => r.Stage == SuperLig.Core.Sim.CupStage.Final).Ties[0].First;
                        bool neutralOk = SuperLig.Core.Sim.DomesticCup.IsNeutral(sfm) && SuperLig.Core.Sim.DomesticCup.IsNeutral(fnm) && !SuperLig.Core.Sim.DomesticCup.IsNeutral(fa.Rounds[0].Ties[0].First) && SuperLig.Core.Sim.Attendance.StadiumOf(world, fnm).Capacity == 90000 && SuperLig.Core.Sim.DomesticCup.MatchLabel(fnm) == "Final · Wembley";
                        var (hin, ain, _) = session.MatchInputs(fnm); bool noHome = !hin.Home && !ain.Home;
                        Console.WriteLine($"  tarafsız saha: yarı final ve final Wembley (90.000), 3. tur değil, finalde ev sahibi bayrağı yok={noHome} → {(neutralOk && noHome ? "OK" : "HATA")}");
                        Console.WriteLine("  " + string.Join(" → ", fa.Rounds.Select(r => $"{r.Name} ({r.Ties.Count}{(r.Stage == SuperLig.Core.Sim.CupStage.SemiFinals && r.Ties[0].Second != null ? ", rövanşlı" : "")})")) + $"; şampiyon {world.GetClub(fa.WinnerId ?? 0)?.Name}; penaltıyla biten {fa.Rounds.Sum(r => r.Ties.Count(t => t.PenaltyWinnerId.HasValue))}");
                        var ko = fa.KnockedOut(h0.Id);
                        Console.WriteLine($"  {h0.Name}: {(ko == null ? "şampiyon" : $"{ko.Value.round.Name} turunda {world.GetClub(ko.Value.tie.WinnerId.Value).Name} tarafından elendi ({ko.Value.tie.Aggregate})")}");
                        // Geri al
                        fa.Rounds.RemoveRange(1, fa.Rounds.Count - 1); fa.Stage = SuperLig.Core.Sim.CupStage.ThirdRound; fa.WinnerId = null;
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
                // Geri alma (Tactics UNDO): kadronun anlık görüntüsü Restore ile geri yazılır; bozuk / yabancı oyunculu paket reddedilir
                {
                    string Pack(SuperLig.Core.Sim.Lineup l) => string.Join(";", l.Slots.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}:{kv.Value}"));
                    string snap = Pack(hc0.Lineup), form0r = hc0.Lineup.FormationName;
                    session.Execute(new LineupCommand { Seat = 0, Op = LineupOp.SetFormation, Formation = "4-3-3" });
                    session.Execute(new LineupCommand { Seat = 0, Op = LineupOp.Drop, PlayerId = hc0.Lineup.PlayerAt("GK").Value });
                    bool changed = Pack(hc0.Lineup) != snap;
                    var rr = session.Execute(new LineupCommand { Seat = 0, Op = LineupOp.Restore, Slot = snap });
                    bool back = rr.Ok && Pack(hc0.Lineup) == snap && hc0.Lineup.FormationName == form0r;
                    int foreign = world.Players.First(p => p.ClubId.HasValue && p.ClubId != hc0.Id).Id;
                    bool badForeign = !session.Execute(new LineupCommand { Seat = 0, Op = LineupOp.Restore, Slot = $"{foreign}:GK" }).Ok;
                    int g = hc0.Lineup.PlayerAt("GK").Value, o = hc0.Lineup.PlayerAt("S1").Value;
                    bool badDup = !session.Execute(new LineupCommand { Seat = 0, Op = LineupOp.Restore, Slot = $"{g}:GK;{o}:GK" }).Ok && !session.Execute(new LineupCommand { Seat = 0, Op = LineupOp.Restore, Slot = $"{g}:XX" }).Ok;
                    bool intact = Pack(hc0.Lineup) == snap;
                    Console.WriteLine($"  geri alma: değişti={changed}, geri döndü={back} ({form0r}), yabancı oyuncu reddedildi={badForeign}, bozuk paket reddedildi={badDup}, kadro bozulmadı={intact} → " + (changed && back && badForeign && badDup && intact ? "OK" : "HATA"));
                }
                // BEST XI (Squad Planner): seçili dizilişte yıldız toplamını en büyük yapan 11 — Quick Pick'ten kötü olamaz; 16 kişilik alt kümede bit-maskeli DP ile doğrulanır; "o olmazsa" tutarlı; deterministik; yedekler 9 + kaleci
                {
                    var sq = world.PlayersOf(hc0).ToList(); string xf = "4-3-3";
                    var bx = SuperLig.Core.Rating.BestXi.Solve(sq, xf); var bx2 = SuperLig.Core.Rating.BestXi.Solve(sq, xf);
                    var auto = SuperLig.Core.Sim.Lineup.AutoPick(world, hc0, xf);
                    double autoStars = auto.Slots.Where(kv => SuperLig.Core.Sim.Lineup.IsPitchCode(kv.Value)).Sum(kv => PositionFit.StarsAtSlot(world.GetPlayer(kv.Key), kv.Value));
                    var sub = sq.OrderByDescending(x => x.Ovr).Take(16).ToList(); var slots = SuperLig.Core.Sim.Lineup.FormationSlots(xf).Select(SuperLig.Core.Sim.Lineup.Slot).ToList();
                    var bxs = SuperLig.Core.Rating.BestXi.Solve(sub, xf, false);
                    double[] dp = new double[1 << sub.Count]; for (int msk = 1; msk < dp.Length; msk++) dp[msk] = double.NegativeInfinity;   // dp[mask] = ilk popcount(mask) yere mask'teki oyuncular
                    for (int msk = 0; msk < dp.Length; msk++)
                    {
                        if (double.IsNegativeInfinity(dp[msk])) continue; int k = System.Numerics.BitOperations.PopCount((uint)msk); if (k >= slots.Count) continue;
                        for (int j = 0; j < sub.Count; j++) { if ((msk & (1 << j)) != 0) continue; double sc = SuperLig.Core.Rating.BestXi.Score(sub[j], slots[k]); if (sc < 0) continue; int nm = msk | (1 << j); if (dp[msk] + sc > dp[nm]) dp[nm] = dp[msk] + sc; }
                    }
                    double dpBest = Enumerable.Range(0, dp.Length).Where(mk => System.Numerics.BitOperations.PopCount((uint)mk) == slots.Count).Max(mk => dp[mk]);
                    double hungBest = bxs.Picks.Where(pk => pk.Player != null).Sum(pk => pk.Stars * 1000 + pk.Ovr);
                    bool same = bx.Picks.Select(pk => pk.Player?.Id ?? -1).SequenceEqual(bx2.Picks.Select(pk => pk.Player?.Id ?? -1));
                    bool coverOk = bx.Picks.Where(pk => pk.Player != null).All(pk => { var w = SuperLig.Core.Rating.BestXi.Solve(sq.Where(x => x.Id != pk.Player.Id), xf, false); return !w.Picks.Any(q => q.Player?.Id == pk.Player.Id) && pk.IfOut.All(c => (w.Picks.First(q => q.Slot == c.slot).Player?.Id ?? -1) == (c.player?.Id ?? -1)); });
                    var bench = SuperLig.Core.Rating.BestXi.Bench(bx, sq);
                    int benchPool = sq.Count(x => x.Available && !bx.Picks.Any(pk => pk.Player?.Id == x.Id));   // yedek havuzu: müsait ve 11'de olmayan (Best XI sakatı da sayabilir — müsait − 11 değil)
                    bool benchOk = bench.Count == Math.Min(Lineup.BenchSize, benchPool) && bench.Any(x => x.IsGoalkeeper) && !bench.Any(x => bx.Picks.Any(pk => pk.Player?.Id == x.Id));
                    bool gkOk = bx.Picks.All(pk => pk.Player == null || pk.PitchSlot.IsGk == pk.Player.IsGoalkeeper);
                    Console.WriteLine($"  Best XI {xf}: {bx.Filled}/11, toplam {bx.TotalStars:0.0}★ (ort. {bx.AverageStars:0.00}) vs Quick Pick {autoStars:0.0}★; 16'lık alt küme Macar {hungBest:0} = DP {dpBest:0}; deterministik={same}; o-olmazsa tutarlı={coverOk}; kaleci kuralı={gkOk}; yedek {bench.Count} (kaleci var={bench.Any(x => x.IsGoalkeeper)}); 11: " + string.Join(", ", bx.Picks.Select(pk => $"{pk.Slot} {pk.Player?.Name.Split(' ').Last() ?? "—"} {pk.Stars:0.#}★")) + " · dışarıda ilk: " + string.Join(", ", bx.Rest.Take(3).Select(x => $"{x.player.Name.Split(' ').Last()} ({x.slot} {x.stars:0.#}★)")));
                    Console.WriteLine(bx.Filled == 11 && bx.TotalStars >= autoStars - 1e-9 && Math.Abs(hungBest - dpBest) < 1e-6 && same && coverOk && benchOk && gkOk ? "  best XI: OK"
                        : $"  best XI: HATA (11 dolu={bx.Filled == 11}, ≥ Quick Pick={bx.TotalStars >= autoStars - 1e-9}, Macar=DP={Math.Abs(hungBest - dpBest) < 1e-6}, deterministik={same}, o-olmazsa={coverOk}, yedek={benchOk} [{bench.Count} / havuz {benchPool}], kaleci={gkOk})");
                    // AUTO PICK = aynı çözücü (oynayabilenler, kondisyon cezası): kondisyon 100 sayılınca Best XI ile aynı toplam; yapay zekâ algı sapması: seed'e göre deterministik, seedler arasında kadro değişir, kayıp küçük
                    {
                        var availP = sq.Where(x => x.Available).ToList();
                        var saved = availP.ToDictionary(x => x.Id, x => x.Condition); foreach (var x in availP) x.Condition = 100;
                        double StarsOf(SuperLig.Core.Sim.Lineup l) => l.Slots.Where(kv => SuperLig.Core.Sim.Lineup.IsPitchCode(kv.Value)).Sum(kv => PositionFit.StarsAtSlot(world.GetPlayer(kv.Key), kv.Value));
                        var exact = SuperLig.Core.Rating.BestXi.Solve(availP, xf, false); double autoFull = StarsOf(SuperLig.Core.Sim.Lineup.AutoPick(world, hc0, xf));
                        var noisy = Enumerable.Range(1, 12).Select(k => SuperLig.Core.Sim.Lineup.AutoPick(world, hc0, xf, 0, k * 7919 + 13, 4.0)).ToList();
                        string Key(SuperLig.Core.Sim.Lineup l) => string.Join(",", l.Slots.Where(kv => SuperLig.Core.Sim.Lineup.IsPitchCode(kv.Value)).OrderBy(kv => kv.Value).Select(kv => kv.Key + ":" + kv.Value));
                        int distinct = noisy.Select(Key).Distinct().Count(); double noisyAvg = noisy.Average(StarsOf), noisyMin = noisy.Min(StarsOf);
                        bool det = Key(SuperLig.Core.Sim.Lineup.AutoPick(world, hc0, xf, 0, 555, 4.0)) == Key(SuperLig.Core.Sim.Lineup.AutoPick(world, hc0, xf, 0, 555, 4.0));
                        var (js1, acc1) = AiTactics.Judgement(world, hc0, world.SuperLigClubs.First(c => c.Id != hc0.Id), world.Calendar.Today); var (js2, acc2) = AiTactics.Judgement(world, hc0, world.SuperLigClubs.First(c => c.Id != hc0.Id), world.Calendar.Today.AddDays(7));
                        foreach (var x in availP) x.Condition = saved[x.Id];
                        bool ok = Math.Abs(autoFull - exact.TotalStars) < 1e-9 && distinct >= 3 && noisyAvg >= exact.TotalStars - 3.0 && noisyMin >= exact.TotalStars - 6.0 && det && acc1 >= 0.80 && acc1 <= 0.95 && acc2 >= 0.80 && acc2 <= 0.95 && js1 != js2;   // σ 4 algıyla 12 seed: ortalama kayıp ≤ 3★, en kötü ≤ 6★
                        Console.WriteLine($"  AUTO PICK = çözücü: kondisyon 100'de {autoFull:0.0}★ = Best XI {exact.TotalStars:0.0}★; algı sapması σ 4: 12 seed'de {distinct} farklı 11, ort. {noisyAvg:0.0}★ (en az {noisyMin:0.0}★), deterministik={det}; isabet bugün %{acc1 * 100:0}, 7 gün sonra %{acc2 * 100:0} → {(ok ? "OK" : "HATA")}");
                    }
                }
                // Yapay zekâ sakatlık krizi + rotasyon: A takımında oynayabilen saha oyuncusu 16'nın altına düşünce U21 havuza girer; dinlenme süzgeci (kondisyon ≥ 78) A takımına uygulanır,
                // U21 (hep dinç) süzgeçten sonra eklenir → ilk 11 yorgun A takımıyla kurulur, U21 yalnız boşluğu doldurur; motor (MatchSim.Build) U21'i de kadro havuzunda bulur: sahada 11 oyuncu
                {
                    var aiC = world.SuperLigClubs.First(c => !c.IsHuman && c.YouthPlayerIds.Count >= 11 && c.PlayerIds.Count >= 22);
                    var aiPs = world.PlayersOf(aiC).ToList(); var savedInj = aiPs.ToDictionary(x => x.Id, x => (x.Injury, x.Condition));
                    int k0 = 0; foreach (var x in aiPs.Where(x => !x.IsGoalkeeper).OrderByDescending(x => x.Ovr)) { if (k0++ < 13) x.Injury = new Injury { Severity = InjurySeverity.Light, TotalDays = 20, Start = world.Calendar.Today }; else x.Condition = 70; }
                    var luY = SuperLig.Core.Sim.Lineup.AutoPick(world, aiC, null, 78);
                    int xiA = luY.Slots.Count(kv => SuperLig.Core.Sim.Lineup.IsPitchCode(kv.Value) && aiC.PlayerIds.Contains(kv.Key)), xiY = luY.Slots.Count(kv => SuperLig.Core.Sim.Lineup.IsPitchCode(kv.Value) && aiC.YouthPlayerIds.Contains(kv.Key));
                    var oppC = world.SuperLigClubs.First(c => c.Id != aiC.Id && !c.IsHuman);
                    var eY = new MatchSim(world); var inY = new MatchTeamInput { Club = aiC, Name = aiC.Name, Home = true, Crowd = 1, Lineup = luY.ForCompetition(CompetitionKind.SuperLig), Tactic = new Tactic { Familiarity = 100 } };
                    var inO = new MatchTeamInput { Club = oppC, Name = oppC.Name, Home = false, Crowd = 1, Lineup = SuperLig.Core.Sim.Lineup.AutoPick(world, oppC), Tactic = new Tactic { Familiarity = 100 } };
                    var rY = eY.Play(inY, inO, 4242); int onY = eY.Live(0).Count(lp => lp.OnPitch || lp.Used), startY = rY.Players.Count(pm => pm.Team == 0 && pm.Started);
                    int benchY = luY.Slots.Count(kv => SuperLig.Core.Sim.Lineup.IsBenchCode(kv.Value) && aiC.YouthPlayerIds.Contains(kv.Key)), benchN = luY.BenchCount;
                    // Hafif eksik: 3 saha oyuncusu sakat (A takımında 22 oynayabilen < 11 + 12) → ilk 11 A takımı, U21 yedek yerlerini doldurur
                    foreach (var x in aiPs) { x.Injury = savedInj[x.Id].Injury; x.Condition = savedInj[x.Id].Condition; }
                    int k1 = 0; foreach (var x in aiPs.Where(x => !x.IsGoalkeeper).OrderByDescending(x => x.Ovr)) { if (k1++ < 3) x.Injury = new Injury { Severity = InjurySeverity.Light, TotalDays = 20, Start = world.Calendar.Today }; else x.Condition = 70; }
                    var luM = SuperLig.Core.Sim.Lineup.AutoPick(world, aiC, null, 78);
                    int xiYm = luM.Slots.Count(kv => SuperLig.Core.Sim.Lineup.IsPitchCode(kv.Value) && aiC.YouthPlayerIds.Contains(kv.Key)), benchYm = luM.Slots.Count(kv => SuperLig.Core.Sim.Lineup.IsBenchCode(kv.Value) && aiC.YouthPlayerIds.Contains(kv.Key)), benchNm = luM.BenchCount;
                    foreach (var x in aiPs) { x.Injury = savedInj[x.Id].Injury; x.Condition = savedInj[x.Id].Condition; }
                    bool okY = xiA + xiY == 11 && xiA >= 9 && xiY >= 1 && benchN == SuperLig.Core.Sim.Lineup.BenchSize && benchY >= 1 && startY == 11 && onY >= 11   // 13 sakat → A takımında 9 saha oyuncusu: en az 1 U21 ilk 11'de, yorgun A takımı U21'e tercih edilir, yedek yerleri U21'le dolu
                        && xiYm <= 1 && benchNm == SuperLig.Core.Sim.Lineup.BenchSize && benchYm >= 1;   // 3 sakat → ilk 11 A takımı, yedeklerde en az 1 U21
                    Console.WriteLine($"  yapay zekâ U21 takviyesi ({aiC.Name}): 13 saha oyuncusu sakat + kalan yorgun → ilk 11 = A takımı {xiA} + U21 {xiY}, yedek {benchN} (U21 {benchY}); motor sahaya 11 sürdü={startY == 11} (oynayan {onY}), skor {rY.HomeGoals}-{rY.AwayGoals} · 3 sakat → ilk 11'de U21 {xiYm}, yedek {benchNm} (U21 {benchYm}) → {(okY ? "OK" : "HATA")}");
                }
                // Taktik yuvaları: aşinalık kulübün diziliş / stil / mentalite değerlerinin BİRLEŞİK puanı (yuvanın kendi değeri yok); yuva 2 seçimi (kadro kopyası), stil / mentalite değişimi
                var t1 = hc0.Tactics[0]; var famC = hc0.Familiarity;
                Console.WriteLine($"  taktik 1: {t1.StyleName} / {t1.MentalityName}, aşinalık {famC.Of(t1):0} ({TacticFamiliarity.Label(famC.Of(t1))})");
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.Select, Slot = 1 });
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.SetStyle, Slot = 1, Style = "Gegenpress" });
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.SetMentality, Slot = 1, Mentality = "Attacking" });
                var t2 = hc0.Tactics[1];
                Console.WriteLine($"  taktik 2 (etkin {hc0.ActiveTactic + 1}): {t2.StyleName} / {t2.MentalityName} / {t2.Lineup?.FormationName}, aşinalık {famC.Of(t2):0}; kadro kopyalandı: {t2.Lineup?.StarterCount}");
                // Gezinti hiçbir değeri değiştirmez: stil / mentalite / diziliş değişince yuvanın aşinalığı yeni seçeneklerin birleşik puanıdır; geri dönünce aynı değer; tablo olduğu gibi kalır
                double famBefore = famC.Of(t1); string style0 = t1.StyleName, ment0 = t1.MentalityName, form0 = t1.Lineup.FormationName, dump0 = famC.Dump(); int fi0 = TacticFamiliarity.FormationIndex(form0);
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.SetStyle, Slot = 0, Style = "Park the Bus" }); double famOther = famC.Of(t1), expOther = famC.Combined(fi0, TacticStyle.ParkTheBus, t1.Mentality);
                for (int k = 0; k < 6; k++) { session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.SetStyle, Slot = 0, Style = k % 2 == 0 ? "Wing Play" : "Park the Bus" }); }   // stilleri gez
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.SetStyle, Slot = 0, Style = style0 }); double famBack = famC.Of(t1);
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.SetMentality, Slot = 0, Mentality = "Very Attacking" }); double famMent = famC.Of(t1), expMent = famC.Combined(fi0, t1.Style, Mentality.VeryAttacking);
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.SetMentality, Slot = 0, Mentality = ment0 }); double famMentBack = famC.Of(t1);
                string otherForm = Lineup.Formations.First(f => f.name != form0).name;
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.Select, Slot = 0 });   // diziliş komutu etkin yuvanın kadrosuna işler
                session.Execute(new LineupCommand { Seat = 0, Op = LineupOp.SetFormation, Formation = otherForm }); double famForm = famC.Of(t1), expForm = famC.Combined(TacticFamiliarity.FormationIndex(otherForm), t1.Style, t1.Mentality);
                session.Execute(new LineupCommand { Seat = 0, Op = LineupOp.SetFormation, Formation = form0 }); double famFormBack = famC.Of(t1);
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.Select, Slot = 1 });
                bool browseOk = Math.Abs(famOther - expOther) < 0.01 && Math.Abs(famBack - famBefore) < 0.01 && Math.Abs(famMent - expMent) < 0.01 && Math.Abs(famMentBack - famBefore) < 0.01
                    && Math.Abs(famForm - expForm) < 0.01 && Math.Abs(famFormBack - famBefore) < 0.01 && famC.Dump() == dump0;
                Console.WriteLine($"  taktik 1 gezinti: {famBefore:0.0} → Park the Bus {famOther:0.0} (beklenen {expOther:0.0}) → 6 değişim → {style0} {famBack:0.0}; Very Attacking {famMent:0.0} (beklenen {expMent:0.0}) → geri {famMentBack:0.0}; {otherForm} {famForm:0.0} (beklenen {expForm:0.0}) → geri {famFormBack:0.0}; tablo değişmedi={famC.Dump() == dump0} → {(browseOk ? "OK" : "HATA")}");
                {   // tablo: 9 diziliş + 5 stil + 5 mentalite; tabanlar GameConfig.FamStart aralığında (40–45), ayrı ayrı rastgele; hiçbir değer tabanının altında değil (günler geçti, antrenman yapıldı, maç oynandı)
                    var cfgF = GameConfig.Current; var floors = TacticFamiliarity.Areas.SelectMany(a => famC.Floors(a)).ToList();
                    bool floorsOk = floors.Count == Lineup.Formations.Length + 10 && floors.All(f => f >= cfgF.FamStart[0] && f <= cfgF.FamStart[1]) && floors.Distinct().Count() == floors.Count;
                    bool aboveOk = TacticFamiliarity.Areas.All(a => famC.Values(a).Select((v, i) => v >= famC.Floors(a)[i] - 1e-9 && v <= 100).All(x => x));
                    Console.WriteLine($"  aşinalık tabanları: {floors.Count} değer {floors.Min():0.0}–{floors.Max():0.0}, hepsi farklı={floors.Distinct().Count() == floors.Count}; tabanın altında değer yok={aboveOk} · {famC.Dump()} → {(floorsOk && aboveOk ? "OK" : "HATA")}");
                }
                session.Execute(new TacticCommand { Seat = 0, Op = TacticOp.Select, Slot = 0 });
                // ANTRENMAN TAKVİMİ + TACTICAL ÇALIŞMASI: yarın iki Tactical seans — sabah seansının iki çalışması elle seçilir (aynı diziliş ve mentalite, iki ayrı stil), öğleden sonrayı yardımcı etkin taktikle doldurur;
                // ertesi gün Rest/Rest → çalışılmayan her şey biraz düşer; maç günü ve geçmiş gün kilitli; Rest seansına çalışma yazılamaz
                string FamDelta(TacticFamiliarity a, TacticFamiliarity b) { var xs = new System.Collections.Generic.List<string>(); foreach (var ar in TacticFamiliarity.Areas) for (int i = 0; i < a.Values(ar).Length; i++) { double dv = b.Values(ar)[i] - a.Values(ar)[i]; if (Math.Abs(dv) > 1e-9) xs.Add($"{TacticFamiliarity.OptionLabel(ar, i)} {dv:+0.00;-0.00}"); } return xs.Count == 0 ? "değişmedi" : string.Join(", ", xs); }
                int d0 = world.Calendar.DayIndex;
                var tc = new TrainingCommand { Seat = 0, Days = new[] { d0 - 1, d0 + 1, d0 + 2 }, Am = new[] { TrainingSession.Rest, TrainingSession.Tactical, TrainingSession.Rest }, Pm = new[] { TrainingSession.Rest, TrainingSession.Tactical, TrainingSession.Rest } };
                Console.WriteLine("  antrenman takvimi: " + session.Execute(tc).Message + $" (geçmiş gün {d0 - 1} atlandı: {!hc0.Training.IsSet(d0 - 1)})");
                bool md1 = session.IsMatchDay(hc0.Id, d0 + 1), md2 = session.IsMatchDay(hc0.Id, d0 + 2);
                int fW = TacticFamiliarity.FormationIndex("4-4-2");
                var pw1 = session.Execute(new TrainingPlanCommand { Seat = 0, Day = d0 + 1, Half = 0, Work = 0, Form = fW, Style = (int)TacticStyle.WingPlay, Ment = (int)Mentality.Attacking });
                var pw2 = session.Execute(new TrainingPlanCommand { Seat = 0, Day = d0 + 1, Half = 0, Work = 1, Form = fW, Style = (int)TacticStyle.CounterAttack, Ment = (int)Mentality.Attacking });   // ikinci çalışma yok: reddedilir
                var pwRest = session.Execute(new TrainingPlanCommand { Seat = 0, Day = d0 + 2, Half = 0, Work = 0, Form = fW, Style = 0, Ment = 0 });
                var pwPast = session.Execute(new TrainingPlanCommand { Seat = 0, Day = d0 - 1, Half = 0, Work = 0, Form = fW, Style = 0, Ment = 0 });
                Console.WriteLine($"  Tactical çalışması: sabah seansı ok={pw1.Ok}, ikinci çalışma reddedildi={!pw2.Ok} (maç günü={md1}); tam={hc0.Training.PlanComplete(d0 + 1, 0)}, öğleden sonra tam={hc0.Training.PlanComplete(d0 + 1, 1)}; Rest seansına: {pwRest.Message}; geçmiş güne: {pwPast.Message} → {((md1 || (pw1.Ok && !pw2.Ok && hc0.Training.PlanComplete(d0 + 1, 0) && !hc0.Training.PlanComplete(d0 + 1, 1))) && !pwRest.Ok && !pwPast.Ok ? "OK" : "HATA")}");
                Cont(session, world, 0, 1);   // d0 biter (varsayılan), d0+1'e gelinir
                var fam1 = famC.Clone(); var dayT = world.Calendar.Today;
                Cont(session, world, 0, 1);   // d0+1 biter: Tactical×2
                Console.WriteLine($"  Tactical×2 günü ({dayT:ddd dd.MM}{(md1 ? ", MAÇ GÜNÜ" : "")}) bitti: {FamDelta(fam1, famC)}");
                fam1 = famC.Clone(); dayT = world.Calendar.Today;
                Cont(session, world, 0, 1);   // d0+2 biter: Rest×2
                Console.WriteLine($"  Rest×2 günü ({dayT:ddd dd.MM}{(md2 ? ", MAÇ GÜNÜ" : "")}) bitti: {FamDelta(fam1, famC)}");
                // TAKIM ANTRENMANI (alan seviyeleri): nötr nokta = şablonun dengesi; yapay zekâ kulübü şablonla nötrde kalır (etki 0); insan kulübü 6 gün Attacking/Attacking → Attacking yükselir, Defending erir; etki paketi; Match Practice formu 80'e kadar yükseltir
                {
                    var neutral = TeamTraining.Neutral;
                    Console.WriteLine($"  takım antrenmanı nötr noktası (şablon dengesi): " + string.Join(" · ", TeamTraining.All.Select(a => $"{TeamTraining.Label(a)} {neutral[(int)a]:0.0}")) + $"; yarı ömür {GameConfig.Current.TrainHalfLifeDays:0}/{GameConfig.Current.TrainPhysicalHalfLifeDays:0} gün, seans {GameConfig.Current.TrainSessionGain:0.#}");
                    var ai = world.SuperLigClubs.First(x => !x.IsHuman); var aiLv = TeamTraining.LevelsOf(ai); var aiEff = TeamTraining.EffectOf(ai);
                    double aiDev = TeamTraining.All.Max(a => Math.Abs(aiEff.Get(a)));
                    int dT = world.Calendar.DayIndex; var days = Enumerable.Range(dT + 1, 6).Where(d => !session.IsMatchDay(hc0.Id, d)).ToArray();
                    var tAtt = new TrainingCommand { Seat = 0, Days = days, Am = days.Select(_ => TrainingSession.Attacking).ToArray(), Pm = days.Select(_ => TrainingSession.Attacking).ToArray() };
                    Console.WriteLine("  6 gün Attacking×2: " + (session.Execute(tAtt).Message ?? "ok"));
                    var lv0 = (double[])TeamTraining.LevelsOf(hc0).Clone(); double coach = TeamTraining.CoachFactor(hc0);
                    int inj0 = world.PlayersOf(hc0).Count(x => x.Injured); int sharp0 = world.PlayersOf(hc0).Where(x => !x.Injured).Sum(x => x.Sharpness);
                    for (int i = 0; i < 7; i++) Cont(session, world, 0, 1);
                    var lv1 = TeamTraining.LevelsOf(hc0); var eff = TeamTraining.EffectOf(hc0);
                    bool attOk = lv1[(int)TrainingArea.Attacking] > lv0[(int)TrainingArea.Attacking] + 10 && lv1[(int)TrainingArea.Defending] < lv0[(int)TrainingArea.Defending] && eff.Attacking > 0.1 && eff.Defending < 0 && aiDev < 0.15;   // yapay zekâ: hafta içi maçlar seans götürür → nötrün biraz altı (−0,1 ≈ −%0,4) olağan
                    Console.WriteLine($"  7 gün sonra {hc0.Name} (antrenör ×{coach:0.00}): " + string.Join(" · ", TeamTraining.All.Select(a => $"{TeamTraining.Label(a)} {lv0[(int)a]:0} → {lv1[(int)a]:0} ({eff.Get(a):+0.00;-0.00})")) + $"; yapay zekâ {ai.Name} en büyük sapma {aiDev:0.000} (şablonla nötr; hafta içi maçlar seans götürür) → {(attOk ? "OK" : "HATA")}");
                    int inj1 = world.PlayersOf(hc0).Count(x => x.Injured);
                    Console.WriteLine($"  antrenman sakatlığı (yük 4/gün, 7 gün): {inj0} → {inj1} sakat; beklenen oran kulüp başına ~{7 * 25 * 4 * GameConfig.Current.TrainingInjuryPerMille / 1000.0:0.00}");
                    // Match Practice: 3 gün ×2 → erime öncesi +3/gün, 80'e kadar; kondisyon −3/seans
                    int dM = world.Calendar.DayIndex; var daysM = Enumerable.Range(dM + 1, 3).Where(d => !session.IsMatchDay(hc0.Id, d)).ToArray();
                    session.Execute(new TrainingCommand { Seat = 0, Days = daysM, Am = daysM.Select(_ => TrainingSession.MatchPractice).ToArray(), Pm = daysM.Select(_ => TrainingSession.MatchPractice).ToArray() });
                    var fitM = world.PlayersOf(hc0).Where(x => !x.Injured && x.Sharpness < 70).ToList(); var sh0 = fitM.ToDictionary(x => x.Id, x => x.Sharpness); double famM = famC.Of(t1);
                    for (int i = 0; i < 4; i++) Cont(session, world, 0, 1);
                    int rose = fitM.Count(x => !x.Injured && x.Sharpness > sh0[x.Id]), over = world.PlayersOf(hc0).Count(x => x.Sharpness > GameConfig.Current.TrainMatchPracticeSharpnessCap && sh0.ContainsKey(x.Id) && sh0[x.Id] <= GameConfig.Current.TrainMatchPracticeSharpnessCap);
                    Console.WriteLine($"  Match Practice 3 gün ×2: maç formu yükselen {rose}/{fitM.Count}, tavanı ({GameConfig.Current.TrainMatchPracticeSharpnessCap}) aşan {over}; aşinalık {famM:0.0} → {famC.Of(t1):0.0} (Match Practice aşinalık kazandırmaz) → {(rose == fitM.Count(x => !x.Injured) && over == 0 ? "OK" : "HATA")}");
                }
                // U21 GENÇLİK SÖZLEŞMESİ: akademi kurulurken her gence model maaşı ve U21ContractYears sezonluk sözleşme (bitiş = ilk sezonun Haziran'ı + yıl − 1); iki insan kulübü ve bir yapay zekâ kulübü
                {
                    int endY = world.Settings.SeasonStart.Year + 1 + GameConfig.Current.U21ContractYears - 1;
                    var ys = world.YouthOf(hc0).Concat(world.YouthOf(world.GetHumanClub(1))).Concat(world.YouthOf(world.SuperLigClubs.First(c => !c.IsHuman && c.YouthPlayerIds.Count > 0))).ToList();
                    bool yOk = ys.Count > 0 && ys.All(y => y.ContractUntil == endY && y.Wage == WageModel.Estimate(y) && y.Wage >= GameConfig.Current.WageMin);
                    Console.WriteLine($"  U21 sözleşmeleri: {ys.Count} genç, bitiş Haziran {endY}, maaş {Money.Format(ys.Min(y => y.Wage))}–{Money.Format(ys.Max(y => y.Wage))} (ortalama {Money.Format((long)ys.Average(y => y.Wage))}), {hc0.Name} U21 toplamı {Money.Format(world.YouthOf(hc0).Sum(y => y.Wage))}/yıl → {(yOk ? "OK" : "HATA")}");
                }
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
                    // ANTRENÖR ÇARPANI bireysel hızda ve taktik aşinalığında: 3 günün ilerlemesi = günlük hız × çarpan (maç günü hariç); Tactical seansının kazancını çarpar (GameConfig.FamSessionGain × çarpan), düşmeyi ve maç kazancını çarpmaz
                    double cf = StaffEffects.IndividualFactor(world, hc0, learner), cfT = StaffEffects.TacticalFactor(world, hc0); int trDays = Enumerable.Range(world.Calendar.DayIndex - 3, 3).Count(d => !session.IsMatchDay(hc0.Id, d));   // biten üç gün (dayDone = ilerlemeden önceki DayIndex); çarpanlar teknik ekipten (StaffEffects)
                    bool cfOk = cf >= 0.7 && cf <= 1.3 * 1.15 && cfT >= 0.7 && cfT <= 1.3 && Math.Abs(learner.LearningProgress - trDays * IndividualTraining.DailyRate(learner, cf)) < 1e-6
                                && Math.Abs(IndividualTraining.FocusDailyRate(learner, cf) - IndividualTraining.FocusDailyRate(learner) * cf) < 1e-9;
                    Console.WriteLine($"  antrenör çarpanı bireysel ×{cf:0.00} / taktik ×{cfT:0.00} (teknik ekip: {hc0.StaffIds.Count} kişi): mevki ilerlemesi {learner.LearningProgress:0.00} = {trDays} gün × {IndividualTraining.DailyRate(learner, cf):0.00}; Tactical seansı +{GameConfig.Current.FamSessionGain * cfT:0.00} (taban {GameConfig.Current.FamSessionGain}, iki çalışmaya eşit bölünür), günlük düşme {GameConfig.Current.FamDecayPerDay} → {(cfOk ? "OK" : "HATA")}");
                    Console.WriteLine($"  3 gün sonra: ilerleme {learner.LearningProgress:0.0}% (kalan ~{IndividualTraining.DaysLeft(learner, cf)} gün)");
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

            // KREDİ (oyunun her anında, FINANCES; FM gibi vadeli): limit üstü red, al (vade), öde (en eski krediden), tek krediyi kapat (LoanId); ay başında taksit + faiz tek gider satırıyla kasadan düşer
            {
                Console.WriteLine("KREDİ");
                var c0 = world.GetHumanClub(0); long before = c0.TransferBudget, balBefore = c0.Balance, loanBefore = c0.Loan; int loansBefore = c0.Loans.Count; long oldestBefore = c0.Loans.OrderBy(l => l.Taken).ThenBy(l => l.Id).Select(l => l.Outstanding).FirstOrDefault();
                Console.WriteLine($"  limit {Money.Format(session.LoanLimit())}, alınmış {Money.Format(c0.Loan)} ({loansBefore} kredi, vade {string.Join("/", c0.Loans.Select(l => l.TermMonths))} ay), kalan {Money.Format(session.LoanRemaining(0))}; kasa {Money.Format(balBefore)}, transfer bütçesi {Money.Format(before)}");
                Console.WriteLine("  limit üstü: " + session.Execute(new LoanCommand { Seat = 0, Op = LoanOp.Take, Amount = 100_000_000 }).Message);
                Console.WriteLine("  geçersiz vade: " + session.Execute(new LoanCommand { Seat = 0, Op = LoanOp.Take, Amount = 5_000_000, Term = 7 }).Message);
                Console.WriteLine("  20M öde: " + session.Execute(new LoanCommand { Seat = 0, Op = LoanOp.Repay, Amount = 20_000_000 }).Message);
                Console.WriteLine("  10M al / 12 ay: " + session.Execute(new LoanCommand { Seat = 0, Op = LoanOp.Take, Amount = 10_000_000, Term = 12 }).Message);
                Console.WriteLine("  90M öde (fazla): " + session.Execute(new LoanCommand { Seat = 0, Op = LoanOp.Repay, Amount = 90_000_000 }).Message);
                Console.WriteLine("  4M öde: " + session.Execute(new LoanCommand { Seat = 0, Op = LoanOp.Repay, Amount = 4_000_000 }).Message);
                // tek kasa: alınan kredi kasaya ve sınıra, geri ödeme yalnız kasadan (gider satırı) → kasa farkı = kredi farkı (−24M + 10M = −14M), sınır farkı = yalnız alınan (+10M); yeni kredi 10M/12 ay → taksit €833.334 (yukarı yuvarlı), 12 ay
                var l12 = c0.Loans.FirstOrDefault(l => l.Amount == 10_000_000 && l.TermMonths == 12);
                bool loanOk = c0.Balance - balBefore == c0.Loan - loanBefore && c0.TransferBudget - before == 10_000_000 && c0.Loan == loanBefore - 14_000_000 && l12 != null && l12.Instalment == 833_334 && l12.MonthsLeft == 12
                              && c0.Ledger.Where(e => e.Kind == FinanceKind.LoanRepayment && e.Note.StartsWith("early")).Sum(e => e.Amount) == -24_000_000 && c0.Loans.OrderBy(l => l.Taken).ThenBy(l => l.Id).First().Outstanding == oldestBefore - 24_000_000;   // ödemeler en eski krediden düştü
                Console.WriteLine($"  → kredi {Money.Format(c0.Loan)} ({c0.Loans.Count} kredi), kasa {Money.Format(c0.Balance)} (fark {Money.Format(c0.Balance - balBefore)}), transfer bütçesi {Money.Format(c0.TransferBudget)} (fark {Money.Format(c0.TransferBudget - before)}); yeni kredinin taksidi {Money.Format(l12?.Instalment ?? 0)} × {l12?.MonthsLeft ?? 0} ay; sonraki ödeme {Money.Format(c0.LoanNextPayment())} = taksit {Money.Format(c0.LoanInstalmentDue())} + faiz {Money.Format(c0.LoanInterestDue())} (%{GameConfig.Current.LoanInterestMonthlyPct}) → {(loanOk ? "OK" : "HATA")}");
                // tek krediyi kapat (PAY OFF): LoanId ile kalan anapara → listeden çıkar, kasa o kadar düşer
                // kasa yetmiyorsa önce kasaya para konur (deneme: 5M açılış bakiyesiyle kasa küçük) — PAY OFF kalan anaparanın tamamını kasadan ister
                long owedPo = l12?.Outstanding ?? 0; if (c0.Balance < owedPo) { Finance.Book(c0, world.Calendar.Today, FinanceKind.PrizeMoney, owedPo - c0.Balance + 1_000_000, null, "test top-up"); }
                long balPo = c0.Balance; int nPo = c0.Loans.Count;
                var po = session.Execute(new LoanCommand { Seat = 0, Op = LoanOp.Repay, Amount = owedPo, LoanId = l12?.Id ?? 0 });
                var again = session.Execute(new LoanCommand { Seat = 0, Op = LoanOp.Repay, Amount = 1_000_000, LoanId = l12?.Id ?? 0 });
                bool poOk = po.Ok && !again.Ok && c0.Loans.Count == nPo - 1 && balPo - c0.Balance == owedPo && c0.Loans.All(l => l.Id != (l12?.Id ?? -1));
                Console.WriteLine($"  kapat (#{l12?.Id}): {po.Message} · yeniden: {again.Message} → kredi sayısı {nPo} → {c0.Loans.Count}, kasa −{Money.Format(balPo - c0.Balance)} → {(poOk ? "OK" : "HATA")}");
                long cashBefore = c0.Balance; int inboxBefore = session.Inbox[0].Count; int days = 0;   // taksit + faiz kasadan (arada başka işletme akışları da var)
                long dueP = c0.LoanInstalmentDue(), dueI = c0.LoanInterestDue(), loanPre = c0.Loan;
                if (!quick) while (world.Calendar.Today.Day != 1 && days++ < 40) { Cont(session, world, 0, 1); }   // hızlı modda ay sonuna gidilmez (lig maçları)
                var msg = session.Inbox[0].Skip(inboxBefore).FirstOrDefault(m => m.Title == "Loan repayment");
                var row = c0.Ledger.LastOrDefault(e => e.Kind == FinanceKind.LoanRepayment && !e.Note.StartsWith("early"));
                bool payOk = quick || (msg != null && row != null && row.Cash && row.Amount == -(dueP + dueI) && loanPre - c0.Loan == dueP);
                Console.WriteLine($"  {world.Calendar.Today:dd.MM.yyyy}: genel bakiye {Money.Format(cashBefore)} → {Money.Format(c0.Balance)}; taksit satırı {Money.Format(-(row?.Amount ?? 0))} (beklenen {Money.Format(dueP + dueI)} = {Money.Format(dueP)} + {Money.Format(dueI)}), kalan kredi {Money.Format(loanPre)} → {Money.Format(c0.Loan)}; mesaj: {(msg != null ? "var — " + msg.Body.Split('.')[0] : "YOK")}{(quick ? " (hızlı mod: ay başına gidilmedi)" : $" → {(payOk ? "OK" : "HATA")}")}");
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
            bool tacSame = hc.Tactics.Select((t, i) => (t, o: hcOrig.Tactics[i])).All(x => x.t.Style == x.o.Style && x.t.Mentality == x.o.Mentality && x.t.Lineup?.FormationName == x.o.Lineup?.FormationName)
                && TacticFamiliarity.Areas.All(a => hc.Familiarity.Values(a).SequenceEqual(hcOrig.Familiarity.Values(a)) && hc.Familiarity.Floors(a).SequenceEqual(hcOrig.Familiarity.Floors(a)))
                && hc.Training.PlanEntries.Select(e => (e.day, e.half, string.Join(",", e.works.Select(k => $"{k.Form}/{k.Style}/{k.Ment}")))).SequenceEqual(hcOrig.Training.PlanEntries.Select(e => (e.day, e.half, string.Join(",", e.works.Select(k => $"{k.Form}/{k.Style}/{k.Ment}")))));
            Console.WriteLine($"Kayıttan taktikler: etkin {hc.ActiveTactic + 1}; " + string.Join(" · ", hc.Tactics.Select((t, i) => $"{i + 1}: {t.StyleName}/{t.MentalityName}/{t.Lineup?.FormationName ?? "-"} aş.{hc.Familiarity.Of(t):0}")) + $"; tablo {hc.Familiarity.Dump()}; ayarlı Tactical seansı {hc.Training.PlanCount} → {(tacSame ? "OK" : "HATA (orijinalden farklı)")}");
            Console.WriteLine($"Kayıt: {new FileInfo(savePath).Length / 1024} KB, yazma {saveMs} ms, okuma {swSave.ElapsedMilliseconds} ms · başlık: \"{hdr.Description}\" → oyuncu {restored.World.Players.Count}, kulüp {restored.World.Clubs.Count}, " +
                              $"{restored.World.Calendar.Today:dd.MM.yyyy}, {hc.Name} / {hc.ManagerName}, kadro {hc.PlayerIds.Count} + U21 {hc.YouthPlayerIds.Count}, transfer bütçesi {Money.Format(hc.TransferBudget)}, inbox {restored.Inbox[0].Count}, koltuk {localSeat}, " +
                              $"draft {restored.World.Draft.Stage} (transfer {restored.World.Draft.Transfers.Count}, açık artırma {restored.World.Draft.Auction.Count}), tanınan {hc.KnownPlayerIds.Count}; örnek {chk.Name} OVR {chk.Ovr} maaş {Money.Format(chk.Wage)} = orijinal {world.GetPlayer(chk.Id).Ovr}/{Money.Format(world.GetPlayer(chk.Id).Wage)}");
            Console.WriteLine($"Kayıttan defter: {hc.Ledger.Count} satır = orijinal {world.GetHumanClub(0).Ledger.Count}, Σ {Money.Format(hc.Ledger.Sum(e => e.Amount))} = {Money.Format(world.GetHumanClub(0).Ledger.Sum(e => e.Amount))}; son satır: {hc.Ledger.LastOrDefault()?.Date:dd.MM} {hc.Ledger.LastOrDefault()?.Kind} {hc.Ledger.LastOrDefault()?.Note} {Money.Format(hc.Ledger.LastOrDefault()?.Amount ?? 0)}");
            Console.WriteLine($"Kayıttan transferler: {restored.World.Deals.Count} görüşme (anlaşma {restored.World.Deals.Count(d => d.Status == DealStatus.Agreed)}, düşen {restored.World.Deals.Count(d => d.Status == DealStatus.Cancelled)})");
            {   // gelen kutusu kayıttan: mesaj sayısı, başlık ve maç anahtarı (MatchKey, v68) aynı
                var ib = session.Inbox[0]; var ir = restored.Inbox[0];
                bool inboxOk = ib.Count == ir.Count && ib.Zip(ir, (x, y) => x.Title == y.Title && x.Body == y.Body && x.MatchKey == y.MatchKey && x.ActionKey == y.ActionKey && x.Answer == y.Answer).All(ok => ok);
                int loanN = world.Players.Count(x => x.LoanListed), loanR = restored.World.Players.Count(x => x.LoanListed);   // kiralık listesi işareti (v70) kayıtta
                bool listsOk = loanN == loanR && loanN >= 1 && world.Players.Where(x => x.TransferListed || x.LoanListed).All(x => { var y = restored.World.GetPlayer(x.Id); return y != null && y.TransferListed == x.TransferListed && y.LoanListed == x.LoanListed && y.AskingPrice == x.AskingPrice; });
                Console.WriteLine($"Kayıttan gelen kutusu: {ir.Count} mesaj, maç anahtarlı {ir.Count(m => m.MatchKey != null)} → {(inboxOk ? "OK" : "HATA")}; listeler: transfer {restored.World.Players.Count(x => x.TransferListed)}, kiralık {loanR}/{loanN} → {(listsOk ? "OK" : "HATA")}");
            }
            if (quick) Console.WriteLine("  pencere açılışı: atlandı (hızlı mod)");
            else
            // PENCERE AÇILIŞI: kayıttan devam, 1 Ocak'a kadar ilerle → anlaşılan oyuncu kadroya girer, bonservis satan kulübe geçer (bakiye), sözleşme SeasonStart + yıl, maaş anlaşılan
            {
                var rw = restored.World; var deal = rw.Deals.FirstOrDefault(d => !d.Sale && d.Seat == 0 && d.Status == DealStatus.Agreed && d.Confirmed);
                var sale = rw.Deals.FirstOrDefault(d => d.Sale && d.Seat == 0 && d.Status == DealStatus.Agreed); var saleBuyer = sale != null ? rw.GetClub(sale.BuyerClubId) : null; long saleBuyerBal = saleBuyer?.Balance ?? 0; int lsb = saleBuyer?.Ledger.Count ?? 0;
                if (deal != null)
                {
                    var rhc = rw.GetHumanClub(0); var seller = rw.GetClub(deal.SellerClubId.Value); long sellerBal = seller.Balance, sellerTb = seller.TransferBudget, buyerBal = rhc.Balance, cash = rhc.TransferBudget; int gd = 0, lb = rhc.Ledger.Count, ls = seller.Ledger.Count;
                    while (rw.Calendar.Today.Date < deal.CompletesOn.Value.Date && gd++ < 200) Cont(restored, rw, 0, 1);
                    var rp = rw.GetPlayer(deal.PlayerId);
                    long Flow(Club c, int from) => c.Ledger.Skip(from).Where(e => e.Cash).Sum(e => e.Amount);   // tek kasa: kasayı oynatan bütün satırlar (aylık işletme payları oynatmaz)
                    long flowB = Flow(rhc, lb), flowS = Flow(seller, ls);
                    long limitB = rhc.Ledger.Skip(lb).Where(e => e.Cash && e.Kind == FinanceKind.LoanTaken).Sum(e => e.Amount) + rhc.Ledger.Skip(lb).Where(e => e.Cash && e.Kind == FinanceKind.PlayersSold).Sum(e => Finance.SaleToBudget(e.Amount));   // sınıra aradaki eklemeler: kredi tam, satış yüzdesi (bonservis anlaşmada düşmüştü)
                    bool moved = rp.ClubId == rhc.Id && rhc.PlayerIds.Contains(rp.Id) && !seller.PlayerIds.Contains(rp.Id);
                    bool feeLogged = rhc.Ledger.Skip(lb).Any(e => e.Kind == FinanceKind.TransferFees && e.Amount == -deal.Fee && e.Date.Date == deal.CompletesOn.Value.Date && e.Cash);
                    bool money = feeLogged && rhc.Balance == buyerBal + flowB && rhc.TransferBudget == cash + limitB && seller.Balance == sellerBal + flowS && seller.TransferBudget == sellerTb;   // bonservis kasadan katılım günü, sınır anlaşmada ayrılmıştı (o gün değişmez); yapay zekâ satıcının kasasına girer; satan yapay zekânın transfer bütçesine geçer
                    bool terms = rp.Wage == deal.Wage && rp.ContractUntil == rw.Settings.SeasonStart.Year + deal.Years;
                    Console.WriteLine($"Pencere açılışı ({rw.Calendar.Today:dd.MM.yyyy}, {gd} gün): {rp.Name} durum {deal.Status} · kadroda={moved} · bakiye alıcı {Money.Format(buyerBal)}→{Money.Format(rhc.Balance)}, satıcı {Money.Format(sellerBal)}→{Money.Format(seller.Balance)} (aradaki defter akışı alıcı {Money.Format(flowB)}, satıcı {Money.Format(flowS)}), para tutarlı={money} · maaş {Money.Format(rp.Wage)}, sözleşme {rp.ContractUntil} (yıl {deal.Years}) · mesaj: {restored.Inbox[0].LastOrDefault(m => m.Kind == InboxKind.Transfer)?.Title}");
                    Console.WriteLine(deal.Status == DealStatus.Completed && moved && money && terms ? "  pencere açılışı: OK" : "  pencere açılışı: HATA");
                    // SATIŞ TAMAMLANMASI (aynı gün): anlaşılan satış — oyuncu yapay zekâ kulübüne geçer, bütün taktik kadrolarından çıkar, Players Sold satırı (kasa), alıcının defterinde bonservis gideri
                    if (sale != null)
                    {
                        var sp = rw.GetPlayer(sale.PlayerId);
                        bool gone = sp.ClubId == saleBuyer.Id && saleBuyer.PlayerIds.Contains(sp.Id) && !rhc.PlayerIds.Contains(sp.Id) && !rhc.YouthPlayerIds.Contains(sp.Id) && rhc.Tactics.All(t => t.Lineup == null || t.Lineup.SlotOf(sp.Id) == "-") && !sp.TransferListed;
                        bool soldRow = rhc.Ledger.Skip(lb).Any(e => e.Kind == FinanceKind.PlayersSold && e.Amount == sale.Fee && e.Date.Date == sale.CompletesOn.Value.Date && e.Cash) && saleBuyer.Ledger.Any(e => e.Kind == FinanceKind.TransferFees && e.Amount == -sale.Fee) && saleBuyer.Balance == saleBuyerBal + Flow(saleBuyer, lsb) && saleBuyer.Ledger.Skip(lsb).Any(e => e.Kind == FinanceKind.TransferFees && e.Amount == -sale.Fee && e.Cash);   // alıcı yapay zekânın kasasından (arada başka akışları da var)
                        Console.WriteLine($"Satış tamamlandı ({sale.CompletesOn:dd.MM.yyyy}): {sp.Name} → {saleBuyer.Name} {Money.Format(sale.Fee)}; durum {sale.Status} · gitti={gone} · Players Sold satırı ve alıcı defteri={soldRow} → {(sale.Status == DealStatus.Completed && gone && soldRow ? "OK" : "HATA")}");
                    }
                }
            }
            // OTOMATİK OYNATMA (üst şerit INSTANT RESULT / RUN SEASON — AutoPlayCommand): kayıttan taze kopya; açıkken CONTINUE kilitlere bakmaz, insan kulübünün maç kadrosunu yapay zekâ kurar (kayıtlı taktik yuvaları değişmez),
            // antrenman sorusu düşmez; INSTANT RESULT = sıradaki maç gününü oynat, ertesi gün dur; RUN SEASON (yalnız tam test) = sezon maçları bitene kadar
            {
                var ap = SaveGame.ReadFile(savePath, out _); var aw = ap.World; var ahc = aw.GetHumanClub(0);
                var tacBefore = ahc.Tactics.Select(t => $"{t.Style}/{t.Mentality}/{t.Lineup?.FormationName}/{ahc.Familiarity.Of(t):0.0}").ToArray(); int inboxBefore = ap.Inbox[0].Count(m => m.ActionKey == GameSession.AskTrainingWeek);
                var on = ap.Execute(new AutoPlayCommand { Seat = 0, On = true });
                var target = ap.NextMatchDate(); int days = 0; var start = aw.Calendar.Today;
                while (target != null && aw.Calendar.Today.Date <= target.Value.Date && days++ < 60) { var r = ap.Execute(new ContinueCommand { Seat = 0 }); if (!r.Ok) { Console.WriteLine("  otomatik CONTINUE reddedildi: " + r.Message); break; } }
                var played = target == null ? new System.Collections.Generic.List<Match>() : ap.MatchesOn(target.Value).Where(m => m.Played).ToList();
                var myM = played.FirstOrDefault(m => m.HomeClubId == ahc.Id || m.AwayClubId == ahc.Id);
                bool tacKept = ahc.Tactics.Select(t => $"{t.Style}/{t.Mentality}/{t.Lineup?.FormationName}").SequenceEqual(tacBefore.Select(x => string.Join("/", x.Split('/').Take(3))));
                int inboxAfter = ap.Inbox[0].Count(m => m.ActionKey == GameSession.AskTrainingWeek);
                var lastRep = myM != null ? ap.LastReport(myM.Key) : null;   // maç sonu ekranı (INSTANT RESULT) bu raporla açılır: skor tutar, pas sayıları rapora yazılmış
                bool repOk = myM == null || (lastRep != null && lastRep.HomeGoals == myM.HomeGoals && lastRep.AwayGoals == myM.AwayGoals && lastRep.Stats[0].Passes > 0 && lastRep.Stats[0].PassesOk <= lastRep.Stats[0].Passes);
                bool instOk = on.Ok && ap.AutoPlay && target != null && aw.Calendar.Today.Date == target.Value.Date.AddDays(1) && played.Count > 0 && tacKept && inboxAfter == inboxBefore && repOk;
                Console.WriteLine($"Otomatik oynatma — INSTANT RESULT: {start:dd.MM} → hedef {target:dd.MM} → {aw.Calendar.Today:dd.MM} ({days} gün), o gün {played.Count} maç oynandı" + (myM != null ? $", benim maçım {aw.GetClub(myM.HomeClubId)?.Name} {myM.HomeGoals}-{myM.AwayGoals} {aw.GetClub(myM.AwayClubId)?.Name}" : ", benim maçım yok") + $"; taktik yuvaları korundu={tacKept}, antrenman sorusu eklenmedi={inboxAfter == inboxBefore}, maç sonu raporu={(lastRep != null ? $"{lastRep.HomeGoals}-{lastRep.AwayGoals}, pas {lastRep.Stats[0].Passes}/{lastRep.Stats[1].Passes}" : "yok")} → {(instOk ? "OK" : "HATA")}");
                var off = ap.Execute(new AutoPlayCommand { Seat = 0, On = false });
                if (!quick)
                {
                    ap.Execute(new AutoPlayCommand { Seat = 0, On = true });
                    var swA = System.Diagnostics.Stopwatch.StartNew(); int dA = 0; int before = ap.AllMatches().Count(m => m.Played);
                    // sakatlık ölçüsü (lig kulüpleri, A takımı + U21): günlük sakat sayısı ortalaması ve sezonda yeni sakatlık (oyuncu + başlangıç günü tekil)
                    var injSeen = new System.Collections.Generic.HashSet<(int, DateTime)>(); long injDays = 0, injDaySum = 0, injSerious = 0;
                    var injBySev = new int[4];
                    void InjSample()
                    {
                        injDays++;
                        foreach (var cid in aw.SuperLigClubIds) { var cc = aw.GetClub(cid); if (cc == null) continue; foreach (var pp in aw.PlayersOf(cc)) if (pp.Injured) { injDaySum++; if (injSeen.Add((pp.Id, pp.Injury.Start))) injBySev[Math.Min(3, (int)pp.Injury.Severity)]++; } }
                    }
                    while (ap.SeasonMatchesLeft && dA++ < 420) { InjSample(); var r = ap.Execute(new ContinueCommand { Seat = 0 }); if (!r.Ok) { Console.WriteLine("  RUN SEASON: CONTINUE reddedildi: " + r.Message); break; } }
                    int leagueLeft = aw.Fixture.Matches.Count(m => !m.Played); int total = ap.AllMatches().Count(m => m.Played);
                    var tbl = aw.SuperLigClubIds.Select(aw.GetClub).Where(c => c != null).Select(c => (c, pts: aw.Fixture.Matches.Where(m => m.Played && (m.HomeClubId == c.Id || m.AwayClubId == c.Id)).Sum(m => m.HomeClubId == c.Id ? (m.HomeGoals > m.AwayGoals ? 3 : m.HomeGoals == m.AwayGoals ? 1 : 0) : (m.AwayGoals > m.HomeGoals ? 3 : m.HomeGoals == m.AwayGoals ? 1 : 0)))).OrderByDescending(x => x.pts).ToList();
                    var topScorer = aw.Players.Where(p => p.ClubId.HasValue && aw.GetClub(p.ClubId.Value)?.InSuperLig == true).OrderByDescending(p => p.StatsFor((int)CompetitionKind.SuperLig).Goals).FirstOrDefault();
                    bool seasonOk = !ap.SeasonMatchesLeft && leagueLeft == 0 && (aw.FaCup == null || aw.FaCup.Stage == CupStage.Finished) && aw.EuroCompetitions.All(c => c.Stage == EuroStage.Finished);
                    Console.WriteLine($"Otomatik oynatma — RUN SEASON: {dA} gün, {total - before} maç oynandı ({swA.Elapsed.TotalSeconds:0} sn, maç başına {swA.ElapsedMilliseconds / Math.Max(1, total - before)} ms), {aw.Calendar.Today:dd.MM.yyyy}; lig kalan {leagueLeft}, kupa {aw.FaCup?.Stage}, Avrupa {string.Join("/", aw.EuroCompetitions.Select(c => c.Stage))}; şampiyon {tbl.FirstOrDefault().c?.Name} {tbl.FirstOrDefault().pts}p, gol kralı {topScorer?.Name} {topScorer?.StatsFor((int)CompetitionKind.SuperLig).Goals} → {(seasonOk ? "OK" : "HATA")}");
                    {   // golcü çeşitliliği (lig, oyun akışıyla: sakatlık, ceza, yorgunluk, yapay zekâ rotasyonu): kulüp başına farklı golcü, en golcünün payı, oynayan farklı oyuncu, mevki grubu payı
                        var sb2 = new System.Text.StringBuilder(); var cntL = new System.Collections.Generic.List<int>(); var shareL = new System.Collections.Generic.List<double>(); var playedL = new System.Collections.Generic.List<int>(); var grp = new int[4]; int allG = 0;
                        foreach (var cid in aw.SuperLigClubIds)
                        {
                            var c = aw.GetClub(cid); if (c == null) continue;
                            var ps = c.PlayerIds.Select(aw.GetPlayer).Where(p => p != null).Select(p => (p, st: p.StatsFor((int)CompetitionKind.SuperLig))).ToList();
                            var sc = ps.Where(x => x.st.Goals > 0).ToList(); int tot = sc.Sum(x => x.st.Goals);
                            cntL.Add(sc.Count); if (tot > 0) shareL.Add((double)sc.Max(x => x.st.Goals) / tot); playedL.Add(ps.Count(x => x.st.Played > 0));
                            foreach (var x in sc) { grp[(int)x.p.Position.Group()] += x.st.Goals; allG += x.st.Goals; }
                            if (sb2.Length < 900) sb2.Append($"\n    {c.Name}: {string.Join(", ", sc.OrderByDescending(x => x.st.Goals).Select(x => $"{x.p.Name.Split(' ').Last()} {x.st.Goals}"))} · oynayan {ps.Count(x => x.st.Played > 0)}, sezon sonunda sakat {ps.Count(x => x.p.Injured)}");
                        }
                        { int nClubs = aw.SuperLigClubIds.Count; Console.WriteLine($"  sakatlık (lig kulüpleri, A takımı): sezonda yeni sakatlık {injSeen.Count / (double)Math.Max(1, nClubs):0.0} / kulüp (çok hafif / hafif / orta / ağır {string.Join(" / ", injBySev.Select(v => (v / (double)Math.Max(1, nClubs)).ToString("0.0")))}), günlük sakat ort. {injDaySum / (double)Math.Max(1, injDays * nClubs):0.0} / kulüp, sezon sonunda sakat {aw.SuperLigClubIds.Select(aw.GetClub).Where(cc => cc != null).Average(cc => aw.PlayersOf(cc).Count(pp => pp.Injured)):0.0} / kulüp"); }
                        Console.WriteLine($"  farklı golcü / kulüp: ort. {cntL.Average():0.0} (en az {cntL.Min()}, en çok {cntL.Max()}) · en golcünün payı %{100 * shareL.DefaultIfEmpty(0).Average():0} · oynayan farklı oyuncu {playedL.Average():0.0} · mevki grubu payı F %{100.0 * grp[(int)PositionGroup.Forward] / Math.Max(1, allG):0} M %{100.0 * grp[(int)PositionGroup.Midfielder] / Math.Max(1, allG):0} D %{100.0 * grp[(int)PositionGroup.Defender] / Math.Max(1, allG):0}" + sb2);
                    }
                    {   // SEZON SONU → SPONSORLUK: takvimdeki SeasonEnd gününe kadar ilerle; lig kulüplerinin başarı puanı (lig sırası, Avrupa, FA Cup) ve sonraki sezonun aylık sponsorluğu yazılır, insan kulübüne mesaj
                        var seEnd = aw.Calendar.Events.Where(e => e.Type == CalendarEventType.SeasonEnd).Select(e => e.Date).DefaultIfEmpty(DateTime.MaxValue).Min();
                        int dS = 0; int inboxS0 = ap.Inbox[0].Count(m => m.Title == "Sponsorship for next season");
                        while (aw.Calendar.Today.Date < seEnd.Date && dS++ < 60) ap.Execute(new ContinueCommand { Seat = 0 });
                        var champ = tbl.First().c; var bottom = tbl.Last().c; var hcS = aw.GetHumanClub(0);
                        var (sc1, l1, e1, c1, t1x) = Finance.SeasonSuccess(aw, champ); var (sc0, _, _, _, t0x) = Finance.SeasonSuccess(aw, bottom); var (scH, _, _, _, tHx) = Finance.SeasonSuccess(aw, hcS);
                        bool spOk = aw.Calendar.Today.Date == seEnd.Date && champ.SponsorMonthly == Finance.SponsorshipFor(sc1) && bottom.SponsorMonthly == Finance.SponsorshipFor(sc0) && champ.SponsorMonthly > bottom.SponsorMonthly
                            && hcS.SponsorSeason == aw.Calendar.Season + 1 && Math.Abs(hcS.SeasonScore - scH) < 1e-9 && ap.Inbox[0].Count(m => m.Title == "Sponsorship for next season") == inboxS0 + 1
                            && Finance.SponsorshipOf(aw, hcS) == GameConfig.Current.IncomeSponsorshipMonthly   // bu sezon hâlâ taban (yeni tutar sonraki sezondan)
                            && aw.SuperLigClubIds.Select(aw.GetClub).All(c => c.SeasonScore >= 0 && c.SeasonScore <= 1 && c.SponsorMonthly >= Finance.SponsorshipFor(0) && c.SponsorMonthly <= Finance.SponsorshipFor(1));
                        Console.WriteLine($"Sezon sonu ({aw.Calendar.Today:dd.MM.yyyy}, {dS} gün): sponsorluk {Money.Format(Finance.SponsorshipFor(0))}–{Money.Format(Finance.SponsorshipFor(1))}/ay; şampiyon {champ.Name} puan {sc1:0.00} (lig {l1:0.00} · Avrupa {e1:0.00} · kupa {c1:0.00}; {t1x}) → {Money.Format(champ.SponsorMonthly)} · sonuncu {bottom.Name} {sc0:0.00} ({t0x}) → {Money.Format(bottom.SponsorMonthly)} · {hcS.Name} {scH:0.00} ({tHx}) → {Money.Format(hcS.SponsorMonthly)}; bu sezon hâlâ {Money.Format(Finance.SponsorshipOf(aw, hcS))} → {(spOk ? "OK" : "HATA")}");
                        Console.WriteLine("  lig: " + string.Join(" · ", tbl.Select(x => $"{x.c.ShortName ?? x.c.Name} {x.c.SeasonScore:0.00}→{Money.Format(x.c.SponsorMonthly)}")));
                    }
                }
            }
            GameLog.Close();
            return 0;
        }

        /// <summary>Oyunun oyuncu dosyası (Assets/StreamingAssets/FM27_Oyun.csv; oyun-verisi komutu üretir).</summary>
        private static string FindCsv() => FindData(PlayerCsvLoader.GameFileName);
        /// <summary>Data klasörü (çalışma dizininden yukarı doğru aranır; içinde Oyun klasörü olan): veri hattının kaynak ve ara dosyaları.</summary>
        private static string FindDataDir()
        {
            var dir = AppContext.BaseDirectory;
            for (int i = 0; i < 6 && dir != null; i++)
            {
                var p = Path.Combine(dir, "Data");
                if (Directory.Exists(Path.Combine(p, "Oyun"))) return p;
                dir = Path.GetDirectoryName(dir);
            }
            return null;
        }
        /// <summary>Oyunun okuduğu dosyaların klasörü: Unity projesinin Assets/StreamingAssets klasörü (çalışma dizininden yukarı doğru aranır). Oyun dosyaları (FM27_Oyun.csv, FM27_Ligler.csv,
        /// GameConfig.json, FM27_Personel.dat) tek kopyadır; konsol da oradan okur ve oraya yazar.</summary>
        private static string FindGameDir()
        {
            var dir = AppContext.BaseDirectory;
            for (int i = 0; i < 6 && dir != null; i++)
            {
                var p = Path.Combine(dir, "Assets", "StreamingAssets");
                if (Directory.Exists(p)) return p;
                dir = Path.GetDirectoryName(dir);
            }
            return null;
        }
        private static string FindData(string name)
        {
            var g = FindGameDir(); if (g == null) return null;
            var p = Path.Combine(g, name);
            return File.Exists(p) ? p : null;
        }
    }
}
