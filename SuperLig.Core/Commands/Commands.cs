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

    /// <summary>Oyun başı bütçe dağılımı (€): altı kalem; kalan nakit rezervi. Sınırlar BudgetRules'ta doğrulanır.</summary>
    public sealed class SetBudgetCommand : Command
    {
        public long MainTeam { get; set; }
        public long Facilities { get; set; }
        public long Stadium { get; set; }
        public long Scout { get; set; }
        public long Coach { get; set; }
        public long Youth { get; set; }
        public override string Describe() => $"Bütçe: ana takım {Model.Money.Format(MainTeam)}, tesis {Model.Money.Format(Facilities)}, stad {Model.Money.Format(Stadium)}, scout {Model.Money.Format(Scout)}, coach {Model.Money.Format(Coach)}, U21 {Model.Money.Format(Youth)}";
    }

    /// <summary>Draft istek listesine ekle / çıkar (varsa çıkarır, yoksa ekler). Liste dışı oyuncu → wildcard (en çok DraftWildcards).</summary>
    public sealed class DraftToggleCommand : Command
    {
        public int PlayerId { get; set; }
        public override string Describe() => $"Draft istek: {PlayerId}";
    }

    /// <summary>Draft istek listesini gönder (kurallar: min/max, kaleci, toplam değer ≤ ana takım bütçesi).</summary>
    public sealed class DraftSubmitCommand : Command
    {
        public override string Describe() => "Draft listesi gönderildi";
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
