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
    /// teklif kartı: bonservis (kulübe) + yıllık maaş (oyuncuya), anlık TOPLAM (bütçeyi aşarsa kırmızı, gönderme kapalı), SEND OFFER / DROP;
    /// yanıt paneli (etiket + renkli cümle + kulüp/oyuncu çipleri); sağ üstte oyuncu MENAJERİNİN SABIR çubuğu (yeşil → turuncu → kırmızı, 0 = gitti; kulübün sabrı yok, hep karşı teklif verir).
    /// Sağ: bütçe, kadro, FINISH NEGOTIATIONS (kalanlar düşer; herkes bitirince draft kapanır, ikameler yapılır).
    /// Beklentiler gizli, oyuncu başına rastgele; düşük ama makul teklif küçük şansla kabul; absürt teklif → dönmemek üzere gider (GameConfig.Neg*).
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
                : $"{st.Wish.Count} players left on your list — the club names its price and the agent his wage; meet them and it's done, offer less and they counter, soften a little, or (with luck) accept. The club never walks away; the agent's patience is limited and an insulting wage ends the talks for good.");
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
            var w = Widget("OFFER", out var body, 0f); w.style.flexShrink = 0;
            int key = _selected * 100 + n.Round;
            if (key != _key) { _key = key; _fee = ""; _wage = ""; }
            var from = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value) : null;
            bool open = n.Status == NegotiationStatus.Open && st.InWish(_selected) && !st.NegotiationDone;

            var top = new VisualElement(); top.AddToClassList("row"); top.style.alignItems = Align.Center;
            var name = new Label(p.Name); name.AddToClassList("auc-big-name"); name.AddToClassList("link"); name.RegisterCallback<ClickEvent>(_ => OpenPlayer(p)); top.Add(name);
            var pos = new Label(p.Position.ToString()); pos.AddToClassList("auc-pos"); pos.AddToClassList(PosClass(p.Position)); pos.style.marginLeft = 12; top.Add(pos);
            top.Add(Muted($"  {p.Age} yrs · ")); top.Add(Flags.Icon(p.Nation)); top.Add(Muted($" {p.Nation} · {from?.Name ?? "Free agent"}"));
            var spacer = new VisualElement(); spacer.style.flexGrow = 1; top.Add(spacer);
            top.Add(PatienceBar(n));                                   // sağda: temsilcinin sabrı (yeşil → turuncu → kırmızı)
            body.Add(top);
            var stats = new VisualElement(); stats.AddToClassList("row"); stats.style.marginTop = 4; stats.style.alignItems = Align.Center;
            var (caLo, caHi) = Knowledge.CaRange(World, club, p); var (paLo, paHi) = Knowledge.PaRange(World, club, p);
            stats.Add(Muted("CA ")); stats.Add(MakeStars(caLo, false, 12, caHi)); stats.Add(Muted("   PA ")); stats.Add(MakeStars(paLo, true, 12, paHi));
            stats.Add(Muted($"   ·   market value {Money.Format(p.Value)}   ·   expected wage ≈ {Money.Format(Core.Rating.WageModel.Estimate(p))} p/a"));
            body.Add(stats);

            if (!string.IsNullOrEmpty(n.LastResponse)) body.Add(ResponseBanner(n, p, from));

            if (open)
            {
                long defFee = n.CounterFee > 0 ? n.CounterFee : n.Round > 0 ? n.LastFee : p.Value;
                long defWage = n.CounterWage > 0 ? n.CounterWage : n.Round > 0 ? n.LastWage : Core.Rating.WageModel.Estimate(p);
                // Tek satır, sarmasız: Fee · Wage · TOTAL (anlık; aşımda kırmızı, gönderme kapalı) · USE TERMS/COUNTER · SEND OFFER · DROP
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("neg-actions");
                row.Add(new Label("Fee €") { pickingMode = PickingMode.Ignore });
                var fee = new TextField { value = string.IsNullOrEmpty(_fee) ? MoneyText(defFee) : _fee, tooltip = "e.g. 3.1M or 540K (no suffix = millions)" }; fee.AddToClassList("draft-search"); fee.AddToClassList("range"); fee.style.width = 84;
                row.Add(fee);
                row.Add(new Label("  Wage € p/a") { pickingMode = PickingMode.Ignore });
                var wage = new TextField { value = string.IsNullOrEmpty(_wage) ? MoneyText(defWage) : _wage, tooltip = "e.g. 540K or 1.2M (no suffix: 300 = 300K, 1.2 = 1.2M)" }; wage.AddToClassList("draft-search"); wage.AddToClassList("range"); wage.style.width = 84;
                row.Add(wage);
                var tot = new VisualElement(); tot.AddToClassList("neg-total");
                var totTitle = new Label("TOTAL"); totTitle.AddToClassList("neg-total-title"); tot.Add(totTitle);
                var totVal = new Label(); totVal.AddToClassList("neg-total-value"); tot.Add(totVal);
                var totNote = new Label(); totNote.AddToClassList("neg-total-note"); tot.Add(totNote);
                row.Add(tot);
                Button send = null;
                void UpdateTotal()
                {
                    long f = ParseMoney(fee.value), wg = ParseWage(wage.value), total = f + wg, budget = club.TransferBudget;
                    bool over = total > budget;
                    totVal.text = Money.Format(total); totVal.style.color = over ? AttrLow : AttrHigh;
                    totNote.text = over ? $"over by {Money.Format(total - budget)}" : $"left {Money.Format(budget - total)}";
                    totNote.style.color = over ? AttrLow : new UnityEngine.Color(0.59f, 0.6f, 0.66f);
                    send?.SetEnabled(!over);
                }
                fee.RegisterValueChangedCallback(e => { _fee = e.newValue; UpdateTotal(); });
                wage.RegisterValueChangedCallback(e => { _wage = e.newValue; UpdateTotal(); });
                if (n.CounterFee > 0 || n.CounterWage > 0)
                {
                    var acc = new Button(() => { _fee = MoneyText(defFee); _wage = MoneyText(defWage); fee.SetValueWithoutNotify(_fee); wage.SetValueWithoutNotify(_wage); UpdateTotal(); }) { text = n.Round == 0 ? "USE TERMS" : "USE COUNTER", tooltip = "Fill the boxes with what they ask" };
                    acc.AddToClassList("tool-btn"); acc.style.marginLeft = 10; row.Add(acc);
                }
                send = new Button(() =>
                {
                    long f = ParseMoney(fee.value), wg = ParseWage(wage.value);
                    var r = Boot.Send(new NegotiateOfferCommand { PlayerId = p.Id, Fee = f, Wage = wg });
                    if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
                    _fee = ""; _wage = "";
                    UIShell.Instance.Rebuild(); UIShell.Instance.RefreshTopbarPublic();
                }) { text = "SEND OFFER  ▶" };
                send.AddToClassList("setup-btn"); send.AddToClassList("compact"); send.style.marginLeft = 10; row.Add(send);
                var drop = new Button(() => { var r = Boot.Send(new NegotiateDropCommand { PlayerId = p.Id }); if (!r.Ok) UIShell.Instance.Toast(r.Message); _selected = -1; UIShell.Instance.Rebuild(); }) { text = "DROP", tooltip = "Give up on this player (he stays available in the transfer window)" };
                drop.AddToClassList("tool-btn"); drop.AddToClassList("danger"); drop.style.marginLeft = 6; row.Add(drop);
                body.Add(row);
                UpdateTotal();
                // Açıklama satırı yok (yer kazancı); kurallar kutu ipuçlarında ve gelen kutusundaki draft mesajında
                fee.tooltip = "Fee to the club. No suffix = millions (3.1 = €3.1M), or 540K. The club never walks away: it rejects what it doesn't like and repeats its price (a little lower each round); meeting it always closes the club's side.";
                wage.tooltip = "Annual wage to the player. 300 = €300K, 1.2 = €1.2M, or 540K / 1.2M. Lowballing and repeating the same wage drain the agent's patience — at zero he walks for good; an insulting wage ends it at once. Once the wage is agreed, patience no longer drops.";
            }
            else
            {
                // Kapanmış konuşma: aynı yükseklikte şerit (kart boyu sabit kalsın) — sonuç + NEXT TARGET
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("neg-actions");
                string done = n.Status == NegotiationStatus.Agreed ? $"✓ Signed in round {n.Round}: {Money.Format(n.LastFee)} + {Money.Format(n.LastWage)} p/a  =  {Money.Format(n.LastFee + n.LastWage)}"
                            : n.Status == NegotiationStatus.WalkedAway ? $"✗ Talks ended in round {n.Round} — he will not negotiate with you again."
                            : n.Status == NegotiationStatus.Dropped ? "You dropped this target." : "You have finished negotiating.";
                var dl = Muted(done); dl.style.flexShrink = 1; dl.style.overflow = Overflow.Hidden; dl.style.whiteSpace = WhiteSpace.NoWrap; dl.style.textOverflow = TextOverflow.Ellipsis; row.Add(dl);
                var sp = new VisualElement(); sp.style.flexGrow = 1; row.Add(sp);
                int nextId = st.Wish.Where(id => id != _selected).DefaultIfEmpty(-1).First();
                if (!st.NegotiationDone && nextId >= 0)
                {
                    var next = new Button(() => { _selected = nextId; UIShell.Instance.Rebuild(); }) { text = "NEXT TARGET  ▶" };
                    next.AddToClassList("setup-btn"); next.AddToClassList("compact"); row.Add(next);
                }
                else if (!st.NegotiationDone) row.Add(Muted("No targets left — press FINISH NEGOTIATIONS on the right."));
                body.Add(row);
            }
            return w;
        }

        /// <summary>Sabır çubuğu: puan 0–100, yeşil (>50) → turuncu (>25) → kırmızı; altında durum sözcüğü.</summary>
        private static VisualElement PatienceBar(Negotiation n)
        {
            var box = new VisualElement(); box.AddToClassList("mood");
            var head = new VisualElement(); head.AddToClassList("mood-head");
            var title = new Label("MANAGER'S PATIENCE"); title.AddToClassList("mood-label"); head.Add(title);
            string word = n.Status == NegotiationStatus.WalkedAway ? "GONE" : n.Status == NegotiationStatus.Agreed ? "SIGNED" : n.Round == 0 ? "FRESH" : n.MoodLevel == 2 ? "CALM" : n.MoodLevel == 1 ? "UNEASY" : "FUMING";
            string lvl = n.Status == NegotiationStatus.WalkedAway ? "bad" : n.MoodLevel == 2 ? "good" : n.MoodLevel == 1 ? "warn" : "bad";
            var state = new Label(word); state.AddToClassList("mood-label"); state.AddToClassList("mood-state"); state.AddToClassList(lvl); head.Add(state);
            box.Add(head);
            var track = new VisualElement(); track.AddToClassList("mood-track");
            var fill = new VisualElement(); fill.AddToClassList("mood-fill"); fill.AddToClassList(lvl);
            fill.style.width = new Length(Math.Max(0, Math.Min(100, n.Status == NegotiationStatus.WalkedAway ? 0 : n.Mood)), LengthUnit.Percent);
            track.Add(fill); box.Add(track);
            return box;
        }

        /// <summary>Yanıt paneli: durum etiketi (COUNTER-OFFER / DEAL AGREED / TALKS OVER) + renkli ana cümle + kulüp / oyuncu çipleri + tur bilgisi.</summary>
        private static VisualElement ResponseBanner(Negotiation n, Player p, Club from)
        {
            string kind = n.Status == NegotiationStatus.Agreed ? "deal" : n.Status == NegotiationStatus.WalkedAway ? "over" : n.Status == NegotiationStatus.Dropped ? "dropped" : n.Round == 0 ? "open" : "counter";
            string tagText = kind == "deal" ? "DEAL AGREED" : kind == "over" ? "TALKS OVER" : kind == "dropped" ? "DROPPED" : kind == "open" ? "THEIR TERMS" : "COUNTER-OFFER";
            var box = new VisualElement(); box.AddToClassList("neg-banner"); box.AddToClassList(kind);
            var line = new VisualElement(); line.AddToClassList("row"); line.style.alignItems = Align.Center;
            var tag = new Label(tagText); tag.AddToClassList("neg-tag"); tag.AddToClassList(kind); line.Add(tag);
            // Açılış şartları: cümle yok, etiket + çipler tek satırda (kompakt). Sonraki turlarda: cümle, altında çipler ve tur bilgisi.
            if (kind != "open") { var text = new Label(n.LastResponse); text.AddToClassList("neg-text"); text.AddToClassList(kind); line.Add(text); }
            VisualElement chips = null;
            if (kind != "dropped" && (!string.IsNullOrEmpty(n.ClubLine) || !string.IsNullOrEmpty(n.PlayerLine)))
            {
                chips = new VisualElement(); chips.AddToClassList("neg-chips");
                if (!string.IsNullOrEmpty(n.ClubLine)) chips.Add(Chip("CLUB · " + (from?.Name ?? "AGENT").ToUpperInvariant(), n.ClubLine, n.ClubAgreed ? "ok" : kind == "over" ? "no" : "ask"));
                if (!string.IsNullOrEmpty(n.PlayerLine)) chips.Add(Chip("PLAYER · " + Surname(p.Name).ToUpperInvariant(), n.PlayerLine, n.PlayerAgreed ? "ok" : kind == "over" ? "no" : "ask"));
            }
            if (kind == "open" && chips != null) { chips.style.marginTop = 0; line.Add(chips); }
            box.Add(line);
            if (kind != "open" && chips != null) box.Add(chips);
            // Alt bilgi satırı her durumda (panel yüksekliği sabit kalsın)
            string infoText = kind == "open" ? "No offer yet · their terms are the sure thing; anything below is a gamble on luck and patience"
                            : kind == "counter" ? $"Round {n.Round} · your last offer {Money.Format(n.LastFee)} + {Money.Format(n.LastWage)} p/a  =  {Money.Format(n.LastFee + n.LastWage)}"
                            : kind == "deal" ? $"Round {n.Round} · {Money.Format(n.LastFee)} to the club + {Money.Format(n.LastWage)} p/a to the player  =  {Money.Format(n.LastFee + n.LastWage)} — {Surname(p.Name)} is in your squad."
                            : kind == "over" ? $"Round {n.Round} · your last offer {Money.Format(n.LastFee)} + {Money.Format(n.LastWage)} p/a — he is off your list for good."
                            : "Removed from your list.";
            var info = Muted(infoText); info.style.marginTop = 4; info.style.fontSize = 11; info.style.whiteSpace = WhiteSpace.NoWrap; info.style.overflow = Overflow.Hidden; info.style.textOverflow = TextOverflow.Ellipsis; box.Add(info);
            return box;
        }

        private static VisualElement Chip(string who, string text, string cls)
        {
            var c = new VisualElement(); c.AddToClassList("neg-chip"); c.AddToClassList(cls);
            var w = new Label(who); w.AddToClassList("neg-chip-who"); c.Add(w);
            var t = new Label(text); t.AddToClassList("neg-chip-text"); c.Add(t);
            return c;
        }
        private static string Surname(string name) { int i = name.LastIndexOf(' '); return i < 0 ? name : name.Substring(i + 1); }

        // ---------- Liste ----------
        private VisualElement ListPanel(DraftSeatState st, int seat)
        {
            var w = Widget("MY TARGETS", out var body, 1f); w.style.marginTop = 8; w.style.minHeight = 140;
            body.style.flexGrow = 1; body.style.minHeight = 0;
            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.style.flexGrow = 1; scroll.style.minHeight = 0;
            var hdr = new VisualElement(); hdr.AddToClassList("row"); hdr.AddToClassList("auc-row"); hdr.AddToClassList("auc-hdr");
            hdr.Add(Cell("PLAYER", "auc-name")); hdr.Add(Cell("POS", "auc-pos")); hdr.Add(Cell("AGE", "auc-age")); hdr.Add(Cell("NAT", "auc-nat")); hdr.Add(Cell("VALUE", "auc-num")); hdr.Add(Cell("EXP. WAGE", "auc-num")); hdr.Add(Cell("CLUB", "auc-club")); hdr.Add(Cell("STATUS", "auc-act"));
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
                row.Add(NatCell(p.Nation));
                row.Add(Cell(Money.Format(p.Value), "auc-num"));
                row.Add(Cell(Money.Format(Core.Rating.WageModel.Estimate(p)), "auc-num"));
                row.Add(Cell(p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).Name : "Free agent", "auc-club"));
                string status = n == null ? "not contacted" : n.Round == 0 ? $"their terms: {Money.Format(n.CounterFee)} + {Money.Format(n.CounterWage)} p/a" : n.Status switch
                {
                    NegotiationStatus.Agreed => $"✓ signed {Money.Format(n.LastFee)} + {Money.Format(n.LastWage)} p/a",
                    NegotiationStatus.WalkedAway => "✗ walked away",
                    NegotiationStatus.Dropped => "dropped",
                    _ => $"round {n.Round}: " + (n.CounterFee > 0 ? $"club wants {Money.Format(n.CounterFee)}" : "fee ok") + " · " + (n.CounterWage > 0 ? $"player asks {Money.Format(n.CounterWage)}" : "wage ok") + $" · patience {n.Mood}%",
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
        private static VisualElement NatCell(string nation) { var v = Flags.WithName(nation, "auc-cell"); v.AddToClassList("auc-nat"); return v; }

        // ---------- Sağ ----------
        private VisualElement SummaryPanel(DraftSeatState st, int seat)
        {
            var club = MyClub; var d = World.Draft;
            var w = Widget("MY DRAFT", out var body, 0f);
            w.style.width = 300; w.style.flexShrink = 0; w.style.flexGrow = 1;
            var mine = d.Transfers.Where(t => t.Seat == seat).ToList();
            var squad = World.PlayersOf(club).ToList();
            body.Add(Line($"Squad: {squad.Count} players", "hdr-strong"));
            body.Add(Line($"Signed at auction: {mine.Count(t => t.Auction)}  ·  by negotiation: {mine.Count(t => !t.Auction)}  ·  targets left: {st.Wish.Count}  ·  walked away: {st.Negotiations.Values.Count(n => n.Status == NegotiationStatus.WalkedAway)}", "muted"));
            // Bütçe çubuğu: harcanan bonservis + kadronun yıllık maaşı + kalan (draft ekranıyla aynı görsel); bütçe = başlangıç transfer bütçesi
            long spent = mine.Sum(t => t.Fee), wages = squad.Sum(p => p.Wage);
            body.Add(BudgetBar(spent, wages, club.TransferBudget + spent));
            body.Add(PositionTiles(squad));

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
