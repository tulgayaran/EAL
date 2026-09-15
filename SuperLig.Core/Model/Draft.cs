using System.Collections.Generic;
using System.Linq;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Kuruluş draft'ı durumu (tasarım: "İnsan takımları — kuruluş draft'ı"). Her insan koltuğuna sunulan liste + istek listesi.
    /// Sunulan liste (DraftGenerator): en iyi bant (OVR ≥ A) herkese tam verilir (adalet), kalanı scout bütçesine göre karışımla seed'li rastgele.
    /// İstek listesi: yalnızca sunulandan, en az Min en çok Max oyuncu; üstüne en çok Wildcards tane liste dışından (arama ile) — toplam Max'ı geçmez.
    /// Toplam değer ana takım bütçesini aşamaz. Herkes gönderince çözüm (çakışanlar → açık artırma) başlar.
    /// </summary>
    public sealed class DraftState
    {
        public bool Active { get; set; }
        public bool Resolved { get; set; }
        public DraftSeatState[] Seats { get; set; } = new DraftSeatState[World.HumanSeats];
        public bool AllSubmitted(bool[] occupied) => Seats.Where((s, i) => occupied[i]).All(s => s != null && s.Submitted);
    }

    public sealed class DraftSeatState
    {
        public int Seat { get; set; }
        /// <summary>Sunulan oyuncular (id), sıralı: bant A → D, bant içinde değere göre.</summary>
        public List<int> Offered { get; } = new List<int>();
        /// <summary>İstek listesi (id, ekleme sırası).</summary>
        public List<int> Wish { get; } = new List<int>();
        /// <summary>İstek listesindeki liste dışı (arama ile bulunan) oyuncular.</summary>
        public HashSet<int> Wildcards { get; } = new HashSet<int>();
        public bool Submitted { get; set; }
        /// <summary>Bant istatistiği (günlük/ekran): A, B, C, D sayıları.</summary>
        public int[] BandCounts { get; set; } = new int[4];
        public double ScoutPct { get; set; }

        public bool IsOffered(int id) => Offered.Contains(id);
        public bool InWish(int id) => Wish.Contains(id);
    }
}
