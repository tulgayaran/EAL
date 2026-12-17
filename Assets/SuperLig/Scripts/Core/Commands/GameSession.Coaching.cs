using System;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;

namespace SuperLig.Core.Commands
{
    /// <summary>
    /// KOÇ İŞLERİ (karar; tasarım §7.0 "Koç işleri"; kurallar Sim.CoachJobs): Staff › Coaching tablosunun komutu (CoachJobCommand) — bir koçun bir işini açar / kapatır ya da oyuna dağıttırır
    /// (Ask Assistant to Assign). Koçun son işi kapatılamaz (CoachJobs.HasJob; Youth da iş sayılır). Antrenör çarpanları tablodan hesaplanır (Sim.StaffEffects); tabloyu değiştiren her komut saklanan ölçüleri siler (StaffEffects.Invalidate) — çarpanlar her kopyada o anki tablodan.
    /// </summary>
    public sealed partial class GameSession
    {
        private CommandResult CoachJobMove(int seat, CoachJobCommand cmd)
        {
            var club = World.GetHumanClub(seat);
            if (club == null) return CommandResult.Fail("no club");
            if (!StaffDraft.Enabled(World)) return CommandResult.Fail("There is no staff in this game");
            if (World.Draft != null && World.Draft.Active) return CommandResult.Fail("Coaching assignments open once the draft is over");
            if (CoachJobs.Sync(World, club)) StaffEffects.Invalidate(club);   // tablo kurulmamışsa ilk dağıtım; ayrılanların satırı
            if (!club.CoachJobsSet) return CommandResult.Fail("You have no coaches");
            var today = World.Calendar.Today;
            switch (cmd.Op)
            {
                case CoachJobOp.Auto:
                {
                    club.CoachJobs.Clear(); foreach (var kv in CoachJobs.Auto(World, club)) club.CoachJobs[kv.Key] = kv.Value;
                    StaffEffects.Invalidate(club);
                    GameLog.Event(today, $"koç işleri ({club.Name}): otomatik dağıtım — " + CoachJobsLine(club));
                    return CommandResult.Success("Your assistant has assigned the coaches");
                }
                case CoachJobOp.Set:
                {
                    var x = World.StaffOf(club).FirstOrDefault(s => s.Id == cmd.StaffId);
                    if (x == null || !CoachJobs.InTable(x)) return CommandResult.Fail("That coach is not on your staff");
                    if (cmd.Job < 0 || cmd.Job >= CoachJobs.Count) return CommandResult.Fail("Unknown coaching job");
                    var job = (CoachJob)cmd.Job;
                    if (!CoachJobs.Can(x, job)) return CommandResult.Fail($"{x.Name} cannot take {CoachJobs.Label(job)} work");
                    int mask = club.CoachJobs.TryGetValue(x.Id, out int m) ? CoachJobs.Clean(x, m) : 0;
                    mask = cmd.On ? mask | CoachJobs.Bit(job) : mask & ~CoachJobs.Bit(job);
                    if (!CoachJobs.HasJob(x, mask)) return CommandResult.Fail($"{x.Name} must keep at least one training");   // en az bir iş (karar; Youth da sayılır)
                    club.CoachJobs[x.Id] = mask; StaffEffects.Invalidate(club);
                    GameLog.Event(today, $"koç işleri ({club.Name}): {x.Name} — {CoachJobs.Label(job)} {(cmd.On ? "açıldı" : "kapandı")} ({CoachJobs.Jobs(mask)} iş); " + CoachJobsLine(club));
                    return CommandResult.Success();
                }
                default: return CommandResult.Fail("Unknown coaching command");
            }
        }

        /// <summary>Günlük satırı: işlerin kalitesi ("Attacking 0.64 · Defending 0.00 · …").</summary>
        private string CoachJobsLine(Club club)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return string.Join(" · ", CoachJobs.All.Select(j => $"{CoachJobs.Label(j)} {StaffEffects.JobQuality(World, club, j).ToString("0.00", inv)}"));
        }
    }
}
