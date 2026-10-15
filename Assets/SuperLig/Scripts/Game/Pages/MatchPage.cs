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
            public Match Match; public MatchSim Engine; public MatchTeamInput Home, Away; public int Seed; public HashSet<MatchCommandRecord> Applied = new HashSet<MatchCommandRecord>();
            public bool Mine;
        }
        private readonly List<Runner> _runners = new List<Runner>();
        private Runner _my;
        private double _clock;            // gösterim saati (maç saniyesi)
        private int _speedIdx = 1;        // 0 ×½ · 1 ×1 · 2 ×2 · 3 ×4
        private bool _paused, _halfPause, _finished;
        private bool _skipping;           // haylaytlar arası: boş saha, saat hızlı akar
        private double _hlEnd = -1;       // gösterilen haylaytın bitiş saniyesi (tehlike sürüyorsa Tick'te uzar)
        private MatchChain _hlChain;       // gösterilen haylaytın sahipliği (başlama vuruşu parçalarında null)
        private readonly HashSet<int> _shownWindows = new HashSet<int>(), _shownChains = new HashSet<int>();   // 10 dakikalık pencerelerden haylayt gösterilenler (sıradan parça kararı için)
        private const double SkipSpeed = 60;   // haylayt arası saat hızı (maç sn / gerçek sn): 1 dakika 1 sn'de
        private long _lastTick;
        private int _shownEvents;         // yorum şeridine yazılan olay sayısı
        private IVisualElementScheduledItem _timer;

        // görsel öğeler
        private Label _score, _clockLbl, _status;
        private VisualElement _pitch, _ticker, _bench, _scores, _stats;
        private readonly VisualElement[] _formHost = new VisualElement[2];
        private readonly string[] _formSig = new string[2];
        private readonly Dictionary<int, (Label rating, VisualElement energy, Label marks)>[] _formCards = { new Dictionary<int, (Label, VisualElement, Label)>(), new Dictionary<int, (Label, VisualElement, Label)>() };
        private static readonly float[] ColX = { 10f, 30f, 50f, 70f, 90f };
        private static readonly float[] RowY = { 9f, 25.5f, 42f, 58.5f, 75f, 91f };
        private readonly Dictionary<int, VisualElement> _dots = new Dictionary<int, VisualElement>();
        private VisualElement _ball, _ballShadow; private bool _snap;   // _snap: haylayt başında daireler geçişsiz yerleşir
        private float _ballSpin, _ballPrevX, _ballPrevY, _spinSign = 1f; private bool _ballPrevOk;   // top yuvarlanma (kare dizisi: 3 m'de bir tur = 4 kare; kare yoksa döndürme açısı)
        private int _ballFrame = -1;      // gösterilen yuvarlanma karesi (dizi sırası 2-3-4-1 içindeki indeks); −1: henüz konmadı
        private MatchScene _scene;        // 2D hareket modeli (yalnızca görsel)
        private double _holdAt = -1;      // gol: topun ağa girdiği gösterim saniyesi (gol sesi o anda)
        private const double Lookahead = 25;   // motor gösterim saatinin bu kadar önünde koşar (sonraki vuruş bilinsin diye)
        private Button _pauseBtn, _tacBtn, _contBtn;
        private VisualElement _playIcon; private bool _playIconPause;   // ▶ / ❚❚ Painter2D ile (yazı tipine bağlı kalmasın)
        private Label _skipClock;         // haylayt arası sahanın ortasında büyük saat

        private static readonly double[] Speeds = { 0.5, 1.0, 2.0, 5.0 };   // ×½ · ×1 · ×2 · ×5 — PlayRate'in katları
        private const double PlayRate = 1.2;   // ×1'in gerçek zamana oranı: gerçek hız izlerken ağır kalıyordu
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
            if (_my == null) { page.Add(Placeholder("No match today.")); return page; }
            _scoresSig = null; _statsSig = null; _formSig[0] = _formSig[1] = null; _shownEvents = 0;

            var head = Header(); page.Add(head);
            // Düzen (FM düzeni): üstte skor ve kontrol şeridi; gövde soldan sağa [rakip diziliş · altında MATCH STATS] · [saha · yorum] · [LATEST SCORES · puan tablosu];
            // en altta tam genişlikte şerit: solda TACTICS & SUBS, diziliş/stil, MENTALITY, INSTRUCTIONS, SHOUTS; ortada benim ilk 11'im (SUBS sekmesiyle yedekler); sağ ucunda SUBS sekmesi
            var body = new VisualElement(); body.AddToClassList("row"); body.style.flexGrow = 1; body.style.minHeight = 0; body.style.justifyContent = Justify.Center;
            var leftCol = LeftColumn(); body.Add(leftCol);
            // orta sütun saha genişliğindedir (yorum da o genişlikte); yan paneller sahaya bitişik, bütün satır ortalanır
            var centre = new VisualElement(); centre.style.flexGrow = 0; centre.style.flexShrink = 0; centre.style.minWidth = 0; centre.style.minHeight = 0; centre.style.marginRight = 8;
            var pitchHost = new VisualElement(); pitchHost.style.alignItems = Align.Center; pitchHost.style.flexShrink = 0; pitchHost.Add(Pitch()); centre.Add(pitchHost);
            _pitch.style.flexShrink = 0;   // saha ezilmesin: boy aşağıdaki bütçeden hesaplanır
            // Yorum: iki satır (son olaylar), sabit boy — saha ve alt şerit için yer kalsın
            // Yorum: başlıksız kutu, son üç olay; her satırın başında olayın takımının renginde küçük rozet (dakika + metin)
            var comm = new VisualElement(); comm.AddToClassList("mp-comm"); comm.style.flexGrow = 0; comm.style.flexShrink = 0; comm.style.marginTop = 6; comm.style.minWidth = 0; comm.style.height = CommHeight; comm.style.maxHeight = CommHeight; comm.style.overflow = Overflow.Hidden;
            _ticker = new VisualElement(); _ticker.AddToClassList("mp-ticker"); _ticker.style.flexGrow = 1; _ticker.style.minHeight = 0; comm.Add(_ticker);
            centre.Add(comm);
            body.Add(centre);
            var rightCol = RightColumn(); body.Add(rightCol);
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
                if (Mathf.Abs(_pitch.resolvedStyle.height - h) < 0.5f && Mathf.Abs(leftCol.resolvedStyle.width - side) < 0.5f) return;
                _pitch.style.height = h; _pitch.style.width = w; centre.style.width = w;
                leftCol.style.width = side; rightCol.style.width = side;
            }
            page.RegisterCallback<GeometryChangedEvent>(_ => FitPitch());
            bar.RegisterCallback<GeometryChangedEvent>(_ => FitPitch());

            RefreshLists(); RefreshBench(); RefreshScores(); RefreshStats(); _tableSig = null; RefreshTable(); _scene.Update(_clock, 0); ApplyScene();
            MatchAudio.Ensure().StartCrowd(); MatchAudio.Instance.SetQuiet(_skipping); _audioIdx = _my.Engine.FrameIndexAfter(_clock);
            _lastTick = DateTime.UtcNow.Ticks;
            _timer?.Pause();
            _timer = page.schedule.Execute(Tick).Every(50);
            page.RegisterCallback<DetachFromPanelEvent>(_ => _timer?.Pause());
            return page;
        }

        // =====================================================================
        // Kurulum: günün maçları, motorlar
        // =====================================================================
        private void Setup(Club club)
        {
            var today = World.Calendar.Today;
            foreach (var m in Session.MatchesOn(today).Where(m => !m.Played))
            {
                var (h, a, seed) = Session.MatchInputs(m);
                bool mine = m.HomeClubId == club.Id || m.AwayClubId == club.Id;
                var r = new Runner { Match = m, Home = h, Away = a, Seed = seed, Engine = new MatchSim(World) { KeepFrames = mine }, Mine = mine };
                r.Engine.Begin(h, a, seed);
                _runners.Add(r);
                if (r.Mine) _my = r;
            }
            _clock = 0; _paused = true; _status = null; _skipping = false; _hlEnd = 8; _hlChain = null;   // başlama vuruşu ve birkaç pas, sonra boş saha
            if (_my != null) _scene = new MatchScene(_my.Engine);
        }

        private bool MyHome => _my.Match.HomeClubId == MyClub.Id;
        private int MyTeam => MyHome ? 0 : 1;
        private Club HomeClub => World.GetClub(_my.Match.HomeClubId);
        private Club AwayClub => World.GetClub(_my.Match.AwayClubId);

        // =====================================================================
        // Zaman
        // =====================================================================
        private void Tick()
        {
            long now = DateTime.UtcNow.Ticks; double dt = (now - _lastTick) / 1e7; _lastTick = now;
            if (dt > 0.5) dt = 0.5;
            if (_paused || _finished) return;
            var e = _my.Engine;
            double before = _clock;
            if (!_skipping)
            {
                _clock += dt * Speeds[_speedIdx] * PlayRate;
                if (_hlEnd >= 0 && _clock >= _hlEnd)
                {
                    double ext = _hlChain != null ? HighlightEnd(_hlChain) : _hlEnd;   // tehlike hâlâ sürüyorsa (top hücum eden takımda, ileride) haylayt uzar — motor önden ürettikçe kesinleşir
                    if (ext > _hlEnd + 0.01) _hlEnd = ext;
                    else
                    {
                        _clock = _hlEnd;
                        var next = NextHighlight(_clock);
                        if (next != null && HighlightStart(next) <= _clock) EnterHighlight(next); else EnterSkip();   // sıradaki haylayt zaten başladıysa kesintisiz sürer
                    }
                }
            }
            else
            {
                // boş saha, saat hızlı: üretilmiş sahipliklerde sonraki haylayta kadar; motor aşağıda önden üretir
                var next = NextHighlight(before);
                double target = next == null ? double.MaxValue : Math.Max(HighlightStart(next), before);
                _clock = Math.Min(before + dt * SkipSpeed, target);
                if (next != null && _clock >= target) { _clock = target; EnterHighlight(next); }
            }
            if (_holdAt >= 0 && _clock >= _holdAt) { _holdAt = -1; MatchAudio.Instance?.Goal(); }   // gol sesi topun ağa girdiği karede; akış durmaz (top çizgide donup sonra ağa gitmez), sevinç hemen başlar
            // motorlar gösterim saatinin biraz önünde koşar (sonraki vuruşun hedefi bilinsin diye; komutlar yine sonraki sahiplikte)
            foreach (var r in _runners)
            {
                ApplyNewCommands(r);
                while (!r.Engine.Done && r.Engine.Clock <= _clock + Lookahead) { ApplyNewCommands(r); r.Engine.Step(); }
            }
            // devre arası: gösterim saati ilk yarının sonuna gelince dur (yarıyı taşan sahiplik varsa motor önce devre arasını işlesin: süre o zaman kesinleşir)
            if (!_halfPause && _clock >= e.Report.FirstHalfSeconds && !e.HalfTimeReached && !e.Done) { ApplyNewCommands(_my); e.Step(); }
            if (!_halfPause && e.HalfTimeReached && _clock >= e.Report.FirstHalfSeconds)
            {
                _halfPause = true; _clock = e.Report.FirstHalfSeconds; _paused = true;
                _skipping = false; _hlEnd = e.Report.FirstHalfSeconds + 8; _hlChain = null;   // ikinci yarı: başlama vuruşu gösterilir
                ShowEvents(); UpdateHeader(); _scene.Update(_clock, _clock - before); ApplyScene(); _status.text = "HALF-TIME — press ▶ to continue"; SetPlayIcon(false);
                return;
            }
            if (e.Done && _clock >= e.Report.TotalSeconds)
            {
                _clock = e.Report.TotalSeconds; _finished = true; _skipping = false;
                ShowEvents(); UpdateHeader(); RefreshLists(); RefreshScores(); RefreshStats(); RefreshTable(); _scene.Update(_clock, _clock - before); ApplyScene();
                _status.text = "FULL-TIME"; _contBtn.style.display = DisplayStyle.Flex; _pauseBtn.SetEnabled(false); _tacBtn.SetEnabled(false);
                MatchAudio.Instance?.SetQuiet(true);
                ShowFullTimeModal();   // maç sonu ekranı: skor, golcüler, istatistik, oyuncu puanları
                return;
            }
            ShowEvents(); UpdateHeader(); RefreshLists(); RefreshScores(); RefreshStats(); RefreshTable();
            _scene.Update(_clock, _clock - before); ApplyScene();
            PlayKicks();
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

        /// <summary>Kayıtlı ama motora uygulanmamış komutlar (ağdan gelenler dahil) sahiplik sırasına gelince uygulanır.</summary>
        private void ApplyNewCommands(Runner r)
        {
            foreach (var c in Session.MatchCommandsFor(r.Match))
            {
                if (r.Applied.Contains(c) || c.Chain > r.Engine.NextChain) continue;
                r.Applied.Add(c);
                int team = c.ClubId == r.Match.HomeClubId ? 0 : 1;
                if (c.Kind == 0) r.Engine.ApplySub(team, c.A, c.B, out _);
                else if (c.Kind == 2) r.Engine.ApplyInstructions(team, c.A, c.B);   // maç talimatları (iki int'e bölünmüş paket): 3–5 maç dakikası sonra etkir (motor bekletir)
                else r.Engine.ApplyTactic(team, (TacticStyle)c.A, (Mentality)c.B);
            }
        }

        // ---------- haylayt seçimi ----------
        /// <summary>Haylayt mı — gol tehlikesi ağırlıklı: gol ve büyük pozisyon (Highlight ≥ 3) ile kart/sakatlık her zaman; sıradan şut (Highlight 2) en yüksek xG'sine göre %100 (xG ≥ 0,06) / %80 (0,03–0,06) / %55 (uzak şut);
        /// şutsuz atak yalnız top ceza sahasına girdiyse (Depth ≥ 88,5 — kenar ortası ve korner sayılmaz; ≥ 6 sn) %30, orta sahada ya da son üçlüğün başında biten atak hiç; duran top (korner, son üçlükte serbest vuruş, penaltı) %45;
        /// ayrıca her 7,5 dakikalık pencerede henüz haylayt gösterilmediyse, pencerelerin %55'inde, pencerenin rastgele bir anından (%30–85) sonraki ilk sıradan sahiplik ("sıradan parça" — maça bağlanma hissi).</summary>
        private bool IsHighlight(MatchChain c)
        {
            if (c.Highlight >= 3) return true;
            if (c.Highlight == 2) { double xg = MaxXg(c); if (Noise(c.Index, 3) < (xg >= 0.06 ? 1.0 : xg >= 0.03 ? 0.8 : 0.55)) return true; }   // sıradan şut: xG ≥ 0,06 her zaman, 0,03–0,06 %80, uzak şut %55
            if (c.Highlight == 1 && c.Depth >= 88.5 && c.EndSecond - c.StartSecond >= 6 && Noise(c.Index, 4) < 0.30) return true;   // şutsuz ama ceza sahasına girmiş atak (sürüş, ikili mücadele, kesilen pas): %30
            if (SetPieceSecond(c) >= 0 && Noise(c.Index, 5) < 0.45) return true;   // duran top (korner, son üçlükte serbest vuruş, penaltı): %45 — haylayt doğrudan duran topla başlar
            foreach (var x in c.Events) if (x.Type == MatchEventType.YellowCard || x.Type == MatchEventType.RedCard || x.Type == MatchEventType.Injury) return true;
            int w = c.StartSecond / 450;   // 7,5 dakikalık pencereler: henüz haylayt gösterilmemiş pencerede %55 ile sıradan bir parça (maça bağlanma hissi)
            if (_shownWindows.Contains(w)) return false;
            double h1 = Noise(w, 1), h2 = Noise(w, 2);
            if (h1 >= 0.55) return false;
            double fillerAt = 450 * w + 450 * (0.3 + 0.55 * h2);
            return c.StartSecond >= fillerAt;
        }

        private static double MaxXg(MatchChain c) { double m = 0; foreach (var x in c.Events) if ((x.Type == MatchEventType.Chance || x.Type == MatchEventType.Goal) && x.Xg > m) m = x.Xg; return m; }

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
        private double HighlightStart(MatchChain c)
        {
            var e = _my.Engine; var r = e.Report;
            double half = r.FirstHalfSeconds, floor = c.StartSecond >= half ? half : 0;
            bool attackRight = AttacksRight(c);
            double Gx(SimFrame f) => attackRight ? f.BallX : MatchSim.L - f.BallX;
            KeyWindow(c, out double key, out _);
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
            if (f0.Dead) return Math.Max(floor, tf - 0.5);
            bool ownBox = Gx(f0) < 20;
            double start = tf, oppSince = -1;
            for (double t = tf - 0.5; t >= Math.Max(Math.Max(lo, tf - 8), key - 25); t -= 0.5)   // haylayt kilit andan en çok 25 sn önce başlar
            {
                var f = e.FrameAt(t, out _); if (f == null) break;
                if (f.Dead) { start = t - 0.5; break; }                       // taç, serbest vuruş, kale vuruşu: oradan
                if (Gx(f) > 60) break;                                         // daha önce ileride dolaşan top: o kısmı alma
                bool opp = f.Holder >= 0 && !ours11.Contains(f.Holder);
                if (opp) { if (ownBox) break; if (oppSince < 0) oppSince = t; if (oppSince - t >= 1.0) break; } else oppSince = -1;
                start = t;
            }
            var fl = e.FrameAt(start - 1.5, out _);
            if (fl != null && (fl.Dead || Gx(fl) <= 60)) start -= 1.5;   // giriş payı, ancak top orada da uzaktaysa (yoksa haylayt kale önünden başlardı)
            return Math.Max(floor, start);
        }

        /// <summary>Hücum eden takım sağa mı oynuyor: ev sahibi ilk yarı sağa hücum eder, ikinci yarı aynalanır.</summary>
        private bool AttacksRight(MatchChain c) => (c.Team == 0) != (c.StartSecond >= _my.Engine.Report.FirstHalfSeconds);

        private static bool IsKeyEvent(MatchEvent x) => x.Type == MatchEventType.Chance || x.Type == MatchEventType.Goal || x.Type == MatchEventType.YellowCard || x.Type == MatchEventType.RedCard || x.Type == MatchEventType.Injury || x.Type == MatchEventType.Penalty;

        /// <summary>Sahipliğin kilit penceresi. Çapa: gol, yoksa en yüksek xG'li kilit olay (şut, kart, sakatlık, penaltı); first = çapadan en çok 25 sn önceki ilk kilit olay, last = çapadan en çok 25 sn sonraki son kilit olay
        /// (aynı sahiplikte 73 sn arayla iki şut varsa haylayt ikisini birden kapsamaz, önemli olanı alır). Kilit olay yoksa ikisi de atağın en derin anıdır (top rakip kaleye en yakın) — motor o kareleri henüz üretmediyse eldekilerin en derini.</summary>
        private void KeyWindow(MatchChain c, out double first, out double last)
        {
            MatchEvent anchor = null;
            foreach (var x in c.Events) if (IsKeyEvent(x) && (anchor == null || x.Type == MatchEventType.Goal || (anchor.Type != MatchEventType.Goal && x.Xg > anchor.Xg))) anchor = x;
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

        /// <summary>Haylaytın bitişi: tehlike bitince. Golde golden 6 sn sonra (ağ + sevinç). Yoksa kilit andan (son kilit olay ya da şutsuz atakta en derin an) sonra kareler izlenir:
        /// top hücum eden takımdayken kesilmez — rakip kapınca ya da top oyun dışına çıkınca 2 sn sonra, top rakip kaleden 37 m'den uzağa alınıp 3 sn orada kalınca biter;
        /// en az kilit an + 4,5 sn, en çok sahipliğin bitişi + 3 sn. Motor henüz o kareleri üretmediyse eldeki son kareye göre geçici bir bitiş döner; Tick bitişe gelince yeniden hesaplar.</summary>
        private double HighlightEnd(MatchChain c)
        {
            var e = _my.Engine;
            KeyWindow(c, out _, out double from);   // son kilit olay (şut, kart…) ya da şutsuz atakta en derin an; faul, korner gibi sıradan olaylar haylaytı uzatmaz
            if (c.Goal) return from + 6.0;
            double end = from + 4.5;
            var ours11 = new HashSet<int>(e.Live(c.Team).Select(lp => lp.PlayerId));
            bool right = AttacksRight(c);
            double cap = c.EndSecond + 3.0, limit = Math.Min(c.EndSecond + 2.5, from + 30);   // şutsuz baskı en çok 30 sn uzar
            bool live = false, ours = true; double backSince = -1;   // ours: top havadayken (tutan yok) son tutana göre
            for (double t = from + 0.5; t <= limit; t += 0.5)
            {
                var f = e.FrameAt(t, out _);
                if (f == null || f.T < t - 0.3) break;   // kare henüz üretilmedi: eldeki kadarıyla (geçici) bitiş
                if (!f.Dead) live = true;
                if (f.Holder >= 0) ours = ours11.Contains(f.Holder);
                if (live && f.Dead) return Math.Max(end, t + 2.0);            // top oyun dışı (aut, taç, faul, kurtarış sonrası kale vuruşu)
                if (!ours) return Math.Max(end, t + 2.0);                      // rakip kaptı
                double gx = right ? f.BallX : MatchSim.L - f.BallX;
                if (ours && gx < 68) { if (backSince < 0) backSince = t; if (t - backSince >= 3) return Math.Max(end, backSince + 1.5); }   // atak bitti, top geriye alındı
                else backSince = -1;
                end = Math.Max(end, Math.Min(t + 2.5, cap));
            }
            return end;
        }

        /// <summary>Golün ağa girdiği an: şut olayından sonra topun kale çizgisini geçtiği (ölü) ilk kare; kare yoksa vuruş + 0,8 sn.</summary>
        private double NetSecond(int shotSecond)
        {
            var e = _my.Engine;
            for (double t = shotSecond; t <= shotSecond + 3.0; t += 0.5)
            {
                var f = e.FrameAt(t, out _); if (f == null) break;
                if (f.T >= shotSecond && f.Dead && (f.BallX > MatchSim.L || f.BallX < 0)) return Math.Max(shotSecond, f.T);   // ölü karenin kendisi: top ağda (0,1 sn öncesi topu çizginin önünde yakalıyordu)
            }
            return shotSecond + 0.8;
        }

        private void EnterHighlight(MatchChain c)
        {
            _skipping = false; _hlChain = c; _hlEnd = HighlightEnd(c); _shownWindows.Add(c.StartSecond / 450); _shownChains.Add(c.Index);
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
            var hn = new Label(hc?.Name ?? "?"); hn.AddToClassList("mp-team"); left.Add(hn); left.Add(ClubLogos.Badge(hc, 40, 12));
            h.Add(left);
            _score = new Label("0 - 0"); _score.AddToClassList("mp-score"); h.Add(_score);
            var right = new VisualElement(); right.AddToClassList("row"); right.style.alignItems = Align.Center; right.style.flexGrow = 1;
            right.Add(ClubLogos.Badge(ac, 40, 12)); var an = new Label(ac?.Name ?? "?"); an.AddToClassList("mp-team"); right.Add(an);
            h.Add(right);
            var ctl = new VisualElement(); ctl.AddToClassList("row"); ctl.AddToClassList("mp-ctl");
            _clockLbl = new Label("0'"); _clockLbl.AddToClassList("mp-clock"); ctl.Add(_clockLbl);
            _status = new Label(GameSession.CompetitionLabel(_my.Match.Competition) + " — press ▶ to kick off"); _status.AddToClassList("mp-status"); ctl.Add(_status);
            var sp = new VisualElement(); sp.style.flexGrow = 1; ctl.Add(sp);
            _pauseBtn = new Button(TogglePause) { text = "", tooltip = "Play / pause" }; _pauseBtn.AddToClassList("tool-btn"); _pauseBtn.AddToClassList("mp-btn"); _pauseBtn.AddToClassList("play");
            _playIcon = new VisualElement { pickingMode = PickingMode.Ignore }; _playIcon.AddToClassList("mp-play-icon"); _playIcon.generateVisualContent += DrawPlayIcon; _pauseBtn.Add(_playIcon); ctl.Add(_pauseBtn);
            for (int i = 0; i < Speeds.Length; i++)
            {
                int idx = i; var b = new Button(() => { _speedIdx = idx; RefreshSpeedButtons(); }) { text = i == 0 ? "×½" : $"×{Speeds[i]:0}" }; b.AddToClassList("tool-btn"); b.AddToClassList("mp-btn"); b.name = "spd" + i; ctl.Add(b);
            }
            var namesToggle = new Toggle("NAMES") { value = true, tooltip = "Show every player's name" }; namesToggle.AddToClassList("mp-toggle");
            namesToggle.RegisterValueChangedCallback(e => _pitch?.EnableInClassList("names", e.newValue)); ctl.Add(namesToggle);
            _contBtn = new Button(() => { MatchAudio.Instance?.StopCrowd(); UIShell.Instance.MatchWatched(_my.Match.Key); UIShell.Instance.AfterMatch(); }) { text = "CONTINUE  ▶▶" }; _contBtn.AddToClassList("setup-btn"); _contBtn.AddToClassList("compact"); _contBtn.style.display = DisplayStyle.None; _contBtn.style.marginLeft = 10; ctl.Add(_contBtn);
            var exit = new Button(() => { if (!_paused && !_finished) TogglePause(); MatchAudio.Instance?.StopCrowd(); UIShell.Instance.ExitMatch(); }) { text = "EXIT", tooltip = "Leave the match screen (PLAY MATCH brings you back where you left off)" }; exit.AddToClassList("tool-btn"); exit.AddToClassList("mp-btn"); exit.AddToClassList("danger"); exit.style.marginLeft = 14; ctl.Add(exit);
            var box = new VisualElement(); box.Add(h); box.Add(ctl);
            RefreshSpeedButtons();
            return box;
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

        private void RefreshSpeedButtons()
        {
            var root = _pauseBtn?.parent; if (root == null) return;
            for (int i = 0; i < Speeds.Length; i++) root.Q<Button>("spd" + i)?.EnableInClassList("on", i == _speedIdx);
        }

        private void TogglePause()
        {
            if (_finished) return;
            _paused = !_paused; SetPlayIcon(!_paused); MatchAudio.Instance?.SetPaused(_paused);
            if (!_paused && _halfPause && Math.Abs(_clock - _my.Engine.Report.FirstHalfSeconds) < 0.01) MatchAudio.Instance?.Whistle(1);
            if (!_paused) { _lastTick = DateTime.UtcNow.Ticks; _status.text = GameSession.CompetitionLabel(_my.Match.Competition) + (_skipping ? "  ▶▶" : ""); }
            else _status.text = "PAUSED";
        }

        private void UpdateHeader()
        {
            var r = _my.Engine.Report;
            int hg = 0, ag = 0; foreach (var e in r.Events) { if (e.Second > _clock) break; if (e.Type == MatchEventType.Goal) { if (e.Team == 0) hg++; else ag++; } }
            _score.text = $"{hg} - {ag}";
            // Saat MM:SS: ikinci yarı 45:00'dan sayar; uzatmada 45+1:12 / 90+2:05
            bool second = _clock >= r.FirstHalfSeconds;
            double sec = second ? 45 * 60 + (_clock - r.FirstHalfSeconds) : _clock;
            int base_ = second ? 90 : 45, mm = (int)(sec / 60), ss = (int)(sec % 60);
            string txt = mm >= base_ ? $"{base_}+{mm - base_}:{ss:00}" : $"{mm:00}:{ss:00}";
            _clockLbl.text = txt; if (_skipClock != null) _skipClock.text = txt;
        }

        // =====================================================================
        // Yan paneller: 11'ler ve puanlar; diğer maçlar
        // =====================================================================
        /// <summary>Sol sütun: rakibin dizilişi, altında MATCH STATS (benim ilk 11'im alt şeritte).</summary>
        private VisualElement LeftColumn()
        {
            var col = new VisualElement(); col.style.width = SideWidth; col.style.flexShrink = 0; col.style.marginRight = 8;
            col.Add(FormPanel(false));
            var stw = Widget("MATCH STATS", out var stb, 0f); stw.style.marginRight = 0; stw.style.marginTop = 8; _stats = new VisualElement(); stb.Add(_stats); col.Add(stw);
            return col;
        }

        /// <summary>Sağ sütun: LATEST SCORES ve canlı puan tablosu (varsa); sığmazsa kaydırılır.</summary>
        private VisualElement RightColumn()
        {
            var col = new VisualElement(); col.style.width = SideWidth; col.style.flexShrink = 0; col.style.minHeight = 0;
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.style.flexGrow = 1; scroll.style.minHeight = 0; scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            // LATEST SCORES sabit yükseklikte (240 px ≈ 9 satır), kendi içinde kayar; puan tablosu altında
            var scw = Widget("LATEST SCORES", out var scb, 0f); scw.style.marginRight = 0; scw.style.flexShrink = 0;
            var ssv = new ScrollView(ScrollViewMode.Vertical); ssv.AddToClassList("mp-score-scroll"); ssv.horizontalScrollerVisibility = ScrollerVisibility.Hidden; ssv.verticalScrollerVisibility = ScrollerVisibility.Auto;
            _scores = new VisualElement(); ssv.Add(_scores); scb.Add(ssv); scroll.Add(scw);
            if (HasTable())
            {
                var tw = Widget(_my.Match.Competition == CompetitionKind.SuperLig ? "LEAGUE TABLE" : "STANDINGS", out var tb, 0f); tw.style.marginTop = 8; tw.style.marginRight = 0;
                _table = new VisualElement(); tb.Add(_table); scroll.Add(tw);
            }
            else _table = null;
            col.Add(scroll);
            return col;
        }

        private const int SideWidth = 320, FormWidth = 320, MinSideWidth = 300, CommHeight = 62;

        /// <summary>Diziliş paneli (sahanın hemen yanında): kulübün adıyla diziliş sahası (Tactics sayfasındaki düzen: yer kartları, altında canlı puan).</summary>
        private VisualElement FormPanel(bool mine)
        {
            int team = mine ? MyTeam : 1 - MyTeam;
            var club = team == 0 ? HomeClub : AwayClub;
            var w = Widget((club?.Name ?? "?").ToUpperInvariant(), out var body, 0f); w.style.width = new Length(100, LengthUnit.Percent); w.style.flexShrink = 0; w.style.marginRight = 0;
            _formHost[team] = new VisualElement(); _formHost[team].style.alignItems = Align.Center; _formSig[team] = null; body.Add(_formHost[team]);   // diziliş sahası en çok 340 px, ortalı (yan panel genişleyince kartlar yayılmaz)
            return w;
        }

        private VisualElement _table; private string _tableSig;
        private bool HasTable() => _my.Match.Competition == CompetitionKind.SuperLig || _my.Match.Competition == CompetitionKind.EuropaLeague || _my.Match.Competition == CompetitionKind.ChampionsLeague;

        private sealed class TRow { public int ClubId; public int P, W, D, L, GF, GA, Pts; public int GD => GF - GA; public bool Live; }

        /// <summary>Canlı puan tablosu: oynanmış maçlar + günün canlı skorları (gösterim saatine kadar, sanki bitmiş gibi). Süper Lig'de 20 takım; Avrupa'da lig evresi tablosu, benim kulübümün çevresi.</summary>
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
            foreach (var r in _runners.Where(r => r.Match.Competition == comp))
            {
                int hg = 0, ag = 0; foreach (var e in r.Engine.Report.Events) { if (e.Second > _clock) break; if (e.Type == MatchEventType.Goal) { if (e.Team == 0) hg++; else ag++; } }
                Add(r.Match.HomeClubId, r.Match.AwayClubId, hg, ag, true);
            }
            var list = rows.Values.OrderByDescending(r => r.Pts).ThenByDescending(r => r.GD).ThenByDescending(r => r.GF).ThenBy(r => World.GetClub(r.ClubId)?.Name).ToList();
            string sig = string.Join("|", list.Select(r => $"{r.ClubId}:{r.P}:{r.GD}:{r.Pts}")); if (sig == _tableSig) return; _tableSig = sig;
            _table.Clear();
            int myId = MyClub.Id, oppId = MyHome ? _my.Match.AwayClubId : _my.Match.HomeClubId;
            int start = 0, count = list.Count;
            if (comp != CompetitionKind.SuperLig) { int myIdx = list.FindIndex(r => r.ClubId == myId); start = Math.Max(0, Math.Min(list.Count - 12, myIdx - 5)); count = Math.Min(12, list.Count - start); }
            var head = new VisualElement(); head.AddToClassList("row"); head.AddToClassList("mp-tbl-row"); head.AddToClassList("head");
            foreach (var (t, cls) in new[] { ("POS", "mp-tbl-pos"), ("TEAM", "mp-tbl-team"), ("PLD", "mp-tbl-num"), ("GD", "mp-tbl-num"), ("PTS", "mp-tbl-num") }) { var l = new Label(t); l.AddToClassList(cls); head.Add(l); }
            _table.Add(head);
            for (int i = start; i < start + count; i++)
            {
                var r = list[i]; var c = World.GetClub(r.ClubId);
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("mp-tbl-row");
                if (r.ClubId == myId) row.AddToClassList("mine"); else if (r.ClubId == oppId) row.AddToClassList("opp");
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

        /// <summary>Diziliş sahası: kadro değişmediyse yalnızca puan/enerji/işaret güncellenir; değişiklikte yeniden kurulur.</summary>
        private void RefreshFormation(int team)
        {
            var host = _formHost[team]; if (host == null) return;
            var live = _my.Engine.Live(team).Where(p => p.OnPitch).ToList();
            string sig = string.Join(",", live.OrderBy(p => p.PlayerId).Select(p => $"{p.PlayerId}:{p.Slot}"));
            if (sig != _formSig[team])
            {
                _formSig[team] = sig; host.Clear(); _formCards[team].Clear();
                var pitch = new VisualElement(); pitch.AddToClassList("mp-form-pitch"); pitch.style.maxWidth = 340;
                foreach (var cls in new[] { "mp-form-half", "mp-form-circle", "mp-form-box-top", "mp-form-box-bottom" }) { var l = new VisualElement(); l.AddToClassList(cls); l.pickingMode = PickingMode.Ignore; pitch.Add(l); }
                var xs = CardPositions(live.Select(p => p.Slot));
                foreach (var lp in live)
                {
                    var p = World.GetPlayer(lp.PlayerId); var slot = Lineup.Slot(lp.Slot); if (p == null || slot == null) continue;
                    var card = new VisualElement(); card.AddToClassList("tac-card"); card.AddToClassList("mp-fcard"); card.AddToClassList(SquadPage.SlotGroupClass(slot.Code));
                    var head = new VisualElement(); head.AddToClassList("tac-card-head"); head.AddToClassList("mp-fcard-head");
                    var code = new Label($"{(Num(p) > 0 ? Num(p) + " · " : "")}{slot.Code}"); code.AddToClassList("tac-card-code"); head.Add(code); card.Add(head);
                    var name = new Label(Short(p.Name)); name.AddToClassList("tac-card-name"); name.AddToClassList("mp-fcard-name"); card.Add(name);
                    var rt = new Label("6.7"); rt.AddToClassList("mp-frating"); card.Add(rt);
                    var mk = new Label("") { pickingMode = PickingMode.Ignore }; mk.AddToClassList("mp-fmarks"); card.Add(mk);
                    var en = new VisualElement(); en.AddToClassList("mp-fenergy"); card.Add(en);
                    card.tooltip = p.Name; var pp = p; card.RegisterCallback<ClickEvent>(_ => OpenPlayer(pp));   /* rakip oyuncu da açılır */
                    card.style.position = UnityEngine.UIElements.Position.Absolute;
                    card.style.left = new Length(xs.TryGetValue(slot.Code, out var px) ? px : ColX[slot.Col], LengthUnit.Percent);
                    card.style.top = new Length(RowY[slot.Row], LengthUnit.Percent);
                    card.style.translate = new Translate(new Length(-50, LengthUnit.Percent), new Length(-50, LengthUnit.Percent));
                    pitch.Add(card);
                    _formCards[team][lp.PlayerId] = (rt, en, mk);
                }
                host.Add(pitch);
            }
            foreach (var lp in live)
            {
                if (!_formCards[team].TryGetValue(lp.PlayerId, out var c)) continue;
                double rating = _finished ? lp.Rec.Rating : lp.Rec.RatingAt(_clock / Math.Max(1.0, _my.Engine.Report.TotalSeconds > 0 ? _my.Engine.Report.TotalSeconds : 5600));   // canlı puan: maç ilerledikçe açılır (erken dakikalarda birkaç olay puanı uçurmaz)
                c.rating.text = rating.ToString("0.0");
                RatingStyle(c.rating, rating);
                c.energy.style.width = new Length((float)Math.Max(0, Math.Min(100, lp.Energy)), LengthUnit.Percent);
                c.energy.style.backgroundColor = lp.Energy >= 70 ? AttrHigh : lp.Energy >= 45 ? AttrMid : AttrLow;
                string marks = (lp.Rec.Goals > 0 ? new string('⚽', Math.Min(3, lp.Rec.Goals)) : "") + (lp.Rec.Red ? " ▮" : lp.Rec.Yellow > 0 ? " ▮" : "");
                c.marks.text = marks; c.marks.style.color = lp.Rec.Red ? AttrLow : AttrMid;
            }
        }

        /// <summary>Tactics sayfasındaki yatay sıkışma: kanatlar %10/%90 sabit, ortadakiler dolu sayısına göre eşit aralık.</summary>
        private static Dictionary<string, float> CardPositions(IEnumerable<string> slots)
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
        private readonly Dictionary<int, (Label rating, VisualElement energy, Label marks)> _stripCards = new Dictionary<int, (Label, VisualElement, Label)>();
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
            _mentDd = new DropdownField(ments, 0) { tooltip = "Mentality — applies from the next possession (10 familiarity)" }; _mentDd.AddToClassList("years-dd"); _mentDd.AddToClassList("tac-dd"); _mentDd.AddToClassList("mp-ment-dd");
            _mentDd.RegisterValueChangedCallback(ev =>
            {
                if (_finished || _mentDd.index < 0) return;
                var cur = e.TacticOf(team); var mt = Tactic.Mentalities[_mentDd.index]; if (cur == null || mt == cur.Mentality) return;
                var r = Boot.Send(new MatchTacticCommand { MatchKey = _my.Match.Key, Chain = e.NextChain, Style = (int)cur.Style, Mentality = (int)mt });
                if (!r.Ok) { UIShell.Instance.Toast(r.Message); RefreshBarLabels(); return; }
                ApplyNewCommands(_my); UIShell.Instance.Toast($"Mentality: {Tactic.MentalityLabel(mt)}"); RefreshBarLabels();
            });
            ment.Add(_mentDd); row.Add(ment);
            var btns = new VisualElement(); btns.AddToClassList("mp-bar-btns");
            var ins = new Button(ShowInstructionsModal) { text = "INSTRUCTIONS", tooltip = "Match instructions — reach the players in 3–5 minutes" }; ins.AddToClassList("tool-btn"); ins.AddToClassList("mp-bar-btn"); btns.Add(ins);
            var shouts = new Button(ShowShouts) { text = "SHOUTS", tooltip = "Touchline shouts" }; shouts.AddToClassList("tool-btn"); shouts.AddToClassList("mp-bar-btn"); btns.Add(shouts);
            row.Add(btns);
            left.Add(row);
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
            string form = (MyHome ? _my.Home : _my.Away).Lineup?.FormationName ?? "?";
            _formLbl.text = $"{form}  —  {Tactic.StyleLabel(tac.Style)}";
            var ments = Tactic.Mentalities.Select(Tactic.MentalityLabel).ToList();
            int idx = ments.IndexOf(Tactic.MentalityLabel(tac.Mentality)); if (idx >= 0 && _mentDd.index != idx) _mentDd.SetValueWithoutNotify(ments[idx]);
        }

        /// <summary>Şerit yeniden kurulur (değişiklik, SUBS sekmesi).</summary>
        private void RefreshBench() { _stripSig = null; RefreshStrip(); }

        /// <summary>İlk 11 (saha sırasıyla: kaleci → forvet) ya da yedekler (oynamamışlar, sonra çıkanlar dakikasıyla soluk); kadro değişmediyse yalnız puan, enerji ve işaret güncellenir.</summary>
        private void RefreshStrip()
        {
            if (_bench == null) return;
            var live = _my.Engine.Live(MyTeam).ToList();
            var shown = _showSubs
                ? live.Where(p => !p.OnPitch && !p.Used).OrderBy(p => Lineup.Order(p.Slot)).Concat(live.Where(p => !p.OnPitch && p.Used).OrderBy(p => p.Rec.OffSecond)).ToList()
                : live.Where(p => p.OnPitch).OrderBy(p => Lineup.Order(p.Slot)).ToList();
            string sig = (_showSubs ? "S:" : "X:") + string.Join(",", shown.Select(p => $"{p.PlayerId}:{p.Slot}:{(p.Used ? 1 : 0)}{(p.Rec.Red ? "R" : "")}"));
            if (sig != _stripSig)
            {
                _stripSig = sig; _bench.Clear(); _stripCards.Clear();
                _subsTab?.EnableInClassList("on", _showSubs); if (_subsTab != null) _subsTab.text = _showSubs ? "X\nI" : "S\nU\nB\nS";
                foreach (var lp in shown)
                {
                    var p = World.GetPlayer(lp.PlayerId); if (p == null) continue;
                    string pos = lp.OnPitch ? lp.Slot : lp.Used ? $"{(lp.Rec.Red ? "sent off" : "off")} {lp.Rec.OffSecond / 60 + 1}'" : PositionFormat.Fm(p.Position, System.Array.Empty<Position>());
                    var card = StripCard(p, pos, lp.OnPitch, lp.Used, lp.Rec.Red);
                    if (lp.Used) card.Q<Label>(className: "mp-xrating").text = pos;   // çıkan / atılan: rozette dakika
                    _bench.Add(card);
                }
                if (shown.Count == 0) { var none = new Label(_showSubs ? "No substitutes left." : ""); none.AddToClassList("muted"); _bench.Add(none); }
            }
            foreach (var lp in shown)
            {
                if (!_stripCards.TryGetValue(lp.PlayerId, out var c)) continue;
                if (lp.OnPitch)
                {
                    double rating = _finished ? lp.Rec.Rating : lp.Rec.RatingAt(_clock / Math.Max(1.0, _my.Engine.Report.TotalSeconds > 0 ? _my.Engine.Report.TotalSeconds : 5600));
                    c.rating.text = rating.ToString("0.0");
                    RatingStyle(c.rating, rating);
                }
                double en = lp.OnPitch || lp.Used ? lp.Energy : World.GetPlayer(lp.PlayerId)?.Condition ?? 0;
                c.energy.style.width = new Length((float)Math.Max(0, Math.Min(100, en)), LengthUnit.Percent);
                c.energy.style.backgroundColor = en >= 70 ? AttrHigh : en >= 45 ? AttrMid : AttrLow; c.energy.tooltip = $"Condition {en:0}%";
                string marks = (lp.Rec.Goals > 0 ? new string('⚽', Math.Min(3, lp.Rec.Goals)) : "") + (lp.Rec.Red ? " ▮" : lp.Rec.Yellow > 0 ? " ▮" : "");
                c.marks.text = marks; c.marks.style.color = lp.Rec.Red ? AttrLow : AttrMid;
            }
        }

        /// <summary>Şerit kartı: diziliş panelindeki kartın büyüğü, yan yana — renkli başlıkta numara · yer kodu (mevki grubunun rengi), ad, canlı puan rozeti (yedekte mevki / çıkış dakikası), sağ üstte gol ve kart işareti, altta enerji çizgisi. Tıklayınca oyuncu sayfası.</summary>
        private VisualElement StripCard(Player p, string slot, bool onPitch, bool used, bool red)
        {
            var card = new VisualElement(); card.AddToClassList("tac-card"); card.AddToClassList("mp-xcard"); card.AddToClassList(onPitch ? SquadPage.SlotGroupClass(slot) : GroupClass(p.Position)); if (used) card.AddToClassList("off");
            var head = new VisualElement(); head.AddToClassList("tac-card-head"); head.AddToClassList("mp-xcard-head");
            var code = new Label($"{(Num(p) > 0 ? Num(p) + " · " : "")}{(onPitch ? slot : PosCode(p.Position))}"); code.AddToClassList("tac-card-code"); code.AddToClassList("mp-xcard-code"); head.Add(code); card.Add(head);
            var name = new Label(Short(p.Name)); name.AddToClassList("tac-card-name"); name.AddToClassList("mp-xcard-name"); card.Add(name);
            var rt = new Label(onPitch || used ? "6.7" : slot); rt.AddToClassList("mp-frating"); rt.AddToClassList("mp-xrating"); if (!onPitch && !used) rt.AddToClassList("sub"); if (red) rt.style.color = AttrLow; card.Add(rt);
            var mk = new Label("") { pickingMode = PickingMode.Ignore }; mk.AddToClassList("mp-fmarks"); mk.AddToClassList("mp-xmarks"); card.Add(mk);
            var track = new VisualElement(); track.AddToClassList("mp-xtrack"); var en = new VisualElement(); en.AddToClassList("mp-xenergy"); track.Add(en); card.Add(track);   // kondisyon çubuğu: sabit 56 px ray, dolgu yüzde
            card.tooltip = p.Name; var pp = p; card.RegisterCallback<ClickEvent>(_ => OpenPlayer(pp));
            _stripCards[p.Id] = (rt, en, mk);
            return card;
        }

        private static string PosCode(Position p) => p switch
        {
            Position.GK => "GK", Position.RB => "DR", Position.LB => "DL", Position.CB => "DC", Position.CDM => "DM", Position.CM => "MC", Position.CAM => "AMC",
            Position.RM => "MR", Position.LM => "ML", Position.RW => "AMR", Position.LW => "AML", _ => "ST",
        };
        private static string GroupClass(Position p) => p.Group() switch { PositionGroup.Goalkeeper => "gk", PositionGroup.Defender => "def", PositionGroup.Forward => "fwd", _ => "mid" };

        /// <summary>SHOUTS: FM'deki altı bağırış; takım moraline / performansına etkisi henüz motorda yoktur (seçim yalnız bildirim verir).</summary>
        private void ShowShouts()
        {
            if (_finished) return;
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.style.width = 360;
            var t = new Label("SHOUTS"); t.AddToClassList("modal-title"); card.Add(t);
            foreach (var sh in new[] { "Encourage", "Demand More", "Concentrate", "Calm Down", "Praise", "Berate" })
            {
                var b = new Button(() => { UIShell.Instance.CloseModal(); UIShell.Instance.Toast($"{sh} — shouts have no effect on the match yet."); }) { text = sh.ToUpperInvariant() };
                b.AddToClassList("tool-btn"); b.style.height = 32; b.style.marginBottom = 6; card.Add(b);
            }
            var close = new Button(() => UIShell.Instance.CloseModal()) { text = "CLOSE" }; close.AddToClassList("tool-btn"); close.style.height = 32; close.style.marginTop = 6; card.Add(close);
            UIShell.Instance.ShowModal(card);
        }

        private string _scoresSig;
        /// <summary>Günün diğer maçları (kilit adım): amblem, ad, skor; altında golcüler (dakika). Değişmediyse yeniden çizilmez.</summary>
        private void RefreshScores()
        {
            if (_scores == null) return;
            var sb = new System.Text.StringBuilder();
            var rows = new List<(Runner r, int hg, int ag, List<MatchEvent> goals)>();
            foreach (var r in _runners.Where(x => !x.Mine))
            {
                var goals = r.Engine.Report.Events.Where(e => e.Second <= _clock && e.Type == MatchEventType.Goal).ToList();
                int hg = goals.Count(g => g.Team == 0), ag = goals.Count - hg;
                rows.Add((r, hg, ag, goals)); sb.Append(r.Match.Key).Append(hg).Append(ag).Append(goals.Count);
            }
            string sig = sb.ToString(); if (sig == _scoresSig) return; _scoresSig = sig;
            _scores.Clear();
            foreach (var (r, hg, ag, goals) in rows)
            {
                var hc = World.GetClub(r.Match.HomeClubId); var ac = World.GetClub(r.Match.AwayClubId);
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("mp-score-row");
                var comp = new Label(ShortComp(r.Match.Competition)); comp.AddToClassList("mp-score-comp"); row.Add(comp);
                var h = new Label(ClubLabel(hc)); h.AddToClassList("mp-score-team"); h.style.unityTextAlign = TextAnchor.MiddleRight; row.Add(h);
                var hb = ClubLogos.Badge(hc, 18); hb.style.marginLeft = 4; hb.style.marginRight = 4; hb.style.flexShrink = 0; row.Add(hb);
                var sc = new Label($"{hg} : {ag}"); sc.AddToClassList("mp-score-val"); row.Add(sc);
                var ab = ClubLogos.Badge(ac, 18); ab.style.marginLeft = 4; ab.style.marginRight = 4; ab.style.flexShrink = 0; row.Add(ab);
                var a = new Label(ClubLabel(ac)); a.AddToClassList("mp-score-team"); row.Add(a);
                _scores.Add(row);
                if (goals.Count > 0)
                {
                    var gl = new VisualElement(); gl.AddToClassList("row"); gl.AddToClassList("mp-score-goals");
                    var gh = new Label(string.Join(", ", goals.Where(g => g.Team == 0).Select(g => $"{Sur(g.PlayerId)} ({g.Minute})"))); gh.AddToClassList("mp-score-scorers"); gh.style.unityTextAlign = TextAnchor.MiddleRight; gl.Add(gh);
                    var ga = new Label(string.Join(", ", goals.Where(g => g.Team == 1).Select(g => $"{Sur(g.PlayerId)} ({g.Minute})"))); ga.AddToClassList("mp-score-scorers"); gl.Add(ga);
                    _scores.Add(gl);
                }
            }
            if (_scores.childCount == 0) _scores.Add(Muted("No other matches today."));
        }

        private string Sur(int id) { var p = World.GetPlayer(id); if (p == null) return "?"; int i = p.Name.LastIndexOf(' '); return i < 0 ? p.Name : p.Name.Substring(i + 1); }

        /// <summary>Kulüp adı (skor satırı, puan tablosu): kısa ad varsa o; yoksa adı (kayıttan gelen boş kısa ad adı gizlemez).</summary>
        private static string ClubLabel(Club c) => c == null ? "?" : c.Name;   // puan tablosu, son skorlar, maç sonu: kulübün adı (3 harfli kısa kod yalnız skor başlığında — StatHead)
        /// <summary>İstatistik başlığı: kısa ad; yoksa kulüp adının ilk üç harfi büyük (Girona FC → GIR).</summary>
        private static string StatHead(Club c) => c == null ? "?" : !string.IsNullOrWhiteSpace(c.ShortName) ? c.ShortName : new string(c.Name.Where(char.IsLetter).Take(3).ToArray()).ToUpperInvariant();

        /// <summary>Gösterim saatine kadar olan olaylardan takım istatistikleri (motor bir sahiplik önde olabilir): şut, isabet, xG, dışarı/blok, büyük pozisyon, top, korner, faul, düello, kart.</summary>
        private (int shots, int on, double xg, int off, int big, int poss, int corners, int fouls, int duelsW, int duelsL, int yel, int red, int tackles, int intercepts) LiveStats(int team)
        {
            var rep = _my.Engine.Report; int shots = 0, on = 0, off = 0, big = 0, corners = 0, fouls = 0, dw = 0, dl = 0, yel = 0, red = 0, tk = 0, ic = 0; double xg = 0;
            foreach (var e in rep.Events)
            {
                if (e.Second > _clock) break;
                switch (e.Type)
                {
                    case MatchEventType.Chance: case MatchEventType.Goal:
                        if (e.Team != team) break;
                        shots++; xg += e.Xg; if (e.Xg >= 0.2) big++;
                        if (e.Type == MatchEventType.Goal || e.Outcome == ShotOutcome.Saved) on++; else off++;
                        break;
                    case MatchEventType.Corner: if (e.Team == team) corners++; break;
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
            int mine = 0, all = 0;
            foreach (var c in rep.Chains) { if (c.StartSecond > _clock) break; int end = Math.Min(c.EndSecond, (int)_clock); int d = Math.Max(0, end - c.StartSecond); all += d; if (c.Team == team) mine += d; }
            int poss = all == 0 ? 50 : (int)Math.Round(100.0 * mine / all);
            return (shots, on, xg, off, big, poss, corners, fouls, dw, dl, yel, red, tk, ic);
        }

        private string _statsSig;
        private void RefreshStats()
        {
            if (_stats == null) return;
            var a = LiveStats(0); var b = LiveStats(1);
            string sig = $"{a}{b}"; if (sig == _statsSig) return; _statsSig = sig;
            _stats.Clear();
            var head = new VisualElement(); head.AddToClassList("row"); head.AddToClassList("mp-stat-row"); head.AddToClassList("head");
            var hl = new Label(StatHead(HomeClub)); hl.AddToClassList("mp-stat-val"); head.Add(hl);   // kısa ad yoksa kulüp adının ilk üç harfi (Girona FC → GIR)
            var ht = new Label("STATISTIC"); ht.AddToClassList("mp-stat-name"); head.Add(ht);
            var hr = new Label(StatHead(AwayClub)); hr.AddToClassList("mp-stat-val"); hr.style.unityTextAlign = TextAnchor.MiddleRight; head.Add(hr);
            _stats.Add(head);
            void Row(string name, string l, string r)
            {
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("mp-stat-row");
                var ll = new Label(l); ll.AddToClassList("mp-stat-val"); row.Add(ll);
                var nl = new Label(name); nl.AddToClassList("mp-stat-name"); row.Add(nl);
                var rl = new Label(r); rl.AddToClassList("mp-stat-val"); rl.style.unityTextAlign = TextAnchor.MiddleRight; row.Add(rl);
                _stats.Add(row);
            }
            Row("Shots", a.shots.ToString(), b.shots.ToString());
            Row("On Target", a.on.ToString(), b.on.ToString());
            Row("xG", a.xg.ToString("0.00"), b.xg.ToString("0.00"));
            Row("Off Target / Blocked", a.off.ToString(), b.off.ToString());
            Row("Clear Cut Chances", a.big.ToString(), b.big.ToString());
            Row("Possession", $"{a.poss}%", $"{b.poss}%");
            Row("Corners", a.corners.ToString(), b.corners.ToString());
            Row("Fouls", a.fouls.ToString(), b.fouls.ToString());
            Row("Duels Won", a.duelsW + a.duelsL > 0 ? $"{100 * a.duelsW / (a.duelsW + a.duelsL)}% ({a.duelsW}/{a.duelsW + a.duelsL})" : "-", b.duelsW + b.duelsL > 0 ? $"{100 * b.duelsW / (b.duelsW + b.duelsL)}% ({b.duelsW}/{b.duelsW + b.duelsL})" : "-");
            Row("Tackles Won", a.tackles.ToString(), b.tackles.ToString());
            Row("Interceptions", a.intercepts.ToString(), b.intercepts.ToString());
            Row("Yellow Cards", a.yel.ToString(), b.yel.ToString());
            Row("Red Cards", a.red.ToString(), b.red.ToString());
        }

        private static string ShortComp(CompetitionKind c) => c switch { CompetitionKind.SuperLig => "SL", CompetitionKind.ChampionsLeague => "CL", CompetitionKind.EuropaLeague => "EL", CompetitionKind.FaCup => "FA", _ => "FR" };

        /// <summary>Puan rozeti (FM): 7,0+ yeşil, 6,5–6,9 gri, 6,5 altı turuncu; yazı beyaz, altlık yuvarlak (mp-frating).</summary>
        private static void RatingStyle(Label l, double rating)
        {
            bool green = rating >= 7.0;
            l.style.color = green ? new Color(0.06f, 0.08f, 0.06f) : Color.white;   // yeşil rozette siyah yazı (FM), gri ve turuncuda beyaz
            l.style.backgroundColor = green ? new Color(0.38f, 0.72f, 0.22f) : rating >= 6.5 ? new Color(0.25f, 0.27f, 0.31f) : new Color(0.85f, 0.50f, 0.12f);
        }

        private static void ColorDot(Label l, Club c)
        {
            l.style.backgroundColor = SetupFlow.ParseColor(c?.PrimaryColor, new Color(0.3f, 0.3f, 0.4f));
            l.style.color = SetupFlow.ParseColor(c?.SecondaryColor, Color.white);
        }

        private static string Short(string name)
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
                if (e.Second > _clock) break;
                if (string.IsNullOrEmpty(e.Text)) continue;
                var line = new VisualElement(); line.AddToClassList("row"); line.AddToClassList("mp-line-row");
                var chip = new VisualElement { pickingMode = PickingMode.Ignore }; chip.AddToClassList("mp-line-chip");   // olayın takımı: kulüp renkleri (başlama vuruşu, devre gibi takımsız olaylarda gri)
                int evTeam = e.Type == MatchEventType.Interception ? 1 - e.Team : e.Team;   // pas kesmede olay pası veren takıma yazılır; rozet kesenin rengi
                var ec = evTeam == 0 ? HomeClub : evTeam == 1 ? AwayClub : null;
                if (ec != null && e.Type != MatchEventType.KickOff && e.Type != MatchEventType.HalfTime && e.Type != MatchEventType.FullTime) { chip.style.backgroundColor = SetupFlow.ParseColor(ec.PrimaryColor, new Color(0.3f, 0.3f, 0.4f)); var sec = SetupFlow.ParseColor(ec.SecondaryColor, Color.white); chip.style.borderTopColor = chip.style.borderBottomColor = chip.style.borderLeftColor = chip.style.borderRightColor = sec; }
                else chip.style.visibility = Visibility.Hidden;
                line.Add(chip);
                var l = new Label($"{e.Minute}'  {e.Text}"); l.AddToClassList("mp-line"); line.Add(l);
                if (e.Type == MatchEventType.Goal) { l.AddToClassList("goal"); if (_clock - e.Second < 120) _holdAt = NetSecond(e.Second); }   // gol sesi: top ağa girdiği karede (vuruş anında değil)
                if (_clock - e.Second < 120 && (e.Type == MatchEventType.KickOff || e.Type == MatchEventType.HalfTime)) MatchAudio.Instance?.Whistle(1);
                if (_clock - e.Second < 120 && e.Type == MatchEventType.FullTime) MatchAudio.Instance?.Whistle(3);
                if (!_skipping && _clock - e.Second < 3 && e.Type == MatchEventType.Foul) MatchAudio.Instance?.ShortWhistle();   // faul: kısa düdük — yalnız haylayt içinde (saat ileri sararken çalmaz)
                else if (e.Type == MatchEventType.RedCard || e.Type == MatchEventType.Injury) l.AddToClassList("bad");
                else if (e.Type == MatchEventType.Chance && e.Xg >= 0.2) l.AddToClassList("big");
                _ticker.Add(line); added = true;
            }
            while (_ticker.childCount > 24) _ticker.RemoveAt(0);
            if (added) RefreshStrip();   // değişiklik / kırmızı kart: şerit imzası değişir, kartlar yeniden kurulur
        }

        // =====================================================================
        // Saha
        // =====================================================================
        private VisualElement Pitch()
        {
            _pitch = new VisualElement(); _pitch.AddToClassList("mp-pitch"); _pitch.AddToClassList("names");   // isimler varsayılan açık (NAMES kutusu)
            var art = PitchArt.Texture;
            if (art != null) _pitch.style.backgroundImage = new StyleBackground(art);
            else _pitch.generateVisualContent += DrawPitch;
            _dots.Clear();
            foreach (int team in new[] { 0, 1 })
            {
                var club = team == 0 ? HomeClub : AwayClub;
                foreach (var lp in _my.Engine.Live(team))
                {
                    var p = World.GetPlayer(lp.PlayerId); if (p == null) continue;
                    var d = new VisualElement(); d.AddToClassList("mp-dot"); if (team == MyTeam) d.AddToClassList("mine");
                    d.style.backgroundColor = SetupFlow.ParseColor(club?.PrimaryColor, new Color(0.3f, 0.3f, 0.4f));
                    var sec = SetupFlow.ParseColor(club?.SecondaryColor, Color.white);
                    d.style.borderTopColor = d.style.borderBottomColor = d.style.borderLeftColor = d.style.borderRightColor = sec;
                    var n = new Label(Num(p) > 0 ? Num(p).ToString() : "") { pickingMode = PickingMode.Ignore }; n.AddToClassList("mp-dot-num"); n.style.color = sec; d.Add(n);
                    var nm = new Label(Sur(p.Id)) { pickingMode = PickingMode.Ignore }; nm.AddToClassList("mp-dot-name"); d.Add(nm);   // topu tutanın altında adı
                    var arrow = new VisualElement { pickingMode = PickingMode.Ignore }; arrow.AddToClassList("mp-arrow"); arrow.style.display = DisplayStyle.None;
                    arrow.generateVisualContent += ctx => { var pr = ctx.painter2D; var rc = ctx.visualElement.contentRect; float cx = rc.width / 2, cy = rc.height / 2, r = rc.width / 2; pr.fillColor = Color.white; pr.BeginPath(); pr.MoveTo(new Vector2(cx + r + 6.5f, cy)); pr.LineTo(new Vector2(cx + r + 1, cy - 3.5f)); pr.LineTo(new Vector2(cx + r + 1, cy + 3.5f)); pr.ClosePath(); pr.Fill(); };   // yön oku: 5,5 × 7 px üçgen
                    d.Add(arrow);
                    d.tooltip = p.Name; var pp = p; d.RegisterCallback<ClickEvent>(_ => OpenPlayer(pp));   /* iki takımın oyuncusu da açılır */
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
            return _pitch;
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
        private void ApplyScene()
        {
            if (_pitch == null || _scene == null) return;
            _skipClock.style.display = _skipping ? DisplayStyle.Flex : DisplayStyle.None;
            float ratio = PitchArt.Ratio;
            // Atlarken daireler gizli ama yerleri güncellenir: haylayt başlayınca oldukları yerden kaymazlar, yerlerinde belirirler
            foreach (var kv in _scene.Actors)
            {
                var a = kv.Value;
                if (!_dots.TryGetValue(a.Id, out var d)) continue;
                if (!a.OnPitch || _skipping) { d.style.display = DisplayStyle.None; if (_skipping && a.OnPitch) { var (sx, sy) = PitchArt.Map(a.X, a.Y); d.style.left = new Length(sx, LengthUnit.Percent); d.style.top = new Length(sy, LengthUnit.Percent); } continue; }
                d.style.display = DisplayStyle.Flex;
                d.EnableInClassList("snap", _snap);
                var (mx, my) = PitchArt.Map(a.X, a.Y);
                d.style.left = new Length(mx, LengthUnit.Percent); d.style.top = new Length(my, LengthUnit.Percent);
                d.EnableInClassList("active", a.Active);
                d.EnableInClassList("duel", _flash.TryGetValue(a.Id, out double fu) && fu > _clock);   // ikili mücadele / pas kesme: kısa sarı halka
                var arrow = d.Q<VisualElement>(className: "mp-arrow");
                if (arrow != null)
                {
                    if (a.Moving) { arrow.style.display = DisplayStyle.Flex; arrow.style.rotate = new Rotate(new Angle(Mathf.Atan2(a.DY, a.DX * ratio) * Mathf.Rad2Deg, AngleUnit.Degree)); }
                    else arrow.style.display = DisplayStyle.None;
                }
            }
            var (bx, by) = PitchArt.Map(_scene.BallX, _scene.BallY);
            // atlarken top gizli ama yeri güncellenir ve haylayt başında geçişsiz (snap) yerleşir: top bir önceki haylaytın bittiği yerden yeni yerine "uçmaz"
            _ball.EnableInClassList("snap", _snap); _ballShadow.EnableInClassList("snap", _snap);
            if (_skipping)
            {
                _snap = true; _ballPrevOk = false;
                _ball.style.left = new Length(bx, LengthUnit.Percent); _ball.style.top = new Length(by, LengthUnit.Percent); _ballShadow.style.left = new Length(bx, LengthUnit.Percent); _ballShadow.style.top = new Length(by, LengthUnit.Percent);
                _ball.style.display = DisplayStyle.None; _ballShadow.style.display = DisplayStyle.None; return;
            }
            _snap = false;
            float lift = _scene.BallLift;   // 0 yerde … 1 = 4,5 m
            // gölge yerde kalır (yükseldikçe büyür, solar); top yukarı kayar ve büyür
            _ballShadow.style.left = new Length(bx, LengthUnit.Percent); _ballShadow.style.top = new Length(by, LengthUnit.Percent); _ballShadow.style.display = DisplayStyle.Flex;
            float ss = 1f + 0.8f * lift; _ballShadow.style.scale = new Scale(new Vector2(ss, ss)); _ballShadow.style.opacity = 0.55f - 0.30f * lift;
            _ball.style.left = new Length(bx, LengthUnit.Percent); _ball.style.top = new Length(by, LengthUnit.Percent); _ball.style.display = DisplayStyle.Flex;
            _ball.style.translate = new Translate(new Length(-50, LengthUnit.Percent), new Length(-50 - 420f * lift, LengthUnit.Percent));   // 4,5 m'de ~4 top çapı yukarı: havadaki top (üstten kaçan şut, orta) bir bakışta okunur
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
        private List<(int outId, int inId)> _draftSubs;              // taslak değişiklikler (çıkan, giren)
        private TacticStyle _draftStyle; private Mentality _draftMent;
        private readonly List<(VisualElement el, string code)> _mTargets = new List<(VisualElement, string)>();   // bırakma hedefleri: saha yerleri ("DCR"), yedek satırları ("B:<id>")
        private VisualElement _mRoot, _mPitch, _mGhost; private int _mDragId = -1; private bool _mDragging; private Vector2 _mDownPos;
        private static readonly float[] TColX = { 10f, 30f, 50f, 70f, 90f }, TRowY = { 9f, 25.5f, 42f, 58.5f, 75f, 91f };

        private void OpenTactics()
        {
            if (_finished) return;
            if (!_paused) TogglePause();
            var e = _my.Engine; int team = MyTeam;
            _draftSlot = e.Live(team).Where(p => p.OnPitch).ToDictionary(p => p.PlayerId, p => p.Slot);
            _draftSubs = new List<(int, int)>();
            var tac = e.TacticOf(team) ?? (MyHome ? _my.Home.Tactic : _my.Away.Tactic); _draftStyle = tac.Style; _draftMent = tac.Mentality;
            ShowTacticsModal();
        }

        private void ShowTacticsModal()
        {
            var e = _my.Engine; int team = MyTeam; var live = e.Live(team).ToList();
            _mTargets.Clear(); _mGhost = null; _mDragId = -1; _mDragging = false;
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.AddToClassList("wide"); card.style.width = 980; _mRoot = card;
            var t = new Label("TACTICS & SUBS — " + MyClub.Name.ToUpperInvariant()); t.AddToClassList("modal-title"); card.Add(t);
            // Üst şerit: stil, mentalite, INSTRUCTIONS, kalan değişiklik
            var top = new VisualElement(); top.AddToClassList("row"); top.style.alignItems = Align.Center; top.style.marginBottom = 8; top.style.alignSelf = Align.Stretch;
            var styles = Tactic.Styles.Select(Tactic.StyleLabel).ToList(); var ments = Tactic.Mentalities.Select(Tactic.MentalityLabel).ToList();
            top.Add(new Label("Style") { pickingMode = PickingMode.Ignore });
            var ddS = new DropdownField(styles, styles.IndexOf(Tactic.StyleLabel(_draftStyle))); ddS.AddToClassList("years-dd"); ddS.AddToClassList("tac-dd"); ddS.style.width = 200; ddS.style.marginLeft = 6; ddS.style.marginRight = 14; top.Add(ddS);
            ddS.RegisterValueChangedCallback(_ => { if (ddS.index >= 0) _draftStyle = Tactic.Styles[ddS.index]; });
            top.Add(new Label("Mentality") { pickingMode = PickingMode.Ignore });
            var ddM = new DropdownField(ments, ments.IndexOf(Tactic.MentalityLabel(_draftMent))); ddM.AddToClassList("years-dd"); ddM.AddToClassList("tac-dd"); ddM.style.width = 170; ddM.style.marginLeft = 6; top.Add(ddM);
            ddM.RegisterValueChangedCallback(_ => { if (ddM.index >= 0) _draftMent = Tactic.Mentalities[ddM.index]; });
            var insBtn = new Button(() => { UIShell.Instance.CloseModal(); ShowInstructionsModal(); }) { text = "INSTRUCTIONS" }; insBtn.AddToClassList("tool-btn"); insBtn.style.marginLeft = 14; top.Add(insBtn);
            int subsLeft = e.SubsLeft(team) - _draftSubs.Count;
            var subsLbl = new Label($"Substitutions left: {subsLeft}"); subsLbl.AddToClassList("muted"); subsLbl.style.marginLeft = 20; top.Add(subsLbl);
            card.Add(top);

            // Gövde: saha (420) · yedekler (230) · bekleyen değişiklikler
            var cols = new VisualElement(); cols.AddToClassList("row"); cols.style.alignItems = Align.FlexStart; cols.style.alignSelf = Align.Stretch;
            var pw = Widget("ON THE PITCH", out var pb, 0f); pw.style.width = 420; pw.style.flexShrink = 0;
            var pitch = new VisualElement(); pitch.AddToClassList("tac-pitch"); _mPitch = pitch;
            foreach (var cls in new[] { "tac-half", "tac-circle", "tac-box-top", "tac-box-bottom", "tac-six-top", "tac-six-bottom" }) { var l = new VisualElement(); l.AddToClassList(cls); l.pickingMode = PickingMode.Ignore; pitch.Add(l); }
            var bySlot = _draftSlot.ToDictionary(kv => kv.Value, kv => kv.Key);
            var xs = DraftCardPositions(bySlot.Keys);
            foreach (var slot in Lineup.Pitch)
            {
                VisualElement el;
                if (bySlot.TryGetValue(slot.Code, out int pid))
                {
                    var p = World.GetPlayer(pid); var lp = live.FirstOrDefault(x => x.PlayerId == pid);
                    el = DraftCard(p, slot, lp, _draftSubs.Any(sb => sb.inId == pid));
                }
                else el = DraftEmpty(slot);
                el.style.position = UnityEngine.UIElements.Position.Absolute;
                el.style.left = new Length(bySlot.ContainsKey(slot.Code) && xs.TryGetValue(slot.Code, out var px) ? px : TColX[slot.Col], LengthUnit.Percent);
                el.style.top = new Length(TRowY[slot.Row], LengthUnit.Percent);
                el.style.translate = new Translate(new Length(-50, LengthUnit.Percent), new Length(-50, LengthUnit.Percent));
                pitch.Add(el);
            }
            pb.Add(pitch); cols.Add(pw);

            var bw = Widget("BENCH", out var bb, 0f); bw.style.width = 250; bw.style.flexShrink = 0;
            var offIds = new HashSet<int>(_draftSubs.Select(sb => sb.outId)); var inIds = new HashSet<int>(_draftSubs.Select(sb => sb.inId));
            foreach (var lp in live.Where(x => !x.OnPitch && !x.Used && !inIds.Contains(x.PlayerId)).OrderBy(x => Lineup.Order(x.Slot)))
            {
                var p = World.GetPlayer(lp.PlayerId); if (p == null) continue;
                bb.Add(DraftBenchRow(p, lp.Slot, p.Condition, false));
            }
            foreach (int oid in offIds) { var p = World.GetPlayer(oid); var lp = live.FirstOrDefault(x => x.PlayerId == oid); if (p != null) bb.Add(DraftBenchRow(p, "OFF", lp?.Energy ?? 0, true)); }
            foreach (var lp in live.Where(x => !x.OnPitch && x.Used).OrderBy(x => x.Rec.OffSecond))
            {
                var p = World.GetPlayer(lp.PlayerId); if (p == null) continue;
                var row = DraftBenchRow(p, $"{(lp.Rec.Red ? "sent off" : "off")} {lp.Rec.OffSecond / 60 + 1}'", 0, true); bb.Add(row);
            }
            cols.Add(bw);

            var cw = Widget("PENDING CHANGES", out var cb, 1f); cw.style.marginRight = 0;
            var changes = DraftChanges(live);
            if (changes.Count == 0) { var none = new Label("No changes yet."); none.AddToClassList("muted"); none.style.fontSize = 11; cb.Add(none); }
            foreach (var ch in changes) { var l = new Label("•  " + ch); l.style.fontSize = 12; l.style.marginBottom = 4; l.style.whiteSpace = WhiteSpace.Normal; cb.Add(l); }
            cols.Add(cw);
            card.Add(cols);

            var actions = new VisualElement(); actions.AddToClassList("row"); actions.AddToClassList("modal-actions"); actions.style.marginTop = 12;
            var confirm = new Button(ConfirmDraft) { text = "CONFIRM CHANGES  ▶" }; confirm.AddToClassList("setup-btn"); confirm.AddToClassList("compact"); confirm.SetEnabled(changes.Count > 0); actions.Add(confirm);
            var discard = new Button(() => { UIShell.Instance.CloseModal(); OpenTactics(); }) { text = "DISCARD" }; discard.AddToClassList("tool-btn"); discard.style.marginLeft = 10; discard.style.height = 32; discard.SetEnabled(changes.Count > 0); actions.Add(discard);
            var close = new Button(() => UIShell.Instance.CloseModal()) { text = "CLOSE" }; close.AddToClassList("tool-btn"); close.style.marginLeft = 10; close.style.height = 32; actions.Add(close);
            card.Add(actions);
            UIShell.Instance.ShowModal(card);
        }

        /// <summary>Bekleyen değişikliklerin listesi (okunur): değişiklikler, mevki taşımaları, stil / mentalite.</summary>
        private List<string> DraftChanges(List<LivePlayer> live)
        {
            var list = new List<string>();
            foreach (var (outId, inId) in _draftSubs) list.Add($"{Short(World.GetPlayer(inId)?.Name ?? "?")} on for {Short(World.GetPlayer(outId)?.Name ?? "?")}");
            foreach (var kv in _draftSlot)
            {
                var lp = live.FirstOrDefault(x => x.PlayerId == kv.Key);
                string from = lp != null && lp.OnPitch ? lp.Slot : _draftSubs.Any(sb => sb.inId == kv.Key) ? live.FirstOrDefault(x => x.PlayerId == _draftSubs.First(sb => sb.inId == kv.Key).outId)?.Slot : null;
                if (from != null && from != kv.Value) list.Add($"{Short(World.GetPlayer(kv.Key)?.Name ?? "?")}: {from} → {kv.Value}");
            }
            var tac = _my.Engine.TacticOf(MyTeam);
            if (tac != null && (_draftStyle != tac.Style || _draftMent != tac.Mentality)) list.Add($"{Tactic.StyleLabel(_draftStyle)} / {Tactic.MentalityLabel(_draftMent)}" + (_draftStyle != tac.Style ? " (familiarity halves)" : ""));
            return list;
        }

        /// <summary>CONFIRM: önce değişiklikler (`MatchSubCommand`), sonra motorun o anki yerlerinden farklı her oyuncu için mevki (`MatchMoveCommand`; yer değiştirme iki komut), sonra stil / mentalite (`MatchTacticCommand`); hepsi sonraki sahiplikte uygulanır.</summary>
        private void ConfirmDraft()
        {
            var e = _my.Engine; int team = MyTeam;
            foreach (var (outId, inId) in _draftSubs)
            {
                var r = Boot.Send(new MatchSubCommand { MatchKey = _my.Match.Key, Chain = e.NextChain, OutId = outId, InId = inId });
                if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
            }
            ApplyNewCommands(_my);
            int moves = 0;
            foreach (var lp in e.Live(team).Where(x => x.OnPitch))
            {
                if (!_draftSlot.TryGetValue(lp.PlayerId, out var code) || code == lp.Slot) continue;
                var r = Boot.Send(new MatchMoveCommand { MatchKey = _my.Match.Key, Chain = e.NextChain, PlayerId = lp.PlayerId, Slot = code });
                if (!r.Ok) { UIShell.Instance.Toast(r.Message); break; }
                moves++;
            }
            ApplyNewCommands(_my);
            var tac = e.TacticOf(team);
            if (tac != null && (_draftStyle != tac.Style || _draftMent != tac.Mentality))
            {
                var r = Boot.Send(new MatchTacticCommand { MatchKey = _my.Match.Key, Chain = e.NextChain, Style = (int)_draftStyle, Mentality = (int)_draftMent });
                if (!r.Ok) UIShell.Instance.Toast(r.Message); else ApplyNewCommands(_my);
            }
            RefreshLists(); RefreshBench(); RefreshBarLabels(); _scene.Update(_clock, 0); ApplyScene();
            UIShell.Instance.Toast($"{_draftSubs.Count} substitution{(_draftSubs.Count == 1 ? "" : "s")}, {moves} position change{(moves == 1 ? "" : "s")} — from the next possession");
            UIShell.Instance.CloseModal();
        }

        /// <summary>Sahadaki taslak kartı: yer kodu (mevki grubunun rengi), ad, canlı puan ve enerji; giren oyuncuda "IN" işareti. Sürüklenir; tık → oyuncu sayfası.</summary>
        private VisualElement DraftCard(Player p, PitchSlot slot, LivePlayer lp, bool comingOn)
        {
            var card = new VisualElement(); card.AddToClassList("tac-card"); card.AddToClassList(SquadPage.SlotGroupClass(slot.Code)); if (comingOn) card.AddToClassList("mp-draft-in");
            var head = new VisualElement(); head.AddToClassList("tac-card-head");
            var code = new Label($"{(Num(p) > 0 ? Num(p) + " · " : "")}{slot.Code}"); code.AddToClassList("tac-card-code"); head.Add(code); card.Add(head);
            var name = new Label(Short(p.Name)); name.AddToClassList("tac-card-name"); card.Add(name);
            double rating = lp != null && lp.OnPitch ? (_finished ? lp.Rec.Rating : lp.Rec.RatingAt(_clock / Math.Max(1.0, _my.Engine.Report.TotalSeconds > 0 ? _my.Engine.Report.TotalSeconds : 5600))) : 0;
            double energy = lp != null && lp.OnPitch ? lp.Energy : p.Condition;
            var rt = new Label(comingOn ? "IN" : rating.ToString("0.0")); rt.AddToClassList("mp-frating"); rt.style.marginBottom = 2;
            if (comingOn) rt.style.backgroundColor = new Color(0.20f, 0.45f, 0.75f); else RatingStyle(rt, rating); card.Add(rt);
            var en = new VisualElement(); en.AddToClassList("mp-fenergy"); en.style.width = new Length((float)Math.Max(0, Math.Min(100, energy)), LengthUnit.Percent); en.style.backgroundColor = energy >= 70 ? AttrHigh : energy >= 45 ? AttrMid : AttrLow; card.Add(en);
            var (bestPos, bestOvr) = PositionFit.BestAtSlot(p, slot);
            card.tooltip = $"{p.Name} · {PositionFormat.Fm(p.Position, p.AltPositions)} · {slot.Title}\n{StarRating.FromOvr(bestOvr):0.0}★ here · condition {energy:0}%\nDrag to another spot or onto a team-mate · click: player page";
            DraftDraggable(card, p, slot.Code);
            _mTargets.Add((card, slot.Code));
            return card;
        }

        private VisualElement DraftEmpty(PitchSlot slot)
        {
            var box = new VisualElement(); box.AddToClassList("tac-empty");
            var dot = new VisualElement(); dot.AddToClassList("tac-empty-dot"); box.Add(dot);
            var code = new Label(slot.Code); code.AddToClassList("tac-empty-code"); box.Add(code);
            box.tooltip = slot.Title; _mTargets.Add((box, slot.Code));
            return box;
        }

        /// <summary>Yedek satırı: rozet (S1… / mevki), ad, mevki ve kondisyon; çıkan ("OFF") ve oynamış olanlar soluk ve sürüklenmez.</summary>
        private VisualElement DraftBenchRow(Player p, string badgeText, double condition, bool inactive)
        {
            var row = new VisualElement(); row.AddToClassList("tac-sub"); if (inactive) row.AddToClassList("mp-draft-off");
            var badge = new Label(badgeText); badge.AddToClassList("slot-badge"); badge.AddToClassList("bench"); badge.style.width = inactive ? 56 : 30; badge.style.fontSize = 9; row.Add(badge);
            var col = new VisualElement(); col.style.flexGrow = 1; col.style.marginLeft = 6; col.style.justifyContent = Justify.Center; col.style.minWidth = 0;
            var name = new Label(Short(p.Name)); name.AddToClassList("tac-sub-name"); col.Add(name);
            var pos = new Label(PositionFormat.Fm(p.Position, p.AltPositions)); pos.AddToClassList("tac-sub-pos"); col.Add(pos);
            row.Add(col);
            if (!inactive && condition < 90) { var en = new Label($"{condition:0}%"); en.AddToClassList("tac-sub-pos"); en.style.width = 34; en.style.color = condition >= 70 ? AttrHigh : condition >= 45 ? AttrMid : AttrLow; row.Add(en); }   // kondisyon yalnız düşükse (90 altı) yazılır
            row.tooltip = inactive ? p.Name : $"{p.Name} · condition {condition:0}%\nDrag onto a player on the pitch to bring him on · click: player page";
            if (!inactive) { DraftDraggable(row, p, null); _mTargets.Add((row, "B:" + p.Id)); }
            return row;
        }

        /// <summary>Tactics sayfasındaki sürükleme (hayalet kart, boş yerler görünür, hedef vurgusu); bırakınca taslak güncellenir ve pencere yeniden kurulur. Kaymadan bırakma → oyuncu sayfası.</summary>
        private void DraftDraggable(VisualElement el, Player p, string fromCode)
        {
            el.RegisterCallback<PointerDownEvent>(ev => { if (ev.button != 0) return; _mDragId = p.Id; _mDragging = false; _mDownPos = ev.position; }, TrickleDown.TrickleDown);
            el.RegisterCallback<PointerMoveEvent>(ev =>
            {
                if (_mDragId < 0) return;
                if (!_mDragging)
                {
                    if (((Vector2)ev.position - _mDownPos).magnitude < 5f) return;
                    _mDragging = true; el.CapturePointer(ev.pointerId);
                    _mGhost = new VisualElement { pickingMode = PickingMode.Ignore }; _mGhost.AddToClassList("tac-ghost");
                    var nm = new Label(Short(p.Name)); nm.AddToClassList("tac-ghost-name"); _mGhost.Add(nm);
                    _mRoot.Add(_mGhost); _mPitch?.AddToClassList("dragging");
                    foreach (var kv in _mTargets) if (!kv.code.StartsWith("B:") && Lineup.Slot(kv.code) is PitchSlot sl) kv.el.style.left = new Length(TColX[sl.Col], LengthUnit.Percent);   // sütun düzeni: boş yerlerin halkaları açıkta
                }
                var local = _mRoot.WorldToLocal(ev.position);
                _mGhost.style.left = local.x - 44; _mGhost.style.top = local.y - 20;
                foreach (var (tg, _) in _mTargets) tg.EnableInClassList("drop-hover", tg.worldBound.Contains(ev.position));
            }, TrickleDown.TrickleDown);
            el.RegisterCallback<PointerUpEvent>(ev =>
            {
                if (_mDragId < 0) return;
                int id = _mDragId; bool wasDrag = _mDragging;
                if (el.HasPointerCapture(ev.pointerId)) el.ReleasePointer(ev.pointerId);
                EndDraftDrag();
                if (!wasDrag) { el.schedule.Execute(() => OpenPlayer(p)); return; }
                string code = null;
                foreach (var (tg, c) in _mTargets) if (tg.worldBound.Contains(ev.position)) { code = c; break; }
                if (code == null) return;
                string msg = DraftDrop(id, code);
                if (msg != null) { UIShell.Instance.Toast(msg); return; }
                el.schedule.Execute(() => { UIShell.Instance.CloseModal(); ShowTacticsModal(); });
            }, TrickleDown.TrickleDown);
            el.RegisterCallback<PointerCaptureOutEvent>(_ => { if (_mDragId >= 0) EndDraftDrag(); });
        }

        private void EndDraftDrag()
        {
            _mDragId = -1; _mDragging = false;
            if (_mGhost != null) { _mGhost.RemoveFromHierarchy(); _mGhost = null; }
            _mPitch?.RemoveFromClassList("dragging");
            var xs = DraftCardPositions(_draftSlot.Values);
            foreach (var kv in _mTargets) if (!kv.code.StartsWith("B:") && xs.TryGetValue(kv.code, out var px)) kv.el.style.left = new Length(px, LengthUnit.Percent);
            foreach (var (tg, _) in _mTargets) tg.EnableInClassList("drop-hover", false);
        }

        /// <summary>Taslak bırakma kuralları. Sahadaki oyuncu → boş yer: taşır; → dolu yer: yer değiştirir; → yedek satırı: o yedek onun yerine girer. Yedek → sahadaki oyuncu: değişiklik (sahadaki çıkar; o oyuncu bu taslakta girmişse yerine döner).
        /// Kaleci yeri yalnız kaleciye, kaleci yalnız kaleciyle değişir; kalan değişiklik hakkı aşılamaz. Hata metni döner (null = oldu).</summary>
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
            var bySlot = _draftSlot.ToDictionary(kv => kv.Value, kv => kv.Key);
            bySlot.TryGetValue(code, out int occupant);
            if (!onPitch)
            {
                if (occupant == 0) return "Drop a substitute onto a player on the pitch.";
                return DraftSub(occupant, id, live);
            }
            if (_draftSlot[id] == code) return null;
            if (slot.IsGk != p.IsGoalkeeper) return slot.IsGk ? "Only a goalkeeper can go in goal." : "The goalkeeper stays in goal.";
            if (occupant != 0)
            {
                var o = World.GetPlayer(occupant); var oSlot = Lineup.Slot(_draftSlot[id]);
                if (o != null && oSlot != null && oSlot.IsGk != o.IsGoalkeeper) return "The goalkeeper stays in goal.";
                _draftSlot[occupant] = _draftSlot[id];
            }
            _draftSlot[id] = code;
            return null;
        }

        private string DraftSub(int outId, int inId, List<LivePlayer> live)
        {
            var po = World.GetPlayer(outId); var pi = World.GetPlayer(inId); if (po == null || pi == null) return "player not found";
            if (po.IsGoalkeeper != pi.IsGoalkeeper) return po.IsGoalkeeper ? "Only a goalkeeper can replace the goalkeeper." : "A goalkeeper can only replace the goalkeeper.";
            int k = _draftSubs.FindIndex(sb => sb.inId == outId);
            string slot = _draftSlot[outId];
            if (k >= 0) { _draftSubs[k] = (_draftSubs[k].outId, inId); }   // bu taslakta girmiş oyuncu yerine başka yedek: önceki yedek listeye döner
            else
            {
                if (_my.Engine.SubsLeft(MyTeam) - _draftSubs.Count <= 0) return "No substitutions left.";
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

        /// <summary>INSTRUCTIONS penceresi (alt şerit): sekiz kaydırıcı iki sütunda (IN POSSESSION / OUT OF POSSESSION); başlangıç değeri motorun oynattığı set ya da bekleyen set; APPLY `MatchInstructionsCommand` gönderir, 3–5 maç dakikası sonra etkir.</summary>
        private void ShowInstructionsModal()
        {
            if (_finished) return;
            if (!_paused) TogglePause();
            var e = _my.Engine; int team = MyTeam;
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.style.width = TacticsPage.InstructionWindowWidth;
            long pendingPacked = e.PendingInstructions(team);
            var t = new Label("MATCH INSTRUCTIONS" + (pendingPacked >= 0 ? " — pending" : "")); t.AddToClassList("modal-title"); card.Add(t);
            var tac = _my.Match.HomeClubId == MyClub.Id ? _my.Home.Tactic : _my.Away.Tactic;
            var current = pendingPacked >= 0 ? Tactic.UnpackInstructions(pendingPacked) : (e.TacticOf(team)?.InstrCopy() ?? tac.InstrCopy());
            var draft = (int[])current.Clone();
            card.Add(TacticsPage.InstructionColumns(draft, null));
            var note = new Label(pendingPacked >= 0 ? "Changes are on their way to the players." : "Changes take 3–5 minutes to reach the players."); note.AddToClassList("muted"); note.style.fontSize = 11; note.style.marginTop = 4; card.Add(note);
            var actions = new VisualElement(); actions.AddToClassList("row"); actions.AddToClassList("modal-actions"); actions.style.marginTop = 10;
            var apply = new Button(() =>
            {
                if (draft.SequenceEqual(current)) { UIShell.Instance.Toast("No change."); return; }
                var packed = new Tactic { Instr = (int[])draft.Clone() }.PackInstructions();
                var r = Boot.Send(new MatchInstructionsCommand { MatchKey = _my.Match.Key, Chain = e.NextChain, Packed = packed });
                if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
                ApplyNewCommands(_my); UIShell.Instance.Toast("New instructions reach the players in 3–5 minutes");
                UIShell.Instance.CloseModal();
            }) { text = "APPLY  ▶" }; apply.AddToClassList("setup-btn"); apply.AddToClassList("compact"); actions.Add(apply);
            var close = new Button(() => UIShell.Instance.CloseModal()) { text = "CLOSE" }; close.AddToClassList("tool-btn"); close.style.marginLeft = 10; close.style.height = 32; actions.Add(close);
            card.Add(actions);
            UIShell.Instance.ShowModal(card);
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
            /// <summary>Görseldeki oyun alanı (çizgilerin içi), görselin yüzdesi: pitch.jpg'de kale çizgileri %5,4–94,5, taç çizgileri %7,7–92,2; çizimde kenar boşluğu 10 px.</summary>
            public static (float x0, float x1, float y0, float y1) Area => Texture != null ? (5.4f, 94.5f, 7.7f, 92.2f) : (2f, 98f, 3f, 97f);
            public static (float x, float y) Map(float x, float y) { var a = Area; return (a.x0 + (a.x1 - a.x0) * x / 100f, a.y0 + (a.y1 - a.y0) * y / 100f); }
        }

        // =====================================================================
        // Maç sonu ekranı
        // =====================================================================
        /// <summary>Maç bitince açılır: skor ve golcüler, iki takımın maç istatistikleri yan yana, iki takımın oyuncu tabloları (numara, ad, yer, dakika, gol / asist, şut, kart, puan — puan renkli).
        /// CONTINUE günü sürdürür (CONTINUE ▶▶ düğmesiyle aynı); CLOSE sahaya döner, düğme kontrol şeridinde kalır.</summary>
        private void ShowFullTimeModal()
        {
            if (_my == null) return;
            var e = _my.Engine; var rep = e.Report;
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.AddToClassList("wide"); card.style.width = 1120;
            var title = new Label($"FULL-TIME    {ClubLabel(HomeClub)}  {rep.HomeGoals} - {rep.AwayGoals}  {ClubLabel(AwayClub)}"); title.AddToClassList("modal-title"); title.style.unityTextAlign = TextAnchor.MiddleCenter; card.Add(title);
            // golcüler: ev solda, deplasman sağda (soyadı ve dakika)
            string Scorers(int team)
            {
                var parts = new List<string>();
                foreach (var g in rep.Events.Where(x => x.Type == MatchEventType.Goal && x.Team == team))
                {
                    var p = World.GetPlayer(g.PlayerId); string nm = p == null ? "?" : p.Name; int i = nm.LastIndexOf(' '); if (i >= 0) nm = nm.Substring(i + 1);
                    parts.Add($"{nm} {g.Minute}'");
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
                var recs = rep.Players.Where(r => r.Team == team && r.Played).OrderBy(r => r.Started ? 0 : 1).ThenBy(r => r.Started ? Lineup.Order(r.Slot) : r.OnSecond).ToList();
                foreach (var r in recs)
                {
                    var p = World.GetPlayer(r.PlayerId); if (p == null) continue;
                    var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("mp-row");
                    var num = new Label(Num(p) > 0 ? Num(p).ToString() : "-"); num.AddToClassList("mp-num"); ColorDot(num, club); row.Add(num);
                    // ad sütunu daralabilir (min-width 0): uzun ad puan sütununu dışarı itmez, üç noktayla kısalır
                    var name = new Label(p.Name + (r.Started ? "" : "  (sub)")); name.AddToClassList("mp-name"); name.style.minWidth = 0; name.style.flexShrink = 1; row.Add(name);
                    Label C(string txt, float width, TextAnchor al = TextAnchor.MiddleCenter) { var l = new Label(txt); l.AddToClassList("mp-slot"); l.style.width = width; l.style.unityTextAlign = al; l.style.overflow = Overflow.Hidden; l.style.whiteSpace = WhiteSpace.NoWrap; row.Add(l); return l; }
                    // sonradan giren: yedek kodu (S3) yerine doğal mevkisi
                    string pos = r.Slot.Length >= 2 && r.Slot[0] == 'S' && char.IsDigit(r.Slot[1]) ? PositionFormat.Fm(p.Position, System.Array.Empty<Position>()) : r.Slot;
                    C(pos, 54); C(r.MinutesPlayed(rep.TotalSeconds).ToString(), 36); C(r.Goals > 0 ? r.Goals.ToString() : "", 24); C(r.Assists > 0 ? r.Assists.ToString() : "", 24); C(r.Shots > 0 ? r.Shots.ToString() : "", 28);
                    var cardL = C(r.Red ? "R" : r.Yellow > 0 ? "Y" : "", 28); if (r.Red) cardL.style.color = AttrLow; else if (r.Yellow > 0) cardL.style.color = AttrMid;
                    var rt = new Label(r.Rating.ToString("0.0")); rt.AddToClassList("mp-frating"); rt.AddToClassList("mp-ftrating"); RatingStyle(rt, r.Rating); row.Add(rt);
                    body.Add(row);
                }
                return w;
            }
            cols.Add(TeamTable(0, HomeClub));
            // istatistik ortada
            var stw = Widget("MATCH STATS", out var stb, 0f); stw.style.width = 300; stw.style.marginRight = 10; stw.style.flexShrink = 0;
            {
                var a = LiveStats(0); var b = LiveStats(1);
                void Row(string name, string l, string r)
                {
                    var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("mp-stat-row");
                    var ll = new Label(l); ll.AddToClassList("mp-stat-val"); row.Add(ll);
                    var nl = new Label(name); nl.AddToClassList("mp-stat-name"); row.Add(nl);
                    var rl = new Label(r); rl.AddToClassList("mp-stat-val"); rl.style.unityTextAlign = TextAnchor.MiddleRight; row.Add(rl);
                    stb.Add(row);
                }
                var head = new VisualElement(); head.AddToClassList("row"); head.AddToClassList("mp-stat-row"); head.AddToClassList("head");
                var hl = new Label(ClubLabel(HomeClub)); hl.AddToClassList("mp-stat-val"); head.Add(hl);
                var ht = new Label(""); ht.AddToClassList("mp-stat-name"); head.Add(ht);
                var hr = new Label(ClubLabel(AwayClub)); hr.AddToClassList("mp-stat-val"); hr.style.unityTextAlign = TextAnchor.MiddleRight; head.Add(hr);
                stb.Add(head);
                Row("Goals", rep.HomeGoals.ToString(), rep.AwayGoals.ToString());
                Row("Shots", a.shots.ToString(), b.shots.ToString());
                Row("On Target", a.on.ToString(), b.on.ToString());
                Row("xG", a.xg.ToString("0.00"), b.xg.ToString("0.00"));
                Row("Clear Cut Chances", a.big.ToString(), b.big.ToString());
                Row("Possession", $"{a.poss}%", $"{b.poss}%");
                var ph = e.PassStats(0); var pa = e.PassStats(1);
                Row("Passes", $"{ph.passes} ({(ph.passes > 0 ? 100 * ph.ok / ph.passes : 0)}%)", $"{pa.passes} ({(pa.passes > 0 ? 100 * pa.ok / pa.passes : 0)}%)");
                Row("Corners", a.corners.ToString(), b.corners.ToString());
                Row("Fouls", a.fouls.ToString(), b.fouls.ToString());
                Row("Tackles Won", a.tackles.ToString(), b.tackles.ToString());
                Row("Interceptions", a.intercepts.ToString(), b.intercepts.ToString());
                Row("Yellow / Red", $"{a.yel} / {a.red}", $"{b.yel} / {b.red}");
            }
            cols.Add(stw);
            cols.Add(TeamTable(1, AwayClub));
            card.Add(cols);
            var actions = new VisualElement(); actions.AddToClassList("row"); actions.AddToClassList("modal-actions"); actions.style.marginTop = 12; actions.style.justifyContent = Justify.FlexEnd;
            var close = new Button(() => UIShell.Instance.CloseModal()) { text = "CLOSE" }; close.AddToClassList("tool-btn"); close.style.height = 32; actions.Add(close);
            var cont = new Button(() => { UIShell.Instance.CloseModal(); MatchAudio.Instance?.StopCrowd(); UIShell.Instance.MatchWatched(_my.Match.Key); UIShell.Instance.AfterMatch(); }) { text = "CONTINUE  ▶▶" }; cont.AddToClassList("setup-btn"); cont.AddToClassList("compact"); cont.style.marginLeft = 10; actions.Add(cont);
            card.Add(actions);
            UIShell.Instance.ShowModal(card);
        }

    }
}
