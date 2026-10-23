using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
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
                // Seçilenler (üst grup) ile seçilmeyenlerin sınırı: seçilmeyenlerin ilk satırının üstüne kalın turuncu çizgi (satır kabına sınıf; satırlar geri dönüşümlü, her bağlamada yeniden ayarlanır)
                bool sep = !inWish && i > 0 && st != null && st.InWish(rows[i - 1].Id);
                void MarkRow() { var row = b.parent; while (row != null && !row.ClassListContains("unity-multi-column-view__row-container")) row = row.parent; row?.EnableInClassList("pick-sep", sep); }
                if (b.parent != null) MarkRow(); else b.schedule.Execute(MarkRow);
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
            ["cost"] = p => Cost1Y(p),
            ["club"] = p => p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).Name : "",
            ["nat"] = p => p.Nation,
            ["kn"] = p => Knowledge.Degree(World, Viewer, p),
            ["src"] = p => World.Draft.Seats[GameBootstrap.Instance.LocalSeat]?.IsOffered(p.Id) == true ? 1 : 0,
        };

        /// <summary>Mini mevki haritası (FM'in position map'i): koyu plaka üstünde 6 satır × 3 sütun nokta — ST · AML AMC AMR · ML MC MR · WBL DM WBR · DL DC DR · GK (SquadCoverage.Roles);
        /// ST ve GK satırında yalnız orta nokta, diğer satırlarda üç (awkward koyu gri), renk o yerdeki aşinalık: natural parlak yeşil · accomplished yeşil · competent sarı · unconvincing turuncu. Nokta 7 px, dikey aralık 2 px, yatay 8 px; plaka 43 × 58 px → liste satırı MapRowHeight (64 px).</summary>
        public const float MapRowHeight = 64;
        public static VisualElement PosMap(Player p, int dot = 7, int gap = 2, int gapX = 8)
        {
            var grid = new VisualElement { pickingMode = PickingMode.Ignore }; grid.AddToClassList("pm-grid");
            var roles = SuperLig.Core.Rating.SquadCoverage.Roles;
            for (int r = 0; r < 6; r++)
            {
                var row = new VisualElement { pickingMode = PickingMode.Ignore }; row.AddToClassList("pm-row");
                for (int c = 0; c < 3; c++)
                {
                    var d = new VisualElement { pickingMode = PickingMode.Ignore }; d.AddToClassList("pm-dot"); d.style.width = dot; d.style.height = dot; d.style.marginRight = c < 2 ? gapX : 0; d.style.marginBottom = r < 5 ? gap : 0;   // yatay aralık daha geniş (plaka 43 × 58 px)
                    var role = System.Array.Find(roles, x => x.Row == r && x.Col == c);
                    if ((r == 0 || r == 5) && c != 1) d.AddToClassList("empty");   // ST ve GK satırında yalnız orta nokta (oyuncu sayfasındaki krokiyle aynı)
                    if (role != null && p != null)
                    {
                        int rt = SuperLig.Core.Rating.SquadCoverage.RoleRating(p, role);   // rolün mevkisinin aşinalığı (oyuncu sayfasındaki krokiyle aynı)
                        var f = SuperLig.Core.Rating.PositionFit.Of(rt);
                        if (f == SuperLig.Core.Rating.Familiarity.Natural) d.AddToClassList("natural"); else if (f == SuperLig.Core.Rating.Familiarity.Accomplished) d.AddToClassList("accomplished"); else if (f == SuperLig.Core.Rating.Familiarity.Competent) d.AddToClassList("competent"); else if (f == SuperLig.Core.Rating.Familiarity.Unconvincing) d.AddToClassList("unconvincing");
                    }
                    row.Add(d);
                }
                grid.Add(row);
            }
            if (p != null) grid.tooltip = "Positions: " + PositionFormat.Fm(p.Position, p.AltPositions) + "  (bright green natural · green accomplished · yellow competent · orange unconvincing · grey awkward)";
            return grid;
        }

        /// <summary>Mevki haritası sütunu (listelerde; satır boyu MapRowHeight ile).</summary>
        public static Column PosMapCol(List<Player> rows, float width = 58)
        {
            var c = new Column { name = "pmap", title = "", width = width, resizable = false, sortable = false }; SquadPage.CenterHeader(c);
            c.makeCell = () => { var w = new VisualElement(); w.AddToClassList("pm-cell"); return w; };
            c.bindCell = (e, i) => { e.Clear(); e.Add(PosMap(rows[i])); };
            return c;
        }

        /// <summary>İki satırlı ad sütunu: üstte ad (tıklanır → oyuncu sayfası), altında soluk alt satır (örn. "26-year-old striker"). Satır boyu 50 px ile.</summary>
        public static Column NameSub(List<Player> rows, Func<Player, string> sub, float width = 220)
        {
            var c = new Column { name = "name", title = "NAME", width = width, resizable = true }; SquadPage.LeftHeader(c);
            c.makeCell = () =>
            {
                var w = new VisualElement(); w.AddToClassList("cell"); w.AddToClassList("name-sub-cell");
                var l = new Label(); l.AddToClassList("link"); l.AddToClassList("name-sub-main"); l.RegisterCallback<ClickEvent>(_ => { if (l.userData is Player p) { UIShell.Instance.CloseModal(); UIShell.Instance.Open(new PlayerPage(p)); } }); w.Add(l);   // pencere içindeyse önce kapanır
                var s = new Label(); s.AddToClassList("name-sub-line"); w.Add(s);
                return w;
            };
            c.bindCell = (e, i) => { var p = rows[i]; var l = (Label)e[0]; l.text = p.Name; l.userData = p; ((Label)e[1]).text = sub(p); };
            return c;
        }

        /// <summary>Oyuncunun 1 yıllık toplam maliyeti: bonservis (VALUE) + bir yıllık maaş (WAGE P/A zaten yıllıktır = 12 aylık). Draft bütçesi de aynı toplamla ölçülür.</summary>
        public static long Cost1Y(Player p) => p.Value + p.Wage;

        /// <summary>VALUE · WAGE P/A · 1Y COST sütun üçlüsü (draft, scouting, arama listeleri aynı görünüm): hücreler € işaretsiz, "2.9M" / "300K" (Money.Plain);
        /// € yalnızca başlıkta. Bonservis ve maaş €0,1M katı olduğundan gösterilen rakamlar tam, toplam = parçaların toplamı.</summary>
        public static void AddMoneyCols(Columns cols, List<Player> rows)
        {
            cols.Add(SquadPage.TextCol(rows, "val", "VALUE €", 76, p => Money.Plain(p.Value), p => "num", center: true));
            cols.Add(SquadPage.TextCol(rows, "wage", "WAGE P/A €", 92, p => Money.Plain(p.Wage), p => "num", center: true));
            cols.Add(SquadPage.TextCol(rows, "cost", "1Y COST €", 86, p => Money.Plain(Cost1Y(p)), p => "num", center: true));
        }

        // ---------- Araç şeridi aralık filtreleri (fiyat / yaş / maliyet) ----------

        /// <summary>Serbest aralık kutusu: boş = sınırsız; virgül de ondalık sayılır; geçersiz → -1.</summary>
        public static double ParseNum(string t) => double.TryParse((t ?? "").Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : -1;

        /// <summary>v, [min,max] aralığında mı (kutular scale ile çarpılır: €M için 1e6, yaş için 1).</summary>
        public static bool InRange(string min, string max, double v, double scale = 1)
        {
            double lo = ParseNum(min), hi = ParseNum(max);
            return (lo < 0 || v >= lo * scale) && (hi < 0 || v <= hi * scale);
        }

        /// <summary>Sayfa alanında tutulan aralık (yeniden çizimde korunur).</summary>
        public sealed class NumRange
        {
            public string Min = "", Max = "";
            public bool Empty => string.IsNullOrWhiteSpace(Min) && string.IsNullOrWhiteSpace(Max);
            public bool Has(double v, double scale = 1) => InRange(Min, Max, v, scale);
        }

        /// <summary>Araç şeridine "ALL …" temizleme düğmesi + min/max kutuları ekler; yazarken onChange (liste yerinde yenilenir, sayfa yeniden çizilmez).</summary>
        public static void RangeTools(VisualElement tools, string allText, string minLabel, NumRange r, Action onChange, bool separator = true)
        {
            if (separator) { var sep = new Label("  |  "); sep.AddToClassList("muted"); tools.Add(sep); }
            TextField minF = null, maxF = null; Button all = null;
            all = new Button(() => { r.Min = ""; r.Max = ""; minF.SetValueWithoutNotify(""); maxF.SetValueWithoutNotify(""); all.EnableInClassList("active", true); onChange(); }) { text = allText };
            all.AddToClassList("tool-btn"); all.EnableInClassList("active", r.Empty); tools.Add(all);
            tools.Add(new Label(minLabel) { pickingMode = PickingMode.Ignore });
            minF = new TextField { value = r.Min }; minF.AddToClassList("draft-search"); minF.AddToClassList("range");
            minF.RegisterValueChangedCallback(e => { r.Min = e.newValue; all.EnableInClassList("active", r.Empty); onChange(); }); tools.Add(minF);
            tools.Add(new Label("max") { pickingMode = PickingMode.Ignore });
            maxF = new TextField { value = r.Max }; maxF.AddToClassList("draft-search"); maxF.AddToClassList("range");
            maxF.RegisterValueChangedCallback(e => { r.Max = e.newValue; all.EnableInClassList("active", r.Empty); onChange(); }); tools.Add(maxF);
        }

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
