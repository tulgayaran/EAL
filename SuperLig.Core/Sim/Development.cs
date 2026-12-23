using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// OYUNCU GELİŞİMİ VE YAŞLANMA (karar; tasarım §9.4; sayılar GameConfig.Dev*). Her ayın 1'inde dünyadaki bütün oyunculara bir aylık adım uygulanır
    /// (<see cref="MonthlyStep"/>; GameSession.MonthlyDevelopment — 1 Temmuz'da sezon geçişinden önce: biten sezonun dakikaları ve yaşıyla). Aylık adım yıllık değişimin 1/12'sidir;
    /// kesirli kısım kurayla tam puana yuvarlanır (kura: dünya seed'i + oyuncu + ay — her makinede aynı). Adımın dört parçası vardır:
    ///
    /// GELİŞİM — OVR'si potansiyelinin altındaki oyuncu: yılda kalan farkın DevGrowRate payı kapanır (oyuncu ve sezon başına kura)
    ///   × YAŞ ÇARPANI (<see cref="AgeFactor(int)"/> — karar: kademeli): gelişim yaşı DevGrowFullAge ve altında 1, sonraki her yaşta DevGrowTaper'ın sıradaki değeri, dizi bitince 0 (gelişim biter)
    ///   × profesyonellik, hırs, teknik ekip ve yaşa göre ağırlıklandırılmış maç deneyimi.
    ///   Yalnız aynı kulüpte ve aynı dönemde oynanan resmî dakikalar karşılaştırılır.
    ///   OVR kazancı ham puana çevrilir (kalibrasyon eğrisinin o noktadaki eğimi, ±3 ham puanlık pencerede) ve oyuncunun mevkisinin anahtar niteliklerine (RatingCalculator.WeightsOf)
    ///   eşit olasılıkla, birer iç puan (1–99) olarak dağıtılır: her puan, niteliğin ağırlığı kadar ham puan harcar.
    ///   ÖTEKİ NİTELİKLER de gelişir (karar): mevkinin anahtarı olmayan her nitelik, o ay bir anahtar niteliğin beklenen kazancının DevOtherShare payı kadar kazanır (oyuncu ve ay başına
    ///   aralıktan kura; kesir nitelik başına kurayla yuvarlanır) — OVR hesabına girmediklerinden potansiyele doğru gidişi değiştirmez. Bu kazanç kaydedilmez: o ayın beklenen anahtar
    ///   kazancı kayda tek bir işaretle yazılır (<see cref="GrowMark"/>), öteki niteliklerin kazancı ondan yeniden hesaplanır (<see cref="OtherGain"/>).
    /// GERİLEME — DevDeclineAge'in üç yaş basamağında fizik nitelikler yılda DevDeclinePhysical, teknik nitelikler DevDeclineTechnical iç puan düşer (basamağın aralığından oyuncu ve
    ///   sezon başına kura; nitelik başına ayrı kurayla). Nitelik 1'in altına inmez.
    /// ZİHİNSEL ARTIŞ — gelişim yaşı DevMentalMinAge ile DevMentalMaxAge arasındaki oyuncuda zihinsel nitelikler yılda DevMentalGain iç puan artar.
    /// DALGALANMA — her niteliğin kalıcı değerinin üstüne geçici bir sapma biner (<see cref="WaveOffset"/>): oyuncu ve nitelik başına DevWaveMonths ay süren dönemler; her dönemde
    ///   DevWaveChance olasılıkla sapma vardır — yarı yarıya aşağı ya da yukarı, 1 … DevWaveAmp iç puan —, yoksa nitelik kalıcı değerindedir. Aylık adım niteliğe sapmanın bu ayki değeri ile
    ///   geçen ayki değeri arasındaki farkı uygular: nitelik bir ay bir iki puan düşer, dönem bitince geri gelir; sapma birikmez (en çok ±DevWaveAmp). Sapma yalnız dünya seed'ine, oyuncuya,
    ///   niteliğe ve aya bağlıdır: saklanmaz, geçmiş aylar için yeniden hesaplanır (<see cref="History"/>).
    ///   TAVAN PAYI: artı sapma oyuncuyu potansiyelinin üstüne çıkarırsa aşan kısım kırpılır ve kayda ayrı bir işaretle yazılır (<see cref="CutBase"/>); sapma değişince geri verilir — kırpılan sapma
    ///   niteliği kalıcı olarak düşürmez.
    /// KALECİ — bütün yaş eşikleri DevGkAgeShift yıl geç işler; gerileyen fizik kümesine Reflexes, One on Ones ve Aerial Reach, teknik kümeye Handling, Kicking, Punching ve Throwing,
    ///   zihinsel kümeye Communication ve Command of Area girer.
    /// Potansiyel değişmez. Bireysel antrenman (IndividualTraining) bundan bağımsız sürer.
    ///
    /// GELİŞİM KAYDI (Player.DevLog; oyuncu sayfasının DEVELOPMENT grafiği — tasarım §11.6): gelişim, gerileme, zihinsel artış ve bireysel antrenmanın verdiği her iç puan, ayıyla kaydedilir
    /// (<see cref="Log"/>; dalgalanma ve anahtar olmayan niteliklerin kazancı kaydedilmez — hesaplanır). Kayıt son DevHistoryMonths ayı tutar. İlk adımın ayı World.DevStartMonth'tur: grafik bir önceki aydan (adımsız değerler) başlar.
    ///
    /// YAZ DEĞERLEMESİ (<see cref="Revalue"/>; sezon geçişinde, yaşlar arttıktan sonra): piyasa değeri, formülün bugünkü OVR ve yaşla verdiği değerin son değerlemedeki OVR ve bir önceki
    /// yaşla verdiği değere oranıyla çarpılır (oran olduğu için oyuncunun kura payı korunur). Maaşlar sözleşmeyle kalır.
    /// </summary>
    public static class Development
    {
        /// <summary>Bir aylık adımın özeti: verilen ve düşen kalıcı iç puan sayıları (anahtar nitelikler, gerileme, zihinsel artış), puan alan ve puan kaybeden oyuncu sayıları, dalgalanmayla değişen nitelik sayısı, anahtar olmayan niteliklere verilen iç puan.</summary>
        public sealed class StepResult { public int Up, Down, Grew, Declined, Waved, Other; }

        private const int ItRate = 301, ItGrow = 302, ItPhys = 303, ItTech = 304, ItMent = 305, ItWave = 306, ItOther = 307;
        /// <summary>Gelişim kaydındaki işaret (nitelik değil; History atlar): farkı = o ayın beklenen anahtar puan sayısı × MarkScale (1/8 puan duyarlık; kesri kurayla). Anahtar olmayan
        /// niteliklerin o ayki kazancı bundan hesaplanır (OtherGain).</summary>
        public const Attr GrowMark = (Attr)200;
        private const int MarkScale = 8;
        /// <summary>Gelişim kaydında dalgalanmanın tavan payı (nitelik no = CutBase + nitelik): potansiyel tavanına çarpan artı sapmanın kırpılan iç puanı (−) ve sapma değişince geri verilmesi (+). Kalıcı değişim değildir:
        /// History geri yürürken o niteliğe işler, Trend saymaz.</summary>
        private const int CutBase = 100;
        private static bool IsCut(Attr code) => (int)code >= CutBase && (int)code < CutBase + Attributes.Count;

        private static readonly Attr[] Physical = Group("Physical"), Technical = Group("Technical"), MentalAll = Group("Mental"), Goalkeeping = Group("Goalkeeping");
        private static readonly Attr[] Mental = { Attr.Anticipation, Attr.Composure, Attr.Concentration, Attr.Decisions, Attr.Leadership, Attr.OffTheBall, Attr.Positioning, Attr.Teamwork, Attr.Vision };
        private static readonly Attr[] GkPhysical = Physical.Concat(new[] { Attr.Reflexes, Attr.OneOnOnes, Attr.AerialReach }).ToArray();
        private static readonly Attr[] GkTechnical = { Attr.Handling, Attr.Kicking, Attr.Punching, Attr.Throwing };
        private static readonly Attr[] GkMental = Mental.Concat(new[] { Attr.Communication, Attr.CommandOfArea }).ToArray();
        /// <summary>Dalgalanan nitelikler: saha oyuncusunda Technical + Mental + Physical, kalecide Goalkeeping + Mental + Physical (oyuncu sayfasının üç sütunu).</summary>
        private static readonly Attr[] WaveOutfield = Technical.Concat(MentalAll).Concat(Physical).ToArray(), WaveGk = Goalkeeping.Concat(MentalAll).Concat(Physical).ToArray();
        private static Attr[] Group(string name) { foreach (var g in AttrInfo.Groups) if (g.name == name) return g.attrs; return Array.Empty<Attr>(); }

        private static double Range(double[] r, double u) => r == null || r.Length == 0 ? 0 : r.Length == 1 ? r[0] : r[0] + (r[1] - r[0]) * u;
        /// <summary>Yaş basamağının [en az, en çok] aralığından değer (dizi basamak başına iki sayı); basamak −1 ya da dizi kısaysa 0.</summary>
        private static double Band(double[] r, int band, double u) => band < 0 || r == null || r.Length < 2 * band + 2 ? 0 : r[2 * band] + (r[2 * band + 1] - r[2 * band]) * u;

        /// <summary>Ay sayacı (yıl × 12 + ay − 1): gelişim kaydının ve dalgalanmanın zaman birimi.</summary>
        public static int MonthIndex(DateTime d) => d.Year * 12 + d.Month - 1;
        /// <summary>Ay sayacının ayı (ayın 1'i).</summary>
        public static DateTime MonthDate(int month) => new DateTime(month / 12, month % 12 + 1, 1);

        /// <summary>Gelişim yaşı: kalecide yaş eşikleri DevGkAgeShift yıl geç işler.</summary>
        public static int DevAge(Player p) => p.Age - (p.IsGoalkeeper ? GameConfig.Current.DevGkAgeShift : 0);

        /// <summary>Professionalism çarpanı 0,8–1,2 (gizli nitelik 1–20; yoksa 10) — bireysel antrenmandakiyle aynı.</summary>
        public static double ProfFactor(Player p)
        {
            int prof = p.Hidden[HiddenAttr.Professionalism] == 0 ? 10 : p.Hidden.Fm(HiddenAttr.Professionalism);
            return 0.8 + Math.Max(1, Math.Min(20, prof)) / 20.0 * 0.4;
        }

        /// <summary>Oyuncunun bu sezonki resmî maç dakikası (lig, kupalar, Avrupa; hazırlık maçları yok).</summary>
        public static int SeasonMinutes(Player p)
        {
            int m = 0;
            foreach (var kv in p.CompStats) if (kv.Key != (int)CompetitionKind.Friendly) m += kv.Value.Minutes;
            return m;
        }

        /// <summary>Kulüp başına bu sezon oynanmış resmî maç sayısı.</summary>
        public static Dictionary<int, int> PlayedByClub(World w)
        {
            var d = new Dictionary<int, int>();
            foreach (var m in w.AllMatches())
            {
                if (!m.Played || m.Competition == CompetitionKind.Friendly) continue;
                d[m.HomeClubId] = (d.TryGetValue(m.HomeClubId, out int h) ? h : 0) + 1;
                d[m.AwayClubId] = (d.TryGetValue(m.AwayClubId, out int a) ? a : 0) + 1;
            }
            return d;
        }

        /// <summary>Oyuncu başına süren kiralık (oyuncu alan kulüpte) — adımda bir kez kurulur.</summary>
        public static Dictionary<int, PlayerLoan> ActiveLoans(World w)
        {
            var d = new Dictionary<int, PlayerLoan>();
            foreach (var l in w.Loans) if (l.Status == LoanStatus.Active) d[l.PlayerId] = l;
            return d;
        }

        public static double AmbitionFactor(Player p)
        {
            int ambition = p.Hidden[HiddenAttr.Ambition] == 0 ? 10 : p.Hidden.Fm(HiddenAttr.Ambition);
            return 1 + 0.005 * (ambition - 10);
        }

        // Aylık hesap için bir kez oluştur. Rakip seviyelerini hiçbir oyuncu
        // gelişmeden önce sabitle, oyuncuların işlenme sırası sonucu değiştirmesin.
        private sealed class Exposure
        {
            public readonly Dictionary<int, List<DateTime>> Games = new Dictionary<int, List<DateTime>>();
            public readonly Dictionary<int, double> Minutes = new Dictionary<int, double>();
            public readonly Dictionary<int, DateTime> Since = new Dictionary<int, DateTime>();

            public Exposure(World w, Dictionary<int, PlayerLoan> loans)
            {
                foreach (var loan in w.Loans)
                    if (loan.Status == LoanStatus.Ended && loan.Ends.Date >= w.SeasonStartDate
                        && w.GetPlayer(loan.PlayerId)?.ClubId == loan.FromClubId
                        && (!Since.TryGetValue(loan.PlayerId, out var last) || last < loan.Ends.Date))
                        Since[loan.PlayerId] = loan.Ends.Date;
                if (loans != null)
                    foreach (var loan in loans.Values)
                        if (w.GetPlayer(loan.PlayerId)?.ClubId == loan.ToClubId) Since[loan.PlayerId] = loan.Starts.Date;

                var strength = new Dictionary<int, double>();
                double Level(int id)
                {
                    if (!strength.TryGetValue(id, out double v)) strength[id] = v = w.GetClub(id)?.Best11(w) ?? 0;
                    return v;
                }
                void Add(int id, DateTime date)
                {
                    if (!Games.TryGetValue(id, out var dates)) Games[id] = dates = new List<DateTime>();
                    dates.Add(date);
                }
                foreach (var game in w.AllMatches())
                {
                    if (!game.Played || game.Competition == CompetitionKind.Friendly) continue;
                    var date = game.Date.Date;
                    Add(game.HomeClubId, date); Add(game.AwayClubId, date);
                    if (game.Summary == null) continue;
                    foreach (var line in game.Summary.Players)
                    {
                        if (line.Minutes <= 0) continue;
                        int id = line.Team == 0 ? game.HomeClubId : game.AwayClubId;
                        var p = w.GetPlayer(line.PlayerId);
                        if (p == null || p.ClubId != id || date < Start(p)) continue;
                        double level = Level(line.Team == 0 ? game.AwayClubId : game.HomeClubId);
                        double gap = level - p.Ovr;
                        // Uygun zorlukta tam katkı. Çok kolay veya oyuncuyu aşan
                        // rakiplerde bile resmî dakikanın en az %75'i geçerli.
                        double discount = level <= 0 ? 0 : Math.Max(0, Math.Max(-gap - 6, gap - 12)) * 0.015;
                        Minutes.TryGetValue(p.Id, out double previous);
                        Minutes[p.Id] = previous + Math.Min(90, line.Minutes) * (1 - Math.Min(0.25, discount));
                    }
                }
            }

            public DateTime Start(Player p)
            {
                var date = p.JoinedOn?.Date ?? DateTime.MinValue;
                return Since.TryGetValue(p.Id, out var start) && start > date ? start : date;
            }
        }

        public static double PlayFactor(World w, Player p, Dictionary<int, int> played, Dictionary<int, PlayerLoan> loans)
            => Experience(w, p, played, loans, new Exposure(w, loans));

        private static double Experience(World w, Player p, Dictionary<int, int> played, Dictionary<int, PlayerLoan> loans, Exposure exposure)
        {
            var c = GameConfig.Current; var f = c.DevPlayFactor;
            if (f == null || f.Length < 2) return 1;
            // 15–17 yaşta eğitimin tabanı yüksek. 18–22 arasında süre ağırlığı artar.
            double weight = Math.Min(1, 0.25 + Math.Max(0, p.Age - 17) * 0.15);
            double floor = Math.Max(f[0], Math.Min(1, c.DevPlayYoungFloor));
            double lo = floor + (f[0] - floor) * weight, hi = 1 + (Math.Max(1, f[1]) - 1) * weight;
            if (!p.ClubId.HasValue) return lo;
            int club = p.ClubId.Value;
            PlayerLoan loan = null; loans?.TryGetValue(p.Id, out loan);
            if (loan != null && loan.ToClubId == club && w.GetClub(club)?.IsHuman != true && !LoanAi.Tracked(w, w.GetClub(club)))
            {
                int months = loan.MonthsPlayed + loan.MonthsUnused;
                return months <= 0 ? 1 : lo + (hi - lo) * loan.MonthsPlayed / months;
            }
            DateTime since = exposure.Start(p);
            bool partial = since > w.SeasonStartDate;
            int n = played != null && played.TryGetValue(club, out int k) ? k : 0;
            if (partial)
                n = exposure.Games.TryGetValue(club, out var dates) ? dates.Count(d => d >= since) : 0;
            if (n <= 0) return 1;
            // Eski kayıtta özet yoksa, sezon toplamı yalnız tek kulüp için güvenlidir.
            if (!exposure.Minutes.TryGetValue(p.Id, out double minutes)) minutes = partial ? 0 : SeasonMinutes(p);
            double full = c.DevPlayFullShare > 0 ? c.DevPlayFullShare : 1;
            double fraction = Math.Max(0, Math.Min(1, minutes / (n * 90 * full)));
            double evidence = Math.Min(1, (double)n / Math.Max(1, c.DevPlayMinMatches));
            return 1 + evidence * (lo + (hi - lo) * fraction - 1);
        }

        /// <summary>GELİŞİMİN YAŞ ÇARPANI (karar: kademeli): gelişim yaşı (DevAge — kalecide kaydırılmış) DevGrowFullAge ve altında 1; sonraki her yaşta DevGrowTaper'ın sıradaki değeri
        /// (DevGrowFullAge + 1 → [0], + 2 → [1], …); dizi bitince 0 — potansiyele doğru gelişim biter.</summary>
        public static double AgeFactor(int devAge)
        {
            var c = GameConfig.Current; int i = devAge - c.DevGrowFullAge - 1;
            if (i < 0) return 1.0;
            var t = c.DevGrowTaper;
            return t != null && i < t.Length ? Math.Max(0.0, t[i]) : 0.0;
        }
        /// <summary>Oyuncunun bugünkü yaş çarpanı (0 = potansiyele doğru gelişimi bitmiş).</summary>
        public static double AgeFactor(Player p) => p == null ? 0.0 : AgeFactor(DevAge(p));

        /// <summary>Yıllık gelişim payı (kalan farkın kesri), çarpanlarıyla: DevGrowRate kurası × yaş çarpanı × Professionalism × antrenör × oynama payı. Gelişmeyen oyuncuda 0.</summary>
        public static double GrowShare(World w, Player p, Dictionary<int, int> played, Dictionary<int, PlayerLoan> loans)
            => Growth(w, p, played, loans, new Exposure(w, loans));

        private static double Growth(World w, Player p, Dictionary<int, int> played, Dictionary<int, PlayerLoan> loans, Exposure exposure)
        {
            var c = GameConfig.Current;
            double af = AgeFactor(DevAge(p));
            if (af <= 0 || !p.Potential.HasValue || p.Potential.Value <= p.Ovr) return 0;
            double rate = Range(c.DevGrowRate, MoraleModel.Unit(MoraleModel.Salt(w.Settings.Seed, p.Id, w.SeasonYear, ItRate)));
            var club = p.ClubId.HasValue ? w.GetClub(p.ClubId.Value) : null;
            return rate * af * ProfFactor(p) * AmbitionFactor(p) * StaffEffects.DevelopmentFactor(w, club, p) * Experience(w, p, played, loans, exposure);
        }

        /// <summary>OVR'nin ham puana göre eğimi (kalibrasyon eğrisi basamaklıdır: ±3 ham puanlık pencerede; en az 0,4).</summary>
        public static double OvrSlope(double raw) => Math.Max(0.4, (RatingCalculator.Calibrate(raw + 3) - RatingCalculator.Calibrate(raw - 3)) / 6.0);

        public static bool AtPotential(Player p) => p.Potential.HasValue && p.Ovr >= p.Potential.Value;

        // Kalibrasyon, yuvarlama ve oyuncuya özgü OVR düzeltmesi de hesaba girer.
        internal static bool TryGain(Player p, Attr a)
        {
            int value = p.Attributes[a];
            if (value <= 0 || value >= 99) return false;
            p.Attributes[a] = value + 1;
            if (!p.Potential.HasValue || p.Ovr <= p.Potential.Value) return true;
            p.Attributes[a] = value;
            return false;
        }

        /// <summary>Kesirli beklenen değeri kurayla tam sayıya yuvarlar.</summary>
        private static int Draw(double x, long salt)
        {
            if (x <= 0) return 0;
            int whole = (int)Math.Floor(x);
            return whole + (MoraleModel.Unit(salt) < x - whole ? 1 : 0);
        }

        // ---------- Anahtar olmayan nitelikler ----------

        /// <summary>Oyuncunun mevkisinin anahtar nitelikleri (OVR ağırlığı olan ve oyuncuda bulunanlar).</summary>
        private static (Attr a, double w)[] KeyAttrs(Player p) => RatingCalculator.WeightsOf(p.Position).Where(k => k.w > 0 && p.Attributes[k.a] > 0).ToArray();

        /// <summary>Anahtar olmayan bir niteliğin o ayki kazancı (iç puan): beklenen anahtar puan sayısı (mark ÷ MarkScale) ÷ anahtar nitelik sayısı × DevOtherShare (oyuncu ve ay başına kura),
        /// kesri nitelik başına kurayla. Yalnız seed, oyuncu, ay, nitelik ve işarete bağlıdır: adım da geçmiş de (History) bunu kullanır.</summary>
        public static int OtherGain(long seed, int playerId, int month, Attr a, int mark, int keyCount)
        {
            if (mark <= 0 || keyCount <= 0) return 0;
            double share = Range(GameConfig.Current.DevOtherShare, MoraleModel.Unit(MoraleModel.Salt(seed, playerId, month, ItOther)));
            return Draw(share * (mark / (double)MarkScale) / keyCount, MoraleModel.Salt(seed, playerId, month, ItOther * 1000L + (int)a));
        }

        // ---------- Dalgalanma ----------

        /// <summary>Niteliğin verilen aydaki geçici sapması (iç puan; −DevWaveAmp … +DevWaveAmp; çoğu ay 0) — sınıf özeti "DALGALANMA". Yalnız seed, oyuncu, nitelik ve aya bağlıdır.</summary>
        public static int WaveOffset(long seed, int playerId, Attr attr, int month)
        {
            var c = GameConfig.Current; var len = c.DevWaveMonths;
            if (c.DevWaveAmp <= 0 || c.DevWaveChance <= 0 || len == null || len.Length < 2) return 0;
            long key = playerId * 64L + (int)attr;
            int lo = Math.Max(1, len[0]), hi = Math.Max(lo, len[1]);
            int span = Math.Min(hi, lo + (int)(MoraleModel.Unit(MoraleModel.Salt(seed, key, ItWave, 1)) * (hi - lo + 1)));   // bu niteliğin dönem uzunluğu (ay)
            int phase = (int)(MoraleModel.Unit(MoraleModel.Salt(seed, key, ItWave, 2)) * span) % span;                         // dönemin başladığı ay kayması
            int period = (month + phase) / span;
            double u = MoraleModel.Unit(MoraleModel.Salt(seed, key, ItWave * 1000L + 3, period));
            if (u >= c.DevWaveChance) return 0;
            int amp = Math.Min(c.DevWaveAmp, 1 + (int)(MoraleModel.Unit(MoraleModel.Salt(seed, key, ItWave * 1000L + 4, period)) * c.DevWaveAmp));
            return u < c.DevWaveChance / 2 ? -amp : amp;
        }

        /// <summary>Ayın adımında niteliğe uygulanan dalgalanma farkı: bu ayki sapma − geçen ayki sapma.</summary>
        public static int WaveDelta(long seed, int playerId, Attr attr, int month) => WaveOffset(seed, playerId, attr, month) - WaveOffset(seed, playerId, attr, month - 1);

        /// <summary>Oyuncunun dalgalanan nitelikleri (mevkisine göre).</summary>
        public static Attr[] WaveAttrs(Player p) => p.IsGoalkeeper ? WaveGk : WaveOutfield;

        // ---------- Gelişim kaydı ----------

        private static int Pack(int month, Attr a, int delta) => (month << 16) | ((int)a << 8) | (delta & 0xFF);
        private static int MonthOf(int e) => e >> 16;
        private static Attr AttrOf(int e) => (Attr)((e >> 8) & 0xFF);
        private static int DeltaOf(int e) => (sbyte)(e & 0xFF);

        /// <summary>Kalıcı bir nitelik değişimini oyuncunun gelişim kaydına yazar (ay: değişimin olduğu ay). Aynı ayın aynı niteliği tek kayıtta toplanır; toplamı 0 olan kayıt silinir.</summary>
        public static void Log(Player p, int month, Attr a, int delta)
        {
            if (delta == 0) return;
            var log = p.DevLog;
            for (int i = log.Count - 1; i >= 0 && MonthOf(log[i]) == month; i--)
            {
                if (AttrOf(log[i]) != a) continue;
                int sum = Math.Max(-127, Math.Min(127, DeltaOf(log[i]) + delta));
                if (sum == 0) log.RemoveAt(i); else log[i] = Pack(month, a, sum);
                return;
            }
            log.Add(Pack(month, a, Math.Max(-127, Math.Min(127, delta))));
        }

        /// <summary>
        /// Oyuncunun niteliklerinin ay ay geçmişi (grafik için): first = ilk noktanın ayı; values[i][nitelik] = (first + i) ayının sonundaki iç değer (1–99; son nokta bugün).
        /// Bugünkü değerlerden geriye yürünür: her ay için o ayın kayıtlı kalıcı değişimleri ve hesaplanan dalgalanma farkı geri alınır. İlk nokta, ilk adımın (World.DevStartMonth) bir önceki ayı ya da
        /// kaydın tuttuğu en eski aydır (DevHistoryMonths). Hiç adım atılmadıysa tek nokta döner (bugün).
        /// </summary>
        public static (int first, int[][] values) History(World w, Player p)
        {
            int now = MonthIndex(w.Calendar.Today), start = w.DevStartMonth;
            var cur = p.Attributes.ToArray();
            if (start <= 0 || start > now) return (now, new[] { cur });
            int first = Math.Max(start - 1, now - Math.Max(1, GameConfig.Current.DevHistoryMonths));
            var list = new List<int[]> { cur };
            long seed = w.Settings.Seed; var wave = WaveAttrs(p); var log = p.DevLog;
            var isKey = new bool[Attributes.Count]; int keyCount = 0; foreach (var k in KeyAttrs(p)) { isKey[(int)k.a] = true; keyCount++; }
            for (int m = now; m > first; m--)
            {
                var prev = (int[])list[list.Count - 1].Clone();
                int mark = 0;
                foreach (int e in log) if (MonthOf(e) == m) { var code = AttrOf(e); if (code == GrowMark) { mark = DeltaOf(e); continue; } int k = IsCut(code) ? (int)code - CutBase : (int)code; if (prev[k] > 0) prev[k] -= DeltaOf(e); }
                foreach (var a in wave) { int k = (int)a; if (prev[k] > 0) prev[k] -= WaveDelta(seed, p.Id, a, m); }
                if (mark > 0) foreach (var a in wave) { int k = (int)a; if (prev[k] > 0 && !isKey[k]) prev[k] -= OtherGain(seed, p.Id, m, a, mark, keyCount); }
                for (int k = 0; k < prev.Length; k++) if (list[list.Count - 1][k] > 0) prev[k] = Math.Max(1, Math.Min(99, prev[k]));   // kayıt penceresinden eski değişim varsa taşmasın
                list.Add(prev);
            }
            list.Reverse();
            return (first, list.ToArray());
        }

        /// <summary>Oyuncu sayfasındaki ve mesajdaki eğilim oklarının baktığı süre (ay); DEVELOPMENT penceresi de bu süreyle açılır.</summary>
        public const int TrendMonths = 12;

        /// <summary>EĞİLİM (karar; oyuncu sayfasının okları, DEVELOPMENT kutusu ve penceresi hep bunu kullanır): niteliğin son months aydaki yönü — +1 yükseliyor, −1 düşüyor, 0 ok yok. Grafikle uyumludur: ok yalnız
        /// grafikteki çizgi o yöne gittiyse ve değişim kalıcıysa (gelişim, gerileme, bireysel antrenman) verilir; geçici dalgalanma tek başına ok vermez. Geçmiş months'tan kısaysa baştan bugüne.
        /// first / vals: History'nin sonucu.</summary>
        public static int[] Trend(World w, Player p, int first, int[][] vals, int months)
        {
            var res = TrendAmounts(w, p, first, vals, months);
            for (int k = 0; k < res.Length; k++) res[k] = Math.Sign(res[k]);
            return res;
        }

        /// <summary>Eğilim okunun "çok" kademesinin eşiği (iç puan, 1–99 ölçeği): sürede kalıcı değişim bu kadar ya da fazlaysa nitelik "çok yükseldi / çok düştü" sayılır — ekrandaki 1–20 ölçeğinde
        /// yarım puandan fazlası. Bir sezonda okların aşağı yukarı sekizde biri bu kademededir (çoğu değişim 1–2 iç puandır). Yalnız gösterim (okun rengi ve eğimi); gelişimin kendisine girmez.</summary>
        public const int TrendBig = 3;

        /// <summary>EĞİLİM KADEMESİ (karar; okun rengi ve eğimi): +2 çok yükseldi · +1 yükseldi · 0 ok yok · −1 düştü · −2 çok düştü. Yön <see cref="Trend(World, Player, int, int[][], int)"/> ile aynıdır;
        /// "çok" = sürede kalıcı değişim (dalgalanma hariç) en az <see cref="TrendBig"/> iç puan.</summary>
        public static int[] TrendLevels(World w, Player p, int first, int[][] vals, int months)
        {
            var res = TrendAmounts(w, p, first, vals, months);
            for (int k = 0; k < res.Length; k++) res[k] = res[k] == 0 ? 0 : Math.Sign(res[k]) * (Math.Abs(res[k]) >= TrendBig ? 2 : 1);
            return res;
        }
        public static int[] TrendLevels(World w, Player p, int months = TrendMonths) { var (first, vals) = History(w, p); return TrendLevels(w, p, first, vals, months); }

        /// <summary>Eğilimin büyüklüğü: niteliğin son months aydaki KALICI değişimi (iç puan; dalgalanma ve tavana kırpılan sapma hariç) — ok verilmeyen nitelikte 0 (çizgi o yöne gitmediyse ya da
        /// değişim yalnız geçici dalgalanmaysa). Trend (yön) ve TrendLevels (kademe) bundan türetilir.</summary>
        public static int[] TrendAmounts(World w, Player p, int first, int[][] vals, int months)
        {
            var res = new int[Attributes.Count]; int n = vals.Length; if (n < 2) return res;
            int i = n - 1 - Math.Max(1, Math.Min(months, n - 1)); var then = vals[i]; var now = vals[n - 1];
            var wave = new int[Attributes.Count];   // dalgalanmanın iki ay arasındaki payı
            foreach (var a in WaveAttrs(p)) wave[(int)a] = WaveOffset(w.Settings.Seed, p.Id, a, first + n - 1) - WaveOffset(w.Settings.Seed, p.Id, a, first + i);
            foreach (int e in p.DevLog) if (IsCut(AttrOf(e)) && MonthOf(e) > first + i) wave[(int)AttrOf(e) - CutBase] += DeltaOf(e);   // tavana çarpıp kırpılan sapma da kalıcı değildir
            for (int k = 0; k < res.Length; k++)
            {
                if (now[k] <= 0 || then[k] <= 0) continue;
                int line = now[k] - then[k], lasting = line - wave[k];
                res[k] = line > 0 && lasting > 0 || line < 0 && lasting < 0 ? lasting : 0;
            }
            return res;
        }

        public static int[] Trend(World w, Player p, int months = TrendMonths) { var (first, vals) = History(w, p); return Trend(w, p, first, vals, months); }

        // ---------- Aylık adım ----------

        /// <summary>
        /// Bir aylık adım — bütün oyuncular, id sırasıyla (sınıf özeti). Ay, takvimin bugünkü ayıdır (adım ayın 1'inde atılır). İlk adım World.DevStartMonth'u yazar.
        /// Oyuncunun değer ölçüsü (Player.ValueOvr) henüz yazılmadıysa adımdan önceki OVR'siyle yazılır (yaz değerlemesi bundan oranlar). Kayıtların DevHistoryMonths'tan eski olanları silinir.
        /// </summary>
        public static StepResult MonthlyStep(World w)
        {
            var c = GameConfig.Current; var res = new StepResult();
            long seed = w.Settings.Seed; int month = MonthIndex(w.Calendar.Today), year = w.SeasonYear;
            if (w.DevStartMonth <= 0) w.DevStartMonth = month;
            int keepFrom = month - Math.Max(1, c.DevHistoryMonths);   // bundan eski (≤) kayıtlar silinir
            var played = PlayedByClub(w); var loans = ActiveLoans(w);
            var exposure = new Exposure(w, loans);
            var ages = c.DevDeclineAge ?? Array.Empty<int>();
            var beforeWave = new int[Attributes.Count]; var cut = new int[Attributes.Count];
            foreach (var p in w.Players.Concat(w.AcademyPlayers))   // U18 listesinin sırası gelmemiş gençleri de gelişir (World.Academy; tasarım §8)
            {
                if (p.ValueOvr == 0) p.ValueOvr = p.Ovr;
                if (p.DevLog.Count > 0 && MonthOf(p.DevLog[0]) <= keepFrom) p.DevLog.RemoveAll(e => MonthOf(e) <= keepFrom);
                bool gk = p.IsGoalkeeper; int age = DevAge(p); int up = 0, down = 0;
                var at = p.Attributes;

                // 1) Gelişim: potansiyele doğru
                double share = Growth(w, p, played, loans, exposure);
                if (share > 0)
                {
                    double need = (p.Potential.Value - p.Ovr) * share / 12.0 / OvrSlope(RatingCalculator.RawScore(at, p.Position));   // ham puan
                    var keys = KeyAttrs(p);
                    // öteki nitelikler: bu ayın beklenen anahtar puan sayısı (ham puan ÷ ortalama ağırlık) işaret olarak kayda girer; kazançları ondan hesaplanır
                    var openNow = keys.Where(k => at[k.a] < 99).ToArray();
                    int mark = openNow.Length == 0 ? 0 : Math.Min(127, Draw(need / (openNow.Average(k => k.w) / 100.0) * MarkScale, MoraleModel.Salt(seed, p.Id, month, ItOther * 1000L + 999)));
                    if (mark > 0)
                    {
                        Log(p, month, GrowMark, mark);
                        foreach (var a in gk ? WaveGk : WaveOutfield)
                        {
                            int v = at[a]; if (v <= 0 || keys.Any(k => k.a == a)) continue;
                            int g = OtherGain(seed, p.Id, month, a, mark, keys.Length); if (g <= 0) continue;
                            int nv = v + g, cl = nv > 99 ? 99 : nv;
                            if (cl != nv) Log(p, month, a, cl - nv);   // tavana çarpan kısım kayda girer (geçmiş birebir kurulsun)
                            if (cl != v) { at[a] = cl; res.Other += cl - v; }
                        }
                    }
                    for (int i = 0; i < 200 && need > 0; i++)
                    {
                        var open = keys.Where(k => at[k.a] < 99).ToArray(); if (open.Length == 0) break;
                        var pick = open[(int)(MoraleModel.Unit(MoraleModel.Salt(seed, p.Id, month, ItGrow * 1000L + i * 2)) * open.Length) % open.Length];
                        double cost = pick.w / 100.0;
                        if (need < cost && MoraleModel.Unit(MoraleModel.Salt(seed, p.Id, month, ItGrow * 1000L + i * 2 + 1)) >= need / cost) break;   // kalan kesir: kurayla
                        if (AtPotential(p) || !TryGain(p, pick.a)) break;
                        Log(p, month, pick.a, 1); up++; need -= cost;
                    }
                }

                // 2) Gerileme: fizik ve teknik nitelikler (yaş basamağına göre)
                int band = -1; for (int i = 0; i < ages.Length; i++) if (age >= ages[i]) band = i;
                if (band >= 0)
                {
                    double phys = Band(c.DevDeclinePhysical, band, MoraleModel.Unit(MoraleModel.Salt(seed, p.Id, year, ItPhys))) / 12.0;
                    double tech = Band(c.DevDeclineTechnical, band, MoraleModel.Unit(MoraleModel.Salt(seed, p.Id, year, ItTech))) / 12.0;
                    foreach (var a in gk ? GkPhysical : Physical) down += Drop(p, month, a, Draw(phys, MoraleModel.Salt(seed, p.Id, month, ItPhys * 1000L + (int)a)));
                    foreach (var a in gk ? GkTechnical : Technical) down += Drop(p, month, a, Draw(tech, MoraleModel.Salt(seed, p.Id, month, ItTech * 1000L + (int)a)));
                }

                // 3) Zihinsel artış: gelişim yaşı DevMentalMinAge … DevMentalMaxAge
                if (age >= c.DevMentalMinAge && age <= c.DevMentalMaxAge)
                {
                    double ment = Range(c.DevMentalGain, MoraleModel.Unit(MoraleModel.Salt(seed, p.Id, year, ItMent))) / 12.0;
                    foreach (var a in gk ? GkMental : Mental)
                    {
                        int v = at[a]; if (v <= 0 || v >= 99) continue;
                        int d = Math.Min(99 - v, Draw(ment, MoraleModel.Salt(seed, p.Id, month, ItMent * 1000L + (int)a)));
                        // Olgunlaşma, fiziksel gerilemeyi telafi edebilir.
                        for (int j = 0; j < d && TryGain(p, a); j++) { Log(p, month, a, 1); up++; }
                    }
                }

                // 4) Dalgalanma: geçici sapmanın bu ayki farkı (kaydedilmez). Sınıra (1 / 99) çarpan kısım kalıcı değişim sayılır ve kayda girer — geçmiş bugünkü değerlerden birebir kurulur
                // Süren sapmanın daha önce tavana çarpıp kırpılan kısmı (cut, kayıttan) sapma değişince önce geri verilir: yoksa sapma bitince hiç kazanılmamış puan da düşer, nitelik kalıcı kaybederdi.
                Array.Clear(cut, 0, cut.Length); foreach (int e in p.DevLog) if (IsCut(AttrOf(e))) cut[(int)AttrOf(e) - CutBase] -= DeltaOf(e);
                int limit = p.Potential.HasValue ? Math.Max(p.Ovr, p.Potential.Value) : 99;
                var wave = gk ? WaveGk : WaveOutfield;
                foreach (var a in wave)
                {
                    int v = beforeWave[(int)a] = at[a]; if (v <= 0) continue;
                    int d = WaveDelta(seed, p.Id, a, month); if (d == 0) continue;
                    int back = Math.Max(0, cut[(int)a]); if (back > 0) Log(p, month, (Attr)(CutBase + (int)a), back);
                    int nv = v + d + back, cl = nv < 1 ? 1 : nv > 99 ? 99 : nv;
                    if (cl != nv) Log(p, month, a, cl - nv);
                    if (cl != v) { at[a] = cl; res.Waved++; }
                }

                // Önce tüm dalgalanmaları birlikte değerlendir. Yalnız bu ayın
                // pozitif sapmasından geri al. Önceden var olan puanlara dokunma.
                // Düzeltme, normal değişim günlüğünde saklanır ki geçmiş tersine kurulabilsin.
                if (limit < 99 && p.Ovr > limit)
                {
                    foreach (var k in RatingCalculator.WeightsOf(p.Position).OrderByDescending(x => x.w))
                    {
                        if (k.w <= 0 || !wave.Contains(k.a)) continue;
                        int high = at[k.a];
                        while (at[k.a] > beforeWave[(int)k.a] && p.Ovr > limit) at[k.a]--;
                        if (at[k.a] < high)
                        {
                            // kırpılanın bu ayki artı sapmaya düşen kısmı geçicidir (tavan payı: sapma değişince geri gelir); fazlası — eksi sapma sürerken dolan gelişim — kalıcıdır
                            int off = high - at[k.a], temp = Math.Min(off, Math.Max(0, WaveOffset(seed, p.Id, k.a, month)));
                            Log(p, month, (Attr)(CutBase + (int)k.a), -temp); Log(p, month, k.a, temp - off);
                            if (at[k.a] == beforeWave[(int)k.a]) res.Waved--;
                        }
                        if (p.Ovr <= limit) break;
                    }
                }

                res.Up += up; res.Down += down; if (up > 0) res.Grew++; if (down > 0) res.Declined++;
            }
            return res;
        }

        /// <summary>Niteliği en çok n iç puan düşürür (1'in altına inmez; oyuncuda olmayan nitelik — 0 — atlanır), kayda yazar; düşen puanı döndürür.</summary>
        private static int Drop(Player p, int month, Attr a, int n)
        {
            int v = p.Attributes[a]; if (n <= 0 || v <= 1) return 0;
            int d = Math.Min(n, v - 1); p.Attributes[a] = v - d; Log(p, month, a, -d); return d;
        }

        /// <summary>YAZ DEĞERLEMESİ (sınıf özeti): sezon geçişinde, yaşlar bir arttıktan sonra çağrılır. Değeri artan ve düşen oyuncu sayılarını döndürür.</summary>
        public static (int up, int down) Revalue(World w)
        {
            int up = 0, down = 0;
            foreach (var p in w.Players.Concat(w.AcademyPlayers))   // U18 listesinin gençleri de (girişte değerleri güncel olsun)
            {
                int now = p.Ovr, basis = p.ValueOvr > 0 ? p.ValueOvr : now;
                if (p.Value > 0)
                {
                    double f0 = MarketValue.FormulaAt(basis, p.Age - 1, p.Position), f1 = MarketValue.FormulaAt(now, p.Age, p.Position);
                    if (f0 > 0 && f1 > 0)
                    {
                        long v = MarketValue.Round((long)Math.Round(p.Value * (f1 / f0)));
                        if (v > p.Value) up++; else if (v < p.Value) down++;
                        p.Value = v;
                    }
                }
                p.ValueOvr = now;
            }
            return (up, down);
        }
    }
}
