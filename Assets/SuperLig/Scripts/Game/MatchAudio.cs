using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using SuperLig.Core.Sim;
using UnityEngine;
using UnityEngine.Networking;

namespace SuperLig.Game
{
    /// <summary>
    /// Maç sesleri (§11.14): StreamingAssets/Audio altındaki dosyalar — hit.mp3 (topa vuruş), whistle.mp3 (hakem düdüğü: başlama, devre arası, bitiş), goal.mp3 (gol),
    /// crowd1..8.mp3 (stat atmosferi; olanlar yüklenir: karışık sırayla hepsi bir kez çalınır, sonra yeniden karıştırılır — aynı parça peş peşe gelmez; 4 sn çapraz geçiş; golde 6 sn yükselir, haylayt arasında kısılır, maçtan çıkınca söner).
    /// Yüklenen dosyalar konsola yazılır (MatchAudio: …).
    /// Eksik dosya sessizce atlanır. Tek örnek; ilk kullanımda kurulur. Ses düzeyi (Volume, 0–1) maç ekranındaki VOL kaydırıcısından; PlayerPrefs'te saklanır, bütün maç seslerini (tribün, efektler, çıkış müziği) çarpar.
    /// </summary>
    public sealed class MatchAudio : MonoBehaviour
    {
        public static MatchAudio Instance { get; private set; }
        private AudioSource _a, _b, _fx, _music;
        private AudioClip _hit, _whistle, _goal, _walkout, _redCard; private readonly List<AudioClip> _crowd = new List<AudioClip>();
        private bool _active, _usingA = true, _fading; private int _last = -1; private readonly List<int> _order = new List<int>(); private int _pos;
        private readonly System.Random _rng = new System.Random(unchecked(Environment.TickCount * 31 + (int)(DateTime.Now.Ticks & 0x7fffffff)));   // çalma sırası her açılışta farklı (oyunun seed'li Random'ından bağımsız)
        private float _swellUntil; private bool _quiet, _loaded, _paused;   // _loaded: bütün dosyalar yüklenmeden çalma listesi kurulmaz (yoksa ilk yüklenen crowd1 hep ilk çalar)
        private const float CrowdVol = 0.55f, QuietVol = 0.30f, SwellVol = 1.0f, Fade = 4f;
        private const string VolumeKey = "SuperLig.MatchVolume";
        private static float _volume = -1f;
        /// <summary>Maç sesi düzeyi 0–1 (varsayılan 1; PlayerPrefs). Tribün hedefi, efektler ve çıkış müziği bununla çarpılır.</summary>
        public static float Volume { get { if (_volume < 0f) _volume = Mathf.Clamp01(PlayerPrefs.GetFloat(VolumeKey, 1f)); return _volume; } }
        public static void SetVolume(float v)
        {
            _volume = Mathf.Clamp01(v); PlayerPrefs.SetFloat(VolumeKey, _volume); PlayerPrefs.Save();
            var i = Instance; if (i == null) return;
            if (i._fx != null) i._fx.volume = _volume;
            if (i._music != null && i._music.isPlaying) i._music.volume = 0.9f * _volume;
        }

        public static MatchAudio Ensure()
        {
            if (Instance == null) { var go = new GameObject("MatchAudio"); DontDestroyOnLoad(go); go.AddComponent<MatchAudio>(); }
            return Instance;
        }

        private void Awake()
        {
            Instance = this;
            _a = gameObject.AddComponent<AudioSource>(); _b = gameObject.AddComponent<AudioSource>(); _fx = gameObject.AddComponent<AudioSource>(); _music = gameObject.AddComponent<AudioSource>();
            foreach (var s in new[] { _a, _b, _fx, _music }) { s.playOnAwake = false; s.loop = false; s.spatialBlend = 0f; }
            _fx.volume = Volume;   // PlayOneShot ölçeği kaynağın düzeyiyle çarpılır
            if (FindFirstObjectByType<AudioListener>() == null) gameObject.AddComponent<AudioListener>();
            StartCoroutine(Load());
        }

