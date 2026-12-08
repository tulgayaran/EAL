using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using UnityEngine.UIElements;
using Position = SuperLig.Core.Model.Position;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Oyuncu listesi filtresi (FM'in NEW PLAYER SEARCH penceresinin sadeleştirilmişi): her oyuncu listesinde (draft, scouting, arama, kadro, imza, kısa liste, bireysel antrenman) araç şeridinde tek bir
    /// **FILTER** düğmesi vardır; tıklayınca ayrı pencere açılır — solda mevki krokisi (noktalar çoklu seçilir), yaş aralığı (− / + ve liste), transfer ve kiralık listesi durumu (Any / Listed / Not Listed; gidişi anlaşılmış,
    /// pencere açılışını bekleyen oyuncu listede sayılmaz), sağda ad ve soyad başlangıcı (Name / Surname), scout bilgi derecesi (en az …), değer, 1 yıllık maliyet, CA ve PA aralıkları. CLEAR hepsini temizler, CANCEL taslağı atar, ✓ OK uygular; düğme etkin ölçüt sayısını yazar
    /// ("FILTER · 3"). Filtre sayfa nesnesinde durur: sekme / sayfa yeniden çizilince korunur. Rol, scout tavsiyesi ve nitelik seçici yoktur.
    /// </summary>
    internal sealed class PlayerFilter
    {
        public const int AgeLo = 15, AgeHi = 45;
        public readonly HashSet<Position> Positions = new HashSet<Position>();   // boş = her mevki; doluysa ana ya da yan mevkisi listede olan
        public bool WingBackL, WingBackR;   // kanat bek noktaları (oyunun 12 mevkisinden biri değil; kanat bek puanı — PositionFit.WingBackRating — kapsama planının eşiğinde ya da üstünde: accomplished); mevkilerle VEYA
        public int AgeMin = AgeLo, AgeMax = AgeHi;
        public int Transfer, Loan;        // 0 any · 1 listed · 2 not listed
        public int Knowledge;             // 0 any · 1 en az fair · 2 en az good · 3 full (scout tahminiyle tam bilinen de — rozette ikisi de FULL)
        public readonly PlayerCols.NumRange Value = new PlayerCols.NumRange(), Cost = new PlayerCols.NumRange(), Ca = new PlayerCols.NumRange(), Pa = new PlayerCols.NumRange();   // €M / €M / yıldız / yıldız
        // Ad ve soyad BAŞLANGICI (Name / Surname kutuları): tek harf yeter, boş = sınırsız; aksan ve büyük-küçük harf duyarsız (Core.Data.PlayerSearch.NameStarts). Parçalar yazıldıkça bir kez çıkarılır.
        private string _firstName = "", _surname = ""; private string[] _firstQ = new string[0], _surQ = new string[0];
        public string FirstName { get => _firstName; set { _firstName = value ?? ""; _firstQ = Core.Data.PlayerSearch.Tokens(_firstName); } }
        public string Surname { get => _surname; set { _surname = value ?? ""; _surQ = Core.Data.PlayerSearch.Tokens(_surname); } }

        private static World World => GameBootstrap.Instance.World;
        private static Club Viewer => GameBootstrap.Instance.MyClub;

        public bool AgeActive => AgeMin > AgeLo || AgeMax < AgeHi;
        /// <summary>Etkin ölçüt sayısı (düğmede yazılır).</summary>
        public bool PositionsActive => Positions.Count > 0 || WingBackL || WingBackR;
        public int Count => (PositionsActive ? 1 : 0) + (AgeActive ? 1 : 0) + (Transfer != 0 ? 1 : 0) + (Loan != 0 ? 1 : 0) + (Knowledge != 0 ? 1 : 0) + (Value.Empty ? 0 : 1) + (Cost.Empty || !Core.Model.Knowledge.DraftPhase(World) ? 0 : 1) + (Ca.Empty ? 0 : 1) + (Pa.Empty ? 0 : 1) + (_firstQ.Length > 0 ? 1 : 0) + (_surQ.Length > 0 ? 1 : 0);
        public bool Active => Count > 0;

        public void Clear()
        {
            Positions.Clear(); WingBackL = WingBackR = false; AgeMin = AgeLo; AgeMax = AgeHi; Transfer = Loan = Knowledge = 0;
            Value.Min = Value.Max = Cost.Min = Cost.Max = Ca.Min = Ca.Max = Pa.Min = Pa.Max = "";
            FirstName = ""; Surname = "";
        }

        public void CopyFrom(PlayerFilter o)
        {
            Positions.Clear(); foreach (var p in o.Positions) Positions.Add(p); WingBackL = o.WingBackL; WingBackR = o.WingBackR;
            AgeMin = o.AgeMin; AgeMax = o.AgeMax; Transfer = o.Transfer; Loan = o.Loan; Knowledge = o.Knowledge;
            Value.Min = o.Value.Min; Value.Max = o.Value.Max; Cost.Min = o.Cost.Min; Cost.Max = o.Cost.Max; Ca.Min = o.Ca.Min; Ca.Max = o.Ca.Max; Pa.Min = o.Pa.Min; Pa.Max = o.Pa.Max;
            FirstName = o.FirstName; Surname = o.Surname;
        }

        /// <summary>Bilgi derecesi sırası: none 0 · poor 1 · fair 2 · good 3 · scouted 4 · full 5 (Knowledge.InfoLabel). FILTER seçeneğinin sırası (KnowledgeLabels) eşiğin kendisidir: 1 → en az poor … 4 → FULL rozeti.</summary>
        public static int KnowledgeRank(string label) => label switch { "full" => 5, "scouted" => 4, "good" => 3, "fair" => 2, "poor" => 1, _ => 0 };

        /// <summary>Oyuncu ölçütleri karşılıyor mu. CA / PA bilgiye göre aralığın üst ucuyla (sıralama anahtarıyla aynı: tanınmayan oyuncu iyimser okunur).</summary>
        public bool Match(Player p)
        {
            if (p == null) return false;
            if ((_firstQ.Length > 0 || _surQ.Length > 0) && !Core.Data.PlayerSearch.NameStarts(p, _firstQ, _surQ)) return false;   // ad / soyad başlangıcı (ucuz: adların kelimeleri önbellekli)
            if (PositionsActive && !Positions.Contains(p.Position) && !p.AltPositions.Any(Positions.Contains) && !(Positions.Contains(Position.ST) && (p.Position == Position.CF || p.AltPositions.Contains(Position.CF)))   // ST seçimi CF'yi de kapsar (kapsama planıyla aynı: ST = ST / CF)
                && !(WingBackL && Core.Rating.PositionFit.WingBackRating(p, false) >= Core.Rating.SquadCoverage.MinRating) && !(WingBackR && Core.Rating.PositionFit.WingBackRating(p, true) >= Core.Rating.SquadCoverage.MinRating)) return false;
            if (p.Age < AgeMin || p.Age > AgeMax) return false;
            if (Transfer != 0 || Loan != 0)
            {   // gidişi anlaşılmış oyuncu (onaylanmış transfer — World.Leaving — ya da anlaşılmış kiralık; pencere açılışını bekliyor) piyasada değildir: listede sayılmaz
                var w = World; bool agreed = w != null && (w.Leaving(p) != null || w.LoanLive(p.Id) is PlayerLoan lo && lo.Status == LoanStatus.Arranged && lo.FromClubId == p.ClubId);
                bool tl = p.TransferListed && !agreed, ll = p.LoanListed && !agreed;
                if (Transfer == 1 && !tl || Transfer == 2 && tl) return false;
                if (Loan == 1 && !ll || Loan == 2 && ll) return false;
            }
            if (Knowledge > 0 && KnowledgeRank(Core.Model.Knowledge.InfoLabel(World, Viewer, p)) < Knowledge) return false;
            if (!Value.Empty && !Value.Has(Core.Model.Knowledge.ValueEstimate(World, Viewer, p), 1e6)) return false;   // aralıkta ortası (sıralamayla aynı; gerçek değer sızmaz)
            if (!Cost.Empty && Core.Model.Knowledge.DraftPhase(World) && !Cost.Has(PlayerCols.CostSeen(p), 1e6)) return false;   // 1 yıllık maliyet yalnız draft'ta (sonra başkasının maaşı gizli)
            if (!Ca.Empty && !Ca.Has(Core.Model.Knowledge.CaRange(World, Viewer, p).high)) return false;
            if (!Pa.Empty && !Pa.Has(Core.Model.Knowledge.PaRange(World, Viewer, p).high)) return false;
            return true;
        }

        /// <summary>Süzülmüş liste.</summary>
        public List<Player> Apply(IEnumerable<Player> src) => Active ? src.Where(Match).ToList() : src.ToList();

        // =====================================================================
        // Düğme ve pencere
        // =====================================================================
        /// <summary>Araç şeridindeki FILTER düğmesi ve yanındaki CLEAR: FILTER etkin ölçüt sayısını yazar ("FILTER · 2", turuncu kenar), tıklayınca pencere; CLEAR pencereyi açmadan bütün ölçütleri
        /// sıfırlar (filtre boşken kapalı). İkisinde de onApplied (sayfa listeyi yeniler). Döner: iki düğmeyi taşıyan satır.</summary>
        public VisualElement MakeButton(Action onApplied, string tooltip = "Filter the list — positions, age, status, name, knowledge, value, cost, ability")
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center; row.style.flexShrink = 0;
            var b = new Button { tooltip = tooltip }; b.AddToClassList("tool-btn"); b.AddToClassList("pf-btn");
            var clear = new Button { text = "CLEAR", tooltip = "Reset every filter without opening the window" }; clear.AddToClassList("tool-btn"); clear.AddToClassList("pf-clear-btn");
            void Refresh() { b.text = Active ? $"FILTER · {Count}" : "FILTER"; b.EnableInClassList("active", Active); clear.SetEnabled(Active); }
            b.clicked += () => Show(() => { Refresh(); onApplied?.Invoke(); });
            clear.clicked += () => { Clear(); Refresh(); onApplied?.Invoke(); };
            Refresh();
            row.Add(b); row.Add(clear);
            return row;
        }

        /// <summary>Kroki noktaları: 12 mevki + iki kanat bek (pos = null; WBL / WBR — DM satırının kenarları, Tactics sahasındaki gibi).</summary>
        private static readonly (Position? pos, string code, float x, float y)[] Dots =
        {
            (Position.ST, "ST", 50, 11),
            (Position.LW, "AML", 22, 27), (Position.CAM, "AMC", 50, 27), (Position.RW, "AMR", 78, 27),
            (Position.LM, "ML", 22, 43), (Position.CM, "MC", 50, 43), (Position.RM, "MR", 78, 43),
            (null, "WBL", 22, 59), (Position.CDM, "DM", 50, 59), (null, "WBR", 78, 59),
            (Position.LB, "DL", 22, 75), (Position.CB, "DC", 50, 75), (Position.RB, "DR", 78, 75),
            (Position.GK, "GK", 50, 91),
        };
        private static bool DotOn(PlayerFilter d, (Position? pos, string code, float x, float y) dot) => dot.pos.HasValue ? d.Positions.Contains(dot.pos.Value) : dot.code == "WBL" ? d.WingBackL : d.WingBackR;
        private static readonly string[] StatusLabels = { "Any", "Listed", "Not Listed" };
        private static readonly string[] KnowledgeLabels = { "Any", "At least poor", "At least fair", "At least good", "Full" };   // Full: rozeti FULL olan (gerçek değerlerle ya da scout tahminiyle tam bilinen — KnowledgeRank ≥ 4)
        private static readonly string[] StarLabels = { "Any", "0.5★", "1★", "1.5★", "2★", "2.5★", "3★", "3.5★", "4★", "4.5★", "5★" };

        /// <summary>Filtre penceresi: taslak üstünde çalışır; ✓ OK taslağı uygular, CANCEL / Esc atar, CLEAR taslağı boşaltır.</summary>
        public void Show(Action onApplied) { var d = new PlayerFilter(); d.CopyFrom(this); Open(d, onApplied); }

        /// <summary>Pencereyi taslakla kurar (CLEAR taslağı boşaltıp yeniden kurar).</summary>
        private void Open(PlayerFilter d, Action onApplied)
        {
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.AddToClassList("pf-card");
            var title = new Label("FILTER"); title.AddToClassList("modal-title"); title.AddToClassList("pf-title"); card.Add(title);
            var body = new VisualElement(); body.AddToClassList("row"); body.AddToClassList("pf-body"); card.Add(body);

            // ---- Sol sütun: mevkiler, yaş, transfer / kiralık durumu ----
            var left = new VisualElement(); left.AddToClassList("pf-col"); left.AddToClassList("pf-left"); body.Add(left);
            left.Add(Cap("POSITIONS"));
            var pitch = new VisualElement(); pitch.AddToClassList("pf-pitch");
            foreach (var cls in new[] { "pf-half", "pf-circle", "pf-box-top", "pf-box-bottom", "pf-goal-top", "pf-goal-bottom" }) { var l = new VisualElement { pickingMode = PickingMode.Ignore }; l.AddToClassList(cls); pitch.Add(l); }
            var posNote = new Label(); posNote.AddToClassList("pf-note");
            void RefreshPos()
            {
                foreach (var ch in pitch.Children()) if (ch.userData is string code) ch.EnableInClassList("on", DotOn(d, Dots.First(x => x.code == code)));
                posNote.text = !d.PositionsActive ? "Any position — click the dots to pick" : string.Join(", ", Dots.Where(x => DotOn(d, x)).Select(x => x.code));
            }
            foreach (var dot in Dots)
            {
                string tip = dot.pos.HasValue ? $"{dot.code} — {PositionFormat.LongName(dot.pos.Value)}" : $"{dot.code} — Wing Back ({(dot.code == "WBL" ? "Left" : "Right")}): no position of its own — players whose full-back / wide-midfield blend is competent or better";
                var e = new VisualElement { userData = dot.code, tooltip = tip }; e.AddToClassList("pf-dot"); if (!dot.pos.HasValue) e.AddToClassList("wb");
                e.style.left = new Length(dot.x, LengthUnit.Percent); e.style.top = new Length(dot.y, LengthUnit.Percent);
                var dd = dot; e.RegisterCallback<ClickEvent>(_ => { if (dd.pos.HasValue) { if (!d.Positions.Remove(dd.pos.Value)) d.Positions.Add(dd.pos.Value); } else if (dd.code == "WBL") d.WingBackL = !d.WingBackL; else d.WingBackR = !d.WingBackR; RefreshPos(); });
                pitch.Add(e);
            }
            left.Add(pitch); left.Add(posNote); RefreshPos();

            left.Add(Cap("AGED BETWEEN"));
            var ages = Enumerable.Range(AgeLo, AgeHi - AgeLo + 1).Select(a => a.ToString()).ToList();
            DropdownField minDd = null, maxDd = null;
            VisualElement AgeRow(bool isMin)
            {
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("pf-age-row");
                var dd = new DropdownField(ages, (isMin ? d.AgeMin : d.AgeMax) - AgeLo); dd.AddToClassList("years-dd"); dd.AddToClassList("tac-dd"); dd.AddToClassList("pf-dd");
                dd.RegisterValueChangedCallback(ev => { int v = int.Parse(ev.newValue); if (isMin) { d.AgeMin = v; if (d.AgeMax < v) { d.AgeMax = v; maxDd.SetValueWithoutNotify(v.ToString()); } } else { d.AgeMax = v; if (d.AgeMin > v) { d.AgeMin = v; minDd.SetValueWithoutNotify(v.ToString()); } } });
                row.Add(dd);
                var minus = new Button(() => { int v = Math.Max(AgeLo, (isMin ? d.AgeMin : d.AgeMax) - 1); dd.value = v.ToString(); }) { text = "−" }; minus.AddToClassList("pf-step"); row.Add(minus);
                var plus = new Button(() => { int v = Math.Min(AgeHi, (isMin ? d.AgeMin : d.AgeMax) + 1); dd.value = v.ToString(); }) { text = "+" }; plus.AddToClassList("pf-step"); row.Add(plus);
                if (isMin) minDd = dd; else maxDd = dd;
                return row;
            }
            left.Add(AgeRow(true)); left.Add(AgeRow(false));

            left.Add(Cap("TRANSFER STATUS"));
            left.Add(Segments(StatusLabels, () => d.Transfer, v => d.Transfer = v));
            left.Add(Cap("LOAN STATUS"));
            left.Add(Segments(StatusLabels, () => d.Loan, v => d.Loan = v));

            // ---- Sağ sütun: scout bilgisi, değer, maliyet, CA, PA ----
            var right = new VisualElement(); right.AddToClassList("pf-col"); right.AddToClassList("pf-right"); body.Add(right);
            right.Add(Cap("NAME STARTS WITH"));
            right.Add(NameRow("Name", d.FirstName, v => d.FirstName = v, "First name starts with — any number of letters; empty = any"));
            right.Add(NameRow("Surname", d.Surname, v => d.Surname = v, "Surname starts with — any number of letters; empty = any"));
            right.Add(Cap("SCOUT KNOWLEDGE"));
            {
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("pf-age-row");
                var kl = new Label("Knowledge is"); kl.AddToClassList("pf-lbl"); row.Add(kl);
                var dd = new DropdownField(KnowledgeLabels.ToList(), Math.Min(d.Knowledge, KnowledgeLabels.Length - 1)); dd.AddToClassList("years-dd"); dd.AddToClassList("tac-dd"); dd.AddToClassList("pf-dd"); dd.AddToClassList("pf-dd-wide");
                dd.RegisterValueChangedCallback(ev => d.Knowledge = Math.Max(0, Array.IndexOf(KnowledgeLabels, ev.newValue)));
                row.Add(dd); right.Add(row);
            }
            right.Add(Cap("VALUE (€M)")); right.Add(MoneyRange(d.Value));
            bool draft = Core.Model.Knowledge.DraftPhase(World);
            if (draft) { right.Add(Cap("1 YEAR COST (€M)")); right.Add(MoneyRange(d.Cost)); }
            right.Add(Cap("CURRENT ABILITY")); right.Add(StarRange(d.Ca));
            right.Add(Cap("POTENTIAL ABILITY")); right.Add(StarRange(d.Pa));
            var hint = new Label((draft ? "Cost = transfer value + one year's wages. " : "") + "Ability as your scouts see it — unknown players are read at the top of their range."); hint.AddToClassList("pf-hint"); right.Add(hint);

            // ---- Alt şerit ----
            var foot = new VisualElement(); foot.AddToClassList("row"); foot.AddToClassList("pf-foot"); card.Add(foot);
            var clear = new Button(() => { d.Clear(); UIShell.Instance.CloseModal(); Open(d, onApplied); }) { text = "CLEAR" }; clear.AddToClassList("tool-btn"); clear.AddToClassList("pf-clear"); foot.Add(clear);
            var sp = new VisualElement(); sp.AddToClassList("grow"); foot.Add(sp);
            var cancel = new Button(() => UIShell.Instance.CloseModal()) { text = "CANCEL" }; cancel.AddToClassList("tool-btn"); cancel.AddToClassList("pf-cancel"); foot.Add(cancel);
            var ok = new Button(() => { CopyFrom(d); UIShell.Instance.CloseModal(); onApplied?.Invoke(); }) { text = "✓  OK" }; ok.AddToClassList("setup-btn"); ok.AddToClassList("compact"); ok.AddToClassList("pf-ok"); foot.Add(ok);
            UIShell.Instance.ShowModal(card);
        }

        private static Label Cap(string text) { var l = new Label(text); l.AddToClassList("pf-cap"); return l; }

        /// <summary>Üçlü seçim şeridi (Any / Listed / Not Listed): seçili olan turuncu dolgu.</summary>
        private static VisualElement Segments(string[] labels, Func<int> get, Action<int> set)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("pf-seg-row");
            var btns = new List<Button>();
            for (int i = 0; i < labels.Length; i++)
            {
                int v = i; var b = new Button(() => { set(v); for (int k = 0; k < btns.Count; k++) btns[k].EnableInClassList("on", k == v); }) { text = labels[i] };
                b.AddToClassList("pf-seg"); b.EnableInClassList("on", get() == i); btns.Add(b); row.Add(b);
            }
            return row;
        }

        /// <summary>Ad / soyad başlangıcı kutusu: solda etiket (Name / Surname), sağda yazı kutusu; boş = sınırsız.</summary>
        private static VisualElement NameRow(string label, string value, Action<string> set, string tooltip)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("pf-age-row");
            var l = new Label(label); l.AddToClassList("pf-lbl"); l.style.width = 70; row.Add(l);
            var tf = new TextField { value = value ?? "", maxLength = 40, tooltip = tooltip }; tf.AddToClassList("draft-search"); tf.style.width = 200; tf.style.marginLeft = 0; tf.style.marginRight = 0;
            tf.RegisterValueChangedCallback(e => set(e.newValue));
            row.Add(tf);
            return row;
        }

        /// <summary>€M min – max kutuları (boş = sınırsız; PlayerCols.NumRange).</summary>
        private static VisualElement MoneyRange(PlayerCols.NumRange r)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("pf-age-row");
            var min = new TextField { value = r.Min, tooltip = "Minimum (€M); empty = no limit" }; min.AddToClassList("draft-search"); min.AddToClassList("range"); min.AddToClassList("pf-num"); min.RegisterValueChangedCallback(e => r.Min = e.newValue); row.Add(min);
            var dash = new Label("–"); dash.AddToClassList("pf-dash"); row.Add(dash);
            var max = new TextField { value = r.Max, tooltip = "Maximum (€M); empty = no limit" }; max.AddToClassList("draft-search"); max.AddToClassList("range"); max.AddToClassList("pf-num"); max.RegisterValueChangedCallback(e => r.Max = e.newValue); row.Add(max);
            return row;
        }

        /// <summary>Yıldız min – max listeleri (Any · 0,5★ … 5★): NumRange'e sayı olarak yazılır.</summary>
        private static VisualElement StarRange(PlayerCols.NumRange r)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("pf-age-row");
            DropdownField Dd(bool isMin)
            {
                double cur = PlayerCols.ParseNum(isMin ? r.Min : r.Max); int idx = cur < 0 ? 0 : Math.Max(0, Math.Min(10, (int)Math.Round(cur * 2)));
                var dd = new DropdownField(StarLabels.ToList(), idx); dd.AddToClassList("years-dd"); dd.AddToClassList("tac-dd"); dd.AddToClassList("pf-dd");
                dd.RegisterValueChangedCallback(ev => { int i = Array.IndexOf(StarLabels, ev.newValue); string v = i <= 0 ? "" : (i / 2.0).ToString(System.Globalization.CultureInfo.InvariantCulture); if (isMin) r.Min = v; else r.Max = v; });
                return dd;
            }
            row.Add(Dd(true));
            var dash = new Label("–"); dash.AddToClassList("pf-dash"); row.Add(dash);
            row.Add(Dd(false));
            return row;
        }
    }
}
