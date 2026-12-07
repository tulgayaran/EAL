using System;
using System.Collections.Generic;
using System.Linq;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Kuruluş draft'ı durumu (tasarım: "İnsan takımları — kuruluş draft'ı"). TEK ADIM, TEK ORTAK PLAYER DATABASE (karar): menajere özel liste yoktur — herkes draft'ın bütün oyuncularından seçer.
    ///   Bilinen oyuncular (bant A'nın tamamı + DraftListOthers; FULL / GOOD / FAIR / POOR) herkese aynıdır (Offered: her koltukta aynı küme); öteki herkes NONE görünür, değeri aralıktır;
    ///   bütçede ve açık artırmada aralığın alt sınırı sayılır (GameSession.DraftFee). Menajer listesini DraftWishMin–Max'a tamamlar ve gönderir (Submitted; PrePicks: bilinmeyen — NONE — seçimler).
    /// Kısıt: Σ bonservis + Σ yıllık maaş ≤ transfer bütçesi (tek kasa). Herkes gönderince çözüm (çakışanlar → açık artırma) başlar.
    /// </summary>
    public sealed class DraftState
    {
        public bool Active { get; set; }
        public bool Resolved { get; set; }
        /// <summary>Draft'ın evresi: listeler → açık artırma (çakışanlar) → listeler → açık artırma … (çakışma olmayan tura kadar) → imza/pazarlık (kalanlar) → bitti.</summary>
        public DraftStage Stage { get; set; } = DraftStage.Lists;
        /// <summary>Kaçıncı liste turu (1-based; çakışma olmayan tura kadar, en çok GameConfig.DraftListRoundsMax). Her yeni turda liste tekrar açılır: onaylı liste (Confirmed) + scout listesinden ekleme/çıkarma.</summary>
        public int ListRound { get; set; } = 1;
        /// <summary>Açık artırmada satılan oyuncular (tüm turlar) — sonraki tur listelerine eklenemez (Auction listesi her turda sıfırlanır, bu kalır).</summary>
        public HashSet<int> SoldPlayerIds { get; } = new HashSet<int>();
        public DraftSeatState[] Seats { get; set; } = new DraftSeatState[World.HumanSeats];
        public bool AllSubmitted(bool[] occupied) => Seats.Where((s, i) => occupied[i]).All(s => s != null && s.Submitted);

        // --- Açık artırma (çakışan oyuncular): oyuncular TEK TEK, değere göre sırayla satılır; açık usul, sıralı: sıradaki ya üstüne çıkar ya pas ---
        public List<AuctionItem> Auction { get; } = new List<AuctionItem>();
        /// <summary>Şu an satılan oyuncunun Auction içindeki sırası (−1 = yok/bitti).</summary>
        public int AuctionIndex { get; set; } = -1;
        /// <summary>Sırası gelen koltuk (−1 = açık artırma yok/bitti).</summary>
        public int AuctionTurnSeat { get; set; } = -1;
        /// <summary>Kaçıncı tur (ekran bilgisi; her koltuk bir kez hareket edince artar).</summary>
        public int AuctionRound { get; set; }
        public AuctionItem CurrentAuction => AuctionIndex >= 0 && AuctionIndex < Auction.Count ? Auction[AuctionIndex] : null;
        public IEnumerable<AuctionItem> OpenItems => Auction.Where(a => !a.Closed);

        /// <summary>Draft'ta gerçekleşen transferler (ikame ve rapor için): oyuncu, eski kulüp, alan koltuk, bonservis.</summary>
        public List<DraftTransfer> Transfers { get; } = new List<DraftTransfer>();
        public bool AllNegotiationsDone(bool[] occupied) => Seats.Where((s, i) => occupied[i]).All(s => s != null && s.NegotiationDone);
        public bool AllLoansDecided(bool[] occupied) => Seats.Where((s, i) => occupied[i]).All(s => s != null && s.LoanDecided);
        public bool AllStaffDone(bool[] occupied) => Seats.Where((s, i) => occupied[i]).All(s => s != null && s.StaffDone);
    }

    /// <summary>Draft'ta alınan oyuncu. FromYouth: oyuncu eski kulübünün alt takımındaydı (U21 kadrosu) — kapanışta yerine ikame aranmaz (SquadFiller: ikame A takımı içindir).</summary>
    public sealed class DraftTransfer { public int PlayerId { get; set; } public int? FromClubId { get; set; } public int Seat { get; set; } public long Fee { get; set; } public bool Auction { get; set; } public int? ReplacementId { get; set; } public bool FromYouth { get; set; } }

    /// <summary>
    /// Pazarlık (çakışmayan oyuncu, tek menajer): menajer bonservis (kulübe) + yıllık maaş (oyuncuya) teklif eder. Karşı tarafın gizli beklentisi
    /// oyuncu başına rastgele (değerin %90–115'i, model maaşın %90–120'si). İki taraf da DİRETİR: reddettiği turların ~%70'inde aynı rakamı tekrarlar
    /// (Neg*HoldPct; pazarlık başına ±5 sapmalı → PlayerHoldPct/ClubHoldPct), kalanında NegSoftenPct yumuşar ve hiçbir zaman açılış beklentisinin
    /// ~%90'ının altına inmez (Neg*FloorPct ±5 → PlayerFloorPct/ClubFloorPct; OpenWageAsk/OpenFeeAsk) — düşük teklife "ortada buluşmaz". Beklentinin altındaki (ama absürt olmayan)
    /// teklif küçük bir şansla yine de kabul edilir (beklentiye yakınlıkla orantılı, en çok NegLuckPct). Sabır YALNIZCA oyuncunun menajerinde ve
    /// görünür bir puandır (Mood 0–100): maaş beklentinin altında kaldığı her turda sabır türüne (Patience: 2–5 tur) göre düşer, maaş beklentiden uzaksa
    /// 2 kata kadar hızlı, iyileşmeyen maaşta (ısrar) ek ceza; sıfırlanınca ya da absürt maaşta (eşiğin %NegInsultPct altı) menajer masadan kalkar —
    /// dönmemek üzere. Kulübün sabrı yoktur: istemediği bonservisi reddeder ve kendi fiyatını tekrarlar (diretir ya da biraz yumuşar; absürt bonservise yumuşamaz).
    /// </summary>
    public sealed class Negotiation
    {
        public int PlayerId { get; set; }
        public int Round { get; set; }                       // yapılan teklif sayısı
        public long FeeAsk { get; set; }                     // gizli: kulübün kabul edeceği bonservis (şu an)
        public long WageAsk { get; set; }                    // gizli: oyuncunun kabul edeceği yıllık maaş (şu an)
        public long OpenWageAsk { get; set; }                // açılış maaş beklentisi — yumuşama tabanı (PlayerFloorPct'i); eski kayıtta WageAsk'tan
        public long OpenFeeAsk { get; set; }                 // açılış bonservis beklentisi — kulübün yumuşama tabanı (ClubFloorPct'i); eski kayıtta FeeAsk'tan
        /// <summary>Bu pazarlığa özgü diretme olasılıkları ve tabanlar (%; açılışta Neg*HoldPct ± NegHoldSpreadPct, Neg*FloorPct ± NegFloorSpreadPct çekilir).</summary>
        public double PlayerHoldPct { get; set; } = 70;
        public double ClubHoldPct { get; set; } = 70;
        public double PlayerFloorPct { get; set; } = 90;
        public double ClubFloorPct { get; set; } = 90;
        public int Patience { get; set; }                    // gizli: sabır türü — puanın kaç "normal" turda biteceği (100 / Patience puan/tur)
        /// <summary>Oyuncu menajerinin sabır puanı 0–100 (ekranda çubuk: yeşil → turuncu → kırmızı). 0 = masadan kalktı. Kulüp tarafında sabır yok.</summary>
        public int Mood { get; set; } = 100;
        public NegotiationStatus Status { get; set; } = NegotiationStatus.Open;
        public long LastFee { get; set; }
        public long LastWage { get; set; }
        /// <summary>Son karşı teklif (ekranda görünür): kulübün istediği bonservis / oyuncunun istediği maaş; 0 = henüz yok ya da o taraf kabul etti.</summary>
        public long CounterFee { get; set; }
        public long CounterWage { get; set; }
        /// <summary>Son yanıtın ana cümlesi (renkli, çeşitli) ve taraf başına kısa durum satırları (kulüp / oyuncu-menajer "çipleri").</summary>
        public string LastResponse { get; set; } = "";
        public string ClubLine { get; set; } = "";
        public string PlayerLine { get; set; } = "";
        public bool ClubAgreed { get; set; }
        public bool PlayerAgreed { get; set; }
        /// <summary>Sabır çubuğu rengi/etiketi için: 2 = yeşil (sakin), 1 = turuncu (huzursuz), 0 = kırmızı (öfkeli / gitti).</summary>
        public int MoodLevel => Mood > 50 ? 2 : Mood > 25 ? 1 : 0;
    }

    public enum NegotiationStatus { Open, Agreed, WalkedAway, Dropped }

    /// <summary>AuctionPrep = açık artırma öncesi ara sayfa: çakışma listesi + kredi sorusu (her menajere tek tek); herkes yanıtlayınca açık artırma açılır.</summary>
    public enum DraftStage { Lists, Auction, Negotiation, Done, AuctionPrep, Staff }   // Staff: son adım — oyuncular imzalanınca teknik ekip ve scout seçimi (Sim.StaffDraft); herkes gönderince draft kapanır (Done)
    public enum DraftPhase { PrePicks, Scouting, Submitted }   // PrePicks: ön seçim adımı — yeni oyunda yoktur (draft Scouting'le açılır); kayıt biçimi için durur

    /// <summary>Açık artırmadaki bir oyuncu: ilgilenen koltuklar, pas geçenler, lider ve güncel teklif.</summary>
    public sealed class AuctionItem
    {
        public int PlayerId { get; set; }
        /// <summary>İstek listesinde bu oyuncu olan koltuklar (≥ 2).</summary>
        public List<int> Bidders { get; } = new List<int>();
        /// <summary>Pas geçenler (kesin; geri dönüş yok).</summary>
        public HashSet<int> Passed { get; } = new HashSet<int>();
        public int LeaderSeat { get; set; } = -1;
        public long Bid { get; set; }
        public bool Closed { get; set; }
        public List<AuctionBid> History { get; } = new List<AuctionBid>();

        public bool Sold => Closed && LeaderSeat >= 0;
        /// <summary>Kimse teklif vermedi (herkes pas): vazgeçildi, oyuncu tüm listelerden çıkar.</summary>
        public bool Dropped => Closed && LeaderSeat < 0;
        public IEnumerable<int> Active => Bidders.Where(b => !Passed.Contains(b));
        /// <summary>Koltuk hâlâ içerde ve lider değil → sırası gelince artırmalı ya da pas geçmeli.</summary>
        public bool NeedsDecision(int seat) => !Closed && Bidders.Contains(seat) && !Passed.Contains(seat) && LeaderSeat != seat;
        /// <summary>En az teklif: teklif yoksa piyasa değeri; varsa güncel + max(bonservis adımı, GÜNCEL TEKLİF × AuctionMinRaisePct) — yüzde güncel teklife göre
        /// (teklif yükseldikçe adım da büyür; eskiden piyasa değerine göreydi, 250M'lik teklifte 208M'in %2'si yetiyordu). Bonservis adımı €0,1M / €0,5M (Money.FeeStep).</summary>
        public long MinBid(long value)
        {
            if (LeaderSeat < 0) return value;
            return Bid + MinStep(value);
        }
        /// <summary>Asgari artış tutarı (güncel teklif ya da değer üzerinden, %AuctionMinRaisePct); tabanın bonservis adımına yuvarlanır ki asgari teklif de adım katı kalsın (212.5, 212.7 değil).</summary>
        public long MinStep(long value) => RaiseStep(value, GameConfig.Current.AuctionMinRaisePct);
        /// <summary>Yüzdeyle artış tutarı: max(değer, güncel teklif) × pct / 100, tabanın bonservis adımına yuvarlı, en az bir adım (asgari artış ve kısayollar aynı kuralla).</summary>
        public long RaiseStep(long value, double pct)
        {
            long basis = Math.Max(value, Bid), s = Money.FeeStep(basis);
            return Math.Max(s, (long)Math.Round(basis * pct / 100.0 / s) * s);
        }
        /// <summary>Kısayol teklifi: güncel teklif (yoksa piyasa değeri) + RaiseStep(pct) — AuctionQuickRaisePct düğmeleri.</summary>
        public long RaiseTo(long value, double pct) => (LeaderSeat < 0 ? value : Bid) + RaiseStep(value, pct);
    }

    public sealed class AuctionBid { public int Seat { get; set; } public long Amount { get; set; } public int Round { get; set; } }

    public sealed class DraftSeatState
    {
        public int Seat { get; set; }
        public DraftPhase Phase { get; set; } = DraftPhase.Scouting;
        /// <summary>Bilinen oyuncular (id), sıralı: bant A → D, bant içinde değere göre. Draft açılınca üretilir; her koltukta aynı kümedir (tek ortak veritabanı). Draft kapanınca kulübün scout listesi olur.</summary>
        public List<int> Offered { get; } = new List<int>();
        /// <summary>İstek listesi (id, ekleme sırası) — veritabanından eklenenler (bilinen ve NONE oyuncular birlikte).</summary>
        public List<int> Wish { get; } = new List<int>();
        /// <summary>BİLİNMEYEN SEÇİMLER: bilinen oyuncular arasında olmayan (NONE) seçimler (istek listesinin alt kümesi); değerleri aralıktır.</summary>
        public HashSet<int> PrePicks { get; } = new HashSet<int>();
        /// <summary>Ön seçim gönderildi (scout listesi üretildi).</summary>
        public bool PicksSubmitted => Phase != DraftPhase.PrePicks;
        /// <summary>Son liste gönderildi, değiştirilemez.</summary>
        public bool Submitted => Phase == DraftPhase.Submitted;

        /// <summary>Bant istatistiği (günlük/ekran): A, B, C, D sayıları.</summary>
        public int[] BandCounts { get; set; } = new int[4];
        public double ScoutPct { get; set; }
        /// <summary>Scout listesinden çıkarılan ön seçim sayısı (A bandında: herkese tam verilen listeden düşer, yeri B/C/D'ye gider).</summary>
        public int ReplacedInBandA { get; set; }

        /// <summary>Pazarlık evresi: oyuncu başına konuşma durumu; NegotiationDone = menajer evreyi bitirdi (doğrudan imzada: SUBMIT edildi).</summary>
        public Dictionary<int, Negotiation> Negotiations { get; } = new Dictionary<int, Negotiation>();
        public bool NegotiationDone { get; set; }
        /// <summary>Açık artırma öncesi kredi sorusu yanıtlandı mı (AuctionPrep evresi; her açık artırmada sıfırlanır).</summary>
        public bool LoanDecided { get; set; }
        /// <summary>2. liste turunda önceki turdan gelen (çakışmasız, onaylı) oyuncular — bilgi amaçlı (ekranda "confirmed"); karar: bu turda da çıkarılabilir (add/remove serbest).</summary>
        public HashSet<int> Confirmed { get; } = new HashSet<int>();
        /// <summary>Doğrudan imza (DraftDirectSigning): listede kalanlardan imzalanacak seçilenler (başta hepsi seçili) ve oyuncu başına sözleşme yılı.</summary>
        public HashSet<int> Picks { get; } = new HashSet<int>();
        public Dictionary<int, int> ContractYears { get; } = new Dictionary<int, int>();
        /// <summary>Personel adımı (DraftStage.Staff): koltuğa sunulan kişiler (World.Staff id; genel koç, kaleci koçu, kondisyon koçu, scout sırasıyla), seçilenler, gönderildi mi (Sim.StaffDraft).</summary>
        public List<int> StaffList { get; } = new List<int>();
        public HashSet<int> StaffPicks { get; } = new HashSet<int>();
        public bool StaffDone { get; set; }

        public bool IsOffered(int id) => Offered.Contains(id);
        public bool InWish(int id) => Wish.Contains(id);
    }
}
