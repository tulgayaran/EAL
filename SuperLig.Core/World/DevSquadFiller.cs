using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;

namespace SuperLig.Core.WorldGen
{
    /// <summary>
    /// GEÇİCİ (kuruluş draft'ı yazılana kadar): insan kulüplerine test kadrosu doldurur ki Squad / oyuncu sayfaları
    /// kendi takımımızla denenebilsin. Havuzdan (Süper Lig dışı, aday liglerdeki kulüpler) rastgele; mevki dengeli
    /// (3 GK · 8 D · 8 M · 6 F = 25), OVR 68–80 arası (ORTA grup seviyesi). Draft gelince kaldırılır.
    /// Seed'e bağlıdır (aynı seed aynı test kadrosu).
    /// </summary>
    public static class DevSquadFiller
    {
        public static readonly (PositionGroup group, int count)[] Composition =
        {
            (PositionGroup.Goalkeeper, 3), (PositionGroup.Defender, 8), (PositionGroup.Midfielder, 8), (PositionGroup.Forward, 6)
        };

        public static void Fill(World world, int seed, int minOvr = 68, int maxOvr = 80)
        {
            var rng = new Random(unchecked(seed * 7919 + 17));
            var humans = world.Clubs.Where(c => c.IsHuman).OrderBy(c => c.Seat).ToList();
            if (humans.Count == 0) return;
            var candidateKeys = new HashSet<string>(world.Settings.CandidateLeagues);
            var pool = world.TransferPool
                .Where(p => p.ClubId.HasValue && candidateKeys.Contains(world.GetClub(p.ClubId.Value).LeagueKey))
                .Where(p => p.Ovr >= minOvr && p.Ovr <= maxOvr)
                .OrderBy(_ => rng.Next())
                .ToList();

            GameLog.Sub("GEÇİCİ test kadroları (draft yazılana kadar)");
            GameLog.Line($"Havuz: aday liglerde Süper Lig dışı kulüplerin OVR {minOvr}–{maxOvr} oyuncuları ({pool.Count}); her insan kulübüne 3 GK · 8 D · 8 M · 6 F.");
            foreach (var club in humans)
            {
                if (club.PlayerIds.Count > 0) continue;
                var taken = new List<Player>();
                foreach (var (group, count) in Composition)
                {
                    var picks = pool.Where(p => p.Position.Group() == group).Take(count).ToList();
                    foreach (var p in picks) { pool.Remove(p); world.MovePlayer(p, club); taken.Add(p); }
                }
                double best11 = club.Best11(world);
                GameLog.Line($"Koltuk {club.Seat} {club.Name}: {taken.Count} oyuncu, Best11 {best11:0.0} — " +
                             string.Join(", ", taken.OrderByDescending(p => p.Ovr).Take(5).Select(p => $"{p.Name} ({p.Position} {p.Ovr})")) + " …");
            }
        }
    }
}
