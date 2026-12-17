using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// GERÇEK PERSONELİN KULÜPLERE BAĞLANMASI VE İKAME (Tasarım "Teknik ekip ve scout kadrosu"; karar). Oyunun personeli FM27'nin gerçek personelidir (FM27_Personel.dat; World.Staff).
    /// • BAĞLAMA (<see cref="Attach"/>; dünya kurulurken, StaffCsvLoader.LoadInto): kişi verideki kulübüne bağlanır — kulüp dünyadaysa (lig anahtarı + ad; lig anahtarı dünya kurulurken
    ///   değişen kulüpte ülke + ad). Yapay zekâ kulübü insan kulübüyle AYNI SINIRLA çalışır: gerçek ekibinin en iyi StaffCoachMax koçu (dört tür karışık) ve StaffScoutMax scoutu kulüpte kalır
    ///   (<see cref="Keep"/>), fazlası havuza geçer. Kulübü dünyada olmayan herkes havuzdadır (ClubId null). İnsan kulüpleri personelsiz başlar (draft'ın son adımında seçerler — Sim.StaffDraft).
    /// • İKAME (<see cref="Replace"/>; StaffDraft.Submit): insan menajerin aldığı kişi kulübünden çıkar; yerine havuzdan AYNI ROLDE, KALİTESİ EN YAKIN kişi gelir (oyunculardaki ikame kuralı) —
    ///   yapay zekâ kulübü draft'ta zayıflamaz. Havuz: kulübü olmayan ve hiçbir menajerin listesinde bulunmayan kişiler.
    /// • SEZON İÇİ (GameSession.StaffMarket): havuz oyun boyunca durur; insan menajer draft kapandıktan sonra her an personel alır (aynı ikame kuralıyla) ve kovar — kovulan kişi havuza döner,
    ///   kalan sözleşmesinin maaşı kasadan ödenir (<see cref="PayOff"/>).
    /// Etkiler Sim.StaffEffects'tedir ve her kulüpte aynı formülle işler; personeli olmayan kulüpte çarpanlar ×1,00.
    /// </summary>
    public static class StaffPool
    {
        public sealed class Report
        {
            /// <summary>Dosyadaki kişi; kulübe bağlanan; personeli olan kulüp; sınırın üstünde kaldığı için havuza geçen; kulübü dünyada olmayan (havuz).</summary>
            public int People, Attached, Clubs, Surplus, NoClub;
            public override string ToString() => $"{People} kişi: {Attached} kişi {Clubs} kulübe bağlandı, {Surplus} kişi sınırın üstünde kaldığı için havuzda, {NoClub} kişinin kulübü dünyada değil (havuz)";
        }

        /// <summary>PERSONEL MAAŞI KALİTEDEN (karar; GameConfig.StaffWageFromQuality — dünya kurulurken, StaffCsvLoader.LoadInto, bağlamadan önce): rol başına eğri verideki maaşa oturtulur —
        /// yarım yıldız dilimlerinde (en az StaffWageFitMin kişi) maaşın logaritmasının ortancası, dilimin kalite ortancasına karşı, kişi sayısıyla ağırlıklı en küçük kareler: ln maaş = a + b × kalite
        /// (b en az 0) —, eğrinin seviyesi rolün TOPLAM maaşını korur (verideki maaşların toplamı = eğrinin aynı kişilerdeki toplamı; eğri ortancalardan geçtiği için tek başına toplamın
        /// yarısı kadar kalırdı); kişinin maaşı = e^(a + b × kalite) × (1 ± StaffWageSpreadPct %; dünya seed'i + kişiden kura) × StaffWageUplift (0,5★ → 5★ doğrusal), adıma yukarı yuvarlı
        /// (Staff.RoundWage) — toplam para verideki kadar + %20–40. YILDIZ PRİMİ: StaffWagePremiumFrom (4★) ve üstünde ek çarpan, yarım yıldız başına StaffWagePremium (4★ ×1,2 · 4,5★ ×1,5 · 5★ ×2).
        /// Eğri kurulamayan rolde (iki dilimden az) maaş verideki gibi kalır. Deterministik. Kayıttaki dünyaya uygulanmaz (yalnız yeni dünya).</summary>
        public static void ModelWages(World world)
        {
            var c = GameConfig.Current; if (world == null || !c.StaffWageFromQuality) return;
            int seed = world.Settings?.Seed ?? 0;
            double Median(IEnumerable<double> v) { var a = v.OrderBy(x => x).ToList(); int n = a.Count; return n == 0 ? 0 : n % 2 == 1 ? a[n / 2] : (a[n / 2 - 1] + a[n / 2]) / 2; }
            double up0 = c.StaffWageUplift != null && c.StaffWageUplift.Length > 0 ? c.StaffWageUplift[0] : 1, up1 = c.StaffWageUplift != null && c.StaffWageUplift.Length > 1 ? c.StaffWageUplift[1] : up0;
            foreach (var grp in world.Staff.GroupBy(s => s.Role).OrderBy(g => g.Key))
            {
                var pts = grp.Where(s => s.Wage > 0).GroupBy(s => s.Stars).Where(g => g.Count() >= c.StaffWageFitMin)
                    .Select(g => (q: Median(g.Select(s => (double)s.Quality)), lw: Median(g.Select(s => DMath.Log(s.Wage))), n: (double)g.Count())).ToList();
                if (pts.Count < 2) continue;
                double sw = pts.Sum(p => p.n), mq = pts.Sum(p => p.n * p.q) / sw, ml = pts.Sum(p => p.n * p.lw) / sw;
                double sxx = pts.Sum(p => p.n * (p.q - mq) * (p.q - mq)), sxy = pts.Sum(p => p.n * (p.q - mq) * (p.lw - ml));
                double b = sxx > 0 ? Math.Max(0, sxy / sxx) : 0, a = ml - b * mq;
                var paid = grp.Where(s => s.Wage > 0).ToList();
                double sumOld = paid.Sum(s => (double)s.Wage), sumFit = paid.Sum(s => DMath.Exp(a + b * s.Quality));
                if (sumOld > 0 && sumFit > 0) a += DMath.Log(sumOld / sumFit);   // seviye: rolün toplam maaşı korunur
                foreach (var s in grp)
                {
                    double u = MoraleModel.Unit(MoraleModel.Salt(seed, s.Id, 0, ItWage));
                    double spread = 1 + c.StaffWageSpreadPct / 100.0 * (2 * u - 1);
                    double t = Math.Max(0, Math.Min(1, (s.Stars - 0.5) / 4.5));
                    s.Wage = Staff.RoundWage((long)Math.Round(DMath.Exp(a + b * s.Quality) * spread * (up0 + (up1 - up0) * t) * StarPremium(s.Stars)));
                }
            }
        }
        private const int ItWage = 9301;   // maaş oynamasının kura kalemi

        /// <summary>Yıldız primi: StaffWagePremiumFrom'un altında 1; üstünde yarım yıldız başına StaffWagePremium'un sıradaki değeri (dizi bitince son değer).</summary>
        public static double StarPremium(double stars)
        {
            var c = GameConfig.Current; var p = c.StaffWagePremium;
            if (p == null || p.Length == 0 || stars < c.StaffWagePremiumFrom) return 1;
            int i = (int)Math.Round((stars - c.StaffWagePremiumFrom) * 2);
            return Math.Max(0, p[Math.Max(0, Math.Min(p.Length - 1, i))]);
        }

        /// <summary>Herkesi verideki kulübüne bağlar (bkz. sınıf özeti). Önceki bağlar silinir. Kulüpler ve kişiler numara sırasıyla işlenir: sonuç deterministiktir.</summary>
        public static Report Attach(World world)
        {
            var rep = new Report { People = world.Staff.Count };
            var byKey = new Dictionary<string, Club>(StringComparer.Ordinal);
            var byName = new Dictionary<string, List<Club>>(StringComparer.Ordinal);
            foreach (var c in world.Clubs)
            {
                c.StaffIds.Clear();
                if (c.IsHuman || c.PoolOnly) continue;   // havuz kulübünün (Club.PoolOnly) personeli havuzdadır: personel havuzu oyuncu havuzundan etkilenmez
                byKey[(c.LeagueKey ?? "") + "|" + c.Name] = c;
                string nk = (c.Country ?? "") + "|" + c.Name;
                if (!byName.TryGetValue(nk, out var same)) byName[nk] = same = new List<Club>();
                same.Add(c);
            }
            var groups = new Dictionary<int, List<Staff>>();
            foreach (var s in world.Staff)
            {
                s.ClubId = null;
                Club c = null;
                if (!string.IsNullOrEmpty(s.ClubName) && !string.IsNullOrEmpty(s.SourceLeagueKey) && !byKey.TryGetValue(s.SourceLeagueKey + "|" + s.ClubName, out c))
                    c = byName.TryGetValue(s.SourceCountry + "|" + s.ClubName, out var same) && same.Count == 1 ? same[0] : null;   // lig anahtarı dünya kurulurken değişen kulüp (Championship'e yerleşen)
                if (c == null) { rep.NoClub++; continue; }
                if (!groups.TryGetValue(c.Id, out var list)) groups[c.Id] = list = new List<Staff>();
                list.Add(s);
            }
            foreach (var c in world.Clubs.OrderBy(x => x.Id))
            {
                if (!groups.TryGetValue(c.Id, out var list)) continue;
                var keep = Keep(list);
                foreach (var s in keep.OrderBy(x => x.Id)) { s.ClubId = c.Id; c.StaffIds.Add(s.Id); }
                rep.Attached += keep.Count; rep.Surplus += list.Count - keep.Count; rep.Clubs++;
            }
            return rep;
        }

        private static IEnumerable<Staff> Best(IEnumerable<Staff> xs) => xs.OrderByDescending(x => x.Quality).ThenBy(x => x.Id);

        /// <summary>Kulübün sayılan ekibi — insan kulübüyle aynı sınır. Koçlarda önce tam etki için gereken en iyiler (StaffEffects.NeedCoaches genel koç, NeedGk kaleci koçu, NeedFitness kondisyon
        /// koçu, NeedPhysios fizyo), sonra kaliteye göre StaffCoachMax'a kadar (dört tür karışık); scoutlarda en iyi StaffScoutMax. Eşitlikte küçük numara.</summary>
        public static List<Staff> Keep(List<Staff> all)
        {
            var c = GameConfig.Current; var keep = new List<Staff>();
            var coaches = all.Where(x => x.IsCoach).ToList();
            foreach (var (role, need) in new[] { (StaffRole.Coach, StaffEffects.NeedCoaches), (StaffRole.GkCoach, StaffEffects.NeedGk), (StaffRole.FitnessCoach, StaffEffects.NeedFitness), (StaffRole.Physio, StaffEffects.NeedPhysios) })
                keep.AddRange(Best(coaches.Where(x => x.Role == role)).Take(need));
            int max = Math.Max(0, c.StaffCoachMax);
            if (keep.Count > max) keep = Best(keep).Take(max).ToList();
            var taken = new HashSet<int>(keep.Select(x => x.Id));
            keep.AddRange(Best(coaches.Where(x => !taken.Contains(x.Id))).Take(max - keep.Count));
            keep.AddRange(Best(all.Where(x => !x.IsCoach)).Take(Math.Max(0, c.StaffScoutMax)));
            return keep;
        }

        /// <summary>Kişi draft'ta alınabilir mi: havuzdaysa ya da bir yapay zekâ kulübündeyse (insan kulübünün personeli alınamaz).</summary>
        public static bool Draftable(World world, Staff x)
        {
            if (x == null) return false;
            if (x.ClubId == null) return true;
            var c = world.GetClub(x.ClubId.Value);
            return c == null || !c.IsHuman;
        }

        /// <summary>Sözleşmesi bu sezon biten insan kulübü personeli mi (ContractUntil ≤ sezonun bittiği yıl): yenilenebilir; yenilenmezse 30 Haziran'da havuza döner.</summary>
        public static bool Expiring(World world, Staff x)
        {
            if (world == null || x == null || x.ClubId == null || x.ContractUntil <= 0 || x.ContractUntil > world.SeasonYear + 1) return false;
            var c = world.GetClub(x.ClubId.Value); return c != null && c.IsHuman;
        }

        /// <summary>Yenilemede istenen yıllık maaş (€): maaş × (1 + StaffRenewRaisePct %; kişi + biten sözleşme başına kura — aynı kişi aynı sözleşmede hep aynı zammı ister), adıma yuvarlı.</summary>
        public static long RenewWage(World world, Staff x)
        {
            double pct = MoraleModel.PickD(GameConfig.Current.StaffRenewRaisePct, MoraleModel.Salt(world.Settings.Seed, x.Id, x.ContractUntil, 9201), 10);
            return Staff.RoundWage((long)Math.Round(x.Wage * (1 + Math.Max(0, pct) / 100.0)));
        }

        /// <summary>Yenilenen sözleşmenin bitiş yılı (Haziran): bu sezonun bitişinden StaffContractYears sezon sonrası.</summary>
        public static int RenewUntil(World world) => world.SeasonYear + 1 + Math.Max(1, GameConfig.Current.StaffContractYears);

        /// <summary>KOVMA BEDELİ (karar): kalan sözleşmenin maaşı — bugünden sözleşmenin bittiği Haziran'a kadar ödenecek aylık maaşların toplamı (yıllık maaş / 12 × kalan ay; içinde bulunulan
        /// ay dâhil, çünkü maaş ay sonunda ödenir), maaşlardaki adıma YUKARI yuvarlanır (Staff.RoundWage: €1M'nin altında €1K, üstünde €0,1M — karar: küsuratsız). Sözleşmesi yoksa ya da dolmuşsa 0.</summary>
        public static long PayOff(World world, Staff x)
        {
            if (world == null || x == null || x.ContractUntil <= 0 || x.Wage <= 0) return 0;
            var today = world.Calendar.Today;
            int months = (x.ContractUntil - today.Year) * 12 + (6 - today.Month) + 1;
            return months <= 0 ? 0 : Staff.RoundWage(x.Wage * months / 12);
        }

        /// <summary>İKAME: <paramref name="club"/> kulübünden alınan <paramref name="gone"/> yerine havuzdan aynı rolde, kalitesi en yakın kişi kulübe bağlanır (eşitlikte küçük numara).
        /// <paramref name="listed"/>: menajerlerin listelerindeki kişiler — ikame olamazlar. Havuzda o rolde kimse yoksa null (kulüp eksik kalır).</summary>
        public static Staff Replace(World world, Club club, Staff gone, HashSet<int> listed)
        {
            Staff best = null; int bestGap = int.MaxValue;
            foreach (var x in world.Staff)   // numara sırasıyla: eşitlikte ilk (küçük numara) kalır
            {
                if (x.ClubId != null || x.Role != gone.Role || x.Id == gone.Id || (listed != null && listed.Contains(x.Id))) continue;
                int gap = Math.Abs(x.Quality - gone.Quality);
                if (gap < bestGap) { best = x; bestGap = gap; if (gap == 0) break; }
            }
            if (best == null) return null;
            best.ClubId = club.Id;
            if (!club.StaffIds.Contains(best.Id)) club.StaffIds.Add(best.Id);
            return best;
        }
    }
}
