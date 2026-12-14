using System;
using System.Collections.Generic;
using System.Linq;

namespace SuperLig.Core.Model
{
    /// <summary>Forma seçeneği (iç saha ve deplasman için aynı dört seçenek; renkler seçenekle gelir — kulübün ana ve ikinci rengi): Plain — düz, ana renk (yaka ve kol ağızları ikinci renk);
    /// PlainAlt — düz, ikinci renk (yaka ana renk); Stripes — ikinci renk zemin + ana renk dikey çubuklar (kollar ikinci renk); Halves — ikinci renk zemin + ana renk sol yarı ve sol kol.
    /// Sayı değerleri kayıtta (v100) ve ağda taşınır — sıra değişmez.</summary>
    public enum KitStyle : byte { Plain, Stripes, Halves, PlainAlt }
    /// <summary>Duran top listesi (Club.SetPieceTakers dizini; Squad › Set Pieces).</summary>
    public enum SetPieceKind : byte { Penalty, FreeKick, Corner }

    /// <summary>Menajer tatilinde transfer teklifleri (HOLIDAY penceresi › TRANSFER OFFERS): hepsini kabul · istenen fiyatı karşılayanı kabul · hepsini reddet. Sayı değerleri kayıtta (v130) ve ağda taşınır.</summary>
    public enum HolidayOffers : byte { AcceptAll, AskingPrice, RejectAll }

    /// <summary>MENAJER TATİLİ (tasarım §2.8 "Menajer tatili"; HolidayCommand): menajer tatildeyken kulübü yardımcı yönetir (GameSession.SeatAway — çevrimiçi vekilin düzeni) ve seçeneklerine göre
    /// transfer tekliflerini yanıtlar, maç kadrosunu ve taktiğini kurar. Seçenekler tatil bitince de kalır (sonraki pencere onlarla açılır). Yalnız insan kulübü; kayıtta v130.</summary>
    public sealed class ManagerHoliday
    {
        /// <summary>Menajer tatilde mi.</summary>
        public bool On { get; set; }
        /// <summary>Gidiş günü.</summary>
        public DateTime From { get; set; }
        /// <summary>Dönüş günü (o günün sabahı döner); null = süresiz (STOP'a kadar).</summary>
        public DateTime? Until { get; set; }
        public HolidayOffers Offers { get; set; } = HolidayOffers.RejectAll;
        /// <summary>Yalnız transfer listesindeki oyuncular satılır (öbürlerine gelen teklif reddedilir).</summary>
        public bool ListedOnly { get; set; }
        /// <summary>Maçlarda menajerin etkin taktiği oynanır (değilse yardımcı kendi taktiğini kurar — AiTactics).</summary>
        public bool UseTactics { get; set; } = true;
        /// <summary>Maçlarda menajerin ilk 11'i ve yedekleri oynar, oynayamayanın yerine o yerin en iyisi (Lineup.Caretaker); değilse yardımcı taktiğin dizilişinde en iyi kadroyu kurar. Taktik kullanılmıyorsa anlamsız.</summary>
        public bool UseSelection { get; set; } = true;
    }

