using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
namespace SuperLig.Core.Sim.Matches
{
    /// <summary>Canlı ekran için bir adımın görüntüsü: oyuncu yerleri (metre; sahada olmayan −1), top ve topu tutan.</summary>
    public sealed class SimFrame
    {
        public double T; public float[] X, Y; public float BallX, BallY, BallZ; public int Holder = -1, Receiver = -1; public bool Kick, Dead;
        public byte[] Role;   // ayıklama: oyuncunun bu adımdaki savunma rolü (0 şekil · 1 ilk presçi · 2 ikinci presçi · 3 pas okuyucu · 4 markajcı · 5 alıcı · 6 kaleci baskısı · 7 kanattaki topa çıkan bek · 8 örtücü stoper · 9 toparlanma koşusu · 10 geçildiği sürücüyü peşinden kovalayan)
        public float[] TX, TY;   // maç kaydı: oyuncunun bu adımdaki hedef noktası (motor çerçevesi)
        public byte[] Flags;     // maç kaydı: bit0 sprint · bit1 topla sürüyor (Carrying) · bit2 topa / rakibe koşuyor (Chase) · bit3 hızlanma (Burst) · bit4 geçilmiş (Beaten)
        public byte BallState;   // 0 oyuncuda · 1 uçuşta · 2 boşta · 3 ölü
        public bool Lofted, IsShot, IsCross;
        /// <summary>Zaman geçirmenin fazlası: bu kare duran topun / kalecinin elinde tutmanın zaman geçirmeyle uzayan kısmında — ekran bu kareleri hızlı sarar (MatchPage; GameConfig.MatchWasteScreenSpeed): süre motorda yanar, izleyen beklemez.</summary>
        public bool Waste;
        /// <summary>Sahipsiz top bu adımda alındıysa alındığı andaki yeri (yuvarlanmanın vardığı nokta); alınmadıysa NaN. Bu karede BallX / BallY topu alanın önündeki yerdir — ekran (MatchScene) topu, oyuncu değene kadar
        /// bu noktaya doğru kendi yolunda çizer: iki kare arası düz çizilen top, oyuncu daha yanına gelmeden onun önüne doğru kıpırdıyordu (duran topta göze batar).</summary>
        public float FreeX = float.NaN, FreeY = float.NaN;
        public int DuelA = -1, DuelB = -1, Intercept = -1, Kicker = -1;   // bu adımda ikili mücadele (hücumcu, savunmacı) / pas kesen oyuncu / topa vuran (pas, orta, şut, uzaklaştırma) — ekranda vurgulanır   // Dead: top ölü (duran top bekleniyor / sevinç)   // Kick: bu adımda topa vuruldu (pas, orta, şut, uzaklaştırma)
    }

    /// <summary>Maç kaydı: topu tutanın bir kararı — saniye, oyuncu, seçilen tür (0 pas · 1 taşıma · 2 şut · 3 bekleme · 4 orta · 5 ara pas), hedef oyuncu, seçilenin faydası, seçeneklerin özeti.</summary>
    public sealed class SimDecision { public double T; public int Player, Kind, Target = -1; public double U; public string Options = ""; }

    /// <summary>
    /// Maç motoru 2 (§9.3): saniye adımlı 2D simülasyon. Saha 105×68 m, adım 0,5 sn, tamamen deterministik (seed + aynı komutlar → aynı maç).
    /// Her adımda: top (oyuncuda / uçuşta / boşta / ölü) → her oyuncunun davranış fonksiyonu hedef seçer (takım şekli + destek, boşa koşu, genişlik,
    /// ceza sahasına giriş; pres, örtme, adam alma, hat, kaleci) → hareket (Pace'ten azami hız, enerjiyle düşer) → topu tutanın karar fonksiyonu
    /// (pas / taşıma / şut / uzaklaştırma / bekleme; fayda = ilerleme × hat açıklığı × alıcı niteliği, softmax) → çözümler (pas yolunda kesme, kontrol,
    /// müdahale düellosu, faul/kart, hava topu, şut xG(uzaklık, açı, baskı) + bitirici − kaleci) → olaylar. Rapor biçimi (MatchReport, olaylar, zincir =
    /// kesintisiz sahiplik, puanlar, istatistik, komut kayıtları) eski motorla aynıdır. KeepFrames açıkken her adımın yerleri saklanır (canlı ekran).
    /// Stil ve mentalite davranış parametrelerine bağlıdır. Topsuz oyuncular diziliş genişliğini korur; destek noktaları
    /// geri / ileri / yan pas açılarına ayrılır, kısa süre tutulur. Hareket hızlanma, frenleme ve yerel ayrışmayla süreklidir.
    /// </summary>
    public sealed partial class MatchSim
    {
        public const double Dt = 0.5, L = 105, W = 68;
        private const double GoalY0 = 30.34, GoalY1 = 37.66;
        private const double DrawnPost = 5.3;   // ekrandaki saha görselinde kale 10,6 m geniş çizilidir (direkler orta çizgiden 5,3 m): dışarı giden ve direğe çarpan şutlar çizili direğe göre yönlenir — gerçek direğe (3,66 m) giden top ekranda kalenin içinden dönüyordu

        // =====================================================================
        // Durum
        // =====================================================================
        private sealed class PS
        {
            // Yalnız bu maçın savunma okuması. Maç kadrosu kurulunca sıfırlanır.
            public double ChanceHeat, LastChanceAt, MarkDanger;
            private int jobIndex = -1;
            public int Job
            {
                get
                {
                    if (jobIndex < 0 || Lineup.Pitch[jobIndex].Code != Slot)
                        jobIndex = Array.FindIndex(Lineup.Pitch, s => s.Code == Slot);
                    return jobIndex < 0 ? 0 : Own?.In.Tactic?.Roles[jobIndex] ?? 0;
                }
            }
            public PlayerRole Role => RolePlan.Role(Job);
            public int Intent => (int)RolePlan.Duty(Job) - 1;
            public Player P; public int Team; public string Slot; public int Row, Col; public byte DbgRole;
            /// <summary>Maçtaki nitelikler: kalite kontrastı açıkken oyuncunun kaydırılmış kopyası, kapalıyken kendi nitelikleri (MatchSim.QualityAttrs). Motor niteliği yalnız buradan ve Comp'tan okur.</summary>
            public Attributes A;
            /// <summary>Sahada mı / kaleci mi: değişince takımın sahadakiler listesi ve kaleci önbelleği yenilenir (TS.Pitch / TS.Gk — her erişimde süzme yerine; maç başına ~100 MB çöp üretiyordu).</summary>
            public bool OnPitch { get => _on; set { if (_on != value) { _on = value; Own?.Dirty(); } } }
            public bool Gk
            {
                get => _gk;
                set
                {
                    if (_gk == value) return;
                    _gk = value;
                    if (P != null) RefreshSpeed();
                    Own?.Dirty();
                }
            }
            public void RefreshSpeed()
            {
                double pace = P.Attributes.Fm(Attr.Pace);
                // Açık alandaki azami sürat. Kısa koşuda bu sınıra ulaşıp ulaşmamak ilk ivmeye bağlı.
                MaxSpeed = Gk ? 4.95 + 0.10 * pace : 5.5 + 3.1 * pace / 20.0;
            }
            private bool _on, _gk; public TS Own;
            public double JockeyMix, CoverMix; public bool CoverMode;   // CoverMode: yetişemeyen presçi örtme koşusunda (histerezisli: eşik titremesi yok); CoverMix: örtme hedefine yumuşak geçiş (0 → 1)                         // presçi: iç omuz (0) ↔ jokey noktası (1) karışımı, yumuşatılmış (yanal titreme olmasın)
            public bool LoneWide, WideAtt;                   // LoneWide: kanadında önünde kanat oyuncusu olmayan bek / kanat beki (genişliği o verir); WideAtt: kanat hücumcusu (kanat / kanat orta sahası ya da LoneWide bek) — sürüş ve kanat kuralları
            public double X, Y, TX, TY, HX, HY, VX, VY;      // yer, hedef, ev (takım bakışı), hız
            public double SVX, SVY;                          // yumuşatılmış hız (0,6 sn zaman sabiti): presçinin öngörüsü topu tutanın her adımdaki yön değişimini değil gidişatını izler
            public double FaceX, FaceY; // Birim gövde yönü, hız vektöründen bağımsız.
            public double SpaceX, SpaceY;
            public double KX, KY;                            // başlama vuruşu yeri (takım bakışı)
            public double X0, Y0; public PS BlockedBy;        // adım başındaki yer; bu adımda topu tutanın önünü gövdesiyle kesen rakip (ikili mücadele doğar) (uçuştaki topla kesişme ekranın gördüğü doğrusal yolda hesaplanır)
            public Fitness.MatchLoad Load;
            public double AgeTire = 1.0, AgeRisk = 1.0;   /* yaş yükü (Sim.Fitness): enerji kaybı ve sakatlık riski çarpanları (30 üstü yıl başına +%3 / +%8) */
            public double ReturnLoad, BackTire = 1.0, BackRisk = 1.0;
            // Yalnızca sahadayken yaşanan goller ve savunma görevinde geçen süre.
            public int GoalsFor, GoalsAgainst;
            public double DefensiveSeconds, ProtectionPoints;
            public int LastProtection = -1;
            public double MaxSpeed, Energy, Base, Fam, Noise, Form = 1.0, SharpTire = 1.0; public double[] Comp; public PlayerMatch Rec;   // SharpTire: maç formunun enerji kaybı çarpanı (MatchRatings.SharpnessTire)
            public double Burst = 1.0, PaceNoise = 1.0; public bool Pressing;   // Pressing: bu adımda birinci / ikinci presçi (enerji ×1,3: pres koşusu durup kalkmalı, takım topsuz daha çok çalışır)
            public double BurstUntil = -1e9, BurstCd = -1e9, FreeRunUntil = -1e9;   // sürücünün hızlanması (topu önüne atıp koşma): süresi ve bekleme; FreeRunUntil: önü açık serbest koşu (topu önüne atar, sürüş yavaşlaması kalkar)
            public double LastChallenge = -1e9;
            public double LastErrorAt = -1e9;
            public int ContactOpponent = -1;
            public double ContactAt = -1e9;
            public double FeintCd = -1e9;   // çalım (yön kırma) bekleme süresi
            public double GkReadFT0 = -1e9, GkReadUntil = -1e9, GkHoldY; public bool GkSweep, GkRush, GkClaim, GkHands; public double GkSweepEv = double.NaN, GkClaimEv = double.NaN, FlapUntil = -1e9, DownUntil = -1e9;   /* DownUntil: kaleci yumrukladığı / çeldiği şutun ardından yerde (ShotLanded): topu alamaz, ikinci şuta kalan süreye göre toparlanır */   // GkClaim: bu ortaya çıkıyor (karar orta başına bir kez — GkClaimEv); FlapUntil: havadan topu ıskaladı, bu ana kadar kale boş   // kaleci: son değerlendirdiği pasın çıkış anı, o pası okuyana kadarki an ve o sırada koruduğu yanal yer (kendi bakışı)
            public PS SpMark; public double SpX, SpY; public bool SpFixed, SpUp, SpPost, SpBack; public int SpZone = -1;   // duran top savunması (korner / yakın serbest vuruş — SetPieceMarks): tuttuğu rakip, rakibin yeri (genel koordinat; SpFixed: duran top yeri, değilse rakibin o anki yeri izlenir), ileride kalan, artan savunmacının bölge sırası
            public double RunOnUntil = -1e9, RoundCd = -1e9, RoundedUntil = -1e9;   // RunOnUntil: kale önünde topu alan karar gelene kadar hızını korur (yürümeye düşmez); RoundCd: kaleciyi çalımlama denemesi bekleme süresi; RoundedUntil: kaleciyi geçti — bu ana kadar atacağı şut boş kaleye
            public double ReqX, ReqY, ReqUntil = -1e9, ReqCd = -1e9;   // istek koşusu (pas almak için boşluğa koşu): hedef (genel koordinat), bitiş anı, oyuncunun bekleme süresi
            public double BlockedRunAt = -1e9;
            public double TouchX, TouchY, ControlUntil = -1e9;
            public double TapAt = -1e9, RollX, RollY, TapStride;
            public int TapSide;
            public PS PendingThird; // Kontrol tamamlanınca bir defa yeniden değerlendirilecek kısa pas.
            public double ShakeX, ShakeY, ShakeUntil = -1e9, ShakeCd = -1e9;   // markajdan sıyrılma: kısa süreli hedef (boşa açılma)   // Moved: bu adımda hareketi yapıldı (gövde engeli için yeri güncel mi)   // Burst: kısa süreli sprint deposu (0–1; sürekli sprintte boşalır, yavaşlar); PaceNoise: koşu temposu dalgalanması (0,80–1,15; 3 sn'de bir)
            public double NextDecision, TackleCd, BeatenUntil, FollowUntil = -1e9; public PS FollowOf; public bool Sprint; public int Idx; public int BeatN;   // Sadece gözlem ve maç analizi.
            public double React, NoiseX, NoiseY, Slack, DuelUntil; public bool Carrying, Chase, Committed, Idle, MustPass, Throwing; public double OutsideUntil = -1e9;   // Throwing: taç atışını yapacak (çizginin dışında durur, top elinde); OutsideUntil: bu ana kadar çizginin dışında kalabilir (atıştan sonra 1 sn'de içeri girer)   // MustPass: duran top vurucusu (taç, serbest vuruş, kale vuruşu) topu sürerek başlayamaz, pas vermek zorunda   // DuelUntil: ikili mücadele anı, ikisi de yerinde   // Idle: hedefine yakın, yerinde duruyor (1 m'de durur, 2,5 m'ye açılınca yürür)   // Committed: açık alana kararlı sürüş (rakip 1,5 m'ye gelmeden karar yenilenmez)   // Chase: bu adımda topa/rakibe koşuyor (varışta frenlemez)   // Carrying: son kararı taşıma/sürükleme (hedefe varınca yeni karar)   // şekil hedefine tepki süresi (sn), yavaş değişen kişisel sapma (m), savunma hattı payı (m)
            public int SupportHolder = -1, SupportRole; public double SupportX, SupportY, SupportUntil;
            public int FbRule, FbRulePrev; public double RawTX2, RawTY2, FbCommit;   // hücumda bekin hedefini son belirleyen kural (1 itiş · 2 bindirme · 3 içeriden koşu · 4 kanat gerisi · 5 kanat dışı), önceki adımdaki; bağlanılan ham hedef ve bağlanma süresi
            public bool FbNear = true, WgOut, HolderOut;   // bek kararlarında histerezis: topun yakın / uzak kanadı (orta ±5 m'de değişmez), kanat oyuncusu çizgide mi (20 m'de girer, 15 m'de çıkar), topu tutan çizgide mi
            public MatchPreparation Prep;
            public double RunDelay;   // Koşuya geç çıkış (s), topa sahiplik boyunca aynı kalır.
            public double PhaseDX, PhaseDY, RunErr;   // sahiplik boyunca sabit koşu zamanlaması hatası (m)
            public int ReceivedFrom = -1; public double ReceivedAt = -1e9; public double CarryM;   // bu sahiplikte topla koşulan metre
            public double HeavyTouch; // Başarılı ama zor kontrol. Yalnızca ilk saniyede okunur.
            public double RunUntil = -1e9, RunX, RunY;   // ver-kaç: pastan sonra ileri koşu (hedef, genel koordinat) ve bitiş anı
            public double AssistFromX = -1, AssistFromY; public int GainKind, LooseSrc;   // ölçüm: topu nasıl aldı (0 pas · 1 kendi takımının şutundan dönen · 2 orta / kafa sonrası boş top · 3 öteki boş top · 4 kapma)   // alınan pasın çıkış noktası (takım bakışı): kesme pası pozisyonu etiketi
            public double Mood, MoodBase, MoodW, Sens, MoodF = 1.0; public int MoodState; public List<(float t, sbyte s)> MoodLog;
            /// <summary>Enerji günlüğü (yalnız KeepFrames — canlı ekran): (motor saati, enerji); 5 sn'de bir ve her ani değişimde (sakatlık, devre arası). Motor ekranın önünde koşar: ekran enerjiyi gösterim saatine göre okur (EnergyAt).</summary>
            public List<(float t, float e)> EnergyLog;
            public double MoraleF = 1.0;   // moralin nitelik çarpanı: maç başında kademenin aralığından oyuncu başına kurayla (GameConfig.MoraleFactorMin … Max) — maç boyunca sabit
            public double Anger, Distract, LastTouch, AngerK;   // öfke 0–1 (faul yeme, sarı kart, geç yenen gol, yersiz azar; 10 dk'da söner; ≥ 0,5 Angry: faul ×1,5'e kadar), dalgınlık 0–1 (uzun süre topa dokunmama, 3+ fark rahatlığı, maç sonu; Concentration düşükse çabuk; ≥ 0,5 Distracted), son top dokunuşu; AngerK: Aggression'a göre öfke duyarlılığı (0,6–1,4)   // MoodF: Eff'teki anlık çarpan (her adım yenilenir)   // maç içi ruh hali −1…+1: olaylarla ve bağırışlarla değişir, 15 dk zaman sabitiyle moral tabanına (MoodBase) söner; LiveMoodFactor ruh hâlinin başlangıca göre değişimini kullanır, öfke ve dalgınlığı ayrıca uygular (MoodW 0,025–0,05: soğukkanlı oyuncu az etkilenir); Sens: bağırışa duyarlılık (0,8–1,2); MoodState/MoodLog: kartlardaki yüz, gösterim saatine göre (−3 … +3)
            public double DriftX, DriftY, DriftTX, DriftTY, Roam = 1.0;   // serbest hareket: şekil yerinden yavaş (≈ 8 sn) kişisel sapma (m) ve hedefi; Roam: oyuncunun gezme eğilimi (Flair / Work Rate, 0,7–1,3) — şekil hedefine eklenir, ısı haritası çizgi olmaz
        }
        private sealed class TS
        {
            public MatchTeamInput In; public int Index; public List<PS> All = new List<PS>(); public List<PS> Bench = new List<PS>();
            public MatchRatings.Dials D, BaseD; public int Missing;   /* BaseD: seçilen taktik. D: geçici kenar talimatı dahil. Missing: 11'den eksik oyuncu */ public double DayForm, Boost, Coord = 1.0; public int SubsLeft = 5, WindowsLeft = 3; public double WindowAt = -1e9;   /* değişiklik hakkı ve oyun içi duraklama hakkı (IFAB Kural 3: 5 değişiklik, 3 duraklama — devre arası sayılmaz); WindowAt: açık duraklamanın anı */ public TeamStats Stats; public double LastSubCheck = -1e9, LostAt = -1e9, LastSwitchAt = -1e9;   // Son uzun yanal hava topu. Baskı yokken hemen geri döndürmenin yararı daha düşük.
            public readonly Dictionary<int, int> PenRank = new Dictionary<int, int>();   // menajerin penaltı atışı sırası (oyuncu → sıra; MatchCmdShootoutOrder)
            public int Preset = -1;   // oynanan hazır taktik (kulübün yuvası; −1: yok / stil elle değiştirildi) — ApplyPreset, PresetOf
            public int FormMask = -1, FormIdx = -1;   // sahadaki yerlerin bit maskesi ve hazır dizilişin sırası (Lineup.Formations; −1: hazır dizilişlerin dışında bir şekil) — TrackTactics
            public long PendingInstr = -1; public double PendingInstrAt;   // maç içi talimat değişikliği: yerleşeceği an (3–5 dk sonra)   // LostAt: topun bu takımdan çıktığı an (geçiş gecikmesi)
            public LeadPlan AiLead;
            public readonly List<SeenPass> Seen = new List<SeenPass>(24);
            public SeenPass Concern;
            public double ReviewAfter;
            public int AiLastMargin;
            public double AiNext; public Mentality AiBaseMent; public int[] AiBaseInstr; public bool AiAllOut, AiMenDown, DelayBooked, AiHalfTalk; public int AiAttSubs, AiShouts; public List<string> AiHoles = new List<string>(); public double AiJit; public int AiShape; public bool AiStyleTried, AiManUp, AiManUpAsked, AiDownStyleAsked;   // AiDownStyleAsked: eksik kalınca stil kurası çekildi   // AiHoles: eksik kalınan (kırmızı kart, değişiksiz sakatlık) ve henüz karara bağlanmamış yerler; AiJit: bu maçta karar eşiklerinin sapması (dk); AiShape: diziliş hamlesi kararı verildi (1 geride · 2 önde); AiStyleTried: stil kurası çekildi; AiManUp: rakip eksikken baskı kararı   // DelayBooked: geciktirmeden sarı kart görüldü (maçta bir kez)   // yapay zekâ menajer (AiManage): sonraki karar anı, maç başı mentalite / talimatlar, uygulanmış paketler, hücum değişikliği sayısı
            public double ShoutAt = -1e9, ShoutCd;   // son bağırışın anı ve bekleme süresi (15–20 dk, motor kurası): ShoutAt + ShoutCd'den önce yeni bağırış dinlenmez; devre arası sıfırlar
            public double ShTempo, ShPress, ShRisk, ShLine, ShTackle, ShForward, ShFoulK, ShErrK; public double ShUntil = -1e9;   // bağırışın takım payları (düğmelere eklenir; faul / pas hatası katsayıları) ve bitişi — son 5 dk doğrusal söner (RefreshMenDials)
            public double ShFoul = 1.0, ShErr = 1.0;   // o anki (sönmüş) çarpanlar: faul olasılığı, pas hatası

            public double BerateAt = -1e9, BerateK;   // Berate'in gecikmeli tepkisi (10 dk sonra: kararlı oyuncu toparlanır, kararsızı daha da düşer) ve şiddeti
            /// <summary>Sahadakiler (All sırasıyla) — önbellek: bir oyuncunun OnPitch / Gk'si değişince yeniden kurulur (yeni liste: süren döngüler eski listeyi okur). Salt okunur kullanılır.</summary>
            public List<PS> Pitch { get { if (_pitch == null) { _pitch = new List<PS>(11); foreach (var p in All) if (p.OnPitch) _pitch.Add(p); } return _pitch; } }
            public int Men => Pitch.Count;
            public PS Gk { get { if (!_gkOk) { _gkP = null; foreach (var p in All) if (p.OnPitch && p.Gk) { _gkP = p; break; } _gkOk = true; } return _gkP; } }
            private List<PS> _pitch; private PS _gkP; private bool _gkOk;
            public void Dirty() { _pitch = null; _gkOk = false; }
            public int Passes, PassesOk, Crosses, GkPasses, GkLong; public double PossAcc; public double ReqCd = -1e9;   // ReqCd: takımın bir sonraki istek koşusu en erken bu anda başlar (aynı anda tek koşu)
            public PS ThirdRunner, ThirdLink; // kısa pası karşılayan oyuncu ve üçüncü oyuncunun bağlantısı
            public double ShapeShift, ShapeSide;   // topla beraber bütün takımın aniden sıçramasını önleyen blok merkezi
            public double BlockVar;   // savunma evresi blok yüksekliği sapması (±7 m, top kaybında çekilir): rakip kurulumuna karşı blok kimi evrede birkaç metre yukarıda basar, kiminde oturur — hat sabit bir çizgide (ısı haritasında duvar) dikilmez
            public double BallXS = L / 2;   // yumuşatılmış top x'i (takım bakışı; adımda en çok 3,5 m = 7 m/sn): topa göre kurulan şekil hedefleri (bek itişi, en çok geride kalma) uçan topla birlikte sıçramaz, koşuyla izlenebilir hızda kayar
            public int SupportFor = -1; public double SupportRefresh; public int SupportSide = 1;
            public PS Press1;   // önceki adımın ilk presçisi
            public bool Regrouping;   // savunma geçişi Regroup: top kaybından sonraki 2 sn rakip yarı sahasında — ilk presçi yalnız yavaşlatır (müdahale yok), ikinci presçi gelmez, herkes şekle koşar
            public List<PS> Gaps = new List<PS>();   // insan takımı: sakatlanıp çıkan, yeri doldurulmamış oyuncular (menajer boş yere yedek sokar: ApplySub(out = sakatın kimliği))
            public Dictionary<int, string> Holes = new Dictionary<int, string>();   // kalede duran oyuncu sakatlanıp çıkınca (Gaps) kaleye geçenin boşalttığı yer: o boşluğun yeri (oyuncu kimliği → yer kodu; HoleOf; doldurulunca da kalır)
            // Adım başına yeniden kullanılan tamponlar (Behave): her adımda yeni sözlük / liste / LINQ yerine temizlenip doldurulur — sıra ve sonuç aynı (kararlı sıralama), çöp yok (Unity Mono'nun GC'si
            // çok iş parçacıklı gün sonunda tıkanıyordu: 12 maçlık gün 12 sn)
            public readonly List<PS> ByDist = new List<PS>(11), Runners = new List<PS>(2), RunCand = new List<PS>(11); public readonly List<double> KeyBuf = new List<double>(11);
            public readonly Dictionary<PS, (double x, double y)> Antic = new Dictionary<PS, (double x, double y)>();
            public readonly List<(PS q, double cx, double cy)> AnticCand = new List<(PS q, double cx, double cy)>(11);
            public readonly List<(double x, double y)> SupportTargets = new List<(double x, double y)>(4);
            public readonly HashSet<PS> Marked = new HashSet<PS>(), ThreatSet = new HashSet<PS>();
            public readonly List<(double pri, PS o)> Threats = new List<(double pri, PS o)>(11), ThreatsSorted = new List<(double pri, PS o)>(11);
            public Dictionary<PS, PS> MarksNext = new Dictionary<PS, PS>();   // Marks ile çift tampon: yeni eşleme buna kurulur, sonra yer değiştirir
            public Dictionary<PS, PS> Marks = new Dictionary<PS, PS>();   // önceki adımın adam alma eşlemesi (yapışkan: adam tehdit olmaktan çıkana ya da uzaklaşana kadar aynı savunmacı): başkası belirgin biçimde (2,5 m) daha yakın olmadıkça değişmez — kovalayan adam sabit kovalar   // yan destek hangi yanda (ikinci bağlantı öbür yana açılır)
            public Dictionary<PS, int> Support = new Dictionary<PS, int>(), SupportSpare = new Dictionary<PS, int>(); public readonly List<PS> SupCand = new List<PS>(11);
        }
        private enum BallState { Held, Flight, Loose, Dead }
        private enum Restart { None, KickOff, GoalKick, Corner, ThrowIn, FreeKick, Penalty }
        private sealed class Ball
        {
            public BallState State = BallState.Dead; public double X = L / 2, Y = W / 2, Z, VX, VY; public PS Holder; public int LastTeam;
            public double CrossBend;
            public PS PressedBy; // Açık oyun pası çıktığında gerçekten baskı yapan rakip.
            public double FX0, FY0, FX1, FY1, FT0, FT1, PX, PY, VZ; /* VZ: boşta topun düşey hızı (sekme) */ public double RollDecel = 3.0; /* sahipsiz topun yerdeki yavaşlaması (m/sn²; top başına kura — GameConfig.MatchBallRollDecel) */ public bool Lofted, IsShot, IsCross, Chip, Switch, Central, Rushed, Throw; /* Throw: taç atışı — elden, alçak yay (tepe 1,6–3 m), ofsayt yok, kısa taçta (15 m altı) hava düellosu değil kontrol */ public HashSet<PS> Rolled = new HashSet<PS>(); public PS Receiver, Passer; public ShotOutcome Outcome; public ChanceType Chance; public PS Assist; public double DeliveryMul = 1; /* ortanın kalitesi: bu ortadan / kornerden vurulan kafanın xG çarpanı — korner tehlikesi, ters ayakla orta (Cross kurar, Xg okur) */ public byte FootTag; public PS FootTagBy; public double FootTagAt; /* ölçüm (Diag): bu vuruşun ayak sınıfı — 1 / 2 stoper kendi / ters tarafında pas, 3 / 4 kendi / ters ayakla açık oyun ortası (DbgFoot) */
        }

        private readonly World _world; private readonly GameConfig _c;
        /// <summary>Top hızı çarpanı (GameConfig.MatchBallSpeed; ≤ 0 → 1): bütün uçuşlar ve serbest top bu kat hızlı (aynı yol, süre / k).</summary>
        private double BallK => _c.MatchBallSpeed > 0 ? _c.MatchBallSpeed : 1.0;
        /// <summary>Pas okuma payı: top MatchBallSpeed kat hızlı gider, savunmacının bacağı aynı kalır — top ona varana kadar geçen sürenin (k − 1) × MatchBallRead katı kadar daha yol almış sayılır
        /// (1 = hızlanan topun savunmadan aldığı sürenin tamamı geri verilir: kesme geometrisi top hızı 1 iken neyse o; 0 = pay yok). Kesme denetimi (FlightResolve) ve pasçının hat tahmini aynı payı kullanır.</summary>
        private double ReadK => Math.Max(0, _c.MatchBallRead) * (BallK - 1);
        private Random _rng; private MatchReport _r; private TS[] _t; private readonly Ball _b = new Ball();
        private double _tm; private int _half1, _half2; private bool _halfTime;
        /// <summary>İlk dakikalar kuralı: bu maçta sakatlığın / kartın çıkabileceği ilk saniye (Begin'de çekilir) ve eşikten sonraki olasılık çarpanı (GameConfig.MatchEarlyBoost).</summary>
        private double _injuryFrom, _cardFrom, _injuryBoost = 1, _cardBoost = 1;
        /// <summary>Bekleyen ofsayt: pas anında hattın ötesinde yakalanan alıcı (pas oynanır; topla buluşunca düdük — OffsideCall), pas anındaki yeri (serbest vuruş noktası), hattın ötesindeki payı ve geçerlilik süresi.
        /// Başkası topu alınca, rakip dokununca (kesme, uzaklaştırma), top ölünce düşer.</summary>
        private readonly List<(PS player, double x, double y, double margin)> _offPositions =
            new List<(PS, double, double, double)>(11);
        private PS _offP; private double _offX, _offY, _offMargin;
        /// <summary>Geç bayrak: ofsayttaki oyuncu topu gol bölgesinde aldıysa bayrak hemen kalkmayabilir (LateRoll) — oyuncu topu alır ve atak sürer (_lateP, serbest vuruş noktası, pay, bitiş saati).
        /// Atak golle biterse top ağlara gider, sonra düdük: GOL İPTAL (_offGoal: iptal edilecek gol uçuşta / ağda; _offGoalAt: düdük saati). Top başka türlü ölürse ya da süre dolarsa ofsayt o zaman çalınır;
        /// rakip topu kaparsa oyun sürer.</summary>
        private bool _offGoal; private PS _lateP; private double _lateX, _lateY, _lateMargin, _lateUntil, _offGoalAt = -1;
        /// <summary>Kale vuruşunu kullanacak oyuncu (ExecuteRestart yazar): onun vuruşunda ofsayt aranmaz (kural: kale vuruşundan ofsayt olmaz). Vuruşla ya da top başkasına geçince düşer.</summary>
        private PS _gkKick;
        /// <summary>Ölçü: pas anında ofsaytta yakalanan alıcı sayısı (takım başına) — bir kısmı düdüğe dönmez (top ona ulaşmaz).</summary>
        public int[] OffsideFlagged { get; } = new int[2];
        public double InjuryFromSecond => _injuryFrom;
        public double CardFromSecond => _cardFrom;
        /// <summary>Devre arası: ikinci yarının başlama vuruşu bekleniyor. Devre arası bir SAHİPLİK SINIRIDIR (boş numara — kaydı yok): ilk yarı bitince sahiplik numarası bir artar; devre arasında verilen
        /// komutlar bu numarayla damgalanır ve ikinci yarı başlamadan uygulanır (canlı ekran motoru bu adımda bekletir, izleyenler menajerin bildirimini bekler, gün sonu tekrarı aynı adımda uygular).
        /// Bu aralıkta değişiklik / mevki komutu gelince başlama vuruşu dizilişi yeni kadroyla yeniden kurulur (HalfKickReshape): ikinci yarıya değişiklik yapılmış kadro çıkar.</summary>
        private bool _halfKick; private int _halfChain;
        /// <summary>UZATMA VE PENALTI ATIŞLARI: eleme kuralı (MatchTeamInput.Knockout — ev sahibinin girdisi; null = berabere biten maç berabere kalır), oynanan bölüm (0 ilk yarı · 1 ikinci yarı ·
        /// 2 uzatmanın ilk yarısı · 3 ikinci yarısı · 4 penaltı atışları), oyunun bittiği bölüm (_lastPlay), uzatma yarılarının süresi (sn, ek süreyle), uzatmanın ilk yarısının bitişi, son devre / ara
        /// düdüğünün anı (sonraki MatchSubHalfGrace saniyedeki değişiklik duraklama sayılmaz), uzatma arasının ve atışların sahiplik numarası (boş numara: o aranın komutları bununla damgalanır).</summary>
        private KnockoutRule _ko; private int _period, _lastPlay, _etLen1, _etLen2, _etChain, _penChain; private double _etEnd1, _breakAt = -1;
        // Penaltı atışlarının sahnesi (ShootoutStep): bölüm (0 kurulmadı · 1 atıcı noktaya yürür · 2 topu koyar, gerilir, bekler · 3 koşar ve vurur · 4 top yolda · 5 atış sonrası), bölümün başladığı an,
        // ilk atan takım, kale sağda mı (motor çerçevesi), atış sayısı / gol / sıradaki atıcının sırası (takım başına), takımların atıcı sırası (eşitlenmiş), atıcı, önceki atıcı, kaleci, atışın sonucu ve görüntüsü
        private int _soPhase, _soFirst, _soKick; private double _soAt, _soWait; private bool _soRight, _soGoal, _soMust;
        private readonly int[] _soTaken = new int[2], _soGoals = new int[2], _soNext = new int[2];
        private readonly List<PS>[] _soOrder = { new List<PS>(), new List<PS>() };
        private PS _soTaker, _soPrev, _soKeeper; private ShotOutcome _soOut; private double _soBx, _soBy, _soBz, _soKy, _soRunY, _soRunBack;
        private MatchChain _chain; private int _chainNo;
        private List<MatchCommandRecord> _cmds = new List<MatchCommandRecord>();
        private Restart _restart; private int _restartTeam; private double _restartX, _restartY, _restartAt; private PS _taker;
        // Penaltı kurulumu (BeginPenalty / PenaltyTick / PenaltyBehave): 0 düdük sonrası duraksama · 1 herkes yerine yürür, vurucu topa gelir · 2 vurucu gerilir · 3 işarette bekler · 4 koşup vurur
        private int _penState; private double _penHoldUntil, _penStateAt, _penGoAt, _penPause, _penRunUp; private PS _penTaker, _penFouler;
        private readonly List<(double x, double y, bool back)> _penSlots = new List<(double, double, bool)>(); private readonly List<bool> _penUsed = new List<bool>();   // ceza sahası çevresindeki yerler (genel koordinat) ve dolu mu
        private readonly Dictionary<PS, (double x, double y, bool slot)> _penPos = new Dictionary<PS, (double, double, bool)>();   // oyuncunun penaltıdaki yeri (slot: ceza sahası çevresinde; değilse geride emniyet / kontra yeri)
        private bool PenaltyPending => _restart == Restart.Penalty && _b.State == BallState.Dead && !_pendingKickOff;
        /// <summary>Ölçüm (stat): KORNER KAYNAĞI — top kale çizgisini geçtiği an sahipsizse Loose src (0 diğer, 1 kesilen orta, 2 hava düellosu, 4 / 5 varmayan pas, 6 bloktan sapan şut, 7 müdahale, 8–10 kurtarış / blok sekmesi,
        /// 11 kalecinin kornere çelmesi), uçuştaysa 14 (uzaklaştırma / pas), öteki 15. DbgCrossBlock: kesilen ortalar, ortacının kale çizgisine uzaklığına göre (0: < 6 m · 1: 6–12 · 2: 12–18 · 3: 18–25 · 4: 25+).</summary>
        public readonly long[] DbgCornerSrc = new long[16]; public readonly long[] DbgCrossBlock = new long[5];
        public readonly long[] DbgReq = new long[4];   // ölçüm (stat): 0 başlayan istek koşusu · 1 istek koşusundaki arkadaşa verilen pas · 2 başlayan ver-kaç koşusu · 3 ver-kaç koşusundaki arkadaşa verilen pas
        public readonly long[] DbgRestart = new long[8]; public readonly long[] DbgThrowSrc = new long[8];   // taç kaynağı (Loose src: 0 diğer, 1 kesme / orta bloğu, 2 hava düellosu, 4 alıcıya varmayan pas, 5 alıcısız uçuş (uzaklaştırma), 7 müdahale)   // duran top sayısı türe göre (Restart sırası: 1 başlama, 2 kale vuruşu, 3 korner, 4 taç, 5 serbest vuruş, 6 penaltı) — ölçüm (stat)
        private readonly List<PS> _throwMates = new List<PS>();   // taç atışında topa gelen iki arkadaş (biri çizgi boyunca ileride içeride, biri geride içeride); rakipleri onların kale tarafında 1,5 m'de durur
        private PS _scorer; private int _lastShotTeam = -1, _celebKind; private bool _pendingKickOff, _kick, _kickOffWalk; private double _turnoverAt = -1e9, _walkUntil; private bool _brkOn, _brkLive; private double _brkAt = -1e9, _brkX0;   /* KONTRA: _brkOn kontra sürüyor (BreakOn), _brkLive henüz sayılmadı (BreakWatch); kazanıldığı an ve yer */ private double _pressBrokenAt = -1e9, _pressBrokenFor; private int _pressBrokenTeam = -1;
        private readonly List<PS> _all = new List<PS>();

        /// <summary>Ölçüm sayaçları açık mı (konsol araçları: gol-dagilim, sezon). Kapalıyken motor paylaşılan sayaçlara hiç yazmaz — paralel gün sonunda iş parçacıkları aynı önbellek satırına yazıp birbirini yavaşlatıyordu.</summary>
        public static bool Diag;
        /// <summary>Son maçta topun oyunda olduğu süre (sn; ölü top dışı) — ölçüm için.</summary>
        public double InPlaySeconds { get; private set; }
        public readonly long[] DbgPathThrough = new long[2];   // ayıklama: topu tutanın gövdesinden geçen yolun omuz noktasına çekildiği savunmacı-adım (takım başına)
        public static long[] DbgDist = new long[24];   // ayıklama: şut uzaklığı dilimleri (0–6 · 6–11 · 11–16,5 · 16,5–20 · 20–25 · 25+ m) × (şut, gol, satır 0 şut, satır 2+ şut)
        /// <summary>Ayıklama (Diag): oyuncu başına sayaçlar — 0 şut · 1 pasla (asistli) · 2 boş toptan / asistsiz · 3 5 m+ sürüşten sonra · 4 alalı &lt; 1 sn · 5 bire bir · 6 duran top (penaltı / serbest vuruş / korner) · 7 ceza sahasında top alışı · 8 top alışı · 9 çalım denemesi · 10 çalım başarılı · 11 altıpas · 12 kesme pasına / bırakmaya geliş · 13 fren uygulanan şut seçeneği (4+ şut) · 14 ortadan kafa.</summary>
        public static System.Collections.Concurrent.ConcurrentDictionary<int, long[]> DbgPlayer = new System.Collections.Concurrent.ConcurrentDictionary<int, long[]>();
        private static void DbgP(PS p, int k) { var a = DbgPlayer.GetOrAdd(p.P.Id, _ => new long[16]); System.Threading.Interlocked.Increment(ref a[k]); }
        /// <summary>Ayıklama (Diag): pas kesmenin kaynağı — 0 gövdeye çarpan · 1 uzanarak (1,6 m) · 2 son uzanış · 3 varışta ayağına · 4 varışta en yakın rakip · 5 uzanma denemesi · 6 pası okuyanın denemesi · 7 pası okuyanın kestiği.</summary>
        public static long[] DbgIcpt = new long[8];
        /// <summary>Ölçüm (Diag): uçuşta kesilen topun, kesildiği andaki yeri ile kesen savunmacının görünen yeri arasındaki uzaklık — [0] kesme sayısı, [1] uzaklık toplamı (cm), [2] 3 m'den uzak, [3] 5 m'den uzak.</summary>
        public static long[] DbgCut = new long[4];
        public static long[] DbgFoot = new long[14];   // ayıklama — ayak: [0–1] stoper kendi tarafında pas / tamamlanan · [2–3] ters tarafta · [4–7] kendi ayağıyla açık oyun ortası: deneme / arkadaşa ulaşan / kafa vuruşu / xG×1000 · [8–11] ters ayakla · [12–13] stoperin aceleci pası: kendi / ters tarafta
        public static long DbgDriftOn, DbgDriftAll; public static long[] DbgShot = new long[16]; public static long[] DbgShot2 = new long[12]; public static long[] DbgWing = new long[64]; public static long[] DbgMood = new long[9]; /* DbgMood: 30 sn'de bir örneklenen ruh hali durumu (dizin = durum + 3; sezon aracı) */ private double _lastShotTm = -1e9, _lastCrossTm = -1e9; public static double[] DbgOne = new double[14];   // ölçüm (gol-dagilim): bire bir dökümü ve ofsayt kontrolleri   // ayıklama: serbest hareketin uygulandığı oyuncu-adım sayısı / tüm saha oyuncu-adımları
        public MatchReport Report => _r;
        public int Clock => (int)_tm;
        public double Time => _tm;
        public bool Done { get; private set; }
        /// <summary>Sıradaki sahipliğin numarası: canlı ekranın komutları bu numarayla kaydedilir ve o sahiplik BAŞLAYINCA uygulanır (canlı ve gün sonu tekrarı aynı anda → aynı sonuç).</summary>
        public int NextChain => _chainNo + 1;
        /// <summary>Şu an süren sahipliğin numarası (0 = henüz başlamadı).</summary>
        public int CurrentChain => _chainNo;
        public bool HalfTimeReached => _halfTime;
        /// <summary>Devre arası aralığı açık mı (ilk yarı bitti, ikinci yarının başlama vuruşu henüz yapılmadı): bu sırada verilen komut CurrentChain ile damgalanır ve hemen uygulanır.</summary>
        public bool HalfBreakPending => _halfKick;
        /// <summary>Devre arasının sahiplik numarası (boş numara; ilk yarı bitmediyse 0): ekranı ikinci yarıya geçen menajer en az bunu bildirir (izleyenler devre arasını onunla geçer).</summary>
        public int HalfChain => _halfChain;
        /// <summary>Oynanan bölüm: 0 ilk yarı · 1 ikinci yarı · 2 uzatmanın ilk yarısı · 3 ikinci yarısı · 4 penaltı atışları.</summary>
        public int Period => _period;
        public KnockoutRule Knockout => _ko;
        /// <summary>Uzatma arası (90 dakika bitti, uzatmanın başlama vuruşu henüz yapılmadı): canlı ekran devre arası gibi bekler; bu sırada verilen komut CurrentChain ile damgalanır (ExtraTimeChain).</summary>
        public bool ExtraTimeBreakPending => _period == 2 && _halfKick;
        public int ExtraTimeChain => _etChain;
        /// <summary>Penaltı atışları başladı, sahne henüz kurulmadı: canlı ekran atıcı sırası penceresini açar ve motoru bekletir; sıra komutları (GameSession.MatchCmdShootoutOrder) CurrentChain
        /// (ShootoutChain) ile damgalanır, kurulumdan önce uygulanır.</summary>
        public bool ShootoutPending => _period == 4 && _soPhase == 0;
        public int ShootoutChain => _penChain;
        public int SubsLeft(int team) => _t[team].SubsLeft;
        /// <summary>Kalan oyun içi değişiklik duraklaması (devre arası ve açık duraklama sayılmaz).</summary>
        public int SubWindowsLeft(int team) => _t[team].WindowsLeft;
        /// <summary>Şu an değişiklik yapılabilir mi: hak var ve (devre arası, açık duraklama ya da kalan duraklama).</summary>
        public bool CanSubNow(int team) => CanSub(_t[team]);
        /// <summary>Devre arası değişiklikleri duraklama saymaz: ikinci yarının ilk MatchSubHalfGrace saniyesinde yapılan değişiklik devre arası sayılır (menajerin devre arası komutu motorun önde koşması ve sahiplik sınırı yüzünden birkaç saniye sonra uygulanır).</summary>
        private bool HalfBreak => _breakAt >= 0 && _tm - _breakAt < _c.MatchSubHalfGrace;   // devre arası, uzatma arası ve uzatmanın devre arası
        /// <summary>Açık duraklama: son değişiklikten bu yana MatchSubWindowGap saniyeden az geçti — aynı duraklamada yapılan değişiklikler tek duraklama sayılır.</summary>
        private bool InWindow(TS t) => _tm - t.WindowAt <= _c.MatchSubWindowGap;
        private bool CanSub(TS t) => t.SubsLeft > 0 && (HalfBreak || InWindow(t) || t.WindowsLeft > 0);
        public MatchRatings.Dials Dials(int team) => _t[team].D;
        public (int passes, int ok) PassStats(int team) => (_t[team].Passes, _t[team].PassesOk);
        // Sadece yerel simülasyon ölçümü. Rapor, ağ paketi ve kayıt biçimleri sabit kalır.
        private readonly (double sum, int measured, int missing)[] _onTarget = new (double, int, int)[2];
        public (double sum, int measured, int missing) TargetStats(int team) => _onTarget[team];
        /// <summary>Takımın yürürlükteki taktiği (stil, mentalite, yerleşmiş talimatlar) ve henüz yerleşmemiş talimat paketi (−1: yok).</summary>
        public Tactic TacticOf(int team) => _t[team].In.Tactic;
        /// <summary>Takımın oynadığı hazır taktik (kulübün yuvası 0–2; −1: hazır taktik yok ya da stil maç içinde elle değiştirildi).</summary>
        public int PresetOf(int team) => _t[team].Preset;
        /// <summary>Takımın şu an oynadığı dizilişin sırası (Lineup.Formations; insan kulübünde ardından kayıtlı özel dizilişleri; −1: ikisinden de olmayan şekil). TrackTactics her adımda günceller.</summary>
        public int FormationOf(int team) => _t[team].FormIdx;
        /// <summary>Hazır taktiğin maçtaki hâli (stil, mentalite, aşinalık, talimatlar; kurulmamış / yok: null) — maç içi taktik penceresi.</summary>
        public Tactic PresetTactic(int team, int slot) { var ps = _t[team].In.Presets; return ps != null && slot >= 0 && slot < ps.Length ? ps[slot] : null; }
        public long PendingInstructions(int team) => _t[team].PendingInstr;
        public (int crosses, int longBalls, int gkPasses, int gkLong) PlayStats(int team) => (_t[team].Crosses, _t[team].Stats.LongBalls, _t[team].GkPasses, _t[team].GkLong);
        public IEnumerable<LivePlayer> Live(int team) => _t[team].All.Select(p => new LivePlayer { PlayerId = p.P.Id, Slot = p.Slot, OnPitch = p.OnPitch, Gk = p.Gk, Used = p.Rec.OnSecond >= 0, Row = p.Row, Energy = p.Energy, Rec = p.Rec, Mood = p.MoodState });
        /// <summary>
        /// Skor satırının altına yazılan olaylar (LATEST SCORES), zaman sırasıyla ve <paramref name="reveal"/> saniyesine kadar (o maçı izleyen menajerin ekranında olmuş olanlar):
        /// gol · penaltıdan gol (maç kaydındaki MatchGoal.Penalty ile aynı kural) · kaçan penaltı (kurtarılan, direkten dönen ya da dışarı giden — vuran oyuncu) · kırmızı kart (ikinci sarıdan da) ·
        /// sakatlanıp çıkan. Sakatlanıp çıkan = sakatlık ANINDA sahadan
        /// çıkan oyuncu: orta / ağır sakat (devam edemez — yerine oyuncu girsin girmesin) ve hafif sakatlıkta yerine kimse giremeden çıkan. Hafif sakatlıkta oyuncu değişikliğiyle
        /// çıkan YAZILMAZ — ne yapay zekânın o anda yaptığı değişiklik ne de oynamayı sürdüren oyuncunun sonradan oyundan alınması (o bir sakatlık çıkışı değil, oyuncu değişikliğidir).
        /// </summary>
        public List<ScoreItem> ScoreItems(double reveal = double.MaxValue)
        {
            var items = new List<ScoreItem>();
            foreach (var ev in _r.Events)
            {
                if (ev.Second > reveal) break;   // olaylar zaman sırasıyla eklenir
                if (ev.Type == MatchEventType.Goal) items.Add(new ScoreItem { Second = ev.Second, Team = ev.Team, PlayerId = ev.PlayerId, Minute = ev.MinuteText, Kind = ev.Chance == ChanceType.Penalty ? ScoreItemKind.PenaltyGoal : ScoreItemKind.Goal });
                else if (ev.Type == MatchEventType.Chance && ev.Chance == ChanceType.Penalty && ev.Outcome != ShotOutcome.Goal && ev.PlayerId >= 0) items.Add(new ScoreItem { Second = ev.Second, Team = ev.Team, PlayerId = ev.PlayerId, Minute = ev.MinuteText, Kind = ScoreItemKind.PenaltyMissed });
                else if (ev.Type == MatchEventType.RedCard && ev.PlayerId >= 0) items.Add(new ScoreItem { Second = ev.Second, Team = ev.Team, PlayerId = ev.PlayerId, Minute = ev.MinuteText, Kind = ScoreItemKind.RedCard });
                else if (ev.Type == MatchEventType.Injury && ev.PlayerId >= 0 && (ev.Team == 0 || ev.Team == 1))
                {
                    PlayerMatch rec = null; foreach (var p in _t[ev.Team].All) if (p.P.Id == ev.PlayerId) { rec = p.Rec; break; }
                    if (rec == null || rec.Red || rec.OffSecond != ev.Second) continue;   // o anda çıkmadı: oynamayı sürdürdü (sonradan oyundan alınsa da yazılmaz)
                    bool light = rec.Injury == null || rec.Injury.Value <= InjurySeverity.Light, subbed = false;   // çıktığı sakatlığın derecesi (oyuncu çıktıktan sonra yeniden sakatlanamaz: kayıttaki son derece odur)
                    if (light) foreach (var x in _r.Events) if (x.Type == MatchEventType.Substitution && x.Second == ev.Second && x.Team == ev.Team && x.OtherId == ev.PlayerId) { subbed = true; break; }
                    if (light && subbed) continue;   // hafif sakat, yerine oyuncu girdi: oyuncu değişikliği
                    items.Add(new ScoreItem { Second = ev.Second, Team = ev.Team, PlayerId = ev.PlayerId, Minute = ev.MinuteText, Kind = ScoreItemKind.InjuredOff });
                }
            }
            return items;
        }
        /// <summary>İnsan takımının doldurulmamış boşlukları (sakatlanıp çıkan oyuncu, yeri): menajer yedeği bu oyuncunun "yerine" sokar — ApplySub(team, sakatın kimliği, yedek).</summary>
        public IEnumerable<(int playerId, string slot, bool gk)> Gaps(int team)
        {
            var t = _t[team];
            return t.Gaps.Select(g => (g.P.Id, HoleOf(t, g), g.Gk));   // kalede duran sakatlandıysa boş yer kaleye geçenin eski yeridir
        }
        /// <summary>Boşluğun yeri: kalede duran oyuncu çıktıysa kaleye geçenin boşalttığı yer (Holes), değilse çıkanın yeri. Gaps bunu bildirir, FillGap yedeği buraya koyar.</summary>
        private static string HoleOf(TS t, PS g) => t.Holes.TryGetValue(g.P.Id, out var h) ? h : g.Slot;
        /// <summary>Kalede duranı sakatlanıp çıkanların boşluk yerleri (oyuncu kimliği → yer; doldurulduktan sonra da kalır — ekran bekleyen değişikliği gösterim saatine kadar bununla yerleştirir).</summary>
        public IReadOnlyDictionary<int, string> HolesOf(int team) => _t[team].Holes;
        /// <summary>Kadro durumu GÖSTERİM saatine göre: motor ekranın önünde koşar (sonraki haylaytı bulmak için dakikalarca ilerleyebilir); sahada olan / çıkan / giren t anına göre verilir ki ekran 75. dakikada "off 79'" göstermesin.</summary>
        public IEnumerable<LivePlayer> LiveAt(int team, double t) => _t[team].All.Select(p =>
        {
            bool used = p.Rec.OnSecond >= 0 && p.Rec.OnSecond <= t;
            bool on = used && (p.Rec.OffSecond < 0 || p.Rec.OffSecond > t);
            return new LivePlayer { PlayerId = p.P.Id, Slot = p.Slot, OnPitch = on, Gk = p.Gk, Used = used, Row = p.Row, Energy = EnergyAt(p, t), Rec = p.Rec, Mood = MoodAt(p, t) };
        });

        /// <summary>Canlı ekran: açıkken her adımın yerleri saklanır (yalnızca izlenen maçta).</summary>
        public bool KeepFrames { get; set; }
        public List<SimFrame> Frames { get; } = new List<SimFrame>();
        /// <summary>Maç kaydı (KeepFrames açıkken): topu tutanın her kararı.</summary>
        public List<SimDecision> Decisions { get; } = new List<SimDecision>();
        /// <summary>Canlı istatistik (KeepFrames açıkken): pas denemeleri (ok=false, vuruş anı) ve tamamlanan paslar (ok=true, varış anı) — ekran saatine kadar sayılır (motor 25 sn önde koşar).</summary>
        public List<(float t, byte team, bool ok)> PassLog { get; } = new List<(float, byte, bool)>();
        public IReadOnlyList<int> FrameIds => _all.Select(p => p.P.Id).ToList();
        /// <summary>t anından sonraki ilk karenin dizini (yoksa Frames.Count).</summary>
        public int FrameIndexAfter(double t)
        {
            int lo = 0, hi = Frames.Count;
            while (lo < hi) { int mid = (lo + hi) / 2; if (Frames[mid].T <= t) lo = mid + 1; else hi = mid; }
            return lo;
        }
        /// <summary>t anındaki ve bir sonraki kare (ara değerleme için); yoksa null.</summary>
        public SimFrame FrameAt(double t, out SimFrame next)
        {
            next = null; if (Frames.Count == 0) return null;
            int lo = 0, hi = Frames.Count - 1;
            while (lo < hi) { int mid = (lo + hi + 1) / 2; if (Frames[mid].T <= t) lo = mid; else hi = mid - 1; }
            if (lo + 1 < Frames.Count) next = Frames[lo + 1];
            return Frames[lo];
        }

        public MatchSim(World world) { _world = world; _c = GameConfig.Current; }

        /// <summary>Maç seed'i: dünya seed'i + maç tuzu + tarih + kulüpler + yarışma + tur (eski motorla aynı).</summary>
        public static int SeedFor(World world, Match m) => unchecked(world.Settings.Seed * 1_000_003 + world.MatchSalt * 48271 + (int)(m.Date.Ticks / TimeSpan.TicksPerDay) * 7919 + m.HomeClubId * 131 + m.AwayClubId * 17 + (int)m.Competition * 3 + m.Round);

        public MatchReport Play(MatchTeamInput home, MatchTeamInput away, int seed, IEnumerable<MatchCommandRecord> commands = null)
        {
            Begin(home, away, seed, commands);
            while (Step()) { }
            return _r;
        }

        public void Begin(MatchTeamInput home, MatchTeamInput away, int seed, IEnumerable<MatchCommandRecord> commands = null)
        {
            // Gün sonu aynı motoru birçok maçta kullanır: hiçbir hareket/top durumu önceki maçtan taşınmasın.
            Array.Clear(_onTarget, 0, _onTarget.Length);
            PassLog.Clear(); Decisions.Clear();
            Frames.Clear(); _deadPath.Clear(); Breaks.Clear(); _brkOn = _brkLive = false; _brkAt = -1e9; _turnoverAt = _looseSince = -1e9; _pressBrokenAt = -1e9; _pressBrokenTeam = -1; PressBreaks[0] = PressBreaks[1] = 0; _lastShotTm = _lastCrossTm = -1e9; _lastGoalTm = -1e9; _goalGap = 0;
            _pendingKickOff = _kick = _kickOffWalk = false; _scorer = _taker = null; _lastShotTeam = -1; _moodTick = 0; _lastGoalTeam = -1; _energyLogAt = 0;
            _restart = Restart.None; _restartAt = _restartX = _restartY = 0; _restartTeam = _celebKind = 0; _wall.Clear();
            _penState = 0; _penHoldUntil = _penStateAt = _penGoAt = _penPause = _penRunUp = 0; _penTaker = _penFouler = null; _penSlots.Clear(); _penUsed.Clear(); _penPos.Clear();
            _b.State = BallState.Dead; _b.X = L / 2; _b.Y = W / 2; _b.Z = _b.VX = _b.VY = 0;
            _b.Holder = _b.Receiver = _b.Passer = _b.Assist = null; _b.Rolled.Clear();
            _b.Lofted = _b.Chip = _b.IsShot = _b.IsCross = false;
            _rng = new Random(seed); _matchSeed = seed;
            // yapay zekâ menajerin kura zarı (ayrı akış: karar kurası oyunun zar sırasını kaydırmaz). Seed karıştırılır: System.Random yakın seed'lerde ilk çekilişleri birbirine bağlı verir
            // (ardışık maç seed'lerinde üçüncü çekiliş üç değere yığılıyordu — aynı günün maçlarında menajerler aynı kararı veriyordu); karıştırılmış seed'de çekilişler bağımsızdır
            uint aiSeed = unchecked((uint)seed); aiSeed ^= aiSeed >> 16; aiSeed *= 0x85ebca6b; aiSeed ^= aiSeed >> 13; aiSeed *= 0xc2b2ae35; aiSeed ^= aiSeed >> 16;
            _aiRng = new Random(unchecked((int)(aiSeed ^ 0x5EED5EEDu)));
            _r = new MatchReport { Seed = seed, HomeName = home.Name ?? home.Club?.Name ?? "Home", AwayName = away.Name ?? away.Club?.Name ?? "Away" };
            SetQualityMean(home, away);   // kalite kontrastının ortalaması (zar çekmez)
            _t = new[] { Build(home, 0), Build(away, 1) };
            foreach (var t in _t) t.AiJit = (_aiRng.NextDouble() * 2 - 1) * _c.AiJitterMinutes;   // karar eşikleri her maçta birkaç dakika oynar (iki takım için de çekilir: zar sırası insan / yapay zekâ ayrımına bağlı kalmaz)
            _all.Clear(); foreach (var t in _t) foreach (var p in t.All) { p.Idx = _all.Count; _all.Add(p); }
            var loads = Fitness.RecentLoads(_world, _world.Calendar.Today, new HashSet<int>(_all.Select(p => p.P.Id)));
            foreach (var p in _all)
            {
                loads.TryGetValue(p.P.Id, out p.Load);
                p.ReturnLoad = p.Load.ReturnLoad(p.P);
                var club = p.Own.In.Club;
                double readiness = TeamTraining.Readiness(p.P, _world.Calendar.Today, _world.Calendar.DayIndex, p.ReturnLoad, club?.IsHuman == true);
                if (club != null && club.YouthPlayerIds.Contains(p.P.Id)) readiness = 0;
                p.Prep = new MatchPreparation(p.Own.In.Training, readiness, p.Gk || p.P.IsGoalkeeper, p.P);
                if (p.ReturnLoad <= 0) continue;
                long salt = MoraleModel.Salt(_matchSeed, p.P.Id, p.Team);
                double Gradual(double[] range, int key)
                {
                    double factor = Fitness.Between(range, MoraleModel.Unit(MoraleModel.Salt(salt, key)));
                    return 1 + Math.Max(0, factor - 1) * p.ReturnLoad;
                }
                p.BackTire = Gradual(_c.InjuryReturnFatigue, 3);
                p.BackRisk = Gradual(_c.InjuryReturnRisk, 4);
            }
            for (int ui = 0; ui < 2; ui++) _r.Usage[ui].EnsureForms(Lineup.Formations.Length + (_t[ui].In.Fam?.Customs.Count ?? 0));   // kulübün kayıtlı özel dizilişlerine de süre yeri
            TrackTactics(false);   // başlangıç dizilişi; insan kulübünde birleşik aşinalık motorun kurduğu kadroya göre (girdi: MatchTeamInput.Fam)
            _tm = 0; _chainNo = 0; Done = false; _halfTime = false; _halfKick = false; _halfChain = 0; _chain = null; InPlaySeconds = 0; _wasteDebt = 0; _wasteFrom = _wasteUntil = -1;
            _cmds = commands?.OrderBy(c => c.Chain).ToList() ?? new List<MatchCommandRecord>();
            _half1 = 45 * 60 + 60 * (1 + _rng.Next(3)); _half2 = 45 * 60 + 60 * (2 + _rng.Next(5));
            // İlk dakikalar: sakatlık ve kart bu maçın eşiğinden önce çıkmaz (eşik maç başına rastgele — GameConfig.MatchInjuryFrom* / MatchCardFrom* dakika; canlı ekran ve gün sonu tekrarı aynı kurayı çeker).
            // Eşikten sonraki sakatlık ve kart olasılığı GameConfig.MatchEarlyBoost ile çarpılır (1,12: ilk dakikalarda çıkmayanların bir kısmı geri konur — maç başı toplam az düşer; eşik yoksa çarpan da yok).
            ClearOffside(); _lateP = null; _offGoal = false; _offGoalAt = -1; _gkKick = null; OffsideFlagged[0] = OffsideFlagged[1] = 0;
            _injuryFrom = 60 * (_c.MatchInjuryFromMin + _rng.NextDouble() * Math.Max(0, _c.MatchInjuryFromMax - _c.MatchInjuryFromMin));
            _cardFrom = 60 * (_c.MatchCardFromMin + _rng.NextDouble() * Math.Max(0, _c.MatchCardFromMax - _c.MatchCardFromMin));
            _injuryBoost = _injuryFrom > 0 ? _c.MatchEarlyBoost : 1.0; _cardBoost = _cardFrom > 0 ? _c.MatchEarlyBoost : 1.0;
            _r.FirstHalfSeconds = _half1; _r.TotalSeconds = _half1 + _half2;
            _derby = !home.Friendly && MoraleModel.IsDerby(home.Club, away.Club);
            _ko = home.Knockout; _period = _lastPlay = 0; _etLen1 = _etLen2 = _etChain = _penChain = 0; _etEnd1 = 0; _breakAt = -1;
            _soPhase = _soFirst = _soKick = 0; _soAt = _soWait = 0; _soTaker = _soPrev = _soKeeper = null; for (int i = 0; i < 2; i++) { _soTaken[i] = _soGoals[i] = _soNext[i] = 0; _soOrder[i].Clear(); }
            Emit(MatchEventType.KickOff, 0, text: $"Kick-off: {_r.HomeName} v {_r.AwayName}");
            SetKickOff(0);
            Record();
        }

        /// <summary>Bir adım (0,5 sn). Maç bitince false.</summary>
        public bool Step()
        {
            if (_r == null || Done) return false;
            _kick = false;
            // kayıtlı komutlar (gün sonu tekrarı): kaydedildiği sahiplik başlayınca — canlı ekran da aynı koşulla uygular (MatchPage.ApplyNewCommands), yoksa tekrar canlıdan sapardı
            while (_cmds.Count > 0 && _cmds[0].Chain <= _chainNo)
            {
                var c = _cmds[0]; _cmds.RemoveAt(0);
                int team = _t[0].In.Club != null && _t[0].In.Club.Id == c.ClubId ? 0 : _t[1].In.Club != null && _t[1].In.Club.Id == c.ClubId ? 1 : -1;
                if (team < 0) continue;
                if (c.Kind == 0) ApplySub(team, c.A, c.B, out _); else if (c.Kind == 7) ApplyWithdraw(team, c.A, out _); else if (c.Kind == 2) ApplyInstructions(team, c.A, c.B); else if (c.Kind == 3) ApplyMove(team, c.A, c.B < Lineup.Pitch.Length ? Lineup.Pitch[c.B].Code : null); else if (c.Kind == 4) ApplyShout(team, (Shout)c.A); else if (c.Kind == 5) ApplyTakeover(team); else if (c.Kind == 6) ApplyPreset(team, c.A); else if (c.Kind == 1) ApplyTactic(team, (TacticStyle)c.A, (Mentality)c.B); else if (c.Kind == 8) ApplyShootoutOrder(team, c.A, c.B);   // türler: GameSession.MatchCmd*
            }
            if (_period == 4) { _tm += Dt; ShootoutStep(); Record(); return !Done; }   // penaltı atışları: oyun yok — sahne atış atış kurulur
            foreach (var t in _t) if (t.Men > 0 && t.Gk == null) ReplaceKeeper(t);   // komutlardan sonra kale boş kaldıysa (kaleci sahaya alındı, yerine kimse geçmedi) biri kaleye geçer
            // Skor değiştiyse AI'ın önce yeni kararı vermesini bekle. İnsan emri
            // skor ne olursa olsun ilk belirlenen zamanda sahaya ulaşır.
            foreach (var t in _t)
                if (t.PendingInstr >= 0 && _tm >= t.PendingInstrAt &&
                    (t.In.Human || t.AiLastMargin == ScoreMargin(t.Index))) SettleInstructions(t);
            TrackTactics(true);   // oynanan diziliş / stil / mentalite süreleri; diziliş değiştiyse insan kulübünün birleşik aşinalığı yeniden
            _tm += Dt;
            MoodTick();
            // Uzatma tabelası (dördüncü hakem): 45. / 90. dakikadan MatchAddedBoardLead dakika önce o anki uzatma, tam dakikaya aşağı yuvarlı (en az uzatma; sonradan oyalanmayla uzayabilir) — zar çekmez
            double boardAt = 45 * 60 - 60 * _c.MatchAddedBoardLead;
            if (_period == 0 && _r.AddedFirst == 0 && _tm >= boardAt) _r.AddedFirst = Math.Max(1, (_half1 - 45 * 60) / 60);
            double etHalf = 60 * Math.Max(1, _c.ExtraTimeHalfMinutes), etBoardAt = etHalf - 60 * _c.MatchAddedBoardLead;   // uzatmanın yarıları: tabela yarının sonundan aynı süre önce
            if (_period == 2 && _r.AddedEt1 == 0 && _tm >= _r.EtStartSeconds + etBoardAt) _r.AddedEt1 = Math.Max(1, (int)(_etEnd1 - _r.EtStartSeconds - etHalf) / 60);
            if (_period == 3 && _r.AddedEt2 == 0 && _tm >= _r.EtHalfSeconds + etBoardAt) _r.AddedEt2 = Math.Max(1, (int)(_r.TotalSeconds - _r.EtHalfSeconds - etHalf) / 60);
            if (_period == 1 && _r.AddedSecond == 0 && _tm >= _r.FirstHalfSeconds + boardAt) _r.AddedSecond = Math.Max(1, (_r.TotalSeconds - _r.FirstHalfSeconds - 45 * 60) / 60);
            bool shotFlying = _b.State == BallState.Flight && _b.IsShot || PenaltyPending;   // verilmiş penaltı kullanılmadan devre / maç bitmez (kurulum ≈ 15 sn sürer): süre penaltı vuruluncaya kadar uzar
            if (_period == 0 && _tm >= _half1 && !shotFlying)
            {
                _halfTime = true; _r.FirstHalfSeconds = (int)_tm; _r.TotalSeconds = (int)_tm + _half2;
                Emit(MatchEventType.HalfTime, -1, text: $"Half-time: {_r.HomeName} {_r.HomeGoals}-{_r.AwayGoals} {_r.AwayName}");
                _period = 1; _breakAt = _r.FirstHalfSeconds;
                foreach (var t in _t)
                {
                    foreach (var p in t.Pitch)
                    {
                        p.Energy = Fitness.HalfTimeEnergy(p.P, p.Base, p.Energy, p.Rec.Injury.HasValue);
                        p.Burst = 1;
                        LogEnergy(p);
                    }
                    t.ShoutAt = -1e9;
                }   // devre arası: bağırış sayacı sıfırlanır (soyunma odasında yeniden konuşulur)
                EndChain();
                _halfChain = ++_chainNo; _halfKick = true;   // devre arası: boş sahiplik numarası (komut sınırı) — devre arası komutları bu numarayla, ikinci yarı başlamadan
                SetKickOff(1);
                _b.X = L / 2; _b.Y = W / 2; _deadPath.Clear();   // top santra noktasında bekler (ilk yarının bittiği yerden taşınmaz)
            }
            if (_period == 2 && _tm >= _etEnd1 && !shotFlying) EtHalfTime();   // uzatmanın devre arası (bekleme yok: takımlar yer değiştirir, deplasman başlar)
            if ((_period == 1 || _period == 3) && _tm >= _r.TotalSeconds && !shotFlying)
            {
                // Süre dolarken havada olan şutun bitmesini beklediysek saati geri sarma.
                _r.TotalSeconds = (int)Math.Ceiling(_tm); _tm = _r.TotalSeconds; EndChain();
                if (_ko != null && Level())
                {   // eleme berabere bitti (rövanşta iki maçın toplamı): 90 dakikanın sonunda kural uzatmalıysa uzatma, değilse (ya da uzatmadan sonra) penaltı atışları
                    if (_period == 1 && _ko.ExtraTime) StartExtraTime();
                    else { StartShootout(); Record(); return true; }
                }
                else
                {
                    Emit(MatchEventType.FullTime, -1, text: $"Full-time: {_r.HomeName} {_r.HomeGoals}-{_r.AwayGoals} {_r.AwayName}" + (_period == 3 ? " (after extra time)" : ""));
                    Finish(); Done = true; Record();
                    return false;
                }
            }
            UpdateBall();
            Behave();
            foreach (var p in _all) { p.X0 = p.X; p.Y0 = p.Y; p.BlockedBy = null; }
            Move();
            _landRem = 0; FlightResolve();
            if (_b.State == BallState.Loose)
            {
                TryLoosePickup();   // topa varan aynı adımda alır
                // boşa inen top (havadan / kimsenin almadığı pas) varış anından adım sonuna kadar yuvarlanır: iniş noktasındaki oyuncu yukarıda almadıysa top yoluna devam eder
                if (_b.State == BallState.Loose && _landRem > 1e-6) { LooseMove(_landRem); if (!OutOfPlay()) TryLoosePickup(); }
            }
            if (_b.State == BallState.Held && _b.Holder != null && _b.Holder.Carrying) SyncBallPosition();
            if (_b.State == BallState.Held) { Decide(); Tackles(); }
            if (_b.Holder != null) _b.Holder.LastTouch = _tm;   // dalgınlık: son dokunuş
            if (_b.State != BallState.Dead) InPlaySeconds += Dt;   // topun oyunda olduğu süre (ölçüm: zaman geçirme)
            if (_chain != null)
            {
                _chain.EndSecond = (int)_tm; var ct = _t[_chain.Team]; ct.PossAcc += Dt; ct.Stats.PossessionSeconds = (int)ct.PossAcc;
                if (_b.Holder != null && _b.Holder.Team == _chain.Team && Math.Abs(_b.Holder.Y - W / 2) < 20.2) { double gd = Gx(_chain.Team, _b.Holder.X); if (gd > _chain.Depth) _chain.Depth = gd; }   // haylayt seçimi: şutsuz atağın derinliği (ceza sahası genişliğinde; köşe vuruşu, kenar ortası sayılmaz)
            }
            LateOffsideTick(); InjuryCheck(); AutoSubs(); AiManage();
            RefreshResultPts();   // canlı puan: o anki skora göre sonuç payı (bitişte sıçrama yok)
            // Karede top, hareketten önceki oyuncu yerinde kalmasın (yarım saniyelik geriden gelme).
            SyncBallPosition();
            Record();
            return true;
        }

        /// <summary>Maç içi mevki değişikliği: sahadaki oyuncu başka bir yere (boş yer ya da yer değiştirme — ikincisi iki komut). Kaleyi kim tutuyorsa kaleci odur (karar: menajer istediği oyuncuyu
        /// kaleye geçirir, kaleci de sahaya çıkabilir — Gk yerle gelir). Ev yerleri (şekil) yeniden kurulur, yer aşinalığı ve kanat rolleri yenilenir.</summary>
        public bool ApplyMove(int team, int playerId, string slotCode)
        {
            var t = _t[team]; var slot = slotCode == null ? null : Lineup.Slot(slotCode);
            var p = t.All.FirstOrDefault(x => x.P.Id == playerId && x.OnPitch);
            if (p == null || slot == null) return false;
            if (p.Slot == slotCode) return true;
            p.Slot = slotCode; p.Row = slot.Row; p.Col = slot.Col; p.Gk = slot.IsGk;
            var homes = Homes(t.Pitch.Select(q => q.Slot));
            foreach (var q in t.Pitch) if (homes.TryGetValue(q.Slot, out var h)) { q.HX = h.x; q.HY = h.y; }
            p.Fam = MatchRatings.FamiliarityFactor(PositionFit.FamiliarityAtSlot(p.P, slot));
            RefreshWide(t);
            Emit(MatchEventType.Substitution, team, player: p.P.Id, text: slot.IsGk ? $"{Surname(p.P.Name)} goes in goal" : $"{Surname(p.P.Name)} moves to {slotCode}");
            if (_halfKick) HalfKickReshape();
            return true;
        }

        public bool ApplySub(int team, int outId, int inId, out string error)
        {
            error = null; var t = _t[team];
            if (_period == 4) { error = "The match is over."; return false; }   // oyun bitti: atışlarda değişiklik yok
            var outP = t.All.FirstOrDefault(p => p.P.Id == outId && p.OnPitch);
            var inP = t.All.FirstOrDefault(p => p.P.Id == inId && !p.OnPitch && p.Rec.OnSecond < 0);
            if (inP == null) { error = "That player is not available on the bench."; return false; }
            if (t.SubsLeft <= 0) { error = "No substitutions left."; return false; }
            if (!CanSub(t)) { error = "No substitution opportunities left."; return false; }   // 3 duraklama kullanıldı (devre arası hariç)
            if (outP == null)
            {
                var gap = t.Gaps.FirstOrDefault(g => g.P.Id == outId);   // sakatlanıp çıkanın boş yeri dolduruluyor
                if (gap == null) { error = "That player is not on the pitch."; return false; }
                return FillGap(t, gap, inP, out error);
            }
            Substitute(t, outP, inP, outP.Slot);   // giren çıkanın yerine: kaleden çıkanın yerine giren kim olursa kalecidir (karar: kaleye istenen oyuncu)
            if (_halfKick) HalfKickReshape();
            return true;
        }

        /// <summary>Oyun kuralı: takım yedi kişinin altına inemez — sakatı yerine oyuncu almadan oyundan alma (ApplyWithdraw) bu sınırda reddedilir.</summary>
        public const int MinMen = 7;
        /// <summary>Sakatı yerine oyuncu almadan oyundan alma (insan takımı; MatchWithdrawCommand, Kind 7): yalnız sahada sakatlıkla (çok hafif / hafif) oynamayı sürdüren oyuncu. Değişiklik hakkı ve duraklama harcamaz;
        /// oyuncu çıkar, yeri boşluk olur (Gaps — hak ve duraklama kaldıysa sonradan yedekle doldurulur: ApplySub(out = onun kimliği)), takım eksik oynar (RefreshMenDials). Kalede duruyorsa
        /// (kaleci ya da kaleye geçmiş saha oyuncusu) başka biri kaleye geçer (ReplaceKeeper), boşluk onun boşalttığı yerdir (Holes). Top ondaysa serbest kalır, ölü topta vurucuysa vuruş başkasına geçer.
        /// Olay akışına değişiklik olayı yazılır (sakatlık olayı değil: canlı ekran durmaz, LATEST SCORES'a girmez).</summary>
        public bool ApplyWithdraw(int team, int playerId, out string error)
        {
            error = null; var t = _t[team];
            if (!t.In.Human) { error = "The assistant is in charge of this team."; return false; }
            var p = t.All.FirstOrDefault(x => x.P.Id == playerId && x.OnPitch);
            if (p == null) { error = "That player is not on the pitch."; return false; }
            if (p.Rec.Injury == null) { error = "Only an injured player can be taken off without a replacement."; return false; }
            if (t.Men <= MinMen) { error = "A team cannot play with fewer than seven players."; return false; }
            p.OnPitch = false; p.Rec.OffSecond = (int)_tm; t.Gaps.Add(p);
            if (p.Gk) ReplaceKeeper(t, p);
            RefreshMenDials();
            if (_b.Holder == p) Loose(_b.X, _b.Y, 0, 0, _b.LastTeam);
            if (_taker == p && _restart != Restart.None) _taker = ListedTaker(t, _restart, _restartX, _restartY) ?? NearestTaker(t);
            Emit(MatchEventType.Substitution, team, player: p.P.Id, text: $"{Surname(p.P.Name)} goes off injured — {t.In.Name} down to {t.Men}");
            if (_halfKick) HalfKickReshape();
            return true;
        }

        /// <summary>Devre arasında (ikinci yarının başlama vuruşu beklenirken) değişiklik / mevki komutu uygulanınca: başlama vuruşu dizilişi yeni kadroyla yeniden kurulur ve herkes yerinde başlar
        /// (giren oyuncu taç çizgisinden koşmaz); izlenen maçta devre arası karesi de yenilenir (ekran ikinci yarıyı yeni kadroyla açar).</summary>
        private void HalfKickReshape()
        {
            _taker = KickOffTaker(_restartTeam);
            foreach (var t in _t) KickOffShape(t, t.Index == _restartTeam);
            foreach (var t in _t) foreach (var p in t.Pitch) { p.X = Gx(t.Index, p.KX); p.Y = Gy(t.Index, p.KY); p.TX = p.X; p.TY = p.Y; p.VX = p.VY = 0; }
            if (KeepFrames && Frames.Count > 0)
            {
                var f = Frames[Frames.Count - 1];
                for (int i = 0; i < _all.Count && i < f.X.Length; i++) { var p = _all[i]; f.X[i] = p.OnPitch ? (float)p.X : -1f; f.Y[i] = p.OnPitch ? (float)p.Y : -1f; f.TX[i] = (float)p.TX; f.TY[i] = (float)p.TY; }
            }
        }

        /// <summary>Boş yere yedek (insan takımı, sakatlık sonrası): yedek boşluğun bildirilen yerine girer (HoleOf — kalede duran sakatlandıysa kaleye geçenin boşalttığı yer), kim olursa olsun (karar: kaleci de
        /// saha oyuncusu da; kaleye geçirmek mevki komutuyla — ApplyMove). Ekran (MatchPage.WithPending) gireni aynı yere koyar, taslakta başka yere konduysa ardından mevki komutu gelir.</summary>
        private bool FillGap(TS t, PS gap, PS inP, out string error)
        {
            error = null; string slot = HoleOf(t, gap);
            t.Gaps.Remove(gap);
            Substitute(t, gap, inP, slot);   // sakat zaten dışarıda: çıkış dakikası korunur
            RefreshMenDials();
            if (_halfKick) HalfKickReshape();
            return true;
        }

        /// <summary>Maç içi talimat değişikliği (sekiz kademe, Tactic.PackInstructions): hemen değil, 3–5 maç dakikası sonra (motorun kurasıyla) yerleşir — oyuncular yeni talimatı sahada ancak böyle alır. Aynı komut iki kez gelirse süre yeniden başlamaz.</summary>
        public void ApplyInstructions(int team, int a, int b) => ApplyInstructions(team, (long)a | ((long)b << 30));
        public void ApplyInstructions(int team, long packed)
        {
            var t = _t[team];
            if (t.PendingInstr == packed) return;
            t.PendingInstr = packed; t.PendingInstrAt = _tm + 180 + Rnd() * 120;
            // taktik kaydı: hangi talimatlar hangi kademeye, yerleşince düğmeler nasıl değişecek
            var tac = t.In.Tactic ?? new Tactic { Familiarity = 100 }; var want = Tactic.UnpackInstructions(packed); var ch = new List<string>();
            for (int i = 0; i < Tactic.InstructionCount; i++) if (want[i] != tac.Instr[i]) ch.Add($"{Tactic.InstructionLabel((Instruction)i)} {Tactic.LevelLabel((Instruction)i, tac.Instr[i])} → {Tactic.LevelLabel((Instruction)i, want[i])}");
            var proj = new Tactic { Style = tac.Style, Mentality = tac.Mentality, Familiarity = tac.Familiarity, Instr = want };
            TacLog(team, "INSTRUCTIONS", (ch.Count == 0 ? "no change" : string.Join(", ", ch)) + $" · reaches the players in {(t.PendingInstrAt - _tm) / 60.0:0.0} min · dials then: {DialDiff(t.BaseD, MatchRatings.DialsOf(proj))}");
        }
        private void SettleInstructions(TS t)
        {
            var tac = t.In.Tactic ?? new Tactic { Familiarity = 100 }; var d0 = t.D.Clone();
            tac.Instr = Tactic.UnpackInstructions(t.PendingInstr); t.In.Tactic = tac; t.BaseD = MatchRatings.DialsOf(tac); t.PendingInstr = -1; RefreshMenDials();
            Emit(MatchEventType.Substitution, t.Index, text: $"{t.In.Name}: new instructions take effect", secret: true);   // gizli: yorum şeridinde yok
            TacLog(t.Index, "IN EFFECT", "instructions now in play · " + DialDiff(d0, t.D));
        }

        /// <summary>Menajer çevrimdışı (MatchTakeoverCommand, Kind 5): takım bu andan yapay zekâ kulübü gibi yönetilir — yorgunluk değişiklikleri (AutoSubs), skora göre mentalite / talimat / bağırış (AiManage; profil kulübün AiProfile'ı),
        /// sakatlıkta hemen değişiklik (InjuryCheck). Taban: takımın o anki mentalitesi ve talimatları (menajerin bıraktığı yerden). Sakatlıkla boş kalmış yerler (Gaps) uygun yedek varsa hemen doldurulur. Olay akışına ve taktik kaydına yazılır.</summary>
        public void ApplyTakeover(int team)
        {
            var t = _t[team]; if (!t.In.Human) return;
            t.In.Human = false;
            t.AiBaseMent = t.In.Tactic?.Mentality ?? Mentality.Balanced; t.AiBaseInstr = t.In.Tactic?.InstrCopy() ?? new int[Tactic.InstructionCount]; t.AiNext = _tm; t.LastSubCheck = -1e9;
            foreach (var gap in t.Gaps.ToList())
            {
                string hole = HoleOf(t, gap); bool gkHole = hole == "GK";   // kalede duran çıktıysa boşluk kaleye geçenin yeridir: oraya saha oyuncusu
                var hs = Lineup.Slot(hole);
                var sub = t.Bench.Where(b => !b.OnPitch && b.Rec.OnSecond < 0 && b.P.IsGoalkeeper == gkHole).OrderByDescending(b => hs == null ? b.P.Ovr : PositionFit.BestAtSlot(b.P, hs.Code).ovr).FirstOrDefault();
                if (sub == null || !CanSub(t)) break;
                Substitute(t, gap, sub, hole); t.Gaps.Remove(gap);
            }
            Emit(MatchEventType.Substitution, team, text: $"{t.In.Name}: the assistant takes charge — manager offline");
            TacLog(team, "TAKEOVER", "manager offline — AI in charge from here (fatigue substitutions, mentality and instructions for the score; today's instructions as the base)");
        }

        // ---- Oynanan taktik seçeneklerinin izlenmesi (taktik aşinalığı) ----
        private static readonly Dictionary<string, int> SlotBit = BuildSlotBits();
        private static readonly int[] FormMasks = BuildFormMasks();
        private static Dictionary<string, int> BuildSlotBits() { var d = new Dictionary<string, int>(); for (int i = 0; i < Lineup.Pitch.Length; i++) d[Lineup.Pitch[i].Code] = i; return d; }
        private static int[] BuildFormMasks()
        {
            var bits = BuildSlotBits(); var a = new int[Lineup.Formations.Length];
            for (int i = 0; i < a.Length; i++) foreach (var c in Lineup.Formations[i].slots) if (bits.TryGetValue(c, out int b)) a[i] |= 1 << b;
            return a;
        }
        /// <summary>Sahadaki yerlerin maskesinden diziliş (hazır dizilişler, ardından kulübün kayıtlı özel dizilişleri — dizin Lineup.Formations.Length + kayıt sırası): on bir adam → yerleri birebir tutan diziliş; EKSİK ADAM (kırmızı kart, değişikliksiz sakatlık) → kalan yerler bir hazır dizilişin parçasıysa o
        /// diziliş (önce oynanmakta olan — bir adam eksilince takım dizilişini unutmaz; kaydırmayla başka bir şekle girilirse o şeklin parçası olduğu ilk diziliş). Hiçbirine uymuyorsa −1.</summary>
        private static int FormationOfMask(int mask, int count, int current, TacticFamiliarity fam)
        {
            int np = FormMasks.Length, total = np + (fam?.Customs.Count ?? 0);   // hazır dizilişler, ardından kulübün kayıtlı özel dizilişleri (yalnız insan kulübü — MatchTeamInput.Fam)
            int MaskAt(int i) => i < np ? FormMasks[i] : fam.Customs[i - np].Mask;
            if (count >= 11) { for (int i = 0; i < total; i++) if (MaskAt(i) == mask) return i; return -1; }
            if (current >= 0 && current < total && (mask & ~MaskAt(current)) == 0) return current;
            for (int i = 0; i < total; i++) if ((mask & ~MaskAt(i)) == 0) return i;
            return -1;
        }
        private static string FormationLabel(TS t) => t.FormIdx < 0 ? "(not a set formation)" : t.In.Fam != null ? t.In.Fam.OptionName(FamArea.Formation, t.FormIdx) : TacticFamiliarity.OptionLabel(FamArea.Formation, t.FormIdx);

        /// <summary>Her adım (ve maç başında, count = false): iki takımın sahadaki yerlerinden DİZİLİŞ bulunur (FormationOfMask — hazır dizilişlerden biri, Lineup.Formations sırası; elle kaydırmayla hazır
        /// dizilişlerin dışına çıkılmışsa −1). Diziliş değiştiyse insan kulübünün birleşik aşinalığı yeniden hesaplanır (RefreshFamiliarity). count: adımın süresi oynanan dizilişin,
        /// stilin ve mentalitenin hesabına yazılır (MatchReport.Usage — maç kazancı bu sürelerle paylaşılır; hazır diziliş dışındaki süre OtherFormSec). Zar çekmez.</summary>
        private void TrackTactics(bool count)
        {
            foreach (var t in _t)
            {
                int mask = 0, n = 0;
                foreach (var p in t.Pitch)
                {
                    if (count && (p.Gk || p.Row >= 3)) p.DefensiveSeconds += Dt;
                    if (p.Slot != null && SlotBit.TryGetValue(p.Slot, out int b)) { mask |= 1 << b; n++; }
                }
                if (n >= 11) { var sl = _r.Usage[t.Index].ShapeLog; if (sl.Count == 0 || sl[sl.Count - 1].mask != mask) sl.Add(((int)_tm, mask)); }   // şekil günlüğü (rakip raporu): on bir adamlı şekil değişince; zar çekmez, oyunu etkilemez
                if (mask != t.FormMask)
                {
                    int was = t.FormIdx; t.FormMask = mask; t.FormIdx = FormationOfMask(mask, n, was, t.In.Fam);
                    if (t.FormIdx != was || !count) RefreshFamiliarity(t, count ? "formation " + FormationLabel(t) : null);
                }
                if (!count) continue;
                var u = _r.Usage[t.Index]; var tac = t.In.Tactic;
                u.TotalSec += Dt;
                if (t.FormIdx >= 0 && t.FormIdx < u.FormSec.Length) u.FormSec[t.FormIdx] += Dt; else u.OtherFormSec += Dt;
                if (tac != null) { u.StyleSec[(int)tac.Style] += Dt; u.MentSec[(int)tac.Mentality] += Dt; }
            }
        }

        /// <summary>İnsan kulübünün (MatchTeamInput.Fam) birleşik aşinalığı oynanan diziliş, stil ve mentaliteye göre: değiştiyse taktiğe yazılır — düğmeler (DialsOf: aşinalık düştükçe nötre çekilir) ve
        /// saha içi uyum (Coord 0,96 … 1,00) yenilenir. why verilirse maç kaydına yazılır.</summary>
        private void RefreshFamiliarity(TS t, string why)
        {
            var fam = t.In.Fam; var tac = t.In.Tactic; if (fam == null || tac == null) return;
            double f = fam.Combined(t.FormIdx, tac.Style, tac.Mentality), f0 = tac.Familiarity, c0 = t.Coord;
            if (Math.Abs(f - f0) < 1e-9) return;
            tac.Familiarity = f; t.BaseD = MatchRatings.DialsOf(tac); RefreshMenDials();
            t.Coord = 0.96 + 0.04 * Math.Max(0, Math.Min(100, f)) / 100.0;
            if (why != null) TacLog(t.Index, "FAMILIARITY", $"{why} — familiarity {f0:0} → {f:0} (coordination ×{c0:0.000} → ×{t.Coord:0.000})");
        }

        public void ApplyTactic(int team, TacticStyle style, Mentality mentality)
        {
            var t = _t[team]; var tac = t.In.Tactic ?? new Tactic { Familiarity = 100 }; var d0 = t.D.Clone(); double fam0 = tac.Familiarity, coord0 = t.Coord; var style0 = tac.Style; var ment0 = tac.Mentality;
            // İNSAN KULÜBÜ (MatchTeamInput.Fam): aşinalık oynanan diziliş, stil ve mentalitenin birleşik puanıdır (TacticFamiliarity.Combined) — stil ya da mentalite değişince yeni seçimin puanı.
            // YAPAY ZEKÂ KULÜBÜ: stil değişince takım GEÇTİĞİ STİLİN aşinalığıyla oynar (StyleFamiliarity — kulübün stil aşinalığı; mentalite değişimi aşinalığı değiştirmez). Hiçbiri verilmemişse
            // (ölçüm araçları) aşinalık olduğu gibi kalır.
            double fam = tac.Familiarity; var sf = t.In.StyleFamiliarity;
            if (t.In.Fam != null) fam = t.In.Fam.Combined(t.FormIdx, style, mentality);   // insan kulübü: oynanan diziliş + yeni stil + yeni mentalitenin birleşik puanı (mentalite değişimi de aşinalığı değiştirir)
            else if (style != tac.Style && sf != null && (int)style < sf.Length) fam = Math.Max(0, Math.Min(100, sf[(int)style]));
            var nt = new Tactic { Style = style, Mentality = mentality, Familiarity = fam, Instr = tac.InstrCopy(), Roles = tac.Roles.Copy() };
            t.In.Tactic = nt; t.BaseD = MatchRatings.DialsOf(nt); RefreshMenDials();
            t.Coord = 0.96 + 0.04 * Math.Max(0, Math.Min(100, fam)) / 100.0;
            if (style != style0) t.Preset = -1;   // stil elle değişti: artık hazır taktik değil (mentalite değişimi hazır taktiği bozmaz)
            Emit(MatchEventType.Substitution, team, text: $"{t.In.Name}: {Tactic.StyleLabel(style)} / {Tactic.MentalityLabel(mentality)}", secret: true);   // gizli: yorum şeridinde yok
            TacLog(team, "TACTIC", (style != style0 ? $"style {Tactic.StyleLabel(style0)} → {Tactic.StyleLabel(style)}" : $"style {Tactic.StyleLabel(style)}") + (mentality != ment0 ? $", mentality {Tactic.MentalityLabel(ment0)} → {Tactic.MentalityLabel(mentality)}" : $", mentality {Tactic.MentalityLabel(mentality)}")
                + (Math.Abs(fam - fam0) > 0.01 ? $" · familiarity {fam0:0} → {fam:0} (coordination ×{coord0:0.000} → ×{t.Coord:0.000}; dials pulled {((1 - (0.5 + 0.5 * fam / 100)) * 100):0}% towards neutral)" : $" · familiarity {fam:0}") + " · " + DialDiff(d0, t.D));
        }

        /// <summary>HAZIR TAKTİĞE GEÇİŞ (kulübün üç taktik yuvasından biri; yalnız insan takımı — MatchTeamInput.Presets): stil ve mentalite o yuvanınki olur; aşinalık kulübün o seçeneklerdeki değerlerinin
        /// birleşik puanıdır (yuvanın kendi aşinalığı yoktur — elle stil / mentalite değiştirmekle aynı hesap). Yuvanın talimatları şimdikinden farklıysa olağan kuralla 3–5 dakikada yerleşir (ApplyInstructions).
        /// Diziliş bu komutla değişmez: mevki komutlarıyla gelir (ApplyMove — maç içi taktik penceresi sahadaki oyuncuları yuvanın dizilişine oturtur). false: yuva yok / kurulmamış.</summary>
        public bool ApplyPreset(int team, int slot)
        {
            var t = _t[team]; var pre = t.In.Presets != null && slot >= 0 && slot < t.In.Presets.Length ? t.In.Presets[slot] : null;
            if (pre == null) return false;
            var tac = t.In.Tactic ?? new Tactic { Familiarity = 100 }; var d0 = t.D.Clone(); double fam0 = tac.Familiarity, coord0 = t.Coord; var style0 = tac.Style; var ment0 = tac.Mentality;
            double fam = t.In.Fam != null ? t.In.Fam.Combined(t.FormIdx, pre.Style, pre.Mentality) : tac.Familiarity;   // yuvanın kendi aşinalığı yoktur: oynanan diziliş + yuvanın stili + mentalitesi (diziliş mevki komutlarıyla değişince TrackTactics yeniden hesaplar)
            var nt = new Tactic { Style = pre.Style, Mentality = pre.Mentality, Familiarity = fam, Instr = tac.InstrCopy(), Roles = pre.Roles.Copy() };
            t.In.Tactic = nt; t.BaseD = MatchRatings.DialsOf(nt); RefreshMenDials();
            t.Coord = 0.96 + 0.04 * Math.Max(0, Math.Min(100, fam)) / 100.0;
            t.Preset = slot;
            Emit(MatchEventType.Substitution, team, text: $"{t.In.Name}: tactic {slot + 1} — {Tactic.StyleLabel(pre.Style)} / {Tactic.MentalityLabel(pre.Mentality)}", secret: true);   // gizli: yorum şeridinde yok
            TacLog(team, "TACTIC", $"tactic {slot + 1}: " + (pre.Style != style0 ? $"style {Tactic.StyleLabel(style0)} → {Tactic.StyleLabel(pre.Style)}" : $"style {Tactic.StyleLabel(pre.Style)}") + (pre.Mentality != ment0 ? $", mentality {Tactic.MentalityLabel(ment0)} → {Tactic.MentalityLabel(pre.Mentality)}" : $", mentality {Tactic.MentalityLabel(pre.Mentality)}")
                + $" · familiarity {fam0:0} → {fam:0} (coordination ×{coord0:0.000} → ×{t.Coord:0.000}) · " + DialDiff(d0, t.D));
            long want = pre.PackInstructions();
            if (t.PendingInstr >= 0 ? t.PendingInstr != want : nt.PackInstructions() != want) ApplyInstructions(team, want);   // yuvanın talimatları: 3–5 dk sonra yerleşir (aynıysa dokunulmaz)
            return true;
        }

        // =====================================================================
        // Kurulum
        // =====================================================================
        private bool _qOn; private double _qMean;   // kalite kontrastı: açık mı, maçın ilk 22'sinin OVR ortalaması

        /// <summary>KALİTE KONTRASTI (GameConfig.MatchQualityContrast = k; karar — Motor §3.6, §23.17): maç başında her oyuncunun bütün nitelikleri yuvarla((k − 1) × (OVR − maçın ilk 22'sinin OVR ortalaması))
        /// iç puan kayar (1–99'a kırpılır); bileşikler (Comp) ve motorun doğrudan okuduğu nitelikler (PS.A) bu kopyadan gelir. Denk takımların maçı değişmez, fark büyüdükçe güçlü taraf daha net üstün olur.
        /// k = 1: kapalı — oyuncunun kendi nitelikleri. Ortalama iki takımın kağıttaki ilk 11'indendir (Build ile aynı kadro çözümü); maç boyunca sabittir, yedek aynı ortalamayla girer. Zar çekmez.</summary>
        private void SetQualityMean(MatchTeamInput home, MatchTeamInput away)
        {
            _qOn = Math.Abs(_c.MatchQualityContrast - 1.0) > 1e-9; _qMean = 0;
            if (!_qOn) return;
            double sum = 0; int n = 0;
            foreach (var input in new[] { home, away })
            {
                var players = input.Players ?? (input.Club != null ? _world.PlayersOf(input.Club).Concat(_world.YouthOf(input.Club)).ToList() : new List<Player>());
                var byId = new Dictionary<int, Player>(); foreach (var q in players) byId[q.Id] = q;
                var lineup = input.Lineup;
                if (lineup == null || lineup.Slots.Count(kv => Lineup.IsPitchCode(kv.Value) && byId.ContainsKey(kv.Key)) < 11) lineup = input.Club != null ? Lineup.AutoPick(_world, input.Club) : lineup;
                if (lineup == null) continue;
                foreach (var kv in lineup.Slots.OrderBy(k => k.Key)) if (Lineup.IsPitchCode(kv.Value) && byId.TryGetValue(kv.Key, out var p)) { sum += p.Ovr; n++; }
            }
            if (n == 0) { _qOn = false; return; }
            _qMean = sum / n;
        }

        /// <summary>Oyuncunun maçtaki nitelikleri: kalite kontrastı kapalıyken ya da kayma 0 iken kendi nitelikleri, değilse kaydırılmış kopya (SetQualityMean).</summary>
        private Attributes QualityAttrs(Player p)
        {
            if (!_qOn) return p.Attributes;
            int d = (int)Math.Round((_c.MatchQualityContrast - 1.0) * (p.Ovr - _qMean));
            return d == 0 ? p.Attributes : p.Attributes.Shifted(d);
        }

        private TS Build(MatchTeamInput input, int index)
        {
            var ts = new TS { In = input.ForEngine(), Index = index, Stats = _r.Stats[index], SubsLeft = _c.MatchSubs, WindowsLeft = _c.MatchSubWindows };
            ts.Preset = input.Presets != null ? input.ActivePreset : -1;
            ts.BaseD = MatchRatings.DialsOf(ts.In.Tactic ?? new Tactic { Familiarity = 100 }); ts.D = ts.BaseD.Clone();   // motorun kopyasından
            ts.DayForm = 1.0 + Gauss() * _c.MatchDayFormSd;
            // Ev sahibi çarpanı: boş statta bile küçük bir pay (MatchHomeBoostMin), dolulukla MatchHomeBoost'a doğru büyür; maç başına ±%25 rastgele (seyircinin o günkü etkisi)
            double fill = Math.Max(0, Math.Min(1, input.Crowd));
            ts.Boost = input.Home ? 1.0 + _c.MatchHomeBoostMin + (_c.MatchHomeBoost - _c.MatchHomeBoostMin) * fill * Math.Max(0.5, Math.Min(1.5, 1.0 + 0.25 * Gauss())) : 1.0;
            // Galibiyet primi: bir aylık maaş yükü kadar prim en çok MatchBonusBoost (+%2) canlandırır, küçük primde karekökle (€1M ≈ +%0,6 — €10M'lik aylık yükte); maç başına ±%25 rastgele
            // (takımın primi nasıl karşıladığı), üst sınır: oran 1'de kesilir — daha büyük prim daha çok canlandırmaz. Seyirci çarpanı da aynı biçimde sınırlı (en çok MatchHomeBoost) ve rastgeledir.
            if (input.BonusRatio > 0) ts.Boost *= 1.0 + _c.MatchBonusBoost * Math.Sqrt(Math.Min(1, input.BonusRatio)) * Math.Max(0.5, Math.Min(1.5, 1.0 + 0.25 * Gauss()));
            ts.Coord = 0.96 + 0.04 * Math.Max(0, Math.Min(100, input.Tactic?.Familiarity ?? 100)) / 100.0;
            // Kadro havuzu: A takımı + U21 (yapay zekâ kulübü sakatlık krizinde U21'den oyuncu yazar — Lineup.AutoPick; havuzda olmayan oyuncu kağıttan düşer)
            var players = input.Players ?? (input.Club != null ? _world.PlayersOf(input.Club).Concat(_world.YouthOf(input.Club)).ToList() : new List<Player>());
            var byId = players.ToDictionary(p => p.Id);
            var lineup = input.Lineup;
            // Kağıtta havuzdan 11 ilk 11 oyuncusu çözülemiyorsa (eski kayıt, kadro dışı kalmış oyuncu) yeniden kurulur — eksik takımla başlanmaz
            if (lineup == null || lineup.Slots.Count(kv => Lineup.IsPitchCode(kv.Value) && byId.ContainsKey(kv.Key)) < 11) lineup = input.Club != null ? Lineup.AutoPick(_world, input.Club) : lineup;
            var pitchSlots = lineup.Slots.Where(kv => Lineup.IsPitchCode(kv.Value)).Select(kv => kv.Value).ToList();
            var homes = Homes(pitchSlots);
            foreach (var kv in lineup.Slots.OrderBy(k => Lineup.Order(k.Value)))
            {
                if (!byId.TryGetValue(kv.Key, out var p)) continue;
                bool pitch = Lineup.IsPitchCode(kv.Value); var slot = Lineup.Slot(kv.Value);
                var qa = QualityAttrs(p);   // maçtaki nitelikler (kalite kontrastı)
                var ps = new PS
                {
                    P = p, A = qa, Team = index, Slot = kv.Value, Row = slot?.Row ?? 5, Col = slot?.Col ?? 2, Comp = MatchRatings.Compute(p, qa),
                    Fam = pitch ? MatchRatings.FamiliarityFactor(PositionFit.FamiliarityAtSlot(p, slot)) : 1.0,
                    Noise = 1.0 + Gauss() * (0.02 + 0.08 * (1.0 - p.Hidden.Fm(HiddenAttr.Consistency) / 20.0)),   // maç günü rastgelesi: her maçta yeniden çekilir — tutarlı oyuncu ±%2–3, tutarsız ±%10 (bütün niteliklerine çarpan)
                    Form = MatchRatings.FormFactor(p),
                    Base = Fitness.StartEnergy(p), SharpTire = MatchRatings.SharpnessTire(p.Sharpness), AgeTire = Fitness.AgeFatigue(p), AgeRisk = Fitness.AgeInjuryRisk(p), Gk = slot != null && slot.IsGk, OnPitch = pitch,
                    Rec = new PlayerMatch { PlayerId = p.Id, Team = index, Slot = kv.Value, Started = pitch, OnSecond = pitch ? 0 : -1 },
                };
                ps.Own = ts; ts.Dirty();
                ps.Energy = ps.Base;
                // Düz koşu tavanı süratten gelir. Rakibin genel gücü ve ilk adım ivmesi bu tavanı değiştirmez.
                ps.RefreshSpeed();
                ps.React = 0.5 + 1.0 * Rnd() * (1.2 - 0.6 * ps.Comp[(int)Comp.Defend] / 20.0);   // iyi savunmacı daha çabuk tepki verir
                ps.Slack = Gauss() * 1.3; ps.NoiseX = Gauss() * 1.2; ps.NoiseY = Gauss() * 1.0;
                // Çalışma azmi, oyuncuyu dizilişinden rastgele uzaklaştırmaz.
                ps.Roam = 0.85 + 0.30 * qa.Fm(Attr.Flair) / 20.0;
                // MORAL → MAÇ (oyuncu başına, maç başına iki kura; maç seed'i + oyuncudan — oyunun zar sırasını kaydırmaz): nitelik çarpanı ve maç başı ruh hali, kademenin aralığından
                // (GameConfig.MoraleFactorMin … Max: Very Poor 0,948–0,974 … Superb 1,013–1,039; MoraleMoodMin … Max: Very Poor −0,13…−0,01, Poor −0,10…0 — kötü moral maça en çok bir kademe kötü (Nervous) çıkar, kimse Frustrated başlamaz — … Superb +0,24…+0,36). Olaylar ruh halinin üstüne biner;
                // soğukkanlı (Composure) oyuncu hem az etkilenir (MoodW) hem bağırışa az tepki verir (Sens)
                double comp = qa.Fm(Attr.Composure) / 20.0;
                long moraleSalt = MoraleModel.Salt(_matchSeed, p.Id, index);
                ps.MoraleF = MatchRatings.MoraleFactor(p.Morale, MoraleModel.Unit(MoraleModel.Salt(moraleSalt, 1)));
                ps.MoodBase = MoraleModel.Band(_c.MoraleMoodMin, _c.MoraleMoodMax, p.Morale, MoraleModel.Unit(MoraleModel.Salt(moraleSalt, 2)), 0.0);
                ps.Mood = ps.MoodBase; ps.MoodW = 0.025 + 0.025 * (1 - comp); ps.Sens = 0.8 + 0.4 * (1 - comp); ps.MoodState = MoodStateOf(ps.Mood); ps.MoodLog = new List<(float, sbyte)>(8); ps.MoodLog.Add((0f, (sbyte)ps.MoodState));
                ps.AngerK = AngerSensitivity(ps); ps.MoodF = 1.0;   // gezme eğilimi: Flair + Work Rate (1 → 0,73, 20 → 1,3)   // topsuz koşu canlılığı: Work Rate 1 → 0,87, 20 → 1,15
                if (pitch && homes.TryGetValue(kv.Value, out var h)) { ps.HX = h.x; ps.HY = h.y; } else { ps.HX = 30; ps.HY = 34; }
                ps.X = Gx(index, ps.HX); ps.Y = Gy(index, ps.HY); ps.TX = ps.X; ps.TY = ps.Y;
                ts.All.Add(ps); if (!pitch) ts.Bench.Add(ps);
                _r.Players.Add(ps.Rec);
            }
            RefreshWide(ts);
            ts.AiBaseMent = ts.In.Tactic?.Mentality ?? Mentality.Balanced; ts.AiBaseInstr = ts.In.Tactic?.InstrCopy() ?? new int[Tactic.InstructionCount]; ts.AiNext = 0;
            return ts;
        }

        /// <summary>Kanat rolleri (dizilişten): bek ya da kanat beki (satır ≥ 3, sütun 0/4) kanadında satır ≤ 2'de kimse yoksa LoneWide (4-4-2 elması, 4-3-1-2, 3-5-2, 5-3-2); kanat hücumcusu (WideAtt) = satır ≤ 2 kanat oyuncusu ya da LoneWide bek.</summary>
        private static void RefreshWide(TS t)
        {
            foreach (var p in t.Pitch)
            {
                bool wing = p.Col == 0 || p.Col == 4;
                p.LoneWide = wing && p.Row >= 3 && !p.Gk && !t.Pitch.Any(q => q != p && !q.Gk && q.Row <= 2 && q.Col == p.Col);
                p.WideAtt = wing && !p.Gk && (p.Row <= 2 || p.LoneWide);
            }
        }

        /// <summary>Diziliş ev yerleri (takım bakışı, metre): satır → x (kaleci 5 · defans 17 · DM 27 · orta 36 · hücum ortası 44 · forvet 52), sütun → y (kanatlar 9/59, ortadakiler eşit aralık).</summary>
        private static Dictionary<string, (double x, double y)> Homes(IEnumerable<string> slots)
        {
            var res = new Dictionary<string, (double, double)>();
            foreach (var g in slots.Where(Lineup.IsPitchCode).GroupBy(s => Lineup.Slot(s).Row))
            {
                double x = g.Key switch { 5 => 5, 4 => 17, 3 => 27, 2 => 37, 1 => 46, _ => 55 };   // satır yerleri (kendi kale 0): savunma 17, DM 27, orta 37, hücum ortası / kanat 46, forvet 55 — hücumda blok topla kayar, savunmada hat kuralları keser
                var codes = g.OrderBy(c => Lineup.Slot(c).Col).ToList();
                var inner = codes.Where(c => Lineup.Slot(c).Col != 0 && Lineup.Slot(c).Col != 4).ToList();
                foreach (var c in codes.Where(c => Lineup.Slot(c).Col == 0 || Lineup.Slot(c).Col == 4)) res[c] = (x, Lineup.Slot(c).Col == 0 ? 9 : 59);
                for (int i = 0; i < inner.Count; i++)
                {
                    double y = inner.Count == 1 ? 34 : inner.Count == 2 ? (i == 0 ? 23 : 45) : 16 + 36.0 * i / (inner.Count - 1);
                    if (g.Key == 5) y = 34;
                    res[inner[i]] = (x, y);
                }
            }
            return res;
        }

        private static double Gx(int team, double x) => team == 0 ? x : L - x;     // takım bakışı ↔ genel (involüsyon)

        /// <summary>Hücum odağı alanında mı (takımın Attacking focus talimatı): Left / Right wing → o kanattaki saha oyuncuları (ev yeri orta çizgiden 10 m+ o yanda); Both wings → iki kanat (ev yeri 14 m+ dışarıda ya da kanat hücumcusu);
        /// Through the middle → orta koridor (ev yeri 10 m içinde, satır ≤ 2: forvet, hücum ortası, orta saha); Mixed → kimse. Alan oyuncusu hücumda 3 m önde durur ve daha çok sürer; rakip onu daha erken ve daha sıkı alır (öngörülebilirlik).</summary>
        /// <summary>HÜCUM ŞEKLİNİN ENİ (karar: genişlik talimatı sahada gözle görülür; GameConfig.MatchWidthShape, MatchFocusSpread): ev yerlerinin orta çizgiye uzaklığı ve destek noktalarının yanal açıklığı
        /// × (MatchWidthShape[0] + MatchWidthShape[1] × W) × (1 + MatchFocusSpread × FocusWide) — Both wings takımı açar, Through the middle toplar.</summary>
        private double WidthK(MatchRatings.Dials d) => (_c.MatchWidthShape[0] + _c.MatchWidthShape[1] * d.Width) * (1 + _c.MatchFocusSpread * d.FocusWide);
        /// <summary>KANAT OYUNCUSUNUN ÇİZGİYE UZAKLIĞI (m; top orta / son üçlükteyken): MatchWidthWing[0] − MatchWidthWing[1] × W − MatchFocusWing × FocusWide, en az MatchWidthWing[2], en çok 22
        /// (19,4 − 20,8 W: Control Possession'da Very narrow 15 m · Normal 10 m · Very wide 5 m; Wing Play 2,8 m; Both wings MatchFocusWing (4) m daha dışarıda, Through the middle o kadar içeride).</summary>
        private double WingOff(MatchRatings.Dials d) => Clamp(_c.MatchWidthWing[0] - _c.MatchWidthWing[1] * d.Width - _c.MatchFocusWing * d.FocusWide, _c.MatchWidthWing[2], 22);
        private static bool InFocus(TS t, PS p)
        {
            // Görev ve markaj için diziliş sütunu esas. Pas tercihi alıcının o anki konumunu kullanır.
            // İkili forvetler ve üçlü savunmanın dış stoperleri kanat oyuncusu değildir.
            if (p.Gk) return false;
            var D = t.D;
            if (D.FocusSide != 0) return p.Col == (D.FocusSide < 0 ? 0 : 4);
            bool wing = p.Col == 0 || p.Col == 4;
            if (D.FocusWide > 0) return wing;
            if (D.FocusWide < 0) return !wing && p.Row <= 2;
            return false;
        }

        private bool HoldShape(int team) => _t[team].In.Tactic?.Get(Instruction.CounterAttack) < 0;

        /// <summary>KONTRA BAŞLAR MI (karar; GameConfig.MatchBreak*): top kazananın KENDİ YARI SAHASINDA, canlı oyunda (duran top değil, kaleci değil) kazanıldı ve rakip EKSİK YAKALANDI —
        /// topun kale tarafında (rakibin kendi kalesine doğru) en çok MatchBreakBehind + MatchBreakDial × (Counter − 0,5) × 2 rakip saha oyuncusu var: kontra talimatlı takım daha kalabalık savunmaya da çıkar
        /// (Counter-attack 0,85 → +0,7), şekli koru emri otomatik kontrayı durdurur. MatchBreakBehind 0: kapalı.</summary>
        private bool BreakTrigger(PS p)
        {
            if (_c.MatchBreakBehind <= 0 || HoldShape(p.Team)) return false;
            double gx = Gx(p.Team, p.X); int def = 0;
            foreach (var o in _t[1 - p.Team].Pitch) if (!o.Gk && Gx(p.Team, o.X) > gx) def++;
            return def <= _c.MatchBreakBehind + _c.MatchBreakDial * (_t[p.Team].D.Counter - 0.5) * 2;
        }
        /// <summary>Ölçüm (kare tutulan maçta): başlayan kontraların anı ve takımı.</summary>
        public readonly List<(double t, int team)> Breaks = new List<(double, int)>();
        /// <summary>KONTRA SÜRÜYOR MU: başladığı sahiplik sürerken (top kaybedilince, ölü topta biter), en çok MatchBreakTime + 6 sn. Sürerken: hemen sürüş ve çabuk karar (Gain), önü açık sürücüye hız (hareket),
        /// ileri pasla geçilen rakibe dönüş süresi (PressBeaten), sayı durumuna göre bitirme (Decide).</summary>
        private bool BreakOn(int team) => _brkOn && !HoldShape(team) && _chain != null && _chain.Team == team && _tm - _brkAt <= _c.MatchBreakTime + 6;
        /// <summary>KONTRA — UZUN ADIM: taşıma noktası (takım çerçevesi) aynı doğrultuda MatchBreakStride m uzatılır (kale çizgisine 17 m'den, taç çizgisine 3 m'den çok yaklaşmaz) — sürücü ara noktada frenlemez, koşusunu sürdürür.</summary>
        private (double x, double y) BreakStride(double hx, double hy, double cx, double cy)
        {
            double dx = cx - hx, dy = cy - hy, dl = Math.Sqrt(dx * dx + dy * dy);
            if (_c.MatchBreakStride <= 0 || dl < 1 || dx <= 0) return (cx, cy);
            double ext = Math.Min(_c.MatchBreakStride, Math.Max(0, (L - 17 - cx) / (dx / dl)));
            return (cx + dx / dl * ext, Clamp(cy + dy / dl * ext, 3, W - 3));
        }
        /// <summary>KONTRADA SAYI: topu tutanın bakışıyla topun 8 m gerisine kadar (ve ilerisindeki) hücumcular ile topun kale tarafındaki (1 m paylı) savunmacılar — kaleciler hariç.</summary>
        private void BreakCounts(PS h, out int att, out int def)
        {
            double hx = Gx(h.Team, h.X); att = 0; def = 0;
            foreach (var m in _t[h.Team].Pitch) if (!m.Gk && Gx(h.Team, m.X) >= hx - 8) att++;
            foreach (var o in _t[1 - h.Team].Pitch) if (!o.Gk && Gx(h.Team, o.X) >= hx - 1) def++;
        }
        /// <summary>KONTRADA BİTİRME PAYI (GameConfig.MatchBreak*): kontra sürerken 0,5; sayı durumu elverişliyse — topun kale tarafındaki savunmacı ≤ topun 8 m gerisine kadar olan hücumcu + MatchBreakMen − 1
        /// (eşit ya da üstün) — 1. Decide bununla beklemeyi ve geri pası kısar, ileri pası / ara pası / sürüşü öne alır: kontra geriye dönmez, üstünlük erimeden bitirilir. Kaleci için 0.</summary>
        private double BreakAdv(PS h)
        {
            if (h.Gk) return 0;
            BreakCounts(h, out int att, out int def);
            return att + _c.MatchBreakMen - def >= 1 ? 1 : 0.5;
        }
        /// <summary>KONTRA SAYILMASI (her adımda, topu tutanla): başlamış kontra (_brkLive) MatchBreakTime sn içinde son üçlüğe varınca bir kez değerlendirilir — yol en az MatchBreakDist m,
        /// ortalama hız en az MatchBreakSpeed m/s ve sayı durumu elverişliyse (savunmacı ≤ hücumcu + MatchBreakMen) sahiplik KONTRA işaretlenir (MatchChain.Counter), takımın sayacı artar (Stats.Counters)
        /// ve yorum satırı yazılır ("… counter-attack — 3 v 2"). Yalnız kayıt: oyunu değiştirmez, kura çekmez.</summary>
        private void BreakWatch(PS h)
        {
            if (!_brkLive || _chain == null || h.Team != _chain.Team) return;
            double dtb = _tm - _brkAt; if (dtb > _c.MatchBreakTime) { _brkLive = false; return; }
            double hx = Gx(h.Team, h.X); if (hx <= 70) return;
            _brkLive = false;   // son üçlüğe ilk giriş: tek değerlendirme
            if (hx - _brkX0 < _c.MatchBreakDist || (hx - _brkX0) / Math.Max(0.5, dtb) < _c.MatchBreakSpeed) return;
            BreakCounts(h, out int att, out int def); if (def > att + _c.MatchBreakMen) return;
            _chain.Counter = true; _t[h.Team].Stats.Counters++;
            Emit(MatchEventType.Counter, h.Team, lane: LaneOf(h.Team, h.Y), phase: MatchPhase.Create, player: h.P.Id, text: $"{_t[h.Team].In.Name} counter-attack — {att} v {def}");
        }

        /// <summary>Geçiş (kontra) sürüyor mu: top kazanıldıktan sonraki 2 + 4 × Counter sn her zaman; ondan sonra 12 sn'ye kadar, RAKİBİN SAVUNMASI KURULMADIYSA — topun ilerisinde (kendi kalelerine doğru)
        /// 6 + 2 × (Counter − 0,5) × 2'den az rakip saha oyuncusu varken (Counter-attack 6,8 → en çok 6; Hold shape 5,2 → en çok 5). Kontra, blok yerleşene kadar sürer: ileri seçeneklere prim, karar hızlı, sürüş uzun.</summary>
        private bool CounterActive(int team)
        {
            // Rakip presinin kırılması bir fırsattır. Şekli koru emri varken otomatik kontra başlatmaz.
            if (HoldShape(team)) return false;
            double dC = _t[team].D.Counter, since = _tm - _turnoverAt;
            if (team == _pressBrokenTeam && _tm - _pressBrokenAt < _pressBrokenFor) return true;   // pres kırıldı (PressBeaten): rakibin presi geçildi — geçiş yeniden başlar
            if (since < 2.0 + 4.0 * dC) return true;
            if (since >= 12.0 || dC <= 0.05) return false;
            double bx = Gx(team, _b.X); int ahead = 0;
            foreach (var q in _t[1 - team].Pitch) if (!q.Gk && Gx(team, q.X) > bx + 1.0) ahead++;
            return ahead < 6.0 + 2.0 * (dC - 0.5) * 2;
        }
        // "Kale tarafı" doğrultusu (takım bakışı): noktadan kendi kale ortasına giden yön ile düz geri (kale çizgisine dik) yönün ortalaması — kanatta hem çizgiyi kapatır hem yarım adım içeride durur; taç tarafına asla düşmez
        /// <summary>Örtücü stoper: satır 4'ün orta yerlerindeki (DCL/DC/DCR), presçi / ikinci presçi / pas okuyucu / markajcı olmayan, geçilmemiş stoperlerden top–kale ortası doğrusuna (takım çerçevesi) en yakını p ise doğru.</summary>
        private bool IsCoverCb(PS p, int ti, List<PS> pitch, PS press1, PS press2, PS press3, Dictionary<PS, PS> markOf, Dictionary<PS, (double x, double y)> antic, double bx, double by)
        {
            double vx = -bx, vy = 34 - by, vl2 = vx * vx + vy * vy; if (vl2 < 1) return false;
            PS best = null; double bd = double.MaxValue;
            foreach (var q in pitch)
            {
                if (q.Gk || q.Row != 4 || q.Col < 1 || q.Col > 3 || q == press1 || q == press2 || q == press3 || markOf.ContainsKey(q) || antic.ContainsKey(q) || _tm < q.BeatenUntil) continue;
                double qx = Gx(ti, q.X) - bx, qy = Gy(ti, q.Y) - by, tproj = Clamp((qx * vx + qy * vy) / vl2, 0, 1);
                double d = Dist(qx, qy, vx * tproj, vy * tproj);
                if (q.Role == PlayerRole.Cover && press1?.Role == PlayerRole.Stopper) d -= 2 * RoleWeight(q);
                if (d < bd) { bd = d; best = q; }
            }
            return best == p;
        }

        /// <summary>Kornerde ceza sahasına çıkan stoperler: satır 4'ün iç yerlerindeki en iyi iki kafacı (Heading + Jumping); üçüncüsü geride kalır.</summary>
        /// <summary>Korner / yakın serbest vuruşta (kale çizgisine 30 m içinde) HÜCUM oyuncusunun duran top yeri (hücum bakışı): ileri oyuncular ve orta saha (satır ≤ 2) ceza sahasına dağılır, iki stoper penaltı noktası ile
        /// altıpas arasına çıkar. Vurucu, kaleci ve geride kalanlar (bekler, üçüncü stoper, ön libero) için false — onlar takım şeklinde kalır; kornerde bekler SetPieceMarks'ın verdiği yere (ceza sahası köşelerinin gerisi, SpBack) gider.
        /// Behave ve SetPieceMarks aynı yeri buradan alır.</summary>
        private bool AttSetPieceSpot(TS t, PS p, double fkDist, out double tx, out double ty)
        {
            tx = ty = 0; if (p.Gk || p == _taker) return false;
            bool cbUp = p.Row == 4 && p.Col >= 1 && p.Col <= 3 && fkDist < 30 && CornerCb(t, p);
            if (!(p.Row <= 2 || cbUp)) return false;
            int k = p.Col;
            if (cbUp) { tx = 93 + 1.5 * (k % 2); ty = 34 + (k <= 1 ? -5 : k == 2 ? 2 : 6); }   // stoperler penaltı noktası ile altıpas arasında (yakın / uzak direk)
            else { tx = 90 + 4 * DMath.Sin(k * 1.7 + p.Row); ty = 24 + 20 * ((k + p.Row * 2) % 5) / 4.0; }   // ceza sahasının içine dağılım
            if (_restart == Restart.FreeKick && _wall.Count > 0)
            {   // serbest vuruşta hücum oyuncusu barajın içinde / dibinde durmaz: baraj ortasına 4 m'den yakın yer, barajdan uzağa (kale tarafına doğru) 4 m'ye itilir — baraj tek sıra okunur
                double wx = Gx(p.Team, _wallX), wy = Gy(p.Team, _wallY), rx = tx - wx, ry = ty - wy, rl = Math.Sqrt(rx * rx + ry * ry);
                if (rl < 4.0) { if (rl < 0.1) { rx = 1; ry = 0; rl = 1; } tx = wx + rx / rl * 4.0; ty = wy + ry / rl * 4.0; }
            }
            return true;
        }

        /// <summary>DURAN TOP SAVUNMASI (korner ve kale çizgisine 30 m içindeki serbest vuruş; karar: ileride yalnız forvet kalır, herkes ceza sahasına döner ve ADAM TUTAR — ceza sahasında boş rakip kalmaz).
        /// İleride kalan: en ilerideki MatchSetPieceStayUp saha oyuncusu (satırı en küçük olan). Barajdakiler barajda. Kalan savunmacılar rakiplere dağıtılır: kale çizgisine MatchSetPieceMarkDepth m içindeki her hücum
        /// oyuncusu (vurucu hariç) — yeri duran top yeriyse o yer, takım şeklinde kalıyorsa o anki yeri — kaleye yakınlık sırasıyla, kendisine en yakın boştaki savunmacıyı alır. Artan savunmacı olursa ceza yayının
        /// önünde bekler (dönen top). Yerler Behave'de: ceza sahasındaki rakip kale tarafından (MatchSetPieceMarkGap m), dışındaki rakip topla arasından (MatchSetPieceCoverDist m) tutulur.
        /// KORNERDE: savunmanın bekleri direklerde bekler (sol bek sol direk, sağ bek sağ direk — SpPost; tutulacak rakip adam tutabilecek savunmacıdan çoksa topa uzak direkten başlayarak markaja döner);
        /// yalnız kale çizgisine MatchCornerMarkDepth m içindeki rakip (ceza sahasına çıkanlar) tutulur — geride kalan rakip adam adama tutulmaz. Hücumun geride kalan bekleri ceza sahası köşelerinin gerisine gelir (SpBack).</summary>
        private void SetPieceMarks(int team, double x, double y, Restart kind)
        {
            var at = _t[team]; var df = _t[1 - team];
            double fkDist = kind == Restart.FreeKick ? L - Gx(team, x) : 0;
            if (kind == Restart.FreeKick && fkDist >= 30) return;
            var free = new List<PS>(); foreach (var d in df.Pitch) if (!d.Gk && !_wall.Contains(d)) free.Add(d);
            for (int u = 0; u < _c.MatchSetPieceStayUp && free.Count > 0; u++)
            {   // ileride kalan: en ilerideki (satırı en küçük; eşitlikte kadro sırası)
                PS up = null; foreach (var d in free) if (up == null || d.Row < up.Row || d.Row == up.Row && d.Idx < up.Idx) up = d;
                up.SpUp = true; free.Remove(up);
            }
            double gxD = team == 0 ? L : 0;   // savunulan kale (genel koordinat)
            bool corner = kind == Restart.Corner;
            // KORNER — hücumun geride kalan bekleri (satır 3–4'ün kenar yerleri: DL / DR, WBL / WBR): çizgi dibinde ve orta sahada beklemez, ceza sahası köşelerinin gerisine gelir (dönen top) —
            // kale çizgisine MatchCornerBackDepth m, orta eksene MatchCornerBackWide m (korner başına kura; sol bek solda, sağ bek sağda). Yeri hücum bakışıyla SpX / SpY'de (SpBack).
            if (corner && _c.MatchCornerBackDepth != null && _c.MatchCornerBackDepth.Length > 0 && _c.MatchCornerBackWide != null && _c.MatchCornerBackWide.Length > 0)
                foreach (var a in at.Pitch)
                {
                    if (a.Gk || a == _taker || a.Row < 3 || a.Row > 4 || (a.Col != 0 && a.Col != 4)) continue;
                    double depth = Range(_c.MatchCornerBackDepth), wide = Range(_c.MatchCornerBackWide);
                    a.SpBack = true; a.SpX = L - depth; a.SpY = a.Col == 0 ? 34 - wide : 34 + wide;
                }
            // KORNER — savunmanın bekleri direklerde bekler: sol bek sol direk, sağ bek sağ direk (takım bakışı; bek yoksa o kenarın kanat beki, o da yoksa direk boş) — kale çizgisinin MatchCornerPostDepth m önünde,
            // direğin MatchCornerPostInside m içinde (korner başına kura). Yeri genel koordinatla SpX / SpY'de (SpPost).
            var posts = new List<PS>();
            if (corner && _c.MatchCornerPostDepth != null && _c.MatchCornerPostDepth.Length > 0)
                for (int side = 0; side < 2; side++)
                {
                    PS pm = null; foreach (var d in free) if (d.Col == (side == 0 ? 0 : 4) && d.Row >= 3 && d.Row <= 4 && (pm == null || d.Row > pm.Row)) pm = d;
                    if (pm == null) continue;
                    double depth = Range(_c.MatchCornerPostDepth), inside = Range(_c.MatchCornerPostInside, 0.4);
                    pm.SpPost = true; pm.SpX = Gx(1 - team, depth); pm.SpY = Gy(1 - team, side == 0 ? GoalY0 + inside : GoalY1 - inside);
                    free.Remove(pm); posts.Add(pm);
                }
            double markDepth = corner ? _c.MatchCornerMarkDepth : _c.MatchSetPieceMarkDepth;   // kornerde yalnız ceza sahasına çıkanlar tutulur: geride kalan rakip (bekler, üçüncü stoper, ön libero) adam adama tutulmaz
            var atts = new List<PS>(); var ax = new List<double>(); var ay = new List<double>(); var fix = new List<bool>(); var key = new List<double>();
            foreach (var a in at.Pitch)
            {
                if (a.Gk || a == _taker) continue;
                bool f = AttSetPieceSpot(at, a, fkDist, out double sx, out double sy);
                if (!f && a.SpBack) { f = true; sx = a.SpX; sy = a.SpY; }
                double px = f ? Gx(team, sx) : a.X, py = f ? Gy(team, sy) : a.Y;
                if (Math.Abs(gxD - px) > markDepth) continue;
                atts.Add(a); ax.Add(px); ay.Add(py); fix.Add(f); key.Add(Dist(px, py, gxD, 34));
            }
            // ceza sahasında boş rakip kalmaz: tutulacak rakip adam tutabilecek savunmacıdan çoksa direkteki bek markaja döner (önce topa uzak direk)
            while (posts.Count > 0 && free.Count < atts.Count)
            {
                PS rel = posts[0]; foreach (var q in posts) if (Dist(q.SpX, q.SpY, x, y) > Dist(rel.SpX, rel.SpY, x, y)) rel = q;
                rel.SpPost = false; posts.Remove(rel); free.Add(rel);
            }
            var order = new List<int>(); for (int i = 0; i < atts.Count; i++) order.Add(i);
            SortByKey(order, new List<double>(key));   // kaleye en yakın rakip önce (kararlı sıra)
            foreach (int i in order)
            {
                if (free.Count == 0) break;
                PS best = null; double bd = 1e9; foreach (var d in free) { double dd = Dist(d.X, d.Y, ax[i], ay[i]); if (dd < bd) { bd = dd; best = d; } }
                best.SpMark = atts[i]; best.SpFixed = fix[i]; best.SpX = ax[i]; best.SpY = ay[i]; free.Remove(best);
            }
            for (int z = 0; z < free.Count; z++) free[z].SpZone = z;
        }

        /// <summary>Baraj üyesi beklerken sahadan çıktıysa (değişiklik, kırmızı kart, sakatlık) yeri boş kalmaz: baraj noktasına en yakın, barajda olmayan saha oyuncusu girer, sıra yana göre yeniden dizilir
        /// ve adam paylaşımı yenilenir (barajdan çıkan / baraja giren hesaba katılır).</summary>
        private void RebuildWall()
        {
            int n = _wall.Count, def = 1 - _restartTeam;
            _wall.RemoveAll(w => !w.OnPitch);
            foreach (var d in _t[def].Pitch.Where(d => !d.Gk && !_wall.Contains(d)).OrderBy(d => Dist(d.X, d.Y, _wallX, _wallY)).ThenBy(d => d.Idx).Take(n - _wall.Count).ToList()) _wall.Add(d);
            var line = _wall.OrderBy(d => (d.X - _wallX) * _wallPX + (d.Y - _wallY) * _wallPY).ThenBy(d => d.Idx).ToList(); _wall.Clear(); _wall.AddRange(line);
            foreach (var q in _all) { q.SpMark = null; q.SpUp = false; q.SpPost = false; q.SpBack = false; q.SpZone = -1; }
            SetPieceMarks(_restartTeam, _restartX, _restartY, Restart.FreeKick);
        }

        /// <summary>Duran top kurulumu tamam mı: baraj üyeleri sıradaki yerlerinde (baraj tek sıra, düz çizgi), direkteki bekler direğin 1 m'sinde, adam tutanlar yerlerinin 4 m'sinde (vuruş bunu bekler; üst sınır vurucununkiyle aynı).</summary>
        private bool SetPieceReady()
        {
            if (_restart != Restart.Corner && _restart != Restart.FreeKick) return true;
            foreach (var p in _t[1 - _restartTeam].Pitch)
            {
                bool wall = _restart == Restart.FreeKick && _wall.Contains(p);
                if (!wall && p.SpMark == null && p.SpZone < 0 && !p.SpPost) continue;
                if (Dist(p.X, p.Y, p.TX, p.TY) > (wall ? 0.1 : p.SpPost ? 1.0 : 4.0)) return false;
            }
            return true;
        }

        private static bool CornerCb(TS t, PS p)
        {
            int better = 0; double me = p.Comp[(int)Comp.Heading] + 0.5 * p.A.Fm(Attr.JumpingReach);
            foreach (var q in t.Pitch) { if (q == p || q.Gk || q.Row != 4 || q.Col < 1 || q.Col > 3) continue; double v = q.Comp[(int)Comp.Heading] + 0.5 * q.A.Fm(Attr.JumpingReach); if (v > me || v == me && q.Idx < p.Idx) better++; }
            return better < 2;
        }

        private static void GoalDir(double x, double y, out double gx, out double gy)
        {
            gx = -x; gy = 34 - y; double l = Math.Sqrt(gx * gx + gy * gy); if (l < 0.5) { gx = -1; gy = 0; l = 1; }
            gx = gx / l - 1.0; gy /= l; l = Math.Sqrt(gx * gx + gy * gy); gx /= l; gy /= l;
        }
        private static double Gy(int team, double y) => team == 0 ? y : W - y;
        /// <summary>Ev sahibinin stad doluluğu 0–1 (hakem eğilimi: dolu statta ev sahibine daha az, konuğa daha çok sarı).</summary>
        private bool _derby;
        private double HomeFill => _t[0].In.Home ? Clamp(_t[0].In.Crowd, 0, 1) : 0;
        private double Gauss() { double u1 = 1.0 - _rng.NextDouble(), u2 = _rng.NextDouble(); return Math.Sqrt(-2.0 * DMath.Log(u1)) * DMath.Cos(2.0 * Math.PI * u2); }
        private double Rnd() => _rng.NextDouble();
        /// <summary>[en az, en çok] aralığından kurayla değer (tek değerli dizi o değer; boş dizi yedek değer — kura çekilmez).</summary>
        private double Range(double[] r, double fallback = 0) => r == null || r.Length == 0 ? fallback : r.Length == 1 ? r[0] : r[0] + (r[1] - r[0]) * Rnd();
        private static double LerpC(double[] v, double[] at, double x, double fallback) => v == null || v.Length < 2 ? (v != null && v.Length == 1 ? v[0] : fallback) : v[0] + (v[1] - v[0]) * Clamp(at == null || at.Length < 2 || at[1] <= at[0] ? 0 : (x - at[0]) / (at[1] - at[0]), 0, 1);
        /// <summary>Açığa seken top (kazanılan müdahale / kesilen pas ayağa alınamadıysa): rastgele yöne, MatchLooseSquirt m/sn — topun boşa düştüğü okunur (eskiden kazananın hücum yönüne 2–4 m/sn yuvarlanıyor,
        /// oyuncu 1–2 sn peşinden koşarken "topu uzaktan sürüyor" gibi görünüyordu).</summary>
        private (double vx, double vy) Squirt() { double a = Rnd() * 2 * Math.PI, s = Range(_c.MatchLooseSquirt, 3); return (DMath.Cos(a) * s, DMath.Sin(a) * s); }
        private static double Dist(double x0, double y0, double x1, double y1) { double dx = x1 - x0, dy = y1 - y0; return Math.Sqrt(dx * dx + dy * dy); }
        private static double Dist(PS a, PS b) => Dist(a.X, a.Y, b.X, b.Y);
        private static double Clamp(double v, double a, double b) => v < a ? a : v > b ? b : v;
        /// <summary>Yorgunluk 0–1: enerji 72'nin üstünde 0, 20'de 1 (doğrusal). Hareketin her yanına işler — en yüksek hız (−%28'e kadar), ivme (−%25), sprint deposu (iki kat hızlı boşalır, yarı hızda dolar; sprint tabanı −0,10),
        /// pres tetiği (−%40: yorgun presçi uzaktan koşmaz), ikinci presçi menzili, hattın arkasına koşucu seçimi (yorgun forvet sona kalır), markajdan sıyrılma sıklığı (bekleme ×2'ye kadar), sürüş payı (−%35) ve sürüş seçeneği (−%25), topla hızlanma (−%50).
        /// Maç sonunda ~50 enerjide (yorgunluk 0,42) hız ×0,88, pres menzili ×0,83; düşük dayanıklılıkta 35'te (0,71) hız ×0,80; taze giren oyuncu ×1,0 — fark gözle görülür.</summary>
        private static double Tire(PS p) => Clamp((72 - p.Energy) / 52.0, 0, 1);
        // Gönüllü koşulara katılım. Enerji azaldığında yüksek azmin ek katkısı da azalır.
        private static double WorkDrive(PS p)
        {
            double drive = Clamp((p.A.Fm(Attr.WorkRate) - 12) / 10.0, -1, 1);
            return drive > 0 ? drive * (1 - 0.65 * Tire(p)) : drive;
        }

        /// <summary>Anlık etkin bileşik: statik × aşinalık × enerji × moral × maç günü rastgelesi × form (son 5 maç × form yıldızı) × takım günü × ev sahibi.</summary>
        private double Eff(PS p, double comp) => Adjusted(p, comp, MatchRatings.EnergyFactor(p.Energy));

        // Ritim doğrudan hareketin zamanlamasına girer, tüm özellikleri çarpmaz.
        private static double RhythmGap(PS p) => Clamp((95 - p.P.Sharpness) / 95.0, 0, 1);

        // Kısa karar penceresinde hazırlık süresi önem kazanır. Anında vurma seçeneğini kapatma.
        private static double ActionDelay(PS p, double pressure) =>
            RhythmGap(p) * (0.035 + 0.16 * pressure) * (1.15 - 0.30 * p.A.Fm(Attr.Decisions) / 20.0);

        private double Execution(PS p, double skill, double pressure)
        {
            double loss = 1 - MatchRatings.EnergyFactor(p.Energy);
            double stress = Clamp(pressure, 0, 1);
            double timing = RhythmGap(p) * (0.01 + 0.07 * stress);
            return Adjusted(p, skill * (1 - timing), 1 - loss * (0.32 + 0.68 * stress));
        }

        private double Adjusted(PS p, double comp, double energy)
        {
            var t = _t[p.Team];
            return comp * p.Fam * energy * p.MoraleF * MatchRatings.MatchDay(p.Noise, t.DayForm) * p.Form * t.Boost * p.MoodF;
        }

        // =====================================================================
        // Top
        // =====================================================================
        private void UpdateBall()
        {
            switch (_b.State)
            {
                case BallState.Held:
                    if (_b.Holder == null || !_b.Holder.OnPitch) { Loose(_b.X, _b.Y, 0, 0, _b.LastTeam); break; }
                    // Önceki adım sonunda top zaten yerleştirildi. Sürüş yalnız hareketten sonra ilerler.
                    if (!_b.Holder.Carrying) SyncBallPosition();
                    break;
                case BallState.Flight: FlightTick(); break;
                case BallState.Loose:
                    LooseMove(Dt);
                    if (OutOfPlay()) break;
                    TryLoosePickup();
                    break;
                case BallState.Dead:
                    if (_pendingKickOff)
                    {
                        // gol sonrası: sevinç bitince herkes santra yerine YÜRÜR (top da ortaya taşınır); herkes yerine varınca ya da en geç 20 sn sonra başlama vuruşu — ışınlanma yok
                        if (!_kickOffWalk) { if (_tm >= _restartAt) BeginKickOffWalk(_restartTeam); }
                        else { DeadBallTravel(); if (_tm >= _walkUntil || _all.All(p => !p.OnPitch || Dist(p.X, p.Y, Gx(p.Team, p.KX), Gy(p.Team, p.KY)) < 1.5)) { _pendingKickOff = _kickOffWalk = false; SetKickOff(_restartTeam, false);
                            if (_c.MatchDeadGoal > 0) { double w0 = _restartAt - _tm; _wasteFrom = _tm; _wasteUntil = _tm + _c.MatchDeadGoal + Math.Max(0, w0 - 3.0); _restartAt += _c.MatchDeadGoal; } } }   // gol sonrası: herkes santra yerine dönünce, vuruştan önce geçen gerçek süre (GameConfig.MatchDeadGoal; ekranda hızlı sarılır, son 3 sn olağan hızda)
                        break;
                    }
                    if (_restart == Restart.Penalty) { PenaltyTick(); break; }   // penaltı: diziliş, vurucunun gelişi, gerilme ve vuruş (kendi akışı)
                    if (_restart != Restart.None)
                    {
                        if (_restart == Restart.FreeKick && _wall.Count > 0) { bool gone = false; foreach (var w in _wall) if (!w.OnPitch) { gone = true; break; } if (gone) RebuildWall(); }
                        DeadBallTravel();
                        // vuruş, vurucu topun 2,5 m'sine gelince (en çok 5 sn ek bekleme): uzaktaki vurucu topa ışınlanmaz, koşarak gelir
                        bool takerReady = _restart == Restart.KickOff || _taker == null || !_taker.OnPitch || Dist(_taker.X, _taker.Y, _restartX, _restartY) < 2.5;
                        if (_restart == Restart.GoalKick && _gkReadyAt < 0 && takerReady && _tm >= _deadEnd) _gkReadyAt = _tm;   // kale vuruşu: top yerinde, kaleci başında — hazırlık başlar
                        if (_restart == Restart.GoalKick && _gkReadyAt >= 0)
                        {
                            double kickAt = _gkReadyAt + _gkHold;
                            if (_gkExtra > 0.05 && _wasteUntil < kickAt) { _wasteFrom = kickAt; _wasteUntil = kickAt + _gkExtra; }   // zaman geçirmenin fazlası hazırlıktan sonra (ekranda hızlı)
                            if (_tm >= kickAt + _gkExtra) ExecuteRestart();
                        }
                        else if (_tm >= _restartAt && (takerReady && SetPieceReady() || _tm >= _restartAt + 5.0 + (_restart == Restart.GoalKick ? _gkHold + _gkExtra : 0))) ExecuteRestart();   // baraj sıraya girmeden / adam tutanlar yerine gelmeden vuruş yapılmaz (aynı 5 sn üst sınırla)
                    }
                    break;
            }
        }

        /// <summary>Sahipsiz topun dt saniyelik hareketi: yuvarlanma, sekme, yavaşlama (oyun dışı ve alma denetimi çağıranda). Tam adımda (Dt) ve boşa inen topun indiği adımın kalanında (FlightResolve → _landRem) kullanılır.</summary>
        private void LooseMove(double dt)
        {
            double k2 = BallK * BallK, g = 9.81 * k2;   // top hızı çarpanı: hız Loose'ta × k, yavaşlama ve yer çekimi × k² → aynı yol, süre / k
            // sekme: havadan gelen top yere çarpıp %55 ile yeniden havalanır (iniş hızı 2 m/s'nin altındaysa yerde kalır), her sekmede alçalır. Yere çarpma anı adımın içinde çözümlenir:
            // yer çekimi yalnız havada geçen süre için uygulanır — adım sonundaki hızla sekme hesaplansaydı top 0,5 m'lik sonsuz bir sekmeye girip saniyelerce yavaşlamadan yuvarlanıyordu
            bool airborne = _b.Z > 0.02 || _b.VZ > 0.1 * BallK; double tRem = dt, tAir = 0;
            while (airborne && tRem > 1e-6)
            {
                double tHit = (_b.VZ + Math.Sqrt(_b.VZ * _b.VZ + 2 * g * Math.Max(0, _b.Z))) / g;   // yere çarpma anı (z + vz·t − ½·g·t² = 0)
                if (tHit >= tRem) { _b.Z += _b.VZ * tRem - 0.5 * g * tRem * tRem; _b.VZ -= g * tRem; tAir += tRem; tRem = 0; }
                else { double vHit = _b.VZ - g * tHit; tAir += tHit; tRem -= tHit; _b.Z = 0; _b.VZ = vHit < -2.0 * BallK ? -vHit * 0.55 : 0; airborne = _b.VZ > 0.1 * BallK; }
            }
            if (_b.Z < 0) _b.Z = 0;
            double sp = Math.Sqrt(_b.VX * _b.VX + _b.VY * _b.VY);
            if (sp <= 0) return;
            // Önce havadaki, sonra yerdeki bölümü hız azalışıyla birlikte hesapla.
            // Adım içinde duran top, oyuncunun kovaladığı v²/(2a) noktasını geçmemeli.
            double speed = sp;
            double Segment(double seconds, double decel)
            {
                if (seconds <= 0 || speed <= 0) return 0;
                double elapsed = decel > 0 ? Math.Min(seconds, speed / decel) : seconds;
                double next = Math.Max(0, speed - elapsed * decel);
                double distance = 0.5 * (speed + next) * elapsed;
                speed = next;
                return distance;
            }
            double travel = Segment(tAir, 0.6 * k2) + Segment(dt - tAir, _b.RollDecel * k2);
            _b.X += _b.VX * (travel / sp); _b.Y += _b.VY * (travel / sp);
            _b.VX *= speed / sp; _b.VY *= speed / sp;
        }

        // Ayaktaki topun motor koordinatları. Ekrandaki daire düzeltmesi ayrı kalır.
        private void HeldBallDir(PS h, out double ux, out double uy)
        {
            double vl = Math.Sqrt(h.VX * h.VX + h.VY * h.VY);
            if (h.Gk || vl < 0.5) { ux = h.Team == 0 ? 1 : -1; uy = 0; return; }
            ux = h.VX / vl; uy = h.VY / vl;
        }
        private static double ReceivingSide(PS p, double fromX, double fromY)
        {
            double dx = fromX - p.X, dy = fromY - p.Y;
            double fx = p.FaceX, fy = p.FaceY;
            if (fx == 0 && fy == 0) fx = p.Team == 0 ? 1 : -1;
            return (fx * dy - fy * dx) / Math.Max(1, Math.Sqrt((fx * fx + fy * fy) * (dx * dx + dy * dy)));
        }

        private void FirstContact(PS p)
        {
            double quality = Clamp((0.65 * p.A.Fm(Attr.FirstTouch) + 0.25 * p.A.Fm(Attr.Technique)
                + 0.10 * p.A.Fm(Attr.Balance) - 1) / 19, 0, 1);
            double spill = Clamp(p.HeavyTouch, 0, 1);
            double ix = _b.FX1 - _b.FX0, iy = _b.FY1 - _b.FY0;
            double len = Math.Max(0.1, Math.Sqrt(ix * ix + iy * iy));
            double pace = Clamp(len / Math.Max(0.1, _b.FT1 - _b.FT0) / 24, 0, 1);
            double speed = Dist(p.VX, p.VY, 0, 0);
            double ux = speed > 1.5 ? p.VX / speed : p.FaceX;
            double uy = speed > 1.5 ? p.VY / speed : p.FaceY;
            if (ux == 0 && uy == 0) ux = p.Team == 0 ? 1 : -1;
            double incoming = Clamp(0.12 + 0.45 * (1 - quality) * pace + spill * 0.60, 0, 1);
            double dx = (1 - incoming) * ux + incoming * ix / len;
            double dy = (1 - incoming) * uy + incoming * iy / len;
            var rival = NearestOutfield(1 - p.Team, p.X, p.Y, 3.0);
            if (rival != null)
            {
                double away = quality * (1 - spill) / Math.Max(1, Dist(p, rival));
                dx += (p.X - rival.X) * away; dy += (p.Y - rival.Y) * away;
            }
            double gap = 0.60 + (1 - quality) * (0.40 + 0.45 * pace) + spill * 1.15;
            double scale = gap / Math.Max(0.25, Math.Sqrt(dx * dx + dy * dy));
            p.TouchX = dx * scale; p.TouchY = dy * scale;
            bool instant = p.NextDecision <= _tm && spill < 0.4;
            double settle = instant ? 0 : 0.12 + (1 - quality) * (0.22 + 0.22 * pace) + 0.48 * spill;
            if (!instant) settle += RhythmGap(p) * (0.045 + 0.075 * pace + (rival != null ? 0.05 : 0));
            p.ControlUntil = _tm + settle;
            // Kontrollü ilk dokunuştan sonra aynı boşluğa adım at. Savunmacı oyundan düşmüş sayılmaz.
            if (rival != null && !instant && !p.Committed && _tm >= p.RunOnUntil && spill < 0.4
                && Gx(p.Team, p.X) < 84 && p.NextDecision > _tm + Dt)
            {
                double norm = Math.Max(0.1, Dist(0, 0, p.TouchX, p.TouchY));
                double x = p.X + 2.5 * p.TouchX / norm, y = p.Y + 2.5 * p.TouchY / norm;
                double clearance = PredictedRoom(_t[1 - p.Team], x, y, 0.6);
                if (x > 2 && x < L - 2 && y > 1 && y < W - 1 && clearance > Dist(p, rival) + 0.35
                    && Nearest(p.Team, x, y, 1.6) == null)
                {
                    double weight = quality * (1 - spill) * Clamp((3 - Dist(p, rival)) / 1.5, 0, 1);
                    p.TX += weight * (x - p.TX);
                    p.TY += weight * (y - p.TY);
                }
            }
            p.NextDecision = Math.Max(p.ControlUntil, p.NextDecision + (instant ? 0 : 0.32 * (0.55 - quality) + 0.35 * spill));
        }

        private void DribbleBall(PS h, double ux, double uy)
        {
            if (h.TapAt == _tm) return;
            double speed = Dist(h.VX, h.VY, 0, 0);
            double running = Clamp((speed - 1) / 6, 0, 1);
            double skill = (2 * h.A.Fm(Attr.Dribbling) + h.A.Fm(Attr.Technique) + h.A.Fm(Attr.Balance)) / 80.0;
            var defender = NearestOutfield(1 - h.Team, h.X, h.Y, 4.0);
            double crowd = defender == null ? 0 : Clamp((4 - Dist(h, defender)) / 2.2, 0, 1);
            bool rolling = _tm - h.TapAt <= Dt;
            h.TapAt = _tm;
            if (rolling)
            {
                double decel = Math.Max(0, 1 - Dt * 1.8 / Math.Max(0.1, Dist(h.RollX, h.RollY, 0, 0)));
                _b.X += h.RollX * Dt * (1 + decel) / 2;
                _b.Y += h.RollY * Dt * (1 + decel) / 2;
                h.RollX *= decel; h.RollY *= decel;
                h.TapStride += Dist(h.X, h.Y, h.X0, h.Y0);
                double gap = Dist(h.X, h.Y, _b.X, _b.Y);
                if (gap > 3.1 || gap > 1.55 && CanStealTouch(h))
                {
                    Loose(_b.X, _b.Y, h.RollX / BallK, h.RollY / BallK, h.Team);
                    if (!OutOfPlay()) TryLoosePickup();
                    return;
                }
                if (gap > 0.65 && gap < 2.25 && h.TapStride < 1.15 + 3.4 * running - crowd
                    && (_b.X - h.X) * ux + (_b.Y - h.Y) * uy > 0.45
                    && _b.X > 0.2 && _b.X < L - 0.2 && _b.Y > 0.2 && _b.Y < W - 0.2) return;
            }
            h.TapStride = 0;
            double reach = 0.74 + running * (1.0 + 0.64 * (1 - skill)) * (1 - 0.65 * crowd);
            double side = h.P.PreferredFoot == Foot.Left ? -1.0 : 1.0;
            if (defender != null && crowd > 0.25)
                side = (defender.Y - h.Y) * ux - (defender.X - h.X) * uy > 0 ? -1 : 1;
            else if (h.TapSide != 0 && h.P.WeakFoot >= 3) side = -h.TapSide;
            h.TapSide = (int)side;
            double lateral = side * (0.18 + 0.26 * crowd * skill);
            _b.X = Clamp(h.X + ux * reach - uy * lateral, 0.2, L - 0.2);
            _b.Y = Clamp(h.Y + uy * reach + ux * lateral, 0.2, W - 0.2);
            _b.Z = 0;
            double roll = speed + running * (0.8 - 0.6 * skill);
            h.RollX = ux * roll; h.RollY = uy * roll;
        }

        private bool CanStealTouch(PS h)
        {
            var d = NearestOutfield(1 - h.Team, _b.X, _b.Y, 0.85);
            return d != null && _tm >= d.BeatenUntil && _tm >= d.DuelUntil;
        }

        private void SyncBallPosition()
        {
            if (_b.State == BallState.Held && _b.Holder != null && _b.Holder.OnPitch)
            {
                var h = _b.Holder; HeldBallDir(h, out double ux, out double uy);
                if (h.Throwing) { _b.X = Clamp(h.X, 0.2, L - 0.2); _b.Y = Clamp(h.Y, 0.2, W - 0.2); _b.Z = 0; return; }
                if (!h.Gk && h.ReceivedFrom >= 0 && (_tm < h.ControlUntil || _tm == h.ReceivedAt))
                {
                    _b.X = Clamp(h.X + h.TouchX, 0.2, L - 0.2);
                    _b.Y = Clamp(h.Y + h.TouchY, 0.2, W - 0.2);
                    _b.Z = 0;
                    return;
                }
                if (h.Carrying && !h.Gk && _restart == Restart.None)
                {
                    DribbleBall(h, ux, uy);
                    return;
                }
                _b.X = Clamp(h.X + ux * 1.4, 0.2, L - 0.2); _b.Y = Clamp(h.Y + uy * 1.4, 0.2, W - 0.2); _b.Z = 0;
            }
            else if (_kick && _b.State == BallState.Flight)
            {
                _b.X = _b.FX0; _b.Y = _b.FY0; _b.Z = 0;
            }
        }

        /// <summary>Ölü top yol üstünde ilerler (kilometre taşları arası doğrusal).</summary>
        private void DeadBallTravel()
        {
            if (_deadPath.Count < 2) return;
            var last = _deadPath[_deadPath.Count - 1];
            if (_tm >= last.t) { _b.X = last.x; _b.Y = last.y; return; }
            for (int i = 1; i < _deadPath.Count; i++)
            {
                var a = _deadPath[i - 1]; var b = _deadPath[i];
                if (_tm > b.t) continue;
                double u = b.t <= a.t ? 1 : Clamp((_tm - a.t) / (b.t - a.t), 0, 1);
                _b.X = a.x + (b.x - a.x) * u; _b.Y = a.y + (b.y - a.y) * u; return;
            }
        }

        private double _segX0, _segY0, _segU; private bool _flightPending;
        private double _landRem;   // boşa inen topun, indiği adımda yuvarlanacağı kalan süre (sn; FlightResolve yazar, Step kullanır)
        /// <summary>Uçuştaki top ilerletilir; kesme ve varış oyuncular hareket ettikten sonra çözülür (<see cref="FlightResolve"/>): rakibin topla kesişmesi, ekranın da gösterdiği gibi, adım başı → adım sonu doğrusal yolunda aranır.</summary>
        private void FlightTick()
        {
            double u = _b.FT1 <= _b.FT0 ? 1 : Clamp((_tm - _b.FT0) / (_b.FT1 - _b.FT0), 0, 1);
            double u0 = _b.FT1 <= _b.FT0 ? 1 : Clamp((_tm - Dt - _b.FT0) / (_b.FT1 - _b.FT0), 0, 1);
            _segX0 = _b.FX0 + (_b.FX1 - _b.FX0) * u0; _segY0 = _b.FY0 + (_b.FY1 - _b.FY0) * u0;   // bir önceki adımdaki yer (pas çizgisi üstünde): top adımda 7 m gider, kesme topun geçtiği parçaya bakar
            _b.X = _b.FX0 + (_b.FX1 - _b.FX0) * u; _b.Y = _b.FY0 + (_b.FY1 - _b.FY0) * u;
            // Duran top ortasında ayak kavisi uçuşun iki ucunda sıfırdır. Müdahale de aynı yayı izler.
            if (_b.IsCross && _b.Lofted && _b.CrossBend != 0)
            {
                double dx = _b.FX1 - _b.FX0, dy = _b.FY1 - _b.FY0;
                double before = 4 * u0 * (1 - u0) * _b.CrossBend, now = 4 * u * (1 - u) * _b.CrossBend;
                _segX0 -= dy * before; _segY0 += dx * before;
                _b.X -= dy * now; _b.Y += dx * now;
            }
            _b.Z = _b.Throw ? ThrowApex() * DMath.Sin(u * Math.PI) : _b.Chip && _b.IsShot ? 4.5 * DMath.Pow(u, 1.3) : _b.Lofted || _b.Chip ? ApexZ() * DMath.Sin(u * Math.PI) : (_b.IsShot ? 0.6 : 0.3) * DMath.Sin(u * Math.PI);   // taç: elden alçak yay (1,6–3 m), ekranda havada görünür   // üstten kaçan şut yükselmeye devam eder (kale çizgisinde ~3,5 m: üstünden aşar)
            if (_b.IsShot && _shotHeight > 0) _b.Z = _b.Lofted
                ? FreeKickZ(_freeKickHeight, u * _freeKickFraction)
                : u * _shotHeight + 0.32 * DMath.Sin(u * Math.PI);
            _segU = u; _flightPending = true;
        }

        /// <summary>Havadan topun tepe yüksekliği uçuş uzaklığıyla: havadan pas / orta / uzaklaştırma 0,13 × uzaklık (2–5 m; 15 m'lik top 2 m, 40 m'lik top 5 m), aşırtma 0,10 × uzaklık (2,2–3,5 m; rakibin üstünden aşar) — kısa top balon gibi şişip inmez, uzun top yükselir.</summary>
        /// <summary>Taç atışının tepe yüksekliği: 0,12 × uzaklık, 1,6–3,0 m (10 m'lik taç 1,6 m, 25 m'lik 3 m) — ekranda top yükselip büyür, gölgesi yerde kalır: elden atıldığı okunur.</summary>
        private double ThrowApex() => Clamp(0.12 * Dist(_b.FX0, _b.FY0, _b.FX1, _b.FY1), 1.6, 3.0);
        private double ApexZ()
        {
            double d = Dist(_b.FX0, _b.FY0, _b.FX1, _b.FY1);
            return _b.Lofted ? Clamp(0.13 * d, 2.0, 5.0) : _b.Chip ? Clamp(0.10 * d, 2.2, 3.5) : 0;
        }

        // 12 referans düzeyi. Bu değer teknik yeteneğin yerine geçmez.
        // Atanmamış gizli nitelik nötrdür. Rövanşta toplam skora bakılır.
        private static double Personality(PS p, HiddenAttr key)
        {
            var hidden = p.P.Hidden;
            return hidden == null || hidden[key] == 0 ? 0 : (hidden.Fm(key) - 10) / 10.0;
        }

        private double Occasion(PS p, bool penalty)
        {
            int margin = _r.HomeGoals - _r.AwayGoals;
            if (_ko != null) margin += _ko.HomeCarry - _ko.AwayCarry;
            double late = Math.Abs(margin) <= 1 ? Clamp(1 - (_r.TotalSeconds - _tm) / 900.0, 0, 1) : 0;
            // Baskı niteliği, aynı ortamda kimin sakin kalacağını belirler.
            // Yüksek seyirci doluluğu özellikle deplasmanda ve yakın skorda hissedilir.
            double crowd = HomeFill * (p.Team == 0 ? 0.10 : 0.30) * (Math.Abs(margin) <= 1 ? 1 : 0.35);
            double pressure = penalty ? 1 : late + (1 - late) * crowd;
            // Aynı maç hem derbi hem final olabilir. En yüksek ağırlık kullanılır.
            double big = _t[0].In.Final ? 1 : _derby ? 0.70 : 0;
            if (_ko != null) big = Math.Max(big, 0.50);
            if (big > 0) big += (1 - big) * pressure;
            if (pressure == 0 && big == 0) return 0;
            return 0.65 * pressure * Personality(p, HiddenAttr.Pressure)
                + 0.45 * big * Personality(p, HiddenAttr.ImportantMatches);
        }

        private double ComposureEdge(PS p) =>
            Clamp((p.A.Fm(Attr.Composure) - 12 + Occasion(p, false)) / 10.0, -1, 1);

        // Hemen yanındaki rakip ve önümüzdeki 0,35 sn içinde yaklaşacak rakip aynı tehdit değil.
        // Göreli hareketi kullan, birbirine paralel koşanları yaklaşan presçi sayma.
        private double ClosingPressure(PS h)
        {
            double peak = 0;
            foreach (var o in _t[1 - h.Team].Pitch)
            {
                if (_tm < o.BeatenUntil || (o.Gk && !KeeperReady(o))) continue;
                double x = o.X - h.X, y = o.Y - h.Y;
                double d2 = x * x + y * y;
                if (d2 > 81) continue;
                if (d2 <= 1.5 * 1.5) return 1;
                double vx = o.VX - h.VX, vy = o.VY - h.VY;
                double d = Math.Sqrt(d2);
                double t = Clamp(-(x * vx + y * vy) / Math.Max(0.01, vx * vx + vy * vy), 0, 0.35);
                double closing = t > 0 ? Dist(x + t * vx, y + t * vy, 0, 0) : d;
                peak = Math.Max(peak, Math.Max(3 - d, 0.65 * Math.Min(1.5, 3 - closing)) / 1.5);
            }
            return peak;
        }

        private void FlightResolve()
        {
            if (!_flightPending) return; _flightPending = false;
            if (_b.State != BallState.Flight) return;
            double u = _segU, px0 = _segX0, py0 = _segY0;
            if (_b.IsShot)
            {
                if (u >= 1) ShotLanded();
                return;
            }
            // yerden pas rakibin içinden geçmez: topun bu adımda geçtiği çizgiye 1,2 m içinde olan rakibe top çarpar (MatchInterceptBody), 1,6 m'ye kadar uzanıp keser (MatchInterceptNear × savunma niteliği), 2,4 m'ye kadar son uzanış (MatchInterceptFar × nitelik); uzanan her rakip pas başına bir kez dener
            // savunmacının yeri pas okuma payıyla (ReadK) sayılır: top hızlandı diye pasın önüne geçme süresi kısalmaz
            if (!_b.Lofted && !_b.Chip || u > 0.8)
            {
                var att = _t[_b.LastTeam]; double readK = _b.Lofted || _b.Chip ? 0 : ReadK, flLen = Dist(_b.FX0, _b.FY0, _b.FX1, _b.FY1);   // pas okuma payı yalnız yerden pasta (havadan topun inişi hava düellosu / varış kuralıyla çözülür)
                foreach (var d in _t[1 - _b.LastTeam].Pitch)
                {
                    if (_b.Z > 1.6) break;
                    // Ceza alanına inen yüksek orta için tek müdahale kararı KeeperClaim'de verilir.
                    if (d.Gk && (!KeeperReady(d) || KeeperCross(d.Team))) continue;
                    // yalnızca topun bu adımda geçtiği parçanın üstünde (önünde) olan rakip: topun arkasından koşan yetişemez
                    double svx = _b.X - px0, svy = _b.Y - py0, sl2 = svx * svx + svy * svy; if (sl2 < 0.01) continue;
                    double tproj = ((d.X0 - px0) * svx + (d.Y0 - py0) * svy) / sl2; if (tproj < 0.0 || tproj > 1.0) continue;
                    // rakibin topun o noktadan geçtiği andaki yeri: adım başı → adım sonu yolunda (ekran da aynı doğrusal yolu gösterir: top dairenin içinden geçiyorsa motor da görür)
                    double dxT = d.X0 + (d.X - d.X0) * tproj, dyT = d.Y0 + (d.Y - d.Y0) * tproj;
                    // pas okuma payı: pasın çıkışından topun bu noktaya varışına kadar geçen süre τ; top hızı 1 olsaydı savunmacı τ × (k − 1) sn daha koşmuş olurdu — o kadar ilerisi sayılır (koştuğu yöne; duran savunmacıya pay yok)
                    if (readK > 0 && flLen > 0.1) { double lead = readK * (_b.FT1 - _b.FT0) * Dist(_b.FX0, _b.FY0, px0 + svx * tproj, py0 + svy * tproj) / flLen / Dt; dxT += (d.X - d.X0) * lead; dyT += (d.Y - d.Y0) * lead; }
                    double tp2 = Clamp(((dxT - px0) * svx + (dyT - py0) * svy) / sl2, 0, 1);
                    double dd = Dist(dxT, dyT, px0 + svx * tp2, py0 + svy * tp2);
                    if (dd > 2.4) continue;
                    if (Dist(dxT, dyT, _b.FX0, _b.FY0) < 1.0) continue;
                    // havadan ortada inişe yakın (son %20, 1,6 m'nin altı) savunmacının topa uzanması: 3 m içinde hücumcu varsa serbest kesme değil hava düellosu (varışta çözülür) — eskiden ceza sahasındaki ortaların %45'i düellosuz uzaklaştırılıyordu
                    if (_b.IsCross && _b.Lofted) { var na = Nearest(_b.LastTeam, dxT, dyT, 3.0); if (na != null && na != _b.Passer && !na.Gk) continue; }   // topun ÇIKIŞ noktasının üstündeki (1 m) presçi: top ayaktan yanından çıkar (perdeleme); 1 m'den uzaktaki her rakip hattın üstündeyse topa çarpar — LaneOpen aynı kuralla hattı kapalı sayar
                    if (_b.Receiver != null && Dist(d, _b.Receiver) < 2.0)
                    {
                        // alıcının dibindeki markajcı: alıcının hizasında ya da arkasındaysa kesmez (kontrol düellosu); pas hattında alıcının ÖNÜNDEYSE top ona çarpar
                        double fvx = _b.FX1 - _b.FX0, fvy = _b.FY1 - _b.FY0, fl = Math.Sqrt(fvx * fvx + fvy * fvy);
                        double sD = ((dxT - _b.FX0) * fvx + (dyT - _b.FY0) * fvy) / Math.Max(0.1, fl), sR = ((_b.Receiver.X - _b.FX0) * fvx + (_b.Receiver.Y - _b.FY0) * fvy) / Math.Max(0.1, fl);   // pas hattı boyunca konum
                        if (fl < 0.1 || sD >= sR - 0.8) continue;
                    }
                    bool body = dd < 1.2;   // top gövdesinden (daire yarıçapı 1,15 m) geçiyor: fiziksel engel — geçilmiş sayılsa da, daha önce uzanıp kaçırmış olsa da top ona çarpar
                    if (!body)
                    {
                        if (_tm < d.BeatenUntil || _b.Rolled.Contains(d)) continue;
                        _b.Rolled.Add(d);
                        if (Diag) { DbgIcpt[5]++; if (_t[d.Team].Antic.ContainsKey(d)) DbgIcpt[6]++; }
                    }
                    double q = MatchRatings.Logistic(0.13 * (Eff(d, d.Comp[(int)Comp.Defend]) - 10));
                    double p = body ? _c.MatchInterceptBody : dd < 1.6 ? _c.MatchInterceptNear * q : _c.MatchInterceptFar * q;   // gövdesine çarpar (1,2 m) · uzanır (1,6 m; savunma niteliği kadar) · son uzanış (2,4 m) — GameConfig
                    if (Rnd() < p)
                    {
                        if (Diag) { DbgIcpt[body ? 0 : dd < 1.6 ? 1 : 2]++; if (_t[d.Team].Antic.ContainsKey(d)) DbgIcpt[7]++; }
                        d.Rec.DuelsWon++; d.Rec.Points += 0.03; _t[d.Team].Stats.Interceptions++; if (_b.Passer != null) { _b.Passer.Rec.DuelsLost++; _b.Passer.Rec.Points -= 0.02; }
                        // TOP DEĞDİĞİ YERDEN SEKER (karar — Motor §6.2): kesme, topun bu adımda geçtiği parçanın savunmacıya en yakın noktasında olur; top oraya alınır — sekme, uzaklaştırma ve kapma oradan başlar.
                        // Adım sonundaki yerinde bırakılırsa (top adımda ≈ 9 m gider) top savunmacının metrelerce ilerisinde, boşlukta yön değiştirir. Zar çekmez.
                        _b.X = px0 + svx * tp2; _b.Y = py0 + svy * tp2;
                        if (Diag) { double cd = Dist(_b.X, _b.Y, d.X, d.Y); System.Threading.Interlocked.Increment(ref DbgCut[0]); System.Threading.Interlocked.Add(ref DbgCut[1], (long)(cd * 100)); if (cd > 3) System.Threading.Interlocked.Increment(ref DbgCut[2]); if (cd > 5) System.Threading.Interlocked.Increment(ref DbgCut[3]); }
                        InterceptedPassReaction();
                    _intercept = d.P.Id; FlightEnd(3, -1, dd);
                        Emit(MatchEventType.Interception, att.Index, lane: LaneOf(att.Index, _b.Y), phase: PhaseOf(att.Index, _b.X), player: _b.Passer?.P.Id ?? -1, other: d.P.Id, success: false, text: _chain != null && _chain.Highlight >= 1 ? $"Intercepted by {Surname(d.P.Name)}" : "");
                        if (body) DefenderWon(d, 0.35, (d.Team == 0 ? 1 : -1) * 2.5 + Gauss() * 2.0, Gauss() * 3.0, 1);   /* gövdeye çarpan top rastgele seker */
                        else
                        {
                            // Uzanma tek başına kontrollü oynama sayılmaz.
                            if (_tm - _b.FT0 >= 0.65 && _b.Z < 1 && dd < 1.6 && _tm >= d.DuelUntil)
                                ClearOffside();
                            var sq = Squirt(); DefenderWon(d, Range(_c.MatchInterceptKeep, 0.55), sq.vx, sq.vy, 1);
                        }   // uzanıp kesen çoğunlukla ayağına alır (MatchInterceptKeep); alamazsa top açığa seker
                        return;
                    }
                }
            }
            if (u < 1) return;
            // varış: alıcı yakındaysa kontrol; havadan topta en yakın rakiple hava düellosu
            var r = _b.Receiver;
            if (r != null && r.Gk && !KeeperReady(r)) r = null;
            int defending = 1 - _b.LastTeam;
            double radius = _b.Lofted ? 3.0 : 2.6;
            var oppNear = Nearest(defending, _b.X, _b.Y, radius);
            if (oppNear != null && oppNear.Gk && (!KeeperReady(oppNear) || KeeperCross(defending)))
                oppNear = NearestOutfield(defending, _b.X, _b.Y, radius);
            // ortada topa en yakın hücumcu topa gider (adres olarak seçilen kafacı değil): ceza sahasındaki kim yakınsa o atlar — eskiden adres 3,2 m'den uzaktaysa yanındaki arkadaşı dururken top savunmacıya kalıyordu (ortaların %60'ı düellosuz uzaklaştırılıyordu)
            if (_b.IsCross && _b.LastTeam >= 0) { var nr = Nearest(_b.LastTeam, _b.X, _b.Y, 4.0); if (nr != null && !nr.Gk && nr != _b.Passer && (r == null || Dist(nr.X, nr.Y, _b.X, _b.Y) < Dist(r.X, r.Y, _b.X, _b.Y))) r = nr; }
            // hava düellosu: ortada her zaman; havadan pasta yalnızca rakip topa alıcı kadar yakınsa (1 m pay) — top önce alıcının ayağına düşüyorsa düello değil kontrol
            // Bekleyen ofsayt: pas ofsayttaki alıcıya ulaştı (topa oynayacak — hava topuna çıkacak ya da kontrol edecek): düdük
            if (r != null && r.OnPitch && Dist(r.X, r.Y, _b.X, _b.Y) < 3.2 && OffsideTouch(r)) return;   // geç bayrakta oyun sürer (LateStart)
            bool shortThrow = _b.Throw && Dist(_b.FX0, _b.FY0, _b.FX1, _b.FY1) < _c.MatchThrowAerialFrom;   // kısa taç (15 m altı) ayağa / göğse gelir: hava düellosu değil kontrol; uzun taç ceza sahasına kafa topu
            // KALECİ HAVA TOPUNDA (karar): kendi ceza sahasına havadan inen topun (orta, korner, uzun top, uzun taç) MatchKeeperClaimReach m içindeki kaleci topa ELİYLE çıkar — saha oyuncusu gibi kafa düellosuna
            // girmez (KeeperClaim: tutar, yumruklar ya da ıskalar). Iskalarsa top öteki oyuncular arasında çözülür (kaleci düelloda sayılmaz) ve kale bir süre boştur (FlapUntil).
            if (_b.Lofted && !shortThrow && _b.LastTeam >= 0 && _c.MatchKeeperClaimReach > 0)
            {
                var gkD = _t[1 - _b.LastTeam].Gk;
                if (gkD != null && CanClaim(gkD))
                {
                    if (KeeperClaim(gkD)) return;
                    oppNear = NearestOutfield(1 - _b.LastTeam, _b.X, _b.Y, 3.0);
                }
            }
            if (_b.Lofted && !shortThrow && r != null && r.OnPitch && Dist(r.X, r.Y, _b.X, _b.Y) < (_b.IsCross ? 4.0 : 3.2) && oppNear != null && (_b.IsCross || Dist(oppNear.X, oppNear.Y, _b.X, _b.Y) < Dist(r.X, r.Y, _b.X, _b.Y) + 1.6))   // ortada hücumcu topa 4 m'den atlar (koşarak gelir)
            {
                double pa = MatchRatings.Logistic(0.13 * (Eff(r, r.Comp[(int)Comp.Aerial]) - Eff(oppNear, oppNear.Comp[(int)Comp.Aerial])) - (_b.IsCross ? (_b.Chance == ChanceType.Corner ? _c.MatchCornerAerialBias : 0.60) : 0.4));   // savunan hava topunda avantajlı (ortada: eşit oyuncuda hücumcu %35; kornerde koşarak gelen hücumcu %39 — 0,75 / 0,55'ti: ortaların yalnız %11'i şuta dönüyordu, gerçek ~%20)
                bool ok = Rnd() < pa; FlightEnd(ok ? 1 : 2, Dist(r.X, r.Y, _b.X, _b.Y), Dist(oppNear.X, oppNear.Y, _b.X, _b.Y));
                if (Diag && !_b.IsCross) { DbgDir[_b.LastTeam, 7]++; if (ok) DbgDir[_b.LastTeam, 8]++; }
                Emit(MatchEventType.LongBall, _b.LastTeam, lane: LaneOf(_b.LastTeam, _b.Y), phase: PhaseOf(_b.LastTeam, _b.X), player: r.P.Id, other: oppNear.P.Id, success: ok);
                if (ok) { r.Rec.DuelsWon++; oppNear.Rec.DuelsLost++; r.Rec.Points += 0.03; oppNear.Rec.Points -= 0.02; _t[_b.LastTeam].PassesOk++; if (Diag) DbgFootOk(); if (Diag) { if (_b.Rushed) DbgTempo[_b.LastTeam, 8]++; if (_b.Switch) DbgWidth[_b.LastTeam, 4]++; if (_b.Central) DbgWidth[_b.LastTeam, 9]++; } if (KeepFrames) PassLog.Add(((float)_tm, (byte)_b.LastTeam, true)); if (_b.IsCross && HeaderChance(r)) return; Gain(r, false); }
                else { oppNear.Rec.DuelsWon++; r.Rec.DuelsLost++; oppNear.Rec.Points += 0.03; r.Rec.Points -= 0.02; if (_b.IsCross || Rnd() < 0.65) Clearance(oppNear); else Loose(_b.X, _b.Y, Gauss() * 2.5, Gauss() * 2.5, oppNear.Team, 1.6, 1.5, 2); }   // ikinci top: kafadan seken top havada   // kaybedilen hava topu: üçte biri ikinci top
                return;
            }
            if (r != null && r.OnPitch && Dist(r.X, r.Y, _b.X, _b.Y) < 3.0 && !(_b.Rushed && oppNear != null && Dist(oppNear.X, oppNear.Y, _b.X, _b.Y) < Dist(r.X, r.Y, _b.X, _b.Y)))   // aceleye gelen pas rakibin ayağına gitmişse top onundur (alıcı yetişmiş olsa da)
            {
                double od = oppNear == null ? 99 : Dist(oppNear, r);
                // varışta rakibin ayağı topun üstündeyse (1 m) top ona da çarpar: üçte bir onun (savunma niteliğine göre; alıcı topa daha yakın) — pas markajcının dairesinin içinden alıcıya geçmez
                if (oppNear != null && !_b.Lofted && Dist(oppNear.X, oppNear.Y, _b.X, _b.Y) < 1.0)
                {
                    double pw = 0.7 * MatchRatings.Logistic(0.10 * (Eff(oppNear, oppNear.Comp[(int)Comp.Defend]) - Eff(r, r.Comp[(int)Comp.Carry])));
                    if (Rnd() < pw) { if (Diag) DbgIcpt[3]++; InterceptedPassReaction(); FlightEnd(3, Dist(r.X, r.Y, _b.X, _b.Y), Dist(oppNear.X, oppNear.Y, _b.X, _b.Y)); _intercept = oppNear.P.Id; _t[oppNear.Team].Stats.Interceptions++; Emit(MatchEventType.Interception, _b.LastTeam, lane: LaneOf(_b.LastTeam, _b.Y), phase: PhaseOf(_b.LastTeam, _b.X), player: _b.Passer?.P.Id ?? -1, other: oppNear.P.Id, success: false, text: _chain != null && _chain.Highlight >= 1 ? $"Intercepted by {Surname(oppNear.P.Name)}" : ""); DefenderWon(oppNear, Range(_c.MatchInterceptKeep, 0.5), Gauss() * 2.5, Gauss() * 2.5, 3); return; }
                }
                // Hızlı, havadan veya ters taraftan gelen topun kontrolü daha güç. Beceriyi sadece hata payına uygula.
                double flightM = Dist(_b.FX0, _b.FY0, _b.FX1, _b.FY1);
                double incoming = flightM / Math.Max(0.1, _b.FT1 - _b.FT0);
                // Gelen topun tarafı, takımın hücum yönü yerine alıcının gövdesine göre ölçülür.
                double lateral = ReceivingSide(r, _b.FX0, _b.FY0);
                double weakSide = Clamp(r.P.PreferredFoot == Foot.Left ? lateral : -lateral, 0, 1);
                double awkward = weakSide * Math.Max(0, 5 - r.P.WeakFoot) / 4.0;
                double difficulty = Clamp((incoming - 12) / 10, 0, 1) + (od < 3 ? 0.7 : 0) + (_b.Lofted || _b.Chip ? 0.7 : 0);
                double touch = Execution(r, 0.65 * r.A.Fm(Attr.FirstTouch) + 0.35 * r.A.Fm(Attr.Technique),
                    Clamp((4 - od) / 2.5, 0, 1));
                // Yalnız rakibin getirdiği ek kontrol kaybını değiştir. Sert top, zayıf ayak ve
                // ilk dokunuş becerisi üzerindeki etkiler ayrıca hesaplanıyor.
                double contactLoss = od < 1.5 ? 0.35 : od < 3.0 ? 0.15 : 0;
                double ctrl = 0.97 * (1 - contactLoss * (1 - 0.22 * ComposureEdge(r))) * (Gx(r.Team, r.X) > 84 && od < 3.0 ? 0.85 : 1.0)
                    * (_b.Lofted && !_b.Chip && od < 4.0 ? 0.80 : 1.0) * (_b.Chip ? 0.78 : 1.0);
                double error = (1 - ctrl) * Clamp(1 + (12 - touch) * (0.022 + 0.009 * difficulty), 0.55, 1.55)
                    + 0.008 * difficulty + 0.043 * awkward * Math.Min(1, difficulty);
                if (!_b.IsCross && _b.Passer != null && _b.Passer.Team == r.Team) error *= 1 + 0.4 * (_t[r.Team].D.Tempo - 0.5);
                ctrl = Clamp(1 - error * (1 - r.Prep.Control), 0.02, 0.999);
                OnSkillSample?.Invoke(r.P.Id, "WeakFoot", ctrl);
                double roll = Rnd();
                bool lowCross = oppNear == null && VolleyWindow(r);
                bool volley = lowCross && Rnd() < VolleyChoice(r);
                if (volley || roll < ctrl)
                {
                    FlightEnd(0, Dist(r.X, r.Y, _b.X, _b.Y), od); _t[_b.LastTeam].PassesOk++;
                    if (Diag) { DbgFootOk(); if (_b.Rushed) DbgTempo[_b.LastTeam, 8]++; if (_b.Switch) DbgWidth[_b.LastTeam, 4]++; if (_b.Central) DbgWidth[_b.LastTeam, 9]++; }
                    if (KeepFrames) PassLog.Add(((float)_tm, (byte)_b.LastTeam, true));
                    PressBeaten();
                    if (volley)
                    {
                        _b.State = BallState.Held; _b.Holder = r; _b.LastTeam = r.Team;
                        r.ReceivedAt = _tm; r.CarryM = 0;
                        r.AssistFromX = Gx(r.Team, _b.FX0); r.AssistFromY = Gy(r.Team, _b.FY0);
                        Shoot(r, ChanceType.BoxShot, _b.Assist);
                        return;
                    }
                    if (_b.IsCross && !lowCross && HeaderChance(r)) return;
                    Gain(r, false, TouchExposure(ctrl - roll, touch, difficulty, awkward));
                    return;
                }
            }
            if (oppNear != null && Dist(oppNear.X, oppNear.Y, _b.X, _b.Y) < (_b.IsCross || Gx(1 - _b.LastTeam, _b.X) < 21 ? 2.6 : 1.8)) { if (Diag && !_b.IsCross && !_b.Lofted) DbgIcpt[4]++; FlightEnd(3, r != null ? Dist(r.X, r.Y, _b.X, _b.Y) : -1, Dist(oppNear.X, oppNear.Y, _b.X, _b.Y)); if (_b.IsCross) Clearance(oppNear); else Gain(oppNear, true); return; }
            {
                FlightEnd(4, r != null ? Dist(r.X, r.Y, _b.X, _b.Y) : -1, oppNear != null ? Dist(oppNear.X, oppNear.Y, _b.X, _b.Y) : -1);
                double ft = Math.Max(0.5, (_b.FT1 - _b.FT0) * BallK), keep = _b.Lofted || _b.Chip ? Range(_c.MatchLoftedLandKeep, 0.45) : Range(_c.MatchLooseKeep, 0.25);   // uçuş süresi çarpansız birimde (Loose hızları × k yapar); yerden pas boşa gidince top hızının MatchLooseKeep payıyla yuvarlanmayı sürdürür (eskiden 0,25: varış noktasında "löp" diye duruyordu)
                double hz = ApexZ();
                double landAt = _b.FT1;
                Loose(_b.X, _b.Y, (_b.FX1 - _b.FX0) / ft * keep, (_b.FY1 - _b.FY0) / ft * keep, _b.LastTeam, 0, hz > 0 ? 0.55 * Math.PI * hz / ft : 0, landAt == _crossBlockT1 ? 1 : r != null && Dist(r.X, r.Y, _b.X, _b.Y) < 3.0 ? 4 : 5);
                _landRem = Clamp(_tm - landAt, 0, Dt);   // top varış anında (FT1, adımın içinde) indi: adımın kalanı kadar yuvarlanır (Step) — iniş noktasında adım sonunu bekleyip sonra birden hızlanmaz   // havadan gelen top yere çarpıp seker (iniş hızının %55'i)
            }
        }

        private PS PressAtRelease(PS h)
        {
            PS nearest = null;
            double range = 5.5;
            foreach (var p in _t[1 - h.Team].Pitch)
            {
                if (!p.Pressing || p.Gk || _tm < p.BeatenUntil) continue;
                double d = Dist(p, h);
                if (d < range) { nearest = p; range = d; }
            }
            return nearest;
        }

        private void PressBeaten()
        {
            var h = _b.Passer;
            if (h == null || _b.IsCross || _b.Throw || _b.Receiver == null) return;
            double x0 = Gx(h.Team, _b.FX0), x1 = Gx(h.Team, _b.FX1), along = x1 - x0;
            bool switched = Math.Abs(_b.FY1 - _b.FY0) >= 25 && along >= -4;
            if (along < 4 && !switched) return;
            var def = _t[1 - h.Team];
            bool counter = _c.MatchBreakTurn > 0 && along >= _c.MatchBreakPass && BreakOn(h.Team);
            int passed = 0;
            foreach (var d in def.Pitch)
            {
                if (d.Gk || Gx(h.Team, d.X) >= x1 - 2) continue;
                double dist = Dist(d.X, d.Y, _b.FX0, _b.FY0);
                if (along >= 4 && dist < 3.5) d.BeatenUntil = Math.Max(d.BeatenUntil, _tm + 1.2);
                if (Gx(h.Team, d.X) <= x0 - 2) continue;
                passed++;
                if (counter && dist <= along + 2)
                    d.BeatenUntil = Math.Max(d.BeatenUntil, _tm + _c.MatchBreakTurn);
            }
            if (_b.PressedBy == null || (!switched && passed < 2)) return;
            bool shortExit = along < _c.MatchPressBreakPass;
            if (shortExit && !switched && Math.Abs(_b.FY1 - _b.FY0) < 3) return;
            OpenTransition(h, _b.PressedBy, _b.FX1, _b.FY1, switched, shortExit ? 4 : 2.5);
        }

        // Pas veya çalımla baskıdan çıkıldı. Alıcı kapalıysa veya rakip yerleşikse geçiş yok.
        private void OpenTransition(PS h, PS presser, double x, double y, bool switched, double space)
        {
            if (_c.MatchPressBreakMen <= 0 || (_pressBrokenTeam == h.Team && _tm - _pressBrokenAt < _pressBrokenFor)) return;
            var def = _t[1 - h.Team];
            double aggr = Clamp((def.D.Press - 0.5) * 2, 0, 1);
            if (_tm - _turnoverAt < 2.0 + 4.0 * def.D.CounterPress)
                aggr = Math.Max(aggr, Clamp((def.D.CounterPress - 0.5) * 2, 0, 1));
            if (aggr <= 0) return;
            int behind = 0;
            double depth = Gx(h.Team, x);
            foreach (var d in def.Pitch)
            {
                if (d.Gk) continue;
                double delta = depth - Gx(h.Team, d.X);
                if (delta < 1 && Dist(d.X, d.Y, x, y) < space) return;
                if (delta > 1 || (switched && delta > -4 && Math.Abs(d.Y - y) > 20)) behind++;
            }
            if (behind < _c.MatchPressBreakMen) return;
            _pressBrokenAt = _tm; _pressBrokenTeam = h.Team;
            _pressBrokenFor = _c.MatchPressBreakTime * (0.5 + 0.5 * aggr);
            PressBreaks[h.Team]++;
            if (_c.MatchPressBreakTurn > 0 && Gx(h.Team, presser.X) < depth - 1)
                presser.BeatenUntil = Math.Max(presser.BeatenUntil, _tm + _c.MatchPressBreakTurn * aggr);
        }
        /// <summary>KAPANMIŞ SAVUNMA: savunan takımın kendi ceza sahası bölgesindeki saha oyuncusu sayısı (hücum edenin bakışı: kale çizgisine MatchPackedDepth m, orta eksene MatchPackedHalfWidth m içinde).</summary>
        private int Packed(int attTeam)
        {
            int n = 0; double x0 = L - _c.MatchPackedDepth, hw = _c.MatchPackedHalfWidth;
            foreach (var o in _t[1 - attTeam].Pitch) if (!o.Gk && Gx(attTeam, o.X) > x0 && Math.Abs(Gy(attTeam, o.Y) - 34) < hw) n++;
            return n;
        }
        /// <summary>Ayıklama (Diag): şut anında savunmanın ceza sahası bölgesindeki oyuncu sayısına göre şut sayısı ve xG toplamı (takım başına, 0–10).</summary>
        public readonly long[,] DbgPacked = new long[2, 11]; public readonly double[,] DbgPackedXg = new double[2, 11];

        /// <summary>Takım başına kırılan pres sayısı (rakibin presini geçen pas — PressBeaten); ölçü ve maç kaydı için.</summary>
        public readonly int[] PressBreaks = new int[2];
        /// <summary>Tanı (Diag): takım başına kart olasılıklarının toplamı — 0 doğrudan kırmızı, 1 sarı (sarısız oyuncu), 2 ikinci sarı (sarı kartlı oyuncu); 3 pres faulü sayısı, 4 sarı kartlı oyuncunun faulü sayısı.</summary>
        public readonly double[,] DbgCard = new double[2, 5];

        /// <summary>YÜKSEK HAT PAYI (0–1): rakibin ofsayt hattı (hücum eden takımın bakışı, kendi kalesinden m) MatchHighLineAt'in gerisindeyse 0, MatchHighLineSpan m daha yüksekteyse 1 — hattın arkasındaki alan büyüdükçe
        /// ara pas / aşırtma daha uzaktan, daha derindeki koşucuya, daha uzun koşu payıyla ve daha istekli oynanır (Decide, ThroughBall). MatchHighLineSpan 0: kapalı.</summary>
        private double HighLine(double oppLine) => _c.MatchHighLineSpan <= 0 ? 0 : Clamp((_c.MatchHighLineAt - oppLine) / _c.MatchHighLineSpan, 0, 1);
        /// <summary>Ara pasın koşu payı (hattın arkasına kaç m): 14 m + MatchHighLineRun × yüksek hat payı; kale çizgisine 6 m'den fazla yaklaşmaz.</summary>
        // Karar ve vuruş aynı koşu hattını kullanır. İvme ve frenleme, ulaşılabilir mesafeyi sınırlar.
        private (double run, double y) ThroughAim(PS h, PS m, double hi, bool chip)
        {
            double dir = h.Team == 0 ? 1 : -1;
            double limit = Math.Max(0, Math.Min(14 + _c.MatchHighLineRun * hi, L - 6 - Gx(h.Team, m.X)));
            double tire = Tire(m), cap = SprintLimit(m, tire, false), accel = RunAcceleration(m, tire);
            double dy = Clamp(m.VY / Math.Max(3, Math.Abs(m.VX)), -0.85, 0.85);
            double dx = 1 / Math.Sqrt(1 + dy * dy);
            dy *= dx;
            double v = Clamp(m.VX * dir * dx + m.VY * dy, -cap, cap);
            double run = 0, y = m.Y;
            for (int i = 0; i < 3; i++)
            {
                double d = Dist(h.X, h.Y, m.X + dir * run, y);
                double flight = d / ((chip ? 15 : Clamp(13 + 0.12 * d, 12, 20)) * BallK);
                double reach = RunAdvance(m, v, cap, accel, flight);
                run = Clamp(dx * Math.Max(0, reach) + 0.65, 0, limit);
                y = Clamp(m.Y + run * dy / dx, 1, W - 1);
            }
            return (run, y);
        }

        private (double x, double y, double open) ShortAim(PS h, PS m, TS opp, double distance)
        {
            if (HasPassRun(m)) return RunAim(h, m, opp, distance);
            double lead = Math.Min(2.5, distance / GroundSpeed(h, distance)) * (0.35 + 0.5 * h.Own.D.Reception);
            double x = Clamp(m.X + m.VX * lead, 0.5, L - 0.5);
            double y = Clamp(m.Y + m.VY * lead, _c.MatchPassInset, W - _c.MatchPassInset);
            double open = GroundLaneOpen(GroundLaneMinD(h, _b.X, _b.Y, x, y, opp, m));
            if (open < 0.5 && Dist(x, y, m.X, m.Y) > 1)
            {
                double feet = LaneOpen(h, m, opp, false);
                if (feet > open + 0.25) return (m.X, m.Y, feet);
            }
            return (x, y, open);
        }

        /// <summary>Top sahada mı; değilse taç / kale vuruşu / korner.</summary>
        private bool OutOfPlay()
        {
            if (_b.Y < 0 || _b.Y > W) { int team = 1 - _b.LastTeam; DbgThrowSrc[Math.Min(7, Math.Max(0, _looseSrc))]++; SetRestart(Restart.ThrowIn, team, Clamp(_b.X, 1, L - 1), _b.Y < 0 ? 0.2 : W - 0.2, 3.0); return true; }   // taç: top çizginin üstünde (0,2 m içeride), atıcı çizginin dışında durur (ExecuteRestart)
            if (_b.X < 0 || _b.X > L)
            {
                int goalTeam = _b.X < 0 ? 0 : 1;        // bu kalenin sahibi
                if (_b.LastTeam == goalTeam) { DbgCornerSrc[_b.State == BallState.Loose ? Math.Min(13, Math.Max(0, _looseSrc)) : _b.State == BallState.Flight ? 14 : 15]++; double cy = _b.Y < W / 2 ? 0.3 : W - 0.3; SetRestart(Restart.Corner, 1 - goalTeam, _b.X < 0 ? 0.3 : L - 0.3, cy, 6.0); }
                else SetRestart(Restart.GoalKick, goalTeam, Gx(goalTeam, 5.5), 34, 4.0);
                return true;
            }
            return false;
        }

        private double _looseSince;
        /// <summary>Sahipsiz topu 1,5 m içindeki en yakın alır (yumrukladığı şutun ardından yerde olan kaleci hariç — PS.DownUntil); iki rakip neredeyse aynı uzaklıktaysa yazı-tura (adım kabalığı bir takımı kayırmasın). 1,3 m'den yüksekteki top alınmaz (düşmesi beklenir).
        /// Hem top ilerledikten sonra (adım başı) hem oyuncular yürüdükten sonra (adım sonu) denenir: topa varan oyuncu aynı adımda alır — bir adım gecikmeyle topun bir sonraki yerine koşup duruyordu.</summary>
        private void TryLoosePickup()
        {
            if (_b.State != BallState.Loose || _b.Z > 1.3) return;
            PS near = null, second = null; double nd = 1.5, sd = 1.5;
            foreach (var p in _all) if (p.OnPitch && (!p.Gk || KeeperReady(p))) { double d = Dist(p.X, p.Y, _b.X, _b.Y); if (d < nd) { second = near; sd = nd; nd = d; near = p; } else if (d < sd) { sd = d; second = p; } }   // yerdeki kaleci (az önce yumrukladı) topu alamaz — sektirdiği top aynı anda yine eline geçiyordu
            if (near != null && second != null && second.Team != near.Team && sd - nd < 0.6 && Rnd() < 0.5) near = second;
            if (near == null && _tm - _looseSince > 15.0) { double bd = 40; foreach (var p in _all) if (p.OnPitch && (!p.Gk || KeeperReady(p))) { double d = Dist(p.X, p.Y, _b.X, _b.Y); if (d < bd) { bd = d; near = p; } } }   // kilit güvenliği: 15 sn kimse alamadıysa en yakın alır (her iki takımın en yakını her uzaklıktan kovaladığından pratikte işlemez)
            if (near != null) Gain(near, false);
        }
        /// <summary>Top çizginin arkasına sekip korner olur (kurtarışta çelme, bloktan sapma): hücum eden takımın kalesinin çizgisini ÇİZİLİ direğin 0,8–3,8 m dışında, havada geçen sahipsiz top — çizgiyi geçince
        /// OutOfPlay korneri verir (son dokunan savunan). Hedef nokta çizginin ÜSTÜNDEDİR (karar): top oraya düz gider, çizgiyi tam o noktada aşar. Hedef çizginin 1,5 m arkasındayken, çizginin 0,8 m önünde
        /// kurtarılan top çizgiyi kalenin içinden geçiyordu (ölçü, 40 maç, 51 çelme: kale ortasına ortanca 3,8 m — %45'i direklerin arasından, %98'i çizili kalenin içinden): ekranda kaleye girip yandan çıkıyor,
        /// sonra korner veriliyordu. maxTime > 0 (kurtarışta çelme): top en geç maxTime sn'de çizgiye varacak kadar hızlıdır (top hızı çarpanından önceki süre) — kale ağzının önünden havada geçer, yolda yere düşüp
        /// alınmaz; korner kesindir. Bloktan sapan topta süre şartı yoktur: yolda düşerse ikinci top olur.</summary>
        private void DeflectBehind(int attTeam, double speed, double z, double vz, double maxTime = 0, int src = 6)
        {
            double lineX = attTeam == 0 ? L : 0, side = _b.Y < 34 ? -1 : 1;
            double tx = lineX, ty = 34 + side * (DrawnPost + 0.8 + 3.0 * Rnd());
            double dx = tx - _b.X, dy = ty - _b.Y, dl = Math.Max(0.5, Math.Sqrt(dx * dx + dy * dy));
            if (maxTime > 0) speed = Math.Max(speed, dl / maxTime);
            Loose(_b.X, _b.Y, dx / dl * speed, dy / dl * speed, 1 - attTeam, z, vz, src);
        }
        /// <summary>Sahiplik el değiştirdi: kaybeden takımın kayıp anı (geçiş gecikmesi) ve savunma bloğu yükseklik sapması yenilenir; herkesin evre sapması yeniden çekilir.</summary>
        // Uyum eksikliği pas desteği ve yerleşimde görünür. Bireysel vuruşu değiştirmez.
        private static double OrganisationError(PS p) => 1 + 2.5 * (1 - p.Own.Coord);
        private static double SupportWeight(PS p) => (1 + p.Prep.Support) * p.Own.Coord;
        private static double PassScatter(PS h, PS m, double pressure)
        {
            double pair = h.Own.In.Training?.Pair(h.P.Id, m.P.Id) ?? 0;
            return (1 - h.Prep.Pass) * (1 - 0.04 * pair * Clamp(pressure, 0, 1));
        }

        private void PossessionChanged(int lostTeam)
        {
            _turnoverAt = _t[lostTeam].LostAt = _tm;
            _pressBrokenTeam = -1;
            _t[lostTeam].BlockVar = Clamp(Gauss() * 3.5, -7, 7);
            foreach (var p in _all)
            {
                p.PhaseDX = Clamp(Gauss() * 3.0, -6, 6);
                p.PhaseDY = Clamp(Gauss() * 2.5, -5, 5);
                // Aynı zamanlama hatası ya erken ya geç çıkış üretir. Her adımda yeni kura yok.
                double sample = Gauss(), gap = RhythmGap(p);
                double read = (p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.OffTheBall)) / 40.0;
                p.RunErr = Math.Max(0, sample * (2.2 - 1.2 * p.A.Fm(Attr.Anticipation) / 20.0 + 0.65 * gap * (1 - 0.5 * read)));
                p.RunDelay = Clamp(-sample, 0, 2) * 0.23 * gap * (1 - 0.5 * read);
                p.RunErr *= (1 - p.Prep.Run) * OrganisationError(p);
                p.RunDelay *= (1 - p.Prep.Run) * OrganisationError(p);
            }
        }

        private float _freeX = float.NaN, _freeY = float.NaN;   // bu adımda alınan sahipsiz topun alındığı andaki yeri (kareye yazılır, her karede sıfırlanır)
        private int _looseSrc; private void Loose(double x, double y, double vx, double vy, int lastTeam, double z = 0, double vz = 0, int src = 0) { _looseSrc = src; _looseSince = _tm; _b.RollDecel = Range(_c.MatchBallRollDecel, 3.0); _b.State = BallState.Loose; _b.Holder = null; _b.Receiver = null; _b.X = x; _b.Y = y; _b.Z = z; _b.VZ = vz * BallK; _b.VX = vx * BallK; _b.VY = vy * BallK;   /* hızlar çarpansız verilir, top hızı çarpanıyla (BallK) */ _b.LastTeam = lastTeam; _b.IsShot = false; _b.IsCross = false; }

        /// <summary>Oyuncu topu alır: sahiplik değişiyorsa yeni zincir.</summary>
        // Aynı kontrol zarının sınırda kalan başarılı kısmı. Başarısız kontrolde top zaten serbest.
        private static double TouchExposure(double margin, double skill, double difficulty, double awkward)
        {
            double window = Clamp(0.09 + 0.055 * difficulty + 0.045 * awkward + 0.008 * (12 - skill), 0.035, 0.30);
            return Clamp(1 - margin / window, 0, 1);
        }

        // İlk hareket adımından önce pas yönü, sonrasında gövde yönü belirleyicidir.
        private double BackToGoal(PS h)
        {
            if (h == null || h.Gk || h.ReceivedFrom < 0 || h.AssistFromX < 0 || _tm - h.ReceivedAt >= 1.5) return 0;
            double x = Gx(h.Team, h.X), y = Gy(h.Team, h.Y);
            double gx = L - x, gy = W / 2 - y, goal = Math.Max(1, Math.Sqrt(gx * gx + gy * gy));
            double dx = x - h.AssistFromX, dy = y - h.AssistFromY;
            double source = (dx * gx + dy * gy) / (goal * Math.Max(3, Math.Sqrt(dx * dx + dy * dy)));
            double v = (h.Team == 0 ? 1 : -1) * (h.VX * gx + h.VY * gy) / goal;
            double moving = Clamp(Math.Sqrt(h.VX * h.VX + h.VY * h.VY) / 3, 0, 1);
            double back = (1 - moving) * source - Clamp(v / 3, -1, 1);
            if (h.FaceX != 0 || h.FaceY != 0)
                back = -(h.Team == 0 ? 1 : -1) * (h.FaceX * gx + h.FaceY * gy) / goal;
            return Clamp((back - 0.25) / 0.75, 0, 1) * Clamp(1.5 - (_tm - h.ReceivedAt), 0, 1);
        }

        private double TouchlineTrap(PS h, TS def)
        {
            if (h == null || h.Gk) return 0;
            double edge = Math.Min(h.Y, W - h.Y);
            if (edge >= 9) return 0;
            double inward = h.Y < W / 2 ? h.VY : -h.VY;
            double trap = Clamp((9 - edge) / 6, 0, 1) * Clamp(1 - inward / 3.0, 0, 1);
            if (trap <= 0) return 0;
            // İçeriye açık, kısa bir çıkış pası varsa çizgi tek başına güçlü bir tetik değildir.
            foreach (var q in h.Own.Pitch)
            {
                if (q == h || q.Gk || Math.Min(q.Y, W - q.Y) < edge + 4 || Dist(h, q) > 17) continue;
                if (NearestOutfield(def.Index, q.X, q.Y, 2.5) == null && LaneOpen(h, q, def, false) > 0.45)
                    return 0.25 * trap;
            }
            return trap;
        }

        // Birinci presçinin kademesini ikinci veya üçüncü presçi olarak tekrar kullanma.
        private bool LeavesGap(PS p, double x, double y, PS other = null, PS third = null)
        {
            int team = p.Team;
            double depth = Gx(team, p.X), target = Gx(team, x);
            if (p.Row < 2 || target < 22 || target < depth + 4 || Dist(p.X, p.Y, x, y) < 5) return false;
            bool central = p.Row == 4 && p.Col >= 1 && p.Col <= 3;
            if (!central && (depth > 48 || p.Row == 2 && depth > 36)) return false;

            // Yalnızca kale tarafındaki ve yakında müdahale edebilecek oyuncu kademe sayılır.
            bool Cover(PS q) => q != p && q != other && q != third && !q.Gk && _tm >= q.BeatenUntil;
            if (central)
            {
                bool protectedLane = false;
                foreach (var q in p.Own.Pitch)
                {
                    if (!Cover(q)) continue;
                    double behind = depth - Gx(team, q.X);
                    if (behind >= -1 && behind <= 15 && Math.Abs(q.Y - p.Y) < 10)
                    { protectedLane = true; break; }
                }
                if (!protectedLane) return true;
            }
            // Bek ve ön liberoda da bırakılacak koridora giren rakibe bak.
            foreach (var o in _t[1 - team].Pitch)
            {
                if (o.Gk || o == _b.Holder || o == _b.Receiver) continue;
                double ox = Gx(team, o.X + o.VX * 0.75), oy = o.Y + o.VY * 0.75;
                if (ox > depth + 2 || ox < depth - 9 || Math.Abs(oy - p.Y) > 6) continue;
                bool tracked = false;
                foreach (var q in p.Own.Pitch)
                    if (Cover(q) && Gx(team, q.X) <= ox + 2 && Dist(Gx(team, q.X), q.Y, ox, oy) <= 6)
                    { tracked = true; break; }
                if (!tracked) return true;
            }
            return false;
        }

        // Destek oyuncusu topa değil açık kısa pasın hattına yerleşir. Aynı hattı iki kez kapatma.
        // Savunma yönünden bakıldığında sağ ayaklı rakibin güçlü tarafı -Y'dir.
        // Çizgiye yaklaşınca içeri dönüşü kapat, kaleye yakınken açıyı koru.
        private static double PressSide(PS p, PS h, double bx, double by, double gap)
        {
            if (h.Gk || bx < 20 || gap <= 1.8) return 0;
            double read = (p.A.Fm(Attr.Decisions) + p.A.Fm(Attr.Positioning)) / 40.0;
            double wide = Clamp((Math.Abs(by - 34) - 14) / 12, 0, 1);
            double foot = (h.P.PreferredFoot == Foot.Right ? -1 : 1) * Clamp((5 - h.P.WeakFoot) / 4.0, 0, 1);
            return (0.40 + 0.60 * read) * Clamp((gap - 1.8) / 2, 0, 1)
                * (0.85 * foot * (1 - wide) + Math.Sign(34 - by) * wide);
        }

        private (PS outlet, double x, double y) ScreenOutlet(PS p, PS h, PS taken)
        {
            if (p == null || h == null || p.Row == 4 || h.Gk) return (null, 0, 0);
            double best = double.MaxValue, sx = 0, sy = 0;
            PS target = null;
            double read = (p.A.Fm(Attr.Teamwork) + p.A.Fm(Attr.Positioning) + p.A.Fm(Attr.Anticipation)) / 60.0;
            foreach (var q in h.Own.Pitch)
            {
                if (q == h || q == taken || q.Gk || p.Own.Marked.Contains(q)) continue;
                // Destekçi pası karşılarken alıcının hareketi sürer.
                double lead = 0.25 + 0.45 * read;
                double dx = Clamp(q.X + q.VX * lead, 0, L) - h.X;
                double dy = Clamp(q.Y + q.VY * lead, 0, W) - h.Y;
                double d = Math.Sqrt(dx * dx + dy * dy);
                if (d < 5 || d > 19) continue;
                if (taken != null && dx * (taken.X - h.X) + dy * (taken.Y - h.Y) > 0.80 * d * Dist(taken, h)) continue;
                double k = Math.Min(0.65, 8 / d);
                double x = h.X + dx * k, y = h.Y + dy * k;
                double move = Dist(p.X, p.Y, x, y);
                if (move > (6 + 6 * read) * (1 - 0.5 * Tire(p)) || LeavesGap(p, x, y, p.Own.Press1)) continue;
                bool covered = false;
                foreach (var mate in p.Own.Pitch)
                {
                    if (mate == p || mate.Gk || _tm < mate.BeatenUntil) continue;
                    double f = Clamp(((mate.X - h.X) * dx + (mate.Y - h.Y) * dy) / (d * d), 0.3, 1);
                    if (Dist(mate.X, mate.Y, h.X + f * dx, h.Y + f * dy) < 2.0) { covered = true; break; }
                }
                if (covered) continue;
                double progress = Gx(h.Team, q.X) - Gx(h.Team, h.X);
                double closeTime = ReachTime(p, x, y, 1.2);
                if (closeTime > 2.5) continue;
                double score = 0.45 * move + 2.2 * closeTime + 0.20 * d - 0.40 * read * progress;
                if (score < best) { best = score; target = q; sx = x; sy = y; }
            }
            return (target, Gx(p.Team, sx), Gy(p.Team, sy));
        }

        private bool Rebuilding(int defendingTeam) => _pressBrokenTeam == 1 - defendingTeam
            && _tm - _pressBrokenAt < Math.Min(2.0, _pressBrokenFor);

        private bool CounterTackle(TS def, PS h) =>
            !Rebuilding(def.Index) && def.D.CounterPress >= 0.6
            && _tm - _turnoverAt < 2.0 + 4.0 * def.D.CounterPress
            && Gx(def.Index, h.X) > 55 && _b.LastTeam == h.Team && CounterSupport(def, h.X, h.Y);

        private bool CounterSupport(TS def, double x, double y)
        {
            if (_c.MatchCpNearby <= 0) return true;
            int available = 0;
            foreach (var p in def.Pitch)
            {
                if (p.Gk || _tm < p.BeatenUntil + 1) continue;
                double reach = _c.MatchCpNearbyRange * (1 - _c.MatchTirePress * Tire(p));
                if (Dist(p.X, p.Y, x, y) < reach && !LeavesGap(p, x, y) && ++available >= _c.MatchCpNearby) return true;
            }
            return false;
        }

        private double SlowPassCue()
        {
            if (_b.State != BallState.Flight || _b.IsShot || _b.IsCross || _b.Lofted || _b.Chip || _b.Throw
                || _b.Receiver == null || _b.FT1 <= _tm || _b.FT1 <= _b.FT0) return 0;
            double length = Dist(_b.FX0, _b.FY0, _b.FX1, _b.FY1);
            if (length < 5) return 0;
            double speed = length / (_b.FT1 - _b.FT0);
            double normal = Clamp(12 + 0.14 * length, 10, 22) * BallK;
            return Clamp((0.98 - speed / normal) / 0.20, 0, 1) * Clamp((_b.FT1 - _tm) / Dt, 0, 1);
        }

        private double TouchCue(PS h) => h == null || h.Gk || h.ReceivedFrom < 0 || _tm - h.ReceivedAt >= 1
            ? 0 : h.HeavyTouch;

        private void Gain(PS p, bool turnover, double heavyTouch = 0)
        {
            // Bekleyen ofsayt: işaretli alıcı topu aldıysa düdük (top onun olmaz); başkası aldıysa ofsayt düşer (oyun sürer)
            if (OffsideTouch(p)) return;
            ClearOffside();
            if (_lateP != null && p.Team != _lateP.Team && !_offGoal) _lateP = null;   // geç bayrak sürerken rakip topu aldı: bayrak kalkmaz, oyun sürer
            // Kaleci CEZA SAHASI DIŞINDA topa ilk vardıysa (süpürücü çıkışı) eliyle alamaz: ayağıyla hemen uzaklaştırır. Arkadaşının ayağına verdiği pas bunun dışında (onu oynar).
            if (p.Gk && _restart == Restart.None && (Gx(p.Team, p.X) > 16.5 || Math.Abs(Gy(p.Team, p.Y) - 34) > 20.16)
                && !(_b.State == BallState.Flight && _b.Receiver == p && _b.Passer != null && _b.Passer.Team == p.Team)) { p.GkSweep = false; _r.KeeperSweepClears[p.Team]++; Clearance(p); return; }
            _gkKick = null;
            // Pası verenin kimliğini yalnızca gerçekten bu alıcıya gelen takım içi pasta hatırla.
            p.ReceivedFrom = _b.State == BallState.Flight && _b.Receiver == p && _b.Passer != null && _b.Passer.Team == p.Team
                ? _b.Passer.P.Id : -1;
            // Topu tuttuğu pozisyon ile ayakla oynanan geri pası ve yeniden başlatmaları ayır.
            if (p.ReceivedFrom >= 0 && !_b.IsShot && !_b.Throw && _restart == Restart.None && _lateP != p)
                ObserveConnection(_b.Passer, p, _b.FX0, _b.FY0);
            p.GkHands = p.Gk && p.ReceivedFrom < 0 && _restart == Restart.None;
            p.HeavyTouch = p.ReceivedFrom >= 0 ? heavyTouch : 0;
            p.ControlUntil = -1e9;
            p.TapAt = -1e9; p.TapSide = 0;
            p.PendingThird = null;
            p.ReceivedAt = _tm; p.CarryM = 0; p.BeatN = 0; p.LastChallenge = -1e9; _passH = null; bool inStride = _runRecv == p; _runRecv = null; p.MustPass = false; p.Throwing = false; p.RunUntil = p.ReqUntil = p.ShakeUntil = -1e9; p.RunOnUntil = -1e9; p.RoundedUntil = -1e9;
            if (Diag) { DbgP(p, 8); double gx1 = Gx(p.Team, p.X), gy1 = Gy(p.Team, p.Y); if (gx1 > 84 && Math.Abs(gy1 - 34) < 20) DbgP(p, 7); }
            if (Diag && _dbgFirstPass == 2 && _dbgLostTeam >= 0 && p.Team != _dbgLostTeam) { if (p.ReceivedFrom >= 0) DbgCp[_dbgLostTeam, 11]++; _dbgFirstPass = 3; }   // kazananın ilk pası tamamlandı (takım arkadaşı aldı) / kesildi
            if (Diag) p.GainKind = p.ReceivedFrom >= 0 ? 0 : _b.State == BallState.Loose && _b.LastTeam == p.Team && _tm - _lastShotTm < 5.0 ? 1 : _b.State == BallState.Loose && _tm - _lastCrossTm < 5.0 ? 2 : _b.State == BallState.Loose ? 3 : 4;
            if (Diag) p.LooseSrc = _b.State == BallState.Loose ? _looseSrc : -1;
            if (Diag && p.Row == 0 && !p.Gk) { double gx0 = Gx(p.Team, p.X), gy0 = Gy(p.Team, p.Y); System.Threading.Interlocked.Increment(ref DbgShot[14]); if (gx0 > 84 && Math.Abs(gy0 - 34) < 20) { System.Threading.Interlocked.Increment(ref DbgShot[15]); if (p.GainKind != 0 && p.GainKind != 4) System.Threading.Interlocked.Increment(ref DbgShot[7]); } }
            if (p.ReceivedFrom >= 0) { p.AssistFromX = Gx(p.Team, _b.FX0); p.AssistFromY = Gy(p.Team, _b.FY0); } else p.AssistFromX = -1;
            if (_b.State == BallState.Loose) { _freeX = (float)_b.X; _freeY = (float)_b.Y; }   // kayıt: sahipsiz topun alındığı yer (SimFrame.FreeX)
            _b.State = BallState.Held; _b.Holder = p; _b.Receiver = null; _b.Z = 0; _b.IsShot = false; _b.IsCross = false;
            double twG = Tw(p.Team);
            double tf = Math.Max(0.35, 1 + _c.MatchTempoDecide * (0.5 - _t[p.Team].D.Tempo)) * (1 + 0.5 * Math.Max(0, twG - 0.5) * 2 - 0.2 * Math.Max(0, 0.5 - twG) * 2)
                * (_chain == null || _chain.Team != p.Team || CounterActive(p.Team) ? 1 - 0.35 * (_t[p.Team].D.Counter - 0.5) * 2 : 1);   // topu kazanan oyuncunun kendisi de geçiştedir: yeni sahiplik (ve _turnoverAt) aşağıda başlar — eskiden CounterActive önceki sahipliğin saatine bakıyordu, kazananın ilk kararı geçiş çarpanını almıyordu   // kontra talimatı: geçişte karar ×0,65 (kontra) … ×1,35 (topu tut)   // tempo: yüksekte biraz daha çabuk karar; zaman geçirme: karar ×1,5'e kadar yavaş (hiç: ×0,8)
            p.NextDecision = _tm + (turnover ? 0.6 + Rnd() * 0.8 : 0.8 + Rnd() * 1.0) * tf * (1.12 - 0.25 * p.A.Fm(Attr.Decisions) / 20.0) + FocusDelay(p); p.Carrying = false; p.Committed = false;   // karar niteliği: iyi oyuncu daha çabuk (×0,87), zayıf daha geç (×1,1)
            double gxp = Gx(p.Team, p.X), goalD = Dist(gxp, Gy(p.Team, p.Y), L, 34);
            bool brkStart = !p.Gk && _restart == Restart.None && _chain != null && _chain.Team != p.Team && gxp < L / 2 && BreakTrigger(p);   // KONTRA: kendi yarı sahasında canlı kazanılan top, rakip eksik yakalandı
            bool shootingZone = !p.Gk && gxp > 84 && goalD < 22;   // kale önünde topu alan bekleyip durmaz: tek dokunuşla ya da bir sürüşle hemen karar (şut)
            bool sixYard = !p.Gk && gxp >= L - _c.MatchGoalMouthDepth && Math.Abs(Gy(p.Team, p.Y) - 34) < _c.MatchGoalMouthHalfWidth;   // kale ağzı (GameConfig.MatchGoalMouthDepth / HalfWidth — Decide'daki bölgeyle aynı)
            bool boxFrontG = !p.Gk && gxp >= L - _c.MatchBoxFrontDepth && Math.Abs(Gy(p.Team, p.Y) - 34) < _c.MatchGoalMouthHalfWidth;   // kale önü (Decide'daki bölgeyle aynı)
            if (boxFrontG) p.NextDecision = _tm;   // kale önünde topu alan AYNI ADIMDA karar verir: gelişine vurur ya da ceza sahasındaki arkadaşına verir — topu alıp yarım saniye duran, kalecinin kaleye dönmesini bekleyen forvet yok (eskiden karar bir sonraki adımdaydı)
            else if (shootingZone && IsOneOnOne(p, gxp, goalD)) p.NextDecision = _tm;   // kaleciyle karşı karşıya topu alan aynı adımda karar verir (şut): "pas gelince şak" — eskiden 0,2–0,6 sn + adım, ekranda 1 sn bekliyordu
            else if (shootingZone) p.NextDecision = _tm + 0.2 + Rnd() * 0.4;
            else if (!p.Gk && gxp > 72 && goalD < 32 && Blockers(p) == 0 && NearestOutfield(1 - p.Team, p.X, p.Y, 4.0) == null) p.NextDecision = _tm + 0.1 + Rnd() * 0.2;   // hattın arkasına çıkan (önü boş, 30 m içinde): bir adımda karar — sürer ya da vurur
            // SAKİN KURULUM: kendi yarı sahasında, MatchBuildUpFree m içinde rakip yokken ve geçiş anı değilken topu alan acele etmez — karar süresi × MatchBuildUpHold (kura); baskı gelirse beklemez (Decide)
            if (!p.Gk && _restart == Restart.None && gxp < L / 2 && !CounterActive(p.Team) && NearestOutfield(1 - p.Team, p.X, p.Y, _c.MatchBuildUpFree) == null)
                p.NextDecision = _tm + (p.NextDecision - _tm) * Range(_c.MatchBuildUpHold, 1.0);
            if (p.Gk)
            {
                // kaleci: topu ELLE aldıysa (kurtarış, boş top, rakibin topu — takım arkadaşının pası değil) olduğu yerde durur, 3–4,5 sn elinde tutar (takım açılır, dağılır), sonra degaj ya da pas; ayağına gelen geri pası çabuk oynar (0,8–1,4 sn). Elinde topla gezmez.
                p.TX = p.X; p.TY = p.Y; p.Carrying = false; p.Committed = false;
                if (p.GkHands)
                {
                    double twK = Math.Max(0, twG - 0.5) * 2 * _c.MatchTimeWasteKeeperSec;   // zaman geçirme: elinde + MatchTimeWasteKeeperSec sn (More often) … −2 sn (etkin değer 0: geride acele)
                    p.NextDecision = _tm + Math.Max(1.5, 3.0 + Rnd() * 1.5 + twK - Math.Max(0, 0.5 - twG) * 4);
                    Wasted(twK);
                    if (twK > 0.05) { _wasteFrom = p.NextDecision - twK; _wasteUntil = p.NextDecision; }   // fazladan tutma: ekranda hızlı sarılır (SimFrame.Waste)
                }
                else p.NextDecision = _tm + 0.8 + Rnd() * 0.6;
            }
            if (!p.Gk && _restart == Restart.None)
            {
                // topu alan durmaz: karar gelene kadar topla hareket eder — önü açıksa koridora sürer (varınca karar), kapalıysa rakipten uzağa yana / geriye kayar; kale önünde kaleye doğru 2 m
                if (shootingZone)
                {
                    double gxg = p.Team == 0 ? L : 0, dgx = gxg - p.X, dgy = 34 - p.Y, dl = Math.Max(0.1, Math.Sqrt(dgx * dgx + dgy * dgy)), stp = sixYard ? 1.5 : 3.5;
                    p.TX = Clamp(p.X + dgx / dl * stp, 2, L - 2); p.TY = Clamp(p.Y + dgy / dl * stp, 1, W - 1); p.Carrying = false;
                    p.RunOnUntil = p.NextDecision + Dt;   // karar gelene kadar koşusunu sürdürür (Move: sürüş temposu) — eskiden 2 m'lik hedefe yürüme temposuyla (×0,48) gidiyor, kalecinin önünde yavaşlamış görünüyordu
                }
                else
                {
                    // kontrol dokunuşu: koşusunun devamında 1 m, sonra rakipten uzağa yana / geriye 2,5 m (yarım dönüşle alma) — ileri gidiş yalnızca karar fonksiyonunun taşıma seçeneğiyle
                    var opp = _t[1 - p.Team];
                    double vl = Math.Sqrt(p.VX * p.VX + p.VY * p.VY);
                    var c0 = (p.Row <= 1 || p.WideAtt) && gxp > 52 && Math.Abs(Gy(p.Team, p.Y) - 34) > 15 ? CarryPoint(p, opp) : (x: 0.0, y: 0.0, space: 0.0);   // kanattaki ileri oyuncu (kanat orta sahası ve tek kanat adamı bek de)
                    // KONTRA — HEMEN SÜRÜŞ: kontradaki takımın oyuncusu (topu şimdi kazanan da) önü boş topu alınca durup kontrol etmez, hemen koridora sürer (kararlı) ve kararını çabuk verir (GameConfig.MatchBreakSpace / MatchBreakDecide)
                    var cB = _c.MatchBreakSpace > 0 && (brkStart || BreakOn(p.Team)) ? CarryPoint(p, opp) : (x: 0.0, y: 0.0, space: 0.0);
                    if (cB.space > _c.MatchBreakSpace && _c.MatchBreakSpace > 0)
                    {
                        var sB = BreakStride(gxp, Gy(p.Team, p.Y), cB.x, cB.y);
                        p.TX = Gx(p.Team, sB.x); p.TY = Gy(p.Team, sB.y); p.Carrying = true; p.Committed = true;
                        p.NextDecision = _tm + (p.NextDecision - _tm) * Clamp(_c.MatchBreakDecide, 0.1, 1);
                    }
                    else if (inStride && vl > 2.0)
                    {   // koşusunun yoluna gelen pası alan (istek koşusu, ver-kaç) koşusunu sürdürür: karar gelene kadar aynı yönde 3 m, hızını koruyarak — topu durup almaz
                        p.TX = Clamp(p.X + p.VX / vl * 3.0, 2, L - 2); p.TY = Clamp(p.Y + p.VY / vl * 3.0, 1, W - 1); p.Carrying = false; p.RunOnUntil = p.NextDecision + Dt;
                    }
                    else if (c0.space > 0.6)
                    {   // ileri oyuncu rakip yarı sahasında önü boş topu alırsa durmaz, hemen sürer (kararlı) — yalnız kanatta: ortadaki forvet / orta saha için de denendi (alan > 0,85), şut 12,4 → 15,3–15,8 / maç, xG +0,2–0,6; vazgeçildi (serbest koşu hızlanması yeter)
                        p.TX = Gx(p.Team, c0.x); p.TY = Gy(p.Team, c0.y); p.Carrying = true; p.Committed = true;
                    }
                    else
                    {
                        var d0 = SafeDrift(p, opp, 2.5, 0.0, false);
                        double sx = Gx(p.Team, d0.x) - p.X, sy = Gy(p.Team, d0.y) - p.Y;
                        if (vl > 1.0) { sx += p.VX / vl * 1.0; sy += p.VY / vl * 1.0; }
                        p.TX = Clamp(p.X + sx, 2, L - 2); p.TY = Clamp(p.Y + sy, 1, W - 1); p.Carrying = false;
                    }
                }
            }
            if (_chain == null || _chain.Team != p.Team)
            {
                if (Diag && _chain != null && _chain.Team != p.Team)
                {   // ayıklama: rakip yarı sahasındaki top kaybı → 5 sn içinde orada geri kazanıldı mı (karşı pres ölçüsü, kaybeden takımın hesabına)
                    if (_dbgLostTeam == p.Team && _tm - _dbgLostAt <= 5.0 && Gx(p.Team, p.X) > 52.5) DbgWidth[p.Team, 5]++;
                    int lost = _chain.Team; double lx = Gx(lost, _b.X);
                    if (lx > 52.5) { DbgWidth[lost, 6]++; _dbgLostAt = _tm; _dbgLostTeam = lost; _dbgSnap = false; _dbgSnapAt = _tm; _dbgSnapTeam = lost; _dbgFirstPass = 1; } else { _dbgLostTeam = -1; _dbgFirstPass = 0; }
                    if (_dbgLostTeam >= 0 && !p.Gk) DbgCp[lost, 5 + (p.Row >= 3 ? 0 : p.Row == 2 ? 1 : 2)]++;   // topu kazanan: defans / orta saha / ileri oyuncu
                    if (_restart == Restart.None && !p.Gk) { DbgDir[lost, lx < 35 ? 0 : lx <= 70 ? 1 : 2]++; if (lx < 35) { _dirLostAt = _tm; _dirLostTeam = lost; } else _dirLostTeam = -1; }
                }
                bool live = _chain != null && _restart == Restart.None && !p.Gk;   // ayıklama: canlı top kazanma (duran top / kaleci değil)
                StartChain(p.Team);
                _brkOn = _brkLive = brkStart; _brkAt = _tm; _brkX0 = Gx(p.Team, p.X); if (brkStart && KeepFrames) Breaks.Add((_tm, p.Team));   // KONTRA başladı (BreakTrigger): kurallar BreakOn ile, sayılması BreakWatch ile
                _cntOwnHalf = Diag && live && Gx(p.Team, p.X) < 52.5; if (_cntOwnHalf) DbgCounter[p.Team, 0]++;   // kendi yarı sahasında canlı top kazanma: kontra fırsatı
            }
            _b.LastTeam = p.Team;
            if (!p.Gk && _restart == Restart.None && p.NextDecision > _tm)
                p.NextDecision += ActionDelay(p, ClosingPressure(p));
            if (p.ReceivedFrom >= 0 && !_b.Lofted && !_b.Chip && !_b.Throw && _restart == Restart.None)
            {
                ReturnWindow(_b.Passer, p);
                ThirdMan(_b.Passer, p);
            }
            if (!p.Gk && p.ReceivedFrom >= 0 && _restart == Restart.None)
            {
                FirstContact(p);
                SyncBallPosition();
            }
            double tx = Gx(p.Team, p.X);
            if (tx > 70 && _chain.Highlight < 1) { _chain.Highlight = 1; _t[p.Team].Stats.FinalThirdEntries++; if (_cntOwnHalf && _tm - _chain.StartSecond <= 12) DbgCounter[p.Team, 1]++; if (Diag) { DiagEntry(p.Team, tx); DbgLane[p.Team, (int)LaneOf(p.Team, p.Y)]++; } }
        }

        private void StartChain(int team)
        {
            // Son dokunuş (sekme, blok) ile sahiplik farklıdır. Pas kesme, müdahale,
            // boşta top ve doğrudan kazanım aynı zincir geçişinde yalnız bir kez sayılır.
            if (_chain != null && _chain.Team != team && _b.State != BallState.Dead)
                PossessionChanged(_chain.Team);
            EndChain(); _brkOn = _brkLive = false;
            _chain = new MatchChain { Index = ++_chainNo, Team = team, StartSecond = (int)_tm, StartPhase = PhaseOf(team, _b.X) };
            _r.Chains.Add(_chain); _t[team].Stats.Chains++;
            Emit(MatchEventType.Possession, team, lane: LaneOf(team, _b.Y), phase: _chain.StartPhase);
        }
        private void EndChain() { if (_chain != null) _chain.EndSecond = (int)_tm; }

        /// <summary>Ölü top yolu: top ışınlanmaz — önce (gerekirse) çizgiden dışarı çıkar, sonra vuruş noktasına taşınır (zaman, x, y kilometre taşları).</summary>
        private readonly List<(double t, double x, double y)> _deadPath = new List<(double, double, double)>();

        /// <summary>Bilerek geçirilen süre (duran topta oyalanma, kalecinin topu tutması): hakem %MatchTimeWasteAddedPct'ini o devrenin sonuna ekler — ilk yarıda devre, ikinci yarıda maç o kadar uzar.
        /// Rapordaki süreler o anda güncellenir (ekran motorun gerisinden gelir: devre / maç sonu ekrana gelmeden kesinleşmiş olur).</summary>
        private double _wasteDebt;
        /// <summary>Zaman geçirmenin fazlasının aralığı (motor saati): duran topun zaman geçirmeyle uzayan kısmı ya da kalecinin topu fazladan tutması — kayıtta SimFrame.Waste (ekran hızlı sarar).</summary>
        private double _wasteFrom = -1, _wasteUntil = -1;
        /// <summary>Kale vuruşu: top noktaya konup kaleci başına geldiği an (_gkReadyAt; −1 = henüz değil), sonrasındaki hazırlık (_gkHold; GameConfig.MatchGoalKickHold kura), zaman geçirmenin fazlası (_gkExtra — hazırlıktan sonra,
        /// ekranda hızlı sarılır) ve topun noktaya varış anı (_deadEnd).</summary>
        private double _gkReadyAt = -1, _gkHold, _gkExtra, _deadEnd;
        private void Wasted(double seconds)
        {
            if (seconds <= 0 || _c.MatchTimeWasteAddedPct <= 0 || _r == null) return;
            _wasteDebt += seconds * _c.MatchTimeWasteAddedPct / 100.0;
            int add = (int)_wasteDebt; if (add <= 0) return;
            _wasteDebt -= add;
            if (_period == 0) { _half1 += add; _r.FirstHalfSeconds = _half1; _r.TotalSeconds = _half1 + _half2; }
            else if (_period == 2) { _etEnd1 += add; _r.TotalSeconds += add; }   // uzatmanın ilk yarısı: o yarı uzar (maçın sonu da)
            else if (_period != 4) _r.TotalSeconds += add;
        }

        /// <summary>Duran topun gerçek süresi (sn, motor saati): kurulum beklemesinden sonra maç saatinden yenen ek süre — taç, kale vuruşu, serbest vuruş, korner (GameConfig.MatchDead*). Ekranda hızlı sarılır (SimFrame.Waste),
        /// uzatmaya eklenmez. Top oyunda kalma süresini ve sahiplik sayısını gerçeğe yaklaştırır: çok duran top doğuran oyun (hızlı, dikine, presli) daha çok süre kaybeder.</summary>
        private double DeadTime(Restart k) => k == Restart.ThrowIn ? _c.MatchDeadThrowIn : k == Restart.GoalKick ? _c.MatchDeadGoalKick : k == Restart.FreeKick ? _c.MatchDeadFreeKick : k == Restart.Corner ? _c.MatchDeadCorner : 0;

        private void SetRestart(Restart kind, int team, double x, double y, double wait)
        {
            // Geç bayrak sürerken top öldü (aut, korner, kale vuruşu, faul): ofsayt şimdi çalınır — o duran top yerine rakibin serbest vuruşu
            if (_lateP != null && kind != Restart.KickOff) { LateCall(false); return; }
            if (kind == Restart.KickOff)
            {
                _lateP = null; _offGoal = false; _offGoalAt = -1;
                // Devre biterken taç henüz kullanılmamışsa saha dışı iznini yeni santraya taşıma.
                foreach (var p in _all) { p.Throwing = false; p.OutsideUntil = -1e9; }
            }
            double fx = _b.X, fy = _b.Y; ClearOffside();   // top öldü: bekleyen ofsayt düşer
            _b.State = BallState.Dead; _b.Holder = null; _b.Receiver = null; _b.Z = 0; _b.VX = _b.VY = 0; _b.IsShot = false; _b.IsCross = false;
            // Duran topta karşı pres ve toparlanma pencereleri taşınmaz.
            _turnoverAt = _t[0].LostAt = _t[1].LostAt = -1e9;
            _pressBrokenTeam = -1;
            if (kind != Restart.KickOff) wait += 1.5;   // duran topta vurucu topun başında 1,5 sn daha bekler (diziliş görülür, vuruş aceleye gelmez)
            if (kind == Restart.FreeKick && L - Gx(team, x) < 30) wait = Math.Max(wait, _c.MatchSetPieceSetupSec);   // kale çizgisine 30 m içindeki serbest vuruş: baraj kurulur, adamlar paylaşılır, hücum yerini alır — kornerle aynı kurulum süresi
            double twR = Tw(team);
            double twX = Math.Max(0, twR - 0.5) * 2 * _c.MatchTimeWasteRestart, travel = wait;   // travel: topun noktaya gelişi oyalanmayla uzamaz (top yerine konur, vurucu bekler)
            Wasted(wait * twX);
            double baseWait = wait;
            wait *= 1 + twX - 0.25 * Math.Max(0, 0.5 - twR) * 2;   // zaman geçirme: duran top beklemesi × (1 + MatchTimeWasteRestart) (More often) … ×0,75 (etkin değer 0: geride acele; Never 0,5 — nötr)
            if (kind == Restart.GoalKick)
            {   // kale vuruşu: top noktaya konup kaleci başına gelince MatchGoalKickHold sn hazırlanır, sonra vurur (hemen vurmaz); zaman geçirmenin fazlası bu hazırlıktan SONRA gelir (penceresi o an kurulur)
                _gkHold = Range(_c.MatchGoalKickHold, 4.3); _gkExtra = Math.Max(0, wait - baseWait) + DeadTime(kind); _gkReadyAt = -1; wait = baseWait;
            }
            else { wait += DeadTime(kind); if (wait > baseWait + 0.05) { _wasteFrom = _tm + baseWait; _wasteUntil = _tm + wait; } }   // zaman geçirmeyle uzayan kısım ve duran topun gerçek süresi (DeadTime): ekranda hızlı sarılır (SimFrame.Waste)
            _restart = kind; _restartTeam = team; _restartX = x; _restartY = y; _restartAt = _tm + wait; _b.LastTeam = team;
            // yol: korner / kale vuruşunda top sahadaysa önce kale çizgisinin dışına (direğin yanından), sonra noktaya; taç ve başlama vuruşunda doğrudan
            _deadPath.Clear(); _deadPath.Add((_tm, fx, fy));
            double tEnd = _tm + Math.Max(0.6, Math.Min(wait, travel) - 0.8); _deadEnd = tEnd;
            if ((kind == Restart.Corner || kind == Restart.GoalKick) && fx >= 0 && fx <= L)
            {
                bool rightGoal = kind == Restart.Corner ? x > L / 2 : x > L / 2;
                double ox = rightGoal ? L + 1.5 : -1.5, oy = fy < 34 ? Math.Min(fy, GoalY0 - 1.5) : Math.Max(fy, GoalY1 + 1.5);
                _deadPath.Add((_tm + 0.6, ox, oy));
            }
            _deadPath.Add((tEnd, x, y));

            DbgRestart[(int)kind]++;
            if (kind == Restart.Corner) { _t[team].Stats.Corners++; Emit(MatchEventType.Corner, team, lane: LaneOf(team, y), phase: MatchPhase.Create, text: $"Corner to {_t[team].In.Name}"); }
            // vuruşu yapan: menajerin duran top listesinde sahadaki ilk oyuncu (ListedTaker — penaltı, korner, kaleye MatchFreeKickFarDist m'den yakın serbest vuruş); liste yoksa kornerde sahadaki en iyi korner bileşiği (uzaklığa bakılmaz: kornerci bellidir, bayrağa o gider — karar),
            // serbest vuruşta en iyi serbest vuruş, yoksa en yakın
            var t = _t[team];
            double fkW = kind == Restart.FreeKick && Dist(Gx(team, x), Gy(team, y), L, 34) < _c.MatchFreeKickFarDist ? 0.3 : 0.6;   // kaleye 42 m içindeki serbest vuruşta uzmanlık için 30 m'den gelinir (puan başına 3,3 m), uzakta yakındaki alır
            _taker = ListedTaker(t, kind, x, y) ?? (kind == Restart.Corner ? (t.Pitch.Where(p => !p.Gk).OrderByDescending(p => p.Comp[(int)Comp.Corner]).FirstOrDefault() ?? t.Pitch.Where(p => !p.Gk).OrderBy(p => Dist(p.X, p.Y, x, y)).FirstOrDefault())
                   : kind == Restart.FreeKick ? t.Pitch.Where(p => !p.Gk).OrderByDescending(p => p.Comp[(int)Comp.FreeKick] - Dist(p.X, p.Y, x, y) * fkW).FirstOrDefault()
                   : kind == Restart.Penalty ? t.Pitch.Where(p => !p.Gk).OrderByDescending(p => p.Comp[(int)Comp.Penalty]).FirstOrDefault()
                   : kind == Restart.GoalKick ? t.Gk
                   : t.Pitch.Where(p => !p.Gk).OrderBy(p => Dist(p.X, p.Y, x, y)).FirstOrDefault());
            if (_taker == null) _taker = t.Pitch.FirstOrDefault();
            // taç: atıcıya en yakın iki saha oyuncusu topa gelir (Behave: biri 8 m ileride 4 m içeride, biri 6 m geride 5 m içeride) — atışın adresi olur; yorum satırı yok (maçta ~40 taç)
            _throwMates.Clear();
            if (kind == Restart.ThrowIn) { foreach (var m in t.Pitch.Where(p => !p.Gk && p != _taker).OrderBy(p => Dist(p.X, p.Y, x, y)).Take(2)) _throwMates.Add(m); if (_taker != null) _taker.OutsideUntil = _restartAt + 6.0; }   // atıcı beklerken de çizginin dışına geçebilir
            if (_chain == null || _chain.Team != team) StartChain(team);
            // BARAJ (serbest vuruş; karar: yere göre 2–4 kişi yeter, kalan savunmacılar adam tutar): doğrudan vuruş menzilinde (kaleye 30 m, orta çizgiden 18 m içinde) ortada ve yakında (25 m, ±10 m) MatchWallCentral,
            // menzilin kalanında MatchWallShot; ortanın açılacağı yerlerde (kenar ya da 30–38 m) MatchWallWide, 38–46 m'de MatchWallFar; daha uzakta yok. Topun 9,15 m kale tarafında, top–kale ortası doğrusuna dik,
            // omuz omuza — baraj noktasına en yakın saha oyuncuları, sıradaki yerlerini bulundukları yana göre alır (birbirinin önünden geçmezler: baraj hemen sıraya girer).
            _wall.Clear();
            foreach (var q in _all) { q.SpMark = null; q.SpUp = false; q.SpPost = false; q.SpBack = false; q.SpZone = -1; }
            if (kind == Restart.FreeKick)
            {
                double fxg = Gx(team, x), fyg = Gy(team, y), dg = Dist(fxg, fyg, L, 34);
                bool shotRange = dg < 30 && Math.Abs(fyg - 34) < 18;
                int n = shotRange ? (dg < 25 && Math.Abs(fyg - 34) < 10 ? _c.MatchWallCentral : _c.MatchWallShot) : dg < 38 ? _c.MatchWallWide : dg < 46 ? _c.MatchWallFar : 0;
                if (n > 0)
                {
                    double gxG = team == 0 ? L : 0, ux = gxG - x, uy = 34 - y, ul = Math.Sqrt(ux * ux + uy * uy); if (ul < 0.1) { ux = team == 0 ? 1 : -1; uy = 0; ul = 1; }
                    _wallX = x + ux / ul * 9.15; _wallY = y + uy / ul * 9.15; _wallPX = -uy / ul; _wallPY = ux / ul;
                    // sıra saha içinde kalır: uç yerler çizgilerin dışına taşıyorsa (kale çizgisi / taç dibindeki serbest vuruş) baraj kendi çizgisi boyunca içeri kayar — üyeler üst üste binmez
                    double half = (n - 1) / 2.0 * WallGap + 0.5, lo = -1e9, hi = 1e9;
                    if (Math.Abs(_wallPX) > 1e-6) { double a = -_wallX / _wallPX, b = (L - _wallX) / _wallPX; lo = Math.Max(lo, Math.Min(a, b)); hi = Math.Min(hi, Math.Max(a, b)); }
                    if (Math.Abs(_wallPY) > 1e-6) { double a = -_wallY / _wallPY, b = (W - _wallY) / _wallPY; lo = Math.Max(lo, Math.Min(a, b)); hi = Math.Min(hi, Math.Max(a, b)); }
                    double slide = lo + half > hi - half ? (lo + hi) / 2 : Clamp(0, lo + half, hi - half);
                    _wallX += _wallPX * slide; _wallY += _wallPY * slide;
                    foreach (var d in _t[1 - team].Pitch.Where(d => !d.Gk).OrderBy(d => Dist(d.X, d.Y, _wallX, _wallY)).Take(n).OrderBy(d => (d.X - _wallX) * _wallPX + (d.Y - _wallY) * _wallPY).ThenBy(d => d.Idx)) _wall.Add(d);
                }
            }
            if (kind == Restart.Corner || kind == Restart.FreeKick) SetPieceMarks(team, x, y, kind);
            if (kind == Restart.Penalty) BeginPenalty(team, fx, fy);
        }

        // =====================================================================
        // Penaltı kurulumu
        // =====================================================================
        /// <summary>Ceza sahası çevresindeki yerler, penaltı noktasına göre (hücum bakışı: dx geriye eksi, dy yana; m). Ön sıra: ceza yayının 0,9 m dışında beş yer (0°, ±20°, ±40° — nokta 9,15 m) ve ceza sahası çizgisinin
        /// 0,9 m dışında, yayın iki yanında dörder yer (3 m arayla). Arka sıra (ön sıra dolunca): yayın 3,5 m dışında dört, çizginin 3,5 m dışında altı yer. Komşu yerler en az 3 m ayrık (takım arkadaşları 2,2 m'den yakın duramaz).</summary>
        private static readonly (double dx, double dy, bool back)[] PenaltySpots =
        {
            (-10.05, 0, false), (-9.44, 3.44, false), (-9.44, -3.44, false), (-7.70, 6.46, false), (-7.70, -6.46, false),
            (-6.4, 9.5, false), (-6.4, -9.5, false), (-6.4, 12.5, false), (-6.4, -12.5, false), (-6.4, 15.5, false), (-6.4, -15.5, false), (-6.4, 18.5, false), (-6.4, -18.5, false),
            (-12.46, 2.20, true), (-12.46, -2.20, true), (-10.96, 6.33, true), (-10.96, -6.33, true),
            (-9.0, 11.0, true), (-9.0, -11.0, true), (-9.0, 14.0, true), (-9.0, -14.0, true), (-9.0, 17.0, true), (-9.0, -17.0, true),
        };
        private const double PenaltyBackCost = 6.0;   // arka sıradaki yer ön sıradakinden bu kadar metre "uzak" sayılır (ön sıra önce dolar)

        /// <summary>Ceza sahası çevresine dizilenler: vuran takımın ileri oyuncuları ve orta sahası (satır ≤ 2), savunan takımın forvetleri dışındaki saha oyuncuları (satır ≥ 1). Ötekiler geride kalır (PenaltyGuard).</summary>
        private static bool PenaltyLines(PS p, int attTeam) => !p.Gk && (p.Team == attTeam ? p.Row <= 2 : p.Row >= 1);

        /// <summary>Geride kalanların yeri (genel koordinat): vuran takımın ön liberosu ceza sahasının 14 m gerisinde, bekleri ve stoperleri orta çizginin önünde (kontra emniyeti), kalecisi kendi ceza sahasının önünde;
        /// savunan takımın forvetleri orta çizginin kendi tarafında (kontra adresi).</summary>
        private (double x, double y, bool slot) PenaltyGuard(PS p, int attTeam)
        {
            double tx, ty;
            if (p.Gk) { tx = 18; ty = 34; }
            else if (p.Team == attTeam) { bool wide = p.Col == 0 || p.Col == 4; tx = p.Row == 3 ? 74 : wide ? 64 : 57; ty = 34 + (p.HY - 34) * (p.Row == 3 ? 0.5 : 0.8); }
            else { tx = 42; ty = 34 + (p.HY - 34) * 0.6; }
            return (Gx(p.Team, tx), Gy(p.Team, ty), false);
        }

        /// <summary>Oyuncuya yer: dizilenlerdense en yakın boş yer (arka sıra PenaltyBackCost m uzak sayılır), yer kalmadıysa ya da geride kalanlardansa emniyet yeri. Kurulum sürerken oyuna giren oyuncu da buradan yer alır.</summary>
        private (double x, double y, bool slot) PenaltyPlace(PS p)
        {
            if (PenaltyLines(p, _restartTeam))
            {
                int bs = -1; double best = double.MaxValue;
                for (int s = 0; s < _penSlots.Count; s++)
                {
                    if (_penUsed[s]) continue;
                    double c = Dist(p.X, p.Y, _penSlots[s].x, _penSlots[s].y) + (_penSlots[s].back ? PenaltyBackCost : 0);
                    if (c < best) { best = c; bs = s; }
                }
                if (bs >= 0) { _penUsed[bs] = true; return (_penSlots[bs].x, _penSlots[bs].y, true); }
            }
            return PenaltyGuard(p, _restartTeam);
        }

        /// <summary>Penaltı verildi (SetRestart): olay yazılır ("Penalty to …" — takım = penaltıyı kazanan, oyuncu = vurucu, öteki = faulü yapan; maç ekranının PENALTY afişi), düdük sonrası duraksama, işaretteki bekleme
        /// ve gerilme mesafesi çekilir (MatchPenaltyHold / Pause / RunUp), top duraksamadan sonra MatchPenaltyBallTime sn'de noktaya taşınır, dizilenlere yer dağıtılır: her adımda birbirine en yakın (oyuncu, boş yer) çifti
        /// eşlenir — yakındaki yakın yeri alır, kimse sahayı boydan boya geçmez.</summary>
        private void BeginPenalty(int team, double fx, double fy)
        {
            _penState = 0; _penStateAt = _tm; _penTaker = _taker; _penGoAt = 0;
            _penHoldUntil = _tm + Between(_c.MatchPenaltyHold); _penPause = Between(_c.MatchPenaltyPause); _penRunUp = Between(_c.MatchPenaltyRunUp);
            _deadPath.Clear(); _deadPath.Add((_tm, fx, fy)); _deadPath.Add((_penHoldUntil, fx, fy)); _deadPath.Add((_penHoldUntil + Math.Max(0.5, _c.MatchPenaltyBallTime), _restartX, _restartY));
            Emit(MatchEventType.Penalty, team, lane: Lane.Centre, phase: MatchPhase.Create, player: _taker?.P.Id ?? -1, other: _penFouler?.P.Id ?? -1,
                text: _taker != null ? $"Penalty to {_t[team].In.Name}! {Surname(_taker.P.Name)} to take it" : $"Penalty to {_t[team].In.Name}!");
            _penSlots.Clear(); _penUsed.Clear(); _penPos.Clear();
            foreach (var sp in PenaltySpots) { _penSlots.Add((Gx(team, 94 + sp.dx), Gy(team, 34 + sp.dy), sp.back)); _penUsed.Add(false); }
            var cand = new List<PS>(22);
            foreach (var t in _t) foreach (var p in t.Pitch) if (p != _taker && PenaltyLines(p, team)) cand.Add(p);
            while (cand.Count > 0)
            {
                int bi = -1, bs = -1; double best = double.MaxValue;
                for (int i = 0; i < cand.Count; i++)
                    for (int s = 0; s < _penSlots.Count; s++)
                    {
                        if (_penUsed[s]) continue;
                        double c = Dist(cand[i].X, cand[i].Y, _penSlots[s].x, _penSlots[s].y) + (_penSlots[s].back ? PenaltyBackCost : 0);
                        if (c < best) { best = c; bi = i; bs = s; }
                    }
                if (bi < 0) break;   // yer kalmadı: kalanlar emniyet yerine (PenaltyBehave → PenaltyPlace)
                _penUsed[bs] = true; _penPos[cand[bi]] = (_penSlots[bs].x, _penSlots[bs].y, true); cand.RemoveAt(bi);
            }
        }

        /// <summary>Aralıktan kura: { alt, üst } (tek değer verilmişse o).</summary>
        private double Between(double[] range) => range == null || range.Length == 0 ? 0 : range.Length == 1 ? range[0] : range[0] + Rnd() * Math.Max(0, range[1] - range[0]);

        /// <summary>Nokta penaltıda yasak bölgede mi: ceza sahasının içi ya da penaltı noktasının 9,15 m içi (vuran takımın hücum yönüne göre).</summary>
        private bool InPenaltyZone(double x, double y)
        {
            double ax = Gx(_restartTeam, x), ay = Gy(_restartTeam, y);
            return ax > 88.5 && Math.Abs(ay - 34) < 20.16 || Dist(ax, ay, 94, 34) < 9.15;
        }

        /// <summary>Diziliş tamam mı: vurucu ve savunan kaleci dışında yasak bölgede kimse yok, dizilenler yerlerinin 2 m içinde, kaleci çizgisinde.</summary>
        private bool PenaltyReady()
        {
            foreach (var t in _t)
                foreach (var p in t.Pitch)
                {
                    if (p == _taker) continue;
                    if (p.Gk && p.Team != _restartTeam) { if (Dist(p.X, p.Y, Gx(p.Team, 0.6), Gy(p.Team, 34)) > 1.5) return false; continue; }
                    if (InPenaltyZone(p.X, p.Y)) return false;
                    if (_penPos.TryGetValue(p, out var pos) && pos.slot && Dist(p.X, p.Y, pos.x, pos.y) > 2.0) return false;
                }
            return true;
        }

        /// <summary>Penaltının akışı (ölü top adımı): 0 düdük sonrası duraksama (herkes olduğu yerde) → 1 herkes yerine yürür, vurucu topun başına gelir (diziliş tamamlanınca, en geç MatchPenaltySetupMax sn sonra) →
        /// 2 vurucu MatchPenaltyRunUp m gerilir → 3 işarette MatchPenaltyPause sn bekler → 4 topa koşar ve vurur. Vurucu oyundan çıkarsa (sakatlık) topa en yakın arkadaşı alır, akış topa gelişten yeniden başlar.</summary>
        private void PenaltyTick()
        {
            DeadBallTravel();
            var att = _t[_restartTeam];
            if (_taker == null || !_taker.OnPitch) _taker = ListedTaker(att, Restart.Penalty, _restartX, _restartY) ?? NearestTaker(att);
            if (_taker != _penTaker) { _penTaker = _taker; if (_penState > 1) { _penState = 1; _penStateAt = _tm; } }
            if (_taker == null) { ExecuteRestart(); return; }
            double back = _restartTeam == 0 ? -1 : 1, since = _tm - _penStateAt;
            switch (_penState)
            {
                case 0:
                    if (_tm >= _penHoldUntil) { _penState = 1; _penStateAt = _tm; }
                    break;
                case 1:
                {
                    bool atBall = Dist(_taker.X, _taker.Y, _restartX + back * 1.0, _restartY) < 1.0, ballThere = since >= Math.Max(0.5, _c.MatchPenaltyBallTime);
                    if (atBall && ballThere && (PenaltyReady() || since >= _c.MatchPenaltySetupMax) || since >= _c.MatchPenaltySetupMax + 8.0) { _penState = 2; _penStateAt = _tm; }
                    break;
                }
                case 2:
                    PenaltyMark(out double mx, out double my);
                    if (Dist(_taker.X, _taker.Y, mx, my) < 0.4 || since >= 5.0) { _penState = 3; _penStateAt = _tm; _penGoAt = _tm + _penPause; }
                    break;
                case 3:
                    if (_tm >= _penGoAt) { _penState = 4; _penStateAt = _tm; }
                    break;
                default:
                    if (Dist(_taker.X, _taker.Y, _restartX + back * 0.8, _restartY) < 0.9 || since >= 3.0) ExecuteRestart();
                    break;
            }
        }

        /// <summary>Vurucunun gerildiği işaret: topun MatchPenaltyRunUp m gerisinde, 1,2 m yanda (oyuncuya göre sol / sağ — herkes aynı açıdan gelmez).</summary>
        private void PenaltyMark(out double x, out double y)
        {
            double back = _restartTeam == 0 ? -1 : 1, side = _taker != null && _taker.Idx % 2 == 0 ? 1 : -1;
            x = _restartX + back * _penRunUp; y = _restartY + side * 1.2;
        }

        /// <summary>Penaltıda herkesin hedefi (Behave yerine): duraksamada olduğu yer; vurucu akışın adımına göre topun başı / işaret / top; savunan kaleci çizgisinin ortası; ötekiler kendi yerleri (PenaltyPlace).
        /// Hız Move'da: yürüyüş (MatchPenaltyWalkPace), uzaktan gelen hafif koşu (MatchPenaltyJogPace), vurucunun son koşusu MatchPenaltyRunPace.</summary>
        private void PenaltyBehave()
        {
            int at = _restartTeam; double back = at == 0 ? -1 : 1; bool hold = _penState == 0;
            foreach (var t in _t)
                foreach (var p in t.Pitch)
                {
                    p.Sprint = false; p.Chase = true; p.Pressing = false; p.CoverMode = false; p.Carrying = false;
                    double gx, gy;
                    if (hold) { gx = p.X; gy = p.Y; }
                    else if (p == _taker)
                    {
                        if (_penState == 2 || _penState == 3) PenaltyMark(out gx, out gy);
                        else { gx = _restartX + back * (_penState >= 4 ? 0.8 : 1.0); gy = _restartY; }
                    }
                    else if (p.Gk && t.Index != at) { gx = Gx(t.Index, 0.6); gy = Gy(t.Index, 34); }
                    else
                    {
                        if (!_penPos.TryGetValue(p, out var pos)) { pos = PenaltyPlace(p); _penPos[p] = pos; }
                        gx = pos.x; gy = pos.y;
                    }
                    p.TX = gx; p.TY = gy;
                }
        }
        private readonly List<PS> _wall = new List<PS>(); private double _wallX, _wallY, _wallPX, _wallPY;   // baraj: üyeler, merkez (genel koordinat), dik yön
        private const double WallGap = 1.3;   // barajda iki üyenin arası (omuz omuza), m

        private void SetKickOff(int team, bool shape = true)
        {
            SetRestart(Restart.KickOff, team, L / 2, W / 2, 3.0);
            _taker = KickOffTaker(team);
            if (shape) foreach (var t in _t) KickOffShape(t, t.Index == team);
            foreach (var t in _t) foreach (var p in t.Pitch) { p.X = Gx(t.Index, p.KX); p.Y = Gy(t.Index, p.KY); p.TX = p.X; p.TY = p.Y; p.VX = p.VY = 0; }
            _scorer = null;
        }
        /// <summary>Top tarafındaki bek kanattaki topu tutana çıkar mı: bek / kanat beki (sütun 0/4, satır ≥ 3), topu tutan kendi kanadında (|y − 34| > 12), kalemize 60 m içinde, 20 m'den yakın ve bek onun kale tarafında (2 m+). Presçi, pas okuyucu ve markajcı değilse (önceki dallar).</summary>
        /// <summary>Top tarafındaki bek kanattaki topa çıkar mı: hedef oyuncu (topu tutan ya da uçuştaki pasın alıcısı) ve topun yeri / varış noktası (takım bakışı). Uçuşta menzil 26 m (öngörü: pas kanada gidince bek beklemez, hatla geri kaçmaz), topu tutana 20 m.</summary>
        private bool FbEngage(PS p, PS target, double hxg, double hyg, bool flight, int ti)
        {
            if (target == null || target.Gk) return false;
            if (!((p.Col == 0 || p.Col == 4) && p.Row >= 3)) return false;
            if ((hyg < 34) != (p.HY < 34)) return false;
            if (Math.Abs(hyg - 34) <= 12) return false;
            if (hxg >= 60) return false;
            if (Dist(p.X, p.Y, Gx(ti, hxg), Gy(ti, hyg)) >= (flight ? 26 : 20)) return false;
            if (Gx(ti, p.X) >= hxg - 2) return false;
            return true;
        }
        /// <summary>Bek çıkışı için hedef: topu tutan (ayakta) ya da uçuştaki pasın (şut değil) alıcısı; top yeri / varış noktası takım bakışıyla.</summary>
        private bool FbEngageNow(PS p, int ti, out PS target, out double hxg, out double hyg, out bool flight)
        {
            target = null; hxg = hyg = 0; flight = false;
            if (_b.State == BallState.Held && _b.Holder != null && _b.Holder.Team != ti) { target = _b.Holder; hxg = Gx(ti, target.X); hyg = Gy(ti, target.Y); return FbEngage(p, target, hxg, hyg, false, ti); }
            if (_b.State == BallState.Flight && !_b.IsShot && _b.Receiver != null && _b.Receiver.Team != ti) { target = _b.Receiver; flight = true; hxg = Gx(ti, _b.FX1); hyg = Gy(ti, _b.FY1); return FbEngage(p, target, hxg, hyg, true, ti); }
            return false;
        }
        /// <summary>MENAJERİN DURAN TOP LİSTESİ (Squad › Set Pieces; MatchTeamInput.SetPieces): penaltıda, kornerde ve kaleye MatchFreeKickFarDist m'den yakın serbest vuruşta listedeki sırayla sahadaki ilk oyuncu
        /// (kaleci de olabilir). Liste yoksa, boşsa ya da listeden sahada kimse yoksa null — motor kendi seçer. Kura çekmez (listesiz takımın maçı aynı kalır).</summary>
        private PS ListedTaker(TS t, Restart kind, double x, double y)
        {
            var lists = t.In.SetPieces; if (lists == null) return null;
            int k = kind == Restart.Penalty ? (int)SetPieceKind.Penalty : kind == Restart.FreeKick ? (int)SetPieceKind.FreeKick : kind == Restart.Corner ? (int)SetPieceKind.Corner : -1;
            if (k < 0 || k >= lists.Length || lists[k] == null || lists[k].Length == 0) return null;
            if (kind == Restart.FreeKick && Dist(Gx(t.Index, x), Gy(t.Index, y), L, 34) >= _c.MatchFreeKickFarDist) return null;   // uzak serbest vuruş: topa en yakın (oyun çabuk başlar)
            foreach (int id in lists[k]) foreach (var p in t.Pitch) if (p.P.Id == id && p.OnPitch) return p;
            return null;
        }

        /// <summary>Bekleyen duran topun vurucusu düşünce (değişiklik, kırmızı): topa en yakın saha oyuncusu; kale vuruşunda kaleci; kimse yoksa listenin ilki.</summary>
        private PS NearestTaker(TS t) => _restart == Restart.GoalKick && t.Gk != null && t.Gk.OnPitch ? t.Gk
            : t.Pitch.Where(p => !p.Gk).OrderBy(p => Dist(p.X, p.Y, _restartX, _restartY)).FirstOrDefault() ?? t.Pitch.FirstOrDefault();

        private PS KickOffTaker(int team) => _t[team].Pitch.Where(p => !p.Gk).OrderBy(p => p.Row).ThenBy(p => Math.Abs(p.Col - 2)).FirstOrDefault();

        /// <summary>Gol sonrası santraya dönüş: sevinç biter, diziliş kurulur, herkes yerine yürür / koşar (Behave: kickOff hedefi), top 5 sn'de ağdan santra noktasına taşınır. Herkes 1,5 m içine gelince (en geç 20 sn) SetKickOff aynı dizilişle başlatır.</summary>
        private void BeginKickOffWalk(int team)
        {
            _kickOffWalk = true; _walkUntil = _tm + 20.0; _scorer = null;
            _taker = KickOffTaker(team);
            foreach (var t in _t) KickOffShape(t, t.Index == team);
            _deadPath.Clear(); _deadPath.Add((_tm, _b.X, _b.Y)); _deadPath.Add((_tm + 5.0, L / 2, W / 2));
        }

        /// <summary>Başlama vuruşu dizilişi (FM düzeni; takım bakışı, orta çizgi x = 50). Vuran takım: forvet santra noktasında; diğer forvet, hücum ortası, orta saha ve ön libero santra yuvarlağının kenarında 6,5–8 m geride
        /// (tek merkez oyuncu vuranın tam arkasına değil çaprazına); kanatlar orta çizgide 21 m açıkta; bekler 14 m geride açıkta; stoperler 19,5 m geride. Karşı takım: iki forvet yuvarlağın kenarında (2,5 m geride, ±9 m), tek forvet
        /// yuvarlağın önünde (9,5 m geride, ortada); hücum ortası 10 m (tek forvetin arkasındaysa 13,5 m), orta saha 11,5 m, ön libero 14 m; kanat ve kanat bekleri 13 m geride 21 m açıkta, dörtlü savunmanın bekleri 17 m geride 18 m açıkta,
        /// stoperler 19 m geride (ikili ±7 m, üçlü ±12 m). Kaleci ceza noktası civarında (vuran 12 m, karşı 9 m). Takım arkadaşları en az 4 m ayrık (gerekirse derin olan geriye alınır); karşı takımda kimse yuvarlağın içine girmez.</summary>
        private void KickOffShape(TS t, bool kicking)
        {
            var list = t.Pitch.OrderBy(p => p.Row).ThenBy(p => Math.Abs(p.HY - 34)).ToList();
            foreach (var p in list) { p.KX = 0; p.KY = 0; }
            // her santra biraz farklı: oyuncu başına yer sapması (derinlik σ 1,2 m, yan σ 1,5 m; vurucu ve kaleci hariç), vuran takımda yarı yarıya ikinci bir oyuncu (en yakın ileri oyuncu) vurucunun yanında durur
            PS second = kicking && Rnd() < 0.5 ? t.Pitch.Where(q => q != _taker && !q.Gk && q.Row <= 1 && q.Col != 0 && q.Col != 4).OrderBy(q => q.Row).ThenBy(q => Math.Abs(q.HY - 34)).FirstOrDefault() : null;
            double secondSide = Rnd() < 0.5 ? 1 : -1;
            foreach (var p in list)
            {
                double dy = p.HY - 34, depth, lat; bool wide = p.Col == 0 || p.Col == 4;
                int inner = t.Pitch.Count(q => q.Row == p.Row && q.Col != 0 && q.Col != 4);
                if (p.Gk) { depth = L / 2 - (kicking ? 12 : 9); lat = 0; }
                else if (kicking && p == _taker) { depth = 0.8; lat = 0; }
                else if (kicking && p == second) { depth = 1.2; lat = secondSide * 2.2; }
                else if (kicking)
                {
                    if (wide) { depth = p.Row <= 1 ? 1.0 : p.Row == 2 ? 5 : 14; lat = dy * 0.84; }
                    else
                    {
                        switch (p.Row) { case 0: depth = 7; lat = dy * 0.55; break; case 1: depth = 7.5; lat = dy * 0.8; break; case 2: depth = 8; lat = dy * 0.8; break; case 3: depth = 6.5; lat = dy * 0.8; break; default: depth = 19.5; lat = dy * 0.65; break; }
                        if (Math.Abs(lat) < 1 && p.Row <= 3) lat = p.Row % 2 == 0 ? 5 : -5;
                    }
                }
                else
                {
                    bool loneSt = t.Pitch.Count(q => q.Row == 0) == 1;
                    if (wide) { depth = p.Row >= 4 ? 17 : 13; lat = dy * (p.Row >= 4 ? 0.72 : 0.84); }
                    else switch (p.Row)
                    {
                        case 0: if (inner == 1) { depth = 9.5; lat = 0; } else { depth = 2.5; lat = dy * 0.84; } break;
                        case 1: depth = loneSt ? 13.5 : 10; lat = dy * 0.8; break;
                        case 2: depth = 11.5; lat = dy * 0.8; break;
                        case 3: depth = 14; lat = dy * 0.8; break;
                        default: depth = 19; lat = dy * 0.65; break;
                    }
                }
                if (!p.Gk && p != _taker && p != second) { depth += Clamp(Gauss() * 1.2, -2.5, 2.5); lat += Clamp(Gauss() * 1.5, -3.0, 3.0); }
                double x = L / 2 - depth, y = Clamp(34 + lat, 2, W - 2);
                for (int k = 0; k < 12; k++)
                {
                    bool clash = false;
                    foreach (var q in list) { if (q == p || q.KX == 0 && q.KY == 0) continue; if (Dist(x, y, q.KX, q.KY) < (p == second || q == second ? 2.0 : 4.0)) { clash = true; break; } }
                    if (!kicking && !p.Gk && Dist(x, y, L / 2, 34) < 9.4) clash = true;
                    if (!clash) break;
                    x -= 1.0;
                }
                p.KX = x; p.KY = y;
            }
            foreach (var p in list) { if (p.KX > L / 2 - 0.8) p.KX = L / 2 - 0.8; }
        }

        // İnsan ve AI için aynı kural. Skor taktiği doğrudan değiştirmez.
        // Zaman geçirme de sahaya ulaşmış talimattan ve mentaliteden gelir.
        private double Tw(int ti) => _t[ti].D.TimeWaste;

        private void ExecuteRestart()
        {
            var kind = _restart; var t = _t[_restartTeam];
            if (kind == Restart.KickOff) _halfKick = false;   // ikinci yarı başladı: devre arası aralığı kapandı
            var taker = _taker != null && _taker.OnPitch ? _taker : ListedTaker(t, kind, _restartX, _restartY) ?? NearestTaker(t);   // vurucu sahadan çıktıysa listedeki sıradaki, yoksa topa en yakın saha oyuncusu (kaleci değil — kale vuruşu dışında)
            _restart = Restart.None;
            if (taker == null) { Loose(_restartX, _restartY, 0, 0, _restartTeam); return; }
            // Zaman geçirmenin bedeli: etkin zaman geçirme 0,5'in üstündeyken her duran topta (başlama vuruşu ve penaltı dışında) vurucu geciktirmeden sarı kart görebilir — MatchDelayYellowPct × (tw − 0,5) × 2 (%); takım başına maçta en çok bir
            if (kind != Restart.KickOff && kind != Restart.Penalty && !t.DelayBooked && _tm >= _cardFrom)   // ilk dakikalarda kart yok
            {
                double twk = Tw(_restartTeam);
                if (twk > 0.5 && Rnd() < _c.MatchDelayYellowPct / 100.0 * (twk - 0.5) * 2)
                {
                    t.DelayBooked = true;
                    if (taker.Rec.Yellow >= 1) SendOff(t, taker, "Second yellow — red card (delaying the restart)", false);
                    else { taker.Rec.Yellow++; t.Stats.Yellows++; taker.Rec.Points -= 0.10; Emit(MatchEventType.YellowCard, t.Index, player: taker.P.Id, text: $"Yellow card: {Surname(taker.P.Name)} — delaying the restart"); }
                }
            }
            if (kind == Restart.ThrowIn) { taker.X = _restartX; taker.Y = _restartY < 34 ? -0.9 : W + 0.9; taker.TX = taker.X; taker.TY = taker.Y; taker.Throwing = true; taker.OutsideUntil = _tm + 1.0; }   // taç: atıcı çizginin 0,9 m dışında, top çizginin üstünde elinde (Move'daki saha sınırı ona uygulanmaz)
            else { taker.X = _restartX + (taker.Team == 0 ? -0.8 : 0.8); taker.Y = Clamp(_restartY, 0.5, W - 0.5); }   // durur: top hücum yönünde önüne konur (koşu yönünde geriye sıçramaz)
            taker.VX = taker.VY = 0;
            taker.GkHands = false;
            _b.X = _restartX; _b.Y = _restartY; _b.State = BallState.Held; _b.Holder = taker; _b.LastTeam = _restartTeam; _deadPath.Clear();
            switch (kind)
            {
                case Restart.KickOff:
                {
                    var m = t.Pitch.Where(p => p != taker && !p.Gk).OrderBy(p => Dist(p, taker)).FirstOrDefault();
                    if (m != null) Pass(taker, m, false, true); else taker.NextDecision = _tm;
                    break;
                }
                case Restart.Corner: Cross(taker, true); break;
                case Restart.Penalty: Shoot(taker, ChanceType.Penalty, null); break;
                case Restart.FreeKick:
                {
                    double gx = Gx(taker.Team, taker.X), gy = Gy(taker.Team, taker.Y);
                    double dg = Dist(gx, gy, L, 34);
                    if (dg < 30 && Math.Abs(gy - 34) < 18) Shoot(taker, ChanceType.FreeKick, null);   // 30 m'ye kadar ve açıdan doğrudan vuruş (barajın üstünden, havadan)
                    else if (dg < _c.MatchFreeKickFarDist) Cross(taker, false, true);
                    else { taker.NextDecision = _tm; taker.MustPass = true; }   // uzak serbest vuruş: pasla başlar (sürerek değil)
                    break;
                }
                case Restart.ThrowIn: taker.NextDecision = _tm + 0.4; taker.MustPass = true; break;   // taç: 0,4 sn sonra elden atış (ThrowIn — Decide'ın başında)
                default: taker.NextDecision = _tm + 0.5; taker.MustPass = true; if (kind == Restart.GoalKick) _gkKick = taker; break;   // kale vuruşu: pasla başlar (sürüş, bekleme ve şut yok); ofsayt yok (_gkKick)
            }
        }

        // =====================================================================
        // Davranış (hedef seçimi) ve hareket
        // =====================================================================
        private static double RunAcceleration(PS p, double tire) =>
            (3.0 + 2.5 * p.P.Attributes.Fm(Attr.Acceleration) / 20.0) * (1 - 0.25 * tire);

        // Koşu, pres ve pas hesabında aynı iki evre. İlk ivme sürat tavanından bağımsızdır.
        private const double LateAcceleration = 0.72;
        private static double SprintLimit(PS p, double tire, bool chase)
        {
            double burst = chase ? 0.20 : 0.22;
            return p.MaxSpeed * (1 - 0.04 * (1 - p.Energy / 100.0)) * (1 - 0.28 * tire)
                * (1 - burst * (1 - p.Burst) - 0.10 * tire);
        }

        private static (double distance, double speed) SpeedUp(double v, double cap, double split, double accel, double time)
        {
            double early = Math.Min(time, Math.Max(0, Math.Min(split, cap) - v) / accel);
            double peak = Math.Min(cap, v + early * accel);
            double distance = (v + peak) * 0.5 * early;
            time -= early;
            double late = Math.Min(time, (cap - peak) / (accel * LateAcceleration));
            double end = Math.Min(cap, peak + late * accel * LateAcceleration);
            return (distance + (peak + end) * 0.5 * late + end * (time - late), end);
        }

        private static double ReachTime(PS p, double x, double y, double radius)
        {
            double dx = x - p.X, dy = y - p.Y, d = Math.Sqrt(dx * dx + dy * dy);
            if (d <= radius) return 0;
            double tire = Tire(p), accel = RunAcceleration(p, tire);
            double top = Math.Max(1, SprintLimit(p, tire, true));
            double v = Math.Min(top, (p.VX * dx + p.VY * dy) / d);
            double seconds = Math.Max(0, -v / (1.6 * accel));
            double left = d - radius - 0.5 * v * seconds;
            v = Math.Max(0, v);
            for (int phase = 0; phase < 2; phase++)
            {
                double end = phase == 0 ? Math.Min(top, 0.60 * p.MaxSpeed) : top;
                if (end <= v) continue;
                double a = phase == 0 ? accel : accel * LateAcceleration;
                double duration = (end - v) / a, length = (v + end) * 0.5 * duration;
                if (left <= length) return seconds + (Math.Sqrt(v * v + 2 * a * left) - v) / a;
                seconds += duration; left -= length; v = end;
            }
            return seconds + left / top;
        }

        private static double PressTime(PS p, double x, double y) => ReachTime(p, x, y, 1.5);
        private static bool CanMeetPass(PS p, double x, double y, double seconds) =>
            ReachTime(p, x, y, 1.0) <= Math.Max(0, seconds);

        // FlightTick topu ilerlettikten sonra ilk harekete karar verilir. Pası tanıma süresini
        // sadece bu ilk adımın zaman bütçesinden düş. Sonraki adımlarda aynı pas zaten görüldü.
        private double PassReadDelay(PS p)
        {
            if (_tm - _b.FT0 > Dt) return 0;
            return 0.24 * (20 - p.A.Fm(Attr.Anticipation)) / 19.0;
        }

        private (double x, double y) PassTarget(PS p)
        {
            double remaining = _b.FT1 - _tm;
            if (remaining > 0 && !_b.Lofted && !_b.Chip && !_b.Throw)
            {
                double dx = _b.FX1 - _b.X, dy = _b.FY1 - _b.Y;
                double delay = PassReadDelay(p);
                int n = Math.Min(48, 1 + (int)Math.Sqrt(dx * dx + dy * dy));
                for (int k = 1; k < n; k++)
                {
                    double f = (double)k / n, x = _b.X + dx * f, y = _b.Y + dy * f;
                    if (CanMeetPass(p, x, y, remaining * f - delay)) return (x, y);
                }
            }
            return (_b.FX1, _b.FY1);
        }

        // Kalıcı bir kaptan alanı yok. Değişiklik ve kartlardan sonra yalnız
        // sahada kalan oyuncular arasından seçilir. Eşitlikte sabit sıra.
        private static PS FieldLeader(TS team)
        {
            PS best = null;
            foreach (var p in team.Pitch)
                if (best == null || p.A[Attr.Leadership] > best.A[Attr.Leadership] ||
                    p.A[Attr.Leadership] == best.A[Attr.Leadership] && p.P.Id < best.P.Id) best = p;
            return best;
        }

        private static double Organisation(TS team)
        {
            var leader = FieldLeader(team);
            if (leader == null) return 0;
            double total = 0;
            foreach (var p in team.Pitch) total += p.A.Fm(Attr.Leadership);
            double mean = total / team.Pitch.Count;
            return Clamp((0.65 * (mean - 11) + 0.35 * (leader.A.Fm(Attr.Leadership) - 14)) / 10, -1, 1);
        }

        // Kalecinin uyarıları yakındaki savunmacıların hatayı düzeltmesine yardım eder.
        private double KeeperDepth(PS keeper, PS carrier, double bx, double by)
        {
            // Kaleci ile top arasındaki savunmacı, şut hattını kapattığı ölçüde çıkış ihtiyacını azaltır.
            int ti = keeper.Team;
            double cover = 0;
            foreach (var mate in keeper.Own.Pitch)
            {
                if (mate.Gk || _tm < mate.BeatenUntil) continue;
                double mx = Gx(ti, mate.X);
                if (mx < 0 || mx >= bx) continue;
                double offset = Math.Abs(Gy(ti, mate.Y) - 34 - (by - 34) * mx / bx);
                cover = Math.Max(cover, Clamp((2.8 - offset) / 2.1, 0, 1));
            }
            double central = Clamp(1 - Math.Abs(by - 34) / (bx + 3), 0, 1);
            double towards = Clamp((ti == 0 ? -carrier.VX : carrier.VX) / 6, -1, 1);
            double timing = (0.6 * keeper.A.Fm(Attr.OneOnOnes) + 0.4 * keeper.A.Fm(Attr.RushingOut) - 11) / 10;
            double advance = (0.6 + 0.30 * bx) * central * (1 - 0.64 * cover)
                * (1 + 0.18 * timing + 0.17 * towards);
            double depth = Math.Min(6.5, 1.0 + advance);
            depth = 1.5 + (depth - 1.5) * Clamp((20 - bx) / 5, 0, 1);
            return Math.Min(depth, Math.Max(0.1, bx * 0.78));
        }

        // Kaleci ritmi şuta tepki ve topa çıkışta farklı sürelerle kendini gösterir.
        // Süre uzadıkça kurtarış erişiminin fiziksel sınırı değişmez.
        private static double KeeperTimingDelay(PS gk, bool leavingLine)
        {
            double gap = RhythmGap(gk);
            double read = (gk.A.Fm(Attr.Anticipation) + gk.A.Fm(leavingLine ? Attr.RushingOut : Attr.Reflexes)) / 40.0;
            return gap * (0.55 + 0.45 * gap) * (leavingLine ? 0.18 : 0.055) * (1.15 - 0.40 * read);
        }

        private bool KeeperReady(PS gk) => gk.OnPitch && _tm >= gk.DownUntil &&
            _tm >= gk.FlapUntil && _tm >= gk.BeatenUntil;

        private bool KeeperCross(int team) => _b.IsCross && _b.Lofted &&
            Gx(team, _b.FX1) < 16.5 && Math.Abs(_b.FY1 - 34) < 20.16;

        private bool CanClaim(PS gk)
        {
            if (!KeeperReady(gk) || Gx(gk.Team, _b.X) >= 16.5 || Math.Abs(_b.Y - 34) >= 20.16) return false;
            double reach = _c.MatchKeeperClaimReach;
            // Çıkmadığı bir ortada yalnızca hemen yanına inen topa uzanabilir.
            if (_b.IsCross && !(gk.GkClaim && gk.GkClaimEv == _b.FT0))
                reach = Math.Min(reach, 1.05 + 0.035 * gk.A.Fm(Attr.AerialReach));
            return Dist(gk.X, gk.Y, _b.X, _b.Y) < reach;
        }

        private double KeeperGuidance(PS p)
        {
            var gk = p.Own.Gk;
            if (p.Row < 3 || gk == null || gk == p || !KeeperReady(gk)) return 0;
            double local = Clamp((34 - Dist(gk, p)) / 18, 0, 1);
            double guidance = (gk.A.Fm(Attr.Communication) - 11) / 10.0;
            if (_b.State == BallState.Flight && _b.LastTeam != p.Team && KeeperCross(p.Team))
            {
                double near = Clamp((14 - Dist(p.X, p.Y, _b.FX1, _b.FY1)) / 10, 0, 1);
                guidance += 0.55 * near * (gk.A.Fm(Attr.CommandOfArea) - 11) / 10.0;
            }
            return local * guidance;
        }

        private static double ConcessionMood(PS p, PS leader)
        {
            double loss = p.Gk || p.Row >= 4 ? -0.30 : -0.18;
            if (leader == null || p == leader) return loss;
            double support = Clamp((leader.A.Fm(Attr.Leadership) - 10) / 10.0, 0, 1);
            return loss * (1 - 0.20 * support);
        }

        // Sınırdaki yarışta risk alma eğilimi ile süre tahminindeki hatayı ayır.
        private static double SweepChance(PS gk, double me, double mate, double race, double error, double willingness)
        {
            double margin = race - me;
            if (mate < me || margin < -0.55) return 0;
            double risk = (gk.A.Fm(Attr.Eccentricity) - 10) / 10.0;
            double close = Clamp(1 - Math.Abs(margin) / 1.1, 0, 1);
            if (margin + error + 0.28 * risk * close <= 0) return 0;
            return Clamp(willingness * (1 + 0.25 * risk * close), 0, 1);
        }

        // Hattın gerisinde kalan tek bir bek bile tuzağı bozabilir.
        // Karar yalnızca hedefi etkiler. Ofsayt, pas anındaki gerçek konumdan okunur.
        private double LineStep(TS team, PS holder, double depth, double threat)
        {
            if (holder == null || holder.Team == team.Index || holder.Gk || team.D.Line <= 0.5 ||
                depth < 20 || depth >= L / 2 || threat > 0.15 || _tm - team.LostAt < 2) return 0;
            double space = Gx(team.Index, holder.X) - depth;
            double retreat = (team.Index == 0 ? holder.VX : -holder.VX) / 3;
            if (space < 6 || space > 36 || retreat <= 0) return 0;
            double weakest = 1;
            int count = 0;
            foreach (var q in team.Pitch)
            {
                if (q.Row != 4 || q.Gk) continue;
                double lag = depth - Gx(team.Index, q.X);
                if (lag > 4 || _tm < q.BeatenUntil || _tm < q.DuelUntil) return 0;
                if (lag < -6) continue;
                double timing = (q.A.Fm(Attr.Teamwork) + q.A.Fm(Attr.Anticipation)
                    + q.A.Fm(Attr.Positioning)) / 60.0;
                weakest = Math.Min(weakest, (0.45 + 0.55 * timing) * (1 - 0.4 * Tire(q))
                    * Clamp(1 - Math.Max(0, lag - 1) / 3, 0, 1));
                count++;
            }
            if (count < 3) return 0;
            return Math.Min(L / 2 - depth, weakest * Clamp(retreat, 0, 1)
                * (team.D.Line - 0.5) * 2 * _c.MatchOffsideStepUp);
        }

        private void Behave()
        {
            bool dead = _b.State == BallState.Dead;
            // ayıklama: rakip yarı sahasındaki top kaybından 5 sn sonra topun durumu (kaybedenin hesabına): 0 kaybeden geri aldı, 1 rakipte rakip yarı sahasında, 2 rakipte kaybedenin yarı sahasında, 3 duran top, 4 boş top
            if (Diag && _dbgSnapTeam >= 0 && !_dbgSnap && _tm - _dbgSnapAt >= 5.0)
            {
                _dbgSnap = true; int lt = _dbgSnapTeam;
                int k = dead ? 3 : _b.State == BallState.Loose ? 4 : _b.LastTeam == lt ? 0 : Gx(lt, _b.X) > 52.5 ? 1 : 2;
                DbgCp[lt, k]++;
            }
            if (dead && PenaltyPending) { PenaltyBehave(); return; }   // penaltı: herkes kendi yerine yürür (şekil, pres, koşu kuralları işlemez)
            for (int ti = 0; ti < 2; ti++)
            {
                var t = _t[ti]; var opp = _t[1 - ti]; var D = t.D;
                bool inPoss = _b.LastTeam == ti;
                double bx = Gx(ti, _b.X), by = Gy(ti, _b.Y);
                // Savunma topun 1,5 sn sonraki yerine göre durur (öngörü): uçuştaki topun varış yönü, taşınan topun hız yönü — hat ve blok topla birlikte değil, toptan önce çekilir (hat gerideyken forvetler ceza sahasına girebilir)
                double bvx = _b.State == BallState.Flight && _b.FT1 > _b.FT0 ? (_b.FX1 - _b.FX0) / (_b.FT1 - _b.FT0) : _b.State == BallState.Held && _b.Holder != null ? _b.Holder.VX : _b.VX;
                double bxAhead = Math.Min(bx, Gx(ti, _b.X + bvx * 1.5));
                bool kickOff = dead && (_restart == Restart.KickOff || _kickOffWalk);
                bool celeb = dead && _scorer != null;
                // Gerçek ofsayt sınırı: kaleci dahil sondan ikinci rakip; top daha ilerideyse sınır toptur.
                double oppLine = OffsideLine(ti);
                var holder = _b.State == BallState.Held ? _b.Holder : null;
                var pitch = t.Pitch;   // önbellekli liste (Behave OnPitch değiştirmez); salt okunur
                var looseNear = _b.State == BallState.Loose ? NearestOutfield(ti, _b.X, _b.Y, 999) : null;   // en yakın SAHA oyuncusu (kaleci kendi kararıyla çıkar — en yakın kaleciyken takımdan kimse topa gitmiyor, top boşta bekliyordu)   // her takımın en yakını her uzaklıktan kovalar (kimse gitmeyince top 5 sn sonra birine ışınlanıyordu)
                // presçiler (savunmada): topa en yakın iki saha oyuncusu
                PS press1 = null, press2 = null, press3 = null;
                bool cpReady = false;
                bool broken = !inPoss && !dead && bx > 34 && Rebuilding(ti);
                if (inPoss || dead) { t.Press1 = null; t.Regrouping = false; }
                if (!inPoss && !dead)
                {
                    // Topun konumu, takımın baskı çizgisi ve geçiş anı temel mesafeyi belirler.
                    bool oppHalf = bx > 55;
                    bool cpWindow = !broken && _tm - _turnoverAt < 2.0 + 4.0 * D.CounterPress;   // karşı pres penceresi: top kaybından sonraki 2 / 4 / 6 sn
                    double widthCp = cpWindow ? (0.5 - D.Width) * 20 : 0;   // dar hücum şekli top kaybında daha iyi karşı pres yeri: tetik + (0,5 − W) × 20 m (Very narrow +5,8 m, Very wide −3,8 m; iki yarı sahada da)
                    double cpk = cpWindow ? (D.CounterPress - 0.5) * 2 : 0;   // karşı pres payı pencerede: −1 (Regroup) … +1 (Gegenpress + Counter-press)
                    // karşı pres yeterli adam ister ("requires enough nearby players"): topa MatchCpNearbyRange m içinde MatchCpNearby saha oyuncusu yoksa karşı pres payı ve ikinci presçi düşer, takım şekle döner
                    cpReady = cpWindow && CounterSupport(t, _b.X, _b.Y);
                    // Dar yerleşim ve top kaybı bonusları iki yarı sahada da gerçek desteğe bağlı.
                    // Yakın müdahale ve geri çekilme talimatı destek yokken de geçerli.
                    if (!cpReady) { cpk = Math.Min(0, cpk); widthCp = Math.Min(0, widthCp); }
                    if (cpk > 0 && _c.MatchTireCp > 0) { double tt = 0; int nn = 0; foreach (var q in pitch) if (!q.Gk) { tt += Tire(q); nn++; } if (nn > 0) cpk *= Math.Max(0, 1 - _c.MatchTireCp * tt / nn); }   // yorgun takım karşı pres yapamaz: pay × (1 − MatchTireCp × saha oyuncularının ortalama yorgunluğu)
                    double trigger = (oppHalf
                        ? 3 + 12 * D.Press + (holder != null && _tm - holder.ReceivedAt < 1.0 ? (1 + 2 * D.Press) : 0) + _c.MatchCpTrigger * cpk   // rakip yarı sahasında seçici: düşük presli takım 7–12 m (blok kurar, rakibin kurulumuna basmaz), yüksek presli 15–21 m; karşı pres penceresinde ± 8 m (topu kaybettiği yerde geri ister / şekle döner)
                        : 14 + 14 * D.Press + (cpReady ? 6 * D.Press * 2 * D.CounterPress : 0) + _c.MatchLineTrigger * (D.Line - 0.5) * 2) + widthCp;   // karşı pres talimatı: top kaybından sonraki 2 / 4 / 6 sn'de tetik +0 / +6P / +12P; savunma hattı: yüksek hat kendi yarıda daha uzaktan basar (Much higher +4 m, Much lower −4 m — blok sıkı, rakip arada alan bulamaz)
                    // Birden çok işaret aynı uzak oyuncuyu gereksiz yere sahadan koparmasın.
                    double touch = (2 + 5 * D.Press) * TouchCue(holder);
                    double back = (1 + 3.5 * D.Press) * BackToGoal(holder);
                    double trap = (2 + 4 * D.Press) * TouchlineTrap(holder, t);
                    trigger += Math.Min(3 + 5 * D.Press, touch + back + trap);
                    // havadan pasta ilk presçi varış noktasına gider (hava topunu karşılar), yerden pasta topa
                    bool air = _b.State == BallState.Flight && !_b.IsShot && (_b.Lofted || _b.Chip || _b.Throw);
                    double px = air ? _b.FX1 : _b.X, py = air ? _b.FY1 : _b.Y;
                    // Yavaş yerden pasta adayları topun biraz ilerisinde ara. Asıl kesişimi PassTarget sınar.
                    double slowPass = SlowPassCue();
                    if (slowPass > 0)
                    {
                        double lead = slowPass * Math.Min(0.75, 0.7 / (_b.FT1 - _tm));
                        px += (_b.FX1 - px) * lead;
                        py += (_b.FY1 - py) * lead;
                        trigger += (1 + 3 * D.Press) * slowPass;
                    }
                    // Hareketli rakipte önündeki yolu savun. Yan koşuda stoperi hattan çağırma.
                    double drive = 0;
                    if (holder != null)
                    {
                        double speed = Math.Sqrt(holder.SVX * holder.SVX + holder.SVY * holder.SVY);
                        double lead = Clamp((speed - 1.5) * 0.32, 0, 1.15);
                        px = Clamp(holder.X + holder.SVX * lead, 0, L);
                        py = Clamp(holder.Y + holder.SVY * lead, 0, W);
                        drive = (ti == 0 ? -1 : 1) * holder.SVX;
                    }
                    double CbDelay(PS q) => q.Row == 4 && q.Col >= 1 && q.Col <= 3 && bx > 25
                        ? Clamp((4 - drive) / 2, 0, 1) * Clamp((Dist(q.X, q.Y, px, py) - 2) / 4, 0, 1) : 0;
                    var byDist = t.ByDist; byDist.Clear(); var bdKey = t.KeyBuf; bdKey.Clear();
                    // Yakın adaylar arasında pres becerisi ve yaklaşma yönü belirleyici. Tetik mesafesi gerçek metre olarak kalır.
                    foreach (var p in pitch)
                    {
                        if (p.Gk || _tm < p.BeatenUntil + 1.0) continue;
                        // Anahtar saniye cinsinden. Küçük üstünlükte mevcut presçi devam eder.
                        double eta = PressTime(p, px, py);
                        double continuity = p == t.Press1 ? (p.CoverMode ? 0.10 : 0.55) : 0;
                        if (holder != null && Dist(p, holder) < 3.5)
                        {
                            // Rakip hâlâ önümüzde ve yakındaysa öngörü noktası arkamıza düştü diye presi bırakma.
                            double along = (p.X - holder.X) * holder.SVX + (p.Y - holder.Y) * holder.SVY;
                            if (along >= 0) eta = Math.Min(eta, PressTime(p, holder.X, holder.Y));
                        }
                        double readiness = Clamp((p.Comp[(int)Comp.Press] - 12) / 10, -1, 1);
                        byDist.Add(p);
                        bdKey.Add(eta + CbDelay(p) - 0.26 * readiness - continuity - PressCommitment(p));
                    }
                    SortByKey(byDist, bdKey);   // geçilen oyuncu (ikili mücadeleyi kaybeden) 2 sn presçi olmaz: peşinden koşmaz, yerine / örtmeye döner — başkası basar
                    // Pres sırası ile topa gerçekten yetişebilmek ayrı koşullar.
                    bool protect = holder != null || (_b.State == BallState.Flight && !_b.IsShot && !air);
                    // Rakip topu kontrol ederken taktik sınırında kalan oyuncunun çıkma isteği.
                    // Boş topa ve kaleye yakın tehlikeye müdahale önceliği değişmez.
                    double PressRange(PS q, double range)
                    {
                        double extra = holder != null && !holder.Gk && bx > 25
                            ? Math.Min(range * 0.24 * D.Press, 2.5) * WorkDrive(q) : 0;
                        return (range + extra) * (1 - _c.MatchTirePress * Tire(q));
                    }
                    bool CanClose(PS candidate) => Dist(candidate.X, candidate.Y, px, py) <= PressRange(candidate, trigger)
                        && (!protect || !LeavesGap(candidate, px, py));
                    bool CanSupport(PS q, PS second) => !protect || (press1 != null
                        && !LeavesGap(q, px, py, press1, second) && !LeavesGap(press1, px, py, q, second)
                        && (second == null || !LeavesGap(second, px, py, press1, q)));
                    foreach (var candidate in byDist)
                        if (CanClose(candidate)) { press1 = candidate; break; }
                    if (press1 != null && press1 != t.Press1) press1.JockeyMix = -1;
                    bool cp2 = cpReady && D.CounterPress >= 0.6;
                    // İkinci ve üçüncü presçi erişemezse sıradaki uygun adayı ara.
                    if (press1 != null && (cp2 || (oppHalf ? D.Press >= 0.6 : D.Press >= 0.4 || bx < 30)))
                    {
                        foreach (var p in byDist)
                        {
                            if (p == press1 || ProtectStopper(p, press1, px, py)) continue;
                            double supportK = 0.82 + 0.30 * p.A.Fm(Attr.Teamwork) / 20.0;
                            double reach = PressRange(p, (15 + (cp2 ? _c.MatchCpPress2 * cpk : 0)) * supportK);
                            if (Dist(p.X, p.Y, px, py) > reach || !CanSupport(p, null)) continue;
                            press2 = p; break;
                        }
                    }
                    if (cp2 && cpk > 0 && _c.MatchCpPress3 > 0 && press2 != null)
                        foreach (var p in byDist)
                        {
                            if (p == press1 || p == press2 || ProtectStopper(p, press1, px, py) || Dist(p.X, p.Y, px, py) > PressRange(p, _c.MatchCpPress3)) continue;
                            if (!CanSupport(p, press2)) continue;
                            press3 = p; break;
                        }
                    if (press1 == null) { press2 = null; press3 = null; }
                    if (holder != null && (holder.GkHands || _gkKick == holder)) { press1 = null; press2 = null; press3 = null; }   // kaleci topu elinde tutuyor: basılmaz (boşuna koşu yok), takım şekline döner
                    t.Regrouping = oppHalf && _tm - _turnoverAt < 2.0 && D.CounterPress < 0.5;   // "regroup": top kaybından sonraki 2 sn rakip yarı sahasında ilk presçi yalnız yavaşlatır (jokey, müdahale yok — "slow down the ball-carrier"), ikinci presçi gelmez, şekil kurulur
                    if (t.Regrouping || broken) { press2 = null; press3 = null; }
                    t.Press1 = press1;
                }
                // Pas okuma (savunmada, yerden pas havadayken): pas çizgisinin kalan parçasına 7 m içinde olan en yakın iki savunmacı çizgiye koşar (kesmeye gider) — kesme görünür olur
                var antic = t.Antic; antic.Clear();
                if (!inPoss && !dead && _b.State == BallState.Flight && !_b.Lofted && !_b.Chip && !_b.Throw && !_b.IsShot)
                {
                    double ex1 = Gx(ti, _b.FX1), ey1 = Gy(ti, _b.FY1), sx0 = bx, sy0 = by, svx = ex1 - sx0, svy = ey1 - sy0, sl2 = svx * svx + svy * svy;
                    if (sl2 > 144)   /* 12 m'den uzun paslarda */
                    {   // pas çizgisine 7 m içinde, yetişebilecek (4 m/s, topun oraya varış süresi) en yakın iki savunmacı — uzaklığa göre kararlı sıralama
                        var cand = t.AnticCand; cand.Clear(); var ck = t.KeyBuf; ck.Clear();
                        foreach (var q in pitch)
                        {
                            if (q.Gk || q == press1 || _tm < q.BeatenUntil || _b.Rolled.Contains(q)) continue;
                            double qx = Gx(ti, q.X), qy = Gy(ti, q.Y); double tt = Clamp(((qx - sx0) * svx + (qy - sy0) * svy) / sl2, 0.05, 0.95); double cx = sx0 + svx * tt, cy = sy0 + svy * tt, d = Dist(qx, qy, cx, cy);
                            double available = Math.Max(0, _b.FT1 - _tm) * tt * (1 + ReadK) - PassReadDelay(q);
                            if (d < 7 && (_b.Receiver == null || Dist(q, _b.Receiver) > 3.5)
                                && CanMeetPass(q, Gx(ti, cx), Gy(ti, cy), available))
                            { cand.Add((q, cx, cy)); ck.Add(d); }
                        }
                        SortByKey(cand, ck);
                        for (int k = 0; k < cand.Count && k < 2; k++) antic[cand[k].q] = (cand[k].cx, cand[k].cy);
                    }
                }
                // Aşırtma havadayken: varış noktasına yetişebilecek (7 m/s, kalan uçuş + 0,8 sn) en yakın iki savunmacı oraya sprint atar — alıcıyla yarış; yetişen varışta dibinde olur (kontrol zor, müdahale). Uzun hava topunda değil: orada hava düellosu var, iki adamı her uzun topta koşturmak şekli bozuyordu (maçta 300 uzun top)
                // Aceleye gelen (kötü) pas da öyle: rakibe doğru giden topa en yakın savunmacı (yalnız biri, 8 m içinde) atılır — kötü pas ekranda da rakibin ayağına gider
                if (!inPoss && !dead && _b.State == BallState.Flight && (_b.Chip && _b.Receiver != null || _b.Rushed) && !_b.IsCross && !_b.IsShot)
                {
                    double ex1 = Gx(ti, _b.FX1), ey1 = Gy(ti, _b.FY1), tRem = Math.Max(0, _b.FT1 - _tm);
                    var cand = t.AnticCand; cand.Clear(); var ck = t.KeyBuf; ck.Clear();
                    foreach (var q in pitch)
                    {
                        if (q.Gk || q == press1 || _tm < q.BeatenUntil || antic.ContainsKey(q)) continue;
                        double d = Dist(Gx(ti, q.X), Gy(ti, q.Y), ex1, ey1);
                        if (d < 7.0 * (tRem + 0.8) && d < (_b.Chip ? 24 : 8)) { cand.Add((q, ex1, ey1)); ck.Add(d); }
                    }
                    SortByKey(cand, ck);
                    for (int k = 0; k < cand.Count && k < (_b.Chip ? 2 : 1); k++) antic[cand[k].q] = (ex1, ey1);
                }
                if (inPoss && holder != null && !dead)
                    foreach (var p in pitch)
                        if (p != holder && HasPassRun(p)) ReviewRun(holder, p, opp);
                // Bağlantı koptuğunda eski üçlüye koşmaya devam etme. Alıcı seçildiyse topu izler.
                // Top havadayken holder boş olsa da doğru alıcıya giden koşu sürer.
                bool delivering = t.ThirdRunner != null && _b.State == BallState.Flight && !_b.IsShot
                    && _b.Passer == t.ThirdLink && _b.Receiver == t.ThirdRunner;
                if (delivering) t.ThirdRunner.ReqUntil = Math.Max(t.ThirdRunner.ReqUntil, _b.FT1 + Dt);
                if (t.ThirdRunner != null && (dead || !inPoss || !delivering && holder != t.ThirdLink
                    || !t.ThirdRunner.OnPitch || _tm >= t.ThirdRunner.ReqUntil))
                {
                    t.ThirdRunner.ReqUntil = -1e9;
                    t.ThirdRunner = t.ThirdLink = null;
                }
                // Destek üçgeni: geride emniyet, ileride bağlantı, yanda çıkış. Diğerleri dizilişi tutar.
                if (inPoss && !dead && holder != null && holder.PendingThird != null)
                {
                    var first = holder.PendingThird;
                    if (_tm - holder.ReceivedAt > 2.5 || !first.OnPitch) holder.PendingThird = null;
                    else if (holder.NextDecision - _tm < 1.5)
                    {
                        holder.PendingThird = null;
                        ThirdMan(first, holder);
                    }
                }
                var support = inPoss && holder != null ? SupportRoles(t, holder, pitch) : NoSupport;
                var arriving = inPoss && !dead && holder != null && !holder.Gk && bx > 45
                    ? LateMidfielder(holder, opp, support, oppLine) : null;
                var supportTargets = t.SupportTargets; supportTargets.Clear();
                var runners = t.Runners;
                bool counterNow = inPoss && CounterActive(ti);   // geçiş sürüyor (kontra): koşucular sprintle
                // İlk pas sırasında blok yeniden yerleşsin. Önceden verilmiş pas ve destek koşuları korunur.
                bool settleShape = inPoss && HoldShape(ti) && _tm - _turnoverAt < 3 && bx < 70;
                if (inPoss && !settleShape && holder != null && bx > (counterNow ? 15 : 28) && bx < 82 && !holder.Gk && (counterNow || Nearest(1 - ti, holder.X, holder.Y, 3.0) == null))   // geçişte koşucular daha geriden ve topu tutan baskıdayken de çıkar (kontra: ileri oyuncular hemen hatta)
                {   // kanat hücumcusu (kanat orta sahası, tek kanat adamı bek) da hattın arkasına koşar
                    var rc = t.RunCand; rc.Clear(); var rk = t.KeyBuf; rk.Clear();
                    // Koşu önceliği çizgiye uzaklığa, açık kanala ve oyuncunun harekete hazır olmasına bağlı.
                    double runLine = Math.Max(L / 2, Math.Max(oppLine, bx));
                    foreach (var p in pitch)
                    {
                        if (p == holder || p.Gk || HasPassRun(p) || support.ContainsKey(p)) continue;
                        if (p.Row > 1 && !p.WideAtt && !(p.Role == PlayerRole.BoxToBox && bx >= 48)) continue;
                        if (p.Row >= 3 && p.Intent < 0) continue;
                        double gap = runLine - Gx(ti, p.X);
                        if (gap < -_c.MatchOffsideMaxMargin) continue;
                        double speed = ti == 0 ? p.VX : -p.VX;
                        double movement = (p.A.Fm(Attr.OffTheBall) + p.A.Fm(Attr.Anticipation) - 24) / 16.0;
                        double space = 6;
                        foreach (var defender in opp.Pitch)
                            if (!defender.Gk && Gx(ti, defender.X) > Gx(ti, p.X) - 2)
                                space = Math.Min(space, Dist(defender.X, defender.Y, Gx(ti, runLine), p.Y));
                        double priority = Math.Abs(gap) + Math.Abs(p.Y - _b.Y) * 0.12 + 8 * Tire(p)
                            - 2.4 * movement - 0.45 * space - 0.3 * speed - (runners.Contains(p) ? 2.0 : 0);
                        if (p.Job != 0)
                        {
                            double run = p.Role == PlayerRole.FalseNine || p.Role == PlayerRole.AdvancedPlaymaker ? -4 :
                                p.Role == PlayerRole.AdvancedForward || p.Role == PlayerRole.ShadowStriker ? 2.8 : 0;
                            priority -= RoleWeight(p) * (run + p.Intent * 1.4);
                        }
                        rc.Add(p); rk.Add(priority);
                    }
                    runners.Clear();
                    SortByKey(rc, rk);
                    int nRun = counterNow ? (D.Counter >= 0.6 ? 2 : D.Counter <= 0.3 ? 0 : 1) : (D.Forward >= 0.5 ? 2 : 1);   // geçişte koşucu sayısı geçiş düğmesinden: Counter-attack (C ≥ 0,6) iki koşucu hatta, Hold shape (C ≤ 0,3) hiç (şekil korunur); yerleşik hücumda ileri düğmesinden
                    if (BreakOn(ti)) nRun = Math.Max(nRun, (int)_c.MatchBreakRunners);   // KONTRA: en az MatchBreakRunners koşucu hatta (şekli koruyan takım da — kontra başladıysa çıkılır)
                    if (D.Reception >= 0.75) nRun = Math.Min(3, nRun + 1);   // pas alımı: Pass into space bir koşucu daha (en çok 3) — "make runs into space"; Pass to feet koşucuya dokunmaz (ara pas payı düşer, koşucu da eksilince pozisyon üretimi çöküyordu)
                    for (int k = 0; k < rc.Count && runners.Count < nRun; k++)
                    {
                        bool freeLane = true;
                        foreach (var other in runners)
                            if (Math.Abs(other.Y - rc[k].Y) < 7) { freeLane = false; break; }
                        if (freeLane) runners.Add(rc[k]);
                    }
                }
                else runners.Clear();
                // Bir oyuncu savunmacıyı dışarı çekmeyi denerken diğeri merkeze girer.
                var rotation = inPoss && !dead && bx > 68 && holder != null && !holder.Gk
                    ? BoxRotation(holder, opp, support, by, oppLine) : (pull: (PS)null, arrive: (PS)null);
                bool wideAttack = inPoss && !dead && holder != null && !holder.Gk && bx > 72 && Math.Abs(by - 34) > 14;
                var edge = wideAttack && D.Forward >= 0.5 && rotation.arrive == null
                    ? CutbackSupport(holder, opp, support, bx, by, oppLine) : (player: (PS)null, x: 0.0, y: 0.0);
                var late = edge.player != null && bx >= 83 && holder.NextDecision <= _tm + 1.5
                    ? LateBoxRun(holder, opp, support, edge.player, Math.Max(bx, oppLine) - 0.8)
                    : (player: (PS)null, x: 0.0, y: 0.0);
                double bxAttAhead = Math.Max(bx, Gx(ti, _b.X + bvx * 1.2));   // hücumda blok topun 1,2 sn sonraki yerine göre çıkar (öngörü: ileri pas havadayken herkes yürümeye başlar, top varınca blok 10 m geride kalmaz)
                double wantedShift = kickOff || celeb ? 0 : inPoss ? Clamp((bxAttAhead - 36) * (0.62 + 0.25 * D.Forward), -7, 46)   /* hücumda blok topu izler (0,62–0,87): top 75 m'deyken stoper ≈ 50, orta saha ≈ 65 m — daha sıkı izleme (0,75–0,95) atağı sürdürülebilir kılıp şut sayısını 27'den 38'e çıkarıyordu */   // hücumda blok en çok 7 m geri: top kendi ceza sahasında kazanılınca defans hattı 10 m'de kurulur (kale çizgisine / köşeye çökülmez), bekler önde açılır
                    : Clamp(Clamp(bxAhead - (22 - 8 * D.Press) + (D.Line - 0.5) * _c.MatchLineShift + _c.MatchReceptionSqueeze * (0.5 - opp.D.Reception) * 2 + _c.MatchLongShotSit * (opp.D.LongShot - 0.5) * 2 - (D.CounterPress < 0.5 && _tm - t.LostAt < 4.0 ? _c.MatchRegroupDrop * (0.5 - D.CounterPress) * 2 : 0), 9, 50 + (D.Line - 0.5) * _c.MatchLineCap + t.BlockVar) - 17, -24, 36);   // rakibin uzaktan şut talimatı: Encourage'a karşı blok 1 m yukarı (şutçuyu kapatır), Discourage'a karşı 1 m derin ("allows other team to sit deeper")   // rakibin pas alımına göre blok ±3 m (ayağa oynayana karşı sıkışır)   // savunma hattı talimatı: blok (Line − 0,5) × MatchLineShift m (19: ±7,6), üst sınırı (Line − 0,5) × MatchLineCap m (10: ±4) kayar   // savunma bloğu topla yükselir: savunma hattı topun 14–22 m gerisinde (Press yüksekse yakın), kale çizgisine 9 m'den çok yaklaşmaz — top 20 m'deyken altıpasa çökülmez, alan savunulur (önde kalan boş adam alınır); en ileri orta çizgi
                double wantedSide = kickOff ? 0 : (by - 34) * (inPoss ? 0.15 : 0.45) + (inPoss && bx > 35 ? _c.MatchFocusLean * D.FocusSide : 0);   // hücum odağı bir kanattaysa (Left / Right wing) takım top orta / son üçlükteyken o yana MatchFocusLean m kayar   // savunmada blok topa doğru kayar (topun yanal sapmasının %45'i): kanattaki topa karşı yakın taraf kalabalık, uzak taraf daralır
                t.ShapeShift += Clamp((wantedShift - t.ShapeShift) * 0.5, -4, 4);   // blok merkezi adımda en fazla 4 m (8 m/sn) kayar: hızlı ileri toplarda savunma geri koşar, ışınlanmaz
                t.BallXS = kickOff || dead ? bx : t.BallXS + Clamp(((inPoss ? bxAttAhead : bx) - t.BallXS) * 0.5, -3.5, 3.5);   // hücumda öngörülü (topun 1,2 sn sonraki yeri): bek pas havadayken koşmaya başlar
                t.ShapeSide += Clamp((wantedSide - t.ShapeSide) * 0.35, -1, 1);
                var assignment = AssignMarkers(t, inPoss, dead, bx, holder, press1, press2, press3, cpReady);
                press2 = assignment.second;
                bool cpMark = assignment.counterMark;
                var marked = t.Marked;
                var markOf = t.Marks;
                // orta havadayken: adres dışındaki en yakın hücumcu da topun ineceği yere koşar (12 m içinde, yetişebilecekse) — ceza sahasındaki ikinci adam topa atlar, orta savunmacıya düellosuz kalmaz
                var screen2 = cpMark ? ScreenOutlet(press2, holder, null) : default;
                var screen3 = cpMark ? ScreenOutlet(press3, holder, screen2.outlet) : default;
                PS crossMate = null;
                if (inPoss && _b.State == BallState.Flight && _b.IsCross && _b.Receiver != null)
                {
                    double ex1 = _b.FX1, ey1 = _b.FY1, tRem = Math.Max(0, _b.FT1 - _tm), bd = 12;
                    foreach (var q in pitch) { if (q.Gk || q == _b.Receiver || q == _b.Passer) continue; double d = Dist(q.X, q.Y, ex1, ey1); if (d < bd && d < 7.0 * (tRem + 0.6)) { bd = d; crossMate = q; } }
                }
                // Baskıya çıkanları dışarıda bırak. Geri dörtlünün mevcut derinliğini aynı kareden oku.
                double backSum = 0;
                int backCount = 0;
                if (!inPoss && !dead)
                    foreach (var mate in pitch)
                    {
                        if (mate.Gk) continue;
                        if (mate.Row != 4 || mate == press1 || mate == press2 || mate == press3) continue;
                        backSum += Gx(ti, mate.X); backCount++;
                    }
                double organisation = !inPoss && !dead ? Organisation(t) : 0;
                // Topla yüzü kaleye dönük, baskı görmeyen pasör ile hatta hızlanan oyuncu birlikte tehlike yaratır.
                // Bütün savunmacılar aynı kareyi okur. Pas verildikten sonra tahmin yerine mevcut görevleri izlerler.
                double backDepth = backCount > 0 ? backSum / backCount : 0, depthThreat = 0;
                if (backCount >= 2 && holder != null && !holder.Gk && holder.Team != ti && backDepth > 19
                    && bx > backDepth + 5 && bx < backDepth + 37)
                {
                    double forward = ti == 0 ? -1 : 1;
                    double ready = Clamp(forward * holder.FaceX, 0, 1) * (1 - ClosingPressure(holder))
                        * Clamp(1 + forward * holder.VX / 3, 0, 1);
                    if (ready > 0)
                        foreach (var runner in opp.Pitch)
                        {
                            if (runner == holder || runner.Gk) continue;
                            double gap = Gx(ti, runner.X) - backDepth;
                            if (gap < -1 || gap > 10 || Math.Abs(runner.Y - holder.Y) > 32) continue;
                            double approaching = Clamp((forward * runner.VX - 1.5) / 3.5, 0, 1);
                            depthThreat = Math.Max(depthThreat, ready * approaching * Clamp((10 - gap) / 6, 0, 1));
                        }
                }
                // Extra cover behind the ball allows a lone wing-back to go earlier.
                // Use the current positions, including custom shapes and live reshuffles.
                bool pivotCover = false;
                foreach (var q in pitch)
                    if (q.Row == 3 && q.Col >= 1 && q.Col <= 3 && !q.Pressing && Gx(ti, q.X) < bx - 3)
                    { pivotCover = true; break; }
                bool settled = inPoss && !dead && !_b.IsShot && !counterNow && !settleShape &&
                    (_b.State == BallState.Held || _b.State == BallState.Flight) && t.BallXS > 52;
                var drop = inPoss && !dead && !counterNow && !_b.IsShot && t.BallXS >= 30
                    ? DroppingPivot(t, holder, _b.Receiver) : null;
                double security = settled ? SecurityLine(t, opp, t.BallXS) : 0;
                double stepUp = backCount >= 3 ? LineStep(t, holder, backDepth, depthThreat) : 0;
                foreach (var p in pitch)
                {
                    double tx, ty; p.Pressing = false;
                    if (p.Gk)
                    {
                        // yanal yer: topa doğru kayar ama KALEYİ BOŞALTMAZ — kale ortasından en çok MatchKeeperSideMax m (direklerin içinde): top kanattayken yakın direkte durur.
                        // (Sınırsızken top taç çizgisindeyken kaleci direğin 7–8 m dışında bekliyor, ortaya gelen pasta / ortada kale boş kalıyordu.)
                        double sideMax = _c.MatchKeeperSideMax;
                        if (dead && _restart == Restart.Corner && ti != _restartTeam)
                        {   // korner: topun geldiği (yakın) direkte bek bekliyorsa kaleci direğe yaslanmaz — kale ortasından en çok MatchCornerKeeperSide m açılır (direkteki adamla üst üste durmaz)
                            bool nearPost = false; foreach (var q in pitch) if (q.SpPost && (Gy(ti, q.SpY) > 34) == (by > 34)) nearPost = true;
                            if (nearPost) sideMax = Math.Min(sideMax, _c.MatchCornerKeeperSide);
                        }
                        // Eksantriklik risk tercihidir. Daha ileride beklemek arkadaki alanı büyütür.
                        double flairRisk = (p.A.Fm(Attr.Eccentricity) - 10) / 10.0;
                        double rushRead = (p.A.Fm(Attr.RushingOut) - 11) / 10.0;
                        double react = 0.34 - 0.17 * rushRead + KeeperTimingDelay(p, true);
                        // Çıkışta ilk adım, ters yöne frenleme ve yorgunluk da süreye dahil.
                        double upfield = Math.Max(0, _c.MatchKeeperUpfield * (1 + 0.20 * flairRisk) + KeeperRange(p));
                        tx = 1.5 + upfield * Clamp((bx - _c.MatchKeeperUpfieldFrom) / Math.Max(1.0, _c.MatchKeeperUpfieldSpan), 0, 1);
                        ty = 34 + Clamp((by - 34) * 0.40, -sideMax, sideMax);
                        if (!dead && bx > 55 && p != holder) OnSkillSample?.Invoke(p.P.Id, "Eccentricity", Gx(ti, p.X));
                        if (!dead && _tm < p.DownUntil)
                        {
                            p.Sprint = p.Chase = p.GkRush = p.GkSweep = p.GkClaim = false;
                            p.TX = p.X; p.TY = p.Y;
                            continue;
                        }
                        if (p == holder) { Target(p, ti, Gx(ti, p.TX), Gy(ti, p.TY), 0); p.Sprint = false; continue; }
                        // kale vuruşu: vurucu kaleci topun konduğu yere (0,8 m gerisine) gider — öbür kaleci kuralları kale vuruşunda onu kale çizgisinde tutuyor, vuruş her seferinde 5 sn'lik üst sınırı bekliyordu
                        if (dead && _restart == Restart.GoalKick && ti == _restartTeam && p == _taker)
                        {
                            double kx = Gx(ti, _restartX) - 0.8, ky = Gy(ti, _restartY);
                            Target(p, ti, kx, ky, 0); p.Sprint = Dist(Gx(ti, p.X), Gy(ti, p.Y), kx, ky) > 8; continue;
                        }
                        bool closeDown = false;
                        if (holder != null && holder.Team != ti && !inPoss && bx < 20 && Math.Abs(by - 34) < 16 && KeeperReady(p))
                        {
                            double depth = KeeperDepth(p, holder, bx, by);
                            double lateral = (by - 34) * depth / Math.Max(0.2, bx);
                            // Kale çizgisi dibinde şut hattı yakın direkten geçer.
                            double post = Clamp((2 - bx) / 2, 0, 1);
                            ty = 34 + Clamp(lateral + post * (by - 34 - lateral), -sideMax, sideMax);
                            tx = depth;
                            closeDown = bx < 14 && depth > Gx(ti, p.X) + 1.4;
                        }
                        // PASI GEÇ OKUMA (karar: arada kaleci yanda kalır): rakibin kale önüne (kendi kale çizgime 20 m, orta çizgiden 14 m içine) attığı pas / orta çıktığı anda kaleci yanal yerini MatchKeeperReadDelay sn
                        // (aralık, pas başına kurayla; kurtarış bileşiği 18 olan kaleci ×0,76, 10 olan ×1,0) korur, sonra topu izler — hızlı ara pas ve kesme pasında kaleye dönemeden şut gelir (Shoot: kaleci yanda kalmış)
                        if (_b.State == BallState.Flight && !_b.IsShot && _b.LastTeam != ti)
                        {
                            if (_b.FT0 != p.GkReadFT0)
                            {
                                p.GkReadFT0 = _b.FT0; p.GkReadUntil = -1e9;
                                if (Gx(ti, _b.FX1) < 20 && Math.Abs(Gy(ti, _b.FY1) - 34) < 14) { p.GkReadUntil = _tm + Range(_c.MatchKeeperReadDelay, 0) * (1.3 - 0.6 * Eff(p, p.Comp[(int)Comp.GkStop]) / 20.0); p.GkHoldY = Gy(ti, p.TY); }
                            }
                            if (_tm < p.GkReadUntil) ty = p.GkHoldY;
                        }
                        double lx = _b.State == BallState.Flight ? Gx(ti, _b.FX1) : bx, ly = _b.State == BallState.Flight ? Gy(ti, _b.FY1) : by;   // uçuşta varış noktası
                        // kaleci çıkışı (20 m içinde, şut değil): topa RAKİPTEN ÖNCE varacaksa çıkar — kalecinin varış süresi (uzaklık / 6,5 m/s + 0,3 sn karar payı) topun inişinden (kalan uçuş) ya da
                        // en yakın rakibin / alıcının varışından (uzaklık / 7 m/s) kısaysa; top dibindeyse (3 m) her zaman. Eskiden varış 12 m içindeyse her pasa çıkıyordu: ceza sahasındaki rakibe giden
                        // kesme pasına 8 m çıkıp şutu boş kaleye yiyor, "kaleci yokken top çizgiden geri dönüyor"du; çıkışı büsbütün kısmak da (alıcıdan 2 m yakın şartı) aşırtma ve ortalarda süpürücüyü kaldırıp golü artırıyordu
                        double gdl = Dist(p.X, p.Y, Gx(ti, lx), Gy(ti, ly));
                        var oppL = Nearest(1 - ti, Gx(ti, lx), Gy(ti, ly), 99);
                        double oppTime = oppL == null ? 99 : ReachTime(oppL, Gx(ti, lx), Gy(ti, ly), 1.3);
                        if (_b.State == BallState.Flight && _b.Receiver != null && _b.Receiver.Team != ti)
                            oppTime = Math.Min(oppTime, ReachTime(_b.Receiver, Gx(ti, lx), Gy(ti, ly), 1.3));
                        double tBall = _b.State == BallState.Flight ? Math.Max(0, _b.FT1 - _tm) : 0;
                        // ARKADAŞI ÖNCE VARACAKSA ÇIKMAZ (karar: kaleci yanında savunmacısı varken topa boşuna çıkmaz): topun ineceği / durduğu yere en yakın saha oyuncusu arkadaşı (uzaklık / 7 m/sn) kaleciden
                        // (uzaklık / 6,5 m/sn + 0,3 sn) önce varacaksa kaleci yerinde kalır — top o arkadaşınındır. Top dibine (3 m) düşüyorsa ya da pas kendisine geliyorsa alır.
                        var mateL = NearestOutfield(ti, Gx(ti, lx), Gy(ti, ly), 99);
                        double arrival = ReachTime(p, Gx(ti, lx), Gy(ti, ly), 1.6) + react;
                        bool mateFirst = mateL != null && !(_b.State == BallState.Flight && _b.Receiver == p) &&
                            ReachTime(mateL, Gx(ti, lx), Gy(ti, ly), 1.3) < arrival;
                        double nearRange = 20 + _c.MatchLineSweep * (D.Line - 0.5) * 2 + 2 * rushRead + KeeperRange(p);
                        bool incomingCross = _b.State == BallState.Flight && _b.IsCross && _b.Lofted && _b.LastTeam != ti;
                        bool ready = KeeperReady(p);
                        bool rush = ready && !incomingCross && !dead && _b.State != BallState.Held && lx < nearRange && !(_b.State == BallState.Flight && _b.IsShot)
                            && (gdl < 3.0 || !mateFirst && arrival < Math.Max(tBall, oppTime));
                        // Kaleci, yüksek ortayı savunmacıya bırakma ya da üstlenme kararını bir kez verir.
                        if (!ready || !incomingCross || p.GkClaimEv != _b.FT0) p.GkClaim = false;
                        if (ready && !dead && incomingCross && _c.MatchKeeperClaimDepth > 0)
                        {
                            if (!p.GkClaim && p.GkClaimEv != _b.FT0)
                            {
                                p.GkClaimEv = _b.FT0;
                                double command = (p.A.Fm(Attr.CommandOfArea) - 11) / 10.0;
                                double reach = _c.MatchKeeperClaimDepth * (1 + 0.14 * command);
                                if (lx < reach && Math.Abs(ly - 34) < _c.MatchKeeperClaimWide && arrival - 0.10 * command < tBall)
                                {
                                    double chance = Clamp(Range(_c.MatchKeeperClaimWill, 0) * (1 + 0.32 * command), 0, 1);
                                    OnSkillSample?.Invoke(p.P.Id, "CommandOfArea", chance);
                                    if (Rnd() < chance) { p.GkClaim = true; _r.KeeperClaims[ti]++; }
                                }
                            }
                            if (p.GkClaim) rush = true;
                        }
                        if (rush && !p.GkRush) { _r.KeeperRushes[ti]++; if (_b.State == BallState.Flight && _b.IsCross) _r.KeeperRushCross[ti]++; }
                        p.GkRush = rush;
                        if (rush) { tx = lx; ty = ly; p.Sprint = true; } else p.Sprint = closeDown;
                        // SÜPÜRÜCÜ ÇIKIŞI — UZUN TOP (karar: kaleci savunmanın arkasına atılan topa çıkar; kesin hesapla değil TAHMİNLE karar verir, bazen yanılır). Yakın menzilin (yukarıdaki çıkış) ötesinde,
                        // kale çizgisine MatchKeeperSweepRange (+ hat payı) m ve orta eksene MatchKeeperSweepWide m içine inecek / orada yuvarlanan sahipsiz top ya da rakibin havadan / ara pası (şut ve orta değil):
                        // top başına TEK karar. Kendi varışını (uzaklık / 6,5 m/sn + 0,3 sn) en yakın rakibin ve en yakın arkadaşının varışıyla kıyaslar; arkadaşı ondan önce varacaksa (top arkadaşının) çıkmaz. Rakibin varışını
                        // ± MatchKeeperSweepError sn hatayla tahmin eder (kura; sezgisi — Anticipation + Decisions — iyi kalecide hata küçük): rakibi geç sanarsa boşa çıkar, erken sanarsa yerinde kalır.
                        // Yetişeceğini düşünüyorsa MatchKeeperSweepWill olasılıkla çıkar ve KARARINDAN DÖNMEZ: top birinin ayağına geçene / oyun durana kadar topa koşar. Ceza sahası dışında topa ilk varırsa
                        // ayağıyla uzaklaştırır (Gain → Clearance); rakip önce varırsa kale boştur.
                        bool sweep = false;
                        if (p.GkSweep && (!ready || dead || _b.State == BallState.Held || _b.State == BallState.Flight && (_b.IsShot || _b.LastTeam == ti))) p.GkSweep = false;
                        if (ready && !dead && !kickOff && _b.State != BallState.Held && _c.MatchKeeperSweepRange > 0 && !(_b.State == BallState.Flight && (_b.IsShot || _b.IsCross || _b.LastTeam == ti)))
                        {
                            double nearR = nearRange, farR = _c.MatchKeeperSweepRange + _c.MatchLineSweep * (D.Line - 0.5) * 2 + 2 * flairRisk;
                            double sx = lx, sy = ly;   // topun varacağı yer (kendi bakışım): uçuşta iniş noktası, sahipsiz topta yuvarlanıp varacağı yer
                            if (_b.State == BallState.Loose)
                            {
                                double bsp = Math.Sqrt(_b.VX * _b.VX + _b.VY * _b.VY), pd = Dist(p.X, p.Y, _b.X, _b.Y);
                                double run = bsp < 0.1 ? 0 : Math.Min(bsp * bsp / (2.0 * _b.RollDecel * BallK * BallK), bsp * Math.Min(_c.MatchLooseLeadMax, pd / 6.5));
                                sx = Gx(ti, Clamp(_b.X + (bsp < 0.1 ? 0 : _b.VX / bsp * run), 0.3, L - 0.3)); sy = Gy(ti, Clamp(_b.Y + (bsp < 0.1 ? 0 : _b.VY / bsp * run), 0.3, W - 0.3));
                            }
                            double evId = _b.State == BallState.Flight ? _b.FT0 : -1 - _looseSince;
                            if (!p.GkSweep && !rush && evId != p.GkSweepEv && sx >= nearR && sx < farR && Math.Abs(sy - 34) < _c.MatchKeeperSweepWide)
                            {
                                p.GkSweepEv = evId;
                                double gX = Gx(ti, sx), gY = Gy(ti, sy), tMe = ReachTime(p, gX, gY, 1.3) + react;
                                var o1 = Nearest(1 - ti, gX, gY, 99); double tOpp = o1 == null ? 99 : ReachTime(o1, gX, gY, 1.3);
                                if (_b.State == BallState.Flight && _b.Receiver != null && _b.Receiver.Team != ti) tOpp = Math.Min(tOpp, ReachTime(_b.Receiver, gX, gY, 1.3));
                                var m1 = NearestOutfield(ti, gX, gY, 99); double tMate = m1 == null ? 99 : ReachTime(m1, gX, gY, 1.3);
                                double judge = (p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.Decisions)) / 2.0;
                                double err = Range(_c.MatchKeeperSweepError, 0) * (1.4 - 0.8 * judge / 20.0)
                                    * (1 - 0.18 * rushRead) * (1 - p.Prep.Keeper) * (Rnd() < 0.5 ? -1 : 1);
                                double will = SweepChance(p, tMe, tMate, Math.Max(tBall, tOpp), err,
                                    Range(_c.MatchKeeperSweepWill, 0) * (1 + 0.18 * rushRead));
                                if (will > 0 && Rnd() < will) { p.GkSweep = true; _r.KeeperSweeps[ti]++; if (tMe >= Math.Max(tBall, tOpp)) _r.KeeperSweepWrong[ti]++; }
                            }
                            if (p.GkSweep) { if (sx > farR + 10) p.GkSweep = false; else { sweep = true; tx = sx; ty = sy; p.Sprint = true; } }
                        }
                        if (_b.State == BallState.Flight && _b.IsShot && _b.LastTeam != ti && lx < 8) { bool atMe = Dist(p.X, p.Y, Gx(ti, lx), Gy(ti, ly)) < 2.5; tx = atMe ? lx : Math.Max(0.8, Math.Min(lx, 3.0)); ty = atMe ? ly : Clamp(ly, GoalY0 - 1.0, GoalY1 + 1.0); p.Sprint = true; }   // şut kaleye geliyor: kaleci topun geleceği yere atlar (varış noktasına, kale genişliğinde); top zaten üstüne geliyorsa (açı kapatmış) yerinde karşılar
                        p.Chase = rush || sweep;
                        if (!rush && !sweep && !dead && Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > _c.MatchKeeperRecoverSprint) p.Sprint = true;   // yerinden uzakta kalan kaleci (boşa çıkış, geri dönüş) kalesine koşarak döner
                        if (kickOff) { tx = p.KX; ty = p.KY; }
                        Target(p, ti, tx, ty, 0); continue;
                    }
                    // takım şekli: blok topla birlikte kayar — hücumda top takımın ortasında kalır (forvetler 15–25 m önde, defans 25–35 m geride), savunmada daha derin ve dar
                    double shift = kickOff || celeb ? 0 : t.ShapeShift;
                    double lat = kickOff ? 0 : t.ShapeSide * (p.Row == 2 ? 1.25 : p.Row == 1 ? 0.9 : 1.0);   // yanal kayma satıra göre: orta saha topa daha çok kayar, ileri oyuncular daha az (blok eğilir; herkes aynı çizgide kaymaz)
                    // Hücum şeklinin eni genişlik düğmesiyle (WidthK): MatchWidthShape[0] + [1] × W (0,55 + 1,05 W: Very narrow ×0,77 … Very wide ×1,27; Wing Play ×1,39), hücum odağıyla × (1 + MatchFocusSpread × FocusWide).
                    // Savunmada blok dar (34–48 m, prese göre) ama RAKİBİN hücum genişliği bloğu çeker: ×(1 + 0,25 × (rakip W − 0,5)) — geniş hücum savunmayı açar (Very wide +5 %, Wing Play +8 %), dar hücum bloğu sıkıştırır (−7 %)
                    double wide = inPoss ? WidthK(D) : (0.50 + 0.20 * D.Press) * (1 + 0.25 * (_t[1 - ti].D.Width - 0.5));
                    double positioning = (p.A.Fm(Attr.Positioning) - 1) / 19.0;
                    double shapeError = inPoss || dead ? 1 : (1.45 - 0.85 * positioning - 0.12 * organisation - 0.10 * KeeperGuidance(p)) * (1 - p.Prep.Shape) * OrganisationError(p);
                    double phaseK = inPoss ? 1.0 : 0.5 * shapeError;
                    tx = p.HX + shift + p.PhaseDX * phaseK;
                    ty = Clamp(34 + (p.HY - 34) * wide + lat + p.PhaseDY * phaseK, 4, W - 4);
                    if (inPoss && !kickOff && !celeb && InFocus(t, p)) tx += _c.MatchFocusForward;   // hücum odağı: odak alanındaki oyuncu hücumda MatchFocusForward (3) m önde durur — "a bit more attacking responsibility"
                    if (kickOff) { tx = p.KX; ty = p.KY; }
                    p.Sprint = false;
                    if (!inPoss || dead) p.RunUntil = p.ReqUntil = p.ShakeUntil = -1e9;
                    bool holdPos = false, boxRun = false, passRun = false, supporting = false;
                    double runLimit = Math.Max(L / 2, Math.Max(oppLine, bx)) - 0.8;
                    bool rotating = p == rotation.pull || p == rotation.arrive;
                    bool boxTarget = rotating || p == edge.player || p == late.player;
                    bool depthRun = !rotating && inPoss && !dead && holder != null && !holder.Gk && runners.Contains(p);
                    if (depthRun)
                    {
                        // Pas hazırlığında fren mesafesini hesaba kat. Zamanlama hatası aynı hücum boyunca sabit.
                        double timing = (p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.OffTheBall)) / 40.0;
                        double risk = 1 + _c.MatchLineOffside * (opp.D.Line - 0.5) * 2;
                        double early = Clamp(p.RunErr * risk * (_c.MatchOffsideEarly / 7.0), 0, 3);
                        double lineX = Gx(ti, runLimit);
                        double wait = FeedDelay(holder, lineX, p.Y);
                        double release = Clamp(1.35 - wait - p.RunDelay, 0, 1);
                        double speed = Math.Max(0, ti == 0 ? p.VX : -p.VX);
                        double approach = Clamp(speed / 6.0, 0, 1);
                        // Hızlı gelen koşucu, pas gecikecekse çizgiye varmadan yavaşlar.
                        // Fren payı tek başına koşucuyu geriye döndürmez.
                        double brake = speed * speed / (3.2 * RunAcceleration(p, Tire(p)));
                        double roomToLine = Math.Max(0, runLimit - Gx(ti, p.X));
                        double buffer = Math.Min(roomToLine, Math.Min(2.2, brake) * timing * (1 - release));
                        runLimit += early + release * (3.0 - 2.1 * timing + approach * 1.2) - buffer;
                    }
                    if (!inPoss && !dead)
                    {
                        p.SupportHolder = -1;
                        // Destekli karşı preste kısa süre yer tut. Eski hücum hedefine koşma.
                        if (cpReady && p.Row <= 1 && p != press1 && p != press2 && p != press3 && !antic.ContainsKey(p) && !markOf.ContainsKey(p) && D.CounterPress >= 0.5 && _tm - t.LostAt < 1.0 + 3.0 * D.CounterPress && _b.State != BallState.Dead
                            && (_c.MatchCpHoldRange <= 0 || D.CounterPress < 0.6 || Dist(p.X, p.Y, _b.X, _b.Y) < _c.MatchCpHoldRange)) { holdPos = true; p.Sprint = false; }   // geçiş gecikmesi: karşı pres talimatıyla 1 / 2,5 / 4 sn (presçi, pas okuyan ve karşı pres markajcısı hariç); karşı presli takımda yalnız topa MatchCpHoldRange m içindekiler yerini korur, uzaktakiler hemen döner
                        double squeeze = _c.MatchReceptionSqueeze * (0.5 - opp.D.Reception) * 2 + _c.MatchLongShotSit * (opp.D.LongShot - 0.5) * 2;   // + rakibin uzaktan şut talimatı: Encourage'a karşı hat yukarı, Discourage'a karşı derin
                        if (D.CounterPress < 0.5 && _tm - t.LostAt < 4.0) squeeze -= _c.MatchRegroupDrop * (0.5 - D.CounterPress) * 2;   // Regroup: top kaybından sonraki 4 sn hat MatchRegroupDrop m daha derin kurulur (şekle çekilir; "protects against counter-attack")   // rakibin pas alımı: ayağa oynayan rakibe karşı hat 3 m yukarı (alan sıkıştırılır, hattın arkasına koşu yok), boşluğa oynayana karşı 3 m geri (koşulara karşı)
                        double line = Clamp(bxAhead - (18 - 8 * D.Press) + (D.Line - 0.5) * _c.MatchLineShift + squeeze, 11, 44 + 12 * D.Press + (D.Line - 0.5) * _c.MatchLineCap + Clamp((bxAhead - 62) * 0.25, 0, 8) + t.BlockVar);   // en ileri hat prese göre 44–56 m, rakip topu kendi kalesine doğru götürdükçe 8 m'ye kadar yükselir (kaleciye kadar basma), evre sapması ±7 (sabit 50 = orta çizgi: rakip kurulumda hat çizgide dikilip yana kayıyor, ısı haritasında duvar oluyordu)   // savunma hattı talimatı: (Line − 0,5) × MatchLineShift (19: ±7,6 m), en ileri hat (Line − 0,5) × MatchLineCap (10: ±4 m) kayar
                        // Savunma, topu geriye taşıyan rakibe karşı birlikte çıkabilir. Hedef değişir, adımı Move atar.
                        line += stepUp;
                        double gapK = 1 - _c.MatchLineCompact * (D.Line - 0.5) * 2;   // savunma hattı talimatı hatlar arası boşluğu da ayarlar: yüksek hat sıkıştırır (Much higher ×0,8), derin hat önünde alan bırakır (Much lower ×1,2) — "compacts / creates space in front of the defence"
                        if (p.Row >= 3) tx = Math.Min(tx, line + p.Slack * shapeError);
                        else if (p.Row == 2) tx = Math.Min(tx, line + (bx < 30 ? 6 + 4 * D.Press : 9 + 7 * D.Press) * gapK);   // orta saha hattın 9–16 m önünde: blok sıkı; top kendi üçlüğümüzdeyken hatta yapışır
                        else if (p.Row == 1) tx = Math.Min(tx, line + (8 + 12 * D.Press) * gapK);   // hücum ortası ve kanatlar savunmada orta sahanın hemen önüne iner (4-2-3-1 → 4-4-1-1): forvetle aynı noktaya yığılmaz; düşük preste daha derin
                        else tx = Math.Min(tx, line + 10 + 18 * D.Press);   // forvetler: düşük preste blokla birlikte geri (hat + 13 m: orta çizgi civarı, rakibin kurulumuna basmaz), yüksek preste önde kalır (hat + 24 m)
                        // Orta saha, geride kalan savunma hattını bekler. Özel görevler aşağıda öncelikli.
                        if (backCount >= 2 && bx > 28 && p.Row == 2 && p.Col >= 1 && p.Col <= 3)
                        {
                            double spacing = (10 + 6 * D.Press) * gapK;
                            double excess = tx - backSum / backCount - spacing;
                            double sync = 0.5 * (positioning + (p.A.Fm(Attr.Teamwork) - 1) / 19.0);
                            tx -= Clamp(excess, 0, 6) * (0.25 + 0.75 * sync);
                        }
                        bool farBack = holder != null && !holder.Gk && bx > 26 && Math.Abs(by - 34) > 14
                            && p.Row == 4 && (p.Col == 0 || p.Col == 4) && (p.HY - 34) * (by - 34) < 0;
                        double laneY = ty;
                        // Kale önünde gecikme yok. Diğer bölgelerde dönüş sprintinin başlangıcı kişisel.
                        double recoveryGap = bx <= 25 ? 4 : 4 - 2 * WorkDrive(p) + Tire(p);
                        if (Gx(ti, p.X) > tx + recoveryGap && (p.Row >= 2 || D.CounterPress < 0.5 && _tm - t.LostAt < 4.0)) p.Sprint = true;   // geçiş savunması: hedefinin önünde kalmış defans / orta saha koşarak geri döner; Regroup'ta top kaybından sonraki 4 sn ileri oyuncular da ("recover to defensive shape quicker")
                        else if (_c.MatchRecoverySprint > 0 && p.Row <= 1 && !holdPos && Gx(ti, p.X) > bx + 3 && Gx(ti, p.X) > tx + recoveryGap && CounterActive(1 - ti)) p.Sprint = true;   // toparlanma sprinti: rakip kontradayken topun gerisinde kalmış ileri oyuncu (geçiş gecikmesi bitince) koşarak döner — pres takımı yorulur
                        p.Pressing = p == press1 || p == press2 || p == press3;
                        p.DbgRole = (byte)(p == press1 ? 1 : p == press2 || p == press3 ? 2 : antic.ContainsKey(p) ? 3 : markOf.ContainsKey(p) ? 4 : p == _b.Receiver ? 5 : 0);
                        if (p != press1) { p.CoverMode = false; p.CoverMix = 0; }
                        if (p == press1)
                        {
                            // Top sürülüyorsa koşuyu öngör, pas verildiyse yetişilebilen noktayı kapat.
                            double lead = _b.Holder != null ? 0.6 : 0.0;
                            if (_b.State == BallState.Flight && !_b.IsShot)
                            {
                                var meet = PassTarget(p);
                                tx = Gx(ti, meet.x); ty = Gy(ti, meet.y);
                            }
                            else if (_b.Holder != null)
                            {
                                // Presçi her zaman topu tutanla KENDİ KALESİ arasında durur: hedefler kale doğrultusu (g, GoalDir) üzerinde kurulur — kanatta bile "kale tarafı" taç çizgisi değil, kaleye bakan taraftır
                                double hxg = Gx(ti, _b.Holder.X), hyg = Gy(ti, _b.Holder.Y);
                                GoalDir(hxg, hyg, out double ggx, out double ggy);
                                double nnx = -ggy, nny = ggx;   // g'ye dik: iç yan (saha ortasına, y=34'e bakan taraf); top ortadaysa presçinin bulunduğu yan
                                double rx = Gx(ti, p.X) - hxg, ry = Gy(ti, p.Y) - hyg;
                                if (Math.Abs(hyg - 34) > 8.0 ? nny * (34 - hyg) < 0 : rx * nnx + ry * nny < 0) { nnx = -nnx; nny = -nny; }   // ortada (±8 m) iki yan da olur: presçinin bulunduğu yan
                                double along = rx * ggx + ry * ggy, latP = rx * nnx + ry * nny, dh = Dist(p, _b.Holder);
                                bool goalSide = along > 0.3;
                                double hv = Math.Sqrt(_b.Holder.VX * _b.Holder.VX + _b.Holder.VY * _b.Holder.VY);
                                double hvx = Gx(ti, _b.Holder.X + _b.Holder.SVX) - hxg, hvy = Gy(ti, _b.Holder.Y + _b.Holder.SVY) - hyg;   // yumuşatılmış hız: sürücünün her adımdaki yön sapması presçinin hedefini sağa sola sektirmez
                                // Uzaktan (4 m+) gelen presçi topla koşana (2 m/s+) KESİŞME noktasına koşar: kendi hızıyla (azami ×0,9) oraya vardığı anda sürücü de orada olacak (0,6–2,5 sn öngörü, 4 yineleme) — sabit 0,6 sn öngörüyle
                                // yandan gelen stoper sürücünün o anki yerine koşuyor, sürücü geçmiş oluyor, stoper arkasından taç çizgisine savruluyordu (Como: Škriniar Kühn'ün arkasından çizgiye)
                                double lead2 = dh < 3.5 && goalSide ? (hv > 2.0 ? 0.3 : 0.0) : lead;   // yakında ve kale tarafında: öngörü kısa (topu tutan koşuyorsa 0,3 sn) — gölge gibi izler, üstünden geçmez (son 3,5 m'de hız hedefe uzaklıkla frenlenir)
                                if (dh >= 4.0 && hv > 2.0)
                                {
                                    double vp = Math.Max(3.0, p.MaxSpeed * 0.9), tI = dh / vp, pxg0 = Gx(ti, p.X), pyg0 = Gy(ti, p.Y);
                                    for (int it = 0; it < 4; it++) tI = Dist(pxg0, pyg0, hxg + hvx * tI, hyg + hvy * tI) / vp;
                                    lead2 = Clamp(tI, 0.6, 2.5);
                                }
                                double sideBias = PressSide(p, _b.Holder, hxg, hyg, dh);
                                double shade = 0.3 + sideBias * Math.Sign(nny);
                                tx = hxg + hvx * lead2 + ggx * 1.5 + nnx * shade;
                                ty = hyg + hvy * lead2 + ggy * 1.5 + nny * shade;   // jokey noktası: topu tutanın 1,5 m kale tarafı (kale ortası doğrultusunda), hafif iç yanda (0,3 m: iç omuz noktasıyla aynı hizaya yakın — geçişte yanal sıçrama yok)
                                // arkadan gelen presçi (eksende, |yan| < 1,5 m) topu tutanın üstünden geçmez, taç tarafından da dolanmaz: İÇ yanından (1,6 m, 0,3 m geride) kale tarafına geçer; dış yandaysa önce arkasından iç yana (1 m geride). Yanı zaten açık olan (≥ 1,5 m) öncü hedefe koşar
                                bool wideChase = Math.Abs(hyg - 34) > 12;   // kanatta: iç omuz kuralı her zaman (taç tarafına savrulma); ortada: yalnız eksende arkadan gelen (eski kural), dış yandan gelen doğrudan jokey noktasına
                                // Arkadan gelen ama yetişemeyen presçi (1 m+ geride, 2,2 m'den uzak, topu tutan 3 m/s+ koşuyor, kapanma hızı < 0,4 m/s): peşinden aynı hızla koşmaz — kale tarafına çapraz "örtme" koşusu yapar:
                                // hedef topu tutanın 0,8 sn sonraki yerinin 3,5 m kale tarafı (kale ortası doğrultusu), 1 m iç yan. Kanatta ortanın / kesme pasının açısını kapatır; sürücü içeri kırınca önünde durur.
                                double pvx = Gx(ti, p.X + p.SVX) - Gx(ti, p.X), pvy = Gy(ti, p.Y + p.SVY) - Gy(ti, p.Y);
                                double closing = hv > 0.1 ? (pvx * hvx + pvy * hvy) / Math.Max(0.1, Math.Sqrt(hvx * hvx + hvy * hvy)) - hv : 0;
                                // histerezis: örtmeye girmek için 1 m+ geride / 2,2 m+ uzak / kapanma < 0,4; çıkmak için hizaya gelmek (−0,3), 1,8 m'ye yaklaşmak, sürücünün yavaşlaması (2,5 m/s) ya da kapanmanın 1 m/s'yi aşması — eşikte bir örtmeye bir iç omuza atlayan hedef (yalpalama) olmaz
                                // "geride" ölçüsü sürücünün KOŞU yönüne göre (kale doğrultusuna göre değil: kanatta içeriden gelen kovalayan kale doğrultusunda "önde" sayılıp örtmeden düşüyor, hedef arkasına / taç tarafına atlıyordu)
                                double hvl = Math.Sqrt(hvx * hvx + hvy * hvy), hux = hvl > 0.5 ? hvx / hvl : -ggx, huy = hvl > 0.5 ? hvy / hvl : -ggy;   // koşu yönü (duruyorsa kaleye doğru)
                                double alongRun = rx * hux + ry * huy;   // presçi sürücünün koşu yönünde kaç m önde (+) / geride (−)
                                bool justBeaten = _c.MatchChaseBehind > 0 && p.FollowOf == _b.Holder && _tm < p.FollowUntil && hv > 2.0 && alongRun < -0.3 && dh < 6.0;   // geçildiği sürücüyü kovalayan (çalım / müdahale kaybı; FollowUntil): peşinden gelir — iç omuz, örtmeye ya da öne koşmaz
                                if (justBeaten) p.CoverMode = false;
                                else if (!p.CoverMode) p.CoverMode = hv > 3.0 && dh > 2.2 && (alongRun < -1.0 && closing < 0.4 || alongRun < 0.5 && closing < -0.5);   // yalnız açıkça yavaş kalan (kapanma < −0,5 m/s) örtmeye geçer; aynı hızda ya da yetişen kovalayan peşinden gelir, öne dolanmaz (eskiden 1 m geride ve kapanma < 0,4'te de örtmeye koşuyordu: sürücünün etrafından dolanıyordu)
                                else if (alongRun > -0.3 || dh < 1.8 || hv < 2.5 || closing > 1.0) p.CoverMode = false;
                                bool cover = p.CoverMode;
                                p.CoverMix += ((cover ? 1.0 : 0.0) - p.CoverMix) * 0.35;   // örtme hedefine 3 adımda geçilir, bir anda 6 m yana sıçranmaz (içeri–dışarı yalpalama bundandı)
                                double cLat = Math.Abs(rx * (-huy) + ry * hux) < 1.3 && alongRun < 0 ? 2.2 : 1.6;   // örtme noktasının iç yan payı: tam arkasından gelen 2,2 m (yolu gövde yarıçapının 1,3 m dışından geçer, gövde engeli dolandırmaz), yandan gelen 1,6 m
                                double cvx = hxg + hvx * 0.8 + ggx * 3.5 + nnx * cLat, cvy = hyg + hvy * 0.8 + ggy * 3.5 + nny * cLat;   // örtme noktası
                                bool chaseBehind = justBeaten;   // yeni geçilmiş kovalayan: peşinden gelir — iç omuz hedefi, öne dolanma yok (iç yandan açıyla gelse de); geride kalan ama geçilmemiş kovalayan örtme koşusuyla (2,2 m iç yandan) kale tarafına döner, omuz omuza olan daha hızlıysa 1,6 m iç yandan öne geçer
                                if (cover) { tx = cvx; ty = cvy; p.JockeyMix = 1; }
                                else if (dh < 6.0 && along < 1.5 && latP < 1.5 || chaseBehind)   // iç yandan açıyla gelen (iç yan 1,5 m+) doğrudan öndeki jokey noktasına koşar: yolu gövdeden geçmez; iç omuz (arkadaki nokta) yalnız eksendeki ve dış yandaki kovalayana — içeriden gelen kovalayan önce sürücünün arkasına koşup sonra yanına çıkıyordu
                                {
                                    // Arkadan / yandan gelen presçi hedefi topu tutanın İÇ omzu (1,6 m iç yan, 0,3 m geride; dış yandaysa 1 m geride): öndeki jokey noktasına giden yol topu tutanın gövdesinden geçiyordu,
                                    // gövde engeli presçiyi dış yana (taç tarafına) savuruyordu. Geçiş yumuşak: along −0,5'te tamamen iç omuz, +1,0'da tamamen jokey noktası — eşik titremesi yok (kovalayanın sağa sola ufak hareketleri bundandı).
                                    // Topla kaçanı (hızlı uzaklaşanı) da aynı noktadan kovalar: ileriye kestirme yok, önce iç omuz.
                                    double gswT = Clamp((along + 0.8) / 0.8, 0, 1), ga = latP < -0.5 ? -1.0 : -0.3;   // 0,8 m geride tamamen iç omuz, hizada tamamen jokey noktası (yetişince öne geçer: gövde engeli ve müdahale)
                                    // Geçilen / koşu yönünde geride kalan kovalayan (sürücü 2 m/s+, 0,3 m+ geride) PEŞİNDEN gelir: hedefi iç omuz, öndeki jokey noktasına geçmez — daha hızlı olsa da sürücünün iç yanından dolanıp önüne çıkmaz
                                    // (eskiden yetişen kovalayan jokey noktasını hedefleyip gövde engeliyle teğetten dolanıyordu: "rakibi geçip etrafından dolaşma"); hizaya gelince (−0,3 m) ya da sürücü yavaşlayınca jokey noktası geri gelir, müdahale omuzdan / arkadan
                                    if (chaseBehind) gswT = 0; else if (dh < 3.0 && closing > 0.3 && along < -0.3) gswT = Math.Max(gswT, 0.8);   // yetişmiş ve daha hızlı kovalayan (kapanma > 0,3 m/s) iç omuzda asılı kalmaz: öndeki jokey noktasını hedefler, iç yanından geçip kale tarafına çıkar (gövde engeli teğetten kaydırır) — geçilmiş kovalayan hariç (peşinden gelir)
                                    if (p.JockeyMix < 0 || along > 0.3 && !chaseBehind) p.JockeyMix = along > 0.3 && !chaseBehind ? 1 : gswT; else p.JockeyMix += (gswT - p.JockeyMix) * (chaseBehind ? 0.5 : 0.25);   // kale tarafındaki presçi doğrudan jokey noktasında (eskiden karışım 0'dan başlayıp 3 adım iç omuza — topu tutanın 1 m GERİSİNE — gönderiyor, öndeki presçi adamın üstünden geçip arkasında kalıyordu); yeni presçi başlangıç karışımını yerine göre alır
                                    double gsw = p.JockeyMix;   // yumuşatılmış karışım: arkadan gelen presçi bir öne bir arkaya düşerken hedef yanal sektirmez
                                    double bx2 = hxg + ggx * ga + nnx * 1.6, by2 = hyg + ggy * ga + nny * 1.6;   // iç omuz 1,6 m yanda: 1,2 m'de nokta gövde yarıçapının (1,3 m) içinde kalıyor, gövde engeli presçiyi dış yana (taç tarafına) savuruyordu
                                    tx = tx * gsw + bx2 * (1 - gsw); ty = ty * gsw + by2 * (1 - gsw);
                                }
                                else p.JockeyMix = 1;
                                if (p.JockeyMix < 0) p.JockeyMix = 1;
                                if (!cover && p.CoverMix > 0.01) { tx = tx * (1 - p.CoverMix) + cvx * p.CoverMix; ty = ty * (1 - p.CoverMix) + cvy * p.CoverMix; }   // örtmeden çıkışta da yumuşak
                                // hedef topu tutanın gövde yarıçapının (1,3 m) içine düşmez: iç omuz ile jokey noktası karışımı gövdeden geçiyordu, gövde engeli presçiyi teğetten dış yana savuruyordu (yalpalama) — 1,5 m'ye itilir
                                { double ddx = tx - hxg, ddy = ty - hyg, dd = Math.Sqrt(ddx * ddx + ddy * ddy); if (dd < 1.5) { if (dd < 0.05) { ddx = nnx; ddy = nny; dd = 1; } tx = hxg + ddx / dd * 1.5; ty = hyg + ddy / dd * 1.5; } }
                                if (Math.Abs(hyg - 34) > 12 && Math.Abs(ty - 34) > Math.Abs(hyg - 34) - 0.3) ty = 34 + Math.Sign(hyg - 34) * (Math.Abs(hyg - 34) - 0.3);   // kanatta hedef asla taç tarafına düşmez: en dışta topu tutanın hizası (0,3 m içeride)   // 1,6 m: müdahale menzilinde kalır, dairenin merkezinden geçmez; topla kaçana (2,5 m/s+) dolanma yok — düz, sabit kovalar (müdahale arkadan / yandan)
                                // Karşılayan presçi (sürücünün koşu yönünde önünde — ±60° koni — ve 7 m içinde, sürücü 1,5 m/s+ ona doğru geliyor) dönüp kaçmaz: öngörü noktası koşu yönünde arkasına düşse de yerini tutar,
                                // adımda en çok 0,3 m geri (yavaş gerileme) — yanal olarak top–kale doğrultusuna kayar; sürücü gelince müdahale / gövde engeli. Kısıt sürücünün koşu yönünde uygulanır (kale doğrultusunda değil: kanatta hedefi taç tarafına itiyordu).
                                if (hv > 1.5 && dh < 7.0 && dh > 2.5 && alongRun / dh > 0.5)   // 2,5 m içinde uygulanmaz: omzuna gelmiş sürücünün önünde donup kalan presçi (müdahale beklemesinde) geçiliyordu (Como: Oliveira durdu, Moreno yanından geçti)
                                {
                                    double pxg = Gx(ti, p.X), pyg = Gy(ti, p.Y), adv = (tx - pxg) * hux + (ty - pyg) * huy;   // hedefin presçiye göre sürücü yönünde kaçışı (m)
                                    if (adv > 0.3) { tx -= hux * (adv - 0.3); ty -= huy * (adv - 0.3); }
                                }
                            }
                            else { tx = bx; ty = by; }
                            p.Sprint = true;
                        }
                        else if (antic.TryGetValue(p, out var ap)) { tx = ap.x; ty = ap.y; p.Sprint = true; }   // pası okur: çizgiye adım atar
                        else if ((p == press2 && screen2.outlet != null) || (p == press3 && screen3.outlet != null))
                        {
                            var screen = p == press2 ? screen2 : screen3;
                            tx = screen.x; ty = screen.y;
                            p.Sprint = Dist(Gx(ti, p.X), Gy(ti, p.Y), tx, ty) > 3;
                        }
                        else if (p == press2)
                        {
                            double px0 = Gx(ti, p.X), depth = bx < 25 ? 4 : 7, side = bx < 25 ? 3 : 4;   // kendi üçlüğümüzde daha yakın örtme (4 m, 3 m yan)
                            tx = bx - depth; ty = by + (by > 34 ? -side : side);
                            if (bx < 25 && px0 < bx && px0 > bx - 6) tx = Math.Max(tx, px0 - 0.5);   // ceza sahasında zaten topun kale tarafındaysa kalesine doğru geri koşmaz: durur, kapatır
                            p.Sprint = Dist(p.X, p.Y, Gx(ti, bx), Gy(ti, by)) < 8;
                        }   // ikinci presçi örter: topun 7 m gerisi, 4 m yanı — topu tutanın üstüne gitmez; 8 m'den uzaksa koşar, sprint etmez (uzaktan füze gibi gelen yok)
                        else if (p == press3) { tx = bx - 5; ty = by + (by > 34 ? 5 : -5); p.Sprint = Dist(p.X, p.Y, Gx(ti, bx), Gy(ti, by)) < 10; }   // üçüncü presçi öbür yanı kapatır: topun 5 m gerisi, ikinci presçinin karşı tarafı
                        else if (markOf.TryGetValue(p, out var mark))
                        {
                            (tx, ty) = MarkTarget(p, mark, holder, bx, by, cpMark, positioning, farBack, laneY);
                        }
                        else if (FbEngageNow(p, ti, out var engT, out double engX, out double engY, out bool engFlight))
                        {
                            // Top tarafındaki bek, kanattaki topu tutana ÇIKAR: kale doğrultusunda 6 m önünde durur ve onunla geri geri gelir (hafif iç yanda: dışarı gösterir) — hatla birlikte 15–20 m geriye koşup kanat oyuncusunu serbest bırakmaz.
                            // Pas kanada UÇARKEN de çıkar (alıcıya, topun varış noktasına göre): top ayağa gelene kadar hatla 10–15 m geri kaçıp sonra 17 m yandan koşmaz — kanat oyuncusu topu aldığında bek zaten önündedir.
                            // Markajı varsa (yukarıdaki dal) adamında kalır; presçiyse zaten topa gider.
                            double hxg = engX, hyg = engY;
                            GoalDir(hxg, hyg, out double ggx, out double ggy);
                            double nnx = -ggy, nny = ggx; if (nny * (34 - hyg) < 0) { nnx = -nnx; nny = -nny; }   // iç yan
                            double hv = engFlight ? 0 : Math.Sqrt(engT.SVX * engT.SVX + engT.SVY * engT.SVY), stand = engFlight ? 6.0 : 7.5 + 0.4 * hv;   // koşan sürücüye biraz daha uzaktan (8–10 m): kanat oyuncusunu durdurur, üstüne çullanmaz; uçuşta varış noktasının 6 m kale tarafı
                            tx = hxg + ggx * stand + nnx * 1.0; ty = hyg + ggy * stand + nny * 1.0;
                            tx = Math.Max(tx, 6);   // kale çizgisine 6 m'den çok yaklaşmaz
                            p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 6;
                            p.DbgRole = 7;
                        }
                        else if (!p.Gk && p.Row <= 2 && holder != null && !holder.Gk && bx < 55 && Dist(p, holder) < 8.0 && Gx(ti, p.X) < bx + 3.0)
                        {
                            // Toparlanma koşusu: kendi yarı sahamızda topu tutanın 8 m içindeki (ve ondan ileride olmayan) orta saha / hücum oyuncusu şekil yerine (çoğu kez topun tersine, orta sahaya) koşmaz — topun 5 m kale tarafına, 2,5 m iç yanına koşar (ikinci presçinin örtme noktası).
                            // Eskiden presçiliği başkasına geçen oyuncu bir anda dönüp ters yöne koşuyordu (Como: Oliveira, Moreno kaleye giderken 10 m öteye yürüdü).
                            tx = bx - 5; ty = by + (by > 34 ? -2.5 : 2.5); p.Sprint = true; p.DbgRole = 9;
                        }
                        else if (p.Row == 4 && p.Col >= 1 && p.Col <= 3 && bx < 32 && holder != null && !holder.Gk && IsCoverCb(p, ti, pitch, press1, press2, press3, markOf, antic, bx, by))
                        {
                            // Boşta kalan (adam almayan, pres yapmayan) stoperlerden top–kale doğrusuna en yakını topla KALE ARASINA girer: kale doğrultusunda topun 5–9 m gerisi (kaleye uzaklığın %40'ı), kale çizgisine 5,5 m'den yakın değil.
                            // Eskiden stoper hattın yerine koşuyordu: sürücü ceza sahası köşesine inerken ball-side stoper 13 m geride ve 9 m yanda duruyor, sürücüyle kale arasında kimse kalmıyordu.
                            GoalDir(bx, by, out double cgx, out double cgy);
                            double cov = Clamp(0.40 * Dist(bx, by, 0, 34), 5, 9);
                            tx = Math.Max(bx + cgx * cov, 5.5);
                            ty = Clamp(CoverLane(p, holder, tx, by + cgy * cov), 2, W - 2);
                            p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 4; p.DbgRole = 8;
                        }
                        else if (farBack)
                        {
                            // Ters kanada uzun pas ihtimalinde bek, merkezi tamamen boşaltmadan açılır.
                            double side = p.HY < 34 ? -1 : 1, watch = 0;
                            foreach (var q in opp.Pitch)
                            {
                                if (q.Gk || q == holder || Gx(ti, q.X) > bx + 2 || marked.Contains(q)) continue;
                                double width = side * (Gy(ti, q.Y + q.VY * 0.5) - 34);
                                if (width > 16) watch = Math.Max(watch, width - side * (ty - 34) - 5);
                            }
                            ty += side * Math.Min(6, watch) * (0.35 + 0.65 * positioning);
                        }
                    }
                    else if (inPoss && !dead)
                    {
                        if (p == holder)
                        {
                            double dh = Dist(p.X, p.Y, p.TX, p.TY);
                            if (p.Carrying && dh < 3.0) p.NextDecision = Math.Min(p.NextDecision, _tm);   // taşıma hedefi kararla verildi; hedefe 3 m kala yeni karar — sıradaki koridor koşu bozulmadan seçilir (önü boşken ara noktada yavaşlama yok)
                            else if (!p.Carrying && !p.Throwing && dh < 0.6 && _tm < p.NextDecision - 0.2 && _restart == Restart.None)   // taç atıcısı çizginin dışında durur, kaymaz
                            {   // kontrol noktasına vardı ama karar henüz gelmedi: dikilmez, topla güvenli yöne 2,5 m daha kayar (hafif ileri eğilimli)
                                var dr = SafeDrift(p, opp, 2.0, 0.0, false); p.TX = Gx(ti, dr.x); p.TY = Gy(ti, dr.y);
                            }
                            tx = Gx(ti, p.TX); ty = Gy(ti, p.TY);
                        }
                        else if (p == _b.Receiver || p == crossMate) { tx = Gx(ti, _b.FX1); ty = Gy(ti, _b.FY1); p.Sprint = true; }
                        else
                        {
                            bool wing = p.Col == 0 || p.Col == 4; bool left = p.HY < 34;
                            bool fbk = wing && p.Row >= 3;   // bek ya da kanat beki (WBL/WBR): hücumda bek kuralları (itiş, bindirme, içeriden koşu) satır 3'te de geçerli — 3-5-2 / 5-3-2'nin kanat bekleri çizgide dikili kalmaz
                            bool loneWide = p.LoneWide;   // kanadında önünde kanat oyuncusu yok (4-4-2 elması, 4-3-1-2, 3-5-2, 5-3-2): bek takımın genişliğini kendisi verir
                            double hx = holder != null ? Gx(ti, holder.X) : bx, hy = holder != null ? Gy(ti, holder.Y) : by;
                            // Hücum hatları topun gerisinde erimesin: önde derinlik, arada bağlantı, geride emniyet.
                            // Hücum hatları topun gerisinde erimesin (orta sahada kurulumda): önde derinlik, arada bağlantı, geride emniyet; son üçlükte ceza sahası kuralları geçerli.
                            if (!support.ContainsKey(p))
                            {
                                if (p.Row == 0) tx = Math.Max(tx, bx > 25 ? Math.Max(hx + 16, oppLine - 4) : hx + 16);               // forvet rakip yarı sahasında hattın 6 m içinde kalır: orta gelince ceza sahasına iki adımda girer
                                else if (p.Row == 1 && !wing) tx = Math.Max(tx, bx > 40 ? Math.Max(hx + 8, oppLine - 14) : hx + 8);   // hücum ortası da hattın 14 m içinde
                                else if (p.Row == 1) tx = Math.Max(tx, hx + 4 + 6 * D.Forward);   // kanat oyuncusu topu tutanın 4–10 m önünde, çizgide (kanat değişiminin adresi yüksek ve geniş; eskiden top hizasına iniyordu — bek de onun gerisinde orta çizgide kalıyordu)
                                else if (p.Row == 2) tx = Math.Max(tx, hx - 5);
                            }
                            // genişlik: kanatlar top orta/son üçlükteyken çizgiye yakın durur (hücum enini açar); uzak kanat oyuncusu top rakip yarı sahasında öbür kanattayken içeri girmeye başlar (yarı alan, hattın 8 m içinde) — uzak direğe iki adımda
                            if ((wing && p.Row <= 2 || loneWide) && bx > 35) { double wo = WingOff(D); ty = (left ? wo : W - wo) + p.PhaseDY * 0.6; }   // çizgiye uzaklık genişlik düğmesinden (WingOff: Very narrow 15 m … Very wide 5 m; hücum odağı ∓ MatchFocusWing)
                            // içeri kesme: kanat oyuncusu (satır ≤ 1) top ortadayken ve takım ilerlemişken yarı alana / ceza sahası köşesine doğru kayar — ters ayaklı kanat (sol kanatta sağ ayak) 9 m'ye kadar, düz ayaklı 4 m;
                            // bek dışından geçer, kanat oyuncusu şut pozisyonuna gelir (goller yalnız forvete kalmasın); top kendi kanadındayken çizgide kalır (pas adresi)
                            if (wing && p.Row <= 1 && bx > 45 && Math.Abs(by - 34) < 12)
                            {
                                bool inverted = left ? p.P.PreferredFoot == Foot.Right : p.P.PreferredFoot == Foot.Left;
                                double adv = Clamp((shift - 6) / 30.0, 0, 1) * (inverted ? 9 : 4) * (0.6 + 0.8 * D.Forward) * Clamp(1 - _c.MatchWidthCut * (D.Width - 0.5) * 2, 0.2, 1.8);   // genişlik düğmesi: geniş takımın kanadı çizgide kalır (Very wide ×0,5), dar takımınki daha çok içeri keser (Very narrow ×1,5)
                                ty += left ? adv : -adv;
                            }
                            if (wing && p.Row <= 1 && bx > 60 && Math.Abs(by - 34) > 10 && (by > 34) == left) { ty = left ? 22 : 46; tx = Math.Max(tx, Math.Min(oppLine - 8, 86)); }
                            // Çizgiye koşu: top aynı kanada aktarılabilir ve ileride boş bir koridor var.
                            if ((wing && p.Row <= 2 || loneWide) && !support.ContainsKey(p) && !runners.Contains(p)
                                && holder != null && !holder.Gk && bx > 30 && bx < 80 && Math.Abs(hy - ty) < 24
                                && oppLine > hx + 10 && Gx(ti, p.X) < hx + 15)
                            {
                                double wideX = Math.Min(oppLine - 1.0, hx + 18);
                                if (Nearest(1 - ti, Gx(ti, wideX), Gy(ti, ty), 4.0) == null)
                                { tx = Math.Max(tx, wideX); p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 4; }
                            }
                            if (p.Row == 2 && !wing && !support.ContainsKey(p) && bx > 45 && holder != null)
                            {
                                if (p == arriving)
                                    tx = Math.Max(tx, Math.Min(hx + 6 + 8 * D.Forward, Math.Min(oppLine - 1, 84)));
                                else tx = Math.Min(tx, hx - 4);
                            }
                            // Baskıdaki orta sahaya boş bir bağlantı noktası sun. Saatle geri gelme.
                            if (p.Row == 0 && !wing && !runners.Contains(p) && holder != null && holder.Row == 2
                                && bx < 50 && Dist(p, holder) < 23 && Nearest(1 - ti, holder.X, holder.Y, 3.0) != null
                                && Nearest(1 - ti, Gx(ti, hx + 8), Gy(ti, ty), 4.0) == null)
                                tx = Math.Min(tx, hx + 8);
                            // stoper hücumda kenara açılmaz: orta çizgiden en çok 18 m
                            if (p.Row == 4 && !wing) ty = Clamp(ty, 16, W - 16);
                            // artçı savunma: iki stoper ve bir DM hücumda da geride kalır (kontraya karşı)
                            if ((p.Row == 4 && !wing) || (p.Row == 3 && p.Col == 2 && D.Forward < 0.7)) tx = Math.Min(tx, 38 + 12 * D.Forward + (bx - 36) * 0.3 + (D.Line - 0.5) * _c.MatchLineRest);   // savunma hattı talimatı topta da: yüksek hat artçıları öne alır (Much higher +3,2 m), derin hat geride tutar
                            // bekler stoperlerle aynı çizgide beklemez: top orta / son üçlükteyken ileri çıkar — görevi stil ve mentaliteden (ileri + genişlik): Park the Bus topun 7 m gerisinde,
                            // Control Possession top hizasında, Wing Play / Gegenpress topun önünde; uzak kanattaki bek 8 m daha geride (içeri daralır); ofsayt çizgisi ve 88 m sınır
                            if (fbk)
                            {
                                p.FbRule = 1;
                                double push = Clamp(RoleWeight(p) * (0.31 * p.Intent + (p.Role == PlayerRole.WingBack ? 0.14 : 0)) + 0.4 + 0.8 * (D.Forward - 0.3) + 0.3 * (D.Width - 0.5) + (loneWide ? 0.3 : 0) + (InFocus(t, p) ? _c.MatchFocusPush : 0), 0, 1);   // tek kanat adamı olan bek 6,6 m daha önde (kanat oyuncusunun işini yapar)
                                if (Math.Abs(by - 34) > 5) p.FbNear = (by > 34) == (p.HY > 34);   // top ortada (±5 m) iken yakın / uzak kanat kararı değişmez: hedef her adımda 8 m ileri geri sıçramaz
                                bool nearSideFb = p.FbNear; double bxs = t.BallXS;
                                double fb = bxs - 4 + 22 * push - (nearSideFb ? 0 : 5) + p.PhaseDX;   // dengeli takımda (itiş 0,56) yakın bek topun 8 m önünde, uzak bek 3 m önünde (eskiden +2 / −6: ısı haritasında bek orta çizginin gerisinde bant oluşturuyordu); yakın bek kanat oyuncusunun 6 m gerisiyle sınırlanır
                                // kurulum (top kendi üçlüğünde, kaleci dâhil): bek topun 8 m önünde, çizgide çıkış adresi olur — stoperlerle birlikte ceza sahasına / köşeye çökmez; 26 m'de üstteki kurala bağlanır (sıçrama yok)
                                fb = Math.Max(fb, Math.Min(bxs + 8, 26) - (nearSideFb ? 0 : 3));
                                tx = Math.Max(tx, Math.Min(fb, Math.Min(oppLine - 1, 88)));
                                if (!nearSideFb && bx > 35 && Math.Abs(by - 34) > 12 && !loneWide) { double fo = Clamp(_c.MatchWidthFarBack[0] - _c.MatchWidthFarBack[1] * D.Width, 8, 26); ty = left ? fo : W - fo; }   // uzak kanattaki bek: dar takımda içeri daralır (yarı alan — stoperlerle üçlü kurar), geniş takımda genişliği tutar (kanat değişiminin adresi); çizgiye uzaklık MatchWidthFarBack[0] − [1] × W (Very narrow 23 m · Normal 18 m · Very wide 13 m)
                            }
                            if (support.TryGetValue(p, out int supportRole) && holder != null)
                            {
                                if (supportRole == 2 || supportRole == 3) tx = Math.Max(tx, hx + 8);
                                var point = SupportPoint(p, holder, t, opp, tx, ty, supportRole, supportTargets, oppLine);
                                tx = point.x; ty = point.y; supportTargets.Add(point);
                            }
                            else if (bx > 45 && holder != null && holder != p)
                            {
                                // Blok topun gerisinde erimesin (top rakip yarı sahasında): bek topun en çok 8 m (uzak kanatta 18 m) gerisinde, iç orta saha 16 m, DM 24 m — ofsayt çizgisi ve 86 m sınır
                                // (ölçü: top 70–80 m'deyken bek 61, orta saha 64 m'de kalıyordu; gerçekte bek 65–75, orta saha 65–70)
                                bool nearSideP = fbk ? p.FbNear : (by > 34) == (p.HY > 34);
                                double minBehind = fbk ? (nearSideP ? 8 : 18) : p.Row == 2 && !wing ? 16 : p.Row == 3 && !wing ? 24 : -1;
                                if (minBehind >= 0) tx = Math.Max(tx, Math.Min(t.BallXS - minBehind, Math.Min(oppLine - 1, 86)));
                            }
                            // Top kanattaysa bek tek bir dış/iç koşu ya da geride destek seçer.
                            // Seçim pas veya verkaç göreviyle çakışırsa topa giden görev önceliklidir.
                            var flank = fbk && holder != null && !HasPassRun(p)
                                ? FullbackRoute(p, holder, opp, runLimit) : (rule: 0, x: 0.0, y: 0.0);
                            if (fbk && flank.rule == 0 && bx > 35)
                            {
                                PS wg = null; double wgx = 0;
                                foreach (var q in pitch) { if (q == p || q.Gk || q.Row > 2 || (q.Col != 0 && q.Col != 4) || (q.Col == 0) != (p.Col == 0)) continue; double qx = Gx(ti, q.X); if (wg == null || qx > wgx) { wg = q; wgx = qx; } }
                                if (wg != null)
                                {
                                    double wgy = Gy(ti, wg.Y), wgd = Math.Abs(wgy - 34);
                                    if (wgd > 20) p.WgOut = true; else if (wgd < 15) p.WgOut = false;
                                    bool ballMySide = Math.Abs(by - 34) < 10 || (by < 34) == left;
                                    if (p.WgOut && wgx > t.BallXS + 2)   // kanat oyuncusu çizgide VE topun önünde; topa inmiş (pas almaya gelmiş, geri pas vermiş) kanat oyuncusunun gerisine dizilmez — o zaman dışından geçer (rotasyon)
                                    {
                                        tx = Math.Min(tx, wgx - 3); if (D.Forward >= 0.5 && ballMySide) tx = Math.Max(tx, Math.Min(wgx - 10, Math.Min(oppLine - 1, 82)));
                                        ty = (left ? 16 : 52) + p.PhaseDY * 0.6; p.FbRule = 4;
                                    }
                                    else if (ballMySide && D.Forward >= 0.5 && Tire(p) < 0.7 && !support.ContainsKey(p)
                                    && p.Intent >= 0 && p.Role != PlayerRole.InvertedFullBack
                                    && !FlankExposed(p, opp, Gx(ti, p.X), hx, left ? -1 : 1)) { ty = left ? 5 : 63; tx = Math.Max(tx, Math.Min(wgx + 6, Math.Min(oppLine - 1, 88))); if (Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 6) p.Sprint = true; p.FbRule = 5; }
                                }
                            }
                            // Hücum ortası forvetin kuyruğuna takılmaz: hedefi forvetin koridoruna (yanal 7 m, boyuna 16 m) düşüyorsa topun uzak tarafındaki yarı alana (8 m yana) açılır — forvet, hücum ortası ve top üçgen kurar
                            if (p.Row == 1 && !wing)
                            {
                                foreach (var q in pitch)
                                {
                                    if (q.Row != 0 || q.Gk || q == holder) continue;
                                    double stx = Gx(ti, q.X), sty = Gy(ti, q.Y), qtx = Gx(ti, q.TX), qty = Gy(ti, q.TY);
                                    if (Math.Abs(ty - sty) < 7 && Math.Abs(tx - stx) < 16 || Math.Abs(ty - qty) < 7 && Math.Abs(tx - qtx) < 16) { ty = Clamp(Math.Max(Math.Abs(ty - sty), Math.Abs(ty - qty)) < 7 ? (by > 34 ? Math.Min(sty, qty) - 8 : Math.Max(sty, qty) + 8) : ty, 10, W - 10); break; }
                                }
                            }
                            // Kanat oyuncusu, topu tutan kendi kanadının beki ise onun 12 m'den yakınında aynı koridorda beklemez: ileri açılır (çizgi boyunca uzun pas adresi)
                            if (wing && p.Row <= 2 && holder != null && holder.Row >= 3 && (holder.Col == 0 || holder.Col == 4) && (holder.Col == 0) == (p.Col == 0) && !support.ContainsKey(p) && !runners.Contains(p))
                                tx = Math.Max(tx, hx + 12);
                            // Açılma: topu tutanın 4 m içinde kalan takım arkadaşı (alıcı değilse) pas alabilmek için ondan 7 m uzağa — hafif ileri eğimle — koşarak açılır; topu tutanın dibinde bekleyen olmaz
                            if (holder != null && p != _b.Receiver && Dist(p, holder) < 5.0)
                            {
                                double ox = Gx(ti, p.X) - hx, oy = Gy(ti, p.Y) - hy, ol = Math.Sqrt(ox * ox + oy * oy);
                                if (ol < 0.3) { ox = 0; oy = p.HY > holder.HY ? 1 : -1; ol = 1; }
                                double ux = ox / ol * 0.7 + 0.5, uy = oy / ol; double ul = Math.Sqrt(ux * ux + uy * uy);
                                tx = Clamp(hx + ux / ul * 7.0, 6, Math.Max(oppLine, bx) - 0.8); ty = Clamp(hy + uy / ul * 7.0, 2, W - 2); p.Sprint = true;
                            }
                            // Açıya kaçma (pas alabilmek için): topu tutanın 32 m içindeki oyuncu (koşucu değilse), hedef noktasına yerden pas hattı kapalıysa (hat kuralı pasçınınkiyle aynı: rakip 2,6 m içinde)
                            // hatta dik yönde 3 ya da 5 m yana açılır — iki yandan en açık olana; rakibin 2 m yakınına gitmez. Topsuz oyun niteliğine (Positioning) göre: iyi oyuncu 6 m'ye kadar ve koşarak açılır, zayıf 3 m ve yürüyerek.
                            if (holder != null && p != holder && !runners.Contains(p) && Dist(p, holder) < 32)
                            {
                                double gtx = Gx(ti, tx), gty = Gy(ti, ty);
                                double lx = gtx - _b.X, ly = gty - _b.Y, ll = Math.Sqrt(lx * lx + ly * ly);
                                double laneDistance = ll > 6 ? GroundLaneMinD(holder, _b.X, _b.Y, gtx, gty, opp, null) : 99;
                                if (laneDistance < 2.6)
                                {
                                    double offBall = p.A.Fm(Attr.OffTheBall) / 20.0;
                                    double reach = 3.0 + 3.0 * offBall;   // 3,2–6 m
                                    double bestOpen = Math.Max(0.15, GroundLaneOpen(laneDistance)), bestX = tx, bestY = ty;
                                    for (int j = 0; j < 2; ++j)
                                    for (int side = -1; side <= 1; side += 2)
                                        {
                                        double step = j == 0 ? 3.0 : reach;
                                            double cx = gtx + (-ly / ll) * step * side, cy = gty + (lx / ll) * step * side;
                                            if (cx < 1 || cx > L - 1 || cy < 1 || cy > W - 1) continue;
                                            if (Nearest(1 - ti, cx, cy, 2.0) != null) continue;
                                            double o = GroundLaneOpen(GroundLaneMinD(holder, _b.X, _b.Y, cx, cy, opp, null)) - 0.03 * step;
                                        // Benzer iki kanalda daha önce yöneldiği tarafı koru.
                                        o -= 0.03 * Math.Min(6, Dist(p.TX, p.TY, cx, cy));
                                            if (o > bestOpen) { bestOpen = o; bestX = Gx(ti, cx); bestY = Gy(ti, cy); }
                                        }
                                    if (bestX != tx || bestY != ty) { tx = bestX; ty = bestY; if (offBall > 0.6 && Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 3) p.Sprint = true; }
                                }
                            }
                            // Markajdan sıyrılma (boşa açılma): topu tutanın 30 m içindeki oyuncu (koşucu / alıcı değilse) 2,5 m'sinde markajcı varsa, 4 sn'de bir, markajcıdan uzağa — hattı açık ve rakibi en uzak yöne — 5 m'lik kısa bir kaçış yapar (1,5 sn);
                            // iyi topsuz oyuncu (Positioning) koşarak. Savunma boştaki adamı kapatır, hücumcu yeniden boşa çıkar: markaj–kaçış döngüsü oyunun kendisidir.
                            if (flank.rule == 0 && holder != null && p != holder && p != _b.Receiver && !HasPassRun(p) && !runners.Contains(p) && Dist(p, holder) < 30 && _tm >= p.ShakeCd && _tm >= p.ShakeUntil)
                            {
                                var mk = Nearest(1 - ti, p.X, p.Y, 2.5);
                                if (mk != null)
                                {
                                    double ax = p.X - mk.X, ay = p.Y - mk.Y, al = Math.Sqrt(ax * ax + ay * ay); if (al < 0.1) { ax = 1; ay = 0; al = 1; }
                                    double bestS = -1, bx2 = 0, by2 = 0;
                                    foreach (var (dx, dy) in new[] { (ax / al, ay / al), (-ay / al, ax / al), (ay / al, -ax / al) })
                                    {
                                        // Kısa sıyrılma koşusu dönüşte kaybedilecek süreye değmeli.
                                        if (dx * p.VX + dy * p.VY < -1.5) continue;
                                        double cx = p.X + dx * 5, cy = p.Y + dy * 5; if (cx < 1 || cx > L - 1 || cy < 1 || cy > W - 1) continue;
                                        if (Gx(ti, cx) > Math.Max(oppLine, bx) - 0.8 && p.Row <= 2) continue;   // ofsayta kaçmaz
                                        var no = Nearest(1 - ti, cx, cy, 8.0); double room = no == null ? 8 : Dist(no.X, no.Y, cx, cy);
                                        double open = LaneOpenTo(holder, cx, cy, opp);
                                        double separation = SeparationWindow(holder, p, mk, cx, cy);
                                        if (separation <= 0 || open < 0.1) continue;
                                        double sc = room + 3.0 * open + 3.0 * open * BlindSide(holder, p, mk, cx, cy)
                                            + 2.0 * (separation - 0.5);
                                        if (sc > bestS) { bestS = sc; bx2 = cx; by2 = cy; }
                                    }
                                    if (bestS > 3.5) { p.ShakeX = bx2; p.ShakeY = by2; p.ShakeUntil = _tm + 1.5; p.ShakeCd = _tm + (4.0 + Rnd() * 2.0) * (1 + Tire(p)); }   // yorgun oyuncu daha seyrek sıyrılır (bekleme iki katına kadar)
                                    else p.ShakeCd = _tm + 2.0;
                                }
                            }
                            boxRun = false;
                            if (bx > 68 && p.Row <= (D.Forward >= 0.5 ? 2 : 1) && p != holder)
                            {
                                // Ceza sahası doldurma: top son üçlüğe girince (68 m) ileri oyuncular ceza sahasını önceden alır — orta geldiğinde içeride üç adam olur (ofsayt koruması hatta tutar, hat çekildikçe girerler):
                                // forvet yakın direk (top kanattaysa) / kale önü, hücum ortası topun uzak tarafında penaltı noktası hizası (89 m), uzak kanat uzak direk (93 m), top ortadayken iki kanat da içeri (90 m, yarı alan),
                                // yakın taraftaki orta saha (ileri ≥ 0,5) ceza yayı önünde kesme pası adresi (82 m)
                                bool wideBall = Math.Abs(by - 34) > 14, nearSide = (by > 34) == (p.HY > 34); double side = by > 34 ? 1 : -1;
                                if (p == rotation.pull) { tx = 85; ty = 34 - side * 7; }
                                else if (p == rotation.arrive) { tx = 91; ty = wideBall ? 34 + side * 3 : 34; }
                                else if (p.Row == 0 && !wing) { tx = (wideAttack ? 94 : 92) - 3 * Math.Abs(p.Col - 2); ty = (wideBall ? 34 + side * 4 : 34) + 5 * (p.Col - 2); }
                                else if (p.Row == 1 && !wing) { tx = 89 - 2 * Math.Abs(p.Col - 2); ty = 34 - side * 6 + 6 * (p.Col - 2); }
                                else if (wing && (!nearSide || !wideBall)) { double wb = _c.MatchWidthBox * (D.Width - 0.5); tx = wideBall ? 94 : 90; ty = wideBall ? 34 - side * 8 : (left ? 24 - wb : 44 + wb); }   // uzak kanat uzak direğe girer (orta adresi); top ortadayken iki kanat da ceza sahasının içine, direk hizasına (açı dar kalmasın) — genişlik düğmesiyle ∓ MatchWidthBox × (W − 0,5) m (geniş takımın kanadı daha dışarıda bekler)
                                else if (p == edge.player) { tx = edge.x; ty = edge.y; }
                                else if (p == late.player) { tx = late.x; ty = late.y; }
                                else if (!wideAttack && p.Row == 2 && !wing && nearSide && wideBall) { tx = Math.Max(tx, 82); ty = 34 + side * 5; }
                                if (wideAttack && !rotating && p.Row <= 1 && (!wing || !nearSide) && !HasPassRun(p))
                                {
                                    // Bir koşu ceza sahasına vardığında genel derinlik hedefi onu kale çizgisine sürüklemesin.
                                    double limit = runLimit;
                                    (tx, ty) = BoxLane(p, holder, opp, Math.Min(tx, limit), ty);
                                    boxTarget = true;
                                }
                                boxRun = boxTarget || p.Row <= 1;
                                if (boxRun && Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 3) p.Sprint = true;
                            }
                            // boşa koşu: topu tutan orta/son üçlükte ve baskısızken ileri oyuncular hatta yapışır (ara pas gelince hattın arkasına koşarlar)
                            if (settled && wing && p.Row <= 2 && bx > 66 && Math.Abs(by - 34) > 10 &&
                                (by > 34) == left && !HasPassRun(p) && !depthRun && !support.ContainsKey(p) &&
                                p != edge.player && p != late.player && !rotating && holder != null)
                            {
                                var destination = WeakWing(p, bx, by, runLimit);
                                (tx, ty) = BoxLane(p, holder, opp, destination.x, destination.y);
                                boxTarget = true;
                                p.Sprint = tx > 86 && tx - Gx(ti, p.X) > 5;
                            }
                            if (depthRun && !boxTarget)
                            {
                                tx = runLimit;
                                // Seçimdeki boş koridor oyuncunun mevcut enlemindeydi.
                                // Ceza sahası rolü yoksa genel yerleşim onu diğer koridora çekmesin.
                                if (!boxRun)
                                {
                                    var lane = DepthLane(holder, p, opp, tx, ty, runners);
                                    if (lane.HasValue) ty = lane.Value;
                                    else { tx = Math.Min(tx, Gx(ti, p.X)); ty = Gy(ti, p.Y); }
                                }
                                p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > (counterNow || holder.NextDecision <= _tm + 1 ? 1.5 : 3);
                            }
                            // Hücumda geri düşme yok: ileri oyuncu / orta saha (destek emniyeti değilse), top orta / son üçlükte ve kendisinden 8 m'den fazla geride değilken, şekil hedefi 2 m+ gerisinde kalsa da yerini tutar (adımda en çok 1 m geri) —
                            // kanat koşusundan sonra 10 m geri yürüyüp takım hücumdayken kendi yarı sahasında kalan olmaz; top geri oynanınca (8 m+ gerisine) ya da sahiplik bitince şekle döner
                            if (!boxTarget && p.Row <= 2 && p != holder && p != _b.Receiver && bx > 35 && !(support.TryGetValue(p, out int sr0) && sr0 == 0))
                            {
                                double pxg = Gx(ti, p.X);
                                if (pxg > tx + 2.0 && hx >= pxg - 8.0) tx = pxg - 1.0;
                            }
                            // İSTEK KOŞUSU (karar: pas almak için boşluğa koşu). Top ayaktayken (kaleci değil; MatchReqRunFrom – 88 m), topu tutanın 8–28 m çevresinde ve en çok 3 m gerisindeki orta saha / ileri oyuncu
                            // (satır ≤ 2; koşucu, alıcı, ceza sahası koşucusu değil), takımın ve kendisinin bekleme süresi dolmuşsa, adım başına MatchReqRunChance × (0,5 + Off the Ball/20) × pas alımı talimatı × çalışma azmi × kalan enerji
                            // Koşunun sonu kadar pasın alıcıya yetişeceği noktayı da değerlendir.
                            // Arkadaşı ve rakibi yalnız durdukları yerde değil, hareket yönlerinde de hesaba kat.
                            // Topu tutan koşana pası daha çok seçer ve topu koşunun yoluna atar (Decide, Pass).
                            if (holder != null && p != holder && p != _b.Receiver && !holder.Gk && _b.State == BallState.Held && !runners.Contains(p) && !boxRun && p.Row <= 2 && _c.MatchReqRunChance > 0
                                && bx > _c.MatchReqRunFrom && bx < 88 && _tm >= p.ReqCd && _tm >= t.ReqCd && _tm >= p.ShakeUntil && !HasPassRun(p))
                            {
                                double dh = Dist(p, holder), pxr = Gx(ti, p.X), pyr = Gy(ti, p.Y);
                                if (dh >= 8 && dh <= 28 && pxr >= hx - 3)
                                {
                                    double offBallR = p.A.Fm(Attr.OffTheBall) / 20.0;
                                    double willingness = (1 + 0.32 * WorkDrive(p)) * (1 - 0.5 * Tire(p));
                                    if (Rnd() < _c.MatchReqRunChance * (0.5 + offBallR) * (0.6 + 0.8 * D.Reception) * willingness)
                                    {
                                        double len = Range(_c.MatchReqRunLen, 10), lineX = Math.Max(L / 2, Math.Max(oppLine, bx)) - 0.8, bestR = 0, rX = 0, rY = 0;
                                        for (int ai = 0; ai < 5; ai++)
                                        {
                                            double ang = (ai == 0 ? 0 : ai == 1 ? 30 : ai == 2 ? -30 : ai == 3 ? 55 : -55) * Math.PI / 180;
                                            double cxr = Math.Min(pxr + DMath.Cos(ang) * len, lineX), cyr = pyr + DMath.Sin(ang) * len;
                                            if (cxr - pxr < 4 || cxr > L - 3 || cyr < 3 || cyr > W - 3) continue;
                                            double cx = Gx(ti, cxr), cy = Gy(ti, cyr);
                                            double route = Dist(p.X, p.Y, cx, cy);
                                            if ((cx - p.X) * p.VX + (cy - p.Y) * p.VY < -1.5 * route) continue;
                                            double sc = RunOption(holder, p, cx, cy, opp);
                                            if (sc <= 0) continue;
                                            sc += 0.4 * (cxr - pxr) / len;
                                            if (sc > bestR) { bestR = sc; rX = cx; rY = cy; }
                                        }
                                        if (bestR > 0) RequestRun(p, rX, rY);
                                    }
                                }
                            }
                            // Pası atan da aynı önceliği kullanır. Süreli koşu bitmeden yeni şekil hedefi seçme.
                            passRun = HasPassRun(p);
                            if (passRun)
                            {
                                bool request = _tm < p.ReqUntil;
                                tx = Gx(ti, request ? p.ReqX : p.RunX);
                                ty = Gy(ti, request ? p.ReqY : p.RunY);
                                p.Sprint = true;
                            }
                            else if (flank.rule != 0)
                            {
                                tx = flank.x; ty = flank.y; p.FbRule = flank.rule;
                                supporting = true;
                                p.Sprint = flank.rule != 1 && Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 4;
                            }
                            else if (!boxRun && !depthRun && _tm < p.ShakeUntil)
                            {
                                tx = Gx(ti, p.ShakeX); ty = Gy(ti, p.ShakeY);
                                p.Sprint = p.A.Fm(Attr.OffTheBall) > 12;
                            }
                            else if (!boxRun && !depthRun && holder != null && !fbk && support.ContainsKey(p)
                                && p.SupportHolder == holder.P.Id && _tm < p.SupportUntil
                                && p.SupportX <= runLimit && Dist(p, holder) > 5)
                            {
                                // Pas açısını bulan oyuncuyu daha sonraki şekil sapmaları koridordan çıkarmasın.
                                double sx = Gx(ti, p.SupportX), sy = Gy(ti, p.SupportY);
                                if (Nearest(1 - ti, sx, sy, 2.5) == null && LaneOpenTo(holder, sx, sy, opp) > 0.12)
                                {
                                    supporting = true;
                                    tx = p.SupportX; ty = p.SupportY;
                                    p.Sprint = counterNow && Dist(p.X, p.Y, sx, sy) > 6;
                                }
                            }
                            // Destek hedefi, henüz başlamamış ikinci dalgayı tek başına tetiklemesin.
                            if (!passRun && !rotating && p != edge.player && p != late.player &&
                                (!depthRun || p.Role == PlayerRole.Poacher) && _tm >= p.ShakeUntil &&
                                PartnerMove(p, holder, opp, bx, by, Math.Max(L / 2, Math.Max(oppLine, bx)) - 0.8, ref tx, ref ty))
                            {
                                supporting = true;
                                p.Sprint = (p.Role == PlayerRole.ShadowStriker || p.Role == PlayerRole.Poacher)
                                    && tx > Gx(ti, p.X) + 4;
                            }
                            if (wideAttack && p.Row == 2 && !wing && p != holder && !boxTarget && !passRun
                                && !depthRun && Gx(ti, p.X) < L - 16.5 && Math.Abs(ty - 34) <= 20.16)
                                tx = Math.Min(tx, Clamp(hx - 2, 82, 86));
                            if (p.Row <= 2) tx = Math.Min(tx, runLimit);
                        }
                    }
                    if (celeb)
                    {
                        if (p.Team == _scorer.Team)
                        {
                            // kutlama türleri (golde seed'den seçilir): 0 köşe bayrağı · 1 tribün önü (çizgi) · 2 kale önü · 3 diz kayma, halka · 4 yedek kulübesi
                            bool near = Gy(ti, _b.Y) > 34;   // golün atıldığı taraf (takım bakışı)
                            double cx, cy;
                            switch (_celebKind)
                            {
                                case 0: cx = 100; cy = near ? 64 : 4; break;
                                case 1: cx = 86; cy = near ? 66 : 2; break;
                                case 2: cx = 99; cy = near ? 46 : 22; break;
                                case 3: cx = 84; cy = 34; break;
                                default: cx = 54; cy = 1.5; break;
                            }
                            if (p == _scorer) { tx = cx; ty = cy; p.Sprint = true; }
                            else if (!p.Gk)
                            {
                                // takım golü atanın çevresinde toplanır: halka (3–5 m), herkes kendi açısında
                                double sx = Gx(ti, _scorer.X), sy = Gy(ti, _scorer.Y);
                                double ang = p.Idx * 1.91 + _celebKind, r = 3.0 + (p.Idx % 3) * 1.0;
                                tx = sx + DMath.Cos(ang) * r; ty = sy + DMath.Sin(ang) * r; p.Sprint = true;
                            }
                        }
                    }
                    if (_b.State == BallState.Loose && p == looseNear)
                    {
                        // topun bulunduğu yere değil, varacağı yere koşar: topun hızı × (uzaklık / 7 m/s, en çok MatchLooseLeadMax sn), durma yolunu (v² / 2a; a = topun yuvarlanma yavaşlaması) aşmaz — aynı hızla arkasından koşan bir türlü alamıyordu
                        double bsp = Math.Sqrt(_b.VX * _b.VX + _b.VY * _b.VY), pd = Dist(p.X, p.Y, _b.X, _b.Y);
                        double run = bsp < 0.1 ? 0 : Math.Min(bsp * bsp / (2.0 * _b.RollDecel * BallK * BallK), bsp * Math.Min(_c.MatchLooseLeadMax, pd / 7.0));
                        tx = Gx(ti, Clamp(_b.X + (bsp < 0.1 ? 0 : _b.VX / bsp * run), 0.3, L - 0.3)); ty = Gy(ti, Clamp(_b.Y + (bsp < 0.1 ? 0 : _b.VY / bsp * run), 0.3, W - 0.3)); p.Sprint = true;
                    }
                    if (dead && _restart == Restart.GoalKick && ti == _restartTeam && p.Row <= 1 && !p.Gk) { tx = Math.Max(tx, Math.Min(oppLine - 1, 50)); }   // kale vuruşunda ileri oyuncular orta sahada bekler: degaj adresi
                    if (dead && _restart == Restart.ThrowIn && !p.Gk && p != _taker)
                    {
                        // taç: iki arkadaş topa gelir (ileride 8 m / 4 m içeride, geride 6 m / 5 m içeride — atış adresi), rakipte onlara en yakın ikisi 1,5 m kale tarafında durur (adam alma ölü topta çalışmaz)
                        double rxT = Gx(ti, _restartX), ryT = Gy(ti, _restartY), inw = ryT < 34 ? 1 : -1;
                        int mi = _throwMates.IndexOf(p);
                        if (ti == _restartTeam && mi >= 0) { tx = Clamp(rxT + (mi == 0 ? 8 : -6), 2, L - 2); ty = Clamp(ryT + inw * (mi == 0 ? 4 : 5), 1.5, W - 1.5); p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 6; }
                        else if (ti != _restartTeam && _throwMates.Count > 0)
                        {
                            PS mate = null; double md = 99; foreach (var m in _throwMates) { double dm = Dist(p.X, p.Y, m.X, m.Y); if (dm < md && NearestMarker(m) == p) { md = dm; mate = m; } }
                            if (mate != null) { tx = Gx(ti, mate.X) - 1.5; ty = Gy(ti, mate.Y); p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 6; }
                        }
                    }
                    if (dead && p == _taker && !kickOff)
                    {
                        tx = Gx(ti, _restartX) - 0.8; ty = Gy(ti, _restartY);
                        if (_restart == Restart.ThrowIn) { tx = Gx(ti, _restartX); ty = Gy(ti, _restartY < 34 ? -0.9 : W + 0.9); }   // taç atıcısı çizginin dışına yürür
                        // serbest vuruş / penaltı: vurucu topun 4 m gerisinde bekler (kaleye göre), son 0,9 sn'de topa koşar — vuruş hamlesi görünür
                        if ((_restart == Restart.FreeKick || _restart == Restart.Penalty) && _tm < _restartAt - 0.9)
                        {
                            double gxT = Gx(ti, _restartX), gyT = Gy(ti, _restartY), ux = L - gxT, uy = 34 - gyT, ul = Math.Sqrt(ux * ux + uy * uy); if (ul < 0.1) { ux = 1; uy = 0; ul = 1; }
                            tx = gxT - ux / ul * 4.0; ty = gyT - uy / ul * 4.0;
                        }
                        else if (_restart == Restart.FreeKick || _restart == Restart.Penalty) p.Sprint = true;
                        else p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 8;   // korner / taç / kale vuruşu: uzaktaki vurucu koşarak gelir (8 m içinde yürür)
                    }
                    else if (dead && _restart == Restart.FreeKick && ti != _restartTeam && _wall.Contains(p))
                    {
                        int wi = _wall.IndexOf(p); double off = (wi - (_wall.Count - 1) / 2.0) * WallGap;   // omuz omuza
                        tx = Gx(ti, _wallX + _wallPX * off); ty = Gy(ti, _wallY + _wallPY * off); p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 4;
                    }
                    else if (dead && (_restart == Restart.Corner || (_restart == Restart.FreeKick && L - Gx(_restartTeam, _restartX) < 42)))
                    {
                        // korner / son üçlük serbest vuruşu: hücumun ileri oyuncuları ceza sahasına, savunmanın gerideki oyuncuları önlerine
                        bool att = ti == _restartTeam;
                        double fkDist = _restart == Restart.FreeKick ? L - Gx(_restartTeam, _restartX) : 0;
                        bool cbUp = att && p.Row == 4 && p.Col >= 1 && p.Col <= 3 && fkDist < 30 && CornerCb(t, p);   // kornerde (ve yakın serbest vuruşta) iki stoper ceza sahasına çıkar (kafa topu: defans golleri buradan) — üçüncüsü / bekler geride kalır
                        if (att && (p.Row <= 2 || cbUp) && p != _taker)
                        {
                            int k = p.Col;
                            if (fkDist >= 30) { tx = Math.Min(oppLine - 1.0, 88) - 1.5 * ((k + p.Row) % 3); ty = 34 + 3.5 * (((k * 3 + p.Row * 2) % 5) - 2); }   // 30–42 m serbest vuruş: ileri oyuncular ceza sahası önünde hat hizasında sık bir küme (orta gelince içeri koşarlar)
                            else if (AttSetPieceSpot(t, p, fkDist, out double spx, out double spy)) { tx = spx; ty = spy; if (cbUp) p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 8; }   // korner / yakın serbest vuruş: ceza sahasının içine dağılım; stoperler penaltı noktası ile altıpas arasında
                        }
                        else if (att && p.SpBack) { tx = p.SpX; ty = p.SpY; p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 8; }   // korner: geride kalan bek ceza sahası köşesinin gerisinde (SetPieceMarks)
                        else if (!att && !p.Gk && (p.SpMark != null || p.SpZone >= 0 || p.SpPost))
                        {   // duran top savunması (SetPieceMarks): adam tutan, tuttuğu rakibin yerine göre durur — ceza sahasındaki rakibi kale tarafından, dışındakini topla arasından; artan savunmacı ceza yayının önünde
                            if (p.SpPost) { tx = Gx(ti, p.SpX); ty = Gy(ti, p.SpY); }   // korner: bek direkte bekler (sol bek sol direk, sağ bek sağ direk)
                            else if (p.SpMark != null)
                            {
                                double spAx = Gx(ti, p.SpFixed ? p.SpX : p.SpMark.X), spAy = Gy(ti, p.SpFixed ? p.SpY : p.SpMark.Y);   // kendi bakışım: kalem x = 0
                                double spGx = -spAx, spGy = 34 - spAy, spGl = Math.Max(0.1, Math.Sqrt(spGx * spGx + spGy * spGy));
                                if (spAx < 16.5 && Math.Abs(spAy - 34) < 20.16)
                                {
                                    double markGap = _c.MatchSetPieceMarkGap * (1 - p.Prep.Delivery);
                                    tx = spAx + spGx / spGl * markGap; ty = spAy + spGy / spGl * markGap;
                                }
                                else
                                {
                                    double spBx = Gx(ti, _restartX) - spAx, spBy = Gy(ti, _restartY) - spAy, spBl = Math.Max(0.1, Math.Sqrt(spBx * spBx + spBy * spBy));
                                    double spMx = 0.6 * spBx / spBl + 0.4 * spGx / spGl, spMy = 0.6 * spBy / spBl + 0.4 * spGy / spGl, spMl = Math.Max(0.1, Math.Sqrt(spMx * spMx + spMy * spMy));
                                    tx = spAx + spMx / spMl * _c.MatchSetPieceCoverDist; ty = spAy + spMy / spMl * _c.MatchSetPieceCoverDist;
                                }
                            }
                            else { int spZ = p.SpZone; tx = 19 + 2.0 * (spZ / 3); ty = 34 + (spZ % 3 == 0 ? 0 : spZ % 3 == 1 ? -7 : 7); }
                            tx = Clamp(tx, p.SpPost ? 0.3 : 1.0, L - 1.0); ty = Clamp(ty, 1.5, W - 1.5);
                            p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > (p.SpPost ? 3 : 6);   // direğe giden bek son metrelere kadar koşar (vuruş onu bekler)
                        }
                        else if (!att && p.Row >= 2 && fkDist >= 30) { int k = p.Col; tx = fkDist >= 30 ? 15 - 1.2 * ((k + p.Row) % 3) : 7 + 4 * DMath.Sin(k * 1.3 + p.Row); ty = fkDist >= 30 ? 34 + 3.5 * (((k * 3 + p.Row * 3) % 5) - 2) : 24 + 20 * ((k + p.Row * 3) % 5) / 4.0; }   // savunma: uzak serbest vuruşta ceza sahası çizgisinde hat, yakında ceza sahası içi
                    }
                    bool chasing = p == looseNear || p == press1 || p == press2 || p == press3 || p == _b.Receiver || p == crossMate || (dead && p == _taker) || antic.ContainsKey(p);
                    p.Chase = chasing;
                    bool actor = chasing || p == holder || celeb || kickOff || (dead && _restart == Restart.FreeKick && _wall.Contains(p)) || (dead && (_restart == Restart.Corner || _restart == Restart.FreeKick) && ti != _restartTeam && (p.SpMark != null || p.SpZone >= 0 || p.SpPost));   // baraj üyesi, duran topta adam tutan ve direkteki bek tam yerinde durur (gürültü yok)
                    bool timedRun = !actor && inPoss && !dead && (boxTarget || passRun || depthRun || (!boxRun && _tm < p.ShakeUntil));
                    // Bek koşuya bağlanır: hücumda bekin hedefini belirleyen kural (itiş / bindirme / içeriden koşu / kanat gerisi / kanat dışı) değişince yeni hedef ancak önceki hedefe 2 m yaklaşmışsa ya da 2 sn geçmişse alınır;
                    // yoksa eski hedefte kalır (ofsayt çizgisinin gerisinde). Kurallar her adımda yeniden değerlendirilince bek iki hedef arasında sekiyor, %42 sprintle hedefinden 10 m uzakta kalıyordu — gerçek bek koşusuna karar verir, bitirir
                    if (inPoss && !actor && !timedRun && !supporting && p.Row >= 3 && (p.Col == 0 || p.Col == 4) && p.FbRule != 0 && p.FbRulePrev != 0 && p.FbRule != p.FbRulePrev && !support.ContainsKey(p))
                    {
                        if (_tm < p.FbCommit && Dist(Gx(ti, p.RawTX2), Gy(ti, p.RawTY2), p.X, p.Y) > 2.0) { tx = Math.Min(p.RawTX2, Math.Max(oppLine, bx) - 0.8); ty = p.RawTY2; p.FbRule = p.FbRulePrev; }
                        else p.FbCommit = _tm + 2.0;
                    }
                    bool shapeTask = settled && !actor && !timedRun && !boxRun && !holdPos && !supporting &&
                        p != _b.Receiver && p != crossMate && !support.ContainsKey(p) && p.Row >= 3 &&
                        ((p.Col > 0 && p.Col < 4) || (by - 34) * (p.HY - 34) < -180);
                    if (shapeTask)
                    {
                        var point = BehindAttack(p, security, t.BallXS, by);
                        double blend = Clamp((t.BallXS - 52) / 13, 0, 1);
                        tx += (point.x - tx) * blend;
                        ty += (point.y - ty) * blend;
                    }
                    p.RawTX2 = tx; p.RawTY2 = ty;
                    if ((p.Job != 0 || p.LoneWide) && !dead && !actor && !timedRun && !holdPos && !p.Pressing && !boxRun &&
                        !markOf.ContainsKey(p) && !antic.ContainsKey(p) && !supporting && p != _b.Receiver)
                    {
                        var offset = PlannedOffset(p, inPoss, bx);
                        double freedom = support.ContainsKey(p) ? 0.4 : 1;
                        if (p.LoneWide)
                        {
                            double settle = Clamp((_tm - _turnoverAt) / 4, 0, 1);
                            if (inPoss)
                            {
                                // Delay an unsupported overlap on regaining possession.
                                double push = pivotCover ? 2.5 : -2.0;
                                tx += freedom * (settle * push - (1 - settle) * (pivotCover ? 0 : 4));
                            }
                            else if (!cpReady && _tm - t.LostAt < 4)
                                tx -= 3.0 * (1 - settle);
                        }
                        tx += offset.x * freedom;
                        ty = Clamp(ty + offset.y * freedom, 3, W - 3);
                        if (inPoss) tx = Math.Min(tx, runLimit);
                    }
                    if (inPoss && !dead && !actor && !timedRun && !boxRun && !holdPos && !supporting &&
                        !shapeTask && !settleShape && !passRun && p != _b.Receiver && p != crossMate && p.FbRule == 0 &&
                        !support.ContainsKey(p) && !_b.IsShot && _restart == Restart.None && !HasPassRun(p))
                    {
                        double oldX = tx, oldY = ty;
                        (tx, ty) = LinkPosition(p, holder, opp, bx, by, tx, ty, runLimit);
                        (tx, ty) = SeparateJobs(p, holder, opp, bx, tx, ty, runLimit);
                        // Rol gereği yer değiştirirken daha önce açılmış kısa pas yolunu kaybetme.
                        if (holder != null && (oldX != tx || oldY != ty) &&
                            ClosesOutlet(p, holder, opp, oldX, oldY, tx, ty))
                        { tx = oldX; ty = oldY; }
                    }
                    if (!actor && !timedRun && !holdPos && !boxRun && !p.Pressing && p != _b.Receiver &&
                        p != crossMate && !markOf.ContainsKey(p) && !antic.ContainsKey(p))
                    {
                        if (drop != null && (p == drop || p.Row == 4 && p.Col > 0 && p.Col < 4))
                        {
                            double baseX = settled ? security : Clamp(17 + shift, 16, 30);
                            var next = SplitBacks(p, drop, baseX, by, tx, ty);
                            double weight = Clamp((t.BallXS - 30) / 12, 0, 1);
                            tx += (Math.Min(next.x, runLimit) - tx) * weight;
                            ty += (next.y - ty) * weight;
                            shapeTask = true;
                        }
                        if (!dead && !inPoss && !chasing && holder != null && p.DbgRole != 7 &&
                            t.Concern.To != null && ScreenConnection(p, holder, bx, ref tx, ref ty))
                            shapeTask = true;
                        if (!dead && !inPoss && bx < 54 && p.DbgRole != 7 && ProtectStopper(p, press1, _b.X, _b.Y))
                        {
                            (tx, ty) = CoverChannel(p, press1, tx, ty);
                            shapeTask = true;
                        }
                    }
                    if (!actor && !timedRun && !supporting && !shapeTask) { tx += p.NoiseX * shapeError; ty += p.NoiseY * shapeError; }
                    if (!inPoss && !dead && holder != null && !holder.Gk && p.Row == 4 && !p.Pressing &&
                        backCount >= 3 && bx > 26 && !antic.ContainsKey(p) && !chasing && p.DbgRole != 7)
                    {
                        double ownDepth = Gx(ti, p.X);
                        double otherDepth = (backSum - ownDepth) / (backCount - 1);
                        // Arkadaki koşucuyu izlerken tek başına geriye kaçıp çizgiyi bozma.
                        // Top savunma hattına ulaştıysa veya pas çıktıysa doğrudan koşucuyu takip et.
                        if (bx > otherDepth + 6)
                        {
                            double correction = Clamp(otherDepth - tx, -4, 4);
                            if (markOf.ContainsKey(p))
                            {
                                double depth = otherDepth - (2.2 - 1.9 * positioning);
                                if (tx < depth) tx += Math.Min(depth - tx, 4) * (0.45 + 0.5 * positioning + 0.3 * p.Prep.Shape);
                            }
                            else tx += correction * (0.1 + 0.55 * positioning);
                        }
                    }
                    if (Diag) DbgDriftAll++;
                    // Serbest hareket yalnız ŞEKİL modunda (koşucu, destekçi, ceza sahası koşusu, markaj, sıyrılma, ver-kaç, ölü top dışında): savunmadaki hat oyuncusunun boyuna sapması ×0,3 (hat bozulmaz)
                    if (!actor && !timedRun && !supporting && !shapeTask && !dead && !celeb && !kickOff && !boxRun && !runners.Contains(p) && !support.ContainsKey(p) && !markOf.ContainsKey(p) && _tm >= p.ShakeUntil && _tm >= p.RunUntil)
                    {
                        tx += p.DriftX * (!inPoss && p.Row >= 3 && bx < 40 ? 0.3 : 1.0); ty = Clamp(ty + p.DriftY, 3, W - 3); if (Diag) DbgDriftOn++;   // savunmada hat yalnız top kalemize 40 m içindeyken sıkı (boyuna sapma ×0,3); uzaktaki topa karşı hat da dalgalanır
                        if (p.Row <= 2 && inPoss) tx = Math.Min(tx, runLimit);
                    }
                    // Yerel ayrışma: bütün komşuların etkisini tek, sınırlı bir düzeltmede topla.
                    // Ardışık olarak komşunun öbür tarafına ışınlanan hedefler ve dizilişi bozan zincirleme itme yok.
                    bool intercepting = _b.State == BallState.Flight && !_b.IsShot && (p == press1 || antic.ContainsKey(p));
                    if (!timedRun && !supporting && !intercepting && !dead && !celeb && p != holder && p != _b.Receiver && p != looseNear)
                    {
                        // Son bölgede markajcı, takım arkadaşından sekiz metre uzaklaşmak
                        // uğruna koşucusunu bırakmasın. Çarpışma ve koşu yolu kuralları sürer.
                        bool tracking = !inPoss && markOf.TryGetValue(p, out var runner)
                            && Gx(ti, runner.X) < 38 && Math.Abs(runner.Y - 34) < 24;
                        double minSp = tracking ? 3 : actor ? 4 : 8, ax = 0, ay = 0;
                        double px0 = Gx(ti, p.X), py0 = Gy(ti, p.Y), mvx = tx - px0, mvy = ty - py0, mvl = Math.Sqrt(mvx * mvx + mvy * mvy);
                        foreach (var q in pitch)
                        {
                            if (q == p || q.Gk) continue;
                            // topu tutana göre 1 sn sonraki yeri ve 10 m: topla ilerleyenin yoluna kimse girmez (yanında koşan, dibine gelen olmaz)
                            bool qHold = q == holder; double lead = qHold ? 1.0 : 0.0, minQ = qHold ? 10 : minSp;
                            double qx = Gx(ti, q.X + q.VX * lead), qy = Gy(ti, q.Y + q.VY * lead), ddx = tx - qx, ddy = ty - qy, dq = Math.Sqrt(ddx * ddx + ddy * ddy);
                            if (dq < minQ)
                            {
                                if (dq < 0.1) { ddx = 0; ddy = p.Idx < q.Idx ? -1 : 1; dq = 1; }   // aynı noktadaki iki oyuncu zıt yönlere açılır
                                ax += ddx / dq * (minQ - dq); ay += ddy / dq * (minQ - dq);
                            }
                            // hedefler de çakışmasın (ikisi aynı noktaya koşmasın): rakibin hedefine göre yarım ağırlıkla
                            double qtx = Gx(ti, q.TX), qty = Gy(ti, q.TY), tdx = tx - qtx, tdy = ty - qty, dt2 = Math.Sqrt(tdx * tdx + tdy * tdy);
                            if (dt2 < minSp && !q.Gk) { if (dt2 < 0.1) { tdx = 0; tdy = p.Idx < q.Idx ? -1 : 1; dt2 = 1; } ax += tdx / dt2 * (minSp - dt2) * 0.5; ay += tdy / dt2 * (minSp - dt2) * 0.5; }
                            // Hedefte yer paylaşımı yukarıda çözülür. Yolda yalnız aynı yönde koşanlar ayrışır.
                            if (mvl > 6 && !actor)
                            {
                                double ux = mvx / mvl, uy = mvy / mvl;
                                double side = LaneSeparation(p, q, ti == 0 ? ux : -ux, ti == 0 ? uy : -uy);
                                ax -= uy * side; ay += ux * side;
                            }
                        }
                        double al = Math.Sqrt(ax * ax + ay * ay), k = al > 4.5 ? 4.5 / al : 1;
                        tx += ax * k; ty += ay * k;
                    }
                    // Boşa kaçma: hücumda topsuz oyuncunun hedefi bir rakibin 5 m içine düşüyorsa rakipten uzağa (5 − uzaklık, en çok 4 m) açılır — pas alınabilir yerde durur, markajcının dibinde beklemez
                    if (inPoss && !timedRun && !supporting && !dead && p != holder && p != _b.Receiver && p != looseNear && !boxRun)
                    {
                        var no = Nearest(1 - ti, Gx(ti, tx), Gy(ti, ty), 5.0);
                        if (no != null)
                        {
                            double ox = Gx(ti, no.X), oy = Gy(ti, no.Y), dd = Dist(tx, ty, ox, oy), push = Math.Min(4.0, 5.0 - dd);
                            double ux = dd > 0.1 ? (tx - ox) / dd : -1, uy = dd > 0.1 ? (ty - oy) / dd : (p.HY > 34 ? 1 : -1);
                            tx += ux * push; ty = Clamp(ty + uy * push, 2, W - 2);
                        }
                    }
                    // Çullanma yok: presçi olmayan savunmacının hedefi topu tutanın 4 m içine düşüyorsa kale tarafına 4 m'ye çekilir (ikili mücadele presçinin işi; diğerleri pas hatlarını ve alanı tutar)
                    if (!inPoss && !dead && !chasing && holder != null && bx > 30)
                    {
                        double hx0 = Gx(ti, holder.X), hy0 = Gy(ti, holder.Y), dh = Dist(tx, ty, hx0, hy0);
                        if (dh < 4.0) { double ux = dh > 0.1 ? (tx - hx0) / dh : -1, uy = dh > 0.1 ? (ty - hy0) / dh : 0; if (ux > -0.3) { ux = -0.8; uy = Math.Sign(uy == 0 ? 1 : uy) * 0.6; } tx = hx0 + ux * 4.0; ty = hy0 + uy * 4.0; }
                    }
                    // Topu tutanın dibinden koşup geçme yok: presçi olmayan savunmacının yolu topu tutanın 2,2 m yakınından geçiyorsa yolunu 3 m'den geçecek şekilde yana kaydırır (dolanır, üstünden geçmez)
                    if (!inPoss && !dead && (!chasing || p == press2 || p == press3) && holder != null && !p.Gk)   // ikinci presçi de (örtme noktasına giderken) topu tutanın üstünden geçmez
                    {
                        double hx0 = Gx(ti, holder.X), hy0 = Gy(ti, holder.Y), px0 = Gx(ti, p.X), py0 = Gy(ti, p.Y);
                        double mvx = tx - px0, mvy = ty - py0, ml = Math.Sqrt(mvx * mvx + mvy * mvy);
                        if (ml > 1.0)
                        {
                            double tt = Clamp(((hx0 - px0) * mvx + (hy0 - py0) * mvy) / (ml * ml), 0, 1);
                            double cx = px0 + mvx * tt, cy = py0 + mvy * tt, dPath = Dist(hx0, hy0, cx, cy);
                            if (tt > 0.05 && tt < 0.95 && dPath < 2.2)
                            {
                                double nx = cx - hx0, ny = cy - hy0, nl = Math.Sqrt(nx * nx + ny * ny); if (nl < 0.1) { nx = -mvy / ml; ny = mvx / ml; nl = 1; }
                                nx /= nl; ny /= nl;
                                double sideShift = (3.0 - dPath) / Math.Max(0.3, 1 - tt);   // hedef, yol topu tutanın 3 m yanından geçecek kadar kayar
                                // dolanma yanı: topu tutanla kendi kalemiz arasından (g'ye bakan yan) — yol şimdilik öbür yandaysa ve topu tutan en az 3 m ilerideyse hedef karşı yana kayar (taç tarafından dolanmaz)
                                GoalDir(hx0, hy0, out double pgx, out double pgy);
                                if (nx * pgx + ny * pgy < -0.2 && tt * ml > 3.0) { double cross = (3.0 + dPath) / Math.Max(0.3, 1 - tt); if (cross < 8.0) { nx = -nx; ny = -ny; sideShift = cross; } }
                                tx += nx * sideShift; ty += ny * sideShift;
                            }
                        }
                    }
                    // Kendi yarı sahasında ofsayt yok. Hedefteki hata, koşucunun fiziksel hız sınırını değiştirmez.
                    if (inPoss && !dead && p != holder && p != _b.Receiver && p != looseNear && p.Row <= 2)
                        tx = Math.Min(tx, runLimit);
                    if (holdPos) { p.TX = p.X; p.TY = p.Y; continue; }
                    if (!p.Gk) tx = chasing || (dead && p.SpPost && _restart == Restart.Corner) || (dead && _restart == Restart.FreeKick && ti != _restartTeam && _wall.Contains(p)) ? Clamp(tx, 0.3, L - 0.3) : Clamp(tx, 6, 101);   // kornerde direkteki bek kale çizgisinin dibinde durur; baraj kale çizgisine yakın serbest vuruşta da yerinde kurulur
                    // Geçilen savunmacı peşinden gelir (MatchChaseBehind): çalımla / müdahalede geçildiği sürücü topu tutuyorsa ve 10 m içindeyse (geçilme + azim ve yorgunluğa bağlı takip süresince) başka role (markaj, şekil, toparlanma) geçip
                    // sürücünün önüne / etrafından koşmaz — dönüp arkasından kovalar: sürücünün 0,3 sn sonraki yerinin 1,2 m gerisi, 1,0 m kendi yanı (bulunduğu yan; eksendeyse iç yan), sprint. Geçilmiş sayıldığı sürede yavaş döner (hız ×0,45),
                    // sonra yetişirse omuzdan / arkadan müdahale eder (arkadan müdahale faulü ×1,6). Eskiden geçilen savunmacı 1 sn presten çıkarılıp markaj / şekil hedefine gönderiliyor, sürücünün yanından öne koşuyordu.
                    bool following = false;
                    if (_c.MatchChaseBehind > 0 && !inPoss && !dead && holder != null && p.FollowOf == holder && _tm < p.FollowUntil && !p.Gk && Dist(p, holder) < 10.0)
                    {
                        double hvl1 = Math.Sqrt(holder.VX * holder.VX + holder.VY * holder.VY), fux = hvl1 > 0.5 ? holder.VX / hvl1 : (holder.Team == 0 ? 1 : -1), fuy = hvl1 > 0.5 ? holder.VY / hvl1 : 0;
                        double fside = -(p.X - holder.X) * fuy + (p.Y - holder.Y) * fux; if (Math.Abs(fside) < 0.3) fside = (34 - holder.Y) * fux >= 0 ? 1 : -1;
                        double fsg = Math.Sign(fside), fx = holder.X + holder.VX * 0.3 - fux * 1.2 - fuy * fsg * 1.0, fy = holder.Y + holder.VY * 0.3 - fuy * 1.2 + fux * fsg * 1.0;
                        tx = Gx(ti, fx); ty = Gy(ti, fy); p.Sprint = true; p.Chase = true; p.CoverMode = false; p.DbgRole = 10; following = true;
                    }
                    else if (p.FollowOf != null && (_tm >= p.FollowUntil || holder != p.FollowOf)) p.FollowOf = null;
                    // Topu tutanın gövdesinden geçen yol yok (MatchNoPathThrough): koşan sürücünün (2 m/s+) 3 m içinde ARKASINDA kalan savunmacının hedefi onun öbür yanında / önünde kalıyorsa (yol gövde yarıçapının 1,3 m içinden geçer) gövdeye çarpıp teğetten dolanmaz —
                    // kendi yanındaki omuz noktasını hedefler (koşu yönüne göre 1,6 m yanda, 0,3 m geride); top ilerleyince yol açılır, hedef geri gelir. Rol değişimi (presçi → markajcı / toparlanma) sürücünün etrafından dolandırmaz.
                    if (_c.MatchNoPathThrough > 0 && !following && !inPoss && !dead && holder != null && !p.Gk && holder.Team != ti && p != holder)
                    {
                        double gxT = Gx(ti, tx), gyT = Gy(ti, ty), hx0 = holder.X + holder.VX * 0.3, hy0 = holder.Y + holder.VY * 0.3;
                        if (Dist(p.X, p.Y, hx0, hy0) < 3.0)
                        {
                            double sx = gxT - p.X, sy = gyT - p.Y, sl2 = sx * sx + sy * sy;
                            if (sl2 > 0.25)
                            {
                                double tp = ((hx0 - p.X) * sx + (hy0 - p.Y) * sy) / sl2;
                                double hvl0 = Math.Sqrt(holder.VX * holder.VX + holder.VY * holder.VY), ux0 = hvl0 > 0.5 ? holder.VX / hvl0 : (holder.Team == 0 ? 1 : -1), uy0 = hvl0 > 0.5 ? holder.VY / hvl0 : 0;   // sürücünün koşu yönü (duruyorsa hücum yönü)
                                bool behindH = hvl0 > 2.0 && (p.X - holder.X) * ux0 + (p.Y - holder.Y) * uy0 < -0.3;   // yalnız koşan sürücünün arkasında kalan savunmacı (önündeki / yanındaki karşılayan gövde engeliyle kayar — jokey)
                                if (behindH && tp > 0 && tp < 1 && Dist(p.X + sx * tp, p.Y + sy * tp, hx0, hy0) < 1.3)
                                {
                                    double side = -(p.X - holder.X) * uy0 + (p.Y - holder.Y) * ux0; if (Math.Abs(side) < 0.2) side = (34 - holder.Y) * ux0 >= 0 ? 1 : -1;   // savunmacının bulunduğu yan (eksendeyse iç yan)
                                    double sg = Math.Sign(side), ox = holder.X - ux0 * 0.3 - uy0 * sg * 1.6, oy = holder.Y - uy0 * 0.3 + ux0 * sg * 1.6;
                                    tx = Gx(ti, ox); ty = Gy(ti, oy); if (Diag) DbgPathThrough[ti]++;
                                }
                            }
                        }
                    }
                    if (stepUp > 0 && p.Row == 4 && !actor && !following && !p.Pressing && p.DbgRole != 7)
                        tx = Math.Max(tx, Math.Min(backDepth + stepUp, Gx(ti, p.X) + 2));
                    if (depthThreat > 0 && p.Row == 4 && !actor && !following && !p.Pressing && p.DbgRole != 7)
                    {
                        // Yüksek hat daha çok risk alır. Geç okuyan stoperin kademe payı daha azdır.
                        double read = 0.55 * positioning + 0.45 * p.A.Fm(Attr.Anticipation) / 20.0;
                        double coverDepth = backDepth - (1.5 + 3.5 * read) * (1.15 - 0.45 * D.Line);
                        tx -= depthThreat * (0.45 + 0.55 * read) * Clamp(tx - coverDepth, 0, 6);
                    }
                    if (inPoss && !dead && !actor && !timedRun && p != _b.Receiver && p != crossMate &&
                        p.FbRule != 0 && p.FbRulePrev != 0 && !holdPos && !boxRun && !_b.IsShot)
                    {
                        // A switch, a retreat to defend or a live run takes priority over settling.
                        double x = Gx(ti, p.X), y = Gy(ti, p.Y);
                        bool supportingSide = (by - 34) * (p.HY < 34 ? -1 : 1) > 6;
                        if (supportingSide && p.FbRule == 1 && bx > x + 4 && x < runLimit - 1)
                        {
                            double vx = ti == 0 ? p.VX : -p.VX;
                            tx = CheckRunDepth(x, vx, tx, bx, runLimit);
                            if (Math.Abs(ty - y) < 2 && Math.Abs(tx - x) < 3 &&
                                PredictedRoom(opp, p.X, p.Y, 0.6) > 2) ty = y;
                        }
                        if (p.FbRule != 2 && p.FbRule != 3 && p.FbRulePrev == p.FbRule &&
                            Math.Abs(tx - x) < 2 && Math.Abs(ty - y) < 2 && x < runLimit)
                        { tx = x; ty = y; p.Sprint = false; }
                    }
                    p.FbRulePrev = p.FbRule; p.FbRule = 0;
                    // Geri dönüş kararı eski ileri koşuyla karışmasın. Hız ve ivme Move'da korunur.
                    if (!inPoss && !dead && !actor && !following && p.Row <= 1 && (broken || _tm - t.LostAt < 4)
                        && tx < Gx(ti, p.X) && Gx(ti, p.TX) > Gx(ti, p.X)) p.TX = p.X;
                    Target(p, ti, tx, ty, actor || following || timedRun ? 0 : p.React);
                    if (inPoss && !dead && !actor && !timedRun && holder != null)
                        SteadyShape(p, runLimit);
                    if (inPoss && !dead && !actor && !timedRun && !boxRun && !holdPos &&
                        p != crossMate && !_b.IsShot && p.FbRulePrev != 0)
                        SettleFullback(p, _b.Receiver, runLimit);
                }
            }
        }

        private static readonly Dictionary<PS, int> NoSupport = new Dictionary<PS, int>();
        private readonly List<PS> _tackleCand = new List<PS>(11); private readonly List<double> _tackleKey = new List<double>(11);   // Tackles: en yakın iki savunmacı (adım başına yeniden kullanılır)
        private readonly List<(int kind, PS who, bool lofted, double u)> _opts = new List<(int kind, PS who, bool lofted, double u)>(24);   // Decide: seçenekler (karar başına yeniden kullanılır)
        private readonly List<int> _passIdx = new List<int>(16); private readonly List<double> _passKey = new List<double>(16); private bool[] _drop = new bool[32]; private double[] _wBuf = new double[32]; private readonly List<PS> _gkCand = new List<PS>(11); private readonly List<double> _gkKey = new List<double>(11);   // topa sahip değilken destek rolleri: boş (salt okunur, paylaşılır)
        /// <summary>Kararlı ekleme sıralaması (LINQ OrderBy ile aynı sıra: anahtarı eşit olanlar giriş sırasını korur); anahtarlar öğelerle birlikte taşınır. Küçük listeler (≤ 11) için, çöp üretmez.</summary>
        private static void SortByKey<T>(List<T> items, List<double> keys)
        {
            for (int i = 1; i < items.Count; i++)
            {
                var it = items[i]; double k = keys[i]; int j = i - 1;
                while (j >= 0 && keys[j] > k) { items[j + 1] = items[j]; keys[j + 1] = keys[j]; j--; }
                items[j + 1] = it; keys[j + 1] = k;
            }
        }

        private double OffsideLine(int team)
        {
            double first = -1, second = -1;
            foreach (var p in _t[1 - team].Pitch)
            {
                double x = Gx(team, p.X);
                if (x > first) { second = first; first = x; } else if (x > second) second = x;
            }
            return second >= 0 ? second : first >= 0 ? first : L;
        }

        /// <summary>Destekçi kimliği her karede en yakına göre değişmez: top aynı oyuncudayken kısa süre sabit tutulur.</summary>
        // Birim yön ve oyuncu konumları saha koordinatında. Sonuç koşuya dik, işaretli metre.
        private static double LaneSeparation(PS p, PS q, double ux, double uy)
        {
            double dx = q.X - p.X, dy = q.Y - p.Y, d2 = dx * dx + dy * dy;
            if (d2 >= 49) return 0;
            double across = ux * dy - uy * dx;
            if (Math.Abs(across) >= 3) return 0;
            double along = ux * q.VX + uy * q.VY;
            if (along < 1.5 || ux * p.VX + uy * p.VY < 1.5) return 0;
            double alignment = along / Math.Sqrt(q.VX * q.VX + q.VY * q.VY);
            double spread = ux * (q.VY - p.VY) - uy * (q.VX - p.VX);
            if (alignment <= 0.8 || across * spread > 0.3) return 0;
            double side = Math.Abs(across) > 0.15 ? -Math.Sign(across) : (p.Idx < q.Idx ? -1 : 1);
            return side * 2.0 * (1 - Math.Abs(across) / 3) * (1 - d2 / 49) * (alignment - 0.8) / 0.2;
        }

        private bool HasPassRun(PS p) => _tm < p.ReqUntil || _tm < p.RunUntil;

        // Hedefleri farklı olsa bile iki koşucu aynı anda aynı koridora girebilir.
        // İlk başlayan koşu korunur. Farklı zamanlarda kesişen yollar serbesttir.
        private bool CutsAcrossRun(PS p, double x, double y, PS q, double spacing)
        {
            bool request = _tm < q.ReqUntil;
            if (!request && _tm >= q.RunUntil) return false;
            double qx = request ? q.ReqX : q.RunX, qy = request ? q.ReqY : q.RunY;
            if (Dist(x, y, qx, qy) < spacing) return true;
            double horizon = Math.Min(2.0, (request ? q.ReqUntil : q.RunUntil) - _tm);
            double start = Dist(p, q);
            if (start > 2.5 + (p.MaxSpeed + q.MaxSpeed) * horizon) return false;

            (double x, double y) At(PS r, double tx, double ty, double time)
            {
                double dx = tx - r.X, dy = ty - r.Y;
                double len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 0.1) return (r.X, r.Y);
                double tire = Tire(r), accel = RunAcceleration(r, tire);
                double cap = SprintLimit(r, tire, false);
                double v = Clamp((r.VX * dx + r.VY * dy) / len, -cap, cap);
                double fraction = Clamp(RunAdvance(r, v, cap, accel, time) / len, 0, 1);
                return (r.X + dx * fraction, r.Y + dy * fraction);
            }
            for (double at = Dt; at <= horizon; at += Dt)
            {
                var a = At(p, x, y, at);
                var b = At(q, qx, qy, at);
                if (Dist(a.x, a.y, b.x, b.y) < Math.Min(2.5, start)) return true;
            }
            return false;
        }

        // Yalnızca top hâlâ arkadaşındayken değerlendir. Bir adımlık gölge koşuyu bozmaz.
        private void ReviewRun(PS h, PS p, TS opp)
        {
            bool request = _tm < p.ReqUntil;
            double x = request ? p.ReqX : p.RunX, y = request ? p.ReqY : p.RunY;
            var meet = RunPoint(h, p, x, y, Dist(h, p), Math.Min(1.5, FeedDelay(h, x, y)));
            bool blocked = (PredictedRoom(opp, x, y, meet.time) < 2 || LaneOpenTo(h, x, y, opp) < 0.05)
                && (PredictedRoom(opp, meet.x, meet.y, meet.time) < 2 || LaneOpenTo(h, meet.x, meet.y, opp) < 0.05);
            if (blocked && p.BlockedRunAt == _tm - Dt)
            {
                p.ReqUntil = p.RunUntil = -1e9;
                p.BlockedRunAt = -1e9;
                return;
            }
            p.BlockedRunAt = blocked ? _tm : -1e9;
        }

        // Şekil hedefi koşucunun arkasına geçerse önce frenle. Son adımın gerçek
        // Takım koordinatında 1 geri destek, 2 dıştan bindirme, 3 iç koridor.
        // İki stoperin merkezde kalması kanat arkasını tek başına güvenceye almaz.
        // Oyuncunun mevcut görevinden beklenen bağlantı. Rakibin rol listesini okumaz.
        private enum Link { None, Goal, Back, Distributor, Screen, Relay, Maker, Outside, Inside, Runner, Wall }
        private static Link LinkOf(PlayerRole role)
        {
            switch (role)
            {
                case PlayerRole.Goalkeeper: case PlayerRole.SweeperKeeper: return Link.Goal;
                case PlayerRole.CentralDefender: case PlayerRole.Stopper: case PlayerRole.Cover: return Link.Back;
                case PlayerRole.BallPlayingDefender: case PlayerRole.DeepLyingPlaymaker: return Link.Distributor;
                case PlayerRole.Anchor: case PlayerRole.HalfBack: case PlayerRole.InvertedFullBack: return Link.Screen;
                case PlayerRole.CentralMidfielder: case PlayerRole.BoxToBox:
                case PlayerRole.BallWinningMidfielder: return Link.Relay;
                case PlayerRole.AdvancedPlaymaker: case PlayerRole.WidePlaymaker: return Link.Maker;
                case PlayerRole.Winger: case PlayerRole.FullBack: case PlayerRole.WingBack: return Link.Outside;
                case PlayerRole.InvertedWinger: case PlayerRole.InsideForward:
                case PlayerRole.Mezzala: case PlayerRole.AttackingMidfielder: return Link.Inside;
                case PlayerRole.AdvancedForward: case PlayerRole.ShadowStriker:
                case PlayerRole.Poacher: case PlayerRole.PressingForward: return Link.Runner;
                case PlayerRole.TargetForward: case PlayerRole.FalseNine: case PlayerRole.CompleteForward: return Link.Wall;
                default: return Link.None;
            }
        }

        // Boş bir koridora açılma. Mevcut görev hedefinin yalnızca bir kısmını kaydır.
        private static (double x, double y) LinkPosition(PS p, PS h, TS opp, double bx, double by,
            double x, double y, double limit)
        {
            if (h == null || h == p || h.Team != p.Team || p.Job == 0 || h.Job == 0 || bx > 90) return (x, y);
            var role = LinkOf(p.Role);
            var source = LinkOf(h.Role);
            double ax = x, ay = y, side = p.HY < 34 ? -1 : 1;
            double wing = by < 34 ? -1 : 1;
            double width = Math.Abs(by - 34);
            if (source == Link.Goal && bx < 23 && p.Row == 4 && p.Col > 0 && p.Col < 4)
            {
                // Kaleci kısa çıkarken iki stoper açılır. Üçlüde merkezdeki yerini korur.
                if (p.Col == 2) return (x, y);
                ax = bx + (role == Link.Distributor ? 14 : 10);
                ay = 34 + side * (h.Role == PlayerRole.SweeperKeeper ? 19 : 16);
            }
            else if ((source == Link.Back || source == Link.Distributor) && bx < 54 &&
                     (role == Link.Screen || role == Link.Relay || role == Link.Distributor) && p.Row < 4)
            {
                if (p.Role == PlayerRole.HalfBack || Math.Abs(bx - x) > 28) return (x, y);
                // Çapraz çıkış ve önde ikinci bir pas istasyonu.
                ax = bx + (role == Link.Relay ? 19 : 11);
                ay = Clamp(by + (by < 34 ? 10 : -10), 23, 45);
                if (p.Col != 2) ay = 34 + side * (role == Link.Screen ? 12 : 9);
            }
            else if (bx >= 35 && width > 12 && source == Link.Outside && p.Row <= 2 &&
                     (role == Link.Inside || role == Link.Relay || role == Link.Maker) && side == wing)
            {
                ax = bx + (role == Link.Inside && p.Intent >= 0 ? 6 : -7);
                ay = 34 + wing * Clamp(width - 10, 5, 15);
            }
            else if ((source == Link.Inside || source == Link.Screen) && role == Link.Outside &&
                     p.Row < 3 && bx > 35 && (side == wing || width < 8))
            {
                ax = bx + 10 + 3 * p.Intent;
                ay = 34 + side * 27;
            }
            else if ((source == Link.Wall || source == Link.Maker || source == Link.Relay) &&
                     role == Link.Runner && p.Intent >= 0 && bx > 42 && Math.Abs(x - bx) < 23)
            {
                ax = bx + 13;
                ay = 34 + (p.Col == 2 ? -wing : side) * 9;
            }
            else if ((source == Link.Runner || source == Link.Inside) && bx > 48 &&
                     (role == Link.Wall || role == Link.Maker) && Math.Abs(bx - x) < 19)
            {
                ax = bx - 6;
                ay = 34 + (width < 6 ? side * 8 : wing * 4);
            }
            else return (x, y);
            if (p.Intent < 0 && p.Row < 4) ax = Math.Min(x, ax);
            ax = Clamp(ax, 6, limit);
            double read = (p.A.Fm(Attr.Teamwork) + p.A.Fm(Attr.OffTheBall)) / 40.0;
            var d = p.Own.D;
            double blend = (0.36 + 0.52 * read) * RoleWeight(p);
            if (source == Link.Goal || source == Link.Back || source == Link.Distributor)
                blend *= 1.15 - 0.6 * d.Direct;
            else if (role == Link.Runner)
                blend *= Clamp(0.36 + 0.42 * d.Forward + 0.32 * d.Direct + 0.24 * d.Reception, 0.45, 1.1);
            if (role == Link.Outside) ay = 34 + side * (20 + 10 * d.Width);
            double nx = Math.Min(limit, x + blend * Clamp(ax - x, -7, 7));
            double ny = Clamp(y + blend * Clamp(ay - y, -8, 8), 3, W - 3);
            if (Dist(nx, ny, bx, by) < 5 || !FreeChannel(p, h, opp, nx, ny)) return (x, y);
            return (nx, ny);
        }

        // Aynı görevi isteyen iki oyuncudan daha geride olan veya destek veren açı değiştirir.
        // İkisi de hücum görevindeyse ikisi de ileride kalır. Eksik emniyet kendiliğinden oluşmaz.
        private static (double x, double y) SeparateJobs(PS p, PS h, TS opp, double bx, double x, double y, double limit)
        {
            if (p.Job == 0 || h == null || p == h || p.Gk || bx < 24 || bx > 89) return (x, y);
            var job = LinkOf(p.Role);
            PS other = null;
            double gap = 10, ox = 0, oy = 0;
            foreach (var q in p.Own.Pitch)
            {
                if (q == p || q.Gk || q == h || q.Job == 0 || Math.Abs(p.Row - q.Row) > 3) continue;
                double qx = Gx(p.Team, q.X + 0.8 * q.VX), qy = Gy(p.Team, q.Y + 0.8 * q.VY);
                if (Math.Abs(x - qx) > gap || Math.Abs(y - qy) > 7) continue;
                double d = Dist(x, y, qx, qy);
                if (d >= gap) continue;
                var role = LinkOf(q.Role);
                if (job != role && !(job == Link.Screen && role == Link.Distributor) &&
                    !(job == Link.Relay && (role == Link.Inside || role == Link.Screen)) &&
                    !(job == Link.Inside && (role == Link.Runner || role == Link.Outside))) continue;
                if (job == role && (p.Intent > q.Intent || p.Intent == q.Intent &&
                    (p.Row < q.Row || p.Row == q.Row && p.P.Id < q.P.Id))) continue;
                other = q; gap = d; ox = qx; oy = qy;
            }
            if (other == null) return (x, y);
            double sign = p.HY < other.HY ? -1 : p.HY > other.HY ? 1 : (oy > 34 ? -1 : 1);
            double ax = x, ay = y;
            if (job == Link.Outside)
            {
                // Çizgi doluysa bek içten destekler, iki hücum görevi geri pas istasyonunu garanti etmez.
                ay = oy + (oy > 34 ? -9 : 9);
                ax = ox - (p.Intent > 0 ? 3 : 9);
            }
            else if (job == Link.Inside || job == Link.Runner || job == Link.Wall)
            {
                ay = oy + sign * 10;
                ax = ox + (p.Intent > 0 ? 2 : -5);
            }
            else
            {
                ay = oy + sign * (job == Link.Back ? 13 : 9);
                ax = job == Link.Back ? x : ox - (p.Intent < 0 ? 7 : 4);
            }
            double read = (p.A.Fm(Attr.Decisions) + p.A.Fm(Attr.Teamwork) + p.A.Fm(Attr.Anticipation)) / 60.0;
            double w = (0.22 + 0.74 * read) * RoleWeight(p) * Clamp((10 - gap) / 5, 0, 1);
            double nx = Math.Min(limit, x + Clamp(ax - x, -8, p.Intent < 0 ? 0 : 5) * w);
            double ny = Clamp(y + Clamp(ay - y, -10, 10) * w, 3, W - 3);
            if (Dist(nx, ny, ox, oy) <= gap || Dist(nx, ny, Gx(p.Team, h.X), Gy(p.Team, h.Y)) < 5 ||
                !FreeChannel(p, other, opp, nx, ny)) return (x, y);
            return (nx, ny);
        }

        private bool ClosesOutlet(PS p, PS holder, TS opp, double x, double y, double nx, double ny)
        {
            int team = p.Team;
            double gx = Gx(team, x), gy = Gy(team, y);
            if (Dist(holder.X, holder.Y, gx, gy) > 24 || PredictedRoom(opp, gx, gy, 0.5) < 2.5) return false;
            return LaneOpenTo(holder, Gx(team, nx), Gy(team, ny), opp) < 0.10 &&
                LaneOpenTo(holder, gx, gy, opp) > 0.35;
        }

        // Bindirmenin arkasında kaç rakibin gerçekten boşta kalacağını değerlendir.
        private static bool SpareDefender(PS p, TS opp, double bx)
        {
            int spare = 0;
            foreach (var q in p.Own.Pitch)
                if (q != p && !q.Gk && Gx(p.Team, q.X + q.VX) < bx - 5 && Math.Abs(q.Y - 34) < 21) spare++;
            foreach (var r in opp.Pitch)
                if (!r.Gk && Gx(p.Team, r.X + r.VX) < bx - 5 && Math.Abs(r.Y - 34) < 24) spare--;
            return spare > 0;
        }

        // Rolün yönünü koru. Takımın fiilen uyguladığı pas, risk ve genişlik
        // tercihleri koşunun boyunu belirler. Stil ve mentalite zaten D içinde.
        private static (double x, double y) PlannedOffset(PS p, bool possession, double bx)
        {
            var move = RoleOffset(p, possession, bx);
            if (p.Job == 0) return move;
            var d = p.Own.D;
            var role = LinkOf(p.Role);
            if (!possession)
            {
                if (p.Role == PlayerRole.Stopper || p.Role == PlayerRole.BallWinningMidfielder)
                    move.x *= Clamp(0.50 + 0.55 * d.Press + 0.38 * d.Line, 0.55, 1.25);
                return move;
            }
            if (move.x > 0)
            {
                double advance = 0.45 * d.Forward + 0.25 * d.Risk + 0.18 * d.Tempo + 0.12 * d.Reception;
                if (role == Link.Runner) advance += 0.28 * (d.Direct - 0.5);
                if (role == Link.Inside) advance += 0.16 * (0.5 - d.Patience);
                move.x *= Clamp(0.46 + advance, 0.55, 1.32);
            }
            if (role == Link.Outside)
                move.y *= Clamp(0.54 + 0.85 * d.Width + 0.15 * d.FocusWide, 0.45, 1.35);
            if (role == Link.Maker || role == Link.Wall || role == Link.Distributor)
                if (move.x < 0) move.x *= 1.16 - 0.32 * d.Direct;
            return move;
        }

        private static double PressCommitment(PS p)
        {
            double bias = PressPriority(p);
            if (bias <= 0) return bias;
            var d = p.Own.D;
            // Tek başına önden baskı yapan oyuncu ile arkasındaki blok arasındaki boşluk.
            double nearest = 22;
            if (p.Row <= 1)
                foreach (var q in p.Own.Pitch)
                    if (q != p && !q.Gk && q.Row <= 3 && Gx(p.Team, q.X) <= Gx(p.Team, p.X))
                        nearest = Math.Min(nearest, Dist(p, q));
            double help = p.Row <= 1 ? Clamp((22 - nearest) / 12, 0, 1) : 1;
            return bias * Clamp(0.24 + 0.55 * d.Press + 0.20 * d.CounterPress + 0.34 * help, 0.32, 1.2);
        }

        private static bool Playmaker(PS p) => p.Role == PlayerRole.AdvancedPlaymaker ||
            p.Role == PlayerRole.DeepLyingPlaymaker || p.Role == PlayerRole.WidePlaymaker;

        // Only use a channel which is free now and at the first step of the run.
        private static bool FreeChannel(PS p, PS partner, TS opp, double x, double y)
        {
            double gx = Gx(p.Team, x), gy = Gy(p.Team, y);
            if (PredictedRoom(opp, gx, gy, 0.75) < 2.6) return false;
            foreach (var mate in p.Own.Pitch)
                if (mate != p && mate != partner && !mate.Gk &&
                    Dist(gx, gy, mate.X + 0.7 * mate.VX, mate.Y + 0.7 * mate.VY) < 5) return false;
            return true;
        }

        // Team-space targets, recomputed from this possession only. Never reserve a lane across turnovers.
        private bool PartnerMove(PS p, PS holder, TS opp, double bx, double by, double limit,
            ref double x, ref double y)
        {
            if (p.Job == 0 || p == holder || p == _b.Receiver || HasPassRun(p) || _b.IsShot ||
                _b.IsCross || _restart != Restart.None) return false;
            int ti = p.Team;
            double px = Gx(ti, p.X), py = Gy(ti, p.Y);
            double read = (p.A.Fm(Attr.OffTheBall) + p.A.Fm(Attr.Anticipation)) / 40.0;
            if (p.Role == PlayerRole.Poacher)
            {
                // Approach the expected knock-down while the ball travels. Do not contest the
                // same header. A controlled lay-off allows a second run beyond the target man.
                bool flight = _b.State == BallState.Flight && _b.Lofted;
                var target = flight ? _b.Receiver : holder;
                if (target == null || target.Team != ti || target.Role != PlayerRole.TargetForward) return false;
                double tx = Gx(ti, flight ? _b.FX1 : target.X), ty = Gy(ti, flight ? _b.FY1 : target.Y);
                if (tx < 45 || tx > 94 || Math.Abs(tx - px) > 25 || Math.Abs(ty - py) > 23) return false;
                double lane = py < ty || py == ty && p.Col < 2 ? -1 : 1;
                double run = Math.Min(limit, tx + (flight ? 1 + 3 * read : 5 + 5 * read));
                for (int j = 0; j < 2; j++)
                {
                    double ay = Clamp(ty + lane * (j == 0 ? 6 : -6), 6, W - 6);
                    if (Math.Abs(ay - ty) < 4 || Math.Abs(ay - py) > 18 || !FreeChannel(p, target, opp, run, ay)) continue;
                    x = run; y = ay; return true;
                }
                return false;
            }
            if (holder == null || holder.Gk || bx < 36 || bx > 83) return false;
            if (Playmaker(p))
            {
                // Keep the nearest playmaker available. The second one offers a different angle.
                foreach (var q in p.Own.Pitch)
                {
                    if (q == p || q == holder || !Playmaker(q) || Dist(p, q) > 15) continue;
                    double d = Dist(p, holder), other = Dist(q, holder);
                    if (d < other || d == other && p.P.Id < q.P.Id) continue;
                    double qx = Gx(ti, q.X), qy = Gy(ti, q.Y);
                    if (Dist(qx, qy, x, y) > 10) continue;
                    double lane = py < qy || py == qy && p.Col < 2 ? -1 : 1;
                    double ay = Clamp(qy + 10 * lane, 6, W - 6);
                    double ax = Clamp(qx + (p.Intent < 0 || p.Row > q.Row ? -6 : 6), 22, limit);
                    if (Dist(ax, ay, qx, qy) < 8 || Dist(ax, ay, bx, by) < 5 || !FreeChannel(p, q, opp, ax, ay)) continue;
                    x = ax; y = ay; return true;
                }
                return false;
            }
            bool dropping = p.Role == PlayerRole.FalseNine;
            if (!dropping && p.Role != PlayerRole.ShadowStriker) return false;
            foreach (var q in p.Own.Pitch)
            {
                if (q.Role != (dropping ? PlayerRole.ShadowStriker : PlayerRole.FalseNine)) continue;
                double qx = Gx(ti, q.X), qy = Gy(ti, q.Y);
                if (Math.Abs(px - qx) > 26 || Math.Abs(py - qy) > 23) continue;
                double lane = by < 34 ? -1 : 1;
                double ax, ay;
                if (dropping)
                {
                    if (q == holder || limit < bx + 8) continue;
                    ax = Math.Min(limit - 6, bx + 5 + 3 * read);
                    ay = 34 + 6 * lane;
                    if (Dist(ax, ay, qx, qy) < 5 || Dist(ax, ay, bx, by) < 5) continue;
                }
                else
                {
                    if (q != holder && (qx > limit - 4 || Math.Abs(qx - bx) > 16)) continue;
                    ax = Math.Min(limit, qx + 7 + 7 * read);
                    ay = 34 + (qy < 34 ? 4 : -4);
                    if (ax < qx + 4 || ax < px - 2) continue;
                }
                if (!FreeChannel(p, q, opp, ax, ay)) continue;
                x = ax; y = ay; return true;
            }
            return false;
        }

        private static bool ProtectStopper(PS cover, PS press, double x, double y) =>
            press != null && press.Role == PlayerRole.Stopper && cover.Role == PlayerRole.Cover &&
            Dist(cover.X, cover.Y, x, y) > 4 && Gx(cover.Team, x) > 13;

        private static (double x, double y) CoverChannel(PS cover, PS press, double x, double y)
        {
            double read = (cover.A.Fm(Attr.Positioning) + cover.A.Fm(Attr.Anticipation)) / 40.0;
            double channel = 34 + 0.55 * (Gy(cover.Team, press.Y) - 34);
            double depth = Gx(cover.Team, press.X) - 3 - read;
            return (x + Clamp(depth - x, -3, 0), y + Clamp(channel - y, -6, 6) * (0.45 + 0.55 * read));
        }

        // A genuine two-centre-back base and two advancing full-backs are required.
        // If a midfielder receives the ball or one wing-back stays behind, do not pull him away.
        private static PS DroppingPivot(TS t, PS holder, PS receiver)
        {
            int backs = 0;
            bool left = false, right = false;
            PS pivot = null;
            foreach (var q in t.Pitch)
            {
                if (q.Gk || q.Row < 3) continue;
                if (q.Role == PlayerRole.HalfBack && q != holder && q != receiver && q.Col == 2) pivot = q;
                if (q.Row == 4 && q.Col > 0 && q.Col < 4) backs++;
                if (q.Intent > 0 || q.Role == PlayerRole.WingBack && q.Intent == 0)
                { left |= q.Col == 0; right |= q.Col == 4; }
            }
            return backs == 2 && left && right ? pivot : null;
        }

        private static (double x, double y) SplitBacks(PS p, PS pivot, double line, double by,
            double currentX, double currentY)
        {
            double centre = 34 + Clamp((by - 34) * 0.16, -4, 4);
            double read = RoleWeight(pivot);
            if (p == pivot)
                return (line + 1 + (1 - read) * 3, centre);
            double distance = Math.Abs(Gx(p.Team, pivot.X) - line);
            double width = 4 * read * Clamp((15 - distance) / 10, 0, 1);
            return (currentX, Clamp(currentY + Math.Sign(p.HY - 34) * width, 14, W - 14));
        }

        private static bool InsidePartner(PS p, PS holder)
        {
            if ((p.Role != PlayerRole.WingBack && p.Role != PlayerRole.FullBack) || p.Intent < 0) return false;
            if (holder.Col != p.Col || holder.Row > 2) return false;
            return holder.Role == PlayerRole.InsideForward || holder.Role == PlayerRole.InvertedWinger;
        }

        private static double CheckRunDepth(double x, double vx, double requested, double ball, double limit)
        {
            // Brake instead of immediately turning back on a short lay-off.
            if (Math.Abs(requested - x) < 5 && (requested - x) * vx < -0.2)
                return Math.Min(x, limit);
            return Math.Min(limit, ball - x > 18 ? Math.Max(requested, ball - 15) : requested);
        }

        // The rest defence moves with possession, but cannot advance through a free outlet.
        private static double SecurityLine(TS t, TS opp, double ball)
        {
            double line = Clamp(ball - 29 + 4 * (t.D.Forward - 0.5), 30, 48 + 10 * t.D.Line);
            foreach (var rival in opp.Pitch)
            {
                if (rival.Gk || Math.Abs(rival.Y - 34) > 23) continue;
                double x = Gx(t.Index, rival.X + 0.5 * rival.VX);
                if (x < 30 || x > line + 4) continue;
                line = Math.Min(line, Math.Max(L / 2 - 6, x - 2));
            }
            return line;
        }

        private static (double x, double y) BehindAttack(PS p, double line, double bx, double by)
        {
            double half = p.HY < 34 ? -1 : 1;
            double lean = Clamp((by - 34) * 0.28, -6, 6);
            double reading = (p.A.Fm(Attr.Positioning) + p.A.Fm(Attr.Anticipation)) / 40.0;
            double width = p.HY - 34;
            if (p.Col == 0 || p.Col == 4)
            {
                // Far full-back narrows towards the unprotected shoulder of his centre-back.
                double depth = 5 + 4 * p.Own.D.Forward + 4 * p.Intent * RoleWeight(p);
                double reach = p.Role == PlayerRole.InvertedFullBack ? 11 : 16 + 3 * p.Own.D.Width;
                return (Math.Min(bx - 9, line + depth), 34 + half * reach + lean * 0.35);
            }
            if (p.Row == 4)
            {
                double across = width * (0.78 + 0.18 * p.Own.D.Width) + lean * (0.55 + 0.45 * reading);
                return (line + (width * lean > 0 ? 0.8 : -0.8), 34 + across);
            }
            // Screen central counters and collect clearances one line above the centre-backs.
            double space = 9 + 5 * p.Own.D.Forward + 2 * reading;
            return (Math.Min(bx - 10, line + space), 34 + width * 0.67 + lean);
        }

        private static (double x, double y) WeakWing(PS p, double bx, double by, double limit)
        {
            double side = p.HY < 34 ? -1 : 1;
            double read = (p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.OffTheBall)) / 40.0;
            // Hold the switch until the ball is in crossing range. An inside forward goes earlier.
            double start = 72 + (p.Row == 2 ? 4 : 0) + (p.Role == PlayerRole.Winger ? 4 :
                p.Role == PlayerRole.InsideForward ? -5 : 0) - 3 * p.Intent * RoleWeight(p);
            double arrive = Clamp((bx - start + 4 * read) / 11, 0, 1) * Clamp((Math.Abs(by - 34) - 10) / 7, 0, 1);
            double wide = 15 + 9 * p.Own.D.Width;
            return (Math.Min(limit, Math.Min(84, bx + 5) + 10 * arrive),
                34 + side * (wide + (8 - wide) * arrive));
        }

        // The ball can outrun its support. Close a real gap using the player's own running
        // model. Ramp down over the last few metres instead of sprinting up to the ball.
        private static double SupportUrgency(PS p, double ballX, double ballY, double forward)
        {
            if (p.Row < 3 || forward <= 3 || ballX <= 35) return 0;
            double progress = Clamp((ballX - 35) / 22, 0, 1);
            double gap = Clamp((forward - 3) / 10, 0, 1);
            double work = (p.A.Fm(Attr.WorkRate) + p.A.Fm(Attr.Teamwork)) / 40.0;
            if (p.Col != 0 && p.Col != 4)
                return progress * gap * (p.Row == 3 ? 0.60 : 0.43) * (0.80 + 0.20 * work);
            double side = (ballY - 34) * (p.Col == 0 ? -1 : 1);
            double near = Clamp((side + 9) / 15, 0, 1);
            if (p.Intent < 0) near *= 0.8;
            double duty = p.Intent * RoleWeight(p);
            return progress * gap * near * Clamp(0.64 + 0.30 * work + 0.14 * duty - 0.22 * Tire(p), 0.25, 1);
        }

        // Offer a diagonal return pass. Do not displace the ball carrier or occupy a marked lane.
        private (double x, double y) BackPassOutlet(PS p, PS h, TS opp, double limit, double side,
            double hx, double hy, bool exposed)
        {
            double depth = 9 - 2 * p.Intent * RoleWeight(p) + (exposed ? 4 : 0);
            double offset = p.HolderOut || p.Role == PlayerRole.InvertedFullBack ? -8 : 7;
            double bx = Math.Min(limit, hx - depth), by = Clamp(hy + side * offset, 4, W - 4);
            double best = double.NegativeInfinity;
            for (int i = 0; i < 4; i++)
            {
                double x = Math.Min(limit, hx - depth - (i >= 2 ? 4 : 0));
                double y = Clamp(hy + side * (i % 2 == 0 ? offset : -offset), 4, W - 4);
                if (Math.Abs(y - hy) < 3) continue;
                double gx = Gx(p.Team, x), gy = Gy(p.Team, y);
                bool taken = false;
                foreach (var mate in p.Own.Pitch)
                    if (mate != h && mate != p && !mate.Gk && Dist(mate.X + mate.VX * 0.5, mate.Y + mate.VY * 0.5, gx, gy) < 5)
                    { taken = true; break; }
                if (taken) continue;
                double space = Clamp(PredictedRoom(opp, gx, gy, 0.7) / 6, 0, 1);
                double score = LaneOpenTo(h, gx, gy, opp) + 0.45 * space - 0.012 * Dist(p.TX, p.TY, gx, gy)
                    - 0.09 * (i % 2) - (i >= 2 ? 0.10 : 0);
                if (score > best) { best = score; bx = x; by = y; }
            }
            return (bx, by);
        }

        private bool FlankExposed(PS p, TS opp, double px, double hx, double side)
        {
            int team = p.Team;
            foreach (var q in opp.Pitch)
            {
                if (q.Gk || (Gy(team, q.Y) - 34) * side < 14) continue;
                double x = Gx(team, q.X);
                if (x < Math.Max(px - 13, hx - 27) || x > hx - 2) continue;
                bool covered = false;
                foreach (var back in p.Own.Pitch)
                {
                    if (back == p || back.Gk || Gx(team, back.X) > x + 1) continue;
                    if (Dist(back.X + 0.7 * back.VX, back.Y + 0.7 * back.VY,
                             q.X + 0.7 * q.VX, q.Y + 0.7 * q.VY) > 11) continue;
                    covered = true;
                    break;
                }
                if (!covered) return true;
            }
            return false;
        }

        private (int rule, double x, double y) FullbackRoute(PS p, PS h, TS opp, double limit)
        {
            int team = p.Team;
            bool left = p.HY < 34;
            double hx = Gx(team, h.X), hy = Gy(team, h.Y), width = Math.Abs(hy - 34);
            bool cutsInside = InsidePartner(p, h);
            if (h.Gk || h.Row > 2 || hx < 48 || (hy < 34) != left || width < (cutsInside ? 6 : 11)) return (0, 0, 0);
            if (width > 20) p.HolderOut = true;
            else if (width < 15) p.HolderOut = false;
            var d = p.Own.D;
            double side = left ? -1 : 1, x = Math.Min(94, Math.Min(limit, hx + 5 + 6 * d.Forward));
            double px = Gx(team, p.X);
            int cover = 0;
            foreach (var q in p.Own.Pitch)
                if (q != p && !q.Gk && q.Row >= 2 && Gx(team, q.X) < hx - 4 && Math.Abs(q.Y - 34) < 23) cover++;
            double timing = (p.A.Fm(Attr.Teamwork) + p.A.Fm(Attr.OffTheBall) + p.A.Fm(Attr.Decisions)) / 60.0;
            double intent = d.Forward + 0.20 * (timing - 0.5) - 0.20 * Tire(p)
                + RoleWeight(p) * (0.35 * p.Intent + (p.Role == PlayerRole.WingBack ? 0.16 : 0));
            double best = 0, by = 0;
            int rule = 0;
            bool exposed = cover < 2 || FlankExposed(p, opp, px, hx, side);
            if (!exposed && p.Job != 0 && !SpareDefender(p, opp, hx))
            {
                // Hücum görevli bek riski alabilir. Diğer görevler geride pas açısı sunar.
                if (p.Intent <= 0) exposed = true;
                else intent -= 0.17 * timing;
            }
            // Do not abandon a clear run solely because a fast switch started it a few metres late.
            if (p.Job != 0)
                intent += 0.18 * (d.Width - 0.5) + 0.12 * (d.Tempo - 0.5) + 0.12 * (d.Risk - 0.5);
            if (cutsInside && width < 18) intent += 0.14 * RoleWeight(p);
            double reach = 16 + 7 * Clamp((intent - 0.43) * 2, 0, 1) * timing;
            if (!exposed && intent >= 0.43 && x >= hx + 3 && px >= hx - reach && px < hx + 12)
            {
                for (int k = 2; k <= 3; k++)
                {
                    bool outer = k == 2;
                    // Kanadı tek başına kullanan oyuncu, çizgiyi bir takım arkadaşı tutmuyorsa içeri girmez.
                    if (outer && p.Role == PlayerRole.InvertedFullBack) continue;
                    if (!outer && p.LoneWide && !p.HolderOut) continue;
                    double y = outer ? 34 + side * (26 + 5 * d.Width) : hy - side * 9;
                    if (Math.Abs(hy - y) < 5 || (outer && (y - hy) * side < 5)) continue;
                    double gx = Gx(team, x), gy = Gy(team, y);
                    double open = LaneOpenTo(h, gx, gy, opp, 3);
                    if (open < 0.18 || PredictedRoom(opp, gx, gy, 0.9) < 3) continue;
                    bool crowded = false;
                    foreach (var q in p.Own.Pitch)
                        if (q != p && q != h && Dist(gx, gy, q.X + q.VX * 0.75, q.Y + q.VY * 0.75) < 5)
                        { crowded = true; break; }
                    if (crowded) continue;
                    double score = open + (outer != p.HolderOut ? 0.55 : 0)
                        + (outer && cutsInside ? 0.40 * RoleWeight(p) : 0)
                        + (p.FbRulePrev == k ? 0.20 : 0) - 0.02 * Dist(p.X, p.Y, gx, gy)
                        + 0.45 * VacatedSpace(h, p, gx, gy);
                    if (score > best) { rule = k; best = score; by = y; }
                }
            }
            if (rule != 0) return (rule, x, by);
            // Hat boş değilse veya arkada yeterli oyuncu yoksa çapraz geri pası koru.
            var outlet = BackPassOutlet(p, h, opp, limit, side, hx, hy, exposed);
            return (1, outlet.x, outlet.y);
        }

        // Geç koşu: pas bağlantısı ve merkez emniyeti dışında en fazla bir orta saha çıkar.
        // Kanat hücumunda bir merkez oyuncusu geriye pas açısı sunar. Emniyet oyuncusu yerinde kalır.
        private (PS player, double x, double y) CutbackSupport(PS h, TS opp, Dictionary<PS, int> support,
            double bx, double by, double line)
        {
            int team = h.Team;
            double x = Math.Min(Clamp(bx - 4, 81, 86), Math.Max(bx, line) - 0.8);
            if (x < 77) return default;
            double side = by < 34 ? -1 : 1;
            PS chosen = null;
            double best = double.NegativeInfinity, bestY = 0;
            foreach (var p in h.Own.Pitch)
            {
                if (p.Row != 2 || p.Col == 0 || p.Col == 4 || p.Gk || p == h || HasPassRun(p)
                    || support.TryGetValue(p, out int role) && role == 0 || Gx(team, p.X) < x - 24) continue;
                double read = (p.A.Fm(Attr.OffTheBall) + p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.Teamwork)) / 60.0;
                for (int i = 0; i < 3; i++)
                {
                    double y = 34 + side * (i == 0 ? 5 : i == 1 ? 0 : 9);
                    double gx = Gx(team, x), gy = Gy(team, y), gap = Dist(p.X, p.Y, gx, gy);
                    if (gap > 25 || PredictedRoom(opp, gx, gy, 0.8) < 1.8) continue;
                    bool taken = false;
                    foreach (var q in h.Own.Pitch)
                        if (q != p && q != h && (Dist(q.X + q.VX * 0.7, q.Y + q.VY * 0.7, gx, gy) < 4
                            || CutsAcrossRun(p, gx, gy, q, 5))) { taken = true; break; }
                    if (taken) continue;
                    double open = LaneOpenTo(h, gx, gy, opp, 2.5);
                    double score = open + read - 0.05 * gap - 0.4 * Tire(p) - 0.16 * i;
                    // Kapalı pas yolunu cezalandır, ancak destek oyuncusu yol açılmadan da yerini alabilir.
                    if (score > best) { best = score; chosen = p; bestY = y; }
                }
            }
            return (chosen, x, bestY);
        }

        private (double x, double y) BoxLane(PS p, PS h, TS opp, double x, double y)
        {
            int team = h.Team;
            double best = double.NegativeInfinity, bx = x, by = y;
            for (int k = 0; k < 3; k++)
            {
                // Markajdan sıyrılmak için önce yan boşluğu kullan, her seferinde geriye kaçma.
                double cx = x;
                double cy = k == 0 ? y : y + (k == 1 ? -3.0 : 3.0);
                double gx = Gx(team, cx), gy = Gy(team, cy);
                double room = PredictedRoom(opp, gx, gy, 0.85);
                bool taken = false;
                foreach (var q in h.Own.Pitch)
                    if (q != p && q != h && (Dist(q.X + q.VX * 0.6, q.Y + q.VY * 0.6, gx, gy) < 3.5
                        || CutsAcrossRun(p, gx, gy, q, 4))) { taken = true; break; }
                if (k == 0 && !taken && room >= 2.5) break;
                double read = (p.A.Fm(Attr.OffTheBall) + p.A.Fm(Attr.Anticipation)) / 40.0;
                double score = Math.Min(4, room) * (0.5 + read) - (taken ? 4 : 0) - (k == 0 ? 0 : 0.8);
                if (score > best) { best = score; bx = cx; by = cy; }
            }
            return (bx, by);
        }

        // Rakibin markaj kararı bağımsızdır. Sadece koşu çiftinin niyetini belirle.
        private (PS pull, PS arrive) BoxRotation(PS h, TS opp, Dictionary<PS, int> support, double by, double line)
        {
            int team = h.Team;
            double limit = Math.Max(line, Gx(team, h.X)) - 0.8;
            if (limit < 85) return default;
            double side = by > 34 ? 1 : -1;
            double outX = Gx(team, 85), outY = Gy(team, 34 - side * 7);
            double inX = Gx(team, Math.Min(91, limit)), inY = Gy(team, Math.Abs(by - 34) > 14 ? 34 + side * 3 : 34);
            PS striker = null, runner = null;
            foreach (var q in h.Own.Pitch)
                if (q.Row == 0 && q.Col == 2 && q != h && !q.Gk && !HasPassRun(q)
                    && Gx(team, q.X) >= 78 && Math.Abs(q.Y - 34) <= 8)
                { striker = q; break; }
            if (striker == null || NearestOutfield(opp.Index, striker.X, striker.Y, 3.0) == null
                || PredictedRoom(opp, outX, outY, 0.8) < 2.5 || PredictedRoom(opp, inX, inY, 0.8) < 2.0)
                return default;
            double best = double.NegativeInfinity;
            foreach (var q in h.Own.Pitch)
            {
                if (q == h || q == striker || q.Gk) continue;
                if (Dist(q.X, q.Y, outX, outY) < 4) return default;
                if (q.Row < 1 || q.Row > 2 || q.Col == 0 || q.Col == 4 || HasPassRun(q)
                    || q.Row == 2 && h.Own.D.Forward < 0.5 || support.TryGetValue(q, out int role) && role == 0
                    || Gx(team, q.X) <= 68 || Gx(team, q.X) >= Gx(team, striker.X) || Dist(q.X, q.Y, inX, inY) > 21
                    || NearestOutfield(opp.Index, q.X, q.Y, 2) != null) continue;
                double read = striker.A.Fm(Attr.Teamwork) + q.A.Fm(Attr.OffTheBall);
                if (read < 21) continue;
                double score = read + 0.5 * q.A.Fm(Attr.Anticipation) - 0.45 * Dist(q.X, q.Y, inX, inY) - 4 * Tire(q);
                if (score > best) { runner = q; best = score; }
            }
            return runner == null ? default : (striker, runner);
        }

        // İlk dalga savunmayı geriye götürünce, yaydaki destek ve emniyet yerinde kalır.
        private (PS player, double x, double y) LateBoxRun(PS h, TS opp, Dictionary<PS, int> support, PS edge, double limit)
        {
            int team = h.Team;
            double x = Math.Min(91, limit), gx = Gx(team, x);
            if (x < 89.5) return default;
            int inside = 0, cover = 0;
            foreach (var q in h.Own.Pitch)
            {
                if (q == h || q.Gk || q == edge) continue;
                double px = Gx(team, q.X);
                if (px >= L - 16.5 && Math.Abs(q.Y - 34) <= 20.16) inside++;
                if (q.Row >= 3 && px < 77 && Math.Abs(q.Y - 34) < 22) cover++;
            }
            if (inside == 0 || inside > 3 || cover < 2) return default;
            PS chosen = null;
            double best = 0.45, bestY = 0;
            foreach (var p in h.Own.Pitch)
            {
                if (p == h || p == edge || p.Row != 2 || p.Col == 0 || p.Col == 4 || HasPassRun(p)
                    || support.TryGetValue(p, out int role) && role == 0) continue;
                bool entered = Gx(team, p.X) >= L - 16.5 && Math.Abs(p.Y - 34) <= 20.16;
                if (entered ? inside < 2 || p.RawTX2 < 89.5 || Gx(team, p.X) > x + 1 : inside >= 3) continue;
                double read = (p.A.Fm(Attr.OffTheBall) + p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.Decisions)) / 60.0;
                for (int i = -1; i <= 1; i++)
                {
                    double y = 34 + i * 5, gy = Gy(team, y), travel = Dist(p.X, p.Y, gx, gy);
                    if (travel > 11 + 7 * read || PredictedRoom(opp, gx, gy, 1) < 3) continue;
                    double open = LaneOpenTo(h, gx, gy, opp, 2.5);
                    if (open < 0.2) continue;
                    bool taken = false;
                    foreach (var q in h.Own.Pitch)
                        if (q != p && q != h && (Dist(q.X + 0.7 * q.VX, q.Y + 0.7 * q.VY, gx, gy) < 4
                            || CutsAcrossRun(p, gx, gy, q, 4))) { taken = true; break; }
                    if (taken) continue;
                    double score = open + read + p.Prep.Run * open * read - 0.042 * travel - 0.45 * Tire(p) - Math.Abs(i) * 0.12;
                    if (score > best) { best = score; chosen = p; bestY = y; }
                }
            }
            return (chosen, x, bestY);
        }

        private PS LateMidfielder(PS h, TS opp, Dictionary<PS, int> support, double line)
        {
            int team = h.Team;
            double hx = Gx(team, h.X), x = Math.Min(hx + 6 + 8 * h.Own.D.Forward, Math.Min(line - 1, 84));
            if (x < hx + 3) return null;
            PS chosen = null;
            double best = 1.45 - 0.6 * h.Own.D.Forward;
            foreach (var p in h.Own.Pitch)
            {
                if (p == h || p.Row != 2 || p.Col == 0 || p.Col == 4 || support.ContainsKey(p) || HasPassRun(p)) continue;
                double gx = Gx(team, x), gap = x - Gx(team, p.X);
                if (gap < 0 || gap > 22 || PredictedRoom(opp, gx, p.Y, 1) < 3) continue;
                double open = LaneOpenTo(h, gx, p.Y, opp, 2.5);
                if (open < 0.15) continue;
                double space = VacatedSpace(h, p, gx, p.Y);
                double quality = (p.A.Fm(Attr.Teamwork) + p.A.Fm(Attr.OffTheBall) + p.A.Fm(Attr.Anticipation)) / 60.0;
                double speed = team == 0 ? p.VX : -p.VX;
                double value = open + quality + space - 0.55 * Tire(p) + 0.07 * speed - 0.02 * gap;
                if (value > best) { best = value; chosen = p; }
            }
            return chosen;
        }

        // A pası verince B'nin dönüş pası için açık bir koridor varsa koşar.
        private void OneTwo(PS first, PS link)
        {
            int team = first.Team;
            double hx = Gx(team, first.X), hy = Gy(team, first.Y);
            double mx = Gx(team, link.X), my = Gy(team, link.Y);
            if (first.Gk || link.Gk || hx <= _c.MatchOneTwoFrom || mx <= hx - 3 ||
                (hx <= 60 && first.Row > 2 && first.Col != 0 && first.Col != 4)) return;
            double line = Math.Max(L / 2, Math.Max(mx, OffsideLine(team))) - 0.8;
            double x = Math.Min(Math.Min(line, 100), Math.Max(hx + 9, mx + _c.MatchOneTwoBeyond));
            if (x < hx + 4 || x - hx > 20) return;
            double best = 0, y = hy;
            var opp = _t[1 - team];
            for (int k = -1; k <= 1; k++)
            {
                double cy = hy + 5 * k;
                if (Math.Abs(cy - my) < 4 || cy < 3 || cy > W - 3) continue;
                double gx = Gx(team, x), gy = Gy(team, cy);
                double open = LaneOpenTo(link, gx, gy, opp, 3);
                if (open < 0.10 || PredictedRoom(opp, gx, gy, 1) < 2.5) continue;
                bool crowded = false;
                foreach (var q in first.Own.Pitch)
                    if (q != first && q != link && (Dist(q.X + q.VX * 0.75, q.Y + q.VY * 0.75, gx, gy) < 4 || CutsAcrossRun(first, gx, gy, q, 5)))
                    { crowded = true; break; }
                if (crowded) continue;
                double score = open + 0.5 * VacatedSpace(link, first, gx, gy) - 0.08 * Math.Abs(k);
                if (score > best) { best = score; y = cy; }
            }
            if (best <= 0) return;
            first.BlockedRunAt = -1e9;
            first.RunUntil = _tm + Clamp(Math.Max(_b.FT1 - _tm, (x - hx) / 6.0) + 1.0, 2.5, 3.5);
            first.RunX = Gx(team, x); first.RunY = Gy(team, y);
            DbgReq[2]++;
        }

        private void ReturnWindow(PS first, PS link)
        {
            if (_tm >= first.RunUntil || link.Gk || link.Carrying || link.NextDecision <= _tm + Dt) return;
            double remaining = Dist(first.X, first.Y, first.RunX, first.RunY);
            if (remaining < 1 || Dist(first, link) > 23) return;
            var opp = _t[1 - link.Team];
            var aim = RunAim(link, first, opp, Dist(first, link));
            if (aim.open < 0.30 || PredictedRoom(opp, aim.x, aim.y, Dt) < 2.5) return;
            // Oynanabilir duvar pasını erken gören oyuncu daha çabuk karar verebilir.
            // Kararı yine tüm seçenekler arasından verir, pas atmak zorunda değildir.
            double read = (link.A.Fm(Attr.FirstTouch) + link.A.Fm(Attr.Decisions)
                + link.A.Fm(Attr.Teamwork) + link.A.Fm(Attr.Vision)) / 80.0;
            double pressure = ClosingPressure(link);
            double awkward = FootCost(link, aim.x, aim.y, pressure);
            // İlk dokunuş açıldıysa, ters ayak ve rakip yaklaşımıyla tek pas penceresi daralır.
            read *= Clamp(1 - 0.55 * TouchCue(link) - 0.30 * awkward
                - 0.35 * pressure * (1 - link.A.Fm(Attr.Composure) / 20.0), 0.1, 1);
            double delay = link.NextDecision - _tm;
            link.NextDecision = _tm + Math.Max(Dt, delay * (1 - 0.60 * read * aim.open));
            first.RunUntil = Math.Max(first.RunUntil, Math.Min(_tm + 2.5, link.NextDecision + Dt));
        }

        // Çalım ve kaçan müdahale aynı takibi başlatır. Yeniden müdahale süresi değişmez.
        private void StartPursuit(PS p, PS holder)
        {
            p.FollowOf = holder;
            p.FollowUntil = p.BeatenUntil + _c.MatchFollowTime * (1 + 0.35 * WorkDrive(p) - 0.30 * Tire(p));
            // Kazanılmış çalım ve kaçan müdahale TrackPassed listesinden çıkarılır.
            // Top taşıyıcı baskıyı fiilen geride bıraktıysa aynı çıkış denetimini uygula.
            if (p.Pressing && Gx(holder.Team, holder.X) > Gx(holder.Team, p.X) + 1)
                OpenTransition(holder, p, holder.X, holder.Y, false, 4);
        }

        private void RequestRun(PS p, double x, double y)
        {
            p.BlockedRunAt = -1e9;
            p.ReqX = x; p.ReqY = y;
            p.ReqUntil = _tm + Clamp(Dist(p.X, p.Y, x, y) / 6, 1.5, 2.5);
            // Tekrar koşusu için kişisel bekleme değişir, takımın iki koşu arasındaki sınırı korunur.
            p.ReqCd = _tm + Range(_c.MatchReqRunCd, 7) * (1 + Tire(p)) * (1 - 0.15 * WorkDrive(p));
            p.Own.ReqCd = _tm + _c.MatchReqRunGap;
            DbgReq[0]++;
        }

        // A → B kontrol edildiğinde C, B'nin bir sonraki pasına açılır. Pası veya
        // sonucunu zorlamaz. Emniyet oyuncusu ve verkaç koridoru korunur.
        private void ThirdMan(PS first, PS link)
        {
            TS t = link.Own, opp = _t[1 - link.Team];
            int team = link.Team;
            double hx = Gx(team, link.X), hy = Gy(team, link.Y);
            if (first == null || first.Gk || link.Gk || first.Team != team || first == link
                || _c.MatchReqRunChance <= 0 || _tm < t.ReqCd || t.ThirdRunner != null
                || hx < _c.MatchReqRunFrom || hx > 82 || Dist(first, link) > 22) return;
            // Hedefi şimdiden ayırma. Top aynı oyuncudayken güncel pas açılarıyla tekrar bak.
            if (link.NextDecision - _tm >= 1.5)
            {
                link.PendingThird = first;
                return;
            }
            double limit = Math.Max(L / 2, Math.Max(OffsideLine(team), Gx(team, _b.X))) - 0.8;
            double read = (link.A.Fm(Attr.Vision) + link.A.Fm(Attr.Decisions)) / 40.0;
            PS runner = null;
            double best = 0, gx = 0, gy = 0;
            foreach (var p in t.Pitch)
            {
                if (p == first || p == link || p.Gk || p.Row > 2 || HasPassRun(p)
                    || _tm < p.ReqCd || _tm < p.ShakeUntil || _tm < p.BeatenUntil
                    || (t.Support.TryGetValue(p, out int role) && role == 0)) continue;
                double px = Gx(team, p.X), py = Gy(team, p.Y);
                if (px < hx - 4 || px > hx + 15 || Dist(link, p) > 23) continue;
                double quality = (p.A.Fm(Attr.Teamwork) + p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.OffTheBall)) / 60.0;
                double x = Math.Min(limit, Math.Max(hx + 5, px + 5 + 4 * t.D.Forward));
                if (x - px < 4) continue;
                for (int k = -1; k <= 1; k++)
                {
                    double y = py + 4 * k;
                    if (y < 3 || y > W - 3 || Math.Abs(y - hy) < 4 || Dist(x, y, hx, hy) > 25) continue;
                    double cx = Gx(team, x), cy = Gy(team, y);
                    if ((cx - p.X) * p.VX + (cy - p.Y) * p.VY < -1.5 * Dist(cx, cy, p.X, p.Y)) continue;
                    if (_tm < first.RunUntil && Math.Abs(cy - first.RunY) < 6) continue;
                    double option = RunOption(link, p, cx, cy, opp);
                    if (option <= 0) continue;
                    double score = option + 0.75 * quality + 0.3 * read - 0.55 * Tire(p)
                        - 0.04 * Math.Abs(y - py) - 0.015 * Dist(link, p);
                    if (score > best) { best = score; runner = p; gx = cx; gy = cy; }
                }
            }
            // Eşik, pas isteyen takımın stili ve ileri koşu isteğine bağlıdır.
            if (runner == null || best < 2.3 - 0.45 * t.D.Reception - 0.25 * t.D.Forward) return;
            RequestRun(runner, gx, gy);
            t.ThirdRunner = runner; t.ThirdLink = link;
        }

        // yer değiştirmesini kullan. Yavaşlayınca yeni yöne dönebilir.
        // Bek destek açısını değiştirirken önce boyuna hızını sönümlesin.
        // Pas alıcısı, topa koşan oyuncu ve ofsayttan çıkan bek hemen dönebilir.
        private static void SettleFullback(PS p, PS receiver, double runLimit)
        {
            if (p == receiver || p.Chase || Gx(p.Team, p.X) >= runLimit || Math.Abs(p.VX) < 0.5) return;
            if ((p.TX - p.X) * p.VX < 0) p.TX = p.X;
        }

        private static void SteadyShape(PS p, double runLimit)
        {
            double dx = p.X - p.X0, dy = p.Y - p.Y0, d2 = dx * dx + dy * dy;
            if (d2 < 9 * Dt * Dt || dx * p.VX + dy * p.VY <= 0) return;
            double along = ((p.TX - p.X) * dx + (p.TY - p.Y) * dy) / d2;
            if (along >= 0) return;
            double tx = Gx(p.Team, p.TX - along * dx);
            if (p.Row <= 2) tx = Math.Min(tx, runLimit);
            p.TX = Gx(p.Team, Clamp(tx, 6, 101));
            p.TY = Clamp(p.TY - along * dy, 1, W - 1);
        }

        private Dictionary<PS, int> SupportRoles(TS t, PS holder, List<PS> pitch)
        {
            if (t.SupportFor == holder.P.Id && _tm < t.SupportRefresh) { bool ok = true; foreach (var k in t.Support.Keys) if (!k.OnPitch || k == holder || HasPassRun(k)) { ok = false; break; } if (ok) return t.Support; }
            var result = t.SupportSpare; result.Clear(); int ti = t.Index;   // çift tampon (yeni sözlük yerine): eski eşleme bu adımda artık okunmaz
            double hx = Gx(ti, holder.X), hy = Gy(ti, holder.Y);
            var candidates = t.SupCand; candidates.Clear();
            foreach (var p in pitch)
                if (p != holder && !p.Gk && !HasPassRun(p) && Dist(p, holder) < 36
                    && p.Row != 0                                                                     // forvet destek vermez: hatta kalır, ceza sahasını alır
                    && !((p.Col == 0 || p.Col == 4) && p.Row <= 1 && (p.HY > 34) != (hy > 34) && hx > 60)   // uzak kanat oyuncusu rakip yarı sahasında destek vermez: içeri girip uzak direği alır
                    && !(p.Row == 4 && p.Col != 0 && p.Col != 4 && hx > 35)) candidates.Add(p);
            // Her rol: adaylar arasında puanı en küçük olan (eşitlikte aday sırasındaki ilk — OrderBy().FirstOrDefault() ile aynı)
            // Emniyet: mümkünse orta / DM / bek; merkez stoper hücumda destek için öne çıkmaz.
            PS safe = null; double bk = 0;
            foreach (var p in candidates) { if (p.Row < 2) continue; double k = Math.Abs(Gx(ti, p.X) - (hx - 12)) + Math.Abs(Gy(ti, p.Y) - hy) * 0.5
                + (Gx(ti, p.X) > hx ? 12 : 0) + (p.Row >= 3 && (p.Col == 0 || p.Col == 4) && hx > 30 ? 8 : 0); if (safe == null || k < bk) { safe = p; bk = k; } }   // orta sahada emniyet önce DM / orta sahadan: bek topun 12 m gerisine çağrılmaz, kanatta ileride kalır (geri pas adresi stoper / DM)
            if (safe != null) result[safe] = 0;
            // En yakın üç oyuncunun tamamını geriye toplama: orta / hücum ortası bir ileri pas bağlantısı kurar.
            PS link = null;
            foreach (var p in candidates) { if (result.ContainsKey(p) || p.Row > 2) continue; double k = Math.Abs(Gx(ti, p.X) - (hx + 10)) + Math.Abs(p.HY - hy) * 0.45
                + (p.Row == 0 ? 12 : 0); if (link == null || k < bk) { link = p; bk = k; } }
            if (link != null) result[link] = 2;
            int side = hy < 12 ? 1 : hy > 56 ? -1 : link != null && link.HY < hy ? 1 : -1;
            PS lateral = null;
            foreach (var p in candidates) { if (result.ContainsKey(p)) continue; double k = Dist(p, holder) + Math.Abs(p.HY - (hy + side * 14)) * 0.65
                + ((p.HY - hy) * side < -3 ? 10 : 0); if (lateral == null || k < bk) { lateral = p; bk = k; } }
            if (lateral != null) result[lateral] = side;
            // İkinci ileri bağlantı (orta üçlükte): yan desteğin öbür yanında, 7–15 m önde ikinci bir kısa pas adresi — topu tutanın önünde iki adam olur, top sürülmez oynanır
            if (hx > 25 && hx < 78 && link != null)
            {
                PS link2 = null;
                foreach (var p in candidates) { if (result.ContainsKey(p) || p.Row > 2) continue; double k = Math.Abs(Gx(ti, p.X) - (hx + 9)) + Math.Abs(p.HY - (hy - side * 9)) * 0.45 + (p.Row == 0 ? 12 : 0); if (link2 == null || k < bk) { link2 = p; bk = k; } }
                if (link2 != null) result[link2] = 3;
            }
            t.SupportSide = side;
            // Az adam kalınca ileri bağlantı yoksa ikinci yan açı kullanılabilir.
            if (link == null)
            {
                PS other = null;
                foreach (var p in candidates) { if (result.ContainsKey(p)) continue; double k = Dist(p, holder) + Math.Abs(p.HY - (hy - side * 14)) * 0.65; if (other == null || k < bk) { other = p; bk = k; } }
                if (other != null) result[other] = -side;
            }
            t.SupportSpare = t.Support; t.Support = result; t.SupportFor = holder.P.Id; t.SupportRefresh = _tm + 3.0;
            return result;
        }

        // Yakındaki arkadaş gerçekten uzaklaşırken boşalttığı alana yönel.
        // İkinci bir oyuncu aynı yere geliyorsa alan boş sayılmaz.
        // Pasör henüz dönemiyorsa kısa koşuyu erken tüketme. Markajcı
        // aynı noktaya daha önce varacaksa ayrılmak için başka yön ara.
        private double SeparationWindow(PS h, PS p, PS marker, double x, double y)
        {
            double read = (p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.OffTheBall)) / 40.0;
            double eta = ReachTime(p, x, y, 0.8);
            if (FeedDelay(h, x, y) > Math.Min(1.65, eta + 0.50 - 0.45 * read)) return 0;
            double margin = ReachTime(marker, x, y, 0.8) - eta;
            return Clamp(0.55 + margin * (0.60 + 0.40 * read), 0, 1);
        }

        private double VacatedSpace(PS h, PS p, double x, double y)
        {
            double space = 0;
            foreach (var q in h.Own.Pitch)
            {
                if (q == h || q == p || q.Gk) continue;
                double dx = q.X - x, dy = q.Y - y, d2 = dx * dx + dy * dy;
                if (d2 > 100) continue;
                double next = Dist(q.X + q.VX * 0.85, q.Y + q.VY * 0.85, x, y);
                if (next < 4.5) return 0;
                double now = Math.Sqrt(d2);
                if (now >= 8 || dx * q.VX + dy * q.VY <= 0) continue;
                space = Math.Max(space, Clamp((next - now - 1) / 3, 0, 1) * Clamp((8 - now) / 4, 0, 1));
            }
            if (space <= 0) return 0;
            // Takım arkadaşı uzaklaşsa bile savunmacı yerinde kalmış olabilir.
            double room = PredictedRoom(_t[1 - h.Team], x, y, 0.85);
            return space * Clamp((room - 1.5) / 3, 0, 1)
                * (p.A.Fm(Attr.Teamwork) + p.A.Fm(Attr.OffTheBall)) / 40.0;
        }

        // İki ayrı çıkış açısı ve destekler arası oynanabilir üçüncü pas.
        // Aynı doğruya veya yalnızca top sahibine açık iki hedef üçgen sayılmaz.
        private double Triangle(PS h, double x, double y, double qx, double qy, TS opp)
        {
            double ax = x - h.X, ay = y - h.Y, bx = qx - h.X, by = qy - h.Y;
            double a = ax * ax + ay * ay, b = bx * bx + by * by;
            double edge = Dist(x, y, qx, qy);
            if (a < 36 || b < 36 || a > 576 || b > 576 || edge < 6 || edge > 26) return 0;
            double cos = (ax * bx + ay * by) / Math.Sqrt(a * b);
            if (cos > 0.82 || cos < -0.64) return 0;
            double open = Math.Min(LaneOpenTo(h, x, y, opp), LaneOpenTo(h, qx, qy, opp));
            if (open <= 0) return 0;
            double link = GroundLaneOpen(GroundLaneMinD(h, x, y, qx, qy, opp, null, 2.5));
            return Math.Min(link, open) * (1 - 0.55 * Math.Abs(cos - 0.35));
        }

        /// <summary>Açık pas hattı + rakipten / arkadaştan uzaklık + mevki alanı. Destekler ileri, yan ve geri açıları paylaşır.</summary>
        private (double x, double y) SupportPoint(PS p, PS h, TS t, TS opp, double shapeX, double shapeY,
            int role, List<(double x, double y)> reserved, double line)
        {
            int ti = t.Index; double hx = Gx(ti, h.X), hy = Gy(ti, h.Y);
            double limit = Math.Max(L / 2, Math.Max(hx, line)) - 1.0;
            // İki destek birbirine uzak olsa bile topa aynı dar açıdan görünebilir.
            bool SameLane(double cx, double cy)
            {
                double dx = cx - hx, dy = cy - hy;
                foreach (var q in reserved)
                {
                    double qx = q.x - hx, qy = q.y - hy;
                    double dot = dx * qx + dy * qy;
                    if (dot > 0 && dot * dot > 0.91 * (dx * dx + dy * dy) * (qx * qx + qy * qy)) return true;
                }
                return false;
            }
            bool occupied = false;
            foreach (var q in reserved)
                if (Dist(q.x, q.y, p.SupportX, p.SupportY) < 6) { occupied = true; break; }
            if (p.SupportHolder == h.P.Id && p.SupportRole == role && _tm < p.SupportUntil
                && p.SupportX <= limit && !occupied && !SameLane(p.SupportX, p.SupportY)
                && PredictedRoom(opp, Gx(ti, p.SupportX), Gy(ti, p.SupportY), 0.75) >= 2.5
                && GroundLaneMinD(h, _b.X, _b.Y, Gx(ti, p.SupportX), Gy(ti, p.SupportY), opp, null) >= 2.0)   // hattı kapanan destek noktası bırakılır, yenisi seçilir
                return (p.SupportX, p.SupportY);
            double best = double.NegativeInfinity, bestX = shapeX, bestY = shapeY;
            double ws = WidthK(t.D);   // destek noktalarının yanal açıklığı genişlik düğmesiyle (hücum şekliyle aynı ölçek): dar → arkadaşlar topa yakın (kısa pas seçeneği çok, sıkışık), geniş → açık (uzun, kanat değişimi)
            // Hızlı kısa oyunda yakındaki çözümü, direkt oyunda daha uzun bağlantıyı tercih et.
            double spacing = 13 + 6 * (t.D.Direct - 0.5) + (0.5 - t.D.Tempo) * (7 - 6 * t.D.Direct);
            for (int c = 0; c < 13; c++)
            {
                double cx, cy;
                if (c == 12) { cx = shapeX; cy = shapeY; }
                else if (role == 0) { cx = hx - 8 - 5 * (c % 3); cy = hy + ws * (c / 3 < 2 ? -(7 + 7 * (c / 3)) : 7 + 7 * (c / 3 - 2)); }   /* emniyet hep çaprazda (yanal 7 / 14 m × genişlik): topu tutanın tam arkasına dizilen yok */
                else if (role == 2) { cx = hx + 6 + 4 * (c % 3); cy = Clamp(34, hy - 14, hy + 14) + ws * (c / 3 - 1.5) * 8; }
                else if (role == 3) { cx = hx + 7 + 4 * (c % 3); cy = hy - t.SupportSide * ws * (4 + 5 * (c / 3)); }   /* ikinci bağlantı: yan desteğin öbür yanında, 7–15 m önde, yanal 4–19 m × genişlik */
                else { cx = hx + (c % 4 == 0 ? -8 : c % 4 == 1 ? 0 : c % 4 == 2 ? 8 : 14); cy = hy + role * ws * (9 + 5 * (c / 4)); }
                if (cx < 3 || cx > 101 || cy < 3 || cy > W - 3 || cx > limit) continue;
                double fromBall = Dist(hx, hy, cx, cy), tether = Dist(shapeX, shapeY, cx, cy);
                if (fromBall < 7 || fromBall > 34 || tether > (p.Row >= 3 ? 14 : 20)) continue;
                if (role == 0 && cx > hx - 4) continue;
                if ((role == 2 || role == 3) && cx < hx + 5) continue;
                if (role != 0 && role != 2 && role != 3 && (cy - hy) * role < 5) continue;
                if (role != 0 && p.Row <= 1 && hx < 80 && cx < hx + 4) continue;
                // Stoper destek verirken yarı alandan dışarı çıkmaz (kenara açılan stoper yok).
                if (p.Row == 4 && p.Col != 0 && p.Col != 4 && Math.Abs(cy - 34) > 16) continue;
                // Kanat desteği içeri gelse de diğer kanada geçmez; dizilişin genişliğini kaybetmeyiz.
                if (p.Col == 0 && cy > 27 || p.Col == 4 && cy < 41) continue;
                double gx = Gx(ti, cx), gy = Gy(ti, cy);
                double open = LaneOpenTo(h, gx, gy, opp);
                double enemy = PredictedRoom(opp, gx, gy, 0.75);
                double crowd = 0;
                foreach (var q in t.Pitch) if (q != p && q != h)
                {
                    double near = Math.Min(Dist(q.X, q.Y, gx, gy), Dist(q.X + q.VX * 0.75, q.Y + q.VY * 0.75, gx, gy));
                    crowd = Math.Max(crowd, Math.Max(0, 7 - near) / 7);
                }
                foreach (var q in reserved) crowd = Math.Max(crowd, Math.Max(0, 9 - Dist(q.x, q.y, cx, cy)) / 9);
                double read = (p.A.Fm(Attr.Teamwork) + p.A.Fm(Attr.Decisions)) / 40.0;
                double triangle = 0;
                if (open > 0 && enemy >= 2.5)
                    foreach (var q in reserved)
                        triangle = Math.Max(triangle, Triangle(h, gx, gy, Gx(ti, q.x), Gy(ti, q.y), opp));
                double score = 1.5 * open + 0.8 * Math.Min(1, enemy / 7) - 1.6 * crowd - 0.025 * tether
                    + (0.4 + read) * SupportWeight(p) * triangle + open * VacatedSpace(h, p, gx, gy)
                    - 0.052 * Dist(p.X, p.Y, gx, gy) + (role == 0 ? 0 : 0.28 * Clamp((cx - hx) / 14, -1, 1));
                if (role != 0) score -= 0.065 * Math.Min(7, Math.Abs(fromBall - spacing));
                if (SameLane(cx, cy)) score -= (0.55 + 0.9 * read) * SupportWeight(p);
                if (enemy < 2.5) score -= 1;
                if (score > best) { best = score; bestX = cx; bestY = cy; }
            }
            // Hiçbir aday diziliş mesafesine sığmadığında da emniyet oyuncusu topun gerisinde kalır.
            if (double.IsNegativeInfinity(best))
            {
                bestX = Math.Min(shapeX, limit);
                if (role == 0) bestX = Clamp(Math.Min(bestX, hx - 8), 3, limit);
            }
            p.SupportHolder = h.P.Id; p.SupportRole = role; p.SupportX = bestX; p.SupportY = bestY;
            p.SupportUntil = _tm + 1.8 + (p.Idx % 4) * 0.25;
            return (bestX, bestY);
        }

        /// <summary>Hedefi yazar; react > 0 ise eski hedeften yenisine o sürede kayar (herkes aynı anda, aynı yöne kıpırdamasın).</summary>
        private void Target(PS p, int team, double tx, double ty, double react)
        {
            bool outside = p.Throwing || _tm < p.OutsideUntil;   // taç atıcısı çizginin dışında durabilir (−1,5 … W + 1,5)
            double gx = Gx(team, tx), gy = Gy(team, Clamp(ty, outside ? -1.5 : 1, outside ? W + 1.5 : W - 1));
            if (react <= 0) { p.TX = gx; p.TY = gy; return; }
            double k = Math.Min(1.0, Dt / react);
            p.TX += (gx - p.TX) * k; p.TY += (gy - p.TY) * k;
        }

        private int _duelA = -1, _duelB = -1, _intercept = -1;   // bu adımın karesine yazılacak mücadele / kesme
        // Karar aralığı aynı kalır. Mesafeyi hesaplarken fren, hızlanma ve sabit hız
        // sürelerini ayır. Adımın son hızını yarım saniyenin tamamına uygulama.
        // Üstümüze gelen top sahibini geçmemek için yalnızca yaklaşma bileşenini azalt.
        private static (double x, double y) Contain(PS p, PS h, double vx, double vy)
        {
            double dx = h.X - p.X, dy = h.Y - p.Y, d = Math.Sqrt(dx * dx + dy * dy);
            if (d < 0.1 || d > 5.5 || Gx(p.Team, p.X) > Gx(p.Team, h.X) + 0.3) return (vx, vy);
            dx /= d; dy /= d;
            double speed = vx * dx + vy * dy;
            double limit = Math.Max(0.5, (d - 1.35) / Dt + h.VX * dx + h.VY * dy);
            double excess = Math.Max(0, speed - limit);
            return (vx - dx * excess, vy - dy * excess);
        }

        // Azami hızı Pace, ona ne kadar yaklaşabileceğini top hâkimiyeti belirler.
        private static double CarrySpeedFactor(PS p)
        {
            double skill = 0.50 * p.A.Fm(Attr.Dribbling) + 0.25 * p.A.Fm(Attr.Technique)
                + 0.15 * p.A.Fm(Attr.FirstTouch) + 0.10 * p.A.Fm(Attr.Balance);
            return 0.66 + 0.24 * skill / 20.0;
        }

        private static (double x, double y) Travel(PS p, double wantVX, double wantVY, double wantedSpeed, double accel)
        {
            double dvx = wantVX - p.VX, dvy = wantVY - p.VY, dv = Math.Sqrt(dvx * dvx + dvy * dvy);
            double oldSpeed = Math.Sqrt(p.VX * p.VX + p.VY * p.VY);
            bool reversing = p.VX * wantVX + p.VY * wantVY < 0;
            bool braking = wantedSpeed < oldSpeed || reversing;
            double rate = braking ? accel * 1.6 : accel;
            // Hızlı yön değişiminde frenleme ve denge. Düz koşudaki azami hız değişmez.
            if (oldSpeed > 2 && wantedSpeed > 1)
            {
                double cosine = (p.VX * wantVX + p.VY * wantVY) / (oldSpeed * wantedSpeed);
                double turn = Clamp(1 - cosine, 0, 1);
                rate *= 1 + turn * (0.008 * (p.A.Fm(Attr.Agility) - 12) + 0.006 * (p.A.Fm(Attr.Balance) - 12));
            }
            double mx = p.VX * Dt, my = p.VY * Dt;
            if (dv < 1e-8) return (mx, my);
            double ux = dvx / dv, uy = dvy / dv;
            if (!braking)
            {
                var run = SpeedUp(oldSpeed, oldSpeed + dv, 0.60 * p.MaxSpeed, rate, Dt);
                double gain = run.speed - oldSpeed, advance = run.distance - oldSpeed * Dt;
                p.VX += ux * gain; p.VY += uy * gain;
                return (mx + ux * advance, my + uy * advance);
            }
            double first = reversing ? Clamp(-(p.VX * ux + p.VY * uy), 0, dv) : dv;
            double duration = Math.Min(Dt, first / rate);
            double change = duration * rate;
            double distance = change * (Dt - 0.5 * duration);
            if (reversing && duration < Dt)
            {
                double left = Dt - duration;
                double rise = Math.Min(left, (dv - first) / accel);
                distance += rise * accel * (left - 0.5 * rise);
                change += rise * accel;
            }
            p.VX += ux * change; p.VY += uy * change;
            return (mx + ux * distance, my + uy * distance);
        }

        // Yakın savunmada göğüs topa, uzun dönüş koşusunda güzergâha bakar.
        // Topun adım başı konumu kullanılır, iki takımın işlenme sırasına bağlı değildir.
        private bool FacePlay(PS p, double vx, double vy, double distance)
        {
            if (p.Gk || _b.State == BallState.Dead)
            {
                p.FaceX = p.FaceY = 0;
                return false;
            }
            double bx = _b.X - p.X, by = _b.Y - p.Y, ballSq = bx * bx + by * by;
            double speed = Math.Sqrt(p.VX * p.VX + p.VY * p.VY);
            bool defend = _b.Holder != null && p.Team != _b.Holder.Team && ballSq <= 15 * 15
                && (p.Team == 0 ? bx : -bx) >= -1 && distance < 7 && speed < 5.5;
            double x = vx, y = vy;
            if (defend || (_b.Receiver == p && _b.State == BallState.Flight && speed < 3.5))
            {
                x = bx; y = by;
                if (!defend && ballSq < 1) { x = _b.FX0 - p.X; y = _b.FY0 - p.Y; }
            }
            else if (speed > 2) { x = p.VX; y = p.VY; }
            else if (x * x + y * y < 0.1 && p != _b.Holder) { x = bx; y = by; }
            double len = Math.Sqrt(x * x + y * y);
            if (len < 0.05) return false;
            x /= len; y /= len;
            if (p.FaceX != 0 || p.FaceY != 0)
            {
                double cross = p.FaceX * y - p.FaceY * x;
                double dot = p.FaceX * x + p.FaceY * y;
                double agility = p.A.Fm(Attr.Agility) / 20.0;
                double limit = Dt * (2.8 + 1.6 * agility) * (1 - 0.56 * Math.Min(1, speed / p.MaxSpeed));
                if (dot < DMath.Cos(limit))
                {
                    double angle = cross < 0 ? -limit : limit;
                    x = p.FaceX * DMath.Cos(angle) - p.FaceY * DMath.Sin(angle);
                    y = p.FaceX * DMath.Sin(angle) + p.FaceY * DMath.Cos(angle);
                }
            }
            p.FaceX = x; p.FaceY = y;
            return defend;
        }

        private static double DefensiveSpeed(PS p, double vx, double vy, double speed)
        {
            if (speed < 0.1) return speed;
            double forward = (vx * p.FaceX + vy * p.FaceY) / speed;
            double back = Math.Max(0, -forward);
            double top = SprintLimit(p, Tire(p), false);
            double balance = p.A.Fm(Attr.Balance) / 20.0;
            double retreat = 0.30 + 0.14 * balance;
            double lateral = (vx * p.FaceY - vy * p.FaceX) / speed;
            double shuffle = 0.42 + 0.18 * p.A.Fm(Attr.Agility) / 20.0 + 0.06 * balance;
            double cost = 1 + back * back * (1 / (retreat * retreat) - 1)
                + lateral * lateral * (1 / (shuffle * shuffle) - 1);
            return Math.Min(speed, top / Math.Sqrt(cost));
        }

        // İki ayak izi arasındaki sabit boşluktan ayrı, açık oyundaki gövde teması.
        private const double BodyGap = 0.62;

        private void StopNormal(PS p, double nx, double ny, double shift)
        {
            if (shift <= 1e-7) return;
            double before = Dist(p.X0, p.Y0, p.X, p.Y);
            p.X = Clamp(p.X - nx * shift, 0.2, L - 0.2);
            p.Y = Clamp(p.Y - ny * shift, 0.2, W - 0.2);
            // Temas yüzeyine doğru olan hızı sil. Adımın tersine dönen teğetsel bileşen varsa
            // oyuncunun yeniden dengelenmesi gerekir. Aynı yöndeki kayma ise korunur.
            double along = Math.Max(0, p.VX * nx + p.VY * ny);
            p.VX -= along * nx; p.VY -= along * ny;
            p.SVX -= 0.55 * along * nx; p.SVY -= 0.55 * along * ny;
            double dx = p.X - p.X0, dy = p.Y - p.Y0;
            double dot = p.VX * dx + p.VY * dy;
            if (along > 1e-6 && dot < -1e-6)
            {
                double cosine = dot / Math.Sqrt((p.VX * p.VX + p.VY * p.VY) * (dx * dx + dy * dy));
                double keep = 1 + 0.65 * cosine;
                p.SVX += 0.55 * (keep - 1) * p.VX; p.SVY += 0.55 * (keep - 1) * p.VY;
                p.VX *= keep; p.VY *= keep;
            }
            if (p == _b.Holder)
                p.CarryM = Math.Max(0, p.CarryM + Dist(p.X0, p.Y0, p.X, p.Y) - before);
        }

        // Temasta güç ve denge, mevcut adımın ne kadarını koruyabildiğini değiştirir.
        // Ek mesafe, topa sahip olma veya otomatik ikili mücadele sonucu üretmez.
        private static double Bracing(PS p, double nx, double ny)
        {
            double strength = p.A.Fm(Attr.Strength) / 20.0;
            double balance = p.A.Fm(Attr.Balance) / 20.0;
            double shoulder = 1 - Math.Abs(p.FaceX * nx + p.FaceY * ny);
            return (0.52 * strength + 0.38 * balance + 0.10 * shoulder) * (1 - 0.25 * Tire(p));
        }

        private bool BodyContact(PS a, PS b) => ResolvePair(a, b, BodyGap);

        private bool ResolvePair(PS a, PS b, double gap)
        {
            double x = b.X0 - a.X0, y = b.Y0 - a.Y0, ex = b.X - a.X, ey = b.Y - a.Y;
            if (x > gap && ex > gap || x < -gap && ex < -gap
                || y > gap && ey > gap || y < -gap && ey < -gap) return false;
            double vx = ex - x, vy = ey - y, dot = x * vx + y * vy;
            double start = x * x + y * y, radius2 = gap * gap;
            double nx = x, ny = y;
            if (start > radius2)
            {
                double v2 = vx * vx + vy * vy;
                if (dot >= 0 || v2 < 1e-10) return false;
                // İlk temas zamanı, iki doğrunun uzayda kesişmesinden farklıdır.
                double disc = dot * dot - v2 * (start - radius2);
                if (disc <= 0) return false;
                double t = (-dot - Math.Sqrt(disc)) / v2;
                if (t >= 1) return false;
                nx += t * vx; ny += t * vy;
            }
            double len = Math.Sqrt(nx * nx + ny * ny);
            if (len < 1e-6) return false;
            nx /= len; ny /= len;
            double missing = gap - ex * nx - ey * ny;
            if (missing < 1e-6) return false;
            double da = Math.Max(0, (a.X - a.X0) * nx + (a.Y - a.Y0) * ny);
            double db = Math.Max(0, (b.X0 - b.X) * nx + (b.Y0 - b.Y) * ny);
            double part = da + db < 1e-6 ? 0.5 : da / (da + db);
            double first = missing * part;
            if (a.Team != b.Team && da > 0 && db > 0 && missing < da + db)
            {
                double edge = Bracing(b, nx, ny) - Bracing(a, nx, ny);
                first = Clamp(first + edge * Math.Min(0.30, 0.45 * missing),
                    Math.Max(0, missing - db), Math.Min(da, missing));
            }
            double ax = a.X, ay = a.Y, bx = b.X, by = b.Y;
            StopNormal(a, nx, ny, first);
            StopNormal(b, -nx, -ny, missing - first);
            // Sınırda dışarı doğru atılamayan adımı diğer oyuncuya paylaştır.
            // Top saklamanın daha geniş mesafesini fiziksel itişe dönüştürme.
            if (gap == BodyGap)
            {
                double heldA = first - (ax - a.X) * nx - (ay - a.Y) * ny;
                double heldB = missing - first - (b.X - bx) * nx - (b.Y - by) * ny;
                if (heldA > 1e-6 && heldB <= 1e-6) StopNormal(b, -nx, -ny, Math.Min(heldA, 0.30));
                if (heldB > 1e-6 && heldA <= 1e-6) StopNormal(a, nx, ny, Math.Min(heldB, 0.30));
            }
            return true;
        }

        private void ShieldCarrier(PS holder)
        {
            if (holder == null || holder.GkHands || _tm < holder.DuelUntil) return;
            foreach (var defender in _t[1 - holder.Team].Pitch)
            {
                if (defender.Gk || _tm < defender.BeatenUntil || _tm < defender.DuelUntil) continue;
                double dx = defender.X0 - holder.X0, dy = defender.Y0 - holder.Y0;
                double start = Math.Sqrt(dx * dx + dy * dy);
                if (start < BodyGap) continue;
                double hx = holder.X, hy = holder.Y;
                // Bir önceki adımda yakın duranları geriye itme. Top sahibi geçilmiş rakibe takılmaz.
                if (!ResolvePair(holder, defender, Math.Min(1.3, start))) continue;
                if (holder.BlockedBy == null && dx * (hx - holder.X0) + dy * (hy - holder.Y0) > 0
                    && Dist(hx, hy, holder.X, holder.Y) > 0.05)
                    holder.BlockedBy = defender;
            }
        }

        // Aynı anda birden fazla komşu varsa düzeltmeleri tek vektörde topla.
        // Yumuşak yerleşim düzeltmesi, zorunlu gövde ayrımından önce uygulanır.
        private static void SpaceStep(PS p)
        {
            double d2 = p.SpaceX * p.SpaceX + p.SpaceY * p.SpaceY;
            if (d2 == 0) return;
            double k = d2 > 0.09 ? 0.30 / Math.Sqrt(d2) : 1;
            p.X = Clamp(p.X + k * p.SpaceX, 0.2, L - 0.2);
            p.Y = Clamp(p.Y + k * p.SpaceY, 0.2, W - 0.2);
            p.SpaceX = p.SpaceY = 0;
        }

        private void ResolveContacts()
        {
            // Sıra sabit. Kalabalıkta sonraki çiftin yer değiştirmesi önceki teması bozabilir.
            // Üçlü sıkışmada düzeltmeler birkaç tur sürebilir. İlk kararlı turda çık.
            for (int pass = 0; pass < 12; pass++)
            {
                bool changed = false;
                for (int i = 0; i < _all.Count; i++)
                {
                    PS a = _all[i];
                    if (!a.OnPitch || a.Throwing || a.Y < 0 || a.Y > W) continue;
                    for (int j = i + 1; j < _all.Count; j++)
                    {
                        PS b = _all[j];
                        if (!b.OnPitch || b.Throwing || b.Y < 0 || b.Y > W) continue;
                        if (BodyContact(a, b)) changed = true;
                    }
                }
                if (!changed) break;
            }
        }

        // Team coordinates in metres. Bias open-play targets only. The path, speed, spacing,
        // collision and offside checks further down still apply.
        private static double RoleWeight(PS p)
        {
            if (p.Job == 0) return 0;
            double fit = 0.55 + 0.45 * RolePlan.Fit(p.P, p.Job) / 20;
            return fit * (0.88 + 0.12 * p.Own.In.Practice(p.P.Id, p.Job) / 100);
        }

        private static double PressPriority(PS p)
        {
            double bias = p.Role switch
            {
                PlayerRole.PressingForward => 0.86,
                PlayerRole.BallWinningMidfielder => 0.78,
                PlayerRole.Stopper => 0.46,
                PlayerRole.BoxToBox => 0.24,
                PlayerRole.Cover => -0.65,
                PlayerRole.Anchor => -0.45,
                PlayerRole.HalfBack => -0.36,
                PlayerRole.Poacher => -0.32,
                PlayerRole.DeepLyingPlaymaker => -0.25,
                _ => 0
            };
            return bias * RoleWeight(p);
        }

        private static double KeeperRange(PS p) =>
            (p.Role == PlayerRole.SweeperKeeper ? 3.0 + 1.2 * p.Intent :
             p.Role == PlayerRole.Goalkeeper ? -1.6 : 0) * RoleWeight(p);

        private static (double x, double y) RoleOffset(PS p, bool possession, double ballX)
        {
            if (p.Job == 0) return (0, 0);
            double k = RoleWeight(p), side = p.Col < 2 ? -1 : p.Col > 2 ? 1 : (p.HY < 34 ? -1 : 1);
            // Smoothly blend first build-up, midfield and the last third.
            double build = Clamp((48 - ballX) / 26, 0, 1);
            double final = Clamp((ballX - 48) / 28, 0, 1);
            double depth = 0, wide = 0;
            if (!possession)
            {
                switch (p.Role)
                {
                    case PlayerRole.Cover: depth = -2.6; break;
                    case PlayerRole.Stopper: depth = 1.8; break;
                    case PlayerRole.Anchor: depth = -2.7; wide = -1.3; break;
                    case PlayerRole.BoxToBox: depth = -2.0 - 3 * build; break;
                    case PlayerRole.PressingForward: depth = -2.3; break;
                    case PlayerRole.Poacher: depth = 3.0; break;
                    case PlayerRole.BallWinningMidfielder: depth = 1.5; break;
                }
                depth += p.Intent * (p.Row >= 3 ? 0.65 : 1.3);
                depth *= 1 - 0.55 * build;
            }
            else
            {
                depth = p.Intent * (2.5 + 2 * final);
                switch (p.Role)
                {
                    case PlayerRole.CentralDefender: depth = -0.6; break;
                    case PlayerRole.Stopper: depth = 1.2; break;
                    case PlayerRole.Cover: depth = -2.6; break;
                    case PlayerRole.BallPlayingDefender: depth = 1.2 + 1.6 * build; wide = 1.8 * build; break;
                    case PlayerRole.FullBack: depth += p.Intent * 2 - 1; wide = 1; break;
                    case PlayerRole.WingBack: depth += 3.8 + 2 * final; wide = 2.7; break;
                    case PlayerRole.InvertedFullBack: depth -= 2; wide = -7.8; break;
                    case PlayerRole.Anchor: depth = -4.2; wide = -1.2; break;
                    case PlayerRole.HalfBack: depth = -5.5 - 4 * build; wide = -2; break;
                    case PlayerRole.DeepLyingPlaymaker: depth -= 4.4 + 2 * build; break;
                    case PlayerRole.CentralMidfielder: depth += 0.8 * final; break;
                    case PlayerRole.BoxToBox: depth += 1.4 + 5.6 * final - 2.5 * build; break;
                    case PlayerRole.BallWinningMidfielder: depth -= 1.8; break;
                    case PlayerRole.Mezzala: wide = 4.8; depth += 2; break;
                    case PlayerRole.AdvancedPlaymaker: depth -= 2.2; wide = -1; break;
                    case PlayerRole.AttackingMidfielder: depth += 1.6 * final; break;
                    case PlayerRole.ShadowStriker: depth += 3 * final; wide = -1.4; break;
                    case PlayerRole.Winger: wide = 4.8; break;
                    case PlayerRole.InsideForward: wide = -4 - 4 * final; depth += 1.8; break;
                    case PlayerRole.InvertedWinger: wide = -3.5 - 2 * final; break;
                    case PlayerRole.WidePlaymaker: wide = -4.5; depth -= 3.5; break;
                    case PlayerRole.AdvancedForward: depth += 1.2; wide = 2.5; break;
                    case PlayerRole.TargetForward: depth -= 2.1; wide = -1.7; break;
                    case PlayerRole.FalseNine: depth -= 8.2 - 3 * final; wide = -0.7; break;
                    case PlayerRole.PressingForward: depth -= 0.8; break;
                    case PlayerRole.Poacher: depth += 1.8; wide = -2.4; break;
                    case PlayerRole.CompleteForward: depth -= 2.4 * build; wide = 1.5; break;
                }
            }
            return (depth * k, wide * k * side);
        }

        private void Move()
        {
            bool counterOn = _b.State != BallState.Dead && _b.LastTeam >= 0 && CounterActive(_b.LastTeam);   // topa sahip takım geçişte (kontra): hücumun ileri oyuncuları ve savunmanın gerisi canlı
            foreach (var p in _all)
            {
                if (!p.OnPitch) continue;
                if (((int)Math.Floor((_tm + p.Idx * 0.37) / 3.0)) != ((int)Math.Floor((_tm - Dt + p.Idx * 0.37) / 3.0))) { double ns = _b.LastTeam == p.Team ? 1.5 : 1.0; p.NoiseX = 0.75 * p.NoiseX + Gauss() * 0.35 * ns; p.NoiseY = 0.75 * p.NoiseY + Gauss() * 0.30 * ns; p.PaceNoise = 0.80 + 0.35 * Rnd(); }   // hücumda sapma ×1
                // Serbest hareket (yavaş sapma): her 6 sn'de yeni hedef (satıra göre genlik: forvet / hücum ortası 3,5 m · orta 3,0 · DM 2,5 · defans 1,8; kaleci yok; × gezme eğilimi; hücumda ×1,2, savunmada ×0,75), hedefe ≈ 8 sn'de yaklaşır —
                // şekil yerindeki oyuncu bir noktada dikilmez, çevresinde dolaşır (eskiden ısı haritası iki çizgiden ibaretti: blok topla ileri geri, yanal kayma; oyuncular robot gibi görünüyordu)
                if (!p.Gk && ((int)Math.Floor((_tm + p.Idx * 0.53) / 5.0)) != ((int)Math.Floor((_tm - Dt + p.Idx * 0.53) / 5.0)))
                {
                    double amp = (p.Row <= 1 ? 5.0 : p.Row == 2 ? 4.5 : p.Row == 3 ? 3.5 : 2.5) * p.Roam * (_b.LastTeam == p.Team ? 1.2 : 0.75);
                    p.DriftTX = Gauss() * amp * 0.8; p.DriftTY = Gauss() * amp;
                }
                p.DriftX += (p.DriftTX - p.DriftX) * 0.08; p.DriftY += (p.DriftTY - p.DriftY) * 0.08;   // (küçük gürültü: hücumda sapma ×1,5: şekil yerindeki oyuncu 3 sn'de bir yarım adım atar)
                double dx = p.TX - p.X, dy = p.TY - p.Y, d = Math.Sqrt(dx * dx + dy * dy);
                bool holderNow = p == _b.Holder;
                bool sprint = p.Sprint || d > 18 || holderNow && d > 8;
                // tempo hedefe uzaklıkla sürekli değişir: yakın hedefe yürür (0,30), 10 m'den uzağa koşar (0,80), koşu istenmişse / çok uzaksa tam hız — herkes aynı hızda koşmaz;
                // topu tutan yürümez, en az tempolu koşuda (0,45) topla gider
                // Sürücünün hızlanması (topu önüne atıp koşma): topla sürerken hedefi 6 m'den uzaksa, 4 m içinde arkadan kovalayan varsa, önü açıksa (hız yönünde 9 m, ±3,5 m içinde rakip yok) ve deposu doluysa (> 0,5), bekleme süresi (5 sn) dolmuşsa
                // adımda %25–70 (Pace'e göre) olasılıkla 1,2–2,4 sn (Acceleration'a göre) hızlanır: tam hız, sürüş çarpanı +0,15 (en çok 0,95), depo iki kat hızlı boşalır — sürücü kovalayandan 1–3 m kopar; sonra toplar
                if (holderNow && p.Carrying && _tm >= p.BurstUntil && _tm >= p.BurstCd && p.Burst > 0.5 && d > 6 && _b.State == BallState.Held)
                {
                    double vl = Math.Sqrt(p.VX * p.VX + p.VY * p.VY);
                    if (vl > 2.5)
                    {
                        double ux0 = p.VX / vl, uy0 = p.VY / vl; bool chased = false, open = true;
                        foreach (var o in _t[1 - p.Team].Pitch)
                        {
                            if (o.Gk) continue;
                            double ox = o.X - p.X, oy = o.Y - p.Y, alongO = ox * ux0 + oy * uy0, perpO = Math.Abs(-ox * uy0 + oy * ux0), od = Math.Sqrt(ox * ox + oy * oy);
                            if (alongO < 0 && od < 4.0) chased = true;
                            if (alongO > 0 && alongO < 9.0 && perpO < 3.5) open = false;
                        }
                        if (chased && open && Rnd() < (0.25 + 0.45 * p.Comp[(int)Comp.Pace] / 20.0) * (1 - 0.5 * Tire(p))) { p.BurstUntil = _tm + 1.2 + 1.2 * p.A.Fm(Attr.Acceleration) / 20.0; p.BurstCd = _tm + 5.0; }
                        // Serbest koşu (forvet, hücum ortası, kanat — satır ≤ 1 ya da kanat hücumcusu): rakip yarı sahasında (MatchFreeRunFrom m'den ileride) önü uzun açıksa (koşu yönünde MatchFreeRunOpen m, ±4 m rakip yok) kovalayan olmasa da topla hızlanır — hedefi 8 m+ uzakta; 2 sn, bekleme yok (önü açık kaldıkça sürer, depo tükenince biter)
                        else if (!chased && d > 8 && (p.Row <= 1 || p.WideAtt) && Gx(p.Team, p.X) > _c.MatchFreeRunFrom && FreeAhead(p, ux0, uy0, _c.MatchFreeRunOpen, 4.0) && Rnd() < (0.5 + 0.5 * p.Comp[(int)Comp.Pace] / 20.0) * (1 - 0.5 * Tire(p))) { p.BurstUntil = _tm + 2.0; p.BurstCd = _tm; p.FreeRunUntil = p.BurstUntil; }
                    }
                }
                bool bursting = holderNow && _tm < p.BurstUntil;
                if (bursting) sprint = true;
                // SAKİN KURULUM: kendi yarı sahasında, MatchBuildUpFree m içinde rakip yokken ve geçiş anı değilken topu tutan topla koşmaz — sürüş temposu en çok MatchCalmCarry (hafif koşu); baskı gelince / orta sahayı geçince normal sürüş
                bool calmCarry = holderNow && !bursting && !p.Gk && _c.MatchCalmCarry < 1 && _restart == Restart.None && Gx(p.Team, p.X) < L / 2 && !CounterActive(p.Team) && NearestOutfield(1 - p.Team, p.X, p.Y, _c.MatchBuildUpFree) == null;
                if (calmCarry) sprint = false;
                double pace = sprint ? 1.0 : holderNow ? (p.Carrying || _tm <= p.RunOnUntil ? (d > 4 ? 1.0 : 0.80) : Clamp(0.38 + 0.05 * d, 0.38, 0.85)) : Clamp(0.30 + 0.05 * d, 0.30, 0.80);   // sürüş: koridor açıkken tam tempo (ara noktaya yaklaşırken yavaşlama yok; 3 m kala yeni hedef gelir), hedefin dibinde 0,80; bekleme / sürüklenme hedefe uzaklıkla yavaş
                if (holderNow && !sprint) pace *= 0.90 + 0.5 * (p.PaceNoise - 0.80);   // sürücünün temposu da dalgalanır (×0,90–1,075, 3 sn'de bir): topla koşan hep aynı hızda akmaz
                if (calmCarry) pace = Math.Min(pace, _c.MatchCalmCarry);
                // yerinde durma: topla / rakiple ilgisi olmayan oyuncu hedefine 1 m yaklaşınca durur, hedef 2,5 m'den fazla uzaklaşınca yeniden yürür (sürekli kıpırdanma yok)
                // BARAJ ÜYESİ sıradaki yerine TAM oturur (karar: baraj tek çizgidir — top–kale doğrusuna dik): yerinde durma eşiği ve sakin tempo ona işlemez, son 0,3 m'de yerine basar
                bool wallMan = _b.State == BallState.Dead && _restart == Restart.FreeKick && p.Team != _restartTeam && _wall.Contains(p);
                bool actorNow = p.Chase || holderNow || p == _b.Receiver || p.Sprint || wallMan;
                if (_kickOffWalk) { sprint = false; pace = Clamp(0.30 + 0.04 * d, 0.30, 0.55); actorNow = true; p.Chase = true; }
                // penaltı kurulumu: herkes yerine YÜRÜR (4 m içinde yürüyüş, 20 m'den uzaktan hafif koşu — arası doğrusal), vurucu son koşusunda MatchPenaltyRunPace; hedefte tam durur
                if (PenaltyPending) { sprint = false; actorNow = true; p.Chase = true; pace = p == _taker && _penState >= 4 ? _c.MatchPenaltyRunPace : _c.MatchPenaltyWalkPace + (_c.MatchPenaltyJogPace - _c.MatchPenaltyWalkPace) * Clamp((d - 4) / 16.0, 0, 1); }   // gol sonrası santraya dönüş: jog (≈ 4 m/s), uzaklık yavaşlatması yok, hedefte tam durur
                // SAKİN TEMPO (karar: herkes her an koşmaz — top uzaktayken ve oyun sakinken oyuncu yürür, atak gelişince / top yaklaşınca hızlanır). CANLILIK 0–1 = en büyüğü:
                //   (1) topa yakınlık — MatchCalmNear m içinde 1, MatchCalmFar m'den uzakta 0;
                //   (2) oyunun evresi — hücumda top takım bakışıyla MatchCalmAtt[0] m'de 0, MatchCalmAtt[1] m'den ileride 1 (ileri oyuncular ve orta saha tam; DM / kanat bek × MatchCalmBackK[0], defans × [1]:
                //       geridekiler atağa koşarak katılmaz); savunmada top MatchCalmDef[1] m'den uzaktayken 0, MatchCalmDef[0] m'den yakınken 1;
                //   (3) kontra (topa sahip takım geçişteyken — CounterActive): hücumun ileri oyuncuları ve orta sahası 1, savunmanın DM / defansı 1, savunmanın ilerideki oyuncuları en az 0,5.
                // ŞEKİL oyuncusu (topla / rakiple ilgisi yok): tempo tavanı MatchCalmPace … 0,80, tabanı MatchCalmFloor … 0,30 (canlılıkla doğrusal); × çalışkanlık. Canlılık 0,5'in altındayken uzak hedefe (18 m+) sprint atmaz,
                //   hücumda ileri çıkışın koşu tabanı işlemez. Savunan hat (satır ≥ 3) top MatchCalmLineDist m içindeyken hep canlı (hattını / adamını tutar). Duran topta 0,5.
                // KOŞU İSTENMİŞ oyuncu (destek, bindirme, hattın arkasına koşu, markaj, toparlanma — topa / rakibe doğrudan koşan değil): temposu MatchCalmRun … 1 (canlılıkla doğrusal) — sakin kurulumda bu koşular hafif tempoda yapılır.
                // Presçi, alıcı, sahipsiz topu kovalayan ve topu tutan (Chase / holder) bu kuralın dışındadır.
                double urg = 1;
                if (!holderNow && !p.Chase && p != _b.Receiver && !p.Gk && !_kickOffWalk && !PenaltyPending && !wallMan)
                {
                    double bd = Dist(p.X, p.Y, _b.X, _b.Y), bxT = Gx(p.Team, _b.X); bool mine = _b.LastTeam == p.Team, deadB = _b.State == BallState.Dead;
                    if (deadB) urg = 0.5;
                    else
                    {
                        double prox = 1 - Clamp((bd - _c.MatchCalmNear) / Math.Max(1.0, _c.MatchCalmFar - _c.MatchCalmNear), 0, 1);
                        double phase = mine ? Clamp((bxT - _c.MatchCalmAtt[0]) / Math.Max(1.0, _c.MatchCalmAtt[1] - _c.MatchCalmAtt[0]), 0, 1) * (p.Row <= 2 ? 1.0 : p.Row == 3 ? _c.MatchCalmBackK[0] : _c.MatchCalmBackK[1])
                                            : Clamp((_c.MatchCalmDef[1] - bxT) / Math.Max(1.0, _c.MatchCalmDef[1] - _c.MatchCalmDef[0]), 0, 1);
                        urg = Math.Max(prox, phase);
                    if (mine && p.Row >= 3 && !_b.IsShot && (_b.State == BallState.Held || _b.State == BallState.Flight))
                        urg = Math.Max(urg, SupportUrgency(p, bxT, Gy(p.Team, _b.Y), p.Team == 0 ? dx : -dx));
                        if (p.Row >= 3 && !mine && bd < _c.MatchCalmLineDist) urg = 1;
                        if (counterOn) { if (mine ? p.Row <= 2 : p.Row >= 3) urg = 1; else if (!mine) urg = Math.Max(urg, 0.5); }   // kontra: hücumun ileri oyuncuları koşar, savunmanın gerisi koşarak döner, ilerideki oyuncuları tempolu döner
                    }
                    if (p.Sprint)
                    {   // koşu istenmiş: sakin evrede hafif tempoda
                        if (!deadB && urg < 1) { pace = Math.Min(pace, _c.MatchCalmRun + (1 - _c.MatchCalmRun) * urg); if (urg < 0.5) sprint = false; }
                    }
                    else
                    {
                        if (sprint && urg < 0.5) sprint = false;
                        if (!sprint)
                        {
                            double cap = _c.MatchCalmPace + (0.80 - _c.MatchCalmPace) * urg, floor = _c.MatchCalmFloor + (0.30 - _c.MatchCalmFloor) * urg;
                            pace = Clamp(floor + 0.05 * d, floor, cap);
                            // takım topa sahipken İLERİ çıkış en az koşu temposunda (0,55–0,75): blok topla birlikte yükselir — yalnız oyun canlıyken (canlılık ≥ 0,5); sakin kurulumda blok yürüyerek / hafif koşuyla çıkar
                            double fwdD = (p.Team == 0 ? dx : -dx);
                            if (mine && fwdD > 4 && d > 4 && urg >= 0.5) pace = Math.Max(pace, Clamp(0.45 + 0.025 * d, 0.55, 0.75));
                        }
                    }
                }
                // arka arkaya koşu yok: topsuz oyuncu, 7 m içinde aynı yöne koşan ve önünde olan takım arkadaşı varsa yavaşlar (×0,6) — ikili açılır, arkadaki geriden gelir
                if (!(p.Chase || holderNow || p == _b.Receiver) && d > 3)
                {
                    double ux = dx / d, uy = dy / d;
                    foreach (var q in _t[p.Team].Pitch)
                    {
                        if (q == p || q.Gk) continue;
                        double qdx = q.X - p.X, qdy = q.Y - p.Y, qd = Math.Sqrt(qdx * qdx + qdy * qdy); if (qd > 7 || qd < 0.01) continue;
                        double qv = Math.Sqrt(q.VX * q.VX + q.VY * q.VY); if (qv < 2.0) continue;
                        if ((q.VX * ux + q.VY * uy) / qv > 0.8 && (qdx * ux + qdy * uy) / qd > 0.3) { pace *= 0.6; break; }
                    }
                }
                // yerinde durma: hücumda eşikler dar (0,5 m'de durur, 1,2 m'de yürür — topla oynayan takımda herkes küçük ayarlar yapar), savunmada geniş (1 / 2,5 m: alan tutan titremez); salınan ileri oyuncu hiç durmaz
                bool poss = _b.LastTeam == p.Team && _b.State != BallState.Dead;
                double idleOut = poss ? 1.2 : 2.5, idleIn = poss ? 0.5 : 1.0;
                if (urg < 1) { idleOut += (Math.Max(idleOut, _c.MatchCalmIdleOut) - idleOut) * (1 - urg); idleIn += (Math.Max(idleIn, _c.MatchCalmIdleIn) - idleIn) * (1 - urg); }   // sakin oyuncu daha geç kıpırdar: hedefi MatchCalmIdleOut m uzaklaşana kadar yürür (≈ 1 m/sn), koşmaz
                if (!actorNow) { if (p.Idle) { if (d > idleOut) p.Idle = false; } else if (d < idleIn) p.Idle = true; } else p.Idle = false;
                // yerinde duran oyuncu çakılı kalmaz: hedefi 0,5 m'den (hücumda 0,35) uzaklaşınca oraya YÜRÜR (≈ 1 m/s, hedefe yaklaşırken daha da yavaş) — savunma hattındaki stoperler blok yavaş kayarken 6–8 sn hiç kıpırdamadan duruyordu
                bool idleWalk = false;
                if (p.Idle) { if (d > (poss ? 0.35 : 0.5)) { idleWalk = true; sprint = false; pace = Math.Min(pace, 0.15); } else d = 0; }   // yürüyüş temposu: azami hızın %15'i ≈ 1 m/s
                // Koşu çeşitliliği: (1) tempo dalgalanması — koşan (sprint dışı) oyuncunun temposu 3 sn'de bir %80–115 arasında değişir (kimi tempolu koşar, kimi ağır); (2) sprint deposu — tam hızda koşan oyuncunun deposu boşalır
                // (hızı en yüksek hızının %70'ini aşarken, Stamina'ya göre 8–12 sn), hızı %78'e iner, yavaş koşarken (%60 altı) 8 sn'de dolar: uzun kovalamada ya da uzun koşuda adam yavaşlar, soluklanınca yeniden hızlanır
                if (!sprint && !holderNow) pace = Math.Min(1.0, pace * p.PaceNoise);
                // Uzaktaki diziliş noktasına giderken hız dalgalanması tek başına sprint başlatmasın.
                // Topa yarışan, markaja koşan veya pas bekleyen oyuncu bu sınıra takılmaz.
                if (!actorNow && !p.Gk && !sprint && _b.State != BallState.Dead)
                    pace = Math.Min(pace, 0.60 + 0.12 * urg);
                double stamina0 = p.A.Fm(Attr.Stamina) / 20.0, tire = Tire(p);
                double spd0 = Math.Sqrt(p.VX * p.VX + p.VY * p.VY);
                // yorgun oyuncunun deposu iki kat hızlı boşalır, yarı hızda dolar; sprint tabanı 0,78 → 0,68 (yorgun presçi / kovalayan belirgin geride kalır)
                if (sprint && spd0 > 0.7 * p.MaxSpeed)
                    p.Burst = Math.Max(0, p.Burst - Dt * 0.10 * (1.3 - 0.6 * stamina0) * (bursting ? 2.0 : 1.0) * (1 + tire) * (1 + 0.24 * p.Load.Fatigue));
                else if (p.Burst < 1 && spd0 < 0.6 * p.MaxSpeed)
                {
                    // Dayanıklılık tüketimi, doğal kondisyon iki efor arasındaki toparlanmayı belirler.
                    double recharge = 0.12 * (1 - 0.5 * tire) * (1 - 0.30 * p.Load.Fatigue) * (1 + 0.022 * (p.A.Fm(Attr.NaturalFitness) - 12));
                    p.Burst = Math.Min(1, p.Burst + Dt * recharge);
                    OnSkillSample?.Invoke(p.P.Id, "NaturalFitness", recharge);
                }
                if (sprint) pace = Math.Min(pace, (p.Chase ? 0.80 : 0.78) - 0.10 * tire + (p.Chase ? 0.20 : 0.22) * p.Burst);   // topa / rakibe koşan (presçi, alıcı) deposu doluyken tam hız, boşalınca %80: yorulan kovalayan geride kalır
                double dribble = p == _b.Holder ? CarrySpeedFactor(p) : 1.0;
                if (bursting) dribble = _tm < p.FreeRunUntil ? Math.Min(1.0, dribble + _c.MatchFreeRunDribble) : Math.Min(0.95, dribble + 0.15);   // topla koşmak yavaştır; iyi sürücü ve hızlı oyuncu daha az yavaşlar (0,66–0,90): hızlı sürücüden yavaş kovalayan kopar, hızlı kovalayan yetişir; serbest koşuda topu önüne atar — sürüş çarpanı +MatchFreeRunDribble (0,22), en çok 1 (tam hız)
                else if (_c.MatchBreakCarry > 0 && p == _b.Holder && !p.Gk && p.Carrying && BreakOn(p.Team) && spd0 > 2.0 && FreeAhead(p, p.VX / spd0, p.VY / spd0, _c.MatchBreakOpen, 4.0)) dribble = Math.Min(0.97, dribble + _c.MatchBreakCarry);   // KONTRA — HIZ: kontrada önü açık sürücü topu önüne atıp koşar (GameConfig.MatchBreakCarry)
                // en yüksek hız: 100 enerjide tam, 72'ye kadar −%4'e kadar ufak düşüş (taze–dinç ayrımı), sonra yorgunlukla −%28'e kadar: 50 enerjide ×0,88, 35'te ×0,80, 20'de ×0,70 — taze giren oyuncu yorgun rakibinden gözle görülür hızlı
                double v = p.MaxSpeed * (1 - 0.04 * (1 - p.Energy / 100.0)) * (1 - 0.28 * tire) * pace * dribble * (_tm < p.BeatenUntil ? 0.45 : 1.0);   // geçilen oyuncu dönerken yavaş
                // Varışta frenle; hız vektörü bir adımda ters dönmesin. Acceleration mevcut hız sınırına ek olarak kalkışı etkiler; yorgun oyuncu ağır kalkar (−%25'e kadar)
                double accel = RunAcceleration(p, tire);
                bool presserNear = p.Chase && _b.Holder != null && _b.Holder.Team != p.Team && Dist(p, _b.Holder) < 3.5;   // topu tutana gelen presçi son 2 m'de frenler (hız ≤ uzaklık / 0,30 sn): üstünden geçip dolanmaz, müdahale menzilinde kalır
                double recede = 0;   // topu tutan presçiden uzaklaşıyorsa (topla kaçıyorsa) fren o hızın üstüne biner: arkadan yetişir, 2,5 m geride takılı kalmaz
                if (presserNear) { double ux = _b.Holder.X - p.X, uy = _b.Holder.Y - p.Y, ul = Math.Sqrt(ux * ux + uy * uy); if (ul > 0.1) recede = Math.Max(0, (_b.Holder.VX * ux + _b.Holder.VY * uy) / ul); }
                // kale önüne gelen pasın alıcısı (varış noktası rakip kaleye 22 m içinde) topla AYNI ANDA varacak hızla koşar: erken varıp durmaz, son adımda frenlemez, varış noktasında durmaz — topun geldiği anda
                // oradan koşarak geçer (kalan süre adımın BAŞINDAN ölçülür: top adımın ortasında gelirse oyuncu aynı hızla noktayı geçer), top ayağına koşusunun içinde gelir (gelişine vuruş)
                double arriveIn = Dt; bool runThrough = false;
                if (p == _b.Receiver && _b.State == BallState.Flight && !_b.IsShot) { double ex = Gx(p.Team, _b.FX1), ey = Gy(p.Team, _b.FY1); if ((ex > 84 && Dist(ex, ey, L, 34) < 22) || p == _runRecv) { arriveIn = Math.Max(0.1, _b.FT1 - (_tm - Dt)); runThrough = true; } }   // koşusunun yoluna pas gelen alıcı da (istek koşusu, ver-kaç — _runRecv) topla aynı anda varır, durmaz
                double wantedSpeed = d < 0.15 || p.Gk && _tm < p.DownUntil || _tm < p.DuelUntil ? 0 : presserNear ? Math.Min(v, recede + d / 0.30) : p.Chase ? Math.Min(v, d / arriveIn) : Math.Min(v, d / (holderNow ? (p.Carrying || _tm <= p.RunOnUntil ? 0.45 : 0.75) : idleWalk ? 1.2 : 0.85));
                double wantVX = d > 0.01 ? dx / d * wantedSpeed : 0, wantVY = d > 0.01 ? dy / d * wantedSpeed : 0;
                if (p == p.Own.Press1 && _b.Holder != null && p.Team != _b.Holder.Team)
                {
                    (wantVX, wantVY) = Contain(p, _b.Holder, wantVX, wantVY);
                    wantedSpeed = Math.Sqrt(wantVX * wantVX + wantVY * wantVY);
                }
                if (FacePlay(p, wantVX, wantVY, d) && wantedSpeed > 0.1)
                {
                    double capped = DefensiveSpeed(p, wantVX, wantVY, wantedSpeed);
                    wantVX *= capped / wantedSpeed;
                    wantVY *= capped / wantedSpeed;
                    wantedSpeed = capped;
                }
                double startVX = p.VX, startVY = p.VY;
                var (mx, my) = Travel(p, wantVX, wantVY, wantedSpeed, accel);
                p.SVX += (p.VX - p.SVX) * 0.55; p.SVY += (p.VY - p.SVY) * 0.55;
                // Sprinti yakındaki hedefe sabitleme. Sadece yavaşlayıp hedefe ulaşan oyuncu durur.
                if (!runThrough && d > 0 && d < 0.8 && p.VX * p.VX + p.VY * p.VY < 1
                    && (mx - dx) * (mx - dx) + (my - dy) * (my - dy) < 0.01)
                { mx = dx; my = dy; p.VX = p.VY = 0; }
                else if (wallMan && d < 0.3) { mx = dx; my = dy; p.VX = p.VY = 0; }   // baraj üyesi yerine basar: sıra düz
                double step = Math.Sqrt(mx * mx + my * my);
                if (holderNow) { p.CarryM += step; if (Diag) DbgDrib[p.Team, 1] += (long)(10 * step); }
                bool outside = p.Throwing || _tm < p.OutsideUntil;   // taç atıcısı çizginin dışında (−1,5 … W + 1,5): atışa kadar ve atıştan sonra 1 sn (içeri yürür, sıçramaz)
            double beforeX = p.X, beforeY = p.Y;
                p.X = Clamp(p.X + mx, 0.2, L - 0.2); p.Y = Clamp(p.Y + my, outside ? -1.5 : 0.2, outside ? W + 1.5 : W - 0.2);
            OnPlayerTravel?.Invoke(p.P.Id, Dist(beforeX, beforeY, p.X, p.Y), _b.State == BallState.Dead);
                p.Sprint = sprint || pace >= 0.85;
                // yorgunluk: koşulan metre, gerçek hıza göre (depar 5,5 m/s+ 0,0034 · koşu 3–5,5 m/s 0,0019 · yürüyüş 0,0012 enerji/m) + 0,0012/sn; Stamina ×0,7–1,3; kaleci ×0,4; maç formu ×1–1,35 (85 altı)
                // ölçek: saha oyuncusu 90 dakikada ~12,7 km koşar (sakin tempo: sürenin yarısı yürüyüş); metre maliyeti × MatchEnergyCostK (1,56): kısa koşu mesafesini dengeler — az koşan oyuncu daha az yorulmaz
                double stamina = p.A.Fm(Attr.Stamina) / 20.0, spd = step / Dt;
                // Karşı presin ek maliyeti yalnız top kaybından sonra prese çıkanlara uygulanır.
                // top bizdeyken koşu × (1 + MatchTempoRunCost × (Tempo − 0,5) × 2) (yalnız 0,5'in üstü: yüksek tempo yorar)
                var dE = _t[p.Team].D;
                bool counterPressing = p.Pressing && _b.State != BallState.Dead && _b.LastTeam != p.Team && dE.CounterPress > 0.5
                    && !Rebuilding(p.Team) && _tm - p.Own.LostAt < 2.0 + 4.0 * dE.CounterPress;
                double cpCost = counterPressing && _c.MatchCpRunCost > 0
                    ? 1 + _c.MatchCpRunCost * Math.Min(1, (dE.CounterPress - 0.5) * 2) : 1.0;
                // Presçinin hız kazanması ve koşu yönünü değiştirmesi, fiili hıza göre ek efor.
                if (p.Pressing && _b.State != BallState.Dead && _b.LastTeam != p.Team && step > 0)
                {
                    double endSpeed = Math.Sqrt(p.VX * p.VX + p.VY * p.VY);
                    double gain = Clamp((endSpeed - spd0) / (5 * Dt), 0, 1);
                    double turn = Clamp((spd0 * endSpeed - startVX * p.VX - startVY * p.VY) / 16, 0, 1);
                    cpCost *= 1 + 0.16 * gain + 0.24 * turn;
                }
                p.Energy = Math.Max(0, p.Energy - (1 - p.Prep.Energy) * p.SharpTire * p.AgeTire * p.BackTire * (step * _c.MatchEnergyCostK * (1 + 0.12 * _t[p.Team].Missing) * (spd > 5.5 ? CostSprint : spd > 3.0 ? CostRun : CostWalk) * (1.3 - 0.6 * stamina) * (p.Gk ? 0.4 : 1.0) * (p.Pressing ? _c.MatchPressRunCost : 1.0) * cpCost * (_b.LastTeam == p.Team ? 1.0 + _c.MatchTempoRunCost * Math.Max(0, (dE.Tempo - 0.5) * 2) : 0.8 + 0.4 * dE.Press) + 0.0012 * Dt));
                if (Diag && !p.Gk) { double kk = spd > 5.5 ? CostSprint : spd > 3.0 ? CostRun : CostWalk; DbgRun[spd > 5.5 ? 0 : spd > 3.0 ? 1 : 2] += step; DbgRun[3] += Dt; DbgRun[4] += step * kk; DbgRun[5] += p.SharpTire * step * (1 + 0.12 * _t[p.Team].Missing) * kk * (1.3 - 0.6 * stamina) * (p.Pressing ? 1.2 : 1.0) * (_b.LastTeam == p.Team ? 1.0 : 0.8 + 0.4 * _t[p.Team].D.Press); DbgRun[6] += p.SharpTire * 0.0012 * Dt; DbgRun[7] += 1.3 - 0.6 * stamina; DbgRun[8] += p.SharpTire; DbgRun[9] += 1; }   // topsuz koşu pres düğmesiyle pahalı (×0,88 … ×1,12: çok pres yapan takım topsuz daha çok yorulur — FM: "has to work harder off the ball"), presçi ayrıca ×1,2 (durup kalkmalı koşu)
            }
            // Yalnızca gerçek yakın teması çöz: büyük daire itmeleri yerine adım başına küçük düzeltme.
            if (_b.State == BallState.Dead && _scorer != null) return;
            if (_b.State == BallState.Held) ShieldCarrier(_b.Holder);
            bool wallUp = _b.State == BallState.Dead && _restart == Restart.FreeKick && _wall.Count > 0;
            for (int i = 0; i < _all.Count; i++)
            {
                var a = _all[i]; if (!a.OnPitch) continue;
                for (int j = i + 1; j < _all.Count; j++)
                {
                    var b = _all[j]; if (!b.OnPitch) continue;
                    if (a.Throwing || b.Throwing) continue;   // taç atıcısı çizginin dışında: temas düzeltmesi onu içeri itmesin
                    double dx = b.X - a.X, dy = b.Y - a.Y, d = Math.Sqrt(dx * dx + dy * dy);
                    double minD = a.Team == b.Team ? 2.2 : 1.4;   // takım arkadaşları birbirine değmez (daire 2,3 m), rakiple omuz omuza olabilir
                    bool aWall = wallUp && _wall.Contains(a), bWall = wallUp && _wall.Contains(b);
                    if (aWall && bWall) minD = 1.2;   // barajda omuz omuza
                    if (d >= minD) continue;
                    if (d < 0.01) { dx = 0.1 * ((i + j) % 2 == 0 ? 1 : -1); dy = 0.1; d = 0.141; }
                    double push = Math.Min(0.30, (minD - d) / 2), ux = dx / d, uy = dy / d;
                    bool aHold = _b.Holder == a || _b.Receiver == a || (aWall && !bWall), bHold = _b.Holder == b || _b.Receiver == b || (bWall && !aWall);   // baraj üyesini barajda olmayan itemez (sıra bozulmaz): yanına gelen iki kat kayar
                    if (_b.State != BallState.Dead)
                    {
                        if (!aHold) { a.SpaceX -= ux * push; a.SpaceY -= uy * push; }
                        if (!bHold) { b.SpaceX += ux * push; b.SpaceY += uy * push; }
                        continue;
                    }
                    if (!aHold) { a.X -= ux * push * (bHold ? 2 : 1); a.Y -= uy * push * (bHold ? 2 : 1); }
                    if (!bHold) { b.X += ux * push * (aHold ? 2 : 1); b.Y += uy * push * (aHold ? 2 : 1); }
                    a.X = Clamp(a.X, 0.2, L - 0.2); a.Y = Clamp(a.Y, 0.2, W - 0.2);
                    b.X = Clamp(b.X, 0.2, L - 0.2); b.Y = Clamp(b.Y, 0.2, W - 0.2);
                }

            }
            if (_b.State != BallState.Dead)
            {
                foreach (var p in _all) if (p.OnPitch) SpaceStep(p);
                ResolveContacts();
            }
        }

        /// <summary>Noktanın (px,py) doğru parçasına (ax,ay)–(bx,by) uzaklığı.</summary>
        private static double SegDist(double px, double py, double ax, double ay, double bx, double by)
        {
            double vx = bx - ax, vy = by - ay, l2 = vx * vx + vy * vy; if (l2 < 1e-6) return Dist(px, py, ax, ay);
            double t = Clamp(((px - ax) * vx + (py - ay) * vy) / l2, 0, 1);
            return Dist(px, py, ax + vx * t, ay + vy * t);
        }

        /// <summary>Sürücünün önü açık mı: koşu yönünde (ux, uy) `ahead` m içinde, yanal `side` m içinde rakip saha oyuncusu yok.</summary>
        private bool FreeAhead(PS p, double ux, double uy, double ahead, double side)
        {
            foreach (var o in _t[1 - p.Team].Pitch) { if (o.Gk) continue; double ox = o.X - p.X, oy = o.Y - p.Y, al = ox * ux + oy * uy; if (al > -1.0 && al < ahead && Math.Abs(-ox * uy + oy * ux) < side) return false; }
            return true;
        }
        /// <summary>Taç arkadaşının en yakın rakibi (kaleci hariç): ölü topta onu 1,5 m kale tarafında bekler (adam alma ölü topta çalışmaz).</summary>
        private PS NearestMarker(PS m) { PS best = null; double bd = 1e9; foreach (var o in _t[1 - m.Team].Pitch) { if (o.Gk) continue; double d = Dist(o, m); if (d < bd) { bd = d; best = o; } } return best; }
        private PS Nearest(int team, double x, double y, double within)
        {
            PS best = null; double bd = within;
            foreach (var p in _t[team].Pitch) { double d = Dist(p.X, p.Y, x, y); if (d < bd) { bd = d; best = p; } }
            return best;
        }

        // =====================================================================
        // Topu tutanın kararı
        // =====================================================================
        /// <summary>Çözümleme kancası (konsol): topu tutanın her kararında seçenekler ve seçilen (tür, kime, havadan, fayda; alıcının takım bakışı x'i).</summary>
        public Action<int, double, double, List<(int kind, double u, double mx, double open, double recv)>, int> OnDecide;
        /// <summary>Ayıklama kancası (konsol koşumu): uçuş sonucu — havadan mı, uçuş uzaklığı, alıcının satırı (−1 yok), varışta alıcı–top ve en yakın rakip–top uzaklığı, sonuç (0 kontrol · 1 hava topu kazanıldı · 2 kaybedildi · 3 kesildi / rakip aldı · 4 boş top · 5 kafa şutu).</summary>
        public Action<bool, double, int, double, double, int, int, double, double, double, double> OnFlightEnd;
        /// <summary>İsteğe bağlı test gözlemi. Oyuncu, ölçüm anahtarı ve o aksiyonun değeri.</summary>
        public Action<int, string, double> OnSkillSample;
        /// <summary>Takım, geometri (duran toplarda taban), pozisyon, vuruş olasılığı, gol aralığı etkin ve kura başarılı.</summary>
        public Action<int, double, double, double, bool, bool> OnShotEstimate;
        /// <summary>İsteğe bağlı analiz. Takım, pas kaynağı, ileri mesafe, uzunluk ve vuruş anı baskısı.</summary>
        public Action<int, string, double, double, double> OnPassAttempt;
        private void SamplePass(PS p, double x, double y, string kind)
        {
            OnPassAttempt?.Invoke(p.Team, kind, Gx(p.Team, x) - Gx(p.Team, p.X),
                Dist(p.X, p.Y, x, y), ClosingPressure(p));
        }
        /// <summary>Yürüyüş dahil sınır sonrası gerçek adım. Yerleşim sıçramaları ve temas düzeltmesi hariç.</summary>
        public Action<int, double, bool> OnPlayerTravel;
        /// <summary>Kalibrasyon için ceza alanı dışı, kaleci konumundan önceki taban ve eski ceza sütunu (artık sıfır). Geç ofsayt hariç.</summary>
        public Action<bool, double, double> OnShotContext;
        /// <summary>Analiz için isabetli şutun kale merkezinden yatay sapması, yüksekliği ve hızı.
        /// Yerleşim önceden üretilmediyse yükseklik ve hız -1. Sonuca göre çizilen yolu kullanma.</summary>
        public Action<double, double, double, bool> OnTargetTrajectory;
        private bool _thru;   // ayıklama: son uçuş yerden ara pas mı
        /// <summary>Koşu enerjisi (enerji / metre, gerçek hıza göre): depar 5,5 m/s+ · koşu 3–5,5 m/s · yürüyüş. Motor saha oyuncusuna 90 dakikada ~18 km koşturur (gerçek maçta ~11 km), bu yüzden metre başı değer
        /// gerçek maçtakinin yarısıdır (eski 0,0068 / 0,0038 / 0,0024 ile maç sonu enerjisi ~16'ya, oyuncuların yarısı 15'in altına iniyordu): maç formu yerinde, ortalama Stamina'lı oyuncu 100'den ~58'e iner.</summary>
        private const double CostSprint = 0.0034, CostRun = 0.0019, CostWalk = 0.0012;
        public readonly double[] DbgRun = new double[10];   // ayıklama (Diag): saha oyuncusu koşusu — metre (depar / koşu / yürüyüş), saniye, ham enerji (metre × hız katsayısı), çarpanlı koşu enerjisi, taban enerji, Stamina çarpanı toplamı, form çarpanı toplamı, adım sayısı
        public readonly int[] DbgCross = new int[10];
        /// <summary>Ayıklama (Diag), genişlik talimatı ölçümü — takım başına: 0 kısa pas (&lt; 12 m) · 1 orta (12–25) · 2 uzun (&gt; 25) · 3 kanat değişimi denemesi (yanal ≥ 25 m) · 4 tamamlanan kanat değişimi ·
        /// 5 top kaybından 5 sn içinde rakip yarı sahasında geri kazanma · 6 rakip yarı sahasındaki top kaybı (5'in paydası) · 7 rakip yarı sahasında pas kararı sayısı; DbgWd: 0 holder'a en yakın rakip (m, 7'nin toplamı) ·
        /// 1 rakip savunma bloğunun eni (son 4 saha oyuncusunun yanal yayılımı, m) · 2 o anda 10 m içindeki takım arkadaşı sayısı.</summary>
        public readonly long[,] DbgWidth = new long[2, 12]; public readonly double[,] DbgWd = new double[2, 4];
        /// <summary>Ayıklama (Diag), kontra — takım başına: 0 kendi yarı sahasında canlı top kazanma · 1 12 sn içinde son üçlüğe giriş · 2 15 sn içinde şut · 3 o şutların xG × 1000.</summary>
        public readonly long[,] DbgCounter = new long[2, 4]; private bool _cntOwnHalf;
        /// <summary>Tanı: son üçlüğe giriş koridoru (sol / orta / sağ, takım bakışı) — hücum odağı ölçümü.</summary>
        public readonly long[,] DbgLane = new long[2, 3];
        /// <summary>Tanı: ara pas denemesi (yerden / aşırtma) — pas alımı ölçümü.</summary>
        public readonly long[,] DbgThru = new long[2, 2];
        /// <summary>Ayıklama (Diag), tempo — takım başına: 0 top bırakma (pas / ara pas / orta / şut; kaleci ve duran top dışı) · 1 3 sn'den uzun tutuş · 2 tutuşta müdahaleyle kaybedilen top · 3 son üçlüğe giriş · 4 şut anında şutörle kale arasındaki (|y − 34| &lt; 20) rakip saha oyuncusu toplamı · 5 aceleye gelen pas · 6 rakip yarı sahasında bekleme kararı · 7 rakip yarı sahasında karar sayısı · 8 tamamlanan aceleye gelen pas; DbgTp: 0 tutuş süresi toplamı (sn) · 1 sahiplik başından son üçlüğe girişe geçen süre toplamı (sn) · 2 pas hızı toplamı (m/s) · 3 pas sayısı.</summary>
        public readonly long[,] DbgTempo = new long[2, 10]; public readonly double[,] DbgTp = new double[2, 4];
        /// <summary>Ayıklama (Diag), direktlik — takım başına: 0 kendi üçlüğünde (&lt; 35 m) canlı top kaybı · 1 orta üçlükte · 2 son üçlükte · 3 kendi üçlüğündeki kaybın 10 sn içinde yenen şut · 4 o şutların xG × 1000 · 5 son üçlüğe girişte topun gerisindeki rakip saha oyuncusu toplamı · 6 topu kazandıktan sonra ilk 8 sn'de son üçlüğe giriş · 7 havadan pasta hava düellosu · 8 kazanılan.</summary>
        public readonly long[,] DbgDir = new long[2, 14];
        /// <summary>Ayıklama (Diag), çalım — takım başına: 0 taşıma kararı · 1 sürülen metre toplamı (×10) · 2 çalım (yön kırma) denemesi · 3 kazanılan · 4 sürerken müdahaleyle kaybedilen top · 5 kazanılan faul · 6 kazanılan çalımdan 6 sn içinde şut · 7 o şutların xG × 1000.</summary>
        public readonly long[,] DbgDrib = new long[2, 8]; private double _dribWinAt = -1e9; private int _dribWinTeam = -1; private double _dirLostAt = -1e9; private int _dirLostTeam = -1;
        private void DiagRelease(PS h) { if (h.Gk || h.MustPass) return; double ht = _tm - h.ReceivedAt; DbgTempo[h.Team, 0]++; DbgTp[h.Team, 0] += ht; if (ht > 3.0) DbgTempo[h.Team, 1]++; }
        private void DiagEntry(int team, double tx) { DbgTempo[team, 3]++; DbgTp[team, 1] += _tm - _chain.StartSecond; int back = 0; foreach (var q in _t[1 - team].Pitch) if (!q.Gk && Gx(team, q.X) > tx) back++; DbgDir[team, 5] += back; if (_tm - _chain.StartSecond <= 8) DbgDir[team, 6]++; int own = 0; foreach (var q in _t[team].Pitch) if (!q.Gk && Gx(team, q.X) > 66) own++; DbgDir[team, 9] += own; }
        private void DiagShot(PS sh) { int back = 0; double sx = Gx(sh.Team, sh.X); foreach (var q in _t[1 - sh.Team].Pitch) { if (q.Gk) continue; if (Gx(sh.Team, q.X) > sx && Math.Abs(Gy(sh.Team, q.Y) - 34) < 20) back++; } DbgTempo[sh.Team, 4] += back; }
        // DbgWidth 8 rakip yarı sahasında orta koridora (|y − 34| &lt; 14) pas · 9 tamamlanan · 10 rakip yarı sahasında çalım denemesi · 11 başarılı   // ayıklama: ortaların varış sonucu (0 kontrol · 1 hava topu kazanıldı · 2 hava topu kaybedildi · 3 rakip aldı · 4 boş top; +5 yerden orta)
        private void FlightEnd(int code, double dr = -1, double dopp = -1) { if (_b.IsCross && code >= 0 && code < 5) DbgCross[code + (_b.Lofted ? 0 : 5)]++; if (OnFlightEnd != null && !_b.IsShot && !_b.IsCross) OnFlightEnd(_b.Lofted || _b.Chip, Dist(_b.FX0, _b.FY0, _b.FX1, _b.FY1), _b.Receiver?.Row ?? -1, dr, dopp, code, _b.Passer == null ? -1 : _b.Passer.Gk ? 1 : _b.Chip ? 2 : _thru ? 3 : 0, _b.Passer == null ? -1 : Gx(_b.Passer.Team, _b.FX0), Gx(_b.LastTeam, _b.FX1), Gy(_b.LastTeam, _b.FY1) - 34, Gy(_b.LastTeam, _b.FY0) - 34); }   // y'ler işaretli (orta çizgiden sapma): kanat değişimi ölçülebilsin
        /// <summary>Çalım: topla süren oyuncu (orta / son üçlükte, kendi 40 m'si dışında), 2,6 m içinde yanında ya da arkasında kovalayan rakip varken, 8 sn'de bir, Dribbling'e göre %5–25 olasılıkla yön kırar:
        /// taşıma (Carry) bileşiği ile rakibin savunma bileşiği düellosu (sürücüye +0,3 logit ilk hamle payı). Kazanırsa rakip 1 sn "geçilmiş" (yavaş, dönemez), sürücü koridorların en açığına — kaleye yakın olana — 8 m kararlı sürüşle koşar;
        /// kaybederse top rakibin ayağına / açığa çıkar (%50). İkili mücadele olayı yazılır (Success = hücumcu kazandı); puan ±0,03 / −0,02.</summary>

        // Bir önceki fiziksel mücadelenin etkisi kısa sürede söner. Yanından geçilen oyuncu buna dahil değildir.
        private double RecoveryLoad(PS h)
        {
            if (_tm - h.LastChallenge >= 2.5) return 0;
            double balance = (h.A.Fm(Attr.Balance) + h.A.Fm(Attr.Agility)) / 40.0;
            double recovery = 1.05 + 0.8 * (1 - balance) + 0.6 * Tire(h);
            return Clamp(1 - (_tm - h.LastChallenge) / recovery, 0, 1) * (1.15 - 0.5 * balance);
        }

        private double TackleTiming(PS h, PS d)
        {
            if (_tm - h.TapAt > Dt) return 0;
            double reach = Dist(d.X, d.Y, _b.X, _b.Y);
            double gap = Dist(h.X, h.Y, _b.X, _b.Y);
            return Clamp((gap - 1.1) * 0.8 + (0.9 - reach) * 0.7, -1, 1);
        }

        // Omuzla aldatmada iki çıkışı da kontrol et. Savunmacının basış yönü ters tarafı açabilir.
        private (double x, double y, double wrongWay) FeintRoute(PS h, PS d, TS opp, double speed)
        {
            double ux = h.VX / speed, uy = h.VY / speed;
            double across = ux * (d.Y - h.Y) - uy * (d.X - h.X);
            double momentum = ux * d.VY - uy * d.VX;
            double best = double.NegativeInfinity;
            (double x, double y, double wrongWay) route = default;
            for (int side = -1; side <= 1; side += 2)
            {
                double x = h.X + 3.4 * ux - 2.5 * side * uy, y = h.Y + 3.4 * uy + 2.5 * side * ux;
                if (x < 1 || x > L - 1 || y < 1 || y > W - 1 || Nearest(h.Team, x, y, 1.7) != null) continue;
                double room = PredictedRoom(opp, x, y, 0.7);
                if (room < 1.9) continue;
                double wrongWay = Clamp(-side * momentum / 4, -1, 1);
                double score = Math.Min(4, room) - side * across + 1.3 * wrongWay;
                if (score > best) { best = score; route = (x, y, wrongWay); }
            }
            return route;
        }

        private static double FeintIntent(PS h, double wrongWay)
        {
            double skill = (2 * h.A.Fm(Attr.Dribbling) + h.A.Fm(Attr.Flair) + h.A.Fm(Attr.Agility)) / 80.0;
            double role = h.WideAtt ? 1.18 : h.Row >= 3 ? 0.68 : h.Row == 2 ? 0.90 : 1;
            return Clamp((0.04 + 0.19 * skill) * role * (0.6 + 0.8 * h.Own.D.Dribble)
                * (1 + 0.42 * wrongWay) * (1 - 0.42 * Tire(h)), 0, 0.55);
        }

        private bool TryFeint(PS h, TS t, TS opp, double hx, double hy)
        {
            if (!h.Carrying || h.Gk || _restart != Restart.None || _tm < h.FeintCd || hx < 40) return false;
            double hv = Math.Sqrt(h.VX * h.VX + h.VY * h.VY); if (hv < 2.0) return false;
            PS ch = null; double bd = 2.6;
            foreach (var o in opp.Pitch)
            {
                if (o.Gk || _tm < o.BeatenUntil) continue;
                double d = Dist(o, h); if (d >= bd) continue;
                double along = ((o.X - h.X) * h.VX + (o.Y - h.Y) * h.VY) / (hv * Math.Max(0.1, d));   // koşu yönünde rakibin yeri: önde (> 0,7) ise çalım değil ikili mücadele / karar
                if (along < -0.65 && (o.VX * h.VX + o.VY * h.VY) <= hv * hv) continue;
                bd = d; ch = o;
            }
            if (ch == null) return false;
            var exit = FeintRoute(h, ch, opp, hv);
            if (exit.x == 0) return false;
            h.FeintCd = _tm + 1.2 + 0.8 * Tire(h);
            if (Rnd() > FeintIntent(h, exit.wrongWay)) return false;
            double A = Eff(h, 0.60 * h.Comp[(int)Comp.Carry] + 0.18 * h.A.Fm(Attr.Balance)
                + 0.12 * h.A.Fm(Attr.Agility) + 0.10 * h.A.Fm(Attr.Flair));
            double Dd = Eff(ch, 0.78 * ch.Comp[(int)Comp.Defend] + 0.22 * ch.A.Fm(Attr.Anticipation));
            A += 2.6 * exit.wrongWay - 3.5 * RecoveryLoad(h);
            double pWin = Math.Min(_c.MatchDribbleWinMax, MatchRatings.Logistic(MatchRatings.Logit(0.50) + _c.MatchDuelSlope * (A - Dd) + _c.MatchDribbleBias));
            OnSkillSample?.Invoke(h.P.Id, "Balance", pWin);
            bool win = Rnd() < pWin;
            if (Diag && hx > 52.5) { DbgWidth[h.Team, 10]++; if (win) DbgWidth[h.Team, 11]++; }
            if (Diag) { DbgDrib[h.Team, 2]++; DbgP(h, 9); if (win) { DbgDrib[h.Team, 3]++; DbgP(h, 10); _dribWinAt = _tm; _dribWinTeam = h.Team; } }
            var lane = LaneOf(h.Team, h.Y); var phase = PhaseOf(h.Team, h.X);
            if (win)
            {
                ErrorReaction(ch, h.X, h.Y, false);
                ch.BeatenUntil = _tm + StumbleTime(ch, h, 0.85 + 0.35 * exit.wrongWay); StartPursuit(ch, h); h.Rec.DuelsWon++; ch.Rec.DuelsLost++; h.Rec.Points += 0.03; ch.Rec.Points -= 0.02; h.BeatN++; h.LastChallenge = _tm; _passFront.Remove(ch);
                // yön kırma: açık koridorlardan kaleye en yakın olanı (CarryPoint zaten kaleye yönelimi ödüllendirir), 8 m kararlı sürüş
                h.TX = exit.x; h.TY = exit.y; h.NextDecision = _tm + 1.2; h.Carrying = true; h.Committed = true;
                Emit(MatchEventType.Tackle, h.Team, lane: lane, phase: phase, player: h.P.Id, other: ch.P.Id, success: true, text: _chain != null && _chain.Highlight >= 1 ? $"{Surname(h.P.Name)} skips past {Surname(ch.P.Name)}" : "");
            }
            else
            {
                CreditCover(ch, h);
                ch.Rec.DuelsWon++; h.Rec.DuelsLost++; ch.Rec.Points += 0.03; h.Rec.Points -= 0.02; opp.Stats.Tackles++; opp.Stats.TacklesWon++; if (Diag) DbgTempo[h.Team, 2]++;
                h.BeatenUntil = _tm + 1.0; h.TackleCd = _tm + 3.0;
                Emit(MatchEventType.Tackle, h.Team, lane: lane, phase: phase, player: h.P.Id, other: ch.P.Id, success: false, text: _chain != null && _chain.Highlight >= 1 ? $"{Surname(ch.P.Name)} reads the feint and takes the ball off {Surname(h.P.Name)}" : "");
                { var sq = Squirt(); DefenderWon(ch, Range(_c.MatchTackleKeep, 0.5), sq.vx, sq.vy, 7); }
            }
            return true;
        }

        /// <summary>KALECİYİ ÇALIMLAMA (karar): kaleciyle karşı karşıya kalan oyuncu (IsOneOnOne), kaleci önünde ve MatchOneOnOneShootDist'in üst sınırı içindeyken, sahiplikte bir kez, MatchRoundTry aralığında
        /// (Dribbling + Flair 8 → alt uç, 18 → üst uç; çalım talimatı ×0,6–1,4) kaleciyi geçmeyi dener. Düello: sürüş bileşiği − kalecinin kurtarış bileşiği, eşitte MatchRoundBase (MatchDuelSlope).
        /// Kazanırsa kaleci 2 sn geçilmiş sayılır, oyuncu kalecinin yanından (kendi tarafına 3 m, kaleciyi 1,5 m geçerek) kararlı sürer ve sonraki kararında boş kaleye vurur (RoundedUntil — Shoot:
        /// isabet MatchRoundFinish); kaybederse kaleci topu ayağından alır. İkili mücadele olayı yazılır (ekranda iki daire vurgulanır).</summary>
        private bool TryRoundKeeper(PS h, TS t, TS opp, double hx, double hy)
        {
            if (h.Gk || h.MustPass || _restart != Restart.None || _tm < h.RoundCd || hx <= 84) return false;
            var gk = opp.Gk; if (gk == null || !KeeperReady(gk)) return false;
            var rs = _c.MatchOneOnOneShootDist; double reach = rs != null && rs.Length > 0 ? rs[rs.Length - 1] : 9;
            double gd = Dist(gk, h), gkx = Gx(h.Team, gk.X), gky = Gy(h.Team, gk.Y);
            if (gkx <= hx + 1.0 || gd > reach || gd < 2.0) return false;   // kaleci önünde ve menzilde (dibindeyse çalım için geç: şut)
            if (!IsOneOnOne(h, hx, Dist(hx, hy, L, 34))) return false;
            h.RoundCd = _tm + 20.0;
            double skill = (h.A.Fm(Attr.Dribbling) + h.A.Fm(Attr.Flair)) / 2.0;
            double pTry = LerpC(_c.MatchRoundTry, new[] { 8.0, 18.0 }, skill, 0) * (0.6 + 0.8 * t.D.Dribble);
            if (Rnd() > pTry) return false;
            double A = Eff(h, h.Comp[(int)Comp.Carry]), G = Eff(gk, gk.Comp[(int)Comp.GkStop]);
            bool win = Rnd() < MatchRatings.Logistic(MatchRatings.Logit(Clamp(_c.MatchRoundBase, 0.05, 0.95)) + _c.MatchDuelSlope * (A - G));
            _duelA = h.P.Id; _duelB = gk.P.Id;
            var lane = LaneOf(h.Team, h.Y); var phase = PhaseOf(h.Team, h.X);
            if (_chain != null) _chain.Highlight = Math.Max(_chain.Highlight, 3);   // kaleciyle bire bir hamle her zaman haylayt
            if (win)
            {
                gk.BeatenUntil = _tm + 2.0; h.Rec.DuelsWon++; gk.Rec.DuelsLost++; h.Rec.Points += 0.05; gk.Rec.Points -= 0.03;
                double side = Math.Abs(hy - gky) < 0.3 ? (Rnd() < 0.5 ? 1 : -1) : hy > gky ? 1 : -1;   // kalecinin hangi yanındaysa o yandan geçer
                double nx = Clamp(gkx + 1.5, hx + 1.0, L - 2.5), ny = Clamp(gky + side * 3.0, 34 - 10, 34 + 10);
                h.TX = Gx(h.Team, nx); h.TY = Gy(h.Team, ny); h.Carrying = true; h.Committed = true; h.BurstUntil = _tm + 1.0;
                h.NextDecision = _tm + Clamp(Dist(hx, hy, nx, ny) / 6.5, 0.5, 1.0); h.RoundedUntil = h.NextDecision + 1.5;
                Emit(MatchEventType.Tackle, h.Team, lane: lane, phase: phase, player: h.P.Id, other: gk.P.Id, success: true, text: $"{Surname(h.P.Name)} rounds {Surname(gk.P.Name)}!");
            }
            else
            {
                gk.Rec.DuelsWon++; h.Rec.DuelsLost++; gk.Rec.Points += 0.10; h.Rec.Points -= 0.05; Bump(gk, 0.10); Bump(h, -0.15);
                h.BeatenUntil = _tm + 1.0; h.TackleCd = _tm + 3.0;
                Emit(MatchEventType.Tackle, h.Team, lane: lane, phase: phase, player: h.P.Id, other: gk.P.Id, success: false, text: $"{Surname(h.P.Name)} tries to go round {Surname(gk.P.Name)} — the keeper smothers the ball");
                _intercept = gk.P.Id; Gain(gk, true);
            }
            return true;
        }

        /// <summary>Taşıma koridoru: beş açıda (±56°) önce 7 m'lik koridor ölçülür; koridor açıksa koşu uzar (alan 1 → 14 m: uzun sürüş), kapalıysa kısa kalır.</summary>
        private (double x, double y, double space) CarryPoint(PS h, TS opp)
        {
            int ti = h.Team; double hx = Gx(ti, h.X), hy = Gy(ti, h.Y);
            double best = double.NegativeInfinity, bx = hx, by = hy, bestSpace = 0;
            for (int i = -2; i <= 2; i++)
            {
                double angle = i * 28 * Math.PI / 180, cx = Clamp(hx + DMath.Cos(angle) * 7, 2, L - 2), cy = Clamp(hy + DMath.Sin(angle) * 7, 2, W - 2);
                if (Dist(hx, hy, cx, cy) < 2) continue;   // çizgide yerinde koşma seçeneği oluşmasın
                double room = 8;
                foreach (var o in opp.Pitch)
                {
                    double ox = Gx(ti, o.X), oy = Gy(ti, o.Y);
                    // Arkada kalan rakip yolu kapatmaz; yolun başındaki ve sonundaki rakipler hesaba katılır.
                    if (ox < hx - 1.0) continue;
                    room = Math.Min(room, SegDist(ox, oy, hx, hy, cx, cy));
                }
                double space = Clamp((room - 1.0) / 3.5, 0, 1);   // 1 m'de kapalı, 4,5 m'de tam açık
                // kaleye yönelim: son üçlükte (60 m+) açık koridor kaleye bakıyorsa primli — kanattaki sürücü yanında engel yokken dümdüz çizgi dibine koşmaz, içeri kırıp kaleye yönelir
                double gdx = L - hx, gdy = 34 - hy, gdl = Math.Sqrt(gdx * gdx + gdy * gdy), align = gdl < 1 ? 0 : (DMath.Cos(angle) * gdx + DMath.Sin(angle) * gdy) / gdl;
                // içeri kırma: kanat hücumcusu son üçlükte (66–94 m), kenardayken (orta çizgiye 10 m+) içeri (orta çizgiye doğru) giden koridora prim — koridor yarı açıksa bile çizgi dibine inmek yerine yarı alana kırar, oradan şut (§11.5 içeri kırma şutu);
                // koridor kapalıysa (alan < 0,3) prim erir, kanat çizgi boyunca sürer. Ölçü: kanatların son üçlük kararlarının %75'i kenarda, %18'i yarı alandaydı; kanat maçta 1–2 şut atıyordu (gerçek 3–4)
                double inward = h.WideAtt && hx > 66 && hx < 94 && Math.Abs(hy - 34) > 10 ? 0.40 * Math.Max(0, DMath.Sin(angle) * (hy < 34 ? 1 : -1)) * (0.4 + 0.6 * space) : 0;
                double score = space + 0.12 * (cx - hx) / 7 - 0.03 * Math.Abs(i) + (hx > 60 ? 0.22 : 0.06) * Math.Max(0, align) * space + inward;
                if (score > best)
                {
                    // açık koridorda koşu uzar: 7 m'nin ötesi de boşsa 14 m'ye kadar (uzun sürüş)
                    double len = 7;
                    if (space > 0.45)
                    {
                        double fx = Clamp(hx + DMath.Cos(angle) * 14, 2, L - 2), fy = Clamp(hy + DMath.Sin(angle) * 14, 2, W - 2), room2 = 8;
                        foreach (var o in opp.Pitch) { double ox = Gx(ti, o.X), oy = Gy(ti, o.Y); if (ox < hx - 1.0) continue; room2 = Math.Min(room2, SegDist(ox, oy, cx, cy, fx, fy)); }
                        len = room2 > 4 ? 14 : room2 > 2.5 ? 10 : 7;
                    }
                    best = score; bx = Clamp(hx + DMath.Cos(angle) * len, 2, L - 2); by = Clamp(hy + DMath.Sin(angle) * len, 2, W - 2); bestSpace = space;
                }
            }
            return (bx, by, bestSpace);
        }

        /// <summary>Topla hareketi sürdürecek güvenli yön (her yöne sekiz aday, 4 m): rakiplerden uzak, geriye de olur; ileri hafif primli. Topu tutan hiçbir zaman dikilmez.</summary>
        private (double x, double y) SafeDrift(PS h, TS opp, double len, double forwardBias = 0.3, bool allowForward = true)
        {
            int ti = h.Team; double hx = Gx(ti, h.X), hy = Gy(ti, h.Y);
            double best = double.NegativeInfinity, bx = hx + 1, by = hy;
            for (int k = 0; k < 8; k++)
            {
                double angle = k * Math.PI / 4, cx = Clamp(hx + DMath.Cos(angle) * len, 2, L - 2), cy = Clamp(hy + DMath.Sin(angle) * len, 2, W - 2);
                if (Dist(hx, hy, cx, cy) < 1.5) continue;
                if (!allowForward && DMath.Cos(angle) > 0.5) continue;   // ileri yönler kapalı (yana / geriye kontrol)
                double room = 9, mate = 9;
                foreach (var o in opp.Pitch) room = Math.Min(room, SegDist(o.X, o.Y, Gx(ti, hx), Gy(ti, hy), Gx(ti, cx), Gy(ti, cy)));
                foreach (var q in _t[ti].Pitch) if (q != h) mate = Math.Min(mate, Dist(q.X, q.Y, Gx(ti, cx), Gy(ti, cy)));
                double score = Math.Min(room, 6) + forwardBias * DMath.Cos(angle) - (cx < 8 ? 3 : 0) - Math.Max(0, 5 - mate) * 0.8;   // yön serbest (ileri hafif primli), kendi kale önüne geri sürme yok, takım arkadaşının dibine sürüklenme yok
                if (score > best) { best = score; bx = cx; by = cy; }
            }
            return (bx, by);
        }

        /// <summary>Ara pas: alıcının hattın arkasındaki koşu noktasına yerden pas (alıcı koşarak buluşur; pas anında ofsayt kontrolü — MarkOffside).</summary>
        private void ThroughBall(PS h, PS m, bool chip, bool restart)
        {
            if (Diag) DbgThru[h.Team, chip ? 1 : 0]++;
            double mx = Gx(h.Team, m.X);
            var point = ThroughAim(h, m, HighLine(OffsideLine(h.Team)), chip);
            double run = point.run;
            double pressure = restart ? 0 : ClosingPressure(h);
            double errT = (0.5 + 1.1 * (1 - Execution(h, h.Comp[(int)Comp.Create], pressure) / 20.0))
                * (1 + _c.MatchReceptionErr * Clamp((run - 5) / 14, 0, 1));
            errT *= 1 + 0.018 * (12 - h.A.Fm(Attr.Technique));
            // Aşırtma pasın boyuna hatası oyun kurma becerisine ve 20 metreyi aşan mesafeye bağlı.
            // Yerden ara pasın şiddeti de sapabilir. Uzaklık ve koşu payı büyüdükçe
            // zamanlama güçleşir. Mevcut boyuna hata kurasını her iki pas türü paylaşır.
            double length = Dist(h.X, h.Y, Gx(h.Team, mx + run), point.y);
            double passing = Clamp(Execution(h, h.A.Fm(Attr.Passing), pressure), 1, 20);
            double errL = chip
                ? 1.5 + 2.5 * (1.0 - Execution(h, h.Comp[(int)Comp.BuildUp], pressure) / 20.0) + 0.06 * Math.Max(0, Dist(h.X, h.Y, Gx(h.Team, mx + run), m.Y) - 20)
                : (0.25 + 0.027 * length + 0.055 * run) * (1.65 - 0.065 * passing);
            if (!restart && !h.Gk)
            {
                double scale = DeliveryError(h) * (1 + 0.22 * FootCost(h, Gx(h.Team, mx + run), point.y, ClosingPressure(h)));
                errT *= scale; errL *= scale;
            }
            double tx = Gx(h.Team, Clamp(mx + run + Gauss() * errL, mx - 2, L + 3)), ty = Clamp(point.y + Gauss() * errT, 1, W - 1);
            MarkOffside(h, m);
            var t = _t[h.Team]; t.Passes++; if (KeepFrames) PassLog.Add(((float)_tm, (byte)h.Team, false)); if (Diag) DbgFirstPass(h, Dist(h.X, h.Y, tx, ty));
            _b.Switch = false; _b.Central = false; _b.Rushed = false; if (Diag) DiagPass(h, m);
            double d = Dist(h.X, h.Y, tx, ty); double speed = (chip ? 15.0 : Clamp(13.0 + 0.12 * d, 12, 20)) * BallK;
            SamplePass(h, tx, ty, restart ? "restart" : "through");
            _b.State = BallState.Flight; _b.Holder = null; _b.FX0 = _b.X; _b.FY0 = _b.Y; _b.FX1 = tx; _b.FY1 = ty; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max(0.4 / BallK, d / speed);
            _b.Lofted = false; _b.Chip = chip; _b.IsShot = false; _b.IsCross = false; _b.Throw = false; _b.Receiver = m; _b.Passer = h; _b.LastTeam = h.Team; _kick = true; _thru = !chip;
            _b.PressedBy = restart ? null : PressAtRelease(h);
            _runRecv = run > 1 ? m : null;
            h.TX = h.X; h.TY = h.Y;
        }

        // Karar, pasın çıkış noktasına ve o andaki gerçek oyuncu konumlarına dayanır.
        // Yalnızca aday işaretlenir. Topa katılım ve geç bayrak Gain / FlightResolve'da değerlendirilir.
        private void MarkOffside(PS h, PS m)
        {
            ClearOffside();
            bool goalKick = _gkKick == h;
            _gkKick = null;
            if (goalKick || _lateP != null) return;
            double line = Math.Max(L / 2, Math.Max(Gx(h.Team, _b.X), OffsideLine(h.Team)));
            if (Diag && m != null)
            {
                double delta = Gx(h.Team, m.X) - line;
                DbgOne[10]++; DbgOne[11] += delta; if (delta > -2) DbgOne[12]++;
            }
            // Pasın hedefi değişebilir. Pasif oyuncu yalnızca oyuna katılırsa cezalandırılır.
            foreach (var q in h.Own.Pitch)
            {
                if (q == h) continue;
                double margin = Gx(h.Team, q.X) - line;
                if (margin <= 0.3) continue;
                _offPositions.Add((q, q.X, q.Y, margin));
                if (q != m) continue;
                if (Diag) DbgOne[13]++;
                OffsideFlagged[h.Team]++;
                _offP = q; _offX = q.X; _offY = q.Y; _offMargin = margin;
            }
        }

        private void ClearOffside()
        {
            _offPositions.Clear();
            _offP = null;
        }

        private bool OffsideTouch(PS p)
        {
            foreach (var at in _offPositions)
            {
                if (at.player != p) continue;
                if (_offP != p) OffsideFlagged[p.Team]++;
                _offP = p; _offX = at.x; _offY = at.y; _offMargin = at.margin;
                if (!LateRoll(p)) { OffsideCall(); return true; }
                LateStart();
                break;
            }
            return false;
        }

        /// <summary>Ofsayt düdüğü: işaretli alıcı topla buluştu (bayrak hemen kalkar). Olay ve rakibe, alıcının pas anındaki yerinden serbest vuruş.</summary>
        private void OffsideCall()
        {
            var m = _offP; ClearOffside(); if (m == null) return;
            OffsideWhistle(m, _offX, _offY, _offMargin, false);
        }

        /// <summary>Bayrak geç mi kalkacak: ofsayttaki oyuncu topla gol bölgesinde (rakip kaleye MatchOffsideLateZone m içinde) buluştuysa %MatchOffsideLatePct — yardımcı hakem atağın sonunu bekler; daha geride hemen çalınır.</summary>
        private bool LateRoll(PS p) => Gx(p.Team, p.X) > L - _c.MatchOffsideLateZone && Rnd() < _c.MatchOffsideLatePct / 100.0;

        /// <summary>Geç bayrak başlar: ofsayttaki oyuncu topu aldı, bayrak kalkmadı — atak MatchOffsideLateSeconds sn'ye kadar sürer (gol olursa iptal; top ölürse ya da süre dolarsa ofsayt; rakip kaparsa oyun sürer).</summary>
        private void LateStart()
        {
            _lateP = _offP; _lateX = _offX; _lateY = _offY; _lateMargin = _offMargin; _lateUntil = _tm + Math.Max(1.0, _c.MatchOffsideLateSeconds); ClearOffside();
        }

        /// <summary>Geç bayrağın düdüğü: goal = top ağlardaydı (gol iptal).</summary>
        private void LateCall(bool goal)
        {
            var m = _lateP; _lateP = null; _offGoal = false; _offGoalAt = -1;
            if (goal) _scorer = null;   // sevinç yarıda kalır
            if (m == null) { if (goal && _lastShotTeam >= 0) SetRestart(Restart.GoalKick, 1 - _lastShotTeam, Gx(1 - _lastShotTeam, 5.5), 34, 4.0); return; }   // güvence: top ağda kalmaz
            OffsideWhistle(m, _lateX, _lateY, _lateMargin, goal);
        }

        /// <summary>Her adım: iptal edilecek gol ağdaysa düdük saatini bekler (top ağa girdikten 1,5 sn sonra); geç bayrağın süresi dolduysa (şut uçuşta değilken) ofsaytı çalar.</summary>
        private void LateOffsideTick()
        {
            if (_offGoalAt >= 0) { if (_tm >= _offGoalAt) LateCall(true); return; }
            if (_lateP == null || _offGoal) return;
            if (_tm >= _lateUntil && !(_b.State == BallState.Flight && _b.IsShot) && _b.State != BallState.Dead) LateCall(false);
        }

        /// <summary>Ofsayt olayı (Offside: takım = ofsayta düşen, oyuncu = alıcı, öteki = pası veren — biliniyorsa; Margin = hattın ötesindeki pay; Success = gol iptal edildi) ve rakibin serbest vuruşu.</summary>
        private void OffsideWhistle(PS m, double x, double y, double margin, bool goal)
        {
            _t[m.Team].Stats.Offsides++;
            Emit(MatchEventType.Offside, m.Team, lane: LaneOf(m.Team, y), phase: PhaseOf(m.Team, x), player: m.P.Id, other: !goal && _b.Passer != null && _b.Passer.Team == m.Team && _b.Passer != m ? _b.Passer.P.Id : -1, success: goal,
                text: goal ? $"Goal disallowed — offside: {Surname(m.P.Name)}" : $"Offside: {Surname(m.P.Name)}");
            _r.Events[_r.Events.Count - 1].Margin = margin;
            SetRestart(Restart.FreeKick, 1 - m.Team, x, y, 3.0);
        }

        /// <summary>Yerden pas koridoru: kesme menziliyle uyumlu risk, 3,5 m'den sonra açık hat.</summary>
        private static double GroundLaneOpen(double distance) => distance < 2.0 ? 0.0 : Clamp((distance - 2.0) / 3.5, 0, 1);   // 2 m içinde rakip = gövde + uzanma: kapalı; 5,5 m'de tam açık

        /// <summary>Pas hattının açıklığı (noktaya): rakiplerin doğruya en yakın uzaklığı.</summary>
        /// <summary>Bir noktaya yerden pas hattının açıklığı (destek noktası seçimi, ara pas): <see cref="LaneOpen"/> ile aynı kural — hat topun yerinden başlar, topun üstündeki presçi sayılmaz, yakın rakipler yarım saniye sonraki yerleriyle de bakılır.</summary>
        private double LaneOpenTo(PS h, double bx, double by, TS opp, double reach = 4.0, bool through = false)
        {
            double ax = _b.Holder == h ? _b.X : h.X, ay = _b.Holder == h ? _b.Y : h.Y;
            double md = GroundLaneMinD(h, ax, ay, bx, by, opp, null, reach);
            return through ? Clamp((md - 1.0) / 3.0, 0, 1) : GroundLaneOpen(md);   // ara pas hattı: 1 m içinde rakip kapalı, 4 m'de tam açık (sert vurulur; kesme uçuşta fiziksel olarak çözülür)
        }

        private double GroundSpeed(PS h, double distance) =>
            Clamp(12 + 0.14 * distance, 10, 22) * (1 + _c.MatchTempoPass * (h.Own.D.Tempo - 0.5)) * BallK;

        // Kısa bir öngörüden sonra rakibin aynı hızla koşacağını varsayma.
        private static double PredictedRoom(TS opp, double x, double y, double time)
        {
            double room = 9, lead = Clamp(time, 0, 0.85);
            foreach (var o in opp.Pitch)
            {
                double future = Dist(x, y, o.X + o.VX * lead, o.Y + o.VY * lead);
                room = Math.Min(room, Math.Min(future, Dist(x, y, o.X, o.Y) + lead));
            }
            return room;
        }

        private static double RunAdvance(PS p, double v, double cap, double accel, double time)
        {
            double brake = Math.Min(time, Math.Max(0, -v / (1.6 * accel)));
            var run = SpeedUp(Math.Max(0, v), cap, 0.60 * p.MaxSpeed, accel, time - brake);
            return brake * (v + 0.8 * accel * brake) + run.distance;
        }

        // Öne atılan topun yolunu iki kez tahmin et.
        private (double x, double y, double time) RunPoint(PS h, PS p, double x, double y, double distance, double delay)
        {
            double dx = x - p.X, dy = y - p.Y, route = Math.Sqrt(dx * dx + dy * dy);
            double speed = GroundSpeed(h, distance), flight = distance / speed;
            if (route < 0.1) return (p.X, p.Y, delay + flight);
            dx /= route; dy /= route;
            double tire = Tire(p), accel = RunAcceleration(p, tire);
            double cap = SprintLimit(p, tire, false);
            double v = Clamp(p.VX * dx + p.VY * dy, -cap, cap), advance = 0;
            for (int k = 0; k < 2; k++)
            {
                double t = delay + flight * _c.MatchRunLead;
                advance = Clamp(RunAdvance(p, v, cap, accel, t), 0, route);
                flight = Dist(h.X, h.Y, p.X + dx * advance, p.Y + dy * advance) / speed;
            }
            return (p.X + dx * advance, p.Y + dy * advance, delay + flight);
        }

        // Bakış yönü saklanmadığından topa yönelme ve koşu doğrultusundan tahmin et.
        // Kör omuz sadece yer seçiminde avantajdır, savunmacının müdahalesini engellemez.
        private static double BlindSide(PS h, PS p, PS marker, double x, double y)
        {
            if (marker == null || marker.Gk) return 0;
            double dx = x - marker.X, dy = y - marker.Y;
            double d = Math.Sqrt(dx * dx + dy * dy);
            if (d < 2 || d >= 8) return 0;
            double bx = h.X - marker.X, by = h.Y - marker.Y;
            double b = Math.Sqrt(bx * bx + by * by);
            if (b < 1) return 0;
            double speed = Math.Sqrt(marker.VX * marker.VX + marker.VY * marker.VY);
            double turn = 0.45 * Math.Min(1, speed / 5);
            double fx = (1 - turn) * bx / b + turn * marker.VX / Math.Max(1, speed);
            double fy = (1 - turn) * by / b + turn * marker.VY / Math.Max(1, speed);
            if (marker.FaceX != 0 || marker.FaceY != 0)
            {
                fx = 0.70 * marker.FaceX + 0.30 * bx / b;
                fy = 0.70 * marker.FaceY + 0.30 * by / b;
            }
            double back = -(dx * fx + dy * fy) / (d * Math.Sqrt(fx * fx + fy * fy));
            double read = (p.A.Fm(Attr.OffTheBall) + p.A.Fm(Attr.Anticipation)) / 40.0;
            double track = (marker.A.Fm(Attr.Marking) + marker.A.Fm(Attr.Concentration)) / 40.0;
            return Clamp(2 * back, 0, 1) * Clamp((8 - d) / 3, 0, 1) * read * (1 - 0.55 * track);
        }

        // Hattın ötesine çıkmadan yakın koridorları karşılaştır. Savunmacının tam
        // arkasına saklanıp pas yolunu kapatmak, açık bir omuzdan daha iyi sayılmaz.
        private double? DepthLane(PS h, PS p, TS opp, double tx, double ty, List<PS> runners)
        {
            int team = p.Team;
            double py = Gy(team, p.Y), baseY = py + Clamp(ty - py, -2.5, 2.5);
            double x = Gx(team, tx), bestY = baseY, best = double.NegativeInfinity;
            if (Dist(h, p) > 34 || Dist(p.X, p.Y, x, p.Y) > 16) return baseY;
            for (int k = 0; k < 3; k++)
            {
                double cy = k == 0 ? baseY : py + (k == 1 ? -3.5 : 3.5);
                if (cy < 2 || cy > W - 2) continue;
                double y = Gy(team, cy);
                bool taken = false;
                foreach (var q in runners)
                    if (q != p && Math.Abs(y - q.Y) < 5) { taken = true; break; }
                if (!taken)
                    foreach (var q in h.Own.Pitch)
                        if (q != h && q != p && CutsAcrossRun(p, x, y, q, 5)) { taken = true; break; }
                if (taken) continue;
                double open = LaneOpenTo(h, x, y, opp, 2.5);
                var marker = Nearest(opp.Index, x, y, 8);
                double room = marker == null ? 8 : Dist(x, y, marker.X, marker.Y);
                double score = 1.4 * open + 0.14 * room + 1.25 * open * BlindSide(h, p, marker, x, y)
                    - 0.08 * Math.Abs(y - p.TY) - 0.08 * Math.Abs(cy - baseY);
                if (score > best) { best = score; bestY = cy; }
            }
            return double.IsNegativeInfinity(best) ? (double?)null : bestY;
        }

        // Pasöre ait bekleme süresi ile topu düzeltme ve dönüş süresi aynı anda işler.
        // Koşucu pası öngörür, pasörün gerçek karar saati değişmez.
        private double FeedDelay(PS h, double x, double y)
        {
            double wait = Math.Max(0, Math.Max(h.NextDecision, h.DuelUntil) - _tm);
            double dx = x - h.X, dy = y - h.Y;
            double back = Clamp(-(h.FaceX * dx + h.FaceY * dy) / Math.Max(1, Math.Sqrt(dx * dx + dy * dy)), 0, 1);
            double touch = TouchCue(h);
            if (back == 0 && touch == 0) return wait;
            double control = (h.A.Fm(Attr.FirstTouch) + h.A.Fm(Attr.Technique)) / 40.0;
            double turn = (h.A.Fm(Attr.Agility) + h.A.Fm(Attr.Decisions)) / 40.0;
            double setup = touch * (1.05 - 0.55 * control) + back * (0.95 - 0.5 * turn);
            if (NearestOutfield(1 - h.Team, h.X, h.Y, 2.5) != null) setup *= 1.4;
            return Math.Max(wait, setup);
        }

        private double RunOption(PS h, PS p, double x, double y, TS opp)
        {
            double delay = FeedDelay(h, x, y);
            // Bu süre dolduğunda pas isteme koşusu bitmiş olacak. Sonraki adımda yeniden bak.
            if (delay >= Clamp(Dist(p.X, p.Y, x, y) / 6, 1.5, 2.5)) return 0;
            var meet = RunPoint(h, p, x, y, Dist(h, p), delay);
            double lane = LaneOpenTo(h, meet.x, meet.y, opp);
            double end = LaneOpenTo(h, x, y, opp);
            if (lane < 0.15 || end < 0.20) return 0;
            double room = PredictedRoom(opp, x, y, meet.time);
            double atBall = PredictedRoom(opp, meet.x, meet.y, meet.time);
            if (room < _c.MatchReqRunRoom || atBall < 2.5) return 0;
            foreach (var q in h.Own.Pitch)
            {
                if (q == p || q == h) continue;
                if (Dist(q.X, q.Y, x, y) < 5 || Dist(q.X + q.VX * 0.8, q.Y + q.VY * 0.8, x, y) < 4) return 0;
                if (CutsAcrossRun(p, x, y, q, 6)) return 0;
            }
            double read = (p.A.Fm(Attr.OffTheBall) + p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.Decisions)) / 60.0;
            double weight = 0.25 + 0.55 * read;
            var marker = Nearest(opp.Index, x, y, 8);
            return (1 - weight) * (end + room / 9) + weight * (lane + atBall / 9)
                + 0.8 * lane * VacatedSpace(h, p, x, y) + 0.8 * end * BlindSide(h, p, marker, x, y);
        }

        // Karar ve vuruş aynı adresi kullanır. Koşu yolu kapandıysa ayağa pas seçeneği kalır.
        private (double x, double y, double open) RunAim(PS h, PS m, TS opp, double distance)
        {
            bool request = _tm < m.ReqUntil;
            var point = RunPoint(h, m, request ? m.ReqX : m.RunX, request ? m.ReqY : m.RunY, distance, 0);
            double open = LaneOpenTo(h, point.x, point.y, opp);
            double feet = LaneOpen(h, m, opp, false);
            if (feet > open + 0.25 || (feet >= open && PredictedRoom(opp, point.x, point.y, point.time) < 2.0))
                return (m.X, m.Y, feet);
            return (point.x, point.y, open);
        }

        /// <summary>Yerden pas hattına rakiplerin en yakın (yetişme payı düşülmüş) uzaklığı. Topun üstündeki (1 m) rakip sayılmaz; alıcının (verilmişse) hizasındaki / arkasındaki markajcı sayılmaz.</summary>
        private double GroundLaneMinD(PS h, double ax, double ay, double bx, double by, TS opp, PS receiver, double reach = 4.0)
        {
            double vx = bx - ax, vy = by - ay; double len2 = vx * vx + vy * vy; if (len2 < 0.01) return 99;
            double len = Math.Sqrt(len2), minD = 99, readK = ReadK;
            foreach (var o in opp.Pitch)
            {
                bool near = Dist(o, h) < 6;
                for (int k = 0; k < (near ? 2 : 1); k++)
                {
                    double ox = o.X + (k == 1 ? o.VX * 0.5 : 0), oy = o.Y + (k == 1 ? o.VY * 0.5 : 0);
                    double t = ((ox - ax) * vx + (oy - ay) * vy) / len2;
                    if (t < 0.02 || t > 1.0 || Dist(ox, oy, ax, ay) < 1.0) continue;
                    if (receiver != null && Dist(ox, oy, bx, by) < 2.0 && t * len >= len - 0.8) continue;
                    double tb = t * len / (15.0 * BallK) * (1 + readK);   // topun o noktaya varış süresi + savunmacının pas okuma payı
                    double px = ax + vx * t, py = ay + vy * t; double d = Math.Max(0, Dist(ox, oy, px, py) - reach * tb);
                    if (d < minD) minD = d;
                }
            }
            return minD;
        }

        /// <summary>Pas hattının açıklığı: rakiplerin pas doğrusuna en yakın uzaklığı (havadan pasta yalnızca varış bölgesi).</summary>
        private double LaneOpen(PS h, PS m, TS opp, bool lofted)
        {
            double ax = _b.Holder == h ? _b.X : h.X, ay = _b.Holder == h ? _b.Y : h.Y, bx = m.X, by = m.Y;   // hat topun bulunduğu yerden başlar (oyuncunun 1,4 m önü) — uçuş da oradan başlar
            if (!lofted) return GroundLaneOpen(GroundLaneMinD(h, ax, ay, bx, by, opp, m));
            double vx = bx - ax, vy = by - ay; double len2 = vx * vx + vy * vy; if (len2 < 0.01) return 1;
            double minD = 99, tf = Math.Min(2.0, Math.Sqrt(len2) / 17.0);   // uçuş süresi (en çok 2 sn): rakipler varışa kadar koşar — varış bölgesi şimdiki VE o zamanki yerlerle ölçülür (kötüsü)
            foreach (var o in opp.Pitch)
            {
                for (int k = 0; k < 2; k++)
                {
                    double ox = o.X + (k == 1 ? o.VX * tf : 0), oy = o.Y + (k == 1 ? o.VY * tf : 0);
                    double t = ((ox - ax) * vx + (oy - ay) * vy) / len2;
                    if (t < 0.75 || t > 1.0) continue;   // havadan pasta yalnızca varış bölgesi
                    double px = ax + vx * t, py = ay + vy * t; double d = Dist(ox, oy, px, py);
                    if (d < minD) minD = d;
                }
            }
            return Clamp(minD / 4.5, 0, 1);
        }

        private double _dbgLostAt = -1e9; private int _dbgLostTeam = -1; private bool _dbgSnap; private double _dbgSnapAt = -1e9; private int _dbgSnapTeam = -1; public readonly long[,] DbgCp = new long[2, 12]; private int _dbgFirstPass;
        /// <summary>Ayıklama: rakip yarı sahasında topu kazanan takımın İLK pası — uzunluk (8: < 15 m, 9: 15–25, 10: 25+) ve sonucu (11: tamamlandı; Gain'de).</summary>
        private void DbgFirstPass(PS h, double len)
        {
            if (_dbgFirstPass != 1 || _dbgLostTeam < 0 || h.Team == _dbgLostTeam) return;
            _dbgFirstPass = 2; DbgCp[_dbgLostTeam, len < 15 ? 8 : len <= 25 ? 9 : 10]++;
        }
        /// <summary>Ayıklama (Diag): pas uzunluğu sınıfı, kanat değişimi, rakip yarı sahasında sıkışıklık (en yakın rakip, 10 m içindeki arkadaş) ve rakip savunma bloğunun eni.</summary>
        private void DiagPass(PS h, PS m)
        {
            double d = Dist(h, m); int team = h.Team;
            DbgWidth[team, d < 12 ? 0 : d <= 25 ? 1 : 2]++;
            if (_b.Switch) DbgWidth[team, 3]++;
            _b.Central = Gx(team, m.X) > 52.5 && Math.Abs(m.Y - 34) < 14; if (_b.Central) DbgWidth[team, 8]++;
            if (Gx(team, h.X) <= 52.5) { double pr = Gx(team, m.X) - Gx(team, h.X); DbgDir[team, pr > 5 ? 10 : pr < -5 ? 12 : 11]++; DbgDir[team, 13]++; return; }
            DbgWidth[team, 7]++;
            double near = 99; int mates = 0; var ys = new List<double>();
            foreach (var q in _t[1 - team].Pitch) { if (q.Gk) continue; double dq = Dist(q, h); if (dq < near) near = dq; ys.Add(q.Y); }
            foreach (var q in _t[team].Pitch) if (q != h && !q.Gk && Dist(q, h) <= 10) mates++;
            DbgWd[team, 0] += near; DbgWd[team, 2] += mates;
            { double my = 0; int c = 0; foreach (var q in _t[team].Pitch) if (!q.Gk) { my += q.Y; c++; } my /= Math.Max(1, c); double v = 0; foreach (var q in _t[team].Pitch) if (!q.Gk) v += (q.Y - my) * (q.Y - my); DbgWd[team, 3] += Math.Sqrt(v / Math.Max(1, c)); }   // kendi saha oyuncularının yanal yayılımı (σ, m)
            // rakip savunma bloğunun eni: kendi kalesine en yakın 4 saha oyuncusunun yanal yayılımı
            var back = _t[1 - team].Pitch.Where(q => !q.Gk).OrderByDescending(q => Gx(team, q.X)).Take(4).Select(q => q.Y).ToList();
            if (back.Count >= 2) DbgWd[team, 1] += back.Max() - back.Min();
        }

        /// <summary>Taç menzilini uzun taç becerisi ve güç belirler. Önce 6 m ötesindeki serbest alıcılar değerlendirilir.
        /// × ilerleme (0,6 + 0,3 × ileri/20 m) × uzaklık (8 m altı ×0,7, 18 m üstü ×0,8) × içeri (çizgiden 3 m+ içerideki alıcı ×1,1) × yaratıcılık; ×(0,85 + 0,3 kura). Rakip ceza sahasına (hx > 80, 15 m+) uzun taç: kafası iyi alıcı ×1,3.
        /// Aday yoksa en yakın arkadaşa. Ofsayt yoktur. Yorum satırı ve olay yok — maçta ~40 taç.</summary>
        private void ThrowIn(PS h, TS t, TS opp, double hx, double hy)
        {
            double range = _c.MatchThrowRange * (0.64 + 0.45 * h.A.Fm(Attr.LongThrows) / 20.0 + 0.18 * h.A.Fm(Attr.Strength) / 20.0);
            PS best = null; double bu = -1;
            foreach (var m in t.Pitch)
            {
                if (m == h || m.Gk) continue;
                double d = Dist(h, m); if (d < 6 || d > range) continue;   // 6 m'den yakına taç atılmaz (atış görünsün: 9 m/s'yle 0,7 sn+ havada)
                var rp = Nearest(1 - h.Team, m.X, m.Y, 6.0);
                double recv = rp == null ? 1.0 : 0.3 + 0.7 * Clamp((Dist(rp, m) - 2.0) / 4.0, 0, 1);
                double mx = Gx(h.Team, m.X), my = Gy(h.Team, m.Y);
                double u = recv * (0.6 + 0.3 * Clamp((mx - hx) / 20.0, -1, 1)) * (d < 8 ? 0.7 : d > 18 ? 0.8 : 1.0) * (Math.Abs(my - 34) < Math.Abs(hy - 34) - 3 ? 1.1 : 1.0) * (0.8 + 0.2 * m.Comp[(int)Comp.Create] / 20.0);
                if (hx > 80 && d >= _c.MatchThrowAerialFrom && mx > 88.5 && Math.Abs(my - 34) < 20.16) u *= 0.8 + 0.5 * m.Comp[(int)Comp.Aerial] / 20.0;   // uzun taç ceza sahasına: kafası iyi alıcıya
                u *= 0.85 + 0.3 * Rnd();
                if (u > bu) { bu = u; best = m; }
            }
            if (best == null) { double nd = 1e9; foreach (var m in t.Pitch) { if (m == h || m.Gk) continue; double d = Dist(h, m); if (d < nd) { nd = d; best = m; } } }
            if (best == null) { h.Throwing = false; h.MustPass = false; Loose(_b.X, _b.Y, 0, 0, h.Team); return; }
            Throw(h, best);
        }

        /// <summary>Taç atışında uzaklık arttıkça isabette uzun taç becerisi daha fazla önem taşır.
        /// kısa taç (MatchThrowAerialFrom 15 m altı) varışta hava düellosu değil kontrol. Pas sayılır (pas isabeti tutarlı kalsın), vuruş sesi yok (Kick bayrağı yok), ofsayt yok. Atıcı 1 sn içinde sahaya girer.</summary>
        private void Throw(PS h, PS m)
        {
            var t = _t[h.Team]; t.Passes++; if (KeepFrames) PassLog.Add(((float)_tm, (byte)h.Team, false));
            double d0 = Dist(h, m), speed = 9.0 * BallK, lead = Math.Min(2.0, d0 / speed) * 0.6;
            double tx = m.X + m.VX * lead, ty = m.Y + m.VY * lead;
            double longShare = Clamp((d0 - 6) / 12, 0, 1);
            double accuracy = (1 - longShare) * h.A.Fm(Attr.Passing) + longShare * h.A.Fm(Attr.LongThrows);
            double err = (0.4 + 0.6 * (1.0 - Eff(h, accuracy) / 20.0)) * t.ShErr;
            OnSkillSample?.Invoke(h.P.Id, "LongThrows", d0);
            tx += Gauss() * err; ty += Gauss() * err;
            tx = Clamp(tx, 0.5, L - 0.5); ty = Clamp(ty, 1.0, W - 1.0);
            double d = Dist(_b.X, _b.Y, tx, ty);
            SamplePass(h, tx, ty, "throw");
            _b.State = BallState.Flight; _b.Holder = null; _b.FX0 = _b.X; _b.FY0 = _b.Y; _b.FX1 = tx; _b.FY1 = ty; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max(0.4, d / speed);
            _b.Lofted = true; _b.Chip = false; _b.IsShot = false; _b.IsCross = false; _b.Switch = false; _b.Central = false; _b.Rushed = false; _b.Throw = true; _b.Receiver = m; _b.Passer = h; _b.LastTeam = h.Team; _thru = false;
            h.Throwing = false; h.MustPass = false; h.OutsideUntil = _tm + 1.0; h.TX = h.X; h.TY = h.Y;
        }

        // Yalnız baskıdan gelen ek sapmayı ölçekle. Boş alandaki teknik hata korunur.
        private double PassStress(PS h) => 1 - 0.60 * ComposureEdge(h);

        private double DeliveryError(PS h) =>
            1 + ClosingPressure(h) * PassStress(h) * Math.Max(0, _c.MatchPressedPassErr - 1);

        private double OutletRoom(PS gk, PS receiver, double seconds)
        {
            double lead = Math.Min(2.5, seconds) * 0.6;
            return PredictedRoom(_t[1 - gk.Team], receiver.X + receiver.VX * lead,
                receiver.Y + receiver.VY * lead, seconds);
        }

        private bool ThrowTo(PS gk, PS receiver, double distance)
        {
            if (distance > 25 || Gx(gk.Team, gk.X) > 16.5 || Math.Abs(gk.Y - 34) > 20.16) return false;
            double time = distance / ((10 + 0.14 * distance) * BallK);
            double room = OutletRoom(gk, receiver, time);
            double advantage = gk.A.Fm(Attr.Throwing) - gk.A.Fm(Attr.Kicking);
            return room >= 2.5 && distance <= Clamp(20 + 0.50 * advantage + 0.6 * (room - 5), 9, 25);
        }

        // Pozisyon almanın katkısı yalnızca sonuç veren savunma sekansında yazılır.
        // Aynı hücumdaki yan paslarla veya her simülasyon adımında puan birikmez.
        private void CreditProtection(PS defender, string action, double amount)
        {
            if (_chain == null || _chain.Team == defender.Team || defender.LastProtection == _chain.Index ||
                !defender.OnPitch || defender.Gk || _tm < defender.BeatenUntil) return;
            double credit = Math.Min(amount, 0.18 - defender.ProtectionPoints);
            if (credit < 0.001) return;
            defender.LastProtection = _chain.Index;
            defender.ProtectionPoints += credit;
            defender.Rec.Points += credit;
            OnSkillSample?.Invoke(defender.P.Id, action, credit);
        }

        // Geçilen oyuncunun arkasında başka bir oyuncu topu kurallara uygun kazanırsa.
        private void CreditCover(PS defender, PS holder)
        {
            if (Gx(defender.Team, holder.X) > 35 || _tm - holder.LastChallenge > 4) return;
            foreach (var beaten in defender.Own.Pitch)
            {
                if (beaten == defender || beaten.FollowOf != holder || _tm >= beaten.FollowUntil ||
                    Dist(beaten, holder) > 10) continue;
                CreditProtection(defender, "CoverWon", 0.05);
                return;
            }
        }

        // Geri pas anında en tehlikeli, ofsaytta olmayan merkez koşusunun önünde
        // fiilen duran tek savunmacıyı seç. Sadece bir oyuncuya puan yazılır.
        private void CreditClosedLane(PS holder, PS target)
        {
            int team = holder.Team;
            double x = Gx(team, holder.X);
            if (holder.Gk || x < L - 42 || Gx(team, target.X) > x - 3) return;
            double line = OffsideLine(team), best = 0;
            PS selected = null;
            foreach (var option in holder.Own.Pitch)
            {
                double depth = Gx(team, option.X), width = Math.Abs(option.Y - 34);
                if (option.Gk || depth < L - 25 || depth < x + 5 || depth > line || width > 16) continue;
                double dx = option.X - holder.X, dy = option.Y - holder.Y;
                double length2 = dx * dx + dy * dy;
                if (length2 > 30 * 30) continue;
                foreach (var d in _t[1 - team].Pitch)
                {
                    if (d.Gk || _tm < d.BeatenUntil || _tm < d.DownUntil) continue;
                    double fraction = ((d.X - holder.X) * dx + (d.Y - holder.Y) * dy) / length2;
                    if (fraction < 0.15 || fraction > 0.95) continue;
                    double gap = Dist(d.X, d.Y, holder.X + fraction * dx, holder.Y + fraction * dy);
                    if (gap > 1.5) continue;
                    double threat = depth - 0.5 * width - 3 * gap;
                    if (threat > best) { best = threat; selected = d; }
                }
            }
            if (selected != null) CreditProtection(selected, "ClosedLane", 0.025);
        }

        private void Pass(PS h, PS m, bool lofted, bool restart)
        {
            double d0 = Dist(h, m);
            if (!restart && !h.MustPass) CreditClosedLane(h, m);
            bool protectedRelease = h.Gk && (h.GkHands || _gkKick == h);
            bool byHand = h.Gk && h.GkHands && !restart && !lofted && _gkKick != h && ThrowTo(h, m, d0);
            h.GkHands = false;
            MarkOffside(h, m);   // ofsaytsa pas yine oynanır: düdük alıcı topla buluşunca
            var t = _t[h.Team]; t.Passes++; if (KeepFrames) PassLog.Add(((float)_tm, (byte)h.Team, false)); if (Diag) DbgFirstPass(h, Dist(h, m));
            if (lofted && Math.Abs(Gy(h.Team, m.Y) - Gy(h.Team, h.Y)) >= 25) t.LastSwitchAt = _tm;   // kanat değişimi sayacı
            _b.Switch = Math.Abs(m.Y - h.Y) >= 25 && Dist(h, m) >= 25;
            if (Diag) DiagPass(h, m);
            // alıcının önüne: topun uçuş süresi kadar ilerisine (alıcı koşarak buluşur)
            double speed = lofted ? 17.0 * (1 + _c.MatchTempoPass * (t.D.Tempo - 0.5)) * BallK : GroundSpeed(h, d0);
            if (byHand) speed = (10 + 0.14 * d0) * BallK;
            if (Diag) { DbgTp[h.Team, 2] += speed; DbgTp[h.Team, 3]++; }
            double lead = Math.Min(2.5, d0 / speed) * 0.6;   // alıcının yetişebileceği kadar öne (pas alımı talimatı buna dokunmaz: ayağa oynamak için öndeki payı yarılamak topu alıcının arkasına düşürüyordu — pas isabeti ve şut düşmüştü)
            double tx = m.X + m.VX * lead, ty = m.Y + m.VY * lead;
            _runRecv = null;
            if (!lofted && !h.Gk && !restart && !h.MustPass && (HasPassRun(m) || m.VX * m.VX + m.VY * m.VY > 0.25))
            {
                var aim = ShortAim(h, m, _t[1 - h.Team], d0);
                if (HasPassRun(m)) DbgReq[_tm < m.ReqUntil ? 1 : 3]++;
                tx = aim.x; ty = aim.y;
                if (HasPassRun(m) && Dist(tx, ty, m.X, m.Y) > 0.5) _runRecv = m;
            }
            // isabet pas verenin niteliğinden: kısa pas (25 m içinde, yerden) kurma bileşiğiyle (ağırlıklı kısa pas) σ 0,52–0,94 m; uzun / havadan pas uzun pas niteliğiyle σ 0,8–2,4 m — düşük tempo daha isabetli
            double passing = h.Gk ? 0.8 * h.A.Fm(Attr.Kicking) + 0.2 * h.A.Fm(Attr.Passing) : h.A.Fm(Attr.Passing);
            double shortPass = byHand ? 0.85 * h.A.Fm(Attr.Throwing) + 0.15 * h.A.Fm(Attr.Composure)
                : h.Gk ? 0.45 * h.A.Fm(Attr.Kicking) + 0.35 * h.A.Fm(Attr.Passing) + 0.20 * h.A.Fm(Attr.Composure)
                : h.Comp[(int)Comp.BuildUp];
            // Yerden pasın zorluğu 25 metrede bir anda değişmesin. Elle dağıtım ve kaleci vuruşu ayrı kalır.
            bool openPlay = !h.Gk && !restart;
            double pressure = protectedRelease ? 0 : openPlay || h.Gk ? ClosingPressure(h)
                : Nearest(1 - h.Team, h.X, h.Y, 2.0) != null ? 1 : 0;
            double rangeWeight = lofted ? 1 : byHand ? 0 : Clamp((d0 - 19) / 12, 0, 1);
            double shortError = 0.8 * (1.35 - 0.7 * Execution(h, shortPass, pressure) / 20.0) * (0.7 + 0.6 * t.D.Tempo);
            double longError = (0.8 + 1.8 * (1 - Execution(h, passing, pressure) / 20.0)) * (0.78 + 0.45 * t.D.Tempo)
                * (lofted && d0 > 30 ? 1 + (d0 - 30) / 40.0 : 1.0);
            double err = rangeWeight >= 1 ? longError : shortError + (longError - shortError) * rangeWeight;
            double inset = lofted ? 2.0 * _c.MatchPassInset : _c.MatchPassInset; if (ty < inset) ty = inset; else if (ty > W - inset) ty = W - inset;   // taç çizgisinin dibindeki alıcıya pas içeriden (yerden MatchPassInset 1,5 m, havadan iki katı): sapan pas taça çıkar — alıcı içeri adım atar
            // STOPER TARAFI (karar): DCL'deki sağ ayaklı / DCR'deki sol ayaklı stoper ters tarafta oynar — aceleci (hatalı) pas olasılığı eksik zayıf ayak yıldızı başına MatchFootSideRushed artar (5★: fark yok; ortadaki DC etkilenmez).
            // Pasın sapması değişmez: ölçümde sapmanın beş katı bile pas isabetini oynatmadı.
            int cbSide = h.Row == 4 && (h.Col == 1 || h.Col == 3) ? ((h.Col == 1) == (h.P.PreferredFoot == Foot.Left) ? 1 : 2) : 0;
            double footRush = 1;
            _b.FootTag = (byte)cbSide; _b.FootTagBy = h; _b.FootTagAt = _tm; if (Diag && cbSide != 0) DbgFoot[cbSide == 1 ? 0 : 2]++;
            err *= t.ShErr * (openPlay ? PassScatter(h, m, pressure) : 1);
            if (!lofted && !h.Gk && !restart)
                err *= 1 + 0.25 * _c.MatchReceptionErr * Clamp((Dist(tx, ty, m.X, m.Y) - 3) / 6, 0, 1);
            if (t.D.Counter > 0.5 && Gx(h.Team, m.X) > Gx(h.Team, h.X) + 6 && CounterActive(h.Team)) err *= 1 + _c.MatchCounterPassErr * (t.D.Counter - 0.5) * 2;   // kontrada aceleyle verilen ileri pas daha çok sapar (Counter-attack ×1,25'e kadar): "top kaybetme olasılığı artar"
            double sensitivity = openPlay || h.Gk ? PassStress(h) : 1;
            if (openPlay)
            {
                double awkward = FootCost(h, tx, ty, pressure);
                err *= 1 + 0.22 * awkward;
                if (cbSide != 0) footRush += _c.MatchFootSideRushed * 4 * awkward * pressure;
                if (!lofted && m.P.Id == h.ReceivedFrom && _tm < m.RunUntil && _tm - h.ReceivedAt <= Dt)
                    err *= 1 + TouchCue(h) * (0.30 + 0.25 * pressure);
            }
            if (h.Gk)
            {
                err *= 1 + pressure * sensitivity * (_c.MatchPressedPassErr - 1);
                OnSkillSample?.Invoke(h.P.Id, byHand ? "Throwing" : "Kicking", err);
            }
            else if (pressure > 0 || rangeWeight > 0)
            {
                double technique = 12 - h.A.Fm(Attr.Technique);
                double free = 1 + 0.016 * technique * rangeWeight;
                double tight = (1 + 0.022 * technique) * (1 + sensitivity * (_c.MatchPressedPassErr - 1));
                // İyi teknik presin zararını azaltabilir, pres pası daha isabetli yapamaz.
                if (openPlay) tight = Math.Max(free, tight);
                err *= free + pressure * (tight - free);
                OnSkillSample?.Invoke(h.P.Id, "Technique", err);
            }
            // Talimat kimin ne kadar yaklaşacağını belirler. Pas hatası gerçek baskıdan gelir.
            var mk = NearestOutfield(1 - h.Team, m.X, m.Y, 2.5);
            if (mk != null && _tm >= mk.BeatenUntil)
            {
                double contact = Clamp((2.5 - Dist(mk, m)) / 1.7, 0, 1);
                double quality = mk.A.Fm(Attr.Marking) / 20.0;
                err *= 1 + _c.MatchMarkRecvErr * contact * (0.1 + 0.3 * quality);
            }
            // aceleye gelen pas (tempo): yüksek tempoda pasların bir bölümü yanlış ağırlıkta / yanlış yöne çıkar — olasılık 0,015 + 0,06 × (T − 0,5) × 2 (T 0,5: %1,5 · 0,64: %3,2 · ≤ 0,375: 0) × (1,3 − 0,6 × kurma/20) × (baskıda ×1,6); top alıcının yanındaki rakibe doğru gider, hız ×0,6–1,3 — "more likely to be rushed into a bad pass"
            double rushFactor = 1 + pressure * sensitivity * (_c.MatchPressedRushed - 1);
            // Talimatın ek riski ancak alıcının koşusuna oynanıyorsa geçerli.
            // Duran adama aynı hedefle atılan iki pas aynı acele hatasına sahip.
            bool intoRun = (m.VX * m.VX + m.VY * m.VY > 0.25 || HasPassRun(m))
                && Dist(tx, ty, m.X, m.Y) > 0.5;
            double receptionRisk = intoRun ? 1 + _c.MatchReceptionErr * (t.D.Reception - 0.5) : 1;
            bool rushed = !h.MustPass && Rnd() < Clamp(0.015 + 0.06 * (t.D.Tempo - 0.5) * 2, 0, 0.1) * (1.3 - 0.6 * Eff(h, h.Comp[(int)Comp.BuildUp]) / 20.0) * rushFactor * (openPlay ? 1 - pressure * h.Prep.Rush : 1) * receptionRisk * footRush;   // pas alımı: aceleci pas Pass to feet ×0,75, Pass into space ×1,25 ("more likely to give the ball away")
            bool astray = false;
            if (rushed)
            {   // kötü pas: alıcının 10 m içindeki en yakın rakibine doğru (yolun %60–100'ü; alıcı o topa gitmez — adres o değil) ya da rakip yoksa büyük sapma; ağırlık da yanlış (hız ×0,6–1,3)
                var rq = Nearest(1 - h.Team, m.X, m.Y, 10.0);
                if (rq != null) { double k = 0.6 + 0.4 * Rnd(); tx = m.X + (rq.X - m.X) * k; ty = m.Y + (rq.Y - m.Y) * k; err *= 1.5; astray = true; } else err *= 4.0;
                speed *= 0.6 + 0.7 * Rnd(); if (Diag) { DbgTempo[h.Team, 5]++; if (cbSide != 0) DbgFoot[cbSide == 1 ? 12 : 13]++; }
            }
            // çizgi boyunca ileri pas (alıcı çizgiye MatchTouchZone içinde, 4 m+ ileride): MatchLinePassOut ile fazla sert — top çizgiden çıkar, alıcı yetişemez (rakibin tacı)
            bool lineOut = !astray && !h.MustPass && Math.Min(m.Y, W - m.Y) < _c.MatchTouchZone && Gx(h.Team, m.X) > Gx(h.Team, h.X) + 4 && Rnd() < _c.MatchLinePassOut;
            if (lineOut) { ty = m.Y < 34 ? -1.0 : W + 1.0; tx = m.X + (h.Team == 0 ? 1 : -1) * (3.0 + 3.0 * Rnd()); if (Diag) DbgThrowSrc[6]++; }
            tx += Gauss() * err; ty += Gauss() * err;
            tx = Clamp(tx, -0.5, L + 0.5); ty = Clamp(ty, -1.5, W + 1.5);   // çizgiyi aşan pas taça çıkar (1,5 m'ye kadar görünür)
            double d = Dist(h.X, h.Y, tx, ty);
            SamplePass(h, tx, ty, restart ? "restart" : byHand ? "keeper" : "pass");
            _b.State = BallState.Flight; _b.Holder = null; _b.FX0 = _b.X; _b.FY0 = _b.Y; _b.FX1 = tx; _b.FY1 = ty; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max(0.3 / BallK, d / speed);
            _b.Lofted = lofted; _b.Chip = false; _b.IsShot = false; _b.IsCross = false; _b.Throw = false; _b.Receiver = astray || lineOut ? null : m; _b.Passer = h; _b.LastTeam = h.Team; _kick = !byHand; _thru = false; _b.Rushed = rushed;
            _b.PressedBy = restart || byHand ? null : PressAtRelease(h);
            if (lofted && d > 30) t.Stats.LongBalls++;
            if (!lofted && !astray && !lineOut && d0 < 20) OneTwo(h, m);
            if (h.Gk) { t.GkPasses++; if (lofted) t.GkLong++; }
            h.TX = h.X; h.TY = h.Y;
        }

        /// <summary>Orta (korner / kanat / serbest vuruş): ceza sahasına havadan; varışta hava düellosu, kazanan kafayı vurur.</summary>
        private static double EarlyCrossBias(double frequency, double depth) =>
            (frequency - 0.5) * 2 * Clamp((88 - depth) / 10, 0, 1);

        private double LowCrossChance(PS h)
        {
            double depth = Gx(h.Team, h.X);
            double chance = 0.25 + 0.25 * Clamp((depth - 80) / 12, 0, 1);
            double best = 0;
            foreach (var r in h.Own.Pitch)
            {
                if (r.Gk || r == h || Gx(h.Team, r.X) < 82 || Math.Abs(r.Y - 34) > 17) continue;
                double lane = LaneOpen(h, r, _t[1 - h.Team], false);
                double finish = (r.Comp[(int)Comp.Finish] - r.Comp[(int)Comp.Heading]) / 20;
                best = Math.Max(best, lane * Clamp(0.75 + finish, 0.2, 1));
            }
            return Clamp(chance + 0.38 * (best - 0.4), 0.08, 0.8);
        }

        private void Cross(PS h, bool corner, bool setPiece = false)
        {
            var t = _t[h.Team]; var D = t.D;
            bool low = !corner && Rnd() < (setPiece ? 0.25 : LowCrossChance(h));
            // hedef: nitelik (kafa / bitirme) + YER — boşta olan (3 m'de rakip yok) +6, uzak direk tarafındaki +3 (ortacıdan uzak taraf), rastgele 6: en iyi kafacı her ortanın adresi olmaz, boştaki kanat / hücum ortası da bulur
            double hy0 = Gy(h.Team, h.Y);
            var target = t.Pitch.Where(p => p != h && !p.Gk && Gx(h.Team, p.X) > 80)
                .OrderByDescending(p => (low ? p.Comp[(int)Comp.Finish] : p.Comp[(int)Comp.Heading]) * 0.7 + (Nearest(1 - h.Team, p.X, p.Y, 3.0) == null ? 6 : 0) + ((Gy(h.Team, p.Y) > 34) != (hy0 > 34) ? 3 : 0) + Rnd() * 6).FirstOrDefault()
                      ?? t.Pitch.Where(p => p != h && !p.Gk).OrderByDescending(p => Gx(h.Team, p.X)).FirstOrDefault();
            if (target == null) { h.NextDecision = _tm; return; }
            if (corner) ClearOffside(); else MarkOffside(h, target);
            // blok: ortacının 1,8 m içindeki, kaleye doğru önündeki savunmacı ortayı MatchCrossBlock × (0,6 + 0,8 × Defend/20) ile gövdesine alır — top çizgiye doğru seker (3–7 m/s, 1,5–8 m: çizgi dibinden taç, içeriden sahipsiz top); kornerde yok
            if (!corner)
            {
                PS blk = null; foreach (var o in _t[1 - h.Team].Pitch) { if (o.Gk || _tm < o.BeatenUntil) continue; if (Dist(o, h) < 1.8 && (Gx(h.Team, o.X) - Gx(h.Team, h.X)) > -0.5) { blk = o; break; } }
                if (blk != null && Rnd() < _c.MatchCrossBlock * (0.6 + 0.8 * Eff(blk, blk.Comp[(int)Comp.Defend]) / 20.0))
                {
                    t.Crosses++; _t[blk.Team].Stats.Interceptions++; blk.Rec.Points += 0.02; _intercept = blk.P.Id;
                    double byl = L - Gx(h.Team, h.X);   // ortacının kale çizgisine uzaklığı
                    DbgCrossBlock[byl < 6 ? 0 : byl < 12 ? 1 : byl < 18 ? 2 : byl < 25 ? 3 : 4]++;
                    Emit(MatchEventType.Interception, h.Team, lane: LaneOf(h.Team, h.Y), phase: PhaseOf(h.Team, h.X), player: h.P.Id, other: blk.P.Id, success: false, text: _chain != null && _chain.Highlight >= 1 ? $"{Surname(blk.P.Name)} blocks the cross" : "");
                    // kesilen ortadan korner (karar): çizgiye yakın kesilen ortanın çoğu, uzaktakinin azı savunmacıdan kale çizgisinin arkasına sapar (MatchCrossBlockCorner) — gerçekte kornerlerin en büyük kaynağı
                    if (Rnd() < LerpC(_c.MatchCrossBlockCorner, _c.MatchCrossBlockCornerDist, byl, 0)) CrossBlockBehind(blk, h);
                    else { double outY = (h.Y < 34 ? -1 : 1) * (3.0 + 4.0 * Rnd()); _b.Holder = null; Loose(_b.X, _b.Y, (h.Team == 0 ? -1 : 1) * (1.0 + 2.0 * Rnd()), outY, blk.Team, 0, 0, 1); }
                    h.NextDecision = _tm + 0.5; h.TX = h.X; h.TY = h.Y;
                    return;
                }
            }
            // orta: sapma orta niteliğinden — Crossing 20 → σ 1,2 m, 10 → σ 2,5 m, 5 → σ 3,2 m (2 + 3,5 × (1 − nitelik/20) idi: ortaların %44'ü hücumcudan 4 m uzağa düşüp düellosuz uzaklaştırılıyordu, şuta dönen orta %11 — gerçek ~%20); ceza sahasının içinde kalır
            double errC = 1.2 + 2.6 * (1.0 - Execution(h, h.Comp[(int)(corner ? Comp.Corner : Comp.Cross)], corner || setPiece ? 0 : ClosingPressure(h)) / 20.0);   // kornerde korner bileşiği (Corners ağırlıklı), açık oyunda ve serbest vuruşta orta bileşiği
            // KORNER TEHLİKESİ: korneri atanın korner bileşiği bu kornerden vurulan kafanın xG'sini çarpar — 1 + MatchCornerDangerSlope × (bileşik − MatchCornerDangerRef), en az 0 (Xg okur; ortalama kornercide 1)
            _b.DeliveryMul = corner ? Math.Max(0, 1 + _c.MatchCornerDangerSlope * (h.Comp[(int)Comp.Corner] - _c.MatchCornerDangerRef)) : 1;
            double hx0 = Gx(h.Team, h.X); if (!corner && hx0 < _c.MatchEarlyCrossFrom) errC *= 1 + _c.MatchEarlyCrossErr * (_c.MatchEarlyCrossFrom - hx0);   // erken orta (74 m gerisinden): uzun uçuş, sapma ×(1 + 0,05 × (74 − x)) — 68 m'den ×1,3, 63 m'den ×1,55; erken orta çok ama isabetsiz (Hit early crosses: hacim ↑, kalite ↓)
            // Ters ayak ortanın sapmasını artırır. Aynı kusur kafacının bitiriciliğine yeniden uygulanmaz.
            int crossFoot = corner || setPiece ? 0 : ((hy0 < 34) == (h.P.PreferredFoot == Foot.Left) ? 3 : 4);
            if (corner || setPiece) errC *= 1 - h.Prep.Delivery;
            else if (!h.Gk) errC *= DeliveryError(h);
            _b.FootTag = (byte)crossFoot; _b.FootTagBy = h; _b.FootTagAt = _tm; if (Diag && crossFoot != 0) DbgFoot[crossFoot == 3 ? 4 : 8]++;
            // teslim bölgesi: ceza sahasında dokuz aday nokta (yakın direk, penaltı noktası, uzak direk, altıpas ve ceza yayı önü); puan = 4 m içindeki takım arkadaşı − 1,3 × rakip (+ kafacıya yakınlık) — en iyisine, orta niteliğinden sapmayla
            double bestS = double.NegativeInfinity, cx = 94, cy = 34;
            for (int k = 0; k < 9; k++)
            {
                double px = k < 3 ? 97 : k < 6 ? 93 : 88, py = 34 + (k % 3 - 1) * 8 * (Gy(h.Team, h.Y) > 34 ? 1 : -1);
                double gx2 = Gx(h.Team, px), gy2 = Gy(h.Team, py); double sc = 0;
                foreach (var q in t.Pitch) if (q != h && !q.Gk) { double dq = Dist(q.X, q.Y, gx2, gy2); if (dq < 4) sc += 1 + (q == target ? 0.5 : 0) + 0.1 * (4 - dq); }
                foreach (var q in _t[1 - h.Team].Pitch) { double dq = Dist(q.X, q.Y, gx2, gy2); if (dq < 4) sc -= 1.3 + 0.1 * (4 - dq); }
                sc += Rnd() * 0.3;
                if (low && k < 3) sc -= 0.8;   // yerden orta altıpasa değil, penaltı noktasına / ceza sahası önüne
                if (sc > bestS) { bestS = sc; cx = px; cy = py; }
            }
            if (!corner && !setPiece)
                errC *= 1 + 0.22 * FootCost(h, Gx(h.Team, cx), Gy(h.Team, cy), ClosingPressure(h));
            cx = Clamp(cx + Gauss() * errC, 88, 101); cy = Clamp(cy + Gauss() * errC, 16, W - 16);
            double tx = Gx(h.Team, cx), ty = Gy(h.Team, cy);
            double d = Dist(h.X, h.Y, tx, ty);
            SamplePass(h, tx, ty, corner ? "corner" : setPiece ? "restart" : "cross");
            _b.State = BallState.Flight; _b.Holder = null; _b.FX0 = _b.X; _b.FY0 = _b.Y; _b.FX1 = tx; _b.FY1 = ty; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max((low ? 0.5 : 0.8) / BallK, d / ((low ? 22.0 : 16.0) * BallK));
            // Hazırlanmış vuruşta tercih edilen ayağa yerleşilebilir. Çizginin dışına taşmayacak kadar kavis ver.
            _b.CrossBend = 0;
            if ((corner || setPiece) && !low)
            {
                double span = Math.Abs(_b.FY1 - _b.FY0);
                double bend = Math.Min(0.025 + 0.0015 * h.A.Fm(Attr.Technique), 0.22 * Math.Abs(_b.FX1 - _b.FX0) / Math.Max(1, span));
                _b.CrossBend = h.P.PreferredFoot == Foot.Left ? -bend : bend;
            }
            _b.Lofted = !low; _b.Chip = false; _b.IsShot = false; _b.IsCross = true; _b.Throw = false; _b.Switch = false; _b.Central = false; _b.Rushed = false; _b.Receiver = target; _b.Passer = h; _b.LastTeam = h.Team; _b.Assist = h; _b.Chance = corner ? ChanceType.Corner : ChanceType.Header; _kick = true; _thru = false; _lastCrossTm = _tm;   // yerden orta: alıcı kafa vurmaz, ilk dokunuşta şut (kesme pası kuralı: AssistFromX)
            t.Passes++; if (KeepFrames) PassLog.Add(((float)_tm, (byte)h.Team, false)); if (!corner) t.Crosses++; h.TX = h.X; h.TY = h.Y;
        }

        /// <summary>Ölçüm (Diag): tamamlanan pasın / arkadaşa ulaşan ortanın ayak sınıfı sayacı (DbgFoot) — etiket bu uçuşa aitse (aynı vuran, aynı çıkış anı).</summary>
        private void DbgFootOk() { if (_b.FootTagBy != _b.Passer || _b.FootTagAt != _b.FT0) return; if (_b.FootTag == 1) DbgFoot[1]++; else if (_b.FootTag == 2) DbgFoot[3]++; else if (_b.FootTag == 3) DbgFoot[5]++; else if (_b.FootTag == 4) DbgFoot[9]++; }

        /// <summary>KALECİ HAVADAN TOPA ÇIKTI (kendi ceza sahasında, top MatchKeeperClaimReach m içinde). Başarı: lojistik(MatchKeeperClaimBias + MatchKeeperClaimSlope × (kaleci hava bileşiği − 12) −
        /// MatchKeeperClaimCrowd × topun 3 m içindeki rakip sayısı). Başarırsa MatchKeeperClaimCatch + MatchKeeperCatchSlope × (hava − 12) − MatchKeeperCatchCrowd × rakip olasılıkla TUTAR (top elinde),
        /// yoksa YUMRUKLAR (Punch: ikinci top). Başaramazsa ISKALAR: false döner — top öteki oyuncular arasında çözülür, kale MatchKeeperFlapTime sn boş sayılır (o sürede vurulan kafa boş kaleye).</summary>
        // Teması kazandıktan sonraki tercih. Yumruklama eğilimi kalecinin
        // erişimini artırmaz. Kalabalıkta iki elle tutma daha risklidir.
        private double CatchChoice(PS gk, int crowd)
        {
            double handling = Eff(gk, gk.A.Fm(Attr.Handling));
            double punch = (gk.A.Fm(Attr.Punching) - 11) / 10.0;
            return Clamp(_c.MatchKeeperClaimCatch + _c.MatchKeeperCatchSlope * (handling - 12)
                - _c.MatchKeeperCatchCrowd * crowd - (0.09 + 0.05 * Math.Min(2, crowd)) * punch, 0.05, 0.95);
        }

        private bool KeeperClaim(PS gk)
        {
            int at = _b.LastTeam; double s = Eff(gk, gk.Comp[(int)Comp.GkAerial]);
            int n = 0; foreach (var o in _t[at].Pitch) if (o != _b.Passer && !o.Gk && Dist(o.X, o.Y, _b.X, _b.Y) < 3.0) n++;
            double pOk = Clamp(MatchRatings.Logistic(_c.MatchKeeperClaimBias + _c.MatchKeeperClaimSlope * (s - 12) - _c.MatchKeeperClaimCrowd * n), 0.05, 0.99);
            if (Rnd() >= pOk) { gk.FlapUntil = _tm + _c.MatchKeeperFlapTime; _r.KeeperFlaps[gk.Team]++; gk.Rec.Points -= 0.05; return false; }
            bool catches = Rnd() < CatchChoice(gk, n);
            string who = Surname(gk.P.Name); bool tell = _chain != null && _chain.Highlight >= 1;
            _intercept = gk.P.Id; _t[gk.Team].Stats.Interceptions++; gk.Rec.DuelsWon++; gk.Rec.Points += 0.03;
            FlightEnd(3, -1, Dist(gk.X, gk.Y, _b.X, _b.Y));
            Emit(MatchEventType.Interception, at, lane: LaneOf(at, _b.Y), phase: PhaseOf(at, _b.X), player: _b.Passer?.P.Id ?? -1, other: gk.P.Id, success: false, text: tell ? (catches ? $"{who} comes out and claims it" : $"{who} punches clear") : "");
            if (catches) { _r.KeeperCatches[gk.Team]++; Gain(gk, true); }
            else { _r.KeeperPunches[gk.Team]++; Punch(gk); }
            return true;
        }

        /// <summary>Kaleci topu yumruklar: top havadan MatchKeeperPunch m öteye, sahaya doğru (0–60° yana; çoğunlukla topun geldiği kanada) uçar — adresi yoktur, indiği yerde ikinci top.</summary>
        private void Punch(PS gk)
        {
            ClearOffside();   // ortayı bilinçli yumruklayarak uzaklaştırma
            double dist = Range(_c.MatchKeeperPunch, 12), side = _b.Y < 34 ? -1 : 1; if (Rnd() < 0.35) side = -side;
            double fx = 0.5 + 0.5 * Rnd(), fy = Math.Sqrt(Math.Max(0, 1 - fx * fx)) * side;
            double tx = Gx(gk.Team, Gx(gk.Team, _b.X) + dist * fx), ty = Clamp(_b.Y + dist * fy, -3, W + 3);
            _b.State = BallState.Flight; _b.Holder = null; _b.FX0 = _b.X; _b.FY0 = _b.Y; _b.FX1 = tx; _b.FY1 = ty; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max(0.6 / BallK, dist / (13.0 * BallK));
            _b.Lofted = true; _b.Chip = false; _b.IsShot = false; _b.IsCross = false; _b.Switch = false; _b.Central = false; _b.Rushed = false; _b.Throw = false; _b.Receiver = null; _b.Passer = gk; _b.LastTeam = gk.Team; _kick = true;
            if (_chain == null || _chain.Team != gk.Team) StartChain(gk.Team);
        }

        /// <summary>Kesilen orta kale çizgisinden çıkar (korner): top savunmacıdan (blk) havalanır ve kendi kale çizgisinin 1,5–3,5 m arkasına, ortanın kesildiği hizanın 0–4 m kanat tarafına düşer
        /// (çizili kalenin içinden geçmez: direğin en az 1,5 m dışı) — Clearance'ın kale arkasına uzaklaştırmasıyla aynı uçuş (alıcısız, havadan, 15 m/s × top hızı çarpanı); yere inince OutOfPlay korneri verir
        /// (son dokunan savunan). Olasılığı Cross'ta: MatchCrossBlockCorner (ortacının kale çizgisine uzaklığına göre).</summary>
        private void CrossBlockBehind(PS blk, PS h)
        {
            // Yakın mesafedeki blok pas anını değiştirmez.
            double side = h.Y < 34 ? -1 : 1;
            double tx = Gx(blk.Team, -1.5 - 2.0 * Rnd()), ty = Clamp(_b.Y + side * 4.0 * Rnd(), 1.0, W - 1.0);
            if (Math.Abs(ty - 34) < DrawnPost + 1.5) ty = 34 + side * (DrawnPost + 1.5);
            _b.State = BallState.Flight; _b.Holder = null; _b.FX0 = _b.X; _b.FY0 = _b.Y; _b.FX1 = tx; _b.FY1 = ty; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max(0.6 / BallK, Dist(_b.X, _b.Y, tx, ty) / (15.0 * BallK));
            _b.Lofted = true; _b.Chip = false; _b.IsShot = false; _b.IsCross = false; _b.Switch = false; _b.Central = false; _b.Rushed = false; _b.Throw = false; _b.Receiver = null; _b.Passer = blk; _b.LastTeam = blk.Team; _kick = true;
            _crossBlockT1 = _b.FT1;
        }
        private double _crossBlockT1 = -1;   // kesilen ortadan sapan uçuşun bitiş anı: yere inince sahipsiz topun kaynağı 1 (kesilen orta) yazılır — ölçüm (DbgCornerSrc)

        private void Clearance(PS d)
        {
            ClearOffside();   // rakibin kontrollü uzaklaştırması
            double tx, ty;
            double gxd = Gx(d.Team, d.X);
            bool wideD = Math.Abs(d.Y - 34) > 10, pressedD = Nearest(1 - d.Team, d.X, d.Y, 3.0) != null;
            if (gxd < 18 && Rnd() < (gxd < 12 ? _c.MatchClearBehind[0] : _c.MatchClearBehind[1])) { tx = Gx(d.Team, -1.5 - 2.0 * Rnd()); ty = 34 + (d.Y < 34 ? -1 : 1) * (DrawnPost + 1.5 + 6.0 * Rnd()); }   // kendi kalesinin arkasına uzaklaştırır (direğin dışından, havadan): top çizgiyi geçince korner — MatchClearBehind: kendi 12 m'sinde %36, 12–18 m'de %14 (maç başına korner sayısı buradan ve MatchCrossBlockCorner'dan ayarlanır)
            else if (wideD && (pressedD || gxd < 40) && Rnd() < _c.MatchClearTouch) { tx = Gx(d.Team, gxd + 8 + Rnd() * 14); ty = d.Y < 34 ? -1.5 - 2.0 * Rnd() : W + 1.5 + 2.0 * Rnd(); }   // kanatta (|y − 34| > 10) baskı altında ya da kendi 40 m'sinde: topu taça çıkarır (güvenli uzaklaştırma — rakibin tacı)
            else { tx = Gx(d.Team, Gx(d.Team, d.X) + 18 + Rnd() * 12); ty = Clamp(d.Y + Gauss() * 12, -3, W + 3); }   // yanal sapma σ 12 m: kanattan uzaklaştırma kendiliğinden de taça gidebilir (çizgiden 12 m'de %16)
            _b.State = BallState.Flight; _b.Holder = null; _b.FX0 = _b.X; _b.FY0 = _b.Y; _b.FX1 = tx; _b.FY1 = ty; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max(0.6 / BallK, Dist(d.X, d.Y, tx, ty) / (15.0 * BallK));
            _b.Lofted = true; _b.Chip = false; _b.IsShot = false; _b.IsCross = false; _b.Switch = false; _b.Central = false; _b.Rushed = false; _b.Throw = false; _b.Receiver = null; _b.Passer = d; _b.LastTeam = d.Team; _kick = true;
            if (_chain == null || _chain.Team != d.Team) StartChain(d.Team);
        }

        /// <summary>Savunmacı topu kesti / müdahaleyi kazandı: kendi ceza sahasındaysa top rakibin önüne düşmez — ya alır (%45) ya uzaklaştırır (%40), yalnız %15 boş top; sahanın kalanında eski oran (alır / 2–4 m açığa çıkar).
        /// Ölçü: forvetin şutlarının takım-maç başına 1,65'i kesilen pasın sekmesinden, 0,68'i kazanılan müdahalenin açığa çıkan topundan geliyordu (ceza sahasında boş top hep forvete kalıyordu).</summary>
        private void DefenderWon(PS d, double gainP, double vx, double vy, int src)
        {
            bool ownBox = Gx(d.Team, _b.X) < 21 && Math.Abs(_b.Y - 34) < 20.16;
            double r = Rnd();
            // çizgi dibindeki mücadele (MatchTouchZone 5 m): top MatchDuelTouch (%70) ile taça çıkar — çoğu savunmacıdan (hücum edenin tacı, %65), kalanı hücumcudan
            if (!ownBox && Math.Min(_b.Y, W - _b.Y) < _c.MatchTouchZone && Rnd() < _c.MatchDuelTouch) { Loose(_b.X, _b.Y, vx * 0.4, (_b.Y < 34 ? -1 : 1) * (3.0 + 2.0 * Rnd()), Rnd() < 0.65 ? d.Team : 1 - d.Team, 0, 0, src); return; }
            if (ownBox) { if (r < 0.45) Gain(d, true); else if (r < 0.85) { _b.Holder = null; Clearance(d); } else Loose(_b.X, _b.Y, vx, vy, d.Team, 0, 0, src); }
            else if (r < gainP) Gain(d, true); else Loose(_b.X, _b.Y, vx, vy, d.Team, 0, 0, src);
        }

        // =====================================================================
        // Müdahale, faul
        // =====================================================================
        private PS _runRecv;   // koşusunun yoluna pas verilen alıcı (Pass): topla aynı anda varır ve alınca koşusunu sürdürür; topu alınca / yeni pasta sıfırlanır
        private PS _passH; private readonly List<PS> _passFront = new List<PS>();
        /// <summary>YAKINDAN GEÇİLEN RAKİP (her adım, top ayaktayken): topu tutanın önünde (takım bakışıyla 0,3 m+ ileride) ve MatchPassedNear (3 m) içinde görülen rakip, sonra 1 m+ geride kalırsa "geçilmiş" sayılır —
        /// mücadele olsun olmasın (yanından koşup geçmek de): BeatN gözlem sayacı artar. Mücadeleyle geçilen rakip orada sayılır, listeden çıkar (iki kez sayılmaz). Kaleci sayılmaz.
        /// Liste sahiplikle başlar (Gain: _passH = null). Kura kullanmaz.</summary>
        private void TrackPassed(PS h)
        {
            if (_passH != h) { _passH = h; _passFront.Clear(); }
            double hx = Gx(h.Team, h.X), near = _c.MatchPassedNear; if (near <= 0) return;
            foreach (var o in _t[1 - h.Team].Pitch)
            {
                if (o.Gk) continue;
                double ox = Gx(h.Team, o.X);
                if (ox - hx > 0.3 && Dist(o, h) < near) { if (!_passFront.Contains(o)) _passFront.Add(o); }
                else if (hx - ox > 1.0 && _passFront.Remove(o))
                {
                    h.BeatN++;
                    if (o.Pressing && Dist(o, h) < near + 2)
                        OpenTransition(h, o, h.X, h.Y, false, 4);
                }
            }
        }

        // Topu vücuduyla saklayan oyuncu hızından çok dengesine ve gücüne dayanır.
        private static double ShieldCarry(PS h, PS d, double speed)
        {
            double carry = h.Comp[(int)Comp.Carry], gap = Dist(h, d);
            double facing = Math.Sqrt(h.FaceX * h.FaceX + h.FaceY * h.FaceY);
            if (gap < 0.01 || gap >= 1.85 || facing < 0.1) return carry;
            double front = ((d.X - h.X) * h.FaceX + (d.Y - h.Y) * h.FaceY) / (gap * facing);
            double weight = Clamp((1.85 - gap) / 0.8, 0, 1) * Clamp(0.23 - 0.25 * front, 0, 0.42)
                * (1 - 0.55 * Clamp((speed - 2) / 4, 0, 1));
            double protection = 0.6 * h.A.Fm(Attr.Balance) + 0.4 * h.A.Fm(Attr.Strength);
            return carry + weight * (protection - carry);
        }

        private static double StumbleTime(PS loser, PS winner, double seconds)
        {
            double contact = Clamp((2.0 - Dist(loser, winner)) / 0.9, 0, 1);
            return seconds * (1 + contact * 0.018 * (12 - loser.A.Fm(Attr.Balance)));
        }

        // İlk hamlede geciken oyuncunun erişebildiği mesafe azalır. Yerleşmiş blok etkilenmez.
        private double TackleReach(PS h, PS d, bool dribbling, bool blocked)
        {
            double radius = dribbling ? 2.3 : 2.0;
            if (blocked) return radius;
            double sudden = Math.Max(Clamp(1.25 - (_tm - h.ReceivedAt), 0, 1), dribbling ? 0.65 : 0);
            double read = (d.A.Fm(Attr.Anticipation) + d.A.Fm(Attr.Tackling)) / 40.0;
            return radius - sudden * RhythmGap(d) * (0.32 - 0.18 * read);
        }

        private void Tackles()
        {
            var h = _b.Holder; if (h == null || _restart != Restart.None) return;
            TrackPassed(h);
            if (h.GkHands || _gkKick == h) return;
            var att = _t[h.Team]; var def = _t[1 - h.Team];
            bool holderInBox = Gx(h.Team, h.X) > 88.5 && Math.Abs(Gy(h.Team, h.Y) - 34) < 20.16;
            var tc = _tackleCand; tc.Clear(); var tk = _tackleKey; tk.Clear();
            foreach (var x in def.Pitch) if (!x.Gk || holderInBox && KeeperReady(x)) { tc.Add(x); tk.Add(Dist(x, h)); }
            SortByKey(tc, tk);   // en yakın iki savunmacı (kararlı sıra)
            PS tc0 = tc.Count > 0 ? tc[0] : null, tc1 = tc.Count > 1 ? tc[1] : null;   // döngüden önce sabitlenir (eski ToList kopyası gibi)
            for (int ti2 = 0; ti2 < 2; ti2++)   // kaleci de ceza sahasındaki topu tutana ayağına dalar
            {
                var d = ti2 == 0 ? tc0 : tc1; if (d == null) break;
                if (_b.State != BallState.Held || _b.Holder != h) break;
                bool inBox = holderInBox;
                bool sixYard = Gx(h.Team, h.X) >= 96 && Math.Abs(Gy(h.Team, h.Y) - 34) < 12;   // altıpas çevresi: savunmacı beklemez, hemen uzanır
                bool blocked = h.BlockedBy == d;   // topu tutan bu savunmacının gövdesine takıldı: geçmek için ikili mücadele (bekleme süresi aranmaz, %60)
                if (!blocked && (_tm < d.TackleCd - (inBox ? 3.0 : 0) || _tm < d.BeatenUntil)) continue;   // ceza sahasında bekleme süresi 2 sn (dışarıda 5)
                // sürücüye karşı ikili mücadele: top ayakta hızlı ilerlerken (3 m/s'den hızlı) önündeki savunmacı 2,3 m'den müdahaleye girer, fırsat ×1,5
                double hSpeed = Math.Sqrt(h.VX * h.VX + h.VY * h.VY);
                bool fromBehind = ChasingFromBehind(h, d, hSpeed);
                bool dribbling = h.Carrying && hSpeed > 3.0 && !fromBehind;
                double behindF = fromBehind ? 0.35 + 0.5 * d.A.Fm(Attr.Tackling) / 20.0 : 1.0;   // arkadan: 0,35–0,85 (iyi Tackling yetişip alır, zayıfı yanından koşar)
                // karşı pres: pencerede (2 + 4 CounterPress sn), rakip yarı sahasında (topu tutan kendi kalesine 50 m içinde) karşı presli savunmacı (CounterPress ≥ 0,6) topu yeni alana hemen dalar ("beş saniye kuralı"): bekleme yok, fırsat × (1 + MatchCpTackle × karşı pres payı)
                if (def.Regrouping) continue;   // Regroup: ilk presçi yavaşlatır, dalmaz — "slow down the ball-carrier"
                bool cpTackle = CounterTackle(def, h);
                double cpBoost = cpTackle ? 1 + _c.MatchCpTackle * (def.D.CounterPress - 0.5) * 2 : 1.0;
                // Temiz ilk kontrolde temkinli ol, top açıldığında olağan müdahale sıklığına yaklaş.
                double just = _tm - h.ReceivedAt < 1.0 && !inBox && !dribbling && !cpTackle ? 0.5 + 0.5 * TouchCue(h) : 1.0;
                double caught = fromBehind && Dist(d, h) < 1.9 ? 2.0 : 1.0;   // arkadan yetişen (1,9 m) hemen dalar (fırsat ×2: ortalama ~2 sn içinde): aynı hızda arkasında koşup durmaz
                double hard = 0.6 + 0.8 * def.D.Tackle;   // müdahale talimatı: fırsat ×0,68 (Stay on feet: durur, eşlik eder) … ×1,32 (Get stuck in: adamına girer)
                bool marker = def.Marks.TryGetValue(d, out var myMan) && myMan == h;   // markajcı kendi adamına: markaj talimatı sıkıysa daha çok dalar (Man-to-man ×1,24, Zonal ×0,76); müdahale başına faulü az değişir (MatchFoulMarkK)
                if (marker) hard *= 0.7 + 0.6 * def.D.Mark;
                // YOLDAKİ SAVUNMACI (karar): ceza sahası dışında, topla koşan sürücünün koşu yönünde (yönle arası MatchTackleInPathCos'tan dar: 0,5 = 60°) duran savunmacı kuraya kalmaz — fırsatı en az MatchTackleInPath
                // (× müdahale talimatı, en çok 1: Stay on feet 0,68): sürücü 2,3 m'lik alanı tek adımda geçtiğinden savunmacıların yarısı hiç dalmadan geçiliyordu (ölçü: maçta yakından geçilen 128 rakibin 81'i mücadelesiz)
                bool inPath = dribbling && !inBox && ((d.X - h.X) * h.VX + (d.Y - h.Y) * h.VY) > _c.MatchTackleInPathCos * hSpeed * Math.Max(0.1, Dist(d, h));
                double chance = blocked ? 0.60 : (sixYard ? 0.55 : inBox ? 0.30 : 0.20) * (dribbling ? 2.4 : 1.0) * just * behindF * caught * hard * cpBoost;
                if (inPath && !blocked) chance = Math.Max(chance, _c.MatchTackleInPath * Math.Min(1.0, hard));
                if (Dist(d, h) > TackleReach(h, d, dribbling, blocked) || Rnd() > chance) continue;   // her adımda değil: müdahale fırsatı (%20; sürücüye ×1,8); altıpasta hemen (kale önünde topu tutan 3 rakibin arasında 2 sn dolaşamaz)
                d.TackleCd = _tm + 5.0; def.Stats.Tackles++;
                double A = Eff(h, ShieldCarry(h, d, hSpeed)), D = Eff(d, d.Comp[(int)Comp.Defend]);
                double timing = dribbling ? TackleTiming(h, d) : 0;
                if (dribbling) D += 3.6 * timing + 3.5 * RecoveryLoad(h);
                // ÇALIM TABANI (karar): topla savunmacının üstüne giden sürücü (dribbling) eşit nitelikte %50 değil lojistik(MatchDribbleBias) = %40 kazanır (gerçek lig ortalaması %37), tavanı MatchDribbleWinMax;
                double p = MatchRatings.Logistic(MatchRatings.Logit(0.50) + _c.MatchDuelSlope * (D - A) - _c.MatchTackleRash * (def.D.Tackle - 0.5) * 2 - (dribbling ? _c.MatchDribbleBias : 0));
                if (dribbling) p = Math.Max(p, 1 - _c.MatchDribbleWinMax);
                p = 1 - (1 - p);
                bool defWins = Rnd() < p;
                var lane = LaneOf(h.Team, h.Y); var phase = PhaseOf(h.Team, h.X);
                h.DuelUntil = d.DuelUntil = _tm + 0.5; _duelA = h.P.Id; _duelB = d.P.Id;   // mücadele anı: ikisi de bir adım yerinde (ekranda vurgulanır)
                if (defWins) { d.Rec.DuelsWon++; h.Rec.DuelsLost++; d.Rec.Points += 0.03; h.Rec.Points -= 0.02; def.Stats.TacklesWon++; Bump(d, 0.03); Bump(h, -0.03); if (Diag) { DbgTempo[h.Team, 2]++; if (dribbling) DbgDrib[h.Team, 4]++; } } else { h.Rec.DuelsWon++; d.Rec.DuelsLost++; h.Rec.Points += 0.03; d.Rec.Points -= 0.02; Bump(h, 0.03); Bump(d, -0.03); h.BeatN++; h.LastChallenge = _tm; _passFront.Remove(d); }   // ikili mücadele ruh haline küçük iz bırakır
                Emit(MatchEventType.Tackle, h.Team, lane: lane, phase: phase, player: h.P.Id, other: d.P.Id, success: !defWins, text: defWins && _chain != null && _chain.Highlight >= 1 ? $"{Surname(d.P.Name)} wins the ball from {Surname(h.P.Name)}" : "");
                double foul = FoulChance(h, d, fromBehind, inBox, marker);
                if (Rnd() < foul) { Foul(att, def, h, d, phase, lane, fromBehind); return; }
                if (defWins) CreditCover(d, h);
                if (defWins) { h.BeatenUntil = _tm + StumbleTime(h, d, 1.5 + 0.20 * timing); h.TackleCd = _tm + 3.0; var sq = Squirt(); DefenderWon(d, Range(_c.MatchTackleKeep, 0.35), sq.vx, sq.vy, 7); }   /* müdahaleyi kazanan çoğunlukla topu ayağına alır (MatchTackleKeep); alamazsa top açığa seker (rastgele yöne) */   // topu kaptıran 1,5 sn dönemez, 3 sn geri müdahale edemez (pinpon olmasın)
                else { ErrorReaction(d, h.X, h.Y, false); d.BeatenUntil = _tm + StumbleTime(d, h, (0.25 + 1.5 * def.D.Tackle) * (1 - 0.28 * timing)); StartPursuit(d, h); h.NextDecision = Math.Min(h.NextDecision, _tm + 0.3); }   // geçilen savunmacı yerinden çıkmış sayılır: Get stuck in 1,6 sn ("defenders drawn out of position"), Standard 1,0, Stay on feet 0,4 (ayakta kalır, kale tarafında)
            }
        }

        /// <summary>Müdahale talimatının faul çarpanı: Standard (düğme 0,5) 1; Stay on feet (0,1) MatchFoulStayFeet, Get stuck in (0,9) MatchFoulStuckIn — arası doğrusal (bağırışın kaydırdığı düğme de).</summary>
        private double FoulInstr(double tackle) { double k = (tackle - 0.5) / 0.4; return k < 0 ? 1 + (1 - _c.MatchFoulStayFeet) * k : 1 + (_c.MatchFoulStuckIn - 1) * k; }

        // Arkadan kovalamayı saha ekseninden değil topu taşıyanın gidiş yönünden ölç.
        private static bool ChasingFromBehind(PS h, PS d, double speed) =>
            speed > 3 && (d.X - h.X) * h.VX + (d.Y - h.Y) * h.VY < -0.5 * speed;

        private static double ChallengeRisk(PS h, PS d)
        {
            double dx = h.X - d.X, dy = h.Y - d.Y;
            double approach = ((d.VX - h.VX) * dx + (d.VY - h.VY) * dy) / Math.Max(0.25, Dist(h, d));
            double closing = Clamp((approach - 1) / 7, 0, 1);
            double control = (2 * d.A.Fm(Attr.Tackling) + d.A.Fm(Attr.Decisions) + d.A.Fm(Attr.Anticipation)) / 80.0;
            return Clamp(0.16 + closing * (0.85 - 0.3 * control) + 0.21 * Tire(d) - 0.23 * control, 0, 1);
        }

        // Mono ve .NET, işaretli sıfırı farklı biçimlendirebilir. Yalnızca
        // rapor metnini yuvarla. Ruh halinin sayısal değeri aynen kalır.
        private static string MoodText(double mood)
        {
            double rounded = Math.Round(mood, 2, MidpointRounding.AwayFromZero);
            return rounded == 0 ? "+0.00" : rounded.ToString("+0.00;-0.00", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static double AngerSensitivity(PS p) =>
            (0.6 + 0.8 * p.A.Fm(Attr.Aggression) / 20.0) * (1 - 0.24 * Personality(p, HiddenAttr.Temperament));

        private double FoulChance(PS h, PS d, bool fromBehind, bool inBox, bool marker)
        {
            var def = d.Own;
            // Pres talimatı müdahale sayısını etkiler. Tek müdahalenin maliyeti yaklaşma hızına bağlı.
            double contact = 1 + _c.MatchFoulPressK * (ChallengeRisk(h, d) - 0.35);
            double marking = marker ? (1 + _c.MatchFoulMarkK * (def.D.Mark - 0.5))
                * (0.85 + 0.3 * (1 - d.A.Fm(Attr.Marking) / 20.0)) : 1.0;
            double anger = 1 + _c.MatchAngerFoulK * d.Anger * (d.Rec.Yellow >= 1 ? _c.MatchAngerBookedK : 1.0);
            return Clamp(_c.MatchFoulPct / 100.0 * (inBox ? _c.MatchBoxFoulK : 0.30)
                * (0.6 + 0.4 * d.A.Fm(Attr.Aggression) / 20.0) * (0.8 + 0.4 * d.P.Hidden.Fm(HiddenAttr.Dirtiness) / 20.0)
                * (fromBehind ? 1.6 * (1 - 0.14 * Personality(d, HiddenAttr.Sportsmanship)) : 1.0)
                * FoulInstr(def.D.Tackle) * contact * marking
                * (d.Rec.Yellow >= 1 ? _c.MatchFoulBookedK : 1.0) * def.ShFoul * anger, 0, 1);
        }

        private (double red, double yellow) CardChances(PS h, PS d, MatchPhase phase, bool fromBehind)
        {
            if (_tm < _cardFrom) return (0, 0);
            double danger = ChallengeRisk(h, d) + (fromBehind ? 0.38 : 0);
            if (d.Pressing && CounterActive(h.Team)) danger += 0.12;
            double scale = Clamp(0.2 + danger, 0, 1.45);
            double redK = _c.MatchPressFoulRedK + (1 - _c.MatchPressFoulRedK) * scale;
            double yellowK = _c.MatchPressFoulYellowK + (1 - _c.MatchPressFoulYellowK) * scale;
            double dirt = d.P.Hidden.Fm(HiddenAttr.Dirtiness) / 20.0;
            double red = _cardBoost * _c.MatchRedPct / 100.0 * (0.5 + dirt) * redK;
            double yellow = _cardBoost * _c.MatchYellowPct / 100.0 * (0.7 + 0.6 * dirt) * yellowK
                * (phase == MatchPhase.Create ? 1.3 : 1.0) * (d.Own.In.Home ? 1.0 - 0.06 * HomeFill : 1.0 + 0.06 * HomeFill)
                * (d.Rec.Yellow >= 1 ? _c.MatchYellowBookedK : 1.0)
                * (1 + _c.MatchAngerCardK * d.Anger * (d.Rec.Yellow >= 1 ? _c.MatchAngerBookedK : 1.0));
            return (red, yellow);
        }

        private void Foul(TS att, TS def, PS a, PS d, MatchPhase phase, Lane lane, bool fromBehind = false)
        {
            def.Stats.Fouls++; d.Rec.Fouls++; d.Rec.Points -= 0.02; if (Diag) DbgDrib[att.Index, 5]++;
            a.Anger = Math.Min(1, a.Anger + _c.MatchAngerFouled * (fromBehind ? 1.5 : 1.0) * a.AngerK);   // faul yiyen sinirlenir (MatchAngerFouled; arkadan ×1,5; Aggression'a göre)
            Emit(MatchEventType.Foul, def.Index, lane: lane, phase: phase, player: d.P.Id, other: a.P.Id, text: $"Foul by {Surname(d.P.Name)} on {Surname(a.P.Name)}");
            bool pressFoul = Gx(att.Index, a.X) < L / 2; // Sadece eski bölgesel istatistik için.
            var (red, yellow) = CardChances(a, d, phase, fromBehind);
            if (Diag) { DbgCard[def.Index, 0] += red; DbgCard[def.Index, d.Rec.Yellow >= 1 ? 2 : 1] += yellow; if (pressFoul) DbgCard[def.Index, 3]++; if (d.Rec.Yellow >= 1) DbgCard[def.Index, 4]++; }   // tanı: kart olasılıklarının toplamı (beklenen doğrudan kırmızı, sarı, ikinci sarı), pres faulü ve sarı kartlının faulü sayısı
            double r = Rnd();
            if (r < red) SendOff(def, d, "Red card", true);
            else if (r < red + yellow)
            {
                if (d.Rec.Yellow >= 1) SendOff(def, d, "Second yellow — red card", false);
                else { d.Rec.Yellow++; def.Stats.Yellows++; d.Rec.Points -= 0.10; Bump(d, -0.20); d.Anger = Math.Min(1, d.Anger + _c.MatchAngerOnYellow * d.AngerK); Emit(MatchEventType.YellowCard, def.Index, player: d.P.Id, text: $"Yellow card: {Surname(d.P.Name)}"); }
            }
            double ax = Gx(att.Index, a.X), ay = Gy(att.Index, a.Y);
            if (ax > 88.5 && Math.Abs(ay - 34) < 20.16) { _penFouler = d; SetRestart(Restart.Penalty, att.Index, Gx(att.Index, 94), 34, 4.0); _penFouler = null; }   // penaltı: kurulum BeginPenalty'de (geç bayrak sürüyorsa SetRestart ofsayt çalar — penaltı verilmez)
            else SetRestart(Restart.FreeKick, att.Index, a.X, a.Y, 4.0);
        }

        /// <summary>Ayıklama (harness): takımın saha oyuncularından (ileriden geriye: forvet, kanat…) k tanesini hemen oyundan atar — eksik adamla oyun ölçümü.</summary>
        public void DebugSendOff(int team, int k)
        {
            var t = _t[team];
            foreach (var p in t.Pitch.Where(x => !x.Gk).OrderBy(x => x.Row).ThenBy(x => Math.Abs(x.Col - 2)).Take(k).ToList()) SendOff(t, p, "Red card (debug)", true);
        }

        private void SendOff(TS t, PS p, string label, bool straight)
        {
            p.Rec.Red = true; t.Stats.Reds++; p.Rec.Points -= 0.60;
            p.OnPitch = false; p.Rec.OffSecond = (int)_tm;
            foreach (var q in t.Pitch) Bump(q, -0.15);   // on kişi kalmak takımın moralini düşürür
            Emit(MatchEventType.RedCard, t.Index, player: p.P.Id, text: $"{label}: {Surname(p.P.Name)} ({t.Men} men)");
            if (p.Gk) ReplaceKeeper(t); else AiHole(t, p.Slot);
            RefreshMenDials();
        }

        /// <summary>Kart veya sakatlık alan paylaşımını ve koşu yükünü değiştirir.
        /// Yeni taktiği menajer seçer. AI, sayısal üstünlüğe ve eksiğe AiManage içinde tepki verir.</summary>
        private void RefreshMenDials()
        {
            for (int i = 0; i < 2; i++)
            {
                var t = _t[i];
                t.Missing = Math.Max(0, 11 - t.Men);
                var d = t.BaseD.Clone();
                // Geçici kenar talimatının etkisi beş dakikada söner.
                double f = t.ShUntil > -1e8 ? Clamp((t.ShUntil - _tm) / 300.0, 0, 1) : 0;
                if (f > 0) { d.Tempo = Clamp(d.Tempo + t.ShTempo * f, 0, 1); d.Press = Clamp(d.Press + t.ShPress * f, 0, 1); d.Risk = Clamp(d.Risk + t.ShRisk * f, 0, 1); d.Line = Clamp(d.Line + t.ShLine * f, 0, 1); d.Tackle = Clamp(d.Tackle + t.ShTackle * f, 0, 1); d.Forward = Clamp(d.Forward + t.ShForward * f, 0, 1); }
                else if (t.ShUntil > -1e8) t.ShUntil = -1e9;
                t.ShFoul = 1 + t.ShFoulK * f; t.ShErr = 1 + t.ShErrK * f;
                t.D = d;
            }
        }

        // =====================================================================
        // Ruh hali ve bağırışlar
        // =====================================================================
        private double _moodTick; private int _lastGoalTeam = -1;
        private static readonly double MoodDecayK = DMath.Exp(-Dt / 900.0), AngerDecayK = DMath.Exp(-Dt / 600.0);   // adım başına sönme: ruh hali 15 dk, öfke 10 dk zaman sabiti

        /// <summary>Ruh hali durumu (kartlardaki yüz): ≥ 0,55 Fired up · ≥ 0,22 Motivated · ≥ 0,08 Composed · (−0,08, 0,08) Calm · > −0,22 Nervous · > −0,50 Frustrated · Deflated.</summary>
        private static int MoodStateOf(double m) => m >= 0.55 ? 3 : m >= 0.22 ? 2 : m >= 0.08 ? 1 : m > -0.08 ? 0 : m > -0.22 ? -1 : m > -0.50 ? -2 : -3;
        /// <summary>Gösterilen durum: öfke ≥ 0,45 ve ruh hali Motivated'ın altındaysa Angry (4); dalgınlık ≥ 0,5 ve ruh hali Nervous–Composed arasındaysa Distracted (5); yoksa ruh hali durumu.</summary>
        private static int StateOf(PS p) { int m = MoodStateOf(p.Mood); if (p.Anger >= 0.45 && m <= 1) return 4; if (p.Distract >= 0.5 && m >= -1 && m <= 1) return 5; return m; }
        /// <summary>Ruh haline olay payı (duyarlılıkla ölçekli, ±1'de kesilir).</summary>
        private void Bump(PS p, double d) => p.Mood = Clamp(p.Mood + d * p.Sens, -1, 1);
        /// <summary>Oyuncunun t anındaki enerjisi (günlükten; yalnız KeepFrames — canlı ekran): motor ekranın önünde koşar (sonraki haylaytı bulmak için dakikalarca ilerleyebilir) —
        /// kondisyon çubuğu oyuncunun ilerideki sakatlığını (enerji 45'e iner) ekranda sakatlık görünmeden göstermesin. Günlük yoksa (kare tutulmayan maç) motorun şimdiki enerjisi.</summary>
        private static double EnergyAt(PS p, double t)
        {
            var log = p.EnergyLog; if (log == null || log.Count == 0) return p.Energy;
            int lo = 0, hi = log.Count - 1; if (log[0].t > t) return log[0].e;
            while (lo < hi) { int mid = (lo + hi + 1) / 2; if (log[mid].t <= t) lo = mid; else hi = mid - 1; }
            return log[lo].e;
        }
        /// <summary>Oyuncunun t anındaki enerjisi (EnergyAt); oyuncu bu maçta yoksa NaN.</summary>
        public double EnergyAt(int playerId, double t) { foreach (var p in _all) if (p.P.Id == playerId) return EnergyAt(p, t); return double.NaN; }
        /// <summary>Enerji günlüğüne şimdiki değeri yazar (yalnız KeepFrames): 5 sn'lik örneklemeden ve ani değişimlerden (sakatlık, devre arası, oyuna giriş).</summary>
        private void LogEnergy(PS p) { if (KeepFrames) (p.EnergyLog ??= new List<(float, float)>(1200)).Add(((float)_tm, (float)p.Energy)); }
        private double _energyLogAt;

        /// <summary>t anındaki durum (günlükten): motor ekranın önünde koşar — gol ekranda görünmeden yüz gülmesin.</summary>
        private static int MoodAt(PS p, double t)
        {
            var log = p.MoodLog; if (log == null || log.Count == 0) return 0;
            for (int i = log.Count - 1; i >= 0; i--) if (log[i].t <= t) return log[i].s;
            return log[0].s;
        }
        /// <summary>Her adım: ruh hali moral tabanına doğru söner; 5 saniyede bir durum günlüğü, Berate'in gecikmeli tepkisi ve bağırış paylarının sönmesi (RefreshMenDials).</summary>
        // Topa dokunmasa da pres, markaj ve mücadele oyuncuyu oyunda tutar.
        private double FocusTarget(PS p, int lead)
        {
            double conc = p.A.Fm(Attr.Concentration) / 20.0;
            bool involved = p.Pressing || p.Chase || _tm < p.DuelUntil ||
                (p.Own.Marks.TryGetValue(p, out var runner) && runner.OnPitch && Dist(p, runner) < 6);
            double quiet = involved || p.Gk ? 0 : Clamp((_tm - p.LastTouch - 300) / 360.0, 0, 1);
            double late = _r.TotalSeconds - _tm < 900 ? 0.15 * (1 - conc) : 0;
            if (!involved) quiet += 0.25 * Tire(p) * (1 - 0.75 * conc);
            return Clamp((quiet + (lead >= 3 ? 0.4 : 0) + late) * (1.3 - 0.6 * conc), 0, 1);
        }

        private static double FocusDelay(PS p) =>
            p.Distract * (0.04 + 0.14 * (1 - p.A.Fm(Attr.Concentration) / 20.0))
            + (p.Gk ? 0 : 0.10 * Tire(p));

        // Yerinde bir uyarıdan on dakika sonra. Küçük nitelik farkları
        // tek başına tepkiyi bir uçtan diğerine taşımasın.
        // Rakip kaleye giden riskli paslar, ortalar, taçlar ve havadan uzun toplar
        // kısa pas hatası sayılmaz. Topun kaybedildiği yer, hatanın ağırlığını belirler.
        private void InterceptedPassReaction()
        {
            var p = _b.Passer;
            if (p == null || p.Team != _b.LastTeam || _b.IsCross || _b.Lofted || _b.Chip || _b.Throw ||
                _b.IsShot || Dist(_b.FX0, _b.FY0, _b.FX1, _b.FY1) > 25) return;
            ErrorReaction(p, _b.X, _b.Y, true);
        }

        private void ErrorReaction(PS p, double x, double y, bool pass)
        {
            if (!p.OnPitch || _tm - p.LastErrorAt < 45) return;
            double threat = Clamp((36 - Gx(p.Team, x)) / 24, 0, 1)
                * Clamp((30 - Math.Abs(y - 34)) / 18, 0, 1);
            if (threat <= 0) return;
            if (!pass)
            {
                // Baskıya çıkan oyuncunun arkasında kademe varsa sıradan bir
                // geçilme sayılır. Ek tepki yalnız kaleye doğrudan yol açıldığında var.
                double depth = Gx(p.Team, x);
                if (depth > 25 || threat < 0.35) return;
                foreach (var cover in p.Own.Pitch)
                {
                    if (cover == p || cover.Gk) continue;
                    double behind = depth - Gx(p.Team, cover.X);
                    if (behind < 0 || behind > 12) continue;
                    double pathY = y + (34 - y) * behind / Math.Max(1, depth);
                    if (Math.Abs(cover.Y - pathY) <= 5.5) return;
                }
            }
            p.LastErrorAt = _tm;
            double composure = Clamp((p.A.Fm(Attr.Composure) - 10) / 10.0, -1, 1);
            double reaction = threat * (1 - 0.30 * composure - 0.20 * Personality(p, HiddenAttr.Pressure));
            // Müdahalede zaten küçük bir ikili mücadele tepkisi var. Ek etki geçicidir.
            double loss = (pass ? 0.11 : 0.07) * reaction;
            Bump(p, -loss);
            p.Distract = Math.Max(p.Distract, 0.10 * reaction);
            OnSkillSample?.Invoke(p.P.Id, pass ? "PassErrorMood" : "DefensiveErrorMood", loss);
        }

        private static double FeedbackResponse(PS p)
        {
            double resolve = Clamp((p.A.Fm(Attr.Determination) - 7) / 10.0, 0, 1);
            return Clamp(-0.20 + 0.65 * resolve
                + 0.10 * Personality(p, HiddenAttr.Professionalism)
                + 0.07 * Personality(p, HiddenAttr.Ambition), -0.30, 0.50);
        }

        // Başlangıç morali MoraleF ile bir kez uygulanır. Maç içi etki başlangıçtan
        // sapmadır. Böylece aynı moral, maç günündeki tepkiyle yeniden ödüllendirilmez.
        private static double LiveMoodFactor(PS p) =>
            (1 + Clamp(p.Mood - p.MoodBase, -1, 1) * p.MoodW) * (1 - 0.01 * p.Distract - 0.02 * p.Anger);

        private void MoodTick()
        {
            foreach (var p in _all) if (p.OnPitch) { p.Mood = p.MoodBase + (p.Mood - p.MoodBase) * MoodDecayK; p.Anger *= AngerDecayK; p.MoodF = LiveMoodFactor(p); }
            if (_tm < _moodTick) return;
            _moodTick = _tm + 5.0;
            foreach (var p in _all)
            {
                if (!p.OnPitch) continue;
                // dalgınlık hedefi: saha oyuncusu 5 dakikadır topa dokunmadıysa yükselmeye başlar (11 dakikada 1); 3+ fark rahatlığı +0,4; son 15 dakika +0,15 × (1 − Concentration/20); Concentration düşükse ×1,3'e kadar, yüksekse ×0,7 — 30 sn zaman sabitiyle hedefe gider
                int diff = p.Team == 0 ? _r.HomeGoals - _r.AwayGoals : _r.AwayGoals - _r.HomeGoals;
                double target = FocusTarget(p, diff);
                p.Distract += (target - p.Distract) * 0.15;
                int st = StateOf(p); if (st != p.MoodState) { p.MoodState = st; p.MoodLog.Add(((float)_tm, (sbyte)st)); }
                if (Diag && ((int)_tm) % 30 == 0) System.Threading.Interlocked.Increment(ref DbgMood[st + 3]);
            }
            bool any = false;
            foreach (var t in _t)
            {
                if (t.BerateAt > -1e8 && _tm >= t.BerateAt)
                {
                    double heardAt = Math.Max(0, t.BerateAt - 600);
                    t.BerateAt = -1e9;
                    foreach (var p in t.Pitch)
                        if (p.Rec.OnSecond <= heardAt) Bump(p, FeedbackResponse(p) * t.BerateK);
                }
                if (t.ShUntil > -1e8) any = true;
            }
            if (any) RefreshMenDials();
        }

        /// <summary>Takımın bir sonraki bağırışı dinleyeceği an (maç saniyesi; henüz bağırılmadıysa −1e9). Ekran kalan süreyi düğmelerde gösterir.</summary>
        public double ShoutAvailableAt(int team) => _t[team].ShoutAt > -1e8 ? _t[team].ShoutAt + _t[team].ShoutCd : -1e9;

        /// <summary>Bağırışın bağlamı: 1 yerinde (takım olumlu karşılar) · 0 nötr (küçük etki) · −1 ters teper · −2 tepkisiz. Bağlam: skor farkı, kalan dakika, devre, takımın canlı puan ortalaması, topla oynama payı, kartlar / fauller, az önce yenen gol.
        /// Ekran ipucu göstermez, yapay zekâ menajer de bakmaz (AiShout); değerlendirmeyi yalnız motor uygularken yapar (canlı = gün sonu).</summary>
        public (int fit, string hint) ShoutFit(int team, Shout sh)
        {
            var t = _t[team]; var o = _t[1 - team];
            int gf = team == 0 ? _r.HomeGoals : _r.AwayGoals, ga = team == 0 ? _r.AwayGoals : _r.HomeGoals, diff = gf - ga;
            double left = (_r.TotalSeconds - _tm) / 60.0, prog = _tm / Math.Max(1.0, _r.TotalSeconds);
            double avg = 0; int n = 0; foreach (var p in t.Pitch) { avg += p.Rec.RatingAt(prog); n++; } avg = n > 0 ? avg / n : 6.7;
            double poss = t.PossAcc + o.PossAcc > 60 ? t.PossAcc / (t.PossAcc + o.PossAcc) : 0.5;
            bool justConceded = _lastGoalTm > -1e8 && _tm - _lastGoalTm < 300 && _lastGoalTeam >= 0 && _lastGoalTeam != team;
            int cards = t.Stats.Yellows + 2 * t.Stats.Reds, fouls = t.Stats.Fouls, angry = 0, distracted = 0;
            foreach (var p in t.Pitch) { if (p.Anger >= 0.5) angry++; if (p.Distract >= 0.5) distracted++; }
            switch (sh)
            {
                case Shout.Encourage:
                    if (diff >= 3) return (-2, "Cruising — they don't need it");
                    if (diff <= -3) return (-2, "Too far gone — it falls on deaf ears");
                    if (diff >= -1 && diff <= 0) return (1, diff == 0 ? "Level — a push from the bench lifts them" : "A goal down — they'll respond");
                    return (0, diff > 0 ? "Already ahead — a small lift" : "Two down — a small lift at best");
                case Shout.DemandMore:
                    if (diff <= -2) return (-1, "Two or more down — pressure they can't take");
                    if (diff >= 1 && poss < 0.47) return (1, "Ahead but sitting back — they'll push up");
                    if (diff == 0 && _halfTime) return (1, "Level in the second half — they'll go for it");
                    return (0, "They'll raise the tempo a little");
                case Shout.Concentrate:
                    if (diff <= -1) return (-1, "Behind — this only makes them cautious");
                    if (diff >= 1 && left <= 25) return (1, "Protecting a lead late on — heads stay switched on");
                    if (distracted >= 3) return (1, "Minds wandering — this switches them back on");
                    return (0, "A touch more care on the ball");
                case Shout.CalmDown:
                    if (diff <= -2) return (-1, "Losing — calm isn't what they need");
                    if (cards >= 2 || fouls >= 8) return (1, "Cards and fouls piling up — they'll rein it in");
                    if (angry >= 2) return (1, "Tempers fraying — this cools them down");
                    if (justConceded && diff >= -1) return (1, "Rattled after conceding — this settles them");
                    return (0, "Takes a little heat out of the tackles");
                case Shout.Praise:
                    if (diff <= -1 || avg < 6.4) return (-1, "They're not playing well — praise rings hollow");
                    if (diff >= 2 || avg >= 7.0) return (1, "Earned — they'll keep it up");
                    return (0, "A pat on the back");
                default:
                    if (diff >= 1 || avg >= 6.8) return (-1, "They're playing well — a rollicking backfires");
                    if (diff <= -1 && avg < 6.5) return (1, "Behind and poor — the strong characters will react");
                    return (0, "A kick up the backside — the weaker characters may sulk");
            }
        }

        private static double ShoutResponse(PS p, Shout shout, bool negative)
        {
            double pro = Personality(p, HiddenAttr.Professionalism);
            double pressure = Personality(p, HiddenAttr.Pressure);
            double resolve = Clamp((p.A.Fm(Attr.Determination) - 10) / 10.0, -1, 1);
            double response;
            if (negative) response = -0.16 * pressure - 0.12 * pro - 0.08 * resolve;
            else switch (shout)
            {
                case Shout.Encourage:
                    response = 0.16 * resolve - 0.24 * p.Mood;
                    break;
                case Shout.DemandMore:
                    response = 0.15 * pressure + 0.12 * Personality(p, HiddenAttr.Ambition);
                    break;
                case Shout.Concentrate:
                    response = 0.16 * pro + 0.12 * (p.A.Fm(Attr.Concentration) - 10) / 10.0;
                    break;
                case Shout.CalmDown:
                    response = 0.18 * Personality(p, HiddenAttr.Temperament) + 0.12 * pro;
                    break;
                case Shout.Praise:
                    response = 0.10 * pro - 0.22 * p.Mood;
                    break;
                default: response = 0; break;
            }
            return 1 + Clamp(response, -0.30, 0.30);
        }

        /// <summary>Bağlam ve sürpriz kurası takımın tepkisini seçer. Kişilik ve ruh hâli
        /// oyuncu başına şiddeti değiştirir. Azarlamanın ikinci etkisi on dakika sonra gelir.</summary>
        public bool ApplyShout(int team, Shout sh)
        {
            var t = _t[team];
            if (t.ShoutAt > -1e8 && _tm < t.ShoutAt + t.ShoutCd) return false;
            var (fit, _) = ShoutFit(team, sh);
            t.ShoutAt = _tm; t.ShoutCd = 900 + Rnd() * 300;
            bool surprise = false;
            {   // sürpriz (GameConfig.MatchShoutSurprisePct): düşük olasılıkla takım bağırışı beklenmedik karşılar — tepki bir kademe kayar (yerinde → nötr; nötr → yarı yarıya yerinde / ters; ters → nötr; tepkisiz değişmez).
                // Kura her bağırışta çekilir (zar sırası sonuca bağlı değil).
                double u = Rnd() * 100, sp = _c.MatchShoutSurprisePct;
                if (u < sp && fit != -2) { surprise = true; fit = fit == 0 ? (u < sp / 2 ? 1 : -1) : 0; }
            }
            t.ShTempo = t.ShPress = t.ShRisk = t.ShLine = t.ShTackle = t.ShForward = t.ShFoulK = t.ShErrK = 0; t.ShUntil = _tm + 900; t.BerateAt = -1e9;
            double m = 0; string react = fit == 1 ? "the players respond" : fit == 0 ? "a few heads nod" : fit == -1 ? "the players look unsettled" : "no reaction";
            switch (sh)
            {
                case Shout.Encourage: if (fit == 1) { m = 0.20; t.ShRisk = 0.05; t.ShForward = 0.03; } else if (fit == 0) m = 0.07; break;
                case Shout.DemandMore: if (fit == 1) { m = 0.15; t.ShTempo = 0.05; t.ShPress = 0.05; } else if (fit == 0) { m = 0.04; t.ShTempo = 0.03; t.ShPress = 0.03; } else { m = -0.25; t.ShTempo = 0.03; } break;
                case Shout.Concentrate: if (fit == 1) { m = 0.08; t.ShRisk = -0.08; t.ShLine = -0.05; t.ShErrK = -0.05; } else if (fit == 0) { m = 0.03; t.ShRisk = -0.04; t.ShErrK = -0.03; } else { m = -0.10; t.ShTempo = -0.05; }
                    if (fit >= 0) foreach (var p in t.Pitch) p.Distract *= 1 - (fit == 1 ? 0.60 : 0.30) * ShoutResponse(p, sh, false);   // dalgınlık dağılır
                    break;
                case Shout.CalmDown: if (fit == 1) { m = 0.15; t.ShTackle = -0.15; t.ShFoulK = -0.20; } else if (fit == 0) { m = 0.04; t.ShTackle = -0.08; t.ShFoulK = -0.10; } else { m = -0.10; t.ShTackle = -0.08; }
                    if (fit >= 0) foreach (var p in t.Pitch) p.Anger *= 1 - (fit == 1 ? 0.60 : 0.30) * ShoutResponse(p, sh, false);   // öfke yatışır
                    break;
                case Shout.Praise: if (fit == 1) m = 0.25; else if (fit == 0) m = 0.10; else m = -0.30; break;
                default:
                    if (fit == 1) { m = -0.15; t.ShTempo = 0.08; t.ShPress = 0.08; t.ShUntil = _tm + 600; t.BerateAt = _tm + 600; t.BerateK = 1.0; react = "stung into a reaction"; }
                    else if (fit == 0) { m = -0.10; t.ShTempo = 0.04; t.ShPress = 0.04; t.ShUntil = _tm + 600; t.BerateAt = _tm + 600; t.BerateK = 0.6; react = "a few heads drop, a few bristle"; }
                    else { m = -0.40; foreach (var p in t.Pitch) { p.Anger = Math.Min(1, p.Anger + 0.30 * p.AngerK); } }   // yersiz azar: oyuncular menajere kızar
                    break;
            }
            double mood0 = 0, w0 = 0; int n0 = 0; foreach (var p in t.Pitch) { mood0 += p.Mood; w0 += p.MoodW; n0++; }
            if (m != 0) foreach (var p in t.Pitch) Bump(p, m * ShoutResponse(p, sh, m < 0));
            double mood1 = 0; foreach (var p in t.Pitch) mood1 += p.Mood; if (n0 > 0) { mood0 /= n0; mood1 /= n0; w0 /= n0; }
            if (fit == 1) _r.ShoutScore[team]++; else if (fit == -1) _r.ShoutScore[team]--;
            RefreshMenDials();
            Emit(MatchEventType.Shout, team, success: fit >= 0, text: $"{t.In.Name} {(_halfKick ? "at half-time" : "bench")}: \"{Shouts.Label(sh)}!\" — {react}", secret: true);   // devre arasında verilen bağırış (ikinci yarı başlamadan uygulanır) soyunma odası konuşmasıdır: yorum satırı "at half-time"
            {   // taktik kaydı: bağlam, ruh hali (takım ortalaması ve nitelik çarpanı), 15 dakikalık düğme payları, faul / pas hatası / nitelik katsayıları, bekleme
                var (_, hint) = ShoutFit(team, sh); var parts = new List<string>();
                if (t.ShTempo != 0) parts.Add($"tempo {t.ShTempo:+0.00;-0.00}"); if (t.ShPress != 0) parts.Add($"press {t.ShPress:+0.00;-0.00}"); if (t.ShRisk != 0) parts.Add($"risk {t.ShRisk:+0.00;-0.00}"); if (t.ShLine != 0) parts.Add($"line {t.ShLine:+0.00;-0.00}"); if (t.ShTackle != 0) parts.Add($"tackle {t.ShTackle:+0.00;-0.00}"); if (t.ShForward != 0) parts.Add($"forward {t.ShForward:+0.00;-0.00}");
                if (t.ShFoulK != 0) parts.Add($"fouls ×{1 + t.ShFoulK:0.00}"); if (t.ShErrK != 0) parts.Add($"pass error ×{1 + t.ShErrK:0.00}");
                string fitTxt = (fit == 1 ? "fits" : fit == 0 ? "neutral" : fit == -1 ? "backfires" : "no reaction") + (surprise ? " — unexpected reaction" : "");
                TacLog(team, "SHOUT", $"{Shouts.Label(sh)} — {fitTxt} ({hint}) · team mood {MoodText(mood0)} → {MoodText(mood1)} (attributes ×{1 + (mood1 - mood0) * w0:0.000}, fades over ~15 min)"
                    + (parts.Count > 0 ? $" · for {(t.ShUntil - _tm) / 60.0:0} min: {string.Join(", ", parts)}" : "") + (t.BerateAt > -1e8 ? " · individual response in 10 min" : "") + $" · next shout in {t.ShoutCd / 60.0:0.0} min");
            }
            return true;
        }

        // =====================================================================
        // Değişiklik, sakatlık, yorgunluk, bitiş
        // =====================================================================
        /// <summary>Kalede duran sahadan çıktı (kırmızı kart, sakatlık) ya da kale boş kaldı: yapay zekâ kulübü yedek kaleciyi bir saha oyuncusunun yerine sokar; insan takımında motor yedek kullanmaz —
        /// sahada (başka yerde oynayan) kaleci varsa o, yoksa en uzun saha oyuncusu kaleye geçer; menajer istediği oyuncuyu kaleye alabilir (ApplyMove / ApplySub). gone: sakatlanıp çıkan (Gaps) —
        /// boşluğu kaleye geçenin boşalttığı yerdir (Holes).</summary>
        private void ReplaceKeeper(TS t, PS gone = null)
        {
            var sub = t.In.Human ? null : t.Bench.FirstOrDefault(b => !b.OnPitch && b.Rec.OnSecond < 0 && b.P.IsGoalkeeper);
            if (sub != null && CanSub(t))
            {
                var victim = t.Pitch.Where(x => !x.Gk).OrderBy(x => Eff(x, x.Comp[(int)Comp.Defend] + x.Comp[(int)Comp.Create])).First();
                string victimSlot = victim.Slot; Substitute(t, victim, sub, "GK"); AiHole(t, victimSlot); return;
            }
            var stand = t.Pitch.Where(x => !x.Gk).OrderByDescending(x => x.P.IsGoalkeeper ? 1 : 0).ThenByDescending(x => x.P.HeightCm + x.Comp[(int)Comp.Aerial]).FirstOrDefault();   // sahada oynayan kaleci önce
            if (stand != null)
            {
                string from = stand.Slot; if (gone != null && t.Gaps.Contains(gone)) t.Holes[gone.P.Id] = from;
                stand.Gk = true; stand.Slot = "GK"; stand.Row = 5; stand.HX = 5; stand.HY = 34; Emit(MatchEventType.Substitution, t.Index, player: stand.P.Id, text: $"{Surname(stand.P.Name)} goes in goal"); AiHole(t, from);
            }
        }

        // Koşu kaynaklı zorlanmada hazır oluş ve biriken yük, temasta rakiple mücadele belirleyici.
        private static double InjuryWeight(PS p)
        {
            double speed2 = p.VX * p.VX + p.VY * p.VY;
            double effort = speed2 > 30.25 ? 1.45 : speed2 > 9 ? 1.12 : 0.86;
            if (p.Pressing) effort *= 1.12;
            return (0.5 + p.P.Hidden.Fm(HiddenAttr.InjuryProneness) / 20.0)
                * (1.0 + (100 - p.Energy) / 100.0) * p.AgeRisk * p.BackRisk * p.Load.RiskFactor
                * effort * (p.Gk ? 0.5 : 1.0);
        }

        private double ContactWeight(PS p)
        {
            if (p.ContactAt != _tm || p.ContactOpponent < 0) return 0;
            return 0.8 + p.P.Hidden.Fm(HiddenAttr.InjuryProneness) / 50.0;
        }

        private void InjuryCheck()
        {
            if (_tm < _injuryFrom) return;   // ilk dakikalarda (maçın sakatlık eşiğinden önce) sakatlık kontrolü yok
            // TOP ÖLÜYKEN SAKATLIK OLMAZ (karar): gol sevinci, santraya dönüş, duran top bekleyişi ve penaltı kurulumunda ne yeni sakatlık ne ağırlaşma kurası çekilir — gol atan takımın forveti santra yapılmadan sakatlanıyordu.
            // Atlanan sürenin payı oyundaki adımlara dağıtılır (× geçen süre / topun oyunda olduğu süre ≈ 1,15): maç başına sakatlık sayısı değişmez.
            if (_b.State == BallState.Dead) return;
            double playK = _tm / Math.Max(1.0, InPlaySeconds);
            // Aynı temel sıklıktan iki ayrı olasılık. Süre payı 11 oyuncuya bölünür.
            // Temas payı zaman adımına değil, her gerçek mücadeleye bir kez uygulanır.
            double rate = _c.MatchInjuryPerMille / 1000.0 * _injuryBoost;
            // 2.400 maçlık referans fikstürde toplam sıklığı koruyan maruziyet
            // katsayıları. Mücadele sayısı arttığında temas payı doğal olarak büyür.
            double muscle = rate * Dt / 45.0 * playK * 0.50 / 11;
            double contact = rate * 0.27;
            foreach (var t in _t)
            {
                var pitch = t.Pitch;
                double total = 0;
                foreach (var q in pitch)
                    if (!q.Rec.Injury.HasValue) total += muscle * InjuryWeight(q) + contact * ContactWeight(q);
                if (Rnd() >= total) continue;
                double draw = Rnd() * total;
                PS hit = null;
                bool collision = false;
                foreach (var q in pitch)
                {
                    if (q.Rec.Injury.HasValue) continue; // aynı sakatlık için aşağıdaki ağırlaşma hesabı çalışır
                    draw -= muscle * InjuryWeight(q);
                    if (draw < 0) { hit = q; break; }
                    draw -= contact * ContactWeight(q);
                    if (draw < 0) { hit = q; collision = true; break; }
                }
                if (hit == null) continue;
                // Eski InjuryReturnSeverity alanı kayıt uyumu için kalır. Dönüş
                // yalnızca zorlanma olasılığını etkiler, şiddeti sabitlemez.
                double s = Rnd() * 100;
                var sev = s < _c.MatchInjuryMinorPct ? InjurySeverity.Minor
                    : s < _c.MatchInjuryMinorPct + _c.MatchInjuryLightPct ? InjurySeverity.Light
                    : s < _c.MatchInjuryMinorPct + _c.MatchInjuryLightPct + _c.MatchInjuryMediumPct ? InjurySeverity.Medium : InjurySeverity.Serious;
                hit.Rec.Injury = sev;
                string reason = collision ? "is injured after contact" : "suffers a muscle injury";
                Emit(MatchEventType.Injury, t.Index, player: hit.P.Id, other: collision ? hit.ContactOpponent : -1,
                    text: $"{Surname(hit.P.Name)} {reason} ({Injuries.SeverityLabel(sev).ToLowerInvariant()})" + (t.In.Human && sev > InjurySeverity.Light ? " — cannot continue" : ""));
                _r.Events[_r.Events.Count - 1].Severity = sev;   // afiş gerçek ağırlığı yazar (sahada kalan oyuncuda Minor da Moderate da olabilir)
                if (t.In.Human)
                {
                    // İnsan takımı: motor değişiklik yapmaz (canlı ekran durur, menajer karar verir). Çok hafif / hafif: oyuncu yorgun devam eder; orta / ağır: sahadan çıkar, yeri boş kalır (Gaps) — menajer yedek sokana kadar eksik oynanır.
                    if (sev <= InjurySeverity.Light) { hit.Energy = Math.Min(hit.Energy, 45); LogEnergy(hit); }
                    else { hit.OnPitch = false; hit.Rec.OffSecond = (int)_tm; t.Gaps.Add(hit); if (hit.Gk) ReplaceKeeper(t, hit); RefreshMenDials(); }
                    if (_b.Holder == hit && !hit.OnPitch) Loose(_b.X, _b.Y, 0, 0, _b.LastTeam);
                    continue;
                }
                var sub = BestSub(t, hit);
                if (sub != null && CanSub(t)) Substitute(t, hit, sub, hit.Slot);
                else if (hit.Gk) { hit.OnPitch = false; hit.Rec.OffSecond = (int)_tm; ReplaceKeeper(t); RefreshMenDials(); }
                else if (sev > InjurySeverity.Light || !CanSub(t) && Rnd() < 0.5) { hit.OnPitch = false; hit.Rec.OffSecond = (int)_tm; AiHole(t, hit.Slot); RefreshMenDials(); }
                else { hit.Energy = Math.Min(hit.Energy, 45); LogEnergy(hit); }
                if (_b.Holder == hit && !hit.OnPitch) Loose(_b.X, _b.Y, 0, 0, _b.LastTeam);
            }
            // TAŞINAN SAKATLIK AĞIRLAŞIR: çok hafif / hafif sakatlıkla oynamayı sürdüren oyuncu sahada kaldıkça risk alır (45 sn'de binde MatchInjuryWorsen*PerMille, adıma ölçekli) — ağırlaşınca orta
            // (%MatchInjuryWorsenSeriousPct ile ağır) olur ve oyundan çıkar: insan takımında yeri boş kalır (menajer yedek sokar), yapay zekâ yedeği varsa hemen değiştirir.
            foreach (var t in _t)
            {
                PS worse = null;
                foreach (var q in t.Pitch)
                {
                    if (q.Rec.Injury == null || q.Rec.Injury.Value > InjurySeverity.Light) continue;
                    double pm = q.Rec.Injury.Value == InjurySeverity.Minor ? _c.MatchInjuryWorsenMinorPerMille : _c.MatchInjuryWorsenLightPerMille;
                    if (pm > 0 && Rnd() < pm / 1000.0 * Dt / 45.0 * playK) { worse = q; break; }
                }
                if (worse == null) continue;
                var to = Rnd() * 100 < _c.MatchInjuryWorsenSeriousPct ? InjurySeverity.Serious : InjurySeverity.Medium;
                worse.Rec.Injury = to;
                Emit(MatchEventType.Injury, t.Index, player: worse.P.Id, text: $"{Surname(worse.P.Name)}'s injury has got worse ({Injuries.SeverityLabel(to).ToLowerInvariant()}) — cannot continue");
                _r.Events[_r.Events.Count - 1].Severity = to;
                var wsub = t.In.Human ? null : BestSub(t, worse);
                if (wsub != null && CanSub(t)) Substitute(t, worse, wsub, worse.Slot);
                else
                {
                    worse.OnPitch = false; worse.Rec.OffSecond = (int)_tm; if (t.In.Human) t.Gaps.Add(worse); else if (!worse.Gk) AiHole(t, worse.Slot);
                    if (worse.Gk) ReplaceKeeper(t, worse);
                    RefreshMenDials();
                }
                if (_b.Holder == worse && !worse.OnPitch) Loose(_b.X, _b.Y, 0, 0, _b.LastTeam);
            }
        }

        private PS BestSub(TS t, PS outP)
        {
            var slot = Lineup.Slot(outP.Slot);
            return t.Bench.Where(b => !b.OnPitch && b.Rec.OnSecond < 0 && b.P.IsGoalkeeper == outP.Gk)
                .OrderByDescending(b => (slot == null ? b.P.Ovr : PositionFit.BestAtSlot(b.P, slot.Code).ovr)
                    - Lineup.ConditionPenalty * Math.Max(0, Lineup.ConditionFull - b.Energy) - 4 * b.Load.Fatigue)
                .FirstOrDefault();
        }

        private void Substitute(TS t, PS outP, PS inP, string slotCode)
        {
            if (outP.OnPitch) { outP.OnPitch = false; outP.Rec.OffSecond = (int)_tm; }   // boş yere giriş: sakatın çıkış dakikası korunur
            var slot = Lineup.Slot(slotCode);
            inP.OnPitch = true; inP.Rec.OnSecond = (int)_tm; inP.Rec.Slot = inP.Slot = slotCode; inP.Row = slot?.Row ?? 5; inP.Col = slot?.Col ?? 2; inP.Gk = slot != null && slot.IsGk;
            inP.HX = outP.HX; inP.HY = outP.HY; inP.KX = outP.KX; inP.KY = outP.KY; inP.X = Gx(t.Index, 52); inP.Y = outP.HY < 34 ? -0.5 : W + 0.5; inP.TX = outP.X; inP.TY = outP.Y;   // orta çizgi hizasından, yerine yakın taçtan girer (karşı taçtan sahayı boydan boya koşmasın)
            inP.Fam = slot == null ? 1.0 : MatchRatings.FamiliarityFactor(PositionFit.FamiliarityAtSlot(inP.P, slot));
            var homes = Homes(t.Pitch.Select(q => q.Slot)); foreach (var q in t.Pitch) if (homes.TryGetValue(q.Slot, out var h)) { q.HX = h.x; q.HY = h.y; }   // şekil yeniden (boş yere giriş / kaleye geçenin dönüşü)
            if (!HalfBreak) { if (!InWindow(t)) t.WindowsLeft = Math.Max(0, t.WindowsLeft - 1); t.WindowAt = _tm; }   // oyun içi duraklama: aynı duraklamadaki değişiklikler (MatchSubWindowGap içinde) tek sayılır; devre arası sayılmaz
            t.SubsLeft--; RefreshWide(t); Bump(inP, 0.10); inP.LastTouch = _tm;   // oyuna giren taze ve hevesli (dalgınlık sayacı girişten başlar)
            if (_b.Holder == outP) Loose(_b.X, _b.Y, 0, 0, _b.LastTeam);
            // Ölü topta çıkan oyuncu vurucuysa vuruş topa en yakın saha oyuncusuna geçer (eskiden vurucu sahada olmayınca ExecuteRestart listenin ilkini — kaleciyi — topa ışınlıyordu)
            if (_taker == outP && _restart != Restart.None) _taker = ListedTaker(t, _restart, _restartX, _restartY) ?? NearestTaker(t);
            Emit(MatchEventType.Substitution, t.Index, player: inP.P.Id, other: outP.P.Id, text: $"Substitution ({t.In.Name}): {Surname(inP.P.Name)} for {Surname(outP.P.Name)}");
        }

        // Maç içi dakika eşikleri ilk yarının ek süresini ikinci yarıya taşımaz.
        // Soğuma ve iki değişiklik arası bekleme süreleri ise gerçek oyun saatiyle ölçülür.
        private double MatchMinute => _period == 0 ? Math.Min(45, _tm / 60)
            : _period == 1 ? 45 + (_tm - _r.FirstHalfSeconds) / 60
            : _period == 2 ? 90 + (_tm - _r.EtStartSeconds) / 60
            : 90 + Math.Max(1, _c.ExtraTimeHalfMinutes) + (_tm - _r.EtHalfSeconds) / 60;

        /// <summary>Yapay zekâ kulübünün yorgunluk değişiklikleri (58. dakikadan sonra, top ölüyken, 5 dakikada bir). İnsan takımına dokunulmaz: değişiklik yalnız menajerin komutuyla (sakatlık hariç, InjuryCheck).</summary>
        private static double RotationEnergy(PS p) => p.Energy - 6 * p.Load.Fatigue - 9 * p.ReturnLoad;

        private void AutoSubs()
        {
            if (_b.State != BallState.Dead || MatchMinute < 58) return;
            foreach (var t in _t)
            {
                if (t.In.Human) continue;
                if (!CanSub(t) || _tm - t.LastSubCheck < 300) continue;
                if (!InWindow(t) && t.WindowAt > -1e8 && _tm - t.WindowAt < _c.MatchSubAiGap) continue;   // yeni duraklama son duraklamadan en az MatchSubAiGap (10 dk) sonra: 3 duraklama 58'–85' arasına yayılır
                t.LastSubCheck = _tm;
                if (_tm > _r.TotalSeconds - 6 * 60) continue;
                double thr = 62 - 0.1 * (MatchMinute - 60);
                var tired = t.Pitch.Where(p => !p.Gk && RotationEnergy(p) < thr).OrderBy(RotationEnergy).FirstOrDefault();
                if (tired == null) continue;
                var sub = BestSub(t, tired); if (sub == null) continue;
                double outV = Eff(tired, tired.Comp[(int)Comp.BuildUp] + tired.Comp[(int)Comp.Defend]), inV = Eff(sub, sub.Comp[(int)Comp.BuildUp] + sub.Comp[(int)Comp.Defend]);
                if (inV < outV * 0.85 || RotationEnergy(sub) <= RotationEnergy(tired)) continue;
                bool lastWindow = !InWindow(t) && t.WindowsLeft <= 1;   // son duraklama açılıyor: yorulmaya yakın olanlar da (eşik + 10) aynı duraklamada çıkar — kalan değişiklik hakkı boşa gitmesin
                TacLog(t.Index, "SUB", $"fatigue — {Surname(sub.P.Name)} for {Surname(tired.P.Name)} ({tired.Slot}; energy {tired.Energy:0} → {sub.Energy:0}, threshold {62 - 0.1 * (_tm / 60 - 60):0}; quality {inV / Math.Max(1e-9, outV) * 100:0}% of the player leaving)");
                Substitute(t, tired, sub, tired.Slot);
                // aynı duraklamada ikinci / üçüncü değişiklik: eşiğin altındaki öbür yorgunlar (son duraklamada eşik + 10) — 5 değişiklik 3 duraklamaya sığar
                foreach (var more in t.Pitch.Where(p => !p.Gk && p != sub && RotationEnergy(p) < thr + (lastWindow ? 10 : 0)).OrderBy(RotationEnergy).ToList())
                {
                    int usedW = _c.MatchSubWindows - t.WindowsLeft, usedS = _c.MatchSubs - t.SubsLeft;
                    if (t.SubsLeft <= 0 || (!lastWindow && (t.SubsLeft <= t.WindowsLeft || usedS >= 2 * usedW - 1))) break;   // son duraklama değilse: sonraki duraklamalar için birer hak bırakılır; birinci duraklamada 1, ikincide toplam 3 değişikliğe kadar (gerçek dağılım: ilk değişiklik ~60', yoğunluk 65–80')
                    var s2 = BestSub(t, more); if (s2 == null) break;
                    double ov = Eff(more, more.Comp[(int)Comp.BuildUp] + more.Comp[(int)Comp.Defend]), iv = Eff(s2, s2.Comp[(int)Comp.BuildUp] + s2.Comp[(int)Comp.Defend]);
                    if (iv < ov * 0.85 || RotationEnergy(s2) <= RotationEnergy(more)) continue;
                    TacLog(t.Index, "SUB", $"fatigue (same stoppage) — {Surname(s2.P.Name)} for {Surname(more.P.Name)} ({more.Slot}; energy {more.Energy:0})");
                    Substitute(t, more, s2, more.Slot);
                }
            }
        }

        // =====================================================================
        // Yapay zekâ menajer — maç içi kararlar (seçenekli, ağırlıklı kura)
        // =====================================================================
        private int _matchSeed;   // maçın seed'i (Begin): oyuncu başına moral kuralarının tuzu (MoraleModel.Salt — oyunun zar sırasını kaydırmaz)
        private Random _aiRng;   // yapay zekâ menajerin kura zarı (Begin'de seed'den): ana zardan ayrı akış — kura çekmek oyunun zar sırasını kaydırmaz; aynı seed + aynı komutlar aynı kararları verir (canlı maç = gün sonu)

        /// <summary>SEÇENEKLİ KARAR: seçeneklerin ağırlığına göre kura (ağırlığı 0 olan çekilmez; hepsi 0 ise −1). Yapay zekâ menajer her durumda tek doğruyu oynamaz: seçenekleri tartar,
        /// çoğunlukla ağır basanı, bazen ötekini seçer — aynı durum iki maçta farklı hamleyle karşılanabilir. Ağırlıkların hepsi GameConfig.Ai*.</summary>
        private int AiPick(params double[] w)
        {
            double sum = 0; foreach (var x in w) sum += Math.Max(0, x);
            if (sum <= 0) return -1;
            double r = _aiRng.NextDouble() * sum;
            for (int i = 0; i < w.Length; i++) { r -= Math.Max(0, w[i]); if (r < 0) return i; }
            return w.Length - 1;
        }
        /// <summary>Karakterin "dokunma" seçeneğine çarpanı: hamle karakterine uyuyorsa (temkinli menajer için savunma önlemi, cesur menajer için hücum hamlesi) dokunmama seyrekleşir (AiProfileActK),
        /// tersiyse sıklaşır (AiProfileHoldK); dengeli menajerde 1.</summary>
        private double AiStayK(AiProfile prof, bool defensive)
            => prof == AiProfile.Balanced ? 1.0 : (prof == AiProfile.Cautious) == defensive ? _c.AiProfileActK : _c.AiProfileHoldK;
        private static double AiW(double[] w, int i) => w != null && i < w.Length ? Math.Max(0, w[i]) : 0;
        private static int AiFit(PS p, string slotCode) => PositionFit.BestAtSlot(p.P, slotCode).ovr;
        private static bool AiNatural(Player p, string slotCode) => (int)PositionFit.FamiliarityAtSlot(p, slotCode) <= (int)Familiarity.Accomplished;
        private static string AiFreeSlot(TS t, params string[] codes) { foreach (var code in codes) if (!t.Pitch.Any(p => p.Slot == code)) return code; return null; }
        /// <summary>Yedekten, verilen yere en iyi oturan saha oyuncusu (koşulu sağlayanlardan; oyuna girmiş / çıkmış olan sayılmaz).</summary>
        private static PS AiBench(TS t, string slotCode, Func<PS, bool> ok) => t.Bench.Where(b => !b.OnPitch && b.Rec.OnSecond < 0 && !b.P.IsGoalkeeper && ok(b)).OrderByDescending(b => AiFit(b, slotCode)).FirstOrDefault();

        /// <summary>Yapay zekâ takımında boş kalan yer (kırmızı kart, değişiksiz sakatlık, kaleye geçen ya da kaleci için çıkan oyuncunun yeri): menajer ilk ölü topta karar verir (AiCoverHole).</summary>
        private void AiHole(TS t, string slotCode)
        {
            if (t.In.Human || slotCode == null || slotCode == "GK" || Lineup.Slot(slotCode) == null) return;
            t.AiHoles.Add(slotCode); t.AiNext = Math.Min(t.AiNext, _tm);
        }
        /// <summary>Sahadaki oyuncuyu başka yere alır (olay yazmaz; yer aşinalığı yenilenir). Şekil AiReshaped ile kurulur.</summary>
        private static void AiPlace(PS p, string slotCode)
        {
            var slot = Lineup.Slot(slotCode); if (slot == null || slot.IsGk || p.Gk) return;
            p.Slot = slotCode; p.Row = slot.Row; p.Col = slot.Col; p.Fam = MatchRatings.FamiliarityFactor(PositionFit.FamiliarityAtSlot(p.P, slot));
        }
        private void AiReshaped(TS t)
        {
            var homes = Homes(t.Pitch.Select(q => q.Slot)); foreach (var q in t.Pitch) if (homes.TryGetValue(q.Slot, out var h)) { q.HX = h.x; q.HY = h.y; }
            RefreshWide(t); if (_halfKick) HalfKickReshape();
        }
        /// <summary>Sahadaki diziliş "4-4-1" biçiminde (defans-DM-orta-hücum ortası-forvet; boş hat atlanır).</summary>
        private static string ShapeName(TS t)
        {
            var byRow = new int[6]; foreach (var p in t.Pitch) if (!p.Gk && p.Row >= 0 && p.Row <= 4) byRow[p.Row]++;
            var parts = new List<string>(); for (int r = 4; r >= 0; r--) if (byRow[r] > 0) parts.Add(byRow[r].ToString());
            return parts.Count == 0 ? "—" : string.Join("-", parts);
        }
        /// <summary>Ölçüm (konsol): takımın o anki dizilişi ve sahadaki yer kodları.</summary>
        public string ShapeOf(int team) => ShapeName(_t[team]);
        public List<string> SlotsOf(int team) => _t[team].Pitch.Where(p => !p.Gk).Select(p => p.Slot).ToList();
        /// <summary>Ölçüm (konsol): belirli bir yerdeki oyuncuyu hemen oyundan atar (kırmızı kart) — yapay zekâ menajerin eksik kalınca verdiği kararların ölçümü. false: o yerde oyuncu yok.</summary>
        public bool DebugSendOffSlot(int team, string slotCode)
        {
            var t = _t[team]; var p = t.Pitch.FirstOrDefault(x => x.Slot == slotCode); if (p == null) return false;
            SendOff(t, p, "Red card (debug)", true); return true;
        }

        /// <summary>EKSİK KALINCA (kırmızı kart; değişiksiz sakatlık; kaleci için çıkan ya da kaleye geçen oyuncunun yeri) — karar, kaybedilen hatta göre üç seçenekten kurayla:
        /// (1) DEĞİŞİKLİK: bir hücumcu çıkar, boşalan yere o yeri iyi oynayan (Natural / Accomplished) yedek girer; (2) KAYDIRMA: değişiklik yok, sahadakilerle hat yeniden kurulur — vazgeçilen hücumcu
        /// boşluğa geçer ya da (yerdeki OVR toplamı daha yüksekse) başka bir oyuncu boşluğa, vazgeçilen onun yerine; (3) DOKUNMA: diziliş eksik haliyle kalır.
        /// Ağırlıklar: savunma oyuncusu (kanat bek dâhil) kaybında AiRedDefender, orta saha (ön libero dâhil) kaybında AiRedMidfield [değişiklik, kaydırma, dokunma]; uygun yedek ya da değişiklik hakkı yoksa
        /// değişikliğin payının %60'ı kaydırmaya geçer. "Dokunma" karaktere göre (temkinli × AiProfileActK, cesur × AiProfileHoldK) ve geride AiRedChaseMinute'tan sonra × AiRedChaseKeep (hücumcu feda edilmez).
        /// Vazgeçilecek yer hücumdan seçilir, sırayla: iki forvetten biri · hücum ortası · kanat · (savunma kaybında) üç ve daha çok orta sahadan biri — her grupta en düşük puanlısı; aralarında
        /// AiSacrificePick ağırlığıyla kura. Hücumcu kaybında diziliş kalır; yalnız forvetsiz kalındıysa %AiRedPushUpPct ile hücum hattından biri (hücum hattı yoksa orta sahadan forvete en yatkını) forvete çıkar.</summary>
        private void AiCoverHole(int ti, string holeCode)
        {
            var t = _t[ti]; var hole = Lineup.Slot(holeCode);
            if (hole == null || hole.IsGk || t.Pitch.Any(p => p.Slot == holeCode)) return;
            var outf = t.Pitch.Where(p => !p.Gk).ToList(); if (outf.Count == 0) return;
            var prof = t.In.AiProfile; double min = MatchMinute, prog = _tm / Math.Max(1.0, _r.TotalSeconds);
            int diff = ti == 0 ? _r.HomeGoals - _r.AwayGoals : _r.AwayGoals - _r.HomeGoals;
            bool wide = hole.Col == 0 || hole.Col == 4;
            int line = hole.Row >= 4 || hole.Row == 3 && wide ? 0 : hole.Row >= 2 ? 1 : 2;   // kaybedilen hat: 0 savunma (kanat bek dâhil) · 1 orta saha (ön libero dâhil) · 2 hücum
            string was = ShapeName(t);
            double Rate(PS p) => p.Rec.RatingAt(prog);
            if (line == 2)
            {
                var up = outf.Any(p => p.Row == 0) ? null : outf.Where(p => p.Row == 1).OrderByDescending(p => AiFit(p, "STC")).FirstOrDefault() ?? outf.Where(p => p.Row == 2).OrderByDescending(p => AiFit(p, "STC")).FirstOrDefault();   // hücum hattı yoksa (4-1-4-1) orta sahadan forvete en yatkını
                if (up == null || AiPick(_c.AiRedPushUpPct, 100 - _c.AiRedPushUpPct) != 0) { TacLog(ti, "MAN DOWN", $"{holeCode} lost — shape left as it is ({was})"); return; }
                string from = up.Slot; AiPlace(up, "STC"); AiReshaped(t);
                Emit(MatchEventType.Substitution, ti, player: up.P.Id, text: $"{t.In.Name} reshuffle ({ShapeName(t)}): {Surname(up.P.Name)} moves up front");
                TacLog(ti, "MAN DOWN", $"{holeCode} lost, no striker left — {Surname(up.P.Name)} {from} → STC ({was} → {ShapeName(t)})");
                return;
            }
            var cand = new List<PS>();
            if (outf.Count(p => p.Row == 0) >= 2) cand.Add(outf.Where(p => p.Row == 0).OrderBy(Rate).ThenBy(p => p.Energy).First());
            var am = outf.Where(p => p.Row == 1 && p.Col >= 1 && p.Col <= 3).OrderBy(Rate).ThenBy(p => p.Energy).FirstOrDefault(); if (am != null) cand.Add(am);
            var wg = outf.Where(p => p.Row == 1 && (p.Col == 0 || p.Col == 4)).OrderBy(Rate).ThenBy(p => p.Energy).FirstOrDefault(); if (wg != null) cand.Add(wg);
            if (line == 0) { var mids = outf.Where(p => p.Row == 2 || p.Row == 3 && p.Col >= 1 && p.Col <= 3).OrderBy(Rate).ThenBy(p => p.Energy).ToList(); if (mids.Count >= 3) cand.Add(mids[0]); }
            int si = cand.Count == 0 ? -1 : AiPick(AiW(_c.AiSacrificePick, 0), cand.Count > 1 ? AiW(_c.AiSacrificePick, 1) : 0, cand.Count > 2 ? AiW(_c.AiSacrificePick, 2) : 0);
            var sac = si < 0 ? null : cand[Math.Min(si, cand.Count - 1)];
            var wts = line == 0 ? _c.AiRedDefender : _c.AiRedMidfield;
            var inP = sac != null && CanSub(t) ? AiBench(t, holeCode, b => AiNatural(b.P, holeCode)) : null;
            bool chasing = diff < 0 && min >= _c.AiRedChaseMinute;
            double wSub = inP != null ? AiW(wts, 0) : 0, wMove = sac != null ? AiW(wts, 1) + (inP == null ? 0.6 * AiW(wts, 0) : 0) : 0, wStay = AiW(wts, 2) * AiStayK(prof, true) * (chasing ? _c.AiRedChaseKeep : 1);
            int pick = AiPick(wSub, wMove, wStay);
            if (pick == 0)
            {
                TacLog(ti, "MAN DOWN", $"{holeCode} lost — substitution to restore the line: {Surname(inP.P.Name)} on at {holeCode} for {Surname(sac.P.Name)} ({sac.Slot}); {was} → {ShapeAfter(t, sac.Slot, holeCode)}");
                Substitute(t, sac, inP, holeCode);
            }
            else if (pick == 1)
            {
                // Kaydırma: vazgeçilen oyuncu doğrudan boşluğa, ya da iki adımlı — başka biri boşluğa, vazgeçilen onun yerine (yerdeki OVR toplamı doğrudan geçişten en az 1 puan iyiyse)
                PS mover = null; double best = 0.5;
                foreach (var m in outf) { if (m == sac) continue; double v = AiFit(m, holeCode) + AiFit(sac, m.Slot) - AiFit(m, m.Slot) - AiFit(sac, holeCode); if (v > best) { best = v; mover = m; } }
                string text;
                if (mover != null) { string ms = mover.Slot; AiPlace(mover, holeCode); AiPlace(sac, ms); text = $"{Surname(mover.P.Name)} to {holeCode}, {Surname(sac.P.Name)} to {ms}"; }
                else { AiPlace(sac, holeCode); text = $"{Surname(sac.P.Name)} to {holeCode}"; }
                AiReshaped(t);
                Emit(MatchEventType.Substitution, ti, text: $"{t.In.Name} reshuffle ({ShapeName(t)}): {text}");
                TacLog(ti, "MAN DOWN", $"{holeCode} lost — reshuffle without a substitution: {text}; {was} → {ShapeName(t)}");
            }
            else TacLog(ti, "MAN DOWN", $"{holeCode} lost — shape left as it is ({was})" + (chasing ? "; behind late, no attacker sacrificed" : ""));
        }
        /// <summary>Bir yer boşalıp bir yer dolunca dizilişin adı (kayıt satırı için; değişiklikten önce yazılır).</summary>
        private static string ShapeAfter(TS t, string leave, string fill)
        {
            var byRow = new int[6]; foreach (var p in t.Pitch) if (!p.Gk && p.Slot != leave && p.Row >= 0 && p.Row <= 4) byRow[p.Row]++;
            var f = Lineup.Slot(fill); if (f != null && !f.IsGk) byRow[f.Row]++;
            var parts = new List<string>(); for (int r = 4; r >= 0; r--) if (byRow[r] > 0) parts.Add(byRow[r].ToString());
            return parts.Count == 0 ? "—" : string.Join("-", parts);
        }

        /// <summary>GERİDEYKEN DİZİLİŞ HAMLESİ (maçta bir kez, AiChaseShapeMinute'tan sonra; karakter ve maçın sapmasıyla) — AiChaseShape ağırlıklarıyla kura:
        /// [0] FORVET GİRER: en düşük puanlı merkez orta saha çıkar, yedekteki en iyi hücumcu boş forvet yerine girer (tek forvetli diziliş çift forvete döner);
        /// [1] ÖNE ÇIKAR: değişiklik yok, hücum ortası forvet hattına geçer — hücum ortası yoksa üç ve daha çok merkez orta sahadan hücuma en yatkını hücum ortasına çıkar; [2] ÜÇLÜ SAVUNMA: en düşük puanlı savunmacı çıkar, hücumcu girer (yalnız 2+ farkla geride ya da 82'den sonra; eksik oynarken yok;
        /// temkinli ×0,3, cesur ×2); [3] DOKUNMA (cesur × AiProfileActK, temkinli × AiProfileHoldK). İki forvet zaten varsa ilk iki seçenek ×0,4.</summary>
        private void AiChaseShape(int ti, int diff, double min)
        {
            var t = _t[ti]; var prof = t.In.AiProfile; double prog = _tm / Math.Max(1.0, _r.TotalSeconds);
            var outf = t.Pitch.Where(p => !p.Gk).ToList(); double Rate(PS p) => p.Rec.RatingAt(prog);
            string was = ShapeName(t), fs = AiFreeSlot(t, "STL", "STR", "STC");
            bool Attacker(PS b) => b.P.Position.Group() == PositionGroup.Forward || b.P.Position == Position.CAM || b.P.Position == Position.LW || b.P.Position == Position.RW;
            var fwdIn = fs != null && CanSub(t) ? AiBench(t, fs, Attacker) : null;
            var cms = outf.Where(p => (p.Row == 2 || p.Row == 3) && p.Col >= 1 && p.Col <= 3).OrderBy(Rate).ThenBy(p => p.Energy).ToList();
            var defs = outf.Where(p => p.Row == 4 || p.Row == 3 && (p.Col == 0 || p.Col == 4)).OrderBy(Rate).ThenBy(p => p.Energy).ToList();
            var amc = fs == null ? null : outf.Where(p => p.Row == 1 && p.Col >= 1 && p.Col <= 3).OrderByDescending(p => AiFit(p, fs)).FirstOrDefault(); string upTo = fs;
            if (amc == null && cms.Count >= 3) { string ams = AiFreeSlot(t, "AMC", "AMCL", "AMCR"); if (ams != null) { amc = cms.Where(p => p.Row == 2).OrderByDescending(p => AiFit(p, ams)).FirstOrDefault(); upTo = ams; } }
            var ws = _c.AiChaseShape; double many = outf.Count(p => p.Row == 0) >= 2 ? 0.4 : 1.0;
            double w0 = fwdIn != null && cms.Count >= 2 ? AiW(ws, 0) * many : 0;
            double w1 = amc != null ? AiW(ws, 1) * many : 0;
            double w2 = fwdIn != null && defs.Count >= 4 && t.Men >= 11 && (diff <= -2 || min >= 82) ? AiW(ws, 2) * (prof == AiProfile.Cautious ? 0.3 : prof == AiProfile.Bold ? 2.0 : 1.0) : 0;
            double w3 = AiW(ws, 3) * AiStayK(prof, false);
            switch (AiPick(w0, w1, w2, w3))
            {
                case 0:
                    TacLog(ti, "SHAPE", $"behind — extra forward: {Surname(fwdIn.P.Name)} on at {fs} for {Surname(cms[0].P.Name)} ({cms[0].Slot}); {was} → {ShapeAfter(t, cms[0].Slot, fs)}");
                    Substitute(t, cms[0], fwdIn, fs); t.AiAttSubs = Math.Max(t.AiAttSubs, 2); break;
                case 1:
                    { string from = amc.Slot; AiPlace(amc, upTo); AiReshaped(t);
                      Emit(MatchEventType.Substitution, ti, player: amc.P.Id, text: $"{t.In.Name} reshuffle ({ShapeName(t)}): {Surname(amc.P.Name)} pushed {(Lineup.Slot(upTo).Row == 0 ? "up front" : "forward")}");
                      TacLog(ti, "SHAPE", $"behind — pushed up: {Surname(amc.P.Name)} {from} → {upTo}, no substitution; {was} → {ShapeName(t)}"); }
                    break;
                case 2:
                    TacLog(ti, "SHAPE", $"behind — defender off for a forward: {Surname(fwdIn.P.Name)} on at {fs} for {Surname(defs[0].P.Name)} ({defs[0].Slot}); {was} → {ShapeAfter(t, defs[0].Slot, fs)}");
                    Substitute(t, defs[0], fwdIn, fs); t.AiAttSubs = Math.Max(t.AiAttSubs, 2); break;
                default: TacLog(ti, "SHAPE", $"behind — shape kept ({was})"); break;
            }
        }

        /// <summary>ÖNDEYKEN DİZİLİŞ HAMLESİ (maçta bir kez, AiProtectShapeMinute'tan sonra) — AiProtectShape ağırlıklarıyla kura: [0] STOPER GİRER: bir hücumcu (iki forvetten biri → hücum ortası → kanat;
        /// en düşük puanlı) çıkar, o yeri iyi oynayan yedek boş stoper yerine girer (dörtlü savunma beşliye döner; zaten üç stoper varsa yok); [1] ÖN LİBERO GİRER: aynı hücumcu çıkar, yedek boş ön libero
        /// yerine girer (ön liberosu olan takımda yok); [2] GERİ ÇEKER: değişiklik yok, hücum ortası ön liberoya iner — hücum ortası yoksa kanatlar orta saha hattına çekilir (WL → ML, WR → MR); [3] DOKUNMA (temkinli × AiProfileActK, cesur × AiProfileHoldK; fark 2+ ise ×2).</summary>
        private void AiProtectShape(int ti, int diff, double min)
        {
            var t = _t[ti]; var prof = t.In.AiProfile; double prog = _tm / Math.Max(1.0, _r.TotalSeconds);
            var outf = t.Pitch.Where(p => !p.Gk).ToList(); double Rate(PS p) => p.Rec.RatingAt(prog);
            string was = ShapeName(t);
            PS atk = outf.Count(p => p.Row == 0) >= 2 ? outf.Where(p => p.Row == 0).OrderBy(Rate).ThenBy(p => p.Energy).First() : null;
            atk ??= outf.Where(p => p.Row == 1 && p.Col >= 1 && p.Col <= 3).OrderBy(Rate).ThenBy(p => p.Energy).FirstOrDefault();
            atk ??= outf.Where(p => p.Row == 1).OrderBy(Rate).ThenBy(p => p.Energy).FirstOrDefault();
            int cbs = outf.Count(p => p.Row == 4 && p.Col >= 1 && p.Col <= 3), dms = outf.Count(p => p.Row == 3 && p.Col >= 1 && p.Col <= 3);
            string cs = cbs <= 2 ? AiFreeSlot(t, "DC", "DCL", "DCR") : null, ds = dms == 0 ? AiFreeSlot(t, "DMC", "DML", "DMR") : null;
            bool can = atk != null && CanSub(t);
            var cbIn = can && cs != null ? AiBench(t, cs, b => AiNatural(b.P, cs)) : null;
            var dmIn = can && ds != null ? AiBench(t, ds, b => AiNatural(b.P, ds)) : null;
            var amc = ds == null ? null : outf.Where(p => p.Row == 1 && p.Col >= 1 && p.Col <= 3).OrderByDescending(p => AiFit(p, ds)).FirstOrDefault();
            var wings = amc != null ? new List<PS>() : outf.Where(p => p.Row == 1 && (p.Col == 0 || p.Col == 4) && AiFreeSlot(t, p.Col == 0 ? "ML" : "MR") != null).ToList();
            var ws = _c.AiProtectShape;
            double w0 = cbIn != null ? AiW(ws, 0) : 0, w1 = dmIn != null ? AiW(ws, 1) : 0, w2 = amc != null || wings.Count > 0 ? AiW(ws, 2) : 0, w3 = AiW(ws, 3) * AiStayK(prof, true) * (diff >= 2 ? 2 : 1);
            switch (AiPick(w0, w1, w2, w3))
            {
                case 0:
                    TacLog(ti, "SHAPE", $"ahead — extra centre-back: {Surname(cbIn.P.Name)} on at {cs} for {Surname(atk.P.Name)} ({atk.Slot}); {was} → {ShapeAfter(t, atk.Slot, cs)}");
                    Substitute(t, atk, cbIn, cs); t.AiAttSubs = Math.Max(t.AiAttSubs, 3); break;
                case 1:
                    TacLog(ti, "SHAPE", $"ahead — holding midfielder: {Surname(dmIn.P.Name)} on at {ds} for {Surname(atk.P.Name)} ({atk.Slot}); {was} → {ShapeAfter(t, atk.Slot, ds)}");
                    Substitute(t, atk, dmIn, ds); t.AiAttSubs = Math.Max(t.AiAttSubs, 3); break;
                case 2:
                    if (amc != null)
                    { string from = amc.Slot; AiPlace(amc, ds); AiReshaped(t);
                      Emit(MatchEventType.Substitution, ti, player: amc.P.Id, text: $"{t.In.Name} reshuffle ({ShapeName(t)}): {Surname(amc.P.Name)} drops back");
                      TacLog(ti, "SHAPE", $"ahead — dropped back: {Surname(amc.P.Name)} {from} → {ds}, no substitution; {was} → {ShapeName(t)}"); }
                    else
                    { foreach (var wgp in wings) AiPlace(wgp, wgp.Col == 0 ? "ML" : "MR"); AiReshaped(t);
                      Emit(MatchEventType.Substitution, ti, text: $"{t.In.Name} reshuffle ({ShapeName(t)}): the wingers drop back");
                      TacLog(ti, "SHAPE", $"ahead — dropped back: wingers into the midfield line ({string.Join(", ", wings.Select(x => Surname(x.P.Name)))}), no substitution; {was} → {ShapeName(t)}"); }
                    break;
                default: TacLog(ti, "SHAPE", $"ahead — shape kept ({was})"); break;
            }
        }

        private enum LeadPlan { Continue, Control, Protect }

        private int ScoreMargin(int side) => side == 0 ? _r.HomeGoals - _r.AwayGoals : _r.AwayGoals - _r.HomeGoals;

        // Önde olmak tek başına geri çekilme emri değildir. Maçın kendi AI zaman
        // sapmasını kullan. Her duraklamada yeni kura çekip fikrini değiştirme.
        private LeadPlan AiLeadPlan(TS t, int margin, double minute, int early)
        {
            var rival = _t[1 - t.Index];
            bool threatened = t.Men < rival.Men || rival.Stats.BigChances >= t.Stats.BigChances + 2;
            bool tired = t.Pitch.Count(p => !p.Gk && p.Energy < 60) >= 3;
            double clock = minute + early - t.AiJit; // Temkinli daha erken, cesur daha geç önlem alır.

            if (margin == 1 || threatened)
            {
                if (clock >= (threatened ? 70 : 75)) return LeadPlan.Protect;
                return tired && clock >= 60 ? LeadPlan.Control : LeadPlan.Continue;
            }

            // Rahat üstünlükte topu tutmak için savunmayı gereksiz yere geriye çekme.
            if (tired && clock >= 60) return LeadPlan.Control;
            if (t.In.AiProfile == AiProfile.Bold || clock < 70) return LeadPlan.Continue;
            return LeadPlan.Control;
        }

        /// <summary>Yapay zekâ menajerin maç içi yönetimi (tasarım §9.3; yalnız insan olmayan takımlar — otomatik oynatmada insan kulübü de): top ölüyken, 45 saniyede bir veya skor değişince. Eşikler karaktere göre
        /// (cesur 5 dk erken, temkinli 5 dk geç) ve maçtan maça ± AiJitterMinutes oynar (maçın yapay zekâ zarından; her maçta aynı dakikada aynı hamle olmaz).
        /// EKSİK KALINCA (kırmızı kart, değişiksiz sakatlık): ilk ölü topta karar — değişiklik / kaydırma / dokunmama (AiCoverHole). RAKİP EKSİK KALINCA: %AiManUpPushPct (cesur +20, temkinli −20) ile
        /// berabere ya da gerideyken mentalite +1 (maç boyu geçerli tek kura).
        /// Mentalite: geride 60'tan sonra +1, 78'den sonra +2, 85'ten sonra (ya da 2+ geride 80'den sonra) Very Attacking + "her şey ileri" paketi (pres +1, hat +1, sabır −1, tempo +1, zaman geçirme kapalı);
        /// öndeyken AiLeadPlan ile devam, tempo kontrolü veya skor koruma. Berabere cesur 80'den sonra +1;
        /// on kişi kalınca −1 ve "eksik adam" paketi (hat −1, pres −1, genişlik −1) — son 15 dakikada geride değilse. Paketler ApplyInstructions ile 3–5 dakikada yerleşir; skor dönünce zaman geçirme paketi geri alınır.
        /// Stil (maçta bir kura): geride AiChaseShapeMinute'tan sonra Park the Bus → Counter Attack, Counter Attack → Wing Play (%AiStyleChasePct); bir farkla önde AiProtectShapeMinute'tan sonra
        /// Gegenpress → Counter Attack (%AiStyleProtectPct; temkinli ×1,6, cesur ×0,4). "Her şey ileri"de otobüs her zaman çekilir. Stil değişince takım geçtiği stilin kendi aşinalığıyla oynar
        /// (Club.AiStyleFam; az çalışılmış stil = düşük aşinalık — yarılanma yok).
        /// EKSİK KALINCA STİL (maçta bir kura, on kişi kalındığı ilk kararda; geride 75'ten sonra değil): takım geriye yaslanır — AiManDownStyle ağırlıklarıyla [Gegenpress, Control Possession, Wing Play,
        /// Counter Attack, Park the Bus] kura: büyük olasılıkla Counter Attack ya da Park the Bus, az olasılıkla Control Possession, çok az Gegenpress / Wing Play; gerideyken otobüsün ağırlığı
        /// × AiManDownBehindPtbK, öndeyken × AiManDownAheadPtbK. Kura oynanan stili çekerse stil kalır. Eksikken geride stil açma kurası (yukarıdaki) çekilmez.
        /// Diziliş: geride AiChaseShape, önde AiProtectShape (birer kez; yukarıda).
        /// Değişiklik: geride 65'ten sonra en düşük puanlı hücumcunun (satır 0–1) yerine o yerin en iyi yedeği, 80'den sonra en düşük puanlı orta sahanın yerine yedekteki en iyi forvet / hücum ortası (yerinde oynar —
        /// diziliş hamlesiyle forvet girmediyse); önde 80'den sonra en yorgun hücumcunun yerine taze yedek. Bağırış (AiShout): insanla aynı hak —
        /// sayı sınırı yok, bekleme süresi bitince skora göre kendi listesinden kurayla seçtiği bağırış (nasıl karşılanacağını bilmez); devre arasında (sayaç sıfırlanmışken, ikinci yarı başlamadan) bir kez
        /// soyunma odası konuşması; maç içinde ilk bağırış 25. dakikadan önce yapılmaz.</summary>
        private void AiManage()
        {
            if (_b.State != BallState.Dead) return;
            for (int ti = 0; ti < 2; ti++)
            {
                var t = _t[ti]; if (t.In.Human) continue;
                if (_halfKick && !t.AiHalfTalk) { t.AiHalfTalk = true; AiShout(ti, true); }   // devre arası: ikinci yarı başlamadan (karar aralığını beklemez)
                int diff = ScoreMargin(ti);
                if (_tm < t.AiNext && t.AiLastMargin == diff) continue;
                t.AiLastMargin = diff;
                t.AiNext = _tm + 45;
                ReviewConnections(t, diff);
                if (t.AiHoles.Count > 0) { var holes = t.AiHoles.ToList(); t.AiHoles.Clear(); foreach (var holeCode in holes) AiCoverHole(ti, holeCode); }   // eksik kalındı: ilk ölü topta karar
                var tac = t.In.Tactic; if (tac == null) continue;
                double min = MatchMinute; var prof = t.In.AiProfile;
                int early = prof == AiProfile.Bold ? -5 : prof == AiProfile.Cautious ? 5 : 0; double jit = t.AiJit;
                int baseM = (int)t.AiBaseMent, want = baseM; bool allOut = false;
                var lead = diff > 0 ? AiLeadPlan(t, diff, min, early) : LeadPlan.Continue;
                if (diff < 0)
                {
                    if (min >= 60 + early + jit) want = baseM + 1;
                    if (min >= 78 + early + jit) want = baseM + 2;
                    if (min >= 85 + early + jit || diff <= -2 && min >= 80 + early + jit) { want = (int)Mentality.VeryAttacking; allOut = true; }
                }
                else if (diff > 0)
                {
                    if (lead == LeadPlan.Protect)
                        want = baseM - (prof == AiProfile.Cautious && min >= 85 - early + jit ? 2 : 1);
                }
                else if (prof == AiProfile.Bold && min >= 80 + jit && tac.Style != TacticStyle.ParkTheBus) want = baseM + 1;
                // rakip eksik: baskı kararı (maçta bir kura) — berabere ya da gerideyken bir kademe hücum
                bool manUp = _t[1 - ti].Men < t.Men;
                if (manUp && !t.AiManUpAsked)
                {
                    t.AiManUpAsked = true; double pushPct = Clamp(_c.AiManUpPushPct + (prof == AiProfile.Bold ? 20 : prof == AiProfile.Cautious ? -20 : 0), 0, 100);
                    t.AiManUp = AiPick(pushPct, 100 - pushPct) == 0;
                    TacLog(ti, "MAN UP", t.AiManUp ? "opponent a man down — pushes on while level or behind (mentality +1)" : "opponent a man down — no change of approach");
                }
                if (manUp && t.AiManUp && diff <= 0) want = Math.Max(want, baseM + 1);
                bool menDown = t.Men <= 10 && !(diff < 0 && min >= 75);
                if (menDown) want = Math.Min(want, baseM - 1);
                want = Math.Max(0, Math.Min(4, want));
                var wantStyle = allOut && tac.Style == TacticStyle.ParkTheBus ? TacticStyle.CounterAttack : tac.Style;   // her şey ileri: otobüs çekilir (kontra — kulübün o stildeki aşinalığıyla)
                if (t.Men <= 10 && !t.AiDownStyleAsked && wantStyle == tac.Style && !(diff < 0 && min >= 75))
                {   // eksik kalındı: geriye yaslanan stil kurası (maçta bir kez) — çoğunlukla Counter Attack / Park the Bus
                    t.AiDownStyleAsked = true; var ws = _c.AiManDownStyle; var w5 = new double[5];
                    for (int i = 0; i < 5; i++) w5[i] = AiW(ws, i);
                    w5[(int)TacticStyle.ParkTheBus] *= diff < 0 ? _c.AiManDownBehindPtbK : diff > 0 ? _c.AiManDownAheadPtbK : 1.0;
                    int ps = AiPick(w5);
                    if (ps >= 0 && (TacticStyle)ps != tac.Style) { wantStyle = (TacticStyle)ps; TacLog(ti, "MAN DOWN", $"style for ten men: {Tactic.StyleLabel(tac.Style)} → {Tactic.StyleLabel(wantStyle)}"); }
                    else TacLog(ti, "MAN DOWN", $"style for ten men: stays {Tactic.StyleLabel(tac.Style)}");
                }
                if (!t.AiStyleTried && wantStyle == tac.Style && t.Men >= 11)
                {   // stil seçeneği (maçta bir kura): geride kapalı stil açılır, bir farkla önde yüksek pres kontraya çekilir
                    if (diff < 0 && min >= _c.AiChaseShapeMinute + early + jit && (tac.Style == TacticStyle.ParkTheBus || tac.Style == TacticStyle.CounterAttack))
                    {
                        t.AiStyleTried = true;
                        if (AiPick(_c.AiStyleChasePct, 100 - _c.AiStyleChasePct) == 0) wantStyle = tac.Style == TacticStyle.ParkTheBus ? TacticStyle.CounterAttack : TacticStyle.WingPlay;
                    }
                    else if (diff == 1 && min >= _c.AiProtectShapeMinute - early + jit && tac.Style == TacticStyle.Gegenpress)
                    {
                        t.AiStyleTried = true; double stylePct = Clamp(_c.AiStyleProtectPct * (prof == AiProfile.Cautious ? 1.6 : prof == AiProfile.Bold ? 0.4 : 1.0), 0, 100);
                        if (AiPick(stylePct, 100 - stylePct) == 0) wantStyle = TacticStyle.CounterAttack;
                    }
                }
                bool restyled = false;
                if ((Mentality)want != tac.Mentality || wantStyle != tac.Style)
                {
                    restyled = wantStyle != tac.Style;
                    ApplyTactic(ti, wantStyle, (Mentality)want);
                    // stil değişti: talimat tabanı kulübün yeni stildeki talimatları olur (MatchTeamInput.StyleInstr: stilin çekirdeği + kulübün serbest talimatları; eski stilin talimatları — Gegenpress'in presi — yeni stilin üstünde kalmaz); skor / eksik adam paketleri yeniden kurulur
                    if (restyled) { var all = t.In.StyleInstr; int si = (int)wantStyle; t.AiBaseInstr = all != null && si < all.Length && all[si] != null ? (int[])all[si].Clone() : AiTactics.SeasonInstructions(null, null, wantStyle); t.AiAllOut = t.AiMenDown = false; }
                }
                // talimat paketleri (stilin talimatlarının üstüne)
                int[] Pack() => (int[])t.AiBaseInstr.Clone();
                void Set(int[] a, Instruction i, int d) { int r = Tactic.Range(i); a[(int)i] = Math.Max(-r, Math.Min(r, a[(int)i] + d)); }
                long Packed(int[] a) { long v = 0; for (int i = Tactic.InstructionCount - 1; i >= 0; i--) v = v * 5 + (a[i] + 2); return v; }
                // eksik adam paketi: hat, pres ve genişlik EN ÇOK −1 (kısık değilse bir kademe kısılır; stilin paketi zaten kısıksa — Counter Attack, Park the Bus — üstüne binmez: aşırı edilgen blok daha çok gol yer)
                void Down(int[] a) { foreach (var ins in new[] { Instruction.DefensiveLine, Instruction.Pressing, Instruction.Width }) a[(int)ins] = Math.Min(a[(int)ins], -1); }
                // Kararı son skordan kur. Bekleyen eski emir eşitlikte yürürlüğe girmesin.
                if (restyled || allOut != t.AiAllOut || lead != t.AiLead || menDown != t.AiMenDown)
                {
                    t.AiAllOut = allOut;
                    if (lead != t.AiLead)
                        TacLog(ti, "GAME PLAN", $"{prof}, margin {diff:+0;-0;0} — " +
                            (lead == LeadPlan.Protect ? "protect the lead" :
                             lead == LeadPlan.Control ? "control the tempo, keep the line" : "release the lead instructions"));
                    t.AiLead = lead;
                    t.AiMenDown = menDown;
                    var a = Pack();
                    if (allOut)
                    {
                        Set(a, Instruction.Pressing, 1);
                        Set(a, Instruction.DefensiveLine, 1);
                        Set(a, Instruction.Patience, -1);
                        Set(a, Instruction.Tempo, 1);
                        a[(int)Instruction.TimeWasting] = -1;
                        if (t.Men <= 10) Set(a, Instruction.DefensiveLine, -1);
                    }
                    else if (lead == LeadPlan.Control)
                    {
                        // Zaten düşük tempolu bir takıma ikinci kez yavaşlama yükleme.
                        if (a[(int)Instruction.Tempo] >= 0) Set(a, Instruction.Tempo, -1);
                    }
                    else if (lead == LeadPlan.Protect)
                    {
                        Set(a, Instruction.TimeWasting, 1);
                        Set(a, Instruction.DefensiveLine, -1);
                        Set(a, Instruction.Tempo, -1);
                    }
                    if (menDown) Down(a);
                    long next = Packed(a);
                    if (next != t.In.Tactic.PackInstructions()) ApplyInstructions(ti, next);
                    else if (t.PendingInstr >= 0)
                    {
                        t.PendingInstr = -1;
                        TacLog(ti, "INSTRUCTIONS", "pending change cancelled, current instructions retained");
                    }
                }
                // diziliş hamlesi (maçta birer kura; son 5 dakikada yok): geride forvet / öne çıkarma / üçlü savunma, önde stoper / ön libero / geri çekme — ya da dokunmama
                if (_tm < _r.TotalSeconds - 5 * 60)
                {
                    if (diff < 0 && (t.AiShape & 1) == 0 && min >= _c.AiChaseShapeMinute + early + jit) { t.AiShape |= 1; AiChaseShape(ti, diff, min); }
                    else if (lead == LeadPlan.Protect && (t.AiShape & 2) == 0 && min >= _c.AiProtectShapeMinute - early + jit) { t.AiShape |= 2; AiProtectShape(ti, diff, min); }
                }
                // değişiklikler (son 6 dakikada yok; AutoSubs yorgunluğu ayrıca yapar)
                if (CanSub(t) && _tm < _r.TotalSeconds - 6 * 60)
                {
                    double prog = _tm / Math.Max(1.0, _r.TotalSeconds);
                    if (diff < 0 && t.AiAttSubs == 0 && min >= 65 + early + jit)
                    {
                        var outP = t.Pitch.Where(p => !p.Gk && p.Row <= 1).OrderBy(p => p.Rec.RatingAt(prog)).ThenBy(p => p.Energy).FirstOrDefault();
                        var inP = outP == null ? null : BestSub(t, outP);
                        if (outP != null && inP != null) { t.AiAttSubs = 1; TacLog(ti, "SUB", $"attacking change — {Surname(inP.P.Name)} for {Surname(outP.P.Name)} ({outP.Slot}; rating {outP.Rec.RatingAt(prog):0.0}, energy {outP.Energy:0} → {inP.Energy:0})"); Substitute(t, outP, inP, outP.Slot); }
                    }
                    else if (diff < 0 && t.AiAttSubs == 1 && min >= 80 + early + jit)
                    {
                        var outP = t.Pitch.Where(p => !p.Gk && p.Row == 2).OrderBy(p => p.Rec.RatingAt(prog)).FirstOrDefault();
                        var inP = t.Bench.Where(b => !b.OnPitch && b.Rec.OnSecond < 0 && !b.P.IsGoalkeeper && (b.P.Position.Group() == PositionGroup.Forward || b.P.Position == Position.CAM || b.P.Position == Position.LW || b.P.Position == Position.RW)).OrderByDescending(b => b.P.Ovr).FirstOrDefault();
                        if (outP != null && inP != null) { t.AiAttSubs = 2; TacLog(ti, "SUB", $"forward on — {Surname(inP.P.Name)} ({PositionFormat.Fm(inP.P.Position, inP.P.AltPositions)}) for {Surname(outP.P.Name)} at {outP.Slot} (rating {outP.Rec.RatingAt(prog):0.0}); plays out of position, familiarity ×{MatchRatings.FamiliarityFactor(PositionFit.FamiliarityAtSlot(inP.P, Lineup.Slot(outP.Slot))):0.00}"); Substitute(t, outP, inP, outP.Slot); }   // forvet sok: orta sahanın yerine (yerinde oynar)
                    }
                    else if (diff > 0 && min >= 80 - early + jit && t.AiAttSubs < 3)
                    {
                        var outP = t.Pitch.Where(p => !p.Gk && p.Row <= 1 && p.Energy < 70).OrderBy(p => p.Energy).FirstOrDefault();
                        var inP = outP == null ? null : BestSub(t, outP);
                        if (outP != null && inP != null && inP.Energy > outP.Energy + 15) { t.AiAttSubs = 3; TacLog(ti, "SUB", $"fresh legs while ahead — {Surname(inP.P.Name)} for {Surname(outP.P.Name)} ({outP.Slot}; energy {outP.Energy:0} → {inP.Energy:0})"); Substitute(t, outP, inP, outP.Slot); }   // taze bacak: öndeyken yorgun hücumcu çıkar
                    }
                }
                // bağırış: insanla aynı hak — bekleme süresi bitince skora göre listesinden kurayla (ilki 25. dakikadan sonra)
                if (min >= 25 && !_halfKick) AiShout(ti, false);
            }
        }

        /// <summary>Yapay zekânın bağırışı: bekleme süresi bitmişse her zaman bağırır. Menajer yalnız skora bakar (geride / berabere / önde) ve o durumun listesinden sıraya göre ağırlıklı kurayla seçer
        /// (GameConfig.AiShoutPick); bağırışın nasıl karşılanacağını bilmez — motorun bağlam değerlendirmesine (ShoutFit) bakmaz, seçtiği bağırış yerinde de çıkabilir, nötr de, ters de.
        /// Maç içi liste: geride Encourage · Demand More · Berate (yalnız cesur); önde Concentrate · Praise · Calm Down; berabere Encourage · Demand More · Calm Down · Concentrate.
        /// Devre arası (soyunma odası) listesi: geride cesur Berate · Encourage, öteki Encourage; berabere Encourage; önde Praise · Calm Down · Concentrate.</summary>
        private void AiShout(int ti, bool halfTime)
        {
            var t = _t[ti];
            if (t.ShoutAt > -1e8 && _tm < t.ShoutAt + t.ShoutCd) return;
            int diff = ti == 0 ? _r.HomeGoals - _r.AwayGoals : _r.AwayGoals - _r.HomeGoals; var prof = t.In.AiProfile;
            Shout[] order = halfTime
                ? (diff < 0 ? (prof == AiProfile.Bold ? new[] { Shout.Berate, Shout.Encourage } : new[] { Shout.Encourage })
                   : diff > 0 ? new[] { Shout.Praise, Shout.CalmDown, Shout.Concentrate }
                   : new[] { Shout.Encourage })
                : (diff < 0 ? (prof == AiProfile.Bold ? new[] { Shout.Encourage, Shout.DemandMore, Shout.Berate } : new[] { Shout.Encourage, Shout.DemandMore })
                   : diff > 0 ? new[] { Shout.Concentrate, Shout.Praise, Shout.CalmDown }
                   : new[] { Shout.Encourage, Shout.DemandMore, Shout.CalmDown, Shout.Concentrate });
            // menajer yalnız skora bakar: listesinden sıraya göre ağırlıklı kura (GameConfig.AiShoutPick) — bağırışın nasıl karşılanacağını bilmez (ShoutFit'e bakmaz); yerinde de olabilir, nötr de, ters de
            var w = new double[order.Length]; for (int i = 0; i < order.Length; i++) w[i] = i < _c.AiShoutPick.Length ? _c.AiShoutPick[i] : 0;
            int k = AiPick(w); if (k < 0) k = 0;
            if (ApplyShout(ti, order[k])) t.AiShouts++;
        }

        // Aynı saniyede gol ve değişiklik olduğunda olay sırası korunur.
        private void RecordScoreForRatings(int scoringTeam)
        {
            foreach (var p in _all) if (p.OnPitch)
            {
                if (p.Team == scoringTeam) p.GoalsFor++;
                else p.GoalsAgainst++;
            }
        }

        private void RefreshResultPts()
        {
            double total = Math.Max(1.0, _r.TotalSeconds);
            foreach (var p in _all)
            {
                var r = p.Rec;
                if (!r.Played) continue;
                double until = r.OffSecond < 0 ? _tm : Math.Min(_tm, r.OffSecond);
                double seconds = Clamp(until - r.OnSecond, 0, total);
                int diff = p.GoalsFor - p.GoalsAgainst;
                double result = diff > 0 ? 0.15 + 0.03 * Math.Min(3, diff - 1)
                    : diff < 0 ? -0.15 - 0.05 * Math.Min(3, -diff - 1) : 0;
                double cleanSheet = p.GoalsAgainst == 0 ? 0.20 * Math.Min(seconds, p.DefensiveSeconds) : 0;
                // Kısa girişte sıradan olayların etkisi kademeli açılır.
                // Gol, asist veya kırmızı kartın ağırlığı son dakikada da korunur.
                double weight = r.Goals + r.Assists > 0 || r.Red ? 1 : 0.6 + 0.4 * Math.Min(1, seconds / 1800);
                r.ResultPts = ((result - 0.12) * seconds + cleanSheet) / total + r.Points * (weight - 1);
            }
        }

        // =====================================================================
        // Uzatma ve penaltı atışları (eleme berabere bitince; kural MatchTeamInput.Knockout)
        // =====================================================================
        /// <summary>Eleme berabere mi: bu maçın skoru + ilk ayağın golleri (tek maçta 0) iki takımda eşit (deplasman golü kuralı yok).</summary>
        private bool Level() => _r.HomeGoals + _ko.HomeCarry == _r.AwayGoals + _ko.AwayCarry;
        private int RangeInt(int[] r) => r == null || r.Length == 0 ? 0 : r.Length == 1 ? r[0] : r[0] + _rng.Next(Math.Max(0, r[1] - r[0]) + 1);

        /// <summary>90 dakika berabere bitti, kural uzatmalı: ara düdüğü (oyunun 90+ dakikasına yazılır), ExtraTimeHalfMinutes dakikalık iki yarı + yarı başına ek süre (kura), sahadakilere ExtraTimeRest enerji,
        /// takımlara ExtraTimeSubs ek değişiklik ve ExtraTimeWindows ek duraklama (kullanılmamış haklar devreder; aradaki değişiklik duraklama sayılmaz). Ara bir SAHİPLİK SINIRIDIR (ExtraTimeChain —
        /// devre arası gibi: canlı ekran burada bekler, aranın komutları uzatma başlamadan uygulanır). Uzatmanın ilk yarısını ev sahibi başlatır (ekran aynalamaz: ev sahibi yine sağa hücum eder).</summary>
        private void StartExtraTime()
        {
            Emit(MatchEventType.ExtraTime, -1, text: $"End of normal time: {_r.HomeName} {_r.HomeGoals}-{_r.AwayGoals} {_r.AwayName}" + AggText() + " — extra time to follow");
            _period = 2; _r.EtStartSeconds = (int)_tm; _breakAt = _tm;
            int half = 60 * Math.Max(1, _c.ExtraTimeHalfMinutes);
            _etLen1 = half + 60 * RangeInt(_c.ExtraTimeAddedFirst); _etLen2 = half + 60 * RangeInt(_c.ExtraTimeAddedSecond);
            _etEnd1 = _tm + _etLen1; _r.TotalSeconds = (int)_tm + _etLen1 + _etLen2;
            foreach (var t in _t)
            {
                t.SubsLeft += Math.Max(0, _c.ExtraTimeSubs); t.WindowsLeft += Math.Max(0, _c.ExtraTimeWindows);
                foreach (var p in t.All) if (p.OnPitch) { p.Energy = Math.Min(p.Base, p.Energy + _c.ExtraTimeRest); LogEnergy(p); }
                t.ShoutAt = -1e9;   // arada yeniden konuşulur
            }
            _etChain = ++_chainNo; _halfKick = true;
            SetKickOff(0);
            _b.X = L / 2; _b.Y = W / 2; _deadPath.Clear();
        }

        /// <summary>Uzatmanın devre arası (bekleme yok): düdük, ikinci yarı ExtraTimeHalfMinutes + ek süre; deplasman başlatır, ekran aynalanır (takımlar yer değiştirir).</summary>
        private void EtHalfTime()
        {
            Emit(MatchEventType.EtHalfTime, -1, text: $"Half-time in extra time: {_r.HomeName} {_r.HomeGoals}-{_r.AwayGoals} {_r.AwayName}");
            _period = 3; _r.EtHalfSeconds = (int)_tm; _breakAt = _tm; _r.TotalSeconds = (int)_tm + _etLen2;
            EndChain(); _halfKick = true;
            SetKickOff(1);
            _b.X = L / 2; _b.Y = W / 2; _deadPath.Clear();
        }

        /// <summary>Rövanşta iki maçın toplamı (yorum satırı için): " (3-3 on aggregate)"; tek maçta boş.</summary>
        private string AggText() => _ko != null && _ko.SecondLeg ? $" ({_r.HomeGoals + _ko.HomeCarry}-{_r.AwayGoals + _ko.AwayCarry} on aggregate)" : "";

        /// <summary>Oyun bitti, eleme berabere: düdük, oyunun süreleri ve puanları kesinleşir (Finish — atışlar istatistiğe ve puana girmez), atışların sahiplik numarası açılır (ShootoutChain: menajerlerin
        /// atıcı sırası bununla damgalanır). Sahne bir sonraki adımda kurulur (ShootoutStep: önce sıra komutları uygulanır). Hangi kaleye atılacağı ve ilk atan takım kurayla.</summary>
        private void StartShootout()
        {
            Emit(MatchEventType.PenaltiesStart, -1, text: $"{(_period == 3 ? "End of extra time" : "Full-time")}: {_r.HomeName} {_r.HomeGoals}-{_r.AwayGoals} {_r.AwayName}" + AggText() + " — it goes to penalties");
            _lastPlay = _period; _period = 4; _r.ShootoutSeconds = (int)_tm; _chain = null; _halfKick = false;
            Finish();
            _penChain = ++_chainNo; _soPhase = 0;
            _restart = Restart.None; _taker = null; _wasteFrom = _wasteUntil = -1; ClearOffside(); _lateP = null; _offGoal = false;
            _b.State = BallState.Dead; _b.Holder = _b.Receiver = null; _b.IsShot = _b.IsCross = _b.Lofted = _b.Chip = false; _b.Z = _b.VX = _b.VY = 0; _deadPath.Clear();
            _soRight = _rng.Next(2) == 0; _soFirst = _rng.Next(2);
            _r.ShootoutFirst = _soFirst; _r.PensHome = _r.PensAway = 0;
        }

        /// <summary>Menajerin atıcı sırası (GameSession.MatchCmdShootoutOrder; A = oyuncu, B = sıra 0…): sonraki komut aynı sırayı ya da aynı oyuncuyu ezer.</summary>
        public void ApplyShootoutOrder(int team, int playerId, int rank)
        {
            if (rank < 0 || rank > 30) return;
            var t = _t[team];
            foreach (var k in t.PenRank.Where(kv => kv.Value == rank).Select(kv => kv.Key).ToList()) t.PenRank.Remove(k);
            t.PenRank[playerId] = rank;
        }

        /// <summary>Otomatik atıcı sırası (yapay zekâ ve sıra vermeyen menajer; atıcı penceresinin başlangıç sırası): sahadakiler — önce duran top listesindeki penaltıcılar listedeki sırayla, sonra penaltı
        /// bileşiği (o anki enerjiyle) + soğukkanlılığın beşte biri büyük olandan; kaleci en sonda.</summary>
        public List<int> AutoShootoutOrder(int team) => AutoOrder(_t[team]).Select(p => p.P.Id).ToList();
        private List<PS> AutoOrder(TS t)
        {
            var listed = t.In.SetPieces != null && t.In.SetPieces.Length > (int)SetPieceKind.Penalty ? t.In.SetPieces[(int)SetPieceKind.Penalty] : null;
            int Li(PS p) { if (listed == null) return int.MaxValue; int i = Array.IndexOf(listed, p.P.Id); return i < 0 ? int.MaxValue : i; }
            return t.Pitch.OrderBy(p => p.Gk ? 1 : 0).ThenBy(Li).ThenByDescending(p => Eff(p, p.Comp[(int)Comp.Penalty]) + 0.2 * p.A.Fm(Attr.Composure)).ThenBy(p => p.P.Id).ToList();
        }
        /// <summary>Takımın atış sırası: menajerin sıraladıkları (sahada olanlar, sıra numarasıyla), sonra kalanlar otomatik sırayla.</summary>
        private List<PS> ShootoutOrder(TS t)
        {
            var mine = t.Pitch.Where(p => t.PenRank.ContainsKey(p.P.Id)).OrderBy(p => t.PenRank[p.P.Id]).ToList();
            mine.AddRange(AutoOrder(t).Where(p => !mine.Contains(p)));
            return mine;
        }

        private double GoalX => _soRight ? L : 0;
        private double Toward => _soRight ? 1 : -1;
        private double SpotX => GoalX - Toward * 11;
        private int SoTeam(int kick) => kick % 2 == 0 ? _soFirst : 1 - _soFirst;
        /// <summary>Atışlar bitti mi (IFAB Kural 10): ShootoutKicks'er atıştan önce öteki takım kalan atışlarıyla yetişemiyorsa; ikisi de ShootoutKicks atınca gol farkı varsa; sonra eşit sayıda atışta fark varsa.</summary>
        private bool SoDecided(int[] taken, int[] goals)
        {
            int n = Math.Max(1, _c.ShootoutKicks);
            if (taken[0] <= n && taken[1] <= n)
            {
                if (goals[0] + (n - taken[0]) < goals[1] || goals[1] + (n - taken[1]) < goals[0]) return true;
                return taken[0] == n && taken[1] == n && goals[0] != goals[1];
            }
            return taken[0] == taken[1] && goals[0] != goals[1];
        }
        /// <summary>Bekleme yeri: atmayanlar orta çizginin kale tarafında yan yana (ev sahibi bir yanda, deplasman öbür yanda); atan takımın kalecisi kale çizgisiyle ceza sahası çizgisinin kesiştiği yerde.</summary>
        private (double x, double y) SoHome(PS p)
        {
            int ti = p.Team; var t = _t[ti];
            if (p.Gk && p == t.Gk) return (GoalX - Toward * 0.6, W / 2 + (ti == 0 ? -1 : 1) * 21.0);
            int k = _soOrder[ti].IndexOf(p); if (k < 0) k = 11 + t.Pitch.IndexOf(p);
            return (L / 2 + Toward * 1.5, W / 2 + (ti == 0 ? -1 : 1) * (1.0 + 1.1 * k));
        }
        /// <summary>Oyuncuyu hedefe doğru hızla yürütür (adımda en çok hız × Dt; varınca durur).</summary>
        private bool SoMove(PS p, double tx, double ty, double speed)
        {
            double d = Dist(p.X, p.Y, tx, ty), s = speed * Dt; p.TX = tx; p.TY = ty;
            if (d <= s || d < 1e-6) { p.VX = d < 1e-6 ? 0 : (tx - p.X) / Dt; p.VY = d < 1e-6 ? 0 : (ty - p.Y) / Dt; p.X = tx; p.Y = ty; return true; }
            p.VX = (tx - p.X) / d * speed; p.VY = (ty - p.Y) / d * speed; p.X += p.VX * Dt; p.Y += p.VY * Dt; return false;
        }

        /// <summary>
        /// PENALTI ATIŞLARI — sahne ve sonuç (adım adım; yalnız insan gözü için yürür, sonuç atış anında çekilir). Kurulum: iki takımın sırası (ShootoutOrder), sahadaki sayılar eşit değilse kalabalık takım
        /// sırasının sonundaki saha oyuncularını çıkarır; herkes atmadan kimse ikinci kez atmaz (sıra baştan döner). Atış: atıcı bekleme yerinden noktaya yürür (ShootoutWalkSpeed), topu koyar, gerilir
        /// (MatchPenaltyRunUp) ve bekler (ShootoutSetSeconds + MatchPenaltyPause), koşup vurur; kaleci çizgide. Gol olasılığı maç içi penaltının hesabıdır, baskı soğukkanlılıkla ölçeklenir
        /// (GameConfig.ShootoutPressure / ShootoutMustScorePressure / ShootoutComposureSlope); kaçan atış kurtarış, direk ya da dışarı. Atıştan sonra ShootoutAfterSeconds sn sahne durur; sonuç olayı
        /// (MatchEventType.Shootout) top yerine varınca yazılır. Bitince atış skoru rapora, düdük (FullTime) ve maç biter.
        /// </summary>
        private void ShootoutStep()
        {
            if (_soPhase == 0)
            {
                for (int ti = 0; ti < 2; ti++) _soOrder[ti].Clear();
                for (int ti = 0; ti < 2; ti++) _soOrder[ti].AddRange(ShootoutOrder(_t[ti]));
                int n = Math.Min(_soOrder[0].Count, _soOrder[1].Count);
                for (int ti = 0; ti < 2; ti++)
                    while (_soOrder[ti].Count > n) { int i = _soOrder[ti].FindLastIndex(p => !p.Gk); _soOrder[ti].RemoveAt(i >= 0 ? i : _soOrder[ti].Count - 1); }
                _soKick = 0; _soPhase = 1; _soAt = _tm; _soPrev = null; SoNextTaker();
            }
            double walk = Math.Max(1.0, _c.ShootoutWalkSpeed);
            var keeper = _soKeeper; var taker = _soTaker; double sy = W / 2;
            // atmayanlar bekleme yerlerinde (atış sırasında yürüyenler dışında), kaleci çizgide
            foreach (var t in _t) foreach (var p in t.Pitch)
            {
                if (p == taker || p == keeper) continue;
                var (hx, hy) = SoHome(p); SoMove(p, hx, hy, p == _soPrev || p.Gk ? walk : walk * 0.8);
            }
            double since = _tm - _soAt;
            switch (_soPhase)
            {
                case 1:   // atıcı noktaya yürür (top ayağında), kaleci çizgiye
                {
                    bool kIn = keeper == null || SoMove(keeper, GoalX - Toward * 0.4, sy, walk * 1.4);   // kaleci öbür kaleden gelebilir: hafif koşu
                    bool tIn = SoMove(taker, SpotX - Toward * 0.6, sy, walk);
                    _b.X = taker.X + Toward * 0.6; _b.Y = taker.Y; _b.Z = 0; _b.State = BallState.Dead;
                    if (tIn && kIn || since > 25) { _soPhase = 2; _soAt = _tm; _soRunY = sy + (_rng.Next(2) == 0 ? -1.2 : 1.2); _soRunBack = Between(_c.MatchPenaltyRunUp); _soWait = Math.Max(0.5, _c.ShootoutSetSeconds) + Between(_c.MatchPenaltyPause); }
                    break;
                }
                case 2:   // top noktada; atıcı gerilir ve bekler
                {
                    _b.X = SpotX; _b.Y = sy; _b.Z = 0; _b.State = BallState.Dead;
                    if (keeper != null) SoMove(keeper, GoalX - Toward * 0.4, sy, walk);
                    bool back = SoMove(taker, SpotX - Toward * _soRunBack, _soRunY, 1.6);
                    if (back && since >= _soWait) { _soPhase = 3; _soAt = _tm; }
                    break;
                }
                case 3:   // koşu ve vuruş
                {
                    if (keeper != null) SoMove(keeper, GoalX - Toward * 0.4, sy, walk);
                    if (SoMove(taker, SpotX - Toward * 0.4, sy, 5.0) || since > 3) SoKick();
                    break;
                }
                case 4:   // top yolda: kaleye / kalecide / dışarıda — sonuç yazılır
                {
                    _b.X = _soBx; _b.Y = _soBy; _b.Z = _soBz; _b.State = BallState.Dead; _b.IsShot = false; _b.Lofted = false;
                    if (keeper != null) SoMove(keeper, GoalX - Toward * (_soOut == ShotOutcome.Saved ? 1.0 : 0.4), _soKy, 12.0);
                    SoResult(); _soPhase = 5; _soAt = _tm;
                    break;
                }
                default:   // atıştan sonra sahne durur; sonra sıradaki atış ya da son
                {
                    _b.Z = 0;   // top yere iner (ağda / dışarıda)
                    if (since < Math.Max(0.5, _c.ShootoutAfterSeconds)) break;
                    if (SoDecided(_soTaken, _soGoals)) { SoEnd(); return; }
                    _soKick++; _soPrev = taker; SoNextTaker(); _soPhase = 1; _soAt = _tm;
                    break;
                }
            }
        }

        private void SoNextTaker()
        {
            int ti = SoTeam(_soKick); var ord = _soOrder[ti];
            _soTaker = ord.Count == 0 ? _t[ti].Pitch.FirstOrDefault() : ord[_soNext[ti] % ord.Count]; _soNext[ti]++;
            _soKeeper = _t[1 - ti].Gk ?? _t[1 - ti].Pitch.FirstOrDefault();
        }

        /// <summary>Vuruş anı: sonuç çekilir (gol / kurtarış / direk / dışarı), topun ve kalecinin gideceği yer görüntü için seçilir; top bir adım uçar (SimFrame: vuruş, şut).</summary>
        private void SoKick()
        {
            var taker = _soTaker; var keeper = _soKeeper; int ti = taker.Team;
            var att = _t[ti]; double fin = Execution(taker, taker.Comp[(int)Comp.Penalty], 0); double finC = fin > 15 ? 15 + (fin - 15) * 0.5 : fin;
            double gkv = keeper == null ? 3 : Eff(keeper, keeper.Comp[(int)Comp.GkStop]);
            // kaçırırsa takım elenir mi (bu atış "atmak zorunda"): kaçmış sayıp bakılır — kaçan atış ancak atanın aleyhine bitirebilir
            var tk = (int[])_soTaken.Clone(); tk[ti]++;
            _soMust = SoDecided(tk, _soGoals);
            double compo = taker.A.Fm(Attr.Composure) + Occasion(taker, true);
            double press = (_c.ShootoutPressure + (_soMust ? _c.ShootoutMustScorePressure : 0)) * Clamp(1 + _c.ShootoutComposureSlope * (10 - compo) / 10.0, 0.1, 2.0);
            double q = MatchRatings.Logistic(MatchRatings.Logit(_c.MatchXg[(int)ChanceType.Penalty]) + _c.MatchFinishSlope * (finC - 12) - _c.MatchKeeperSlope * (gkv - 12) - press);
            q = Clamp(q, 0.30, 0.95);
            _soGoal = Rnd() < q;
            _soOut = _soGoal ? ShotOutcome.Goal : Rnd() < Clamp(_c.ShootoutSaveShare + 0.02 * (gkv - 12), 0.3, 0.85) ? ShotOutcome.Saved : Rnd() < 0.3 ? ShotOutcome.Post : ShotOutcome.Missed;
            // görüntü: köşe (sol / orta / sağ), yükseklik; kalecinin atladığı yan
            int side = Rnd() < 0.16 ? 0 : Rnd() < 0.5 ? -1 : 1; double gy = W / 2;
            double ty = gy + side * (1.6 + 1.5 * Rnd()), tz = 0.15 + 1.9 * Rnd();
            int dive = _soOut == ShotOutcome.Saved ? side : (Rnd() < 0.62 ? (side == 0 ? (Rnd() < 0.5 ? -1 : 1) : -side) : side);
            _soKy = gy + dive * 2.4;
            switch (_soOut)
            {
                case ShotOutcome.Goal: _soBx = GoalX + Toward * 1.2; _soBy = ty; _soBz = Math.Min(tz, 2.0); break;
                case ShotOutcome.Saved: _soBx = GoalX - Toward * (2.5 + 3.0 * Rnd()); _soBy = gy + side * (2.0 + 2.0 * Rnd()); _soBz = 0; if (side == 0) _soKy = gy; break;
                case ShotOutcome.Post: _soBx = GoalX - Toward * (4.0 + 4.0 * Rnd()); _soBy = gy + (side == 0 ? 1 : side) * (2.5 + 3.0 * Rnd()); _soBz = 0; break;
                default: { bool over = Rnd() < 0.45; _soBx = GoalX + Toward * 3.0; _soBy = over ? ty : gy + (side == 0 ? 1 : side) * (4.3 + 1.5 * Rnd()); _soBz = over ? 3.0 + Rnd() : tz; break; }
            }
            _b.X = SpotX; _b.Y = W / 2; _b.Z = 0; _b.State = BallState.Flight; _b.IsShot = true; _b.Lofted = _soBz > 1.0; _b.Passer = taker; _b.Receiver = null; _kick = true;
            _soPhase = 4; _soAt = _tm;
        }

        /// <summary>Atışın sonucu: sayaçlar, rapordaki atış skoru (ev – deplasman) ve olay.</summary>
        private void SoResult()
        {
            var taker = _soTaker; int ti = taker.Team;
            _soTaken[ti]++; if (_soGoal) _soGoals[ti]++;
            _r.PensHome = _soGoals[0]; _r.PensAway = _soGoals[1];
            string sc = $" ({_soGoals[0]}-{_soGoals[1]})", who = Surname(taker.P.Name), gk = _soKeeper != null ? Surname(_soKeeper.P.Name) : "the keeper";
            string text = _soOut switch
            {
                ShotOutcome.Goal => $"{who} scores" + sc,
                ShotOutcome.Saved => $"{who}'s penalty is saved by {gk}" + sc,
                ShotOutcome.Post => $"{who} hits the post" + sc,
                _ => (_soBz > 2.5 ? $"{who} blazes it over" : $"{who} puts it wide") + sc,
            };
            Emit(MatchEventType.Shootout, ti, lane: Lane.Centre, phase: MatchPhase.Shot, player: taker.P.Id, other: _soKeeper?.P.Id ?? -1, success: _soGoal, chance: ChanceType.Penalty, outcome: _soOut, text: text);
        }

        /// <summary>Atışlar bitti: kazanan, son düdük, maç biter.</summary>
        private void SoEnd()
        {
            _r.PensHome = _soGoals[0]; _r.PensAway = _soGoals[1]; _r.ShootoutEndSeconds = (int)Math.Ceiling(_tm);
            int w = _soGoals[0] > _soGoals[1] ? 0 : 1;
            Emit(MatchEventType.FullTime, -1, text: $"{(w == 0 ? _r.HomeName : _r.AwayName)} win {Math.Max(_soGoals[0], _soGoals[1])}-{Math.Min(_soGoals[0], _soGoals[1])} on penalties");
            Done = true;
        }

        private void Finish()
        {
            RefreshResultPts();
            for (int ti = 0; ti < 2; ti++) { _t[ti].Stats.Passes = _t[ti].Passes; _t[ti].Stats.PassesOk = _t[ti].PassesOk; }   // rapor: pas sayıları (anında sonuçta maç sonu ekranı)
            for (int ti = 0; ti < 2; ti++)
            {
                var t = _t[ti];
                foreach (var p in t.All)
                {
                    var r = p.Rec; r.EnergyEnd = p.Energy;
                    if (p.OnPitch) r.OffSecond = -1;
                    if (r.OnSecond < 0) continue;
                    r.Points += r.ResultPts;
                    r.ResultPts = 0;
                }
            }
        }

        // =====================================================================
        // Olaylar, kareler, yardımcılar
        // =====================================================================
        /// <summary>Taktik kaydı satırı (MatchReport.TacticLog): kim = insan takımında "manager", değilse "AI" (otomatik oynatmada insan kulübü de).</summary>
        private void TacLog(int team, string kind, string text)
        {
            int sec = _period == 4 ? (int)_tm : Math.Min((int)_tm, Math.Max(1, _r.TotalSeconds)); var (minute, added) = _r.MinuteOf(sec, _period == 4 ? _lastPlay : _period);
            _r.TacticLog.Add(new TacticLogEntry { At = _tm, Minute = added > 0 ? $"{minute}+{added}" : minute.ToString(), Team = team, Kind = kind, Who = _t[team].In.Human ? "manager" : "AI", Text = text });
        }
        private static string Fd(double v) => v.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        /// <summary>İki düğme setinin farkı (yalnız değişenler): "tempo 0.40→0.45, risk 0.40→0.50 …"; değişen yoksa "dials unchanged".</summary>
        private static string DialDiff(MatchRatings.Dials a, MatchRatings.Dials b)
        {
            var parts = new List<string>();
            void D(string name, double x, double y) { if (Math.Abs(x - y) >= 0.005) parts.Add($"{name} {Fd(x)}→{Fd(y)}"); }
            D("tempo", a.Tempo, b.Tempo); D("directness", a.Direct, b.Direct); D("width", a.Width, b.Width); D("press", a.Press, b.Press); D("risk", a.Risk, b.Risk); D("forward", a.Forward, b.Forward);
            D("line", a.Line, b.Line); D("dribble", a.Dribble, b.Dribble); D("tackle", a.Tackle, b.Tackle); D("time-wasting", a.TimeWaste, b.TimeWaste); D("counter", a.Counter, b.Counter); D("patience", a.Patience, b.Patience); D("reception", a.Reception, b.Reception); D("shoot", a.Shoot, b.Shoot); D("long-shot", a.LongShot, b.LongShot);
            D("cross-freq", a.CrossFreq, b.CrossFreq); D("marking", a.Mark, b.Mark); D("counter-press", a.CounterPress, b.CounterPress);
            D("focus-side", a.FocusSide, b.FocusSide); D("focus-wide", a.FocusWide, b.FocusWide);
            return parts.Count == 0 ? "dials unchanged" : string.Join(", ", parts);
        }

        private void Emit(MatchEventType type, int team, Lane lane = Lane.Centre, MatchPhase phase = MatchPhase.BuildUp, int player = -1, int other = -1, bool success = false, ChanceType chance = ChanceType.BoxShot, double xg = 0, ShotOutcome outcome = ShotOutcome.Missed, string text = "", bool secret = false)
        {
            // Son düdük penaltıyı veya havadaki şutu bekler. Tabela süresi gerçek olay saatini sınırlamaz.
            int sec = (int)_tm;
            // Gösterim dakikası (MatchReport.MinuteOf): süren dakika; bölümün başlangıcından geçen süre bölümün taban dakikasına eklenir (ilk yarının ek süresi atılır), tavanı aşan kısım ek süre.
            // Devre / ara düdüğü bittiği bölüme yazılır (bölüm düdükten sonra değişir); atışların olayları oyunun son bölümünün dakikasıyla.
            var (minute, added) = _r.MinuteOf(sec, _period == 4 ? _lastPlay : _period);
            var e = new MatchEvent { Second = sec, At = _tm, Minute = minute, Added = added, Type = type, Team = team, Lane = lane, Phase = phase, PlayerId = player, OtherId = other, Success = success, Chance = chance, Xg = xg, Outcome = outcome, Chain = _chain?.Index ?? 0, Text = text, HomeGoals = _r.HomeGoals, AwayGoals = _r.AwayGoals , Secret = secret };
            _r.Events.Add(e);
            if ((type == MatchEventType.Tackle || type == MatchEventType.Foul) && player >= 0 && other >= 0 && _tm >= _injuryFrom)
            {
                // İkili mücadeleye gerçekten katılan iki oyuncu. Risk yalnız bu oyun adımında geçerli.
                foreach (var p in _t[team].Pitch)
                    if (p.P.Id == player) { p.ContactAt = _tm; p.ContactOpponent = other; break; }
                foreach (var p in _t[1 - team].Pitch)
                    if (p.P.Id == other) { p.ContactAt = _tm; p.ContactOpponent = player; break; }
            }
            if (_chain != null && type != MatchEventType.KickOff && type != MatchEventType.HalfTime && type != MatchEventType.FullTime) _chain.Events.Add(e);
        }

        private void Record()
        {
            if (!KeepFrames) return;
            if (_tm >= _energyLogAt) { _energyLogAt = _tm + 5.0; foreach (var p in _all) LogEnergy(p); }   // enerji günlüğü: 5 sn'de bir (ekran gösterim saatine göre okur)
            var f = new SimFrame { T = _tm, X = new float[_all.Count], Y = new float[_all.Count], BallX = (float)_b.X, BallY = (float)_b.Y, BallZ = (float)_b.Z, Holder = _b.Holder?.P.Id ?? -1, Receiver = _b.State == BallState.Flight ? (_b.Receiver?.P.Id ?? -1) : -1, Kick = _kick, Kicker = _kick ? (_b.Passer?.P.Id ?? -1) : -1, Dead = _b.State == BallState.Dead, Waste = _tm >= _wasteFrom && _tm < _wasteUntil && (_b.State == BallState.Dead || _b.Holder != null && _b.Holder.Gk), DuelA = _duelA, DuelB = _duelB, Intercept = _intercept };
            _kick = false; _duelA = _duelB = _intercept = -1;
            if (_b.State == BallState.Held && _b.Holder != null) { f.FreeX = _freeX; f.FreeY = _freeY; }
            _freeX = _freeY = float.NaN;
            f.Role = new byte[_all.Count]; f.TX = new float[_all.Count]; f.TY = new float[_all.Count]; f.Flags = new byte[_all.Count];
            f.BallState = (byte)(_b.State == BallState.Held ? 0 : _b.State == BallState.Flight ? 1 : _b.State == BallState.Loose ? 2 : 3); f.Lofted = _b.Lofted || _b.Chip; f.IsShot = _b.IsShot; f.IsCross = _b.IsCross;
            for (int i = 0; i < _all.Count; i++)
            {
                var p = _all[i]; f.X[i] = p.OnPitch ? (float)p.X : -1f; f.Y[i] = p.OnPitch ? (float)p.Y : -1f; f.Role[i] = p.DbgRole; p.DbgRole = 0;
                f.TX[i] = (float)p.TX; f.TY[i] = (float)p.TY;
                f.Flags[i] = (byte)((p.Sprint ? 1 : 0) | (p.Carrying && p == _b.Holder ? 2 : 0) | (p.Chase ? 4 : 0) | (_tm < p.BurstUntil ? 8 : 0) | (_tm < p.BeatenUntil ? 16 : 0));
            }
            Frames.Add(f);
        }

        private static Lane LaneOf(int team, double y) { double ty = Gy(team, y); return ty < 22 ? Lane.Left : ty > 46 ? Lane.Right : Lane.Centre; }
        private static MatchPhase PhaseOf(int team, double x) { double tx = Gx(team, x); return tx < 35 ? MatchPhase.BuildUp : tx < 70 ? MatchPhase.Progress : MatchPhase.Create; }
        private static string ChanceLabel(ChanceType t) => t switch
        {
            ChanceType.Header => "header", ChanceType.OneOnOne => "one on one", ChanceType.CutBack => "cut-back", ChanceType.BoxShot => "shot from inside the box",
            ChanceType.LongShot => "long shot", ChanceType.Penalty => "penalty", ChanceType.FreeKick => "free kick", _ => "corner",
        };
        private static string Surname(string name) { int i = name.LastIndexOf(' '); return i < 0 ? name : name.Substring(i + 1); }
    }
}
