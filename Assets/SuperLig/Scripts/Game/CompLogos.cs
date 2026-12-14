using System.Collections.Generic;
using System.IO;
using SuperLig.Core.Sim;
using UnityEngine;
using UnityEngine.UIElements;

namespace SuperLig.Game
{
    /// <summary>
    /// YARIŞMA LOGOLARI (tasarım §11.2): StreamingAssets kökünde yazısız ikon &lt;ad&gt;.png ve yazılı tam logo &lt;ad&gt;_full.png (yoksa ikon kullanılır — FA Cup);
    /// ad MatchAudio.IntroName: "Premier League", "Champions League", "Europa League", "FA Cup", "Carabao Cup", "Community Shield". Championship, hazırlık maçı ve öbür liglerin logosu yoktur (null) — yazı kalır.
    /// Renk zemine göre: koyu ya da renkli zeminde beyaz siluet (white — dosyanın saydamlığı korunur, rengi beyaz), açık zeminde dosyanın kendi rengi (PL'nin açık bandı).
    /// Dosya yüklenirken saydam kenarları kırpılır (logo kutusunu tam doldurur) ve en uzun kenar MaxSize'a indirilir (bellek; küçük boylar için mipmap'li).
    /// </summary>
    public static class CompLogos
    {
        private const int MaxSize = 512;   // yüklenen dokunun en uzun kenarı (px; yalnız arayüz — ekranda en büyük kullanım ~100 px'lik başlık logosu)
        private static readonly Dictionary<string, Texture2D> Cache = new Dictionary<string, Texture2D>();

        /// <summary>Yarışmanın logosu var mı (yazısız ikon dosyası).</summary>
        public static bool Has(CompetitionKind k) => Tex(k, false, true) != null;

        /// <summary>Doku: full — yazılı tam logo (yoksa ikon); white — beyaz siluet. Dosya yoksa null.</summary>
        public static Texture2D Tex(CompetitionKind k, bool full, bool white)
        {
            string name = MatchAudio.IntroName(k); if (name == null) return null;
            string key = name + (full ? "_full" : "") + (white ? "#w" : "");
            if (Cache.TryGetValue(key, out var t)) return t;
            string file = full ? name + "_full" : name;
            Load(file, out var colored, out var whiteTex);   // dosya bir kez okunur: iki renk birlikte saklanır
            Cache[file] = colored; Cache[file + "#w"] = whiteTex;
            if (colored == null && full) { Cache[file] = Tex(k, false, false); Cache[file + "#w"] = Tex(k, false, true); }   // yazılı logo yoksa (FA Cup) yazısız ikon
            return Cache[key];
        }