    /// <summary>Kulüp: gerçek (FM27 verisi) ya da insan takımı (draft ile kurulur).</summary>
    public sealed class Club
    {
        public int Id { get; set; }
        public string Name { get; set; }
        /// <summary>Ekrandaki ad: puan cetvelindeki kısa ad ("Tottenham", "Wolves"; ClubNames.Short). Kaydedilmez — addan türetilir.</summary>
        public string DisplayName => ClubNames.Short(Name);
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
        /// <summary>Forma (Squad › Kits; KitCommand): iç saha ve deplasman ayrı seçilir, ikisinde de aynı dört seçenek (KitStyle — renkler seçenekle gelir). Varsayılan: iç saha Plain (ana renk),
        /// deplasman PlainAlt (ikinci renk). Görseller StreamingAssets/Kits (Game.Pages.Kits). v100.</summary>
        public KitStyle HomeKit { get; set; } = KitStyle.Plain;
        public KitStyle AwayKit { get; set; } = KitStyle.PlainAlt;
        /// <summary>Menajer tatili ve seçenekleri (HolidayCommand; yalnız insan kulübü). v130.</summary>
        public ManagerHoliday MgrHoliday { get; } = new ManagerHoliday();
        /// <summary>DURAN TOP VURUCULARI (Squad › Set Pieces; SetPieceCommand): penaltı, serbest vuruş ve korner için sıralı oyuncu listeleri (dizin = SetPieceKind; en çok GameConfig.SetPieceListMax).
        /// Maçta listedeki sırayla sahadaki ilk oyuncu vurur (MatchSim.ListedTaker); listeden sahada kimse yoksa motor kendi seçer. Serbest vuruş listesi yalnız kaleye MatchFreeKickFarDist m'den yakın vuruşta
        /// geçerlidir (uzaktakini topa en yakın kullanır). Kadrodan ayrılan oyuncu listede kalabilir: maçta sahada olmadığından sayılmaz, ekranda görünmez. Yalnız insan kulübü; v101.</summary>
        public List<int>[] SetPieceTakers { get; } = { new List<int>(), new List<int>(), new List<int>() };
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
        /// <summary>HAVUZ KULÜBÜ (karar; tasarım §2.1 "Oyuncu havuzu"): ligi kurulumda seçilmediği, kupa kulübü ya da Avrupa kura havuzunun kulübü de olmadığı hâlde oyuncu havuzu için yüklenen kulüp
        /// (GameConfig.PoolAllClubs; dünya kurulurken yazılır, kayıt v134). Maç oynamaz. Oyuncuları sezon içinde aranır, scout edilir ve transfer edilir; KURULUŞ DRAFT'INA GİRMEZ — scout
        /// listelerine ve ön seçime çıkmaz, draft kapanışının ikame / takviye / U21 havuzlarına ve sezon içi kadro tabanına oyuncu vermez (yalnız pazarda işlem görür); personeli havuzdadır.</summary>
        public bool PoolOnly { get; set; }
        /// <summary>FM27'NİN KULÜP İTİBARI (karar; tasarım §3.3 "Kulüp dosyası"): FM'in ölçeğinde 1–10.000; dünya kurulurken kulüp dosyasından yüklenir (Data.ClubCsvLoader — FM27_Kulupler.dat)
        /// ve kayıtta taşınır. 0 = itibar verisi yok (insan kulübü; dosyada olmayan kulüp): itibar yerine kadronun Best XI'i kullanılır (Sim.ClubAppeal.RepOvr). Sezonla değişmez.</summary>
        public int Reputation { get; set; }
        /// <summary>HAVUZ KULÜBÜNÜN GÜCÜ (karar; tasarım §2.1 "Oyuncu havuzu"): havuz kulübünün (PoolOnly) oyunda yalnız kaliteli oyuncuları vardır. Kulübün gücü oyun dosyasındaki TAM kadrosundan
        /// yüklenirken hesaplanır (en iyi kaleci + en iyi 10 saha oyuncusunun OVR ortalaması — Best11 ile aynı hesap; Data.PlayerCsvLoader) ve burada saklanır. Best11 havuz kulübünde bu değeri
        /// döndürür: satış direnci, oyuncunun isteği ve kulüp karşılaştırmaları eksik kadroya göre değil kulübün gerçek gücüne göre işler. 0 = veri yok (Best11 kadrodan hesaplanır).
        /// Sezonla değişmez. Kayıt v136.</summary>
        public double PoolBest11 { get; set; }

