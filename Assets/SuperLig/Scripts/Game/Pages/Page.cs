using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using UnityEngine.UIElements;
using Position = SuperLig.Core.Model.Position;   // UIElements.Position ile çakışmayı önler

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Sol menüdeki bir sayfa. Alt sekmeleri varsa Tabs döner (yoksa şerit gizlenir — Home/Inbox/Competitions).
    /// Sayfalar dünyayı okur; değiştirmek için GameBootstrap.Send(komut) kullanır.
    /// </summary>
    public abstract class Page
    {
        public abstract string Id { get; }
        public abstract string Title { get; }
        public abstract string Icon { get; }
        public virtual IReadOnlyList<string> Tabs => null;

        protected GameBootstrap Boot => GameBootstrap.Instance;
        protected World World => Boot.World;
        protected GameSession Session => Boot.Session;
        protected Club MyClub => Boot.MyClub;
        /// <summary>Tarih biçimleri için (oyun dili İngilizce).</summary>
        protected static CultureInfo Ui => UIShell.UiCulture;

        /// <summary>Sekme için içerik üret (sekme yoksa tab = null).</summary>
        public abstract VisualElement Build(string tab);
        /// <summary>Sayfaya girilince (menü, geri, sekme) — Build'den önce; yeniden çizimde (Rebuild) çağrılmaz. Sayfa durumu sıfırlamak için (Tactics: geri alma yığını).</summary>
        public virtual void OnShow() { }

        // --- Yardımcılar ---
        protected static VisualElement Panel(string title, out VisualElement body)
        {
            var p = new VisualElement(); p.AddToClassList("panel");
            if (title != null) { var t = new Label(title); t.AddToClassList("panel-title"); p.Add(t); }
            body = new VisualElement(); p.Add(body);
            return p;
        }

        protected static Label Muted(string text) { var l = new Label(text); l.AddToClassList("muted"); return l; }

        protected static VisualElement Placeholder(string text)
        {
            var v = new VisualElement(); v.AddToClassList("placeholder"); v.AddToClassList("page");
            v.Add(new Label(text));
            return v;
        }

        /// <summary>Mevki rengi sınıfı: ana mevkinin sahadaki doğal hattı (Lineup.NaturalGroup) — kanat RW/LW orta saha hattı (mor), ST forvet (yeşil); yedek rozeti ilk 11 rozetiyle aynı renk.</summary>
        protected static string PosClass(Position p) => Lineup.NaturalGroup(p) switch
        {
            PositionGroup.Goalkeeper => "gk", PositionGroup.Defender => "def", PositionGroup.Midfielder => "mid", _ => "fwd"
        };

        /// <summary>Nitelik rengi sınıfı (kaba): 15+ yeşil, 10–14 sarı, altı kırmızı. Moral/durum metinleri için.</summary>
        protected static string AttrClass(int fm) => fm >= 15 ? "attr-hi" : fm >= 10 ? "attr-mid" : "attr-lo";

        /// <summary>
        /// Nitelik rengi — üç sabit sınıf (geçiş yok): 16–20 parlak yeşil, 10–15 sarı, 1–9 kırmızı.
        /// Değer çubuğu bu renkle boyanır (çubuk %28 saydam); SAYILAR aynı sınıfların parlak tonundadır (AttrNumColor).
        /// </summary>
        public static readonly UnityEngine.Color AttrHigh = new UnityEngine.Color(0.43f, 0.87f, 0.43f);   // #6EDE6E parlak yeşil
        public static readonly UnityEngine.Color AttrMid  = new UnityEngine.Color(0.992f, 0.839f, 0.451f);   // #FDD673 (karar 2026-09-21, Tulga'nın seçtiği ton; önce #EFF33B → #E7A31E → #E0C060 → #FBBB1A denendi)
        public static readonly UnityEngine.Color AttrLow  = new UnityEngine.Color(0.86f, 0.27f, 0.20f);
        /// <summary>Vurgu rengi (USS --accent #FFB24A): grup ayırıcı çizgiler, vurgulu başlıklar.</summary>
        public static readonly UnityEngine.Color Accent = new UnityEngine.Color(1f, 0.698f, 0.29f);   // #DC4533 kırmızıya yakın (sarıyla kontrast)
        protected static UnityEngine.Color AttrColor(int fm) => fm >= 16 ? AttrHigh : fm >= 10 ? AttrMid : AttrLow;
        /// <summary>Nitelik SAYISININ rengi (karar: FM27'deki gibi parlak — yalnız sayılar; değer çubukları AttrColor'ın tonunda kalır): 16–20 parlak yeşil, 10–15 parlak sarı,
        /// 1–9 kırmızı (AttrLow). Oyuncu sayfası, karşılaştırma, duran top listeleri ve gelişim penceresindeki nitelik sayıları bunu kullanır.</summary>
        public static readonly UnityEngine.Color AttrNumHigh = new UnityEngine.Color(0.298f, 0.902f, 0.235f);   // #4CE63C
        public static readonly UnityEngine.Color AttrNumMid = new UnityEngine.Color(1f, 0.78f, 0.10f);   // #FFC71A
        public static UnityEngine.Color AttrNumColor(int fm) => fm >= 16 ? AttrNumHigh : fm >= 10 ? AttrNumMid : AttrLow;

        /// <summary>
        /// 5 yıldız kutusu (yarım yıldız = yarım dolu kutu). CA sarı, PA mavi; PA'da belirsizlik: alt sınıra kadar mavi,
        /// alt–üst arası beyaz (bilinmeyen kısım). SetStars ile değer güncellenir.
        /// </summary>
        /// <summary>Yıldız şekli (Resources/Stars/star.png, beyaz; renk USS tint ile). Yoksa kare kutuya düşer.</summary>
        private static UnityEngine.Texture2D _starTex; private static bool _starTried;
        private static UnityEngine.Texture2D StarTex { get { if (!_starTried) { _starTried = true; _starTex = UnityEngine.Resources.Load<UnityEngine.Texture2D>("Stars/star"); } return _starTex; } }

        /// <summary>Düz yıldız kutusu (kesin değer; sayfa dışı yardımcılar için — personel tabloları).</summary>
        public static VisualElement StarsOf(double stars, int size = 11) => MakeStars(stars, false, size);

        protected static VisualElement MakeStars(double value, bool potential, int size = 11, double high = -1, int exactPx = 0)
        {
            var box = new VisualElement(); box.AddToClassList("stars");
            var tex = StarTex;
            if (exactPx > 0) size = exactPx;   // piksel olarak tam boy (dar yerler: Best XI mini sahası)
            else if (tex != null) size = (int)System.Math.Round(size * 1.45);   // yıldız şekli kareden büyük, aralık dar (USS .star.shape)
            for (int k = 0; k < 5; k++)
            {
                var s = new VisualElement(); s.AddToClassList("star"); if (potential) s.AddToClassList("pa"); if (tex != null) s.AddToClassList("shape");
                s.style.width = size; s.style.height = size;
                if (tex != null) s.style.backgroundImage = new StyleBackground(tex);       // boş yıldız (gri tint, USS)
                var u = new VisualElement(); u.AddToClassList("star-unk"); s.Add(u);     // [0] belirsiz (beyaz)
                var f = new VisualElement(); f.AddToClassList("star-fill"); s.Add(f);    // [1] kesin (sarı/mavi)
                if (tex != null)
                {
                    // Katmanın içinde tam boy yıldız görseli; katman genişliği (%) kırpar → yarım yıldız
                    foreach (var layer in new[] { u, f })
                    {
                        var img = new VisualElement(); img.AddToClassList("star-img");
                        img.style.width = size; img.style.height = size; img.style.backgroundImage = new StyleBackground(tex);
                        layer.Add(img);
                    }
                }
                box.Add(s);
            }
            SetStars(box, value, high);
            return box;
        }

        /// <summary>value = kesin (alt) sınır; high ≥ value verilirse arası beyaz çizilir. Beyaz katman yalnız belirsiz dilimi (value … high) kaplar, renkli katmanın altına girmez:
        /// soluk çizilen satırda (opacity — Transfer Centre'ın kapanmış satırı) katmanlar ayrı ayrı saydamlaşır, alttaki beyaz sarıya karışıp yıldızı bej gösterir. Katman sola kaydığı için
        /// içindeki tam boy yıldız görseli aynı kadar geri çekilir (şekil yerinde kalır).</summary>
        protected static void SetStars(VisualElement box, double value, double high = -1)
        {
            if (high < value) high = value;
            for (int k = 0; k < 5; k++)
            {
                float lo = (float)System.Math.Max(0.0, System.Math.Min(1.0, value - k)) * 100f;
                float hi = (float)System.Math.Max(0.0, System.Math.Min(1.0, high - k)) * 100f;
                var star = box[k]; var unk = star[0];
                unk.style.left = Length.Percent(lo); unk.style.width = Length.Percent(System.Math.Max(0f, hi - lo));
                if (unk.childCount > 0) unk[0].style.left = -(lo / 100f) * star.style.width.value.value;   // yıldız görseli katmanla kaymasın
                star[1].style.width = Length.Percent(lo);
            }
            box.tooltip = high > value ? $"{value:0.0} – {high:0.0} stars (uncertain)" : value.ToString("0.0") + " stars";
        }

        /// <summary>Oyuncu sayfasını açar (herhangi bir listeden tıklamayla).</summary>
        protected static void OpenPlayer(Player p) { if (p != null) UIShell.Instance.Open(new PlayerPage(p)); }

        /// <summary>İlgi satırının değeri: oyuncunun kulübüme gelmeye isteği (Sim.ClubAppeal.Interest — Keen to join yeşil · Open to a move sarı · Reluctant turuncu · Not interested kırmızı;
        /// ilk sezonun süperstarı Not interested). Olasılığın bandıdır, kesin yanıt değil: yanıtı kulüple anlaşınca (serbest oyuncuda teklifte) oyuncu verir.
        /// Kulübüm yoksa, oyuncu benimse ya da draft sürüyorsa null.</summary>
        protected static Label InterestLabel(World world, Club my, Player p, string prefix = null)
        {
            if (world == null || my == null || p == null || p.ClubId == my.Id || world.Draft != null && world.Draft.Active && !world.Draft.Resolved) return null;
            int band = SuperLig.Core.WorldGen.DraftGenerator.StarLocked(world, p) ? 3 : ClubAppeal.Interest(world, p, my);
            var l = new Label((prefix ?? "") + ClubAppeal.InterestText(band)); l.AddToClassList("wline");
            l.style.color = band == 0 ? AttrHigh : band == 1 ? AttrMid : band == 2 ? InterestLow : AttrLow;
            return l;
        }
        private static readonly UnityEngine.Color InterestLow = new UnityEngine.Color(0.94f, 0.56f, 0.2f);   // Reluctant: turuncu

        // --- Widget yerleşimi (Home, Player…): FM tarzı başlıklı kutular, satırlar halinde ---
        /// <summary>Widget satırı; sondakinin sağ boşluğu sıfırlanır (USS'de :last-child yok).</summary>
        protected static VisualElement Row(params VisualElement[] items)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("wrow");
            foreach (var it in items) row.Add(it);
            if (items.Length > 0) items[items.Length - 1].style.marginRight = 0;
            return row;
        }

        /// <summary>Dikey yığın (bir sütunda iki widget). Alt öğeler arası boşluk wrow ile aynı.</summary>
        protected static VisualElement Stack(float grow, params VisualElement[] items)
        {
            var col = new VisualElement(); col.AddToClassList("wcol");
            if (grow > 0) { col.style.flexGrow = grow; col.style.flexBasis = 0; }
            foreach (var it in items) { it.style.marginRight = 0; col.Add(it); }
            if (items.Length > 0) items[items.Length - 1].style.marginBottom = 0;
            return col;
        }

        /// <summary>Başlıklı widget kutusu. grow ≤ 0 → sabit genişlik (çağıran ayarlar).</summary>
        protected static VisualElement Widget(string title, out VisualElement body, float grow)
        {
            var w = new VisualElement(); w.AddToClassList("widget");
            if (grow > 0) { w.style.flexGrow = grow; w.style.flexBasis = 0; }
            if (title != null)
            {
                var head = new VisualElement(); head.AddToClassList("widget-head");
                var icon = new VisualElement(); icon.AddToClassList("widget-icon"); head.Add(icon);
                var t = new Label(title); t.AddToClassList("widget-title"); head.Add(t);
                w.Add(head);
            }
            body = new VisualElement(); body.AddToClassList("widget-body"); w.Add(body);
            return w;
        }

        /// <summary>Yarışma bandı (Schedule'ın başlık kartı): yarışmanın renginde şerit — Premier League / Championship açık zemin lacivert yazı, Şampiyonlar Ligi mavi, Avrupa Ligi turuncu, FA Cup yeşil,
        /// Carabao Cup zeytin yeşili, Community Shield altın —
        /// ad + "›" (tıklayınca turnuva sayfası), sağda RULES. Schedule sütunlarının başında ve kura / tur mesajlarının üstünde (Inbox, MatchKey "comp:&lt;kind&gt;").
        /// season > 0: biten bir sezonun bandı (Competitions › Past Seasons) — tıklayınca turnuva sayfası o sezonla açılır, RULES yok.
        /// Yarışmanın logosu adın solunda (CompLogos; Championship'te yok): big — Competitions sayfasının sütun başı, 90 px'lik bant ve yazılı tam logo; değilse 54 px'lik bant ve yazısız ikon.
        /// Logo zemine göre: Premier League'in açık bandında kendi renginde, öbür bantlarda (mavi, turuncu, yeşil) beyaz.</summary>
        public static VisualElement CompetitionBanner(CompetitionKind kind, string title = null, int season = 0, bool big = false)
        {
            var world = GameBootstrap.Instance?.World;
            string color = kind == CompetitionKind.ChampionsLeague ? "ucl" : kind == CompetitionKind.EuropaLeague ? "uel" : kind == CompetitionKind.FaCup ? "fac" : kind == CompetitionKind.LeagueCup ? "lc" : kind == CompetitionKind.CommunityShield ? "cs" : kind == CompetitionKind.Championship ? "efl" : "pl";
            title ??= GameSession.CompetitionLabel(kind).ToUpperInvariant();
            var card = new VisualElement(); card.AddToClassList("comp-card"); card.AddToClassList(color); if (big) card.AddToClassList("big");
            card.tooltip = "Open the competition page — table, fixtures by matchday, stages, player stats";
            bool white = color != "pl" && color != "efl";   // açık zeminde logonun kendi rengi
            var logo = big ? CompLogos.Full(kind, 70, white) : CompLogos.Icon(kind, 32, white);
            if (logo != null) { logo.AddToClassList("comp-card-logo"); card.Add(logo); }
            var t = new Label(title + "  ›") { pickingMode = PickingMode.Ignore }; t.AddToClassList("comp-card-title"); card.Add(t);
            card.RegisterCallback<ClickEvent>(e => { if (!(e.target is Button)) UIShell.Instance.Open(new CompetitionPage(kind, season)); });
            if (season > 0) return card;
            var rules = new Button(() => CompetitionRules.Show(kind, world)) { text = "RULES", tooltip = "Format, qualification and what the winner gets" }; rules.AddToClassList("comp-card-btn"); card.Add(rules);
            return card;
        }

        protected static Label Line(string text, string cls = null)
        {
            var l = new Label(text); l.AddToClassList("wline");
            if (cls != null) l.AddToClassList(cls);
            return l;
        }

        /// <summary>Veri gelene kadar yer tutucu widget: ilk satır kalın, boş satır = boşluk, gerisi soluk.</summary>
        // ---------- Görseller: bütçe çubuğu ve mevki kutuları ----------
        /// <summary>Transfer bütçesi çubuğu: bonservis (turuncu) + maaş (mavi) + kalan (yeşil); aşımda kırmızı. Altında üç rakam kutusu.</summary>
        protected static VisualElement BudgetBar(long fees, long wages, long budget) => BudgetBar(fees, wages, budget, 0, 0, 0);

        /// <summary>Draft bütçe çubuğu (Draft, Auction, Negotiation, Signing sayfaları): draft'ta imzalananlar çubuğun başında SOLUK dilim (bonservisi kasadan düşmüş, ilk yıl maaşı ayrılmış),
        /// ardından listedekiler; taban = transfer bütçesi + imzalananların bonservisi. FEES / WAGES kutuları yalnız LİSTEDEKİLERİ gösterir (imzalananlar ayrı satırda: ödenen bonservis, ayrılan maaş); LEFT = harcanabilir − liste —
        /// adım geçişinde (ön seçimler imzalanınca) LEFT artmaz, maliyetler sıfırlanmaz. Altında hesap satırı: harcanabilir = bütçe − ödenen bonservis − ayrılan maaş.</summary>
        protected VisualElement DraftBudgetBar(int seat, long fees, long wages, string listLabel = "This list")
        {
            var club = World.GetHumanClub(seat); var (n, sf, sw) = Session.DraftSigned(seat);
            return BudgetBar(fees, wages, (club?.TransferBudget ?? 0) + sf, n, sf, sw, listLabel);
        }

        /// <summary>Hesap dökümü satırı: solda etiket, sağda tutar (paragraf yerine — okunaklı, karar). indent: alt kalem.</summary>
        private static VisualElement KvRow(string label, string value, bool strong = false, UnityEngine.Color? color = null, bool indent = false)
        {
            var r = new VisualElement(); r.AddToClassList("row"); r.style.justifyContent = Justify.SpaceBetween; r.style.marginTop = 1;
            var a = new Label(label); a.AddToClassList(strong ? "hdr-strong" : "muted"); if (indent) a.style.paddingLeft = 12;
            var b = new Label(value); b.AddToClassList(strong ? "hdr-strong" : "muted"); b.style.unityTextAlign = UnityEngine.TextAnchor.MiddleRight;
            if (color.HasValue) { a.style.color = color.Value; b.style.color = color.Value; }
            r.Add(a); r.Add(b); return r;
        }

        protected static VisualElement BudgetBar(long fees, long wages, long budget, int signedCount, long signedFees, long signedWages, string listLabel = "This list")
        {
            var box = new VisualElement(); box.style.marginTop = 8;
            long used = signedFees + signedWages + fees + wages; bool over = used > budget; long scale = System.Math.Max(1, System.Math.Max(budget, used));
            var bar = new VisualElement(); bar.AddToClassList("budget-bar"); bar.style.marginTop = 0; bar.style.height = 14;
            VisualElement Seg(string cls, long v) { var sg = new VisualElement(); sg.AddToClassList("budget-seg"); sg.AddToClassList(cls); sg.style.width = Length.Percent(UnityEngine.Mathf.Max(0f, 100f * v / scale)); bar.Add(sg); return sg; }
            if (signedFees + signedWages > 0) { Seg("fees", signedFees).AddToClassList("signed"); Seg("wages", signedWages).AddToClassList("signed"); }
            Seg("fees", fees); Seg("wages", wages);
            if (over) Seg("over", 0); else Seg("reserve", budget - used);
            if (over) { var ov = new VisualElement(); ov.AddToClassList("budget-seg"); ov.AddToClassList("over"); ov.style.width = Length.Percent(100f * (used - budget) / scale); bar.Add(ov); }
            box.Add(bar);
            var row = new VisualElement(); row.AddToClassList("row"); row.style.marginTop = 6; row.style.justifyContent = Justify.SpaceBetween;
            row.Add(Stat("FEES", Money.Format(fees), "fees"));
            row.Add(Stat("WAGES P/A", Money.Format(wages), "wages"));
            row.Add(Stat(over ? "OVER BY" : "LEFT", Money.Format(System.Math.Abs(budget - used)), over ? "over" : "reserve"));
            row[row.childCount - 1].style.marginRight = 0;
            box.Add(row);
            if (signedCount > 0)
            {
                // İmzalananlar ayrı: bonservis kasadan çıktı, ilk yıl maaşı ayrıldı; harcanabilir = bütçe − ikisi. Kutular yalnız listeyi gösterir — "seçili oyuncular o kadar etmiyor" karışıklığı olmasın
                long spendable = budget - signedFees - signedWages;
                // Hesap dökümü alt alta (paragraf değil — karar): bütçe → imzalananlar (soluk dilim) → harcanabilir → liste → kalan
                long after = spendable - fees - wages;
                var list = new VisualElement(); list.style.marginTop = 6; box.Add(list);
                list.Add(KvRow("Transfer budget", Money.Format(budget)));
                list.Add(KvRow($"Signed so far ({signedCount}, faded)", ""));
                list.Add(KvRow("fees paid", "−" + Money.Format(signedFees), indent: true));
                list.Add(KvRow("first-year wages reserved", "−" + Money.Format(signedWages), indent: true));
                list.Add(KvRow("Left to spend", Money.Format(spendable), strong: true));
                list.Add(KvRow(listLabel, "−" + Money.Format(fees + wages)));
                list.Add(KvRow(after < 0 ? "Over by" : "Left after that", Money.Format(System.Math.Abs(after)), strong: true, color: after < 0 ? AttrLow : AttrHigh));
            }
            else { var tot = Muted($"{Money.Format(used)} of {Money.Format(budget)} transfer budget is used"); tot.style.marginTop = 2; tot.style.whiteSpace = WhiteSpace.Normal; tot.style.unityTextAlign = UnityEngine.TextAnchor.MiddleLeft; box.Add(tot); }   // sola yaslı (karar)
            return box;
        }

        /// <summary>İKİ BÜTÇENİN KAYDIRICISI (Finans §1; FINANCES › Summary ve draft'ın Staff sayfası — menüdeki Staff sayfasının ADJUST BUDGET düğmesi Summary'ye götürür; görünüm SplitSlider — FM27'nin Budget Adjustment penceresi): solda yıllık personel
        /// bütçesi, sağda transfer bütçesi, aralarında tek kaydırıcı (adım BudgetRules.Step — €1M; ‹ / › düğmeleri). Sağa kaydırdıkça transfer bütçesi artar, personel bütçesi azalır (toplam sabit);
        /// altında kulübün personele ödediği yıllık maaş. SET BUDGETS komutu gönderir (SetBudgetCommand — personel bütçesi; fark transfer bütçesinden düşer ya da ona eklenir).
        /// Aralık GameSession.StaffBudgetRange: alt uç personelin yıllık maaş toplamı, üst uç harcanabilir transfer parası. Sağdaki transfer rakamı draft sürerken harcanabilir paradır (DraftSpendable). Oyuncu draft'ı sürerken kapalıdır
        /// (StaffBudgetBlocked — kaydırıcı soluk, ipucunda neden). <paramref name="done"/>: komuttan sonra çağrılır (yoksa sayfa yeniden kurulur).</summary>
        protected VisualElement BudgetSplit(Club club, Action done = null)
        {
            int seat = Boot.LocalSeat; long step = BudgetRules.Step;
            string blocked = Session.StaffBudgetBlocked(seat);
            // Transfer rakamı: draft sürerken HARCANABİLİR para (GameSession.DraftSpendable — transfer bütçesi − imzalananların ayrılmış ilk yıl maaşları; draft sayfalarındaki "left to spend").
            // Ham Club.TransferBudget draft kapanana kadar ayrılmış maaşları içinde tutar: personel adımında kaydırıcı onu gösterince bütçe olduğundan yüz milyonlarca fazla görünüyordu.
            long staff0 = club.StaffBudget, transfer0 = club.Seat == seat ? Session.DraftSpendable(seat) : club.TransferBudget;
            var (lo, hi) = Session.StaffBudgetRange(seat);
            long draft = staff0;
            long sMin = Math.Min(lo, staff0) / step, sMax = Math.Max(Math.Max(hi, staff0) / step, sMin);
            // Kaydırıcının değeri: en yüksek personel bütçesinden kaç adım aşağıda (0 = sol uç = en yüksek personel bütçesi; sağ uç = en yüksek transfer bütçesi)
            var view = new SplitSlider((int)(sMax - sMin), (int)(sMax - staff0 / step));
            view.SetNote($"The club is currently spending {Money.Format(Session.StaffWagesCommitted(seat))} per year on staff wages.");
            var set = new Button { text = "SET BUDGETS  ▶" }; set.AddToClassList("setup-btn"); set.style.marginLeft = 0; set.style.marginTop = 8; set.style.alignSelf = Align.FlexStart; view.Root.Add(set);
            void Refresh()
            {
                view.TransferValue.text = Money.Format(transfer0 - (draft - staff0));
                view.StaffValue.text = Money.Format(draft) + " p/a";
                set.SetEnabled(blocked == null && draft != staff0);
            }
            view.Slider.RegisterValueChangedCallback(e =>
            {
                long v = (sMax - e.newValue) * step;
                if (v != staff0) v = Math.Max(lo, Math.Min(hi, v));   // yerinden oynadıysa geçerli aralığa
                int back = (int)(sMax - v / step);
                if (back != e.newValue) view.Slider.SetValueWithoutNotify(back);
                draft = v; Refresh();
            });
            set.clicked += () =>
            {
                var r = Boot.Send(new SetBudgetCommand { Staff = draft });
                if (!string.IsNullOrEmpty(r.Message)) UIShell.Instance.Toast(r.Message);
                if (done != null) done(); else UIShell.Instance.Rebuild();
            };
            if (blocked != null) { view.SetEnabled(false); view.Root.tooltip = blocked; }
            Refresh();
            return view.Root;
        }

        protected static VisualElement Stat(string title, string value, string cls)
        {
            var t = new VisualElement(); t.AddToClassList("stat-tile"); t.AddToClassList(cls);
            var v = new Label(value); v.AddToClassList("stat-value"); t.Add(v);
            var l = new Label(title); l.AddToClassList("stat-title"); t.Add(l);
            return t;
        }

        /// <summary>Mevki kutuları: GK / D / M / F — mevki renkleriyle (PKD rozetleriyle aynı), büyük sayı.</summary>
        protected static VisualElement PositionTiles(IEnumerable<Player> players)
        {
            var all = players.Where(p => p != null).ToList(); players = all;
            var row = new VisualElement(); row.AddToClassList("row"); row.style.marginTop = 10; row.style.justifyContent = Justify.SpaceBetween;
            foreach (var (label, grp, cls) in new[] { ("GK", PositionGroup.Goalkeeper, "gk"), ("DEF", PositionGroup.Defender, "def"), ("MID", PositionGroup.Midfielder, "mid"), ("FWD", PositionGroup.Forward, "fwd") })
            {
                var t = new VisualElement(); t.AddToClassList("pos-tile"); t.AddToClassList(cls);
                var list = players.ToList();
                var n = new Label(list.Count(p => p.Position.Group() == grp).ToString()); n.AddToClassList("pos-tile-num"); t.Add(n);
                var l = new Label(label); l.AddToClassList("pos-tile-label"); t.Add(l);
                row.Add(t);
            }
            row[row.childCount - 1].style.marginRight = 0;
            return row;
        }


        /// <summary>Mevki kapsama planı (SquadCoverage): 14 rol dairesi — üstte o rolü oynayabilen (natural + accomplished; competent sayılmaz, ipucunda yedek olarak anılır) sayısı, dairede rol kodu, altında o yerdeki yıldız ortalaması
        /// (yarım yıldıza yuvarlı). Daire rengi o yerdeki yıldız ortalamasına göre (gri kimse yok · kırmızı &lt; 2½ · turuncu 2½ · sarı 3 · yeşil 3½ · koyu yeşil 4+); sağ üstteki rozetin RAKAMI derinliğe göre
        /// (kırmızı 1 · sarı 2 · yeşil 3+, soluk 0). İpucu: ortalama, kademe dağılımı ve ilk adlar (yıldızlarıyla). scale: daire, rozet ve yıldız boyu çarpanı (Squad Planner'daki büyük kutu 1,3; draft 1).</summary>
        protected static VisualElement CoveragePlan(IEnumerable<Player> players, float height = 330, World world = null, Club viewer = null, float scale = 1f)
        {
            int Px(float b) => (int)Math.Round(b * scale);
            var entries = SuperLig.Core.Rating.SquadCoverage.Compute(players, world, viewer);   // world + viewer verilirse tanınmayan oyuncuların yıldızı aralık (beyaz kısım)
            var pitch = new VisualElement { pickingMode = PickingMode.Ignore }; pitch.AddToClassList("cov-pitch"); pitch.style.height = height;
            foreach (var cls in new[] { "mp-form-half", "mp-form-circle", "mp-form-box-top", "mp-form-box-bottom" }) { var l = new VisualElement { pickingMode = PickingMode.Ignore }; l.AddToClassList(cls); pitch.Add(l); }
            float[] rowY = { 9f, 25.5f, 42f, 58.5f, 75f, 91f }; float[] colX = { 18f, 50f, 82f };
            foreach (var e in entries)
            {
                var cell = new VisualElement(); cell.AddToClassList("cov-cell"); if (scale != 1f) cell.style.width = Px(70);
                cell.style.position = UnityEngine.UIElements.Position.Absolute;
                cell.style.left = new Length(colX[e.Role.Col], LengthUnit.Percent); cell.style.top = new Length(rowY[e.Role.Row], LengthUnit.Percent);
                cell.style.translate = new Translate(new Length(-50, LengthUnit.Percent), new Length(-50, LengthUnit.Percent));
                // Daire + sağ üst köşesinde sayı rozeti (sayı dairenin üstünde ayrı satırken 320 px'lik planda alttaki sıranın yıldızlarıyla çakışıyordu)
                var wrap = new VisualElement { pickingMode = PickingMode.Ignore }; wrap.AddToClassList("cov-dotwrap");
                double avg = e.StarsHalf;   // daire rengi: yıldız ortalaması (tanınmayanlarda alt sınır)
                var dot = new Label(e.Role.Code); dot.AddToClassList("cov-dot"); dot.AddToClassList(e.Count == 0 ? "none" : avg >= 4.0 ? "s5" : avg >= 3.5 ? "s4" : avg >= 3.0 ? "s3" : avg >= 2.5 ? "s2" : "s1"); wrap.Add(dot);
                var n = new Label(e.Count.ToString()); n.AddToClassList("cov-count"); n.AddToClassList(e.Count == 0 ? "none" : e.Count == 1 ? "lo" : e.Count == 2 ? "mid" : "hi"); wrap.Add(n);   // rozetin rakamı: derinlik
                if (scale != 1f)
                {
                    // büyük kutu: daire, rozet ve boşluklar USS ölçüsünün scale katı
                    wrap.style.width = wrap.style.height = Px(32); wrap.style.marginTop = Px(4); wrap.style.marginBottom = Px(1);
                    dot.style.width = dot.style.height = Px(32); dot.style.borderTopLeftRadius = dot.style.borderTopRightRadius = dot.style.borderBottomLeftRadius = dot.style.borderBottomRightRadius = Px(16); dot.style.fontSize = Px(9);
                    n.style.top = -Px(7); n.style.right = -Px(11); n.style.minWidth = Px(18); n.style.height = Px(18); n.style.fontSize = Px(11);
                    n.style.borderTopLeftRadius = n.style.borderTopRightRadius = n.style.borderBottomLeftRadius = n.style.borderBottomRightRadius = Px(9);
                }
                cell.Add(wrap);
                if (e.Count == 0) { var none = new Label("—"); none.AddToClassList("cov-pct"); if (scale != 1f) { none.style.fontSize = Px(11); none.style.height = Px(14); } cell.Add(none); }
                else
                {
                    var st = scale == 1f ? MakeStars(e.StarsHalf, false, 9, e.Uncertain ? e.StarsHighHalf : -1) : MakeStars(e.StarsHalf, false, 0, e.Uncertain ? e.StarsHighHalf : -1, Px(14.5f));   // 13 px = 9 × 1,45 (şekilli yıldız); büyük kutuda daireden fazla büyür (1,3 → 19 px)
                    st.AddToClassList("cov-stars"); if (scale != 1f) st.style.height = Px(14.5f); cell.Add(st);
                }
                string Rng(double lo, double hi) => hi > lo + 1e-9 ? $"{lo:0.#}–{hi:0.#}★" : $"{lo:0.#}★";
                string names = string.Join(", ", e.Players.Take(6).Select(x => $"{x.player.Name} {Rng(x.stars, x.starsHigh)} ({(x.rating >= SuperLig.Core.Rating.PositionFit.NaturalMin ? "N" : x.rating >= SuperLig.Core.Rating.PositionFit.AccomplishedMin ? "A" : "C")})")) + (e.Players.Count > 6 ? $" +{e.Players.Count - 6}" : "");
                string backups = e.Backups.Count == 0 ? "" : "\nAlso competent here (not counted): " + string.Join(", ", e.Backups.Take(4).Select(x => $"{x.player.Name} {Rng(x.stars, x.starsHigh)}")) + (e.Backups.Count > 4 ? $" +{e.Backups.Count - 4}" : "");
                cell.tooltip = $"{e.Role.Title}: {e.Count} natural or accomplished here" + (e.Count > 0 ? $" — average {Rng(e.Stars, e.StarsHigh)} at this position ({e.Natural} natural, {e.Accomplished} accomplished)\n{names}" : "") + backups + "\nStars = each player's rating at this position (weights of the position minus familiarity penalty), averaged over natural and accomplished players only; white part = players you do not know in full";
                pitch.Add(cell);
            }
            return pitch;
        }

        /// <summary>Mevki planı görünümü (iki sekme, planın hemen üstünde; bütün sayfalarda ortak ve yeniden kurulunca korunur): "Average" = CoveragePlan (14 rol, sayı + yıldız ortalaması);
        /// "Best XI" = o anki oyunculardan kulübün etkin taktiğinin dizilişine Squad Planner mantığıyla (Rating.BestXi.Solve: yıldız toplamı en büyük atama) seçilen 11.</summary>
        protected static string CoverageMode = "Average";
        /// <summary>Best XI sekmesinde seçili diziliş (null = kulübün etkin taktiğinin dizilişi); bütün sayfalarda ortak, yeniden kurulunca korunur.</summary>
        protected static string CoverageFormation;
        protected static readonly string[] CoverageModes = { "Average", "Best XI" };

        /// <summary>Kutu başlığı (widget başlığı gibi: sarı daire + sarı başlık; title null = başlık yok — widget'ın kendi başlığı var), altında iki sekme (solda Average, sağda Best XI; açılır liste değil),
        /// altında plan; sekme değişince yalnız plan yeniden kurulur (sayfa değil — draft'ta liste kayması olmasın). scale: plan içeriğinin boy çarpanı (Squad Planner 1,3 — kutu 480 × 575 px; draft 1).
        /// Küçük kutuda (scale 1) sekmelerin sağında büyüt düğmesi: aynı plan Squad Planner ölçüsünde pencerede (CoverageWindow).</summary>
        protected static VisualElement CoverageBox(string title, Func<IEnumerable<Player>> players, float height, World world, Club viewer, Club club, float scale = 1f)
        {
            var box = new VisualElement();
            if (title != null)
            {
                var head = new VisualElement(); head.AddToClassList("widget-head"); head.style.marginTop = 10; head.style.marginBottom = 2;
                var icon = new VisualElement(); icon.AddToClassList("widget-icon"); head.Add(icon);
                var t = new Label(title); t.AddToClassList("widget-title"); head.Add(t);
                box.Add(head);
            }
            var tabs = new VisualElement(); tabs.AddToClassList("cov-tabs"); box.Add(tabs);
            var host = new VisualElement(); box.Add(host);
            var btns = new List<Button>();
            void Fill()
            {
                for (int k = 0; k < btns.Count; k++) btns[k].EnableInClassList("active", CoverageModes[k] == CoverageMode);
                host.Clear(); host.Add(CoverageMode == "Best XI" ? BestXiPlan(players(), height, world, viewer, club, Fill, scale) : CoveragePlan(players(), height, world, viewer, scale));
            }
            if (!CoverageModes.Contains(CoverageMode)) CoverageMode = CoverageModes[0];
            foreach (var m in CoverageModes)
            {
                string mode = m;
                var b = new Button(() => { if (CoverageMode == mode) return; CoverageMode = mode; Fill(); }) { text = mode.ToUpperInvariant(),
                    tooltip = mode == "Best XI" ? "The strongest eleven these players can field in your tactic's formation (Squad Planner logic)" : "How many players can play each position and their average stars there" };
                b.AddToClassList("cov-tab"); tabs.Add(b); btns.Add(b);
            }
            if (scale == 1f)
            {   // büyüt: aynı plan büyük pencerede (Squad Planner ölçüsü) — küçük kutularda (draft, imza); kapanınca bu kutu seçilen sekme ve dizilişle yeniden çizilir
                var zoom = new Button(() => CoverageWindow(title ?? "POSITION COVERAGE", players, world, viewer, club, Fill)) { tooltip = "Enlarge" };
                zoom.AddToClassList("cov-zoom");
                var ic = new VisualElement { pickingMode = PickingMode.Ignore }; ic.AddToClassList("cov-zoom-icon"); ic.generateVisualContent += ZoomIcon; zoom.Add(ic);
                zoom.RegisterCallback<PointerEnterEvent>(_ => ic.MarkDirtyRepaint()); zoom.RegisterCallback<PointerLeaveEvent>(_ => ic.MarkDirtyRepaint());   // ikon rengi düğmenin rengini izler
                tabs.Add(zoom);
            }
            Fill();
            return box;
        }

        /// <summary>Büyüt düğmesinin ikonu: dört köşe (Painter2D; renk düğmenin yazı rengi).</summary>
        private static void ZoomIcon(MeshGenerationContext mgc)
        {
            var ve = mgc.visualElement; var r = ve.contentRect; float w = r.width, h = r.height; if (w < 4 || h < 4) return;
            float k = Math.Min(w, h) * 0.38f, e = 0.8f;
            var p = mgc.painter2D; p.strokeColor = ve.resolvedStyle.color; p.lineWidth = 1.6f; p.lineCap = LineCap.Butt; p.lineJoin = LineJoin.Miter;
            void L(float ax, float ay, float bx, float by, float cx, float cy) { p.BeginPath(); p.MoveTo(new UnityEngine.Vector2(ax, ay)); p.LineTo(new UnityEngine.Vector2(bx, by)); p.LineTo(new UnityEngine.Vector2(cx, cy)); p.Stroke(); }
            L(e, k, e, e, k, e); L(w - k, e, w - e, e, w - e, k); L(w - e, h - k, w - e, h - e, w - k, h - e); L(k, h - e, e, h - e, e, h - k);
        }

        /// <summary>Mevki planı büyük pencerede (küçük kutunun büyüt düğmesi): Squad Planner ölçüsü (480 × 575 px, scale 1,3), aynı iki sekme ve diziliş seçimi (bütün sayfalarda ortak);
        /// CLOSE, Esc ya da dışarı tık kapatır; kapanınca küçük kutu yeniden çizilir (refill — sayfa değil: draft listesi kaymasın).</summary>
        private static void CoverageWindow(string title, Func<IEnumerable<Player>> players, World world, Club viewer, Club club, Action refill)
        {
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.AddToClassList("cov-window");
            var t = new Label(title); t.AddToClassList("modal-title"); card.Add(t);
            var box = CoverageBox(null, players, 575, world, viewer, club, 1.3f); box.style.alignSelf = Align.Stretch; card.Add(box);
            var actions = new VisualElement(); actions.AddToClassList("row"); actions.AddToClassList("modal-actions"); actions.style.marginTop = 12; actions.style.alignSelf = Align.Stretch; actions.style.justifyContent = Justify.FlexEnd;
            var close = new Button(() => UIShell.Instance.CloseModal()) { text = "CLOSE" }; close.AddToClassList("tool-btn"); close.style.height = 32; close.style.paddingLeft = 18; close.style.paddingRight = 18; actions.Add(close);
            card.Add(actions);
            card.RegisterCallback<DetachFromPanelEvent>(_ => refill?.Invoke());
            UIShell.Instance.ShowModal(card);
        }

        /// <summary>Küçük Best XI sahası (POSITION COVERAGE'ın yerinde): seçili diziliş (varsayılan etkin taktiğinki), 11 yerde daire (yer kodu; renk yerdeki yıldıza göre, CoveragePlan ile aynı ölçek),
        /// altında soyad ve o yerdeki yıldız (tanınmayanlarda aralık); boş yer gri "—". Altta özet: toplam · oyuncu başına. İpucu: oyuncu, yer, kademe, "o olmazsa".
        /// scale: daire scale katı; soyad ve yıldız scale'den fazla büyür (Squad Planner 1,3: daire 36 px, soyad 14 px, yıldız 14 px, özet 15 px — draft 1: 28 · 12 · 11 · 12; draft sahası 360 px,
        /// en ~280 px: dörtlü defansta komşu hücrelerin merkezleri ~61 px aralıklı — soyad ve yıldız bundan büyük olamaz; daha büyüğü kutunun büyüt düğmesiyle, CoverageWindow).</summary>
        protected static VisualElement BestXiPlan(IEnumerable<Player> players, float height, World world, Club viewer, Club club, Action refill = null, float scale = 1f)
        {
            int Px(float b) => (int)Math.Round(b * scale);
            bool big = scale != 1f;
            var pool = players.Where(p => p != null).Distinct().ToList();
            var names = Lineup.Formations.Select(f => f.name).ToList();
            string tacticFormation = club?.Tactic?.Lineup != null && names.Contains(club.Tactic.Lineup.FormationName) ? club.Tactic.Lineup.FormationName
                                   : club?.Lineup != null && names.Contains(club.Lineup.FormationName) ? club.Lineup.FormationName : Lineup.DefaultFormation;
            string formation = CoverageFormation != null && names.Contains(CoverageFormation) ? CoverageFormation : tacticFormation;
            var wrap = new VisualElement();
            // Diziliş seçimi (hazır dizilişler; varsayılan etkin taktiğin dizilişi) — değişince yalnız plan yeniden kurulur
            var frow = new VisualElement(); frow.AddToClassList("row"); frow.style.alignItems = Align.Center; frow.style.marginTop = 6;
            var fl = Muted("Formation"); fl.style.marginRight = 6; if (big) fl.style.fontSize = 14; frow.Add(fl);
            var dd = new DropdownField(names, names.IndexOf(formation)) { tooltip = $"Formation for the Best XI (your active tactic plays {tacticFormation})" };
            dd.AddToClassList("years-dd"); dd.AddToClassList("tac-dd"); dd.style.minWidth = 110; dd.style.width = StyleKeyword.Auto; dd.style.flexGrow = 1; dd.style.flexShrink = 1;   // satırın kalanı (tac-dd %100 eni "Formation" etiketiyle birlikte kutudan taşıyordu)
            dd.RegisterValueChangedCallback(e => { CoverageFormation = e.newValue; refill?.Invoke(); });
            frow.Add(dd); wrap.Add(frow);
            var pitch = new VisualElement { pickingMode = PickingMode.Ignore }; pitch.AddToClassList("cov-pitch"); pitch.style.height = height;
            foreach (var cls in new[] { "mp-form-half", "mp-form-circle", "mp-form-box-top", "mp-form-box-bottom" }) { var l = new VisualElement { pickingMode = PickingMode.Ignore }; l.AddToClassList(cls); pitch.Add(l); }
            wrap.Add(pitch);
            if (pool.Count == 0) { pitch.Add(Muted("No players yet.")); return wrap; }
            var r = SuperLig.Core.Rating.BestXi.Solve(pool, formation);
            float[] rowY = { 9f, 25.5f, 42f, 58.5f, 75f, 91f }; float[] colX = { 10f, 30f, 50f, 70f, 90f };
            var xs = TacticsPage.SpreadX(r.Picks.Select(pk => pk.Slot));
            string Sur(Player p) { if (p == null) return "—"; int i = p.Name.LastIndexOf(' '); return i < 0 ? p.Name : p.Name.Substring(i + 1); }
            string Rng(double lo, double hi) => hi > lo + 1e-9 ? $"{lo:0.#}–{hi:0.#}★" : $"{lo:0.#}★";
            var xi = new HashSet<int>(r.Picks.Where(q => q.Player != null).Select(q => q.Player.Id));
            foreach (var pk in r.Picks)
            {
                var slot = pk.PitchSlot; var p = pk.Player;
                var cell = new VisualElement(); cell.AddToClassList("cov-cell"); if (big) cell.style.width = Px(70);
                cell.style.position = UnityEngine.UIElements.Position.Absolute;
                float x = xs.TryGetValue(slot.Code, out var px) ? px : colX[slot.Col];
                // ortaya doğru sıkışık (kenar %10 → %17): uzun soyadlar sahadan taşmasın
                cell.style.left = new Length(50f + (x - 50f) * 0.82f, LengthUnit.Percent);
                cell.style.top = new Length(rowY[slot.Row], LengthUnit.Percent);
                cell.style.translate = new Translate(new Length(-50, LengthUnit.Percent), new Length(-50, LengthUnit.Percent));
                var dw = new VisualElement { pickingMode = PickingMode.Ignore }; dw.AddToClassList("cov-dotwrap"); dw.style.width = Px(28); dw.style.height = Px(28); dw.style.marginTop = 2; dw.style.marginBottom = 0;
                var (lo, hi) = p == null ? (0.0, 0.0) : SuperLig.Core.Rating.SquadCoverage.StarsRange(world, viewer, p, pk.Stars);
                var dot = new Label(slot.Code); dot.AddToClassList("cov-dot"); dot.style.width = Px(28); dot.style.height = Px(28); dot.style.fontSize = big ? Px(8.5f) : 8;
                if (big) dot.style.borderTopLeftRadius = dot.style.borderTopRightRadius = dot.style.borderBottomLeftRadius = dot.style.borderBottomRightRadius = Px(14);
                dot.AddToClassList(p == null ? "none" : lo >= 4.0 ? "s5" : lo >= 3.5 ? "s4" : lo >= 3.0 ? "s3" : lo >= 2.5 ? "s2" : "s1"); dw.Add(dot); cell.Add(dw);
                var nm = new Label(Sur(p)); nm.AddToClassList("cov-pct"); nm.style.fontSize = big ? 14 : 12; nm.style.height = big ? 18 : 15; cell.Add(nm);
                if (p == null) { cell.tooltip = $"{slot.Title}: nobody left for this position"; pitch.Add(cell); continue; }
                // adın altında o yerdeki yıldızı (küçük sahada 11 px; tanınmayan oyuncuda aralığın üst kısmı beyaz — draft'ta scout listesinde olmayanlar)
                var st = MakeStars(lo, false, 0, hi > lo + 1e-9 ? hi : -1, big ? 14 : 11); st.AddToClassList("cov-stars"); st.style.height = big ? 15 : 12; st.style.marginTop = 0; cell.Add(st);
                string ifOut = "nobody";
                if (pk.IfOut.Count > 0)
                {
                    var here = pk.IfOut.FirstOrDefault(c => c.slot == pk.Slot);
                    var moves = pk.IfOut.Where(c => c.player != null && xi.Contains(c.player.Id)).Select(c => $"{Sur(c.player)} moves to {c.slot}").ToList();
                    var newcomers = pk.IfOut.Where(c => c.player != null && !xi.Contains(c.player.Id)).Select(c => $"{c.player.Name} comes in at {c.slot}").ToList();
                    ifOut = (here.player != null ? $"{here.player.Name} here" : "the position is left empty") + (moves.Count > 0 ? " · " + string.Join(", ", moves) : "") + (newcomers.Count > 0 ? " · " + string.Join(", ", newcomers) : "");
                }
                cell.tooltip = $"{p.Name} · {PositionFormat.Fm(p.Position, p.AltPositions)} · {p.Age} · {slot.Title}\n{Rng(lo, hi)} here ({SuperLig.Core.Rating.PositionFit.Label(pk.Fam).ToLowerInvariant()})\nIf he is out: {ifOut}" + (hi > lo + 1e-9 ? "\nWhite part = you do not know him in full" : "");
                cell.pickingMode = PickingMode.Position;
                pitch.Add(cell);
            }
            var sum = Muted($"{r.TotalStars:0.#}★ in total · {r.AverageStars:0.00}★ per player" + (r.Filled < 11 ? $" · {11 - r.Filled} empty" : "")); sum.style.marginTop = 4; sum.style.whiteSpace = WhiteSpace.Normal; if (big) sum.style.fontSize = 15;
            sum.tooltip = "Every player is tried in every position of the formation and the eleven with the highest total of stars at their positions is chosen (the Squad Planner's Best XI solver) in the formation chosen above.";
            wrap.Add(sum);
            return wrap;
        }

        /// <summary>Para kutusu metni: "540K", "3.1M", "1.2B" (€ işareti yok).</summary>
        protected static string MoneyText(long v) => Money.Format(v).TrimStart('€');

        /// <summary>Para kutusu okuma: "540K" → 540.000, "3.1M"/"3,1M" → 3.100.000, "€2B" → 2 milyar; ek yoksa MİLYON sayılır ("3.1" → 3,1M). Geçersiz → 0.</summary>
        protected static long ParseMoney(string text) => ParseMoney(text, false);

        /// <summary>Maaş kutusu: ek yoksa 100 ve üstü BİN sayılır ("300" → 300K, "540" → 540K), altı milyon ("1.2" → 1,2M) — "300" yazıp €300M teklif etmesin.</summary>
        protected static long ParseWage(string text) => ParseMoney(text, true);

        private static long ParseMoney(string text, bool wage)
        {
            var t = (text ?? "").Trim().Replace("€", "").Replace(" ", "").Replace(',', '.').ToUpperInvariant();
            if (t.Length == 0) return 0;
            double mult = 0;
            if (t.EndsWith("K")) { mult = 1e3; t = t.Substring(0, t.Length - 1); }
            else if (t.EndsWith("M")) { mult = 1e6; t = t.Substring(0, t.Length - 1); }
            else if (t.EndsWith("B")) { mult = 1e9; t = t.Substring(0, t.Length - 1); }
            if (!double.TryParse(t, System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out var d) || d < 0) return 0;
            if (mult == 0) mult = wage && d >= 100 ? 1e3 : 1e6;
            return (long)System.Math.Round(d * mult / 10_000) * 10_000;
        }

        protected static VisualElement PlaceholderWidget(string title, params string[] lines)
        {
            var w = Widget(title, out var body, 1f);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) { var sp = new VisualElement(); sp.style.height = 6; body.Add(sp); continue; }
                body.Add(Line(lines[i], i == 0 ? "hdr-strong" : "muted"));
            }
            return w;
        }
    }

    /// <summary>Henüz tasarlanmamış sayfalar için: sekmeleri doğru, içerik boş.</summary>
    public sealed class PlaceholderPage : Page
    {
        private readonly string _id, _title, _icon; private readonly string[] _tabs;
        public PlaceholderPage(string id, string title, string icon, params string[] tabs) { _id = id; _title = title; _icon = icon; _tabs = tabs.Length == 0 ? null : tabs; }
        public override string Id => _id;
        public override string Title => _title;
        public override string Icon => _icon;
        public override IReadOnlyList<string> Tabs => _tabs;
        public override VisualElement Build(string tab) => Placeholder($"{_title}{(tab != null ? " › " + tab : "")} — not designed yet");
    }

    /// <summary>
    /// İKİ BÜTÇE KAYDIRICISININ GÖRÜNÜMÜ (karar: FM27'nin Budget Adjustment penceresi gibi). Üstte solda "Staff Budget", sağda "Transfer Budget" (ad soluk, rakam kalın);
    /// altında ‹ düğmesi · üzerinde noktalar olan ince ray ve yuvarlak tutamak · › düğmesi; en altta tek satır not (boşsa gizli). Kaydırıcı SAĞA gittikçe transfer bütçesi artar:
    /// değer 0 = personel bütçesi en yüksek, en büyük değer = personel bütçesi en düşük. Rakamları ve notu çağıran yazar (kurulum: SetupFlow.ShowBudgetPage; oyun: Page.BudgetSplit).
    /// </summary>
    public sealed class SplitSlider
    {
        /// <summary>Rayın üstündeki nokta sayısı (süs; adım sayısından bağımsız, eşit aralıklı).</summary>
        public const int Dots = 16;
        public readonly VisualElement Root = new VisualElement();
        public readonly Label StaffValue, TransferValue, Note;
        public readonly SliderInt Slider;
        public readonly Button Left, Right;

        public SplitSlider(int steps, int value)
        {
            steps = Math.Max(0, steps);
            Root.AddToClassList("split-box");
            var head = new VisualElement(); head.AddToClassList("split-head");
            StaffValue = Side(head, "Staff Budget", false);
            TransferValue = Side(head, "Transfer Budget", true);
            Root.Add(head);

            var row = new VisualElement(); row.AddToClassList("split-row");
            Left = new Button { text = "‹" }; Left.AddToClassList("split-arrow"); row.Add(Left);
            Slider = new SliderInt(0, steps) { value = Math.Max(0, Math.Min(steps, value)) }; Slider.AddToClassList("split-slider"); row.Add(Slider);
            var tracker = Slider.Q("unity-tracker");
            if (tracker != null)
            {
                var dots = new VisualElement(); dots.AddToClassList("split-dots"); dots.pickingMode = PickingMode.Ignore;
                for (int i = 0; i < Dots; i++) { var dot = new VisualElement(); dot.AddToClassList("split-dot"); dot.pickingMode = PickingMode.Ignore; dots.Add(dot); }
                tracker.Add(dots);
            }
            Right = new Button { text = "›" }; Right.AddToClassList("split-arrow"); row.Add(Right);
            Root.Add(row);

            Note = new Label(); Note.AddToClassList("split-note"); Note.style.display = DisplayStyle.None; Root.Add(Note);
            Left.clicked += () => Slider.value = Math.Max(Slider.lowValue, Slider.value - 1);
            Right.clicked += () => Slider.value = Math.Min(Slider.highValue, Slider.value + 1);
        }

        private static Label Side(VisualElement head, string title, bool right)
        {
            var v = new VisualElement(); v.AddToClassList("split-side"); if (right) v.AddToClassList("right");
            var name = new Label(title); name.AddToClassList("split-name"); v.Add(name);
            var value = new Label(); value.AddToClassList("split-value"); v.Add(value);
            head.Add(v);
            return value;
        }

        /// <summary>Kaydırıcının altındaki satır (boş → gizli).</summary>
        public void SetNote(string text)
        {
            Note.text = text ?? "";
            Note.style.display = string.IsNullOrEmpty(text) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        public void SetEnabled(bool on) { Slider.SetEnabled(on); Left.SetEnabled(on); Right.SetEnabled(on); }
    }
}
