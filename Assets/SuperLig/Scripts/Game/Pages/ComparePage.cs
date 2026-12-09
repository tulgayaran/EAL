using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using UnityEngine;
using UnityEngine.UIElements;
using Position = SuperLig.Core.Model.Position;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Oyuncu karşılaştırma (FM'in Comparison sekmesi, tek sayfada): oyuncu sayfasında ACTIONS › Compare with… ile ikinci oyuncu seçilir (kendi kadromuz + U21,
    /// kısa liste, scout listesi; ad araması). Sol oyuncu (A) yeşil, sağ oyuncu (B) mavi — başlık kartları, altlarında özet + mevki krokisi (en iyi mevki ve yıldız),
    /// ortada sekiz eksenli örümcek grafik (Defending · Physical · Speed · Vision · Attacking · Technical · Aerial · Mental; iki kaleci karşılaştırılıyorsa kaleci eksenleri),
    /// altta nitelik tablosu: her satırda A değeri (yeşil) · fark çubuğu (ortadan sola yeşil A üstünse, sağa mavi B üstünse; uzunluk farkla orantılı) · B değeri (mavi);
    /// ayak / boy / kilo (grup ortalaması satırı yok). Tablonun altında oyuncu sayfasındaki gibi Highlight kutusu: onay kutusu + "Highlight attributes for" + mevki listesi (varsayılan A'nın ana mevkisi;
    /// iki kaleci karşılaştırılıyorsa yalnız Goalkeeper) — açıkken o mevkinin OVR'ında kullanılan niteliklerin satırları cyan çerçeveli (USS .attr-row.hl); onay kutusu oturum boyunca hatırlanır. Kısmen tanınan oyuncu: değerler aralık olarak yazılır ("9–13"), çubuk ve grafik aralığın ortasını kullanır; oyuncunun bilgi
    /// düzeyi başlık kartında rozetle görünür (tam bilinmeyen oyuncunun grafik çizgisi kesiklidir). CHANGE ile B değişir, SWAP ile taraflar yer değiştirir.
    /// </summary>
    public sealed class ComparePage : Page
    {
        private readonly Player _a, _b;
        public override string Id => "compare";
        public override string Title => "Compare";
        public override string Icon => "⇄";
        public ComparePage(Player a, Player b) { _a = a; _b = b; _hlPos = a.Position == Position.CF ? Position.ST : a.Position; }
        private static bool s_hlOn = false;   // Highlight açık/kapalı (oturum boyunca hatırlanır; oyun açılınca KAPALI — oyuncu sayfasıyla aynı)
        private Position _hlPos;              // vurgulanan mevki: A'nın ana mevkisi; alttaki listeden değişir
        private static readonly Position[] HlPositions = { Position.CB, Position.RB, Position.LB, Position.CDM, Position.CM, Position.RM, Position.LM, Position.CAM, Position.RW, Position.LW, Position.ST };

        private static readonly Color ColA = new Color(0.36f, 0.78f, 0.42f), ColB = new Color(0.42f, 0.66f, 1.00f);
        private static readonly Color HeadA = new Color(0.20f, 0.50f, 0.28f), HeadB = new Color(0.15f, 0.38f, 0.78f);

        public override VisualElement Build(string tab)
        {
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.AddToClassList("page");
            var root = scroll.contentContainer;

            var head = new VisualElement(); head.AddToClassList("row"); head.AddToClassList("player-head");
            var back = new Button(() => UIShell.Instance.Back()) { text = "‹", tooltip = "Back" }; back.AddToClassList("back-btn"); head.Add(back);
            var title = new Label("COMPARISON"); title.AddToClassList("page-title"); title.style.marginBottom = 0; head.Add(title);
            var sp = new VisualElement(); sp.style.flexGrow = 1; head.Add(sp);
            var swap = new Button(() => UIShell.Instance.Open(new ComparePage(_b, _a))) { text = "SWAP  ⇄" }; swap.AddToClassList("tool-btn"); head.Add(swap);
            var change = new Button(() => ShowPicker(_a, other => UIShell.Instance.Open(new ComparePage(_a, other)))) { text = "CHANGE PLAYER  ▾" }; change.AddToClassList("tool-btn"); head.Add(change);
            root.Add(head);

            // Başlık kartları
            root.Add(Row(HeaderCard(_a, true), HeaderCard(_b, false)));
            // Özet + kroki
            root.Add(Row(SummaryCard(_a, true), PitchCard(_a, true), PitchCard(_b, false), SummaryCard(_b, false)));
            // Örümcek grafik (solda, sabit genişlik) + nitelik tablosu (sağda) yan yana
            var rw = Widget(null, out var rb, 0f); rw.style.width = RadarW + 24; rw.style.flexShrink = 0; rw.style.alignItems = Align.Center; rw.style.justifyContent = Justify.Center;
            rb.Add(Radar());
            root.Add(Row(rw, AttributeTable()));
            return scroll;
        }

        // ---------- Başlık kartı ----------
        private VisualElement HeaderCard(Player p, bool left)
        {
            var club = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value) : null;
            var w = Widget(null, out var body, 1f); w.AddToClassList("cmp-head"); w.style.backgroundColor = left ? HeadA : HeadB;
            var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center;
            var ident = new VisualElement(); ident.style.flexDirection = FlexDirection.Row; ident.style.alignItems = Align.Center;
            if (club != null) { var badge = ClubLogos.Badge(club, 56, 16); badge.style.marginRight = 10; ident.Add(badge); }
            var col = new VisualElement();
            var name = new Label(p.Name); name.AddToClassList("cmp-name"); col.Add(name); PlayerMenu.AttachArea(name, p);
            var l1 = Line($"{club?.DisplayName ?? "Free agent"}  ·  {PositionFormat.Fm(p.Position, p.AltPositions)}", "cmp-sub"); col.Add(l1);
            var l2 = Line($"{p.Age} years old  ·  {p.HeightCm} cm", "cmp-sub"); col.Add(l2);
            var fl = Flags.WithName(p.Nation, "cmp-sub", 1f); col.Add(fl);
            ident.Add(col);
            var money = new VisualElement(); money.style.alignItems = Align.FlexStart;
            var val = PriceTag.For(World, MyClub, p); val.AddToClassList("cmp-tag"); money.Add(val);   // fiyat etiketi: tek değer ya da aralık (Knowledge.ValueRange)
            bool wk = Knowledge.WageKnown(World, MyClub, p);   // başkasının maaşı draft sonrası gizli
            money.Add(Line(wk ? $"{WageModel.Weekly(p.Wage)} until {(p.ContractUntil > 0 ? "30/6/" + p.ContractUntil : "—")}" : $"Contract until {(p.ContractUntil > 0 ? "30/6/" + p.ContractUntil : "—")}", "cmp-sub"));
            var (caLo, caHi) = Knowledge.CaRange(World, MyClub, p); var (paLo, paHi) = Knowledge.PaRange(World, MyClub, p);
            var stars = new VisualElement(); stars.AddToClassList("row"); stars.style.alignItems = Align.Center; stars.style.marginTop = 4;
            stars.Add(MakeStars(caLo, false, 11, caHi)); var s2 = MakeStars(paLo, true, 11, paHi); s2.style.marginLeft = 10; stars.Add(s2);
            money.Add(stars);
            var info = PlayerCols.KnowledgeTag(Knowledge.InfoLabel(World, MyClub, p)); info.style.marginTop = 4; info.style.alignSelf = Align.FlexStart; money.Add(info);
            if (left) { row.Add(ident); var g = new VisualElement(); g.style.flexGrow = 1; row.Add(g); row.Add(money); }
            else { row.Add(money); var g = new VisualElement(); g.style.flexGrow = 1; row.Add(g); ident.style.flexDirection = FlexDirection.RowReverse; col.style.alignItems = Align.FlexEnd; if (club != null) { ident[0].style.marginRight = 0; ident[0].style.marginLeft = 10; } row.Add(ident); }
            body.Add(row);
            return w;
        }

        // ---------- Özet ve kroki ----------
        private VisualElement SummaryCard(Player p, bool left)
        {
            var w = Widget(left ? "COACH REPORT" : "SCOUT REPORT", out var body, 1f);
            var club = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value) : null;
            var (caLo, caHi) = Knowledge.CaRange(World, MyClub, p);
            var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center;
            row.Add(MakeStars(caLo, false, 13, caHi));
            var txt = new Label(Summary(p, club)); txt.AddToClassList("hdr-strong"); txt.style.marginLeft = 8; txt.style.whiteSpace = WhiteSpace.Normal; row.Add(txt);
            body.Add(row);
            { var retL = PlayerCols.RetNote(p); if (retL != null) { retL.style.marginLeft = 0; retL.style.marginTop = 4; body.Add(retL); } }   // rapor: bırakacağını açıklamış oyuncu
            body.Add(Line("SEASON STATS", "tiny-title"));
            body.Add(Line($"Apps {p.Apps} ({p.SubApps})  ·  Gls {p.Goals}  ·  Asts {p.Assists}  ·  Av R {(p.AvgRating > 0 ? p.AvgRating.ToString("0.00") : "—")}", null));
            body.Add(Line(p.Injury != null ? $"Injured — {p.Injury.Name}, {SuperLig.Core.Sim.Injuries.OutFor(p.Injury, World.Calendar.Today)}" : SuperLig.Core.Sim.Fitness.Headline(p.Condition, p.Sharpness), p.Injury != null ? "attr-lo" : "muted"));
            return w;
        }

        private string Summary(Player p, Club club)
        {
            if (club == null) return "Free agent";
            var ordered = World.PlayersOf(club).OrderByDescending(x => x.Ovr).ToList();
            int rank = ordered.FindIndex(x => x.Id == p.Id) + 1;
            string role = rank <= 0 ? "Youth player" : rank <= 11 ? "First-team regular" : rank <= 18 ? "Rotation player" : "Backup";
            double gap = Knowledge.PaRange(World, MyClub, p).high - Knowledge.CaRange(World, MyClub, p).low;
            if (p.Age <= 21 && gap >= 1.0) return "Exciting young prospect";
            return role + (gap >= 1.0 ? " who could still improve" : gap >= 0.5 ? " with a little room to improve" : "");
        }

        private VisualElement PitchCard(Player p, bool left)
        {
            var w = Widget(null, out var body, 0f); w.style.width = 200; w.style.flexShrink = 0; body.style.alignItems = Align.Center;
            body.Add(PlayerPage.StaticPitch(p, 0.8f));
            var best = p.Position; double bestStars = PositionFit.StarsAt(p, best);
            foreach (var pos in p.PositionRatings.Keys) { double s = PositionFit.StarsAt(p, pos); if (s > bestStars + 0.01) { bestStars = s; best = pos; } }
            var t = new Label($"BEST AS {PositionFormat.Fm(best, Array.Empty<Position>()).ToUpperInvariant()}"); t.AddToClassList("tiny-title"); t.style.color = left ? ColA : ColB; t.style.marginTop = 4; body.Add(t);
            var st = MakeStars(bestStars, false, 11); body.Add(st);
            return w;
        }

        // ---------- Değerler (bilgi düzeyiyle) ----------
        /// <summary>blank: NONE oyuncuda hakkında hiç fikir olmayan nitelik — "-" görünür, fark çubuğu ve örümcek ortalaması onu saymaz (Knowledge.AttrHidden).</summary>
        private (int lo, int hi, double mid, bool exact, bool blank) Val(Player p, Attr a)
        {
            var (lo, hi) = Knowledge.AttrRange(World, MyClub, p, a);
            return (lo, hi, (lo + hi) / 2.0, hi <= lo, Knowledge.AttrHidden(World, MyClub, p, a));
        }
        private bool Exact(Player p) => Knowledge.IsKnown(World, MyClub, p);

        // ---------- Örümcek grafik ----------
        private static readonly (string name, Attr[] attrs)[] AxesOutfield =
        {
            ("Defending", new[] { Attr.Marking, Attr.Tackling, Attr.Positioning }),
            ("Physical", new[] { Attr.Strength, Attr.Stamina, Attr.Balance, Attr.Agility }),
            ("Speed", new[] { Attr.Acceleration, Attr.Pace }),
            ("Vision", new[] { Attr.Vision, Attr.Passing, Attr.Flair }),
            ("Attacking", new[] { Attr.Finishing, Attr.LongShots, Attr.Dribbling, Attr.Crossing }),
            ("Technical", new[] { Attr.FirstTouch, Attr.Technique, Attr.Dribbling, Attr.Passing, Attr.FreeKickTaking, Attr.PenaltyTaking }),
            ("Aerial", new[] { Attr.Heading, Attr.JumpingReach }),
            ("Mental", new[] { Attr.Anticipation, Attr.Composure, Attr.Concentration, Attr.Decisions, Attr.Determination, Attr.Teamwork, Attr.WorkRate }),
        };
        private static readonly (string name, Attr[] attrs)[] AxesGk =
        {
            ("Shot stopping", new[] { Attr.Reflexes, Attr.OneOnOnes }),
            ("Handling", new[] { Attr.Handling, Attr.Punching }),
            ("Aerial", new[] { Attr.AerialReach, Attr.JumpingReach }),
            ("Distribution", new[] { Attr.Kicking, Attr.Throwing, Attr.Passing }),
            ("Command", new[] { Attr.Communication, Attr.CommandOfArea, Attr.Positioning }),
            ("Mental", new[] { Attr.Composure, Attr.Concentration, Attr.Decisions, Attr.Anticipation }),
            ("Physical", new[] { Attr.Strength, Attr.Balance, Attr.Agility }),
            ("Speed", new[] { Attr.Acceleration, Attr.Pace }),
        };

        private int AxisValue(Player p, Attr[] attrs)
        {
            var known = attrs.Select(a => Val(p, a)).Where(v => !v.blank).ToList();   // çizgili nitelik ortalamaya girmez; hepsi çizgiliyse eksen boş (0)
            return known.Count == 0 ? 0 : (int)Math.Round(known.Average(v => v.mid));
        }

        private const float RadarW = 560f, RadarH = 440f, RadarR = 150f;

        private VisualElement Radar()
        {
            var axes = _a.IsGoalkeeper && _b.IsGoalkeeper ? AxesGk : AxesOutfield;
            var va = axes.Select(x => AxisValue(_a, x.attrs)).ToArray();
            var vb = axes.Select(x => AxisValue(_b, x.attrs)).ToArray();
            var box = new VisualElement(); box.AddToClassList("radar"); box.style.width = RadarW; box.style.height = RadarH;
            bool exA = Exact(_a), exB = Exact(_b);
            box.generateVisualContent += ctx => DrawRadar(ctx, va, vb, exA, exB);
            float cx = RadarW / 2f, cy = RadarH / 2f;
            for (int i = 0; i < axes.Length; i++)
            {
                double ang = (-90 + i * 360.0 / axes.Length) * Math.PI / 180.0;
                float x = cx + (RadarR + 16) * (float)Math.Cos(ang), y = cy + (RadarR + 16) * (float)Math.Sin(ang);
                var lab = new VisualElement(); lab.AddToClassList("radar-label"); lab.style.position = UnityEngine.UIElements.Position.Absolute;
                lab.style.left = x; lab.style.top = y;
                float c = (float)Math.Cos(ang);
                lab.style.translate = new Translate(Length.Percent(c > 0.1f ? 0 : c < -0.1f ? -100 : -50), Length.Percent(-50));
                var ca = new Label(va[i].ToString()); ca.AddToClassList("radar-chip"); ca.AddToClassList("a"); if (!exA) ca.AddToClassList("est"); lab.Add(ca);
                var cb = new Label(vb[i].ToString()); cb.AddToClassList("radar-chip"); cb.AddToClassList("b"); if (!exB) cb.AddToClassList("est"); lab.Add(cb);
                var nm = new Label(axes[i].name); nm.AddToClassList("radar-name"); lab.Add(nm);
                lab.tooltip = $"{axes[i].name}: {string.Join(", ", axes[i].attrs.Select(AttrInfo.Name))}" + (exA && exB ? "" : "\nEstimates for partly known players use the middle of their ranges.");
                box.Add(lab);
            }
            return box;
        }

        private static void DrawRadar(MeshGenerationContext ctx, int[] va, int[] vb, bool exA, bool exB)
        {
            var p = ctx.painter2D; int n = va.Length;
            var c = new Vector2(RadarW / 2f, RadarH / 2f);
            Vector2 Pt(int i, float r) { double ang = (-90 + i * 360.0 / n) * Math.PI / 180.0; return c + new Vector2((float)Math.Cos(ang), (float)Math.Sin(ang)) * r; }
            // Halkalar (4 kademe: 5 · 10 · 15 · 20), dıştan içe koyulaşan gri tonlar
            for (int k = 4; k >= 1; k--)
            {
                float r = RadarR * k / 4f; float t = 0.20f + 0.05f * k;
                p.fillColor = new Color(t, t, t + 0.04f, 1f); p.strokeColor = new Color(0.36f, 0.37f, 0.42f); p.lineWidth = 1f;
                p.BeginPath(); p.MoveTo(Pt(0, r)); for (int i = 1; i < n; i++) p.LineTo(Pt(i, r)); p.ClosePath(); p.Fill(); p.Stroke();
            }
            // Eksen çizgileri
            p.strokeColor = new Color(0.40f, 0.41f, 0.46f); p.lineWidth = 1f;
            for (int i = 0; i < n; i++) { p.BeginPath(); p.MoveTo(c); p.LineTo(Pt(i, RadarR)); p.Stroke(); }
            // Oyuncu çokgenleri: A yeşil, B mavi; tam bilinmeyen oyuncuda çizgi daha ince ve soluk
            void Poly(int[] v, Color col, bool exact)
            {
                p.fillColor = new Color(col.r, col.g, col.b, exact ? 0.14f : 0.08f); p.strokeColor = new Color(col.r, col.g, col.b, exact ? 1f : 0.7f); p.lineWidth = exact ? 2.2f : 1.4f; p.lineJoin = LineJoin.Round;
                p.BeginPath(); p.MoveTo(Pt(0, RadarR * v[0] / 20f)); for (int i = 1; i < n; i++) p.LineTo(Pt(i, RadarR * v[i] / 20f)); p.ClosePath(); p.Fill(); p.Stroke();
            }
            Poly(va, ColA, exA); Poly(vb, ColB, exB);
        }

        // ---------- Nitelik tablosu ----------
        private VisualElement AttributeTable()
        {
            var w = Widget(null, out var body, 1f); w.style.marginRight = 0; w.style.minWidth = 780;
            var cols = new VisualElement(); cols.AddToClassList("row");
            bool bothGk = _a.IsGoalkeeper && _b.IsGoalkeeper;
            if (bothGk) _hlPos = Position.GK; else if (_hlPos == Position.GK) _hlPos = Position.CB;
            var groups = AttrInfo.Groups.Where(g => g.name != "Goalkeeping" && g.name != "Technical").ToList();
            groups.Insert(0, AttrInfo.Groups.First(g => g.name == (bothGk ? "Goalkeeping" : "Technical")));
            var hlRows = new List<(VisualElement row, Attr[] attrs)>();   // vurgulanabilir satırlar: mevki değişince / onay kutusunda ağırlığa göre çerçeve
            foreach (var (gname, attrs) in groups)
            {
                var col = new VisualElement(); col.AddToClassList("attr-col"); col.AddToClassList("cmp-col");
                col.Add(Line(gname.ToUpperInvariant(), "attr-title"));   // sütun başında adlar yazmaz: renk (yeşil sol / mavi sağ) yeter
                var list = attrs.Select(a => (name: AttrInfo.Name(a), va: Val(_a, a), vb: Val(_b, a), attrs: new[] { a })).ToList();
                if (gname == "Goalkeeping") list.AddRange(AttrInfo.GkExtra.Select(a => (name: AttrInfo.Name(a), va: Val(_a, a), vb: Val(_b, a), attrs: new[] { a })));   // kaleci sütununda First Touch ve Passing de (FM'in kaleci profili)
                foreach (var r in list.OrderBy(x => x.name, StringComparer.Ordinal)) { var row = CmpRow(r.name, r.va, r.vb); hlRows.Add((row, r.attrs)); col.Add(row); }
                if (gname == "Physical")
                {
                    col.Add(PlainCmpRow("Preferred foot", _a.PreferredFoot == Foot.Left ? "Left" : "Right", _b.PreferredFoot == Foot.Left ? "Left" : "Right"));
                    col.Add(PlainCmpRow("Height", _a.HeightCm + " cm", _b.HeightCm + " cm"));
                }
                cols.Add(col);
            }
            if (cols.childCount > 0) cols[cols.childCount - 1].style.marginRight = 0;
            body.Add(cols);

            // Highlight (oyuncu sayfasındaki gibi, tablonun altında): onay kutusu + "Highlight attributes for" + mevki listesi; seçili mevkinin OVR'ında kullanılan satırlar cyan çerçeveli
            void Apply()
            {
                foreach (var (row, ats) in hlRows)
                {
                    double wt = ats.Max(a => RatingCalculator.WeightOf(_hlPos, a));
                    row.EnableInClassList("hl", s_hlOn && wt > 0);
                    row.tooltip = s_hlOn && wt > 0 ? $"Used in the {PositionFormat.LongName(_hlPos)} rating" : null;
                }
            }
            var hl = new VisualElement(); hl.AddToClassList("row"); hl.AddToClassList("hl-row"); hl.style.marginBottom = 0; hl.style.marginTop = 10;
            var check = new VisualElement(); check.AddToClassList("checkbox"); check.EnableInClassList("on", s_hlOn); check.tooltip = "Frame the attributes used in the chosen position's rating";
            var box = new VisualElement(); box.AddToClassList("box"); var tick = new Label("✓"); tick.AddToClassList("tick"); box.Add(tick); check.Add(box);
            check.RegisterCallback<ClickEvent>(_ => { s_hlOn = !s_hlOn; check.EnableInClassList("on", s_hlOn); Apply(); });
            hl.Add(check);
            var hlLabel = new Label("Highlight attributes for"); hlLabel.AddToClassList("wline"); hlLabel.AddToClassList("hdr-strong"); hl.Add(hlLabel);
            var posList = bothGk ? new List<Position> { Position.GK } : HlPositions.ToList();
            var names = posList.Select(PositionFormat.LongName).ToList();
            var dd = new DropdownField(names, Math.Max(0, posList.IndexOf(_hlPos))) { tooltip = "Position whose rating attributes are framed" }; dd.AddToClassList("years-dd"); dd.AddToClassList("tac-dd"); dd.style.width = 250; dd.style.marginLeft = 8;
            dd.RegisterValueChangedCallback(e => { int i = names.IndexOf(e.newValue); if (i >= 0) { _hlPos = posList[i]; Apply(); } });
            hl.Add(dd);
            body.Add(hl);
            Apply();
            return w;
        }

        /// <summary>Satır: ad · A değeri (yeşil; aralıksa "9–13") · fark çubuğu (ortadan: A üstünse sola yeşil, B üstünse sağa mavi; tam genişlik = 10 puan) · B değeri (mavi).</summary>
        private static VisualElement CmpRow(string name, (int lo, int hi, double mid, bool exact, bool blank) a, (int lo, int hi, double mid, bool exact, bool blank) b)
        {
            var row = new VisualElement(); row.AddToClassList("attr-row"); row.AddToClassList("cmp-row");
            var nm = new Label(name); nm.AddToClassList("attr-name"); nm.style.flexGrow = 1; row.Add(nm);
            var la = new Label(a.blank ? "-" : a.exact ? ((int)Math.Round(a.mid)).ToString() : $"{a.lo}–{a.hi}"); la.AddToClassList("cmp-val"); la.AddToClassList("a"); if (a.blank) la.AddToClassList("dim"); else la.style.color = AttrNumColor((int)Math.Round(a.mid)); row.Add(la);
            var bar = new VisualElement(); bar.AddToClassList("cmp-bar");
            var mark = new VisualElement(); mark.AddToClassList("cmp-bar-mid"); bar.Add(mark);
            bool cmp = !a.blank && !b.blank;   // biri çizgiliyse fark çizilmez
            double diff = cmp ? a.mid - b.mid : 0; float half = (float)Math.Min(50, Math.Abs(diff) * 5);   // 10 puan fark = yarım çubuk
            if (Math.Abs(diff) >= 0.5)
            {
                var fill = new VisualElement(); fill.AddToClassList("cmp-bar-fill"); fill.AddToClassList(diff > 0 ? "a" : "b");
                fill.style.width = Length.Percent(half);
                if (diff > 0) fill.style.right = Length.Percent(50); else fill.style.left = Length.Percent(50);
                bar.Add(fill);
            }
            if (cmp) bar.tooltip = $"{name}: {(diff > 0 ? "+" : "")}{diff:0.#} for {(diff >= 0 ? "the left" : "the right")} player";
            row.Add(bar);
            var lb = new Label(b.blank ? "-" : b.exact ? ((int)Math.Round(b.mid)).ToString() : $"{b.lo}–{b.hi}"); lb.AddToClassList("cmp-val"); lb.AddToClassList("b"); if (b.blank) lb.AddToClassList("dim"); else lb.style.color = AttrNumColor((int)Math.Round(b.mid)); row.Add(lb);
            return row;
        }

        private static VisualElement PlainCmpRow(string name, string a, string b)
        {
            var row = new VisualElement(); row.AddToClassList("attr-row"); row.AddToClassList("cmp-row");
            var nm = new Label(name); nm.AddToClassList("attr-name"); nm.style.flexGrow = 1; row.Add(nm);
            var la = new Label(a); la.AddToClassList("cmp-val"); la.AddToClassList("a"); la.AddToClassList("dim"); row.Add(la);
            var bar = new VisualElement(); bar.AddToClassList("cmp-bar"); bar.style.visibility = Visibility.Hidden; row.Add(bar);
            var lb = new Label(b); lb.AddToClassList("cmp-val"); lb.AddToClassList("b"); lb.AddToClassList("dim"); row.Add(lb);
            return row;
        }

        // ---------- Oyuncu seçici ----------
        /// <summary>Karşılaştırılacak oyuncu: üç açılır grup — kendi kulübümüz (A takımı + U21), SHORTLIST (kısa liste — Club.ShortlistIds) ve SCOUTED PLAYERS (scout listesi; draft sürerken sunulan liste);
        /// kendi oyuncumuz öbür gruplarda görünmez, kısa listede de scout listesinde de olan oyuncu iki grupta da görünür; hepsi kapalı başlar.
        /// Başlık tıklanınca grup açılır/kapanır (▸/▾); üstteki arama kutusu bütün grupları süzer ve açar. Satır: ad · mevki · yaş · CA yıldızı · kulüp; tıklayınca seçilir.
        /// Sayfa kaydırıcısına güvenir (iç kaydırıcı yok) — oyuncu sayfasının Compare sekmesinde gömülü; karşılaştırma sayfasında CHANGE PLAYER pencerede.</summary>
        public static VisualElement BuildPicker(Player self, Action<Player> onPick)
        {
            var boot = GameBootstrap.Instance; var world = boot.World; var my = boot.MyClub;
            var box = new VisualElement();
            var search = new TextField { tooltip = "Filter by name" }; search.AddToClassList("draft-search"); search.style.marginTop = 4; search.style.marginBottom = 6; box.Add(search);

            List<Player> Players(IEnumerable<int> ids) => ids.Distinct().Select(world.GetPlayer).Where(p => p != null && p.Id != self.Id).OrderByDescending(p => p.Ovr).ThenBy(p => p.Name).ToList();
            var own = my == null ? new List<Player>() : Players(my.PlayerIds.Concat(my.YouthPlayerIds));
            var ownIds = new HashSet<int>(own.Select(p => p.Id));
            var shortlist = my == null ? new List<Player>() : Players(my.ShortlistIds).Where(p => !ownIds.Contains(p.Id)).ToList();
            // Scout listesi: sezon listesi; draft sürerken sezon listesi henüz yok → draft'ta sunulan liste
            IEnumerable<int> scoutIds = my == null ? Enumerable.Empty<int>() : my.ScoutedPlayerIds;
            var d = world.Draft;
            if (my != null && d != null && d.Active && my.Seat >= 0 && my.Seat < d.Seats.Length && d.Seats[my.Seat] != null) scoutIds = scoutIds.Concat(d.Seats[my.Seat].Offered);
            var scouted = Players(scoutIds).Where(p => !ownIds.Contains(p.Id)).ToList();

            var groups = new List<(string title, List<Player> players, bool open, VisualElement head, VisualElement arrow, Label count, VisualElement body)>();
            void AddGroup(string title, List<Player> players, bool open)
            {
                var head = new VisualElement(); head.AddToClassList("row"); head.AddToClassList("cmp-group-head");
                var arrow = new VisualElement { pickingMode = PickingMode.Ignore }; arrow.AddToClassList("cmp-group-arrow"); arrow.generateVisualContent += DrawTriangle; arrow.style.rotate = new Rotate(open ? 90 : 0); head.Add(arrow);   // yazı tipindeki ▸ küçük kalıyordu: üçgen çizilir, açılınca 90° döner
                var t = new Label(title.ToUpperInvariant()); t.AddToClassList("cmp-group-title"); head.Add(t);
                var count = new Label($"({players.Count})"); count.AddToClassList("cmp-group-count"); head.Add(count);
                var body = new VisualElement(); body.AddToClassList("cmp-group-body"); body.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
                box.Add(head); box.Add(body);
                groups.Add((title, players, open, head, arrow, count, body));
                int idx = groups.Count - 1;
                head.RegisterCallback<ClickEvent>(_ =>
                {
                    var g = groups[idx]; g.open = !g.open; groups[idx] = g;
                    g.body.style.display = g.open ? DisplayStyle.Flex : DisplayStyle.None; g.arrow.style.rotate = new Rotate(g.open ? 90 : 0);
                });
            }
            AddGroup(my?.DisplayName ?? "Your squad", own, false);   // hepsi kapalı başlar
            AddGroup("Shortlist", shortlist, false);
            AddGroup("Scouted players", scouted, false);

            VisualElement RowOf(Player p)
            {
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("cmp-pick-row"); PlayerMenu.AttachArea(row, p);
                var nm = new Label(p.Name); nm.AddToClassList("cmp-pick-name"); row.Add(nm);
                var pos = new Label(PositionFormat.Fm(p.Position, p.AltPositions)); pos.AddToClassList("cmp-pick-pos"); row.Add(pos);
                var age = new Label(p.Age.ToString()); age.AddToClassList("cmp-pick-age"); row.Add(age);
                var (lo, hi) = Knowledge.CaRange(world, my, p); var st = MakeStars(lo, false, 9, hi); st.style.marginLeft = 6; row.Add(st);
                var club = p.ClubId.HasValue ? world.GetClub(p.ClubId.Value) : null;
                var cl = new Label(club?.DisplayName ?? "Free agent"); cl.AddToClassList("cmp-pick-club"); row.Add(cl);
                if (!ownIds.Contains(p.Id))
                {
                    // Kısa listede ve scout listesinde bilgi derecesi: full · scouted · good · fair · none (renk oyuncu sayfasındaki rozetle aynı)
                    var kt = PlayerCols.KnowledgeTag(Knowledge.InfoLabel(world, my, p)); kt.style.marginLeft = 6; row.Add(kt);
                }
                var pl = p;
                row.RegisterCallback<ClickEvent>(_ => onPick(pl));
                return row;
            }

            void Fill(string filter)
            {
                bool filtering = !string.IsNullOrWhiteSpace(filter);
                for (int i = 0; i < groups.Count; i++)
                {
                    var g = groups[i];
                    g.body.Clear();
                    var rows = g.players.Where(p => !filtering || p.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                    foreach (var p in rows) g.body.Add(RowOf(p));
                    if (rows.Count == 0) g.body.Add(Muted(filtering ? "No players match." : "No players."));
                    g.count.text = filtering ? $"({rows.Count} of {g.players.Count})" : $"({g.players.Count})";
                    if (filtering && !g.open) { g.open = true; groups[i] = g; g.body.style.display = DisplayStyle.Flex; g.arrow.style.rotate = new Rotate(90); }
                }
            }
            Fill("");
            search.RegisterValueChangedCallback(e => Fill(e.newValue));
            return box;
        }

        /// <summary>Grup başlığındaki ok: sağa bakan dolu üçgen (turuncu), kutunun %70'i; açık grupta 90° döner.</summary>
        private static void DrawTriangle(MeshGenerationContext ctx)
        {
            var p = ctx.painter2D; float w = ctx.visualElement.resolvedStyle.width, h = ctx.visualElement.resolvedStyle.height;
            if (float.IsNaN(w) || w <= 0) return;
            p.fillColor = new Color(0.98f, 0.66f, 0.20f);
            p.BeginPath(); p.MoveTo(new Vector2(w * 0.28f, h * 0.15f)); p.LineTo(new Vector2(w * 0.85f, h * 0.5f)); p.LineTo(new Vector2(w * 0.28f, h * 0.85f)); p.ClosePath(); p.Fill();
        }

        /// <summary>Seçici pencerede (karşılaştırma sayfasındaki CHANGE PLAYER): aynı liste, kaydırılabilir kutuda.</summary>
        public static void ShowPicker(Player self, Action<Player> onPick)
        {
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.AddToClassList("wide"); card.AddToClassList("cmp-picker");
            var t = new Label($"COMPARE {self.Name.ToUpperInvariant()} WITH…"); t.AddToClassList("modal-title"); t.style.alignSelf = Align.FlexStart; card.Add(t);
            var sv = new ScrollView(ScrollViewMode.Vertical); sv.style.height = 460; sv.style.marginTop = 6;
            sv.Add(BuildPicker(self, p => { UIShell.Instance.CloseModal(); onPick(p); }));
            card.Add(sv);
            var actions = new VisualElement(); actions.AddToClassList("row"); actions.AddToClassList("modal-actions"); actions.style.marginTop = 12; actions.style.justifyContent = Justify.FlexEnd;
            var close = new Button(() => UIShell.Instance.CloseModal()) { text = "CANCEL" }; close.AddToClassList("setup-btn"); close.AddToClassList("compact"); actions.Add(close);
            card.Add(actions);
            UIShell.Instance.ShowModal(card);
        }
    }
}