        /// <summary>HAVUZ SÜZGECİ (karar; GameConfig.PoolMinOvr / PoolYouthAge / PoolYouthPotential): ligi oynanmayan kulübün oyuncusu oyuna girer mi — OVR'ı PoolMinOvr ve üstü ya da genç yetenek
        /// (yaşı PoolYouthAge ve altı, potansiyeli PoolYouthPotential ve üstü). Dünya kurulurken (PlayerCsvLoader) ve yıllık genç girişinde (GameSession.YouthIntake) aynı ölçü.</summary>
        public static bool PoolQuality(int ovr, int potential, int age)
        {
            var c = GameConfig.Current;
            return ovr >= c.PoolMinOvr || (age <= c.PoolYouthAge && potential >= c.PoolYouthPotential);
        }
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
        /// Sezon boyunca bu oyuncular draft'taki bilgi derecesiyle görünür (full/good/fair/none); listede OLMAYAN herkes none (bkz. Knowledge). Scouting sayfası bunu listeler.</summary>
        public HashSet<int> ScoutedPlayerIds { get; } = new HashSet<int>();
        /// <summary>Kısa liste (oyuncu sayfasındaki ACTIONS › Add to shortlist): menajerin izlediği oyuncular; Transfer Centre'da listelenir. Kayıt ve ağda taşınır.</summary>
        public HashSet<int> ShortlistIds { get; } = new HashSet<int>();
        /// <summary>Kadro kayıt listeleri (insan kulübü; Sim.Registration): [0] lig, [1] kupa, [2] Avrupa — her biri 20–25 A takımı oyuncusu (id); 21 yaş ve altı listede olmadan oynar. Kayıt ve ağda taşınır.</summary>
        public HashSet<int>[] Registered { get; } = { new HashSet<int>(), new HashSet<int>(), new HashSet<int>() };
        /// <summary>Scout raporları (oyuncu id → bilgi düzeyi 1 fair / 2 good; 3 = full → KnownPlayerIds'e geçer). Oyuncunun görünen düzeyi = max(liste derecesi, rapor).</summary>
        public Dictionary<int, int> ScoutReports { get; } = new Dictionary<int, int>();
        /// <summary>Bir haftalık scout görevlerinin vardığı yer (oyuncu id → belirsizlik çarpanının tavanı; karar — tasarım §5.4): görev oyuncuyu kesirli kademe olarak ilerletir (GameConfig.ScoutWeekGain),
        /// varılan yer çarpan olarak burada tutulur; Knowledge.Factor bunun üstüne çıkamaz. Kayıt v131.</summary>
        public Dictionary<int, double> ScoutFactors { get; } = new Dictionary<int, double>();
        /// <summary>SCOUT GÖRÜŞLERİ (karar — tasarım §5.4): oyuncu id → ona SON rapor veren scout (görev, iki haftalık rapor, ön scoutlama). Oyuncunun bu kulübe görünen değerleri o scoutun
        /// inandığı değerlerdir: her nitelikte kura — scoutun Judging niteliğine göre doğru sayıya ya da gerçeğin 1 altına / üstüne gider (Knowledge.Viewed / BeliefDev). Başka bir scout sonra
        /// rapor verirse onun görüşü geçer. Kaydı olmayan raporlu oyuncuda (v138 öncesi kayıt) kulübün scout seviyesi kullanılır. Kayıt v138.</summary>
        public Dictionary<int, ScoutView> ScoutViews { get; } = new Dictionary<int, ScoutView>();
        /// <summary>SCOUT RAPORLARININ TARİHİ VE ESKİMESİ (karar — tasarım §5.4 "Raporun eskimesi"; Sim.ScoutAge): oyuncu id → ona verilen SON scout raporunun günü, sıradaki kademe düşüşünün günü ve
        /// bu rapordan beri düşen kademe sayısı. Scoutların getirdiği her rapor yazar (iki haftalık rapor, scout görevi, ön scoutlama); oyuncu kulübe katılınca ya da futbolu bırakınca kayıt silinir.
        /// Scouting › Scout Reports sekmesi bu kayıtları listeler. Kayıt v140.</summary>
        public Dictionary<int, ScoutStamp> ScoutStamps { get; } = new Dictionary<int, ScoutStamp>();
        /// <summary>Süren scout görevleri (oyuncu sayfasından verilen; gün ilerledikçe biter, rapor yazılır). Her görev bir scoutundur (ScoutAssignment.ScoutId); scout aynı anda tek görev yapar.</summary>
        public List<ScoutAssignment> ScoutAssignments { get; } = new List<ScoutAssignment>();
        /// <summary>Scout görevlerine ödenen toplam ücret (€) — finans defteri gelince gider kalemi.</summary>
        public long ScoutingSpent { get; set; }
        /// <summary>SCOUT İŞLERİ (karar; tasarım §5.4 "Scout işleri"; Sim.ScoutJobs): talimatlı aramalar (ScoutSearch — her biri bir scoutun), rakip analizindeki scout (0 = yok; rakip
        /// raporunu hazırlayan) ve oyun başı atamasının yapılıp yapılmadığı. Öbür scoutlar genel taramadadır (ya da oyuncu izlemede — ScoutAssignments). Kayıt v147.</summary>
        public List<ScoutSearch> ScoutSearches { get; } = new List<ScoutSearch>();
        public int OppositionScoutId { get; set; }
        public bool ScoutDefaultsDone { get; set; }
        /// <summary>Talimatlı aramaların sıra numarası (ScoutSearch.Id).</summary>
        public int ScoutSearchSeq { get; set; }

