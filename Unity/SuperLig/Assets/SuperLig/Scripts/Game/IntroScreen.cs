using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UIElements;

namespace SuperLig.Game
{
    /// <summary>
    /// Açılış ekranı (UI Toolkit, kabuğun üstünde tam ekran katman): ekranda süzülen toplar, ortada küçükten büyüyen
    /// "SÜPER LİG" yazısı, altında "FOOTBALL MANAGER"; animasyon bitince ve dünya arka planda kurulunca yanıp sönen
    /// "PRESS ANY KEY". Müzik StreamingAssets/start.mp3'ten (yoksa sessiz). Tuş ya da tık → katman solar, oyun açılır.
    /// UIShell tarafından çalışma anında eklenir (GameBootstrap.skipIntro ile atlanır).
    /// </summary>
    public sealed class IntroScreen : MonoBehaviour
    {
        private const float TitleDuration = 6.0f;     // yazının küçükten büyüğe yavaşça büyüme süresi (sn)
        private const float SubtitleAt = 4.0f;        // FOOTBALL MANAGER'ın belirmeye başladığı an
        private const float CreditsAt = 5.0f;         // "by …" satırının belirmeye başladığı an
        private const float PressAt = 6.5f;           // "press any key"in belirebileceği en erken an
        private const float MinInputAt = 0.6f;        // bundan önce tuşlar yok sayılır (yanlışlıkla atlama)
        private const int BallCount = 12;

        private VisualElement _root, _overlay;
        private Label _title, _subtitle, _press;
        private VisualElement _credits;   // "by Tulga Yaran" (büyük) + Contributors listesi (karar: soru işaretleri bilerek — henüz kesinleşmemiş katkıcılar)
        private readonly List<Ball> _balls = new List<Ball>();
        private float _t0, _last;
        private bool _wantsExit, _exiting, _ready;
        private Action _onDone;
        private AudioSource _music;
        private IVisualElementScheduledItem _tick;

        private sealed class Ball
        {
            public VisualElement El; public Vector2 Pos, Vel; public float R, Angle, Spin;
        }

        public void Begin(VisualElement root, Action onDone)
        {
            _root = root; _onDone = onDone;
            _overlay = new VisualElement { name = "intro", focusable = true };
            _overlay.AddToClassList("intro");
            _overlay.pickingMode = PickingMode.Position;

            // Toplar (yazının arkasında)
            var rng = new System.Random();
            for (int i = 0; i < BallCount; i++)
            {
                var b = new Ball
                {
                    R = 14 + (float)rng.NextDouble() * 30,
                    Angle = (float)rng.NextDouble() * 360f,
                    Spin = ((float)rng.NextDouble() - 0.5f) * 120f,
                    Vel = new Vector2((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f).normalized * (50 + (float)rng.NextDouble() * 90),
                    Pos = new Vector2((float)rng.NextDouble() * 1400 + 50, (float)rng.NextDouble() * 700 + 50),
                };
                b.El = new VisualElement { pickingMode = PickingMode.Ignore };
                b.El.AddToClassList("intro-ball");
                b.El.style.width = b.R * 2; b.El.style.height = b.R * 2;
                float r = b.R;
                b.El.generateVisualContent += ctx => DrawBall(ctx, r);
                _overlay.Add(b.El);
                _balls.Add(b);
            }

            // Yazılar
            var center = new VisualElement { pickingMode = PickingMode.Ignore }; center.AddToClassList("intro-center");
            _title = new Label("SÜPER LİG") { pickingMode = PickingMode.Ignore }; _title.AddToClassList("intro-title");
            _title.style.scale = new Scale(new Vector2(0.02f, 0.02f)); _title.style.opacity = 0f;
            _subtitle = new Label("FOOTBALL MANAGER") { pickingMode = PickingMode.Ignore }; _subtitle.AddToClassList("intro-sub");
            _subtitle.style.opacity = 0f;
            _credits = new VisualElement { pickingMode = PickingMode.Ignore }; _credits.AddToClassList("intro-credits");
            Label Cr(string text, string cls) { var l = new Label(text) { pickingMode = PickingMode.Ignore }; l.AddToClassList(cls); return l; }
            _credits.Add(Cr("by Tulga Yaran", "intro-by"));
            _credits.Add(Cr("CONTRIBUTORS", "intro-contrib-title"));
            foreach (var name in new[] { "Mehmet Atay", "Tunç Badur?", "Günhan Kantar?" }) _credits.Add(Cr(name, "intro-contrib"));
            _credits.style.opacity = 0f;
            center.Add(_title); center.Add(_subtitle); center.Add(_credits);
            _overlay.Add(center);
            _press = new Label("PREPARING THE WORLD…") { pickingMode = PickingMode.Ignore }; _press.AddToClassList("intro-press");
            _press.style.opacity = 0f;
            _overlay.Add(_press);

            _root.Add(_overlay);
            _overlay.RegisterCallback<KeyDownEvent>(e => { OnAnyInput(); e.StopPropagation(); }, TrickleDown.TrickleDown);
            _overlay.RegisterCallback<PointerDownEvent>(e => { OnAnyInput(); e.StopPropagation(); }, TrickleDown.TrickleDown);
            // Klavye odağı: tuş olayları odaklı öğeye gelir; panel köküne de bağlan ki odak kaybolsa bile yakalansın
            _overlay.schedule.Execute(() => _overlay.Focus()).ExecuteLater(50);
            _overlay.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                _panelRoot = _overlay.panel?.visualTree;
                _panelRoot?.RegisterCallback<KeyDownEvent>(OnPanelKey, TrickleDown.TrickleDown);
            });

