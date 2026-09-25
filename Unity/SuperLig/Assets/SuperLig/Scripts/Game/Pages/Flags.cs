using System.Collections.Generic;
using SuperLig.Core.Data;
using UnityEngine;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Ülke bayrakları: Resources/Flags/&lt;kod&gt;.png (flag-icons, MIT; 48×36, ekranda 20×15). Uyruk adı → kod eşlemesi çekirdekte (NationFlags).
    /// Dokular bir kez yüklenir, önbellekte tutulur. Bilinmeyen uyruk → boş gri kutu.
    /// </summary>
    internal static class Flags
    {
        private static readonly Dictionary<string, Texture2D> Cache = new Dictionary<string, Texture2D>();

        public static Texture2D Texture(string nation)
        {
            var code = NationFlags.Code(nation);
            if (code == null) return null;
            if (!Cache.TryGetValue(code, out var t)) { t = Resources.Load<Texture2D>("Flags/" + code); Cache[code] = t; }
            return t;
        }

        /// <summary>Küçük bayrak öğesi (metinsiz). Uyruk bilinmiyorsa gri kutu.</summary>
        public static VisualElement Icon(string nation, float w = 28, float h = 21)
        {
            var v = new VisualElement(); v.AddToClassList("flag"); v.style.width = w; v.style.height = h;
            Set(v, nation);
            v.tooltip = nation;
            return v;
        }

        public static void Set(VisualElement v, string nation)
        {
            var t = Texture(nation);
            v.style.backgroundImage = t != null ? new StyleBackground(t) : new StyleBackground(StyleKeyword.None);
            v.EnableInClassList("none", t == null);
            v.tooltip = nation;
        }

        /// <summary>Bayrak + uyruk adı (satır içi).</summary>
        public static VisualElement WithName(string nation, string cls = "muted", float scale = 1f)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center;
            row.Add(Icon(nation, 28 * scale, 21 * scale));
            var l = new Label(nation); if (cls != null) l.AddToClassList(cls); l.style.marginLeft = 5 + 3 * (scale - 1); row.Add(l);
            return row;
        }
    }
}
