# SuperLig — Finans: bütçe, kasa, gelir ve gider kalemleri, stad ve seyirci

Bu belge kulüp finansının tamamını anlatır: kuruluş bütçesi ve dağılımı, tek kasa ve defter, kredi, her gelir ve gider kalemi (gerçek hayattaki karşılığı, oyunda nasıl hesaplandığı, ne zaman deftere yazıldığı, tutarın nereden geldiği), stad, bilet fiyatları ve seyirci modeli, aylık finans raporu ve FINANCES sayfası. Ana tasarım belgesi finansı burada bırakır, yalnızca bu belgeye başvurur. Bütün tutarlar € ve `GameConfig.json`'dan ayarlanabilir (`GameConfig.Income* / Expense*` ve aşağıda adı geçen düğmeler); kod yerleri `Sim.Finance`, `Sim.Attendance`, `Sim.SeasonTickets`, `Commands.GameSession`, `Model.Finance`, `Model.Budget`, `Model.Stadium`, `Data.StadiumData` ve arayüzde `FinancesPage`'dir.

## 1. Kuruluş bütçesi ve dağılım

Oyunun en başında, draft'tan önce, her menajer herkese eşit verilen **€800M** başlangıç bütçesini beş slider ile dağıtır. En üstte **Transfer budget** vardır: tek kasa, bonservisler ve oyuncu maaşları sezon boyunca buradan ödenir. Altında dört yatırım kalemi vardır; her slider kendi alt–üst sınırında ve kalan para elverdiği kadar oynar, dağıtılmayan kalan onayda transfer bütçesine eklenir. Tesis, scouting, coaching ve U21 ekranda **"(initial investment)"** notuyla yazılır (`BudgetItemRule.Note / Label`): toplamları kuruluş yatırımıdır, gider sayılmaz; tesis, scouting ve coaching'in aylık işletme gideri yatırımın bir yüzdesidir, U21'inki akademideki gençlerin maaşıdır (§5.4–5.7). Nakit rezervi ve ayrı maaş fonu yoktur (iki zarf arası aktarım hesabı oyunu gereksiz karmaşıklaştırıyordu). Dağılım sezonluktur; sonraki sezon başında yeniden yapılır.

| Kalem | Ne alır | Sınır (€; varsayılan) | Etkisi |
|---|---|---|---|
| **Tesisler (initial investment)** | Antrenman tesisi seviyesi (1–5) | €10M – €40M (€25M) | Gelişim hızı, sakatlık riski, kondisyon toparlama; aylık bakım gideri yatırımın %2'si |
| **Scouting (initial investment)** | Scout seviyesi 1–5 | €10M – €30M (€20M) | Aylık scout ekibi gideri yatırımın %1,5'i. Yalnızca belirsizlik: sezonda listedeki tanınmayan oyuncuların aralık genişliği; tam rapor sonrası scout tahmininin isabeti; ileride scout raporu hızı. Draft listesinin içeriğine etkisi YOKTUR (herkese aynı karışım) |
| **Coaching (initial investment)** | Coach kalitesi | €15M – €40M (€30M) | Antrenman verimi; aylık teknik ekip maaşı yatırımın %6'sı |
| **U21 (initial investment)** | U21 kadrosunun seviyesi | €10M – €35M (€25M) | Draft kapanışında kurulan 25 kişilik U21'in seviyesi; gençlerin maaşı bu bütçeden |
| **Transfer budget** | Bonservis + maaşlar (tek kasa) | ≥ toplamın %20'si = €160M (varsayılan €700M) | Draft, açık artırma, sezon içi transferler, aylık maaşlar |

Dört kalem en çok €145M eder (varsayılan €100M); transfer kasası her durumda ≥ €655M kalır. Kalem sınırları € olarak kodlanmıştır (`GameConfig`: FacilitiesMin/Max/Default …); scout seviyesi scout bütçesinin €10M → 1, €30M → 5 arasındaki konumundan, U21 seviyesi U21 bütçesinin €10M → 0, €35M → 1 konumundan hesaplanır. Kurulum ekranında her slider'ın altında yalnızca alt–üst sınır ve toplamın yüzdesi yazar ("€10M – €40M (1.2% – 4.7%)"); kalem açıklaması satırın ipucundadır. Slider adımı €0,5M; altta yığılmış renkli bir çubuk (dört kalem kendi renginde, dağıtılmayan gri, transfer yeşil) ve canlı "TRANSFER BUDGET: €X" görünür. Stad genişleme bu sezon yoktur; assistant manager bütçede değildir, ayrıca seçilecektir.

## 2. Tek kasa ve defter

Her kulübün bir kasası vardır (`Club.TransferBudget`, ekranda **Transfer budget**): bonservisler, sezon içi maaşlar, scout görevleri, kredi faizi buradan ödenir; bütün gelirler (bilet, kombine, maç günü, forma, sponsor, TV, oyuncu satışı) buraya girer. Tesis, scout, coach ve U21 payı sezon başında kasadan çıkar; kalan transfer bütçesi kasadır. Bonservis ödenince kasa düşer (sezon içi teklifte anlaşma günü transfer bütçesinden ayrılır, oyuncunun katıldığı gün bakiyeden çıkar ve satan kulübe geçer); maaşlar her ayın 1'inde kadronun yıllık toplamının 1/12'si kadar düşer (§5.1). Her imzada tek şart vardır: bonservis + oyuncunun sezon sonuna kadarki maaşı ≤ kasa − mevcut kadronun sezon sonuna kadarki maaş taahhüdü; böylece kasa maaşları ödeyemeyecek duruma düşmez. Sezon sonu artan para yeni sezon bütçesine katılır.

