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
    /// gerçek havuzdan (hiçbir yarışmada oynamayan kulüplerin — EuroDraw.Entrants dışındakilerin — yaş ≤ U21MaxAge, OVR U21SquadOvrMin–U21SquadOvrMax = 58–69 → CA 1★–2★ oyuncuları; serbestler hariç). Rastgele ama bütçeye bağlı:
    /// seviye L = U21 bütçesinin YouthMin → YouthMax arasındaki konumu (0–1); hedef ortalama OVR = Low + L·(High − Low) (vars. 68 → 71, ortalama ~1½★),
    /// oyuncu başına hedef ± Spread (vars. 3) rastgele. POTANSİYEL bant kotasıyla: her oyuncu için gösterilen PA aralığının üst ucuna göre bir bant çekilir
    /// (yüksek ≥ 3½★ / orta 2½–3★ / düşük &lt; 2½★ — GameConfig.U21PaHighStar / U21PaMidStar; paylar bütçe payına göre yüksek %8→16, düşük %25→10, orta kalan) ve o banttaki aday tercih edilir —
    /// böylece 25 gençten en çok 2–4'ü 3½★ ve üstü potansiyel gösterir, çoğunluk 2½–3★ (karar; gösterilen üst uç gerçek PA'dan en çok ½★ yukarıdadır — PotentialGenerator.AssignUncertainty).
    /// Gençler kulübün YouthPlayerIds listesine girer: A takımından ayrı (Best11, kadro sayısı ve maaş faturasına girmez; maaşları U21 bütçesinden sayılır).
    /// Seed ile deterministik. AI LİG KULÜPLERİ de U21 alır — dünya kurulurken (WorldBuilder; karar 2026-09-22: draft boyunca kulüp sayfalarında görünsün), güçlüden zayıfa:
    /// seviye Best11 OVR'ından (U21AiBest11Lo → 0, Hi → 1), kadro 25–30 (seviyeyle). İnsan kulüplerinin U21'i draft kapanışında (bütçe payı belli olunca), kalan havuzdan.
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

        /// <summary>U21 bütçesinden seviye 0–1 (YouthMin → 0, YouthMax → 1; €10M → 0, €35M → 1).</summary>
        public static double Level(Club club)
        {
            var c = GameConfig.Current;
            long youth = club.Budget != null && club.Budget.Total > 0 ? club.Budget.Youth : c.YouthDefault;
            double t = c.YouthMax > c.YouthMin ? (double)(youth - c.YouthMin) / (c.YouthMax - c.YouthMin) : 0.5;
            return Math.Max(0, Math.Min(1, t));
        }

        /// <summary>AI kulübü seviyesi 0–1: Best11 OVR, U21AiBest11Lo → 0, U21AiBest11Hi → 1.</summary>
        public static double AiLevel(World world, Club club)
        {
            var c = GameConfig.Current;
            double b = club.Best11(world);
            double t = c.U21AiBest11Hi > c.U21AiBest11Lo ? (b - c.U21AiBest11Lo) / (c.U21AiBest11Hi - c.U21AiBest11Lo) : 0.5;
            return Math.Max(0, Math.Min(1, t));
        }

        /// <summary>İnsan kulübü: seviye U21 bütçesi payından, kadro U21SquadSize.</summary>
        public static Result Build(World world, Club club, HashSet<int> taken, int seed, HashSet<int> protectedClubIds = null) => Build(world, club, taken, seed, Level(club), GameConfig.Current.U21SquadSize, protectedClubIds);

        /// <summary>Gençlik sözleşmesi (akademiye alınınca): maaş = model maaşı (WageModel.Estimate — OVR'dan, taban WageMin; dünya kurulurkenkiyle aynı, deterministik),
        /// bitiş = içinde bulunulan sezonun Haziran'ı + U21ContractYears − 1 (3 yılda ilk sezon 2027 → Haziran 2029). Maaş A takımı faturasına girmez, U21 aylık işletme payıdır (Youth Setup).</summary>
        public static void YouthContract(World world, Player p)
        {
            p.Wage = Rating.WageModel.Estimate(p);
            p.ContractUntil = SeasonEndYear(world) + Math.Max(1, GameConfig.Current.U21ContractYears) - 1;
        }

        /// <summary>İçinde bulunulan sezonun bittiği yıl (Haziran): ilk sezon başlangıç yılı + 1.</summary>
        public static int SeasonEndYear(World world) => world.Settings.SeasonStart.Year + Math.Max(1, world.Calendar?.Season ?? 1);

        /// <summary>AI lig kulübü: seviye Best11'den, kadro U21AiSizeMin → U21AiSizeMax.</summary>
        public static Result BuildAi(World world, Club club, HashSet<int> taken, int seed, HashSet<int> protectedClubIds = null)
        {
            var c = GameConfig.Current; double lv = AiLevel(world, club);
            return Build(world, club, taken, seed, lv, (int)Math.Round(c.U21AiSizeMin + lv * (c.U21AiSizeMax - c.U21AiSizeMin)), protectedClubIds);
        }

        /// <param name="protectedClubIds">Oyuncu alınmayan kulüpler (EuroDraw.Entrants — yarışmalarda oynayacak kulüpler; karar: maç oynayan kulüp oyuncu havuzu değildir). null: koruma yok.</param>
        public static Result Build(World world, Club club, HashSet<int> taken, int seed, double level, int size, HashSet<int> protectedClubIds = null)
        {
            bool Open(Player p) => p.ClubId.HasValue && (protectedClubIds == null || !protectedClubIds.Contains(p.ClubId.Value));
            var c = GameConfig.Current;
            var rng = new Random(unchecked(seed * 37 + club.Id * 101 + 5));
            var res = new Result { Level = level };
            res.TargetOvr = c.U21SquadOvrLow + res.Level * (c.U21SquadOvrHigh - c.U21SquadOvrLow);
            var pool = world.TransferPool.Where(p => Open(p) && !taken.Contains(p.Id) && p.Age <= c.U21MaxAge && p.Ovr >= c.U21SquadOvrMin && p.Ovr <= c.U21SquadOvrMax).ToList();
            // Yedek havuz: ana havuzda o mevkiye aday kalmadıysa (kaleci kıt: ~30 genç kaleci, 18 kulüp × 3 gerekir) OVR tabanı 10 aşağı (53+; en yakın OVR seçilir)
            var poolExt = world.TransferPool.Where(p => Open(p) && !taken.Contains(p.Id) && p.Age <= c.U21MaxAge && p.Ovr >= c.U21SquadOvrMin - 10 && p.Ovr < c.U21SquadOvrMin).ToList();

            // Şablon 25'ten büyük/küçük kadro için: şablon sırayla döner (fazlası GK/CB/RB…'ye, eksiği sondan kesilir)
            var slots = new List<Position[]>();
            while (slots.Count < size)
                foreach (var (positions, target) in Template) { for (int i = 0; i < target && slots.Count < size; i++) slots.Add(positions); }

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
                Player Pick(List<Player> from)
                {
                    Player bestP = null; double bestScore = double.MaxValue;
                    foreach (var pos in ordered)
                    {
                        foreach (var p in from)
                        {
                            if (taken.Contains(p.Id)) continue;
                            bool primary = p.Position == pos;
                            if (!primary && !p.AltPositions.Contains(pos)) continue;
                            int pb = PaBand(p, c);
                            double score = Math.Abs(p.Ovr - desired) + (primary ? 0 : 2.0)
                                         + (pb == band ? 0 : 4.0 + 2.0 * Math.Abs(pb - band))                // istenen potansiyel bandı dışı: ağır ceza (yine de bulunamazsa yakın bant)
                                         + rng.NextDouble() * 1.0;                                           // rastgelelik (aynı skorlu adaylar karışsın)
                            if (score < bestScore) { bestScore = score; bestP = p; }
                        }
                        if (bestP != null) break;   // ana/alternatif mevki bulunduysa sınıfın diğer mevkilerine geçme
                    }
                    return bestP;
                }
                var best = Pick(pool) ?? Pick(poolExt);
                if (best == null) { res.Missing++; continue; }
                world.MoveToYouth(best, club); taken.Add(best.Id); res.Players.Add(best);
                YouthContract(world, best);
                switch (PaBand(best, c)) { case 2: res.PaHigh++; break; case 1: res.PaMid++; break; default: res.PaLow++; break; }
            }
            string src = club.IsHuman ? $"U21 payı %{(club.Budget != null && club.Budget.Total > 0 ? 100.0 * club.Budget.Youth / club.Budget.Total : 0):0.#}" : $"Best11 {club.Best11(world):0.0}";
            GameLog.Line($"{club.Name}: {src} → seviye {res.Level:0.00}, hedef OVR {res.TargetOvr:0.0}, kadro {size} → {res.Players.Count} genç" +
                         (res.Players.Count > 0 ? $", ortalama OVR {res.Players.Average(p => p.Ovr):0.0} (CA {res.Players.Average(p => p.CurrentStars):0.00}★, en az {res.Players.Min(p => p.CurrentStars):0.0}★, en çok {res.Players.Max(p => p.CurrentStars):0.0}★), yaş {res.Players.Average(p => p.Age):0.0}, potansiyel ort. {res.Players.Average(p => p.Potential ?? p.Ovr):0.0} ({res.Players.Average(p => p.PotentialStars):0.00}★); gösterilen PA üst ucu: ≥{c.U21PaHighStar:0.#}★ {res.PaHigh}, {c.U21PaMidStar:0.#}–{c.U21PaHighStar - 0.5:0.#}★ {res.PaMid}, altı {res.PaLow}" : "") +
                         (res.Missing > 0 ? $"; bulunamayan {res.Missing}" : ""));
            GameLog.Line("   " + string.Join(", ", res.Players.Select(p => $"{p.Name} ({p.Position} {p.Ovr}/{p.Potential ?? p.Ovr}, {p.Age}, PA {p.PotentialRange.low:0.#}–{p.PotentialRange.high:0.#}★)")));
            return res;
        }
    }
}
