using System.Collections.Generic;
using SuperLig.Core.Model;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Metin içindeki oyuncu ve kulüp adlarını bulur (gelen kutusu mesajları vb.) ve tıklanır parçalara ayırır. Çekirdek düz metin üretir; adlar burada
    /// dünyadaki oyuncu/kulüp listesiyle eşlenir: en uzun eşleşme kazanır, kelime sınırı aranır ("Roma" "Romain"i yakalamaz). Sözlük dünya başına bir
    /// kez kurulur (ilk kelime → adaylar). Zengin metin bağlantı etiketi kullanılmaz (Unity sürümünde link olayları yok); metin akış düzeninde ayrı
    /// Label'lara bölünür (InboxFormat), ad parçaları "link" sınıfı alır — normal metin gibi görünür, üstüne gelince turuncu, tıklanınca sayfa açılır.
    /// </summary>
    public static class NameLinks
    {
        private sealed class Entry { public string Name; public string Show; public string Id; }   // Name: metinde aranan (tam ad), Show: yazılan (kulüpte kısa ad)
        private static World _world; private static int _count;
        private static Dictionary<string, List<Entry>> _byFirst;

        /// <summary>Metin parçası: düz metin (LinkId null) ya da tıklanır ad ("p:ID" / "c:ID"). Text yazılan (kulüpte kısa ad), Len kaynak metinde kapladığı uzunluk (tam ad).</summary>
        public struct Segment { public string Text; public string LinkId; public int Len; }

        private static void Build(World world)
        {
            _world = world; _count = world.Players.Count + world.Clubs.Count;
            _byFirst = new Dictionary<string, List<Entry>>();
            void Add(string name, string id, string show = null)
            {
                if (string.IsNullOrWhiteSpace(name)) return;
                int sp = name.IndexOf(' '); string first = sp < 0 ? name : name.Substring(0, sp);
                if (!_byFirst.TryGetValue(first, out var list)) _byFirst[first] = list = new List<Entry>();
                list.Add(new Entry { Name = name, Show = show ?? name, Id = id });
            }
            foreach (var c in world.Clubs) Add(c.Name, "c:" + c.Id, c.DisplayName);   // kulüp: puan cetvelindeki kısa adla yazılır (ClubNames)
            foreach (var p in world.Players) Add(p.Name, "p:" + p.Id);
            foreach (var list in _byFirst.Values) list.Sort((x, y) => y.Name.Length.CompareTo(x.Name.Length));   // en uzun ad önce
        }

        private static bool IsWordChar(char ch) => char.IsLetterOrDigit(ch);

        /// <summary>Düz metni parçalara ayırır: adlar LinkId'li, aradaki metin düz.</summary>
        public static List<Segment> Segments(string text, World world)
        {
            var segs = new List<Segment>();
            if (string.IsNullOrEmpty(text)) return segs;
            if (world == null) { segs.Add(new Segment { Text = text, Len = text.Length }); return segs; }
            if (_world != world || _count != world.Players.Count + world.Clubs.Count || _byFirst == null) Build(world);
            var plain = new System.Text.StringBuilder();
            int i = 0, n = text.Length;
            while (i < n)
            {
                bool wordStart = IsWordChar(text[i]) && (i == 0 || !IsWordChar(text[i - 1]));
                if (wordStart)
                {
                    int e = i; while (e < n && text[e] != ' ' && text[e] != '\n') e++;
                    string run = text.Substring(i, e - i), trimmed = run.TrimEnd('.', ',', ';', ':', '!', '?', ')', '(', '"', '\'', '—');
                    Entry best = null;
                    foreach (var key in trimmed == run ? new[] { run } : new[] { run, trimmed })
                    {
                        if (!_byFirst.TryGetValue(key, out var cands)) continue;
                        foreach (var c in cands)
                        {
                            if (i + c.Name.Length > n || string.CompareOrdinal(text, i, c.Name, 0, c.Name.Length) != 0) continue;
                            int after = i + c.Name.Length;
                            if (after < n && IsWordChar(text[after])) continue;   // "Roma" ≠ "Romain"
                            if (best == null || c.Name.Length > best.Name.Length) best = c;
                        }
                    }
                    if (best != null)
                    {
                        if (plain.Length > 0) { segs.Add(new Segment { Text = plain.ToString(), Len = plain.Length }); plain.Clear(); }
                        segs.Add(new Segment { Text = best.Show, LinkId = best.Id, Len = best.Name.Length });
                        i += best.Name.Length; continue;
                    }
                }
                plain.Append(text[i]); i++;
            }
            if (plain.Length > 0) segs.Add(new Segment { Text = plain.ToString(), Len = plain.Length });
            return segs;
        }

        /// <summary>Ad parçasına tıklama davranışı: oyuncu sayfası ya da kulüp sayfası.</summary>
        public static void Attach(VisualElement el, string linkId)
        {
            el.AddToClassList("link");
            el.RegisterCallback<ClickEvent>(_ => Open(linkId));
            if (linkId != null && linkId.StartsWith("p:") && int.TryParse(linkId.Substring(2), out int pid))   // oyuncu adı: sağ tık menüsü (teklif / kısa liste / scout)
                PlayerMenu.Attach(el, () => GameBootstrap.Instance?.Session?.World?.GetPlayer(pid));
        }

        public static void Open(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length < 3) return;
            var world = GameBootstrap.Instance?.Session?.World; if (world == null) return;
            if (!int.TryParse(id.Substring(2), out int n)) return;
            if (id[0] == 'p') { var p = world.GetPlayer(n); if (p != null) UIShell.Instance.Open(new PlayerPage(p)); }
            else if (id[0] == 'c') UIShell.Instance.OpenClub(world.GetClub(n));
        }
    }
}
