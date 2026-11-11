using System;
using System.Linq;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Sözleşme şartları (oyuncu sayfası › Contract). Sözleşme yalnızca yıllık maaş (Wage) ve bitiş yılıdır (ContractUntil: 30 Haziran); görünme ücreti, gol / asist primi gibi
    /// sözleşme primleri YOKTUR (eskiden maaştan türetilip gösteriliyordu ama hiç ödenmiyordu; draft ve transferde pazarlığı da yok). Madde (clause) sistemi ayrı karar (§11.13); ligde küme düşme yoktur, o madde de yoktur.
    /// Başlangıç: insan kulübünün draft'ta imzaladığı oyuncuda sezon başı; yapay zekâ oyuncusunda bilinmez ("—"). Bitiş yılı olmayan (eski kayıt) oyuncuda "—".
    /// </summary>
    public static class ContractTerms
    {
        public static long Weekly(long annualWage) => annualWage / 52;

        /// <summary>Sözleşme bitişi: 30 Haziran ContractUntil; yoksa null.</summary>
        public static DateTime? Expires(Player p) => p.ContractUntil > 0 ? new DateTime(p.ContractUntil, 6, 30) : (DateTime?)null;

        /// <summary>Bitişe kalan tam ay sayısı (bugünden 30 Haziran'a; ay ve gün sınırına göre aşağı yuvarlanır; bitmişse 0; bitiş yoksa null). Ekranda "36 months left".</summary>
        public static int? MonthsLeft(Player p, DateTime today)
        {
            var e = Expires(p); if (e == null) return null;
            int m = (e.Value.Year - today.Year) * 12 + e.Value.Month - today.Month;
            if (e.Value.Day < today.Day) m--;
            return Math.Max(0, m);
        }

        /// <summary>"36 months left" · "1 month left" · "expires this month" · "expired"; bitiş yoksa boş.</summary>
        public static string MonthsLeftText(Player p, DateTime today)
        {
            var m = MonthsLeft(p, today); if (m == null) return "";
            if (Expires(p).Value < today.Date) return "expired";
            return m == 0 ? "expires this month" : m == 1 ? "1 month left" : $"{m} months left";
        }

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
