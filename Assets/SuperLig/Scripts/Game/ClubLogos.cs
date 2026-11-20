using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using SuperLig.Core.Model;
using UnityEngine;
using UnityEngine.UIElements;

namespace SuperLig.Game
{
    /// <summary>
    /// Kulüp amblemleri: StreamingAssets/Logos/&lt;slug&gt;.png (slug = kulüp adının sadeleştirilmiş hali: aksan yok, küçük harf, harf-rakam dışı → "-";
    /// örn. "FC Bayern München" → fc-bayern-munchen, "Beşiktaş" → besiktas). Dosya yoksa null → arayüz renkli harf rozetine düşer.
    /// İnsan kulübü gerçek bir kulübün adını taşıyorsa (ya da klasöre kendi PNG'sini koyarsa) onun amblemi görünür. Dokular bir kez okunur ve önbellekte kalır.
    /// </summary>
    /// <summary>İnsan kulüpleri için hazır amblemler (StreamingAssets/Badges/*.png): normal, tasarımın VARSAYILAN renkleriyle boyanmış PNG'ler (klasörde bakınca amblem görünür).
    /// Amblem kulübün seçtiği renklerle ÇALIŞMA ANINDA yeniden boyanır (Texture(id, primary, secondary)): her piksel varsayılan üçlüye — birincil, ikincil, vurgu (birincil
    /// koyuysa beyaz, açıksa siyah) — en küçük karelerle ağırlıklara ayrıştırılır, aynı ağırlıklarla yeni renkler toplanır; kimlik + renk çifti başına önbellek. Menajer rengi
    /// değiştirince amblem de değişir; kayıtta yalnızca BadgeId ve renkler durur. Klasördeki HER png listeye girer (dosya adı = kimlik, Club.BadgeId). Ad ve varsayılan renk çifti:
    /// klasörde badges.csv varsa (id,name,primary,secondary) oradan, yoksa gömülü tablodan (crest01…30); ikisinde de yoksa amblem olduğu gibi (boyanmadan) gösterilir.
    /// Seçilince kulübün renkleri bu çifte döner (sonra değiştirilebilir). Aynı amblem iki insan kulübünde olamaz (çekirdek reddeder). Üreteç: Data/Badges/gen.py (SVG → PNG + crests.json).</summary>
    public sealed class Crest
    {
        public readonly string Id, Name, Primary, Secondary;
        public Crest(string id, string name, string primary, string secondary) { Id = id; Name = name; Primary = primary; Secondary = secondary; }
    }