        /// <summary>Yazısız ikon: size × size kutu (logo sığdırılır). Logo yoksa null.</summary>
        public static Image Icon(CompetitionKind k, float size, bool white = true)
        {
            var tex = Tex(k, false, white); if (tex == null) return null;
            var img = new Image { image = tex, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
            img.AddToClassList("comp-logo"); img.style.width = size; img.style.height = size; img.style.flexShrink = 0;
            return img;
        }

        /// <summary>Yazılı tam logo: verilen yükseklikte, en logonun oranından (yoksa yazısız ikon). Logo yoksa null.</summary>
        public static Image Full(CompetitionKind k, float height, bool white = true)
        {
            var tex = Tex(k, true, white); if (tex == null) return null;
            var img = new Image { image = tex, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
            img.AddToClassList("comp-logo"); img.style.height = height; img.style.width = Mathf.Round(height * tex.width / (float)tex.height); img.style.flexShrink = 0;
            return img;
        }

        /// <summary>Satır: yarışmanın ikonu + verilen yazı öğesi (ikonla yazı arasında boyun %40'ı). Logo yoksa yazı öğesinin kendisi döner (satır kurulmaz).</summary>
        public static VisualElement Prefix(CompetitionKind k, VisualElement label, float size, Justify justify = Justify.FlexStart, bool white = true)
        {
            var ic = Icon(k, size, white); if (ic == null) return label;
            var row = new VisualElement(); row.AddToClassList("comp-logo-row"); row.style.justifyContent = justify;
            ic.style.marginRight = Mathf.Round(size * 0.4f); row.Add(ic); row.Add(label);
            return row;
        }

        /// <summary>Widget başlığındaki nokta (widget-icon) yerine yarışmanın ikonu (18 px). Logo yoksa nokta kalır.</summary>
        public static void WidgetIcon(VisualElement widget, CompetitionKind k)
        {
            var head = widget?.Q(className: "widget-head"); var dot = head?.Q(className: "widget-icon"); if (dot == null) return;
            var ic = Icon(k, 18); if (ic == null) return;
            ic.style.marginRight = 8; head.Insert(head.IndexOf(dot), ic); dot.RemoveFromHierarchy();
        }

        /// <summary>StreamingAssets/&lt;file&gt;.png: saydam kenarlar kırpılır, en uzun kenar MaxSize'a indirilir (blok ortalaması, saydamlıkla ağırlıklı); iki doku — dosyanın rengi ve beyaz siluet. Yoksa / okunamazsa ikisi de null.</summary>
        private static void Load(string file, out Texture2D colored, out Texture2D white)
        {
            colored = MakeTex(file, false, out var px, out int w, out int x0, out int y0, out int x1, out int y1);
            white = colored == null ? null : Build(file, true, px, w, x0, y0, x1, y1);
        }

        private static Texture2D MakeTex(string file, bool white, out Color32[] px, out int w, out int x0, out int y0, out int x1, out int y1)
        {
            px = null; w = 0; x0 = y0 = 0; x1 = y1 = -1;
            string path = Path.Combine(Application.streamingAssetsPath, file + ".png");
            if (!File.Exists(path)) return null;
            Texture2D src = null;
            try
            {
                src = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!src.LoadImage(File.ReadAllBytes(path))) return null;
                w = src.width; int h = src.height; px = src.GetPixels32();
                x0 = w; y0 = h; x1 = -1; y1 = -1;
                for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if (px[y * w + x].a > 8) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
                if (x1 < 0) return null;
                return Build(file, white, px, w, x0, y0, x1, y1);
            }
            catch (System.Exception e) { Debug.LogWarning($"Yarışma logosu okunamadı ({file}): {e.Message}"); return null; }
            finally { if (src != null) Object.Destroy(src); }
        }

        /// <summary>Kırpılmış ve küçültülmüş doku (mipmap'li).</summary>
        private static Texture2D Build(string file, bool white, Color32[] px, int w, int x0, int y0, int x1, int y1)
        {
            try
            {
                int cw = x1 - x0 + 1, ch = y1 - y0 + 1, f = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(cw, ch) / (float)MaxSize));
                int ow = (cw + f - 1) / f, oh = (ch + f - 1) / f; var outPx = new Color32[ow * oh];
                for (int oy = 0; oy < oh; oy++)
                    for (int ox = 0; ox < ow; ox++)
                    {
                        float r = 0, g = 0, b = 0, a = 0; int n = 0;
                        for (int dy = 0; dy < f; dy++)
                        {
                            int sy = y0 + oy * f + dy; if (sy > y1) break;
                            for (int dx = 0; dx < f; dx++)
                            {
                                int sx = x0 + ox * f + dx; if (sx > x1) break;
                                var p = px[sy * w + sx]; float pa = p.a / 255f; r += p.r * pa; g += p.g * pa; b += p.b * pa; a += pa; n++;
                            }
                        }
                        byte A = (byte)Mathf.Clamp(Mathf.RoundToInt(a / Mathf.Max(1, n) * 255f), 0, 255);
                        outPx[oy * ow + ox] = white ? new Color32(255, 255, 255, A)
                            : a <= 0f ? new Color32(0, 0, 0, 0) : new Color32((byte)Mathf.Clamp(Mathf.RoundToInt(r / a), 0, 255), (byte)Mathf.Clamp(Mathf.RoundToInt(g / a), 0, 255), (byte)Mathf.Clamp(Mathf.RoundToInt(b / a), 0, 255), A);
                    }
                var tex = new Texture2D(ow, oh, TextureFormat.RGBA32, true) { name = "comp:" + file + (white ? "#w" : ""), filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp };
                tex.SetPixels32(outPx); tex.Apply(true, false);
                return tex;
            }
            catch (System.Exception e) { Debug.LogWarning($"Yarışma logosu kurulamadı ({file}): {e.Message}"); return null; }
        }
    }
}
