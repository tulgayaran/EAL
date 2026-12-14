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
    public sealed class MatchSim
    {
        public const double Dt = 0.5, L = 105, W = 68;
        private const double GoalY0 = 30.34, GoalY1 = 37.66;
        private const double DrawnPost = 5.3;   // ekrandaki saha görselinde kale 10,6 m geniş çizilidir (direkler orta çizgiden 5,3 m): dışarı giden ve direğe çarpan şutlar çizili direğe göre yönlenir — gerçek direğe (3,66 m) giden top ekranda kalenin içinden dönüyordu

        // =====================================================================
        // Durum
        // =====================================================================
        private sealed class PS
        {
            public Player P; public int Team; public string Slot; public int Row, Col; public byte DbgRole;
            /// <summary>Maçtaki nitelikler: kalite kontrastı açıkken oyuncunun kaydırılmış kopyası, kapalıyken kendi nitelikleri (MatchSim.QualityAttrs). Motor niteliği yalnız buradan ve Comp'tan okur.</summary>
            public Attributes A;
            /// <summary>Sahada mı / kaleci mi: değişince takımın sahadakiler listesi ve kaleci önbelleği yenilenir (TS.Pitch / TS.Gk — her erişimde süzme yerine; maç başına ~100 MB çöp üretiyordu).</summary>
            public bool OnPitch { get => _on; set { if (_on != value) { _on = value; Own?.Dirty(); } } }
            public bool Gk { get => _gk; set { if (_gk != value) { _gk = value; Own?.Dirty(); } } }
            private bool _on, _gk; public TS Own;
            public double JockeyMix, CoverMix; public bool CoverMode;   // CoverMode: yetişemeyen presçi örtme koşusunda (histerezisli: eşik titremesi yok); CoverMix: örtme hedefine yumuşak geçiş (0 → 1)                         // presçi: iç omuz (0) ↔ jokey noktası (1) karışımı, yumuşatılmış (yanal titreme olmasın)
            public bool LoneWide, WideAtt;                   // LoneWide: kanadında önünde kanat oyuncusu olmayan bek / kanat beki (genişliği o verir); WideAtt: kanat hücumcusu (kanat / kanat orta sahası ya da LoneWide bek) — sürüş ve kanat kuralları
            public double X, Y, TX, TY, HX, HY, VX, VY;      // yer, hedef, ev (takım bakışı), hız
            public double SVX, SVY;                          // yumuşatılmış hız (0,6 sn zaman sabiti): presçinin öngörüsü topu tutanın her adımdaki yön değişimini değil gidişatını izler
            public double KX, KY;                            // başlama vuruşu yeri (takım bakışı)
            public double X0, Y0; public PS BlockedBy;        // adım başındaki yer; bu adımda topu tutanın önünü gövdesiyle kesen rakip (ikili mücadele doğar) (uçuştaki topla kesişme ekranın gördüğü doğrusal yolda hesaplanır)
            public double AgeTire = 1.0, AgeRisk = 1.0;   /* yaş yükü (Sim.Fitness): enerji kaybı ve sakatlık riski çarpanları (30 üstü yıl başına +%3 / +%8) */
            public bool Back; public double BackTire = 1.0, BackRisk = 1.0;   /* sakatlıktan dönüş maçı (Player.BackFromInjury): enerji kaybı ve sakatlık riski çarpanları (GameConfig.InjuryReturnFatigue / Risk); sakatlanırsa derece InjuryReturnSeverity */ public double MaxSpeed, Energy, Base, Fam, Noise, Form = 1.0, SharpTire = 1.0; public double[] Comp; public PlayerMatch Rec;   // SharpTire: maç formunun enerji kaybı çarpanı (MatchRatings.SharpnessTire)
            public double Burst = 1.0, PaceNoise = 1.0; public bool Moved, Pressing;   // Pressing: bu adımda birinci / ikinci presçi (enerji ×1,3: pres koşusu durup kalkmalı, takım topsuz daha çok çalışır)
            public double BurstUntil = -1e9, BurstCd = -1e9, FreeRunUntil = -1e9;   // sürücünün hızlanması (topu önüne atıp koşma): süresi ve bekleme; FreeRunUntil: önü açık serbest koşu (topu önüne atar, sürüş yavaşlaması kalkar)
            public double FeintCd = -1e9;   // çalım (yön kırma) bekleme süresi
            public double GkReadFT0 = -1e9, GkReadUntil = -1e9, GkHoldY; public bool GkSweep, GkRush, GkClaim; public double GkSweepEv = double.NaN, GkClaimEv = double.NaN, FlapUntil = -1e9, DownUntil = -1e9;   /* DownUntil: kaleci yumrukladığı / çeldiği şutun ardından yerde (ShotLanded): topu alamaz, bu sürede vurulan şutta gol olasılığı tabanı */   // GkClaim: bu ortaya çıkıyor (karar orta başına bir kez — GkClaimEv); FlapUntil: havadan topu ıskaladı, bu ana kadar kale boş   // kaleci: son değerlendirdiği pasın çıkış anı, o pası okuyana kadarki an ve o sırada koruduğu yanal yer (kendi bakışı)
            public PS SpMark; public double SpX, SpY; public bool SpFixed, SpUp, SpPost, SpBack; public int SpZone = -1;   // duran top savunması (korner / yakın serbest vuruş — SetPieceMarks): tuttuğu rakip, rakibin yeri (genel koordinat; SpFixed: duran top yeri, değilse rakibin o anki yeri izlenir), ileride kalan, artan savunmacının bölge sırası
            public double RunOnUntil = -1e9, RoundCd = -1e9, RoundedUntil = -1e9;   // RunOnUntil: kale önünde topu alan karar gelene kadar hızını korur (yürümeye düşmez); RoundCd: kaleciyi çalımlama denemesi bekleme süresi; RoundedUntil: kaleciyi geçti — bu ana kadar atacağı şut boş kaleye
            public double ReqX, ReqY, ReqUntil = -1e9, ReqCd = -1e9;   // istek koşusu (pas almak için boşluğa koşu): hedef (genel koordinat), bitiş anı, oyuncunun bekleme süresi
            public double ShakeX, ShakeY, ShakeUntil = -1e9, ShakeCd = -1e9;   // markajdan sıyrılma: kısa süreli hedef (boşa açılma)   // Moved: bu adımda hareketi yapıldı (gövde engeli için yeri güncel mi)   // Burst: kısa süreli sprint deposu (0–1; sürekli sprintte boşalır, yavaşlar); PaceNoise: koşu temposu dalgalanması (0,80–1,15; 3 sn'de bir)
            public double NextDecision, TackleCd, BeatenUntil, FollowUntil = -1e9; public PS FollowOf; public bool Sprint; public int Idx; public int BeatN;   /* BeatN: bu sahiplikte (topu aldığından beri) geçtiği rakip sayısı (kazandığı mücadele + yanından koşup geçtiği — TrackPassed) — art arda çalım zorlaşır (MatchDribbleChain), sürüş faydası düşer (MatchCarryAfterBeat) */   // FollowOf / FollowUntil: geçildiği sürücüyü peşinden kovalar (çalım / müdahale kaybı)
            public double React, NoiseX, NoiseY, Slack, Tempo, DuelUntil; public bool Carrying, Chase, Committed, Idle, Sway, MustPass, Throwing; public double OutsideUntil = -1e9;   // Throwing: taç atışını yapacak (çizginin dışında durur, top elinde); OutsideUntil: bu ana kadar çizginin dışında kalabilir (atıştan sonra 1 sn'de içeri girer)   // MustPass: duran top vurucusu (taç, serbest vuruş, kale vuruşu) topu sürerek başlayamaz, pas vermek zorunda   // Sway: bu adımda salınıyor (hatta bekleyen ileri oyuncu): yerinde durma kuralı uygulanmaz   // DuelUntil: ikili mücadele anı, ikisi de yerinde   // Idle: hedefine yakın, yerinde duruyor (1 m'de durur, 2,5 m'ye açılınca yürür)   // Committed: açık alana kararlı sürüş (rakip 1,5 m'ye gelmeden karar yenilenmez)   // Chase: bu adımda topa/rakibe koşuyor (varışta frenlemez)   // Carrying: son kararı taşıma/sürükleme (hedefe varınca yeni karar)   // şekil hedefine tepki süresi (sn), yavaş değişen kişisel sapma (m), savunma hattı payı (m)
            public int SupportHolder = -1, SupportRole; public double SupportX, SupportY, SupportUntil;
            public int FbRule, FbRulePrev; public double RawTX2, RawTY2, FbCommit;   // hücumda bekin hedefini son belirleyen kural (1 itiş · 2 bindirme · 3 içeriden koşu · 4 kanat gerisi · 5 kanat dışı), önceki adımdaki; bağlanılan ham hedef ve bağlanma süresi
            public bool FbNear = true, WgOut, HolderOut;   // bek kararlarında histerezis: topun yakın / uzak kanadı (orta ±5 m'de değişmez), kanat oyuncusu çizgide mi (20 m'de girer, 15 m'de çıkar), topu tutan çizgide mi
            public double PhaseDX, PhaseDY; public double RunErr;   // koşu zamanlaması: hattın ötesine taşma payı (0–1,5 m; her sahiplikte çekilir, Anticipation yüksekse küçük) — ofsayta düşmenin kaynağı   // evre sapması (her sahiplik değişiminde çekilir, ±6 / ±5 m): oyuncu her hücumda aynı metreye koşmaz — bek kimi hücumda daha çok biner, kanat oyuncusu kimi evrede çizgiden bir adım içeride durur
            public int ReceivedFrom = -1; public double ReceivedAt = -1e9; public double CarryM;   // bu sahiplikte topla koşulan metre
            public double RunUntil = -1e9, RunX, RunY;   // ver-kaç: pastan sonra ileri koşu (hedef, genel koordinat) ve bitiş anı
            public double AssistFromX = -1, AssistFromY; public int GainKind, LooseSrc;   // ölçüm: topu nasıl aldı (0 pas · 1 kendi takımının şutundan dönen · 2 orta / kafa sonrası boş top · 3 öteki boş top · 4 kapma)   // alınan pasın çıkış noktası (takım bakışı): kesme pası pozisyonu etiketi
            public double Mood, MoodBase, MoodW, Sens, MoodF = 1.0; public int MoodState; public List<(float t, sbyte s)> MoodLog;
            /// <summary>Enerji günlüğü (yalnız KeepFrames — canlı ekran): (motor saati, enerji); 5 sn'de bir ve her ani değişimde (sakatlık, devre arası). Motor ekranın önünde koşar: ekran enerjiyi gösterim saatine göre okur (EnergyAt).</summary>
            public List<(float t, float e)> EnergyLog;
            public double MoraleF = 1.0;   // moralin nitelik çarpanı: maç başında kademenin aralığından oyuncu başına kurayla (GameConfig.MoraleFactorMin … Max) — maç boyunca sabit
            public double Anger, Distract, LastTouch, AngerK;   // öfke 0–1 (faul yeme, sarı kart, geç yenen gol, yersiz azar; 10 dk'da söner; ≥ 0,5 Angry: faul ×1,5'e kadar), dalgınlık 0–1 (uzun süre topa dokunmama, 3+ fark rahatlığı, maç sonu; Concentration düşükse çabuk; ≥ 0,5 Distracted), son top dokunuşu; AngerK: Aggression'a göre öfke duyarlılığı (0,6–1,4)   // MoodF: Eff'teki anlık çarpan (her adım yenilenir)   // maç içi ruh hali −1…+1: olaylarla ve bağırışlarla değişir, 15 dk zaman sabitiyle moral tabanına (MoodBase) söner; bütün niteliklere çarpan 1 + Mood·MoodW (MoodW 0,025–0,05: soğukkanlı oyuncu az etkilenir); Sens: bağırışa duyarlılık (0,8–1,2); MoodState/MoodLog: kartlardaki yüz, gösterim saatine göre (−3 … +3)
            public double DriftX, DriftY, DriftTX, DriftTY, Roam = 1.0;   // serbest hareket: şekil yerinden yavaş (≈ 8 sn) kişisel sapma (m) ve hedefi; Roam: oyuncunun gezme eğilimi (Flair / Work Rate, 0,7–1,3) — şekil hedefine eklenir, ısı haritası çizgi olmaz
        }
        private sealed class TS
        {
            public MatchTeamInput In; public int Index; public List<PS> All = new List<PS>(); public List<PS> Bench = new List<PS>();
            public MatchRatings.Dials D, BaseD; public int Missing;   /* BaseD: taktikten gelen düğmeler; D = BaseD + eksik adam düzeltmesi (RefreshMenDials); Missing: 11'den eksik oyuncu */ public double DayForm, Boost, Coord = 1.0; public int SubsLeft = 5, WindowsLeft = 3; public double WindowAt = -1e9;   /* değişiklik hakkı ve oyun içi duraklama hakkı (IFAB Kural 3: 5 değişiklik, 3 duraklama — devre arası sayılmaz); WindowAt: açık duraklamanın anı */ public TeamStats Stats; public double LastSubCheck = -1e9, LostAt = -1e9, LastSwitchAt = -1e9;   // LastSwitchAt: takımın son kanat değişimi (uzun yanal hava topu) — 40 sn içinde yenisi seçilmez
            public readonly Dictionary<int, int> PenRank = new Dictionary<int, int>();   // menajerin penaltı atışı sırası (oyuncu → sıra; MatchCmdShootoutOrder)
            public int Preset = -1;   // oynanan hazır taktik (kulübün yuvası; −1: yok / stil elle değiştirildi) — ApplyPreset, PresetOf
            public int FormMask = -1, FormIdx = -1;   // sahadaki yerlerin bit maskesi ve hazır dizilişin sırası (Lineup.Formations; −1: hazır dizilişlerin dışında bir şekil) — TrackTactics
            public long PendingInstr = -1; public double PendingInstrAt;   // maç içi talimat değişikliği: yerleşeceği an (3–5 dk sonra)   // LostAt: topun bu takımdan çıktığı an (geçiş gecikmesi)
            public double AiNext; public Mentality AiBaseMent; public int[] AiBaseInstr; public bool AiTimeWaste, AiAllOut, AiMenDown, DelayBooked, AiHalfTalk; public int AiAttSubs, AiShouts; public List<string> AiHoles = new List<string>(); public double AiJit; public int AiShape; public bool AiStyleTried, AiManUp, AiManUpAsked, AiDownStyleAsked;   // AiDownStyleAsked: eksik kalınca stil kurası çekildi   // AiHoles: eksik kalınan (kırmızı kart, değişiksiz sakatlık) ve henüz karara bağlanmamış yerler; AiJit: bu maçta karar eşiklerinin sapması (dk); AiShape: diziliş hamlesi kararı verildi (1 geride · 2 önde); AiStyleTried: stil kurası çekildi; AiManUp: rakip eksikken baskı kararı   // DelayBooked: geciktirmeden sarı kart görüldü (maçta bir kez)   // yapay zekâ menajer (AiManage): sonraki karar anı, maç başı mentalite / talimatlar, uygulanmış paketler, hücum değişikliği sayısı
            public double ShoutAt = -1e9, ShoutCd;   // son bağırışın anı ve bekleme süresi (15–20 dk, motor kurası): ShoutAt + ShoutCd'den önce yeni bağırış dinlenmez; devre arası sıfırlar
            public double ShTempo, ShPress, ShRisk, ShLine, ShTackle, ShForward, ShFoulK, ShErrK, ShEffK; public double ShUntil = -1e9;   // bağırışın takım payları (düğmelere eklenir; faul / pas hatası / nitelik çarpanı katsayıları) ve bitişi — son 5 dk doğrusal söner (RefreshMenDials)
            public double ShFoul = 1.0, ShErr = 1.0, ShEff = 1.0;   // o anki (sönmüş) çarpanlar: faul olasılığı, pas hatası, bütün nitelikler
            public bool Coast;   // farkta vites düşürme: GameConfig.MatchCoastLead ve üstü farkla önde (RefreshMenDials — düğme payları; Tw — zaman geçirme)
            /// <summary>Takım antrenmanının takım çarpanları (TeamTraining; nötr 1): pas sapması, aceleci pas olasılığı, kontrol hatası, enerji kaybı. Bileşik çarpanları Build'de oyunculara yazılır.</summary>
            public double TrPassErr = 1.0, TrRushed = 1.0, TrCtrlErr = 1.0, TrEnergy = 1.0;
            public double BerateAt = -1e9, BerateK;   // Berate'in gecikmeli tepkisi (10 dk sonra: kararlı oyuncu toparlanır, kararsızı daha da düşer) ve şiddeti
            /// <summary>Sahadakiler (All sırasıyla) — önbellek: bir oyuncunun OnPitch / Gk'si değişince yeniden kurulur (yeni liste: süren döngüler eski listeyi okur). Salt okunur kullanılır.</summary>
            public List<PS> Pitch { get { if (_pitch == null) { _pitch = new List<PS>(11); foreach (var p in All) if (p.OnPitch) _pitch.Add(p); } return _pitch; } }
            public int Men => Pitch.Count;
            public PS Gk { get { if (!_gkOk) { _gkP = null; foreach (var p in All) if (p.OnPitch && p.Gk) { _gkP = p; break; } _gkOk = true; } return _gkP; } }
            private List<PS> _pitch; private PS _gkP; private bool _gkOk;
            public void Dirty() { _pitch = null; _gkOk = false; }
            public int Passes, PassesOk, Crosses, GkPasses, GkLong; public double PossAcc; public double ReqCd = -1e9;   // ReqCd: takımın bir sonraki istek koşusu en erken bu anda başlar (aynı anda tek koşu)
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
        private PS _offP; private double _offX, _offY, _offMargin, _offUntil;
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
            for (int ui = 0; ui < 2; ui++) _r.Usage[ui].EnsureForms(Lineup.Formations.Length + (_t[ui].In.Fam?.Customs.Count ?? 0));   // kulübün kayıtlı özel dizilişlerine de süre yeri
            TrackTactics(false);   // başlangıç dizilişi; insan kulübünde birleşik aşinalık motorun kurduğu kadroya göre (girdi: MatchTeamInput.Fam)
            _tm = 0; _chainNo = 0; Done = false; _halfTime = false; _halfKick = false; _halfChain = 0; _chain = null; InPlaySeconds = 0; _wasteDebt = 0; _wasteFrom = _wasteUntil = -1;
            _cmds = commands?.OrderBy(c => c.Chain).ToList() ?? new List<MatchCommandRecord>();
            _half1 = 45 * 60 + 60 * (1 + _rng.Next(3)); _half2 = 45 * 60 + 60 * (2 + _rng.Next(5));
            // İlk dakikalar: sakatlık ve kart bu maçın eşiğinden önce çıkmaz (eşik maç başına rastgele — GameConfig.MatchInjuryFrom* / MatchCardFrom* dakika; canlı ekran ve gün sonu tekrarı aynı kurayı çeker).
            // Eşikten sonraki sakatlık ve kart olasılığı GameConfig.MatchEarlyBoost ile çarpılır (1,12: ilk dakikalarda çıkmayanların bir kısmı geri konur — maç başı toplam az düşer; eşik yoksa çarpan da yok).
            _offP = null; _lateP = null; _offGoal = false; _offGoalAt = -1; _gkKick = null; OffsideFlagged[0] = OffsideFlagged[1] = 0;
            _injuryFrom = 60 * (_c.MatchInjuryFromMin + _rng.NextDouble() * Math.Max(0, _c.MatchInjuryFromMax - _c.MatchInjuryFromMin));
            _cardFrom = 60 * (_c.MatchCardFromMin + _rng.NextDouble() * Math.Max(0, _c.MatchCardFromMax - _c.MatchCardFromMin));
            _injuryBoost = _injuryFrom > 0 ? _c.MatchEarlyBoost : 1.0; _cardBoost = _cardFrom > 0 ? _c.MatchEarlyBoost : 1.0;
            _r.FirstHalfSeconds = _half1; _r.TotalSeconds = _half1 + _half2;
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
            foreach (var t in _t) if (t.PendingInstr >= 0 && _tm >= t.PendingInstrAt) SettleInstructions(t);   // talimat değişikliği yerleşir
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
                foreach (var t in _t) { foreach (var p in t.All) if (p.OnPitch) { p.Energy = Math.Min(p.Base, p.Energy + 5); LogEnergy(p); } t.ShoutAt = -1e9; }   // devre arası: bağırış sayacı sıfırlanır (soyunma odasında yeniden konuşulur)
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
            int lastBefore = _b.LastTeam;
            UpdateBall();
            if (_b.LastTeam != lastBefore && lastBefore >= 0) PossessionChanged(lastBefore);
            Behave();
            foreach (var p in _all) { p.X0 = p.X; p.Y0 = p.Y; p.BlockedBy = null; }
            Move();
            _landRem = 0; FlightResolve();
            if (_b.State == BallState.Loose)
            {
                int lb = _b.LastTeam; TryLoosePickup();   // topa varan aynı adımda alır
                // boşa inen top (havadan / kimsenin almadığı pas) varış anından adım sonuna kadar yuvarlanır: iniş noktasındaki oyuncu yukarıda almadıysa top yoluna devam eder
                if (_b.State == BallState.Loose && _landRem > 1e-6) { LooseMove(_landRem); if (!OutOfPlay()) TryLoosePickup(); }
                if (_b.LastTeam != lb && lb >= 0) PossessionChanged(lb);
            }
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
                foreach (var p in t.Pitch) if (p.Slot != null && SlotBit.TryGetValue(p.Slot, out int b)) { mask |= 1 << b; n++; }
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
        /// bütün niteliklerin çarpanı (Coord 0,96 … 1,00) yenilenir. why verilirse maç kaydına yazılır.</summary>
        private void RefreshFamiliarity(TS t, string why)
        {
            var fam = t.In.Fam; var tac = t.In.Tactic; if (fam == null || tac == null) return;
            double f = fam.Combined(t.FormIdx, tac.Style, tac.Mentality), f0 = tac.Familiarity, c0 = t.Coord;
            if (Math.Abs(f - f0) < 1e-9) return;
            tac.Familiarity = f; t.BaseD = MatchRatings.DialsOf(tac); RefreshMenDials();
            t.Coord = 0.96 + 0.04 * Math.Max(0, Math.Min(100, f)) / 100.0;
            if (why != null) TacLog(t.Index, "FAMILIARITY", $"{why} — familiarity {f0:0} → {f:0} (all attributes ×{c0:0.000} → ×{t.Coord:0.000})");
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
            var nt = new Tactic { Style = style, Mentality = mentality, Familiarity = fam, Instr = tac.InstrCopy() };
            t.In.Tactic = nt; t.BaseD = MatchRatings.DialsOf(nt); RefreshMenDials();
            t.Coord = 0.96 + 0.04 * Math.Max(0, Math.Min(100, fam)) / 100.0;
            if (style != style0) t.Preset = -1;   // stil elle değişti: artık hazır taktik değil (mentalite değişimi hazır taktiği bozmaz)
            Emit(MatchEventType.Substitution, team, text: $"{t.In.Name}: {Tactic.StyleLabel(style)} / {Tactic.MentalityLabel(mentality)}", secret: true);   // gizli: yorum şeridinde yok
            TacLog(team, "TACTIC", (style != style0 ? $"style {Tactic.StyleLabel(style0)} → {Tactic.StyleLabel(style)}" : $"style {Tactic.StyleLabel(style)}") + (mentality != ment0 ? $", mentality {Tactic.MentalityLabel(ment0)} → {Tactic.MentalityLabel(mentality)}" : $", mentality {Tactic.MentalityLabel(mentality)}")
                + (Math.Abs(fam - fam0) > 0.01 ? $" · familiarity {fam0:0} → {fam:0} (all attributes ×{coord0:0.000} → ×{t.Coord:0.000}; dials pulled {((1 - (0.5 + 0.5 * fam / 100)) * 100):0}% towards neutral)" : $" · familiarity {fam:0}") + " · " + DialDiff(d0, t.D));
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
            var nt = new Tactic { Style = pre.Style, Mentality = pre.Mentality, Familiarity = fam, Instr = tac.InstrCopy() };
            t.In.Tactic = nt; t.BaseD = MatchRatings.DialsOf(nt); RefreshMenDials();
            t.Coord = 0.96 + 0.04 * Math.Max(0, Math.Min(100, fam)) / 100.0;
            t.Preset = slot;
            Emit(MatchEventType.Substitution, team, text: $"{t.In.Name}: tactic {slot + 1} — {Tactic.StyleLabel(pre.Style)} / {Tactic.MentalityLabel(pre.Mentality)}", secret: true);   // gizli: yorum şeridinde yok
            TacLog(team, "TACTIC", $"tactic {slot + 1}: " + (pre.Style != style0 ? $"style {Tactic.StyleLabel(style0)} → {Tactic.StyleLabel(pre.Style)}" : $"style {Tactic.StyleLabel(pre.Style)}") + (pre.Mentality != ment0 ? $", mentality {Tactic.MentalityLabel(ment0)} → {Tactic.MentalityLabel(pre.Mentality)}" : $", mentality {Tactic.MentalityLabel(pre.Mentality)}")
                + $" · familiarity {fam0:0} → {fam:0} (all attributes ×{coord0:0.000} → ×{t.Coord:0.000}) · " + DialDiff(d0, t.D));
            long want = pre.PackInstructions();
            if (t.PendingInstr >= 0 ? t.PendingInstr != want : nt.PackInstructions() != want) ApplyInstructions(team, want);   // yuvanın talimatları: 3–5 dk sonra yerleşir (aynıysa dokunulmaz)
            return true;
        }

        // =====================================================================
        // Kurulum
        // =====================================================================
        /// <summary>Takım antrenmanının maça yansıması (TeamTraining; e null ya da nötr = değişiklik yok). Normalize alan değeri a ∈ [−0,5, +1] (0 nötr = şablon dengesi); bütün kadronun (yedekler dâhil) bileşikleri:
        /// Attacking → Finish / LongShot / Heading / Penalty ×(1 + Att% × a), Create ×(1 + Att%/2 × a); Defending → Defend ×(1 + Def% × d), Aerial ×(1 + ¾ Def% × d), Press ×(1 + ½ Def% × d);
        /// Possession → BuildUp ×(1 + Pos% × p), Create ×(1 + Pos%/2 × p); Technical → Carry / Cross / Corner ×(1 + Tec% × t), FreeKick ×(1 + 1¼ Tec% × t). Takım çarpanları: pas sapması ×(1 − PassErr% × p),
        /// aceleci pas ×(1 − Rushed% × p), kontrol hatası ×(1 − CtrlErr% × t), enerji kaybı ×(1 − Energy% × f). Yüzdeler GameConfig (TrainAttackPct…). Eksi değerde aynı formül eksi işaretle (en çok tavanın yarısı).</summary>
        private void ApplyTraining(TS ts, TrainingEffect e)
        {
            if (e == null || e.IsNeutral) return;
            double att = _c.TrainAttackPct / 100.0 * e.Attacking, def = _c.TrainDefendPct / 100.0 * e.Defending, pos = _c.TrainPossessionPct / 100.0 * e.Possession, tec = _c.TrainTechnicalPct / 100.0 * e.Technical;
            foreach (var ps in ts.All)
            {
                var k = ps.Comp;
                k[(int)Comp.Finish] *= 1 + att; k[(int)Comp.LongShot] *= 1 + att; k[(int)Comp.Heading] *= 1 + att; k[(int)Comp.Penalty] *= 1 + att;
                k[(int)Comp.Create] *= (1 + 0.5 * att) * (1 + 0.5 * pos);
                k[(int)Comp.Defend] *= 1 + def; k[(int)Comp.Aerial] *= 1 + 0.75 * def; k[(int)Comp.Press] *= 1 + 0.5 * def;
                k[(int)Comp.BuildUp] *= 1 + pos;
                k[(int)Comp.Carry] *= 1 + tec; k[(int)Comp.Cross] *= 1 + tec; k[(int)Comp.Corner] *= 1 + tec; k[(int)Comp.FreeKick] *= 1 + 1.25 * tec;
            }
            ts.TrPassErr = 1 - _c.TrainPassErrPct / 100.0 * e.Possession;
            ts.TrRushed = 1 - _c.TrainRushedPct / 100.0 * e.Possession;
            ts.TrCtrlErr = 1 - _c.TrainControlErrPct / 100.0 * e.Technical;
            ts.TrEnergy = 1 - _c.TrainPhysicalEnergyPct / 100.0 * e.Physical;
        }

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
                    Form = MatchRatings.FormFactor(p) * FormStars.Factor(p),   // form: son 5 maçın ortalama puanından ±%1,6'ya kadar (MatchRatings.FormFactor) × form yıldızı — (OVR ± 4) / OVR, yarım yıldızın karşılığı (Sim.FormStars.Factor)
                    Base = Math.Max(30, p.Condition), SharpTire = MatchRatings.SharpnessTire(p.Sharpness), AgeTire = Fitness.AgeFatigue(p), AgeRisk = Fitness.AgeInjuryRisk(p), Gk = slot != null && slot.IsGk, OnPitch = pitch,
                    Rec = new PlayerMatch { PlayerId = p.Id, Team = index, Slot = kv.Value, Started = pitch, OnSecond = pitch ? 0 : -1 },
                };
                ps.Own = ts; ts.Dirty();
                ps.Energy = ps.Base;
                ps.MaxSpeed = ps.Gk ? 6.0 : 5.4 + 2.8 * ps.Comp[(int)Comp.Pace] / 20.0;
                ps.React = 0.5 + 1.0 * Rnd() * (1.2 - 0.6 * ps.Comp[(int)Comp.Defend] / 20.0);   // iyi savunmacı daha çabuk tepki verir
                ps.Slack = Gauss() * 1.3; ps.NoiseX = Gauss() * 1.2; ps.NoiseY = Gauss() * 1.0; ps.Tempo = 0.85 + 0.30 * ps.A.Fm(Attr.WorkRate) / 20.0;
                ps.Roam = 0.7 + 0.6 * (0.5 * qa.Fm(Attr.Flair) + 0.5 * qa.Fm(Attr.WorkRate)) / 20.0;
                // MORAL → MAÇ (oyuncu başına, maç başına iki kura; maç seed'i + oyuncudan — oyunun zar sırasını kaydırmaz): nitelik çarpanı ve maç başı ruh hali, kademenin aralığından
                // (GameConfig.MoraleFactorMin … Max: Very Poor 0,948–0,974 … Superb 1,013–1,039; MoraleMoodMin … Max: Very Poor −0,13…−0,01, Poor −0,10…0 — kötü moral maça en çok bir kademe kötü (Nervous) çıkar, kimse Frustrated başlamaz — … Superb +0,24…+0,36). Olaylar ruh halinin üstüne biner;
                // soğukkanlı (Composure) oyuncu hem az etkilenir (MoodW) hem bağırışa az tepki verir (Sens)
                double comp = qa.Fm(Attr.Composure) / 20.0;
                long moraleSalt = MoraleModel.Salt(_matchSeed, p.Id, index);
                ps.MoraleF = MatchRatings.MoraleFactor(p.Morale, MoraleModel.Unit(MoraleModel.Salt(moraleSalt, 1)));
                ps.MoodBase = MoraleModel.Band(_c.MoraleMoodMin, _c.MoraleMoodMax, p.Morale, MoraleModel.Unit(MoraleModel.Salt(moraleSalt, 2)), 0.0);
                // SAKATLIKTAN DÖNÜŞ MAÇI (kulübün iyileşmeden sonraki ilk maçı — Player.BackFromInjury): enerji kaybı × InjuryReturnFatigue, maç sakatlığı riski × InjuryReturnRisk (oyuncu ve maç başına kura; aynı tuzdan)
                if (p.BackFromInjury)
                {
                    double Mul(double[] r, double u) { double v = Fitness.Between(r, u); return v > 0 ? v : 1.0; }
                    ps.Back = true; ps.BackTire = Mul(_c.InjuryReturnFatigue, MoraleModel.Unit(MoraleModel.Salt(moraleSalt, 3))); ps.BackRisk = Mul(_c.InjuryReturnRisk, MoraleModel.Unit(MoraleModel.Salt(moraleSalt, 4)));
                }
                ps.Mood = ps.MoodBase; ps.MoodW = 0.025 + 0.025 * (1 - comp); ps.Sens = 0.8 + 0.4 * (1 - comp); ps.MoodState = MoodStateOf(ps.Mood); ps.MoodLog = new List<(float, sbyte)>(8); ps.MoodLog.Add((0f, (sbyte)ps.MoodState));
                ps.AngerK = 0.6 + 0.8 * qa.Fm(Attr.Aggression) / 20.0; ps.MoodF = 1 + ps.Mood * ps.MoodW;   // gezme eğilimi: Flair + Work Rate (1 → 0,73, 20 → 1,3)   // topsuz koşu canlılığı: Work Rate 1 → 0,87, 20 → 1,15
                if (pitch && homes.TryGetValue(kv.Value, out var h)) { ps.HX = h.x; ps.HY = h.y; } else { ps.HX = 30; ps.HY = 34; }
                ps.X = Gx(index, ps.HX); ps.Y = Gy(index, ps.HY); ps.TX = ps.X; ps.TY = ps.Y;
                ts.All.Add(ps); if (!pitch) ts.Bench.Add(ps);
                _r.Players.Add(ps.Rec);
            }
            ApplyTraining(ts, input.Training);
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
            var D = t.D; if (p.Gk) return false; double dy = p.HY - 34;
            if (D.FocusSide != 0) return Math.Abs(dy) >= 10 && Math.Sign(dy) == Math.Sign(D.FocusSide);
            if (D.FocusWide > 0) return Math.Abs(dy) >= 14 || p.WideAtt;
            if (D.FocusWide < 0) return Math.Abs(dy) <= 10 && p.Row <= 2;
            return false;
        }

        /// <summary>KONTRA BAŞLAR MI (karar; GameConfig.MatchBreak*): top kazananın KENDİ YARI SAHASINDA, canlı oyunda (duran top değil, kaleci değil) kazanıldı ve rakip EKSİK YAKALANDI —
        /// topun kale tarafında (rakibin kendi kalesine doğru) en çok MatchBreakBehind + MatchBreakDial × (Counter − 0,5) × 2 rakip saha oyuncusu var: kontra talimatlı takım daha kalabalık savunmaya da çıkar
        /// (Counter-attack 0,85 → +0,7), şekli koruyan (Hold shape) daha seyrek. MatchBreakBehind 0: kapalı.</summary>
        private bool BreakTrigger(PS p)
        {
            if (_c.MatchBreakBehind <= 0) return false;
            double gx = Gx(p.Team, p.X); int def = 0;
            foreach (var o in _t[1 - p.Team].Pitch) if (!o.Gk && Gx(p.Team, o.X) > gx) def++;
            return def <= _c.MatchBreakBehind + _c.MatchBreakDial * (_t[p.Team].D.Counter - 0.5) * 2;
        }
        /// <summary>Ölçüm (kare tutulan maçta): başlayan kontraların anı ve takımı.</summary>
        public readonly List<(double t, int team)> Breaks = new List<(double, int)>();
        /// <summary>KONTRA SÜRÜYOR MU: başladığı sahiplik sürerken (top kaybedilince, ölü topta biter), en çok MatchBreakTime + 6 sn. Sürerken: hemen sürüş ve çabuk karar (Gain), önü açık sürücüye hız (hareket),
        /// ileri pasla geçilen rakibe dönüş süresi (PressBeaten), sayı durumuna göre bitirme (Decide).</summary>
        private bool BreakOn(int team) => _brkOn && _chain != null && _chain.Team == team && _tm - _brkAt <= _c.MatchBreakTime + 6;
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
        private bool IsCoverCb(PS p, int ti, List<PS> pitch, PS press1, PS press2, Dictionary<PS, PS> markOf, Dictionary<PS, (double x, double y)> antic, double bx, double by)
        {
            double vx = -bx, vy = 34 - by, vl2 = vx * vx + vy * vy; if (vl2 < 1) return false;
            PS best = null; double bd = double.MaxValue;
            foreach (var q in pitch)
            {
                if (q.Gk || q.Row != 4 || q.Col < 1 || q.Col > 3 || q == press1 || q == press2 || markOf.ContainsKey(q) || antic.ContainsKey(q) || _tm < q.BeatenUntil) continue;
                double qx = Gx(ti, q.X) - bx, qy = Gy(ti, q.Y) - by, tproj = Clamp((qx * vx + qy * vy) / vl2, 0, 1);
                double d = Dist(qx, qy, vx * tproj, vy * tproj);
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
        private double HomeFill => Math.Max(0, Math.Min(1, _t[0].In.Crowd));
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

        /// <summary>Anlık etkin bileşik: statik × aşinalık × enerji × keskinlik × moral × maç günü rastgelesi × form (son 5 maç × form yıldızı) × takım günü × ev sahibi.</summary>
        private double Eff(PS p, double comp)
        {
            var t = _t[p.Team];
            return comp * p.Fam * MatchRatings.EnergyFactor(p.Energy) * MatchRatings.SharpnessFactor(p.P.Sharpness) * p.MoraleF * p.Noise * p.Form * t.DayForm * t.Boost * t.Coord * t.ShEff * (1 - 0.04 * t.Missing) * p.MoodF;   // eksik adam: herkes daha çok alan kapatır, adam başına %4   // ruh hali (MoodF = (1 + Mood × MoodW) × (1 − 0,03 dalgınlık − 0,02 öfke): ±%2,5–5 en uçta); bağırış (Praise) takım çarpanı ShEff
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
                    {
                        // top oyuncunun önünde sürülür: 1,4 m (HeldBallDir: koşuyorsa koşu yönü, topu yeni aldıysa / duruyorsa hücum yönü) — daire 2 m çapında, top dairenin dışında görünür
                        var h = _b.Holder; HeldBallDir(h, out double vx, out double vy);
                        if (h.Throwing) { _b.X = Clamp(h.X, 0.2, L - 0.2); _b.Y = Clamp(h.Y, 0.2, W - 0.2); _b.Z = 0; break; }   // taç: top atıcının elinde, çizginin üstünde
                        _b.X = Clamp(h.X + vx * 1.4, 0.2, L - 0.2); _b.Y = Clamp(h.Y + vy * 1.4, 0.2, W - 0.2); _b.Z = 0;
                    }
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
            _b.X += _b.VX * dt; _b.Y += _b.VY * dt;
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
            if (sp > 0) { double ns = Math.Max(0, sp - (0.6 * tAir + _b.RollDecel * (dt - tAir)) * k2); _b.VX *= ns / sp; _b.VY *= ns / sp; }   // havada 0,6 m/s², yerde MatchBallRollDecel m/s² yavaşlar (× k²): top yuvarlanarak, yavaşlayarak durur
        }

        /// <summary>Ayaktaki topun yönü (birim vektör): kaleci her zaman sahaya dönük önünde (kurtarışta geri geri gelen kalecinin topu kale ağzına konuyordu), saha oyuncusu koşuyorsa koşu yönünde, duruyorsa hücum yönünde.
        /// Motor yeri budur; EKRAN ayaktaki topu dairenin o andaki hareket yönünün önünde, güçlü ayağın yanında çizer (MatchScene — yalnız görüntü; duran oyuncuda ve kalecide hücum yönü).
        /// Motorda topu hücum yönüne almak denendi: pas / hat hesapları top yerinden çıktığından her alış 1,4 m kazanç oluyor, şut 23,5 → 29, gol 2,8 → 3,9 / maç — vazgeçildi.</summary>
        private void HeldBallDir(PS h, out double ux, out double uy)
        {
            double vl = Math.Sqrt(h.VX * h.VX + h.VY * h.VY);
            if (h.Gk || vl < 0.5) { ux = h.Team == 0 ? 1 : -1; uy = 0; return; }
            ux = h.VX / vl; uy = h.VY / vl;
        }
        private void SyncBallPosition()
        {
            if (_b.State == BallState.Held && _b.Holder != null && _b.Holder.OnPitch)
            {
                var h = _b.Holder; HeldBallDir(h, out double ux, out double uy);
                if (h.Throwing) { _b.X = Clamp(h.X, 0.2, L - 0.2); _b.Y = Clamp(h.Y, 0.2, W - 0.2); _b.Z = 0; return; }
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
            _b.Z = _b.Throw ? ThrowApex() * DMath.Sin(u * Math.PI) : _b.Chip && _b.IsShot ? 4.5 * DMath.Pow(u, 1.3) : _b.Lofted || _b.Chip ? ApexZ() * DMath.Sin(u * Math.PI) : (_b.IsShot ? 0.6 : 0.3) * DMath.Sin(u * Math.PI);   // taç: elden alçak yay (1,6–3 m), ekranda havada görünür   // üstten kaçan şut yükselmeye devam eder (kale çizgisinde ~3,5 m: üstünden aşar)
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
                        _intercept = d.P.Id; FlightEnd(3, -1, dd);
                        Emit(MatchEventType.Interception, att.Index, lane: LaneOf(att.Index, _b.Y), phase: PhaseOf(att.Index, _b.X), player: _b.Passer?.P.Id ?? -1, other: d.P.Id, success: false, text: _chain != null && _chain.Highlight >= 1 ? $"Intercepted by {Surname(d.P.Name)}" : "");
                        if (body) DefenderWon(d, 0.35, (d.Team == 0 ? 1 : -1) * 2.5 + Gauss() * 2.0, Gauss() * 3.0, 1);   /* gövdeye çarpan top rastgele seker */
                        else { var sq = Squirt(); DefenderWon(d, Range(_c.MatchInterceptKeep, 0.55), sq.vx, sq.vy, 1); }   // uzanıp kesen çoğunlukla ayağına alır (MatchInterceptKeep); alamazsa top açığa seker
                        return;
                    }
                }
            }
            if (u < 1) return;
            // varış: alıcı yakındaysa kontrol; havadan topta en yakın rakiple hava düellosu
            var r = _b.Receiver; var oppNear = Nearest(1 - _b.LastTeam, _b.X, _b.Y, _b.Lofted ? 3.0 : 2.6);
            // ortada topa en yakın hücumcu topa gider (adres olarak seçilen kafacı değil): ceza sahasındaki kim yakınsa o atlar — eskiden adres 3,2 m'den uzaktaysa yanındaki arkadaşı dururken top savunmacıya kalıyordu (ortaların %60'ı düellosuz uzaklaştırılıyordu)
            if (_b.IsCross && _b.LastTeam >= 0) { var nr = Nearest(_b.LastTeam, _b.X, _b.Y, 4.0); if (nr != null && !nr.Gk && nr != _b.Passer && (r == null || Dist(nr.X, nr.Y, _b.X, _b.Y) < Dist(r.X, r.Y, _b.X, _b.Y))) r = nr; }
            // hava düellosu: ortada her zaman; havadan pasta yalnızca rakip topa alıcı kadar yakınsa (1 m pay) — top önce alıcının ayağına düşüyorsa düello değil kontrol
            // Bekleyen ofsayt: pas ofsayttaki alıcıya ulaştı (topa oynayacak — hava topuna çıkacak ya da kontrol edecek): düdük
            if (_offP != null && r == _offP && r.OnPitch && Dist(r.X, r.Y, _b.X, _b.Y) < 3.2) { if (LateRoll(r)) LateStart(); else { OffsideCall(); return; } }   // geç bayrakta oyun sürer (LateStart)
            bool shortThrow = _b.Throw && Dist(_b.FX0, _b.FY0, _b.FX1, _b.FY1) < _c.MatchThrowAerialFrom;   // kısa taç (15 m altı) ayağa / göğse gelir: hava düellosu değil kontrol; uzun taç ceza sahasına kafa topu
            // KALECİ HAVA TOPUNDA (karar): kendi ceza sahasına havadan inen topun (orta, korner, uzun top, uzun taç) MatchKeeperClaimReach m içindeki kaleci topa ELİYLE çıkar — saha oyuncusu gibi kafa düellosuna
            // girmez (KeeperClaim: tutar, yumruklar ya da ıskalar). Iskalarsa top öteki oyuncular arasında çözülür (kaleci düelloda sayılmaz) ve kale bir süre boştur (FlapUntil).
            if (_b.Lofted && !shortThrow && _b.LastTeam >= 0 && _c.MatchKeeperClaimReach > 0)
            {
                var gkD = _t[1 - _b.LastTeam].Gk;
                if (gkD != null && gkD.OnPitch && Gx(gkD.Team, _b.X) < 16.5 && Math.Abs(_b.Y - 34) < 20.16 && Dist(gkD.X, gkD.Y, _b.X, _b.Y) < _c.MatchKeeperClaimReach)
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
                    if (Rnd() < pw) { if (Diag) DbgIcpt[3]++; FlightEnd(3, Dist(r.X, r.Y, _b.X, _b.Y), Dist(oppNear.X, oppNear.Y, _b.X, _b.Y)); _intercept = oppNear.P.Id; _t[oppNear.Team].Stats.Interceptions++; Emit(MatchEventType.Interception, _b.LastTeam, lane: LaneOf(_b.LastTeam, _b.Y), phase: PhaseOf(_b.LastTeam, _b.X), player: _b.Passer?.P.Id ?? -1, other: oppNear.P.Id, success: false, text: _chain != null && _chain.Highlight >= 1 ? $"Intercepted by {Surname(oppNear.P.Name)}" : ""); DefenderWon(oppNear, Range(_c.MatchInterceptKeep, 0.5), Gauss() * 2.5, Gauss() * 2.5, 3); return; }
                }
                double ctrl = 0.995 * (od < 1.5 ? 0.65 : od < 3.0 ? 0.85 : 1.0) * (0.95 + 0.05 * r.Comp[(int)Comp.Carry] / 20.0) * (Gx(r.Team, r.X) > 84 && od < 3.0 ? 0.85 : 1.0) * (_b.Lofted && !_b.Chip && od < 4.0 ? 0.80 : 1.0) * (_b.Chip ? 0.70 + 0.15 * r.Comp[(int)Comp.Carry] / 20.0 : 1.0);
                if (!_b.IsCross && _b.Passer != null && _b.Passer.Team == r.Team) ctrl = Math.Min(1.0, ctrl * (1 - 0.10 * (_t[r.Team].D.Tempo - 0.5) * 2));
                ctrl = 1.0 - (1.0 - ctrl) * _t[r.Team].TrCtrlErr;   // antrenman (Technical): kontrol hatası ×(1 − %6 × t)   // tempo: sert ve erken gelen pas zor kontrol edilir (T 0,64: ×0,97), yavaş oyunda kontrol rahat (T 0,16: ×1,07, en çok 1) — "less / more control of the ball"   // baskı altında (ceza sahasında daha da) kontrol zor; havadan düşen top 4 m'de rakip varken daha da zor (ikinci top); aşırtmayı koşuda, sekerken almak ilk kontrol niteliğine bağlı (×0,70–0,85)
                if (Rnd() < ctrl) { FlightEnd(0, Dist(r.X, r.Y, _b.X, _b.Y), od); _t[_b.LastTeam].PassesOk++; if (Diag) DbgFootOk(); if (Diag) { if (_b.Rushed) DbgTempo[_b.LastTeam, 8]++; if (_b.Switch) DbgWidth[_b.LastTeam, 4]++; if (_b.Central) DbgWidth[_b.LastTeam, 9]++; } if (KeepFrames) PassLog.Add(((float)_tm, (byte)_b.LastTeam, true)); PressBeaten(); if (_b.IsCross && HeaderChance(r)) return; Gain(r, false); return; }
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

        /// <summary>Pas tamamlanınca pasçının dibindeki (3,5 m) presçiler geçilmiş sayılır: 1,2 sn dönüş süresi (yarı hız, müdahale yok). Pres kırılınca alan açılır.
        /// PRES KIRILDI (agresif savunmanın bedeli): savunan takım yüksek pres yapıyorsa (Press &gt; 0,5) ya da karşı pres penceresindeyse (CounterPress &gt; 0,5) ve en az MatchPressBreakPass m'lik ileri pas
        /// tamamlanınca topun gerisinde en az MatchPressBreakMen saha oyuncusu kaldıysa (en az ikisi bu pasla geçildi): hücum eden takımda geçiş yeniden başlar (CounterActive — MatchPressBreakTime sn × (0,5 + 0,5 × pay):
        /// ileri pas primi, sprintle koşu, hızlı karar) ve topun gerisinde kalan savunmacılar MatchPressBreakTurn × pay sn dönüş süresi alır (ileri koşarken yakalandılar). Pay = max(pres, pencerede karşı pres) düğmesinin 0,5'ten uzaklığı × 2.</summary>
        private void PressBeaten()
        {
            var h = _b.Passer; if (h == null || _b.FX1 == _b.FX0 && _b.FY1 == _b.FY0) return;
            double x0 = Gx(h.Team, _b.FX0), x1 = Gx(h.Team, _b.FX1), along = x1 - x0; if (along < 4) return;   // yalnızca ileri pas
            var def = _t[1 - h.Team];
            foreach (var d in def.Pitch) if (!d.Gk && Dist(d.X, d.Y, _b.FX0, _b.FY0) < 3.5 && Gx(h.Team, d.X) < x1 - 2) d.BeatenUntil = Math.Max(d.BeatenUntil, _tm + 1.2);
            // KONTRA — GEÇİLEN SAVUNMACI: kontradaki takımın en az MatchBreakPass m'lik ileri pası tamamlanınca o pasla geçilen rakipler (pasın başı ile sonu arasında kalanlar) MatchBreakTurn sn dönüş süresi alır — pres düğmesinden bağımsız
            if (_c.MatchBreakTurn > 0 && along >= _c.MatchBreakPass && BreakOn(h.Team))
                foreach (var d in def.Pitch) { if (d.Gk) continue; double dxb = Gx(h.Team, d.X); if (dxb < x1 - 2 && dxb > x0 - 2) d.BeatenUntil = Math.Max(d.BeatenUntil, _tm + _c.MatchBreakTurn); }
            if (_c.MatchPressBreakMen <= 0 || along < _c.MatchPressBreakPass) return;
            double aggr = Clamp((def.D.Press - 0.5) * 2, 0, 1);
            if (_tm - _turnoverAt < 2.0 + 4.0 * def.D.CounterPress) aggr = Math.Max(aggr, Clamp((def.D.CounterPress - 0.5) * 2, 0, 1));
            if (aggr <= 0) return;
            int passed = 0, behind = 0;
            foreach (var d in def.Pitch) { if (d.Gk) continue; double dx = Gx(h.Team, d.X); if (dx < x1 - 2) { behind++; if (dx > x0 - 2) passed++; } }
            if (behind < _c.MatchPressBreakMen || passed < 2) return;
            _pressBrokenAt = _tm; _pressBrokenTeam = h.Team; _pressBrokenFor = _c.MatchPressBreakTime * (0.5 + 0.5 * aggr); PressBreaks[h.Team]++;
            double turn = _c.MatchPressBreakTurn * aggr;
            if (turn > 0) foreach (var d in def.Pitch) if (!d.Gk && Gx(h.Team, d.X) < x1 - 2) d.BeatenUntil = Math.Max(d.BeatenUntil, _tm + turn);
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
        private double ThroughRun(double mx, double hi) => Math.Min(14 + _c.MatchHighLineRun * hi, 105 - 6 - mx);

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
            foreach (var p in _all) if (p.OnPitch && !(p.Gk && _tm < p.DownUntil)) { double d = Dist(p.X, p.Y, _b.X, _b.Y); if (d < nd) { second = near; sd = nd; nd = d; near = p; } else if (d < sd) { sd = d; second = p; } }   // yerdeki kaleci (az önce yumrukladı) topu alamaz — sektirdiği top aynı anda yine eline geçiyordu
            if (near != null && second != null && second.Team != near.Team && sd - nd < 0.6 && Rnd() < 0.5) near = second;
            if (near == null && _tm - _looseSince > 15.0) { double bd = 40; foreach (var p in _all) if (p.OnPitch) { double d = Dist(p.X, p.Y, _b.X, _b.Y); if (d < bd) { bd = d; near = p; } } }   // kilit güvenliği: 15 sn kimse alamadıysa en yakın alır (her iki takımın en yakını her uzaklıktan kovaladığından pratikte işlemez)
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
        private void PossessionChanged(int lostTeam)
        {
            _t[lostTeam].LostAt = _tm; _t[lostTeam].BlockVar = Clamp(Gauss() * 3.5, -7, 7);
            foreach (var p in _all) { p.PhaseDX = Clamp(Gauss() * 3.0, -6, 6); p.PhaseDY = Clamp(Gauss() * 2.5, -5, 5); p.RunErr = Math.Max(0, Gauss() * (2.2 - 1.2 * p.A.Fm(Attr.Anticipation) / 20.0)); }
        }

        private float _freeX = float.NaN, _freeY = float.NaN;   // bu adımda alınan sahipsiz topun alındığı andaki yeri (kareye yazılır, her karede sıfırlanır)
        private int _looseSrc; private void Loose(double x, double y, double vx, double vy, int lastTeam, double z = 0, double vz = 0, int src = 0) { if (_offP != null && lastTeam != _offP.Team) _offP = null; /* rakip dokundu: bekleyen ofsayt düşer */ _looseSrc = src; _looseSince = _tm; _b.RollDecel = Range(_c.MatchBallRollDecel, 3.0); _b.State = BallState.Loose; _b.Holder = null; _b.Receiver = null; _b.X = x; _b.Y = y; _b.Z = z; _b.VZ = vz * BallK; _b.VX = vx * BallK; _b.VY = vy * BallK;   /* hızlar çarpansız verilir, top hızı çarpanıyla (BallK) */ _b.LastTeam = lastTeam; _b.IsShot = false; _b.IsCross = false; }

        /// <summary>Oyuncu topu alır: sahiplik değişiyorsa yeni zincir.</summary>
        private void Gain(PS p, bool turnover)
        {
            // Bekleyen ofsayt: işaretli alıcı topu aldıysa düdük (top onun olmaz); başkası aldıysa ofsayt düşer (oyun sürer)
            if (_offP != null) { if (p == _offP && _tm <= _offUntil) { if (LateRoll(p)) LateStart(); else { OffsideCall(); return; } } else _offP = null; }
            if (_lateP != null && p.Team != _lateP.Team && !_offGoal) _lateP = null;   // geç bayrak sürerken rakip topu aldı: bayrak kalkmaz, oyun sürer
            // Kaleci CEZA SAHASI DIŞINDA topa ilk vardıysa (süpürücü çıkışı) eliyle alamaz: ayağıyla hemen uzaklaştırır. Arkadaşının ayağına verdiği pas bunun dışında (onu oynar).
            if (p.Gk && _restart == Restart.None && (Gx(p.Team, p.X) > 16.5 || Math.Abs(Gy(p.Team, p.Y) - 34) > 20.16)
                && !(_b.State == BallState.Flight && _b.Receiver == p && _b.Passer != null && _b.Passer.Team == p.Team)) { p.GkSweep = false; _r.KeeperSweepClears[p.Team]++; Clearance(p); return; }
            _gkKick = null;
            // Pası verenin kimliğini yalnızca gerçekten bu alıcıya gelen takım içi pasta hatırla.
            p.ReceivedFrom = _b.State == BallState.Flight && _b.Receiver == p && _b.Passer != null && _b.Passer.Team == p.Team
                ? _b.Passer.P.Id : -1;
            p.ReceivedAt = _tm; p.CarryM = 0; p.BeatN = 0; _passH = null; bool inStride = _runRecv == p; _runRecv = null; p.MustPass = false; p.Throwing = false; p.RunUntil = -1e9; p.RunOnUntil = -1e9; p.RoundedUntil = -1e9;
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
            p.NextDecision = _tm + (turnover ? 0.6 + Rnd() * 0.8 : 0.8 + Rnd() * 1.0) * tf * (1.12 - 0.25 * p.A.Fm(Attr.Decisions) / 20.0); p.Carrying = false; p.Committed = false;   // karar niteliği: iyi oyuncu daha çabuk (×0,87), zayıf daha geç (×1,1)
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
                if (p.ReceivedFrom < 0 && _restart == Restart.None)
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
                StartChain(p.Team); _turnoverAt = _tm; _pressBrokenTeam = -1;
                _brkOn = _brkLive = brkStart; _brkAt = _tm; _brkX0 = Gx(p.Team, p.X); if (brkStart && KeepFrames) Breaks.Add((_tm, p.Team));   // KONTRA başladı (BreakTrigger): kurallar BreakOn ile, sayılması BreakWatch ile
                _cntOwnHalf = Diag && live && Gx(p.Team, p.X) < 52.5; if (_cntOwnHalf) DbgCounter[p.Team, 0]++;   // kendi yarı sahasında canlı top kazanma: kontra fırsatı
            }
            _b.LastTeam = p.Team;
            double tx = Gx(p.Team, p.X);
            if (tx > 70 && _chain.Highlight < 1) { _chain.Highlight = 1; _t[p.Team].Stats.FinalThirdEntries++; if (_cntOwnHalf && _tm - _chain.StartSecond <= 12) DbgCounter[p.Team, 1]++; if (Diag) { DiagEntry(p.Team, tx); DbgLane[p.Team, (int)LaneOf(p.Team, p.Y)]++; } }
        }

        private void StartChain(int team)
        {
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
            if (kind == Restart.KickOff) { _lateP = null; _offGoal = false; _offGoalAt = -1; }
            double fx = _b.X, fy = _b.Y; _offP = null;   // top öldü: bekleyen ofsayt düşer
            _b.State = BallState.Dead; _b.Holder = null; _b.Receiver = null; _b.Z = 0; _b.VX = _b.VY = 0; _b.IsShot = false; _b.IsCross = false;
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
                    p.Sprint = false; p.Chase = true; p.Sway = false; p.Pressing = false; p.CoverMode = false; p.Carrying = false;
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

        /// <summary>Etkin zaman geçirme (0 … 1): talimat düğmesi (More often 1, Never en çok 0,5 — hiç oyalanmaz, Standard mentaliteye göre 0,34–0,66); maç durumu Standard ve Never'da sayılır — 75. dakikadan sonra
        /// gerideyken Standard en çok 0,3, Never 0 (olabildiğince acele — eski Less often; yapay zekânın "her şey ileri" paketi), öndeyken Standard en az 0,75 (saati öldürür), Never öndeyken de zaman geçirmez (0,5'i aşmaz: geciktirme kartı da görmez).</summary>
        private double Tw(int ti)
        {
            var t = _t[ti]; double tw = t.D.TimeWaste;
            int lvl = t.In.Tactic?.Get(Instruction.TimeWasting) ?? 0;
            if (t.In.Tactic != null && lvl <= 0 && _tm >= 75 * 60)
            {
                int diff = ti == 0 ? _r.HomeGoals - _r.AwayGoals : _r.AwayGoals - _r.HomeGoals;
                if (diff > 0 && lvl == 0) tw = Math.Max(tw, 0.75); else if (diff < 0) tw = lvl < 0 ? 0.0 : Math.Min(tw, 0.3);
            }
            if (t.Coast && lvl == 0) tw = Math.Max(tw, _c.MatchCoastTimeWaste);   // farkta vites düşürme: saati öldürür (Never'da oyalanmaz)
            return tw;
        }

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
            _b.X = _restartX; _b.Y = _restartY; _b.State = BallState.Held; _b.Holder = taker; _b.LastTeam = _restartTeam; _deadPath.Clear();
            switch (kind)
            {
                case Restart.KickOff:
                {
                    var m = t.Pitch.Where(p => p != taker && !p.Gk).OrderBy(p => Dist(p, taker)).FirstOrDefault();
                    if (m != null) Pass(taker, m, false); else taker.NextDecision = _tm;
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
                if (!inPoss && !dead)
                {
                    // pres: kendi yarı sahamızda tetik 14–28 m (Press), top kaybedildikten hemen sonra (geçiş) 6 × pres m daha. RAKİP yarı sahasında (55 m'den uzakta) pres seçicidir: tetik 6 + 14 × pres m
                    // (düşük pres 6–10 m: orta sahada blok kurar, forvet kurup atak başlatan stopere boşuna koşmaz; yüksek pres 18–20 m) — topu yeni alana (1 sn) ve taç kenarındakine +5 / +4 m (pres tetikleyicileri)
                    bool oppHalf = bx > 55;
                    bool cpWindow = _tm - _turnoverAt < 2.0 + 4.0 * D.CounterPress;   // karşı pres penceresi: top kaybından sonraki 2 / 4 / 6 sn
                    double widthCp = cpWindow ? (0.5 - D.Width) * 20 : 0;   // dar hücum şekli top kaybında daha iyi karşı pres yeri: tetik + (0,5 − W) × 20 m (Very narrow +5,8 m, Very wide −3,8 m; iki yarı sahada da)
                    double cpk = cpWindow ? (D.CounterPress - 0.5) * 2 : 0;   // karşı pres payı pencerede: −1 (Regroup) … +1 (Gegenpress + Counter-press)
                    // karşı pres yeterli adam ister ("requires enough nearby players"): topa MatchCpNearbyRange m içinde MatchCpNearby saha oyuncusu yoksa karşı pres payı ve ikinci presçi düşer, takım şekle döner
                    int nearCp = 0; if (cpWindow && _c.MatchCpNearby > 0) foreach (var q in pitch) if (!q.Gk && Dist(q.X, q.Y, _b.X, _b.Y) < _c.MatchCpNearbyRange) nearCp++;
                    bool cpReady = _c.MatchCpNearby <= 0 || nearCp >= _c.MatchCpNearby;
                    if (!cpReady && cpk > 0) cpk = 0;
                    if (cpk > 0 && _c.MatchTireCp > 0) { double tt = 0; int nn = 0; foreach (var q in pitch) if (!q.Gk) { tt += Tire(q); nn++; } if (nn > 0) cpk *= Math.Max(0, 1 - _c.MatchTireCp * tt / nn); }   // yorgun takım karşı pres yapamaz: pay × (1 − MatchTireCp × saha oyuncularının ortalama yorgunluğu)
                    double trigger = (oppHalf
                        ? 3 + 12 * D.Press + (holder != null && _tm - holder.ReceivedAt < 1.0 ? (D.Press >= 0.5 ? 5 : 2) : 0) + (Math.Abs(by - 34) > 24 ? 3 : 0) + _c.MatchCpTrigger * cpk   // rakip yarı sahasında seçici: düşük presli takım 7–12 m (blok kurar, rakibin kurulumuna basmaz), yüksek presli 15–21 m; karşı pres penceresinde ± 8 m (topu kaybettiği yerde geri ister / şekle döner)
                        : 14 + 14 * D.Press + (cpWindow ? 6 * D.Press * 2 * D.CounterPress : 0) + _c.MatchLineTrigger * (D.Line - 0.5) * 2) + widthCp;   // karşı pres talimatı: top kaybından sonraki 2 / 4 / 6 sn'de tetik +0 / +6P / +12P; savunma hattı: yüksek hat kendi yarıda daha uzaktan basar (Much higher +4 m, Much lower −4 m — blok sıkı, rakip arada alan bulamaz)
                    // havadan pasta ilk presçi varış noktasına gider (hava topunu karşılar), yerden pasta topa
                    bool air = _b.State == BallState.Flight && !_b.IsShot && _b.Lofted;
                    double px = air ? _b.FX1 : _b.X, py = air ? _b.FY1 : _b.Y;
                    // topla koşana (3 m/s+) karşı presçi topun 0,5 sn sonraki yerine göre seçilir: önündeki savunmacı presçi olur, arkadan aynı hızla gelen kovalayan ikinci presçiye / şekle düşer (örtme açısına koşar) — sürücünün peşinde 3 sn koşan kimse kalmaz
                    // öngörü hıza göre uzar: 3 m/s'de 0,5 sn, 5 m/s'de 1,3 sn (6,5 m) — hatta doğru koşan sürücünün önündeki stoper, arkasından 3 m'de kovalayan forvetten önce presçi olur ve hatla geri kaçmak yerine çıkar
                    double hs0 = 0;
                    if (!air && holder != null && _b.State == BallState.Held) { hs0 = Math.Sqrt(holder.SVX * holder.SVX + holder.SVY * holder.SVY); if (hs0 > 3.0) { double ld = Math.Min(1.4, 0.5 + (hs0 - 3.0) * 0.4); px = _b.X + holder.SVX * ld; py = _b.Y + holder.SVY * ld; } }
                    // stoper (satır 4 orta yerler) hattan çıkıp uzaktaki topa basmaz: top 25 m'den uzakta ve sürücü hatta doğru koşmuyorsa (3 m/s altı) presçi sıralamasında 6 m ceza — orta saha basar, stoper forvetin yanında kalır
                    // (Fener–Como: van Dijk 15 m öne çıkıp Paz'a bastı, Morata bıraktığı boşluğa koştu, kanat değişimi + ara pas → bire bir)
                    double CbPen(PS q) => q.Row == 4 && q.Col >= 1 && q.Col <= 3 && bx > 25 && hs0 <= 3.0 ? 6.0 : 0.0;
                    var byDist = t.ByDist; byDist.Clear(); var bdKey = t.KeyBuf; bdKey.Clear();
                    foreach (var p in pitch) if (!p.Gk && _tm >= p.BeatenUntil + 1.0) { byDist.Add(p); bdKey.Add(Dist(p.X, p.Y, px, py) + CbPen(p)); }
                    SortByKey(byDist, bdKey);   // geçilen oyuncu (ikili mücadeleyi kaybeden) 2 sn presçi olmaz: peşinden koşmaz, yerine / örtmeye döner — başkası basar
                    // yapışkan presçi: önceki adımın presçisi sahada ve tetik içindeyse, en yakın oyuncu ondan 2,5 m'den fazla yakın olmadıkça o kalır (kovalama el değiştirmez: yavaşlama, yön değiştirme yok)
                    var prevP = t.Press1;
                    if (prevP != null && prevP.OnPitch && !prevP.Gk && _tm >= prevP.BeatenUntil + 1.0 && byDist.Count > 0 && Dist(prevP.X, prevP.Y, px, py) <= trigger && Dist(prevP.X, prevP.Y, px, py) <= Dist(byDist[0].X, byDist[0].Y, px, py) + (prevP.CoverMode ? 0.0 : 2.5)) press1 = prevP;   // yetişemeyen (örtmeye düşmüş) presçi yapışkan değil: öndeki savunmacı daha yakınsa hemen o alır
                    else if (byDist.Count > 0) press1 = byDist[0];
                    if (press1 != null && press1 != prevP) press1.JockeyMix = -1;   // yeni presçi: iç omuz / jokey noktası karışımı yerine göre kurulur (kale tarafındaysa doğrudan jokey noktası)
                    bool cp2 = cpWindow && D.CounterPress >= 0.6 && cpReady;   // karşı pres: pencerede ikinci presçi her zaman gelir (yeterli adam varsa), menzili 15 + 5 × karşı pres payı m (Gegenpress 20 m) — topu kazanan ilk pasını iki adam üstündeyken verir
                    foreach (var p in byDist) { if (p == press1) continue; if ((cp2 || (oppHalf ? D.Press >= 0.6 : D.Press >= 0.4 || bx < 30)) && Dist(p.X, p.Y, px, py) <= (15 + (cp2 ? _c.MatchCpPress2 * cpk : 0)) * (1 - _c.MatchTirePress * Tire(p))) press2 = p; break; }   // kendi üçlüğümüzde ikinci presçi her zaman (ceza sahası savunması), rakip yarı sahasında yalnız pres ≥ 0,6; 15 m'den uzaktan ikinci presçi gelmez (şekli tutar); yorgun ikinci presçi 9 m'den
                    if (cp2 && cpk > 0 && _c.MatchCpPress3 > 0 && press2 != null) foreach (var p in byDist) { if (p == press1 || p == press2) continue; if (Dist(p.X, p.Y, px, py) <= _c.MatchCpPress3 * (1 - _c.MatchTirePress * Tire(p))) press3 = p; break; }   // KARŞI PRES — ÜÇÜNCÜ PRESÇİ: pencerede, karşı pres payı varken topa MatchCpPress3 m içindeki üçüncü en yakın oyuncu da gelir (topu kazananın üç yanı kapanır; yorgun oyuncu daha yakından)
                    if (press1 != null && Dist(press1.X, press1.Y, px, py) > trigger * (1 - _c.MatchTirePress * Tire(press1))) { press1 = null; press2 = null; press3 = null; }   // yorgun presçi uzaktan koşmaz: tetik × (1 − MatchTirePress × yorgunluk) (0,6: 50 enerjide ×0,75, 35'te ×0,57) — maç sonunda pres gevşer, taze giren oyuncu basar
                    if (holder != null && holder.Gk && holder.ReceivedFrom < 0) { press1 = null; press2 = null; press3 = null; }   // kaleci topu elinde tutuyor: basılmaz (boşuna koşu yok), takım şekline döner
                    t.Regrouping = oppHalf && _tm - _turnoverAt < 2.0 && D.CounterPress < 0.5;   // "regroup": top kaybından sonraki 2 sn rakip yarı sahasında ilk presçi yalnız yavaşlatır (jokey, müdahale yok — "slow down the ball-carrier"), ikinci presçi gelmez, şekil kurulur
                    if (t.Regrouping) { press2 = null; press3 = null; }
                    t.Press1 = press1;
                }
                // Pas okuma (savunmada, yerden pas havadayken): pas çizgisinin kalan parçasına 7 m içinde olan en yakın iki savunmacı çizgiye koşar (kesmeye gider) — kesme görünür olur
                var antic = t.Antic; antic.Clear();
                if (!inPoss && !dead && _b.State == BallState.Flight && !_b.Lofted && !_b.Chip && !_b.IsShot)
                {
                    double ex1 = Gx(ti, _b.FX1), ey1 = Gy(ti, _b.FY1), sx0 = bx, sy0 = by, svx = ex1 - sx0, svy = ey1 - sy0, sl2 = svx * svx + svy * svy;
                    if (sl2 > 144)   /* 12 m'den uzun paslarda */
                    {   // pas çizgisine 7 m içinde, yetişebilecek (4 m/s, topun oraya varış süresi) en yakın iki savunmacı — uzaklığa göre kararlı sıralama
                        var cand = t.AnticCand; cand.Clear(); var ck = t.KeyBuf; ck.Clear();
                        foreach (var q in pitch)
                        {
                            if (q.Gk || q == press1 || _tm < q.BeatenUntil || _b.Rolled.Contains(q)) continue;
                            double qx = Gx(ti, q.X), qy = Gy(ti, q.Y); double tt = Clamp(((qx - sx0) * svx + (qy - sy0) * svy) / sl2, 0.05, 0.95); double cx = sx0 + svx * tt, cy = sy0 + svy * tt, d = Dist(qx, qy, cx, cy);
                            if (d < 7 && d < 1.0 + 4.0 * (tt * Math.Sqrt(sl2) / (15.0 * BallK) * (1 + ReadK) + 0.3) && (_b.Receiver == null || Dist(q, _b.Receiver) > 3.5)) { cand.Add((q, cx, cy)); ck.Add(d); }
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
                // Destek üçgeni: geride emniyet, ileride bağlantı, yanda çıkış. Diğerleri dizilişi tutar.
                var support = inPoss && holder != null ? SupportRoles(t, holder, pitch) : NoSupport;
                var supportTargets = t.SupportTargets; supportTargets.Clear();
                var runners = t.Runners; runners.Clear();
                bool counterNow = inPoss && CounterActive(ti);   // geçiş sürüyor (kontra): koşucular sprintle
                if (inPoss && holder != null && bx > (counterNow ? 15 : 28) && bx < 82 && !holder.Gk && (counterNow || Nearest(1 - ti, holder.X, holder.Y, 3.0) == null))   // geçişte koşucular daha geriden ve topu tutan baskıdayken de çıkar (kontra: ileri oyuncular hemen hatta)
                {   // kanat hücumcusu (kanat orta sahası, tek kanat adamı bek) da hattın arkasına koşar
                    var rc = t.RunCand; rc.Clear(); var rk = t.KeyBuf; rk.Clear();
                    foreach (var p in pitch) if (p != holder && !p.Gk && (p.Row <= 1 || p.WideAtt) && !support.ContainsKey(p)) { rc.Add(p); rk.Add(Math.Abs(Gx(ti, p.X) - oppLine) + ((p.Row == 0) == (_chainNo % 3 == 0) ? 0 : 3) + Math.Abs(p.HY - by) * 0.15 + 8 * Tire(p)); }   // koşucu önceliği sahiplik numarasıyla dönüşümlü: üç sahiplikten birinde forvet, ikisinde hücum ortası / kanat hattın arkasına koşar (eskiden hep forvet: goller ona yığılıyordu)   // yorgun forvet koşucu sırasında geriye düşer (8 m'lik ceza): hattın arkasına taze adam koşar
                    SortByKey(rc, rk);
                    int nRun = counterNow ? (D.Counter >= 0.6 ? 2 : D.Counter <= 0.3 ? 0 : 1) : (D.Forward >= 0.5 ? 2 : 1);   // geçişte koşucu sayısı geçiş düğmesinden: Counter-attack (C ≥ 0,6) iki koşucu hatta, Hold shape (C ≤ 0,3) hiç (şekil korunur); yerleşik hücumda ileri düğmesinden
                    if (BreakOn(ti)) nRun = Math.Max(nRun, (int)_c.MatchBreakRunners);   // KONTRA: en az MatchBreakRunners koşucu hatta (şekli koruyan takım da — kontra başladıysa çıkılır)
                    if (D.Reception >= 0.75) nRun = Math.Min(3, nRun + 1);   // pas alımı: Pass into space bir koşucu daha (en çok 3) — "make runs into space"; Pass to feet koşucuya dokunmaz (ara pas payı düşer, koşucu da eksilince pozisyon üretimi çöküyordu)
                    for (int k = 0; k < rc.Count && k < nRun; k++) { var p = rc[k]; if (runners.Count == 0 || Math.Abs(runners[0].HY - p.HY) > 8) runners.Add(p); }   // ikinci koşucu ayrı koridordan (aynı hizadaki forvet + hücum ortası yan yana hatta yapışmaz; ikincisi dizilişini tutar)
                }
                double bxAttAhead = Math.Max(bx, Gx(ti, _b.X + bvx * 1.2));   // hücumda blok topun 1,2 sn sonraki yerine göre çıkar (öngörü: ileri pas havadayken herkes yürümeye başlar, top varınca blok 10 m geride kalmaz)
                double wantedShift = kickOff || celeb ? 0 : inPoss ? Clamp((bxAttAhead - 36) * (0.62 + 0.25 * D.Forward), -7, 46)   /* hücumda blok topu izler (0,62–0,87): top 75 m'deyken stoper ≈ 50, orta saha ≈ 65 m — daha sıkı izleme (0,75–0,95) atağı sürdürülebilir kılıp şut sayısını 27'den 38'e çıkarıyordu */   // hücumda blok en çok 7 m geri: top kendi ceza sahasında kazanılınca defans hattı 10 m'de kurulur (kale çizgisine / köşeye çökülmez), bekler önde açılır
                    : Clamp(Clamp(bxAhead - (22 - 8 * D.Press) + (D.Line - 0.5) * _c.MatchLineShift + _c.MatchReceptionSqueeze * (0.5 - opp.D.Reception) * 2 + _c.MatchLongShotSit * (opp.D.LongShot - 0.5) * 2 - (D.CounterPress < 0.5 && _tm - t.LostAt < 4.0 ? _c.MatchRegroupDrop * (0.5 - D.CounterPress) * 2 : 0), 9, 50 + (D.Line - 0.5) * _c.MatchLineCap + t.BlockVar) - 17, -24, 36);   // rakibin uzaktan şut talimatı: Encourage'a karşı blok 1 m yukarı (şutçuyu kapatır), Discourage'a karşı 1 m derin ("allows other team to sit deeper")   // rakibin pas alımına göre blok ±3 m (ayağa oynayana karşı sıkışır)   // savunma hattı talimatı: blok (Line − 0,5) × MatchLineShift m (19: ±7,6), üst sınırı (Line − 0,5) × MatchLineCap m (10: ±4) kayar   // savunma bloğu topla yükselir: savunma hattı topun 14–22 m gerisinde (Press yüksekse yakın), kale çizgisine 9 m'den çok yaklaşmaz — top 20 m'deyken altıpasa çökülmez, alan savunulur (önde kalan boş adam alınır); en ileri orta çizgi
                double wantedSide = kickOff ? 0 : (by - 34) * (inPoss ? 0.15 : 0.45) + (inPoss && bx > 35 ? _c.MatchFocusLean * D.FocusSide : 0);   // hücum odağı bir kanattaysa (Left / Right wing) takım top orta / son üçlükteyken o yana MatchFocusLean m kayar   // savunmada blok topa doğru kayar (topun yanal sapmasının %45'i): kanattaki topa karşı yakın taraf kalabalık, uzak taraf daralır
                t.ShapeShift += Clamp((wantedShift - t.ShapeShift) * 0.5, -4, 4);   // blok merkezi adımda en fazla 4 m (8 m/sn) kayar: hızlı ileri toplarda savunma geri koşar, ışınlanmaz
                t.BallXS = kickOff || dead ? bx : t.BallXS + Clamp(((inPoss ? bxAttAhead : bx) - t.BallXS) * 0.5, -3.5, 3.5);   // hücumda öngörülü (topun 1,2 sn sonraki yeri): bek pas havadayken koşmaya başlar
                t.ShapeSide += Clamp((wantedSide - t.ShapeSide) * 0.35, -1, 1);
                // Tehdit kapatma (savunmada, top kendi yarı sahamızda): topa sahip olmayan taraf boştaki adama pas atılmasını engelleyecek yerde durur.
                // Tehdit = topa 32 m içinde, kalemize 50 m içinde, topun 6 m gerisinden ileride (kaleye daha yakın) rakip (topu tutan hariç). Son 28 m'de her tehdit, daha uzakta yalnızca BOŞ olan
                // (2,5 m'sinde savunmacı yok) tehdit adam alınır. Eşleme küresel ve yapışkan: önce önceki adımın çiftleri (adam hâlâ tehditse ve savunmacı ondan 1,3 × erime uzaklığında) korunur,
                // kalan tehditler tehlike sırasıyla (kaleye yakın, topa yakın) en yakın boş savunmacıya bağlanır; her savunmacının erişimi Marking niteliğine göre 8–18 m (× defans 1,1, orta 1,0, ileri oyuncu 0,75):
                // zayıf markajcı uzaktaki adamı görmez (mükemmel savunma yok). En çok 5 adam alınır; presçiler ve pas okuyanlar almaz.
                var marked = t.Marked; marked.Clear();
                var markOf = t.MarksNext; markOf.Clear();   // çift tampon: önceki adımın eşlemesi t.Marks'ta okunur
                // Karşı pres markajı: pencerede (2 + 4 CounterPress sn) karşı presli takım (CounterPress ≥ 0,6) rakip yarı sahasında topun MatchCpMarkRange m içindeki çıkış adreslerini de alır (forvetler dâhil, 14 m erişim):
                // presçiler topa, ötekiler ilk pasın adreslerine — topu kazanan iki adam üstünde, pas hatları kapalıyken oynar (gegenpressing); pencere kapanınca şekle dönülür
                bool cpMark = !inPoss && !dead && D.CounterPress >= 0.6 && bx > 45 && _tm - _turnoverAt < 2.0 + 4.0 * D.CounterPress;
                if (!inPoss && !dead && (bx < 80 || cpMark))
                {
                    double Tether(PS p) => (8 + 10 * p.A.Fm(Attr.Marking) / 20.0) * (p.Row >= 3 ? 1.1 : p.Row == 2 ? 1.0 : 0.75) * (0.8 + 0.4 * D.Mark);   // markaj talimatı: menzil ×0,84 (bölge) … ×1,16 (adam adama)
                    double StarReach(PS o) => 1 + _c.MatchStarMarkReach * Math.Min(5, o.Rec.Shots);   // tehlikeli adam (maçta çok şut atan) daha uzaktan alınır: şut başına +MatchStarMarkReach (en çok 5 şut)
                    bool InBoxT(PS o) => Gx(ti, o.X) < 18 && Math.Abs(Gy(ti, o.Y) - 34) < 20;   // ceza sahasındaki tehdit: defans erişimi ×1,5 (alan savunması: kim yakınsa alır)
                    bool CpOutlet(PS o) => cpMark && Dist(o.X, o.Y, _b.X, _b.Y) < _c.MatchCpMarkRange;   // karşı pres penceresinde topun yakınındaki çıkış adresi
                    bool CanMark(PS p) => !p.Gk && p != press1 && p != press2 && p != press3 && !antic.ContainsKey(p) && (cpMark || !(p.Row == 0 && D.Press >= 0.4));   // forvet yalnız düşük preste adam alır (karşı preste alır)
                    var threats = t.Threats; threats.Clear();
                    foreach (var o in opp.Pitch)
                    {
                        if (o.Gk || o == holder) continue;
                        double gxo = Gx(ti, o.X), dBall = Dist(o.X, o.Y, _b.X, _b.Y);
                        bool outlet = CpOutlet(o);
                        bool longTarget = o.Row <= 1 && gxo < 45;   // ileri oyuncu kalemize 45 m içindeyse topa uzak da olsa tehdit: uzun topun adresi — stoper üstünde durur, top ayağına "pat diye" oturmaz
                        if (!outlet && (gxo >= 50 || dBall >= 32 && !longTarget || gxo >= bx + 6 && gxo >= 30)) continue;   // topun 6 m gerisinden ileride; son 30 m'de topun gerisindeki de (kesme pası adresi)
                        if (gxo > 28) { bool covered = false; foreach (var q in pitch) if (!q.Gk && q != press1 && Dist(q, o) < 2.5) { covered = true; break; } if (covered) continue; }
                        threats.Add(((outlet ? dBall - 20 : gxo + 0.5 * dBall) - _c.MatchStarMarkPri * Math.Min(5, o.Rec.Shots), o));   // karşı preste topa en yakın çıkış adresi önce; maçta çok şut atan (tehlikeli adam) öncelikle alınır (şut başına MatchStarMarkPri m, en çok 5 şut)
                    }
                    var threatSet = t.ThreatSet; threatSet.Clear(); foreach (var z in threats) threatSet.Add(z.o);
                    // yapışkan: önceki çiftler
                    foreach (var kv in t.Marks)
                    {
                        var p = kv.Key; var o = kv.Value;
                        if (!p.OnPitch || !o.OnPitch || !threatSet.Contains(o) || !CanMark(p) || markOf.ContainsKey(p) || marked.Contains(o)) continue;
                        if (Dist(p, o) > Math.Max(CpOutlet(o) ? 14 : 0, Tether(p)) * 1.3 * (InBoxT(o) && p.Row >= 3 ? 1.5 : 1.0) * (InFocus(opp, o) ? 1 + _c.MatchFocusMark : 1.0) * StarReach(o)) continue;
                        markOf[p] = o; marked.Add(o);
                    }
                    var thSorted = t.ThreatsSorted; thSorted.Clear(); thSorted.AddRange(threats); var tk = t.KeyBuf; tk.Clear(); foreach (var z in thSorted) tk.Add(z.pri);
                    SortByKey(thSorted, tk);   // tehlike sırası (kararlı: eşitlerde giriş sırası)
                    foreach (var th in thSorted)
                    {
                        if (markOf.Count >= (int)Math.Round(4 + 2 * D.Mark)) break;   // markaj talimatı: aynı anda adam alan sayısı Zonal 4 · Looser 5 · Normal 5 · Tighter 5 · Man-to-man 6 (bölge savunması az adam alır, şekli tutar; adam adama bir fazla adam üstünde — 7 denendi: blok dağılıyor, büyük pozisyon +%30)
                        var o = th.o; if (marked.Contains(o)) continue;
                        PS best = null; double bd = 99;
                        double reach0 = CpOutlet(o) ? 14 : 0;   // karşı pres adresi: 14 m erişim (forvetin kısa menzili bağlamaz)
                        double focusReach = InFocus(opp, o) ? 1 + _c.MatchFocusMark : 1.0;   // rakibin hücum odağı alanındaki adam daha erken alınır (öngörülebilir hücum: savunma o bölgeyi okur)
                        double starReach = StarReach(o);
                        foreach (var p in pitch) { if (!CanMark(p) || markOf.ContainsKey(p)) continue; double d = Dist(p, o); if (d < Math.Max(reach0, Tether(p)) * (InBoxT(o) && p.Row >= 3 ? 1.5 : 1.0) * focusReach * starReach && d < bd) { bd = d; best = p; } }
                        if (best != null) { markOf[best] = o; marked.Add(o); }
                    }
                    // Üçüncü adam kuralı: ilk presçi topu tutanın üstündeyse (4 m içinde) ikinci presçi de topa koşmaz — yakındaki BOŞ rakibi (pas seçeneğini, 18 m içinde, kendisine 12 m) alır, pas hattını keser;
                    // yakında boş adam yoksa o da gelir, rakip sıkıştırılır (iki kişi zaten peşindeyken üçüncünün de topa koşması boş adam bırakıyordu)
                    if (press2 != null && press1 != null && holder != null && Dist(press1, holder) < 4.0 && !markOf.ContainsKey(press2))
                    {
                        PS bestO = null; double bdO = 99;
                        foreach (var o in opp.Pitch)
                        {
                            if (o.Gk || o == holder || marked.Contains(o)) continue;
                            double dho = Dist(o, holder), dpo = Dist(press2, o); if (dho > 18 || dpo > 12) continue;
                            bool covered = false; foreach (var q in pitch) if (!q.Gk && q != press2 && Dist(q, o) < 3.0) { covered = true; break; }
                            if (covered) continue;
                            if (dpo < bdO) { bdO = dpo; bestO = o; }
                        }
                        if (bestO != null) { markOf[press2] = bestO; marked.Add(bestO); press2 = null; }
                    }
                    t.MarksNext = t.Marks; t.Marks = markOf;   // yer değiştir: bu adımın eşlemesi önceki olur
                }
                else t.Marks.Clear();
                // orta havadayken: adres dışındaki en yakın hücumcu da topun ineceği yere koşar (12 m içinde, yetişebilecekse) — ceza sahasındaki ikinci adam topa atlar, orta savunmacıya düellosuz kalmaz
                PS crossMate = null;
                if (inPoss && _b.State == BallState.Flight && _b.IsCross && _b.Receiver != null)
                {
                    double ex1 = _b.FX1, ey1 = _b.FY1, tRem = Math.Max(0, _b.FT1 - _tm), bd = 12;
                    foreach (var q in pitch) { if (q.Gk || q == _b.Receiver || q == _b.Passer) continue; double d = Dist(q.X, q.Y, ex1, ey1); if (d < bd && d < 7.0 * (tRem + 0.6)) { bd = d; crossMate = q; } }
                }
                foreach (var p in pitch)
                {
                    double tx, ty; p.Sway = false; p.Pressing = false;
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
                        tx = 1.5 + _c.MatchKeeperUpfield * Clamp((bx - _c.MatchKeeperUpfieldFrom) / Math.Max(1.0, _c.MatchKeeperUpfieldSpan), 0, 1); ty = 34 + Clamp((by - 34) * 0.40, -sideMax, sideMax);   // derinlik: top kaleye 45 m içindeyken çizgide (1,5 m), uzaklaştıkça öne çıkar (karşı kale çizgisinde 1,5 + MatchKeeperUpfield m) — arkaya atılan uzun topa yetişebilsin
                        if (p == holder) { Target(p, ti, Gx(ti, p.TX), Gy(ti, p.TY), 0); p.Sprint = false; continue; }
                        // kale vuruşu: vurucu kaleci topun konduğu yere (0,8 m gerisine) gider — öbür kaleci kuralları kale vuruşunda onu kale çizgisinde tutuyor, vuruş her seferinde 5 sn'lik üst sınırı bekliyordu
                        if (dead && _restart == Restart.GoalKick && ti == _restartTeam && p == _taker)
                        {
                            double kx = Gx(ti, _restartX) - 0.8, ky = Gy(ti, _restartY);
                            Target(p, ti, kx, ky, 0); p.Sprint = Dist(Gx(ti, p.X), Gy(ti, p.Y), kx, ky) > 8; continue;
                        }
                        // açı kapatma: rakip topla ceza sahası civarındaysa (20 m, orta koridor) kaleci top–kale ortası doğrusunda öne çıkar — 1,2 + 0,30 × topun uzaklığı (12 m'de 4,8 m, 6 m'de 3 m; en çok 6,5) — çizgide beklemez, şutu yakından karşılar
                        if (holder != null && holder.Team != ti && !inPoss && bx < 20 && Math.Abs(by - 34) < 16) { double outD = Clamp(1.2 + 0.30 * bx, 1.5, 6.5); tx = outD; ty = 34 + Clamp((by - 34) * (bx > 0.5 ? outD / bx : 0), -sideMax, sideMax); p.Sprint = bx < 12; }   // çizgi dibindeki topa da direğin dışına çıkmaz (yakın direk)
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
                        var oppL = Nearest(1 - ti, Gx(ti, lx), Gy(ti, ly), 99); double oppDl = oppL == null ? 99 : Dist(oppL.X, oppL.Y, Gx(ti, lx), Gy(ti, ly));
                        if (_b.State == BallState.Flight && _b.Receiver != null && _b.Receiver.Team != ti) oppDl = Math.Min(oppDl, Dist(_b.Receiver.X, _b.Receiver.Y, Gx(ti, lx), Gy(ti, ly)));
                        double tBall = _b.State == BallState.Flight ? Math.Max(0, _b.FT1 - _tm) : 0;
                        // ARKADAŞI ÖNCE VARACAKSA ÇIKMAZ (karar: kaleci yanında savunmacısı varken topa boşuna çıkmaz): topun ineceği / durduğu yere en yakın saha oyuncusu arkadaşı (uzaklık / 7 m/sn) kaleciden
                        // (uzaklık / 6,5 m/sn + 0,3 sn) önce varacaksa kaleci yerinde kalır — top o arkadaşınındır. Top dibine (3 m) düşüyorsa ya da pas kendisine geliyorsa alır.
                        var mateL = NearestOutfield(ti, Gx(ti, lx), Gy(ti, ly), 99);
                        bool mateFirst = mateL != null && !(_b.State == BallState.Flight && _b.Receiver == p) && Dist(mateL.X, mateL.Y, Gx(ti, lx), Gy(ti, ly)) / 7.0 < gdl / 6.5 + 0.3;
                        bool rush = !dead && _b.State != BallState.Held && lx < 20 + _c.MatchLineSweep * (D.Line - 0.5) * 2 && !(_b.State == BallState.Flight && _b.IsShot)   // süpürücü kaleci: çıkış menzili hatla (Much higher 20 + 8 m, Much lower 20 − 8 m) — "more reliance on GK to intercept passes" / "more protection for GK"
                            && (gdl < 3.0 || !mateFirst && gdl / 6.5 + 0.3 < Math.Max(tBall, oppDl / 7.0));
                        // ORTAYA ÇIKIŞ (karar: kaleci yakınına düşen ortaya çıkar; tutar, yumruklar ya da ıskalar — KeeperClaim). Rakibin havadan ortası kale çizgisine MatchKeeperClaimDepth m ve orta eksene MatchKeeperClaimWide m
                        // içine inecekse ve kaleci oraya toptan önce varabiliyorsa (uzaklık / 6,5 m/sn + 0,3 sn < kalan uçuş) MatchKeeperClaimWill olasılıkla çıkar: orta başına TEK karar, kararından dönmez. Bu bölge kalecinindir:
                        // savunmacısı orada olsa da çıkar. Bölgenin dışına inen ortada yukarıdaki kural geçerlidir (arkadaşı önce varacaksa çizgisinde kalır).
                        if (p.GkClaim && !(_b.State == BallState.Flight && _b.IsCross && _b.LastTeam != ti)) p.GkClaim = false;
                        if (!dead && _b.State == BallState.Flight && _b.IsCross && _b.Lofted && _b.LastTeam != ti && _c.MatchKeeperClaimDepth > 0)
                        {
                            if (!p.GkClaim && p.GkClaimEv != _b.FT0)
                            {
                                p.GkClaimEv = _b.FT0;
                                if (lx < _c.MatchKeeperClaimDepth && Math.Abs(ly - 34) < _c.MatchKeeperClaimWide && gdl / 6.5 + 0.3 < tBall && Rnd() < Range(_c.MatchKeeperClaimWill, 0)) { p.GkClaim = true; _r.KeeperClaims[ti]++; }
                            }
                            if (p.GkClaim) rush = true;
                        }
                        if (rush && !p.GkRush) { _r.KeeperRushes[ti]++; if (_b.State == BallState.Flight && _b.IsCross) _r.KeeperRushCross[ti]++; }
                        p.GkRush = rush;
                        if (rush) { tx = lx; ty = ly; p.Sprint = true; } else p.Sprint = false;
                        // SÜPÜRÜCÜ ÇIKIŞI — UZUN TOP (karar: kaleci savunmanın arkasına atılan topa çıkar; kesin hesapla değil TAHMİNLE karar verir, bazen yanılır). Yakın menzilin (yukarıdaki çıkış) ötesinde,
                        // kale çizgisine MatchKeeperSweepRange (+ hat payı) m ve orta eksene MatchKeeperSweepWide m içine inecek / orada yuvarlanan sahipsiz top ya da rakibin havadan / ara pası (şut ve orta değil):
                        // top başına TEK karar. Kendi varışını (uzaklık / 6,5 m/sn + 0,3 sn) en yakın rakibin ve en yakın arkadaşının varışıyla kıyaslar; arkadaşı ondan önce varacaksa (top arkadaşının) çıkmaz. Rakibin varışını
                        // ± MatchKeeperSweepError sn hatayla tahmin eder (kura; sezgisi — Anticipation + Decisions — iyi kalecide hata küçük): rakibi geç sanarsa boşa çıkar, erken sanarsa yerinde kalır.
                        // Yetişeceğini düşünüyorsa MatchKeeperSweepWill olasılıkla çıkar ve KARARINDAN DÖNMEZ: top birinin ayağına geçene / oyun durana kadar topa koşar. Ceza sahası dışında topa ilk varırsa
                        // ayağıyla uzaklaştırır (Gain → Clearance); rakip önce varırsa kale boştur.
                        bool sweep = false;
                        if (p.GkSweep && (dead || _b.State == BallState.Held || _b.State == BallState.Flight && (_b.IsShot || _b.LastTeam == ti))) p.GkSweep = false;
                        if (!dead && !kickOff && _b.State != BallState.Held && _c.MatchKeeperSweepRange > 0 && !(_b.State == BallState.Flight && (_b.IsShot || _b.IsCross || _b.LastTeam == ti)))
                        {
                            double nearR = 20 + _c.MatchLineSweep * (D.Line - 0.5) * 2, farR = _c.MatchKeeperSweepRange + _c.MatchLineSweep * (D.Line - 0.5) * 2;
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
                                double gX = Gx(ti, sx), gY = Gy(ti, sy), tMe = Dist(p.X, p.Y, gX, gY) / 6.5 + 0.3;
                                var o1 = Nearest(1 - ti, gX, gY, 99); double tOpp = o1 == null ? 99 : Dist(o1.X, o1.Y, gX, gY) / 7.0;
                                if (_b.State == BallState.Flight && _b.Receiver != null && _b.Receiver.Team != ti) tOpp = Math.Min(tOpp, Dist(_b.Receiver.X, _b.Receiver.Y, gX, gY) / 7.0);
                                var m1 = NearestOutfield(ti, gX, gY, 99); double tMate = m1 == null ? 99 : Dist(m1.X, m1.Y, gX, gY) / 7.0;
                                double judge = (p.A.Fm(Attr.Anticipation) + p.A.Fm(Attr.Decisions)) / 2.0;
                                double err = Range(_c.MatchKeeperSweepError, 0) * (1.4 - 0.8 * judge / 20.0) * (Rnd() < 0.5 ? -1 : 1);
                                double will = Range(_c.MatchKeeperSweepWill, 0);
                                bool mateHasIt = tMate < tMe;   // arkadaşı kaleciden önce varacak: top onundur, kaleci yerinde kalır
                                if (!mateHasIt && tMe < Math.Max(tBall, tOpp) + err && Rnd() < will) { p.GkSweep = true; _r.KeeperSweeps[ti]++; if (tMe >= Math.Max(tBall, tOpp)) _r.KeeperSweepWrong[ti]++; }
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
                    tx = p.HX + shift + p.PhaseDX * (inPoss ? 1.0 : 0.5); ty = Clamp(34 + (p.HY - 34) * wide + lat + p.PhaseDY * (inPoss ? 1.0 : 0.5), 4, W - 4);   // genişlik taç çizgisine 4 m'den çok yaklaştırmaz; evre sapması (hücumda tam, savunmada yarım)
                    if (inPoss && !kickOff && !celeb && InFocus(t, p)) tx += _c.MatchFocusForward;   // hücum odağı: odak alanındaki oyuncu hücumda MatchFocusForward (3) m önde durur — "a bit more attacking responsibility"
                    if (kickOff) { tx = p.KX; ty = p.KY; }
                    p.Sprint = false;
                    bool holdPos = false, boxRun = false;
                    if (!inPoss && !dead)
                    {
                        p.SupportHolder = -1;
                        // geçiş gecikmesi: top yeni kaybedildiyse (2,5 sn) presçi olmayan ileri oyuncular (forvet, hücum ortası, kanatlar) hücum yerlerini korur — her top kaybında 25 m geri koşup yeniden gelmezler; top geri kazanılınca ceza sahası hâlâ doludur
                        if (p.Row <= 1 && p != press1 && p != press2 && p != press3 && !antic.ContainsKey(p) && !markOf.ContainsKey(p) && D.CounterPress >= 0.5 && _tm - t.LostAt < 1.0 + 3.0 * D.CounterPress && _b.State != BallState.Dead
                            && (_c.MatchCpHoldRange <= 0 || D.CounterPress < 0.6 || Dist(p.X, p.Y, _b.X, _b.Y) < _c.MatchCpHoldRange)) { holdPos = true; p.Sprint = false; }   // geçiş gecikmesi: karşı pres talimatıyla 1 / 2,5 / 4 sn (presçi, pas okuyan ve karşı pres markajcısı hariç); karşı presli takımda yalnız topa MatchCpHoldRange m içindekiler yerini korur, uzaktakiler hemen döner
                        double squeeze = _c.MatchReceptionSqueeze * (0.5 - opp.D.Reception) * 2 + _c.MatchLongShotSit * (opp.D.LongShot - 0.5) * 2;   // + rakibin uzaktan şut talimatı: Encourage'a karşı hat yukarı, Discourage'a karşı derin
                        if (D.CounterPress < 0.5 && _tm - t.LostAt < 4.0) squeeze -= _c.MatchRegroupDrop * (0.5 - D.CounterPress) * 2;   // Regroup: top kaybından sonraki 4 sn hat MatchRegroupDrop m daha derin kurulur (şekle çekilir; "protects against counter-attack")   // rakibin pas alımı: ayağa oynayan rakibe karşı hat 3 m yukarı (alan sıkıştırılır, hattın arkasına koşu yok), boşluğa oynayana karşı 3 m geri (koşulara karşı)
                        double line = Clamp(bxAhead - (18 - 8 * D.Press) + (D.Line - 0.5) * _c.MatchLineShift + squeeze, 11, 44 + 12 * D.Press + (D.Line - 0.5) * _c.MatchLineCap + Clamp((bxAhead - 62) * 0.25, 0, 8) + t.BlockVar);   // en ileri hat prese göre 44–56 m, rakip topu kendi kalesine doğru götürdükçe 8 m'ye kadar yükselir (kaleciye kadar basma), evre sapması ±7 (sabit 50 = orta çizgi: rakip kurulumda hat çizgide dikilip yana kayıyor, ısı haritasında duvar oluyordu)   // savunma hattı talimatı: (Line − 0,5) × MatchLineShift (19: ±7,6 m), en ileri hat (Line − 0,5) × MatchLineCap (10: ±4 m) kayar
                        double gapK = 1 - _c.MatchLineCompact * (D.Line - 0.5) * 2;   // savunma hattı talimatı hatlar arası boşluğu da ayarlar: yüksek hat sıkıştırır (Much higher ×0,8), derin hat önünde alan bırakır (Much lower ×1,2) — "compacts / creates space in front of the defence"
                        if (p.Row >= 3) tx = Math.Min(tx, line + p.Slack);   // savunma hattı: topun 10–18 m gerisinde (Press yüksekse yüksek hat), en ileri orta çizgi; kişisel pay ±1,3 m
                        else if (p.Row == 2) tx = Math.Min(tx, line + (bx < 30 ? 6 + 4 * D.Press : 9 + 7 * D.Press) * gapK);   // orta saha hattın 9–16 m önünde: blok sıkı; top kendi üçlüğümüzdeyken hatta yapışır
                        else if (p.Row == 1) tx = Math.Min(tx, line + (8 + 12 * D.Press) * gapK);   // hücum ortası ve kanatlar savunmada orta sahanın hemen önüne iner (4-2-3-1 → 4-4-1-1): forvetle aynı noktaya yığılmaz; düşük preste daha derin
                        else tx = Math.Min(tx, line + 10 + 18 * D.Press);   // forvetler: düşük preste blokla birlikte geri (hat + 13 m: orta çizgi civarı, rakibin kurulumuna basmaz), yüksek preste önde kalır (hat + 24 m)
                        if (Gx(ti, p.X) > tx + 4 && (p.Row >= 2 || D.CounterPress < 0.5 && _tm - t.LostAt < 4.0)) p.Sprint = true;   // geçiş savunması: hedefinin önünde kalmış defans / orta saha koşarak geri döner; Regroup'ta top kaybından sonraki 4 sn ileri oyuncular da ("recover to defensive shape quicker")
                        else if (_c.MatchRecoverySprint > 0 && p.Row <= 1 && !holdPos && Gx(ti, p.X) > bx + 3 && Gx(ti, p.X) > tx + 4 && CounterActive(1 - ti)) p.Sprint = true;   // toparlanma sprinti: rakip kontradayken topun gerisinde kalmış ileri oyuncu (geçiş gecikmesi bitince) koşarak döner — pres takımı yorulur
                        p.Pressing = p == press1 || p == press2 || p == press3;
                        p.DbgRole = (byte)(p == press1 ? 1 : p == press2 || p == press3 ? 2 : antic.ContainsKey(p) ? 3 : markOf.ContainsKey(p) ? 4 : p == _b.Receiver ? 5 : 0);
                        if (p != press1) { p.CoverMode = false; p.CoverMix = 0; }
                        if (p == press1)
                        {
                            // topu tutanın önüne: topun 0,6 sn sonraki yeri; uçuşta varış noktası
                            double lead = _b.Holder != null ? 0.6 : 0.0;
                            if (_b.State == BallState.Flight && !_b.IsShot && _b.Lofted) { tx = Gx(ti, _b.FX1); ty = Gy(ti, _b.FY1); }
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
                                tx = hxg + hvx * lead2 + ggx * 1.5 + nnx * 0.3; ty = hyg + hvy * lead2 + ggy * 1.5 + nny * 0.3;   // jokey noktası: topu tutanın 1,5 m kale tarafı (kale ortası doğrultusunda), hafif iç yanda (0,3 m: iç omuz noktasıyla aynı hizaya yakın — geçişte yanal sıçrama yok)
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
                            else if (_b.State == BallState.Flight && !_b.IsShot)
                            {
                                // Yerden pas (ara pas) havadayken presçi topun O ANKİ yerine değil KESİŞME noktasına koşar: kalan yol (top → varış) üzerinde, topun oraya varışından önce (7 m/s ile) ulaşabildiği ilk nokta;
                                // yoksa varış noktası. Eskiden topun arkasından koşuyor, 12–15 m/s giden ara pasa hiç yetişemiyor, koşucu tek başına kalıyordu (maçta 5–7 "bire bir")
                                double ex = Gx(ti, _b.FX1), ey = Gy(ti, _b.FY1), rem = Dist(bx, by, ex, ey), bsp = Math.Max(6.0, Math.Sqrt(_b.VX * _b.VX + _b.VY * _b.VY));
                                double pxg0 = Gx(ti, p.X), pyg0 = Gy(ti, p.Y); tx = ex; ty = ey;
                                for (int k = 1; k <= 10; k++)
                                {
                                    double f = k / 10.0, cx = bx + (ex - bx) * f, cy = by + (ey - by) * f;
                                    if (Dist(pxg0, pyg0, cx, cy) / 7.0 <= rem * f / bsp + 0.15) { tx = cx; ty = cy; break; }
                                }
                            }
                            else { tx = bx; ty = by; }
                            p.Sprint = true;
                        }
                        else if (antic.TryGetValue(p, out var ap)) { tx = ap.x; ty = ap.y; p.Sprint = true; }   // pası okur: çizgiye adım atar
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
                            // tehdit kapatma: adam alınan rakibin kale tarafına
                            {
                                // kale tarafında 2,6 m (adamdan kale ortasına giden doğrultuda — kanattaki adamın taç tarafına değil, kaleye bakan tarafına), top tarafında 0,8 m (pas hattını kapatır, üstüne yapışmaz)
                                double mx2 = Gx(ti, mark.X + mark.VX * 0.6), my2 = Gy(ti, mark.Y + mark.VY * 0.6); double vx = bx - mx2, vy = by - my2, vl = Math.Sqrt(vx * vx + vy * vy); if (vl < 0.1) { vx = 0; vy = 0; vl = 1; }   // adamın 0,6 sn sonraki yeri: hattın arkasına koşana markajcı bir adım geriden değil yanından gider
                                GoalDir(mx2, my2, out double mgx, out double mgy);
                                bool inBoxM = mx2 < 16.5 && Math.Abs(my2 - 34) < 20;   /* ceza sahası içinde yakın markaj (1,5 m kale tarafı + 1 m top tarafı ≈ 1,8 m — daireler üst üste binmez): pas ve şut baskı altında */
                                double mgs = (inBoxM ? 1.5 : 2.6) * (1.2 - 0.4 * D.Mark), mbs = inBoxM ? 1.0 : 0.8;   // markaj talimatı: kale tarafı mesafesi ×1,16 (bölge: adamla arada boşluk, pas hattı kapalı) … ×0,84 (adam adama: yakın) — ×0,68'de markajcı hareketle geçiliyordu (bire bir +%60)
                                if (cpMark && Dist(mark.X, mark.Y, _b.X, _b.Y) < _c.MatchCpMarkRange) { mgs = 1.2; mbs = 1.8; }   // karşı pres adresi: pas hattında, adama yakın (1,2 m kale tarafı, 1,8 m top tarafı) — ilk pas kesilir ya da verilemez
                                if (InFocus(opp, mark)) mgs *= 1 - _c.MatchFocusMark;   // rakibin odak alanındaki adam daha sıkı alınır (×0,75): odak bölgesindeki alıcı daha az serbest — iyi savunmacıya karşı odak daha az işe yarar
                                if (mark.Rec.Shots > 2) mgs *= 1 - _c.MatchStarMarkTight * Math.Min(3, mark.Rec.Shots - 2);   // tehlikeli adam: 3. şutundan sonra daha sıkı (şut başına −MatchStarMarkTight, en çok ×0,76) — savunma maç içinde ona alışır
                                tx = mx2 + mgx * mgs + vx / vl * mbs; ty = my2 + mgy * mgs + vy / vl * mbs;
                                // zayıf markajcı adamını tam bulamaz: kişisel sapma × MatchMarkSlop × (1 − Marking/20) × (0,5 + Mark) m — sıkı markajda sorumluluk büyür, Marking 8'le Man-to-man'de ~1,7 m yanlış yerde durur (adam serbest kalır), Marking 18'le 0,3 m
                                double slop = _c.MatchMarkSlop * (1 - p.A.Fm(Attr.Marking) / 20.0) * (0.5 + D.Mark);
                                tx += p.NoiseX * slop; ty += p.NoiseY * slop;
                                p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 3;   // markajcı adamına koşar (ceza sahasına sprintle giren hücumcuyu yürüyerek kaybetmez)
                            }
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
                        else if (p.Row == 4 && p.Col >= 1 && p.Col <= 3 && bx < 32 && holder != null && !holder.Gk && IsCoverCb(p, ti, pitch, press1, press2, markOf, antic, bx, by))
                        {
                            // Boşta kalan (adam almayan, pres yapmayan) stoperlerden top–kale doğrusuna en yakını topla KALE ARASINA girer: kale doğrultusunda topun 5–9 m gerisi (kaleye uzaklığın %40'ı), kale çizgisine 5,5 m'den yakın değil.
                            // Eskiden stoper hattın yerine koşuyordu: sürücü ceza sahası köşesine inerken ball-side stoper 13 m geride ve 9 m yanda duruyor, sürücüyle kale arasında kimse kalmıyordu.
                            GoalDir(bx, by, out double cgx, out double cgy);
                            double cov = Clamp(0.40 * Dist(bx, by, 0, 34), 5, 9);
                            tx = Math.Max(bx + cgx * cov, 5.5); ty = Clamp(by + cgy * cov, 2, W - 2);
                            p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 4; p.DbgRole = 8;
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
                            // kanattan kaçış: orta/son üçlükte kurulumda kanat oyuncusu (destekçi değilse) ara ara çizgi boyunca ileri sprint atar — her oyuncu kendi evresinde (4 sn koşu / 8 sn dinlenme, Idx ile kaydırılmış), ofsayt sınırına kadar
                            if ((wing && p.Row <= 2 || loneWide) && !support.ContainsKey(p) && !runners.Contains(p) && holder != null && holder != p && bx > 30 && bx < 80 && ((int)((_tm + p.Idx * 2.3) / 4.0)) % 3 == 0)
                            { tx = Math.Max(tx, Math.Min(oppLine - 1.0, hx + 18)); p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 4; }
                            // bindirme: aynı kanattaki kanat oyuncusu topla içeri girmişse bek dışından geçer
                            if (fbk && D.Forward >= 0.5 && !support.ContainsKey(p) && holder != null && holder != p && (hy < 34) == left && hx > 58 && Math.Abs(hy - 34) < 22 && (holder.Col == 0 || holder.Col == 4))
                            { tx = Math.Max(tx, hx + 10); ty = left ? 6 : 62; p.Sprint = true; p.FbRule = 2; }
                            // Orta sahada derinlik: iç orta saha oyuncuları (satır 2, iç sütunlar) hücumda aynı hizada durmaz — sahiplik numarasına göre dönüşümlü olarak biri ileri (6 + 8 × ileri m, ceza sahası önüne), öbürü 4 m geride tutar (geç gelen koşu: kesme pası / uzak şut adresi)
                            if (p.Row == 2 && !wing && !support.ContainsKey(p) && bx > 45 && holder != null && holder != p)
                            {
                                bool late = ((_chainNo + p.Idx) & 1) == 0;
                                if (late) tx = Math.Max(tx, Math.Min(hx + 6 + 8 * D.Forward, Math.Min(oppLine - 1, 84))); else tx = Math.Min(tx, hx - 4);
                            }
                            // Forvet kurulumda ara ara boşluğa iner ("yalancı dokuz" anı): top kendi yarı sahamızdayken, 30 sn'lik döngünün üçte birinde (oyuncuya göre faz) hattan 10 m geriye — rakip stoperi çıkarır, kanat / hücum ortası hattın arkasına koşar
                            if (p.Row == 0 && !wing && !runners.Contains(p) && !support.ContainsKey(p) && bx < 50 && DMath.Sin(2 * Math.PI * _tm / 30.0 + p.Idx * 1.7) > 0.35) tx = Math.Min(tx, hx + 6);
                            // stoper hücumda kenara açılmaz: orta çizgiden en çok 18 m
                            if (p.Row == 4 && !wing) ty = Clamp(ty, 16, W - 16);
                            // artçı savunma: iki stoper ve bir DM hücumda da geride kalır (kontraya karşı)
                            if ((p.Row == 4 && !wing) || (p.Row == 3 && p.Col == 2 && D.Forward < 0.7)) tx = Math.Min(tx, 38 + 12 * D.Forward + (bx - 36) * 0.3 + (D.Line - 0.5) * _c.MatchLineRest);   // savunma hattı talimatı topta da: yüksek hat artçıları öne alır (Much higher +3,2 m), derin hat geride tutar
                            // bekler stoperlerle aynı çizgide beklemez: top orta / son üçlükteyken ileri çıkar — görevi stil ve mentaliteden (ileri + genişlik): Park the Bus topun 7 m gerisinde,
                            // Control Possession top hizasında, Wing Play / Gegenpress topun önünde; uzak kanattaki bek 8 m daha geride (içeri daralır); ofsayt çizgisi ve 88 m sınır
                            if (fbk)
                            {
                                p.FbRule = 1;
                                double push = Clamp(0.4 + 0.8 * (D.Forward - 0.3) + 0.3 * (D.Width - 0.5) + (loneWide ? 0.3 : 0) + (InFocus(t, p) ? _c.MatchFocusPush : 0), 0, 1);   // tek kanat adamı olan bek 6,6 m daha önde (kanat oyuncusunun işini yapar)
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
                            // Bekin son üçlükteki katkısı: aynı kanatta topu tutan (satır ≤ 2) ÇİZGİDEYSE (orta çizgiden 18 m+) bek dışından geçemez — içeriden koşar ("underlap": yarı alana, topun 4 m önüne, koşarak):
                            // çapraz pas adresi olur, kanat oyuncusu içeri de oynayabilir dışarı da. İleri < 0,5 (savunmacı stil / mentalite) ise koşmaz, çaprazda geride durur (topun 8 m gerisi, çizgiden 15 m içeride) — çizgide 20 m geride dikilmez.
                            bool underlap = false;
                            if (fbk) { double hd = Math.Abs(hy - 34); if (hd > 20) p.HolderOut = true; else if (hd < 15) p.HolderOut = false; }   // topu tutan çizgide mi: 20 m'de girer, 15 m'de çıkar (içeri kesen kanat oyuncusu 18 m sınırında bekin hedefini içeriden / dışından koşu arasında sektirmesin)
                            if (fbk && holder != null && holder != p && !holder.Gk && holder.Row <= 2 && hx > 58 && (hy < 34) == left && p.HolderOut)   // emniyet destekçisi seçilmişse de geçerli: bekin emniyet noktası ipe (şekil yerinden 14 m) takılıp çizgide kalıyordu
                            {
                                underlap = true; p.FbRule = 3;
                                if (D.Forward >= 0.5) { tx = Math.Max(tx, Math.Min(hx + 4, Math.Min(oppLine - 1, 88))); ty = left ? 17 : 51; p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 6; }
                                else { tx = hx - 8; ty = left ? 15 : 53; }
                            }
                            // Bek ile aynı kanattaki kanat oyuncusu (satır ≤ 2'nin o kanattaki en ilerideki kanat adamı) iki kararlı düzen kurar; kanat oyuncusunun çizgide olup olmadığı histerezisle (20 / 15 m) okunur:
                            // (1) kanat oyuncusu ÇİZGİDE → bek yarı alanda (çizgiden 16 m), kanat oyuncusunun en az 3 m gerisinde (ileri ≥ 0,5: en çok 10 m gerisinde) — çapraz geri pas adresi, top kanat oyuncusuna gelince içeriden koşuya hazır;
                            // (2) kanat oyuncusu İÇERİ girmiş ya da topa inmiş (topun önünde değil) ve top ortada ya da bu kanatta → bek çizgiye (5 m), kanat oyuncusunun 6 m önüne koşar (bindirme / rotasyon, ofsayt çizgisi sınır). Top öbür kanattayken bek itiş kuralındaki yerinde (yarı alan) kalır.
                            // (Eskiden bek, kanadındaki en ilerideki kanat adamının 6 m gerisiyle sınırlıydı; kanat oyuncusu topa inince bek de topun 8–10 m gerisine çekiliyordu — ısı haritasında orta çizginin gerisindeki bant bundandı.)
                            // Eskiden karar bekin o anki hedefinin kanat oyuncusunun koridoruna düşmesine bağlıydı: kanat oyuncusu her ileri koşusunda bek çizgi (5 m) ile yarı alan (16 m) arasında 7 m yana sekiyor, iki hedef arasında %42 sprintle mekik dokuyordu.
                            if (fbk && !underlap && bx > 35)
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
                                    else if (ballMySide) { ty = left ? 5 : 63; tx = Math.Max(tx, Math.Min(wgx + 6, Math.Min(oppLine - 1, 88))); if (Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 6) p.Sprint = true; p.FbRule = 5; }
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
                                if (ll > 6 && GroundLaneMinD(holder, _b.X, _b.Y, gtx, gty, opp, null) < 2.6)
                                {
                                    double offBall = p.A.Fm(Attr.OffTheBall) / 20.0;
                                    double reach = 3.0 + 3.0 * offBall;   // 3,2–6 m
                                    double bestOpen = -1, bestX = tx, bestY = ty;
                                    foreach (double step in new[] { 3.0, reach })
                                        foreach (int side in new[] { -1, 1 })
                                        {
                                            double cx = gtx + (-ly / ll) * step * side, cy = gty + (lx / ll) * step * side;
                                            if (cx < 1 || cx > L - 1 || cy < 1 || cy > W - 1) continue;
                                            if (Nearest(1 - ti, cx, cy, 2.0) != null) continue;
                                            double o = GroundLaneOpen(GroundLaneMinD(holder, _b.X, _b.Y, cx, cy, opp, null)) - 0.03 * step;
                                            if (o > bestOpen) { bestOpen = o; bestX = Gx(ti, cx); bestY = Gy(ti, cy); }
                                        }
                                    if (bestOpen > 0.15) { tx = bestX; ty = bestY; if (offBall > 0.6 && Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 3) p.Sprint = true; }
                                }
                            }
                            // Markajdan sıyrılma (boşa açılma): topu tutanın 30 m içindeki oyuncu (koşucu / alıcı değilse) 2,5 m'sinde markajcı varsa, 4 sn'de bir, markajcıdan uzağa — hattı açık ve rakibi en uzak yöne — 5 m'lik kısa bir kaçış yapar (1,5 sn);
                            // iyi topsuz oyuncu (Positioning) koşarak. Savunma boştaki adamı kapatır, hücumcu yeniden boşa çıkar: markaj–kaçış döngüsü oyunun kendisidir.
                            if (holder != null && p != holder && p != _b.Receiver && !runners.Contains(p) && Dist(p, holder) < 30 && _tm >= p.ShakeCd && _tm >= p.ShakeUntil)
                            {
                                var mk = Nearest(1 - ti, p.X, p.Y, 2.5);
                                if (mk != null)
                                {
                                    double ax = p.X - mk.X, ay = p.Y - mk.Y, al = Math.Sqrt(ax * ax + ay * ay); if (al < 0.1) { ax = 1; ay = 0; al = 1; }
                                    double bestS = -1, bx2 = 0, by2 = 0;
                                    foreach (var (dx, dy) in new[] { (ax / al, ay / al), (-ay / al, ax / al), (ay / al, -ax / al) })
                                    {
                                        double cx = p.X + dx * 5, cy = p.Y + dy * 5; if (cx < 1 || cx > L - 1 || cy < 1 || cy > W - 1) continue;
                                        if (Gx(ti, cx) > Math.Max(oppLine, bx) - 0.8 && p.Row <= 2) continue;   // ofsayta kaçmaz
                                        var no = Nearest(1 - ti, cx, cy, 8.0); double room = no == null ? 8 : Dist(no.X, no.Y, cx, cy);
                                        double sc = room + 3.0 * GroundLaneOpen(GroundLaneMinD(holder, _b.X, _b.Y, cx, cy, opp, null));
                                        if (sc > bestS) { bestS = sc; bx2 = cx; by2 = cy; }
                                    }
                                    if (bestS > 3.5) { p.ShakeX = bx2; p.ShakeY = by2; p.ShakeUntil = _tm + 1.5; p.ShakeCd = _tm + (4.0 + Rnd() * 2.0) * (1 + Tire(p)); }   // yorgun oyuncu daha seyrek sıyrılır (bekleme iki katına kadar)
                                    else p.ShakeCd = _tm + 2.0;
                                }
                            }
                            if (_tm < p.ShakeUntil) { tx = Gx(ti, p.ShakeX); ty = Gy(ti, p.ShakeY); if (p.A.Fm(Attr.OffTheBall) / 20.0 > 0.6) p.Sprint = true; }
                            boxRun = false;
                            if (bx > 68 && p.Row <= (D.Forward >= 0.5 ? 2 : 1) && p != holder)
                            {
                                // Ceza sahası doldurma: top son üçlüğe girince (68 m) ileri oyuncular ceza sahasını önceden alır — orta geldiğinde içeride üç adam olur (ofsayt koruması hatta tutar, hat çekildikçe girerler):
                                // forvet yakın direk (top kanattaysa) / kale önü, hücum ortası topun uzak tarafında penaltı noktası hizası (89 m), uzak kanat uzak direk (93 m), top ortadayken iki kanat da içeri (90 m, yarı alan),
                                // yakın taraftaki orta saha (ileri ≥ 0,5) ceza yayı önünde kesme pası adresi (82 m)
                                bool wideBall = Math.Abs(by - 34) > 14, nearSide = (by > 34) == (p.HY > 34); double side = by > 34 ? 1 : -1;
                                bool decoy = false; if (_chainNo % 3 == 1) foreach (var q in pitch) if (q.Row == 1 && q.Col >= 1 && q.Col <= 3 && q != holder) { decoy = true; break; }   // üç sahiplikten birinde forvet ceza sahası çizgisine iner (yem: stoperi çeker), hücum ortası penaltı noktasını alır — goller paylaşılır
                                if (p.Row == 0 && !wing) { if (decoy && p.Col == 2) { tx = 85; ty = 34 - side * 7; } else { tx = 92 - 3 * Math.Abs(p.Col - 2); ty = (wideBall ? 34 + side * 4 : 34) + 5 * (p.Col - 2); } }   // forvet penaltı noktası çevresinde bekler (altıpasa orta gelince girer); aynı sıradaki forvetler ayrı noktalara
                                else if (p.Row == 1 && !wing) { if (decoy && p.Col == 2) { tx = 91; ty = wideBall ? 34 + side * 3 : 34; } else { tx = 89 - 2 * Math.Abs(p.Col - 2); ty = 34 - side * 6 + 6 * (p.Col - 2); } }   // hücum ortası penaltı noktasının 3 m gerisinde (kesme pası / seken top adresi); yem sahipliğinde penaltı noktasında
                                else if (wing && (!nearSide || !wideBall)) { double wb = _c.MatchWidthBox * (D.Width - 0.5); tx = wideBall ? 93 : 90; ty = wideBall ? 34 - side * 8 : (left ? 24 - wb : 44 + wb); }   // uzak kanat uzak direğe girer (orta adresi); top ortadayken iki kanat da ceza sahasının içine, direk hizasına (açı dar kalmasın) — genişlik düğmesiyle ∓ MatchWidthBox × (W − 0,5) m (geniş takımın kanadı daha dışarıda bekler)
                                else if (p.Row == 2 && !wing && nearSide && wideBall) { tx = Math.Max(tx, 82); ty = 34 + side * 5; }
                                boxRun = p.Row <= 1; if (boxRun && Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 3) p.Sprint = true;   // ceza sahasına koşarak girilir; bu hedef rakipten kaçmaz (markajcı zaten orada)
                            }
                            // ver-kaç: pasını yeni vermiş oyuncu (2,5 sn) ileri koşar — pas hattı açılır, duvar pasıyla ceza sahasına girilir
                            if (_tm < p.RunUntil) { tx = Gx(ti, p.RunX); ty = Gy(ti, p.RunY); p.Sprint = true; }   // destekçi seçilmiş olsa da koşar: pası veren çoğu kez yeni topu tutanın destekçisi seçildiğinden ver-kaç koşusu hiç başlamıyordu
                            // boşa koşu: topu tutan orta/son üçlükte ve baskısızken ileri oyuncular hatta yapışır (ara pas gelince hattın arkasına koşarlar)
                            if (runners.Contains(p))
                            {
                                tx = Math.Max(tx, oppLine - 1.0);
                                p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > (counterNow ? 1.5 : 4);   // geçişte koşucular sprintle hatta (kontra: ileri oyuncular yürümez)
                            }
                            // Hücumda geri düşme yok: ileri oyuncu / orta saha (destek emniyeti değilse), top orta / son üçlükte ve kendisinden 8 m'den fazla geride değilken, şekil hedefi 2 m+ gerisinde kalsa da yerini tutar (adımda en çok 1 m geri) —
                            // kanat koşusundan sonra 10 m geri yürüyüp takım hücumdayken kendi yarı sahasında kalan olmaz; top geri oynanınca (8 m+ gerisine) ya da sahiplik bitince şekle döner
                            if (p.Row <= 2 && p != holder && p != _b.Receiver && bx > 35 && !(support.TryGetValue(p, out int sr0) && sr0 == 0))
                            {
                                double pxg = Gx(ti, p.X);
                                if (pxg > tx + 2.0 && hx >= pxg - 8.0) tx = pxg - 1.0;
                            }
                            // İSTEK KOŞUSU (karar: pas almak için boşluğa koşu). Top ayaktayken (kaleci değil; MatchReqRunFrom – 88 m), topu tutanın 8–28 m çevresinde ve en çok 3 m gerisindeki orta saha / ileri oyuncu
                            // (satır ≤ 2; koşucu, alıcı, ceza sahası koşucusu değil), takımın ve kendisinin bekleme süresi dolmuşsa, adım başına MatchReqRunChance × (0,5 + Off the Ball/20) × pas alımı talimatı
                            // (0,6 + 0,8 Reception: Pass to feet ×0,6, Balanced ×1,0, Pass into space ×1,4) × (1 − 0,5 × yorgunluk) olasılıkla önündeki boşluğa koşar: MatchReqRunLen m ileride beş yön (düz, ±30°, ±55°) —
                            // ofsayt çizgisini aşmaz (4 m'den kısa kalan yön elenir), hedefin MatchReqRunRoom m içinde rakip, 6 m içinde arkadaş yok, topu tutandan yerden pas hattı açık (≥ 0,3);
                            // puan = boşluk / 8 + hat açıklığı + 0,4 × ileri payı, en iyisine sprint (1,5–2,5 sn). Takımda yeni koşu MatchReqRunGap sn sonra, aynı oyuncu MatchReqRunCd sn sonra (× 1 + yorgunluk).
                            // Topu tutan koşana pası daha çok seçer ve topu koşunun yoluna atar (Decide, Pass).
                            if (holder != null && p != holder && p != _b.Receiver && !holder.Gk && _b.State == BallState.Held && !runners.Contains(p) && !boxRun && p.Row <= 2 && _c.MatchReqRunChance > 0
                                && bx > _c.MatchReqRunFrom && bx < 88 && _tm >= p.ReqCd && _tm >= t.ReqCd && _tm >= p.ShakeUntil && _tm >= p.RunUntil)
                            {
                                double dh = Dist(p, holder), pxr = Gx(ti, p.X), pyr = Gy(ti, p.Y);
                                if (dh >= 8 && dh <= 28 && pxr >= hx - 3)
                                {
                                    double offBallR = p.A.Fm(Attr.OffTheBall) / 20.0;
                                    if (Rnd() < _c.MatchReqRunChance * (0.5 + offBallR) * (0.6 + 0.8 * D.Reception) * (1 - 0.5 * Tire(p)))
                                    {
                                        double len = Range(_c.MatchReqRunLen, 10), lineX = Math.Max(oppLine, bx) - 0.8, bestR = 0, rX = 0, rY = 0;
                                        for (int ai = 0; ai < 5; ai++)
                                        {
                                            double ang = (ai == 0 ? 0 : ai == 1 ? 30 : ai == 2 ? -30 : ai == 3 ? 55 : -55) * Math.PI / 180;
                                            double cxr = Math.Min(pxr + DMath.Cos(ang) * len, lineX), cyr = pyr + DMath.Sin(ang) * len;
                                            if (cxr - pxr < 4 || cxr > L - 3 || cyr < 3 || cyr > W - 3) continue;
                                            double cx = Gx(ti, cxr), cy = Gy(ti, cyr);
                                            var no = Nearest(1 - ti, cx, cy, 8.0); double room = no == null ? 8 : Dist(no.X, no.Y, cx, cy); if (room < _c.MatchReqRunRoom) continue;
                                            double lane = GroundLaneOpen(GroundLaneMinD(holder, _b.X, _b.Y, cx, cy, opp, null)); if (lane < 0.3) continue;
                                            bool crowded = false; foreach (var q in pitch) if (q != p && q != holder && Dist(q.X, q.Y, cx, cy) < 6) { crowded = true; break; }
                                            if (crowded) continue;
                                            double sc = room / 8 + lane + 0.4 * (cxr - pxr) / len;
                                            if (sc > bestR) { bestR = sc; rX = cx; rY = cy; }
                                        }
                                        if (bestR > 0) { p.ReqX = rX; p.ReqY = rY; p.ReqUntil = _tm + Clamp(Dist(p.X, p.Y, rX, rY) / 6.0, 1.5, 2.5); p.ReqCd = _tm + Range(_c.MatchReqRunCd, 7) * (1 + Tire(p)); t.ReqCd = _tm + _c.MatchReqRunGap; DbgReq[0]++; }
                                    }
                                }
                            }
                            if (_tm < p.ReqUntil && p != _b.Receiver && !runners.Contains(p)) { tx = Gx(ti, p.ReqX); ty = Gy(ti, p.ReqY); p.Sprint = true; }
                            // ofsayt: pas gelmeden hattın önüne geçme
                            if (p.Row <= 2) tx = Math.Min(tx, Math.Max(oppLine, bx) - 0.8);
                            // çakılı ileri oyuncu yok: hatta / şekil yerinde bekleyen ileri oyuncu (satır ≤ 1; destekçi, alıcı, ceza sahası koşucusu değil) hat boyunca yavaş salınır — genlik 2 m, süre 4–6 sn (oyuncuya göre faz):
                            // savunmacının önünde sürekli küçük hareket, pas hattı açılıp kapanır; yerinde durma kuralı bu oyuncuya işlemez (Sway)
                            if (p.Row <= 1 && !support.ContainsKey(p) && !boxRun && p != _b.Receiver && _tm >= p.ReqUntil) { double T = 4.0 + p.Idx % 3; ty += 2.0 * DMath.Sin(2 * Math.PI * _tm / T + p.Idx * 1.3); p.Sway = true; }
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
                                if (spAx < 16.5 && Math.Abs(spAy - 34) < 20.16) { tx = spAx + spGx / spGl * _c.MatchSetPieceMarkGap; ty = spAy + spGy / spGl * _c.MatchSetPieceMarkGap; }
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
                    // Bek koşuya bağlanır: hücumda bekin hedefini belirleyen kural (itiş / bindirme / içeriden koşu / kanat gerisi / kanat dışı) değişince yeni hedef ancak önceki hedefe 2 m yaklaşmışsa ya da 2 sn geçmişse alınır;
                    // yoksa eski hedefte kalır (ofsayt çizgisinin gerisinde). Kurallar her adımda yeniden değerlendirilince bek iki hedef arasında sekiyor, %42 sprintle hedefinden 10 m uzakta kalıyordu — gerçek bek koşusuna karar verir, bitirir
                    if (inPoss && !actor && p.Row >= 3 && (p.Col == 0 || p.Col == 4) && p.FbRule != 0 && p.FbRulePrev != 0 && p.FbRule != p.FbRulePrev && !support.ContainsKey(p))
                    {
                        if (_tm < p.FbCommit && Dist(Gx(ti, p.RawTX2), Gy(ti, p.RawTY2), p.X, p.Y) > 2.0) { tx = Math.Min(p.RawTX2, Math.Max(oppLine, bx) - 0.8); ty = p.RawTY2; p.FbRule = p.FbRulePrev; }
                        else p.FbCommit = _tm + 2.0;
                    }
                    p.RawTX2 = tx; p.RawTY2 = ty;
                    if (!actor) { tx += p.NoiseX; ty += p.NoiseY; }
                    if (Diag) DbgDriftAll++;
                    // Serbest hareket yalnız ŞEKİL modunda (koşucu, destekçi, ceza sahası koşusu, markaj, sıyrılma, ver-kaç, ölü top dışında): savunmadaki hat oyuncusunun boyuna sapması ×0,3 (hat bozulmaz)
                    if (!actor && !dead && !celeb && !kickOff && !boxRun && !runners.Contains(p) && !support.ContainsKey(p) && !markOf.ContainsKey(p) && _tm >= p.ShakeUntil && _tm >= p.RunUntil)
                    {
                        tx += p.DriftX * (!inPoss && p.Row >= 3 && bx < 40 ? 0.3 : 1.0); ty = Clamp(ty + p.DriftY, 3, W - 3); if (Diag) DbgDriftOn++;   // savunmada hat yalnız top kalemize 40 m içindeyken sıkı (boyuna sapma ×0,3); uzaktaki topa karşı hat da dalgalanır
                        if (p.Row <= 2 && inPoss) tx = Math.Min(tx, Math.Max(oppLine, bx) - 0.8 + p.RunErr);   // sapma ofsayta taşımaz (koşu zamanlaması payı dışında)
                    }
                    // Yerel ayrışma: bütün komşuların etkisini tek, sınırlı bir düzeltmede topla.
                    // Ardışık olarak komşunun öbür tarafına ışınlanan hedefler ve dizilişi bozan zincirleme itme yok.
                    if (!dead && !celeb && p != holder && p != _b.Receiver && p != looseNear)
                    {
                        double minSp = actor ? 4 : 8, ax = 0, ay = 0;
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
                            // omuz omuza koşu: şu an 5 m içindeki takım arkadaşıyla aynı yöne uzun koşuda yana açıl (koşu yönüne dik)
                            double cur = Dist(px0, py0, qx, qy);
                            if (cur < 7.0 && mvl > 6) { double side = p.Idx < q.Idx ? -1 : 1; ax += -mvy / mvl * 4.5 * side; ay += mvx / mvl * 4.5 * side; }
                            // aynı koridor: hedefi bir takım arkadaşının koridoruna (yanal 5 m içinde, boyuna 12 m içinde) düşen oyuncu yana açılır — arka arkaya koşan ikili yok, herkes birbirini açıyla görür;
                            // dışa açılan, dizilişte daha kenarda olan (HY) oyuncudur
                            if (inPoss && Math.Abs(ddy) < 5 && Math.Abs(ddx) < 12)
                            { double side = p.HY > q.HY ? 1 : p.HY < q.HY ? -1 : (p.Idx < q.Idx ? -1 : 1); ay += side * (5 - Math.Abs(ddy)); }
                        }
                        double al = Math.Sqrt(ax * ax + ay * ay), k = al > 4.5 ? 4.5 / al : 1;
                        tx += ax * k; ty += ay * k;
                    }
                    // Boşa kaçma: hücumda topsuz oyuncunun hedefi bir rakibin 5 m içine düşüyorsa rakipten uzağa (5 − uzaklık, en çok 4 m) açılır — pas alınabilir yerde durur, markajcının dibinde beklemez
                    if (inPoss && !dead && p != holder && p != _b.Receiver && p != looseNear && !boxRun)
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
                    // Ayrışma düzeltmesi, topsuz ileri oyuncuyu ofsayt sınırının ötesine itmesin.
                    if (inPoss && !dead && p != holder && p != _b.Receiver && p != looseNear && p.Row <= 2)
                        tx = Math.Min(tx, Math.Max(oppLine, bx) - 0.8 + p.RunErr);   // koşu zamanlaması: kimi koşucu hattın yarım adım ötesine taşar (ofsayt); eskiden herkes kusursuz hizada kalıyor, maçta 0,6 ofsayt oluyordu (gerçek 3–4)
                    if (holdPos) continue;   // hedef değişmez (geçiş gecikmesi)
                    if (!p.Gk) tx = chasing || (dead && p.SpPost && _restart == Restart.Corner) || (dead && _restart == Restart.FreeKick && ti != _restartTeam && _wall.Contains(p)) ? Clamp(tx, 0.3, L - 0.3) : Clamp(tx, 6, 101);   // kornerde direkteki bek kale çizgisinin dibinde durur; baraj kale çizgisine yakın serbest vuruşta da yerinde kurulur
                    // Geçilen savunmacı peşinden gelir (MatchChaseBehind): çalımla / müdahalede geçildiği sürücü topu tutuyorsa ve 10 m içindeyse (geçilme + MatchFollowTime 2 sn boyunca) başka role (markaj, şekil, toparlanma) geçip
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
                    p.FbRulePrev = p.FbRule; p.FbRule = 0;
                    Target(p, ti, tx, ty, actor || following ? 0 : p.React);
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
        private Dictionary<PS, int> SupportRoles(TS t, PS holder, List<PS> pitch)
        {
            if (t.SupportFor == holder.P.Id && _tm < t.SupportRefresh) { bool ok = true; foreach (var k in t.Support.Keys) if (!k.OnPitch || k == holder) { ok = false; break; } if (ok) return t.Support; }
            var result = t.SupportSpare; result.Clear(); int ti = t.Index;   // çift tampon (yeni sözlük yerine): eski eşleme bu adımda artık okunmaz
            double hx = Gx(ti, holder.X), hy = Gy(ti, holder.Y);
            var candidates = t.SupCand; candidates.Clear();
            foreach (var p in pitch)
                if (p != holder && !p.Gk && Dist(p, holder) < 36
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

        /// <summary>Açık pas hattı + rakipten / arkadaştan uzaklık + mevki alanı. Destekler ileri, yan ve geri açıları paylaşır.</summary>
        private (double x, double y) SupportPoint(PS p, PS h, TS t, TS opp, double shapeX, double shapeY,
            int role, List<(double x, double y)> reserved, double line)
        {
            int ti = t.Index; double hx = Gx(ti, h.X), hy = Gy(ti, h.Y);
            double limit = Math.Max(hx, line) - 1.0;
            bool occupied = false; foreach (var q in reserved) if (Dist(q.x, q.y, p.SupportX, p.SupportY) < 6) { occupied = true; break; }
            if (p.SupportHolder == h.P.Id && p.SupportRole == role && _tm < p.SupportUntil
                && p.SupportX <= limit && !occupied && Nearest(1 - ti, Gx(ti, p.SupportX), Gy(ti, p.SupportY), 2.5) == null
                && GroundLaneMinD(h, _b.X, _b.Y, Gx(ti, p.SupportX), Gy(ti, p.SupportY), opp, null) >= 2.0)   // hattı kapanan destek noktası bırakılır, yenisi seçilir
                return (p.SupportX, p.SupportY);
            double best = double.NegativeInfinity, bestX = shapeX, bestY = shapeY;
            double ws = WidthK(t.D);   // destek noktalarının yanal açıklığı genişlik düğmesiyle (hücum şekliyle aynı ölçek): dar → arkadaşlar topa yakın (kısa pas seçeneği çok, sıkışık), geniş → açık (uzun, kanat değişimi)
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
                double open = LaneOpenTo(h, gx, gy, opp), enemy = 10;
                foreach (var o in opp.Pitch) enemy = Math.Min(enemy, Dist(o.X, o.Y, gx, gy));
                double crowd = 0;
                foreach (var q in t.Pitch) if (q != p && q != h)
                    crowd = Math.Max(crowd, Math.Max(0, 7 - Dist(q.X, q.Y, gx, gy)) / 7);
                foreach (var q in reserved) crowd = Math.Max(crowd, Math.Max(0, 9 - Dist(q.x, q.y, cx, cy)) / 9);
                double score = 1.5 * open + 0.8 * Math.Min(1, enemy / 7) - 1.6 * crowd - 0.025 * tether
                    - 0.012 * Dist(p.X, p.Y, gx, gy) + (role == 0 ? 0 : 0.28 * Clamp((cx - hx) / 14, -1, 1));
                if (enemy < 2.5) score -= 1;
                if (score > best) { best = score; bestX = cx; bestY = cy; }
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
        private void Move()
        {
            foreach (var p in _all) p.Moved = false;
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
                            pace = Clamp(floor + 0.05 * d, floor, cap) * p.Tempo;
                            // takım topa sahipken İLERİ çıkış en az koşu temposunda (0,55–0,75): blok topla birlikte yükselir — yalnız oyun canlıyken (canlılık ≥ 0,5); sakin kurulumda blok yürüyerek / hafif koşuyla çıkar
                            double fwdD = (p.Team == 0 ? dx : -dx);
                            if (mine && fwdD > 4 && d > 4 && urg >= 0.5) pace = Math.Max(pace, Clamp(0.45 + 0.025 * d, 0.55, 0.75) * p.Tempo);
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
                if (!actorNow && !p.Sway) { if (p.Idle) { if (d > idleOut) p.Idle = false; } else if (d < idleIn) p.Idle = true; } else p.Idle = false;
                // yerinde duran oyuncu çakılı kalmaz: hedefi 0,5 m'den (hücumda 0,35) uzaklaşınca oraya YÜRÜR (≈ 1 m/s, hedefe yaklaşırken daha da yavaş) — savunma hattındaki stoperler blok yavaş kayarken 6–8 sn hiç kıpırdamadan duruyordu
                bool idleWalk = false;
                if (p.Idle) { if (d > (poss ? 0.35 : 0.5)) { idleWalk = true; sprint = false; pace = Math.Min(pace, 0.15); } else d = 0; }   // yürüyüş temposu: azami hızın %15'i ≈ 1 m/s
                // Koşu çeşitliliği: (1) tempo dalgalanması — koşan (sprint dışı) oyuncunun temposu 3 sn'de bir %80–115 arasında değişir (kimi tempolu koşar, kimi ağır); (2) sprint deposu — tam hızda koşan oyuncunun deposu boşalır
                // (hızı en yüksek hızının %70'ini aşarken, Stamina'ya göre 8–12 sn), hızı %78'e iner, yavaş koşarken (%60 altı) 8 sn'de dolar: uzun kovalamada ya da uzun koşuda adam yavaşlar, soluklanınca yeniden hızlanır
                if (!sprint && !holderNow) pace = Math.Min(1.0, pace * p.PaceNoise);
                double stamina0 = p.A.Fm(Attr.Stamina) / 20.0, tire = Tire(p);
                double spd0 = Math.Sqrt(p.VX * p.VX + p.VY * p.VY);
                // yorgun oyuncunun deposu iki kat hızlı boşalır, yarı hızda dolar; sprint tabanı 0,78 → 0,68 (yorgun presçi / kovalayan belirgin geride kalır)
                if (sprint && spd0 > 0.7 * p.MaxSpeed) p.Burst = Math.Max(0, p.Burst - Dt * 0.10 * (1.3 - 0.6 * stamina0) * (bursting ? 2.0 : 1.0) * (1 + tire)); else if (spd0 < 0.6 * p.MaxSpeed) p.Burst = Math.Min(1, p.Burst + Dt * 0.12 * (1 - 0.5 * tire));
                if (sprint) pace = Math.Min(pace, (p.Chase ? 0.80 : 0.78) - 0.10 * tire + (p.Chase ? 0.20 : 0.22) * p.Burst);   // topa / rakibe koşan (presçi, alıcı) deposu doluyken tam hız, boşalınca %80: yorulan kovalayan geride kalır
                double dribble = p == _b.Holder ? 0.66 + 0.12 * p.Comp[(int)Comp.Carry] / 20.0 + 0.12 * p.Comp[(int)Comp.Pace] / 20.0 : 1.0;
                if (bursting) dribble = _tm < p.FreeRunUntil ? Math.Min(1.0, dribble + _c.MatchFreeRunDribble) : Math.Min(0.95, dribble + 0.15);   // topla koşmak yavaştır; iyi sürücü ve hızlı oyuncu daha az yavaşlar (0,66–0,90): hızlı sürücüden yavaş kovalayan kopar, hızlı kovalayan yetişir; serbest koşuda topu önüne atar — sürüş çarpanı +MatchFreeRunDribble (0,22), en çok 1 (tam hız)
                else if (_c.MatchBreakCarry > 0 && p == _b.Holder && !p.Gk && p.Carrying && BreakOn(p.Team) && spd0 > 2.0 && FreeAhead(p, p.VX / spd0, p.VY / spd0, _c.MatchBreakOpen, 4.0)) dribble = Math.Min(0.97, dribble + _c.MatchBreakCarry);   // KONTRA — HIZ: kontrada önü açık sürücü topu önüne atıp koşar (GameConfig.MatchBreakCarry)
                // en yüksek hız: 100 enerjide tam, 72'ye kadar −%4'e kadar ufak düşüş (taze–dinç ayrımı), sonra yorgunlukla −%28'e kadar: 50 enerjide ×0,88, 35'te ×0,80, 20'de ×0,70 — taze giren oyuncu yorgun rakibinden gözle görülür hızlı
                double v = p.MaxSpeed * (1 - 0.04 * (1 - p.Energy / 100.0)) * (1 - 0.28 * tire) * pace * dribble * (_tm < p.BeatenUntil ? 0.45 : 1.0);   // geçilen oyuncu dönerken yavaş
                // Varışta frenle; hız vektörü bir adımda ters dönmesin. Acceleration mevcut hız sınırına ek olarak kalkışı etkiler; yorgun oyuncu ağır kalkar (−%25'e kadar)
                double accel = (3.0 + 2.5 * p.A.Fm(Attr.Acceleration) / 20.0) * (1 - 0.25 * tire);
                bool presserNear = p.Chase && _b.Holder != null && _b.Holder.Team != p.Team && Dist(p, _b.Holder) < 3.5;   // topu tutana gelen presçi son 2 m'de frenler (hız ≤ uzaklık / 0,30 sn): üstünden geçip dolanmaz, müdahale menzilinde kalır
                double recede = 0;   // topu tutan presçiden uzaklaşıyorsa (topla kaçıyorsa) fren o hızın üstüne biner: arkadan yetişir, 2,5 m geride takılı kalmaz
                if (presserNear) { double ux = _b.Holder.X - p.X, uy = _b.Holder.Y - p.Y, ul = Math.Sqrt(ux * ux + uy * uy); if (ul > 0.1) recede = Math.Max(0, (_b.Holder.VX * ux + _b.Holder.VY * uy) / ul); }
                // kale önüne gelen pasın alıcısı (varış noktası rakip kaleye 22 m içinde) topla AYNI ANDA varacak hızla koşar: erken varıp durmaz, son adımda frenlemez, varış noktasında durmaz — topun geldiği anda
                // oradan koşarak geçer (kalan süre adımın BAŞINDAN ölçülür: top adımın ortasında gelirse oyuncu aynı hızla noktayı geçer), top ayağına koşusunun içinde gelir (gelişine vuruş)
                double arriveIn = Dt; bool runThrough = false;
                if (p == _b.Receiver && _b.State == BallState.Flight && !_b.IsShot) { double ex = Gx(p.Team, _b.FX1), ey = Gy(p.Team, _b.FY1); if ((ex > 84 && Dist(ex, ey, L, 34) < 22) || p == _runRecv) { arriveIn = Math.Max(0.1, _b.FT1 - (_tm - Dt)); runThrough = true; } }   // koşusunun yoluna pas gelen alıcı da (istek koşusu, ver-kaç — _runRecv) topla aynı anda varır, durmaz
                double wantedSpeed = d < 0.15 || _tm < p.DuelUntil ? 0 : presserNear ? Math.Min(v, recede + d / 0.30) : p.Chase ? Math.Min(v, d / arriveIn) : Math.Min(v, d / (holderNow ? (p.Carrying || _tm <= p.RunOnUntil ? 0.45 : 0.75) : idleWalk ? 1.2 : 0.85));   // sürüş ara noktası durak değil: fren yumuşak (3 m kala yeni hedef gelir)   /* ikili mücadele anında ikisi de durur */   // topu tutan hedefine varırken fazla frenlemez (durup kalmaz)   // topa / rakibe koşan frenlemez (son adımda tam hedefte durur, aşmaz): varış mesafesi müdahale menzilidir
                double wantVX = d > 0.01 ? dx / d * wantedSpeed : 0, wantVY = d > 0.01 ? dy / d * wantedSpeed : 0;
                double dvx = wantVX - p.VX, dvy = wantVY - p.VY, dv = Math.Sqrt(dvx * dvx + dvy * dvy);
                double oldSpeed = Math.Sqrt(p.VX * p.VX + p.VY * p.VY);
                double rate = wantedSpeed < oldSpeed || p.VX * wantVX + p.VY * wantVY < 0 ? accel * 1.6 : accel * (1.15 - 0.45 * Math.Min(1, oldSpeed / p.MaxSpeed));   // ivme hızla azalır: ilk adımlar çabuk (×1,15), tam hıza yaklaşırken yavaş (×0,7) — sprint eğrisi görünür
                double k = dv < 0.001 ? 1 : Math.Min(1, rate * Dt / dv);
                p.VX += dvx * k; p.VY += dvy * k;
                p.SVX += (p.VX - p.SVX) * 0.55; p.SVY += (p.VY - p.SVY) * 0.55;
                double mx = p.VX * Dt, my = p.VY * Dt;
                if (d < 0.8 && mx * dx + my * dy > d * d && !runThrough) { mx = dx; my = dy; p.VX = p.VY = 0; }
                else if (wallMan && d < 0.3) { mx = dx; my = dy; p.VX = p.VY = 0; }   // baraj üyesi yerine basar: sıra düz
                // Gövdeden geçiş yok: topu tutan geçilmemiş rakibin 1,3 m'sine, rakip de topu tutanın 1,3 m'sine giremez — adım, aradaki doğrultunun teğetine yansıtılır (yanından kayar; geçmek için ikili mücadeleyi kazanmak gerekir)
                if (_b.State == BallState.Held && _b.Holder != null && _tm >= p.DuelUntil)
                {
                    PS blocker = null;
                    // karşı tarafın ADIM SONU yeri kullanılır: hareketi yapıldıysa yeni yeri, yapılmadıysa adım başı yeri + hızı × adım (tahmin) — takımlar sırayla hareket ettiğinden salt adım sonu yeri bir takımı kayırır,
                    // salt adım başı yeri ise koşan topu tutanın bıraktığı yere "hayalet engel" koyar (arkadan kovalayan boşlukta takılıp duruyordu)
                    double bxh = 0, byh = 0;
                    // engel yalnızca hareket yönünde ÖNDE olan gövdedir (adım başı yeri adımın yönünde): arkadan daha hızlı gelen rakip önündekini "engelleyemez"
                    if (holderNow) { foreach (var o in _t[1 - p.Team].Pitch) { if (o.Gk || _tm < o.BeatenUntil || (o.X0 - p.X) * mx + (o.Y0 - p.Y) * my <= 0) continue; double ox = o.Moved ? o.X : o.X0 + o.VX * Dt, oy = o.Moved ? o.Y : o.Y0 + o.VY * Dt; if (Dist(ox, oy, p.X + mx, p.Y + my) < 1.3 && Dist(ox, oy, p.X, p.Y) < 2.6) { blocker = o; bxh = ox; byh = oy; break; } } }
                    else if (_b.Holder.Team != p.Team && !p.Gk && _tm >= p.BeatenUntil) { var hh = _b.Holder; if ((hh.X0 - p.X) * mx + (hh.Y0 - p.Y) * my > 0) { double hx2 = hh.Moved ? hh.X : hh.X0 + hh.VX * Dt, hy2 = hh.Moved ? hh.Y : hh.Y0 + hh.VY * Dt; if (Dist(hx2, hy2, p.X + mx, p.Y + my) < 1.3 && Dist(hx2, hy2, p.X, p.Y) < 2.6) { blocker = hh; bxh = hx2; byh = hy2; } } }
                    if (blocker != null)
                    {
                        double nx = bxh - p.X, ny = byh - p.Y, nl = Math.Sqrt(nx * nx + ny * ny);
                        if (nl > 0.05) { nx /= nl; ny /= nl; double along = mx * nx + my * ny; if (along > 0) { mx -= along * nx; my -= along * ny; p.VX = mx / Dt; p.VY = my / Dt; if (holderNow) p.BlockedBy = blocker; } }
                    }
                }
                double step = Math.Sqrt(mx * mx + my * my);
                if (holderNow) { p.CarryM += step; if (Diag) DbgDrib[p.Team, 1] += (long)(10 * step); }
                bool outside = p.Throwing || _tm < p.OutsideUntil;   // taç atıcısı çizginin dışında (−1,5 … W + 1,5): atışa kadar ve atıştan sonra 1 sn (içeri yürür, sıçramaz)
                p.X = Clamp(p.X + mx, 0.2, L - 0.2); p.Y = Clamp(p.Y + my, outside ? -1.5 : 0.2, outside ? W + 1.5 : W - 0.2); p.Moved = true;
                p.Sprint = sprint || pace >= 0.85;
                // yorgunluk: koşulan metre, gerçek hıza göre (depar 5,5 m/s+ 0,0034 · koşu 3–5,5 m/s 0,0019 · yürüyüş 0,0012 enerji/m) + 0,0012/sn; Stamina ×0,7–1,3; kaleci ×0,4; maç formu ×1–1,35 (85 altı)
                // ölçek: saha oyuncusu 90 dakikada ~12,7 km koşar (sakin tempo: sürenin yarısı yürüyüş); metre maliyeti × MatchEnergyCostK (1,56): kısa koşu mesafesini dengeler — az koşan oyuncu daha az yorulmaz
                double stamina = p.A.Fm(Attr.Stamina) / 20.0, spd = step / Dt;
                // pres koşusu × MatchPressRunCost; karşı pres penceresinde (top kaybından sonra 2 + 4 CounterPress sn) topsuz koşu × (1 + MatchCpRunCost × karşı pres payı) — topu hemen geri isteyen takım daha çok yorulur;
                // top bizdeyken koşu × (1 + MatchTempoRunCost × (Tempo − 0,5) × 2) (yalnız 0,5'in üstü: yüksek tempo yorar)
                var dE = _t[p.Team].D; double cpCost = _b.LastTeam != p.Team && _c.MatchCpRunCost > 0 && dE.CounterPress > 0.5 && _tm - _turnoverAt < 2.0 + 4.0 * dE.CounterPress ? 1 + _c.MatchCpRunCost * Math.Min(1, (dE.CounterPress - 0.5) * 2) : 1.0;
                p.Energy = Math.Max(0, p.Energy - _t[p.Team].TrEnergy * p.SharpTire * p.AgeTire * p.BackTire * (step * _c.MatchEnergyCostK * (1 + 0.12 * _t[p.Team].Missing) * (spd > 5.5 ? CostSprint : spd > 3.0 ? CostRun : CostWalk) * (1.3 - 0.6 * stamina) * (p.Gk ? 0.4 : 1.0) * (p.Pressing ? _c.MatchPressRunCost : 1.0) * cpCost * (_b.LastTeam == p.Team ? 1.0 + _c.MatchTempoRunCost * Math.Max(0, (dE.Tempo - 0.5) * 2) : 0.8 + 0.4 * dE.Press) + 0.0012 * Dt));   // antrenman (Physical): enerji kaybı ×(1 − %6 × f)
                if (Diag && !p.Gk) { double kk = spd > 5.5 ? CostSprint : spd > 3.0 ? CostRun : CostWalk; DbgRun[spd > 5.5 ? 0 : spd > 3.0 ? 1 : 2] += step; DbgRun[3] += Dt; DbgRun[4] += step * kk; DbgRun[5] += p.SharpTire * step * (1 + 0.12 * _t[p.Team].Missing) * kk * (1.3 - 0.6 * stamina) * (p.Pressing ? 1.2 : 1.0) * (_b.LastTeam == p.Team ? 1.0 : 0.8 + 0.4 * _t[p.Team].D.Press); DbgRun[6] += p.SharpTire * 0.0012 * Dt; DbgRun[7] += 1.3 - 0.6 * stamina; DbgRun[8] += p.SharpTire; DbgRun[9] += 1; }   // topsuz koşu pres düğmesiyle pahalı (×0,88 … ×1,12: çok pres yapan takım topsuz daha çok yorulur — FM: "has to work harder off the ball"), presçi ayrıca ×1,2 (durup kalkmalı koşu)
            }
            // Yalnızca gerçek yakın teması çöz: büyük daire itmeleri yerine adım başına küçük düzeltme.
            if (_b.State == BallState.Dead && _scorer != null) return;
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
                    if (!aHold) { a.X -= ux * push * (bHold ? 2 : 1); a.Y -= uy * push * (bHold ? 2 : 1); }
                    if (!bHold) { b.X += ux * push * (aHold ? 2 : 1); b.Y += uy * push * (aHold ? 2 : 1); }
                    a.X = Clamp(a.X, 0.2, L - 0.2); a.Y = Clamp(a.Y, 0.2, W - 0.2);
                    b.X = Clamp(b.X, 0.2, L - 0.2); b.Y = Clamp(b.Y, 0.2, W - 0.2);
                }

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
        private void Decide()
        {
            var h = _b.Holder; if (h == null) return;
            BreakWatch(h);   // kontra sayılması (yalnız kayıt)
            var t = _t[h.Team]; var opp = _t[1 - h.Team];
            var pressOpp = Nearest(1 - h.Team, h.X, h.Y, h.Carrying && h.Committed ? 1.2 : 2.5);   // kararlı sürüşte rakip dibine gelmeden vazgeçmez
            var D = t.D;
            // Şut payı freni (MatchShotShareDamp 0,75 / MatchShotShareFrom 3): aynı oyuncunun maçtaki 3. şutundan itibaren çarpan 0,75 · 0,56 · 0,42 … — şut eşiği yükselir, altıpas / kesme pası tabanı küçülür, arkadaşa bırakma büyür (bire bir muaf).
            // Yıldız forvet maçta 8–9 şut atıp (gerçek 4–5) sezonda 40–50 gol buluyordu.
            double shareK = h.Rec.Shots >= _c.MatchShotShareFrom ? Math.Pow(_c.MatchShotShareDamp, h.Rec.Shots - _c.MatchShotShareFrom + 1) : 1.0;
            bool pressSoon = false; foreach (var o in opp.Pitch) if (Dist(o.X + o.VX * 0.6, o.Y + o.VY * 0.6, h.X, h.Y) < 2.5) { pressSoon = true; break; }   // presçi 0,6 sn içinde üstünde olacak: top ayakta bekletilmez, bir dokunuştan (0,5 sn) sonra hemen oynanır — pres gelmeden pas
            double oneTouch = (0.75 - 0.45 * h.A.Fm(Attr.Decisions) / 20.0) * (1.30 - 0.60 * D.Tempo);   // karar niteliği: iyi oyuncu 0,3 sn'de, zayıf 0,7 sn'de oynar; tempo: yüksekte pres gelmeden daha çabuk (×0,92), düşükte geç (×1,20) — oyalanıp yakalanır
            bool gkHands = h.Gk && h.ReceivedFrom < 0 && _restart == Restart.None || h.Throwing;   // kaleci topu elinde tutuyor / taç atıcısı: pres onu acele ettirmez, müdahale edilemez (taç 0,4 sn sonra atılır — duruşu görünür)
            if (_tm < h.NextDecision && (gkHands || !(pressOpp != null && _tm >= h.NextDecision - 0.8) && !(pressSoon && _tm - h.ReceivedAt >= oneTouch))) return;
            double hx = Gx(h.Team, h.X), hy = Gy(h.Team, h.Y);
            bool pressured = pressOpp != null;
            if (h.Throwing) { ThrowIn(h, t, opp, hx, hy); return; }   // taç: elden atış, kendi seçimi (menzil, serbest adam, ilerleme)
            if (!h.Gk && !h.MustPass && _tm <= h.RoundedUntil && hx > 84)
            {   // kaleciyi geçti (TryRoundKeeper): boş kaleye vurur
                PS asstR = null; if (_tm - h.ReceivedAt < 4.0 && h.ReceivedFrom >= 0) foreach (var q in _all) if (q.P.Id == h.ReceivedFrom) { asstR = q; break; }
                if (Diag) DiagRelease(h);
                Shoot(h, ChanceType.OneOnOne, asstR); return;
            }
            if (TryFeint(h, t, opp, hx, hy)) return;   // çalım (yön kırma): yanında / arkasında kovalayan varken sürücü becerisine göre rakibi şaşırtır
            if (TryRoundKeeper(h, t, opp, hx, hy)) return;   // kaleciyle karşı karşıya: kaleciyi çalımlama denemesi
            var options = _opts; options.Clear();   // 0 pas · 1 taşıma · 2 şut · 3 bekleme · 4 orta · 5 ara pas (tampon karar başına yeniden kullanılır)
            var dbg = OnDecide != null ? new List<(int kind, double u, double mx, double open, double recv)>() : null;
            bool sixYardZone = hx >= L - _c.MatchGoalMouthDepth && Math.Abs(hy - 34) < _c.MatchGoalMouthHalfWidth;   // kale ağzı (kale çizgisine MatchGoalMouthDepth m, orta çizgiden ± MatchGoalMouthHalfWidth m): kalabalıkta da vurur (taban fayda), şut yoksa pas
            bool boxFront = hx >= L - _c.MatchBoxFrontDepth && Math.Abs(hy - 34) < _c.MatchGoalMouthHalfWidth;       // kale önü (kale ağzını da kapsar, MatchBoxFrontDepth m): topla gezinme ve bekleme yok, ceza sahası DIŞINA pas yok — ya şut ya ceza sahasındaki arkadaşa pas (pas yoksa zayıf pozisyonda da vurur)
            bool actNow = false, shotOpt = false, zonePass = false; double runU = 0;   // actNow: sürüş (gezinme) ve bekleme seçenek değil; zonePass: kale önünden ceza sahası içine verilebilecek pas var; runU > 0: bire birde kaleci uzakta — kaleye doğru kısa koşu seçeneği ve faydası
            bool inBoxH = hx > 88.5 && Math.Abs(hy - 34) < 20.16;      // ceza sahası içi: sürüş nadir ve kısa
            bool counter = CounterActive(h.Team);   // geçiş: top yeni kazanıldı (kontra talimatı: pencere 2 / 4 / 6 sn; rakibin bloğu kurulmadıysa 12 sn'ye kadar sürer — CounterActive), ileri seçeneklere prim (düşük presli takımlar kontrayı daha çok sever)
            double cf = counter ? 1.0 + (0.15 + 0.3 * (1 - D.Press)) * (0.5 + 1.0 * D.Counter) : 1.0;   // ileri pas primi: Counter Attack (P 0,3, C 0,85) ×1,49, Control Possession (0,55 / 0,35) ×1,24, Gegenpress ×1,23
            double bk = BreakOn(h.Team) ? BreakAdv(h) : 0;   // KONTRA — BİTİRME: sayı durumu elverişliyken (0,5 / 1) bekleme ve geri pas kısılır, ileri pas / ara pas / sürüş öne alınır (GameConfig.MatchBreak*)
            double cb = counter ? Math.Max(0.5, 1 - 0.5 * (D.Counter - 0.5) * 2) : 1.0;   // geçişte geri pas cezası: Counter Attack ×0,65, Park the Bus ×0,85, Control Possession ×1 — kontra geriye dönmez
            double oppLineH = OffsideLine(h.Team);
            double hiLine = HighLine(oppLineH); bool hlOn = _c.MatchHighLineSpan > 0;   // yüksek hat payı (ara pas / aşırtma)
            double oppLineSeen = oppLineH + Gauss() * (1.3 - 0.6 * h.A.Fm(Attr.Vision) / 20.0);   // pasçının gördüğü hat: ±0,7–1,3 m hata (Vision) — hattın ötesindeki koşucuya da pas çıkabilir (ofsayt); eskiden kusursuz görüyordu
            double thruLine = hlOn ? Math.Max(oppLineH, L / 2) : oppLineH, thruSeen = hlOn ? Math.Max(oppLineSeen, L / 2) : oppLineSeen;   // ara pasın çizgisi: hat orta çizginin gerisindeyse orta çizgi
            double xgH = hx > 66 && !h.Gk ? Xg(h, ChanceType.BoxShot, out _) : 0;   // topu tutanın şut xG'si: daha iyi yerdeki arkadaşa pas kıyası
            double workBox = 1 - D.Shoot;   // şut talimatı: "work into box" 0,9 … "shoot on sight" 0,1
            foreach (var m in t.Pitch)
            {
                if (m == h) continue;
                double d = Dist(h, m);
                if (d < 4 || d > 55) continue;
                if (m.Gk && !(hx < 35 && pressured)) continue;
                double mx = Gx(h.Team, m.X);
                if (mx > L / 2 && mx > Math.Max(hx, oppLineSeen) + 0.3) continue;
                if (mx > L / 2 && mx > Math.Max(hx, oppLineH) + _c.MatchOffsideMaxMargin) continue;   // bariz ofsayttaki arkadaş adres değil (pasçı hattı yanlış görse de): ofsayt kılpayı kalır
                bool lofted = d > 34 - _c.MatchDirectAir * (D.Direct - 0.5);   // direkt oyunda daha kısa mesafeden havadan (28–40 m)
                double open = LaneOpen(h, m, opp, lofted);
                var rp = Nearest(1 - h.Team, m.X, m.Y, 6.0);
                double menAdv = Math.Max(0, opp.Missing - t.Missing) * 0.10;   // eksik rakip: markajcılar daha seyrek, alıcı daha serbest sayılır (uzaklık adam başına ×1,12)
                double recv = rp == null ? 1.0 : 0.30 + 0.25 * D.Risk + (0.70 - 0.25 * D.Risk) * Clamp((Dist(rp, m) * (1 + menAdv) - 2.0) / 4.0, 0, 1);   // alıcı baskısı: 2 m'de markajlı (0,30–0,55), 6 m'de serbest
                if (lofted)
                {
                    // havadan pasta alıcının serbestliği uçuş süresine göre: top 2–3 sn havada kalır, 6 + 6 × uçuş m içindeki rakip (5 m/s ile) inişe yetişir — "boş" uzak kanat adamı top inene kadar kapanır
                    // (ölçü: 46 m'lik kanat değişimlerinin %61'inde inişte 2,5 m'de rakip vardı, kontrol %42)
                    double tf = d / (17.0 * BallK); var rpL = Nearest(1 - h.Team, m.X, m.Y, 6.0 + 6.0 * tf);
                    if (rpL != null) recv = Math.Min(recv, 0.30 + 0.70 * Clamp((Dist(rpL, m) - 2.0 - 5.0 * tf) / 4.0, 0, 1));
                }
                if (mx > 84 && rp != null && Dist(rp, m) < 2.0) recv *= 0.8;
                // sıkışıklık (genişlik talimatı): dar hücumda rakip yarı sahasındaki orta koridor (|y − 34| < 14) kalabalıktır — alıcının serbestliği ×(1 − 0,5 (0,5 − W)⁺) (Very narrow ×0,86, Narrow ×0,92; geniş oyunda ek yok — açılan alan rakip bloğunun genişlemesinden gelir); "play is more congested"
                if (mx > 52.5 && Math.Abs(Gy(h.Team, m.Y) - 34) < 14 && D.Width < 0.5) recv *= 1 - 0.5 * (0.5 - D.Width);
                double prog = (Gx(h.Team, m.X) - hx) / 30.0;
                double pf = 0.52 + (_c.MatchDirectProgress[0] + _c.MatchDirectProgress[1] * D.Direct) * Clamp(prog, -1, 1) + (Gx(h.Team, m.X) > 70 && prog > 0.1 ? 0.10 : 0);   // ilerleme ödülü MatchDirectProgress [taban, pas uzunluğu düğmesiyle artış]: direkt takımda biraz büyük, kısa oynayanda biraz küçük — pas uzunluğu pasın nasıl ileri gittiğini değiştirir, ileri gitme isteğini az oynatır; son üçlüğe ileri pas primli
                // kesme pası (cut-back): kanattan / çizgi dibinden ceza sahası önüne ya da penaltı noktasına gelen arkadaşa yerden geri pas — en iyi pozisyonlardan biri, geri pas cezası yok
                bool cutBack = (hx > 84 && Math.Abs(hy - 34) > 12 || hx > 92 && Math.Abs(hy - 34) > 6) && mx > 76 && mx < 94 && Math.Abs(Gy(h.Team, m.Y) - 34) < 14 && mx < hx && !lofted;   // çizgi dibinden / yarı alandan ceza sahası ortasına geri kesme
                // bırakma (lay-off): ceza sahası içinde baskı altındaki oyuncu (rakip 2,5 m'de) topu ceza yayı / penaltı noktası çevresindeki boş arkadaşa geri bırakır (14 m içinde, 78 m'den ileride, orta çizgiden 16 m içinde): şut ona
                bool layOff = !cutBack && inBoxH && (pressured || xgH < 0.12) && !lofted && mx >= 78 && mx < hx && d <= 14 && Math.Abs(Gy(h.Team, m.Y) - 34) < 16 && (rp == null || Dist(rp, m) > 3.0);   // bırakma: baskı altında ya da zayıf şut yerinde (xG < 0,12), 3 m'de markajcısı olmayan arkadaşa — eskiden yalnız 6 m'de kimse yoksa (kalabalık ceza sahasında hiç çıkmıyordu, forvet her topa vuruyordu)
                if (cutBack || layOff)
                {
                    pf = Math.Max(pf, cutBack ? 0.95 + 0.04 * (0.5 - D.CrossFreq) * 2 : 0.90);   // sabır talimatı (orta sıklığı düğmesi): Work ball into box kesme pasını biraz daha çekici bulur (0,98), Hit early crosses biraz daha az (0,92)
                    // kesme / bırakma hattı: savunmacılar kaleye dönük geri adımdadır, top arkalarından geçer — yetişme payı 1,5 m/s, 1 m'de kapalı 4 m'de açık (normal pas kuralıyla kalabalık ceza sahasında hat hiç açılmıyor, kesme pası hiç çıkmıyordu)
                    double md = GroundLaneMinD(h, _b.X, _b.Y, m.X, m.Y, opp, m, 1.5);
                    open = Math.Max(open, Clamp((md - 1.0) / 3.0, 0, 1));
                }
                // kanat değişimi: boş duran uzak kanattaki arkadaşa (yanal 20 m+, 50 m'ye kadar) havadan pas — kolektif ilerlemenin ana aracı: uzun pas cezası ve havadan cezası hafif (blok topun yanına yığılmışken uzak kanat boştur)
                bool switchPlay = lofted && rp == null && Math.Abs(Gy(h.Team, m.Y) - hy) >= 20 && Math.Abs(Gy(h.Team, m.Y) - 34) > 14 && d <= 50 && mx > 30 && prog > -0.2;
                double distF = switchPlay ? 0.50 : d > 35 ? Math.Max(0.04, (rp == null ? 0.47 : 0.37) + _c.MatchDirectLong * (D.Direct - 0.5)) : d < 10 ? 0.6 + 0.04 * d : 1.0;   // çok kısa pas da, çok uzun pas da az tercih; boş alıcıya uzun pas daha kabul edilir
                double q = 0.75 + 0.25 * m.Comp[(int)Comp.Create] / 20.0;
                if (rp == null && prog > 0.2) pf += 0.10;   // boş duran ileri arkadaş: ilerleme primi (top boşa oynanır, sürülmez)
                double u = open * recv * pf * distF * q;
                if (lofted) { double dl = _c.MatchDirectLoft * (D.Direct - 0.5); u *= Math.Max(0.05, switchPlay ? 0.52 + 0.2 * dl : rp == null ? 0.405 + 0.25 * dl : 0.29 + 0.22 * dl); }
                // Kanat değişimi (yanal 25 m+ havadan): maçta 150'ye çıkıyordu — kura her zayıf seçeneğe ~%1 pay verdiğinden (binlerce karar) "boş" uzak beke 46 m'lik top sürekli kazanıyordu.
                // Kural: takım 40 sn içinde ikinci kanat değişimini seçmez; faydası 0,06'nın altındaki yanal uzun top aday olmaz (yalnız kurayla seçilen); kalanı ×0,6
                if (lofted && Math.Abs(Gy(h.Team, m.Y) - hy) >= 25 && !h.MustPass) { u *= 0.6; if (_tm - t.LastSwitchAt < 40 || u < 0.06) continue; }   // havadan: kanat değişimi ve boş adama uzun top daha kabul edilir, direkt oyun daha da; markajlı adama uzun top nadir
                if (m.Gk) u *= pressured && hx < 30 ? 0.85 : 0.5;   // kaleciye geri pas: baskı altında kendi üçlüğünde doğal çıkış
                if (counter && prog > 0.2) u *= cf; else if (counter && prog < -0.15 && hx < 70) u *= cb;   // geçişte ileri prim / geri ceza (kendi 70 m'sinde)
                if (bk > 0) { if (prog > 0.1) u *= 1 + _c.MatchBreakForward * bk; else if (prog < -0.15 && !cutBack && !layOff) u *= 1 - (1 - _c.MatchBreakBack) * bk; }   // kontra bitirme: ileri pas primi, geri pas cezası (kesme / bırakma hariç)
                if (counter && prog > 0.2 && d > 25) u *= 1 + _c.MatchCounterOutlet * (D.Counter - 0.5) * 2;   // geçişte uzun çıkış pası (25 m+ ileri): Counter-attack'ta ×1,6'ya kadar prim, Hold shape'te ×0,4'e kadar ceza — kazanılan top hemen ileriye / tutulur
                if (prog > 0.27 && hx < 55 && _chain != null && _tm - _chain.StartSecond > 12) u *= 1.25;   // ilerleme dürtüsü: sahiplik 12 sn'yi geçmiş, top hâlâ kendi yarı sahasında — ileri (8 m+) seçeneklere prim (baskı yokken sonsuz top çevirme olmasın)
                if (h.CarryM > 10 && prog > 0.1) u *= 1 + 0.25 * Math.Min(1, (h.CarryM - 10) / 15);   // sürüşten sonra topu bırakma: 10 m'den uzun sürenin ileri pasına +%25'e kadar prim (kolektif oyun)
                if (Math.Abs(Gy(h.Team, m.Y) - 34) > 20 && rp == null && prog > -0.15 && mx > 30) u *= 0.90 + 0.50 * D.Width;   // kanatta boş adam: kanat değişimi / kanada açılma (genişlik düğmesi: Very narrow ×1,00, Normal ×1,13, Very wide ×1,25, Wing Play ×1,30)
                // genişlik talimatı pas uzunluğunda: dar → kısa pas (< 12 m) ×(1 + 0,7 (0,5 − W)) (Very narrow ×1,20), uzun pas (> 25 m) ×(1 − 0,7 (0,5 − W)) (×0,80); geniş tersi (Very wide kısa ×0,87, uzun ×1,13) — "kısa pas seçeneği çok / kanat değişimi zor"
                if (d < 12) u *= 1 + 0.7 * (0.5 - D.Width); else if (d > 25 && !switchPlay) u *= 1 - 0.7 * (0.5 - D.Width);   // kanat değişiminin kendi çarpanı var (yukarıda), iki kez sayılmaz
                if (d < 15 && prog > -0.1) u *= 1 + 0.6 * (0.5 - D.Direct);   // direktlik: kısa oyunda 15 m içindeki geri olmayan pas ×(1 + 0,6 (0,5 − D)) (Much shorter ×1,29, Control Possession ×1,15, Counter Attack ×0,88) — "retain the ball" ama kısa paslarla ilerler, geriye çevirmez
                else if (prog < -0.15 && hx < 60 && D.Direct < 0.5 && !pressured) u *= 1 - 0.5 * (0.5 - D.Direct);   // kısa oyunda baskısız geri pas (5 m+) ×(1 − 0,5 (0,5 − D)) (Much shorter ×0,75): top geriye çevrilip durmaz, kısa adımlarla ilerler
                // hücum odağı talimatı (rakip yarı sahasında): sol / sağ kanat — alıcının yanal konumuna göre ±%25 (çizgide tam); kanatlar / orta — kenardaki alıcı ±%30, ortadaki ∓%30 (aynı çarpan ara pasa da)
                double focusPass = 1.0;
                if (mx > 40 && (D.FocusSide != 0 || D.FocusWide != 0))
                {
                    double my0 = Gy(h.Team, m.Y), lat = Clamp((my0 - 34) / 30.0, -1, 1), wideness = Math.Min(1, Math.Abs(my0 - 34) / 24.0);
                    focusPass = (1 + _c.MatchFocusPass * D.FocusSide * lat) * (1 + _c.MatchFocusWidePass * D.FocusWide * (2 * wideness - 1)); u *= focusPass;
                }
                // İlerlemeden aynı iki oyuncu arasında hemen gidip gelen paslar az değerlidir; baskıdan çıkış hâlâ seçilebilir.
                bool wallRun = m.P.Id == h.ReceivedFrom && _tm < m.RunUntil && Gx(h.Team, m.RunX) > hx + 3 && hx > _c.MatchOneTwoFrom;   // pası veren ver-kaç koşusunda ve koşusu topu tutanın önüne çıkıyor: duvar pası
                if (m.P.Id == h.ReceivedFrom && _tm - h.ReceivedAt < 6 && mx < hx + 3 && !wallRun)
                    u *= pressured ? 0.80 : 0.55;
                // duvar pası: pası veren ver-kaç koşusundaysa ve koşusu topu tutanın önüne çıkıyorsa ona yerden pas × (1 + MatchOneTwoPass) — bir-iki ile ilerlenir, ceza sahasına girilir
                if (wallRun && !lofted) u *= 1 + _c.MatchOneTwoPass;
                // koşu yoluna pas (karar): boşluğa istek koşusu yapan arkadaşa yerden pas × (1 + MatchReqRunPass) — top koşana gider
                if (!lofted && _tm < m.ReqUntil) u *= 1 + _c.MatchReqRunPass;
                // Ceza sahası çevresinde arkadaşa pas ("topu ceza sahasında işle"): son üçlükte 22 m içindeki, 78 m'den ilerideki arkadaşın yerindeki xG topu tutanınkinin en az %45'iyse (talimata göre %33–57) pasın faydası alıcının ŞUT faydasıyla yarışır
                // (daha iyi yerdeyse — ×1,15+ — tam, benzer yerdeyse (%70+) ×0,75, daha geride / dar açıdaysa ×0,55: penaltı noktasına geri bırakma, yan pas) — 1,3 × xG_alıcı × hat (kesme pası hat kuralı: savunmacılar geri adımda, 1 m'de kapalı 4 m'de açık)
                // × (0,55 + 0,45 × alıcı serbestliği) × (0,7 + 0,8 × work-into-box). Geri pas yasağından muaf (ceza sahası içinden penaltı noktasına / ceza yayına bırakma). Şut talimatı: "work into box" ×1,42, normal ×1,1, "shoot on sight" ×0,78.
                // Eskiden ceza sahası çevresindeki yan pas ilerleme getirmediğinden faydası ~0,1'de kalıyor, kalabalıkta hat açıklığı 0,08'in altında kalınca aday bile olmuyor, şut (1,3 × xG + 0,07) hep kazanıyordu: forvet her girişte vuruyordu.
                bool boxPass = false;
                if (xgH > 0 && mx > 78 && !lofted && d <= 22 && !m.Gk)
                {
                    double xgM = Xg(m, ChanceType.BoxShot, out _);
                    if (xgM > Math.Max(0.04, xgH * (0.6 - 0.3 * workBox)))   // eşik şut talimatıyla: normal %45, "work into box" %33 (geri bırakma da olur), "shoot on sight" %57
                    {
                        double openB = Math.Max(open, Clamp((GroundLaneMinD(h, _b.X, _b.Y, m.X, m.Y, opp, m, 1.5) - 1.0) / 3.0, 0, 1));
                        double rel = xgM >= xgH * 1.15 ? 1.0 : xgM >= xgH * 0.7 ? 0.75 : 0.55;
                        double rowBias = m.Row == 0 ? 0.75 : m.Row == 1 ? 1.15 : 1.3;   // ceza sahasına pas: geç gelen hücum ortası / orta saha da adres olsun — forvet ×0,75, hücum ortası / kanat ×1,15, orta saha ×1,3 (goller tek forvete yığılmasın)
                        u = Math.Max(u, 1.3 * xgM * openB * (0.55 + 0.45 * recv) * (0.7 + 0.8 * workBox) * rel * rowBias * Math.Min(2.0, 1 / shareK)); open = openB; boxPass = true;   // çok şut atan (şut payı freni) arkadaşına bırakır: bırakma / yan pas ×(1/fren), en çok ×2
                    }
                }
                // Son 29 m'den (ceza sahası önü ve içi) tam geriye pas yok: geriye 3 m'den fazla ve yana açılmadan (geri > yan) gelen adrese pas verilmez — yana, çapraz ileri ya da şut;
                // kesme pası (çizgi dibinden ceza sahası önüne) ayrıdır. Ceza sahası önünde baskı altındaysa son çare olarak ×0,25; ceza sahası içinden hiç.
                double dxp = mx - hx, dyp = Math.Abs(Gy(h.Team, m.Y) - hy);
                if (hx > 80 && dxp < -3 && dyp < -dxp && !cutBack && !layOff && !boxPass) { if (hx >= 88 || !pressured) continue; u *= 0.25; }
                if (hx > 80 && dxp < -12 && !cutBack && !h.MustPass) continue;   // son 25 m'den 12 m'den fazla geriye pas yok (baskıda da): ceza sahası kenarından 30 m geriye, uzak kanattaki arkadaşa pas atılıyordu — bırakma yakındakine (lay-off), uzağa değil
                // Ceza sahası içinden uzağa pas yok: ya şut, ya orta, ya 28 m içindeki ve 72 m'den ilerideki arkadaşa (kesme pası, ceza sahası önüne bırakma) — ceza sahasından ta geriye, orta sahaya pas yok; havadan pas da yok (orta ayrı seçenek)
                if (inBoxH && (mx < 72 || d > 28 || lofted) && !layOff) continue;
                if (boxFront && (mx < 88.5 || Math.Abs(Gy(h.Team, m.Y) - 34) > 20.16 || d > _c.MatchGoalMouthPassDist)) continue;   // kale önünden ceza sahası DIŞINA pas yok: ya şut ya ceza sahası içindeki yakın arkadaşa (MatchGoalMouthPassDist m içinde)
                if (hx > 76 && dxp >= -3 && dxp < 6 && dyp > 6) u *= 1.3 + 0.3 * (D.Patience - 0.5) * 2;   // yana / çapraz pas: top çevrilir, kalabalığa şut ya da orta zorlanmaz — sabır talimatı: Work ball into box ×1,6 (topu tutar, fırsat kollar), Standard ×1,3, Hit early crosses ×1,0
                // Kapalı bir yerden pas, yalnızca seçenek sayısı çok olduğu için kura kazanmasın.
                if (lofted || open > 0.08) { options.Add((0, m, lofted, u)); if (OnDecide != null) dbg.Add((0, u, mx, cutBack || layOff ? -open : open, recv)); }   // ayıklama: kesme / bırakma adayında açıklık eksi işaretli
                // ara pas: hatta yapışmış ileri oyuncuya hattın arkasına (koşuyla buluşur); risk hız ve hat açıklığıyla
                // YÜKSEK HAT: hat orta çizginin gerisindeyse geçerli çizgi orta çizgidir (kendi yarısındaki koşucu ofsayt olmaz); hat yüksekse (HighLine) daha derindeki koşucu, daha uzaktan, daha uzun koşu payıyla
                if ((m.Row <= 1 || m.WideAtt) && mx > 30 && mx < 97 && mx >= thruLine - 6 - _c.MatchHighLineDepth * hiLine && mx <= thruSeen + 0.3 && mx > hx + 3 && d < 42 + _c.MatchHighLineReach * hiLine)
                {
                    double run = ThroughRun(mx, hiLine);
                    double gx2 = Gx(h.Team, mx + run), gy2 = m.Y;
                    double openT = LaneOpenTo(h, gx2, gy2, opp, 1.0, true);   // ara pas hattı: hattaki savunmacılar topa dönük ve geri adımda, yetişme payı saniyede 1 m (normal pasta 4) — eski payla hattın arası hiç açılmıyor, maçta 1 yerden ara pas oluyordu; kesme uçuşta fiziksel olarak çözülür
                    double pace = 0.6 + 0.4 * m.Comp[(int)Comp.Pace] / 20.0;
                    double gate = 0.45 - 0.25 * D.Risk; bool chip = openT < gate && oppLineH < 72 && d > 15 && d < 36 + _c.MatchHighLineReach * hiLine && run >= 6;   // hat kapalıysa ve hattın arkasında alan varsa: aşırtma (havadan, kesilemez; alıcı koşarak alır); 36 m'den uzağa ve hattın arkasında 6 m'den az yer varken aşırtılmaz
                    // aşırtma bir yarış: alıcının dibindeki (6 m) rakip yarışa önde başlar — 1 m'de ×0,25, 5 m'de serbest; koşuda olan alıcı (ileri 2 m/s+) ×1,3, duran ×0,45 — duran forvete aşırtma nadir; taban 0,22 (0,35'te maçta 22 aşırtma oluyordu, hedef ~12)
                    var rpT = Nearest(1 - h.Team, m.X, m.Y, 6.0);
                    double chipF = !chip ? 1.0 : (rpT == null ? 1.0 : Clamp((Dist(rpT, m) - 1.0) / 4.0, 0.25, 1.0)) * ((m.VX * (h.Team == 0 ? 1 : -1)) > 2.0 ? 1.3 : 0.45);
                    double ut = (chip ? 0.22 : openT < gate ? 0 : 0.85 * openT) * chipF * pace * (0.48 + 0.27 * Math.Min(1, (mx + run - 60) / 40)) * cf * (0.8 + 0.2 * h.Comp[(int)Comp.Create] / 20.0) * (0.7 + 0.6 * D.Risk) * (chip ? 0.8 + 0.2 * h.Comp[(int)Comp.BuildUp] / 20.0 : 1.0) * (m.Row == 0 ? 0.75 : 1.25);   // ara pas: kanat / hücum ortasının koşusu da adres (forvet ×0,75, diğerleri ×1,25)
                    ut *= focusPass * (0.7 + 0.6 * D.Reception) * (1 + _c.MatchHighLineUrge * hiLine);   // hücum odağı: ara pas da odak alanındaki koşucuya (orta koridor / kanat); pas alımı: Pass to feet ×0,7 (az ara pas), Pass into space ×1,3; yüksek hattın arkası: × (1 + MatchHighLineUrge × pay)
                    if (bk > 0) ut *= 1 + _c.MatchBreakForward * bk;   // kontra bitirme: ara pas primi
                    if (ut > 0) options.Add((5, m, chip, ut));
                }
            }
            // Taşıma: sabit 10 m ileri değil, açık bir koridora kısa koşu.
            var carry = CarryPoint(h, opp);
            // Sürüş uzunluğu: her oyuncunun doğal sürüş payı vardır (12 + 10 × taşıma/20 + 8 × risk m; kontrada +8) — yarısına kadar tam, sonra sürüş seçeneği eriyip pas öne geçer (taban 0,25):
            // tek oyuncu orta sahadan ceza sahasına 60 m sürmez, top arkadaşa oynanır. Peşindeki rakipler (4,5 m içinde, geride) sürüşü ayrıca caydırır (her biri −%15, en çok iki).
            double hTire = Tire(h);
            double carryCap = ((12 + 10 * h.Comp[(int)Comp.Carry] / 20.0 + 8 * D.Risk) * (hx > 52 && (h.Row <= 1 || h.WideAtt) ? 1.4 : 1.0) * (0.8 + 0.4 * D.Dribble) + (counter ? 4 + 8 * D.Counter : 0)) * (1 - 0.35 * hTire);   // yorgun oyuncu daha kısa sürer (pay −%35'e kadar), topu daha erken bırakır   // çalım talimatı: sürüş payı ×0,84 (Discourage) – 1,16 (Encourage)   // rakip yarı sahasındaki ileri oyuncu (kanat / forvet) daha uzun sürer (×1,4): kanat koşusu kalır, orta sahadan 60 m koşu kalmaz
            double carryFade = h.CarryM <= 0.5 * carryCap ? 1.0 : Clamp(1 - (h.CarryM - 0.5 * carryCap) / carryCap, carry.space > 0.6 ? 0.45 : 0.25, 1);   // önü açıkken (alan > 0,6) sürüş payı erise de taban 0,45: boş alanda duran / sürüklenen sürücü olmaz — pas yoksa koşu sürer
            int chasers = 0; foreach (var o in opp.Pitch) if (!o.Gk && Gx(h.Team, o.X) < hx && Dist(o, h) < 4.5) chasers++;
            {
                double u = (0.14 + 0.46 * carry.space + 0.30 * Math.Max(0, carry.space - 0.6) / 0.4) * (0.55 + 0.45 * h.Comp[(int)Comp.Carry] / 20.0)   // önü boşsa (alan > 0,6) sürüş güçlü seçenek
                    * (hx < 85 ? 1.0 : sixYardZone ? 0.1 : inBoxH ? 0.2 : Math.Abs(hy - 34) > 14 && hx < 96 ? 0.9 : 0.5) * (counter ? 0.9 + 0.25 * cf : 1.0) * (hx < 35 ? 0.8 + 0.4 * D.Risk : 1.0)   /* ceza sahası içinde sürüş nadir, altıpasta neredeyse hiç: tek dokunuş ya şut ya pas; kanattan çizgi dibine sürüş serbest (kesme pası için) */
                    * (Math.Abs(hy - 34) > 20 && hx > 40 && carry.space > 0.5 ? 1.0 + 0.35 * D.Width : 1.0)   // kanatta önü açık oyuncu çizgi boyunca sürer
                    * carryFade * (1 - 0.15 * Math.Min(2, chasers)) * (1 - 0.25 * hTire);   // yorgun oyuncu sürmeyi daha az seçer (−%25'e kadar): pas öne geçer
                if (_restart == Restart.None && _b.Holder == h && h.Gk) u = 0.02;
                u *= 0.75 + 0.5 * D.Dribble;   // çalım talimatı: taşıma faydası ×0,80 (Discourage) … ×1,20 (Encourage)
                // ÖNÜ KAPALIYKEN PAS (karar): en açık koridor da darsa (alan < MatchCarryTightSpace: rakip yola 1 + 3,5 × alan m'den yakın) sürüş faydası düşer — alan 0'da × MatchCarryTightK × (0,7 + 0,6 × Dribbling/20),
                // eşiğe doğru 1'e çıkar: sürücü iki rakibin arasına dalmak yerine topu arkadaşına oynar (iyi çalımcı daha az çekinir). ART ARDA: bu sahiplikte geçtiği her rakip sürüş faydasını × MatchCarryAfterBeat yapar.
                if (_c.MatchCarryTightSpace > 0 && carry.space < _c.MatchCarryTightSpace) { double tk = Clamp(_c.MatchCarryTightK * (0.7 + 0.6 * h.A.Fm(Attr.Dribbling) / 20.0), 0, 1); u *= tk + (1 - tk) * carry.space / _c.MatchCarryTightSpace; }
                if (h.BeatN > 0) u *= Math.Pow(Clamp(_c.MatchCarryAfterBeat, 0, 1), h.BeatN);
                if (bk > 0 && carry.space > 0.4) u *= 1 + _c.MatchBreakForward * bk;   // kontra bitirme: önü açıkken sürüş primi
                if (hx > 40 && InFocus(t, h)) u *= 1 + _c.MatchFocusCarry;   // hücum odağı: odak alanındaki oyuncu rakip yarı sahasında daha çok sürer (×1,15) — hücum sorumluluğu
                options.Add((1, null, false, u));
            }
            // şut
            if (hx > 66 && !h.Gk)
            {
                double dgoal = Dist(hx, hy, L, 34);
                bool oneOnOne = IsOneOnOne(h, hx, dgoal);
                double xg = Xg(h, oneOnOne ? ChanceType.OneOnOne : ChanceType.BoxShot, out _);
                double shotAng = Math.Abs(DMath.Atan2(GoalY1 - hy, L - hx) - DMath.Atan2(GoalY0 - hy, L - hx)) * 180 / Math.PI;   // kale açısı: 10°'nin altından (çizgi dibi, köşe) şut seçeneği yok — kesme pası / orta
                // zayıf pozisyondan şut yok (xG < 0,06): top çevrilir — baskı altında 0,03'e kadar iner; uzaktan şut (20 m üstü) ayrı: xG tabanında da denenir, sıklığı risk düğmesinden
                // içeri kırma şutu: kanat hücumcusu yarı alanda (orta çizgiye 5–20 m), kaleye 14–26 m, 78 m'den ileride, baskısız, topu sürerek (3 m+) ya da yeni (2 sn) almışken — Salah / Saka tipi ters kanat vuruşu; eşik 0,35 × şut eşiği (0,067; 18 m'den uzakta uzaktan şut eşiği de geçerli), faydası uzaktan şut / bitiricilik niteliğiyle (aşağıda)
                bool cutIn = h.WideAtt && (pressOpp == null || Dist(pressOpp, h) >= 1.8) && dgoal >= 14 && dgoal <= 25 && Math.Abs(hy - 34) >= 4 && Math.Abs(hy - 34) <= 20 && hx >= 76 && (h.CarryM > 3 || _tm - h.ReceivedAt < 2.5);
                double capK = 1.0;   // kapanmış savunmaya karşı şut tavanı çarpanı (aşağıda)
                double q0 = _c.MatchShotXgMin;   // şut seçimi tabanı (0,19): ceza sahasında baskısız; baskıda ×0,7, içeri kırmada ×0,35, altıpasta ×0,3; uzaktan şut (18 m+) ayrı eşikle (MatchLongShotXgMin) — zayıf pozisyonda top çevrilir (eskiden 0,08 / 0,045 / 0,025 / 0,02 / 0,03: takım başına 33 şut, 20'si xG < 0,05)
                // KAPANMIŞ SAVUNMAYA KARŞI ŞUT TAVANI (tek taraflı maç): takımın şutu maçın o anına göre olağan hızı (MatchShotCapPace / 90 dk + MatchShotCapSlack) aştıysa ve rakip ceza sahası bölgesine kapanmışsa
                // (Packed ≥ MatchPackedFrom; MatchPackedSpan oyuncuda tam) şut eşiği × (1 + MatchShotCapK × fazla şut (en çok MatchShotCapMax) × kapanma payı): kalabalığın içinden zayıf pozisyona vurulmaz, top çevrilir. Bire birde yok.
                if (_c.MatchShotCapK > 0 && !oneOnOne)
                {
                    double excess = t.Stats.Shots - _c.MatchShotCapSlack - _c.MatchShotCapPace * _tm / 5400.0;
                    if (excess > 0) { double pk = Clamp((Packed(h.Team) - _c.MatchPackedFrom) / Math.Max(0.5, _c.MatchPackedSpan), 0, 1); if (pk > 0) { capK = 1 + _c.MatchShotCapK * Math.Min(excess, _c.MatchShotCapMax) * pk; q0 *= capK; } }
                }
                if (shareK < 1) q0 /= shareK;   // şut payı freni: eşik yükselir (3. şut 0,25 · 4. 0,34 · 5. 0,45) — zayıf pozisyondan vurmaz, topu çevirir (yalnız seçenek faydasını düşürmek işe yaramıyordu: ceza sahasında şut çoğu kez tek seçenek)
                if (boxFront) foreach (var o in options) if (o.kind == 0 && o.u >= 0.02) { zonePass = true; break; }   // kale önünde ceza sahası içine verilebilecek pas var mı
                if (dgoal < 34 && shotAng >= 10 && (sixYardZone && xg >= 0.3 * q0 || boxFront && !zonePass || xg >= q0 || pressured && xg >= 0.7 * q0 || dgoal > 18 && xg >= _c.MatchLongShotXgMin * (1 - 0.6 * Clamp((dgoal - 20) / 10.0, 0, 1)) * (shareK < 1 ? 1 / shareK : 1) * (1 + (capK - 1) * _c.MatchShotCapLong) || cutIn && xg >= 0.35 * q0))   /* uzaktan şut (18 m+) kendi eşiğiyle (MatchLongShotXgMin; 20 m'den 30 m'ye ×1 → ×0,4: uzaklaştıkça xG doğal olarak düşer, 25–28 m'den de denenir): ceza sahası eşiği yükselince uzaktan şut azalmasın */   /* altıpas çevresinde eşik düşük (×0,3): kalabalıkta bile şut seçenek */
                {
                    double u = 1.3 * xg * (dgoal > 22 ? (0.5 + D.Risk) * Math.Max(0.05, 1 + _c.MatchLongShotWill * (D.LongShot - 0.5)) : 1.0) + (hx > 88 ? 0.015 : 0)   /* uzaktan şut talimatı (Shots from distance): 22 m'den uzak şut ×0,4 (Discourage) … ×1,6 (Encourage); ceza sahası içi sabır talimatından */   /* sabit primler yarıya (0,03 / 0,04 → 0,015 / 0,02): zayıf pozisyonu cazip yapıyorlardı */   /* topu tutan artık durmadığından pozisyona daha çok giriyor; şut eşiği buna göre; şut talimatı uzaktan şutu ×0,4 (ceza sahasına kadar taşı) … ×1,6 (gör-vur) */
                        + (!pressured && dgoal < 24 ? 0.02 : 0)   /* "daha iyi seçenek yok" primi yok: zayıf pozisyonda top çevrilir */
                        + (!pressured && dgoal > 20 ? 0.02 * D.Risk * 2 * D.LongShot : 0)   /* uzaktan şut: baskısız oyuncu 20–34 m'den risk düğmesiyle dener (şut talimatı 0 … ×2) */
                        + (!pressured && dgoal >= 18 && dgoal <= 30 && Math.Abs(hy - 34) < 16 ? 0.16 * Math.Pow(Clamp((h.Comp[(int)Comp.LongShot] - 8) / 10.0, 0, 1), 2) * (0.5 + D.LongShot) : 0);   /* uzaktan şut yeteneği: ceza yayı önünde baskısız, orta koridorda, Long Shots 18+ olan 0,035'e kadar prim — orta saha oyuncuları da gol atar (eskiden uzaktan gol %0) */
                    if (dgoal > 18 && xg < 0.10) { u *= D.LongShot <= 0.5 ? 0.2 + 1.6 * D.LongShot : 1 + 2.0 * (D.LongShot - 0.5); if (!pressured && dgoal < 30) u += _c.MatchLongShotBonus * Math.Max(0, D.LongShot - 0.5) * 2; }   /* zayıf pozisyon (ceza sahası çizgisi dışı / açısı dar, xG < 0,10): "ceza sahasına kadar taşı" ×0,36, "gör-vur" ×1,8 ve baskısız 30 m içinde + 0,05 fayda */
                    // ceza sahası içinden zayıf şut (xG < 0,15; altıpas dışı, kesme pasına geliş değil): ×0,8, "work into box" talimatında ×0,6 (yan pas / bırakma öne geçer), "shoot on sight"ta ×1,0 — her girişte vurma yok, belli bir oranda top çevrilir
                    double early = D.Patience < 0.5 ? 1 + 0.6 * (0.5 - D.Patience) * 2 : 1.0;   // sabır talimatı Hit early crosses: ceza sahasındaki yarım pozisyona da vurur (×1,6) — çok şut, düşük kalite (FM: "chances of lower quality on average")
                    if (dgoal > 18 && !cutIn) u *= _c.MatchLongShotUrge;   // uzaktan şut isteği (18 m+): şut hacminin ceza sahası dışına düşen payı
                    if (dgoal <= 18 && !sixYardZone) u *= xg < 0.18 ? 0.9 * Clamp(Math.Pow(xg / 0.18, 1.5), 0.08, 1) * (1.3 - 0.6 * workBox) * early : 1.15 - 0.3 * workBox;   // xG'ye göre 1,5. kuvvet (0,05'te ×0,13, 0,10'da ×0,37; eskiden tabanı 0,25)   // iyi pozisyonda da talimat payı: "work into box" ×0,88, "shoot on sight" ×1,12
                    shotOpt = true;
                    if (sixYardZone) u = Math.Max(u, 0.30 * shareK * Clamp(shotAng / 25.0, 0.4, 1));   /* kale önünde kalabalıkta da vurur: taban fayda (dar açıda ×0,4'e kadar küçülür — çizgi dibinden içerideki arkadaşa pas öne geçer) — top sürülmez, oyalanılmaz */
                    if (cutIn) { double sk = Math.Max(h.Comp[(int)Comp.LongShot], h.Comp[(int)Comp.Finish]); u = Math.Max(u, (0.28 + 0.30 * Clamp((sk - 10) / 8.0, 0, 1)) * (0.6 + 0.8 * D.LongShot) * Clamp(xg / 0.05, 0.5, 1.2) * (dgoal > 19 && carry.space > 0.6 ? 0.5 : 1.0)); }   // önü açıkken (koridor alanı > 0,6) 19 m'den uzaktan vurmaz, biraz daha sokulur   // içeri kırma şutu: nitelik 10'da 0,28, 18'de 0,58 (şut talimatı ×0,68–1,32; xG 0,03'te ×0,6, 0,06+'da ×1,2) — kanat çizgi dibine inmek yerine yarı alandan vurur
                    // kesme pasına / bırakmaya gelişine vuruş: çizgi dibinden (84 m+, dışarıdan) geriye gelen pası ya da ceza sahasından bırakılan topu 2 sn içinde alan oyuncu, kaleye 22 m içindeyse ilk dokunuşta vurur (×2,5, en az 0,35) — top yeniden çevrilmez
                    bool setUp = _tm - h.ReceivedAt < 2.0 && h.AssistFromX > 0 && h.AssistFromX > hx + 1 && dgoal < 22 && (h.AssistFromX > 84 && Math.Abs(h.AssistFromY - 34) > 12 || h.AssistFromX > 88.5 && Math.Abs(h.AssistFromY - 34) < 20.16);
                    if (setUp) u = Math.Max(u * 2.5, 0.35 * shareK);
                    if (capK > 1) u /= 1 + (capK - 1) * _c.MatchShotCapUrge;   // şut tavanı: eşikten geçen şutun (içeri kırma, altıpas tabanı, gelişine vuruş dâhil) faydası da düşer — pas / sürüş öne geçer
                    if (oneOnOne)
                    {   // bire bir: kaleci vuruş mesafesine (MatchOneOnOneShootDist, karar başına kurayla) girdiyse hemen vurur — dibine kadar sokulmaz; kaleci daha uzaktaysa ve kaleye MatchOneOnOneRunFrom m'den uzaksa kaleye koşar (0,5 sn sonra yeniden bakar)
                        u = Math.Max(u * 1.3, 0.40); actNow = true;
                        var gkO = opp.Gk; bool gkAhead = gkO != null && gkO.OnPitch && Gx(h.Team, gkO.X) > hx;
                        if (gkAhead && Dist(gkO, h) <= Range(_c.MatchOneOnOneShootDist, 0)) u = Math.Max(u, 1.0);
                        else if (gkAhead && dgoal > _c.MatchOneOnOneRunFrom) runU = _c.MatchOneOnOneRunUrge;
                    }
                    // Şut payı freni: şut seçeneğinin faydası × çarpan — pas / orta / taşıma öne geçer (bire bir muaf; altıpas ve kesme pasına gelişin tabanı yukarıda küçüldü)
                    if (!oneOnOne && shareK < 1) { u *= shareK; if (Diag) DbgP(h, 13); }   // bire bir muaf; altıpas ve kesme pasına gelişin tabanı da yukarıda küçüldü
                    if (Diag) { if (oneOnOne) DbgP(h, 5); if (sixYardZone) DbgP(h, 11); if (setUp) DbgP(h, 12); }
                    options.Add((2, null, false, u));
                }
            }
            // orta: kanattan son üçlükte
            double cfk = (D.CrossFreq - 0.5) * 2;   // orta sıklığı düğmesi (sabır talimatından) −0,8 (Work ball into box) … +0,8 (Hit early crosses): erken orta daha geriden (63 m) ve daha içeriden, erken ortayı (68–88 m) sever; Work ball into box ancak 73 m'den ileride ve neredeyse yalnız çizgi dibinden
            if (hx > 68 - 6 * cfk && Math.Abs(hy - 34) > 14 - 2 * cfk && !h.Gk)
            {
                int inBox = 0; foreach (var p in t.Pitch) if (p != h && Gx(h.Team, p.X) > 84 && Math.Abs(Gy(h.Team, p.Y) - 34) < 20) inBox++;
                if (inBox > 0) options.Add((4, null, true, 0.8 * (0.07 + 0.035 * Math.Min(3, inBox) + 0.09 * h.Comp[(int)Comp.Cross] / 20.0) * (0.5 + 1.0 * D.Width) * (0.1 + 1.8 * D.CrossFreq) * (hx > 88 ? 1.0 : hx > 78 ? 0.8 + 0.1 * cfk : 0.5 + 0.2 * cfk)));   // orta talimatı ×0,28 (Fewer) … ×1,72 (More); ×0,6 … ×1,4 ile orta sayısı yalnız ±%10 oynuyordu   // ×0,8: kanat değişimi kısılınca kanattaki oyuncu daha çok orta açıyordu (takım başına 28–41 → hedef 22–30)   // orta talimatı ×0,5 … ×1,5   // erken orta daha az: çizgi dibine inmek ve kesme pası da seçenek   /* orta: kanat oyuncusu artık çizgiye daha çok iniyor (gövde engeli); fayda düşürüldü, maçta ~25–30 orta */   // erken orta (68–78 m) daha az tercih
            }
            // uzaklaştırma: kendi üçlüğünde baskı altında uzun top ileri
            if (hx < 30 && pressured && !h.Gk)
            {
                PS fw = null; double fwx = 0; foreach (var p in t.Pitch) { if (p.Gk || p == h) continue; double x = Gx(h.Team, p.X); if (x > L / 2 && x > Math.Min(oppLineSeen + 0.3, oppLineH + _c.MatchOffsideMaxMargin)) continue; if (fw == null || x > fwx) { fw = p; fwx = x; } }   // en ileri (eşitlikte sıradaki ilk) — hattın ötesinde kalmış forvete vurulmaz (eskiden en ileri oyuncu 3–7 m ofsayttayken de adresti)
                if (fw != null) options.Add((0, fw, true, 0.45 + 0.45 * D.Direct));   // baskı altında kendi üçlüğünde uzun top: top kaybından iyidir
            }
            // kaleci dağıtımı: kısa seçenek boşsa (25 m içinde, 6 m'de rakip yok) kısa; değilse orta üçlükteki en iyi kafacıya uzun (Direct uzunu sever)
            if (h.Gk)
            {
                bool shortFree = false; foreach (var m in t.Pitch) if (m != h && Dist(h, m) < 25 && Nearest(1 - h.Team, m.X, m.Y, 6.0) == null) { shortFree = true; break; }
                var gc = _gkCand; gc.Clear(); var gk2 = _gkKey; gk2.Clear();
                bool noOff = _gkKick == h;   // kale vuruşunda ofsayt yoktur
                foreach (var m in t.Pitch) { if (m == h || m.Gk) continue; double x = Gx(h.Team, m.X); if (!noOff && x > L / 2 && x > Math.Min(oppLineSeen + 0.3, oppLineH + _c.MatchOffsideMaxMargin)) continue; if (x > 30 && x < 78) { gc.Add(m); gk2.Add(-x); } }
                SortByKey(gc, gk2);   // en ileriden geriye (kararlı)
                PS target = null; double tbest = 0; for (int k = 0; k < gc.Count && k < 4; k++) { double v = gc[k].Comp[(int)Comp.Aerial] + gc[k].Comp[(int)Comp.Heading]; if (target == null || v > tbest) { target = gc[k]; tbest = v; } }   // en ileri dört oyuncudan en iyi kafacı
                bool gkRestart = _restart == Restart.GoalKick || _tm - h.ReceivedAt < 3.0 && h.ReceivedFrom < 0;   // kale vuruşu ya da elindeki top (kurtarış sonrası degaj)
                bool gkPressed = Nearest(1 - h.Team, h.X, h.Y, 10.0) != null;
                if (target != null) options.Add((0, target, true, (gkRestart ? 0.52 : 0.42) + _c.MatchDirectKeeper * (D.Direct - 0.5) + (shortFree ? 0 : 0.35) + (gkPressed ? 0.30 : 0)));   // degaj: kale vuruşunda ve elindeki topta uzun seçenek güçlü (direktlik), kısa adres yoksa ya da baskı varsa kesin
            }
            if (boxFront && (shotOpt || zonePass)) actNow = true;   // kale önü: şut ya da ceza sahası içine pas varken gezinme ve bekleme yok (ikisi de yoksa — çizgi dibinde dar açı, yanında kimse yok — sürer)
            if (actNow) options.RemoveAll(o => o.kind == 1);   // kale önünde / bire birde topla gezinme yok
            if (runU > 0) options.Add((1, null, true, runU));   // kaleye koşu (taşıma seçeneği; "lofted" işareti = hedef kale ortası yönü)
            double twD = Tw(h.Team);
            double wait = (sixYardZone ? 0.02 : hx >= 88 ? 0.08 : pressured ? (hx > 76 ? 0.10 : 0.06) : (hx > 76 ? 0.30 : 0.20)) * (1 + _c.MatchTimeWasteHold * Math.Max(0, twD - 0.5) * 2 - 0.4 * Math.Max(0, 0.5 - twD) * 2) * Math.Max(0.1, 1 - _c.MatchTempoWait * (D.Tempo - 0.5) * 2);   // tempo: düşük tempoda bekleme ×1,7'ye kadar (topta oyalanma), yüksekte ×0,3'e kadar   // zaman geçirme: bekleme ×2,0 (More often) … ×0,6 (etkin değer 0)   // son 29 m'de geri pas yok: açılan yoksa topla yana sürüklenir, zorlama şut atmaz; ceza sahası içinde oyalanma yok
            if (carry.space > 0.6 && hx > 40 && !inBoxH) wait *= 0.25;   // önü boş sürücü beklemez / sürüklenmez: ya koşar ya oynar (gerçek maçta boş alanda duran yok)
            if (bk > 0) wait *= _c.MatchBreakHold;   // kontra: topla beklenmez (akış kesilmez) — sayı durumundan bağımsız
            if (!actNow) options.Add((3, null, false, wait));   // bekleme: baskı altında neredeyse hiç; kale önünde / bire birde şut ya da pas varken hiç
            // Duran top vurucusu (taç, serbest vuruş, kale vuruşu) topu sürerek, bekleyerek ya da şutla başlayamaz: yalnız pas / ara pas / orta / degaj; hiç pas adayı yoksa en yakın arkadaşa
            if (h.MustPass)
            {
                options.RemoveAll(o => o.kind == 1 || o.kind == 2 || o.kind == 3);
                if (options.Count == 0) { PS nm = null; double nd = 0; foreach (var m in t.Pitch) { if (m == h || m.Gk) continue; double dd = Dist(m, h); if (nm == null || dd < nd) { nm = m; nd = dd; } } if (nm != null) options.Add((0, nm, Dist(nm, h) > 30, 0.3)); }
            }
            // Pas seçenekleri en iyi dörde indirilir: sekiz güvenli pas tek taşıma / şut seçeneğine sekiz oyla üstün gelmesin.
            {   // faydaya göre (azalan, eşitlikte giriş sırası — OrderByDescending gibi) ilk dört pas / ara pas kalır, gerisi çıkar; seçeneklerin sırası korunur
                var pi = _passIdx; pi.Clear(); var pk = _passKey; pk.Clear();
                for (int i = 0; i < options.Count; i++) if (options[i].kind == 0 || options[i].kind == 5) { pi.Add(i); pk.Add(-options[i].u); }
                if (pi.Count > 4)
                {
                    SortByKey(pi, pk);
                    if (_drop.Length < options.Count) _drop = new bool[options.Count * 2];
                    Array.Clear(_drop, 0, options.Count); for (int k = 4; k < pi.Count; k++) _drop[pi[k]] = true;
                    int wpos = 0; for (int i = 0; i < options.Count; i++) if (!_drop[i]) options[wpos++] = options[i];
                    options.RemoveRange(wpos, options.Count - wpos);
                }
            }
            if (options.Count == 0) options.Add((3, null, false, wait));   // güvence: seçeneksiz kalınmaz (pas verecek arkadaş yoksa bekler)
            double bestU = wait; foreach (var o in options) if (o.u > bestU) bestU = o.u;
            // Taban: 0,02'nin altındaki pas / ara pas / orta seçeneği kuraya girmez — bütün faydalar küçükken (ceza sahası kenarında baskıda: şut 0,05, bekleme 0,10) 0,01'lik saçma pas sıcaklık 0,12'yle %15 pay alıyordu.
            // (En iyinin %20'si gibi göreli taban denendi: hücumu keskinleştirdi — şut 23,5 → 30,5, gol 2,8 → 3,8 / maç — vazgeçildi; mutlak 0,02 tabanı yalnız saçmayı eler.)
            bool anyKeep = false; if (options.Count > 1) foreach (var o in options) if (!((o.kind == 0 || o.kind == 4 || o.kind == 5) && o.u < 0.02)) { anyKeep = true; break; }
            if (anyKeep) options.RemoveAll(o => (o.kind == 0 || o.kind == 4 || o.kind == 5) && o.u < 0.02);   // en az bir seçenek kalır (duran top vurucusunda yalnız paslar var)
            // tempo: yüksek tempoda seçim aceleci (kura sıcaklığı ×1,4'e kadar — en iyi seçenek yerine eldekine oynar), düşükte seçici (×0,6'ya kadar)
            double tmp = 0.12 * (1 + 0.4 * (D.Tempo - 0.5) * 2), sum = 0; if (_wBuf.Length < options.Count) _wBuf = new double[options.Count * 2]; var w = _wBuf;
            for (int i = 0; i < options.Count; i++) { w[i] = DMath.Exp((options[i].u - bestU) / tmp); sum += w[i]; }
            double r = Rnd() * sum; int pick = options.Count - 1;
            for (int i = 0; i < options.Count; i++) { r -= w[i]; if (r <= 0) { pick = i; break; } }
            var o2 = options[pick];
            if (Diag && h.WideAtt && hx > 68)
            {   // ölçüm: kanat hücumcusunun son üçlükteki kararları — bölge (0 kenar |y−34| > 20 · 1 yarı alan 12–20 · 2 orta < 12) × tür (0 pas 1 taşıma 2 şut 3 bekleme 4 orta 5 ara pas), şut seçeneği var mıydı, baskı
                int zone = Math.Abs(hy - 34) > 20 ? 0 : Math.Abs(hy - 34) > 12 ? 1 : 2; int kind = Math.Min(5, Math.Max(0, o2.kind));
                System.Threading.Interlocked.Increment(ref DbgWing[zone * 6 + kind]);
                System.Threading.Interlocked.Increment(ref DbgWing[32 + (h.Row >= 2 ? 3 : 0) + zone]); if (kind == 2) System.Threading.Interlocked.Increment(ref DbgWing[38 + (h.Row >= 2 ? 3 : 0) + zone]); if (h.Row >= 2) DbgWing[44] += (long)hx; else DbgWing[45] += (long)hx;
                if (options.Any(o => o.kind == 2)) System.Threading.Interlocked.Increment(ref DbgWing[18 + zone]);
                if (pressured) System.Threading.Interlocked.Increment(ref DbgWing[21 + zone]);
                if (hx > 88.5 && Math.Abs(hy - 34) < 20.16) System.Threading.Interlocked.Increment(ref DbgWing[24]);
                if (zone == 1 && hx >= 76 && (pressOpp == null || Dist(pressOpp, h) >= 1.8)) { System.Threading.Interlocked.Increment(ref DbgWing[27]); double dg0 = Dist(hx, hy, L, 34); if (dg0 >= 14 && dg0 <= 28) System.Threading.Interlocked.Increment(ref DbgWing[28]); if (dg0 >= 14 && dg0 <= 28 && (h.CarryM > 3 || _tm - h.ReceivedAt < 2.5)) { System.Threading.Interlocked.Increment(ref DbgWing[25]); if (o2.kind == 2) System.Threading.Interlocked.Increment(ref DbgWing[26]); var so = options.FirstOrDefault(o => o.kind == 2); DbgWing[29] += (long)(100 * so.u); DbgWing[30] += (long)(100 * bestU); } }
            }
            if (OnDecide != null) { foreach (var o in options) if (o.kind != 0) dbg.Add((o.kind, o.u, o.who != null ? Gx(h.Team, o.who.X) : hx, 0, 0)); OnDecide(h.Team, hx, hy, dbg, o2.kind); }
            if (KeepFrames)
            {   // maç kaydı: seçilen ve en iyi beş seçenek (tür, hedef, fayda)
                var sb = new System.Text.StringBuilder();
                foreach (var o in options.OrderByDescending(o => o.u).Take(5)) { if (sb.Length > 0) sb.Append(", "); sb.Append(DecisionLabel(o.kind)); if (o.who != null) sb.Append("→").Append(Surname(o.who.P.Name)); if (o.lofted && (o.kind == 0 || o.kind == 5)) sb.Append("(air)"); sb.Append(' ').Append(o.u.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)); }
                Decisions.Add(new SimDecision { T = _tm, Player = h.P.Id, Kind = o2.kind, Target = o2.who?.P.Id ?? -1, U = o2.u, Options = sb.ToString() });
            }
            if (Diag) { if (o2.kind == 0 || o2.kind == 2 || o2.kind == 4 || o2.kind == 5) DiagRelease(h); if (hx > 52.5 && !h.MustPass) { DbgTempo[h.Team, 7]++; if (o2.kind == 3) DbgTempo[h.Team, 6]++; } }
            switch (o2.kind)
            {
                case 0: h.MustPass = false; Pass(h, o2.who, o2.lofted); break;
                case 1:
                {
                    if (Diag) DbgDrib[h.Team, 0]++;
                    if (o2.lofted)
                    {   // bire bir koşusu (kaleci uzakta): kale ortasına doğru 5 m kararlı sürüş, 0,5 sn sonra yeni karar (kaleci vuruş mesafesine girince şut ya da çalım)
                        double dlg = Math.Max(0.1, Dist(hx, hy, L, 34));
                        h.TX = Gx(h.Team, Math.Min(hx + (L - hx) / dlg * 5.0, L - 3)); h.TY = Gy(h.Team, hy + (34 - hy) / dlg * 5.0);
                        h.NextDecision = _tm + 0.5; h.Carrying = true; h.Committed = true;
                        break;
                    }
                    h.TX = Gx(h.Team, carry.x); h.TY = Gy(h.Team, carry.y);
                    if (bk > 0 && carry.space > 0.5 && !inBoxH) { var sD = BreakStride(hx, hy, carry.x, carry.y); h.TX = Gx(h.Team, sD.x); h.TY = Gy(h.Team, sD.y); }   // KONTRA — uzun adım: önü açık sürücü ara noktada frenlemez
                    h.NextDecision = _tm + (inBoxH ? 0.6 : (h.CarryM > 8 ? 1.2 : 2.0) * Math.Max(0.35, 1 + _c.MatchTempoDecide * (0.5 - D.Tempo))); h.Carrying = true; h.Committed = carry.space > 0.55 && !inBoxH && h.CarryM < 10;   // ceza sahasında sürüş kısa: 0,6 sn sonra yeni karar; 8 m'den uzun sürüşte karar sıklaşır (1,2 sn), 10 m'den sonra kararlı sürüş yok (pres yaklaşınca yeniden bakar)
                    break;
                }
                case 2: { PS asst = null; if (_tm - h.ReceivedAt < 4.0 && h.ReceivedFrom >= 0) foreach (var q in _all) if (q.P.Id == h.ReceivedFrom) { asst = q; break; } Shoot(h, ChanceType.BoxShot, asst); break; }   // açık oyun asisti: 4 sn içinde pası veren
                case 4: h.MustPass = false; Cross(h, false); break;
                case 5: h.MustPass = false; ThroughBall(h, o2.who, o2.lofted); break;
                default:   // bekleme: dikilmez, topla güvenli yöne (yana / geriye de olur) 4 m sürüklenir, 0,7 sn sonra yeni karar
                {
                    var drift = SafeDrift(h, opp, 3.0);
                    h.TX = Gx(h.Team, drift.x); h.TY = Gy(h.Team, drift.y); h.NextDecision = _tm + 0.7; h.Carrying = false;
                    break;
                }
            }
        }

        private static string DecisionLabel(int kind) => kind switch { 0 => "pass", 1 => "carry", 2 => "shot", 3 => "wait", 4 => "cross", 5 => "through", _ => "?" };

        /// <summary>Çalım: topla süren oyuncu (orta / son üçlükte, kendi 40 m'si dışında), 2,6 m içinde yanında ya da arkasında kovalayan rakip varken, 8 sn'de bir, Dribbling'e göre %5–25 olasılıkla yön kırar:
        /// taşıma (Carry) bileşiği ile rakibin savunma bileşiği düellosu (sürücüye +0,3 logit ilk hamle payı). Kazanırsa rakip 1 sn "geçilmiş" (yavaş, dönemez), sürücü koridorların en açığına — kaleye yakın olana — 8 m kararlı sürüşle koşar;
        /// kaybederse top rakibin ayağına / açığa çıkar (%50). İkili mücadele olayı yazılır (Success = hücumcu kazandı); puan ±0,03 / −0,02.</summary>
        /// <summary>ART ARDA ÇALIM (karar): aynı sahiplikte geçilen her rakip, sürücünün sonraki ikili mücadeleyi kazanma olasılığını × MatchDribbleChain yapar (0,70: eşit nitelikte %40 → %28 → %20 → %14) —
        /// topla 3–4 adamı üst üste geçmek seyrek olur; top arkadaşa oynanır. Sahiplik topu alınca başlar (Gain: BeatN = 0); verkaçla yeniden alan sıfırdan başlar.</summary>
        private double ChainK(PS h) => h.BeatN <= 0 ? 1.0 : Math.Pow(Clamp(_c.MatchDribbleChain, 0, 1), h.BeatN);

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
                if (along > 0.7) continue;
                bd = d; ch = o;
            }
            if (ch == null) return false;
            double skill = h.A.Fm(Attr.Dribbling) / 20.0;
            h.FeintCd = _tm + 8.0;
            if (Rnd() > (0.05 + 0.20 * skill) * (0.6 + 0.8 * t.D.Dribble)) return false;   // Dribbling 10 → %15, 18 → %23 (her fırsatta değil); çalım talimatı: Discourage ×0,68, Encourage ×1,32 — "run at the defence"
            double A = Eff(h, h.Comp[(int)Comp.Carry]), Dd = Eff(ch, ch.Comp[(int)Comp.Defend]);
            double pWin = Math.Min(_c.MatchDribbleWinMax, MatchRatings.Logistic(MatchRatings.Logit(0.50) + _c.MatchDuelSlope * (A - Dd) + _c.MatchDribbleBias)) * ChainK(h);   // eşit nitelikte %50 (+bias); yıldız çalımcı tavana kadar (gerçek en iyi çalımcılar %55–60; eskiden +0,3 ile Isak %78, Palmer %68 geçiyordu)
            bool win = Rnd() < pWin;
            if (Diag && hx > 52.5) { DbgWidth[h.Team, 10]++; if (win) DbgWidth[h.Team, 11]++; }
            if (Diag) { DbgDrib[h.Team, 2]++; DbgP(h, 9); if (win) { DbgDrib[h.Team, 3]++; DbgP(h, 10); _dribWinAt = _tm; _dribWinTeam = h.Team; } }
            var lane = LaneOf(h.Team, h.Y); var phase = PhaseOf(h.Team, h.X);
            if (win)
            {
                ch.BeatenUntil = _tm + 1.0; ch.FollowOf = h; ch.FollowUntil = ch.BeatenUntil + _c.MatchFollowTime; h.Rec.DuelsWon++; ch.Rec.DuelsLost++; h.Rec.Points += 0.03; ch.Rec.Points -= 0.02; h.BeatN++; _passFront.Remove(ch);
                // yön kırma: açık koridorlardan kaleye en yakın olanı (CarryPoint zaten kaleye yönelimi ödüllendirir), 8 m kararlı sürüş
                var cp = CarryPoint(h, opp);
                h.TX = Gx(h.Team, cp.x); h.TY = Gy(h.Team, cp.y); h.NextDecision = _tm + 1.2; h.Carrying = true; h.Committed = true;
                Emit(MatchEventType.Tackle, h.Team, lane: lane, phase: phase, player: h.P.Id, other: ch.P.Id, success: true, text: _chain != null && _chain.Highlight >= 1 ? $"{Surname(h.P.Name)} skips past {Surname(ch.P.Name)}" : "");
            }
            else
            {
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
            var gk = opp.Gk; if (gk == null || !gk.OnPitch || _tm < gk.BeatenUntil) return false;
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
        private void ThroughBall(PS h, PS m, bool chip)
        {
            if (Diag) DbgThru[h.Team, chip ? 1 : 0]++;
            double mx = Gx(h.Team, m.X); double run = ThroughRun(mx, HighLine(OffsideLine(h.Team)));
            double errT = (0.5 + 1.1 * (1.0 - Eff(h, h.Comp[(int)Comp.Create]) / 20.0)) * (1 + _c.MatchReceptionErr * (_t[h.Team].D.Reception - 0.5) * 2);   // ara pas isabeti yaratıcılıktan (görüş, karar): σ 0,5–1,5 m; pas alımı Pass into space ×1,5 (boşluğa pas daha zor, top kaybı artar), Pass to feet ×0,5
            // aşırtma boyca da yanılır (havadan top mesafeyi tutturmaz): σ 1,5 m + 2,5 m × (1 − kurulum/20) + uzaklığın 20 m'yi aşan kısmının %6'sı — uzun gidince kaleci toplar / dışarı, kısa kalınca hat kafayla alır; yerden ara pas boyca yanılmaz (yuvarlanan top alıcının koşusuna gelir)
            double errL = chip ? 1.5 + 2.5 * (1.0 - Eff(h, h.Comp[(int)Comp.BuildUp]) / 20.0) + 0.06 * Math.Max(0, Dist(h.X, h.Y, Gx(h.Team, mx + run), m.Y) - 20) : 0;
            double tx = Gx(h.Team, Clamp(mx + run + Gauss() * errL, mx - 2, L + 3)), ty = Clamp(m.Y + Gauss() * errT, 1, W - 1);
            // Koşu zamanlaması: koşucu pas anında bir adım erken çıkmış olabilir — Anticipation'a göre 0–2 m (σ 1,6 − 0,9 × Ant/20; yalnız öne); hattın ötesine düşerse ofsayt.
            // Hedef noktaları hattın gerisinde tutulduğundan koşucu pas anında hep hattın 2–4 m gerisindeydi: maçta 0,6 ofsayt (gerçek 3–4), her ara pas temiz çıkıyordu
            double early = Math.Max(0, Gauss() * (1.6 - 0.9 * m.A.Fm(Attr.Anticipation) / 20.0)) * (1 + _c.MatchLineOffside * (_t[1 - h.Team].D.Line - 0.5) * 2) * _c.MatchOffsideEarly;   // rakibin savunma hattı yüksekse koşucu daha çok erken çıkar (ofsayt tuzağı: Much higher ×1,6, Much lower ×0,4) — "higher chance of playing offside"
            MarkOffside(h, m, early);   // ofsaytsa pas yine oynanır: düdük alıcı topla buluşunca
            var t = _t[h.Team]; t.Passes++; if (KeepFrames) PassLog.Add(((float)_tm, (byte)h.Team, false)); if (Diag) DbgFirstPass(h, Dist(h.X, h.Y, tx, ty));
            _b.Switch = false; _b.Central = false; _b.Rushed = false; if (Diag) DiagPass(h, m);
            double d = Dist(h.X, h.Y, tx, ty); double speed = (chip ? 15.0 : Clamp(13.0 + 0.12 * d, 12, 20)) * BallK;
            _b.State = BallState.Flight; _b.Holder = null; _b.FX0 = _b.X; _b.FY0 = _b.Y; _b.FX1 = tx; _b.FY1 = ty; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max(0.4 / BallK, d / speed);
            _b.Lofted = false; _b.Chip = chip; _b.IsShot = false; _b.IsCross = false; _b.Throw = false; _b.Receiver = m; _b.Passer = h; _b.LastTeam = h.Team; _kick = true; _thru = !chip;
            h.TX = h.X; h.TY = h.Y;
        }

        /// <summary>
        /// Pas anında ofsayt kontrolü: alıcı rakip yarı sahasında, topun ve sondan ikinci rakibin önündeyse (0,3 m pay; ara pasta erken çıkış payıyla) OFSAYTTA yakalanmıştır — pas yine oynanır,
        /// alıcı işaretlenir (_offP) ve topla buluşunca düdük çalar (OffsideCall: Gain / varış); top ona ulaşmazsa oyun sürer. Ekranda kılpayı görünsün diye koşucu pas anında hattın ötesine alınır:
        /// erken çıkış payı kadar, en çok MatchOffsideNudge m, hattın en çok MatchOffsideMaxMargin m ötesine (zaten ötesindeyse yerinde kalır). Serbest vuruş noktası alıcının pas anındaki yeridir.
        /// </summary>
        private void MarkOffside(PS h, PS m, double early = 0)
        {
            _offP = null;
            if (_gkKick == h) { _gkKick = null; return; }   // kale vuruşu: ofsayt yok
            _gkKick = null;
            double hx0 = Gx(h.Team, h.X), phys = Gx(h.Team, m.X), mx0 = phys + early;
            if (!(mx0 > 52.5 && mx0 > hx0 + 0.3)) return;
            var def = _t[1 - h.Team];
            var oppXs = def.Pitch.Select(o => Gx(h.Team, o.X)).OrderByDescending(x => x).ToList();
            double lineDef = oppXs.Count >= 2 ? oppXs[1] : oppXs.Count == 1 ? oppXs[0] : L;   // savunma hattı: sondan ikinci rakip
            double line = Math.Max(Math.Max(lineDef, hx0), 52.5);   // geçerli ofsayt çizgisi: sondan ikinci rakip — top daha ilerideyse top, hat orta çizginin gerisindeyse orta çizgi
            if (Diag) { DbgOne[10]++; DbgOne[11] += mx0 - line; if (mx0 > line - 2) DbgOne[12]++; }
            if (mx0 <= line + 0.3) return;
            double gap = line + 0.3 - phys;   // koşucunun hattın ötesine geçmesi için gereken pay (≤ 0: zaten ötesinde)
            // Ofsayt tuzağı: çizgi savunma hattıysa (top ya da orta çizgi değil) hat pas anında bir adım öne çıkabilir (en çok MatchOffsideStepUp m) — koşucunun ileri alınmasıyla birlikte kapanacak pay ikisine bölünür
            double floorLine = Math.Max(hx0, 52.5), stepMax = lineDef >= floorLine ? Math.Min(Math.Max(0, _c.MatchOffsideStepUp), lineDef - floorLine) : 0;
            if (gap > _c.MatchOffsideNudge + stepMax) return;   // hattın çok gerisinde: erken çıksa da ofsayta düşmez (ekranda hattın gerisinde görünür — kılpayı olmayan ofsayt çalınmaz)
            if (Diag) DbgOne[13]++;
            OffsideFlagged[h.Team]++;
            // Ara pas (erken çıkış payı): ofsayt ekranda görünsün diye pas anında koşucu ileri alınır (en çok MatchOffsideNudge m), kalan pay kadar da hat öne çıkar (ofsayt tuzağı) — toplam: hattı geçecek kadar (gap) + gösterilen pay.
            // Normal pasta alıcı zaten hattın ötesindedir (dokunulmaz).
            // gösterilen pay kılpayı kalır: erken çıkış payının hattı aşan kısmı sıklık çarpanından (MatchOffsideEarly) arındırılır — 0,3 m + birkaç on santim, en çok MatchOffsideMaxMargin
            double shown = early > 0 ? Clamp(0.3 + (mx0 - line - 0.3) / Math.Max(1.0, _c.MatchOffsideEarly), 0.3, Math.Max(0.3, _c.MatchOffsideMaxMargin)) : Clamp(mx0 - line, 0.3, Math.Max(0.3, _c.MatchOffsideMaxMargin));
            double need = gap <= 0 ? 0 : gap - 0.3 + shown;
            double nudge = Math.Min(need, Math.Max(0, _c.MatchOffsideNudge)), step = Math.Min(need - nudge, stepMax);
            if (nudge + step < gap) step = Math.Min(stepMax, gap - nudge);   // en az hattı geçecek kadar
            if (step > 0.01)
            {
                double newLine = lineDef - step; PS deepest = null; double dx = -1;
                foreach (var o in def.Pitch) { double x = Gx(h.Team, o.X); if (x > dx) { dx = x; deepest = o; } }
                foreach (var o in def.Pitch) if (o != deepest && Gx(h.Team, o.X) > newLine) o.X = Gx(h.Team, newLine);   // hat bir adım öne: sondan ikinci rakip yeni çizgide
                line = newLine;
            }
            if (nudge > 0) { m.X = Gx(h.Team, Math.Min(L - 1, phys + nudge)); phys = Gx(h.Team, m.X); }
            _offP = m; _offX = m.X; _offY = m.Y; _offMargin = phys - line; _offUntil = _tm + 12.0;
        }

        /// <summary>Ofsayt düdüğü: işaretli alıcı topla buluştu (bayrak hemen kalkar). Olay ve rakibe, alıcının pas anındaki yerinden serbest vuruş.</summary>
        private void OffsideCall()
        {
            var m = _offP; _offP = null; if (m == null) return;
            OffsideWhistle(m, _offX, _offY, _offMargin, false);
        }

        /// <summary>Bayrak geç mi kalkacak: ofsayttaki oyuncu topla gol bölgesinde (rakip kaleye MatchOffsideLateZone m içinde) buluştuysa %MatchOffsideLatePct — yardımcı hakem atağın sonunu bekler; daha geride hemen çalınır.</summary>
        private bool LateRoll(PS p) => Gx(p.Team, p.X) > L - _c.MatchOffsideLateZone && Rnd() < _c.MatchOffsideLatePct / 100.0;

        /// <summary>Geç bayrak başlar: ofsayttaki oyuncu topu aldı, bayrak kalkmadı — atak MatchOffsideLateSeconds sn'ye kadar sürer (gol olursa iptal; top ölürse ya da süre dolarsa ofsayt; rakip kaparsa oyun sürer).</summary>
        private void LateStart()
        {
            _lateP = _offP; _lateX = _offX; _lateY = _offY; _lateMargin = _offMargin; _lateUntil = _tm + Math.Max(1.0, _c.MatchOffsideLateSeconds); _offP = null;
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

        /// <summary>Taç atışı — adres seçimi. Menzil `MatchThrowRange` (20 m) × (0,8 + 0,4 × Strength/20) (16–24 m); 6 m'den yakın aday yok. Fayda: serbestlik (6 m içindeki rakibe göre 0,3–1)
        /// × ilerleme (0,6 + 0,3 × ileri/20 m) × uzaklık (8 m altı ×0,7, 18 m üstü ×0,8) × içeri (çizgiden 3 m+ içerideki alıcı ×1,1) × yaratıcılık; ×(0,85 + 0,3 kura). Rakip ceza sahasına (hx > 80, 15 m+) uzun taç: kafası iyi alıcı ×1,3.
        /// Aday yoksa en yakın arkadaşa. Ofsayt yoktur. Yorum satırı ve olay yok — maçta ~40 taç.</summary>
        private void ThrowIn(PS h, TS t, TS opp, double hx, double hy)
        {
            double range = _c.MatchThrowRange * (0.8 + 0.4 * h.A.Fm(Attr.Strength) / 20.0);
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

        /// <summary>Taç atışı — uçuş. Elden: hız 9 m/s, sapma σ 0,4 + 0,6 × (1 − LongPassing/20) m (0,4–1,0), alıcının 0,6 × uçuş süresi önüne; yay `ThrowApex` (1,6–3 m — ekranda havada okunur);
        /// kısa taç (MatchThrowAerialFrom 15 m altı) varışta hava düellosu değil kontrol. Pas sayılır (pas isabeti tutarlı kalsın), vuruş sesi yok (Kick bayrağı yok), ofsayt yok. Atıcı 1 sn içinde sahaya girer.</summary>
        private void Throw(PS h, PS m)
        {
            var t = _t[h.Team]; t.Passes++; if (KeepFrames) PassLog.Add(((float)_tm, (byte)h.Team, false));
            double d0 = Dist(h, m), speed = 9.0 * BallK, lead = Math.Min(2.0, d0 / speed) * 0.6;
            double tx = m.X + m.VX * lead, ty = m.Y + m.VY * lead;
            double err = (0.4 + 0.6 * (1.0 - Eff(h, h.A.Fm(Attr.Passing)) / 20.0)) * t.ShErr;
            tx += Gauss() * err; ty += Gauss() * err;
            tx = Clamp(tx, 0.5, L - 0.5); ty = Clamp(ty, 1.0, W - 1.0);
            double d = Dist(_b.X, _b.Y, tx, ty);
            _b.State = BallState.Flight; _b.Holder = null; _b.FX0 = _b.X; _b.FY0 = _b.Y; _b.FX1 = tx; _b.FY1 = ty; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max(0.4, d / speed);
            _b.Lofted = true; _b.Chip = false; _b.IsShot = false; _b.IsCross = false; _b.Switch = false; _b.Central = false; _b.Rushed = false; _b.Throw = true; _b.Receiver = m; _b.Passer = h; _b.LastTeam = h.Team; _thru = false;
            h.Throwing = false; h.MustPass = false; h.OutsideUntil = _tm + 1.0; h.TX = h.X; h.TY = h.Y;
        }

        private void Pass(PS h, PS m, bool lofted)
        {
            MarkOffside(h, m);   // ofsaytsa pas yine oynanır: düdük alıcı topla buluşunca
            var t = _t[h.Team]; t.Passes++; if (KeepFrames) PassLog.Add(((float)_tm, (byte)h.Team, false)); if (Diag) DbgFirstPass(h, Dist(h, m));
            if (lofted && Math.Abs(Gy(h.Team, m.Y) - Gy(h.Team, h.Y)) >= 25) t.LastSwitchAt = _tm;   // kanat değişimi sayacı
            _b.Switch = Math.Abs(m.Y - h.Y) >= 25 && Dist(h, m) >= 25;
            if (Diag) DiagPass(h, m);
            // alıcının önüne: topun uçuş süresi kadar ilerisine (alıcı koşarak buluşur)
            double d0 = Dist(h, m);
            double speed = (lofted ? 17.0 : Clamp(12.0 + 0.14 * d0, 10, 22)) * (1 + _c.MatchTempoPass * (t.D.Tempo - 0.5)) * BallK;   // top hızı çarpanı (alıcının önüne verilen pay da kısalır)
            if (Diag) { DbgTp[h.Team, 2] += speed; DbgTp[h.Team, 3]++; }
            double lead = Math.Min(2.5, d0 / speed) * 0.6;   // alıcının yetişebileceği kadar öne (pas alımı talimatı buna dokunmaz: ayağa oynamak için öndeki payı yarılamak topu alıcının arkasına düşürüyordu — pas isabeti ve şut düşmüştü)
            double tx = m.X + m.VX * lead, ty = m.Y + m.VY * lead;
            // KOŞU YOLUNA PAS (karar): alıcı istek koşusunda ya da ver-kaç koşusundaysa yerden pas koşunun yoluna, uçuş süresinde varacağı yere oynanır (MatchRunLead × uçuş süresi × hızı, en az 5,5 m/s;
            // koşu hedefini aşmaz) — alıcı durmadan alır. Öbür paslarda pay uçuş süresinin 0,6'sıdır (alıcı çoğu kez durarak alır).
            _runRecv = null;
            if (!lofted && (_tm < m.ReqUntil || _tm < m.RunUntil))
            {
                DbgReq[_tm < m.ReqUntil ? 1 : 3]++; _runRecv = m;
                double gxr = _tm < m.ReqUntil ? m.ReqX : m.RunX, gyr = _tm < m.ReqUntil ? m.ReqY : m.RunY, rx = gxr - m.X, ry = gyr - m.Y, rl = Math.Sqrt(rx * rx + ry * ry);
                if (rl > 1.0) { double adv = Math.Min(rl, Math.Max(Math.Sqrt(m.VX * m.VX + m.VY * m.VY), 5.5) * Math.Min(2.5, d0 / speed) * _c.MatchRunLead); tx = m.X + rx / rl * adv; ty = m.Y + ry / rl * adv; }
            }
            // isabet pas verenin niteliğinden: kısa pas (25 m içinde, yerden) kurma bileşiğiyle (ağırlıklı kısa pas) σ 0,52–0,94 m; uzun / havadan pas uzun pas niteliğiyle σ 0,8–2,4 m — düşük tempo daha isabetli
            double err = (lofted || d0 > 25)
                ? (0.8 + 1.8 * (1.0 - Eff(h, h.A.Fm(Attr.Passing)) / 20.0)) * (0.78 + 0.45 * t.D.Tempo) * (lofted && d0 > 30 ? 1 + (d0 - 30) / 40.0 : 1.0)   // 30 m'den uzun havadan pas uzadıkça sapar (50 m'de ×1,5): kanattan kanada her top ayağa gelmez
                : 0.8 * (1.35 - 0.7 * Eff(h, h.Comp[(int)Comp.BuildUp]) / 20.0) * (0.7 + 0.6 * t.D.Tempo);
            double inset = lofted ? 2.0 * _c.MatchPassInset : _c.MatchPassInset; if (ty < inset) ty = inset; else if (ty > W - inset) ty = W - inset;   // taç çizgisinin dibindeki alıcıya pas içeriden (yerden MatchPassInset 1,5 m, havadan iki katı): sapan pas taça çıkar — alıcı içeri adım atar
            // STOPER TARAFI (karar): DCL'deki sağ ayaklı / DCR'deki sol ayaklı stoper ters tarafta oynar — aceleci (hatalı) pas olasılığı eksik zayıf ayak yıldızı başına MatchFootSideRushed artar (5★: fark yok; ortadaki DC etkilenmez).
            // Pasın sapması değişmez: ölçümde sapmanın beş katı bile pas isabetini oynatmadı.
            int cbSide = h.Row == 4 && (h.Col == 1 || h.Col == 3) ? ((h.Col == 1) == (h.P.PreferredFoot == Foot.Left) ? 1 : 2) : 0;
            double footRush = cbSide == 2 ? 1 + _c.MatchFootSideRushed * Math.Max(0, 5 - h.P.WeakFoot) : 1;
            _b.FootTag = (byte)cbSide; _b.FootTagBy = h; _b.FootTagAt = _tm; if (Diag && cbSide != 0) DbgFoot[cbSide == 1 ? 0 : 2]++;
            err *= t.ShErr * t.TrPassErr;   // Concentrate bağırışı: pas hatası −%5 (sönerek); antrenman (Possession): sapma ×(1 − %6 × p)
            err *= 1 + 0.5 * _c.MatchReceptionErr * (t.D.Reception - 0.5) * 2;   // pas alımı: Pass to feet ×0,75 (ayağa pas güvenli: "better ball retention"), Pass into space ×1,25 (önüne pas zor)
            if (t.D.Counter > 0.5 && Gx(h.Team, m.X) > Gx(h.Team, h.X) + 6 && CounterActive(h.Team)) err *= 1 + _c.MatchCounterPassErr * (t.D.Counter - 0.5) * 2;   // kontrada aceleyle verilen ileri pas daha çok sapar (Counter-attack ×1,25'e kadar): "top kaybetme olasılığı artar"
            bool passPressed = Nearest(1 - h.Team, h.X, h.Y, 2.0) != null;
            if (passPressed) err *= _c.MatchPressedPassErr;   // baskı altında pas (rakip 2 m'de): sapma ×1,25 — pres rakibi hataya zorlar (FM: "forces the other team into mistakes")
            var mk = Nearest(1 - h.Team, m.X, m.Y, 1.8);   // alıcı markajlıysa (rakip 1,8 m'de) rakibin markaj talimatı: sıkı markaj alıcıya topu zor getirir (Man-to-man ×1,48, Zonal ×0,52; 0,3 ile adam adama net −0,15 xG idi) — sıkı markajın kazancı markajcının Marking'iyle: ≤ 6 hiç, 11 yarım, 16 tam, 18+ ×1,2 (lig ortalaması 11–14)
            if (mk != null) { double km = (_t[1 - h.Team].D.Mark - 0.5) * 2; if (km > 0) km *= Clamp((mk.A.Fm(Attr.Marking) - 6) / 10.0, 0, 1.2); err *= 1 + _c.MatchMarkRecvErr * km; }
            // aceleye gelen pas (tempo): yüksek tempoda pasların bir bölümü yanlış ağırlıkta / yanlış yöne çıkar — olasılık 0,015 + 0,06 × (T − 0,5) × 2 (T 0,5: %1,5 · 0,64: %3,2 · ≤ 0,375: 0) × (1,3 − 0,6 × kurma/20) × (baskıda ×1,6); top alıcının yanındaki rakibe doğru gider, hız ×0,6–1,3 — "more likely to be rushed into a bad pass"
            bool rushed = !h.MustPass && Rnd() < Clamp(0.015 + 0.06 * (t.D.Tempo - 0.5) * 2, 0, 0.1) * (1.3 - 0.6 * Eff(h, h.Comp[(int)Comp.BuildUp]) / 20.0) * (passPressed ? _c.MatchPressedRushed : 1.0) * t.TrRushed * (1 + 0.5 * _c.MatchReceptionErr * (t.D.Reception - 0.5) * 2) * footRush;   // pas alımı: aceleci pas Pass to feet ×0,75, Pass into space ×1,25 ("more likely to give the ball away")   // antrenman (Possession): aceleci pas ×(1 − %25 × p)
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
            _b.State = BallState.Flight; _b.Holder = null; _b.FX0 = _b.X; _b.FY0 = _b.Y; _b.FX1 = tx; _b.FY1 = ty; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max(0.3 / BallK, d / speed);
            _b.Lofted = lofted; _b.Chip = false; _b.IsShot = false; _b.IsCross = false; _b.Throw = false; _b.Receiver = astray || lineOut ? null : m; _b.Passer = h; _b.LastTeam = h.Team; _kick = true; _thru = false; _b.Rushed = rushed;
            if (lofted && d > 30) t.Stats.LongBalls++;
            // ver-kaç: son üçlükte (60 m+) kısa (20 m içinde), geri olmayan yerden pastan sonra pasçı 2,5 sn ileri koşar — 9 m kaleye doğru, kanattaysa 3 m içeri (geri pas için adres, duvar pası, ceza sahasına giriş)
            { double hx0 = Gx(h.Team, h.X), hy0 = Gy(h.Team, h.Y); if (!lofted && hx0 > _c.MatchOneTwoFrom && (hx0 > 60 || h.Row <= 2 || h.Col == 0 || h.Col == 4) && d0 < 20 && Gx(h.Team, m.X) > hx0 - 3 && !h.Gk) {
                // koşu alıcının hizasını MatchOneTwoBeyond m geçer ve alıcının yanından (en az 5 m) geçer: duvar pası koşunun yoluna, alıcının önüne oynanır (9 m'lik koşu ileri pasta alıcının hizasında bitiyor, geri pas adresi hiç öne geçmiyordu)
                double mx0 = Gx(h.Team, m.X), my0 = Gy(h.Team, m.Y), rxT = Math.Min(Math.Max(hx0 + 9, mx0 + _c.MatchOneTwoBeyond), 100);
                double ry = hy0 + (Math.Abs(hy0 - 34) > 14 ? (hy0 > 34 ? -3 : 3) : 0); if (Math.Abs(ry - my0) < 5) ry = my0 + (hy0 >= my0 ? 5 : -5);
                h.RunUntil = _tm + Clamp((rxT - hx0) / 6.0, 2.5, 3.5); DbgReq[2]++; h.RunX = Gx(h.Team, rxT); h.RunY = Gy(h.Team, Clamp(ry, 3, W - 3)); } }
            if (h.Gk) { t.GkPasses++; if (lofted) t.GkLong++; }
            h.TX = h.X; h.TY = h.Y;
        }

        /// <summary>Orta (korner / kanat / serbest vuruş): ceza sahasına havadan; varışta hava düellosu, kazanan kafayı vurur.</summary>
        private void Cross(PS h, bool corner, bool setPiece = false)
        {
            var t = _t[h.Team]; var D = t.D;
            // orta türü: yerden (sert, penaltı noktasına / ceza sahası önüne; alıcı bitirici) ya da havadan (kafacıya) — karışık: çizgi dibinden yarı yarıya, geriden dörtte biri yerden (orta türü talimatı kaldırıldı; eski Mixed kademesi)
            bool low = !corner && Rnd() < 0.5 * (Gx(h.Team, h.X) > 86 ? 1.0 : 0.5);
            // hedef: nitelik (kafa / bitirme) + YER — boşta olan (3 m'de rakip yok) +6, uzak direk tarafındaki +3 (ortacıdan uzak taraf), rastgele 6: en iyi kafacı her ortanın adresi olmaz, boştaki kanat / hücum ortası da bulur
            double hy0 = Gy(h.Team, h.Y);
            var target = t.Pitch.Where(p => p != h && !p.Gk && Gx(h.Team, p.X) > 80)
                .OrderByDescending(p => (low ? p.Comp[(int)Comp.Finish] : p.Comp[(int)Comp.Heading]) * 0.7 + (Nearest(1 - h.Team, p.X, p.Y, 3.0) == null ? 6 : 0) + ((Gy(h.Team, p.Y) > 34) != (hy0 > 34) ? 3 : 0) + Rnd() * 6).FirstOrDefault()
                      ?? t.Pitch.Where(p => p != h && !p.Gk).OrderByDescending(p => Gx(h.Team, p.X)).FirstOrDefault();
            if (target == null) { h.NextDecision = _tm; return; }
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
            double errC = 1.2 + 2.6 * (1.0 - Eff(h, h.Comp[(int)(corner ? Comp.Corner : Comp.Cross)]) / 20.0);   // kornerde korner bileşiği (Corners ağırlıklı), açık oyunda ve serbest vuruşta orta bileşiği
            // KORNER TEHLİKESİ: korneri atanın korner bileşiği bu kornerden vurulan kafanın xG'sini çarpar — 1 + MatchCornerDangerSlope × (bileşik − MatchCornerDangerRef), en az 0 (Xg okur; ortalama kornercide 1)
            _b.DeliveryMul = corner ? Math.Max(0, 1 + _c.MatchCornerDangerSlope * (h.Comp[(int)Comp.Corner] - _c.MatchCornerDangerRef)) : 1;
            double hx0 = Gx(h.Team, h.X); if (!corner && hx0 < _c.MatchEarlyCrossFrom) errC *= 1 + _c.MatchEarlyCrossErr * (_c.MatchEarlyCrossFrom - hx0);   // erken orta (74 m gerisinden): uzun uçuş, sapma ×(1 + 0,05 × (74 − x)) — 68 m'den ×1,3, 63 m'den ×1,55; erken orta çok ama isabetsiz (Hit early crosses: hacim ↑, kalite ↓)
            // TERS AYAKLA ORTA (karar): açık oyunda kanadın ters ayağıyla (sol kanatta sağ ayaklı) yapılan ortadan vurulan kafanın xG'si eksik zayıf ayak yıldızı başına MatchFootCrossXg düşer (5★: fark yok; DeliveryMul);
            // kornerde ve serbest vuruş ortasında yok (vurucu ayağını seçer). Ortanın sapması değişmez: ölçümde sapmanın beş katı bile sonucu oynatmadı.
            int crossFoot = corner || setPiece ? 0 : ((hy0 < 34) == (h.P.PreferredFoot == Foot.Left) ? 3 : 4);
            if (crossFoot == 4) _b.DeliveryMul = Math.Max(0, 1 - _c.MatchFootCrossXg * Math.Max(0, 5 - h.P.WeakFoot));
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
            cx = Clamp(cx + Gauss() * errC, 88, 101); cy = Clamp(cy + Gauss() * errC, 16, W - 16);
            double tx = Gx(h.Team, cx), ty = Gy(h.Team, cy);
            double d = Dist(h.X, h.Y, tx, ty);
            _b.State = BallState.Flight; _b.Holder = null; _b.FX0 = _b.X; _b.FY0 = _b.Y; _b.FX1 = tx; _b.FY1 = ty; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max((low ? 0.5 : 0.8) / BallK, d / ((low ? 22.0 : 16.0) * BallK));
            _b.Lofted = !low; _b.Chip = false; _b.IsShot = false; _b.IsCross = true; _b.Throw = false; _b.Switch = false; _b.Central = false; _b.Rushed = false; _b.Receiver = target; _b.Passer = h; _b.LastTeam = h.Team; _b.Assist = h; _b.Chance = corner ? ChanceType.Corner : ChanceType.Header; _kick = true; _thru = false; _lastCrossTm = _tm;   // yerden orta: alıcı kafa vurmaz, ilk dokunuşta şut (kesme pası kuralı: AssistFromX)
            t.Passes++; if (KeepFrames) PassLog.Add(((float)_tm, (byte)h.Team, false)); if (!corner) t.Crosses++; h.TX = h.X; h.TY = h.Y;
        }

        /// <summary>Ölçüm (Diag): tamamlanan pasın / arkadaşa ulaşan ortanın ayak sınıfı sayacı (DbgFoot) — etiket bu uçuşa aitse (aynı vuran, aynı çıkış anı).</summary>
        private void DbgFootOk() { if (_b.FootTagBy != _b.Passer || _b.FootTagAt != _b.FT0) return; if (_b.FootTag == 1) DbgFoot[1]++; else if (_b.FootTag == 2) DbgFoot[3]++; else if (_b.FootTag == 3) DbgFoot[5]++; else if (_b.FootTag == 4) DbgFoot[9]++; }

        /// <summary>Ortadan gelen topu alan oyuncu kale yakınsa kafa/şut vurur.</summary>
        private bool HeaderChance(PS r)
        {
            double rx = Gx(r.Team, r.X);
            if (!_b.Lofted) return false;   // yerden orta: kafa yok — alıcı topu alır, gelişine vuruş kuralı (§11) karar verir
            if (rx < 84 || Rnd() < (_b.Chance == ChanceType.Corner ? 0.25 : 0.40)) return false;   // %40 (kornerde %25): kafayla indirir, oyun sürer
            { double thr = 0.6 * _c.MatchShotXgMin; if (r.Rec.Shots >= _c.MatchShotShareFrom) thr /= Math.Pow(_c.MatchShotShareDamp, r.Rec.Shots - _c.MatchShotShareFrom + 1);   // şut payı freni kafada da: çok şut atanın zayıf kafa eşiği yükselir (indirir / çeler)
              double hxg = Xg(r, _b.Chance == ChanceType.Corner ? ChanceType.Corner : ChanceType.Header, out _); if (hxg < thr && Rnd() > Clamp(hxg / thr, 0.25, 1)) return false; }   // zayıf kafa pozisyonu (xG < 0,6 × şut eşiği = 0,114): çoğunlukla indirir / çeler — kafa vuruşu olarak kayda geçmez
            if (_b.Assist != null) { _b.Assist.Rec.ChancesCreated++; _b.Assist.Rec.Points += 0.08; }
            if (Diag && _b.FootTag >= 3 && _b.FootTagBy == _b.Passer && _b.FootTagAt == _b.FT0) { int o = _b.FootTag == 3 ? 6 : 10; DbgFoot[o]++; DbgFoot[o + 1] += (long)(1000 * Xg(r, ChanceType.Header, out _)); }
            var assist = _b.Assist; var type = _b.Chance == ChanceType.Corner ? ChanceType.Corner : ChanceType.Header;
            _b.State = BallState.Held; _b.Holder = r; _b.LastTeam = r.Team;
            Shoot(r, type, assist);
            return true;
        }

        /// <summary>KALECİ HAVADAN TOPA ÇIKTI (kendi ceza sahasında, top MatchKeeperClaimReach m içinde). Başarı: lojistik(MatchKeeperClaimBias + MatchKeeperClaimSlope × (kaleci hava bileşiği − 12) −
        /// MatchKeeperClaimCrowd × topun 3 m içindeki rakip sayısı). Başarırsa MatchKeeperClaimCatch + MatchKeeperCatchSlope × (hava − 12) − MatchKeeperCatchCrowd × rakip olasılıkla TUTAR (top elinde),
        /// yoksa YUMRUKLAR (Punch: ikinci top). Başaramazsa ISKALAR: false döner — top öteki oyuncular arasında çözülür, kale MatchKeeperFlapTime sn boş sayılır (o sürede vurulan kafa boş kaleye).</summary>
        private bool KeeperClaim(PS gk)
        {
            int at = _b.LastTeam; double s = Eff(gk, gk.Comp[(int)Comp.GkAerial]);
            int n = 0; foreach (var o in _t[at].Pitch) if (o != _b.Passer && !o.Gk && Dist(o.X, o.Y, _b.X, _b.Y) < 3.0) n++;
            double pOk = Clamp(MatchRatings.Logistic(_c.MatchKeeperClaimBias + _c.MatchKeeperClaimSlope * (s - 12) - _c.MatchKeeperClaimCrowd * n), 0.05, 0.99);
            if (Rnd() >= pOk) { gk.FlapUntil = _tm + _c.MatchKeeperFlapTime; _r.KeeperFlaps[gk.Team]++; gk.Rec.Points -= 0.05; return false; }
            bool catches = Rnd() < Clamp(_c.MatchKeeperClaimCatch + _c.MatchKeeperCatchSlope * (s - 12) - _c.MatchKeeperCatchCrowd * n, 0.05, 0.95);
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
            _offP = null;   // rakip topa dokundu: bekleyen ofsayt düşer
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
            _offP = null;   // rakip dokundu: bekleyen ofsayt düşer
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
            _offP = null;   // rakip topu uzaklaştırdı: bekleyen ofsayt düşer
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
        /// mücadele olsun olmasın (yanından koşup geçmek de): BeatN artar (art arda çalım zorlaşır, sürüş faydası düşer). Mücadeleyle geçilen rakip orada sayılır, listeden çıkar (iki kez sayılmaz). Kaleci sayılmaz.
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
                else if (hx - ox > 1.0 && _passFront.Remove(o)) h.BeatN++;
            }
        }

        private void Tackles()
        {
            var h = _b.Holder; if (h == null || _restart != Restart.None) return;
            TrackPassed(h);
            if (h.Gk && h.ReceivedFrom < 0) return;   // kaleci topu elinde: müdahale yok
            var att = _t[h.Team]; var def = _t[1 - h.Team];
            bool holderInBox = Gx(h.Team, h.X) > 88.5 && Math.Abs(Gy(h.Team, h.Y) - 34) < 20.16;
            var tc = _tackleCand; tc.Clear(); var tk = _tackleKey; tk.Clear();
            foreach (var x in def.Pitch) if (!x.Gk || holderInBox) { tc.Add(x); tk.Add(Dist(x, h)); }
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
                bool dribbling = h.Carrying && hSpeed > 3.0 && Gx(h.Team, d.X) > Gx(h.Team, h.X) - 0.5;
                bool fromBehind = hSpeed > 3.0 && Gx(h.Team, d.X) < Gx(h.Team, h.X) - 0.5;   // topla kaçanı arkadan / yandan kovalayan: müdahale fırsatı Tackling'e göre (×0,35–0,85), faul daha olası
                double behindF = fromBehind ? 0.35 + 0.5 * d.A.Fm(Attr.Tackling) / 20.0 : 1.0;   // arkadan: 0,35–0,85 (iyi Tackling yetişip alır, zayıfı yanından koşar)
                // karşı pres: pencerede (2 + 4 CounterPress sn), rakip yarı sahasında (topu tutan kendi kalesine 50 m içinde) karşı presli savunmacı (CounterPress ≥ 0,6) topu yeni alana hemen dalar ("beş saniye kuralı"): bekleme yok, fırsat × (1 + MatchCpTackle × karşı pres payı)
                if (def.Regrouping) continue;   // Regroup: ilk presçi yavaşlatır, dalmaz — "slow down the ball-carrier"
                bool cpTackle = def.D.CounterPress >= 0.6 && _tm - _turnoverAt < 2.0 + 4.0 * def.D.CounterPress && Gx(1 - h.Team, h.X) > 55 && _b.LastTeam == h.Team;
                if (cpTackle && _c.MatchCpNearby > 0) { int nearT = 0; foreach (var q in def.Pitch) if (!q.Gk && Dist(q, h) < _c.MatchCpNearbyRange) nearT++; if (nearT < _c.MatchCpNearby) cpTackle = false; }   // karşı pres yeterli adam ister
                double cpBoost = cpTackle ? 1 + _c.MatchCpTackle * (def.D.CounterPress - 0.5) * 2 : 1.0;
                double just = _tm - h.ReceivedAt < 1.0 && !inBox && !dribbling && !cpTackle ? 0.5 : 1.0;   // topu yeni alana (1 sn) hemen dalınmaz: presçi önce kapatır — sürmeye başlayana dalınır (karşı preste hemen)
                double caught = fromBehind && Dist(d, h) < 1.9 ? 2.0 : 1.0;   // arkadan yetişen (1,9 m) hemen dalar (fırsat ×2: ortalama ~2 sn içinde): aynı hızda arkasında koşup durmaz
                double hard = 0.6 + 0.8 * def.D.Tackle;   // müdahale talimatı: fırsat ×0,68 (Stay on feet: durur, eşlik eder) … ×1,32 (Get stuck in: adamına girer)
                bool marker = def.Marks.TryGetValue(d, out var myMan) && myMan == h;   // markajcı kendi adamına: markaj talimatı sıkıysa daha çok dalar (Man-to-man ×1,24, Zonal ×0,76); müdahale başına faulü az değişir (MatchFoulMarkK)
                if (marker) hard *= 0.7 + 0.6 * def.D.Mark;
                // YOLDAKİ SAVUNMACI (karar): ceza sahası dışında, topla koşan sürücünün koşu yönünde (yönle arası MatchTackleInPathCos'tan dar: 0,5 = 60°) duran savunmacı kuraya kalmaz — fırsatı en az MatchTackleInPath
                // (× müdahale talimatı, en çok 1: Stay on feet 0,68): sürücü 2,3 m'lik alanı tek adımda geçtiğinden savunmacıların yarısı hiç dalmadan geçiliyordu (ölçü: maçta yakından geçilen 128 rakibin 81'i mücadelesiz)
                bool inPath = dribbling && !inBox && ((d.X - h.X) * h.VX + (d.Y - h.Y) * h.VY) > _c.MatchTackleInPathCos * hSpeed * Math.Max(0.1, Dist(d, h));
                double chance = blocked ? 0.60 : (sixYard ? 0.55 : inBox ? 0.30 : 0.20) * (dribbling ? 2.4 : 1.0) * just * behindF * caught * hard * cpBoost;
                if (inPath && !blocked) chance = Math.Max(chance, _c.MatchTackleInPath * Math.Min(1.0, hard));
                if (Dist(d, h) > (dribbling ? 2.3 : 2.0) || Rnd() > chance) continue;   // her adımda değil: müdahale fırsatı (%20; sürücüye ×1,8); altıpasta hemen (kale önünde topu tutan 3 rakibin arasında 2 sn dolaşamaz)
                d.TackleCd = _tm + 5.0; def.Stats.Tackles++;
                double A = Eff(h, h.Comp[(int)Comp.Carry]), D = Eff(d, d.Comp[(int)Comp.Defend]);
                // ÇALIM TABANI (karar): topla savunmacının üstüne giden sürücü (dribbling) eşit nitelikte %50 değil lojistik(MatchDribbleBias) = %40 kazanır (gerçek lig ortalaması %37), tavanı MatchDribbleWinMax;
                // ART ARDA ÇALIM: bu sahiplikte geçtiği her rakip kazanma olasılığını × MatchDribbleChain yapar (ChainK). Duran / topu saklayan oyuncuya dalışta taban %50 kalır.
                double p = MatchRatings.Logistic(MatchRatings.Logit(0.50) + _c.MatchDuelSlope * (D - A) - _c.MatchTackleRash * (def.D.Tackle - 0.5) * 2 - (dribbling ? _c.MatchDribbleBias : 0));
                if (dribbling) p = Math.Max(p, 1 - _c.MatchDribbleWinMax);
                p = 1 - (1 - p) * ChainK(h);   // eşit nitelikte %50; müdahale talimatının kazanma bedeli (MatchTackleRash): adamına giren (Get stuck in) sık dalar ama daha kolay geçilir, ayakta kalan (Stay on feet) seyrek dalar ama zamanında girer — talimat ayrıca sıklığı, faulü ve geçilince çıkış süresini değiştirir
                bool defWins = Rnd() < p;
                var lane = LaneOf(h.Team, h.Y); var phase = PhaseOf(h.Team, h.X);
                h.DuelUntil = d.DuelUntil = _tm + 0.5; _duelA = h.P.Id; _duelB = d.P.Id;   // mücadele anı: ikisi de bir adım yerinde (ekranda vurgulanır)
                if (defWins) { d.Rec.DuelsWon++; h.Rec.DuelsLost++; d.Rec.Points += 0.03; h.Rec.Points -= 0.02; def.Stats.TacklesWon++; Bump(d, 0.03); Bump(h, -0.03); if (Diag) { DbgTempo[h.Team, 2]++; if (dribbling) DbgDrib[h.Team, 4]++; } } else { h.Rec.DuelsWon++; d.Rec.DuelsLost++; h.Rec.Points += 0.03; d.Rec.Points -= 0.02; Bump(h, 0.03); Bump(d, -0.03); h.BeatN++; _passFront.Remove(d); }   // ikili mücadele ruh haline küçük iz bırakır
                Emit(MatchEventType.Tackle, h.Team, lane: lane, phase: phase, player: h.P.Id, other: d.P.Id, success: !defWins, text: defWins && _chain != null && _chain.Highlight >= 1 ? $"{Surname(d.P.Name)} wins the ball from {Surname(h.P.Name)}" : "");
                // faul: müdahalede agresiflik ve Dirtiness'a göre
                double foul = _c.MatchFoulPct / 100.0 * (inBox ? _c.MatchBoxFoulK : 0.30) * (0.6 + 0.4 * d.A.Fm(Attr.Aggression) / 20.0) * (0.8 + 0.4 * d.P.Hidden.Fm(HiddenAttr.Dirtiness) / 20.0) * (fromBehind ? 1.6 : 1.0) * FoulInstr(def.D.Tackle) * (1 - _c.MatchFoulPressK * (def.D.Press - 0.5)) * (marker ? (1 + _c.MatchFoulMarkK * (def.D.Mark - 0.5)) * (0.85 + 0.3 * (1 - d.A.Fm(Attr.Marking) / 20.0)) : 1.0) * (d.Rec.Yellow >= 1 ? _c.MatchFoulBookedK : 1.0) * def.ShFoul * (1 + _c.MatchAngerFoulK * d.Anger * (d.Rec.Yellow >= 1 ? _c.MatchAngerBookedK : 1.0));   // müdahale BAŞINA faul talimat ve presle az oynar (takımlar arası faul farkı dar kalsın: sıklık zaten talimat ve presle değişir) — talimat FoulInstr (MatchFoulStayFeet … MatchFoulStuckIn), pres 1 − MatchFoulPressK × (pres − 0,5), markajcının kendi adamına 1 + MatchFoulMarkK × (markaj − 0,5), zayıf Marking (8) ×1,03, iyi (18) ×0,88; sarı kartı olan MatchFoulBookedK; Calm Down bağırışı ×0,8 (sönerek); öfkeli savunmacı × (1 + MatchAngerFoulK × öfke) — sarı kartlı oyuncuda öfkenin payı MatchAngerBookedK (0: sarı kartlı sakinleşir); arkadan müdahalede ×1,6
                if (Rnd() < foul) { Foul(att, def, h, d, phase, lane, fromBehind); return; }
                if (defWins) { h.BeatenUntil = _tm + 1.5; h.TackleCd = _tm + 3.0; var sq = Squirt(); DefenderWon(d, Range(_c.MatchTackleKeep, 0.35), sq.vx, sq.vy, 7); }   /* müdahaleyi kazanan çoğunlukla topu ayağına alır (MatchTackleKeep); alamazsa top açığa seker (rastgele yöne) */   // topu kaptıran 1,5 sn dönemez, 3 sn geri müdahale edemez (pinpon olmasın)
                else { d.BeatenUntil = _tm + 1.0 * (0.25 + 1.5 * def.D.Tackle); d.FollowOf = h; d.FollowUntil = d.BeatenUntil + _c.MatchFollowTime; h.NextDecision = Math.Min(h.NextDecision, _tm + 0.3); }   // geçilen savunmacı yerinden çıkmış sayılır: Get stuck in 1,6 sn ("defenders drawn out of position"), Standard 1,0, Stay on feet 0,4 (ayakta kalır, kale tarafında)
            }
        }

        /// <summary>Müdahale talimatının faul çarpanı: Standard (düğme 0,5) 1; Stay on feet (0,1) MatchFoulStayFeet, Get stuck in (0,9) MatchFoulStuckIn — arası doğrusal (bağırışın kaydırdığı düğme de).</summary>
        private double FoulInstr(double tackle) { double k = (tackle - 0.5) / 0.4; return k < 0 ? 1 + (1 - _c.MatchFoulStayFeet) * k : 1 + (_c.MatchFoulStuckIn - 1) * k; }

        private void Foul(TS att, TS def, PS a, PS d, MatchPhase phase, Lane lane, bool fromBehind = false)
        {
            def.Stats.Fouls++; d.Rec.Fouls++; d.Rec.Points -= 0.02; if (Diag) DbgDrib[att.Index, 5]++;
            a.Anger = Math.Min(1, a.Anger + _c.MatchAngerFouled * (fromBehind ? 1.5 : 1.0) * a.AngerK);   // faul yiyen sinirlenir (MatchAngerFouled; arkadan ×1,5; Aggression'a göre)
            Emit(MatchEventType.Foul, def.Index, lane: lane, phase: phase, player: d.P.Id, other: a.P.Id, text: $"Foul by {Surname(d.P.Name)} on {Surname(a.P.Name)}");
            double cardK = _tm >= _cardFrom ? _cardBoost : 0;   // ilk dakikalarda (maçın kart eşiğinden önce) faul karta dönmez; sonrasında olasılık × MatchEarlyBoost
            bool pressFoul = Gx(att.Index, a.X) < L / 2;   // pres faulü: faul yiyen kendi yarı sahasında (ileride basan oyuncunun faulü) — karta daha az döner (MatchPressFoulYellowK / MatchPressFoulRedK)
            double red = cardK * _c.MatchRedPct / 100.0 * (0.5 + d.P.Hidden.Fm(HiddenAttr.Dirtiness) / 20.0) * (pressFoul ? _c.MatchPressFoulRedK : 1.0);
            double yellow = cardK * _c.MatchYellowPct / 100.0 * (0.7 + 0.6 * d.P.Hidden.Fm(HiddenAttr.Dirtiness) / 20.0) * (phase == MatchPhase.Create ? 1.3 : 1.0) * (def.In.Home ? 1.0 - 0.06 * HomeFill : 1.0 + 0.06 * HomeFill) * (d.Rec.Yellow >= 1 ? _c.MatchYellowBookedK : 1.0) * (1 + _c.MatchAngerCardK * d.Anger * (d.Rec.Yellow >= 1 ? _c.MatchAngerBookedK : 1.0)) * (pressFoul ? _c.MatchPressFoulYellowK : 1.0);   // öfkeli oyuncunun faulü daha çok kart görür (× (1 + MatchAngerCardK × öfke); sarı kartlı oyuncuda öfkenin payı MatchAngerBookedK)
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

        /// <summary>Eksik adam (kırmızı kart, değişiksiz sakatlık): iki takımın düğmeleri yeniden kurulur — fazla olan takım daha çok basar, hattı yükseltir, genişler ve risk alır (adam başına pres +0,12, hat +0,06, genişlik +0,08, risk +0,04);
        /// eksik takım basamaz, derine çekilir, daralır ve direktleşir (adam başına pres −0,15, hat −0,08, genişlik −0,08, tempo −0,04, direktlik +0,08). Ayrıca eksik takımın bütün nitelikleri adam başına %4 düşer (herkes daha çok alan kapatır; enerji adam başına %12 hızlı iner),
        /// fazla takımın alıcıları daha serbest (rakip uzaklığı adam başına ×1,10) ve şutları daha rahattır (xG adam başına ×1,08, baskı −1,5). Eskiden eksik adamın tek etkisi şuttaki baskı payıydı: 11'e 9 kişi oynayan takım %49 topla oynayıp 8,8 şut atıyor, fazla takım 11'e 11'den yalnız %5 fazla şut buluyordu.</summary>
        private void RefreshMenDials()
        {
            for (int i = 0; i < 2; i++)
            {
                var t = _t[i]; var o = _t[1 - i];
                t.Missing = Math.Max(0, 11 - t.Men);
                int adv = Math.Max(0, 11 - o.Men) - t.Missing;
                var d = t.BaseD.Clone();
                if (adv > 0) { d.Press = Math.Min(1, d.Press + 0.12 * adv); d.Line = Math.Min(1, d.Line + 0.06 * adv); d.Width = Math.Min(1, d.Width + 0.08 * adv); d.Risk = Math.Min(1, d.Risk + 0.04 * adv); }
                else if (adv < 0) { int k = -adv; d.Press = Math.Max(0, d.Press - 0.15 * k); d.Line = Math.Max(0, d.Line - 0.08 * k); d.Width = Math.Max(0, d.Width - 0.08 * k); d.Tempo = Math.Max(0, d.Tempo - 0.04 * k); d.Direct = Math.Min(1, d.Direct + 0.08 * k); }
                // bağırışın takım payı: süresi dolana kadar tam, son 5 dakikada doğrusal söner; dolunca sıfırlanır (ShUntil −1e9: bir daha hesaplanmaz)
                double f = t.ShUntil > -1e8 ? Clamp((t.ShUntil - _tm) / 300.0, 0, 1) : 0;
                if (f > 0) { d.Tempo = Clamp(d.Tempo + t.ShTempo * f, 0, 1); d.Press = Clamp(d.Press + t.ShPress * f, 0, 1); d.Risk = Clamp(d.Risk + t.ShRisk * f, 0, 1); d.Line = Clamp(d.Line + t.ShLine * f, 0, 1); d.Tackle = Clamp(d.Tackle + t.ShTackle * f, 0, 1); d.Forward = Clamp(d.Forward + t.ShForward * f, 0, 1); }
                else if (t.ShUntil > -1e8) t.ShUntil = -1e9;
                t.ShFoul = 1 + t.ShFoulK * f; t.ShErr = 1 + t.ShErrK * f; t.ShEff = 1 + t.ShEffK * f;
                // FARKTA VİTES DÜŞÜRME (karar; GameConfig.MatchCoastLead / MatchCoastDials / MatchCoastTimeWaste — Motor §19.7): MatchCoastLead (3) ve üstü farkla öndeki takım maçı yönetir — tempo, pres, risk ve ileri çıkan
                // düğmeleri MatchCoastDials kadar kayar (hücum isteği iner; pres ve nitelikler değişmez: savunması zayıflamaz), zaman geçirmesi en az MatchCoastTimeWaste (Tw). Fark eşiğin altına inince kalkar. Her golde yeniden
                // kurulur; zar çekmez.
                int lead = _r == null ? 0 : (i == 0 ? _r.HomeGoals - _r.AwayGoals : _r.AwayGoals - _r.HomeGoals);
                t.Coast = _c.MatchCoastLead > 0 && lead >= _c.MatchCoastLead;
                if (t.Coast && _c.MatchCoastDials != null && _c.MatchCoastDials.Length >= 4) { var cd = _c.MatchCoastDials; d.Tempo = Clamp(d.Tempo + cd[0], 0, 1); d.Press = Clamp(d.Press + cd[1], 0, 1); d.Risk = Clamp(d.Risk + cd[2], 0, 1); d.Forward = Clamp(d.Forward + cd[3], 0, 1); }
                t.D = d;
            }
        }

        // =====================================================================
        // Ruh hali ve bağırışlar
        // =====================================================================
        private double _moodTick; private int _lastGoalTeam = -1;
        private static readonly double MoodDecayK = Math.Exp(-Dt / 900.0), AngerDecayK = Math.Exp(-Dt / 600.0);   // adım başına sönme: ruh hali 15 dk, öfke 10 dk zaman sabiti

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
        private void MoodTick()
        {
            foreach (var p in _all) if (p.OnPitch) { p.Mood = p.MoodBase + (p.Mood - p.MoodBase) * MoodDecayK; p.Anger *= AngerDecayK; p.MoodF = (1 + p.Mood * p.MoodW) * (1 - 0.03 * p.Distract - 0.02 * p.Anger); }
            if (_tm < _moodTick) return;
            _moodTick = _tm + 5.0;
            foreach (var p in _all)
            {
                if (!p.OnPitch) continue;
                // dalgınlık hedefi: saha oyuncusu 5 dakikadır topa dokunmadıysa yükselmeye başlar (11 dakikada 1); 3+ fark rahatlığı +0,4; son 15 dakika +0,15 × (1 − Concentration/20); Concentration düşükse ×1,3'e kadar, yüksekse ×0,7 — 30 sn zaman sabitiyle hedefe gider
                var t = _t[p.Team]; int diff = (p.Team == 0 ? _r.HomeGoals - _r.AwayGoals : _r.AwayGoals - _r.HomeGoals); double conc = p.A.Fm(Attr.Concentration) / 20.0;
                double target = (p.Gk ? 0 : Clamp((_tm - p.LastTouch - 300) / 360.0, 0, 1)) + (diff >= 3 ? 0.4 : 0) + (_r.TotalSeconds - _tm < 900 ? 0.15 * (1 - conc) : 0);
                target = Clamp(target * (1.3 - 0.6 * conc), 0, 1);
                p.Distract += (target - p.Distract) * 0.15;
                int st = StateOf(p); if (st != p.MoodState) { p.MoodState = st; p.MoodLog.Add(((float)_tm, (sbyte)st)); }
                if (Diag && ((int)_tm) % 30 == 0) System.Threading.Interlocked.Increment(ref DbgMood[st + 3]);
            }
            bool any = false;
            foreach (var t in _t)
            {
                if (t.BerateAt > -1e8 && _tm >= t.BerateAt) { t.BerateAt = -1e9; foreach (var p in t.Pitch) Bump(p, (p.A.Fm(Attr.Determination) >= 13 ? 0.45 : -0.20) * t.BerateK); }   // 10 dk sonra: kararlı oyuncu (Determination ≥ 13) toparlanır, kararsızı daha da düşer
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

        /// <summary>Bağırış (kayıtlı komut, sahiplik başında): bekleme süresindeyse dinlenmez (kura da çekilmez). Bağlama göre (ShoutFit) sahadakilerin ruh haline takım payı ve 15 dakikalık düğme payları (son 5 dk söner):
        /// Encourage +0,20 ruh hali, risk +0,05, ileri +0,03 · Demand More +0,15, tempo +0,05, pres +0,05 (ters: −0,25) · Concentrate +0,08, risk −0,08, hat −0,05, pas hatası −%5 (ters: −0,10, tempo −0,05) ·
        /// Calm Down +0,15, müdahale −0,15, faul ×0,8 · Praise +0,25, bütün nitelikler +%1 (ters: −0,30) · Berate −0,15 hemen, 10 dk tempo +0,08, pres +0,08; 10 dk sonra Determination ≥ 13 olanlar +0,45 (net +0,30), ötekiler −0,20 (ters: −0,40, Composure &lt; 10 olanlar −0,03 puan).
        /// Nötr bağlamda paylar yarıdan az, tepkisizde sıfır. Oyuncu payları duyarlılıkla (Composure) ölçeklenir. Yerinde − ters sayısı MatchReport.ShoutScore'a (maç sonu morale ±1). Yeni bekleme 15–20 dk (kura).
        /// Sürpriz: GameConfig.MatchShoutSurprisePct olasılıkla takım bağırışı beklenmedik karşılar — tepki bir kademe kayar (yerinde → nötr; nötr → yarı yarıya yerinde / ters; ters → nötr; tepkisiz değişmez).</summary>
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
            t.ShTempo = t.ShPress = t.ShRisk = t.ShLine = t.ShTackle = t.ShForward = t.ShFoulK = t.ShErrK = t.ShEffK = 0; t.ShUntil = _tm + 900; t.BerateAt = -1e9;
            double m = 0; string react = fit == 1 ? "the players respond" : fit == 0 ? "a few heads nod" : fit == -1 ? "the players look unsettled" : "no reaction";
            switch (sh)
            {
                case Shout.Encourage: if (fit == 1) { m = 0.20; t.ShRisk = 0.05; t.ShForward = 0.03; } else if (fit == 0) m = 0.07; break;
                case Shout.DemandMore: if (fit == 1) { m = 0.15; t.ShTempo = 0.05; t.ShPress = 0.05; } else if (fit == 0) { m = 0.04; t.ShTempo = 0.03; t.ShPress = 0.03; } else { m = -0.25; t.ShTempo = 0.03; } break;
                case Shout.Concentrate: if (fit == 1) { m = 0.08; t.ShRisk = -0.08; t.ShLine = -0.05; t.ShErrK = -0.05; } else if (fit == 0) { m = 0.03; t.ShRisk = -0.04; t.ShErrK = -0.03; } else { m = -0.10; t.ShTempo = -0.05; }
                    if (fit >= 0) foreach (var p in t.Pitch) p.Distract *= fit == 1 ? 0.4 : 0.7;   // dalgınlık dağılır
                    break;
                case Shout.CalmDown: if (fit == 1) { m = 0.15; t.ShTackle = -0.15; t.ShFoulK = -0.20; } else if (fit == 0) { m = 0.04; t.ShTackle = -0.08; t.ShFoulK = -0.10; } else { m = -0.10; t.ShTackle = -0.08; }
                    if (fit >= 0) foreach (var p in t.Pitch) p.Anger *= fit == 1 ? 0.4 : 0.7;   // öfke yatışır
                    break;
                case Shout.Praise: if (fit == 1) { m = 0.25; t.ShEffK = 0.01; } else if (fit == 0) m = 0.10; else m = -0.30; break;
                default:
                    if (fit == 1) { m = -0.15; t.ShTempo = 0.08; t.ShPress = 0.08; t.ShUntil = _tm + 600; t.BerateAt = _tm + 600; t.BerateK = 1.0; react = "stung into a reaction"; }
                    else if (fit == 0) { m = -0.10; t.ShTempo = 0.04; t.ShPress = 0.04; t.ShUntil = _tm + 600; t.BerateAt = _tm + 600; t.BerateK = 0.6; react = "a few heads drop, a few bristle"; }
                    else { m = -0.40; foreach (var p in t.Pitch) { p.Anger = Math.Min(1, p.Anger + 0.30 * p.AngerK); if (p.A.Fm(Attr.Composure) < 10) p.Rec.Points -= 0.03; } }   // yersiz azar: oyuncular menajere kızar
                    break;
            }
            double mood0 = 0, w0 = 0; int n0 = 0; foreach (var p in t.Pitch) { mood0 += p.Mood; w0 += p.MoodW; n0++; }
            if (m != 0) foreach (var p in t.Pitch) Bump(p, m);
            double mood1 = 0; foreach (var p in t.Pitch) mood1 += p.Mood; if (n0 > 0) { mood0 /= n0; mood1 /= n0; w0 /= n0; }
            if (fit == 1) _r.ShoutScore[team]++; else if (fit == -1) _r.ShoutScore[team]--;
            RefreshMenDials();
            Emit(MatchEventType.Shout, team, success: fit >= 0, text: $"{t.In.Name} {(_halfKick ? "at half-time" : "bench")}: \"{Shouts.Label(sh)}!\" — {react}", secret: true);   // devre arasında verilen bağırış (ikinci yarı başlamadan uygulanır) soyunma odası konuşmasıdır: yorum satırı "at half-time"
            {   // taktik kaydı: bağlam, ruh hali (takım ortalaması ve nitelik çarpanı), 15 dakikalık düğme payları, faul / pas hatası / nitelik katsayıları, bekleme
                var (_, hint) = ShoutFit(team, sh); var parts = new List<string>();
                if (t.ShTempo != 0) parts.Add($"tempo {t.ShTempo:+0.00;-0.00}"); if (t.ShPress != 0) parts.Add($"press {t.ShPress:+0.00;-0.00}"); if (t.ShRisk != 0) parts.Add($"risk {t.ShRisk:+0.00;-0.00}"); if (t.ShLine != 0) parts.Add($"line {t.ShLine:+0.00;-0.00}"); if (t.ShTackle != 0) parts.Add($"tackle {t.ShTackle:+0.00;-0.00}"); if (t.ShForward != 0) parts.Add($"forward {t.ShForward:+0.00;-0.00}");
                if (t.ShFoulK != 0) parts.Add($"fouls ×{1 + t.ShFoulK:0.00}"); if (t.ShErrK != 0) parts.Add($"pass error ×{1 + t.ShErrK:0.00}"); if (t.ShEffK != 0) parts.Add($"all attributes ×{1 + t.ShEffK:0.000}");
                string fitTxt = (fit == 1 ? "fits" : fit == 0 ? "neutral" : fit == -1 ? "backfires" : "no reaction") + (surprise ? " — unexpected reaction" : "");
                TacLog(team, "SHOUT", $"{Shouts.Label(sh)} — {fitTxt} ({hint}) · team mood {mood0:+0.00;-0.00} → {mood1:+0.00;-0.00} (attributes ×{1 + (mood1 - mood0) * w0:0.000}, fades over ~15 min)"
                    + (parts.Count > 0 ? $" · for {(t.ShUntil - _tm) / 60.0:0} min: {string.Join(", ", parts)}" : "") + (t.BerateAt > -1e8 ? $" · in 10 min: Determination ≥ 13 +{0.45 * t.BerateK:0.00} mood, others {-0.20 * t.BerateK:0.00}" : "") + $" · next shout in {t.ShoutCd / 60.0:0.0} min");
            }
            return true;
        }

        // =====================================================================
        // Şut
        // =====================================================================
        /// <summary>TAKTİK ÖDÜNLEŞİMİ (karar: her taktik ayarı bir ödünleşimdir — şut SAYISINI artıran ayar şut KALİTESİNDEN öder; hiçbir kademe ortalamada kazandırmaz). Takımın TAKTİK PAYI düğmelerinden:
        /// pay = Σ MatchTacticTrade[k] × (düğme − 0,5) × 2 — sıra: tempo (0,5'in altı), tempo (0,5'in üstü), pas uzunluğu, geçiş, çalım, genişlik, pres (0,5'in altı), pres (0,5'in üstü), savunma hattı, ileri çıkış, sabır.
        /// Eksi katsayı: düğme yükseldikçe pay düşer. Direkt / kontracı / çalımcı takım çok ama zor pozisyondan vurur, kısa oynayan az ama işlenmiş pozisyondan; ağır tempo sabırla işlenmiş, yüksek tempo savunma
        /// yerleşmeden gelen pozisyon verir (tempo uçlarının yavaşlık / top kaybı bedelini dengeler); geniş oynayan savunmayı açar, topu ceza sahasına kadar işleyen (sabır) az ama temiz pozisyon bulur; önde basan, hattı yüksek tutan, kontraya adam gönderen ve ileri çıkan takım az şut yer ama geçilince temiz
        /// pozisyon verir, geride bekleyen çok şut yer ama kalabalığın içinden (pres ve temponun iki yanı ayrı katsayılı). Düğmeler maç içi değerleriyle (stil + mentalite + talimat + aşinalık + bağırış).</summary>
        private double TacticShare(MatchRatings.Dials d)
        {
            var k = _c.MatchTacticTrade; if (k == null || k.Length < 11) return 0;
            double tp = d.Tempo - 0.5, pr = d.Press - 0.5;
            return ((tp < 0 ? k[0] : k[1]) * tp + k[2] * (d.Direct - 0.5) + k[3] * (d.Counter - 0.5) + k[4] * (d.Dribble - 0.5) + k[5] * (d.Width - 0.5) + (pr < 0 ? k[6] : k[7]) * pr + k[8] * (d.Line - 0.5) + k[9] * (d.Forward - 0.5) + k[10] * (d.Patience - 0.5)) * 2;
        }
        /// <summary>Açık oyun şutunun gol logitine eklenen ödünleşim terimi (penaltı, serbest vuruş, korner kafası hariç): iki takımın taktik payı farkının yarısı — vuran takımın payı yüksekse +, düşükse −.
        /// GÖRELİ: bir takımın şutuna eklenen, öbürününkinden düşülür; aynı taktikle oynayan iki takımda terim sıfırdır, maçın toplam golü değişmez.</summary>
        private double ChanceTrade(MatchRatings.Dials a, MatchRatings.Dials d) => 0.5 * (TacticShare(a) - TacticShare(d));

        /// <summary>xG: uzaklık ve kale açısı; baskı; tür (kafa, penaltı, serbest vuruş sabit tabanlı).</summary>
        private double Xg(PS s, ChanceType type, out double pressure)
        {
            double sx = Gx(s.Team, s.X), sy = Gy(s.Team, s.Y);
            var m = Nearest(1 - s.Team, s.X, s.Y, 3.5);
            double md = m == null ? 99 : Dist(m, s);
            pressure = m == null ? 0 : Eff(m, m.Comp[(int)Comp.Defend]) - 12;
            if (type == ChanceType.Penalty) { pressure = 0; return _c.MatchXg[(int)ChanceType.Penalty]; }
            if (type == ChanceType.FreeKick) { pressure = 0; return LerpC(_c.MatchFreeKickXg, _c.MatchFreeKickXgDist, Dist(sx, sy, L, 34), _c.MatchXg[(int)ChanceType.FreeKick]); }   // serbest vuruş: uzaklığa göre (MatchFreeKickXgDist arasında MatchFreeKickXg — yakından yüksek, 30 m'den düşük)
            double dg = Dist(sx, sy, L, 34);
            double a0 = DMath.Atan2(GoalY0 - sy, L - sx), a1 = DMath.Atan2(GoalY1 - sy, L - sx);
            double ang = Math.Abs(a1 - a0) * 180 / Math.PI;
            double xg = 0.86 * DMath.Exp(-0.105 * dg) * (0.20 + 0.80 * Math.Min(1, ang / 40));   // taban 0,89 (0,95'ti; sezon simülasyonunda maç başına 3,5 gol, 4–5 takım 100 golü geçiyordu → 0,80 ile 2,6–2,7; gol aralığı kuralı %10 düşürünce 0,86 ile yine 2,6; maç içi ruh hali %4 düşürünce 0,89; yapay zekâ menajerin talimatları ve maç içi hamleleri (geride Very Attacking, pres) oyunu açıp 3,2'ye çıkarınca yapay zekâ yumuşatıldı ve 0,86 ile 2,9–3,0 (Premier Lig gerçeği 2,9–3,3); 1,20 ile 4'ü aşıyordu)   // dar açı cezası sert: çizgi dibinden (4 m, 19°) 0,25 → kesme pası tercih edilir
            if (type == ChanceType.Header) xg *= 0.6 * _b.DeliveryMul; else if (type == ChanceType.Corner) xg *= _c.MatchCornerHeaderXg * _b.DeliveryMul;   // kafa: ×0,6 (gerçek kafa xG ~0,07–0,10; ×0,5 ile korner golü neredeyse yoktu)
            if (type == ChanceType.OneOnOne) xg *= (1 + 0.5 * Clamp((dg - 6) / 14.0, 0, 1)) * _c.MatchOneOnOneXg;   // bire bir: uzaktan (20 m) ×1,5'e kadar — kaleciyle karşı karşıya kalan forvet gerçekte ~%40 gol atar; uzaklık modeli 16 m'de 0,2 veriyordu
            if (_b.Holder == s && _tm - s.ReceivedAt < 0.7) xg *= 0.85;   // tek dokunuşla (aceleyle) vuruş: isabet düşer
            bool outBox = sx < 88.5 || Math.Abs(sy - 34) > 20.16;   // ceza sahası dışı (16,5–18 m arası da): uzaktan şut çarpanı
            if (dg > 30) xg *= 0.8; else if (dg > 18 || outBox) xg *= _c.MatchLongShotXg;   // uzaktan şut (18 m+; 22'ydi — kanadın içeri kırıp vurduğu 18–22 m de dahil): gerçek dönüşüm ~%3,5 (eskiden ×0,7 ve kaleci payıyla %1,3'e iniyordu)
            if (md < 1.5) xg *= 0.60; else if (md < 2.5) xg *= 0.75; else if (md < 3.5) xg *= 0.92;   // markajcı üstündeyse (1,5 m) vuruş zor, 2,5 m'de baskı altında, 3,5 m'de hafif — çarpanlar üst üste binince penaltı noktasından baskılı şut 0,03'e iniyordu (gerçek 0,06–0,08)
            int crowd = 0; foreach (var o in _t[1 - s.Team].Pitch) if (!o.Gk && Dist(o, s) < 3.5) crowd++;
            if (crowd >= 2) xg *= 0.85;   // kalabalık ceza sahası: ikinci savunmacı da yakınsa
            else if (m == null && dg < 18 && type != ChanceType.Header && type != ChanceType.Corner) xg *= 1.2;   // ceza sahasında serbest vurucu (3,5 m'de kimse yok): rahat vuruş — penaltı noktasından 0,33 → 0,40, bire birde 0,45 → 0,54
            xg /= 1 + (dg > 18 ? 0.10 : 0.20) * Blockers(s);   // 18 m'den uzakta blok cezası yarım (uzaklık modeli zaten kalabalığı içerir; gerçek uzaktan şut xG ~0,03)
            int advX = _t[1 - s.Team].Missing - _t[s.Team].Missing; if (advX > 0) xg *= 1 + 0.08 * advX;   // eksik rakip: daha çok alan, daha rahat vuruş
            return Clamp(xg, 0.01, 0.6);
        }

        /// <summary>Şut çizgisinde duran rakip saha oyuncuları (kaleye giden koniyi kapatanlar).</summary>
        /// <summary>En yakın RAKİP SAHA OYUNCUSU (kaleci hariç) verilen uzaklık içinde; yoksa null.</summary>
        private PS NearestOutfield(int team, double x, double y, double within)
        {
            PS best = null; double bd = within;
            foreach (var p in _t[team].Pitch) { if (p.Gk) continue; double d = Dist(p.X, p.Y, x, y); if (d < bd) { bd = d; best = p; } }
            return best;
        }

        /// <summary>Bire bir: kaleye 20 m içinde (x &gt; 84), savunma hattının ARKASINA çıkmış — kale tarafında (x'inin 1 m gerisinden ileride) 10 m yanal uzaklıkta hiçbir rakip saha oyuncusu yok, 3 m'sinde de yok — yalnız kaleciyle karşı karşıya.
        /// Şut türü, xG çarpanı ve alınca anında karar buna bağlı. (Yalnız "konide ve 3 m'de adam yok" ölçüsü maçta 11 bire bir sayıyordu; gerçek 0,5–1.)</summary>
        private bool IsOneOnOne(PS s, double sx, double dg)
        {
            if (s.Gk || sx <= 84 || dg >= 20) return false;
            double sy = Gy(s.Team, s.Y);
            foreach (var o in _t[1 - s.Team].Pitch)
            {
                if (o.Gk) continue;
                double ox = Gx(s.Team, o.X), oy = Gy(s.Team, o.Y);
                if (Dist(o, s) < 4.0) return false;
                if (ox > sx - 3.0 && Math.Abs(oy - sy) < 10.0) return false;   // hizasında (3 m geriye kadar) ya da kale tarafında, yakın koridorda savunmacı var: bire bir değil
            }
            return true;
        }

        private int Blockers(PS s)
        {
            double sx = Gx(s.Team, s.X), sy = Gy(s.Team, s.Y); double dx = L - sx, dy = 34 - sy, d = Math.Sqrt(dx * dx + dy * dy); if (d < 1) return 0;
            int n = 0;
            foreach (var o in _t[1 - s.Team].Pitch)
            {
                if (o.Gk) continue;
                double ox = Gx(s.Team, o.X) - sx, oy = Gy(s.Team, o.Y) - sy; double along = (ox * dx + oy * dy) / d; if (along < 0.5 || along > d - 1) continue;
                double across = Math.Abs(ox * dy - oy * dx) / d; if (across < 1.2 + 3.0 * along / d) n++;
            }
            return n;
        }

        private void Shoot(PS shooter, ChanceType type, PS assist)
        {
            var att = _t[shooter.Team]; var def = _t[1 - shooter.Team];
            double sx = Gx(shooter.Team, shooter.X), sy = Gy(shooter.Team, shooter.Y);
            double dg = Dist(sx, sy, L, 34);
            if (Diag) { DiagShot(shooter); if (_dirLostTeam == 1 - shooter.Team && _tm - _dirLostAt <= 10.0) { DbgDir[_dirLostTeam, 3]++; DbgDir[_dirLostTeam, 4] += (long)(1000 * Xg(shooter, type, out _)); } if (_dribWinTeam == shooter.Team && _tm - _dribWinAt <= 6.0) { DbgDrib[shooter.Team, 6]++; DbgDrib[shooter.Team, 7] += (long)(1000 * Xg(shooter, type, out _)); } }
            // pozisyon türü: kesme pası = çizgi dibinden / yarı alandan (84 m+, orta çizgiden 12 m+ dışarıdan) geriye gelen pasla 3 sn içinde ceza sahası önünde / içinde vuruş; bire bir; uzaktan; ceza sahası şutu
            bool fromCutBack = assist != null && _tm - shooter.ReceivedAt < 3.0 && shooter.AssistFromX > 84 && Math.Abs(shooter.AssistFromY - 34) > 12 && shooter.AssistFromX > sx + 1 && dg < 22;
            bool outside = sx < 88.5 || Math.Abs(sy - 34) > 20.16;   // ceza sahası dışından vuruş: uzaktan şut niteliği (LongShot bileşiği) sayılır
            bool rounded = type == ChanceType.OneOnOne && _tm <= shooter.RoundedUntil; shooter.RoundedUntil = -1e9;   // kaleciyi geçip vuruyor (TryRoundKeeper)
            if (type == ChanceType.BoxShot) type = dg > 25 ? ChanceType.LongShot : fromCutBack ? ChanceType.CutBack : IsOneOnOne(shooter, sx, dg) || sx > 94 && dg < 9 && NearestOutfield(1 - shooter.Team, shooter.X, shooter.Y, 4.0) == null && Blockers(shooter) == 0 ? ChanceType.OneOnOne : ChanceType.BoxShot;   // bire bir: kaleciyle karşı karşıya (konide ve 3 m'de saha oyuncusu yok), eskiden yalnız altıpas çevresi (94 m+, 9 m) sayılıyordu
            if (Diag && type == ChanceType.OneOnOne) { DbgOne[0]++; DbgOne[1] += dg; if (_tm - shooter.ReceivedAt < 1.0) DbgOne[2]++; if (shooter.AssistFromX > 0 && shooter.AssistFromX < sx - 8) DbgOne[3]++; if (shooter.CarryM > 5) DbgOne[4]++; if (Math.Abs(sy - 34) > 12) DbgOne[5]++; if (shooter.ReceivedFrom < 0) DbgOne[6]++; if (_b.LastTeam != shooter.Team) DbgOne[7]++; if (shooter.AssistFromX > 84 && Math.Abs(shooter.AssistFromY - 34) > 12) DbgOne[8]++; if (sx > 94) DbgOne[9]++; }
            if (Diag)
            {
                DbgP(shooter, 0);
                if (type == ChanceType.Penalty || type == ChanceType.FreeKick || type == ChanceType.Corner) DbgP(shooter, 6);
                else { if (assist != null) DbgP(shooter, 1); else DbgP(shooter, 2); if (shooter.CarryM > 5) DbgP(shooter, 3); if (_tm - shooter.ReceivedAt < 1.0) DbgP(shooter, 4); if (type == ChanceType.Header) DbgP(shooter, 14); }
            }
            double xg = Xg(shooter, type, out double pressure);
            if (Diag && shooter.WideAtt && type != ChanceType.Penalty && type != ChanceType.FreeKick) { var mdp = Nearest(1 - shooter.Team, shooter.X, shooter.Y, 3.5); DbgWing[46]++; DbgWing[47] += (long)(dg * 10); DbgWing[48] += (long)(Math.Abs(sy - 34) * 10); DbgWing[49] += Blockers(shooter) * 10; if (mdp != null && Dist(mdp, shooter) < 2.5) DbgWing[50]++; if (sx > 88.5 && Math.Abs(sy - 34) < 20.16) DbgWing[52]++; if (_tm - shooter.ReceivedAt < 0.7) DbgWing[53]++; DbgWing[51] += (long)(xg * 1000); }
            if (Diag) { System.Threading.Interlocked.Increment(ref DbgShot[0]); if (shooter.Row == 0) { System.Threading.Interlocked.Increment(ref DbgShot[1]); System.Threading.Interlocked.Increment(ref DbgShot[2 + shooter.GainKind]); if (sx > 99 && Math.Abs(sy - 34) < 10) System.Threading.Interlocked.Increment(ref DbgShot[8]); if (xg < 0.08) System.Threading.Interlocked.Increment(ref DbgShot[9]); if (_tm - shooter.ReceivedAt < 1.0) System.Threading.Interlocked.Increment(ref DbgShot[10]); if (shooter.CarryM > 5) System.Threading.Interlocked.Increment(ref DbgShot[11]); if (type == ChanceType.Header || type == ChanceType.Corner) System.Threading.Interlocked.Increment(ref DbgShot[12]); if (_tm - _lastShotTm < 5.0) System.Threading.Interlocked.Increment(ref DbgShot[13]); } if (shooter.Row == 0 && shooter.LooseSrc >= 0) System.Threading.Interlocked.Increment(ref DbgShot2[shooter.LooseSrc]); _lastShotTm = _tm; }
            double fin = Eff(shooter, type switch { ChanceType.Header => shooter.Comp[(int)Comp.Heading], ChanceType.Corner => shooter.Comp[(int)Comp.Heading], ChanceType.LongShot => shooter.Comp[(int)Comp.LongShot], ChanceType.Penalty => shooter.Comp[(int)Comp.Penalty], ChanceType.FreeKick => shooter.Comp[(int)Comp.FreeKick], ChanceType.OneOnOne => shooter.Comp[(int)Comp.Finish], _ => shooter.Comp[(int)(outside ? Comp.LongShot : Comp.Finish)] });
            var gk = def.Gk;
            double gkv = gk == null ? 3 : Eff(gk, type == ChanceType.Header || type == ChanceType.Corner ? gk.Comp[(int)Comp.GkAerial] : gk.Comp[(int)Comp.GkStop]);
            if (def.Men < 11) pressure -= 1.5 * (11 - def.Men);
            // Yıldız freni: bitiricilik 15'in üstünde yarı etkili (19 → 17: kimse her pozisyonu gole çevirmez); savunma maç içinde tehlikeli adama alışır — gol atanın sonraki şutları zorlaşır (MatchStarGoalBrake 0,5 logit / gol: 2. gol ×0,61, 3. ×0,37 oran)
            // ve dördüncü şutundan sonra her şut biraz daha sıkı kapatılır (MatchStarShotBrake 0,15 logit / şut: 6. şut ×0,64, 8. ×0,47) — sezon simülasyonunda yıldız forvet maçta 12 şut atıp 5 gol buluyor, takımının gollerinin üçte ikisini atıyordu (0,35 / 0,12 ile sezonda 40–50 gol)
            bool freeKick = type == ChanceType.FreeKick;   // serbest vuruş: vurucunun niteliği tam sayılır (15 üstü yarılanmaz, yıldız freni yok), eğimi ayrı (MatchFreeKickSlope) — iyi frikikçi belirgin fark eder
            double finC = !freeKick && fin > 15 ? 15 + (fin - 15) * 0.5 : fin;
            double brake = type == ChanceType.Penalty || freeKick ? 0 : _c.MatchStarGoalBrake * Math.Max(0, shooter.Rec.Goals - 1) + _c.MatchStarShotBrake * Math.Max(0, shooter.Rec.Shots - 3);   // GameConfig: gol başına (2. golden sonra) ve şut başına (4. şuttan sonra) logit freni
            bool header = type == ChanceType.Header || type == ChanceType.Corner;   // kafa vuruşu: eğimi ayrı (MatchHeaderSlope — kafacının niteliği belirgin fark eder); orta / serbest vuruş kafasına ayrı gol payı (MatchHeaderBias)
            double trade = type == ChanceType.Penalty || freeKick || type == ChanceType.Corner ? 0 : ChanceTrade(att.D, def.D);   // taktik ödünleşimi (açık oyun): iki takımın taktik payı farkının yarısı
            double q = MatchRatings.Logistic(MatchRatings.Logit(xg) + trade + (type == ChanceType.Penalty ? 0 : _c.MatchFinishBias) + (outside && !freeKick && type != ChanceType.Penalty ? _c.MatchLongShotBias : 0) + (type == ChanceType.Header ? _c.MatchHeaderBias : 0) + (freeKick ? _c.MatchFreeKickSlope : header ? _c.MatchHeaderSlope : _c.MatchFinishSlope) * (finC - 12) - _c.MatchKeeperSlope * (gkv - 12) - _c.MatchPressureSlope * pressure - brake);   // MatchFinishBias: gol/xG ≈ 1 olsun (gol aralığı kuralı ve baskı payı xG'nin altına çekiyordu)
            q = Clamp(q, 0.005, 0.95);
            // kaleci yerinde mi: şutun uçuş süresinde (uzaklık / 24 m/s) kaleye dönemeyecek kadar çıkmışsa kale boştur — izin 4,5 m (açı kapatan kalecinin normal yeri + uzanma) + 6 m/s × uçuş; kaleden uzaklaşırken koşuyorsa
            // dönüş payı (hızı × 0,6 sn) uzaklığa eklenir. Kaleyi bulan şut kurtarılamaz, goldür; boş kaleye nişan da daha iyi tutar (0,55 + 0,015 × (bitirici − 10)). Beklenen gol de buna göre: q + (1 − q) × isabet
            double gkOff = gk == null ? 99 : (L - 0.8) - Gx(shooter.Team, gk.X) + Math.Max(0, -(shooter.Team == 0 ? gk.VX : -gk.VX)) * 0.6;
            bool flap = gk != null && _tm < gk.FlapUntil && type != ChanceType.Penalty;   // kaleci havadan topu ıskaladı (KeeperClaim): kale boş
            bool gkClose = !rounded && !flap && gk != null && Dist(gk, shooter) < 4.0 && Gx(shooter.Team, gk.X) > sx;   // kaleci vurucunun dibinde ve kale tarafında: açıyı kapatmış, çıkık sayılmaz; kurtarış gövdesiyle olur
            bool gkOut = rounded || flap || type != ChanceType.Penalty && !gkClose && gkOff > 4.5 + 6.0 * (dg / 24.0);
            if (gkOut) q = Clamp(q + (1 - q) * Clamp(0.55 + 0.015 * (fin - 10), 0.3, 0.8), 0.005, 0.97);
            if (rounded) q = Clamp(Math.Max(q, Range(_c.MatchRoundFinish, q)), 0.005, 0.97);   // kaleciyi geçen boş kaleye vurur: isabet MatchRoundFinish aralığından
            // KALECİ YANDA KALMIŞ (karar: kale önüne hızlı gelen ara pas / kesme pasında kaleci yerine yetişemediyse şut doğrudan goldür). Kalecinin olması gereken yanal yer: vurucu–kale ortası doğrusunda, kendi
            // derinliğinde (direklerin içinde); ondan uzaklığı, hoşgörü (MatchKeeperCaughtTol) ve şutun uçuşunda kapatabileceği yol (MatchKeeperCaughtSpeed m/sn × (uçuş − MatchKeeperCaughtReact sn)) düşüldükten sonra
            // MatchKeeperCaughtSpan m'ye ulaşıyorsa kale tam boş sayılır: gol olasılığı en az MatchKeeperCaughtFinish (aralık, kurayla) × boşluk payı; tam boşta kurtarış yoktur. Ayakla, açık oyundan vuruşta.
            bool stranded = false;
            if (!gkOut && !gkClose && gk != null && (type == ChanceType.BoxShot || type == ChanceType.CutBack || type == ChanceType.OneOnOne))
            {
                double gdp = Math.Max(0, L - Gx(shooter.Team, gk.X)), sdp = Math.Max(0.1, L - sx);
                double idealY = 34 + Clamp((sy - 34) * Clamp(gdp / sdp, 0, 1), -_c.MatchKeeperSideMax, _c.MatchKeeperSideMax);
                double ftS = dg / (24.0 * BallK), cover = _c.MatchKeeperCaughtSpeed * Math.Max(0, ftS - _c.MatchKeeperCaughtReact);
                double open = _c.MatchKeeperCaughtSpan > 0 ? Clamp((Math.Abs(Gy(shooter.Team, gk.Y) - idealY) - _c.MatchKeeperCaughtTol - cover) / _c.MatchKeeperCaughtSpan, 0, 1) : 0;
                if (open > 0) { q = Clamp(Math.Max(q, open * Range(_c.MatchKeeperCaughtFinish, q)), 0.005, 0.97); if (open >= 0.999) { gkOut = true; stranded = true; } }   // tam boş: kurtarış yok (kalan dışarı / direk / blok)
            }
            // KALECİ YERDE (karar): yumrukladığı / çeldiği şutun ardından MatchParryDown sn — bu sürede vurulan açık oyun şutunda gol olasılığı en az MatchParryDownFinish (aralık, kurayla) × yakınlık payı
            // (kaleye MatchParryDownDist[0] m ve yakından tam, [1] m ve öteden yok; arası doğrusal). Kaleci yine de kurtarabilir (ikinci kurtarış); penaltı, serbest vuruş ve korner dışında.
            bool rebound = false;
            if (!gkOut && gk != null && _tm < gk.DownUntil && type != ChanceType.Penalty && type != ChanceType.FreeKick && type != ChanceType.Corner)
            {
                var dd = _c.MatchParryDownDist; double d0 = dd != null && dd.Length > 0 ? dd[0] : 8, d1 = dd != null && dd.Length > 1 ? dd[1] : d0;
                double near = d1 > d0 ? Clamp((d1 - dg) / (d1 - d0), 0, 1) : dg <= d0 ? 1 : 0;
                if (near > 0) { q = Clamp(Math.Max(q, near * Range(_c.MatchParryDownFinish, q)), 0.005, 0.97); rebound = true; }
            }
            att.Stats.Shots++; att.Stats.Xg += q; shooter.Rec.Shots++;
            if (Diag) { DbgPacked[att.Index, Math.Min(10, Packed(att.Index))]++; DbgPackedXg[att.Index, Math.Min(10, Packed(att.Index))] += q; }
            if (_cntOwnHalf && _chain != null && _tm - _chain.StartSecond <= 15) { DbgCounter[att.Index, 2]++; DbgCounter[att.Index, 3] += (long)Math.Round(q * 1000); _cntOwnHalf = false; }
            if (_chain == null || _chain.Team != shooter.Team) StartChain(shooter.Team);
            _chain.Shot = true; _chain.Xg = Math.Max(_chain.Xg, q);
            if (q >= 0.20) { att.Stats.BigChances++; _chain.Highlight = Math.Max(_chain.Highlight, 3); } else _chain.Highlight = Math.Max(_chain.Highlight, 2);
            if (assist != null && type != ChanceType.Header && type != ChanceType.Corner) { assist.Rec.ChancesCreated++; assist.Rec.Points += 0.08; }
            ShotOutcome outcome;
            // Gol aralığı: son golden sonra 3–6 dk (golde çekilir) geçmeden gol olmaz — kura yine çekilir (akış aynı), "gol" çıkarsa şut kurtarılır / bloklanır / direkten döner (boş kalede direk):
            // üst üste bir dakika arayla goller gerçek dışı görünüyordu. İstatistikte xG ve isabet sayılır (büyük kurtarış).
            bool goalWindow = _tm - _lastGoalTm < _goalGap;
            bool goalRoll = Rnd() < q;
            if (goalRoll && !goalWindow) outcome = ShotOutcome.Goal;
            else
            {
                // GOL OLMAYAN ŞUTUN SONU, uzaklığa göre (GameConfig.MatchShotMiss* / MatchShotBlock*): önce "dışarı mı?" — yakından nadir (altıpastan dışarı giden şut gerçek dışı duruyordu), uzaktan çoğu;
                // sonra önünde adam varsa blok; kalan kaleyi bulur ve kurtarılır. Eskiden uzaklıktan bağımsız üçte biri kurtarılıyor, kalanın çoğu dışarı gidiyordu (her bölgede %35–40 dışarı, isabet %44).
                bool setPiece = type == ChanceType.Penalty || type == ChanceType.FreeKick;
                // blokçu SAHA OYUNCUSUDUR (karar): vurucunun dibindeki kaleci blokçu sayılmaz — onun durdurduğu şut kurtarıştır (isabetli şut ve kurtarış yazılır; eskiden dibine girmiş kalecinin durdurduğu şutların çoğu "blok" yazılıyordu)
                var blocker = setPiece ? null : NearestOutfield(def.Index, shooter.X, shooter.Y, 2.5); int nb = setPiece ? 0 : Blockers(shooter);
                double pMiss = type == ChanceType.Penalty ? 0.10 : Clamp((ShotMissBase(dg) - _c.MatchShotMissSkill * (fin - 12) + (type == ChanceType.Header || type == ChanceType.Corner ? _c.MatchShotMissHeader : 0)) * (type == ChanceType.OneOnOne ? _c.MatchOneOnOneMiss : 1), 0.02, 0.90);   // bire birde dışarı atma daha seyrek (× MatchOneOnOneMiss): kaçan bire birin çoğu kaleci kurtarışı
                double pBlock = type == ChanceType.Penalty ? 0 : type == ChanceType.FreeKick ? _c.MatchFreeKickWall
                    : blocker != null || nb > 0 ? Math.Min(_c.MatchShotBlockMax, _c.MatchShotBlockBase + _c.MatchShotBlockPer * nb + (blocker != null ? _c.MatchShotBlockNear : 0)) : gkClose ? 0 : _c.MatchShotBlockFree;   // önünde saha oyuncusu yokken dibindeki kaleciye giden şut bloklanmaz: kurtarılır
                if (goalRoll && goalWindow && gkOut) outcome = ShotOutcome.Post;   // boş kaleye giden top gol aralığında direğe çarpar (kurtarış yok)
                else if (goalRoll && goalWindow && gk != null) { outcome = ShotOutcome.Saved; gk.Rec.Saves++; gk.Rec.Points += 0.20; att.Stats.OnTarget++; shooter.Rec.OnTarget++; shooter.Rec.Points += 0.02; }   // gol olacak şut gol aralığında: büyük kurtarış
                else if (Rnd() < pMiss) outcome = Rnd() < 0.12 ? ShotOutcome.Post : ShotOutcome.Missed;   // dışarı giden şutların %12'si direğe çarpar
                else if (Rnd() < pBlock) { outcome = ShotOutcome.Blocked; att.Stats.Blocked++; }
                else if (!gkOut && gk != null) { outcome = ShotOutcome.Saved; gk.Rec.Saves++; gk.Rec.Points += q >= 0.20 ? 0.20 : 0.10; att.Stats.OnTarget++; shooter.Rec.OnTarget++; shooter.Rec.Points += 0.02; }
                else outcome = Rnd() < 0.12 ? ShotOutcome.Post : ShotOutcome.Missed;   // kaleci çıkmışsa kurtarış yok: kaleyi bulan goldü (q'ya katıldı), kalanı dışarı
            }
            _missOver = outcome == ShotOutcome.Missed && Rnd() < 0.5;   // isabetsiz şutların yarısı üstten
            if ((freeKick || outside) && (outcome == ShotOutcome.Goal || outcome == ShotOutcome.Saved || outcome == ShotOutcome.Post)) _chain.Highlight = Math.Max(_chain.Highlight, 3);   // kaleyi bulan uzaktan şut / serbest vuruş her zaman haylayt
            double wideK = _c.MatchMissWideDist > 0 ? Clamp(dg / _c.MatchMissWideDist, 0.25, 1) : 1;   // yakından kaçan şut direğin dibinden kaçar: yandan kaçma payı uzaklıkla ölçeklenir (MatchMissWideDist m ve ötesinde tam, 5 m'den dörtte biri) — kalenin dibinden metrelerce auta giden şut yok
            double missR = Rnd(); _missWide = outcome == ShotOutcome.Missed && !_missOver ? (missR < 0.60 ? 0.4 + Rnd() * 1.2 : missR < 0.90 ? 1.6 + Rnd() * 1.9 : 3.5 + Rnd() * 2.5) * wideK : 0;   // yandan kaçan: %60 direği sıyırır (ekrandaki direğin 0,4–1,6 m dışından), %30 1,6–3,5 m, %10 3,5–6 m
            string who = Surname(shooter.P.Name), kind = ChanceLabel(type);
            if (outcome != ShotOutcome.Goal && q >= 0.20) { shooter.Rec.Points -= 0.15; Bump(shooter, -0.30); if (outcome == ShotOutcome.Saved && gk != null) Bump(gk, 0.15); }   // kaçan büyük pozisyon vurucuyu üzer (−0,30); büyük kurtarış kaleciyi canlandırır (+0,15)
            var lane = LaneOf(shooter.Team, shooter.Y);
            if (Diag && type != ChanceType.Penalty) { int db = dg < 6 ? 0 : dg < 11 ? 1 : dg < 16.5 ? 2 : dg < 20 ? 3 : dg < 25 ? 4 : 5; System.Threading.Interlocked.Increment(ref DbgDist[db]); if (outcome == ShotOutcome.Goal) System.Threading.Interlocked.Increment(ref DbgDist[6 + db]); if (shooter.Row == 0) System.Threading.Interlocked.Increment(ref DbgDist[12 + db]); else if (shooter.Row >= 2) System.Threading.Interlocked.Increment(ref DbgDist[18 + db]); }
            // Geç bayrak sürerken atılan gol sayılmaz: top ağlara gider (uçuş golle aynı), skor ve istatistik değişmez; top ağa girince düdük (ShotLanded → LateOffsideTick)
            bool offGoal = outcome == ShotOutcome.Goal && _lateP != null && att.Index == _lateP.Team;
            if (offGoal)
            {
                _offGoal = true;
                Emit(MatchEventType.Chance, att.Index, lane: lane, phase: MatchPhase.Shot, player: shooter.P.Id, other: assist?.P.Id ?? -1, success: false, chance: type, xg: q, outcome: outcome, text: $"{who} — {kind}, in the net…");
            }
            else if (outcome == ShotOutcome.Goal)
            {
                att.Stats.OnTarget++; att.Stats.Goals++; shooter.Rec.OnTarget++;
                if (att.Index == 0) _r.HomeGoals++; else _r.AwayGoals++;
                if (_c.MatchCoastLead > 0 && (_t[0].Coast || _t[1].Coast || Math.Abs(_r.HomeGoals - _r.AwayGoals) >= _c.MatchCoastLead)) RefreshMenDials();   // farkta vites düşürme: fark eşiğe ulaştı ya da altına indi
                shooter.Rec.Goals++; shooter.Rec.Points += type == ChanceType.Penalty ? 0.30 : 0.50;
                _lastGoalTm = _tm; _goalGap = 180 + Rnd() * 180; _lastGoalTeam = att.Index;   // sonraki gol en erken 3–6 dk sonra
                if (assist != null) { assist.Rec.Assists++; assist.Rec.Points += 0.30; }
                foreach (var p in def.Pitch) { p.Rec.Points -= p.Gk ? 0.20 : p.Row >= 3 ? 0.12 : p.Row == 2 ? 0.08 : 0.05; Bump(p, p.Gk || p.Row >= 4 ? -0.30 : -0.18); if (_r.TotalSeconds - _tm < 600) p.Anger = Math.Min(1, p.Anger + 0.15 * p.AngerK); }   // son 10 dakikada yenen gol sinir de yapar   // yenilen gol bütün takımın puanını düşürür: kaleci 0,20, defans 0,12, orta saha 0,08, ileri 0,05; ruh hali: kaleci / savunma −0,30, ötekiler −0,18
                foreach (var p in att.Pitch) if (p != shooter) { p.Rec.Points += 0.04; Bump(p, p == assist ? 0.25 : 0.12); }   // atılan gol takım arkadaşlarına +0,04 (golcü 0,50, asist 0,30 ayrıca); ruh hali: golcü +0,50, asist +0,25, ötekiler +0,12
                Bump(shooter, 0.50);
                _chain.Goal = true; _chain.Highlight = 4;
                Emit(MatchEventType.Goal, att.Index, lane: lane, phase: MatchPhase.Shot, player: shooter.P.Id, other: assist?.P.Id ?? -1, success: true, chance: type, xg: q, outcome: outcome,
                    text: $"GOAL! {who} ({kind}{(assist != null ? ", assist " + Surname(assist.P.Name) : "")}{(rounded ? ", after rounding the keeper" : stranded ? ", with the keeper stranded" : flap ? ", after the keeper missed the cross" : gkOut ? ", into an empty net" : rebound ? ", on the rebound" : "")}) — {_r.HomeName} {_r.HomeGoals}-{_r.AwayGoals} {_r.AwayName}");
            }
            else
            {
                if (outcome == ShotOutcome.Saved)
                {   // kurtarış türü topun kaleciye kadar gittiği yola göre (MatchSaveCatchDist arasında): yakından vurulan top tutulmaz, çoğu yumruklanır / gövdeden seker (MatchSaveCatch = tutma payı, MatchSaveTipShare = tutulmayanın kornere giden payı)
                    double travel = gk != null ? Math.Min(dg, Dist(gk, shooter)) : dg;
                    double pCatch = LerpC(_c.MatchSaveCatch, _c.MatchSaveCatchDist, travel, 0.45), pTip = LerpC(_c.MatchSaveTipShare, _c.MatchSaveCatchDist, travel, 0.545);
                    double rs = Rnd(); _saveKind = rs < pCatch ? 0 : rs < pCatch + (1 - pCatch) * pTip ? 1 : 2;   // 0 tutar · 1 kornere çeler · 2 önüne yumruklar / çeler
                }
                string how = outcome == ShotOutcome.Saved ? (_saveKind == 0 ? $"caught by {(gk != null ? Surname(gk.P.Name) : "the keeper")}" : _saveKind == 1 ? $"tipped behind by {(gk != null ? Surname(gk.P.Name) : "the keeper")}" : $"punched clear by {(gk != null ? Surname(gk.P.Name) : "the keeper")}") : outcome == ShotOutcome.Blocked ? "blocked" : outcome == ShotOutcome.Post ? "hits the post" : _missOver ? "over the bar" : _missWide < 1.6 ? "just wide" : "wide";
                Emit(MatchEventType.Chance, att.Index, lane: lane, phase: MatchPhase.Shot, player: shooter.P.Id, other: assist?.P.Id ?? -1, success: false, chance: type, xg: q, outcome: outcome, text: $"{who} — {kind}, {how}");
            }
            _r.Events[_r.Events.Count - 1].Dist = dg;   // şut olayı az önce yazıldı (gol / pozisyon): vuruş uzaklığı
            // topun uçuşu: sonuca göre hedef
            double tx, ty; bool over = _missOver;
            switch (outcome)
            {
                case ShotOutcome.Goal: tx = L + 1.2; ty = 34 + (Rnd() * 2 - 1) * 3.2; break;
                case ShotOutcome.Post: tx = L; ty = Rnd() < 0.5 ? 34 - DrawnPost + 0.15 : 34 + DrawnPost - 0.15; break;   // çizili direğin iç yüzü: top oradan geri döner
                case ShotOutcome.Saved:
                {
                    // kurtarılan şut kaleye gider; kaleci oraya atlar: top kalecinin yetişebileceği kadar yana (uçuş süresine göre 1–2,8 m), kale çizgisinin 0,8 m önüne
                    double ft = Dist(sx, sy, L, 34) / (24.0 * BallK), reach = Math.Min(2.8, 1.0 + 2.6 * ft);
                    double gy0 = gk != null ? Gy(shooter.Team, gk.Y) : 34; double side = Rnd() < 0.5 ? -1 : 1;
                    if (gkClose) { tx = Gx(shooter.Team, gk.X) + 0.3; ty = gy0 + side * 0.6; break; }   // açıyı kapatmış kaleci: top gövdesine / eline çarpar, olduğu yerde kurtarır
                    tx = L - 0.8; ty = Clamp(gy0 + side * reach * (0.5 + 0.5 * Rnd()), GoalY0 + 0.3, GoalY1 - 0.3); break;
                }
                case ShotOutcome.Blocked: tx = sx + (type == ChanceType.FreeKick ? 9.0 : 2.5); ty = sy + Gauss() * 1.5; break;   // serbest vuruşta baraj 9 m ileride
                default:   // dışarı: yarısı direğin yanından — ekrandaki kale çizimi 10,6 m geniş (direkler orta çizgiden 5,3 m), top çizili direğin dışından geçer: %60 sıyırır (0,4–1,6 m), %30 1,6–3,5 m, %10 3,5–6 m —, yarısı üstten (kale ağzının üstünden aşar, 5–9 m geriye düşer)
                    if (!over) { tx = L + 1.5; ty = Rnd() < 0.5 ? 34 - DrawnPost - _missWide : 34 + DrawnPost + _missWide; }
                    else { tx = L + 6 + Rnd() * 5; ty = 34 + (Rnd() * 2 - 1) * 3.0; }
                    break;
            }
            double gx = Gx(shooter.Team, tx), gy = Gy(shooter.Team, ty); double d = Dist(shooter.X, shooter.Y, gx, gy);
            // şut hızı: kafa 12–16 m/s; penaltı 22–26; serbest vuruş 20–26; ayakla 16 + 10 × bitirici_etkin/20 (+3 uzaktan) ± 2,5 (Gauss), 14–32 m/s — her şut aynı hızda değil: plase yavaş, sert vuruş hızlı
            double shotSpeed = type == ChanceType.Header || type == ChanceType.Corner ? 12 + 4 * Rnd() : type == ChanceType.Penalty ? 22 + 4 * Rnd() : type == ChanceType.FreeKick ? 20 + 6 * Rnd() : Clamp(16 + 10 * fin / 20.0 + (dg > 20 ? 3 : 0) + Gauss() * 2.5, 14, 32);
            _b.State = BallState.Flight; _b.Holder = null; _b.FX0 = _b.X; _b.FY0 = _b.Y; _b.FX1 = gx; _b.FY1 = gy; _b.FT0 = _tm; _b.Rolled.Clear(); _b.FT1 = _tm + Math.Max(0.3 / BallK, d / (shotSpeed * BallK));
            _b.Lofted = type == ChanceType.FreeKick; _b.Chip = over; _b.Throw = false; /* üstten kaçan şut yükselir (aşırtma yüksekliği): gölgeyle okunur */ _b.IsShot = true; _b.IsCross = false; _b.Switch = false; _b.Central = false; _b.Rushed = false; _b.Receiver = null; _b.Passer = shooter; _b.Outcome = outcome; _b.LastTeam = shooter.Team; _lastShotTeam = shooter.Team; _kick = true;
            shooter.TX = shooter.X; shooter.TY = shooter.Y; shooter.NextDecision = _tm + 2;
            if (outcome == ShotOutcome.Goal) { _scorer = shooter; _celebKind = _rng.Next(5); }
        }

        /// <summary>Gol olmayan şutun dışarı gitme olasılığının tabanı, uzaklığa göre (GameConfig.MatchShotMiss*: ≤ 5 m · 9 · 14 · 20 · 27 m+, arası doğrusal).</summary>
        private double ShotMissBase(double dg)
        {
            double Lerp(double a, double b, double t) => a + (b - a) * Clamp(t, 0, 1);
            if (dg <= 9) return Lerp(_c.MatchShotMissNear, _c.MatchShotMissClose, (dg - 5) / 4.0);
            if (dg <= 14) return Lerp(_c.MatchShotMissClose, _c.MatchShotMissBox, (dg - 9) / 5.0);
            if (dg <= 20) return Lerp(_c.MatchShotMissBox, _c.MatchShotMissEdge, (dg - 14) / 6.0);
            return Lerp(_c.MatchShotMissEdge, _c.MatchShotMissLong, (dg - 20) / 7.0);
        }

        private double _lastGoalTm, _goalGap;   // iki gol arası en az 3–6 dk (her golde yeniden çekilir): bu süre içinde kaleyi bulan şut gol olmaz — kurtarılır, bloklanır, direkten döner
        private bool _missOver; private double _missWide; private int _saveKind;   // son isabetsiz şut üstten mi (yorum ve uçuş yüksekliği); son kurtarışın türü (0 tutar · 1 kornere · 2 yumruk)
        private void ShotLanded()
        {
            int team = _lastShotTeam; var def = _t[1 - team];
            switch (_b.Outcome)
            {
                case ShotOutcome.Post:
                {
                    // direkten döner: sahaya doğru 7–10 m/s, çapraz; %30 kale çizgisini geçer (kale vuruşu), gerisi oyunda boş top
                    double back = team == 0 ? -1 : 1; double vy = (_b.Y < 34 ? 1 : -1) * (2 + Rnd() * 4);
                    if (Rnd() < 0.30) SetRestart(Restart.GoalKick, 1 - team, Gx(1 - team, 5.5), 34, 4.0);
                    else Loose(_b.X + back * 0.8, _b.Y, back * (7 + Rnd() * 3), vy, team, 0.6, 1.5, 8);
                    break;
                }
                case ShotOutcome.Goal:
                    if (_offGoal)
                    {   // geç bayrak: top ağda, sevinç başlar — 1,5 sn sonra düdük (gol iptal, ofsayt); sahiplik düdüğe kadar sürer (olay o sahipliğe yazılır)
                        _b.State = BallState.Dead; _b.Holder = null; _restart = Restart.None; _deadPath.Clear(); _offGoalAt = _tm + 1.5;
                        break;
                    }
                    // sevinç (top ağda) GameConfig.MatchGoalCelebration aralığından (9–12 sn; eskiden 6–9 — kısa kalıyordu), sonra yiyen takım ortadan başlar
                    _b.State = BallState.Dead; _b.Holder = null; _restart = Restart.None; _deadPath.Clear(); EndChain();
                    double celLo = _c.MatchGoalCelebration != null && _c.MatchGoalCelebration.Length > 0 ? _c.MatchGoalCelebration[0] : 9, celHi = _c.MatchGoalCelebration != null && _c.MatchGoalCelebration.Length > 1 ? _c.MatchGoalCelebration[1] : celLo;
                    _pendingKickOff = true; _restartTeam = 1 - team; _restartAt = _tm + celLo + Rnd() * Math.Max(0, celHi - celLo);
                    break;
                case ShotOutcome.Saved:
                {
                    var gk = def.Gk; if (gk != null) _intercept = gk.P.Id;   // kurtarış anı: kalecinin dairesi sarı halka, adı kırmızı
                    if (gk != null && _saveKind == 0) Gain(gk, true);   // tutar: topu 3–4,5 sn elinde tutar (Gain)
                    else if (_saveKind == 1) DeflectBehind(team, 6 + 3 * Rnd(), 1.6, 3.0 + 2.0 * Rnd(), 0.65, 11);   // kornere çeler: top kalecinin elinden YANA, kale ağzının önünden geçip çizili direğin dışından çizgiyi aşar (en geç 0,65 sn'de: havada, alınamaz) — korner
                    else
                    {   // YUMRUKLAR / ÇELER (karar): top AÇILI seker — sahaya doğru eksenden MatchParryAngle derece (kale ortasının o yanına doğru; ortadaysa kurayla), MatchParrySpeed m/s, havadan (ikinci top).
                        // Kaleci MatchParryDown sn yerdedir: sektirdiği topu alamaz (TryLoosePickup), bu sürede vurulan şutta gol olasılığının tabanı vardır (Shoot — MatchParryDownFinish).
                        double ang = Range(_c.MatchParryAngle, 45) * Math.PI / 180.0, spd = Range(_c.MatchParrySpeed, 8);
                        double side = Math.Abs(_b.Y - 34) < 0.5 ? (Rnd() < 0.5 ? -1 : 1) : (_b.Y < 34 ? -1 : 1);
                        if (gk != null) gk.DownUntil = _tm + Range(_c.MatchParryDown, 0);
                        Loose(_b.X, _b.Y, (team == 0 ? -1 : 1) * spd * DMath.Cos(ang), side * spd * DMath.Sin(ang), team, 1.0, 2.5, 9);
                    }
                    break;
                }
                case ShotOutcome.Blocked:
                    if (Rnd() < 0.40) DeflectBehind(team, 12 + 4 * Rnd(), 1.4, 4.0 + 2.0 * Rnd());   // bloktan sapan top direğin dışından çizginin arkasına (havada): yetişirse korner, yolda düşerse ikinci top (%40: korner sayısı gerçeğe yaklaşsın — eskiden maçta 3, gerçek ~10)
                    else Loose(_b.X, _b.Y, (team == 0 ? -1 : 1) * 3, Gauss() * 3, 1 - team, 0, 0, 10);
                    break;
                default:
                    SetRestart(Restart.GoalKick, 1 - team, Gx(1 - team, 5.5), 34, 4.0);
                    break;
            }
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

        private void InjuryCheck()
        {
            if (_tm < _injuryFrom) return;   // ilk dakikalarda (maçın sakatlık eşiğinden önce) sakatlık kontrolü yok
            // TOP ÖLÜYKEN SAKATLIK OLMAZ (karar): gol sevinci, santraya dönüş, duran top bekleyişi ve penaltı kurulumunda ne yeni sakatlık ne ağırlaşma kurası çekilir — gol atan takımın forveti santra yapılmadan sakatlanıyordu.
            // Atlanan sürenin payı oyundaki adımlara dağıtılır (× geçen süre / topun oyunda olduğu süre ≈ 1,15): maç başına sakatlık sayısı değişmez.
            if (_b.State == BallState.Dead) return;
            double playK = _tm / Math.Max(1.0, InPlaySeconds);
            // takım başına 45 sn'de bir ‰MatchInjuryPerMille (3,0 → ~0,39 sakatlık / takım / maç; gerçek ~0,4); adıma ölçekli — eşikten sonra × MatchEarlyBoost
            double per = _c.MatchInjuryPerMille / 1000.0 * Dt / 45.0 * _injuryBoost * playK;
            foreach (var t in _t)
            {
                // yaş yükü ve dönüş maçı: takımın olasılığı sahadakilerin risk çarpanlarının (yaş × dönüş) ortalamasıyla (veteransız, dönüşsüz takımda ×1 — değişmez), kimin sakatlanacağı da aynı çarpanla ağırlıklı
                // (sahadaki tek dönen oyuncunun riski ≈ × BackRisk, öbürlerininki değişmez)
                double ageSum = 0; int ageN = 0; foreach (var q in t.Pitch) { ageSum += q.AgeRisk * q.BackRisk; ageN++; }
                if (Rnd() >= per * (ageN > 0 ? ageSum / ageN : 1.0)) continue;
                var pitch = t.Pitch.ToList(); if (pitch.Count == 0) continue;
                var w = pitch.Select(p => (0.5 + p.P.Hidden.Fm(HiddenAttr.InjuryProneness) / 20.0) * (1.0 + (100 - p.Energy) / 100.0) * p.AgeRisk * p.BackRisk).ToList();
                double r = Rnd() * w.Sum(); PS hit = pitch[pitch.Count - 1];
                for (int i = 0; i < pitch.Count; i++) { r -= w[i]; if (r <= 0) { hit = pitch[i]; break; } }
                double s = Rnd() * 100; var sev = s < _c.MatchInjuryMinorPct ? InjurySeverity.Minor : s < _c.MatchInjuryMinorPct + _c.MatchInjuryLightPct ? InjurySeverity.Light : s < _c.MatchInjuryMinorPct + _c.MatchInjuryLightPct + _c.MatchInjuryMediumPct ? InjurySeverity.Medium : InjurySeverity.Serious;   // %55 çok hafif · %25 hafif · %15 orta · %5 ağır (GameConfig)
                if (hit.Back) sev = (InjurySeverity)Math.Max(0, Math.Min(3, _c.InjuryReturnSeverity));   // dönüş maçında sakatlanan: derece sabit (çok hafif; kura yine çekilir — zar sırası kaymaz)
                if (hit.Rec.Injury == null || sev > hit.Rec.Injury.Value) hit.Rec.Injury = sev;   // sakatlığı taşıyan oyuncu yeniden darbe alırsa kayıttaki derece düşmez (eskiden hafif → çok hafife inebiliyordu)
                Emit(MatchEventType.Injury, t.Index, player: hit.P.Id, text: $"{Surname(hit.P.Name)} is injured ({Injuries.SeverityLabel(sev).ToLowerInvariant()})" + (t.In.Human && sev > InjurySeverity.Light ? " — cannot continue" : ""));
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
            return t.Bench.Where(b => !b.OnPitch && b.Rec.OnSecond < 0 && b.P.IsGoalkeeper == outP.Gk).OrderByDescending(b => slot == null ? b.P.Ovr : PositionFit.BestAtSlot(b.P, slot.Code).ovr).FirstOrDefault();
        }

        private void Substitute(TS t, PS outP, PS inP, string slotCode)
        {
            if (outP.OnPitch) { outP.OnPitch = false; outP.Rec.OffSecond = (int)_tm; }   // boş yere giriş: sakatın çıkış dakikası korunur
            var slot = Lineup.Slot(slotCode);
            inP.OnPitch = true; inP.Rec.OnSecond = (int)_tm; inP.Slot = slotCode; inP.Row = slot?.Row ?? 5; inP.Col = slot?.Col ?? 2; inP.Gk = slot != null && slot.IsGk;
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

        /// <summary>Yapay zekâ kulübünün yorgunluk değişiklikleri (58. dakikadan sonra, top ölüyken, 5 dakikada bir). İnsan takımına dokunulmaz: değişiklik yalnız menajerin komutuyla (sakatlık hariç, InjuryCheck).</summary>
        private void AutoSubs()
        {
            if (_tm < 58 * 60 || _b.State != BallState.Dead) return;
            foreach (var t in _t)
            {
                if (t.In.Human) continue;
                if (!CanSub(t) || _tm - t.LastSubCheck < 300) continue;
                if (!InWindow(t) && t.WindowAt > -1e8 && _tm - t.WindowAt < _c.MatchSubAiGap) continue;   // yeni duraklama son duraklamadan en az MatchSubAiGap (10 dk) sonra: 3 duraklama 58'–85' arasına yayılır
                t.LastSubCheck = _tm;
                if (_tm > _r.TotalSeconds - 6 * 60) continue;
                double thr = 62 - 0.1 * (_tm / 60 - 60);
                var tired = t.Pitch.Where(p => !p.Gk && p.Energy < thr).OrderBy(p => p.Energy).FirstOrDefault();
                if (tired == null) continue;
                var sub = BestSub(t, tired); if (sub == null) continue;
                double outV = Eff(tired, tired.Comp[(int)Comp.BuildUp] + tired.Comp[(int)Comp.Defend]), inV = Eff(sub, sub.Comp[(int)Comp.BuildUp] + sub.Comp[(int)Comp.Defend]);
                if (inV < outV * 0.85) continue;
                bool lastWindow = !InWindow(t) && t.WindowsLeft <= 1;   // son duraklama açılıyor: yorulmaya yakın olanlar da (eşik + 10) aynı duraklamada çıkar — kalan değişiklik hakkı boşa gitmesin
                TacLog(t.Index, "SUB", $"fatigue — {Surname(sub.P.Name)} for {Surname(tired.P.Name)} ({tired.Slot}; energy {tired.Energy:0} → {sub.Energy:0}, threshold {62 - 0.1 * (_tm / 60 - 60):0}; quality {inV / Math.Max(1e-9, outV) * 100:0}% of the player leaving)");
                Substitute(t, tired, sub, tired.Slot);
                // aynı duraklamada ikinci / üçüncü değişiklik: eşiğin altındaki öbür yorgunlar (son duraklamada eşik + 10) — 5 değişiklik 3 duraklamaya sığar
                foreach (var more in t.Pitch.Where(p => !p.Gk && p.Energy < thr + (lastWindow ? 10 : 0)).OrderBy(p => p.Energy).ToList())
                {
                    int usedW = _c.MatchSubWindows - t.WindowsLeft, usedS = _c.MatchSubs - t.SubsLeft;
                    if (t.SubsLeft <= 0 || (!lastWindow && (t.SubsLeft <= t.WindowsLeft || usedS >= 2 * usedW - 1))) break;   // son duraklama değilse: sonraki duraklamalar için birer hak bırakılır; birinci duraklamada 1, ikincide toplam 3 değişikliğe kadar (gerçek dağılım: ilk değişiklik ~60', yoğunluk 65–80')
                    var s2 = BestSub(t, more); if (s2 == null) break;
                    double ov = Eff(more, more.Comp[(int)Comp.BuildUp] + more.Comp[(int)Comp.Defend]), iv = Eff(s2, s2.Comp[(int)Comp.BuildUp] + s2.Comp[(int)Comp.Defend]);
                    if (iv < ov * 0.85) continue;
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
            var prof = t.In.AiProfile; double min = _tm / 60.0, prog = _tm / Math.Max(1.0, _r.TotalSeconds);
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

        /// <summary>Yapay zekâ menajerin maç içi yönetimi (tasarım §9.3; yalnız insan olmayan takımlar — otomatik oynatmada insan kulübü de): top ölüyken, 45 saniyede bir. Eşikler karaktere göre
        /// (cesur 5 dk erken, temkinli 5 dk geç) ve maçtan maça ± AiJitterMinutes oynar (maçın yapay zekâ zarından; her maçta aynı dakikada aynı hamle olmaz).
        /// EKSİK KALINCA (kırmızı kart, değişiksiz sakatlık): ilk ölü topta karar — değişiklik / kaydırma / dokunmama (AiCoverHole). RAKİP EKSİK KALINCA: %AiManUpPushPct (cesur +20, temkinli −20) ile
        /// berabere ya da gerideyken mentalite +1 (maç boyu geçerli tek kura).
        /// Mentalite: geride 60'tan sonra +1, 78'den sonra +2, 85'ten sonra (ya da 2+ geride 80'den sonra) Very Attacking + "her şey ileri" paketi (pres +1, hat +1, sabır −1, tempo +1, zaman geçirme kapalı);
        /// önde 75'ten sonra −1 ve zaman geçirme paketi (zaman geçirme +1, hat −1, tempo −1), 85'ten sonra (ya da 2+ önde 70'ten sonra) −1 / temkinli −2; berabere cesur 80'den sonra +1;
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
                if (_tm < t.AiNext) continue;
                t.AiNext = _tm + 45;
                if (t.AiHoles.Count > 0) { var holes = t.AiHoles.ToList(); t.AiHoles.Clear(); foreach (var holeCode in holes) AiCoverHole(ti, holeCode); }   // eksik kalındı: ilk ölü topta karar
                var tac = t.In.Tactic; if (tac == null) continue;
                int diff = (ti == 0 ? _r.HomeGoals - _r.AwayGoals : _r.AwayGoals - _r.HomeGoals); double min = _tm / 60.0; var prof = t.In.AiProfile;
                int early = prof == AiProfile.Bold ? -5 : prof == AiProfile.Cautious ? 5 : 0; double jit = t.AiJit;
                int baseM = (int)t.AiBaseMent, want = baseM; bool timeWaste = false, allOut = false;
                if (diff < 0)
                {
                    if (min >= 60 + early + jit) want = baseM + 1;
                    if (min >= 78 + early + jit) want = baseM + 2;
                    if (min >= 85 + early + jit || diff <= -2 && min >= 80 + early + jit) { want = (int)Mentality.VeryAttacking; allOut = true; }
                }
                else if (diff > 0)
                {
                    if (min >= 75 - early + jit) { want = baseM - 1; timeWaste = true; }
                    if (min >= 85 - early + jit || diff >= 2 && min >= 70 - early + jit) { want = baseM - (prof == AiProfile.Cautious ? 2 : 1); timeWaste = true; }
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
                    if (restyled) { var all = t.In.StyleInstr; int si = (int)wantStyle; t.AiBaseInstr = all != null && si < all.Length && all[si] != null ? (int[])all[si].Clone() : AiTactics.SeasonInstructions(null, null, wantStyle); t.AiAllOut = t.AiTimeWaste = t.AiMenDown = false; }
                }
                // talimat paketleri (stilin talimatlarının üstüne)
                int[] Pack() => (int[])t.AiBaseInstr.Clone();
                void Set(int[] a, Instruction i, int d) { int r = Tactic.Range(i); a[(int)i] = Math.Max(-r, Math.Min(r, a[(int)i] + d)); }
                long Packed(int[] a) { long v = 0; for (int i = Tactic.InstructionCount - 1; i >= 0; i--) v = v * 5 + (a[i] + 2); return v; }
                // eksik adam paketi: hat, pres ve genişlik EN ÇOK −1 (kısık değilse bir kademe kısılır; stilin paketi zaten kısıksa — Counter Attack, Park the Bus — üstüne binmez: aşırı edilgen blok daha çok gol yer)
                void Down(int[] a) { foreach (var ins in new[] { Instruction.DefensiveLine, Instruction.Pressing, Instruction.Width }) a[(int)ins] = Math.Min(a[(int)ins], -1); }
                if (allOut && !t.AiAllOut)
                {
                    t.AiAllOut = true; t.AiTimeWaste = false; var a = Pack(); Set(a, Instruction.Pressing, 1); Set(a, Instruction.DefensiveLine, 1); Set(a, Instruction.Patience, -1); Set(a, Instruction.Tempo, 1); a[(int)Instruction.TimeWasting] = -1; if (menDown) { Set(a, Instruction.DefensiveLine, -1); }
                    ApplyInstructions(ti, Packed(a));
                }
                else if (timeWaste && !t.AiTimeWaste && !t.AiAllOut)
                {
                    t.AiTimeWaste = true; var a = Pack(); Set(a, Instruction.TimeWasting, 1); Set(a, Instruction.DefensiveLine, -1); Set(a, Instruction.Tempo, -1); if (menDown) Down(a);
                    ApplyInstructions(ti, Packed(a));
                }
                else if (!timeWaste && t.AiTimeWaste) { t.AiTimeWaste = false; var a = Pack(); if (menDown) Down(a); ApplyInstructions(ti, Packed(a)); }   // skor döndü: zaman geçirme biter
                else if (menDown && !t.AiMenDown && !t.AiAllOut && !t.AiTimeWaste) { t.AiMenDown = true; var a = Pack(); Down(a); ApplyInstructions(ti, Packed(a)); }
                else if (restyled) ApplyInstructions(ti, Packed(Pack()));   // paket yok: yeni stilin talimatları
                // diziliş hamlesi (maçta birer kura; son 5 dakikada yok): geride forvet / öne çıkarma / üçlü savunma, önde stoper / ön libero / geri çekme — ya da dokunmama
                if (_tm < _r.TotalSeconds - 5 * 60)
                {
                    if (diff < 0 && (t.AiShape & 1) == 0 && min >= _c.AiChaseShapeMinute + early + jit) { t.AiShape |= 1; AiChaseShape(ti, diff, min); }
                    else if (diff > 0 && (t.AiShape & 2) == 0 && min >= _c.AiProtectShapeMinute - early + jit) { t.AiShape |= 2; AiProtectShape(ti, diff, min); }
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

        /// <summary>Sonuç payı (her adımda, o anki skora göre; maç bitince Points'e katılır): galibiyet +0,15 (fark başına +0,03, en çok +0,24), beraberlik 0, mağlubiyet −0,15 (fark başına −0,05, en çok −0,30);
        /// gol yememiş kaleci ve defans +0,20; olay dengesi −0,12 (oyun içi olaylar — kesme, müdahale, kurtarış, isabet — ortalamada +0,12 getiriyordu, beraberlikte takım ortalaması 6,85 olsun diye).
        /// Bütünü oyuncunun sahada geçirdiği sürenin maça oranıyla çarpılır: ilk 11'de maç ilerledikçe açılır (canlı puan), sonradan girende yalnız kendi dakikalarının payı (§17.4).</summary>
        private void RefreshResultPts()
        {
            for (int ti = 0; ti < 2; ti++)
            {
                var t = _t[ti]; int conceded = ti == 0 ? _r.AwayGoals : _r.HomeGoals; int scored = ti == 0 ? _r.HomeGoals : _r.AwayGoals;
                int margin = Math.Abs(scored - conceded);
                double result = scored > conceded ? 0.15 + 0.03 * Math.Min(3, margin - 1) : scored < conceded ? -(0.15 + 0.05 * Math.Min(3, margin - 1)) : 0.0;
                // sahada geçirilen süreyle ölçekli: 85'te giren yedek mağlubiyetin −0,27'sini yemez (6,4'e düşüp kırmızı görünüyordu), ilk 11 maç ilerledikçe tam payı alır (canlı puan bunu ayrıca açmaz)
                double total = Math.Max(1.0, _r.TotalSeconds);
                foreach (var p in t.All) if (p.Rec.OnSecond >= 0) { double share = Clamp((_tm - p.Rec.OnSecond) / total, 0, 1); p.Rec.ResultPts = (result - 0.12 + (conceded == 0 && (p.Gk || p.Row >= 3) ? 0.20 : 0)) * share; }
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
            _restart = Restart.None; _taker = null; _wasteFrom = _wasteUntil = -1; _offP = null; _lateP = null; _offGoal = false;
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
            var att = _t[ti]; double fin = Eff(taker, taker.Comp[(int)Comp.Penalty]); double finC = fin > 15 ? 15 + (fin - 15) * 0.5 : fin;
            double gkv = keeper == null ? 3 : Eff(keeper, keeper.Comp[(int)Comp.GkStop]);
            // kaçırırsa takım elenir mi (bu atış "atmak zorunda"): kaçmış sayıp bakılır — kaçan atış ancak atanın aleyhine bitirebilir
            var tk = (int[])_soTaken.Clone(); tk[ti]++;
            _soMust = SoDecided(tk, _soGoals);
            double compo = taker.A.Fm(Attr.Composure);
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
                    int mins = r.MinutesPlayed(_r.TotalSeconds);
                    r.Points += r.ResultPts; r.ResultPts = 0;   // sonuç payı puana katılır (canlı puan bitişte zaten tam gösteriyordu: son düdükte sıçrama yok)
                    if (mins < 30) r.Points *= 0.6;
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
            int sec = _period == 4 ? (int)_tm : Math.Min((int)_tm, _r.TotalSeconds);   // atışlar oyunun bitişinden sonradır (saat sınırı yok)
            // Gösterim dakikası (MatchReport.MinuteOf): süren dakika; bölümün başlangıcından geçen süre bölümün taban dakikasına eklenir (ilk yarının ek süresi atılır), tavanı aşan kısım ek süre.
            // Devre / ara düdüğü bittiği bölüme yazılır (bölüm düdükten sonra değişir); atışların olayları oyunun son bölümünün dakikasıyla.
            var (minute, added) = _r.MinuteOf(sec, _period == 4 ? _lastPlay : _period);
            var e = new MatchEvent { Second = sec, At = _period == 4 ? _tm : Math.Min(_tm, _r.TotalSeconds), Minute = minute, Added = added, Type = type, Team = team, Lane = lane, Phase = phase, PlayerId = player, OtherId = other, Success = success, Chance = chance, Xg = xg, Outcome = outcome, Chain = _chain?.Index ?? 0, Text = text, HomeGoals = _r.HomeGoals, AwayGoals = _r.AwayGoals , Secret = secret };
            _r.Events.Add(e);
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
