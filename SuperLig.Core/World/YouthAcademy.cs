using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;

namespace SuperLig.Core.WorldGen
{
    /// <summary>
    /// U21 kadroları (altyapı; bkz. tasarım "Kuruluş draft'ı › Kapanış › U21"). Gençler kulübün YouthPlayerIds listesine girer: A takımından ayrı (Best11, kadro sayısı ve maaş faturasına
    /// girmez; maaşları U21'in aylık işletme payıdır). Oyuncular gerçek havuzdan gelir: hiçbir yarışmada oynamayan kulüplerin (EuroDraw.Entrants dışındakilerin) yaş ≤ U21MaxAge oyuncuları; serbestler hariç.
    /// • İNSAN KULÜPLERİ — <see cref="Distribute"/> (karar): draft kapanışında bütün insan kulüplerine BİRLİKTE dağıtılır. Her kulübe aynı kalıp: dört sınıf [A, B, C, D], sınıf başına
    ///   U21ClassSize (4 · 6 · 8 · 12 = 30) genç, her sınıfta aynı mevkiler (<see cref="ClassTemplate"/>). Sınıf büyüklükleri Premier League'in yapay zekâ kulüplerinin alt takım ortalamasındandır; CA aralıkları bir kademe üstündedir (karar).
    ///   Sınıf GERÇEK potansiyele ve CA'ya göredir: A — PA ≥ 3★ · B — PA 2½★ · C — PA 2★ · D — PA 1½★; her sınıfın CA aralığı OVR olarak (U21ClassPaStar, U21ClassOvrMin / Max).
    ///   Her yuva (sınıf + mevki) için havuzdan birbirine denk bir grup seçilir (rastgele bir oyuncu + ona OVR, potansiyel, yaş, PA yıldızı ve değerle en yakın olanlar; kulüp başına bir oyuncu)
    ///   ve kulüplere rastgele verilir; sonra AYNI YUVANIN oyuncuları kulüpler arasında takas edilerek sınıf sınıf ve toplamda OVR, potansiyel, yaş, PA yıldızı ve DEĞER toplamları eşitlenir
    ///   (U21MatchWeights). Kimse seçmez; menajerler aynı kalıpta, toplamı eşit, adları farklı kadrolar alır.
    ///   WONDERKID havuz dışıdır (<see cref="IsWonderkid"/>): gerçek PA ≥ U21WonderPaStar (4½★) VE CA ≥ U21WonderCaStar (3½★). CA'sı düşük yüksek potansiyelli genç havuzdadır (A sınıfı).
    ///   U21 kuruluş değeri ve bütçe payı yoktur: seviye her insan kulübünde aynıdır.
    /// • YAPAY ZEKÂ KULÜPLERİ — U21 kadrosu verideki alt takımdır (yükleyici kurar). Verisinde alt takımı olmayan lig kulübüne dünya kurulurken havuzdan kurulur (<see cref="BuildAi"/>; WorldBuilder,
    ///   güçlüden zayıfa): U21SquadOvrMin–Max (58–69) aralığından, her mevkiye (SquadFiller ile aynı 25'lik şablon), seviye Best11 OVR'ından (U21AiBest11Lo → 0, Hi → 1): hedef ortalama OVR =
    ///   U21SquadOvrLow + L·(High − Low), oyuncu başına ± Spread rastgele; kadro U21AiSizeMin → Max. Potansiyel bant kotasıyla: gösterilen PA aralığının üst ucuna göre yüksek / orta / düşük
    ///   (U21PaHighStar / U21PaMidStar; paylar seviyeye göre yüksek %8 → 16, düşük %25 → 10, orta kalan).
    /// Seed ile deterministik.
    /// </summary>
    public static class YouthAcademy
    {
        public sealed class Result
        {
            public List<Player> Players = new List<Player>(); public double Level, TargetOvr; public int Missing; public int PaHigh, PaMid, PaLow;
            /// <summary>İnsan kulübü dağıtımı (Distribute): sınıf [A … D] başına oyuncu sayısı, OVR toplamı, potansiyel toplamı, yaş toplamı, gerçek PA yıldızı toplamı (yarım yıldız birimi: 3★ = 6), değer toplamı (€).</summary>
            public int[] ClassCount = new int[ClassTemplate.Length], ClassOvr = new int[ClassTemplate.Length], ClassPot = new int[ClassTemplate.Length], ClassAge = new int[ClassTemplate.Length], ClassStar = new int[ClassTemplate.Length];
            public long[] ClassValue = new long[ClassTemplate.Length];
            public int SumOvr => ClassOvr.Sum(); public int SumPot => ClassPot.Sum(); public int SumAge => ClassAge.Sum(); public int SumStar => ClassStar.Sum(); public long SumValue => ClassValue.Sum();
        }

