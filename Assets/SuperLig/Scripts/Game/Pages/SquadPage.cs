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
    /// PKD · INF · NAME · POSITION · CA · PA · CON · SHP · MORALE · PLAYING TIME HAPPINESS · LAST 5 GAMES · AV 5 (son 5 maç ort.) · APPS · GLS · AST · AV RAT.
    /// OVR ve EA'nın 6 özeti gösterilmez; CA/PA yıldızı OVR/potansiyelden türetilir (StarRating).
    /// Ham nitelikler burada değil, oyuncu sayfasında (satıra tıkla). Yalnızca KENDİ kulübümüz gösterilir (karar 2026-09-12);
    /// diğer kulüplerin kadrosu puan tablosunda takıma tıklayınca açılır (ClubSquadPage, bu sınıftan türer).
    /// </summary>
    public class SquadPage : Page
    {
        public override string Id => "squad";
        public override string Title => "Squad";
        public override string Icon => "👕";
        public override IReadOnlyList<string> Tabs => new[] { "Overview", "Squad Planner", "Registration", "All Players", "U21" };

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
            k["inf"] = p => (p.Injured ? 2 : 0) + (p.BanMatches > 0 ? 1 : 0);
            k["con"] = p => p.Condition; k["shp"] = p => p.Sharpness; k["mor"] = p => p.MoralePts; k["hap"] = p => (int)p.PlayingTimeHappiness;
            k["l5"] = p => p.AvgRatingLast(5); k["l5av"] = p => p.AvgRatingLast(5); k["apps"] = p => p.Apps; k["gls"] = p => p.Goals; k["ast"] = p => p.Assists; k["avr"] = p => p.AvgRating;
            k["h"] = p => p.HeightCm; k["w"] = p => p.WeightKg; k["foot"] = p => (int)p.PreferredFoot;
            return k;
        }

        public override VisualElement Build(string tab)
        {
            var club = TargetClub;
            var root = new VisualElement(); root.AddToClassList("page");
            root.Add(HeaderRow(club));

            // U21 sekmesi: altyapı kadrosu (A takımından ayrı liste; draft kapanışında kurulur)
            if (tab == "U21")
            {
                var youth = _filter.Apply(World.YouthOf(club).OrderBy(p => p.Position).ThenByDescending(p => p.Ovr).ThenBy(p => p.Name));
                if (youth.Count == 0 && _filter.Active) root.Add(Placeholder("No U21 player matches the filter."));
                else if (youth.Count == 0) root.Add(Placeholder(IsMine ? "The U21 academy is formed when the draft closes — 25 youngsters across every position, their level set by your U21 budget share." : "No U21 squad."));
                else
                {
                    var note = Muted($"{youth.Count} players aged {youth.Min(p => p.Age)}–{youth.Max(p => p.Age)} · trained by the club, not part of the first-team squad or wage bill" + (IsMine ? " · FIRST TEAM ▲ promotes a player (his wage joins the bill); first-team players aged 21 or under can be sent down from All Players" : ""));
                    note.style.marginBottom = 6; root.Add(note);
                    root.Add(AllPlayersTable(youth, null, IsMine ? SquadMoveCol(youth, false) : null));
                }
                return root;
            }

            var players = World.PlayersOf(club).ToList();
            if (players.Count == 0)
            {
                root.Add(Placeholder(IsMine ? "Squad is empty — the initial draft has not been held yet." : "No players."));
                return root;
            }

            // İlk açılışta kadro seçimi yoksa otomatik seç (4-2-3-1 şablonu, OVR'a göre). Quick Pick düğmesi yeniler.
            // İnsan kulübü (kendi kulübüm): KOMUTLA — yerel atama durum özetini host'tan ayırıp yeniden eşitleme fırtınası yaratıyordu; yapay zekâ kulübü: yalnız görüntü (özete girmez)
            if (club.Lineup == null && players.Count >= 11)
            {
                if (!club.IsHuman) club.Lineup = Lineup.AutoPick(World, club);
                else if (club.Id == MyClub?.Id && !Session.MatchReady(Boot.LocalSeat)) Boot.Send(new LineupCommand { Op = LineupOp.AutoPick });
            }

            var rows = _filter.Apply(players.OrderBy(p => SlotOrder(club.Lineup, p)).ThenByDescending(p => p.Ovr).ThenBy(p => p.Name));   // FILTER penceresi süzer (Squad Planner süzülmez: plan bütün kadroyu okur)
            if (rows.Count == 0 && tab != "Squad Planner") { root.Add(Placeholder("No player matches the filter.")); return root; }
            switch (tab)
            {
                case "All Players": root.Add(AllPlayersTable(rows, club.Lineup, IsMine ? SquadMoveCol(rows, true) : null)); break;
                case "Squad Planner": root.Add(PlannerTab(players)); break;
                case "Registration": root.Add(Placeholder("Registration — league/cup squad registration (once the rules are set).")); break;
                default: root.Add(SelectionInfoTable(rows, club.Lineup)); break;
            }
            return root;
        }

        // ---- Üst şerit: kendi kulübümüzde PLAYERS + bilgi + Quick Pick/Filter; başka kulüpte geri + kulüp adı ----
        private VisualElement HeaderRow(Club club)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("tools");
            string info = $"{club.PlayerIds.Count} players" + (club.YouthPlayerIds.Count > 0 ? $" + {club.YouthPlayerIds.Count} U21" : "") + $" · {club.Country} · {club.LeagueName}" +
                          (club.IsHuman ? (club.PlayerIds.Count == 0 ? " · squad filled by the draft" : "") : $" · Tier: {club.Tier}");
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
                var quick = new Button(() => { Boot.Send(new LineupCommand { Op = LineupOp.AutoPick }); UIShell.Instance.Rebuild(); }) { text = "Quick Pick", tooltip = "Strongest eleven for the current formation (the Squad Planner's Best XI solver; fit players only, condition below 75 marks a player down) + 9 substitutes by ability" };
                quick.AddToClassList("tool-btn");
                quick.SetEnabled(club.PlayerIds.Count >= 11);
                row.Add(quick);
            }
            row.Add(_filter.MakeButton(() => UIShell.Instance.Rebuild()));   // FILTER penceresi
            return row;
        }

        /// <summary>Sıralama anahtarı: ilk 11 şablon sırasıyla, sonra S1…S9, sonra kadro dışı.</summary>
        private static int SlotOrder(Lineup lu, Player p)
        {
            if (lu == null) return 999;
            return Lineup.Order(lu.SlotOf(p.Id));   // kaleci, defans, DM, orta, AM, forvet; S1…S9; kadro dışı
        }

        // ---- Overview: FM "Selection Info" görünümü ----
        private VisualElement SelectionInfoTable(List<Player> rows, Lineup lu)
        {
            var keys = SquadKeys(lu); PlayerCols.Apply(rows, keys, _sort);   // seçili sıralama yeniden çizimde korunur
            var cols = new Columns();
            cols.Add(SlotCol(rows, lu));
            cols.Add(InfCol(rows));
            cols.Add(TextCol(rows, "name", "NAME", 190, p => p.Name));
            cols.Add(TextCol(rows, "pos", "POSITION", 120, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(PlayerCols.Ca(rows));
            cols.Add(PlayerCols.Pa(rows));
            cols.Add(TextCol(rows, "val", "VALUE €", 74, p => Money.Plain(p.Value), p => "num", center: true));   // € yalnız başlıkta (listelerde ortak kural)
            cols.Add(IconCol(rows, "con", "CON", p => p.Condition, "Condition"));
            cols.Add(IconCol(rows, "shp", "SHP", p => p.Sharpness, "Match sharpness"));
            cols.Add(MoraleCol(rows));
            cols.Add(TextCol(rows, "hap", "PLAYING TIME HAPPINESS", 150, p => HappinessText(p.PlayingTimeHappiness), p => HappinessClass(p.PlayingTimeHappiness)));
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
            var left = Widget("POSITION COVERAGE", out var lb, 0f); left.style.width = 340; left.style.flexShrink = 0; left.style.alignSelf = Align.FlexStart;
            lb.Add(CoverageBox(null, () => players, 400, null, null, TargetClub));   // sağ üstte görünüm: ortalama kapsama / Best XI (etkin taktiğin dizilişi)
            root.Add(left);
            var right = new VisualElement(); right.style.flexGrow = 1; right.style.flexBasis = 0; right.style.minWidth = 0; right.style.alignSelf = Align.Stretch;
            var entries = SuperLig.Core.Rating.SquadCoverage.Compute(players);
            // "+N more" ile seçilen rol: saha yerine o rolün tam listesi, üstte ‹ BACK TO PLAN
            var sel = _plannerRole == null ? null : entries.FirstOrDefault(x => x.Role.Code == _plannerRole);
            if (sel != null) { right.Add(RoleList(sel)); root.Add(right); return root; }
            var pitch = new VisualElement(); pitch.AddToClassList("sp-pitch");   // boy: sayfanın kalanı (flex-grow), en az 820 px
            var xiCol = BestXiWidget(TargetClub, players);   // sağda: seçili dizilişin Best XI'i (yıldız toplamı en büyük atama)
            foreach (var cls in new[] { "tac-half", "tac-circle", "tac-box-top", "tac-box-bottom", "tac-six-top", "tac-six-bottom" }) { var l = new VisualElement { pickingMode = PickingMode.Ignore }; l.AddToClassList(cls); pitch.Add(l); }
            float[] rowY = { 8.5f, 25.1f, 41.7f, 58.3f, 74.9f, 91.5f };   // ST · AM · M · WB/DM · D · GK (kale altta — küçük plan ve Tactics ile aynı yön); saha sayfanın kalan boyunu alır
            float[] colX = { 15f, 50f, 85f };                     // sol · orta · sağ (saha 900 px: kartlar 240 px, aralarında ~60 px)
            foreach (var e in entries)
            {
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
                if (e.Count == 0) { var none = new Label("nobody"); none.AddToClassList("sp-none"); card.Add(none); }
                const int MaxRows = 4; int shown = 0;   // 5 satır sıkışık görünüyordu
                foreach (var x in e.Players)
                {
                    if (shown >= MaxRows) break;
                    var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("sp-row");
                    var ord = new Label(Ordinal(shown + 1)); ord.AddToClassList("sp-ord"); row.Add(ord);
                    var name = new Label(x.player.Name); name.AddToClassList("sp-name"); name.AddToClassList("link"); var pp = x.player; name.RegisterCallback<ClickEvent>(_ => OpenPlayer(pp)); row.Add(name);
                    var fam = new Label(x.rating >= 20 ? "N" : x.rating >= 15 ? "A" : "C"); fam.AddToClassList("sp-fam"); fam.tooltip = x.rating >= 20 ? "natural" : x.rating >= 15 ? "accomplished" : "competent"; row.Add(fam);
                    var st = MakeStars(x.stars, false, 7, x.starsHigh > x.stars + 1e-9 ? x.starsHigh : -1); st.AddToClassList("sp-stars"); row.Add(st);
                    card.Add(row); shown++;
                }
                if (e.Players.Count > MaxRows)
                {
                    // "+N more": üstüne gelince altı çizili, tıklayınca o roldeki herkesin listesi (ROLE penceresi)
                    string moreTxt = $"+{e.Players.Count - MaxRows} more"; var ee = e;
                    var more = new Label(moreTxt); more.AddToClassList("sp-more"); more.AddToClassList("link"); more.tooltip = "Everyone who can play here";
                    more.RegisterCallback<MouseEnterEvent>(_ => more.text = $"<u>{moreTxt}</u>"); more.RegisterCallback<MouseLeaveEvent>(_ => more.text = moreTxt);
                    more.RegisterCallback<ClickEvent>(_ => { _plannerRole = ee.Role.Code; UIShell.Instance.Rebuild(); });   // saha yerine rol listesi (aynı alanda)
                    card.Add(more);
                }
                pitch.Add(card);
            }
            right.Add(pitch);
            root.Add(right);
            root.Add(xiCol);
            return root;
        }

        private string _plannerRole;   // Squad Planner'da "+N more" ile açılan rol (null = saha)
        private string _xiFormation;   // Best XI kutusunda seçili diziliş (null = etkin taktiğin dizilişi; sayfa yeniden kurulunca korunur)

        /// <summary>BEST XI kutusu (Squad Planner'ın sağında, POSITION COVERAGE ile aynı ende): üstte diziliş listesi (varsayılan etkin taktiğin dizilişi), altında toplam / ortalama yıldız, küçük saha —
        /// 11 yerde kart (yer kodu mevki grubunun rengiyle, soyad, yerdeki yıldız, altında "↳ o olmazsa yerine gelen"); sakat / cezalı kırmızı çerçeveli. Dağılım `Rating.BestXi.Solve`: yıldız toplamı en büyük
        /// atama (Quick Pick'in sıralı doldurmasından iyi ya da eşit). Altta dışarıda kalan en iyi üç ve (kendi kulübümde) USE IN TACTIC n: oynayabilenlerle yeniden çözülüp etkin taktiğe yazılır (LineupOp.Restore, yedekler OVR'a göre).</summary>
        private VisualElement BestXiWidget(Club club, List<Player> players)
        {
            var w = Widget("BEST XI", out var body, 0f); w.style.width = 560; w.style.flexShrink = 0; w.style.alignSelf = Align.FlexStart; w.style.marginLeft = 10; w.style.marginRight = 0;   // geniş ve uzun: 540 px'lik sahada 84 px kartlar, satır aralığı ~125 px (340 px'lik planda kartlar üst üste biniyordu)
            if (players.Count < 11) { body.Add(Muted("Needs at least 11 players.")); return w; }
            var names = Lineup.Formations.Select(f => f.name).ToList();
            string cur = _xiFormation ?? (club.Tactic?.Lineup != null && names.Contains(club.Tactic.Lineup.FormationName) ? club.Tactic.Lineup.FormationName : (club.Lineup != null && names.Contains(club.Lineup.FormationName) ? club.Lineup.FormationName : Lineup.DefaultFormation));
            if (!names.Contains(cur)) cur = Lineup.DefaultFormation;
            var dd = new DropdownField(names, names.IndexOf(cur)) { tooltip = "Formation — the eleven below is the strongest line-up the squad can field in this shape" }; dd.AddToClassList("years-dd"); dd.AddToClassList("tac-dd");
            dd.RegisterValueChangedCallback(e => { _xiFormation = e.newValue; UIShell.Instance.Rebuild(); });
            body.Add(dd);
            var r = SuperLig.Core.Rating.BestXi.Solve(players, cur);
            var sum = new Label($"{r.TotalStars:0.#}★ in total  ·  {r.AverageStars:0.00}★ per player" + (r.Filled < 11 ? $"  ·  {11 - r.Filled} empty" : "")); sum.AddToClassList("sp-xi-sum");
            sum.tooltip = "Every player is tried in every position of the formation and the eleven with the highest total of stars at their positions is chosen (a full assignment, not position by position — a player who is the best in two places goes where the team gains more). Injured and suspended players are included in the plan.";
            body.Add(sum);
            var pitch = new VisualElement { pickingMode = PickingMode.Ignore }; pitch.AddToClassList("cov-pitch"); pitch.style.height = 760;
            foreach (var cls in new[] { "tac-half", "tac-circle", "tac-box-top", "tac-box-bottom", "tac-six-top", "tac-six-bottom" }) { var l = new VisualElement { pickingMode = PickingMode.Ignore }; l.AddToClassList(cls); pitch.Add(l); }
            float[] rowY = { 9f, 25.5f, 42f, 58.5f, 75f, 91f }; float[] colX = { 10f, 30f, 50f, 70f, 90f };
            var xs = TacticsPage.SpreadX(r.Picks.Select(pk => pk.Slot));
            string Sur(Player p) { if (p == null) return "—"; int i = p.Name.LastIndexOf(' '); return i < 0 ? p.Name : p.Name.Substring(i + 1); }
            foreach (var pk in r.Picks)
            {
                var slot = pk.PitchSlot; var p = pk.Player;
                var card = new VisualElement(); card.AddToClassList("tac-card"); card.AddToClassList("sp-xi-card"); card.AddToClassList(SlotGroupClass(slot.Code));
                card.style.position = UnityEngine.UIElements.Position.Absolute;
                card.style.left = new Length(xs.TryGetValue(slot.Code, out var px) ? px : colX[slot.Col], LengthUnit.Percent); card.style.top = new Length(rowY[slot.Row], LengthUnit.Percent);
                card.style.translate = new Translate(new Length(-50, LengthUnit.Percent), new Length(-50, LengthUnit.Percent));
                var head = new VisualElement(); head.AddToClassList("tac-card-head"); head.AddToClassList("sp-xi-head");
                var code = new Label(slot.Code); code.AddToClassList("tac-card-code"); code.AddToClassList("sp-xi-code"); head.Add(code); card.Add(head);
                var name = new Label(Sur(p)); name.AddToClassList("sp-xi-name"); card.Add(name);
                if (p == null) { card.tooltip = $"{slot.Title}: nobody left for this position"; pitch.Add(card); continue; }
                var st = MakeStars(pk.Stars, false, 9); st.AddToClassList("sp-xi-stars"); card.Add(st);
                string ifOut;
                if (pk.IfOut.Count == 0) ifOut = "nobody";
                else
                {
                    var here = pk.IfOut.FirstOrDefault(c => c.slot == pk.Slot);
                    var xi = new HashSet<int>(r.Picks.Where(q => q.Player != null).Select(q => q.Player.Id));
                    var newcomers = pk.IfOut.Where(c => c.player != null && !xi.Contains(c.player.Id)).Select(c => $"{c.player.Name} comes in at {c.slot}").ToList();
                    var moves = pk.IfOut.Where(c => c.player != null && xi.Contains(c.player.Id)).Select(c => $"{Sur(c.player)} moves to {c.slot}").ToList();
                    ifOut = (here.player != null ? $"{here.player.Name} here" : "the position is left empty") + (moves.Count > 0 ? " · " + string.Join(", ", moves) : "") + (newcomers.Count > 0 ? " · " + string.Join(", ", newcomers) : "");
                    var cv = new Label("↳ " + (here.player != null ? Sur(here.player) : "—")); cv.AddToClassList("sp-xi-cover"); cv.tooltip = "If he is out: " + ifOut; card.Add(cv);
                }
                bool unavailable = !p.Available; if (unavailable) card.AddToClassList("out");
                card.tooltip = $"{p.Name} · {PositionFormat.Fm(p.Position, p.AltPositions)} · {p.Age} · {slot.Title}\n{pk.Stars:0.0}★ here ({SuperLig.Core.Rating.PositionFit.Label(pk.Fam).ToLowerInvariant()}{(pk.Fam != SuperLig.Core.Rating.Familiarity.Natural ? $" — {p.CurrentStars:0.0}★ in his own position" : "")})" + (unavailable ? $"\n{(p.Injured ? "INJURED" : "SUSPENDED")} — still counted in the plan" : "") + $"\nIf he is out: {ifOut}\nClick: player page";
                var pp = p; card.RegisterCallback<ClickEvent>(_ => OpenPlayer(pp)); card.pickingMode = PickingMode.Position;
                pitch.Add(card);
            }
            body.Add(pitch);
            if (r.Rest.Count > 0)
            {
                var rest = new Label("Next best: " + string.Join(", ", r.Rest.Take(3).Select(x => $"{Sur(x.player)} ({x.slot} {x.stars:0.#}★)"))); rest.AddToClassList("sp-xi-rest");
                rest.tooltip = "Strongest players left out, with the position where they would be best:\n" + string.Join("\n", r.Rest.Take(9).Select(x => $"{x.player.Name} — {x.slot} {x.stars:0.0}★"));
                body.Add(rest);
            }
            if (IsMine)
            {
                bool locked = Session.MatchReady(Boot.LocalSeat);
                var use = new Button(() =>
                {
                    var avail = players.Where(x => x.Available).ToList();
                    var ra = SuperLig.Core.Rating.BestXi.Solve(avail, cur, false);
                    var parts = ra.Picks.Where(pk => pk.Player != null).Select(pk => $"{pk.Player.Id}:{pk.Slot}").ToList();
                    int n = 0; foreach (var b in SuperLig.Core.Rating.BestXi.Bench(ra, avail)) parts.Add($"{b.Id}:S{++n}");
                    var res = Boot.Send(new LineupCommand { Op = LineupOp.Restore, Slot = string.Join(";", parts) });
                    UIShell.Instance.Toast(res.Ok ? $"Tactic {club.ActiveTactic + 1}: {cur} Best XI set ({ra.TotalStars:0.#}★){(ra.Filled < 11 ? $" — {11 - ra.Filled} position(s) empty" : "")}" : res.Message);
                    if (res.Ok) UIShell.Instance.Rebuild();
                }) { text = $"USE IN TACTIC {club.ActiveTactic + 1}", tooltip = locked ? "Locked — the squad is on its way to the match" : $"Write this eleven into tactic {club.ActiveTactic + 1}'s line-up (fit players only; substitutes by ability). The formation of the tactic becomes {cur}." };
                use.AddToClassList("tool-btn"); use.AddToClassList("sp-xi-use"); use.SetEnabled(!locked); body.Add(use);
            }
            return w;
        }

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
            cols.Add(TextCol(rows, "val", "VALUE €", 80, p => Money.Plain(p.Value), p => "num", center: true));
            cols.Add(StarCol(rows, "role", "ROLE ABILITY", p => { var x = byId[p.Id]; return (x.stars, x.starsHigh); }, false, 100));
            cols.Add(PlayerCols.Pa(rows, 100));
            var lv = MakeList(rows, cols, openOnClick: true, rowHeight: PlayerCols.MapRowHeight);
            box.Add(lv);
            return box;
        }

        private static string Ordinal(int n) => n + (n % 100 >= 11 && n % 100 <= 13 ? "th" : n % 10 == 1 ? "st" : n % 10 == 2 ? "nd" : n % 10 == 3 ? "rd" : "th");

        /// <summary>A takımı ↔ U21 düğme sütunu: U21 listesinde "FIRST TEAM ▲" (yükselt), A takımı listesinde "U21 ▼" (yalnız yaşı U21MaxAge ve altındakilerde; diğerlerinde boş). SquadMoveCommand ile çekirdeğe gider.</summary>
        private static Column SquadMoveCol(List<Player> rows, bool toYouth)
        {
            var c = new Column { name = "move", title = "", width = 104, resizable = false }; LeftHeader(c);
            c.makeCell = () =>
            {
                var b = new Button(); b.AddToClassList("draft-btn"); b.AddToClassList("move-btn");
                b.clicked += () =>
                {
                    if (b.userData is Player p)
                    {
                        var r = GameBootstrap.Instance.Send(new SquadMoveCommand { PlayerId = p.Id, ToYouth = toYouth });
                        UIShell.Instance.Toast(r.Message);
                        if (r.Ok) UIShell.Instance.Rebuild();
                    }
                };
                return b;
            };
            c.bindCell = (e, i) =>
            {
                var p = rows[i]; var b = (Button)e; b.userData = p;
                bool show = !toYouth || p.Age <= GameConfig.Current.U21MaxAge;
                b.text = toYouth ? "U21 ▼" : "FIRST TEAM ▲"; b.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                b.tooltip = toYouth ? "Send to the U21 squad — leaves every tactic's line-up and the first-team wage bill" : "Promote to the first team — his wage joins the bill";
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
            cols.Add(TextCol(rows, "w", "WEIGHT", 70, p => p.WeightKg + " kg", center: true));
            cols.Add(TextCol(rows, "age", "AGE", 50, p => p.Age.ToString(), center: true));
            cols.Add(TextCol(rows, "foot", "FOOT", 60, p => p.PreferredFoot == Foot.Left ? "Left" : "Right", center: true));
            cols.Add(TextCol(rows, "val", "TRANSFER VALUE €", 120, p => Money.Plain(p.Value), p => p.ValueFromData ? "num" : "dim", center: true));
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

        /// <summary>PKD: kadro slotu (GK, DR, DCR… / S1…S9 / -). İlk 11 mevki rengiyle, yedek soluk. FM'de dropdown (mevki değiştirme) — bizde yalnızca etiket (karar 2026-09-12); dizilişi Tactics yönetecek.</summary>
        internal static Column SlotCol(List<Player> rows, Lineup lu)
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
                var s = lu?.SlotOf(p.Id) ?? "-";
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

        /// <summary>INF: kısa renkli etiket (Inj sakat; ileride Wnt/Rst/Agn/Spt/Unr…). Etiket yoksa boş.</summary>
        /// <summary>INF: durum rozetleri — Inj (sakat: hafif turuncu, orta/ağır kırmızı), Sus (kırmızı kart / sarı kart cezası: kırmızı). Birden çok rozet ÜST ÜSTE KONMUŞ KARTLAR gibi durur
        /// (öndeki tam, arkadaki 6 px sağa 3 px aşağı taşar); tıklayınca yan yana açılır (yine tıklayınca ya da imleç ayrılınca kapanır). Üstüne gelince her rozetin açıklaması (sakatlığın adı ve süresi; cezanın maç sayısı).</summary>
        internal static Column InfCol(List<Player> rows)
        {
            const int MaxBadges = 3; const float BadgeW = 34f, StepX = 6f, StepY = 3f, OpenGap = 3f;
            var c = new Column { name = "inf", title = "INF", width = 44, resizable = false }; CenterHeader(c);
            c.makeCell = () =>
            {
                var w = new VisualElement(); w.AddToClassList("icon-cell");
                var stack = new VisualElement(); stack.AddToClassList("inf-stack"); w.Add(stack);
                for (int k = 0; k < MaxBadges; k++)
                {
                    var l = new Label(); l.AddToClassList("inf-badge"); l.AddToClassList("stacked"); stack.Add(l);
                    // Üstüne gelince rozetin açıklaması (çalışma zamanında ipucu balonu çıkmadığından kendi etiketimiz; metin bağlamada userData'ya yazılır)
                    l.RegisterCallback<MouseEnterEvent>(_ => UIShell.Instance?.ShowHover(l, l.userData as string));
                    l.RegisterCallback<MouseLeaveEvent>(_ => UIShell.Instance?.HideHover());
                }
                void Layout(bool open)
                {
                    // Sıra rozetin adındaki numaradır (bağlamada yazılır; BringToFront çocuk sırasını değiştirir)
                    var vis = stack.Children().Where(ch => ch.style.display != DisplayStyle.None).OrderBy(ch => ch.name).ToList();
                    for (int k = 0; k < vis.Count; k++) { vis[k].style.left = open ? k * (BadgeW + OpenGap) : k * StepX; vis[k].style.top = open ? 0 : k * StepY; }
                    stack.EnableInClassList("open", open && vis.Count > 1);
                }
                stack.userData = (Action<bool>)Layout;
                stack.RegisterCallback<PointerDownEvent>(e => { if (e.button != 0) return; int n = 0; foreach (var ch in stack.Children()) if (ch.style.display != DisplayStyle.None) n++; if (n < 2) return; e.StopPropagation(); Layout(!stack.ClassListContains("open")); });
                stack.RegisterCallback<MouseLeaveEvent>(_ => { if (stack.ClassListContains("open")) Layout(false); });
                return w;
            };
            c.bindCell = (e, i) =>
            {
                var p = rows[i]; var stack = e[0];
                var items = new List<(string tag, string cls, string tip)>();
                if (p.Injury != null) items.Add(("Inj", p.Injury.Severity <= InjurySeverity.Light ? "inj light" : "inj", $"{p.Injury.Name} — {Injuries.OutFor(p.Injury, GameBootstrap.Instance.World.Calendar.Today)} ({Injuries.SeverityLabel(p.Injury.Severity).ToLowerInvariant()})"));   // çok hafif / hafif sakatlık turuncu, orta / ağır kırmızı
                else if (p.Injured) items.Add(("Inj", "inj", "Injured"));
                if (p.BanMatches > 0) items.Add(("Sus", "sus", $"Suspended — {p.BanMatches} match{(p.BanMatches == 1 ? "" : "es")}"));
                int k = 0;
                foreach (var ch in stack.Children())
                {
                    var l = (Label)ch; l.ClearClassList(); l.AddToClassList("inf-badge"); l.AddToClassList("stacked");
                    l.name = k.ToString();
                    if (k < items.Count) { l.text = items[k].tag; foreach (var cl in items[k].cls.Split(' ')) l.AddToClassList(cl); l.userData = items[k].tip; l.style.display = DisplayStyle.Flex; }
                    else { l.text = ""; l.userData = null; l.style.display = DisplayStyle.None; }
                    k++;
                }
                stack.style.display = items.Count == 0 ? DisplayStyle.None : DisplayStyle.Flex;
                ((Action<bool>)stack.userData)(false);
                // Öndeki kart (0 numaralı rozet) en üstte çizilsin — son çocuk üstte çizilir; arkadakiler sağ altından taşar
                var front = stack.Children().FirstOrDefault(ch => ch.name == "0"); front?.BringToFront();
                e.tooltip = items.Count == 0 ? "" : string.Join(" · ", items.Select(x => x.tip));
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

        /// <summary>CON / SHP: pasta daire — değer düştükçe daire boşalır. Daire PieSegments dilime bölünür (her biri %100/PieSegments), dolu dilim sayısı = yuvarla(değer / dilim),
        /// en az bir dilim hep görünür; dolgu saat 12'den saat yönünde, boş kısım koyu, çevresinde ince aynı renkte halka. Renk değere göre (FitnessColor); değer ipucunda.</summary>
        internal static Column IconCol(List<Player> rows, string name, string title, Func<Player, int> value, string label)
        {
            var c = new Column { name = name, title = title, width = 44, resizable = false }; CenterHeader(c);
            c.makeCell = () => { var w = new VisualElement(); w.AddToClassList("icon-cell"); var d = new VisualElement(); d.AddToClassList("dot"); d.generateVisualContent += DrawPie; w.Add(d); return w; };
            c.bindCell = (e, i) =>
            {
                var p = rows[i]; int v = value(p);
                bool cross = name == "con" && p.Injury != null;   // sakat: CON dairesi yerine artı işareti (hafif turuncu, orta/ağır kırmızı)
                e[0].userData = cross ? (p.Injury.Severity <= InjurySeverity.Light ? InjuredLight : InjuredHeavy) : v; e[0].MarkDirtyRepaint();
                e.tooltip = cross ? $"Injured — {p.Injury.Name}, {Injuries.OutFor(p.Injury, GameBootstrap.Instance.World.Calendar.Today)} · condition {Fitness.ConditionText(v).ToLowerInvariant()} ({v}%)"
                                  : $"{label}: {(name == "con" ? Fitness.ConditionText(v) : Fitness.SharpnessText(v))} ({v}%)";
            };
            return c;
        }

        public const int PieSegments = 6;
        private const int InjuredHeavy = -1, InjuredLight = -2;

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
                // Sakat: dolu daire + beyaz artı (FM'in sağlık işareti)
                p.fillColor = raw == InjuredLight ? new UnityEngine.Color(1.00f, 0.62f, 0.25f) : new UnityEngine.Color(1.00f, 0.36f, 0.36f);   // FM'in mercan kırmızısı; hafif sakatlık turuncu
                p.BeginPath(); p.Arc(center, r, 0f, 360f); p.ClosePath(); p.Fill();
                p.strokeColor = UnityEngine.Color.white; p.lineWidth = Math.Max(2f, r * 0.34f); p.lineCap = LineCap.Butt;
                float a = r * 0.55f;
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
        /// Very Poor güney; renk yeşil → sarı-yeşil → sarı → turuncu → kırmızı. İpucunda metin.</summary>
        internal static Column MoraleCol(List<Player> rows)
        {
            var c = new Column { name = "mor", title = "MOR", width = 44, resizable = false }; CenterHeader(c);
            c.makeCell = () =>
            {
                var w = new VisualElement(); w.AddToClassList("icon-cell");
                var circle = new VisualElement(); circle.AddToClassList("morale-dot");
                var arrow = new VisualElement(); arrow.AddToClassList("morale-arrow"); arrow.generateVisualContent += DrawArrow; circle.Add(arrow);
                w.Add(circle);
                return w;
            };
            c.bindCell = (e, i) =>
            {
                var m = rows[i].Morale;
                var circle = e[0]; var arrow = circle[0];
                circle.style.backgroundColor = MoraleColor(m);
                arrow.style.rotate = new Rotate(MoraleAngle(m));
                e.tooltip = $"Morale: {MoraleText(m)}";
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

        internal static MultiColumnListView MakeList(List<Player> items, Columns cols, bool openOnClick = true, float rowHeight = 26)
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
            // Satıra tıklama → oyuncu sayfası (liste yeniden çizileceği için olay dışında, bir sonraki karede)
            if (openOnClick)
                lv.selectionChanged += objs =>
                {
                    var p = objs.OfType<Player>().FirstOrDefault();
                    if (p != null) lv.schedule.Execute(() => OpenPlayer(p));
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
    /// Başka bir kulübün kadrosu (menüde yok): puan tablosunda takıma tıklayınca açılır, ‹ ile geri.
    /// Sekmeler: Overview · All Players (Registration yok). Quick Pick yok (AI kulüp kendi seçer; görüntü için otomatik dizilir).
    /// </summary>
    public sealed class ClubSquadPage : SquadPage
    {
        private readonly Club _club;
        public ClubSquadPage(Club club) { _club = club; }
        public override string Id => "club";
        public override string Title => _club.Name;
        public override IReadOnlyList<string> Tabs => _club.YouthPlayerIds.Count > 0 ? new[] { "Overview", "All Players", "U21" } : new[] { "Overview", "All Players" };
        protected override Club TargetClub => _club;
        protected override bool IsMine => false;
    }
}