**Kuruluş parası gider değildir.** Oyunun başında kadroyu kuran draft bonservisleri ve yatırım kalemlerinin toplamı start-up parasıdır: gider sekmesine, kâr/zarara ve sezon toplamlarına girmez. Draft bonservisleri deftere **Start-up Signings** kasa hareketi olarak yazılır (kasa grafiği için; §6), yatırım kalemlerinin toplamı hiç yazılmaz — dağılım BUDGETS kutusunda görünür. Gider sekmesine bu kalemlerin **aylık işletme payı** girer: her ayın 1'inde coaching yatırımının %6'sı, tesis yatırımının %2'si, scouting yatırımının %1,5'i, U21 için U21 kadrosunun maaşının 1/12'si (§5.4–5.7); bu satırlar kasayı oynatmaz (para dağılımda çıkmıştır; `FinanceEntry.Cash = false`).

Her hareket **finans defterine** satır olarak yazılır (`Club.Ledger`, `Model.FinanceEntry`: tarih, kalem, varsa yarışma, tutar, kısa not, kasayı oynatıp oynatmadığı). Gelirler artı, giderler eksi tutarlıdır ve kasa her satırla birlikte hareket eder (`Sim.Finance.Book`); kredi anaparası ve kuruluş bonservisleri kasayı oynatır ama gelir ya da gider değildir (ayrı tür, §6). FINANCES › Summary, Income ve Expenditure sekmeleri yalnızca bu satırları toplar: aylık rakam = o ayın satırlarının toplamı; bu ay / bu sezon = ilgili tarih aralığındaki satırlar; kasa grafiği = bugünkü kasadan sonraki ayların kasayı oynatan hareketleri geriye düşülerek. Günlük akış `GameSession.AdvanceDay → Sim.Finance.Daily`'dir (lig kulüpleri id sırasıyla; tutarlar sabit, akış deterministik). Yapay zekâ kulüpleri de aynı akışı alır (ileride transfer güçleri için). Defter kayıtta ve ağ anlık görüntüsünde taşınır.

## 3. Kredi

Her menajer başlangıç bütçesinin en çok **%10'u** (€80M) kadar kredi alabilir. Kredi oyunun **her anında** FINANCES › Debt and Loans sayfasından alınır ve geri ödenir (§9); draft'ta her açık artırmadan önce de aynı soru sorulur (ana tasarım belgesi, draft akışı). İkisi aynı toplam limiti kullanır; alınan para anında kasaya (transfer bütçesine) girer, geri ödeme kasadan yapılır (anapara ve kasadaki para kadar). Anapara hareketleri deftere Loan Taken / Loan Repaid kasa hareketi olarak yazılır (§6). Faiz aylık **%0,5**'tir: her ayın 1'inde kalan anapara üzerinden kasadan düşer (§5.10), gelen kutusuna "Loan interest" mesajı gelir, günlüğe yazılır; kasa eksiye düşebilir. Kredi limiti ve faiz `GameConfig.json`'dadır (`LoanMaxPct`, `LoanInterestMonthlyPct`).

## 4. Gelirler

### 4.1 Gate Receipts — bilet geliri

Ev maçında satılan **maç biletlerinin** parası (kombine parası sezon başında alınmıştır, §4.3). Stadın sekiz bölümü için ayrı ayrı: **(seyirci − kombineli) × bölümün bilet fiyatı**, toplamı maçın bilet geliridir (`Match.Gate`). Seyirci sayısı maç gününün başında kesinleşir; talep modeli §7.3'tedir. Deplasman maçında bilet geliri yoktur (ev sahibinindir). FA Cup yarı final ve finalinde (Wembley, tarafsız saha) hasılat iki kulübe yarı yarıya yazılır, ikisi de yol gideri öder. Defter notunda rakip ve seyirci sayısı yazar. Lig maçında kombineli koltuklar (≈ 25.000) çıktıktan sonra kalan koltuklar olağan dolulukla ≈ €1,4–1,6M maç bileti getirir (stad ≈ 47.000 dolar); kupa ve Avrupa maçında bütün stad satılır, ≈ €2–2,6M. Sezonda maç bileti ≈ €40–45M + kombine ≈ €25M. Fiyatlar FINANCES › Tickets'tan maçtan maça değiştirilir (§7.2); değişiklik sonraki ev maçından geçerlidir.

### 4.2 Match Day Income — maç günü geliri

Maç günü stadın bilet dışı kazancı: büfe (yiyecek-içecek), otopark, maç programı ve stat içi ürün satışı, loca ikramı. Ayrı ayrı modellenmez; ev maçında **seyirci başına €13** (`IncomeMatchDayPerHead`) tek satır — kombineli seyirci de yer, içer, park eder; bu yüzden bilet gelirinin yüzdesi değil seyirci başınadır. Tarafsız sahada seyircinin yarısı sayılır. Örnek: 47.000 seyirci → +€611K.

### 4.3 Season Tickets — kombine

Sezonluk bilet: sezon başında bölüm bölüm satılır, satılan koltuk **her ev lig maçında doludur ve maç bileti olarak bir daha satılmaz** (`Sim.SeasonTickets`; bölüm adetleri `Stadium.Sections[i].SeasonTickets`). Aynı koltuğun parası iki kez alınmaz: kombinenin parası sezon başında, kalan koltukların parası maç maç gelir. Kupa ve Avrupa maçlarında kombine geçmez.

