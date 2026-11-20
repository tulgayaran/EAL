using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Draft kapanışı — DOĞRUDAN İMZA (toplantı kararı 2026-09-21; `GameConfig.DraftDirectSigning`): açık artırmadan sonra pazarlık yok.
    /// Menajerin listesinde kalan oyuncular (hiçbiri başka menajerde değil) tabloda; her satırda kulübün açılış FİYATI ve menajerin açılış MAAŞI
    /// (pazarlıktaki "THEIR TERMS" ile aynı — take it or leave it), SIGN / REMOVE düğmesi (başta herkes seçili) ve SÖZLEŞME YILI açılır listesi
    /// (1–5; oyuncu itiraz etmez). Sağ panel: seçili sayısı / gereken (kadro en az DraftSignMin, açık artırma kazançları dahil; liste ya da kasa yetmiyorsa
    /// sığan en çok), kaleci, bonservis + ilk yıl maaşı / kasa (çubuk), engeller, SUBMIT — hepsi birden imzalanır, seçilmeyenler düşer.
    /// Pazarlık ekranı (NegotiationPage) kodda duruyor; ayar kapatılırsa geri gelir (ileride transfer sistemi).
    /// </summary>
    public sealed class SigningPage : Page
    {
        public override string Id => "signing";
        public override string Title => "Signing";
        public override string Icon => "✎";

        private readonly PlayerCols.SortState _sort = new PlayerCols.SortState();
        private readonly PlayerFilter _filter = new PlayerFilter();   // FILTER penceresi (liste yerinde süzülür)

        public override VisualElement Build(string tab)
        {
            var c = GameConfig.Current;
            var st = World.Draft.Seats[Boot.LocalSeat]; var club = MyClub;
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1;
            if (st == null || !World.Draft.Active || World.Draft.Stage != DraftStage.Negotiation) { page.Add(Placeholder("Signing is not open.")); return page; }
            PlayerCols.DraftChanged = null;

            var head = new VisualElement(); head.AddToClassList("row"); head.style.alignItems = Align.Center; head.style.marginBottom = 6;
            var title = new Label("DRAFT — STEP 3: SIGN YOUR PLAYERS"); title.AddToClassList("page-title"); title.style.marginBottom = 0; title.style.marginRight = 14; head.Add(title);
            var info = new Label(st.NegotiationDone
                ? "Your signings are done — waiting for the other managers."
                : $"No haggling: each club has named its price and each agent his wage — take it or leave it  ·  pick a contract length per player (they accept any)  ·  the total (fees + first-year wages) must fit what you have left to spend: {Money.Format(Session.DraftSpendable(Boot.LocalSeat))}");
            info.AddToClassList("muted"); head.Add(info);
            var sp = new VisualElement(); sp.AddToClassList("grow"); head.Add(sp);
            Action fillList = null; head.Add(_filter.MakeButton(() => fillList?.Invoke()));   // FILTER: liste yerinde süzülür
            page.Add(head);

            var body = new VisualElement(); body.AddToClassList("row"); body.style.flexGrow = 1;
            var summaryHost = new VisualElement(); summaryHost.style.flexShrink = 0; summaryHost.style.flexDirection = FlexDirection.Column; summaryHost.style.alignSelf = Align.Stretch;
            Action refreshSummary = () => { summaryHost.Clear(); summaryHost.Add(SummaryPanel(st)); UIShell.Instance.RefreshTopbarPublic(); };
            body.Add(TablePanel(st, refreshSummary, out fillList));
            summaryHost.Add(SummaryPanel(st));
            body.Add(summaryHost);
            page.Add(body);
            return page;
        }

        // ---------- Sol: tablo (listede kalanlar; seçililer üstte) ----------
        private VisualElement TablePanel(DraftSeatState st, Action onChanged, out Action fillOut)
        {
            var c = GameConfig.Current;
            var panel = new VisualElement(); panel.style.flexGrow = 1; panel.style.marginRight = 10;
            var rows = new List<Player>();
            var keys = PlayerCols.DefaultKeys();
            keys["fee"] = p => Session.SigningTerms(Boot.LocalSeat, p.Id).fee;
            keys["ask"] = p => Session.SigningTerms(Boot.LocalSeat, p.Id).wage;
            keys["cost"] = p => { var (f, w) = Session.SigningTerms(Boot.LocalSeat, p.Id); return f + w; };   // 1Y COST: bonservis + ilk yıl maaşı (bütçe kuralının ölçtüğü)
            MultiColumnListView lv = null;
            var note = new Label(); note.AddToClassList("muted"); note.style.marginTop = 4; note.style.whiteSpace = WhiteSpace.Normal;
            void Fill()
            {
                var picked = st.Wish.Where(st.Picks.Contains).Select(World.GetPlayer).Where(_filter.Match).ToList();
                var rest = st.Wish.Where(id => !st.Picks.Contains(id)).Select(World.GetPlayer).Where(_filter.Match).ToList();
                PlayerCols.Apply(picked, keys, _sort); PlayerCols.Apply(rest, keys, _sort);
                rows.Clear(); rows.AddRange(picked); rows.AddRange(rest);
                lv?.RefreshItems();
                note.text = st.NegotiationDone ? $"{rows.Count} players were on your list." : $"{picked.Count} selected (top rows) + {rest.Count} left out. Click a column header to sort, a name for details.";
            }
            Action changed = () => { Fill(); onChanged(); };

            var cols = new Columns();
            cols.Add(ActionCol(rows, st, changed));
            cols.Add(PlayerCols.NameSub(rows, p => $"{p.Age}-year-old {PositionFormat.LongName(p.Position).ToLowerInvariant()}", 200));   // Scouting ile aynı satır
            cols.Add(PlayerCols.PosMapCol(rows));
            cols.Add(SquadPage.TextCol(rows, "pos", "POSITION", 110, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(SquadPage.TextCol(rows, "age", "AGE", 44, p => p.Age.ToString(), center: true));
            cols.Add(PlayerCols.Ca(rows));
            cols.Add(PlayerCols.Pa(rows));
            cols.Add(SquadPage.TextCol(rows, "fee", "FEE €", 82, p => Money.Plain(Session.SigningTerms(Boot.LocalSeat, p.Id).fee), p => "num", center: true));   // € yalnız başlıkta
            cols.Add(SquadPage.TextCol(rows, "ask", "WAGE P/A €", 92, p => Money.Plain(Session.SigningTerms(Boot.LocalSeat, p.Id).wage), p => "num", center: true));
            cols.Add(SquadPage.TextCol(rows, "cost", "1Y COST €", 86, p => { var (f, w) = Session.SigningTerms(Boot.LocalSeat, p.Id); return Money.Plain(f + w); }, p => "num", center: true));   // öteki listelerdeki gibi: bonservis + ilk yıl maaşı
            cols.Add(YearsCol(rows, st, changed));
            cols.Add(SquadPage.TextCol(rows, "club", "CLUB", 160, p => p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).DisplayName : "Free agent", p => "dim"));
            cols.Add(PlayerCols.Nat(rows, 120));
            cols.Add(PlayerCols.Info(rows));
            lv = SquadPage.MakeList(rows, cols, openOnClick: false, rowHeight: PlayerCols.MapRowHeight);
            PlayerCols.EnableSorting(lv, rows, keys, _sort, Fill);
            panel.Add(lv);
            panel.Add(note);
            Fill();
            fillOut = Fill;
            return panel;
        }

        /// <summary>SIGN / − REMOVE: seçim aç/kapat (gönderildikten sonra kilitli: ✓ / boş).</summary>
        private Column ActionCol(List<Player> rows, DraftSeatState st, Action changed)
        {
            var c = new Column { name = "act", title = "", width = 86, resizable = false }; SquadPage.LeftHeader(c);
            c.makeCell = () =>
            {
                var b = new Button(); b.AddToClassList("draft-btn");
                b.clicked += () =>
                {
                    if (b.userData is Player p)
                    {
                        var r = Boot.Send(new SignToggleCommand { PlayerId = p.Id });
                        if (!r.Ok) UIShell.Instance.Toast(r.Message);
                        changed();
                    }
                };
                return b;
            };
            c.bindCell = (e, i) =>
            {
                var p = rows[i]; var b = (Button)e; b.userData = p;
                bool on = st.Picks.Contains(p.Id), locked = st.NegotiationDone;
                b.text = locked ? (on ? "✓ signed" : "") : on ? "− REMOVE" : "+ SIGN";
                b.SetEnabled(!locked);
                b.EnableInClassList("remove", on && !locked);
            };
            return c;
        }

        /// <summary>Sözleşme yılı açılır listesi (DraftContractMinYears–MaxYears); oyuncu itiraz etmez.</summary>
        private Column YearsCol(List<Player> rows, DraftSeatState st, Action changed)
        {
            var cfg = GameConfig.Current;
            var choices = Enumerable.Range(cfg.DraftContractMinYears, cfg.DraftContractMaxYears - cfg.DraftContractMinYears + 1).Select(y => y + (y == 1 ? " year" : " years")).ToList();
            var c = new Column { name = "years", title = "CONTRACT", width = 112, resizable = false }; SquadPage.CenterHeader(c);   // 112: "3 years" + ok tam sığsın (96'da metin "3 yea" kesiliyordu)
            c.makeCell = () =>
            {
                var dd = new DropdownField(choices, 0); dd.AddToClassList("years-dd");
                dd.RegisterValueChangedCallback(ev =>
                {
                    if (dd.userData is Player p && int.TryParse((ev.newValue ?? "").Split(' ')[0], out int y))
                    {
                        var r = Boot.Send(new SignYearsCommand { PlayerId = p.Id, Years = y });
                        if (!r.Ok) UIShell.Instance.Toast(r.Message);
                        changed();
                    }
                });
                return dd;
            };
            c.bindCell = (e, i) =>
            {
                var p = rows[i]; var dd = (DropdownField)e; dd.userData = p;
                int y = Session.SigningYears(Boot.LocalSeat, p.Id);
                dd.SetValueWithoutNotify(y + (y == 1 ? " year" : " years"));
                dd.SetEnabled(!st.NegotiationDone && st.Picks.Contains(p.Id));
                dd.tooltip = st.NegotiationDone ? "" : "Contract length — the player accepts any";
            };
            return c;
        }

        // ---------- Sağ: özet + SUBMIT ----------
        private VisualElement SummaryPanel(DraftSeatState st)
        {
            var c = GameConfig.Current; var club = MyClub;
            var w = Widget("MY SIGNINGS", out var wbody, 0f);
            w.style.width = 300; w.style.flexShrink = 0; w.style.flexGrow = 1; w.style.minHeight = 0;
            // Gövde: üstte kaydırılabilir içerik, altta hep görünen SIGN düğmesi (kısa ekranda düğme taşmasın — Draft sayfasıyla aynı)
            wbody.style.flexGrow = 1; wbody.style.minHeight = 0; wbody.style.flexDirection = FlexDirection.Column;
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.style.flexGrow = 1; scroll.style.minHeight = 0; wbody.Add(scroll);
            var body = scroll.contentContainer;
            var foot = new VisualElement(); foot.style.flexShrink = 0; wbody.Add(foot);
            var picked = st.Wish.Where(st.Picks.Contains).Select(World.GetPlayer).ToList();
            int need = Session.SigningNeed(Boot.LocalSeat), target = Session.SigningTarget(Boot.LocalSeat);
            var (fees, wages) = Session.SigningTotals(Boot.LocalSeat);
            int squad = club.PlayerIds.Count;
            // Başlık kadro üzerinden (gereken DraftSignMin TOPLAM kadrodur; daha önce imzalananlar — açık artırma, çekişmesiz ön seçim — sayılır): "Squad 25 / 25 needed", altında "5 already signed + 20 selected here"
            var sq = Line($"Squad: {squad + picked.Count} / {c.DraftSignMin} needed", "hdr-strong"); sq.style.color = picked.Count < need ? AttrLow : AttrHigh; body.Add(sq);   // eksikse kırmızı, tamamsa yeşil
            body.Add(Line($"{squad} already signed + {picked.Count} selected here", "muted"));   // "(at least N more)" yazılmaz (karar)
            if (need < target) { var cap = Line($"Your budget covers only {need} of your list at the cheapest — {need} is accepted; the squad is topped up later.", "muted"); cap.style.whiteSpace = WhiteSpace.Normal; cap.style.color = AttrLow; body.Add(cap); }
            body.Add(Line($"Goalkeepers after signing: {World.PlayersOf(club).Count(p => p.IsGoalkeeper) + picked.Count(p => p.IsGoalkeeper)}", "muted"));
            body.Add(DraftBudgetBar(Boot.LocalSeat, fees, wages, "Selected"));   // imzalananlar (açık artırma, ön seçim) soluk dilimde
            // "Selected: fees + wages = …" satırı yok: FEES / WAGES kutuları ve çubuğun altındaki hesap dökümü (Selected → Left after that) aynı bilgiyi verir
            body.Add(PositionTiles(World.PlayersOf(club).Concat(picked)));
            body.Add(CoverageBox("POSITION COVERAGE", () => World.PlayersOf(club).Concat(picked), 320, World, club, club));   // kadro + seçilenlerle; sağ üstte görünüm: ortalama kapsama / Best XI   // kadro + seçilenlerle mevki planı

            if (st.NegotiationDone)
            {
                var ok = Line("✓ SIGNINGS SUBMITTED — waiting for the other managers. Press CONTINUE.", "hdr-strong"); ok.style.color = AttrHigh; ok.style.marginTop = 10; ok.style.whiteSpace = WhiteSpace.Normal; foot.Add(ok);
                return w;
            }
            var problems = Session.SigningProblems(Boot.LocalSeat);
            if (problems.Count > 0)
            {
                bool first = true;
                foreach (var pr in problems) { var msg = Line(pr, "muted"); msg.style.marginTop = first ? 8 : 2; msg.style.whiteSpace = WhiteSpace.Normal; msg.style.color = AttrLow; foot.Add(msg); first = false; }
            }
            var submit = new Button(() =>
            {
                var r = Boot.Send(new SignSubmitCommand());
                if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
                UIShell.Instance.Toast(r.Message);
                UIShell.Instance.AfterNegotiationDone();   // sıradaki koltuğa devir; herkes gönderdiyse draft kapandı → Home
            }) { text = $"SIGN {picked.Count} PLAYERS  ▶" };
            submit.AddToClassList("setup-btn"); submit.style.marginTop = 8; submit.SetEnabled(problems.Count == 0);
            foot.Add(submit);
            return w;
        }
    }
}
