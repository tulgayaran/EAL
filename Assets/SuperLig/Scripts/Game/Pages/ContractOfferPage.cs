using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using SuperLig.Core.Sim;
using UnityEngine.UIElements;
using Position = SuperLig.Core.Model.Position;   // UIElements.Position ile çakışmayı önler

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// SÖZLEŞME sayfası (FM "Contract Offer" düzeni; tasarım §9 "Sözleşme ekranı"). Gelen kutusundaki "Contract talks" mesajından (GO TO CONTRACT), oyuncu sayfasının Contract sekmesinden
    /// (CONTRACT TALKS; serbest oyuncuda MAKE AN OFFER) ya da Transfers › Transfer Activity satırından açılır; "‹" ile geri.
    /// Sol sütun: oyuncu kartı ve anlaşma kutusu (kulüple anlaşılan bonservis, transfer bütçesi, maaş yükü).
    /// Sağ (CONTRACT OFFER penceresi): yanıt şeridi — sağ ucunda oyuncunun menajerinin sabır çubuğu (AGENT'S PATIENCE); CONTRACT — Wage, Contract Length, Signing On Fee, Agent Fee;
    /// BONUSES ve CLAUSES ("+ ADD BONUS" / "+ ADD CLAUSE" listesinden eklenen kalemler; her kalemin kutuları ve ✕'i). Her tutar ve sayı kutusunun iki yanında − / + düğmesi vardır
    /// (MoneyStepper / IntStepper; adımlar GameConfig.ContractOfferSteps — kutuya elle de yazılır); altında ON CONFIRMATION (garanti bonservis + imza parası + menajer ücreti: transferi onaylarken transfer bütçesinden ayrılacak tutar — imzada bütçe aranmaz; bütçeyi aşıyorsa kırmızı) / JOINS özeti ve düğmeler:
    /// ACCEPT TERMS (menajerin masadaki şartları; kutular değiştirilince kapanır), MAKE OFFER, WITHDRAW. Görüşme açılınca kutular menajerin istediği şartlarla dolar; karşı teklifte değişen satır vurgulanır.
    /// Yanıt anında gelir (sayfa açık kalır). Oyuncunun menajeri karşı teklifinde kendi ücretini indirebilir, kalemlerimi pazarlık edebilir ya da kendi kalemini ekleyebilir (vurgulu satır;
    /// ipucunda "Added by his agent" ya da kendi teklifim).
    /// İmzadan sonra şerit AWAITING CONFIRMATION olur: para ayrılmamıştır, oyuncu gelmemiştir — transferin onayı (ACCEPT / DELAY / CANCEL) gelen kutusundaki soruyla verilir (tasarım §9 "Transferin onayı");
    /// onaylanınca DEAL AGREED ve katılım günü, iptal edilince CANCELLED.
    /// Komutlar: ContractOfferCommand (teklif, menajerin şartlarını kabul), TransferWithdrawCommand.
    /// </summary>
    public sealed class ContractOfferPage : Page
    {
        private readonly Player _p;
        private ContractOffer _draft;     // düzenlenen şartlar
        private string _draftKey;         // taslağın ait olduğu tur (tur değişince taslak menajerin yeni şartlarıyla yenilenir)

        public ContractOfferPage(Player p) { _p = p; }

        public override string Id => "contract-offer";
        public override string Title => "Contract Offer";
        public override string Icon => "⇄";

        public override VisualElement Build(string tab)
        {
            var my = MyClub;
            var deal = my == null ? null : Session.GetDeal(Boot.LocalSeat, _p.Id);
            var n = deal?.Talks;
            var bid = deal != null && deal.BidId != 0 ? Session.GetBid(deal.BidId) : null;
            var seller = deal != null && deal.SellerClubId.HasValue ? World.GetClub(deal.SellerClubId.Value) : null;
            bool open = deal != null && n != null && deal.Status == DealStatus.Talks && n.Status == NegotiationStatus.Open;

            var scroll = new ScrollView(ScrollViewMode.Vertical); scroll.AddToClassList("page");
            var root = scroll.contentContainer;

            // --- Başlık: geri, kulübün amblemi, oyuncu adı ---
            var head = new VisualElement(); head.AddToClassList("row"); head.AddToClassList("player-head");
            var back = new Button(() => UIShell.Instance.Back()) { text = "‹", tooltip = "Back" }; back.AddToClassList("back-btn"); head.Add(back);
            if (my != null) { var badge = ClubLogos.Badge(my, 72, 21); badge.style.marginRight = 14; badge.style.alignSelf = Align.Center; head.Add(badge); }
            var titles = new VisualElement();
            var name = new Label(_p.Name); name.AddToClassList("player-name"); titles.Add(name);
            bool renewal = deal != null && deal.Renewal, preContract = deal != null && deal.PreContract;   // yenileme: kendi oyuncum, anlaşınca hemen geçerli · ön sözleşme: bedelsiz, sözleşmesi bitince katılır
            var sub = new Label(deal == null ? "Contract offer" : renewal ? "New contract" : preContract ? $"Pre-contract · {seller?.DisplayName} · joins when his contract runs out" : seller != null ? $"Contract offer · fee agreed with {seller.DisplayName}" : "Contract offer · free agent"); sub.AddToClassList("player-sub"); titles.Add(sub);
            head.Add(titles);
            root.Add(head);

            // --- Gösterilecek şartlar ---
            ContractOffer terms = null, compare = null; bool editable = false;
            if (deal != null && n != null)
            {
                if (open)
                {
                    string key = $"{deal.Id}:{n.Round}";
                    if (_draft == null || _draftKey != key) { _draft = (deal.Counter ?? deal.Offer ?? new ContractOffer { Wage = n.CounterWage }).Clone(); _draftKey = key; }   // menajerin masadaki şartları
                    terms = _draft; editable = true;
                    compare = deal.Counter != null ? deal.Offer : null;
                }
                else terms = deal.Agreed ?? deal.Offer ?? deal.Counter;
            }

            var offer = Widget($"CONTRACT OFFER · {_p.Name.ToUpperInvariant()}", out var ob, 1f);
            if (deal != null && n != null) ob.Add(Banner(deal, n, my));

            long fee = bid?.Agreed != null ? bid.Agreed.Guaranteed : 0;   // kulüple anlaşılan garanti bonservis (peşin + taksitler)
            Label sVal = null, sNote = null; Button accept = null;
            Action refresh = () =>
            {
                if (terms == null || sVal == null) return;
                accept?.SetEnabled(deal.Counter != null && ContractAi.Describe(terms, true) == ContractAi.Describe(deal.Counter, true));   // şartları değiştirdiysem menajerin şartlarını kabul kapalı: teklif gönderilir
                long due = fee + Math.Max(0, terms.SigningFee) + Math.Max(0, terms.AgentFee);
                sVal.text = Money.Format(due);
                if (!open || my == null) { sNote.text = ""; return; }
                bool over = due > my.TransferBudget;
                sVal.style.color = over ? AttrLow : AttrHigh;
                sNote.text = over ? $"over by {Money.Format(due - my.TransferBudget)}" : $"left {Money.Format(my.TransferBudget - due)}";
                sNote.style.color = over ? AttrLow : new UnityEngine.Color(0.59f, 0.6f, 0.66f);
            };

            if (terms == null) ob.Add(Muted("No contract talks with this player."));
            else
            {
                ob.Add(TermsView(terms, editable, compare, compare != null ? deal.Counter : null, my, refresh));

                // Özet: onay günü transfer bütçesinden ayrılacak tutar (garanti bonservis + imza parası + menajer ücreti; imzada bütçe aranmaz) · katılım günü
                var sum = new VisualElement(); sum.AddToClassList("row"); sum.AddToClassList("bid-sum");
                var sBox = SumBox(renewal ? "ON SIGNING" : "ON CONFIRMATION", out sVal, out sNote); sBox.style.marginLeft = 0; sBox.tooltip = renewal ? "Signing-on fee and agent fee — paid from your transfer budget when he signs" : "Fee, signing-on fee and agent fee — set aside from your transfer budget when you confirm the transfer"; sum.Add(sBox);
                var tw = World.Calendar.TransferWindow(World.Calendar.Today);
                var jBox = SumBox(renewal ? "STARTS" : "JOINS", out var jVal, out _); jVal.style.width = StyleKeyword.Auto;
                jVal.text = renewal ? "on signing" : deal.Status == DealStatus.Completed ? "joined" : deal.CompletesOn.HasValue ? deal.CompletesOn.Value.ToString("d MMMM yyyy", Ui)
                    : preContract && Session.PreContractOpen(_p) ? World.SeasonStartDate.AddYears(1).ToString("d MMMM yyyy", Ui) : tw.open ? "once confirmed" : Session.NextWindowOpening().ToString("d MMMM yyyy", Ui);   // pencere kapalı: sıradaki açılış; ön sözleşme: sözleşmesi bitince
                sum.Add(jBox);
                ob.Add(sum);
            }

            // --- Düğmeler ---
            if (open)
            {
                var act = new VisualElement(); act.AddToClassList("row"); act.AddToClassList("neg-actions"); act.AddToClassList("bid-actions");
                act.Add(Grow());
                if (deal.Counter != null) { accept = Primary("ACCEPT TERMS", () => Send(new ContractOfferCommand { PlayerId = _p.Id, AcceptCounter = true })); accept.tooltip = "Sign on his agent's terms as they stand"; act.Add(accept); }
                var make = deal.Counter != null ? Tool("MAKE OFFER  ▶", () => Send(new ContractOfferCommand { PlayerId = _p.Id, Terms = _draft.Clone() }))
                                                : Primary("MAKE OFFER  ▶", () => Send(new ContractOfferCommand { PlayerId = _p.Id, Terms = _draft.Clone() }));
                act.Add(make);
                act.Add(Tool("WITHDRAW", () =>
                {
                    var r = Boot.Send(new TransferWithdrawCommand { PlayerId = _p.Id });
                    UIShell.Instance.Toast(r.Message);
                    if (!r.Ok) return;
                    _draftKey = null; UIShell.Instance.Back(); UIShell.Instance.RefreshTopbarPublic();
                }, danger: true));
                ob.Add(act);
            }
            refresh();

            // --- Sol sütun: oyuncu kartı + anlaşma ---
            var left = Stack(0f, PlayerCard(my), DealCard(my, bid, seller));
            left.style.width = 300; left.style.flexShrink = 0;
            root.Add(Row(left, offer));
            return scroll;
        }

        /// <summary>Komutu gönderir; yanıt (karşı teklif, imza, kopma) yanıt şeridinde görünür — sayfa açık kalır. Reddedilen komutun sebebi bildirimde.</summary>
        private void Send(Command cmd)
        {
            var r = Boot.Send(cmd);
            if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
            _draftKey = null;
            { var after = Session.GetDeal(Boot.LocalSeat, _p.Id); if (after != null && after.Renewal && after.Status == DealStatus.Completed) { UIShell.Instance.Toast(r.Message); UIShell.Instance.RefreshTopbarPublic(); UIShell.Instance.Back(); return; } }   // yenileme imzalandı: yeni sözleşme yürürlükte, sayfa kapanır
            UIShell.Instance.Rebuild(); UIShell.Instance.RefreshTopbarPublic();
        }

        private static Button Primary(string text, Action click) { var b = new Button(click) { text = text }; b.AddToClassList("setup-btn"); b.AddToClassList("compact"); b.style.marginLeft = 8; return b; }
        private static Button Tool(string text, Action click, bool danger = false) { var b = new Button(click) { text = text }; b.AddToClassList("tool-btn"); if (danger) b.AddToClassList("danger"); b.style.marginLeft = 8; return b; }

        /// <summary>Yanıt şeridi: durum etiketi + oyuncunun menajerinin son yanıtı; sağ uçta menajerin sabır çubuğu.</summary>
        private VisualElement Banner(TransferDeal deal, Negotiation n, Club my)
        {
            string kind, tag, text = n.LastResponse;
            switch (deal.Status)
            {
                case DealStatus.Talks:
                    if (n.Round == 0) { kind = "counter"; tag = "THEIR TERMS"; }
                    else { kind = "counter"; tag = ContractAi.AtFloor(n) ? "FINAL TERMS" : "COUNTER-OFFER"; }
                    break;
                case DealStatus.Agreed when !deal.Confirmed:   // sözleşme imzalandı, transfer onayımı bekliyor (soru gelen kutusunda)
                    kind = "counter"; tag = "AWAITING CONFIRMATION"; text = Session.ConfirmDue(deal) ? "Accept, delay or cancel the transfer in your inbox." : "Contract agreed — you will be asked to confirm the transfer.";
                    if (Session.Deciding(deal))   // oyuncunun seçimi: başka kulüplerle de anlaştı, karar günü seçecek
                    { tag = "PLAYER DECIDING"; text = $"{string.Join(", ", Session.ChoiceRivals(deal).Select(c => c.DisplayName))} also want him — he decides on {deal.ConfirmOn?.ToString("d MMMM", Ui)}."; }
                    break;
                case DealStatus.Agreed: kind = "deal"; tag = "DEAL AGREED"; text = $"Joins {my?.DisplayName} on {deal.CompletesOn?.ToString("d MMMM yyyy", Ui)}."; break;
                case DealStatus.Completed: kind = "deal"; tag = "SIGNED"; text = deal.Renewal ? $"New contract signed on {deal.CompletesOn?.ToString("d MMMM yyyy", Ui)}." : $"Joined {my?.DisplayName} on {deal.CompletesOn?.ToString("d MMMM yyyy", Ui)}."; break;
                case DealStatus.Failed: kind = "over"; tag = "TALKS OVER"; break;
                default:
                    if (deal.CalledOff) { kind = "over"; tag = "CANCELLED"; text = "You called the transfer off."; break; }
                    kind = "dropped"; tag = n.Status == NegotiationStatus.Dropped ? "WITHDRAWN" : "OFF";
                    text = n.Status == NegotiationStatus.Dropped ? "You walked away from the talks." : "He agreed terms with another club.";
                    break;
            }
            var box = new VisualElement(); box.AddToClassList("row"); box.AddToClassList("bid-banner"); box.AddToClassList(kind);
            var t = new Label(tag); t.AddToClassList("neg-tag"); t.AddToClassList(kind); box.Add(t);
            if (!string.IsNullOrEmpty(text)) { var l = new Label(ClubNames.Shorten(World, text)); l.AddToClassList("bid-banner-text"); box.Add(l); } else box.Add(Grow());
            box.Add(NegotiationPage.PatienceBar(n, "AGENT'S PATIENCE"));
            return box;
        }

        private static VisualElement SumBox(string title, out Label value, out Label note)
        {
            var box = new VisualElement(); box.AddToClassList("neg-total");
            var t = new Label(title); t.AddToClassList("neg-total-title"); box.Add(t);
            value = new Label(); value.AddToClassList("neg-total-value"); box.Add(value);
            note = new Label(); note.AddToClassList("neg-total-note"); box.Add(note);
            return box;
        }

        // ---------- Şartlar ----------

        /// <summary>Şartların gövdesi: CONTRACT (maaş, süre, imza parası, menajer ücreti), BONUSES ve CLAUSES bölümleri. editable: kutular, − / + ve "+ ADD" listeleri açık;
        /// compare: son teklifim, counter: menajerin karşı teklifi — karşı teklifte değişen ya da menajerin eklediği satır vurgulanır (sonradan benim eklediğim kalem vurgulanmaz).</summary>
        private VisualElement TermsView(ContractOffer t, bool editable, ContractOffer compare, ContractOffer counter, Club my, Action changed)
        {
            var box = new VisualElement(); box.AddToClassList("bid-terms");
            var c = GameConfig.Current;
            int maxYears = Math.Max(1, c.ContractYearsMax);
            Func<long> feeStep = () => Step(Math.Max(c.WageMin, t.Wage), 0, 5, c.ContractFeeStep);   // imza parası ve menajer ücreti: o anki maaşa göre
            var liveDeal = Session.GetDeal(Boot.LocalSeat, _p.Id);
            int joinYear = liveDeal != null && liveDeal.Renewal ? World.SeasonYear : liveDeal != null && liveDeal.Active && liveDeal.PreContract && Session.PreContractOpen(_p) ? World.SeasonYear + 1 : World.SeasonYearOf(Session.TransferJoinDate());   // sözleşme yılı katılım gününün sezonundan sayılır (yenileme: bugün · ön sözleşme: sıradaki sezon · pencere kapalıysa sıradaki açılış)
            string Until(int years) => "until June " + (joinYear + years);
            string YearsText(int years) => years == 1 ? "1 year" : years + " years";

            box.Add(Section("CONTRACT", null));

            // Wage
            var wr = ItemRow("Wage", compare != null && compare.Wage != t.Wage ? "You offered " + WageModel.Annual(compare.Wage) : null);
            if (editable)
            {
                TextField wb = null; Label wk = null;
                Action<long> setWage = v => { t.Wage = Math.Max(0, v); wk.text = t.Wage > 0 ? WageModel.Weekly(t.Wage) : ""; changed(); };
                wr.Add(StepButton("−", () => { setWage(t.Wage - WageModel.Step); wb.SetValueWithoutNotify(BoxText(t.Wage)); }));
                wb = MoneyBox(t.Wage, 96, v => setWage(v), ParseWage); wb.tooltip = "Annual wage. 300 = €300K, 1.2 = €1.2M, or 540K / 1.2M"; wr.Add(wb);
                wr.Add(StepButton("+", () => { setWage(t.Wage + WageModel.Step); wb.SetValueWithoutNotify(BoxText(t.Wage)); }));
                wr.Add(Txt("per year"));
                wk = Txt(t.Wage > 0 ? WageModel.Weekly(t.Wage) : ""); wr.Add(wk);
            }
            else { wr.Add(Val(WageModel.Annual(t.Wage))); wr.Add(Txt(WageModel.Weekly(t.Wage))); }
            box.Add(wr);

            // Contract Length
            var yr = ItemRow("Contract Length", compare != null && compare.Years != t.Years ? "You offered " + YearsText(compare.Years) : null);
            if (editable)
            {
                Label yv = null, yu = null;
                Action<int> setYears = v => { t.Years = Math.Max(1, Math.Min(maxYears, v)); yv.text = YearsText(t.Years); yu.text = Until(t.Years); changed(); };
                yr.Add(StepButton("−", () => setYears(t.Years - 1)));
                yv = Val(YearsText(t.Years)); yv.style.width = 96; yv.style.unityTextAlign = UnityEngine.TextAnchor.MiddleCenter; yv.style.marginRight = 0; yr.Add(yv);
                yr.Add(StepButton("+", () => setYears(t.Years + 1)));
                yu = Txt(Until(t.Years)); yr.Add(yu);
            }
            else { yr.Add(Val(YearsText(t.Years))); yr.Add(Txt(Until(t.Years))); }
            box.Add(yr);

            // Signing On Fee
            var sr = ItemRow("Signing On Fee", compare != null && compare.SigningFee != t.SigningFee ? "You offered " + Money.Format(compare.SigningFee) : null);
            if (editable)
            {
                var sb = MoneyStepper(sr, t.SigningFee, 96, v => { t.SigningFee = v; changed(); }, ParseWage, feeStep); sb.tooltip = "Paid to the player once, when he joins — from your transfer budget. 300 = €300K, 1.2 = €1.2M";
                sr.Add(Txt("once, to the player"));
            }
            else sr.Add(Val(t.SigningFee > 0 ? Money.Format(t.SigningFee) : "—"));
            box.Add(sr);

            // Agent Fee
            var ar = ItemRow("Agent Fee", compare != null && compare.AgentFee != t.AgentFee ? "You offered " + Money.Format(compare.AgentFee) : null);
            if (editable)
            {
                var ab = MoneyStepper(ar, t.AgentFee, 96, v => { t.AgentFee = v; changed(); }, ParseWage, feeStep); ab.tooltip = "Paid to his agent once, when he joins — from your transfer budget. 300 = €300K, 1.2 = €1.2M";
                ar.Add(Txt("once, to his agent"));
            }
            else ar.Add(Val(t.AgentFee > 0 ? Money.Format(t.AgentFee) : "—"));
            box.Add(ar);

            foreach (var (title, kinds, add) in new[] { ("BONUSES", ContractAi.BonusKinds, "+ ADD BONUS"), ("CLAUSES", ContractAi.ClauseKinds, "+ ADD CLAUSE") })
            {
                box.Add(Section(title, editable ? AddMenu(add, t, kinds, my) : null));
                var items = t.Items.Where(i => kinds.Contains(i.Kind)).OrderBy(i => (int)i.Kind).ToList();
                if (items.Count == 0) { var none = Muted("None"); none.AddToClassList("bid-none"); box.Add(none); }
                foreach (var it in items)
                {
                    var was = compare?.Find(it.Kind); var theirs = counter?.Find(it.Kind);
                    string note = theirs == null ? null : was == null ? "Added by his agent" : ContractAi.Describe(was) != ContractAi.Describe(theirs) ? "You offered " + ContractAi.Describe(was) : null;
                    var row = ItemRow(ContractAi.Label(it.Kind), note);
                    if (editable)
                    {
                        Editors(row, it, t, my, changed);
                        row.Add(Grow());
                        var item = it;
                        var rm = new Button(() => { t.Items.Remove(item); UIShell.Instance.Rebuild(); }) { text = "✕", tooltip = "Remove" }; rm.AddToClassList("tool-btn"); rm.AddToClassList("bid-step"); row.Add(rm);
                    }
                    else row.Add(Val(ContractAi.Describe(it)));
                    box.Add(row);
                }
            }
            return box;
        }

        private static VisualElement Section(string title, VisualElement right)
        {
            var r = new VisualElement(); r.AddToClassList("row"); r.AddToClassList("bid-section");
            var l = new Label(title); l.AddToClassList("bid-section-title"); r.Add(l);
            r.Add(Grow());
            if (right != null) r.Add(right);
            return r;
        }

        private static VisualElement ItemRow(string title, string note)
        {
            var r = new VisualElement(); r.AddToClassList("row"); r.AddToClassList("bid-row");
            var l = new Label(title); l.AddToClassList("bid-row-title"); r.Add(l);
            if (note != null) { r.AddToClassList("changed"); r.tooltip = note; }
            return r;
        }

        private static VisualElement Grow() { var s = new VisualElement(); s.AddToClassList("grow"); return s; }
        private static Label Txt(string text) { var l = new Label(text); l.AddToClassList("bid-txt"); return l; }
        private static Label Val(string text) { var l = new Label(text); l.AddToClassList("bid-val"); return l; }
        private static Button StepButton(string text, Action click) { var b = new Button(click) { text = text }; b.AddToClassList("tool-btn"); b.AddToClassList("bid-step"); return b; }

        /// <summary>Tutar kutusunun yazısı: sıfır boş görünür.</summary>
        private static string BoxText(long v) => v > 0 ? MoneyText(v) : "";

        private static TextField MoneyBox(long value, float width, Action<long> set, Func<string, long> parse)
        {
            var f = new TextField { value = BoxText(value) }; f.AddToClassList("draft-search"); f.AddToClassList("range"); f.AddToClassList("bid-box"); f.style.width = width;
            f.RegisterValueChangedCallback(e => set(parse(e.newValue)));
            return f;
        }

        private static TextField IntBox(int value, Action<int> set)
        {
            var f = new TextField { value = value.ToString() }; f.AddToClassList("draft-search"); f.AddToClassList("range"); f.AddToClassList("bid-box"); f.style.width = 52;
            f.RegisterValueChangedCallback(e => { if (int.TryParse((e.newValue ?? "").Trim(), out int v)) set(Math.Max(0, v)); });
            return f;
        }

        /// <summary>Tutar kutusu, iki yanında − / + (satıra eklenir; kutuyu döndürür). Düğme tutarı adımın katına taşır: − alt kata, + üst kata; sıfırın altına inmez.
        /// step tıklama anında okunur (adım o anki maaşa bağlı olabilir). Kutuya elle de yazılır.</summary>
        internal static TextField MoneyStepper(VisualElement row, long value, float width, Action<long> set, Func<string, long> parse, Func<long> step)
        {
            TextField box = null; long cur = Math.Max(0, value);
            Action<long> put = v => { cur = Math.Max(0, v); set(cur); };
            row.Add(StepButton("−", () => { long s = Math.Max(1, step()); put(cur % s != 0 ? cur / s * s : cur - s); box.SetValueWithoutNotify(BoxText(cur)); }));
            box = MoneyBox(value, width, put, parse); row.Add(box);
            row.Add(StepButton("+", () => { long s = Math.Max(1, step()); put(cur / s * s + s); box.SetValueWithoutNotify(BoxText(cur)); }));
            return box;
        }

        /// <summary>Sayı kutusu (lig maçı, yüzde, ay), iki yanında − / + : düğme sayıyı adımın katına taşır, min–max dışına çıkmaz. Elle yazılan sayı üst sınırı aşarsa kutu üst sınıra
        /// döner (alt sınır yazarken zorlanmaz — "12" yazarken "1" ara değerdir; komut doğrular). Üst sınır varsa kutunun ipucunda aralık yazar.</summary>
        internal static TextField IntStepper(VisualElement row, int value, Action<int> set, int step, int min, int max = int.MaxValue)
        {
            TextField box = null; int cur = value; if (step < 1) step = 1;
            Action<int> put = v => { cur = v; set(v); };
            Action<int> jump = v => { put(Math.Max(min, Math.Min(max, v))); box.SetValueWithoutNotify(cur.ToString()); };
            row.Add(StepButton("−", () => jump(cur % step != 0 ? cur / step * step : cur - step)));
            box = IntBox(value, v => { if (v > max) { put(max); box.SetValueWithoutNotify(max.ToString()); } else put(v); });
            if (max < int.MaxValue) box.tooltip = $"{min} to {max}";
            row.Add(box);
            row.Add(StepButton("+", () => jump(cur / step * step + step)));
            return box;
        }

        /// <summary>Adımı yuvarlak sayıya çeker: 1 · 2 · 5 × 10ⁿ dizisinin en yakını; en az min.</summary>
        internal static long NiceStep(double v, long min)
        {
            if (min < 1) min = 1;
            if (v <= min) return min;
            double pow = Math.Pow(10, Math.Floor(Math.Log10(v))), m = v / pow;
            return Math.Max(min, (long)Math.Round((m < 1.5 ? 1 : m < 3.5 ? 2 : m < 7.5 ? 5 : 10) * pow));
        }

        /// <summary>− / + adımı: tabanın (yıllık maaş ya da değer) GameConfig.ContractOfferSteps[i] yüzdesi, yuvarlak sayıya çekilir (NiceStep); en az min (kalemin yuvarlama adımı).</summary>
        private static long Step(long basis, int i, double fallback, long min) => NiceStep(basis * Def(GameConfig.Current.ContractOfferSteps, i, fallback) / 100, min);

        /// <summary>Maç / gol / asist primi kutusu: ek yoksa BİN sayılır ("20" → €20K).</summary>
        private static long ParseThousands(string text)
        {
            string t = (text ?? "").Trim();
            return t.Length > 0 && (char.IsDigit(t[t.Length - 1]) || t[t.Length - 1] == '.') ? ParseMoney(t.TrimEnd('.') + "K") : ParseMoney(t);
        }

        /// <summary>Kalemin kutuları (türüne göre): tutar, lig maçı sayısı, yüzde — hepsi − / + düğmeli. Adımlar (GameConfig.ContractOfferSteps): maç / gol / asist primi ve yarışma primi
        /// o anki maaşın yüzdesi, serbest kalma bedeli oyuncunun değerinin yüzdesi, N maçtan sonraki maaş maaş adımı (WageModel.Step), lig maçı sayısı ve yüzdeler sabit adım.</summary>
        private void Editors(VisualElement row, ContractItem it, ContractOffer t, Club my, Action changed)
        {
            var c = GameConfig.Current; var st = c.ContractOfferSteps;
            Action<long> amount = v => { it.Amount = v; changed(); };
            Action<int> count = v => { it.N = v; changed(); };
            Func<long> match = () => Step(Math.Max(c.WageMin, t.Wage), 1, 0.1, c.ContractBonusStep), trophy = () => Step(Math.Max(c.WageMin, t.Wage), 2, 2, c.ContractFeeStep);
            switch (it.Kind)
            {
                case ContractItemKind.AppearanceFee:
                    MoneyStepper(row, it.Amount, 84, amount, ParseThousands, match); row.Add(Txt("per league appearance")); break;
                case ContractItemKind.GoalBonus:
                    MoneyStepper(row, it.Amount, 84, amount, ParseThousands, match); row.Add(Txt("per league goal")); break;
                case ContractItemKind.AssistBonus:
                    MoneyStepper(row, it.Amount, 84, amount, ParseThousands, match); row.Add(Txt("per league assist")); break;
                case ContractItemKind.LeagueTitleBonus:
                    MoneyStepper(row, it.Amount, 84, amount, ParseWage, trophy); row.Add(Txt("if we win the league")); break;
                case ContractItemKind.TopFourBonus:
                    MoneyStepper(row, it.Amount, 84, amount, ParseWage, trophy); row.Add(Txt("for a top-four finish")); break;
                case ContractItemKind.FaCupBonus:
                    MoneyStepper(row, it.Amount, 84, amount, ParseWage, trophy); row.Add(Txt("if we win the FA Cup")); break;
                case ContractItemKind.EuropeanCupBonus:
                    MoneyStepper(row, it.Amount, 84, amount, ParseWage, trophy); row.Add(Txt("if we win a European trophy")); break;
                case ContractItemKind.ReleaseClause:
                {
                    long value = Math.Max(1, my == null ? _p.Value : Knowledge.ValueEstimate(World, my, _p));
                    long step = Step(value, 3, 5, Money.FeeStep(value));
                    var rb = MoneyStepper(row, it.Amount, 84, amount, ParseMoney, () => step); rb.tooltip = "A club that offers this fee up front cannot be refused. No suffix = millions (40 = €40M)";
                    row.Add(Txt("minimum fee")); break;
                }
                case ContractItemKind.WageAfterGames:
                    MoneyStepper(row, it.Amount, 84, amount, ParseWage, () => WageModel.Step); row.Add(Txt("p/a after"));
                    IntStepper(row, it.N, count, (int)Def(st, 4, 5), 1, c.ContractGamesMax); row.Add(Txt("league games")); break;
                case ContractItemKind.YearlyWageRise:
                    IntStepper(row, it.N, count, (int)Def(st, 5, 1), 1, c.ContractRiseMaxPct); row.Add(Txt("% each season")); break;
                default:
                    IntStepper(row, it.N, count, (int)Def(st, 6, 5), 1, c.ContractSellOnMaxPct); row.Add(Txt("% of his next transfer fee, to the player")); break;
            }
        }

        /// <summary>"+ ADD" listesi: şartlarda olmayan kalemler; seçilince ön değerleriyle eklenir (GameConfig.ContractOfferDefaults).</summary>
        private VisualElement AddMenu(string caption, ContractOffer t, ContractItemKind[] kinds, Club my)
        {
            var free = kinds.Where(k => t.Find(k) == null).ToList();
            var choices = new List<string> { caption }; choices.AddRange(free.Select(ContractAi.Label));
            var dd = new DropdownField(choices, 0); dd.AddToClassList("years-dd"); dd.AddToClassList("bid-add");
            dd.SetEnabled(free.Count > 0);
            dd.RegisterValueChangedCallback(e =>
            {
                int i = dd.index - 1; if (i < 0 || i >= free.Count) return;
                t.Items.Add(NewItem(free[i], t, my));
                UIShell.Instance.Rebuild();
            });
            return dd;
        }

        private static double Def(double[] d, int i, double fallback) => d != null && i < d.Length ? d[i] : fallback;
        private static long StepRound(double v, long step) { if (step <= 0) step = 1; return Math.Max(step, (long)Math.Round(v / step) * step); }

        private ContractItem NewItem(ContractItemKind k, ContractOffer t, Club my)
        {
            var c = GameConfig.Current; var d = c.ContractOfferDefaults;
            long wage = Math.Max(c.WageMin, t.Wage), value = my == null ? _p.Value : Knowledge.ValueEstimate(World, my, _p);
            var it = new ContractItem { Kind = k };
            switch (k)
            {
                case ContractItemKind.AppearanceFee: it.Amount = StepRound(wage * Def(d, 0, 0.5) / 100, c.ContractBonusStep); break;
                case ContractItemKind.GoalBonus: it.Amount = StepRound(wage * Def(d, 1, 0.5) / 100, c.ContractBonusStep); break;
                case ContractItemKind.AssistBonus: it.Amount = StepRound(wage * Def(d, 2, 0.5) / 100, c.ContractBonusStep); break;
                case ContractItemKind.LeagueTitleBonus: case ContractItemKind.TopFourBonus: case ContractItemKind.FaCupBonus: case ContractItemKind.EuropeanCupBonus:
                    it.Amount = StepRound(wage * Def(d, 3, 10) / 100, c.ContractFeeStep); break;
                case ContractItemKind.ReleaseClause: it.Amount = Money.RoundOffer((long)Math.Round(value * Def(d, 8, 150) / 100)); break;
                case ContractItemKind.WageAfterGames:
                    it.N = Math.Max(1, (int)Def(d, 4, 20)); it.Amount = Math.Max(wage + WageModel.Step, WageModel.Round((long)Math.Round(wage * Def(d, 5, 115) / 100))); break;
                case ContractItemKind.YearlyWageRise: it.N = Math.Max(1, (int)Def(d, 6, 5)); break;
                default: it.N = Math.Max(1, (int)Def(d, 7, 10)); break;
            }
            return it;
        }

        // ---------- Sol sütun ----------

        private VisualElement PlayerCard(Club my)
        {
            var w = Widget("PLAYER", out var body, 0f);
            var nm = new Label(_p.Name); nm.AddToClassList("bid-name"); nm.AddToClassList("link"); nm.RegisterCallback<ClickEvent>(_ => OpenPlayer(_p)); PlayerMenu.Attach(nm, _p); body.Add(nm);
            var l2 = new VisualElement(); l2.AddToClassList("row"); l2.style.alignItems = Align.Center; l2.style.marginTop = 2; l2.style.marginBottom = 4;
            var pos = new Label(_p.Position.ToString()); pos.AddToClassList("auc-pos"); pos.AddToClassList(PosClass(_p.Position)); l2.Add(pos);
            l2.Add(Muted($"{_p.Age} yrs · ")); l2.Add(Flags.Icon(_p.Nation)); l2.Add(Muted($" {_p.Nation}"));
            body.Add(l2);
            var stars = new VisualElement(); stars.AddToClassList("row"); stars.style.alignItems = Align.Center; stars.style.marginBottom = 6;
            var (caLo, caHi) = Knowledge.CaRange(World, my, _p); var (paLo, paHi) = Knowledge.PaRange(World, my, _p);
            stars.Add(Muted("CA ")); stars.Add(MakeStars(caLo, false, 11, caHi)); stars.Add(Muted("  PA ")); stars.Add(MakeStars(paLo, true, 11, paHi));
            body.Add(stars);

            var club = _p.ClubId.HasValue ? World.GetClub(_p.ClubId.Value) : null;
            body.Add(Kv("CLUB", club?.DisplayName ?? "Free agent"));
            var tag = PriceTag.For(World, my, _p); tag.style.width = Knowledge.ValueIsRange(World, my, _p) ? 140 : 96;
            body.Add(Kv("TRANSFER VALUE", tag));
            body.Add(Kv("WAGE", Knowledge.WageKnown(World, my, _p) ? WageModel.Annual(_p.Wage) : "unknown"));
            var exp = ContractTerms.Expires(_p);
            body.Add(Kv("CONTRACT", exp.HasValue ? "until " + exp.Value.ToString("MMMM yyyy", Ui) : "—"));
            return w;
        }

        /// <summary>Anlaşma kutusu: kulüple anlaşılan bonservis ve ek kalemler (serbest oyuncuda yok), transfer bütçesi, maaş yükü.</summary>
        private VisualElement DealCard(Club my, TransferBid bid, Club seller)
        {
            var w = Widget("DEAL", out var body, 0f);
            if (bid?.Agreed != null)
            {
                body.Add(Kv("FEE AGREED", Money.Format(bid.Agreed.Fee)));
                if (bid.Agreed.Items.Count > 0) { var l = Line(TransferAi.Describe(bid.Agreed), "muted"); l.style.whiteSpace = WhiteSpace.Normal; l.style.marginTop = 4; l.style.marginBottom = 4; body.Add(l); }
            }
            else body.Add(Kv("FEE", seller == null ? "none — free agent" : "—"));
            if (my == null) return w;
            var v = new Label(Money.Format(my.TransferBudget)); v.AddToClassList("budget-big"); v.style.marginRight = 0;
            body.Add(Kv("TRANSFER BUDGET", v));
            long wages = my.PlayerIds.Concat(my.YouthPlayerIds).Select(World.GetPlayer).Where(x => x != null).Sum(x => x.Wage);   // A takımı + U21
            body.Add(Kv("WAGE BILL", WageModel.Annual(wages)));
            return w;
        }

        private static VisualElement Kv(string k, VisualElement v)
        {
            var r = new VisualElement(); r.AddToClassList("row"); r.AddToClassList("bid-kv");
            var kl = new Label(k); kl.AddToClassList("bid-k"); r.Add(kl);
            r.Add(Grow()); r.Add(v);
            return r;
        }
        private static VisualElement Kv(string k, string v) { var vl = new Label(v); vl.AddToClassList("bid-v"); return Kv(k, vl); }
    }
}
