using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Personel tabloları (ortak): koçlar (genel, kaleci, kondisyon, fizyo) ve scoutlar için iki ayrı liste — oyuncu listeleri gibi MultiColumnListView (sabit sütunlar, başlık hizalı,
    /// başlığa tıklayınca sıralanır: ilk tık azalan, ikinci artan; sıra sayfa alanında tutulur, varsayılan kalite azalan). Sütunlar: (seçim — HIRE / ✓, sıralanınca seçilenler üstte), ad (bayrak),
    /// yaş, rol, kalite (yıldız), nitelikler (koçlar 12 koçluk niteliği + Physiotherapy, scoutlar 4; renkli sayı: 16+ yeşil, 10–15 sarı, altı kırmızı; rolün ana nitelikleri kalın), yıllık maaş,
    /// (kulüp sayfasında) sözleşme. Hiçbir açıklama metni yoktur.
    /// </summary>
    internal static class StaffTable
    {
        private const float PickW = 60, NameW = 200, AgeW = 48, RoleW = 136, ClubW = 150, StarsW = 112, AttrW = 46, WageW = 104, ContractW = 100;

        /// <summary>Sıralama durumu (sayfa alanında; yeniden çizimde korunur). Varsayılan: kalite azalan.</summary>
        public sealed class Sort { public string Column = "q"; public bool Descending = true; }

        /// <summary>Sıralanabilir personel listesi. picked / toggle verilirse ilk sütun düğmedir: seçili değilken pickLabel (HIRE), seçiliyken ✓ (pickEnabled false → soluk); contract → sözleşme sütunu;
        /// club → kişinin verideki kulübü (CLUB; draft listesinde ve işe alım sekmesinde); menu verilirse ada sağ tık o kişinin seçeneklerini açar (PlayerMenu.ShowItems; ad üstüne gelince sarı —
        /// player-link) — kulübün kendi personelinde (Backroom Team) satır başında düğme yoktur.</summary>
        public static MultiColumnListView List(List<Staff> rows, bool coaches, Sort sort, Func<Staff, bool> picked = null, Action<Staff> toggle = null, bool pickEnabled = true, bool contract = false, bool club = false, string pickLabel = "HIRE",
                                               Func<Staff, List<(string text, Action act, string why)>> menu = null)
        {
            var keys = new Dictionary<string, Func<Staff, IComparable>>();
            var cols = new Columns();
            if (toggle != null)
            {
                var c = new Column { name = "pick", title = "", width = PickW, resizable = false }; SquadPage.CenterHeader(c);
                c.makeCell = () =>
                {
                    var w = new VisualElement(); w.AddToClassList("icon-cell");
                    var b = new Button(); b.AddToClassList("tool-btn"); b.style.height = 22; b.style.minWidth = 44; b.style.marginLeft = 0; b.style.marginRight = 0;
                    b.clicked += () => { if (b.userData is Staff x) toggle(x); };
                    w.Add(b); return w;
                };
                c.bindCell = (e, i) => { var x = rows[i]; var b = (Button)e[0]; bool on = picked(x); b.userData = x; b.text = on ? "✓" : pickLabel; b.EnableInClassList("active", on); b.SetEnabled(pickEnabled); };
                cols.Add(c); keys["pick"] = x => picked(x) ? 1 : 0;
            }
            {
                var c = new Column { name = "name", title = "NAME", width = NameW, resizable = true }; SquadPage.LeftHeader(c);
                c.makeCell = () =>
                {
                    var w = new VisualElement(); w.AddToClassList("cell"); w.AddToClassList("nat-cell");
                    var f = new VisualElement(); f.AddToClassList("flag"); w.Add(f);
                    var l = new Label(); l.AddToClassList("cell"); w.Add(l);   // ad: normal yazı rengi (nat-text soluk)
                    if (menu != null)
                    {   // ada sağ tık: kişinin seçenekleri (sağ tık PointerDown düğme 1 ile — ContextClickEvent çalışma zamanında gelmiyor)
                        l.AddToClassList("player-link");
                        l.RegisterCallback<PointerDownEvent>(ev =>
                        {
                            if (ev.button != 1 || !(w.userData is Staff x)) return;
                            ev.StopImmediatePropagation();
                            PlayerMenu.ShowItems(menu(x), ev.position);
                        }, TrickleDown.TrickleDown);
                    }
                    return w;
                };
                c.bindCell = (e, i) => { var x = rows[i]; e.userData = x; Flags.Set(e[0], x.Nation); var l = (Label)e[1]; l.text = x.Name; l.style.unityFontStyleAndWeight = picked != null && picked(x) ? UnityEngine.FontStyle.Bold : UnityEngine.FontStyle.Normal; };
                cols.Add(c); keys["name"] = x => x.Name;
            }
            cols.Add(Text(rows, "age", "AGE", AgeW, x => x.Age.ToString(), true, _ => "dim")); keys["age"] = x => x.Age;
            cols.Add(Text(rows, "role", "ROLE", RoleW, x => CoachJobs.TypeLabel(x), false, _ => "dim")); keys["role"] = x => CoachJobs.TypeOrder(x);   // koçun türü: genel koç en güçlü niteliğiyle (Attacking Coach … Youth Coach)
            if (club) { cols.Add(Text(rows, "club", "CLUB", ClubW, x => string.IsNullOrEmpty(x.ClubName) ? "—" : x.ClubName, false, _ => "dim")); keys["club"] = x => x.ClubName ?? ""; }
            {
                var c = new Column { name = "q", title = "QUALITY", width = StarsW, resizable = false }; SquadPage.CenterHeader(c);
                c.makeCell = () => { var w = new VisualElement(); w.AddToClassList("icon-cell"); return w; };
                c.bindCell = (e, i) => { var x = rows[i]; e.Clear(); e.Add(Page.StarsOf(x.Stars, 10)); e.tooltip = $"{x.Stars:0.#} stars"; };
                cols.Add(c); keys["q"] = x => x.Quality;
            }
            foreach (var a in Staff.ShownAttrs(coaches ? StaffRole.Coach : StaffRole.Scout))
            {
                var attr = a; string name = "a" + (int)attr;
                var c = Text(rows, name, Short(attr), AttrW, x => x[attr].ToString(), true, x => x[attr] >= 16 ? "attr-hi" : x[attr] >= 10 ? "attr-mid" : "attr-lo",
                             x => Array.IndexOf(Staff.KeyAttrs(x.Role), attr) >= 0);
                c.bindHeader = e => { ((Label)e).text = c.title; e.tooltip = Staff.AttrLabel(attr); };   // başlık ipucu: niteliğin tam adı
                cols.Add(c); keys[name] = x => x[attr];
            }
            cols.Add(Text(rows, "wage", "WAGE", WageW, x => Money.Format(x.Wage) + " p/a", true)); keys["wage"] = x => x.Wage;
            if (contract) { cols.Add(Text(rows, "contract", "CONTRACT", ContractW, x => x.ContractUntil > 0 ? $"June {x.ContractUntil}" : "—", true, x => StaffPool.Expiring(GameBootstrap.Instance?.World, x) ? "ct-end" : "dim")); keys["contract"] = x => x.ContractUntil; }   // bu sezon biten sözleşme turuncu (yenilenebilir)

            var lv = new MultiColumnListView(cols)
            {
                itemsSource = rows, fixedItemHeight = 28, showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly,
                selectionType = SelectionType.None, sortingMode = ColumnSortingMode.Custom,
            };
            lv.style.flexGrow = 1;
            SquadPage.FixHeader(lv);
            foreach (var col in lv.columns) col.sortable = keys.ContainsKey(col.name);
            Apply(rows, keys, sort);
            if (sort.Column != null && keys.ContainsKey(sort.Column))
                lv.sortColumnDescriptions.Add(new SortColumnDescription(sort.Column, sort.Descending ? SortDirection.Descending : SortDirection.Ascending));
            lv.columnSortingChanged += () =>
            {
                var d = lv.sortedColumns.FirstOrDefault();
                if (d == null || !keys.ContainsKey(d.columnName)) { sort.Column = null; sort.Descending = true; }
                else { sort.Column = d.columnName; sort.Descending = d.direction == SortDirection.Descending; }
                Apply(rows, keys, sort); lv.RefreshItems();
            };
            return lv;
        }

        /// <summary>Satırları sıraya dizer: seçili sütun (eşitlikte kalite azalan, sonra ad); sütun yoksa kalite azalan.</summary>
        private static void Apply(List<Staff> rows, Dictionary<string, Func<Staff, IComparable>> keys, Sort sort)
        {
            IOrderedEnumerable<Staff> o = sort.Column != null && keys.TryGetValue(sort.Column, out var k)
                ? (sort.Descending ? rows.OrderByDescending(k) : rows.OrderBy(k)).ThenByDescending(x => x.Quality)
                : rows.OrderByDescending(x => x.Quality);
            var sorted = o.ThenBy(x => x.Name).ToList(); rows.Clear(); rows.AddRange(sorted);
        }

        /// <summary>Metin sütunu (ortalı ya da sola yaslı; isteğe bağlı renk sınıfı ve kalınlık).</summary>
        private static Column Text(List<Staff> rows, string name, string title, float width, Func<Staff, string> text, bool center, Func<Staff, string> cls = null, Func<Staff, bool> bold = null)
        {
            var c = new Column { name = name, title = title, width = width, resizable = false };
            if (center) SquadPage.CenterHeader(c); else SquadPage.LeftHeader(c);
            c.makeCell = () => { var l = new Label(); l.AddToClassList("cell"); if (center) l.AddToClassList("num"); return l; };
            c.bindCell = (e, i) =>
            {
                var x = rows[i]; var l = (Label)e; l.text = text(x);
                l.ClearClassList(); l.AddToClassList("cell"); if (center) l.AddToClassList("num");
                var k = cls?.Invoke(x); if (k != null) l.AddToClassList(k);
                l.style.unityFontStyleAndWeight = bold != null && bold(x) ? UnityEngine.FontStyle.Bold : UnityEngine.FontStyle.Normal;
            };
            return c;
        }

        private static string Short(StaffAttr a) => a switch
        {
            StaffAttr.Attacking => "ATT", StaffAttr.Defending => "DEF", StaffAttr.Fitness => "FIT", StaffAttr.Goalkeeping => "GK", StaffAttr.Possession => "POS", StaffAttr.Tactical => "TAC",
            StaffAttr.Technical => "TEC", StaffAttr.Youngsters => "YNG", StaffAttr.ManManagement => "MAN", StaffAttr.Motivating => "MOT", StaffAttr.Discipline => "DIS", StaffAttr.Determination => "DET",
            StaffAttr.JudgingAbility => "JA", StaffAttr.JudgingPotential => "JP", StaffAttr.Physiotherapy => "PHY", _ => "ADA",
        };

        /// <summary>Rol filtresi düğmeleri: ALL · COACHES · GK COACHES · FITNESS COACHES · PHYSIOS · SCOUTS (seçili "active").</summary>
        public static VisualElement Filter(StaffRole? current, bool all, Action<StaffRole?> set)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.style.marginBottom = 8;
            void Btn(string text, StaffRole? role, bool isAll)
            {
                var b = new Button(() => set(isAll ? (StaffRole?)null : role)) { text = text }; b.AddToClassList("tool-btn"); b.EnableInClassList("active", isAll ? all : (!all && current == role)); b.style.marginRight = 6; row.Add(b);
            }
            Btn("ALL", null, true); Btn("COACHES", StaffRole.Coach, false); Btn("GK COACHES", StaffRole.GkCoach, false); Btn("FITNESS COACHES", StaffRole.FitnessCoach, false); Btn("PHYSIOS", StaffRole.Physio, false); Btn("SCOUTS", StaffRole.Scout, false);
            return row;
        }
    }

    /// <summary>
    /// STAFF DRAFT — draft'ın son adımı, oyuncular imzalandıktan sonra (DraftStage.Staff): koltuğa sunulan listeden koç ve scout seçimi (Sim.StaffDraft). Üstte sayaçlar (koç n/20, scout n/10, yıllık maaş,
    /// personel bütçesi ve kalanı — Club.StaffBudget; altında iki bütçenin kaydırıcısı, Page.BudgetSplit) ve SUBMIT STAFF; rol filtresi; iki sıralanabilir liste (koçlar, scoutlar; StaffTable) — satır başındaki düğme seçer / bırakır (HIRE / ✓; seçilenin adı kalın);
    /// yıllık maaşlar toplamı personel bütçesine sığmalı (StaffCommand), sayaçlar ve listeler yerinde yenilenir. Gönderince "SUBMITTED — waiting"; herkes gönderince draft kapanır. Menüde yalnız bu evrede görünür.
    /// </summary>
    public sealed class StaffDraftPage : Page
    {
        public override string Id => "staff-draft";
        public override string Title => "Staff";
        public override string Icon => "✎";
        private StaffRole? _filter; private bool _all = true;
        private readonly StaffTable.Sort _sortCoaches = new StaffTable.Sort(), _sortScouts = new StaffTable.Sort();

        public override VisualElement Build(string tab)
        {
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1; page.style.minHeight = 0;
            var club = MyClub; var d = World.Draft;
            if (club == null || d == null || d.Stage != DraftStage.Staff || d.Seats[Boot.LocalSeat] == null) { page.Add(Placeholder("Staff hiring is not open.")); return page; }
            var st = d.Seats[Boot.LocalSeat];

            var head = new VisualElement(); head.AddToClassList("row"); head.style.alignItems = Align.Center; head.style.marginBottom = 6;
            var title = new Label("HIRE YOUR STAFF"); title.AddToClassList("page-title"); title.style.marginBottom = 0; head.Add(title);
            page.Add(head);
            page.Add(StaffTable.Filter(_filter, _all, r => { _all = r == null; _filter = r; UIShell.Instance.Rebuild(); }));

            // Solda iki liste alt alta (her biri kendi içinde kayar; yükseklik satır sayısıyla orantılı), sağda MY BACKROOM TEAM paneli (Draft sayfasındaki liste paneli gibi).
            // Seçim / bırakma sayfayı yeniden kurmaz: listeler yerinde yenilenir (kaydırma ve sıra korunur), sağ panel yeniden kurulur
            // Yükseklik sayfaya bağlı kalsın (flexBasis 0 + minHeight 0): sağ paneldeki liste uzayınca satır değil panelin kaydırması büyür
            var body = new VisualElement(); body.AddToClassList("row"); body.style.flexGrow = 1; body.style.flexBasis = 0; body.style.minHeight = 0;
            var area = new VisualElement(); area.style.flexGrow = 1; area.style.flexDirection = FlexDirection.Column; area.style.minWidth = 0; area.style.minHeight = 0;
            var summaryHost = new VisualElement(); summaryHost.style.flexShrink = 0; summaryHost.style.flexDirection = FlexDirection.Column; summaryHost.style.alignSelf = Align.Stretch; summaryHost.style.minHeight = 0;
            var people = st.StaffList.Select(World.GetStaff).Where(x => x != null).ToList();
            var lists = new List<MultiColumnListView>();
            void Toggle(Staff x)
            {
                var r = Boot.Send(new StaffCommand { Op = StaffOp.Toggle, StaffId = x.Id });
                if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
                foreach (var lv in lists) lv.RefreshItems();
                summaryHost.Clear(); summaryHost.Add(SummaryPanel(st, club, Toggle));
            }
            void Table(string titleText, bool coaches, List<Staff> rows, StaffTable.Sort sort)
            {
                if (rows.Count == 0) return;
                var w = Widget($"{titleText}  ·  {rows.Count}", out var wb, rows.Count); w.style.minHeight = 180; wb.style.flexGrow = 1;
                var lv = StaffTable.List(rows, coaches, sort, x => st.StaffPicks.Contains(x.Id), Toggle, !st.StaffDone, club: true);
                lists.Add(lv); wb.Add(lv); area.Add(w);
            }
            bool Show(StaffRole r) => _all || _filter == r;
            Table("COACHES", true, people.Where(x => x.IsCoach && Show(x.Role)).ToList(), _sortCoaches);
            if (Show(StaffRole.Scout)) Table("SCOUTS", false, people.Where(x => x.Role == StaffRole.Scout).ToList(), _sortScouts);
            body.Add(area);
            summaryHost.Add(SummaryPanel(st, club, Toggle));
            body.Add(summaryHost);
            page.Add(body);
            return page;
        }

        private static readonly (StaffRole role, string label, string color)[] RoleTiles =
        {
            (StaffRole.Coach, "COACH", "#3470BE"), (StaffRole.GkCoach, "GK", "#C49428"), (StaffRole.FitnessCoach, "FIT", "#2C8C54"), (StaffRole.Physio, "PHY", "#B5564A"), (StaffRole.Scout, "SCOUT", "#7C54B8"),
        };
        private static int Need(StaffRole r) => r switch { StaffRole.Coach => StaffEffects.NeedCoaches, StaffRole.GkCoach => StaffEffects.NeedGk, StaffRole.FitnessCoach => StaffEffects.NeedFitness, StaffRole.Physio => StaffEffects.NeedPhysios, _ => StaffEffects.NeedScouts };

        /// <summary>Sağ panel — MY BACKROOM TEAM (Draft sayfasının liste paneli gibi, 300 px, tablo kadar uzar): koç / scout sayıları, rol kutuları (genel · GK · kondisyon · fizyo · scout; sayı tam etki
        /// için gereken sayının altındaysa turuncu, ipucunda gereken), koçların ve scoutların ortalama yıldızı, personel bütçesi çubuğu (maaş mavi, kalan yeşil; WAGES P/A · LEFT · BUDGET),
        /// seçilenlerin listesi rol sırasıyla (yıldız, ad, rol, maaş; − bırakır), altta SUBMIT STAFF (gönderince "SUBMITTED — waiting").</summary>
        private VisualElement SummaryPanel(DraftSeatState st, Club club, Action<Staff> toggle)
        {
            var c = GameConfig.Current;
            var w = Widget("MY BACKROOM TEAM", out var wbody, 0f);
            w.style.width = 300; w.style.flexShrink = 0; w.style.flexGrow = 1; w.style.flexBasis = 0; w.style.minHeight = 0; w.style.marginRight = 0;
            wbody.style.flexGrow = 1; wbody.style.flexBasis = 0; wbody.style.minHeight = 0; wbody.style.flexDirection = FlexDirection.Column;
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.style.flexGrow = 1; scroll.style.flexBasis = 0; scroll.style.minHeight = 0; wbody.Add(scroll);
            var body = scroll.contentContainer;
            var foot = new VisualElement(); foot.style.flexShrink = 0; wbody.Add(foot);

            var picks = st.StaffPicks.Select(World.GetStaff).Where(x => x != null).ToList();
            var coaches = picks.Where(x => x.IsCoach).ToList(); var scouts = picks.Where(x => !x.IsCoach).ToList();
            long wages = picks.Sum(x => x.Wage), budget = club.StaffBudget; bool over = wages > budget;
            var lc = Line($"Coaches: {coaches.Count} / {c.StaffCoachMax}   (min {c.StaffCoachMin})", "hdr-strong"); if (coaches.Count < c.StaffCoachMin) lc.style.color = AttrLow; body.Add(lc);
            var ls = Line($"Scouts: {scouts.Count} / {c.StaffScoutMax}   (min {c.StaffScoutMin})", "hdr-strong"); if (scouts.Count < c.StaffScoutMin) ls.style.color = AttrLow; body.Add(ls);

            // Rol kutuları
            var tiles = new VisualElement(); tiles.AddToClassList("row"); tiles.style.marginTop = 8; tiles.style.justifyContent = Justify.SpaceBetween;
            foreach (var (role, label, color) in RoleTiles)
            {
                int n = picks.Count(x => x.Role == role), need = Need(role);
                var t = new VisualElement(); t.AddToClassList("pos-tile"); t.style.backgroundColor = SetupFlow.ParseColor(color, UnityEngine.Color.grey); t.style.paddingLeft = 2; t.style.paddingRight = 2;
                var num = new Label(n.ToString()); num.AddToClassList("pos-tile-num"); if (n < need) num.style.color = new UnityEngine.Color(1f, 0.80f, 0.40f); t.Add(num);
                var l = new Label(label); l.AddToClassList("pos-tile-label"); t.Add(l);
                t.tooltip = $"{Staff.RoleLabel(role)}: {n} hired · full effect from {need}";
                tiles.Add(t);
            }
            tiles[tiles.childCount - 1].style.marginRight = 0;
            body.Add(tiles);
            if (picks.Count > 0)
                body.Add(Line((coaches.Count > 0 ? $"Coaches {coaches.Average(x => x.Stars):0.0}★" : "") + (coaches.Count > 0 && scouts.Count > 0 ? "  ·  " : "") + (scouts.Count > 0 ? $"Scouts {scouts.Average(x => x.Stars):0.0}★" : "") + "  average", "muted"));

            // Personel bütçesi çubuğu
            var box = new VisualElement(); box.style.marginTop = 8;
            long scale = Math.Max(1, Math.Max(budget, wages));
            var bar = new VisualElement(); bar.AddToClassList("budget-bar"); bar.style.marginTop = 0; bar.style.height = 14;
            void Seg(string cls, long v) { var sg = new VisualElement(); sg.AddToClassList("budget-seg"); sg.AddToClassList(cls); sg.style.width = Length.Percent(UnityEngine.Mathf.Max(0f, 100f * v / scale)); bar.Add(sg); }
            Seg("wages", wages); if (over) Seg("over", wages - budget); else Seg("reserve", budget - wages);
            box.Add(bar);
            var row = new VisualElement(); row.AddToClassList("row"); row.style.marginTop = 6; row.style.justifyContent = Justify.SpaceBetween;
            row.Add(Stat("WAGES P/A", Money.Format(wages), "wages"));
            row.Add(Stat(over ? "OVER BY" : "LEFT", Money.Format(Math.Abs(budget - wages)), over ? "over" : "reserve"));
            row.Add(Stat("BUDGET", Money.Format(budget), "fees"));
            row[row.childCount - 1].style.marginRight = 0;
            box.Add(row);
            body.Add(box);
            // İki bütçenin kaydırıcısı: transfer bütçesi ↔ personel bütçesi (bu adımda da açık; alt uç seçilenlerin maaş toplamı)
            { var split = BudgetSplit(club, () => UIShell.Instance.Rebuild()); split.style.marginTop = 8; body.Add(split); }

            // Seçilenler: rol sırasıyla, kalite azalan — yıldız · ad · rol · maaş · −
            if (picks.Count > 0)
            {
                var hd = Line("HIRED", "tiny-title"); hd.style.marginTop = 10; body.Add(hd);
                StaffRole? lastRole = null;
                foreach (var x in picks.OrderBy(x => CoachJobs.TypeOrder(x)).ThenByDescending(x => x.Quality).ThenBy(x => x.Name))
                {
                    if (lastRole != null && lastRole != x.Role) { var sep = new VisualElement(); sep.style.height = 2; sep.style.backgroundColor = Accent; sep.style.marginTop = 4; sep.style.marginBottom = 4; body.Add(sep); }   // rol grupları arasında turuncu çizgi
                    lastRole = x.Role;
                    var r = new VisualElement(); r.AddToClassList("row"); r.AddToClassList("st-row"); r.style.alignItems = Align.Center; r.style.paddingLeft = 0; r.style.paddingRight = 0;
                    var stars = Page.StarsOf(x.Stars, 8); stars.style.flexShrink = 0; stars.style.marginRight = 6; r.Add(stars);
                    var name = new Label(x.Name.Length <= 18 || x.Name.IndexOf(' ') < 0 ? x.Name : x.Name.Substring(0, 1) + ". " + x.Name.Substring(x.Name.IndexOf(' ') + 1)); name.AddToClassList("cell"); name.style.paddingLeft = 0; name.style.flexGrow = 1; name.style.flexShrink = 1; name.tooltip = $"{x.Name} · {CoachJobs.TypeLabel(x)} · {x.Age}"; r.Add(name);
                    var role = new Label(CoachJobs.TypeShort(x)); role.AddToClassList("cell"); role.AddToClassList("dim"); role.style.flexGrow = 0; role.style.flexShrink = 0; role.style.width = 58; role.style.fontSize = 10; r.Add(role);
                    var wage = new Label(Money.Format(x.Wage)); wage.AddToClassList("cell"); wage.style.flexGrow = 0; wage.style.flexShrink = 0; wage.style.width = 56; wage.style.unityTextAlign = UnityEngine.TextAnchor.MiddleRight; wage.style.paddingLeft = 0; r.Add(wage);
                    if (!st.StaffDone)
                    {
                        var sx = x; var rm = new Button(() => toggle(sx)) { text = "−", tooltip = "Release" }; rm.AddToClassList("tool-btn"); rm.style.height = 20; rm.style.minWidth = 24; rm.style.marginLeft = 6; rm.style.marginRight = 0; rm.style.paddingLeft = 0; rm.style.paddingRight = 0; r.Add(rm);
                    }
                    body.Add(r);
                }
            }

            if (st.StaffDone)
            {
                var ok = Line("✓ SUBMITTED — waiting for the other managers. Press CONTINUE.", "hdr-strong"); ok.style.color = AttrHigh; ok.style.whiteSpace = WhiteSpace.Normal; ok.style.marginTop = 8; foot.Add(ok);
            }
            else
            {
                var problems = StaffDraft.Problems(World, st);   // alt sınırlar: en az StaffCoachMin koç, StaffScoutMin scout
                bool first = true;
                foreach (var pr in problems) { var msg = Line(pr, "muted"); msg.style.marginTop = first ? 8 : 2; msg.style.whiteSpace = WhiteSpace.Normal; msg.style.color = AttrLow; foot.Add(msg); first = false; }
                var submit = new Button(() => { var r = Boot.Send(new StaffCommand { Op = StaffOp.Submit }); UIShell.Instance.Toast(r.Message); if (r.Ok) UIShell.Instance.AfterStaffSubmitted(); else UIShell.Instance.Rebuild(); }) { text = "SUBMIT STAFF  ▶" };
                submit.AddToClassList("setup-btn"); submit.style.marginTop = 8; submit.SetEnabled(!over && problems.Count == 0);
                foot.Add(submit);
            }
            return w;
        }
    }

    /// <summary>
    /// STAFF (menü; draft kapanınca) — üç sekme; COACHING: koç işleri tablosu (CoachingPanel — koçlar × sekiz iş, yük ve yıldız). BACKROOM TEAM: kulübün teknik ekibi ve scoutları — sayfa başlığının satırında bütçe satırı (StaffBudgetLine: personele ödenen yıllık maaş
    /// ve personel bütçesi; ADJUST BUDGET düğmesi FINANCES › Summary'deki kaydırıcıya götürür), altında koç ve scout tabloları (StaffTable; sözleşme bitişi sütunuyla) — satır başında düğme yoktur; ada sağ tık seçenekleri açar
    /// (StaffItems: Renew Contract — sözleşmesinin son sezonundaki kişide; onay penceresi zamlı maaşı ve yeni bitişi yazar; CONTRACT sütununda bu sezon biten sözleşme turuncudur · Release from Contract — onay penceresi kalan sözleşmenin maaşını yazar; draft sürerken soluk). HIRE: işe alınabilecek herkes (havuz ve yapay zekâ kulüplerinin personeli; ad araması, rol filtresi, CLUB sütunu) — satır başındaki HIRE işe alır
    /// (alınan satırda ✓). Komut: StaffCommand Hire / Fire / Renew (GameSession.StaffMarket). Personel yoksa bilgi satırı.
    /// </summary>
    public sealed class StaffPage : Page
    {
        public override string Id => "staff";
        public override string Title => "Staff";
        public override string Icon => "✎";
        public const string TabTeam = "Backroom Team", TabCoaching = "Coaching", TabHire = "Hire";
        public override IReadOnlyList<string> Tabs => new[] { TabTeam, TabCoaching, TabHire };
        private StaffRole? _filter; private bool _all = true;
        private string _search = "";
        private readonly StaffTable.Sort _sortCoaches = new StaffTable.Sort(), _sortScouts = new StaffTable.Sort(), _sortHireCoaches = new StaffTable.Sort(), _sortHireScouts = new StaffTable.Sort();

        public override VisualElement Build(string tab)
        {
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1; page.style.minHeight = 0;
            var club = MyClub; if (club == null) { page.Add(Placeholder("No club.")); return page; }
            bool hire = tab == TabHire, coaching = tab == TabCoaching;
            var title = new Label(hire ? "STAFF — HIRE" : coaching ? "STAFF — COACHING" : $"STAFF — {club.DisplayName.ToUpperInvariant()}"); title.AddToClassList("page-title"); page.Add(title);
            if (World.Staff.Count == 0) { page.Add(Placeholder("This save has no staff.")); return page; }
            if (hire) { page.Add(HireTab(club)); return page; }
            if (coaching) { page.Add(CoachingPanel.Build(club)); return page; }   // koç işleri tablosu (CoachingPanel)
            var people = World.StaffOf(club).ToList();
            if (people.Count == 0 && World.Draft.Active && World.Draft.Stage == DraftStage.Staff) { page.Add(Placeholder("Hire your coaches and scouts on the Staff page of the draft.")); return page; }

            // Başlığın satırında bütçe satırı (karar: kutu yok): personele ödenen yıllık maaş, personel bütçesi, ADJUST BUDGET — kaydırıcı FINANCES › Summary'dedir; özet kutuları yok (koç ve scout çarpanları hesapta kullanılır, sayfada gösterilmez)
            { var top = new VisualElement(); top.AddToClassList("row"); top.AddToClassList("sb-top"); int ti = page.IndexOf(title); title.RemoveFromHierarchy(); top.Add(title); top.Add(StaffBudgetLine(club)); page.Insert(Math.Max(0, ti), top); }

            page.Add(StaffTable.Filter(_filter, _all, r => { _all = r == null; _filter = r; UIShell.Instance.Rebuild(); }));
            var area = new VisualElement(); area.style.flexGrow = 1; area.style.flexDirection = FlexDirection.Column;
            bool market = !World.Draft.Active;   // kovma draft kapandıktan sonra
            void Fire(Staff x)
            {
                long cost = StaffPool.PayOff(World, x);
                UIShell.Instance.Confirm("RELEASE STAFF", $"Release {x.Name}?",
                    cost > 0 ? $"{Money.Format(cost)} is paid for the rest of the contract (June {x.ContractUntil})." : "",
                    () => { var r = Boot.Send(new StaffCommand { Op = StaffOp.Fire, StaffId = x.Id }); if (!string.IsNullOrEmpty(r.Message)) UIShell.Instance.Toast(r.Message); UIShell.Instance.Rebuild(); },
                    "Release", "Cancel");
            }
            void Renew(Staff x)
            {
                UIShell.Instance.Confirm("RENEW CONTRACT", $"Renew {x.Name}?", $"{Money.Format(StaffPool.RenewWage(World, x))} a year until June {StaffPool.RenewUntil(World)} (now {Money.Format(x.Wage)}).",
                    () => { var r = Boot.Send(new StaffCommand { Op = StaffOp.Renew, StaffId = x.Id }); if (!string.IsNullOrEmpty(r.Message)) UIShell.Instance.Toast(r.Message); UIShell.Instance.Rebuild(); },
                    "Renew", "Cancel");
            }
            // ada sağ tık: kendi personelimin seçenekleri (sözleşme yenileme — son sezonunda; kovma — draft kapandıktan sonra)
            List<(string text, Action act, string why)> StaffItems(Staff x) => new List<(string, Action, string)>
            {
                ("Renew Contract", market && StaffPool.Expiring(World, x) ? () => Renew(x) : (Action)null, !market ? "Opens when the draft is over" : StaffPool.Expiring(World, x) ? null : $"Runs until June {x.ContractUntil}"),
                ("Release from Contract", market ? () => Fire(x) : (Action)null, market ? null : "Opens when the draft is over"),
            };
            void Table(string titleText, bool coaches, List<Staff> rows, StaffTable.Sort sort)
            {
                if (rows.Count == 0) return;
                var w = Widget($"{titleText}  ·  {rows.Count}", out var body, rows.Count); w.style.marginRight = 0; w.style.minHeight = 140; body.style.flexGrow = 1;
                body.Add(StaffTable.List(rows, coaches, sort, contract: true, menu: StaffItems)); area.Add(w);
            }
            bool Show(StaffRole r) => _all || _filter == r;
            Table("COACHES", true, people.Where(x => x.IsCoach && Show(x.Role)).ToList(), _sortCoaches);
            if (Show(StaffRole.Scout)) Table("SCOUTS", false, people.Where(x => x.Role == StaffRole.Scout).ToList(), _sortScouts);
            if (people.Count == 0) area.Add(Placeholder("No staff."));
            page.Add(area);
            return page;
        }

        /// <summary>HIRE sekmesi: işe alınabilecek herkes — havuzdakiler ve yapay zekâ kulüplerinin personeli (StaffPool.Draftable; kendi personelim hariç). Üstte ad araması ve sayaç
        /// (koç n / 20 · scout n / 10 · personel bütçesinden kalan), rol filtresi; iki sıralanabilir liste (koçlar, scoutlar; CLUB sütunuyla). HIRE komutu gönderir (StaffCommand Hire):
        /// listeler yerinde yenilenir (kaydırma ve sıra korunur), alınan satırda ✓ kalır. Draft sürerken kapalıdır (personel draft'ın Staff sayfasından seçilir).</summary>
        /// <summary>BÜTÇE SATIRI (karar: kutu yok, az yer kaplasın): sayfa başlığının sağında tek satır — personele ödenen yıllık maaş (Staff Wages — GameSession.StaffWagesCommitted),
        /// personel bütçesi (Staff Budget — maaş tavanı, Club.StaffBudget) ve ADJUST BUDGET düğmesi (FINANCES › Summary'ye götürür; iki bütçenin kaydırıcısı orada — Page.BudgetSplit).</summary>
        private VisualElement StaffBudgetLine(Club club)
        {
            var line = new VisualElement(); line.AddToClassList("row"); line.AddToClassList("sb-line");
            void Pair(string title, string value)
            {
                var n = new Label(title); n.AddToClassList("sb-name"); line.Add(n);
                var v = new Label(value); v.AddToClassList("sb-value"); line.Add(v);
            }
            Pair("Staff Wages", Money.Format(Session.StaffWagesCommitted(Boot.LocalSeat)) + " p/a");
            Pair("Staff Budget", Money.Format(club.StaffBudget) + " p/a");
            var go = new Button(() => UIShell.Instance.ShowPage("finances", "Summary")) { text = "ADJUST BUDGET  ▶" };
            go.AddToClassList("setup-btn"); go.AddToClassList("compact"); go.AddToClassList("sb-btn"); line.Add(go);
            return line;
        }

        private VisualElement HireTab(Club club)
        {
            var root = new VisualElement(); root.style.flexGrow = 1; root.style.flexDirection = FlexDirection.Column; root.style.minHeight = 0;
            if (World.Draft.Active) { root.Add(Placeholder("Staff can be hired here when the draft is over.")); return root; }
            var c = GameConfig.Current;
            var tools = new VisualElement(); tools.AddToClassList("row"); tools.AddToClassList("tools"); tools.style.alignItems = Align.Center;
            var search = new TextField { value = _search, tooltip = "Filter the list by name" }; search.AddToClassList("draft-search");
            tools.Add(new Label("Name") { pickingMode = PickingMode.Ignore }); tools.Add(search);
            var info = new Label(); info.AddToClassList("muted"); info.style.marginLeft = 14; tools.Add(info);
            root.Add(tools);
            root.Add(StaffTable.Filter(_filter, _all, r => { _all = r == null; _filter = r; UIShell.Instance.Rebuild(); }));
            var host = new VisualElement(); host.style.flexGrow = 1; host.style.flexBasis = 0; host.style.flexDirection = FlexDirection.Column; host.style.minHeight = 0;
            root.Add(host);
            var lists = new List<MultiColumnListView>();
            void Info()
            {
                int nc = World.StaffOf(club).Count(x => x.IsCoach), ns = World.StaffOf(club).Count(x => !x.IsCoach);
                info.text = $"Coaches {nc} / {c.StaffCoachMax}  ·  Scouts {ns} / {c.StaffScoutMax}  ·  Staff budget left {Money.Format(StaffEffects.BudgetLeft(World, club))}";
            }
            void Hire(Staff x)
            {
                if (x.ClubId == club.Id) return;   // az önce alındı (✓)
                var r = Boot.Send(new StaffCommand { Op = StaffOp.Hire, StaffId = x.Id });
                if (!string.IsNullOrEmpty(r.Message)) UIShell.Instance.Toast(r.Message);
                if (!r.Ok) return;
                foreach (var lv in lists) lv.RefreshItems();
                Info();
            }
            bool Show(StaffRole r) => _all || _filter == r;
            void Fill()
            {
                host.Clear(); lists.Clear();
                var tokens = SuperLig.Core.Data.PlayerSearch.Tokens(_search);
                bool Match(Staff x)
                {
                    if (tokens.Length == 0) return true;
                    string n = SuperLig.Core.Data.PlayerSearch.Normalize(x.Name);
                    foreach (var t in tokens) if (n.IndexOf(t, StringComparison.Ordinal) < 0) return false;
                    return true;
                }
                var people = World.Staff.Where(x => x.ClubId != club.Id && Show(x.Role) && StaffPool.Draftable(World, x) && Match(x)).ToList();
                void Table(string titleText, bool coaches, List<Staff> rows, StaffTable.Sort sort, float grow)
                {
                    if (rows.Count == 0) return;
                    var w = Widget($"{titleText}  ·  {rows.Count:N0}", out var wb, grow); w.style.minHeight = 180; w.style.marginRight = 0; wb.style.flexGrow = 1;
                    var lv = StaffTable.List(rows, coaches, sort, x => x.ClubId == club.Id, Hire, true, club: true);
                    lists.Add(lv); wb.Add(lv); host.Add(w);
                }
                Table("COACHES", true, people.Where(x => x.IsCoach).ToList(), _sortHireCoaches, 2f);
                Table("SCOUTS", false, people.Where(x => !x.IsCoach).ToList(), _sortHireScouts, 1f);
                if (people.Count == 0) host.Add(Placeholder("Nobody matches."));
                Info();
            }
            search.RegisterValueChangedCallback(e => { _search = e.newValue; Fill(); });
            Fill();
            return root;
        }
    }
}
