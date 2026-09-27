using System;
using System.Linq;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Sözleşme şartları (oyuncu sayfası ACTIONS › Contract details). Oyuncuda saklanan yalnızca yıllık maaş (Wage) ve bitiş yılı (ContractUntil: 30 Haziran); diğer
    /// kalemler haftalık maaştan türetilir ve ekranda gösterilir — finans sistemi gelince maç başına ödenecek: görünme ücreti haftalık maaşın %20'si, gol primi %15,
    /// asist primi %10, kullanılmayan yedek ücreti %5 (€500 adımına yuvarlanır). Madde (clause) sistemi ayrı karar (§11.13); ligde küme düşme yoktur, o madde de yoktur.
    /// Başlangıç: insan kulübünün draft'ta imzaladığı oyuncuda sezon başı; yapay zekâ oyuncusunda bilinmez ("—"). Bitiş yılı olmayan (eski kayıt) oyuncuda "—".
    /// </summary>
    public static class ContractTerms
    {
        public const double AppearancePct = 0.20, GoalPct = 0.15, AssistPct = 0.10, UnusedSubPct = 0.05;

        public static long Weekly(long annualWage) => annualWage / 52;
        private static long Step(double v) => (long)Math.Round(v / 500.0) * 500;
        public static long AppearanceFee(long annualWage) => Step(Weekly(annualWage) * AppearancePct);
        public static long GoalBonus(long annualWage) => Step(Weekly(annualWage) * GoalPct);
        public static long AssistBonus(long annualWage) => Step(Weekly(annualWage) * AssistPct);
        public static long UnusedSubFee(long annualWage) => Step(Weekly(annualWage) * UnusedSubPct);

        /// <summary>Sözleşme bitişi: 30 Haziran ContractUntil; yoksa null.</summary>
        public static DateTime? Expires(Player p) => p.ContractUntil > 0 ? new DateTime(p.ContractUntil, 6, 30) : (DateTime?)null;

        /// <summary>Sözleşme başlangıcı: insan kulübünün draft'ta imzaladığı oyuncuda sezon başı; diğerlerinde bilinmez.</summary>
        public static DateTime? Started(World world, Player p)
        {
            if (world?.Draft == null || !p.ClubId.HasValue) return null;
            var club = world.GetClub(p.ClubId.Value);
            if (club == null || !club.IsHuman) return null;
            return world.Draft.Transfers.Any(t => t.PlayerId == p.Id) ? world.Settings.SeasonStart : (DateTime?)null;
        }

        /// <summary>Kulübün toplam maaş yükü (A takımı + U21) içindeki pay (0–1).</summary>
        public static double WageShare(World world, Player p)
        {
            if (!p.ClubId.HasValue) return 0;
            var club = world.GetClub(p.ClubId.Value); if (club == null) return 0;
            long total = club.PlayerIds.Concat(club.YouthPlayerIds).Select(world.GetPlayer).Where(x => x != null).Sum(x => x.Wage);
            return total <= 0 ? 0 : (double)p.Wage / total;
        }

        /// <summary>Dünya kurulurken: bitiş yılı olmayan (yapay zekâ kulübü) oyunculara deterministik sözleşme bitişi — sezon başı yılı + 1…4 (33 yaş ve üstü 1…2).</summary>
        public static void AssignContractEnds(World world, int seasonYear, int seed)
        {
            foreach (var p in world.Players)
            {
                if (p.ContractUntil > 0 || !p.ClubId.HasValue) continue;
                var club = world.GetClub(p.ClubId.Value); if (club == null || club.IsHuman) continue;
                var rng = new Random(unchecked(seed * 17 + p.Id * 5 + 11));
                int years = p.Age >= 33 ? 1 + rng.Next(2) : 1 + rng.Next(4);
                p.ContractUntil = seasonYear + years;
            }
        }
    }
}