        /// <summary>Gösterilen PA aralığının üst ucu (beyazlar dahil) — bant kotası buna göre.</summary>
        private static double PaTop(Player p) => p.PotentialRange.high;
        private static int PaBand(Player p, GameConfig c) => PaTop(p) >= c.U21PaHighStar ? 2 : PaTop(p) >= c.U21PaMidStar ? 1 : 0;

        private static readonly (Position[] positions, int target)[] Template =
        {
            (new[] { Position.GK }, 3),
            (new[] { Position.CB }, 4),
            (new[] { Position.RB }, 2),
            (new[] { Position.LB }, 2),
            (new[] { Position.CDM }, 2),
            (new[] { Position.CM }, 3),
            (new[] { Position.CAM }, 2),
            (new[] { Position.RM, Position.LM, Position.RW, Position.LW }, 4),
            (new[] { Position.ST, Position.CF }, 3),
        };

        /// <summary>AI kulübü seviyesi 0–1: Best11 OVR, U21AiBest11Lo → 0, U21AiBest11Hi → 1.</summary>
        public static double AiLevel(World world, Club club)
        {
            var c = GameConfig.Current;
            double b = club.Best11(world);
            double t = c.U21AiBest11Hi > c.U21AiBest11Lo ? (b - c.U21AiBest11Lo) / (c.U21AiBest11Hi - c.U21AiBest11Lo) : 0.5;
            return Math.Max(0, Math.Min(1, t));
        }

        /// <summary>Gençlik sözleşmesi (havuzdan U21 kadrosuna alınınca): maaş = model maaşı (WageModel.Estimate — OVR'dan, taban WageMin; dünya kurulurkenkiyle aynı, deterministik),
        /// bitiş = içinde bulunulan sezonun Haziran'ı + U21ContractYears − 1 (3 yılda ilk sezon 2027 → Haziran 2029). Maaş A takımı faturasına girmez, U21 aylık işletme payıdır (Youth Setup).</summary>
        public static void YouthContract(World world, Player p)
        {
            p.Wage = Rating.WageModel.Estimate(p);
            p.ContractUntil = SeasonEndYear(world) + Math.Max(1, GameConfig.Current.U21ContractYears) - 1;
        }

        /// <summary>İçinde bulunulan sezonun bittiği yıl (Haziran): ilk sezon başlangıç yılı + 1.</summary>
        public static int SeasonEndYear(World world) => world.Settings.SeasonStart.Year + Math.Max(1, world.Calendar?.Season ?? 1);

        /// <summary>AI lig kulübü: seviye Best11'den, kadro U21AiSizeMin → U21AiSizeMax.</summary>
        public static Result BuildAi(World world, Club club, HashSet<int> taken, int seed, HashSet<int> protectedClubIds = null)
        {
            var c = GameConfig.Current; double lv = AiLevel(world, club);
            return Build(world, club, taken, seed, lv, (int)Math.Round(c.U21AiSizeMin + lv * (c.U21AiSizeMax - c.U21AiSizeMin)), protectedClubIds);
        }

