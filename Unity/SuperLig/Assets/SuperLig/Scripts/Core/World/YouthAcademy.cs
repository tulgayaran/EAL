using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;

namespace SuperLig.Core.WorldGen
{
    /// <summary>
    /// U21 kadrosu (altyapı) — draft kapanışında her insan kulübüne otomatik kurulur (bkz. tasarım "Kuruluş draft'ı › Kapanış › U21"):
    /// U21SquadSize (25) genç, her mevkiye (SquadFiller ile aynı 25'lik şablon: 3 GK · 4 CB · 2 RB · 2 LB · 2 CDM · 3 CM · 2 CAM · 4 kanat · 3 ST),
    /// gerçek havuzdan (lig dışı kulüplerin yaş ≤ U21MaxAge, OVR U21SquadOvrMin–U21SquadOvrMax = 63–74 → CA 1★–2★ oyuncuları; serbestler hariç). Rastgele ama bütçeye bağlı:
    /// seviye L = U21 bütçesi payının YouthMinPct → YouthMaxPct arasındaki konumu (0–1); hedef ortalama OVR = Low + L·(High − Low) (vars. 68 → 71, ortalama ~1½★),
    /// oyuncu başına hedef ± Spread (vars. 3) rastgele. POTANSİYEL bant kotasıyla: her oyuncu için gösterilen PA aralığının üst ucuna göre bir bant çekilir
    /// (yüksek ≥ 4★ / orta 2½–3½★ / düşük &lt; 2½★; paylar bütçe payına göre yüksek %8→16, düşük %25→10, orta kalan) ve o banttaki aday tercih edilir —
    /// böylece 25 gençten en çok 2–4ü 4★+ potansiyel gösterir, çoğunluk 2½–3½★ (karar: ilk sürümde neredeyse herkes 4–5★ görünüyordu).
    /// Gençler kulübün YouthPlayerIds listesine girer: A takımından ayrı (Best11, kadro sayısı ve maaş faturasına girmez; maaşları U21 bütçesinden sayılır).
    /// Seed ile deterministik. AI kulüplerine U21 kurulmaz (gençleri zaten A kadrolarında).
    /// </summary>
    public static class YouthAcademy
    {
        public sealed class Result { public List<Player> Players = new List<Player>(); public double Level, TargetOvr; public int Missing; public int PaHigh, PaMid, PaLow; }

        /// <summary>Gösterilen PA aralığının üst ucu (beyazlar dahil) — bant kotası buna göre.</summary>
        private static double PaTop(Player p) => p.PotentialRange.high;
        private static int PaBand(Player p, GameConfig c) => PaTop(p) >= c.U21PaHighStar ? 2 : PaTop(p) >= c.U21PaMidStar ? 1 : 0;

        private static readonly (Position[] positions, int target)[] Template =
        {
            (new[] { Position.GK }, 3),
            (new[] { Position.CB }, 4),
            (new[] { Position.RB }, 2),
            (new[] { Position.LB }, 2),
            (new[] { Position.CDM }, 2),
            (new[] { Position.CM }, 3),
            (new[] { Position.CAM }, 2),
            (new[] { Position.RM, Position.LM, Position.RW, Position.LW }, 4),
            (new[] { Position.ST, Position.CF }, 3),
        };

        /// <summary>U21 bütçesi payından seviye 0–1 (YouthMinPct → 0, YouthMaxPct → 1).</summary>
        public static double Level(Club club)
        {
            var c = GameConfig.Current;
            double pct = club.Budget != null && club.Budget.Total > 0 ? 100.0 * club.Budget.Youth / club.Budget.Total : c.YouthDefaultPct;
            double t = c.YouthMaxPct > c.YouthMinPct ? (pct - c.YouthMinPct) / (c.YouthMaxPct - c.YouthMinPct) : 0.5;
            return Math.Max(0, Math.Min(1, t));
        }