        /// <summary>KOÇ İŞLERİ (karar; Sim.CoachJobs; tasarım §7.0 "Koç işleri"; yalnız insan kulübünde saklanır — yapay zekâ kulübünde atama her zaman otomatiktir): koç (World.Staff id) →
        /// işlerinin bit maskesi (CoachJob sırası: Attacking, Defending, Possession, Technical, Tactical, Youth, Physical, Goalkeeping). Birden çok işi olan koçun emeği bölünür. Kayıt v149.</summary>
        public Dictionary<int, int> CoachJobs { get; } = new Dictionary<int, int>();
        /// <summary>Koç işleri tablosu kuruldu mu: ilk otomatik dağıtım yapıldı (bir kez; draft kapanınca, eski kayıtta yüklemede — CoachJobs.Sync). Kurulmamışken etkiler otomatik dağıtımla hesaplanır.</summary>
        public bool CoachJobsSet { get; set; }

        /// <summary>Üç taktik yuvası (FM gibi): stil + mentalite + diziliş/kadro + talimatlar — hazır kombinasyonlar. Biri etkindir (ActiveTactic); maçta o oynanır. Aşinalık yuvada değil kulüptedir (Familiarity).</summary>
        public Sim.Tactic[] Tactics { get; } = { new Sim.Tactic(), new Sim.Tactic(), new Sim.Tactic() };
        /// <summary>KULÜBÜN TAKTİK AŞİNALIĞI (insan kulübü): diziliş / stil / mentalite seçenekleri başına değer (Sim.TacticFamiliarity). Yuvanın aşinalığı = Familiarity.Of(yuva).
        /// Yapay zekâ kulüplerinde kurulmaz (onlar AiStyleFam ile oynar).</summary>
        public Sim.TacticFamiliarity Familiarity { get; } = new Sim.TacticFamiliarity();
        /// <summary>Antrenman takvimi (gün gün, sabah/öğleden sonra; TRAINING sayfası). Ayarlanmamış günler haftanın gününe göre şablon; yapay zekâ hep şablon.</summary>
        public Sim.TrainingSchedule Training { get; } = new Sim.TrainingSchedule();
        /// <summary>Takım antrenmanı alan seviyeleri (0–100; Attacking · Defending · Possession · Technical · Physical — Sim.TeamTraining). null = henüz kurulmadı (nötrle kurulur: TeamTraining.LevelsOf).</summary>
        public double[] TrainingLevels { get; set; }
        public int ActiveTactic { get; set; }
        /// <summary>Üst üste resmî mağlubiyet sayısı (moral: 3+ olunca her mağlubiyet daha ağır çöker).</summary>
        public int LossRun { get; set; }
        public Sim.Tactic Tactic => Tactics[Math.Max(0, Math.Min(Tactics.Length - 1, ActiveTactic))];
        /// <summary>Etkin taktiğin kadro seçimi (11 + 9 yedek). null = henüz seçilmedi (Quick Pick ya da Tactics ile).</summary>
        public Sim.Lineup Lineup { get => Tactic.Lineup; set => Tactic.Lineup = value; }