        /// <summary>Havuzdan tek kulübün U21 kadrosu (yapay zekâ lig kulübü; bkz. sınıf özeti).</summary>
        /// <param name="protectedClubIds">Oyuncu alınmayan kulüpler (EuroDraw.Entrants — yarışmalarda oynayacak kulüpler; karar: maç oynayan kulüp oyuncu havuzu değildir). null: koruma yok.</param>
        public static Result Build(World world, Club club, HashSet<int> taken, int seed, double level, int size, HashSet<int> protectedClubIds = null)
        {
            bool Open(Player p) => p.ClubId.HasValue && (protectedClubIds == null || !protectedClubIds.Contains(p.ClubId.Value));
            var c = GameConfig.Current;
            var rng = new Random(unchecked(seed * 37 + club.Id * 101 + 5));
            var res = new Result { Level = level };
            res.TargetOvr = c.U21SquadOvrLow + res.Level * (c.U21SquadOvrHigh - c.U21SquadOvrLow);
            var pool = world.TransferPool.Where(p => Open(p) && !taken.Contains(p.Id) && p.Age <= c.U21MaxAge && p.Ovr >= c.U21SquadOvrMin && p.Ovr <= c.U21SquadOvrMax).ToList();
            // Yedek havuz: ana havuzda o mevkiye aday kalmadıysa (kaleci kıt: ~30 genç kaleci, 18 kulüp × 3 gerekir) OVR tabanı 10 aşağı (53+; en yakın OVR seçilir)
            var poolExt = world.TransferPool.Where(p => Open(p) && !taken.Contains(p.Id) && p.Age <= c.U21MaxAge && p.Ovr >= c.U21SquadOvrMin - 10 && p.Ovr < c.U21SquadOvrMin).ToList();

            // Şablon 25'ten büyük/küçük kadro için: şablon sırayla döner (fazlası GK/CB/RB…'ye, eksiği sondan kesilir)
            var slots = new List<Position[]>();
            while (slots.Count < size)
                foreach (var (positions, target) in Template) { for (int i = 0; i < target && slots.Count < size; i++) slots.Add(positions); }

            // Potansiyel bant kotası: kesin sayılar (rastgele değil, ki üst bant hiç şişmesin) — slotlara karışık dağıtılır
            double pHigh = (c.U21PaHighPctLo + res.Level * (c.U21PaHighPctHi - c.U21PaHighPctLo)) / 100.0;
            double pLow = (c.U21PaLowPctLo + res.Level * (c.U21PaLowPctHi - c.U21PaLowPctLo)) / 100.0;
            int nHigh = (int)Math.Round(slots.Count * pHigh), nLow = (int)Math.Round(slots.Count * pLow);
            var bands = Enumerable.Repeat(2, nHigh).Concat(Enumerable.Repeat(0, nLow)).Concat(Enumerable.Repeat(1, Math.Max(0, slots.Count - nHigh - nLow))).OrderBy(_ => rng.Next()).ToList();
            for (int si = 0; si < slots.Count; si++)
            {
                var positions = slots[si]; int band = bands[si];   // bu oyuncu için istenen potansiyel bandı
                double desired = Math.Max(c.U21SquadOvrMin, Math.Min(c.U21SquadOvrMax, res.TargetOvr + (rng.NextDouble() * 2 - 1) * c.U21SquadOvrSpread));
                var current = world.YouthOf(club).ToList();
                // Sınıf içinde en az kapsanan mevki önce (ana 2, alternatif 1 puan; eşitlikte şablon sırası)
                var ordered = positions.Select((pos, i) => (pos, i, n: current.Count(p => p.Position == pos) * 2 + current.Count(p => p.Position != pos && p.AltPositions.Contains(pos))))
                                       .OrderBy(x => x.n).ThenBy(x => x.i).Select(x => x.pos).ToArray();
                Player Pick(List<Player> from)
                {
                    Player bestP = null; double bestScore = double.MaxValue;
                    foreach (var pos in ordered)
                    {
                        foreach (var p in from)
                        {
                            if (taken.Contains(p.Id)) continue;
                            bool primary = p.Position == pos;
                            if (!primary && !p.AltPositions.Contains(pos)) continue;
                            int pb = PaBand(p, c);
                            double score = Math.Abs(p.Ovr - desired) + (primary ? 0 : 2.0)
                                         + (pb == band ? 0 : 4.0 + 2.0 * Math.Abs(pb - band))                // istenen potansiyel bandı dışı: ağır ceza (yine de bulunamazsa yakın bant)
                                         + rng.NextDouble() * 1.0;                                           // rastgelelik (aynı skorlu adaylar karışsın)
                            if (score < bestScore) { bestScore = score; bestP = p; }
                        }
                        if (bestP != null) break;   // ana/alternatif mevki bulunduysa sınıfın diğer mevkilerine geçme
                    }
                    return bestP;
                }
                var best = Pick(pool) ?? Pick(poolExt);
                if (best == null) { res.Missing++; continue; }
                world.MoveToYouth(best, club); taken.Add(best.Id); res.Players.Add(best);
                YouthContract(world, best);
                switch (PaBand(best, c)) { case 2: res.PaHigh++; break; case 1: res.PaMid++; break; default: res.PaLow++; break; }
            }
            string src = $"Best11 {club.Best11(world):0.0}";
            GameLog.Line($"{club.Name}: {src} → seviye {res.Level:0.00}, hedef OVR {res.TargetOvr:0.0}, kadro {size} → {res.Players.Count} genç" +
                         (res.Players.Count > 0 ? $", ortalama OVR {res.Players.Average(p => p.Ovr):0.0} (CA {res.Players.Average(p => p.CurrentStars):0.00}★, en az {res.Players.Min(p => p.CurrentStars):0.0}★, en çok {res.Players.Max(p => p.CurrentStars):0.0}★), yaş {res.Players.Average(p => p.Age):0.0}, potansiyel ort. {res.Players.Average(p => p.Potential ?? p.Ovr):0.0} ({res.Players.Average(p => p.PotentialStars):0.00}★); gösterilen PA üst ucu: ≥{c.U21PaHighStar:0.#}★ {res.PaHigh}, {c.U21PaMidStar:0.#}–{c.U21PaHighStar - 0.5:0.#}★ {res.PaMid}, altı {res.PaLow}" : "") +
                         (res.Missing > 0 ? $"; bulunamayan {res.Missing}" : ""));
            GameLog.Line("   " + string.Join(", ", res.Players.Select(p => $"{p.Name} ({p.Position} {p.Ovr}/{p.Potential ?? p.Ovr}, {p.Age}, PA {p.PotentialRange.low:0.#}–{p.PotentialRange.high:0.#}★)")));
            return res;
        }

        // ================= İNSAN KULÜPLERİNİN U21 DAĞITIMI =================