        private IEnumerator Load()
        {
            string dir = Path.Combine(Application.streamingAssetsPath, "Audio");
            yield return LoadClip(Path.Combine(dir, "hit.mp3"), c => _hit = c);
            yield return LoadClip(Path.Combine(dir, "whistle.mp3"), c => _whistle = c);
            yield return LoadClip(Path.Combine(dir, "goal.mp3"), c => _goal = c);
            yield return LoadClip(Path.Combine(dir, "walkout.mp3"), c => _walkout = c);   // sahaya çıkış müziği (maç başı seremonisi; yoksa sessiz)
            yield return LoadClip(Path.Combine(dir, "redcardwhistle.mp3"), c => _redCard = c);   // kırmızı kart düdüğü (yoksa üç kısa düdük)
            for (int i = 1; i <= 8; i++) { int idx = i; yield return LoadClip(Path.Combine(dir, $"crowd{idx}.mp3"), c => { c.name = $"crowd{idx}"; _crowd.Add(c); }); }   // crowd1..8: olanlar yüklenir
            _loaded = true;
            Debug.Log($"MatchAudio: hit={(_hit != null)} whistle={(_whistle != null)} goal={(_goal != null)} walkout={(_walkout != null)} crowd={_crowd.Count} [{string.Join(", ", _crowd.ConvertAll(c => $"{c.name} {c.length:0}s"))}]");
        }