        // Finans
        /// <summary>Genel bakiye (€, ekranda OVERALL BALANCE) — kulübün TEK kasası (FM gibi): kurulumda 0; draft kapanışında yönetimin koyduğu sabit açılış parası yatırılır (GameConfig.StartCash; StartFunds);
        /// bütün gelirler (bilet, kombine, maç günü, sponsorluk, ürün, TV, ödül, oyuncu satışı, kredi anaparası) girer; maaşlar, giderler (prim, yol, maç günü, scout görevi), bonservisler (oyuncu katıldığı gün),
        /// kredi taksiti ve faizi çıkar; eksiye düşebilir. Kalan transfer bütçesi buraya girmez (TransferBudget yönetimin iznidir). Kasa = Cash satırlarının toplamı (FinanceEntry.Cash).</summary>
        public long Balance { get; set; }
        /// <summary>Finans defteri: gelir (+) ve gider (−) satırları tarih sırasıyla (Sim.Finance; FINANCES › Income / Expenditure). Kayıt ve ağda taşınır.</summary>
        public List<FinanceEntry> Ledger { get; } = new List<FinanceEntry>();
        /// <summary>Teknik ekip ve scoutlar (World.Staff id'leri; Model.Staff). İnsan kulübünde draft'ın son adımında seçilir (StaffDraft); yapay zekâ kulübünde verideki gerçek ekibidir
        /// (dünya kurulurken bağlanır — Sim.StaffPool.Attach: en iyi StaffCoachMax koç + StaffScoutMax scout). Etkileri Sim.StaffEffects (her kulüpte aynı formül).</summary>
        public List<int> StaffIds { get; } = new List<int>();
        /// <summary>Personel bütçesi — teknik ekip ve scoutların YILLIK maaş tavanı (yönetimin izni; kasa değil). Kurulumda seçilir (SetBudgetCommand) ve oyun boyunca durur; transfer bütçesiyle
        /// arasında para her an kaydırılabilir (SetStaffBudgetCommand, FINANCES): personel bütçesine eklenen transfer bütçesinden düşer, tersi de. Alt sınırı kulübün personelinin yıllık maaş toplamıdır.</summary>
        public long StaffBudget { get; set; }
        /// <summary>Sim.StaffEffects'in sakladığı günlük kalite ölçüleri (personelden türetilir; kayda yazılmaz).</summary>
        public object StaffCache;
        /// <summary>Scout seviyesi 1–5 (sürekli): scout kadrosunun kalitesinden (Sim.StaffEffects.ScoutLevel — Judging Ability / Potential ortalaması ve scout sayısı). Tanınmayan oyuncuların
        /// belirsizliğini belirler (Knowledge). Yapay zekâ kulüpleri ve personel sistemi yokken 3. Dünya gerekir: Sim.StaffEffects.ScoutLevel(world, club) çağrılır (burada son hesaplanan değer).</summary>
        public double ScoutLevel { get; set; } = 3;