**Akış.** Draft kapanınca (sonraki sezonlarda sezon başında) insan kulübüne gelen kutusunda **RESPONSE REQUIRED** sorusu düşer: FINANCES › Tickets'ta maç bileti fiyatları teyit edilir, **kombine indirimi** (%0–50, `SeasonTicketDiscountMax`, 5'er) seçilir ve PUT ON SALE denir (`SeasonTicketCommand`); satış yapılana kadar gün ilerlemez (mesajdaki GO TO TICKETS düğmesi Tickets sekmesini açar). Yapay zekâ kulüpleri aynı gün %15 indirimle satar (`SeasonTicketAiDiscountPct`). Satış sonucunda gelen kutusuna **tablo** gelir: tribün · koltuk · satılan · maç başı fiyat · gelir, altta toplam.

**Fiyat.** Bölümün kombine fiyatı = maç bileti fiyatı × (1 − indirim) × ev lig maçı sayısı (19). Gelir = Σ satılan × kombine fiyatı; satış günü kasaya girer (Season Tickets satırı).

**Talep.** Bölümün satılan payı = kapasite × U(alt, üst) × fiyat etkisi, en çok %85 (`SeasonTicketMaxShare`; maç bileti için koltuk kalır). Alt ve üst sınır **başarı puanına** (§4.4'teki S; ilk sezon herkese 0,5 — `SeasonTicketFirstScore`) göre doğrusaldır: S = 0'da %15–30, S = 1'de %55–80 (`SeasonTicketShareMin / Max`); aradaki yer bölüm başına rastgele (kulüp + sezon + dünya seed'inden, tekrar aynı). Fiyat etkisi maç bileti talebindeki eğrinin aynısıdır (`Attendance.PriceFactor`, §7.3: indirimli fiyat / taban fiyat; indirim talebi en çok +%40 büyütür, zamlı fiyat başarısız takımda çok, başarılı takımda az düşürür). Beklenen satış ekranda yazılmaz (talep parametreleri seyirci gibi gizlidir); menajer sonucu tabloda görür.