            _t0 = _last = Time.realtimeSinceStartup;
            _tick = _overlay.schedule.Execute(Tick).Every(16);
            StartCoroutine(LoadMusic());
        }

        private VisualElement _panelRoot;
        private void OnPanelKey(KeyDownEvent e) { OnAnyInput(); }

        /// <summary>Dünya hazır olunca UIShell çağırır: "press any key" görünebilir.</summary>
        public void SetWorldReady()
        {
            _ready = true;
            if (_wantsExit) Exit();
        }

        private void OnAnyInput()
        {
            if (_exiting || Time.realtimeSinceStartup - _t0 < MinInputAt) return;
            _wantsExit = true;
            if (_ready) Exit();
        }

        private void Tick()
        {
            float now = Time.realtimeSinceStartup, t = now - _t0, dt = Mathf.Min(0.05f, now - _last); _last = now;
            float w = _overlay.resolvedStyle.width, h = _overlay.resolvedStyle.height;
            if (float.IsNaN(w) || w <= 0) return;

            // Toplar: süzül, kenardan sek, dön
            foreach (var b in _balls)
            {
                b.Pos += b.Vel * dt; b.Angle += b.Spin * dt;
                if (b.Pos.x < 0) { b.Pos.x = 0; b.Vel.x = Mathf.Abs(b.Vel.x); }
                if (b.Pos.x > w - 2 * b.R) { b.Pos.x = w - 2 * b.R; b.Vel.x = -Mathf.Abs(b.Vel.x); }
                if (b.Pos.y < 0) { b.Pos.y = 0; b.Vel.y = Mathf.Abs(b.Vel.y); }
                if (b.Pos.y > h - 2 * b.R) { b.Pos.y = h - 2 * b.R; b.Vel.y = -Mathf.Abs(b.Vel.y); }
                b.El.style.left = b.Pos.x; b.El.style.top = b.Pos.y;
                b.El.style.rotate = new Rotate(b.Angle);
            }

            if (_exiting) return;

            // Başlık: küçükten büyüğe yavaşça (ease-in-out: yavaş başlar, ortada hızlanır, yumuşak durur), ilk 0.6 sn'de belirir
            float x = Mathf.Clamp01(t / TitleDuration);
            float e = x < 0.5f ? 2f * x * x : 1f - Mathf.Pow(-2f * x + 2f, 2) / 2f;
            float s = 0.04f + 0.96f * e;
            _title.style.scale = new Scale(new Vector2(s, s));
            _title.style.opacity = Mathf.Clamp01(t / 0.6f);
            _subtitle.style.opacity = Mathf.Clamp01((t - SubtitleAt) / 1.0f);
            _credits.style.opacity = Mathf.Clamp01((t - CreditsAt) / 1.0f);

            // Alt satır: dünya hazır değilse "preparing…", hazırsa yanıp sönen "press any key"
            if (t >= PressAt)
            {
                if (_ready)
                {
                    _press.text = "PRESS ANY KEY";
                    _press.style.opacity = Mathf.Repeat(t, 1.2f) < 0.75f ? 1f : 0.15f;
                }
                else
                {
                    _press.text = "PREPARING THE WORLD…";
                    _press.style.opacity = 0.6f;
                }
            }
        }

        private void Exit()
        {
            if (_exiting) return;
            _exiting = true;
            StartCoroutine(FadeOut());
        }

        /// <summary>Müzik açılıştan sonra da (takım kurulumu boyunca) çalar; UIShell oyun başlayınca söndürür (FadeOutMusic).</summary>
        public static AudioSource Music { get; private set; }

        public static void FadeOutMusic(MonoBehaviour host, float dur = 1.5f)
        {
            var m = Music; Music = null;
            if (m != null && host != null) host.StartCoroutine(FadeAndStop(m, dur));
        }

