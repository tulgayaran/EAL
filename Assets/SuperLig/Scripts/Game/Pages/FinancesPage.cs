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
    /// FINANCES. Dolu sekmeler: SUMMARY (FM düzeni: kasa, aylık kâr/zarar, bu ayın gelir ve giderleri grafik + kırılım; sağda bütçeler, kredi, en yüksek maaşlar), TICKETS (stad planı, bilet fiyatları), INCOME ve EXPENDITURE (aynı düzen: solda çoktan seçmeli kalem listesi, üstte THIS MONTH /
    /// LAST MONTH / THIS SEASON / LAST SEASON şeridi, altında seçilen kalemlerin AYLIK grafiği: toplam alan + kalem çizgileri — bir ayın sütununa / ay satırına gelince grafiğin altında o ayın
    /// dökümü, soldaki liste penceresiyle aynı görünümde; Summary'nin OVERALL BALANCE grafiğinde ayın noktasına gelince o ayın geliri ve gideri; Club.Ledger, Sim.Finance — kuruluş parası (draft bonservisleri,
    /// sezon başı dağılımının toplamı) gider sekmesine girmez; dağılımın aylık işletme payları girer) ve DEBT AND LOANS
    /// (FM gibi vadeli kredi: al — tutar + vade (GameConfig.LoanTermMonths), oyunun her anında, toplam limit LoanMaxPct × başlangıç bütçesi; her ay başı taksit + kalan anapara × LoanInterestMonthlyPct faiz
    /// kasadan düşer (gider "Loan Repayments and Interest"); öde — kalan anaparadan istenen kadar (en eski krediden) ya da krediler tablosunda PAY OFF ile tek krediyi kapat). Wages ve Sponsors and Other sekmeleri yoktur
    /// (maaş ayrıntısı Summary'de yeter, sponsorluk tek kalemdir); FFP ve Projection finans sistemiyle gelecek. Hamleler LoanCommand ile çekirdeğe gider.
    /// </summary>
    public sealed class FinancesPage : Page
    {
        public override string Id => "finances";
        public override string Title => "Finances";
        public override string Icon => "£";
        public override IReadOnlyList<string> Tabs => new[] { "Summary", "Income", "Expenditure", "Tickets", "FFP", "Debt and Loans", "Projection" };

        private string _take = "", _repay = ""; private int _term;   // kredi vadesi (ay; 0 = varsayılan)
        private string _section = "NL";                                            // TICKETS: stad planında seçili bölüm
        private readonly Dictionary<string, int> _draft = new Dictionary<string, int>();   // bölüm → henüz gönderilmemiş fiyat (kaydırıcı)
        private int _attSeason;                                                    // TICKETS: seyirci grafiğinin sezonu — 0 = süren sezon; > 0 = biten sezonun sayacı (SeasonArchive.Season)
        private int _stDiscount = -1;   // kombine indirimi taslağı (kaydırıcı; −1 = varsayılan)
        private VisualElement _root;     // sayfanın kökü: Income / Expenditure grafiğinin ay dökümü penceresi burada, her şeyin üstünde (sayfayla birlikte silinir)

        public override VisualElement Build(string tab)
        {
            var club = MyClub;
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1; _root = page;
            if (club == null) { page.Add(Placeholder("No club.")); return page; }
            var title = new Label($"FINANCES — {club.DisplayName.ToUpperInvariant()}"); title.AddToClassList("page-title"); page.Add(title);
            switch (tab)
            {
                case "Debt and Loans": page.Add(Row(LoanPanel(club), Stack(1f, LoansTable(club), LoanInfoPanel(club)))); break;
                case "Income": page.Add(LedgerTab(club, true)); break;
                case "Expenditure": page.Add(LedgerTab(club, false)); break;
                case "Tickets": page.Add(TicketsTab(club)); break;
                case null:
                case "Summary": page.Add(SummaryTab(club)); break;
                default: page.Add(Placeholder($"Finances › {tab} — arrives with the finance system")); break;
            }
            return page;
        }

        // ---------- SUMMARY (FM düzeni) ----------
        /// <summary>
        /// SUMMARY: solda üst üste OVERALL BALANCE (kasa; ay sonu bakiyeleri, pembe alan), PROFIT / (LOSS) THIS MONTH (bu ay, bu sezon, geçen sezon; aylık net, mor alan — eksi aylar
        /// sıfır çizgisinin altında) ve yan yana INCOME / EXPENDITURE THIS MONTH (gri / yeşil alan; altında BREAKDOWN — bu ayın kalemleri); sağda BUDGETS (transfer bütçesi, maaş yükü,
        /// scouting bütçesi, sezon dağılımı), LOAN ve HIGHEST EARNERS. Aylar: defterin ilk ayından bugüne (sezon başı en erken). Kasa geçmişi defterden geriye doğru kurulur
        /// (bugünkü kasa − sonraki ayların kasayı oynatan hareketleri; tek kasa: bonservis, satış, kredi anaparası ve açılış bakiyesi kasayı oynatır,
        /// dağılımın aylık işletme payları ve draft satırları oynatmaz — FinanceEntry.Cash), rakamlar FM gibi eksi parantezli ve kırmızı.
        /// </summary>
        private VisualElement SummaryTab(Club club)
        {
            var today = World.Calendar.Today; var m0 = new DateTime(today.Year, today.Month, 1);
            var ss = World.Settings.SeasonStart; var s0 = new DateTime(ss.Year, ss.Month, 1);
            var first = club.Ledger.Count > 0 ? club.Ledger.Min(e => e.Date) : ss; var f0 = new DateTime(first.Year, first.Month, 1);
            var start = f0 < s0 ? f0 : s0;
            int n = Math.Max(1, (m0.Year - start.Year) * 12 + m0.Month - start.Month + 1), cur = n - 1;
            long[] inc = FinanceInfo.Monthly(club.Ledger, e => FinanceInfo.IsIncome(e.Kind), start, n);
            long[] exp = FinanceInfo.Monthly(club.Ledger, e => FinanceInfo.IsExpense(e.Kind), start, n);   // eksi
            long[] cash = FinanceInfo.Monthly(club.Ledger, e => e.Cash, start, n);   // kasanın hareketi: kasayı oynatan bütün satırlar (tek kasa; aylık işletme payları ve draft bonservisleri ve aylık işletme payları hariç)
            long[] net = new long[n], bal = new long[n];
            for (int i = 0; i < n; i++) net[i] = inc[i] + exp[i];
            bal[cur] = club.Balance; for (int i = cur - 1; i >= 0; i--) bal[i] = bal[i + 1] - cash[i + 1];
            long seasonNet = FinanceInfo.Sum(club.Ledger, e => FinanceInfo.IsIncome(e.Kind) || FinanceInfo.IsExpense(e.Kind), ss, ss.AddYears(1));
            bool hadLast = club.Ledger.Any(e => e.Date >= ss.AddYears(-1) && e.Date < ss);
            long lastNet = hadLast ? FinanceInfo.Sum(club.Ledger, e => FinanceInfo.IsIncome(e.Kind) || FinanceInfo.IsExpense(e.Kind), ss.AddYears(-1), ss) : 0;

            var row = new VisualElement(); row.AddToClassList("row"); row.style.flexGrow = 1; row.style.alignItems = Align.FlexStart;
            var left = new ScrollView(ScrollViewMode.Vertical); left.style.flexGrow = 1; left.style.flexBasis = 0; left.style.marginRight = 12; left.style.alignSelf = Align.Stretch;

            // OVERALL BALANCE
            var pink = new UnityEngine.Color(0.93f, 0.36f, 0.55f);
            left.Add(SummaryHead("OVERALL BALANCE", club.Balance, pink, null));
            left.Add(SummaryChart(bal, start, cur, pink, 220, i => $"<b>{start.AddMonths(i).ToString("MMMM yyyy", Ui).ToUpperInvariant()}</b>\nIncome  {Money.Format(inc[i])}\nExpenditure  {Money.Format(-exp[i])}"));   // ayın noktasına gelince: o ayın geliri ve gideri
            left.Add(Sep());
            // PROFIT / (LOSS)
            var purple = new UnityEngine.Color(0.66f, 0.46f, 0.86f);
            var ph = SummaryHead("PROFIT / (LOSS) THIS MONTH", net[cur], purple, null);
            ph.Add(SummaryStat("THIS SEASON", seasonNet, true)); ph.Add(SummaryStat("LAST SEASON", lastNet, hadLast));
            left.Add(ph);
            left.Add(SummaryChart(net, start, cur, purple, 190));
            left.Add(Sep());
            // INCOME / EXPENDITURE yan yana
            var two = new VisualElement(); two.AddToClassList("row"); two.style.alignItems = Align.FlexStart;
            var grey = new UnityEngine.Color(0.78f, 0.78f, 0.82f); var green = new UnityEngine.Color(0.45f, 0.75f, 0.30f);
            var ic = new VisualElement(); ic.style.flexGrow = 1; ic.style.flexBasis = 0; ic.style.marginRight = 16;
            ic.Add(SummaryHead("INCOME THIS MONTH", inc[cur], grey, "plain")); ic.Add(SummaryChart(inc, start, cur, grey, 150));
            ic.Add(Breakdown(club, FinanceInfo.IncomeKinds, m0));
            var ec = new VisualElement(); ec.style.flexGrow = 1; ec.style.flexBasis = 0;
            ec.Add(SummaryHead("EXPENDITURE THIS MONTH", -exp[cur], green, "plain")); ec.Add(SummaryChart(exp.Select(v => -v).ToArray(), start, cur, green, 150));
            ec.Add(Breakdown(club, FinanceInfo.ExpenseKinds, m0));
            two.Add(ic); two.Add(ec);
            left.Add(two);
            row.Add(left);

            // Sağ sütun
            var right = new VisualElement(); right.style.width = 300; right.style.flexShrink = 0;
            right.Add(BudgetsPanel(club));
            var lp = LoanSummaryPanel(club); lp.style.marginTop = 8; right.Add(lp);
            var wp = WagesPanel(club); wp.style.marginTop = 8; right.Add(wp);
            row.Add(right);
            return row;
        }

        private static VisualElement Sep() { var v = new VisualElement(); v.AddToClassList("fs-sep"); return v; }

        /// <summary>FM biçimi: eksi tutar parantezli — "(€40.9M)".</summary>
        private static string Signed(long v) => v < 0 ? $"({Money.Format(-v)})" : Money.Format(v);

        /// <summary>Bölüm başlığı: renkli yuvarlak simge, küçük başlık, altında büyük tutar (eksi kırmızı; mode "plain" → hep beyaz).</summary>
        private static VisualElement SummaryHead(string title, long value, UnityEngine.Color color, string mode)
        {
            var h = new VisualElement(); h.AddToClassList("fs-head");
            var ic = new VisualElement(); ic.AddToClassList("fs-icon"); ic.style.backgroundColor = color; h.Add(ic);
            var col = new VisualElement(); col.AddToClassList("fs-headcol");
            var t = new Label(title); t.AddToClassList("fs-title"); col.Add(t);
            var v = new Label(Signed(value)); v.AddToClassList("fs-value"); if (mode != "plain") v.EnableInClassList("neg", value < 0); col.Add(v);
            h.Add(col);
            return h;
        }

        private static VisualElement SummaryStat(string title, long value, bool known)
        {
            var col = new VisualElement(); col.AddToClassList("fs-headcol"); col.AddToClassList("fs-stat");
            var t = new Label(title); t.AddToClassList("fs-title"); col.Add(t);
            var v = new Label(known ? Signed(value) : "—"); v.AddToClassList("fs-value"); v.EnableInClassList("neg", known && value < 0); col.Add(v);
            return col;
        }

        /// <summary>Aylık alan grafiği (Painter2D): sıfır çizgisi, değer artı ise üstünde eksi ise altında dolu alan + çizgi + noktalar; sol eksen 5 kademe; altında ay adları (grafiğin sütunlarıyla hizalı).
        /// tip verilirse: fare bir ayın sütununa gelince noktası büyür ve noktanın altında açılır pencere (UIShell.ShowHover — tip(ay sırası)).</summary>
        private VisualElement SummaryChart(long[] vals, DateTime start, int cur, UnityEngine.Color color, float height, Func<int, string> tip = null)
        {
            const int PadL = 64, PadT = 10, PadB = 8;
            int n = vals.Length;
            long maxPos = Math.Max(0, vals.Take(cur + 1).DefaultIfEmpty(0).Max()), maxNeg = Math.Max(0, -vals.Take(cur + 1).DefaultIfEmpty(0).Min());
            long top = maxPos > 0 ? NiceCeiling(maxPos) : 0, bottom = maxNeg > 0 ? NiceCeiling(maxNeg) : 0;
            if (top == 0 && bottom == 0) top = 1_000_000;
            long span = top + bottom;
            var box = new VisualElement(); box.AddToClassList("fs-chartbox");
            var chart = new VisualElement(); chart.AddToClassList("fs-chart"); chart.style.height = height;
            float plotH = height - PadT - PadB;
            float Y(long v) => PadT + plotH - (float)(plotH * (v + bottom) / (double)span);
            int hov = -1;   // fare altındaki ay (tip verilmişse)
            chart.generateVisualContent += ctx =>
            {
                var p = ctx.painter2D; var rect = ctx.visualElement.contentRect;
                float plotW = rect.width - PadL - 8, colW = plotW / n;
                float X(int i) => PadL + (i + 0.5f) * colW;
                p.lineWidth = 1f; p.strokeColor = new UnityEngine.Color(1, 1, 1, 0.08f);
                for (int g = 0; g <= 4; g++) { float y = PadT + plotH * g / 4f; p.BeginPath(); p.MoveTo(new UnityEngine.Vector2(PadL, y)); p.LineTo(new UnityEngine.Vector2(PadL + plotW, y)); p.Stroke(); }
                // sıfır çizgisi
                p.strokeColor = new UnityEngine.Color(1, 1, 1, 0.35f); p.BeginPath(); p.MoveTo(new UnityEngine.Vector2(PadL, Y(0))); p.LineTo(new UnityEngine.Vector2(PadL + plotW, Y(0))); p.Stroke();
                if (cur < 0) return;
                p.BeginPath(); p.MoveTo(new UnityEngine.Vector2(X(0), Y(0)));
                for (int i = 0; i <= cur; i++) p.LineTo(new UnityEngine.Vector2(X(i), Y(vals[i])));
                p.LineTo(new UnityEngine.Vector2(X(cur), Y(0))); p.ClosePath();
                p.fillColor = new UnityEngine.Color(color.r, color.g, color.b, 0.55f); p.Fill();
                p.BeginPath(); for (int i = 0; i <= cur; i++) { var pt = new UnityEngine.Vector2(X(i), Y(vals[i])); if (i == 0) p.MoveTo(pt); else p.LineTo(pt); }
                p.strokeColor = color; p.lineWidth = 2f; p.lineJoin = LineJoin.Round; p.Stroke();
                p.fillColor = color;
                for (int i = 0; i <= cur; i++) { p.BeginPath(); p.Arc(new UnityEngine.Vector2(X(i), Y(vals[i])), i == hov ? 5f : i == cur ? 4f : 2.5f, 0f, 360f); p.Fill(); }
            };
            if (tip != null)
            {   // ayın sütununa gelince: noktanın altında açılır pencere (ShowHover çapası noktadaki 1 px'lik görünmez işaret — konumu yerleşince pencere açılır)
                var mark = new VisualElement { pickingMode = PickingMode.Ignore }; mark.style.position = UnityEngine.UIElements.Position.Absolute; mark.style.width = 1; mark.style.height = 1; chart.Add(mark);
                mark.RegisterCallback<GeometryChangedEvent>(_ => { if (hov >= 0) UIShell.Instance?.ShowHover(mark, tip(hov)); });
                void Off() { if (hov < 0) return; hov = -1; chart.MarkDirtyRepaint(); UIShell.Instance?.HideHover(); }
                chart.RegisterCallback<PointerMoveEvent>(e =>
                {
                    var lp = chart.WorldToLocal(new UnityEngine.Vector2(e.position.x, e.position.y)); float colW = (chart.contentRect.width - PadL - 8) / n;
                    int i = lp.x < PadL || colW <= 0 ? -1 : Math.Min(n - 1, (int)((lp.x - PadL) / colW));
                    if (i < 0 || i > cur) { Off(); return; }
                    if (i == hov) return;
                    hov = i; chart.MarkDirtyRepaint();
                    mark.style.left = PadL + (i + 0.5f) * colW; mark.style.top = Y(vals[i]) + 6;
                });
                chart.RegisterCallback<PointerLeaveEvent>(e => { if (e.target == chart) Off(); });
                chart.RegisterCallback<DetachFromPanelEvent>(_ => { if (hov >= 0) UIShell.Instance?.HideHover(); });
            }
            for (int g = 0; g <= 4; g++)
            {
                long v = top - span * g / 4;
                var l = new Label(Signed(v)); l.AddToClassList("fin-axis");
                l.style.position = UnityEngine.UIElements.Position.Absolute; l.style.left = 0; l.style.width = PadL - 8; l.style.top = PadT + plotH * g / 4f - 8;
                chart.Add(l);
            }
            box.Add(chart);
            // ay adları: grafiğin sütunlarıyla hizalı eşit hücreler (çoksa seyreltilir)
            var months = new VisualElement(); months.AddToClassList("row"); months.AddToClassList("fs-months");
            var sp = new VisualElement(); sp.style.width = PadL; sp.style.flexShrink = 0; months.Add(sp);
            int every = n <= 13 ? 1 : n <= 26 ? 2 : 3;
            for (int i = 0; i < n; i++)
            {
                var cell = new Label(i % every == 0 ? start.AddMonths(i).ToString(n <= 13 ? "MMM yyyy" : "MMM yy", Ui) : ""); cell.AddToClassList("fs-month"); if (i == cur) cell.AddToClassList("now");
                months.Add(cell);
            }
            var sp2 = new VisualElement(); sp2.style.width = 8; sp2.style.flexShrink = 0; months.Add(sp2);
            box.Add(months);
            return box;
        }

        /// <summary>BREAKDOWN: bu ayın kalemleri (FM sırası), iki sütun; sıfır kalemler de yazılır.</summary>
        private VisualElement Breakdown(Club club, FinanceKind[] kinds, DateTime m0)
        {
            var box = new VisualElement();
            var t = new Label("BREAKDOWN"); t.AddToClassList("fs-title"); t.style.marginTop = 6; t.style.marginBottom = 2; box.Add(t);
            var cols = new VisualElement(); cols.AddToClassList("row");
            var c1 = new VisualElement(); c1.style.flexGrow = 1; c1.style.flexBasis = 0; c1.style.marginRight = 14;
            var c2 = new VisualElement(); c2.style.flexGrow = 1; c2.style.flexBasis = 0;
            int half = (kinds.Length + 1) / 2;
            for (int i = 0; i < kinds.Length; i++)
            {
                var k = kinds[i];
                long v = Abs(FinanceInfo.Sum(club.Ledger, e => e.Kind == k, m0, m0.AddMonths(1)));
                var r = new VisualElement(); r.AddToClassList("fs-bd-row");
                var nm = new Label(FinanceInfo.Label(k)); nm.AddToClassList("fs-bd-name"); r.Add(nm);
                var am = new Label(Money.Format(v)); am.AddToClassList("fs-bd-amt"); am.EnableInClassList("zero", v == 0); r.Add(am);
                (i < half ? c1 : c2).Add(r);
            }
            cols.Add(c1); cols.Add(c2); box.Add(cols);
            return box;
        }

        /// <summary>BUDGETS: iki bütçe ve aralarındaki kaydırıcı (Page.BudgetSplit — transfer bütçesi: yönetimin bonservis harcama izni, kasa ayrı; personel bütçesi: teknik ekip ve scoutların yıllık maaş tavanı;
        /// para oyun boyunca ikisi arasında kaydırılır), A takımı maaş yükü (yıllık, aylık — genel bakiyeden), U21 maaşları ayrı toplam, personel maaşları (STAFF WAGES: koçlar ve scoutlar, yıllık / aylık; Staff sayfasına).</summary>
        private VisualElement BudgetsPanel(Club club)
        {
            var w = Widget("BUDGETS", out var body, 0f); w.style.marginRight = 0;
            body.Add(BudgetSplit(club));
            body.Add(Line($"The board's limit for transfer fees. A fee is set aside here when a deal is agreed and leaves the overall balance when the player joins; player sales add {GameConfig.Current.SaleToTransferBudgetPct:0}% of the fee, loans the full amount.", "muted"));
            var squad = World.PlayersOf(club).ToList(); var youth = club.YouthPlayerIds.Select(World.GetPlayer).Where(p => p != null).ToList();
            long squadWages = squad.Sum(p => p.Wage), youthWages = youth.Sum(p => p.Wage);
            body.Add(Line("WAGE BILL", "tiny-title"));
            body.Add(Line($"{Money.Format(squadWages)} p/a", "budget-big"));
            body.Add(Line($"First team {squad.Count} players  ·  {Money.Format(squadWages / 12)} a month from the overall balance", "muted"));
            body.Add(Line("U21 WAGES", "tiny-title"));
            body.Add(Line($"{Money.Format(youthWages)} p/a", "budget-big"));
            body.Add(Line($"{youth.Count} players  ·  {Money.Format(youthWages / 12)} a month (Youth Setup)", "muted"));
            long staffWages = StaffEffects.YearlyWages(World, club); int nStaff = club.StaffIds.Count;
            body.Add(Line("STAFF WAGES", "tiny-title"));
            body.Add(Line($"{Money.Format(staffWages)} p/a", "budget-big"));
            var sl = Line($"{nStaff} coaches and scouts  ·  {Money.Format(staffWages / 12)} a month from the overall balance", "muted"); sl.AddToClassList("link"); sl.RegisterCallback<ClickEvent>(_ => UIShell.Instance.ShowPage("staff")); body.Add(sl);
            var btns = new VisualElement(); btns.AddToClassList("row"); btns.style.marginTop = 8;
            var go = new Button(() => UIShell.Instance.ShowPage("finances", "Income")) { text = "INCOME  ▶" }; go.AddToClassList("tool-btn"); go.style.marginLeft = 0; btns.Add(go);
            var go2 = new Button(() => UIShell.Instance.ShowPage("finances", "Expenditure")) { text = "EXPENDITURE  ▶" }; go2.AddToClassList("tool-btn"); btns.Add(go2);
            body.Add(btns);
            return w;
        }

        // ---------- TICKETS ----------
        /// <summary>Bölüm yerleşimi: stad planında (560 × 400) sol, üst, en, boy. Kuzey/güney tribünler yatay şerit, batı/doğu dikey; iç şerit alt kat, dış şerit üst kat; ortada saha.</summary>
        private static readonly Dictionary<string, (int l, int t, int w, int h)> PlanBox = new Dictionary<string, (int, int, int, int)>
        {
            ["NU"] = (120, 0, 320, 44), ["NL"] = (120, 48, 320, 44), ["SL"] = (120, 308, 320, 44), ["SU"] = (120, 356, 320, 44),
            ["WU"] = (0, 100, 56, 200), ["WL"] = (60, 100, 56, 200), ["EL"] = (444, 100, 56, 200), ["EU"] = (504, 100, 56, 200),
        };

        /// <summary>Stadın kopyası, seçili bölümlerde gönderilmemiş (kaydırıcı) fiyatla — dolu stad geliri ve ortalama bununla.</summary>
        private Stadium DraftStadium(Stadium st)
        {
            var d = new Stadium();
            foreach (var s in st.Sections) d.Sections.Add(new StadiumSection { Code = s.Code, Name = s.Name, Capacity = s.Capacity, BasePrice = s.BasePrice, SeasonTickets = s.SeasonTickets, Price = _draft.TryGetValue(s.Code, out var p) ? p : s.Price });
            return d;
        }

        /// <summary>
        /// TICKETS: solda stad planı — sekiz bölüm (dört tribün × alt/üst kat), her kutuda kod, fiyat ve koltuk —, altında dolu stadın geliri ve ortalama bilet. Karşılıklı tribünler simetriktir
        /// (kuzey ↔ güney, batı ↔ doğu — Stadium.MirrorCode): bir bölüme tıklanınca eşi de seçilir ve gölgelenir, fiyat ikisine birlikte verilir — DÖRT fiyat grubu (North &amp; South Lower / Upper, West &amp; East Lower / Upper).
        /// Sağda seçili grubun fiyatı (kaydırıcı TicketMin–TicketMax, −/+ €5; SET PRICE → TicketPriceCommand, sonraki ev maçından geçerli) ve grup tablosu (dört satır; satır tıklanır → seçer; kombine satılınca SEASON sütunu).
        /// Eski kayıtta eşlerin fiyatı ayrıysa ikisi de yazılır ("€110 / €85") ve SET PRICE açıktır: basınca ikisi seçili bölümün fiyatına eşitlenir.
        /// Planın altında SEASON TICKETS: sezon başında (gelen kutusundaki MUST RESPOND) indirim kaydırıcısı (0–SeasonTicketDiscountMax, 5'er), seçili bölümün maç başı ve sezonluk kombine fiyatı, PUT ON SALE
        /// (SeasonTicketCommand; gönderilmemiş fiyat taslağı varsa önce SET PRICE istenir); satılınca adet · indirim · gelir. Beklenen satış yazılmaz (talep gizli, seyirci gibi).
        /// Beklenen seyirci, takım başarısı, maç önemi gibi talep parametreleri gizlidir — hiçbir yerde yazılmaz; seyirci maç günü açıklanır.
        /// </summary>
        private VisualElement TicketsTab(Club club)
        {
            var st = club.Stadium ?? Stadium.Default();
            if (st.Section(_section) == null) _section = st.Sections.FirstOrDefault()?.Code ?? "NL";
            var cfg = GameConfig.Current;

            var row = new VisualElement(); row.AddToClassList("row"); row.style.flexGrow = 1; row.style.alignItems = Align.FlexStart;
            var cur = st.Section(_section); var twin = st.Mirror(cur);   // seçili bölüm ve karşı tribündeki eşi: birlikte seçilir, aynı fiyatı alır
            bool InGroup(string code) => code == cur.Code || (twin != null && code == twin.Code);
            string grpName = Stadium.PairName(cur.Code);
            string Both(int a, int? b) => b.HasValue && b.Value != a ? $"€{a} / €{b.Value}" : $"€{a}";   // eşlerin değeri ayrıysa (eski kayıt) ikisi de
            var planLabels = new Dictionary<string, Label>();
            Label totalLbl = null, priceLbl = null; Button setBtn = null;

            void Refresh()
            {
                var d = DraftStadium(st);
                for (int i = 0; i < st.Sections.Count; i++) if (planLabels.TryGetValue(st.Sections[i].Code, out var pl)) pl.text = $"€{d.Sections[i].Price}";
                var sec = st.Section(_section); int dp = d.Section(_section).Price;
                if (priceLbl != null) priceLbl.text = $"€{dp}";
                if (totalLbl != null) totalLbl.text = $"Full house {Money.Format(d.FullGate)}  ·  average ticket €{d.AveragePrice:0}";
                setBtn?.SetEnabled(dp != sec.Price || (twin != null && dp != twin.Price));   // eşin fiyatı ayrıysa da açık: basınca ikisi eşitlenir
            }

            // Sol: stad planı
            string stadName = string.IsNullOrEmpty(club.StadiumName) ? club.Name + " Arena" : club.StadiumName;
            var pw = Widget($"{stadName.ToUpperInvariant()}  ·  CAPACITY {st.Capacity:N0}", out var pb, 0f); pw.style.width = 600; pw.style.flexShrink = 0; pw.style.marginRight = 12;
            var plan = new VisualElement(); plan.AddToClassList("st-plan");
            var pitch = new VisualElement { pickingMode = PickingMode.Ignore }; pitch.AddToClassList("st-pitch"); plan.Add(pitch);
            foreach (var s in st.Sections)
            {
                if (!PlanBox.TryGetValue(s.Code, out var b)) continue;
                var box = new VisualElement(); box.AddToClassList("st-sec"); box.EnableInClassList("sel", InGroup(s.Code)); box.tooltip = s.Name;
                box.style.left = b.l; box.style.top = b.t; box.style.width = b.w; box.style.height = b.h;
                bool wide = b.w > b.h; box.style.flexDirection = wide ? FlexDirection.Row : FlexDirection.Column;
                var code = new Label(s.Code); code.AddToClassList("st-code"); box.Add(code);
                var price = new Label(); price.AddToClassList("st-price"); box.Add(price);
                var seats = new Label(s.Capacity.ToString("N0")); seats.AddToClassList("st-exp"); box.Add(seats);
                if (wide) { code.style.marginRight = 14; price.style.marginRight = 14; }
                planLabels[s.Code] = price;
                var sc = s.Code; box.RegisterCallback<ClickEvent>(_ => { _section = sc; UIShell.Instance.Rebuild(); });
                plan.Add(box);
            }
            pb.Add(plan);
            totalLbl = Line("", "muted"); totalLbl.style.marginTop = 8; pb.Add(totalLbl);
            // Kombine: sezon başında MUST RESPOND (gelen kutusu) → burada indirim seçilir ve PUT ON SALE (SeasonTicketCommand); satılınca adet · indirim · gelir yazar (bölüm adetleri ALL STANDS tablosunda)
            bool stPending = Session.Inbox[Boot.LocalSeat].Any(m => m.Pending && m.ActionKey == GameSession.AskSeasonTickets) && club.SeasonTicketSeason != World.Calendar.Season;
            var stTitle = Line("SEASON TICKETS", "tiny-title"); stTitle.style.marginTop = 10; pb.Add(stTitle);
            if (stPending)
            {
                int dmax = cfg.SeasonTicketDiscountMax; int disc = Math.Max(0, Math.Min(dmax, _stDiscount < 0 ? cfg.SeasonTicketDefaultDiscountPct : _stDiscount));
                var dr = new VisualElement(); dr.AddToClassList("row"); dr.style.alignItems = Align.Center;
                var dLbl = new Label($"{disc}% off"); dLbl.AddToClassList("st-big"); dLbl.style.minWidth = 92; dr.Add(dLbl);
                var dSlider = new SliderInt(0, dmax) { value = disc }; dSlider.AddToClassList("st-slider"); dSlider.style.flexGrow = 1; dSlider.style.marginLeft = 14; dr.Add(dSlider);
                pb.Add(dr);
                var dInfo = Line("", "muted"); pb.Add(dInfo);
                void RefreshDisc()
                {
                    var d = DraftStadium(st); var sec = d.Section(_section);
                    dLbl.text = $"{disc}% off";
                    dInfo.text = $"{grpName}: €{SeasonTickets.PricePerMatch(sec, disc)} a match × {SeasonTickets.HomeMatches(World)} home league matches = €{SeasonTickets.PricePerMatch(sec, disc) * SeasonTickets.HomeMatches(World):N0} a season";
                }
                dSlider.RegisterValueChangedCallback(e => { int v = Math.Max(0, Math.Min(dmax, (e.newValue + 2) / 5 * 5)); if (v != e.newValue) dSlider.SetValueWithoutNotify(v); disc = v; _stDiscount = v; RefreshDisc(); });   // 5'er 5'er
                var sell = new Button(() =>
                {
                    bool unsent = _draft.Any(kv => st.Section(kv.Key) != null && st.Section(kv.Key).Price != kv.Value);
                    if (unsent) { UIShell.Instance.Toast("Send the ticket prices first (SET PRICE) — the season tickets use them."); return; }
                    var r = Boot.Send(new SeasonTicketCommand { DiscountPct = disc });
                    UIShell.Instance.Toast(r.Message);
                    if (r.Ok) _stDiscount = -1;
                    UIShell.Instance.Rebuild();
                }) { text = "PUT ON SALE  ▶" }; sell.AddToClassList("setup-btn"); sell.style.marginLeft = 0; sell.style.marginTop = 6; sell.style.alignSelf = Align.FlexStart; pb.Add(sell);
                RefreshDisc();
            }
            else if (club.SeasonTicketSeason == World.Calendar.Season)
                pb.Add(Line($"{club.SeasonTicketsSold:N0} sold  ·  {club.SeasonTicketDiscountPct}% off  ·  {Money.Format(club.SeasonTicketRevenue)}", "muted"));
            else pb.Add(Line("Not on sale yet.", "muted"));
            row.Add(pw);

            // Sağ: seçili bölüm — fiyat kaydırıcısı ve bölüm tablosu
            var sw = Widget($"TICKET PRICE — {grpName.ToUpperInvariant()}", out var sb, 1f);
            sb.Add(Line($"{cur.Capacity + (twin?.Capacity ?? 0):N0} seats  ·  base price {Both(cur.BasePrice, twin?.BasePrice)}  ·  current price {Both(cur.Price, twin?.Price)}", "muted"));
            int draft = _draft.TryGetValue(cur.Code, out var dv) ? dv : cur.Price;
            var pr = new VisualElement(); pr.AddToClassList("row"); pr.style.alignItems = Align.Center; pr.style.marginTop = 8;
            priceLbl = new Label($"€{draft}"); priceLbl.AddToClassList("st-big"); pr.Add(priceLbl);
            var minus = new Button { text = "−" }; minus.AddToClassList("tool-btn"); minus.style.marginLeft = 14; pr.Add(minus);
            var slider = new SliderInt(cfg.TicketMin, cfg.TicketMax) { value = draft }; slider.AddToClassList("st-slider"); slider.style.flexGrow = 1; pr.Add(slider);
            var plus = new Button { text = "+" }; plus.AddToClassList("tool-btn"); pr.Add(plus);
            sb.Add(pr);
            slider.RegisterValueChangedCallback(e => { int v = Math.Max(cfg.TicketMin, Math.Min(cfg.TicketMax, Stadium.RoundTo5(e.newValue))); if (v != e.newValue) slider.SetValueWithoutNotify(v); _draft[cur.Code] = v; if (twin != null) _draft[twin.Code] = v; Refresh(); });   // kaydırıcı 5'er 5'er: 45 · 50 · 55 (fiyatlar 5'in katı); taslak eşe de yazılır
            minus.clicked += () => slider.value = Math.Max(cfg.TicketMin, slider.value - 5);
            plus.clicked += () => slider.value = Math.Min(cfg.TicketMax, slider.value + 5);
            var btns = new VisualElement(); btns.AddToClassList("row"); btns.style.marginTop = 10;
            setBtn = new Button(() =>
            {
                int v = _draft.TryGetValue(cur.Code, out var x) ? x : cur.Price;
                var r = Boot.Send(new TicketPriceCommand { Section = cur.Code, Price = v });   // çekirdek fiyatı eşine de yazar
                UIShell.Instance.Toast(r.Message);
                if (r.Ok) { _draft.Remove(cur.Code); if (twin != null) _draft.Remove(twin.Code); }
                UIShell.Instance.Rebuild();
            }) { text = "SET PRICE  ▶" }; setBtn.AddToClassList("setup-btn"); setBtn.style.marginLeft = 0; btns.Add(setBtn);
            var reset = new Button(() => { _draft.Remove(cur.Code); if (twin != null) _draft.Remove(twin.Code); UIShell.Instance.Rebuild(); }) { text = "RESET" }; reset.AddToClassList("tool-btn"); btns.Add(reset);
            var basePrice = new Button(() => { slider.value = cur.BasePrice; }) { text = $"BASE  €{cur.BasePrice}" }; basePrice.AddToClassList("tool-btn"); btns.Add(basePrice);
            sb.Add(btns);

            // Grup tablosu: dört satır (karşılıklı tribünler bir arada) — koltuk ve kombine toplam; eşlerin fiyatı ayrıysa ikisi de
            sb.Add(Line("ALL STANDS", "tiny-title"));
            var head = new VisualElement(); head.AddToClassList("row"); head.AddToClassList("st-row"); head.AddToClassList("st-head");
            bool stSold = club.SeasonTicketSeason == World.Calendar.Season;
            foreach (var (txt, wd) in new[] { ("STAND", 190f), ("SEATS", 70f), ("SEASON", 70f), ("PRICE €", 90f), ("BASE €", 90f) }) { if (txt == "SEASON" && !stSold) continue; var l = new Label(txt); l.style.width = wd; head.Add(l); }
            sb.Add(head);
            foreach (var s in st.Sections)
            {
                if (!Stadium.IsPairLead(s.Code) && st.Mirror(s) != null) continue;   // grubun ikinci bölümü: satırı eşiyle yazıldı
                var m = st.Mirror(s);
                int Draft(StadiumSection x) => _draft.TryGetValue(x.Code, out var p) ? p : x.Price;
                int dp = Draft(s); int? dm = m != null ? Draft(m) : (int?)null;
                bool unsent = dp != s.Price || (m != null && dm.Value != m.Price);
                string priceTxt = (dm.HasValue && dm.Value != dp ? $"{dp} / {dm.Value}" : dp.ToString()) + (unsent ? "*" : "");
                string baseTxt = m != null && m.BasePrice != s.BasePrice ? $"{s.BasePrice} / {m.BasePrice}" : s.BasePrice.ToString();
                var r = new VisualElement(); r.AddToClassList("row"); r.AddToClassList("st-row"); r.EnableInClassList("sel", InGroup(s.Code));
                foreach (var (txt, wd) in new[] { (Stadium.PairName(s.Code), 190f), ((s.Capacity + (m?.Capacity ?? 0)).ToString("N0"), 70f), (stSold ? (s.SeasonTickets + (m?.SeasonTickets ?? 0)).ToString("N0") : null, 70f), (priceTxt, 90f), (baseTxt, 90f) }) { if (txt == null) continue; var l = new Label(txt); l.style.width = wd; r.Add(l); }
                var sc = s.Code; r.RegisterCallback<ClickEvent>(_ => { _section = sc; UIShell.Instance.Rebuild(); });
                sb.Add(r);
            }
            if (_draft.Any(kv => st.Section(kv.Key) != null && st.Section(kv.Key).Price != kv.Value)) sb.Add(Line("* not sent yet — select the stand and press SET PRICE.", "muted"));
            {   // başlık + SEASON seçicisi: süren sezon başta, ardından kulübün seyircili ev maçı olan biten sezonlar (yeniden eskiye); biten sezon yoksa seçici çıkmaz
                var seasons = new List<(string label, int season)> { (World.SeasonLabel, 0) };
                for (int i = World.History.Count - 1; i >= 0; i--) if (AttendanceGames(club, World.History[i].Season).Count > 0) seasons.Add((World.History[i].Label, World.History[i].Season));
                if (seasons.FindIndex(x => x.season == _attSeason) < 0) _attSeason = 0;   // arşivde olmayan sezon (başka kayıt yüklendi): süren sezon
                var ah = new VisualElement(); ah.AddToClassList("row"); ah.style.alignItems = Align.Center;
                ah.Add(Line(seasons.Count > 1 ? "ATTENDANCE — HOME MATCHES" : "ATTENDANCE — HOME MATCHES THIS SEASON", "tiny-title"));
                if (seasons.Count > 1)
                {
                    var asp = new VisualElement(); asp.AddToClassList("grow"); ah.Add(asp);
                    var labels = seasons.Select(x => x.label).ToList();
                    var sdd = new DropdownField(labels, Math.Max(0, seasons.FindIndex(x => x.season == _attSeason))) { tooltip = "Season" };
                    sdd.AddToClassList("years-dd"); sdd.style.width = 110;
                    sdd.RegisterValueChangedCallback(e => { int i = labels.IndexOf(e.newValue); if (i < 0) return; _attSeason = seasons[i].season; UIShell.Instance.Rebuild(); });
                    ah.Add(sdd);
                }
                sb.Add(ah);
            }
            sb.Add(AttendanceChart(club, st.Capacity));
            row.Add(sw);
            Refresh();
            return row;
        }

        /// <summary>Seyirci grafiğinin maçları: kulübün oynanmış, seyircili ev maçları tarih sırasıyla (tarafsız saha hariç). season 0 = süren sezon (dünyadan; hazırlık maçları dahil),
        /// > 0 = biten sezon (arşivden — World.ArchiveOf: lig, Championship ve play-off'u, Avrupa kupaları, FA Cup; hazırlık maçları arşive girmez).</summary>
        private List<Match> AttendanceGames(Club club, int season)
        {
            IEnumerable<Match> src;
            if (season > 0) { var arch = World.ArchiveOf(season); src = arch == null ? Enumerable.Empty<Match>() : arch.AllMatches(); }
            else { var from = World.SeasonStartDate; src = World.MatchesOf(club.Id).Where(m => m.Date >= from); }
            return src.Where(m => m.Played && m.HomeClubId == club.Id && m.Attendance > 0 && !DomesticCup.IsNeutral(m)).OrderBy(m => m.Date).ToList();
        }

        /// <summary>SEYİRCİ GRAFİĞİ (TICKETS, ALL STANDS'in altında; Painter2D): seçili sezonun (_attSeason — başlıktaki SEASON seçicisi; AttendanceGames) oynanmış ev maçları tarih sırasıyla — lig, kupalar, Avrupa, hazırlık (tarafsız saha — FA Cup yarı finali / finali,
        /// play-off finali — hariç: seyirci bizim stadımızın değil). Dikey eksen 0 – stad kapasitesi (üst çizgi dolu stat), her maç bir nokta, altında dolu alan; altta maç günleri. Fare bir maçın
        /// sütununa gelince noktası büyür ve altında açılır pencere: gün, yarışma, skor, seyirci ve doluluk (UIShell.ShowHover — SummaryChart'taki düzen). Seyirci maçla kayda girer (Match.Attendance):
        /// yüklenen oyunda sezonun geçmişi görünür. Talep parametreleri (beklenen seyirci, başarı, maç önemi) yazılmaz.</summary>
        private VisualElement AttendanceChart(Club club, int capacity)
        {
            const int PadL = 56, PadT = 10, PadB = 8; const float H = 150f;
            var games = AttendanceGames(club, _attSeason);
            var box = new VisualElement(); box.AddToClassList("fs-chartbox"); box.style.marginTop = 4;
            if (games.Count == 0) { box.Add(Line("No home matches yet this season.", "muted")); return box; }
            int n = games.Count; long top = Math.Max(1, Math.Max(capacity, games.Max(m => m.Attendance)));
            var chart = new VisualElement(); chart.AddToClassList("fs-chart"); chart.style.height = H;
            float plotH = H - PadT - PadB;
            float Y(long v) => PadT + plotH - (float)(plotH * v / (double)top);
            var col = KindColor(FinanceKind.GateReceipts);
            int hov = -1;
            chart.generateVisualContent += ctx =>
            {
                var p = ctx.painter2D; var rect = ctx.visualElement.contentRect;
                float plotW = rect.width - PadL - 8, colW = plotW / n;
                float X(int i) => PadL + (i + 0.5f) * colW;
                p.lineWidth = 1f;
                for (int g = 0; g <= 4; g++) { float y = PadT + plotH * g / 4f; p.strokeColor = new UnityEngine.Color(1, 1, 1, g == 0 ? 0.30f : 0.08f); p.BeginPath(); p.MoveTo(new UnityEngine.Vector2(PadL, y)); p.LineTo(new UnityEngine.Vector2(PadL + plotW, y)); p.Stroke(); }   // üst çizgi: kapasite
                if (hov >= 0) { p.strokeColor = new UnityEngine.Color(1, 1, 1, 0.25f); p.BeginPath(); p.MoveTo(new UnityEngine.Vector2(X(hov), PadT)); p.LineTo(new UnityEngine.Vector2(X(hov), PadT + plotH)); p.Stroke(); }
                p.BeginPath(); p.MoveTo(new UnityEngine.Vector2(X(0), Y(0)));
                for (int i = 0; i < n; i++) p.LineTo(new UnityEngine.Vector2(X(i), Y(games[i].Attendance)));
                p.LineTo(new UnityEngine.Vector2(X(n - 1), Y(0))); p.ClosePath();
                p.fillColor = new UnityEngine.Color(col.r, col.g, col.b, 0.22f); p.Fill();
                if (n > 1) { p.BeginPath(); for (int i = 0; i < n; i++) { var pt = new UnityEngine.Vector2(X(i), Y(games[i].Attendance)); if (i == 0) p.MoveTo(pt); else p.LineTo(pt); } p.strokeColor = col; p.lineWidth = 2f; p.lineJoin = LineJoin.Round; p.Stroke(); }
                p.fillColor = col;
                for (int i = 0; i < n; i++) { p.BeginPath(); p.Arc(new UnityEngine.Vector2(X(i), Y(games[i].Attendance)), i == hov ? 5f : 3f, 0f, 360f); p.Fill(); }
            };
            string Tip(int i)
            {
                var m = games[i]; var opp = World.GetClub(m.AwayClubId);
                int pct = capacity > 0 ? (int)Math.Round(100.0 * m.Attendance / capacity) : 0;
                return $"{m.Date.ToString(_attSeason > 0 ? "ddd d MMM yyyy" : "ddd d MMM", Ui)} — {GameSession.CompetitionLabel(m.Competition)}\n{club.DisplayName} {m.HomeGoals}-{m.AwayGoals} {opp?.DisplayName}\nAttendance {m.Attendance:N0}" + (capacity > 0 ? $" ({Math.Min(100, pct)}% full)" : "");
            }
            {   // maçın sütununa gelince: noktanın altında açılır pencere (ShowHover çapası noktadaki 1 px'lik görünmez işaret — konumu yerleşince pencere açılır)
                var mark = new VisualElement { pickingMode = PickingMode.Ignore }; mark.style.position = UnityEngine.UIElements.Position.Absolute; mark.style.width = 1; mark.style.height = 1; chart.Add(mark);
                mark.RegisterCallback<GeometryChangedEvent>(_ => { if (hov >= 0) UIShell.Instance?.ShowHover(mark, Tip(hov)); });
                void Off() { if (hov < 0) return; hov = -1; chart.MarkDirtyRepaint(); UIShell.Instance?.HideHover(); }
                chart.RegisterCallback<PointerMoveEvent>(e =>
                {
                    var lp = chart.WorldToLocal(new UnityEngine.Vector2(e.position.x, e.position.y)); float colW = (chart.contentRect.width - PadL - 8) / n;
                    int i = lp.x < PadL || colW <= 0 ? -1 : Math.Min(n - 1, (int)((lp.x - PadL) / colW));
                    if (i < 0) { Off(); return; }
                    if (i == hov) return;
                    hov = i; chart.MarkDirtyRepaint();
                    mark.style.left = PadL + (i + 0.5f) * colW; mark.style.top = Y(games[i].Attendance) + 6;
                });
                chart.RegisterCallback<PointerLeaveEvent>(e => { if (e.target == chart) Off(); });
                chart.RegisterCallback<DetachFromPanelEvent>(_ => { if (hov >= 0) UIShell.Instance?.HideHover(); });
            }
            for (int g = 0; g <= 4; g++)
            {
                long v = top - top * g / 4;
                var l = new Label(v.ToString("N0")); l.AddToClassList("fin-axis");
                l.style.position = UnityEngine.UIElements.Position.Absolute; l.style.left = 0; l.style.width = PadL - 8; l.style.top = PadT + plotH * g / 4f - 8;
                chart.Add(l);
            }
            box.Add(chart);
            // maç günleri: grafiğin sütunlarıyla hizalı eşit hücreler (çoksa seyreltilir)
            var days = new VisualElement(); days.AddToClassList("row"); days.AddToClassList("fs-months");
            var sp = new VisualElement(); sp.style.width = PadL; sp.style.flexShrink = 0; days.Add(sp);
            int every = n <= 10 ? 1 : n <= 20 ? 2 : 3;
            for (int i = 0; i < n; i++) { var cell = new Label(i % every == 0 ? games[i].Date.ToString("d MMM", Ui) : ""); cell.AddToClassList("fs-month"); days.Add(cell); }
            var sp2 = new VisualElement(); sp2.style.width = 8; sp2.style.flexShrink = 0; days.Add(sp2);
            box.Add(days);
            return box;
        }

        // ---------- INCOME / EXPENDITURE (ortak düzen) ----------
        // Seçim: anahtar "Kind" ya da "Kind/Competition"; oturum boyunca hatırlanır, başlangıçta hepsi seçili (gelir ve gider kalemleri ayrı türler, tek küme yeter)
        private static HashSet<string> s_incomeOff = new HashSet<string>();
        private static string Key(FinanceKind k, CompetitionKind? c = null) => c.HasValue ? $"{k}/{c.Value}" : k.ToString();
        private static bool On(FinanceKind k, CompetitionKind? c = null) => !s_incomeOff.Contains(Key(k, c));

        /// <summary>Kalem rengi (liste noktası ve grafik çizgisi).</summary>
        private static UnityEngine.Color KindColor(FinanceKind k) => k switch
        {
            FinanceKind.PlayersSold => new UnityEngine.Color(0.78f, 0.78f, 0.84f),
            FinanceKind.TvRevenue => new UnityEngine.Color(0.35f, 0.82f, 0.86f),
            FinanceKind.PrizeMoney => new UnityEngine.Color(0.95f, 0.50f, 0.55f),
            FinanceKind.GateReceipts => new UnityEngine.Color(0.43f, 0.87f, 0.43f),
            FinanceKind.MatchDayIncome => new UnityEngine.Color(0.40f, 0.62f, 0.95f),
            FinanceKind.Merchandising => new UnityEngine.Color(1.00f, 0.62f, 0.32f),
            FinanceKind.SeasonTickets => new UnityEngine.Color(0.99f, 0.84f, 0.45f),
            FinanceKind.Sponsorship => new UnityEngine.Color(0.80f, 0.50f, 0.90f),
            FinanceKind.Wages => new UnityEngine.Color(0.95f, 0.45f, 0.45f),
            FinanceKind.StaffWages => new UnityEngine.Color(0.95f, 0.65f, 0.40f),
            FinanceKind.Bonuses => new UnityEngine.Color(0.99f, 0.84f, 0.45f),
            FinanceKind.TransferFees => new UnityEngine.Color(0.35f, 0.82f, 0.86f),
            FinanceKind.Coaching => new UnityEngine.Color(0.43f, 0.87f, 0.43f),
            FinanceKind.TravelCosts => new UnityEngine.Color(0.40f, 0.62f, 0.95f),
            FinanceKind.Facilities => new UnityEngine.Color(1.00f, 0.62f, 0.32f),
            FinanceKind.Scouting => new UnityEngine.Color(0.80f, 0.50f, 0.90f),
            FinanceKind.YouthSetup => new UnityEngine.Color(0.60f, 0.90f, 0.70f),
            FinanceKind.LoanRepayment => new UnityEngine.Color(0.78f, 0.78f, 0.84f),
            FinanceKind.MatchDayExpenses => new UnityEngine.Color(0.90f, 0.70f, 0.50f),
            _ => new UnityEngine.Color(0.6f, 0.6f, 0.66f),
        };

        /// <summary>Seçili kalemleri süzer (gelir ya da gider tarafı): alt kırılımlı kalemde yarışma da seçili olmalı.</summary>
        private static bool Selected(FinanceEntry e, bool income)
        {
            if ((income ? !FinanceInfo.IsIncome(e.Kind) : !FinanceInfo.IsExpense(e.Kind)) || !On(e.Kind)) return false;   // kredi anaparası (kasa hareketi) iki sekmede de yok
            return !FinanceInfo.HasCompetitions(e.Kind) || !e.Competition.HasValue || On(e.Kind, e.Competition);
        }
        /// <summary>Gider satırları eksi yazılıdır; ekranda mutlak değer.</summary>
        private static long Abs(long v) => Math.Abs(v);

        private VisualElement LedgerTab(Club club, bool income)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.style.flexGrow = 1; row.style.alignItems = Align.FlexStart;
            row.Add(LedgerList(club, income));
            var right = new VisualElement(); right.style.flexGrow = 1; right.style.minWidth = 0;
            right.Add(LedgerStrip(club, income));
            right.Add(LedgerChart(club, income));
            row.Add(right);
            return row;
        }

        /// <summary>Sol liste: kalemler (FM sırası), gelirde TV Revenue ve Prize Money altında yarışmalar; onay kutusu + renk noktası + ad + sezon toplamı. ALL / NONE.</summary>
        private VisualElement LedgerList(Club club, bool income)
        {
            var kinds = income ? FinanceInfo.IncomeKinds : FinanceInfo.ExpenseKinds;
            var w = Widget(income ? "INCOME" : "EXPENDITURE", out var body, 0f); w.style.width = 340; w.style.flexShrink = 0; w.style.marginRight = 12;
            var ss = World.SeasonStartDate; var to = ss.AddYears(1);   // süren sezon
            var tools = new VisualElement(); tools.AddToClassList("row"); tools.style.marginBottom = 6;
            var all = new Button(() => { foreach (var k in kinds) { s_incomeOff.Remove(Key(k)); foreach (var c in FinanceInfo.Competitions(k)) s_incomeOff.Remove(Key(k, c)); } UIShell.Instance.Rebuild(); }) { text = "ALL" }; all.AddToClassList("tool-btn"); all.style.marginLeft = 0; tools.Add(all);
            var none = new Button(() =>
            {
                foreach (var k in kinds) { s_incomeOff.Add(Key(k)); foreach (var c in FinanceInfo.Competitions(k)) s_incomeOff.Add(Key(k, c)); }
                UIShell.Instance.Rebuild();
            }) { text = "NONE" }; none.AddToClassList("tool-btn"); tools.Add(none);
            body.Add(tools);
            foreach (var k in kinds)
            {
                var kind = k;
                long total = Abs(FinanceInfo.Sum(club.Ledger, e => e.Kind == kind, ss, to));
                body.Add(IncomeRow(FinanceInfo.Label(k), total, KindColor(k), On(k), false, v =>
                {
                    if (v) { s_incomeOff.Remove(Key(kind)); foreach (var c in FinanceInfo.Competitions(kind)) s_incomeOff.Remove(Key(kind, c)); }
                    else { s_incomeOff.Add(Key(kind)); foreach (var c in FinanceInfo.Competitions(kind)) s_incomeOff.Add(Key(kind, c)); }
                    UIShell.Instance.Rebuild();
                }));
                foreach (var c in FinanceInfo.Competitions(k))
                {
                    var comp = c;
                    long sub = Abs(FinanceInfo.Sum(club.Ledger, e => e.Kind == kind && e.Competition == comp, ss, to));
                    body.Add(IncomeRow(FinanceInfo.Label(c), sub, KindColor(k), On(k) && On(k, c), true, comp, v =>
                    {
                        if (v) { s_incomeOff.Remove(Key(kind, comp)); s_incomeOff.Remove(Key(kind)); }
                        else { s_incomeOff.Add(Key(kind, comp)); if (FinanceInfo.Competitions(kind).All(x => s_incomeOff.Contains(Key(kind, x)))) s_incomeOff.Add(Key(kind)); }
                        UIShell.Instance.Rebuild();
                    }));
                }
            }
            long season = Abs(FinanceInfo.Sum(club.Ledger, e => income ? FinanceInfo.IsIncome(e.Kind) : FinanceInfo.IsExpense(e.Kind), ss, to));   // yalnız listedeki kalemler: kasa hareketleri (draft bonservisleri StartUp, kredi anaparası) gider değildir, "gelir olmayan" sayımı onları da topluyordu
            var foot = new VisualElement(); foot.AddToClassList("row"); foot.AddToClassList("fin-row"); foot.AddToClassList("total");
            var fl = new Label("TOTAL THIS SEASON"); fl.AddToClassList("fin-name"); fl.style.marginLeft = 30; foot.Add(fl);
            var fv = new Label(Money.Format(season)); fv.AddToClassList("fin-amt"); foot.Add(fv);
            body.Add(foot);
            return w;
        }

        private static VisualElement IncomeRow(string name, long amount, UnityEngine.Color color, bool on, bool sub, Action<bool> set) => IncomeRow(name, amount, color, on, sub, null, set);
        /// <param name="comp">Yarışma alt satırı (TV Revenue / Prize Money altında): noktanın yanında yarışmanın logosu (14 px, beyaz; logosuz yarışmada yok).</param>
        private static VisualElement IncomeRow(string name, long amount, UnityEngine.Color color, bool on, bool sub, CompetitionKind? comp, Action<bool> set)
        {
            var r = new VisualElement(); r.AddToClassList("row"); r.AddToClassList("fin-row"); if (sub) r.AddToClassList("sub");
            var t = new Toggle { value = on }; t.AddToClassList("setup-toggle"); t.AddToClassList("fin-toggle");
            t.RegisterValueChangedCallback(e => set(e.newValue)); r.Add(t);
            var dot = new VisualElement(); dot.AddToClassList("fin-dot"); dot.style.backgroundColor = sub ? new UnityEngine.Color(color.r, color.g, color.b, 0.45f) : color; r.Add(dot);
            var cl = comp.HasValue ? CompLogos.Icon(comp.Value, 14) : null; if (cl != null) { cl.AddToClassList("fin-comp-logo"); r.Add(cl); }
            var n = new Label(name); n.AddToClassList("fin-name"); if (!on) n.AddToClassList("off"); r.Add(n);
            var a = new Label(Money.Format(amount)); a.AddToClassList("fin-amt"); if (!on) a.AddToClassList("off"); r.Add(a);
            r.RegisterCallback<ClickEvent>(e => { if (e.target == r || e.target == n || e.target == a || e.target == dot) set(!on); });
            return r;
        }

        /// <summary>Üst şerit: THIS MONTH · LAST MONTH · THIS SEASON · LAST SEASON — büyük rakam seçili kalemler, altında soluk rakam tarafın tümü.</summary>
        private VisualElement LedgerStrip(Club club, bool income)
        {
            var strip = new VisualElement(); strip.AddToClassList("row"); strip.AddToClassList("fin-strip");
            var today = World.Calendar.Today; var m0 = new DateTime(today.Year, today.Month, 1);
            var ss = World.SeasonStartDate;   // süren sezon
            var head = new VisualElement(); head.AddToClassList("fin-stat"); head.style.flexBasis = 200; head.style.flexGrow = 0; head.style.flexShrink = 0;   // .fin-stat'ın flex-basis: 0'ı width'i eziyordu: kutu sıfır ende kalıp THIS MONTH'un üstüne biniyordu
            var h1 = new Label(income ? "TOTAL INCOME" : "TOTAL EXPENDITURE"); h1.AddToClassList("fin-stat-value"); head.Add(h1);
            var h2 = new Label("selected items · all items below"); h2.AddToClassList("fin-stat-sub"); head.Add(h2);
            strip.Add(head);
            void Stat(string title, DateTime from, DateTime to)
            {
                long sel = Abs(FinanceInfo.Sum(club.Ledger, e => Selected(e, income), from, to)), all = Abs(FinanceInfo.Sum(club.Ledger, e => income ? FinanceInfo.IsIncome(e.Kind) : FinanceInfo.IsExpense(e.Kind), from, to));
                var box = new VisualElement(); box.AddToClassList("fin-stat");
                var t = new Label(title); t.AddToClassList("fin-stat-title"); box.Add(t);
                var v = new Label(Money.Format(sel)); v.AddToClassList("fin-stat-value"); box.Add(v);
                var s2 = new Label(Money.Format(all)); s2.AddToClassList("fin-stat-sub"); box.Add(s2);
                strip.Add(box);
            }
            Stat("THIS MONTH", m0, m0.AddMonths(1));
            Stat("LAST MONTH", m0.AddMonths(-1), m0);
            Stat("THIS SEASON", ss, ss.AddYears(1));
            Stat("LAST SEASON", ss.AddYears(-1), ss);
            return strip;
        }

        /// <summary>Aylık grafik (Painter2D): sezon ayları (Temmuz–Haziran), seçili kalemlerin toplamı dolu alan + çizgi (gelir turuncu, gider kırmızı), birden çok kalem
        /// seçiliyse kalem çizgileri; gelecek aylar boş. Sol eksen 5 kademe; altta ay adları ve aylık toplam satırı (eksen etiketi görevi de görür).
        /// AY DÖKÜMÜ: fare bir ayın sütununa (grafikte) ya da ay satırındaki hücresine gelince toplam noktası büyür ve grafiğin altında (ayın sütununa ortalı; sayfaya sığmazsa yukarı
        /// kayar) o ayın dökümü açılır — soldaki liste penceresiyle aynı görünüm: başlık "INCOME — MAY 2027", her kalem ve alt kalem (onay kutusu, renk noktası, ad, ayın tutarı; seçili olmayan soluk),
        /// altta ayın toplamı (bütün kalemler). Pencere fareyi tutmaz; fare grafikten ve ay satırından çıkınca kapanır. Gelecek aylarda açılmaz.</summary>
        private VisualElement LedgerChart(Club club, bool income)
        {
            const int Months = 12, PadL = 64, PadT = 14, PadB = 8;
            var w = Widget(income ? "MONTHLY INCOME" : "MONTHLY EXPENDITURE", out var body, 0f); w.style.marginRight = 0;
            var ss = World.SeasonStartDate; var start = new DateTime(ss.Year, ss.Month, 1);   // süren sezonun on iki ayı
            var today = World.Calendar.Today; int cur = Math.Min(Months - 1, Math.Max(-1, (today.Year - start.Year) * 12 + today.Month - start.Month));
            long[] total = FinanceInfo.Monthly(club.Ledger, e => Selected(e, income), start, Months).Select(Abs).ToArray();
            var series = (income ? FinanceInfo.IncomeKinds : FinanceInfo.ExpenseKinds).Where(k => On(k)).Select(k => (kind: k, vals: FinanceInfo.Monthly(club.Ledger, e => e.Kind == k && Selected(e, income), start, Months).Select(Abs).ToArray())).Where(s => s.vals.Any(v => v != 0)).ToList();
            long max = Math.Max(total.Max(), series.Count > 0 ? series.Max(s => s.vals.Max()) : 0);
            long top = NiceCeiling(max);

            var chart = new VisualElement(); chart.AddToClassList("fin-chart");
            float H = 260; chart.style.height = H;
            int hov = -1;   // fare altındaki ay (ay dökümü açık)
            chart.generateVisualContent += ctx =>
            {
                var p = ctx.painter2D; var rect = ctx.visualElement.contentRect;
                float plotW = rect.width - PadL - 8, plotH = rect.height - PadT - PadB, colW = plotW / Months;
                float X(int i) => PadL + (i + 0.5f) * colW;
                float Y(long v) => PadT + plotH - (top > 0 ? (float)(plotH * v / (double)top) : 0);
                // ızgara
                p.lineWidth = 1f; p.strokeColor = new UnityEngine.Color(1, 1, 1, 0.08f);
                for (int g = 0; g <= 4; g++) { float y = PadT + plotH * g / 4f; p.BeginPath(); p.MoveTo(new UnityEngine.Vector2(PadL, y)); p.LineTo(new UnityEngine.Vector2(PadL + plotW, y)); p.Stroke(); }
                for (int i = 0; i <= Months; i++) { float x = PadL + i * colW; p.BeginPath(); p.MoveTo(new UnityEngine.Vector2(x, PadT)); p.LineTo(new UnityEngine.Vector2(x, PadT + plotH)); p.Stroke(); }
                if (cur < 0 || top <= 0) return;
                var accent = income ? new UnityEngine.Color(1f, 0.698f, 0.29f) : new UnityEngine.Color(0.93f, 0.36f, 0.32f);
                // toplam: dolu alan + çizgi
                p.BeginPath(); p.MoveTo(new UnityEngine.Vector2(X(0), Y(0)));
                for (int i = 0; i <= cur; i++) p.LineTo(new UnityEngine.Vector2(X(i), Y(total[i])));
                p.LineTo(new UnityEngine.Vector2(X(cur), Y(0))); p.ClosePath();
                p.fillColor = new UnityEngine.Color(accent.r, accent.g, accent.b, 0.22f); p.Fill();
                p.BeginPath(); for (int i = 0; i <= cur; i++) { var pt = new UnityEngine.Vector2(X(i), Y(total[i])); if (i == 0) p.MoveTo(pt); else p.LineTo(pt); }
                p.strokeColor = accent; p.lineWidth = 2.5f; p.lineJoin = LineJoin.Round; p.Stroke();
                // kalem çizgileri (birden çok kalem seçiliyse)
                if (series.Count > 1)
                {
                    foreach (var s in series)
                    {
                        p.BeginPath(); for (int i = 0; i <= cur; i++) { var pt = new UnityEngine.Vector2(X(i), Y(s.vals[i])); if (i == 0) p.MoveTo(pt); else p.LineTo(pt); }
                        var c = KindColor(s.kind); p.strokeColor = new UnityEngine.Color(c.r, c.g, c.b, 0.9f); p.lineWidth = 1.5f; p.Stroke();
                    }
                }
                // toplam noktaları
                p.fillColor = accent;
                for (int i = 0; i <= cur; i++) { p.BeginPath(); p.Arc(new UnityEngine.Vector2(X(i), Y(total[i])), i == hov ? 5.5f : 3.5f, 0f, 360f); p.Fill(); }
            };
            // sol eksen etiketleri (5 kademe; yükseklik sabit olduğundan konum doğrudan)
            float plotHeight = H - PadT - PadB;
            for (int g = 0; g <= 4; g++)
            {
                var l = new Label(Money.Format(top * (4 - g) / 4)); l.AddToClassList("fin-axis");
                l.style.position = UnityEngine.UIElements.Position.Absolute; l.style.left = 0; l.style.width = PadL - 8; l.style.top = PadT + plotHeight * g / 4f - 8;
                chart.Add(l);
            }
            body.Add(chart);
            // ay satırı: ad + seçili toplam (grafiğin sütunlarıyla hizalı)
            var months = new VisualElement(); months.AddToClassList("row"); months.AddToClassList("fin-months");
            var sp = new VisualElement(); sp.style.width = PadL; sp.style.flexShrink = 0; months.Add(sp);
            // AY DÖKÜMÜ penceresi (sayfanın kökünde, her şeyin üstünde; fareyi tutmaz)
            VisualElement pop = null; int popAt = -1;
            void PlacePop()
            {
                if (pop == null || popAt < 0 || _root == null || pop.style.display == DisplayStyle.None) return;
                var rb = _root.worldBound; var cb = chart.worldBound; var wb = w.worldBound;
                float colW = (cb.width - PadL - 8) / Months, cx = cb.xMin + PadL + (popAt + 0.5f) * colW;
                float pw = float.IsNaN(pop.resolvedStyle.width) || pop.resolvedStyle.width <= 0 ? 340 : pop.resolvedStyle.width, ph = float.IsNaN(pop.resolvedStyle.height) ? 0 : pop.resolvedStyle.height;
                float left = Math.Max(0, Math.Min(cx - pw / 2 - rb.xMin, rb.width - pw));
                float topY = wb.yMax + 6 - rb.yMin; if (topY + ph > rb.height) topY = Math.Max(0, rb.height - ph);   // sayfaya sığmazsa yukarı kayar
                pop.style.left = left; pop.style.top = topY;
            }
            void FillPop(int i)
            {
                pop.Clear();
                var from = start.AddMonths(i); var to = from.AddMonths(1);
                var pw = Widget($"{(income ? "INCOME" : "EXPENDITURE")} — {from.ToString("MMMM yyyy", Ui).ToUpperInvariant()}", out var pb, 0f); pw.style.width = 340; pw.style.marginRight = 0;
                foreach (var k in income ? FinanceInfo.IncomeKinds : FinanceInfo.ExpenseKinds)
                {
                    var kind = k;
                    pb.Add(IncomeRow(FinanceInfo.Label(k), Abs(FinanceInfo.Sum(club.Ledger, e => e.Kind == kind, from, to)), KindColor(k), On(k), false, _ => { }));
                    foreach (var c in FinanceInfo.Competitions(k))
                    {
                        var comp = c;
                        pb.Add(IncomeRow(FinanceInfo.Label(c), Abs(FinanceInfo.Sum(club.Ledger, e => e.Kind == kind && e.Competition == comp, from, to)), KindColor(k), On(k) && On(k, c), true, comp, _ => { }));
                    }
                }
                long all = Abs(FinanceInfo.Sum(club.Ledger, e => income ? FinanceInfo.IsIncome(e.Kind) : FinanceInfo.IsExpense(e.Kind), from, to));
                var foot = new VisualElement(); foot.AddToClassList("row"); foot.AddToClassList("fin-row"); foot.AddToClassList("total");
                var fl = new Label($"TOTAL {from.ToString("MMMM", Ui).ToUpperInvariant()}"); fl.AddToClassList("fin-name"); fl.style.marginLeft = 30; foot.Add(fl);
                var fv = new Label(Money.Format(all)); fv.AddToClassList("fin-amt"); foot.Add(fv);
                pb.Add(foot);
                pop.Add(pw);
                pop.Query<VisualElement>().ForEach(x => x.pickingMode = PickingMode.Ignore);
            }
            void HideMonth() { if (hov >= 0) { hov = -1; chart.MarkDirtyRepaint(); } if (pop != null) pop.style.display = DisplayStyle.None; }
            void ShowMonth(int i)
            {
                if (i < 0 || i > cur || _root == null) { HideMonth(); return; }
                if (hov != i) { hov = i; chart.MarkDirtyRepaint(); }
                if (pop == null) { pop = new VisualElement { pickingMode = PickingMode.Ignore }; pop.AddToClassList("fin-pop"); pop.RegisterCallback<GeometryChangedEvent>(_ => PlacePop()); _root.Add(pop); }
                if (popAt != i) { popAt = i; FillPop(i); }
                pop.style.display = DisplayStyle.Flex; pop.BringToFront(); PlacePop();
            }
            chart.RegisterCallback<PointerMoveEvent>(e =>
            {
                var lp = chart.WorldToLocal(new UnityEngine.Vector2(e.position.x, e.position.y)); float colW = (chart.contentRect.width - PadL - 8) / Months;
                ShowMonth(lp.x < PadL || colW <= 0 ? -1 : Math.Min(Months - 1, (int)((lp.x - PadL) / colW)));
            });
            chart.RegisterCallback<PointerLeaveEvent>(e => { if (e.target == chart) HideMonth(); });
            for (int i = 0; i < Months; i++)
            {
                int mi = i;
                var cell = new VisualElement(); cell.AddToClassList("fin-month"); if (i == cur) cell.AddToClassList("now"); if (i > cur) cell.AddToClassList("future");
                var mn = new Label(start.AddMonths(i).ToString("MMM", Ui).ToUpperInvariant()); mn.AddToClassList("fin-month-name"); cell.Add(mn);
                var mv = new Label(i <= cur ? Money.Format(total[i]) : "—"); mv.AddToClassList("fin-month-val"); cell.Add(mv);
                cell.RegisterCallback<PointerEnterEvent>(_ => ShowMonth(mi));   // ay satırındaki hücre de ayın dökümünü açar
                months.Add(cell);
            }
            months.RegisterCallback<PointerLeaveEvent>(e => { if (e.target == months) HideMonth(); });
            var sp2 = new VisualElement(); sp2.style.width = 8; sp2.style.flexShrink = 0; months.Add(sp2);
            body.Add(months);
            return w;
        }

        /// <summary>Eksen tepesi: 1 · 2 · 2,5 · 5 × 10ⁿ basamaklarından değeri aşan en küçüğü (0 → 1M).</summary>
        private static long NiceCeiling(long v)
        {
            if (v <= 0) return 1_000_000;
            double p = Math.Pow(10, Math.Floor(Math.Log10(v)));
            foreach (var m in new[] { 1, 2, 2.5, 4, 5, 10 }) { long c = (long)(m * p); if (c >= v) return c; }
            return (long)(10 * p);
        }

        private VisualElement WagesPanel(Club club)
        {
            var w = Widget("HIGHEST EARNERS", out var body, 0f); w.style.marginRight = 0;
            var squad = World.PlayersOf(club).ToList();
            var top = squad.OrderByDescending(p => p.Wage).Take(5).ToList();
            if (top.Count == 0) body.Add(Line("No players.", "muted"));
            else
            {
                foreach (var p in top)
                {
                    var l = Line($"{p.Name} — {Money.Format(p.Wage)} p/a"); l.AddToClassList("link"); var pp = p;
                    l.RegisterCallback<ClickEvent>(_ => OpenPlayer(pp)); PlayerMenu.Attach(l, pp); body.Add(l);
                }
            }
            return w;
        }

        private VisualElement LoanSummaryPanel(Club club)
        {
            var w = Widget("LOAN", out var body, 0f); w.style.marginRight = 0;
            var c = GameConfig.Current;
            if (club.Loan > 0)
            {
                body.Add(Line($"Outstanding: {Money.Format(club.Loan)}{(club.Loans.Count > 1 ? $" on {club.Loans.Count} loans" : "")}", "hdr-strong"));
                body.Add(Line($"Next payment {Money.Format(club.LoanNextPayment())} on {NextCharge().ToString("d MMMM yyyy", Ui)} (instalment {Money.Format(club.LoanInstalmentDue())} + interest {Money.Format(club.LoanInterestDue())})  ·  {club.LoanMonthsLeft()} months left", "muted"));
            }
            else body.Add(Line("No loan.", "hdr-strong"));
            body.Add(Line($"Limit {Money.Format(Session.LoanLimit())} ({c.LoanMaxPct:0}% of the starting budget)  ·  available {Money.Format(Session.LoanRemaining(Boot.LocalSeat))}", "muted"));
            var go = new Button(() => UIShell.Instance.ShowPage("finances", "Debt and Loans")) { text = "DEBT AND LOANS  ▶" }; go.AddToClassList("tool-btn"); go.style.marginTop = 10; go.style.alignSelf = Align.FlexStart; body.Add(go);
            return w;
        }

        private DateTime NextCharge()
        {
            var t = World.Calendar.Today;
            var first = new DateTime(t.Year, t.Month, 1).AddMonths(1);
            return first;
        }

        // ---------- DEBT AND LOANS ----------
        private VisualElement LoanInfoPanel(Club club)
        {
            var w = Widget("HOW LOANS WORK", out var body, 0f);
            var c = GameConfig.Current;
            body.Add(Line($"You can borrow at any time, up to {Money.Format(Session.LoanLimit())} in total ({c.LoanMaxPct:0}% of the starting budget), over {GameSession.LoanTermsText()}. The money goes into your overall balance and raises your transfer budget by the same amount."));
            body.Add(Line($"On the 1st of every month each loan takes its instalment (amount ÷ term) plus {c.LoanInterestMonthlyPct:0.##}% interest on what is still outstanding from your overall balance — one Loan Repayments and Interest line in your expenditure. Pay off the rest whenever you like: no penalty, and an early payment shortens the loan rather than the instalment.", "muted"));
            body.Add(Line("Before an auction the same loan question is asked on the auction page; both use this limit.", "muted"));
            return w;
        }

        /// <summary>YOUR LOANS: her kredi bir satır — alınış, tutar, vade, aylık taksit, kalan anapara, kalan ay, sonraki ödeme (taksit + faiz) ve PAY OFF (kalan anaparayı kasadan öder; kasa yetmiyorsa kapalı).</summary>
        private VisualElement LoansTable(Club club)
        {
            var w = Widget("YOUR LOANS", out var body, 0f);
            if (club.Loans.Count == 0) { body.Add(Line("No loans.", "muted")); return w; }
            var cols = new (string head, int width, bool right)[] { ("TAKEN", 110, false), ("AMOUNT", 90, true), ("TERM", 70, true), ("INSTALMENT", 100, true), ("OUTSTANDING", 110, true), ("LEFT", 70, true), ("NEXT PAYMENT", 110, true) };
            VisualElement RowOf(Func<int, string> text, bool head)
            {
                var r = new VisualElement(); r.AddToClassList("row"); r.style.alignItems = Align.Center; r.style.minHeight = head ? 20 : 26;
                for (int i = 0; i < cols.Length; i++)
                {
                    var l = new Label(text(i)); l.AddToClassList("wline"); l.AddToClassList(head ? "tiny-title" : "hdr-strong"); if (head) { l.style.marginTop = 0; l.style.marginBottom = 0; }
                    l.style.width = cols[i].width; l.style.flexShrink = 0; l.style.unityTextAlign = cols[i].right ? UnityEngine.TextAnchor.MiddleRight : UnityEngine.TextAnchor.MiddleLeft; l.style.marginRight = 8;
                    r.Add(l);
                }
                return r;
            }
            body.Add(RowOf(i => cols[i].head, true));
            foreach (var l in club.Loans.OrderBy(x => x.Taken).ThenBy(x => x.Id))
            {
                var ln = l;
                var r = RowOf(i => i switch
                {
                    0 => ln.Taken.ToString("d MMM yyyy", Ui), 1 => Money.Format(ln.Amount), 2 => $"{ln.TermMonths} mo", 3 => Money.Format(ln.Instalment), 4 => Money.Format(ln.Outstanding),
                    5 => $"{ln.MonthsLeft} mo", _ => Money.Format(ln.InstalmentDue + ln.InterestDue),
                }, false);
                var pay = new Button(() => PayOff(ln)) { text = $"PAY OFF  {Money.Format(ln.Outstanding)}" }; pay.AddToClassList("tool-btn"); pay.style.marginLeft = 6; pay.SetEnabled(club.Balance >= ln.Outstanding);
                pay.tooltip = club.Balance >= ln.Outstanding ? "Repay the whole outstanding amount of this loan now" : $"Not enough money in the overall balance ({Money.Format(club.Balance)})";
                r.Add(pay);
                body.Add(r);
            }
            body.Add(Line($"Total outstanding {Money.Format(club.Loan)}  ·  next payment {Money.Format(club.LoanNextPayment())} on {NextCharge().ToString("d MMMM", Ui)} (instalments {Money.Format(club.LoanInstalmentDue())} + interest {Money.Format(club.LoanInterestDue())})", "muted"));
            return w;
        }

        private VisualElement LoanPanel(Club club)
        {
            var c = GameConfig.Current;
            var w = Widget("DEBT AND LOANS", out var body, 0f); w.style.width = 380; w.style.flexShrink = 0;
            long limit = Session.LoanLimit(), remaining = Session.LoanRemaining(Boot.LocalSeat);
            if (_term <= 0 || Array.IndexOf(GameSession.LoanTerms(), _term) < 0) _term = GameSession.DefaultLoanTerm();
            body.Add(Line($"Transfer budget: {Money.Format(club.TransferBudget)}  ·  overall balance: {Signed(club.Balance)}", "hdr-strong"));
            body.Add(Line($"Outstanding loans: {Money.Format(club.Loan)}{(club.Loan > 0 ? $"  ·  next payment {Money.Format(club.LoanNextPayment())} on {NextCharge().ToString("d MMM", Ui)}" : "")}", "hdr-strong"));
            body.Add(Line($"Limit {Money.Format(limit)}  ·  available {Money.Format(remaining)}", "muted"));

            // --- Al: tutar + vade
            body.Add(Line("TAKE A LOAN", "tiny-title"));
            if (remaining <= 0) body.Add(Line("You have used your full loan limit.", "muted"));
            else
            {
                Label err = null;
                string Info(long v) { long inst = Math.Max(1, v / _term), intr = (long)Math.Round(v * c.LoanInterestMonthlyPct / 100.0); return $"{Money.Format(inst + intr)} a month over {_term} months (instalment {Money.Format(inst)} + interest {Money.Format(intr)} at first)"; }
                var (row, setValue, e0) = AmountRow(_take, v => _take = v, remaining, Info, $"At most {Money.Format(remaining)}"); err = e0;
                body.Add(row);
                body.Add(QuickRow(remaining, v => setValue(MoneyText(v))));
                var terms = new VisualElement(); terms.AddToClassList("row"); terms.style.marginTop = 6; var termBtns = new List<Button>(); int ti = 0;
                foreach (var t in GameSession.LoanTerms())
                {
                    int term = t;
                    var b = new Button() { text = $"{term} MONTHS" }; b.AddToClassList("tool-btn"); b.EnableInClassList("active", term == _term); b.style.flexGrow = 1; b.style.flexBasis = 0; b.style.marginLeft = ti++ == 0 ? 0 : 6;
                    b.clicked += () => { _term = term; foreach (var tb in termBtns) tb.EnableInClassList("active", tb == b); setValue(_take); };   // bilgi satırı yeni vadeyle yenilenir
                    termBtns.Add(b); terms.Add(b);
                }
                body.Add(terms);
                body.Add(err);
                var take = new Button(() => Do(LoanOp.Take, _take)) { text = "TAKE THE LOAN  ▶" }; take.AddToClassList("setup-btn"); take.style.marginTop = 8; body.Add(take);
            }

            // --- Öde: kalan anaparadan istenen kadar, en eski krediden başlayarak (tek krediyi kapatmak için tablodaki PAY OFF)
            body.Add(Line("REPAY", "tiny-title"));
            if (club.Loan <= 0) body.Add(Line("Nothing to repay.", "muted"));
            else
            {
                long max = Math.Max(0, Math.Min(club.Loan, club.Balance));   // geri ödeme kasadan (sınır değişmez)
                var (row, setValue, err) = AmountRow(_repay, v => _repay = v, max, v => $"{Money.Format(club.Loan - v)} outstanding after; oldest loan first",
                    max <= 0 ? "Not enough money in the overall balance" : $"At most {Money.Format(max)} ({(max < club.Loan ? "what the overall balance allows" : "all loans")})");
                body.Add(row);
                if (max > 0) body.Add(QuickRow(max, v => setValue(MoneyText(v)), max >= club.Loan ? "ALL" : "MAX"));
                body.Add(err);
                var repay = new Button(() => Do(LoanOp.Repay, _repay)) { text = "REPAY  ▶" }; repay.AddToClassList("setup-btn"); repay.style.marginTop = 8; repay.SetEnabled(max > 0); body.Add(repay);
            }
            return w;
        }

        /// <summary>"Amount €" + kutu; kutu değişince alttaki satır ya sınır uyarısı (kırmızı) ya da bilgi (sarı) gösterir. setValue: kısayol düğmeleri kutuyu doldurur.</summary>
        private (VisualElement row, Action<string> setValue, Label err) AmountRow(string value, Action<string> set, long max, Func<long, string> info, string tooMuch)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center; row.style.marginTop = 4;
            row.Add(new Label("Amount €") { pickingMode = PickingMode.Ignore });
            var field = new TextField { value = value, tooltip = "e.g. 25 or 25M (no suffix = millions)" }; field.AddToClassList("draft-search"); field.AddToClassList("range"); field.style.flexGrow = 1; field.style.flexShrink = 1; field.style.width = StyleKeyword.Auto;
            row.Add(field);
            var err = Line("", "muted"); err.style.whiteSpace = WhiteSpace.Normal; err.style.minHeight = 16;
            void Refresh(string text)
            {
                long v = ParseMoney(text);
                bool over = v > max;
                err.text = over ? tooMuch : v > 0 ? info(v) : "";
                err.style.color = over ? AttrLow : AttrMid;
                field.EnableInClassList("invalid", over);
            }
            field.RegisterValueChangedCallback(e => { set(e.newValue); Refresh(e.newValue); });
            Refresh(value);
            return (row, text => { set(text); field.SetValueWithoutNotify(text); Refresh(text); }, err);
        }

        /// <summary>Kısayollar: %25 · %50 · MAX (üç eşit düğme).</summary>
        private static VisualElement QuickRow(long max, Action<long> pick, string maxLabel = "MAX")
        {
            var quick = new VisualElement(); quick.AddToClassList("row"); quick.style.marginTop = 6;
            int qi = 0;
            foreach (var q in new[] { 0.25, 0.5, 1.0 })
            {
                long v = Money.RoundStep((long)Math.Round(max * q)); if (v <= 0) continue;
                var b = new Button(() => pick(v)) { text = q >= 1 ? $"{maxLabel}  {Money.Format(v)}" : Money.Format(v) };
                b.AddToClassList("tool-btn"); b.style.flexGrow = 1; b.style.flexBasis = 0; b.style.marginLeft = qi++ == 0 ? 0 : 6; quick.Add(b);
            }
            return quick;
        }

        private void Do(LoanOp op, string text)
        {
            long v = Money.RoundStep(ParseMoney(text));
            if (v <= 0) { UIShell.Instance.Toast("Enter an amount"); return; }
            var r = Boot.Send(new LoanCommand { Op = op, Amount = v, Term = _term });
            UIShell.Instance.Toast(r.Message);
            if (r.Ok) { if (op == LoanOp.Take) _take = ""; else _repay = ""; }
            UIShell.Instance.Rebuild();
        }

        /// <summary>Tablodaki PAY OFF: o kredinin kalan anaparasının tamamı (LoanId ile; yuvarlama yok).</summary>
        private void PayOff(ClubLoan l)
        {
            var r = Boot.Send(new LoanCommand { Op = LoanOp.Repay, Amount = l.Outstanding, LoanId = l.Id });
            UIShell.Instance.Toast(r.Message);
            UIShell.Instance.Rebuild();
        }
    }
}
