using System.Security.Cryptography;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Mimari değişikliklerde maç raporunun yanında bütün kareleri de karşılaştır.
    public void Integrity(TextWriter output, bool lowFamiliarity=false)
    {
        var jobs = Enumerable.Range(0, count).Select(MethodFixture).ToArray();
        var rows = new string[count];
        Parallel.For(0, count, Workers, i =>
        {
            var (a,b,seed) = jobs[i];
            if(lowFamiliarity) { a.Tactic.Familiarity=40; b.Tactic.Familiarity=70; }
            var sim = new MatchSim(world) { KeepFrames = true };
            var report = sim.Play(a,b,seed);
            CheckStats(report,seed);
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var stream = new MemoryStream(1024);
            using var writer = new BinaryWriter(stream);
            void Floats(float[]? data)
            {
                writer.Write(data?.Length ?? -1);
                if (data != null) foreach (float value in data) writer.Write(value);
            }
            void Bytes(byte[]? data)
            {
                writer.Write(data?.Length ?? -1);
                if (data != null) writer.Write(data);
            }
            if (sim.Frames.Count == 0) throw new InvalidDataException("Kare bulunamadı");
            foreach (var id in sim.FrameIds) writer.Write(id);
            foreach (var f in sim.Frames)
            {
                writer.Write(f.T);
                Floats(f.X); Floats(f.Y); Floats(f.TX); Floats(f.TY);
                Bytes(f.Role); Bytes(f.Flags);
                writer.Write(f.BallX); writer.Write(f.BallY); writer.Write(f.BallZ);
                writer.Write(f.FreeX); writer.Write(f.FreeY);
                writer.Write(f.Holder); writer.Write(f.Receiver); writer.Write(f.BallState);
                writer.Write(f.Lofted); writer.Write(f.IsShot); writer.Write(f.IsCross);
                writer.Write(f.Kick); writer.Write(f.Dead); writer.Write(f.Waste);
                writer.Write(f.DuelA); writer.Write(f.DuelB); writer.Write(f.Intercept); writer.Write(f.Kicker);
                writer.Flush();
                digest.AppendData(stream.GetBuffer(),0,(int)stream.Length);
                stream.SetLength(0);
            }
            rows[i] = $"{i},{seed},{sim.Frames.Count},{hash(report)},{Convert.ToHexString(digest.GetHashAndReset())}";
        });
        output.WriteLine("fixture,seed,frames,report,tracking");
        foreach (var row in rows) output.WriteLine(row);
    }
}
