using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;
using UnityEngine;
using UnityEngine.UIElements;
using Match = SuperLig.Core.Sim.Match;
using Position = SuperLig.Core.Model.Position;   // UIElements.Position ile çakışmayı önler

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// MAÇ GÜNÜ ekranı (§11.15). Ortada 2D saha: oyuncular numaralı daireler (kulüp renkleri), top; hareket MatchScene'den gelir (olay akışı vuruşlara çevrilir:
    /// pas, uzun top, taşıma, duran top, şut, sonuç; oyuncular ev yeri + top çekimi; yalnızca görsel). Üstte skor, dakika, PAUSE / ▶ / ▶▶ / ▶▶▶, HIGHLIGHTS (haylayt dışı sahiplikler hızlı geçer — "maça bağlanma"),
    /// TACTICS (durdurur; değişiklik ve stil/mentalite). Solda kendi kulübüm, sağda rakip: kulüp adıyla diziliş sahası (Tactics düzeni: numara · yer, ad, canlı puan 6,7'den başlar ve olaylarla değişir, enerji çizgisi, gol/kart işareti) ve rakibin altında
    /// günün diğer maçları canlı (kilit adım: hepsi aynı motorla, aynı saatte). Altta yorum şeridi, MATCH STATS (olay akışından canlı), LATEST SCORES (amblem, skor, golcüler) ve yedekler; saha gerçek oranda (105×68). Devre arasında durur. Maç bitince CONTINUE; EXIT ile çıkılır (kaldığı yerden döner). Tam ekrandır (kenar çubuğu ve üst şerit gizli); rakip panelinin altında canlı puan tablosu (oynanmış + günün canlı skorları).
    /// Motor deterministiktir: burada gösterilen maç, gün sonu simülasyonunda aynı seed ve aynı komutlarla (değişiklikler sahiplik sırasına kayıtlı) birebir tekrarlanır.
    /// </summary>
    public sealed class MatchPage : Page
    {
        public override string Id => "match";
        public override string Title => "Match";
        public override string Icon => "⚽";

        // ---------- koşucu: günün tüm maçları kilit adımda ----------
        private sealed class Runner
        {
            public Match Match; public MatchSim Engine; public MatchTeamInput Home, Away; public int Seed; public HashSet<int> Applied = new HashSet<int>();   // uygulanmış komutlar KAYIT SIRASIYLA (bu maçın kaçıncı komutu; GameSession.MatchCommandsIndexed): ağdan yeni anlık görüntü gelince kayıt nesneleri değişir ama sıra aynıdır — aynı komut ikinci kez uygulanmaz, aynı değerli tekrar komut (stil A → B → A) atlanmaz
            public bool Mine;
            public bool Noted;   // biten maçın canlı sonucu oturuma bildirildi (NoteOthersDone)
            /// <summary>Taktik penceresinin dizilişi (benim takımım): dolu + boş yerler — başlama vuruşunda ilk 11'in yerleri, her CONFIRM'de taslağın dizilişi. Oyuncu eksilince (kırmızı kart, sakatlık, TAKE OFF, kaleye geçen) yeri boş kalır.</summary>
            public HashSet<string> Shape;
            public readonly Dictionary<int, double> AppliedAt = new Dictionary<int, double>();   // komutun motora uygulandığı motor saniyesi (kayıt sırası → saniye): bekleyen değişikliğim ekranda o ana gelene kadar bekliyor sayılır (PendingMine)
            public readonly Dictionary<int, (MatchCommandRecord cmd, MatchSim.ChangeResult result)> Waiting = new Dictionary<int, (MatchCommandRecord, MatchSim.ChangeResult)>();
            public readonly HashSet<int> Failed = new HashSet<int>();                         // motorun reddettiği değişiklik / sakat çıkışı (kayıt sırası): bekleyen sayılmaz
            public readonly List<int> Follow = new List<int>();   // çevrimiçi: bu maçı oynayan DİĞER insan koltukları — motor onların bildirdiği sahipliğin ötesine geçmez (komutları gelmeden ilerlenmez)
        }
        private readonly List<Runner> _runners = new List<Runner>();
        private Runner _my;

        // ---------- Seyirci kipi (LATEST SCORES › WATCH) ----------
        // Maçı biten ya da bugün maçı olmayan menajer günün süren bir maçını seyreder: aynı maç ekranı, ama MAÇLA İLGİLİ HİÇBİR DÜĞME YOK — komut bloğu (TACTICS & SUBS · MENTALITY · INSTRUCTIONS · SHOUTS) da,
        // akış düğmeleri (▶ / ❚❚, hız, HIGHLIGHTS / FULL MATCH, geri sarma) de gizlidir; yalnız ses ve EXIT kalır. Seyirci, o maçı oynayan menajerin EKRANINI izler: aynı an, aynı hız, onun ileri sarması
        // (haylayt arası boş saha) ve durması dâhil — menajer her bildirimde ekranının tam anını ve hızını gönderir (MatchProgressCommand.ScreenMs / Rate: hız değişince hemen, yoksa yarım saniyede bir);
        // seyirci bu izi SpecDelay sn geriden birebir oynatır (SpecFollow). Menajer durdurunca "Waiting for <menajer>…" yazar. İzlenecek menajer kalmayınca (maçını bitirdi / devredildi) kalan kısım
        // haylaytlarla ×1 akar. Ayrı bir sayfa örneğidir: izlenen maç kendi motoruyla (kare kayıtlı) baştan hızlı oynatılıp o maçın şimdiki anına getirilir — kayıtlı komutlar sahipliğinde uygulanır,
        // kilit adımda o maçı oynayan menajerlerin bildirdiği sahiplik aşılmaz (ev sahibi sayfanın koşucusuyla aynı girdi, aynı seed: aynı maç). Öteki maçlar (skor şeridi, canlı tablo) ev sahibi sayfanın
        // (_host: kendi maçımın sayfası ya da maçım yoksa yalnız skor için kurulan örnek) motorlarından okunur; onları o ilerletir. "Benim takımım" yerine izlenen maçın insan menajerinin takımı gösterilir (alttaki 11 hep onunki).
        private readonly MatchPage _host; private readonly Match _specMatch;
        private bool Spec => _specMatch != null;
        /// <summary>Bu sayfa bir seyir sayfası mı (UIShell: gün ilerleyince kapatılır, EXIT skor sayfasına döner).</summary>
        public bool IsSpectator => Spec;
        public MatchPage() { }
        /// <summary>Seyir sayfası: ev sahibi sayfanın motorlarından <paramref name="watch"/> maçı.</summary>
        public MatchPage(MatchPage host, Match watch) { _host = host; _specMatch = watch; }
        /// <summary>Sayfanın "kendi" kulübü: seyirde izlenen maçın İNSAN MENAJERİNİN kulübü (karar: alttaki ilk 11 şeridi her zaman insan menajerin takımıdır, sol panel rakibi — insan kulübü deplasmanda
        /// olsa da; iki takım da insansa ev sahibi), yoksa menajerin kulübü. Ekran onun gözünden kurulur (MyHome / MyTeam bundan türer).</summary>
        private new Club MyClub => Spec ? (_specClub ??= SpecClub()) : base.MyClub;
        private Club _specClub;
        private Club SpecClub()
        {
            var h = World.GetClub(_specMatch.HomeClubId); var a = World.GetClub(_specMatch.AwayClubId);
            return h != null && h.IsHuman ? h : a != null && a.IsHuman ? a : h ?? a;
        }
        private const double SpecDelay = 0.6;   // seyirci, menajerin ekranını bu kadar (gerçek sn) geriden oynatır: bildirimler yarım saniyede bir gelir — iki bildirimin arası bilinerek, takılmadan akar
        private const double SpecHold = 0.8;    // bildirim gecikirse son bildirimin hızıyla en çok bu kadar (gerçek sn) sürülür, sonra beklenir (ileri sarmada 0,1)
        private const double SpecFast = 10;     // izlenen ekranın hızı bunun üstündeyse (maç sn / gerçek sn: ×5 = 7,2, ileri sarma = 60) menajer ileri sarıyor — boş saha, hızlı saat
        private const long ScreenEvery = TimeSpan.TicksPerSecond / 2;   // ekran durumum en geç bu aralıkla bildirilir (hız / duraklama değişince hemen)
        private GameSession _sess;   // sayfanın kurulduğu oturum (yeniden eşitlemede değişir: eski sayfa bildirim göndermez)
        private long _screenSentTicks; private double _rate, _rateSent = -1; private bool _specWait, _specHalf, _heldShown, _pauseSent, _away; private VisualElement _root;
        // izlenen maçı oynayan koltukların ekran bildirimleri (geliş anı, an, hız) — SpecFollow bu izi geriden oynatır
        private sealed class Sample { public long At; public double Clock, Rate; }
        private readonly List<Sample>[] _trail = new List<Sample>[SuperLig.Core.Model.World.HumanSeats];
        private double _clock;            // gösterim saati (maç saniyesi)
        private int _speedIdx = 0;        // 0 ×1 · 1 ×2 · 2 ×5 (Speeds)
        private bool _fixedSpeed;         // insan–insan maçı (rakip vekilde değil): hız ×1'e sabit, öteki hız düğmeleri kapalı (karar — iki menajer aynı maçı aynı hızda izler)
        private Button _shoutsBtn;        // alt şeritteki SHOUTS: bağırılamayan dönemde kapalı ve soluk, bağırılabilirken turuncu (ShoutLocked)
        private Button _insBtn;           // alt şeritteki INSTRUCTIONS: SHOUTS gibi turuncu; maç bitince / komut hakkı yokken kapalı
        private bool _paused, _halfPause, _finished;
        /// <summary>Devre arası beklemesi (karar): motor ilk yarının bittiği adımda durur, ikinci yarıya önden koşmaz — menajer ▶ ile ikinci yarıyı başlatana (ekran devre arasını geçene) kadar.
        /// Devre arasında verilen komutlar o adımın sahipliğiyle damgalanır ve hemen uygulanır: ikinci yarıya değişiklik yapılmış kadro çıkar (eskiden motor 25 sn önde koştuğundan değişiklik
        /// ikinci yarının ilk sahiplik değişiminde giriyordu). Devre arasında sahada oyuncu görünmez (ApplyScene), ▶ ile yerlerinde belirirler.</summary>
        private bool _halfResumed;
        private bool HalfHold => _my != null && _my.Engine.HalfTimeReached && !_halfResumed;
        /// <summary>UZATMA ARASI ve PENALTI ATIŞLARI beklemesi (devre arası gibi): motor 90 dakikanın bittiği adımda (uzatma arası) ve oyunun bittiği adımda (atışlar) durur, önden koşmaz — menajer
        /// ▶ ile uzatmayı başlatana / atıcı sırasını onaylayana (ShowShootoutOrder) kadar. Aradaki komutlar o aranın sahipliğiyle damgalanır (MatchSim.ExtraTimeChain / ShootoutChain) ve hemen uygulanır.</summary>
        private bool _etPause, _etResumed, _soPause, _soResumed;
        private bool EtHold => _my != null && _my.Engine.ExtraTimeBreakPending && !_etResumed;
        private bool SoHold => _my != null && _my.Engine.ShootoutPending && !_soResumed;
        private bool AnyHold => HalfHold || EtHold || SoHold;
        /// <summary>Gösterim saati penaltı atışlarında mı: atışlar haylayt seçimi olmadan baştan sona izlenir.</summary>
        private bool InShootout => _my != null && _my.Engine.Report.ShootoutSeconds > 0 && _clock >= _my.Engine.Report.ShootoutSeconds - 0.01;
        private bool _skipping;           // haylaytlar arası: boş saha, saat hızlı akar
        private bool _full = UnityEngine.PlayerPrefs.GetInt("MatchFullMode", 0) == 1;   // FULL MATCH: haylayt seçimi yok, 90 dakikanın tamamı seçili hızda izlenir (PlayerPrefs'te kalır); HIGHLIGHTS: haylayt dışı sahiplikler hızlı geçer
        private Button _hlBtn, _fullBtn;
        private double _hlEnd = -1;       // gösterilen haylaytın bitiş saniyesi (tehlike sürüyorsa Tick'te uzar)
        private MatchChain _hlChain;       // gösterilen haylaytın sahipliği (başlama vuruşu parçalarında null)
        private readonly HashSet<int> _shownWindows = new HashSet<int>(), _shownChains = new HashSet<int>();   // 10 dakikalık pencerelerden haylayt gösterilenler (sıradan parça kararı için)
        private const double SkipSpeed = 60;   // haylayt arası saat hızı (maç sn / gerçek sn): 1 dakika 1 sn'de
        private long _lastTick;
        private int _shownEvents;         // yorum şeridine yazılan olay sayısı
        private IVisualElementScheduledItem _timer;

        // görsel öğeler
        private Label _score, _clockLbl, _status;
        private Label _addedLbl; private int _addedShown = -1;
        private Label _noteLbl; private VisualElement _soPanel; private string _soSig;   // saatin solundaki not (toplam / atış skoru) ve atış paneli
        private VisualElement _ctl, _ctlSpacer; private Label _ctlAtt; private float _attLeft = float.NaN, _statusMax = float.NaN;   // kontrol şeridi; seyirci yazısı ("Attendance 52,341") saatin altında, şeridin içinde (PlaceAttendance)   // uzatma tabelası: saatin sağında kırmızı "+3" (MatchReport.AddedFirst / AddedSecond; 43'ten / 88'den devre sonuna kadar)
        private VisualElement _pitch, _ticker, _bench, _scores, _stats;
        private VisualElement _body, _leftCol, _rightCol, _centre;   // gövde, yan sütunlar, orta sütun: maç başı sahnesinde sütunlar gizlenir, gövde çim yeşili olur, saha ekranın ortasına iner (IntroStage, StageLayout)
        private readonly VisualElement[] _stageBadge = new VisualElement[2];   // maç başı sahnesi: sahanın iki yanındaki kulüp armaları (0 ev sahibi, 1 deplasman)
        private readonly VisualElement[] _formHost = new VisualElement[2];
        private readonly string[] _formSig = new string[2];
        private readonly Dictionary<int, (Label rating, VisualElement energy, VisualElement marks)>[] _formCards = { new Dictionary<int, (Label, VisualElement, VisualElement)>(), new Dictionary<int, (Label, VisualElement, VisualElement)>() };
        internal static readonly float[] ColX = { 10f, 30f, 50f, 70f, 90f };   // diziliş sahası (rakip paneli; kulüp sayfasının Tactics sekmesi de — SquadPage.LastMatchPitch)
        internal static readonly float[] RowY = { 9f, 25.5f, 42f, 58.5f, 75f, 91f };
        /// <summary>İlk 11 kartındaki ve taktik penceresinin sahasındaki formalar (Tactics sahasıyla aynı boy): kare boy ve kartın üst kenarına binme payı (px).</summary>
        private const float LineupKit = 44f, LineupKitOverlap = 3f;
        /// <summary>Alt şeritteki (ilk 11 / yedekler) formalar: kare boy ve binme payı (px) — şerit 122 px'te kalır; kart forma kadar aşağı iner, içi sıkışır (USS .mp-xcard.with-kit).</summary>
        private const float StripKit = 35f, StripKitOverlap = 4f;
        private readonly Dictionary<int, VisualElement> _dots = new Dictionary<int, VisualElement>();
        private readonly Dictionary<VisualElement, Label> _dotNameOf = new Dictionary<VisualElement, Label>();   // dairenin ad etiketi (EdgeName her karede kullanır)
        private GoalNets _nets; private int _netSeq;   // kale ağları (file + gol anında dalgalanma) ve sahnenin son işlenen ağ çarpması
        private VisualElement _ball, _ballShadow; private bool _ballSnap; private bool _snap;   // _snap: haylayt başında daireler geçişsiz yerleşir
        private float _ballSpin, _ballPrevX, _ballPrevY, _spinSign = 1f; private bool _ballPrevOk;   // top yuvarlanma (kare dizisi: 3 m'de bir tur = 4 kare; kare yoksa döndürme açısı)
        private int _ballFrame = -1;      // gösterilen yuvarlanma karesi (dizi sırası 2-3-4-1 içindeki indeks); −1: henüz konmadı
        private MatchScene _scene;        // 2D hareket modeli (yalnızca görsel)
        private double _holdAt = -1;      // gol: topun ağa girdiği gösterim saniyesi (gol sesi o anda)
        private bool _holdNoGoal;         // o top ağlara gidiyor ama gol sayılmayacak (geç bayrak — ofsayt): gol sesi çalar, GOAAAL! afişi çıkmaz; düdükle NO GOAL afişi gelir
        // Menajer dikkati: kendi takımımda sakatlık ya da kırmızı kart → motor o anda DURUR (önden koşmaz), ekran o ana gelince durur; ▶ ile sürer. Değişiklik komutu böylece tam o anda uygulanır (motor dakikalarca ileride olmaz).
        private double _attnAt = -1; private int _attnIdx;   // motorun beklediği an (gösterim saniyesi; −1 yok) · taranan olay sayısı
        private double _attnSoftAt = -1;   // hafif sakatlık (oyuncum oynamayı sürdürüyor): oyun DURMAZ — afiş kalkınca motorun o andaki beklemesi kendiliğinden biter (−1 yok)
        private VisualElement _goalBanner; private Label _goalBig, _goalSub; private IVisualElementScheduledItem _goalAnim;   // GOAAAL! yazısı: gol anında sahanın ortasında, renkten renge, 2,5 sn
        // Bilgi afişi: kırmızı kart · sarı kart · sakatlık · penaltı — sahanın ortasında olayın takımının renklerinde MatchInfoBannerSeconds; art arda gelenler sırayla (kuyruk; card: 0 yok · 1 kırmızı · 2 sarı)
        private VisualElement _info, _infoCard, _infoIcon; private Label _infoBig, _infoSub; private IVisualElementScheduledItem _infoAnim; private bool _infoShowing;
        private double _infoHoldUntil;   // afiş ekrandayken oyun bekler (gerçek sn — Time.realtimeSinceStartupAsDouble): önce haber, sonra olayın kendisi; süre dolunca kendiliğinden sürer (takılı kalamaz)
        private readonly Queue<(string big, string sub, Club club, int card)> _infoQueue = new Queue<(string, string, Club, int)>();
        private static double InfoSeconds => Math.Max(0.5, GameConfig.Current.MatchInfoBannerSeconds);
        private VisualElement _comm, _commFlash; private Label _commFlashText; private IVisualElementScheduledItem _commFlashAnim;   // yorum kutusu ve gol anındaki yanıp sönen katmanı ("<Kulüp> Goaaal!!!")
        private static double GoalFlashSeconds => GameConfig.Current.MatchGoalFlashSeconds;   // yorum kutusunun gol parlaması: süre (gerçek sn; 5,5 — GOAAAL! afişiyle başlar, ondan uzun sürer)
        private static double GoalFlashStep => Math.Max(0.05, GameConfig.Current.MatchGoalFlashStep);   // iki renk arasında geçiş aralığı (sn)
        private const double Lookahead = 25;   // motor gösterim saatinin bu kadar önünde koşar (sonraki vuruş bilinsin diye)
        private Button _pauseBtn, _tacBtn, _contBtn, _rewBtn;
        private bool _rewinding, _quietEvents;
        // AĞIR ÇEKİM TEKRAR (karar): gol ve ofsayttan iptal edilen gol sonrası. Tetik anına (_rpAt — golde ağdan MatchReplayGoalDelay, iptalde düdükten MatchReplayNoGoalDelay sn sonra) gelince
        // gösterim saati (_clock) DONAR, saha [_rpFrom, _rpTo] aralığını (ağdan MatchReplayLead sn önce … MatchReplayTail sn sonra) ×1 hızın MatchReplaySpeed katıyla yeniden oynatır; sahanın sağ
        // üstünde REPLAY + SKIP. Bitince ya da SKIP'le saat kaldığı yerden sürer. Skor, yorum şeridi ve saat tekrar sırasında değişmez (yalnız saha). Bir gol bir kez (_rpDone; geri sarınca silinir).
        private bool _replay, _rpWasSkipping; private double _rpAt = -1, _rpFrom, _rpTo, _rpClock, _noGoalNet = -1;
        private readonly HashSet<double> _rpDone = new HashSet<double>();
        private VisualElement _rpBox;
        private readonly Dictionary<int, (double x, double y, double t0)> _sentOff = new Dictionary<int, (double, double, double)>();   // kırmızı kart: oyuncunun atıldığı andaki yeri (motor çerçevesi) ve gösterim saati — 4 sn kenara yürür   // ◀◀ geri oynatma (seçili hızla geriye; ▶ kaldığı yerden sürer); _quietEvents: yorum şeridi yeniden kurulurken ses / gol tutuşu yok
        private VisualElement _playIcon; private bool _playIconPause;   // ▶ / ❚❚ Painter2D ile (yazı tipine bağlı kalmasın)
        private Label _skipClock;         // haylayt arası sahanın ortasında büyük saat
        private readonly List<(MatchChain chain, double start)> _hlLog = new List<(MatchChain, double)>();   // maç kaydı: gösterilen haylaytlar (sahiplik, başlangıç saati)
        private readonly HashSet<int> _dotYellow = new HashSet<int>(), _dotInjured = new HashSet<int>();
        private readonly Dictionary<int, double> _yelAt = new Dictionary<int, double>();   // sarı kartın olay saati: dairenin üstündeki kart o andan YellowShow sn görünür (YelMark)
        /// <summary>Gösterim saatinde oyuna sonradan giren oyuncular (giren → çıkan, dakika): değişiklik olayı ekranda görülünce yazılır, maç boyunca kalır; geri sarınca o saate göre yeniden kurulur (RebuildEvents).
        /// Diziliş panelinde (iki takım), alt şeritteki kartlarda ve maç içi taktik penceresinde kartın ad satırının solunda giriş / çıkış oku (MatchIcons.SubArrows).</summary>
        private readonly Dictionary<int, (int outId, int minute)> _subIn = new Dictionary<int, (int, int)>();
        private readonly Dictionary<int, int> _assistsShown = new Dictionary<int, int>();   // kartlardaki krampon (asist): gol olayı şeritte görününce, golün asist sahibine
        private readonly Dictionary<int, int> _goalsShown = new Dictionary<int, int>();   // kartlardaki top (gol): gösterim saatine göre (gol olayı şeritte görününce) — motor önde koştuğundan Rec.Goals skordan önce gol gösteriyordu   // sahadaki adın önünde işaret: sarı kart (sarı çubuk), sakatlık (turuncu +) — gösterim saatine göre (olay şeritte görününce)

        private static readonly double[] Speeds = { 1.0, 2.0, 5.0 };   // ×1 · ×2 · ×5 — PlayRate'in katları (×½ kaldırıldı: kullanılmıyordu)
        private const int Speed1 = 0;   // ×1'in sırası (insan–insan maçında hız buna sabit; seyircinin hızı)
        private static double PlayRate => Math.Max(0.1, GameConfig.Current.MatchPlayRate);   // ×1'in gerçek zamana oranı (GameConfig.MatchPlayRate 1,224 maç sn / gerçek sn: oyuncular, top, saat birlikte)
        private readonly Dictionary<int, int> _dispNum = new Dictionary<int, int>();   // numarası olmayan oyuncuya (lig dışı kulüp) geçici numara: ilk 11 → 1–11, yedekler 12+

        private int Num(Player p)
        {
            if (p == null) return 0;
            if (p.Number > 0) return p.Number;
            if (_dispNum.Count == 0 && _my != null)
                for (int team = 0; team < 2; team++)
                {
                    int n = 1;
                    foreach (var lp in _my.Engine.Live(team).OrderBy(x => x.OnPitch || x.Used ? 0 : 1).ThenBy(x => Lineup.Order(x.Slot))) { var q = World.GetPlayer(lp.PlayerId); if (q != null && q.Number <= 0) _dispNum[q.Id] = n++; }
                }
            return _dispNum.TryGetValue(p.Id, out var d) ? d : 0;
        }
        private int _audioIdx;            // ses: işlenen son kare

        public override VisualElement Build(string tab)
        {
            var page = new VisualElement(); page.AddToClassList("page"); page.AddToClassList("mp-page"); page.style.flexGrow = 1;
            var club = MyClub;
            if (club == null) { page.Add(Placeholder("No club.")); return page; }
            if (_runners.Count == 0) Setup(club);
            if (_my == null)
            {
                page.Add(Placeholder("No match today."));
                if (Spec) { var back = new Button(() => UIShell.Instance.ExitWatch()) { text = "LATEST SCORES  ▶" }; back.AddToClassList("setup-btn"); back.AddToClassList("compact"); back.style.alignSelf = Align.Center; page.Add(back); }   // seyredilecek maç kalmadı (gün ilerledi): geri dönüş
                return page;
            }
            _scoresSig = null; _statsSig = null; _formSig[0] = _formSig[1] = null; _shownEvents = 0; _dotYellow.Clear(); _yelAt.Clear(); _dotInjured.Clear(); _subIn.Clear(); _goalsShown.Clear(); _assistsShown.Clear(); _sentOff.Clear();
            _attnIdx = 0; _attnAt = -1; _attnSoftAt = -1; _goalBanner = null; _goalAnim = null; _commFlash = null; _commFlashAnim = null; _infoAnim?.Pause(); _info = null; _infoAnim = null; _infoShowing = false; _infoHoldUntil = 0; _infoQueue.Clear();
            if (!Spec) LogOpen();   // maç kaydı akış halinde (bir kez açılır; EXIT sonrası dönüşte aynı dosyaya eklenir) — seyirde kayıt tutulmaz

            var head = Header(); page.Add(head);
            // Düzen (FM düzeni): üstte skor ve kontrol şeridi; gövde soldan sağa [rakip diziliş · altında MATCH STATS] · [saha · yorum] · [LATEST SCORES · puan tablosu];
            // en altta tam genişlikte şerit: solda TACTICS & SUBS, diziliş/stil, MENTALITY, INSTRUCTIONS, SHOUTS; ortada benim ilk 11'im (SUBS sekmesiyle yedekler); sağ ucunda SUBS sekmesi
            var body = new VisualElement(); body.AddToClassList("row"); body.AddToClassList("mp-body"); body.style.flexGrow = 1; body.style.minHeight = 0; body.style.justifyContent = Justify.Center; _body = body;
            var leftCol = LeftColumn(); body.Add(leftCol); _leftCol = leftCol;
            // orta sütun saha genişliğindedir (yorum da o genişlikte); yan paneller sahaya bitişik, bütün satır ortalanır
            var centre = new VisualElement(); centre.style.flexGrow = 0; centre.style.flexShrink = 0; centre.style.minWidth = 0; centre.style.minHeight = 0; centre.style.marginRight = 8; _centre = centre;
            var pitchHost = new VisualElement(); pitchHost.style.alignItems = Align.Center; pitchHost.style.flexShrink = 0; pitchHost.Add(Pitch()); centre.Add(pitchHost);
            _pitch.style.flexShrink = 0;   // saha ezilmesin: boy aşağıdaki bütçeden hesaplanır
            // Yorum: iki satır (son olaylar), sabit boy — saha ve alt şerit için yer kalsın
            // Yorum: başlıksız kutu, son üç olay; her satırın başında olayın takımının renginde küçük rozet (dakika + metin)
            var comm = new VisualElement(); comm.AddToClassList("mp-comm"); comm.style.flexGrow = 0; comm.style.flexShrink = 0; comm.style.marginTop = 6 - CommLift; comm.style.minWidth = 0; comm.style.height = CommHeight + CommLift; comm.style.maxHeight = CommHeight + CommLift; comm.style.overflow = Overflow.Hidden;
            _ticker = new VisualElement(); _ticker.AddToClassList("mp-ticker"); _ticker.style.flexGrow = 1; _ticker.style.minHeight = 0; comm.Add(_ticker);
            _comm = comm;   // gol anında kutunun tamamı golü atan takımın renklerinde yanıp söner (FlashCommentary)
            centre.Add(comm);
            body.Add(centre);
            var rightCol = RightColumn(); body.Add(rightCol); _rightCol = rightCol;
            page.Add(body);
            var bar = BottomBar(); page.Add(bar);
            // Saha görselin/gerçeğin oranında (105×68 ≈ 1,54; FM düzeni: saha ortayı doldurur, yan paneller kalan genişliği alır — solda sağda boşluk kalmaz):
            // boy = EKRAN yüksekliğinden başlık, iki satır yorum ve alt şerit düşülünce kalan; en, bu boydan — genişliğe sığmazsa (dar ekran) en genişlikten, yan paneller en az 300 px.
            // Yan panellerin eni = (sayfa − saha − 24) / 2. Bütçe ekrandan (panel kökü) hesaplanır — sayfa kaydırılabilir bir kapta olsa bile alt şerit ekranın altına düşmez.
            void FitPitch()
            {
                if (_pitch == null || page.panel == null) return;
                var root = page.panel.visualTree; float screenH = root.layout.height, screenW = root.layout.width; if (screenH <= 0 || screenW <= 0) return;
                float top = page.worldBound.yMin; if (float.IsNaN(top) || top < 0) top = 0;
                float headH = head.resolvedStyle.height, barH = bar.resolvedStyle.height;
                if (float.IsNaN(headH) || headH <= 0) headH = 100; if (float.IsNaN(barH) || barH <= 0) barH = 122;
                float pageW = page.resolvedStyle.width; if (float.IsNaN(pageW) || pageW <= 0) pageW = screenW;
                float ratio = PitchArt.Ratio;
                float availW = pageW - 2 * MinSideWidth - 24;
                float availH = screenH - top - headH - CommHeight - barH - 30;
                float h = Mathf.Min(availW / ratio, Mathf.Max(200f, availH));
                float w = h * ratio, side = Mathf.Clamp((pageW - w - 24) / 2f, MinSideWidth, 560f);
                FitReplayBox(h);   // REPLAY kutusu üst taç çizgisinin üstündeki şeride sığar
                // Sol sütun: diziliş sahası + MATCH STATS gövdeye (ekran − başlık − alt şerit) sığmalı; sığmıyorsa saha 320 px'e kadar kısalır, istatistikler hiç ezilmez
                float bodyH = screenH - top - headH - barH - 30, statsH = _statsWidget != null ? _statsWidget.resolvedStyle.height : 0, formChrome = 0;
                if (_formWidget != null && !float.IsNaN(_formWidget.resolvedStyle.height) && _formWidget.resolvedStyle.height > 0) formChrome = _formWidget.resolvedStyle.height - CurrentFormPitchH();
                if (float.IsNaN(statsH) || statsH <= 0) statsH = 320; if (formChrome <= 0 || float.IsNaN(formChrome)) formChrome = 48;
                float fp = Mathf.Clamp(bodyH - statsH - formChrome - 8, FormPitchMin, FormPitchMax);
                if (Mathf.Abs(fp - _formPitchH) >= 0.5f) { _formPitchH = fp; ApplyFormPitchH(); }
                if (Mathf.Abs(_pitch.resolvedStyle.height - h) < 0.5f && Mathf.Abs(leftCol.resolvedStyle.width - side) < 0.5f) return;
                _pitch.style.height = h; _pitch.style.width = w; centre.style.width = w;
                leftCol.style.width = side; rightCol.style.width = side;
            }
            page.RegisterCallback<GeometryChangedEvent>(_ => FitPitch());
            body.RegisterCallback<GeometryChangedEvent>(_ => StageLayout()); _pitch.RegisterCallback<GeometryChangedEvent>(_ => StageLayout());   // maç başı sahnesi: saha ortada, armalar yanında (ekran / saha boyu değişince yeniden)
            bar.RegisterCallback<GeometryChangedEvent>(_ => FitPitch());
            _statsWidget?.RegisterCallback<GeometryChangedEvent>(_ => FitPitch());   // istatistik kutusu dolunca / satır sayısı değişince sol sütun bütçesi yeniden

            RefreshLists(); RefreshBench(); RefreshScores(); RefreshStats(); _tableSig = null; RefreshTable(); _scene.Update(_clock, 0); ApplyScene();
            UpdateHeader();
            if (Spec) { _quietEvents = true; ShowEvents(); _quietEvents = false; } else ShowEvents();   // skor, saat ve yorum şeridi hemen gösterim saatine göre (sayfa duraklatılmışken yeniden kurulunca Tick güncellemez — 0-0 0' görünüyordu); seyirde geçmiş olaylar sessiz (düdük, duraklama yok)
            if (Spec && !_finished) { SetPlayIcon(!_paused); if (_status != null) _status.text = _paused ? "PAUSED" : PlayStatus; }
            if (_finished && _status != null) { _status.text = "FULL-TIME"; _contBtn.style.display = DisplayStyle.Flex; _pauseBtn.SetEnabled(false); _tacBtn.SetEnabled(false); _rewBtn.SetEnabled(false); }
            MatchAudio.Ensure().StartCrowd(); MatchAudio.Instance.SetQuiet(_skipping); _audioIdx = _my.Engine.FrameIndexAfter(_clock);
            if (Spec) MatchAudio.Instance.SetPaused(_paused || _finished);   // kendi maçımdan kalan ses durumu taşınmasın
            if (_clock <= 0.01 && !_finished && !_introDone) StartIntro();
            if (_resumeUi && !Spec)
            {   // yeniden bağlandım / yeniden eşitlendim: maç kaldığı saniyeden — akıyorduysa akar, duruyorduysa (ya da oyunu yeniden açtıysam) ▶ beklenir
                _resumeUi = false; bool play = ResumePlay; ResumePlay = false;
                if (!_finished) { if (play && _paused && !AtBreak && !(_soPause && !_soResumed)) TogglePause(); else if (_status != null) _status.text = "Reconnected — press ▶ to continue"; }
            }   // maç başı: ilk 11 kartı (sahaya çıkış yürüyüşü yok), sonra başlama vuruşu
            _lastTick = DateTime.UtcNow.Ticks;
            _timer?.Pause();
            _timer = page.schedule.Execute(Tick).Every(50);
            _root = page; _away = false;
            page.RegisterCallback<DetachFromPanelEvent>(_ => { _timer?.Pause(); if (_root == page && !Spec) { _away = true; ReportScreen(); } });   // maç ekranından ayrıldım (oyuncu sayfası, EXIT): maçım duruyor — rakibim ve seyredenler "Waiting for <ben>…" görür
            return page;
        }

        // =====================================================================
        // Kurulum: günün maçları, motorlar
        // =====================================================================
        private void Setup(Club club)
        {
            if (Spec) { SetupSpectator(); return; }
            _sess = Session;
            var today = World.Calendar.Today;
            foreach (var m in Session.MainMatchesOn(today).Where(m => !m.Played))
            {
                var (h, a, seed) = Session.MatchInputs(m);
                bool mine = m.HomeClubId == club.Id || m.AwayClubId == club.Id;
                var r = new Runner { Match = m, Home = h, Away = a, Seed = seed, Engine = new MatchSim(World) { KeepFrames = mine }, Mine = mine };
                if (Boot.Networked) for (int sIdx = 0; sIdx < World.HumanSeats; sIdx++) { if (sIdx == Boot.LocalSeat) continue; var hc = World.GetHumanClub(sIdx); if (hc != null && (hc.Id == m.HomeClubId || hc.Id == m.AwayClubId)) r.Follow.Add(sIdx); }
                r.Engine.Begin(h, a, seed);
                _runners.Add(r);
                if (r.Mine) { _my = r; r.Shape = new HashSet<string>(r.Engine.Live(m.HomeClubId == club.Id ? 0 : 1).Where(p => p.OnPitch).Select(p => p.Slot)); }   // başlama vuruşundaki yerler (ResumeMine'dan önce)
            }
            _clock = 0; _seenMax = 0; _paused = true; _status = null; _skipping = false; _hlEnd = 8; _hlChain = null;   // başlama vuruşu ve birkaç pas, sonra boş saha
            NoteInjections();
            if (_my != null) { ResumeMine(); _scene = new MatchScene(_my.Engine); }   // yeniden bağlandıysam motor kaldığım ana getirilir, sahne oradan kurulur
            else _finished = true;   // bugün maçım yok: örnek yalnız LATEST SCORES ve maç seyretme için kuruldu (EnsureSetup) — öteki maçlar "maçım bitmiş gibi" ilerler
            SetupLockstep();
        }

        // ---------- Kaldığı yerden (çevrimiçi: yeniden bağlanma / yeniden eşitleme) ----------
        /// <summary>Maçım akıyor mu (UIShell: oturum yenilenince dönüşte de akar; duruyorduysa ▶ beklenir).</summary>
        public bool RunningNow => !Spec && _my != null && !_finished && !_paused && !_intro && !_rewinding;
        /// <summary>Yeni kurulan sayfa kaldığı yerden AKARAK mı açılsın (UIShell.OpenMatch — eski sayfa akıyorduysa); yoksa durur, ▶ beklenir.</summary>
        public bool ResumePlay { get; set; }
        private bool _resumed, _resumeUi; private int _resumeProg = -1;
        /// <summary>KALDIĞI YERDEN: bu maçta ekranımın ilerlemesi host'ta kayıtlıysa (yeniden bağlandım / yeniden eşitlendim — anlık görüntü bildirdiğim sahipliği ve ekran saniyemi taşır) motor o ana kadar hızla
        /// koşturulur: kayıtlı komutlar sahipliğinde uygulanır, geçtiğim devre arası geçilir, kaldığım andan SONRAKİ sakatlık / kırmızı kartta motor olağan akıştaki gibi bekler, iki insanın maçında rakibin bildirdiği
        /// sahiplik aşılmaz. Gösterim saati host'un bildiği son saniyemdir (maç aynı girdiyle aynı hesaplandığından gördüğüm maçın aynısı); ilk 11 kartı çıkmaz. Bildirdiğim sahiplik korunur: komutlarım onun üstüne
        /// damgalanır (oynanmış kısım değişmez). Maç benim için bitmiş / devredilmişse ya da hiç başlamamışsa dokunmaz (olağan açılış).</summary>
        private void ResumeMine()
        {
            _resumed = _resumeUi = false; _resumeProg = -1;
            if (_my == null || !Boot.Networked) return;
            string key = _my.Match.Key; int prog = Session.MatchProgress(Boot.LocalSeat, key);
            if (prog < 0 || prog == int.MaxValue) return;
            var e = _my.Engine; int at = Session.MatchClock(Boot.LocalSeat, key);
            if (at <= 0 && prog <= 0) return;   // başlama vuruşundan önce kopmuşum: olağan açılış (ilk 11 kartı)
            _resumed = _resumeUi = true; _resumeProg = prog; _introDone = true;
            _clock = Math.Max(0, at);   // dikkat duraklaması yalnız bu andan sonraki olaylar için (AttentionHold)
            int guard = 0; _quietApply = true;
            while (!e.Done && guard++ < 40000)
            {
                if (at >= 0 ? e.Clock > at + Lookahead : e.CurrentChain > prog) break;
                if (e.HalfTimeReached && !_halfResumed)
                {
                    if (at < 0 || at <= e.Report.HalfTimeAt) break;   // ilk yarıdaydım / devre arasındaydım: ekran devre arasına kendi gelir (▶ ile ikinci yarı)
                    _halfPause = true; _halfResumed = true;                 // ikinci yarıdaydım: devre arasını geçmiştim
                }
                if (e.ExtraTimeBreakPending && !_etResumed)
                {   // uzatma arası: aynı kural
                    if (at < 0 || at <= e.Report.EtStartSeconds) break;
                    _etPause = true; _etResumed = true;
                }
                if (e.ShootoutPending && !_soResumed)
                {   // atışlar: sıramı vermeden koptuysam ekran oraya gelince pencere yeniden açılır
                    if (at < 0 || at <= e.Report.ShootoutSeconds) break;
                    _soPause = true; _soResumed = true;
                }
                if (_my.Follow.Count > 0 && !StepAllowed(_my)) break;       // iki insanın maçı: rakibin bildirdiği sahiplik aşılmaz
                StepRunner(_my);
                if (AttentionHold()) break;                                  // kaldığım andan sonraki sakatlık / kırmızı kart: motor orada bekler
            }
            _quietApply = false;
            double seen = at >= 0 ? at : SeenOf(Boot.LocalSeat, _my);       // saniye bilinmiyorsa bildirdiğim sahipliğin başı
            _clock = Math.Max(0, Math.Min(seen, e.Time));
            _skipping = false; _hlEnd = _clock + 8; _hlChain = null;        // dönüşte 8 sn saha görünür, sonra seçili görünüm (HIGHLIGHTS / FULL MATCH)
        }

        /// <summary>Ekranın ulaştığı en ileri an (geri sarınca gösterim saati geride kalır): motor yeniden kurulurken bunun altına inilmez — görülmüş kısım değişmez.</summary>
        private double _seenMax;

        /// <summary>EKRANIN ANINA YENİDEN KURMA (karar): CONFIRM CHANGES'te, insan–yapay zekâ ve tek oyunculu maçta motor ekranın önündeyse (Lookahead) maç ekranın anına (geri sarıldıysa ekranın
        /// ulaştığı en ileri ana) yeniden kurulur — aynı motor nesnesi, aynı girdi ve seed, kayıtlı komutlar kendi sahipliklerinde (gün sonu tekrarı gibi; ekrana kadarki kısım birebir aynıdır). Onaylanan
        /// komut böylece motorun değil EKRANIN sıradaki sahipliğine damgalanır: değişiklik ekrandaki topa sahip olma bitince uygulanır (motorun önden koştuğu 25 sn beklenmez); motorun ekranın görmediği
        /// kısmı yeni komutla yeniden üretilir. Yapılmaz: iki insanın maçında ve maçta başka insan menajer varken (rakibin motoru benim bildirdiğim sahipliğe kadar koşmuş olabilir; kilit adım), devre
        /// arasında (komut devre adımının sahipliğine, hemen uygulanır), motor zaten ekranın sahipliğindeyse (dikkat duraklaması). Ekranın sahipliği bildirdiğim sahipliğin altındaysa da yapılmaz
        /// (izleyenler oraya kadar görmüştür). Süre maç kaydına (CMD REBUILD) ve oyun günlüğüne yazılır.</summary>
        private void RewindToScreen()
        {
            var r = _my; if (r == null || Spec || _finished || _lockstep || _takenOver || _intro || r.Follow.Count > 0) return;
            if (_halfPause && !_halfResumed || EtHold || SoHold || _soPause) return;   // aralarda ve atışlarda yeniden kurulmaz
            var e = r.Engine;
            double target = Math.Max(_clock, _seenMax);
            int dc = 0; var ch = e.Report.Chains;
            for (int i = ch.Count - 1; i >= 0; i--) if (ch[i].StartSecond <= target) { dc = ch[i].Index; break; }
            if (e.CurrentChain <= dc || dc < _declared || e.Time <= target) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int oldChain = e.CurrentChain; double oldTime = e.Time;
            e.Begin(r.Home, r.Away, r.Seed); e.Decisions.Clear(); e.PassLog.Clear();
            r.Applied.Clear(); r.AppliedAt.Clear(); r.Failed.Clear(); r.Waiting.Clear();
            _quietApply = true;
            int guard = 0;
            while (!e.Done && e.Time < target - 1e-6 && guard++ < 40000) { StepRunner(r); }
            ApplyNewCommands(r);
            _quietApply = false;
            // ekrana bağlı durum yeni üretime: dikkat duraklaması yeni olaylardan taranır, haylayt sahiplikleri yeni rapordakilerle değişir, ses karesi, yorum şeridi ve maç kaydı sayaçları
            _attnAt = -1; _attnSoftAt = -1; _attnIdx = e.Report.Events.Count;
            var nc = e.Report.Chains;
            MatchChain Re(MatchChain c) => c == null ? null : nc.FirstOrDefault(x => x.Index == c.Index);
            if (_hlChain != null) { _hlChain = Re(_hlChain); if (_hlChain == null) _hlEnd = Math.Max(_hlEnd, _clock + 2); }
            for (int i = 0; i < _hlLog.Count; i++) { var n = Re(_hlLog[i].chain); if (n != null) _hlLog[i] = (n, _hlLog[i].start); }
            _audioIdx = e.FrameIndexAfter(_clock);
            _logEvents = Math.Min(_logEvents, e.Report.Events.Count); _logTactics = Math.Min(_logTactics, e.Report.TacticLog.Count); _logDecisions = Math.Min(_logDecisions, e.Decisions.Count);
            RebuildEvents(true);
            long ms = sw.ElapsedMilliseconds;
            LogCmd($"REBUILD to {ClockText(e.Report, target, true)} in {ms} ms — engine was {ClockText(e.Report, oldTime, true)} (chain {oldChain}), now {ClockText(e.Report, e.Time, true)} (chain {e.CurrentChain})");
            SuperLig.Core.Data.GameLog.Event(World.Calendar.Today, $"maç ekranı (koltuk {Boot.LocalSeat}): motor ekranın anına yeniden kuruldu — {ms} ms, sahiplik {oldChain} → {e.CurrentChain}");
        }

        /// <summary>Sayfa hiç açılmadan motorları kurar — bugün maçı olmayan menajerin skor / seyir örneği (UIShell.EnsureWatchHost). Günün oynanmamış maçı yoksa false.</summary>
        public bool EnsureSetup()
        {
            if (_runners.Count == 0) { var c = base.MyClub; if (c == null) return false; Setup(c); }
            return _runners.Count > 0;
        }

        /// <summary>Seyir sayfasının kurulumu: izlenen maç kendi motoruyla (kare kayıtlı), ev sahibi sayfanın koşucusundaki girdi ve seed ile baştan oynatılıp şimdiki ana getirilir (kayıtlı komutlar sahipliğinde;
        /// kilit adımda izin verilen yere kadar); gösterim saati o maçın menajerinin ekranının olduğu andan başlar. Öteki koşucular ev sahibi sayfanınkilerdir (yalnız okunur).</summary>
        private void SetupSpectator()
        {
            var hr = _host?._runners.FirstOrDefault(x => x.Match.Key == _specMatch.Key);
            if (hr == null) return;   // maç bulunamadı (gün ilerledi): Build "No match today." yazar
            var r = new Runner { Match = hr.Match, Home = hr.Home, Away = hr.Away, Seed = hr.Seed, Engine = new MatchSim(World) { KeepFrames = true } };
            r.Follow.AddRange(hr.Follow);
            r.Engine.Begin(r.Home, r.Away, r.Seed);
            _runners.Add(r); _my = r; NoteInjections();
            foreach (var o in _host._runners) if (o != hr) _runners.Add(o);
            _declare = _lockstep = false; _fixedSpeed = false; _oppSeat = -1; _declared = -1;
            _halfPause = true; _halfResumed = true; _introDone = true; _etPause = _etResumed = _soPause = _soResumed = true;   // devre arası, uzatma arası, atıcı penceresi ve maç başı kartı seyircide yok: o maçın menajerini izler (devre arasında "Waiting for …")
            _full = false; _speedIdx = Speed1;   // seyircinin kendi görünüm / hız seçimi yok: menajerin ekranı izlenir; o kalmayınca haylaytlar, ×1 (kayıtlı seçim değişmez)
            double join = hr.Engine.Time;   // katılma anı: o maçı oynayan menajerlerin ekranının en gerisi (yoksa motorun geldiği yer)
            foreach (int sIdx in hr.Follow)
            {
                if (Session.MatchProgress(sIdx, hr.Match.Key) == int.MaxValue) continue;
                join = Math.Min(join, Session.MatchScreen(sIdx, hr.Match.Key, out double sc, out _) ? sc : SeenOf(sIdx, hr));
            }
            join = Math.Max(0, join);
            int guard = 0;
            while (!r.Engine.Done && r.Engine.Clock <= join + Lookahead && guard++ < 40000)
            {
                if (r.Follow.Count > 0 && !StepAllowed(r)) break;
                StepRunner(r);
            }
            _clock = Math.Min(join, r.Engine.Time); _paused = false; _status = null; _skipping = false; _hlEnd = _clock + 8; _hlChain = null;   // girişte 8 sn saha görünür, sonra seçili görünüm (HIGHLIGHTS / FULL MATCH)
            if (r.Engine.Done && _clock >= r.Engine.Report.EndSeconds) _finished = true;
            _specHalf = r.Engine.HalfTimeReached && _clock > r.Engine.Report.HalfTimeAt;
            _scene = new MatchScene(r.Engine);
        }

        /// <summary>Koltuğun o maçta bildirdiği ekran saniyesi; bildirim yoksa (yeni bağlandım) bildirdiği sahipliğin başı.</summary>
        private double SeenOf(int seat, Runner r)
        {
            int seen = Session.MatchClock(seat, r.Match.Key); if (seen >= 0) return seen;
            int prog = Session.MatchProgress(seat, r.Match.Key); var ch = r.Engine.Report.Chains;
            for (int i = ch.Count - 1; i >= 0; i--) if (ch[i].Index <= prog) return ch[i].StartSecond;
            return 0;
        }

        /// <summary>Seyir: izlenen maçı oynayan menajerin ekranının SpecDelay sn ÖNCEKİ hâli — an (pos) ve o andaki akış hızı (rate; 0 duruyor, &gt; SpecFast ileri sarıyor). Her koltuğun bildirimleri (an, hız)
        /// geliş anıyla izlenir; aynı hızla süren akışta geliş anı beklenen ana oturtulur (ağ / kare oynaması görüntüye yansımaz). İki insanın maçında gerideki ekran (eşitlikte maçını durdurmuş olan) izlenir.
        /// false: izlenecek menajer kalmadı (maçını bitirdi / çıktı / devredildi).</summary>
        private bool SpecFollow(long now, out double pos, out double rate, out int seat)
        {
            pos = double.MaxValue; rate = 0; seat = -1; if (_my == null) return false;
            string key = _my.Match.Key; long tau = now - (long)(SpecDelay * TimeSpan.TicksPerSecond);
            foreach (int sIdx in _my.Follow)
            {
                if (Session.MatchProgress(sIdx, key) == int.MaxValue) continue;
                if (!Session.MatchScreen(sIdx, key, out double c, out double r)) { c = SeenOf(sIdx, _my); r = 0; }   // tam an bildirilmemiş (yeni bağlandım): bildirdiği saniye, duruyor sayılır
                var tr = _trail[sIdx] ?? (_trail[sIdx] = new List<Sample>());
                var last = tr.Count > 0 ? tr[tr.Count - 1] : null;
                if (last == null) tr.Add(new Sample { At = now, Clock = c, Rate = r });
                else if (Math.Abs(c - last.Clock) > 1e-6 || Math.Abs(r - last.Rate) > 1e-6)
                {
                    long at = now;
                    if (last.Rate > 0 && c > last.Clock)
                    {   // menajer son bildirimden beri o hızla aktı: bildirimin "olması gereken" anı — gelişteki küçük oynama (≤ 0,2 sn) yok sayılır
                        long ideal = last.At + (long)((c - last.Clock) / last.Rate * TimeSpan.TicksPerSecond);
                        if (Math.Abs(ideal - now) <= TimeSpan.TicksPerSecond / 5) at = ideal;
                    }
                    if (at <= last.At) at = last.At + 1;
                    tr.Add(new Sample { At = at, Clock = c, Rate = r });
                }
                while (tr.Count >= 2 && tr[1].At <= tau) tr.RemoveAt(0);   // tr[0]: tau anında geçerli parça
                var s0 = tr[0]; double p = s0.Clock;
                if (tau > s0.At && s0.Rate > 0)
                {
                    double el = (tau - s0.At) / (double)TimeSpan.TicksPerSecond;
                    if (tr.Count < 2) el = Math.Min(el, s0.Rate > SpecFast ? 0.1 : SpecHold);   // sonraki bildirim gecikti: az sürülür, sonra beklenir
                    p = s0.Clock + s0.Rate * el;
                    if (tr.Count >= 2) p = Math.Min(p, Math.Max(s0.Clock, tr[1].Clock));   // sonraki bildirimin anı geçilmez
                }
                if (p < pos - 0.01 || p < pos + 0.01 && Session.MatchPaused(sIdx, key)) { pos = Math.Min(pos, p); rate = s0.Rate; seat = sIdx; }
            }
            return seat >= 0;
        }
        private string SeatManager(int seat) { var hc = World.GetHumanClub(seat); return hc == null ? "the manager" : string.IsNullOrEmpty(hc.ManagerName) ? hc.DisplayName : hc.ManagerName; }
        private string PlayStatus => _my == null ? "" : GameSession.CompetitionLabel(_my.Match.Competition) + (_skipping ? "  ▶▶" : "");
        /// <summary>Maçım şu an duruyor mu (öteki ekranlara bildirilir: MatchProgressCommand.Paused): ❚❚, başlama vuruşundan önce (ilk 11 kartı), devre arası, sakatlık / kırmızı kart duraklaması, geri sarma,
        /// maç ekranından ayrılma (oyuncu sayfası, EXIT — _away).</summary>
        private bool PausedNow => !_finished && (_paused || _intro || _rewinding || _away);
        /// <summary>Ekran durumum — duraklama, ekranın tam anı ve akış hızı — değişince hemen, yoksa yarım saniyede bir (dururken 3 sn'de bir: sonradan bağlanan da öğrensin) bildirilir (çevrimiçi, kendi maçım):
        /// rakibim (iki insanın maçı) durduğumu görür ("Waiting for <ben>…"), maçımı seyredenler ekranımı birebir izler; skor tablolarının dakikası da akıcı ilerler. _rate: o anki hız (Tick yazar).</summary>
        private void ReportScreen()
        {
            if (!_declare || _declared == int.MaxValue || _my == null) return;
            if (GameBootstrap.Instance == null || Session != _sess) return;   // oturum değişti (yeniden eşitleme) ya da oyun kapanıyor: bu sayfa artık geçersiz
            bool p = PausedNow; double rate = p ? 0 : _rate; long now = DateTime.UtcNow.Ticks;
            bool changed = p != _pauseSent || Math.Abs(rate - _rateSent) > 0.01 || WantSkip != _wantSent;   // ileri sarmaya hazır olmam / vazgeçmem de hemen bildirilir (iki insanın maçı: birlikte sarılır)
            if (!changed && now - _screenSentTicks < (rate > 0 ? ScreenEvery : 3 * TimeSpan.TicksPerSecond)) return;
            int sec = Math.Max(_seenSent, Math.Max(0, (int)_clock - 1)); _seenSent = sec;   // bir saniye geriden (ekranda henüz olmamış gol tablolara düşmesin — golü ReportSeenGoals bildirir)
            SendProgress(Math.Max(_declared, 0), sec);
        }
        /// <summary>İlerleme bildirimi: sahiplik (kilit adım) + ekran saniyesi (skor tabloları) + o anki ekran durumu (duraklama, tam an, hız). Yankısı beklenmez (Boot.Post): istemcide her bildirim
        /// ekranı host'a gidiş-dönüş boyunca durdurmaz.</summary>
        private void SendProgress(int chain, int second)
        {
            if (Boot.HostStalled) return;   // host'a bağlantı koptu / takıldı: bildirim gönderilmez (ekran donmasın; bağlantı dönünce olağan bildirimler sürer)
            _pauseSent = PausedNow; _rateSent = _pauseSent ? 0 : _rate; _wantSent = WantSkip; _screenSentTicks = DateTime.UtcNow.Ticks;
            Boot.Post(new MatchProgressCommand { MatchKey = _my.Match.Key, Chain = chain, Clock = second, Paused = _pauseSent, ScreenMs = (int)Math.Round(Math.Max(0, _clock) * 1000), Rate = (float)_rateSent, Want = _wantSent });
        }
        /// <summary>İki insanın maçı: rakip maçını durdurdu ve ekranım onun durduğu ana geldi (ya da saati bilinmiyor) — ben de beklerim (ikimiz aynı anı izleriz).</summary>
        private bool HeldByOpponent()
        {
            if (!_lockstep || _oppSeat < 0 || _my == null) return false;
            string key = _my.Match.Key; if (!Session.MatchPaused(_oppSeat, key)) return false;
            if (Session.MatchScreen(_oppSeat, key, out double os, out _)) return _clock >= os;   // ekranının tam anı
            int oc = Session.MatchClock(_oppSeat, key);
            return oc < 0 || _clock >= oc;
        }

        // ---------- Kilit adım (çevrimiçi) ----------
        // Her insan kendi maçının motor ilerlemesini bildirir (MatchProgressCommand: "bu sahipliğe girdim, bu ve altı için başka komutum yok"). Diğer bilgisayarlar o maçı canlı
        // hesaplarken bildirilen sahipliğin ötesine geçmez — komutlar bildirimden önce gönderildiğinden ve bildirilmiş sahipliğin altına damgalanmadığından (StampChain) herkes aynı komutu aynı
        // sahiplikte uygular: LATEST SCORES'taki insan maçları her bilgisayarda aynı akar (eskiden herkes insan maçlarını kendi hızında hesaplıyor, rakibin değişikliği geç gelince maç dallanıyordu).
        // İnsan–AI maçında bildirilen sahiplik EKRANIN sahipliğidir (izleyen, menajerin gördüğü dakikanın ötesini görmez; motorun önden koştuğu kısım gizli kalır); iki insanın maçında motorun
        // sahipliğidir (ekran sahipliğiyle iki taraf birbirini sonsuza dek beklerdi) ve iki motor karşılıklı bekler; hızlı izleyen 25 sn'lik payı bitince "Waiting for <rakip>" görür. Maç bitince sonsuz bildirilir; iki insanın maçında EXIT'te de (rakip beklemesin,
        // sonra komut verilemez); insan–AI maçında EXIT'te bildirilmez (izleyenler dönüşe kadar o maçta bekler, komut hakkı sürer). KOPAN KOLTUK (karar: kopan beklenir): maçtayken kopan menajer dönene kadar herkesin maç ekranı bekler (NetHold — "X dropped — waiting for them to reconnect…"); kendiliğinden devralma yoktur.
        // Devralmaya yalnız host karar verir (LET THE AI TAKE OVER → NetHost.TakeoverMissing → koltuk adına MatchTakeover: ilerlemesi sonsuz olur → kimse beklemez; maç kaydına Kind 5 girer) — motor o takımı o sahiplikten AI gibi
        // yönetir (ApplyTakeover), herkeste aynı. Kopan menajerin kendi ekranı: bağlantı kopunca maçı durur, oyun kendiliğinden yeniden bağlanır; dönünce (yeni anlık görüntü) maç sayfası host'un bildiği son saniyesinden
        // açılır (ResumeMine) ve sürer. Maçı devredildiyse baştan izleyebilir; komutları reddedilir (TakenOverMessage). Çevrimdışı oyunda devre dışı.
        private bool _declare, _lockstep; private int _oppSeat = -1; private int _declared = -1; private bool _waitShown;
        private readonly HashSet<int> _offline = new HashSet<int>();   // bu karede bağlı olmayan koltuklar (yalnız durum yazısı için: "X dropped — waiting…"; kopan dönene ya da host maçını devredene kadar beklenir)
        private void SetupLockstep()
        {
            _declare = _lockstep = false; _oppSeat = -1; _declared = -1;
            _fixedSpeed = false;
            if (Spec) return;
            if (_my != null && HomeClub is Club fh && AwayClub is Club fa && fh.IsHuman && fa.IsHuman)
            {
                var fo = fh.Id == MyClub.Id ? fa : fh;
                _fixedSpeed = !Session.CaretakerMatch(_my.Match, fo);   // insan–insan maçı: ×1 (rakip vekildeyse serbest)
                if (_fixedSpeed) _speedIdx = Speed1;
            }
            if (_my == null || !Boot.Networked) return;
            _declare = true;
            if (_resumed) _declared = _resumeProg;   // yeniden bağlandım: host'a bildirdiğim sahiplik geçerli — komutlar onun üstüne damgalanır (StampChain)
            var h = HomeClub; var a = AwayClub;
            var oppClub = h != null && a != null ? (h.Id == MyClub.Id ? a : h) : null;
            bool oppAi = oppClub != null && Session.CaretakerMatch(_my.Match, oppClub);   // rakip vekilde (maçı baştan yapay zekâ oynar): insan–AI maçı gibi (ekran sahipliği bildirilir, beklenecek kimse yok)
            if (h != null && a != null && h.IsHuman && a.IsHuman && !oppAi && _my.Follow.Count > 0) { _oppSeat = _my.Follow[0]; _lockstep = true; }
            Declare(_resumed && !_lockstep ? DisplayChain() : _my.Engine.CurrentChain);   // dönüşte insan–AI maçında ekranımın sahipliği (motor Lookahead kadar öndedir)
        }
        /// <summary>Ekranın gösterdiği anın sahipliği (başlangıç saniyesi ≤ gösterim saati olan son sahiplik; henüz yoksa 0).</summary>
        private int DisplayChain()
        {
            int idx = 0; var ch = _my.Engine.Report.Chains;
            for (int i = ch.Count - 1; i >= 0; i--) if (ch[i].StartSecond <= _clock) { idx = ch[i].Index; break; }
            int hc = _my.Engine.HalfChain;
            if (hc > 0 && !_halfResumed) idx = Math.Min(idx, hc - 1);   // devre arasını geçmedim: ikinci yarının sahipliği bildirilmez (başlama vuruşunun sahipliği devre adımında başlar — bildirilirse izleyenler devre arası komutlarımı beklemeden ilerler, komutlar da bir sahiplik geç damgalanır)
            else if (_halfResumed && idx < hc) idx = hc;   // ikinci yarıya geçtim: en az devre arasının (boş) sahipliği — izleyenler devre arasını benimle geçer (ilk yarının son sahipliği ikinci yarıya sarkabilir)
            int ec = _my.Engine.ExtraTimeChain, pc = _my.Engine.ShootoutChain;   // uzatma arası ve atışlar: aynı kural
            if (ec > 0 && !_etResumed) idx = Math.Min(idx, ec - 1); else if (_etResumed && ec > 0 && idx < ec) idx = ec;
            if (pc > 0 && !_soResumed) idx = Math.Min(idx, pc - 1); else if (_soResumed && pc > 0 && idx < pc) idx = pc;
            return idx;
        }
        /// <summary>Komutun damgalanacağı sahiplik: motorun sıradaki sahipliği, ama bildirilmiş sahipliğin altına inmez.</summary>
        private int StampChain(MatchSim e) => Math.Max(e.HalfBreakPending && HalfHold || EtHold || SoHold ? e.CurrentChain : e.NextChain, _declared + 1);   // uzatma arası / atışlar: aynı kural (aranın sahipliği)   // devre arası: motor devre adımında bekliyor — komut o sahiplikle (ikinci yarı başlamadan uygulanır)
        private bool CommandsLocked => _declare && _declared == int.MaxValue || _takenOver || Spec;
        private string LockedMessage => _takenOver ? GameSession.TakenOverMessage : "You left the match — no more changes.";
        /// <summary>Benim maçım yapay zekâya devredildi (çevrimdışıyken; Kind 5 kaydı): komut yok, bildirim yok.</summary>
        private bool _takenOver;
        private int _declareLost = -1;   // bağlantı takılıyken gönderilemeyen en yüksek sahiplik bildirimi (Tick yeniden dener)
        private bool _netHeld; private Button _aiBtn;
        /// <summary>BAĞLANTI BEKLEMESİ var mı ve durum yazısı: (1) host'a bağlantım koptu — "Connection lost — reconnecting…" (UIShell kendiliğinden yeniden bağlanır); (2) bağlantım takıldı (host NetStallSeconds'tır
        /// sessiz) — "Connection problem — waiting for the host…"; (3) maçtaki bir menajer koptu (GameBootstrap.MissingAtMatch) — "X dropped — waiting for them to reconnect…". canHandOver: (3) ve ben host'um —
        /// LET THE AI TAKE OVER düğmesi görünür (devralmaya yalnız host karar verir).</summary>
        private bool NetHold(out string text, out bool canHandOver)
        {
            text = null; canHandOver = false;
            if (Boot.HostLost) { text = "Connection lost — reconnecting…"; return true; }
            if (!Boot.Networked) return false;
            if (Boot.HostStalled) { text = "Connection problem — waiting for the host…"; return true; }
            var miss = Boot.MissingAtMatch(); if (miss.Count == 0) return false;
            text = $"{string.Join(", ", miss.Select(SeatManager))} dropped — waiting for them to reconnect…";
            canHandOver = Boot.Net == GameBootstrap.NetMode.Host && Boot.Host != null;
            return true;
        }
        /// <summary>Host kararı: maçtayken kopmuş menajerlerin maçını yapay zekâ bitirir (onay sorar; NetHost.TakeoverMissing → MatchTakeoverCommand herkeste).</summary>
        private void AskHandOver()
        {
            if (Boot.Net != GameBootstrap.NetMode.Host || Boot.Host == null) return;
            var miss = Boot.MissingAtMatch(); if (miss.Count == 0) return;
            UIShell.Instance.Confirm("Hand over to the AI", $"Let the assistant finish the match for {string.Join(", ", miss.Select(SeatManager))}?", "", () => Boot.Host.TakeoverMissing(), "Hand over", "Keep waiting");
        }
        private void Declare(int chain)
        {
            if (!_declare || chain <= _declared) return;
            if (Boot.HostStalled) { if (chain > _declareLost) _declareLost = chain; return; }   // gönderilemez: bildirilmiş sayılmaz, bağlantı dönünce yeniden denenir (Tick)
            _declared = chain;
            int sec = Math.Max(0, (int)_clock - 1);   // bir saniye geriden: aynı saniyenin içindeki, ekranda henüz olmamış gol görünmesin (golü ReportSeenGoals bildirir)
            SendProgress(chain, Math.Max(sec, _seenSent));
            if (sec > _seenSent) _seenSent = sec;
        }
        /// <summary>Ekranımın kendi maçımdaki saniyesi öteki bilgisayarlara bildirilir (MatchProgressCommand.Clock): onların skor tabloları maçımı bu ana kadar gösterir — gol önce benim ekranımda olur, sonra
        /// tablolara düşer (karar: motorlar bildirdiğim sahipliğin sonuna kadar önden hesapladığından gol LATEST SCORES'a ve maç ekranındaki skor şeridine 3–5 sn erken yansıyordu). Her sahiplik bildirimiyle,
        /// ekranım bir golü geçince ve devre arasında gönderilir.</summary>
        private int _seenSent = -1, _seenIdx;
        private void ReportClock(int second)
        {
            if (!_declare || _declared == int.MaxValue || second <= _seenSent) return;
            _seenSent = second;
            SendProgress(Math.Max(_declared, 0), second);
        }
        private void ReportSeenGoals()
        {
            if (!_declare || _declared == int.MaxValue) return;
            var ev = _my.Engine.Report.Events; int upTo = -1;
            for (; _seenIdx < ev.Count && ev[_seenIdx].At <= _clock && !(ev[_seenIdx].IsGoal && GoalShownAt(ev[_seenIdx]) > _clock); _seenIdx++) if (ev[_seenIdx].IsGoal) upTo = Math.Max(upTo, ev[_seenIdx].Second);   // gol: top ağa girince
            if (upTo >= 0) ReportClock(Math.Max(upTo, (int)_clock));
        }
        /// <summary>Öteki maçın bu ekranda gösterilecek anı (maç saniyesi; skor şeridi, canlı tablo ve LATEST SCORES aynı kuralı kullanır): o maçı ekranında izleyen her menajerin bildirdiği saniyenin
        /// en küçüğü (maçını bitiren / devredilen sayılmaz; bildirim yoksa bildirdiği sahipliğin başı) — ve kendi maçım sürerken kendi ekranımın saatini geçmez. İzleyeni olmayan maç (yapay zekâ maçı,
        /// menajerleri bitirmiş maç): kendi ekranımın saati; maçım da bittiyse bitmiş maçın tamamı.</summary>
        private double RevealTime(Runner r)
        {
            if (Session.DayEndPending) return double.MaxValue;   // herkes CONTINUE dedi, gün sonu işleniyor: bütün maçlar bitti — FT (oturum o anda maç ilerlemelerini sildiğinden izlenen maçlar son bildirilen dakikaya dönüyordu: "90+6'")
            if (r == _my) return _clock;
            if (Spec && r.Mine) return double.MaxValue;   // seyirde: kendi (bitmiş) maçım tam skoruyla
            bool free = _finished || Spec;   // seyirde öteki maçlar izlenen maçın saatine bağlı değil (ev sahibi sayfada maçım bitmişti)
            double mine = free ? double.MaxValue : _clock, t = double.MaxValue; bool watched = false;
            foreach (int sIdx in r.Follow)
            {
                int prog = Session.MatchProgress(sIdx, r.Match.Key);
                if (prog == int.MaxValue) continue;
                watched = true;
                t = Math.Min(t, SeenOf(sIdx, r));
            }
            if (watched) return Math.Min(mine, t);
            if (free && (Spec ? _host._my == null : _my == null)) return double.MaxValue;   // bugün maçım yok: yapay zekâ maçları hesaplandıkça görünür (dakikaları birlikte ilerler — FinishOthers, bütçeli)
            return r.Engine.Done && free ? double.MaxValue : _clock;
        }
        /// <summary>Bu maçı oynayan her insan bu sahipliğe geldi mi — motor bu sahiplikte adım atabilir. Kopan koltuk da beklenir: host devralma komutunu üretince ilerlemesi sonsuz olur ve bekleme biter
        /// (eskiden kopan atlanıyordu: izleyenler devralma komutu gelmeden ileri koşuyor, canlı görüntü resmî sonuçtan sapıyordu).</summary>
        private bool StepAllowed(Runner r)
        {
            foreach (int sIdx in r.Follow) if (Session.MatchProgress(sIdx, r.Match.Key) < r.Engine.CurrentChain) return false;
            return true;
        }
        /// <summary>Kontrol şeridindeki seyirci yazısı ("Attendance 52,341", saat yazı tipiyle): yatayda maç saatinin tam altına ortalanır; sağdaki düğmelerin üstüne binecekse onların soluna kayar.
        /// Durum yazısı (soldaki) seyirci yazısına kadar uzanır, sığmazsa "…" ile kesilir. Her karede çağrılır; konum yalnız değişince yazılır (yerleşim boşuna yenilenmez).</summary>
        private void PlaceAttendance()
        {
            if (_ctl == null || _status == null || _ctl.panel == null) return;
            var cr = _ctl.worldBound; if (float.IsNaN(cr.width) || cr.width <= 0) return;
            float rightStart = cr.width - 8;   // sağdaki ilk görünür düğmenin sol kenarı (şerit içinde)
            bool after = false;
            foreach (var ch in _ctl.Children())
            {
                if (ch == _ctlSpacer) { after = true; continue; }
                if (!after || ch == _ctlAtt || ch.resolvedStyle.display == DisplayStyle.None) continue;
                rightStart = ch.worldBound.xMin - cr.xMin - ch.resolvedStyle.marginLeft; break;
            }
            float statusLeft = _status.worldBound.xMin - cr.xMin, limit = rightStart;
            if (_ctlAtt != null && _ctlAtt.resolvedStyle.display != DisplayStyle.None && _clockLbl != null)
            {
                float w = _ctlAtt.layout.width; if (float.IsNaN(w) || w <= 0) return;
                float left = Math.Min(_clockLbl.worldBound.center.x - cr.xMin - w / 2, rightStart - 16 - w);
                left = Math.Max(left, statusLeft);
                if (float.IsNaN(_attLeft) || Math.Abs(_attLeft - left) > 0.5f) { _attLeft = left; _ctlAtt.style.left = left; }
                limit = left;
            }
            float maxW = Math.Max(40, limit - 16 - statusLeft);
            if (float.IsNaN(_statusMax) || Math.Abs(_statusMax - maxW) > 0.5f) { _statusMax = maxW; _status.style.maxWidth = maxW; }
        }
        /// <summary>Beklenen koltuk kopuksa durum yazısı ("X dropped — waiting for them to reconnect…"), değilse "Waiting for X…".</summary>
        private string WaitText(Runner r)
        {
            foreach (int sIdx in r.Follow)
                if (Session.MatchProgress(sIdx, r.Match.Key) < r.Engine.CurrentChain)
                {
                    var hc = World.GetHumanClub(sIdx); string who = hc == null ? "the other manager" : string.IsNullOrEmpty(hc.ManagerName) ? hc.DisplayName : hc.ManagerName;
                    return _offline.Contains(sIdx) ? $"{who} dropped — waiting for them to reconnect…" : $"Waiting for {who}…";
                }
            return "";
        }
        private void RefreshOffline()
        {
            _offline.Clear(); if (!Boot.Networked) return;
            foreach (var l in Boot.Lobby()) if (!l.Connected) _offline.Add(l.Seat);
        }
        // ---------- Ekran eşitlemesi (çevrimiçi, iki insanın maçı) ----------
        // Kilit adım yalnız MOTORLARI bağlar (aynı komut aynı sahiplikte); ekranlar motorun Lookahead (25 sn) payı içinde serbestti: geri saran (artık bu maçlarda geri sarma yok), takılan ya da haylaytı önce biten taraf yüzünden
        // bir ekran ötekinin 15–20 sn önünde gidebiliyordu (golü biri önce görüyordu). Karar: iki menajerin ekranı AYNI ANI gösterir. Her uç ekranının tam anını ve hızını zaten bildirir
        // (MatchProgressCommand.ScreenMs / Rate — seyirciler için); rakibin anı son bildirimden hızıyla sürülerek kestirilir (OppEst) ve:
        //  · ÖNDEKİ BEKLER: ekranım rakibin MatchSyncLead sn önüne geçince saatim durur (motor ve bildirimler sürer), yarısının altına inince sürer; 1 sn'den uzun beklemede "Waiting for <rakip>…".
        //  · GERİDEKİ YETİŞİR: rakibin MatchSyncSoft sn gerisindeysem ve rakip akıyorsa × MatchSyncCatchUp hızla oynarım (yarısına inince olağan hız). Rakip beni bekliyorsa (duruyor) olağan hızda izlerim.
        //  · BİRLİKTE İLERİ SARILIR: haylaytım bitince ileri sarmaya HAZIR olurum (Want) ama rakip de hazır olana kadar sahayı izlemeyi sürdürürüm; ikisi de hazırken sarılır. Sararken rakip bir
        //    haylayta girerse (ya da durursa) onun anını geçemem: geçtiysem o ana dönerim (sararken saha boştu — bir şey kaçmadı) ve onunla izlerim — iki ekranın haylaytlarının birleşimi gösterilir.
        //    Gösterilecek haylaytım yokken rakip MatchSyncJump sn'den çok ilerideyse onun anına ileri sararım (takılma sonrası yetişme).
        // Rakip maçını bitirdi / çıktı / devredildiyse (ilerlemesi sonsuz) eşitleme biter. Bu maçlarda görünüm HIGHLIGHTS'tır (FULL MATCH seçilemez — EffFull) ve geri sarma (◀◀) kapalıdır.
        private double _oppC, _oppR; private long _oppAt, _syncHoldAt; private bool _oppHas, _syncHold, _syncFast, _syncShown, _wantSent;
        private bool SyncOn => !Spec && _lockstep && _oppSeat >= 0 && _my != null && !_finished && !_takenOver && Session.MatchProgress(_oppSeat, _my.Match.Key) != int.MaxValue;
        /// <summary>Görünüm: insan–insan maçında (hız gibi) sabit — HIGHLIGHTS; FULL MATCH seçilemez (karar: iki ekran aynı anı gösterir; ×1 tam maç bir saatten uzun sürer). Kayıtlı seçim değişmez.</summary>
        private bool EffFull => _full && !_fixedSpeed;
        /// <summary>İleri sarmaya hazırım (rakibe bildirilir — MatchProgressCommand.Want): HIGHLIGHTS görünümünde gösterilen haylayt yok (bitti) ya da ileri sarıyorum.</summary>
        private bool WantSkip => !Spec && !EffFull && !_finished && _my != null && (_skipping || _hlEnd < 0);
        /// <summary>Rakibin son ekran bildirimi geliş anıyla saklanır (an ya da hız değişince yeni bildirim sayılır).</summary>
        private void SyncRead(long now)
        {
            if (Spec || !_lockstep || _oppSeat < 0 || _my == null) return;
            if (!Session.MatchScreen(_oppSeat, _my.Match.Key, out double c, out double r)) return;
            if (_oppHas && Math.Abs(c - _oppC) < 1e-6 && Math.Abs(r - _oppR) < 1e-6) return;
            _oppC = c; _oppR = r; _oppAt = now; _oppHas = true;
        }
        /// <summary>Rakibin ekranının şimdiki anı (kestirim): son bildirimi + hızı × geçen süre (bildirim gecikirse en çok SpecHold sn, ileri sarmada 0,1 sn sürülür); duruyorsa bildirdiği an.</summary>
        private double OppEst(long now)
        {
            if (_oppR <= 0 || Session.MatchPaused(_oppSeat, _my.Match.Key)) return _oppC;
            double el = Math.Max(0, (now - _oppAt) / (double)TimeSpan.TicksPerSecond);
            return _oppC + _oppR * Math.Min(el, _oppR > SpecFast ? 0.1 : SpecHold);
        }
        /// <summary>Rakip ileri sarıyor ya da sarmaya hazır.</summary>
        private bool OppSkips => Session.MatchWant(_oppSeat, _my.Match.Key) || _oppHas && _oppR > SpecFast;
        /// <summary>İleri sarabilir miyim: eşitleme yoksa her zaman; varsa rakip de sarıyor / hazırsa ya da MatchSyncJump sn'den çok ilerideyse (onun anına kadar).</summary>
        private bool CanSkip(long now) => !SyncOn || OppSkips || _oppHas && OppEst(now) - _clock > GameConfig.Current.MatchSyncJump;
        /// <summary>Saatimin bu karedeki çarpanı: 0 bekle (öndeyim) · 1 olağan · MatchSyncCatchUp yetiş (gerideyim, rakip akıyor). Eşikler geçişlidir (bildirim oynamasında aç-kapa yapmaz).</summary>
        private double SyncFactor(long now)
        {
            if (!SyncOn || !_oppHas || _skipping) { _syncHold = _syncFast = false; return 1; }
            var c = GameConfig.Current; double lead = Math.Max(0.2, c.MatchSyncLead), soft = Math.Max(0.05, Math.Min(c.MatchSyncSoft, lead));
            double gap = _clock - OppEst(now);   // + öndeyim · − gerideyim
            if (_syncHold) { if (gap < lead / 2) _syncHold = false; }
            else if (gap >= lead) { _syncHold = true; _syncHoldAt = now; }
            bool oppLive = _oppR > 0 && _oppR <= SpecFast && !Session.MatchPaused(_oppSeat, _my.Match.Key);
            if (_syncFast) { if (!oppLive || gap > -soft / 2) _syncFast = false; }
            else if (oppLive && gap <= -soft) _syncFast = true;
            return _syncHold ? 0 : _syncFast ? Math.Max(1, c.MatchSyncCatchUp) : 1;
        }
        /// <summary>İleri sarmadan sahaya dönüş (rakibin canlı anına gelindi): saha geçişsiz yerleşir, gösterilen haylayt yok (ileri sarmaya hazırım — rakip de hazır olunca yeniden sarılır).</summary>
        private void LeaveSkip()
        {
            _skipping = false; _hlChain = null; _hlEnd = -1;
            _scene.Update(_clock, 100); _audioIdx = _my.Engine.FrameIndexAfter(_clock); MatchAudio.Instance?.SetQuiet(false);
            if (_status != null && !_paused) _status.text = GameSession.CompetitionLabel(_my.Match.Competition);
        }
        /// <summary>İleri sararken rakibin anını geçtim: saat o ana döner (devrenin başından geriye gitmez); yorum şeridi ve işaretler o saate göre yeniden kurulur.</summary>
        private void SnapBack(double t)
        {
            var e = _my.Engine; double floor = PeriodStart(e, _clock);   // bölümün başının gerisine dönülmez (ikinci yarı, uzatmanın yarıları, atışlar)
            _clock = Math.Max(floor, Math.Min(_clock, t));
            _rpDone.RemoveWhere(x => x > _clock); if (_rpAt > _clock) _rpAt = -1;
            RebuildEvents();
        }

        private string OppManagerName { get { var opp = MyHome ? AwayClub : HomeClub; return string.IsNullOrEmpty(opp?.ManagerName) ? opp?.DisplayName ?? "the other manager" : opp.ManagerName; } }

        private bool MyHome => _my.Match.HomeClubId == MyClub.Id;
        private int MyTeam => MyHome ? 0 : 1;
        private Club HomeClub => World.GetClub(_my.Match.HomeClubId);
        private Club AwayClub => World.GetClub(_my.Match.AwayClubId);

        // =====================================================================
        // Maç başı: sahaya çıkış yürüyüşü YOK — saha üstünde İLK 11 KARTI (iki takımın taktik yerleşimi, Tactics sayfasındaki diziliş sahası gibi: büyük kartlar numara · yer, soyad; altında yedekler,
        // en altta seyirci büyük yazıyla, küçükten büyüyerek gelir ve kalır); müzik StreamingAssets/Audio/walkout.mp3. Kart açıkken arkadaki saha oyuncuları (daire + ad) ve alt şeritteki ilk 11 gizlidir —
        // isimler iki kez görünmez. Maç kendiliğinden başlamaz: ▶ başlama vuruşuna geçer. EXIT sonrası dönüşte yeniden çıkmaz (_introDone).
        // YARIŞMA SEREMONİSİ (MatchAudio.IntroName — Premier League, Champions League, Europa League, FA Cup; hazırlık maçında ve Championship'te yok; ne ikonu ne müziği olan yarışmada yok): önce yarışmanın ikonu (StreamingAssets/<ad>.png; dosya yoksa yarışmanın adı) sahanın ortasında küçükten büyüyerek gelir
        // (MatchIntroIconGrow sn; MatchIntroIconHold sn kalır, sonra MatchIntroIconFade sn'de MatchIntroIconExit katına büyüyerek ekrandan çıkar; boyu sahanın MatchIntroIconSize katı) ve yarışmanın müziği başlar (MatchAudio.IntroMusicName: Champions League start.mp3, Europa League Europa.mp3, öbürleri <ad>.mp3) — ikon müzik
        // DUYULMAYA BAŞLADIKTAN MatchIntroIconDelay sn sonra çıkar (MatchAudio.IntroStartedAt: çalma anı + parçanın yavaş girişi; dosya yoksa ya da IntroWaitMax sn'de başlamadıysa beklemez) ve MatchIntroIconFrom
        // boyundan yavaşça (yumuşak başlayıp yumuşak biten eğri, taşma yok) tam boya büyür; sonra ilk 11 kartı
        // BOŞ açılır ve oyuncular tek tek yazılır — kaleciden forvete, soldan sağa, iki takım aynı anda, MatchIntroCardStep sn'de bir oyuncu; sonra yedekler tek tek (MatchIntroSubStep), MatchIntroAttDelay sn sonra seyirci. ▶ seremoni bitince açılır (IntroReady).
        // Bütün seremoni Premier League'de yaklaşık 32 sn sürer (müziğin girişi ~1,7 · bekleme 2,0 · ikon 4,5 + 0,5 + 2,5 · kadro 12,0 + yedekler · seyirci 1,0 + 1,1); oyuncu kartları 1,1 kat boyda (LineupCardScale).
        // =====================================================================
        private bool _intro, _introDone, _introReady; private double _introT; private VisualElement _lineupCard; private Label _attLbl;   // _introReady: seremoni bitti (seyirci yazısı oturdu) — ▶ ancak bundan sonra açılır
        private VisualElement _introIcon; private List<(double at, List<VisualElement> els)> _introSeq; private int _introShown; private double _seqT0, _attT0, _iconT0 = -1;
        private const double IntroWaitMax = 12.0;   // ikon müziğin duyulmasını en çok bu kadar bekler (yalnız arayüz)
        private readonly List<(VisualElement el, double t0)> _introPop = new List<(VisualElement, double)>();   // belirmekte olan öğeler (kart, yedek, arma) ve belirmeye başladıkları an
        private const double PopSec = 0.20;   // oyuncu kartının belirme süresi (yalnız arayüz)
        private const float LineupCardScale = 1.1f;   // ilk 11 kartındaki oyuncu kartlarının boyu (yalnız arayüz): seremonide 1,1 katına büyüyerek belirir, seremonisiz kartta da 1,1 kat
        private static readonly Dictionary<string, Texture2D> IntroTex = new Dictionary<string, Texture2D>();
        /// <summary>Yarışma ikonu: StreamingAssets/&lt;ad&gt;.png (ya da .jpg); yoksa null (yarışmanın adı yazılır). Bir kez okunur.</summary>
        private static Texture2D IntroIcon(string name)
        {
            if (IntroTex.TryGetValue(name, out var cached)) return cached;
            Texture2D tex = null;
            try
            {
                foreach (var ext in new[] { ".png", ".jpg" })
                {
                    string path = System.IO.Path.Combine(Application.streamingAssetsPath, name + ext);
                    if (!System.IO.File.Exists(path)) continue;
                    tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (!tex.LoadImage(System.IO.File.ReadAllBytes(path))) { UnityEngine.Object.Destroy(tex); tex = null; } else { tex.filterMode = FilterMode.Bilinear; tex.wrapMode = TextureWrapMode.Clamp; }
                    break;
                }
            }
            catch (Exception) { tex = null; }
            IntroTex[name] = tex; return tex;
        }
        private const double AttDelay = 0.5, AttGrow = 1.1;   // seyirci yazısı: 0,5 sn sonra 1,1 sn'de %15'ten tam boya (hafif taşıp oturur)

        private void StartIntro()
        {
            var e = _my.Engine;
            if (!e.Live(0).Any(x => x.OnPitch) || !e.Live(1).Any(x => x.OnPitch)) { _introDone = true; return; }
            _intro = true; _introT = 0; _paused = true; SetPlayIcon(false);
            _introReady = false; _pauseBtn?.SetEnabled(false); _rewBtn?.SetEnabled(false);   // seremoni bitmeden ▶ ve ◀◀ kapalı (gri); EXIT açık
            _scene.Update(_clock, 100); ApplyScene();   // oyuncular başlama yerlerinde (kart kalkınca görünür; kart açıkken gizli — ApplyScene)
            if (_ball != null) { _ball.style.display = DisplayStyle.None; _ballShadow.style.display = DisplayStyle.None; }
            IntroStage(true);   // yalnız saha: yan sütunlar, yorum şeridi ve alt şeritteki ilk 11 kartları görünmez; gövde çim yeşili
            MatchAudio.Instance?.SetQuiet(true);
            _introIcon = null; _introSeq = null; _introShown = 0; _seqT0 = 0; _attT0 = 0; _iconT0 = -1; _introPop.Clear();
            var kind = _my.Match.Competition; string comp = MatchAudio.IntroName(kind), music = MatchAudio.IntroMusicName(kind);
            if (comp != null && IntroIcon(comp) == null && !MatchAudio.IntroMusicExists(music)) comp = null;   // yarışmanın ne ikonu ne müziği var (dosyası konmamış): seremonisiz
            if (comp == null) { MatchAudio.Instance?.PlayWalkout(); ShowLineupCard(); return; }
            MatchAudio.Instance?.PlayIntro(music);
            ShowIntroIcon(comp);
        }

        /// <summary>Maç başı sahnesi (seremoni ve ilk 11 kartı): ekranda yalnız saha kalır — sol ve sağ sütun (rakip dizilişi, MATCH STATS, LATEST SCORES, puan tablosu), yorum şeridi,
        /// alt şeritteki ilk 11 kartları ve üst şeritteki seyirci yazısı (kartın seyirci yazısıyla birlikte gelir — IntroTick) görünmez; yerleri korunur (sahanın boyu oynamaz). Gövde çim yeşili olur (USS .mp-body.mp-stage), saha ekranın ortasına iner, iki yanda armalar (StageLayout). ▶ / EXIT ile hepsi yerine döner.</summary>
        private void IntroStage(bool on)
        {
            foreach (var el in new[] { _leftCol, _rightCol, _comm, _bench, _ctlAtt }) if (el != null) el.style.visibility = on ? Visibility.Hidden : Visibility.Visible;
            _body?.EnableInClassList("mp-stage", on);   // sınıf adı "intro" olamaz: açılış ekranının .intro kuralı (position: absolute, tam sayfa) gövdeyi akıştan çıkarır
            if (on) { StageLayout(); return; }
            if (_centre != null) _centre.style.translate = new Translate(new Length(0), new Length(0));
            for (int t = 0; t < 2; t++) { _stageBadge[t]?.RemoveFromHierarchy(); _stageBadge[t] = null; }
        }

        /// <summary>Maç başı sahnesi: iki kulübün arması sahanın iki yanında — solda ev sahibi, sağda deplasman (yan sütunların yerinde); boy ve yer StageLayout'ta. Seremonide ilk 11 kartıyla birlikte belirir.</summary>
        private void ShowStageBadges(bool pop)
        {
            for (int t = 0; t < 2; t++) { _stageBadge[t]?.RemoveFromHierarchy(); _stageBadge[t] = null; }
            if (_body == null || !_intro) return;
            for (int t = 0; t < 2; t++)
            {
                var box = new VisualElement { pickingMode = PickingMode.Ignore }; box.AddToClassList("mp-stage-badge"); box.userData = 0f;
                _body.Add(box); _stageBadge[t] = box;
                if (pop) { box.style.opacity = 0; box.style.scale = new Scale(new Vector3(0.5f, 0.5f, 1)); _introPop.Add((box, _introT)); }
            }
            StageLayout();
        }

        /// <summary>Maç başı sahnesinde saha ekranın dikey ortasına iner (orta sütun aşağı kaydırılır, gövdeden taşmaz — en çok yorum şeridinin boyu kadar);
        /// armalar sahayla aynı yükseklikte, yan sütunların yerinde ortalanır. Boy: yan sütun eninin yarısı ya da saha boyunun %26'sı (küçüğü).</summary>
        private void StageLayout()
        {
            if (!_intro || _body == null || _centre == null || _pitch == null || _body.panel == null) return;
            float screenH = _body.panel.visualTree.layout.height, bodyH = _body.layout.height, ph = _pitch.layout.height, top = _body.worldBound.yMin;
            if (float.IsNaN(screenH) || float.IsNaN(bodyH) || float.IsNaN(ph) || float.IsNaN(top) || screenH <= 0 || bodyH <= 0 || ph <= 0) return;
            float py = _centre.layout.y + (_pitch.parent != null ? _pitch.parent.layout.y : 0f) + _pitch.layout.y;   // sahanın gövdedeki üstü (kaydırmasız; gövde kaydırılmadığından worldBound güvenilir)
            if (float.IsNaN(py)) py = 0;
            float dy = Mathf.Clamp(screenH / 2f - (top + py + ph / 2f), 0f, Mathf.Max(0f, bodyH - py - ph));
            _centre.style.translate = new Translate(new Length(0), new Length(dy));
            for (int t = 0; t < 2; t++)
            {
                var box = _stageBadge[t]; var col = t == 0 ? _leftCol : _rightCol; if (box == null || col == null) continue;
                float cx = col.layout.x, cw = col.layout.width; if (float.IsNaN(cx) || float.IsNaN(cw) || cw <= 0) continue;
                box.style.left = cx; box.style.width = cw; box.style.top = py + dy; box.style.height = ph;
                float size = Mathf.Round(Mathf.Min(cw * 0.5f, ph * 0.26f));   // yalnız arayüz
                if (box.childCount > 0 && box.userData is float s && Mathf.Abs(s - size) < 1f) continue;
                box.Clear(); box.userData = size;
                var club = t == 0 ? HomeClub : AwayClub; if (club != null && size >= 8) box.Add(ClubLogos.Badge(club, size));
            }
        }

        /// <summary>Yarışma ikonu sahanın ortasında, küçük ve saydam başlar; IntroTick büyütür, bekletir, söndürür ve ilk 11 kartını açar.</summary>
        private void ShowIntroIcon(string comp)
        {
            if (_pitch == null) { ShowLineupCard(true); return; }
            var tex = IntroIcon(comp); VisualElement el;
            if (tex != null) { el = new VisualElement(); el.AddToClassList("mp-comp-icon"); el.style.backgroundImage = new StyleBackground(tex); el.style.height = new Length((float)(100 * Math.Max(0.1, Math.Min(1, GameConfig.Current.MatchIntroIconSize))), LengthUnit.Percent); }
            else { el = new Label(GameSession.CompetitionLabel(_my.Match.Competition).ToUpperInvariant()); el.AddToClassList("mp-comp-name"); }
            float sc0 = (float)Math.Max(0.005, Math.Min(1, GameConfig.Current.MatchIntroIconFrom));
            el.pickingMode = PickingMode.Ignore; el.style.scale = new Scale(new Vector3(sc0, sc0, 1)); el.style.opacity = 0;
            _pitch.Add(el); _introIcon = el;
        }

        /// <summary>Kart açıkken: seyirci yazısı küçükten büyür (geri yaylanan yumuşak bitiş) ve kalır. Maç kendiliğinden başlamaz — ▶ bekler.</summary>
        private void IntroTick(double dt)
        {
            _introT += dt;
            const double c1 = 1.70158, c3 = c1 + 1;
            if (_introIcon != null)
            {   // yarışma ikonu: büyür (hafif taşıp oturur), bekler, söner — sonra ilk 11 kartı boş açılır
                var cfg = GameConfig.Current; double grow = Math.Max(0.05, cfg.MatchIntroIconGrow), hold = Math.Max(0, cfg.MatchIntroIconHold), fade = Math.Max(0.05, cfg.MatchIntroIconFade);
                if (_iconT0 < 0)
                {   // ikonun saati müzik çalmaya başlayınca kurulur (+ MatchIntroIconDelay): ikon müzikten önce çıkmaz
                    var ma = MatchAudio.Instance;
                    if (ma == null || ma.IntroMissing || (ma.IntroStartedAt >= 0f && Time.unscaledTime >= ma.IntroStartedAt) || _introT >= IntroWaitMax) _iconT0 = _introT + Math.Max(0, cfg.MatchIntroIconDelay);
                    if (_iconT0 < 0) return;
                }
                double ti = _introT - _iconT0; if (ti < 0) return;
                double g = Math.Max(0, Math.Min(1, ti / grow)), ge = 0.5 - 0.5 * Math.Cos(Math.PI * g);   // yavaş başlar, yavaş biter; taşma yok ("pat diye" büyümez)
                double x = ti <= grow + hold ? 0 : Math.Min(1, (ti - grow - hold) / fade), xe = x * x * x;   // çıkış: büyüyerek ekrandan çıkar (yavaş başlar, hızlanır), son üçte birinde saydamlaşır
                double sc0 = Math.Max(0.005, Math.Min(1, cfg.MatchIntroIconFrom)), exitTo = Math.Max(1, cfg.MatchIntroIconExit);
                float isc = (float)((sc0 + (1 - sc0) * ge) * (1 + (exitTo - 1) * xe));
                _introIcon.style.scale = new Scale(new Vector3(isc, isc, 1)); _introIcon.style.opacity = (float)(Math.Min(1, g * 3) * Math.Min(1, (1 - x) / 0.35));
                if (ti < grow + hold + fade) return;
                _introIcon.RemoveFromHierarchy(); _introIcon = null;
                ShowLineupCard(true); _seqT0 = _introT;
            }
            if (_introSeq != null)
            {   // oyuncular tek tek (her adımda iki takımdan birer kart, MatchIntroCardStep), sonra yedekler (iki takımdan birer, MatchIntroSubStep) — adım saatleri ShowLineupCard'da
                double since = _introT - _seqT0;
                while (_introShown < _introSeq.Count && _introSeq[_introShown].at <= since) { foreach (var x in _introSeq[_introShown].els) _introPop.Add((x, _introT)); _introShown++; }
                if (_introShown >= _introSeq.Count) { _introSeq = null; _attT0 = _introT; }
            }
            for (int i = _introPop.Count - 1; i >= 0; i--)
            {
                var (el, t0) = _introPop[i]; double p = Math.Max(0, Math.Min(1, (_introT - t0) / PopSec)); float ps = (float)(0.5 + 0.5 * (1 - (1 - p) * (1 - p))) * (el.ClassListContains("mp-lcard") ? LineupCardScale : 1f);   // oyuncu kartı 1,1 katına (yedek yazıları ve armalar 1)
                el.style.opacity = (float)p; el.style.scale = new Scale(new Vector3(ps, ps, 1));
                if (p >= 1) _introPop.RemoveAt(i);
            }
            if (_introSeq != null) return;
            if (_attLbl == null) { if (_lineupCard != null && _introPop.Count == 0) IntroReady(); return; }   // seyirci yazısı yok: kart dolunca biter
            double attDelay = _attT0 > 0 ? Math.Max(0, GameConfig.Current.MatchIntroAttDelay) : AttDelay;   // seremonide: yerleşim bitince MatchIntroAttDelay sn bekler; seremonisiz kartta 0,5 sn
            double k = Math.Max(0, Math.Min(1, (_introT - _attT0 - attDelay) / AttGrow));
            double ease = 1 + c3 * Math.Pow(k - 1, 3) + c1 * Math.Pow(k - 1, 2);   // easeOutBack: %10 taşar, oturur
            float sc = (float)(0.15 + 0.85 * ease);
            _attLbl.style.scale = new Scale(new Vector3(sc, sc, 1)); _attLbl.style.opacity = (float)Math.Min(1, k * 2.5);
            if (k > 0 && _ctlAtt != null && _ctlAtt.resolvedStyle.visibility == Visibility.Hidden) _ctlAtt.style.visibility = Visibility.Visible;   // üst şeritteki seyirci yazısı kartınkiyle birlikte gelir
            if (k >= 1 && _introPop.Count == 0) IntroReady();   // seyirci yazısı oturdu: seremoni bitti
        }

        /// <summary>Seremoni bitti: ▶ (ve ◀◀) açılır, durum yazısı ▶ ister.</summary>
        private void IntroReady()
        {
            if (_introReady) return; _introReady = true;
            _pauseBtn?.SetEnabled(true); _rewBtn?.SetEnabled(!_fixedSpeed);
            if (_status != null) _status.text = "Line-ups — press ▶ to kick off";
        }

        /// <summary>İlk 11 kartı: saha üstünde yarı saydam katman (saha görseli altından görünür) — solda ev sahibi, sağda deplasman: kulüp adı (kulüp renginde), diziliş adı ve Tactics sayfasındaki gibi diziliş sahası (büyük kartlar: numara · yer, soyad); altta seyirci sayısı ve stad.</summary>
        private void ShowLineupCard(bool seq = false)
        {
            if (_pitch == null) return;
            var seqCards = seq ? new[] { new List<(int key, VisualElement card)>(), new List<(int key, VisualElement card)>() } : null;
            var card = new VisualElement { pickingMode = PickingMode.Ignore }; card.AddToClassList("mp-lineup");
            var cols = new VisualElement { pickingMode = PickingMode.Ignore }; cols.AddToClassList("mp-lineup-row"); card.Add(cols);
            var seqSubs = seq ? new[] { new List<VisualElement>(), new List<VisualElement>() } : null; var seqCaps = new List<VisualElement>();
            var (colH, colA) = TeamBarColors();
            for (int team = 0; team < 2; team++)
            {
                if (team == 1) { var vs = new Label("v"); vs.AddToClassList("mp-lineup-vs"); cols.Add(vs); }
                var club = team == 0 ? HomeClub : AwayClub; var inp = team == 0 ? _my.Home : _my.Away;
                var col = new VisualElement(); col.AddToClassList("mp-lineup-col");
                var nm = new Label(club?.DisplayName ?? inp.Name); nm.AddToClassList("mp-lineup-club"); nm.style.color = team == 0 ? colH : colA; col.Add(nm);
                var fm = new Label((inp.Lineup?.FormationName ?? "").ToUpperInvariant()); fm.AddToClassList("mp-lineup-form"); col.Add(fm);
                col.Add(LineupPitch(team, seqCards?[team]));
                // yedekler: sahanın altında, her biri ayrı yazı (numara soyad; sığmazsa alt satıra sarar) — seremonide tek tek belirir, yerleri baştan ayrılır (satır kaymaz)
                var subs = _my.Engine.Live(team).Where(p => !p.OnPitch && !p.Used).OrderBy(p => Lineup.Order(p.Slot)).Select(p => World.GetPlayer(p.PlayerId)).Where(p => p != null).ToList();
                if (subs.Count > 0)
                {
                    var sl = new VisualElement { pickingMode = PickingMode.Ignore }; sl.AddToClassList("mp-lineup-subs");
                    var subsCap = new Label("SUBS"); subsCap.AddToClassList("mp-lineup-subs-cap"); sl.Add(subsCap);
                    if (seq) { subsCap.style.opacity = 0; subsCap.style.scale = new Scale(new Vector3(0.5f, 0.5f, 1)); seqCaps.Add(subsCap); }
                    foreach (var p in subs)
                    {
                        var sb = new Label((Num(p) > 0 ? Num(p) + " " : "") + Short(p.Name)); sb.AddToClassList("mp-lineup-sub"); sl.Add(sb);
                        if (seq) { sb.style.opacity = 0; sb.style.scale = new Scale(new Vector3(0.5f, 0.5f, 1)); seqSubs[team].Add(sb); }
                    }
                    col.Add(sl);
                }
                cols.Add(col);
            }
            // Kartların altında seyirci: maç gününün başında kesinleşen sayı (Sim.Attendance) ve stad
            var hc = HomeClub; bool neutral = DomesticCup.IsNeutral(_my.Match); int cap = neutral ? DomesticCup.NeutralCapacity : hc?.Stadium?.Capacity ?? 0;   // FA Cup yarı final / final: Wembley
            _attLbl = null;
            if (_my.Match.Attendance > 0)
            {
                var att = new Label($"ATTENDANCE  {_my.Match.Attendance:N0}" + (cap > 0 ? $"  ·  {(neutral ? DomesticCup.NeutralVenue : string.IsNullOrEmpty(hc.StadiumName) ? hc.Name + " Arena" : hc.StadiumName).ToUpperInvariant()}  ({cap:N0})" : ""));
                att.AddToClassList("mp-lineup-att"); card.Add(att);
                att.style.scale = new Scale(new Vector3(0.15f, 0.15f, 1)); att.style.opacity = 0; _attLbl = att;   // IntroTick büyütür
            }
            _pitch.Add(card); _lineupCard = card;
            ShowStageBadges(seq);   // armalar kartla birlikte (seremonide küçükten belirir)
            if (seq)
            {   // belirme sırası: kaleciden forvete, soldan sağa — iki takımın aynı sıradaki oyuncusu aynı adımda (MatchIntroCardStep sn arayla);
                // sonra yedekler yedek kulübesi sırasıyla, iki takımdan birer (MatchIntroSubStep sn arayla; ilki son oyuncudan bir adım sonra, "SUBS" başlığı onunla)
                var cfg = GameConfig.Current; double step = Math.Max(0.02, cfg.MatchIntroCardStep), subStep = Math.Max(0.02, cfg.MatchIntroSubStep);
                _introSeq = new List<(double at, List<VisualElement> els)>(); _introShown = 0;
                var h = seqCards[0].OrderBy(x => x.key).Select(x => x.card).ToList(); var a = seqCards[1].OrderBy(x => x.key).Select(x => x.card).ToList();
                int n = Math.Max(h.Count, a.Count), m = Math.Max(seqSubs[0].Count, seqSubs[1].Count);
                for (int i = 0; i < n; i++) { var stepEls = new List<VisualElement>(); if (i < h.Count) stepEls.Add(h[i]); if (i < a.Count) stepEls.Add(a[i]); _introSeq.Add((i * step, stepEls)); }
                double last = Math.Max(0, n - 1) * step;
                for (int j = 0; j < m; j++)
                {
                    var stepEls = new List<VisualElement>(); if (j == 0) stepEls.AddRange(seqCaps);
                    if (j < seqSubs[0].Count) stepEls.Add(seqSubs[0][j]); if (j < seqSubs[1].Count) stepEls.Add(seqSubs[1][j]);
                    _introSeq.Add((last + (j + 1) * subStep, stepEls));
                }
            }
            if (_status != null) _status.text = "Line-ups";   // ▶ isteği seremoni bitince (IntroReady)
        }

        /// <summary>Taktik yerleşimi sahası (diziliş panelinin büyüğü): yeşil saha, çizgiler, her oyuncu bir kart — numara · yer kodu (mevki grubunun rengi), soyad.</summary>
        private VisualElement LineupPitch(int team, List<(int key, VisualElement card)> seq = null)
        {
            var live = _my.Engine.Live(team).Where(p => p.OnPitch).ToList();
            var pitch = new VisualElement { pickingMode = PickingMode.Ignore }; pitch.AddToClassList("mp-form-pitch"); pitch.AddToClassList("mp-lpitch");
            foreach (var cls in new[] { "mp-form-half", "mp-form-circle", "mp-form-box-top", "mp-form-box-bottom" }) { var l = new VisualElement { pickingMode = PickingMode.Ignore }; l.AddToClassList(cls); pitch.Add(l); }
            var xs = CardPositions(live.Select(p => p.Slot));
            var kclub = team == 0 ? HomeClub : AwayClub; bool kits = Kits.Available;   // formalar: ev sahibi iç saha, konuk deplasman forması (Kits.StyleOf — yapay zekâda rastgele, sabit)
            foreach (var lp in live)
            {
                var p = World.GetPlayer(lp.PlayerId); var slot = Lineup.Slot(lp.Slot); if (p == null || slot == null) continue;
                var c = new VisualElement { pickingMode = PickingMode.Ignore }; c.AddToClassList("tac-card"); c.AddToClassList("mp-lcard"); c.AddToClassList(SquadPage.SlotGroupClass(slot.Code));
                var head = new VisualElement(); head.AddToClassList("tac-card-head");
                var code = new Label(kits ? slot.Code : $"{(Num(p) > 0 ? Num(p) + " · " : "")}{slot.Code}"); code.AddToClassList("tac-card-code"); code.AddToClassList("mp-lcard-code"); head.Add(code); c.Add(head);   // formalıysa numara formada
                var name = new Label(Short(p.Name)); name.AddToClassList("tac-card-name"); name.AddToClassList("mp-lcard-name"); c.Add(name);
                if (kits) Kits.OnCard(c, Kits.Shirt(World, kclub, team == 1, LineupKit, Num(p)), LineupKit, LineupKitOverlap);
                c.style.position = UnityEngine.UIElements.Position.Absolute;
                float lx = xs.TryGetValue(slot.Code, out var px) ? px : ColX[slot.Col];
                c.style.left = new Length(lx, LengthUnit.Percent);
                if (seq != null) { c.style.opacity = 0; c.style.scale = new Scale(new Vector3(0.5f, 0.5f, 1)); seq.Add(((5 - slot.Row) * 1000 + (int)(lx * 10), c)); }   // seremonide gizli başlar, sırası gelince 1,1 katına büyüyerek belirir (IntroTick)
                else c.style.scale = new Scale(new Vector3(LineupCardScale, LineupCardScale, 1));   // seremonisiz kartta da 1,1 kat
                c.style.top = new Length(RowY[slot.Row], LengthUnit.Percent);
                c.style.translate = new Translate(new Length(-50, LengthUnit.Percent), new Length(-50, LengthUnit.Percent));
                pitch.Add(c);
            }
            return pitch;
        }

        /// <summary>Kart kalkar, müzik söner; kickOff true ise maç kendiliğinden başlar (düdük), false ise (EXIT) yalnız toparlar.</summary>
        private void EndIntro(bool kickOff = true)
        {
            if (!_intro) return;
            _intro = false; _introDone = true;
            _lineupCard?.RemoveFromHierarchy(); _lineupCard = null; _attLbl = null;
            _introIcon?.RemoveFromHierarchy(); _introIcon = null; _introSeq = null; _introPop.Clear();
            IntroStage(false);
            _introReady = false; _pauseBtn?.SetEnabled(!_finished); _rewBtn?.SetEnabled(!_fixedSpeed && !_finished);
            MatchAudio.Instance?.StopWalkout(); MatchAudio.Instance?.SetQuiet(_skipping);
            foreach (var a in _scene.Actors.Values) a.Moving = false;
            _scene.Update(_clock, 100); ApplyScene();
            if (!kickOff) return;
            _paused = false; SetPlayIcon(true); _lastTick = DateTime.UtcNow.Ticks;
            MatchAudio.Instance?.SetPaused(false); MatchAudio.Instance?.Whistle(1);
            if (_status != null) _status.text = GameSession.CompetitionLabel(_my.Match.Competition);
        }

        // =====================================================================
        // Zaman
        // =====================================================================
        private void Tick()
        {
            long now = DateTime.UtcNow.Ticks; double dt = (now - _lastTick) / 1e7; _lastTick = now;
            if (dt > 0.5) dt = 0.5;
            if (!_rewinding && _clock > _seenMax) _seenMax = _clock;   // ekranın ulaştığı en ileri an (önceki karede gösterilen; geri sarmada artmaz)
            PlaceAttendance();   // seyirci yazısı saatin altında kalsın (pencere / düğmeler değişince de)
            SyncRead(now);   // iki insanın maçı: rakibin ekran bildirimi (ekran eşitlemesi)
            if (_declareLost > _declared && !Boot.HostStalled) { int dl = _declareLost; _declareLost = -1; Declare(dl); }   // bağlantı takılıyken gönderilemeyen sahiplik bildirimi (maç sonu dâhil)
            if (Spec) { if (_host.AdvanceOthers(4) && (_finished || _paused)) RefreshScores(); }   // öteki maçları ev sahibi sayfa ilerletir (seyir sayfası açıkken o çalışmaz)
            else if (_intro || _rewinding || _finished || _paused) { _rate = 0; ReportScreen(); LogStop(); }   // maç kaydı diske oyun durmuşken verilir · duruyorum: rakibim ve seyredenler bilsin (akarken bildirim karenin sonunda — an ve hızla)
            if (_intro) { IntroTick(dt); return; }
            if (_rewinding) { RewindTick(dt); return; }
            if (_finished) { if (!Spec && FinishOthers()) RefreshScores(); return; }   // maçım bitti: günün öteki maçları da bitene kadar (kilit adımda rakip menajer beklenir) sonuna kadar oynatılır, LATEST SCORES son skoru gösterir
            if (_paused) return;
            if (!Spec && NetHold(out string netText, out bool canHandOver))
            {   // BAĞLANTI BEKLEMESİ (karar: kopan beklenir): host'a bağlantım koptu / takıldı ya da maçtaki bir menajer koptu — maçım durur; bağlantı dönünce (kopan dönünce / host devredince) kaldığı yerden sürer
                if (!_netHeld) { _netHeld = true; MatchAudio.Instance?.SetPaused(true); }
                if (_status != null && _status.text != netText) _status.text = netText;
                if (_aiBtn != null) _aiBtn.style.display = canHandOver ? DisplayStyle.Flex : DisplayStyle.None;
                _rate = 0; ReportScreen(); LogStop();   // ekranım duruyor (rakibim ve seyredenler bilsin; bağlantım yoksa gönderilmez); maç kaydı diske
                return;
            }
            if (_netHeld)
            {
                _netHeld = false; MatchAudio.Instance?.SetPaused(false);
                if (_aiBtn != null) _aiBtn.style.display = DisplayStyle.None;
                if (_status != null) _status.text = PlayStatus;
            }
            if (!Spec && Time.realtimeSinceStartupAsDouble < _infoHoldUntil) { _rate = 0; ReportScreen(); return; }
            // ağır çekim tekrar: oynarken ekranım bekler (rakibim ve seyredenler bilsin); tetik anına gelindiyse başlar
            if (!_replay && _rpAt >= 0 && _clock >= _rpAt - 1e-6) StartReplay();
            if (_replay)
            {
                if (!Spec) { _rate = 0; ReportScreen(); }
                else if (SpecFollow(now, out double fp, out _, out _) && fp > _clock + 0.05) { FinishReplay(); if (!_replay) return; }   // seyir: tekrarı yalnız maçın sahibi atlar (seyircide SKIP yok) — izlenen menajer atlayınca ya da tekrarı bitince ekranı ilerler, seyircinin tekrarı da biter (çıkış geçişiyle — FinishReplay)
                ReplayTick(dt); return;
            }   // bilgi afişi ekrandayken oyun bekler (seyirde beklenmez: izlenen menajerin ekranı zaten bekler, seyirci onu birebir izler)
            // hafif sakatlık: afiş kalktı ve menajer durdurmadı — motor o andaki beklemesini bırakır, oyun sürer (afiş sırasında durdurulduysa ▶ bırakır: verilen değişiklik tam o anda uygulanır)
            if (_attnSoftAt >= 0) { if (_attnAt >= 0 && Math.Abs(_attnAt - _attnSoftAt) < 0.01) _attnAt = -1; _attnSoftAt = -1; }
            if (HeldByOpponent())
            {   // iki insanın maçı: rakip durdurdu — ekranım onun durduğu anda bekler
                string ht = $"Waiting for {OppManagerName}…"; _heldShown = true;
                if (_status != null && _status.text != ht) _status.text = ht;
                _rate = 0; ReportScreen(); LogStop();   // ekranım da duruyor (seyredenler bilsin); maç kaydı diske
                return;
            }
            if (_heldShown) { _heldShown = false; if (_status != null) _status.text = PlayStatus; }
            var e = _my.Engine;
            double before = _clock;
            // seyir: o maçı oynayan menajerin ekranı izlenir (SpecDelay sn geriden, birebir) — aynı an, aynı hız; o ileri sarıyorsa boş saha + hızlı saat, durduysa beklenir
            bool follow = false; double fPos = 0, fRate = 0; int waitSeat = -1;
            if (Spec) { RefreshOffline(); follow = SpecFollow(now, out fPos, out fRate, out waitSeat); }
            double k = follow ? 1 : SyncFactor(now);   // iki insanın maçı: rakibin önündeysem beklerim (0), gerisindeysem biraz hızlanırım — ekranlar aynı anı gösterir
            // hızlı sarılan süre (duran topun gerçek süresi, zaman geçirmenin fazlası; SimFrame.Waste): süre motorda yanar, ekran MatchWasteScreenSpeed kat hızlı sarar — izleyen beklemez, saat hızlı akar.
            // Işınlanma yok: oyuncular hızlı sarılan sürede de kendi karelerinden çizilir; sarma hızı o karede en hızlı hareket eden oyuncuya göre kısılır (MatchScene.WasteSpeed — kurulum izlenir, bekleme sarılır)
            var wf = e.FrameAt(_clock, out _); double wk = wf != null && wf.Waste ? (_scene != null ? _scene.WasteSpeed(_clock) : Math.Max(1.0, GameConfig.Current.MatchWasteScreenSpeed)) : 1.0;
            k *= wk;
            double step = dt * Speeds[_speedIdx] * PlayRate * k;
            // hızlı sarma, hızlı sarılan karelerin bittiği anda biter: adımın o anı aşan kısmı olağan hızda sayılır (yoksa bölümün son karesinde saat bir kare boyunca fazladan ilerliyor, oyuncular küçük bir sıçrama yapıyordu)
            if (wk > 1 && _scene != null) { double wEnd = _scene.WasteEnd(_clock); if (_clock + step > wEnd) step = (wEnd - _clock) + (_clock + step - wEnd) / wk; }
            if (follow)
            {
                _clock = Math.Max(before, Math.Min(fPos, before + dt * SkipSpeed * 1.5));   // geri gitmez; geride kaldıysa (takılma, başka sayfadan dönüş) hızla yetişir
                bool fast = fRate > SpecFast || fPos - _clock > 2.0;
                if (fast && !_skipping) EnterSkip();
                else if (!fast && _skipping)
                {
                    _skipping = false; _scene.Update(_clock, 100); _audioIdx = e.FrameIndexAfter(_clock); MatchAudio.Instance?.SetQuiet(false);
                    if (_status != null) _status.text = PlayStatus;
                }
                if (!_skipping) { _hlChain = null; _hlEnd = _clock + 2; }   // izlenecek menajer kalmazsa olağan akış buradan sürer
            }
            else if (EffFull || InShootout)
            {   // penaltı atışları da kesintisiz
                // FULL MATCH: saat seçili hızda kesintisiz akar; haylayt / atlama yok (sahiplikler kayda yine yazılır)
                if (_skipping) { _skipping = false; _hlChain = null; _hlEnd = -1; MatchAudio.Instance?.SetQuiet(false); _audioIdx = e.FrameIndexAfter(_clock); }
                _clock += step;
            }
            else if (!_skipping)
            {
                _clock += step;
                if (_hlEnd >= 0 && _clock >= _hlEnd)
                {
                    double ext = _hlChain != null ? HighlightEnd(_hlChain) : _hlEnd;   // tehlike hâlâ sürüyorsa (top hücum eden takımda, ileride) haylayt uzar — motor önden ürettikçe kesinleşir
                    if (ext > _hlEnd + 0.01) _hlEnd = ext;
                    else
                    {
                        _clock = _hlEnd;
                        var next = NextHighlight(_clock);
                        if (next != null && HighlightStart(next) <= _clock) EnterHighlight(next);   // sıradaki haylayt zaten başladıysa kesintisiz sürer
                        else if (CanSkip(now)) EnterSkip();
                        else { _hlEnd = -1; _hlChain = null; }   // iki insanın maçı: ileri sarmaya hazırım ama rakip daha izliyor — saha görünür kalır, o da hazır olunca birlikte sarılır
                    }
                }
                else if (_hlEnd < 0)
                {   // gösterilen haylayt yok (ileri sarmaya hazırım): yeni bir haylayt başladıysa ona girilir; rakip de hazırsa (ya da ilerideyse) ileri sarılır
                    var next = NextHighlight(before);
                    if (next != null && HighlightStart(next) <= _clock) EnterHighlight(next);
                    else if (CanSkip(now)) EnterSkip();
                }
            }
            else
            {
                // boş saha, saat hızlı: üretilmiş sahipliklerde sonraki haylayta kadar; motor aşağıda önden üretir
                var next = NextHighlight(before);
                double target = next == null ? double.MaxValue : Math.Max(HighlightStart(next), before);
                // iki insanın maçı: rakip ileri sarmıyorsa (haylayt izliyor / duruyor) onun anı geçilmez — geçildiyse o ana dönülür (sararken saha boştu), sonra sahaya çıkılıp onunla izlenir
                bool oppLive = SyncOn && _oppHas && !OppSkips; double cap = oppLive ? OppEst(now) : double.MaxValue;
                if (oppLive && before > cap + Math.Max(0.2, GameConfig.Current.MatchSyncLead)) { SnapBack(cap); before = _clock; }
                _clock = Math.Min(Math.Min(before + dt * SkipSpeed, target), Math.Max(cap, before));
                if (next != null && _clock >= target) { _clock = target; EnterHighlight(next); }
                else if (oppLive && _clock >= cap - 1e-6) LeaveSkip();
            }
            if (_rpAt >= 0 && before < _rpAt && _clock > _rpAt) _clock = _rpAt;   // tekrarın tetik anında durur (sonraki karede tekrar başlar)
            if (!Spec) _rate = _skipping ? SkipSpeed : Speeds[_speedIdx] * PlayRate * k;   // ekranımın o anki hızı (maç sn / gerçek sn) — aşağıdaki bildirimler bununla gider
            if (_holdAt >= 0 && _clock >= _holdAt) { _holdAt = -1; bool noGoal = _holdNoGoal; _holdNoGoal = false; MatchAudio.Instance?.Goal(); if (!noGoal) ShowGoalBanner(); }   // gol sesi topun ağa girdiği karede; akış durmaz (top çizgide donup sonra ağa gitmez), sevinç hemen başlar; GOAAAL! afişi
            // motorlar gösterim saatinin biraz önünde koşar (sonraki vuruşun hedefi bilinsin diye; komutlar yine sonraki sahiplikte);
            // kendi maçımda menajer dikkati gerektiren olay (sakatlık / kırmızı kart) üretilince motor o anda bekler (AttentionHold) — ekran o ana gelince durur, ▶ ile ikisi birlikte sürer
            bool blocked = false;
            if (_declare) RefreshOffline();
            if (!_halfResumed && _halfPause && _clock >= e.Report.HalfTimeAt - 0.01)
            {
                if (HalfShoutPrompt())
                {   // devre arasında geri sarıp ilk yarıyı yeniden izleyen menajer devre düdüğüne döndü: ikinci yarıya çıkmadan bağırış sorulur, ekran devre arasında bekler
                    _clock = e.Report.HalfTimeAt; _paused = true; _rate = 0; _skipping = false; SetPlayIcon(false); MatchAudio.Instance?.SetPaused(true);
                    ShowEvents(); UpdateHeader(); _scene.Update(_clock, _clock - before); ApplyScene(); _status.text = "HALF-TIME — press ▶ to continue";
                    ReportScreen();
                    return;
                }
                _halfResumed = true; _snap = true;   // devre arası geçildi (▶): motor ikinci yarıya koşabilir; oyuncular yerlerinde belirir (kaymadan)
            }
            if (!_etResumed && _etPause && _clock >= e.Report.EtStartSeconds - 0.01) { _etResumed = true; _snap = true; }   // uzatma arası geçildi (▶): motor uzatmaya koşabilir
            foreach (var r in _runners)
            {
                if (Spec && r != _my) continue;   // seyir: yalnız izlenen maçın motoru bu sayfanın — ötekiler ev sahibi sayfanın
                ApplyNewCommands(r);
                while (!r.Engine.Done && r.Engine.Clock <= _clock + Lookahead && !(r == _my && _attnAt >= 0 && r.Engine.Clock >= _attnAt) && !(r == _my && AnyHold))
                {
                    if (r == _my && _lockstep) Declare(r.Engine.CurrentChain);   // iki insanın maçı: motorun sahipliği (karşılıklı bekleme; ekran sahipliğiyle kilitlenirdi)
                    if (r.Follow.Count > 0 && !StepAllowed(r)) { if (r == _my) blocked = true; break; }   // kilit adım: o maçı oynayan insan bu sahipliğe gelmeden adım yok
                    StepRunner(r); if (r == _my && AttentionHold()) break;
                }
            }
            if (blocked && _clock > e.Clock) _clock = e.Clock;   // ekran motorun önüne geçmez
            if (_declare && !_lockstep) Declare(DisplayChain());   // insan–AI maçı: EKRANIMIN sahipliği — izleyenler maçımı ancak benim gördüğüm dakikaya kadar görür (motorun önden koştuğu kısım kimseye gitmez)
            ReportSeenGoals();   // ekranım golü geçti: öteki skor tabloları ancak şimdi gösterir
            if (blocked && _clock >= e.Clock - 0.01 && _status != null) { _status.text = WaitText(_my); _waitShown = true; }
            else if (_waitShown && _status != null) { _status.text = ""; _waitShown = false; }
            // ekran eşitlemesi: rakibin ekranını 1 sn'den uzun bekliyorsam yazılır (kısa beklemeler görünmez)
            if (_syncHold && !_skipping && now - _syncHoldAt > TimeSpan.TicksPerSecond)
            {
                string st = _offline.Contains(_oppSeat) ? $"{OppManagerName} dropped — waiting for them to reconnect…" : $"Waiting for {OppManagerName}…";
                _syncShown = true; if (_status != null && _status.text != st) _status.text = st;
            }
            else if (_syncShown) { _syncShown = false; if (_status != null) _status.text = PlayStatus; }
            if (Spec)
            {
                // devre arası: seyircide pencere yok — düdük anı gösterilir, ikinci yarının başlama vuruşu sahada izlenir (menajer devre arasındayken ekran orada bekler)
                if (!_specHalf && e.HalfTimeReached && _clock >= e.Report.HalfTimeAt)
                {
                    _specHalf = true; if (before < e.Report.HalfTimeAt) _clock = e.Report.HalfTimeAt;
                    _skipping = false; _hlChain = null; _hlEnd = e.Report.FirstHalfSeconds + 8; _snap = true; _audioIdx = e.FrameIndexAfter(_clock); MatchAudio.Instance?.SetQuiet(false);
                }
                // menajerin durduğu andayım (ya da o koptu): "Waiting for <menajer>…"
                string wt = null;
                if (follow && fPos - _clock < 0.05)
                {
                    if (fRate <= 0 && Session.MatchPaused(waitSeat, _my.Match.Key)) wt = (e.HalfTimeReached && Math.Abs(_clock - e.Report.HalfTimeAt) < 0.05 ? "HALF-TIME — " : "") + $"Waiting for {SeatManager(waitSeat)}…";
                    else if (_clock - before < 1e-9 && _offline.Contains(waitSeat)) wt = $"{SeatManager(waitSeat)} dropped — the assistant takes over in a moment…";
                }
                if (wt != null) { _specWait = true; if (_status != null && _status.text != wt) _status.text = wt; }
                else if (_specWait) { _specWait = false; if (_status != null) _status.text = PlayStatus; }
            }
            if (_attnAt >= 0 && _clock >= _attnAt) _clock = _attnAt;   // ekran motorun beklediği anı geçmez (ShowEvents o anda durdurur)
            if (!Spec && (blocked && _clock >= e.Clock - 0.01 || _attnAt >= 0 && _clock >= _attnAt)) _rate = 0;   // bekliyorum (rakip menajer / dikkat duraklaması): ekranım duruyor
            // devre arası: gösterim saati ilk yarının sonuna gelince dur (yarıyı taşan sahiplik varsa motor önce devre arasını işlesin: süre o zaman kesinleşir)
            if (!_halfPause && _clock >= e.Report.FirstHalfSeconds && !e.HalfTimeReached && !e.Done) { StepRunner(_my); }
            if (!_halfPause && e.HalfTimeReached && _clock >= e.Report.HalfTimeAt)
            {
                _halfPause = true; _clock = e.Report.HalfTimeAt; _paused = true; _rate = 0; _rpAt = -1;   // bekleyen tekrar devre arasına taşınmaz
                MatchAudio.Instance?.SetPaused(true);   // devre arasında tribün susar (▶ ile ikinci yarıda kaldığı yerden; düdük ayrı kaynakta, çalar)
                ReportClock(e.Report.FirstHalfSeconds);   // öteki ekranlarda maçım "HT"
                ReportScreen();   // devre arasındayım (durdum): yukarıdaki bildirim gitmediyse şimdi
                _skipping = false; _hlEnd = e.Report.FirstHalfSeconds + 8; _hlChain = null;   // ikinci yarı: başlama vuruşu gösterilir
                ShowEvents(); UpdateHeader(); _scene.Update(_clock, _clock - before); ApplyScene(); _status.text = "HALF-TIME — press ▶ to continue"; SetPlayIcon(false);
                RefreshLists(); RefreshStats();
                ShowHalfTimeModal();   // devre arası penceresi: ilk yarının skoru, istatistikleri ve oyuncu puanları; OK ile kapanır, devre arası sürer
                return;
            }
            // uzatma arası: gösterim saati 90 dakikanın sonuna gelince dur (devre arası gibi; ▶ ile uzatma)
            if (!_etPause && e.Report.EtStartSeconds > 0 && _clock >= e.Report.EtStartSeconds)
            {
                _etPause = true; _clock = e.Report.EtStartSeconds; _paused = true; _rate = 0; _rpAt = -1; _skipping = false; _hlEnd = e.Report.EtStartSeconds + 8; _hlChain = null;
                MatchAudio.Instance?.SetPaused(true); ReportClock(e.Report.EtStartSeconds); ReportScreen();
                ShowEvents(); UpdateHeader(); _scene.Update(_clock, _clock - before); ApplyScene(); _status.text = "END OF NORMAL TIME — press ▶ for extra time"; SetPlayIcon(false);
                RefreshLists(); RefreshStats();
                return;
            }
            // penaltı atışları: gösterim saati oyunun sonuna gelince dur — menajer atıcı sırasını verir (ShowShootoutOrder), onaylayınca atışlar başlar; sırası gerekmeyen (vekil) beklemez
            if (!_soPause && e.Report.ShootoutSeconds > 0 && _clock >= e.Report.ShootoutSeconds)
            {
                _soPause = true; _clock = e.Report.ShootoutSeconds; _rpAt = -1; _skipping = false; _hlEnd = -1; _hlChain = null;
                ShowEvents(); UpdateHeader(); _scene.Update(_clock, _clock - before); ApplyScene(); RefreshLists(); RefreshStats();
                if (!NeedShootoutOrder) _soResumed = true;
                else
                {
                    _paused = true; _rate = 0; MatchAudio.Instance?.SetPaused(true); ReportClock(e.Report.ShootoutSeconds); ReportScreen();
                    _status.text = "PENALTIES — set the order of your takers"; SetPlayIcon(false);
                    ShowShootoutOrder();
                    return;
                }
            }
            if (e.Done && _clock >= e.Report.EndSeconds)
            {
                _clock = e.Report.EndSeconds; _finished = true; _skipping = false;
                if (Spec)
                {   // seyir: izlenen maç bitti — kayıt / bildirim yok; maç sonu penceresi, LATEST SCORES ▶ ile skor sayfasına
                    ShowEvents(); UpdateHeader(); RefreshLists(); RefreshScores(); RefreshStats(); RefreshTable(); _scene.Update(_clock, _clock - before); ApplyScene();
                    _status.text = "FULL-TIME"; _contBtn.style.display = DisplayStyle.Flex; _pauseBtn.SetEnabled(false); _rewBtn.SetEnabled(false);
                    MatchAudio.Instance?.SetQuiet(true);
                    ShowFullTimeModal();
                    return;
                }
                Declare(int.MaxValue);
                FinishOthers();   // öteki maçlar benimkinden sonra da sürebilir (uzatma farkı): LATEST SCORES'ta gün sonundan farklı skor kalmasın — Everton 2-2 görünüp tabloda 2-3 çıkıyordu (üçüncü gol 90+3'te, benim maçım 90+2'de bitmişti)
                SuperLig.Core.Data.GameLog.Event(World.Calendar.Today, $"maç ekranı (koltuk {Boot.LocalSeat}): FULL-TIME {e.Report.HomeName} {e.Report.HomeGoals}-{e.Report.AwayGoals} {e.Report.AwayName}");
                Session.NoteLiveResult(_my.Match.Key, e.Report.HomeGoals, e.Report.AwayGoals, e.Report.Events.Count);   // gün sonu tekrarı bununla karşılaştırılır (günlüğe aynı / FARKLI)
                ShowEvents(); UpdateHeader(); RefreshLists(); RefreshScores(); RefreshStats(); RefreshTable(); _scene.Update(_clock, _clock - before); ApplyScene();
                _status.text = "FULL-TIME"; _contBtn.style.display = DisplayStyle.Flex; _pauseBtn.SetEnabled(false); _tacBtn.SetEnabled(false); _rewBtn.SetEnabled(false);
                MatchAudio.Instance?.SetQuiet(true);
                LogTick(); LogClose(true);   // maç kaydı: son kareler, skor ve haylayt özeti → dosya kapanır
                ShowFullTimeModal();   // maç sonu ekranı: skor, golcüler, istatistik, oyuncu puanları
                return;
            }
            if (!Spec) ReportScreen();   // ekranımın anı ve hızı: değiştiyse hemen (seyredenler aynı anda ileri sarar / sahaya döner / bekler), yoksa yarım saniyede bir
            ShowEvents(); UpdateHeader(); RefreshLists(); RefreshScores(); RefreshStats(); RefreshTable();
            _scene.Update(_clock, _clock - before); ApplyScene();
            PlayKicks();
            if (!Spec) LogTick();
        }

        /// <summary>Gösterim saatinin geçtiği karelerdeki vuruşlar (pas, orta, şut) ses verir; haylayt arasında susar. Aynı tarama ikili mücadele ve pas kesme karelerini yakalar: ilgili daireler 0,7 sn sarı halka alır.</summary>
        private readonly Dictionary<int, double> _flash = new Dictionary<int, double>();   // oyuncu → vurgunun bittiği gösterim saniyesi
        private void PlayKicks()
        {
            var frames = _my.Engine.Frames; var audio = MatchAudio.Instance;
            bool hit = false;
            while (_audioIdx < frames.Count && frames[_audioIdx].T <= _clock)
            {
                var f = frames[_audioIdx];
                if (f.Kick) hit = true;
                if (f.DuelA >= 0) { _flash[f.DuelA] = _clock + 0.7; _flash[f.DuelB] = _clock + 0.7; }
                if (f.Intercept >= 0) _flash[f.Intercept] = _clock + 0.7;
                _audioIdx++;
            }
            if (hit && !_skipping) audio?.Hit();
        }

        private static string DismissalLabel(DismissalKind reason) => reason == DismissalKind.SecondYellow
            ? "SECOND YELLOW — RED CARD" : reason == DismissalKind.StraightRed ? "STRAIGHT RED CARD" : "RED CARD";

        private void StepRunner(Runner r)
        {
            ApplyNewCommands(r);
            r.Engine.Step();
            if (r.Waiting.Count > 0 && SettleChanges(r)) RefreshChanges(r);
        }

        private void RefreshChanges(Runner r)
        {
            if (!_quietApply && r == _my && _formLbl != null) { RefreshBarLabels(); RefreshBench(); RefreshLists(); }
        }

        private bool SettleChanges(Runner r)
        {
            bool changed = false;
            foreach (var pair in r.Waiting.ToArray())
            {
                var result = pair.Value.result;
                if (result.State == MatchSim.ChangeState.Pending) continue;
                changed = true;
                r.Waiting.Remove(pair.Key);
                if (result.State != MatchSim.ChangeState.Applied) r.Shape = null;
                r.AppliedAt[pair.Key] = result.At;
                if (result.State == MatchSim.ChangeState.Rejected)
                    SubFailed(r, pair.Key, pair.Value.cmd, result.Message);
                if (result.State == MatchSim.ChangeState.Cancelled)
                {
                    r.Failed.Add(pair.Key);
                    if (!_quietApply && r == _my && !Spec && pair.Value.cmd.ClubId == MyClub?.Id)
                        UIShell.Instance.Toast("Substitution cancelled. " + result.Message);
                }
            }
            return changed;
        }

        // Applied komutun motora ulaştığını, AppliedAt ise sahaya yansıdığı zamanı belirtir.
        private void ApplyNewCommands(Runner r)
        {
            bool any = false;
            foreach (var (seq, c) in Session.MatchCommandsIndexed(r.Match))
            {
                if (r.Applied.Contains(seq) || c.Chain > r.Engine.CurrentChain) continue;
                r.Applied.Add(seq); any = true; r.AppliedAt[seq] = r.Engine.Time;
                int team = c.ClubId == r.Match.HomeClubId ? 0 : 1;
                var result = r.Engine.DispatchCommand(team, c);
                if (result != null && c.Kind != GameSession.MatchCmdCancel)
                    r.Waiting[seq] = (c, result);
                if (c.Kind == GameSession.MatchCmdCancel && result?.State == MatchSim.ChangeState.Rejected &&
                    !_quietApply && r == _my && !Spec && c.ClubId == MyClub?.Id) UIShell.Instance.Toast(result.Message);
                if (c.Kind == GameSession.MatchCmdTakeover && r == _my && !Spec && c.ClubId == MyClub.Id)
                {
                    _takenOver = true; _lockstep = false; _waitShown = false;
                    if (_status != null) _status.text = "The assistant took charge while you were offline — no more changes.";
                }
            }
            if (any) { SettleChanges(r); RefreshChanges(r); }
        }

        /// <summary>Motor yeniden kurulurken (ResumeMine, RewindToScreen) eski komutların reddi yinelenmez (bildirim ve günlük yok).</summary>
        private bool _quietApply;
        /// <summary>Motorun reddettiği değişikliğim: bekleyen sayılmaz (diziliş paneli ve şerit eski haline döner), bildirim ve maç kaydında satır. Rakibin ya da başka maçın reddi sessizdir (kendi ekranları söyler).</summary>
        private void SubFailed(Runner r, int seq, MatchCommandRecord c, string err)
        {
            r.Failed.Add(seq);
            if (r != _my || Spec || MyClub == null || c.ClubId != MyClub.Id) return;
            string who = c.Kind == GameSession.MatchCmdLineup ? ChangeLabel(c.Edits) : c.Kind == 0 ? $"{Short(World.GetPlayer(c.B)?.Name ?? "?")} for {Short(World.GetPlayer(c.A)?.Name ?? "?")}" : $"{Short(World.GetPlayer(c.A)?.Name ?? "?")} off injured";
            if (_quietApply) return;   // yeniden kurulurken (ResumeMine, RewindToScreen) eski komutun reddi yinelenmez
            LogCmd($"FAILED {who} — {err} (engine {ClockText(r.Engine.Report, r.Engine.Time, true)}, chain {c.Chain})");
            SuperLig.Core.Data.GameLog.Event(World.Calendar.Today, $"maç ekranı (koltuk {Boot.LocalSeat}): değişiklik yapılamadı — {who}: {err}");
            UIShell.Instance.Toast($"Substitution not made ({who}) — {err}");
        }
        /// <summary>Maç kaydına komut satırı (CMD, ekranın saatiyle): onaylanan değişiklikler ve damgalandıkları sahiplik, reddedilenler.</summary>
        private void LogCmd(string text)
        {
            if (_log == null || _my == null) return;
            try { LogWrite($"CMD {ClockText(_my.Engine.Report, _clock, true)} {text}{Environment.NewLine}"); } catch (Exception) { }
        }

        /// <summary>Bekleyen değişikliklerim: kulübümün maçımdaki değişiklik / sakat çıkışı / mevki komutları (kayıt sırasıyla) — motora henüz uygulanmamış ya da uygulandığı an ekranda henüz gelmemiş olanlar
        /// (motor ekranın önünde koşar). unappliedOnly: yalnız motora uygulanmamışlar (motorun kadrosunun üstüne bindirmek için). Reddedilenler sayılmaz; seyirde yoktur.</summary>
        private List<MatchCommandRecord> PendingMine(bool unappliedOnly)
        {
            var list = new List<MatchCommandRecord>();
            if (_my == null || Spec || MyClub == null) return list;
            foreach (var (seq, c) in Session.MatchCommandsIndexed(_my.Match))
            {
                if (c.ClubId != MyClub.Id || _my.Failed.Contains(seq)) continue;
                bool waiting = _my.Waiting.ContainsKey(seq);
                if (_my.Engine.Done && (waiting || !_my.Applied.Contains(seq))) continue;
                if (!waiting && _my.Applied.Contains(seq) &&
                    (unappliedOnly || !_my.AppliedAt.TryGetValue(seq, out var at) || at <= _clock + 1e-6)) continue;
                if (c.Kind == GameSession.MatchCmdLineup)
                {
                    foreach (var edit in c.Edits)
                        list.Add(new MatchCommandRecord { Kind = edit.Kind, A = edit.A, B = edit.B, Chain = c.Chain, RequestId = c.RequestId });
                }
                else if (c.Kind == GameSession.MatchCmdSub || c.Kind == GameSession.MatchCmdWithdraw || c.Kind == GameSession.MatchCmdMove)
                    list.Add(c);
            }
            return list;
        }
        /// <summary>Sahadakiler (all içindeki OnPitch) + bekleyen değişikliklerim, kayıt sırasıyla: giren çıkanın yerine (boşluk doldurmada sakatın eski yerine), sakat çıkışı listeden düşer, mevki komutu yeri değiştirir.
        /// Uygulanmış olan yinelenmez (giren zaten sahadaysa atlanır). pendingIn: bindirmeyle sahaya giren oyuncular (diziliş panelinde ve şeritte çerçevesi mavi).
        /// Boşluğa giren motorun koyduğu yere konur (MatchSim.HolesOf — kalede duran sakatlandıysa kaleye geçenin boşalttığı yer; dolu olsa da: taslakta başka yere konduysa ardından mevki komutu gider). Kaleyi kim tutuyorsa kalecidir.</summary>
        private List<LivePlayer> WithPending(List<LivePlayer> all, List<MatchCommandRecord> pend, HashSet<int> pendingIn)
        {
            var on = all.Where(p => p.OnPitch).ToList();
            if (pend.Count == 0) return on;
            var holes = _my?.Engine.HolesOf(MyTeam);
            LivePlayer Moved(LivePlayer lp, string slot, bool gk) => new LivePlayer { PlayerId = lp.PlayerId, Slot = slot, OnPitch = true, Gk = gk, Used = lp.Used, Row = Lineup.Slot(slot)?.Row ?? lp.Row, Energy = lp.Energy, Rec = lp.Rec, Mood = lp.Mood };
            foreach (var c in pend)
            {
                if (c.Kind == GameSession.MatchCmdSub)
                {
                    if (on.Any(p => p.PlayerId == c.B)) continue;   // giren sahada: uygulanmış
                    var inLp = all.FirstOrDefault(p => p.PlayerId == c.B); if (inLp == null) continue;
                    int k = on.FindIndex(p => p.PlayerId == c.A);
                    string slot; bool gk;
                    if (k >= 0) { slot = on[k].Slot; on.RemoveAt(k); }
                    else
                    {   // sakatlıkla boşalan yer dolduruluyor: motorun koyacağı yer (MatchSim.FillGap ile aynı — kalede duranın boşluğunda kaleye geçenin eski yeri)
                        var gap = all.FirstOrDefault(p => p.PlayerId == c.A); if (gap == null) continue;
                        slot = holes != null && holes.TryGetValue(c.A, out var hole) ? hole : gap.Slot;
                    }
                    gk = slot == "GK";
                    on.Add(Moved(inLp, slot, gk)); pendingIn?.Add(inLp.PlayerId);
                }
                else if (c.Kind == GameSession.MatchCmdWithdraw) on.RemoveAll(p => p.PlayerId == c.A);
                else
                {
                    int k = on.FindIndex(p => p.PlayerId == c.A);
                    if (k >= 0 && c.B >= 0 && c.B < Lineup.Pitch.Length) on[k] = Moved(on[k], Lineup.Pitch[c.B].Code, Lineup.Pitch[c.B].IsGk);   // kaleye geçen kaleci olur, kaleden çıkan saha oyuncusu
                }
            }
            return on;
        }
        /// <summary>Taslakta kullanılabilecek değişiklik hakkı: motordaki hak − motora henüz uygulanmamış onaylı değişikliklerim − bu taslaktakiler.</summary>
        private int SubsLeftNow => _my.Engine.SubsLeft(MyTeam) - PendingMine(true).Count(c => c.Kind == GameSession.MatchCmdSub) - DraftSubCount;
        /// <summary>Taslağın üstüne kurulduğu kadro: motorun şimdiki 11'i + motora henüz uygulanmamış onaylı değişikliklerim (oyuncu → yer).</summary>
        private Dictionary<int, string> BaseSlots() => WithPending(_my.Engine.Live(MyTeam).ToList(), PendingMine(true), null).GroupBy(p => p.PlayerId).ToDictionary(g => g.Key, g => g.First().Slot);

        /// <summary>Kaydedilmiş, henüz uygulanmamış stil / mentalite komutu (sonraki sahiplikte uygulanacak) — alt şeritte hemen, "from next possession" notuyla gösterilir.</summary>
        private MatchCommandRecord PendingTactic()
        {
            MatchCommandRecord last = null;
            foreach (var (seq, c) in Session.MatchCommandsIndexed(_my.Match))
            {
                if (c.ClubId != MyClub.Id || _my.Applied.Contains(seq)) continue;
                if (c.Kind == 1) last = c;
                else if (c.Kind == GameSession.MatchCmdPreset)
                {   // hazır taktiğe geçiş: stil ve mentalite o yuvanınki
                    var pt = _my.Engine.PresetTactic(MyTeam, c.A);
                    if (pt != null) last = new MatchCommandRecord { MatchKey = c.MatchKey, Chain = c.Chain, ClubId = c.ClubId, Kind = 1, A = (int)pt.Style, B = (int)pt.Mentality };
                }
            }
            return last;
        }

        /// <summary>Şu an oynanan hazır taktik (kulübün yuvası 0–2; −1: yok): motordaki, üstüne kaydedilmiş ama henüz uygulanmamış komutlarla — hazır taktik komutu o yuva, elle stil değişimi −1.</summary>
        private int CurrentPreset()
        {
            var e = _my.Engine; int team = MyTeam; int cur = e.PresetOf(team); int style = (int)(e.TacticOf(team)?.Style ?? TacticStyle.ControlPossession);
            foreach (var (seq, c) in Session.MatchCommandsIndexed(_my.Match))
            {
                if (c.ClubId != MyClub.Id || _my.Applied.Contains(seq)) continue;
                if (c.Kind == GameSession.MatchCmdPreset) { var pt = e.PresetTactic(team, c.A); if (pt != null) { cur = c.A; style = (int)pt.Style; } }
                else if (c.Kind == 1) { if (c.A != style) cur = -1; style = c.A; }
            }
            return cur;
        }

        // ---------- haylayt seçimi ----------
        /// <summary>Haylayt mı — gol tehlikesi ağırlıklı: gol ve büyük pozisyon (Highlight ≥ 3), sayılan kontra (MatchChain.Counter) ile kart / sakatlık / ofsayt ve penaltı her zaman; sıradan şut (Highlight 2) en yüksek xG'sine göre %100 (xG ≥ 0,10) / %65 (0,06–0,10) / %45 (0,03–0,06) / %30 (uzak şut);
        /// şutsuz atak yalnız top ceza sahasına girdiyse (Depth ≥ 88,5 — kenar ortası ve korner sayılmaz; ≥ 6 sn) %15, orta sahada ya da son üçlüğün başında biten atak hiç; şutu gösterilmeyen ya da şutsuz duran top (korner, son üçlükte serbest vuruş) %50;
        /// ayrıca her 7,5 dakikalık pencerede henüz haylayt gösterilmediyse, pencerelerin %30'unda, pencerenin rastgele bir anından (%30–85) sonraki ilk sıradan sahiplik ("sıradan parça" — maça bağlanma hissi).
        /// Ölçü (4 eşleşme × 25 maç): 29,8 haylayt/maç — önceki kural (xG ≥ 0,06 her zaman, %65/%40, ceza sahası %20, duran top her zaman, dolgu %40) 35,8 veriyordu, çok sık geliyordu.</summary>
        private bool IsHighlight(MatchChain c)
        {
            if (c.Highlight >= 3) return true;
            if (c.Counter) return true;   // sayılan kontra (motorun işareti — MatchSim.BreakWatch): her zaman, top kapmadan başlayarak (HighlightStart)
            if (c.Highlight == 2) { double xg = MaxXg(c); if (Noise(c.Index, 3) < (xg >= 0.10 ? 1.0 : xg >= 0.06 ? 0.65 : xg >= 0.03 ? 0.45 : 0.30)) return true; }   // sıradan şut: xG ≥ 0,10 her zaman, 0,06–0,10 %65, 0,03–0,06 %45, uzak şut %30
            if (c.Highlight == 1 && c.Depth >= 88.5 && c.EndSecond - c.StartSecond >= 6 && Noise(c.Index, 4) < 0.15) return true;   // şutsuz ama ceza sahasına girmiş atak (sürüş, ikili mücadele, kesilen pas): %15
            if (SetPieceSecond(c) >= 0 && (HasPenalty(c) || Noise(c.Index, 5) < 0.50)) return true;   // tehlikeli duran top: penaltı her zaman; korner / son üçlükte serbest vuruş %50 (her zaman gösterilince şutu gösterilmeyen sahiplikleri de geri alıyor, haylayt sayısı şişiyordu) — haylayt doğrudan duran topla başlar
            foreach (var x in c.Events) if (x.Type == MatchEventType.YellowCard || x.Type == MatchEventType.RedCard || x.Type == MatchEventType.Injury || x.Type == MatchEventType.Offside) return true;   // ofsayt düdüğüyle biten atak da: pas, koşu, düdük ve rakibin serbest vuruşu
            int w = c.StartSecond / 450;   // 7,5 dakikalık pencereler: henüz haylayt gösterilmemiş pencerede %30 ile sıradan bir parça (maça bağlanma hissi)
            if (_shownWindows.Contains(w)) return false;
            double h1 = Noise(w, 1), h2 = Noise(w, 2);
            if (h1 >= 0.30) return false;
            double fillerAt = 450 * w + 450 * (0.3 + 0.55 * h2);
            return c.StartSecond >= fillerAt;
        }

        private static double MaxXg(MatchChain c) { double m = 0; foreach (var x in c.Events) if ((x.Type == MatchEventType.Chance || x.Type == MatchEventType.Goal) && x.Xg > m) m = x.Xg; return m; }
        private static bool HasPenalty(MatchChain c) { foreach (var x in c.Events) if (x.Type == MatchEventType.Penalty) return true; return false; }
        /// <summary>Sahiplikte verilen ilk penaltının saniyesi (motorun Penalty olayı — faul anı); yoksa −1.</summary>
        private static int PenaltySecond(MatchChain c) { foreach (var x in c.Events) if (x.Type == MatchEventType.Penalty) return x.Second; return -1; }

        private double Noise(int a, int b) { unchecked { uint h = (uint)(_my.Seed * 2654435761u) ^ (uint)(a * 40503 + b * 97); h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15; return (h % 10007) / 10007.0; } }

        private MatchChain NextHighlight(double from)
        {
            var ch = _my.Engine.Report.Chains;
            for (int i = 0; i < ch.Count; i++) if (ch[i].EndSecond > from && !_shownChains.Contains(ch[i].Index) && IsHighlight(ch[i])) return ch[i];
            return null;
        }

        /// <summary>Sahiplikteki tehlikeli duran topun saniyesi: hücum eden takımın korneri, rakibin son üçlükte yaptığı faulün serbest vuruşu, penaltı; yoksa −1.</summary>
        private static int SetPieceSecond(MatchChain c)
        {
            foreach (var x in c.Events)
            {
                if (x.Type == MatchEventType.Corner && x.Team == c.Team) return x.Second;
                if (x.Type == MatchEventType.Foul && x.Team != c.Team && x.Phase == MatchPhase.Create) return x.Second;
                if (x.Type == MatchEventType.Penalty) return x.Second;
            }
            return -1;
        }

        /// <summary>Haylaytın başı — her zaman rakip kaleden uzak bir yer ya da bir duran top. Kilit an: ilk kilit olay (şut, gol, kart, sakatlık, penaltı); olay yoksa atağın en derin anı.
        /// Sahiplikte tehlikeli duran top varsa (korner, son üçlükte serbest vuruş, penaltı) haylayt onunla başlar. Yoksa kilit andan en az 6 sn geriye gidilerek topun rakip kaleye en az 45 m uzakta
        /// olduğu (kimde olursa olsun) ya da ölü olduğu son an bulunur (28 sn içinde); oradan geriye izlenir (en çok 8 sn): ölü top görülürse oradan (taç, serbest vuruş, kale vuruşu),
        /// top rakipten kazanıldıysa kazanmadan ~1 sn önce (kendi ceza sahamızdaysa kazanma anında — rakibin atağı gösterilmez), kendi sahipliğimizse 8 sn'ye kadar geriden; top orada da uzaktaysa 1,5 sn giriş payı.
        /// 28 sn boyunca top rakip kalenin yakınındaysa ve hiç ölmediyse (sürekli baskı, rakibin uzun kurulumu) topun o aralıkta en uzakta olduğu andan. Haylayt kilit andan en çok 25 sn önce başlar. Devre arası aşılmaz.</summary>
        /// <summary>Ölü top karesinden geriye: top ölü kaldığı sürece en çok 2 sn geriye gidilir (taç atıcısının çizgi dışında durduğu, vurucunun topun başında beklediği an görünür); ölü olmayan kareye gelince durur.</summary>
        private double DeadBack(double t)
        {
            var e = _my.Engine; double s0 = t;
            for (double u = t - 0.5; u >= t - 2.0; u -= 0.5) { var f = e.FrameAt(u, out _); if (f == null || !f.Dead) break; s0 = u; }
            return s0;
        }

        private const double CounterLeadIn = 2.0, CounterSpan = 30.0;   // yalnız arayüz: kontra haylaytı sahipliğin başından (top kapma) bu kadar sn önce başlar; kilit an top kapmadan en çok bu kadar sn sonraysa
        private double HighlightStart(MatchChain c)
        {
            var e = _my.Engine; var r = e.Report;
            double floor = PeriodStart(e, c.StartSecond + 0.02);
            bool attackRight = AttacksRight(c);
            double Gx(SimFrame f) => attackRight ? f.BallX : MatchSim.L - f.BallX;
            KeyWindow(c, out double key, out _);
            if (c.Counter && key - c.StartSecond <= CounterSpan) return Math.Max(floor, c.StartSecond - CounterLeadIn);   // kontra: haylayt top kapmadan başlar (kapma, çıkış ve bitiş tek parça); kilit an çok sonradaysa (kontra söndü, uzun sahiplik) olağan kural
            int pen = PenaltySecond(c);   // penaltı: haylayt faulden MatchPenaltyHighlightLead sn önce başlar — faul, afiş, dizilişe yürüyüş, vuruş hepsi görünür (kurulum ≈ 15 sn: 25 sn sınırı işlemez)
            if (pen >= 0 && pen <= key) return Math.Max(floor, pen - GameConfig.Current.MatchPenaltyHighlightLead);
            int sp = SetPieceSecond(c);
            if (sp >= 0 && sp <= key && key - sp <= 25) return Math.Max(floor, sp - 1);   // duran top varsa (kilit andan en çok 25 sn önce) haylayt onunla başlar: korner / serbest vuruş dizilişi ve vuruş görünür
            var ours11 = new HashSet<int>(e.Live(c.Team).Select(lp => lp.PlayerId));
            double lo = Math.Max(floor, key - 28), tf = -1; SimFrame f0 = null;
            for (double t = key - 6; t >= lo; t -= 0.5)
            {
                var f = e.FrameAt(t, out _); if (f == null) break;
                if (f.Dead || Gx(f) <= 60) { tf = t; f0 = f; break; }   // duran top ya da top uzakta (kimde olursa olsun: rakipten kazanma da görünür)
            }
            if (tf < 0)
            {
                // 28 sn boyunca top rakip kalenin yakınında ve hiç ölmedi (sürekli baskı ya da rakibin uzun kurulumu): topun en uzakta olduğu andan
                double far = double.MaxValue, tfar = key - 20;
                for (double t = key - 6; t >= lo; t -= 0.5) { var f = e.FrameAt(t, out _); if (f == null) break; double g = Gx(f); if (g < far) { far = g; tfar = t; } }
                return Math.Max(floor, tfar - 1.5);
            }
            if (f0.Dead) return Math.Max(floor, DeadBack(tf));   // ölü top: duruşu da göster (en çok 2 sn geriye — taç atıcısı çizginin dışında, vurucu topun başında)
            bool ownBox = Gx(f0) < 20;
            double start = tf, oppSince = -1;
            for (double t = tf - 0.5; t >= Math.Max(Math.Max(lo, tf - 8), key - 25); t -= 0.5)   // haylayt kilit andan en çok 25 sn önce başlar
            {
                var f = e.FrameAt(t, out _); if (f == null) break;
                if (f.Dead) { start = DeadBack(t); break; }                   // taç, serbest vuruş, kale vuruşu: oradan (duruşuyla, en çok 2 sn)
                if (Gx(f) > 60) break;                                         // daha önce ileride dolaşan top: o kısmı alma
                bool opp = f.Holder >= 0 && !ours11.Contains(f.Holder);
                if (opp) { if (ownBox) break; if (oppSince < 0) oppSince = t; if (oppSince - t >= 1.0) break; } else oppSince = -1;
                start = t;
            }
            var fl = e.FrameAt(start - 1.5, out _);
            if (fl != null && (fl.Dead || Gx(fl) <= 60)) start -= 1.5;   // giriş payı, ancak top orada da uzaktaysa (yoksa haylayt kale önünden başlardı)
            return Math.Max(floor, start);
        }

        /// <summary>Hücum eden takım motor çerçevesinde sağa mı oynuyor: motor kendi çerçevesinde kalır — ev sahibi BÜTÜN MAÇ sağa hücum eder; ikinci yarıyı yalnız ekran (MatchScene) aynalar.
        /// Haylayt hesapları motor karelerine baktığından yön yarıya göre çevrilmez (çevrilince ikinci yarıda "top geriye alındı" kuralı ceza sahasındaki atağı kesiyor, başlangıç atağın ortasına düşüyordu).</summary>
        private static bool AttacksRight(MatchChain c) => c.Team == 0;

        private static bool IsKeyEvent(MatchEvent x) => x.Type == MatchEventType.Chance || x.IsGoal || x.Type == MatchEventType.YellowCard || x.Type == MatchEventType.RedCard || x.Type == MatchEventType.Injury || x.Type == MatchEventType.Penalty || x.Type == MatchEventType.Offside;

        /// <summary>Sahipliğin kilit penceresi. Çapa: gol, yoksa en yüksek xG'li kilit olay (şut, kart, sakatlık, penaltı); first = çapadan en çok 25 sn önceki ilk kilit olay, last = çapadan en çok 25 sn sonraki son kilit olay
        /// (aynı sahiplikte 73 sn arayla iki şut varsa haylayt ikisini birden kapsamaz, önemli olanı alır). Kilit olay yoksa ikisi de atağın en derin anıdır (top rakip kaleye en yakın) — motor o kareleri henüz üretmediyse eldekilerin en derini.</summary>
        private void KeyWindow(MatchChain c, out double first, out double last)
        {
            MatchEvent anchor = null;
            foreach (var x in c.Events) if (IsKeyEvent(x) && (anchor == null || x.IsGoal || (!anchor.IsGoal && x.Xg > anchor.Xg))) anchor = x;
            if (anchor != null)
            {
                first = last = anchor.Second;
                foreach (var x in c.Events) if (IsKeyEvent(x) && x.Second >= anchor.Second - 25 && x.Second <= anchor.Second + 25) { if (x.Second < first) first = x.Second; if (x.Second > last) last = x.Second; }
                return;
            }
            var e = _my.Engine; bool right = AttacksRight(c);
            double best = -1, key = c.EndSecond;
            for (double t = c.StartSecond; t <= c.EndSecond; t += 0.5) { var f = e.FrameAt(t, out _); if (f == null || f.T < t - 0.3) break; double g = right ? f.BallX : MatchSim.L - f.BallX; if (g > best) { best = g; key = t; } }
            first = last = key;
        }

        /// <summary>Haylaytın OLAĞAN bitişi (HighlightEnd bunu sakin bir ana taşır): tehlike bitince. Golde golden MatchGoalHighlightTail sn sonra (ağ + sevinç). Ofsaytta rakibin serbest vuruşu kullanıldıktan 1,5 sn sonra. Yoksa kilit andan (son kilit olay ya da şutsuz atakta en derin an) sonra kareler izlenir:
        /// top hücum eden takımdayken kesilmez — rakip kapınca ya da top oyun dışına çıkınca 2 sn sonra, top rakip kaleden 37 m'den uzağa alınıp 3 sn orada kalınca biter;
        /// top hücum eden takımın lehine tehlikeli bir duran topla öldüyse (korner, son üçlükte serbest vuruş, penaltı) haylayt kesilmez: diziliş, vuruş ve sonrası izlenir (eskiden korner kazanılınca 2 sn sonra bitiyordu);
        /// en az kilit an + 4,5 sn, en çok sahipliğin bitişi + 3 sn (duran topla 40 sn). Motor henüz o kareleri üretmediyse eldeki son kareye göre geçici bir bitiş döner; Tick bitişe gelince yeniden hesaplar.</summary>
        private double BaseEnd(MatchChain c)
        {
            var e = _my.Engine;
            KeyWindow(c, out _, out double from);   // son kilit olay (şut, kart…) ya da şutsuz atakta en derin an; faul, korner gibi sıradan olaylar haylaytı uzatmaz
            if (c.Goal) return from + GameConfig.Current.MatchGoalHighlightTail;   // golde: ağ ve sevinç görünür (9 sn; motorun sevinci 9–12 sn — haylayt sevinç bitmeden kesilir, santraya yürüyüş görünmez)
            // Ofsayt düdüğüyle biten atak: düdük, diziliş ve rakibin serbest vuruşu görünür — top yeniden oyuna girdikten 1,5 sn sonra biter (en çok düdükten 12 sn sonra; vurucu oyalanıyorsa beklenmez)
            MatchEvent off = null; foreach (var x in c.Events) if (x.Type == MatchEventType.Offside) off = x;
            if (off != null && off.Second >= from - 1)
            {
                for (double t = off.At + 0.5; t <= off.At + 12; t += 0.5)
                {
                    var f = e.FrameAt(t, out _);
                    if (f == null || f.T < t - 0.3) return Math.Max(from + 4.5, t);   // kare henüz üretilmedi: geçici bitiş (Tick bitişe gelince yeniden sorar)
                    if (!f.Dead) return Math.Max(from + 4.5, t + 1.5);               // serbest vuruş kullanıldı
                }
                return off.At + 12;
            }
            double end = from + 4.5;
            var ours11 = new HashSet<int>(e.Live(c.Team).Select(lp => lp.PlayerId));
            bool right = AttacksRight(c);
            double cap = c.EndSecond + 3.0, limit = Math.Min(c.EndSecond + 2.5, from + (HasPenalty(c) ? 45 : 30));   // şutsuz baskı en çok 30 sn uzar (penaltı kurulumu beklenirken 45: vuruş henüz üretilmediyse haylayt kesilmez)
            bool live = false, ours = true; double backSince = -1;   // ours: top havadayken (tutan yok) son tutana göre
            bool DangerousDead(double at) => c.Events.Any(x => x.At >= at - 3.0 && x.At <= at + 0.5 && (x.Type == MatchEventType.Corner && x.Team == c.Team || x.Type == MatchEventType.Foul && x.Team != c.Team && x.Phase == MatchPhase.Create || x.Type == MatchEventType.Penalty));
            for (double t = from + 0.5; t <= limit; t += 0.5)
            {
                var f = e.FrameAt(t, out _);
                if (f == null || f.T < t - 0.3) break;   // kare henüz üretilmedi: eldeki kadarıyla (geçici) bitiş
                if (!f.Dead) live = true;
                if (f.Holder >= 0) ours = ours11.Contains(f.Holder);
                if (live && f.Dead)
                {
                    if (DangerousDead(t)) { live = false; ours = true; backSince = -1; limit = Math.Min(c.EndSecond + 2.5, from + 40); end = Math.Max(end, t + 2.0); continue; }   // lehimize korner / serbest vuruş / penaltı: bekle, vuruş ve sonrası izlenir
                    return Math.Max(end, t + 2.0);            // top oyun dışı (aut, taç, faul, kurtarış sonrası kale vuruşu)
                }
                if (!live) { end = Math.Max(end, Math.Min(t + 2.5, cap)); continue; }   // duran top bekleniyor (diziliş)
                if (!ours) return Math.Max(end, t + 2.0);                      // rakip kaptı
                double gx = right ? f.BallX : MatchSim.L - f.BallX;
                if (ours && gx < 68) { if (backSince < 0) backSince = t; if (t - backSince >= 3) return Math.Max(end, backSince + 1.5); }   // atak bitti, top geriye alındı
                else backSince = -1;
                end = Math.Max(end, Math.Min(t + 2.5, cap));
            }
            return end;
        }

        /// <summary>HAYLAYTIN BİTİŞİ: olağan bitiş (BaseEnd) sakin bir ana düşmeli — haylayt atağın ortasında kesilmez (forvet kaleciyle karşı karşıyayken "pat" bitmez). Sakin an (Calm): top ölü
        /// (taç, korner, aut, faul, gol sonrası) ya da topun sahibi hücum ettiği kaleye MatchHighlightCalmDist (35) m'den uzakta; ve MatchHighlightShotLook (6) sn içinde şut yok, MatchHighlightDangerLook (4) sn
        /// içinde top sahibinin hücum ettiği kaleye MatchHighlightDangerDist (25) m'den yaklaşmıyor (hızlı atak). Olağan bitiş sakin değilse haylayt ilk sakin ana kadar uzar (ölü topta 1,5 sn, değilse 0,5 sn
        /// sonrası; en çok MatchHighlightMaxExtend (20) sn) — atak biter, şutu ya da kaybı görünür; o sürede sakin an yoksa kilit andan (+3 sn) sonraki son sakin anda kesilir (o pozisyona hiç girilmez).
        /// Bakış motorun önden ürettiği karelere dayanır (motor gösterim saatinin Lookahead sn önündedir); kare henüz yoksa bitiş geçicidir, akış bitişe gelince yeniden hesaplar.
        /// Ölçü (yapay zekâ çiftleri, 56 maç, kuralın başsız kopyasıyla): kesme anında son 35 m'de canlı atak %0,1, kesmeden sonraki 5 sn içinde topun kaleye 25 m'ye girdiği %0,7 (kuralsız ve ters yönle %6 / %8);
        /// maçta 23,7 haylayt, ortalama 26,5 sn; hücum eden takım kaleye 35 m'den yakınken başlayan haylayt %4 (ters yönle %7).</summary>
        private double HighlightEnd(MatchChain c)
        {
            var cfg = GameConfig.Current;
            double e0 = BaseEnd(c);
            var calm = Calm(e0); if (calm != false) return e0;   // sakin ya da kare henüz yok (geçici bitiş)
            double max = Math.Max(0, cfg.MatchHighlightMaxExtend);
            for (double t = e0 + 0.5; t <= e0 + max; t += 0.5)
            {
                var k = Calm(t);
                if (k == null) return t;   // motor oraya henüz gelmedi: geçici bitiş (akış bitişe gelince yeniden sorar)
                if (k == true) { var f = _my.Engine.FrameAt(t, out _); return f != null && f.Dead ? t + 1.5 : t + 0.5; }   // atak bitti: top oyun dışında (çıkışı görünür) ya da tehlike uzakta
            }
            KeyWindow(c, out _, out double from);
            for (double t = e0 - 0.5; t >= from + 3; t -= 0.5) if (Calm(t) == true) return t;   // uzayınca da sakin an yok: atağa hiç girilmez
            return e0 + max;
        }

        /// <summary>Haylaytın kesilebileceği sakin an mı (HighlightEnd); kare henüz üretilmediyse null. Bakış penceresi motorun ürettiği yere kadardır ve devre arasını aşmaz.</summary>
        private bool? Calm(double t)
        {
            var e = _my.Engine; var cfg = GameConfig.Current;
            var f = e.FrameAt(t, out _); if (f == null || f.T < t - 0.3) return e.Done ? true : (bool?)null;
            double half = PeriodEnd(e, t);   // sıradaki bölüm sınırı (devre, uzatma arası, uzatmanın devresi, atışlar) aşılmaz
            double Horizon(double look) { double h = Math.Min(t + look, e.Done ? double.MaxValue : e.Time); return Math.Min(h, half); }
            double hs = Horizon(cfg.MatchHighlightShotLook);
            foreach (var x in e.Report.Events) if ((x.Type == MatchEventType.Chance || x.IsGoal) && x.At > t && x.At <= hs) return false;   // şut geliyor
            double hd = Horizon(cfg.MatchHighlightDangerLook);
            for (double u = t + 0.5; u <= hd; u += 0.5)   // hızlı atak: top birkaç sn içinde kaleye yaklaşacak
            {
                var g = e.FrameAt(u, out _); if (g == null || g.T < u - 0.3) break; if (g.Dead) continue;
                var (tm, d) = BallOwner(u); if (tm >= 0 && d < cfg.MatchHighlightDangerDist) return false;
            }
            if (f.Dead) return true;
            var (team, dist) = BallOwner(t);
            return team < 0 || dist >= cfg.MatchHighlightCalmDist;
        }

        /// <summary>Topun sahibi (tutan; top havada ya da boştaysa son 6 sn içindeki son tutan, ölü top araya girmeden) ve o takımın hücum ettiği kaleye uzaklık (m, motor çerçevesi); sahibi yoksa (−1, ∞).</summary>
        private (int team, double dist) BallOwner(double t)
        {
            var e = _my.Engine; var f = e.FrameAt(t, out _); if (f == null) return (-1, double.MaxValue);
            if (_hlTeamOf == null || _hlTeamEngine != e) { _hlTeamEngine = e; _hlTeamOf = new Dictionary<int, int>(); for (int k = 0; k < 2; k++) foreach (var lp in e.Live(k)) _hlTeamOf[lp.PlayerId] = k; }
            int h = f.Holder;
            for (double u = t - 0.5; h < 0 && u >= t - 6; u -= 0.5) { var g = e.FrameAt(u, out _); if (g == null || g.Dead) break; h = g.Holder; }
            if (h < 0 || !_hlTeamOf.TryGetValue(h, out int team)) return (-1, double.MaxValue);
            return (team, team == 0 ? MatchSim.L - f.BallX : f.BallX);   // motor çerçevesi: ev sahibi sağa hücum eder
        }
        private Dictionary<int, int> _hlTeamOf; private MatchSim _hlTeamEngine;

        /// <summary>Topun ağa girdiği an: şut anından (shotAt — olayın tam saati) sonraki kareler sırayla taranır, topun kale çizgisini geçtiği ilk ölü kare. Motor oraya henüz gelmediyse −1
        /// (her karede yeniden sorulur); NetSearchSeconds içinde yoksa vuruş + 0,8 sn.</summary>
        private double NetSecond(double shotAt)
        {
            var e = _my.Engine; var fr = e.Frames;
            int lo = 0, hi = fr.Count;
            while (lo < hi) { int mid = (lo + hi) / 2; if (fr[mid].T < shotAt) lo = mid + 1; else hi = mid; }   // şut anındaki ya da sonraki ilk kare
            for (int i = lo; i < fr.Count; i++)
            {
                var f = fr[i];
                if (f.T > shotAt + NetSearchSeconds) return shotAt + 0.8;
                if (f.Dead && (f.BallX > MatchSim.L || f.BallX < 0)) return f.T;   // ölü karenin kendisi: top ağda
            }
            return e.Done ? shotAt + 0.8 : -1;   // kare henüz yok: motor oraya gelmedi
        }
        private const double NetSearchSeconds = 8;
        /// <summary>Golün ekranda sayıldığı an (topun ağa girdiği kare — NetSecond): skor, yorum satırı ("GOAL! …"), golcü / asist işaretleri, gol sesi ve afişi, öteki ekranlara bildirim ancak o zaman;
        /// şut anında (olayın saati) gol belli olmaz. Ağlara giden ama sayılmayacak gol (geç bayrak) için de aynı an. Kare henüz yoksa double.MaxValue (sonra yeniden sorulur).</summary>
        private double GoalShownAt(MatchEvent e)
        {
            if (e.Measurement != null) return e.Measurement.Arrival;
            if (e.Type == MatchEventType.OwnGoal || e.Type == MatchEventType.NonShotGoal) return e.At;
            if (_goalNet.TryGetValue(e, out var t)) return t;
            t = NetSecond(e.At); if (t < 0) return double.MaxValue;
            _goalNet[e] = t; return t;
        }
        private readonly Dictionary<MatchEvent, double> _goalNet = new Dictionary<MatchEvent, double>();
        private static bool InNetEvent(MatchEvent e) => e.IsGoal || e.Type == MatchEventType.Chance && e.Outcome == ShotOutcome.Goal;

        private void EnterHighlight(MatchChain c)
        {
            _skipping = false; _hlChain = c; _hlEnd = HighlightEnd(c); _shownWindows.Add(c.StartSecond / 450); _shownChains.Add(c.Index);
            _hlLog.Add((c, _clock));
            _scene.Update(_clock, 100);   // anında yerleş
            _audioIdx = _my.Engine.FrameIndexAfter(_clock); MatchAudio.Instance?.SetQuiet(false);
            if (_status != null && !_paused) _status.text = GameSession.CompetitionLabel(_my.Match.Competition);
        }

        private void EnterSkip()
        {
            _skipping = true; _hlEnd = -1; _hlChain = null; MatchAudio.Instance?.SetQuiet(true);
            if (_status != null && !_paused) _status.text = GameSession.CompetitionLabel(_my.Match.Competition) + "  ▶▶";
        }

        // =====================================================================
        // Başlık: amblemler, skor, saat, düğmeler
        // =====================================================================
        private VisualElement Header()
        {
            var h = new VisualElement(); h.AddToClassList("row"); h.AddToClassList("mp-head");
            var hc = HomeClub; var ac = AwayClub;
            var left = new VisualElement(); left.AddToClassList("row"); left.style.alignItems = Align.Center; left.style.flexGrow = 1; left.style.justifyContent = Justify.FlexEnd;
            var hn = new Label(hc?.DisplayName ?? "?"); hn.AddToClassList("mp-team"); left.Add(hn); left.Add(ClubLogos.Badge(hc, 40, 12));
            h.Add(left);
            // Orta blok: skor, hemen altında maç saati (büyük, ortalı) — saat kontrol şeridinin sol köşesinden buraya taşındı
            var mid = new VisualElement(); mid.AddToClassList("mp-score-block");
            _score = new Label("0 - 0"); _score.AddToClassList("mp-score"); mid.Add(_score);
            // saat satırı: saat ortada; uzatma tabelası saatin hemen sağında, satırın dışına taşan mutlak konumda (yükseklik ve ortalama değişmez)
            var clockRow = new VisualElement(); clockRow.AddToClassList("mp-clock-row");
            _clockLbl = new Label("0'"); _clockLbl.AddToClassList("mp-clock"); clockRow.Add(_clockLbl);
            _addedLbl = new Label("") { pickingMode = PickingMode.Ignore, tooltip = "Added time" }; _addedLbl.AddToClassList("mp-added"); _addedLbl.style.display = DisplayStyle.None; clockRow.Add(_addedLbl); _addedShown = -1;
            _noteLbl = new Label("") { pickingMode = PickingMode.Ignore }; _noteLbl.AddToClassList("mp-score-note"); clockRow.Add(_noteLbl);   // rövanşta toplam skor, atışlarda atış skoru: saatin hemen SOLUNDA, satırın dışına taşan mutlak konumda (ek süre tabelasının karşılığı; başlık yüksekliği değişmez — skorun altındayken saha panelinin altında kalıyordu)
            mid.Add(clockRow);
            h.Add(mid);
            var right = new VisualElement(); right.AddToClassList("row"); right.style.alignItems = Align.Center; right.style.flexGrow = 1;
            right.Add(ClubLogos.Badge(ac, 40, 12)); var an = new Label(ac?.DisplayName ?? "?"); an.AddToClassList("mp-team"); right.Add(an);
            h.Add(right);
            var ctl = new VisualElement(); ctl.AddToClassList("row"); ctl.AddToClassList("mp-ctl"); _ctl = ctl; _attLeft = _statusMax = float.NaN;
            { var sl = CompLogos.Icon(_my.Match.Competition, 22); if (sl != null) { sl.AddToClassList("mp-status-logo"); ctl.Add(sl); } }   // durum yazısının solunda yarışmanın logosu (beyaz)
            _status = new Label(GameSession.CompetitionLabel(_my.Match.Competition) + " — press ▶ to kick off"); _status.AddToClassList("mp-status"); ctl.Add(_status);
            _aiBtn = new Button(AskHandOver) { text = "LET THE AI TAKE OVER" }; _aiBtn.AddToClassList("tool-btn"); _aiBtn.AddToClassList("mp-btn"); _aiBtn.style.marginLeft = 12; _aiBtn.style.flexShrink = 0; _aiBtn.style.display = DisplayStyle.None; ctl.Add(_aiBtn);   // yalnız host'ta, maçtaki bir menajer kopukken görünür (NetHold)
              // bütün durum yazıları aynı biçimde: 18 px kalın beyaz
            var sp = new VisualElement(); sp.style.flexGrow = 1; ctl.Add(sp); _ctlSpacer = sp;
            // seyirci: saatin altında, saat yazı tipiyle (maç gününün başında kesinleşen sayı — Sim.Attendance; yoksa yazılmaz) — konumu PlaceAttendance
            _ctlAtt = new Label(_my.Match.Attendance > 0 ? $"Attendance {_my.Match.Attendance:N0}" : "") { pickingMode = PickingMode.Ignore }; _ctlAtt.AddToClassList("mp-att");
            if (_my.Match.Attendance <= 0) _ctlAtt.style.display = DisplayStyle.None;
            ctl.Add(_ctlAtt);
            _rewBtn = new Button(ToggleRewind) { text = "", tooltip = "Rewind at the selected speed — press ▶ to play on from there" }; _rewBtn.AddToClassList("tool-btn"); _rewBtn.AddToClassList("mp-btn"); _rewBtn.AddToClassList("play"); _rewBtn.AddToClassList("rew");
            var rewIcon = new VisualElement { pickingMode = PickingMode.Ignore }; rewIcon.AddToClassList("mp-play-icon"); rewIcon.generateVisualContent += DrawRewindIcon; _rewBtn.Add(rewIcon); ctl.Add(_rewBtn);
            _rewBtn.SetEnabled(!_fixedSpeed);   // insan–insan maçı: geri sarma yok (gri) — iki ekran aynı anı gösterir (karar: hız ve görünüm gibi kapalı)
            _pauseBtn = new Button(TogglePause) { text = "", tooltip = "Play / pause" }; _pauseBtn.AddToClassList("tool-btn"); _pauseBtn.AddToClassList("mp-btn"); _pauseBtn.AddToClassList("play");
            _playIcon = new VisualElement { pickingMode = PickingMode.Ignore }; _playIcon.AddToClassList("mp-play-icon"); _playIcon.generateVisualContent += DrawPlayIcon; _pauseBtn.Add(_playIcon); ctl.Add(_pauseBtn);
            for (int i = 0; i < Speeds.Length; i++)
            {
                int idx = i; var b = new Button(() => { if (_fixedSpeed && idx != Speed1) return; _speedIdx = idx; RefreshSpeedButtons(); if (_rewinding && _status != null) _status.text = $"◀◀ REWIND ×{Speeds[_speedIdx]:0} — press ▶ to play from here"; }) { text = $"×{Speeds[i]:0}" }; b.AddToClassList("tool-btn"); b.AddToClassList("mp-btn"); b.name = "spd" + i; ctl.Add(b);
            }
            // Görünüm: HIGHLIGHTS (haylayt dışı sahiplikler hızlı geçer) / FULL MATCH (90 dakikanın tamamı seçili hızda); maç içinde değiştirilebilir, seçim kalıcı
            _hlBtn = new Button(() => SetFull(false)) { text = "HIGHLIGHTS", tooltip = "Highlights only — between chances the clock runs fast over an empty pitch" }; _hlBtn.AddToClassList("tool-btn"); _hlBtn.AddToClassList("mp-btn"); _hlBtn.style.marginLeft = 14; ctl.Add(_hlBtn);
            _fullBtn = new Button(() => SetFull(true)) { text = "FULL MATCH", tooltip = "Watch the whole match — every possession, at the selected speed (×5 ≈ 13 minutes)" }; _fullBtn.AddToClassList("tool-btn"); _fullBtn.AddToClassList("mp-btn"); ctl.Add(_fullBtn);
            RefreshModeButtons();
            if (Spec)
            {   // seyir: maçla ilgili hiçbir düğme yok — akış (▶ / ❚❚, geri sarma), hız ve görünüm o maçın menajerinin ekranından gelir; yalnız ses ve EXIT
                _rewBtn.style.display = DisplayStyle.None; _pauseBtn.style.display = DisplayStyle.None; _hlBtn.style.display = DisplayStyle.None; _fullBtn.style.display = DisplayStyle.None;
                for (int i = 0; i < Speeds.Length; i++) { var sb = ctl.Q<Button>("spd" + i); if (sb != null) sb.style.display = DisplayStyle.None; }
            }
            // Ses: VOL kaydırıcısı (0–1; tribün, efektler, çıkış müziği; PlayerPrefs'te kalır)
            var volLbl = new Label("VOL"); volLbl.AddToClassList("mp-vol-lbl"); ctl.Add(volLbl);
            var vol = new Slider(0f, 1f) { value = MatchAudio.Volume, tooltip = "Match sound volume (crowd, whistle, goal, walk-out music)" }; vol.AddToClassList("mp-vol");
            vol.RegisterValueChangedCallback(e => MatchAudio.SetVolume(e.newValue)); ctl.Add(vol);
            _contBtn = new Button(() => { SuperLig.Core.Data.GameLog.Event(World.Calendar.Today, $"maç ekranı (koltuk {Boot.LocalSeat}): CONTINUE (şerit)"); MatchAudio.Instance?.StopCrowd(); if (Spec) { UIShell.Instance.ExitWatch(); return; } UIShell.Instance.MatchWatched(_my.Match.Key); UIShell.Instance.AfterMatch(); }) { text = AfterMatchLabel }; _contBtn.AddToClassList("setup-btn"); _contBtn.AddToClassList("compact"); _contBtn.style.display = DisplayStyle.None; _contBtn.style.marginLeft = 10; ctl.Add(_contBtn);
            var exit = new Button(() =>
            {
                if (Spec) { MatchAudio.Instance?.StopCrowd(); UIShell.Instance.ExitWatch(); return; }   // seyir: skor sayfasına döner (maç sürer)
                if (_intro) EndIntro(false); if (_rewinding) StopRewind(); if (!_paused && !_finished) TogglePause(); ReportScreen(); if (_lockstep) Declare(int.MaxValue); LogClose(false); MatchAudio.Instance?.StopCrowd(); UIShell.Instance.ExitMatch();
            }) { text = "EXIT", tooltip = Spec ? "Back to the latest scores" : "Leave the match screen (PLAY MATCH brings you back where you left off)" }; exit.AddToClassList("tool-btn"); exit.AddToClassList("mp-btn"); exit.AddToClassList("danger"); exit.style.marginLeft = 14; ctl.Add(exit);
            var box = new VisualElement(); box.Add(h); box.Add(ctl);
            // SEYREDENLER: bu maçı seyreden menajerler ekranın sol üstünde ("Watchers: Memo, Erenov") — maçı oynayanın da seyredenlerin de ekranında; kimse yoksa gizli (GameSession.WatcherMask; yarım saniyede bir bakılır)
            _watchLbl = new Label("") { pickingMode = PickingMode.Ignore }; _watchLbl.AddToClassList("mp-watchers"); _watchLbl.style.display = DisplayStyle.None; _watchMask = -1; box.Add(_watchLbl);
            RefreshWatchers(); box.schedule.Execute(RefreshWatchers).Every(500);
            RefreshSpeedButtons();
            return box;
        }

        private Label _watchLbl; private int _watchMask = -1;
        /// <summary>Bu maçı seyreden menajerlerin adları (MatchWatchCommand ile bildirilir); liste değişince yazı yenilenir.</summary>
        private void RefreshWatchers()
        {
            if (_watchLbl == null || _my == null) return;
            var ses = Session; int mask = ses == null ? 0 : ses.WatcherMask((_specMatch ?? _my.Match).Key);
            if (mask == _watchMask) return;
            _watchMask = mask;
            if (mask == 0) { _watchLbl.style.display = DisplayStyle.None; return; }
            var names = new List<string>();
            for (int seat = 0; seat < SuperLig.Core.Model.World.HumanSeats; seat++)
            {
                if ((mask >> seat & 1) == 0) continue;
                var wc = World.GetHumanClub(seat); names.Add(wc == null ? $"Manager {seat + 1}" : string.IsNullOrEmpty(wc.ManagerName) ? wc.DisplayName : wc.ManagerName);
            }
            _watchLbl.text = "Watchers: " + string.Join(", ", names); _watchLbl.style.display = DisplayStyle.Flex;
        }

        private void DrawPlayIcon(MeshGenerationContext ctx)
        {
            var p = ctx.painter2D; var r = ctx.visualElement.contentRect; float w = r.width, h = r.height;
            p.fillColor = Color.white;
            if (!_playIconPause) { p.BeginPath(); p.MoveTo(new Vector2(w * 0.12f, 0)); p.LineTo(new Vector2(w, h / 2)); p.LineTo(new Vector2(w * 0.12f, h)); p.ClosePath(); p.Fill(); }
            else
            {
                void Bar(float x0, float x1) { p.BeginPath(); p.MoveTo(new Vector2(x0, 0)); p.LineTo(new Vector2(x1, 0)); p.LineTo(new Vector2(x1, h)); p.LineTo(new Vector2(x0, h)); p.ClosePath(); p.Fill(); }
                Bar(w * 0.1f, w * 0.4f); Bar(w * 0.6f, w * 0.9f);
            }
        }
        private void SetPlayIcon(bool pause) { _playIconPause = pause; _playIcon?.MarkDirtyRepaint(); }

        private static void DrawRewindIcon(MeshGenerationContext ctx)
        {
            var p = ctx.painter2D; var r = ctx.visualElement.contentRect; float w = r.width, h = r.height; p.fillColor = Color.white;
            void Tri(float x0, float x1) { p.BeginPath(); p.MoveTo(new Vector2(x1, 0)); p.LineTo(new Vector2(x0, h / 2)); p.LineTo(new Vector2(x1, h)); p.ClosePath(); p.Fill(); }
            Tri(0, w * 0.52f); Tri(w * 0.48f, w);
        }

        // ---------- kırmızı kart: oyun durur, kırmızı kart düdüğü çalar, atılan oyuncu dairesinin üstünde kırmızı kartla 4 sn kenara yürür; ▶ sürdürür ----------
        private const double RedWalk = 4.0;
        private void RedCardShown(MatchEvent e)
        {
            if (_quietEvents) { if (!_sentOff.ContainsKey(e.PlayerId)) _sentOff[e.PlayerId] = (0, 0, -99); return; }   // geri sararken: yalnız kayıt
            var f = _my.Engine.FrameAt(e.At - 0.5, out _); var ids = _my.Engine.FrameIds; int idx = -1; for (int k = 0; k < ids.Count; k++) if (ids[k] == e.PlayerId) { idx = k; break; }
            double x = f != null && idx >= 0 && f.X[idx] >= 0 ? f.X[idx] : MatchSim.L / 2, y = f != null && idx >= 0 && f.Y[idx] >= 0 ? f.Y[idx] : MatchSim.W / 2;
            if (_my.Engine.SentOffSpot(idx, e.At + 0.01, out float fx, out float fy)) { x = fx; y = fy; }   // faul yaptığı yer: koşusunun bittiği yerden yürür (önceki karedeki yerine geri sıçramaz)
            _sentOff[e.PlayerId] = (x, y, _clock);
            if (_dots.TryGetValue(e.PlayerId, out var d)) { var nm = d.Q<Label>(className: "mp-dot-name"); if (nm != null) nm.text = Sur(e.PlayerId); }
            MatchAudio.Instance?.RedCardWhistle();
            if (Spec) return;   // seyir: oyun durmaz (menajeri durdurursa "Waiting for …")
            if (!_paused && !_finished) { _paused = true; SetPlayIcon(false); MatchAudio.Instance?.SetPaused(true); }
            if (_status != null) _status.text = e.Team == MyTeam ? $"RED CARD — {Sur(e.PlayerId)} is sent off · TACTICS & SUBS to react, ▶ to play on" : $"RED CARD — {Sur(e.PlayerId)} is sent off · press ▶ to continue";
        }

        /// <summary>SARI KART (iki takım; karar): bilgi afişi haber verir (InfoFor: "YELLOW CARD", solunda sarı kart — afiş süresince oyun bekler, sonra KENDİLİĞİNDEN sürer; ▶ gerekmez), oyuncunun dairesinin
        /// sağ üstünde sarı kart belirir ve YellowShow sn sonra kalkar (YelMark; DotName / Render: .mp-dot.booked), adı maç boyunca sarı yazılır. HIGHLIGHTS görünümünde faulle biten haylayt hemen kapanmasın diye saha
        /// YellowShow saniye daha görünür kalır (kart oyuncunun yanında görülsün). Motor beklemez (kırmızı kart ve sakatlıktaki gibi değişiklik zorunluluğu yok).</summary>
        private const double YellowShow = 4.0;   // yalnız arayüz
        /// <summary>Dairenin üstündeki sarı kart görünüyor mu: kartı gördüğü andan (gösterim saati) YellowShow sn; geri sarınca o saate göre.</summary>
        private bool YelMark(int id) => _yelAt.TryGetValue(id, out var t) && _clock >= t && _clock < t + YellowShow;
        private void YellowShown(MatchEvent e)
        {
            if (_quietEvents || Spec || _clock - e.At >= 3) return;   // geri sararken ve eski olayda yok; seyirde izlenen menajerin ekranı izlenir
            if (!_skipping && _hlEnd >= 0) _hlEnd = Math.Max(_hlEnd, _clock + YellowShow);   // gösterilen haylayt uzar (FULL MATCH'te gerek yok)
        }

        /// <summary>Kendi oyuncum sakatlandı. Orta / ağır (sahadan çıktı, yeri boş): oyun durur (motor da bekler), menajer değişiklik yapar (yedek boş yere sürüklenir), ▶ ile sürer.
        /// Çok hafif / hafif (yorgun ama oynamayı sürdürüyor): oyun DURMAZ — gerçek ağırlığı yazan afiş (MINOR INJURY · MODERATE INJURY) haber verir (afiş süresince oyun bekler), sonra kendiliğinden sürer.
        /// Motor iki durumda da o anda bekler: hafifte afiş kalkınca bırakır (Tick, _attnSoftAt), menajer afiş sırasında durdurup değişiklik yaparsa komut tam o anda uygulanır.</summary>
        private void InjuryShown(MatchEvent e)
        {
            if (_quietEvents || Spec) return;   // geri sararken yeniden durmaz; seyirde durulmaz
            _skipping = false; _hlChain = null; _hlEnd = Math.Max(_hlEnd, _clock + 8); MatchAudio.Instance?.SetQuiet(false);   // saha görünür kalsın
            bool off = _my.Engine.LiveAt(MyTeam, _clock + 0.01).Any(lp => lp.PlayerId == e.PlayerId && !lp.OnPitch);
            if (!off) { _attnSoftAt = e.At; return; }   // hafif: durmaz (afiş: InfoFor)
            if (!_paused && !_finished) { _paused = true; SetPlayIcon(false); MatchAudio.Instance?.SetPaused(true); }
            if (_status != null) _status.text = $"INJURY — {Sur(e.PlayerId)} cannot continue, you are a man short · TACTICS & SUBS to bring someone on, ▶ to play on";
        }

        /// <summary>Motorun ürettiği yeni olaylarda kendi takımımın sakatlık / kırmızı kartı var mı: varsa motor o anda bekler (_attnAt). Rakibin olayları beklemez.</summary>
        /// <summary>Benim maçım bittikten sonra günün öteki maçlarını sonuna kadar oynatır (kayıtlı komutlar sahipliğinde; kilit adımda o maçı oynayan menajer beklenir). true = bu çağrıda en az bir maç ilerledi.</summary>
        // ---------- LATEST SCORES sayfası için canlı skorlar (maçım bittikten sonra; sayfa örneği gün boyunca yaşar) ----------
        /// <summary>Maçım bitti mi (maç sonu penceresinden sonra LATEST SCORES sayfası bu sayfanın motorlarını okur).</summary>
        public bool Finished => _finished;
        /// <summary>Maç sonu düğmesinin yazısı: her kipte "LATEST SCORES ▶" (CONTINUE kendiliğinden verilmez, skor sayfasında beklenir — UIShell.AfterMatch).</summary>
        private string AfterMatchLabel => "LATEST SCORES  ▶";

        /// <summary>Günün bir maçının o anki skoru (LatestScoresPage): bitti mi, dakika yazısı ("FT" / "67'" / "45+2'" / "HT"), goller.</summary>
        public sealed class LiveScore
        {
            public Match Match; public bool Mine, Done; public int Home, Away; public string Clock;
            /// <summary>Penaltı atışlarının skoru (ev – deplasman; maç atışla bittiyse, yoksa null).</summary>
            public string Pens;
            /// <summary>Seyredilebilir mi (WATCH ▶): bitmemiş ve o maçı hâlâ ekranında oynayan bir menajer var.</summary>
            public bool Watch;
            /// <summary>Takım adlarının altına yazılanlar, zaman sırasıyla (MatchSim.ScoreItems): gol · penaltıdan gol ("(P)") · kırmızı kart (ad kırmızı) · sakatlanıp çıkan ("(inj)", turuncu; hafif sakatlıkta oyuncu değişikliğiyle çıkan yazılmaz).</summary>
            public List<ScoreItem> Items = new List<ScoreItem>();
        }

        /// <summary>Maçım bittiyse günün öteki maçlarını izin verilen yere kadar ilerletir (kilit adımda rakip menajerin bildirdiği sahipliğe kadar); bir şey ilerlediyse true. Sayfa ekranda değilken LatestScoresPage çağırır.</summary>
        public bool AdvanceOthers(double budgetMs = 8) => _finished && FinishOthers(_my == null ? budgetMs : -1);   // maçım yoksa (yalnız skor / seyir için kurulan örnek) yapay zekâ maçları baştan hesaplanır: çağrı başına bütçeli
        /// <summary>Bu örnekten seyredilebilecek maç mı (günün süren, kendi maçım olmayan maçı).</summary>
        public bool CanWatch(Match m) { if (m == null || !_finished) return false; foreach (var r in _runners) if (r != _my && r.Match.Key == m.Key) return true; return false; }
        /// <summary>Bugün maçım yok ve yapay zekâ maçlarının hesabı sürüyor mu (LATEST SCORES bu sürede sık çağırır — UIShell.PumpLiveScores).</summary>
        public bool Catching { get { if (_my != null || !_finished) return false; foreach (var r in _runners) if (!r.Engine.Done && r.Follow.Count == 0) return true; return false; } }

        /// <summary>Günün maçlarının o anki durumu: benim maçım önce (son skor), ötekiler motorun geldiği yere kadar (bitmişse FT). Golcü dakikaları olayın dakikası.</summary>
        public List<LiveScore> LiveScores()
        {
            var list = new List<LiveScore>();
            foreach (var r in _runners.OrderByDescending(x => x.Mine))
            {
                var rep = r.Engine.Report; double reveal = r.Mine ? double.MaxValue : RevealTime(r);   // o maçı izleyen menajerin ekranında olmamış gol / dakika gösterilmez
                bool done = r.Mine ? r.Engine.Done || _finished : r.Engine.Done && reveal >= rep.EndSeconds;
                var ls = new LiveScore { Match = r.Match, Mine = r.Mine, Done = done };
                if (!done && !r.Mine && !Session.DayEndPending) foreach (int sIdx in r.Follow) if (Session.MatchProgress(sIdx, r.Match.Key) != int.MaxValue) { ls.Watch = true; break; }   // gün sonu işlenirken seyir yok
                ls.Items = r.Engine.ScoreItems(reveal);   // goller (penaltı ayrı), kırmızı kartlar, sakatlanıp çıkanlar — hepsi gösterilen saniyeye kadar
                foreach (var it in ls.Items) if (it.IsGoal) { if (it.Team == 0) ls.Home++; else ls.Away++; }
                double t = Math.Min(r.Engine.Time, reveal); int pd = rep.PeriodAt(t, rep.FirstHalfSeconds > 0 && r.Engine.HalfTimeReached);
                var (mn, ad) = rep.MinuteOf((int)t, Math.Min(pd, 3));
                ls.Clock = done ? (rep.HasShootout ? "PEN" : rep.ExtraTime ? "AET" : "FT") : pd == 4 ? "PEN" : pd == 1 && t - rep.FirstHalfSeconds < 0.5 ? "HT" : pd == 2 && t - rep.EtStartSeconds < 0.5 ? "ET" : ad > 0 ? $"{mn}+{ad}'" : $"{mn}'";
                if (done && rep.HasShootout) ls.Pens = $"{rep.PensHome}-{rep.PensAway}";
                list.Add(ls);
            }
            return list;
        }

        /// <summary>budgetMs &gt; 0: çağrı en çok bu kadar sürer (ms) ve maçlar sırayla, kısa dilimlerle ilerler (hepsi birlikte akar; kalan sonraki çağrıya) — maçı olmayan menajerin örneğinde
        /// günün bütün maçları baştan hesaplandığından tek seferde saniyeler sürerdi. Bütçesiz: her maç izin verilen yere / sonuna kadar.</summary>
        private bool FinishOthers(double budgetMs = -1) { bool any = FinishOthersCore(budgetMs); NoteOthersDone(); return any; }
        /// <summary>Biten öteki maçların canlı sonucu oturuma bildirilir (maç başına bir kez): gün sonu tekrarı bununla karşılaştırılır — tutmazsa Player.log'a tanı satırı (GameSession.Diagnostic).
        /// Başka menajerin maçı kilit adımla onun komutları geldikçe ilerler; bittiğinde buradaki sonuç onun ekranındakidir.</summary>
        private void NoteOthersDone()
        {
            foreach (var r in _runners)
            {
                if (r == _my || r.Noted || !r.Engine.Done) continue;
                r.Noted = true; var rep = r.Engine.Report;
                Session.NoteLiveResult(r.Match.Key, rep.HomeGoals, rep.AwayGoals, rep.Events.Count);
            }
        }
        private bool FinishOthersCore(double budgetMs)
        {
            bool any = false;
            if (_declare) RefreshOffline();
            if (budgetMs <= 0)
            {
                foreach (var r in _runners)
                {
                    if (r == _my || r.Engine.Done) continue;
                    int guard = 0;
                    while (!r.Engine.Done && guard++ < 20000)
                    {
                        if (r.Follow.Count > 0 && !StepAllowed(r)) break;   // kilit adım: o menajer bu sahipliğe gelmeden adım yok (döndüğünde sürer)
                        StepRunner(r); any = true;
                    }
                }
                return any;
            }
            int n = _runners.Count; long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); double perMs = System.Diagnostics.Stopwatch.Frequency / 1000.0;
            for (int pass = 0; pass < 400; pass++)
            {
                bool moved = false;
                for (int k = 0; k < n; k++)
                {
                    var r = _runners[(_rr + k) % n];
                    if (r == _my || r.Engine.Done) continue;
                    for (int g = 0; g < 30 && !r.Engine.Done; g++)   // dilim: ≈15 maç saniyesi
                    {
                        if (r.Follow.Count > 0 && !StepAllowed(r)) break;
                        StepRunner(r); any = moved = true;
                    }
                    if ((System.Diagnostics.Stopwatch.GetTimestamp() - t0) / perMs >= budgetMs) { _rr = (_rr + k + 1) % n; return any; }
                }
                if (!moved) break;
            }
            return any;
        }
        private int _rr;   // bütçeli ilerletmede sıradaki maç

        private bool AttentionHold()
        {
            if (Spec) return false;   // seyir: motor beklemez (komut veren ben değilim)
            var ev = _my.Engine.Report.Events;
            for (; _attnIdx < ev.Count; _attnIdx++)
            {
                var x = ev[_attnIdx];
                if (x.PlayerId >= 0 && x.Team == MyTeam && (x.Type == MatchEventType.Injury || x.Type == MatchEventType.RedCard) && x.At >= _clock - 0.01) { _attnIdx++; _attnAt = x.At; return true; }
            }
            return false;
        }

        // ---------- ağır çekim tekrar (gol / ofsayttan iptal edilen gol) ----------
        /// <summary>Tekrarı kurar: ağ anından (net) MatchReplayLead sn önce … MatchReplayTail sn sonra (devrenin başından geriye gitmez), tetik anı `at`. Aynı gol bir kez; MatchReplaySpeed ≤ 0 tekrarı kapatır.</summary>
        private void ScheduleReplay(double net, double at)
        {
            var c = GameConfig.Current; var e = _my.Engine;
            if (c.MatchReplaySpeed <= 0 || _rpDone.Contains(net)) return;
            double floor = PeriodStart(e, net);
            _rpFrom = Math.Max(floor, net - c.MatchReplayLead); _rpTo = net + Math.Max(0, c.MatchReplayTail); _rpAt = Math.Max(at, _rpTo);
            _rpDone.Add(net);
        }

        private void StartReplay()
        {
            _rpAt = -1;
            if (_rpTo <= _rpFrom || _my.Engine.FrameAt(_rpFrom, out _) == null) return;   // kareler yoksa (eski kayıt) tekrar yok
            _replay = true; _rpOut = false; _rpClock = _rpFrom; _rpWasSkipping = _skipping; _skipping = false;
            if (StartReplayWipe()) return;   // geçiş: yarışmanın ikonu büyüyerek ekrandan çıkar; saha geçişin ortasında tekrarın başına alınır (ReplayTick)
            _scene.Update(_rpClock, 100); _snap = true; ApplyScene();   // tekrarın başına geçişsiz
            if (_rpBox != null) _rpBox.style.display = DisplayStyle.Flex;
        }

        // TEKRAR GEÇİŞİ (yayınlardaki gibi): tekrar başlamadan ve biterken (sonuna gelince ya da SKIP) yarışmanın ikonu (IntroIcon — yarışma seremonisinin ikonu) sahanın ortasında belirir
        // ve MatchReplayWipe sn'de hızlanarak büyüyüp ekrandan çıkar; geçişin ortasında saha tekrarın başına (girişte) ya da donmuş gösterim saatine (çıkışta) alınır.
        // İkonu olmayan yarışmada ya da MatchReplayWipe 0 iken geçiş yoktur.
        private VisualElement _rpWipe; private double _rpWipeT; private bool _rpWipeCut, _rpOut;   // _rpOut: çıkış geçişi (tekrar bitiyor)
        private const float WipeFrom = 0.25f, WipeTo = 7f;   // geçişte ikonun başlangıç ve bitiş boyu (tam boyun katı; yalnız arayüz)
        private bool StartReplayWipe()
        {
            double dur = GameConfig.Current.MatchReplayWipe; string comp = MatchAudio.IntroName(_my.Match.Competition);
            if (dur <= 0 || comp == null || _pitch == null) return false;
            var tex = IntroIcon(comp); if (tex == null) return false;
            var el = new VisualElement { pickingMode = PickingMode.Ignore }; el.AddToClassList("mp-comp-icon"); el.style.backgroundImage = new StyleBackground(tex);
            el.style.height = new Length((float)(100 * Math.Max(0.1, Math.Min(1, GameConfig.Current.MatchIntroIconSize))), LengthUnit.Percent);
            el.style.scale = new Scale(new Vector3(WipeFrom, WipeFrom, 1)); el.style.opacity = 0;
            _pitch.Add(el); _rpWipe = el; _rpWipeT = 0; _rpWipeCut = false;
            return true;
        }

        /// <summary>Tekrar ×1 hızın MatchReplaySpeed katıyla ilerler (yalnız saha; saat, skor, yorum şeridi donuk); sonuna gelince biter.</summary>
        private void ReplayTick(double dt)
        {
            if (_rpWipe != null)
            {   // geçiş sürerken tekrar akmaz (çıkışta saha tekrarın son / SKIP anındaki karesinde durur)
                _rpWipeT += dt; double wk = Math.Min(1, _rpWipeT / Math.Max(0.1, GameConfig.Current.MatchReplayWipe)); float ws = (float)(WipeFrom + (WipeTo - WipeFrom) * wk * wk * wk);
                _rpWipe.style.scale = new Scale(new Vector3(ws, ws, 1)); _rpWipe.style.opacity = (float)(Math.Min(1, wk / 0.15) * Math.Min(1, (1 - wk) / 0.25));
                if (!_rpWipeCut && wk >= 0.5)
                {   // geçişin ortası: girişte saha tekrarın başına alınır ve REPLAY kutusu çıkar; çıkışta kutu kalkar, saha donmuş gösterim saatine döner
                    _rpWipeCut = true;
                    if (_rpOut) { if (_rpBox != null) _rpBox.style.display = DisplayStyle.None; _scene.Update(_clock, 100); _snap = true; ApplyScene(); }
                    else { _scene.Update(_rpClock, 100); _snap = true; ApplyScene(); if (_rpBox != null) _rpBox.style.display = DisplayStyle.Flex; }
                }
                if (wk >= 1) { _rpWipe.RemoveFromHierarchy(); _rpWipe = null; if (_rpOut) EndReplay(); }
                return;
            }
            double step = dt * Math.Max(0.05, GameConfig.Current.MatchReplaySpeed) * PlayRate;
            _rpClock = Math.Min(_rpTo, _rpClock + step);
            _scene.Update(_rpClock, step); ApplyScene();
            if (_rpClock >= _rpTo - 1e-6) FinishReplay();
        }

        /// <summary>Tekrar sonu (sonuna gelince ya da SKIP): çıkış geçişi — ikon aynı hareketle büyüyüp ekrandan çıkar, ortasında saha canlı ana döner, geçiş bitince EndReplay.
        /// Giriş geçişi sürerken SKIP'e basılırsa çıkış geçişi baştan başlar; çıkış sürerken SKIP bir şey yapmaz. Geçiş yoksa (ikonsuz yarışma, MatchReplayWipe 0) hemen biter.</summary>
        private void FinishReplay()
        {
            if (!_replay || _rpOut) return;
            _rpWipe?.RemoveFromHierarchy(); _rpWipe = null;
            _rpOut = true;
            if (!StartReplayWipe()) EndReplay();
        }

        /// <summary>Tekrar biter (çıkış geçişinin sonunda, geçiş yoksa hemen; ◀◀ ile geçişsiz): saha donmuş gösterim saatine döner, akış oradan sürer (tekrar atlama sırasında başladıysa atlama sürer).</summary>
        private void EndReplay()
        {
            if (!_replay) return;
            _replay = false; if (_rpBox != null) _rpBox.style.display = DisplayStyle.None;
            _rpWipe?.RemoveFromHierarchy(); _rpWipe = null; _rpOut = false;
            _skipping = _rpWasSkipping; _rpWasSkipping = false;
            _scene.Update(_clock, 100); _snap = true; ApplyScene();
            _audioIdx = _my.Engine.FrameIndexAfter(_clock); _lastTick = DateTime.UtcNow.Ticks;
        }

        // ---------- geri oynatma (◀◀): seçili hızla geriye; yorum şeridi, kart işaretleri, skor, istatistik ve puanlar o saate göre yeniden kurulur; ▶ kaldığı yerden sürer ----------
        private void ToggleRewind()
        {
            if (_finished || Spec || _fixedSpeed) return;   // insan–insan maçında geri sarma yok
            if (_rewinding) { StopRewind(); return; }
            if (_intro) return;   // maç başında geri sarılacak bir şey yok; seremoni ◀◀ ile kesilmez
            if (_replay) EndReplay();
            _rewinding = true; _paused = true; _skipping = false; SetPlayIcon(false); _rewBtn.AddToClassList("on");
            MatchAudio.Instance?.SetQuiet(true);
            if (_status != null) _status.text = $"◀◀ REWIND ×{Speeds[_speedIdx]:0} — press ▶ to play from here";
            _lastTick = DateTime.UtcNow.Ticks;
        }

        /// <summary>Geri oynatma biter (düğme ya da ▶): saat gösterilmiş bir haylaytın içindeyse o haylayta bağlanır (bitişine kadar oynar), değilse 6 sn serbest izlenir ve olağan akış sürer; vuruş sesleri bu saatten.</summary>
        private void StopRewind()
        {
            if (!_rewinding) return;
            _rewinding = false; _rewBtn.RemoveFromClassList("on");
            _hlChain = null; _hlEnd = _clock + 6; _skipping = false;
            foreach (var (c, st) in _hlLog) { double s0 = st - 1.5, e0 = HighlightEnd(c) + 1.0; if (_clock >= s0 && _clock <= e0) { _hlChain = c; _hlEnd = Math.Max(_clock + 2, HighlightEnd(c)); break; } }
            _audioIdx = _my.Engine.FrameIndexAfter(_clock); MatchAudio.Instance?.SetQuiet(false);
            if (_status != null) _status.text = "PAUSED";
        }

        private void RewindTick(double dt)
        {
            var e = _my.Engine; var r = e.Report;
            double floor = PeriodStart(e, _clock);
            _clock = Math.Max(floor, _clock - dt * Speeds[_speedIdx] * PlayRate);
            _rpDone.RemoveWhere(t => t > _clock); if (_rpAt > _clock) _rpAt = -1;   // geri sarılan golün tekrarı yeniden izlenince yine gösterilir
            RebuildEvents();
            UpdateHeader(); RefreshLists(); RefreshScores(); RefreshStats(); RefreshTable();
            _scene.Update(_clock, 0.1); ApplyScene();
            if (_clock <= floor + 0.001) StopRewind();
        }

        /// <summary>Saat geriye gittiyse yorum şeridi ve sahadaki kart / sakatlık işaretleri o saate göre yeniden kurulur (sessiz).</summary>
        private void RebuildEvents(bool force = false)
        {
            var ev = _my.Engine.Report.Events;
            if (!force && (_shownEvents == 0 || ev[_shownEvents - 1].At <= _clock)) return;   // force: motor yeniden kuruldu (RewindToScreen) — şerit yeni rapordan
            _ticker.Clear(); _shownEvents = 0; _dotYellow.Clear(); _yelAt.Clear(); _dotInjured.Clear(); _subIn.Clear(); _goalsShown.Clear(); _assistsShown.Clear();
            _quietEvents = true; ShowEvents(); _quietEvents = false;
            foreach (var id in _dots.Keys.ToList()) DotName(id);
        }

        /// <summary>HIGHLIGHTS ↔ FULL MATCH. FULL'a geçiş: atlama varsa hemen sahaya dönülür (saat olduğu yerden kesintisiz sürer). HIGHLIGHTS'a geçiş: 6 sn daha izlenir, sonra olağan akış (sıradaki haylayt ya da atlama).</summary>
        private void SetFull(bool full)
        {
            if (_full == full || Spec || _fixedSpeed) return;   // insan–insan maçı: görünüm HIGHLIGHTS'a sabit
            _full = full; UnityEngine.PlayerPrefs.SetInt("MatchFullMode", full ? 1 : 0);
            if (full) { if (_skipping) { _skipping = false; MatchAudio.Instance?.SetQuiet(false); _audioIdx = _my.Engine.FrameIndexAfter(_clock); } _hlChain = null; _hlEnd = -1; }
            else if (!_finished && !_rewinding) { _hlChain = null; _hlEnd = _clock + 6; }
            RefreshModeButtons();
            if (_status != null && !_paused && !_finished && !_rewinding && !_intro) _status.text = GameSession.CompetitionLabel(_my.Match.Competition) + (_skipping ? "  ▶▶" : "");
            SuperLig.Core.Data.GameLog.Event(World.Calendar.Today, $"maç ekranı (koltuk {Boot.LocalSeat}): görünüm {(full ? "FULL MATCH" : "HIGHLIGHTS")} ({ClockText(_my.Engine.Report, _clock, false)})");
        }

        private void RefreshModeButtons()
        {
            _hlBtn?.EnableInClassList("on", !EffFull);
            _fullBtn?.EnableInClassList("on", EffFull);
            _fullBtn?.SetEnabled(!_fixedSpeed);   // insan–insan maçı: FULL MATCH seçilemez (gri) — iki ekran aynı anı gösterir, görünüm HIGHLIGHTS'a sabit
        }

        private void RefreshSpeedButtons()
        {
            var root = _pauseBtn?.parent; if (root == null) return;
            if (_fixedSpeed) _speedIdx = Speed1;
            if (_speedIdx < 0 || _speedIdx >= Speeds.Length) _speedIdx = Speed1;
            for (int i = 0; i < Speeds.Length; i++)
            {
                var b = root.Q<Button>("spd" + i); if (b == null) continue;
                b.EnableInClassList("on", i == _speedIdx);
                b.SetEnabled(!_fixedSpeed || i == Speed1);   // insan–insan maçı: yalnız ×1 (öteki düğmeler gri)
            }
        }

        private void TogglePause()
        {
            if (_finished || Spec) return;
            if (_intro) { if (_introReady) EndIntro(); return; }   // seremoni bitmeden ▶ işlemez; bitince ▶ kartı kaldırır, maç başlar
            if (_rewinding) { StopRewind(); _paused = true; }   // geri oynatmadan ▶: kaldığı yerden sürer
            if (_paused && AtHalfTime && HalfShoutPrompt()) return;   // ikinci yarıya çıkarken: devre arası bağırışı sorulur (seçimden sonra ▶ yeniden işlenir)
            if (_paused && _soPause && !_soResumed) { ShowShootoutOrder(); return; }   // atışlar: önce atıcı sırası (onaylanınca atışlar başlar)
            bool etGo = _paused && AtEtBreak;
            _paused = !_paused; SetPlayIcon(!_paused); MatchAudio.Instance?.SetPaused(_paused);
            if (etGo) MatchAudio.Instance?.Whistle(1);   // uzatma başlıyor
            if (!_paused && _attnAt >= 0 && _clock >= _attnAt - 0.01) _attnAt = -1;   // ▶: motor beklemeyi bırakır (değişiklik komutları o anda uygulanır)
            if (!_paused && _halfPause && Math.Abs(_clock - _my.Engine.Report.HalfTimeAt) < 0.01) MatchAudio.Instance?.Whistle(1);
            if (!_paused) { _lastTick = DateTime.UtcNow.Ticks; _status.text = GameSession.CompetitionLabel(_my.Match.Competition) + (_skipping ? "  ▶▶" : ""); }
            else _status.text = "PAUSED";
        }

        private void UpdateHeader()
        {
            var r = _my.Engine.Report;
            int hg = 0, ag = 0; foreach (var e in r.Events) { if (e.Second > _clock) break; if (e.IsGoal && (_finished || GoalShownAt(e) <= _clock)) { if (e.Team == 0) hg++; else ag++; } }   // skor top ağa girince
            _score.text = $"{hg} - {ag}";
            // Saat MM:SS: ikinci yarı 45:00'dan sayar; uzatmada 45+1:12 / 90+2:05
            string txt = ClockText(r, _clock, false);
            _clockLbl.text = txt; if (_skipClock != null) _skipClock.text = txt;
            // Uzatma tabelası: devrenin 45. / 90. dakikasından MatchAddedBoardLead dakika önce (gösterim saatiyle) devre bitene kadar; motor tabelayı o dakikada yazar (ekran motorun gerisinden gelir)
            double lead = 60 * GameConfig.Current.MatchAddedBoardLead; int added = 0;
            if (!_finished)
            {
                int pd = r.PeriodAt(_clock, true); double etLen = 60 * Math.Max(1, GameConfig.Current.ExtraTimeHalfMinutes);
                if (pd == 0) { if (r.AddedFirst > 0 && _clock >= 45 * 60 - lead) added = r.AddedFirst; }
                else if (pd == 1) { if (r.AddedSecond > 0 && _clock >= r.FirstHalfSeconds + 45 * 60 - lead && _clock < r.TotalSeconds) added = r.AddedSecond; }
                else if (pd == 2) { if (r.AddedEt1 > 0 && _clock >= r.EtStartSeconds + etLen - lead) added = r.AddedEt1; }
                else if (pd == 3) { if (r.AddedEt2 > 0 && _clock >= r.EtHalfSeconds + etLen - lead && _clock < r.TotalSeconds) added = r.AddedEt2; }
            }
            RefreshScoreNote(r);
            if (added != _addedShown)
            {
                _addedShown = added; _addedLbl.text = added > 0 ? $"+{added}" : "";
                _addedLbl.style.display = added > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        /// <summary>Ekran saati: MM:SS (ikinci yarı 45:00'dan; uzatmada 45+1:12 / 90+2:05); tenths ile saniyenin ondalığı da (maç kaydı).</summary>
        private static string ClockText(MatchReport r, double t, bool tenths)
        {
            int p = r.PeriodAt(t, true); if (p == 4) return "PENS";   // uzatmada 90:00'dan / 105:00'dan sayar (105+1:12, 120+2:05); atışlarda saat yok
            int et = Math.Max(1, GameConfig.Current.ExtraTimeHalfMinutes);
            double start = p == 1 ? r.FirstHalfSeconds : p == 2 ? r.EtStartSeconds : p == 3 ? r.EtHalfSeconds : 0;
            int bas = p == 1 ? 45 : p == 2 ? 90 : p == 3 ? 90 + et : 0, cap = bas + (p <= 1 ? 45 : et);
            double sec = bas * 60 + Math.Max(0, t - start);
            int mm = (int)(sec / 60); double ss = sec - mm * 60;
            string s = tenths ? ss.ToString("00.0", System.Globalization.CultureInfo.InvariantCulture) : ((int)ss).ToString("00");
            return mm >= cap ? $"{cap}+{mm - cap}:{s}" : $"{mm:00}:{s}";
        }
        // =====================================================================
        // Uzatma ve penaltı atışları: saatin solundaki not, atış paneli, atıcı sırası penceresi
        // =====================================================================
        /// <summary>Saatin solundaki not (başlık): rövanşta iki maçın toplamı ("AGG 2-2"), atışlar başlayınca atış skoru ("3-2" — saatin yerinde zaten "PENS" yazar; gösterim saatine göre). Atış paneli de burada yenilenir.</summary>
        private void RefreshScoreNote(MatchReport r)
        {
            if (_noteLbl == null) return;
            var ko = _my.Engine.Knockout; string txt = "";
            if (r.ShootoutSeconds > 0 && _clock >= r.ShootoutSeconds - 0.01) { var (ph, pa, _, _) = ShootoutAt(r, _clock); txt = $"{ph}-{pa}"; }
            else if (ko != null && ko.SecondLeg)
            {
                int hg = 0, ag = 0; foreach (var e in r.Events) { if (e.Second > _clock) break; if (e.IsGoal && (_finished || GoalShownAt(e) <= _clock)) { if (e.Team == 0) hg++; else ag++; } }
                txt = $"AGG {hg + ko.HomeCarry}-{ag + ko.AwayCarry}";
            }
            if (_noteLbl.text != txt) _noteLbl.text = txt;
            RefreshShootoutPanel(r);
        }

        /// <summary>Gösterim saatine kadar atılan penaltılar: ev ve deplasmanın golleri, atış sırasıyla (takım, gol mü) listesi.</summary>
        private static (int home, int away, List<(int team, bool goal)> kicks, int first) ShootoutAt(MatchReport r, double t)
        {
            var kicks = new List<(int, bool)>(); int h = 0, a = 0;
            foreach (var e in r.Events)
            {
                if (e.Type != MatchEventType.Shootout) continue;
                if (e.At > t + 1e-6) break;
                kicks.Add((e.Team, e.Success)); if (e.Success) { if (e.Team == 0) h++; else a++; }
            }
            return (h, a, kicks, r.ShootoutFirst);
        }

        /// <summary>ATIŞ PANELİ (sahanın üstünde, atışlar başlayınca): iki satır — kulübün kısa adı ve atış yuvarlakları (gol yeşil, kaçan kırmızı, atılmamış boş; en az ShootoutKicks yuvarlak,
        /// tek tek atışlarda büyür). Gösterim saatine göre (motor önde koşar).</summary>
        private void RefreshShootoutPanel(MatchReport r)
        {
            if (_pitch == null) return;
            bool on = r.ShootoutSeconds > 0 && _clock >= r.ShootoutSeconds - 0.01;
            if (!on) { if (_soPanel != null) _soPanel.style.display = DisplayStyle.None; return; }
            if (_soPanel == null) { _soPanel = new VisualElement { pickingMode = PickingMode.Ignore }; _soPanel.AddToClassList("mp-so"); _pitch.Add(_soPanel); _soSig = null; }
            _soPanel.style.display = DisplayStyle.Flex;
            var (ph, pa, kicks, _) = ShootoutAt(r, _clock);
            string sig = string.Join(",", kicks.Select(k => k.team + (k.goal ? "g" : "m")));
            if (sig == _soSig) return;
            _soSig = sig; _soPanel.Clear();
            int n = Math.Max(Math.Max(1, GameConfig.Current.ShootoutKicks), Math.Max(kicks.Count(k => k.team == 0), kicks.Count(k => k.team == 1)));
            for (int team = 0; team < 2; team++)
            {
                var row = new VisualElement { pickingMode = PickingMode.Ignore }; row.AddToClassList("mp-so-row");
                var nm = new Label(ClubLabel(team == 0 ? HomeClub : AwayClub)) { pickingMode = PickingMode.Ignore }; nm.AddToClassList("mp-so-name"); row.Add(nm);
                var mine = kicks.Where(k => k.team == team).ToList();
                for (int i = 0; i < n; i++)
                {
                    var c = new VisualElement { pickingMode = PickingMode.Ignore }; c.AddToClassList("mp-so-kick");
                    if (i < mine.Count) c.AddToClassList(mine[i].goal ? "goal" : "miss");
                    row.Add(c);
                }
                var sc = new Label((team == 0 ? ph : pa).ToString()) { pickingMode = PickingMode.Ignore }; sc.AddToClassList("mp-so-score"); row.Add(sc);
                _soPanel.Add(row);
            }
        }

        /// <summary>Atıcı sırası penceresi gerekir mi: kendi maçım, seyirci değilim, maç yapay zekâya devredilmedi, komut hakkım var ve motor atışların başında bekliyor.</summary>
        private bool NeedShootoutOrder => _my != null && !Spec && !_takenOver && !CommandsLocked && _my.Engine.ShootoutPending;

        /// <summary>
        /// PENALTI ATICILARI penceresi (karar: menajer sahadakilerin hepsini sıralar): oyunun sonunda sahada olan oyuncularım, motorun otomatik sırasıyla başlar (önce duran top listesindeki penaltıcılar,
        /// sonra penaltı becerisi; kaleci en sonda). Satırdaki ▲ / ▼ oyuncuyu bir sıra yukarı / aşağı taşır. CONFIRM sırayı gönderir (MatchShootoutOrderCommand — atışların sahipliğiyle) ve atışlar
        /// başlar. Sayılar eşit değilse kalabalık takım sıranın sonundakileri atmaz (motor). Açıklama metni yoktur.
        /// </summary>
        private void ShowShootoutOrder()
        {
            if (!NeedShootoutOrder) { _soResumed = true; _paused = false; SetPlayIcon(true); MatchAudio.Instance?.SetPaused(false); return; }
            var e = _my.Engine; int team = MyTeam;
            var order = e.AutoShootoutOrder(team);
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.style.width = 420;
            var t = new Label("PENALTY TAKERS"); t.AddToClassList("modal-title"); card.Add(t);
            var list = new VisualElement(); list.AddToClassList("mp-so-list"); card.Add(list);
            void Fill()
            {
                list.Clear();
                for (int i = 0; i < order.Count; i++)
                {
                    int idx = i; var p = World.GetPlayer(order[i]);
                    var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("mp-so-item");
                    var no = new Label((i + 1).ToString()); no.AddToClassList("mp-so-no"); row.Add(no);
                    var nm = new Label(p?.Name ?? "?"); nm.AddToClassList("mp-so-player"); row.Add(nm);
                    var up = new Button(() => { if (idx > 0) { (order[idx - 1], order[idx]) = (order[idx], order[idx - 1]); Fill(); } }) { text = "▲" }; up.AddToClassList("tool-btn"); up.AddToClassList("mp-so-move"); up.SetEnabled(idx > 0); row.Add(up);
                    var dn = new Button(() => { if (idx < order.Count - 1) { (order[idx + 1], order[idx]) = (order[idx], order[idx + 1]); Fill(); } }) { text = "▼" }; dn.AddToClassList("tool-btn"); dn.AddToClassList("mp-so-move"); dn.SetEnabled(idx < order.Count - 1); row.Add(dn);
                    list.Add(row);
                }
            }
            Fill();
            var ok = new Button(() =>
            {
                if (CommandsLocked) { UIShell.Instance.Toast(LockedMessage); return; }
                var r = Boot.Send(new MatchShootoutOrderCommand { MatchKey = _my.Match.Key, Chain = StampChain(_my.Engine), PlayerIds = order.ToArray() });
                if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
                ApplyNewCommands(_my);
                UIShell.Instance.CloseModal();
                _soResumed = true; _paused = false; SetPlayIcon(true); MatchAudio.Instance?.SetPaused(false); _lastTick = DateTime.UtcNow.Ticks;
                if (_status != null) _status.text = GameSession.CompetitionLabel(_my.Match.Competition);
            }) { text = "CONFIRM" };
            ok.AddToClassList("setup-btn"); ok.style.marginTop = 8; ok.style.alignSelf = Align.FlexEnd; card.Add(ok);
            UIShell.Instance.ShowModal(card, false);
        }

        /// <summary>t anının bölümünün başı (geri sarma, tekrar ve haylayt bunu aşmaz): ilk yarı 0, ikinci yarı, uzatmanın iki yarısı ve atışlar ayrı bölümdür.</summary>
        private static double PeriodStart(MatchSim e, double t)
        {
            var r = e.Report;
            if (r.ShootoutSeconds > 0 && t > r.ShootoutSeconds + 0.01) return r.ShootoutSeconds;
            if (r.EtHalfSeconds > 0 && t > r.EtHalfSeconds + 0.01) return r.EtHalfSeconds;
            if (r.EtStartSeconds > 0 && t > r.EtStartSeconds + 0.01) return r.EtStartSeconds;
            return e.HalfTimeReached && t > r.HalfTimeAt + 0.01 ? r.HalfTimeAt : 0;
        }
        /// <summary>t'den sonraki ilk bölüm sınırı (henüz gelmediyse sonsuz).</summary>
        private static double PeriodEnd(MatchSim e, double t)
        {
            var r = e.Report; double end = double.MaxValue;
            void Cand(double b, bool on) { if (on && b > t && b < end) end = b; }
            Cand(r.HalfTimeAt, e.HalfTimeReached); Cand(r.EtStartSeconds, r.EtStartSeconds > 0); Cand(r.EtHalfSeconds, r.EtHalfSeconds > 0); Cand(r.ShootoutSeconds, r.ShootoutSeconds > 0);
            return end;
        }

        // =====================================================================
        // Maç kaydı (ayıklama): haylaytlardaki her kare, kararlar, olaylar → metin dosyası
        // =====================================================================
        // Maç kaydı AKIŞ HALİNDE tutulur: sayfa açılınca dosya açılır, başlık + ilk 11 karşılaştırması + kadrolar yazılır; sonra her gösterim adımında yeni olaylar, haylayt içindeki kararlar ve
        // ekranda oynayan her kare (0,5 sn) eklenir (haylayt arası atlanır); maç bitince haylayt özeti ve SON.
        // DİSKE YALNIZ OYUN DURMUŞKEN (karar): maç akarken kayıt bellekte birikir (_logBuf), diske oyun durduğunda verilir (LogStop) — duraklatma, taktik penceresi, devre / uzatma arası, giriş, geri sarma,
        // bağlantı ve rakip beklemesi; EXIT'te, maç sonunda ve oyun kapatılırken de (Application.quitting). Maç akışı disk beklemez. Oyun maç akarken çökerse son duruştan sonraki satırlar yazılmamış olur;
        // yeniden oynatma tarifi (durum kopyası + o duruşa kadarki komutlar) diskte durur, maç oradan yeniden üretilir. Menajerin komutu duruşta verilir: ham kaydı o duruşta diske iner.
        // Maliyet: kare başına ~1 KB metin, saniyede ~2 KB. Kayıt işinin süresi ölçülür, kaydın sonuna yazılır (KAYIT SÜRESİ: akış — toplam, çağrı sayısı, en uzun çağrı ve anı, 4 ms'yi aşan çağrı sayısı;
        // diske yazma — kaç kez, toplam, en uzun). Yazma hatasında kayıt bırakılır (maç etkilenmez).
        // YENİDEN OYNATMA TARİFİ (karar): kayıt açılırken oyun durumunun kopyası kaydın adıyla, kayıt biçiminde yazılır (.slsave — SaveGame.ToBytes, koltuk kimlikleri yazılmaz; bir kez); akışa bu maçın ham komut
        // kayıtları (REC — World.MatchCommands, kayıt sırasıyla) ve dakika başı sağlama (CHK — motor karesinin konum özeti, FrameSum) eklenir. Motor deterministiktir: maç durum kopyası + seed + komutlardan birebir
        // yeniden üretilir (gün sonu tekrarının yolu); karar puanları, etkin özellikler, zarlar gibi ayrıntı kayda yazılmaz, yeniden oynatılan maçta incelenir. Sağlama, yeniden oynatılan maçın izlenenle (ve iki
        // bilgisayarın kayıtlarının birbiriyle) aynı olup olmadığını gösterir. Hepsi yalnız okur: motor, zar sırası ve ağ değişmez.
        private System.IO.StreamWriter _log, _logMirror; private string _logPath; private double _logFrameT = -1; private int _logEvents, _logDecisions, _logTactics;   // _logMirror: editörde Design\MatchLogs kopyası (tasarım incelemesi için)
        // _logTacTail: dosyanın son satırı TAC (sonraki adımın TAC'ı aynı gruba girer, çizgi tekrarlanmaz)
        private bool _logTacTail;
        // _logRecs: bu maçın yazılmış ham komut sayısı (REC) · _logChkNext: sıradaki sağlama satırının motor saniyesi (CHK, dakikada bir) · _logMyTeam: benim takımım (0 ev sahibi / 1 deplasman)
        private int _logRecs, _logMyTeam; private double _logChkNext;
        // _logBuf: diske verilmeyi bekleyen kayıt (bellek) · _logChunk: diske aktarma parçası · LogBufCap: güvence — bellekteki kayıt bunu aşarsa akarken de diske verilir (tam maç izlemede bir devre ≈ 6 milyon karakter)
        private readonly System.Text.StringBuilder _logBuf = new System.Text.StringBuilder(1 << 16); private readonly char[] _logChunk = new char[1 << 15];
        private const int LogBufCap = 12_000_000;
        // Kayıt işinin süresi (Stopwatch tiki): akış — _logCost toplam, _logCostMax en uzun çağrı, _logCostMaxAt anı, _logCalls çağrı, _logSlow 4 ms'yi aşan çağrı · diske yazma — _logWriteCost, _logWriteMax, _logWrites
        private long _logCost, _logCostMax, _logWriteCost, _logWriteMax; private int _logCalls, _logSlow, _logWrites; private double _logCostMaxAt;
        private static readonly string LogRule = new string('-', 100);
        private void LogWrite(string text) { _logBuf.Append(text); }
        /// <summary>Bellekteki kaydı diske verir (dosya ve Editor'deki kopya) ve süresini ölçer. Yazılamazsa kayıt bırakılır: dosya kapanır, maç etkilenmez.</summary>
        private void LogFlush()
        {
            if (_log == null) { _logBuf.Clear(); return; }
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                int n = _logBuf.Length;
                for (int i = 0; i < n; i += _logChunk.Length) { int k = Math.Min(_logChunk.Length, n - i); _logBuf.CopyTo(i, _logChunk, 0, k); _log.Write(_logChunk, 0, k); _logMirror?.Write(_logChunk, 0, k); }
                _logBuf.Clear();
                _log.Flush(); _logMirror?.Flush();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("Match log write failed — logging stopped: " + ex.Message);
                _logBuf.Clear(); try { _log?.Dispose(); } catch (Exception) { } try { _logMirror?.Dispose(); } catch (Exception) { } _log = null; _logMirror = null; Application.quitting -= LogQuit;
                return;
            }
            long dt = System.Diagnostics.Stopwatch.GetTimestamp() - t0; _logWriteCost += dt; if (dt > _logWriteMax) _logWriteMax = dt; _logWrites++;
        }
        private static string LogMs(long ticks) => (ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency).ToString("0.0", Inv);
        /// <summary>Bu maçın yeni ham komut kayıtlarını (REC) belleğe yazar: kayıt sırasıyla, iki kulübünki de; liste kısaldıysa baştan (REC SIFIR). Yazdıysa true.</summary>
        private bool LogRecs()
        {
            string recKey = _my.Match.Key; int recN = 0; foreach (var c in World.MatchCommands) if (c.MatchKey == recKey) recN++;
            if (recN == _logRecs) return false;
            var sb = new System.Text.StringBuilder();
            if (recN < _logRecs) { _logRecs = 0; sb.AppendLine("REC SIFIR"); }
            int seq = 0;
            foreach (var c in World.MatchCommands)
            {
                if (c.MatchKey != recKey) continue;
                if (seq >= _logRecs)
                {
                    sb.Append("REC ").Append(seq).Append(' ').Append(c.Chain).Append(' ').Append(c.ClubId).Append(' ').Append(c.Kind).Append(' ').Append(c.A).Append(' ').Append(c.B).Append(' ').Append(c.RequestId == Guid.Empty ? "-" : c.RequestId.ToString("N")).Append(' ');
                    if (c.Edits == null) sb.Append('-'); else if (c.Edits.Length == 0) sb.Append('0'); else for (int ei = 0; ei < c.Edits.Length; ei++) { if (ei > 0) sb.Append(','); sb.Append(c.Edits[ei].Kind).Append(':').Append(c.Edits[ei].A).Append(':').Append(c.Edits[ei].B); }
                    sb.AppendLine();
                }
                seq++;
            }
            _logRecs = recN;
            LogWrite(sb.ToString()); _logTacTail = false;
            return true;
        }
        /// <summary>Oyun durmuşken (Tick: giriş, geri sarma, duraklatma — taktik penceresi ve aralar dâhil —, maç sonu, bağlantı ve rakip beklemesi) ve oyun kapatılırken: yeni ham komut kayıtları yazılır,
        /// bellekteki kayıt diske verilir. Yazacak bir şey yoksa diske dokunmaz.</summary>
        private void LogStop()
        {
            if (_log == null || _my == null) return;
            try { LogRecs(); if (_logBuf.Length > 0) LogFlush(); }
            catch (Exception ex) { Debug.LogWarning("Match log stop failed: " + ex.Message); }
        }
        private void LogQuit() { LogStop(); }
        private readonly Dictionary<int, int> _logTeam = new Dictionary<int, int>(), _logNum = new Dictionary<int, int>(); private readonly Dictionary<int, string> _logSlot = new Dictionary<int, string>(), _logName = new Dictionary<int, string>();
        private static readonly string[] LogRoleTxt = { "", "p1", "p2", "int", "mark", "rec", "gkp", "fb", "cov", "rcv", "fol" };   // cov: örtücü stoper (topla kale arasına) · rcv: toparlanma koşusu (topun kale tarafına) · fol: geçildiği sürücüyü peşinden kovalıyor
        private static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
        private static string F1(double v) => v.ToString("0.0", Inv);
        private static string F2(double v) => v.ToString("0.00", Inv);
        /// <summary>Sağlama (CHK): motor karesinin konum özeti — bütün oyuncuların ve topun santimetreye yuvarlanmış yeri, topu tutan ve top durumu. Yalnız okur; yeniden oynatılan maçın aynı karesinin özetiyle karşılaştırılır.</summary>
        private static uint FrameSum(SimFrame f)
        {
            uint h = 2166136261;
            unchecked
            {
                for (int i = 0; i < f.X.Length; i++) { h = (h ^ (uint)(int)Math.Round(f.X[i] * 100.0)) * 16777619; h = (h ^ (uint)(int)Math.Round(f.Y[i] * 100.0)) * 16777619; }
                h = (h ^ (uint)(int)Math.Round(f.BallX * 100.0)) * 16777619; h = (h ^ (uint)(int)Math.Round(f.BallY * 100.0)) * 16777619; h = (h ^ (uint)(int)Math.Round(f.BallZ * 100.0)) * 16777619;
                h = (h ^ (uint)f.Holder) * 16777619; h = (h ^ (uint)f.BallState) * 16777619;
            }
            return h;
        }
        private string LogWho(int id) => id < 0 || !_logName.ContainsKey(id) ? "-" : $"{(_logTeam[id] == 0 ? "E" : "D")}{_logNum[id]} {_logName[id]}";

        /// <summary>Kaydı açar (bir kez; Unity Editor'de ve build'de maç kaydı anahtarı olan bilgisayarda — GameBootstrap.MatchLogs; ötekilerde kayıt tutulmaz): Belgeler\SuperLig\MatchLogs (GameBootstrap.MatchLogsDir); Editor'de proje altındaki Design\MatchLogs'a da aynı akış yazılır. Durum kopyası (aynı adla .slsave; yalnız MatchLogs klasörüne), başlık (sürüm, protokol, ayar dosyasının özeti, maç anahtarı), ilk 11 karşılaştırması, kadrolar.</summary>
        private void LogOpen()
        {
            if (!GameBootstrap.MatchLogs) return;   // maç kaydı Unity Editor'de ve anahtar dosyası olan bilgisayarda (karar): kayıt iki takımın oyuncularının yerindeki OVR'ını ve yapay zekâ rakibin taktik hamlelerini düz metin taşır, yanındaki durum kopyası oyunun bütün verisidir
            if (_log != null || _finished || _my == null || _my.Engine == null) return;   // bitmiş maça dönüşte yeni dosya açılmaz
            _logBuf.Clear();
            try
            {
                var e = _my.Engine; var r = e.Report; var hc = HomeClub; var ac = AwayClub;
                _logTeam.Clear(); _logSlot.Clear(); _logNum.Clear(); _logName.Clear();
                for (int team = 0; team < 2; team++)
                    foreach (var lp in e.Live(team)) { var p = World.GetPlayer(lp.PlayerId); _logTeam[lp.PlayerId] = team; _logSlot[lp.PlayerId] = lp.Slot; _logNum[lp.PlayerId] = p != null ? Num(p) : 0; _logName[lp.PlayerId] = p != null ? Short(p.Name) : lp.PlayerId.ToString(); }
                string dir = GameBootstrap.MatchLogsDir; System.IO.Directory.CreateDirectory(dir);
                string Safe(string v) => string.Concat((v ?? "x").Where(ch => char.IsLetterOrDigit(ch)));
                string file = $"{DateTime.Now:yyyyMMdd_HHmm}_{Safe(hc?.Name)}-{Safe(ac?.Name)}.txt";
                _logPath = System.IO.Path.Combine(dir, file);
                _log = new System.IO.StreamWriter(_logPath, false, new System.Text.UTF8Encoding(false), 1 << 16);
                _logMirror = null;
                if (Application.isEditor)
                {
                    try
                    {
                        string designDir = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "Design"));
                        if (System.IO.Directory.Exists(designDir)) { string mdir = System.IO.Path.Combine(designDir, "MatchLogs"); System.IO.Directory.CreateDirectory(mdir); _logMirror = new System.IO.StreamWriter(System.IO.Path.Combine(mdir, file), false, new System.Text.UTF8Encoding(false), 1 << 16); }
                    }
                    catch (Exception ex) { Debug.LogWarning("Match log mirror failed: " + ex.Message); _logMirror = null; }
                }
                // Durum kopyası (yeniden oynatma tarifi): oyun durumu kayıt biçiminde, kaydın adıyla — bir kez, kayıt açılırken; koltuk kimlikleri yazılmaz. Yazılamazsa kayıt yine tutulur (başlıkta not).
                string snapNote;
                try
                {
                    var snapSw = System.Diagnostics.Stopwatch.StartNew();
                    byte[] snap = SuperLig.Core.Save.SaveGame.ToBytes(Session, Boot.LocalSeat, false);
                    string snapFile = System.IO.Path.ChangeExtension(file, ".slsave");
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, snapFile), snap);
                    snapNote = $"{snapFile} ({snap.Length} bayt, {snapSw.ElapsedMilliseconds} ms)";
                }
                catch (Exception ex) { snapNote = "yazılamadı — " + ex.Message; Debug.LogWarning("Match log snapshot failed: " + ex.Message); }
                // Ayar dosyasının özeti (satır sonu biçiminden bağımsız): yeniden oynatma aynı ayarlarla yapılır
                string cfgSig = "?";
                try { uint sigH = 2166136261; foreach (byte sigB in System.IO.File.ReadAllBytes(System.IO.Path.Combine(Application.streamingAssetsPath, GameConfig.FileName))) { if (sigB == 13) continue; unchecked { sigH = (sigH ^ sigB) * 16777619; } } cfgSig = sigH.ToString("X8"); }
                catch (Exception) { }
                var sb = new System.Text.StringBuilder();
                sb.AppendLine("SUPERLIG MAÇ KAYDI (akış: olaylar, ham komut kayıtları, dakika başı sağlama, haylayt içindeki kararlar ve ekranda oynayan kareler maç sırasında yazılır)");
                sb.AppendLine($"Maç: {hc?.Name} v {ac?.Name} · {GameSession.CompetitionLabel(_my.Match.Competition)} · seed {_my.Seed}");
                sb.AppendLine($"Sürüm: {SuperLig.Core.Net.NetProtocol.GameVersion} · protokol {SuperLig.Core.Net.NetProtocol.Version} · ayar {cfgSig} · {(Boot.Net == GameBootstrap.NetMode.Host ? "host" : Boot.Net == GameBootstrap.NetMode.Client ? "client" : "offline")} koltuk {Boot.LocalSeat}");
                sb.AppendLine($"Maç anahtarı: {_my.Match.Key} · oyun tarihi {World.Calendar.Today:yyyy-MM-dd} · kulüp kimlikleri {_my.Match.HomeClubId} / {_my.Match.AwayClubId}");
                sb.AppendLine($"Durum kopyası: {snapNote}");
                sb.AppendLine("Takımlar: E = ev sahibi (" + hc?.Name + "), D = deplasman (" + ac?.Name + "); oyuncu kodu E7 = ev sahibi 7 numara");
                sb.AppendLine("Koordinatlar: EKRAN koordinatı — x 0 sol kale çizgisi … 105 sağ kale çizgisi, y 0 üst taç … 68 alt taç (kale y 30,3–37,7). İlk yarı ev sahibi soldan sağa hücum eder; ikinci yarıda takımlar yer değiştirir (kareler aynalanmış yazılır, ekranla aynı).");
                sb.AppendLine("Satırlar: EV saat olay · TAC saat taktik hamlesi (her TAC grubunun üstünde kesik çizgi) — insan (manager) ya da yapay zekâ (AI) menajerin stil / mentalite, talimat (istek ve yerleşme), bağırış ve değişiklik hamleleri, düğmelerin (0–1) ve ruh halinin sayısal değişimiyle · DEC saat karar (seçilen → en iyi beş seçenek) · HL haylayt başı/sonu · kare: saat | top x,y z yükseklik durum (held/flight/loose/dead; air/shot/cross uçuşta) [tutan] | E:/D: her oyuncu: kod yer x,y >hedef x,y [bayraklar] — S sprint · C topla sürüyor · B hızlanma · X geçilmiş · rol: p1 ilk presçi · p2 ikinci presçi · int pas okuyor · mark adam alıyor · rec alıcı · gkp kaleciye baskı · fb kanattaki topa çıkan bek · * topu tutan");
                sb.AppendLine("Kayıt maç akarken bellekte birikir, diske oyun durmuşken verilir (duraklatma, taktik penceresi, aralar, çıkış, maç sonu). KAYIT SÜRESİ satırı kayıt işinin maç boyunca aldığı süredir.");
                sb.AppendLine("Yeniden oynatma: REC ham komut kaydı — sıra, sahiplik, kulüp, tür, A, B, talep kimliği, düzenlemeler (tür:A:B) · CHK dakika başı sağlama — saat, motor saniyesi, top (motor çerçevesi x,y,z), top durumu (0 oyuncuda · 1 uçuşta · 2 boşta · 3 ölü), tutan, konum özeti. Rakip insan menajerin taktik hamleleri TAC satırına yazılmaz (ham kaydı REC'tedir).");
                sb.AppendLine();
                // İlk 11 karşılaştırması
                int OvrAtSlot(int pid, string slotCode) { var pp0 = World.GetPlayer(pid); var sl = Lineup.Slot(slotCode); return pp0 == null || sl == null ? 0 : PositionFit.BestAtSlot(pp0, sl).ovr; }
                bool IsDef(string sc) { var sl = Lineup.Slot(sc); return sl != null && (sl.Row == 4 || sl.Row == 3 && (sl.Col == 0 || sl.Col == 4)); }
                bool IsMid(string sc) { var sl = Lineup.Slot(sc); return sl != null && (sl.Row == 2 || sl.Row == 3 && sl.Col != 0 && sl.Col != 4); }
                bool IsGk(string sc) { var sl = Lineup.Slot(sc); return sl != null && sl.Row == 5; }
                bool IsAtt(string sc) { var sl = Lineup.Slot(sc); return sl != null && sl.Row <= 1; }
                string Cell(IEnumerable<PlayerMatch> ps) { var vals = ps.Select(pm => OvrAtSlot(pm.PlayerId, pm.Slot)).Where(v => v > 0).ToList(); if (vals.Count == 0) return "-"; double av = vals.Average(); return $"{av:0.0} ({StarRating.FromOvr((int)Math.Round(av)):0.0}★ ×{vals.Count})"; }
                double LineAvg(IEnumerable<PlayerMatch> ps) { var vals = ps.Select(pm => OvrAtSlot(pm.PlayerId, pm.Slot)).Where(v => v > 0).ToList(); return vals.Count == 0 ? 0 : vals.Average(); }
                sb.AppendLine("İLK 11 KARŞILAŞTIRMASI — yerindeki OVR ortalaması (yıldız · oyuncu sayısı) · K kaleci · D defans (savunma hattı + kanat bekleri) · O orta saha (ön libero dâhil) · H hücum (kanatlar, hücum ortası, forvet) · 11 = ilk 11 ortalaması");
                sb.AppendLine($"  {"",-24} {"K",-16} {"D",-16} {"O",-16} {"H",-16} {"11",-6}");
                var lineAvg = new double[2, 4];
                for (int team = 0; team < 2; team++)
                {
                    var xi = r.Players.Where(pm => pm.Team == team && pm.Started).ToList();
                    if (xi.Count == 0) xi = e.Live(team).Where(lp => lp.OnPitch).Select(lp => new PlayerMatch { PlayerId = lp.PlayerId, Team = team, Slot = lp.Slot, Started = true }).ToList();   // başlamadan açıldıysa sahadakiler
                    var gk = xi.Where(pm => IsGk(pm.Slot)).ToList(); var df = xi.Where(pm => IsDef(pm.Slot)).ToList(); var md = xi.Where(pm => IsMid(pm.Slot)).ToList(); var at = xi.Where(pm => IsAtt(pm.Slot)).ToList();
                    lineAvg[team, 0] = LineAvg(gk); lineAvg[team, 1] = LineAvg(df); lineAvg[team, 2] = LineAvg(md); lineAvg[team, 3] = LineAvg(at);
                    double all = LineAvg(xi);
                    sb.AppendLine($"  {(team == 0 ? "E " : "D ") + (team == 0 ? hc?.Name : ac?.Name),-24} {Cell(gk),-16} {Cell(df),-16} {Cell(md),-16} {Cell(at),-16} {(all > 0 ? all.ToString("0.0") : "-"),-6}");
                }
                string Diff(int i) => (lineAvg[0, i] - lineAvg[1, i]).ToString("+0.0;-0.0;0");
                sb.AppendLine($"  {"fark (E − D)",-24} {Diff(0),-16} {Diff(1),-16} {Diff(2),-16} {Diff(3),-16}");
                sb.AppendLine();
                for (int team = 0; team < 2; team++)
                {
                    sb.AppendLine($"KADRO {(team == 0 ? "E — " + hc?.Name : "D — " + ac?.Name)}");
                    foreach (var lp in e.Live(team).OrderBy(x => x.OnPitch || x.Used ? 0 : 1).ThenBy(x => Lineup.Order(x.Slot)))
                    {
                        var p = World.GetPlayer(lp.PlayerId);
                        int ovr = OvrAtSlot(lp.PlayerId, lp.Slot); if (ovr <= 0 && p != null) ovr = p.Ovr;
                        sb.AppendLine($"  {(team == 0 ? "E" : "D")}{_logNum[lp.PlayerId],-3} {lp.Slot,-4} {p?.Name,-28} {(lp.OnPitch ? "sahada" : "yedek"),-7} ovr {ovr,3} ({StarRating.FromOvr(ovr):0.0}★)  (id {lp.PlayerId})");
                    }
                }
                sb.AppendLine();
                sb.AppendLine("AKIŞ");
                LogWrite(sb.ToString()); LogFlush();
                _logFrameT = -1; _logEvents = 0; _logDecisions = 0; _logTactics = 0; _logTacTail = false;
                _logCost = _logCostMax = _logWriteCost = _logWriteMax = 0; _logCalls = _logSlow = _logWrites = 0; _logCostMaxAt = 0;   // ölçüm başlıktan sonra başlar
                if (_log != null) { Application.quitting -= LogQuit; Application.quitting += LogQuit; }   // oyun maç akarken kapatılırsa bellekteki kayıt diske verilir
                _logRecs = 0; _logChkNext = 0; _logMyTeam = MyClub != null && _my.Match.AwayClubId == MyClub.Id ? 1 : 0;
                Debug.Log($"Match log: {_logPath}" + (_logMirror != null ? " (+ Design\\MatchLogs)" : ""));
            }
            catch (Exception ex) { Debug.LogWarning("Match log open failed: " + ex.Message); _log = null; _logMirror = null; _logBuf.Clear(); }
        }

        /// <summary>Her gösterim adımında (maç akarken): yeni olaylar (EV), bu maçın yeni ham komut kayıtları (REC), ekran saatine kadarki dakika başı sağlamalar (CHK), taktik hamleleri (TAC — rakip insan menajerinki yazılmaz), haylayt içindeki kararlar (DEC) ve ekranda oynayan kareler (haylayt arası atlanır) belleğe yazılır; diske oyun durmuşken verilir (LogStop). Süresi ölçülür.</summary>
        private void LogTick()
        {
            if (_log == null) return;
            long tick0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                LogRecs();
                var e = _my.Engine; var r = e.Report; var ids = e.FrameIds;
                var sb = new System.Text.StringBuilder();
                for (; _logEvents < r.Events.Count; _logEvents++)
                {
                    var ev = r.Events[_logEvents]; if (ev.At > _clock) break;
                    if (ev.Type == MatchEventType.Possession || ev.Type == MatchEventType.Step) continue;
                    sb.AppendLine($"EV  {ClockText(r, ev.At, true)} [{(ev.Team == 0 ? "E" : ev.Team == 1 ? "D" : "-")}] {ev.Type}{(ev.PlayerId >= 0 ? " " + LogWho(ev.PlayerId) : "")}{(ev.OtherId >= 0 ? " / " + LogWho(ev.OtherId) : "")}{(ev.Type == MatchEventType.Chance || ev.Type == MatchEventType.Goal ? $" {ev.Chance} xG {ev.Xg:0.00} {ev.Outcome}" : "")}{(ev.Type == MatchEventType.Tackle || ev.Type == MatchEventType.Interception ? (ev.Success ? " (hücumcu kazandı)" : " (savunmacı kazandı)") : "")}{(string.IsNullOrEmpty(ev.Text) ? "" : " — " + ev.Text)}");
                }
                // Dakika başı sağlama: ekran saatine kadarki dakikalar (görülmüş kısım yeniden kurmada değişmez)
                {
                    while (_logChkNext <= _clock && e.Frames.Count > 0 && e.Frames[e.Frames.Count - 1].T >= _logChkNext)
                    {
                        var cf = e.FrameAt(_logChkNext, out _); if (cf == null) break;
                        sb.Append("CHK ").Append(ClockText(r, cf.T, false)).Append(" sn ").Append(F1(cf.T)).Append(" top ").Append(F2(cf.BallX)).Append(',').Append(F2(cf.BallY)).Append(',').Append(F2(cf.BallZ)).Append(" durum ").Append((int)cf.BallState).Append(" tutan ").Append(cf.Holder).Append(" h ").Append(FrameSum(cf).ToString("X8")).AppendLine();
                        _logChkNext += 60;
                    }
                }
                // TAC grubunun üstüne kesik çizgi: kare ve olay akışı içinde taktik hamleleri göze çarpsın; arada başka satır yoksa (önceki adımda da TAC ile bittiyse) çizgi tekrarlanmaz
                bool tacGroup = _logTacTail && sb.Length == 0, wroteTac = false;
                for (; _logTactics < r.TacticLog.Count; _logTactics++)
                {
                    var t = r.TacticLog[_logTactics]; if (t.At > _clock) break;
                    if (t.Who == "manager" && t.Team != _logMyTeam) continue;   // rakip insan menajerin hamlesi düz metin yazılmaz (karar; ham komut kaydı REC satırındadır)
                    if (!tacGroup) { sb.AppendLine(LogRule); tacGroup = true; }
                    wroteTac = true;
                    sb.AppendLine($"TAC {ClockText(r, t.At, true)} [{(t.Team == 0 ? "E" : "D")}] {t.Kind} ({t.Who}, {t.Minute}'): {t.Text}");
                }
                int afterTac = sb.Length;
                for (; _logDecisions < e.Decisions.Count; _logDecisions++)
                {
                    var d = e.Decisions[_logDecisions]; if (d.T > _clock) break;
                    if (_skipping) continue;   // haylayt dışı kararlar yazılmaz
                    string kind = d.Kind switch { 0 => "pass", 1 => "carry", 2 => "shot", 3 => "wait", 4 => "cross", 5 => "through", _ => "?" };
                    sb.AppendLine($"DEC {ClockText(r, d.T, true)} {LogWho(d.Player)}: {kind}{(d.Target >= 0 ? "→" + LogWho(d.Target) : "")} ({d.U.ToString("0.00", Inv)}) | {d.Options}");
                }
                if (!_skipping && !_paused)
                {
                    if (_logFrameT < 0 || _clock - _logFrameT > 6) { sb.AppendLine($"HL  {ClockText(r, _clock, false)} başlar"); _logFrameT = _clock - 0.5; }   // yeni haylayt (ya da ilk kare)
                    for (int fi = e.FrameIndexAfter(_logFrameT); fi < e.Frames.Count; fi++)
                    {
                        var f = e.Frames[fi]; if (f.T > _clock) break;
                        bool mirror = r.Mirrored(f.T, e.HalfTimeReached);
                        double bx = mirror ? MatchSim.L - f.BallX : f.BallX, by = mirror ? MatchSim.W - f.BallY : f.BallY;
                        string bs = f.BallState == 0 ? "held" : f.BallState == 1 ? "flight" : f.BallState == 2 ? "loose" : "dead";
                        sb.Append(ClockText(r, f.T, true)).Append(" | top ").Append(F1(bx)).Append(',').Append(F1(by)).Append(" z").Append(F1(f.BallZ)).Append(' ').Append(bs);
                        if (f.BallState == 1) { if (f.Lofted) sb.Append(" air"); if (f.IsShot) sb.Append(" shot"); if (f.IsCross) sb.Append(" cross"); }
                        if (f.Holder >= 0) sb.Append(" [").Append(LogWho(f.Holder)).Append(']'); else if (f.Receiver >= 0) sb.Append(" [→").Append(LogWho(f.Receiver)).Append(']');
                        if (f.Kick) sb.Append(" KICK ").Append(LogWho(f.Kicker));
                        if (f.DuelA >= 0) sb.Append(" DUEL ").Append(LogWho(f.DuelA)).Append(" v ").Append(LogWho(f.DuelB));
                        if (f.Intercept >= 0) sb.Append(" INT ").Append(LogWho(f.Intercept));
                        sb.AppendLine();
                        for (int team = 0; team < 2; team++)
                        {
                            sb.Append("   ").Append(team == 0 ? "E: " : "D: ");
                            bool first = true;
                            for (int i = 0; i < ids.Count; i++)
                            {
                                int id = ids[i]; if (!_logTeam.TryGetValue(id, out var tm) || tm != team || f.X[i] < 0) continue;
                                double x = mirror ? MatchSim.L - f.X[i] : f.X[i], y = mirror ? MatchSim.W - f.Y[i] : f.Y[i];
                                double tx = f.TX != null ? (mirror ? MatchSim.L - f.TX[i] : f.TX[i]) : x, ty = f.TY != null ? (mirror ? MatchSim.W - f.TY[i] : f.TY[i]) : y;
                                if (!first) sb.Append(" · "); first = false;
                                sb.Append(_logNum[id]).Append(' ').Append(_logSlot[id]).Append(' ').Append(F1(x)).Append(',').Append(F1(y)).Append(" >").Append(F1(tx)).Append(',').Append(F1(ty));
                                int fl = f.Flags != null ? f.Flags[i] : 0; int role = f.Role != null ? f.Role[i] : 0;
                                var tags = new List<string>();
                                if (id == f.Holder) tags.Add("*"); if ((fl & 2) != 0) tags.Add("C"); if ((fl & 8) != 0) tags.Add("B"); if ((fl & 1) != 0) tags.Add("S"); if ((fl & 16) != 0) tags.Add("X"); if (role > 0 && role < LogRoleTxt.Length) tags.Add(LogRoleTxt[role]);
                                if (tags.Count > 0) sb.Append(" [").Append(string.Join(" ", tags)).Append(']');
                            }
                            sb.AppendLine();
                        }
                        _logFrameT = f.T;
                    }
                }
                else if (_skipping) { if (_logFrameT >= 0 && _clock - _logFrameT <= 6 && _clock - _logFrameT > 0.4) sb.AppendLine($"HL  {ClockText(r, _logFrameT, false)} biter"); _logFrameT = -1; }
                // Dosyanın son satırı TAC mı (bu adımda TAC yazılıp ardından bir şey gelmediyse; hiç satır yazılmadıysa önceki hal kalır)
                if (wroteTac && sb.Length == afterTac) _logTacTail = true;
                else if (sb.Length > 0) _logTacTail = false;
                if (sb.Length > 0) LogWrite(sb.ToString());
                if (_logBuf.Length > LogBufCap) LogFlush();   // güvence (olağan akışta diske oyun durmuşken verilir — LogStop)
            }
            catch (Exception ex) { Debug.LogWarning("Match log tick failed: " + ex.Message); }
            long tickDt = System.Diagnostics.Stopwatch.GetTimestamp() - tick0; _logCost += tickDt; _logCalls++;
            if (tickDt > _logCostMax) { _logCostMax = tickDt; _logCostMaxAt = _clock; }
            if (tickDt * 250 > System.Diagnostics.Stopwatch.Frequency) _logSlow++;   // 4 ms'yi aşan çağrı
        }

        /// <summary>Kaydı kapatır: maç sonunda skor ve haylayt özeti ile SON; EXIT'te "devam edebilir" notuyla (PLAY MATCH aynı sayfaya dönerse kayıt aynı dosyaya eklenir).</summary>
        private void LogClose(bool final)
        {
            if (_log == null) return;
            try
            {
                var r = _my.Engine.Report;
                if (final)
                {
                    var sb = new System.Text.StringBuilder();
                    sb.AppendLine(); sb.AppendLine($"SON  {HomeClub?.Name} {r.HomeGoals}-{r.AwayGoals} {AwayClub?.Name}");
                    sb.AppendLine($"KAYIT olay {r.Events.Count} · komut {_logRecs} · kare {_my.Engine.Frames.Count} · süre {r.EndSeconds}");
                    sb.AppendLine($"KAYIT SÜRESİ akış {LogMs(_logCost)} ms ({_logCalls} çağrı, en uzun {LogMs(_logCostMax)} ms — {ClockText(r, _logCostMaxAt, false)}, 4 ms üstü {_logSlow}) · diske yazma {LogMs(_logWriteCost)} ms ({_logWrites} kez, en uzun {LogMs(_logWriteMax)} ms; başlık ve bu son yazma hariç)");
                    sb.AppendLine($"HAYLAYTLAR ({_hlLog.Count})");
                    foreach (var (c, st) in _hlLog.OrderBy(h => h.start)) sb.AppendLine($"  {ClockText(r, Math.Max(0, st - 1.0), false)}–{ClockText(r, Math.Min(r.TotalSeconds, HighlightEnd(c) + 1.0), false)}  sahiplik {c.Index} ({(c.Team == 0 ? "E" : "D")}), derece {c.Highlight}, en yüksek xG {MaxXg(c):0.00}");
                    LogWrite(sb.ToString()); LogFlush();
                    _log?.Dispose(); _log = null; _logMirror?.Dispose(); _logMirror = null; Application.quitting -= LogQuit;
                }
                else { LogRecs(); LogWrite($"--- EXIT {ClockText(r, _clock, false)} (kayıt sürebilir)" + Environment.NewLine); LogFlush(); _logTacTail = false; }
            }
            catch (Exception ex) { Debug.LogWarning("Match log close failed: " + ex.Message); }
        }

        // =====================================================================
        // Yan paneller: 11'ler ve puanlar; diğer maçlar
        // =====================================================================
        /// <summary>Sol sütun: rakibin dizilişi, altında MATCH STATS (benim ilk 11'im alt şeritte).</summary>
        private VisualElement LeftColumn()
        {
            var col = new VisualElement(); col.style.width = SideWidth; col.style.flexShrink = 0; col.style.marginRight = 8; col.style.minHeight = 0; col.style.overflow = Overflow.Hidden;
            _formWidget = FormPanel(); col.Add(_formWidget);
            // MATCH STATS asla ezilmez (flexShrink 0; satırlar tek satırlık, sabit boy): sığmayan yer diziliş sahasından alınır (FitPitch → _formPitchH)
            var stw = Widget("MATCH STATS", out var stb, 0f); stw.style.marginRight = 0; stw.style.marginTop = 8; stw.style.flexShrink = 0; _statsWidget = stw; _stats = new VisualElement(); stb.Add(_stats);
            var btns = new VisualElement(); btns.AddToClassList("row"); btns.AddToClassList("mp-sbar-btns");
            var xgBtn = new Button(ShowXgModal) { text = "xG GRAPH", tooltip = "Cumulative xG of both teams over the match, goals marked" }; xgBtn.AddToClassList("tool-btn"); xgBtn.AddToClassList("mp-xg-btn"); btns.Add(xgBtn);
            var heatBtn = new Button(ShowHeatModal) { text = "HEAT MAP", tooltip = "Where a player or the whole team has been so far (both teams attack to the right)" }; heatBtn.AddToClassList("tool-btn"); heatBtn.AddToClassList("mp-xg-btn"); heatBtn.style.marginRight = 0; btns.Add(heatBtn);
            stb.Add(btns);
            col.Add(stw);
            return col;
        }

        /// <summary>Sağ sütun: LATEST SCORES ve canlı puan tablosu (varsa); sığmazsa kaydırılır. Puan tablosu olmayan maçta (kupa eleme turu, Avrupa eleme turu, hazırlık) LATEST SCORES sütunun bütün boyunu kaplar.</summary>
        private VisualElement RightColumn()
        {
            var col = new VisualElement(); col.style.width = SideWidth; col.style.flexShrink = 0; col.style.minHeight = 0;
            // LATEST SCORES puan tablosu varken sabit yükseklikte (USS .mp-score-scroll 320 px ≈ 9 maç), kendi içinde kayar; puan tablosu altında
            var scw = Widget("LATEST SCORES", out var scb, 0f); scw.style.marginRight = 0; scw.style.flexShrink = 0;
            var ssv = new ScrollView(ScrollViewMode.Vertical); ssv.AddToClassList("mp-score-scroll"); ssv.horizontalScrollerVisibility = ScrollerVisibility.Hidden; ssv.verticalScrollerVisibility = ScrollerVisibility.Auto;
            _scores = new VisualElement(); ssv.Add(_scores); scb.Add(ssv);
            if (!HasTable())
            {   // puan tablosu yok: kutu sütunun dibine kadar uzar (boşluk kalmaz), maçlar kutunun içinde kayar
                _table = null;
                scw.style.flexGrow = 1; scw.style.flexShrink = 1; scw.style.minHeight = 0;
                scb.style.flexGrow = 1; scb.style.minHeight = 0;
                ssv.style.height = StyleKeyword.Auto; ssv.style.flexGrow = 1; ssv.style.flexShrink = 1; ssv.style.minHeight = 0;
                col.Add(scw);
                return col;
            }
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.style.flexGrow = 1; scroll.style.minHeight = 0; scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            scroll.Add(scw);
            var tw = Widget(_my.Match.Competition == CompetitionKind.SuperLig ? "LEAGUE TABLE" : "STANDINGS", out var tb, 0f); tw.style.marginTop = 8; tw.style.marginRight = 0;
            CompLogos.WidgetIcon(tw, _my.Match.Competition);   // tablonun yarışmasının logosu
            _table = new VisualElement(); tb.Add(_table); scroll.Add(tw);
            col.Add(scroll);
            return col;
        }

        private const int SideWidth = 320, FormWidth = 320, MinSideWidth = 300, CommHeight = 84;   // yorum: üç satır × 24 px + pay (yazı 16 px, kalın, beyaz) — sahanın boy bütçesi bununla
        private const int CommLift = 24;   // yorum kutusu bir satır (24 px) daha uzun: fazlası yukarı, sahanın alt taç çizgisinin dışındaki yeşil paya biner (saha küçülmez — bütçe CommHeight ile)
        private const float FormPitchMax = 400f, FormPitchMin = 320f;   // rakip diziliş sahası: tam boy 400 px; MATCH STATS (11 satır) sığmıyorsa 320'ye kadar kısalır (kartlar 74 px, satır aralığı %16,5 → 320'de 53 px, hafif bindirme)
        private VisualElement _formWidget, _statsWidget; private float _formPitchH = FormPitchMax;

        /// <summary>Rakip diziliş sahasının o anki boyu (kurulmadıysa hedef boy).</summary>
        private float CurrentFormPitchH()
        {
            var host = _formHost[ShownTeam]; if (host == null || host.childCount == 0) return _formPitchH;
            float h = host[0].resolvedStyle.height; return float.IsNaN(h) || h <= 0 ? _formPitchH : h;
        }
        private void ApplyFormPitchH() { foreach (var host in _formHost) if (host != null && host.childCount > 0) host[0].style.height = _formPitchH; }

        /// <summary>Diziliş panelinde gösterilen takım (açılır listeden; varsayılan rakip). Sayfa yeniden kurulsa da korunur.</summary>
        private int _formShown = -1;
        private int ShownTeam => _formShown >= 0 ? _formShown : 1 - MyTeam;
        /// <summary>Diziliş paneli yedekleri gösteriyor (sahanın sağ alt köşesindeki SUBS düğmesi; seçili takım — rakibin yedekleri de buradan görülür). Takım değişse de, sayfa yeniden kurulsa da korunur.</summary>
        private bool _formSubs;
        private const int FormBenchCols = 3, FormBenchRows = 4;   // yalnız arayüz: yedekler görünümünde sıra başına kart; sıra aralığı en az bu kadar sıraya göre (9 yedek 3 × 3, 12 yedek 4 × 3)
        private const float FormBenchTop = 2f, FormBenchBand = 88f;   // yalnız arayüz: kart sıralarının dikey bandı (sahanın yüzdesi) — altta düğmenin yeri boş kalır

        /// <summary>Diziliş paneli (sahanın hemen yanında): başlıkta takım seçici (rakip / kendi kulübüm; varsayılan rakip), altında seçili takımın diziliş sahası (Tactics sayfasındaki düzen: yer kartları, altında canlı puan).
        /// İki takımın sahası da kurulur, yalnız seçili olan görünür ve yenilenir. Sahanın sağ alt köşesindeki SUBS düğmesi sahayı seçili takımın yedeklerine çevirir (FormSubsButton, RefreshFormBench).</summary>
        private VisualElement FormPanel()
        {
            int opp = 1 - MyTeam; if (_formShown < 0) _formShown = opp;
            var w = Widget(null, out var body, 0f); w.style.width = new Length(100, LengthUnit.Percent); w.style.flexShrink = 0; w.style.marginRight = 0;
            var head = new VisualElement(); head.AddToClassList("widget-head");
            var icon = new VisualElement(); icon.AddToClassList("widget-icon"); head.Add(icon);
            string NameOf(int t) => ((t == 0 ? HomeClub : AwayClub)?.DisplayName ?? "?").ToUpperInvariant();
            var choices = new List<string> { NameOf(opp), NameOf(MyTeam) };
            var dd = new DropdownField(choices, _formShown == opp ? 0 : 1) { tooltip = "Which team's line-up to show — the opposition or your own" }; dd.AddToClassList("years-dd"); dd.AddToClassList("mp-form-dd");
            dd.RegisterValueChangedCallback(_ => { _formShown = dd.index == 0 ? opp : MyTeam; ApplyFormShown(); });
            head.Add(dd); w.Insert(0, head);
            for (int t = 0; t < 2; t++) { _formHost[t] = new VisualElement(); _formHost[t].style.alignItems = Align.Center; _formSig[t] = null; body.Add(_formHost[t]); }   // diziliş sahası en çok 380 px, ortalı (yan panel genişleyince kartlar yayılmaz)
            ApplyFormShown();
            return w;
        }

        private void ApplyFormShown()
        {
            for (int t = 0; t < 2; t++) if (_formHost[t] != null) _formHost[t].style.display = t == ShownTeam ? DisplayStyle.Flex : DisplayStyle.None;
            if (_my != null) { RefreshFormation(ShownTeam); ApplyFormPitchH(); }
        }

        private VisualElement _table; private string _tableSig;
        private bool HasTable() => _my.Match.Competition == CompetitionKind.SuperLig || (_my.Match.Competition == CompetitionKind.EuropaLeague || _my.Match.Competition == CompetitionKind.ChampionsLeague) && (World.EuroCompetitions.FirstOrDefault(c => c.Kind == _my.Match.Competition)?.League.Contains(_my.Match) ?? false);   // Avrupa'da yalnız lig evresi maçında (eleme turunda tablo yok)

        private sealed class TRow { public int ClubId; public int P, W, D, L, GF, GA, Pts; public int GD => GF - GA; public bool Live; }

        /// <summary>Canlı puan tablosu: oynanmış maçlar + günün canlı skorları (gösterim saatine kadar, sanki bitmiş gibi). Süper Lig'de 20 takım; Avrupa'da lig evresinin tam tablosu (36 takım, kayar).</summary>
        private void RefreshTable()
        {
            if (_table == null) return;
            var comp = _my.Match.Competition;
            IEnumerable<int> clubs; IEnumerable<Match> matches;
            if (comp == CompetitionKind.SuperLig) { clubs = World.SuperLigClubIds; matches = World.Fixture.Matches; }
            else { var ec = World.EuroCompetitions.FirstOrDefault(c => c.Kind == comp); if (ec == null) return; clubs = ec.ClubIds; matches = ec.League; }
            var rows = clubs.ToDictionary(id => id, id => new TRow { ClubId = id });
            void Add(int h, int a, int hg, int ag, bool live)
            {
                if (!rows.TryGetValue(h, out var H) || !rows.TryGetValue(a, out var A)) return;
                H.P++; A.P++; H.GF += hg; H.GA += ag; A.GF += ag; A.GA += hg;
                if (hg > ag) { H.W++; A.L++; H.Pts += 3; } else if (hg < ag) { A.W++; H.L++; A.Pts += 3; } else { H.D++; A.D++; H.Pts++; A.Pts++; }
                if (live) { H.Live = true; A.Live = true; }
            }
            foreach (var m in matches.Where(m => m.Played)) Add(m.HomeClubId, m.AwayClubId, m.HomeGoals, m.AwayGoals, false);
            var inTable = new HashSet<string>(matches.Where(m => !m.Played).Select(m => m.Key));
            foreach (var r in _runners.Where(r => r.Match.Competition == comp && inTable.Contains(r.Match.Key)))   // yalnız o tablonun maçları (Avrupa'da eleme turu maçı lig evresine yazılmaz)
            {
                var g = ShownGoals(r); int hg = g.Count(x => x.Team == 0), ag = g.Count - hg;   // skor şeridiyle AYNI kural: tablo, menajerin o an ekranında gördüğü skorlarla
                Add(r.Match.HomeClubId, r.Match.AwayClubId, hg, ag, true);
            }
            var list = rows.Values.OrderByDescending(r => r.Pts).ThenByDescending(r => r.GD).ThenByDescending(r => r.GF).ThenBy(r => World.GetClub(r.ClubId)?.DisplayName).ToList();
            string sig = string.Join("|", list.Select(r => $"{r.ClubId}:{r.P}:{r.GD}:{r.Pts}")); if (sig == _tableSig) return; _tableSig = sig;
            _table.Clear();
            int myId = MyClub.Id, oppId = MyHome ? _my.Match.AwayClubId : _my.Match.HomeClubId;
            int start = 0, count = list.Count;   // Avrupa lig evresinde de tam tablo (36 takım; sağ sütun kayar) — eskiden kulübün çevresindeki 12 satırdı, "yarım" görünüyordu
            var head = new VisualElement(); head.AddToClassList("row"); head.AddToClassList("mp-tbl-row"); head.AddToClassList("head");
            foreach (var (t, cls) in new[] { ("POS", "mp-tbl-pos"), ("TEAM", "mp-tbl-team"), ("PLD", "mp-tbl-num"), ("GD", "mp-tbl-num"), ("PTS", "mp-tbl-num") }) { var l = new Label(t); l.AddToClassList(cls); head.Add(l); }
            _table.Add(head);
            for (int i = start; i < start + count; i++)
            {
                var r = list[i]; var c = World.GetClub(r.ClubId);
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("mp-tbl-row");
                if (r.ClubId == myId) row.AddToClassList("mine"); else if (r.ClubId == oppId) row.AddToClassList("opp");
                if (c?.IsHuman == true) row.AddToClassList("human");   // insan kulüpleri mor (puan tablosu ve fikstürle aynı)
                if (comp == CompetitionKind.SuperLig ? i < 4 : i < 8) row.AddToClassList("zone1"); else if (comp == CompetitionKind.SuperLig ? i < 7 : i < 24) row.AddToClassList("zone2");
                var pos = new Label(Ordinal(i + 1)); pos.AddToClassList("mp-tbl-pos"); row.Add(pos);
                var team = new VisualElement(); team.AddToClassList("row"); team.AddToClassList("mp-tbl-team"); team.style.alignItems = Align.Center;
                var b = ClubLogos.Badge(c, 16); b.style.marginRight = 6; b.style.flexShrink = 0; team.Add(b);
                var n = new Label(ClubLabel(c)); n.AddToClassList("mp-tbl-name"); if (r.Live) n.AddToClassList("live"); team.Add(n); row.Add(team);
                var pl = new Label(r.P.ToString()); pl.AddToClassList("mp-tbl-num"); row.Add(pl);
                var gd = new Label(r.GD.ToString()); gd.AddToClassList("mp-tbl-num"); row.Add(gd);
                var pt = new Label(r.Pts.ToString()); pt.AddToClassList("mp-tbl-num"); pt.AddToClassList("pts"); row.Add(pt);
                _table.Add(row);
            }
        }

        private static string Ordinal(int n) => n + (n % 100 >= 11 && n % 100 <= 13 ? "th" : n % 10 == 1 ? "st" : n % 10 == 2 ? "nd" : n % 10 == 3 ? "rd" : "th");

        private void RefreshLists() { RefreshFormation(0); RefreshFormation(1); RefreshStrip(); }

        /// <summary>Diziliş sahası: kadro değişmediyse yalnızca puan/enerji/işaret güncellenir; değişiklikte yeniden kurulur. SUBS düğmesi açıkken saha yerine yedekler (RefreshFormBench).</summary>
        private void RefreshFormation(int team)
        {
            var host = _formHost[team]; if (host == null || team != ShownTeam) return;   // yalnız seçili takımın sahası yenilenir (öbürü gizli; seçilince hemen kurulur)
            if (_formSubs) { RefreshFormBench(team, host); return; }   // SUBS düğmesi: saha yerine seçili takımın yedekleri
            var pin = new HashSet<int>();
            var live = team == MyTeam ? WithPending(_my.Engine.LiveAt(team, _clock).ToList(), PendingMine(false), pin) : _my.Engine.LiveAt(team, _clock).Where(p => p.OnPitch).ToList();   // gösterim saatine göre (motor önde koşar); kendi takımımda onayladığım ama ekranda henüz olmamış değişiklikler hemen (giren mavi çerçeveli)
            string sig = "X:" + string.Join(",", live.OrderBy(p => p.PlayerId).Select(p => $"{p.PlayerId}:{p.Slot}{(pin.Contains(p.PlayerId) ? "+" : "")}"));   // X: saha · S: yedekler (düğmeyle görünüm değişince yeniden kurulur)
            if (sig != _formSig[team])
            {
                _formSig[team] = sig; host.Clear(); _formCards[team].Clear();
                var pitch = new VisualElement(); pitch.AddToClassList("mp-form-pitch"); pitch.style.maxWidth = 380; pitch.style.height = _formPitchH;
                foreach (var cls in new[] { "mp-form-half", "mp-form-circle", "mp-form-box-top", "mp-form-box-bottom" }) { var l = new VisualElement(); l.AddToClassList(cls); l.pickingMode = PickingMode.Ignore; pitch.Add(l); }
                var xs = CardPositions(live.Select(p => p.Slot));
                foreach (var lp in live)
                {
                    var p = World.GetPlayer(lp.PlayerId); var slot = Lineup.Slot(lp.Slot); if (p == null || slot == null) continue;
                    var card = new VisualElement(); card.AddToClassList("tac-card"); card.AddToClassList("mp-fcard"); card.AddToClassList(SquadPage.SlotGroupClass(slot.Code)); if (pin.Contains(lp.PlayerId)) card.AddToClassList("mp-draft-in");   // girmesi bekleniyor
                    var head = new VisualElement(); head.AddToClassList("tac-card-head"); head.AddToClassList("mp-fcard-head");
                    var code = new Label($"{(Num(p) > 0 ? Num(p) + " · " : "")}{slot.Code}"); code.AddToClassList("tac-card-code"); head.Add(code); IjcTag(head, p); card.Add(head);
                    var name = new Label(Short(p.Name)); name.AddToClassList("tac-card-name"); name.AddToClassList("mp-fcard-name"); card.Add(name);
                    var rt = new Label("6.7"); rt.AddToClassList("mp-frating"); card.Add(rt);
                    var mk = new VisualElement { pickingMode = PickingMode.Ignore }; mk.AddToClassList("mp-fmarks"); card.Add(mk);   // gol (top) ve asist (krampon) simgeleri — ApplyCardMarks
                    var cm = new VisualElement { pickingMode = PickingMode.Ignore }; cm.AddToClassList("mp-cardmark"); card.Add(cm);   // sarı / kırmızı kart dikdörtgeni (ApplyCardMarks açar)
                    var sm = MatchIcons.SubArrows(12f); sm.AddToClassList("mp-submark"); card.Add(sm);   // oyuna sonradan girdi: ad satırının solunda giriş / çıkış oku (ApplyCardMarks açar)
                    card.Add(InjuryMark());   // sakatlık işareti (sağ altta; ApplyCardMarks açar)
                    var fc = new VisualElement(); fc.AddToClassList("mp-fface"); card.Add(fc);   // ruh hali yüzü (sol altta, puan rozetinin yanında) — ApplyFace
                    var en = new VisualElement(); en.AddToClassList("mp-fenergy"); card.Add(en);
                    card.tooltip = p.Name; var pp = p; card.RegisterCallback<ClickEvent>(_ => OpenPlayer(pp)); PlayerMenu.AttachArea(card, pp);   /* rakip oyuncu da açılır; sağ tık oyuncu menüsü */
                    card.style.position = UnityEngine.UIElements.Position.Absolute;
                    card.style.left = new Length(xs.TryGetValue(slot.Code, out var px) ? px : ColX[slot.Col], LengthUnit.Percent);
                    card.style.top = new Length(RowY[slot.Row], LengthUnit.Percent);
                    card.style.translate = new Translate(new Length(-50, LengthUnit.Percent), new Length(-50, LengthUnit.Percent));
                    pitch.Add(card);
                    _formCards[team][lp.PlayerId] = (rt, en, mk);
                }
                pitch.Add(FormSubsButton()); host.Add(pitch);   // düğme sağ alt köşede, kartların üstünde (kaleci ortada: köşe hep boş)
            }
            foreach (var lp in live)
            {
                if (!_formCards[team].TryGetValue(lp.PlayerId, out var c)) continue;
                double rating = _finished ? lp.Rec.Rating : lp.Rec.RatingAt(_clock / Math.Max(1.0, _my.Engine.Report.TotalSeconds > 0 ? _my.Engine.Report.TotalSeconds : 5600));   // canlı puan: maç ilerledikçe açılır (erken dakikalarda birkaç olay puanı uçurmaz)
                if (pin.Contains(lp.PlayerId)) InBadge(c.rating);   // girmesi bekleniyor (onaylandı, ekranda henüz olmadı): puanı yok — mavi "IN" (eskiden 0.0 yazıyordu)
                else { c.rating.text = rating.ToString("0.0"); RatingStyle(c.rating, rating); }
                c.energy.style.width = new Length((float)Math.Max(0, Math.Min(100, lp.Energy)), LengthUnit.Percent);
                c.energy.style.backgroundColor = lp.Energy >= 70 ? AttrHigh : lp.Energy >= 45 ? AttrMid : AttrLow;
                ApplyCardMarks(lp, c.marks); ApplyFace(lp, c.marks.parent, 15f);
            }
        }

        /// <summary>Diziliş sahasının sağ alt köşesindeki düğme (kaleci ortada durduğundan köşe hep boş): sahayı seçili takımın yedeklerine çevirir, yedeklerdeyken XI yazar ve sahaya döner (alt şeridin SUBS sekmesi gibi).</summary>
        private Button FormSubsButton()
        {
            var b = new Button(() => { _formSubs = !_formSubs; _formSig[0] = _formSig[1] = null; RefreshFormation(ShownTeam); }) { text = _formSubs ? "XI" : "SUBS", tooltip = "Show the bench / the starting eleven" };
            b.AddToClassList("mp-form-subs"); b.EnableInClassList("on", _formSubs);
            return b;
        }

        /// <summary>Diziliş panelinin yedekler görünümü (SUBS düğmesi; rakipte de): sahanın çizgisiz zemininde üçerli sıralar — önce oynamamış yedekler (yedek kulübesi sırasıyla), sonra oyundan çıkanlar
        /// (çıkış sırasıyla, soluk). Alt şeridin SUBS görünümüyle aynı kural: gösterim saatine göre (LiveAt), kırmızı kart gören burada yok, kendi takımımda onaylayıp ekranda henüz olmamış değişiklikle giren düşer.
        /// Kadro değişmediyse yalnız kondisyon çizgisi ve işaretler güncellenir.</summary>
        private void RefreshFormBench(int team, VisualElement host)
        {
            var all = _my.Engine.LiveAt(team, _clock).ToList();
            var pin = new HashSet<int>(); if (team == MyTeam) WithPending(all, PendingMine(false), pin);
            var shown = all.Where(p => !p.OnPitch && !p.Used && !pin.Contains(p.PlayerId)).OrderBy(p => Lineup.Order(p.Slot)).Concat(all.Where(p => !p.OnPitch && p.Used && !SentOff(p)).OrderBy(p => p.Rec.OffSecond)).ToList();
            string sig = "S:" + string.Join(",", shown.Select(p => $"{p.PlayerId}:{(p.Used ? 1 : 0)}"));
            if (sig != _formSig[team])
            {
                _formSig[team] = sig; host.Clear(); _formCards[team].Clear();
                var pitch = new VisualElement(); pitch.AddToClassList("mp-form-pitch"); pitch.style.maxWidth = 380; pitch.style.height = _formPitchH;   // host[0]: boyu saha görünümüyle aynı kuraldan (ApplyFormPitchH)
                int rows = Math.Max(FormBenchRows, (shown.Count + FormBenchCols - 1) / FormBenchCols), i = 0;
                foreach (var lp in shown)
                {
                    var p = World.GetPlayer(lp.PlayerId); if (p == null) continue;
                    var card = FormBenchCard(team, lp, p);
                    card.style.position = UnityEngine.UIElements.Position.Absolute;
                    card.style.left = new Length((i % FormBenchCols + 0.5f) * 100f / FormBenchCols, LengthUnit.Percent);
                    card.style.top = new Length(FormBenchTop + (i / FormBenchCols + 0.5f) * FormBenchBand / rows, LengthUnit.Percent);
                    card.style.translate = new Translate(new Length(-50, LengthUnit.Percent), new Length(-50, LengthUnit.Percent));
                    pitch.Add(card); i++;
                }
                if (i == 0) { var none = new Label("No substitutes left."); none.AddToClassList("mp-form-none"); pitch.Add(none); }
                pitch.Add(FormSubsButton()); host.Add(pitch);
            }
            foreach (var lp in shown)
            {
                if (!_formCards[team].TryGetValue(lp.PlayerId, out var c)) continue;
                double en = lp.Used ? lp.Energy : World.GetPlayer(lp.PlayerId)?.Condition ?? 0;   // oynamamış yedek: kulüpteki kondisyon; oyundan çıkan: çıktığı andaki enerji
                c.energy.style.width = new Length((float)Math.Max(0, Math.Min(100, en)), LengthUnit.Percent);
                c.energy.style.backgroundColor = en >= 70 ? AttrHigh : en >= 45 ? AttrMid : AttrLow;
                ApplyCardMarks(lp, c.marks);
            }
        }

        /// <summary>Yedekler görünümünün kartı (diziliş sahasındaki kartın eşi, 74 px): başlıkta numara · ana mevki (mevki grubunun rengi), ad, rozette oynamamış yedekte mevki yazısı, oyundan çıkanda çıkış dakikası
        /// ("off 63'" / "injured 63'"; kart soluk), gol / kart / sakatlık / giriş-çıkış işaretleri (ApplyCardMarks), altta kondisyon çizgisi. Tıklayınca oyuncu sayfası, sağ tık oyuncu menüsü.</summary>
        private VisualElement FormBenchCard(int team, LivePlayer lp, Player p)
        {
            bool off = lp.Used;   // oyundan çıkan (oynamamış yedekte false)
            var card = new VisualElement(); card.AddToClassList("tac-card"); card.AddToClassList("mp-fcard"); card.AddToClassList(GroupClass(p.Position)); if (off) card.AddToClassList("off");
            var head = new VisualElement(); head.AddToClassList("tac-card-head"); head.AddToClassList("mp-fcard-head");
            var code = new Label($"{(Num(p) > 0 ? Num(p) + " · " : "")}{PosCode(p.Position)}"); code.AddToClassList("tac-card-code"); head.Add(code); IjcTag(head, p); card.Add(head);
            var name = new Label(Short(p.Name)); name.AddToClassList("tac-card-name"); name.AddToClassList("mp-fcard-name"); card.Add(name);
            var rt = new Label(off ? $"{(lp.Rec.Injury != null ? "injured" : "off")} {lp.Rec.OffSecond / 60 + 1}'" : PositionFormat.Fm(p.Position, System.Array.Empty<Position>())); rt.AddToClassList("mp-frating"); if (!off) rt.AddToClassList("sub"); card.Add(rt);
            var mk = new VisualElement { pickingMode = PickingMode.Ignore }; mk.AddToClassList("mp-fmarks"); card.Add(mk);   // gol (top) ve asist (krampon) simgeleri — ApplyCardMarks
            var cm = new VisualElement { pickingMode = PickingMode.Ignore }; cm.AddToClassList("mp-cardmark"); card.Add(cm);   // sarı kart dikdörtgeni
            var sm = MatchIcons.SubArrows(12f); sm.AddToClassList("mp-submark"); card.Add(sm);   // oyuna sonradan girip çıkan: giriş / çıkış oku
            card.Add(InjuryMark());   // sakatlıkla çıkan
            var en = new VisualElement(); en.AddToClassList("mp-fenergy"); card.Add(en);
            card.tooltip = p.Name; var pp = p; card.RegisterCallback<ClickEvent>(_ => OpenPlayer(pp)); PlayerMenu.AttachArea(card, pp);
            _formCards[team][lp.PlayerId] = (rt, en, mk);
            return card;
        }

        /// <summary>Oyuncunun ekrandaki enerjisi: gösterim saatine göre (MatchSim.EnergyAt — motor önde koşar; ilerideki sakatlığın enerji düşüşü ekranda sakatlık görünmeden çıkmasın).</summary>
        private double ShownEnergy(LivePlayer lp) { double v = _my.Engine.EnergyAt(lp.PlayerId, _clock); return double.IsNaN(v) ? lp.Energy : v; }

        /// <summary>Tactics sayfasındaki yatay sıkışma: kanatlar %10/%90 sabit, ortadakiler dolu sayısına göre eşit aralık.</summary>
        internal static Dictionary<string, float> CardPositions(IEnumerable<string> slots)
        {
            var pos = new Dictionary<string, float>();
            var set = new HashSet<string>(slots.Where(Lineup.IsPitchCode));
            for (int r = 0; r < Lineup.Rows; r++)
            {
                var occ = Lineup.Pitch.Where(sl => sl.Row == r && set.Contains(sl.Code)).OrderBy(sl => sl.Col).ToList();
                bool wide = occ.Any(sl => sl.Col == 0 || sl.Col == 4);
                var central = occ.Where(sl => sl.Col >= 1 && sl.Col <= 3).ToList();
                foreach (var sl in occ) if (sl.Col == 0) pos[sl.Code] = 10f; else if (sl.Col == 4) pos[sl.Code] = 90f;
                int k = central.Count;
                for (int i = 0; i < k; i++)
                    pos[central[i].Code] = wide ? 10f + 80f * (i + 1) / (k + 1) : k == 1 ? 50f : k == 2 ? (i == 0 ? 37f : 63f) : 25f + 25f * i;
            }
            return pos;
        }

        // =====================================================================
        // Alt şerit: TACTICS & SUBS · diziliş/stil · MENTALITY · INSTRUCTIONS · SHOUTS · ilk 11 (ya da yedekler) · SUBS sekmesi
        // =====================================================================
        private bool _showSubs;            // alt şerit yedekleri gösteriyor (SUBS sekmesi)
        private string _stripSig;          // şeritteki kartların imzası (kadro değişmediyse yalnız puan/enerji güncellenir)
        private readonly Dictionary<int, (Label rating, VisualElement energy, VisualElement marks)> _stripCards = new Dictionary<int, (Label, VisualElement, VisualElement)>();
        private Label _formLbl; private DropdownField _mentDd; private Button _subsTab;

        /// <summary>Alt şerit (FM düzeni): solda TACTICS &amp; SUBS düğmesi, diziliş · stil satırı (tıklayınca taktik penceresi), MENTALITY açılır listesi (anında uygulanır),
        /// INSTRUCTIONS (talimat penceresi) ve SHOUTS; ortada benim ilk 11'im — SUBS sekmesi şeridi yedeklere çevirir; kartlar tıklanınca oyuncu sayfası.</summary>
        private VisualElement BottomBar()
        {
            var bar = new VisualElement(); bar.AddToClassList("row"); bar.AddToClassList("mp-bar");
            var e = _my.Engine; int team = MyTeam;
            // Sol blok
            var left = new VisualElement(); left.AddToClassList("mp-bar-left");
            var top = new VisualElement(); top.AddToClassList("row"); top.style.alignItems = Align.Center;
            _tacBtn = new Button(OpenTactics) { text = "TACTICS & SUBS", tooltip = "Tactics window: style, substitutions, instructions" }; _tacBtn.AddToClassList("tool-btn"); _tacBtn.AddToClassList("mp-bar-small"); top.Add(_tacBtn);
            left.Add(top);
            _formLbl = new Label(""); _formLbl.AddToClassList("mp-bar-form"); _formLbl.tooltip = "Formation · style — click to open the tactics window";
            _formLbl.RegisterCallback<ClickEvent>(_ => OpenTactics()); left.Add(_formLbl);
            var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Stretch;
            var ment = new VisualElement(); ment.AddToClassList("mp-ment");
            var ml = new Label("MENTALITY"); ml.AddToClassList("mp-bar-cap"); ment.Add(ml);
            var ments = Tactic.Mentalities.Select(Tactic.MentalityLabel).ToList();
            _mentDd = new DropdownField(ments, 0) { tooltip = "Mentality — applies from the next possession" }; _mentDd.AddToClassList("years-dd"); _mentDd.AddToClassList("tac-dd"); _mentDd.AddToClassList("mp-ment-dd");
            _mentDd.RegisterValueChangedCallback(ev =>
            {
                if (_finished || _mentDd.index < 0) return;
                var cur = e.TacticOf(team); if (cur == null) return;
                var pend = PendingTactic(); var mt = Tactic.Mentalities[_mentDd.index];
                var curStyle = pend != null ? (TacticStyle)pend.A : cur.Style; var curMent = pend != null ? (Mentality)pend.B : cur.Mentality;
                if (mt == curMent) return;
                if (CommandsLocked) { UIShell.Instance.Toast(LockedMessage); RefreshBarLabels(); return; }
                var r = Boot.Send(new MatchTacticCommand { MatchKey = _my.Match.Key, Chain = StampChain(e), Style = (int)curStyle, Mentality = (int)mt });
                if (!r.Ok) { UIShell.Instance.Toast(r.Message); RefreshBarLabels(); return; }
                ApplyNewCommands(_my);
                UIShell.Instance.Toast(Tactic.MentalityLabel(mt) + (PendingTactic() == null ? "" : " — from the next possession"));   // karar: bildirimde saat yok
                RefreshBarLabels();
            });
            ment.Add(_mentDd); row.Add(ment);
            var btns = new VisualElement(); btns.AddToClassList("mp-bar-btns");
            var ins = new Button(() => ShowInstructionsModal()) { text = "INSTRUCTIONS", tooltip = "Match instructions" }; ins.AddToClassList("tool-btn"); ins.AddToClassList("mp-bar-btn"); ins.AddToClassList("mp-ins"); btns.Add(ins);
            _insBtn = ins;   // SHOUTS gibi: verilebilirken turuncu çerçeve ve yazı, maç bitince / komut hakkı yokken kapalı ve soluk (RefreshShoutsBtn)
            var shouts = new Button(ShowShouts) { text = "SHOUTS", tooltip = "Touchline shouts" }; shouts.AddToClassList("tool-btn"); shouts.AddToClassList("mp-bar-btn"); shouts.AddToClassList("mp-shouts"); btns.Add(shouts);
            _shoutsBtn = shouts; RefreshShoutsBtn(); shouts.schedule.Execute(RefreshShoutsBtn).Every(300);   // bağırılamayan dönemde kapalı (soluk), bağırılabilirken turuncu
            row.Add(btns);
            left.Add(row);
            if (Spec) { left.style.visibility = Visibility.Hidden; left.SetEnabled(false); }   // seyir: komut bloğu yok (yeri korunur — ilk 11 şeridi aynı yerde)
            bar.Add(left);
            // İlk 11 / yedekler şeridi
            _bench = new VisualElement(); _bench.AddToClassList("row"); _bench.AddToClassList("mp-xi"); bar.Add(_bench); _stripSig = null; _stripCards.Clear();   // sayfa yeniden kurulunca (EXIT → PLAY MATCH) kartlar yeni şeride kurulur
            // SUBS sekmesi (dikey)
            _subsTab = new Button(() => { _showSubs = !_showSubs; _stripSig = null; RefreshStrip(); }) { text = "S\nU\nB\nS", tooltip = "Show the bench / the starting eleven" }; _subsTab.AddToClassList("mp-subs-tab"); bar.Add(_subsTab);
            RefreshBarLabels();
            return bar;
        }

        /// <summary>Diziliş · stil etiketi ve mentalite listesi motorun o anki taktiğinden (modal ya da liste değiştirince yenilenir).</summary>
        private void RefreshBarLabels()
        {
            if (_formLbl == null) return;
            var tac = _my.Engine.TacticOf(MyTeam) ?? (MyHome ? _my.Home.Tactic : _my.Away.Tactic);
            var pend = PendingTactic();   // sonraki sahiplikte uygulanacak seçim: şeritte hemen görünür
            var style = pend != null ? (TacticStyle)pend.A : tac.Style; var ment = pend != null ? (Mentality)pend.B : tac.Mentality;
            string form = LiveFormationName() ?? "Custom";   // motorun o anki yerlerinden (maç içinde diziliş / hazır taktik değişince güncel; eksik adamda oynanan diziliş kalır); hiçbirine uymuyorsa taktik penceresindeki gibi "Custom"
            int waiting = PendingMine(false).Count(c => c.Kind == GameSession.MatchCmdSub || c.Kind == GameSession.MatchCmdWithdraw);
            _formLbl.text = $"{form}  —  {Tactic.StyleLabel(style)}" + (pend != null ? "  · from next possession" : "") +
                (waiting > 0 ? $"  · {waiting} pending" : "");
            var ments = Tactic.Mentalities.Select(Tactic.MentalityLabel).ToList();
            int idx = ments.IndexOf(Tactic.MentalityLabel(ment)); if (idx >= 0 && _mentDd.index != idx) _mentDd.SetValueWithoutNotify(ments[idx]);
        }

        /// <summary>Maç ekranının bildiği dizilişler: hazır dizilişler ve ekrandaki kulübün (kendi kulübüm; seyirde izlenen insan menajerin kulübü) kayıtlı özel dizilişleri — ad ve yerler (TacticFamiliarity.AllFormations).</summary>
        private IEnumerable<(string name, string[] slots)> MyFormations => MyClub == null ? Lineup.Formations : MyClub.Familiarity.AllFormations();

        /// <summary>Oynanan dizilişin adı, MOTORUN O ANKİ kadrosundan ve yerlerinden (stil / mentalite etiketi gibi: komut motora uygulandığı an). Gösterim saatine göre (LiveAt) OKUNMAZ: yer kodu zamana bağlı
        /// tutulmaz — motor ekranın önünde koştuğundan değişiklik + diziliş birlikte uygulanınca gösterim saatindeki kadro (çıkan oyuncu eski yeriyle sahada, giren henüz yok) hiçbir dizilişe uymuyor,
        /// şerit maça çıkılan dizilişi yazıyor ve bir daha yenilenmiyordu.
        /// On bir adam: yerleri birebir tutan diziliş (hazır ya da kayıtlı). Eksik adam (kırmızı kart, boşluk): kalan yerler oynanan dizilişin (motorun izlediği — MatchSim.FormationOf) parçasıysa o,
        /// değilse parçası olduğu ilk diziliş (motorun kuralı: FormationOfMask). Hiçbirine uymuyorsa null.</summary>
        private string LiveFormationName()
        {
            var forms = MyFormations.ToList();
            var occ = new HashSet<string>(WithPending(_my.Engine.Live(MyTeam).ToList(), PendingMine(true), null).Select(p => p.Slot));   // motora henüz uygulanmamış onaylı değişikliklerim de (diziliş onaylanınca hemen yazar)
            if (occ.Count >= 11) { foreach (var (name, slots) in forms) if (occ.Count == slots.Length && slots.All(occ.Contains)) return name; return null; }
            int cur = _my.Engine.FormationOf(MyTeam);
            if (cur >= 0 && cur < forms.Count && occ.All(forms[cur].slots.Contains)) return forms[cur].name;
            foreach (var (name, slots) in forms) if (occ.All(slots.Contains)) return name;
            return null;
        }
        /// <summary>Şerit yeniden kurulur (değişiklik, SUBS sekmesi).</summary>
        private void RefreshBench() { _stripSig = null; RefreshStrip(); }

        /// <summary>İlk 11 (saha sırasıyla: kaleci → forvet; kırmızı kart gören de kalır — adının yanında kırmızı kart, kart soluk değil) ya da yedekler (oynamamışlar, sonra oyundan çıkanlar dakikasıyla soluk);
        /// kadro değişmediyse yalnız puan, enerji ve işaret güncellenir.</summary>
        private void RefreshStrip()
        {
            if (_bench == null) return;
            var live = _my.Engine.LiveAt(MyTeam, _clock).ToList();   // gösterim saatine göre: motor önde koştuğundan 75. dakikada "off 79'" görünmesin
            var pin = new HashSet<int>(); var xiPend = WithPending(live, PendingMine(false), pin);   // onayladığım ama ekranda henüz olmamış değişiklikler hemen: giren ilk 11'de (mavi çerçeve), yedeklerden düşer
            var shown = _showSubs
                ? live.Where(p => !p.OnPitch && !p.Used && !pin.Contains(p.PlayerId)).OrderBy(p => Lineup.Order(p.Slot)).Concat(live.Where(p => !p.OnPitch && p.Used && !SentOff(p)).OrderBy(p => p.Rec.OffSecond)).ToList()
                : xiPend.Concat(live.Where(SentOff)).OrderBy(p => Lineup.Order(p.Slot)).ToList();   // atılan oyuncu ilk 11'de kalır (yedekler görünümüne geçmez)
            string sig = (_showSubs ? "S:" : "X:") + string.Join(",", shown.Select(p => $"{p.PlayerId}:{p.Slot}:{(p.Used ? 1 : 0)}{(SentOff(p) ? "R" : "")}{(pin.Contains(p.PlayerId) ? "+" : "")}"));
            if (sig != _stripSig)
            {
                _stripSig = sig; RefreshBarLabels(); _bench.Clear(); _stripCards.Clear();
                _subsTab?.EnableInClassList("on", _showSubs); if (_subsTab != null) _subsTab.text = _showSubs ? "X\nI" : "S\nU\nB\nS";
                foreach (var lp in shown)
                {
                    var p = World.GetPlayer(lp.PlayerId); if (p == null) continue;
                    bool xi = lp.OnPitch || SentOff(lp);   // sahada ya da atılmış: ilk 11 kartı (yer kodu, puan rozeti, ruh hali yüzü)
                    string pos = xi ? lp.Slot : lp.Used ? $"{(lp.Rec.Injury != null ? "injured" : "off")} {lp.Rec.OffSecond / 60 + 1}'" : PositionFormat.Fm(p.Position, System.Array.Empty<Position>());
                    var card = StripCard(p, pos, xi, lp.Used, false); if (pin.Contains(lp.PlayerId)) card.AddToClassList("mp-draft-in");   // girmesi bekleniyor
                    if (lp.Used && !xi) card.Q<Label>(className: "mp-xrating").text = pos;   // oyundan çıkan: rozette dakika
                    var slot = new VisualElement(); slot.AddToClassList("mp-xslot"); slot.Add(card); _bench.Add(slot);   // her kart şeridin 1/11'i: yedekler ve 10 kişi kalan XI de 11'li XI kartlarıyla aynı boyda (sağda boşluk kalabilir)
                }
                if (shown.Count == 0) { var none = new Label(_showSubs ? "No substitutes left." : ""); none.AddToClassList("muted"); _bench.Add(none); }
            }
            foreach (var lp in shown)
            {
                if (!_stripCards.TryGetValue(lp.PlayerId, out var c)) continue;
                bool inXi = lp.OnPitch || SentOff(lp);
                if (inXi)
                {
                    double rating = _finished ? lp.Rec.Rating : lp.Rec.RatingAt(_clock / Math.Max(1.0, _my.Engine.Report.TotalSeconds > 0 ? _my.Engine.Report.TotalSeconds : 5600));
                    if (pin.Contains(lp.PlayerId)) InBadge(c.rating);   // girmesi bekleniyor: puanı yok — mavi "IN"
                    else { c.rating.text = rating.ToString("0.0"); RatingStyle(c.rating, rating); }
                }
                double en = lp.OnPitch || lp.Used ? lp.Energy : World.GetPlayer(lp.PlayerId)?.Condition ?? 0;
                c.energy.style.width = new Length((float)Math.Max(0, Math.Min(100, en)), LengthUnit.Percent);
                c.energy.style.backgroundColor = en >= 70 ? AttrHigh : en >= 45 ? AttrMid : AttrLow; c.energy.tooltip = "Condition: " + SuperLig.Core.Sim.Fitness.ConditionText((int)Math.Round(en));   // yalnız söz: yüzde gizli rakamdır
                ApplyCardMarks(lp, c.marks); if (inXi) ApplyFace(lp, c.marks.parent, 20f);
            }
        }

        /// <summary>Şerit kartı: diziliş panelindeki kartın büyüğü, yan yana — renkli başlıkta numara · yer kodu (mevki grubunun rengi), ad (oyuna sonradan girdiyse solunda giriş / çıkış oku), canlı puan rozeti (yedekte mevki / çıkış dakikası), sağ üstte gol ve kart işareti, altta enerji çizgisi. Tıklayınca oyuncu sayfası.</summary>
        private VisualElement StripCard(Player p, string slot, bool onPitch, bool used, bool red)
        {
            bool kits = Kits.Available;   // forma: kartın üstünde (maçta giyilen; şerit boyu değişmez — kart kısalır, USS .mp-xcard.with-kit)
            var card = new VisualElement(); card.AddToClassList("tac-card"); card.AddToClassList("mp-xcard"); card.AddToClassList(onPitch ? SquadPage.SlotGroupClass(slot) : GroupClass(p.Position)); if (used && !onPitch) card.AddToClassList("off");   // yalnız oyundan çıkan soluk (Used = oynamış: ilk 11 için de true — eskiden bütün 11 %50 saydamdı, rozetin siyah yazısı yeşile karışıyordu)
            var head = new VisualElement(); head.AddToClassList("tac-card-head"); head.AddToClassList("mp-xcard-head");
            var code = new Label(kits ? (onPitch ? slot : PosCode(p.Position)) : $"{(Num(p) > 0 ? Num(p) + " · " : "")}{(onPitch ? slot : PosCode(p.Position))}"); code.AddToClassList("tac-card-code"); code.AddToClassList("mp-xcard-code"); head.Add(code); IjcTag(head, p); card.Add(head);   // formalıysa numara formada
            var name = new Label(Short(p.Name)); name.AddToClassList("tac-card-name"); name.AddToClassList("mp-xcard-name"); card.Add(name);
            var rt = new Label(onPitch || used ? "6.7" : slot); rt.AddToClassList("mp-frating"); rt.AddToClassList("mp-xrating"); if (!onPitch && !used) rt.AddToClassList("sub"); if (red) rt.style.color = AttrLow; card.Add(rt);
            var mk = new VisualElement { pickingMode = PickingMode.Ignore }; mk.AddToClassList("mp-fmarks"); mk.AddToClassList("mp-xmarks"); card.Add(mk);   // gol (top) ve asist (krampon) simgeleri
            var cm = new VisualElement { pickingMode = PickingMode.Ignore }; cm.AddToClassList("mp-cardmark"); card.Add(cm);   // sarı / kırmızı kart dikdörtgeni
            var sm = MatchIcons.SubArrows(16f); sm.AddToClassList("mp-submark"); card.Add(sm);   // oyuna sonradan girdi: ad satırının solunda giriş / çıkış oku, 16 px (ApplyCardMarks açar)
            card.Add(InjuryMark());   // sakatlık işareti (sağ altta, ruh hali yüzünün karşısında; ApplyCardMarks açar)
            if (onPitch) { var fc = new VisualElement(); fc.AddToClassList("mp-fface"); card.Add(fc); }   // ruh hali yüzü (yalnız sahadakilerde)
            var track = new VisualElement(); track.AddToClassList("mp-xtrack"); var en = new VisualElement(); en.AddToClassList("mp-xenergy"); track.Add(en); card.Add(track);   // kondisyon çubuğu: sabit 56 px ray, dolgu yüzde
            if (kits) { card.style.marginTop = StripKit - StripKitOverlap; Kits.OnCard(card, Kits.Shirt(World, MyClub, MyTeam == 1, StripKit, Num(p)), StripKit, StripKitOverlap); }   // en son: üst şeridin üstünde
            card.tooltip = p.Name; var pp = p; card.RegisterCallback<ClickEvent>(_ => OpenPlayer(pp)); PlayerMenu.AttachArea(card, pp);
            _stripCards[p.Id] = (rt, en, mk);
            return card;
        }

        private static string PosCode(Position p) => p switch
        {
            Position.GK => "GK", Position.RB => "DR", Position.LB => "DL", Position.CB => "DC", Position.CDM => "DM", Position.CM => "MC", Position.CAM => "AMC",
            Position.RM => "MR", Position.LM => "ML", Position.RW => "AMR", Position.LW => "AML", _ => "ST",
        };
        // Yedek kartının rengi: ana mevkinin sahadaki doğal hattı (kanat RW/LW orta saha moru, ST forvet yeşili) — sahadaki kartla aynı renk
        private static string GroupClass(Position p) => Lineup.NaturalGroup(p) switch { PositionGroup.Goalkeeper => "gk", PositionGroup.Defender => "def", PositionGroup.Forward => "fwd", _ => "mid" };

        private VisualElement _shoutModal;
        /// <summary>SHOUTS penceresi (alt şerit): altı bağırış düğmesi, açıklama ve ipucu YOK (motorun bağlam değerlendirmesi MatchSim.ShoutFit yalnız uygulamada kullanılır; menajer anı kendi okur). Biri gönderilince (MatchShoutCommand,
        /// sonraki sahiplikte uygulanır) hepsi motorun kurasıyla 15–20 maç dakikası kapalıdır; pencerede durum satırı yoktur (karar: kalan süre de "on its way" da yazmaz — düğmeler kapalıdır); devre arası sayacı sıfırlar
        /// (devre arasında buradan da bağırılabilir; bağırılmadıysa ikinci yarıya çıkarken sorulur — HalfShoutPrompt).</summary>
        private void ShowShouts()
        {
            if (_finished || Spec) return;
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.style.width = 300;
            var t = new Label("SHOUTS"); t.AddToClassList("modal-title"); card.Add(t);
            var sub = new Label(""); sub.AddToClassList("mp-shout-sub"); card.Add(sub);
            var list = new VisualElement(); list.AddToClassList("mp-shout-list"); card.Add(list);
            var close = new Button(() => { _shoutModal = null; UIShell.Instance.CloseModal(); }) { text = "CLOSE" }; close.AddToClassList("tool-btn"); close.style.height = 32; close.style.marginTop = 6; card.Add(close);
            _shoutModal = card; RefreshShoutModal();
            UIShell.Instance.ShowModal(card);
        }

        /// <summary>Bağırış şu an yapılamaz mı: gönderilmiş bağırış henüz uygulanmadı (pending), bekleme sürüyor (left &gt; 0 — gösterim saatine göre; motor önde koşar, bağırış uygulandığı anda sayaç başlar),
        /// maç bitti ya da komut hakkı yok (CommandsLocked). Alt şeritteki SHOUTS düğmesi ve penceredeki düğmeler bu kuralla kapanır.</summary>
        private bool ShoutLocked(out bool pending, out double left)
        {
            pending = false; left = 0;
            if (_my == null) return true;
            foreach (var (seq, c) in Session.MatchCommandsIndexed(_my.Match)) if (c.Kind == 4 && c.ClubId == MyClub.Id && !_my.Applied.Contains(seq)) pending = true;
            left = _my.Engine.ShoutAvailableAt(MyTeam) - _clock;
            return pending || left > 0 || _finished || CommandsLocked || _soPause;   // atışlarda bağırış yok
        }

        /// <summary>Alt şeritteki SHOUTS: bağırılamayan dönemde kapalı ve belirgin soluk (karar: zaten gri olan düğmede fark görünmüyordu), bağırılabilirken turuncu çerçeve ve yazı.</summary>
        private void RefreshShoutsBtn()
        {
            if (_insBtn != null)
            {
                bool open = !_finished && !CommandsLocked && !_soPause;
                _insBtn.SetEnabled(open); _insBtn.EnableInClassList("ready", open);
                if (!Spec && _my?.Engine != null && MyClub != null)
                {
                    _insBtn.text = "INSTRUCTIONS";   // karar: düğmede saat / "DUE" yok — yalnız adı
                    _insBtn.tooltip = "Match instructions";
                }
            }   // atışlarda talimat yok
            if (_tacBtn != null && _soPause && _tacBtn.enabledSelf) _tacBtn.SetEnabled(false);   // atışlarda değişiklik / taktik yok
            if (_shoutsBtn == null) return;
            bool locked = ShoutLocked(out _, out _);
            _shoutsBtn.SetEnabled(!locked);
            _shoutsBtn.EnableInClassList("ready", !locked);
        }

        /// <summary>Pencerenin içeriği: kalan bekleme (yalnız kilitliyken) ve bağırış düğmeleri.</summary>
        private void RefreshShoutModal()
        {
            var card = _shoutModal; if (card == null) return;
            bool locked = ShoutLocked(out _, out _);
            var sub = card.Q<Label>(className: "mp-shout-sub");
            sub.text = ""; sub.style.display = DisplayStyle.None;   // karar: pencerede durum yazısı yok (kalan süre, "on its way" yazmaz) — bağırılamayan dönemde düğmeler kapalıdır, o kadar
            var list = card.Q<VisualElement>(className: "mp-shout-list"); list.Clear();
            for (int i = 0; i < Shouts.Count; i++)
            {
                var sh = (Shout)i;
                var row = new VisualElement(); row.AddToClassList("mp-shout-row");
                var b = new Button(() => SendShout(sh)) { text = Shouts.Label(sh).ToUpperInvariant() }; b.AddToClassList("tool-btn"); b.AddToClassList("mp-shout-btn"); b.SetEnabled(!locked); row.Add(b);   // ipucu yok (karar: menajer anı kendi okur)
                list.Add(row);
            }
        }

        private void SendShout(Shout sh)
        {
            if (_finished) return;
            if (CommandsLocked) { UIShell.Instance.Toast(LockedMessage); return; }
            var e = _my.Engine;
            var r = Boot.Send(new MatchShoutCommand { MatchKey = _my.Match.Key, Chain = StampChain(e), Shout = (int)sh });
            if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
            ApplyNewCommands(_my); _shoutModal = null; UIShell.Instance.CloseModal(); UIShell.Instance.Toast($"{Shouts.Label(sh)} — from the next break in play"); RefreshShoutsBtn();
        }

        private bool _htAsked;   // devre arası bağırışı soruldu ve yanıtlandı: ▶ bir daha sormaz
        /// <summary>DEVRE ARASI BAĞIRIŞI (karar): menajer ikinci yarıya çıkarken — devre arasında ▶'a bastığı anda, değişikliklerinden sonra en son — altı bağırış ve NO SHOUT sorulur. Seçilen bağırış
        /// devre arasının sahipliğiyle gönderilir (StampChain): ikinci yarı başlamadan uygulanır, etkisi ve beklemesi oyun içi bağırışla aynıdır (MatchSim.ApplyShout — ikinci yarının ilk 15–20 dakikası SHOUTS kapalı).
        /// NO SHOUT'ta bağırış yoktur, SHOUTS ikinci yarının başından açıktır. Sorulmaz: devre arasında SHOUTS'tan zaten bağırıldıysa, komut hakkı yoksa (maçtan çıkıldı / yönetim yapay zekâda) ve seyirde.
        /// Pencere seçim yapılmadan kapanırsa (Esc, dışına tıklama) devre arası sürer; ▶ yeniden sorar. Dönen değer: pencere açıldı — ikinci yarı seçimi bekliyor.</summary>
        private bool HalfShoutPrompt()
        {
            if (_htAsked || _halfResumed || _finished || Spec || _my == null) return false;
            if (ShoutLocked(out _, out _)) return false;
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.style.width = 300;
            var t = new Label("HALF-TIME SHOUT"); t.AddToClassList("modal-title"); card.Add(t);
            var list = new VisualElement(); list.AddToClassList("mp-shout-list"); card.Add(list);
            for (int i = 0; i < Shouts.Count; i++)
            {
                var sh = (Shout)i;
                var row = new VisualElement(); row.AddToClassList("mp-shout-row");
                var b = new Button(() => HalfShoutPick(sh)) { text = Shouts.Label(sh).ToUpperInvariant() }; b.AddToClassList("tool-btn"); b.AddToClassList("mp-shout-btn"); row.Add(b);
                list.Add(row);
            }
            var none = new Button(() => HalfShoutPick(null)) { text = "NO SHOUT" }; none.AddToClassList("tool-btn"); none.style.height = 32; none.style.marginTop = 6; card.Add(none);
            _shoutModal = null; UIShell.Instance.ShowModal(card);
            return true;
        }

        /// <summary>Devre arası penceresinde seçim: bağırış gönderilir (yoksa geçilir) ve ikinci yarı başlar. Gönderilemezse devre arası sürer (▶ yeniden sorar).</summary>
        private void HalfShoutPick(Shout? sh)
        {
            UIShell.Instance.CloseModal();
            if (_finished || _my == null || _halfResumed || !AtHalfTime) return;
            if (sh.HasValue && !CommandsLocked)
            {
                var r = Boot.Send(new MatchShoutCommand { MatchKey = _my.Match.Key, Chain = StampChain(_my.Engine), Shout = (int)sh.Value });
                if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
                ApplyNewCommands(_my); RefreshShoutsBtn();
            }
            _htAsked = true;
            TogglePause();   // ikinci yarı başlar
        }

        private string _scoresSig;
        /// <summary>Günün maçları (kilit adım) — kendi maçım ilk satırda, sonra diğerleri: amblem, ad, skor; altında maçın olayları zaman sırasıyla (MatchSim.ScoreItems — LATEST SCORES sayfasıyla aynı liste ve aynı yazı):
        /// gol "Saka 34'", penaltı golü "(P)", kaçan penaltı "(missed P)" (soluk), kırmızı kart gören kırmızı, sakatlanıp çıkan turuncu "(inj)". Kendi maçımınkiler de burada görülür. Değişmediyse yeniden çizilmez.</summary>
        /// <summary>Bir maçın bu ekranda GÖRÜNEN golleri (skor şeridi ve canlı puan tablosu aynı kuralı kullanır): olayın maç saniyesi ≤ gösterim saati — her menajer kendi ekranının dakikasına göre görür; öteki motorlar
        /// o saate kadar koşmuştur (yapay zekâ maçları önden, insan maçları kilit adımda o menajerin bildirdiği yere kadar — ötesi henüz hesaplanmamıştır, görünmez). Benim maçım bitince bitmiş öteki maçların son skoru
        /// (uzatması uzun süren maçın son golü gösterim saatinin ötesinde kalıyordu).</summary>
        private List<MatchEvent> ShownGoals(Runner r)
        {
            double upTo = RevealTime(r);
            return r.Engine.Report.Events.Where(e => e.At <= upTo && e.IsGoal).ToList();
        }

        private int _lsLeader = int.MinValue; private DateTime _lsLeaderDay;
        /// <summary>Günün Premier League maçlarına lider çıkan kulüp (o günün maçları sayılmadan; gün başına bir kez hesaplanır) — LATEST SCORES sırası için.</summary>
        private int ScoresLeader()
        {
            var day = _runners.Select(x => x.Match).FirstOrDefault(m => m.Competition == CompetitionKind.SuperLig)?.Date.Date ?? World.Calendar.Today.Date;
            if (_lsLeader == int.MinValue || _lsLeaderDay != day) { _lsLeader = LatestScoresPage.LeaderBefore(World, day); _lsLeaderDay = day; }
            return _lsLeader;
        }
        private void RefreshScores()
        {
            if (_scores == null) return;
            var sb = new System.Text.StringBuilder();
            var rows = new List<(Runner r, int hg, int ag, List<ScoreItem> goals)>();
            int leader = ScoresLeader();
            foreach (var r in _runners.OrderByDescending(x => x == _my).ThenByDescending(x => x.Mine).ThenBy(x => LatestScoresPage.ListRank(World, x.Match, leader)))   // kendi maçım (seyirde: izlenen maç, sonra kendi maçım) üstte; sonra insan menajerlerin maçları (her yarışmada), Premier League'de ardından maça lider çıkanın maçı (LATEST SCORES sayfasıyla aynı sıra)
            {
                var goals = r.Engine.ScoreItems(RevealTime(r));   // goller (penaltı ayrı), kaçan penaltılar, kırmızı kartlar, sakatlanıp çıkanlar — gösterim saatine kadar (ShownGoals ile aynı sınır: skor da buradan)
                int hg = goals.Count(g => g.IsGoal && g.Team == 0), ag = goals.Count(g => g.IsGoal && g.Team == 1);
                rows.Add((r, hg, ag, goals)); sb.Append(r.Match.Key).Append(hg).Append(ag).Append(goals.Count);
            }
            string sig = sb.ToString(); if (sig == _scoresSig) return; _scoresSig = sig;
            _scores.Clear();
            foreach (var (r, hg, ag, goals) in rows)
            {
                var hc = World.GetClub(r.Match.HomeClubId); var ac = World.GetClub(r.Match.AwayClubId);
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("mp-score-row");
                var clogo = CompLogos.Icon(r.Match.Competition, 16);   // yarışma: logosu (beyaz), logosuzda kısaltma (CH, FR)
                if (clogo != null) { var cbox = new VisualElement(); cbox.AddToClassList("mp-score-comp"); cbox.AddToClassList("logo"); cbox.Add(clogo); row.Add(cbox); }
                else { var comp = new Label(ShortComp(r.Match.Competition)); comp.AddToClassList("mp-score-comp"); row.Add(comp); }
                var h = new Label(ClubLabel(hc)); h.AddToClassList("mp-score-team"); h.EnableInClassList("human", hc?.IsHuman == true); h.style.unityTextAlign = TextAnchor.MiddleRight; row.Add(h);   // insan kulübü mor (diğer tablolar gibi)
                var hb = ClubLogos.Badge(hc, 18); hb.style.marginLeft = 4; hb.style.marginRight = 4; hb.style.flexShrink = 0; row.Add(hb);
                var sc = new Label($"{hg} : {ag}"); sc.AddToClassList("mp-score-val"); row.Add(sc);
                var ab = ClubLogos.Badge(ac, 18); ab.style.marginLeft = 4; ab.style.marginRight = 4; ab.style.flexShrink = 0; row.Add(ab);
                var a = new Label(ClubLabel(ac)); a.AddToClassList("mp-score-team"); a.EnableInClassList("human", ac?.IsHuman == true); row.Add(a);
                _scores.Add(row);
                if (goals.Count > 0)
                {
                    // golcüler takım adının altında ALT ALTA (ev sağa dayalı, deplasman sola dayalı); ortadaki boşluk skor sütunu kadar (amblemler + skor) — adlar takım adlarının hizasında
                    var gl = new VisualElement(); gl.AddToClassList("row"); gl.AddToClassList("mp-score-goals");
                    VisualElement ScorerCol(int team, TextAnchor align)
                    {
                        var c = new VisualElement(); c.AddToClassList("mp-score-col");
                        foreach (var g in goals.Where(g => g.Team == team))
                        {
                            var l = new Label($"{Sur(g.PlayerId)} {g.Minute}'{g.Suffix}"); l.AddToClassList("mp-score-scorers"); l.style.unityTextAlign = align;
                            if (g.Kind == ScoreItemKind.RedCard) l.AddToClassList("red"); else if (g.Kind == ScoreItemKind.InjuredOff) l.AddToClassList("inj"); else if (g.Kind == ScoreItemKind.PenaltyMissed) l.AddToClassList("miss");
                            c.Add(l);
                        }
                        return c;
                    }
                    gl.Add(ScorerCol(0, TextAnchor.MiddleRight));
                    var mid = new VisualElement(); mid.style.width = 104; mid.style.flexShrink = 0; gl.Add(mid);   // 18 px amblem + 4+4 kenar ×2 + 52 px skor
                    gl.Add(ScorerCol(1, TextAnchor.MiddleLeft));
                    _scores.Add(gl);
                }
            }
            if (_scores.childCount == 0) _scores.Add(Muted("No matches today."));
        }

        private string Sur(int id) { var p = World.GetPlayer(id); if (p == null) return "?"; int i = p.Name.LastIndexOf(' '); return i < 0 ? p.Name : p.Name.Substring(i + 1); }
        /// <summary>Oyuncu kartının gol ve asist işaretleri (diziliş paneli ve alt şerit): gol başına çizili top, asist başına krampon (MatchIcons, Painter2D — yazı tipinde ⚽ yoktu), en çok üçer. Kart ayrı bir dikdörtgen öğedir (USS .mp-cardmark: sarı / kırmızı, diziliş kartında 11×15, şeritte 14×20 px — zengin metin ▮ glifi 18 px'te bile küçücük kalıyordu).</summary>
        private int GoalsShown(LivePlayer lp) => _finished ? lp.Rec.Goals : _goalsShown.TryGetValue(lp.PlayerId, out var g) ? g : 0;
        private int AssistsShown(LivePlayer lp) => _finished ? lp.Rec.Assists : _assistsShown.TryGetValue(lp.PlayerId, out var a) ? a : 0;
        /// <summary>Kart öğesi ile gol / asist simgeleri ad satırının sağına biner: adın sağ iç boşluğu simgelerin eni kadar (simge başına 11 / 14 px, kart 15 px) — ad kısalır, işaret adın üstüne binmez. Kart gösterim saatine göre: sarı olay yorum şeridinde görününce, kırmızı oyuncu ekranda sahadan çıkınca (SentOff).</summary>
        private float MarkPad(LivePlayer lp, bool card, float icon) => 3 + (icon + 1) * (Math.Min(3, GoalsShown(lp)) + Math.Min(3, AssistsShown(lp))) + (card ? 15 : 0);
        /// <summary>Oyuncu gösterim saatinde atılmış mı: motor kaydında kırmızı kart var ve oyuncu ekranda sahadan çıkmış (motor önde koştuğundan kırmızı kart ekranda görünmeden işaret gelmez).</summary>
        private static bool SentOff(LivePlayer lp) => lp.Rec.Red && lp.Used && !lp.OnPitch;
        /// <summary>Kartın gol işaretlerini, kart öğesini (sarı / kırmızı), oyuna giriş okunu (diziliş paneli) ve ad boşluğunu günceller (diziliş paneli ve alt şerit).</summary>
        private void ApplyCardMarks(LivePlayer lp, VisualElement marks)
        {
            var par = marks.parent; if (par == null) return;
            bool red = SentOff(lp), yel = !red && _dotYellow.Contains(lp.PlayerId);
            bool strip = marks.ClassListContains("mp-xmarks"); float icon = strip ? 13f : 10f;   // alt şerit kartında 13 px, diziliş panelinde 10 px
            int g = Math.Min(3, GoalsShown(lp)), a = Math.Min(3, AssistsShown(lp));
            int sig = g * 10 + a + (red || yel ? 100 : 0);
            if (!(marks.userData is int old) || old != sig)
            {   // simgeler yalnız sayı değişince yeniden kurulur: gol başına top, asist başına krampon (en çok üçer); kart öğesi varsa onun solunda
                marks.userData = sig; marks.Clear();
                for (int i = 0; i < g; i++) marks.Add(MatchIcons.Ball(icon));
                for (int i = 0; i < a; i++) marks.Add(MatchIcons.Boot(icon));
                marks.style.right = (strip ? 4 : 2) + (red || yel ? (strip ? 16 : 13) : 0);
            }
            var cm = par.Q<VisualElement>(className: "mp-cardmark"); if (cm != null) { cm.EnableInClassList("yel", yel); cm.EnableInClassList("red", red); }
            // sakatlık işareti: bu maçta sakatlanan oyuncunun kartında turuncu artı (sahadaki adın önündeki "+" ile aynı renk, aynı an — olay ekranda görününce); orta / ağır sakatlıkla çıkanınki kırmızı
            var im = par.Q<VisualElement>(className: "mp-injmark");
            if (im != null) { bool inj = _dotInjured.Contains(lp.PlayerId); im.EnableInClassList("on", inj); im.EnableInClassList("out", inj && !lp.OnPitch && lp.Rec.Injury != null && lp.Rec.Injury.Value > InjurySeverity.Light); }
            var sm = par.Q<VisualElement>(className: "mp-submark"); bool sub = sm != null && _subIn.ContainsKey(lp.PlayerId);
            if (sm != null) sm.style.display = sub ? DisplayStyle.Flex : DisplayStyle.None;   // oyuna sonradan giren: giriş / çıkış oku (maç boyunca)
            var nmL = par.Q<Label>(className: "tac-card-name"); if (nmL != null) { nmL.style.paddingRight = MarkPad(lp, red || yel, icon); if (sm != null) nmL.style.paddingLeft = sub ? (strip ? 22 : 15) : (strip ? 4 : 2); }
        }
        /// <summary>Maça iğneyle (enjeksiyonla) çıkanlar: kurulumda maçın iki kadrosunda (ilk 11 + yedekler) maç öncesinden sakat olanlar — sakat oyuncu kadroya yalnız enjeksiyon hakkıyla
        /// girebilir (Lineup sorunları, Injuries.InjectionFor). Maç içi sakatlık burada sayılmaz (motorda; gün sonunda yazılır) — kurulumda bir kez alınır, gün sonundan sonra da değişmez.</summary>
        private readonly HashSet<int> _ijc = new HashSet<int>();
        private void NoteInjections()
        {
            _ijc.Clear(); if (_my == null) return;
            for (int t = 0; t < 2; t++) foreach (var lp in _my.Engine.Live(t)) if (World.GetPlayer(lp.PlayerId)?.Injury != null) _ijc.Add(lp.PlayerId);
        }
        /// <summary>İğneyle maça çıkan oyuncunun kartında üst şeridin sağında beyaz çerçeveli "Ijc" (alt şerit, diziliş paneli, maç içi taktik penceresi).</summary>
        private void IjcTag(VisualElement head, Player p)
        {
            if (p == null || !_ijc.Contains(p.Id)) return;
            var l = new Label("Ijc") { pickingMode = PickingMode.Ignore }; l.AddToClassList("mp-ijc"); head.Add(l);
        }

        /// <summary>Kartın sakatlık işareti (diziliş paneli ve alt şerit): turuncu artı — sahadaki adın önündeki "+" ile aynı renk, kutu yok (iki çubuk); görünürlüğü ve rengi ApplyCardMarks verir (USS .mp-injmark).</summary>
        private static VisualElement InjuryMark()
        {
            var im = new VisualElement { pickingMode = PickingMode.Ignore }; im.AddToClassList("mp-injmark");
            var h = new VisualElement(); h.AddToClassList("mp-inj-h"); im.Add(h);
            var v = new VisualElement(); v.AddToClassList("mp-inj-v"); im.Add(v);
            return im;
        }
        /// <summary>Kartın ruh hali yüzü (sol alt; MatchIcons.Face): durum gösterim saatine göre (LiveAt → MoodLog; motor önde koşar, gol görünmeden yüz gülmez); yalnız durum değişince yeniden çizilir (userData).</summary>
        private static void ApplyFace(LivePlayer lp, VisualElement card, float size)
        {
            var host = card?.Q<VisualElement>(className: "mp-fface"); if (host == null) return;
            if (host.userData == null)
            {   // üstüne gelince durumun adı ve açıklaması (çalışma zamanında ipucu balonu çıkmadığından kendi etiketimiz — UIShell.ShowHover); iki takımda da, diziliş panelinde ve alt şeritte
                host.pickingMode = PickingMode.Position;
                host.RegisterCallback<MouseEnterEvent>(_ => { if (host.userData is int m) UIShell.Instance?.ShowHover(host, MoodText(m)); });
                host.RegisterCallback<MouseLeaveEvent>(_ => UIShell.Instance?.HideHover());
                host.RegisterCallback<DetachFromPanelEvent>(_ => UIShell.Instance?.HideHover());   // kart yeniden kurulurken etiket asılı kalmasın
            }
            if (host.userData is int old && old == lp.Mood && host.childCount > 0) return;
            host.userData = lp.Mood; host.Clear(); host.Add(MatchIcons.Face(lp.Mood, size)); host.tooltip = $"{Shouts.MoodLabel(lp.Mood)} — {Shouts.MoodHint(lp.Mood)}";
        }
        private static string MoodText(int m) => $"<b>{Shouts.MoodLabel(m)}</b> — {Shouts.MoodHint(m)}";
        /// <summary>Sahadaki ad etiketi: sarı kart gördüyse ADI SARI yazılır (işaret yok — çubuk adın yanında okunmuyordu), sakatlandıysa önünde turuncu artı (+).</summary>
        private string DotText(int id) => (_dotInjured.Contains(id) ? "<color=#F08A3C><size=20><b>+</b></size></color> " : "") + (_dotYellow.Contains(id) ? "<color=#F2E63A>" + Sur(id) + "</color>" : Sur(id));
        private void DotName(int id) { if (_dots.TryGetValue(id, out var d)) { var nm = d.Q<Label>(className: "mp-dot-name"); if (nm != null) nm.text = DotText(id); d.EnableInClassList("booked", YelMark(id)); } }   // sarı kart: dairenin yanında kart (.mp-dot-yel) hemen görünür, YellowShow sn sonra kalkar

        /// <summary>Kulüp adı (skor satırı, puan tablosu): kısa ad varsa o; yoksa adı (kayıttan gelen boş kısa ad adı gizlemez).</summary>
        private static string ClubLabel(Club c) => c == null ? "?" : c.DisplayName;   // puan tablosu, son skorlar, maç sonu: kulübün adı (3 harfli kısa kod yalnız skor başlığında — StatHead)
        /// <summary>İstatistik başlığı: kısa ad; yoksa kulüp adının ilk üç harfi büyük (Girona FC → GIR).</summary>
        private static string StatHead(Club c) => c == null ? "?" : !string.IsNullOrWhiteSpace(c.ShortName) ? c.ShortName : new string(c.DisplayName.Where(char.IsLetter).Take(3).ToArray()).ToUpperInvariant();

        /// <summary>Gösterim saatine kadar olan olaylardan takım istatistikleri (motor bir sahiplik önde olabilir): şut, isabet, xG, dışarı/blok, büyük pozisyon, top, korner, faul, düello, kart, kontra.</summary>
        private (int shots, int on, double xg, int off, int big, int poss, int corners, int fouls, int duelsW, int duelsL, int yel, int red, int tackles, int intercepts, int passes, int passesOk, int saves, double rating, int counters) LiveStats(int team, double shotClock)
            => StatsFrom(_my.Engine.Report, team, _clock, _finished || _halfPause && Math.Abs(_clock - _my.Engine.Report.HalfTimeAt) < 0.01 ? _clock : Math.Floor(_clock / 300.0) * 300.0, _my.Engine.PassLog, shotClock);   // paslar her 5 dakikada bir, topa sahip olma ekrandaki saate göre; maç sonunda ve devre arasında tam değer

        /// <summary>Raporun gösterim saatine (clock) kadarki istatistikleri; topla oynama ve paslar qclock'a kadar. Pas kaydı (kare kaydı) yoksa — gün sonunda oynanan maç — paslar raporun sayılarından (yalnız maç sonunda).
        /// Kurtarış = rakibin kurtarılan şutu (isabetli şut − gol); ortalama puan = o ana kadar oyuna girmiş oyuncuların canlı puanlarının ortalaması (formasyon kartlarındaki puan — RatingAt; maç sonunda son puan).</summary>
        private static (int shots, int on, double xg, int off, int big, int poss, int corners, int fouls, int duelsW, int duelsL, int yel, int red, int tackles, int intercepts, int passes, int passesOk, int saves, double rating, int counters) StatsFrom(MatchReport rep, int team, double _clock, double qclock, List<(float t, byte team, bool ok)> passLog, double shotClock)
        {
            int shots = 0, on = 0, off = 0, big = 0, corners = 0, fouls = 0, dw = 0, dl = 0, yel = 0, red = 0, tk = 0, ic = 0, pa = 0, pok = 0, sv = 0, cn = 0; double xg = 0;
            if (passLog != null && passLog.Count > 0) { foreach (var pl in passLog) { if (pl.t > qclock) break; if (pl.team != team) continue; if (pl.ok) pok++; else pa++; } }   // paslar: 5 dakikalık adımla gösterim saatine kadar (motor önde koşar)
            else if (qclock >= rep.TotalSeconds - 0.01) { pa = rep.Stats[team].Passes; pok = rep.Stats[team].PassesOk; }
            foreach (var e in rep.Events)
            {
                if (e.At > _clock) break;
                switch (e.Type)
                {
                    case MatchEventType.Chance: case MatchEventType.Goal:
                        if (!e.IsShotVisible(shotClock)) break;
                        if (e.Team != team) { if (e.Type == MatchEventType.Chance && e.Outcome == ShotOutcome.Saved) sv++; break; }   // rakibin kurtarılan şutu: bizim kurtarışımız
                        shots++; xg += e.Xg; if (e.Xg >= 0.2) big++;
                        if (e.Type == MatchEventType.Goal || e.Outcome == ShotOutcome.Saved) on++; else off++;
                        break;
                    case MatchEventType.Corner: if (e.Team == team) corners++; break;
                    case MatchEventType.Counter: if (e.Team == team) cn++; break;   // sayılan kontra (motorun Counter olayı — son üçlüğe hızlı ve eksik yakalayarak varış)
                    case MatchEventType.Foul: if (e.Team == team) fouls++; break;
                    case MatchEventType.YellowCard: if (e.Team == team) yel++; break;
                    case MatchEventType.RedCard: if (e.Team == team) red++; break;
                    case MatchEventType.Step: case MatchEventType.LongBall: case MatchEventType.Tackle: case MatchEventType.Interception:
                        if (e.Team == team) { if (e.Success) dw++; else dl++; } else { if (e.Success) dl++; else dw++; }
                        if (e.Type == MatchEventType.Tackle && !e.Success && e.Team != team) tk++;        // savunan (e.Team'in rakibi) topu aldı
                        if (e.Type == MatchEventType.Interception && e.Team != team) ic++;
                        break;
                }
            }
            int poss = rep.PossessionAt(_clock).Percent(team);
            double prog = _clock / Math.Max(1.0, rep.TotalSeconds > 0 ? rep.TotalSeconds : 5600), rsum = 0; int rn = 0;
            foreach (var r in rep.Players) { if (r.Team != team || !r.Played || r.OnSecond > _clock) continue; rsum += r.RatingAt(prog); rn++; }
            return (shots, on, xg, off, big, poss, corners, fouls, dw, dl, yel, red, tk, ic, pa, pok, sv, rn == 0 ? 0 : rsum / rn, cn);
        }

        private string _statsSig;
        private void RefreshStats()
        {
            if (_stats == null) return;
            double shotClock = VisibleShotTime(_clock);
            var a = LiveStats(0, shotClock); var b = LiveStats(1, shotClock);
            string sig = $"{a}{b}"; if (sig == _statsSig) return; _statsSig = sig;
            _stats.Clear();
            FillStatBars(_stats, a, b, false);
        }

        /// <summary>FM düzeni istatistik çubukları (maç içi MATCH STATS ve maç sonu penceresi aynı): üstte kısa kulüp adları, her satırda ad ortada üstte, iki yanda değerler, arada iki renkli çubuk
        /// (kulüp renkleri; değerlerle orantılı, toplam en sabit, hiçbir çubuk %6'dan kısa değil). full: maç sonu — Goals, Counter-attacks, Passes, Pass Completion ve Interceptions satırları da.</summary>
        private void FillStatBars(VisualElement host, (int shots, int on, double xg, int off, int big, int poss, int corners, int fouls, int duelsW, int duelsL, int yel, int red, int tackles, int intercepts, int passes, int passesOk, int saves, double rating, int counters) a,
            (int shots, int on, double xg, int off, int big, int poss, int corners, int fouls, int duelsW, int duelsL, int yel, int red, int tackles, int intercepts, int passes, int passesOk, int saves, double rating, int counters) b, bool full)
            => FillStatBarsFor(host, a, b, full, HomeClub, AwayClub, _my.Engine.Report.HomeGoals, _my.Engine.Report.AwayGoals);
        private static void FillStatBarsFor(VisualElement host, (int shots, int on, double xg, int off, int big, int poss, int corners, int fouls, int duelsW, int duelsL, int yel, int red, int tackles, int intercepts, int passes, int passesOk, int saves, double rating, int counters) a,
            (int shots, int on, double xg, int off, int big, int poss, int corners, int fouls, int duelsW, int duelsL, int yel, int red, int tackles, int intercepts, int passes, int passesOk, int saves, double rating, int counters) b, bool full, Club HomeClub, Club AwayClub, int homeGoals, int awayGoals)
        {
            var (cl, cr) = TeamBarColorsFor(HomeClub, AwayClub);
            // FM düzeni: ad ortada üstte, altında iki yanda değerler ve arada iki renkli çubuk. Maç içinde 11 satır (şut, isabet, kurtarış, xG, net pozisyon, top, korner, faul, kazanılan müdahale, kart, ortalama puan); maç sonu penceresinde tam liste.
            var head = new VisualElement(); head.AddToClassList("row"); head.AddToClassList("mp-sbar-head");
            var hl = new Label(StatHead(HomeClub)); hl.AddToClassList("mp-sbar-team"); hl.style.color = cl; head.Add(hl);   // kısa ad yoksa kulüp adının ilk üç harfi (Girona FC → GIR)
            var hr = new Label(StatHead(AwayClub)); hr.AddToClassList("mp-sbar-team"); hr.style.color = cr; hr.style.unityTextAlign = TextAnchor.MiddleRight; head.Add(hr);
            host.Add(head);
            void Row(string name, string l, string r, double lv, double rv, bool available = true)
            {
                var row = new VisualElement(); row.AddToClassList("mp-sbar-row");
                var nl = new Label(name) { tooltip = name }; nl.AddToClassList("mp-sbar-name"); row.Add(nl);
                var line = new VisualElement(); line.AddToClassList("row"); line.AddToClassList("mp-sbar-line");
                var ll = new Label(l); ll.AddToClassList("mp-sbar-val"); line.Add(ll);
                var track = new VisualElement(); track.AddToClassList("row"); track.AddToClassList("mp-sbar-track");
                double tot = Math.Max(1e-6, lv + rv); float lp = (float)(lv + rv <= 0 ? 50 : Math.Max(6, Math.Min(94, 100 * lv / tot)));   // ikisi de sıfırsa yarı yarıya; hiçbir çubuk 6%'dan kısa olmaz (görünür kalır)
                var bl = new VisualElement(); bl.AddToClassList("mp-sbar-l"); bl.style.width = new Length(lp, LengthUnit.Percent); bl.style.backgroundColor = cl; track.Add(bl);
                var br = new VisualElement(); br.AddToClassList("mp-sbar-r"); br.style.width = new Length(100 - lp, LengthUnit.Percent); br.style.backgroundColor = cr; track.Add(br);
                if (!available) track.style.visibility = Visibility.Hidden;
                line.Add(track);
                var rl = new Label(r); rl.AddToClassList("mp-sbar-val"); rl.style.unityTextAlign = TextAnchor.MiddleRight; line.Add(rl);
                row.Add(line); host.Add(row);
            }
            if (full) Row("Goals", homeGoals.ToString(), awayGoals.ToString(), homeGoals, awayGoals);
            Row("Shots", a.shots.ToString(), b.shots.ToString(), a.shots, b.shots);
            Row("Shots On Target", a.on.ToString(), b.on.ToString(), a.on, b.on);
            Row("Saves", a.saves.ToString(), b.saves.ToString(), a.saves, b.saves);
            Row("xG", a.xg.ToString("0.00"), b.xg.ToString("0.00"), a.xg, b.xg);
            Row("Clear Cut Chances", a.big.ToString(), b.big.ToString(), a.big, b.big);
            if (full && a.counters >= 0 && b.counters >= 0) Row("Counter-attacks", a.counters.ToString(), b.counters.ToString(), a.counters, b.counters);   // maç sonu penceresinde; kayıtlı maç özetinde yok (−1)
            if (a.poss < 0 || b.poss < 0) Row("Possession", "—", "—", 0, 0, false);
            else Row("Possession", $"{a.poss}%", $"{b.poss}%", a.poss, b.poss);
            if (full) Row("Passes", a.passes.ToString(), b.passes.ToString(), a.passes, b.passes);
            if (full) Row("Pass Completion", $"{(a.passes > 0 ? 100 * a.passesOk / a.passes : 0)}%", $"{(b.passes > 0 ? 100 * b.passesOk / b.passes : 0)}%", a.passes > 0 ? 100.0 * a.passesOk / a.passes : 0, b.passes > 0 ? 100.0 * b.passesOk / b.passes : 0);   // yalnız yüzde; çubuklar yüzdeyle orantılı
            Row("Corners", a.corners.ToString(), b.corners.ToString(), a.corners, b.corners);
            Row("Fouls", a.fouls.ToString(), b.fouls.ToString(), a.fouls, b.fouls);
            Row("Tackles Won", a.tackles.ToString(), b.tackles.ToString(), a.tackles, b.tackles);   // maç içinde de (diziliş sahası gerekirse kısalır)
            if (full) Row("Interceptions", a.intercepts.ToString(), b.intercepts.ToString(), a.intercepts, b.intercepts);
            Row("Yellow / Red Cards", $"{a.yel} / {a.red}", $"{b.yel} / {b.red}", a.yel + 3 * a.red, b.yel + 3 * b.red);   // maç içinde de
            Row("Avg. Rating", a.rating.ToString("0.00"), b.rating.ToString("0.00"), a.rating, b.rating);   // çubuklar puanla orantılı
        }

        /// <summary>İstatistik çubuklarının, xG grafiğinin ve ısı haritasının takım renkleri: kulübün ana rengi — ana renk siyaha yakınsa (aydınlatılınca kimliksiz gri olurdu) ikinci rengi; çok koyu renk
        /// (lacivert zeminde kaybolur) aydınlatılır. Ev sahibinin rengi değişmez; deplasmanınki ona yakınsa (BarClose — gri / beyaz gibi gözle yakın çiftler de) öteki rengi, o da yakınsa tezat
        /// paletinden (BarPalette) ev sahibinin rengine en uzak renk: iki çubuk her maçta açıkça ayrışır.</summary>
        private (Color home, Color away) TeamBarColors() => TeamBarColorsFor(HomeClub, AwayClub);
        private const float BarApart = 40f;   // iki çubuk renginin en az algısal farkı (CIE Lab ΔE; yalnız arayüz)
        private static readonly Color[] BarPalette = { new Color(0.95f, 0.9f, 0.2f), new Color(0.25f, 0.85f, 0.9f), new Color(1f, 0.55f, 0.1f), new Color(0.95f, 0.35f, 0.75f), Color.white, new Color(0.45f, 0.9f, 0.5f) };   // tezat renkleri: sarı · camgöbeği · turuncu · pembe · beyaz · açık yeşil (yalnız arayüz)
        private static (Color home, Color away) TeamBarColorsFor(Club HomeClub, Club AwayClub)
        {
            Color Bright(Color c) { Color.RGBToHSV(c, out float h, out float sa, out float v); if (v < 0.45f) v = 0.75f; return Color.HSVToRGB(h, sa, v); }
            bool Dull(Color c) { Color.RGBToHSV(c, out float h, out float sa, out float v); return v < 0.45f && sa < 0.25f; }   // siyaha yakın: aydınlatılınca gri kalır
            Color[] Cands(Club club, Color fb)
            {
                var p = SetupFlow.ParseColor(club?.PrimaryColor, fb); var s = SetupFlow.ParseColor(club?.SecondaryColor, fb);
                return Dull(p) && !Dull(s) ? new[] { Bright(s), Bright(p) } : new[] { Bright(p), Bright(s) };
            }
            var hc = Cands(HomeClub, new Color(0.9f, 0.9f, 0.95f))[0];
            foreach (var ac in Cands(AwayClub, new Color(0.95f, 0.9f, 0.2f))) if (!BarClose(hc, ac)) return (hc, ac);
            Color best = BarPalette[0]; float bd = -1f;
            foreach (var c in BarPalette) { float d = LabGap(hc, c); if (d > bd) { bd = d; best = c; } }
            return (hc, best);
        }
        /// <summary>İki renk çubukta karışır mı: RGB farkları toplamı küçük (forma kuralının ölçüsü) ya da algısal fark küçük (gri / beyaz, açık mavi / beyaz gibi RGB'de uzak ama gözle yakın çiftler).</summary>
        private static bool BarClose(Color x, Color y) => KitDist(x, y) < KitApart || LabGap(x, y) < BarApart;
        private static float LabGap(Color x, Color y) => Vector3.Distance(Lab(x), Lab(y));
        /// <summary>sRGB → CIE Lab (D65): algısal renk farkı için (LabGap).</summary>
        private static Vector3 Lab(Color c)
        {
            float Lin(float u) => u <= 0.04045f ? u / 12.92f : Mathf.Pow((u + 0.055f) / 1.055f, 2.4f);
            float F(float t) => t > 0.008856f ? Mathf.Pow(t, 1f / 3f) : 7.787f * t + 16f / 116f;
            float r = Lin(c.r), g = Lin(c.g), b = Lin(c.b);
            float fx = F((0.4124f * r + 0.3576f * g + 0.1805f * b) / 0.95047f), fy = F(0.2126f * r + 0.7152f * g + 0.0722f * b), fz = F((0.0193f * r + 0.1192f * g + 0.9505f * b) / 1.08883f);
            return new Vector3(116f * fy - 16f, 500f * (fx - fy), 200f * (fy - fz));
        }

        // =====================================================================
        // xG grafiği: iki takımın birikimli xG'si zamana karşı (basamaklı), goller işaretli — MATCH STATS altındaki düğmeyle açılan pencere
        // =====================================================================
        // Motorun önden hesapladığı gol, ekranda top ağa girene kadar istatistiğe eklenmez.
        private double VisibleShotTime(double now)
        {
            if (_finished) return double.PositiveInfinity;
            foreach (var e in _my.Engine.Report.Events)
            {
                if (e.At > now) break;
                if (e.IsGoal && GoalShownAt(e) > now) return e.At - 0.0001;
            }
            return now;
        }

        private void ShowXgModal()
        {
            var r = _my.Engine.Report; var (cl, cr) = TeamBarColors();
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.style.width = 680;
            var title = new Label("SHOT QUALITY"); title.AddToClassList("modal-title"); card.Add(title);
            var legend = new VisualElement(); legend.AddToClassList("row"); legend.style.marginBottom = 8;
            void Leg(Color c, string name) { var chip = new VisualElement(); chip.style.width = 4; chip.style.height = 18; chip.style.backgroundColor = c; chip.style.marginRight = 6; legend.Add(chip); var l = new Label(name); l.style.fontSize = 14; l.style.marginRight = 18; l.style.color = new Color(0.9f, 0.9f, 0.93f); legend.Add(l); }
            Leg(cl, HomeClub?.DisplayName ?? "Home"); Leg(cr, AwayClub?.DisplayName ?? "Away");
            card.Add(legend);
            double now = _finished ? r.TotalSeconds : _clock; double total = r.TotalSeconds > 0 ? r.TotalSeconds : 5600; double half = r.HalfTimeAt > 0 ? r.HalfTimeAt : total / 2;
            var pts = new List<(double t, int team, double xg, bool goal)>();
            double shotClock = VisibleShotTime(now);
            foreach (var e in r.Events)
            {
                if (e.At > shotClock) break;
                if (e.IsShotVisible(shotClock)) pts.Add((Math.Min(total, e.At), e.Team, e.Xg, e.Type == MatchEventType.Goal));
            }
            double[] tot = { 0, 0 }; int[] goals = { 0, 0 }; foreach (var q in pts) { tot[q.team] += q.xg; if (q.goal) goals[q.team]++; }
            double ymax = Math.Max(0.5, Math.Ceiling(Math.Max(tot[0], tot[1]) * 2 + 0.5) / 2);   // en az 0,5; 0,5'lik adımlara yuvarlanır
            // modal-card çocuklarını ortalar (align-items: center): içeriği olmayan grafik kutusunun eni sıfıra iniyordu (eksen sağdan sola, 60 px'lik çizim) — kutu ve eksen satırı tam ene yayılır
            var chart = new VisualElement(); chart.style.height = 340; chart.style.marginBottom = 8; chart.style.alignSelf = Align.Stretch; chart.AddToClassList("mp-xg-chart");
            const float X0 = 44, Y0 = 10, XR = 14, YB = 26;   // çizim payları: solda y etiketleri, altta dakika etiketleri
            chart.generateVisualContent += ctx =>
            {
                var p = ctx.painter2D; var rc = ctx.visualElement.contentRect;
                if (rc.width < X0 + XR + 20 || rc.height < Y0 + YB + 20) return;
                float x0 = X0, y0 = Y0, x1 = rc.width - XR, y1 = rc.height - YB;
                float X(double t) => x0 + (float)(t / total) * (x1 - x0); float Y(double v) => y1 - (float)(v / ymax) * (y1 - y0);
                // eksenler ve yardımcı çizgiler
                p.strokeColor = new Color(1, 1, 1, 0.55f); p.lineWidth = 1.5f;
                p.BeginPath(); p.MoveTo(new Vector2(x0, y0)); p.LineTo(new Vector2(x0, y1)); p.LineTo(new Vector2(x1, y1)); p.Stroke();
                p.strokeColor = new Color(1, 1, 1, 0.22f); p.lineWidth = 1f;
                for (double v = 0.5; v < ymax + 1e-6; v += 0.5) { p.BeginPath(); p.MoveTo(new Vector2(x0, Y(v))); p.LineTo(new Vector2(x1, Y(v))); p.Stroke(); }
                p.BeginPath(); p.MoveTo(new Vector2(X(half), y0)); p.LineTo(new Vector2(X(half), y1)); p.Stroke();   // devre arası
                if (now < total) { p.strokeColor = new Color(1, 1, 1, 0.35f); p.BeginPath(); p.MoveTo(new Vector2(X(now), y0)); p.LineTo(new Vector2(X(now), y1)); p.Stroke(); }   // şimdi
                // basamaklı çizgiler
                for (int team = 0; team < 2; team++)
                {
                    p.strokeColor = team == 0 ? cl : cr; p.lineWidth = 3f; p.lineJoin = LineJoin.Round;
                    double acc = 0; p.BeginPath(); p.MoveTo(new Vector2(X(0), Y(0)));
                    foreach (var q in pts) { if (q.team != team) continue; p.LineTo(new Vector2(X(q.t), Y(acc))); acc += q.xg; p.LineTo(new Vector2(X(q.t), Y(acc))); }
                    p.LineTo(new Vector2(X(now), Y(acc))); p.Stroke();
                    // goller: içi dolu daire + halka
                    acc = 0;
                    foreach (var q in pts) { if (q.team != team) continue; acc += q.xg; if (!q.goal) continue; p.fillColor = team == 0 ? cl : cr; p.BeginPath(); p.Arc(new Vector2(X(q.t), Y(acc)), 6f, 0, 360); p.Fill(); p.strokeColor = Color.white; p.lineWidth = 2f; p.BeginPath(); p.Arc(new Vector2(X(q.t), Y(acc)), 8.5f, 0, 360); p.Stroke(); }
                }
            };
            // eksen yazıları (Painter2D yazı çizmez): grafik kutusunun içine mutlak konumlu etiketler; yerleri kutunun ölçüsü belli olunca hesaplanır
            var axisLabels = new List<(Label l, double t, double v)>();
            Label Axis(string txt, double t, double v) { var l = new Label(txt) { pickingMode = PickingMode.Ignore }; l.style.position = UnityEngine.UIElements.Position.Absolute; l.style.fontSize = 11; l.style.color = new Color(0.7f, 0.72f, 0.8f); l.style.marginLeft = 0; l.style.marginRight = 0; l.style.paddingLeft = 0; l.style.paddingRight = 0; chart.Add(l); axisLabels.Add((l, t, v)); return l; }
            Axis("0'", 0, -1); Axis("HT", half, -1); Axis(total > 95 * 60 ? $"{(int)Math.Round(total / 60)}'" : "90'", total, -1);
            for (double v = 0; v < ymax + 1e-6; v += 0.5) Axis(v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture), -1, v);
            chart.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                var rc = chart.contentRect; float x0 = X0, y0 = Y0, x1 = rc.width - XR, y1 = rc.height - YB;
                foreach (var (l, t, v) in axisLabels)
                {
                    if (v >= 0) { l.style.width = X0 - 8; l.style.unityTextAlign = TextAnchor.MiddleRight; l.style.left = 0; l.style.top = y1 - (float)(v / ymax) * (y1 - y0) - 8; }
                    else { float cx = x0 + (float)(t / total) * (x1 - x0); l.style.width = 36; l.style.unityTextAlign = TextAnchor.MiddleCenter; l.style.left = cx - 18; l.style.top = y1 + 6; }
                }
            });
            card.Add(chart);
            var yl = new Label("Cumulative xG by minute · vertical lines: half-time / now · circles: goals"); yl.style.fontSize = 11; yl.style.color = new Color(0.6f, 0.62f, 0.7f); yl.style.marginTop = 2; card.Add(yl);
            var foot = new VisualElement(); foot.AddToClassList("row"); foot.style.justifyContent = Justify.Center; foot.style.marginTop = 10;
            var g = new Label($"Goals  {goals[0]} - {goals[1]}"); g.style.fontSize = 18; g.style.unityFontStyleAndWeight = FontStyle.Bold; g.style.marginRight = 28; foot.Add(g);
            card.Add(foot);
            var actions = new VisualElement(); actions.AddToClassList("row"); actions.AddToClassList("modal-actions"); actions.style.marginTop = 12;
            var close = new Button(() => UIShell.Instance.CloseModal()) { text = "CLOSE" }; close.AddToClassList("tool-btn"); close.style.height = 32; actions.Add(close);
            card.Add(actions);
            UIShell.Instance.ShowModal(card);
        }

        // ---------- Isı haritası ----------
        private int _heatTeam = -1, _heatPlayer = -1, _heatPeriod;   // seçimler pencere kapanıp açılınca hatırlanır (takım: −1 = benimki; oyuncu −1 = bütün takım; dönem 0 şimdiye kadar · 1 ilk yarı · 2 ikinci yarı)
        /// <summary>Isı haritası penceresi (MATCH STATS'ın altındaki HEAT MAP; maç sürerken de açılır): seçilen takımın bütününün ya da bir oyuncusunun o ana kadarki yerleri — motor kareleri (0,5 sn) 2 m'lik hücrelere sayılır,
        /// 3×3 yumuşatma, karekök ölçek (seyrek bölgeler de görünsün), saydam → mavi → sarı → kırmızı renk; saha dokusunun üstünde yarı saydam katman (Texture2D, doğrusal süzme). İki takım da SAĞA hücum eder (motor çerçevesinde ev sahibi sağa; deplasman 180° çevrilir).
        /// Üstte takım düğmeleri, oyuncu listesi (bütün takım + sahaya çıkmış herkes, numara · ad) ve dönem (so far / 1st half / 2nd half); altta dakika ve hücre sayısı. Ekranın gördüğü ana kadar (motor önde koşar: ileriyi göstermez).</summary>
        private void ShowHeatModal()
        {
            var e = _my.Engine; var r = e.Report;
            if (_heatTeam < 0) _heatTeam = MyTeam;
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.style.width = 700;
            var title = new Label("HEAT MAP"); title.AddToClassList("modal-title"); card.Add(title);
            var (cl, cr) = TeamBarColors();
            // kontroller
            var ctl = new VisualElement(); ctl.AddToClassList("row"); ctl.style.alignItems = Align.Center; ctl.style.alignSelf = Align.Stretch; ctl.style.marginBottom = 8;
            var tHome = new Button { text = ClubLabel(HomeClub).ToUpperInvariant() }; tHome.AddToClassList("tool-btn"); tHome.style.marginLeft = 0; tHome.style.color = cl;
            var tAway = new Button { text = ClubLabel(AwayClub).ToUpperInvariant() }; tAway.AddToClassList("tool-btn"); tAway.style.color = cr;
            ctl.Add(tHome); ctl.Add(tAway);
            var sp = new VisualElement(); sp.style.flexGrow = 1; ctl.Add(sp);
            var playerDd = new DropdownField(); playerDd.AddToClassList("years-dd"); playerDd.AddToClassList("tac-dd"); playerDd.style.width = 230; playerDd.style.marginRight = 8;
            var periods = new List<string> { "So far", "1st half", "2nd half" };
            var periodDd = new DropdownField(periods, Math.Max(0, Math.Min(2, _heatPeriod))); periodDd.AddToClassList("years-dd"); periodDd.AddToClassList("tac-dd"); periodDd.style.width = 120;
            ctl.Add(playerDd); ctl.Add(periodDd);
            card.Add(ctl);
            // saha + ısı katmanı (105 × 68 m'lik hücreler görseldeki oyun alanına; kutu 630 px en, boy görselin oranından)
            var pitch = new VisualElement(); pitch.AddToClassList("mp-heat-pitch");
            var art = PitchArt.Texture; if (art != null) pitch.style.backgroundImage = new StyleBackground(art); else pitch.generateVisualContent += DrawPitch;
            pitch.style.height = Mathf.Round(630f / PitchArt.Ratio);   // kutu görselin oranında (en 630 px, USS)
            var layer = new VisualElement { pickingMode = PickingMode.Ignore }; layer.AddToClassList("mp-heat-layer"); pitch.Add(layer);
            { var ar = PitchArt.Area; layer.style.left = new Length(ar.x0, LengthUnit.Percent); layer.style.right = new Length(100 - ar.x1, LengthUnit.Percent); layer.style.top = new Length(ar.y0, LengthUnit.Percent); layer.style.bottom = new Length(100 - ar.y1, LengthUnit.Percent); }   // 105 × 68 hücreler görseldeki çizgilerin içine (kenar boşluğuna taşmaz)
            var arrow = new Label("attacking  →") { pickingMode = PickingMode.Ignore }; arrow.AddToClassList("mp-heat-arrow"); pitch.Add(arrow);
            card.Add(pitch);
            var info = new Label(""); info.style.fontSize = 11; info.style.color = new Color(0.6f, 0.62f, 0.7f); info.style.marginTop = 6; card.Add(info);
            Texture2D tex = null;
            List<int> ids = null;   // oyuncu listesindeki sıraya göre oyuncu kimlikleri (0 = bütün takım)

            void FillPlayers()
            {
                var live = e.LiveAt(_heatTeam, _clock).Where(lp => lp.OnPitch || lp.Used).OrderBy(lp => lp.OnPitch ? 0 : 1).ThenBy(lp => Lineup.Order(lp.Slot)).ToList();
                var names = new List<string> { "Whole team" }; ids = new List<int> { -1 };
                foreach (var lp in live) { var p = World.GetPlayer(lp.PlayerId); if (p == null) continue; names.Add($"{(Num(p) > 0 ? Num(p) + "  " : "")}{p.Name}" + (lp.OnPitch ? "" : "  (off)")); ids.Add(p.Id); }
                int sel = Math.Max(0, ids.IndexOf(_heatPlayer)); if (sel == 0) _heatPlayer = -1;
                playerDd.choices = names; playerDd.SetValueWithoutNotify(names[sel]);
            }
            void Rebuild()
            {
                tHome.EnableInClassList("active", _heatTeam == 0); tAway.EnableInClassList("active", _heatTeam == 1);
                const int GW = 53, GH = 34;   // 2 m hücreler (105 × 68)
                var grid = new float[GW, GH]; int frames = 0; double now = _finished ? r.TotalSeconds : _clock;
                double h1 = r.FirstHalfSeconds > 0 ? r.FirstHalfSeconds : 2700;
                double t0 = _heatPeriod == 2 ? h1 : 0, t1 = _heatPeriod == 1 ? Math.Min(h1, now) : now;
                var fids = e.FrameIds; var want = new List<int>();
                if (_heatPlayer < 0) { foreach (var lp in e.Live(_heatTeam)) { int k = -1; for (int i = 0; i < fids.Count; i++) if (fids[i] == lp.PlayerId) { k = i; break; } if (k >= 0 && !lp.Gk) want.Add(k); } }
                else { for (int i = 0; i < fids.Count; i++) if (fids[i] == _heatPlayer) { want.Add(i); break; } }
                bool flip = _heatTeam == 1;   // deplasman motor çerçevesinde sola hücum eder: 180° çevrilir
                for (int fi = e.FrameIndexAfter(t0 - 0.01); fi < e.Frames.Count; fi++)
                {
                    var f = e.Frames[fi]; if (f.T > t1) break; if (f.Dead) continue; frames++;
                    foreach (int k in want)
                    {
                        if (f.X[k] < 0) continue;
                        double x = flip ? MatchSim.L - f.X[k] : f.X[k], y = flip ? MatchSim.W - f.Y[k] : f.Y[k];
                        int gx = (int)Math.Min(GW - 1, Math.Max(0, x / MatchSim.L * GW)), gy = (int)Math.Min(GH - 1, Math.Max(0, y / MatchSim.W * GH));
                        grid[gx, gy] += 1f;
                    }
                }
                // 3×3 yumuşatma ve karekök ölçek
                var sm = new float[GW, GH]; float max = 0;
                for (int x = 0; x < GW; x++) for (int y = 0; y < GH; y++)
                {
                    float sum = 0, wsum = 0;
                    for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) { int xx = x + dx, yy = y + dy; if (xx < 0 || yy < 0 || xx >= GW || yy >= GH) continue; float w = dx == 0 && dy == 0 ? 4 : (dx == 0 || dy == 0) ? 2 : 1; sum += grid[xx, yy] * w; wsum += w; }
                    sm[x, y] = sum / wsum; if (sm[x, y] > max) max = sm[x, y];
                }
                if (tex == null) { tex = new Texture2D(GW, GH, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp }; }
                var px = new Color32[GW * GH];
                var c0 = new Color(0.15f, 0.45f, 1.0f, 0.0f); var c1 = new Color(0.2f, 0.6f, 1.0f, 0.55f); var c2 = new Color(1.0f, 0.9f, 0.15f, 0.8f); var c3 = new Color(1.0f, 0.12f, 0.1f, 0.95f);
                for (int x = 0; x < GW; x++) for (int y = 0; y < GH; y++)
                {
                    float v = max > 0 ? Mathf.Sqrt(sm[x, y] / max) : 0;
                    Color c = v < 0.33f ? Color.Lerp(c0, c1, v / 0.33f) : v < 0.66f ? Color.Lerp(c1, c2, (v - 0.33f) / 0.33f) : Color.Lerp(c2, c3, (v - 0.66f) / 0.34f);
                    px[(GH - 1 - y) * GW + x] = c;   // doku satırı 0 altta: ekranın üstü (y = 0) dokunun son satırı
                }
                tex.SetPixels32(px); tex.Apply(false);
                layer.style.backgroundImage = new StyleBackground(tex);
                string who = _heatPlayer < 0 ? ClubLabel(_heatTeam == 0 ? HomeClub : AwayClub) + " — whole team (outfield)" : World.GetPlayer(_heatPlayer)?.Name ?? "?";
                info.text = $"{who}  ·  {periods[_heatPeriod]}  ·  {frames * MatchSim.Dt / 60:0} min of play  ·  2 m cells, smoothed; red = most time spent";
            }
            tHome.clicked += () => { _heatTeam = 0; _heatPlayer = -1; FillPlayers(); Rebuild(); };
            tAway.clicked += () => { _heatTeam = 1; _heatPlayer = -1; FillPlayers(); Rebuild(); };
            playerDd.RegisterValueChangedCallback(ev => { int i = playerDd.choices.IndexOf(ev.newValue); _heatPlayer = i > 0 && ids != null && i < ids.Count ? ids[i] : -1; Rebuild(); });
            periodDd.RegisterValueChangedCallback(ev => { _heatPeriod = Math.Max(0, periods.IndexOf(ev.newValue)); Rebuild(); });
            FillPlayers(); Rebuild();
            var actions = new VisualElement(); actions.AddToClassList("row"); actions.AddToClassList("modal-actions"); actions.style.marginTop = 12;
            var close = new Button(() => UIShell.Instance.CloseModal()) { text = "CLOSE" }; close.AddToClassList("tool-btn"); close.style.height = 32; actions.Add(close);
            card.Add(actions);
            UIShell.Instance.ShowModal(card);
        }

        private static string ShortComp(CompetitionKind c) => c switch { CompetitionKind.SuperLig => "PL", CompetitionKind.ChampionsLeague => "CL", CompetitionKind.EuropaLeague => "EL", CompetitionKind.FaCup => "FA", CompetitionKind.LeagueCup => "CC", CompetitionKind.CommunityShield => "CS", _ => "FR" };

        /// <summary>Puan rozeti (FM): 7,0+ yeşil (siyah yazı), 6,5–6,9 gri, 6,3–6,4 turuncu, 6,2 ve altı kırmızı; yazı beyaz, altlık yuvarlak (mp-frating).</summary>
        /// <summary>Girmesi beklenen oyuncunun rozeti (onaylanan değişiklik ekranda henüz olmadı): puanı yoktur — mavi "IN" (taktik penceresindeki kartla aynı). Oyuncu girince RatingStyle rozeti puana çevirir.</summary>
        private static void InBadge(Label l)
        {
            l.text = "IN"; l.EnableInClassList("green", false); l.style.opacity = 1f; l.style.color = Color.white; l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.unityTextOutlineWidth = 0f; l.style.backgroundColor = new Color(0.20f, 0.45f, 0.75f);
        }

        private static void RatingStyle(Label l, double rating)
        {
            bool green = rating >= 7.0; bool red = rating <= 6.2 + 1e-9;
            l.EnableInClassList("green", green);
            l.style.opacity = 1f;
            l.style.color = green ? Color.black : Color.white;   // yeşil rozette siyah yazı (FM), gri ve turuncuda beyaz
            l.style.unityFontStyleAndWeight = FontStyle.Bold;
            l.style.unityTextOutlineColor = Color.black; l.style.unityTextOutlineWidth = green ? 0.5f : 0f;   // küçük puntoda siyah yazı yeşile karışıyordu (kenar yumuşatma): ince siyah kontur harfi kalınlaştırır
            l.style.backgroundColor = green ? new Color(0.38f, 0.72f, 0.22f) : rating >= 6.5 ? new Color(0.25f, 0.27f, 0.31f) : red ? new Color(0.78f, 0.16f, 0.16f) : new Color(0.85f, 0.50f, 0.12f);
        }

        private void ColorDot(Label l, Club c) => ColorDotFor(l, c, HomeClub);
        private static void ColorDotFor(Label l, Club c, Club home)
        {
            var (fill, ink) = KitFor(c, home);
            l.style.backgroundColor = fill; l.style.color = ink;
        }

        /// <summary>Maç forması (saha daireleri, kadro numaraları, olay rozetleri): ev sahibi kendi renkleriyle — daire = ana renk, bant ve yazı = ikinci renk. Deplasmanın dairesi ev sahibininkine
        /// yakınsa (RGB farkları toplamı &lt; 0,6) renkleri TERS çevrilir: daire = ikinci renk, bant ve yazı = ana renk (sarı-lacivert: ev sahibi lacivert daire / sarı bant ve yazı, deplasman sarı daire /
        /// lacivert bant ve yazı). Ters çevrilmişi de yakınsa (ya da kendi iki rengi birbirine yakınsa) sarı/siyah, beyaz/siyah, siyah/beyaz sırasıyla ilk ayrışan. Gerçek futbol kuralı: ev sahibi
        /// forması değişmez, deplasman değişir — insan kulübü deplasmandaysa kendi renkleri de ters çevrilebilir.</summary>
        private (Color fill, Color ink) Kit(Club c) => KitFor(c, HomeClub);
        internal static (Color fill, Color ink) KitFor(Club c, Club home)
        {
            var hp = SetupFlow.ParseColor(home?.PrimaryColor, new Color(0.3f, 0.3f, 0.4f));
            if (c == null) return (new Color(0.3f, 0.3f, 0.4f), Color.white);
            var p = SetupFlow.ParseColor(c.PrimaryColor, new Color(0.3f, 0.3f, 0.4f)); var s = SetupFlow.ParseColor(c.SecondaryColor, Color.white);
            if (home == null || c.Id == home.Id || KitDist(p, hp) >= KitApart) return (p, s);
            if (KitDist(s, hp) >= KitApart && KitDist(s, p) >= 0.5f) return (s, p);
            foreach (var alt in new[] { (new Color(0.95f, 0.9f, 0.2f), new Color(0.1f, 0.1f, 0.1f)), (Color.white, new Color(0.1f, 0.1f, 0.1f)), (new Color(0.1f, 0.1f, 0.1f), Color.white) })
                if (KitDist(alt.Item1, hp) >= KitApart) return alt;
            return (p, s);
        }
        private const float KitApart = 0.6f;
        private static float KitDist(Color x, Color y) => Mathf.Abs(x.r - y.r) + Mathf.Abs(x.g - y.g) + Mathf.Abs(x.b - y.b);

        internal static string Short(string name)
        {
            int i = name.LastIndexOf(' ');
            if (i < 0 || name.Length <= 16) return name;
            return name.Substring(0, 1) + ". " + name.Substring(i + 1);
        }

        // =====================================================================
        // Yorum şeridi
        // =====================================================================
        private void ShowEvents()
        {
            var ev = _my.Engine.Report.Events;
            bool added = false;
            for (; _shownEvents < ev.Count; _shownEvents++)
            {
                var e = ev[_shownEvents];
                if (e.At > _clock) break;   // tam zaman (Second tam saniyeye yuvarlıdır: yorum ve düdük bir saniyeye kadar erken geliyor, faul oyuncular daha 3–6 m uzaktayken çalınıyordu)
                if (InNetEvent(e) && GoalShownAt(e) > _clock) break;   // gol (ve sayılmayacak gol): yorum satırı, skor ve işaretler top ağa girince
                if (e.PlayerId >= 0 && (e.Type == MatchEventType.YellowCard || e.Type == MatchEventType.Injury)) { if (e.Type == MatchEventType.YellowCard) _yelAt[e.PlayerId] = e.At; (e.Type == MatchEventType.YellowCard ? _dotYellow : _dotInjured).Add(e.PlayerId); DotName(e.PlayerId); }   // sahadaki adın önüne işaret
                if (e.Type == MatchEventType.Substitution && e.PlayerId >= 0 && e.OtherId >= 0) _subIn[e.PlayerId] = (e.OtherId, e.Minute);   // oyuncu değişikliği (giren, çıkan): kartta giriş / çıkış oku
                if (e.PlayerId >= 0 && e.IsPlayerGoal) _goalsShown[e.PlayerId] = (_goalsShown.TryGetValue(e.PlayerId, out var gsh) ? gsh : 0) + 1;
                if (e.OtherId >= 0 && e.Type == MatchEventType.Goal) _assistsShown[e.OtherId] = (_assistsShown.TryGetValue(e.OtherId, out var ash) ? ash : 0) + 1;   // golün asist sahibi: kartında krampon   // kartlardaki ⚽ gösterim saatiyle
                if (string.IsNullOrEmpty(e.Text)) continue;
                if (e.Secret) { if (e.Type == MatchEventType.Shout && !Spec && e.Team == MyTeam && _shoutModal != null) RefreshShoutModal(); continue; }   // gizli olay (karar: iki takımın da stil / mentalite, hazır taktik, talimatların etkimesi ve bağırışları gizli işlerdir — MatchEvent.Secret): yorum şeridine yazılmaz
                var line = new VisualElement(); line.AddToClassList("row"); line.AddToClassList("mp-line-row");
                var chip = new VisualElement { pickingMode = PickingMode.Ignore }; chip.AddToClassList("mp-line-chip");   // olayın takımı: kulüp renkleri (başlama vuruşu, devre gibi takımsız olaylarda gri)
                int evTeam = e.Type == MatchEventType.Interception ? 1 - e.Team : e.Team;   // pas kesmede olay pası veren takıma yazılır; rozet kesenin rengi
                var ec = evTeam == 0 ? HomeClub : evTeam == 1 ? AwayClub : null;
                if (ec != null && e.Type != MatchEventType.KickOff && e.Type != MatchEventType.HalfTime && e.Type != MatchEventType.FullTime && e.Type != MatchEventType.ExtraTime && e.Type != MatchEventType.EtHalfTime && e.Type != MatchEventType.PenaltiesStart) { var (kf, ki) = Kit(ec); chip.style.backgroundColor = kf; chip.style.borderTopColor = chip.style.borderBottomColor = chip.style.borderLeftColor = chip.style.borderRightColor = ki; }   // forma kuralı (Kit): deplasman gerekirse ters renk
                else chip.style.visibility = Visibility.Hidden;
                line.Add(chip);
                var l = new Label($"{(e.Type == MatchEventType.Shootout ? "PENS" : e.MinuteText + "'")}  {ClubNames.Shorten(World, e.Text)}"); l.AddToClassList("mp-line"); line.Add(l);   // atışlar: dakika yerine PENS
                if (e.Type == MatchEventType.Shootout) l.AddToClassList(e.Success ? "goal" : "bad");   // dakika = süren dakika; ikinci yarıda ilk yarının uzatması sayılmaz (motor Emit); uzatma "45+2"
                if (e.IsGoal) { l.AddToClassList("goal"); if (!_quietEvents && _clock - e.Second < 120) { _holdAt = GoalShownAt(e); _holdNoGoal = false; ScheduleReplay(_holdAt, _holdAt + GameConfig.Current.MatchReplayGoalDelay); } }
                else if (e.Type == MatchEventType.Chance && e.Outcome == ShotOutcome.Goal) { if (!_quietEvents && !_skipping && _clock - e.Second < 120) { _holdAt = GoalShownAt(e); _holdNoGoal = true; _noGoalNet = _holdAt; } }   // ağlara giden ama sayılmayacak gol (geç bayrak): tribün sevinir, birazdan düdük
                if (e.Type == MatchEventType.Offside && e.Success) { l.AddToClassList("bad"); if (!_quietEvents && !_skipping && _clock - e.At < 3) { ShowGoalBanner(e); if (_noGoalNet >= 0) ScheduleReplay(_noGoalNet, e.At + GameConfig.Current.MatchReplayNoGoalDelay); } _noGoalNet = -1; }   // iptal edilen golün tekrarı: NO GOAL afişinden sonra   // gol iptal: NO GOAL afişi (düdük aşağıda)   // gol sesi: top ağa girdiği karede (vuruş anında değil)
                bool introKick = e.Type == MatchEventType.KickOff && e.Second <= 1 && !_introDone;   // maç başı: düdüğü ilk 11 kartı kapanınca EndIntro çalar — sayfa açılırken (seremoniden önce) çalmaz
                if (!_quietEvents && !introKick && _clock - e.Second < 120 && (e.Type == MatchEventType.KickOff || e.Type == MatchEventType.HalfTime)) MatchAudio.Instance?.Whistle(1);
                if (!_quietEvents && _clock - e.Second < 120 && (e.Type == MatchEventType.FullTime || e.Type == MatchEventType.ExtraTime || e.Type == MatchEventType.PenaltiesStart)) MatchAudio.Instance?.Whistle(3);   // 90 / 120 dakikanın sonu: uzun düdük
                if (!_quietEvents && _clock - e.Second < 120 && e.Type == MatchEventType.EtHalfTime) MatchAudio.Instance?.Whistle(1);
                if (!_quietEvents && !_skipping && _clock - e.At < 3 && e.Type == MatchEventType.Shootout && e.Success) MatchAudio.Instance?.Goal();   // atış golü: tribün
                if (!_quietEvents && !_skipping && _clock - e.At < 3 && (e.Type == MatchEventType.Foul || e.Type == MatchEventType.Offside)) MatchAudio.Instance?.ShortWhistle();   // faul ve ofsayt: kısa düdük
                if (!_quietEvents && _clock - e.At < 3) InfoFor(e);   // kırmızı kart · oyundan çıkan sakatlık · penaltı: sahanın ortasında bilgi afişi (geri sararken ve eski olaylarda yok)
                if (e.Type == MatchEventType.RedCard && e.PlayerId >= 0) RedCardShown(e);   // faul: kısa düdük — yalnız haylayt içinde (saat ileri sararken çalmaz)
                else if (e.Type == MatchEventType.Injury && e.PlayerId >= 0 && e.Team == MyTeam && !Spec) { l.AddToClassList("bad"); InjuryShown(e); }   // kendi oyuncum sakatlandı: oyun durur, menajer karar verir
                else if (e.Type == MatchEventType.RedCard || e.Type == MatchEventType.Injury) l.AddToClassList("bad");
                else if (e.Type == MatchEventType.YellowCard && e.PlayerId >= 0) { l.AddToClassList("booked"); YellowShown(e); }   // sarı kart: satır sarı; afiş InfoFor'da, dairenin yanındaki kart DotName'de
                else if (e.Type == MatchEventType.Chance && e.Xg >= 0.2 || e.Type == MatchEventType.Penalty) l.AddToClassList("big");
                else if (e.Type == MatchEventType.Shout) { l.AddToClassList("shout"); if (!e.Success) l.AddToClassList("bad"); if (e.Team == MyTeam && _shoutModal != null) RefreshShoutModal(); }   // menajer bağırışı: eğik; ters tepince kırmızı; açık pencere kapanmış sayaçla yenilenir
                _ticker.Insert(0, line); added = true;   // en yeni satır en üstte (yukarıdan aşağı: eskiler aşağı kayar)
            }
            while (_ticker.childCount > 24) _ticker.RemoveAt(_ticker.childCount - 1);   // en eski satır (en altta) düşer
            if (added) RefreshStrip();   // değişiklik / kırmızı kart: şerit imzası değişir, kartlar yeniden kurulur
        }

        // =====================================================================
        // Saha
        // =====================================================================
        private VisualElement Pitch()
        {
            _pitch = new VisualElement(); _pitch.AddToClassList("mp-pitch"); _pitch.AddToClassList("names");   // isimler hep açık (NAMES kutusu kaldırıldı)
            var art = PitchArt.Texture;
            if (art != null) _pitch.style.backgroundImage = new StyleBackground(art);
            else _pitch.generateVisualContent += DrawPitch;
            _dots.Clear(); _dotNameOf.Clear();
            _nets = null; _netSeq = _scene != null ? _scene.NetHitSeq : 0;
            if (art != null)
            {   // kale ağları (yalnız saha görseliyle): ağ görselde çizili kale çerçevesine bağlıdır (PitchArt.Goals)
                var g = PitchArt.Goals; _nets = new GoalNets(g.lineL, g.backL, g.lineR, g.backR, g.top, g.bot);
                _pitch.Add(_nets);   // oyuncuların ve topun altında
            }
            foreach (int team in new[] { 0, 1 })
            {
                var club = team == 0 ? HomeClub : AwayClub;
                foreach (var lp in _my.Engine.Live(team))
                {
                    var p = World.GetPlayer(lp.PlayerId); if (p == null) continue;
                    var d = new VisualElement(); d.AddToClassList("mp-dot"); if (team == MyTeam) d.AddToClassList("mine");
                    var (fill, sec) = Kit(club);   // forma kuralı: ev sahibi kendi renkleri, deplasman yakınsa ters (daire ikinci renk, bant ve yazı ana renk)
                    d.style.backgroundColor = fill;
                    d.style.borderTopColor = d.style.borderBottomColor = d.style.borderLeftColor = d.style.borderRightColor = sec;
                    var n = new Label(Num(p) > 0 ? Num(p).ToString() : "") { pickingMode = PickingMode.Ignore }; n.AddToClassList("mp-dot-num"); n.style.color = sec; d.Add(n);
                    var nm = new Label(DotText(p.Id)) { pickingMode = PickingMode.Ignore }; nm.AddToClassList("mp-dot-name"); d.Add(nm); _dotNameOf[d] = nm;   // topu tutanın altında adı (sarı kart / sakatlık işaretiyle)
                    var red = new VisualElement { pickingMode = PickingMode.Ignore }; red.AddToClassList("mp-dot-red"); d.Add(red);   // kırmızı kart: dairenin üstünde kırmızı kart, oyuncu sahadan yürüyerek çıkarken (4 sn)
                    var yel = new VisualElement { pickingMode = PickingMode.Ignore }; yel.AddToClassList("mp-dot-yel"); d.Add(yel); d.EnableInClassList("booked", YelMark(p.Id));   // sarı kart: dairenin sağ üstünde, kartı gördüğü andan YellowShow sn (.mp-dot.booked)
                    var arrow = new VisualElement { pickingMode = PickingMode.Ignore }; arrow.AddToClassList("mp-arrow"); arrow.style.display = DisplayStyle.None;
                    arrow.generateVisualContent += ctx => { var pr = ctx.painter2D; var rc = ctx.visualElement.contentRect; float cx = rc.width / 2, cy = rc.height / 2, r = rc.width / 2; pr.fillColor = Color.white; pr.BeginPath(); pr.MoveTo(new Vector2(cx + r + 6.5f, cy)); pr.LineTo(new Vector2(cx + r + 1, cy - 3.5f)); pr.LineTo(new Vector2(cx + r + 1, cy + 3.5f)); pr.ClosePath(); pr.Fill(); };   // yön oku: 5,5 × 7 px üçgen
                    d.Add(arrow);
                    d.tooltip = p.Name; var pp = p; d.RegisterCallback<ClickEvent>(_ => OpenPlayer(pp)); PlayerMenu.AttachArea(d, pp);   /* iki takımın oyuncusu da açılır; sağ tık oyuncu menüsü */
                    _dots[p.Id] = d; _pitch.Add(d);
                }
            }
            _ballShadow = new VisualElement { pickingMode = PickingMode.Ignore }; _ballShadow.AddToClassList("mp-ball-shadow"); _pitch.Add(_ballShadow);
            _ball = new VisualElement(); _ball.AddToClassList("mp-ball");
            var ballArt = PitchArt.BallFrames != null ? PitchArt.BallFrames[0] : PitchArt.Ball;
            _ballFrame = -1;
            if (ballArt != null) { _ball.AddToClassList("art"); _ball.style.backgroundImage = new StyleBackground(ballArt); }
            _pitch.Add(_ball);
            _skipClock = new Label("0'") { pickingMode = PickingMode.Ignore }; _skipClock.AddToClassList("mp-skip-clock"); _skipClock.style.display = DisplayStyle.None; _pitch.Add(_skipClock);
            // ağır çekim tekrar: sahanın sağ üstünde REPLAY + SKIP (tekrar sürerken)
            _rpBox = new VisualElement(); _rpBox.AddToClassList("mp-replay");
            var rpl = new Label("REPLAY") { pickingMode = PickingMode.Ignore }; rpl.AddToClassList("mp-replay-lbl"); _rpBox.Add(rpl);
            if (!Spec) { var rps = new Button(FinishReplay) { text = "SKIP  ▶▶", tooltip = "Skip the replay" }; rps.AddToClassList("tool-btn"); rps.AddToClassList("mp-replay-skip"); _rpBox.Add(rps); }   // seyircide SKIP yok (karar): tekrarı yalnız maçın sahibi atlar
            _rpBox.style.display = _replay ? DisplayStyle.Flex : DisplayStyle.None; _pitch.Add(_rpBox);
            return _pitch;
        }

        /// <summary>REPLAY kutusu (ağır çekim tekrar) üst taç çizgisinin ÜSTÜNDEKİ şeride sığar — saha resminin kenar payı (PitchArt.Area y0 %) kadar; boyu ve yazıları sahanın boyuna göre ayarlanır, çizginin üstüne binmez
        /// (sağ üst köşe, çizgiye 3 px pay).</summary>
        private void FitReplayBox(float pitchH)
        {
            if (_rpBox == null || _rpBox.childCount < 1 || pitchH <= 0) return;
            float margin = pitchH * PitchArt.Area.y0 / 100f, bh = Mathf.Max(12f, margin - 3f);
            _rpBox.style.top = 1; _rpBox.style.height = bh; _rpBox.style.paddingTop = 0; _rpBox.style.paddingBottom = 0;
            var lbl = _rpBox[0]; lbl.style.fontSize = Mathf.Clamp(bh * 0.72f, 9f, 18f); lbl.style.letterSpacing = Mathf.Clamp(bh * 0.12f, 1f, 3f);
            if (_rpBox.childCount < 2) return;   // seyirde SKIP düğmesi yok
            var btn = _rpBox[1]; btn.style.height = Mathf.Max(10f, bh - 2f); btn.style.fontSize = Mathf.Clamp(bh * 0.55f, 8f, 13f); btn.style.paddingLeft = 8; btn.style.paddingRight = 8;
        }

        private static void DrawPitch(MeshGenerationContext ctx)
        {
            var p = ctx.painter2D; var r = ctx.visualElement.contentRect; float W = r.width, H = r.height;
            // çim şeritleri
            for (int i = 0; i < 10; i++)
            {
                p.fillColor = i % 2 == 0 ? new Color(0.16f, 0.45f, 0.20f) : new Color(0.14f, 0.41f, 0.18f);
                p.BeginPath(); p.MoveTo(new Vector2(W * i / 10f, 0)); p.LineTo(new Vector2(W * (i + 1) / 10f, 0)); p.LineTo(new Vector2(W * (i + 1) / 10f, H)); p.LineTo(new Vector2(W * i / 10f, H)); p.ClosePath(); p.Fill();
            }
            p.strokeColor = new Color(1, 1, 1, 0.75f); p.lineWidth = 2f;
            float m = 10;
            void Rect(float x, float y, float w, float h) { p.BeginPath(); p.MoveTo(new Vector2(x, y)); p.LineTo(new Vector2(x + w, y)); p.LineTo(new Vector2(x + w, y + h)); p.LineTo(new Vector2(x, y + h)); p.ClosePath(); p.Stroke(); }
            Rect(m, m, W - 2 * m, H - 2 * m);
            p.BeginPath(); p.MoveTo(new Vector2(W / 2, m)); p.LineTo(new Vector2(W / 2, H - m)); p.Stroke();
            p.BeginPath(); p.Arc(new Vector2(W / 2, H / 2), H * 0.13f, 0f, 360f); p.Stroke();
            float boxH = H * 0.6f, boxW = (W - 2 * m) * 0.16f, gbH = H * 0.28f, gbW = (W - 2 * m) * 0.055f;
            Rect(m, (H - boxH) / 2, boxW, boxH); Rect(W - m - boxW, (H - boxH) / 2, boxW, boxH);
            Rect(m, (H - gbH) / 2, gbW, gbH); Rect(W - m - gbW, (H - gbH) / 2, gbW, gbH);
            p.fillColor = new Color(1, 1, 1, 0.75f);
            p.BeginPath(); p.Arc(new Vector2(m + boxW * 0.7f, H / 2), 2.5f, 0f, 360f); p.Fill();
            p.BeginPath(); p.Arc(new Vector2(W - m - boxW * 0.7f, H / 2), 2.5f, 0f, 360f); p.Fill();
            p.BeginPath(); p.Arc(new Vector2(m + boxW * 0.7f, H / 2), H * 0.13f, -55f, 55f); p.Stroke();
            p.BeginPath(); p.Arc(new Vector2(W - m - boxW * 0.7f, H / 2), H * 0.13f, 125f, 235f); p.Stroke();
            // kaleler
            p.strokeColor = new Color(1, 1, 1, 0.9f); p.lineWidth = 3f;
            Rect(m - 6, H / 2 - H * 0.09f, 6, H * 0.18f); Rect(W - m, H / 2 - H * 0.09f, 6, H * 0.18f);
        }

        /// <summary>Sahne modelinin yerlerini sahaya uygular: daireler, hareket okları (yöne döner), düello halkası, top (havadayken büyür).</summary>
        /// <summary>GOAAAL! afişi: top ağa girdiği anda sahanın ortasında büyük yazı, 2,5 sn boyunca renkten renge döner (gökkuşağı tonu 40 ms'de bir) ve nabız gibi büyüyüp küçülür; altında golü atan ve dakika.</summary>
        /// <summary>GOAAAL! afişi (gol anında, renkten renge, nabızlı); noGoal verilirse ofsayttan iptal edilen golün afişi: NO GOAL, kırmızı, sabit — altında "Offside · soyadı dakika".</summary>
        private void ShowGoalBanner(MatchEvent noGoal = null)
        {
            if (_pitch == null) return;
            if (_goalBanner == null || _goalBanner.parent != _pitch)
            {
                _goalBanner = new VisualElement { pickingMode = PickingMode.Ignore }; _goalBanner.AddToClassList("mp-goal-banner");
                _goalBig = new Label("GOAAAL!") { pickingMode = PickingMode.Ignore }; _goalBig.AddToClassList("mp-goal-big"); _goalBanner.Add(_goalBig);
                _goalSub = new Label("") { pickingMode = PickingMode.Ignore }; _goalSub.AddToClassList("mp-goal-sub"); _goalBanner.Add(_goalSub);
                _pitch.Add(_goalBanner);
            }
            HideInfo();   // gol / iptal afişi bilgi afişinin önüne geçer (sıradakiler de düşer)
            bool ng = noGoal != null;
            if (ng) { _goalBig.text = "NO GOAL"; _goalSub.text = noGoal.PlayerId >= 0 ? $"Offside   ·   {Sur(noGoal.PlayerId)}  {noGoal.MinuteText}'" : "Offside"; }
            else
            {
                _goalBig.text = "GOAAAL!";
                var ev = _my.Engine.Report.Events; MatchEvent g = null;
                for (int i = ev.Count - 1; i >= 0; i--) if (ev[i].IsGoal && ev[i].At <= _clock + 0.01) { g = ev[i]; break; }
                var gc = g == null ? null : g.Team == 0 ? HomeClub : AwayClub;
                _goalSub.text = g != null && g.PlayerId >= 0 ? $"{Sur(g.PlayerId)}{(g.Type == MatchEventType.OwnGoal ? " (OG)" : "")}  {g.MinuteText}'" + (gc != null ? $"   ·   {gc.DisplayName}" : "") : "";
                FlashCommentary(gc);   // yorum kutusu: golü atan takımın renklerinde yanıp söner, "<Kulüp> Goaaal!!!"
            }
            _goalBanner.style.display = DisplayStyle.Flex; _goalBanner.BringToFront();
            _goalAnim?.Pause();
            double t0 = Time.realtimeSinceStartupAsDouble; var banner = _goalBanner; var big = _goalBig;
            _goalAnim = _pitch.schedule.Execute(() =>
            {
                double el = Time.realtimeSinceStartupAsDouble - t0;
                if (el >= 2.5 || _rewinding) { banner.style.display = DisplayStyle.None; _goalAnim?.Pause(); return; }
                float hue = (float)((el * 1.6) % 1.0);                       // 2,5 sn'de dört tur gökkuşağı
                big.style.color = ng ? new Color(1f, 0.33f, 0.33f) : Color.HSVToRGB(hue, 0.85f, 1f);   // gol iptal: kırmızı, sabit
                float s = ng ? 1f : 1f + 0.12f * Mathf.Sin((float)(el * 9.0));          // nabız
                big.style.scale = new Scale(new Vector3(s, s, 1f));
                banner.style.opacity = el > 2.0 ? Mathf.Clamp01((float)((2.5 - el) / 0.5)) : 1f;   // son yarım saniyede söner
            }).Every(40);
        }

        /// <summary>Zemin üstünde okunur yazı rengi: kulübün öbür rengi zeminden yeterince ayrıysa o, değilse zeminin açıklığına göre koyu / beyaz (yorum parlaması ve bilgi afişi).</summary>
        private static Color InkOn(Color bg, Color other) => KitDist(bg, other) >= KitApart ? other : 0.299f * bg.r + 0.587f * bg.g + 0.114f * bg.b > 0.55f ? new Color(0.08f, 0.08f, 0.10f) : Color.white;

        /// <summary>Bilgi afişinin olayları (yorum satırına ek olarak): KIRMIZI KART (iki takım), SARI KART (iki takım; "<Soyad> is booked" — afişte sarı kart), SAHADA KALAN SAKATLIK (MINOR INJURY ya da MODERATE INJURY — gerçek ağırlık, InjuryBig; oyuncu sahada kaldı, oynamayı sürdürüyor), oyundan çıkmak zorunda kalan SAKATLIK (LATEST SCORES'taki "(inj)" ile aynı ölçü — ScoreItems InjuredOff:
        /// o anda sahadan çıktı; hafif sakatlıkta yapay zekânın oyuncu değişikliği sayılmaz, oynamayı sürdüren sakat yazılmaz) ve PENALTI (motorun Penalty olayı — afiş penaltıyı
        /// kazanan takımın renklerinde). Kırmızı kart ve sakatlık olayın takımının renklerinde.</summary>
        private void InfoFor(MatchEvent e)
        {
            if (e.Team != 0 && e.Team != 1) return;
            Club ClubOf(int team) => team == 0 ? HomeClub : AwayClub;
            if (e.Type == MatchEventType.RedCard && e.PlayerId >= 0)
            { var c = ClubOf(e.Team); QueueInfo(DismissalLabel(e.Dismissal), $"{Sur(e.PlayerId)} is sent off   ·   {c?.DisplayName}   ·   {e.MinuteText}'", c, 1); }
            else if (e.Type == MatchEventType.YellowCard && e.PlayerId >= 0)
            { var c = ClubOf(e.Team); QueueInfo("YELLOW CARD", $"{Sur(e.PlayerId)} is booked{(e.Text != null && e.Text.Contains("delaying the restart") ? " for delaying the restart" : "")}   ·   {c?.DisplayName}   ·   {e.MinuteText}'", c, 2); }   // ilk sarı (ikinci sarı motorda doğrudan RedCard olayıdır)
            else if (e.Type == MatchEventType.Injury && e.PlayerId >= 0 && _my.Engine.ScoreItems(e.Second).Any(x => x.Kind == ScoreItemKind.InjuredOff && x.PlayerId == e.PlayerId && x.Second == e.Second))
            { var c = ClubOf(e.Team); QueueInfo(InjuryBig(e), $"{Sur(e.PlayerId)} cannot continue   ·   {c?.DisplayName}   ·   {e.MinuteText}'", c, 0); }
            else if (e.Type == MatchEventType.Injury && e.PlayerId >= 0 && _my.Engine.LiveAt(e.Team, e.At + 0.01).Any(lp => lp.PlayerId == e.PlayerId && lp.OnPitch))
            { var c = ClubOf(e.Team); QueueInfo(InjuryBig(e), $"{Sur(e.PlayerId)} plays on   ·   {c?.DisplayName}   ·   {e.MinuteText}'", c, 0); }   // sahada kalan sakat (çok hafif / hafif: Minor / Moderate): oyun durmaz; yapay zekânın hemen yaptığı oyuncu değişikliğinde afiş yok
            else if (e.Type == MatchEventType.Penalty)
            { var c = ClubOf(e.Team); QueueInfo("PENALTY", $"{c?.DisplayName}{(e.OtherId >= 0 ? "   ·   foul by " + Sur(e.OtherId) : "")}   ·   {e.MinuteText}'", c, 0); }
        }

        /// <summary>Sakatlık afişinin büyük yazısı: sakatlığın gerçek ağırlığıyla — "MINOR INJURY" (1–2 hafta) · "MODERATE INJURY" (2–6 hafta) · "SERIOUS INJURY" (6–9 hafta) · "MAJOR INJURY" (2–3 ay); ağırlık bilinmiyorsa "INJURY".</summary>
        private static string InjuryBig(MatchEvent e) => e.Severity.HasValue ? Injuries.SeverityLabel(e.Severity.Value).ToUpperInvariant() + " INJURY" : "INJURY";

        private void QueueInfo(string big, string sub, Club club, int card)
        {
            _infoQueue.Enqueue((big, sub, club, card));
            if (!_infoShowing) NextInfo();
        }

        private void HideInfo()
        {
            _infoQueue.Clear(); _infoAnim?.Pause(); _infoAnim = null; _infoShowing = false; _infoHoldUntil = 0;
            if (_info != null) _info.style.display = DisplayStyle.None;
        }

        /// <summary>BİLGİ AFİŞİ: sahanın ortasında kart — zemin takımın forma rengi (Kit: deplasman rengi ev sahibine yakınsa ters çevrilmiş hâli), çerçeve ve yazı öbür rengi (iki renk yakınsa koyu / beyaz);
        /// üstte olay (RED CARD · YELLOW CARD · INJURY · PENALTY; GOAAAL! / NO GOAL'dan küçük), altında oyuncu, kulüp, dakika; kırmızı kartta solda kırmızı, sarı kartta sarı kart. MatchInfoBannerSeconds durur (başta 0,2 sn belirir, son 0,4 sn
        /// söner), sıradaki varsa ardından o gelir; geri sarmada ve gol afişinde kapanır. Gerçek zamanla sayar: oyun durduğunda da (kırmızı kart, kendi sakatlığım) süresi dolunca kalkar.
        /// Afiş ekrandayken OYUN BEKLER (_infoHoldUntil — Tick; her hızda "önce haber, sonra olay": penaltıda dizilişe yürüyüş afiş kalkınca başlar); süre dolunca kendiliğinden sürer.</summary>
        private void NextInfo()
        {
            _infoAnim?.Pause(); _infoAnim = null;
            if (_pitch == null || _infoQueue.Count == 0) { _infoShowing = false; if (_info != null) _info.style.display = DisplayStyle.None; return; }
            var (big, sub, club, card) = _infoQueue.Dequeue();
            if (_info == null || _info.parent != _pitch)
            {
                _info = new VisualElement { pickingMode = PickingMode.Ignore }; _info.AddToClassList("mp-info");
                _infoCard = new VisualElement { pickingMode = PickingMode.Ignore }; _infoCard.AddToClassList("mp-info-card"); _info.Add(_infoCard);
                _infoIcon = new VisualElement { pickingMode = PickingMode.Ignore }; _infoIcon.AddToClassList("mp-info-redcard"); _infoCard.Add(_infoIcon);
                var col = new VisualElement { pickingMode = PickingMode.Ignore }; col.AddToClassList("mp-info-text"); _infoCard.Add(col);
                _infoBig = new Label("") { pickingMode = PickingMode.Ignore }; _infoBig.AddToClassList("mp-info-big"); col.Add(_infoBig);
                _infoSub = new Label("") { pickingMode = PickingMode.Ignore }; _infoSub.AddToClassList("mp-info-sub"); col.Add(_infoSub);
                _pitch.Add(_info);
            }
            var (fill, ink) = club != null ? Kit(club) : (new Color(0.15f, 0.16f, 0.20f), Color.white);
            var txt = InkOn(fill, ink);
            _infoCard.style.backgroundColor = fill;
            _infoCard.style.borderTopColor = _infoCard.style.borderBottomColor = _infoCard.style.borderLeftColor = _infoCard.style.borderRightColor = txt;
            _infoBig.text = big; _infoBig.style.color = txt;
            _infoSub.text = sub; _infoSub.style.color = txt;
            _infoIcon.style.display = card != 0 ? DisplayStyle.Flex : DisplayStyle.None; _infoIcon.EnableInClassList("yellow", card == 2);   // kart simgesi: kırmızı ya da sarı (.mp-info-redcard.yellow)
            _info.style.opacity = 0f; _info.style.display = DisplayStyle.Flex; _info.BringToFront();
            _infoShowing = true;
            double t0 = Time.realtimeSinceStartupAsDouble; var box = _info;
            _infoHoldUntil = t0 + InfoSeconds;   // afiş süresince oyun bekler (Tick)
            _infoAnim = _pitch.schedule.Execute(() =>
            {
                double el = Time.realtimeSinceStartupAsDouble - t0, dur = InfoSeconds;
                if (_rewinding) { HideInfo(); return; }
                if (el >= dur) { NextInfo(); return; }
                box.style.opacity = el < 0.2 ? (float)(el / 0.2) : el > dur - 0.4 ? Mathf.Clamp01((float)((dur - el) / 0.4)) : 1f;
            }).Every(40);
        }

        /// <summary>GOL ANINDA YORUM KUTUSU: kutunun tamamını örten katman golü atan takımın iki renginde hızla yanıp söner — zemin ve yazı rengi GoalFlashStep'te bir yer değiştirir (forma renkleri:
        /// Kit — deplasman rengi ev sahibine yakınsa ters çevrilmiş hâli; iki renk birbirine yakınsa yazı beyaz / koyu) — ortasında "&lt;Kulüp&gt; Goaaal!!!". GoalFlashSeconds sürer (GOAAAL! afişiyle
        /// birlikte başlar, ondan 3 sn uzun sürer), sonra yorum satırları geri görünür; geri sarmada hemen kapanır. Ofsayttan iptal edilen golde çıkmaz (afiş gibi).</summary>
        private void FlashCommentary(Club club)
        {
            if (_comm == null || club == null) return;
            if (_commFlash == null || _commFlash.parent != _comm)
            {
                _commFlash = new VisualElement { pickingMode = PickingMode.Ignore }; _commFlash.AddToClassList("mp-comm-flash");
                _commFlashText = new Label("") { pickingMode = PickingMode.Ignore }; _commFlashText.AddToClassList("mp-comm-flash-text"); _commFlash.Add(_commFlashText);
                _comm.Add(_commFlash);
            }
            var (fill, ink) = Kit(club);
            _commFlashText.text = $"{club.DisplayName} Goaaal!!!";
            _commFlash.style.display = DisplayStyle.Flex; _commFlash.BringToFront();
            _commFlashAnim?.Pause();
            double t0 = Time.realtimeSinceStartupAsDouble; var box = _commFlash; var txt = _commFlashText;
            void Paint(double el) { bool swap = ((int)(el / GoalFlashStep) & 1) == 1; var bg = swap ? ink : fill; box.style.backgroundColor = bg; txt.style.color = InkOn(bg, swap ? fill : ink); }   // yazı zeminden ayrışmalı (kulübün iki rengi yakınsa koyu / beyaz)
            Paint(0);
            _commFlashAnim = _comm.schedule.Execute(() =>
            {
                double el = Time.realtimeSinceStartupAsDouble - t0;
                if (el >= GoalFlashSeconds || _rewinding) { box.style.display = DisplayStyle.None; _commFlashAnim?.Pause(); return; }
                Paint(el);
            }).Every(40);
        }

        /// <summary>Kenardaki oyuncunun adı saha kutusunun dışına taşmasın (kenar boşluğu dar): adın dairenin altına sığmadığı yerde (alt taç çizgisinin dibi, taç atıcısı) ad dairenin üstüne geçer;
        /// yanlara sığmadığı yerde (kale çizgisinin dibi, korner atıcısı) içeri kayar. Değer değişmedikçe stil yazılmaz.</summary>
        private void EdgeName(VisualElement d, float mx, float my)
        {
            if (!_dotNameOf.TryGetValue(d, out var nm)) return;
            float pw = _pitch.resolvedStyle.width, ph = _pitch.resolvedStyle.height, lw = nm.resolvedStyle.width, lh = nm.resolvedStyle.height, dw = d.resolvedStyle.width;
            if (float.IsNaN(pw) || pw <= 0 || float.IsNaN(ph) || ph <= 0 || float.IsNaN(lw) || lw <= 0) return;
            if (float.IsNaN(lh) || lh <= 0) lh = 20; if (float.IsNaN(dw) || dw <= 0) dw = 22;
            float cx = mx / 100f * pw, cy = my / 100f * ph;
            bool up = cy + dw / 2f + 2 + lh > ph - 1;
            float shift = cx - lw / 2f < 2 ? 2 - (cx - lw / 2f) : cx + lw / 2f > pw - 2 ? pw - 2 - (cx + lw / 2f) : 0;
            if (nm.ClassListContains("up") != up) nm.EnableInClassList("up", up);
            var cur = nm.style.left;
            if (Mathf.Abs(shift) < 0.5f) { if (cur.keyword != StyleKeyword.Null) nm.style.left = StyleKeyword.Null; }
            else { float want = dw / 2f + shift; if (cur.keyword != StyleKeyword.Undefined || Mathf.Abs(cur.value.value - want) >= 0.5f) nm.style.left = want; }
        }

        private void ApplyScene()
        {
            if (_pitch == null || _scene == null) return;
            _skipClock.style.display = _skipping ? DisplayStyle.Flex : DisplayStyle.None;
            float ratio = PitchArt.Ratio;
            bool halfHide = AtHalfTime;   // devre arası: oyuncular sahada değil (soyunma odasında) — ▶ ile ikinci yarının dizilişinde, değişiklikler yapılmış olarak belirirler
            // Atlarken daireler gizli ama yerleri güncellenir: haylayt başlayınca oldukları yerden kaymazlar, yerlerinde belirirler
            foreach (var kv in _scene.Actors)
            {
                var a = kv.Value;
                if (!_dots.TryGetValue(a.Id, out var d)) continue;
                if (!a.OnPitch && !_skipping && _sentOff.TryGetValue(a.Id, out var so) && _clock >= so.t0 - 0.01 && _clock <= so.t0 + RedWalk)
                {
                    // atılan oyuncu: kırmızı kart dairenin üstünde, en yakın taç çizgisine doğru yürür (1,6 m/s); ekran koordinatına çevir (ikinci yarı aynalı)
                    bool mir = _my.Engine.Report.Mirrored(so.t0, _my.Engine.HalfTimeReached);
                    double wx = so.x, wy = so.y + (so.y < MatchSim.W / 2 ? -1 : 1) * 1.6 * Math.Max(0, _clock - so.t0);
                    if (mir) { wx = MatchSim.L - wx; wy = MatchSim.W - wy; }
                    var (rx, ry) = PitchArt.Map((float)(wx / MatchSim.L * 100), (float)(wy / MatchSim.W * 100));
                    d.style.display = DisplayStyle.Flex; d.EnableInClassList("sentoff", true); d.EnableInClassList("active", false); d.EnableInClassList("duel", false);
                    if (_dotNameOf.TryGetValue(d, out var son)) { son.EnableInClassList("up", false); son.style.left = StyleKeyword.Null; }   // atılanın kırmızı kartı dairenin üstünde: ad altta kalır
                    d.style.left = new Length(rx, LengthUnit.Percent); d.style.top = new Length(ry, LengthUnit.Percent);
                    var ar = d.Q<VisualElement>(className: "mp-arrow"); if (ar != null) ar.style.display = DisplayStyle.None;
                    continue;
                }
                d.EnableInClassList("sentoff", false);
                d.EnableInClassList("booked", YelMark(a.Id));   // sarı kart işareti gösterim saatini izler: kartı gördükten YellowShow sn sonra kalkar (geri sarınca o saate göre)
                if (_intro) { d.style.display = DisplayStyle.None; continue; }   // ilk 11 kartı açıkken saha oyuncuları (daire + ad) gizli: isimler kartın altından ikinci kez görünmesin
                if (!a.OnPitch || _skipping || halfHide) { d.style.display = DisplayStyle.None; if ((_skipping || halfHide) && a.OnPitch) { var (sx, sy) = PitchArt.Map(a.X, a.Y); d.style.left = new Length(sx, LengthUnit.Percent); d.style.top = new Length(sy, LengthUnit.Percent); } continue; }
                d.style.display = DisplayStyle.Flex;
                d.EnableInClassList("snap", _snap);
                var (mx, my) = PitchArt.Map(a.X, a.Y);
                d.style.left = new Length(mx, LengthUnit.Percent); d.style.top = new Length(my, LengthUnit.Percent);
                EdgeName(d, mx, my);
                d.EnableInClassList("active", a.Active);
                d.EnableInClassList("duel", _flash.TryGetValue(a.Id, out double fu) && fu > _clock);   // ikili mücadele / pas kesme: kısa sarı halka
                var arrow = d.Q<VisualElement>(className: "mp-arrow");
                if (arrow != null)
                {
                    if (a.Moving) { arrow.style.display = DisplayStyle.Flex; arrow.style.rotate = new Rotate(new Angle(Mathf.Atan2(a.DY, a.DX * ratio) * Mathf.Rad2Deg, AngleUnit.Degree)); }
                    else arrow.style.display = DisplayStyle.None;
                }
            }
            if (_nets != null && _scene.NetHitSeq != _netSeq)
            {   // top ağa çarptı: ağ çarpma yerinden dalgalanır (atlarken ve geçişsiz yerleşimde dalgalanmaz)
                bool netNew = _scene.NetHitSeq > _netSeq; _netSeq = _scene.NetHitSeq;   // sahne yenilendiyse (sayaç geri gitti) yalnız eşitlenir
                if (netNew && !_skipping && !_snap) { var netAt = PitchArt.Map(_scene.NetHitX, _scene.NetHitY); _nets.Hit(netAt.x, netAt.y, _scene.NetHitSide, _scene.NetHitPower); }
            }
            var (bx, by) = PitchArt.Map(_scene.BallX, _scene.BallY);
            // atlarken top gizli ama yeri güncellenir ve haylayt başında geçişsiz (snap) yerleşir: top bir önceki haylaytın bittiği yerden yeni yerine "uçmaz"
            _ball.EnableInClassList("snap", _snap || _ballSnap); _ballShadow.EnableInClassList("snap", _snap || _ballSnap);   // _ballSnap: dışarı çıkıp kaybolan top yerine konduğunda geçişsiz yerleşir (kenardan vuruş yerine "uçmaz")
            if (_skipping)
            {
                _snap = true; _ballPrevOk = false;
                _ball.style.left = new Length(bx, LengthUnit.Percent); _ball.style.top = new Length(by, LengthUnit.Percent); _ballShadow.style.left = new Length(bx, LengthUnit.Percent); _ballShadow.style.top = new Length(by, LengthUnit.Percent);
                _ball.style.display = DisplayStyle.None; _ballShadow.style.display = DisplayStyle.None; return;
            }
            _snap = false;
            float lift = _scene.BallLift;   // 0 yerde … 1 = 4,5 m
            // KALE ÖNÜNDE TOP GERÇEK YERİNDE (karar, yalnız görüntü): yukarı kayma kale çizgisine yaklaşırken söner — kale ağzının ± 8 m'sinde çizgiye 8 m'de tam, çizgide ve ağın içinde sıfır; yanlarda ± 14 m'den
            // uzakta kayma tamdır. Yukarı kaymış top direğin öbür yanında görünüyordu: üst direğin dibinden giren gol dışarı gidiyor, alt direğin dışından giden şut kaleye giriyor gibi çiziliyordu.
            // Kale önünde yükseklik topun büyüklüğünden ve gölgesinden okunur.
            float goalDist = Mathf.Min(_scene.BallX, 100f - _scene.BallX) * (float)MatchSim.L / 100f, goalSide = Mathf.Abs(_scene.BallY - 50f) * (float)MatchSim.W / 100f;
            float rise = 1f - (1f - Mathf.Clamp01(goalDist / 8f)) * (1f - Mathf.Clamp01((goalSide - 8f) / 6f));
            // gölge yerde kalır (yükseldikçe büyür, solar); top yukarı kayar ve büyür
            _ballShadow.style.left = new Length(bx, LengthUnit.Percent); _ballShadow.style.top = new Length(by, LengthUnit.Percent); _ballShadow.style.display = DisplayStyle.Flex;
            float ss = 1f + 0.8f * lift; _ballShadow.style.scale = new Scale(new Vector2(ss, ss)); _ballShadow.style.opacity = 0.55f - 0.30f * lift;
            _ball.style.left = new Length(bx, LengthUnit.Percent); _ball.style.top = new Length(by, LengthUnit.Percent); _ball.style.display = DisplayStyle.Flex;
            _ball.style.translate = new Translate(new Length(-50, LengthUnit.Percent), new Length(-50 - 420f * lift * rise, LengthUnit.Percent));   // 4,5 m'de ~4 top çapı yukarı: havadaki top (üstten kaçan şut, orta) bir bakışta okunur
            // TOP DIŞARI ÇIKAR (karar, yalnız görüntü — MatchScene.OutFlight): çizgiyi geçen top dışarı doğru gitmeyi sürdürür, görselin kenarında kaybolur, duran topun yerine konduğunda yeniden görünür
            _ballSnap = _scene.BallHidden;
            if (_ballSnap) { _ball.style.display = DisplayStyle.None; _ballShadow.style.display = DisplayStyle.None; }
            float sc = 1f + 1.0f * lift; _ball.style.scale = new Scale(new Vector2(sc, sc));   // yükseldikçe en çok 2 katına büyür (tepe yüksekliği uçuş uzaklığıyla: kısa top az yükselir), gölgesi yerde kalır
            // top yuvarlanır: gidilen yol kadar (3 m'de bir tur) — StreamingAssets/ball1..4.png varsa kare dizisi 2-3-4-1 sırayla oynar (sağa giderken ileri, sola giderken geri; 0,75 m'de bir kare, havada da),
            // yoksa tek görsel döner; ölü top taşınması (8 m üstü sıçrama) ilerletmez
            if (_ballPrevOk)
            {
                float ddx = _scene.BallX - _ballPrevX, ddy = _scene.BallY - _ballPrevY, dist = Mathf.Sqrt(ddx * ddx + ddy * ddy);
                if (dist < 8f) { if (Mathf.Abs(ddx) > 0.25f * dist) _spinSign = ddx > 0 ? 1f : -1f; _ballSpin = Mathf.Repeat(_ballSpin + _spinSign * dist / 3f * 360f, 360f); }
            }
            _ballPrevX = _scene.BallX; _ballPrevY = _scene.BallY; _ballPrevOk = true;
            var frames = PitchArt.BallFrames;
            if (frames != null)
            {
                int fi = Mathf.FloorToInt(_ballSpin / 90f) & 3;   // 0–360° → 4 kare: 2, 3, 4, 1
                if (fi != _ballFrame) { _ballFrame = fi; _ball.style.backgroundImage = new StyleBackground(frames[fi]); }
            }
            else _ball.style.rotate = new Rotate(new Angle(_ballSpin, AngleUnit.Degree));
        }

        // =====================================================================
        // Taktik penceresi (TACTICS & SUBS): Tactics sayfasındaki saha — sahadaki 11 kart (yer kodu, ad, canlı puan, enerji), yedekler listesi; sürükle-bırak ile mevki değişimi (boş yere taşı / iki oyuncu yer değiştirir)
        // ve oyuncu değişikliği (yedeği sahadaki kartın üstüne bırak); stil / mentalite listeleri; hepsi taslaktır, CONFIRM CHANGES ile gönderilir (değişiklikler, sonra mevkiler, sonra stil)
        // =====================================================================
        private Dictionary<int, string> _draftSlot;                  // taslak: sahadaki oyuncu → yer kodu
        private List<(int outId, int inId)> _draftSubs;              // taslak değişiklikler (çıkan, giren); giren WithdrawMark: sakat yerine oyuncu almadan çıkar (TAKE OFF)
        /// <summary>Taslakta "giren" yerine yazılan işaret: sakat oyuncu yerine kimse girmeden çıkar (MatchWithdrawCommand) — değişiklik hakkı ve duraklama saymaz.</summary>
        private const int WithdrawMark = -1;
        /// <summary>Taslaktaki gerçek değişiklik sayısı (sakatı yerine oyuncu almadan çıkarmalar sayılmaz).</summary>
        private int DraftSubCount => _draftSubs.Count(sb => sb.inId != WithdrawMark);
        private TacticStyle _draftStyle; private Mentality _draftMent;
        private int _draftPreset = -1;                               // taslak: bu pencerede seçilen hazır taktik (kulübün yuvası 0–2; −1: seçilmedi)
        private List<string> _draftVacant = new List<string>();      // taslak: dizilişin oyuncusuz yerleri (gri boş forma) — dolu + boş yer 11'i aşmaz
        /// <summary>Taslağın geri alma yığını (pencere açıldığından beri): her yeniden kuruluşta taslak bir öncekinden farklıysa önceki hal yığına girer (yer / yedek / diziliş / stil / mentalite / hazır taktik hamlesi); UNDO sondan başa geri alır.</summary>
        private readonly List<(string key, Dictionary<int, string> slots, List<(int, int)> subs, List<string> vacant, TacticStyle style, Mentality ment, int preset)> _draftUndo = new List<(string, Dictionary<int, string>, List<(int, int)>, List<string>, TacticStyle, Mentality, int)>();
        private (string key, Dictionary<int, string> slots, List<(int, int)> subs, List<string> vacant, TacticStyle style, Mentality ment, int preset)? _draftLast;
        private (string key, Dictionary<int, string> slots, List<(int, int)> subs, List<string> vacant, TacticStyle style, Mentality ment, int preset) DraftSnap()
            => (string.Join(",", _draftSlot.OrderBy(kv => kv.Key).Select(kv => kv.Key + ":" + kv.Value)) + "|" + string.Join(",", _draftSubs.Select(sb => sb.outId + ">" + sb.inId)) + "|" + string.Join(",", _draftVacant.OrderBy(c => c, StringComparer.Ordinal)) + "|" + (int)_draftStyle + "|" + (int)_draftMent + "|" + _draftPreset,
                new Dictionary<int, string>(_draftSlot), new List<(int, int)>(_draftSubs), new List<string>(_draftVacant), _draftStyle, _draftMent, _draftPreset);
        private void DraftUndo()
        {
            if (_draftUndo.Count == 0) return;
            var s = _draftUndo[_draftUndo.Count - 1]; _draftUndo.RemoveAt(_draftUndo.Count - 1);
            _draftSlot = new Dictionary<int, string>(s.slots); _draftSubs = new List<(int outId, int inId)>(s.subs); _draftVacant = new List<string>(s.vacant); _draftStyle = s.style; _draftMent = s.ment; _draftPreset = s.preset;
            _draftLast = s;   // geri alınan hal yığına yeniden girmesin
            _mRoot?.schedule.Execute(() => { UIShell.Instance.CloseModal(); ShowTacticsModal(); });
        }
        private readonly List<(VisualElement el, string code)> _mTargets = new List<(VisualElement, string)>();   // bırakma hedefleri: saha yerleri ("DCR"), yedek satırları ("B:<id>")
        private VisualElement _mRoot, _mPitch, _mGhost; private int _mDragId = -1; private bool _mDragging; private Vector2 _mDownPos;
        /// <summary>Taslağın boş yerleri dizilişten (Runner.Shape): dizilişin oyuncusuz yerleri boş kalır, kartlar kaymaz. Diziliş bilinmiyorsa sahadakilerin, sakatlıkla boşalan yerlerin ve kırmızı kartla çıkanların yerlerinden kurulur.
        /// Dizilişin dışındaki yerde oynayan varsa (dolu + boş yer 11'i aşarsa) ona en yakın boş yer düşer.</summary>
        private void DraftVacantFromShape()
        {
            var e = _my.Engine; int team = MyTeam;
            if (_my.Shape == null)
            {
                var s = new HashSet<string>(_draftSlot.Values);
                foreach (var g in e.Gaps(team)) s.Add(g.slot);
                foreach (var lp in e.Live(team)) if (lp.Used && !lp.OnPitch && lp.Rec != null && lp.Rec.Red && !lp.Gk) s.Add(lp.Slot);
                _my.Shape = s;
            }
            var occ = new HashSet<string>(_draftSlot.Values);
            _draftVacant = _my.Shape.Where(c => Lineup.IsPitchCode(c) && !occ.Contains(c)).OrderBy(c => Lineup.Order(c)).ToList();
            DraftTrimVacant(occ.FirstOrDefault(c => !_my.Shape.Contains(c)));
        }

        /// <summary>Dolu yerleri boş yer listesinden düşürür; dolu + boş yer 11'i aşıyorsa near yerine en yakın (aynı hat önce, sonra sütun) boş yerler düşer — Tactics sayfasındaki kadronun kuralı (Lineup.TrimVacant).</summary>
        private void DraftTrimVacant(string near)
        {
            var occ = new HashSet<string>(_draftSlot.Values);
            _draftVacant = _draftVacant.Where(v => Lineup.IsPitchCode(v) && !occ.Contains(v)).Distinct().ToList();
            var n = Lineup.Slot(near);
            while (_draftVacant.Count > 0 && occ.Count + _draftVacant.Count > 11)
            {
                string drop = _draftVacant[0]; int best = int.MaxValue;
                foreach (var v in _draftVacant) { var sv = Lineup.Slot(v); int d = n == null || sv == null ? Lineup.Order(v) : Math.Abs(sv.Row - n.Row) * 10 + Math.Abs(sv.Col - n.Col); if (d < best) { best = d; drop = v; } }
                _draftVacant.Remove(drop);
            }
        }

        /// <summary>Doldurulmamış sakatlık boşlukları (taslakta ve onaylı, motora henüz uygulanmamış değişikliğimle doldurulanlar hariç): yedek ancak bunlardan biri varsa boş yere girer.</summary>
        private List<(int playerId, string slot, bool gk)> OpenGaps()
        {
            var pendOut = new HashSet<int>(PendingMine(true).Where(c => c.Kind == GameSession.MatchCmdSub).Select(c => c.A));
            return _my.Engine.Gaps(MyTeam).Where(g => !_draftSubs.Any(sb => sb.outId == g.playerId) && !pendOut.Contains(g.playerId)).ToList();
        }

        /// <summary>Taktik penceresinin sahası Tactics sayfasınınkiyle aynı (karar): 604 × 720 (tac-pitch-lg), satırlar %11 … %93 (en üst satırın forması sahada kalsın), kartlar 108 px (tac-card-lg).</summary>
        private static readonly float[] TColX = { 10f, 30f, 50f, 70f, 90f }, TRowY = { 11f, 27.5f, 44f, 60.5f, 77f, 93f };

        private void OpenTactics()
        {
            if (_finished || Spec) return;
            if (!_paused) TogglePause();
            RewindToScreen();   // insan–yapay zekâ / tek oyunculu maç: motor ekranın anına kurulur — taslak ekrandaki kadrodan (motorun önden ürettiği, ekranın görmediği an pencereye sızmaz); değişiklik onaylanmazsa aynı maç birebir yeniden üretilir
            var e = _my.Engine; int team = MyTeam;
            _draftSlot = BaseSlots();   // motorun 11'i + onayladığım ama motora henüz uygulanmamış değişiklikler (pencere yeniden açılınca onaylanan kadro görünür — motorun kadrosu tek başına bekleyen değişikliği göstermez)
            _draftSubs = new List<(int, int)>();
            DraftVacantFromShape();   // oyuncu eksilince (kırmızı kart, sakatlık) dizilişi bozulmaz: yeri gri boş formayla kalır
            var tac = e.TacticOf(team) ?? (MyHome ? _my.Home.Tactic : _my.Away.Tactic); var pend = PendingTactic();   // bekleyen (sonraki sahiplikte uygulanacak) seçim varsa taslak ondan başlar
            _draftStyle = pend != null ? (TacticStyle)pend.A : tac.Style; _draftMent = pend != null ? (Mentality)pend.B : tac.Mentality;
            _draftPreset = -1;
            _draftUndo.Clear(); _draftLast = null;   // geri alma yalnız bu pencerede yapılanlar
            ShowTacticsModal();
        }

        private string ChangeLabel(IEnumerable<LineupEdit> edits)
        {
            string Name(int id) => Short(World.GetPlayer(id)?.Name ?? "?");
            string names = string.Join(", ", edits.Where(e => e.Kind != GameSession.MatchCmdMove)
                .Select(e => e.Kind == GameSession.MatchCmdSub ? $"{Name(e.B)} for {Name(e.A)}" : $"{Name(e.A)} off injured"));
            return names.Length == 0 ? "Position changes" : names;
        }

        private void PendingActions(VisualElement card, List<MatchCommandRecord> pending)
        {
            var groups = pending.Where(p => p.RequestId != Guid.Empty).GroupBy(p => p.RequestId)
                .Where(g => g.Any(p => p.Kind != GameSession.MatchCmdMove)).ToList();
            if (groups.Count == 0) return;
            var row = new ScrollView(ScrollViewMode.Horizontal);
            row.style.height = 42; row.style.flexShrink = 0; row.style.alignSelf = Align.Stretch;
            row.Add(new Label("Pending until play stops") { style = { alignSelf = Align.Center, marginRight = 10 } });
            foreach (var group in groups)
            {
                var id = group.Key;
                bool cancelling = Session.MatchCommandsFor(_my.Match).Any(c => c.ClubId == MyClub.Id &&
                    c.Kind == GameSession.MatchCmdCancel && c.RequestId == id);
                var label = ChangeLabel(group.Select(c => new LineupEdit(c.Kind, c.A, c.B)));
                var button = new Button(() =>
                {
                    if (CommandsLocked || _my.Engine.Done) return;
                    var reply = Boot.Send(new MatchLineupCommand { MatchKey = _my.Match.Key, Cancel = true,
                        Chain = StampChain(_my.Engine), RequestId = id });
                    if (!reply.Ok) { UIShell.Instance.Toast(reply.Message); return; }
                    ApplyNewCommands(_my);
                    UIShell.Instance.CloseModal(); OpenTactics();
                }) { text = (cancelling ? "Cancelling · " : "Cancel · ") + label };
                button.AddToClassList("tool-btn");
                button.tooltip = "Cancel this group and its linked position changes. Confirm or undo new edits first.";
                button.SetEnabled(!cancelling && !CommandsLocked && _draftUndo.Count == 0);
                row.Add(button);
            }
            card.Add(row);
        }

        private void ShowTacticsModal()
        {
            var e = _my.Engine; int team = MyTeam; var live = e.Live(team).ToList();
            _mTargets.Clear(); _mGhost = null; _mDragId = -1; _mDragging = false;
            CloseDraftSlotMenu(); CloseDraftFormationMenu();
            { var snap = DraftSnap(); if (_draftLast.HasValue && _draftLast.Value.key != snap.key) _draftUndo.Add(_draftLast.Value); _draftLast = snap; }   // taslak değiştiyse önceki hal geri alma yığınına
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.AddToClassList("wide"); card.style.width = 1460; _mRoot = card;   // saha 624 (Tactics sayfasındaki ölçü) + yedek tablosu (Tactics sütunları, ~760)
            card.RegisterCallback<PointerDownEvent>(ev => { if (_mSlotPop != null && !InDd(ev.target)) CloseDraftSlotMenu(); if (_mFormPop != null && !IsInside(ev.target as VisualElement, _mFormBtn)) CloseDraftFormationMenu(); }, TrickleDown.TrickleDown);   // menü dışına tıklayınca kapanır (menüler pencerenin katmanında, kartın dışındadır)
            var t = new Label("TACTICS & SUBS — " + MyClub.DisplayName.ToUpperInvariant()); t.AddToClassList("modal-title"); card.Add(t);
            // Üst şerit: stil, mentalite, INSTRUCTIONS, kalan değişiklik
            var top = new VisualElement(); top.AddToClassList("row"); top.style.alignItems = Align.Center; top.style.marginBottom = 8; top.style.alignSelf = Align.Stretch;
            var styles = Tactic.Styles.Select(Tactic.StyleLabel).ToList(); var ments = Tactic.Mentalities.Select(Tactic.MentalityLabel).ToList();
            // Diziliş: hazır dizilişlerden biri seçilince sahadaki oyuncular (taslak) yeni yerlere en uygun biçimde dağıtılır (kaleci kalede kalır; eksik adam varsa en zayıf yer boş kalır);
            // gönderim yine CONFIRM ile, her oyuncu için bir mevki komutu (aynı sahiplikte uygulanır) — Tactics sayfası GO TO MATCH'ten sonra kilitli olduğundan diziliş değişikliği buradan
            void Refresh() => card.schedule.Execute(() => { UIShell.Instance.CloseModal(); ShowTacticsModal(); });
            Label TopLbl(string txt) { var l = new Label(txt) { pickingMode = PickingMode.Ignore }; l.style.flexShrink = 0; return l; }   // üst şerit taşarsa etiketler ve düğme büzülmez (diziliş düğmesinin yazısı kayboluyordu)
            // Hazır taktikler: kulübün üç taktik yuvası (Tactics sayfasındaki 1 · 2 · 3 düğmeleri; oynanan / seçilen sarı). Tıklanınca taslak o taktiğe geçer — sahadaki oyuncular yuvanın dizilişine oturur
            // (yuvada kendi yeri olan oraya, kalanlar en uygun yere), stil ve mentalite yuvanınki olur; gönderim yine CONFIRM ile. Aşinalık kulübün o seçeneklerdeki birleşik puanıdır (oynanan diziliş + stil + mentalite; elle değişimde de aynı hesap),
            // talimatları 3–5 dakikada yerleşir. Kurulmamış yuva "+" ve kapalı.
            {
                var pres = new VisualElement(); pres.AddToClassList("row"); pres.AddToClassList("mp-presets");
                int shownPre = _draftPreset >= 0 ? _draftPreset : CurrentPreset();
                for (int i = 0; i < MyClub.Tactics.Length; i++)
                {
                    int k = i; var pt = e.PresetTactic(team, k); var ct = MyClub.Tactics[k];
                    var b = new Button(() => { if (LoadDraftPreset(k)) Refresh(); }) { text = pt == null ? "+" : (k + 1).ToString() };
                    b.AddToClassList("tac-slot"); if (k == shownPre) b.AddToClassList("active"); b.SetEnabled(pt != null);
                    b.tooltip = pt == null ? $"Tactic {k + 1} — not set up" : $"Tactic {k + 1}: {Tactic.StyleLabel(pt.Style)} · {Tactic.MentalityLabel(pt.Mentality)} · {MyClub.Familiarity.FormationLabel(ct?.Lineup)} · familiarity {TacticFamiliarity.Label(MyClub.Familiarity.Combined(MyClub.Familiarity.IndexOf(ct?.Lineup), pt.Style, pt.Mentality)).ToLowerInvariant()}";
                    if (i == MyClub.Tactics.Length - 1) b.style.marginRight = 0;
                    pres.Add(b);
                }
                top.Add(pres);
            }
            top.Add(TopLbl("Formation"));
            // Diziliş: Tactics sayfasındaki menü (üstüne gelinen dizilişin mini şeması sağda); seçilince taslak yeni şekle oturtulur, gönderim CONFIRM ile
            var curForm = DraftFormationName();
            var formBtn = new VisualElement(); formBtn.AddToClassList("form-btn"); formBtn.style.width = 118; formBtn.style.flexShrink = 0; formBtn.style.marginLeft = 6; formBtn.style.marginRight = 10; formBtn.tooltip = "Formation — the players on the pitch are re-fitted to the new shape; sent with CONFIRM";
            var formTxt = new Label(curForm ?? "Custom"); formTxt.AddToClassList("form-btn-text"); formBtn.Add(formTxt);
            var formArrow = new VisualElement { pickingMode = PickingMode.Ignore }; formArrow.AddToClassList("form-btn-arrow"); formArrow.style.backgroundImage = new StyleBackground(TacticsPage.ArrowTexture()); formBtn.Add(formArrow);
            formBtn.RegisterCallback<PointerDownEvent>(ev => { if (ev.button != 0) return; ev.StopPropagation(); if (_mFormPop != null) CloseDraftFormationMenu(); else OpenDraftFormationMenu(formBtn, curForm, Refresh); });
            top.Add(formBtn);
            top.Add(TopLbl("Style"));
            var ddS = new DropdownField(styles, styles.IndexOf(Tactic.StyleLabel(_draftStyle))); ddS.AddToClassList("years-dd"); ddS.AddToClassList("tac-dd"); ddS.style.width = 180; ddS.style.flexShrink = 0; ddS.style.marginLeft = 6; ddS.style.marginRight = 10; top.Add(ddS);
            // Stil / mentalite / diziliş değişince pencere yeniden kurulur: PENDING CHANGES listesi ve CONFIRM düğmesi (değişiklik yoksa kapalı) güncel kalır
            ddS.RegisterValueChangedCallback(_ => { if (ddS.index >= 0) { _draftStyle = Tactic.Styles[ddS.index]; Refresh(); } });
            top.Add(TopLbl("Mentality"));
            var ddM = new DropdownField(ments, ments.IndexOf(Tactic.MentalityLabel(_draftMent))); ddM.AddToClassList("years-dd"); ddM.AddToClassList("tac-dd"); ddM.style.width = 150; ddM.style.flexShrink = 0; ddM.style.marginLeft = 6; top.Add(ddM);
            ddM.RegisterValueChangedCallback(_ => { if (ddM.index >= 0) { _draftMent = Tactic.Mentalities[ddM.index]; Refresh(); } });
            var insBtn = new Button(() => { UIShell.Instance.CloseModal(); ShowInstructionsModal(ShowTacticsModal); }) { text = "INSTRUCTIONS" };   /* talimat penceresi kapanınca (APPLY / DISCARD) bu pencereye taslak olduğu gibi dönülür — değişiklikler, mevkiler, stil kaybolmaz */ insBtn.AddToClassList("tool-btn"); insBtn.style.marginLeft = 12; insBtn.style.flexShrink = 0; top.Add(insBtn);
            var pendU = PendingMine(true);   // onaylanmış, motora henüz uygulanmamış değişikliklerim: taslak onların üstüne kuruludur (OpenTactics)
            var pendIn = new HashSet<int>(pendU.Where(c => c.Kind == GameSession.MatchCmdSub).Select(c => c.B)); var pendOut = new HashSet<int>(pendU.Where(c => c.Kind != GameSession.MatchCmdMove).Select(c => c.A));
            int subsLeft = SubsLeftNow;
            int stopsLeft = e.SubWindowsLeft(team) - ((DraftSubCount > 0 || pendU.Any(c => c.Kind == GameSession.MatchCmdSub)) && !AtBreak && !e.WindowOpen(team) ? 1 : 0);   // taslaktaki değişiklikler tek duraklama (birlikte onaylanır); devre arasında duraklama harcanmaz
            var subsLbl = new Label($"Subs left: {subsLeft} · Stoppages left: {Math.Max(0, stopsLeft)}"); subsLbl.AddToClassList("muted"); subsLbl.style.marginLeft = 16; subsLbl.style.flexShrink = 0;
            subsLbl.tooltip = "Available after planned changes. Changes during a break do not use a stoppage.";
            top.Add(subsLbl);
            card.Add(top);
            PendingActions(card, pendU);

            // Gövde: saha (624 — Tactics sayfasındaki LINEUP paneliyle aynı) · sağda yedek tablosu, altında bekleyen değişiklikler
            var cols = new VisualElement(); cols.AddToClassList("row"); cols.style.alignItems = Align.FlexStart; cols.style.alignSelf = Align.Stretch;
            var pw = Widget("ON THE PITCH", out var pb, 0f); pw.style.width = 624; pw.style.flexShrink = 0;
            var pitch = new VisualElement(); pitch.AddToClassList("tac-pitch"); pitch.AddToClassList("tac-pitch-lg"); _mPitch = pitch;
            foreach (var cls in new[] { "tac-half", "tac-circle", "tac-box-top", "tac-box-bottom", "tac-six-top", "tac-six-bottom" }) { var l = new VisualElement(); l.AddToClassList(cls); l.pickingMode = PickingMode.Ignore; pitch.Add(l); }
            var bySlot = SlotMap(_draftSlot);
            var vac = new HashSet<string>(_draftVacant);
            var xs = DraftCardPositions(bySlot.Keys.Concat(vac));   // boş yerler de sayılır: kartlar yerinde kalır
            var gapSlots = new HashSet<string>(e.Gaps(team).Where(g => !_draftSubs.Any(sb => sb.outId == g.playerId) && !pendOut.Contains(g.playerId)).Select(g => g.slot));   // sakatlıkla boşalan yerler: sürüklemeden de görünür, turuncu halka
            foreach (var slot in Lineup.Pitch)
            {
                VisualElement el;
                if (bySlot.TryGetValue(slot.Code, out int pid))
                {
                    var p = World.GetPlayer(pid); var lp = live.FirstOrDefault(x => x.PlayerId == pid);
                    el = DraftCard(p, slot, lp, _draftSubs.Any(sb => sb.inId == pid) || pendIn.Contains(pid));
                }
                else if (vac.Contains(slot.Code)) el = DraftVacant(slot, gapSlots.Contains(slot.Code));   // dizilişin boş yeri: Tactics sayfasındaki gri boş forma
                else { el = DraftEmpty(slot); if (gapSlots.Contains(slot.Code)) { el.AddToClassList("gap"); el.tooltip = "Vacant after an injury — drop a substitute here"; } }
                el.style.position = UnityEngine.UIElements.Position.Absolute;
                el.style.left = new Length((bySlot.ContainsKey(slot.Code) || vac.Contains(slot.Code)) && xs.TryGetValue(slot.Code, out var px) ? px : TColX[slot.Col], LengthUnit.Percent);
                el.style.top = new Length(TRowY[slot.Row], LengthUnit.Percent);
                el.style.translate = new Translate(new Length(-50, LengthUnit.Percent), new Length(-50, LengthUnit.Percent));
                pitch.Add(el);
            }
            pb.Add(pitch);
            pb.Add(TacticsPage.XiAveragesRow(bySlot.Select(kv => (p: World.GetPlayer(kv.Value), slot: Lineup.Slot(kv.Key))).Where(t => t.p != null && t.slot != null).ToList()));   // sahanın altında taslaktaki on birin ortalama yıldızı ve yaşı (Tactics sayfasındaki satır)
            cols.Add(pw);

            // Sağ sütun: yedekler — Tactics sayfasının kadro tablosunun sütunları LAST 5'e kadar (PKD · INF · NAME · POS · CA · PA · CON · SHP · MOR · LAST 5; karar: yalnız ad ve mevki yetmiyordu) — altında bekleyen değişiklikler
            var rightCol = new VisualElement(); rightCol.style.flexGrow = 1; rightCol.style.flexBasis = 0; rightCol.style.minWidth = 0;
            var bw = Widget("BENCH", out var bb, 0f); bw.style.marginRight = 0;
            var offIds = new HashSet<int>(_draftSubs.Select(sb => sb.outId).Concat(pendOut.Where(id => live.Any(x => x.PlayerId == id && x.OnPitch)))); var inIds = new HashSet<int>(_draftSubs.Select(sb => sb.inId).Concat(pendIn));
            var bench = new List<(Player p, string badge, double con, bool inactive)>();
            foreach (var lp in live.Where(x => !x.OnPitch && !x.Used && !inIds.Contains(x.PlayerId)).OrderBy(x => Lineup.Order(x.Slot)))
            {
                var p = World.GetPlayer(lp.PlayerId); if (p == null) continue;
                bench.Add((p, lp.Slot, p.Condition, false));
            }
            foreach (int oid in offIds) { var p = World.GetPlayer(oid); var lp = live.FirstOrDefault(x => x.PlayerId == oid); if (p != null) bench.Add((p, "OFF", lp != null ? ShownEnergy(lp) : p.Condition, true)); }
            foreach (var lp in live.Where(x => !x.OnPitch && x.Used).OrderBy(x => x.Rec.OffSecond))
            {
                var p = World.GetPlayer(lp.PlayerId); if (p == null) continue;
                bench.Add((p, $"{(lp.Rec.Red ? "sent off" : lp.Rec.Injury != null ? "injured" : "off")} {lp.Rec.OffSecond / 60 + 1}'", ShownEnergy(lp), true));
            }
            bb.Add(DraftBenchTable(bench));
            rightCol.Add(bw);

            var cw = Widget("PENDING CHANGES", out var cb, 0f); cw.style.marginRight = 0; cw.style.marginTop = 8;
            var changes = DraftChanges(live);
            if (changes.Count == 0) { var none = new Label("No changes yet."); none.AddToClassList("muted"); none.style.fontSize = 11; cb.Add(none); }
            foreach (var ch in changes) { var l = new Label("•  " + ch); l.style.fontSize = 12; l.style.marginBottom = 4; l.style.whiteSpace = WhiteSpace.Normal; cb.Add(l); }
            rightCol.Add(cw);
            cols.Add(rightCol);
            card.Add(cols);

            var actions = new VisualElement(); actions.AddToClassList("row"); actions.AddToClassList("modal-actions"); actions.style.marginTop = 12;
            var confirm = new Button(ConfirmDraft) { text = "CONFIRM CHANGES  ▶", tooltip = changes.Count > 0 ? "Send the changes to the pitch" : "Nothing changed yet" }; confirm.AddToClassList("setup-btn"); confirm.AddToClassList("compact"); confirm.SetEnabled(changes.Count > 0); actions.Add(confirm);   // değişiklik yoksa kapalı (soluk)
            var discard = new Button(() => UIShell.Instance.CloseModal()) { text = "DISCARD" }; discard.AddToClassList("tool-btn"); discard.style.marginLeft = 10; discard.style.height = 32; actions.Add(discard);   // taslak atılır, pencere kapanır (CONFIRM de kapatır; ayrıca CLOSE yok)
            int nu = _draftUndo.Count;
            var undo = new Button(DraftUndo) { text = nu > 0 ? $"UNDO  ({nu})" : "UNDO", tooltip = nu > 0 ? $"Undo the last change — {nu} since you opened this window" : "Nothing to undo — moves, substitutions, formation, style and mentality changes in this window can be undone one by one" };
            undo.AddToClassList("tool-btn"); undo.style.marginLeft = 10; undo.style.height = 32; undo.SetEnabled(nu > 0); actions.Add(undo);   // DISCARD'ın yanında: pencere açıldığından beri yapılanları sondan başa birer birer
            card.Add(actions);
            UIShell.Instance.ShowModal(card, changes.Count == 0);   // onaylanmamış değişiklik varken Esc / dışarı tık kapatmaz (taslak yanlışlıkla atılmasın): CONFIRM ya da DISCARD'la kapanır
        }

        /// <summary>Bekleyen değişikliklerin listesi (okunur): değişiklikler, mevki taşımaları, stil / mentalite.</summary>
        /// <summary>Taslaktaki sahanın diziliş adı (yer kümesi hazır dizilişlerden birine eşitse; değilse null = Custom).</summary>
        private string DraftFormationName()
        {
            var occ = new HashSet<string>(_draftSlot.Values.Concat(_draftVacant));   // dolu + boş yerler (eksik adamla da diziliş adı korunur)
            foreach (var (name, slots) in MyFormations) if (occ.Count == slots.Length && slots.All(occ.Contains)) return name;
            return null;
        }

        /// <summary>Taslağı hazır dizilişe geçirir — sahadaki oyuncular değişmez: kaleci kalede kalır, saha oyuncuları yeni yerlere yerdeki güç toplamı en büyük olacak biçimde dağılır (Lineup.Refit — Tactics
        /// sayfasındaki diziliş değişimiyle aynı hesap). Oyuncu yerden azsa (kırmızı kart) en zayıf kalan yer boş kalır. Gönderim CONFIRM ile, değişen her oyuncuya bir mevki komutu.</summary>
        private void ApplyDraftFormation(string formation)
        {
            var preset = MyFormations.FirstOrDefault(f => f.name == formation); if (preset.slots == null) return;
            var next = Lineup.Refit(World, _draftSlot.ToList(), preset.slots);
            foreach (var kv in next) _draftSlot[kv.Key] = kv.Value;
            _draftVacant = preset.slots.Where(Lineup.IsPitchCode).ToList(); DraftTrimVacant(null);   // dizilişin oyuncusuz kalan yerleri gri boş forma
        }

        /// <summary>Taslağı hazır taktiğe (kulübün k. yuvası) geçirir — sahadaki oyuncular değişmez: stil ve mentalite yuvanınki; oyuncular yuvanın dizilişine oturur — yuvada kendi yeri olan (ve sahada olan)
        /// oyuncu o yere, kalanlar kalan yerlere yerdeki güç toplamı en büyük olacak biçimde (Lineup.Refit — Tactics sayfasındaki yuva değişimiyle aynı hesap); kaleci kalede kalır; adam eksikse en zayıf kalan
        /// yer boş kalır. false: yuva kurulmamış.</summary>
        private bool LoadDraftPreset(int k)
        {
            var pt = _my.Engine.PresetTactic(MyTeam, k); var lu = k >= 0 && k < MyClub.Tactics.Length ? MyClub.Tactics[k]?.Lineup : null;
            if (pt == null || lu == null) return false;
            _draftPreset = k; _draftStyle = pt.Style; _draftMent = pt.Mentality;
            var shape = lu.ShapeCodes.Where(Lineup.IsPitchCode).ToList();
            var next = Lineup.Refit(World, _draftSlot.ToList(), shape, id => { string c = lu.SlotOf(id); return Lineup.IsPitchCode(c) ? c : null; });
            foreach (var kv in next) _draftSlot[kv.Key] = kv.Value;
            _draftVacant = shape; DraftTrimVacant(null);   // yuvanın dizilişinin oyuncusuz kalan yerleri gri boş forma
            return true;
        }

        private List<string> DraftChanges(List<LivePlayer> live)
        {
            var list = new List<string>();
            foreach (var (outId, inId) in _draftSubs) list.Add(inId == WithdrawMark ? $"{Short(World.GetPlayer(outId)?.Name ?? "?")} off injured — no replacement" : $"{Short(World.GetPlayer(inId)?.Name ?? "?")} on for {Short(World.GetPlayer(outId)?.Name ?? "?")}");
            var baseSlot = BaseSlots();   // motorun 11'i + motora henüz uygulanmamış onaylı değişikliklerim: taslak bunun üstüne kurulu
            string EntryOf(int outId) => baseSlot.TryGetValue(outId, out var s) ? s : live.FirstOrDefault(x => x.PlayerId == outId)?.Slot;   // giren çıkanın yerine girer (boşlukta sakatın eski yeri)
            foreach (var kv in _draftSlot)
            {
                string from = baseSlot.TryGetValue(kv.Key, out var bs) ? bs : _draftSubs.Any(sb => sb.inId == kv.Key) ? EntryOf(_draftSubs.First(sb => sb.inId == kv.Key).outId) : null;
                if (from != null && from != kv.Value) list.Add($"{Short(World.GetPlayer(kv.Key)?.Name ?? "?")}: {from} → {kv.Value}");
            }
            var tac = _my.Engine.TacticOf(MyTeam); var pend = PendingTactic();
            var curS = pend != null ? (TacticStyle)pend.A : tac?.Style; var curM = pend != null ? (Mentality)pend.B : tac?.Mentality;
            var prT = _draftPreset >= 0 && _draftPreset != CurrentPreset() ? _my.Engine.PresetTactic(MyTeam, _draftPreset) : null;
            if (prT != null) { list.Add($"Tactic {_draftPreset + 1}: {Tactic.StyleLabel(prT.Style)} / {Tactic.MentalityLabel(prT.Mentality)}"); curS = prT.Style; curM = prT.Mentality; }   // hazır taktiğe geçiş: stil / mentalite ondan sayılır
            if (tac != null && (_draftStyle != curS || _draftMent != curM)) list.Add($"{Tactic.StyleLabel(_draftStyle)} / {Tactic.MentalityLabel(_draftMent)}");
            return list;
        }

        // Aynı mevkileri kullanan değişikliklerin tamamı tek işlem. Bağımsız gruplar ayrı sonuç alır.
        private List<LineupEdit[]> DraftGroups()
        {
            var slots = BaseSlots();
            foreach (var gap in _my.Engine.Gaps(MyTeam)) slots[gap.playerId] = gap.slot;
            var operations = new List<(LineupEdit edit, string from, string to)>();
            foreach (var (outId, inId) in _draftSubs)
            {
                if (!slots.TryGetValue(outId, out var slot)) return null;
                slots.Remove(outId);
                bool off = inId == WithdrawMark;
                if (!off) slots[inId] = slot;
                operations.Add((new LineupEdit(off ? GameSession.MatchCmdWithdraw : GameSession.MatchCmdSub, outId, off ? 0 : inId), slot, slot));
            }
            foreach (var kv in _draftSlot.OrderBy(x => x.Key))
            {
                if (!slots.TryGetValue(kv.Key, out var slot)) return null;
                if (slot == kv.Value) continue;
                int index = Array.FindIndex(Lineup.Pitch, p => p.Code == kv.Value);
                if (index < 0) return null;
                operations.Add((new LineupEdit(GameSession.MatchCmdMove, kv.Key, index), slot, kv.Value));
            }
            var result = new List<LineupEdit[]>();
            while (operations.Count > 0)
            {
                var connected = new HashSet<string> { operations[0].from };
                int previous;
                do
                {
                    previous = connected.Count;
                    foreach (var op in operations)
                        if (connected.Contains(op.from) || connected.Contains(op.to))
                        { connected.Add(op.from); connected.Add(op.to); }
                } while (connected.Count != previous);
                result.Add(operations.Where(op => connected.Contains(op.from)).Select(op => op.edit).ToArray());
                operations.RemoveAll(op => connected.Contains(op.from));
            }
            return result;
        }

        private void ConfirmDraft()
        {
            var e = _my.Engine; int team = MyTeam;
            if (CommandsLocked) { UIShell.Instance.Toast(LockedMessage); UIShell.Instance.CloseModal(); return; }   // kilit adım: EXIT sonrası komut yok
            if (_draftSlot.Count > 0 && !_draftSlot.ContainsValue("GK")) { UIShell.Instance.Toast("Someone has to go in goal."); return; }   // kale boş onaylanmaz (pencere açık kalır)
            int toPreset = _draftPreset >= 0 && _draftPreset != CurrentPreset() ? _draftPreset : -1;   // hazır taktiğe geçiş (komutlar gitmeden önce bakılır)
            string summary = string.Join("; ", DraftChanges(e.Live(team).ToList()));
            RewindToScreen();   // pencere açılırken kurulmuştu (OpenTactics); arada motor ilerlediyse yine ekranın anına — onay ekranın sıradaki sahipliğine
            // Bu onayın bütün komutları tek sahiplikte, kayıt sırasıyla: motorun sıradaki sahipliği, ama motora henüz uygulanmamış önceki değişikliklerimin sahipliğinden önce değil (yeniden kurmadan sonra
            // önceki onayın komutu ileride kalabilir: yenisi ondan önce uygulanırsa — ör. bekleyen girenin yerine başka yedek — sıra bozulurdu)
            int stamp = StampChain(e); foreach (var pc in PendingMine(true)) stamp = Math.Max(stamp, pc.Chain);
            LogCmd($"CONFIRM chain {stamp} (engine {ClockText(e.Report, e.Time, true)}, chain {e.CurrentChain}): {summary}");   // maç kaydı: ne onaylandı, hangi sahipliğe damgalandı, motor o an nerede
            var groups = DraftGroups();
            if (groups == null) { UIShell.Instance.Toast("The line-up has changed. Review the positions."); return; }
            int moves = 0;
            var errors = new List<string>();
            foreach (var group in groups)
            {
                var r = Boot.Send(new MatchLineupCommand { MatchKey = _my.Match.Key, Chain = stamp, Edits = group });
                if (!r.Ok) errors.Add(ChangeLabel(group) + " — " + r.Message);
                else moves += group.Count(x => x.Kind == GameSession.MatchCmdMove);
            }
            ApplyNewCommands(_my);
            var tac = e.TacticOf(team); var pendT = PendingTactic();
            var curS = pendT != null ? (TacticStyle)pendT.A : tac?.Style; var curM = pendT != null ? (Mentality)pendT.B : tac?.Mentality;
            string presetNote = "";
            var prT = toPreset >= 0 ? e.PresetTactic(team, toPreset) : null;
            if (prT != null)
            {   // hazır taktik: stil / mentalite / aşinalık yuvadan (talimatlar 3–5 dk sonra); ardından taslakta ayrıca değiştirilmiş stil / mentalite varsa olağan komut
                long prior = InstructionDraft(e, team, out _);
                long wanted = prT.PackInstructions();
                var r = Boot.Send(new MatchTacticCommand { MatchKey = _my.Match.Key, Chain = stamp, Preset = toPreset });
                if (!r.Ok) errors.Add(r.Message);
                else
                {
                    presetNote = $"Tactic {toPreset + 1} sent";   // karar: saat ve dakika yok
                    if (prior == wanted) presetNote += " · Instructions unchanged";
                    else if (tac != null && wanted == tac.PackInstructions())
                        presetNote += prior >= 0 ? " · Pending instructions cancelled" : " · Instructions unchanged";
                    else presetNote += prior >= 0 ? " · Replaces the pending instructions" : " · Instructions follow";
                    presetNote += "\n";
                    ApplyNewCommands(_my); curS = prT.Style; curM = prT.Mentality;
                }
            }
            if (tac != null && (_draftStyle != curS || _draftMent != curM))
            {
                var r = Boot.Send(new MatchTacticCommand { MatchKey = _my.Match.Key, Chain = stamp, Style = (int)_draftStyle, Mentality = (int)_draftMent });
                if (!r.Ok) UIShell.Instance.Toast(r.Message); else ApplyNewCommands(_my);
            }
            _my.Shape = new HashSet<string>(_draftSlot.Values.Concat(_draftVacant));   // sonraki açılışta boş yerler bu dizilişten
            RefreshLists(); RefreshBench(); RefreshBarLabels(); _scene.Update(_clock, 0); ApplyScene();
            int nSub = DraftSubCount, nOff = _draftSubs.Count - nSub;
            if (errors.Count > 0) UIShell.Instance.Toast(presetNote + string.Join("\n", errors));
            else UIShell.Instance.Toast(presetNote + $"{nSub} substitution{(nSub == 1 ? "" : "s")}, " + (nOff > 0 ? $"{nOff} off injured, " : "") + $"{moves} position change{(moves == 1 ? "" : "s")} — {(AtBreak ? "at the break" : nSub + nOff > 0 ? "pending until the next eligible stoppage" : "from the next possession")}");
            UIShell.Instance.CloseModal();
        }

        /// <summary>Sahadaki taslak kartı: yer kodu (mevki grubunun rengi), ad, canlı puan ve enerji; giren oyuncuda "IN" işareti; sarı kartlıda ad satırının sağında sarı kart, bu maçta sakatlananda
        /// orada turuncu artı (ikisi birden varsa artı kartın solunda), oyuna sonradan girende solunda giriş / çıkış oku. Sürüklenir; tık → oyuncu sayfası.</summary>
        private VisualElement DraftCard(Player p, PitchSlot slot, LivePlayer lp, bool comingOn)
        {
            var card = new VisualElement(); card.AddToClassList("tac-card"); card.AddToClassList("tac-card-lg"); card.AddToClassList(SquadPage.SlotGroupClass(slot.Code)); if (comingOn) card.AddToClassList("mp-draft-in");
            bool kits = Kits.Available;   // forma: maçta giyilen (ev sahibiysek iç saha, deplasmandaysak deplasman); numara formada
            var head = new VisualElement(); head.AddToClassList("tac-card-head");
            var code = new Label(kits ? slot.Code : $"{(Num(p) > 0 ? Num(p) + " · " : "")}{slot.Code}"); code.AddToClassList("tac-card-code"); head.Add(code);
            IjcTag(head, p);
            head.Add(DraftDdButton(slot.Code));   // ▾: bu yerde oynayabilecekler (sahadakiler yer değiştirir, yedekler girer) — Tactics sayfasındaki menünün maç içi karşılığı
            card.Add(head);
            var name = new Label(Short(p.Name)); name.AddToClassList("tac-card-name"); card.Add(name);
            // sarı kart (gösterim saatinde gördüyse) ve sakatlık artısı (bu maçta sakatlandıysa; ikisi birden varsa artı kartın solunda) ad satırının sağında, oyuna sonradan girdiyse giriş / çıkış oku solunda — maç boyunca
            bool yel = _dotYellow.Contains(p.Id), sub = _subIn.ContainsKey(p.Id), inj = _dotInjured.Contains(p.Id);
            if (yel) { var cm = new VisualElement { pickingMode = PickingMode.Ignore }; cm.AddToClassList("mp-cardmark"); cm.AddToClassList("yel"); card.Add(cm); }
            if (inj) { var im = InjuryMark(); im.AddToClassList("on"); if (yel) im.AddToClassList("by-card"); card.Add(im); }
            if (yel || inj) name.style.paddingRight = yel && inj ? 34 : 18;   // yalnız arayüz: işaretlerin genişliği kadar
            if (sub) { var sm = MatchIcons.SubArrows(14f); sm.AddToClassList("mp-submark"); card.Add(sm); name.style.paddingLeft = 19; }
            // Tactics sayfasındaki kart gibi adın altında oyuncunun bu yerdeki yıldızı, yıldızın altında canlı puan rozeti (bu taslakta giren oyuncuda mavi "IN"; çerçevesi de mavi — mp-draft-in), altta enerji çubuğu
            double energy = lp != null && lp.OnPitch ? ShownEnergy(lp) : p.Condition;
            var (bestPos, bestOvr) = PositionFit.BestAtSlot(p, slot);
            // yıldız ve canlı puan tek satırda (kart kısa kalır: üstündeki forma bir üst satırın kartına değmesin)
            var srow = new VisualElement { pickingMode = PickingMode.Ignore }; srow.AddToClassList("mp-dcard-row");
            var stars = MakeStars(StarRating.FromOvr(bestOvr), false, 9); stars.AddToClassList("tac-card-stars"); stars.pickingMode = PickingMode.Ignore; srow.Add(stars);
            double rating = lp != null && lp.OnPitch ? (_finished ? lp.Rec.Rating : lp.Rec.RatingAt(_clock / Math.Max(1.0, _my.Engine.Report.TotalSeconds > 0 ? _my.Engine.Report.TotalSeconds : 5600))) : 0;
            var rt = new Label(comingOn ? "IN" : rating.ToString("0.0")) { pickingMode = PickingMode.Ignore }; rt.AddToClassList("mp-frating");
            if (comingOn) rt.style.backgroundColor = new Color(0.20f, 0.45f, 0.75f); else RatingStyle(rt, rating); srow.Add(rt);
            card.Add(srow);
            var en = new VisualElement(); en.AddToClassList("mp-fenergy"); en.style.width = new Length((float)Math.Max(0, Math.Min(100, energy)), LengthUnit.Percent); en.style.backgroundColor = energy >= 70 ? AttrHigh : energy >= 45 ? AttrMid : AttrLow; card.Add(en);
            card.tooltip = $"{p.Name} · {PositionFormat.Fm(p.Position, p.AltPositions)} · {slot.Title}\n{StarRating.FromOvr(bestOvr):0.0}★ here · condition {SuperLig.Core.Sim.Fitness.ConditionText((int)Math.Round(energy)).ToLowerInvariant()}\nDrag to another spot or onto a team-mate · click: player page";
            if (kits) Kits.OnCard(card, Kits.Shirt(World, MyClub, MyTeam == 1, LineupKit, Num(p)), LineupKit, LineupKitOverlap);   // en son: üst şeridin üstünde
            DraftDraggable(card, p, slot.Code); PlayerMenu.AttachArea(card, p);
            _mTargets.Add((card, slot.Code));
            return card;
        }

        /// <summary>Dizilişin boş yeri: Tactics sayfasındaki gri boş forma kartı (yer kodu, ▾, "–"; oyuncu kartıyla aynı boy). Sahadaki oyuncu buraya taşınınca eski yeri boş kalır; sakatlık boşluğu açıksa yedek buraya girer.</summary>
        private VisualElement DraftVacant(PitchSlot slot, bool gap)
        {
            var card = new VisualElement(); card.AddToClassList("tac-card"); card.AddToClassList("tac-card-lg"); card.AddToClassList("vacant");
            var head = new VisualElement(); head.AddToClassList("tac-card-head");
            var code = new Label(slot.Code); code.AddToClassList("tac-card-code"); head.Add(code);
            head.Add(DraftDdButton(slot.Code));
            card.Add(head);
            var name = new Label("–") { pickingMode = PickingMode.Ignore }; name.AddToClassList("tac-card-name"); card.Add(name);
            var pad = new VisualElement { pickingMode = PickingMode.Ignore }; pad.AddToClassList("mp-vacant-pad"); card.Add(pad);   // yıldız / puan satırı ve enerji çizgisinin yeri: kart oyuncu kartıyla aynı boyda
            if (Kits.Available) { var tex = TacticsPage.VacantKit(); if (tex != null) Kits.OnCard(card, Kits.Image(tex, LineupKit), LineupKit, LineupKitOverlap); }
            card.tooltip = gap ? $"{slot.Title} — empty after an injury\nDrop a substitute here, or move a player here" : $"{slot.Title} — empty\nDrag a player here, or pick one with ▾";
            _mTargets.Add((card, slot.Code));
            return card;
        }

        private VisualElement DraftEmpty(PitchSlot slot)
        {
            var box = new VisualElement(); box.AddToClassList("tac-empty");
            var dot = new VisualElement(); dot.AddToClassList("tac-empty-dot"); box.Add(dot);
            var code = new Label(slot.Code); code.AddToClassList("tac-empty-code"); box.Add(code);
            var st = new Label("") { pickingMode = PickingMode.Ignore }; st.AddToClassList("tac-empty-stars"); box.Add(st);   // sürüklerken: sürüklenen oyuncunun bu yerdeki yıldızı
            box.tooltip = slot.Title; _mTargets.Add((box, slot.Code));
            return box;
        }

        /// <summary>Yedekler tablosu: Tactics sayfasının kadro tablosunun sütunları LAST 5'e kadar — PKD · INF · NAME · POS · CA · PA · CON · SHP · MOR · LAST 5 (hücreler SquadPage sütunlarının
        /// makeCell / bindCell'iyle, liste görünümü olmadan: her satır sürüklenir ve bırakma hedefidir). PKD rozeti Tactics'teki gibi oyuncunun mevki grubunun renginde (S1…); CON maç içi enerji
        /// (yedekte kondisyon). Çıkan ("OFF") ve oynamış olanlar soluk, gri rozette neden ve dakika ("sent off 67'"), sürüklenmez.</summary>
        private VisualElement DraftBenchTable(List<(Player p, string badge, double con, bool inactive)> bench)
        {
            var box = new VisualElement(); box.AddToClassList("mp-bench");
            var rows = bench.Select(b => b.p).ToList();
            var con = new Dictionary<int, int>(); foreach (var b in bench) con[b.p.Id] = (int)Math.Round(b.con);
            var cols = new List<Column>
            {
                SquadPage.InfCol(rows),
                SquadPage.TextCol(rows, "name", "NAME", 150, p => p.Name),
                SquadPage.TextCol(rows, "pos", "POS", 96, p => PositionFormat.Fm(p.Position, p.AltPositions)),
                SquadPage.StarCol(rows, "ca", "CA", p => Knowledge.CaRange(World, MyClub, p), false, 80),
                PlayerCols.Pa(rows, 80),
                SquadPage.ConditionCol(rows, p => con.TryGetValue(p.Id, out var v) ? v : p.Condition),   // çubuklu gösterge
                SquadPage.SharpCol(rows),
                SquadPage.MoraleCol(rows),
                SquadPage.Last5Col(rows, 84, "LAST 5"),
            };
            VisualElement Holder(float w) { var h = new VisualElement(); h.AddToClassList("mp-bench-cell"); h.style.width = w; return h; }
            var head = new VisualElement(); head.AddToClassList("mp-bench-head");
            { var h = Holder(58); var l = new Label("PKD"); l.AddToClassList("hdr-cell"); l.AddToClassList("num"); h.Add(l); head.Add(h); }
            foreach (var c in cols) { var h = Holder(c.width.value); var l = c.makeHeader(); c.bindHeader(l); h.Add(l); head.Add(h); }
            box.Add(head);
            for (int i = 0; i < bench.Count; i++)
            {
                var (p, badgeText, cond, inactive) = bench[i];
                var row = new VisualElement(); row.AddToClassList("mp-bench-row"); if (i % 2 == 1) row.AddToClassList("alt"); if (inactive) row.AddToClassList("mp-draft-off");
                var pk = Holder(58); var badge = new Label(badgeText); badge.AddToClassList("slot-badge");
                if (inactive) { badge.AddToClassList("out"); badge.style.width = 56; badge.style.fontSize = 9; }
                else { badge.AddToClassList("bench"); badge.AddToClassList(PosClass(p.Position)); }   // Tactics sayfasındaki gibi: yedek rozeti oyuncunun mevki grubunun renginde
                pk.Add(badge); row.Add(pk);
                foreach (var c in cols)
                {
                    var h = Holder(c.width.value); var cell = c.makeCell(); c.bindCell(cell, i);
                    if (cell is Label || cell.ClassListContains("icon-cell") || cell.ClassListContains("last5")) cell.style.flexGrow = 1;
                    h.Add(cell); row.Add(h);
                }
                row.tooltip = inactive ? p.Name : $"{p.Name} · condition {SuperLig.Core.Sim.Fitness.ConditionText((int)Math.Round((double)cond)).ToLowerInvariant()}\nDrag onto a player on the pitch to bring him on · click: player page";
                if (!inactive) { DraftDraggable(row, p, null); _mTargets.Add((row, "B:" + p.Id)); }
                PlayerMenu.AttachArea(row, p);
                box.Add(row);
            }
            return box;
        }

        /// <summary>Tactics sayfasındaki sürükleme (hayalet kart, boş yerler görünür, hedef vurgusu); bırakınca taslak güncellenir ve pencere yeniden kurulur. Kaymadan bırakma → oyuncu sayfası.</summary>
        private void DraftDraggable(VisualElement el, Player p, string fromCode)
        {
            el.RegisterCallback<PointerDownEvent>(ev => { if (ev.button != 0 || InDd(ev.target)) return; _mDragId = p.Id; _mDragging = false; _mDownPos = ev.position; }, TrickleDown.TrickleDown);   // ▾ düğmesi sürükleme / tık başlatmaz
            el.RegisterCallback<PointerMoveEvent>(ev =>
            {
                if (_mDragId < 0) return;
                if (!_mDragging)
                {
                    if (((Vector2)ev.position - _mDownPos).magnitude < 5f) return;
                    _mDragging = true; el.CapturePointer(ev.pointerId);
                    _mGhost = new VisualElement { pickingMode = PickingMode.Ignore }; _mGhost.AddToClassList("tac-ghost"); _mGhost.AddToClassList("tac-ghost-lg");
                    var nm = new Label(Short(p.Name)); nm.AddToClassList("tac-ghost-name"); _mGhost.Add(nm);
                    _mRoot.Add(_mGhost); _mPitch?.AddToClassList("dragging");
                    CloseDraftSlotMenu(); CloseDraftFormationMenu(); DraftShowFit(p);   // sahadaki her yer sürüklenen oyuncunun o yerdeki yıldızına göre renklenir (Tactics sayfasıyla aynı: kırmızı < 2½ · turuncu 2½ · sarı 3 · yeşil 3½ · koyu yeşil 4+)
                    foreach (var kv in _mTargets) if (!kv.code.StartsWith("B:") && Lineup.Slot(kv.code) is PitchSlot sl) kv.el.style.left = new Length(TColX[sl.Col], LengthUnit.Percent);   // sütun düzeni: boş yerlerin halkaları açıkta
                }
                var local = _mRoot.WorldToLocal(ev.position);
                _mGhost.style.left = local.x - 54; _mGhost.style.top = local.y - 20;   // hayaletin yarısı (108 px)
                foreach (var (tg, _) in _mTargets) tg.EnableInClassList("drop-hover", Kits.Hit(tg, ev.position));
            }, TrickleDown.TrickleDown);
            el.RegisterCallback<PointerUpEvent>(ev =>
            {
                if (_mDragId < 0) return;
                int id = _mDragId; bool wasDrag = _mDragging;
                if (el.HasPointerCapture(ev.pointerId)) el.ReleasePointer(ev.pointerId);
                EndDraftDrag();
                if (!wasDrag) { el.schedule.Execute(() => OpenPlayer(p)); return; }
                string code = null;
                foreach (var (tg, c) in _mTargets) if (Kits.Hit(tg, ev.position)) { code = c; break; }
                if (code == null) return;
                string msg = DraftDrop(id, code);
                if (msg != null) { UIShell.Instance.Toast(msg); return; }
                el.schedule.Execute(() => { UIShell.Instance.CloseModal(); ShowTacticsModal(); });
            }, TrickleDown.TrickleDown);
            el.RegisterCallback<PointerCaptureOutEvent>(_ => { if (_mDragId >= 0) EndDraftDrag(); });
        }

        private static readonly string[] FitClasses = { "fit-s1", "fit-s2", "fit-s3", "fit-s4", "fit-s5" };
        private static string FitClass(double stars) => stars >= 3.5 ? "fit-s5" : stars >= 3.0 ? "fit-s4" : stars >= 2.5 ? "fit-s3" : stars >= 2.0 ? "fit-s2" : "fit-s1";
        private static string HalfStarText(double stars) => stars - Math.Floor(stars) >= 0.5 ? $"{(int)Math.Floor(stars)}½" : ((int)Math.Floor(stars)).ToString();
        private static bool InDd(IEventHandler t) { var v = t as VisualElement; while (v != null) { if (v.ClassListContains("dd-arrow")) return true; v = v.parent; } return false; }

        /// <summary>Sürükleme başlarken sahadaki her yer (boş halka ve dolu kart) sürüklenen oyuncunun o yerdeki yıldızına göre renklenir; boş halkanın üstünde yıldız sayısı yazar. Yedek satırları renklenmez.</summary>
        private void DraftShowFit(Player p)
        {
            if (p == null) return;
            foreach (var (t, code) in _mTargets)
            {
                if (code.StartsWith("B:") || !Lineup.IsPitchCode(code)) continue;
                double st = PositionFit.StarsAtSlot(p, code);
                t.AddToClassList(FitClass(st));
                var l = t.Q<Label>(className: "tac-empty-stars"); if (l != null) l.text = HalfStarText(st);
            }
        }

        private void DraftClearFit()
        {
            foreach (var (t, _) in _mTargets) { foreach (var c in FitClasses) t.RemoveFromClassList(c); var l = t.Q<Label>(className: "tac-empty-stars"); if (l != null) l.text = ""; }
        }

        private void EndDraftDrag()
        {
            _mDragId = -1; _mDragging = false;
            if (_mGhost != null) { _mGhost.RemoveFromHierarchy(); _mGhost = null; }
            _mPitch?.RemoveFromClassList("dragging");
            DraftClearFit();
            var xs = DraftCardPositions(_draftSlot.Values.Concat(_draftVacant));
            foreach (var kv in _mTargets) if (!kv.code.StartsWith("B:") && xs.TryGetValue(kv.code, out var px)) kv.el.style.left = new Length(px, LengthUnit.Percent);
            foreach (var (tg, _) in _mTargets) tg.EnableInClassList("drop-hover", false);
        }

        // ---------- Diziliş menüsü: solda hazır dizilişler, sağda üstüne gelinenin mini şeması (Tactics sayfasındaki menünün maç içi karşılığı; seçim taslağa işlenir) ----------
        private VisualElement _mFormPop, _mFormBtn;
        private static bool IsInside(VisualElement v, VisualElement root) { while (v != null) { if (v == root) return true; v = v.parent; } return false; }

        private void OpenDraftFormationMenu(VisualElement anchor, string cur, Action refresh)
        {
            CloseDraftFormationMenu(); CloseDraftSlotMenu();
            var layer = _mRoot?.parent; if (layer == null) return;
            _mFormBtn = anchor;
            var pop = new VisualElement(); pop.AddToClassList("form-pop"); _mFormPop = pop;
            var list = new VisualElement(); list.AddToClassList("form-list"); pop.Add(list);
            var preview = new VisualElement(); preview.AddToClassList("form-preview"); pop.Add(preview);
            var title = new Label(""); title.AddToClassList("form-preview-title"); preview.Add(title);
            VisualElement mini = null;
            void Show(string name, IEnumerable<string> codes) { title.text = name; if (mini != null) preview.Remove(mini); mini = TacticsPage.MiniFormation(codes); preview.Add(mini); }
            var allForms = MyFormations.ToList();   // hazır dizilişler + kulübün kayıtlı özel dizilişleri
            foreach (var (name, slots) in allForms)
            {
                var item = new Label(name); item.AddToClassList("form-item"); if (name == cur) item.AddToClassList("active");
                string nm = name; string[] sl = slots;
                item.RegisterCallback<MouseEnterEvent>(_ => Show(nm, sl));
                item.RegisterCallback<PointerDownEvent>(ev =>
                {
                    if (ev.button != 0) return; ev.StopPropagation();
                    CloseDraftFormationMenu();
                    if (nm == cur) return;
                    ApplyDraftFormation(nm); refresh();
                });
                list.Add(item);
            }
            var curDef = allForms.FirstOrDefault(f => f.name == cur);
            Show(curDef.name != null ? curDef.name : "Custom", curDef.slots != null ? curDef.slots : _draftSlot.Values.Concat(_draftVacant).ToArray());
            layer.Add(pop);
            const float W = 340f; float H = 8 + allForms.Count * 30 + 8;
            var a = layer.WorldToLocal(new Vector2(anchor.worldBound.xMin, anchor.worldBound.yMax));
            float pw = layer.resolvedStyle.width, ph = layer.resolvedStyle.height;
            float left = a.x, top = a.y + 4;
            if (!float.IsNaN(pw) && pw > 0 && left + W > pw - 8) left = Math.Max(8, pw - W - 8);
            if (!float.IsNaN(ph) && ph > 0 && top + H > ph - 8) { float above = layer.WorldToLocal(new Vector2(0, anchor.worldBound.yMin)).y - H - 4; top = above >= 0 ? above : Math.Max(8, ph - H - 8); }
            pop.style.left = left; pop.style.top = top; pop.style.width = W;
        }

        private void CloseDraftFormationMenu()
        {
            if (_mFormPop == null) return;
            _mFormPop.RemoveFromHierarchy(); _mFormPop = null; _mFormBtn = null;
        }

        // ---------- Yer menüsü (▾): maç içi taktik penceresinde, Tactics sayfasındaki "SWAP … WITH…" menüsünün karşılığı ----------
        private VisualElement _mSlotPop; private string _mSlotPopCode;

        /// <summary>▾ düğmesi: basınca o yerin menüsü açılır (sürükleme başlatmaz — DraftDraggable "dd-arrow" sınıfını atlar).</summary>
        private VisualElement DraftDdButton(string code)
        {
            var dd = new VisualElement(); dd.AddToClassList("dd-arrow"); dd.AddToClassList("tac-card-dd"); dd.tooltip = "Who else can play here";
            dd.style.backgroundImage = new StyleBackground(TacticsPage.ArrowTexture());
            dd.RegisterCallback<PointerDownEvent>(e => { if (e.button != 0) return; e.StopPropagation(); if (_mSlotPop != null && _mSlotPopCode == code) { CloseDraftSlotMenu(); return; } OpenDraftSlotMenu(code, dd); });
            return dd;
        }

        /// <summary>Yer menüsü: o yerde oynayabilecek herkes — sahadakiler (yer değiştirir) ve oynamamış yedekler (değişiklik: yerdeki çıkar) — o yerdeki yıldızına göre; Ineffectual (puan 1–4) olanlar listeye girmez (kale yeri hariç: orada herkes listelenir).
        /// Sütunlar: NOW (yeri / Bench) · POS · AT <yer> · NAME · CON (sahadakinde enerji). Satıra tıklayınca taslağa işlenir (DraftDrop kuralları: değişiklik hakkı) ve pencere yeniden kurulur.
        /// Yerdeki oyuncu bu maçta sakatlandıysa (ekranda görüldü) ve sahada oynamayı sürdürüyorsa başlıkta TAKE OFF: yerine kimse girmeden çıkar (değişiklik hakkı ve duraklama harcamaz; takım MatchSim.MinMen'in altına inemez).
        /// Menü pencerenin katmanına (modal) eklenir, çapanın altında açılır, taşarsa sola / yukarı kayar; dışarı tıklayınca, ✕ ile ya da seçimle kapanır.</summary>
        private void OpenDraftSlotMenu(string code, VisualElement anchor)
        {
            CloseDraftSlotMenu();
            var slot = Lineup.Slot(code); var layer = _mRoot?.parent; if (slot == null || layer == null) return;
            var e = _my.Engine; int team = MyTeam; var live = e.Live(team).ToList();
            var bySlot = _draftSlot.ToDictionary(kv => kv.Value, kv => kv.Key);
            int occupant = bySlot.TryGetValue(code, out var oc) ? oc : -1;
            var inIds = new HashSet<int>(_draftSubs.Select(sb => sb.inId)); var offIds = new HashSet<int>(_draftSubs.Select(sb => sb.outId));
            bool benchIn = occupant >= 0 || OpenGaps().Count > 0;   // boş yere yedek ancak sakatlık boşluğu açıksa girer (kırmızı kartın yerine giremez)
            double StarsAt(Player p) => PositionFit.StarsAtSlot(p, code);
            var cands = new List<Player>();
            foreach (var lp in live)
            {
                if (lp.PlayerId == occupant || offIds.Contains(lp.PlayerId)) continue;
                bool onPitch = _draftSlot.ContainsKey(lp.PlayerId);
                if (!onPitch && (!benchIn || lp.Used || inIds.Contains(lp.PlayerId))) continue;   // oynamış yedek giremez; bu taslakta zaten giren sahadadır
                var p = World.GetPlayer(lp.PlayerId); if (p == null || !slot.IsGk && PositionFit.FamiliarityAtSlot(p, slot) == Familiarity.Ineffectual) continue;   // kale yerinde herkes (kaleye istenen oyuncu geçer)
                cands.Add(p);
            }
            cands = cands.OrderByDescending(StarsAt).ThenBy(p => p.Name).ToList();
            var pop = new VisualElement(); pop.AddToClassList("slot-pop"); _mSlotPop = pop; _mSlotPopCode = code;
            var head = new VisualElement(); head.AddToClassList("slot-pop-head");
            var occ = occupant >= 0 ? World.GetPlayer(occupant) : null;
            string title = occ != null ? $"SWAP {occ.Name.ToUpperInvariant()} ({code}, {StarsAt(occ):0.#}★) WITH…" : $"{slot.Title.ToUpperInvariant()} ({code}) — PICK A PLAYER";
            var tl = new Label(title); tl.AddToClassList("slot-pop-title"); head.Add(tl);
            // Sakat oyuncu (sakatlığı ekranda görüldü, sahada oynamayı sürdürüyor): TAKE OFF — yerine kimse girmeden çıkar (taslağa; CONFIRM ile MatchWithdrawCommand). Değişiklik hakkı ve duraklama harcamaz;
            // takım MatchSim.MinMen'in altına inemez (düğme kapalı)
            var olp = occupant >= 0 ? live.FirstOrDefault(x => x.PlayerId == occupant) : null;
            if (olp != null && olp.OnPitch && olp.Rec.Injury != null && _dotInjured.Contains(occupant) && !inIds.Contains(occupant))
            {
                bool room = _draftSlot.Count > MatchSim.MinMen;
                var off = new Button(() =>
                {
                    CloseDraftSlotMenu();
                    _draftSubs.Add((occupant, WithdrawMark)); _draftSlot.Remove(occupant); if (!_draftVacant.Contains(code)) _draftVacant.Add(code);   // yeri dizilişte boş kalır
                    layer.schedule.Execute(() => { UIShell.Instance.CloseModal(); ShowTacticsModal(); });
                }) { text = "TAKE OFF", tooltip = room ? "Take him off without a replacement" : $"A team cannot play with fewer than {MatchSim.MinMen} players" };
                off.AddToClassList("tool-btn"); off.style.height = 22; off.style.fontSize = 11; off.style.marginRight = 6; off.style.flexShrink = 0; off.SetEnabled(room);
                head.Add(off);
            }
            var close = new Button(CloseDraftSlotMenu) { text = "✕" }; close.AddToClassList("slot-pop-close"); head.Add(close);
            pop.Add(head);
            string NowOf(Player p) => _draftSlot.TryGetValue(p.Id, out var c) ? c : "Bench";
            var cols = new Columns();
            cols.Add(SquadPage.TextCol(cands, "now", "NOW", 56, NowOf, p => _draftSlot.ContainsKey(p.Id) ? "attr-mid" : "muted", true));
            cols.Add(SquadPage.TextCol(cands, "pos", "POS", 92, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(SquadPage.StarCol(cands, "here", $"AT {code}", p => { double st = StarsAt(p); return (st, st); }, false, 80));
            cols.Add(SquadPage.TextCol(cands, "name", "NAME", 150, p => p.Name));
            cols.Add(SquadPage.ConditionCol(cands, p => { var lp = live.FirstOrDefault(x => x.PlayerId == p.Id); return (int)Math.Round(lp != null && lp.OnPitch ? ShownEnergy(lp) : p.Condition); }, label: "Condition / energy"));   // çubuklu gösterge
            cols.Add(SquadPage.RatingCol(cands, "avr", "AV RAT", 58, p => p.AvgRating));
            var lv = SquadPage.MakeList(cands, cols, openOnClick: false);
            int shown = Math.Min(8, cands.Count); lv.style.height = 28 + shown * 26 + 4; lv.style.flexGrow = 0;
            lv.RegisterCallback<PointerDownEvent>(ev =>
            {
                if (ev.button != 0) return;
                var sv = lv.Q<ScrollView>(); if (sv == null) return;
                var local = sv.contentContainer.WorldToLocal(ev.position); if (local.y < 0) return;
                int idx = (int)(local.y / lv.fixedItemHeight); if (idx < 0 || idx >= cands.Count) return;
                var pick = cands[idx]; ev.StopPropagation();
                string msg = DraftDrop(pick.Id, code);   // sahadaki → yer değiştirir; yedek → yerdekinin yerine girer (hak / kaleci kuralları)
                CloseDraftSlotMenu();
                if (msg != null) { UIShell.Instance.Toast(msg); return; }
                layer.schedule.Execute(() => { UIShell.Instance.CloseModal(); ShowTacticsModal(); });
            }, TrickleDown.TrickleDown);
            pop.Add(lv);
            layer.Add(pop);
            const float W = 560f; float H = 28 + 6 + 28 + shown * 26 + 4 + 12;
            var a = layer.WorldToLocal(new Vector2(anchor.worldBound.xMin, anchor.worldBound.yMax));
            float pw = layer.resolvedStyle.width, ph = layer.resolvedStyle.height;
            float left = a.x, top = a.y + 4;
            if (!float.IsNaN(pw) && pw > 0 && left + W > pw - 8) left = Math.Max(8, pw - W - 8);
            if (!float.IsNaN(ph) && ph > 0 && top + H > ph - 8) { float above = layer.WorldToLocal(new Vector2(0, anchor.worldBound.yMin)).y - H - 4; top = above >= 0 ? above : Math.Max(8, ph - H - 8); }
            pop.style.left = left; pop.style.top = top; pop.style.width = W;
        }

        private void CloseDraftSlotMenu()
        {
            if (_mSlotPop == null) return;
            _mSlotPop.RemoveFromHierarchy(); _mSlotPop = null; _mSlotPopCode = null;
        }

        /// <summary>Taslak bırakma kuralları. Sahadaki oyuncu → boş yer: taşır; → dolu yer: yer değiştirir; → yedek satırı: o yedek onun yerine girer. Yedek → sahadaki oyuncu: değişiklik (sahadaki çıkar; o oyuncu bu taslakta girmişse yerine döner).
        /// Kaleye istenen oyuncu konur, kaleci de sahaya çıkabilir (karar: kaleci sakatlanıp yedekte kaleci yoksa menajer kaleye kimi geçireceğini seçer); kalan değişiklik hakkı aşılamaz. Hata metni döner (null = oldu).</summary>
        private string DraftDrop(int id, string code)
        {
            var e = _my.Engine; int team = MyTeam; var live = e.Live(team).ToList();
            var p = World.GetPlayer(id); if (p == null) return "player not found";
            bool onPitch = _draftSlot.ContainsKey(id);
            if (code.StartsWith("B:"))
            {
                if (!onPitch) return null;   // yedeği yedeğin üstüne: hiçbir şey
                int bid = int.Parse(code.Substring(2)); return DraftSub(id, bid, live);
            }
            var slot = Lineup.Slot(code); if (slot == null) return null;
            var bySlot = SlotMap(_draftSlot);
            bySlot.TryGetValue(code, out int occupant);
            if (!onPitch)
            {
                if (occupant == 0)
                {
                    // Boş yer: yalnız sakatlanıp çıkan oyuncunun boşluğu doldurulur (insan takımında motor değişiklik yapmaz, takım eksik oynar) — yedek "sakatın yerine" girer, sonra istenirse taşınır
                    var gaps = OpenGaps();   // onaylı (motora henüz uygulanmamış) değişikliğimle doldurulan boşluk sayılmaz
                    if (gaps.Count == 0) return "Drop a substitute onto a player on the pitch.";
                    if (SubsLeftNow <= 0) return "No substitutions left.";
                    if (!StopAvailable) return "No substitution opportunities left.";
                    int gi = gaps.FindIndex(g => g.slot == code); var gap = gi >= 0 ? gaps[gi] : gaps[0];
                    _draftSubs.Add((gap.playerId, id)); _draftSlot[id] = code;
                    DraftTrimVacant(code);   // boş yere girdi; dizilişin dışındaki yere girdiyse dolu + boş yer 11'i aşmasın diye en yakın boş yer düşer
                    return null;
                }
                return DraftSub(occupant, id, live);
            }
            if (_draftSlot[id] == code) return null;
            if (occupant != 0)
            {
                _draftSlot[occupant] = _draftSlot[id];
            }
            else
            {   // boş yere taşıma: dizilişin boş yerine geçenin eski yeri boş kalır (diziliş değişmez); dizilişin dışındaki yere geçenin eski yeri dizilişten çıkar (diziliş değişir)
                string old = _draftSlot[id];
                if (_draftVacant.Remove(code) && !_draftVacant.Contains(old)) _draftVacant.Add(old);
            }
            _draftSlot[id] = code;
            return null;
        }

        /// <summary>Yer → oyuncu haritası; aynı yerde iki oyuncu varsa (eski kayıt / tekrar) sonraki taslakta ilk boş saha yerine alınır — pencere açılmaz hâle gelmez.</summary>
        private Dictionary<string, int> SlotMap(Dictionary<int, string> draft)
        {
            var map = new Dictionary<string, int>(); var dup = new List<int>();
            foreach (var kv in draft.OrderBy(kv => kv.Key)) { if (map.ContainsKey(kv.Value)) dup.Add(kv.Key); else map[kv.Value] = kv.Key; }
            foreach (int id in dup) { var free = Lineup.Pitch.FirstOrDefault(sl => !sl.IsGk && !map.ContainsKey(sl.Code)); if (free == null) break; draft[id] = free.Code; map[free.Code] = id; }
            return map;
        }

        /// <summary>Devre arası (ekran ilk yarının bitiminde duruyor): değişiklik duraklama harcamaz.</summary>
        private bool AtHalfTime => _halfPause && Math.Abs(_clock - _my.Engine.Report.HalfTimeAt) < 0.01;
        /// <summary>Uzatma arası (ekran 90 dakikanın bitiminde duruyor): değişiklik duraklama harcamaz.</summary>
        private bool AtEtBreak => _etPause && !_etResumed && Math.Abs(_clock - _my.Engine.Report.EtStartSeconds) < 0.01;
        private bool AtBreak => AtHalfTime || AtEtBreak;
        /// <summary>Değişiklik için duraklama var mı: devre arası / uzatma arası, motorda kalan oyun içi duraklama ya da motorun açık duraklaması (taslaktaki değişiklikler birlikte tek duraklamada uygulanır).</summary>
        private bool StopAvailable => AtBreak || _my.Engine.SubWindowsLeft(MyTeam) > 0 || _my.Engine.CanSubNow(MyTeam);

        private string DraftSub(int outId, int inId, List<LivePlayer> live)
        {
            var po = World.GetPlayer(outId); var pi = World.GetPlayer(inId); if (po == null || pi == null) return "player not found";
            // giren çıkanın yerine geçer, kim olursa olsun (kaleden çıkanın yerine giren kaleci olur)
            int k = _draftSubs.FindIndex(sb => sb.inId == outId);
            string slot = _draftSlot[outId];
            if (k >= 0) { _draftSubs[k] = (_draftSubs[k].outId, inId); }   // bu taslakta girmiş oyuncu yerine başka yedek: önceki yedek listeye döner
            else
            {
                if (SubsLeftNow <= 0) return "No substitutions left.";
                if (!StopAvailable) return "No substitution opportunities left.";
                _draftSubs.Add((outId, inId));
            }
            _draftSlot.Remove(outId); _draftSlot[inId] = slot;
            return null;
        }

        /// <summary>Tactics sayfasındaki yatay sıkışma (dolu yerlere göre): kanatlar %10/%90, ortadakiler eşit aralık.</summary>
        private static Dictionary<string, float> DraftCardPositions(IEnumerable<string> occupied)
        {
            var set = new HashSet<string>(occupied); var pos = new Dictionary<string, float>();
            for (int r = 0; r < Lineup.Rows; r++)
            {
                var occ = Lineup.Pitch.Where(sl => sl.Row == r && set.Contains(sl.Code)).OrderBy(sl => sl.Col).ToList();
                bool wide = occ.Any(sl => sl.Col == 0 || sl.Col == 4);
                var central = occ.Where(sl => sl.Col >= 1 && sl.Col <= 3).ToList();
                foreach (var sl in occ) if (sl.Col == 0) pos[sl.Code] = 10f; else if (sl.Col == 4) pos[sl.Code] = 90f;
                int k = central.Count;
                for (int i = 0; i < k; i++) pos[central[i].Code] = wide ? 10f + 80f * (i + 1) / (k + 1) : k == 1 ? 50f : k == 2 ? (i == 0 ? 37f : 63f) : 25f + 25f * i;
            }
            return pos;
        }

        /// <summary>INSTRUCTIONS penceresi (alt şerit): sekiz kaydırıcı iki sütunda (IN POSSESSION / OUT OF POSSESSION); başlangıç değeri motorun oynattığı set ya da bekleyen set; APPLY `MatchInstructionsCommand` gönderir, 3–5 maç dakikası sonra etkir.
        /// back: TACTICS & SUBS'tan açıldıysa pencere kapanınca (APPLY / DISCARD) oraya dönülür — taktik penceresinin taslağı (değişiklikler, mevkiler, stil) olduğu gibi durur.</summary>
        // Komut bir sonraki pozisyonu beklerken henüz motorda görünmez.
        // Yeni düzenlemeyi son gönderilen paket üzerinden başlat.
        private long InstructionDraft(MatchSim engine, int team, out bool queued)
        {
            long value = engine.PendingInstructions(team);
            queued = false;
            foreach (var (seq, c) in Session.MatchCommandsIndexed(_my.Match))
            {
                if (c.ClubId != MyClub.Id || _my.Applied.Contains(seq)) continue;
                if (c.Kind == GameSession.MatchCmdInstructions)
                    value = (long)c.A | ((long)c.B << 30);
                else if (c.Kind == GameSession.MatchCmdPreset)
                {
                    var preset = engine.PresetTactic(team, c.A);
                    if (preset == null) continue;
                    value = preset.PackInstructions();
                }
                else continue;
                queued = true;
            }
            if (queued && engine.PendingInstructions(team) < 0 && engine.TacticOf(team)?.PackInstructions() == value)
            {
                queued = false;
                return -1;
            }
            return value;
        }

        /// <summary>Talimat penceresinin durum satırı — yalnız söz (karar: saat, dakika, "DUE / Expected at" yok): iptal edildi · oyunculara gidiyor · yoksa boş.</summary>
        private static string InstructionStatus(MatchSim engine, int team)
        {
            var times = engine.InstructionTimes(team);
            if (times.cancelled >= 0) return "Cancelled — current instructions kept.";
            if (times.sent < 0 || times.active >= 0 || engine.Done) return "";
            return "On their way to the players.";
        }

        private void ShowInstructionsModal(Action back = null)
        {
            if (_finished || Spec) return;
            if (!_paused) TogglePause();
            var e = _my.Engine; int team = MyTeam;
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.style.width = TacticsPage.InstructionWindowWidth;
            long pendingPacked = InstructionDraft(e, team, out bool queued);
            var t = new Label("MATCH INSTRUCTIONS" + (pendingPacked >= 0 ? " — pending" : "")); t.AddToClassList("modal-title"); card.Add(t);
            var tac = _my.Match.HomeClubId == MyClub.Id ? _my.Home.Tactic : _my.Away.Tactic;
            var current = pendingPacked >= 0 ? Tactic.UnpackInstructions(pendingPacked) : (e.TacticOf(team)?.InstrCopy() ?? tac.InstrCopy());
            var draft = (int[])current.Clone();
            card.Add(TacticsPage.InstructionColumns(draft, null, e.TacticOf(team) ?? tac));   // uyarılar motordaki (o anki) stil / mentaliteye göre
            string status = queued ? "On their way to the players." : InstructionStatus(e, team);
            if (pendingPacked >= 0) status = (status.Length > 0 ? status + " " : "") + "A new order replaces this one.";
            var note = new Label(status);
            note.style.whiteSpace = WhiteSpace.Normal; note.AddToClassList("muted"); note.style.fontSize = 11; note.style.marginTop = 4; note.style.display = status.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None; card.Add(note);
            var actions = new VisualElement(); actions.AddToClassList("row"); actions.AddToClassList("modal-actions"); actions.style.marginTop = 10;
            var apply = new Button(() =>
            {
                if (draft.SequenceEqual(current)) { UIShell.Instance.Toast("No change."); UIShell.Instance.CloseModal(); back?.Invoke(); return; }
                if (CommandsLocked) { UIShell.Instance.Toast(LockedMessage); UIShell.Instance.CloseModal(); return; }
                var packed = new Tactic { Instr = (int[])draft.Clone() }.PackInstructions();
                var r = Boot.Send(new MatchInstructionsCommand { MatchKey = _my.Match.Key, Chain = StampChain(e), Packed = packed });
                if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
                ApplyNewCommands(_my);
                bool revert = packed == e.TacticOf(team).PackInstructions();
                string message = revert ? "Keep current instructions" : pendingPacked >= 0 ?
                    "Replacement instructions sent" : "Instructions sent";
                UIShell.Instance.Toast(message + (revert ? "" : " — the players need a few minutes"));   // karar: bildirimde saat ve dakika yok
                UIShell.Instance.CloseModal(); back?.Invoke();
            }) { text = "APPLY  ▶" }; apply.AddToClassList("setup-btn"); apply.AddToClassList("compact"); actions.Add(apply);
            var discard = new Button(() => { UIShell.Instance.CloseModal(); back?.Invoke(); }) { text = "DISCARD" }; discard.AddToClassList("tool-btn"); discard.style.marginLeft = 10; discard.style.height = 32; actions.Add(discard);   // taslak atılır, pencere kapanır (APPLY de kapatır); taktik penceresinden gelindiyse ona dönülür
            card.Add(actions);
            UIShell.Instance.ShowModal(card, back == null);   // taktik penceresinden gelindiyse Esc / dışarı tık kapatmaz (dönüş APPLY / DISCARD ile; taslak kaybolmasın)
        }

        /// <summary>Saha görseli: StreamingAssets/pitch.png varsa arka plan olur (oran görselden), yoksa Painter2D ile çizilir (105×68).</summary>
        private static class PitchArt
        {
            private static bool s_tried, s_ballTried, s_framesTried; private static Texture2D s_tex, s_ball; private static Texture2D[] s_frames;
            /// <summary>Yuvarlanma kareleri: StreamingAssets/ball1.png … ball4.png (saydam), gösterim sırası 2-3-4-1; biri eksikse null (tek görsel döndürülür).</summary>
            public static Texture2D[] BallFrames
            {
                get
                {
                    if (s_framesTried) return s_frames; s_framesTried = true;
                    try
                    {
                        int[] order = { 2, 3, 4, 1 }; var list = new Texture2D[4];
                        for (int i = 0; i < 4; i++)
                        {
                            string path = System.IO.Path.Combine(Application.streamingAssetsPath, $"ball{order[i]}.png");
                            if (!System.IO.File.Exists(path)) return null;
                            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = $"ball{order[i]}", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                            if (!t.LoadImage(System.IO.File.ReadAllBytes(path))) { UnityEngine.Object.Destroy(t); return null; }
                            list[i] = t;
                        }
                        s_frames = list;
                    }
                    catch (Exception e) { Debug.LogWarning("Top kareleri okunamadı: " + e.Message); s_frames = null; }
                    return s_frames;
                }
            }
            /// <summary>Top görseli: StreamingAssets/ball.png (saydam arka planlı); yoksa beyaz daire.</summary>
            public static Texture2D Ball
            {
                get
                {
                    if (s_ballTried) return s_ball; s_ballTried = true;
                    try
                    {
                        string path = System.IO.Path.Combine(Application.streamingAssetsPath, "ball.png");
                        if (System.IO.File.Exists(path))
                        {
                            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "ball", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                            if (t.LoadImage(System.IO.File.ReadAllBytes(path))) s_ball = t; else UnityEngine.Object.Destroy(t);
                        }
                    }
                    catch (Exception e) { Debug.LogWarning("Top görseli okunamadı: " + e.Message); }
                    return s_ball;
                }
            }
            public static Texture2D Texture
            {
                get
                {
                    if (s_tried) return s_tex; s_tried = true;
                    try
                    {
                        string path = System.IO.Path.Combine(Application.streamingAssetsPath, "pitch.png");
                        if (!System.IO.File.Exists(path)) path = System.IO.Path.Combine(Application.streamingAssetsPath, "pitch.jpg");
                        if (System.IO.File.Exists(path))
                        {
                            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "pitch", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                            if (t.LoadImage(System.IO.File.ReadAllBytes(path))) s_tex = t; else UnityEngine.Object.Destroy(t);
                        }
                    }
                    catch (Exception e) { Debug.LogWarning("Saha görseli okunamadı: " + e.Message); }
                    return s_tex;
                }
            }
            public static float Ratio => Texture != null && Texture.height > 0 ? (float)Texture.width / Texture.height : 105f / 68f;
            /// <summary>Görseldeki oyun alanı (çizgilerin dış kenarı), görselin yüzdesi: pitch.jpg (1808 × 1122; çizgiler ince: 4 px) kale çizgileri %2,76–97,24, taç çizgileri %3,39–96,61 — kenar boşluğu yanlarda 50 px (kale ağı 41 px dışarıda),
            /// üstte ve altta 38 px; çizimde kenar boşluğu 10 px. Görsel değişirse bu yüzdeler yeniden ölçülür.</summary>
            public static (float x0, float x1, float y0, float y1) Area => Texture != null ? (2.76f, 97.24f, 3.39f, 96.61f) : (2f, 98f, 3f, 97f);
            /// <summary>Görselde çizili kale çerçevelerinin çizgi ortaları (görselin yüzdesi; pitch.jpg'den ölçüldü): kale çizgileri 52 ve 1756 px, arka demirler 10,5 ve 1797,5 px, yan demirler 500,5 ve 621,5 px.
            /// Kale ağı (GoalNets) bu çizgilere bağlanır; görsel değişirse yeniden ölçülür.</summary>
            public static (float lineL, float backL, float lineR, float backR, float top, float bot) Goals => (2.876f, 0.581f, 97.124f, 99.419f, 44.608f, 55.392f);
            public static (float x, float y) Map(float x, float y) { var a = Area; return (a.x0 + (a.x1 - a.x0) * x / 100f, a.y0 + (a.y1 - a.y0) * y / 100f); }
        }

        // =====================================================================
        // Maç sonu ekranı
        // =====================================================================
        /// <summary>Maç bitince açılır: skor ve golcüler, ortada maç istatistikleri (maç içindeki MATCH STATS çubukları: kulüp renkleri, değerlerle orantılı; ayrıca Goals, Passes, Interceptions), iki yanda oyuncu tabloları
        /// (numara, ad, yer, dakika, gol / asist, şut, kart, puan — puan renkli). Tek düğme: CONTINUE günü sürdürür (CONTINUE ▶▶ düğmesiyle aynı).</summary>
        private void ShowFullTimeModal()
        {
            if (_my == null) return;
            ShowFullTimeFor(World, _my.Match, _my.Engine.Report, _my.Engine.Report.TotalSeconds, "FULL-TIME", _my.Engine.PassLog, Num, () => { SuperLig.Core.Data.GameLog.Event(World.Calendar.Today, $"maç ekranı (koltuk {Boot.LocalSeat}): CONTINUE (maç sonu penceresi)"); UIShell.Instance.CloseModal(); MatchAudio.Instance?.StopCrowd(); if (Spec) { UIShell.Instance.ExitWatch(); return; } UIShell.Instance.MatchWatched(_my.Match.Key); UIShell.Instance.AfterMatch(); }, AfterMatchLabel);
        }

        /// <summary>Gün sonunda (izlenmeden) oynanmış maçın maç sonu ekranı — INSTANT RESULT bitince: aynı pencere, rapordan (kare kaydı yok: paslar raporun sayıları, numarası olmayana diziliş sırasıyla 1–11, yedekler 12+). OK kapatır.</summary>
        public static void ShowReport(Match m, MatchReport rep, Action onClose)
        {
            var w = GameBootstrap.Instance.World;
            var disp = new Dictionary<int, int>();
            for (int team = 0; team < 2; team++)
            {
                int n = 1;
                foreach (var r in rep.Players.Where(r => r.Team == team && r.Played).OrderBy(r => r.Started ? 0 : 1).ThenBy(r => r.Started ? Lineup.Order(r.Slot) : r.OnSecond)) { var q = w.GetPlayer(r.PlayerId); if (q != null && q.Number <= 0) disp[q.Id] = n++; }
            }
            int NumOf(Player p) => p == null ? 0 : p.Number > 0 ? p.Number : disp.TryGetValue(p.Id, out var d) ? d : 0;
            ShowFullTimeFor(w, m, rep, rep.TotalSeconds, "FULL-TIME", null, NumOf, () => { UIShell.Instance.CloseModal(); onClose?.Invoke(); }, "OK");
        }

        /// <summary>Devre arası penceresi (ilk yarı bitince, maç durmuşken): maç sonu penceresinin aynısı ilk yarıya göre — skor ve golcüler, istatistik çubukları, oyuncu tabloları (dakika, gol, asist, şut, kart, canlı puan).
        /// OK kapatır; devre arası sürer (taktik / oyuncu değişikliği yapılabilir, ▶ ikinci yarıyı başlatır).</summary>
        private void ShowHalfTimeModal()
        {
            if (_my == null) return;
            var r = _my.Engine.Report;
            ShowFullTimeFor(World, _my.Match, r, r.HalfTimeAt, "HALF-TIME", _my.Engine.PassLog, Num, () => { UIShell.Instance.CloseModal(); if (_status != null) _status.text = "HALF-TIME — make your changes, press ▶ for the second half"; }, "OK");
        }

        /// <summary>Maç sonu / devre arası penceresi: clock = gösterilen an (maç sonunda TotalSeconds, devre arasında HalfTimeAt). Maç sonunda oyuncu sayıları kayıttan; devre arasında olaylardan o ana kadar sayılır,
        /// puan canlı puan (RatingAt — formasyon kartlarıyla aynı), dakika o ana kadar.</summary>
        private static void ShowFullTimeFor(World World, Match match, MatchReport rep, double clock, string titleText, List<(float t, byte team, bool ok)> passLog, Func<Player, int> Num, Action onContinue, string buttonText)
        {
            var HomeClub = World.GetClub(match.HomeClubId); var AwayClub = World.GetClub(match.AwayClubId);
            bool full = clock >= rep.TotalSeconds - 0.01;
            double shotClock = full ? double.PositiveInfinity : clock;
            if (full && rep.Events.Count > 0) clock = Math.Max(clock, rep.Events[rep.Events.Count - 1].At);
            int hgAt = 0, agAt = 0; foreach (var e in rep.Events) { if (e.At > clock) break; if (e.IsGoalVisible(shotClock)) { if (e.Team == 0) hgAt++; else agAt++; } }
            // o ana kadarki oyuncu sayıları (devre arasında motor biraz önde koşmuş olabilir: kayıttaki toplam değil olaylar sayılır)
            var gAt = new Dictionary<int, int>(); var aAt = new Dictionary<int, int>(); var shAt = new Dictionary<int, int>(); var yAt = new HashSet<int>(); var rAt = new HashSet<int>();
            void Inc(Dictionary<int, int> d, int id) { if (id >= 0) d[id] = (d.TryGetValue(id, out var v) ? v : 0) + 1; }
            foreach (var e in rep.Events)
            {
                if (e.At > clock) break;
                if (e.IsPlayerGoal && e.IsGoalVisible(shotClock)) { Inc(gAt, e.PlayerId); if (e.Type == MatchEventType.Goal) Inc(shAt, e.PlayerId); if (e.OtherId >= 0) Inc(aAt, e.OtherId); }
                else if (e.Type == MatchEventType.Chance && e.IsShotVisible(shotClock)) Inc(shAt, e.PlayerId);
                else if (e.Type == MatchEventType.YellowCard && e.PlayerId >= 0) yAt.Add(e.PlayerId);
                else if (e.Type == MatchEventType.RedCard && e.PlayerId >= 0) rAt.Add(e.PlayerId);
            }
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.AddToClassList("wide"); card.style.width = 1120;
            string extra = full ? (rep.HasShootout ? $"   ({rep.PensHome}-{rep.PensAway} p)" : rep.ExtraTime ? "   aet" : "") : "";   // uzatma / penaltı atışları
            var title = new Label($"{titleText}    {ClubLabel(HomeClub)}  {hgAt} - {agAt}  {ClubLabel(AwayClub)}{extra}"); title.AddToClassList("modal-title"); title.style.unityTextAlign = TextAnchor.MiddleCenter; card.Add(title);
            // golcüler: ev solda, deplasman sağda (soyadı ve dakika)
            string Scorers(int team)
            {
                var parts = new List<string>();
                foreach (var g in rep.Events.Where(x => x.Team == team && x.IsGoalVisible(shotClock)))
                {
                    var p = World.GetPlayer(g.PlayerId); string nm = p == null ? "?" : p.Name; int i = nm.LastIndexOf(' '); if (i >= 0) nm = nm.Substring(i + 1);
                    parts.Add($"{nm} {g.MinuteText}'{(g.Type == MatchEventType.OwnGoal ? " (OG)" : "")}");
                }
                return string.Join(", ", parts);
            }
            var sc = new VisualElement(); sc.AddToClassList("row"); sc.style.justifyContent = Justify.SpaceBetween; sc.style.marginBottom = 10;
            var sl = new Label(Scorers(0)); sl.AddToClassList("muted"); sl.style.flexGrow = 1; sl.style.unityTextAlign = TextAnchor.MiddleLeft; sc.Add(sl);
            var sr = new Label(Scorers(1)); sr.AddToClassList("muted"); sr.style.flexGrow = 1; sr.style.unityTextAlign = TextAnchor.MiddleRight; sc.Add(sr);
            card.Add(sc);
            var cols = new VisualElement(); cols.AddToClassList("row"); cols.style.alignItems = Align.FlexStart;
            // oyuncu tabloları
            VisualElement TeamTable(int team, Club club)
            {
                var w = Widget(ClubLabel(club).ToUpperInvariant(), out var body, 1f); w.style.marginRight = team == 0 ? 10 : 0;
                var head = new VisualElement(); head.AddToClassList("row"); head.AddToClassList("mp-row");
                void H(string txt, float width, TextAnchor al = TextAnchor.MiddleCenter) { var l = new Label(txt); l.AddToClassList("mp-slot"); l.style.width = width; l.style.unityTextAlign = al; head.Add(l); }
                H("", 32); var hn = new Label("PLAYER"); hn.AddToClassList("mp-slot"); hn.style.flexGrow = 1; hn.style.flexShrink = 1; hn.style.minWidth = 0; hn.style.width = StyleKeyword.Auto; hn.style.unityTextAlign = TextAnchor.MiddleLeft; head.Add(hn);
                H("POS", 54); H("MIN", 36); H("G", 24); H("A", 24); H("SH", 28); H("", 28); H("RAT", 40, TextAnchor.MiddleRight);
                body.Add(head);
                var recs = rep.Players.Where(r => r.Team == team && r.Played && r.OnSecond <= clock).OrderBy(r => r.Started ? 0 : 1).ThenBy(r => r.Started ? Lineup.Order(r.Slot) : r.OnSecond).ToList();
                foreach (var r in recs)
                {
                    var p = World.GetPlayer(r.PlayerId); if (p == null) continue;
                    var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("mp-row");
                    var num = new Label(Num(p) > 0 ? Num(p).ToString() : "-"); num.AddToClassList("mp-num"); ColorDotFor(num, club, HomeClub); row.Add(num);
                    // ad sütunu daralabilir (min-width 0): uzun ad puan sütununu dışarı itmez, üç noktayla kısalır
                    var name = new Label(p.Name + (r.Started ? "" : "  (sub)")); name.AddToClassList("mp-name"); name.style.minWidth = 0; name.style.flexShrink = 1; row.Add(name); PlayerMenu.AttachArea(row, p);
                    Label C(string txt, float width, TextAnchor al = TextAnchor.MiddleCenter) { var l = new Label(txt); l.AddToClassList("mp-slot"); l.style.width = width; l.style.unityTextAlign = al; l.style.overflow = Overflow.Hidden; l.style.whiteSpace = WhiteSpace.NoWrap; row.Add(l); return l; }
                    // sonradan giren: yedek kodu (S3) yerine doğal mevkisi
                    string pos = r.Slot.Length >= 2 && r.Slot[0] == 'S' && char.IsDigit(r.Slot[1]) ? PositionFormat.Fm(p.Position, System.Array.Empty<Position>()) : r.Slot;
                    int gN = full ? r.Goals : gAt.TryGetValue(p.Id, out var gv) ? gv : 0, aN = full ? r.Assists : aAt.TryGetValue(p.Id, out var av) ? av : 0, shN = full ? r.Shots : shAt.TryGetValue(p.Id, out var sv) ? sv : 0;
                    bool redN = full ? r.Red : rAt.Contains(p.Id), yelN = full ? r.Yellow > 0 : yAt.Contains(p.Id);
                    int minN = full ? r.MinutesPlayed(rep.TotalSeconds) : Math.Max(0, ((int)Math.Min(r.OffSecond < 0 ? clock : r.OffSecond, clock) - r.OnSecond) / 60);
                    double ratN = full ? r.Rating : r.RatingAt(clock / Math.Max(1.0, rep.TotalSeconds > 0 ? rep.TotalSeconds : 5600));
                    C(pos, 54); C(minN.ToString(), 36); C(gN > 0 ? gN.ToString() : "", 24); C(aN > 0 ? aN.ToString() : "", 24); C(shN > 0 ? shN.ToString() : "", 28);
                    var cardL = C(redN ? "R" : yelN ? "Y" : "", 28); if (redN) { cardL.style.color = AttrLow; cardL.tooltip = DismissalLabel(r.Dismissal); } else if (yelN) cardL.style.color = AttrMid;
                    var rt = new Label(ratN.ToString("0.0")); rt.AddToClassList("mp-frating"); rt.AddToClassList("mp-ftrating"); RatingStyle(rt, ratN); row.Add(rt);
                    body.Add(row);
                }
                return w;
            }
            cols.Add(TeamTable(0, HomeClub));
            // istatistik ortada: maç içindeki MATCH STATS çubukları (Goals, Passes ve Interceptions satırlarıyla)
            var stw = Widget("MATCH STATS", out var stb, 0f); stw.style.width = 300; stw.style.marginRight = 10; stw.style.flexShrink = 0;
            FillStatBarsFor(stb, StatsFrom(rep, 0, clock, clock, passLog, shotClock), StatsFrom(rep, 1, clock, clock, passLog, shotClock), true, HomeClub, AwayClub, hgAt, agAt);
            cols.Add(stw);
            cols.Add(TeamTable(1, AwayClub));
            card.Add(cols);
            var actions = new VisualElement(); actions.AddToClassList("row"); actions.AddToClassList("modal-actions"); actions.style.marginTop = 12; actions.style.justifyContent = Justify.FlexEnd;
            var cont = new Button(onContinue) { text = buttonText }; cont.AddToClassList("setup-btn"); cont.AddToClassList("compact"); actions.Add(cont);
            card.Add(actions);
            UIShell.Instance.ShowModal(card);
        }

        /// <summary>FİKSTÜRDEKİ MAÇ ÖZETİ PANELİ (Schedule › Fixtures ve kulüp sayfasının FIXTURES sekmesi — SchedulePage.FillFixtures): oynanmış maçın satırına tıklanınca listenin sağında açılır.
        /// Üstte yarışma · tur ve tarih, skor (kulüp adlarıyla), golcüler (ev solda, deplasman sağda; soyadı ve dakika); kayan gövdede maç sonu penceresinin çubukları (MATCH STATS — FillStatBarsFor, tam liste)
        /// ve iki takımın oyuncu tabloları (numara, ad, dakika, gol, asist, kart, puan — puan renkli; ada sağ tık oyuncu menüsü); altta CLOSE. Sayılar kayıttaki maç sonu özetinden (Match.Summary);
        /// özeti olmayan maçta (özet eklenmeden önce oynanmış) yalnız skor ve golcüler.</summary>
        internal static VisualElement BuildSummaryPanel(World world, Match m, Action onClose)
        {
            var home = world.GetClub(m.HomeClubId); var away = world.GetClub(m.AwayClubId); var sm = m.Summary;
            var panel = new VisualElement(); panel.AddToClassList("fx-side");
            var comp = new Label($"{EuroCompetition.KindName(m.Competition).ToUpperInvariant()} · {EuroCompetition.MatchLabel(m)}"); comp.AddToClassList("fx-side-comp"); panel.Add(CompLogos.Prefix(m.Competition, comp, 18, Justify.Center));
            var date = new Label(m.Date.ToString("ddd d MMM yyyy", Ui)); date.AddToClassList("fx-side-date"); panel.Add(date);
            var score = new VisualElement(); score.AddToClassList("row"); score.AddToClassList("fx-side-score");
            var hn = new Label(ClubLabel(home)); hn.AddToClassList("fx-side-team"); hn.style.unityTextAlign = TextAnchor.MiddleRight; score.Add(hn);
            var sc = new Label($"{m.HomeGoals} - {m.AwayGoals}"); sc.AddToClassList("fx-side-goals"); score.Add(sc);
            var an = new Label(ClubLabel(away)); an.AddToClassList("fx-side-team"); an.style.unityTextAlign = TextAnchor.MiddleLeft; score.Add(an);
            panel.Add(score);
            if (m.HasShootout || m.ExtraTime) { var nt = new Label(m.HasShootout ? $"{m.PensHome}-{m.PensAway} on penalties" : "after extra time"); nt.AddToClassList("fx-side-date"); panel.Add(nt); }   // uzatma / penaltı atışları
            string Scorers(Club c)
            {
                var parts = new List<string>();
                foreach (var g in m.Goals.Where(x => c != null && x.ClubId == c.Id))
                {
                    var p = world.GetPlayer(g.PlayerId); string nm = p == null ? "?" : p.Name; int i = nm.LastIndexOf(' '); if (i >= 0) nm = nm.Substring(i + 1);
                    parts.Add($"{nm} {g.MinuteText}'{(g.OwnGoal ? " (OG)" : g.Penalty ? " (pen)" : "")}");
                }
                return string.Join(", ", parts);
            }
            if (m.Goals.Count > 0)
            {
                var gl = new VisualElement(); gl.AddToClassList("row"); gl.AddToClassList("fx-side-scorers");
                var sl = new Label(Scorers(home)); sl.AddToClassList("muted"); sl.AddToClassList("fx-side-scorer"); sl.style.unityTextAlign = TextAnchor.UpperRight; gl.Add(sl);
                var gap = new VisualElement(); gap.style.width = 56; gap.style.flexShrink = 0; gl.Add(gap);
                var sr = new Label(Scorers(away)); sr.AddToClassList("muted"); sr.AddToClassList("fx-side-scorer"); sr.style.unityTextAlign = TextAnchor.UpperLeft; gl.Add(sr);
                panel.Add(gl);
            }
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.AddToClassList("fx-side-scroll");
            if (sm != null)
            {
                (int shots, int on, double xg, int off, int big, int poss, int corners, int fouls, int duelsW, int duelsL, int yel, int red, int tackles, int intercepts, int passes, int passesOk, int saves, double rating, int counters) T(int i)
                {
                    var t = sm.Teams[i]; var o = sm.Teams[1 - i]; int oGoals = i == 0 ? m.AwayGoals : m.HomeGoals;   // kurtarış = rakibin isabetli şutu − golü (isabet = gol ya da kurtarılan)
                    var pl = sm.Players.Where(x => x.Team == i).ToList(); double rat = pl.Count == 0 ? 0 : pl.Average(x => x.Rating);
                    return (t.Shots, t.OnTarget, t.Xg, Math.Max(0, t.Shots - t.OnTarget), t.BigChances, t.Possession, t.Corners, t.Fouls, 0, 0, t.Yellows, t.Reds, t.TacklesWon, t.Interceptions, t.Passes, t.PassesOk, Math.Max(0, o.OnTarget - oGoals), rat, -1);   // kontra sayısı maç özetinde tutulmaz: satır gizli
                }
                var stw = Widget("MATCH STATS", out var stb, 0f); stw.style.marginRight = 0; stw.style.marginBottom = 8; stw.style.flexShrink = 0;
                FillStatBarsFor(stb, T(0), T(1), true, home, away, m.HomeGoals, m.AwayGoals);
                scroll.Add(stw);
                for (int team = 0; team < 2; team++)
                {
                    var club = team == 0 ? home : away;
                    var w = Widget(ClubLabel(club).ToUpperInvariant(), out var body, 0f); w.style.marginRight = 0; w.style.marginBottom = 8; w.style.flexShrink = 0;
                    var head = new VisualElement(); head.AddToClassList("row"); head.AddToClassList("mp-row");
                    void H(string txt, float width, TextAnchor al = TextAnchor.MiddleCenter) { var l = new Label(txt); l.AddToClassList("mp-slot"); l.style.width = width; l.style.unityTextAlign = al; head.Add(l); }
                    H("", 32); var hp = new Label("PLAYER"); hp.AddToClassList("mp-slot"); hp.style.flexGrow = 1; hp.style.flexShrink = 1; hp.style.minWidth = 0; hp.style.width = StyleKeyword.Auto; hp.style.unityTextAlign = TextAnchor.MiddleLeft; head.Add(hp);
                    H("MIN", 36); H("G", 24); H("A", 24); H("", 24); H("RAT", 44, TextAnchor.MiddleRight);
                    body.Add(head);
                    foreach (var r in sm.Players.Where(x => x.Team == team))
                    {
                        var p = world.GetPlayer(r.PlayerId); if (p == null) continue;
                        var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("mp-row");
                        var num = new Label(p.Number > 0 ? p.Number.ToString() : "-"); num.AddToClassList("mp-num"); ColorDotFor(num, club, home); row.Add(num);
                        var name = new Label(p.Name + (r.Started ? "" : "  (sub)")); name.AddToClassList("mp-name"); name.style.minWidth = 0; name.style.flexShrink = 1; row.Add(name); PlayerMenu.AttachArea(row, p);
                        Label C(string txt, float width) { var l = new Label(txt); l.AddToClassList("mp-slot"); l.style.width = width; l.style.overflow = Overflow.Hidden; l.style.whiteSpace = WhiteSpace.NoWrap; row.Add(l); return l; }
                        C(r.Minutes.ToString(), 36); C(r.Goals > 0 ? r.Goals.ToString() : "", 24); C(r.Assists > 0 ? r.Assists.ToString() : "", 24);
                        var cardL = C(r.Red ? "R" : r.Yellow ? "Y" : "", 24); if (r.Red) { cardL.style.color = AttrLow; cardL.tooltip = DismissalLabel(r.Dismissal); } else if (r.Yellow) cardL.style.color = AttrMid;
                        var rt = new Label(r.Rating.ToString("0.0")); rt.AddToClassList("mp-frating"); rt.AddToClassList("mp-ftrating"); RatingStyle(rt, r.Rating); row.Add(rt);
                        body.Add(row);
                    }
                    scroll.Add(w);
                }
            }
            panel.Add(scroll);
            var close = new Button(() => onClose?.Invoke()) { text = "CLOSE" }; close.AddToClassList("setup-btn"); close.AddToClassList("compact"); close.AddToClassList("fx-side-close"); panel.Add(close);
            return panel;
        }

    }
}
