using System;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using UnityEngine.UIElements;
using Position = SuperLig.Core.Model.Position;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Kuruluş draft'ı — pazarlık (açık artırmadan sonra kalan, yalnızca benim listemdeki oyuncular). Sol: liste (durumlu); seçilen oyuncu için
    /// teklif kartı: bonservis (kulübe) + yıllık maaş (oyuncuya), SEND OFFER / DROP; yanıt anında (kabul → imza, karşı teklif, masadan kalktı).
    /// Sağ: bütçe, kadro, FINISH NEGOTIATIONS (kalanlar düşer; herkes bitirince draft kapanır, ikameler yapılır).
    /// Beklentiler gizli, oyuncu başına rastgele; sabır 2–5 tur; absürt teklif → dönmemek üzere gider (GameConfig.Neg*).
    /// </summary>
    public sealed class NegotiationPage : Page
    {
        public override string Id => "negotiation";
        public override string Title => "Negotiations";
        public override string Icon => "✍";

        private int _selected = -1;
        private string _fee = "", _wage = "";
        private int _key = -1;

        public override VisualElement Build(string tab)
        {
            var d = World.Draft; int seat = Boot.LocalSeat; var st = d.Seats[seat]; var club = MyClub;
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1;
            if (!d.Active || d.Stage != DraftStage.Negotiation || st == null) { page.Add(Placeholder("No negotiations are open.")); return page; }

            var head = new VisualElement(); head.AddToClassList("row"); head.style.alignItems = Align.Center; head.style.marginBottom = 6;
            var title = new Label("DRAFT — NEGOTIATIONS"); title.AddToClassList("page-title"); title.style.marginBottom = 0; title.style.marginRight = 14; head.Add(title);
            var info = new Label(st.NegotiationDone
                ? "You have finished. Hand the screen over with the top-right button."
                : $"{st.Wish.Count} players left on your list — offer a fee to the club and an annual wage to the player. Expectations are hidden and differ per player; patience is limited and an insulting offer ends the talks for good.");
            info.AddToClassList("muted"); info.style.whiteSpace = WhiteSpace.Normal; info.style.flexShrink = 1; head.Add(info);
            page.Add(head);

            if (_selected >= 0 && !st.InWish(_selected) && !(st.Negotiations.TryGetValue(_selected, out var sel) && sel.Status != NegotiationStatus.Open)) _selected = -1;
            if (_selected < 0 && st.Wish.Count > 0) _selected = st.Wish[0];

            var body = new VisualElement(); body.AddToClassList("row"); body.style.flexGrow = 1;
            var left = new VisualElement(); left.style.flexGrow = 1; left.style.marginRight = 10;
            if (_selected >= 0) left.Add(OfferCard(st, seat));
            left.Add(ListPanel(st, seat));
            body.Add(left);
            body.Add(SummaryPanel(st, seat));
            page.Add(body);
            return page;
        }

        // ---------- Teklif kartı ----------
        private VisualElement OfferCard(DraftSeatState st, int seat)
        {
            var p = World.GetPlayer(_selected); var club = MyClub;
            var n = Session.GetNegotiation(seat, _selected);
            var w = Widget("OFFER", out var body, 0f);
            int key = _selected * 100 + n.Round;
            if (key != _key) { _key = key; _fee = ""; _wage = ""; }
            var from = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value) : null;
            bool open = n.Status == NegotiationStatus.Open && st.InWish(_selected) && !st.NegotiationDone;

            var top = new VisualElement(); top.AddToClassList("row"); top.style.alignItems = Align.Center;
            var name = new Label(p.Name); name.AddToClassList("auc-big-name"); name.AddToClassList("link"); name.RegisterCallback<ClickEvent>(_ => OpenPlayer(p)); top.Add(name);
            var pos = new Label(p.Position.ToString()); pos.AddToClassList("auc-pos"); pos.AddToClassList(PosClass(p.Position)); pos.style.marginLeft = 12; top.Add(pos);
            top.Add(Muted($"  {p.Age} yrs · {p.Nation} · {from?.Name ?? "Free agent"}"));
            body.Add(top);
            var stats = new VisualElement(); stats.AddToClassList("row"); stats.style.marginTop = 4; stats.style.alignItems = Align.Center;
            var (caLo, caHi) = Knowledge.CaRange(World, club, p); var (paLo, paHi) = Knowledge.PaRange(World, club, p);
            stats.Add(Muted("CA ")); stats.Add(MakeStars(caLo, false, 12, caHi)); stats.Add(Muted("   PA ")); stats.Add(MakeStars(paLo, true, 12, paHi));
            stats.Add(Muted($"   ·   market value {Money.Format(p.Value)}   ·   expected wage ≈ {Money.Format(Core.Rating.WageModel.Estimate(p))} p/a"));
            body.Add(stats);

            if (!string.IsNullOrEmpty(n.LastResponse))
            {
                var resp = Line(n.LastResponse, "hdr-strong"); resp.style.marginTop = 8; resp.style.whiteSpace = WhiteSpace.Normal;
                resp.style.color = n.Status == NegotiationStatus.Agreed ? AttrHigh : n.Status == NegotiationStatus.WalkedAway ? AttrLow : AttrMid; body.Add(resp);
                if (n.Round > 0 && n.Status == NegotiationStatus.Open) body.Add(Muted($"Round {n.Round} · your last offer {Money.Format(n.LastFee)} + {Money.Format(n.LastWage)} p/a"));
            }

            if (open)
            {
                long defFee = n.CounterFee > 0 ? n.CounterFee : n.Round > 0 ? n.LastFee : p.Value;
                long defWage = n.CounterWage > 0 ? n.CounterWage : n.Round > 0 ? n.LastWage : Core.Rating.WageModel.Estimate(p);
                var row = new VisualElement(); row.AddToClassList("row"); row.style.marginTop = 10; row.style.alignItems = Align.Center; row.style.flexWrap = Wrap.Wrap;
                row.Add(new Label("Fee €M") { pickingMode = PickingMode.Ignore });
                var fee = new TextField { value = string.IsNullOrEmpty(_fee) ? (defFee / 1e6).ToString("0.##", Ui) : _fee }; fee.AddToClassList("draft-search"); fee.AddToClassList("range"); fee.style.width = 90;
                fee.RegisterValueChangedCallback(e => _fee = e.newValue); row.Add(fee);
                row.Add(new Label("   Wage €M p/a") { pickingMode = PickingMode.Ignore });
                var wage = new TextField { value = string.IsNullOrEmpty(_wage) ? (defWage / 1e6).ToString("0.###", Ui) : _wage }; wage.AddToClassList("draft-search"); wage.AddToClassList("range"); wage.style.width = 90;
                wage.RegisterValueChangedCallback(e => _wage = e.newValue); row.Add(wage);
                if (n.CounterFee > 0 || n.CounterWage > 0)
                {
                    var acc = new Button(() => { _fee = (defFee / 1e6).ToString("0.##", Ui); _wage = (defWage / 1e6).ToString("0.###", Ui); fee.SetValueWithoutNotify(_fee); wage.SetValueWithoutNotify(_wage); }) { text = "USE COUNTER" };
                    acc.AddToClassList("tool-btn"); acc.style.marginLeft = 8; row.Add(acc);
                }
                var send = new Button(() =>
                {
                    long f = ParseM(fee.value), wg = ParseM(wage.value);
                    var r = Boot.Send(new NegotiateOfferCommand { PlayerId = p.Id, Fee = f, Wage = wg });
                    if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
                    _fee = ""; _wage = "";
                    UIShell.Instance.Rebuild(); UIShell.Instance.RefreshTopbarPublic();
                }) { text = "SEND OFFER  ▶" };
                send.AddToClassList("setup-btn"); send.style.marginLeft = 10; row.Add(send);
                var drop = new Button(() => { var r = Boot.Send(new NegotiateDropCommand { PlayerId = p.Id }); if (!r.Ok) UIShell.Instance.Toast(r.Message); _selected = -1; UIShell.Instance.Rebuild(); }) { text = "DROP TARGET" };
                drop.AddToClassList("setup-btn"); drop.AddToClassList("secondary"); drop.style.marginLeft = 6; row.Add(drop);
                body.Add(row);
                long total = ParseM(fee.value) + ParseM(wage.value);
                body.Add(Muted($"Fee + first-year wage must fit your transfer budget ({Money.Format(club.TransferBudget)}). Too low an offer (well under what they expect) ends the talks for good."));
            }
            return w;
        }

        private static long ParseM(string t)
        {
            if (!double.TryParse((t ?? "").Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d)) return 0;
            return (long)Math.Round(d * 1e6 / 10_000) * 10_000;
        }

        // ---------- Liste ----------
        private VisualElement ListPanel(DraftSeatState st, int seat)
        {
            var w = Widget("MY TARGETS", out var body, 1f); w.style.marginTop = 10;
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.style.flexGrow = 1;
            var hdr = new VisualElement(); hdr.AddToClassList("row"); hdr.AddToClassList("auc-row"); hdr.AddToClassList("auc-hdr");
            hdr.Add(Cell("PLAYER", "auc-name")); hdr.Add(Cell("POS", "auc-pos")); hdr.Add(Cell("AGE", "auc-age")); hdr.Add(Cell("VALUE", "auc-num")); hdr.Add(Cell("EXP. WAGE", "auc-num")); hdr.Add(Cell("CLUB", "auc-club")); hdr.Add(Cell("STATUS", "auc-act"));
            scroll.Add(hdr);
            var ids = st.Wish.Concat(st.Negotiations.Values.Where(n => n.Status != NegotiationStatus.Open).Select(n => n.PlayerId).Where(id => !st.InWish(id))).Distinct().ToList();
            if (ids.Count == 0) scroll.Add(Muted("Nothing left on your list."));
            foreach (var id in ids)
            {
                var p = World.GetPlayer(id); if (p == null) continue;
                st.Negotiations.TryGetValue(id, out var n);
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("auc-row");
                if (id == _selected) row.AddToClassList("lead"); else if (n != null && n.Status != NegotiationStatus.Open) row.AddToClassList("closed");
                int pid = id; row.RegisterCallback<ClickEvent>(_ => { _selected = pid; UIShell.Instance.Rebuild(); });
                var nm = Cell(p.Name, "auc-name"); nm.AddToClassList("link"); row.Add(nm);
                var pos = Cell(p.Position.ToString(), "auc-pos"); pos.AddToClassList(PosClass(p.Position)); row.Add(pos);
                row.Add(Cell(p.Age.ToString(), "auc-age"));
                row.Add(Cell(Money.Format(p.Value), "auc-num"));
                row.Add(Cell(Money.Format(Core.Rating.WageModel.Estimate(p)), "auc-num"));
                row.Add(Cell(p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).Name : "Free agent", "auc-club"));
                string status = n == null || n.Round == 0 ? "not contacted" : n.Status switch
                {
                    NegotiationStatus.Agreed => $"✓ signed {Money.Format(n.LastFee)} + {Money.Format(n.LastWage)} p/a",
                    NegotiationStatus.WalkedAway => "✗ walked away",
                    NegotiationStatus.Dropped => "dropped",
                    _ => $"round {n.Round}: " + (n.CounterFee > 0 ? $"club wants {Money.Format(n.CounterFee)}" : "fee ok") + " · " + (n.CounterWage > 0 ? $"player asks {Money.Format(n.CounterWage)}" : "wage ok"),
                };
                var sc = Cell(status, "auc-act");
                if (n != null && n.Status == NegotiationStatus.Agreed) sc.style.color = AttrHigh; else if (n != null && n.Status == NegotiationStatus.WalkedAway) sc.style.color = AttrLow; else if (n != null && n.Round > 0) sc.style.color = AttrMid;
                row.Add(sc);
                scroll.Add(row);
            }
            body.Add(scroll);
            return w;
        }

        private static Label Cell(string text, string cls) { var l = new Label(text); l.AddToClassList("auc-cell"); l.AddToClassList(cls); return l; }

        // ---------- Sağ ----------
        private VisualElement SummaryPanel(DraftSeatState st, int seat)
        {
            var club = MyClub; var d = World.Draft;
            var w = Widget("MY DRAFT", out var body, 0f);
            w.style.width = 300; w.style.flexShrink = 0; w.style.flexGrow = 1;
            var mine = d.Transfers.Where(t => t.Seat == seat).ToList();
            body.Add(Line($"Squad: {club.PlayerIds.Count} players", "hdr-strong"));
            body.Add(Line($"Signed at auction: {mine.Count(t => t.Auction)}  ·  by negotiation: {mine.Count(t => !t.Auction)}", "muted"));
            body.Add(Line($"Spent: {Money.Format(mine.Sum(t => t.Fee))}", "muted"));
            var bud = Line($"Transfer budget: {Money.Format(club.TransferBudget)}", "hdr-strong"); bud.style.marginTop = 8; bud.style.color = AttrHigh; body.Add(bud);
            body.Add(Line($"Targets left: {st.Wish.Count}  ·  walked away: {st.Negotiations.Values.Count(n => n.Status == NegotiationStatus.WalkedAway)}", "muted"));
            int gk = club.PlayerIds.Select(World.GetPlayer).Count(p => p != null && p.IsGoalkeeper);
            body.Add(Line($"By position: GK {gk} · D {club.PlayerIds.Select(World.GetPlayer).Count(p => p != null && p.Position.Group() == PositionGroup.Defender)} · M {club.PlayerIds.Select(World.GetPlayer).Count(p => p != null && p.Position.Group() == PositionGroup.Midfielder)} · F {club.PlayerIds.Select(World.GetPlayer).Count(p => p != null && p.Position.Group() == PositionGroup.Forward)}", "muted"));

            if (st.NegotiationDone)
            {
                var ok = Line("✓ FINISHED — waiting for the other managers.", "hdr-strong"); ok.style.color = AttrHigh; ok.style.marginTop = 10; body.Add(ok);
            }
            else
            {
                var note = Line(st.Wish.Count > 0 ? $"Finishing drops the {st.Wish.Count} remaining target(s). You can still buy in the transfer window." : "Nothing left — finish to continue.", "muted");
                note.style.marginTop = 10; note.style.whiteSpace = WhiteSpace.Normal; body.Add(note);
                var fin = new Button(() =>
                {
                    var r = Boot.Send(new NegotiationDoneCommand());
                    if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
                    UIShell.Instance.AfterNegotiationDone();
                }) { text = "FINISH NEGOTIATIONS  ▶" };
                fin.AddToClassList("setup-btn"); fin.style.marginTop = 8; body.Add(fin);
            }
            return w;
        }
    }
}
