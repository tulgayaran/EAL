# SuperLig — Finans: gelir ve gider kalemleri

Bu belge kulüp finansının bütün kalemlerini tek tek açıklar: kalem ne demektir (gerçek hayattaki karşılığı), oyunda nasıl hesaplanır, ne zaman deftere yazılır ve tutarı nereden gelir. Bütün tutarlar € ve `GameConfig.json`'dan ayarlanabilir; kod yerleri `Sim.Finance`, `Sim.Attendance`, `Commands.GameSession` ve `Model.Finance`'tır. Tasarım dokümanı §6 ile aynı içeriktir, burada kalem kalem anlatılır.

## 1. Tek kasa ve defter

Her kulübün bir kasası vardır (`Club.TransferBudget`, ekranda **Transfer budget**): bonservisler, sezon içi maaşlar, scout görevleri, kredi faizi buradan ödenir; bütün gelirler buraya girer. Oyun başında sezon bütçesi (€850M) dört yatırım kalemine (tesis, scouting, coaching, U21) ve kalan transfer kasasına bölünür; yatırım kalemleri sezon başında harcanmış sayılır.

Her hareket **finans defterine** satır olarak yazılır (`Club.Ledger`: tarih, kalem, varsa yarışma, tutar, kısa not). Gelirler artı, giderler eksi tutarlıdır; kredi anaparası kasayı oynatır ama gelir ya da gider değildir (ayrı tür). FINANCES › Summary, Income ve Expenditure sekmeleri yalnızca bu satırları toplar: aylık rakam = o ayın satırlarının toplamı; bu ay / bu sezon = ilgili tarih aralığındaki satırlar; kasa grafiği = bugünkü kasadan sonraki ayların hareketleri geriye düşülerek. Yapay zekâ kulüpleri de aynı akışı alır (ileride transfer güçleri için).

## 2. Gelirler

### 2.1 Gate Receipts — bilet geliri

