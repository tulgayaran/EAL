using System.Collections.Generic;
using System.Linq;

namespace SuperLig.Core.Model
{
    /// <summary>Kulüp: gerçek (EA verisi) ya da insan takımı (draft ile kurulur).</summary>
    public sealed class Club
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string Country { get; set; }         // "İngiltere", "Almanya" …
        public string LeagueKey { get; set; }       // "İngiltere - Premier League"
        public string LeagueName { get; set; }      // "Premier League"

        /// <summary>İnsan menajerin takımı mı (4 koltuk).</summary>
        public bool IsHuman { get; set; }
        /// <summary>İnsan koltuğu numarası 0–3; AI kulüplerde -1.</summary>
        public int Seat { get; set; } = -1;
        public string ManagerName { get; set; }
        /// <summary>Kısa ad (3 harf, rozet/fikstür için): "GAL", "TM1". AI kulüplerde adın ilk 3 harfi.</summary>
        public string ShortName { get; set; }
        /// <summary>Forma/rozet renkleri, "#RRGGBB" (insan kulüpleri oyun başında seçer).</summary>
        public string PrimaryColor { get; set; } = "#3B5BDB";
        public string SecondaryColor { get; set; } = "#FFFFFF";
        public string StadiumName { get; set; }

        /// <summary>Oyun başı bütçe dağılımı (yalnızca insan kulüpleri; Allocated = ekrandan geçti).</summary>
        public ClubBudget Budget { get; set; } = ClubBudget.Default();

        /// <summary>Süper Lig'de mi (20 takımdan biri).</summary>
        public bool InSuperLig { get; set; }
        /// <summary>Güç grubu (Best11'e göre; insan takımları için kuruluşta null).</summary>
        public Tier? Tier { get; set; }

        public List<int> PlayerIds { get; } = new List<int>();

        /// <summary>
        /// Tam tanınan oyuncular (id): scout'ların sunduğu draft listesi + ileride scout raporları. Kendi kadrosu hep tam tanınır.
        /// Diğerleri "kısmen tanınır": CA yıldızı ve nitelikler aralık olarak görünür (bkz. Knowledge) — tam tanımadan almak menajerin riski.
        /// </summary>
        public HashSet<int> KnownPlayerIds { get; } = new HashSet<int>();

        /// <summary>Güncel kadro seçimi (11 + 9 yedek). null = henüz seçilmedi (Quick Pick ya da Tactics ile).</summary>
        public Sim.Lineup Lineup { get; set; }

        // Finans (iskelet; ayrıntılar sonra)
        public long Balance { get; set; }
        public long TransferBudget { get; set; }
        public long WageBudgetWeekly { get; set; }

        public override string ToString() => $"{Name} [{Country}]";
    }

    public static class ClubExtensions
    {
        /// <summary>En iyi 11: 1 kaleci + en iyi 10 saha oyuncusu (OVR'a göre); mevki dengesine bakılmaz. Ortalama OVR döner.</summary>
        public static double Best11(this Club club, World world)
        {
            var players = club.PlayerIds.Select(world.GetPlayer).Where(p => p != null).ToList();
            var gk = players.Where(p => p.IsGoalkeeper).OrderByDescending(p => p.Ovr).FirstOrDefault();
            var outfield = players.Where(p => !p.IsGoalkeeper).OrderByDescending(p => p.Ovr).Take(10).ToList();
            if (gk == null || outfield.Count < 10) return 0;
            return (gk.Ovr + outfield.Sum(p => p.Ovr)) / 11.0;
        }
    }
}
