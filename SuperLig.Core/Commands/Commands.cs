using System;
using System.Collections.Generic;
using SuperLig.Core.Model;

namespace SuperLig.Core.Commands
{
    /// <summary>
    /// Menajerin her hareketi bir komuttur. Tek oyunculuda yerel işlenir; ağda istemci komutu host'a gönderir,
    /// host aynı işleyiciyle uygular. UI dünyayı doğrudan değiştirmez.
    /// </summary>
    public abstract class Command
    {
        /// <summary>Komutu veren insan koltuğu (0–3).</summary>
        public int Seat { get; set; }
        public abstract string Describe();
    }

    /// <summary>Günü bitirdim — 4 koltuk da deyince gün ilerler.</summary>
    public sealed class ContinueCommand : Command
    {
        public override string Describe() => "Continue";
    }

    /// <summary>Continue'yu geri al (henüz gün ilerlemediyse).</summary>
    public sealed class CancelContinueCommand : Command
    {
        public override string Describe() => "Continue iptal";
    }

    public sealed class SetManagerNameCommand : Command
    {
        public string ManagerName { get; set; }
        public string ClubName { get; set; }
        public override string Describe() => $"Ad: {ManagerName} / {ClubName}";
    }

    /// <summary>Oyun başı kimlik: menajer adı, kulüp adı, kısa ad (3 harf), renkler (#RRGGBB), stad adı.</summary>
    public sealed class SetupClubCommand : Command
    {
        public string ManagerName { get; set; }
        public string ClubName { get; set; }
        public string ShortName { get; set; }
        public string PrimaryColor { get; set; }
        public string SecondaryColor { get; set; }
        public string StadiumName { get; set; }
        public override string Describe() => $"Kimlik: {ManagerName} / {ClubName} ({ShortName}) {PrimaryColor}/{SecondaryColor}, stad {StadiumName}";
    }

    /// <summary>Oyun başı bütçe dağılımı (€): dört kalem; kalan = transfer bütçesi (tek kasa). Sınırlar BudgetRules'ta doğrulanır.</summary>
    public sealed class SetBudgetCommand : Command
    {
        public long Facilities { get; set; }
        public long Scout { get; set; }
        public long Coach { get; set; }
        public long Youth { get; set; }
        public override string Describe() => $"Bütçe: tesis {Model.Money.Format(Facilities)}, scout {Model.Money.Format(Scout)}, coach {Model.Money.Format(Coach)}, U21 {Model.Money.Format(Youth)}";
    }

    /// <summary>Draft istek listesine ekle / çıkar (varsa çıkarır, yoksa ekler). Ön seçim adımında herkes (en çok DraftPrePicks), scout adımında yalnızca sunulanlar.</summary>
    public sealed class DraftToggleCommand : Command
    {
        public int PlayerId { get; set; }
        public override string Describe() => $"Draft istek: {PlayerId}";
    }

    /// <summary>Draft 1. adım: ön seçimleri gönder (0–DraftPrePicks oyuncu; Σ bonservis + maaş ≤ transfer bütçesi) → scout listesi üretilir.</summary>
    public sealed class DraftPicksSubmitCommand : Command
    {
        public override string Describe() => "Draft ön seçimleri gönderildi";
    }

    /// <summary>Draft 2. adım: istek listesini gönder (kurallar: min/max, kaleci, Σ bonservis + Σ yıllık maaş ≤ transfer bütçesi).</summary>
    public sealed class DraftSubmitCommand : Command
    {
        public override string Describe() => "Draft listesi gönderildi";
    }

    /// <summary>Açık artırma hamlesi (sırası gelen koltuk, şu an satılan oyuncu için): artır (Amount ≥ MinBid) ya da pas (Pass = true, kesin).</summary>
    public sealed class AuctionBidCommand : Command
    {
        public long Amount { get; set; }
        public bool Pass { get; set; }
        public override string Describe() => Pass ? "Açık artırma: pas" : $"Açık artırma: teklif {Model.Money.Format(Amount)}";
    }

    /// <summary>Pazarlık teklifi: bonservis (kulübe) + yıllık maaş (oyuncuya), € — yanıt anında (kabul / karşı teklif / masadan kalktı).</summary>
    public sealed class NegotiateOfferCommand : Command
    {
        public int PlayerId { get; set; }
        public long Fee { get; set; }
        public long Wage { get; set; }
        public override string Describe() => $"Pazarlık teklifi {PlayerId}: bonservis {Model.Money.Format(Fee)}, maaş {Model.Money.Format(Wage)}";
    }

    /// <summary>Pazarlıktan vazgeç: oyuncu listeden çıkar.</summary>
    public sealed class NegotiateDropCommand : Command
    {
        public int PlayerId { get; set; }
        public override string Describe() => $"Pazarlıktan vazgeçildi {PlayerId}";
    }

    /// <summary>Menajer pazarlık evresini bitirdi (kalan listedekiler düşer); herkes bitirince draft kapanır.</summary>
    public sealed class NegotiationDoneCommand : Command
    {
        public override string Describe() => "Pazarlık bitti";
    }

    /// <summary>İki seçenek (karar: "1 ay" kaldırıldı — üç düğme oyuncu sayfasında yıldızları boğuyordu): Week → 1 hafta (bir basamak), Full → tam rapor.</summary>
    public enum ScoutMode { Week, Full }

    /// <summary>Oyuncu sayfasından scout görevi: Week → 1 hafta (bir basamak, en çok good), Full → tam rapor (ücret ve süre kalan bilinmezliğe göre: vague ~2 ay / fair ~1 ay / good ~2 hafta, ±1 hafta). Ücret kasadan düşer.</summary>
    public sealed class ScoutPlayerCommand : Command
    {
        public int PlayerId { get; set; }
        public ScoutMode Mode { get; set; }
        public override string Describe() => $"Scout görevi {PlayerId} ({Mode})";
    }

    /// <summary>Komut sonucu: başarı/hata + kullanıcıya mesaj.</summary>
    public sealed class CommandResult
    {
        public bool Ok { get; set; }
        public string Message { get; set; }
        public static CommandResult Success(string msg = null) => new CommandResult { Ok = true, Message = msg };
        public static CommandResult Fail(string msg) => new CommandResult { Ok = false, Message = msg };
    }

    /// <summary>Gün ilerlerken çağrılan işleyiciler (maç günü, transfer AI, moral, finans…). Sırayla çalışır.</summary>
    public interface IDayProcessor
    {
        void OnDayStart(World world, GameSession session);
    }
}