Ölçü (hızlı konsol testi, ilk sezon, %20 indirim): 25.074 kombine (kapasitenin %50'si; tribün tribün %40–56), €25,4M; ilk ev lig maçı beklenen seyirci 46.982 (kombine dahil), maç bileti €1,42M.

### 4.4 Sponsorship — sponsorluk

Forma göğüs ve kol reklamı, stat isim hakkı, resmî tedarikçi anlaşmaları. Her ayın 1'inde kasaya girer. **İlk sezon herkese eşit**: €4M (`IncomeSponsorshipMonthly`), sezonda €48M. **Sonraki sezonlar başarıya bağlı**: sezon sonunda (takvimdeki sezon sonu günü) her lig kulübü için bir **başarı puanı** S (0–1) hesaplanır ve sonraki sezonun aylık sponsorluğu bundan kurulur (`Sim.Finance.SeasonSuccess / SponsorshipFor / CloseSeason`; kulüpte `SponsorMonthly`, `SponsorSeason`, `SeasonScore`):

- **Lig** (ağırlık %60, `SponsorLeaguePct`): sıraya göre doğrusal — şampiyon 1, sonuncu 0 (20 takımda 10. sıra 0,53).
- **Avrupa** (ağırlık %25, `SponsorEuroPct`): elenilen evreye göre merdiven — Şampiyonlar Ligi'nde lig evresinde elenen 0,30 · play-off 0,40 · son 16 0,55 · çeyrek 0,70 · yarı 0,85 · finalist 0,95 · şampiyon 1,0; Avrupa Ligi aynı merdiven × %60 (`SponsorEuropaPct`); Avrupa'da olmayan 0.
- **FA Cup** (ağırlık %15, `SponsorCupPct`): kazanılan tur / 6 — 3. turda elenen 0, 4. tur 0,17, 5. tur 0,33, çeyrek 0,5, yarı 0,67, finalist 0,83, kupa 1.

S = 0,60 × lig + 0,25 × Avrupa + 0,15 × kupa. Aylık sponsorluk = €4M × (%60 + %90 × S) (`SponsorFloorPct` 60, `SponsorCeilPct` 150), €100K'ya yuvarlı: sonuncu ve her yerden erken elenen €2,4M, orta sıra €3,7–4,2M, şampiyon + Şampiyonlar Ligi çeyrek + FA Cup €5,7M, her şeyi kazanan €6M (sezonda €29–72M). Yeni tutar sezon sonu günü kulübe yazılır ve sonraki sezonun başından geçerlidir (sezon geçişi kurulunca); sezon sonunda insan kulübüne yönetimden mesaj gelir ("Sponsorship for next season": sıra, Avrupa ve kupa yolu, yeni ve eski tutar). Ölçü (tam konsol testi, bir sezon): şampiyon Liverpool (1., Şampiyonlar Ligi yarı final, FA Cup yarı final) S 0,91 → €5,7M; 6. sıra + Avrupa Ligi finalisti S 0,61 → €4,6M; sonuncu S 0 → €2,4M; ligin tamamı €2,4–5,7M arasına yayılır.

### 4.5 Merchandising — forma ve ürün satışı

Forma, atkı, lisanslı ürün satışı (stat dışı mağaza ve çevrim içi). Her ayın 1'inde **€2M** (`IncomeMerchandisingMonthly`), sezonda €24M. Sabittir.

### 4.6 TV Revenue — yayın geliri

Yarışmanın yayın havuzundan maç başına pay; ev ya da deplasman fark etmez, kulübün oynadığı her maçta yazılır. Yarışmaya göre (`IncomeTvPerMatch`): Premier League **€1,2M**, Champions League **€3,5M**, Europa League **€1,8M**, FA Cup **€0,4M**, hazırlık maçı **€50K**, Championship 0. Ligde 38 maç ≈ €45,6M; Avrupa lig evresi 8 maç ≈ €28M (CL) / €14M (EL). Income sekmesinde yarışmaya göre alt kırılımlıdır.

### 4.7 Prize Money — ödül parası

Lig sırasına göre sezon sonu ödülü, kupa ve Avrupa turlarının tur başı ödülleri. Kalem ve alt kırılımı (yarışmaya göre) hazırdır, **henüz yazılmaz**: tutarlar ve ödeme anı sezon sonu sistemiyle gelecektir.

### 4.8 Players Sold — oyuncu satışı

İnsan kulübü bir oyuncusunu sattığında alınan bonservis. Satış yolu: oyuncu sayfası › Contract › **transfer listesi** (istenen fiyat; boş = piyasa değeri); listedeki oyuncuya yapay zekâ kulüpleri her gün %12 olasılıkla teklif getirir (`SaleOfferDailyPct`; alıcı: oyuncu kulübün ilk 11'ine uyan — OVR − Best11 −6 … +8 — ve kadro değeri bonservisin 3 katı olan kulüp; bonservis piyasa değerinin %80–115'i, istenen fiyatı aşmaz; istenen fiyat değerin %130'unu aşarsa teklif gelmez). Teklif gelen kutusunda Yes/No sorusudur; kabulde oyuncu pencere açılınca (açıksa o gün) gider ve **bonservis o gün** transfer bütçesine ve kasaya girer, deftere Players Sold satırı yazılır (notta oyuncu ve alıcı kulüp); maaşı sonraki aydan itibaren maaş yükünden düşer. Alıcı yapay zekâ kulübünün defterine bonservis gideri yazılır (kasası düşer). Satış akışının bütünü (teklif, reddedilen oyuncular, anlaşma durumları) ana tasarım belgesinin transfer bölümündedir. İnsan kulübüne satış (öteki menajerin teklifi) sonraki transfer güncellemesiyle.

## 5. Giderler

Gider kalemleri FM'in listesinden bize uyanlardır; Loyalty Bonuses, Staff Wages ve Other yoktur (teknik ekip Coaching, saha Facilities kalemidir). Tutarlar `GameConfig.Expense*`.

### 5.1 Player Wages — oyuncu maaşları

A takımının yıllık maaş toplamının **1/12'si** her ayın 1'inde kasadan düşer; defter notunda ay adı. Her oyuncunun yıllık maaşı bellidir (`Player.Wage`: draft'ta ve transferde anlaşılan maaş; dünya kurulurken veride maaş olmadığı için bir kez **maaş modeliyle** üretilir). Maaş modeli: yıllık brüt maaş = €500K × 1,22^(OVR − 70) × (1 ± %8) (deterministik), €0,1M adımına yuvarlanır, alt sınır €100K (`WageBaseAt70 / WagePerOvr / WageMin / WageNoisePct`). OVR bazlıdır: yaşlı oyuncunun değeri düşer, maaşı düşmez. Ölçek: OVR 60 → €0,07M · 65 → €0,18M · 70 → €0,5M · 75 → €1,35M · 80 → €3,65M · 85 → €9,9M · 88 → €18M · 90 → €27M/yıl (Haaland ve Salah gerçekte ~€21–23M). Sözleşme yıllık yazılır, ödeme aylıktır; ekranda yıllık gösterilir ("€3.65M p/a"; WAGE P/A sütunu, oyuncu sayfasında parantez içinde haftalık). Ay başındaki tutar o günkü kadronun maaşlarının toplamıdır: Ocak'ta giden oyuncunun maaşı Şubat'tan itibaren düşer, gelenin maaşı Şubat'tan itibaren eklenir (kalan aylar kendiliğinden yeniden hesaplanır; ay içi gün payı yoktur). U21 oyuncularının maaşları ayrıca ödenmez: U21 bütçesinden sayılır (§5.7). Örnek: €117M yıllık yük → ayda ≈ €9,75M.

### 5.2 Bonuses — galibiyet primi

Menajerin maç günü takıma vadettiği **galibiyet primi**: MATCH DAY sayfasındaki WIN BONUS kutusunda o günkü maç için tek bir toplam tutar yazılır (tutar kutusu ya da €250K · €500K · €1M · €2M kısa yolları; €100K'ya yuvarlanır, NONE ile kaldırılır; `MatchBonusCommand`, `Match.HomeBonus / AwayBonus`). GO TO MATCH'e basılana kadar değiştirilebilir, sonra kilitlenir; iki insan kulübünün maçında herkes kendi primini ayrı vadeder. **Yönetimin üst sınırı** (`GameSession.BonusCap`, kutuda "Board limit" olarak yazar) o anki finansal duruma göre belirlenir: kasanın **%1**'i + bu sezonun net kârının (artıysa) **%5**'i; en çok bir aylık maaş yükü; en az **€250K** — kulüp zararda ya da kasa eksideyken de bu kadarına izin verilir, sınır hiç sıfır olmaz (`BonusCapCashPct / ProfitPct / WageMonths / Floor`); sınırı aşan prim reddedilir. **Maç kazanılırsa** tutar maç sonunda kasadan düşer ve deftere Bonuses satırı olarak yazılır (notta rakip); beraberlik ve mağlubiyette hiçbir şey ödenmez. Prim takımı maçta canlandırır: etkin değer çarpanı 1 + 0,02 × √min(1, prim / aylık maaş yükü) × (1 ± 0,25 rastgele) (`MatchBonusBoost`) — **üst sınırı +%2'dir** (bir aylık maaş yükü kadar prim; daha büyük prim daha çok canlandırmaz), küçük primde karekökle azalır (aylık yük €10M iken €1M ≈ +%0,6, €2,5M ≈ +%1), takımın primi nasıl karşıladığı maç başına ±%25 rastgeledir; çarpanın motordaki yeri Maç Motoru belgesi §3'tedir. Bu etki ekranda gösterilmez, yalnız vadedilen tutar ve yönetim sınırı görünür. Sözleşmedeki maç primleri (görünme, gol, asist; `ContractTerms`) henüz yazılmaz.

### 5.3 Transfer Fees — bonservisler

Sezon içi transferde anlaşılan bonservis (katılım günü); oyuncu adı ve satıcı kulüp notta yazar. Kuruluş draft'ındaki bonservisler (doğrudan imza, açık artırma, pazarlık) bu kaleme girmez: kuruluş parasıdır, deftere Start-up Signings kasa hareketi olarak yazılır (§6). Bonservis ödenirken kasada para olmalıdır; ayrılmış ama henüz ödenmemiş tutarlar transfer bütçesinde düşülür, kasa bakiyesinde değil.

### 5.4 Coaching — teknik ekip

Kuruluş yatırımı (€15–40M, varsayılan €30M; kurulum ekranında "Coaching (initial investment)"): antrenör kadrosunun kalitesi ve antrenman etkisi buradan belirlenir. Toplam kuruluş parasıdır, deftere yazılmaz; her ayın 1'inde yatırımın **%6'sı** (`CoachMonthlyPct`; teknik ekibin aylık maaşı, varsayılanla €1,8M — FM'de orta boy kulübün staff wages ≈ €1,9M/ay) gider satırı olarak yazılır. Kasa dağılımda zaten düşülmüştür, aylık satır kasayı oynatmaz; defter notunda ay adı.

### 5.5 Facilities — tesisler

Kuruluş yatırımı (€10–40M, varsayılan €25M): antrenman tesisleri. Coaching gibi: toplam yazılmaz, her ayın 1'inde yatırımın **%2'si** (`FacilitiesMonthlyPct`; bakım ve işletme, varsayılanla €0,5M — FM'de ground maintenance ≈ €0,5M/ay) kasayı oynatmayan gider satırı.

### 5.6 Scouting — scouting

İki parça: sezon başı dağılımındaki scouting payı (€10–30M, varsayılan €20M; scout seviyesi 1–5 buradan — tanınmayan oyuncuların belirsizliğini belirler) kuruluş yatırımıdır; her ayın 1'inde yatırımın **%1,5'i** (`ScoutMonthlyPct`; scout ekibi ve seyahat, varsayılanla €0,3M — FM'de scouting costs ≈ €0,03–0,3M/ay, scout maaşları staff wages'ta) kasayı oynatmayan gider satırı; ayrıca oyuncu sayfasından verilen **scout görevlerinin ücreti** her görevde kasadan düşer: haftalık izleme **€10K** (`ScoutWeekFee`), tam rapor **€100K + kalan bilgi kademesi başına €50K** (`ScoutFullFeeBase / PerStep`; vague'dan tam bilgiye €250K, fair'den €200K, good'dan €150K). Görev ücretleri Summary'de "assignments spent" olarak da görünür.

### 5.7 Youth Setup — altyapı (U21)

Sezon başı dağılımındaki U21 payı (€10–35M, varsayılan €25M): U21 akademisinin seviyesi (üretilen genç oyuncuların sayısı ve kalitesi) ve U21 maaşları buradan karşılanır. Toplam akademinin kuruluş parasıdır, deftere yazılmaz; her ayın 1'inde **U21 kadrosunun yıllık maaş toplamının 1/12'si** (akademinin aylık işletme gideri; 25 gençle tipik €0,2–0,5M) kasayı oynatmayan gider satırı olarak yazılır, notunda ay adı ve "U21 wages".

### 5.8 Travel Costs — yol giderleri

Deplasman maçında takımın ulaşım ve konaklaması; yarışmaya göre (`ExpenseTravelPerAwayMatch`): Premier League ve FA Cup **€40K**, Champions League ve Europa League **€150K**, hazırlık **€20K**. Tarafsız sahada (FA Cup yarı final ve finali) iki kulüp de öder. Rakip adı notta yazar. Ligde 19 deplasman ≈ €760K.

### 5.9 Match Day Expenses — maç günü giderleri

Ev maçının işletme gideri: güvenlik, temizlik, maç günü personeli, enerji. **Seyirci başına €6,5** (`ExpenseMatchDayPerHead`; kombineli seyirci de sayılır, tarafsız sahada yarısı). Örnek: 47.000 seyirci → −€306K.

### 5.10 Loan Interest — kredi faizi

Kalan kredi anaparası × **aylık %0,5** (`LoanInterestMonthlyPct`), her ayın 1'inde kasadan düşer; gelen kutusuna "Loan interest" mesajı gelir (anapara, faiz, kalan transfer bütçesi). Kredinin kendisi §3'tedir.

## 6. Kasa hareketleri (gelir-gider dışı)

**Loan Taken** ve **Loan Repaid**: kredi anaparasının alınması (+) ve ödenmesi (−). **Start-up Signings**: kuruluş draft'ında ödenen bonservisler (doğrudan imza, açık artırma, pazarlık; oyuncu adı notta). Üçü de kasayı oynatır, defterde durur, ama gelir ve gider toplamlarına, kâr/zarara, Income ve Expenditure sekmelerine girmez; Summary'nin kasa grafiği bu satırlar sayesinde doğru çıkar. Tersi de vardır: dağılımın aylık işletme payları (§5.4–5.7) giderdir ama kasayı oynatmaz; kasa grafiği yalnızca kasayı oynatan satırları (`FinanceEntry.Cash`) kullanır.

## 7. Stad, bilet fiyatları ve seyirci

### 7.1 Stad

İnsan kulüplerine oyun başında aynı **50.000 kişilik stad** verilir (`GameConfig.StadiumCapacity`; adı kurulumda seçilir). **Yapay zekâ kulüpleri gerçek stadını** alır (`Data.StadiumData`): 644 kulübün hepsinin stad adı ve resmî kapasitesi (2025–26; İngilizce Wikipedia lig sezonu sayfalarının stad tablolarından, gerekirse kulübün sayfasından — Old Trafford 74.244, Anfield 61.276, Emirates 60.704, Turf Moor 21.990, Dean Court 11.307; ortak stat kullananlar aynı kapasiteyle — San Siro, Olimpico; stadı yenilenen kulüp geçici statla, ör. Real Betis La Cartuja) kodun içindeki tablodadır (anahtar lig + kulüp adı; Unity, konsol ve ağ istemcisi aynı veriyi görür); en büyüğü 85.000, en küçüğü 3.000. Tabloda olmayan kulübün (veri değişirse) kapasitesi **sezon başı kadro değerinden** üretilir: 9.500 × (değer €M)^0,21 — tablodaki Avrupa kulüplerinin log-log uyumu: €10M ≈ 15.300, €100M ≈ 24.800, €1 milyar ≈ 40.000 — × 0,70–1,40 rastgele (seed + kulüp kimliğinden, deterministik), **100'ün katına** yuvarlanır, 3.000–80.000 arası; adı "kulüp adı Stadium". Stad dünya kurulurken piyasa değerlerinden sonra verilir; eski kayıtta (hepsi 50.000'di) yüklenirken bir kez verilir. Stad adı maç ekranında seyircinin yanında, HOME'da ve FINANCES › Tickets'ta görünür.

Her stad (`Model.Stadium`) dört tribün × iki kat, sekiz bölümdür — kuzey (ana tribün) alt %15 / üst %11, güney (karşı tribün) alt %15 / üst %11, batı ve doğu (kale arkası) alt %14 / üst %10 (yüzlüğe yuvarlanır; son bölüm kalanı alır).

### 7.2 Bilet fiyatları

Her bölümün bir **taban fiyatı** vardır (`StadiumSection.BasePrice` — talep modelinin "olağan" fiyatı) — tribüne göre değişir: kuzey en pahalı, güney bir kademe altı, batı ve doğu en ucuz ve birbirine eşit; alt kat üst kattan pahalı: kuzey alt €110, kuzey üst €80, güney alt €85, güney üst €60, batı / doğu alt €50, üst €35 (bütün fiyatlar 5'in katıdır; eski kayıttaki 48 / 34 yüklenirken 50 / 35'e yuvarlanır). Kapasiteyle ağırlıklı ortalama ≈ €66; tam dolu stad ≈ €3,25M. İnsan menajer **FINANCES › Tickets** sekmesinde stad planı üzerinden bölüm seçip bilet fiyatını belirler (€5–€300, **5'er 5'er** — kaydırıcı ve −/+ düğmeleri 5'in katına oturur, komut 5'in katı olmayan fiyatı reddeder; `TicketPriceCommand`; istediği an, maçtan maça değiştirebilir); yapay zekâ kulüpleri taban fiyatta kalır. Günün maçının seyircisi ve geliri sabah kesinleştiği için o gün yapılan fiyat değişikliği sonraki ev maçından geçerlidir.

### 7.3 Seyirci

**Seyirci** (`Sim.Attendance`) her maçta oynanan stada göre (FA Cup yarı final ve finalinde Wembley, yoksa ev sahibinin stadı — `Attendance.StadiumOf`) bölüm bölüm hesaplanır: lig maçında bölümün kombineli koltukları baştan doludur (§4.3; kupa ve Avrupa maçında kombine geçmez); kalan koltuklara talep = (kapasite − kombine) × taban doluluk × maç önemi × fiyat etkisi × maç günü rastgelesi; seyirci = kombine + min(kalan koltuk, talep) — ama **stat hiç tam dolmaz**: talep bütün bölümleri doldursa 5–50 koltuk boş kalır (aynı maç kurasından, rastgele bölümlerden; 50.000'lik statta en çok 49.995); bilet geliri = Σ (bölüm seyircisi − kombineli) × bölüm fiyatı.

- **Taban doluluk** takımın **başarısına** bağlıdır — başarı 0–1: lig sırası (ağırlık 0,5), son beş resmî maçın puanı (0,3) ve kadro gücü sırası (0,2; Best11 ile ligdeki sıra); oynanmış lig maçı beşten azken kadro gücü ağır basar, sezon başında yalnız o — ve 0,30 + 1,00 × başarı'dır: en kötü takım taban fiyatta stadın %30'unu doldurur, en iyi takımın talebi taşar.
- **Maç önemi**: lig 1,0 · Champions League 1,35 · Europa League 1,2 · FA Cup 0,85 · Championship 0,8 · hazırlık 0,5; eleme ayağı ×1,1, final ×1,2; iki insan kulübünün maçı (derbi) ×1,3; güçlü rakip (kadro gücü ligin üst %40'ında) ×1,15'e kadar.
- **Fiyat etkisi** bölümün taban fiyatına oranla (r = fiyat / taban; `Attendance.PriceFactor`): ucuzlayınca 1 + 0,4 × (1 − r) — bedava bilet bile talebi en çok %40 artırır, başarısız takıma ucuz bilet de seyirci getirmez —; pahalanınca exp(−ε × (r − 1)), ε = 2,2 − 1,6 × başarı: başarılı takım fiyatı 1,3 katına çıkarsa da stadı doldurur, 2 katında talep yarıya iner; başarısız takımda 1,5 kat fiyat seyirciyi %60 düşürür.
- **Maç günü rastgelesi** ±%8 (standart sapma, en çok ±%25; seed'den deterministik — canlı ekran, gün sonu tekrarı ve çevrimiçi her koltuk aynı sayıyı görür).

Günün maçlarının seyircisi ve bilet geliri **maç gününün başında** kesinleşir (`GameSession.AdvanceDay` → `Attendance.Settle`; `Match.Attendance / Gate`). Seyirci MATCH DAY sayfasında (kendi maçımın başlığında ve her maçın satırında), maç başındaki ilk 11 kartının altında ve maç günü HOME'daki NEXT MATCH kutusunda (stadın altında kapasite ile) görünür. Talep modelinin parametreleri — başarı, maç önemi, beklenen seyirci — **gizlidir**, hiçbir ekranda yazılmaz; menajer seyirciyi maç günü öğrenir ve fiyatın etkisini maçtan maça görür. Seyircinin maça etkisi (ev sahibi çarpanı boş statta küçük, dolulukla büyür; dolu statta hakem ev sahibine daha az, konuğa daha çok sarı gösterir) Maç Motoru belgesindedir.

## 8. Aylık finans raporu

Her ayın 1'inde her insan kulübünün gelen kutusuna biten ayın raporu gelir (`GameSession.PostMonthlyFinanceReports` → `Sim.Finance.MonthReport`; tür **Finance**, başlık "Finance report: October 2026"; oyunun başlamadığı ay için rapor yoktur). Gövde: özet paragraf — ayın geliri, gideri ve **kâr / zararı**, sezonun o ana kadarki kâr / zararı; **gelir tablosu** ve **gider tablosu** — kalem · ay · sezon (sezon başından ayın sonuna), FINANCES sekmelerinin sırasıyla, yalnızca ayda ya da sezonda tutarı olan kalemler, son satır Total (aylık işletme payları giderdir, tabloya girer); son paragraf genel durum — bakiye, transfer bütçesi, aylık maaş yükü (A takımı yıllık maaşının 1/12'si, ayrıca U21), varsa kredi — ve varsa ayın kasa hareketleri (Start-up Signings, Loan Taken / Repaid; gelir-gider dışı). Rakamlar defterden toplanır, FINANCES › Income / Expenditure ile aynıdır.

## 9. FINANCES sayfası

Alt sekmeler: Summary · Income · Expenditure · Tickets · FFP · Debt and Loans · Projection (Wages ve Sponsors and Other sekmeleri alınmadı — maaş ayrıntısı Summary'deki WAGES kutusunda yeter, sponsorluk tek gelir kalemidir). Bugün beşi doludur.

**Summary** FM'in Summary düzenidir — solda üst üste üç blok, sağda 300 px'lik bütçe sütunu; bütün rakamlar **aylık toplamlardır** ve eksi tutarlar FM gibi parantezli ve kırmızı yazılır. **OVERALL BALANCE**: kasa (bugünkü bakiye büyük yazıyla) ve ay sonu bakiyelerinin alan grafiği (pembe; sıfır çizgisinin altına inerse alan altta); kasa geçmişi defterden geriye doğru kurulur (§2, §6). **PROFIT / (LOSS) THIS MONTH**: bu ayın net'i (gelir − gider), yanında THIS SEASON ve LAST SEASON (geçmiş sezon yoksa —); aylık net'in alan grafiği (mor; artı aylar sıfırın üstünde, eksi aylar altında). **INCOME THIS MONTH** ve **EXPENDITURE THIS MONTH** yan yana: tutar, aylık alan grafiği (gri / yeşil), altında **BREAKDOWN** — bu ayın kalemleri FM sırasıyla iki sütunda (sıfır kalemler soluk). Grafiklerin ayları defterin ilk ayından (en erken sezon başı) bugüne; yükseklikler 220 / 190 / 150 px (sayfa 1000 px'lik boyu doldurur; taşarsa sol sütun kayar); sol eksen beş kademe, altta ay adları, bugünkü ay turuncu. Sağda **BUDGETS**: TRANSFER BUDGET (kasa; başlangıç transfer kasası ve sezon bütçesi), WAGE BILL (A takım yıllık ve aylık, U21 ayrı), SCOUTING BUDGET (scout seviyesi ve görev harcaması), INITIAL INVESTMENT (tesis · coaching · U21), sezonun gelir, gider ve net rakamı, INCOME ▶ / EXPENDITURE ▶ düğmeleri; altında LOAN (anapara, aylık faiz ve bir sonraki kesim tarihi, limit ve kalan; Debt and Loans'a düğme) ve HIGHEST EARNERS (en yüksek beş maaş — tıklanınca oyuncu sayfası). FM'in FINANCIAL FAIR PLAY şeridi yoktur (FFP sistemi henüz yok).

**Income** (§4): solda **INCOME** listesi — FM sırasıyla Players Sold, TV Revenue (altında Premier League · UEFA Champions League · UEFA Europa League · FA Cup · Friendly), Prize Money (altında Premier League · Champions League · Europa League · FA Cup), Gate Receipts, Match Day Income, Merchandising, Season Tickets, Sponsorship; her satırda onay kutusu, kalem rengi noktası, ad ve sezon toplamı; üstte ALL / NONE, altta TOTAL THIS SEASON. Kalemler **çoktan seçmelidir**: ana satır alt satırlarını da açıp kapatır, alt satırların hepsi kapanınca ana satır da kapanır; seçim oturum boyunca hatırlanır. Sağda üst şerit **TOTAL INCOME · THIS MONTH / LAST MONTH / THIS SEASON / LAST SEASON** (büyük rakam seçili kalemler, altında soluk rakam tüm gelir) ve **MONTHLY INCOME** grafiği: sezon ayları Temmuz–Haziran, seçili kalemlerin toplamı turuncu dolu alan + çizgi + noktalar, birden çok kalem seçiliyse her kalemin kendi renginde ince çizgisi; gelecek aylar boş; sol eksen 5 kademe (1 · 2 · 2,5 · 4 · 5 × 10ⁿ tepe), altta ay adı ve aylık toplam satırı (içinde bulunulan ay turuncu çizgili). Painter2D ile çizilir; ipucu/hover yoktur, rakamlar ay satırındadır.

**Expenditure** (§5): Income ile aynı düzen — solda Player Wages, Bonuses, Transfer Fees, Coaching, Travel Costs, Facilities, Scouting, Youth Setup, Loan Interest, Match Day Expenses (alt kırılım yok), üstte TOTAL EXPENDITURE şeridi, grafikte gider toplamı kırmızı alan; tutarlar ekranda mutlak değerdir.

**Tickets** (§7): solda **stad planı** (560 × 400; başlıkta stadın adı ve kapasitesi) — ortada saha, çevresinde sekiz bölüm: kuzey (ana tribün) ve güney uzun kenarlarda yatay şerit, batı ve doğu (kale arkası) dikey; iç şerit alt kat, dış şerit üst kat; her kutuda bölüm kodu, **fiyat** (turuncu) ve koltuk sayısı; tıklanan bölüm **gölgelenir** (turuncu ton, turuncu kenar); planın altında tam dolu stadın bilet geliri ve ortalama bilet fiyatı (yalnız fiyatlardan türer). Sağda **TICKET PRICE — <bölüm>**: koltuk, taban ve bugünkü fiyat; büyük fiyat yazısı, **kaydırıcı** (€5–€300) ve −/+ (€5 adım); **SET PRICE ▶** (`TicketPriceCommand`; fiyat değişmemişse kapalı), RESET (taslağı atar), BASE (taban fiyata getirir); kaydırıcı oynadıkça plan ve özet yerinde güncellenir (gönderilmemiş fiyat tabloda yıldızlıdır). Altında **ALL STANDS** tablosu: STAND · SEATS · SEASON (kombine satılınca: bölümün kombine adedi) · PRICE € · BASE €, satır tıklanınca o bölüm seçilir. Planın altında **SEASON TICKETS**: sezon başında (gelen kutusundaki RESPONSE REQUIRED; mesajdaki GO TO TICKETS ▶ buraya getirir) indirim kaydırıcısı (%0–50, 5'er; varsayılan %15), seçili bölümün maç başı ve sezonluk kombine fiyatı, **PUT ON SALE ▶** (`SeasonTicketCommand`; gönderilmemiş fiyat taslağı varsa önce SET PRICE istenir); satılınca adet · indirim · gelir. Beklenen seyirci, beklenen kombine satışı, takım başarısı, maç önemi gibi talep parametreleri bu sayfada da yazılmaz (gizli).

**Debt and Loans** (§3): solda kredi paneli — kasa, anapara ve aylık faiz, limit ve kalan; TAKE A LOAN bölümü (tutar kutusu, %25 · %50 · MAX kısayolları, yazarken canlı faiz bilgisi ya da sınır uyarısı, TAKE THE LOAN) ve REPAY bölümü (tutar, kısayollar, en çok anapara ve kasadaki para kadar — ALL/MAX, REPAY); sağda kısa açıklama.

FFP ve Projection sekmeleri boştur (§11).

## 10. Bir sezonun kaba dengesi

Gelir: kombine ≈ 25 + sponsorluk 48 (sonraki sezonlar 29–72) + ürün 24 + TV ≈ 46 (lig) + Avrupa 14–28 + maç bileti ≈ 40–45 + maç günü ≈ 15 ≈ **€215–240M**. Gider: maaş ≈ 117 (yıllık yük kadar) + yatırımların aylık payları (coaching 21,6 + tesis 6 + scouting 3,6 ≈ €31M/yıl, U21 maaşı ≈ €3–6M/yıl) + maç günü ≈ 6 + yol ≈ 1–2 + faiz (varsa) + galibiyet primleri (menajerin vadettiği kadar) + sezon içi bonservisler. Kuruluş parası (draft bonservisleri ≈ €600M ve dağılımın toplamı ≈ €95M) gider değildir: THIS SEASON kâr/zararı ilk aydan itibaren işletme dengesini gösterir; kasa grafiği ise bu parayı sezon başında çıkmış gösterir.

## 11. Henüz olmayanlar

Prize Money satırı ve sözleşme primleri (yukarıda); sezon sonunda kalan kasanın yeni sezon bütçesine devri ve sonraki sezonun dağılımı (sezon geçişi: yeni sezonun sponsorluğu ve kombine satışı hazır, geçişle işler); transfer bütçesinin yıllık finansla orantılı kurulması; FFP (olup olmayacağı açık nokta) ve Projection (genel bakiye grafiği, aylık ve sezonluk kâr/zarar, sezon sonu tahmini) sekmeleri; Board Request kapsamı (açık nokta); yapay zekâ kulüplerinin defterini transfer gücünde kullanması.
