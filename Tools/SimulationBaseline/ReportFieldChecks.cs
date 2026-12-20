using SuperLig.Core.Model;
using SuperLig.Core.Net;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    static void CheckOpeningShape(MatchReport report, int seed)
    {
        foreach (var usage in report.Usage)
            Expect(usage.ShapeLog.Count > 0 && usage.ShapeLog[0].second == 0, $"İlk diziliş zamanı {seed}");
    }

    // Kodlayıcının atladığı bir alan, iki raporun paket özeti aynı olsa da kaybolabilir.
    static void CheckReportFields(MatchReport a, MatchReport b, int seed)
    {
        Expect(a.Score == b.Score && a.TotalSeconds == b.TotalSeconds && a.Events.Count == b.Events.Count,
            $"Maç sonucu {seed}");
        Expect(a.Players.Select(p => (p.PlayerId,p.Yellow,p.Red,p.Dismissal,p.Injury,p.DuelsWon,p.DuelsLost,p.Fouls)).SequenceEqual(
            b.Players.Select(p => (p.PlayerId,p.Yellow,p.Red,p.Dismissal,p.Injury,p.DuelsWon,p.DuelsLost,p.Fouls))), $"Kart ve ihraç kaydı {seed}");
        CheckClockPacket(a,b);
        var left = MatchSummary.From(a);
        var right = MatchSummary.From(b);
        for (int t = 0; t < 2; t++)
        {
            Expect(a.Usage[t].ShapeLog.SequenceEqual(b.Usage[t].ShapeLog), $"Diziliş geçmişi {seed}/{t}");
            Expect(left.Shapes[t].Select(s => (s.Mask,s.Seconds,s.BigChances))
                .SequenceEqual(right.Shapes[t].Select(s => (s.Mask,s.Seconds,s.BigChances))), $"Diziliş özeti {seed}/{t}");
            var u = a.Stats[t]; var v = b.Stats[t];
            Expect((u.Tackles,u.TacklesWon,u.Dribbles,u.Fouls)==(v.Tackles,v.TacklesWon,v.Dribbles,v.Fouls),$"Müdahale raporu {seed}");
            var x = a.ShotsAt(t);
            var y = b.ShotsAt(t);
            Expect(x.FinishTotal == y.FinishTotal && x.Xgot == y.Xgot, $"Şut toplamları {seed}/{t}");
        }
        for (int i = 0; i < a.Events.Count; i++)
        {
            var e = a.Events[i];
            var f = b.Events[i];
            if ((e.At,e.Type,e.Team,e.PlayerId,e.OtherId,e.Outcome,e.Xg,e.Chance,e.Success,e.Dismissal,e.ContactId,e.ContactRisk,e.Severity) !=
                (f.At,f.Type,f.Team,f.PlayerId,f.OtherId,f.Outcome,f.Xg,f.Chance,f.Success,f.Dismissal,f.ContactId,f.ContactRisk,f.Severity))
                throw new InvalidDataException($"Olay sırası {seed}/{i}");
            var m = e.Measurement;
            var n = f.Measurement;
            if (m == null && n == null) continue;
            if (m == null || n == null || m.Probability != n.Probability || m.Xgot != n.Xgot ||
                m.Arrival != n.Arrival || m.KeeperId != n.KeeperId || m.ProtectedSave != n.ProtectedSave ||
                m.ContactPlayerId != n.ContactPlayerId || m.ContactX != n.ContactX || m.ContactY != n.ContactY ||
                m.ContactZ != n.ContactZ || m.Intent.Id != n.Intent.Id || m.Intent.KickedAt != n.Intent.KickedAt ||
                m.Intent.Style != n.Intent.Style || m.Intent.X != n.Intent.X || m.Intent.Y != n.Intent.Y ||
                m.Intent.Z != n.Intent.Z || m.Intent.AimY != n.Intent.AimY || m.Intent.AimHeight != n.Intent.AimHeight ||
                m.Intent.Speed != n.Intent.Speed || m.Intent.Xg != n.Intent.Xg)
                throw new InvalidDataException($"Şut ölçümü {seed}/{i}");
            Expect(e.IsShotVisible(m.Arrival - 0.01) == f.IsShotVisible(m.Arrival - 0.01) &&
                e.IsShotVisible(m.Arrival) == f.IsShotVisible(m.Arrival), $"Şut zamanı {seed}/{i}");
            if (m.KeeperId >= 0)
                Expect(a.KeeperAt(1-e.Team,m.KeeperId) == b.KeeperAt(1-e.Team,m.KeeperId), $"Kaleci {seed}/{i}");
        }
    }

    static MatchReport RoundTripReport(MatchReport report) =>
        MatchReportCodec.DecodeDay(MatchReportCodec.EncodeDay(new[]{"match"},new[]{report})).reps.Single();

    public void ReportFields(TextWriter file)
    {
        var missing = new MatchReport { TotalSeconds = 90 };
        missing.Events.Add(new MatchEvent { Type = MatchEventType.Chance, Team = 0, Outcome = ShotOutcome.Saved });
        var decoded = RoundTripReport(missing);
        Expect(decoded.Events.Single().Measurement == null && decoded.ShotsAt(0).FinishTotal == null &&
            decoded.ShotsAt(0).Xgot == null, "Ölçümsüz şut");

        var (a,b) = fixtures[0];
        file.WriteLine("seed,side,moved,shapeEntries,shots,measurements,xgot");
        for (int i = 0; i < count; i++)
        {
            int seed = 110001 + i, side = i % 2;
            var sim = new MatchSim(world);
            sim.Begin(Team(a),Team(b),seed);
            while (sim.Time < 600 && !sim.Done) sim.Step();
            sim.Begin(Team(a),Team(b),seed);
            CheckOpeningShape(sim.Report,seed);

            // On bir kişi sahadayken, iki adım arasında yeni dizilişe geç.
            while (!sim.Done && sim.Time < sim.Report.FirstHalfSeconds) sim.Step();
            var slots = sim.Live(side).Where(p => p.OnPitch).ToDictionary(p => p.Slot,p => p.PlayerId);
            bool moved = slots.Count == 11;
            var target = Lineup.FormationSlots("4-2-3-1");
            if (moved)
            {
                var from = slots.Keys.Except(target).OrderBy(k => k,StringComparer.Ordinal).ToArray();
                var to = target.Except(slots.Keys).OrderBy(k => k,StringComparer.Ordinal).ToArray();
                Expect(from.Length == to.Length && from.Length > 0, "Diziliş değişikliği");
                for (int j = 0; j < to.Length; j++)
                    Expect(sim.ApplyMove(side,slots[from[j]],to[j]), $"Mevki değişikliği {seed}");
            }
            while (!sim.Done) sim.Step();
            var r = sim.Report;
            var log = r.Usage[side].ShapeLog;
            if (moved) Expect(log.Any(x => x.second == r.FirstHalfSeconds && x.mask == Lineup.MaskOf(target)),
                $"Devre arası dizilişi {seed}");
            var remote = RoundTripReport(r);
            CheckReportFields(r,remote,seed);
            int shots = r.ShotsAt(0).Shots + r.ShotsAt(1).Shots;
            int measures = remote.Events.Count(e => e.Measurement != null);
            int xgot = remote.Events.Count(e => e.Measurement?.Xgot != null);
            Expect(shots > 0 && measures == shots, $"Ölçüm sayısı {seed}");
            file.WriteLine($"{seed},{side},{(moved?1:0)},{log.Count},{shots},{measures},{xgot}");
        }
    }
}