Ev maçında satılan biletlerin parası. Stadın sekiz bölümü için ayrı ayrı: **seyirci × bölümün bilet fiyatı**, toplamı maçın bilet geliridir (`Match.Gate`). Seyirci sayısı maç gününün sabahı kesinleşir (`Sim.Attendance.Settle`): bölüm talebi = kapasite × taban doluluk × maç önemi × fiyat etkisi × maç günü rastgelesi, seyirci = min(kapasite, talep). Taban doluluk takımın başarısına bağlıdır (lig sırası, son beş maçın formu, kadro gücü), maç önemi yarışmaya ve rakibe (Champions League 1,35 · Europa League 1,2 · lig 1,0 · FA Cup 0,85 · hazırlık 0,5; insan–insan derbisi ×1,3; güçlü rakip ×1,15'e kadar), fiyat etkisi bölüm fiyatının taban fiyata oranına (ucuzlatmak en çok +%40; pahalılaştırmak başarılı takımda az, başarısız takımda çok seyirci düşürür). Bu parametreler oyuncuya gösterilmez; menajer seyirciyi maç günü öğrenir. Deplasman maçında bilet geliri yoktur (ev sahibinindir). Defter notunda seyirci sayısı yazar. Stad 50.000 kişiliktir; taban fiyatlar kuzey (ana tribün) alt €110 · üst €80, güney alt €85 · üst €60, batı ve doğu (kale arkası) alt €48 · üst €34; ortalama ≈ €65, tam dolu stad ≈ €3,25M, olağan dolulukta maç başı ≈ €2–2,6M, sezonda (~25 ev maçı) ≈ €55–65M. Fiyatlar FINANCES › Tickets'tan maçtan maça değiştirilir; değişiklik sonraki ev maçından geçerlidir.

### 2.2 Match Day Income — maç günü geliri

Maç günü stadın bilet dışı kazancı: büfe (yiyecek-içecek), otopark, maç programı ve stat içi ürün satışı, loca ikramı. Ayrı ayrı modellenmez; ev maçında **bilet gelirinin %20'si** (`IncomeMatchDayPct`) kadar tek satır. Örnek: €2,6M bilet → +€520K.

### 2.3 Season Tickets — kombine

Sezonluk bilet satışı. Sezonun ilk maç ayının 1'inde tek seferde **€30M** (`IncomeSeasonTickets`). Bugün sabittir; ileride bir önceki sezonun başarısına bağlanması planlanmıştır. Kombine sahipleri maç günü seyirci hesabında ayrıca sayılmaz (seyirci modeli stadın tamamı üzerinden çalışır); kombine, maç bileti gelirinin yanında ayrı bir sezon başı geliridir.

### 2.4 Sponsorship — sponsorluk

Forma göğüs ve kol reklamı, stat isim hakkı, resmî tedarikçi anlaşmaları. Her ayın 1'inde **€4M** (`IncomeSponsorshipMonthly`), sezonda €48M. Sabittir, kulübe göre değişmez.

### 2.5 Merchandising — forma ve ürün satışı

Forma, atkı, lisanslı ürün satışı (stat dışı mağaza ve çevrim içi). Her ayın 1'inde **€2M** (`IncomeMerchandisingMonthly`), sezonda €24M. Sabittir.

### 2.6 TV Revenue — yayın geliri

Yarışmanın yayın havuzundan maç başına pay; ev ya da deplasman fark etmez, kulübün oynadığı her maçta yazılır. Yarışmaya göre (`IncomeTvPerMatch`): Premier League **€1,2M**, Champions League **€3,5M**, Europa League **€1,8M**, FA Cup **€0,4M**, hazırlık maçı **€50K**, Championship 0. Ligde 38 maç ≈ €45,6M; Avrupa lig evresi 8 maç ≈ €28M (CL) / €14M (EL). Income sekmesinde yarışmaya göre alt kırılımlıdır.

### 2.7 Prize Money — ödül parası

Lig sırasına göre sezon sonu ödülü, kupa ve Avrupa turlarının tur başı ödülleri. Kalem ve alt kırılımı (yarışmaya göre) hazırdır, **henüz yazılmaz**: tutarlar ve ödeme anı sezon sonu sistemiyle gelecektir.

### 2.8 Players Sold — oyuncu satışı

İnsan kulübü bir oyuncusunu sattığında alınan bonservis; anlaşmanın işlendiği gün (katılım günü) kasaya ve deftere girer, oyuncunun adı ve alıcı kulüp notta yazar. Yapay zekâ kulüpleri de satışta kasa hareketi alır.

## 3. Giderler

### 3.1 Player Wages — oyuncu maaşları

A takımının yıllık maaş toplamının **1/12'si** her ayın 1'inde kasadan düşer; defter notunda ay adı. U21 oyuncularının maaşları ayrıca ödenmez: U21 bütçesinden sayılır (sezon başı Youth Setup kalemi). Kadro değiştikçe (transfer, satış) sonraki ayın tutarı değişir. Örnek: €117M yıllık yük → ayda ≈ €9,75M.

### 3.2 Bonuses — galibiyet primi

Menajerin maç günü takıma vadettiği **galibiyet primi**: MATCH DAY sayfasındaki WIN BONUS kutusunda o günkü maç için tek bir toplam tutar yazılır (tutar kutusu ya da €250K · €500K · €1M · €2M kısa yolları; €100K'ya yuvarlanır, kasadaki paradan çok olamaz, NONE ile kaldırılır). GO TO MATCH'e basılana kadar değiştirilebilir, sonra kilitlenir; iki insan kulübünün maçında herkes kendi primini ayrı vadeder. **Maç kazanılırsa** tutar maç sonunda kasadan düşer ve deftere Bonuses satırı olarak yazılır (notta rakip); beraberlik ve mağlubiyette hiçbir şey ödenmez. Prim takımı maçta canlandırır: bir aylık maaş yükü kadar prim en çok +%2 etkin değer (`MatchBonusBoost`), küçük primde karekökle azalır — aylık yük €10M iken €1M ≈ +%0,6, €2,5M ≈ +%1 —; bu etki ekranda gösterilmez, yalnız vadedilen tutar görünür. Sözleşmedeki maç primleri (görünme, gol, asist; `ContractTerms`) henüz yazılmaz.

### 3.3 Transfer Fees — bonservisler

Oyuncu alımında ödenen bonservis: kuruluş draft'ında doğrudan imza (oyuncunun piyasa değeri), açık artırmada kazanan teklif, sezon içi transferde anlaşılan bonservis (katılım günü). Oyuncu adı (ve satıcı kulüp) notta yazar. Bonservis ödenirken kasada para olmalıdır; ayrılmış ama henüz ödenmemiş tutarlar transfer bütçesinde düşülür, kasa bakiyesinde değil.

### 3.4 Coaching — teknik ekip

Sezon başı bütçe dağılımındaki coaching payı (€15–40M, varsayılan €27,5M): antrenör kadrosunun kalitesi ve antrenman etkisi buradan belirlenir. Dağılım onaylanınca sezon başı tarihiyle tek satır yazılır; kasa dağılımda zaten düşülmüştür (bu satır kasayı ikinci kez oynatmaz).

### 3.5 Facilities — tesisler

Sezon başı dağılımındaki tesis payı (€10–40M, varsayılan €25M): antrenman tesisleri ve bakım. Coaching gibi sezon başında tek satır.

### 3.6 Scouting — scouting

İki parça: sezon başı dağılımındaki scouting payı (€10–30M, varsayılan €20M; scout seviyesi 1–5 buradan — tanınmayan oyuncuların belirsizliğini belirler) sezon başında tek satır; ayrıca oyuncu sayfasından verilen **scout görevlerinin ücreti** her görevde kasadan düşer: haftalık izleme **€10K** (`ScoutWeekFee`), tam rapor **€100K + kalan bilgi kademesi başına €50K** (`ScoutFullFeeBase / PerStep`; vague'dan tam bilgiye €250K, fair'den €200K, good'dan €150K). Görev ücretleri Summary'de "assignments spent" olarak da görünür.

### 3.7 Youth Setup — altyapı (U21)

Sezon başı dağılımındaki U21 payı (€10–35M, varsayılan €22,5M): U21 akademisinin seviyesi (üretilen genç oyuncuların sayısı ve kalitesi) ve U21 maaşları buradan karşılanır. Sezon başında tek satır.

### 3.8 Travel Costs — yol giderleri

Deplasman maçında takımın ulaşım ve konaklaması; yarışmaya göre (`ExpenseTravelPerAwayMatch`): Premier League ve FA Cup **€40K**, Champions League ve Europa League **€150K**, hazırlık **€20K**. Rakip adı notta yazar. Ligde 19 deplasman ≈ €760K.

### 3.9 Match Day Expenses — maç günü giderleri

Ev maçının işletme gideri: güvenlik, temizlik, maç günü personeli, enerji. **Bilet gelirinin %10'u** (`ExpenseMatchDayPct`). Örnek: €2,6M bilet → −€260K.

### 3.10 Loan Interest — kredi faizi

Kalan kredi anaparası × **aylık %0,5** (`LoanInterestMonthlyPct`), her ayın 1'inde kasadan düşer; gelen kutusuna mesaj gelir. Kredi limiti başlangıç bütçesinin %10'u (€85M), oyunun her anında FINANCES › Debt and Loans'tan alınır ya da ödenir; açık artırma öncesinde de sorulur.

## 4. Kasa hareketleri (gelir-gider dışı)

**Loan Taken** ve **Loan Repaid**: kredi anaparasının alınması (+) ve ödenmesi (−). Kasayı oynatır, defterde görünür, ama gelir ve gider toplamlarına, kâr/zarara, Income ve Expenditure sekmelerine girmez; Summary'nin kasa grafiği bu satırlar sayesinde doğru çıkar.

## 5. Bir sezonun kaba dengesi

Gelir: kombine 30 + sponsorluk 48 + ürün 24 + TV ≈ 46 (lig) + Avrupa 14–28 + bilet ≈ 60 + maç günü ≈ 12 ≈ **€235–250M**. Gider: maaş ≈ 117 (yıllık yük kadar) + maç günü ≈ 6 + yol ≈ 1–2 + faiz (varsa) + galibiyet primleri (menajerin vadettiği kadar) + bonservisler. Sezon başı dağılımı (tesis + scouting + coaching + U21 ≈ €95M) sezonun ilk gününde defterde eksi olarak görünür; bu yüzden THIS SEASON ilk aylarda eksidir ve sezon ilerledikçe toparlar.

## 6. Henüz olmayanlar

Prize Money satırı ve sözleşme primleri (yukarıda), sezon sonunda kalan kasanın yeni sezon bütçesine devri, kombinenin bir önceki sezonun başarısına bağlanması, FFP ve Projection sekmeleri, yapay zekâ kulüplerinin defterini transfer gücünde kullanması.
