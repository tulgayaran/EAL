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

        private static int _offerFrame = -1; private static HashSet<int> _offerIds = new HashSet<int>();
        /// <summary>Süren alış teklifim olan oyuncu mu (GameSession.OfferPlayerIds; karede bir kez hesaplanır): listelerde adı SARI yazılır (karar), teklif sonuçlanınca olağan rengine döner.</summary>
        public static bool OfferPending(Player p)
        {
            int f = UnityEngine.Time.frameCount;
            if (f != _offerFrame) { _offerFrame = f; _offerIds = GameBootstrap.Instance?.Session?.OfferPlayerIds(Viewer) ?? new HashSet<int>(); }
            return p != null && _offerIds.Contains(p.Id);
        }

        /// <summary>Draft listesi değişince sayfanın yerinde yenilenmesi (Draft sayfası atar; null → tüm sayfa yeniden çizilir, liste başa kayar).</summary>
        public static Action DraftChanged;

        /// <summary>Draft istek listesi düğmesi (draft açıkken; veritabanındaki herkes eklenebilir; liste gönderildiyse yalnızca ✓).</summary>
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
                bool signed = Viewer != null && p.ClubId.HasValue && p.ClubId == Viewer.Id;   // draft'ta imzalandı (açık artırma): listede değil, düğme kapalı
                bool locked = st == null || st.Submitted || signed;
                // Tek adım, tek ortak veritabanı (karar): bilinen oyuncu da NONE oyuncu da eklenir; 2. liste turunda onaylılar da serbest (karar: vazgeçilebilir)
                b.text = signed ? "✓ SIGNED" : locked ? (inWish ? "✓" : "") : inWish ? "− REMOVE" : "+ ADD";
                b.tooltip = "";
                b.SetEnabled(!locked);
                b.EnableInClassList("remove", inWish);
                // Seçilenler (üst grup) ile seçilmeyenlerin sınırı: seçilmeyenlerin ilk satırının üstüne kalın turuncu çizgi (satır kabına sınıf; satırlar geri dönüşümlü, her bağlamada yeniden ayarlanır)
                bool Top(Player x) => st != null && (st.InWish(x.Id) || (Viewer != null && x.ClubId.HasValue && x.ClubId == Viewer.Id));   // üst grup: imzalananlar + listedekiler
                bool sep = !Top(p) && i > 0 && Top(rows[i - 1]);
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
                PlayerMenu.AttachCell(l);   // sağ tık: teklif / kısa liste / scout
                return l;
            };
            c.bindCell = (e, i) => { var l = (Label)e; l.text = rows[i].Name; l.userData = rows[i]; l.EnableInClassList("offer", OfferPending(rows[i])); };   // süren teklifim: ad sarı
            return c;
        }

        /// <summary>CA: tam tanınan oyuncuda kesin, değilse 1 yıldızlık beyaz belirsizlik aralığı.</summary>
        public static Column Ca(List<Player> rows, float width = 92) => SquadPage.StarCol(rows, "ca", "CA", p => Knowledge.CaRange(World, Viewer, p), false, width);
        public static Column Pa(List<Player> rows, float width = 92) => SquadPage.StarCol(rows, "pa", "PA", p => Knowledge.PaRange(World, Viewer, p), true, width);

        /// <summary>Sıralama durumu (sayfa alanında tutulur ki yeniden çizimde korunsun).</summary>
        public sealed class SortState { public string Column; public bool Descending; }

        /// <summary>Uzun oyuncu listesinin sayısı ve grup seçimi (Draft ve Scouting › Player Database), araç şeridinde: süzgece uyan oyuncu sayısı ("66,362 players"; süzülmüşse "218 of 66,362 players")
        /// ve "Showing" açılır listesi — Size satırlık gruplar (1–5,000 · 5,001–10,000 · …; liste tek gruba sığıyorsa görünmez). Seçili grup sayfa alanında tutulur (yeniden çizimde korunur).
        /// Gruplar listenin TABAN sırasının dilimleridir (tahmini değer; aramada isabet): sütun sıralaması yalnız gösterilen grubu dizer, grubu değiştirmez.</summary>
        public sealed class Pager
        {
            public const int Size = 5000;   // bir grupta gösterilen satır — yalnız arayüz (kısa grup: kaydırma çubuğunun tutamacı büyür)
            public int Page;                 // seçili grup (0 tabanlı)
            private Label _count; private VisualElement _box; private DropdownField _dd;

            /// <summary>Sayı etiketini ve grup seçimini araç şeridine ekler; menajer başka grup seçince onChanged (liste yerinde yenilenir).</summary>
            public void AddTo(VisualElement tools, Action onChanged)
            {
                _count = new Label { pickingMode = PickingMode.Ignore }; _count.AddToClassList("muted"); _count.style.marginLeft = 14;
                tools.Add(_count);
                _box = new VisualElement(); _box.AddToClassList("row"); _box.style.alignItems = Align.Center; _box.style.flexShrink = 0; _box.style.marginLeft = 14;
                _box.Add(new Label("Showing") { pickingMode = PickingMode.Ignore });
                _dd = new DropdownField(new List<string> { "" }, 0); _dd.AddToClassList("years-dd"); _dd.AddToClassList("tac-dd"); _dd.style.width = 150; _dd.style.flexShrink = 0; _dd.style.marginLeft = 6;
                _dd.RegisterValueChangedCallback(e =>
                {
                    int i = _dd.choices.IndexOf(e.newValue);
                    if (i < 0 || i == Page) return;
                    Page = i; onChanged?.Invoke();
                });
                _box.Add(_dd);
                tools.Add(_box);
            }

            /// <summary>Listenin seçili grubu — KOPYA (sayfa onu sütuna göre dizer; listenin taban sırası bozulmaz). Sayı etiketi ve açılır liste güncellenir.
            /// list: süzgece uyan oyuncular (taban sırada), total: veritabanının tamamı.</summary>
            public List<Player> Slice(List<Player> list, int total)
            {
                int pages = Math.Max(1, (list.Count + Size - 1) / Size);
                Page = Math.Max(0, Math.Min(pages - 1, Page));   // liste kısaldıysa son gruba
                if (_count != null) _count.text = list.Count == total ? $"{total:N0} players" : $"{list.Count:N0} of {total:N0} players";
                if (_dd != null)
                {
                    var names = new List<string>(pages);
                    for (int i = 0; i < pages; i++) names.Add($"{i * Size + 1:N0}–{Math.Min((i + 1) * Size, list.Count):N0}");
                    _dd.choices = names; _dd.SetValueWithoutNotify(names[Page]);
                    _box.style.display = pages > 1 ? DisplayStyle.Flex : DisplayStyle.None;
                }
                return list.GetRange(Page * Size, Math.Min(Size, list.Count - Page * Size));
            }
        }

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
            ["val"] = p => Knowledge.ValueEstimate(World, Viewer, p),   // aralıkta ortası (gerçek değer sızmasın)
            ["wage"] = p => Knowledge.WageKnown(World, Viewer, p) ? p.Wage : -1,
            ["cost"] = p => Knowledge.WageKnown(World, Viewer, p) ? CostSeen(p) : -1,   // değer aralıksa ortasıyla (gerçek değer sızmasın)
            ["club"] = p => p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).DisplayName : "",
            ["nat"] = p => p.Nation,
            ["kn"] = p => Knowledge.InfoRank(World, Viewer, p),   // scoutlanmamış (NONE) aynı banttaki POOR'un altında
        };

        /// <summary>Mini mevki haritası (FM'in position map'i): koyu plaka üstünde 6 satır × 3 sütun nokta — ST · AML AMC AMR · ML MC MR · WBL DM WBR · DL DC DR · GK (SquadCoverage.Roles);
        /// ST ve GK satırında yalnız orta nokta, diğer satırlarda üç, renk o yerdeki aşinalık: natural parlak yeşil · accomplished yeşil · competent sarı · unconvincing turuncu · awkward kırmızıya çalan turuncu · ineffectual (1–4) koyu gri. Nokta 7 px, dikey aralık 2 px, yatay 8 px; plaka 43 × 58 px → liste satırı MapRowHeight (64 px).</summary>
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
                        if (f == SuperLig.Core.Rating.Familiarity.Natural) d.AddToClassList("natural"); else if (f == SuperLig.Core.Rating.Familiarity.Accomplished) d.AddToClassList("accomplished"); else if (f == SuperLig.Core.Rating.Familiarity.Competent) d.AddToClassList("competent"); else if (f == SuperLig.Core.Rating.Familiarity.Unconvincing) d.AddToClassList("unconvincing"); else if (f == SuperLig.Core.Rating.Familiarity.Awkward) d.AddToClassList("awkward");
                    }
                    row.Add(d);
                }
                grid.Add(row);
            }
            if (p != null) grid.tooltip = "Positions: " + PositionFormat.Fm(p.Position, p.AltPositions) + "  (bright green natural · green accomplished · yellow competent · orange unconvincing · red awkward)";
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
                PlayerMenu.AttachCell(l);   // sağ tık: teklif / kısa liste / scout
                var s = new Label(); s.AddToClassList("name-sub-line"); w.Add(s);
                return w;
            };
            c.bindCell = (e, i) =>
            {
                var p = rows[i]; var l = (Label)e[0]; l.text = p.Name; l.userData = p; l.EnableInClassList("offer", OfferPending(p));   // süren teklifim: ad sarı
                var s = (Label)e[1]; string think = ThinkingNote(p);
                s.text = p.Retiring ? RetiringNote : think ?? sub(p); s.EnableInClassList("ret", p.Retiring); s.EnableInClassList("ret-think", think != null);   // bırakacağını açıklamış ya da düşünen oyuncu: alt satırda emeklilik notu (yaş ve mevki kendi sütunlarında)
            };
            return c;
        }

        // ---------- Emeklilik notu ----------
        /// <summary>EMEKLİLİK NOTU — karar (tasarım §2.9 Emeklilik): bırakacağını açıklamış oyuncu (Player.Retiring) alınabildiği ve raporlandığı her yerde YAZIYLA belli edilir (yalnız renk ya da rozet değil) —
        /// onu alan menajer yalnız bu sezon için aldığını bilir. Metin her yerde aynıdır (SquadPage.RetiringTip); renk AGE sütunundaki emeklilik rengidir (.age-ret).</summary>
        public const string RetiringNote = SquadPage.RetiringTip;
        /// <summary>Zengin metinde emeklilik rengi (.age-ret ile aynı) — yalnız arayüz.</summary>
        public const string RetHex = "DE9660";
        /// <summary>Zengin metinde "bırakmayı düşünüyor" rengi (.ret-think ile aynı; emeklilik renginin soluğu) — yalnız arayüz.</summary>
        public const string ThinkHex = "B4A08C";
        /// <summary>BIRAKMAYI DÜŞÜNEN OYUNCU — karar (tasarım §2.9 Emeklilik): emeklilik kurası çekilmiş (34 yaş ve üstü; Player.RetireAge), henüz açıklamamış oyuncu herkese — scout
        /// gerekmeden — "Thinking of retiring in N years" (Retirement.YearsLeft); kurası yoksa ya da açıkladıysa null.</summary>
        public static string ThinkingNote(Player p)
        {
            if (p == null || p.Retiring) return null;
            int n = Retirement.YearsLeft(p);
            return n >= 2 ? $"Thinking of retiring in {n} years" : null;
        }
        /// <summary>Tek satırlı ad hücresi (açık artırma ve pazarlık tabloları): bırakacak oyuncunun adının yanında renkli "· retiring" (zengin metin); tam cümle ipucunda (MarkRet).</summary>
        public static string NameRet(Player p) => p.Retiring ? $"{p.Name}  <color=#{RetHex}>· retiring</color>" : p.Name;
        /// <summary>Aynı tabloların ad ve yaş hücresi: bırakacak oyuncuda ipucu tam cümledir; yaş hücresi emeklilik renginde.</summary>
        public static void MarkRet(Label name, Label age, Player p)
        {
            if (p == null || !p.Retiring) return;
            if (name != null) name.tooltip = RetiringNote;
            if (age != null) { age.AddToClassList("age-ret"); age.tooltip = RetiringNote; }
        }
        /// <summary>Tam cümlelik renkli not etiketi (kürsüdeki oyuncu, pazarlık kartı, karşılaştırma raporu): bırakacak oyuncuda emeklilik notu, bırakmayı düşünende soluk "Thinking of retiring in N years"; ötekilerde null.</summary>
        public static Label RetNote(Player p)
        {
            if (p == null) return null;
            if (p.Retiring) { var l = new Label(RetiringNote); l.AddToClassList("ret-note"); return l; }
            string think = ThinkingNote(p); if (think == null) return null;
            var t = new Label(think); t.AddToClassList("ret-note"); t.AddToClassList("think"); return t;   // bırakmayı düşünen oyuncu: soluk renk
        }
        /// <summary>Satır içi not (oyuncu sayfasının başlık satırı): "  ·  Retiring at the end of the season" emeklilik renginde, bırakmayı düşünende "  ·  Thinking of retiring in N years" soluk renkte; ötekilerde boş.</summary>
        public static string RetInline(Player p)
        {
            if (p != null && p.Retiring) return $"  ·  <color=#{RetHex}>{RetiringNote}</color>";
            string think = ThinkingNote(p);
            return think != null ? $"  ·  <color=#{ThinkHex}>{think}</color>" : "";   // bırakmayı düşünen oyuncu: soluk renkle
        }

        /// <summary>Oyuncunun 1 yıllık toplam maliyeti: bonservis (VALUE) + bir yıllık maaş (WAGE P/A zaten yıllıktır = 12 aylık). Draft bütçesi de aynı toplamla ölçülür.</summary>
        public static long Cost1Y(Player p) => Knowledge.ValueRange(World, Viewer, p).low + p.Wage;   // tek değer: piyasa değeri; draft'ta serbest oyuncu bonservissiz (yalnız maaş)
        /// <summary>Menajerin gördüğü 1 yıllık maliyet: değer aralıksa aralığın ortası + maaş (sıralama, FILTER; gerçek değer sızmaz), değilse Cost1Y.</summary>
        public static long CostSeen(Player p) => Knowledge.ValueEstimate(World, Viewer, p) + p.Wage;
        /// <summary>1Y COST hücresi: değer aralıksa maliyet de aralıktır ("41.2M–57.3M"), değilse tek rakam.</summary>
        public static string CostText(Player p)
        {
            if (!Knowledge.ValueIsRange(World, Viewer, p)) return Money.Plain(Cost1Y(p));
            var (lo, hi) = Knowledge.ValueRange(World, Viewer, p);
            return $"{Money.Plain(lo + p.Wage)}–{Money.Plain(hi + p.Wage)}";
        }

        /// <summary>VALUE sütun genişliği: tek değer (draft, kendi kadromuz) dar; aralık çıkabilecek listelerde ("€38.5M - €52M") geniş.</summary>
        public const float ValueColW = 96, ValueRangeColW = 140, CostRangeColW = 120;

        /// <summary>VALUE sütunu: FİYAT ETİKETİ (PriceTag) — tek değer ya da aralık (Knowledge.ValueRange: başkasının oyuncusu aralık; draft boyunca draft listemizdekiler tek değer); € etikettedir, başlık "VALUE".
        /// Sıralama aralığın ortasıyla (DefaultKeys "val"; gerçek değer sızmaz).</summary>
        public static Column ValueCol(List<Player> rows, float width = ValueColW)
        {
            var c = new Column { name = "val", title = "VALUE", width = width, resizable = false }; SquadPage.CenterHeader(c);
            c.makeCell = () => { var w = new VisualElement(); w.AddToClassList("price-cell"); w.Add(new PriceTag()); return w; };
            c.bindCell = (e, i) => ((PriceTag)e[0]).Set(World, Viewer, rows[i]);
            return c;
        }

        /// <summary>Para sütunları (draft, scouting, arama, kısa liste aynı görünüm). Draft boyunca VALUE (etiket) · WAGE P/A · 1Y COST — bütçe kuralı bonservis + ilk yıl maaşıdır;
        /// WAGE ve 1Y COST hücreleri € işaretsiz "2.9M" / "300K" (Money.Plain), € başlıkta. Draft listemizde olmayanın değeri ve 1Y COST'u aralıktır (Knowledge.ValueIsRange);
        /// <paramref name="ranges"/> false: listede yalnız draft listemizdekiler ve kendi oyuncularımız var — sütunlar dar. Draft kapandıktan sonra yalnız VALUE (başkasının oyuncusunda aralık):
        /// başkasının maaşı gizlidir, pazarlıkta öğrenilir.</summary>
        public static void AddMoneyCols(Columns cols, List<Player> rows, bool ranges = true)
        {
            if (!Knowledge.DraftPhase(World)) { cols.Add(ValueCol(rows, ValueRangeColW)); return; }
            cols.Add(ValueCol(rows, ranges ? ValueRangeColW : ValueColW));
            cols.Add(SquadPage.TextCol(rows, "wage", "WAGE P/A €", 92, p => Money.Plain(p.Wage), p => "num", center: true));
            cols.Add(SquadPage.TextCol(rows, "cost", "1Y COST €", ranges ? CostRangeColW : 86, CostText, p => "num", center: true));
        }

        // ---------- Aralık ölçütleri (FILTER penceresi: değer / maliyet / CA / PA; PlayerFilter) ----------

        /// <summary>Serbest aralık kutusu: boş = sınırsız; virgül de ondalık sayılır; geçersiz → -1.</summary>
        public static double ParseNum(string t) => double.TryParse((t ?? "").Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : -1;

        /// <summary>v, [min,max] aralığında mı (kutular scale ile çarpılır: €M için 1e6, yaş için 1).</summary>
        public static bool InRange(string min, string max, double v, double scale = 1)
        {
            double lo = ParseNum(min), hi = ParseNum(max);
            return (lo < 0 || v >= lo * scale) && (hi < 0 || v <= hi * scale);
        }

        /// <summary>Filtre penceresinde tutulan aralık (metin; boş = sınırsız).</summary>
        public sealed class NumRange
        {
            public string Min = "", Max = "";
            public bool Empty => string.IsNullOrWhiteSpace(Min) && string.IsNullOrWhiteSpace(Max);
            public bool Has(double v, double scale = 1) => InRange(Min, Max, v, scale);
        }

        /// <summary>Bilgi düzeyi sütunu: renkli rozet (FULL yeşil · GOOD açık yeşil · FAIR sarı · POOR turuncu · NONE kırmızı; scoutun tam raporladığı oyuncu da FULL) — her listede aynı görünüm (KnowledgeTag).</summary>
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

        /// <summary>Rozette scout tahminiyle tam bilinen oyuncu ("scouted") da FULL yazar ve FULL renginde (karar: tam raporlanan oyuncu FULL görünür; değerlerin tahmin olduğunu oyuncu sayfasındaki rozetin ipucu söyler).</summary>
        public static void SetKnowledgeTag(Label t, string label)
        {
            t.text = (label == "scouted" ? "full" : label ?? "").ToUpperInvariant();
            t.style.backgroundColor = KnowledgeColor(label);
            t.style.color = label == "none" ? UnityEngine.Color.white : new UnityEngine.Color(0.08f, 0.08f, 0.10f);
        }

        public static UnityEngine.Color KnowledgeColor(string label) => label switch
        {
            "full" => new UnityEngine.Color(0.22f, 0.95f, 0.42f),      // parlak yeşil (#38F26B) — GOOD'un limonundan açık seçik ayrılır
            "scouted" => new UnityEngine.Color(0.22f, 0.95f, 0.42f),   // FULL'un rengi (rozette FULL yazar)
            "good" => new UnityEngine.Color(0.70f, 0.85f, 0.32f),      // limon yeşili
            "fair" => Page.AttrMid,
            "poor" => new UnityEngine.Color(0.94f, 0.56f, 0.20f),      // turuncu: FAIR'in sarısı ile NONE'ın kırmızısı arasında
            _ => Page.AttrLow
        };
    }
}