        private static IEnumerator FadeAndStop(AudioSource m, float dur)
        {
            float start = Time.realtimeSinceStartup, v0 = m.volume;
            while (m != null)
            {
                float k = Mathf.Clamp01((Time.realtimeSinceStartup - start) / dur);
                m.volume = v0 * (1f - k);
                if (k >= 1f) break;
                yield return null;
            }
            if (m != null) { m.Stop(); Destroy(m); }
        }

        private IEnumerator FadeOut()
        {
            const float dur = 0.7f;
            float start = Time.realtimeSinceStartup;
            while (true)
            {
                float k = Mathf.Clamp01((Time.realtimeSinceStartup - start) / dur);
                _overlay.style.opacity = 1f - k;
                if (k >= 1f) break;
                yield return null;
            }
            _tick?.Pause();
            _panelRoot?.UnregisterCallback<KeyDownEvent>(OnPanelKey, TrickleDown.TrickleDown);
            _overlay.RemoveFromHierarchy();
            var done = _onDone; _onDone = null;
            Destroy(this);
            done?.Invoke();
        }

        // ---- Müzik: StreamingAssets/<introMusicFile> (mp3/ogg/wav) ----
        private IEnumerator LoadMusic()
        {
            var boot = GameBootstrap.Instance;
            if (boot != null && boot.introMusicMuted) yield break;   // müzik susturulmuş (GameBootstrap.introMusicMuted)
            string file = boot != null ? boot.introMusicFile : "start.mp3";
            if (string.IsNullOrEmpty(file)) yield break;
            string path = Path.Combine(Application.streamingAssetsPath, file);
            if (!File.Exists(path)) { Debug.Log("Açılış müziği yok: " + path); yield break; }
            var type = Path.GetExtension(file).ToLowerInvariant() switch
            {
                ".ogg" => AudioType.OGGVORBIS, ".wav" => AudioType.WAV, _ => AudioType.MPEG
            };
            using var req = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, type);
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success || _exiting) { Debug.LogWarning("Açılış müziği yüklenemedi: " + req.error); yield break; }
            var clip = DownloadHandlerAudioClip.GetContent(req);
            if (clip == null) yield break;
            _music = gameObject.AddComponent<AudioSource>();
            _music.clip = clip; _music.loop = true; _music.playOnAwake = false;
            _music.volume = boot != null ? boot.introMusicVolume : 0.8f;
            _music.Play();
            Music = _music;   // sahibi artık statik: kurulum ekranları boyunca çalar
        }

        // ---- Top çizimi (Painter2D): beyaz küre, koyu beşgen lekeler, ince gölge ----
        private static void DrawBall(MeshGenerationContext ctx, float r)
        {
            var p = ctx.painter2D;
            var c = new Vector2(r, r);
            p.fillColor = new Color(0.93f, 0.94f, 0.97f, 0.95f);
            p.BeginPath(); p.Arc(c, r, 0, 360); p.Fill();
            // gölge (alt-sağ)
            p.fillColor = new Color(0f, 0f, 0f, 0.18f);
            p.BeginPath(); p.Arc(c + new Vector2(r * 0.18f, r * 0.22f), r * 0.82f, 0, 360); p.Fill();
            p.fillColor = new Color(0.93f, 0.94f, 0.97f, 0.95f);
            p.BeginPath(); p.Arc(c - new Vector2(r * 0.12f, r * 0.14f), r * 0.78f, 0, 360); p.Fill();
            // beşgenler: merkez + 5 çevre
            p.fillColor = new Color(0.10f, 0.11f, 0.15f, 0.9f);
            Pentagon(p, c, r * 0.24f, 0f);
            for (int i = 0; i < 5; i++)
            {
                float a = (i * 72f + 36f) * Mathf.Deg2Rad;
                Pentagon(p, c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r * 0.62f, r * 0.19f, i * 72f + 36f);
            }
            // dış çizgi
            p.strokeColor = new Color(0f, 0f, 0f, 0.35f); p.lineWidth = Mathf.Max(1f, r * 0.05f);
            p.BeginPath(); p.Arc(c, r - p.lineWidth * 0.5f, 0, 360); p.Stroke();
        }

        private static void Pentagon(Painter2D p, Vector2 c, float r, float rotDeg)
        {
            p.BeginPath();
            for (int i = 0; i < 5; i++)
            {
                float a = (rotDeg + i * 72f - 90f) * Mathf.Deg2Rad;
                var v = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
                if (i == 0) p.MoveTo(v); else p.LineTo(v);
            }
            p.ClosePath(); p.Fill();
        }
    }
}
