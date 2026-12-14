using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using UnityEngine.UIElements;
using Position = SuperLig.Core.Model.Position;   // UIElements.Position ile çakışmayı önler

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Squad: Overview · Registration · All Players (bkz. Şema 4). Overview, FM'in kadro ekranının birebir düzenidir:
    /// PKD · INF · NAME · POSITION · CA · PA · CON · SHP · MORALE · PLAYING TIME HAPPINESS (yalnız kendi kadromda) · LAST 5 GAMES · AV 5 (son 5 maç ort.) · APPS · GLS · AST · AV RAT.
    /// OVR ve EA'nın 6 özeti gösterilmez; CA/PA yıldızı OVR/potansiyelden türetilir (StarRating).
    /// Ham nitelikler burada değil, oyuncu sayfasında (satıra tıkla). Yalnızca KENDİ kulübümüz gösterilir (karar 2026-09-12);
    /// diğer kulüplerin kadrosu puan tablosunda takıma tıklayınca açılır (ClubSquadPage, bu sınıftan türer).
    /// </summary>
    public class SquadPage : Page
    {
        public override string Id => "squad";
        public override string Title => "Squad";
        public override string Icon => "👕";
        public override IReadOnlyList<string> Tabs => new[] { "Overview", "Squad Planner", "Registration", "All Players", "U21", "Set Pieces", "Kits" };

        /// <summary>Gösterilen kulüp (menü sayfasında kendi kulübümüz).</summary>
        protected virtual Club TargetClub => MyClub;
        /// <summary>Kendi kulübümüz mü (Quick Pick vb. yalnızca kendi kulübümüzde).</summary>
        protected virtual bool IsMine => true;
        /// <summary>Sütun sıralaması (başlığa tık; yeniden çizimde korunur). PKD sütunu her iki yönde de yer sırasını (diziliş düzenini) verir.</summary>
        private readonly PlayerCols.SortState _sort = new PlayerCols.SortState();
        /// <summary>FILTER penceresi (PlayerFilter): Overview / Registration / All Players / U21 tablolarını süzer; sekme ve yeniden çizimde korunur.</summary>
        private readonly PlayerFilter _filter = new PlayerFilter();

        /// <summary>Kadro listelerinin sıralama anahtarları: ortak anahtarlar (ad, mevki, yaş, CA, PA, değer, uyruk…) + PKD (yer sırası), INF, CON, SHP, MOR, mutluluk, son 5, APPS, GLS, AST, AV RAT, boy, kilo, ayak.</summary>
        internal Dictionary<string, Func<Player, IComparable>> SquadKeys(Lineup lu)
        {
            var k = PlayerCols.DefaultKeys();
            k["pkd"] = p => _sort.Descending ? -SlotOrder(lu, p) : SlotOrder(lu, p);   // iki yönde de diziliş düzeni
            k["inf"] = p => InfKey(p);   // kartlar sıradaki resmî maçın grubunda, kayıt sıradaki maçın yarışmasında
            k["con"] = p => p.Condition; k["shp"] = p => p.Sharpness; k["mor"] = p => p.MoralePts; k["hap"] = p => (int)p.PlayingTimeHappiness;
            k["l5"] = p => p.AvgRatingLast(5); k["l5av"] = p => p.AvgRatingLast(5); k["apps"] = p => p.Apps; k["gls"] = p => p.Goals; k["ast"] = p => p.Assists; k["avr"] = p => p.AvgRating;
            k["h"] = p => p.HeightCm; k["foot"] = p => (int)p.PreferredFoot;
            return k;
        }

        public override VisualElement Build(string tab)
        {
            var club = TargetClub;
            _benchLim = Session.BenchLimit(club.Id);   // PKD: sıradaki maçın yedekleri (yurt içi 9)
            var root = new VisualElement(); root.AddToClassList("page");
            bool fixtures = tab == "Fixtures";   // başka kulübün fikstürü (ClubSquadPage): başlık aynı, FILTER yok
            root.Add(HeaderRow(club, !fixtures && tab != "Kits" && tab != "Set Pieces" && tab != "Tactics"));
            if (fixtures) { SchedulePage.FillFixtures(root, World, club); return root; }
            if (tab == "Kits") { root.Add(IsMine ? KitsTab(club) : Placeholder("No kits for other clubs.")); return root; }
            if (tab == "Set Pieces") { root.Add(IsMine ? SetPiecesTab(club) : Placeholder("No set pieces for other clubs.")); return root; }
            if (tab == "Tactics" && !IsMine) { root.Add(LastMatchTab(club)); return root; }   // başka kulüp: son maçın dizilişi ve kadro listesi

            // U21 sekmesi: altyapı kadrosu (A takımından ayrı liste; draft kapanışında kurulur)
            if (tab == "U21")
            {
                var youth = _filter.Apply(World.YouthOf(club).OrderBy(p => p.Position).ThenByDescending(p => p.Ovr).ThenBy(p => p.Name));
                if (youth.Count == 0 && _filter.Active) root.Add(Placeholder("No U21 player matches the filter."));
                else if (youth.Count == 0) root.Add(Placeholder(IsMine ? "The U21 academy is formed when the draft closes — 25 youngsters across every position, their level set by your U21 budget share." : "No U21 squad."));
                else
                {
                    var note = Muted($"{youth.Count} players aged {youth.Min(p => p.Age)}–{youth.Max(p => p.Age)} · trained by the club, not part of the first-team squad or wage bill");
                    note.style.marginBottom = 6; root.Add(note);
                    root.Add(AllPlayersTable(youth));   // A takımına alma: sağ tık menüsü (PlayerMenu — Promote to First Team) ve oyuncu sayfası; satırda düğme yok
                }
                return root;
            }

            var players = World.PlayersOf(club).ToList();
            if (players.Count == 0)
            {
                root.Add(Placeholder(IsMine ? "Squad is empty — the initial draft has not been held yet." : "No players."));
                return root;
            }

            // Yapay zekâ kulübünün kadro seçimi yoksa yalnız görüntü için otomatik seç (özete girmez). İnsan kulübünün kurulmamış taktiği ("+") burada kurulmaz — Tactics sayfasında diziliş seçilince kurulur.
            if (club.Lineup == null && players.Count >= 11 && !club.IsHuman) club.Lineup = Lineup.AutoPick(World, club);

            var rows = _filter.Apply(players.OrderBy(p => SlotOrder(club.Lineup, p)).ThenByDescending(p => p.Ovr).ThenBy(p => p.Name));   // FILTER penceresi süzer (Squad Planner süzülmez: plan bütün kadroyu okur)
            if (rows.Count == 0 && tab != "Squad Planner") { root.Add(Placeholder("No player matches the filter.")); return root; }
            switch (tab)
            {
                case "All Players": root.Add(AllPlayersTable(rows, club.Lineup, IsMine ? SquadMoveCol(rows) : null)); break;
                case "Squad Planner": root.Add(PlannerTab(players)); break;
                case "Registration": root.Add(IsMine ? RegistrationTab(club, rows) : Placeholder("No registration for other clubs.")); break;   // FILTER penceresi burada da süzer
                default: root.Add(SelectionInfoTable(rows, club.Lineup)); break;
            }
            return root;
        }

        // ---- Set Pieces: duran top vurucuları ----
        /// <summary>Üç liste ve pencere başlıkları.</summary>
        private static readonly (SetPieceKind kind, string title)[] SetPieceLists =
        {
            (SetPieceKind.Penalty, "PENALTIES"), (SetPieceKind.FreeKick, "FREE KICKS"), (SetPieceKind.Corner, "CORNERS"),
        };
        /// <summary>Pencere eni (px): sıra numarası, ad, mevki ve düğme payı + nitelik sütunu başına pay — üç nitelikli liste 458, dört nitelikli 494 (nitelik sütunu USS .setp-attr ile aynı en).</summary>
        private const float SetPieceBaseW = 350f, SetPieceAttrW = 36f;
        /// <summary>Kadro listesinin sıralaması, liste başına (dizin = SetPieceKind; sekme ve yeniden çizimde korunur): col −1 kaleciden forvete, sonra ad · 0 ad · 1 mevki · 2 + i i'inci nitelik.</summary>
        private readonly (int col, bool desc)[] _spSort = { (-1, false), (-1, false), (-1, false) };

        /// <summary>Squad › Set Pieces: yan yana PENALTIES · FREE KICKS · CORNERS pencereleri (sayfa boyunca). Her pencerede üstte VURUCU SIRASI — 1–SetPieceListMax sıra (sıra numarası, ad — tıklanır, mevki,
        /// o vuruşun nitelikleri, ▲ ▼ ×), boş sıra "—"; altında KADRO LİSTESİ — listede olmayan bütün A takımı oyuncuları aynı sütunlarla, sağda "+" (sıranın sonuna ekler; sıra doluyken kapalı), kendi içinde kayar.
        /// Nitelikler o vuruşa girenlerdir (MatchRatings.SetPieceAttrs — penaltıda Pen · Com · Fin, frikikte FK · LSh · Com, kornerde Cor · Cro · Vis; 1–20, oyunun nitelik renkleriyle: AttrColor).
        /// Sütun başlığına tıklayınca kadro listesi o sütuna göre sıralanır (nitelik en yüksekten, ad ve mevki baştan; ikinci tık tersine; sıralı başlık turuncu) — başlangıçta kaleciden forvete, sonra ad.
        /// Motorun bileşik vurucu puanı hiçbir yerde gösterilmez (karar: kimin iyi vurduğunu menajer niteliklerden kendisi çıkarır). Her değişiklik sıranın yeni hâlini gönderir (SetPieceCommand — ağda taşınır,
        /// kayda girer). Maçta sıradaki sahadaki ilk oyuncu vurur; sıra boşsa ya da sıradan sahada kimse yoksa motor seçer. Kadrodan ayrılan oyuncu görünmez. Açıklama metni yoktur.</summary>
        private VisualElement SetPiecesTab(Club club)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.style.flexGrow = 1; row.style.alignItems = Align.Stretch;
            var squad = World.PlayersOf(club).ToList();
            if (squad.Count == 0) { row.Add(Placeholder("Squad is empty — the initial draft has not been held yet.")); return row; }
            var inSquad = new HashSet<int>(squad.Select(p => p.Id));
            int max = Math.Max(1, GameConfig.Current.SetPieceListMax);
            foreach (var (kind, title) in SetPieceLists)
            {
                var attrs = SuperLig.Core.Sim.Matches.MatchRatings.SetPieceAttrs(kind);   // bu vuruşa giren nitelikler (sütunlar)
                var w = Widget(title, out var body, 0f); w.AddToClassList("setp-widget"); w.style.width = SetPieceBaseW + SetPieceAttrW * attrs.Length; body.style.flexGrow = 1;
                var ids = club.SetPieceTakers[(int)kind].Where(id => inSquad.Contains(id)).ToList();   // kadrodan ayrılan görünmez
                var k = kind; int ki = (int)kind; var sort = _spSort[ki];
                void Send(List<int> list)
                {
                    var r = Boot.Send(new SetPieceCommand { Kind = k, PlayerIds = list.ToArray() });
                    if (!r.Ok) UIShell.Instance.Toast(r.Message);
                    UIShell.Instance.Rebuild();
                }
                // ad (tıklanır → oyuncu sayfası), mevki ve bu vuruşun nitelikleri (1–20, oyunun nitelik renkleri)
                void PlayerCells(VisualElement line, Player p)
                {
                    PlayerMenu.AttachArea(line, p);   // satırın her yerinde sağ tık: oyuncu menüsü
                    var nm = SpCell(p.Name, "setp-name"); nm.pickingMode = PickingMode.Position; nm.RegisterCallback<ClickEvent>(_ => OpenPlayer(p)); line.Add(nm);
                    line.Add(SpCell(PositionFormat.Fm(p.Position, Array.Empty<Position>()), "setp-pos"));
                    foreach (var a in attrs) { int v = p.Attributes.Fm(a); var c = SpCell(v.ToString(), "setp-attr"); c.style.color = AttrNumColor(v); Hover(c, AttrInfo.Name(a)); line.Add(c); }
                }
                // başlık: tıklanan sütuna göre alttaki kadro listesi sıralanır (aynı sütuna ikinci tık tersine); sıralı sütun turuncu
                Label HeadCell(string text, string cls, int col, bool descFirst, string tip)
                {
                    var l = SpCell(text, cls); l.pickingMode = PickingMode.Position; if (tip != null) Hover(l, tip); if (sort.col == col) l.AddToClassList("sorted");
                    l.RegisterCallback<ClickEvent>(_ => { _spSort[ki] = sort.col == col ? (col, !sort.desc) : (col, descFirst); UIShell.Instance.Rebuild(); });
                    return l;
                }
                var top = new VisualElement(); top.AddToClassList("setp-top");
                var head = new VisualElement(); head.AddToClassList("setp-row"); head.AddToClassList("setp-head");
                head.Add(SpCell("", "setp-num")); head.Add(HeadCell("PLAYER", "setp-name", 0, false, null)); head.Add(HeadCell("POS", "setp-pos", 1, false, null));
                for (int i = 0; i < attrs.Length; i++) head.Add(HeadCell(AttrInfo.Code(attrs[i]), "setp-attr", 2 + i, true, AttrInfo.Name(attrs[i])));
                head.Add(SpCell("", "setp-btns"));
                top.Add(head);
                // VURUCU SIRASI
                for (int i = 0; i < max; i++)
                {
                    var line = new VisualElement(); line.AddToClassList("setp-row");
                    line.Add(SpCell((i + 1).ToString(), "setp-num"));
                    if (i >= ids.Count) { line.AddToClassList("empty"); line.Add(SpCell("—", "setp-name")); top.Add(line); continue; }
                    var p = World.GetPlayer(ids[i]); int at = i;
                    PlayerCells(line, p);
                    var btns = new VisualElement(); btns.AddToClassList("setp-btns");
                    var up = new Button(() => { var l = new List<int>(ids); (l[at - 1], l[at]) = (l[at], l[at - 1]); Send(l); }) { text = "▲", tooltip = "Move up" }; up.AddToClassList("setp-btn"); up.SetEnabled(at > 0); btns.Add(up);
                    var dn = new Button(() => { var l = new List<int>(ids); (l[at + 1], l[at]) = (l[at], l[at + 1]); Send(l); }) { text = "▼", tooltip = "Move down" }; dn.AddToClassList("setp-btn"); dn.SetEnabled(at < ids.Count - 1); btns.Add(dn);
                    var rm = new Button(() => { var l = new List<int>(ids); l.RemoveAt(at); Send(l); }) { text = "×", tooltip = "Remove" }; rm.AddToClassList("setp-btn"); rm.AddToClassList("remove"); btns.Add(rm);
                    line.Add(btns);
                    top.Add(line);
                }
                body.Add(top);
                // KADRO LİSTESİ: sırada olmayan A takımı oyuncuları; "+" sıranın sonuna ekler
                var free = squad.Where(p => !ids.Contains(p.Id));
                IEnumerable<Player> ordered;
                if (sort.col == 0) ordered = sort.desc ? free.OrderByDescending(p => p.Name) : free.OrderBy(p => p.Name);
                else if (sort.col == 1) ordered = (sort.desc ? free.OrderByDescending(p => p.Position) : free.OrderBy(p => p.Position)).ThenBy(p => p.Name);
                else if (sort.col >= 2 && sort.col - 2 < attrs.Length)
                {
                    var sa = attrs[sort.col - 2];
                    ordered = (sort.desc ? free.OrderByDescending(p => p.Attributes.Fm(sa)) : free.OrderBy(p => p.Attributes.Fm(sa))).ThenBy(p => p.Position).ThenBy(p => p.Name);
                }
                else ordered = free.OrderBy(p => p.Position).ThenBy(p => p.Name);
                var sv = new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden, verticalScrollerVisibility = ScrollerVisibility.AlwaysVisible };   // çubuk yeri hep ayrılı: sütunlar üstteki sırayla hizalı (.setp-top)
                sv.AddToClassList("setp-list");
                bool room = ids.Count < max;
                foreach (var p in ordered)
                {
                    var pp = p;
                    var line = new VisualElement(); line.AddToClassList("setp-row");
                    line.Add(SpCell("", "setp-num"));
                    PlayerCells(line, pp);
                    var btns = new VisualElement(); btns.AddToClassList("setp-btns");
                    var add = new Button(() => Send(new List<int>(ids) { pp.Id })) { text = "+", tooltip = "Add to the list" }; add.AddToClassList("setp-btn"); add.AddToClassList("add"); add.SetEnabled(room); btns.Add(add);
                    line.Add(btns);
                    sv.Add(line);
                }
                body.Add(sv);
                row.Add(w);
            }
            return row;
        }

        private static Label SpCell(string text, string cls) { var l = new Label(text) { pickingMode = PickingMode.Ignore }; l.AddToClassList(cls); return l; }
        /// <summary>Üstüne gelince etiket (UIShell.ShowHover — çalışma zamanında ipucu balonu çıkmaz): Set Pieces'ta nitelik kodunun (başlık ve değer hücresi) tam adı.</summary>
        private static void Hover(Label l, string text)
        {
            l.pickingMode = PickingMode.Position;
            l.RegisterCallback<MouseEnterEvent>(_ => UIShell.Instance?.ShowHover(l, text));
            l.RegisterCallback<MouseLeaveEvent>(_ => UIShell.Instance?.HideHover());
        }

        // ---- Kits: forma deseni (iç saha / deplasman) ----
        /// <summary>Squad › Kits: HOME KIT ve AWAY KIT pencereleri; ikisinde de aynı dört seçenek (PLAIN 1 · PLAIN 2 · STRIPES · HALVES — Kits.Options; renkler seçenekle gelir, Kits.Colours).
        /// Tıklanan seçilir (KitCommand — ağda taşınır, kayda girer), seçili kart turuncu çerçeveli. Görseller StreamingAssets/Kits; yoksa tek satır uyarı.</summary>
        private VisualElement KitsTab(Club club)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.FlexStart;
            if (!Kits.Available) { row.Add(Placeholder($"Kit images not found (StreamingAssets/{Kits.Folder}/kit_base.png).")); return row; }
            foreach (bool away in new[] { false, true })
            {
                var w = Widget(away ? "AWAY KIT" : "HOME KIT", out var body, 0f); w.style.flexShrink = 0; w.style.marginRight = away ? 0 : 12;
                var cards = new VisualElement(); cards.AddToClassList("row");
                var cur = away ? club.AwayKit : club.HomeKit;
                foreach (var st in Kits.Options)   // iç saha ve deplasmanda aynı dört seçenek; renkler seçenekle gelir
                {
                    var card = new VisualElement(); card.AddToClassList("kit-card"); if (st == cur) card.AddToClassList("selected");
                    var (main, pattern) = Kits.Colours(club, st);
                    var img = Kits.Image(Kits.Texture(st, main, pattern), 150); img.AddToClassList("kit-img"); card.Add(img);
                    var lbl = new Label(Kits.Label(st)) { pickingMode = PickingMode.Ignore }; lbl.AddToClassList("kit-label"); card.Add(lbl);
                    var style = st; bool aw = away;
                    card.RegisterCallback<ClickEvent>(_ =>
                    {
                        var r = Boot.Send(new KitCommand { Away = aw, Style = style });
                        if (!r.Ok) UIShell.Instance.Toast(r.Message);
                        UIShell.Instance.Rebuild();
                    });
                    cards.Add(card);
                }
                body.Add(cards); row.Add(w);
            }
            return row;
        }

        // ---- Registration: kadro kayıt listeleri (Sim.Registration) ----
        /// <summary>Seçili liste (0 lig / 1 kupa / 2 Avrupa); sekme ve yeniden çizimde korunur.</summary>
        private int _regList;
        /// <summary>Liste başına TASLAK (karar: tıklamalar anında işlenmez — DraftPage / StaffDraftPage gibi sayfada birikir, SUBMIT bütün listeyi tek komutla gönderir). Yalnız değişiklik varken tutulur; yoksa kulübün gerçek listesi gösterilir.</summary>
        private readonly Dictionary<int, HashSet<int>> _regDraft = new Dictionary<int, HashSet<int>>();

        /// <summary>Squad › Registration: üstte liste seçici (kulübün yarışmaları: PREMIER LEAGUE · FA CUP · EUROPA LEAGUE; seçili turuncu), yanında durum ("22 of 25 · deadline 15 August"; taslakta değişiklik varsa
        /// turuncu "not submitted"), sağda AUTO-FILL (taslağı en iyilerle doldurur), DISCARD (taslağı atar) ve SUBMIT (RegistrationCommand.Ids: 20–25 A takımı oyuncusu; gelen kutusuna onay düşer). Altında A takımı
        /// tablosu: REGISTER / REMOVE düğmesi taslağı değiştirir (düzenlenemezken düğme yok), INF, NAME, POSITION, AGE, CA, PA, VALUE, STATUS (taslağa göre: kayıtlı · muaf · kayıtsız; gönderilmemiş fark ✱ ile).
        /// Satırlar sıralanır. Açıklama metni yoktur; kural ipucundadır.</summary>
        private VisualElement RegistrationTab(Club club, List<Player> players)
        {
            var box = new VisualElement(); box.style.flexGrow = 1;
            var lists = Registration.All.Where(l => Registration.Applies(World, club, l)).ToList();
            if (lists.Count == 0) { box.Add(Placeholder("No competition needs a registered squad yet.")); return box; }
            if (!lists.Contains((RegList)_regList)) _regList = (int)lists[0];
            var l = (RegList)_regList; int seat = Boot.LocalSeat;
            bool editable = Session.RegistrationEditable(seat, l);
            bool closeAsk = Session.RegistrationClosePending(seat, l);   // pencere kapandı: son liste bugün gönderilir — değişiklik olmasa da SUBMIT açık
            var deadline = Registration.Deadline(World, club, l); var tw = World.Calendar.TransferWindow(World.Calendar.Today);
            var actual = club.Registered[(int)l];
            if (!editable) _regDraft.Remove((int)l);   // kilitlendiyse taslak düşer
            bool dirty = _regDraft.TryGetValue((int)l, out var draft) && !draft.SetEquals(actual);
            if (!dirty) { _regDraft.Remove((int)l); draft = actual; }
            var set = draft;   // ekran taslağı gösterir
            int n = set.Count(id => club.PlayerIds.Contains(id));

            var bar = new VisualElement(); bar.AddToClassList("row"); bar.AddToClassList("tools"); bar.style.alignItems = Align.Center;
            foreach (var x in lists)
            {
                var xx = x; var b = new Button(() => { _regList = (int)xx; UIShell.Instance.Rebuild(); }) { text = Registration.Name(World, club, x).ToUpperInvariant() };
                b.AddToClassList("tool-btn"); b.EnableInClassList("active", x == l); if (x == lists[0]) b.style.marginLeft = 0; bar.Add(b);
            }
            string state = closeAsk || deadline.HasValue && World.Calendar.Today.Date == deadline.Value.Date ? "due today"
                : deadline.HasValue && World.Calendar.Today.Date < deadline.Value.Date ? $"deadline {deadline.Value.ToString("d MMMM", Ui)}"
                : editable ? (tw.open && tw.closes.HasValue ? $"open until {tw.closes.Value.ToString("d MMMM", Ui)}" : "open")
                : tw.opens.HasValue ? $"locked — opens with the transfer window on {tw.opens.Value.ToString("d MMMM", Ui)}" : "locked";
            var st = new Label($"{n} of {Registration.Max}  ·  {state}"); st.AddToClassList("hdr-strong"); st.style.marginLeft = 16;
            st.style.color = n < Registration.Min ? AttrLow : AttrHigh;
            st.tooltip = $"{Registration.Min}–{Registration.Max} first-team players; players aged {GameConfig.Current.U21MaxAge} or under play without a place on the list";
            bar.Add(st);
            if (dirty)
            {   // gönderilmemiş taslak: kaç oyuncu eklendi / çıkarıldı
                int added = set.Count(id => !actual.Contains(id)), removed = actual.Count(id => !set.Contains(id));
                var pend = new Label($"not submitted  ·  {(added > 0 ? $"+{added}" : "")}{(added > 0 && removed > 0 ? " " : "")}{(removed > 0 ? $"−{removed}" : "")}"); pend.AddToClassList("hdr-strong"); pend.style.marginLeft = 16; pend.style.color = Accent; bar.Add(pend);
            }
            var sp = new VisualElement(); sp.AddToClassList("grow"); bar.Add(sp);
            if (editable)
            {
                var auto = new Button(() => { _regDraft[(int)l] = new HashSet<int>(Registration.AutoFillIds(World, club)); UIShell.Instance.Rebuild(); }) { text = "AUTO-FILL", tooltip = "Fill the draft with the best players (older players first, then under-21s) up to the limit — nothing is sent until you SUBMIT" };
                auto.AddToClassList("tool-btn"); bar.Add(auto);
                if (dirty)
                {
                    var discard = new Button(() => { _regDraft.Remove((int)l); UIShell.Instance.Rebuild(); }) { text = "DISCARD", tooltip = "Drop the changes and show the submitted list" };
                    discard.AddToClassList("tool-btn"); bar.Add(discard);
                }
                var submit = new Button(() =>
                {
                    var ids = set.Where(id => club.PlayerIds.Contains(id)).ToArray();
                    var r = Boot.Send(new RegistrationCommand { List = (int)l, Ids = ids });
                    UIShell.Instance.Toast(r.Message);
                    if (r.Ok) { _regDraft.Remove((int)l); UIShell.Instance.Rebuild(); UIShell.Instance.RefreshTopbarPublic(); }
                }) { text = "SUBMIT  ▶", tooltip = n < Registration.Min ? $"At least {Registration.Min} first-team players" : n > Registration.Max ? $"At most {Registration.Max} players" : $"Send the {Registration.Name(World, club, l)} list ({n} players)" };
                submit.AddToClassList("tool-btn"); submit.AddToClassList("active"); submit.SetEnabled((dirty || closeAsk) && n >= Registration.Min && n <= Registration.Max); bar.Add(submit);
            }
            box.Add(bar);

            string Status(Player p) => (set.Contains(p.Id) ? "Registered" : Registration.Exempt(p) ? "Exempt (U21)" : "Not registered") + (set.Contains(p.Id) != actual.Contains(p.Id) ? " ✱" : "");
            var rows = players.OrderBy(p => set.Contains(p.Id) ? 0 : Registration.Exempt(p) ? 2 : 1).ThenByDescending(p => p.Ovr).ThenBy(p => p.Name).ToList();
            var keys = SquadKeys(club.Lineup); keys["reg"] = p => set.Contains(p.Id) ? 0 : Registration.Exempt(p) ? 2 : 1; PlayerCols.Apply(rows, keys, _sort);
            var cols = new Columns();
            if (editable) cols.Add(RegisterCol(rows, l, set));
            cols.Add(InfCol(rows));
            cols.Add(TextCol(rows, "name", "NAME", 210, p => p.Name));
            cols.Add(TextCol(rows, "pos", "POSITION", 130, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(AgeCol(rows, 50));
            cols.Add(PlayerCols.Ca(rows));
            cols.Add(PlayerCols.Pa(rows));
            cols.Add(PlayerCols.ValueCol(rows));
            cols.Add(TextCol(rows, "reg", "STATUS", 130, Status, p => set.Contains(p.Id) ? "attr-hi" : Registration.Exempt(p) ? "dim" : "attr-lo"));
            var lv = MakeList(rows, cols);
            PlayerCols.EnableSorting(lv, rows, keys, _sort);
            box.Add(lv);
            return box;
        }

        /// <summary>REGISTER / REMOVE sütunu: taslağı değiştirir (komut gitmez; SUBMIT gönderir); muaf oyuncuda düğme listede değilse de görünür (yer tutarak yazılabilir).</summary>
        private Column RegisterCol(List<Player> rows, RegList l, HashSet<int> set)
        {
            var c = new Column { name = "regbtn", title = "", width = 96, resizable = false, sortable = false }; LeftHeader(c);
            c.makeCell = () =>
            {
                var b = new Button(); b.AddToClassList("draft-btn");
                b.clicked += () =>
                {
                    if (b.userData is Player p)
                    {
                        if (!_regDraft.TryGetValue((int)l, out var d) || !ReferenceEquals(d, set)) { d = new HashSet<int>(set); _regDraft[(int)l] = d; }   // ilk dokunuşta gerçek listenin kopyası
                        if (!d.Remove(p.Id)) d.Add(p.Id);
                        UIShell.Instance.Rebuild();
                    }
                };
                return b;
            };
            c.bindCell = (e, i) =>
            {
                var p = rows[i]; var b = (Button)e; b.userData = p;
                bool on = set.Contains(p.Id);
                b.text = on ? "− REMOVE" : "+ REGISTER"; b.EnableInClassList("remove", on);
                b.SetEnabled(on || set.Count < Registration.Max);
            };
            return c;
        }

        // ---- Üst şerit: kendi kulübümüzde PLAYERS + bilgi + Quick Pick/Filter; başka kulüpte geri + kulüp adı ----
        private VisualElement HeaderRow(Club club, bool tools = true)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("tools");
            string info = $"{club.PlayerIds.Count} players" + (club.YouthPlayerIds.Count > 0 ? $" + {club.YouthPlayerIds.Count} U21" : "") + $" · {club.Country} · {club.LeagueName}" +
                          (club.IsHuman && club.PlayerIds.Count == 0 ? " · squad filled by the draft" : "");   // karar: yapay zekâ kulübünün güç grubu (Tier) yazmaz
            if (IsMine)
            {
                var title = new Label("PLAYERS"); title.AddToClassList("page-title"); title.style.marginBottom = 0; title.style.alignSelf = Align.Center; title.style.marginRight = 14;
                row.Add(title);
                var l = Muted(info); l.style.alignSelf = Align.Center; row.Add(l);
            }
            else
            {
                var back = new Button(() => UIShell.Instance.Back()) { text = "‹", tooltip = "Back" }; back.AddToClassList("back-btn");
                row.Add(back);
                var badge = ClubLogos.Badge(club, 90, 24); badge.style.marginRight = 16; badge.style.alignSelf = Align.Center; row.Add(badge);
                var titles = new VisualElement();
                var name = new Label(club.Name); name.AddToClassList("player-name"); titles.Add(name);
                var sub = new Label(info + (club.IsHuman && !string.IsNullOrEmpty(club.ManagerName) ? $" · Manager: {club.ManagerName}" : "")); sub.AddToClassList("player-sub"); titles.Add(sub);
                row.Add(titles);
            }

            var spacer = new VisualElement(); spacer.AddToClassList("grow"); row.Add(spacer);
            if (IsMine)
            {
                var quick = new Button(() => { Boot.Send(new LineupCommand { Op = LineupOp.AutoPick }); UIShell.Instance.Rebuild(); }) { text = "Quick Pick", tooltip = "Strongest eleven for the current formation (the Squad Planner's Best XI solver; fit players only, tired players are marked down) + 9 substitutes by ability" };
                quick.AddToClassList("tool-btn");
                quick.SetEnabled(club.PlayerIds.Count >= 11);
                row.Add(quick);
            }
            if (tools) row.Add(_filter.MakeButton(() => UIShell.Instance.Rebuild()));   // FILTER penceresi (Fixtures sekmesinde yok: oyuncu listesi değil)
            return row;
        }

        /// <summary>Sıralama anahtarı: ilk 11 şablon sırasıyla, sonra sıradaki maçın yedekleri (yurt içi S1…S9, Avrupa S1…S12), sonra kadro dışı (sınırı aşan yedek yeri de).</summary>
        private int SlotOrder(Lineup lu, Player p)
        {
            if (lu == null) return 999;
            return Lineup.Order(MatchSlot(lu, p.Id, _benchLim));   // kaleci, defans, DM, orta, AM, forvet; yedekler; kadro dışı
        }

        /// <summary>Gösterilen kulübün sıradaki maçının yedek sınırı (GameSession.BenchLimit: yurt içi 9, Avrupa 12) — Build'de yazılır.</summary>
        private int _benchLim = Lineup.BenchSize;

        /// <summary>Oyuncunun SIRADAKİ MAÇIN kağıdındaki yeri: sınırı aşan yedek yeri (yurt içi maçta S10–S12) "-" sayılır — o maçın kadrosunda değildir (Lineup.ForCompetition), kadro tablosunda yedek görünmesin.
        /// Oyuncu kayıtta o yerde kalır; Avrupa maçı sıradaki olunca yeniden yedek görünür.</summary>
        internal static string MatchSlot(Lineup lu, int playerId, int benchLimit)
        {
            var s = lu?.SlotOf(playerId) ?? "-";
            return Lineup.IsBenchCode(s) && int.TryParse(s.Substring(1), out int n) && n > benchLimit ? "-" : s;
        }

        // ---- Başka kulüp › Tactics: son maçın dizilişi ----
        /// <summary>Kulübün maç özeti olan son oynanmış maçı (her yarışma, hazırlık dâhil; özette o kulübün ilk 11'i var); yoksa null.</summary>
        internal static Match LastMatchOf(World w, Club c)
        {
            if (w == null || c == null) return null;
            Match best = null;
            foreach (var m in w.MatchesOf(c.Id))
            {
                if (!m.Played || m.Summary == null || best != null && m.Date <= best.Date) continue;
                if (!League.Shown(m, w.Calendar.Today)) continue;   // arka plan liginde yayımlanmamış maç (hafta içinde oynanmış): ekranda oynanmamış görünür — dizilişi de gösterilmez
                int side = m.HomeClubId == c.Id ? 0 : 1;
                if (m.Summary.Players.Any(x => x.Team == side && x.Started)) best = m;
            }
            return best;
        }

        /// <summary>Başka kulübün TACTICS sekmesi: solda kulübün SON MAÇINDAKİ dizilişi — başlıkta diziliş adı ("4-2-3-1") ve maç (rakip, iç saha / deplasman, skor, gün, yarışma), altında saha (maç ekranının
        /// diziliş paneli gibi: ilk 11 yerlerinde, kartta forma numarası · yer kodu ve ad; tıklayınca oyuncu sayfası); sağda kadro listesi (PKD — o maçtaki yer: ilk 11 yer kodu, oyuna girenler S1…, öbürleri – ·
        /// INF · NAME · POSITION · AGE · CA · PA; başlığa tıklayınca sıralanır). Başka taktik bilgisi yoktur (stil, mentalite, talimat gösterilmez). Kaynak maçın özeti (Match.Summary — oynayanlar ve yerleri).</summary>
        private VisualElement LastMatchTab(Club club)
        {
            var m = LastMatchOf(World, club);
            if (m == null) return Placeholder("No match played yet.");
            int side = m.HomeClubId == club.Id ? 0 : 1;
            var lu = new Lineup();
            foreach (var x in m.Summary.Players) if (x.Team == side && !string.IsNullOrEmpty(x.Slot)) lu.Slots[x.PlayerId] = x.Slot;
            var opp = World.GetClub(side == 0 ? m.AwayClubId : m.HomeClubId);
            int gf = side == 0 ? m.HomeGoals : m.AwayGoals, ga = side == 0 ? m.AwayGoals : m.HomeGoals;

            var row = new VisualElement(); row.AddToClassList("row"); row.style.flexGrow = 1; row.style.minHeight = 0; row.style.alignItems = Align.Stretch;
            var w = Widget("LAST MATCH", out var body, 0f); w.AddToClassList("ct-last"); w.style.flexShrink = 0;
            var form = new Label(lu.FormationName); form.AddToClassList("ct-formation"); body.Add(form);
            var info = new Label($"v {opp?.DisplayName ?? "?"} ({(side == 0 ? "H" : "A")}) · {gf}–{ga} · {m.Date.ToString("d MMMM yyyy", Ui)} · {GameSession.CompetitionLabel(m.Competition)}"); info.AddToClassList("ct-match"); body.Add(CompLogos.Prefix(m.Competition, info, 16));   // başta maçın yarışmasının logosu
            body.Add(LastMatchPitch(lu));
            row.Add(w);

            var rows = World.PlayersOf(club).ToList();
            var keys = SquadKeys(lu); rows = rows.OrderBy(p => SlotOrder(lu, p)).ThenByDescending(p => p.Ovr).ThenBy(p => p.Name).ToList(); PlayerCols.Apply(rows, keys, _sort);
            var cols = new Columns();
            cols.Add(SlotCol(rows, lu, 99));   // o maçta oyuna girenler S1… (özette yedek kodu)
            cols.Add(InfCol(rows));
            cols.Add(TextCol(rows, "name", "NAME", 190, p => p.Name));
            cols.Add(TextCol(rows, "pos", "POSITION", 120, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(AgeCol(rows, 50));
            cols.Add(PlayerCols.Ca(rows));
            cols.Add(PlayerCols.Pa(rows));
            var lv = MakeList(rows, cols); PlayerCols.EnableSorting(lv, rows, keys, _sort);
            var right = new VisualElement(); right.AddToClassList("ct-list"); right.Add(lv);
            row.Add(right);
            return row;
        }

        /// <summary>Son maçın sahası (maç ekranının diziliş paneliyle aynı kartlar ve yerleşim — MatchPage.CardPositions / ColX / RowY): ilk 11, kartta forma numarası · yer kodu ve kısaltılmış ad.</summary>
        private VisualElement LastMatchPitch(Lineup lu)
        {
            var pitch = new VisualElement(); pitch.AddToClassList("mp-form-pitch"); pitch.AddToClassList("ct-pitch");
            foreach (var cls in new[] { "mp-form-half", "mp-form-circle", "mp-form-box-top", "mp-form-box-bottom" }) { var l = new VisualElement { pickingMode = PickingMode.Ignore }; l.AddToClassList(cls); pitch.Add(l); }
            var codes = lu.Slots.Where(kv => Lineup.IsPitchCode(kv.Value)).ToList();
            var xs = MatchPage.CardPositions(codes.Select(kv => kv.Value));
            foreach (var kv in codes)
            {
                var p = World.GetPlayer(kv.Key); var slot = Lineup.Slot(kv.Value); if (p == null || slot == null) continue;
                var card = new VisualElement(); card.AddToClassList("tac-card"); card.AddToClassList("mp-fcard"); card.AddToClassList(SlotGroupClass(slot.Code));
                var head = new VisualElement(); head.AddToClassList("tac-card-head"); head.AddToClassList("mp-fcard-head");
                var code = new Label($"{(p.Number > 0 ? p.Number + " · " : "")}{slot.Code}"); code.AddToClassList("tac-card-code"); head.Add(code); card.Add(head);
                var name = new Label(MatchPage.Short(p.Name)); name.AddToClassList("tac-card-name"); name.AddToClassList("mp-fcard-name"); card.Add(name);
                card.tooltip = p.Name; var pp = p; card.RegisterCallback<ClickEvent>(_ => OpenPlayer(pp)); PlayerMenu.AttachArea(card, pp);
                card.style.position = UnityEngine.UIElements.Position.Absolute;
                card.style.left = new Length(xs.TryGetValue(slot.Code, out var px) ? px : MatchPage.ColX[slot.Col], LengthUnit.Percent);
                card.style.top = new Length(MatchPage.RowY[slot.Row], LengthUnit.Percent);
                card.style.translate = new Translate(new Length(-50, LengthUnit.Percent), new Length(-50, LengthUnit.Percent));
                pitch.Add(card);
            }
            return pitch;
        }

        // ---- Overview: FM "Selection Info" görünümü ----
        private VisualElement SelectionInfoTable(List<Player> rows, Lineup lu)
        {
            var keys = SquadKeys(lu); PlayerCols.Apply(rows, keys, _sort);   // seçili sıralama yeniden çizimde korunur
            var cols = new Columns();
            cols.Add(SlotCol(rows, lu, _benchLim));
            cols.Add(InfCol(rows));
            cols.Add(TextCol(rows, "name", "NAME", 190, p => p.Name));
            cols.Add(TextCol(rows, "pos", "POSITION", 120, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(PlayerCols.Ca(rows));
            cols.Add(PlayerCols.Pa(rows));
            cols.Add(PlayerCols.ValueCol(rows, IsMine ? PlayerCols.ValueColW : PlayerCols.ValueRangeColW));   // fiyat etiketi: kendi kadromuzda tek değer, başka kulüpte (draft sonrası) aralık
            cols.Add(ConditionCol(rows, p => p.Condition));   // çubuklu gösterge (FM); SHP pasta daire
            cols.Add(SharpCol(rows));   // FM işareti: ✓ · çift ok · —
            cols.Add(MoraleCol(rows));
            if (IsMine) cols.Add(TextCol(rows, "hap", "PLAYING TIME HAPPINESS", 150, p => HappinessText(p.PlayingTimeHappiness), p => HappinessClass(p.PlayingTimeHappiness)));   // başka kulübün oyuncusunda gizli
            cols.Add(Last5Col(rows));
            cols.Add(RatingCol(rows, "l5av", "AV 5", 56, p => p.AvgRatingLast(5)));
            cols.Add(TextCol(rows, "apps", "APPS", 60, p => p.SubApps > 0 ? $"{p.Apps} ({p.SubApps})" : p.Apps.ToString(), center: true));
            cols.Add(TextCol(rows, "gls", "GLS", 44, p => p.Goals.ToString(), center: true));
            cols.Add(TextCol(rows, "ast", "AST", 44, p => p.Assists.ToString(), center: true));
            cols.Add(RatingCol(rows, "avr", "AV RAT", 62, p => p.AvgRating));
            var lv = MakeList(rows, cols);
            PlayerCols.EnableSorting(lv, rows, keys, _sort);
            return lv;
        }

        // ---- All Players ----
        /// <summary>Squad › Squad Planner (FM'in Squad Planner düzeni, dikey saha — kale altta, forvet üstte; Tactics sahasıyla aynı yön): 14 rol kartı yerlerinde (satırlar ST · AM · M · WB/DM · D · GK; sütunlar sol · orta · sağ).
        /// Her kartta rolü oynayabilenler (natural + accomplished) o yerdeki yıldıza göre büyükten küçüğe (1st, 2nd, …; en çok 4 satır, kalanı "+N more"), başlıkta sayı rozeti (gri 0 · kırmızı 1 · sarı 2 · yeşil 3+) ve yıldız ortalaması.</summary>
        private VisualElement PlannerTab(List<Player> players)
        {
            var root = new VisualElement(); root.AddToClassList("row"); root.style.flexGrow = 1; root.style.alignItems = Align.Stretch;
            // Sol: küçük özet plan (14 rol dairesi — üstte sayı, altında yıldız ortalaması); sağ: büyük planner sahası
            // 480 × 575 px (eski 340 × 400'ün ~1,44 katı, oran aynı: iç en 458 / 575 ≈ 318 / 400); daire ve yazılar 1,3 kat (scale), yıldızlar daha büyük
            var left = Widget("POSITION COVERAGE", out var lb, 0f); left.style.width = 480; left.style.flexShrink = 0; left.style.alignSelf = Align.FlexStart;
            lb.Add(CoverageBox(null, () => players, 575, null, null, TargetClub, 1.3f));   // üstte iki sekme: ortalama kapsama / Best XI (etkin taktiğin dizilişi)
            root.Add(left);
            var right = new VisualElement(); right.style.flexGrow = 1; right.style.flexBasis = 0; right.style.minWidth = 0; right.style.alignSelf = Align.Stretch; right.style.marginLeft = 16;   // saha kapsama kutusundan 24 px ayrık
            var entries = SuperLig.Core.Rating.SquadCoverage.Compute(players);
            // "+N more" ile seçilen rol: saha yerine o rolün tam listesi, üstte ‹ BACK TO PLAN
            var sel = _plannerRole == null ? null : entries.FirstOrDefault(x => x.Role.Code == _plannerRole);
            if (sel != null) { right.Add(RoleList(sel)); root.Add(right); return root; }
            var pitch = PlannerPitch(entries, en => { _plannerRole = en.Role.Code; UIShell.Instance.Rebuild(); }, OpenPlayer);   // "+N more": saha yerine rol listesi (aynı alanda)
            right.Add(pitch);
            root.Add(right);
            return root;
        }

        /// <summary>Squad Planner sahası (1060 px en; boy: bulunduğu alanın kalanı, en az 820 px — USS .sp-pitch): 14 rol kartı yerlerinde, her kartta o rolü oynayabilenler yıldıza göre (en çok dört satır).
        /// Dörtten çok oyuncu varsa "+N more": onMore verildiyse ona bırakılır (Squad sayfası: saha yerine rol listesi), verilmediyse kart yerinde açılır / kapanır ("show less"; açılan kart öne gelir — pencere).
        /// onPlayer: ada tıklanınca. Squad › Squad Planner ve draft'taki pencere (PlannerWindow) aynı sahayı kullanır.</summary>
        internal static VisualElement PlannerPitch(List<SuperLig.Core.Rating.SquadCoverage.Entry> entries, Action<SuperLig.Core.Rating.SquadCoverage.Entry> onMore, Action<Player> onPlayer)
        {
            var pitch = new VisualElement(); pitch.AddToClassList("sp-pitch");
            foreach (var cls in new[] { "tac-half", "tac-circle", "tac-box-top", "tac-box-bottom", "tac-six-top", "tac-six-bottom" }) { var l = new VisualElement { pickingMode = PickingMode.Ignore }; l.AddToClassList(cls); pitch.Add(l); }
            float[] rowY = { 8.5f, 25.1f, 41.7f, 58.3f, 74.9f, 91.5f };   // ST · AM · M · WB/DM · D · GK (kale altta — küçük plan ve Tactics ile aynı yön)
            float[] colX = { 16f, 50f, 84f };                     // sol · orta · sağ (saha 1060 px: kartlar 300 px — 26 harflik ad sığar, aralarında ~60 px, kenarda ~20 px)
            const int MaxRows = 4;   // 5 satır sıkışık görünüyordu
            foreach (var e0 in entries)
            {
                var e = e0;
                var card = new VisualElement(); card.AddToClassList("sp-card");
                card.style.position = UnityEngine.UIElements.Position.Absolute;
                card.style.left = new Length(colX[e.Role.Col], LengthUnit.Percent); card.style.top = new Length(rowY[e.Role.Row], LengthUnit.Percent);
                card.style.translate = new Translate(new Length(-50, LengthUnit.Percent), new Length(-50, LengthUnit.Percent));
                var head = new VisualElement(); head.AddToClassList("row"); head.AddToClassList("sp-head");
                var code = new Label(e.Role.Code); code.AddToClassList("sp-code"); head.Add(code);
                var title = new Label(e.Role.Title); title.AddToClassList("sp-title"); head.Add(title);
                var sp = new VisualElement(); sp.AddToClassList("grow"); head.Add(sp);
                var badge = new Label(e.Count.ToString()); badge.AddToClassList("sp-badge"); badge.AddToClassList(e.Count == 0 ? "none" : e.Count == 1 ? "lo" : e.Count == 2 ? "mid" : "hi"); badge.tooltip = $"{e.Count} natural or accomplished here ({e.Natural} natural, {e.Accomplished} accomplished)" + (e.Competent > 0 ? $"; {e.Competent} more competent (not counted)" : ""); head.Add(badge);
                card.Add(head);
                var list = new VisualElement(); card.Add(list);
                void FillRows(bool all)
                {
                    list.Clear();
                    if (e.Count == 0) { var none = new Label("nobody"); none.AddToClassList("sp-none"); list.Add(none); }
                    int shown = 0;
                    foreach (var x in e.Players)
                    {
                        if (!all && shown >= MaxRows) break;
                        var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("sp-row");
                        var ord = new Label(Ordinal(shown + 1)); ord.AddToClassList("sp-ord"); row.Add(ord);
                        var name = new Label(x.player.Name); name.AddToClassList("sp-name"); name.AddToClassList("link"); var pp = x.player; name.RegisterCallback<ClickEvent>(_ => onPlayer?.Invoke(pp)); PlayerMenu.Attach(name, pp); row.Add(name);
                        var fam = new Label(x.rating >= SuperLig.Core.Rating.PositionFit.NaturalMin ? "N" : x.rating >= SuperLig.Core.Rating.PositionFit.AccomplishedMin ? "A" : "C"); fam.AddToClassList("sp-fam"); fam.tooltip = x.rating >= SuperLig.Core.Rating.PositionFit.NaturalMin ? "natural" : x.rating >= SuperLig.Core.Rating.PositionFit.AccomplishedMin ? "accomplished" : "competent"; row.Add(fam);
                        var st = MakeStars(x.stars, false, 8, x.starsHigh > x.stars + 1e-9 ? x.starsHigh : -1); st.AddToClassList("sp-stars"); row.Add(st);   // 12 px yıldız (8 × 1,45)
                        list.Add(row); shown++;
                    }
                    if (e.Players.Count > MaxRows)
                    {
                        // "+N more": üstüne gelince altı çizili; tıklayınca o roldeki herkes (Squad sayfasında rol listesi, pencerede kart yerinde açılır)
                        string moreTxt = all ? "show less" : $"+{e.Players.Count - MaxRows} more";
                        var more = new Label(moreTxt); more.AddToClassList("sp-more"); more.AddToClassList("link"); more.tooltip = all ? "" : "Everyone who can play here";
                        more.RegisterCallback<MouseEnterEvent>(_ => more.text = $"<u>{moreTxt}</u>"); more.RegisterCallback<MouseLeaveEvent>(_ => more.text = moreTxt);
                        more.RegisterCallback<ClickEvent>(_ => { if (onMore != null) { onMore(e); return; } bool open = !all; FillRows(open); if (open) card.BringToFront(); });
                        list.Add(more);
                    }
                }
                FillRows(false);
                pitch.Add(card);
            }
            return pitch;
        }

        /// <summary>Squad Planner şeması pencerede (draft: sağ paneldeki SQUAD PLANNER düğmesi — DraftPage.PlannerButton): verilen oyuncularla (imzalananlar + o anki liste) 14 rol kartı; world + viewer verilirse
        /// tanınmayan oyuncuların yıldızı aralık. "+N more" kartı yerinde açar; ada tıklanınca pencere kapanır, oyuncu sayfası açılır. CLOSE, Esc ya da dışarı tık kapatır.</summary>
        internal static void PlannerWindow(Func<IEnumerable<Player>> players, World world, Club viewer)
        {
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.AddToClassList("sp-window");
            var t = new Label("SQUAD PLANNER"); t.AddToClassList("modal-title"); card.Add(t);
            var entries = SuperLig.Core.Rating.SquadCoverage.Compute(players(), world, viewer);
            card.Add(PlannerPitch(entries, null, p => { UIShell.Instance.CloseModal(); OpenPlayer(p); }));
            var actions = new VisualElement(); actions.AddToClassList("row"); actions.AddToClassList("modal-actions"); actions.style.marginTop = 12; actions.style.alignSelf = Align.Stretch; actions.style.justifyContent = Justify.FlexEnd;
            var close = new Button(() => UIShell.Instance.CloseModal()) { text = "CLOSE" }; close.AddToClassList("tool-btn"); close.style.height = 32; close.style.paddingLeft = 18; close.style.paddingRight = 18; actions.Add(close);
            card.Add(actions);
            UIShell.Instance.ShowModal(card);
        }

        private string _plannerRole;   // Squad Planner'da "+N more" ile açılan rol (null = saha)

        /// <summary>Rol listesi (FM Squad Planner satırları), planner sahasının yerinde: üstte ‹ BACK TO PLAN ve başlık; sıra · ad + yaş/mevki alt satırı · mini mevki haritası · mevkiler · burada kademe · maaş · sözleşme · değer · bu roldeki yıldız · potansiyel;
        /// satırlar 64 px (harita sığsın), satıra / ada tıklayınca oyuncu sayfası.</summary>
        private VisualElement RoleList(SuperLig.Core.Rating.SquadCoverage.Entry e)
        {
            var box = new VisualElement(); box.style.flexGrow = 1;
            var head = new VisualElement(); head.AddToClassList("row"); head.style.alignItems = Align.Center; head.style.marginBottom = 8;
            var back = new Button(() => { _plannerRole = null; UIShell.Instance.Rebuild(); }) { text = "‹  BACK TO PLAN" }; back.AddToClassList("tool-btn"); back.style.marginLeft = 0; head.Add(back);
            var t = new Label($"{e.Role.Code} — {e.Role.Title.ToUpperInvariant()}   ·   {e.Count} {(e.Count == 1 ? "PLAYER" : "PLAYERS")}" + (e.Count > 0 ? $"   ·   AVERAGE {e.Stars:0.0}★" : "")); t.AddToClassList("panel-title"); t.style.marginBottom = 0; t.style.marginLeft = 14; head.Add(t);
            box.Add(head);
            var rows = e.Players.Select(x => x.player).ToList();
            var byId = e.Players.ToDictionary(x => x.player.Id, x => x);
            var cols = new Columns();
            cols.Add(TextCol(rows, "ord", "CHOICE", 64, p => Ordinal(rows.IndexOf(p) + 1), p => "dim", center: true));
            cols.Add(PlayerCols.NameSub(rows, p => $"{p.Age}-year-old {PositionFormat.LongName(p.Position).ToLowerInvariant()}", 230));
            cols.Add(PlayerCols.PosMapCol(rows));
            cols.Add(TextCol(rows, "pos", "POSITION", 150, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(TextCol(rows, "fam", "HERE", 100, p => { var r = byId[p.Id].rating; return r >= 20 ? "Natural" : r >= 15 ? "Accomplished" : "Competent"; }, p => "dim"));
            cols.Add(TextCol(rows, "wage", "WAGE P/A €", 92, p => Money.Plain(p.Wage), p => "num", center: true));
            cols.Add(TextCol(rows, "exp", "EXPIRES", 84, p => p.ContractUntil > 0 ? $"30/6/{p.ContractUntil}" : "—", p => "dim", center: true));
            cols.Add(PlayerCols.ValueCol(rows));
            cols.Add(StarCol(rows, "role", "ROLE ABILITY", p => { var x = byId[p.Id]; return (x.stars, x.starsHigh); }, false, 100));
            cols.Add(PlayerCols.Pa(rows, 100));
            var lv = MakeList(rows, cols, openOnClick: true, rowHeight: PlayerCols.MapRowHeight);
            box.Add(lv);
            return box;
        }

        private static string Ordinal(int n) => n + (n % 100 >= 11 && n % 100 <= 13 ? "th" : n % 10 == 1 ? "st" : n % 10 == 2 ? "nd" : n % 10 == 3 ? "rd" : "th");

        /// <summary>A takımı listesinin "U21 ▼" düğme sütunu (yalnız yaşı U21MaxAge ve altındakilerde; diğerlerinde boş): oyuncuyu U21'e indirir, SquadMoveCommand ile çekirdeğe gider.
        /// U21 listesinde düğme sütunu yoktur — A takımına alma sağ tık menüsünde (PlayerMenu: Promote to First Team) ve oyuncu sayfasındadır.</summary>
        private static Column SquadMoveCol(List<Player> rows)
        {
            var c = new Column { name = "move", title = "", width = 104, resizable = false }; LeftHeader(c);
            c.makeCell = () =>
            {
                var b = new Button(); b.AddToClassList("draft-btn"); b.AddToClassList("move-btn");
                b.clicked += () =>
                {
                    if (b.userData is Player p)
                    {
                        var r = GameBootstrap.Instance.Send(new SquadMoveCommand { PlayerId = p.Id, ToYouth = true });
                        UIShell.Instance.Toast(r.Message);
                        if (r.Ok) UIShell.Instance.Rebuild();
                    }
                };
                return b;
            };
            c.bindCell = (e, i) =>
            {
                var p = rows[i]; var b = (Button)e; b.userData = p;
                b.text = "U21 ▼"; b.style.display = p.Age <= GameConfig.Current.U21MaxAge ? DisplayStyle.Flex : DisplayStyle.None;
                b.tooltip = "Send to the U21 squad — leaves every tactic's line-up and the first-team wage bill";
            };
            return c;
        }

        private VisualElement AllPlayersTable(List<Player> rows, Lineup lu = null, Column action = null)
        {
            var keys = SquadKeys(lu); PlayerCols.Apply(rows, keys, _sort);
            var cols = new Columns();
            if (action != null) cols.Add(action);
            cols.Add(InfCol(rows));
            cols.Add(TextCol(rows, "name", "NAME", 210, p => p.Name));
            cols.Add(TextCol(rows, "pos", "POSITION", 130, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(PlayerCols.Ca(rows));
            cols.Add(PlayerCols.Pa(rows));
            cols.Add(PlayerCols.Nat(rows, 140));
            cols.Add(TextCol(rows, "h", "HEIGHT", 70, p => p.HeightCm + " cm", center: true));
            cols.Add(AgeCol(rows, 50));
            cols.Add(TextCol(rows, "foot", "FOOT", 60, p => p.PreferredFoot == Foot.Left ? "Left" : "Right", center: true));
            cols.Add(PlayerCols.ValueCol(rows, IsMine ? PlayerCols.ValueColW : PlayerCols.ValueRangeColW));   // fiyat etiketi (başka kulüpte draft sonrası aralık)
            if (IsMine || Knowledge.DraftPhase(World)) cols.Add(TextCol(rows, "wage", "WAGE P/A €", 92, p => Money.Plain(p.Wage), p => "num", center: true));   // U21'de gençlik sözleşmesinin maaşı; başka kulübün maaşı draft sonrası gizli
            var lv = MakeList(rows, cols);
            PlayerCols.EnableSorting(lv, rows, keys, _sort);
            return lv;
        }

        // ---- Metinler / sınıflar ----
        internal static string MoraleText(Morale m) => m switch
        {
            Morale.VeryPoor => "Very Poor", Morale.Poor => "Poor", Morale.Okay => "Okay", Morale.Good => "Good", Morale.VeryGood => "Very Good", _ => "Superb"
        };
        internal static string MoraleClass(Morale m) => m >= Morale.VeryGood ? "attr-hi" : m >= Morale.Okay ? "attr-mid" : "attr-lo";
        private static string HappinessText(Happiness h) => h switch
        {
            Happiness.Unhappy => "Unhappy", Happiness.Concerned => "Concerned", Happiness.Satisfied => "Satisfied", Happiness.Happy => "Happy", _ => "Very Happy"
        };
        private static string HappinessClass(Happiness h) => h >= Happiness.Happy ? "attr-hi" : h == Happiness.Satisfied ? "attr-mid" : "attr-lo";
        internal static string RatingClass(double r) => r >= 7.0 ? "attr-hi" : r >= 6.0 ? "attr-mid" : "attr-lo";

        private static UnityEngine.Color FitnessColor(int v) =>
            v >= 90 ? new UnityEngine.Color(0.30f, 0.85f, 0.39f) :
            v >= 75 ? new UnityEngine.Color(0.65f, 0.85f, 0.30f) :
            v >= 60 ? new UnityEngine.Color(0.88f, 0.75f, 0.30f) :
            v >= 40 ? new UnityEngine.Color(0.95f, 0.55f, 0.25f) :
                      new UnityEngine.Color(1.00f, 0.33f, 0.33f);

        // ---- Sütun yardımcıları (satır listesi kapanışta; itemsSource'a ata ile ulaşmaya gerek yok) ----
        /// <summary>Her sütunun başlığı kendi etiketimiz (`.hdr-cell`): sol sütunlarda hücreyle aynı 6 px iç boşluk, ortalı sütunlarda ortalı
        /// (karar 2026-09-21: Unity'nin varsayılan başlığı bazı sütunlarda kenara yapışıyor, ortalı sütunlarda solda kalıyordu). Sıralama oku başlık kabının kendi öğesi, korunur.</summary>
        internal static void Header(Column c, bool center)
        {
            c.makeHeader = () => { var l = new Label(); l.AddToClassList("hdr-cell"); if (center) l.AddToClassList("num"); return l; };
            c.bindHeader = e => ((Label)e).text = c.title;   // bu Unity sürümünde Action<VisualElement> (sütun parametresi yok)
        }
        internal static void CenterHeader(Column c) => Header(c, true);
        internal static void LeftHeader(Column c) => Header(c, false);

        /// <summary>Puan rozeti sütunu (FM): yuvarlak altlık — ≥ 7,0 yeşil (siyah yazı) · 6,5–6,9 gri · altı turuncu (beyaz yazı); maç oynamamışsa "-" soluk. Maç ekranındaki rozetle aynı renkler.</summary>
        internal static Column RatingCol(List<Player> rows, string name, string title, float width, Func<Player, double> value)
        {
            var c = new Column { name = name, title = title, width = width, resizable = true, sortable = false };
            Header(c, true);
            c.makeCell = () => { var w = new VisualElement(); w.AddToClassList("rating-cell"); var l = new Label(); l.AddToClassList("rating-pill"); w.Add(l); return w; };
            c.bindCell = (e, i) =>
            {
                var p = rows[i]; var l = e.Q<Label>(className: "rating-pill");
                if (p.RecentRatings.Count == 0) { l.text = "-"; l.AddToClassList("empty"); l.style.backgroundColor = new UnityEngine.Color(0, 0, 0, 0); l.style.color = new UnityEngine.Color(0.55f, 0.57f, 0.62f); return; }
                double r = value(p); l.RemoveFromClassList("empty"); l.text = r.ToString("0.00");
                bool green = r >= 7.0;
                l.style.color = green ? new UnityEngine.Color(0.06f, 0.08f, 0.06f) : UnityEngine.Color.white;
                l.style.backgroundColor = green ? new UnityEngine.Color(0.38f, 0.72f, 0.22f) : r >= 6.5 ? new UnityEngine.Color(0.25f, 0.27f, 0.31f) : r <= 6.2 + 1e-9 ? new UnityEngine.Color(0.78f, 0.16f, 0.16f) : new UnityEngine.Color(0.85f, 0.50f, 0.12f);   // 6,2 ve altı kırmızı (maç ekranıyla aynı kademeler)
            };
            return c;
        }

        internal const string RetiringTip = "Retiring at the end of the season";
        /// <summary>AGE sütunu (kadro, arama ve draft listeleri): bırakacağını açıklamış oyuncuda (Player.Retiring) yaş emeklilik renginde, üstüne gelince açıklaması.</summary>
        internal static Column AgeCol(List<Player> rows, float width)
        {
            var c = TextCol(rows, "age", "AGE", width, p => p.Age.ToString(), p => p.Retiring ? "age-ret" : null, center: true);
            var bind = c.bindCell;
            c.bindCell = (e, i) => { bind(e, i); e.tooltip = rows[i].Retiring ? RetiringTip : null; };
            return c;
        }

        internal static Column TextCol(List<Player> rows, string name, string title, float width, Func<Player, string> text, Func<Player, string> cls = null, bool center = false)
        {
            var c = new Column { name = name, title = title, width = width, resizable = true, sortable = false };
            Header(c, center);
            c.makeCell = () => { var l = new Label(); l.AddToClassList("cell"); if (center) l.AddToClassList("num"); return l; };
            c.bindCell = (e, i) =>
            {
                var p = rows[i];
                var l = (Label)e; l.text = text(p);
                l.ClearClassList(); l.AddToClassList("cell"); if (center) l.AddToClassList("num");
                var k = cls?.Invoke(p); if (k != null) l.AddToClassList(k);
            };
            return c;
        }

        /// <summary>İlerleme çubuğu sütunu (Training · Individual / U21'in iki PROGRESS sütunu): dolgu yüzde kadar, rengi ilerledikçe kırmızıdan sarıya, sarıdan parlak yeşile (ProgressColor);
        /// değer yoksa (null) soluk "—". Yeni başlayan çalışma küçük kırmızı bir uçla görünür (ProgressMinFill). Üstüne gelince tip metni (söz; rakam ve yüzde yok).</summary>
        internal static Column ProgressCol(List<Player> rows, string name, string title, float width, Func<Player, double?> percent, Func<Player, string> tip)
        {
            var c = new Column { name = name, title = title, width = width, resizable = true, sortable = false };
            Header(c, true);
            c.makeCell = () =>
            {
                var w = new VisualElement(); w.AddToClassList("icon-cell");
                var track = new VisualElement(); track.AddToClassList("prog-track");
                var fill = new VisualElement(); fill.AddToClassList("prog-fill"); track.Add(fill); w.Add(track);
                var none = new Label("—"); none.AddToClassList("cell"); none.AddToClassList("num"); none.AddToClassList("dim"); w.Add(none);
                HoverCell(w);
                return w;
            };
            c.bindCell = (e, i) =>
            {
                var p = rows[i]; double? v = percent(p);
                e[0].style.display = v.HasValue ? DisplayStyle.Flex : DisplayStyle.None;
                e[1].style.display = v.HasValue ? DisplayStyle.None : DisplayStyle.Flex;
                if (v.HasValue)
                {
                    float t = UnityEngine.Mathf.Clamp01((float)v.Value / 100f); var f = e[0][0];
                    f.style.width = new Length(UnityEngine.Mathf.Max(ProgressMinFill, t) * 100f, LengthUnit.Percent); f.style.backgroundColor = ProgressColor(t);   // yeni başlayan: küçük kırmızı uç
                }
                e.userData = v.HasValue ? tip?.Invoke(p) : null;
            };
            return c;
        }
        private const float ProgressMinFill = 0.06f;   // ilerleme çubuğunun en kısa dolgusu (yalnız arayüz): sıfırdaki çalışma da görünür
        /// <summary>İlerleme rengi (0–1): kırmızı → sarı → parlak yeşil (nitelik renkleri AttrLow · AttrMid · AttrHigh arasında).</summary>
        internal static UnityEngine.Color ProgressColor(float t) => t < 0.5f ? UnityEngine.Color.Lerp(AttrLow, AttrMid, t * 2f) : UnityEngine.Color.Lerp(AttrMid, AttrHigh, (t - 0.5f) * 2f);   // dosyada "using UnityEngine" yok: tam ad

        /// <summary>PKD: kadro slotu (GK, DR, DCR… / S1…S12 / -). İlk 11 mevki rengiyle, yedek soluk. FM'de dropdown (mevki değiştirme) — bizde yalnızca etiket (karar 2026-09-12); dizilişi Tactics yönetecek.</summary>
        /// <summary>PKD sütunu: sıradaki maçın kağıdındaki yer (MatchSlot — benchLimit'i aşan yedek yeri kadro dışı "–"); ilk 11 ile yedeklerin sınırında kalın turuncu çizgi.</summary>
        internal static Column SlotCol(List<Player> rows, Lineup lu, int benchLimit = Lineup.BenchSize)
        {
            var c = new Column { name = "pkd", title = "PKD", width = 58, resizable = false }; CenterHeader(c);
            c.makeCell = () =>
            {
                var w = new VisualElement(); w.AddToClassList("icon-cell");
                var l = new Label(); l.AddToClassList("slot-badge"); w.Add(l);
                return w;
            };
            c.bindCell = (e, i) =>
            {
                var p = rows[i];
                var s = MatchSlot(lu, p.Id, benchLimit);
                var l = (Label)e[0]; l.text = s == "-" ? "–" : s;
                l.ClearClassList(); l.AddToClassList("slot-badge");
                bool bench = Lineup.IsBenchCode(s);
                if (s == "-") l.AddToClassList("out");
                else if (bench) { l.AddToClassList("bench"); l.AddToClassList(PosClass(p.Position)); }   // yedek rozeti de oyuncunun mevki grubunun rengiyle (ilk 11 ile aynı renkler)
                else l.AddToClassList(SlotGroupClass(s));
                e.tooltip = s == "-" ? "Not in the matchday squad" : bench ? "Substitute" : "Starting XI";
                // İlk 11 ile yedeklerin sınırı: yer sırasına dizili listede ilk yedek satırının üstüne kalın turuncu çizgi (draft listesindeki ayraçla aynı; satırlar geri dönüşümlü, her bağlamada yeniden ayarlanır)
                bool sep = bench && i > 0 && i == (lu?.StarterCount ?? -1) && Lineup.IsPitchCode(lu.SlotOf(rows[i - 1].Id));
                void MarkRow() { var row = e.parent; while (row != null && !row.ClassListContains("unity-multi-column-view__row-container")) row = row.parent; row?.EnableInClassList("pick-sep", sep); }
                if (e.parent != null) MarkRow(); else e.schedule.Execute(MarkRow);
            };
            return c;
        }

        /// <summary>Slot etiketinin renk sınıfı — BASIC'teki mevki renkleri: kaleci sarı, defans mavi, orta saha mor, forvet yeşil.</summary>
        internal static string SlotGroupClass(string slot)
        {
            var s = Lineup.Slot(slot);
            if (s == null) return slot == "GK" ? "gk" : slot.StartsWith("D") ? "def" : slot.StartsWith("ST") ? "fwd" : "mid";
            return s.Group switch { PositionGroup.Goalkeeper => "gk", PositionGroup.Defender => "def", PositionGroup.Forward => "fwd", _ => "mid" };
        }

        /// <summary>Kendi oyuncum sıradaki maçta (GameSession.NextMatch — hazırlık maçı dahil, orada kayıt aranmaz) o maçın yarışmasına kayıtsız mı (Registration.Eligible değil: listede yok ve yaşı gereği muaf değil;
        /// kayıt son gününden önce geçerli liste yokken herkes uygun): yarışmanın adı ("Premier League", "FA Cup", "Europa League"), değilse null. INF'te Unr rozeti.</summary>
        internal static string UnregisteredFor(Player p)
        {
            var b = GameBootstrap.Instance; var w = b?.World; var mine = b?.MyClub; var s = b?.Session;
            if (w == null || mine == null || s == null || p == null || p.ClubId != mine.Id) return null;
            var nm = s.NextMatch(mine.Id);
            return nm == null || Registration.Eligible(w, mine, p, nm.Competition) ? null : EuroCompetition.KindName(nm.Competition);
        }

        /// <summary>INF sıralama anahtarı: Inj 8 · Sus 4 · Unr 2 · Yel 1 (kartlar kulübün sıradaki resmî maçının grubunda, kayıt sıradaki maçın yarışmasında).</summary>
        internal static int InfKey(Player p)
        {
            int g = Suspension.NextGroup(GameBootstrap.Instance.World, p.ClubId);
            return (p.Injured ? 8 : 0) + (p.Bans[g] > 0 ? 4 : 0) + (UnregisteredFor(p) != null ? 2 : 0) + (Suspension.OneYellowFromBan(p, g) ? 1 : 0);
        }

        /// <summary>INF: durum rozetleri — Hol (kulübü tatilde: gök mavisi; kulübün bütün oyuncularında, destenin önünde; açıklaması dönüş günü — Sim.Holiday), Inj (sakat: hafif turuncu, orta/ağır kırmızı), Sus (kırmızı kart / sarı kart cezası: kırmızı), Yel (bir sarı daha görse ceza: sarı), Unr (sıradaki maçın yarışmasına kayıtsız: gri; açıklaması yarışmanın adı — UnregisteredFor), Trn (satışı anlaşıldı, transfer penceresinin
        /// açılışını bekliyor: gri-mavi; açıklaması gideceği kulüp ve gün), Wnt (ilgilenen kulüp var: koyu teal; açıklaması kulüpler alt alta, "(Transfer)" ya da "(Loan)" — World.WantedBy: teklif öncesi ilgi ve açık teklifler),
        /// Lst (transfer listesinde: mavi), Loa (kiralığa açık: yeşil), Prm (daha çok oynatma sözü verdim: mor; açıklaması kalan maç — "2 more in the next 5 matches"); 38 × 22 px (FM ölçüsü). Unr, Prm, Trn ve Wnt yalnız kendi oyuncumda görünür.
        /// Birden çok rozet FM'deki gibi **sıralı deste** durur: öndeki tam görünür, her arkadaki 3 px sağa ve 3 px aşağı kayar — yalnız sağ ve alt kenarı görünür, yazısı gizli; çizim sırası
        /// arkadan öne (en arkadaki en altta). Hücre destenin izi kadardır (38 + 3(n−1) × 22 + 3(n−1)) ve ortalıdır. İmleç destenin üstüne gelince rozetler kayarak yan yana açılır
        /// (UIShell.ShowBadgeStrip — kökte, komşu sütunların üstünde), açılmış rozetin üstüne gelince açıklaması (sakatlığın adı ve süresi, cezanın maç sayısı, istenen fiyat);
        /// imleç ayrılınca kayarak desteye döner. Tek rozet açılmaz, üstüne gelince doğrudan açıklaması.</summary>
        internal static Column InfCol(List<Player> rows)
        {
            const int MaxBadges = 11;   // Hol · Inj · Sus · Yel · Unr · Prm · Trn · Wnt · Lst · Loa · Ret (kiralık gelmiş oyuncuda OnL — Trn / Wnt / Lst / Loa almaz)
            var holiday = new Dictionary<int, bool>();   // kulüp → tatilde mi (Sim.Holiday; sütun kurulurken kulüp başına bir kez hesaplanır — sayfa gün değişince yeniden kurulur)
            float W = UIShell.InfBadgeW, H = UIShell.InfBadgeH, SX = UIShell.InfStepX, SY = UIShell.InfStepY;
            var c = new Column { name = "inf", title = "INF", width = 64, resizable = false }; CenterHeader(c);   // 9 rozetlik destenin izi 62 px
            c.makeCell = () =>
            {
                var w = new VisualElement(); w.AddToClassList("icon-cell");
                var stack = new VisualElement(); stack.AddToClassList("inf-stack"); w.Add(stack);
                for (int k = 0; k < MaxBadges; k++)
                {
                    var l = new Label(); l.AddToClassList("inf-badge"); l.AddToClassList("stacked"); stack.Add(l);
                    // Tek rozet: üstüne gelince açıklaması (çalışma zamanında ipucu balonu çıkmadığından kendi etiketimiz; metin bağlamada userData'ya yazılır — destede boştur, açıklama şeritte)
                    l.RegisterCallback<MouseEnterEvent>(_ => { if (l.userData is string tip) UIShell.Instance?.ShowHover(l, tip); });
                    l.RegisterCallback<MouseLeaveEvent>(_ => { if (l.userData is string) UIShell.Instance?.HideHover(); });
                }
                // İki ve daha çok rozet: üstüne gelince kayarak açılan şerit (rozet listesi bağlamada destenin userData'sına yazılır)
                stack.RegisterCallback<MouseEnterEvent>(_ =>
                {
                    if (!(stack.userData is List<(string tag, string cls, string tip)> items) || items.Count < 2) return;
                    UIShell.Instance?.ShowBadgeStrip(stack, items, new UnityEngine.Vector2(W + (items.Count - 1) * SX, H + (items.Count - 1) * SY));
                });
                return w;
            };
            c.bindCell = (e, i) =>
            {
                var p = rows[i]; var stack = e[0];
                var items = new List<(string tag, string cls, string tip)>();
                if (p.ClubId.HasValue && GameBootstrap.Instance.World != null)
                {   // tatil (kulübün sezondaki son maçı oynandı): kulübün bütün oyuncularında Hol — destenin önünde, öteki rozetler arkasında
                    if (!holiday.TryGetValue(p.ClubId.Value, out bool onHol)) holiday[p.ClubId.Value] = onHol = Holiday.On(GameBootstrap.Instance.World, p.ClubId.Value);
                    if (onHol) items.Add(("Hol", "hol", $"On holiday until {Holiday.Ends(GameBootstrap.Instance.World).ToString("d MMMM", UIShell.UiCulture)}"));
                }
                if (p.Injury != null)
                {   // enjeksiyon hakkı (sıradaki resmî maç): rozet beyaz çerçeve alır, ipucuna satır eklenir
                    bool shot = Injuries.InjectionMatch(GameBootstrap.Instance.World, p) != null;
                    items.Add(("Inj", (p.Injury.Severity <= InjurySeverity.Light ? "inj light" : "inj") + (shot ? " shot" : ""), $"{p.Injury.Name} — {Injuries.OutFor(p.Injury, GameBootstrap.Instance.World.Calendar.Today)} ({Injuries.SeverityLabel(p.Injury.Severity).ToLowerInvariant()})" + (shot ? "\n" + Injuries.InjectionHint() : "")));
                }   // çok hafif / hafif sakatlık turuncu, orta / ağır kırmızı
                else if (p.Injured) items.Add(("Inj", "inj", "Injured"));
                int cg = Suspension.NextGroup(GameBootstrap.Instance.World, p.ClubId);   // kart rozetleri kulübün sıradaki resmî maçının grubunda (lig + FA Cup ya da Avrupa)
                if (p.Bans[cg] > 0) items.Add(("Sus", "sus", $"Suspended — {Suspension.BanText(p, cg)}"));
                if (Suspension.OneYellowFromBan(p, cg)) items.Add(("Yel", "yel", Suspension.YellowText(cg)));   // bir sarı daha görse ceza alır (grubun sayacı sınır − 1)
                var unr = UnregisteredFor(p); if (unr != null) items.Add(("Unr", "unr", $"Not registered for the {unr}"));
                var wd = GameBootstrap.Instance.World; var mine = GameBootstrap.Instance.MyClub;
                if (mine != null && p.ClubId == mine.Id && (p.Promised || p.RegPromised))
                {   // söz verdiğim oyuncu (tek Prm rozeti, mor; iki söz birden varsa açıklamada iki satır): daha çok oynatma (oynama süresi konuşması) ve kadro listesine kayıt (kayıt konuşması, NEXT WINDOW) — söz tutulana ya da bozulana kadar
                    var tips = new List<string>();
                    if (p.Promised) tips.Add($"Promised more games — {p.PromiseNeed} more in the next {p.PromiseLeft} {(p.PromiseLeft == 1 ? "match" : "matches")}");
                    if (p.RegPromised)
                    {   // vade: sözün kalan pencere kapanışı (RegPromiseCloses) — pencere açıkken 1 = bu pencerenin sonu, 2 = sıradaki pencerenin sonu; kapalıyken 1 = sıradaki pencerenin sonu
                        bool open = wd != null && wd.Calendar.TransferWindow(wd.Calendar.Today).open;
                        tips.Add($"Promised a place on the squad list — by the end of {(open && p.RegPromiseCloses <= 1 ? "this" : "the next")} transfer window");
                    }
                    items.Add(("Prm", "prm", string.Join("\n", tips)));
                }
                if (wd != null && mine != null && p.ClubId == mine.Id)
                {   // dinlenen oyuncum (Res; TRAINING › Individual › REST): takım antrenmanına çıkmıyor — kalan gün açıklamada
                    int restLeft = TeamTraining.RestDaysLeft(wd, p);
                    if (restLeft > 0) items.Add(("Res", "rst", restLeft == 1 ? "Resting today" : $"Resting — {restLeft} days left"));
                }
                if (wd != null && mine != null && p.ClubId == mine.Id)
                {   // kendi oyuncum: onayladığım satış, pencere açılışını bekliyor → Trn; ilgilenen kulüpler (teklif öncesi ilgi + açık teklifler + bonservisi anlaşılmış, onaylamadığım satışın alıcısı) → Wnt, kulüp başına bir satır
                    var lv = wd.Leaving(p);
                    if (lv != null) items.Add(("Trn", "trn", $"Joins {wd.GetClub(lv.BuyerClubId)?.DisplayName} on {lv.CompletesOn?.ToString("d MMMM", UIShell.UiCulture)}"));
                    var lo = wd.LoanLive(p.Id);   // kiralığı anlaşıldı, pencere açılışını bekliyor → Trn (kiralık)
                    if (lo != null && lo.Status == LoanStatus.Arranged && lo.FromClubId == mine.Id) items.Add(("Trn", "trn", $"Joins {wd.GetClub(lo.ToClubId)?.DisplayName} on loan on {lo.Starts.ToString("d MMMM", UIShell.UiCulture)}"));
                    var wb = wd.WantedBy(p);
                    if (wb.Count > 0) items.Add(("Wnt", "wnt", string.Join("\n", wb.Select(x => $"{x.club.DisplayName} ({(x.loan ? "Loan" : "Transfer")})"))));
                }
                if (p.TransferListed) items.Add(("Lst", "lst", p.AskingPrice > 0 ? $"Transfer listed — asking {Money.Format(p.AskingPrice)}" : "Transfer listed"));
                if (p.LoanListed) items.Add(("Loa", "loa", "Available for loan"));
                if (p.Retiring) items.Add(("Ret", "ret", RetiringTip));   // emeklilik: sezon sonunda bırakacak (herkese görünür)
                {   // kiralık gelmiş oyuncu (kimin kadrosuna bakılırsa bakılsın): OnL — sahibi ve dönüş günü
                    var on = wd?.LoanOf(p);
                    if (on != null) items.Add(("OnL", "onl", $"On loan from {wd.GetClub(on.FromClubId)?.DisplayName} until {on.Ends.ToString("d MMMM yyyy", UIShell.UiCulture)}"));
                }
                var kids = stack.Children().ToList();   // çocuklar geri dönüşümlü: sırası önceki bağlamadan kalmış olabilir — k numarası burada yeniden verilir
                for (int k = 0; k < kids.Count; k++)
                {
                    var l = (Label)kids[k]; l.ClearClassList(); l.AddToClassList("inf-badge"); l.AddToClassList("stacked");
                    if (k < items.Count)
                    {
                        l.text = items[k].tag; foreach (var cl in items[k].cls.Split(' ')) l.AddToClassList(cl);
                        if (k > 0) l.AddToClassList("back");   // arkadaki kart: yalnız kenarı görünür, yazısı gizli
                        l.userData = items.Count == 1 ? items[k].tip : null;
                        l.style.display = DisplayStyle.Flex; l.style.left = k * SX; l.style.top = k * SY;
                    }
                    else { l.text = ""; l.userData = null; l.style.display = DisplayStyle.None; }
                }
                // Çizim sırası arkadan öne: en arkadaki önce, öndeki (0) en son — son çocuk en üstte çizilir
                for (int k = kids.Count - 1; k >= 0; k--) kids[k].BringToFront();
                int n = Math.Max(1, items.Count);
                stack.style.width = W + (n - 1) * SX; stack.style.height = H + (n - 1) * SY;   // destenin izi: hücrede ortalanır
                stack.userData = items;
                stack.style.display = items.Count == 0 ? DisplayStyle.None : DisplayStyle.Flex;
                e.tooltip = "";
            };
            return c;
        }

        /// <summary>CA / PA: 5 kutucuk; her kutu dolu/yarım/boş. PA'da (alt, üst) aralığı: alt sınıra kadar mavi, arası beyaz (belirsiz).</summary>
        internal static Column StarCol(List<Player> rows, string name, string title, Func<Player, (double low, double high)> value, bool potential, float width = 92)
        {
            var c = new Column { name = name, title = title, width = width, resizable = false }; CenterHeader(c);   // yıldızlar hücrede ortalı → başlık da
            c.makeCell = () => MakeStars(0, potential, 10);   // listelerde bir tık küçük (0,9×)
            c.bindCell = (e, i) =>
            {
                var (lo, hi) = value(rows[i]);
                SetStars(e, lo, hi);
                e.tooltip = (potential ? "Potential ability: " : "Current ability: ") + (hi > lo ? $"{lo:0.0} – {hi:0.0} stars (uncertain)" : $"{lo:0.0} stars");
            };
            return c;
        }

        /// <summary>Sembol hücrelerinin (MOR · CON · SHP) üstüne-gelince etiketi (UIShell.ShowHover — çalışma zamanında ipucu balonu çıkmaz): metin bağlamada hücrenin userData'sına yazılır.
        /// Etiket imleç hücreden çıkınca ya da hücre sayfadan kalkınca (liste yeniden kurulurken) kapanır; başka öğenin etiketine dokunmaz.</summary>
        private static VisualElement _hoverCell;
        private static void HoverCell(VisualElement cell)
        {
            cell.RegisterCallback<MouseEnterEvent>(_ => { if (!(cell.userData is string tip)) return; _hoverCell = cell; UIShell.Instance?.ShowHover(cell, tip); });
            cell.RegisterCallback<MouseLeaveEvent>(_ => Off());
            cell.RegisterCallback<DetachFromPanelEvent>(_ => Off());
            void Off() { if (_hoverCell != cell) return; _hoverCell = null; UIShell.Instance?.HideHover(); }
        }

        /// <summary>SHP (karar; tasarım §11.5): FM'in maç formu işareti — renkli kare içinde koyu sembol. Uçlar: maç formu Fitness.SharpFrom (90) ve üstü yeşil kutuda ✓ (Sharp),
        /// Fitness.SharpLackingBelow'un (40) altı kırmızı kutuda — (Lacking sharpness). Arası hep ÇİFT OK: son 7 günde yükseldiyse yukarı (Gaining sharpness), düştüyse aşağı (Losing sharpness;
        /// yön Fitness.StateOf — maç formu günlüğünden); kutunun rengi seviyeden: 75 ve üstü açık yeşil, 60 ve üstü sarı, altı turuncu. Üstüne gelince etikette (HoverCell) yalnız durumun adı — yüzde ve değişim yazılmaz (gizli rakam).</summary>
        internal static Column SharpCol(List<Player> rows, string label = "Match sharpness")
        {
            var c = new Column { name = "shp", title = "SHP", width = 44, resizable = false }; CenterHeader(c);
            c.makeCell = () =>
            {
                var w = new VisualElement(); w.AddToClassList("icon-cell");
                var box = new VisualElement(); box.AddToClassList("shp-box"); box.generateVisualContent += DrawSharp; w.Add(box);
                HoverCell(w);
                return w;
            };
            c.bindCell = (e, i) =>
            {
                var p = rows[i]; int v = Math.Max(0, Math.Min(100, p.Sharpness));
                int today = GameBootstrap.Instance.World.Calendar.DayIndex;
                var st = Fitness.StateOf(p, today);
                var box = e[0]; box.userData = st; box.style.backgroundColor = SharpColor(v); box.MarkDirtyRepaint();
                e.userData = $"{label}: {Fitness.SharpStateText(st)}";   // yalnız durum: yüzde ve değişim gizli rakamdır, etikette yazılmaz
            };
            return c;
        }

        /// <summary>SHP kutusunun rengi: SharpFrom ve üstü yeşil, 75 ve üstü açık yeşil, 60 ve üstü sarı, SharpLackingBelow ve üstü turuncu, altı kırmızı (FitnessColor ile aynı basamaklar).</summary>
        private static UnityEngine.Color SharpColor(int v) => FitnessColor(v);

        /// <summary>SHP sembolü (Painter2D, koyu, yuvarlak uçlu çizgi): ✓ · — · çift ok yukarı · çift ok aşağı. Kutunun rengi bindCell'de.</summary>
        private static void DrawSharp(MeshGenerationContext ctx)
        {
            var el = ctx.visualElement; var p = ctx.painter2D;
            float s = el.resolvedStyle.width, h = el.resolvedStyle.height;
            if (float.IsNaN(s) || s <= 0 || float.IsNaN(h) || h <= 0) return;
            if (!(el.userData is Fitness.SharpState st)) return;
            UnityEngine.Vector2 V(float x, float y) => new UnityEngine.Vector2(x * s, y * h);
            p.strokeColor = new UnityEngine.Color(0.10f, 0.11f, 0.14f); p.lineWidth = Math.Max(1.6f, s * 0.14f); p.lineCap = LineCap.Round; p.lineJoin = LineJoin.Round;
            switch (st)
            {
                case Fitness.SharpState.Sharp:
                    p.BeginPath(); p.MoveTo(V(0.25f, 0.52f)); p.LineTo(V(0.43f, 0.70f)); p.LineTo(V(0.76f, 0.33f)); p.Stroke(); break;
                case Fitness.SharpState.Lacking:
                    p.BeginPath(); p.MoveTo(V(0.27f, 0.5f)); p.LineTo(V(0.73f, 0.5f)); p.Stroke(); break;
                default:
                    bool up = st == Fitness.SharpState.Gaining; float d = up ? -1f : 1f;   // ok ucu yukarı ya da aşağı
                    foreach (float y in new[] { 0.36f, 0.62f })
                    {
                        float yc = up ? y : 1f - y;
                        p.BeginPath(); p.MoveTo(V(0.28f, yc - d * 0.10f)); p.LineTo(V(0.5f, yc + d * 0.10f)); p.LineTo(V(0.72f, yc - d * 0.10f)); p.Stroke();
                    }
                    break;
            }
        }

        /// <summary>CON (Squad, Tactics ve maç ekranı listeleri) — FM'deki gibi ÇUBUKLU GÖSTERGE (karar): ince çerçeveli kutuda CondBars (8) dikey çubuk, hepsi aynı boy. Dolu çubuk sayısı = yuvarla(kondisyon / 12,5), en az bir;
        /// dolu çubukların HEPSİ seviyenin rengindedir (BarsColor: %90+ parlak yeşil, %75+ sarı-yeşil, %60+ sarı, %40+ turuncu, altı kırmızı)
        /// (FM'in işareti), boş çubuklar koyudur. Sakat oyuncuda kutunun yerine artı işareti çıkar (DrawPie). Üstüne gelince etikette (HoverCell) kondisyonun sözü — yüzde yazılmaz (gizli rakam). SHP sembollüdür (SharpCol).
        /// Gösterge bütün listelerde AYNI BOYDADIR (karar): kutu 48,3 × 14,7 px, sütun CondColWidth (58,8 px) — MainShell.uss .cond-box / .cond-bars.</summary>
        internal static Column ConditionCol(List<Player> rows, Func<Player, int> value, string label = "Condition")
        {
            var c = new Column { name = "con", title = "CON", width = CondColWidth, resizable = false }; CenterHeader(c);
            c.makeCell = () =>
            {
                var w = new VisualElement(); w.AddToClassList("icon-cell");
                var box = new VisualElement(); box.AddToClassList("cond-box");
                var bars = new VisualElement(); bars.AddToClassList("cond-bars"); bars.generateVisualContent += DrawBars; box.Add(bars);
                w.Add(box);
                var d = new VisualElement(); d.AddToClassList("dot"); d.generateVisualContent += DrawPie; w.Add(d);
                HoverCell(w);
                return w;
            };
            c.bindCell = (e, i) =>
            {
                var p = rows[i]; int v = value(p);
                bool cross = p.Injury != null;   // sakat: çubukların yerine artı işareti (hafif turuncu, orta/ağır kırmızı); enjeksiyon hakkı varsa beyaz halka
                bool shot = cross && Injuries.InjectionMatch(GameBootstrap.Instance.World, p) != null;
                e[0].style.display = cross ? DisplayStyle.None : DisplayStyle.Flex;
                e[1].style.display = cross ? DisplayStyle.Flex : DisplayStyle.None;
                var bars = e[0][0]; bars.userData = v; bars.MarkDirtyRepaint();
                e[1].userData = cross ? (p.Injury.Severity <= InjurySeverity.Light ? (shot ? InjuredLightShot : InjuredLight) : (shot ? InjuredHeavyShot : InjuredHeavy)) : v; e[1].MarkDirtyRepaint();
                e.userData = cross ? $"Injured — {p.Injury.Name}, {Injuries.OutFor(p.Injury, GameBootstrap.Instance.World.Calendar.Today)} · condition {Fitness.ConditionText(v).ToLowerInvariant()}" + (shot ? "\n" + Injuries.InjectionHint() : "")
                                  : $"{label}: {Fitness.ConditionText(v)}";
            };
            return c;
        }

        public const int CondBars = 8;
        /// <summary>CON sütununun eni (px) — bütün listelerde aynı.</summary>
        public const float CondColWidth = 58.8f;
        /// <summary>Çubuklu göstergenin rengi: pasta dairenin sınıfları (FitnessColor), en üst sınıf (%90+) parlak yeşil (Page.AttrNumHigh).</summary>
        private static UnityEngine.Color BarsColor(int v) => v >= 90 ? AttrNumHigh : FitnessColor(v);

        /// <summary>Çubuklu gösterge çizimi (Painter2D): CondBars eşit aralıklı, aynı boy dikey çubuk — dolu olanlar seviyenin renginde, boşlar koyu.</summary>
        private static void DrawBars(MeshGenerationContext ctx)
        {
            var el = ctx.visualElement; var p = ctx.painter2D;
            float w = el.resolvedStyle.width, h = el.resolvedStyle.height;
            if (float.IsNaN(w) || w <= 0 || float.IsNaN(h) || h <= 0) return;
            int v = Math.Max(0, Math.Min(100, el.userData is int iv ? iv : 0));
            int filled = Math.Max(1, Math.Min(CondBars, (int)Math.Round(v / (100.0 / CondBars))));
            var color = BarsColor(v); var empty = new UnityEngine.Color(0.24f, 0.25f, 0.32f);
            float pitch = w / CondBars, bw = pitch * 2f / 3f, x0 = (pitch - bw) / 2f;
            for (int i = 0; i < CondBars; i++)
            {
                float x = x0 + i * pitch, bh = h, y = 0f;
                p.fillColor = i < filled ? color : empty;
                p.BeginPath();
                p.MoveTo(new UnityEngine.Vector2(x, y)); p.LineTo(new UnityEngine.Vector2(x + bw, y));
                p.LineTo(new UnityEngine.Vector2(x + bw, y + bh)); p.LineTo(new UnityEngine.Vector2(x, y + bh));
                p.ClosePath(); p.Fill();
            }
        }

        public const int PieSegments = 6;
        private const int InjuredHeavy = -1, InjuredLight = -2, InjuredHeavyShot = -3, InjuredLightShot = -4;   // Shot: enjeksiyonla oynayabilir (beyaz halka)

        /// <summary>Pasta daire çizimi (Painter2D): koyu tam daire, üstüne değer kadar dilim (renk FitnessColor), çevrede 1 px aynı renkte halka.</summary>
        private static void DrawPie(MeshGenerationContext ctx)
        {
            var el = ctx.visualElement; var p = ctx.painter2D;
            float w = el.resolvedStyle.width, h = el.resolvedStyle.height;
            if (float.IsNaN(w) || w <= 0) return;
            int raw = el.userData is int iv ? iv : 0;
            var center = new UnityEngine.Vector2(w / 2f, h / 2f); float r = Math.Min(w, h) / 2f;
            if (raw < 0)
            {
                // Sakat: dolu daire + beyaz artı (FM'in sağlık işareti); enjeksiyon hakkı varsa çevrede beyaz halka
                bool light = raw == InjuredLight || raw == InjuredLightShot, shot = raw == InjuredHeavyShot || raw == InjuredLightShot;
                p.fillColor = light ? new UnityEngine.Color(1.00f, 0.62f, 0.25f) : new UnityEngine.Color(1.00f, 0.36f, 0.36f);   // FM'in mercan kırmızısı; hafif sakatlık turuncu
                float rr = shot ? r - 2.2f : r;
                p.BeginPath(); p.Arc(center, rr, 0f, 360f); p.ClosePath(); p.Fill();
                if (shot) { p.strokeColor = UnityEngine.Color.white; p.lineWidth = 1.6f; p.BeginPath(); p.Arc(center, r - 0.8f, 0f, 360f); p.ClosePath(); p.Stroke(); }
                p.strokeColor = UnityEngine.Color.white; p.lineWidth = Math.Max(2f, rr * 0.34f); p.lineCap = LineCap.Butt;
                float a = rr * 0.55f;
                p.BeginPath(); p.MoveTo(new UnityEngine.Vector2(center.x - a, center.y)); p.LineTo(new UnityEngine.Vector2(center.x + a, center.y)); p.Stroke();
                p.BeginPath(); p.MoveTo(new UnityEngine.Vector2(center.x, center.y - a)); p.LineTo(new UnityEngine.Vector2(center.x, center.y + a)); p.Stroke();
                return;
            }
            int v = Math.Max(0, Math.Min(100, raw));
            var color = FitnessColor(v);
            // boş zemin
            p.fillColor = new UnityEngine.Color(0.16f, 0.17f, 0.21f);
            p.BeginPath(); p.Arc(center, r, 0f, 360f); p.ClosePath(); p.Fill();
            // dolu dilimler: saat 12'den (−90°) saat yönünde
            int filled = Math.Max(1, (int)Math.Round(v / (100.0 / PieSegments)));
            float sweep = 360f * filled / PieSegments;
            p.fillColor = color;
            p.BeginPath();
            if (filled >= PieSegments) p.Arc(center, r, 0f, 360f);
            else { p.MoveTo(center); p.Arc(center, r, -90f, -90f + sweep); p.LineTo(center); }
            p.ClosePath(); p.Fill();
            // çevre halkası
            p.strokeColor = new UnityEngine.Color(color.r, color.g, color.b, 0.75f); p.lineWidth = 1.2f;
            p.BeginPath(); p.Arc(center, r - 0.6f, 0f, 360f); p.ClosePath(); p.Stroke();
        }

        /// <summary>MOR sütunu (FM göstergesi): renkli daire içinde koyu ok; ok morale göre döner — Superb kuzey, Very Good kuzey-kuzeydoğu, Good kuzeydoğu, Okay doğu, Poor güneydoğu,
        /// Very Poor güney; renk yeşil → sarı-yeşil → sarı → turuncu → kırmızı. Metin üstüne gelince etikette (HoverCell).</summary>
        internal static Column MoraleCol(List<Player> rows)
        {
            var c = new Column { name = "mor", title = "MOR", width = 44, resizable = false }; CenterHeader(c);
            c.makeCell = () =>
            {
                var w = new VisualElement(); w.AddToClassList("icon-cell");
                var circle = new VisualElement(); circle.AddToClassList("morale-dot");
                var arrow = new VisualElement(); arrow.AddToClassList("morale-arrow"); arrow.generateVisualContent += DrawArrow; circle.Add(arrow);
                w.Add(circle);
                HoverCell(w);
                return w;
            };
            c.bindCell = (e, i) =>
            {
                var m = rows[i].Morale;
                var circle = e[0]; var arrow = circle[0];
                circle.style.backgroundColor = MoraleColor(m);
                arrow.style.rotate = new Rotate(MoraleAngle(m));
                e.userData = $"Morale: {MoraleText(m)}";
            };
            return c;
        }

        /// <summary>Kuzeyi gösteren ok (FM'in yön oku): 20×20 kutuda uç (10,3), sağ taban (16,16), çentik (10,13), sol taban (4,16); koyu dolgu.</summary>
        private static void DrawArrow(MeshGenerationContext ctx)
        {
            var p = ctx.painter2D; float w = ctx.visualElement.resolvedStyle.width, h = ctx.visualElement.resolvedStyle.height;
            if (float.IsNaN(w) || w <= 0) return;
            float sx = w / 20f, sy = h / 20f;   // 20×20 birim kutu; ok daireden küçük (uç 4,5 · taban 15)
            p.fillColor = new UnityEngine.Color(0.10f, 0.11f, 0.14f);
            p.BeginPath();
            p.MoveTo(new UnityEngine.Vector2(10 * sx, 4.5f * sy));
            p.LineTo(new UnityEngine.Vector2(14.5f * sx, 15 * sy));
            p.LineTo(new UnityEngine.Vector2(10 * sx, 12.5f * sy));
            p.LineTo(new UnityEngine.Vector2(5.5f * sx, 15 * sy));
            p.ClosePath();
            p.Fill();
        }

        internal static float MoraleAngle(Morale m) => m switch { Morale.Superb => 0f, Morale.VeryGood => 25f, Morale.Good => 50f, Morale.Okay => 90f, Morale.Poor => 135f, _ => 180f };
        internal static UnityEngine.Color MoraleColor(Morale m) => m switch
        {
            Morale.Superb => new UnityEngine.Color(0.30f, 0.85f, 0.39f), Morale.VeryGood => new UnityEngine.Color(0.36f, 0.80f, 0.36f),
            Morale.Good => new UnityEngine.Color(0.64f, 0.84f, 0.30f), Morale.Okay => new UnityEngine.Color(0.90f, 0.82f, 0.25f),
            Morale.Poor => new UnityEngine.Color(0.93f, 0.55f, 0.20f), _ => new UnityEngine.Color(0.90f, 0.28f, 0.28f)
        };

        /// <summary>LAST 5 GAMES: 5 küçük çubuk (yükseklik = maç puanı); maç yoksa soluk.</summary>
        internal static Column Last5Col(List<Player> rows, float width = 104, string title = "LAST 5 GAMES")
        {
            var c = new Column { name = "l5", title = title, width = width, resizable = false }; CenterHeader(c);
            c.makeCell = () =>
            {
                var w = new VisualElement(); w.AddToClassList("last5");
                for (int k = 0; k < 5; k++) { var b = new VisualElement(); b.AddToClassList("bar"); w.Add(b); }
                return w;
            };
            c.bindCell = (e, i) =>
            {
                var r = rows[i].RecentRatings;
                var last = r.Skip(Math.Max(0, r.Count - 5)).ToList();
                for (int k = 0; k < 5; k++)
                {
                    var b = e[k];
                    if (k < last.Count)
                    {
                        double rt = last[k];
                        b.style.height = 3f + (float)(Math.Max(0, Math.Min(10, rt)) / 10.0) * 13f;
                        b.RemoveFromClassList("empty");
                        b.EnableInClassList("good", rt >= 7.0); b.EnableInClassList("bad", rt < 6.0);
                    }
                    else { b.style.height = 3f; b.AddToClassList("empty"); b.RemoveFromClassList("good"); b.RemoveFromClassList("bad"); }
                }
                e.tooltip = last.Count == 0 ? "No matches yet" : string.Join("  ", last.Select(x => x.ToString("0.0")));
            };
            return c;
        }

        internal static MultiColumnListView MakeList(List<Player> items, Columns cols, bool openOnClick = true, float rowHeight = 26, bool menu = true)
        {
            var lv = new MultiColumnListView(cols)
            {
                itemsSource = items,
                fixedItemHeight = rowHeight,
                showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly,
                selectionType = SelectionType.Single,
                sortingMode = ColumnSortingMode.None,
            };
            lv.style.flexGrow = 1;
            FixHeader(lv);
            if (menu) PlayerMenu.AttachList(lv);   // satırın her yerinde sağ tık: oyuncu menüsü (Tactics listeleri kendi sağ tıkıyla kadro dışı bırakır — menu: false)
            // Satıra tıklama → oyuncu sayfası (liste yeniden çizileceği için olay dışında, bir sonraki karede)
            if (openOnClick)
                lv.selectionChanged += objs =>
                {
                    var p = objs.OfType<Player>().FirstOrDefault();
                    if (p != null) lv.schedule.Execute(() => { if (UIShell.Instance.PopupOpen) { lv.ClearSelection(); return; } OpenPlayer(p); });   // ada sağ tık seçimi değiştirdiyse menü açık kalır, sayfa açılmaz
                };
            return lv;
        }

        /// <summary>
        /// Başlık satırı: Unity'nin varsayılan başlık stili yazıyı hücrenin altına yaslar ve USS ile ezilemiyor (özgüllük/inline);
        /// başlık kurulunca (ilk yerleşimden sonra) satır yüksekliğini sabitleyip başlık öğelerine inline stil ile dikey ortalama uygularız.
        /// </summary>
        internal static void FixHeader(MultiColumnListView lv)
        {
            const float H = 28f;
            void Apply()
            {
                foreach (var h in lv.Query(className: "unity-multi-column-header").ToList()) { h.style.height = H; h.style.minHeight = H; }
                foreach (var col in lv.Query(className: "unity-multi-column-header__column").ToList())
                {
                    col.style.height = H; col.style.minHeight = H; col.style.paddingTop = 0; col.style.paddingBottom = 0;
                    col.style.flexDirection = FlexDirection.Column; col.style.justifyContent = Justify.Center; col.style.alignItems = Align.Stretch;
                }
                foreach (var c in lv.Query(className: "unity-multi-column-header__column__content").ToList())
                {
                    // İçerik: başlık + (sıralanabilir sütunda) sıralama oku. Sütun düzeninde ok başlığı aşağı itiyordu → satır düzeni, ok mutlak konumda
                    c.style.position = UnityEngine.UIElements.Position.Relative; c.style.top = 0; c.style.bottom = 0; c.style.height = Length.Percent(100); c.style.flexGrow = 1;
                    c.style.marginTop = 0; c.style.marginBottom = 0; c.style.paddingTop = 0; c.style.paddingBottom = 0;
                    c.style.flexDirection = FlexDirection.Row; c.style.justifyContent = Justify.FlexStart; c.style.alignItems = Align.Center;
                }
                foreach (var si in lv.Query(className: "unity-multi-column-header__column__sort-indicator").ToList())
                {
                    si.style.position = UnityEngine.UIElements.Position.Absolute; si.style.right = 2; si.style.top = 0; si.style.bottom = 0;
                    si.style.height = Length.Percent(100); si.style.width = 14; si.style.marginTop = 0; si.style.marginBottom = 0; si.style.paddingTop = 0; si.style.paddingBottom = 0;
                    si.style.unityTextAlign = UnityEngine.TextAnchor.MiddleCenter; si.style.fontSize = 10;
                }
                foreach (var d in lv.Query(className: "unity-multi-column-header__column__default-content").ToList())
                {
                    d.style.height = Length.Percent(100); d.style.flexGrow = 1; d.style.marginTop = 0; d.style.marginBottom = 0; d.style.paddingTop = 0; d.style.paddingBottom = 0;
                    d.style.flexDirection = FlexDirection.Row; d.style.alignItems = Align.Center; d.style.justifyContent = Justify.FlexStart;
                }
                foreach (var t in lv.Query<Label>(className: "unity-multi-column-header__column__title").ToList())
                {
                    t.style.height = Length.Percent(100); t.style.flexGrow = 1; t.style.marginTop = 0; t.style.marginBottom = 0; t.style.paddingTop = 0; t.style.paddingBottom = 0;
                    t.style.unityTextAlign = UnityEngine.TextAnchor.MiddleLeft;
                }
                foreach (var t in lv.Query<Label>(className: "hdr-cell").ToList())
                {
                    bool num = t.ClassListContains("num");
                    t.style.height = Length.Percent(100); t.style.flexGrow = 1; t.style.marginTop = 0; t.style.marginBottom = 0; t.style.paddingTop = 0; t.style.paddingBottom = 0;
                    t.style.paddingLeft = num ? 0 : 6; t.style.paddingRight = 0;
                    t.style.unityTextAlign = num ? UnityEngine.TextAnchor.MiddleCenter : UnityEngine.TextAnchor.MiddleLeft;
                }
                foreach (var i in lv.Query(className: "unity-multi-column-header__column__icon").ToList()) i.style.display = DisplayStyle.None;
            }
            lv.RegisterCallback<GeometryChangedEvent>(_ => Apply());
            lv.schedule.Execute(Apply).ExecuteLater(0);
        }
    }

    /// <summary>
    /// Başka bir kulübün sayfası (menüde yok): puan tablosunda / fikstürde takıma tıklayınca açılır, ‹ ile geri.
    /// Sekmeler: Overview · All Players · U21 (altyapısı varsa) · Fixtures (Registration yok). Quick Pick yok (AI kulüp kendi seçer; görüntü için otomatik dizilir).
    /// Fixtures: o kulübün fikstürü (SchedulePage.FillFixtures — kendi Schedule sayfamla aynı liste, o kulübe göre) — oyunda maçı olan her kulüpte:
    /// Premier League ve Championship kulüpleri (lig + kupalar), Avrupa kupasındaki yabancı kulüpler (yalnız kupa maçları; ligleri oynanmaz).
    /// </summary>
    public sealed class ClubSquadPage : SquadPage
    {
        private readonly Club _club;
        public ClubSquadPage(Club club) { _club = club; }
        public override string Id => "club";
        public override string Title => _club.Name;
        public override IReadOnlyList<string> Tabs
        {
            get
            {
                var t = new List<string> { "Overview" };
                if (LastMatchOf(World, _club) != null) t.Add("Tactics");   // son maçın dizilişi (maç özeti olan oynanmış maç)
                t.Add("All Players");
                if (_club.YouthPlayerIds.Count > 0) t.Add("U21");
                if (World.MatchesOf(_club.Id).Any()) t.Add("Fixtures");   // oyunda maçı olan kulüp (ligi oynanan: Premier League, Championship; Avrupa kupasındaki yabancı kulüp: kupa maçları)
                return t;
            }
        }
        protected override Club TargetClub => _club;
        protected override bool IsMine => false;
    }
}
