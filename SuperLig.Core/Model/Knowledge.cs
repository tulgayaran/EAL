using System;
using System.Collections.Generic;
using System.Linq;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Oyuncu bilgisi (FM'deki scouting bilgisi gibi). BEŞ BİLGİ SEVİYESİ (karar): FULL · GOOD · FAIR · POOR · NONE. Scout listesindeki her oyuncunun HERKESE AYNI görünen bir tanınırlık derecesi vardır:
    ///   - oyuncuların %KnowPublicPct'i TAM (derece 1: her şey kesin; isteğe bağlı bant A yıldızları da, KnowPublicBandA);
    ///   - kalanlar full ile partial ARASINDA: paylar %KnowGoodPct good / %KnowFairPct fair / kalan poor (paylar oyunun ayarıdır — WorldSettings.KnowShares, kayda girer); belirsizlik çarpanı
    ///     f ∈ [KnowMinFactor, 1] bandın içinde doğrusal, oyuncu + seed ile deterministik (f küçük → dar aralık). Aynı oyuncu herkese aynı görünür.
    ///   - NONE = scoutlanmamış: menajerin hiçbir bilgisi olmayan oyuncu (scout listesinde değil, raporu ve görev ilerlemesi yok — <see cref="Unscouted"/>). En alt bantta (poor'un bandı) görünür;
    ///     etiketi ayrıdır.
    /// CA aralığı GÖSTERİLEN NİTELİK ARALIKLARINDAN türer (karar — CaRange): alt uç her anahtar nitelik aralığının alt ucundayken, üst uç üst ucundayken çıkan yıldız; nitelikler netleştikçe daralır,
    /// hepsi kesinken tek değerdir; bilgi kademesinin tavanından geniş olamaz (KnowCaMaxWidth: good ½★ · fair 1★ · poor ve none 1,5★ — tavana takılınca o aralığın içinden bir dilim görünür: CaCap,
    /// CapRange, CaCapped). Gerçek değerin aralıktaki yeri OYUNCUNUN EĞİLİMİNDEN gelir (Lean / Below: oyuncu başına gizli oran + nitelik saçılması KnowAttrScatter) — gerçek CA aralığın her yerinde
    /// olabilir, daralan aralık öncekinin içinde kalır. PA payı = f × azami pay. Nitelikler 4 genişlik sınıfında (1 = KESİN, 2 = dar %30, 3 = orta %65, 4 = azami): oyuncunun temel sınıfı
    /// good → 2, fair → 3, poor → 4; her nitelik ondan −2…+2 sapar (%10/15/50/15/10; sınır dışı pay sınır sınıfa eklenir) — good oyuncuda niteliklerin %25'i kesin. NONE (scoutlanmamış)
    /// POOR'dan bir tık belirsizdir: niteliklerinin dörtte biri 5 ve 6 basamak geniştir (sınıf 5 ve 6 — KnowAttrSpreadNone, KnowAttrClassFrac) ve 0–8 niteliği "-" görünür (hiç fikir yok —
    /// AttrHidden, BlankCut; CA hesabına gizlice POOR aralığıyla girer). Azami genişlik: DRAFT boyunca herkese aynı (sabit seviye KnowDraftLevel = 3: PA +½★,
    /// nitelik 4 basamak); oyun başlayınca kulübün <see cref="Club.ScoutLevel"/> seviyesine göre (1–5): PA +1★ → 0, nitelik 5 → 3 (CA aralığı niteliklerle birlikte daralır).
    /// SCOUT GÖRÜŞÜ (karar): kulübün kendi scoutlarının rapor verdiği oyuncuda (görev, iki haftalık rapor, ön scoutlama) değerler gerçeğin değil, oyuncuya SON rapor veren scoutun inandığı sayının
    /// çevresinde görünür (Viewed, BeliefDev, BelievedRange; Club.ScoutViews): her nitelikte ayrı kura — scoutun Judging niteliğine göre doğru sayıya ya da gerçeğin 1 altına / üstüne gider;
    /// aralık o sayıya doğru daralır, tam raporda tek değer odur. Yalnız kamu bilgisiyle görünen oyuncuda (scout listesindeki derece, NONE) aralık gerçek değeri içerir.
    /// Kulüp bilgisi: kendi kadrosu + Club.KnownPlayerIds (imzalananlar, tam scout raporları) tam. Aralık içindeki gerçek konum
    /// oyuncu + seed ile deterministik (herkese aynı; yeniden bakınca değişmez). Tam tanımadan almak menajerin riskidir; imza açar.
    /// SEZON (karar, 2026-09-20): draft kapanınca kulübün scout listesi (Club.ScoutedPlayerIds = draft'ta sunulan liste) sabitlenir; listedekiler draft'taki
    /// derecesiyle görünür (genişlikler kulübün scout seviyesine göre daralır) — liste de bir scout raporudur ve eskir (Decay; Sim.ScoutAge: derece 7–9 ayda bir kademe iner, herkese tam
    /// görünen ünlü yıldızlar hariç — Famous), listede OLMAYAN herkes — bant A dahil, kulüp sayfası ya da
    /// arama fark etmez — NONE ve **scout bütçesinden bağımsız** sabit (draft) genişlikte (KnowDraftLevel; kamu payı sezon içinde geçmez).
    /// Scout'lar zamanla listeyi genişletir (scout raporu sistemi sonra) — bütçe farkı orada (hız/sayı), aralıkta değil.
    /// </summary>
    public static class Knowledge
    {
        /// <summary>INFO eşikleri: çarpan &lt; GoodMax → good, &lt; FairMax → fair, üstü poor (scoutlanmamış oyuncuda none).</summary>
        public const double GoodMax = 0.45, FairMax = 0.75;

        /// <summary>Oyuncunun kamu belirsizlik çarpanı: 0 = herkese tam; yoksa paylara göre (full / good / fair / kalan poor — <see cref="Shares"/>: oyunun kayıtlı payları, yoksa KnowPublicPct / KnowGoodPct / KnowFairPct)
        /// bandın içinde doğrusal: good [KnowMinFactor, GoodMax), fair [GoodMax, FairMax), poor [FairMax, 1]. Oyuncu + seed ile deterministik, herkese aynı.</summary>
        public static double PublicFactor(World world, Player p)
        {
            if (p == null) return 0;
            var c = GameConfig.Current;
            int seed = world?.Settings?.Seed ?? 0;
            double u = (Hash(p.Id, seed, 7) % 10000) / 10000.0;           // [0,1)
            double min = Math.Max(0.05, Math.Min(GoodMax, c.KnowMinFactor));
            if (c.KnowPublicBandA && p.Ovr >= c.DraftBandA && world != null)
            {
                // BANT A (karar 2026-09-22): en ünlü KnowBandAFull (30, OVR sırasıyla) herkese tam; kalan yıldızlar deterministik karışık sırayla
                // KnowBandAGood good / KnowBandAFair fair / gerisi none (~65 yıldızda 30 / 15 / 10 / 10). Eskiden bandın tamamı (65–71 oyuncu) tamdı — çok fazlaydı.
                var (rank, slot) = BandAPlace(world, p);
                if (rank < c.KnowBandAFull) return 0;
                if (slot < c.KnowBandAGood) return min + (GoodMax - min) * u;
                if (slot < c.KnowBandAGood + c.KnowBandAFair) return GoodMax + (FairMax - GoodMax) * u;
                return Math.Min(1, FairMax + (1 - FairMax) * u);
            }
            var (sFull, sGood, sFair) = Shares(world);
            double full = Pct(sFull), good = Pct(sGood), fair = Pct(sFair);
            if (u < full) return 0;
            if (u < full + good) return min + (GoodMax - min) * (u - full) / Math.Max(1e-9, good);
            if (u < full + good + fair) return GoodMax + (FairMax - GoodMax) * (u - full - good) / Math.Max(1e-9, fair);
            double none = Math.Max(1e-9, 1 - full - good - fair);
            return Math.Min(1, FairMax + (1 - FairMax) * (u - full - good - fair) / none);
        }
        private static double Pct(double v) => Math.Max(0, Math.Min(100, v)) / 100.0;

        /// <summary>Scout listesindeki bilgi payları (%; full, good, fair — kalan poor): oyunun kayıtlı payları (WorldSettings.KnowShares — yeni oyun kurulurken GameConfig'ten yazılır, kayda girer;
        /// eski kayıt kendi paylarıyla sürer), yoksa GameConfig.KnowPublicPct / KnowGoodPct / KnowFairPct.</summary>
        public static (double full, double good, double fair) Shares(World world)
        {
            var ks = world?.Settings?.KnowShares; var c = GameConfig.Current;
            return ks != null && ks.Length >= 3 ? (ks[0], ks[1], ks[2]) : (c.KnowPublicPct, c.KnowGoodPct, c.KnowFairPct);
        }

        // Bant A sıralaması (önbellek): rank = OVR ↓, değer ↓, id sırası; slot = tam olmayanların seed'e göre karışık sırası (kotalar için).
        // Sıra dünyanın bütün oyuncularının OVR'ına bakar (66 bin oyuncuda bir tarama pahalıdır): yalnız girdileri değişince yeniden kurulur — dünyanın oyuncu listesi (üye girip çıkınca
        // World.Players yeni liste nesnesidir), oyuncu sürümü (Attributes.Version: nitelik, ana mevki, kişisel düzeltme ya da değer yazılınca artar), ayar nesnesi, eşik ve tam sayısı, seed.
        // Girdiler aynıyken sonuç doğrudan hesapla aynıdır; önbellek tek nesnedir ve tek atamayla değişir (arayüz ile gün sonu iş parçacığı aynı anda sorabilir).
        private sealed class BandACache
        {
            public object Players; public GameConfig Config; public int Seed, Threshold, Full, Version;
            public Dictionary<int, (int rank, int slot)> Map;
        }
        private static BandACache _bandACache;
        private static (int rank, int slot) BandAPlace(World world, Player p)
        {
            var c = GameConfig.Current; int seed = world.Settings?.Seed ?? 0;
            var players = world.Players;
            int version = Attributes.Version;   // taramadan önce okunur: tarama sürerken yazılan nitelik sürümü ilerletir, sıradaki soru yeniden kurar
            var k = _bandACache;
            if (k == null || !ReferenceEquals(k.Players, players) || !ReferenceEquals(k.Config, c) || k.Seed != seed || k.Threshold != c.DraftBandA || k.Full != c.KnowBandAFull || k.Version != version)
            {
                var ordered = players.Where(x => x.Ovr >= c.DraftBandA).OrderByDescending(x => x.Ovr).ThenByDescending(x => x.Value).ThenBy(x => x.Id).ToList();
                var map = new Dictionary<int, (int, int)>();
                for (int i = 0; i < ordered.Count; i++) map[ordered[i].Id] = (i, int.MaxValue);
                var rest = ordered.Skip(c.KnowBandAFull).OrderBy(x => Hash(x.Id, seed, 13)).ThenBy(x => x.Id).ToList();
                for (int i = 0; i < rest.Count; i++) map[rest[i].Id] = (map[rest[i].Id].Item1, i);
                k = new BandACache { Players = players, Config = c, Seed = seed, Threshold = c.DraftBandA, Full = c.KnowBandAFull, Version = version, Map = map };
                _bandACache = k;
            }
            return k.Map.TryGetValue(p.Id, out var v) ? v : (int.MaxValue, int.MaxValue);
        }

        /// <summary>Herkesin tam tanıdığı oyuncu (bant A ya da kamu payı).</summary>
        public static bool IsPublic(World world, Player p) => PublicFactor(world, p) <= 0;

        /// <summary>Kamu bilgi etiketi (herkese aynı; scout listesindeki oyuncunun derecesi, günlük için): full / good / fair / poor.</summary>
        public static string PublicLabel(World world, Player p) => LabelOf(PublicFactor(world, p));
        /// <summary>Çarpan → bandın etiketi: full / good / fair / poor. Scoutlanmamış oyuncunun etiketi (none) çarpandan okunmaz — <see cref="InfoLabel"/>.</summary>
        public static string LabelOf(double f) => f <= 0 ? "full" : f < GoodMax ? "good" : f < FairMax ? "fair" : "poor";
        /// <summary>Etiket sırası (full, scouted, good, fair, poor, none) — günlük tabloları ve filtreler için.</summary>
        public static readonly string[] Labels = { "full", "scouted", "good", "fair", "poor", "none" };

        // ---- Scout görüşü: oyuncuyu scout eden kişinin inandığı değerler (karar — tasarım §5.4) ----

        /// <summary>Scout tahminiyle mi görünüyor: tam raporla tanınan (KnownPlayerIds) ama kendi kulübünden olmayan ve kamuca tam bilinmeyen oyuncu (sezonda, insan kulübü).
        /// Değerler tek sayıdır — scoutun inandığı değerler (gerçek değerden en çok 1 basamak sapabilir: EstimateDev); oyuncu imzalanınca gerçek değerler açılır.</summary>
        public static bool IsScouted(World world, Club viewer, Player p)
        {
            if (viewer == null || p == null || !viewer.IsHuman || DraftPhase(world)) return false;
            if (p.ClubId.HasValue && p.ClubId.Value == viewer.Id) return false;
            if (!viewer.KnownPlayerIds.Contains(p.Id)) return false;
            return !(IsPublic(world, p) && viewer.ScoutedPlayerIds.Contains(p.Id));   // kamu tam bilgisi kesindir
        }

        /// <summary>SCOUT GÖRÜŞÜ VAR MI: bu menajerin oyuncu hakkındaki bilgisinin bir kısmı kendi scoutlarından mı geliyor — tam rapor (KnownPlayerIds), rapor düzeyi (ScoutReports) ya da görev
        /// ilerlemesi (ScoutFactors); kendi oyuncusu, kamuca tam bilinen oyuncu, draft ve yapay zekâ hariç. Varsa oyuncunun değerleri gerçeğin değil SCOUTUN İNANDIĞI SAYININ çevresinde görünür.
        /// Dönen: kura anahtarı (scouta göre — aynı scout aynı oyuncuda hep aynı kurayı çeker) ve kuranın doğru çıkma yüzdeleri (nitelik: scoutun Judging Player Ability'si, PA: Judging Player
        /// Potential'ı). Scout kaydı (Club.ScoutViews) yoksa kulübün scout seviyesi ve kulübe göre anahtar. Yalnız kamu bilgisiyle (scout listesindeki derece, NONE) görünen oyuncuda false:
        /// aralıklar gerçek değerin çevresindedir.</summary>
        private static bool Viewed(World world, Club viewer, Player p, out int key, out double okAttr, out double okPa)
        {
            key = 0; okAttr = okPa = 100;
            if (viewer == null || p == null || !viewer.IsHuman || DraftPhase(world)) return false;
            bool any = viewer.KnownPlayerIds.Contains(p.Id) || viewer.ScoutFactors.ContainsKey(p.Id) || (viewer.ScoutReports.TryGetValue(p.Id, out int rep) && rep > 0);
            if (!any) return false;
            if (p.ClubId.HasValue && p.ClubId.Value == viewer.Id) return false;
            if (viewer.ScoutedPlayerIds.Contains(p.Id) && IsPublic(world, p)) return false;   // kamu tam bilgisi kesindir
            unchecked
            {
                if (viewer.ScoutViews.TryGetValue(p.Id, out var sv) && sv != null)
                { key = Seed(world) * 31 + sv.ScoutId * 7919 + 13; okAttr = CorrectPct(sv.Ability / 4.0); okPa = CorrectPct(sv.Potential / 4.0); }
                else
                { key = Seed(world) * 31 + viewer.Id; okAttr = okPa = CorrectPct(viewer.ScoutLevel); }
            }
            return true;
        }

        /// <summary>Scoutun bir nitelikte DOĞRU sayıya gitme olasılığı (%): seviye 1–5 → GameConfig.KnowScoutExactPct, ara seviyelerde doğrusal. Scoutun seviyesi Judging niteliği / 4'tür
        /// (yıldızıyla aynı ölçek: Judging 20 → 5, 12 → 3, 4 ve altı → 1).</summary>
        public static double CorrectPct(double level)
        {
            var ex = GameConfig.Current.KnowScoutExactPct; if (ex == null || ex.Length == 0) return 100;
            if (ex.Length == 1) return ex[0];
            double t = Math.Max(0, Math.Min(ex.Length - 1, level - 1)); int i0 = Math.Min(ex.Length - 2, (int)Math.Floor(t)); double f = t - i0;
            return ex[i0] + (ex[i0 + 1] - ex[i0]) * f;
        }

        /// <summary>Oyuncunun KAMU bilgisindeki temel nitelik sınıfı (scoutlar hiçbir şey eklemeden): scout listesindeki oyuncuda kamu derecesinden (good 2 / fair 3 / poor 4), liste dışında NoneClass.</summary>
        private static int PublicClass(World world, Club viewer, Player p)
        {
            if (viewer == null || !viewer.ScoutedPlayerIds.Contains(p.Id)) return NoneClass;
            double f = PublicFactor(world, p);
            return f <= 0 ? 0 : f < GoodMax ? 2 : f < FairMax ? 3 : 4;
        }

        /// <summary>Kamu bilgisindeki nitelik aralığı (gerçek değerin çevresinde; scout edilmeden önce görünen aralık), verilen seviyede.</summary>
        private static (int low, int high) PublicRange(World world, Club viewer, Player p, Attr a, double level) => AttrRangeOf(world, p, a, PublicClass(world, viewer, p), level);

        /// <summary>SCOUTUN NİTELİKTEKİ SAPMASI (−1 / 0 / +1, ekran ölçeği — karar): kura doğru çıkarsa (okPct) 0 — scout gerçek sayıya gider; yanlış çıkarsa gerçeğin 1 altına ya da 1 üstüne.
        /// Yanlış sayı oyuncunun scout edilmeden önceki (kamu) aralığının içinde kalır — aralığın en dar hâline göre (scout listesindeki oyuncuda seviye 5, liste dışında draft seviyesi), böylece
        /// kulübün scout seviyesi değişse de aynı sayıdır: kuranın yönü aralığın dışına düşüyorsa öteki yön, o da düşüyorsa (nitelik kamuca kesin) sapma yoktur.
        /// (Scout, oyuncu, nitelik, seed) ile deterministik; oyuncuda bulunmayan nitelikte 0.</summary>
        private static int BeliefDev(World world, Club viewer, Player p, Attr a, int key, double okPct)
        {
            if (p.Attributes[a] <= 0) return 0;
            double roll = (Hash(p.Id, key, 900 + (int)a) % 10000) / 100.0;
            if (roll < okPct) return 0;
            int d = (Hash(p.Id, key, 1300 + (int)a) & 1) == 0 ? -1 : 1;
            var (l, h) = PublicRange(world, viewer, p, a, viewer != null && viewer.ScoutedPlayerIds.Contains(p.Id) ? 5 : GameConfig.Current.KnowDraftLevel);
            int v = p.Attributes.Fm(a);
            if (v + d >= l && v + d <= h) return d;
            if (v - d >= l && v - d <= h) return -d;
            return 0;
        }

        /// <summary>Scoutun inandığı sayının çevresindeki aralık: gerçek değerin çevresindeki aralık (temel sınıf + seviye) sapma kadar kaydırılır, sonra kamu aralığının (aynı seviyede) içine
        /// itilir — inanılan sayı içinde kalır, aralık scout ilerledikçe öncekinin içinde daralır, sınıf kamu sınıfıyla aynıyken kamu aralığının kendisidir (bant atlanana kadar ekranda değişmez).</summary>
        private static (int low, int high) BelievedRange(World world, Club viewer, Player p, Attr a, int key, double okPct, int baseClass, double level)
        {
            var (l, h) = AttrRangeOf(world, p, a, baseClass, level);
            int d = BeliefDev(world, viewer, p, a, key, okPct);
            if (d == 0) return (l, h);
            var (pl, ph) = PublicRange(world, viewer, p, a, level);
            l += d; h += d;
            if (l < pl) { h += pl - l; l = pl; }
            if (h > ph) { l -= h - ph; h = ph; }
            if (l < pl) l = pl;
            return (l, h);
        }

        /// <summary>Niteliğin scout sapması (−1 / 0 / +1, ekran ölçeği): scout görüşü yoksa 0 (bkz. Viewed, BeliefDev).</summary>
        public static int EstimateDev(World world, Club viewer, Player p, Attr a)
            => Viewed(world, viewer, p, out int key, out double ok, out _) ? BeliefDev(world, viewer, p, a, key, ok) : 0;

        /// <summary>Scout tahmini (1–20): gerçek ekran değeri + sapma — scoutun inandığı sayı; değeri 0 olan (oyuncuda bulunmayan) nitelik olduğu gibi kalır.</summary>
        public static int EstimateAttr(World world, Club viewer, Player p, Attr a)
        {
            int v = p.Attributes.Fm(a);
            if (p.Attributes[a] <= 0) return v;
            return Math.Max(1, Math.Min(Attributes.FmMax, v + EstimateDev(world, viewer, p, a)));
        }

        /// <summary>PA tahmini (tam rapor): scoutun Judging Player Potential kurası yanlış çıkarsa ±½★ kaydırılmış potansiyel aralığı; scout görüşü yoksa aralığın kendisi.</summary>
        public static (double low, double high) EstimatePaRange(World world, Club viewer, Player p)
        {
            var (lo, hi) = p.PotentialRange;
            if (!Viewed(world, viewer, p, out int key, out _, out double ok)) return (lo, hi);
            double roll = (Hash(p.Id, key, 1700) % 10000) / 100.0;
            if (roll < ok) return (lo, hi);
            double d = (Hash(p.Id, key, 1701) & 1) == 0 ? -0.5 : 0.5;
            return (Math.Max(Rating.StarRating.Min, lo + d), Math.Min(5.0, hi + d));
        }

        /// <summary>Bu menajer için tam mı: kendi kadrosu (U21 dahil), imzaladığı / raporladığı (KnownPlayerIds) ya da kamuya tam — sezonda kamu payı yalnızca scout listesindekiler için geçer.</summary>
        public static bool IsKnown(World world, Club viewer, Player p)
        {
            if (viewer == null || p == null) return true;
            if (p.ClubId.HasValue && p.ClubId.Value == viewer.Id) return true;
            if (!DraftPhase(world) && viewer.KnownPlayerIds.Contains(p.Id)) return true;   // draft'ta kulüp bilgisi yok (imzalananlar zaten kadroda)
            return IsPublic(world, p) && (DraftPhase(world) ? DraftListed(world, viewer, p) : (!viewer.IsHuman || viewer.ScoutedPlayerIds.Contains(p.Id)));
        }

        /// <summary>Scout listesinde mi (sezonda bilgi derecesi buna bağlı; draft'ta liste = sunulan 250, herkes kamu derecesiyle görür).</summary>
        public static bool OnScoutList(World world, Club viewer, Player p) => viewer != null && p != null && viewer.ScoutedPlayerIds.Contains(p.Id);

        /// <summary>Scoutlanmamış mı (INFO NONE): bu menajerin oyuncu hakkında hiçbir bilgisi yok — tam tanımıyor, scout listesinde değil (draft'ta sunulan liste, sezonda Club.ScoutedPlayerIds),
        /// scout raporu (Club.ScoutReports) ve görev ilerlemesi (Club.ScoutFactors) yok. İzleyici yoksa ya da yapay zekâysa false (kamu derecesiyle görür).</summary>
        public static bool Unscouted(World world, Club viewer, Player p)
        {
            if (viewer == null || !viewer.IsHuman || p == null || IsKnown(world, viewer, p)) return false;
            if (DraftPhase(world)) return !DraftListed(world, viewer, p);
            if (viewer.ScoutedPlayerIds.Contains(p.Id)) return false;
            if (viewer.ScoutReports.TryGetValue(p.Id, out int rep) && rep > 0) return false;
            return !viewer.ScoutFactors.ContainsKey(p.Id);
        }

        /// <summary>Etkin belirsizlik çarpanı bu menajer için: 0 = tam; draft'ta kamu çarpanı; sezonda scout listesindekiler kamu çarpanı, diğer herkes en alt bant (scoutlanmamış: none);
        /// scout raporu (Club.ScoutReports: 1 fair / 2 good) varsa çarpan o bandın üstüne çıkamaz (düzey = max(liste, rapor)).</summary>
        public static double Factor(World world, Club viewer, Player p)
        {
            if (IsKnown(world, viewer, p)) return 0;
            double f = BaseFactor(world, viewer, p);
            if (viewer != null && !DraftPhase(world) && viewer.ScoutReports.TryGetValue(p.Id, out int rep) && rep > 0) f = Math.Min(f, BandFactor(rep, p, world));
            if (viewer != null && !DraftPhase(world) && viewer.ScoutFactors.TryGetValue(p.Id, out double sf)) f = Math.Min(f, sf);   // bir haftalık görevlerin vardığı yer
            return f;
        }

        /// <summary>KAMU BİLGİSİNİN ÇARPANI — menajerin kendi scout bilgisi olmadan oyuncunun görüneceği yer (Factor'ın tabanı): draft'ta scout listesindeki oyuncu kamu derecesiyle, liste dışındaki
        /// oyuncu en alt bantta (none); sezonda scout listesindekiler kamu derecesiyle, ötekiler en alt bantta (none).</summary>
        public static double BaseFactor(World world, Club viewer, Player p)
        {
            bool listed = DraftPhase(world) ? DraftListed(world, viewer, p) : (viewer == null || !viewer.IsHuman || viewer.ScoutedPlayerIds.Contains(p.Id));
            return listed ? PublicFactor(world, p) : VagueFactor(world, p);
        }

        /// <summary>Çarpan → bant: 3 full · 2 good · 1 fair · 0 en alt bant (poor / none).</summary>
        private static int BandOf(double f) => f <= 0 ? 3 : f < GoodMax ? 2 : f < FairMax ? 1 : 0;

        /// <summary>ÜNLÜ YILDIZ (karar): herkese tam görünen bant A oyuncusu — OVR ≥ DraftBandA ve bandın en ünlü KnowBandAFull'ü içinde (PublicFactor'ın bant A dalıyla aynı ölçü). Scout listesindeki
        /// ünlü yıldızın bilgisi eskimez (CanDecay). Ölçü oyuncunun o günkü OVR'sine bağlıdır: yıldızlıktan düşen oyuncu olağan kurala döner.</summary>
        public static bool Famous(World world, Player p)
        {
            var c = GameConfig.Current;
            if (world == null || p == null || !c.KnowPublicBandA || p.Ovr < c.DraftBandA) return false;
            return BandAPlace(world, p).rank < c.KnowBandAFull;
        }

        /// <summary>İnecek kademe var mı (Decay bir şey değiştirir mi): oyuncu en alt bandın üstünde görünüyor. Kendi oyuncusunda, kulübün scout listesindeki ünlü yıldızda (Famous — herkese tam,
        /// eskimez), draft'ta ve yapay zekâda false.</summary>
        public static bool CanDecay(World world, Club viewer, Player p)
        {
            if (world == null || viewer == null || p == null || !viewer.IsHuman || DraftPhase(world)) return false;
            if (p.ClubId.HasValue && p.ClubId.Value == viewer.Id) return false;
            if (viewer.ScoutedPlayerIds.Contains(p.Id) && Famous(world, p)) return false;
            return BandOf(Factor(world, viewer, p)) > 0;
        }

        /// <summary>BİLGİ BİR KADEME İNER (rapor eskidi — Sim.ScoutAge; karar, tasarım §5.4 "Raporun eskimesi"): menajerin oyuncudaki bilgisi bir bant düşer — FULL → GOOD → FAIR → POOR.
        /// Tam bilinen oyuncu good bandındaki yerine (BandFactor), ötekiler bir kademe aşağıya iner (bandın içindeki yer korunur). Varılan yer Club.ScoutFactors'a yazılır; tam rapor (KnownPlayerIds)
        /// ve rapor düzeyi (ScoutReports) kalkar. SCOUT LİSTESİ DE ESKİR (karar: draft'ın bilinen oyuncuları ilk rapordur): listedeki oyuncunun kamu derecesi varılan yerden iyiyse oyuncu listeden
        /// çıkar (Club.ScoutedPlayerIds) — artık kulübün kendi, eskiyen bilgisiyle görünür; liste dışındaki her raporlu oyuncu gibi. Scout görüşü (Club.ScoutViews) kalır. En alt bantta (POOR)
        /// değişiklik yoktur. Kendi oyuncusunda, ünlü yıldızda, draft'ta ve yapay zekâda çalışmaz. Dönen: bilgi indi mi.</summary>
        public static bool Decay(World world, Club viewer, Player p)
        {
            if (!CanDecay(world, viewer, p)) return false;
            double before = Factor(world, viewer, p);
            double level = before <= 0 ? LevelOf(BandFactor(2, p, world)) : LevelOf(before) - 1;
            double f = FactorOf(Math.Max(0, level));
            viewer.KnownPlayerIds.Remove(p.Id); viewer.ScoutReports.Remove(p.Id);
            if (viewer.ScoutedPlayerIds.Contains(p.Id) && BandOf(PublicFactor(world, p)) > BandOf(f)) viewer.ScoutedPlayerIds.Remove(p.Id);   // liste bilgisi eskidi: kamu derecesi artık geçmez
            viewer.ScoutFactors[p.Id] = f;
            return true;
        }

        /// <summary>Rapor düzeyi → bandın içinde deterministik çarpan: 1 fair [GoodMax, FairMax), 2 good [KnowMinFactor, GoodMax); 3+ → 0 (tam).</summary>
        public static double BandFactor(int level, Player p, World world)
        {
            if (level >= 3) return 0;
            double u = (Hash(p.Id, Seed(world), 11) % 10000) / 10000.0;
            double min = Math.Max(0.05, Math.Min(GoodMax, GameConfig.Current.KnowMinFactor));
            return level == 2 ? min + (GoodMax - min) * u : GoodMax + (FairMax - GoodMax) * u;
        }

        private static double MinFactor() => Math.Max(0.05, Math.Min(GoodMax, GameConfig.Current.KnowMinFactor));

        /// <summary>Çarpan → kesirli kademe: 0 en alt bandın (poor / none) başı (çarpan 1) · 1 fair'in başı (FairMax) · 2 good'un başı (GoodMax) · 3 good'un sonu (KnowMinFactor); tam bilinen (çarpan 0) 3.
        /// Bir haftalık scout görevi oyuncuyu bu ölçekte ilerletir (GameSession.CompleteScoutAssignments; GameConfig.ScoutWeekGain).</summary>
        public static double LevelOf(double f)
        {
            if (f <= 0) return 3;
            if (f >= FairMax) return Math.Max(0, (1 - f) / (1 - FairMax));
            if (f >= GoodMax) return 1 + (FairMax - f) / (FairMax - GoodMax);
            return 2 + Math.Min(1, (GoodMax - f) / Math.Max(1e-9, GoodMax - MinFactor()));
        }

        /// <summary>Kesirli kademe → çarpan (LevelOf'un tersi). Kademe sınırına varan değer bandın içine düşer (1 → fair, 2 → good): sınırdaki çarpan bir üst bandındır.</summary>
        public static double FactorOf(double level)
        {
            if (level <= 0) return 1;
            double f = level < 1 ? 1 - level * (1 - FairMax) : level < 2 ? FairMax - (level - 1) * (FairMax - GoodMax) : Math.Max(MinFactor(), GoodMax - (level - 2) * (GoodMax - MinFactor()));
            if (level >= 2) f = Math.Min(f, GoodMax - 1e-9); else if (level >= 1) f = Math.Min(f, FairMax - 1e-9);
            return f;
        }

        /// <summary>Bilgi bandı sayı olarak: 0 en alt bant (poor ya da scoutlanmamış none), 1 fair, 2 good, 3 full. Scout görevinin ücreti / süresi, ön scoutlama ve scout raporları bunu kullanır
        /// (poor ile none aynı bantta: aynı ücret, aynı süre).</summary>
        public static int LevelIndex(World world, Club viewer, Player p)
        {
            double f = Factor(world, viewer, p);
            return f <= 0 ? 3 : f < GoodMax ? 2 : f < FairMax ? 1 : 0;
        }

        /// <summary>En alt bantta deterministik çarpan [FairMax, 1] (listede olmayan — scoutlanmamış — oyuncu; oyuncu + seed).</summary>
        public static double VagueFactor(World world, Player p)
        {
            double u = (Hash(p.Id, Seed(world), 9) % 10000) / 10000.0;
            return FairMax + (1 - FairMax) * u;
        }

        /// <summary>Tanınırlık derecesi 0–1 (1 = tam) — sıralama ve INFO sütunu için.</summary>
        public static double Degree(World world, Club viewer, Player p) => 1 - Factor(world, viewer, p);

        /// <summary>INFO sütununun sıralama anahtarı: tanınırlık derecesi; scoutlanmamış oyuncu (NONE) aynı banttaki POOR'un altında.</summary>
        public static double InfoRank(World world, Club viewer, Player p) => Degree(world, viewer, p) - (Unscouted(world, viewer, p) ? 1 : 0);

        /// <summary>INFO etiketi: scouted (rozette FULL) / full / good / fair / poor / none. En alt bantta: menajerin bir bilgisi varsa (scout listesi, rapor, görev ilerlemesi) poor,
        /// hiçbir bilgisi yoksa none (<see cref="Unscouted"/>).</summary>
        public static string InfoLabel(World world, Club viewer, Player p)
        {
            if (IsScouted(world, viewer, p)) return "scouted";
            string l = LabelOf(Factor(world, viewer, p));
            return l == "poor" && Unscouted(world, viewer, p) ? "none" : l;
        }

        /// <summary>Draft sürüyor mu: o zaman azami genişlik herkes için sabit.</summary>
        public static bool DraftPhase(World world) => world?.Draft != null && world.Draft.Active;
        /// <summary>DRAFT'TA SERBEST OYUNCU (karar): kulübü olmayan oyuncunun draft'ta bonservisi yoktur — değeri herkese €0 görünür (VALUE, 1Y COST = yalnız ilk yıl maaşı, sıralama, süzgeç: ValueRange)
        /// ve bütçeye bonservissiz girer (GameSession.DraftFee; açık artırması €0'dan açılır). Draft kapanınca piyasa değeri yine görünür.</summary>
        public static bool DraftFreeAgent(World world, Player p) => p != null && !p.ClubId.HasValue && DraftPhase(world);

        /// <summary>Etkin scout seviyesi (1–5): draft boyunca sabit KnowDraftLevel, sonra kulübün ScoutLevel'ı (AI / yok → 3).</summary>
        public static double Level(World world, Club viewer) => DraftPhase(world) ? GameConfig.Current.KnowDraftLevel : viewer?.ScoutLevel ?? 3;

        /// <summary>Oyuncuya göre seviye: scout listesinde OLMAYAN oyuncu sezonda da sabit draft seviyesinde görünür (bütçeden bağımsız — karar); listedekiler kulübün seviyesinde.</summary>
        public static double Level(World world, Club viewer, Player p)
        {
            if (!DraftPhase(world) && viewer != null && viewer.IsHuman && p != null && !viewer.ScoutedPlayerIds.Contains(p.Id) && !IsKnown(world, viewer, p))
                return GameConfig.Current.KnowDraftLevel;
            return Level(world, viewer);
        }

        private static double Lerp(double level, double a, double b) => a + (b - a) * Math.Max(0, Math.Min(1, (level - 1) / 4.0));
        private static double Half(double x) => Math.Round(x * 2) / 2.0;

        // ---- Azami genişlikler seviyeye göre (en belirsiz oyuncu için) ----
        private static double PaExtraAt(double level) => Math.Max(0, Half(Lerp(level, GameConfig.Current.KnowPaExtraLv1, GameConfig.Current.KnowPaExtraLv5)));
        private static int AttrWidthAt(double level) => Math.Max(1, (int)Math.Round(Lerp(level, GameConfig.Current.KnowAttrWidthLv1, GameConfig.Current.KnowAttrWidthLv5)));
        // ---- Ekran açıklamaları (kulübün seviyesi) ----
        public static double PaExtra(World world, Club viewer) => PaExtraAt(Level(world, viewer));
        public static int AttrWidth(World world, Club viewer) => AttrWidthAt(Level(world, viewer));

        // ---- Oyuncuya özel genişlikler (oyuncunun seviyesinde): CA nitelik aralıklarından, PA payı ve nitelik sınıfı çarpandan ----
        /// <summary>Oyuncunun CA aralığının genişliği (yıldız): gösterilen aralığın üst ucu − alt ucu (bkz. CaRange); tam tanınan oyuncuda 0.</summary>
        public static double CaWidth(World world, Club viewer, Player p) { var (lo, hi) = CaRange(world, viewer, p); return hi - lo; }
        public static double PaExtra(World world, Club viewer, Player p) => Math.Max(0, Half(PaExtraAt(Level(world, viewer, p)) * Factor(world, viewer, p)));
        /// <summary>Oyuncunun tipik nitelik genişliği (temel sınıfına göre; nitelik başına sapma için AttrWidth(…, a)).</summary>
        public static int AttrWidth(World world, Club viewer, Player p) { int k = AttrClass(world, viewer, p); return k <= 0 ? 0 : ClassWidth(Level(world, viewer, p), Math.Min(KnownClasses, k)); }

        /// <summary>CA yıldız aralığı — GÖSTERİLEN NİTELİK ARALIKLARINDAN türer (karar): alt uç, oyuncunun mevkisinin her anahtar niteliği aralığının ALT ucundayken çıkan yıldızdır (ekranda dolu sarı
        /// yıldızlar); üst uç, her nitelik aralığının ÜST ucundayken çıkan yıldız (beyaz yıldızlar oraya kadar). Bu aralık bilgi kademesinin TAVANINDAN geniş olamaz (karar — CaCap, CapRange):
        /// tavana takılınca ekranda o aralığın İÇİNDEN tavan genişliğinde bir dilim görünür (nitelik aralıklarıyla çelişmez; yeri oyuncunun eğiliminden). Nitelik aralıkları daraldıkça (bilgi
        /// derecesi, scout seviyesi) CA aralığı da daralır; bütün anahtar nitelikler tek değerken tek değerdir. Tam tanınıyorsa (ca, ca). Yalnız kamu bilgisiyle görünen oyuncuda gerçek CA her zaman
        /// aralığın içindedir; SCOUT GÖRÜŞÜYLE görünen oyuncuda (Viewed) nitelikler scoutun inandığı sayıların çevresindedir — CA onlardan çıkar ve scoutun inandığı CA'yı içerir, gerçek CA
        /// aralığın dışında kalabilir; tam raporda scoutun inandığı niteliklerden tek değer.</summary>
        public static (double low, double high) CaRange(World world, Club viewer, Player p)
        {
            bool viewed = Viewed(world, viewer, p, out int key, out double ok, out _);
            bool full = viewed && viewer.KnownPlayerIds.Contains(p.Id);
            if (!full && IsKnown(world, viewer, p)) { double ca = p.CurrentStars; return (ca, ca); }
            double lv = Level(world, viewer, p);
            if (full) return BelievedCa(world, viewer, p, key, ok, 0, lv);
            int k = AttrClass(world, viewer, p);
            if (k <= 0) { if (viewed) return BelievedCa(world, viewer, p, key, ok, 0, lv); double ca0 = p.CurrentStars; return (ca0, ca0); }   // belirsizlik kalmamış
            int stage = StageOf(k);
            int kp = viewed ? PublicClass(world, viewer, p) : k;
            // Çapa seviyesi: scout listesindeki oyuncuda aralık genişliği kulübün scout seviyesiyle değişir — dilim en geniş seviyede (1) seçilir, bugünkü seviyenin aralığıyla kesiştirilir
            // (seviye yükselince dilim kaymaz, daralır). Öteki oyuncularda seviye sabittir.
            double anchor = !DraftPhase(world) && viewer != null && viewer.IsHuman && viewer.ScoutedPlayerIds.Contains(p.Id) ? Math.Min(1, lv) : lv;
            if (!viewed || k >= kp) return CaCapped(world, p, stage, lv, anchor);               // kamu bilgisi (scout bakmış ama bant atlamamışsa da ekran değişmez)
            // Scout görüşü: kamu kademesinin dilimden başlanır; her dar kademede aralık scoutun inandığı niteliklerden çıkar, inandığı CA'yı içerir ve olabildiğince önceki dilimin içinde kalır
            double u = Lean(world, p), cb = BelievedCa(world, viewer, p, key, ok, 0, lv).low;
            var prev = CaCapped(world, p, StageOf(kp), lv, anchor);
            for (int j = kp - 1; j >= k; j--)
            {
                var b = BelievedCa(world, viewer, p, key, ok, j, lv);
                var m = (low: Math.Max(b.low, prev.low), high: Math.Min(b.high, prev.high));
                prev = CapRange(m.low <= cb && cb <= m.high ? m : b, cb, u, CaCap(StageOf(j)));
            }
            return prev;
        }

        /// <summary>Scoutun inandığı niteliklerden CA aralığı, verilen temel sınıfta (0 = tam rapor: inanılan sayılardan tek değer) — BelievedRange uçlarından, CaRangeOf ile aynı hesap; gerçek CA'ya çekilmez.</summary>
        private static (double low, double high) BelievedCa(World world, Club viewer, Player p, int key, double ok, int cls, double lv)
        {
            double rawLo = 0, rawHi = 0;
            foreach (var (a, w) in Rating.RatingCalculator.WeightsOf(p.Position))
            {
                int v = p.Attributes[a], lo = v, hi = v;
                if (v > 0)
                {
                    int fm = Attributes.ToFm(v), l, h;
                    if (cls <= 0) l = h = fm + BeliefDev(world, viewer, p, a, key, ok);
                    else (l, h) = BelievedRange(world, viewer, p, a, key, ok, cls, lv);
                    lo = Attributes.Clamp(v + (l - fm) * 5); hi = Attributes.Clamp(v + (h - fm) * 5);
                }
                if (w < 0) { int t = lo; lo = hi; hi = t; }
                rawLo += lo * w; rawHi += hi * w;
            }
            return (StarsOfRaw(p, rawLo / 100.0), StarsOfRaw(p, rawHi / 100.0));
        }

        /// <summary>Temel nitelik sınıfı → bilgi kademesi: 0 none (NoneClass) · 1 poor (4) · 2 fair (3) · 3 good (2).</summary>
        private static int StageOf(int cls) => cls <= 2 ? 3 : cls == 3 ? 2 : cls == 4 ? 1 : 0;
        /// <summary>Bilgi kademesi → temel nitelik sınıfı.</summary>
        private static int ClassOfStage(int stage) => stage >= 3 ? 2 : stage == 2 ? 3 : stage == 1 ? 4 : NoneClass;

        /// <summary>CA ARALIĞININ TAVANI (yıldız; karar): kademe 0 none · 1 poor · 2 fair · 3 good → GameConfig.KnowCaMaxWidth (dizinin sırası good, fair, poor, none), yarım yıldıza yuvarlanır;
        /// 0 ya da eksik giriş = tavan yok.</summary>
        private static double CaCap(int stage)
        {
            var a = GameConfig.Current.KnowCaMaxWidth; int i = 3 - stage;
            return a == null || i < 0 || i >= a.Length ? 0 : Math.Max(0, Half(a[i]));
        }

        /// <summary>Aralığı tavana indirir: aralık tavandan dar ya da eşitse olduğu gibi; genişse İÇİNDEN tavan genişliğinde dilim — merkez değerin (gerçek CA; scout görüşünde inanılan CA) altında
        /// eğilim × tavan kadar yarım yıldız kalır (nitelik aralıklarındaki yerle aynı kural: Below), dilim aralığın dışına taşmayacak şekilde itilir. Merkez değer aralığın içindeyse dilimin de içindedir.</summary>
        private static (double low, double high) CapRange((double low, double high) r, double center, double u, double cap)
        {
            if (cap <= 0 || r.high - r.low <= cap) return r;
            int steps = (int)Math.Round(cap * 2);
            int below = Math.Max(0, Math.Min(steps, (int)Math.Floor((u < 0 ? 0 : u > 1 ? 1 : u) * steps + 0.5)));
            double lo = Math.Max(r.low, Math.Min(r.high - cap, center - 0.5 * below));
            return (lo, lo + cap);
        }

        /// <summary>Kamu bilgisiyle tavanlı CA aralığı (scoutlar bir şey eklemeden: scout listesindeki derece ya da none): kademenin nitelik aralıklarından çıkan aralık (CaRangeOf) tavana indirilir
        /// (CapRange — gerçek CA'yı içerir). Dilim çapa seviyesinde seçilir ve bugünkü seviyede çıkan aralıkla kesiştirilir: scout seviyesi yükselince dilim kaymaz, öncekinin içinde daralır
        /// (çapa = seviye ise kesişim gerekmez). Aynı oyuncu aynı kademede herkese aynı görünür. Scout baktıkça daralma CaRange'in scout görüşü zincirindedir: bu dilimden başlar.</summary>
        private static (double low, double high) CaCapped(World world, Player p, int stage, double level, double anchor)
        {
            int cls = ClassOfStage(stage);
            var r = CapRange(CaRangeOf(world, p, cls, anchor), p.CurrentStars, Lean(world, p), CaCap(stage));
            if (anchor == level) return r;
            var d = CaRangeOf(world, p, cls, level);
            return (Math.Max(d.low, r.low), Math.Min(d.high, r.high));
        }

        /// <summary>CA aralığı, temel nitelik sınıfı ve seviye verilmişken: mevkinin OVR ağırlıklarıyla (RatingCalculator.WeightsOf) iki ham puan — biri nitelik aralıklarının alt, öteki üst uçlarından —
        /// ve her birinden oyuncunun kendi OVR kuralıyla yıldız (kalibrasyon + kişisel düzeltme OvrAdjust + form yıldızı; Player.CurrentStars ile aynı zincir). Ekran ölçeğindeki uç (1–20) iç ölçeğe
        /// gerçek değerden fark × 5 olarak taşınır: uç gerçek değere eşitse iç değer de gerçek değerdir. Nitelikler kopyalanmaz (Attributes sürümü artmaz).</summary>
        private static (double low, double high) CaRangeOf(World world, Player p, int baseClass, double level)
        {
            double ca = p.CurrentStars;
            if (baseClass <= 0) return (ca, ca);
            double rawLo = 0, rawHi = 0;
            int blanks = 0; long cut = 0;
            if (baseClass >= NoneClass) (blanks, cut) = BlankCut(world, p);
            foreach (var (a, k) in Rating.RatingCalculator.WeightsOf(p.Position))
            {
                int v = p.Attributes[a], lo = v, hi = v;
                if (v > 0)
                {
                    int l, h;
                    // "-" görünen nitelik (NONE): hesaba GİZLİCE POOR aralığıyla girer — sarı yıldızlara alt ucuyla, beyazlara üst ucuyla (karar; ekranda görünmez)
                    if (blanks > 0 && BlankOf(world, p, a, cut)) (l, h) = AttrRangeOf(world, p, a, KnownClasses, level);
                    else (l, h) = AttrRangeOf(world, p, a, baseClass, level);
                    int fm = Attributes.ToFm(v);
                    lo = Attributes.Clamp(v + (l - fm) * 5); hi = Attributes.Clamp(v + (h - fm) * 5);
                }
                if (k < 0) { int t = lo; lo = hi; hi = t; }               // eksi ağırlıkta düşük uç yüksek değerdedir
                rawLo += lo * k; rawHi += hi * k;
            }
            double sLo = StarsOfRaw(p, rawLo / 100.0), sHi = StarsOfRaw(p, rawHi / 100.0);
            return (Math.Min(sLo, ca), Math.Max(sHi, ca));
        }

        /// <summary>Ham puandan oyuncunun yıldızı: ham OVR + kişisel düzeltme, üstüne form yıldızı (Player.CurrentStars ile aynı kural).</summary>
        private static double StarsOfRaw(Player p, double raw)
            => Rating.StarRating.FromOvr(Attributes.Clamp(Rating.RatingCalculator.OvrOfRaw(raw, p.Position, p.IsGoalkeeper) + p.OvrAdjust) + p.FormOvr);

        /// <summary>PA aralığı: tam tanınıyorsa oyuncunun kendi (belirsiz) aralığı; scout tahminiyse scoutun kurasına göre ±½ kaymış olabilen aralık (EstimatePaRange); değilse derecesine göre daha geniş.
        /// Her yolda üç değişmez: PA aralığının alt sınırı gösterilen CA aralığının alt sınırından, üst sınırı CA'nın üst sınırından küçük olamaz (potansiyel mevcut yeteneğin altında görünmez);
        /// PA aralığı CA aralığından DAR olamaz (potansiyel, mevcut yetenekten iyi bilinmez — karar): dar kalan aralığın eksiği yarım yıldız adımlarıyla alt ve üst uca dağıtılır
        /// (oyuncu + seed ile deterministik, herkese aynı; alt uç CA aralığının alt ucunun altına, üst uç 5★'ın üstüne çıkmaz — sığmayan adım öteki uca geçer);
        /// gelişim yaşı PaCertainAge ve üstünde (Player.PaCertain: saha oyuncusunda 27, kalecide 30 yaşından itibaren) PA = CA — aynı aralık (belirsiz CA'da da PA onunla birebir aynı görünür).</summary>
        public static (double low, double high) PaRange(World world, Club viewer, Player p)
        {
            var (caLo, caHi) = CaRange(world, viewer, p);
            if (p.PaCertain) return (caLo, caHi);
            double lo, hi;
            if (IsScouted(world, viewer, p)) (lo, hi) = EstimatePaRange(world, viewer, p);
            else
            {
                (lo, hi) = p.PotentialRange;
                if (!IsKnown(world, viewer, p)) { double e = PaExtra(world, viewer, p); lo = Math.Max(Rating.StarRating.Min, lo - e); hi = Math.Min(5.0, hi + e); }
            }
            lo = Math.Max(lo, caLo); hi = Math.Max(Math.Max(hi, caHi), lo);
            int steps = (int)Math.Round(((caHi - caLo) - (hi - lo)) * 2);   // CA aralığından dar kalan yarım yıldız adımı
            if (steps > 0)
            {
                int maxDown = Math.Max(0, (int)Math.Round((lo - caLo) * 2)), maxUp = Math.Max(0, (int)Math.Round((5.0 - hi) * 2));
                int down = Math.Min(maxDown, Hash(p.Id, Seed(world), 3) % (steps + 1)), up = steps - down;
                if (up > maxUp) { up = maxUp; down = Math.Min(maxDown, steps - up); }
                lo -= 0.5 * down; hi += 0.5 * up;
            }
            return (lo, hi);
        }

        /// <summary>Nitelik genişlik sınıfı sayısı: 1 = KESİN (tam), 2 = dar, 3 = orta, 4 = geniş; 5 ve 6 = çok geniş — yalnız NONE oyuncuda (GameConfig.KnowAttrSpreadNone).</summary>
        public const int AttrClasses = 6;
        /// <summary>NONE dışındaki oyuncuda en geniş sınıf.</summary>
        public const int KnownClasses = 4;
        /// <summary>NONE'un temel sınıf kodu (scoutlanmamış oyuncu): nitelikleri POOR gibi 4'ün çevresinde dağılır ama bir kısmı 5 ve 6'ya çıkar — POOR'dan bir tık belirsiz (karar).</summary>
        public const int NoneClass = 5;

        /// <summary>Sınıfın genişliği, seviyenin azami genişliğinin payı olarak (GameConfig.KnowAttrClassFrac; sınıf 1 = 0 → kesin; draft'ta azami 4 → 0 / 1 / 3 / 4 / 5 / 6 basamak).</summary>
        private static double ClassFracOf(int cls)
        {
            var f = GameConfig.Current.KnowAttrClassFrac; if (f == null || f.Length == 0) return 1;
            return Math.Max(0, f[Math.Max(0, Math.Min(f.Length - 1, cls - 1))]);
        }

        /// <summary>Oyuncunun temel nitelik sınıfı: good → 2, fair → 3, poor → 4, none (scoutlanmamış — Unscouted) → NoneClass; 0 = tam tanınıyor.</summary>
        public static int AttrClass(World world, Club viewer, Player p)
        {
            double f = Factor(world, viewer, p);
            if (f <= 0) return 0;
            if (f < GoodMax) return 2;
            if (f < FairMax) return 3;
            return Unscouted(world, viewer, p) ? NoneClass : 4;
        }

        /// <summary>Nitelik başına sınıf: oyuncunun temel sınıfından −2…+2 sapma, dağılım KnowAttrSpread (% −2, −1, 0, +1, +2; örn. 10/15/50/15/10);
        /// 1–4 dışına düşen pay sınır sınıfa eklenir — good (2) oyuncuda %25 kesin / %50 dar / %15 orta / %10 geniş; fair (3): %10 kesin / %15 dar / %50 orta / %25 geniş;
        /// poor (4): %10 dar / %15 orta / %75 geniş. NONE: aynı kurayla 4'ün çevresinde ama 6'ya kadar (KnowAttrSpreadNone — sınıf 2, 3, 4, 5, 6 payları: %10 dar / %15 orta / %50 geniş /
        /// %15 beş basamak / %10 altı basamak); bir nitelik NONE'da POOR'daki sınıfından dar olmaz. Nitelik + oyuncu + seed ile deterministik, herkese aynı.</summary>
        public static int AttrClass(World world, Club viewer, Player p, Attr a) => AttrClassOf(world, p, a, AttrClass(world, viewer, p));

        /// <summary>Nitelik başına sınıf, oyuncunun temel sınıfı (k) verilmişken. Kura (nitelik + oyuncu + seed) her temel sınıfta aynıdır: bilgi ilerledikçe niteliğin sınıfı küçülür ya da aynı kalır.</summary>
        private static int AttrClassOf(World world, Player p, Attr a, int k)
        {
            if (k <= 0) return 0;
            double u = (Hash(p.Id, Seed(world), 500 + (int)a) % 10000) / 10000.0;
            var c = GameConfig.Current;
            if (k >= NoneClass) return Math.Max(SpreadClass(c.KnowAttrSpread, u, KnownClasses, KnownClasses), SpreadClass(c.KnowAttrSpreadNone, u, KnownClasses, AttrClasses));
            return SpreadClass(c.KnowAttrSpread, u, k, KnownClasses);
        }

        /// <summary>Dağılım dizisinden sınıf: kura u ∈ [0, 1) dizinin birikimli paylarına düşer (dizi ortası = sapma 0), sınıf = k + sapma, 1…max'a kırpılır. Dizi yoksa k.</summary>
        private static int SpreadClass(double[] sp, double u, int k, int max)
        {
            if (sp == null || sp.Length == 0) return Math.Min(max, k);
            double total = 0; foreach (var v in sp) total += Math.Max(0, v);
            if (total <= 0) return Math.Min(max, k);
            double roll = u * total, acc = 0;
            int half = sp.Length / 2, off = sp.Length - 1 - half;               // 5 giriş → −2…+2
            for (int i = 0; i < sp.Length; i++) { acc += Math.Max(0, sp[i]); if (roll < acc) { off = i - half; break; } }
            return Math.Max(1, Math.Min(max, k + off));
        }

        /// <summary>Sınıf → genişlik (basamak): sınıf 1 = 0 (kesin), diğerleri seviyenin azamisi × pay (en az 1).</summary>
        private static int ClassWidth(double level, int cls)
        {
            if (cls <= 1) return 0;
            return Math.Max(1, (int)Math.Round(AttrWidthAt(level) * ClassFracOf(cls)));
        }

        // ---- NONE'da "-": hakkında hiç fikir olmayan nitelikler (karar — tasarım §5.2) ----

        /// <summary>Oyuncu sayfasında gösterilen nitelikler: saha oyuncusunda Technical + Mental + Physical; kalecide Goalkeeping + First Touch / Passing + Mental + Physical (AttrInfo.Groups, GkExtra).</summary>
        private static readonly Attr[] s_shownOutfield = AttrInfo.Groups.Where(g => g.name != "Goalkeeping").SelectMany(g => g.attrs).Distinct().ToArray();
        private static readonly Attr[] s_shownKeeper = AttrInfo.Groups.Where(g => g.name != "Technical").SelectMany(g => g.attrs).Concat(AttrInfo.GkExtra).Distinct().ToArray();
        private static Attr[] ShownAttrs(Player p) => p.IsGoalkeeper ? s_shownKeeper : s_shownOutfield;

        /// <summary>Niteliğin çizgi kurası: küçük olan önce çizgilenir (oyuncu + nitelik + seed; eşitlik niteliğin sırasıyla bozulur). Kura tam karıştırılır (32 bitlik son karıştırma): nitelikler
        /// birbiriyle SIRALANDIĞI için komşu nitelik numaralarının benzer kura vermesi bazı nitelikleri kayırırdı — karıştırmayla her nitelik eşit olasılıkla çizgilenir.</summary>
        private static long BlankKey(World world, Player p, Attr a)
        {
            unchecked
            {
                uint h = (uint)Hash(p.Id, Seed(world), 8100 + (int)a);
                h ^= h >> 16; h *= 0x85ebca6b; h ^= h >> 13; h *= 0xc2b2ae35; h ^= h >> 16;
                return ((long)h << 8) | (uint)(int)a;
            }
        }

        /// <summary>ÇİZGİLİ NİTELİKLER (NONE oyuncu): kaç nitelik "-" görünür ve hangileri. Sayı = kura(0 … üst sınır), üst sınır = kura(KnowNoneBlankMin … KnowNoneBlankMax) — oyuncu + seed ile
        /// deterministik, herkese aynı. Çizgilenenler, gösterilen nitelikler arasında çizgi kurası (BlankKey) en küçük olanlardır. Dönen: sayı ve eşik (kurası eşiğe eşit ya da küçük olan çizgilidir).</summary>
        [ThreadStatic] private static long[] t_blankBuf;
        private static (int count, long cut) BlankCut(World world, Player p)
        {
            var c = GameConfig.Current; int lo = Math.Max(0, c.KnowNoneBlankMin), hi = Math.Max(lo, c.KnowNoneBlankMax);
            int h = Hash(p.Id, Seed(world), 8001), span = hi - lo + 1;
            int top = lo + h % span;                                   // üst sınır: kura(Min … Max)
            var shown = ShownAttrs(p);
            int n = Math.Min(Math.Min(shown.Length, 64), (h / span) % (top + 1));   // sayı: kura(0 … üst sınır) — aynı kura sayısının öteki basamağı (iki kura birbirinden bağımsız)
            if (n <= 0) return (0, long.MinValue);
            var best = t_blankBuf; if (best == null || best.Length < n) best = t_blankBuf = new long[Math.Max(16, n)];   // iş parçacığına özel tampon: çağrı başına bellek ayrılmaz
            int cnt = 0;
            foreach (var a in shown)
            {
                long key = BlankKey(world, p, a); int i;
                if (cnt < n) i = cnt++; else if (key < best[n - 1]) i = n - 1; else continue;
                while (i > 0 && best[i - 1] > key) { best[i] = best[i - 1]; i--; }
                best[i] = key;
            }
            return (cnt, best[cnt - 1]);
        }

        /// <summary>Nitelik çizgili mi, eşik verilmişken: oyuncuda gösterilen bir nitelik ve kurası eşiğin içinde.</summary>
        private static bool BlankOf(World world, Player p, Attr a, long cut)
        {
            if (BlankKey(world, p, a) > cut) return false;
            foreach (var x in ShownAttrs(p)) if (x == a) return true;
            return false;
        }

        /// <summary>Bu menajere nitelik "-" mi görünüyor (karar): yalnız NONE (scoutlanmamış) oyuncuda, hakkında hiç fikir olmayan nitelik — ekranda sayı ya da aralık yerine çizgi. CA yıldız aralığı
        /// bu niteliği gizlice POOR aralığıyla hesaplar — sarı yıldızlar alt ucundan, beyazlar üst ucundan (CaRangeOf). Scout oyuncuya ilk baktığında (none → poor) çizgi kalkar, nitelik aralığıyla görünür.</summary>
        public static bool AttrHidden(World world, Club viewer, Player p, Attr a)
        {
            if (p == null || AttrClass(world, viewer, p) != NoneClass) return false;
            var (n, cut) = BlankCut(world, p);
            return n > 0 && BlankOf(world, p, a, cut);
        }

        /// <summary>Bu menajere oyuncunun kaç niteliği "-" görünüyor (NONE değilse 0).</summary>
        public static int HiddenCount(World world, Club viewer, Player p) => p == null || AttrClass(world, viewer, p) != NoneClass ? 0 : BlankCut(world, p).count;

        /// <summary>Nitelik başına genişlik; 0 = kesin (tam tanınan oyuncu ya da sınıf 1'e düşen nitelik).</summary>
        public static int AttrWidth(World world, Club viewer, Player p, Attr a)
        {
            int cls = AttrClass(world, viewer, p, a);
            return cls <= 0 ? 0 : ClassWidth(Level(world, viewer, p), cls);
        }

        /// <summary>Nitelik aralığı (1–20): tam tanınıyorsa (v, v); değilse nitelik başına genişlik (bkz. AttrWidth(…, a)), gerçek değer içinde oyuncunun eğilimine göre deterministik konumda (herkese aynı — bkz. Lean, Below).
        /// Scout görüşüyle görünen oyuncuda (Viewed) aralık scoutun inandığı sayının çevresindedir (BelievedRange); tam raporda tek değer o sayıdır.</summary>
        public static (int low, int high) AttrRange(World world, Club viewer, Player p, Attr a)
        {
            bool viewed = Viewed(world, viewer, p, out int key, out double ok, out _);
            if (viewed && viewer.KnownPlayerIds.Contains(p.Id))                                   // tam rapor: scoutun inandığı sayı
            {
                int v = p.Attributes.Fm(a);
                if (p.Attributes[a] <= 0) return (v, v);
                int e = Math.Max(1, Math.Min(Attributes.FmMax, v + BeliefDev(world, viewer, p, a, key, ok))); return (e, e);
            }
            if (IsKnown(world, viewer, p)) { int v = p.Attributes.Fm(a); return (v, v); }
            int k = AttrClass(world, viewer, p); double lv = Level(world, viewer, p);
            return viewed ? BelievedRange(world, viewer, p, a, key, ok, k, lv) : AttrRangeOf(world, p, a, k, lv);
        }

        /// <summary>Nitelik aralığı (1–20), oyuncunun temel sınıfı ve seviye verilmişken — ekrandaki aralık (AttrRange) ile CA aralığı (CaRangeOf) aynı hesaptan çıkar.
        /// Gerçek değerin aralıktaki yeri <see cref="Below"/>: genişlikten bağımsız sabit bir oran — genişlik daralınca (bilgi derecesi, scout seviyesi) yeni aralık öncekinin içinde kalır.</summary>
        private static (int low, int high) AttrRangeOf(World world, Player p, Attr a, int baseClass, double level)
        {
            int v = p.Attributes.Fm(a);
            int cls = AttrClassOf(world, p, a, baseClass);
            int w = cls <= 0 ? 0 : ClassWidth(level, cls);
            if (w <= 0) return (v, v);
            int r = Below(world, p, a, w);
            int low = Math.Max(1, v - r), high = Math.Min(20, low + w);
            if (high - low < w) low = Math.Max(1, high - w);
            return (low, high);
        }

        /// <summary>OYUNCU EĞİLİMİ (karar): gerçek değerlerin aralıklarının neresinde durduğu, oyuncu başına gizli tek sayı [0, 1) — 0: gerçek değerler aralıkların ALT ucuna yakın (yıldızların
        /// beyaz kısmı boş çıkar), 1: ÜST ucuna yakın (beyaz yıldızlar gerçektir). Oyuncu + seed ile deterministik, herkese aynı; ekranda görünmez. Nitelikler bağımsız yerlerde olsaydı CA'da
        /// sapmalar birbirini götürür, gerçek CA aralığın ortasına yığılırdı (okunabilir); eğilimle gerçek CA aralığın her yerinde olabilir.</summary>
        private static double Lean(World world, Player p) => (Hash(p.Id, Seed(world), 7001) % 100000) / 100000.0;

        /// <summary>Gerçek değerin altında kalan basamak sayısı (0…w): oran × genişlik, en yakın tam sayıya. Oran = oyuncunun eğilimi + niteliğin kendi saçılması (±KnowAttrScatter; nitelik +
        /// oyuncu + seed), [0, 1]'e kırpılır. Oran genişliğe bağlı olmadığından w küçülünce alttaki ve üstteki pay birlikte küçülür (iç içe aralıklar).</summary>
        private static int Below(World world, Player p, Attr a, int w)
        {
            double sc = Math.Max(0, GameConfig.Current.KnowAttrScatter);
            double u = Lean(world, p) + ((Hash(p.Id, Seed(world), 7100 + (int)a) % 100000) / 100000.0 * 2 - 1) * sc;
            u = u < 0 ? 0 : u > 1 ? 1 : u;
            return Math.Max(0, Math.Min(w, (int)Math.Floor(u * w + 0.5)));
        }

        // ---- Değer ve maaş görünümü (başkasının oyuncusu: değer aralık; draft kapandıktan sonra maaş gizli) ----

        /// <summary>VALUE aralık mı görünüyor (karar): insan menajere başka kulübün ve serbest oyuncunun değeri her zaman aralıktır — tam tanınan (full, scouted) oyuncuda da. Tek değer: kendi oyuncularımız (A takımı + U21), DRAFT BOYUNCA
        /// scout listemizdekiler (<see cref="DraftListed"/> — o fiyattan imzalanır; liste dışından eklediğimiz oyuncunun değeri aralıktır) ve izleyicisiz / yapay zekâ.</summary>
        public static bool ValueIsRange(World world, Club viewer, Player p)
        {
            if (viewer == null || !viewer.IsHuman || p == null || p.Value <= 0 || DraftFreeAgent(world, p)) return false;
            if (p.ClubId.HasValue && p.ClubId.Value == viewer.Id) return false;
            return !(DraftPhase(world) && DraftListed(world, viewer, p));
        }

        /// <summary>DRAFT'TA BİLİNEN OYUNCU (karar: tek ortak Player Database): oyuncu draft'ın bilinen oyuncuları arasında mı (DraftSeatState.Offered — her koltukta aynı küme: bant A + DraftListOthers).
        /// İzleyici yoksa ya da yapay zekâysa true (kamu bilgisi).
        /// Draft boyunca bilgi ve fiyat buna bağlıdır: listedeki oyuncu kamu derecesiyle görünür (full / good / fair / poor) ve değeri tek rakamdır; liste dışındaki —
        /// arayarak ya da Player Database'ten bulunan — oyuncu NONE görünür ve değeri aralıktır (listeye alınsa da; GameSession.DraftFee: bütçede ve açık artırmada aralığın alt sınırı).</summary>
        public static bool DraftListed(World world, Club viewer, Player p)
        {
            if (viewer == null || !viewer.IsHuman || p == null) return true;
            var d = world?.Draft; int s = viewer?.Seat ?? -1;
            var st = d != null && d.Seats != null && s >= 0 && s < d.Seats.Length ? d.Seats[s] : null;
            return st != null && st.Offered.Contains(p.Id);
        }

        /// <summary>Değer aralığının bilgi basamakları — ayar dizilerinin (ValueRangeInfoMinPct / MaxPct / EdgePct) sırası: 0 none · 1 poor · 2 fair · 3 good.</summary>
        public const int ValueBands = 4;

        /// <summary>Bu menajerin oyuncudaki değer basamağı — INFO etiketinden (<see cref="InfoLabel"/>): none 0 · poor 1 · fair 2 · good 3; tam tanınan (full, scouted) oyuncu good gibidir.
        /// Draft boyunca hep 0: aralık görünen oyuncu liste dışıdır (NONE), aralığı herkese aynıdır ve bonservisi alt sınırıdır (GameSession.DraftFee).</summary>
        public static int ValueBand(World world, Club viewer, Player p)
        {
            if (viewer == null || p == null || DraftPhase(world)) return 0;
            switch (InfoLabel(world, viewer, p)) { case "none": return 0; case "poor": return 1; case "fair": return 2; default: return 3; }
        }

        /// <summary>VALUE (low, high): tek değerde low == high == p.Value. Aralık menajerin oyuncudaki bilgisine bağlıdır (<see cref="ValueBand"/>, <see cref="RangeOf(World, Player, int)"/>): bilgi arttıkça
        /// daralır ve gerçek değer ortaya yaklaşır. Uçlar okunaklı adıma yuvarlanır — alt aşağı, üst yukarı (RangeStep): "€4M - €5.8M".</summary>
        public static (long low, long high) ValueRange(World world, Club viewer, Player p)
        {
            if (p == null || DraftFreeAgent(world, p)) return (0, 0);   // draft'ta serbest oyuncu bonservissiz: €0
            if (!ValueIsRange(world, viewer, p)) return (p.Value, p.Value);
            return RangeOf(world, p, ValueBand(world, viewer, p));
        }

        /// <summary>Oyuncunun NONE basamağındaki değer aralığı, kime göründüğüne bakılmadan (herkese aynı). Draft'ta liste dışı oyuncunun bonservisi bunun alt sınırıdır (GameSession.DraftFee).</summary>
        public static (long low, long high) RangeOf(World world, Player p) => RangeOf(world, p, 0);

        /// <summary>Oyuncunun verilen bilgi basamağındaki (0 none · 1 poor · 2 fair · 3 good) değer aralığı. Basamağın genişliği değerin %ValueRangeInfoMinPct–%ValueRangeInfoMaxPct'i, gerçek değerin
        /// aralıktaki yeri kenarlardan en az %ValueRangeInfoEdgePct uzakta; iki kura (genişlik, yer) oyuncu + seed ile deterministik ve bütün basamaklarda aynıdır. Sonuç, none'dan o basamağa kadarki
        /// aralıkların kesişimidir: bilgi arttıkça aralık öncekinin içinde daralır, hiçbir ucu dışarı kaymaz; gerçek değer her basamakta içindedir. Değer değişince aralık onunla ölçeklenir.
        /// Toplam genişlik oyuncunun tavanını (<see cref="ValueCapOf"/>) aşmaz — pahalı oyuncuda yüzde genişlik tavana takılır.</summary>
        public static (long low, long high) RangeOf(World world, Player p, int band)
        {
            if (p == null) return (0, 0);
            var c = GameConfig.Current;
            double u1 = (Hash(p.Id, Seed(world), 211) % 10000) / 10000.0, u2 = (Hash(p.Id, Seed(world), 937) % 10000) / 10000.0;
            int top = Math.Max(0, Math.Min(ValueBands - 1, band));
            long cap = ValueCapOf(world, p);
            long lo = 0, hi = long.MaxValue;
            for (int b = 0; b <= top; b++)
            {
                var (l, h) = BandRange(c, p.Value, b, u1, u2, cap);
                lo = Math.Max(lo, l); hi = Math.Min(hi, h);
            }
            if (hi <= lo) hi = lo + RangeStep(lo);
            return (lo, hi);
        }

        /// <summary>Oyuncunun değer aralığı tavanı (€): aralığın toplam genişliği bunu aşmaz. ValueRangeCapMin–ValueRangeCapMax arasında, oyuncu + seed ile deterministik kura — bütün bilgi
        /// basamaklarında ve herkese aynı. 0 = tavan yok (ValueRangeCapMax ≤ 0).</summary>
        public static long ValueCapOf(World world, Player p)
        {
            var c = GameConfig.Current;
            if (p == null || c.ValueRangeCapMax <= 0) return 0;
            long min = Math.Max(0, Math.Min(c.ValueRangeCapMin, c.ValueRangeCapMax));
            double u = (Hash(p.Id, Seed(world), 5113) % 10000) / 10000.0;
            return min + (long)((c.ValueRangeCapMax - min) * u);
        }

        /// <summary>Tek basamağın aralığı (kesişimsiz): u1 genişliğin, u2 gerçek değerin aralıktaki yerinin kurası. Genişlik (€) tavanla (cap; 0 = yok) kırpılır — gerçek değerin aralıktaki yeri
        /// değişmez; yuvarlanan aralık tavanı geçerse üst uç içeri yuvarlanır: görünen genişlik tavanı aşmaz.</summary>
        private static (long low, long high) BandRange(GameConfig c, long value, int band, double u1, double u2, long cap)
        {
            double wMin = Math.Max(0, InfoPct(c.ValueRangeInfoMinPct, band)), wMax = Math.Max(wMin, InfoPct(c.ValueRangeInfoMaxPct, band));
            double edge = Math.Max(0, Math.Min(50, InfoPct(c.ValueRangeInfoEdgePct, band))) / 100.0;
            double pos = edge + (1 - 2 * edge) * u2;   // gerçek değerin aralıktaki yeri: 0 alt uç, 1 üst uç
            double v = value;
            double width = v * (wMin + (wMax - wMin) * u1) / 100.0;   // toplam genişlik, €
            if (cap > 0 && width > cap) width = cap;
            long lo = (long)Math.Floor(v - width * pos), hi = (long)Math.Ceiling(v + width * (1 - pos));
            long sLo = RangeStep(lo), sHi = RangeStep(hi);
            lo = Math.Max(sLo, lo / sLo * sLo); hi = (hi + sHi - 1) / sHi * sHi;
            if (cap > 0 && hi - lo > cap)
            {
                long h = lo + cap; long s = RangeStep(h); h = h / s * s;
                if (h > value) hi = h;   // üst uç içeri; gerçek değer içeride kalır
            }
            if (hi <= lo) hi = lo + sHi;
            return (lo, hi);
        }

        /// <summary>Basamağın ayarı; dizi kısaysa son değeri.</summary>
        private static double InfoPct(double[] a, int band) => a == null || a.Length == 0 ? 0 : a[Math.Min(band, a.Length - 1)];

        /// <summary>Aralık uçlarının adımı: &lt; €1M → €10K, &lt; €10M → €0,1M, &lt; €50M → €0,5M, üstü €1M (yuvarlama aralığı en çok iki adım, ≈ değerin %20'si kadar genişletir).</summary>
        public static long RangeStep(long v) => v < 1_000_000 ? 10_000 : v < 10_000_000 ? 100_000 : v < 50_000_000 ? 500_000 : 1_000_000;

        /// <summary>Sıralama ve FILTER için değer: menajerin gördüğü aralığın ortası (gerçek değer sızmasın; bilgi arttıkça gerçeğe yaklaşır); tek değerde değerin kendisi.</summary>
        public static long ValueEstimate(World world, Club viewer, Player p) { var (lo, hi) = ValueRange(world, viewer, p); return (lo + hi) / 2; }

        /// <summary>Maaş görünüyor mu: draft boyunca herkesinki (bütçe kuralı bonservis + ilk yıl maaşı), sonra yalnız kendi oyuncularımızınki — başkasının maaşı gizlidir, pazarlıkta öğrenilir.</summary>
        public static bool WageKnown(World world, Club viewer, Player p)
            => viewer == null || !viewer.IsHuman || p == null || DraftPhase(world) || (p.ClubId.HasValue && p.ClubId.Value == viewer.Id);

        private static int Seed(World world) => world?.Settings?.Seed ?? 0;

        private static int Hash(int a, int b, int c)
        {
            unchecked
            {
                uint h = 2166136261;
                h = (h ^ (uint)a) * 16777619; h = (h ^ (uint)b) * 16777619; h = (h ^ (uint)c) * 16777619;
                return (int)(h & 0x7fffffff);
            }
        }
    }
}
