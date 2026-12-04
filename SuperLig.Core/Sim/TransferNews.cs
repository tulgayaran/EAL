using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>Transfer haberinin bir satırı: oyuncu, geldiği kulüp (serbest oyuncuda null), gittiği kulüp, gün ve bonservis.</summary>
    public sealed class TransferNewsItem
    {
        public Player Player { get; set; }
        /// <summary>Oyuncunun geldiği kulüp; serbest oyuncuda null.</summary>
        public Club From { get; set; }
        public Club To { get; set; }
        /// <summary>Kiralık (bonservis yok; Fee = 0).</summary>
        public bool Loan { get; set; }
        /// <summary>İmzalandı, oyuncu Date günü katılacak (transfer penceresinin açılışını bekliyor).</summary>
        public bool Pending { get; set; }
        /// <summary>Katılım günü (Pending ise katılacağı gün).</summary>
        public DateTime Date { get; set; }
        /// <summary>Garanti bonservis (peşin + taksitler); kiralıkta ve serbest oyuncuda 0.</summary>
        public long Fee { get; set; }
        /// <summary>Kaynağın kimliği (TransferDeal.Id ya da PlayerLoan.Id) — aynı gün içinde sabit sıra.</summary>
        public int Id { get; set; }
    }

    /// <summary>
    /// TRANSFER HABERLERİ (Transfers › Transfer News; saf okuma — dünyayı değiştirmez): sezonun (WorldSettings.SeasonStart ve sonrası) imzalanmış transferleri, bütün kulüpler.
    /// Kaynak World.Deals, World.Loans ve World.AiTransfers (yapay zekâ kulüpleri arasındaki transferler ve serbest oyuncu imzaları — o gün gerçekleşir, bekleyeni yoktur): tamamlanmış transfer (DealStatus.Completed — oyuncu katıldı), onaylanmış ve pencere açılışını bekleyen transfer (Agreed; alımda Confirmed,
    /// satışta CompletesOn yazılı — Pending, gün katılacağı gün), başlamış ya da bitmiş kiralık (LoanStatus.Active / Ended) ve anlaşılmış, başlangıcını bekleyen kiralık (Arranged — Pending).
    /// Süren görüşme, onaylanmamış anlaşma, düşen transfer ve başlamadan düşen kiralık girmez; kuruluş draft'ının imzaları World.Deals'te değildir (DraftState.Transfers), girmez.
    /// Bonservis: FeeOf (tekliften doğan transferde anlaşılan şartların garanti tutarı — BidTerms.Guaranteed: peşin + taksitler —, yoksa TransferDeal.Fee). Sıra: gün (yeniden eskiye — bekleyenler üstte),
    /// aynı günde transferler kiralıklardan önce, sonra kimlik (büyükten küçüğe).
    /// </summary>
    public static class TransferNews
    {
        /// <summary>Transferin haberde yazan bonservisi: tekliften doğan transferde anlaşılan şartların garanti tutarı (BidTerms.Guaranteed: peşin + taksitler; koşullu ödemeler sayılmaz), yoksa TransferDeal.Fee.
        /// Transfer News sekmesi ve imza haberi (GameSession.SigningNews) aynı tutarı yazar.</summary>
        public static long FeeOf(World w, TransferDeal d)
        {
            if (w == null || d == null) return 0;
            var bid = d.BidId != 0 ? w.Bids.FirstOrDefault(b => b.Id == d.BidId) : null;
            return bid?.Agreed != null ? bid.Agreed.Guaranteed : d.Fee;
        }

        /// <summary>Yapay zekâ transferlerinin haber kimliği tabanı (TransferDeal ve PlayerLoan kimlikleriyle çakışmasın; yalnız aynı gün içindeki sıra için).</summary>
        private const int AiIdBase = 10_000_000;

        public static List<TransferNewsItem> Season(World w)
        {
            var list = new List<TransferNewsItem>(); if (w == null) return list;
            var since = w.SeasonStartDate;   // süren sezonun başı
            foreach (var d in w.Deals)
            {
                if (d.Renewal) continue;   // sözleşme yenileme transfer değildir
                bool done = d.Status == DealStatus.Completed;
                bool pending = d.Status == DealStatus.Agreed && (d.Sale ? d.CompletesOn.HasValue : d.Confirmed);
                if (!done && !pending) continue;
                var date = (d.CompletesOn ?? d.AgreedOn ?? d.Opened).Date; if (date < since) continue;
                var p = w.GetPlayer(d.PlayerId); var to = w.GetClub(d.BuyerClubId); if (p == null || to == null) continue;
                list.Add(new TransferNewsItem { Player = p, From = d.SellerClubId.HasValue ? w.GetClub(d.SellerClubId.Value) : null, To = to, Pending = pending, Date = date, Fee = FeeOf(w, d), Id = d.Id });
            }
            foreach (var l in w.Loans)
            {
                if (l.Status == LoanStatus.Cancelled || l.Starts.Date < since) continue;
                var p = w.GetPlayer(l.PlayerId); var from = w.GetClub(l.FromClubId); var to = w.GetClub(l.ToClubId); if (p == null || from == null || to == null) continue;
                list.Add(new TransferNewsItem { Player = p, From = from, To = to, Loan = true, Pending = l.Status == LoanStatus.Arranged, Date = l.Starts.Date, Id = l.Id });
            }
            foreach (var t in w.AiTransfers)   // yapay zekâ kulüpleri arasındaki transferler ve serbest oyuncu imzaları (Sim.AiClubs)
            {
                if (t.Date.Date < since) continue;
                var p = w.GetPlayer(t.PlayerId); var to = w.GetClub(t.ToClubId); if (p == null || to == null) continue;
                list.Add(new TransferNewsItem { Player = p, From = t.FromClubId != 0 ? w.GetClub(t.FromClubId) : null, To = to, Date = t.Date.Date, Fee = t.Fee, Id = AiIdBase + t.Id });
            }
            return list.OrderByDescending(x => x.Date).ThenBy(x => x.Loan ? 1 : 0).ThenByDescending(x => x.Id).ToList();
        }
    }
}