        /// <summary>Transfer bütçesi — kasa değil, yönetimin bonservise harcama İZNİ / SINIRI (FM'in transfer budget'ı): kurulumda = Budget.Transfer; draft bonservisleri ve draft kredisi onu oynatır (kasa draft'ta boştur),
        /// draft kapanışında sınır = kalan − draft'ta ayrılmış ilk yıl maaşları (kalan para kasaya girmez); sezon içi bonservis anlaşma günü sınırdan ayrılır (kasadan katılım günü çıkar), oyuncu satışının
        /// SaleToTransferBudgetPct'si ve kredi anaparası sınıra eklenir; kredi geri ödemesi sınırı değiştirmez. Teklif şartı: bonservis ≤ bu sınır.</summary>
        public long TransferBudget { get; set; }
        /// <summary>YAPAY ZEKÂ KULÜBÜNÜN SANAL TRANSFER BÜTÇESİ (karar; Sim.AiClubs — tasarım §9 "Yapay zekâ kulüplerinin pazarı"). AiBudget (€): her sezon kadro değerinden kurulur
        /// (AiBudgetSeason: hangi sezon için kuruldu; 0 = hiç), satış geliri eklenir, alımların bonservisi düşer; yalnız yapay zekâ kulübünde anlam taşır (kasa ve defterden bağımsızdır).
        /// AiBuysLeft: süren pazar döneminde kalan alım hakkı; AiWindow: hakkın çekildiği pazar dönemi (kapanış yılı × 100 + ay; 0 = pazar kapalı). Kayda girer (v132).</summary>
        public long AiBudget { get; set; }
        public int AiBudgetSeason { get; set; }
        public int AiBuysLeft { get; set; }
        public int AiWindow { get; set; }
        /// <summary>Krediler (FM gibi vadeli; Finans §3): her alış ayrı kredidir (açık artırma öncesi ve FINANCES › Debt and Loans'tan; toplam kalan anapara en çok LoanMaxPct × başlangıç bütçesi).
        /// Anapara kasaya ve transfer bütçesine (sınır) girer (draft'ta yalnız sınıra; kapanışta kalanla kasaya). Her ayın 1'inde her kredinin taksidi + kalan anapara × aylık faiz kasadan çıkar
        /// (GameSession.PayLoanInstalments; gider: Loan Repayments and Interest); kalan anapara her an ödenebilir (erken kapatma — yalnız kalan anapara, ceza yok).</summary>
        public List<ClubLoan> Loans { get; } = new List<ClubLoan>();
        public int NextLoanId { get; set; } = 1;
        /// <summary>Toplam kalan kredi anaparası (€).</summary>
        public long Loan => Loans.Sum(l => l.Outstanding);
        /// <summary>Bir sonraki ay başında ödenecek anapara taksitlerinin toplamı (€).</summary>
        public long LoanInstalmentDue() => Loans.Sum(l => l.InstalmentDue);
        /// <summary>Bir sonraki ay başında ödenecek faiz (€): her kredinin kalan anaparası × LoanInterestMonthlyPct.</summary>
        public long LoanInterestDue() => Loans.Sum(l => l.InterestDue);
        /// <summary>Bir sonraki ay başı ödemesi (€): taksitler + faiz.</summary>
        public long LoanNextPayment() => LoanInstalmentDue() + LoanInterestDue();
        /// <summary>En uzun kredinin kalan ay sayısı (0 = kredi yok).</summary>
        public int LoanMonthsLeft() => Loans.Count == 0 ? 0 : Loans.Max(l => l.MonthsLeft);
        /// <summary>Sonraki sezonun aylık sponsorluğu (€; 0 = ayar varsayılanı, ilk sezon herkese eşit) ve geçerli olduğu sezon numarası; sezon sonunda başarı puanından hesaplanır (Sim.Finance.SeasonSuccess).</summary>
        public long SponsorMonthly { get; set; }
        public int SponsorSeason { get; set; }
        /// <summary>Son biten sezonun başarı puanı (0–1; −1 = henüz yok): lig sırası, Avrupa, FA Cup — sponsorluk buradan.</summary>
        public double SeasonScore { get; set; } = -1;
        /// <summary>Menajer başarı sıralaması — BİTEN sezonların başarı puanı, sezon sırasıyla (1. sezon başta; Sim.ManagerRanking.CloseSeason, takvimdeki SeasonEnd günü yazar).
        /// Yalnız insan kulüplerinde dolar. Home › MANAGER RANKING › grafiği bunların birikimli toplamını çizer; süren sezonun puanı kayıtta tutulmaz (canlı hesaplanır).</summary>
        public List<int> SuccessSeasons { get; } = new List<int>();
        /// <summary>YAPAY ZEKÂ KULÜBÜNÜN TAKTİK AŞİNALIĞI, stil başına (0–100; dizin = TacticStyle). Yapay zekâ her stile tam aşina değildir: kendi stili yüksek, öteki stiller orta bir bantta kurayla başlar
        /// (AiTactics.InitStyleFamiliarity — dünya kurulurken) ve her hafta bir stil geliştirilir (AiTactics.WeeklyStyleTraining). Maçta oynanan stilin değeri taktiğin aşinalığıdır; maç içinde stil değişince
        /// geçilen stilin değeri geçerli olur. Hepsi 0 = kurulmamış (önceki sürümün kaydı): aşinalık 100 sayılır, haftalık gelişim işlemez.</summary>
        public double[] AiStyleFam { get; } = new double[5];
        public bool AiStyleFamSet { get { foreach (var v in AiStyleFam) if (v > 0) return true; return false; } }
        /// <summary>Kombine (sezonluk bilet) satışı: satıldığı sezon (0 = henüz yok), indirim yüzdesi, satılan adet ve gelir (Sim.SeasonTickets.Sell); bölüm bölüm adetler Stadium.Sections[i].SeasonTickets.</summary>
        public int SeasonTicketSeason { get; set; }
        public int SeasonTicketDiscountPct { get; set; }
        public int SeasonTicketsSold { get; set; }
        public long SeasonTicketRevenue { get; set; }