    public static class Crests
    {
        /// <summary>Gömülü ad/varsayılan renk tablosu (30 tasarım); klasörde dosyası olmayan girdi listelenmez.</summary>
        private static readonly Crest[] BuiltIn =
        {
            new Crest("crest01", "Crimson Stripes", "#C0262E", "#FFFFFF"),
            new Crest("crest02", "Azure Star", "#1F4FBF", "#FFFFFF"),
            new Crest("crest03", "Golden Chevron", "#E0B020", "#111111"),
            new Crest("crest04", "Emerald Band", "#1E8F4E", "#FFFFFF"),
            new Crest("crest05", "Violet Crescent", "#5B2A86", "#F2C94C"),
            new Crest("crest06", "Amber Bars", "#141414", "#F39C12"),
            new Crest("crest07", "Sea Wave", "#1FA3A8", "#123C6B"),
            new Crest("crest08", "Lightning", "#2F3542", "#A4D65E"),
            new Crest("crest09", "Claret Rose", "#7A1F3D", "#8FC7F0"),
            new Crest("crest10", "Iron Anchor", "#5C6370", "#C0262E"),
            new Crest("crest11", "Twin Towers", "#12285A", "#FFFFFF"),
            new Crest("crest12", "Sunburst", "#E8641B", "#FFFFFF"),
            new Crest("crest13", "Silver Cross", "#6B1E2E", "#E6E6E6"),
            new Crest("crest14", "Checkerboard", "#C0262E", "#FFFFFF"),
            new Crest("crest15", "Mountain Peaks", "#2E7D32", "#FFFFFF"),
            new Crest("crest16", "Falcon Wing", "#1A1A1A", "#FFFFFF"),
            new Crest("crest17", "Star Trio", "#3D8FD1", "#FFFFFF"),
            new Crest("crest18", "Halved", "#1E5BC6", "#101010"),
            new Crest("crest19", "Quartered", "#1B8A3A", "#F4D03F"),
            new Crest("crest20", "Northern Saltire", "#F4F4F4", "#C0262E"),
            new Crest("crest21", "Compass Rose", "#0F2B5B", "#E8C547"),
            new Crest("crest22", "Pine Forest", "#1F5F3A", "#FFFFFF"),
            new Crest("crest23", "Lighthouse", "#0B2545", "#F2C14E"),
            new Crest("crest24", "Crossed Swords", "#1A1A1A", "#D9D9D9"),
            new Crest("crest25", "Shamrock", "#FFFFFF", "#1E8F4E"),
            new Crest("crest26", "Sun and Sea", "#0B2545", "#F2C14E"),
            new Crest("crest27", "The Ball", "#1E1E1E", "#FFFFFF"),
            new Crest("crest28", "Snowflake", "#0F2B5B", "#A9DDF3"),
            new Crest("crest29", "Trident", "#0F2B3F", "#3EDBF0"),
            new Crest("crest30", "Acropolis", "#101010", "#E8C547"),
        };

        private static Crest[] _all;
        private static string Dir => Path.Combine(Application.streamingAssetsPath, "Badges");

        /// <summary>Klasördeki amblemler (dosya adına göre sıralı); bir kez taranır. Klasör yoksa boş.</summary>
        public static Crest[] All => _all ??= Scan();

        private static Crest[] Scan()
        {
            var list = new List<Crest>();
            try
            {
                if (!Directory.Exists(Dir)) return list.ToArray();
                var meta = new Dictionary<string, Crest>();
                foreach (var b in BuiltIn) meta[b.Id] = b;
                string csv = Path.Combine(Dir, "badges.csv");
                if (File.Exists(csv))
                    foreach (var line in File.ReadAllLines(csv))
                    {
                        var f = line.Split(','); if (f.Length < 2) continue;
                        string id = f[0].Trim(); if (id.Length == 0 || id.Equals("id", System.StringComparison.OrdinalIgnoreCase)) continue;
                        string name = f[1].Trim(), pri = f.Length > 2 ? f[2].Trim() : "", sec = f.Length > 3 ? f[3].Trim() : "";
                        meta.TryGetValue(id, out var old);
                        meta[id] = new Crest(id, name.Length > 0 ? name : old?.Name ?? Pretty(id), pri.Length > 0 ? pri : old?.Primary ?? "#1F4FBF", sec.Length > 0 ? sec : old?.Secondary ?? "#FFFFFF");
                    }
                var files = Directory.GetFiles(Dir, "*.png");
                System.Array.Sort(files, System.StringComparer.OrdinalIgnoreCase);
                foreach (var file in files)
                {
                    string id = Path.GetFileNameWithoutExtension(file);
                    list.Add(meta.TryGetValue(id, out var m) ? m : new Crest(id, Pretty(id), "", ""));   // renk çifti bilinmeyen amblem boyanmaz
                }
            }
            catch (System.Exception e) { Debug.LogWarning($"Amblem klasörü okunamadı: {e.Message}"); }
            return list.ToArray();
        }

        /// <summary>"crest21" → "Crest 21", "royal_lion" → "Royal lion".</summary>
        private static string Pretty(string id)
        {
            var m = Regex.Match(id, @"^([A-Za-z]+)(\d+)$");
            string t = m.Success ? m.Groups[1].Value + " " + m.Groups[2].Value.TrimStart('0') : id.Replace('_', ' ').Replace('-', ' ');
            return t.Length == 0 ? id : char.ToUpperInvariant(t[0]) + t.Substring(1);
        }

