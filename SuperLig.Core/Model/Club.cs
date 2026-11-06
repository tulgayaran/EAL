using System;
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
        /// <summary>İnsan kulübünün seçtiği hazır amblem (StreamingAssets/Badges/&lt;id&gt;.png; "" = yok → renkli harf rozeti). Aynı sezonda iki insan kulübü aynı amblemi alamaz.</summary>
        public string BadgeId { get; set; } = "";
        public string StadiumName { get; set; }
        /// <summary>Stad: sekiz bölüm, kapasite ve bilet fiyatları (oyun başında herkese 50.000; FINANCES › Tickets). Seyirci ve bilet geliri Sim.Attendance ile.</summary>
        public Stadium Stadium { get; set; } = Stadium.Default();

        /// <summary>Oyun başı bütçe dağılımı (yalnızca insan kulüpleri; Allocated = ekrandan geçti).</summary>
        public ClubBudget Budget { get; set; } = ClubBudget.Default();

        /// <summary>Ligde mi (Premier League'in 20 takımından biri). Ad tarihseldir (lig eskiden Süper Lig'di).</summary>
        public bool InSuperLig { get; set; }
        /// <summary>Championship'te mi (bir alt lig, 24 kulüp; lige giremeyen İngiliz kulüpleri + veri setinin Championship kulüpleri). Kayıtta World.ChampionshipClubIds listesinden kurulur.</summary>
        public bool InChampionship { get; set; }
        /// <summary>Güç grubu (Best11'e göre; insan takımları için kuruluşta null).</summary>
        public Tier? Tier { get; set; }

        public List<int> PlayerIds { get; } = new List<int>();
        /// <summary>U21 kadrosu (altyapı; A takımından ayrı liste — Best11, maaş faturası ve kadro sayısına girmez). Draft kapanışında YouthAcademy kurar; şimdilik yalnızca insan kulüplerinde.</summary>
        public List<int> YouthPlayerIds { get; } = new List<int>();

        /// <summary>
        /// Tam tanınan oyuncular (id): scout'ların sunduğu draft listesi + ileride scout raporları. Kendi kadrosu hep tam tanınır.
        /// Diğerleri "kısmen tanınır": CA yıldızı ve nitelikler aralık olarak görünür (bkz. Knowledge) — tam tanımadan almak menajerin riski.
        /// </summary>
        public HashSet<int> KnownPlayerIds { get; } = new HashSet<int>();
        /// <summary>Pazarlıkta masadan kalkan oyuncular: bu kulüple bir daha görüşmez (dönmemek üzere).</summary>
        public HashSet<int> RefusedPlayerIds { get; } = new HashSet<int>();
        /// <summary>Scout listesi (id): draft'ta scout'ların sunduğu 250 oyuncu (draft kapanınca buraya kopyalanır) + ileride scout raporlarıyla keşfedilenler.
        /// Sezon boyunca bu oyuncular draft'taki bilgi derecesiyle görünür (full/good/fair/vague); listede OLMAYAN herkes vague (bkz. Knowledge). Scouting sayfası bunu listeler.</summary>
        public HashSet<int> ScoutedPlayerIds { get; } = new HashSet<int>();
        /// <summary>Kısa liste (oyuncu sayfasındaki ACTIONS › Add to shortlist): menajerin izlediği oyuncular; Transfer Centre'da listelenir. Kayıt ve ağda taşınır.</summary>
        public HashSet<int> ShortlistIds { get; } = new HashSet<int>();
        /// <summary>Scout raporları (oyuncu id → bilgi düzeyi 1 fair / 2 good; 3 = full → KnownPlayerIds'e geçer). Oyuncunun görünen düzeyi = max(liste derecesi, rapor).</summary>
        public Dictionary<int, int> ScoutReports { get; } = new Dictionary<int, int>();
        /// <summary>Süren scout görevleri (oyuncu sayfasından verilen; gün ilerledikçe biter, rapor yazılır).</summary>
        public List<ScoutAssignment> ScoutAssignments { get; } = new List<ScoutAssignment>();
        /// <summary>Scout görevlerine ödenen toplam ücret (€) — finans defteri gelince gider kalemi.</summary>
        public long ScoutingSpent { get; set; }

        /// <summary>Üç taktik yuvası (FM gibi): stil + mentalite + diziliş/kadro + aşinalık. Biri etkindir (ActiveTactic); maçta o oynanır.</summary>
        public Sim.Tactic[] Tactics { get; } = { new Sim.Tactic(), new Sim.Tactic(), new Sim.Tactic() };
        /// <summary>Antrenman takvimi (gün gün, sabah/öğleden sonra; TRAINING sayfası). Ayarlanmamış günler haftanın gününe göre şablon; yapay zekâ hep şablon.</summary>
        public Sim.TrainingSchedule Training { get; } = new Sim.TrainingSchedule();
        /// <summary>Takım antrenmanı alan seviyeleri (0–100; Attacking · Defending · Possession · Technical · Physical — Sim.TeamTraining). null = henüz kurulmadı (nötrle kurulur: TeamTraining.LevelsOf).</summary>
        public double[] TrainingLevels { get; set; }
        public int ActiveTactic { get; set; }
        /// <summary>Bu hafta antrenmanda çalışılan taktik yuvası (TRAINING sayfası): Tactical seansların aşinalık kazancı bu yuvaya yazılır; −1 = etkin taktik (varsayılan).</summary>
        public int TrainingTactic { get; set; } = -1;
        /// <summary>Üst üste resmî mağlubiyet sayısı (moral: 3+ olunca her mağlubiyet daha ağır çöker).</summary>
        public int LossRun { get; set; }
        public int TrainedTactic => TrainingTactic >= 0 && TrainingTactic < Tactics.Length ? TrainingTactic : Math.Max(0, Math.Min(Tactics.Length - 1, ActiveTactic));
        public Sim.Tactic Tactic => Tactics[Math.Max(0, Math.Min(Tactics.Length - 1, ActiveTactic))];
        /// <summary>Etkin taktiğin kadro seçimi (11 + 9 yedek). null = henüz seçilmedi (Quick Pick ya da Tactics ile).</summary>
        public Sim.Lineup Lineup { get => Tactic.Lineup; set => Tactic.Lineup = value; }

        // Finans
        /// <summary>Kasa bakiyesi (€): kasa hareketlerinin (bonservis, faiz, gelirler) toplamı; ayrılmış ama ödenmemiş bonservisler düşülmemiştir (TransferBudget'ta düşülür).</summary>
        public long Balance { get; set; }
        /// <summary>Finans defteri: gelir (+) ve gider (−) satırları tarih sırasıyla (Sim.Finance; FINANCES › Income / Expenditure). Kayıt ve ağda taşınır.</summary>
        public List<FinanceEntry> Ledger { get; } = new List<FinanceEntry>();
        /// <summary>
        /// Scout seviyesi 1–5 (sürekli): oyun başı scout bütçesinden (ScoutMin → 1, ScoutMax → 5; €10M → 1, €30M → 5). Tüm oyun boyunca
        /// tanınmayan oyuncuların belirsizliğini (Knowledge), ileride scout raporu hızını/kalitesini belirler. AI kulüpler 3.
        /// </summary>
        public double ScoutLevel
        {
            get
            {
                if (!IsHuman || Budget == null || Budget.Total <= 0) return 3;
                var c = GameConfig.Current;
                double t = c.ScoutMax > c.ScoutMin ? (double)(Budget.Scout - c.ScoutMin) / (c.ScoutMax - c.ScoutMin) : 0.5;
                return 1 + 4 * System.Math.Max(0, System.Math.Min(1, t));
            }
        }

        /// <summary>Transfer bütçesi — tek kasa: bonservisler ve sezon içi maaşlar buradan ödenir (oyun başında = Budget.Transfer).</summary>
        public long TransferBudget { get; set; }
        /// <summary>Alınan kredi anaparası (€; açık artırma öncesi sorulur, en çok LoanMaxPct × başlangıç bütçesi). Kasaya girer; geri ödeme/faiz finans sistemiyle.</summary>
        public long Loan { get; set; }
        /// <summary>Sonraki sezonun aylık sponsorluğu (€; 0 = ayar varsayılanı, ilk sezon herkese eşit) ve geçerli olduğu sezon numarası; sezon sonunda başarı puanından hesaplanır (Sim.Finance.SeasonSuccess).</summary>
        public long SponsorMonthly { get; set; }
        public int SponsorSeason { get; set; }
        /// <summary>Son biten sezonun başarı puanı (0–1; −1 = henüz yok): lig sırası, Avrupa, FA Cup — sponsorluk buradan.</summary>
        public double SeasonScore { get; set; } = -1;
        /// <summary>Kombine (sezonluk bilet) satışı: satıldığı sezon (0 = henüz yok), indirim yüzdesi, satılan adet ve gelir (Sim.SeasonTickets.Sell); bölüm bölüm adetler Stadium.Sections[i].SeasonTickets.</summary>
        public int SeasonTicketSeason { get; set; }
        public int SeasonTicketDiscountPct { get; set; }
        public int SeasonTicketsSold { get; set; }
        public long SeasonTicketRevenue { get; set; }

        public override string ToString() => $"{Name} [{Country}]";
    }

    /// <summary>Oyuncu sayfasından verilen scout görevi: bitiş gününde rapor gelir (Full=true → tam bilgi; değilse Steps basamak, en çok good).</summary>
    public sealed class ScoutAssignment
    {
        public int PlayerId { get; set; }
        public DateTime Start { get; set; }
        public DateTime Due { get; set; }
        public bool Full { get; set; }
        public int Steps { get; set; } = 1;
        public long Fee { get; set; }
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