        private static readonly Position[] Wide = { Position.RM, Position.LM, Position.RW, Position.LW };
        private static readonly Position[] Striker = { Position.ST, Position.CF };
        private static readonly Position[] Mid = { Position.CDM, Position.CM };
        private static readonly Position[] Full = { Position.RB, Position.LB };
        /// <summary>Sınıf [A, B, C, D] başına mevki kalıbı (yuva = kabul edilen ana mevkiler). Sınıf büyüklüğü (U21ClassSize) kalıptan uzunsa kalıp baştan döner, kısaysa sondan kesilir.
        /// 4 · 6 · 8 · 12 ile kadro: 3 GK · 6 CB · 4 bek · 6 CDM/CM · 2 CAM · 5 kanat · 4 ST. A sınıfında kaleci yoktur (yüksek potansiyelli genç kaleci havuzda kıttır).</summary>
        public static readonly Position[][][] ClassTemplate =
        {
            new[] { new[] { Position.CB }, Mid, Wide, Striker },
            new[] { new[] { Position.GK }, new[] { Position.CB }, Full, Mid, Wide, Striker },
            new[] { new[] { Position.GK }, new[] { Position.CB }, new[] { Position.CB }, Full, Mid, new[] { Position.CAM }, Wide, Striker },
            new[] { new[] { Position.GK }, new[] { Position.CB }, new[] { Position.CB }, new[] { Position.RB }, new[] { Position.LB }, Mid, Mid, Mid, new[] { Position.CAM }, Wide, Wide, Striker },
        };
        public static string ClassName(int k) => ((char)('A' + k)).ToString();

        /// <summary>Hazır genç yıldız (wonderkid) — U21 havuzunun dışında (karar): gerçek PA ≥ U21WonderPaStar (4½★) VE CA ≥ U21WonderCaStar (3½★; nitelik yıldızı, form sayılmaz).
        /// İkisinden biri eksikse havuzdadır.</summary>
        public static bool IsWonderkid(Player p)
        {
            var c = GameConfig.Current;
            return p.PotentialStars >= c.U21WonderPaStar && Rating.StarRating.FromOvr(p.Ovr) >= c.U21WonderCaStar;
        }

        /// <summary>Oyuncunun sınıfı gerçek potansiyelinden: U21ClassPaStar eşikleri yukarıdan aşağı (≥ [0] → A, ≥ [1] → B, ≥ [2] → C, ≥ [3] → D); hiçbirine girmiyorsa −1.</summary>
        public static int ClassOf(Player p)
        {
            var th = GameConfig.Current.U21ClassPaStar; double pa = p.PotentialStars;
            for (int k = 0; k < th.Length && k < ClassTemplate.Length; k++) if (pa >= th[k]) return k;
            return -1;
        }

        /// <summary>Potansiyel, OVR ölçeğinde (OVR'ın altında olamaz).</summary>
        private static int Pot(Player p) => Math.Max(p.Ovr, p.Potential ?? p.Ovr);
        /// <summary>Gerçek PA yıldızı, yarım yıldız biriminde (3★ = 6, 3½★ = 7).</summary>
        private static int Star2(Player p) => (int)Math.Round(p.PotentialStars * 2);
        /// <summary>Piyasa değeri, milyon € (eşitleme ölçüsü).</summary>
        private static double ValueM(Player p) => p.Value / 1e6;

        private sealed class Slot { public int Class, Index; public Position[] Positions; public Player[] Assigned; }

        /// <summary>İnsan kulüplerinin U21 kadroları — hepsi birlikte (bkz. sınıf özeti). <paramref name="clubs"/> sırası koltuk sırasıdır. Bir yuvaya bütün kulüplere yetecek aday yoksa
        /// (sırayla: sınıfın OVR aralığı → alt sınır U21ClassOvrExt kadar aşağı → alternatif mevkisi yuvaya uyanlar) o yuva HİÇBİR kulübe verilmez (kadrolar eşit kalır; Result.Missing).</summary>
        public static Dictionary<int, Result> Distribute(World world, IList<Club> clubs, HashSet<int> taken, int seed, HashSet<int> protectedClubIds = null)
        {
            var c = GameConfig.Current;
            bool Open(Player p) => p.ClubId.HasValue && (protectedClubIds == null || !protectedClubIds.Contains(p.ClubId.Value));
            var young = world.TransferPool.Where(p => Open(p) && !taken.Contains(p.Id) && p.Age <= c.U21MaxAge).OrderBy(p => p.Id).ToList();
            return DistributeCore(world, clubs, young, taken, new Random(unchecked(seed * 37 + 911)), c.U21ClassSize, c.U21ClassOvrMin, c.U21ClassOvrMax, ClassTemplate,
                (p, club) => { world.MoveToYouth(p, club); YouthContract(world, p); }, "U21 dağıtımı", $"yarışmasız kulüplerin yaş ≤ {c.U21MaxAge} oyuncusu");
        }