        public static Crest Find(string id) { if (string.IsNullOrEmpty(id)) return null; foreach (var c in All) if (c.Id == id) return c; return null; }

        private static readonly Dictionary<string, Texture2D> _masks = new Dictionary<string, Texture2D>();
        private static readonly Dictionary<string, Texture2D> _tinted = new Dictionary<string, Texture2D>();

        /// <summary>Dosyadaki amblem (Badges/&lt;id&gt;.png, varsayılan renkleriyle); yoksa null. Bir kez okunur.</summary>
        public static Texture2D Mask(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (_masks.TryGetValue(id, out var t)) return t;
            Texture2D tex = null;
            try
            {
                string path = Path.Combine(Dir, id + ".png");
                if (File.Exists(path))
                {
                    tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "crestmask:" + id, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                    if (!tex.LoadImage(File.ReadAllBytes(path))) { Object.Destroy(tex); tex = null; }
                }
            }
            catch (System.Exception e) { Debug.LogWarning($"Amblem okunamadı ({id}): {e.Message}"); tex = null; }
            _masks[id] = tex;
            return tex;
        }

        /// <summary>Amblem, tasarımın varsayılan renkleriyle (seçim ızgarası) = dosyanın kendisi.</summary>
        public static Texture2D Texture(string id) => Mask(id);

        /// <summary>Vurgu rengi: birincil koyuysa beyaz, açıksa siyaha yakın.</summary>
        private static Color Accent(Color p) => 0.299f * p.r + 0.587f * p.g + 0.114f * p.b > 0.55f ? new Color(0.08f, 0.08f, 0.08f) : Color.white;

        /// <summary>Amblem, verilen renk çiftiyle yeniden boyanmış. Piksel c için varsayılan üçlüde (P0, S0, K0) c ≈ P0 + wS·(S0−P0) + wK·(K0−P0) en küçük karelerle çözülür
        /// (0–1'e kırpılır, toplam ≤ 1), sonra yeni üçlüyle toplanır: wP·P + wS·S + wK·K; alfa dosyadan. Renk çifti dosyanınkiyle aynıysa ya da tasarımın varsayılanı bilinmiyorsa
        /// dosya olduğu gibi. Kimlik + renkler başına önbellek.</summary>
        public static Texture2D Texture(string id, string primaryHex, string secondaryHex)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var mask = Mask(id); if (mask == null) return null;
            var crest = Find(id);
            if (crest == null || string.IsNullOrEmpty(crest.Primary) || string.IsNullOrEmpty(crest.Secondary)) return mask;
            if (string.Equals(primaryHex, crest.Primary, System.StringComparison.OrdinalIgnoreCase) && string.Equals(secondaryHex, crest.Secondary, System.StringComparison.OrdinalIgnoreCase)) return mask;
            string key = id + "|" + (primaryHex ?? "") + "|" + (secondaryHex ?? "");
            if (_tinted.TryGetValue(key, out var done)) return done ?? mask;
            Texture2D tex = null;
            try
            {
                Color p0 = SetupFlow.ParseColor(crest.Primary, Color.blue), s0 = SetupFlow.ParseColor(crest.Secondary, Color.white), k0 = Accent(p0);
                Color p1 = SetupFlow.ParseColor(primaryHex, p0), s1 = SetupFlow.ParseColor(secondaryHex, s0), k1 = Accent(p1);
                Vector3 P0 = new Vector3(p0.r, p0.g, p0.b), U = new Vector3(s0.r - p0.r, s0.g - p0.g, s0.b - p0.b), V = new Vector3(k0.r - p0.r, k0.g - p0.g, k0.b - p0.b);
                float uu = Vector3.Dot(U, U), vv = Vector3.Dot(V, V), uv = Vector3.Dot(U, V), det = uu * vv - uv * uv;
                bool twoD = det > 1e-3f * uu * vv && det > 1e-6f;
                var src = mask.GetPixels32(); var dst = new Color32[src.Length];
                for (int i = 0; i < src.Length; i++)
                {
                    var m = src[i];
                    if (m.a == 0) { dst[i] = new Color32(0, 0, 0, 0); continue; }
                    var d = new Vector3(m.r / 255f, m.g / 255f, m.b / 255f) - P0;
                    float bu = Vector3.Dot(d, U), bv = Vector3.Dot(d, V), ws, wk;
                    if (twoD) { ws = (bu * vv - bv * uv) / det; wk = (bv * uu - bu * uv) / det; }
                    else { ws = uu > 0 ? bu / uu : 0; wk = 0; }
                    ws = Mathf.Clamp01(ws); wk = Mathf.Clamp01(wk);
                    if (ws + wk > 1f) { float t = ws + wk; ws /= t; wk /= t; }
                    float wp = 1f - ws - wk;
                    dst[i] = new Color32((byte)Mathf.RoundToInt(255f * (wp * p1.r + ws * s1.r + wk * k1.r)), (byte)Mathf.RoundToInt(255f * (wp * p1.g + ws * s1.g + wk * k1.g)), (byte)Mathf.RoundToInt(255f * (wp * p1.b + ws * s1.b + wk * k1.b)), m.a);
                }
                tex = new Texture2D(mask.width, mask.height, TextureFormat.RGBA32, false) { name = "crest:" + key, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                tex.SetPixels32(dst); tex.Apply(false, false);
            }
            catch (System.Exception e) { Debug.LogWarning($"Amblem boyanamadı ({id}): {e.Message}"); tex = null; }
            _tinted[key] = tex;
            return tex ?? mask;
        }
    }