        public static Result Build(World world, Club club, HashSet<int> taken, int seed)
        {
            var c = GameConfig.Current;
            var rng = new Random(unchecked(seed * 37 + club.Id * 101 + 5));
            var res = new Result { Level = Level(club) };
            res.TargetOvr = c.U21SquadOvrLow + res.Level * (c.U21SquadOvrHigh - c.U21SquadOvrLow);
            var pool = world.TransferPool.Where(p => p.ClubId.HasValue && !taken.Contains(p.Id) && p.Age <= c.U21MaxAge && p.Ovr >= c.U21SquadOvrMin && p.Ovr <= c.U21SquadOvrMax).ToList();

            // Şablon 25'ten büyük/küçük U21SquadSize için: şablon sırayla döner (fazlası ST/CM/CB'ye, eksiği sondan kesilir)
            var slots = new List<Position[]>();
            while (slots.Count < c.U21SquadSize)
                foreach (var (positions, target) in Template) { for (int i = 0; i < target && slots.Count < c.U21SquadSize; i++) slots.Add(positions); }

            // Potansiyel bant kotası: kesin sayılar (rastgele değil, ki üst bant hiç şişmesin) — slotlara karışık dağıtılır
            double pHigh = (c.U21PaHighPctLo + res.Level * (c.U21PaHighPctHi - c.U21PaHighPctLo)) / 100.0;
            double pLow = (c.U21PaLowPctLo + res.Level * (c.U21PaLowPctHi - c.U21PaLowPctLo)) / 100.0;
            int nHigh = (int)Math.Round(slots.Count * pHigh), nLow = (int)Math.Round(slots.Count * pLow);
            var bands = Enumerable.Repeat(2, nHigh).Concat(Enumerable.Repeat(0, nLow)).Concat(Enumerable.Repeat(1, Math.Max(0, slots.Count - nHigh - nLow))).OrderBy(_ => rng.Next()).ToList();
            for (int si = 0; si < slots.Count; si++)
            {
                var positions = slots[si]; int band = bands[si];   // bu oyuncu için istenen potansiyel bandı
                double desired = Math.Max(c.U21SquadOvrMin, Math.Min(c.U21SquadOvrMax, res.TargetOvr + (rng.NextDouble() * 2 - 1) * c.U21SquadOvrSpread));
                var current = world.YouthOf(club).ToList();
                // Sınıf içinde en az kapsanan mevki önce (ana 2, alternatif 1 puan; eşitlikte şablon sırası)
                var ordered = positions.Select((pos, i) => (pos, i, n: current.Count(p => p.Position == pos) * 2 + current.Count(p => p.Position != pos && p.AltPositions.Contains(pos))))
                                       .OrderBy(x => x.n).ThenBy(x => x.i).Select(x => x.pos).ToArray();
                Player best = null; double bestScore = double.MaxValue;
                foreach (var pos in ordered)
                {
                    foreach (var p in pool)
                    {
                        if (taken.Contains(p.Id)) continue;
                        bool primary = p.Position == pos;
                        if (!primary && !p.AltPositions.Contains(pos)) continue;
                        int pb = PaBand(p, c);
                        double score = Math.Abs(p.Ovr - desired) + (primary ? 0 : 2.0)
                                     + (pb == band ? 0 : 4.0 + 2.0 * Math.Abs(pb - band))                // istenen potansiyel bandı dışı: ağır ceza (yine de bulunamazsa yakın bant)
                                     + rng.NextDouble() * 1.0;                                           // rastgelelik (aynı skorlu adaylar karışsın)
                        if (score < bestScore) { bestScore = score; best = p; }
                    }
                    if (best != null) break;   // ana/alternatif mevki bulunduysa sınıfın diğer mevkilerine geçme
                }
                if (best == null) { res.Missing++; continue; }
                world.MoveToYouth(best, club); taken.Add(best.Id); res.Players.Add(best);
                switch (PaBand(best, c)) { case 2: res.PaHigh++; break; case 1: res.PaMid++; break; default: res.PaLow++; break; }
            }
            GameLog.Line($"{club.Name}: U21 payı %{(club.Budget != null && club.Budget.Total > 0 ? 100.0 * club.Budget.Youth / club.Budget.Total : 0):0.#} → seviye {res.Level:0.00}, hedef OVR {res.TargetOvr:0.0} → {res.Players.Count} genç" +
                         (res.Players.Count > 0 ? $", ortalama OVR {res.Players.Average(p => p.Ovr):0.0} (CA {res.Players.Average(p => p.CurrentStars):0.00}★, en az {res.Players.Min(p => p.CurrentStars):0.0}★, en çok {res.Players.Max(p => p.CurrentStars):0.0}★), yaş {res.Players.Average(p => p.Age):0.0}, potansiyel ort. {res.Players.Average(p => p.Potential ?? p.Ovr):0.0} ({res.Players.Average(p => p.PotentialStars):0.00}★); gösterilen PA üst ucu: ≥{c.U21PaHighStar:0.#}★ {res.PaHigh}, {c.U21PaMidStar:0.#}–{c.U21PaHighStar - 0.5:0.#}★ {res.PaMid}, altı {res.PaLow}" : "") +
                         (res.Missing > 0 ? $"; bulunamayan {res.Missing}" : ""));
            GameLog.Line("   " + string.Join(", ", res.Players.Select(p => $"{p.Name} ({p.Position} {p.Ovr}/{p.Potential ?? p.Ovr}, {p.Age}, PA {p.PotentialRange.low:0.#}–{p.PotentialRange.high:0.#}★)")));
            return res;
        }
    }
}
