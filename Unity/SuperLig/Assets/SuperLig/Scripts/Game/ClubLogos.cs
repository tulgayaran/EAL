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
    /// <summary>İnsan kulüpleri için 20 özgün hazır amblem (StreamingAssets/Badges/crestNN.png; kalkan, daire, altıgen, baklava — şerit, yıldız, şevron, dalga…).
    /// Her amblemin kendi renk çifti vardır; seçilince kulübün birincil/ikincil rengi bu çifte döner (menajer sonradan değiştirebilir). Aynı amblem iki insan kulübünde olamaz (çekirdek reddeder).</summary>
    public sealed class Crest
    {
        public readonly string Id, Name, Primary, Secondary;
        public Crest(string id, string name, string primary, string secondary) { Id = id; Name = name; Primary = primary; Secondary = secondary; }
    }

    public static class Crests
    {
        public static readonly Crest[] All =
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
        };
        public static Crest Find(string id) { if (string.IsNullOrEmpty(id)) return null; foreach (var c in All) if (c.Id == id) return c; return null; }

        private static readonly Dictionary<string, Texture2D> _cache = new Dictionary<string, Texture2D>();
        public static Texture2D Texture(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (_cache.TryGetValue(id, out var t)) return t;
            Texture2D tex = null;
            try
            {
                string path = Path.Combine(Application.streamingAssetsPath, "Badges", id + ".png");
                if (File.Exists(path))
                {
                    tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "crest:" + id, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                    if (!tex.LoadImage(File.ReadAllBytes(path))) { Object.Destroy(tex); tex = null; }
                }
            }
            catch (System.Exception e) { Debug.LogWarning($"Amblem okunamadı ({id}): {e.Message}"); tex = null; }
            _cache[id] = tex;
            return tex;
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

        /// <summary>Kulüp amblemi: insan kulübü hazır amblem seçtiyse Badges/&lt;id&gt;.png, yoksa adına göre Logos/&lt;slug&gt;.png.</summary>
        public static Texture2D Get(Club c)
        {
            if (c == null) return null;
            if (!string.IsNullOrEmpty(c.BadgeId)) return Crests.Texture(c.BadgeId) ?? Get(c.Name);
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
            l.text = text ?? c?.Name ?? "?";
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
