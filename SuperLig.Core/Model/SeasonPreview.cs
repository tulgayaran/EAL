using System;
using System.Collections.Generic;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// SEZON ÖNİZLEMESİ (karar; tasarım §2.13): Premier League'in ilk maçından önce bahis oranlarıyla sezon tahmini — kulüpler tahmini bitiş sırasıyla, her birinin şampiyonluk oranı
    /// (Sim.SeasonPreviewModel.Build: o günkü kadroların gücünden; zar yok). World.SeasonPreview'da sezon boyunca durur, sezon geçişinde arşive geçer (SeasonArchive.Preview); kayda ve ağ anlık
    /// görüntüsüne girer (SaveGame v139), durum özetine girmez (yalnız gösterim). Yalnız sıra ve oran saklanır: güç ya da olasılık sayısı saklanmaz, ekranda da yazmaz.
    /// Arayüz: gelen kutusu mesajı (GameSession.SeasonPreviewDaily; anahtar "preview:&lt;yıl&gt;") ve Premier League sayfasının Season Preview sekmesi (tasarım §11.10).
    /// </summary>
    public sealed class SeasonPreview
    {
        /// <summary>Sezonun başladığı yıl (2026/27 için 2026).</summary>
        public int Year { get; set; }
        /// <summary>Önizlemenin yayımlandığı gün.</summary>
        public DateTime Date { get; set; }
        /// <summary>Kulüpler tahmini bitiş sırasıyla (ilk satır şampiyonluk favorisi).</summary>
        public List<PreviewRow> Rows { get; } = new List<PreviewRow>();

        /// <summary>Kulübün tahmini sırası (1 = favori); listede yoksa 0.</summary>
        public int RankOf(int clubId) { for (int i = 0; i < Rows.Count; i++) if (Rows[i].ClubId == clubId) return i + 1; return 0; }
        public PreviewRow Of(int clubId) { foreach (var r in Rows) if (r.ClubId == clubId) return r; return null; }
    }

    /// <summary>Önizleme satırı: kulüp ve şampiyonluk oranı (kesirli — Num-Den: 9-4, 33-1; Num = Den "evens").</summary>
    public sealed class PreviewRow
    {
        public int ClubId { get; set; }
        public int Num { get; set; }
        public int Den { get; set; } = 1;
        /// <summary>Oranın yazılışı: "evens", "9-4", "2500-1".</summary>
        public string Odds => Num == Den ? "evens" : $"{Num}-{Den}";
    }
}
