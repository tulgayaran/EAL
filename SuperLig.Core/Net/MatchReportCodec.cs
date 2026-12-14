using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using SuperLig.Core.Model;
using SuperLig.Core.Sim.Matches;

namespace SuperLig.Core.Net
{
    /// <summary>
    /// Maç raporunun ikili kodlaması (ağ; karar — tasarım §10.1 "Gün sonu yalnız host'ta"): çevrimiçi oyunda gün sonu maçlarını yalnız host oynatır, raporları bu kodlamayla
    /// tek pakette yollar (NetProtocol.Msg.DayEnd); öteki bilgisayarlar maçı oynatmadan raporu işler (GameSession.ReceiveDayEnd → ApplyDayEnd).
    /// Rapor EKSİKSİZ taşınır: GameSession.ApplyResult ve maç sonu ekranı raporun her alanını okuyabilir — eksik alan kopyaları ayrıştırır.
    /// MatchReport'a ya da parçalarına (MatchEvent, MatchChain, TeamStats, PlayerMatch, TacticUsage, TacticLogEntry) alan eklenince buraya da eklenir ve FormatVersion artar.
    /// Ondalıklar bit bit taşınır (çift duyarlık). Paket GZip ile sıkıştırılır (kayıt dosyasıyla aynı kitaplık).
    /// </summary>
    public static class MatchReportCodec
    {
        public const int FormatVersion = 2;   // 2: uzatma ve penaltı atışları (EtStartSeconds … PensAway)

