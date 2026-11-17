using System.Collections.Generic;
using System.IO;
using SuperLig.Core.Model;
using UnityEngine;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Formalar (Squad › Kits; ileride Tactics sahası). StreamingAssets/Kits altındaki BEYAZ katmanlar kulübün renkleriyle boyanıp üst üste konur — CPU'da tek dokuya, önbellekte:
    /// kit_base (zemin rengi) · desen: kit_stripes ya da kit_halves (desen rengi; Plain'de yok) · kit_trim (yaka ve kol ağızları, desen rengi) · kit_shade (dış hat ve gölge, koyu — ShadeColor).
    /// Boyama: katmanın pikseli × renk (beyaz → tam renk), alfa ile üst üste (over). Katmanlar kit_base ile aynı boyda olmalı; eksik ya da farklı boydaki katman atlanır (uyarı),
    /// kit_base yoksa doku yok. Dosyaların değiştirme zamanı her istekte bakılır: PNG yeniden dışa aktarılınca sayfa yeniden açılınca yenisi görünür (önbellek boşalır).
    /// Dört seçenek (KitStyle; iç saha ve deplasmanda aynı, Options ekrandaki sıra): Plain (ana renk zemin, ikinci renk yaka) · PlainAlt (ikinci renk zemin, ana renk yaka) · Stripes (ikinci renk zemin + ana renk
    /// çubuklar) · Halves (ikinci renk zemin + ana renk sol yarı) — renkler seçenekle gelir (Colours). Seçim: insan kulübünde Club.HomeKit / AwayKit, yapay zekâ kulübünde rastgele ama sabit (StyleOf: dünya
    /// seed'i + kulüp → iç saha dört seçenekten, deplasman kalan üçten; oyun boyunca aynı, her bilgisayarda aynı). Numaralı forma öğesi Shirt, kartın üstüne yerleşimi OnCard (forma kartın parçasıdır: üstüne basınca kart sürüklenir / tıklanır;
    /// bırakma hedefi olarak da kart sayılır — Hit).
    /// </summary>
    internal static class Kits
    {
        public const string Folder = "Kits";
        /// <summary>kit_shade'in boyası: siyah, %75 opak — PNG beyaz da çizilse koyu çizgi olur.</summary>
        private static readonly Color ShadeColor = new Color(0f, 0f, 0f, 0.75f);
        private static readonly string[] Names = { "base", "stripes", "halves", "trim", "shade" };
        private static readonly Dictionary<string, Color32[]> _layers = new Dictionary<string, Color32[]>();
        private static readonly Dictionary<string, System.DateTime> _stamp = new Dictionary<string, System.DateTime>();
        private static readonly Dictionary<string, Texture2D> _cache = new Dictionary<string, Texture2D>();
        private static int _w, _h;

        private static string Dir => Path.Combine(Application.streamingAssetsPath, Folder);
        private static string PathOf(string n) => Path.Combine(Dir, "kit_" + n + ".png");

        /// <summary>kit_base okunabildi mi (yoksa forma gösterilmez).</summary>
        public static bool Available { get { Refresh(); return _layers.ContainsKey("base"); } }

        /// <summary>Dosyalardan biri değiştiyse (ya da eklendi / silindi) katmanları yeniden okur ve önbelleği boşaltır.</summary>
        public static void Refresh()
        {
            bool changed = false;
            foreach (var n in Names)
            {
                var p = PathOf(n); var t = File.Exists(p) ? File.GetLastWriteTimeUtc(p) : System.DateTime.MinValue;
                if (!_stamp.TryGetValue(n, out var old) || old != t) { changed = true; _stamp[n] = t; }
            }
            if (!changed) return;
            foreach (var tex in _cache.Values) if (tex != null) Object.Destroy(tex);
            _cache.Clear(); _layers.Clear(); _w = _h = 0;
            var sizes = new Dictionary<string, (int w, int h)>();
            foreach (var n in Names)
            {
                var p = PathOf(n); if (!File.Exists(p)) continue;
                try
                {
                    var t = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (t.LoadImage(File.ReadAllBytes(p))) { _layers[n] = t.GetPixels32(); sizes[n] = (t.width, t.height); }
                    Object.Destroy(t);
                }
                catch (System.Exception e) { Debug.LogWarning($"Forma katmanı okunamadı ({p}): {e.Message}"); }
            }
            if (!sizes.TryGetValue("base", out var bs)) { _layers.Clear(); return; }
            _w = bs.w; _h = bs.h;
            foreach (var n in Names)
                if (sizes.TryGetValue(n, out var sz) && (sz.w != _w || sz.h != _h))
                { Debug.LogWarning($"Forma katmanı kit_{n}.png {sz.w}×{sz.h}, kit_base {_w}×{_h} — atlandı (katmanlar aynı boyda olmalı)"); _layers.Remove(n); }
        }

        /// <summary>Desen ve iki renkle boyanmış forma dokusu (önbellekte; kit_base yoksa null). main: zemin (kit_base), pattern: desen ve trim.</summary>
        public static Texture2D Texture(KitStyle style, Color main, Color pattern)
        {
            Refresh();
            if (!_layers.TryGetValue("base", out var b)) return null;
            string key = $"{(int)style}:{ColorUtility.ToHtmlStringRGBA(main)}:{ColorUtility.ToHtmlStringRGBA(pattern)}";
            if (_cache.TryGetValue(key, out var hit) && hit != null) return hit;
            int n = _w * _h; var acc = new Color[n];
            void Over(Color32[] px, Color tint)
            {
                for (int i = 0; i < n; i++)
                {
                    float sa = px[i].a / 255f * tint.a; if (sa <= 0f) continue;
                    float sr = px[i].r / 255f * tint.r, sg = px[i].g / 255f * tint.g, sb = px[i].b / 255f * tint.b;
                    var d = acc[i]; float keep = d.a * (1f - sa), oa = sa + keep;
                    acc[i] = new Color((sr * sa + d.r * keep) / oa, (sg * sa + d.g * keep) / oa, (sb * sa + d.b * keep) / oa, oa);
                }
            }
            Over(b, main);
            string pat = style == KitStyle.Stripes ? "stripes" : style == KitStyle.Halves ? "halves" : null;
            if (pat != null && _layers.TryGetValue(pat, out var pp)) Over(pp, pattern);
            if (_layers.TryGetValue("trim", out var tr)) Over(tr, pattern);
            if (_layers.TryGetValue("shade", out var sh)) Over(sh, ShadeColor);
            var tex = new Texture2D(_w, _h, TextureFormat.RGBA32, false) { name = "kit:" + key, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels(acc); tex.Apply(false, true);
            _cache[key] = tex;
            return tex;
        }

        /// <summary>Ekrandaki seçenek sırası (Squad › Kits; iç saha ve deplasmanda aynı).</summary>
        public static readonly KitStyle[] Options = { KitStyle.Plain, KitStyle.PlainAlt, KitStyle.Stripes, KitStyle.Halves };
        /// <summary>Kartın altındaki ad.</summary>
        public static string Label(KitStyle st) => st switch { KitStyle.Plain => "PLAIN 1", KitStyle.PlainAlt => "PLAIN 2", KitStyle.Stripes => "STRIPES", _ => "HALVES" };
        /// <summary>Düz forma mı (numara yaka renginde; desenli formada beyaz, dış hatlı).</summary>
        public static bool IsPlain(KitStyle st) => st == KitStyle.Plain || st == KitStyle.PlainAlt;

        /// <summary>Seçeneğin renkleri (main: zemin — kit_base; pattern: desen ve yaka — kit_stripes / kit_halves, kit_trim): Plain ana renk + ikinci renk, öteki üçü ikinci renk + ana renk.</summary>
        public static (Color main, Color pattern) Colours(Club c, KitStyle st)
        {
            var p = SetupFlow.ParseColor(c?.PrimaryColor, new Color(0.23f, 0.36f, 0.86f)); var s = SetupFlow.ParseColor(c?.SecondaryColor, Color.white);
            return st == KitStyle.Plain ? (p, s) : (s, p);
        }

        /// <summary>Kulübün forması: insan kulübünde seçtiği (Squad › Kits), yapay zekâ kulübünde dünya seed'i ve kulüpten türeyen rastgele seçenek — iç saha dört seçenekten, deplasman iç sahanınkinden
        /// farklı kalan üçten (eşit olasılıkla; sabit).</summary>
        public static KitStyle StyleOf(World w, Club c, bool away)
        {
            if (c == null) return KitStyle.Plain;
            if (c.IsHuman) return away ? c.AwayKit : c.HomeKit;
            unchecked
            {
                uint h = (uint)((w?.Settings?.Seed ?? 0) * 73856093) ^ (uint)(c.Id * 19349663);
                h ^= h >> 16; h *= 0x7FEB352Du; h ^= h >> 15; h *= 0x846CA68Bu; h ^= h >> 16;
                int home = (int)(h % 4u), awayIx = (home + 1 + (int)((h >> 8) % 3u)) % 4;
                return Options[away ? awayIx : home];
            }
        }

        /// <summary>Kulübün iç saha / deplasman forması (seçenek StyleOf, renkler seçenekten).</summary>
        public static Texture2D Of(World w, Club c, bool away)
        {
            if (c == null) return null;
            var st = StyleOf(w, c, away); var (m, p) = Colours(c, st);
            return Texture(st, m, p);
        }

        /// <summary>Numaralı forma öğesi (kare, size px): kulübün iç saha / deplasman forması, ortasında forma numarası (0 = yok) — düz formada yaka renginde, çubuklu / parçalı formada beyaz ve koyu
        /// dış hatlı (desenin üstünde okunsun); yazı boyu size × 0,34, üstten size × 0,25. Görsel yoksa null.</summary>
        public static VisualElement Shirt(World w, Club c, bool away, float size, int number)
        {
            var tex = Of(w, c, away); if (tex == null) return null;
            var v = Image(tex, size);
            if (number > 0)
            {
                var num = new Label(number.ToString()) { pickingMode = PickingMode.Ignore }; num.AddToClassList("kit-num");
                num.style.fontSize = Mathf.Round(size * 0.34f); num.style.top = Mathf.Round(size * 0.25f);
                var st = StyleOf(w, c, away);
                if (IsPlain(st)) num.style.color = Colours(c, st).pattern; else num.AddToClassList("outlined");
                v.Add(num);
            }
            return v;
        }

        /// <summary>Formayı bir kartın üstüne yerleştirir (FM gibi): kartın üstünde ortalı, alt kenarı kartın üst kenarına overlap px biner; kart taşmaya açılır (with-kit: kırpmaz, üst şeridin
        /// köşeleri yuvarlanır). Forma kartın son çocuğudur (üst şeridin üstünde çizilir) ve tıklanabilir: üstüne basınca olay karta geçer — kart formadan tutulup sürüklenir, tıklanır
        /// (kartın PointerDown / Click dinleyicileri formayı da kapsar). shirt null ise bir şey yapmaz.</summary>
        public static void OnCard(VisualElement card, VisualElement shirt, float size, float overlap)
        {
            if (card == null || shirt == null) return;
            card.AddToClassList("with-kit");
            shirt.AddToClassList("kit-on-card"); shirt.style.top = -(size - overlap); shirt.pickingMode = PickingMode.Position;
            card.Add(shirt);
        }

        /// <summary>Nokta kartın ya da üstündeki formanın (OnCard) içinde mi — sürükle-bırakta hedef vurgusu ve bırakma: formanın üstüne bırakmak karta bırakmaktır.</summary>
        public static bool Hit(VisualElement card, Vector2 pos)
        {
            if (card == null) return false;
            if (card.worldBound.Contains(pos)) return true;
            if (!card.ClassListContains("with-kit")) return false;
            foreach (var ch in card.Children()) if (ch.ClassListContains("kit-on-card") && ch.worldBound.Contains(pos)) return true;
            return false;
        }

        /// <summary>Kare forma öğesi (doku yoksa boş).</summary>
        public static VisualElement Image(Texture2D tex, float size)
        {
            var v = new VisualElement { pickingMode = PickingMode.Ignore }; v.style.width = size; v.style.height = size;
            if (tex != null) v.style.backgroundImage = new StyleBackground(tex);
            return v;
        }
    }
}