    public static class ClubLogos
    {
        private static readonly Dictionary<string, Texture2D> _cache = new Dictionary<string, Texture2D>();
        private static string _dir;
        private static string Dir => _dir ??= Path.Combine(Application.streamingAssetsPath, "Logos");

        /// <summary>Data/Logos eşlemesindeki (logos-map.csv) ile aynı kural — Python tarafındaki slug() ile birebir.</summary>
        public static string Slug(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            var d = name.Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(d.Length);
            foreach (var ch in d) if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
            string s = sb.ToString().ToLowerInvariant().Replace("ı", "i").Replace("ß", "ss").Replace("ø", "o").Replace("æ", "ae").Replace("đ", "d").Replace("ł", "l");
            s = Regex.Replace(s, "[^a-z0-9]+", "-").Trim('-');
            return s;
        }

        /// <summary>Kulüp amblemi: insan kulübü hazır amblem seçtiyse Badges/&lt;id&gt;.png kulübün renkleriyle boyanmış, yoksa adına göre Logos/&lt;slug&gt;.png.</summary>
        public static Texture2D Get(Club c)
        {
            if (c == null) return null;
            if (!string.IsNullOrEmpty(c.BadgeId)) return Crests.Texture(c.BadgeId, c.PrimaryColor, c.SecondaryColor) ?? Get(c.Name);
            return Get(c.Name);
        }

        public static Texture2D Get(string clubName)
        {
            string slug = Slug(clubName);
            if (slug.Length == 0) return null;
            if (_cache.TryGetValue(slug, out var t)) return t;
            Texture2D tex = null;
            try
            {
                string path = Path.Combine(Dir, slug + ".png");
                if (File.Exists(path))
                {
                    tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "logo:" + slug, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                    if (!tex.LoadImage(File.ReadAllBytes(path))) { Object.Destroy(tex); tex = null; }
                }
            }
            catch (System.Exception e) { Debug.LogWarning($"Logo okunamadı ({clubName}): {e.Message}"); tex = null; }
            _cache[slug] = tex;
            return tex;
        }

        public static bool Has(Club c) => Get(c) != null;

