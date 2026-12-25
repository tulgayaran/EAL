using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
namespace SuperLig.Core.Sim.Matches
{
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
            public PlayerPreference Preferences;
            public Player P; public int Team; public string Slot; public int Row, Col; public byte DbgRole;
            public bool LineHeld;   // bu adımda öne çıkması durduruldu (MatchLineHold); kararlılık süzgeci bu hedefi bekletmez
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
            public GameConfig Cfg;   // maçın ayar kopyası (MatchSim._c): sürat katsayıları buradan okunur
            public void RefreshSpeed()
            {
                var c = Cfg ?? GameConfig.Current;
                double pace = P.Attributes.Fm(Attr.Pace);
                // Açık alandaki azami sürat. Kısa koşuda bu sınıra ulaşıp ulaşmamak ilk ivmeye bağlı.
                MaxSpeed = Gk ? c.MatchKeeperSpeedBase + c.MatchKeeperSpeedPace * pace : c.MatchSpeedBase + c.MatchSpeedPace * pace / 20.0;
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
            public double InjuredAt = -1e9;
            public double FeintBeatenAt = -1e9;
            public double FeintCd = -1e9;   // çalım (yön kırma) bekleme süresi
            public double DecideAt = -1e9;   // son karar anı (yaklaşan rakipte erken yeniden karar — MatchApproach)
            public double GkReadFT0 = -1e9, GkReadUntil = -1e9, GkHoldY; public bool GkSweep, GkRush, GkClaim, GkHands; public double GkSweepEv = double.NaN, GkClaimEv = double.NaN, FlapUntil = -1e9, DownUntil = -1e9;   /* DownUntil: kaleci yumrukladığı / çeldiği şutun ardından yerde (ShotLanded): topu alamaz, ikinci şuta kalan süreye göre toparlanır */   // GkClaim: bu ortaya çıkıyor (karar orta başına bir kez — GkClaimEv); FlapUntil: havadan topu ıskaladı, bu ana kadar kale boş   // kaleci: son değerlendirdiği pasın çıkış anı, o pası okuyana kadarki an ve o sırada koruduğu yanal yer (kendi bakışı)
            public PS SpMark; public double SpX, SpY; public bool SpFixed, SpUp, SpPost, SpBack; public int SpZone = -1;   // duran top savunması (korner / yakın serbest vuruş — SetPieceMarks): tuttuğu rakip, rakibin yeri (genel koordinat; SpFixed: duran top yeri, değilse rakibin o anki yeri izlenir), ileride kalan, artan savunmacının bölge sırası
            public double RunOnUntil = -1e9, RoundCd = -1e9, RoundedUntil = -1e9;   // RunOnUntil: kale önünde topu alan karar gelene kadar hızını korur (yürümeye düşmez); RoundCd: kaleciyi çalımlama denemesi bekleme süresi; RoundedUntil: kaleciyi geçti — bu ana kadar atacağı şut boş kaleye
            public double ReqX, ReqY, ReqUntil = -1e9, ReqCd = -1e9;   // istek koşusu (pas almak için boşluğa koşu): hedef (genel koordinat), bitiş anı, oyuncunun bekleme süresi
            public double BlockedRunAt = -1e9;
            public double TouchX, TouchY, ControlUntil = -1e9;
            public double TapAt = -1e9, RollX, RollY, TapStride;
            public int TapSide;
            public PS PendingThird; // Kontrol tamamlanınca bir defa yeniden değerlendirilecek kısa pas.
            public double PrevTX, PrevTY, JumpT = -1e9, JumpDX, JumpDY, PendT = -1e9, PendDX, PendDY;   // kararlılık: adım başındaki hedef · kabul edilen son büyük değişiklik (an, yön) · bekletilen değişiklik (CommitTargets)
            public double BoxOwnX, BoxOwnY, BoxOwnT = -1e9, BoxGiveX, BoxGiveY, BoxGiveT = -1e9; public PS BoxTake;   // ceza sahası yerleri: mevkinin yeri (son hesaplandığı an) · bu adımda verilen yer · elindeki yerin sahibi (AssignBoxSpots)
            public double ShakeX, ShakeY, ShakeUntil = -1e9, ShakeCd = -1e9;   // markajdan sıyrılma: kısa süreli hedef (boşa açılma)   // Moved: bu adımda hareketi yapıldı (gövde engeli için yeri güncel mi)   // Burst: kısa süreli sprint deposu (0–1; sürekli sprintte boşalır, yavaşlar); PaceNoise: koşu temposu dalgalanması (0,80–1,15; 3 sn'de bir)
            public double NextDecision, TackleCd, BeatenUntil, FollowUntil = -1e9; public PS FollowOf; public bool Sprint; public bool Arrive; public int Idx; public int BeatN;   // Sadece gözlem ve maç analizi.
            public double React, NoiseX, NoiseY, Slack, DuelUntil; public bool Carrying, Chase, Committed, Idle, MustPass, Throwing; public double OutsideUntil = -1e9;   // Throwing: taç atışını yapacak (çizginin dışında durur, top elinde); OutsideUntil: bu ana kadar çizginin dışında kalabilir (atıştan sonra 1 sn'de içeri girer)   // MustPass: duran top vurucusu (taç, serbest vuruş, kale vuruşu) topu sürerek başlayamaz, pas vermek zorunda   // DuelUntil: ikili mücadele anı, ikisi de yerinde   // Idle: hedefine yakın, yerinde duruyor (1 m'de durur, 2,5 m'ye açılınca yürür)   // Committed: açık alana kararlı sürüş (rakip 1,5 m'ye gelmeden karar yenilenmez)   // Chase: bu adımda topa/rakibe koşuyor (varışta frenlemez)   // Carrying: son kararı taşıma/sürükleme (hedefe varınca yeni karar)   // şekil hedefine tepki süresi (sn), yavaş değişen kişisel sapma (m), savunma hattı payı (m)
            public double LinkChangedAt = -1e9;
            public int SupportHolder = -1, SupportRole; public double SupportX, SupportY, SupportUntil, SupportHX, SupportHY;
            public int FbRule, FbRulePrev; public double RawTX2, RawTY2, FbCommit;   // hücumda bekin hedefini son belirleyen kural (1 itiş · 2 bindirme · 3 içeriden koşu · 4 kanat gerisi · 5 kanat dışı), önceki adımdaki; bağlanılan ham hedef ve bağlanma süresi
            public bool RestFree;   // uzak bek emniyet yerinden serbest (MatchFarBackFree; fazlalık [0]'da girer, [1]'de çıkar)
            public bool FbNear = true, WgOut, HolderOut;   // bek kararlarında histerezis: topun yakın / uzak kanadı (orta ±5 m'de değişmez), kanat oyuncusu çizgide mi (20 m'de girer, 15 m'de çıkar), topu tutan çizgide mi
            public MatchPreparation Prep;
            public double RunDelay;   // Koşuya geç çıkış (s), topa sahiplik boyunca aynı kalır.
            public double PhaseDX, PhaseDY, RunErr;   // sahiplik boyunca sabit koşu zamanlaması hatası (m)
            public int ReceivedFrom = -1; public double ReceivedAt = -1e9; public double CarryM;   // bu sahiplikte topla koşulan metre
            public double HeavyTouch; // Başarılı ama zor kontrol. Yalnızca ilk saniyede okunur.
            public double RunnerUntil = -1e9, BoxUntil = -1e9; public bool BoxOn;   /* hat koşusu taahhüdü: bu ana kadar koşucu kalır (GameConfig.MatchRunCommit) */ public double RunUntil = -1e9, RunX, RunY;   // ver-kaç: pastan sonra ileri koşu (hedef, genel koordinat) ve bitiş anı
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
            public PS CommitHolder; public int CommitBall = -1;   // kararlılık: geçen adımda topu tutan ve topun durumu (CommitTargets)
            public bool BoxWideH;   // ceza sahası yerleri: top kanatta mı (histerezisli — AssignBoxSpots)
            public MatchTeamInput In; public int Index; public List<PS> All = new List<PS>(); public List<PS> Bench = new List<PS>();
            public bool CoastPick, CoastDrawn, CoastOn;   /* farkta vites düşürme: bu maçta kurayla seçildi mi (yalnız yapay zekâ takımı) */ public MatchRatings.Dials D, BaseD; public int Missing;   /* BaseD: seçilen taktik. D: geçici kenar talimatı dahil. Missing: 11'den eksik oyuncu */ public double DayForm, Boost, Coord = 1.0; public int SubsLeft = 5, WindowsLeft = 3; public int LastStop = -1; public string StandSlot; public bool ManagerReplaced; public double WindowAt = -1e9;   /* değişiklik hakkı ve oyun içi duraklama hakkı (IFAB Kural 3: 5 değişiklik, 3 duraklama — devre arası sayılmaz); WindowAt: açık duraklamanın anı */ public TeamStats Stats; public double LastSubCheck = -1e9, LostAt = -1e9, LastSwitchAt = -1e9;   // Son uzun yanal hava topu. Baskı yokken hemen geri döndürmenin yararı daha düşük.
            public readonly Dictionary<int, int> PenRank = new Dictionary<int, int>();   // menajerin penaltı atışı sırası (oyuncu → sıra; MatchCmdShootoutOrder)
            public int Preset = -1;   // oynanan hazır taktik (kulübün yuvası; −1: yok / stil elle değiştirildi) — ApplyPreset, PresetOf
            public int FormMask = -1, FormIdx = -1;   // sahadaki yerlerin bit maskesi ve hazır dizilişin sırası (Lineup.Formations; −1: hazır dizilişlerin dışında bir şekil) — TrackTactics
            public double InstrSentAt = -1, InstrActiveAt = -1, InstrReplaces = -1, InstrCancelledAt = -1;
            public long PendingInstr = -1; public double PendingInstrAt;   // maç içi talimat değişikliği: yerleşeceği an (3–5 dk sonra)   // LostAt: topun bu takımdan çıktığı an (geçiş gecikmesi)
            public LeadPlan AiLead;
            // OYUNUN GİDİŞİ (karar; MatchAiFlow): takımın şutları (an, xG) — yapay zekâ menajer son dakikaların şut dengesini buradan okur (Shooting'de yazılır); hamle kilitleri (aynı skorda verilen karar geri alınmaz).
            public readonly List<(double at, double xg)> FlowShots = new List<(double at, double xg)>(32);
            public int AiChaseKey, AiChaseStep, AiLeadKey; public bool AiLeadHeld;
            public readonly List<SeenPass> Seen = new List<SeenPass>(24);
            public SeenPass Concern;
            public double ReviewAfter;
            public int AiLastMargin;
            public int LastReviewStop = -1, ReviewMargin, ReviewMen = 11;
            public bool ReviewDanger, ReviewUrgent, LoggedCoast;
            public double NextPlanReview;
            public int PlanStop = -1;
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
            public int Passes, PassesOk, Crosses, GkPasses, GkLong; public double ReqCd = -1e9;   // ReqCd: takımın bir sonraki istek koşusu en erken bu anda başlar (aynı anda tek koşu)
            public PS ThirdRunner, ThirdLink; // kısa pası karşılayan oyuncu ve üçüncü oyuncunun bağlantısı
            public double ShapeShift, ShapeSide;   // topla beraber bütün takımın aniden sıçramasını önleyen blok merkezi
            public double BlockVar;   // savunma evresi blok yüksekliği sapması (±7 m, top kaybında çekilir): rakip kurulumuna karşı blok kimi evrede birkaç metre yukarıda basar, kiminde oturur — hat sabit bir çizgide (ısı haritasında duvar) dikilmez
            public double BallXS = L / 2;   // yumuşatılmış top x'i (takım bakışı; adımda en çok 3,5 m = 7 m/sn): topa göre kurulan şekil hedefleri (bek itişi, en çok geride kalma) uçan topla birlikte sıçramaz, koşuyla izlenebilir hızda kayar
            public int SupportFor = -1; public double SupportRefresh; public int SupportSide = 1;
            public PS MidLead; public double MidLeadT = -1e9;   // rolü seçilmemiş takımda hücum görevli sayılan merkez orta saha (MatchMidAttack[7]) ve hesaplandığı adım
            public PS SafePrev, CoverPrev; public double SafeAt = -1e9, CoverAt = -1e9;   // görev sahibini koru (MatchJobKeep): emniyet desteğinin ve topun gerisindeki kademenin son sahibi ve o işte görüldüğü son an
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

        private readonly World _world; private readonly GameConfig _c;

        private Random _rng; private MatchReport _r; private TS[] _t; private readonly Ball _b = new Ball();
        private double _tm; private int _half1, _half2; private bool _halfTime;
        /// <summary>İlk dakikalar kuralı: bu maçta sakatlığın / kartın çıkabileceği ilk saniye (Begin'de çekilir) ve eşikten sonraki olasılık çarpanı (GameConfig.MatchEarlyBoost).</summary>
        private double _injuryFrom, _cardFrom, _injuryBoost = 1, _cardBoost = 1;
        public double InjuryFromSecond => _injuryFrom;
        public double CardFromSecond => _cardFrom;
        public int ContactCount { get; private set; }
        public double ActivePlayerSeconds { get; private set; }
        /// <summary>Devre arası: ikinci yarının başlama vuruşu bekleniyor. Devre arası bir SAHİPLİK SINIRIDIR (boş numara — kaydı yok): ilk yarı bitince sahiplik numarası bir artar; devre arasında verilen
        /// komutlar bu numarayla damgalanır ve ikinci yarı başlamadan uygulanır (canlı ekran motoru bu adımda bekletir, izleyenler menajerin bildirimini bekler, gün sonu tekrarı aynı adımda uygular).
        /// Bu aralıkta değişiklik / mevki komutu gelince başlama vuruşu dizilişi yeni kadroyla yeniden kurulur (HalfKickReshape): ikinci yarıya değişiklik yapılmış kadro çıkar.</summary>
        private bool _halfKick; private int _halfChain;
        /// <summary>UZATMA VE PENALTI ATIŞLARI: eleme kuralı (MatchTeamInput.Knockout — ev sahibinin girdisi; null = berabere biten maç berabere kalır), oynanan bölüm (0 ilk yarı · 1 ikinci yarı ·
        /// 2 uzatmanın ilk yarısı · 3 ikinci yarısı · 4 penaltı atışları), oyunun bittiği bölüm (_lastPlay), uzatma yarılarının süresi (sn, ek süreyle), uzatmanın ilk yarısının bitişi, uzatma arasının ve atışların sahiplik numarası (boş numara: o aranın komutları bununla damgalanır).</summary>
        private KnockoutRule _ko; private int _period, _lastPlay, _etLen1, _etLen2, _etChain, _penChain; private double _etEnd1;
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

        private readonly List<PS> _throwMates = new List<PS>();   // taç atışında topa gelen iki arkadaş (biri çizgi boyunca ileride içeride, biri geride içeride); rakipleri onların kale tarafında 1,5 m'de durur
        private int _spHoldTeam = -1; private double _spHoldUntil = -1e9;   // duran topun ikinci dalgası (SetPieceHold): savunan takım ve yer tutmanın bittiği an
        private PS _scorer; private int _lastShotTeam = -1, _celebKind; private bool _pendingKickOff, _kick, _kickOffWalk; private double _turnoverAt = -1e9, _walkUntil; private bool _brkOn, _brkLive; private double _brkAt = -1e9, _brkX0;   /* KONTRA: _brkOn kontra sürüyor (BreakOn), _brkLive henüz sayılmadı (BreakWatch); kazanıldığı an ve yer */ private double _pressBrokenAt = -1e9, _pressBrokenFor; private int _pressBrokenTeam = -1;
        private readonly List<PS> _all = new List<PS>();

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
            _stop = 0; _waiting.Clear(); _requests.Clear(); _placing = false;
            _tm = 0;   // Build ve ilk TrackTactics yeni maçın saatini görmeli.
            // Gün sonu aynı motoru birçok maçta kullanır: hiçbir hareket/top durumu önceki maçtan taşınmasın.
            Array.Clear(_onTarget, 0, _onTarget.Length);
            PassLog.Clear(); Decisions.Clear();
            _shot = null; _shotId = 0; _frameImpact = null; _keeperAtKick = -1; _keeperStartY = _keeperStartVY = 0;
            _lastTouch = _directTaker = _shotBlocker = null; _lastTouchAt = -1e9;
            _indirect = _noDirectGoal = _sentRunner = _reportedLoose = false;
            LooseRecoveries = UnreachableBalls = 0; LastUnreachableAt = -1;
            Frames.Clear(); _deadPath.Clear(); Breaks.Clear(); _brkOn = _brkLive = false; _brkAt = -1e9; _turnoverAt = _looseSince = -1e9; _pressBrokenAt = -1e9; _pressBrokenTeam = -1; PressBreaks[0] = PressBreaks[1] = 0; _lastShotTm = _lastCrossTm = -1e9; _lastGoalTm = -1e9;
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
                bool youth = club != null && club.YouthPlayerIds.Contains(p.P.Id);
                double attended = TeamTraining.SquadAttendance(p.P, _world.Calendar.DayIndex, youth);
                // Dinlenme ve takıma yeni katılma aynı günü tekrar eksiltmesin.
                double available = Math.Min(readiness, attended * TeamTraining.ReturnReadiness(p.ReturnLoad));
                p.Prep = new MatchPreparation(p.Own.In.Training, available, p.Gk || p.P.IsGoalkeeper, p.P, readiness, youth);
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
            _chainNo = 0; Done = false; _halfTime = false; _halfKick = false; _halfChain = 0; _chain = null; ResetStoppages();
            _cmds = commands?.OrderBy(c => c.Chain).ToList() ?? new List<MatchCommandRecord>();
            _half1 = _half2 = 45 * 60;
            // Eski iki ek süre çekilişinin yerine aynı başlangıç dizisini koru.
            _rng.NextDouble(); _rng.NextDouble();
            ClearOffside(); _lateP = null; _offGoal = false; _offGoalAt = -1; _gkKick = null; OffsideFlagged[0] = OffsideFlagged[1] = 0;
            ContactCount = _lastContactChecked = 0; ActivePlayerSeconds = 0;
            // İlk dakikalar: sakatlık ve kart bu maçın eşiğinden önce çıkmaz (eşik maç başına rastgele — GameConfig.MatchInjuryFrom* / MatchCardFrom* dakika; canlı ekran ve gün sonu tekrarı aynı kurayı çeker).
            // Eşikten sonraki sakatlık ve kart olasılığı GameConfig.MatchEarlyBoost ile çarpılır (ilk dakikalarda çıkmayanların bir kısmı geri konur; eşik yoksa çarpan da yok).
            _injuryFrom = 60 * (_c.MatchInjuryFromMin + _rng.NextDouble() * Math.Max(0, _c.MatchInjuryFromMax - _c.MatchInjuryFromMin));
            _cardFrom = 60 * (_c.MatchCardFromMin + _rng.NextDouble() * Math.Max(0, _c.MatchCardFromMax - _c.MatchCardFromMin));
            _injuryBoost = _injuryFrom > 0 ? _c.MatchEarlyBoost : 1.0; _cardBoost = _cardFrom > 0 ? _c.MatchEarlyBoost : 1.0;
            _r.FirstHalfSeconds = _half1; _r.TotalSeconds = _half1 + _half2;
            _derby = !home.Friendly && MoraleModel.IsDerby(home.Club, away.Club);
            _ko = home.Knockout; _period = _lastPlay = 0; _etLen1 = _etLen2 = _etChain = _penChain = 0; _etEnd1 = 0;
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
                DispatchCommand(team, c);
            }
            ResolveChanges();
            if (_period == 4) { _tm += Dt; ShootoutStep(); Record(); return !Done; }   // penaltı atışları: oyun yok — sahne atış atış kurulur
            foreach (var t in _t) if (t.Men > 0 && t.Gk == null) ReplaceKeeper(t);   // komutlardan sonra kale boş kaldıysa (kaleci sahaya alındı, yerine kimse geçmedi) biri kaleye geçer
            // Skor değiştiyse AI'ın önce yeni kararı vermesini bekle. İnsan emri
            // skor ne olursa olsun ilk belirlenen zamanda sahaya ulaşır.
            foreach (var t in _t)
                if (t.PendingInstr >= 0 && _tm >= t.PendingInstrAt &&
                    (t.In.Human || t.AiLastMargin == ScoreMargin(t.Index))) SettleInstructions(t);
            TrackTactics(true);   // oynanan diziliş / stil / mentalite süreleri; diziliş değiştiyse insan kulübünün birleşik aşinalığı yeniden
            TrackStoppage();
            _tm += Dt;
            MoodTick();
            // Uzatma tabelası (dördüncü hakem): 45. / 90. dakikadan MatchAddedBoardLead dakika önce o anki uzatma, tam dakikaya aşağı yuvarlı (en az uzatma; sonradan oyalanmayla uzayabilir) — zar çekmez
            AnnounceTime();
            bool shotFlying = _shot != null || _offGoalAt >= 0 || _b.State == BallState.Flight && _b.IsShot || PenaltyPending;   // verilmiş penaltı kullanılmadan devre / maç bitmez (kurulum ≈ 15 sn sürer): süre penaltı vuruluncaya kadar uzar
            if (_period == 0 && _tm >= _half1 && !shotFlying)
            {
                _halfTime = true; _r.FirstHalfSeconds = (int)_tm; _r.TotalSeconds = (int)_tm + _half2;
                Emit(MatchEventType.HalfTime, -1, text: $"Half-time: {_r.HomeName} {_r.HomeGoals}-{_r.AwayGoals} {_r.AwayName}");
                _period = 1; StartPeriodClock();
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
                    else { ExpireChanges("Penalty shootout."); StartShootout(); Record(); return true; }
                }
                else
                {
                    Emit(MatchEventType.FullTime, -1, text: $"Full-time: {_r.HomeName} {_r.HomeGoals}-{_r.AwayGoals} {_r.AwayName}" + (_period == 3 ? " (after extra time)" : ""));
                    ExpireChanges("Full time."); Finish(); Done = true; Record();
                    return false;
                }
            }
            UpdateBall();
            Behave();
            RecoverLooseBall();
            foreach (var p in _all) { p.X0 = p.X; p.Y0 = p.Y; p.BlockedBy = null; }
            Move();
            _landRem = 0; FlightResolve();
            if (_b.State == BallState.Loose)
            {
                // Şut sekmesinde önce temas ile adım sonu arasındaki yolu katet.
                // Aksi halde blok yapan oyuncu henüz yön değiştiren topu anında geri alır.
                bool rebound = _landRem > 1e-6 && (_looseSrc == 6 || _looseSrc == 8 || _looseSrc == 9 || _looseSrc == 10 || _looseSrc == 11);
                if (!rebound) TryLoosePickup();
                // boşa inen top (havadan / kimsenin almadığı pas) varış anından adım sonuna kadar yuvarlanır: iniş noktasındaki oyuncu yukarıda almadıysa top yoluna devam eder
                if (_b.State == BallState.Loose && _landRem > 1e-6) { LooseMove(_landRem); TryLoosePickup(); }
            }
            if (_b.State == BallState.Held && _b.Holder != null && _b.Holder.Carrying) SyncBallPosition();
            if (_b.State == BallState.Held) { Decide(); Tackles(); }
            if (_b.Holder != null) _b.Holder.LastTouch = _tm;   // dalgınlık: son dokunuş
            if (_chain != null)
            {
                _chain.EndSecond = (int)_tm;
                if (_b.Holder != null && _b.Holder.Team == _chain.Team && Math.Abs(_b.Holder.Y - W / 2) < 20.2) { double gd = Gx(_chain.Team, _b.Holder.X); if (gd > _chain.Depth) _chain.Depth = gd; }   // haylayt seçimi: şutsuz atağın derinliği (ceza sahası genişliğinde; köşe vuruşu, kenar ortası sayılmaz)
            }
            EarlyOffsideTick(); LateOffsideTick(); InjuryCheck(); AutoSubs(); AiManage();
            RefreshResultPts();   // canlı puan: o anki skora göre sonuç payı (bitişte sıçrama yok)
            // Karede top, hareketten önceki oyuncu yerinde kalmasın (yarım saniyelik geriden gelme).
            SyncBallPosition();
            // Etkin süre ve görüntü aynı adım sonundaki top durumuna ait olmalı.
            TrackPossession();
            Record();
            return true;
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
                    Cfg = _c, P = p, Preferences = MatchPreferences.Read(p), A = qa, Team = index, Slot = kv.Value, Row = slot?.Row ?? 5, Col = slot?.Col ?? 2, Comp = MatchRatings.Compute(p, qa),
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

        private static double Gx(int team, double x) => team == 0 ? x : L - x;     // takım bakışı ↔ genel (involüsyon)

        private static double Gy(int team, double y) => team == 0 ? y : W - y;

        private double Gauss() { double u1 = 1.0 - _rng.NextDouble(), u2 = _rng.NextDouble(); return Math.Sqrt(-2.0 * DMath.Log(u1)) * DMath.Cos(2.0 * Math.PI * u2); }
        private double Rnd() => _rng.NextDouble();
        /// <summary>[en az, en çok] aralığından kurayla değer (tek değerli dizi o değer; boş dizi yedek değer — kura çekilmez).</summary>
        private double Range(double[] r, double fallback = 0) => r == null || r.Length == 0 ? fallback : r.Length == 1 ? r[0] : r[0] + (r[1] - r[0]) * Rnd();
        private static double LerpC(double[] v, double[] at, double x, double fallback) => v == null || v.Length < 2 ? (v != null && v.Length == 1 ? v[0] : fallback) : v[0] + (v[1] - v[0]) * Clamp(at == null || at.Length < 2 || at[1] <= at[0] ? 0 : (x - at[0]) / (at[1] - at[0]), 0, 1);

        private static double Dist(double x0, double y0, double x1, double y1) { double dx = x1 - x0, dy = y1 - y0; return Math.Sqrt(dx * dx + dy * dy); }
        private static double Dist(PS a, PS b) => Dist(a.X, a.Y, b.X, b.Y);
        private static double Clamp(double v, double a, double b) => v < a ? a : v > b ? b : v;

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

        /// <summary>Noktanın (px,py) doğru parçasına (ax,ay)–(bx,by) uzaklığı.</summary>
        private static double SegDist(double px, double py, double ax, double ay, double bx, double by)
        {
            double vx = bx - ax, vy = by - ay, l2 = vx * vx + vy * vy; if (l2 < 1e-6) return Dist(px, py, ax, ay);
            double t = Clamp(((px - ax) * vx + (py - ay) * vy) / l2, 0, 1);
            return Dist(px, py, ax + vx * t, ay + vy * t);
        }

        /// <summary>Taç arkadaşının en yakın rakibi (kaleci hariç): ölü topta onu 1,5 m kale tarafında bekler (adam alma ölü topta çalışmaz).</summary>
        private PS NearestMarker(PS m) { PS best = null; double bd = 1e9; foreach (var o in _t[1 - m.Team].Pitch) { if (o.Gk) continue; double d = Dist(o, m); if (d < bd) { bd = d; best = o; } } return best; }
        private PS Nearest(int team, double x, double y, double within)
        {
            PS best = null; double bd = within;
            foreach (var p in _t[team].Pitch) { double d = Dist(p.X, p.Y, x, y); if (d < bd) { bd = d; best = p; } }
            return best;
        }

        private int RangeInt(int[] r) => r == null || r.Length == 0 ? 0 : r.Length == 1 ? r[0] : r[0] + _rng.Next(Math.Max(0, r[1] - r[0]) + 1);

        private static string Surname(string name) { int i = name.LastIndexOf(' '); return i < 0 ? name : name.Substring(i + 1); }
    }
}