        public override string ToString() => $"{Name} [{Country}]";
    }

    /// <summary>Bir oyuncuya rapor veren scoutun kaydı: kim (ScoutId) ve raporu verdiği andaki Judging Player Ability / Judging Player Potential (1–20) — scout sonra ayrılsa da görüşü aynı kalır.</summary>
    public sealed class ScoutView
    {
        public int ScoutId { get; set; }
        public int Ability { get; set; }
        public int Potential { get; set; }
    }

    /// <summary>Bir oyuncunun scout raporunun tarihi (Club.ScoutStamps): Date — son raporun günü; Decay — bilginin bir kademe ineceği gün (rapordan GameConfig.ScoutReportLife ay sonra, kurayla;
    /// her düşüşte yeniden çekilir; DateTime.MaxValue = inecek kademe kalmadı ya da eskime kapalı); Drops — bu rapordan beri düşen kademe sayısı (yeni rapor sıfırlar).</summary>
    public sealed class ScoutStamp
    {
        public DateTime Date { get; set; }
        public DateTime Decay { get; set; }
        public int Drops { get; set; }
    }

    /// <summary>Oyuncu sayfasından verilen scout görevi: bitiş gününde rapor gelir (Full=true → tam bilgi; değilse Steps basamak, en çok good). ScoutId: görevi yapan scout (World.Staff id;
    /// 0 = belirsiz — v138 öncesi kayıttan gelen görev ya da scout kadrosu sistemi kapalı).</summary>
    public sealed class ScoutAssignment
    {
        public int PlayerId { get; set; }
        public int ScoutId { get; set; }
        public DateTime Start { get; set; }
        public DateTime Due { get; set; }
        public bool Full { get; set; }
        public int Steps { get; set; } = 1;
        public long Fee { get; set; }
    }

    /// <summary>Talimatlı aramada sözleşme durumu: hepsi · sözleşmesi bu sezon biten · serbest · transfer listesindeki.</summary>
    public enum ScoutSearchContract { Any, Expiring, FreeAgent, Listed }
    /// <summary>Talimatlı aramanın bölgesi: bütün dünya · kıta (federasyon — Sim.ScoutJobs.Continent) · ülke · lig. Oyuncunun yeri kulübünün ülkesi / ligidir (serbest oyuncuda uyruğu).</summary>
    public enum ScoutSearchRegion { World, Continent, Country, League }

