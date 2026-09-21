using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using UnityEngine.UIElements;
using Position = SuperLig.Core.Model.Position;   // UIElements.Position ile çakışmayı önler

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Oyuncu sayfası (FM "Player › Overview" düzeni, bkz. Şema 12). Herhangi bir listede oyuncuya tıklayınca açılır; "‹" ile geri.
    /// Üst: kimlik kartı · sözleşme kartı · antrenör özeti (CA / PA yıldızı).
    /// Orta: mevki haritası + rol/görev · nitelikler (Teknik / Zihinsel / Fizik; kaleciye Kaleci; FM ölçeği 1–20) · bilgi paneli.
    /// Alt widget'lar: FITNESS · TRAINING · CONTRACT · BANS · FORM · SEASON STATS · TRANSFER STATUS.
    /// Alınmayanlar (karar 2026-09-12): Dynamics, Biography, Playing Time Pathway, Plans, Career Stats.
    /// Elimizde olmayan veriler yer tutucu (soluk metin) — ilgili sistem gelince dolacak.
    /// </summary>
    public sealed class PlayerPage : Page
    {
        private readonly Player _p;
        private Position _hlPos;   // Highlight: hangi mevkinin nitelikleri vurgulansın (varsayılan ana mevki)
        private static bool s_hlOn = true;   // Highlight açık/kapalı (onay kutusu; oturum boyunca hatırlanır)
        public PlayerPage(Player p) { _p = p; _hlPos = p.Position; }

        public override string Id => "player";
        public override string Title => _p.Name;
        public override string Icon => "☺";
        public override IReadOnlyList<string> Tabs => null;   // Şimdilik yalnızca Overview; FM'in diğer sekmeleri açık nokta

        public override VisualElement Build(string tab)
        {
            var club = _p.ClubId.HasValue ? World.GetClub(_p.ClubId.Value) : null;
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.AddToClassList("page");
            var root = scroll.contentContainer;

            // --- Başlık: geri, ad, alt satır ---
            var head = new VisualElement(); head.AddToClassList("row"); head.AddToClassList("player-head");
            var back = new Button(() => UIShell.Instance.Back()) { text = "‹", tooltip = "Back" }; back.AddToClassList("back-btn");
            head.Add(back);
            var titles = new VisualElement();
            var name = new Label(_p.Name); name.AddToClassList("player-name"); titles.Add(name);
            var sub = new Label($"{PositionFormat.Fm(_p.Position, _p.AltPositions)}  ·  {club?.Name ?? "Free agent"}  ·  {_p.Age} years old  ·  {_p.Nation}"); sub.AddToClassList("player-sub"); titles.Add(sub);
            head.Add(titles);
            root.Add(head);

            // --- Üst kartlar ---
            root.Add(Row(IdentityCard(club), ContractCard(club), CoachSummaryCard(club)));

            // --- Orta: mevkiler · nitelikler · bilgi ---
            root.Add(Row(PositionsPanel(), AttributesPanel(), InfoPanel()));

            // --- Widget satırı 1 ---
            root.Add(Row(
                FitnessWidget(),
                PlaceholderWidget("TRAINING", "Training focus: —", "Intensity: —", "Training rating: —", "", "Coming with the Training screen"),
                PlaceholderWidget("CONTRACT", $"Wage: {WageModel.Annual(_p.Wage)}", "Bonuses / clauses: —", "Expires: —", "", "Coming with finances and transfers"),
                PlaceholderWidget("BANS", "No bans", "", "Süper Lig · Cup 1 · Cup 2 · UEFA: card counters arrive with the match engine")));

            // --- Widget satırı 2 ---
            root.Add(Row(
                FormWidget(),
                SeasonStatsWidget(),
                PlaceholderWidget("TRANSFER STATUS", "Not transfer listed", "Loan status: —", "Instructions: —", "", "Coming with the transfer system")));

            return scroll;
        }

        // ---------- Üst kartlar ----------
        private VisualElement IdentityCard(Club club)
        {
            var w = Widget(null, out var body, 1.2f);
            var row = new VisualElement(); row.AddToClassList("row");
            var photo = new Label(Initials(_p.Name)); photo.AddToClassList("photo"); row.Add(photo);
            var col = new VisualElement(); col.style.marginLeft = 10; col.style.justifyContent = Justify.Center;
            col.Add(Flags.WithName(_p.Nation, "hdr-strong"));
            col.Add(Line($"{_p.Age} years old", null));
            col.Add(Line($"{_p.HeightCm} cm · {_p.WeightKg} kg", "muted"));
            col.Add(Line("Caps: —", "muted"));
            row.Add(col);
            body.Add(row);
            return w;
        }

        private VisualElement ContractCard(Club club)
        {
            var w = Widget(null, out var body, 1.2f);
            body.Add(Line(club != null ? $"Contracted to {club.Name}" : "Free agent", "hdr-strong"));
            body.Add(Line($"Value: {Money.Format(_p.Value)}" + (_p.ValueFromData ? "" : "  (estimated)"), null));
            body.Add(Line($"Wage: {WageModel.Annual(_p.Wage)}  ({WageModel.Weekly(_p.Wage)}) · contract until: —", null));
            body.Add(Line("Squad status: —", "muted"));
            return w;
        }

        private VisualElement CoachSummaryCard(Club club)
        {
            var w = Widget(null, out var body, 1.6f);
            body.Add(Line("COACH SUMMARY", "widget-title"));
            var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center; row.style.marginTop = 2;
            var (caLo, caHi) = Knowledge.CaRange(World, MyClub, _p);
            row.Add(MakeStars(caLo, false, 16, caHi));
            var txt = new Label(SummaryText(club)); txt.AddToClassList("hdr-strong"); txt.style.marginLeft = 10; row.Add(txt);
            // Sağda bilgi düzeyi rozeti (renkli): FULL yeşil · GOOD açık yeşil · FAIR sarı · VAGUE kırmızı — yıldızların yanında, nitelik başlığında ayrıca yazmaz
            var sp = new VisualElement(); sp.style.flexGrow = 1; row.Add(sp);
            row.Add(ScoutBadge());
            body.Add(row);
            var (paLo, paHi) = Knowledge.PaRange(World, MyClub, _p);
            body.Add(Line("POTENTIAL ABILITY" + (paHi > paLo ? "   (white = uncertain range)" : ""), "tiny-title"));
            var paRow = new VisualElement(); paRow.AddToClassList("row"); paRow.style.alignItems = Align.Center; paRow.style.marginTop = 2;
            paRow.Add(MakeStars(paLo, true, 16, paHi));                 // CA ile aynı boy, sola dayalı (stars kutusu kendi içinde ortalar)
            // Sağda: scout görevi (tam bilinmeyen oyuncu, draft kapalı) — İKİ düğme (karar: üçüncü "1 ay" yıldızları boğuyordu): 1 hafta (bir basamak) / tam rapor
            // (yaklaşık süre bilinmezliğe göre: vague ~2 ay, fair ~1 ay, good ~2 hafta; gerçek süre ±1 hafta, kesin gün gösterilmez), ücret kasadan; sürüyorsa yaklaşık kalan
            var my = MyClub;
            if (my != null && !World.Draft.Active && !Knowledge.IsKnown(World, my, _p))
            {
                var sp2 = new VisualElement(); sp2.style.flexGrow = 1; paRow.Add(sp2);
                var c = GameConfig.Current;
                var active = my.ScoutAssignments.FirstOrDefault(a => a.PlayerId == _p.Id);
                if (active != null)
                {
                    int left = Math.Max(0, (active.Due - World.Calendar.Today).Days);
                    string when = !active.Full ? $"in {left} day{(left == 1 ? "" : "s")}" : left <= 5 ? "due any day now" : $"in {GameSession.ApproxDuration(left)}";
                    var l = Muted($"Scouting… · {(active.Full ? "full report" : "report")} {when}"); l.style.fontSize = 11; paRow.Add(l);
                }
                else
                {
                    int level = Knowledge.LevelIndex(World, my, _p);   // 0 vague · 1 fair · 2 good
                    Button Btn(string text, ScoutMode mode, string tip)
                    {
                        var (fee, days, steps) = GameSession.ScoutTerms(mode, level);
                        string approx = GameSession.ApproxDuration(days);
                        string what = mode == ScoutMode.Full ? "until he is fully scouted" : "for a week";
                        string effect = mode == ScoutMode.Full ? $"The full report should take {approx} — give or take a week — and comes back with every attribute exact."
                                      : $"The report arrives in {days} days and improves what you know of him by one step (vague → fair → good; a full assignment is needed for exact values).";
                        var b = new Button(() =>
                        {
                            // FM'deki gibi onay penceresi: soru + gerekçe + ücret; Yes → komut
                            UIShell.Instance.Confirm("Scout Player",
                                $"Ask the scouting pool to scout {_p.Name} {what}?",
                                $"Your scouts already work within their own budget, but a priority assignment still carries a financial cost covering travel, accommodation and general expenses. " +
                                $"This assignment costs {Money.Format(fee)}, paid from your cash now (you have {Money.Format(my.TransferBudget)}). " + effect,
                                () =>
                                {
                                    var r = Boot.Send(new ScoutPlayerCommand { PlayerId = _p.Id, Mode = mode });
                                    UIShell.Instance.Toast(r.Message);
                                    if (r.Ok) { UIShell.Instance.Rebuild(); UIShell.Instance.RefreshTopbarPublic(); }
                                });
                        }) { text = text, tooltip = tip };   // fiyat ve süre düğmede değil, onay penceresinde (karar)
                        b.AddToClassList("tool-btn"); b.style.marginLeft = 6; b.style.height = 24; b.style.fontSize = 11;
                        return b;
                    }
                    if (level < 2)   // good'a ulaşmış oyuncuda kısa görev bir şey vermez; yalnızca tam görev
                        paRow.Add(Btn("SCOUT 1 WEEK", ScoutMode.Week, $"A scout follows him for a week: knowledge improves one step (vague → fair → good). {Money.Format(GameSession.ScoutTerms(ScoutMode.Week, level).fee)} from your cash — you confirm first."));
                    paRow.Add(Btn("SCOUT UNTIL FULL", ScoutMode.Full, $"A scout stays on him until every attribute is exact: {Money.Format(GameSession.ScoutTerms(ScoutMode.Full, level).fee)}, {GameSession.ApproxDuration(GameSession.ScoutTerms(ScoutMode.Full, level).days)} give or take a week (the less is known, the longer and dearer) — you confirm first."));
                }
            }
            body.Add(paRow);
            return w;
        }

        /// <summary>Bilgi düzeyi rozeti: "SCOUTING · GOOD" gibi, düzeye göre renkli (full yeşil, good açık yeşil, fair sarı, vague kırmızı).</summary>
        private VisualElement ScoutBadge()
        {
            string lbl = Knowledge.InfoLabel(World, MyClub, _p);
            // Görev sürüyorsa rozet "SCOUTING…" (mavi) — karar: Yes denince kartta scouting yazsın; ipucunda rapor ne zaman (tam raporda yaklaşık)
            var active = MyClub?.ScoutAssignments.FirstOrDefault(a => a.PlayerId == _p.Id);
            if (active != null && lbl != "full")
            {
                int left = Math.Max(0, (active.Due - World.Calendar.Today).Days);
                var sb = new Label("SCOUTING…"); sb.AddToClassList("neg-tag"); sb.style.marginRight = 0; sb.style.backgroundColor = new UnityEngine.Color(0.22f, 0.52f, 0.86f);
                sb.tooltip = active.Full ? $"A scout is on him — the full report should be back {(left <= 5 ? "any day now" : "in " + GameSession.ApproxDuration(left))} (currently known as {lbl})."
                                         : $"A scout is on him — report in {left} day{(left == 1 ? "" : "s")} (currently known as {lbl}).";
                return sb;
            }
            var color = lbl == "full" ? AttrHigh : lbl == "good" ? new UnityEngine.Color(0.66f, 0.86f, 0.36f) : lbl == "fair" ? AttrMid : AttrLow;
            var b = new Label($"SCOUTING · {lbl.ToUpperInvariant()}"); b.AddToClassList("neg-tag"); b.style.marginRight = 0; b.style.backgroundColor = color;
            b.tooltip = lbl == "full" ? "Fully known: every value is exact."
                      : $"Known as {lbl}: current ability and attributes are shown as ranges (CA ±{Knowledge.CaWidth(World, MyClub, _p):0.#}★). Signing the player reveals everything.";
            return b;
        }

        /// <summary>İlk taslak: kulüp içi OVR sırasına göre rol + potansiyel farkı.</summary>
        private string SummaryText(Club club)
        {
            if (club == null) return "Free agent";
            var ordered = World.PlayersOf(club).OrderByDescending(x => x.Ovr).ToList();
            int rank = ordered.FindIndex(x => x.Id == _p.Id) + 1;
            string role = rank <= 11 ? "First-team regular" : rank <= 18 ? "Rotation player" : "Backup";
            double gap = _p.PotentialRange.high - _p.CurrentStars;   // gösterilen üst sınıra göre (gerçek PA gizli)
            return role + (gap >= 1.0 ? " who could still improve" : gap >= 0.5 ? " with a little room to improve" : "");
        }

        // ---------- Orta ----------
        private VisualElement PositionsPanel()
        {
            var w = Widget("POSITIONS", out var body, 0f);
            w.style.width = 230; w.style.flexShrink = 0;
            body.Add(Pitch());
            body.Add(Line(PositionFormat.Fm(_p.Position, _p.AltPositions), "muted-center"));
            body.Add(Line("ROLE AND DUTY", "tiny-title"));
            body.Add(Line("Roles and duties arrive with Tactics", "muted"));
            return w;
        }

        private static readonly Dictionary<Position, (float x, float y)> PosXY = new Dictionary<Position, (float, float)>
        {
            { Position.GK, (50, 93) }, { Position.CB, (50, 80) }, { Position.RB, (84, 78) }, { Position.LB, (16, 78) },
            { Position.CDM, (50, 64) }, { Position.CM, (50, 52) }, { Position.RM, (84, 52) }, { Position.LM, (16, 52) },
            { Position.CAM, (50, 38) }, { Position.RW, (84, 32) }, { Position.LW, (16, 32) }, { Position.CF, (50, 24) }, { Position.ST, (50, 12) },
        };

        /// <summary>Saha krokisi: bizim kale altta; ana mevki yeşil, alternatifler turuncu. Noktaya tıklanınca Highlight o mevkiye geçer (seçili nokta beyaz halkalı).</summary>
        private VisualElement Pitch()
        {
            var pitch = new VisualElement(); pitch.AddToClassList("pitch");
            VisualElement Part(string cls) { var v = new VisualElement(); v.AddToClassList(cls); pitch.Add(v); return v; }
            Part("pitch-half"); Part("pitch-circle"); Part("pitch-box-top"); Part("pitch-box-bottom");
            foreach (var alt in _p.AltPositions) pitch.Add(Dot(alt, false));
            pitch.Add(Dot(_p.Position, true));
            return pitch;
        }

        private VisualElement Dot(Position pos, bool main)
        {
            var d = new VisualElement(); d.AddToClassList("pos-dot"); d.AddToClassList(main ? "main" : "alt");
            if (pos == _hlPos) d.AddToClassList("selected");
            var (x, y) = PosXY.TryGetValue(pos, out var xy) ? xy : (50f, 50f);
            d.style.position = UnityEngine.UIElements.Position.Absolute;
            d.style.left = Length.Percent(x); d.style.top = Length.Percent(y);
            d.style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
            d.tooltip = PositionFormat.Fm(pos, System.Array.Empty<Position>()) + (pos == _hlPos ? " (highlighted)" : " — click to highlight");
            d.RegisterCallback<ClickEvent>(_ => { if (_hlPos != pos) { _hlPos = pos; UIShell.Instance.Rebuild(); } });
            return d;
        }

        private VisualElement AttributesPanel()
        {
            var w = Widget(null, out var body, 1f);

            // Highlight (FM'deki gibi): sahadaki mevki noktasına tıklanınca o mevkinin OVR'ında kullanılan nitelikler çerçeveyle vurgulanır
            var hl = new VisualElement(); hl.AddToClassList("row"); hl.AddToClassList("hl-row");
            var hlRows = new List<VisualElement>();   // vurgulanabilir satırlar (seçili mevkide ağırlığı > 0); onay kutusu çubuk tonunu yerinde değiştirir
            var check = new VisualElement(); check.AddToClassList("checkbox"); check.EnableInClassList("on", s_hlOn); check.tooltip = "Frame the attributes used in the highlighted position's rating (cyan = key, teal = secondary)";
            var box = new VisualElement(); box.AddToClassList("box"); var tick = new Label("✓"); tick.AddToClassList("tick"); box.Add(tick); check.Add(box);
            check.RegisterCallback<ClickEvent>(_ => { s_hlOn = !s_hlOn; check.EnableInClassList("on", s_hlOn); foreach (var r in hlRows) ApplyHighlight(r, s_hlOn); });
            hl.Add(check);
            var hlLabel = new Label($"Highlight: {PositionFormat.Fm(_hlPos, System.Array.Empty<Position>())}"); hlLabel.AddToClassList("wline"); hlLabel.AddToClassList("hdr-strong"); hl.Add(hlLabel);
            var hlNote = new Label("cyan frame = key attribute for this position, teal = secondary · click a position on the pitch to change"); hlNote.AddToClassList("wline"); hlNote.AddToClassList("muted"); hlNote.style.marginLeft = 10; hl.Add(hlNote);
            body.Add(hl);   // bilgi düzeyi etiketi artık COACH SUMMARY kartında, yıldızların yanında (ScoutBadge)

            var cols = new VisualElement(); cols.AddToClassList("row");
            // Sütun sırası saha oyuncusunda Technical · Mental · Physical; kalecide Technical'ın yerine (ilk sütun) Goalkeeping gelir
            var groups = AttrInfo.Groups.Where(g => g.name != "Goalkeeping" && g.name != "Technical").ToList();
            groups.Insert(0, AttrInfo.Groups.First(g => g.name == (_p.IsGoalkeeper ? "Goalkeeping" : "Technical")));
            foreach (var (gname, attrs) in groups)
            {
                var col = new VisualElement(); col.AddToClassList("attr-col");
                col.Add(Line(gname.ToUpperInvariant(), "attr-title"));
                // Satırlar ada göre sıralı. Kaleci bloğunda Short/Long Passing yerine tek "Passing" satırı (ikisinin ortalaması; FM'deki gibi).
                bool known = Knowledge.IsKnown(World, MyClub, _p);
                var rows = attrs.Select(a => { var (lo, hi) = Knowledge.AttrRange(World, MyClub, _p, a); return (name: AttrInfo.Name(a), code: AttrInfo.Code(a), lo, hi, w: RatingCalculator.WeightOf(_hlPos, a)); }).ToList();
                if (gname == "Goalkeeping")
                {
                    var (plo, phi) = Knowledge.AttrRange(World, MyClub, _p, Attr.ShortPassing);
                    int pv = Attributes.ToFm(AttrInfo.GkPassing(_p.Attributes));
                    rows.Add(("Passing", "Pas", known ? pv : Math.Max(1, pv - (_p.Attributes.Fm(Attr.ShortPassing) - plo)), known ? pv : Math.Min(20, pv + (phi - _p.Attributes.Fm(Attr.ShortPassing))),
                              Math.Max(RatingCalculator.WeightOf(_hlPos, Attr.ShortPassing), RatingCalculator.WeightOf(_hlPos, Attr.LongPassing))));
                }
                foreach (var r in rows.OrderBy(x => x.name, StringComparer.Ordinal)) { var row = AttrRow(r.name, r.code, r.lo, r.hi, r.w); if (r.w > 0) hlRows.Add(row); col.Add(row); }
                if (gname == "Physical")
                {
                    col.Add(PlainRow("Height", _p.HeightCm + " cm"));
                    col.Add(PlainRow("Weight", _p.WeightKg + " kg"));
                }
                cols.Add(col);
            }
            if (cols.childCount > 0) cols[cols.childCount - 1].style.marginRight = 0;
            body.Add(cols);
            return w;
        }

        /// <summary>
        /// Nitelik satırı; v = FM ölçeği 1–20. Çubuk ad sütununun altında (20 = tam genişlik), sayı ve çubuk değere göre renkli.
        /// weight &gt; 0 → seçili mevkinin OVR'ında kullanılan nitelik: satır cyan çerçeveli (Highlight onay kutusu açıksa).
        /// </summary>
        /// <summary>OVR ağırlığı bu değer ve üstü → ANA nitelik (cyan çerçeve, .hl); altı → İKİNCİL (soluk teal çerçeve, .hl2). Ağırlıklar mevki başına toplam 100 (RatingCalculator).</summary>
        private const double HlPrimaryWeight = 8;

        /// <summary>Vurgu (deneme 5): seçili mevkide kullanılan niteliğin satırı çerçeveli — ana nitelik (ağırlık ≥ 8) cyan, ikincil (2–7) soluk teal (USS .attr-row.hl / .hl2).
        /// Nitelik adları her zaman kalın (karar: daha iyi okunuyor). Denenip vazgeçilenler: beyaz çerçeve (karışık), koyu çubuk, yalnızca kalın ad.</summary>
        private static void ApplyHighlight(VisualElement row, bool on)
        {
            double w = row.userData is double d ? d : 0;
            row.EnableInClassList("hl", on && w >= HlPrimaryWeight);
            row.EnableInClassList("hl2", on && w > 0 && w < HlPrimaryWeight);
        }

        private static VisualElement AttrRow(string attrName, string code, int lo, int hi, double weight = 0)
        {
            bool range = hi > lo;
            int mid = (lo + hi + 1) / 2;
            var c = AttrColor(range ? mid : lo);
            var row = new VisualElement(); row.AddToClassList("attr-row");
            row.userData = weight;
            if (weight > 0) row.tooltip = $"{(weight >= HlPrimaryWeight ? "Key" : "Secondary")} attribute for this position (rating weight {weight:0} of 100)";
            var box = new VisualElement(); box.AddToClassList("attr-namebox");
            var fill = new VisualElement(); fill.AddToClassList("attr-fill");
            // Kısmen tanınan oyuncu: çubuk alt sınıra kadar dolu (belirsiz bölge çizilmez; aralık sağdaki rakamda görünür)
            fill.style.width = Length.Percent(lo * 100f / Attributes.FmMax);
            fill.style.backgroundColor = new UnityEngine.Color(c.r, c.g, c.b, 0.28f);
            box.Add(fill);
            var name = new Label(attrName); name.AddToClassList("attr-name"); name.tooltip = code;
            box.Add(name);
            if (weight > 0 && s_hlOn) ApplyHighlight(row, true);
            var val = new Label(range ? $"{lo}–{hi}" : lo.ToString()); val.AddToClassList("attr-val"); val.style.color = c;
            if (range) val.AddToClassList("range");                       // aynı font boyu ve kalınlık; yalnızca daha geniş kutu
            row.Add(box); row.Add(val);
            return row;
        }

        private static VisualElement PlainRow(string k, string v)
        {
            var row = new VisualElement(); row.AddToClassList("attr-row");
            var box = new VisualElement(); box.AddToClassList("attr-namebox");
            var name = new Label(k); name.AddToClassList("attr-name"); box.Add(name);
            var val = new Label(v); val.AddToClassList("attr-val"); val.AddToClassList("dim");
            row.Add(box); row.Add(val);
            return row;
        }

        private VisualElement InfoPanel()
        {
            var w = Widget(null, out var body, 0f);
            w.style.width = 210; w.style.flexShrink = 0;
            body.Add(Line("PREFERRED FOOT", "tiny-title"));
            body.Add(Line((_p.PreferredFoot == Foot.Left ? "Left" : "Right") + $"  ·  weak foot {new string('★', _p.WeakFoot)}", null));
            body.Add(Line("SKILL MOVES", "tiny-title"));
            body.Add(Line(new string('★', _p.SkillMoves), null));
            body.Add(Line("REPUTATION", "tiny-title"));
            body.Add(Line("— (reputation system later)", "muted"));
            body.Add(Line("PERSONALITY", "tiny-title"));
            body.Add(Line("— (personality system later)", "muted"));
            body.Add(Line("MEDIA DESCRIPTION", "tiny-title"));
            body.Add(Line("—", "muted"));
            body.Add(Line("PLAYER TRAITS", "tiny-title"));
            if (_p.PlayStyles.Count == 0) body.Add(Line("None", "muted"));
            foreach (var s in _p.PlayStyles) body.Add(Line("• " + s, null));
            return w;
        }

        // ---------- Alt widget'lar ----------
        private VisualElement FitnessWidget()
        {
            var w = Widget("FITNESS", out var body, 1f);
            body.Add(Line(_p.Injured ? "Injured" : _p.Sharpness < 60 ? "Lacking match sharpness" : "Fully fit", "hdr-strong"));
            body.Add(Meter("Condition", _p.Condition));
            body.Add(Meter("Match sharpness", _p.Sharpness));
            body.Add(Line("Injury risk: —", "muted"));
            return w;
        }

        private VisualElement FormWidget()
        {
            var w = Widget("FORM", out var body, 1f);
            var last = _p.RecentRatings.Skip(Math.Max(0, _p.RecentRatings.Count - 10)).ToList();
            if (last.Count == 0) body.Add(Line("No matches played yet", "muted"));
            else
            {
                var bars = new VisualElement(); bars.AddToClassList("form-bars");
                foreach (var r in last)
                {
                    var b = new VisualElement(); b.AddToClassList("bar");
                    b.style.height = 4f + (float)(Math.Max(0, Math.Min(10, r)) / 10.0) * 36f;
                    b.EnableInClassList("good", r >= 7.0); b.EnableInClassList("bad", r < 6.0);
                    b.tooltip = r.ToString("0.0");
                    bars.Add(b);
                }
                body.Add(bars);
            }
            body.Add(Line($"Av. rating {(_p.RecentRatings.Count == 0 ? "—" : _p.AvgRating.ToString("0.00"))}  ·  {_p.Goals} goals  ·  {_p.Assists} assists", "muted"));
            return w;
        }

        private VisualElement SeasonStatsWidget()
        {
            var w = Widget("SEASON STATS", out var body, 1.6f);
            body.Add(StatRow("COMPETITION", "APPS", "GLS", "AST", "AV RAT", true));
            body.Add(StatRow("Süper Lig", _p.SubApps > 0 ? $"{_p.Apps} ({_p.SubApps})" : _p.Apps.ToString(), _p.Goals.ToString(), _p.Assists.ToString(), _p.RecentRatings.Count == 0 ? "—" : _p.AvgRating.ToString("0.00"), false));
            body.Add(StatRow("Cup 1", "—", "—", "—", "—", false));
            body.Add(StatRow("Cup 2", "—", "—", "—", "—", false));
            body.Add(StatRow("UEFA", "—", "—", "—", "—", false));
            body.Add(Line("Per-competition stats arrive with the match engine", "muted"));
            return w;
        }

        private static VisualElement StatRow(string a, string b, string c, string d, string e, bool header)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("stat-row"); if (header) row.AddToClassList("head");
            Label L(string t, float wdt, bool num) { var l = new Label(t); l.AddToClassList("stat-cell"); if (num) l.AddToClassList("num"); if (wdt > 0) l.style.width = wdt; else l.style.flexGrow = 1; return l; }
            row.Add(L(a, 0, false)); row.Add(L(b, 56, true)); row.Add(L(c, 44, true)); row.Add(L(d, 44, true)); row.Add(L(e, 60, true));
            return row;
        }

        // ---------- Yardımcılar (Widget/Row/Line/PlaceholderWidget: Page tabanında) ----------
        private static VisualElement Meter(string label, int pct)
        {
            var row = new VisualElement(); row.AddToClassList("meter-row");
            var l = new Label($"{label}  {pct}%"); l.AddToClassList("wline"); row.Add(l);
            var m = new VisualElement(); m.AddToClassList("meter");
            var f = new VisualElement(); f.AddToClassList("meter-fill"); f.style.width = Length.Percent(pct);
            f.AddToClassList(pct >= 75 ? "fill-hi" : pct >= 50 ? "fill-mid" : "fill-lo");
            m.Add(f); row.Add(m);
            return row;
        }

        private static string Initials(string name)
        {
            var parts = (name ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return "?";
            return parts.Length == 1 ? parts[0].Substring(0, 1).ToUpperInvariant() : (parts[0].Substring(0, 1) + parts[parts.Length - 1].Substring(0, 1)).ToUpperInvariant();
        }
    }
}
