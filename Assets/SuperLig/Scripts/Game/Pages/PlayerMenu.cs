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
    /// Oyuncunun sağ tık menüsü (FM): oyuncunun göründüğü her yerde — liste satırının her yerinde (AttachList), adında (Attach), kartında ya da satırında (AttachArea) — sağ tıklayınca
    /// imlecin yanında açılır; oyuncu sayfasına girmeden teklif, kısa liste ve scout. Tactics sayfasında yoktur (orada sağ tık kadro dışı bırakır). Maç ekranında sayfa yeniden çizilmez (Refresh).
    /// Başkasının oyuncusunda dört seçenek her zaman görünür; o an yapılamayan soluktur ve tıklanmaz (ipucunda kısa nedeni).
    /// Kendi oyuncumda: Add to Transfer List / Remove from Transfer List (fiyatsız listeler; fiyat oyuncunun Contract sekmesinden yazılır), Offer to Clubs (piyasa değeriyle, onaylı; yanıtlar gelirken ve
    /// bekleme süresinde soluk), Make Available for Loan / Withdraw from Loan List — üçü satışı anlaşılmış, kiralığı anlaşılmış oyuncuda ve draft sürerken soluk — ve Move to U21 Squad / Promote to First Team
    /// (U21'e yalnız U21MaxAge yaş ve altı; A takımında 11'den az oyuncu kalacaksa soluk). Bana kiralık gelmiş oyuncuda yalnız Terminate Loan, kiralığa verdiğim oyuncuda yalnız Recall from Loan
    /// (anlaşma izin vermiyorsa soluk).
    /// Transfer Offer (kulübü olan oyuncu: teklif sayfası; kulüple anlaşılıp menajeri geldiyse sözleşme sayfası) / Contract Offer (serbest oyuncu: görüşmeyi açar, sözleşme sayfası) —
    /// draft sürerken, oyuncu başka kulüple anlaşmışken ve oyuncu bu sezon benimle görüşmüyorken (menajeri masadan kalktı ya da transferi onay adımında iptal ettim) kapalı; Add to Shortlist / Remove from Shortlist;
    /// Scout for 1 Week (draft sürerken, oyuncu tam bilinirken, süren görev varken ve bilgisi good iken kapalı), Scout Until Full (ilk üçünde kapalı).
    /// Loan Offer kiralık etabıyla gelir. Adlar "player-link" sınıfı alır: üstüne gelince sarı (accent).
    /// Sağ tık PointerDown (düğme 1) ile yakalanır — ContextClickEvent çalışma zamanında gelmiyor.
    /// </summary>
    public static class PlayerMenu
    {
        private static GameBootstrap Boot => GameBootstrap.Instance;

        /// <summary>Oyuncu adı öğesine sağ tık menüsünü ve sarı üzerine-gelme rengini bağlar; oyuncu tıklama anında okunur (liste hücreleri yeniden kullanılır).</summary>
        public static void Attach(VisualElement el, Func<Player> get)
        {
            el.AddToClassList("player-link");
            AttachArea(el, get);
        }
        public static void Attach(VisualElement el, Player p) => Attach(el, () => p);
        /// <summary>Liste hücresi: oyuncu hücrenin userData'sında.</summary>
        public static void AttachCell(VisualElement el) => Attach(el, () => el.userData as Player);

        /// <summary>Kart ya da satır (bütün alanı): sağ tık menüsü, sarı renk yok. İçindeki öğelerden önce yakalanır (TrickleDown).</summary>
        public static void AttachArea(VisualElement el, Func<Player> get)
        {
            el.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 1) return;
                var p = get(); if (p == null) return;
                e.StopImmediatePropagation();
                Show(p, e.position);
            }, TrickleDown.TrickleDown);
        }
        public static void AttachArea(VisualElement el, Player p) => AttachArea(el, () => p);

        /// <summary>Liste görünümü: satırın her yerinde sağ tık → o satırın oyuncusu. of: satır nesnesinden oyuncu (verilmezse satır nesnesi Player'dır).</summary>
        public static void AttachList(BaseVerticalCollectionView lv, Func<object, Player> of = null)
        {
            lv.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 1) return;
                var p = RowAt(lv, (UnityEngine.Vector2)e.position, of); if (p == null) return;
                e.StopImmediatePropagation();
                Show(p, e.position);
            }, TrickleDown.TrickleDown);
        }

        /// <summary>İmlecin altındaki satırın oyuncusu: kaydırma içeriğinin yerel koordinatı / sabit satır yüksekliği (Tactics tablosuyla aynı hesap); başlık ve kaydırma çubuğu içerik alanının dışında.</summary>
        public static Player RowAt(BaseVerticalCollectionView lv, UnityEngine.Vector2 worldPos, Func<object, Player> of = null)
        {
            var o = RowItemAt(lv, worldPos);
            return o == null ? null : of != null ? of(o) : o as Player;
        }
        /// <summary>İmlecin altındaki satırın nesnesi (itemsSource'taki öğe; oyuncu olmayan listeler de kullanır — scout işleri tablosu); satırların dışında null.</summary>
        public static object RowItemAt(BaseVerticalCollectionView lv, UnityEngine.Vector2 worldPos)
        {
            var sv = lv.Q<ScrollView>(); var items = lv.itemsSource;
            if (sv == null || items == null || lv.fixedItemHeight <= 0) return null;
            if (!sv.contentViewport.worldBound.Contains(worldPos)) return null;
            var local = sv.contentContainer.WorldToLocal(worldPos); if (local.y < 0) return null;
            int idx = (int)(local.y / lv.fixedItemHeight);
            return idx < 0 || idx >= items.Count ? null : items[idx];
        }

        /// <summary>İşten sonra sayfa yeniden çizilir; maç ekranında çizilmez (maç ekranı kendi akışında yenilenir).</summary>
        private static void Refresh() { if (!UIShell.Instance.OnMatchScreen) UIShell.Instance.Rebuild(); }

        /// <summary>Menüyü açar: seçenekler (Items); yapılamayan soluk, tıklanmaz, ipucunda nedeni.</summary>
        public static void Show(Player p, UnityEngine.Vector2 worldPos) => ShowItems(Items(p), worldPos);

        /// <summary>Sağ tık menüsü (oyuncu menüsüyle aynı görünüm; personel menüsü de bunu kullanır — StaffTable): seçenekler (yazı, iş — null ise soluk, tıklanmaz —, kapalıysa nedeni) imlecin yanında açılır.</summary>
        public static void ShowItems(List<(string text, Action act, string why)> items, UnityEngine.Vector2 worldPos)
        {
            if (items == null || items.Count == 0) return;
            var menu = new VisualElement(); menu.AddToClassList("ctx-menu");
            foreach (var (text, act, why) in items)
            {
                var l = new Label(text); l.AddToClassList("ctx-item");
                if (act == null) { l.AddToClassList("disabled"); l.tooltip = why; }
                else l.RegisterCallback<ClickEvent>(e => { e.StopPropagation(); UIShell.Instance.HidePopup(); act(); });   // tık (bas-bırak) seçeneğin üstünde: menü kapanır, iş yapılır
                menu.Add(l);
            }
            UIShell.Instance.ShowPopup(menu, worldPos);
        }

        /// <summary>Seçenekler: (yazı, iş — null ise kapalı —, kapalıysa nedeni).</summary>
        private static List<(string text, Action act, string why)> Items(Player p)
        {
            var list = new List<(string, Action, string)>();
            var world = Boot?.World; var my = Boot?.MyClub;
            if (world == null || my == null || p == null) return list;
            if (p.ClubId == my.Id) return OwnItems(p);
            var lent = world.LoanLive(p.Id);
            if (lent != null && lent.Status == LoanStatus.Active && lent.FromClubId == my.Id) { list.Add(LoanEndItem(p, lent, true)); return list; }   // kiralığa verdiğim oyuncum: yalnız geri çağırma
            var offer = OfferAction(p, out string label, out string offerWhy);
            list.Add((label, offer, offerWhy));
            if (p.ClubId.HasValue && !world.Draft.Active && Boot.Session.PreContractOpen(p))
            {   // ön sözleşme (sözleşmesinin son aylarında, kulübü uzatmayacak): kulübe teklifsiz, bedelsiz — sözleşme sayfası; oyuncu sözleşmesi bitince katılır
                var pd = Boot.Session.GetDeal(Boot.LocalSeat, p.Id);
                bool pTalks = pd != null && pd.PreContract && pd.Active;
                string pWhy = pTalks ? null : my.RefusedPlayerIds.Contains(p.Id) ? "He will not talk to you again this season" : world.Deals.Any(d => d.PlayerId == p.Id && d.Seat != Boot.LocalSeat && d.Status == DealStatus.Agreed) ? "He has agreed terms with another club" : null;
                list.Add((pTalks ? "Pre-Contract Talks" : "Pre-Contract Offer", pWhy != null ? (Action)null : () =>
                {
                    if (!pTalks) { var r = Boot.Send(new ContractOfferCommand { PlayerId = p.Id }); if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; } }
                    UIShell.Instance.CloseModal(); UIShell.Instance.Open(new ContractOfferPage(p));
                }, pWhy));
            }
            if (p.ClubId.HasValue)
            {   // kiralık teklifi (teklif sayfasının Loan Offer kipi)
                var live = world.LoanLive(p.Id);
                string loanWhy = world.Draft.Active ? "Opens when the draft is over" : !Boot.Session.LoanWindowAhead() ? "The transfer window has closed for the season" : live != null ? (live.Status == LoanStatus.Active ? $"On loan at {world.GetClub(live.ToClubId)?.DisplayName}" : "Has agreed to go on loan") : null;
                list.Add(("Loan Offer", loanWhy != null ? (Action)null : () => { UIShell.Instance.CloseModal(); UIShell.Instance.Open(new TransferOfferPage(p, 0, true)); }, loanWhy));
            }
            bool listed = my.ShortlistIds.Contains(p.Id);
            list.Add((listed ? "Remove from Shortlist" : "Add to Shortlist", () =>
            {
                var r = Boot.Send(new ShortlistCommand { PlayerId = p.Id, Add = !listed });
                UIShell.Instance.Toast(r.Message);
                if (r.Ok) Refresh();
            }, null));
            // Scout: draft bitince, oyuncu tam bilinmiyorken, süren görev yokken; kısa görev good'a ulaşmış oyuncuda bir şey vermez
            string scoutWhy = world.Draft.Active ? "Opens when the draft is over" : Knowledge.IsKnown(world, my, p) ? "Fully scouted"
                            : my.ScoutAssignments.Any(a => a.PlayerId == p.Id) ? "A scout is already watching him" : null;
            string weekWhy = scoutWhy ?? (Knowledge.LevelIndex(world, my, p) >= 2 ? "Already known as good — only a full report reveals more" : null);
            list.Add(("Scout for 1 Week", weekWhy == null ? () => ConfirmScout(p, ScoutMode.Week) : (Action)null, weekWhy));
            list.Add(("Scout Until Full", scoutWhy == null ? () => ConfirmScout(p, ScoutMode.Full) : (Action)null, scoutWhy));
            return list;
        }

        /// <summary>Kendi oyuncumun seçenekleri: transfer listesi (TransferListCommand, fiyatsız), kulüplere önerme (OfferToClubsCommand, piyasa değeriyle; onaylı), kiralık listesi
        /// (TransferListCommand Loan = true) ve A takımı ↔ U21 (SquadMoveCommand). Bana kiralık gelmiş oyuncuda yalnız Terminate Loan.</summary>
        private static List<(string text, Action act, string why)> OwnItems(Player p)
        {
            var list = new List<(string, Action, string)>();
            var world = Boot.World; var s = Boot.Session; int seat = Boot.LocalSeat; var my = Boot.MyClub;
            var sale = s.GetSale(seat, p.Id);
            var onLoan = world.LoanLive(p.Id);
            if (onLoan != null && onLoan.ToClubId == my.Id) { list.Add(LoanEndItem(p, onLoan, false)); return list; }   // bana kiralık gelmiş: benim değil — liste / satış / U21 yok
            string why = world.Draft.Active ? "Opens when the draft is over" : sale != null && sale.SalePending ? "Sale being finalised" : sale != null && sale.Status == DealStatus.Agreed ? "Already sold"
                : onLoan != null ? "Has agreed to go on loan" : null;
            {   // sözleşme yenileme (karar: sezonun her günü): görüşme sözleşme sayfasında — açık görüşme varsa ona döner, yoksa açar (menajeri şartlarını masaya koyar)
                var rd = s.GetDeal(seat, p.Id);
                bool rTalks = rd != null && rd.Renewal && rd.Status == DealStatus.Talks;
                string rWhy = world.Draft.Active ? "Opens when the draft is over" : sale != null && sale.Status == DealStatus.Agreed ? "Already sold" : !rTalks && my.RefusedPlayerIds.Contains(p.Id) ? "He will not talk to you again this season" : null;
                list.Add((rTalks ? "Contract Talks" : "Offer New Contract", rWhy != null ? (Action)null : () =>
                {
                    if (!rTalks) { var r = Boot.Send(new ContractOfferCommand { PlayerId = p.Id }); if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; } }
                    UIShell.Instance.CloseModal(); UIShell.Instance.Open(new ContractOfferPage(p));
                }, rWhy));
            }
            bool listed = p.TransferListed;
            list.Add((listed ? "Remove from Transfer List" : "Add to Transfer List", why != null ? (Action)null : () =>
            {
                var r = Boot.Send(new TransferListCommand { PlayerId = p.Id, Listed = !listed });
                UIShell.Instance.Toast(r.Message);
                if (r.Ok) Refresh();
            }, why));
            var again = s.OfferAgainOn(p);
            string offerWhy = why ?? (s.OfferPending(p) ? "Offered — awaiting answers" : again.HasValue ? "Can be offered again on " + again.Value.ToString("d MMMM", UIShell.UiCulture) : null);
            list.Add(("Offer to Clubs", offerWhy != null ? (Action)null : () =>
                UIShell.Instance.Confirm("Offer to Clubs", $"Offer {p.Name} to clubs at {Money.Format(p.Value)}?", null, () =>
                {
                    var r = Boot.Send(new OfferToClubsCommand { PlayerId = p.Id });
                    UIShell.Instance.Toast(r.Message);
                    if (r.Ok) Refresh();
                }), offerWhy));
            bool loanListed = p.LoanListed;
            list.Add((loanListed ? "Withdraw from Loan List" : "Make Available for Loan", why != null ? (Action)null : () =>
            {
                var r = Boot.Send(new TransferListCommand { PlayerId = p.Id, Listed = !loanListed, Loan = true });
                UIShell.Instance.Toast(r.Message);
                if (r.Ok) Refresh();
            }, why));
            bool inYouth = my.YouthPlayerIds.Contains(p.Id); int maxAge = GameConfig.Current.U21MaxAge;
            string youthWhy = inYouth ? null : p.Age > maxAge ? $"Only players aged {maxAge} or under" : my.PlayerIds.Count <= 11 ? "The first team needs at least 11 players" : null;
            list.Add((inYouth ? "Promote to First Team" : "Move to U21 Squad", youthWhy != null ? (Action)null : () =>
            {
                var r = Boot.Send(new SquadMoveCommand { PlayerId = p.Id, ToYouth = !inYouth });
                UIShell.Instance.Toast(r.Message);
                if (r.Ok) Refresh();
            }, youthWhy));
            return list;
        }

        /// <summary>Süren kiralığı bitirme (oyuncu sayfasındaki RECALL FROM LOAN / TERMINATE LOAN ile aynı onay penceresi, LoanEndCommand): mine — kiralığa verdiğim oyuncu (geri çağırma hakkı
        /// CanRecall), değilse bana kiralık gelen (CanTerminate). Hak yoksa soluk, ipucunda nedeni.</summary>
        private static (string text, Action act, string why) LoanEndItem(Player p, PlayerLoan l, bool mine)
        {
            var world = Boot.World; var s = Boot.Session;
            bool can = mine ? s.CanRecall(l) : s.CanTerminate(l);
            string why = can ? null : mine ? "No recall clause — he can be recalled if the agreed playing time is missed" : "The agreement says the loan cannot be terminated";
            var from = world.GetClub(l.FromClubId); var to = world.GetClub(l.ToClubId); int loanId = l.Id;
            Action act = () => UIShell.Instance.Confirm(mine ? "Recall Player" : "Terminate Loan", mine ? $"Recall {p.Name} from {to?.DisplayName}?" : $"End {p.Name}'s loan and send him back to {from?.DisplayName}?", null, () =>
            {
                var r = Boot.Send(new LoanEndCommand { LoanId = loanId });
                UIShell.Instance.Toast(r.Message);
                if (r.Ok) Refresh();
            });
            return (mine ? "Recall from Loan" : "Terminate Loan", can ? act : null, why);
        }

        /// <summary>Teklif seçeneği (oyuncu sayfasındaki MAKE AN OFFER ile aynı kurallar); yapılamıyorsa null ve nedeni.</summary>
        private static Action OfferAction(Player p, out string label, out string why)
        {
            label = p.ClubId.HasValue ? "Transfer Offer" : "Contract Offer"; why = null;
            var world = Boot.World; var s = Boot.Session; var my = Boot.MyClub; int seat = Boot.LocalSeat;
            if (world.Draft.Active) { why = "Opens when the draft is over"; return null; }
            var deal = s.GetDeal(seat, p.Id);
            bool talks = deal != null && deal.Talks != null && deal.Status == DealStatus.Talks && deal.Talks.Status == NegotiationStatus.Open;
            if (talks || deal != null && deal.Status == DealStatus.Agreed) return () => { UIShell.Instance.CloseModal(); UIShell.Instance.Open(new ContractOfferPage(p)); };   // menajeri geldi / anlaşıldı: sözleşme sayfası (pencere içindeyse önce kapanır)
            bool takenElsewhere = world.Deals.Any(d => d.PlayerId == p.Id && d.Seat != seat && d.Bound);   // başka kulübe bağlandı (oyuncu seçti / onaylandı); imzalı ama seçilmemiş anlaşma engel değildir
            if (my.RefusedPlayerIds.Contains(p.Id)) { why = "He will not talk to you again this season"; return null; }   // menajeri masadan kalktı ya da transferi onay adımında iptal edildi
            if (!p.ClubId.HasValue)
            {
                if (takenElsewhere) { why = "He has agreed terms with another club"; return null; }
                if (deal != null && deal.Status != DealStatus.Cancelled) { why = "His agent will not talk to you this season"; return null; }   // masadan kalkan menajer o sezon görüşmez
                return () =>
                {
                    var r = Boot.Send(new ContractOfferCommand { PlayerId = p.Id });   // görüşmeyi açar: menajeri şartlarını masaya koyar
                    if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
                    UIShell.Instance.CloseModal(); UIShell.Instance.Open(new ContractOfferPage(p));
                };
            }
            var bid = s.BidFor(my.Id, p.Id);
            if (bid != null && (bid.Status == BidStatus.Accepted || bid.Status == BidStatus.Completed) && p.ClubId == bid.SellerClubId) bid = null;   // oyuncu sayfasındaki MyBid ile aynı
            if (takenElsewhere && bid == null) { why = "He has agreed terms with another club"; return null; }
            return () => { UIShell.Instance.CloseModal(); UIShell.Instance.Open(new TransferOfferPage(p)); };
        }

        /// <summary>Scout görevi onayı (FM'deki "Scout Player" penceresi): soru + ücret, kasa, ne zaman ne gelir, görevi yapacak scout — bütün scoutlar: genel taramadakiler önce (en iyisi seçili;
        /// karar: otomatik atama, istenirse başka scout), sonra işi olanlar işiyle ("· on a search"). Yes → ScoutPlayerCommand; işi olan scout seçildiyse önce sorulur (ScoutJobsUi.Busy — karar: "o anda
        /// başka işi olan scout diğer işi bıraksın mı"), Yes → Replace ile. Oyuncu sayfasındaki düğmeler de bunu açar.</summary>
        public static void ConfirmScout(Player p, ScoutMode mode)
        {
            var world = Boot.World; var my = Boot.MyClub; if (world == null || my == null) return;
            int level = Knowledge.LevelIndex(world, my, p);   // 0 poor / none · 1 fair · 2 good
            var (fee, days, _) = GameSession.ScoutTerms(mode, level);
            string what = mode == ScoutMode.Full ? "until he is fully scouted" : "for a week";
            string effect = mode == ScoutMode.Full ? $"Full report in {GameSession.ApproxDuration(days)} (give or take a week): a single value for every attribute."
                                                   : $"Report in {days} days.";
            // Görevi yapacak scout: genel taramadakiler önce, en iyisi başta ve seçili (çekirdeğin otomatik seçimiyle aynı sıra — StaffEffects.FreeScouts); sonra işi olanlar
            var free = StaffEffects.FreeScouts(world, my);
            var all = free.Concat(StaffEffects.Scouts(world, my).Where(x => !free.Contains(x))).ToList(); int pick = 0; VisualElement chooser = null;
            if (all.Count > 0)
            {
                chooser = new VisualElement(); chooser.AddToClassList("row"); chooser.style.alignItems = Align.Center; chooser.style.marginTop = 12;
                var cl = new Label("Scout"); cl.AddToClassList("modal-body"); cl.style.marginTop = 0; cl.style.marginRight = 10; chooser.Add(cl);
                var dd = new DropdownField(all.Select(x => ScoutJobsUi.ScoutLabel(my, x)).ToList(), 0) { tooltip = "Who takes the assignment: your best free scout unless you pick another" };
                dd.AddToClassList("years-dd"); dd.style.minWidth = 320;
                dd.RegisterValueChangedCallback(_ => pick = Math.Max(0, Math.Min(all.Count - 1, dd.index)));
                chooser.Add(dd);
            }
            UIShell.Instance.Confirm("Scout Player",
                $"Ask the scouting pool to scout {p.Name} {what}?",
                $"Costs {Money.Format(fee)} from your overall balance (now {Money.Format(my.Balance)}). " + effect,
                () =>
                {
                    var x = all.Count > 0 ? all[pick] : null;
                    void Go(bool replace)
                    {
                        var r = Boot.Send(new ScoutPlayerCommand { PlayerId = p.Id, Mode = mode, ScoutId = x?.Id ?? 0, Replace = replace });
                        UIShell.Instance.Toast(r.Message);
                        if (r.Ok) { Refresh(); UIShell.Instance.RefreshTopbarPublic(); }
                    }
                    if (x == null || ScoutJobs.IsGeneral(my, x.Id)) Go(false);
                    else ScoutJobsUi.Busy(my, x, $"scout {p.Name}", () => Go(true));
                }, extra: chooser);
        }
    }
}