        /// <summary>Yıllık girişte sınıf [A, B, C, D] başına mevki kalıbı — yıla göre dönen üç kalıp, her biri A 1 · B 2 · C 2 · D 3 yuva (U18ClassSize); üç yılda 24 genç:
        /// 3 GK · 4 CB · 3 bek · 5 CDM/CM · 2 CAM · 4 kanat · 3 ST … her yıl bir kaleci.</summary>
        private static readonly Position[][][][] IntakeTemplates =
        {
            new[] { new[] { Mid }, new[] { new[] { Position.CB }, Wide }, new[] { Full, Striker }, new[] { new[] { Position.GK }, Mid, new[] { Position.CB } } },
            new[] { new[] { Striker }, new[] { Mid, Full }, new[] { new[] { Position.CB }, Wide }, new[] { new[] { Position.GK }, new[] { Position.CAM }, Wide } },
            new[] { new[] { Wide }, new[] { new[] { Position.CB }, Striker }, new[] { Mid, new[] { Position.CAM } }, new[] { new[] { Position.GK }, Full, Mid } },
        };

        /// <summary>İNSAN KULÜPLERİNE YILLIK GENÇ DAĞITIMI (karar; tasarım §8 "Yıllık genç girişi"; GameSession.YouthIntake): o yılın U18 kuşağından her insan kulübüne U18ClassSize
        /// toplamı kadar (1 · 2 · 2 · 3 = 8) genç, U21 dağıtımındaki yöntemle eşit (denk grup + takas). Sınıflar U21 dağıtımının potansiyel sınıflarıdır (ClassOf); sınıfın CA aralığı
        /// <paramref name="reference"/> gençlerinin (o yıl ligin yapay zekâ kulüplerine girenler) aynı sınıftaki OVR ortancası ± U18ClassOvrSpread — o sınıfta referans genç yoksa aralık yok.
        /// <paramref name="candidates"/>: havuz (kulübü yarışmasız ya da dünyada olmayan gençler; dünyaya burada eklenirler). Wonderkid dağıtılmaz. Yuvanın grubu yumuşak mevki ölçüsüyle seçilir
        /// (ana mevki 0 · alternatif mevki U21AltPosPenalty · başka mevki U18OffPosPenalty): en yakın komşularıyla toplam uzaklığı en küçük aday ve o komşuları; aralıkta kulüp sayısı kadar aday
        /// yoksa alt sınır kalkar, yine yoksa yuva bir alt sınıftan dolar (DistributeCore, intake).</summary>
        public static Dictionary<int, Result> DistributeIntake(World world, IList<Club> clubs, List<Player> candidates, IEnumerable<Player> reference, int year, int seed)
        {
            var c = GameConfig.Current; int K = ClassTemplate.Length, spread = Math.Max(0, c.U18ClassOvrSpread);
            var refs = reference.ToList(); var ovrMin = new int[K]; var ovrMax = new int[K];
            for (int k = 0; k < K; k++)
            {
                var o = refs.Where(p => ClassOf(p) == k).Select(p => p.Ovr).OrderBy(v => v).ToList();
                if (o.Count == 0) { ovrMin[k] = 0; ovrMax[k] = 99; continue; }
                int med = o[o.Count / 2];
                ovrMin[k] = med - spread; ovrMax[k] = med + spread;
            }
            var template = IntakeTemplates[((year % IntakeTemplates.Length) + IntakeTemplates.Length) % IntakeTemplates.Length];
            return DistributeCore(world, clubs, candidates.OrderBy(p => p.Id).ToList(), new HashSet<int>(), new Random(unchecked(seed * 37 + year * 101 + 17)), c.U18ClassSize, ovrMin, ovrMax, template,
                (p, club) => { world.AddPlayer(p); world.MoveToYouth(p, club); YouthContract(world, p); }, $"Genç girişi {year} (insan kulüpleri)",
                $"kulübü yarışmasız ya da dünyada olmayan U18 gençleri (sınıfların OVR aralığı {string.Join(" · ", Enumerable.Range(0, K).Select(k => $"{ClassName(k)} {ovrMin[k]}–{ovrMax[k]}"))})", intake: true);
        }

