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
    /// Oyuncu adının sağ tık menüsü (FM): herhangi bir listede ya da metinde oyuncu adına sağ tıklayınca imlecin yanında açılır — oyuncu sayfasına girmeden teklif, kısa liste ve scout.
    /// Başkasının oyuncusunda dört seçenek her zaman görünür; o an yapılamayan soluktur ve tıklanmaz (ipucunda kısa nedeni).
    /// Kendi oyuncumda iki satış seçeneği: Add to Transfer List / Remove from Transfer List (fiyatsız listeler; fiyat oyuncunun Contract sekmesinden yazılır) ve
    /// Offer to Clubs (piyasa değeriyle, onaylı; yanıtlar gelirken ve bekleme süresinde soluk) — satışı anlaşılmış oyuncuda ve draft sürerken ikisi de soluk.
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
            el.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 1) return;
                var p = get(); if (p == null) return;
                e.StopImmediatePropagation();
                Show(p, e.position);
            }, TrickleDown.TrickleDown);
        }
        public static void Attach(VisualElement el, Player p) => Attach(el, () => p);
        /// <summary>Liste hücresi: oyuncu hücrenin userData'sında.</summary>
        public static void AttachCell(VisualElement el) => Attach(el, () => el.userData as Player);

        /// <summary>Menüyü açar: seçenekler (Items); yapılamayan soluk, tıklanmaz, ipucunda nedeni.</summary>
        public static void Show(Player p, UnityEngine.Vector2 worldPos)
        {
            var items = Items(p);
            if (items.Count == 0) return;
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
            var offer = OfferAction(p, out string label, out string offerWhy);
            list.Add((label, offer, offerWhy));
            if (p.ClubId.HasValue)
            {   // kiralık teklifi (teklif sayfasının Loan Offer kipi)
                var live = world.LoanLive(p.Id);
                string loanWhy = world.Draft.Active ? "Opens when the draft is over" : !Boot.Session.LoanWindowAhead() ? "The transfer window has closed for the season" : live != null ? (live.Status == LoanStatus.Active ? $"On loan at {world.GetClub(live.ToClubId)?.Name}" : "Has agreed to go on loan") : null;
                list.Add(("Loan Offer", loanWhy != null ? (Action)null : () => { UIShell.Instance.CloseModal(); UIShell.Instance.Open(new TransferOfferPage(p, 0, true)); }, loanWhy));
            }
            bool listed = my.ShortlistIds.Contains(p.Id);
            list.Add((listed ? "Remove from Shortlist" : "Add to Shortlist", () =>
            {
                var r = Boot.Send(new ShortlistCommand { PlayerId = p.Id, Add = !listed });
                UIShell.Instance.Toast(r.Message);
                if (r.Ok) UIShell.Instance.Rebuild();
            }, null));
            // Scout: draft bitince, oyuncu tam bilinmiyorken, süren görev yokken; kısa görev good'a ulaşmış oyuncuda bir şey vermez
            string scoutWhy = world.Draft.Active ? "Opens when the draft is over" : Knowledge.IsKnown(world, my, p) ? "Fully scouted"
                            : my.ScoutAssignments.Any(a => a.PlayerId == p.Id) ? "A scout is already watching him" : null;
            string weekWhy = scoutWhy ?? (Knowledge.LevelIndex(world, my, p) >= 2 ? "Already known as good — only a full report reveals more" : null);
            list.Add(("Scout for 1 Week", weekWhy == null ? () => ConfirmScout(p, ScoutMode.Week) : (Action)null, weekWhy));
            list.Add(("Scout Until Full", scoutWhy == null ? () => ConfirmScout(p, ScoutMode.Full) : (Action)null, scoutWhy));
            return list;
        }

        /// <summary>Kendi oyuncumun seçenekleri: transfer listesi (TransferListCommand, fiyatsız) ve kulüplere önerme (OfferToClubsCommand, piyasa değeriyle; onaylı).</summary>
        private static List<(string text, Action act, string why)> OwnItems(Player p)
        {
            var list = new List<(string, Action, string)>();
            var world = Boot.World; var s = Boot.Session; int seat = Boot.LocalSeat;
            var sale = s.GetSale(seat, p.Id);
            var onLoan = world.LoanLive(p.Id);
            string why = world.Draft.Active ? "Opens when the draft is over" : sale != null && sale.SalePending ? "Sale being finalised" : sale != null && sale.Status == DealStatus.Agreed ? "Already sold"
                : onLoan != null ? (onLoan.ToClubId == p.ClubId ? $"On loan from {world.GetClub(onLoan.FromClubId)?.Name}" : "Has agreed to go on loan") : null;
            bool listed = p.TransferListed;
            list.Add((listed ? "Remove from Transfer List" : "Add to Transfer List", why != null ? (Action)null : () =>
            {
                var r = Boot.Send(new TransferListCommand { PlayerId = p.Id, Listed = !listed });
                UIShell.Instance.Toast(r.Message);
                if (r.Ok) UIShell.Instance.Rebuild();
            }, why));
            var again = s.OfferAgainOn(p);
            string offerWhy = why ?? (s.OfferPending(p) ? "Offered — awaiting answers" : again.HasValue ? "Can be offered again on " + again.Value.ToString("d MMMM", UIShell.UiCulture) : null);
            list.Add(("Offer to Clubs", offerWhy != null ? (Action)null : () =>
                UIShell.Instance.Confirm("Offer to Clubs", $"Offer {p.Name} to clubs at {Money.Format(p.Value)}?", null, () =>
                {
                    var r = Boot.Send(new OfferToClubsCommand { PlayerId = p.Id });
                    UIShell.Instance.Toast(r.Message);
                    if (r.Ok) UIShell.Instance.Rebuild();
                }), offerWhy));
            return list;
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
            bool takenElsewhere = world.Deals.Any(d => d.PlayerId == p.Id && d.Seat != seat && d.Status == DealStatus.Agreed);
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

        /// <summary>Scout görevi onayı (FM'deki "Scout Player" penceresi): soru + ücret, kasa, ne zaman ne gelir; Yes → ScoutPlayerCommand. Oyuncu sayfasındaki düğmeler de bunu açar.</summary>
        public static void ConfirmScout(Player p, ScoutMode mode)
        {
            var world = Boot.World; var my = Boot.MyClub; if (world == null || my == null) return;
            int level = Knowledge.LevelIndex(world, my, p);   // 0 vague · 1 fair · 2 good
            var (fee, days, _) = GameSession.ScoutTerms(mode, level);
            string what = mode == ScoutMode.Full ? "until he is fully scouted" : "for a week";
            string effect = mode == ScoutMode.Full ? $"Full report in {GameSession.ApproxDuration(days)} (give or take a week): every attribute exact."
                                                   : $"Report in {days} days: one step better (vague → fair → good).";
            UIShell.Instance.Confirm("Scout Player",
                $"Ask the scouting pool to scout {p.Name} {what}?",
                $"Costs {Money.Format(fee)} from your overall balance (now {Money.Format(my.Balance)}). " + effect,
                () =>
                {
                    var r = Boot.Send(new ScoutPlayerCommand { PlayerId = p.Id, Mode = mode });
                    UIShell.Instance.Toast(r.Message);
                    if (r.Ok) { UIShell.Instance.Rebuild(); UIShell.Instance.RefreshTopbarPublic(); }
                });
        }
    }
}
