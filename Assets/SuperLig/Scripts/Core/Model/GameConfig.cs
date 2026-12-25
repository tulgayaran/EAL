using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Oyun ayarları (kolay değiştirilsin diye kodun dışında): <c>GameConfig.json</c> — Unity'nin StreamingAssets klasöründe (tek kopya; konsol da oradan okur).
    /// Dosya yoksa ya da bir alan eksikse varsayılan kullanılır; oyun başında yüklenir (GameConfig.Load), her yer GameConfig.Current'ı okur.
    /// Buraya zamanla diğer ayar sabitleri de taşınır (eşikler, kura sayıları, sezon tarihleri…).
    /// </summary>
    [DataContract]
    public sealed class GameConfig
    {
        public const string FileName = "GameConfig.json";

        /// <summary>Herkese eşit başlangıç TRANSFER BÜTÇESİ (€). Kurulumda iki bütçe verilir: bu ve yıllık personel bütçesi (StaffBudgetDefault); toplamları sabittir ve aralarında tek
        /// kaydırıcıyla para kaydırılır (Model.BudgetRules; Finans §1). Kredi sınırının tabanıdır (LoanMaxPct).</summary>
        [DataMember(Order = 1)] public long StartingBudget = 800_000_000;   // karar: €800M — formül değerleriyle (Transfermarkt ölçeği) ortanca fiyattan OVR 78 kadroyu (bonservis + ilk yıl maaşı ≈ €673M) kurar, €127M artar

        /// <summary>Para adımı (€): kredi tutarları ve kısa yolları bu adıma yuvarlanır (Model.Money.Step / RoundStep).</summary>
        [DataMember(Order = 2)] public long BudgetStep = 1_000_000;
        /// <summary>İKİ BÜTÇENİN KAYDIRICISININ ADIMI (€; karar: €1M — Finans §1): personel bütçesi bu adımla oynar; sınırlar (StaffBudgetMin / Max / Default), oyun içi aralık ve komut
        /// bu adıma yuvarlanır (Model.BudgetRules.Step / RoundStep).</summary>
        [DataMember(Order = 2)] public long StaffBudgetStep = 1_000_000;

        /// <summary>Kurulumda sorulmayan, her insan kulübünde aynı olan kuruluş değeri (€): FacilitiesDefault — tesislerin kuruluş yatırımı (aylık bakım gideri bunun FacilitiesMonthlyPct'i;
        /// Finans §5.5).</summary>
        [DataMember(Order = 11)] public long FacilitiesDefault = 25_000_000;
        /// <summary>TEKNİK EKİP VE SCOUT (Tasarım "Teknik ekip ve scout kadrosu"; FM27'nin gerçek personeli — FM27_Personel.dat): draft'ın son adımında (oyuncular imzalandıktan sonra) her insan menajere kendi listesi sunulur — toplam 126 aday: genel koç StaffListCoaches (40),
        /// kaleci koçu StaffListGkCoaches (12), kondisyon koçu StaffListFitnessCoaches (12), fizyoterapist StaffListPhysios (12), scout StaffListScouts (50); liste yıldız bantlarından kurulur
        /// (StaffBandMinStars / StaffBandPct / StaffBandMin: her rolde 4–5★ en az 3, 3–3½★ en az 4, kalanı 2–2½★; herkes aynı dağılımı görür, kişiler farklı). En çok StaffCoachMax koç (dört tür toplam) ve StaffScoutMax scout seçilir; yıllık maaşlar toplamı personel bütçesine sığar, sonra her ay sonu Staff Wages gideri;
        /// sözleşme StaffContractYears sezon. Etkiler Sim.StaffEffects (antrenman çarpanları, toparlanma, sakatlık riski, fizyo ile sakatlık süresi, scout seviyesi, aynı anda görev sayısı = scout sayısı).</summary>
        [DataMember(Order = 17)] public int StaffCoachMax = 20, StaffScoutMax = 10, StaffListCoaches = 40, StaffListGkCoaches = 12, StaffListFitnessCoaches = 12, StaffListPhysios = 12, StaffListScouts = 50, StaffContractYears = 2;
        /// <summary>Personel listesinin YILDIZ BANTLARI (en iyiden): StaffBandMinStars bantların alt yıldız eşiği (4 → 4–5★, 3 → 3–3½★; altındakiler son bant — yıldızı StaffListMinStars'ın altındakiler listeye girmez),
        /// StaffBandPct bandın listedeki payı (%), StaffBandMin en az kişi; son bant listenin kalanı. Genel koç 40 → 4 / 10 / 26, 12 kişilik roller → 3 / 4 / 5, scout 50 → 5 / 13 / 32 (Sim.StaffDraft.BandTakes).</summary>
        [DataMember(Order = 175)] public double[] StaffBandMinStars = { 4, 3 };
        [DataMember(Order = 175)] public double[] StaffBandPct = { 10, 25 };
        [DataMember(Order = 175)] public int[] StaffBandMin = { 3, 4 };
        /// <summary>Personel adımında gönderim için en az koç (dört tür toplam) ve en az scout — altında SUBMIT STAFF kapalı, komut reddedilir (Sim.StaffDraft.Problems).</summary>
        [DataMember(Order = 177)] public int StaffCoachMin = 10, StaffScoutMin = 5;
        /// <summary>Personel listesine girebilmek için en az yıldız (kalite / 40): altındakiler menajerlere sunulmaz; yapay zekâ kulüplerinde ve havuzda dururlar.</summary>
        [DataMember(Order = 177)] public double StaffListMinStars = 2.0;
        /// <summary>ÖN SCOUTLAMA (draft kapanışı; Sim.StaffEffects.PreScout): her scout, kulübün scout listesinden (draft'ın 250'si) en değerli PreScoutPerScout oyuncuya bakar — scoutlar kaliteye göre sıraya girer,
        /// en iyi scout en değerlilere; yıldızı PreScoutGoodStars ve üstü scout oyuncuyu GOOD'a, altı FAIR'e çıkarır (bir basamak düşürmez, tam bilgi vermez). Çok scout → çok oyuncu; iyi scout → daha net.</summary>
        [DataMember(Order = 178)] public int PreScoutPerScout = 15;
        [DataMember(Order = 178)] public double PreScoutGoodStars = 3.0;
        /// <summary>PERSONEL BÜTÇESİ (Club.StaffBudget; Finans §1): teknik ekip ve scoutların YILLIK maaşlarına yönetimin izin verdiği tavan. Kurulumda StaffBudgetDefault ile gelir; transfer
        /// bütçesiyle arasında para tek kaydırıcıyla, 1'e 1 kaydırılır — kurulumda, draft'ın personel adımında ve sezon boyunca FINANCES'ta (StaffBudgetMin–StaffBudgetMax; alt sınır kulübün
        /// personelinin yıllık maaş toplamının altına inmez). Personel adımında seçilenlerin yıllık maaşları toplamı bunu aşamaz; maaşlar her ay sonu kasadan Staff Wages olarak ödenir.
        /// Ölçek (FM27'nin gerçek maaşları; Tasarım §7.0): Premier League kulüplerinin kendi ekibi (en iyi 20 koç + 10 scout) yılda €6M–€21M, ortanca €11M; bir menajerin listesindeki en iyi
        /// 30 kişi ortanca €6M, listelerin %80'inde €4M–€16M.</summary>
        [DataMember(Order = 176)] public long StaffBudgetMin = 2_000_000, StaffBudgetMax = 40_000_000, StaffBudgetDefault = 10_000_000;
        /// <summary>PERSONEL MAAŞININ ADIMI (karar: maaşlar küsuratsızdır ve YUKARI yuvarlanır — dünya kurulurken, Model.Staff.RoundWage / StaffCsvLoader): StaffWageHighFrom'un (€1M) altındaki
        /// maaş StaffWageStep'in (€1K), ondan büyüğü StaffWageStepHigh'ın (€0,1M) katına yukarı yuvarlanır — listede "€227K p/a", "€1.3M p/a". Maaşı olmayan kişi 0 kalır.</summary>
        [DataMember(Order = 176)] public long StaffWageStep = 1_000, StaffWageStepHigh = 100_000, StaffWageHighFrom = 1_000_000;
        /// <summary>PERSONEL MAAŞI KALİTEDEN (karar; Sim.StaffPool.ModelWages — dünya kurulurken, StaffCsvLoader.LoadInto): FM27'deki maaş kişinin kulübünün zenginliğini yansıtır, kaliteyle zayıf
        /// ilişkilidir (aynı yıldızda 10–20 kat fark). StaffWageFromQuality açıkken maaş kaliteden hesaplanır: rol başına eğri verideki maaşa oturtulur — yarım yıldız dilimlerinde (en az StaffWageFitMin
        /// kişi) maaşın logaritmasının ortancası, dilimin kalite ortancasına karşı, kişi sayısıyla ağırlıklı doğru (ln maaş = a + b × kalite) —, seviyesi rolün toplam maaşını korur; kişiye
        /// ± StaffWageSpreadPct % oynama (kişi başına kura) ve yıldızla büyüyen çarpan: StaffWageUplift [0,5★'da, 5★'da] (arası doğrusal) — toplam para verideki kadar + %20–40. Daha iyi olan hep daha pahalıdır (aynı kalitede ± oynama kadar fark). Kapalıyken verideki maaş aynen.</summary>
        [DataMember(Order = 176)] public bool StaffWageFromQuality = true;
        [DataMember(Order = 176)] public double StaffWageSpreadPct = 15, StaffWageFitMin = 10;
        [DataMember(Order = 176)] public double[] StaffWageUplift = { 1.2, 1.4 };
        /// <summary>YILDIZ PRİMİ (karar; StaffPool.ModelWages): StaffWagePremiumFrom (4★) ve üstünde maaşa ek çarpan, yarım yıldız başına StaffWagePremium'un sıradaki değeri — 4★ ×1,2 · 4,5★ ×1,5 · 5★ ×2
        /// (dizi bitince son değer). Üst yıldızlar doğrusaldan hızlı pahalanır; listenin en iyi 30'u €10M personel bütçesini bazı listelerde aşar (seçim gerekir).</summary>
        [DataMember(Order = 176)] public double StaffWagePremiumFrom = 4;
        [DataMember(Order = 176)] public double[] StaffWagePremium = { 1.2, 1.5, 2.0 };
        /// <summary>AÇILIŞ BAKİYESİ (Finans §2): draft kapanışında her insan kulübünün kasasına yönetimin koyduğu sabit para (Start-up Funds, €). Kalan transfer bütçesi kasaya GİRMEZ — FM gibi yönetimin bonservis harcama izni
        /// olarak durur. Maaşlar ve işletme giderleri her ay bu kasadan düşer; gelirler buraya girer; kasa eksiye düşebilir. Karar: 0 — açılış parası yok, kasa 0'dan başlar (defterde Start-up Funds satırı yazılmaz).</summary>
        [DataMember(Order = 16)] public long StartCash = 0;
        /// <summary>Oyuncu satışında bonservisin transfer bütçesine (sınıra) eklenen yüzdesi (FM'in "% of transfer revenue made available" ayarı); para kasaya tam girer.</summary>
        [DataMember(Order = 16)] public double SaleToTransferBudgetPct = 100;
        /// <summary>KREDİ (FM gibi vadeli; Finans §3): her menajer toplam başlangıç bütçesinin en çok %LoanMaxPct'i (€800M → €80M) kadar kredi alabilir — oyunun her anında FINANCES › Debt and Loans'tan
        /// (LoanCommand) ve ayrıca her açık artırmadan önce sorulan soruda (LoanDecideCommand); ikisi aynı limiti kullanır. Her alışta vade LoanTermMonths'tan seçilir (varsayılan ortadaki);
        /// her ayın 1'inde anapara taksidi (tutar / vade) + kalan anapara × %LoanInterestMonthlyPct (0,5) faiz kasadan düşer (GameSession.PayLoanInstalments; gider "Loan Repayments and Interest"),
        /// gelen kutusuna yazılır. Kalan anapara her an ödenebilir (erken kapatma, ceza yok; kısmi ödeme vadeyi kısaltır).</summary>
        [DataMember(Order = 16)] public double LoanMaxPct = 10, LoanInterestMonthlyPct = 0.5;
        [DataMember(Order = 16)] public int[] LoanTermMonths = { 12, 24, 36 };

        // ---- Maaş (yıllık, €) — bkz. WageModel. Listelerde yıllık gösterilir; haftalık (/52) yalnızca oyuncu sayfasında ek bilgi. ----
        /// <summary>OVR 70 → yıllık maaş (€). Her OVR puanı WagePerOvr ile çarpar: 60 €0,15M · 75 €1,3M · 80 €3,6M · 85 €10M · 90 €27M.</summary>
        [DataMember(Order = 17)] public double WageBaseAt70 = 500_000;
        [DataMember(Order = 18)] public double WagePerOvr = 1.22;
        [DataMember(Order = 19)] public long WageMin = 100_000;
        /// <summary>Oyuncu başına deterministik gürültü ±%.</summary>
        [DataMember(Order = 20)] public double WageNoisePct = 8;

        // ---- Piyasa değeri (bonservis) — bkz. MarketValue. KARAR: bütün oyuncuların değeri formülden gelir (Transfermarkt ölçeğine ayarlı; tasarım §4.5); oyun dosyasındaki FM27 değeri kullanılmaz. ----
        /// <summary>Tüm değerlere çarpan (1.0 = formülün ölçeği; 0.5 → her şey yarı fiyat). Bütçeye göre zorluk ayarı.</summary>
        [DataMember(Order = 21)] public double ValueScale = 1.0;
        /// <summary>Formülün OVR eğrisi — düğümler (artan OVR). Değerleri ValueCurveBase'te; iki düğüm arasında üstel ara değer, uçların dışında ilk / son parçanın eğimi sürer (MarketValue.OvrValue).</summary>
        [DataMember(Order = 23)] public int[] ValueCurveOvr = { 60, 65, 70, 75, 80, 85, 90 };
        /// <summary>OVR eğrisinin düğümlerindeki değer (€): 25 yaşında, mevki çarpanı 1,00 olan oyuncu. Transfermarkt'a ayarlıdır (2026 sonbaharı: Premier League kulüplerinin kadro değerleri,
        /// lig toplamları, dünyanın en değerlileri): OVR başına 70'e kadar ≈ ×1,43, 70–75 ×1,40, 75–80 ×1,23, 80 üstü ×1,14 — üstte fiyat sıkışır.</summary>
        [DataMember(Order = 24)] public double[] ValueCurveBase = { 70_000, 400_000, 2_400_000, 13_000_000, 37_000_000, 73_000_000, 140_000_000 };
        /// <summary>Oyuncu başına deterministik gürültü ±%.</summary>
        [DataMember(Order = 25)] public double ValueNoisePct = 10;
        /// <summary>Yaş çarpanı, 17'den 38'e (25 yaş = 1.00); 17 altı ilkini, 38 üstü sonuncuyu kullanır. Transfermarkt'ın yaş kuşaklarının en değerlilerine ayarlıdır; 33 yaş ve üstü
        /// ayrıca 1,5 kat yükseltilmiştir (karar: ünlü yaşlı oyuncular Transfermarkt'ta formülün verdiğinden değerlidir), 31–32 eğri 33'te sıçramasın diye ona bağlanır.</summary>
        [DataMember(Order = 26)] public double[] ValueAgeFactor = { 2.00, 1.83, 1.68, 1.54, 1.42, 1.32, 1.22, 1.10, 1.00, 0.90, 0.77, 0.65, 0.55, 0.43, 0.36, 0.32, 0.30, 0.24, 0.20, 0.18, 0.17, 0.165 };
        /// <summary>Mevki çarpanı (kaleci = 1.00).</summary>
        [DataMember(Order = 27)] public double ValuePosGK = 1.00, ValuePosCB = 1.37, ValuePosFB = 1.27, ValuePosDM = 1.33, ValuePosCM = 1.33, ValuePosAM = 1.28, ValuePosWM = 1.22, ValuePosW = 1.33, ValuePosST = 1.47;

        // ---- OVR (bkz. RatingCalculator): oyuncunun OVR'ı FM'in CA'sından gelir; niteliklerden hesaplanan ham mevki puanı (1–99) kalibrasyon tablosuyla aynı ölçeğe çevrilir ----
        /// <summary>CA → OVR: OVR = OvrCaBase + OvrCaSlope × CA (yuvarlanır; CA 1–200). Potansiyel aynı çevirmeyle PA'dan. 35 + 0,294 × CA: CA 100 → 64 · 150 → 79 · 187 → 90 · 200 → 94.</summary>
        [DataMember(Order = 33)] public double OvrCaBase = 35, OvrCaSlope = 0.294;
        /// <summary>Parçalı doğrusal tablo düğümleri: OvrCalibRaw[i] ham puan → OvrCalibOvr[i] OVR. Boşsa ham puan olduğu gibi kullanılır. Konsolun oyun-verisi komutu kantil eşlemeyle üretir
        /// (oyun dosyasındaki oyuncuların ham puan dağılımı → CA'dan çıkan OVR'ın dağılımı) ve bu dosyaya yazar; OvrCaBase / OvrCaSlope değişince komut yeniden çalıştırılır.</summary>
        [DataMember(Order = 33)] public double[] OvrCalibRaw = null;
        [DataMember(Order = 34)] public double[] OvrCalibOvr = null;

        // ---- U21 (altyapı) ----
        [DataMember(Order = 30)] public int U21MaxAge = 21;
        /// <summary>U21 havuzu: OVR bu değerin altında (Yamal gibi yıldızlar draft'ın konusu).</summary>
        [DataMember(Order = 31)] public int U21MaxOvr = 70;
        /// <summary>İNSAN KULÜPLERİNİN U21 DAĞITIMI (karar; WorldGen.YouthAcademy.Distribute — draft kapanışında bütün insan kulüplerine birlikte). Dört sınıf [A, B, C, D]; sınıfların büyüklüğü Premier League'in
        /// yapay zekâ kulüplerinin alt takım ortalamasındandır (kulüp başına PA 3★+ 3,9 genç); CA aralıkları o ortalamanın bir kademe üstündedir (karar: kadroda 1½★ gençler ve 1–2 tane 2★ olsun).
        /// U21ClassSize — sınıf başına genç (4 · 6 · 8 · 12 = 30; mevkiler YouthAcademy.ClassTemplate); U21ClassPaStar — sınıfın GERÇEK potansiyel eşiği, yukarıdan aşağı (A ≥ 3★, B 2½★, C 2★, D 1½★);
        /// U21ClassOvrMin / Max — sınıfın CA aralığı, OVR olarak (A 64–69 · B 60–67 · C 59–65 · D 54–60; 1★ < 64 · 1½★ 64–67 · 2★ 68–71); U21ClassOvrExt — bir yuvaya (sınıf + mevki) aday yetmezse alt sınır bu kadar aşağı açılır.
        /// U21MatchWeights — denklik ve eşitleme ağırlıkları: [0] OVR, [1] potansiyel (OVR ölçeği), [2] yaş, [3] gerçek PA yıldızı (yarım yıldız birimi — aynı sınıfta yıldız sayıları da eşitlensin),
        /// [4] piyasa değeri (milyon € — yalnız genel toplamı eşitlenir; karar: satışta kimse avantajlı başlamasın);
        /// U21AltPosPenalty — ana mevkisi yuvaya uymayan (alternatif mevkiyle giren) adayın denklik cezası. U21BalancePasses — eşitleme takasının en çok tur sayısı (iyileşme kalmayınca erken biter).</summary>
        [DataMember(Order = 292)] public int[] U21ClassSize = { 4, 6, 8, 12 };
        [DataMember(Order = 292)] public double[] U21ClassPaStar = { 3.0, 2.5, 2.0, 1.5 };
        [DataMember(Order = 292)] public int[] U21ClassOvrMin = { 64, 60, 59, 54 }, U21ClassOvrMax = { 69, 67, 65, 60 };
        [DataMember(Order = 292)] public int U21ClassOvrExt = 3, U21BalancePasses = 50;
        [DataMember(Order = 292)] public double[] U21MatchWeights = { 1.0, 1.0, 0.5, 4.0, 1.0 };
        [DataMember(Order = 292)] public double U21AltPosPenalty = 2.0;
        /// <summary>WONDERKID (karar; YouthAcademy.IsWonderkid): gerçek PA ≥ U21WonderPaStar (4½★) VE CA ≥ U21WonderCaStar (3½★ — "3★'tan büyük"; nitelik yıldızı) olan genç insan kulüplerine
        /// dağıtılmaz. İkisinden biri eksikse havuzdadır: CA'sı düşük yüksek potansiyelli genç A sınıfına girer.</summary>
        [DataMember(Order = 292)] public double U21WonderPaStar = 4.5, U21WonderCaStar = 3.5;
        /// <summary>U21 akademisi kurulurken (insan kulübünde draft kapanışı, yapay zekâda dünya kurulurken) her gence yazılan gençlik sözleşmesi (sezon): maaş model maaşı (WageModel; OVR'dan, taban WageMin),
        /// bitiş = içinde bulunulan sezonun Haziran'ı + (yıl − 1).</summary>
        [DataMember(Order = 167)] public int U21ContractYears = 3;
        /// <summary>Şut payı freni (maç motoru): aynı oyuncunun maçtaki MatchShotShareFrom'uncu şutundan itibaren çarpan MatchShotShareDamp^(n − From + 1) (varsayılan 3. şuttan 0,75, 0,56, 0,42 …): şut eşiği ÷ çarpan,
        /// altıpas / kesme pasına geliş tabanı ve şut faydası × çarpan, ceza sahasında arkadaşa bırakma × (1 / çarpan, en çok ×2), zayıf kafa eşiği ÷ çarpan; bire bir muaf.
        /// Yıldız forvet maçta 8–9 şut atıp takımın şutlarının üçte birini alıyor, sezonda 40–50 gol buluyordu (gerçek: 4–5 şut, %20–25 pay, 25–36 gol).</summary>
        [DataMember(Order = 168)] public double MatchShotShareDamp = 0.75; [DataMember(Order = 169)] public int MatchShotShareFrom = 3;
        /// <summary>Tehlikeli adama dikkat (maç motoru, markaj): maçta çok şut atan rakip öncelikle adam alınır (tehdit sırasında şut başına MatchStarMarkPri m öne, en çok 5 şut), daha uzaktan alınır (erişim ×(1 + MatchStarMarkReach × şut))
        /// ve 3. şutundan sonra daha sıkı tutulur (kale tarafı mesafesi ×(1 − MatchStarMarkTight × (şut − 2)), en çok 3 şut) — savunma maç içinde yıldıza alışır: yıldızın ceza sahasında serbest top alışı ve şut sayısı düşer.</summary>
        [DataMember(Order = 170)] public double MatchStarMarkPri = 2.0, MatchStarMarkReach = 0.06, MatchStarMarkTight = 0.08;
        /// <summary>Çalım düellosu (maç motoru — MatchSim.TryFeint ve Tackles'ta topla savunmacının üstüne giden sürücü): kazanma olasılığı = lojistik(MatchDuelSlope × (sürüş − savunma) + MatchDribbleBias), tavan
        /// MatchDribbleWinMax. MatchDribbleBias −0,405 = eşit nitelikte %40 (karar; gerçek Premier League ortalaması %36,7 — 0 iken %50: maçta 107 mücadeleyi sürücü kazanıyordu); nitelik farkı 5 puan → %56 / %26.</summary>
        [DataMember(Order = 171)] public double MatchDribbleBias = -0.405, MatchDribbleWinMax = 0.70;
        /// <summary>ÇALIMIN SINIRI (MatchSim; karar — topla 4–5 adam geçilmez, top paslaşılır). MatchDribbleChain: aynı sahiplikte geçilen her rakip sonraki ikili mücadeleyi kazanma olasılığını bu katsayıyla çarpar
        /// (0,70: %40 → %28 → %20 → %14). MatchTackleInPath: ceza sahası dışında, topla koşan sürücünün koşu yönünde (yönle arası MatchTackleInPathCos'tan — kosinüs; 0,5 = 60° — dar) ve 2,3 m içinde duran savunmacının
        /// adım başına müdahale fırsatı en az budur (× müdahale talimatı, en çok 1); sürücü savunmacının yanından mücadelesiz geçemez. MatchCarryTightSpace / MatchCarryTightK: topu tutanın en açık koridoru da
        /// darsa (alan eşiğin altında) sürüş faydası alan 0'da × MatchCarryTightK × (0,7 + 0,6 × Dribbling/20), eşikte × 1 (arası doğrusal) — önü kapalıyken pas. MatchCarryAfterBeat: bu sahiplikte geçtiği her rakip
        /// sürüş faydasını bu katsayıyla çarpar (adam geçen topu arkadaşına verir). "Geçilen rakip": kazanılan ikili mücadele ya da yanından koşup geçilen rakip — önde ve MatchPassedNear m içinde görülüp
        /// sonra 1 m+ geride kalan (MatchSim.TrackPassed; 0 = yalnız mücadeleler sayılır).</summary>
        [DataMember(Order = 320)] public double MatchDribbleChain = 0.70, MatchTackleInPath = 1.0, MatchTackleInPathCos = 0.5, MatchCarryTightSpace = 0.6, MatchCarryTightK = 0.45, MatchCarryAfterBeat = 0.6, MatchPassedNear = 3.0;
        /// <summary>İSTEK KOŞUSU ve KOŞU YOLUNA PAS (MatchSim; karar — oyuncular pas almak için boşluğa koşar, top koşana oynanır). Top ayaktayken ve MatchReqRunFrom m'den ilerideyken (88 m'ye kadar) topu tutanın
        /// 8–28 m çevresindeki orta saha / ileri oyuncu adım başına MatchReqRunChance × (0,5 + Off the Ball/20) × (0,6 + 0,8 × pas alımı talimatı) × (1 − 0,5 × yorgunluk) olasılıkla MatchReqRunLen m ilerideki
        /// boşluğa sprint atar (hedefin MatchReqRunRoom m içinde rakip yok, pas hattı açık, ofsayt değil); takımda yeni koşu MatchReqRunGap sn sonra, aynı oyuncu MatchReqRunCd sn sonra. Koşana yerden pasın faydası
        /// × (1 + MatchReqRunPass); koşana (istek koşusu, ver-kaç) verilen pas koşunun yoluna, uçuş süresinin MatchRunLead katı kadar öne oynanır. MatchOneTwoFrom: ver-kaç (pas verip 9 m ileri koşma) ve duvar pası
        /// primi bu metreden ileride (60 m'ye kadar yalnız orta saha / ileri oyuncu ve bekler); koşu alıcının hizasını MatchOneTwoBeyond m geçer, koşan pasçıya geri pasın faydası × (1 + MatchOneTwoPass).</summary>
        [DataMember(Order = 321)] public double MatchReqRunFrom = 30, MatchReqRunChance = 0.35, MatchReqRunGap = 2.0, MatchReqRunRoom = 4.0, MatchReqRunPass = 0.8, MatchRunLead = 1.0, MatchOneTwoFrom = 35, MatchOneTwoBeyond = 5, MatchOneTwoPass = 0.8;
        [DataMember(Order = 321)] public double[] MatchReqRunLen = { 8, 12 }, MatchReqRunCd = { 6, 9 };
        /// <summary>YARIŞMA SEREMONİSİ (maç ekranı — MatchPage.StartIntro / IntroTick; yalnız görüntü): maç öncesinde yarışmanın ikonu — müzik duyulmaya başladıktan MatchIntroIconDelay sn sonra — sahanın ortasında MatchIntroIconGrow sn'de MatchIntroIconFrom boyundan (tam boyun katı) yavaşça tam boya büyür, MatchIntroIconHold sn kalır,
        /// sonra MatchIntroIconFade sn'de MatchIntroIconExit katına büyüyerek ekrandan çıkar; boyu saha yüksekliğinin MatchIntroIconSize katı. Sonra ilk 11 kartı boş açılır ve oyuncular MatchIntroCardStep sn'de bir
        /// (iki takımdan birer oyuncu) yazılır, ardından yedekler MatchIntroSubStep sn'de bir (iki takımdan birer yedek, sahaların altında); yerleşim bitince seyirci yazısı MatchIntroAttDelay sn bekleyip gelir. Bütün seremoni yaklaşık 32 sn sürer. MatchReplayWipe: ağır çekim tekrarın başında ve sonunda (sonuna gelince ya da SKIP) aynı ikon bu kadar sn'de hızlanarak büyüyüp ekrandan çıkar (tekrar geçişi; 0 = geçiş yok).
        /// Dosyalar StreamingAssets kökünde (MatchAudio.IntroName / IntroMusicName): Premier League.png + Premier League.mp3, Champions League.png + start.mp3, Europa League.png + Europa.mp3, FA Cup.png + FA Cup.mp3; ikisi de yoksa seremoni yok, hazırlık maçında ve Championship'te hiç yok.</summary>
        [DataMember(Order = 322)] public double MatchIntroIconGrow = 4.5, MatchIntroIconHold = 0.5, MatchIntroIconFade = 2.5, MatchIntroIconSize = 0.95, MatchIntroCardStep = 1.2, MatchIntroAttDelay = 1.0, MatchIntroIconDelay = 2.0, MatchIntroIconFrom = 0.02, MatchIntroIconExit = 6.0, MatchReplayWipe = 1.0;
        /// <summary>Yarışma seremonisi, yedekler (yalnız görüntü — MatchPage.IntroTick): ilk 11 yazıldıktan sonra yedekler MatchIntroSubStep sn'de bir belirir (her adımda iki takımdan birer yedek; ilk yedek son oyuncudan bir adım sonra).</summary>
        [DataMember(Order = 323)] public double MatchIntroSubStep = 0.75;
        /// <summary>SEZON ÖNİZLEMESİ (Sim.SeasonPreviewModel, GameSession.SeasonPreviewDaily; tasarım §2.13): Premier League'in ilk maçından SeasonPreviewDaysBefore gün önce bütün menajerlere
        /// şampiyonluk oranlarıyla sezon tahmini gelir (o günkü kadrolardan; zar yok). Kulübün beklenen sezon puanı = Best11 × SeasonPreviewPointsPerOvr (ölçü: 1 OVR ≈ 5,5 puan),
        /// puanın belirsizliği SeasonPreviewSigma puan (standart sapma — büyüdükçe oranlar birbirine yaklaşır), en uzun oran SeasonPreviewMaxOdds-1.</summary>
        [DataMember(Order = 324)] public int SeasonPreviewDaysBefore = 1;
        [DataMember(Order = 324)] public double SeasonPreviewPointsPerOvr = 5.5, SeasonPreviewSigma = 12.0, SeasonPreviewMaxOdds = 5000;
        /// <summary>KONTRA — HIZLI ÇIKIŞ (karar: maçta gözle görülür kontra olur — top kapılır, hızlı çıkılır, rakip eksik yakalanır; MatchSim: BreakTrigger, BreakOn, BreakAdv, BreakStride, BreakWatch, Gain, hareket, PressBeaten, Decide; Maç Motoru §22.14).
        /// BAŞLAMA — top kazananın kendi yarı sahasında canlı kazanılır (kaleci ve duran top sayılmaz) ve topun kale tarafında en çok MatchBreakBehind + MatchBreakDial × (geçiş düğmesi − 0,5) × 2 rakip saha oyuncusu vardır
        /// (rakip eksik yakalandı — geçiş düğmesi 1,0: en çok 5 · 0,5–0,95: 4 · 0,5'in altı: 3 rakip); kontra o sahiplik sürerken, en çok MatchBreakTime + 6 sn sürer. Kontradaki takım için:
        /// HEMEN SÜRÜŞ — topu alanın önü boşsa (taşıma koridorunun alanı &gt; MatchBreakSpace) durup kontrol etmez, hemen koridora sürer ve karar süresi × MatchBreakDecide;
        /// UZUN ADIM — taşıma noktası aynı doğrultuda MatchBreakStride m uzar (sürücü ara noktada frenlemez; kale çizgisine 17 m'den, taç çizgisine 3 m'den çok yaklaşmaz);
        /// HIZ — koşu yönünde MatchBreakOpen m önü açık sürücünün sürüş çarpanı + MatchBreakCarry (en çok 0,97);
        /// KOŞUCU — hatta en az MatchBreakRunners koşucu (şekli koruyan takımda da);
        /// GEÇİLEN SAVUNMACI — en az MatchBreakPass m'lik ileri pasla geçilen rakipler MatchBreakTurn sn dönüş süresi alır (yavaş, müdahale yok);
        /// KARAR — bekleme × MatchBreakHold; pay = sayı durumu elverişliyken 1 (topun kale tarafındaki savunmacı ≤ topun 8 m gerisine kadar olan hücumcu + MatchBreakMen − 1), değilken 0,5:
        /// geri pas × (1 − (1 − MatchBreakBack) × pay), ileri pas / ara pas / önü açık sürüş × (1 + MatchBreakForward × pay).
        /// KONTRA SAYILMASI (zincir işareti MatchChain.Counter, yorum satırı, sayaç, haylayt): başlamış kontra MatchBreakTime sn içinde son üçlüğe (70 m) varır, topun yolu en az MatchBreakDist m,
        /// ortalama hızı en az MatchBreakSpeed m/s'dir ve girişte savunmacı ≤ hücumcu + MatchBreakMen'dir. MatchBreakBehind 0: kontra hiç başlamaz (kurallar kapalı).
        /// Ölçü (300 lig maçı, yapay zekâ taktikleri): sayılan kontra maç başına 3,7 (şutla biten 1,1 · gol 0,17); gol 2,28 → 2,42, şut 20,4 → 21,5, xG 2,65 → 2,83.</summary>
        [DataMember(Order = 325)] public double MatchBreakSpace = 0.45, MatchBreakDecide = 0.5, MatchBreakCarry = 0.10, MatchBreakOpen = 6, MatchBreakTurn = 0.8, MatchBreakPass = 8, MatchBreakMen = 1;
        [DataMember(Order = 325)] public double MatchBreakHold = 0.1, MatchBreakBack = 0.5, MatchBreakForward = 0.6, MatchBreakTime = 12, MatchBreakDist = 15, MatchBreakSpeed = 4, MatchBreakBehind = 4, MatchBreakDial = 1, MatchBreakRunners = 3, MatchBreakStride = 8;
        /// <summary>TALİMATIN SAHADAKİ YERİ (karar: savunma hattı, hücum genişliği ve hücum odağı talimatları sahada gözle görülür; MatchSim: blok kayması, bireysel hat, artçı savunma, WidthK, WingOff, yanal kayma, bek itişi; Maç Motoru §22.15).
        /// SAVUNMA HATTI — hat ve blok (Line − 0,5) × MatchLineShift m kayar (Much lower −7,6 … Much higher +7,6); en ileri hat sınırı (44 + 12 × pres) ve blok sınırı (50) (Line − 0,5) × MatchLineCap m (∓4);
        /// topta artçı savunmanın sınırı (Line − 0,5) × MatchLineRest m (∓3,2).
        /// HÜCUM GENİŞLİĞİ — hücum şeklinin eni ve destek açıklığı × (MatchWidthShape[0] + MatchWidthShape[1] × W); kanat oyuncusunun çizgiye uzaklığı MatchWidthWing[0] − MatchWidthWing[1] × W m (en az MatchWidthWing[2]);
        /// uzak kanattaki bekin çizgiye uzaklığı MatchWidthFarBack[0] − MatchWidthFarBack[1] × W m (8–26); son üçlükte top ortadayken kanat oyuncuları MatchWidthBox × (W − 0,5) m dışarıda / içeride; kanat oyuncusunun içeri kesme payı × (1 − MatchWidthCut × (W − 0,5) × 2) (0,2–1,8).
        /// HÜCUM ODAĞI — Left / Right wing: takım o yana MatchFocusLean m kayar, o yandaki alıcıya pas × (1 + MatchFocusPass × yanal konum); Both wings / Through the middle: şeklin eni × (1 ± MatchFocusSpread),
        /// kanat oyuncusu MatchFocusWing m dışarıda / içeride, kenardaki / ortadaki alıcıya pas × (1 ± MatchFocusWidePass × (2 × kenara yakınlık − 1)); odak alanındaki bekin itişi + MatchFocusPush.</summary>
        [DataMember(Order = 326)] public double MatchLineShift = 19, MatchLineCap = 10, MatchLineRest = 8, MatchWidthBox = 12, MatchWidthCut = 1;
        [DataMember(Order = 326)] public double[] MatchWidthShape = { 0.55, 1.05 }, MatchWidthWing = { 19.4, 20.8, 2.5 }, MatchWidthFarBack = { 27.4, 20.8 };
        [DataMember(Order = 326)] public double MatchFocusLean = 6, MatchFocusSpread = 0.12, MatchFocusWing = 4, MatchFocusPass = 0.55, MatchFocusWidePass = 0.60, MatchFocusPush = 0.30;
        /// <summary>TALİMATIN SAHADAKİ YERİ — öbür talimatlar (karar: her talimatın iki ucu sahada gözle ayırt edilir; Maç Motoru §22.15).
        /// TEMPO — karar süresi × max(0,35; 1 + MatchTempoDecide × (0,5 − T)); pas hızı × (1 + MatchTempoPass × (T − 0,5)); bekleme faydası × max(0,1; 1 − MatchTempoWait × (T − 0,5) × 2).
        /// PAS UZUNLUĞU — havadan eşiği 34 − MatchDirectAir × (D − 0,5) m; 35 m+ pasın uzaklık çarpanı (boş alıcıya 0,47, markajlıya 0,37) + MatchDirectLong × (D − 0,5) (en az 0,04);
        /// havadan pas çarpanlarının direktlik eğimi × MatchDirectLoft; kalecinin uzun seçeneği (kale vuruşunda 0,52, elindeki topta 0,42) + MatchDirectKeeper × (D − 0,5).
        /// UZAKTAN ŞUT — 22 m+ şut faydası × max(0,05; 1 + MatchLongShotWill × (LongShot − 0,5)); Encourage'ın zayıf pozisyondaki primi MatchLongShotBonus × (LongShot − 0,5)⁺ × 2.
        /// KARŞI PRES — pencerede (karşı pres payı varken) üçüncü presçi topa MatchCpPress3 m içindeyse gelir (0: yok).</summary>
        [DataMember(Order = 327)] public double MatchTempoDecide = 1.4, MatchTempoPass = 0.5, MatchTempoWait = 0.9;
        [DataMember(Order = 327)] public double MatchDirectLong = 0.75, MatchDirectLoft = 1.7, MatchDirectAir = 20, MatchDirectKeeper = 1.2;
        [DataMember(Order = 327)] public double MatchLongShotWill = 1.8, MatchLongShotBonus = 0.10, MatchCpPress3 = 22;
        /// <summary>Yıldız freni (maç motoru, bitiriş): aynı oyuncunun maçta 2. golünden itibaren her gol için −MatchStarGoalBrake logit (0,5: 2. gol ×0,61, 3. ×0,37 oran), 4. şutundan sonra her şut için −MatchStarShotBrake logit (0,15) — savunma ve kaleci tehlikeli adama alışır; hat-trick nadirleşir (eskiden 0,35 / 0,12).</summary>
        [DataMember(Order = 172)] public double MatchStarGoalBrake = 0.5, MatchStarShotBrake = 0.15;
        /// <summary>Kadro kaydı (Sim.Registration): lig, kupa ve Avrupa listelerinin her birinde en az RegistrationMin, en çok RegistrationMax A takımı oyuncusu; U21MaxAge ve altı listede olmadan oynar. Son gün: yarışmanın ilk maçından bir gün önce.</summary>
        [DataMember(Order = 174)] public int RegistrationMin = 20, RegistrationMax = 25;
        /// <summary>HAVUZDAN KURULAN YAPAY ZEKÂ U21 KADROSU (verisinde alt takımı olmayan lig kulübü; YouthAcademy.BuildAi): hedef ortalama OVR seviye 0'da Low, 1'de High (arada doğrusal);
        /// oyuncu başına hedef ±Spread rastgele. Havuz OVR aralığı [Min, Max] — en az 1★, en çok 2★ (1★ &lt;64 · 1½★ 64–67 · 2★ 68–71 → havuz 58–69). U21MaxOvr'dan bağımsız.</summary>
        [DataMember(Order = 59)] public double U21SquadOvrLow = 62, U21SquadOvrHigh = 65, U21SquadOvrSpread = 3;
        [DataMember(Order = 60)] public int U21SquadOvrMin = 58, U21SquadOvrMax = 69;
        /// <summary>U21 kadrosunda potansiyel dağılımı — GÖSTERİLEN PA aralığının üst ucuna (beyazlar dahil) göre üç bant: yüksek (≥ U21PaHighStar, vars. 3★), orta (U21PaMidStar–, vars. 2–2½★), düşük (altı). Üst uç gerçek PA'dan en çok ½★ yukarıdadır (PaTopOverHalf): yüksek bandın gerçek potansiyeli 2½★ ve üstüdür.
        /// Paylar (%) seviye 0'da [Lo], 1'de [Hi] (arada doğrusal): yüksek 8 → 16, düşük 25 → 10, orta kalan — 25 gençten 2–4'ü 3★ ve üstü görünür, çoğunluk 2–2½★. Yalnız havuzdan kurulan yapay zekâ U21'inde.</summary>
        [DataMember(Order = 61)] public double U21PaHighStar = 3.0, U21PaMidStar = 2.0;
        [DataMember(Order = 62)] public double U21PaHighPctLo = 8, U21PaHighPctHi = 16, U21PaLowPctLo = 25, U21PaLowPctHi = 10;
        /// <summary>AI lig kulüplerinin U21 kadrosu: seviye kulübün Best11 OVR'ından (Best11Lo → 0, Best11Hi → 1; aynı OVR/potansiyel eşlemesi), kadro büyüklüğü SizeMin → SizeMax (seviyeyle doğrusal).</summary>
        [DataMember(Order = 63)] public double U21AiBest11Lo = 74, U21AiBest11Hi = 84;
        [DataMember(Order = 64)] public int U21AiSizeMin = 25, U21AiSizeMax = 30;

        // ---- Arka planda oynanan ligler (bkz. Sim.LeaguePlan; tasarım §2.11) ----
        /// <summary>Biçimi FM27'nin kuralından gelmeyen ligde (katalogda Legs = 0) kulüp başına hedef lig maçı: devre sayısı, kulüp başına maç sayısı bu hedefe en yakın olacak şekilde seçilir
        /// (12 kulüp → 3 devre = 33 maç · 16 kulüp → 2 devre = 30 · 30 kulüp → 1 devre = 29); en çok LeagueMaxLegs devre.</summary>
        [DataMember(Order = 64)] public int LeagueTargetMatches = 34, LeagueMaxLegs = 4;
        /// <summary>Arka plan ligi olarak oynanması için ligin dünyada en az bu kadar kulübü olmalıdır (WorldGen.LeagueBuilder): yalnız kupa kulüpleri yüklenen lig oynanmaz.</summary>
        [DataMember(Order = 64)] public int LeagueMinClubs = 4;
        /// <summary>Kulübün arka plan ligine alınması için A takımında ve U21'inde toplam en az bu kadar oyuncu ve bu kadar kaleci olmalıdır (WorldGen.LeagueBuilder.CanPlay — karar: kadrosu eksik gelen
        /// kulüp elenir, ligi o kulüp olmadan oynanır). Kural kuruluşta ve her sezon geçişinde uygulanır. Sezon içinde kalecisi LeagueClubMinKeepers'ın altına düşen lig kulübüne kaleci gelir
        /// (WorldGen.SquadFiller.KeeperFloor — karar: kalecisiz takım olmaz).</summary>
        [DataMember(Order = 64)] public int LeagueClubMinPlayers = 11, LeagueClubMinKeepers = 1;
        /// <summary>Aynı ülkenin oynanan ardışık iki kademesi arasında yer değiştiren kulüp sayısı — iki ligin de FM27 kuralı yoksa (karar; Sim.LeagueMoves.Count): üst ligin son bu kadar kulübü düşer,
        /// alt ligin ilk bu kadar kulübü çıkar. Kuralı olan liglerde sayı kuraldan gelir.</summary>
        [DataMember(Order = 64)] public int LeagueDefaultMoves = 2;
        /// <summary>AVRUPA KUPALARINA KATILIM — LİGİ OYNANMAYAN ÜLKE (karar; WorldGen.EuroDraw.RunSeason; tasarım §2.5): ülkenin yerleri en kuvvetli kulüpleri arasından kurayla dolar.
        /// Champions League kurasının havuzu ülkenin en kuvvetli (Champions League yeri + EuroDrawPoolCl) kulübü; Europa League kurasının havuzu en kuvvetli
        /// (Champions League yeri + Europa League yeri + EuroDrawPoolEl) kulübünden Champions League'e çekilmeyenler. İki Champions League ve bir Europa League yeri olan ülkede (Türkiye)
        /// havuzlar 4 ve 6 kulüptür. Ligi seçilmeyen ülkeden dünyaya bu kadar kulüp yüklenir (EuroDraw.PoolClubKeys); lig kataloğundaki kupa kulübü sayıları bu ayarla üretilir.</summary>
        [DataMember(Order = 64)] public int EuroDrawPoolCl = 2, EuroDrawPoolEl = 3;
        /// <summary>Gün sonu maçları arka planda oynanırken bekleme bu kadar saniyeyi geçerse ekranda dönen daire çıkar (arayüz; oyunun hesabına girmez).</summary>
        [DataMember(Order = 64)] public double DayEndSpinnerDelay = 0.5;
        /// <summary>FA Cup'ın 3. tur alanında Premier League ve Championship kulüplerinin (44) yanına alt liglerden KURAYLA giren kulüp sayısı (gerçekte 2. turdan gelen 20 kulüp):
        /// League One'dan ve League Two'dan (WorldGen.EuroDraw.FaCupReal; dünya seed'i + sezon).</summary>
        [DataMember(Order = 64)] public int FaCupLeagueOne = 13, FaCupLeagueTwo = 7;
        /// <summary>CARABAO CUP (Sim.LeagueCup; WorldGen.EuroDraw.RunLeagueCup): 1. turu atlayıp 2. turda giren düşen kulüp sayısı — biten sezonda Premier League'den düşenlerden ligi en iyi
        /// bitirenler (gerçek kural: 18. ve 19.); ilk sezon Championship'in kadro gücü en yüksek kulüpleri.</summary>
        [DataMember(Order = 64)] public int LeagueCupRelegatedByes = 2;

        // ---- Scout seviyesi ve bilgi belirsizliği (bkz. Knowledge, Club.ScoutLevel) ----
        /// <summary>Scout seviyesi 1–5: scout kadrosunun kalitesinden (Sim.StaffEffects.ScoutLevel; personel yokken 3). Tanınmayan oyuncuda aralık genişlikleri seviyeye göre. CA aralığının ayrı bir
        /// genişlik ayarı yoktur: gösterilen nitelik aralıklarının uçlarından hesaplanır (Knowledge.CaRange) — nitelik genişlikleri (KnowAttrWidthLv1 / Lv5, KnowAttrSpread) onu da belirler.</summary>
        [DataMember(Order = 36)] public double KnowPaExtraLv1 = 1.0, KnowPaExtraLv5 = 0.0;      // PA aralığına eklenen pay (her iki uca)
        [DataMember(Order = 37)] public double KnowAttrWidthLv1 = 5, KnowAttrWidthLv5 = 3;      // nitelik aralığı genişliği (1–20); karar: seviye 5'te bile none 3 basamak kalsın (eski 6→2 ile sezonda her sınıf ±1 görünüyordu); draft (seviye 3) = 4
        /// <summary>Kamu bilgisi (herkese eşit, bütçeden bağımsız): oyuncuların %KnowPublicPct'i (isteğe bağlı bant A yıldızları da: KnowPublicBandA)
        /// herkesçe tam; gerisi full ile partial ARASINDA — belirsizlik çarpanı [KnowMinFactor, 1] oyuncu + seed ile deterministik (herkese aynı),
        /// PA payı ve nitelik sınıfı çarpandan, CA aralığı nitelik aralıklarından (Knowledge.CaRange). INFO: full / good (çarpan &lt;0,45) / fair (&lt;0,75) / poor; paylar KnowPublicPct / KnowGoodPct / KnowFairPct / kalan.
        /// Karar: scout listesinde FULL / GOOD / FAIR (14 / 36 / 50) — POOR YOKTUR (paylar 100'ü doldurur; POOR NONE'a çok yakındır, listede bir artısı olmaz). POOR yalnız sezonda görülür: eskiyen
        /// raporun indiği son kademe (Sim.ScoutAge) ve bir haftalık görevden sonra en alt bantta kalan oyuncu. NONE yalnız liste dışı (scoutlanmamış) oyuncudadır (Knowledge.Unscouted, VagueFactor).
        /// Paylar yeni oyun kurulurken oyunun ayarına yazılır (WorldSettings.KnowShares, kayda girer): süren oyun kendi paylarıyla sürer.</summary>
        [DataMember(Order = 38)] public double KnowPublicPct = 14;    // bant A'nın tamamı + bant dışının %14'ü full; kalan good / fair
        /// <summary>Kısmi tanınan payları (%): good (dar aralık) / fair (orta); kalan poor (en geniş). full + good + fair ≤ 100.</summary>
        [DataMember(Order = 38)] public double KnowGoodPct = 36, KnowFairPct = 50;   // poor payı 0 (100 − full − good − fair): scout listesinde POOR yok
        [DataMember(Order = 38)] public bool KnowPublicBandA = true;    // bant A yıldızları (OVR ≥ DraftBandA) özel kural (aşağıda); false → herkes gibi paylara göre
        /// <summary>Bant A: en ünlü KnowBandAFull yıldız (OVR sırasıyla) herkese TAM; kalanlar seed'e göre karışık sırayla KnowBandAGood good, KnowBandAFair fair, gerisi none.
        /// Karar: bütün ünlüler FULL — KnowBandAFull bandın büyüklüğünü aşar (999), kalan kotalar boşta kalır.</summary>
        [DataMember(Order = 38)] public int KnowBandAFull = 999, KnowBandAGood = 15, KnowBandAFair = 10;
        [DataMember(Order = 38)] public double KnowMinFactor = 0.25;
        /// <summary>Nitelik başına sınıf sapması (%): oyuncunun temel genişlik sınıfından (good 2 / fair 3 / none 4) −2, −1, 0, +1, +2 sınıf; 1–4 dışına düşen pay
        /// sınır sınıfa eklenir. Sınıf 1 = KESİN, 2 = dar (azaminin %30'u), 3 = orta (%65), 4 = azami. Good oyuncuda %25 kesin / %50 dar / %15 orta / %10 geniş.</summary>
        [DataMember(Order = 38)] public double[] KnowAttrSpread = { 10, 15, 50, 15, 10 };
        /// <summary>Draft boyunca herkes aynı belirsizlikle görür: sabit scout seviyesi (3 → PA +½★, nitelik 4 basamak; CA aralığı niteliklerden). Oyun başlayınca kulübün ScoutLevel'ı geçer.</summary>
        [DataMember(Order = 39)] public double KnowDraftLevel = 3;
        /// <summary>SCOUTUN DOĞRU SAYIYA GİTME OLASILIĞI (%; karar — Knowledge.CorrectPct, BeliefDev; tasarım §5.4): oyuncuyu scout eden kişinin her nitelikte çektiği kuranın doğru çıkma yüzdesi,
        /// scoutun seviyesi 1…5 için (dizinin 5 girişi; ara seviyede doğrusal). Seviye = Judging niteliği / 4 — scoutun yıldızıyla aynı ölçek (nitelikler için Judging Player Ability, PA için
        /// Judging Player Potential): 1★ %25 · 2★ %40 · 3★ %60 · 4★ %80 · 5★ %95. Kura yanlış çıkarsa scout gerçeğin 1 altına ya da 1 üstüne gider (en çok 1 basamak); daralan aralık o sayıya
        /// yaklaşır, tam raporda tek değer odur. PA: yanlış kurada potansiyel aralığı ±½★ kayar. Kura (scout, oyuncu, nitelik) için seed'den deterministik — iki scout aynı oyuncuyu farklı
        /// görebilir. Oyuncu imzalanınca gerçek değerler açılır.</summary>
        [DataMember(Order = 39)] public double[] KnowScoutExactPct = { 25, 40, 60, 80, 95 };

        // ---- Kuruluş draft'ı (bkz. DraftGenerator) ----
        /// <summary>Bant alt sınırları (OVR): A herkese tam; B, C, D sabit karışımla. Karar: ünlüler (bant A) OVR 83 ve üstüdür — herkesin listesinde ortak ve FULL (varsayılan dünyada 68 oyuncu, süperstarlar hariç).</summary>
        [DataMember(Order = 41)] public int DraftBandA = 83, DraftBandB = 75, DraftBandC = 70, DraftBandD = 60;
        /// <summary>B/C/D karışımı (%), herkese aynı — scout bütçesinden bağımsız (bütçe yalnızca aralık belirsizliğini etkiler).</summary>
        [DataMember(Order = 42)] public double[] DraftMix = { 34, 33, 33 };
        /// <summary>İstek listesi: en az / en çok oyuncu (ön seçimler dahil); en az kaleci.</summary>
        [DataMember(Order = 45)] public int DraftWishMin = 25, DraftWishMax = 30, DraftMinGoalkeepers = 2;
        /// <summary>Süperstarlar (ad listesi, CSV'deki adla birebir): ilk sezon hiçbir draft listesine girmez, arayarak da alınamaz, transfer teklifi yapılamaz; ikinci sezondan itibaren serbest.
        /// Adla seçilir, OVR eşiğiyle değil: yaşlı yıldızlar (Lewandowski) maçta o kadar etkili olmadığından listede değil; boş liste = kural kapalı.</summary>
        [DataMember(Order = 45)] public string[] DraftStars = { "Vinícius Júnior", "Kylian Mbappé", "Erling Haaland", "Lamine Yamal", "Lionel Messi", "Cristiano Ronaldo", "Jude Bellingham" };
        /// <summary>DOĞRUDAN İMZA (toplantı kararı 2026-09-21): açık artırmadan sonra pazarlık YOK — menajer listesinde kalanları açılış şartlarıyla (kulübün ilk fiyatı, menajerin ilk maaşı)
        /// doğrudan imzalar (add/remove), her oyuncuya sözleşme yılını kendisi seçer (oyuncu itiraz etmez), kadro en az DraftSignMin (açık artırma kazançları dahil; liste yetmiyorsa listenin tamamı),
        /// en az DraftMinGoalkeepers kaleci, bonservis + ilk yıl maaşı toplamı transfer bütçesini aşamaz; SUBMIT ile hepsi birden imzalanır.
        /// false → eski pazarlık ekranı (kod ve ekran duruyor; ileride transfer sisteminde kullanılacak).</summary>
        [DataMember(Order = 47)] public bool DraftDirectSigning = true;
        /// <summary>Liste turları (toplantı kararı 2026-09-21): her açık artırmadan sonra listeler yeniden açılır (satılanlar hariç scout listesinden ekle/çıkar), herkes gönderince
        /// çakışanlar yine açık artırmaya — ÇAKIŞMA OLMAYAN TURA KADAR (3., 4. tur olabilir); çakışmasız biten tur → imza. Bu değer yalnızca güvenlik tavanı (sonsuz döngü olmasın).</summary>
        [DataMember(Order = 47)] public int DraftListRoundsMax = 10;
        [DataMember(Order = 47)] public int DraftSignMin = 25;
        /// <summary>Sözleşme yılı seçenekleri (dropdown) ve varsayılanı.</summary>
        [DataMember(Order = 47)] public int DraftContractMinYears = 1, DraftContractMaxYears = 5, DraftContractDefaultYears = 3;
        /// <summary>Ön seçim adımında kaydedilmiş oyunda arama ile en çok kaç oyuncu alınabilir. Yeni oyunda bu adım yoktur: liste dışından eklemede sayı sınırı yalnız DraftWishMax'tır.</summary>
        [DataMember(Order = 46)] public int DraftPrePicks = 10;
        /// <summary>Açık artırmada en az artış: güncel teklifin (yoksa değerin; büyük olanı) yüzdesi, en az bir bonservis adımı (AuctionItem.MinStep). %5.</summary>
        [DataMember(Order = 48)] public double AuctionMinRaisePct = 5;
        // ---- Pazarlık (draft sonrası çakışmayanlar; ileride transfer sistemi) — bkz. GameSession.Negotiate ----
        /// <summary>Kulübün gizli bonservis beklentisi: değerin yüzdesi, [min, max] arası rastgele (oyuncu+kulüp seed).</summary>
        [DataMember(Order = 50)] public double NegFeeAskMinPct = 90, NegFeeAskMaxPct = 115;
        /// <summary>Oyuncunun gizli maaş beklentisi: model maaşın yüzdesi, [min, max] arası rastgele.</summary>
        [DataMember(Order = 51)] public double NegWageAskMinPct = 90, NegWageAskMaxPct = 120;
        /// <summary>Oyuncu menajerinin sabır türü: sabır puanı (100) kaç "normal" turda biter, [min, max] arası rastgele. Maaşın beklentinin altında kaldığı
        /// her tur 100/Patience puan düşürür; maaş beklentiden uzaksa (absürt eşiğine doğru) 2 kata kadar daha çok; puan sıfırlanınca menajer masadan kalkar.
        /// Kulübün sabrı yoktur (bonservisi reddeder, fiyatını tekrarlar).</summary>
        [DataMember(Order = 52)] public int NegPatienceMin = 2, NegPatienceMax = 5;
        /// <summary>Absürt teklif eşiği (beklentinin yüzdesi): maaş bunun altındaysa menajer masadan kalkar (dönmemek üzere) — ilk tur hariç (ilk teklif ne olursa olsun masada kalır, yalnızca sabrı düşer ve yumuşamaz); bonservis bunun altındaysa kulüp o tur yumuşamaz.</summary>
        [DataMember(Order = 53)] public double NegInsultPct = 70;
        /// <summary>Reddedilen turda beklentinin yumuşaması (%) — yalnızca diretmediği turda (bkz. Neg*HoldPct / Neg*FloorPct); yuvarlama yutmasın diye en az BİR ADIM iner
        /// (bonservis Money.FeeStep €0,1M / €0,5M, maaş €0,1M). Menajer %2; kulüp %4 (karar: kulüp "çok az pazarlık yapıyor"du — daha büyük adım, daha az diretme, daha düşük taban).</summary>
        [DataMember(Order = 54)] public double NegSoftenPct = 2, NegClubSoftenPct = 4;
        /// <summary>DİRETME (karar: "her düşük teklife ortada buluşmak için inmesin"): teklif beklentinin altında kalan (absürt olmayan) her turda taraf bu olasılıkla (%)
        /// rakamını hiç değiştirmez, aynı beklentiyi tekrarlar; kalan turlarda Neg*SoftenPct kadar yumuşar. Menajer sert (70); kulüp esnek (25 — 70 ve 40 denendi, sabrı olmayan
        /// kulüp duvar gibi görünüyordu). Pazarlık başına ± NegHoldSpreadPct sapma.</summary>
        [DataMember(Order = 54)] public double NegPlayerHoldPct = 70, NegClubHoldPct = 25;
        /// <summary>TABAN: beklenti hiçbir zaman AÇILIŞ beklentisinin bu yüzdesinin altına inmez (model maaşa/değere değil, o pazarlığın açılış rakamına bağlı). Menajer 90, kulüp 85. Pazarlık başına ± NegFloorSpreadPct sapma.</summary>
        [DataMember(Order = 54)] public double NegPlayerFloorPct = 90, NegClubFloorPct = 85;
        /// <summary>Diretme olasılığı ve taban yüzdesi pazarlık başına (oyuncu+kulüp+seed ile deterministik) bu kadar sapar: 70 ± 5 → %65–75, 90 ± 5 → %85–95 (karar: "tam %70 olmasın, hep bir sapma olsun").</summary>
        [DataMember(Order = 54)] public double NegHoldSpreadPct = 5, NegFloorSpreadPct = 5;
        /// <summary>Şanslı kabul: beklentinin altındaki (absürt olmayan) teklifi tarafın yine de kabul etme şansı (%) — teklif beklentideyken bu kadar,
        /// absürt eşiğine doğru doğrusal olarak sıfıra iner.</summary>
        [DataMember(Order = 55)] public double NegLuckPct = 20;
        /// <summary>Israr cezası: önceki tura göre iyileşmeyen maaşta sabır kaybı bu kadar (%) fazla olur.</summary>
        [DataMember(Order = 56)] public double NegInsistPenaltyPct = 50;
        /// <summary>İlk teklif ne olursa olsun menajer masadan kalkmaz: 1. tur sonunda sabır puanı en az bu kadar kalır (100 üzerinden).</summary>
        [DataMember(Order = 57)] public int NegFirstRoundMoodMin = 25;

        // ---- Scout görevi (oyuncu sayfasından; bkz. GameSession.ScoutPlayer) ----
        /// <summary>Oyuncu sayfasındaki scout görevleri (ücret kasadan düşer, gider — finans defteri gelince oraya yazılacak; scout'lar arka planda kendi bütçeleriyle çalışır, bu öncelikli görev ücretidir).
        /// İki seçenek (karar: "1 ay" kaldırıldı): 1 hafta → bilgi BİR basamak (en çok "good"a kadar; tam bilgi vermez);
        /// "until fully scouted" → tam rapor: ücret = Base + PerStep × kalan basamak (good 150K · fair 200K · none 250K); süre bilinmezliğe göre
        /// none ~2 ay / fair ~1 ay / good ~2 hafta (ScoutFullDays*), gerçek süre ± ScoutFullDaysJitter gün rastgele (ekranda yalnızca "about 2 months" yazar).</summary>
        [DataMember(Order = 65)] public int ScoutWeekDays = 7, ScoutFullDaysVague = 60, ScoutFullDaysFair = 30, ScoutFullDaysGood = 14, ScoutFullDaysJitter = 7;
        [DataMember(Order = 66)] public long ScoutWeekFee = 10_000, ScoutFullFeeBase = 100_000, ScoutFullFeePerStep = 50_000;
        /// <summary>Bir haftalık scout görevinin kazancı (karar; tasarım §5.4): oyuncu kesirli kademe olarak [en az, en çok] arasında ilerler (kulüp + oyuncu + gün kurası); kademe = bilgi bandı
        /// (none → fair → good). Kademe içindeki yerine göre rozet ilk hafta atlar ya da aynı kalır; iki haftada kesin atlar (en az 0,5 iken).</summary>
        [DataMember(Order = 66)] public double[] ScoutWeekGain = { 0.5, 0.7 };

        // ---- Gelirler (Sim.Finance; Finans §4) — tek kasaya (genel bakiye) girer; transfer bütçesi bonservis harcama sınırıdır ----
        /// <summary>Kombine geliri: sezonun ilk maç ayının 1'inde tek seferde.</summary>
        /// <summary>Kombine (sezonluk bilet, Sim.SeasonTickets): sezon başında bölüm bölüm satılır; satılan pay = kapasite × U(alt, üst) × fiyat etkisi, alt ve üst sınır başarı puanına göre doğrusal
        /// (dizi: S = 0 ve S = 1 değerleri), en çok SeasonTicketMaxShare; ilk sezon herkese SeasonTicketFirstScore; indirim en çok SeasonTicketDiscountMax %, yapay zekâ kulübü SeasonTicketAiDiscountPct.</summary>
        [DataMember(Order = 70)] public double[] SeasonTicketShareMin = { 0.15, 0.55 }, SeasonTicketShareMax = { 0.30, 0.80 };
        [DataMember(Order = 77)] public double SeasonTicketMaxShare = 0.85, SeasonTicketFirstScore = 0.5;
        [DataMember(Order = 78)] public int SeasonTicketDiscountMax = 50, SeasonTicketAiDiscountPct = 15, SeasonTicketDefaultDiscountPct = 15;
        /// <summary>Her ay sonu (biten ayın son günü tarihiyle): sponsorluk (reklam). Forma / ürün satışı Merch* ayarlarındadır (Sim.Finance.Merchandising).</summary>
        [DataMember(Order = 71)] public long IncomeSponsorshipMonthly = 4_000_000;
        /// <summary>Maç başına TV geliri (ev ya da deplasman), CompetitionKind sırasıyla: Süper Lig, Champions League, Europa League, FA Cup, hazırlık, Championship (0), arka plan ligi (0),
        /// Carabao Cup, Community Shield (karar: ikisi FA Cup kadar). Dizide yeri olmayan tür 0'dır.</summary>
        [DataMember(Order = 72)] public long[] IncomeTvPerMatch = { 1_200_000, 3_500_000, 1_800_000, 400_000, 50_000, 0, 0, 400_000, 400_000 };
        /// <summary>Stad kapasitesi (oyun başında her kulübe; sekiz bölüme sabit paylarla bölünür) ve bilet fiyatı sınırları (€, bölüm başına). Bilet geliri (Gate Receipts) = seyirci × fiyat (Sim.Attendance).</summary>
        [DataMember(Order = 73)] public int StadiumCapacity = 50_000, TicketMin = 5, TicketMax = 300;
        /// <summary>Seyirci modeli: taban doluluk = AttendanceBaseFill + AttendanceSuccessFill × başarı (0–1); maç günü rastgelesi ± yüzde (standart sapma).</summary>
        [DataMember(Order = 73)] public double AttendanceBaseFill = 0.30, AttendanceSuccessFill = 1.00, AttendanceNoisePct = 8;
        /// <summary>Maç günü geliri (yiyecek, içecek, otopark): seyirci başına € (kombineli seyirci de harcar — bilet gelirinin yüzdesi değil).</summary>
        [DataMember(Order = 74)] public double IncomeMatchDayPerHead = 13;
        // ---- Giderler (§6.5): A takımı maaşları her ay sonu yıllık toplamın 1/12'si (ayar yok) ----
        /// <summary>Deplasman maçı başına yol gideri, CompetitionKind sırasıyla (IncomeTvPerMatch ile aynı sıra: … hazırlık, Championship 0, arka plan ligi 0, Carabao Cup, Community Shield —
        /// ikisi FA Cup kadar). Tarafsız sahada iki kulüp de öder.</summary>
        [DataMember(Order = 75)] public long[] ExpenseTravelPerAwayMatch = { 40_000, 150_000, 150_000, 40_000, 20_000, 0, 0, 40_000, 40_000 };
        /// <summary>Ev maçı gideri (güvenlik, temizlik, personel): seyirci başına €.</summary>
        [DataMember(Order = 76)] public double ExpenseMatchDayPerHead = 6.5;

        // ---- Maç motoru (§9, Sim.Match) — kalibrasyon sabitleri ----
        /// <summary>Düello eğimi: P = lojistik(logit(taban) + eğim × (A − D)); A, D 1–20 ölçeğinde.</summary>
        [DataMember(Order = 80)] public double MatchDuelSlope = 0.13;
        /// <summary>Evre taban olasılıkları (eşit güçte): kurma, ilerleme, yaratma, uzun top (kurmadan doğrudan son üçlüğe).</summary>
        [DataMember(Order = 81)] public double MatchBaseBuildUp = 0.72, MatchBaseProgress = 0.44, MatchBaseCreate = 0.22, MatchBaseLongBall = 0.28;
        /// <summary>Pozisyon türlerinin temel xG'si, ChanceType sırasıyla: kafa, bire bir, cut-back, ceza sahası içi, uzaktan, penaltı, serbest vuruş, korner.</summary>
        [DataMember(Order = 82)] public double[] MatchXg = { 0.13, 0.32, 0.21, 0.12, 0.04, 0.76, 0.06, 0.04 };
        /// <summary>Şut sonucunda bitirici, kaleci ve baskı eğimleri (12'ye göre fark × eğim, logit).</summary>
        [DataMember(Order = 83)] public double MatchFinishSlope = 0.11, MatchKeeperSlope = 0.12, MatchPressureSlope = 0.05;
        /// <summary>Ev sahibi çarpanı: boş statta MatchHomeBoostMin, dolulukla MatchHomeBoost'a doğru büyür (bileşiklere eklenir; maç başına ±%25 rastgele), ve takım günlük form sapması (rastgelelik).</summary>
        [DataMember(Order = 84)] public double MatchHomeBoost = 0.03, MatchHomeBoostMin = 0.008, MatchDayFormSd = 0.04;
        /// <summary>Varsayılan 1 ile maçta oyuncunun kendi nitelikleri kullanılır. Farklı değerler eski denge deneyleri içindir.
        /// Deneysel çarpan maçtaki ilk 22 oyuncunun genel puan ortalamasına göre bütün nitelikleri kaydırır.</summary>
        [DataMember(Order = 84)] public double MatchQualityContrast = 1.0;
        /// <summary>Galibiyet priminin motordaki canlandırması: bir aylık maaş yükü kadar primde bu kadar (karekökle; MatchTeamInput.BonusRatio).</summary>
        [DataMember(Order = 84)] public double MatchBonusBoost = 0.02;
        /// <summary>Galibiyet primi için yönetimin üst sınırı (GameSession.BonusCap): kasanın (artıysa) %BonusCapCashPct'i + bu sezonun net kârının (artıysa) %BonusCapProfitPct'i, en az BonusCapFloor (zararda bile),
        /// en çok BonusCapWageMonths aylık maaş yükü; €100K'ya yuvarlı.</summary>
        [DataMember(Order = 85)] public long BonusCapFloor = 250_000;
        [DataMember(Order = 85)] public double BonusCapCashPct = 1.0, BonusCapProfitPct = 5.0, BonusCapWageMonths = 1.0;
        /// <summary>Faul yüzdesi (müdahale başına; ceza sahası dışında × 0,30, içinde × MatchBoxFoulK), sarı kart yüzdesi (faul başına), doğrudan kırmızı yüzdesi (faul başına).
        /// Faul Premier League düzeyindedir; KARTLAR VE PENALTI ONUN ALTINDADIR (karar: gerçek ligin sayıları oyunda fazla geliyor) — sarı kart maç başına 2,0, kırmızı ≈ 0,09, penaltı ≈ 0,23.
        /// Ölçü (200 maç, yapay zekâ): maç başına 24,6 faul, sarı 2,01 (on iki faulden biri), kırmızı 0,11 (olasılık toplamı 0,090: doğrudan 0,052 + ikinci sarı 0,038 — MatchYellowBookedK),
        /// penaltı 0,25 (MatchBoxFoulK); Premier League: ≈ 22 faul, 4,1 sarı, 0,14 kırmızı, 0,23–0,28 penaltı.</summary>
        [DataMember(Order = 85)] public double MatchFoulPct = 66.5, MatchYellowPct = 9.0, MatchRedPct = 0.28;
        /// <summary>Maç sakatlığı: takım başına 45 sn'de bir binde olasılık (adıma ölçekli): 3,0 → ~0,39 sakatlık / takım / maç (gerçek ~0,4). Ağırlık payları MatchInjury*Pct.</summary>
        [DataMember(Order = 86)] public double MatchInjuryPerMille = 3.0;
        /// <summary>Maç sakatlığının ağırlık payları (%): çok hafif (Minor), hafif (Moderate), orta (Serious); kalanı ağır (Major) — 38 / 38 / 19 → ağır %5. Sınıf süreleriyle (InjuryDays*)
        /// sakatlık başına ortalama süre ~28,4 gün.</summary>
        [DataMember(Order = 157)] public double MatchInjuryMinorPct = 38, MatchInjuryLightPct = 38, MatchInjuryMediumPct = 19;
        /// <summary>Değişiklik kuralı (IFAB Kural 3; Premier Lig, FA Cup, UEFA): maçta MatchSubs değişiklik, oyun içinde en çok MatchSubWindows duraklamada (devre arası sayılmaz);
        /// Pencereler oyun duruşuna bağlıdır. Eski süre alanları ayar dosyası uyumluluğu için korunur.</summary>
        [DataMember(Order = 158)] public int MatchSubs = 5, MatchSubWindows = 3;
        [DataMember(Order = 159)] public double MatchSubWindowGap = 10, MatchSubHalfGrace = 90;
        /// <summary>UZATMA (eleme berabere bitince; Sim.Knockouts kuralı, MatchSim.StartExtraTime): ExtraTimeHalfMinutes dakikalık iki yarı. Ek süre gerçek duruşlarla hesaplanır.
        /// ExtraTimeAddedFirst ve ExtraTimeAddedSecond eski ayar dosyalarıyla uyum için korunur. Uzatma arasında sahadakilerin enerjisine ExtraTimeRest eklenir (en çok başlangıç enerjisi). Uzatmada ExtraTimeSubs ek değişiklik ve ExtraTimeWindows
        /// ek oyun içi duraklama gelir (IFAB Kural 3; kullanılmamış haklar devreder); uzatma arasındaki ve uzatmanın devre arasındaki değişiklik duraklama sayılmaz (MatchSubHalfGrace).
        /// PENALTI ATIŞLARI (MatchSim.ShootoutStep): sırayla ShootoutKicks'er atış, sonra tek tek. Gol olasılığı maç içi penaltının hesabıdır (MatchXg[Penalty], vurucunun penaltı bileşiği, kalecinin kurtarışı,
        /// enerji ve ruh hali) eksi baskı: ShootoutPressure logit, kaçırırsa takımın elendiği atışta + ShootoutMustScorePressure; baskı soğukkanlılıkla ölçeklenir — çarpan 1 + ShootoutComposureSlope ×
        /// (10 − Composure) / 10 (20'de 1 − eğim, 1'de 1 + 0,9 × eğim). Kaçan atışın kurtarış payı ShootoutSaveShare + kalecinin kurtarış bileşiğinin 12'den her puanı için 0,02; kalanı direk ya da dışarı.
        /// Sahne (yalnız görüntünün süresi): atıcı orta çizgiden noktaya ShootoutWalkSpeed m/sn yürür, işarette ShootoutSetSeconds bekler, atıştan sonra ShootoutAfterSeconds sn sahne durur.</summary>
        [DataMember(Order = 336)] public int ExtraTimeHalfMinutes = 15, ExtraTimeSubs = 1, ExtraTimeWindows = 1, ShootoutKicks = 5;
        [DataMember(Order = 336)] public int[] ExtraTimeAddedFirst = { 1, 2 }, ExtraTimeAddedSecond = { 1, 3 };
        [DataMember(Order = 336)] public double ExtraTimeRest = 3, ShootoutPressure = 0.15, ShootoutMustScorePressure = 0.35, ShootoutComposureSlope = 0.6, ShootoutSaveShare = 0.65;
        [DataMember(Order = 336)] public double ShootoutWalkSpeed = 4.5, ShootoutSetSeconds = 1.5, ShootoutAfterSeconds = 3;
        /// <summary>Değer aralığı (Knowledge.ValueRange): başka kulübün ve serbest oyuncunun VALUE'su aralıktır; aralık menajerin oyuncudaki bilgisine bağlıdır. Diziler bilgi basamağı sırasıyla:
        /// none · poor · fair · good (tam tanınan oyuncu good gibi). Toplam genişlik değerin %ValueRangeInfoMinPct–%ValueRangeInfoMaxPct'i, gerçek değer aralığın içinde kenarlardan en az
        /// %ValueRangeInfoEdgePct uzakta (iki kura oyuncu + seed ile deterministik). Draft'ta liste dışı oyuncunun bonservisi none aralığının alt sınırıdır (GameSession.DraftFee).</summary>
        [DataMember(Order = 338)] public double[] ValueRangeInfoMinPct = { 40, 25, 15, 6 }, ValueRangeInfoMaxPct = { 70, 45, 28, 14 }, ValueRangeInfoEdgePct = { 20, 25, 30, 40 };
        /// <summary>Değer aralığının tavanı (€; Knowledge.ValueCapOf): aralığın toplam genişliği oyuncu başına ValueRangeCapMin–ValueRangeCapMax arasında çekilen tavanı aşmaz (kura oyuncu + seed ile
        /// deterministik, bütün bilgi basamaklarında aynı) — pahalı oyuncuda yüzde genişlik tavana takılır. ValueRangeCapMax ≤ 0: tavan yok.</summary>
        [DataMember(Order = 339)] public long ValueRangeCapMin = 25_000_000, ValueRangeCapMax = 35_000_000;

        /// <summary>GÖVDE YÖNÜ VE DÖNÜŞ (maç motoru — MatchSim.FacePlay): oyuncunun gövdesi koşu yönünden ayrıdır ve adım başına en çok
        /// Dt × (MatchFaceTurnRate + MatchFaceTurnAgility × Agility / 20) × (1 − MatchFaceTurnSpeedCut × hız / azami hız) radyan döner — çevik oyuncu çabuk, hızlı koşan oyuncu yavaş döner.</summary>
        [DataMember(Order = 340)] public double MatchFaceTurnRate = 2.8, MatchFaceTurnAgility = 1.6, MatchFaceTurnSpeedCut = 0.56;
        /// <summary>PRESÇİ SIRALAMASI (maç motoru — MatchSim.SelectPressers): ilk presçi adayları topa yetişme süresine (sn) göre sıralanır; süreden pres becerisinin payı
        /// MatchPressSkillWeight × hazırlık (hazırlık = (pres bileşiği − 12) / 10, −1 … +1) ve o an presçi olan oyuncunun devamlılık payı düşülür: MatchPressKeepFirst sn (örtmeye düşmüş presçide MatchPressKeepCover sn).</summary>
        [DataMember(Order = 340)] public double MatchPressSkillWeight = 0.26, MatchPressKeepFirst = 0.55, MatchPressKeepCover = 0.10;
        /// <summary>PRES İŞARETLERİ (maç motoru — MatchSim.SelectPressers): topu tutan rakibin durumu pres tetiğini uzatır; her işaretin eklediği metre (taban + pres payı × pres) × işaretin gücü.
        /// Touch: kötü ilk kontrol · Back: kaleye sırtı dönük rakip · Trap: taç çizgisine sıkışan rakip — üçünün toplamı en çok MatchPressCueMax + MatchPressCueMaxPress × pres m.
        /// Slow: yavaş gelen yerden pas (tetiğe ayrıca eklenir; adaylar topun ilerisinde aranır).</summary>
        [DataMember(Order = 341)] public double MatchPressCueTouch = 2, MatchPressCueTouchPress = 5, MatchPressCueBack = 1, MatchPressCueBackPress = 3.5, MatchPressCueTrap = 2, MatchPressCueTrapPress = 4;
        [DataMember(Order = 341)] public double MatchPressCueMax = 3, MatchPressCueMaxPress = 5, MatchPressCueSlow = 1, MatchPressCueSlowPress = 3;
        /// <summary>GERİ VE YANA HAREKET (maç motoru — MatchSim.DefensiveSpeed): gövdesi oyuna dönük savunan oyuncunun, baktığı yönün tersine ve yanına doğru çıkabildiği hızın azami hıza oranı —
        /// geri: MatchBackSpeed + MatchBackSpeedBalance × Balance / 20; yan: MatchSideSpeed + MatchSideSpeedAgility × Agility / 20 + MatchSideSpeedBalance × Balance / 20.
        /// DÖNÜŞTE FREN (MatchSim.Travel): hızlı yön değişiminde ivme × (1 + dönüşün sertliği × (MatchTurnBrakeAgility × (Agility − 12) + MatchTurnBrakeBalance × (Balance − 12))).</summary>
        [DataMember(Order = 341)] public double MatchBackSpeed = 0.30, MatchBackSpeedBalance = 0.14, MatchSideSpeed = 0.42, MatchSideSpeedAgility = 0.18, MatchSideSpeedBalance = 0.06;
        [DataMember(Order = 341)] public double MatchTurnBrakeAgility = 0.008, MatchTurnBrakeBalance = 0.006;
        /// <summary>KOŞU TAAHHÜDÜ (maç motoru — hat koşucularının seçimi): savunma hattının arkasına koşmak üzere seçilen oyuncu MatchRunCommit sn boyunca koşucu kalır; bu sürede top sahibine baskı gelmesi
        /// sıralamanın değişmesi ya da takım arkadaşına giden pasın havada olması koşuyu kesmez — pas havadayken koşucu son hedefine koşar, top yeni sahibine varınca zamanlamasını ona göre sürdürür.
        /// Top kaybı, duran top, şekli koru ve koşucunun aday olmaktan çıkması (ofsayt çizgisini geçmek, destek ya da pas koşusuna geçmek) koşuyu keser. Ceza sahası koşularına (savunmacıyı çeken ve merkeze giren oyuncu, kesme pası desteği, geç gelen koşucu) aynı süre uygulanır: seçim düşse de oyuncu son hedefine koşar. 0 = taahhüt yok (koşucular her adım yeniden seçilir).</summary>
        [DataMember(Order = 342)] public double MatchRunCommit = 2.5;
        /// <summary>Eski ayar dosyalarıyla uyum için korunur. Maç motoru bu iki değeri kullanmaz.</summary>
        [DataMember(Order = 343)] public double MatchGoalGapMin = 120, MatchGoalGapMax = 180;
        /// <summary>FARKTA VİTES DÜŞÜRME — GEÇERLİ KURAL (karar; MatchSim.RefreshMenDials): yalnız yapay zekânın yönettiği takımlarda işler ve her takım için maç başına kurayla açılır —
        /// şans MatchCoastAiChanceMin … MatchCoastAiChanceMax arasından çekilir (%30 – %40). Seçilen takım MatchCoastLead (4) ve üstü farkla öndeyken düğmeleri MatchCoastDials × MatchCoastAiShare (0,3) kadar kayar
        /// (tempo −0,045, risk −0,06, ileri çıkış −0,06; pres değişmez), zaman geçirmesi en az MatchCoastTimeWaste × MatchCoastAiShare (0,225) olur; fark eşiğin altına inince kalkar. İnsan takımının talimatı değişmez. MatchCoastAiShare 0 = kapalı.</summary>
        [DataMember(Order = 344)] public double MatchCoastAiShare = 0.3, MatchCoastAiChanceMin = 0.30, MatchCoastAiChanceMax = 0.40;
        /// <summary>SÜRAT VE HIZLANMA (maç motoru — PS.RefreshSpeed, MatchSim.RunAcceleration, SpeedUp, ReachTime, CarrySpeedFactor): saha oyuncusunun açık alandaki azami sürati = MatchSpeedBase + MatchSpeedPace × Pace / 20 (m/sn; yalnız Pace belirler),
        /// kalecinin azami sürati = MatchKeeperSpeedBase + MatchKeeperSpeedPace × Pace. Kalkış ivmesi = (MatchAccelBase + MatchAccelSkill × Acceleration / 20) × (1 − MatchAccelTireCut × yorgunluk) (m/sn²; yalnız Acceleration belirler);
        /// hız azami süratin MatchAccelSplit katını geçince ivme × MatchAccelLate. Topla koşu hızı = azami sürat × (MatchCarrySpeedBase + MatchCarrySpeedSkill × beceri / 20), beceri = top sürme, teknik, ilk kontrol ve dengenin ağırlıklı ortalaması.</summary>
        [DataMember(Order = 345)] public double MatchSpeedBase = 5.5, MatchSpeedPace = 3.1, MatchKeeperSpeedBase = 4.95, MatchKeeperSpeedPace = 0.10;
        [DataMember(Order = 345)] public double MatchAccelBase = 3.0, MatchAccelSkill = 2.5, MatchAccelTireCut = 0.25, MatchAccelSplit = 0.60, MatchAccelLate = 0.72;
        [DataMember(Order = 345)] public double MatchCarrySpeedBase = 0.66, MatchCarrySpeedSkill = 0.24;
        /// <summary>İLK DOKUNUŞ (maç motoru — MatchSim.FirstContact): kontrolden sonra topun oyuncudan açıldığı uzaklık = MatchTouchGapBase + (1 − kalite) × (MatchTouchGapSkill + MatchTouchGapPace × pasın sertliği) + MatchTouchGapHeavy × ağır dokunuş (m);
        /// topu oynayabilmek için geçen süre = MatchTouchSettleBase + (1 − kalite) × (MatchTouchSettleSkill + MatchTouchSettlePace × pasın sertliği) + MatchTouchSettleHeavy × ağır dokunuş (sn). Kalite = ilk kontrol, teknik ve dengenin ağırlıklı ortalaması (0–1); pasın sertliği = topun hızı / 24 m/sn (0–1).</summary>
        [DataMember(Order = 345)] public double MatchTouchGapBase = 0.60, MatchTouchGapSkill = 0.40, MatchTouchGapPace = 0.45, MatchTouchGapHeavy = 1.15;
        [DataMember(Order = 345)] public double MatchTouchSettleBase = 0.12, MatchTouchSettleSkill = 0.22, MatchTouchSettlePace = 0.22, MatchTouchSettleHeavy = 0.48;
        /// <summary>KALECİNİN UZANMASI (maç motoru — MatchSim.KeeperReach): şuta tepki süresi = MatchKeeperReactBase − MatchKeeperReactReflex × Reflexes / 20 (sn; yorgunluk, dikkat ve maç ritmi gecikmesi ayrıca eklenir);
        /// uzanabildiği yatay mesafe = MatchKeeperSpanBase + boy payı + MatchKeeperSpanReflex × Reflexes / 20 + min(MatchKeeperDiveMax, tepkiden sonra kalan süre × (MatchKeeperDiveSpeed + MatchKeeperDiveAgility × Agility / 20)) (m), en çok MatchKeeperReachMax.</summary>
        [DataMember(Order = 346)] public double MatchKeeperReactBase = 0.235, MatchKeeperReactReflex = 0.14;
        [DataMember(Order = 346)] public double MatchKeeperSpanBase = 0.86, MatchKeeperSpanReflex = 0.31, MatchKeeperDiveSpeed = 3.8, MatchKeeperDiveAgility = 2.1, MatchKeeperDiveMax = 2.3, MatchKeeperReachMax = 3.65;
        /// <summary>YORGUNLUĞUN MAÇA ETKİSİ (maç motoru — MatchSim.Tire, SprintLimit, Move, Execution; MatchRatings.EnergyFactor): yorgunluk (0–1) = (MatchTireFrom − enerji) / MatchTireSpan, kırpılmış — enerji MatchTireFrom'un üstündeyken 0.
        /// Azami sürat × (1 − MatchTireSpeedFresh × (1 − enerji / 100)) × (1 − MatchTireSpeedCut × yorgunluk). Etkin beceri × (1 − MatchEnergySkillCut × (1 − enerji / 100)); pas, kontrol ve vuruşun uygulanmasında bu kaybın
        /// MatchEnergyOpenShare kadarı her zaman, MatchEnergyPressShare kadarı baskıyla orantılı işler. Sprint deposu sprintte saniyede MatchBurstDrain × (1,3 − 0,6 × Stamina / 20) boşalır, dinlenirken saniyede MatchBurstRecharge ×
        /// (1 + MatchBurstNatural × (Natural Fitness − 12)) dolar.</summary>
        [DataMember(Order = 346)] public double MatchTireFrom = 72, MatchTireSpan = 52, MatchTireSpeedFresh = 0.04, MatchTireSpeedCut = 0.28;
        [DataMember(Order = 346)] public double MatchEnergySkillCut = 0.30, MatchEnergyOpenShare = 0.32, MatchEnergyPressShare = 0.68;
        [DataMember(Order = 346)] public double MatchBurstDrain = 0.10, MatchBurstRecharge = 0.12, MatchBurstNatural = 0.022;
        /// <summary>TOPARLANMA (Sim.Fitness): devre arasında oyuncu harcadığı enerjinin HalfTimeRestoreShare kadarını, en çok HalfTimeRestoreMax puanı geri kazanır (× yaş ve doğal kondisyon çarpanı; başlangıç enerjisini aşmaz).
        /// Günlük toparlanma ve devre arası kazanımı × (1 + ConditionRecoverNatural × (Natural Fitness − 12)).</summary>
        [DataMember(Order = 346)] public double HalfTimeRestoreMax = 6, HalfTimeRestoreShare = 0.23, ConditionRecoverNatural = 0.012;
        /// <summary>MAÇ FORMUNUN MAÇA ETKİSİ (maç motoru — MatchRatings.SharpnessTire, MatchSim.RhythmGap, Execution): maç formu MatchSharpTireFrom'un altındayken enerji kaybı × (1 + MatchSharpTireMax × (MatchSharpTireFrom − maç formu) / MatchSharpTireFrom).
        /// Ritim açığı (0–1) = (MatchRhythmFull − maç formu) / MatchRhythmFull; pas, kontrol ve vuruşun uygulanması × (1 − ritim açığı × (MatchRhythmExecOpen + MatchRhythmExecPress × baskı)). Maç formu etkin beceriyi doğrudan çarpmaz.</summary>
        [DataMember(Order = 347)] public double MatchSharpTireMax = 0.18, MatchSharpTireFrom = 85, MatchRhythmFull = 95, MatchRhythmExecOpen = 0.01, MatchRhythmExecPress = 0.07;
        /// <summary>MAÇ FORMUNUN KAZANILMASI VE KAYBI (Sim.TeamTraining.SharpnessAfterMatch / SharpnessAfterRestDay; Sim.Injuries.DayTick): oynayan oyuncu her SharpnessGainMinutes dakikada bir puan kazanır (uzatma dakikası 0,45 sayılır) ×
        /// hazırlık maçında SharpnessFriendlyShare × (1 − SharpnessBusyCut × yoğunluk; yoğunluk = önceki yedi günde oynanan dakikanın 90'ı aşan kısmı / 180, en çok 1) × sakatlıktan yeni dönende SharpnessReturnShare ×
        /// (1 + SharpnessLowBonus × (SharpnessLowFrom − maç formu) / SharpnessLowFrom; maç formu SharpnessLowFrom'un altındayken); sonuç tam sayıya yuvarlanır. Maçsız günlerde bir puan düşer — SharpnessRestDays: maç formu 60 ve üstünde,
        /// 40–59, 20–39 ve 20'nin altındayken kaç günde bir. Sakat oyuncuda InjurySharpnessDays: maç formu 60 ve üstünde, 30–59, 15–29 ve 15'in altındayken kaç günde bir (sakatlığın ilk yedi gününde aralık iki katıdır).</summary>
        [DataMember(Order = 347)] public double SharpnessGainMinutes = 15, SharpnessFriendlyShare = 0.75, SharpnessBusyCut = 0.32, SharpnessReturnShare = 0.75, SharpnessLowBonus = 0.35, SharpnessLowFrom = 70;
        [DataMember(Order = 347)] public int[] SharpnessRestDays = { 2, 3, 5, 9 }, InjurySharpnessDays = { 1, 2, 3, 5 };
        /// <summary>VURUŞ HATASI ÖLÇEĞİ (karar; maç motoru — MatchSim.KickShot): şutta top, oyuncunun nişan aldığı noktadan bitiriciliğe, mesafeye, baskıya ve adımın bozukluğuna bağlı bir hatayla sapar;
        /// bu çarpan o hatayı büyütür ya da küçültür (penaltı hariç: penaltının hatası ayrıdır). Büyüdükçe kaleyi bulan şut ve gol azalır, dışarı giden şut artar; iyi ile kötü bitiricinin hataları
        /// arasındaki oran değişmez. 2: dinlenmiş takımların maçında şutların üçte birinden biraz fazlası kaleyi bulur, maç başına gol üçe yakındır. 1: çarpan uygulanmaz.</summary>
        [DataMember(Order = 348)] public double MatchShotErrorScale = 1.95;
        /// <summary>PENALTIDA KALECİNİN UZANIŞI (karar; maç motoru — MatchSim.FirstShotHit): kaleci penaltıda köşesini top vurulmadan seçer; doğru köşeye gittiğinde uzanabileceği mesafe bu çarpanla
        /// kısalır (direğin dibine giden topa yetişemez). Yanlış köşeye giden ya da ortada kalan kalecinin uzanışı ayrıdır (dar). 0,76: kaleyi bulan penaltıların altıda biri kadarı kurtarılır,
        /// penaltıların dörtte üçü gol olur. 1: kısaltma yok.</summary>
        [DataMember(Order = 348)] public double MatchPenaltyReach = 0.76;
        /// <summary>OYUNCU ALIŞKANLIKLARI (Player Traits — veri dosyasındaki oyun stili etiketleri; MatchSim.Preferences): alışkanlıkların maçtaki etkisinin ölçeği — bütün alışkanlık etkileri bununla
        /// çarpılır (1 tasarlanan ölçü · 0 alışkanlıklar maçta etkisiz · 1'in üstü daha belirgin). Alışkanlık yalnız tercihi değiştirir (seçeneğin ağırlığı, sürüş yönü, deneme isteği); başarı tahmini
        /// ve uygulama hatası oyuncunun niteliklerinden gelir. Çelişen takım talimatında alışkanlık çalışmaz.</summary>
        [DataMember(Order = 349)] public double MatchTraitScale = 1.0;
        /// <summary>PRESÇİNİN YAKLAŞMASI (karar: savunmacı adamına dalıp üstünden geçmez — yavaşlayarak gelir, kale tarafında karşılar). MatchPressBrake: topu tutan rakibe gelen kovalayanın varış hızında
        /// kullandığı fren payı (1 = oyuncunun tam fren ivmesi: son anda sert fren; küçüldükçe daha erken yavaşlar; 0 = fren mesafesi hesaba katılmaz — presçi üstünden geçer). MatchPressStandoff (m): yerden
        /// pası kesemeyen ilk presçi kale tarafındaysa topun ineceği noktanın bu kadar kale tarafında karşılar, alıcının ilk dokunuşunu bekler (0 = varış noktasına koşar).</summary>
        [DataMember(Order = 350)] public double MatchPressBrake = 0.9;
        [DataMember(Order = 350)] public double MatchPressStandoff = 2.5;
        /// <summary>YERLEŞMİŞ SAVUNMACI: topu tutanın kale tarafında duran ve ona göre yavaş hareket eden savunmacının müdahale fırsatına ek pay (fırsat × (1 + değer); 0 = yok). Presçinin fren yaparak
        /// gelmesiyle azalan koşarak-dalma müdahalelerinin yerini karşılayıp bekleyen savunmacının müdahalesi alır (MatchSim.SetDefender).</summary>
        [DataMember(Order = 350)] public double MatchSetTackle = 0.8;
        /// <summary>UZAK KANAT BEKİ (karar: atak ilerlerken bek topun çok gerisinde kalmaz). Top öbür kanattayken bek sakin tempoda çıkar; topun MatchFarBackLag[0] m'den fazla gerisinde kaldıysa
        /// ([1] m'de tam) koşarak yaklaşır. MatchFarBackRun: uzak bekin destek payı (yakın kanat bekininki 1; 0 = uzak bek atağa koşarak katılmaz) — MatchSim.SupportUrgency.</summary>
        [DataMember(Order = 351)] public double[] MatchFarBackLag = { 20, 30 };
        [DataMember(Order = 351)] public double MatchFarBackRun = 0.65;
        /// <summary>KOŞUCUYU KALE TARAFINDAKİ ALIR (karar: kaleye koşan adamı arkasından gelen değil, onunla kale arasındaki savunmacı alır). Top kaybından sonra blok kurulurken markaj eşleşmesinde
        /// savunmacının koşucunun gerisinde kalması maliyet sayılır; bu, topun en çok kaç metre gerisindeki koşucu için geçerli (topla aynı hizada merkeze koşan forvet de sayılsın) — MatchSim.AssignMarkers / RunCost.</summary>
        [DataMember(Order = 352)] public double MatchRunMarkBehind = 8;
        /// <summary>ADAMI KALE TARAFINDAKİ TUTAR (karar). Tehlikeli bölgedeki rakipte (kalemize MatchMarkSideZone[1] m'den yakın, [0] m içinde tam) savunmacının adamın gerisinde (kaleden uzak tarafında) kalması
        /// markaj eşleşmesinde uzaklığa eklenir: geride kalınan metre + 1 (en çok 9) × MatchMarkSide (0 = kapalı: yalnız ham uzaklık). Gerisinde kalan markajcının adamı daha iyi yerdeki boş savunmacıya devredilir — MatchSim.AssignMarkers.</summary>
        [DataMember(Order = 353)] public double MatchMarkSide = 0.8;
        [DataMember(Order = 353)] public double[] MatchMarkSideZone = { 28, 40 };
        /// <summary>CEZA SAHASINDA BOŞ ADAM KALMAZ (karar). Ceza sahasındaki rakibin kale tarafında [0] m içinde savunmacı yoksa, [1] m içindeki kale tarafında duran görevsiz savunmacılardan en yakını onu alır
        /// (adam sayısı sınırına bakılmaz). [1] = 0: kapalı — MatchSim.AssignMarkers.</summary>
        [DataMember(Order = 353)] public double[] MatchBoxPick = { 3, 9 };
        /// <summary>CEZA SAHASI YERLERİ YAKINLIĞA GÖRE (karar: ceza sahasında kim nereye girer — mevkiye göre değil, kim hangi yere yakınsa). Yerler aynı (forvet kale önü, hücum ortası penaltı noktası hizası, uzak kanat uzak direk);
        /// ceza sahası yeri almış oyuncular bu yerleri toplam koşu en kısa olacak biçimde paylaşır; topu tutanın boş kalan yeri de paylaşılır. [0] kale önü (forvet yeri) dolu kalmasının değeri (m), [1] öteki yerlerin değeri (m),
        /// [2] oyuncunun elindeki yeri bırakmama payı (m), [3] topu tutan kendi yerinden bu kadar metre uzaktaysa yeri boş sayılır. [0] = 0: kapalı (herkes kendi mevkisinin yerine) — MatchSim.AssignBoxSpots.</summary>
        [DataMember(Order = 354)] public double[] MatchBoxSpot = { 12, 5, 3, 8 };
        /// <summary>FORVETİN ÇEKME KOŞUSU (markajlı santrfor kale önünden çıkıp savunmacıyı dışarı çeker, yerine bir orta saha / kanat girer — MatchSim.BoxRotation). Karar: top kanattayken (orta beklenirken)
        /// forvet kale önünden çıkmaz; koşu yalnız top ortadayken yapılır. true: top kanattayken de yapılır.</summary>
        [DataMember(Order = 355)] public bool MatchRotationWide = false;
        /// <summary>KARARLILIK (karar: oyuncu seçtiği yöne sadık kalır — her adımda fikir değiştirmez). Topla doğrudan işi olmayan oyuncunun hedefi bir adımda [0] m'den fazla oynarsa değişiklik bir adım bekletilir
        /// (bir sonraki adımda da aynı yöne isteniyorsa kabul edilir) ve kabul edilen değişikliğin tersine dönüş [1] sn içinde kabul edilmez. Topu tutan değişince, duran topta ve topla işi olan
        /// oyuncularda (alıcı, presçi, markajcı, pas okuyan, pas koşusu …) hemen uygulanır. [0] = 0: kapalı — MatchSim.CommitTargets.</summary>
        [DataMember(Order = 356)] public double[] MatchCommit = { 8, 2 };
        /// <summary>KISA KORNER (karar: her kornerde köşeye yaklaşan olmaz). MatchCornerShortChance: kornerde vurucunun yanına kısa pas adresi çıkma olasılığı (0–1; kura korner başına bir kez — çıkmazsa o oyuncu da
        /// ceza sahasına girer, savunmadan kimse köşeye gitmez). MatchCornerShortGap: adres çıktığında onu savunan oyuncu adamın dibinde beklemez, onunla kale arasında bu kadar metre geride durur (topa 9,5 m'den
        /// yakın olmaz) — MatchSim.CornerSupport / Behave.</summary>
        [DataMember(Order = 357)] public double MatchCornerShortChance = 0.33;
        [DataMember(Order = 357)] public double MatchCornerShortGap = 5;
        /// <summary>KISA KORNER KULLANILIR (karar: vurucunun yanına adam geldiyse korner de öyle kullanılır). Kısa pas adresi yerindeyse ve pas yolu açıksa vurucunun topu ona verme olasılığı (0–1; 1 = her zaman,
        /// 0 = olağan seçim: orta / kısa / yay tartılır) — MatchSim.TakeSetPiece.</summary>
        [DataMember(Order = 358)] public double MatchCornerShortPlay = 1;
        /// <summary>KAÇAN ADAMIN ÖNÜNE GİRİLİR (karar). Topu süren rakibin önü boşsa kale tarafındaki oyunculardan kademe noktasına en yakını — presçi seçilmiş olsa da — topa dalmaz, sürenle kale arasına girer.
        /// [0] kural kalemize kaç metreden yakınken geçerli (0 = kapalı), [1] sürenin kalemize doğru en az hızı (m/sn), [2] "önü boş": topun kale tarafında bu kadar metre içinde savunmacı yok,
        /// [3] yandan gelen oyuncunun derine koşma payı: kademe uzaklığı = clamp(0,40 × kaleye uzaklık; 5–9) + [3] × top–kale doğrusuna yan uzaklık (sürenden önce varsın) — MatchSim.IsBreakCover.</summary>
        [DataMember(Order = 359)] public double[] MatchBreakCover = { 70, 2.5, 7, 0.9 };
        /// <summary>UZAK BEK İÇERİ KAPANIR (karar). Top öbür kanattayken görevi olmayan (pres, markaj, kademe yok) uzak taraftaki bek / kanat beki bloğun yana kaymasını beklemeden alır
        /// ve en gerideki rakibin (ya da topun) kale tarafından, kendi stoperlerinin hizasından derine inmez (yalnız yukarı çeker; kale çizgisine 5,5 m'den yakın değil).
        /// [0] kural top kalemize kaç metreden yakınken geçerli (0 = kapalı), [1] topun orta eksene en az yan uzaklığı (m; top öbür kanatta sayılır),
        /// [2] en gerideki rakibin kaç metre kale tarafında durur — MatchSim.DefendPosition.</summary>
        [DataMember(Order = 360)] public double[] MatchFarBackTuck = { 40, 10, 2 };
        /// <summary>SERBEST VURUŞTA BEKLER VE ÖN LİBERO (karar; kale çizgisine 42 m içindeki serbest vuruş, hücum eden takım). Ceza sahasına çıkmayan bekler ve ön libero takım şeklinde geride beklemez.
        /// [0] top tarafındaki bek topun kaç metre gerisinde (kısa pas seçeneği; 0 = kural kapalı), [1] kaç metre dış yanında, [2] uzak bek topun kaç metre gerisinde, [3] uzak bek kale çizgisine en az kaç metre,
        /// [4] uzak bek orta eksene kaç metre (öbür kanat), [5] ön libero kale çizgisine kaç metre (ceza yayının gerisi; yalnız 30–42 m, stoperler gerideyken) — MatchSim.FreeKickRestSpot.</summary>
        [DataMember(Order = 361)] public double[] MatchFreeKickRest = { 9, 6, 6, 38, 22, 26 };
        /// <summary>SERBEST VURUŞ SAVUNMASINDA İKİNCİ HAT (karar; 30–42 m serbest vuruş). İleride yalnız forvet kalır (MatchSetPieceStayUp); kalan ileri oyuncular (kanatlar, on numara) ceza sahası çizgisindeki
        /// hattın bu kadar metre önünde, kendi koridorlarında ikinci hattı kurar (topun en az 10 m kale tarafında). 0 = kapalı (takım şeklinde kalırlar).</summary>
        [DataMember(Order = 362)] public double MatchFreeKickScreen = 8.5;
        /// <summary>YUVARLANAN TOPA ÇIKIŞ (karar; kurasız). Kaleci yakın menzilde yuvarlanan sahipsiz topta topun o anki yerine değil YOLUNA bakar: topla yol üstünde buluşacağı ana rakipten önce ya da
        /// en çok bu kadar saniye sonra varacaksa çıkar (aynı anda varırlarsa ikili mücadele; çıkmış kaleci için pay +0,4 sn). Arkadaşı topa hem ondan hem rakipten önce varacaksa çıkmaz.
        /// 0 = yalnız rakipten önce varıyorsa; negatif = kural kapalı — MatchSim.KeeperMeetsRoll.</summary>
        [DataMember(Order = 363)] public double MatchKeeperMeetSlack = 0.3;
        /// <summary>KARŞIDAN ÇALIM ZOR (karar). Koşu yolunun önündeki savunmacıyı geçmek becerikli oyuncunun işidir; yan yana koşuda olağan kural sürer.
        /// [0] karşıdaki savunmacı lehine ek zorluk (logit; negatif = kural kapalı), [1] çalım becerisi düşük oyuncunun kazanma tavanı, [2] becerisi yüksek oyuncunun tavanı (MatchDribbleWinMax'ı aşmaz),
        /// [3]–[4] beceri aralığı ((2 × Dribbling + Flair + Agility) / 4: [3] ve altı düşük tavan, [4] ve üstü yüksek tavan), [5] adım içinde yanından geçilen karşıdaki savunmacının müdahale edebilmesi için
        /// adım sonunda erişimin en çok kaç metre dışında olabileceği (0 = yalnız kare anındaki erişim) — MatchSim.Tackles, TryFeint, HeadOnCap.</summary>
        [DataMember(Order = 364)] public double[] MatchHeadOn = { 0.8, 0.35, 0.70, 11, 17, 0.8 };
        /// <summary>YAKLAŞAN RAKİPTE PAS (karar). Rakip önden yaklaşırken top süren oyuncu dibine gelmesini beklemez: sürüş faydası düşer, yakındaki boş arkadaşa pas öne geçer.
        /// [0] rakibin sayıldığı uzaklık (m; 0 = kural kapalı), [1] müdahale mesafesine kalan süre bu kadar saniyenin altındaysa baskı başlar (0'da tam), [2] tam baskıda sürüş faydasından düşülen pay
        /// (çalım talimatı ve çalım becerisiyle ölçeklenir), [3] tam baskıda yakındaki boş arkadaşa yerden pasa eklenen pay (pas uzunluğu ve tempo talimatıyla ölçeklenir),
        /// [4] bu baskıdan itibaren oyuncu kararını beklemeden yeniler, [5] en çok kaç saniyede bir — MatchSim.ApproachPressure, Decide.</summary>
        [DataMember(Order = 365)] public double[] MatchApproach = { 8, 1.6, 0.6, 0.5, 0.35, 1.0 };
        /// <summary>SÜRÜŞ PAYI KISA (karar). [0] oyuncunun doğal sürüş payının çarpanı (0 = kural kapalı), [1] pay aşılınca eriyen sürüş faydasının tabanı — önü açıkken, [2] önü kapalıyken,
        /// [3] kontrada (geçiş / kontra bitirme) payın çarpanı (0 = kontrada kural yok), [4] kontrada önü açıkken taban — MatchSim.Decide.</summary>
        [DataMember(Order = 366)] public double[] MatchCarryCap = { 0.6, 0.22, 0.12, 0.8, 0.35 };
        /// <summary>BİREYSEL ANTRENMANIN SONUCU KURAYLA (karar; Sim.IndividualTraining.Succeeds). Yeni mevki ya da ek odak çalışması dolunca sonucun tutma olasılığı [en az, en çok]: Professionalism 1'de alt uç,
        /// 20'de üst uç. Tutmazsa oyuncu bir şey kazanmaz, çubuk baştan başlar. {1, 1}: hep tutar.</summary>
        [DataMember(Order = 367)] public double[] IndSuccess = { 0.70, 0.80 };
        /// <summary>BEK ATAĞA KATILIR (karar). Kendi kanadındaki arkadaşı topu taşırken bek: [0] topu tutana bu kadar metreden yakın olan en yakın rakibi koşu yolunda engel ve arkada boş adam saymaz (0 = sayar),
        /// [1] kendi kalesine doğru bu hızdan (m/s) hızlı koşan rakibi arkada boş adam saymaz (99 = sayar), [2] arkası güvendeyse bulunduğu derinliği bırakmaz, topun en az bu kadar metre gerisinde pas açısı verir
        /// (0 = kural kapalı, geri döner) — MatchSim.FullbackRoute, FlankExposed, BackPassOutlet.</summary>
        [DataMember(Order = 368)] public double[] MatchBackJoin = { 9, 2.0, 3 };
        /// <summary>KONTROLDE YÖN (karar). Topu yeni alan saha oyuncusunun kararını beklerken topla yürüdüğü yön: [0] ilk dokunuşta ileri yolun bu kadar metre içinde rakip yoksa ileri yönler açılır
        /// (0 = ileri kapalı: yalnız yana / geriye), [1] yön puanına eklenen ileri payı (× cos: ileri > yan > geri), [2] eşit yönlerde sahanın içini çizgiye yeğleme payı (orta eksene uzaklığın metresi başına),
        /// [3] 1 = ileri yönler kararı beklerken de açık, 0 = yalnız ilk dokunuşta. [1] = [2] = 0: eşit yönlerden hep takımın sağı seçilir — MatchSim.SafeDrift.</summary>
        [DataMember(Order = 369)] public double[] MatchTouchForward = { 0, 0.3, 0.01, 0 };
        /// <summary>YALNIZ SÜRÜŞ SAKİN (karar). Topu süren oyuncu takımından kopmaz: yalnız kaldıysa depar atmaz, tempo tavanı MatchCalmCarry olur — takım yetişir, top paslaşılır. [0] bu kadar metre içinde arkadaşı yoksa
        /// yalnızdır (0 = kural kapalı), [1] topun en çok bu kadar metre gerisindeki arkadaş sayılır, [2] kale tarafında en az bu kadar rakip saha oyuncusu varsa savunma yerleşiktir (azsa oyuncu savunmayı geçmiştir, koşar),
        /// [3] bu kadar metre içinde rakip varsa kural işlemez (baskı / kovalayan), [4] top bu metreden ilerideyse kural işlemez. Kontrada ve duran topta işlemez — MatchSim.LoneCarry, Move.</summary>
        [DataMember(Order = 370)] public double[] MatchLoneCarry = { 25, 8, 4, 4.5, 78 };
        /// <summary>DURAN TOPTA İKİNCİ DALGA (karar). Korner ya da kale çizgisine 30 m içindeki serbest vuruş kullanıldıktan sonra ceza yayının önünde bekleyen artan savunmacılar hemen dizilişe dağılmaz, yerlerini tutar:
        /// [0] vuruştan sonra en çok kaç saniye (0 = kural kapalı), [1] top kalemize bu kadar metreden uzaklaşınca biter. Savunan takım topu kazanınca ve yeni duran topta da biter; pres, markaj ya da kademe görevi alan
        /// oyuncu yerinden çıkar — MatchSim.StartSetPieceHold, SetPieceHold.</summary>
        [DataMember(Order = 371)] public double[] MatchSetPieceHold = { 8, 45 };
        /// <summary>TOPA ÖNCE YETİŞ (karar). Topu önüne atmış sürücü topuna yetişmeden başka yöne dönmez; yeni yöne topa dokunduğu anda, hızının izin verdiği açıyla döner. [0] top oyuncudan bu kadar metreden uzaktaysa
        /// ayaktan açık sayılır (0 = kural kapalı: sürücü hedef değişince hemen döner, dokunuş koşu yönüne gider), [1] hedef yönü ile topun yönü arasındaki cos bunun altındaysa oyuncu topa koşar,
        /// [2] dokunuşta dönüş payı: tan(açı) = ivme × adım × [2] / hız, [3] dokunuşta en büyük dönüş açısı (derece) — MatchSim.Move, DribbleBall.</summary>
        [DataMember(Order = 372)] public double[] MatchChaseTouch = { 1.2, 0.90, 1.5, 75 };
        /// <summary>ROL GÜÇLENDİRME (karar). Etkisi zayıf kalan beş özel rolün payları (hepsi rol uyumu ve çalışmışlıkla ölçeklenir — MatchSim.RoleWeight):
        /// Ball Playing Defender — [0] baskısızken (4,5 m içinde rakip yok, top 65 m'den geride) topu taşıma payı, [1] ileri pas payı (arkadaşı en az 8 m ileride);
        /// Advanced Playmaker — [2] yerden pasın adresi olma payı, [3] ara pas payı;
        /// Attacking Midfielder — [4] şut payı, [5] hat arkasına koşu önceliği, [6] son üçlükte ileri kayma (m), [12] bağlantıya çağrılma maliyeti (m; topa gelmez, ileride kalır), [13] rakip hattına yaklaşma (m; hücum ortası hattın 14 m gerisinde bekler, o 14 − [13] m);
        /// Advanced Forward — [7] hat arkasına koşu önceliği, [8] ileri kayma (m), [9] ara pasın adresi olma payı;
        /// Complete Forward — [10] havadan pasın adresi olma payı, [11] hat arkasına koşu önceliği;
        /// [14] Advanced Playmaker'ın ara pas çarpanının tavanı (öbür seçimlerde tavan 1,50). [1] alıcının ne kadar ileride olduğuyla büyür: 8 m'de 0,12, 20 m ve ötesinde tam.
        /// Güçlendirmesiz değerler: {-0.16, 0.12, 0.13, 0.26, 0, 0, 1.6, 2.8, 1.2, 0.16, 0, 0, 0, 0, 1.5} — MatchSim.RoleChoice, RoleOffset, AttackPosition, SupportRoles, koşucu seçimi.</summary>
        [DataMember(Order = 373)] public double[] MatchRoleBoost = { 0.35, 0.50, 0.35, 0.80, 0.28, 4.0, 3.5, 5.0, 3.0, 0.30, 0.18, 2.0, 8.0, 6.0, 1.85 };
        /// <summary>UZAK BEK GERİDE ANCAK GEREKTİĞİNDE (karar). Yerleşik atakta top öbür kanattayken uzak bek stoperlerin önündeki emniyet yerine çekilir. Topun 5 m gerisinden kalemize kadar, orta koridorda,
        /// o sayılmadan bizim saha oyuncularımız rakibinkilerden en az [0] fazlaysa çekilmez: topun [2] m gerisine kadar çıkar. Fazlalık [1]'e (ya da altına) inince yeniden emniyet yerine döner; arada kararını korur.
        /// [2] = 0: kapalı (uzak bek her zaman emniyet yerinde) — MatchSim.CoverBalance, BehindAttack.</summary>
        [DataMember(Order = 374)] public double[] MatchFarBackFree = { 2, 0, 6 };
        /// <summary>GÖREV SAHİBİNİ KORU (karar). Atakta topun gerisindeki emniyet desteği (SupportRoles, rol 0) ve ön liberosuz orta sahada kademe (MidfieldCover) her yeniden seçimde o anki uzaklığa göre verilir.
        /// Görevi son [1] sn içinde yapan oyuncu yeniden seçimde [0] m (emniyet) / [2] m (kademe) avantajla değerlendirilir: belirgin biçimde daha uygun biri çıkmadıkça görevinde kalır —
        /// top kısa süre kaybedilip geri alınınca iki orta saha yer değiştirmez. Kademeyi tutan orta saha [3] m'den uzaktaki ileri göreve (ceza sahası önü desteği, geç koşu) çağrılmaz. [0], [2], [3] = 0: kapalı.</summary>
        [DataMember(Order = 375)] public double[] MatchJobKeep = { 6, 8, 6, 10 };
        /// <summary>KADEME GERİ KOŞTURMAZ (karar). Ön liberosuz orta sahada kademe noktası (MidfieldCover) son üçlükte emniyet hattına bağlıdır: topun 25–30 m gerisinde kalır. Top [2] m'den ilerideyken:
        /// topun [1] m'den fazla önündeki orta saha kademeye seçilmez; seçilen oyuncu topun [0] m gerisinden daha geriye çekilmez, zaten daha gerideyse olduğu yerde kalır — pas çıkıp top havadayken
        /// ceza sahasındaki orta saha orta sahaya sprint atmaz. [0] = 0: kapalı.</summary>
        [DataMember(Order = 376)] public double[] MatchCoverHold = { 8, 0, 60 };
        /// <summary>TOPUN ÖNÜNDEKİ OYUNCU GERİYE KOŞTURULMAZ (karar; topsuz hareketin ortak kuralı). Takım toptayken, hedef hangi kuraldan gelirse gelsin, oyuncu topu tutanın (pas havadaysa alıcının) gerisine koşturulamaz:
        /// topu tutanın [2] m ve daha fazla önündeki oyuncu olduğu derinlikte kalır, hizasındaki oyuncu en çok [1] m gerisine iner (arası doğrusal), zaten daha gerideki oyuncu daha geriye gitmez. Emniyet desteği de
        /// topu tutanın [2] m'den fazla önündeki oyuncuya verilmez. Kapsam dışı: stoperler, kaleci, topa giden oyuncular, bilerek kurulan emniyet düzeni (kademe, uzak bekin emniyet yeri). [0] = 0: kapalı.</summary>
        [DataMember(Order = 377)] public double[] MatchNoBackRun = { 1, 8, 5 };
        /// <summary>DESTEK NOKTASI TOPU SÜRENLE İLERLER (karar). Destek noktası (SupportPoint) bir kez seçilip 2–2,5 sn sahada sabit kalır; topu süren oyuncu o sürede noktaya kendisi varır. [0] topu tutan
        /// [1] m/s'den hızlı sürüyorsa nokta onun kaç sn sonraki yerine göre seçilir (0 = bugünkü yeri); [2] saklanan noktanın topu tutanla birlikte kayma payı (1 = tam, 0 = sahada sabit).
        /// [3] boşa kaçış (markajdan sıyrılma) topu tutanın — sürüyorsa [0] sn sonraki yerinin — gerisindeki bir noktaya yapılmaz (1 açık, 0 kapalı).</summary>
        [DataMember(Order = 378)] public double[] MatchSupportMove = { 1.0, 2.0, 1.0, 1 };
        /// <summary>HAT, ÜSTÜNE GELEN TOPA ÇIKMAZ (karar). Savunma hattının yeri topun yerinden hesaplanır; topu tutan rakip baskısızken de hat öne çıkıp rakip sürmeye başlayınca geri kaçar.
        /// Topu tutan rakibin [0] m içinde bizden kimse yoksa (0 = kural kapalı), kendi kalesine doğru [1] m/s'den hızlı gitmiyorsa ve hat oyuncusunun en çok [3] m önündeyse, savunma hattı oyuncusunun
        /// (stoper / bek; şekilde ya da örtücü) hedefi bulunduğu yerin [2] m'den fazla önünde olamaz. Rakibe basılırken, top geri giderken ya da uzaktayken hat çıkar.</summary>
        [DataMember(Order = 379)] public double[] MatchLineHold = { 4, 0.5, 0, 30 };
        /// <summary>YUVARLANMA (karar): yerdeki sahipsiz top sabit frenle bir anda durmaz; boşa giden yerden pas hedefinde bir anda yavaşlamaz. [0]: yavaşlamanın azalmaya başladığı hız (m/sn; 0 = kural kapalı — top
        /// MatchBallRollDecel ile doğrusal yavaşlayıp tam durur, pas hedefte bir anda MatchLooseKeep payına iner). [1]: bu eşik topun sahipsiz kaldığı andaki hızının en çok bu payıdır (yavaş seken top da kısa yuvarlanır).
        /// Eşiğin altında yavaşlama = MatchBallRollDecel × hız / eşik + [2] (m/sn²; [2] topu sonunda durduran artık fren). [3]: boşa giden yerden pasın MatchLooseKeep ile kesilen hızı bu sürede söner (sn; 0 = bir anda).
        /// Yol uzamasın diye MatchLooseKeep ve MatchLoftedLandKeep bu kuralla birlikte ayarlıdır (kural kapatılırsa eski değerleri 0,45–0,60 ve 0,50–0,65).</summary>
        [DataMember(Order = 380)] public double[] MatchBallRoll = { 3.0, 0.5, 0.08, 0.45 };
        /// <summary>NİŞAN SEÇİMİ (karar; MatchSim.FootTarget): ayakla vuruşta nişan kurayla çekilir (kale genişliğinde rastgele), sonra vurucunun becerisine göre kayar — usta bitirici kaleciyi görüp açık köşeye
        /// vurur, zayıf bitirici kalecinin üstüne; ortalama bitiricide nişan kurada kalır. Beceri = 0,6 × Finishing + 0,4 × Composure (1–20; yorgunluk, moral ve baskıyla). [0]: nişanın açık köşeye en çok
        /// çekilme payı (0 = kural kapalı: nişan tamamen rastgele). [1]: baskının payı (çekiş / (1 + [1] × baskı)). [2]: nötr beceri (nişan kurada kalır); [3]: açık köşeye tam çekişin becerisi.
        /// [4], [5]: köşe hedefinin direğin içinde kalan payı, m (nötr → usta). [6]: zayıf bitiricinin nişanının kalecinin kapattığı yere en çok kayma payı; [7]: bu payın tam olduğu beceri.</summary>
        [DataMember(Order = 381)] public double[] MatchShotPick = { 0.6, 0.6, 15, 19, 1.4, 1.0, 1.0, 10 };
        /// <summary>MÜCADELE BECERİSİ (karar; MatchSim.DuelSkill): ikili mücadelenin (müdahale) ve çalım karşılamanın sonucunda savunmacının puanı — [0] Tackling, [1] Anticipation, [2] Strength, [3] Decisions,
        /// [4] Aggression payı (toplamı 1). Tackling belirleyicidir: iyi müdahaleci topu alır, kötüsü geçilir. Genel savunma puanı (Marking, Concentration dâhil) pas kesmede, orta bloklamada, şut baskısında ve
        /// tepki süresinde kullanılmaya devam eder. [0] = 0: kural kapalı (mücadelede de genel savunma puanı; Tackling'in payı dörtte bir).</summary>
        [DataMember(Order = 382)] public double[] MatchDuelSkill = { 0.55, 0.15, 0.12, 0.10, 0.08 };
        /// <summary>KALECİNİN YER TUTMASI VE BİRE BİR (karar). MatchKeeperSet — YER TUTMA: iyi yer tutan kaleci şuta hazır yakalanır, hamlesi erken başlar; kötü yer tutan geç kalır — vuruşlarda (penaltı hariç)
        /// tepki süresi [0] × ([1] − Positioning) / 8 sn uzar / kısalır; [1] nötr değer (ligin ortalama kalecisi aynı kalır). [0] = 0: kapalı (Positioning kurtarışa girmez).
        /// MatchKeeperOneOnOne — BİRE BİR: bire bir vuruşta kalecinin uzanması [0] × (One on Ones − [1]) / 8 m büyür / küçülür ([1] nötr değer). [0] = 0: kapalı (One on Ones yalnız çıkış mesafesinde).</summary>
        [DataMember(Order = 383)] public double[] MatchKeeperSet = { 0.06, 14.5 }, MatchKeeperOneOnOne = { 0.40, 15 };

        /// <summary>BAĞLANTI PERDESİ İNSAN TAKIMINDA (karar; MatchSim.Marking — ObserveConnection, ReviewConnections, ConnectionPriority, ScreenConnection): savunan takımın oyuncuları rakibin son üçlükte tekrar eden
        /// pas bağlantısını görüp alıcıyı adam almada öne alır ve pasçı topu alınca pas açısına bir oyuncu kaydırır. Yapay zekânın yönettiği takımda her zaman işler; bu anahtar 0'dan büyükse insan menajerin takımında da
        /// (iki takım aynı kuralla oynar; eşik nötr). 0: insan takımında kapalı.</summary>
        [DataMember(Order = 384)] public double MatchScreenHuman = 1;

        /// <summary>İNSAN MENAJERİN TAKIMINA KARIŞILMAZ (karar): motor, insan menajerin yönettiği takımın davranışını skora göre KENDİLİĞİNDEN değiştirmez — öne çıkmak, risk almak, çekilmek menajerin kararıdır
        /// (mentalite, talimat, bağırış). Skoru okuyan üç davranış yalnız yapay zekânın yönettiği takımda işler; bu dizi insan takımı içindir (0 = kapalı, 1 = açık):
        /// [0] skor eğilimi (MatchSim.ScoreIntent: 60. dakikadan sonra gerideyken hücuma katılım ve çalım / şut / ara pas tercihi artar, öndeyken azalır) ·
        /// [1] gerideyken 78. dakikadan sonra zor uzak şuta daha kolay gitme (MatchSim.Decisions) · [2] kontra planında gerideyken kurulmuş bloğa karşı bir merkez orta sahanın forvete yaklaşması (MatchSim.Positioning).</summary>
        [DataMember(Order = 385)] public double[] MatchScoreReadHuman = { 0, 0, 0 };

        /// <summary>OYUNUN GİDİŞİ — yapay zekâ menajer (karar; MatchSim.AiFlow, AiManage, AiLeadPlan): maç içi hamlelerin dakikası yalnız saate değil oyunun gidişine de bağlıdır. Akış = son [1] dakikada iki takımın
        /// şutları (şut başına xG + 0,03) farkı / [2], −1 (eziliyor) … +1 (baskın); yalnız atılan şutlara bakar, zar çekmez. Gerideyken hücuma dönme dakikaları akış × [3] (ilk kademe) ve akış × [4] (ikinci kademe) dk kayar
        /// (baskın takım geç, pozisyon bulamayan erken); "her şey ileri" yalnız erkene, en çok [5] dk. Öndeyken ezilen takımın skoru koruma saati en çok [6] dk erkene gelir. Aynı skorda alınan karar geri alınmaz.
        /// [0] genel çarpan (0: kapalı — hamleler yalnız saate bağlı).</summary>
        [DataMember(Order = 386)] public double[] MatchAiFlow = { 1, 20, 0.6, 8, 5, 3, 8 };
        /// <summary>HAVA TOPUNU KAZANAN VURUR — karar (MatchSim.FirstShotHit): kafa vuruşunda hava düellosunu kaybeden rakip (vuranın dibindeki adamı) topu gövdesiyle kesemez — vuran onun üstünden vurmuştur.
        /// Öbür savunmacılar ve kaleci olağan keser. 1: açık · 0: kapalı (adam adama tutulan kornerde kafaların yarıdan çoğu markajcının gövdesinde kalıyordu).</summary>
        [DataMember(Order = 387)] public double MatchHeaderFree = 1;
        /// <summary>KORNERDE KALABALIK — karar (MatchSim.KeeperReach): korner kafasında kalecinin tepkisi bu kadar saniye gecikir (önü kalabalık, topu geç görür). 0: kapalı (yerinde hazır bekleyen kaleci
        /// kaleyi bulan korner kafalarının neredeyse hepsini kurtarıyordu).</summary>
        [DataMember(Order = 388)] public double MatchCornerKeeperLate = 0.20;
        /// <summary>SERBEST VURUŞ NİŞANI — karar (MatchSim.FreeKickTarget, KickShot): [0] vuruş hatası çarpanı (0: kural kapalı — nişan rastgele, hata ×0,76) · [1] köşe hedefi direğin kaç m içinde ·
        /// [2] barajın üstünden geçiş payı, m · [3] kavisin en yüksek değeri, m. Vurucu köşeye nişan alır (serbest vuruş becerisine göre) ve topu barajın üstünden aşırtır.</summary>
        [DataMember(Order = 389)] public double[] MatchFreeKickAim = { 0.3, 0.7, 0.25, 2.4 };
        /// <summary>GERİDEN GELEN UZAKTAN DENER — karar (MatchSim.Decide, şut seçeneği): uzaktan şut isteği (MatchLongShotUrge) oyuncunun hattına göre çarpılır — sırayla forvet · hücum ortası ve kanat ·
        /// orta saha · ön libero ve kanat bek · savunma. 1: değişmez. Ceza sahası dışından şutların çoğunu forvet değil arkasındaki oyuncular atar.</summary>
        [DataMember(Order = 390)] public double[] MatchLongShotRow = { 0.8, 1, 1.8, 1.8, 1.4 };
        /// <summary>ÜST DÜZEY BİTİRİCİLİK — karar (MatchSim.Shoot, FootTarget): vuruşun kendisinde — isabet (hata payı), topun hızı ve nişan seçimi — vuruş becerisi [0]'ın üstünde [1] katı sayılır:
        /// 15 ve 0,5 ile 19 → 17, 20 → 17,5 (kimse her pozisyonu gole çevirmez); [0]'a kadar değişmez. Ayakla vuruş, kafa ve penaltıda geçerlidir, serbest vuruşta uygulanmaz.
        /// Maçtaki şut ya da gol sayısına bağlı değildir. [0] = 0: kapalı.</summary>
        [DataMember(Order = 391)] public double[] MatchFinishTop = { 15, 0.5 };
        /// <summary>ÖNÜ KAPALIYKEN VURULMAZ — karar (MatchSim.Decide, FrontShut): oyuncunun dibinde, kale tarafında rakip saha oyuncusu duruyorsa şut seçeneği yoktur — oyuncu pas arar, topu çeker ya da yer açar;
        /// önü açılınca vurur. "Önünde": oyuncudan kale ortasına giden doğrultuda [0] m içinde, yanal olarak [1] + [2] × uzaklık m içinde. Bire birde ve kaleye 5,5 m'den yakında uygulanmaz;
        /// kafa vuruşunu etkilemez. [0] = 0: kural kapalı.</summary>
        [DataMember(Order = 392)] public double[] MatchShotShut = { 2.5, 0.8, 0.3 };
        /// <summary>YARIM POZİSYONDA PAS — karar (MatchSim.Decide, şut seçeneği): pozisyonu net değilse (xG &lt; [0] × hat payı) ve verebileceği bir pas varsa (faydası ≥ [1]) oyuncu vurmaz, pası verir;
        /// ceza sahasında bırakma pasının "zayıf şut yeri" eşiği de aynı değere çıkar (geride, 14 m içinde boş duran arkadaşına bırakır). Hat payı [2]–[6]: forvet · hücum ortası ve kanat · orta saha ·
        /// ön libero ve kanat bek · savunma (0: o hatta kural yok). Bire birde, kaleye 5,5 m'den yakında ve hazır gelen topta (kesme pası / yandan servis) uygulanmaz; pas yoksa oyuncu vurabilir.
        /// Maçtaki şut sayısına bağlı değildir. [0] = 0: kapalı.
        /// ÇEVREDEKİ BOŞ ARKADAŞA PAS ([7]–[10]): kuralın açık olduğu hatta, net pozisyonu olmayan oyuncu ceza sahasındayken yanında ya da ceza sahası çizgisinde boş duran arkadaşına topu verir —
        /// alıcı 72 m'den ileride, [7] m içinde, kaleye ondan 3 m'den fazla yakın değil, en çok [10] m geride (kanat oyuncusu [11] m: yanda kimse yoksa top kanada çıkar) ve [8] m içinde rakibi yok;
        /// bu pas kale önünden dışarı / geri pas yasaklarından muaftır, ilerleme payı en az [9] sayılır. [7] = 0: bu pas kapalı.</summary>
        [DataMember(Order = 393)] public double[] MatchShotPass = { 0.17, 0.03, 1, 0, 0, 0, 0, 22, 2.5, 0.8, 6, 10 };
        /// <summary>YAN DESTEK — karar (MatchSim.AttackPosition): yarım pozisyonda pas kuralının (MatchShotPass) açık olduğu hattan bir oyuncu topla ceza sahasındayken (kale çizgisine [5] m'den ileride)
        /// ona en yakın orta saha / ileri oyuncu yanına koşar — topu tutanın [2] (ya da [2] + 2) m gerisinde, [1] (ya da [1] + 4) m sağında ya da solunda; o noktada [4] m içinde rakip yoksa, pas yolu açıksa, yer boşsa ve koşusu
        /// [3] m'yi geçmiyorsa. Koşu istek koşusudur (pas koşu yoluna oynanır). KANAT CEZA SAHASINA YAKLAŞIR ([6]): kanat oyuncusu en yakın arkadaş olmasa da kendi yanındaki noktaya koşar —
        /// rotası [3] + [6] m'ye kadar, takımın iki koşu arası beklemesi yerine kendi beklemesiyle; öbür oyunculardan en yakını yine koşar ([6] = 0: kanada ayrı kural yok). [0] = 0: kapalı.</summary>
        [DataMember(Order = 394)] public double[] MatchSideSupport = { 1, 8, 2, 14, 2.5, 86, 6 };
        /// <summary>HÜCUM GÖREVLİ ORTA SAHA CEZA SAHASINA GİRER — karar (kolektif oyun: goller yalnız forvete kalmasın). [0] = 1: açık. Hücum görevindeki merkez orta saha (Central Midfielder · Attack,
        /// Mezzala · Attack) ve Box to Box, takım ileri oynuyorken (ileri ≥ 0,5) top [1] m'yi geçince ceza sahasında yer alır: penaltı noktası hizası ([2] m), topun bulunduğu yanda ([3] m; sütun başına
        /// [4] m) — hücum ortası gibi koşarak girer, ofsayt çizgisinin gerisinde bekler. Top [5] m'yi geçince topun gerisindeki destek ve kademe görevlerine yazılmaz. [6] = 1: yapay zekâ kulübü,
        /// temkinli (Defensive ve altı) değilse, ön libero / geride kalan oyuncu dışındaki merkez orta sahalarından hücum görevine en uygun olana Attack görevi verir. İnsan menajer görevi kendisi seçer.
        /// [7] = 1: merkez orta sahalarından hiçbirine hücum görevi ya da Box to Box verilmemiş takımda, rolü "Team default" olan merkez orta sahalardan hücum görevine en uygun olanı hücum görevli sayılır
        /// (ortada en az iki oyuncu varsa; menajerin rol verdiği oyuncuya dokunulmaz) — rol seçmeyen menajerin takımında da bir orta saha ceza sahasına girer.
        /// [0] = 0: kapalı (merkez orta sahanın ceza sahasında yeri yok, yapay zekâ merkez orta sahaya hücum görevi vermez).</summary>
        [DataMember(Order = 395)] public double[] MatchMidAttack = { 1, 72, 89.5, 6, 4, 66, 1, 1 };
        /// <summary>BAYRAK HEMEN KALKAR — karar: pasın adresi pas anında ofsayttaysa yardımcı hakem topun oyuncuya ulaşmasını beklemez; pastan bu kadar sn sonra, top hâlâ ona gidiyorsa ve pasın düşeceği
        /// yere ondan yakın rakip yoksa düdük çalar — oyuncular pas anındaki yerlerindeyken (karar sahada görülür). Rakip daha yakınsa beklenir: oyuncu topa dokunursa çalınır, rakip alırsa oyun sürer.
        /// Geç bayrak kurası (MatchOffsideLatePct) o anda çekilir. 0: bayrak top oyuncuya ulaşınca kalkar.</summary>
        [DataMember(Order = 396)] public double MatchOffsideFlagDelay = 0.5;
        /// <summary>DERİN SERBEST VURUŞTA BLOK GERİ ÇEKİLİR — karar: rakibin kendi sahasının derinliğinden kullanacağı serbest vuruşta (ofsayt vuruşu dâhil) vuruşu kullanmayan takım rakip yarı sahaya
        /// yerleşmez, kendi sahasına doğru çekilir. [0] = 1: açık. Vuruş, rakibin hücum ettiği kaleye [1] m'den uzaksa blok kayması [2] m içinde [3] m'ye iner (olağan tavan 33 m: savunma hattı orta
        /// çizgide; [3] = 12: savunma 29, orta saha 49, forvet 67 m'de), pres düğmesiyle ± [4] m. Top oyuna girince blok olağan kuralla yeniden çıkar. [0] = 0: kapalı.</summary>
        [DataMember(Order = 397)] public double[] MatchDeepKickDrop = { 1, 55, 15, 12, 5 };
        /// <summary>CEZA SAHASI ÇEVRESİNDEKİ SERBEST VURUŞ ORTALANIR — karar: kaleye MatchFreeKickFarDist m'den yakın serbest vuruşta vurucu şut, ceza sahasına orta, yandaki arkadaşa kısa pas ve ceza
        /// yayındaki arkadaşa pas arasında ağırlıkla kura çeker. Şut ya da orta seçeneği varken kısa pasın ağırlığı × [0], yaya pasın ağırlığı × [1]: vuruş ceza sahasına gider, geriye kısa pas seyrektir.
        /// Kornere uygulanmaz. [0] = [1] = 1: kapalı.</summary>
        [DataMember(Order = 398)] public double[] MatchFreeKickPlay = { 0.1, 0.5 };
        /// <summary>UZUN SÜRÜŞ (karar). Tek oyuncu sahayı baştan başa topla geçmez: bir sahiplikte topla koşulan yol uzadıkça sürücü yavaşlar, rakip daha çabuk dalar, top arkadaşa oynanır.
        /// Etki yol [0] m'yi geçince başlar (0 = kural kapalı), [1] m'de tamdır; arası doğrusal. Tam etkide: [2] topla koşu hızından düşülen pay, [3] ceza sahası dışında erişimdeki rakibin müdahale fırsatının tabanı
        /// (× müdahale talimatı; arkadan gelende Tackling'e göre), [4] geçilen savunmacının yeniden dalma bekleme süresinden düşülen saniye, [5] ikili mücadelede savunmacıya eklenen puan,
        /// [6] 1 = kontranın sürüş primi ve geri pas cezası da söner, sürüş faydasının kontra tabanı olağan tabana iner, [7] müdahale erişimine eklenen metre (kayarak müdahale). Kaleciye işlemez —
        /// MatchSim.LongCarry, Move, Tackles, Decide.</summary>
        [DataMember(Order = 399)] public double[] MatchLongCarry = { 18, 40, 0.18, 1.0, 3.5, 3.0, 1, 0.6 };
        /// <summary>Yapay zekâ yorgunluk değişikliğinde iki duraklama arası en az (sn): 3 duraklama 58'–85' arasına yayılır (10 dk).</summary>
        [DataMember(Order = 160)] public double MatchSubAiGap = 600;
        /// <summary>Sponsorluk ve başarı (Sim.Finance.SeasonSuccess): ilk sezon herkese IncomeSponsorshipMonthly; sonraki sezonun aylık sponsorluğu = taban × (SponsorFloorPct + (SponsorCeilPct − SponsorFloorPct) × S) / 100,
        /// S = sezon başarı puanı 0–1: lig sırası (şampiyon 1 · sonuncu 0) × SponsorLeaguePct + Avrupa (Şampiyonlar Ligi: lig evresinde elenen 0,30 · play-off 0,40 · son 16 0,55 · çeyrek 0,70 · yarı 0,85 · finalist 0,95 · şampiyon 1;
        /// Avrupa Ligi aynı merdiven × SponsorEuropaPct / 100; Avrupa'da değil 0) × SponsorEuroPct + FA Cup (kazanılan tur / 6: 3. turda elenen 0 … kupa 1) × SponsorCupPct, ağırlıklar yüzde (toplam 100).</summary>
        [DataMember(Order = 161)] public double SponsorFloorPct = 60, SponsorCeilPct = 150;
        [DataMember(Order = 162)] public double SponsorLeaguePct = 60, SponsorEuroPct = 25, SponsorCupPct = 15, SponsorEuropaPct = 60;
        /// <summary>Oyuncu satışı — kimin ilgilendiği (Sim.SaleAi.Interested, GameSession.AiSaleOffers): oyuncunun OVR'ı kulübün Best11'ine göre SaleFitLow … SaleFitHigh aralığındaysa (düzenli oynar, takımı taşımaz)
        /// ve kulübün kadro değeri oyuncunun değerinin SaleBuyerValueRatio katındaysa kulüp uygundur. Listedeki oyuncuya her gün SaleOfferDailyPct olasılıkla ilgilenen kulüplerden biri teklif getirir;
        /// istenen fiyat (yazıldıysa) değerin SaleAskMaxPct %'sinden yüksekse kimse gelmez. Teklifi reddedilen ya da görüşmeden çekilen kulüp SaleRebidDays gün yeniden gelmez.</summary>
        [DataMember(Order = 163)] public double SaleOfferDailyPct = 12, SaleAskMaxPct = 130, SaleBuyerValueRatio = 3;
        [DataMember(Order = 164)] public double SaleFitLow = -6, SaleFitHigh = 8; [DataMember(Order = 165)] public int SaleRebidDays = 21;
        /// <summary>Kuruluş yatırımının aylık işletme payı (yatırımın yüzdesi; Sim.Finance.MonthlyAllocation): Facilities bakım ve işletme — FM mertebesi (ground maintenance ≈ €0,5M/ay): €25M × %2 = €0,5M.
        /// Teknik ekip ve scout maaşları ayrı kalemdir (Staff Wages: seçilen kişilerin yıllık maaşlarının 1/12'si, kasadan).</summary>
        [DataMember(Order = 166)] public double FacilitiesMonthlyPct = 2;
        /// <summary>Takım antrenmanı (Sim.TeamTraining): beceri alanlarının seans kazanımı (× (1 − seviye/100)), beceri alanlarının yarı ömrü (gün), Physical'ın yarı ömrü, Physical'ın seans kazanımı; maçtaki en uç yüzdeler (alan 100'de): hücum bileşikleri, savunma bileşikleri, pas bileşiği, pas sapması, aceleci pas,
        /// teknik bileşikler, kontrol hatası, enerji kaybı; Match Practice maç formu (seans başına, tavan); antrenman sakatlığı (binde, oyuncu-gün başına yük birimi başına).
        /// Tavan yüzdeleri alan alan farklıdır (karar): alanların maçtaki gücü eşit değildir (Motor §18.8 ölçüsü — aynı çarpanla Technical en güçlü, Possession en zayıf); bir haftalık tam çalışma her alanda
        /// benzer gol farkı versin diye Attacking 40, Defending 35, Possession 40 (pas sapması 60), Technical 15 (kontrol hatası 22,5), Physical 30 seçilmiştir.
        /// Erime (karar): beceri alanlarının yarı ömrü 10 gün — bütün haftası tek alana verilen çalışmanın maçtaki etkisi nötr plana dönüldükten 30 gün sonra ≈ %1'e iner (Attacking: +%23 → +%0,9), daha eski çalışmanın
        /// izi kalmaz; beceri alanlarının seans kazanımı (TrainSessionGain 11,1) nötr noktayı 36,1'de tutacak biçimde seçilmiştir. Physical'ın kazanımı ayrıdır (TrainPhysicalSessionGain; yarı ömür 42 gün — yavaş kurulur, yavaş erir).</summary>
        [DataMember(Order = 120)] public double TrainSessionGain = 11.1, TrainHalfLifeDays = 10, TrainPhysicalHalfLifeDays = 42;
        [DataMember(Order = 248)] public double TrainPhysicalSessionGain = 8.1;
        /// <summary>Personel etkilerinin tavanları (Sim.StaffEffects; karar: PERSONEL YALNIZ EKLER — personel yoksa her çarpan ×1,00, eksi etki yok, en zayıf koç da bir şey katar). Kalite ölçüsü q (0–1, kapsama) ile
        /// çarpan = 1 + (tavan − 1) × q: StaffTrainingMax — koç çarpanı (takım antrenmanı alan alan, Tactical seansı, bireysel antrenman; ×1,00 … ×1,30); StaffYouthMax — 21 yaş ve altında Working with Youngsters
        /// (×1,00 … ×1,15); StaffRecoveryMax — kondisyon koçlarıyla günlük toparlanma (×1,00 … ×1,15); StaffInjuryRiskMin — kondisyon koçlarıyla antrenman sakatlığı riski (1 − (1 − tavan) × q: ×1,00 … ×0,80);
        /// StaffTreatmentMax — fizyonun tedavi hızı (1 + (tavan − 1) × Physiotherapy / 20 gün/gün; fizyosuz 1,0). Her kulüpte aynı formül: yapay zekâ kulüpleri kendi gerçek ekipleriyle (Sim.StaffPool).</summary>
        [DataMember(Order = 250)] public double StaffTrainingMax = 1.30, StaffYouthMax = 1.15, StaffRecoveryMax = 1.15, StaffInjuryRiskMin = 0.80, StaffTreatmentMax = 1.15;
        /// <summary>GÖSTERİLEN POTANSİYEL ARALIĞININ ÜST UCU (karar; Rating.PotentialGenerator.AssignUncertainty — tasarım §4.4): beyaz yıldızların tepesi gerçek PA'dan kaç yarım yıldız
        /// yukarıda olabilir ([en az, en çok]; oyuncu başına kura). 0–1: tepe gerçek PA'dır ya da ½★ fazlasıdır. Dünya kurulurken uygulanır; kayıttaki aralıklar saklandığı gibi kalır.</summary>
        [DataMember(Order = 291)] public int[] PaTopOverHalf = { 0, 1 };
        /// <summary>DURAN TOP LİSTELERİ (Squad › Set Pieces; Club.SetPieceTakers, MatchSim.ListedTaker): liste başına en çok SetPieceListMax oyuncu. MatchFreeKickFarDist: kaleye bu kadar m ve daha uzaktaki
        /// serbest vuruş kısa pasla başlar (doğrudan şut 30 m'ye kadar, orta bu mesafeye kadar) — vurucusu topa en yakın oyuncudur, serbest vuruş listesi yalnız bunun içinde geçerlidir.</summary>
        [DataMember(Order = 251)] public int SetPieceListMax = 5;
        [DataMember(Order = 251)] public double MatchFreeKickFarDist = 42;
        /// <summary>KOLTUK ADI HOŞGÖRÜSÜ (Net.SeatNames.Find — yüklenen çevrimiçi oyunda katılanın yazdığı ad kulübün menajer adıyla eşlenir): kısa olan adın her NetSeatNameTolerance harfi için bir yazım farkı
        /// hoş görülür (4 → 4–7 harfli adda 1, 8–11 harflide 2; daha kısa ad birebir olmalı). Büyük / küçük harf, Türkçe ve aksanlı harfler, boşluk ve noktalama zaten sayılmaz.</summary>
        [DataMember(Order = 252)] public int NetSeatNameTolerance = 4;
        /// <summary>BAĞLANTI BEKLEMESİ (çevrimiçi; karar: kopan beklenir). NetStallSeconds: istemci host'tan bu kadar saniye hiç veri almazsa bağlantı TAKILMIŞ sayılır — maç ekranı bekler, komut gönderilmez; veri
        /// yeniden akınca kendiliğinden sürer (NetTimeoutSeconds'a ulaşırsa bağlantı kopmuş sayılır). NetReconnectSeconds: bağlantısı kopan istemci bu aralıkla kendiliğinden yeniden bağlanmayı dener
        /// (aynı koltuk; dönünce maçı kaldığı saniyeden sürer).</summary>
        [DataMember(Order = 253)] public double NetStallSeconds = 5, NetReconnectSeconds = 3;
        /// <summary>FORMA / ÜRÜN SATIŞI (Sim.Finance.Merchandising; tasarım Finans §4.5) — her ay sonu, biten ayın son günü tarihiyle. AYLIK SATIŞ: ayın başarısı S (resmî maçlarda maç başı puan / 3;
        /// o ay resmî maç yoksa MerchNoMatchScore) ile aralık kurulur — S = 0'da MerchLow, S = 1'de MerchHigh [alt, üst], arası doğrusal; tutar aralıktan kulüp + ay başına kura.
        /// YILDIZ FORMASI: ay içinde transferle ya da kiralıkla gelen (oyunun kuruluş günü hariç), ay sonunda kulüpte olan oyuncu başına ek satış — yıldızı MerchStarLevels[1] ve üstü (4★ = OVR 84+) MerchStarBonusTop,
        /// MerchStarLevels[0] ve üstü (3★ = OVR 76+) MerchStarBonus aralığından kura.</summary>
        [DataMember(Order = 254)] public long[] MerchLow = { 1_000_000, 1_500_000 }, MerchHigh = { 3_000_000, 4_000_000 }, MerchStarBonus = { 500_000, 1_000_000 }, MerchStarBonusTop = { 1_500_000, 2_500_000 };
        [DataMember(Order = 254)] public double[] MerchStarLevels = { 3.0, 4.0 };
        [DataMember(Order = 254)] public double MerchNoMatchScore = 0.5;
        /// <summary>İğne ücreti (€; GameSession.ApplyResult — tasarım §9 "Sakatlıklar"): insan kulübünün maç kadrosundaki (ilk 11 ya da yedek; oyuna girse de girmese de) her iğneli sakat için,
        /// maç günü Match Day Expenses kalemine (notta oyuncunun adı). Karar: iğne ücretsizdir (0) — 0'da kalem yazılmaz, GO TO MATCH uyarısı tutar yazmaz.</summary>
        [DataMember(Order = 255)] public long InjuryInjectionCost = 0;
        /// <summary>AGRESİF SAVUNMANIN BEDELİ (maç motoru, MatchSim; Maç Motoru §22.11 — karar: yüksek pres, karşı pres, yüksek hat ve yüksek tempo bedelsiz olmaz).
        /// PRES KIRILINCA KONTRA (PressBeaten): pres ya da karşı pres yapan takımın gerisinde, en az MatchPressBreakPass m'lik ileri pastan sonra en az MatchPressBreakMen saha oyuncusu kalırsa rakipte geçiş
        /// MatchPressBreakTime sn yeniden başlar ve geride kalanlar MatchPressBreakTurn sn (× pres payı) dönüş süresi alır. MatchPressBreakMen 0: kapalı.
        /// YÜKSEK HATTIN ARKASI (HighLine): rakibin ofsayt hattı hücum edenin kalesinden MatchHighLineAt m'den yakınsa pay doğar (MatchHighLineSpan m'de tam): ara pas / aşırtma koşucusu hattın MatchHighLineDepth m daha
        /// gerisinden, MatchHighLineReach m daha uzaktan, MatchHighLineRun m daha uzun koşu payıyla ve × (1 + MatchHighLineUrge) faydayla seçilir; hat orta çizginin gerisindeyse çizgi orta çizgidir. MatchHighLineSpan 0: kapalı.
        /// YORGUNLUK: pres koşusunun enerji bedeli × MatchPressRunCost; karşı pres penceresinde topsuz koşu × (1 + MatchCpRunCost × karşı pres payı); top bizdeyken koşu × (1 + MatchTempoRunCost × (Tempo − 0,5) × 2) (0,5'in üstü); presçinin tetiği × (1 − MatchTirePress × yorgunluk);
        /// karşı pres payı × (1 − MatchTireCp × takımın ortalama yorgunluğu) — yorgunluk = (72 − enerji) / 52, 0–1.</summary>
        [DataMember(Order = 256)] public int MatchPressBreakMen = 5;
        [DataMember(Order = 256)] public double MatchPressBreakPass = 8, MatchPressBreakTime = 5, MatchPressBreakTurn = 1.0;
        [DataMember(Order = 256)] public double MatchHighLineAt = 56, MatchHighLineSpan = 10, MatchHighLineDepth = 6, MatchHighLineRun = 10, MatchHighLineReach = 12, MatchHighLineUrge = 1.0;
        /// <summary>KAPANMIŞ SAVUNMAYA KARŞI ŞUT TAVANI (MatchSim.Decide, Packed; Maç Motoru §22.12 — karar: tek taraflı maçta şut sayısı sınırsız büyümesin). Takımın şutu maçın o anına göre olağan hızı
        /// (MatchShotCapPace / 90 dk + MatchShotCapSlack) aştıysa ve rakibin kendi ceza sahası bölgesinde (kale çizgisine MatchPackedDepth m, orta eksene MatchPackedHalfWidth m) MatchPackedFrom'dan çok saha oyuncusu
        /// varsa (MatchPackedSpan oyuncuda tam pay): şut eşiği × (1 + MatchShotCapK × fazla şut (en çok MatchShotCapMax) × pay); uzaktan şut eşiğine payın MatchShotCapLong'u, şut seçeneğinin faydasına
        /// MatchShotCapUrge'u uygulanır (fayda ÷). Bire bir, penaltı ve duran toplar dışındadır. MatchShotCapK 0: kapalı.</summary>
        [DataMember(Order = 257)] public double MatchPackedDepth = 22, MatchPackedHalfWidth = 24, MatchPackedFrom = 5, MatchPackedSpan = 2;
        [DataMember(Order = 257)] public double MatchShotCapPace = 12, MatchShotCapSlack = 2, MatchShotCapK = 0.3, MatchShotCapMax = 10, MatchShotCapLong = 1.0, MatchShotCapUrge = 1.0;
        /// <summary>Duran topun gerçek süresi (MatchSim.DeadTime): her duran topta kurulum beklemesinden sonra maç saatinden yenen ek süre (sn, motor saati) — taç, kale vuruşu, serbest vuruş, korner; MatchDeadGoal: golden sonra herkes
        /// santra yerine dönünce, vuruştan önce. Bekleme ekranda hızlı sarılır (SimFrame.Waste). Olağan yeniden başlama süresi telafi edilmez. Gol sonrası bekleme tek kez sayılır. Top oyunda kalma süresini ve sahiplik sayısını gerçeğe yaklaştırır. 0: kapalı.</summary>
        [DataMember(Order = 258)] public double MatchDeadThrowIn = 10, MatchDeadGoalKick = 16, MatchDeadFreeKick = 18, MatchDeadCorner = 22, MatchDeadGoal = 50;
        /// <summary>KART ŞARTLARI (MatchSim.Tackles / Foul). Öfke: faul yiyen MatchAngerFouled × (0,6 + 0,8 × Aggression/20) kadar öfkelenir (arkadan ×1,5); sarı kart gören MatchAngerOnYellow × aynı çarpan
        /// (0: sarı kart öfkelendirmez); öfkeli oyuncunun müdahalesinin faul olasılığı × (1 + MatchAngerFoulK × öfke), faulünün sarıya dönme olasılığı × (1 + MatchAngerCardK × öfke); SARI KARTLI oyuncuda öfkenin
        /// bu iki çarpana giren payı MatchAngerBookedK (0: sarı kartlı oyuncu sakinleşir — öfke faulünü ve ikinci sarıyı artırmaz). Pres faulü: faul yiyen kendi yarı sahasındaysa (ileride basan oyuncunun faulü)
        /// sarı olasılığı × MatchPressFoulYellowK, doğrudan kırmızı olasılığı × MatchPressFoulRedK.</summary>
        [DataMember(Order = 259)] public double MatchAngerFouled = 0.15, MatchAngerOnYellow = 0, MatchAngerFoulK = 0.25, MatchAngerCardK = 0.30, MatchAngerBookedK = 0, MatchPressFoulYellowK = 0.5, MatchPressFoulRedK = 0.33;
        /// <summary>YÖNETİMİN TRANSFER BÜTÇESİ (Sim.Finance.BoardBudget, GameSession.BoardBudgets — Finans §2.1): insan kulüplerine yılda iki duyuru — kış (BoardWinterDate: ay, gün — 1 Ocak, ara transfer)
        /// ve sezon sonu (BoardSummerDate — 1 Haziran, yeni sezonun bütçesi); tutar o günkü kasaya (OVERALL BALANCE; o gün işlenen transfer paraları hariç — Finance.BoardBalance) göre hesaplanır ve mevcut
        /// transfer bütçesine eklenir (kasaya para girmez).
        /// Kasa ≥ 0: Board*Base aralığından kura + kasa × Board*Pct aralığından kura (%). Kasa &lt; 0 ve lig sırası BoardSuccessTop içinde: Board*Base aralığından — ilk BoardSuccessUpper sıra aralığın üst
        /// yarısından, sonrakiler alt yarısından. Kasa &lt; 0 ve başarısız: Board*Loss[0] + (Board*Loss[1] − Board*Loss[0]) × kura × (1 − borç / sınır); sınır her duyuruda BoardLossLimit aralığından kurayla
        /// çekilir (borç sınıra varınca yalnız alt uç). Kuralar dünya seed'i + kulüp + günden deterministik; tutar €10K'ya yuvarlı.</summary>
        [DataMember(Order = 260)] public int[] BoardWinterDate = { 1, 1 }, BoardSummerDate = { 6, 1 };
        [DataMember(Order = 260)] public long[] BoardWinterBase = { 3_000_000, 6_000_000 }, BoardWinterLoss = { 0, 5_000_000 }, BoardSummerBase = { 10_000_000, 15_000_000 }, BoardSummerLoss = { 5_000_000, 10_000_000 }, BoardLossLimit = { 40_000_000, 60_000_000 };
        [DataMember(Order = 260)] public double[] BoardWinterPct = { 15, 25 }, BoardSummerPct = { 20, 30 };
        [DataMember(Order = 260)] public int BoardSuccessTop = 6, BoardSuccessUpper = 3;
        /// <summary>Yapay zekâ kulübünün kiralık teklifinde aylık ücretin açılışta ÖNERİLMEME olasılığı (%; LoanAi.BuildOffer): kura tutarsa teklifte aylık ücret 0 yazılır — pazarlık payıdır;
        /// kulübün gizli tavanı ücretli paketten (LoanOfferFeePct ile) hesaplandığından veren menajer karşı teklifte ücret isteyebilir. 0: her teklifte ücret önerilir; 100: hiç önerilmez.</summary>
        [DataMember(Order = 261)] public double LoanOfferNoFeePct = 50;
        /// <summary>SATIŞ DİRENCİNİN YUMUŞAMASI (Sim.TransferAi). TransferKeyRelaxPct: sınır zarının tutma olasılığı (%; kura sırası başına) — tutarsa vazgeçilmezlik sınırı TransferKeyRank yerine
        /// TransferKeyRankRelaxed'dir (sırada yalnız ilk o kadar oyuncu vazgeçilmez; yedeksizlik vazgeçilmez yapmaz). TransferRefuseGapCut: alıcı kulübün en iyi 11 ortalaması satanınkinden
        /// yüksekken farkın her puanının "satılık değil" olasılığından götürdüğü pay (%; 6 → 10 puan fark olasılığı %60 küçültür, 16,7 puan ve üstü sıfırlar). 0: zar / indirim yok.</summary>
        [DataMember(Order = 262)] public double TransferKeyRelaxPct = 40, TransferRefuseGapCut = 6;
        [DataMember(Order = 262)] public int TransferKeyRankRelaxed = 1;
        /// <summary>İLGİNİN SÖNMESİ (Sim.SaleAi.InterestFades; GameSession.AiSaleOffers / AiLoanOffers): yapay zekâ kulübünün insan kulübünün oyuncusuna ilgisi (kadro listesinde Wnt rozeti) her seferinde
        /// teklife dönmez — teklif günü bu olasılıkla (%; ilgi başına aralıktan çekilir) kulüp vazgeçer: teklif gelmez, rozet kalkar. Transfer ve kiralık ilgisinde aynı. 0, 0: her ilgi teklif gününe kadar yaşar.</summary>
        [DataMember(Order = 263)] public double[] SaleInterestFadePct = { 10, 15 };
        /// <summary>KALECİ HAVADAN TOPTA (MatchSim.KeeperClaim; MaçMotoru §17). Ortaya çıkış: rakibin havadan ortası kale çizgisine MatchKeeperClaimDepth m ve orta eksene MatchKeeperClaimWide m içine inecekse ve kaleci
        /// toptan önce varabiliyorsa MatchKeeperClaimWill olasılıkla (orta başına kura) çıkar. Kendi ceza sahasına havadan inen topun MatchKeeperClaimReach m içindeki kaleci topa eliyle oynar: başarı =
        /// lojistik(MatchKeeperClaimBias + MatchKeeperClaimSlope × (hava bileşiği − 12) − MatchKeeperClaimCrowd × topun 3 m içindeki rakip sayısı); başarırsa MatchKeeperClaimCatch + MatchKeeperCatchSlope × (hava − 12) −
        /// MatchKeeperCatchCrowd × rakip olasılıkla tutar, yoksa yumruklar (top MatchKeeperPunch m öteye, ikinci top); başaramazsa ıskalar — kale MatchKeeperFlapTime sn boş sayılır. MatchKeeperClaimDepth ya da
        /// MatchKeeperClaimReach 0: kural kapalı.
        /// KAFA VURUŞU (MatchSim.Shoot; §14.3): MatchHeaderSlope = kafa ve korner kafasında kafa bileşiğinin gol olasılığına eğimi (logit / puan; ayakla vuruşta MatchFinishSlope), MatchHeaderBias = orta ve
        /// serbest vuruş kafasının gol payı (logit; korner kafasına uygulanmaz — onun payı MatchCornerHeaderXg).</summary>
        [DataMember(Order = 264)] public double MatchKeeperClaimDepth = 7.5, MatchKeeperClaimWide = 9.0, MatchKeeperClaimReach = 2.5, MatchKeeperClaimBias = 2.2, MatchKeeperClaimSlope = 0.20, MatchKeeperClaimCrowd = 0.35;
        [DataMember(Order = 264)] public double MatchKeeperClaimCatch = 0.50, MatchKeeperCatchSlope = 0.04, MatchKeeperCatchCrowd = 0.12, MatchKeeperFlapTime = 2.0, MatchHeaderSlope = 0.16, MatchHeaderBias = 0.65;
        [DataMember(Order = 264)] public double[] MatchKeeperClaimWill = { 0.55, 0.85 }, MatchKeeperPunch = { 8, 18 };
        /// <summary>TRANSFER SÖYLENTİSİ (GameSession.Rumour; Tasarım §9): insan kulübünün alıcı ya da satıcı olduğu transfer / kiralık girişimi TransferRumourPct olasılıkla (%; girişim başına aralıktan çekilir) sızar —
        /// oturan bütün menajerlere "Transfer rumours" mesajı. TransferRumourOfferPct: sızan girişimin doğrudan teklif olarak ("have offered €X for …", ilk teklif günü) sızan yüzdesi; kalanı görüşme olarak
        /// ("are in talks to sign …", kulüpler pazarlığa girince) sızar. TransferRumourPct 0, 0: söylenti çıkmaz.</summary>
        [DataMember(Order = 265)] public double[] TransferRumourPct = { 30, 50 };
        [DataMember(Order = 265)] public double TransferRumourOfferPct = 35;
        /// <summary>İMZA HABERİ (GameSession.SigningNews; Tasarım §9): imzalanan (onaylanan) her transfer — insan kulübünün aldığı ya da yapay zekâ kulübünün insan kulübünden aldığı oyuncu — imza gününün
        /// ertesi günü oturan bütün menajerlerin gelen kutusuna haber olarak düşer ("&lt;kulüp&gt; sign &lt;oyuncu&gt;"). Kiralıklar haber olmaz. false: haber çıkmaz.</summary>
        [DataMember(Order = 266)] public bool TransferSigningNews = true;
        /// <summary>HAYLAYTIN KESİLDİĞİ AN (MatchPage.HighlightEnd; Maç Motoru §21): haylayt yalnız SAKİN bir anda biter — top ölü (taç, korner, aut, faul, gol sonrası) ya da topun sahibi (tutan / son tutan) hücum ettiği kaleye
        /// MatchHighlightCalmDist m'den uzakta (orta alan ya da kendi yarısı); ayrıca MatchHighlightShotLook sn içinde şut olmamalı ve MatchHighlightDangerLook sn içinde top sahibinin hücum ettiği kaleye
        /// MatchHighlightDangerDist m'den yaklaşmamalı (hızlı atak). Olağan bitiş anı sakin değilse haylayt sakin ilk ana kadar uzar (en çok MatchHighlightMaxExtend sn); o sürede sakin an yoksa kilit andan
        /// sonraki son sakin anda kesilir (atağın ortasına girilmez).</summary>
        /// <summary>SAKATLIK SINIFLARININ SÜRESİ (gün, en az–en çok; Sim.Injuries.Window — maç, antrenman ve sezon başı sakatlığı, enjeksiyonla uzayan sakatlığın sınıf büyümesi, ekrandaki aralık):
        /// çok hafif (Minor) 7–14 (1–2 hafta) · hafif (Moderate) 14–42 (2–6 hafta) · orta (Serious) 42–63 (6–9 hafta) · ağır (Major) 60–90 (2–3 ay).
        /// TrainingInjurySharePct: antrenman sakatlığının ağırlık payları (%) — çok hafif, hafif, orta; kalanı ağır (41 / 41 / 15 → ağır %3; sakatlık başına ortalama ~25,9 gün).</summary>
        [DataMember(Order = 268)] public int[] InjuryDaysMinor = { 7, 14 }, InjuryDaysLight = { 14, 42 }, InjuryDaysMedium = { 42, 63 }, InjuryDaysSerious = { 60, 90 };
        [DataMember(Order = 268)] public double[] TrainingInjurySharePct = { 41, 41, 15 };
        [DataMember(Order = 267)] public double MatchHighlightCalmDist = 35, MatchHighlightDangerDist = 25, MatchHighlightShotLook = 6, MatchHighlightDangerLook = 4, MatchHighlightMaxExtend = 20;
        [DataMember(Order = 256)] public double MatchPressRunCost = 1.8, MatchCpRunCost = 0.8, MatchTirePress = 0.6, MatchTireCp = 0.8, MatchTempoRunCost = 0.5;
        /// <summary>VARSAYILAN HAFTA VE NÖTR PLAN (karar; Sim.TrainingSchedule.DefaultFor, Sim.TeamTraining.NeutralPlan): pazartesiden pazara, gün başına sabah ve öğleden sonra seans kodu (14 sayı; TrainingSession sırası:
        /// 0 Physical · 1 Attacking · 2 Defending · 3 Tactical · 4 Possession · 5 Rest · 6 Technical · 7 Match Practice) — Pzt Rest / Attacking · Sal Tactical / Physical · Çar Defending / Technical · Per Attacking / Tactical ·
        /// Cum Match Practice / Defending · Cmt Technical / Possession · Paz Rest / Rest: haftada Physical 1, Attacking 2, Defending 2, Possession 1, Technical 2, Tactical 2, Match Practice 1. Training sayfasındaki COPY DEFAULTS TO
        /// haftayı bununla doldurur; yakınında maç olmayan yapay zekâ kulübü bununla çalışır. NÖTR PLAN BU HAFTADIR: alan seviyelerinin nötr noktası (Training sayfasındaki beyaz çizgiler; maçta "etkisiz" seviye) bu haftanın dengesidir.</summary>
        [DataMember(Order = 329)] public int[] TrainDefaultWeek = { 5, 1, 3, 0, 2, 6, 1, 3, 7, 2, 6, 4, 5, 5 };
        /// <summary>FARKTA VİTES DÜŞÜRME (karar; Sim.Matches.MatchSim.RefreshMenDials, Tw — Motor §19.7): MatchCoastLead (3) ve üstü farkla öndeki takım maçı yönetir — düğmeleri MatchCoastDials kadar kayar
        /// [tempo, pres, risk, ileri çıkan] (hücum isteği iner; pres 0: savunması zayıflamaz), zaman geçirmesi en az MatchCoastTimeWaste (Time wasting Never'da oyalanmaz). Nitelikler değişmez. Fark eşiğin altına inince
        /// kalkar. İnsan ve yapay zekâ takımlarında aynı işler. Ölçü (iki sezon, 684 maç, aynı tohumlar): 5+ farklı skor %3,8 → %2,3, 3+ öndeyken atılan gol −%26, ilk üçün averajı −3, puanlar aynı. Nitelik düşürmek
        /// (denendi: × 0,97) 3-0'dan 3-3'e dönen maçları %3'e çıkarıyordu. MatchCoastLead 0 = kapalı.</summary>
        [DataMember(Order = 330)] public int MatchCoastLead = 4;
        [DataMember(Order = 330)] public double MatchCoastTimeWaste = 0.75;
        [DataMember(Order = 330)] public double[] MatchCoastDials = { -0.15, 0, -0.20, -0.20 };
        /// <summary>OYUNCU BAŞINA DİNLENME (karar; TRAINING › Individual › REST — IndividualTrainingCommand Target = Rest; Player.RestUntilDay): bir oyuncunun tek seferde alabileceği en uzun dinlenme (gün, bugün dâhil).
        /// Dinlenen oyuncunun kondisyonu iki Rest seansıyla toparlanır (TrainCondRest), o gün antrenman sakatlığı, idman maçının maç formu ve bireysel antrenmanı yoktur; takımın alan seviyeleri ve Tactical
        /// kazancı antrenmana çıkan sağlam oyuncuların payıyla çarpılır (Sim.TeamTraining.Participation).</summary>
        [DataMember(Order = 331)] public int PlayerRestMaxDays = 7;
        /// <summary>SCOUT İŞLERİ (karar; tasarım §5.4 "Scout işleri"; Sim.ScoutJobs, GameSession.Scouting). TALİMATLI ARAMA: haftalık ücret ScoutSearchWeekFee [ülke ya da lig, kıta, bütün dünya] (€;
        /// görev başında WeekFee × hafta ödenir, iş yarıda bırakılınca başlamamış haftaların ücreti geri gelir); süre seçenekleri ScoutSearchWeeks (hafta). Scout her haftanın sonunda ölçütlere
        /// uyan, henüz tam bilinmeyen oyunculardan ortalama ScoutSearchPerWeek × (0,5 + q) × bölge bilgisi oyuncu bulur (q = scoutun Judging Ability ve Potential ortalaması / 20; kesirli kısım kura;
        /// aranan havuzla sınırlı). BÖLGE BİLGİSİ ScoutSearchKnow [kendi ülkesi, kendi kıtası, başka yer, bütün dünya] — uyruğuna göre; Adaptability (1–20) eksiğin ScoutSearchAdaptShare'ini
        /// kapatır. Bulunan oyuncu %ScoutSearchFullPct [q = 0, q = 1] olasılıkla TAM, değilse GOOD gelir. Scout şimdiki seviyeyi ve potansiyeli kendi gözüyle ölçer: Judging kurası (KnowScoutExactPct)
        /// yanlış çıkarsa 1–ScoutSearchJudgeDev OVR sapar (zayıf scout ölçüte uymayanı getirebilir). Yetenek ve potansiyel yıldız aralığıyla aranır (StarRating — mutlak yıldız).
        /// Rakip analizinin ayarı yoktur (rakip raporunu hazırlayan scout: kalitesi raporu değiştirmez).</summary>
        [DataMember(Order = 332)] public long[] ScoutSearchWeekFee = { 10_000, 15_000, 20_000 };
        [DataMember(Order = 332)] public int[] ScoutSearchWeeks = { 1, 2, 4, 8, 12 };
        [DataMember(Order = 332)] public double ScoutSearchPerWeek = 1.5, ScoutSearchAdaptShare = 0.5;
        [DataMember(Order = 332)] public double[] ScoutSearchKnow = { 1.0, 0.75, 0.5, 0.8 }, ScoutSearchFullPct = { 50, 90 };
        [DataMember(Order = 332)] public int ScoutSearchJudgeDev = 3;
        /// <summary>KOÇ İŞLERİ (karar; Sim.CoachJobs; tasarım §7.0 "Koç işleri"): bir işte TAM ETKİ için gereken tam zamanlı koç sayısı — [genel iş (Attacking, Defending, Possession, Technical,
        /// Tactical, Youth), Physical, Goalkeeping]. Tam zamanlı koç işin oyuncularının 1 / gereken kadarına yetişir; birden çok işe bakan koçun emeği işlerine eşit bölünür.</summary>
        [DataMember(Order = 333)] public int[] CoachJobNeed = { 2, 2, 1 };
        /// <summary>AĞ KALP ATIŞI (Net.NetHost / NetClient): host her NetPingSeconds saniyede Ping yollar; NetTimeoutSeconds boyunca hiç paket gelmeyen koltuk kopmuş sayılır (lobi herkese gider, nokta kırmızı) — istemci de host'tan
        /// bu süre paket görmezse kopmuş sayar (Reconnect penceresi). Yalnız TCP kapanışına güvenilmez: WiFi kopması / uyku / çökme "sessiz" kopmadır, dakikalarca bağlı görünürdü.
        /// NetTimeoutSeconds 20: kısa kesintide (birkaç saniyelik internet takılması) kimse düşürülmez — TCP eksik paketi kendisi yeniden yollar.
        /// NetTakeoverSeconds: 0 = kendiliğinden devralma yok (karar): maçtayken kopan menajer beklenir, yarıdaki maçını yapay zekâya yalnız host devreder (NetHost.TakeoverMissing). Sıfırdan büyükse maça gitmiş koltuk
        /// o kadar saniye kopuk kalınca host kendiliğinden devreder (GameSession.MatchTakeover). Başka hiçbir adımda koltuk adına komut üretilmez: beklenir.</summary>
        [DataMember(Order = 180)] public double NetPingSeconds = 2, NetTimeoutSeconds = 20, NetTakeoverSeconds = 0;
        /// <summary>HOST'A DEVİR SORUSU (UIShell.AskAiForMissing; Tasarım §10.5): sezon içinde (draft ve kurulum lobisi dışında) bir menajer NetAiAskSeconds sn kopuk kalınca host'ta pencere açılır —
        /// "X is not connected — let the AI run their club until they return?" (AI TAKES OVER · KEEP WAITING). KEEP WAITING denirse o kopuşta bir daha sorulmaz; menajer dönüp yeniden koparsa yine sorulur.
        /// Host maç ekranındayken sorulmaz (orada LET THE AI TAKE OVER düğmesi var), ekrandan çıkınca sorulur. 0: hiç sorulmaz.</summary>
        [DataMember(Order = 269)] public double NetAiAskSeconds = 180;
        /// <summary>LİSTE KONUŞMASI (GameSession.ListTalks; tasarım "Listeye konan mutlu oyuncu"): kulüpte mutlu A takımı oyuncusu (moral puanı ≥ ListTalkMinMorale — Good — ve oynama süresi mutluluğu en az
        /// Satisfied) hiçbir listede değilken transfer ya da kiralık listesine konunca ListTalkChancePct olasılıkla ([transfer listesi, kiralık listesi] %) ListTalkDelayDays gün sonra ([en az, en çok]) menajere
        /// gelir (yanıt zorunlu soru). Kiralık listesine yalnız ListTalkLoanMinAge yaş ve üstü itiraz eder (genç oyuncuda kiralık gelişim fırsatıdır). Menajer listede bırakırsa oyuncu ListUpsetChancePct
        /// olasılıkla küser: moral tavanı ListUpsetDrop puan ([en az, en çok]) düşer (moral en çok MoraleModel.Center − düşüş) ve ListUpsetWeeks haftada ([en az, en çok]; gün olarak çekilir) doğrusal
        /// olarak normale döner; oyuncu listede değilken sönme ListUpsetOffListSpeed kat hızlıdır (2 = kalan süre yarıya iner). Kuralar dünya seed'i + oyuncu + günden.</summary>
        [DataMember(Order = 270)] public int[] ListTalkChancePct = { 70, 50 }, ListTalkDelayDays = { 1, 2 }, ListUpsetDrop = { 16, 24 }, ListUpsetWeeks = { 8, 10 };
        [DataMember(Order = 270)] public int ListTalkMinMorale = 58, ListTalkLoanMinAge = 22, ListUpsetChancePct = 70;
        [DataMember(Order = 270)] public double ListUpsetOffListSpeed = 2.0;
        /// <summary>OYNAMA SÜRESİ KONUŞMASI (GameSession.PlayTalks; tasarım "Oynamayan mutsuz oyuncu"): oynama süresinden mutsuz (Unhappy) A takımı saha oyuncusu önce yıldızına bağlı süre bekler
        /// (PlayTalkStars / PlayTalkWaitWeeksMin / PlayTalkWaitWeeksMax — aşağıda), sonra oynamadığı her resmî maçtan sonra kurayla menajere gelir — olasılık PlayTalkChancePct[0] (%; bekleme bittikten
        /// sonraki ilk maç), çekilen her kurada PlayTalkChanceStepPct artar, en çok PlayTalkChancePct[1]; PlayTalkDelayDays gün sonra ([en az, en çok]) yanıt
        /// zorunlu soru. PROMISE: söz — sonraki PromiseMatches resmî maçın en az PromiseApps'inde oynamalı (MoraleMinMinutes ve üstü; sakat / cezalı olduğu maç pencereden düşmez); tutulursa moral
        /// PromiseKeptBoost puan artar, bozulursa oyuncu küser: moral tavanı PromiseBrokenDrop puan düşer. Söz verilmezse PlayUpsetChancePct olasılıkla küser: tavan PlayUpsetDrop puan düşer; değilse sabreder
        /// ve bekleme süresi yıldızından yeniden çekilir. Küskünlük zamanla sönmez: tavan yalnız oynadıkça yükselir ve PlayUpsetGames maç ([en az, en çok], kurayla) oynayınca kalkar. Kuralar maç + oyuncudan.</summary>
        [DataMember(Order = 271)] public double[] PlayTalkChancePct = { 5, 20 };
        [DataMember(Order = 271)] public double PlayTalkChanceStepPct = 2.5;
        [DataMember(Order = 271)] public int[] PlayTalkDelayDays = { 1, 2 }, PlayUpsetDrop = { 16, 24 }, PlayUpsetGames = { 4, 6 }, PromiseBrokenDrop = { 22, 30 }, PromiseKeptBoost = { 2, 5 };
        [DataMember(Order = 271)] public int PlayUpsetChancePct = 70, PromiseMatches = 8, PromiseApps = 4;
        /// <summary>OYNAMA SÜRESİ KONUŞMASININ BEKLEME SÜRESİ (karar: klası yüksek oyuncu daha çabuk huysuzlanır): oyuncu Unhappy olduğu maçtan sonra yıldızına bağlı süre bekler, kura ancak süre
        /// bitince başlar. PlayTalkStars: yıldız eşikleri (nitelik yıldızı — Player.BaseStars, form yıldızı sayılmaz); PlayTalkWaitWeeksMin / Max: dilimlerin bekleme haftası [en az] / [en çok] —
        /// ilk değer ilk eşiğin altı, sonrakiler sırayla eşiklerin dilimleri (eşik sayısı + 1 değer): 2½★ altı 12–16 · 2½★ 8–12 · 3★ 6–9 · 3½★ 5–7 · 4★ ve üstü 4–5 hafta. Süre gün olarak,
        /// aralıktan kurayla çekilir (takvim günü; sezon arası da sayılır).</summary>
        [DataMember(Order = 273)] public double[] PlayTalkStars = { 2.5, 3.0, 3.5, 4.0 };
        [DataMember(Order = 273)] public int[] PlayTalkWaitWeeksMin = { 12, 8, 6, 5, 4 }, PlayTalkWaitWeeksMax = { 16, 12, 9, 7, 5 };
        /// <summary>SCOUT RAPORU (karar; Sim.ScoutReport, GameSession.PostScoutReports): ScoutReportDays günde bir (pazartesi; 14 = iki haftada bir; 0 = kapalı) her insan kulübüne scout kadrosunun
        /// raporu gelir. Her scout raporda ScoutReportPerScout oyuncu getirir ([en az, en çok], scout başına kurayla; karar: 1 — raporda scout sayısı kadar oyuncu). Oyuncular scout listesinden bağımsız,
        /// dünyadaki bütün kulüplerden seçilir — nitelik yıldızı ScoutReportMinStars'ın (2★) altındaki oyuncu gelmez (karar) — ve nitelik yıldızının dilimlerine eşit dağıtılır (ScoutReportBands:
        /// dilim eşikleri — 3,0: 2–2½★ · 3★ ve üstü). Bilgi düzeyi: oyuncu %ScoutReportFullPct olasılıkla TAM
        /// (scout tahmini, INFO "scouted"), değilse GOOD gelir (karar: scoutlanan oyuncuların çoğu tam görünür; scoutun yıldızı düzeyi değiştirmez).</summary>
        [DataMember(Order = 274)] public int ScoutReportDays = 14;
        [DataMember(Order = 274)] public int[] ScoutReportPerScout = { 1, 1 };
        [DataMember(Order = 274)] public double[] ScoutReportBands = { 3.0 };
        [DataMember(Order = 274)] public double ScoutReportFullPct = 80;
        /// <summary>SCOUT RAPORUNUN ESKİMESİ (karar; Sim.ScoutAge — tasarım §5.4 "Raporun eskimesi"): raporun ömrü ScoutReportLife aydır ([en az, en çok] = 7–9; rapor başına kurayla, gün duyarlığında).
        /// Ömür dolunca oyuncunun bilgisi bir kademe iner (FULL → GOOD → FAIR → POOR; kamu derecesinin altına inmez) ve yeni bir ömür başlar. En az değer 0 ya da altı: raporlar eskimez.
        /// ScoutReportWarnMonths: bu kadar ayı geçen (kademesi henüz düşmemiş) raporun tarihinin yanında uyarı çıkar (Scouting › Scout Reports; 6 — en kısa ömürden bir ay önce).</summary>
        [DataMember(Order = 328)] public int[] ScoutReportLife = { 7, 9 };
        [DataMember(Order = 328)] public int ScoutReportWarnMonths = 6;
        /// <summary>MatchTacticTrade geçmiş ayar dosyaları için korunur. Şut olasılığına doğrudan eklenmez.
        /// MatchDirectProgress: pas seçiminde ilerleme ödülü [taban, pas uzunluğu düğmesiyle artış] — ödül = taban + artış × Direct; pas uzunluğu talimatı pasın NASIL ileri gittiğini (kısa / uzun) değiştirir,
        /// ileri gitme isteğini az oynatır (kısa oynayan takım da son üçlüğe iner).
        /// MatchTackleRash: müdahale talimatının kazanma bedeli — ikili mücadeleyi kazanma logiti − MatchTackleRash × (Tackle − 0,5) × 2: adamına giren (Get stuck in) daha sık dalar ama daha kolay
        /// geçilir, ayakta kalan (Stay on feet) seyrek dalar ama zamanında girer.</summary>
        [DataMember(Order = 275)] public double[] MatchTacticTrade = { -0.25, 0.55, -0.33, -0.40, -0.13, 0.30, -0.85, -0.20, -0.28, -0.20, 0.10 };
        [DataMember(Order = 275)] public double[] MatchDirectProgress = { 0.30, 0.26 };
        [DataMember(Order = 275)] public double MatchTackleRash = 0.32;
        /// <summary>YAPAY ZEKÂNIN SERBEST TALİMATLARI (karar; AiTactics.SeasonInstructions, Prepare): stilin çekirdek talimatları her kulüpte aynıdır, kalan her talimatı kulüp kendi seçer — puan = stilin alışılmış
        /// kademesi × AiInstrStyleLean + karakter payı (pres, savunma hattı, tempo, müdahale: cesur +AiInstrProfileLean, temkinli −) + kadro uyumu × AiInstrFit (kadronun göreli z-puanı başına kademe; z ±AiInstrZCap'e
        /// kırpılır) + sezon zarı × AiInstrSpread (kademe; zar ≈ standart normal, sezon boyunca sabit); kademe = puanın en yakın tam sayısı. BAĞLAM: maçın g puanı (kadro gücü farkı + ev / deplasman + karakter + tablo —
        /// mentalitenin ölçüsü) ≥ +AiInstrContextGap ise çekirdek olmayan pres, savunma hattı ve tempo bir kademe yukarı, ≤ −AiInstrContextGap ise bir kademe aşağı.</summary>
        [DataMember(Order = 276)] public double AiInstrStyleLean = 0.6, AiInstrFit = 0.35, AiInstrSpread = 0.35, AiInstrProfileLean = 0.3, AiInstrZCap = 2.0, AiInstrContextGap = 5;
        /// <summary>YAPAY ZEKÂNIN ANTRENMAN PLANI (karar; TrainingSchedule.PlanFor, GameSession.SessionsOf): plan fikstüre bakar. Maçtan sonraki AiTrainRestAfter gün AiTrainAfter çifti (sabah, öğleden sonra) çalışılır;
        /// vekil / otomatik oynatmadaki insan kulübünde AiTrainSeatAfter (aşinalık için bir Tactical). Maça kalan güne göre AiTrainPlan: çiftler sırayla maça 1 gün, 2 gün, … (dizinin kapsadığı günün ötesinde varsayılan hafta) — 1: Technical / Possession · 2: Attacking / Defending · 3: Technical / Defending ·
        /// 4: Match Practice / Attacking · 5: Rest / Physical; haftada tek maçta içerik varsayılan haftayla (nötr planla) aynıdır: Attacking 2, Defending 2, Possession 1, Technical 2, Physical 1, Match Practice 1.
        /// Seans kodları TrainingSession sırası: 0 Physical · 1 Attacking · 2 Defending · 3 Tactical · 4 Possession · 5 Rest · 6 Technical · 7 Match Practice.</summary>
        [DataMember(Order = 277)] public int AiTrainRestAfter = 1;
        [DataMember(Order = 277)] public int[] AiTrainAfter = { 5, 5 }, AiTrainSeatAfter = { 3, 5 }, AiTrainPlan = { 6, 4, 1, 2, 6, 2, 7, 1, 5, 0 };
        /// <summary>YAPAY ZEKÂNIN ANTRENMAN KALIPLARI (karar; Sim.AiTraining, TrainingSchedule.AiPatterns): yapay zekâ kulüpleri tek planla değil, kulübe ve rakibe göre seçilen kalıpla çalışır; insan menajer gibi
        /// slotlarının bir kısmını Tactical'a harcar (eskiden o slotlar Rest'ti). Her satır bir kalıp: "tür: ertesi-gün 5-gün 4-gün 3-gün 2-gün 1-gün" — tür normal / defensive / attacking; günler maçın ertesi günü,
        /// sonra maça 5, 4, 3, 2, 1 gün kala; her gün "sabah-öğleden sonra". Seans adları: Physical · Attacking · Defending · Tactical · Possession · Rest · Technical · MatchPractice (ilk üç harf yeter).
        /// Kalıptaki Tactical sayısı kulübün alışkanlığıyla eşleşir: AiTrainTacticalShare = haftada 1 · 2 · 3 Tactical seans yapan kulüplerin payı (%; kulübe sabit, kurayla).
        /// Haftanın türü sıradaki maçın kadro gücü farkından (Best11 puanı): rakip güçlüyse defansif hafta — deplasmanda fark ≥ AiTrainGapEasy, evde ≥ AiTrainGapHard; rakip zayıfsa hücum haftası —
        /// evde fark ≥ AiTrainGapEasy, deplasmanda ≥ AiTrainGapHard; tarafsız sahada ikisinin ortası. Temkinli menajer defansife AiTrainGapProfile puan daha kolay, hücuma o kadar zor geçer; cesur menajer tersi.
        /// Denge kuralı: tek yönlü haftanın ihmal ettiği alan (defansif haftada Attacking, hücum haftasında Defending) nötrün AiTrainNeglect (normalize) kadar altına indiyse o gün normal kalıpla çalışılır.
        /// Eşikler Premier League kulüplerinde haftaların yaklaşık dörtte biri defansif, dörtte biri hücum olacak biçimde ayarlıdır (kayıttan sayım: %21 defansif · %28 hücum · %50 normal; Championship'te güç farkları küçüktür, oran düşer). Maça 5 günden uzak günlerde varsayılan hafta (TrainDefaultWeek); geçerli kalıp yoksa eski tek plan
        /// (AiTrainAfter + AiTrainPlan). Vekil / otomatik oynatmadaki insan kulübü kalıp kullanmaz (AiTrainSeatAfter + AiTrainPlan).</summary>
        [DataMember(Order = 277)] public string[] AiTrainPatterns =
        {
            "normal: Rest-Tactical Physical-Attacking MatchPractice-Defending Technical-Tactical Attacking-Defending Technical-Possession",
            "normal: Rest-Rest Physical-Attacking MatchPractice-Defending Technical-Tactical Attacking-Defending Technical-Possession",
            "normal: Rest-Tactical Physical-Tactical MatchPractice-Attacking Defending-Technical Attacking-Defending Tactical-Possession",
            "normal: Rest-Tactical Physical-Attacking Physical-Defending Technical-Tactical Attacking-Defending Technical-Possession",
            "normal: Rest-Rest Physical-Possession MatchPractice-Technical Attacking-Defending Technical-Possession Tactical-Technical",
            "normal: Rest-Tactical Physical-Attacking MatchPractice-Defending Tactical-Technical Defending-Possession Tactical-Technical",
            "defensive: Rest-Tactical Physical-Defending MatchPractice-Defending Technical-Tactical Defending-Possession Technical-Possession",
            "defensive: Rest-Rest Physical-Defending MatchPractice-Attacking Defending-Technical Defending-Possession Tactical-Technical",
            "defensive: Rest-Tactical Physical-Defending MatchPractice-Tactical Defending-Technical Defending-Possession Tactical-Technical",
            "defensive: Rest-Rest Physical-Defending MatchPractice-Attacking Defending-Tactical Attacking-Defending Technical-Possession",
            "defensive: Rest-Tactical Physical-Defending Defending-Technical Defending-Tactical Defending-Possession Technical-Possession",
            "defensive: Rest-Tactical Physical-Defending MatchPractice-Attacking Defending-Tactical Defending-Technical Tactical-Possession",
            "attacking: Rest-Tactical Physical-Attacking MatchPractice-Attacking Technical-Tactical Attacking-Possession Technical-Possession",
            "attacking: Rest-Rest Physical-Attacking MatchPractice-Defending Attacking-Technical Attacking-Possession Tactical-Technical",
            "attacking: Rest-Tactical Physical-Attacking MatchPractice-Tactical Attacking-Technical Attacking-Possession Tactical-Technical",
            "attacking: Rest-Rest Physical-Attacking MatchPractice-Technical Attacking-Tactical Attacking-Possession Technical-Possession",
            "attacking: Rest-Tactical Physical-Attacking Attacking-Technical Attacking-Tactical Attacking-Possession Technical-Possession",
            "attacking: Rest-Tactical Physical-Attacking MatchPractice-Defending Attacking-Tactical Attacking-Technical Tactical-Possession",
        };
        [DataMember(Order = 277)] public double[] AiTrainTacticalShare = { 30, 45, 25 };
        [DataMember(Order = 277)] public double AiTrainGapEasy = 2, AiTrainGapHard = 4, AiTrainGapProfile = 0.5, AiTrainNeglect = 0.12;
        /// <summary>PAZAR TAKVİMİ (karar; Sim.SaleAi.MarketOpen / MarketStart): bir transfer penceresi kapandıktan sonra yapay zekâ kulüpleri insan kulüplerinin oyuncularına ilgi göstermez, teklif getirmez.
        /// Kış penceresi kapandıktan sonra her kulüp yaz hazırlığına kendi gününde başlar: TransferSummerStart aralığından (ay, gün – ay, gün: 1 Nisan – 31 Mayıs) kulüp ve sezon başına kurayla. Yaz penceresinden
        /// sonra kış hazırlığı açılıştan SaleApproachLeadDays gün önce başlar.</summary>
        [DataMember(Order = 278)] public int[] TransferSummerStart = { 4, 1, 5, 31 };
        /// <summary>SAKATLIĞIN KONDİSYONU (karar; Sim.Injuries.Apply / DayTick — tasarım §9 "Sakatlıklar"): sakatlanınca kondisyon ağırlığa göre aralıktan çekilen değere iner (çok hafif · hafif · orta · ağır —
        /// InjuryCondition*; çok hafif ve hafifte kondisyon yalnız düşer, yüksek değildir). InjuryHealthyRecovery (ağırlık sırasıyla 1 / 0): 1 olan sakatlıkta kondisyon tedavi boyunca SAĞLIKLI OYUNCU GİBİ toparlanır
        /// (Fitness.DailyRecovery — taban + açığın yüzdesi × kondisyon koçları × yaş; seans etkisi yok; tavan 100) — iğneyle oynayan ve iyileşen oyuncu düşük kondisyonla dönmez; 0 olanda günde +1, en çok
        /// Injuries.RecoveryConditionCap (75).</summary>
        [DataMember(Order = 279)] public int[] InjuryConditionMinor = { 70, 80 }, InjuryConditionLight = { 70, 80 }, InjuryConditionMedium = { 25, 35 }, InjuryConditionSerious = { 15, 25 };
        [DataMember(Order = 279)] public int[] InjuryHealthyRecovery = { 1, 1, 0, 0 };
        /// <summary>KAYIT KONUŞMASI (karar; GameSession.RegTalks — tasarım "Kayıt dışı kalan oyuncu"): menajer lig kayıt listesini gönderince (SUBMIT) listede olmayan, nitelik yıldızı (Player.BaseStars)
        /// RegTalkMinStars ve üstü, U21MaxAge yaşın üstünde, sakat olmayan, transfer / kiralık listesinde olmayan ve satışı anlaşılmamış A takımı oyuncusu RegTalkDelayDays gün sonra ([en az, en çok])
        /// menajere gelir (yanıt zorunlu soru). NEXT WINDOW: oyuncu sözü RegTalkAcceptPct olasılıkla kabul eder — sıradaki pencerenin kapanışında listede yoksa söz bozulur ve küser (moral tavanı
        /// RegPromiseBrokenDrop puan); kabul etmezse küser. NOT IN MY PLANS: RegTalkNoUpsetPct olasılıkla küser. Küskünlük: moral tavanı RegUpsetDrop puan düşer ([en az, en çok]) ve RegUpsetWeeks haftada
        /// ([en az, en çok]; gün olarak çekilir) doğrusal olarak normale döner. Kuralar dünya seed'i + oyuncu + günden.</summary>
        [DataMember(Order = 280)] public double RegTalkMinStars = 2.5;
        [DataMember(Order = 280)] public int[] RegTalkDelayDays = { 1, 2 }, RegUpsetDrop = { 16, 24 }, RegUpsetWeeks = { 8, 10 }, RegPromiseBrokenDrop = { 22, 30 };
        [DataMember(Order = 280)] public int RegTalkAcceptPct = 50, RegTalkNoUpsetPct = 80;
        /// <summary>SAKATLIKTAN DÖNÜŞ (karar; Sim.Injuries.DayTick, MatchSim.Build / InjuryCheck — tasarım §9 "Sakatlıklar"): sağlıklı oyuncu gibi toparlanan sakatlıkta (InjuryHealthyRecovery — çok hafif, hafif)
        /// kondisyon tedavi boyunca sakatlığın TAVANINI geçmez: InjuryReturnConditionMinor (çok hafif) / InjuryReturnConditionLight (hafif) aralığından sakatlık başına kura (sakatlığın tuzu, oyuncu ve
        /// başlangıç gününden; sınıf büyürse yeni sınıfın aralığından aynı kurayla). Oyuncu iyileşince Player.BackFromInjury işaretlenir; kulübünün SIRADAKİ maçında (hazırlık maçı dâhil; oynamasa da maçtan sonra
        /// işaret kalkar) sahaya çıkarsa enerji kaybı × InjuryReturnFatigue, maç sakatlığı riski × InjuryReturnRisk (oyuncu ve maç başına aralıktan kura — maç seed'inden, oyunun zar sırasını kaydırmaz) ve
        /// o maçta sakatlanırsa derecesi InjuryReturnSeverity (0 çok hafif · 1 hafif · 2 orta · 3 ağır).</summary>
        [DataMember(Order = 281)] public int[] InjuryReturnConditionMinor = { 82, 88 }, InjuryReturnConditionLight = { 76, 84 };
        [DataMember(Order = 281)] public double[] InjuryReturnFatigue = { 1.05, 1.10 }, InjuryReturnRisk = { 1.2, 1.3 };
        [DataMember(Order = 281)] public int InjuryReturnSeverity = 0;
        /// <summary>YAPAY ZEKÂ KADROLARI (karar; WorldGen.SquadFiller, GameSession.AiSquadsDaily — tasarım "Yapay zekâ kadroları"): maç oynayan yapay zekâ kulübünün (lig, Championship, Avrupa kupaları)
        /// A takımı AiSquadMin oyuncunun ya da kaleci sayısı AiSquadMinGk'nin altına düşünce ertesi gün yedek seviyesinde oyuncuyla tamamlanır; insanların bu kulüplerden aldığı oyuncunun (draft, sezon içi alım)
        /// yerine en benzer profilli oyuncu gelir. Oyuncular yalnız hiçbir yarışmada oynamayan kulüplerden, kadrosu AiSquadDonorKeep'ten kalabalık olanlardan alınır. AiSquadMin 0 ve AiSquadMinGk 0: taban yok
        /// (ikame sürer).</summary>
        [DataMember(Order = 282)] public int AiSquadMin = 25, AiSquadMinGk = 3, AiSquadDonorKeep = 16;
        /// <summary>Oyuncu veren kulübün A takımında en az bu kadar kaleci kalır (karar: kalecisiz takım olmaz — veren kulüpler arka plan liglerinde maç oynar; WorldGen.SquadFiller.Pool):
        /// A takımındaki kaleci sayısı bundan çok değilse o kulübün A takımı kalecisi ikame ya da takviye olarak alınmaz. 0: sınır yok.</summary>
        [DataMember(Order = 282)] public int AiSquadDonorKeepGk = 2;
        /// <summary>YUMRUKLANAN / ÇELİNEN ŞUT (karar; MatchSim.ShotLanded, TryLoosePickup, Shoot — maç motoru belgesi "Kurtarış"): kalecinin önüne yumrukladığı top açılı seker — sahaya doğru eksenden
        /// MatchParryAngle derece (aralık; kale ortasının o yanına), MatchParrySpeed m/sn (aralık). Kaleci MatchParryDown sn (aralık) yerdedir: sektirdiği topu alamaz; bu sürede vurulan açık oyun şutunda gol olasılığı
        /// en az MatchParryDownFinish (aralık, kurayla) × yakınlık payı (kaleye MatchParryDownDist[0] m ve yakından tam, [1] m ve öteden yok). MatchParryDown 0 / 0: kaleci yerde sayılmaz.</summary>
        [DataMember(Order = 283)] public double[] MatchParryAngle = { 25, 75 }, MatchParrySpeed = { 7, 11 }, MatchParryDown = { 1.0, 1.5 }, MatchParryDownFinish = { 0.50, 0.70 }, MatchParryDownDist = { 8, 18 };
        /// <summary>YAPAY ZEKÂ KULÜPLERİNİN BİTEN SÖZLEŞMELERİ (karar; GameSession.AiContractsExpire — tasarım §2.9): 30 Haziran'da sözleşmesi biten oyuncunun sözleşmesi, kulübünün A takımında OVR sırasıyla
        /// ilk AiRenewKeepTop içindeyse ya da yaşı AiRenewMaxAge'in altındaysa AiRenewYears yıl ([en az, en çok]; oyuncu başına kura) uzar; ötekiler — yaşı AiRenewMaxAge ve üstü, ilk AiRenewKeepTop
        /// dışında — serbest kalır. AiRenewKeepTop 0 ve AiRenewMaxAge 0: sözleşmesi biten herkes serbest; AiRenewMaxAge 99: kimse serbest kalmaz.</summary>
        [DataMember(Order = 284)] public int AiRenewKeepTop = 18, AiRenewMaxAge = 30;
        /// <summary>EMEKLİLİK (karar; Sim.Retirement; tasarım §2.9). Oyuncu RetireDrawAge yaşına girdiği sezonun başında (1 Temmuz, yaşlar arttıktan sonra; dünya kurulurken o yaşta ve üstündeki
        /// herkes) son sezonunun yaşını çeker (Player.RetireAge): saha oyuncusu RetireAgeOutfield, kaleci RetireAgeGk [en az, en çok], eşit olasılıkla. Yaşı buna varınca sezon başında bırakacağını
        /// açıklar (Player.Retiring) ve sezon sonunda (30 Haziran) bırakır; o güne kadar herkese — scout gerekmeden — "Thinking of retiring in N years" görünür. Kulüpsüz oyuncu da yalnız bu yaşla bırakır.</summary>
        [DataMember(Order = 293)] public int RetireDrawAge = 34;
        [DataMember(Order = 293)] public int[] RetireAgeOutfield = { 35, 38 }, RetireAgeGk = { 37, 40 };
        /// <summary>YILLIK GENÇ GİRİŞİ (karar; tasarım §8; World.Academy, GameSession.YouthIntake, WorldGen.YouthAcademy.Intake). U18 listesinin oyuncusu U18IntakeAge yaşına girdiği yılın
        /// 1 Temmuz'unda kulübünün U21 kadrosuna girer (19: 2008 doğumlu 2027'de; daha yaşlılar ilk geçişte). İnsan kulüplerine her yıl U18ClassSize toplamı kadar genç eşit dağıtılır
        /// (1 · 2 · 2 · 3 = 8; sınıflar U21 dağıtımındaki potansiyel sınıfları — U21ClassPaStar); sınıfın CA aralığı o yıl Premier League'in yapay zekâ kulüplerine giren aynı sınıftaki
        /// gençlerin OVR ortancası ± U18ClassOvrSpread'dir (o sınıfta genç yoksa aralık yok). Yuvanın mevkisi yumuşak ölçüdür: ana mevkisi yuvaya uyan gencin cezası 0, alternatif mevkisi
        /// uyanın U21AltPosPenalty, başka mevkidekinin U18OffPosPenalty (uzaklık birimi: 1 OVR puanı = 1 milyon € = 1).</summary>
        [DataMember(Order = 294)] public int U18IntakeAge = 19, U18ClassOvrSpread = 3;
        [DataMember(Order = 294)] public int[] U18ClassSize = { 1, 2, 2, 3 };
        [DataMember(Order = 294)] public double U18OffPosPenalty = 6;
        /// <summary>ÜRETİLMİŞ GENÇLER (karar; tasarım §8 "Üretilmiş gençler"; WorldGen.YouthGen). U18 listesi bittikten sonra her yılın kuşağı kalıplardan üretilir. GenPotShiftMax: potansiyelin
        /// kalıptan en çok sapması, OVR ölçeğinde puan (8 = 1★). Potansiyeller kuşağın içinde yer değiştirir: gençler bu genişlikte oynatılmış ölçüye göre sıralanır (iki zarın toplamı gibi —
        /// çoğu genç kalıbına yakın, uçlar seyrek), kuşağın potansiyelleri o sıraya verilir — dağılım kalıbınkiyle aynı kalır. GenAttrNoise: her niteliğin kalıptan en çok sapması, iç ölçekte
        /// puan (5 puan = FM ölçeğinde 1). GenNameMinPool: bir uyruğun ad ve soyad havuzu bundan küçükse ad kulübün ülkesinden, o da küçükse bütün dünyadan seçilir.</summary>
        [DataMember(Order = 295)] public int GenPotShiftMax = 8, GenAttrNoise = 3, GenNameMinPool = 20;
        /// <summary>YAPAY ZEKÂ KULÜPLERİNİN PAZARI (karar; Sim.AiClubs, GameSession.AiClubs — tasarım §9 "Yapay zekâ kulüplerinin pazarı"). AiMarketOn: modül açık mı (kapalıyken yapay zekâ kulüpleri
        /// kendi aralarında alıp satmaz, serbest oyuncu almaz; sanal bütçe yine kurulur). AiMarketFirstSummer: kuruluş sezonunda — takvimde yaz penceresi yokken — yapay zekâ pazarı draft kapanışından
        /// 1 Eylül'e kadar açıktır. BÜTÇE: her sezon başında A takımının piyasa değerleri toplamının AiBudgetPct yüzdesi (kulüp + sezon başına kura) + önceki sezondan kalanın AiBudgetCarryPct yüzdesi;
        /// satış gelirinin SaleToTransferBudgetPct'si eklenir, alımın bonservisi düşer. ALIM HAKKI: pazar dönemi başına kurayla — yazın AiBuysSummer, kışın AiBuysWinter ([en az, en çok]); insan kulübüne
        /// oyuncu satan kulüp bir hak daha kazanır. Kulüp her gün kalan hak ÷ dönemin kalan günü olasılıkla pazara çıkar. MEVKİ: kadro şablonunun (SquadFiller) her sınıfı için ağırlık =
        /// AiNeedBase + (ilk 11 ortalaması − sınıfın ilk tercihlerinin ortalaması, eksi değilse) + eksik oyuncu sayısı × AiNeedDepth — sınıf DOLUYSA yalnız ortadaki terim (ilk tercihleri ilk 11
        /// ortalamasından zayıf olmayan dolu sınıf kuraya girmez; AiClubs.SlotNeed); sınıf bu ağırlıklarla kurayla seçilir. ADAY: ana mevkisi o sınıftan, OVR'ı her durumda en az kulübün yedek
        /// seviyesinde, sınıf doluysa ayrıca şablon sayısındaki son oyuncudan en az AiBuyMinGain yüksek ve kulübün ilk 11 ortalamasını en çok AiBuyFitHigh aşan, yaşı en çok AiBuyMaxAge.
        /// Sıra: OVR + (potansiyel − OVR) × gelişimin yaş çarpanı (Development.AgeFactor) × AiBuyPotentialWeight − (yaş − AiBuyAgeFrom, eksi değilse) × AiBuyAgePenalty ± AiBuyNoise (kura);
        /// en iyi AiBuyTries adaya sırayla gidilir. HARCAMA: o alımda harcanabilir tutar = kullanılabilir bütçenin AiBuySpendPct yüzdesi (alım başına kura); bonservis ayrıca oyuncunun değerinin
        /// SaleCeilingListed / SaleCeilingUnlisted yüzdesini aşmaz. Satan kulüp Sim.TransferAi'nin satış kararını verir (yer, ret olasılığı, güç farkı; fiyat = değer × TransferAsk* × TransferAskFloor);
        /// ilk 11 oyuncusunu (vazgeçilmez / ilk 11) yalnız ilk 11 ortalaması kendisininkinden en az AiBuyStarterGap yüksek kulübe verir; bu sezon gelen oyuncusunu satmaz. SATIŞ HAKKI: kulüp pazar dönemi
        /// başına en çok AiSellsSummer / AiSellsWinter oyuncu satar (kulüp + dönem başına kura; insan kulübüne satış sayılmaz).
        /// AiSquadMax: A takımı bu sayıya varan kulüp alım yapmaz; dönem başında fazlalarını (en zayıf saha oyuncuları) transfer listesine koyar. Alımla kadrosu bu sayıya varan kulüp, gelen oyuncunun mevki sınıfı şablonun hedef sayısını aştıysa,
        /// o sınıfın en zayıf oyuncusunu listeye koyar (listedeki oyuncu "fazla" sayılır: ucuza gider); dönem kapanınca liste boşalır. AiContractYears: yeni sözleşmenin süresi (yıl; kura).
        /// AiSnatchWarnDays: oyuncuyla bir insan menajerin teklifi ya da görüşmesi sürüyorsa oyuncunun karar günü bu kadar gün sonradır (kura; imzalı anlaşma varsa onun soru günü), menajere haber gider.</summary>
        [DataMember(Order = 296)] public bool AiMarketOn = true, AiMarketFirstSummer = true;
        [DataMember(Order = 296)] public double[] AiBudgetPct = { 10, 20 }, AiBuySpendPct = { 40, 100 };
        [DataMember(Order = 296)] public double AiBudgetCarryPct = 50, AiBuyMinGain = 1, AiBuyFitHigh = 3, AiBuyStarterGap = 2, AiNeedBase = 1, AiNeedDepth = 2, AiBuyPotentialWeight = 0.3, AiBuyAgePenalty = 1, AiBuyNoise = 3;
        [DataMember(Order = 296)] public int[] AiBuysSummer = { 2, 3 }, AiBuysWinter = { 0, 2 }, AiSellsSummer = { 2, 4 }, AiSellsWinter = { 0, 2 }, AiContractYears = { 2, 5 }, AiSnatchWarnDays = { 7, 10 };
        [DataMember(Order = 296)] public int AiBuyAgeFrom = 29, AiBuyMaxAge = 33, AiBuyTries = 12, AiSquadMax = 30;
        /// <summary>YAPAY ZEKÂ KULÜPLERİ ARASINDA KİRALIK (karar; Sim.AiClubs.FindLoan, GameSession.AiLoansDaily — tasarım §9 "Yapay zekâ kulüpleri arasında kiralık"). AiLoanOn: açık mı.
        /// KİRALAYAN: ligi oynanan yapay zekâ kulübü (AiClubs.Borrows) pazar dönemi başına kurayla AiLoansSummer / AiLoansWinter ([en az, en çok]) oyuncu kiralar; her gün kalan hak ÷ dönemin kalan günü
        /// olasılıkla dener; aynı anda en çok LoanMaxIn kiralık oyuncusu olur, A takımı AiSquadMax'a vardıysa kiralamaz. VEREN: ilk 11 ortalaması kiralayanınkinden en az LoanLowerGap yüksek yapay zekâ kulübü
        /// (havuz kulübü değil); aynı anda en çok AiLoanMaxOut oyuncusu kiralıkta olur; A takımından verdiği oyuncu kadrosunu tabanın (AiSquadMin / AiSquadMinGk; tabanı olmayan kulüpte AiSquadDonorKeep /
        /// AiSquadDonorKeepGk) altına düşürmez. OYUNCU: U21 kadrosundaki genç (U21MaxAge ve altı) ya da A takımında rotasyonun dışında kalan oyuncu (OVR sırasıyla TransferRotationRank. sıradan sonra;
        /// rotasyondaki genç de verilmez); kulübüne son TransferNewDays günde gelmiş, futbolu bırakacak, yaşı AiBuyMaxAge'i aşan ve bir insan menajerin peşinde olduğu oyuncu verilmez. MEVKİ: alımdaki ihtiyaç
        /// kurası (AiNeedBase / AiNeedDepth); oyuncunun OVR'ı o sınıfta kiralayanın ilk tercihlerinin en zayıfından en az AiBuyMinGain yüksek (oynayacak), ilk 11 ortalamasını en çok AiBuyFitHigh aşar.
        /// SIRA: OVR + (potansiyel − OVR) × gelişimin yaş çarpanı (Development.AgeFactor) × AiLoanPotentialWeight ± AiBuyNoise (kura) — puanı en yüksek aday kiralanır. ŞARTLAR: sezon sonuna kadar; uyum (OVR − ilk 11 ortalaması) ≥ LoanStarterFit ise
        /// Regular Starter, değilse Squad Player sözü; para akmaz. Söz üst üste LoanMissedMonths ay tutulmazsa veren kulüp LoanRecallPct olasılıkla geri çağırır (kiralığın olağan kuralı).</summary>
        [DataMember(Order = 309)] public bool AiLoanOn = true;
        [DataMember(Order = 309)] public int[] AiLoansSummer = { 0, 2 }, AiLoansWinter = { 0, 1 };
        [DataMember(Order = 309)] public int AiLoanMaxOut = 4;
        [DataMember(Order = 309)] public double AiLoanPotentialWeight = 1.0;
        /// <summary>YAPAY ZEKÂ KULÜPLERİ ARASINDA TAKAS (karar; Sim.AiClubs.FindDeal → ExchangePick — tasarım §9 "Yapay zekâ kulüplerinin pazarı", Takas satırı): kulüp başka yapay zekâ kulübünden
        /// oyuncu alırken bonservis o alımda harcanabilir tutarı aşıyorsa her zaman, aşmıyorsa AiExchangePct olasılıkla (%; alım başına kura) kendi oyuncusunu takasa koyar; 0: takas yok.
        /// Aday ve değer biçme insan takasının ayarlarıyladır: değer aralığı SaleExchangeShare, satıcının biçtiği değer ExchangeCreditPct, alıcıya maliyeti ExchangeOwnCostPct.</summary>
        [DataMember(Order = 310)] public double AiExchangePct = 20;
        /// <summary>GELİŞİMİN YAŞ ÇARPANI (karar: kademeli; Sim.Development.AgeFactor — tasarım §9.4). Gelişim yaşı (kalecide DevGkAgeShift yıl geç) DevGrowFullAge ve altında yıllık gelişim payı tamdır;
        /// sonraki her yaşta DevGrowTaper'ın sıradaki çarpanıyla çarpılır (DevGrowFullAge + 1 → [0], + 2 → [1], …); dizi bitince çarpan 0'dır — potansiyele doğru gelişim biter.
        /// Yapay zekâ kulübünün alım ve kiralık puanında potansiyel farkı da bu çarpanla sayılır (gelişemeyecek oyuncunun potansiyeli puan getirmez).
        /// DevMentalMinAge: zihinsel artışın başladığı gelişim yaşı (DevMentalMaxAge'e kadar sürer).
        /// PaCertainAge: bu gelişim yaşından itibaren ekranda potansiyel = mevcut yetenek (PA = CA, aralık yok; Player.PaCertain) — oyuncu arka planda yaş çarpanıyla gelişmeyi sürdürür,
        /// yıldızı yükselirse potansiyeli de onunla yükselir.</summary>
        [DataMember(Order = 311)] public int DevGrowFullAge = 23, DevMentalMinAge = 27, PaCertainAge = 27;
        [DataMember(Order = 311)] public double[] DevGrowTaper = { 0.85, 0.70, 0.55, 0.40, 0.25, 0.10 };
        /// <summary>SCOUT LİSTESİNİN ÜNLÜLERDEN SONRAKİ BÜYÜKLÜĞÜ (karar; World.DraftGenerator — tasarım §7.2): draft'ın bilinen oyuncuları bant A'nın tamamı (ünlüler; FULL) + herkese aynı
        /// DraftListOthers oyuncudur — tek ortak Player Database (B / C / D karışımı DraftMix; dereceleri FULL / GOOD / FAIR / POOR — KnowPublicPct / KnowGoodPct / KnowFairPct / kalan). Listede olmayan herkes NONE'dır.</summary>
        [DataMember(Order = 312)] public int DraftListOthers = 150;
        /// <summary>NİTELİK SAÇILMASI (karar; Knowledge.Lean / Below — tasarım §5.2): tam tanınmayan oyuncuda gerçek değerin aralıktaki yeri oyuncunun gizli eğiliminden gelir (0 = aralıkların alt ucu,
        /// 1 = üst ucu; oyuncu başına tek sayı). Her nitelik o eğilimden en çok ± bu kadar sapar (0–1 ölçeğinde; 0 = bütün nitelikler aynı oranda). Büyüdükçe nitelikler bağımsızlaşır ve gerçek CA
        /// aralığın ortasına yığılır; küçüldükçe bir oyuncunun bütün gerçek değerleri aralıklarının aynı yerinde durur.</summary>
        [DataMember(Order = 313)] public double KnowAttrScatter = 0.25;
        /// <summary>CA ARALIĞININ TAVANI (yıldız; karar — Knowledge.CaCap / CapRange / CaCapped; tasarım §5.2): CA yıldız aralığı gösterilen nitelik aralıklarının uçlarından çıkar, ama bilgi
        /// kademesine göre en çok bu kadar geniş olur — sırayla GOOD, FAIR, POOR, NONE. Tavana takılan oyuncuda ekranda nitelik aralıklarından çıkan aralığın içinden tavan genişliğinde bir dilim
        /// görünür (yeri oyuncunun eğiliminden; gerçek CA'yı içerir; kademe ilerledikçe öncekinin içinde daralır). Gerekçe: NONE oyuncuda niteliklerin çoğu 4 basamak geniştir ve "hepsi alt uçta" ile
        /// "hepsi üst uçta" arası 2–2,5★ eder — sarı yıldızlar çoğu oyuncuda 1★'a iniyordu. Yarım yıldızın katı olmalı; 0 = o kademede tavan yok.</summary>
        [DataMember(Order = 314)] public double[] KnowCaMaxWidth = { 0.5, 1.0, 1.5, 1.5 };
        /// <summary>NİTELİK SINIFININ GENİŞLİĞİ (Knowledge.ClassFracOf / ClassWidth; tasarım §5.2): sınıf 1…6'nın genişliği, seviyenin azami nitelik genişliğinin (KnowAttrWidthLv1 / Lv5; draft'ta 4) payı
        /// olarak, en yakın tam basamağa (sınıf 2 ve üstü en az 1): draft seviyesinde 0 / 1 / 3 / 4 / 5 / 6 basamak. Sınıf 1 kesin, 2 dar, 3 orta, 4 geniş; 5 ve 6 yalnız NONE oyuncudadır.</summary>
        [DataMember(Order = 315)] public double[] KnowAttrClassFrac = { 0, 0.3, 0.65, 1.0, 1.25, 1.5 };
        /// <summary>NONE'DA NİTELİK SINIFLARI (karar — Knowledge.AttrClassOf; tasarım §5.2): scoutlanmamış oyuncu POOR'dan bir tık belirsizdir. Niteliklerinin sınıf 2, 3, 4, 5, 6 payları (%):
        /// %10 dar · %15 orta · %50 geniş (4 basamak) · %15 beş basamak · %10 altı basamak — POOR'da son üçü 4 basamaktır (%75). Kura POOR'la aynıdır (nitelik + oyuncu + seed): POOR'da "en belirsiz"
        /// çıkan nitelikler NONE'da 5 ve 6'ya açılır; scout ilk bakınca 4'e iner. Bir nitelik NONE'da POOR'daki sınıfından dar olamaz (paylar öyle seçilse de).</summary>
        [DataMember(Order = 315)] public double[] KnowAttrSpreadNone = { 10, 15, 50, 15, 10 };
        /// <summary>NONE'DA ÇİZGİLİ NİTELİK SAYISI (karar — Knowledge.BlankCut / AttrHidden; tasarım §5.2): scoutlanmamış oyuncunun bazı nitelikleri ekranda "-" görünür (hiç fikir yok). Oyuncu başına sayı
        /// 0 ile bir üst sınır arasında kurayla, üst sınır da Min ile Max arasında kurayla seçilir: kura(0 … kura(4 … 8)). Çizgili nitelikler oyuncunun gösterilen nitelikleri arasından rastgeledir
        /// (oyuncu + seed; herkese aynı). CA yıldız aralığı bu nitelikleri gizlice POOR aralığıyla hesaplar (sarı yıldızlar alt ucundan, beyazlar üst ucundan). İkisi de 0 → çizgi yok.</summary>
        [DataMember(Order = 316)] public int KnowNoneBlankMin = 4, KnowNoneBlankMax = 8;
        /// <summary>ÖDÜL PARASI (karar; Finans §4.7; Sim.Finance.PrizeItems / PrizeLeague, GameSession.PrizeMoneyDaily). Gerçek dağıtımın oyundaki karşılığı: lig sırası payı gerçek
        /// Premier League'deki orana göre (şampiyonun toplam geliri sonuncununkinin ≈ 1,65 katı), kupa ve Avrupa ödülleri gerçek tutarların yarısı. PrizeLeaguePerPlace: sezon sonu günü lig
        /// sırasına göre pay başına tutar — sonuncu 1 pay, şampiyon kulüp sayısı kadar pay. PrizeChampionsLeague / PrizeEuropaLeague: [lig evresinde galibiyet, beraberlik, play-off'a kalma,
        /// son 16, çeyrek final, yarı final, final, kupa] — tura kalan kulübe o tur kurulduğunda, galibiyet ve beraberlik maçın ertesi günü. PrizeFaCup: turu kazanana [3. tur, 4. tur, 5. tur,
        /// çeyrek, yarı, final]; PrizeFaCupLosers: [yarı finalde elenen, finalist]. PrizeLeagueCup (Carabao Cup — gerçek 2025/26 tutarları, yarıya bölünmez): turu kazanana [1. tur, 2. tur, 3. tur,
        /// 4. tur, çeyrek, yarı (iki ayağın toplamı), final]; PrizeLeagueCupLosers: [finalist] (yarı finalde elenene para yok). Community Shield'ın ödülü yoktur. Katılım ücreti yoktur (maç başı yayın geliri karşılar — IncomeTvPerMatch). Para kasaya girer; ligin bütün
        /// kulüpleri alır.</summary>
        [DataMember(Order = 297)] public long PrizeLeaguePerPlace = 1_600_000;
        [DataMember(Order = 297)] public long[] PrizeChampionsLeague = { 1_050_000, 350_000, 500_000, 5_500_000, 6_250_000, 7_500_000, 9_250_000, 3_250_000 };
        [DataMember(Order = 297)] public long[] PrizeEuropaLeague = { 225_000, 75_000, 150_000, 875_000, 1_250_000, 2_250_000, 3_500_000, 3_000_000 };
        [DataMember(Order = 297)] public long[] PrizeFaCup = { 70_000, 75_000, 140_000, 280_000, 620_000, 1_240_000 }, PrizeFaCupLosers = { 310_000, 620_000 };
        [DataMember(Order = 297)] public long[] PrizeLeagueCup = { 5_850, 8_190, 11_700, 17_550, 29_250, 29_250, 117_000 }, PrizeLeagueCupLosers = { 58_500 };
        /// <summary>TEKNİK EKİP SÖZLEŞMESİNİN YENİLENMESİ (karar; tasarım §7.0; Sim.StaffPool.Expiring / RenewWage, StaffCommand Renew, GameSession.HumanStaffContractsExpire). İnsan kulübünün
        /// personeli sözleşmesinin son sezonunda yenilenir: yeni maaş = maaş × (1 + StaffRenewRaisePct %; kişi + sözleşme başına kura), adıma yuvarlı; yeni sözleşme bu sezonun bitişinden
        /// StaffContractYears sezon sonrasına. Yenilenmeyen kişi 30 Haziran'da havuza döner.</summary>
        [DataMember(Order = 298)] public double[] StaffRenewRaisePct = { 5, 15 };

        /// <summary>OYUNCUNUN SEÇİMİ (Sim.ClubAppeal.ChoiceScore, GameSession.PlayerChoice; tasarım §9 "Oyuncunun seçimi"): birden çok kulüple anlaşan oyuncu karar günü puanı en yüksek kulübü seçer —
        /// puan = −fark (ClubAppeal.Gap: kulübün çekiciliği ve oyuncunun durumu) + maaş puanı + kura. JoinChoiceWage: sözleşme paketinin piyasa maaşını aştığı her %10 için puan (altındaysa eksi;
        /// yapay zekâ kulübü piyasa maaşını verir — 0 puan). JoinChoiceNoise: kuranın genişliği (± puan; oyuncu + kulüp + sezon başına).
        /// AiRivalPct: insan menajer yapay zekâ kulübüyle bonserviste anlaşınca (serbest oyuncuda görüşme açılınca) bir yapay zekâ kulübünün yarışa girme olasılığı (%; oyuncu + pazar dönemi başına
        /// tek kura; 0 = kapalı) — talip Sim.AiClubs.FindRival ile bulunur.</summary>
        [DataMember(Order = 299)] public double JoinChoiceWage = 2.25, JoinChoiceNoise = 10, AiRivalPct = 35;

        /// <summary>Açıklama etiketi (UIShell — öğelerin tooltip yazısı): imleç öğenin üstünde bu kadar saniye durunca etiket açılır (arayüz; oyunun hesabına girmez).</summary>
        [DataMember(Order = 300)] public double HoverTipDelay = 0.4;

        /// <summary>OYUNCU HAVUZU (karar; tasarım §2.1): PoolAllClubs açıkken ligi oynanmayan kulüplerin KALİTELİ oyuncuları da dünyaya yüklenir — kurulumdaki lig seçimi maçları oynanacak
        /// ligleri belirler; kapsamın (seçilen ve zorunlu ligler, kupa kulüpleri, Avrupa kura havuzu) dışındaki kulüpten yalnız havuz süzgecini geçen oyuncular gelir (Club.PoolQuality: OVR'ı
        /// PoolMinOvr ve üstü ya da yaşı PoolYouthAge ve altı olup potansiyeli PoolYouthPotential ve üstü). Böyle kulüp HAVUZ KULÜBÜDÜR (Club.PoolOnly): kadrosu oyunda eksiktir, maç oynamaz,
        /// hiçbir yarışmaya girmez, kuruluş draft'ına girmez, satar ama almaz; oyuncuları sezon içinde aranır, scout edilir ve transfer edilir. Gücü verideki tam kadrosundan saklanır
        /// (Club.PoolBest11). Süzgeci geçen oyuncusu olmayan kulüp yüklenmez. Kapalıyken yalnız kapsamdaki kulüpler yüklenir.
        /// TRANSFER HABERİ (GameSession.AiTransferNewsDaily): AiTransferNews açıkken yapay zekâ kulüplerinin o günkü transferlerinden HABER DEĞERİ olanlar oturan menajerlerin gelen kutusuna tek
        /// mesajda düşer — BÜYÜK LİGLERİN BÜYÜK KULÜPLERİNİN ALIMLARI (karar): alan kulüp Premier League'in en itibarlı NewsPremierClubs kulübünden ya da NewsBigLeagues liglerinden birinin en
        /// itibarlı NewsBigClubs kulübünden biri (itibar sırası — ClubAppeal.RepOvr) ve bonservis NewsMinFee (€) ve üstü; satışlar, bedelsiz ve küçük alımlar haber olmaz. Bonservisi
        /// NewsAnyClubFee (€) ve üstü olan transfer kulübe bakılmadan haberdir (0 = bu kural kapalı). Öteki transferler yalnız
        /// Transfers › Transfer News sekmesinde görünür.</summary>
        [DataMember(Order = 301)] public bool PoolAllClubs = true, AiTransferNews = true;
        [DataMember(Order = 301)] public string[] NewsBigLeagues = { "Spain - La Liga", "Germany - Bundesliga", "Italy - Serie A", "France - Ligue 1" };
        [DataMember(Order = 301)] public int NewsBigClubs = 3;
        [DataMember(Order = 334)] public int NewsPremierClubs = 6;
        [DataMember(Order = 334)] public long NewsMinFee = 10_000_000;
        [DataMember(Order = 335)] public long NewsAnyClubFee = 30_000_000;
        /// <summary>Ligi oynanmayan, tam kadroyla yüklü kulübün (kupa kulübü, Avrupa kura havuzu) serbest oyuncu araması (Sim.AiClubs.FindDeal freeOnly): OVR alt sınırı bu kadar puan gevşer —
        /// ayrılanın yerine önce serbest oyuncu gelsin, kulüpler birbirinden zincirleme oyuncu çekmesin. Havuz kulübü (Club.PoolOnly) oyuncu almaz.</summary>
        [DataMember(Order = 301)] public double AiPoolFreeSlack = 4;
        /// <summary>KULÜP VERİSİ (karar; tasarım §3.3 "Kulüp dosyası"; Data.ClubCsvLoader — FM27_Kulupler.dat): kulübün FM27'deki itibarı (Club.Reputation) ve stad kapasitesi.
        /// İTİBAR: ClubRepFm → ClubRepOvr parçalı doğrusal tablosu FM itibarını EŞDEĞER BEST XI GÜCÜNE (OVR ölçeği) çevirir (Sim.ClubAppeal.RepOvr; uçların dışında uç değer). Tablo oyun dosyasındaki
        /// kulüplerin itibar dağılımını Best XI dağılımına kantil kantil eşler: itibar sırası kadro gücü dağılımına oturur, puanların genel düzeyi aynı kalır. Kullanıldığı yerler: oyuncunun kulüp
        /// seçimindeki itibar payı (ClubAppeal.Reputation), seyircide kulübün ligindeki sırası (Attendance.Reputation) ve transfer haberinin büyük kulüpleri (NewsPremierClubs, NewsBigClubs).
        /// İtibarı olmayan kulüpte (insan kulübü; dosyada olmayan kulüp) kadronun Best XI'i kullanılır.
        /// STAD: gerçek stad tablosunda (Data.StadiumData) olmayan yapay zekâ kulübünün kapasitesi FM27'nin kapasitesidir; StadiumFmMin'in altındaki değer sayılmaz (verideki açık hatalar).
        /// Kapasitesi hiç olmayan kulübe kadro değerinden üretilir (StadiumData.Generate): StadiumGenBase × (kadro değeri €M)^StadiumGenExp × StadiumGenSpread [alt, üst] arasında kulübe özgü kura,
        /// 100'ün katına yuvarlanır, StadiumGenRange [en az, en çok] içinde. Taban ve üs kapasitesi bilinen kulüplerin log-log uyumudur.</summary>
        [DataMember(Order = 302)] public double[] ClubRepFm = { 1, 1000, 2000, 3000, 3500, 4000, 4500, 5000, 5500, 6000, 6500, 7000, 7500, 8000, 8500, 9000, 9150 };
        [DataMember(Order = 302)] public double[] ClubRepOvr = { 45.3, 46.0, 54.0, 56.5, 59.4, 62.1, 64.2, 66.4, 68.5, 70.6, 72.8, 75.1, 77.4, 78.6, 81.8, 84.5, 84.6 };
        [DataMember(Order = 302)] public int StadiumFmMin = 1000;
        [DataMember(Order = 302)] public double StadiumGenBase = 3500, StadiumGenExp = 0.435;
        [DataMember(Order = 302)] public double[] StadiumGenSpread = { 0.70, 1.40 };
        [DataMember(Order = 302)] public int[] StadiumGenRange = { 1000, 80000 };
        /// <summary>HAVUZ SÜZGECİ (karar; tasarım §2.1 "Oyuncu havuzu"; Club.PoolQuality): ligi oynanmayan kulübün oyuncusu OVR'ı PoolMinOvr ve üstüyse ya da genç yetenekse (yaşı PoolYouthAge
        /// ve altı, potansiyeli PoolYouthPotential ve üstü) oyuna girer. Yıllık genç girişinde havuz kulübüne giren gence de aynı süzgeç uygulanır.</summary>
        [DataMember(Order = 303)] public int PoolMinOvr = 75, PoolYouthAge = 21, PoolYouthPotential = 80;
        /// <summary>SERBEST OYUNCULAR (karar): oyun dosyasındaki kulüpsüz oyunculardan (FM27'nin serbest oyuncuları; dosyaya OVR ≥ 65 olanlar yazılır — GameDataTool) dünyaya yalnız OVR'ı bu değer ve
        /// üstünde olanlar yüklenir (PlayerCsvLoader). Oyuna kulüpsüz başlarlar: draft'ta listeye alınabilir, sezonda bonservissiz imzalanabilirler; yapay zekâ kulüpleri de alır.</summary>
        [DataMember(Order = 304)] public int FreeAgentMinOvr = 70;
        /// <summary>Scout raporuna giren oyuncunun en düşük nitelik yıldızı (Player.BaseStars; karar: 2★ — 1½★ ve altı raporlanmaz). Bkz. ScoutReportDays.</summary>
        [DataMember(Order = 305)] public double ScoutReportMinStars = 2.0;
        [DataMember(Order = 284)] public int[] AiRenewYears = { 1, 3 };
        /// <summary>ÖN SÖZLEŞME (karar; GameSession.PreContractOpen — tasarım §9 "Ön sözleşme"): yapay zekâ kulübünün, sözleşmesi bu yaz biten ve kulübünün uzatmayacağı oyuncusuyla (AiRenew* kuralı)
        /// sözleşmenin son PreContractMonths ayında kulübe teklif yapmadan, bedelsiz anlaşılır; oyuncu sıradaki sezonun ilk günü katılır. 0: ön sözleşme yok.</summary>
        [DataMember(Order = 285)] public int PreContractMonths = 6;
        /// <summary>OYUNCU GELİŞİMİ VE YAŞLANMA (karar; Sim.Development — tasarım §9 "Gelişim ve yaşlanma"). Her ayın 1'inde bütün oyunculara yıllık değişimin 1/12'si uygulanır.
        /// Gelişim: OVR'si potansiyelinin altındaki oyuncu yılda kalan farkın DevGrowRate payını kapatır ([en az, en çok]; oyuncu ve sezon başına kura) × gelişimin yaş çarpanı (DevGrowFullAge / DevGrowTaper — aşağıda)
        /// × Professionalism 0,8–1,2 × antrenör (StaffEffects.DevelopmentFactor — her kulüpte kendi teknik ekibinden) × oynama payı çarpanı DevPlayFactor ([hiç oynamayan, DevPlayFullShare ve üstü oynayan]; pay =
        /// oyuncunun resmî maç dakikası / (kulübünün oynadığı resmî maç × 90); kulübü DevPlayMinMatches'ten az maç oynadıysa çarpan 1, kulüpsüz oyuncuda alt uç).
        /// Gerileme: DevDeclineAge'in üç yaş basamağında ([a1, a2, a3]) fizik nitelikler yılda DevDeclinePhysical, teknik nitelikler DevDeclineTechnical iç puan (1–99) düşer
        /// (diziler basamak başına [en az, en çok]: altı sayı). Zihinsel artış: gelişim yaşı DevMentalMinAge ile DevMentalMaxAge arasındaki oyuncuda zihinsel nitelikler yılda DevMentalGain iç puan artar.
        /// Kalecide bütün yaş eşikleri DevGkAgeShift yıl geç işler.
        /// DevPlayYoungFloor: U21 yaşındaki oyuncuda (yaş ≤ U21MaxAge) oynama payı çarpanının alt ucu — U21'de bekleyen genç bu hızla gelişir, A takımında ya da kiralıkta oynadıkça DevPlayFactor'ın üst ucuna çıkar.
        /// DevOtherShare: mevkinin anahtarı olmayan niteliklerin gelişim payı — her biri, o ay bir anahtar niteliğin beklenen kazancının bu kadarını kazanır ([en az, en çok]; oyuncu ve ay başına kura).
        /// Dalgalanma: her niteliğin kalıcı değerinin üstünde geçici sapma — oyuncu ve nitelik başına DevWaveMonths ay ([en az, en çok]) süren dönemler; dönemde DevWaveChance olasılıkla
        /// sapma vardır (yarı yarıya aşağı / yukarı, 1 … DevWaveAmp iç puan), yoksa nitelik kalıcı değerindedir. DevWaveAmp 0: dalgalanma yok.
        /// DevHistoryMonths: gelişim kaydının (Player.DevLog) ve oyuncu sayfasındaki DEVELOPMENT grafiğinin tuttuğu ay sayısı.</summary>
        [DataMember(Order = 286)] public int DevPlayMinMatches = 5, DevMentalMaxAge = 32, DevGkAgeShift = 3;
        [DataMember(Order = 286)] public double DevPlayFullShare = 0.6;
        [DataMember(Order = 286)] public double[] DevGrowRate = { 0.15, 0.25 }, DevPlayFactor = { 0.7, 1.2 }, DevMentalGain = { 0.2, 0.5 };
        [DataMember(Order = 286)] public int[] DevDeclineAge = { 30, 33, 35 };
        [DataMember(Order = 286)] public double[] DevDeclinePhysical = { 0.3, 0.8, 1.0, 2.0, 2.5, 3.5 }, DevDeclineTechnical = { 0, 0, 0.3, 0.8, 0.8, 1.5 };
        [DataMember(Order = 287)] public int DevWaveAmp = 2, DevHistoryMonths = 36;
        [DataMember(Order = 287)] public double DevWaveChance = 0.25;
        [DataMember(Order = 287)] public int[] DevWaveMonths = { 4, 9 };
        [DataMember(Order = 288)] public double[] DevOtherShare = { 0.75, 0.95 };
        [DataMember(Order = 289)] public double DevPlayYoungFloor = 1.0;
        /// <summary>FORM YILDIZI (Sim.FormStars; karar): uzun süre seviyesinin üstünde / altında oynayan oyuncunun CA yıldızı yarım yıldız yükselir / düşer; nitelikler değişmez, maça çarpan olarak girer
        /// ((OVR ± FormStarOvr) / OVR — yarım yıldız = FormStarOvr OVR, StarRating basamağı). Ölçü: son FormStarMatches puanlı resmî maçın ortalaması (en çok Player.RecentCap = 10; en az
        /// FormStarMinMatches maç) − beklenen puan. Beklenen puan = FormExpectByStar (yıldız basamağına göre: 1★, 1½★ … 5★ — basamağın OVR eşiğinde, StarRating.Thresholds; eşikler arasında
        /// OVR'la doğrusal, uçlarda son dilimin eğimiyle sürer) + FormExpectGroup[mevki grubu: kaleci, defans, orta saha, forvet] — ölçüm (bir sezonun mart ayı, 1.516 oyuncu): 1½★ 6,70 · 2½★ 6,76 ·
        /// 3½★ 6,85 · 4½★ 7,05 (5★ 7,16: son dilimin eğimiyle); forvet +0,05, defans −0,03. Sapma ≥ +FormStarEnter → yıldız yükselir, ≤ −FormStarEnter → düşer (0,20: her yönde oyuncuların ≈ %8'i); kademedeki oyuncu sapması
        /// ±FormStarExit'in içine dönünce olağana iner. FormStarIdleDays gündür puanlı resmî maçı olmayanın yıldızı olağana döner, sayımı sıfırlanır.</summary>
        [DataMember(Order = 272)] public int FormStarMatches = 10, FormStarMinMatches = 8, FormStarOvr = 4, FormStarIdleDays = 42;
        [DataMember(Order = 272)] public double FormStarEnter = 0.20, FormStarExit = 0.08;
        [DataMember(Order = 272)] public double[] FormExpectByStar = { 6.70, 6.70, 6.72, 6.76, 6.80, 6.85, 6.94, 7.05, 7.16 }, FormExpectGroup = { -0.02, -0.03, 0.0, 0.05 };
        /// <summary>TOP HIZI ÇARPANI (Sim.Matches.MatchSim.BallK; karar: oyuncu hızları yerinde, top yavaş görünüyordu → 1,25): topun her hareketi bu kat hızlı — pas, ara pas, orta, uzaklaştırma, taç, şut uçuşları
        /// (uçuş süresi / k; alıcının önüne verilen pay da) ve serbest top (sekme, sapma, kaleci çeldi: hız × k, yerde / havada yavaşlama ve yer çekimi × k² — yol aynı, süre / k). Motorun "top oraya ne zaman varır"
        /// tahminleri (kesme adayları, pas yolu açıklığı, havadan pas riski) da aynı katla; yerden pasın hat tahminleri pas okuma payıyla (MatchBallRead) eski süresine döner. 1 = eski hız.</summary>
        [DataMember(Order = 181)] public double MatchBallSpeed = 1.25;
        /// <summary>PAS OKUMA PAYI (Sim.Matches.MatchSim.ReadK): top MatchBallSpeed kat hızlı gider, savunmacının hızı aynı kalır — pasın önüne geçmek için süresi 1 / k'ya iner (ölçü: gövdeye çarpan pas maçta 91 → 80,
        /// bire bir pozisyon +%30, gol +%17). Pay: topun savunmacıya varışına kadar geçen sürenin (k − 1) × MatchBallRead katı kadar daha koşmuş sayılır (yalnız koştuğu yöne). 1 = hızlanan topun aldığı süre tam geri
        /// verilir, 0 = pay yok. Yalnız yerden pasta. Pasçının "bu hat açık mı" tahmini de aynı payı sayar.</summary>
        [DataMember(Order = 184)] public double MatchBallRead = 1.0;
        /// <summary>PAS KESME OLASILIKLARI (Sim.Matches.MatchSim.FlightResolve; yerden pas ve inişe geçmiş havadan top). Topun geçtiği çizgiye uzaklığa göre: gövdesine çarpar (1,2 m içinde) MatchInterceptBody;
        /// uzanarak keser (1,6 m içinde) MatchInterceptNear × q; son uzanış (2,4 m içinde) MatchInterceptFar × q — q savunma niteliğinden (10 → 0,50 · 14 → 0,63 · 18 → 0,74). Uzanan savunmacı pas başına bir kez dener.
        /// Karar: top 1,25 kat hızlanınca hücum lehine bozulan dengeyi savunma pas keserek geri alır (0,90 / 0,75 / 0,30'du) — bitiriciliğe yalnız ufak bir ayar kalır (MatchFinishBias).</summary>
        [DataMember(Order = 185)] public double MatchInterceptBody = 0.95, MatchInterceptNear = 1.00, MatchInterceptFar = 0.75;
        /// <summary>VEKİL YÖNETİM (AI koltuğu; GameSession.SeatAi, Sim.Lineup.Caretaker): gelmeyen menajerin kulübünü host yapay zekâya emanet edince vekil maç kadrosunda kondisyonu bunun altındaki
        /// oyuncuyu dinlendirir (yerine o yerin en iyi dinç oyuncusu) — yapay zekâ menajerlerin yoğun fikstür eşiğiyle aynı. 0 = dinlendirme yok (yalnız oynayamayanlar değişir).</summary>
        [DataMember(Order = 186)] public int CaretakerRestCondition = 78;
        /// <summary>SCOUT GİDERİ (Sim.Finance.ScoutMonthlyCost; karar): maaşın dışında her scoutun ayda yol, otel ve yemek masrafı — Scouting kalemine ay sonunda yazılır, kasadan düşer. Scout ve ay başına
        /// Min…Max arasında rastgele (seed + kulüp + scout + aydan; €100'e yuvarlı) — ortalama €10K. Maçtaki ve görevdeki scout ayrımı yok: kadrodaki her scout ödenir.</summary>
        [DataMember(Order = 187)] public long ScoutExpenseMonthlyMin = 8_000, ScoutExpenseMonthlyMax = 12_000;
        /// <summary>YAŞ YÜKÜ (Sim.Fitness.Age*; karar: veteran yıldızların yıldızına ve piyasa değerine dokunulmaz — yaşın bedeli kondisyon ve sakatlıktır, "ucuz ama bakımı zor"). Yük yılı = yaş − AgeLoadFrom
        /// (kalecide AgeLoadFromGk; negatifse 0). Yıl başına: maç sonrası günlük kondisyon kazanımı −AgeRecoveryPct % (en az × AgeRecoveryMin), maçta enerji kaybı +AgeFatiguePct %, maç ve antrenman sakatlığı
        /// riski +AgeInjuryPct %, sakatlığın iyileşme hızı −AgeHealPct % (en az × AgeHealMin). 30 yaş ve altı (kaleci 34) etkilenmez. Bütün kulüplerde (yapay zekâ dâhil).</summary>
        [DataMember(Order = 182)] public int AgeLoadFrom = 30, AgeLoadFromGk = 34;
        [DataMember(Order = 183)] public double AgeRecoveryPct = 6, AgeRecoveryMin = 0.5, AgeFatiguePct = 3, AgeInjuryPct = 8, AgeHealPct = 4, AgeHealMin = 0.6;
        /// <summary>ANTRENMANIN MAÇA ETKİSİ — alan seviyesi tavanda (normalize +1) çarpanın yüzdesi (Sim.TeamTraining, MatchSim.ApplyTraining; Tasarım §11.8). Bütün hafta tek alana verilince ilk maçta ≈ +0,57 —
        /// Attacking'de bitiricilik ≈ +%14 (karar: ≈ %15).</summary>
        [DataMember(Order = 121)] public double TrainAttackPct = 25, TrainDefendPct = 22, TrainPossessionPct = 25, TrainPassErrPct = 37.5, TrainRushedPct = 47, TrainTechnicalPct = 9.4, TrainControlErrPct = 14, TrainPhysicalEnergyPct = 19;
        [DataMember(Order = 122)] public int TrainMatchPracticeSharpness = 2, TrainMatchPracticeSharpnessCap = 80;
        [DataMember(Order = 123)] public double TrainingInjuryPerMille = 0.45;
        /// <summary>Şut seçimi tabanı (xG): ceza sahasında baskısız oyuncu bunun altındaki pozisyondan vurmaz, topu çevirir (baskıda ×0,7, içeri kırmada ×0,35, altıpasta ×0,3; kafa ×0,6). Uzaktan şutun (18 m+) eşiği ayrı:
        /// MatchLongShotXgMin. 0,17 (ve uzaktan 0,035): çalımın sınırı (MatchDribbleBias / Chain) şutu %14 azaltınca şut hacmi bu iki eşikle yerine konur — çalımla açılan pozisyonun yerini ceza sahasında biraz daha erken vuruş ve
        /// uzaktan şut alır (maç başına şut ölçümde ~20,5; eşik 0,22 / 0,038 iken 18,4).</summary>
        [DataMember(Order = 124)] public double MatchShotXgMin = 0.17;
        /// <summary>Baskı altındaki (rakip 2 m'de) pasın sapma çarpanı ve aceleci pas olasılığı çarpanı (1,15 / 1,4 denendi: pres mirror'ını değiştirmedi — kalabalık, pas hatasından değil).</summary>
        [DataMember(Order = 125)] public double MatchPressedPassErr = 1.25, MatchPressedRushed = 1.6;
        /// <summary>Bitiricilik logit kayması (penaltı dışındaki her şutta; penaltının dönüşü kendi xG'sinden): maç başı gol ortalamasının genel ayarı (duran top süreleriyle — MatchDead* — birlikte ayarlı: lig ölçüsünde maç başı 2,7 gol; çalımın sınırı ve şut eşikleriyle birlikte −0,16 → −0,12). −0,12: ceza sahası dışından şut (MatchLongShotBias), serbest vuruş (MatchFreeKickXg), bire bir
        /// (MatchOneOnOneXg) ve kalecinin yanda kaldığı (MatchKeeperCaught*) goller toplamı büyütmesin diye bütün şutlardan alınan pay.</summary>
        [DataMember(Order = 126)] public double MatchFinishBias = -0.07;
        /// <summary>Geçiş savunması. Karşı pres penceresinde (top kaybından sonra 2 + 4 CounterPress sn) rakip yarı sahasındaki pres tetiğine ek: MatchCpTrigger × (CounterPress − 0,5) × 2 m; ikinci presçinin menziline ek (15 m'ye): MatchCpPress2 × (CounterPress − 0,5) × 2 m (CounterPress ≥ 0,6 ise ikinci presçi her preste gelir); karşı pres markajı: pencerede topun MatchCpMarkRange m içindeki rakip çıkış adresleri alınır (0: kapalı); karşı pres müdahalesi: pencerede topu yeni alana hemen dalınır, fırsat × (1 + MatchCpTackle × karşı pres payı).
        /// Geçiş gecikmesi (ileri oyuncuların yerini koruması) karşı presli takımda yalnız topa MatchCpHoldRange m içindekiler için (0: herkes); toparlanma sprinti (1: rakip kontradayken topun gerisinde kalan ileri oyuncular koşarak döner).</summary>
        [DataMember(Order = 127)] public double MatchCpTrigger = 10, MatchCpPress2 = 10, MatchCpMarkRange = 0, MatchCpTackle = 0.7, MatchCpHoldRange = 25, MatchRecoverySprint = 1;
        /// <summary>Yapay zekâ stil seçimi: kadro uyumu puanları (z-puanı toplamı) softmax ile olasılığa çevrilirken bölen sıcaklık — 0,6: 1 puan önde olan stil ~%75, 0,5 puan ~%60; küçüldükçe en uygun stil kesinleşir, büyüdükçe seçim rastgeleleşir.</summary>
        [DataMember(Order = 128)] public double AiStyleTemperature = 0.6;
        /// <summary>Zaman geçirmenin bedeli: etkin zaman geçirme 0,5'in üstündeyken her duran topta vurucunun geciktirmeden sarı kart görme olasılığı (%, × (tw − 0,5) × 2; takım başına maçta en çok bir) — More often'da maç başına ≈ %40.</summary>
        [DataMember(Order = 129)] public double MatchDelayYellowPct = 1.5;
        /// <summary>Zaman geçirmenin gücü — etkin zaman geçirme tw 0,5'in üstündeyken, x = (tw − 0,5) × 2 (0 … 1; More often 1, öndeyken 75'ten sonra Standard 0,5):
        /// duran top beklemesi × (1 + MatchTimeWasteRestart × x) (taç, kale vuruşu, serbest vuruş, korner — vurucu oyalanır); kalecinin elindeki topu tutması + MatchTimeWasteKeeperSec × x sn;
        /// topu ayakta tutma (bekleme) seçeneğinin ağırlığı × (1 + MatchTimeWasteHold × x). Hakem bilerek geçirilen sürenin (duran top ve kaleci payı) %MatchTimeWasteAddedPct'ini o devrenin sonuna ekler
        /// (uzatma büyür: zaman geçirmenin kazancı bu kadar azalır). Ölçü: SuperLig.Console zaman.</summary>
        [DataMember(Order = 188)] public double MatchTimeWasteRestart = 3.0, MatchTimeWasteKeeperSec = 6.0, MatchTimeWasteHold = 1.0, MatchTimeWasteAddedPct = 35;
        /// <summary>Zaman geçirme ekranda (MatchPage): duran topun ve kalecinin elinde tutmanın zaman geçirmeyle uzayan kısmı (SimFrame.Waste) seçili hızın bu katıyla sarılır — süre motorda yanar (rakibe daha az dakika,
        /// uzatma), izleyen beklemez; saat hızlı akar. Duran topun gerçek süresi (MatchDead*) de böyle sarılır.
        /// KES — karar (MatchScene.CutAt; yalnız görüntü): motorda oyuncular bu sürede yer değiştirir (duran topta takım topun yeni yerine kayar, diziliş kurulur — tek maçta hızlı sarılan bölümde en çok yer
        /// değiştiren oyuncu taçta ortanca 13 m). Kareler hızlı oynatılınca herkes fırlıyor (görünen hız ortanca 32 m/sn), yumuşak geçişle ya da sabit tempoyla çizilince de duran toptan önce herkes birlikte
        /// hareketleniyordu. Hızlı sarma başladığı anda sahne VURUŞ ANINA geçer: oyuncular o andaki yerlerinde belirir ve vuruşa kadar kıpırdamaz; saat bu katla akar. Öncesindeki kurulum gerçek hareketiyle çizilir.</summary>
        [DataMember(Order = 243)] public double MatchWasteScreenSpeed = 8;
        /// <summary>Kale vuruşu (MatchSim): top noktaya konup vurucu kaleci başına geldikten sonra vuruştan önceki hazırlık (sn, motor saati; kura) — kaleci hemen vurmaz. Ekranda ÷ MatchPlayRate (3,7–4,9 → ≈ 3–4 sn).
        /// Zaman geçirmenin fazlası bundan sonra gelir (ekranda hızlı sarılır).</summary>
        [DataMember(Order = 244)] public double[] MatchGoalKickHold = { 3.7, 4.9 };
        /// <summary>KİRALIK (tasarım §9 "Kiralık"; Sim.LoanAi, GameSession.Loans.cs). Bütün yüzdeler kura aralığıdır.
        /// VEREN YAPAY ZEKÂ KULÜBÜ: "kiralık mı" kurasının ret olasılığı sınıfa göre — LoanRefuseStarter (ilk 11, yedeği var), LoanRefuseRotation, LoanRefuseReserve (kullanılmayan yedek), LoanRefuseYouth (genç);
        /// vazgeçilmez ve yeni transfer hiç verilmez. Teklif istenen paketi aştıkça ret olasılığı düşer: her LoanOverpayStep (0,25 = %25) fazlası için LoanOverpayDrop puan.
        /// İstenen aylık paket: ücret = piyasa değerinin LoanAskFeePct yüzdesi (ilk 11 ve rotasyonda LoanAskFeeKeyPct) + maaşın LoanAskWagePct yüzdesi; kabul edilen en düşük maaş payı LoanWageFloorPct.
        /// Gençte oynamadığı ayın paketi isteğin LoanUnusedMarkup katı. Pazarlık: taban açılışın LoanAskFloor oranı, her yeni teklifte LoanAskDrop % iniş, LoanMaxRounds. turda son teklif; değer isteğin
        /// LoanNearAccept oranına varınca kabul, LoanInsult oranının altında ret. Yanıt LoanReplyDays gün sonra. Genç oyuncuda en az Squad Player sözü, ilk 11 ve rotasyon oyuncusunda geri çağırma hakkı şarttır.</summary>
        [DataMember(Order = 245)] public double[] LoanRefuseStarter = { 95, 100 }, LoanRefuseRotation = { 60, 75 }, LoanRefuseReserve = { 10, 25 }, LoanRefuseYouth = { 10, 25 };
        [DataMember(Order = 245)] public double[] LoanAskFeePct = { 0.20, 0.45 }, LoanAskFeeKeyPct = { 0.60, 1.00 }, LoanAskWagePct = { 80, 100 }, LoanWageFloorPct = { 50, 70 }, LoanUnusedMarkup = { 1.2, 1.6 };
        [DataMember(Order = 245)] public double[] LoanAskFloor = { 0.65, 0.85 }, LoanAskDrop = { 6, 12 }, LoanNearAccept = { 0.93, 0.98 }, LoanInsult = { 0.25, 0.40 }, LoanOverpayDrop = { 10, 20 };
        [DataMember(Order = 245)] public int[] LoanMaxRounds = { 2, 4 }, LoanReplyDays = { 0, 2 };
        [DataMember(Order = 245)] public double LoanOverpayStep = 0.25;
        /// <summary>Geri çağırma hakkının fiyatı (Sim.LoanAi.RecallPremium): ilk 11 ve rotasyon oyuncusunda teklif hakkı vermiyorsa veren yapay zekâ kulübünün istediği aylık paket bu yüzde kadar büyür
        /// (alan kulüp + oyuncu başına sezonluk kura). Hak zorunlu değildir; karşı teklif alıcının seçimini korur.</summary>
        [DataMember(Order = 247)] public double[] LoanRecallPremium = { 20, 35 };
        /// <summary>ALAN YAPAY ZEKÂ KULÜBÜ (insan kulübünün oyuncusuna kiralık isteği): günlük ilgi olasılığı LoanApproachDailyPct[0] % genç (U21MaxAge yaş ve altı, ilk 11'de olmayan), [1] % normal oyuncu
        /// (A takımında ilk 11'in dışında) — pencere döneminde; yıl boyu deneyen oyuncularda dönem dışında × LoanApproachYearRoundK. Gençte [0] kulübün potansiyeli en yüksek gencinin olasılığıdır: gençler potansiyele göre sıralanır, her sıra olasılığı LoanTalentDecay ile çarpar (oyuncuya göre sezonluk kura).
        /// Kiralık listesindeki oyuncunun olasılığı, yaşına ve sırasına bakılmadan, en az [1] × LoanListedBoost. İsteyen kulüp: uyum (OVR − Best11) LoanFitLow … LoanFitHigh ve Best11'i benimkinden en az LoanLowerGap düşük.
        /// Teklif: aylık ücret değerin LoanOfferFeePct yüzdesi (LoanOfferNoFeePct olasılıkla açılışta önerilmez — pazarlık payı), maaşın LoanOfferWagePct yüzdesi; uyum ≥ LoanStarterFit ise Regular Starter sözü. Gizli tavan açılış paketinin LoanCeilingMult katı;
        /// karşı teklife açılış–tavan farkının LoanRaise yüzdesi kadar yükseltir, LoanRounds yükseltme hakkı.</summary>
        [DataMember(Order = 245)] public double[] LoanApproachDailyPct = { 2.0, 0.18 }, LoanOfferFeePct = { 0.10, 0.30 }, LoanOfferWagePct = { 50, 100 }, LoanCeilingMult = { 1.3, 1.9 }, LoanRaise = { 40, 70 }, LoanTalentDecay = { 0.70, 0.80 };
        [DataMember(Order = 245)] public int[] LoanRounds = { 1, 3 };
        [DataMember(Order = 245)] public double LoanApproachYearRoundK = 0.25, LoanFitLow = -3, LoanFitHigh = 8, LoanLowerGap = 2, LoanStarterFit = 2, LoanListedBoost = 4;
        /// <summary>KİRALIĞIN İŞLEYİŞİ: oynatma sözünün payı LoanPlayingShare (Important Player · Regular Starter · Squad Player · Impact Sub — kulübün o ayki resmî maçlarının oranı; ilk ikisinde ilk 11'de
        /// başladığı, son ikisinde oynadığı maçlar). Söz üst üste LoanMissedMonths ay tutulmazsa veren kulüp geri çağırabilir (yapay zekâ kulübü LoanRecallPct olasılıkla çağırır).
        /// Maçları oynanmayan kulüpte ayın "oynadı" olma olasılığı uyuma göre: LoanSimPlayHigh (uyum ≥ LoanStarterFit), LoanSimPlayMid (≥ 0), LoanSimPlayLow; o ay çıktığı maç LoanSimApps.
        /// İnsan kulübü aynı anda en çok LoanMaxIn oyuncu kiralar.</summary>
        [DataMember(Order = 245)] public double[] LoanPlayingShare = { 0.75, 0.60, 0.45, 0.25 }, LoanRecallPct = { 50, 80 }, LoanSimPlayLow = { 40, 65 }, LoanSimPlayMid = { 65, 85 }, LoanSimPlayHigh = { 82, 96 };
        [DataMember(Order = 245)] public int[] LoanSimApps = { 2, 5 };
        [DataMember(Order = 245)] public int LoanMissedMonths = 2, LoanMaxIn = 4;
        /// <summary>Maçın ilk dakikaları (karar): sakatlık ve kart (sarı, kırmızı, geciktirme kartı) o maçın eşiğinden önce çıkmaz — 2. dakikada sakatlanıp çıkan ya da kart gören olmasın. Eşik maç başına rastgeledir (maçın seed'inden; sakatlık ve kart için ayrı kura):
        /// sakatlık MatchInjuryFromMin … MatchInjuryFromMax, kart MatchCardFromMin … MatchCardFromMax dakika arası. 0 / 0: eşik yok.
        /// MatchEarlyBoost: eşikten sonraki sakatlık (temas ve kas) ve kart (sarı, kırmızı) olasılığının çarpanı — ilk dakikalarda çıkmayanların bir kısmını geri koyar, maç başı toplam az düşer.
        /// Geciktirme kartı ve sakatlığın ağırlaşması çarpılmaz; eşik yoksa çarpan uygulanmaz.</summary>
        [DataMember(Order = 189)] public double MatchInjuryFromMin = 10, MatchInjuryFromMax = 15, MatchCardFromMin = 7, MatchCardFromMax = 10, MatchEarlyBoost = 1.12;
        /// <summary>GOL OLMAYAN ŞUTUN SONU — uzaklığa göre (kale ortasına, m): önce "dışarı mı?" kurası, sonra önünde adam varsa blok, kalan kaleyi bulur (kurtarış). Dışarı gitme olasılığı yakından küçük, uzaktan büyük:
        /// MatchShotMissNear (≤ 5 m) · Close (9 m) · Box (14 m) · Edge (20 m) · Long (27 m+), arası doğrusal; vurucunun niteliği 12'den her puan için ∓ MatchShotMissSkill; kafa vuruşunda + MatchShotMissHeader.
        /// Karar: yakından (altıpas, ceza sahası içi) dışarı giden şut gerçek dışı duruyordu — isabetsiz şutların çoğu (≥ %60–70) ceza sahası dışından olmalı; toplamda şutların üçte biri isabetli.
        /// Blok (dışarı gitmeyen şutta): dibinde (2,5 m) ya da şut konisinde rakip varsa MatchShotBlockBase + koni başına MatchShotBlockPer + dibindeyse MatchShotBlockNear (en çok MatchShotBlockMax);
        /// kimse yoksa MatchShotBlockFree (araya giren bacak). Serbest vuruşta baraj: MatchFreeKickWall. Uzaktan şut (18 m+): MatchLongShotXg = 18–30 m arası şutun xG çarpanı (gole dönüşü; 1,3'tü);
        /// MatchLongShotXgMin = şut eşiği (xG; 20 m'den 30 m'ye ×1 → ×0,4 — 25–28 m'den de denenir); MatchLongShotUrge = uzaktan şut seçeneğinin faydasının çarpanı (hacmi).
        /// Ölçü (kalibrasyon aracı, 480 maç; önce → sonra): maç başı şut 30,8 → 26,4 · isabet %44 → %34 · blok %17 → %28 · isabetsizlerin 16,5 m+ payı %47 → %66–73 · altıpastan dışarı 0,06–0,19 → 0,01–0,03 / maç ·
        /// 11 m içinden dışarı 1,9–2,4 → 0,9–1,05 / maç · gol 2,86 → 2,80.</summary>
        [DataMember(Order = 192)] public double MatchShotMissNear = 0.03, MatchShotMissClose = 0.10, MatchShotMissBox = 0.30, MatchShotMissEdge = 0.66, MatchShotMissLong = 0.78, MatchShotMissSkill = 0.012, MatchShotMissHeader = 0.12;
        [DataMember(Order = 193)] public double MatchShotBlockFree = 0.20, MatchShotBlockBase = 0.55, MatchShotBlockPer = 0.15, MatchShotBlockNear = 0.20, MatchShotBlockMax = 0.85, MatchFreeKickWall = 0.28, MatchLongShotXg = 1.0, MatchLongShotXgMin = 0.035, MatchLongShotUrge = 1.0;
        /// <summary>Ceza sahası içindeki müdahalenin faul olasılığı çarpanı (dışarıda 0,30): penaltı sıklığı — maç başına ≈ 0,23 penaltı (karar: gerçek ligin biraz altı; Premier League 0,23–0,28; MatchFoulPct ile birlikte ayarlı).</summary>
        [DataMember(Order = 194)] public double MatchBoxFoulK = 0.034;
        /// <summary>MENAJER BAŞARI PUANLARI (Sim.ManagerRanking; Home › MANAGER RANKING) — insan menajerlerin sezon içi başarı sıralaması.
        /// SuccessLeague: Premier League'de o anki sıranın puanı (1. … 6.; sonrası 0); son SuccessRelegationSpots sıra (küme düşme hattı) SuccessRelegation.
        /// SuccessGapPerPoint: menajerler arası farkta bir lig puanının karşılığı (her menajer, ligde kendisinden az puanı olan her insan menajerle arasındaki puan farkı kadar alır).
        /// Kupa dizileri [şampiyon, ikinci, yarı final, çeyrek final]: ulaşılan en ileri turun puanı (toplanmaz; tura çıkıldığı an yazılır). Tek maçlık kupalar yalnız kazanana.
        /// SuccessLeagueCup: Carabao Cup; SuccessCommunityShield: Community Shield'ı kazanan. Conference League, Super Cup ve Club World Cup oyunda yok: puanları hazır durur, yarışma eklenince bağlanır.
        /// SuccessChartSeasons: MANAGER RANKING grafiğinin yatay ekseni kaç sezon gösterir (oyun daha uzun sürerse eksen uzar).</summary>
        [DataMember(Order = 195)] public int[] SuccessLeague = { 100, 60, 45, 30, 20, 10 };
        [DataMember(Order = 195)] public int SuccessRelegation = -100, SuccessRelegationSpots = 3, SuccessGapPerPoint = 1;
        [DataMember(Order = 195)] public int[] SuccessChampionsLeague = { 125, 90, 50, 25 }, SuccessEuropaLeague = { 80, 60, 30, 10 }, SuccessConferenceLeague = { 35, 20, 10, 0 };
        [DataMember(Order = 195)] public int[] SuccessFaCup = { 60, 30, 20, 10 }, SuccessLeagueCup = { 35, 20, 10, 0 };
        [DataMember(Order = 195)] public int SuccessSuperCup = 30, SuccessClubWorldCup = 20, SuccessCommunityShield = 30;
        [DataMember(Order = 195)] public int SuccessChartSeasons = 6;
        /// <summary>YAPAY ZEKÂ MENAJERİN MAÇ İÇİ KARARLARI (MatchSim.AiManage) — seçenekli ve kuralı: menajer her durumda tek doğruyu oynamaz, seçenekleri ağırlığına göre kurayla seçer (maçın yapay zekâ zarı:
        /// aynı seed aynı karar). AiJitterMinutes: karar eşiklerinin (mentalite, değişiklik, diziliş dakikaları) maçtan maça sapması (± dk).
        /// EKSİK KALINCA (kırmızı kart, değişiksiz sakatlık) — AiRedDefender / AiRedMidfield: savunma (kanat bek dâhil) / orta saha oyuncusu kaybında [değişiklik: hücumcu çıkar, o yerin yedeği girer ·
        /// kaydırma: sahadakilerle hat yeniden kurulur · dokunma] ağırlıkları. AiSacrificePick: vazgeçilecek hücumcu adayları arasında (iki forvetten biri · hücum ortası · kanat · fazla orta saha) sıraya göre
        /// ağırlık. AiRedPushUpPct: forvetsiz kalınca hücum hattından birinin forvete çıkma yüzdesi. AiRedChaseMinute / AiRedChaseKeep: geride bu dakikadan sonra "dokunma" ağırlığının çarpanı (hücumcu feda edilmez).
        /// KARAKTER — AiProfileActK / AiProfileHoldK: "dokunma" seçeneğinin çarpanı; hamle karaktere uyuyorsa (temkinli için savunma önlemi, cesur için hücum hamlesi) ActK, tersiyse HoldK.
        /// DİZİLİŞ HAMLESİ (maçta birer kez) — AiChaseShapeMinute / AiChaseShape: gerideyken [orta saha çıkar forvet girer · bir oyuncu öne çıkar (hücum ortası forvete, yoksa orta saha hücum ortasına) · savunmacı çıkar forvet girer · dokunma];
        /// AiProtectShapeMinute / AiProtectShape: öndeyken [hücumcu çıkar stoper girer · hücumcu çıkar ön libero girer · geri çekme (hücum ortası ön liberoya, yoksa kanatlar orta saha hattına) · dokunma].
        /// STİL (maçta bir kura) — AiStyleChasePct: geride Park the Bus → Counter Attack, Counter Attack → Wing Play; AiStyleProtectPct: bir farkla önde Gegenpress → Counter Attack.
        /// EKSİK KALINCA STİL — AiManDownStyle: on kişi kalan takımın stil kurası, ağırlıklar [Gegenpress, Control Possession, Wing Play, Counter Attack, Park the Bus] (geriye yaslanır: büyük olasılıkla
        /// Counter Attack / Park the Bus); otobüsün ağırlığı gerideyken × AiManDownBehindPtbK, öndeyken × AiManDownAheadPtbK.
        /// AiManUpPushPct: rakip eksik kalınca berabere / gerideyken mentaliteyi bir kademe yükseltme yüzdesi (cesur +20, temkinli −20).</summary>
        [DataMember(Order = 196)] public double AiJitterMinutes = 4;
        [DataMember(Order = 196)] public double[] AiRedDefender = { 60, 30, 10 }, AiRedMidfield = { 35, 40, 25 }, AiSacrificePick = { 60, 28, 12 };
        [DataMember(Order = 196)] public double AiRedPushUpPct = 80, AiRedChaseMinute = 70, AiRedChaseKeep = 3, AiProfileActK = 0.5, AiProfileHoldK = 1.6;
        [DataMember(Order = 196)] public double AiChaseShapeMinute = 72, AiProtectShapeMinute = 76;
        [DataMember(Order = 196)] public double[] AiChaseShape = { 40, 30, 10, 20 }, AiProtectShape = { 30, 22, 22, 26 };
        [DataMember(Order = 196)] public double AiStyleChasePct = 30, AiStyleProtectPct = 25, AiManUpPushPct = 65;
        [DataMember(Order = 197)] public double[] AiManDownStyle = { 2, 10, 3, 45, 40 };
        [DataMember(Order = 197)] public double AiManDownBehindPtbK = 0.5, AiManDownAheadPtbK = 1.5;
        /// <summary>YAPAY ZEKÂ KULÜPLERİNİN TAKTİK AŞİNALIĞI (Club.AiStyleFam; Sim.AiTactics) — yapay zekâ her stile tam aşina değildir. Kurulum kurayla: kulübün kendi stili AiStyleFamMain bandından
        /// [alt, üst], öteki stiller AiStyleFamOther bandından. Her hafta (pazartesi) bir stil çalışılır: kendi stili 100'ün altındaysa %AiStyleFamTrainOwnPct ile o, değilse öteki stillerden biri;
        /// çalışılan + AiStyleFamWeeklyGain (öteki stil bandın üstünü aşmaz), çalışılmayan öteki stiller − AiStyleFamWeeklyDecay (bandın altına inmez). Maçta oynanan stilin değeri taktiğin aşinalığıdır;
        /// maç içinde stil değişince geçilen stilin değeri geçerli olur — insan takımında da böyle (taktiğin o stildeki öğrenilmiş değeri): stil değişiminde yarılanma yoktur.</summary>
        [DataMember(Order = 198)] public double[] AiStyleFamMain = { 80, 100 }, AiStyleFamOther = { 50, 80 };
        [DataMember(Order = 198)] public double AiStyleFamWeeklyGain = 4, AiStyleFamWeeklyDecay = 1, AiStyleFamTrainOwnPct = 50;
        /// <summary>Haftalık stil aşinalığı kazancının tam (AiStyleFamWeeklyGain) sayıldığı Tactical seans sayısı: kazanç = AiStyleFamWeeklyGain × geçen haftanın Tactical seansı / AiStyleFamGainSessions
        /// (kulübün antrenman programından — Sim.AiTraining; 2 seans tam kazanç, 1 seans yarısı, 3 seans bir buçuk katı, seanssız hafta kazanç yok).</summary>
        [DataMember(Order = 198)] public double AiStyleFamGainSessions = 2;
        /// <summary>GÜNLÜK KONDİSYON TOPARLANMASI (Sim.Fitness.DailyRecovery; maç oynamayan sağlıklı oyuncu, bütün kulüpler): günlük kazanım = (taban + (100 − kondisyon) × yüzde %) × kondisyon koçları × yaş çarpanı
        /// (seansların etkisi ayrıca: TrainCond*). İkisi de ARALIKTIR [en az, en çok]: her oyuncu her gün tabanı ve yüzdeyi kendi kurasıyla çeker (dünya seed'i + oyuncu + gün). [2, 4] ve [14, 18] ile
        /// maçtan 58'le çıkan oyuncu ortalama 68 → 76 → 83 → 89 → 94 → 98 → 100: 90'ı beşinci gün geçer, yedi günde dolar (sabit 4 ve %20 ile 70 → 80 → 88 → 94 → 99 → 100 — dördüncü gün / beş-altı gün).
        /// Değerler büyüdükçe toparlanma hızlanır; aralık daraldıkça gün gün oynama azalır.</summary>
        [DataMember(Order = 199)] public double[] ConditionRecoverBase = { 2, 4 }, ConditionRecoverPct = { 14, 18 };
        /// <summary>MORAL (Sim.MoraleModel) — puanların hepsi ARALIKTIR [en az, en çok]: her oyuncu her kalem için kendi kurasını çeker (dünya seed'i + maç + oyuncu + kalem; her makinede aynı) —
        /// aynı galibiyet birine +3, ötekine +5 yazar. MoraleStart: sezon başı morali. Maç sonucu: MoraleWin / MoraleDraw / MoraleLoss; MoraleBigMargin ve üstü farkta ek MoraleBigWin / MoraleBigLoss.
        /// Lig sırası (lig maçından sonra): son MoraleTableBottomSpots sıra MoraleTableBottom, onların üstündeki MoraleTableLowSpots sıra MoraleTableLow, ilk MoraleTableTopSpots sıra MoraleTableTop.
        /// Üst üste MoraleLossStreakFrom ve daha çok resmî yenilgide her yenilgiye ek MoraleLossStreak. Kişisel (MoraleMinMinutes dakika ve üstü oynayan): maç puanı ≥ MoraleRatingHighFrom → MoraleRatingHigh,
        /// ≥ MoraleRatingGoodFrom → MoraleRatingGood, ≤ MoraleRatingLowTo → MoraleRatingLow; gol ya da asist MoraleGoalAssist; bağırış dengesi olumluysa + MoraleShout, olumsuzsa −.
        /// Oynamayan (MoraleBenchAgeFrom yaş ve üstü), üst üste MoraleBenchRunFrom maçtır kadro dışı → her maç MoraleBench. Hazırlık maçı: sonuca göre ± MoraleFriendly.
        /// Gevşeme: MoraleRelaxDays günde bir MoraleRelax puan merkeze (62) doğru. Eşikler (…From, …To, …Spots, …Days) koşuldur, tek değerlidir.
        /// MAÇA ETKİ (MatchSim.Build; oyuncu başına, maç başına kura — diziler kademe sırasıyla Very Poor, Poor, Okay, Good, Very Good, Superb): bütün etkin değerlerin çarpanı
        /// MoraleFactorMin … MoraleFactorMax, maç başı ruh hali MoraleMoodMin … MoraleMoodMax (ruh hali etkin değeri ± %2,5–5 × ruh hali oynatır; Maç Motoru §19).
        /// Kötü moral maça en çok bir kademe kötü yansır (karar): Very Poor −0,13 … −0,01 (Nervous eşiği −0,08: oyuncuların %42'si Nervous, kalanı Calm), Poor −0,10 … 0 (%20'si Nervous) — kimse Frustrated çıkmaz;
        /// kötü moralin asıl bedeli nitelik çarpanıdır (MoraleFactorMin / Max).</summary>
        /// <summary>Uzatma tabelası (MatchReport.AddedFirst / AddedSecond; maç ekranında skorun yanında kırmızı "+3"): 45. ve 90. dakikadan kaç dakika önce gösterilir — devre bitene kadar kalır.</summary>
        [DataMember(Order = 201)] public double MatchAddedBoardLead = 1;
        /// <summary>GOL SEVİNCİ (karar: kısa kalıyordu, 3 sn uzatıldı): MatchGoalCelebration — motor, top ağdayken sevinç süresini bu aralıktan çeker [en az, en çok] sn (eskiden 6–9), sonra herkes santraya yürür.
        /// Maç ekranı: MatchGoalHighlightTail — HIGHLIGHTS görünümünde gol haylaytı golden bu kadar sn sonra biter (sevinç görünür; eskiden 6); MatchGoalFlashSeconds — yorum kutusunun gol parlaması
        /// ("<Kulüp> Goaaal!!!") süresi (gerçek sn; eskiden 2,5), MatchGoalFlashStep — iki renk arasında geçiş aralığı (sn).</summary>
        [DataMember(Order = 202)] public double[] MatchGoalCelebration = { 9, 12 };
        [DataMember(Order = 202)] public double MatchGoalHighlightTail = 9, MatchGoalFlashSeconds = 5.5, MatchGoalFlashStep = 0.17;
        /// <summary>Galibiyet priminin yuvarlama adımı (MatchBonusCommand; yarım adım yukarı). Eskiden bonservis adımına (€100K, bankacı yuvarlaması) yuvarlanıyordu: €250K → €200K yazıyordu.</summary>
        [DataMember(Order = 203)] public long BonusStep = 10_000;
        /// <summary>Maç ekranının bilgi afişi (kırmızı kart · oyundan çıkan sakatlık · penaltı): sahanın ortasında olayın takımının renklerinde kaç saniye durur (gerçek sn; art arda gelenler sırayla).</summary>
        [DataMember(Order = 204)] public double MatchInfoBannerSeconds = 2.5;
        /// <summary>Penaltı kurulumu (MatchSim.BeginPenalty / PenaltyTick; maç saniyesi): MatchPenaltyHold — düdükten sonra herkesin olduğu yerde kaldığı süre (aralıktan kura); MatchPenaltyBallTime — topun noktaya taşınması;
        /// MatchPenaltyWalkPace / JogPace — yerine giden oyuncunun temposu (azami hızın payı: 4 m içinde yürüyüş, 20 m'den uzaktan hafif koşu, arası doğrusal); MatchPenaltySetupMax — dizilişin tamamlanması için en çok beklenen süre;
        /// MatchPenaltyRunUp — vurucunun gerildiği mesafe (m, aralıktan kura); MatchPenaltyPause — işarette bekleme (sn, aralıktan kura); MatchPenaltyRunPace — vuruş koşusunun temposu.
        /// MatchPenaltyHighlightLead — HIGHLIGHTS görünümünde penaltı haylaytı faulden kaç sn önce başlar (faul görünsün).</summary>
        [DataMember(Order = 205)] public double[] MatchPenaltyHold = { 1.0, 2.0 }, MatchPenaltyRunUp = { 3.5, 5.0 }, MatchPenaltyPause = { 1.0, 2.0 };
        [DataMember(Order = 205)] public double MatchPenaltyBallTime = 3.0, MatchPenaltyWalkPace = 0.26, MatchPenaltyJogPace = 0.50, MatchPenaltySetupMax = 14, MatchPenaltyRunPace = 0.70, MatchPenaltyHighlightLead = 3;
        /// <summary>Maç ekranının ×1 hızı: gerçek saniye başına maç saniyesi (oyuncular, top, saat ve tekrar birlikte; ×2 ve ×5 bunun katları). Yalnız gösterim: motoru ve sonucu değiştirmez.</summary>
        [DataMember(Order = 206)] public double MatchPlayRate = 1.224;
        /// <summary>TAKTİK AŞİNALIĞI (Sim.TacticFamiliarity — kulüp başına; diziliş / stil / mentalite seçenekleri): FamStart — yeni oyunda her seçeneğin başlangıç değeri ve tabanı (aralıktan kura);
        /// FamWeights — birleşik puanın ağırlıkları (diziliş, stil, mentalite); FamSessionGain — bir Tactical seansının kazancı (seansın dizilişine, stiline ve mentalitesine ayrı ayrı; × antrenör); FamMatchGain — bir maçın alan başına
        /// kazancı (oynanan seçeneklere süreyle paylaşılır); FamDecayPerDay — o gün çalışılmayan ve oynanmayan seçeneğin günlük düşmesi; FamUnknownFormation — hazır dizilişlerin dışındaki şeklin
        /// birleşik puandaki diziliş değeri; FamLog — familiarity log dosyası (geçici ölçüm günlüğü: her değişimde üç alanın bütün değerleri).</summary>
        [DataMember(Order = 207)] public double[] FamStart = { 40, 45 }, FamWeights = { 40, 40, 20 };
        [DataMember(Order = 207)] public double FamSessionGain = 1.5, FamMatchGain = 0.5, FamDecayPerDay = 0.03, FamUnknownFormation = 40;
        [DataMember(Order = 207)] public bool FamLog = true;
        /// <summary>Takım günlüğü (GameLog.Team — geçici ölçüm günlüğü): insan kulübü başına ayrı dosya ("<ad>-Team-<Kulüp>.log"); her gün sonu takım antrenmanının hesabı adım adım (seviyeler, erime, seans kazanımları,
        /// antrenör çarpanları) ve maç günü maça giren seviyeler, motor çarpanları ve maçın sayıları. Kapalıysa yazılmaz.</summary>
        [DataMember(Order = 249)] public bool TeamLog = true;
        /// <summary>Kulübün kaydedebileceği özel diziliş sayısı (Tactics › REGISTER — TacticFamiliarity.Customs) ve diziliş adının en uzun boyu (karakter).</summary>
        [DataMember(Order = 208)] public int FamCustomMax = 10, FamCustomNameMax = 16;
        /// <summary>Açık artırma kısayolları (UNDER THE HAMMER — teklif kutusunu doldurur): güncel teklif + yüzde (taban ve yuvarlama asgari artışla aynı — AuctionItem.RaiseTo);
        /// asgarinin altına düşen tutar asgari olur. İlk teklifte bunların önünde MIN (= piyasa değeri) da vardır.</summary>
        [DataMember(Order = 209)] public double[] AuctionQuickRaisePct = { 5, 10, 15 };
        /// <summary>ANTRENMAN SEANSININ KONDİSYON ETKİSİ (TeamTraining.ConditionMod; GameSession.DailyCondition → Fitness.DailyGain): günlük toparlanmanın (ConditionRecoverBase / Pct) üstüne seans
        /// başına eklenir (maç günü antrenman yok); kondisyon koçu ve yaş çarpmaz. ARALIKTIR [en az, en çok]: her oyuncu her gün sabah ve öğleden sonra seansı için kendi kurasını çeker (dünya seed'i + oyuncu +
        /// gün + seans; her makinede aynı). Rest · sakin seanslar (Tactical / Technical / Possession) · Attacking / Defending · Physical · Match Practice. Maçtan 58'le çıkan 28 yaşındaki oyuncu ortalamayla
        /// aynı programla 7 günde: Rest+Rest 74 → 87 → 98 → 100 · Tactical+Tactical 69 → 78 → 86 → 92 → 97 → 100 · Attacking+Attacking 65 → … → 88 · Physical+Physical 63 → … → 79 · Physical+Match Practice 62 → … → 74.</summary>
        [DataMember(Order = 210)] public double[] TrainCondRest = { 2, 4 }, TrainCondCalm = { 0, 1 }, TrainCondAttDef = { -2, -1 }, TrainCondPhysical = { -3, -2 }, TrainCondMatchPractice = { -4, -3 };
        /// <summary>BİREYSEL ANTRENMANIN KONDİSYON ETKİSİ — karar (Fitness.IndividualMod; GameSession.DailyCondition → Fitness.DailyGain): bireysel çalışması (yeni mevki ya da ek odak) olan insan kulübü
        /// oyuncusu maçsız günde biraz daha az toparlanır — seans etkisi gibi günlük kazanıma eklenir; kondisyon koçu ve yaş çarpmaz. ARALIKTIR [en az, en çok]: oyuncu her gün kendi kurasını çeker
        /// ([−0,5, −0,1] → ortalama −0,3). İki çalışma birden varsa etki TrainCondIndividualBoth ile çarpılır (1,5 → ortalama −0,45: süre bölündüğünden iki katı değil). Kondisyonu 80 olan oyuncu iki
        /// Attacking / Defending seansı olan günde ortalama +3,2 toparlanır; tek çalışmayla +2,9, ikisiyle +2,75. Tatilde ve yapay zekâ kulüplerinde bireysel antrenman yoktur: etki de yoktur.</summary>
        [DataMember(Order = 317)] public double[] TrainCondIndividual = { -0.5, -0.1 };
        [DataMember(Order = 317)] public double TrainCondIndividualBoth = 1.5;
        /// <summary>BİREYSEL ANTRENMAN — AUTO PICK (Sim.IndividualTraining.AutoPosition / AutoFocus; IndividualAutoCommand): boş hücreler doldurulur. Ek odak, oyuncunun ana mevkisinin en ağırlıklı
        /// IndAutoFocusTop niteliğinden geliştirilebilir olanlar arasından kurayla seçilir. Yeni mevki, oynadığı bölgeye bitişik mevkilerden, eğitim bitince en yüksek OVR'la oynayacağı mevkidir; o OVR
        /// ana mevkisindekinden IndAutoPosMaxGap'ten fazla düşükse mevki seçilmez.</summary>
        [DataMember(Order = 317)] public int IndAutoFocusTop = 5, IndAutoPosMaxGap = 6;
        /// <summary>AYIN MENAJERİ — karar (Sim.ManagerOfMonth; GameSession.ManagerOfTheMonth: her ayın 1'inde biten ayın mesajı bütün insan menajerlere). Başarı oranı = ayın lig maçlarında
        /// alınan puan / alınabilecek puan. Ödüle aday olmak için o ay en az ManagerMonthMinMatches lig maçı oynamış ve oranı en az %ManagerMonthMinPct olmalı (%60: 3 maçta 6, 4 maçta 8,
        /// 5 maçta 9 puan). Birinci ödülü alır, ikinci de adaysa mesajda yazılır; aday yoksa "No Manager of the Month" mesajı gider.</summary>
        [DataMember(Order = 318)] public int ManagerMonthMinPct = 60, ManagerMonthMinMatches = 3;
        /// <summary>KART CEZALARI (GameSession.ApplyResult; yarışma grubunda ayrı — Sim.Suspension): grubun sarı kart sayacı SuspensionYellowLimit'e ulaşınca o grupta 1 maç ceza; kırmızı kart ikinci sarıdan
        /// SuspensionSecondYellow, doğrudan SuspensionStraightRed maç. Karar: 4 sarı (ligler gibi; eskiden 5) — bir sarı daha görse ceza alacak oyuncu INF sütununda "Yel" (Suspension.OneYellowFromBan).</summary>
        [DataMember(Order = 211)] public int SuspensionYellowLimit = 4, SuspensionSecondYellow = 1, SuspensionStraightRed = 2;
        /// <summary>AĞIR ÇEKİM TEKRAR (maç ekranı — MatchPage; gol ve ofsayttan iptal edilen gol): topun ağa girdiği andan MatchReplayLead sn önce … MatchReplayTail sn sonrası, ×1 hızın MatchReplaySpeed
        /// katıyla (0,5 = yarı hız; 0 tekrarı kapatır) yeniden oynatılır; golde ağdan MatchReplayGoalDelay sn sonra (sevinç sürerken), iptalde düdükten MatchReplayNoGoalDelay sn sonra (NO GOAL afişinden sonra)
        /// başlar; o sürede maç saati donar. Sahanın sağ üstünde REPLAY + SKIP.</summary>
        [DataMember(Order = 212)] public double MatchReplaySpeed = 0.5, MatchReplayLead = 6, MatchReplayTail = 1.5, MatchReplayGoalDelay = 5, MatchReplayNoGoalDelay = 3;
        /// <summary>EKRAN EŞİTLEMESİ (çevrimiçi, iki insanın maçı — MatchPage.SyncFactor): iki menajerin ekranı aynı anı gösterir (maç sn cinsinden). MatchSyncLead: ekranım rakibin ekranının bu kadar önüne
        /// geçince BEKLER (yarısının altına inince sürer). MatchSyncSoft: rakibin bu kadar gerisinde kalınca ve rakip akıyorsa × MatchSyncCatchUp hızla YETİŞİR (yarısına inince olağan hız).
        /// MatchSyncJump: gösterilecek haylaytım kalmadığında rakip bundan çok ilerideyse onun anına İLERİ SARARIM. Değerler küçüldükçe ekranlar daha sıkı bağlanır ama ağ gecikmesinde bekleme / hız değişimi sıklaşır.</summary>
        [DataMember(Order = 213)] public double MatchSyncLead = 1.0, MatchSyncSoft = 0.3, MatchSyncCatchUp = 1.25, MatchSyncJump = 4;
        /// <summary>BOŞA DÜŞEN TOP (MatchSim). MatchLooseKeep: yerden pas kimseye ulaşmayınca top hızının bu payıyla yuvarlanmayı sürdürür (aralık; küçükse varış noktasında durur gibi görünür).
        /// MatchTackleKeep: müdahaleyi kazanan savunmacının topu doğrudan ayağına alma olasılığı (aralık; kalanında top açığa seker). MatchInterceptKeep: pası uzanarak kesenin / varışta kapanın aynısı.
        /// MatchLooseSquirt: ayağa alınamayan topun açığa sekme hızı (m/sn, rastgele yöne). Kendi ceza sahasındaki kural (al / uzaklaştır / boş top) ayrıdır (DefenderWon).</summary>
        [DataMember(Order = 214)] public double[] MatchLooseKeep = { 0.33, 0.47 }, MatchTackleKeep = { 0.75, 0.85 }, MatchInterceptKeep = { 0.75, 0.85 }, MatchLooseSquirt = { 3, 6 };
        /// <summary>KALE ÖNÜ (MatchSim.Decide / Gain) — orta çizgiden ± MatchGoalMouthHalfWidth m, iki derinlik: kale çizgisine MatchBoxFrontDepth m içindeki oyuncu topla gezinmez, beklemez ve ceza sahası DIŞINA
        /// pas vermez — ya şut ya ceza sahası içindeki (en çok MatchGoalMouthPassDist m uzaktaki) arkadaşa pas; verecek pas yoksa zayıf pozisyonda da vurur.
        /// MatchGoalMouthDepth m içinde (kale ağzı) ayrıca pas varken de kalabalıkta vurmayı seçer (şut tabanı) ve topu aldığı anda karar verir.</summary>
        [DataMember(Order = 214)] public double MatchGoalMouthDepth = 9, MatchBoxFrontDepth = 11, MatchGoalMouthHalfWidth = 12, MatchGoalMouthPassDist = 16;
        /// <summary>SERBEST VURUŞ (doğrudan şut): xG uzaklığa göre — MatchFreeKickXgDist[0] m ve yakınında MatchFreeKickXg[0], [1] m ve ötesinde MatchFreeKickXg[1], arası doğrusal
        /// (faul sayısıyla birlikte ayarlı: maçta 1,7 doğrudan vuruş, 12 maçta bir gol).
        /// MatchFreeKickSlope: vurucunun FreeKick bileşiğinin 12'den her puanı için logit (15 üstü yarılanmaz, yıldız freni yok) — iyi frikikçi belirgin fark eder; kaleci payı öteki şutlarla aynı (MatchKeeperSlope).</summary>
        [DataMember(Order = 214)] public double[] MatchFreeKickXg = { 0.15, 0.06 }, MatchFreeKickXgDist = { 20, 30 };
        [DataMember(Order = 214)] public double MatchFreeKickSlope = 0.11;
        /// <summary>CEZA SAHASI DIŞINDAN ŞUT: vuruşta LongShot bileşiği sayılır; MatchLongShotBias = gole dönüşüne eklenen logit (yalnız vuruşun sonucuna — şut SEÇİMİNE girmez, hacim MatchLongShotUrge'den):
        /// ceza sahası dışından gol payı buradan ayarlanır.</summary>
        [DataMember(Order = 214)] public double MatchLongShotBias = 1.40;
        /// <summary>KURTARIŞ TÜRÜ (MatchSim.Shoot): topun kaleciye kadar gittiği yol MatchSaveCatchDist[0] m ve altındayken tutma payı MatchSaveCatch[0], [1] m ve üstünde MatchSaveCatch[1] (arası doğrusal);
        /// tutulmayan kurtarışın MatchSaveTipShare payı kornere çelinir (aynı uzaklık bandında [0] → [1]), kalanı önüne yumruklanır / gövdeden seker (ikinci top — MatchParry*).
        /// Yakından (altıpas, bire bir): %30 tutar · %21 korner · %49 seker; uzaktan: %55 · %18 · %27 (açılı sekme kornere çelmeden çoktur — karar).
        /// MatchMissWideDist: yandan kaçan şutun direğe uzaklığı bu mesafede tam, yakından orantılı küçük (en az dörtte biri).</summary>
        [DataMember(Order = 214)] public double[] MatchSaveCatch = { 0.30, 0.55 }, MatchSaveCatchDist = { 4, 14 }, MatchSaveTipShare = { 0.30, 0.40 };
        [DataMember(Order = 214)] public double MatchMissWideDist = 20;
        /// <summary>BİRE BİR (kaleciyle karşı karşıya). MatchOneOnOneXg: xG çarpanı. MatchOneOnOneMiss: dışarı atma olasılığının çarpanı. MatchOneOnOneShootDist: kaleci bu mesafeye (m, aralık — karar başına
        /// kurayla) girince forvet hemen vurur. MatchOneOnOneRunFrom: kaleci daha uzaktayken, kaleye bundan uzaksa (m) önce kaleye koşar (MatchOneOnOneRunUrge = o koşunun karar faydası).
        /// KALECİYİ ÇALIMLAMA (TryRoundKeeper): deneme olasılığı MatchRoundTry (Dribbling + Flair ortalaması 8 → [0], 18 → [1]; çalım talimatı ×0,6–1,4), düelloda eşit güçte kazanma MatchRoundBase
        /// (MatchDuelSlope ile sürüş − kaleci), geçince boş kaleye isabet MatchRoundFinish (aralık).</summary>
        [DataMember(Order = 214)] public double MatchOneOnOneXg = 1.62, MatchOneOnOneMiss = 1.0, MatchOneOnOneRunFrom = 12, MatchOneOnOneRunUrge = 0.8, MatchRoundBase = 0.55;
        [DataMember(Order = 214)] public double[] MatchOneOnOneShootDist = { 7, 9 }, MatchRoundTry = { 0.14, 0.40 }, MatchRoundFinish = { 0.80, 0.92 };
        /// <summary>KALECİNİN YANAL YERİ (MatchSim.Behave): kaleci topa doğru kayar (kale ortasından topun yanal uzaklığının 0,40'ı; açı kapatırken top–kale ortası doğrusunda) ama kale ortasından en çok
        /// MatchKeeperSideMax m uzaklaşır — direklerin (±3,66 m) içinde kalır, top kanattayken yakın direkte durur; kaleyi boş bırakmaz. Topa çıkış ve şuta atlayış bu sınıra bağlı değildir.</summary>
        [DataMember(Order = 215)] public double MatchKeeperSideMax = 3.0;
        /// <summary>KALECİ YANDA KALMIŞ (MatchSim.Shoot; ayakla, açık oyundan vuruş): kalecinin olması gereken yanal yerden (vurucu–kale ortası doğrusu, kendi derinliğinde) uzaklığı, MatchKeeperCaughtTol m hoşgörü ve
        /// şutun uçuşunda kapatabileceği yol (MatchKeeperCaughtSpeed m/sn × (uçuş − MatchKeeperCaughtReact sn)) düşüldükten sonra MatchKeeperCaughtSpan m'yi bulursa kale tam boştur: gol olasılığı en az
        /// MatchKeeperCaughtFinish (aralık, kurayla) × boşluk payı, tam boşta kurtarış yok. Sıklığın düğmesi hoşgörüdür (küçüldükçe kaleci daha sık yanda yakalanır). Hedef: 3 maçta bir böyle gol.</summary>
        [DataMember(Order = 216)] public double MatchKeeperCaughtTol = 1.0, MatchKeeperCaughtSpan = 1.0, MatchKeeperCaughtSpeed = 6.0, MatchKeeperCaughtReact = 0.15;
        [DataMember(Order = 216)] public double[] MatchKeeperCaughtFinish = { 0.80, 0.92 };
        /// <summary>KALECİNİN PASI OKUMASI (MatchSim.Behave): rakibin kale önüne (kale çizgisine 20 m, orta çizgiden 14 m içine) attığı pas / orta çıktığı anda kaleci yanal yerini bu kadar saniye (aralık, pas başına
        /// kurayla; kurtarış bileşiği 18 olan kalecide ×0,76, 10 olanda ×1,0) korur, sonra topu izler. "Kaleci yanda kalmış" gollerinin sıklığını bu belirler (büyüdükçe sıklaşır).</summary>
        [DataMember(Order = 216)] public double[] MatchKeeperReadDelay = { 0.5, 1.6 };
        /// <summary>KORNER KAFASI: hava düellosunda savunanın payı (logit; eşit oyuncuda hücumcunun kazanma olasılığı lojistik(−pay)) ve korner kafasının xG çarpanı. Kornerde herkes adam tuttuğundan (SetPieceMarks)
        /// her top düelloya gider; korner tehlikesi bu iki değerle ayarlanır.</summary>
        [DataMember(Order = 216)] public double MatchCornerAerialBias = -0.2, MatchCornerHeaderXg = 1.1;
        /// <summary>KORNER TEHLİKESİ (MatchSim.Cross / Xg; karar): korneri atanın korner bileşiği (MatchRatings — Corners %60 · Crossing %25 · Vision %15) o kornerden vurulan kafanın xG'sini çarpar:
        /// çarpan = 1 + MatchCornerDangerSlope × (bileşik − MatchCornerDangerRef), en az 0. MatchCornerDangerRef orta seviye kornercinin bileşiğidir (çarpan 1). Listesiz takımda korneri sahadaki
        /// en iyi korner bileşiği atar (ölçü: ligin korner kafalarında korneri atanın bileşiği ortalama 14,2 — çarpan ≈ 1,22). Çarpan bileşik 8'de 0,60 · 12'de 1,00 · 16'da 1,40 · 20'de 1,80. MatchCornerDangerSlope 0: kural kapalı.</summary>
        [DataMember(Order = 306)] public double MatchCornerDangerRef = 12, MatchCornerDangerSlope = 0.10;
        /// <summary>AYAK (karar). MatchFootSideRushed: ters tarafta oynayan stoperin (DCL'de sağ ayaklı, DCR'de sol ayaklı; ortadaki DC değil) aceleci (hatalı) pas olasılığına eksik zayıf ayak yıldızı başına
        /// eklenen pay — olasılık × (1 + pay × (5 − zayıf ayak yıldızı)). MatchFootCrossXg adı eski ayarlarla uyumluluk içindir.
        /// Açık oyunda ters ayakla ortanın sapmasını eksik yıldız başına bu oranda büyütür. Kafa vuruşuna ikinci bir ceza uygulanmaz.
        /// AutoPickFootSide: AUTO PICK ve yapay zekâ kadrosu DCL / DCR'yi ayağa göre dizer.
        /// 0 / false: kural kapalı.</summary>
        [DataMember(Order = 307)] public double MatchFootCrossXg = 0.05, MatchFootSideRushed = 0.25;
        [DataMember(Order = 307)] public bool AutoPickFootSide = true;
        /// <summary>TAKAS (karar; tasarım §9 "Takas"; GameSession.Exchange.cs). TransferExchangeMax: bir teklife eklenebilecek takas oyuncusu sayısı (0 = takas kapalı).
        /// ExchangeCreditPct: yapay zekâ SATICININ takas oyuncusuna biçtiği değer, piyasa değerinin yüzdesi — [kendi A takımında ilk 11'e girer · rotasyona girer · ikisine de girmez]
        /// (TransferAi.ExchangeCredit; 0 = istemez, karşı teklifte çıkarır). ExchangeOwnCostPct: yapay zekâ ALICININ kendi oyuncusunu takasa vermesinin maliyeti, değerinin yüzdesi —
        /// [yeni transfer / vazgeçilmez · ilk 11 · rotasyon · fazlalık] (TransferAi.ExchangeCost). SaleExchangePct: yapay zekâ kulübünün insan kulübüne teklifine kendi oyuncusunu ekleme
        /// olasılığı (%; teklif başına kura); SaleExchangeShare: o oyuncunun değeri teklif hedefinin bu payları arasında olmalı [en az, en çok] (SaleAi.ExchangeOffer).</summary>
        [DataMember(Order = 308)] public int TransferExchangeMax = 2;
        [DataMember(Order = 308)] public double[] ExchangeCreditPct = { 100, 75, 0 }, ExchangeOwnCostPct = { 300, 150, 100, 70 }, SaleExchangeShare = { 0.15, 0.60 };
        [DataMember(Order = 308)] public double SaleExchangePct = 20;
        /// <summary>BARAJ (serbest vuruş): kişi sayısı yere göre — doğrudan vuruş menzilinde (kaleye 30 m, orta çizgiden 18 m içinde) ortada ve yakında (25 m, ±10 m) MatchWallCentral, menzilin kalanında MatchWallShot;
        /// ortanın açılacağı yerlerde (kenar ya da 30–38 m) MatchWallWide; 38–46 m'de MatchWallFar; daha uzakta baraj yok.
        /// DURAN TOP SAVUNMASI (korner ve kale çizgisine 30 m içindeki serbest vuruş): ileride en ilerideki MatchSetPieceStayUp oyuncu kalır, barajda olmayan herkes adam tutar — kale çizgisine MatchSetPieceMarkDepth m
        /// içindeki rakipler kaleye yakınlık sırasıyla paylaşılır; ceza sahasındaki rakip kale tarafından MatchSetPieceMarkGap m, dışındaki topla arasından MatchSetPieceCoverDist m uzaktan tutulur.</summary>
        [DataMember(Order = 216)] public int MatchWallCentral = 4, MatchWallShot = 3, MatchWallWide = 2, MatchWallFar = 1, MatchSetPieceStayUp = 1;
        [DataMember(Order = 216)] public double MatchSetPieceMarkDepth = 45, MatchSetPieceMarkGap = 1.2, MatchSetPieceCoverDist = 3.0, MatchSetPieceSetupSec = 7.5;   // SetupSec: kale çizgisine 30 m içindeki serbest vuruşta verilişten vuruşa en az süre (kornerle aynı) — baraj ve markaj kurulur
        [DataMember(Order = 200)] public int[] MoraleStart = { 58, 83 };
        [DataMember(Order = 200)] public int[] MoraleWin = { 3, 5 }, MoraleDraw = { -1, 1 }, MoraleLoss = { -5, -3 }, MoraleBigWin = { 0, 2 }, MoraleBigLoss = { -2, -1 };
        [DataMember(Order = 200)] public int[] MoraleTableBottom = { -2, 0 }, MoraleTableLow = { -1, 0 }, MoraleTableTop = { 0, 2 }, MoraleLossStreak = { -1, 0 };
        [DataMember(Order = 200)] public int[] MoraleRatingHigh = { 1, 3 }, MoraleRatingGood = { 0, 2 }, MoraleRatingLow = { -2, 0 }, MoraleGoalAssist = { 0, 2 }, MoraleShout = { 0, 2 };
        [DataMember(Order = 200)] public int[] MoraleBench = { -2, 0 }, MoraleFriendly = { 0, 2 }, MoraleRelax = { 0, 2 };
        /// <summary>OYNAMAYAN MUTSUZ OYUNCU (oynama süresi Unhappy, MoraleBenchAgeFrom yaş ve üstü; MoraleModel.BenchUnhappy) — morali takımın gidişinden bağımsız, yaklaşık bir kademe aşağı oturur:
        /// oynamadığı her maç MoraleBenchUnhappy (MoraleBench yerine); takımın olumlu payından (galibiyet, farklı galibiyet, üst sıra) maç başına kurayla MoraleUnhappyTeamShare kadarını alır;
        /// gevşeme merkezi 62 yerine oyuncuya özgü MoraleUnhappyCenter. MoraleBenchFloor: kadro dışı cezasının (Concerned'ınki de) indiremeyeceği oyuncuya özgü taban — altı yalnız takım sonuçlarından.</summary>
        [DataMember(Order = 218)] public int[] MoraleBenchUnhappy = { -3, -1 }, MoraleUnhappyCenter = { 50, 58 }, MoraleBenchFloor = { 26, 34 };
        [DataMember(Order = 218)] public double[] MoraleUnhappyTeamShare = { 0.30, 0.70 };
        /// <summary>FAUL DENGESİ (MatchSim.Tackles — müdahale başına faul olasılığının çarpanları; müdahale sıklığına dokunmaz). MatchFoulStayFeet / MatchFoulStuckIn: müdahale talimatının uçları
        /// (Standard = 1; arası doğrusal). MatchFoulMarkK: markajcının kendi adamına faulü 1 + K × (markaj düğmesi − 0,5). MatchFoulPressK: pres düğmesi yüksek takımın faulü 1 − K × (pres − 0,5) —
        /// çok müdahaleye giren pres takımı aynı oranda faul yapmaz, derin bekleyen biraz fazla yapar. MatchFoulBookedK: sarı kartı olan oyuncunun faul çarpanı (dikkatli girer).
        /// MatchYellowBookedK: sarı kartı olan oyuncunun faulünün sarıya dönme çarpanı (ikinci sarı; sarı kart sayısıyla birlikte ayarlı — ikinci sarıdan kırmızı maç başına ≈ 0,04).
        /// Hedef: takım başına faul maçta 7 (Stay on feet, derin blok) – 12,5 (Gegenpress, sıkı markaj) — Stay on feet daha az müdahaleye girdiği için az faul yapar, müdahale başına faulü Standard ile aynıdır.</summary>
        [DataMember(Order = 219)] public double MatchFoulStayFeet = 1.0, MatchFoulStuckIn = 1.2, MatchFoulMarkK = 0.1, MatchFoulPressK = 0.6, MatchFoulBookedK = 0.75, MatchYellowBookedK = 0.5;
        /// <summary>TRANSFER TEKLİFİ — yapay zekâ kulübünün satış kararı (Sim.TransferAi; bütün aralıklar teklif başına deterministik kurayla). Oyuncunun kulüpteki yeri:
        /// yeni transfer (kulübe son TransferNewDays günde katılmış), vazgeçilmez (sırada ilk TransferKeyRank ya da ilk 11'de olup mevkisinde yedeği yok — sıra, A takımındaki OVR sırası ile piyasa değeri sırasının iyisidir; yedek: aynı mevkide OVR'ı en çok
        /// TransferCoverGap düşük başka oyuncu), ilk 11 (yedeği var), rotasyon (TransferRotationRank. sıraya kadar), fazla (sonrası ya da transfer listesinde).
        /// Sınır zarı: kura sırası başına TransferKeyRelaxPct % olasılıkla kulüp vazgeçilmezlik sınırını düşürür — o değerlendirmede yalnız sırada ilk TransferKeyRankRelaxed oyuncu vazgeçilmezdir, ilk 11'in kalanı (yedeği olmasa da) ilk 11 sayılır.
        /// TransferRefuse*: ilk teklifte ret olasılığı % (fazlada 0); alıcı kulübün en iyi 11 ortalaması satanınkinden yüksekse farkın her puanı olasılığı TransferRefuseGapCut % küçültür; teklifin değeri piyasa değerini her TransferOverpayStep (0,5 = %50) aştığında TransferOverpayDrop puan düşer (ikisi de yeni transferde işlemez).
        /// TransferAsk*: istenen fiyat, piyasa değerinin katı. Teklifin değeri ≥ istenen → kabul; ≥ istenen × TransferNearAccept → TransferNearAcceptPct % kabul, yoksa karşı teklif;
        /// &lt; istenen × TransferInsult → ret. Pazarlık: her turda istenen TransferAskDrop % iner (yedeği olan oyuncuda TransferAskDropCovered), açılışın TransferAskFloor katının altına inmez;
        /// TransferMaxRounds. turda son teklif. Yanıt TransferReplyDays gün sonra; ret sonrası bekleme yoktur (yeni teklif öncekilerden yüksek değilse yanıt aynıdır; kulüp görüşmeye girmeden reddettiyse daha yüksek teklif yeni kuralarla baştan değerlendirilir; fiyat söylediyse fiyatı sabittir).
        /// Teklifin değeri (satan kulübün gözünden): taksit yıllık TransferInstalmentDiscount % iskontoyla, koşullu ödemeler TransferCondProb olasılığıyla, sonraki satış payı değer × pay ×
        /// TransferSellOnWorth, kâr payı × TransferProfitWorth, geri alma hakkı (değer × 1,3 − bedel) × TransferBuyBackWorth; maaş katkısı eksi yazar.
        /// Karşı teklifte kulüp TransferCounterSellOnChance % olasılıkla %TransferCounterSellOn sonraki satış payı ister (TransferSellOnStep katına yuvarlanır); koşullu ödemeler toplamın
        /// TransferCondShareMax payını aşıyorsa TransferCondCut katına indirilir; eksik kalan değer peşin bonservise eklenir.
        /// Kalem değerlemesi: taksit en az TransferInstalmentFloor katı sayılır; maç sayısı kalemi TransferAppsScale ve gol kalemi TransferGoalsScale [başlangıç, bölen, taban] ile küçülür
        /// (başlangıç − N / bölen); maç başı ödeme × TransferPerAppShare; gol kaleminin mevki payı TransferGoalShare (forvet · kanat / on numara · kenar orta saha · merkez orta saha · savunma · kaleci);
        /// yarışma başarısı olasılığı TransferTitleChance ve TransferTopFourChance [lider, sıra başına düşüş, taban, sırasız], TransferCupChance [FA Cup, Avrupa]; geri alma hakkında oyuncunun
        /// ilerideki değeri bugünkünün TransferBuyBackGrowth katı sayılır.
        /// TransferOfferDefaults: teklif sayfasında yeni eklenen kalemin ön değerleri [tutar = piyasa değerinin %'si, maç, gol, ay, pay %, bonservisin − / + adımı = piyasa değerinin %'si].</summary>
        [DataMember(Order = 220)] public int TransferNewDays = 180, TransferKeyRank = 3, TransferRotationRank = 18, TransferCoverGap = 3;
        [DataMember(Order = 220)] public double[] TransferRefuseNew = { 97, 100 }, TransferRefuseKey = { 60, 80 }, TransferRefuseStarter = { 15, 35 }, TransferRefuseRotation = { 0, 5 };
        [DataMember(Order = 220)] public double[] TransferAskKey = { 1.70, 2.55 }, TransferAskStarter = { 1.10, 1.55 }, TransferAskRotation = { 0.85, 1.10 }, TransferAskSurplus = { 0.68, 0.90 };
        [DataMember(Order = 220)] public double TransferOverpayStep = 0.5;
        [DataMember(Order = 220)] public double[] TransferOverpayDrop = { 10, 15 }, TransferNearAccept = { 0.90, 0.97 }, TransferNearAcceptPct = { 40, 60 }, TransferInsult = { 0.30, 0.40 };
        [DataMember(Order = 220)] public double[] TransferAskDrop = { 3, 8 }, TransferAskDropCovered = { 6, 12 }, TransferAskFloor = { 0.85, 0.92 };
        [DataMember(Order = 220)] public int[] TransferMaxRounds = { 3, 5 }, TransferReplyDays = { 0, 7 }, TransferCounterSellOn = { 10, 20 };
        [DataMember(Order = 220)] public double[] TransferInstalmentDiscount = { 5, 10 }, TransferCondProb = { 0.40, 0.80 }, TransferSellOnWorth = { 0.30, 0.50 }, TransferProfitWorth = { 0.10, 0.25 }, TransferBuyBackWorth = { 0.20, 0.40 }, TransferCounterSellOnChance = { 30, 50 };
        [DataMember(Order = 220)] public double TransferInstalmentFloor = 0.5, TransferPerAppShare = 0.8, TransferBuyBackGrowth = 1.3, TransferCondShareMax = 0.40, TransferCondCut = 0.5;
        [DataMember(Order = 220)] public double[] TransferAppsScale = { 1.15, 60, 0.35 }, TransferGoalsScale = { 1.2, 25, 0.2 }, TransferGoalShare = { 1.0, 0.7, 0.5, 0.4, 0.15, 0.0 };
        [DataMember(Order = 220)] public double[] TransferTitleChance = { 0.50, 0.08, 0.02, 0.05 }, TransferTopFourChance = { 0.90, 0.10, 0.05, 0.15 }, TransferCupChance = { 0.08, 0.05 };
        [DataMember(Order = 220)] public int TransferSellOnStep = 5;
        [DataMember(Order = 220)] public int[] TransferOfferDefaults = { 10, 20, 10, 12, 10, 5 };
        /// <summary>Yeni kura için en az artış: görüşmeye girilmeden reddedilen teklifin ardından gelen yeni teklif, son kuranın çekildiği teklifi oyuncunun piyasa değerinin
        /// bu yüzdesi kadar (aralıktan, kura sırası başına) aşarsa yapay zekâ onu yeni kuralarla baştan değerlendirir; aşmazsa aynı kuralar, aynı yanıt (Sim.TransferAi.RedrawRaise).</summary>
        [DataMember(Order = 221)] public double[] TransferRedrawRaise = { 5, 10 };
        /// <summary>Kulüple anlaşıldıktan kaç gün sonra oyuncunun menajeri sözleşme için gelir (aralıktan, teklif başına): o gün gelen kutusuna yanıt zorunlu "Contract talks" mesajı düşer.</summary>
        [DataMember(Order = 224)] public int[] TransferContractDelayDays = { 1, 2 };
        /// <summary>KURUL ENGELİ (GameSession.BoardVerdict): satan kulüp kabul edince alıcının kurulu bakar. Tutar = peşin + taksitler + koşullu ödemelerin en çoğu. Engel:
        /// tutar oyuncunun (alıcının gördüğü) değerinin TransferBoardValueLimit katını aşıyorsa — tutar TransferBoardValueFloor (€) altındaysa bakılmaz —, ya da
        /// (transfer bütçesi + bekleyen satış gelirleri + kasanın TransferBoardCashPct %'si) × TransferBoardFundsMultiple'ı aşıyorsa. Hepsi aralıktır; alıcı kulüp + oyuncu başına kura.</summary>
        [DataMember(Order = 222)] public double[] TransferBoardValueLimit = { 2.5, 3.5 }, TransferBoardFundsMultiple = { 3.5, 4.5 }, TransferBoardCashPct = { 8, 12 }, TransferBoardValueFloor = { 3000000, 5000000 };
        /// <summary>SÖZLEŞME GÖRÜŞMESİ (Sim.ContractAi; tasarım §9 "Sözleşme ekranı"). Oyuncunun menajeri teklifi yıllık maaş karşılığına çevirir (paket) ve maaş isteğiyle karşılaştırır; değerler aralıktır,
        /// oyuncu + alan kulüp başına deterministik kurayla çekilir.
        /// ContractSigningCount: imza parasının (sözleşme yıllarına bölünmüş) maaşa sayılan yüzdesi. ContractFreeSigningAsk: serbest oyuncunun istediği imza parası, yıllık maaş isteğinin yüzdesi.
        /// ContractAgentFeeAsk: menajerin kendi ücretinin açılış isteği, yıllık maaş isteğinin yüzdesi. Ücret pazarlık edilir: teklif isteğinin altındaysa menajer karşı teklifinde isteğini
        /// ContractAgentFeeDrops kez, her seferinde ContractAgentFeeDrop % indirir; açılış isteğinin ContractAgentFeeFloor %'sinin altına inmez. İsteğin altındaki ücret menajerin sabrını
        /// eksikle orantılı, en çok ContractAgentShortDrain % daha hızlı tüketir (imzayı engellemez).
        /// Karşı teklifte kalem (Sim.ContractAi.ItemMove): menajer ContractCounterItemChance % olasılıkla eksik paketin ContractCounterItemShare %'sini tek bir kalemle kapatmayı önerir —
        /// menajerin kalemini pazarlık eder (primi en çok ContractCounterBonusRaise % artırır, serbest kalma bedelini ContractCounterReleaseCut % indirir, yıllık artışı
        /// ContractCounterRiseAdd puan yükseltir) ya da kendi kalemini ekler (ilk 11 oyuncusu maç başı prim, forvet / kanat / on numara gol primi, ContractCounterYoungAge yaşından genç oyuncu
        /// değerin ContractCounterRelease katı serbest kalma bedeli; hiçbiri uymuyorsa ContractCounterRise % yıllık artış ya da imza parası).
        /// ContractBonusCount: primlerin ve maaş artışı maddelerinin beklenen yıllık tutarının sayılan yüzdesi. ContractCondShareMax: koşullu kalemlerin (primler, N maçtan sonraki maaş,
        /// oyuncunun satış payı) paketin içinde sayılabilecek en büyük payı (%) — fazlası sayılmaz, kalanı garanti (maaş, imza parası, yıllık artış) olmalıdır. Beklenen lig maçı oyuncunun alan kulübün kadrosundaki OVR sırasından:
        /// ContractSquadRanks [ilk 11, rotasyon] sırasına kadar ContractAppsFirst / ContractAppsRotation, sonrası ContractAppsBackup. Lig maçı başına gol ve asist: ContractGoalRate / ContractAssistRate
        /// (forvet · kanat ve on numara · kenar orta saha · merkez orta saha · savunma · kaleci) × ContractRateSpread. Yarışma primi olasılığı kulübe teklifteki gibidir (TransferTitleChance,
        /// TransferTopFourChance, TransferCupChance). Serbest kalma bedeli maaş isteğini düşürür: bedel değerin ContractReleaseBands[0] katına kadarsa ContractReleaseNear %, [1] katına kadarsa
        /// ContractReleaseFar %, üstünde etkisiz. Oyuncunun satış payı: değer × pay × ContractSellOnWorth %, sözleşme yıllarına bölünür.
        /// Sınırlar: ContractYearsMax (yıl), ContractGamesMax (N lig maçı), ContractRiseMaxPct, ContractSellOnMaxPct; ContractBonusStep maç / gol / asist primi adımı (€), ContractFeeStep imza parası ve
        /// menajer ücreti adımı (€). ContractOfferDefaults: sözleşme sayfasında yeni eklenen kalemin ön değerleri [maç başı prim = yıllık maaşın %'si, gol primi %, asist primi %, yarışma primi %,
        /// N lig maçı, o maçlardan sonraki maaş = maaşın %'si, yıllık artış %, satış payı %, serbest kalma bedeli = değerin %'si].</summary>
        [DataMember(Order = 225)] public double[] ContractSigningCount = { 80, 100 }, ContractFreeSigningAsk = { 20, 50 }, ContractAgentFeeAsk = { 10, 20 }, ContractBonusCount = { 70, 90 };
        [DataMember(Order = 225)] public double[] ContractCondShareMax = { 30, 50 };
        [DataMember(Order = 225)] public int[] ContractSquadRanks = { 11, 18 }, ContractAppsFirst = { 28, 34 }, ContractAppsRotation = { 15, 22 }, ContractAppsBackup = { 5, 10 };
        [DataMember(Order = 225)] public double[] ContractGoalRate = { 0.40, 0.16, 0.11, 0.09, 0.03, 0.0 }, ContractAssistRate = { 0.05, 0.075, 0.08, 0.05, 0.04, 0.0 }, ContractRateSpread = { 0.8, 1.2 };
        [DataMember(Order = 225)] public double[] ContractReleaseBands = { 1.5, 2.5 }, ContractReleaseNear = { 8, 12 }, ContractReleaseFar = { 3, 6 }, ContractSellOnWorth = { 30, 50 };
        [DataMember(Order = 225)] public int ContractYearsMax = 5, ContractGamesMax = 200, ContractRiseMaxPct = 25, ContractSellOnMaxPct = 50;
        [DataMember(Order = 225)] public long ContractBonusStep = 1000, ContractFeeStep = 10000;
        [DataMember(Order = 225)] public double[] ContractOfferDefaults = { 0.5, 0.5, 0.5, 10, 20, 115, 5, 10, 150 };
        [DataMember(Order = 226)] public double[] ContractAgentShortDrain = { 10, 20 }, ContractAgentFeeDrop = { 15, 25 }, ContractAgentFeeFloor = { 50, 65 };
        [DataMember(Order = 226)] public int[] ContractAgentFeeDrops = { 2, 3 };
        [DataMember(Order = 226)] public double[] ContractCounterItemChance = { 40, 60 }, ContractCounterItemShare = { 30, 60 }, ContractCounterBonusRaise = { 20, 50 }, ContractCounterReleaseCut = { 10, 25 }, ContractCounterRelease = { 1.5, 2.5 };
        [DataMember(Order = 226)] public int[] ContractCounterRiseAdd = { 1, 3 }, ContractCounterRise = { 3, 8 };
        [DataMember(Order = 226)] public int ContractCounterYoungAge = 24;
        /// <summary>ContractPatience: sözleşme görüşmesinde oyuncunun menajerinin sabır türü — sabrın kaç olağan turda biteceği (aralıktan, oyuncu + alan kulüp başına kura; tur başına 100 / tür
        /// puan düşer; isteğe uzaklık 2 kata kadar, ısrar NegInsistPenaltyPct, menajer ücretindeki eksik ContractAgentShortDrain hızlandırır). Menajer yalnız sabrı bitince masadan kalkar.
        /// Draft pazarlığının sabrı ayrıdır (NegPatienceMin / Max).
        /// ContractOfferSteps: sözleşme sayfasındaki − / + adımları [imza parası ve menajer ücreti = o anki yıllık maaşın %'si, maç / gol / asist primi = maaşın %'si, yarışma primi = maaşın %'si,
        /// serbest kalma bedeli = oyuncunun değerinin %'si, lig maçı sayısı, yıllık maaş artışı (puan), oyuncunun satış payı (puan)]; yüzdeyle bulunan adım 1 · 2 · 5 × 10ⁿ dizisinin en yakınına
        /// çekilir. TransferOfferSteps: teklif sayfasında sayı kutularının − / + adımları [lig maçı, gol, yüzde (puan), maaş katkısı ayı, taksit ayı]; tutar kutuları bonservis satırının adımını kullanır.</summary>
        [DataMember(Order = 227)] public int[] ContractPatience = { 5, 8 }, TransferOfferSteps = { 5, 1, 5, 6, 3 };
        [DataMember(Order = 227)] public double[] ContractOfferSteps = { 5, 0.1, 2, 5, 5, 1, 5 };
        /// <summary>OYUNCUNUN İSTEĞİ (Sim.ClubAppeal) — kulübü satsa da oyuncu yeni kulübe gelmeyebilir.
        /// Kulübün çekiciliği 0–100: AppealWeights [itibar, lig, Avrupa, FA Cup] yüzde payları. AppealStrength: kadro gücü ölçeği (en iyi 11'in OVR'ı; alt uç 0, üst uç 100).
        /// AppealNewClub: insan kulübünün itibarı (yeni kulüp). AppealLeagueMatches: sezonun ortalama lig sırasının tam sayılması için oynanmış lig maçı — lig payı = (1 − k) × itibar + k × ortalama sıra puanı,
        /// k = oynanan maç ÷ bu sayı (bugünkü sıra tek başına sayılmaz; sıra sezon ilerledikçe ağırlık kazanır).
        /// AppealLowerLeaguePct: İngiltere'nin alt lig kulübünde lig payı = kadro gücünün bu yüzdesi. AppealEurope [Şampiyonlar Ligi katılım, şampiyonluk, Avrupa Ligi katılım, şampiyonluk];
        /// AppealEuroProgress: ulaşılan turun payı % [play-off, son 16, çeyrek final, yarı final, final].
        /// Gelme olasılığı: fark (oyuncunun kulübü − alıcı; ≤ 0 ise kesin gelir) JoinCurve [yarı olasılığın farkı, eğrinin genişliği] lojistik eğrisinden; JoinFloor: en düşük olasılık %
        /// (oyuncu başına kura). JoinAmbition: oyuncunun hırs çarpanı (farkı büyütür ya da küçültür). JoinStarPick: yıldız titizliği — düzeyi (OVR'ı kadro gücü ölçeğinde, 0–100)
        /// JoinStarLevels[1] ve üstündeki oyuncuda fark ayrıca 1 + bu değerle çarpılır; JoinStarLevels[0]'ın altında çarpan 1, arası doğrusal. JoinFreeAgentCut: serbest oyuncunun beklentisinden düşülen puan.
        /// Oyuncunun durumu farkı azaltır: JoinPlayingTime (kulübünde ilk 11'de değil, alıcıda ilk 11'de), JoinUnhappy (oynama süresinden mutsuz ya da transfer listesinde) puan;
        /// JoinVeteranAge yaş ve üstünde fark JoinVeteran ile çarpılır. JoinWagePremium: isteksiz gelen oyuncunun maaş isteğine fark puanı başına eklenen %.
        /// JoinInterestBands: ekrandaki ilgi satırının olasılık eşikleri % [Keen to join, Open to a move, Reluctant; altı Not interested].</summary>
        [DataMember(Order = 228)] public double[] AppealWeights = { 40, 30, 20, 10 }, AppealStrength = { 68, 88 }, AppealEurope = { 70, 100, 35, 60 }, AppealEuroProgress = { 15, 30, 50, 70, 90 };
        [DataMember(Order = 228)] public double AppealNewClub = 35, AppealLowerLeaguePct = 25;
        [DataMember(Order = 228)] public int AppealLeagueMatches = 38, JoinVeteranAge = 32;
        [DataMember(Order = 228)] public double[] JoinCurve = { 15, 4.5 }, JoinAmbition = { 0.9, 1.1 }, JoinFloor = { 2, 4 }, JoinFreeAgentCut = { 10, 20 };
        [DataMember(Order = 229)] public double[] JoinStarPick = { 0.4, 0.6 }, JoinStarLevels = { 75, 100 };
        /// <summary>AVRUPA BEKLENTİSİ (Sim.ClubAppeal.EuroExpectation): oyuncunun düzeyi JoinEuroLevels[0]'ın altındaysa Avrupa şartı yoktur, [1] ve üstündeyse Şampiyonlar Ligi bekler
        /// (AppealEurope[0]), arası doğrusal; beklenti bugünkü kulübünün Avrupa puanını aşmaz. Alıcı kulübün Avrupa puanı beklentinin altındaysa fark, eksik puan başına
        /// JoinEuroShortfall kadar büyür (en düşük olasılık — JoinFloor — yine geçerlidir).</summary>
        [DataMember(Order = 230)] public double[] JoinEuroLevels = { 60, 100 }, JoinEuroShortfall = { 0.6, 1.0 };
        /// <summary>TransferInstalmentMonths: transfer teklifinde taksit süresinin sınırları, ay [en az, en çok] — komutta bu aralığa çekilir, teklif sayfasındaki kutu ve − / + bu aralıkta kalır.</summary>
        [DataMember(Order = 231)] public int[] TransferInstalmentMonths = { 2, 12 };
        /// <summary>Oyuncu satışı — yapay zekâ alıcı (Sim.SaleAi; tasarım §9 "Oyuncu satışı"). Bütün çekilişler oyuncu + kulüp + sezon başına deterministiktir.
        /// İLGİ: oyuncu başına SaleInterestClubs kulüp ilgilenir (uygun kulüpler arasından sezonluk sıra).
        /// TAVAN (gizli; değerin yüzdesi): listedeki ya da kulüplere önerilen oyuncuda SaleCeilingListed, listede olmayan oyuncuya kendiliğinden gelen teklifte SaleCeilingUnlisted;
        /// oyuncu kulübün ilk 11'inden en az SaleNeedFit iyi ise + SaleNeedBonus; aynı oyuncuya başka kulübün açık teklifi varken (bir kez) + SaleRivalBonus. Tavan, kulübün kadro değerinin 1 / SaleBuyerValueRatio'sunu aşmaz.
        /// AÇILIŞ: piyasa değerinin SaleOpenListed (listede ya da kulüplere önerilmiş) / SaleOpenUnlisted (liste dışı) yüzdesi — tavanı ve yazılmış fiyatı aşmaz. PAZARLIK: karşı teklifin maliyeti tavanın altındaysa kabul; üstündeyse kulüp kendi teklifi ile tavan arasındaki farkın SaleRaise yüzdesi kadar
        /// yükseltir — SaleRounds kez, sonuncusu son tekliftir. Karşı teklife yanıt SaleReplyDays gün sonra.
        /// ŞARTLAR: SaleMixPct [tamamı peşin · peşin + taksit · peşin + maç sayısı primi] olasılıklarıyla; taksitli teklifte peşin pay SaleUpFrontPct, vade SaleInstalmentMonths ay;
        /// maç sayısı primi toplamın SaleBonusPct yüzdesi, SaleBonusApps lig maçından sonra; yaşı en çok SaleSellOnMaxAge olan oyuncuda SaleSellOnChance olasılıkla %SaleSellOnPct sonraki satış payı.
        /// LİSTE DIŞI: ilgilenen kulüp benim kulübümden çekiciyse (ClubAppeal.Of) ve oyuncu ilk 11'ine en az SaleApproachMinFit katıyorsa teklif getirebilir. Kulüp–oyuncu çiftlerinin SaleApproachYearRoundPct yüzdesi
        /// yıl boyu (günlük olasılık SaleApproachDailyPct[0] %), kalanı yalnız transfer penceresi açıkken ve açılışından önceki SaleApproachLeadDays günde (günlük SaleApproachDailyPct[1] %) gelir.
        /// KULÜPLERE ÖNERME (OfferToClubsCommand): ilgilenen kulüpler SaleOfferToClubsDays gün içinde yanıtlar — tavanı fiyatın SaleOfferToClubsTake yüzdesini
        /// karşılıyorsa kendi açılışını (fiyatı aşmaz) teklif eder, değilse ilgilenmez; aynı oyuncu SaleOfferToClubsCooldown günde bir önerilir.
        /// ÖNCE İLGİ: listedeki ve liste dışı oyuncuda kurayı tutturan kulüp teklifini hemen getirmez — SaleInterestLeadDays gün (ilgi başına kura) önce ilgilenir (kadro listesinde Wnt rozeti), sonra teklif eder.</summary>
        [DataMember(Order = 232)] public int[] SaleInterestClubs = { 2, 5 }, SaleRounds = { 2, 4 }, SaleReplyDays = { 4, 10 }, SaleInstalmentMonths = { 6, 12 }, SaleBonusApps = { 10, 30 }, SaleApproachLeadDays = { 40, 60 }, SaleOfferToClubsDays = { 1, 5 };
        [DataMember(Order = 232)] public double[] SaleCeilingListed = { 85, 115 }, SaleCeilingUnlisted = { 110, 150 }, SaleNeedBonus = { 5, 10 }, SaleRivalBonus = { 5, 10 }, SaleOpenListed = { 60, 80 }, SaleOpenUnlisted = { 80, 100 }, SaleRaise = { 40, 70 };
        [DataMember(Order = 232)] public double[] SaleMixPct = { 55, 30, 15 }, SaleUpFrontPct = { 50, 70 }, SaleBonusPct = { 5, 15 }, SaleSellOnPct = { 10, 20 }, SaleApproachDailyPct = { 0.1, 0.4 }, SaleOfferToClubsTake = { 85, 95 };
        [DataMember(Order = 240)] public int[] SaleInterestLeadDays = { 7, 14 };
        /// <summary>DÜZ RET (Sim.SaleAi.Return; tasarım §9 "Oyuncu satışı"): teklifi reddedilen yapay zekâ kulübü SaleRejectReturnDays gün sonra (teklif ve tur başına kura) geri döner — kendi teklifi ile üst sınırı
        /// (gizli tavan; yazılmış fiyat) arasındaki farkın SaleRejectRaise yüzdesi kadar yükseltilmiş teklifle. Karşı teklife verdiği yükseltmeden (SaleRaise) küçüktür: pazarlık etmek düz retten kazançlıdır.
        /// Her geri dönüş bir yükseltme hakkı (SaleRounds) harcar; hakkı biten ya da üst sınırına gelen kulüp dönmez (SaleRebidDays beklemesi işler).</summary>
        [DataMember(Order = 241)] public int[] SaleRejectReturnDays = { 4, 10 };
        [DataMember(Order = 241)] public double[] SaleRejectRaise = { 15, 30 };
        /// <summary>SÖZLEŞME SÜRESİ (Sim.ContractAi; tasarım §9 "Sözleşme ekranı"): oyuncu kurayla ContractYearsAsk yıl ister (oyuncu + alan kulüp başına); yaşı ContractYearsOldAge ve üstü olan oyuncu
        /// ContractYearsAskOld yıl. İstediğinden kısa süreli teklifi — paketi ne olursa olsun — imzalamaz; menajer karşı teklifinde süreyi isteğine çeker. Menajer direnir: teklif art arda ContractYearsHold tur
        /// (iniş başına kura) isteğin altında kalırsa süre isteğini bir yıl indirir — görüşme başına en çok ContractYearsDrops kez, aralığının alt ucunun altına inmez. İstediğinden uzun süreyi kabul eder.</summary>
        [DataMember(Order = 242)] public int[] ContractYearsAsk = { 3, 5 }, ContractYearsAskOld = { 2, 3 }, ContractYearsHold = { 2, 3 }, ContractYearsDrops = { 1, 1 };
        [DataMember(Order = 242)] public int ContractYearsOldAge = 33;
        [DataMember(Order = 232)] public double SaleNeedFit = 2, SaleSellOnChance = 15, SaleApproachYearRoundPct = 20, SaleApproachMinFit = 0;
        [DataMember(Order = 232)] public int SaleSellOnMaxAge = 23, SaleOfferToClubsCooldown = 30;
        /// <summary>Alımın onayı (GameSession.ConfirmTransfer; tasarım §9 "Transferin onayı"): sözleşme imzalanınca para ayrılmaz ve oyuncu gelmez; TransferConfirmDays gün sonra menajere yanıt zorunlu soru gelir
        /// (ACCEPT / DELAY / CANCEL). Transfer başına TransferConfirmDelays erteleme hakkı vardır (kura); her erteleme soruyu TransferConfirmDelayDays gün öteler — iki ucu eşitse tam o kadar (7: "DELAY FOR 1 WEEK").
        /// Erteleme hakkı ve süresi satışın onayında da geçerlidir.</summary>
        [DataMember(Order = 233)] public int[] TransferConfirmDays = { 7, 10 }, TransferConfirmDelays = { 2, 3 }, TransferConfirmDelayDays = { 7, 7 };
        /// <summary>Satışın onayı (GameSession.SaleConfirmsDaily / ConfirmSale; tasarım §9 "Satışın onayı"): yapay zekâ alıcıyla bonservis anlaşılınca oyuncu gitmez — alıcı kulüple SaleTalksDays gün sözleşme görüşür;
        /// görüşme SaleTalksFailPct % olasılıkla (satış başına aralıktan kura) anlaşmasız biter: satış düşer, oyuncu kalır. Anlaşırsa satan menajere yanıt zorunlu soru gelir (ACCEPT / DELAY / CANCEL);
        /// erteleme hakkı ve süresi alımınkiyle aynıdır (TransferConfirmDelays, TransferConfirmDelayDays).</summary>
        [DataMember(Order = 246)] public int[] SaleTalksDays = { 3, 4 };
        [DataMember(Order = 246)] public double[] SaleTalksFailPct = { 7, 13 };
        /// <summary>Enjeksiyonla oynatma (Sim.Injuries.InjectionMatch; tasarım §9 "Sakatlıklar"): insan kulübünün sakat oyuncusu, kulübün sıradaki resmî maçında InjuryInjectionPct olasılıkla
        /// (ağırlık sırasıyla: çok hafif · hafif · orta · ağır — orta ve ağırda 0: hak yok; oyuncu + maç + sakatlık başına kura) enjeksiyonla oynayabilir; sakatlık başına tek iğne. O maçta oynarsa maç biter bitmez sakatlığı InjuryInjectionExtraDays gün uzar
        /// (süre sınıfının penceresini aşarsa sınıf büyür).</summary>
        [DataMember(Order = 234)] public double[] InjuryInjectionPct = { 25, 25, 0, 0 };
        [DataMember(Order = 234)] public int[] InjuryInjectionExtraDays = { 7, 21 };
        /// <summary>Bağırış (MatchSim.ApplyShout / AiShout; Motor §18.7, §19.5). MatchShoutSurprisePct: bağırışın beklenmedik karşılanma olasılığı (%) — tepki bir kademe kayar
        /// (yerinde → nötr; nötr → yarı yarıya yerinde / ters; ters → nötr; tepkisiz değişmez); insan ve yapay zekâ için ortak. AiShoutPick: yapay zekâ menajerin skor durumuna göre kurduğu
        /// bağırış listesinden seçim ağırlıkları (sıraya göre; listede olduğu kadarı kullanılır) — menajer bağırışın nasıl karşılanacağını bilmez.</summary>
        [DataMember(Order = 235)] public double MatchShoutSurprisePct = 10;
        [DataMember(Order = 235)] public double[] AiShoutPick = { 60, 25, 15, 10 };
        /// <summary>Gelen kutusu (GameSession.PruneInbox; tasarım §11 "Inbox"): kutuda son InboxKeepMonths ayın mesajları kalır, eskileri gün ilerleyince silinir (yanıt bekleyen soru kalır). 0: silinmez.</summary>
        [DataMember(Order = 236)] public int InboxKeepMonths = 3;
        /// <summary>Korner dizilişi (MatchSim.SetPieceMarks; Motor "Duran top savunması"). MatchCornerMarkDepth: kornerde kale çizgisine bu kadar m içindeki rakip adam adama tutulur (ceza sahasına çıkanlar; geride kalan
        /// rakip tutulmaz). MatchCornerPostDepth / MatchCornerPostInside: savunmanın bekleri direklerde bekler (sol bek sol direk, sağ bek sağ direk) — kale çizgisinin önünde ve direğin içinde kaç m (korner başına kura;
        /// MatchCornerPostDepth boşsa direkte adam yok). MatchCornerKeeperSide: yakın direkte bek varken kaleci kale ortasından yana en çok bu kadar m açılır (direkteki adamla üst üste durmaz). MatchCornerBackDepth / MatchCornerBackWide: hücumun geride kalan bekleri kale çizgisine ve orta eksene kaç m uzakta durur (korner başına kura; boşsa takım şeklinde kalırlar).</summary>
        [DataMember(Order = 237)] public double MatchCornerMarkDepth = 22, MatchCornerKeeperSide = 0.5;
        [DataMember(Order = 237)] public double[] MatchCornerPostDepth = { 0.5, 1.2 }, MatchCornerPostInside = { 0.2, 0.6 }, MatchCornerBackDepth = { 28, 34 }, MatchCornerBackWide = { 15, 20 };
        /// <summary>Sahipsiz topun yuvarlanması ve kalecinin uzun topa çıkışı (MatchSim; Motor "Top" ve "Kaleci"). MatchBallRollDecel: yerdeki sahipsiz top saniyede bu kadar m/sn yavaşlar (top başına kura; × top hızı çarpanı²) —
        /// top aniden durmaz, yuvarlanarak yavaşlar. MatchLoftedLandKeep: havadan gelen top yere inince yatay hızının bu payını korur (kura). MatchLooseLeadMax: sahipsiz topu kovalayan topun en çok bu kadar sn sonraki yerine koşar.
        /// MatchKeeperUpfield / From / Span: kaleci top kalesine From m içindeyken çizgisindedir (1,5 m), top uzaklaştıkça öne çıkar — Span m sonra en çok 1,5 + Upfield m (arkaya atılan topa yetişebilsin).
        /// MatchKeeperSweepRange / Wide: kaleci, kale çizgisine bu kadar m (+ savunma hattı payı) ve orta eksene bu kadar m içine inecek / orada yuvarlanan uzun topa çıkabilir (0: çıkmaz). MatchKeeperSweepWill: yetişeceğini
        /// düşündüğünde çıkma olasılığı (top başına kura). MatchKeeperSweepError: rakibin varış süresini tahmin ederken yaptığı hata (sn, ± kurayla; sezgisi iyi kalecide küçülür) — hata yüzünden bazen boşa çıkar, bazen yerinde kalır.
        /// Topa kendisinden önce varacak saha oyuncusu arkadaşı varsa kaleci çıkmaz (top arkadaşının; yakın çıkışta da uzun topta da). MatchKeeperRecoverSprint: yerinden bu kadar m uzakta kalan kaleci kalesine koşarak döner.</summary>
        [DataMember(Order = 238)] public double[] MatchBallRollDecel = { 1.6, 2.2 }, MatchLoftedLandKeep = { 0.47, 0.62 }, MatchKeeperSweepWill = { 0.5, 0.8 }, MatchKeeperSweepError = { 0.0, 1.0 };
        [DataMember(Order = 238)] public double MatchKeeperSweepRange = 38, MatchKeeperSweepWide = 24, MatchKeeperUpfield = 12, MatchKeeperUpfieldFrom = 35, MatchKeeperUpfieldSpan = 40, MatchKeeperRecoverSprint = 6, MatchLooseLeadMax = 2.0;
        /// <summary>SAKİN TEMPO ve SAKİN KURULUM (MatchSim.Move / Gain; Motor "Hareket"): herkes her an koşmaz. Oyuncunun CANLILIĞI (0–1) = en büyüğü: topa yakınlık (MatchCalmNear m içinde 1, MatchCalmFar m'den uzakta 0) ·
        /// oyunun evresi (hücumda top MatchCalmAtt[0] m'de 0, [1] m'den ileride 1 — DM / kanat bek × MatchCalmBackK[0], defans × [1]; savunmada top MatchCalmDef[1] m'den uzakta 0, [0] m'den yakında 1) ·
        /// kontra (topa sahip takım geçişteyken: hücumun ileri oyuncuları ve savunmanın gerisi 1, savunmanın ilerideki oyuncuları en az 0,5). Şekil oyuncusunun tempo tavanı MatchCalmPace, tabanı MatchCalmFloor (azami hızın payı; canlılıkla 0,80 / 0,30'a çıkar);
        /// hedefi MatchCalmIdleOut m uzaklaşana kadar yürür, MatchCalmIdleIn m yaklaşınca durur; savunan hat (satır ≥ 3) top MatchCalmLineDist m içindeyken hep canlıdır. Koşu istenmiş oyuncunun (destek, bindirme, markaj) temposu MatchCalmRun … 1. MatchCalmCarry: kendi yarı sahasında
        /// MatchBuildUpFree m içinde rakip yokken topu tutanın sürüş temposu tavanı; MatchBuildUpHold: aynı durumda topu alanın karar süresi çarpanı (kura). MatchEnergyCostK: koşulan metrenin enerji maliyeti çarpanı —
        /// az koşan oyuncu maçı aynı yorgunlukla bitirsin diye (duran top süreleriyle — MatchDead* — birlikte ayarlı: lig ölçüsünde maç sonu enerjisi 40).</summary>
        [DataMember(Order = 239)] public double MatchCalmNear = 8, MatchCalmFar = 20, MatchCalmPace = 0.18, MatchCalmFloor = 0.10, MatchCalmRun = 0.35;
        [DataMember(Order = 239)] public double MatchCalmIdleOut = 6.0, MatchCalmIdleIn = 2.0, MatchCalmLineDist = 15, MatchCalmCarry = 0.55, MatchBuildUpFree = 10, MatchEnergyCostK = 1.88;
        [DataMember(Order = 239)] public double[] MatchCalmAtt = { 55, 80 }, MatchCalmDef = { 30, 55 }, MatchCalmBackK = { 0.4, 0.2 }, MatchBuildUpHold = { 1.5, 2.5 };
        [DataMember(Order = 228)] public double[] JoinPlayingTime = { 8, 15 }, JoinUnhappy = { 10, 20 }, JoinVeteran = { 0.6, 0.8 }, JoinWagePremium = { 1, 2 }, JoinInterestBands = { 75, 40, 10 };
        [DataMember(Order = 200)] public int MoraleBigMargin = 3, MoraleTableBottomSpots = 4, MoraleTableLowSpots = 2, MoraleTableTopSpots = 4, MoraleLossStreakFrom = 3;
        [DataMember(Order = 200)] public int MoraleMinMinutes = 20, MoraleBenchRunFrom = 3, MoraleBenchAgeFrom = 22, MoraleRelaxDays = 3;
        [DataMember(Order = 200)] public double MoraleRatingHighFrom = 7.5, MoraleRatingGoodFrom = 7.0, MoraleRatingLowTo = 6.2;
        [DataMember(Order = 200)] public double[] MoraleFactorMin = { 0.948, 0.9675, 0.9805, 0.987, 1.00, 1.013 }, MoraleFactorMax = { 0.974, 0.9935, 1.0065, 1.013, 1.026, 1.039 };
        [DataMember(Order = 200)] public double[] MoraleMoodMin = { -0.13, -0.10, -0.05, 0.00, 0.10, 0.24 }, MoraleMoodMax = { -0.01, 0.00, 0.05, 0.10, 0.20, 0.36 };
        /// <summary>Taşınan sakatlık ağırlaşır: çok hafif / hafif sakatlıkla OYNAMAYI SÜRDÜREN oyuncunun sakatlığı sahada kaldıkça ağırlaşabilir — sahada geçen her 45 sn için binde MatchInjuryWorsenMinorPerMille (çok hafif) /
        /// MatchInjuryWorsenLightPerMille (hafif); ağırlaşınca orta, %MatchInjuryWorsenSeriousPct ile ağır olur ve oyuncu oyundan çıkar (insan takımında yeri boş kalır, menajer yedek sokar). 2,0 / 6,0: sakatlıktan sonra
        /// 30 dk oynayan çok hafif ≈ %8, hafif ≈ %21; 45 dk ≈ %11 / %30; 60 dk ≈ %15 / %38. 0: kapalı.</summary>
        [DataMember(Order = 191)] public double MatchInjuryWorsenMinorPerMille = 2.0, MatchInjuryWorsenLightPerMille = 6.0, MatchInjuryWorsenSeriousPct = 25;
        /// <summary>Ofsayt — pas oynanır, bayrak sonra kalkar: pas anında hattın ötesindeki alıcı işaretlenir, topla buluşunca (ya da topa oynayacakken) düdük çalar ve rakip, alıcının pas anındaki yerinden serbest vuruş kullanır;
        /// top ona ulaşmazsa (rakip keser, kaleci toplar, aut) oyun sürer. Ofsayt kılpayıdır: MatchOffsideMaxMargin = alıcının hattın ötesinde olabileceği en büyük pay (m) — daha ötedeki arkadaşa pas verilmez (bariz ofsayt olmaz).
        /// Erken koşu ve savunmanın öne çıkışı pas öncesi hareket hedeflerini etkiler. MatchOffsideNudge eski ayar dosyaları için saklanır, konum kaydırmaz.
        /// Geç bayrak: ofsayttaki oyuncu topla gol bölgesinde (rakip kaleye MatchOffsideLateZone m içinde) buluşursa %MatchOffsideLatePct ile bayrak hemen kalkmaz — oyuncu topu alır, atak MatchOffsideLateSeconds sn'ye kadar sürer:
        /// gol olursa top ağlara gider, sonra düdük (gol iptal); top başka türlü ölürse ya da süre dolarsa ofsayt o zaman çalınır; rakip topu kaparsa oyun sürer.
        /// MatchOffsideEarly = 7 varsayılan koşu zamanlaması ölçeğidir.</summary>
        [DataMember(Order = 190)] public double MatchOffsideNudge = 2.5, MatchOffsideMaxMargin = 1.5, MatchOffsideEarly = 7.0, MatchOffsideStepUp = 1.75, MatchOffsideLatePct = 15, MatchOffsideLateSeconds = 4, MatchOffsideLateZone = 35;
        /// <summary>Geçiş (kontra) talimatı: geçişte 25 m+ ileri pasın faydası × (1 + MatchCounterOutlet × (C − 0,5) × 2); geçişte ileri pasın sapması × (1 + MatchCounterPassErr × (C − 0,5)⁺ × 2).</summary>
        [DataMember(Order = 130)] public double MatchCounterOutlet = 0.6, MatchCounterPassErr = 0.25;
        /// <summary>Erken orta sapması: MatchEarlyCrossFrom (74 m) gerisinden açılan ortanın sapma σ'sı × (1 + MatchEarlyCrossErr × (74 − x)) — 0,05: 68 m'den ×1,3, 63 m'den ×1,55 (uzun uçuş isabetsiz; Hit early crosses hacim getirir, kalite değil).</summary>
        [DataMember(Order = 131)] public double MatchEarlyCrossErr = 0.05, MatchEarlyCrossFrom = 74;
        /// <summary>Hücum odağı alanında ileri çıkma payı (m) ve sürüş tercihi. MatchFocusMark, savunmacının aynı koridordaki pas seçeneğini okuyarak markaj erişimini ve yakınlığını artırabileceği üst sınırdır.</summary>
        [DataMember(Order = 132)] public double MatchFocusForward = 5, MatchFocusCarry = 0.15, MatchFocusMark = 0.30;
        /// <summary>Pas alımı (Pass reception; R 0 ayağa … 1 boşluğa): ara pas sapması × (1 + MatchReceptionErr × (R − 0,5) × 2), normal pas sapması ve aceleci pas olasılığı × (1 + ½ MatchReceptionErr × (R − 0,5) × 2).
        /// MatchReceptionSqueeze: rakip savunma hattı ve bloğu bu × (0,5 − R) × 2 m kayar (ayağa oynayana karşı yukarı, boşluğa oynayana karşı geri) — 0 (kapalı): 3 m'de talimatın işaretini ters çeviriyordu (ayağa oynayanın kurulumu baskıya giriyor, boşluğa oynayan derin hatta ara pas bulamıyordu).</summary>
        [DataMember(Order = 133)] public double MatchReceptionErr = 0.5, MatchReceptionSqueeze = 0;
        /// <summary>Uzaktan şut (Shots from distance; L 0 Discourage … 1 Encourage): rakip savunma hattı ve bloğu bu × (L − 0,5) × 2 m kayar — Encourage'a karşı yukarı (şutçu kapatılır), Discourage'a karşı derin ("allows other team to sit deeper").</summary>
        [DataMember(Order = 134)] public double MatchLongShotSit = 1;
        /// <summary>Karşı pres yeterli adam ister ("requires enough nearby players"): top kaybında topa MatchCpNearbyRange m içinde en az MatchCpNearby saha oyuncusu yoksa karşı pres payı (tetik, ikinci presçi, hemen müdahale) düşer, takım şekle döner. 0 = kapalı.</summary>
        [DataMember(Order = 135)] public int MatchCpNearby = 2; [DataMember(Order = 136)] public double MatchCpNearbyRange = 20;
        /// <summary>Regroup (savunma geçişi < 0,5): top kaybından sonraki 4 sn savunma hattı ve blok bu × (0,5 − CounterPress) × 2 m daha derin kurulur (Regroup 0,1'de 2,4 m) — şekle çekilir, kontraya karşı korur.</summary>
        [DataMember(Order = 137)] public double MatchRegroupDrop = 6;
        /// <summary>Savunma hattı talimatı: hatlar arası boşluk × (1 − MatchLineCompact × (Line − 0,5) × 2) (Much higher ×0,8 sıkışır, Much lower ×1,2 önde alan); kaleci çıkış menzili 20 + MatchLineSweep × (Line − 0,5) × 2 m (Much higher 28, Much lower 12).</summary>
        [DataMember(Order = 138)] public double MatchLineCompact = 0.2, MatchLineSweep = 8;
        /// <summary>Yüksek savunma hattında erken çıkış riski. Yalnız pas öncesi koşu hedefine uygulanır.</summary>
        [DataMember(Order = 139)] public double MatchLineOffside = 0.6;
        /// <summary>Savunma hattı pres tetiğine: kendi yarıda tetik + MatchLineTrigger × (Line − 0,5) × 2 m (Much higher +4, Much lower −4) — yüksek hat sıkı blokla basar.</summary>
        [DataMember(Order = 140)] public double MatchLineTrigger = 4;
        /// <summary>Markaj talimatı: markajlı alıcıya (rakip 1,8 m içinde) giden pasın sapması × (1 + MatchMarkRecvErr × (Mark − 0,5) × 2) — Man-to-man ×1,48, Zonal ×0,52.</summary>
        [DataMember(Order = 141)] public double MatchMarkRecvErr = 0.6;
        /// <summary>Zayıf markajcının adamını kaçırması: markaj noktasına kişisel sapma × MatchMarkSlop × (1 − Marking/20) × (0,5 + Mark) m (Marking 8 + Man-to-man ≈ 1,7 m, Marking 18 ≈ 0,3 m; Zonal'da yarısı).</summary>
        [DataMember(Order = 142)] public double MatchMarkSlop = 2.0;
        /// <summary>Taç atışı menzili (m) × (0,8 + 0,4 × Strength/20): 16–24 m; adres bu menzildeki en iyi arkadaş (serbest, ileride, içeride).</summary>
        [DataMember(Order = 143)] public double MatchThrowRange = 20;
        /// <summary>Bu uzaklıktan (m) kısa taç varışta hava düellosu değil kontroldür (ayağa / göğse); uzun taç ceza sahasına kafa topu gibi çözülür.</summary>
        [DataMember(Order = 144)] public double MatchThrowAerialFrom = 15;
        /// <summary>Kanattaki (|y − 34| > 10) savunmacı baskı altında (rakip 3 m'de) ya da kendi 40 m'sinde uzaklaştırırken topu bu olasılıkla taça çıkarır (rakibin tacı).</summary>
        [DataMember(Order = 145)] public double MatchClearTouch = 0.8;
        /// <summary>Çizgi dibi: taç çizgisine bu kadar (m) yakın ikili mücadelede top taça çıkabilir.</summary>
        [DataMember(Order = 146)] public double MatchTouchZone = 5;
        /// <summary>Çizgi dibindeki mücadelede (kazanan savunmacı; kendi ceza sahası dışında) topun taça çıkma olasılığı; %65 savunmacıdan (hücum edenin tacı), %35 hücumcudan.</summary>
        [DataMember(Order = 147)] public double MatchDuelTouch = 0.7;
        /// <summary>Orta bloğu: ortacının 1,8 m içindeki öndeki savunmacı ortayı bu olasılık × (0,6 + 0,8 × Defend/20) ile gövdesine alır; top kale çizgisinden çıkar (korner — MatchCrossBlockCorner) ya da çizgiye doğru seker (çizgi dibinden taç).</summary>
        [DataMember(Order = 148)] public double MatchCrossBlock = 0.25;
        /// <summary>KESİLEN ORTADAN KORNER (MatchSim.Cross / CrossBlockBehind; karar): kesilen ortanın bir payı savunmacıdan havalanıp kale çizgisinin arkasına düşer (korner). Pay ortacının kale çizgisine
        /// uzaklığına bağlıdır: MatchCrossBlockCornerDist[0] m ve yakınında MatchCrossBlockCorner[0], [1] m ve ötesinde MatchCrossBlockCorner[1] (arası doğrusal); kalanı çizgiye doğru seker (taç / sahipsiz top).
        /// Maç başına korner sayısı buradan ayarlanır (hedef 10). Ölçü (200 maç): maçta 3,2 orta kesilir — çizgiye 12 m'den yakın 0,4 · 12–18 m 0,7 · 18–25 m 1,2 · 25 m+ 0,8.</summary>
        [DataMember(Order = 319)] public double[] MatchCrossBlockCorner = { 0.90, 0.20 }, MatchCrossBlockCornerDist = { 8, 30 };
        /// <summary>KALE ARKASINA UZAKLAŞTIRMA (MatchSim.Clearance): savunmacı topu kendi kale çizgisinin arkasına uzaklaştırır (korner) — kale çizgisine 12 m içinde [0], 12–18 m'de [1] olasılıkla.
        /// Kornerlerin yarısından çoğu buradan gelir; maç başına korner sayısı (hedef 10) bununla ve MatchCrossBlockCorner ile ayarlanır.</summary>
        [DataMember(Order = 321)] public double[] MatchClearBehind = { 0.36, 0.14 };
        /// <summary>Çizgi dibindeki alıcıya yerden pasın adresi çizgiden en az bu kadar (m) içeride (havadan iki katı); sapan pas taça çıkar.</summary>
        [DataMember(Order = 149)] public double MatchPassInset = 1.5;
        /// <summary>Eski yapılandırmalarda saklı alan. Pasın çıkıp çıkmayacağını artık yörünge belirler.</summary>
        [DataMember(Order = 150)] public double MatchLinePassOut = 0.3;
        /// <summary>Serbest koşu: topla süren oyuncu bu çizgiden (takım bakışı, m) ileride ve önü açıkken kovalayan olmasa da hızlanır (sprint, sürüş çarpanı +0,15).</summary>
        [DataMember(Order = 151)] public double MatchFreeRunFrom = 50;
        /// <summary>Serbest koşu için önün açık sayıldığı mesafe (koşu yönünde m; ±4 m içinde rakip yok).</summary>
        [DataMember(Order = 152)] public double MatchFreeRunOpen = 12;
        /// <summary>Serbest koşuda sürüş çarpanına eklenen pay (topu önüne atar; normal hızlanmada 0,15, en çok 0,95 — serbest koşuda en çok 1,0: tam hız).</summary>
        [DataMember(Order = 153)] public double MatchFreeRunDribble = 0.22;
        /// <summary>Kovalama kuralı: 1 = yeni geçilmiş (çalım / müdahale kaybı, 0,5 sn payla) presçi dönüp peşinden gelir (iç omuz; örtmeye ya da öne koşmaz); 0 = geçilen de hemen örtme koşusuna / öne geçer.</summary>
        [DataMember(Order = 154)] public double MatchChaseBehind = 1;
        /// <summary>1 = topu tutana 3 m içindeki savunmacının yolu onun gövdesinden (1,3 m) geçiyorsa hedefi kendi yanındaki omuz noktasına çekilir (dolanma yok); 0 = kapalı (gövde engeli teğetten kaydırır).</summary>
        [DataMember(Order = 155)] public double MatchNoPathThrough = 1;
        /// <summary>Geçilen savunmacının sürücüyü peşinden kovaladığı süre (sn; geçilmiş sayıldığı sürenin üstüne): bu sürede başka role geçip sürücünün önüne / etrafından koşmaz.</summary>
        [DataMember(Order = 156)] public double MatchFollowTime = 2.0;
        /// <summary>Yorgunluk: dakika başına enerji kaybı (Stamina 20 → ×0,7, 1 → ×1,27; pres ×1,3'e kadar).</summary>
        [DataMember(Order = 87)] public double MatchFatiguePerMinute = 0.42;
        /// <summary>Adım süreleri (saniye): kurma, ilerleme, yaratma, şut/sonrası, duran top; tempo 1 → ×0,65, tempo 0 → ×1,35.</summary>
        [DataMember(Order = 88)] public double[] MatchStepSeconds = { 14, 11, 9, 12, 16 };

        /// <summary>DataContract okuma alan başlangıç değerlerini çalıştırmaz; dosyada olmayan alanlar 0 kalmasın diye önce varsayılanlar kopyalanır.</summary>
        [OnDeserializing]
        private void OnDeserializing(StreamingContext _)
        {
            var d = new GameConfig();
            foreach (var f in typeof(GameConfig).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
                if (!f.IsStatic && !f.IsLiteral) f.SetValue(this, f.GetValue(d));
        }

        /// <summary>Yüklü ayar (Load çağrılmadıysa varsayılanlar).</summary>
        public static GameConfig Current { get; private set; } = new GameConfig();

        /// <summary>OYUNUN KÜLTÜRÜ (karar): bilgisayarın bölge ayarı ne olursa olsun sayılar ve tarihler hep aynı yazılır — ondalık ayırıcı NOKTA (6.9, 0.85), binlik VİRGÜL (23,420), gün / ay adları İngilizce,
        /// büyük harf dönüşümü Türkçe "İ" üretmez. en-GB (arayüzün dili, UIShell.UiCulture) kullanıcı değişikliksiz (GetCultureInfo). Ana iş parçacığına ve sonradan açılan bütün iş parçacıklarına (gün sonu maçları,
        /// ağ) uygulanır; oyun başlarken bir kez çağrılır (Unity: GameBootstrap, sahne yüklenmeden; konsol: Main). Eskiden ondalık ayırıcısı virgül olan bilgisayarda bütün ondalıklar "6,9" çıkıyordu.
        /// (Okuma — CSV, JSON, para kutusu — zaten kültürden bağımsızdır.)</summary>
        public static readonly System.Globalization.CultureInfo Culture = System.Globalization.CultureInfo.GetCultureInfo("en-GB");
        public static void ApplyCulture()
        {
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = Culture;
            System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = Culture;
            System.Threading.Thread.CurrentThread.CurrentCulture = Culture;
            System.Threading.Thread.CurrentThread.CurrentUICulture = Culture;
        }

        /// <summary>Dosyadan yükler; yoksa varsayılanları kullanır ve (writeDefaultIfMissing) dosyayı yazar ki düzenlenebilsin. Yüklenen kaynağı döner.</summary>
        public static string Load(string path, bool writeDefaultIfMissing = true)
        {
            try
            {
                if (File.Exists(path))
                {
                    var ser = new DataContractJsonSerializer(typeof(GameConfig));
                    using (var fs = File.OpenRead(path)) Current = (GameConfig)ser.ReadObject(fs) ?? new GameConfig();
                    // Dosyada olmayan (sonradan eklenen) alanlar varsayılanla kaldı (OnDeserializing); dosyaya eklensin ki düzenlenebilsin
                    string json = File.ReadAllText(path);
                    var missing = new System.Collections.Generic.List<string>();
                    foreach (var f in typeof(GameConfig).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public))
                        if (Attribute.IsDefined(f, typeof(DataMemberAttribute)) && json.IndexOf("\"" + f.Name + "\"", StringComparison.Ordinal) < 0) missing.Add(f.Name);
                    if (missing.Count > 0) { Save(path); return path + " (eksik alanlar varsayılanla eklendi: " + string.Join(", ", missing) + ")"; }
                    return path;
                }
                Current = new GameConfig();
                if (writeDefaultIfMissing) Save(path);
                return "varsayılan (dosya yoktu" + (writeDefaultIfMissing ? ", yazıldı: " + path : "") + ")";
            }
            catch (Exception ex)
            {
                Current = new GameConfig();
                return "varsayılan (okunamadı: " + ex.Message + ")";
            }
        }

        /// <summary>Ayarları JSON metni olarak verir (ağda host'tan istemcilere gönderilir — herkes aynı ayarla hesaplasın).</summary>
        public static string ToJson()
        {
            var ser = new DataContractJsonSerializer(typeof(GameConfig));
            using var ms = new MemoryStream();
            ser.WriteObject(ms, Current);
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        /// <summary>JSON metninden yükler (ağda istemci tarafı). Boş/bozuksa dokunmaz, false döner.</summary>
        public static bool LoadJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return false;
            try
            {
                var ser = new DataContractJsonSerializer(typeof(GameConfig));
                using var ms = new MemoryStream(Encoding.UTF8.GetBytes(json));
                var c = (GameConfig)ser.ReadObject(ms);
                if (c == null) return false;
                Current = c; return true;
            }
            catch { return false; }
        }

        public static void Save(string path)
        {
            var ser = new DataContractJsonSerializer(typeof(GameConfig));
            using var ms = new MemoryStream();
            using (var w = JsonReaderWriterFactory.CreateJsonWriter(ms, Encoding.UTF8, true, true, "  ")) { ser.WriteObject(w, Current); w.Flush(); }
            File.WriteAllText(path, Encoding.UTF8.GetString(ms.ToArray()), new UTF8Encoding(false));
        }

        public override string ToString() =>
            $"transfer bütçesi {Money.Format(StartingBudget)} + personel bütçesi {Money.Format(StaffBudgetDefault)}/yıl ({Money.Format(StaffBudgetMin)}–{Money.Format(StaffBudgetMax)}); teknik ekip en çok {StaffCoachMax} koç + {StaffScoutMax} scout";
    }
}