        /// <summary>EŞİT DAĞITIMIN ÇEKİRDEĞİ (U21 dağıtımı ve yıllık genç girişi): <paramref name="young"/> havuzundan her kulübe sınıf başına <paramref name="sizes"/> genç,
        /// <paramref name="template"/> kalıbıyla; sınıfın CA aralığı <paramref name="ovrMin"/> / <paramref name="ovrMax"/> (null: aralık yok). Oyuncuyu kulübe <paramref name="place"/> yerleştirir.</summary>
        private static Dictionary<int, Result> DistributeCore(World world, IList<Club> clubs, List<Player> young, HashSet<int> taken, Random rng, int[] sizes, int[] ovrMin, int[] ovrMax,
            Position[][][] template, Action<Player, Club> place, string title, string poolText, bool intake = false)
        {
            var c = GameConfig.Current; int n = clubs.Count;
            var res = new Dictionary<int, Result>(); foreach (var cl in clubs) res[cl.Id] = new Result();
            if (n == 0) return res;
            double wO = W(c, 0), wP = W(c, 1), wA = W(c, 2), wS = W(c, 3), wV = W(c, 4), altPenalty = c.U21AltPosPenalty;
            int wonder = young.Count(IsWonderkid);
            int OvrMin(int k) => ovrMin != null && k < ovrMin.Length ? ovrMin[k] : 0;
            int OvrMax(int k) => ovrMax != null && k < ovrMax.Length ? ovrMax[k] : 99;
            int ext = Math.Max(0, c.U21ClassOvrExt);
            // Sınıf başına aday listesi (uzatılmış OVR aralığıyla; numara sırasıyla)
            var byClass = new List<Player>[template.Length]; var allClass = new List<Player>[template.Length];   // allClass: OVR süzgeçsiz (yıllık giriş)
            for (int k = 0; k < byClass.Length; k++) { byClass[k] = new List<Player>(); allClass[k] = new List<Player>(); }
            foreach (var p in young)
            {
                if (IsWonderkid(p)) continue;
                int k = ClassOf(p);
                if (k < 0 || k >= byClass.Length) continue;
                allClass[k].Add(p);
                if (p.Ovr >= OvrMin(k) - (intake ? 0 : ext) && p.Ovr <= OvrMax(k)) byClass[k].Add(p);
            }
            var slots = new List<Slot>();
            for (int k = 0; k < template.Length; k++)
            {
                int size = sizes != null && k < sizes.Length ? Math.Max(0, sizes[k]) : 0; var pat = template[k];
                for (int i = 0; i < size; i++) slots.Add(new Slot { Class = k, Index = slots.Count, Positions = pat[i % pat.Length] });
            }

            bool Primary(Slot s, Player p) => Array.IndexOf(s.Positions, p.Position) >= 0;
            bool Alt(Slot s, Player p) => p.AltPositions.Any(a => Array.IndexOf(s.Positions, a) >= 0);
            // ---- 1) Yuva yuva denk grup: sınıflar A → C; sınıf içinde adayı en az olan yuva önce (kıt mevki önce seçer) ----
            int skipped = 0, lowered = 0, loose = 0, offPos = 0;
            foreach (var s in slots.OrderBy(x => x.Class).ThenBy(x => byClass[x.Class].Count(p => p.Ovr >= OvrMin(x.Class) && Primary(x, p))).ThenBy(x => x.Index).ToList())
            {
                if (intake)
                {
                    // YILLIK GİRİŞ: yuvanın adayları tek listedir — mevki yumuşak ölçüdür (ana mevki 0, alternatif mevki U21AltPosPenalty, başka mevki U18OffPosPenalty). Sırayla denenir:
                    // sınıfın OVR aralığı → alt sınırsız → bir alt sınıf. Grup: en yakın n − 1 adayıyla toplam uzaklığı en küçük olan aday ve o komşuları (sınıfın OVR ortasına uzaklık da sayılır) —
                    // değeri ya da gücü ayrık duran genç gruba girmez; kulüplerin payı birbirine yakın çıkar.
                    double offPenalty = c.U18OffPosPenalty; List<Player> best = null; int bestClass = s.Class; bool bestLoose = false;
                    double Pen(Player p) => Primary(s, p) ? 0 : Alt(s, p) ? altPenalty : offPenalty;
                    for (int k = s.Class; k < template.Length && best == null; k++)
                        for (int stage = 0; stage < 2 && best == null; stage++)
                        {
                            int kk = k, lo = stage == 0 ? OvrMin(k) : 0;
                            var cand = allClass[kk].Where(p => !taken.Contains(p.Id) && p.Ovr >= lo && p.Ovr <= OvrMax(kk)).ToList();
                            if (cand.Count < n) continue;
                            double mid = (OvrMin(kk) + OvrMax(kk)) / 2.0, bestCost = double.MaxValue; var dist = new double[cand.Count]; var idx = new int[cand.Count];
                            for (int a = 0; a < cand.Count; a++)
                            {
                                var pa = cand[a];
                                for (int b = 0; b < cand.Count; b++)
                                {
                                    var pb = cand[b]; idx[b] = b;
                                    dist[b] = wO * Math.Abs(pb.Ovr - pa.Ovr) + wP * Math.Abs(Pot(pb) - Pot(pa)) + wA * Math.Abs(pb.Age - pa.Age) + wS * Math.Abs(Star2(pb) - Star2(pa)) + wV * Math.Abs(ValueM(pb) - ValueM(pa)) + Pen(pb);
                                }
                                Array.Sort(dist, idx);   // en yakınlar başta (eşitlikte sıra önemsiz: toplam aynı)
                                double cost = n * wO * Math.Abs(pa.Ovr - mid); for (int t = 0; t < n; t++) cost += dist[t];
                                if (cost < bestCost - 1e-9) { bestCost = cost; best = idx.Take(n).Select(t => cand[t]).OrderBy(p => p.Id).ToList(); }
                            }
                            bestClass = kk; bestLoose = stage == 1;
                        }
                    if (best == null) { skipped++; continue; }
                    if (bestClass != s.Class) { lowered++; s.Class = bestClass; }
                    if (bestLoose) loose++;
                    offPos += best.Count(p => !Primary(s, p));
                    foreach (var p in best) taken.Add(p.Id);
                    s.Assigned = best.OrderBy(_ => rng.Next()).ToArray();
                    continue;
                }
                var free = byClass[s.Class].Where(p => !taken.Contains(p.Id)).ToList();
                var tiers = new[]
                {
                    free.Where(p => p.Ovr >= OvrMin(s.Class) && Primary(s, p)).ToList(),    // sınıfın OVR aralığı, ana mevki
                    free.Where(p => p.Ovr < OvrMin(s.Class) && Primary(s, p)).ToList(),     // alt sınırın altı (U21ClassOvrExt), ana mevki
                    free.Where(p => !Primary(s, p) && Alt(s, p)).ToList(),                  // alternatif mevkisi yuvaya uyan
                };
                var group = new List<Player>();
                foreach (var tier in tiers)
                {
                    if (group.Count + tier.Count <= n) { group.AddRange(tier); if (group.Count == n) break; continue; }
                    // Basamakta gerekenden çok aday var: boş grupta rastgele bir oyuncu, dolmaya başlamış grupta grubun ortalaması ölçü olur — ona en yakınlar alınır
                    double ro, rp, ra, rs, rv;
                    if (group.Count == 0) { var a = tier[rng.Next(tier.Count)]; ro = a.Ovr; rp = Pot(a); ra = a.Age; rs = Star2(a); rv = ValueM(a); }
                    else { ro = group.Average(p => (double)p.Ovr); rp = group.Average(p => (double)Pot(p)); ra = group.Average(p => (double)p.Age); rs = group.Average(p => (double)Star2(p)); rv = group.Average(ValueM); }
                    group.AddRange(tier.OrderBy(p => wO * Math.Abs(p.Ovr - ro) + wP * Math.Abs(Pot(p) - rp) + wA * Math.Abs(p.Age - ra) + wS * Math.Abs(Star2(p) - rs) + wV * Math.Abs(ValueM(p) - rv) + (Primary(s, p) ? 0 : altPenalty)).ThenBy(p => p.Id).Take(n - group.Count));
                    break;
                }
                if (group.Count < n) { skipped++; continue; }   // bütün kulüplere yetmiyor: yuva kimseye verilmez
                foreach (var p in group) taken.Add(p.Id);
                s.Assigned = group.OrderBy(_ => rng.Next()).ToArray();   // kulüplere rastgele
            }

            // ---- 2) Eşitleme: aynı yuvanın oyuncuları kulüpler arasında takas edilir; ölçü genel toplamın ve sınıf toplamlarının kulüpler arası kareleri (OVR, potansiyel, yaş, PA yıldızı; değerde yalnız genel toplam; ağırlıklı) ----
            var filled = slots.Where(x => x.Assigned != null).ToList();
            int K = template.Length; const int M = 5, MClass = 4;   // ölçü sayısı; ilk MClass ölçü sınıf sınıf da eşitlenir
            var cs = new double[M, K, n]; var ts = new double[M, n];   // [ölçü, sınıf, kulüp] ve [ölçü, kulüp]
            double Val(Player p, int m) => m == 0 ? p.Ovr : m == 1 ? Pot(p) : m == 2 ? p.Age : m == 3 ? Star2(p) : ValueM(p);
            foreach (var s in filled) for (int i = 0; i < n; i++) for (int m = 0; m < M; m++) { double v = Val(s.Assigned[i], m); cs[m, s.Class, i] += v; ts[m, i] += v; }
            double[] w = { wO, wP, wA, wS, wV };
            int swaps = 0; bool improved = true;
            for (int pass = 0; improved && pass < c.U21BalancePasses; pass++)
            {
                improved = false;
                foreach (var s in filled)
                    for (int i = 0; i < n; i++)
                        for (int j = i + 1; j < n; j++)
                        {
                            double delta = 0;
                            for (int m = 0; m < M; m++)
                            {
                                double d = Val(s.Assigned[i], m) - Val(s.Assigned[j], m);   // takasta i kulübü d kaybeder, j kulübü d kazanır
                                if (d == 0) continue;
                                delta += w[m] * (2 * d * d - 2 * d * (ts[m, i] - ts[m, j]));                                                    // genel toplam
                                if (m < MClass) delta += w[m] * (2 * d * d - 2 * d * (cs[m, s.Class, i] - cs[m, s.Class, j]));                   // sınıf toplamı (değerde yok: yalnız genel toplam eşitlenir)
                            }
                            if (delta >= -1e-9) continue;
                            for (int m = 0; m < M; m++) { double d = Val(s.Assigned[i], m) - Val(s.Assigned[j], m); cs[m, s.Class, i] -= d; cs[m, s.Class, j] += d; ts[m, i] -= d; ts[m, j] += d; }
                            var t = s.Assigned[i]; s.Assigned[i] = s.Assigned[j]; s.Assigned[j] = t;
                            swaps++; improved = true;
                        }
            }

            // ---- 3) Kadrolara yaz (koltuk sırası, kalıp sırası) ----
            for (int i = 0; i < n; i++)
            {
                var club = clubs[i]; var r = res[club.Id]; r.Missing = skipped;
                foreach (var s in filled)
                {
                    var p = s.Assigned[i];
                    place(p, club); r.Players.Add(p);
                    r.ClassCount[s.Class]++; r.ClassOvr[s.Class] += p.Ovr; r.ClassPot[s.Class] += Pot(p); r.ClassAge[s.Class] += p.Age; r.ClassStar[s.Class] += Star2(p); r.ClassValue[s.Class] += p.Value;
                    switch (PaBand(p, c)) { case 2: r.PaHigh++; break; case 1: r.PaMid++; break; default: r.PaLow++; break; }
                }
            }

            // ---- Günlük ----
            string Span(Func<Result, int> f) { var v = clubs.Select(x => f(res[x.Id])).ToList(); return $"{v.Min()}–{v.Max()} (fark {v.Max() - v.Min()})"; }
            string SpanM(Func<Result, long> f) { var v = clubs.Select(x => f(res[x.Id]) / 1e6).ToList(); return $"€{v.Min():0.0}M–€{v.Max():0.0}M (fark €{v.Max() - v.Min():0.0}M)"; }
            GameLog.Line($"{title}: {n} insan kulübü × {filled.Count} genç (kalıp {slots.Count} yuva; adayı yetmediği için verilmeyen yuva {skipped}); havuz: {poolText} {young.Count}, wonderkid olarak dışarıda {wonder}; " +
                         string.Join(" · ", Enumerable.Range(0, K).Select(k => $"sınıf {ClassName(k)} aday {byClass[k].Count} (OVR {OvrMin(k)}–{OvrMax(k)} içinde {byClass[k].Count(p => p.Ovr >= OvrMin(k))})")) + $"; eşitleme takası {swaps}" + (intake ? $"; alt sınıftan dolan yuva {lowered}, OVR alt sınırı kaldırılan yuva {loose}, yuvanın mevkisi dışında verilen genç {offPos}" : ""));
            for (int k = 0; k < K; k++) { int kk = k; GameLog.Line($"   sınıf {ClassName(k)}: kulüp başına {Span(r => r.ClassCount[kk])} genç; OVR toplamı {Span(r => r.ClassOvr[kk])}, potansiyel toplamı {Span(r => r.ClassPot[kk])}, yaş toplamı {Span(r => r.ClassAge[kk])}, PA yıldızı toplamı (yarım yıldız) {Span(r => r.ClassStar[kk])}, değer toplamı {SpanM(r => r.ClassValue[kk])}"); }
            GameLog.Line($"   toplam: OVR {Span(r => r.SumOvr)}, potansiyel {Span(r => r.SumPot)}, yaş {Span(r => r.SumAge)}, PA yıldızı (yarım yıldız) {Span(r => r.SumStar)}, değer {SpanM(r => r.SumValue)}");
            foreach (var club in clubs)
            {
                var r = res[club.Id]; if (r.Players.Count == 0) { GameLog.Line($"{club.Name}: genç yok"); continue; }
                GameLog.Line($"{club.Name}: {r.Players.Count} genç ({string.Join(" · ", Enumerable.Range(0, K).Select(k => $"{ClassName(k)} {r.ClassCount[k]}"))}); OVR toplamı {r.SumOvr} (ort {r.Players.Average(p => p.Ovr):0.0}), potansiyel toplamı {r.SumPot} (ort {r.Players.Average(p => (double)Pot(p)):0.0}; {r.Players.Average(p => p.PotentialStars):0.00}★), yaş ort {r.Players.Average(p => p.Age):0.0}");
                GameLog.Line("   " + string.Join(", ", r.Players.Select(p => $"{ClassName(ClassOf(p))} {p.Name} ({p.Position} {p.Ovr}/{Pot(p)}, {p.Age}, PA {p.PotentialRange.low:0.#}–{p.PotentialRange.high:0.#}★)")));
            }
            return res;
        }

        /// <summary>U21MatchWeights[i] — [0] OVR, [1] potansiyel, [2] yaş, [3] gerçek PA yıldızı (yarım yıldız birimi), [4] değer (milyon €).</summary>
        private static double W(GameConfig c, int i) => c.U21MatchWeights != null && i < c.U21MatchWeights.Length ? c.U21MatchWeights[i] : 1.0;
    }
}