    /// <summary>TALİMATLI ARAMA (karar; Sim.ScoutJobs): scoutun ölçütleri (mevkiler — boşsa hepsi, yaş aralığı, yetenek ve potansiyel
    /// YILDIZ ARALIĞI — CaMin / CaMax / PaMin / PaMax yarım yıldız biriminde: 2 = 1★ … 10 = 5★, 0 = sınırsız; en çok bonservis — kulübün tahmini değeri, sözleşme durumu),
    /// bölgesi ve süresi (hafta). Ücret başta ödenir (WeekFee × Weeks). Her haftanın sonunda scout bulduklarını Found'a ekler (oyuncu, bilgi düzeyi 2 good / 3 tam); süre bitince ya da iş yarıda
    /// bırakılınca liste menajere gelir. WeeksDone: tamamlanan hafta.</summary>
    public sealed class ScoutSearch
    {
        public int Id { get; set; }
        public int ScoutId { get; set; }
        public DateTime Start { get; set; }
        public int Weeks { get; set; } = 4;
        public long WeekFee { get; set; }
        public List<Position> Positions { get; } = new List<Position>();
        public int AgeMin { get; set; } = 16;
        public int AgeMax { get; set; } = 40;
        public int CaMin { get; set; }
        public int CaMax { get; set; }
        public int PaMin { get; set; }
        public int PaMax { get; set; }
        public long MaxFee { get; set; }
        public ScoutSearchContract Contract { get; set; }
        public ScoutSearchRegion Region { get; set; }
        public string RegionKey { get; set; } = "";
        public int WeeksDone { get; set; }
        public List<(int playerId, int level)> Found { get; } = new List<(int, int)>();
        public DateTime Due => Start.Date.AddDays(7 * Math.Max(1, Weeks));
        public long Fee => WeekFee * Math.Max(1, Weeks);
    }

    public static class ClubExtensions
    {
        /// <summary>En iyi 11: 1 kaleci + en iyi 10 saha oyuncusu (OVR'a göre); mevki dengesine bakılmaz. Ortalama OVR döner. Havuz kulübünde (PoolOnly — oyunda yalnız kaliteli oyuncuları vardır)
        /// verideki tam kadrosundan saklanan güç (Club.PoolBest11).</summary>
        public static double Best11(this Club club, World world)
        {
            if (club.PoolOnly && club.PoolBest11 > 0) return club.PoolBest11;
            var players = club.PlayerIds.Select(world.GetPlayer).Where(p => p != null).ToList();
            var gk = players.Where(p => p.IsGoalkeeper).OrderByDescending(p => p.Ovr).FirstOrDefault();
            var outfield = players.Where(p => !p.IsGoalkeeper).OrderByDescending(p => p.Ovr).Take(10).ToList();
            if (gk == null || outfield.Count < 10) return 0;
            return (gk.Ovr + outfield.Sum(p => p.Ovr)) / 11.0;
        }
    }

    /// <summary>Vadeli kredi (Club.Loans; Finans §3): alınan tutar, vade (ay; GameConfig.LoanTermMonths'tan seçilir), kalan anapara. Aylık anapara taksidi = tutar / vade (son taksit kalanı tamamlar);
    /// faiz her ay kalan anapara × LoanInterestMonthlyPct. Kısmi erken ödeme kalan anaparayı düşürür, taksit değişmez → kredi erken biter; kalanın tamamı ödenince kredi kapanır (listeden çıkar).</summary>
    public sealed class ClubLoan
    {
        public int Id { get; set; }
        public DateTime Taken { get; set; }
        public long Amount { get; set; }
        public int TermMonths { get; set; }
        public long Outstanding { get; set; }
        /// <summary>Sabit aylık anapara taksidi (€): tutar / vade yukarı yuvarlı (vade × taksit ≥ tutar; son taksit kalanı tamamlar).</summary>
        public long Instalment => TermMonths <= 0 ? Amount : Math.Max(1, (Amount + TermMonths - 1) / TermMonths);
        /// <summary>Bu ay başı ödenecek anapara (€): taksit, kalan daha azsa kalan.</summary>
        public long InstalmentDue => Math.Min(Instalment, Outstanding);
        /// <summary>Bu ay başı ödenecek faiz (€): kalan anapara × aylık yüzde.</summary>
        public long InterestDue => (long)Math.Round(Outstanding * GameConfig.Current.LoanInterestMonthlyPct / 100.0);
        /// <summary>Kalan taksit sayısı (ay).</summary>
        public int MonthsLeft => Outstanding <= 0 ? 0 : (int)Math.Ceiling(Outstanding / (double)Instalment);
    }
}
