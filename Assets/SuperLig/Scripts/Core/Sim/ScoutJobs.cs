using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim
{
    /// <summary>Scoutun o anki işi: genel tarama (varsayılan) · rakip analizi · oyuncu izleme (ScoutAssignment) · talimatlı arama (ScoutSearch).</summary>
    public enum ScoutJobKind { General, Opposition, Player, Search }

    /// <summary>
    /// SCOUT İŞLERİ (karar; tasarım §5.4 "Scout işleri"; GameConfig.ScoutSearch*). Saf hesap: kuralar dünya seed'i + kulüp + iş + haftadan; durumu GameSession.Scouting yazar.
    /// Her scout aynı anda tek iş yapar:
    ///   GENEL TARAMA — varsayılan, süresiz: iki haftalık scout raporunu (ScoutReport) yalnız bu işteki scoutlar getirir.
    ///   RAKİP ANALİZİ — süresiz (Club.OppositionScoutId): RAKİP RAPORUNU hazırlayan scout. Maç günü mesajı geldiğinde bu işte scout varsa mesaj raporu taşır (InboxMessage.OppositionReport;
    ///     Sim.OppositionReport), yoksa o maçın raporu yoktur. Scoutun kalitesi raporu değiştirmez, oyuncu bilgisi açmaz; bedeli scoutun genel taramadan düşmesidir.
    ///   OYUNCU İZLEME — oyuncu sayfasından verilen görev (ScoutAssignment: bir hafta ya da tam rapor); bitince scout genel taramaya döner.
    ///   TALİMATLI ARAMA — ölçütler + bölge + süre (ScoutSearch): her haftanın sonunda scout ölçütlere uyan, henüz tam bilinmeyen oyunculardan bulur (Week); süre bitince liste gelir.
    /// Oyun başında (draft kapanınca; eski kayıtta yüklenince) scoutlar genel taramadadır, en zayıfı rakip analizine geçer (EnsureDefaults; en az iki scout varsa) — iyiler oyuncu taramasında kalır.
    /// Kıtalar futbol federasyonlarıdır (FM gibi): Avustralya Asya'dadır, Guyana ve Surinam Kuzey ve Orta Amerika'da.
    /// </summary>
    public static class ScoutJobs
    {
        public const int ItSearch = 9301, ItFrac = 9302, ItPick = 9303, ItLevel = 9304, ItJudge = 9305;

        // ---------- kıtalar (federasyon) ----------
        public static readonly string[] Continents = { "Europe", "South America", "North & Central America", "Africa", "Asia", "Oceania" };
        private static readonly Dictionary<string, string> ContinentMap = BuildContinents();
        private static Dictionary<string, string> BuildContinents()
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            void Add(string continent, string list) { foreach (var n in list.Split('|')) d[n] = continent; }
            Add("Europe", "Albania|Andorra|Armenia|Austria|Azerbaijan|Belarus|Belgium|Bosnia and Herzegovina|Bulgaria|Croatia|Cyprus|Czech Republic|Denmark|England|Estonia|Faroe Islands|Finland|France|Georgia|Germany|Gibraltar|Greece|Hungary|Iceland|Israel|Italy|Kazakhstan|Kosovo|Latvia|Liechtenstein|Lithuania|Luxembourg|Malta|Moldova|Montenegro|Netherlands|North Macedonia|Northern Ireland|Norway|Poland|Portugal|Republic of Ireland|Romania|Russia|San Marino|Scotland|Serbia|Slovakia|Slovenia|Spain|Sweden|Switzerland|Turkey|Ukraine|Wales");
            Add("South America", "Argentina|Bolivia|Brazil|Chile|Colombia|Ecuador|Paraguay|Peru|Uruguay|Venezuela");
            Add("North & Central America", "Antigua and Barbuda|Aruba|Bahamas|Barbados|Bermuda|Bonaire|British Virgin Islands|Canada|Costa Rica|Cuba|Curaçao|Dominica|Dominican Republic|El Salvador|French Guiana|Grenada|Guadeloupe|Guatemala|Guyana|Haiti|Honduras|Jamaica|Martinique|Mexico|Montserrat|Nicaragua|Panama|Puerto Rico|Saint Martin|St. Kitts and Nevis|St. Lucia|St. Vincent and the Grenadines|Suriname|Trinidad and Tobago|Turks and Caicos Islands|United States");
            Add("Africa", "Algeria|Angola|Benin|Botswana|Burkina Faso|Burundi|Cameroon|Cape Verde Islands|Central African Republic|Chad|Comoros|Congo|Congo DR|Côte d'Ivoire|Djibouti|Egypt|Equatorial Guinea|Eritrea|Eswatini|Ethiopia|Gabon|Gambia|Ghana|Guinea|Guinea-Bissau|Kenya|Liberia|Libya|Madagascar|Malawi|Mali|Mauritania|Mauritius|Morocco|Mozambique|Namibia|Niger|Nigeria|Rwanda|Sao Tome and Principe|Senegal|Seychelles|Sierra Leone|Somalia|South Africa|South Sudan|Sudan|Tanzania|Togo|Tunisia|Uganda|Zambia|Zimbabwe");
            Add("Asia", "Afghanistan|Australia|Bahrain|Bangladesh|China PR|Hong Kong|India|Indonesia|Iran|Iraq|Japan|Jordan|Korea DPR|Korea Republic|Kuwait|Kyrgyzstan|Lebanon|Macau|Malaysia|Myanmar|Nepal|Oman|Pakistan|Palestine|Philippines|Qatar|Saudi Arabia|Singapore|Syria|Tajikistan|Thailand|Turkmenistan|United Arab Emirates|Uzbekistan|Vietnam|Yemen");
            Add("Oceania", "Cook Islands|Fiji|New Caledonia|New Zealand|Papua New Guinea|Solomon Islands|Tahiti|Tonga|Vanuatu");
            return d;
        }
        /// <summary>Ülkenin kıtası (federasyonu); bilinmiyorsa boş.</summary>
        public static string Continent(string country) => country != null && ContinentMap.TryGetValue(country, out var c) ? c : "";

        // ---------- scoutun işi ----------
        public static ScoutJobKind KindOf(Club club, int scoutId)
        {
            if (club == null || scoutId == 0) return ScoutJobKind.General;
            foreach (var a in club.ScoutAssignments) if (a.ScoutId == scoutId) return ScoutJobKind.Player;
            foreach (var s in club.ScoutSearches) if (s.ScoutId == scoutId) return ScoutJobKind.Search;
            return club.OppositionScoutId == scoutId ? ScoutJobKind.Opposition : ScoutJobKind.General;
        }
        public static bool IsGeneral(Club club, int scoutId) => KindOf(club, scoutId) == ScoutJobKind.General;
        public static ScoutSearch SearchOf(Club club, int scoutId) => club?.ScoutSearches.FirstOrDefault(s => s.ScoutId == scoutId);
        public static ScoutAssignment PlayerJobOf(Club club, int scoutId) => club?.ScoutAssignments.FirstOrDefault(a => a.ScoutId == scoutId);

        /// <summary>OYUN BAŞI ATAMASI (bir kez; Club.ScoutDefaultsDone): draft kapanmışsa scoutlar genel taramada kalır, en az iki scout varsa en zayıfı (kalite, sonra Judging Ability +
        /// Judging Potential, sonra id — küçük olan) rakip analizine geçer: rapor scoutun kalitesine bağlı değildir. Dönüş: atama yapıldı mı.</summary>
        public static bool EnsureDefaults(World w, Club c)
        {
            if (w == null || c == null || !c.IsHuman || c.ScoutDefaultsDone || w.Draft == null || !w.Draft.Resolved) return false;
            c.ScoutDefaultsDone = true;
            var sc = StaffEffects.Scouts(w, c).Where(s => IsGeneral(c, s.Id)).ToList();
            if (c.OppositionScoutId == 0 && sc.Count >= 2)
                c.OppositionScoutId = sc.OrderBy(s => s.Quality).ThenBy(s => s[StaffAttr.JudgingAbility] + s[StaffAttr.JudgingPotential]).ThenBy(s => s.Id).First().Id;
            return true;
        }
        /// <summary>Rakip raporunu hazırlayan scout: Club.OppositionScoutId kulübün scoutlarından biriyse o, değilse (iş boş ya da scout ayrılmış) null.</summary>
        public static Staff OppositionScout(World w, Club c) => c == null || c.OppositionScoutId == 0 ? null : StaffEffects.Scouts(w, c).FirstOrDefault(s => s.Id == c.OppositionScoutId);

        // ---------- ücret ----------
        /// <summary>Haftalık ücret (€): ülke ya da lig · kıta · bütün dünya (ScoutSearchWeekFee).</summary>
        public static long WeekFee(ScoutSearchRegion r)
        {
            var f = GameConfig.Current.ScoutSearchWeekFee; int i = r == ScoutSearchRegion.World ? 2 : r == ScoutSearchRegion.Continent ? 1 : 0;
            return f == null || f.Length == 0 ? 0 : f[Math.Min(i, f.Length - 1)];
        }
        /// <summary>Yarıda bırakılan aramada ücreti geri gelen hafta: henüz başlamamış haftalar (bugün başlayan hafta başlamış sayılır; başlandığı gün bırakılırsa hepsi).</summary>
        public static int UnstartedWeeks(ScoutSearch s, DateTime today)
        {
            int elapsed = (today.Date - s.Start.Date).Days; int started = elapsed <= 0 ? 0 : (elapsed + 6) / 7;
            return Math.Max(0, s.Weeks - Math.Max(started, s.WeeksDone));
        }
        /// <summary>Yarıda bırakılan oyuncu izleme görevinde geri gelen ücret: görevin tam haftalarından kalanların payı (€1K'ya aşağı yuvarlı).</summary>
        public static long PlayerJobRefund(ScoutAssignment a, DateTime today)
        {
            int total = Math.Max(1, (a.Due.Date - a.Start.Date).Days), left = Math.Max(0, (a.Due.Date - today.Date).Days);
            int wTotal = Math.Max(1, (total + 6) / 7), wLeft = Math.Min(wTotal, left / 7);
            return a.Fee * wLeft / wTotal / 1000 * 1000;
        }

        // ---------- scoutun gözü ----------
        /// <summary>Scoutun kalitesi 0–1: Judging Ability ve Judging Potential ortalaması / 20.</summary>
        public static double Q(Staff scout) => scout == null ? 0.5 : Math.Max(0, Math.Min(1, (scout[StaffAttr.JudgingAbility] + scout[StaffAttr.JudgingPotential]) / 40.0));

        /// <summary>Bölge bilgisi: ScoutSearchKnow [kendi ülkesi, kendi kıtası, başka yer, bütün dünya] — scoutun uyruğuna göre; Adaptability eksiğin ScoutSearchAdaptShare'ini kapatır.</summary>
        public static double Know(World w, Staff scout, ScoutSearch s)
        {
            var c = GameConfig.Current; var k = c.ScoutSearchKnow;
            double K(int i, double d) => k != null && k.Length > i ? k[i] : d;
            string nat = scout?.Nation ?? "", natC = Continent(nat); double f;
            switch (s.Region)
            {
                case ScoutSearchRegion.World: f = K(3, 0.8); break;
                case ScoutSearchRegion.Continent: f = natC.Length > 0 && natC == s.RegionKey ? K(0, 1) : K(2, 0.5); break;
                default:
                    string country = s.Region == ScoutSearchRegion.League ? LeagueCountry(w, s.RegionKey) : s.RegionKey;
                    f = nat.Length > 0 && nat == country ? K(0, 1) : natC.Length > 0 && natC == Continent(country) ? K(1, 0.75) : K(2, 0.5);
                    break;
            }
            double adapt = scout == null ? 0 : Math.Max(0, Math.Min(1, scout[StaffAttr.Adaptability] / 20.0));
            return f + (1 - f) * Math.Max(0, c.ScoutSearchAdaptShare) * adapt;
        }

        /// <summary>Haftada beklenen bulunan oyuncu: ScoutSearchPerWeek × (0,5 + q) × bölge bilgisi.</summary>
        public static double PerWeek(World w, Staff scout, ScoutSearch s) => Math.Max(0, GameConfig.Current.ScoutSearchPerWeek) * (0.5 + Q(scout)) * Know(w, scout, s);

        /// <summary>Scoutun gördüğü sayı (OVR ya da potansiyel): Judging kurası (KnowScoutExactPct; nitelik / 4) doğru çıkarsa gerçek sayı, yanlışsa 1–ScoutSearchJudgeDev sapar. Scout + oyuncu + ölçü
        /// başına sabit (her hafta aynı yanılgı).</summary>
        private static int Judged(World w, Staff scout, Player p, int value, StaffAttr attr)
        {
            if (scout == null) return value;
            long h = MoraleModel.Salt(w.Settings.Seed, scout.Id, p.Id, ItJudge + (int)attr);
            if (MoraleModel.Unit(h) * 100.0 < Knowledge.CorrectPct(scout[attr] / 4.0)) return value;
            int dev = 1 + (int)(MoraleModel.Unit(MoraleModel.Salt(h, 1)) * Math.Max(1, GameConfig.Current.ScoutSearchJudgeDev)); if (dev > Math.Max(1, GameConfig.Current.ScoutSearchJudgeDev)) dev = Math.Max(1, GameConfig.Current.ScoutSearchJudgeDev);
            return MoraleModel.Unit(MoraleModel.Salt(h, 2)) < 0.5 ? value - dev : value + dev;
        }

        /// <summary>Kulübün ölçü çizgileri: ilk 11 ortalaması ve yedek seviyesi (A takımında OVR sırasıyla 12.–22. oyuncuların ortalaması; kadro küçükse ortalama − 2) — yalnız eski kayıttaki
        /// aramanın seviyesini yıldıza çevirmek için (LegacyLevelStars).</summary>
        public static (double best, double depth) Refs(World w, Club club)
        {
            var so = w.PlayersOf(club).Select(p => p.Ovr).OrderByDescending(o => o).ToList();
            if (so.Count == 0) return (0, 0);
            double best = club.Best11(w); if (best <= 0) best = so.Take(11).Average();
            var d = so.Skip(11).Take(11).ToList(); double depth = d.Count >= 3 ? d.Average() : so.Average() - 2;
            return (best, depth);
        }
        /// <summary>ESKİ KAYIT (v147–150): aramanın kulübün kadrosuna göre seviyesi (0 hepsi · 1 yedek seviyesi · 2 ilk 11 · 3 yıldız) yüklemede alt yıldız sınırına çevrilir — seviyenin
        /// OVR sınırının yıldızı (yedek seviyesi; ilk 11 ortalaması − 1; ilk 11 ortalaması + 3 — o sürümün sabitleri), yarım yıldız biriminde; 0 → 0 (sınırsız).</summary>
        public static int LegacyLevelStars(World w, Club club, int level)
        {
            if (level <= 0 || level > 3) return 0;
            var refs = Refs(w, club); double t = level == 1 ? refs.depth : level == 2 ? refs.best - 1 : refs.best + 3;
            return Half(StarRating.FromOvr((int)Math.Ceiling(t)));
        }

        // ---------- yıldız aralığı ----------
        /// <summary>Aramanın yıldız seçenekleri, yarım yıldız biriminde: StarRating.Min (1★) … 5★; 0 = sınırsız.</summary>
        public static int StarHalfMin => Half(StarRating.Min);
        public const int StarHalfMax = 10;
        public static int Half(double stars) => (int)Math.Round(stars * 2);
        /// <summary>Yıldız aralıkta mı (min / max yarım yıldız; 0 = o uç sınırsız).</summary>
        public static bool InStars(double stars, int min, int max) => (min <= 0 || stars >= min / 2.0 - 1e-9) && (max <= 0 || stars <= max / 2.0 + 1e-9);
        /// <summary>Geçerli aralık: her uç 0 ya da StarHalfMin…StarHalfMax; iki uç da seçiliyse min ≤ max.</summary>
        public static bool ValidStars(int min, int max)
        {
            bool Ok(int v) => v == 0 || v >= StarHalfMin && v <= StarHalfMax;
            return Ok(min) && Ok(max) && (min == 0 || max == 0 || min <= max);
        }
        /// <summary>Aralığın yazısı: "2★–3★", "2★ and above", "up to 3★", tek değerde "3★"; sınırsızsa boş.</summary>
        public static string StarsText(int min, int max)
        {
            string S(int h) => (h / 2.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "★";
            if (min <= 0 && max <= 0) return "";
            if (min > 0 && max > 0) return min == max ? S(min) : $"{S(min)}–{S(max)}";
            return min > 0 ? $"{S(min)} and above" : $"up to {S(max)}";
        }

        /// <summary>Lig anahtarının ülkesi (o ligdeki bir kulübün ülkesi); bilinmiyorsa boş.</summary>
        public static string LeagueCountry(World w, string leagueKey)
            => string.IsNullOrEmpty(leagueKey) ? "" : w.Clubs.FirstOrDefault(c => c.LeagueKey == leagueKey)?.Country ?? "";

        /// <summary>Oyuncu aramanın bölgesinde mi: yeri kulübünün ülkesi / ligi, serbest oyuncuda uyruğu (lig bölgesinde serbest oyuncu yoktur).</summary>
        public static bool InRegion(World w, ScoutSearch s, Player p)
        {
            var pc = p.ClubId.HasValue ? w.GetClub(p.ClubId.Value) : null;
            string country = pc?.Country ?? p.Nation ?? "";
            switch (s.Region)
            {
                case ScoutSearchRegion.World: return true;
                case ScoutSearchRegion.Continent: return Continent(country) == s.RegionKey;
                case ScoutSearchRegion.Country: return country == s.RegionKey;
                default: return pc != null && pc.LeagueKey == s.RegionKey;
            }
        }

        /// <summary>
        /// Oyuncu aramaya uyuyor mu (scoutun gözüyle): futbolu bırakmamış ve bırakmayacak, kulübün kendi oyuncusu değil, transferi kesinleşmemiş, henüz TAM bilinmiyor, bu aramada bulunmamış;
        /// mevki (boşsa hepsi; ana ya da yan mevki, ST seçimi CF'yi de kapsar), yaş, sözleşme durumu, bölge, en çok bonservis (kulübün tahmini değeri — gerçek değer sızmaz); U21 kadrolarındaki oyuncu yalnız üst yaş sınırı 21 ve altıysa;
        /// YETENEK ve POTANSİYEL YILDIZI aralıkta (CaMin…CaMax, PaMin…PaMax) — scoutun gördüğü sayının yıldızıyla (Judged → StarRating; zayıf scout şaşabilir); hiçbir yıldız sınırı seçilmemişse
        /// ScoutReportMinStars'ın altındaki oyuncu gelmez.
        /// </summary>
        public static bool Matches(World w, Club club, ScoutSearch s, Staff scout, Player p, int seasonEndYear, HashSet<int> found)
        {
            if (p == null || p.Retired || p.Retiring || found.Contains(p.Id)) return false;
            if (p.ClubId.HasValue && p.ClubId.Value == club.Id) return false;
            if (p.Age < s.AgeMin || p.Age > s.AgeMax) return false;
            if (s.Positions.Count > 0 && !s.Positions.Contains(p.Position) && !p.AltPositions.Any(s.Positions.Contains)
                && !(s.Positions.Contains(Position.ST) && (p.Position == Position.CF || p.AltPositions.Contains(Position.CF)))) return false;   // ana ya da yan mevki (FILTER penceresiyle aynı); ST seçimi CF'yi de kapsar
            switch (s.Contract)
            {
                case ScoutSearchContract.Expiring: if (!p.ClubId.HasValue || p.ContractUntil <= 0 || p.ContractUntil > seasonEndYear) return false; break;
                case ScoutSearchContract.FreeAgent: if (p.ClubId.HasValue) return false; break;
                case ScoutSearchContract.Listed: if (!p.TransferListed) return false; break;
            }
            if (!InRegion(w, s, p)) return false;
            if (p.ClubId.HasValue)
            {
                var pc = w.GetClub(p.ClubId.Value);
                if (pc != null && pc.YouthPlayerIds.Contains(p.Id) && s.AgeMax > 21) return false;   // U21 kadroları yalnız genç aramasında
                if (w.Leaving(p) != null) return false;
            }
            bool caSet = s.CaMin > 0 || s.CaMax > 0, paSet = s.PaMin > 0 || s.PaMax > 0;
            if (!caSet && !paSet && p.BaseStars < GameConfig.Current.ScoutReportMinStars - 1e-9) return false;
            if (Knowledge.IsKnown(w, club, p)) return false;
            if (s.MaxFee > 0 && p.ClubId.HasValue && Knowledge.ValueEstimate(w, club, p) > s.MaxFee) return false;
            if (caSet && !InStars(StarRating.FromOvr(Judged(w, scout, p, p.Ovr, StaffAttr.JudgingAbility)), s.CaMin, s.CaMax)) return false;
            if (paSet && !InStars(StarRating.FromOvr(Judged(w, scout, p, Math.Max(p.Ovr, p.Potential ?? p.Ovr), StaffAttr.JudgingPotential)), s.PaMin, s.PaMax)) return false;
            return true;
        }

        /// <summary>BİR HAFTALIK ARAMA: aramaya uyan havuzdan (oyuncu id sırası) beklenen sayı kadar (PerWeek; kesirli kısım kura) oyuncu — eşit olasılıkla, havuzla sınırlı. Her biri %ScoutSearchFullPct
        /// [q = 0, q = 1] olasılıkla TAM (3), değilse GOOD (2); kulübün zaten good bildiği oyuncu tam gelir. Dönüş: (oyuncu, düzey) — çağıran Found'a ekler. pool: havuz büyüklüğü (günlük).</summary>
        public static List<(int playerId, int level)> Week(World w, Club club, ScoutSearch s, Staff scout, int week, out int pool)
        {
            var res = new List<(int, int)>(); var c = GameConfig.Current;
            int endYear = w.SeasonStartDate.AddYears(1).Year;
            var found = new HashSet<int>(s.Found.Select(f => f.playerId));
            var cand = w.Players.Where(p => Matches(w, club, s, scout, p, endYear, found)).ToList();
            pool = cand.Count; if (cand.Count == 0) return res;
            long salt = MoraleModel.Salt(w.Settings.Seed, club.Id, s.Id * 100L + week, ItSearch);
            double lam = PerWeek(w, scout, s); int n = (int)Math.Floor(lam);
            if (MoraleModel.Unit(MoraleModel.Salt(salt, ItFrac)) < lam - n) n++;
            n = Math.Min(n, cand.Count);
            double q = Q(scout); var fp = c.ScoutSearchFullPct; double lo = fp != null && fp.Length > 0 ? fp[0] : 50, hi = fp != null && fp.Length > 1 ? fp[1] : lo;
            double full = (lo + (hi - lo) * q) / 100.0;
            for (int i = 0; i < n; i++)
            {
                int j = i + (int)(MoraleModel.Unit(MoraleModel.Salt(salt, ItPick, i)) * (cand.Count - i)); if (j >= cand.Count) j = cand.Count - 1;
                var t = cand[i]; cand[i] = cand[j]; cand[j] = t;   // kısmi karıştırma: ilk n seçilir
                var p = cand[i];
                int level = MoraleModel.Unit(MoraleModel.Salt(salt, ItLevel, p.Id)) < full || Knowledge.LevelIndex(w, club, p) >= 2 ? 3 : 2;
                res.Add((p.Id, level));
            }
            return res;
        }

        // ---------- yazı ----------
        private static string PosPlural(Position p) => p switch
        {
            Position.GK => "goalkeepers", Position.CB => "centre-backs", Position.RB => "right-backs", Position.LB => "left-backs", Position.CDM => "defensive midfielders",
            Position.CM => "central midfielders", Position.RM => "right midfielders", Position.LM => "left midfielders", Position.CAM => "attacking midfielders",
            Position.RW => "right wingers", Position.LW => "left wingers", _ => "strikers"
        };
        public static string ContractText(ScoutSearchContract c) => c switch { ScoutSearchContract.Expiring => "contracts ending this season", ScoutSearchContract.FreeAgent => "free agents", ScoutSearchContract.Listed => "transfer-listed", _ => "" };
        /// <summary>Bölgenin adı: "worldwide", kıta, ülke ya da lig ("La Liga (Spain)").</summary>
        public static string RegionText(World w, ScoutSearch s)
        {
            switch (s.Region)
            {
                case ScoutSearchRegion.World: return "worldwide";
                case ScoutSearchRegion.League:
                    var c = w.Clubs.FirstOrDefault(x => x.LeagueKey == s.RegionKey);
                    return c == null ? s.RegionKey : $"{(string.IsNullOrEmpty(c.LeagueName) ? s.RegionKey : c.LeagueName)} ({c.Country})";
                default: return s.RegionKey;
            }
        }
        /// <summary>Aramanın kısa tarifi: "Strikers, right wingers · aged 18–24 · ability 2★–3★ · potential 4★ and above · up to €10M · free agents · Spain".</summary>
        public static string Describe(World w, ScoutSearch s)
        {
            var parts = new List<string>();
            string pos = s.Positions.Count == 0 ? "All positions" : string.Join(", ", s.Positions.Distinct().Select(PosPlural));
            parts.Add(char.ToUpperInvariant(pos[0]) + pos.Substring(1));
            parts.Add($"aged {s.AgeMin}–{s.AgeMax}");
            string ca = StarsText(s.CaMin, s.CaMax), pa = StarsText(s.PaMin, s.PaMax);
            if (ca.Length > 0) parts.Add($"ability {ca}");
            if (pa.Length > 0) parts.Add($"potential {pa}");
            if (s.MaxFee > 0) parts.Add($"up to {Money.Format(s.MaxFee)}");
            if (s.Contract != ScoutSearchContract.Any) parts.Add(ContractText(s.Contract));
            parts.Add(RegionText(w, s));
            return string.Join(" · ", parts);
        }
    }
}