        /// <summary>Amblem resmi (kare; logo sığdırılır). Yoksa null.</summary>
        public static Image Logo(Club c, float size)
        {
            var tex = Get(c); if (tex == null) return null;
            var img = new Image { image = tex, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
            img.AddToClassList("club-logo-img"); img.style.width = size; img.style.height = size;
            return img;
        }

        /// <summary>Rozet: amblem varsa resim, yoksa kulüp renkleriyle yuvarlak harf rozeti (insan kulüpleri).</summary>
        public static VisualElement Badge(Club c, float size, float fontSize = 0)
        {
            var img = Logo(c, size); if (img != null) return img;
            var v = new VisualElement { pickingMode = PickingMode.Ignore }; v.AddToClassList("club-logo-fallback");
            v.style.width = size; v.style.height = size; v.style.borderTopLeftRadius = v.style.borderTopRightRadius = v.style.borderBottomLeftRadius = v.style.borderBottomRightRadius = size / 2;
            v.style.backgroundColor = SetupFlow.ParseColor(c?.PrimaryColor, new Color(0.47f, 0.16f, 0.27f));
            var sec = SetupFlow.ParseColor(c?.SecondaryColor, Color.white);
            v.style.borderTopColor = v.style.borderBottomColor = v.style.borderLeftColor = v.style.borderRightColor = sec;
            float bw = Mathf.Max(1f, size / 17f); v.style.borderTopWidth = v.style.borderBottomWidth = v.style.borderLeftWidth = v.style.borderRightWidth = bw;
            if (size >= 24)
            {
                var l = new Label(c?.ShortName ?? "") { pickingMode = PickingMode.Ignore }; l.AddToClassList("club-logo-fallback-text");
                l.style.fontSize = fontSize > 0 ? fontSize : Mathf.Max(8f, size * 0.32f); l.style.color = sec; v.Add(l);
            }
            return v;
        }

        /// <summary>Tablo hücresi (TEAM sütunu): küçük amblem + ad. bindCell'de Bind ile doldurulur; renk sınıfları (mine/human/bölge) hücre kabına verilir, yazı miras alır.</summary>
        public static VisualElement TeamCell()
        {
            var w = new VisualElement(); w.AddToClassList("cell"); w.AddToClassList("team-cell");
            var img = new Image { scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore }; img.AddToClassList("team-logo"); w.Add(img);
            var l = new Label { pickingMode = PickingMode.Ignore }; l.AddToClassList("team-name"); w.Add(l);
            return w;
        }

        public static void Bind(VisualElement teamCell, Club c, string text = null)
        {
            var img = teamCell.Q<Image>(); var l = teamCell.Q<Label>();
            var tex = Get(c);
            img.image = tex; img.style.display = tex == null ? DisplayStyle.None : DisplayStyle.Flex;
            l.text = text ?? c?.DisplayName ?? "?";
        }

        /// <summary>Satır içi ad + amblem (fikstür satırları vb.): amblem solda ya da sağda.</summary>
        public static VisualElement NameWithLogo(Club c, string text, float size, bool logoRight, string labelClass)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center; row.style.flexGrow = 1; row.style.flexBasis = 0; row.style.flexShrink = 1; row.style.overflow = Overflow.Hidden;
            if (logoRight) row.style.justifyContent = Justify.FlexEnd;
            var l = new Label(text) { pickingMode = PickingMode.Ignore }; if (labelClass != null) l.AddToClassList(labelClass); l.style.flexGrow = 0; l.style.flexShrink = 1; l.style.flexBasis = StyleKeyword.Auto;   // fx-home/fx-away USS'teki flex-basis: 0 adı sıfıra indiriyordu
            var img = Logo(c, size); if (img != null) { img.style.flexShrink = 0; img.style.marginLeft = logoRight ? 6 : 0; img.style.marginRight = logoRight ? 0 : 6; }
            if (logoRight) { row.Add(l); if (img != null) row.Add(img); } else { if (img != null) row.Add(img); row.Add(l); }
            return row;
        }
    }
}
