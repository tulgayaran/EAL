using System;
using System.Collections.Generic;
using SuperLig.Core.Sim.Matches;
using UnityEngine;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Maç ekranının sahne katmanı (§11.15): motorun (MatchSim) sakladığı adım karelerini gösterim saatine göre ara değerler; yer yüzdeye çevrilir
    /// (x saha boyu, y saha eni; ev sahibi ilk yarı sağa hücum eder, devre arasında takımlar yer değiştirir — ikinci yarının kareleri aynalanır), hareket yönü, topu tutan (uçuşta alacak olan) ve topun havadaki yüksekliği verilir.
    /// Hareket motorun kendisidir; burada hiçbir karar verilmez.
    /// </summary>
    internal sealed class MatchScene
    {
        public sealed class Actor
        {
            public int Id; public bool OnPitch, Moving, Active;
            public float X, Y;          // yüzde
            public float DX, DY;        // hareket yönü (yüzde birimi)
        }
        public readonly Dictionary<int, Actor> Actors = new Dictionary<int, Actor>();
        public float BallX = 50, BallY = 50, BallLift;
        public int Holder = -1;

        private readonly MatchSim _sim;
        private IReadOnlyList<int> _ids;

        public MatchScene(MatchSim sim) { _sim = sim; }

        /// <summary>t: gösterim saati (maç saniyesi). İkinci parametre uyumluluk için (kullanılmaz).</summary>
        public void Update(double t, double dt = 0)
        {
            var f = _sim.FrameAt(t, out var next); if (f == null) return;
            if (_ids == null || _ids.Count != f.X.Length) _ids = _sim.FrameIds;
            float u = next == null || next.T <= f.T ? 0f : Mathf.Clamp01((float)((t - f.T) / (next.T - f.T)));
            bool mirror = _sim.HalfTimeReached && t >= _sim.Report.FirstHalfSeconds;   // ikinci yarı: takımlar yer değiştirir (motor kendi çerçevesinde kalır, görüntü aynalanır)
            for (int i = 0; i < _ids.Count; i++)
            {
                int id = _ids[i];
                if (!Actors.TryGetValue(id, out var a)) { a = new Actor { Id = id }; Actors[id] = a; }
                float x0 = f.X[i], y0 = f.Y[i];
                a.OnPitch = x0 >= 0;
                if (!a.OnPitch) continue;
                float x1 = next != null && next.X[i] >= 0 ? next.X[i] : x0, y1 = next != null && next.Y[i] >= 0 ? next.Y[i] : y0;
                float x = x0 + (x1 - x0) * u, y = y0 + (y1 - y0) * u;
                if (mirror) { x = (float)MatchSim.L - x; y = (float)MatchSim.W - y; }
                a.X = x / (float)MatchSim.L * 100f; a.Y = y / (float)MatchSim.W * 100f;
                float dx = x1 - x0, dy = y1 - y0; if (mirror) { dx = -dx; dy = -dy; } float d = Mathf.Sqrt(dx * dx + dy * dy);
                a.Moving = d > 0.35f;   // adımda 0,35 m'den çok (≈ 0,7 m/s) → ok
                if (a.Moving) { a.DX = dx / (float)MatchSim.L * 100f / d; a.DY = dy / (float)MatchSim.W * 100f / d; }
            }
            float bx = f.BallX + ((next?.BallX ?? f.BallX) - f.BallX) * u, by = f.BallY + ((next?.BallY ?? f.BallY) - f.BallY) * u, bz = f.BallZ + ((next?.BallZ ?? f.BallZ) - f.BallZ) * u;
            if (mirror) { bx = (float)MatchSim.L - bx; by = (float)MatchSim.W - by; }
            BallX = bx / (float)MatchSim.L * 100f; BallY = by / (float)MatchSim.W * 100f; BallLift = Mathf.Clamp01(bz / 4.5f);
            Holder = f.Holder >= 0 ? f.Holder : f.Receiver;
            foreach (var a in Actors.Values) a.Active = a.OnPitch && a.Id == Holder;
        }
    }
}