        private static IEnumerator LoadClip(string path, Action<AudioClip> set)
        {
            if (!File.Exists(path)) yield break;
            var type = Path.GetExtension(path).ToLowerInvariant() switch { ".ogg" => AudioType.OGGVORBIS, ".wav" => AudioType.WAV, _ => AudioType.MPEG };
            using var req = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, type);
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success) yield break;
            var clip = DownloadHandlerAudioClip.GetContent(req);
            if (clip != null) set(clip);
        }

        /// <summary>Sahaya çıkış müziği (StreamingAssets/Audio/walkout.mp3): seremoni başında çalar, bitince 1,5 sn'de söner. Tribün bu sırada kısık (SetQuiet).</summary>
        public void PlayWalkout() { PlayMusic(_walkout); }
        private void PlayMusic(AudioClip clip) { if (clip == null || _music == null) return; _music.clip = clip; _music.volume = 0.9f * Volume; _music.time = 0f; _music.Play(); }
        /// <summary>Seremoni müziğinin DUYULMAYA başladığı an (Time.unscaledTime): çalmaya başladığı an + parçanın başındaki sessizlik / yavaş giriş (LeadIn); henüz başlamadıysa −1 — MatchPage ikonu buna göre
        /// çıkarır. IntroMissing: yarışmanın müzik dosyası yok (ikon beklemez).</summary>
        public float IntroStartedAt { get; private set; } = -1f;
        public bool IntroMissing { get; private set; }
        private const float AudibleLevel = 0.15f;   // "müzik başladı" sayılan ilk tepe genliği (yalnız arayüz); Premier League.mp3 yavaş giriyor: 1,0 sn'ye kadar sessiz, bu düzeye ~1,7 sn'de varıyor
        private readonly Dictionary<string, float> _introLead = new Dictionary<string, float>();
        /// <summary>Parçanın başındaki sessizlik / yavaş giriş (sn): genliği AudibleLevel'i ilk aşan örneğe kadar; ilk 10 sn taranır. Okunamazsa 0.</summary>
        private static float LeadIn(AudioClip clip)
        {
            try
            {
                int ch = Math.Max(1, clip.channels), n = Math.Min(clip.samples, clip.frequency * 10); if (n <= 0) return 0f;
                var buf = new float[n * ch]; if (!clip.GetData(buf, 0)) return 0f;
                for (int i = 0; i < buf.Length; i++) if (buf[i] > AudibleLevel || buf[i] < -AudibleLevel) return (i / ch) / (float)clip.frequency;
                return 0f;
            }
            catch (Exception) { return 0f; }
        }
        private float Lead(string name) => _introLead.TryGetValue(name, out float l) ? l : 0f;
        public void StopWalkout(float fade = 1.5f) { _introWant = null; if (_music != null && _music.isPlaying) StartCoroutine(FadeOutMusic(fade)); }

        /// <summary>YARIŞMA SEREMONİSİ (maç öncesi; MatchPage.StartIntro): yarışmanın adı = ikon dosyası StreamingAssets/&lt;ad&gt;.png (.jpg da olur). null: seremoni yok (hazırlık maçı, Championship —
        /// ilk 11 kartı hemen açılır, çıkış müziği çalar). Yarışmanın ne ikonu ne müziği varsa da seremoni yoktur (MatchPage).</summary>
        public static string IntroName(CompetitionKind kind) => kind switch
        {
            CompetitionKind.SuperLig => "Premier League",
            CompetitionKind.ChampionsLeague => "Champions League",
            CompetitionKind.EuropaLeague => "Europa League",
            CompetitionKind.FaCup => "FA Cup",
            CompetitionKind.LeagueCup => "Carabao Cup",
            CompetitionKind.CommunityShield => "Community Shield",
            _ => null
        };
        /// <summary>Seremoninin müzik dosyası (StreamingAssets/&lt;ad&gt;.mp3, .ogg / .wav da olur): Champions League start.mp3 (oyunun açılış müziğiyle aynı dosya), Europa League Europa.mp3, öbürleri yarışmanın adıyla.</summary>
        public static string IntroMusicName(CompetitionKind kind) => kind switch
        {
            CompetitionKind.ChampionsLeague => "start",
            CompetitionKind.EuropaLeague => "Europa",
            CompetitionKind.LeagueCup => "FA Cup", CompetitionKind.CommunityShield => "FA Cup",   // Carabao Cup ve Community Shield: FA Cup'ın müziği
            _ => IntroName(kind)
        };
        /// <summary>Müzik dosyası var mı (StreamingAssets kökünde .mp3 / .ogg / .wav).</summary>
        public static bool IntroMusicExists(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            foreach (var ext in new[] { ".mp3", ".ogg", ".wav" }) if (File.Exists(Path.Combine(Application.streamingAssetsPath, name + ext))) return true;
            return false;
        }
        /// <summary>Günün maçının seremoni müziği önceden yüklenir (MatchDayPage açılırken): maç ekranında gecikmeden çalar. Başka yarışmanın bellekteki müziği bırakılır (uzun parçalar açılmış hâlde yer tutar); çalan parçaya dokunulmaz.</summary>
        public void PreloadIntro(string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            foreach (var k in new List<string>(_introClips.Keys))
            {
                if (k == name) continue;
                var c = _introClips[k]; if (c != null && _music != null && _music.clip == c) { if (_music.isPlaying) continue; _music.clip = null; }
                if (c != null) Destroy(c);
                _introClips.Remove(k);
            }
            if (!_introClips.ContainsKey(name)) StartCoroutine(LoadIntro(name));
        }
        private readonly Dictionary<string, AudioClip> _introClips = new Dictionary<string, AudioClip>(); private readonly HashSet<string> _introLoading = new HashSet<string>(); private string _introWant;
        /// <summary>Yarışmanın maç öncesi müziği: ilk kullanımda yüklenir (sonra bellekte); dosya yoksa çıkış müziği (walkout). StopWalkout ile söner.</summary>
        public void PlayIntro(string name)
        {
            IntroStartedAt = -1f; IntroMissing = false;
            if (string.IsNullOrEmpty(name)) { IntroMissing = true; PlayWalkout(); return; }
            _introWant = name;
            if (_introClips.TryGetValue(name, out var clip)) { if (clip != null) { PlayMusic(clip); IntroStartedAt = Time.unscaledTime + Lead(name); } else { IntroMissing = true; PlayWalkout(); } return; }
            StartCoroutine(LoadIntro(name));
        }
        private IEnumerator LoadIntro(string name)
        {
            if (!_introLoading.Add(name)) yield break;   // zaten yükleniyor: biten yükleme istenen müziği kendisi başlatır
            AudioClip got = null;
            foreach (var ext in new[] { ".mp3", ".ogg", ".wav" })
            {
                string path = Path.Combine(Application.streamingAssetsPath, name + ext);
                if (!File.Exists(path)) continue;
                yield return LoadClip(path, c => got = c);
                if (got != null) break;
            }
            _introClips[name] = got; _introLoading.Remove(name);   // yoksa null saklanır: yeniden aranmaz
            _introLead[name] = got != null ? LeadIn(got) : 0f;
            Debug.Log($"MatchAudio: intro {name} = {(got != null)} lead {Lead(name):0.00}s");
            if (_introWant != name) yield break;   // bu arada seremoni bitti
            if (got != null) { PlayMusic(got); IntroStartedAt = Time.unscaledTime + Lead(name); } else { IntroMissing = true; PlayWalkout(); }
        }
        private IEnumerator FadeOutMusic(float fade)
        {
            float v0 = _music.volume, t0 = Time.time;
            while (Time.time - t0 < fade && _music.isPlaying) { _music.volume = v0 * (1f - (Time.time - t0) / fade); yield return null; }
            _music.Stop(); _music.volume = v0;
        }
        /// <summary>Stat atmosferi başlar (maç ekranı açılınca).</summary>
        public void StartCrowd() { _active = true; }
        /// <summary>Söner (EXIT / CONTINUE).</summary>
        public void StopCrowd() { _active = false; }
        /// <summary>Haylayt arasında kısık.</summary>
        public void SetQuiet(bool quiet) { _quiet = quiet; }
        /// <summary>Maç durdurulunca tribün de durur (devam edince kaldığı yerden).</summary>
        public void SetPaused(bool paused)
        {
            _paused = paused;
            foreach (var src in new[] { _a, _b }) { if (src == null) continue; if (paused) { if (src.isPlaying) src.Pause(); } else src.UnPause(); }
        }
        public void Hit() { if (_hit != null) _fx.PlayOneShot(_hit, 0.8f); }
        public void Whistle(int times = 1) { if (_whistle != null) StartCoroutine(WhistleCo(times)); }
        /// <summary>Faul: kısa düdük (0,35 sn kesilir).</summary>
        public void ShortWhistle() { if (_whistle != null) StartCoroutine(ShortWhistleCo()); }
        private IEnumerator ShortWhistleCo()
        {
            var src = gameObject.AddComponent<AudioSource>(); src.playOnAwake = false; src.clip = _whistle; src.volume = 0.8f * Volume; src.Play();
            yield return new WaitForSeconds(0.35f);
            src.Stop(); Destroy(src);
        }
        /// <summary>Kırmızı kart: redcardwhistle.mp3; dosya yoksa üç düdük.</summary>
        public void RedCardWhistle() { if (_redCard != null) _fx.PlayOneShot(_redCard, 1.0f); else Whistle(3); }
        public void Swell() { _swellUntil = Time.time + 6f; }
        /// <summary>Gol: gol sesi + tribün yükselir.</summary>
        public void Goal() { if (_goal != null) _fx.PlayOneShot(_goal, 1.0f); Swell(); }

        private IEnumerator WhistleCo(int times)
        {
            for (int i = 0; i < times; i++) { _fx.PlayOneShot(_whistle, 0.9f); yield return new WaitForSeconds(Mathf.Min(0.7f, _whistle.length + 0.15f)); }
        }

        private void Update()
        {
            var cur = _usingA ? _a : _b;
            float target = (!_active ? 0f : Time.time < _swellUntil ? SwellVol : _quiet ? QuietVol : CrowdVol) * Volume;
            if (_paused) return;
            if (_active && _loaded && _crowd.Count > 0)
            {
                if (!cur.isPlaying && !_fading) { Next(cur, target); }
                else if (!_fading && cur.clip != null && cur.time > cur.clip.length - Fade - 0.1f) StartCoroutine(Crossfade(target));
            }
            if (!_fading)
            {
                cur.volume = Mathf.MoveTowards(cur.volume, target, Time.deltaTime * 0.6f);
                if (!_active && cur.volume <= 0.001f && cur.isPlaying) cur.Stop();
            }
        }

        private void Next(AudioSource src, float vol)
        {
            if (_crowd.Count == 0) return;
            if (_pos >= _order.Count)
            {
                // karışık çalma listesi: hepsi bir kez, ilk parça bir öncekiyle aynı olmasın
                _order.Clear(); for (int k = 0; k < _crowd.Count; k++) _order.Add(k);
                for (int k = _order.Count - 1; k > 0; k--) { int j = _rng.Next(0, k + 1); (_order[k], _order[j]) = (_order[j], _order[k]); }
                if (_order.Count > 1 && _order[0] == _last) (_order[0], _order[_order.Count - 1]) = (_order[_order.Count - 1], _order[0]);
                _pos = 0;
            }
            int i = _order[_pos++];
            _last = i; src.clip = _crowd[i]; src.volume = vol; src.Play();
            if (_last >= 0 && _pos == 1 && src.clip.length > 20f) src.time = (float)(_rng.NextDouble() * (src.clip.length - 10f));   // listenin ilk parçası rastgele bir yerinden başlar
            Debug.Log($"MatchAudio: crowd → {_crowd[i].name}");
        }

        private IEnumerator Crossfade(float target)
        {
            _fading = true;
            var from = _usingA ? _a : _b; var to = _usingA ? _b : _a;
            Next(to, 0f);
            float t0 = Time.time, v0 = from.volume;
            while (Time.time - t0 < Fade)
            {
                float k = (Time.time - t0) / Fade;
                float tv = (!_active ? 0f : Time.time < _swellUntil ? SwellVol : _quiet ? QuietVol : CrowdVol) * Volume;
                from.volume = v0 * (1f - k); to.volume = tv * k;
                yield return null;
            }
            from.Stop(); _usingA = !_usingA; _fading = false;
        }
    }
}
