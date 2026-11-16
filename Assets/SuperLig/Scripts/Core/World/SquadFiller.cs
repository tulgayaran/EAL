using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.WorldGen
{
    /// <summary>
    /// Draft kapanışı — ligdeki AI kulüplerinin kadroları (bkz. tasarım "Kuruluş draft'ı › Kapanış"):
    /// 1) İKAME: insanların lig kulübünden aldığı her oyuncunun yerine, lig dışı bir kulüpten, aynı mevkiden ve nitelik profili ona EN BENZER oyuncu konur
    ///    (42 niteliğin FM ölçeğinde ağırlıklı RMS uzaklığı — mevkinin OVR ağırlığındaki nitelikler daha ağır; OVR ve yaş farkı ek ceza; OVR ±3, yaş ±6 tercih).
    /// 2) TAKVİYE: kadrosu TargetSquadSize (25) altında kalan lig kulüplerine, eksik mevki şablonuna göre (3 GK · 4 CB · 2 RB · 2 LB · 2 CDM · 3 CM · 2 CAM · 4 kanat · 3 forvet)
    ///    kulübün YEDEK seviyesine uygun (kadroda 12.–22. sıradaki oyuncuların ortalama OVR'ı ±3) oyuncular lig dışı kulüplerden alınır.
    /// İnsan kulüpleri doldurulmaz (kadrolarını kendileri kurar). Serbest oyuncular bu havuza girmez (insanlara kalır). Seed ile deterministik.
    /// </summary>
    public static class SquadFiller
    {
        public sealed class Summary
        {
            public int Replacements, Reinforcements, ReplacementsMissing, ReinforcementsMissing;
            /// <summary>Koltuk → (giden, gelen) çiftleri — inbox haberi için.</summary>
            public Dictionary<int, List<(Player gone, Player rep, Club club)>> BySeat = new Dictionary<int, List<(Player, Player, Club)>>();
        }

        /// <summary>Kadro şablonu (25): mevki sınıfı → hedef sayı. Kanat = RM/LM/RW/LW; forvet = ST (veride CF ana mevki olarak yok, alternatif olarak sayılır).</summary>
        private static readonly (string slot, Position[] positions, int target)[] Template =
        {
            ("GK", new[] { Position.GK }, 3),
            ("CB", new[] { Position.CB }, 4),
            ("RB", new[] { Position.RB }, 2),
            ("LB", new[] { Position.LB }, 2),
            ("CDM", new[] { Position.CDM }, 2),
            ("CM", new[] { Position.CM }, 3),
            ("CAM", new[] { Position.CAM }, 2),
            ("W", new[] { Position.RM, Position.LM, Position.RW, Position.LW }, 4),
            ("F", new[] { Position.ST, Position.CF }, 3),   // sıralama: ST önce (CF yalnızca alternatif)
        };

        public static Summary Run(World world, DraftState d)
        {
            var sum = new Summary();
            var rng = new Random(unchecked(world.Settings.Seed * 13 + 77));
            var taken = new HashSet<int>(d.Transfers.Select(t => t.PlayerId));

            // ---- 1) İkameler ----
            GameLog.Sub("İkameler (lig kulübünden alınan oyuncunun yerine en benzer profil)");
            foreach (var t in d.Transfers)
            {
                var from = t.FromClubId.HasValue ? world.GetClub(t.FromClubId.Value) : null;
                if (from == null || !from.InSuperLig || from.IsHuman) continue;
                var gone = world.GetPlayer(t.PlayerId);
                var rep = FindSimilar(world, gone, taken, rng, out double dist);
                if (rep == null) { sum.ReplacementsMissing++; GameLog.Line($"{from.Name}: {gone.Name} ({gone.Position} {gone.Ovr}, {gone.Age}) için ikame bulunamadı"); continue; }
                var repFrom = world.GetClub(rep.ClubId.Value);
                world.MovePlayer(rep, from); rep.JoinedOn = world.Calendar.Today; taken.Add(rep.Id); t.ReplacementId = rep.Id; sum.Replacements++;
                if (!sum.BySeat.TryGetValue(t.Seat, out var list)) sum.BySeat[t.Seat] = list = new List<(Player, Player, Club)>();
                list.Add((gone, rep, from));
                GameLog.Line($"{from.Name}: {gone.Name} ({gone.Position} {gone.Ovr}, {gone.Age}) → yerine {rep.Name} ({rep.Position} {rep.Ovr}, {rep.Age}, {repFrom.Name}); benzerlik uzaklığı {dist:0.00}");
            }

            // ---- 2) Takviye ----
            int target = world.Settings.TargetSquadSize;
            GameLog.Sub($"Takviye (lig kulüpleri {target}'e tamamlanır; yedek seviyesinde, eksik mevkilere)");
            foreach (var club in world.SuperLigClubs.Where(c => !c.IsHuman).OrderBy(c => c.Name, StringComparer.Ordinal))
            {
                int before = club.PlayerIds.Count;
                if (before >= target) continue;
                var added = new List<Player>();
                while (club.PlayerIds.Count < target)
                {
                    var squad = world.PlayersOf(club).ToList();
                    double level = DepthLevel(squad);
                    var slot = MostNeededSlot(squad);
                    var pick = FindReinforcement(world, ByNeed(squad, slot.positions), level, taken, rng);
                    if (pick == null) { sum.ReinforcementsMissing++; GameLog.Line($"{club.Name}: {slot.slot} için takviye bulunamadı (seviye {level:0})"); break; }
                    world.MovePlayer(pick, club); pick.JoinedOn = world.Calendar.Today; taken.Add(pick.Id); added.Add(pick); sum.Reinforcements++;
                }
                GameLog.Line($"{club.Name}: {before} → {club.PlayerIds.Count}; " + string.Join(", ", added.Select(p => $"{p.Name} ({p.Position} {p.Ovr}, {p.Age})")));
            }
            GameLog.Line($"Toplam: ikame {sum.Replacements} (bulunamayan {sum.ReplacementsMissing}), takviye {sum.Reinforcements} (bulunamayan {sum.ReinforcementsMissing})");
            return sum;
        }

        /// <summary>Lig dışı kulüplerin (serbest hariç) alınmamış oyuncuları.</summary>
        private static IEnumerable<Player> Pool(World world, HashSet<int> taken)
            => world.TransferPool.Where(p => p.ClubId.HasValue && !taken.Contains(p.Id));

        /// <summary>Giden oyuncuya en benzer aday: aynı mevki (yoksa alternatif mevkisi o olan, yoksa aynı sınıf); OVR ±3 ve yaş ±6 içinde, yoksa gevşetilir.</summary>
        public static Player FindSimilar(World world, Player gone, HashSet<int> taken, Random rng, out double bestDist)
        {
            bestDist = double.MaxValue;
            var pool = Pool(world, taken).Where(p => p.IsGoalkeeper == gone.IsGoalkeeper).ToList();
            foreach (var (ovrTol, ageTol) in new[] { (3, 6), (6, 10), (99, 99) })
            {
                var cands = pool.Where(p => Math.Abs(p.Ovr - gone.Ovr) <= ovrTol && Math.Abs(p.Age - gone.Age) <= ageTol).ToList();
                foreach (var tier in new Func<Player, bool>[] { p => p.Position == gone.Position, p => p.AltPositions.Contains(gone.Position), p => p.Position.Group() == gone.Position.Group() })
                {
                    Player best = null; double bestScore = double.MaxValue;
                    foreach (var p in cands.Where(tier))
                    {
                        double dist = Distance(gone, p, gone.Position);
                        double score = dist + 0.6 * Math.Abs(p.Ovr - gone.Ovr) + 0.15 * Math.Abs(p.Age - gone.Age) + rng.NextDouble() * 0.01;
                        if (score < bestScore) { bestScore = score; best = p; bestDist = dist; }
                    }
                    if (best != null) return best;
                }
            }
            return null;
        }

        /// <summary>
        /// Nitelik profili uzaklığı (FM ölçeği 1–20, ağırlıklı RMS): mevkinin OVR ağırlığındaki nitelikler daha ağır (w = 1 + ağırlık/2 → ağırlık 20 olan nitelik 11 kat),
        /// diğer görünür nitelikler 1 ağırlıkla (kalecide kaleci + mental + fizik; saha oyuncusunda kaleci nitelikleri dışında hepsi). 0 = aynı profil; 1 ≈ her nitelikte ~1 puan fark.
        /// </summary>
        public static double Distance(Player a, Player b, Position pos)
        {
            double s = 0, wsum = 0;
            foreach (var at in RelevantAttrs(pos.IsGoalkeeper()))
            {
                double w = 1 + RatingCalculator.WeightOf(pos, at) / 2.0;
                double dv = a.Attributes.Fm(at) - b.Attributes.Fm(at);
                s += w * dv * dv; wsum += w;
            }
            return wsum > 0 ? Math.Sqrt(s / wsum) : 0;
        }

        private static IEnumerable<Attr> RelevantAttrs(bool gk)
        {
            foreach (var (name, attrs) in AttrInfo.Groups)
            {
                if (gk && name == "Technical") continue;
                if (!gk && name == "Goalkeeping") continue;
                foreach (var a in attrs) yield return a;
            }
        }

        /// <summary>Yedek seviyesi: OVR'a göre sıralı kadroda 12.–22. oyuncuların ortalaması (kadro küçükse eldekilerin ortalaması − 2).</summary>
        public static double DepthLevel(List<Player> squad)
        {
            if (squad.Count == 0) return 65;
            var sorted = squad.OrderByDescending(p => p.Ovr).ToList();
            var depth = sorted.Skip(11).Take(11).ToList();
            return depth.Count >= 3 ? depth.Average(p => p.Ovr) : sorted.Average(p => p.Ovr) - 2;
        }

        private static (string slot, Position[] positions, int target) MostNeededSlot(List<Player> squad)
        {
            var best = Template[0]; int bestDeficit = int.MinValue;
            foreach (var t in Template)
            {
                int have = squad.Count(p => t.positions.Contains(p.Position));
                int deficit = t.target - have;
                if (deficit > bestDeficit) { bestDeficit = deficit; best = t; }
            }
            return best;
        }

        /// <summary>Sınıftaki mevkiler, en az kapsanandan (ana mevki 2, alternatif 1 puan) başlayarak; eşitlikte şablon sırası.</summary>
        private static Position[] ByNeed(List<Player> squad, Position[] positions)
            => positions.Select((pos, i) => (pos, i, n: squad.Count(p => p.Position == pos) * 2 + squad.Count(p => p.Position != pos && p.AltPositions.Contains(pos))))
                        .OrderBy(x => x.n).ThenBy(x => x.i).Select(x => x.pos).ToArray();

        /// <summary>Takviye adayı: sınıfın mevkileri ihtiyaç sırasıyla denenir — ana mevkisi o olan (yoksa alternatif mevkisi), OVR yedek seviyesine en yakın (önce ±3, sonra ±6, sonra herkes), 20–32 yaş tercih.</summary>
        private static Player FindReinforcement(World world, Position[] positions, double level, HashSet<int> taken, Random rng)
        {
            foreach (var pos in positions)
            {
                var pool = Pool(world, taken).Where(p => p.Position == pos || p.AltPositions.Contains(pos)).ToList();
                foreach (int tol in new[] { 3, 6, 99 })
                {
                    Player best = null; double bestScore = double.MaxValue;
                    foreach (var p in pool.Where(p => Math.Abs(p.Ovr - level) <= tol))
                    {
                        double score = Math.Abs(p.Ovr - level) + (p.Position == pos ? 0 : 1.5) + 0.2 * Math.Max(0, Math.Abs(p.Age - 26) - 6) + rng.NextDouble() * 0.5;
                        if (score < bestScore) { bestScore = score; best = p; }
                    }
                    if (best != null) return best;
                }
            }
            return null;
        }
    }
}
