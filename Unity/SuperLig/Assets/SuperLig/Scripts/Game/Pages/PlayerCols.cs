using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>Draft ve arama listelerinin ortak sütunları: + ADD/− REMOVE (draft istek listesi), tıklanabilir ad, bilgiye göre CA/PA aralığı.</summary>
    internal static class PlayerCols
    {
        private static World World => GameBootstrap.Instance.World;
        private static Club Viewer => GameBootstrap.Instance.MyClub;

        /// <summary>Draft listesi değişince sayfanın yerinde yenilenmesi (Draft sayfası atar; null → tüm sayfa yeniden çizilir, liste başa kayar).</summary>
        public static Action DraftChanged;

        /// <summary>Draft istek listesi düğmesi (draft açıkken; 1. adımda herkes eklenebilir, 2. adımda yalnızca sunulanlar; liste gönderildiyse yalnızca ✓).</summary>
        public static Column DraftAction(List<Player> rows)
        {
            var c = new Column { name = "act", title = "", width = 82, resizable = false }; SquadPage.LeftHeader(c);
            c.makeCell = () =>
            {
                var b = new Button(); b.AddToClassList("draft-btn");
                b.clicked += () =>
                {
                    if (b.userData is Player p)
                    {
                        var r = GameBootstrap.Instance.Send(new DraftToggleCommand { PlayerId = p.Id });
                        if (!r.Ok) UIShell.Instance.Toast(r.Message);
                        if (DraftChanged != null) DraftChanged(); else UIShell.Instance.Rebuild();
                    }
                };
                return b;
            };
            c.bindCell = (e, i) =>
            {
                var p = rows[i]; var b = (Button)e; b.userData = p;
                var st = World.Draft.Seats[GameBootstrap.Instance.LocalSeat];
                bool inWish = st != null && st.InWish(p.Id);
                bool locked = st == null || st.Submitted;
                // 2. adımda yalnızca scout listesindekiler eklenebilir (ön seçimler 1. adımda yapıldı); 2. liste turunda onaylılar da serbest (karar: vazgeçilebilir)
                bool notOffered = !locked && !inWish && st.Phase == DraftPhase.Scouting && !st.IsOffered(p.Id);
                b.text = locked ? (inWish ? "✓" : "") : inWish ? "− REMOVE" : notOffered ? "not on list" : "+ ADD";
                b.tooltip = notOffered ? "Only players on your scouting list can be added in step 2" : "";
                b.SetEnabled(!locked && !notOffered);
                b.EnableInClassList("remove", inWish);
            };
            return c;
        }

        /// <summary>Uyruk sütunu: bayrak + ad.</summary>
        public static Column Nat(List<Player> rows, float width = 120)
        {
            var c = new Column { name = "nat", title = "NAT", width = width, resizable = true }; SquadPage.LeftHeader(c);
            c.makeCell = () =>
            {
                var w = new VisualElement(); w.AddToClassList("cell"); w.AddToClassList("nat-cell");
                var f = new VisualElement(); f.AddToClassList("flag"); w.Add(f);
                var l = new Label(); l.AddToClassList("nat-text"); w.Add(l);
                return w;
            };
            c.bindCell = (e, i) => { var p = rows[i]; Flags.Set(e[0], p.Nation); ((Label)e[1]).text = p.Nation; };
            return c;
        }

        public static Column Name(List<Player> rows, float width = 190)
        {
            var c = new Column { name = "name", title = "NAME", width = width, resizable = true }; SquadPage.LeftHeader(c);
            c.makeCell = () =>
            {
                var l = new Label(); l.AddToClassList("cell"); l.AddToClassList("link");
                l.RegisterCallback<ClickEvent>(_ => { if (l.userData is Player p) UIShell.Instance.Open(new PlayerPage(p)); });
                return l;
            };
            c.bindCell = (e, i) => { var l = (Label)e; l.text = rows[i].Name; l.userData = rows[i]; };
            return c;
        }

        /// <summary>CA: tam tanınan oyuncuda kesin, değilse 1 yıldızlık beyaz belirsizlik aralığı.</summary>
        public static Column Ca(List<Player> rows, float width = 92) => SquadPage.StarCol(rows, "ca", "CA", p => Knowledge.CaRange(World, Viewer, p), false, width);
        public static Column Pa(List<Player> rows, float width = 92) => SquadPage.StarCol(rows, "pa", "PA", p => Knowledge.PaRange(World, Viewer, p), true, width);

        /// <summary>Sıralama durumu (sayfa alanında tutulur ki yeniden çizimde korunsun).</summary>
        public sealed class SortState { public string Column; public bool Descending; }

        /// <summary>Sütun başlığına tıklayınca sırala: anahtarlar sütun adına göre; ilk tık azalan (değer/yıldız için doğal), ikinci tık artan.</summary>
        public static void EnableSorting(MultiColumnListView lv, List<Player> rows, Dictionary<string, Func<Player, IComparable>> keys, SortState state, Action onSort = null)
        {
            foreach (var col in lv.columns) col.sortable = keys.ContainsKey(col.name);
            lv.sortingMode = ColumnSortingMode.Custom;
            if (state.Column != null && keys.ContainsKey(state.Column))
            {
                lv.sortColumnDescriptions.Clear();
                lv.sortColumnDescriptions.Add(new SortColumnDescription(state.Column, state.Descending ? SortDirection.Descending : SortDirection.Ascending));
            }
            lv.columnSortingChanged += () =>
            {
                var d = lv.sortedColumns.FirstOrDefault();
                if (d == null || !keys.ContainsKey(d.columnName)) { state.Column = null; onSort?.Invoke(); return; }
                state.Column = d.columnName; state.Descending = d.direction == SortDirection.Descending;
                if (onSort != null) { onSort(); return; }   // sayfa listeyi kendisi kurar (örn. sabitlenmiş grup + sonuçlar ayrı sıralanır)
                Apply(rows, keys, state);
                lv.RefreshItems();
            };
        }

        /// <summary>Satırları duruma göre sıralar (yeniden çizimde de çağrılır).</summary>
        public static void Apply(List<Player> rows, Dictionary<string, Func<Player, IComparable>> keys, SortState state)
        {
            if (state.Column == null || !keys.TryGetValue(state.Column, out var key)) return;
            var sorted = state.Descending ? rows.OrderByDescending(key).ThenBy(p => p.Name).ToList() : rows.OrderBy(key).ThenBy(p => p.Name).ToList();
            rows.Clear(); rows.AddRange(sorted);
        }

        /// <summary>Ortak sıralama anahtarları (sütun adı → anahtar).</summary>
        public static Dictionary<string, Func<Player, IComparable>> DefaultKeys() => new Dictionary<string, Func<Player, IComparable>>
        {
            ["name"] = p => p.Name,
            ["pos"] = p => (int)p.Position,
            ["age"] = p => p.Age,
            ["ca"] = p => Knowledge.CaRange(World, Viewer, p).high,
            ["pa"] = p => Knowledge.PaRange(World, Viewer, p).high,
            ["val"] = p => p.Value,
            ["wage"] = p => p.Wage,
            ["club"] = p => p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).Name : "",
            ["nat"] = p => p.Nation,
            ["kn"] = p => Knowledge.Degree(World, Viewer, p),
            ["src"] = p => World.Draft.Seats[GameBootstrap.Instance.LocalSeat]?.IsOffered(p.Id) == true ? 1 : 0,
        };

        /// <summary>Bilgi düzeyi sütunu: renkli rozet (FULL yeşil · SCOUTED mavi · GOOD açık yeşil · FAIR sarı · VAGUE kırmızı) — her listede aynı görünüm (KnowledgeTag).</summary>
        public static Column Info(List<Player> rows)
        {
            var c = new Column { name = "kn", title = "INFO", width = 84, resizable = false, sortable = false }; SquadPage.CenterHeader(c);
            c.makeCell = () => { var w = new VisualElement(); w.AddToClassList("icon-cell"); var t = new Label(); t.AddToClassList("know-tag"); w.Add(t); return w; };
            c.bindCell = (e, i) => SetKnowledgeTag((Label)e[0], Knowledge.InfoLabel(World, Viewer, rows[i]));
            return c;
        }

        /// <summary>Bilgi düzeyi rozeti (Label): metin büyük harf, fon düzeye göre. Oyuncu sayfası, listeler ve karşılaştırma seçicisi aynı rozeti kullanır.</summary>
        public static Label KnowledgeTag(string label)
        {
            var t = new Label(); t.AddToClassList("know-tag"); SetKnowledgeTag(t, label); return t;
        }

        public static void SetKnowledgeTag(Label t, string label)
        {
            t.text = (label ?? "").ToUpperInvariant();
            t.style.backgroundColor = KnowledgeColor(label);
            t.style.color = label == "vague" ? UnityEngine.Color.white : new UnityEngine.Color(0.08f, 0.08f, 0.10f);
        }

        public static UnityEngine.Color KnowledgeColor(string label) => label switch
        {
            "full" => new UnityEngine.Color(0.22f, 0.95f, 0.42f),      // parlak yeşil (#38F26B) — GOOD'un limonundan açık seçik ayrılır
            "scouted" => new UnityEngine.Color(0.22f, 0.62f, 0.78f),
            "good" => new UnityEngine.Color(0.70f, 0.85f, 0.32f),      // limon yeşili
            "fair" => Page.AttrMid,
            _ => Page.AttrLow
        };
    }
}
