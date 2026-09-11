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