        /// <summary>Günün raporları: maç anahtarı + rapor, liste sırasıyla (GameSession.PrepareDayEnd'in sırası). Sıkıştırılmış paket döner.</summary>
        public static byte[] EncodeDay(IList<string> keys, IList<MatchReport> reps)
        {
            using var ms = new MemoryStream();
            using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true))
            using (var w = new BinaryWriter(gz, Encoding.UTF8, true))
            {
                w.Write(FormatVersion); w.Write(reps.Count);
                for (int i = 0; i < reps.Count; i++) { w.Write(keys[i] ?? ""); Write(w, reps[i]); }
            }
            return ms.ToArray();
        }

        public static (string[] keys, MatchReport[] reps) DecodeDay(byte[] data)
        {
            using var ms = new MemoryStream(data);
            using var gz = new GZipStream(ms, CompressionMode.Decompress);
            using var r = new BinaryReader(gz, Encoding.UTF8);
            int ver = r.ReadInt32(); if (ver != FormatVersion) throw new InvalidDataException("gün sonu paketi sürümü " + ver);
            int n = r.ReadInt32(); if (n < 0 || n > 100000) throw new InvalidDataException("gün sonu paketi maç sayısı " + n);
            var keys = new string[n]; var reps = new MatchReport[n];
            for (int i = 0; i < n; i++) { keys[i] = r.ReadString(); reps[i] = Read(r); }
            return (keys, reps);
        }

        public static void Write(BinaryWriter w, MatchReport rep)
        {
            w.Write(rep.Seed); w.Write(rep.HomeName ?? ""); w.Write(rep.AwayName ?? ""); w.Write(rep.HomeGoals); w.Write(rep.AwayGoals);
            w.Write(rep.TotalSeconds); w.Write(rep.FirstHalfSeconds); w.Write(rep.AddedFirst); w.Write(rep.AddedSecond);
            w.Write(rep.EtStartSeconds); w.Write(rep.EtHalfSeconds); w.Write(rep.AddedEt1); w.Write(rep.AddedEt2);
            w.Write(rep.ShootoutSeconds); w.Write(rep.ShootoutEndSeconds); w.Write(rep.ShootoutFirst); w.Write(rep.PensHome); w.Write(rep.PensAway);
            // olaylar; zincirler olayları sıra numarasıyla gösterir (aynı nesneler)
            var index = new Dictionary<MatchEvent, int>(rep.Events.Count);
            w.Write(rep.Events.Count);
            for (int i = 0; i < rep.Events.Count; i++) { index[rep.Events[i]] = i; WriteEvent(w, rep.Events[i]); }
            w.Write(rep.Chains.Count);
            foreach (var c in rep.Chains)
            {
                w.Write(c.Index); w.Write(c.Team); w.Write(c.StartSecond); w.Write(c.EndSecond); w.Write((int)c.StartPhase); w.Write(c.Counter);
                w.Write(c.Shot); w.Write(c.Goal); w.Write(c.Xg); w.Write(c.Highlight); w.Write(c.Depth);
                w.Write(c.Events.Count);
                foreach (var e in c.Events)
                {
                    if (!index.TryGetValue(e, out int ix)) throw new InvalidDataException("zincir olayı rapor listesinde yok");
                    w.Write(ix);
                }
            }
            for (int t = 0; t < 2; t++)
            {
                var s = rep.Stats[t];
                w.Write(s.Goals); w.Write(s.Shots); w.Write(s.OnTarget); w.Write(s.Blocked); w.Write(s.BigChances); w.Write(s.Corners); w.Write(s.Fouls); w.Write(s.Yellows); w.Write(s.Reds); w.Write(s.Offsides);
                w.Write(s.Xg); w.Write(s.PossessionSeconds); w.Write(s.Chains); w.Write(s.FinalThirdEntries); w.Write(s.LongBalls); w.Write(s.Counters);
                w.Write(s.Tackles); w.Write(s.TacklesWon); w.Write(s.Interceptions); w.Write(s.Passes); w.Write(s.PassesOk);
            }
            w.Write(rep.Players.Count);
            foreach (var p in rep.Players)
            {
                w.Write(p.PlayerId); w.Write(p.Team); w.Write(p.Slot ?? ""); w.Write(p.Started); w.Write(p.OnSecond); w.Write(p.OffSecond); w.Write(p.Points); w.Write(p.ResultPts);
                w.Write(p.Goals); w.Write(p.Assists); w.Write(p.Shots); w.Write(p.OnTarget); w.Write(p.DuelsWon); w.Write(p.DuelsLost); w.Write(p.ChancesCreated); w.Write(p.Saves); w.Write(p.Fouls); w.Write(p.Yellow);
                w.Write(p.Red); w.Write(p.Injury.HasValue ? (int)p.Injury.Value : -1); w.Write(p.EnergyEnd);
            }
            for (int t = 0; t < 2; t++)
            {
                var u = rep.Usage[t];
                w.Write(u.FormSec.Length); foreach (var v in u.FormSec) w.Write(v);
                w.Write(u.StyleSec.Length); foreach (var v in u.StyleSec) w.Write(v);
                w.Write(u.MentSec.Length); foreach (var v in u.MentSec) w.Write(v);
                w.Write(u.OtherFormSec); w.Write(u.TotalSec);
            }
            foreach (var arr in Pairs(rep)) { w.Write(arr[0]); w.Write(arr[1]); }
            w.Write(rep.TacticLog.Count);
            foreach (var t in rep.TacticLog) { w.Write(t.At); w.Write(t.Minute ?? ""); w.Write(t.Team); w.Write(t.Kind ?? ""); w.Write(t.Who ?? ""); w.Write(t.Text ?? ""); }
        }

        public static MatchReport Read(BinaryReader r)
        {
            var rep = new MatchReport { Seed = r.ReadInt32(), HomeName = r.ReadString(), AwayName = r.ReadString(), HomeGoals = r.ReadInt32(), AwayGoals = r.ReadInt32() };
            rep.TotalSeconds = r.ReadInt32(); rep.FirstHalfSeconds = r.ReadInt32(); rep.AddedFirst = r.ReadInt32(); rep.AddedSecond = r.ReadInt32();
            rep.EtStartSeconds = r.ReadInt32(); rep.EtHalfSeconds = r.ReadInt32(); rep.AddedEt1 = r.ReadInt32(); rep.AddedEt2 = r.ReadInt32();
            rep.ShootoutSeconds = r.ReadInt32(); rep.ShootoutEndSeconds = r.ReadInt32(); rep.ShootoutFirst = r.ReadInt32(); rep.PensHome = r.ReadInt32(); rep.PensAway = r.ReadInt32();
            int ne = r.ReadInt32(); for (int i = 0; i < ne; i++) rep.Events.Add(ReadEvent(r));
            int nc = r.ReadInt32();
            for (int i = 0; i < nc; i++)
            {
                var c = new MatchChain { Index = r.ReadInt32(), Team = r.ReadInt32(), StartSecond = r.ReadInt32(), EndSecond = r.ReadInt32(), StartPhase = (MatchPhase)r.ReadInt32(), Counter = r.ReadBoolean() };
                c.Shot = r.ReadBoolean(); c.Goal = r.ReadBoolean(); c.Xg = r.ReadDouble(); c.Highlight = r.ReadInt32(); c.Depth = r.ReadDouble();
                int k = r.ReadInt32(); for (int j = 0; j < k; j++) c.Events.Add(rep.Events[r.ReadInt32()]);
                rep.Chains.Add(c);
            }
            for (int t = 0; t < 2; t++)
            {
                var s = rep.Stats[t];
                s.Goals = r.ReadInt32(); s.Shots = r.ReadInt32(); s.OnTarget = r.ReadInt32(); s.Blocked = r.ReadInt32(); s.BigChances = r.ReadInt32(); s.Corners = r.ReadInt32(); s.Fouls = r.ReadInt32(); s.Yellows = r.ReadInt32(); s.Reds = r.ReadInt32(); s.Offsides = r.ReadInt32();
                s.Xg = r.ReadDouble(); s.PossessionSeconds = r.ReadInt32(); s.Chains = r.ReadInt32(); s.FinalThirdEntries = r.ReadInt32(); s.LongBalls = r.ReadInt32(); s.Counters = r.ReadInt32();
                s.Tackles = r.ReadInt32(); s.TacklesWon = r.ReadInt32(); s.Interceptions = r.ReadInt32(); s.Passes = r.ReadInt32(); s.PassesOk = r.ReadInt32();
            }
            int np = r.ReadInt32();
            for (int i = 0; i < np; i++)
            {
                var p = new PlayerMatch { PlayerId = r.ReadInt32(), Team = r.ReadInt32(), Slot = r.ReadString(), Started = r.ReadBoolean(), OnSecond = r.ReadInt32(), OffSecond = r.ReadInt32(), Points = r.ReadDouble(), ResultPts = r.ReadDouble() };
                p.Goals = r.ReadInt32(); p.Assists = r.ReadInt32(); p.Shots = r.ReadInt32(); p.OnTarget = r.ReadInt32(); p.DuelsWon = r.ReadInt32(); p.DuelsLost = r.ReadInt32(); p.ChancesCreated = r.ReadInt32(); p.Saves = r.ReadInt32(); p.Fouls = r.ReadInt32(); p.Yellow = r.ReadInt32();
                p.Red = r.ReadBoolean(); int inj = r.ReadInt32(); p.Injury = inj < 0 ? (InjurySeverity?)null : (InjurySeverity)inj; p.EnergyEnd = r.ReadDouble();
                rep.Players.Add(p);
            }
            for (int t = 0; t < 2; t++)
            {
                var u = rep.Usage[t];
                int nf = r.ReadInt32(); u.EnsureForms(nf); for (int i = 0; i < nf; i++) { double v = r.ReadDouble(); if (i < u.FormSec.Length) u.FormSec[i] = v; }
                int ns = r.ReadInt32(); for (int i = 0; i < ns; i++) { double v = r.ReadDouble(); if (i < u.StyleSec.Length) u.StyleSec[i] = v; }
                int nm = r.ReadInt32(); for (int i = 0; i < nm; i++) { double v = r.ReadDouble(); if (i < u.MentSec.Length) u.MentSec[i] = v; }
                u.OtherFormSec = r.ReadDouble(); u.TotalSec = r.ReadDouble();
            }
            foreach (var arr in Pairs(rep)) { arr[0] = r.ReadInt32(); arr[1] = r.ReadInt32(); }
            int nt = r.ReadInt32();
            for (int i = 0; i < nt; i++) rep.TacticLog.Add(new TacticLogEntry { At = r.ReadDouble(), Minute = r.ReadString(), Team = r.ReadInt32(), Kind = r.ReadString(), Who = r.ReadString(), Text = r.ReadString() });
            return rep;
        }

        /// <summary>Takım başına ikişer sayılık sayaçlar (sabit sırayla).</summary>
        private static int[][] Pairs(MatchReport rep) => new[]
        {
            rep.ShoutScore, rep.KeeperSweeps, rep.KeeperSweepClears, rep.KeeperSweepWrong, rep.KeeperRushes, rep.KeeperRushCross,
            rep.KeeperClaims, rep.KeeperCatches, rep.KeeperPunches, rep.KeeperFlaps,
        };

        private static void WriteEvent(BinaryWriter w, MatchEvent e)
        {
            w.Write(e.Second); w.Write(e.At); w.Write(e.Minute); w.Write(e.Added); w.Write((int)e.Type); w.Write(e.Team); w.Write((int)e.Lane); w.Write((int)e.Phase);
            w.Write(e.PlayerId); w.Write(e.OtherId); w.Write(e.Success); w.Write((int)e.Chance); w.Write(e.Xg); w.Write(e.Margin); w.Write(e.Dist); w.Write((int)e.Outcome);
            w.Write(e.Severity.HasValue ? (int)e.Severity.Value : -1); w.Write(e.Chain); w.Write(e.Text ?? ""); w.Write(e.Secret); w.Write(e.HomeGoals); w.Write(e.AwayGoals);
        }

        private static MatchEvent ReadEvent(BinaryReader r)
        {
            var e = new MatchEvent { Second = r.ReadInt32(), At = r.ReadDouble(), Minute = r.ReadInt32(), Added = r.ReadInt32(), Type = (MatchEventType)r.ReadInt32(), Team = r.ReadInt32(), Lane = (Lane)r.ReadInt32(), Phase = (MatchPhase)r.ReadInt32() };
            e.PlayerId = r.ReadInt32(); e.OtherId = r.ReadInt32(); e.Success = r.ReadBoolean(); e.Chance = (ChanceType)r.ReadInt32(); e.Xg = r.ReadDouble(); e.Margin = r.ReadDouble(); e.Dist = r.ReadDouble(); e.Outcome = (ShotOutcome)r.ReadInt32();
            int sev = r.ReadInt32(); e.Severity = sev < 0 ? (InjurySeverity?)null : (InjurySeverity)sev; e.Chain = r.ReadInt32(); e.Text = r.ReadString(); e.Secret = r.ReadBoolean(); e.HomeGoals = r.ReadInt32(); e.AwayGoals = r.ReadInt32();
            return e;
        }
    }
}
