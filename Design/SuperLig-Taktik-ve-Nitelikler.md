# SuperLig — Taktiklerin Maça Etkisi · Oyuncu Niteliklerinin Maça Yansıması

Bu belge taktiğin maça etkisinin tek ve tam kaynağıdır. Menajerin seçtiği **stil, mentalite, maç talimatları ve diziliş** motorun hangi değişkenine, ne kadar girer; o değişken maçta ne işe yarar; FM'in personel notlarının (staff feedback) motordaki karşılığı nedir ve ölçüldüğünde ne değişir. İkinci kısım **oyuncu niteliklerinin** hangi bileşik puana dönüştüğünü ve o bileşiğin motorda nerede kullanıldığını anlatır. Bütün formüller koddaki hâliyle verilir (`MatchRatings.cs`, `MatchSim.cs`, `Tactic.cs`, `Lineup.cs`, `PositionFit.cs`, `AiTactics.cs`). Motorun genel işleyişi `SuperLig-MacMotoru` belgesindedir; motor belgesinin "Taktik düğmeleri nereye bağlı" bölümü bu belgenin özetidir. Yapay zekâ menajerin maç günü hazırlığı da buradadır (bölüm 9).

## 1. Belge nasıl okunur

**1.1 Düğmeler.** Motor "Gegenpress" ya da "Work ball into box" adını hiçbir yerde kullanmaz. Stil, mentalite, aşinalık ve on beş talimat maç başında `MatchRatings.DialsOf` ile 0–1 arası **düğmelere** çevrilir ve motor yalnız bu düğmeleri okur (bölüm 3). Sekiz düğmenin tabanı stilden gelir: **T** tempo, **D** direktlik, **W** genişlik, **P** pres, **R** risk, **F** ileri, **C** geçiş (Counter), **CounterPress** karşı pres (top kaybından sonra); mentalite bunlardan yedisini ve savunma hattını kaydırır (T, D, P, R, F, C, CounterPress, Line), talimat altısını (T, D, W, P, C, CounterPress) — R ve F'nin talimatı yoktur. On düğme yalnız talimattan gelir, talimat verilmemişse 0,5'tir (etkisiz; TimeWaste'te Standard mentaliteye göre 0,34–0,66): Line (savunma hattı), Dribble (çalım), Tackle (müdahale), TimeWaste (zaman geçirme), Reception (pas alımı: 0 ayağa … 1 boşluğa), Patience (sabır: 0 erken orta … 1 topu ceza sahasına kadar işle), LongShot (uzaktan şut: 0 Discourage … 1 Encourage), Shoot (ceza sahası içi şut seçimi; sabırdan türer), CrossFreq (orta sıklığı; sabırdan türer), Mark (markaj). Hücum odağı iki sayıya (FocusSide, FocusWide) çevrilir. `(x)⁺` = max(0, x). Koordinatlar takım bakışıdır: x hücum yönünde 0 (kendi kale çizgisi) … 105 (rakip kale çizgisi), y 0 … 68 (orta 34).

**1.2 Karar ve kura — bir çarpan ne demektir.** Topu tutan oyuncu her kararda seçeneklerine (her takım arkadaşına pas, ara pas, taşıma, şut, orta, bekleme, uzaklaştırma, degaj) 0–1 arası bir **fayda** biçer; en iyi dört pas dışındakiler elenir ve seçim kurayla yapılır: ağırlık = exp((fayda − en iyi fayda) / sıcaklık), sıcaklık 0,12 × (1 + 0,4 (T − 0,5) × 2) (tempoyla 0,07–0,17; Control Possession'da 0,09–0,13, bölüm 6.2). En iyi seçenek çoğunlukla ama her zaman değil seçilir. Bu belgedeki "×1,20" gibi çarpanlar bir seçeneğin faydasını çarpar; etkisi faydanın büyüklüğüne bağlıdır. Tipik bir pasın faydası 0,30 iken ×1,20 faydayı 0,06 artırır ve o pasın kuradaki ağırlığını exp(0,06 / 0,12) = ×1,65 yapar; ×0,80 ağırlığı ×0,61'e indirir. Yani %20'lik bir çarpan, aynı durumda o seçeneğin seçilme sıklığını kabaca %40–60 oynatır. Düğmenin konum değiştirdiği yerlerde (savunma hattı, pres tetiği, kanat çizgisi) etki doğrudan metredir.

**1.3 Ölçüm yöntemi.** Bütün ölçüler aynı yöntemle alınır: aynı kulüp (Brighton & Hove Albion, orta sınıf) kendisinin kopyasıyla oynar, tarafsız sahada (seyirci yok), aşinalık 100, mentalite Balanced. Talimat ölçüsünde ölçülen takım talimatı alır, rakip almaz; stil ve mentalite ölçüsünde iki tarafın taktiği yazılıdır. Her kademe ya da eşleşme 50 maçtır (pres 40) ve aynı tohum dizisiyle oynanır, böylece kademeler arasındaki fark yalnız talimattan gelir. 50 maçta ortalamanın gürültüsü xG için yaklaşık ±0,09, şut için ±0,6'dır; daha küçük farklar anlam taşımaz. Stil tabloları (4.5) şut seçimi tabanı 0,10, bitirici kayması +0,20 ve Gegenpress'in yumuşatılmış tabanıyla (3.1) ile (maç motoru §11.5, §14.3) alınmıştır; mentalite (5) ve talimat (6) tablolarındaki mutlak şut ve xG değerleri bu iki ayardan öncekidir (taban 0,08, kayma 0): kademeler arası oranlar ve yönler geçerlidir, bugünkü mutlak şut sayıları yaklaşık dörtte bir daha düşük, gol / xG oranı biraz daha yüksektir. Bütün tablolar şut kalibrasyonundan (maç motoru §23.9: şut eşiği 0,19, isabetsizlik uzaklığa göre) öncedir: bugün maç başına şut ≈ %14 daha az (Control Possession aynasında 26), şutların üçte biri isabetlidir; tablolardaki isabet yüzdeleri eski modelindir. "Kademeler denk" demek, kademelerin net xG farkının (atılan − yenen) bu gürültü içinde kalmasıdır: talimat oyunun biçimini değiştirir, tek başına bedava avantaj vermez.

## 2. Motor değişkenleri sözlüğü — neye yarar

Bu bölüm, sonraki bölümlerde "şu değişken ×1,2 olur" denirken o değişkenin maçta ne işe yaradığını anlatır. Her değişkenin yanında onu oynatan düğmeler yazılıdır.

**2.1 Karar süresi** (`NextDecision`; T, TimeWaste, C). Topu alan oyuncunun ilk kararına kadar geçen süre: 0,8–1,8 sn (kazanılan topta 0,6–1,4) × tempo çarpanı × zaman geçirme çarpanı × geçiş çarpanı × (1,12 − 0,25 × Decisions/20). Bu süre boyunca oyuncu topla güvenli yöne hareket eder (dikilmez). Kısa karar süresi topu rakip savunma yerleşmeden ileri taşır; uzun karar süresi arkadaşlara koşu ve açılma zamanı verir ama presçiye de yaklaşma zamanı verir. Sürüşte yeniden karar aralığı 2,0 sn (8 m'den uzun sürüşte 1,2 sn) aynı tempo çarpanıyla. Kale önünde, altıpasta ve bire birde karar süresi sabit ve kısadır; taktik bunu değiştirmez.

**2.2 Pres gelmeden pas** (bir dokunuş; T). Bir rakip 0,6 sn içinde 2,5 m'ye girecekse top bekletilmez: topu aldıktan (0,75 − 0,45 × Decisions/20) sn × (1,30 − 0,60 T) sonra karar gelir. Yüksek tempoda topu çabuk bırakır, düşük tempoda bir an fazla tutar ve presçiye yakalanabilir. Ayrıca 2,5 m içinde rakip varken karar 0,8 sn öne çekilir.

**2.3 Bekleme seçeneği** (`wait`; T, TimeWaste). Topu tutanın "şimdi oynamıyorum" seçeneği: baskısız 0,20 (76 m'den ileride 0,30), baskıda 0,06 (0,10), 88 m'den ileride 0,08, kale ağzında 0,02; kale önünde (kale çizgisine 11 m, orta çizgiden ±12 m) şut ya da ceza sahası içine pas varken ve bire birde bekleme seçenek değildir (maç motoru §11.11–12). Seçilirse oyuncu topla 3 m güvenli yöne kayar ve 0,7 sn sonra yeniden karar verir. Önü açık sürücüde (40 m'den ileride) ×0,25. Yüksek bekleme payı topu ayakta tutar, oyunu yavaşlatır, sahipliği uzatır; düşük payı her kararda bir şey yapmaya zorlar.

**2.4 Pas adayının faydası** (W, D, R ve talimatlar). Her takım arkadaşı (4–55 m) için fayda = hat açıklığı × alıcı serbestliği × ilerleme ödülü × uzaklık çarpanı × alıcı niteliği × durum çarpanları.

1. **Hat açıklığı** (`open`, 0–1): pas çizgisine rakiplerin yakınlığı (yerden pas) ya da varış bölgesinin boşluğu (havadan). Kapalı hatta pas seçilmez.
2. **Alıcı serbestliği** (`recv`, 0,30–1; R): alıcının 6 m içinde rakip yoksa 1; 2 m'de markajlıysa 0,30 + 0,25 R. Yüksek risk markajlı adama da pas attırır (top kaybı riskiyle), düşük risk yalnız boş adamı arar.
3. **İlerleme ödülü** (`pf`; D): pf = 0,52 + (0,256 + 0,26 D) × clamp(ilerleme / 30 m, −1, 1) + (son üçlüğe ileri pas 0,10) + (boş ileri arkadaş 0,10) — taban ve artış `MatchDirectProgress`. Eğim pas uzunluğuyla az oynar (D 0,01'de 0,259, 0,94'te 0,500): pas uzunluğu pasın nasıl ileri gittiğini değiştirir, kısa oynayan takım da son üçlüğe iner (3.9). Eğim düşükse yan ve geri pas ileri pas kadar iyidir (top çevrilir); yüksekse ileri pas açık ara öne geçer.
4. **Uzaklık çarpanı** (`distF`; D): 10 m'den kısa pas 0,6 + 0,04 × m; 10–35 m 1,0; 35 m'den uzun pas 0,37 (boş alıcıya 0,47) + 0,75 × (D − 0,5), en az 0,04; kanat değişimi 0,50. Uzun topun ne kadar kabul edildiğini belirler.
5. **Alıcı niteliği**: 0,75 + 0,25 × yaratma bileşiği/20.
6. **Durum çarpanları**: havadan pas (markajlı adama 0,29 + 0,22 dl, boş adama 0,405 + 0,25 dl, kanat değişimine 0,52 + 0,2 dl; dl = 1,7 × (D − 0,5)), geçişte ileri pas primi ve geri pas cezası (2.14), genişlik ve direktliğin kısa / uzun pas çarpanları (6.1, 6.3), hücum odağı (6.10), kaleci yalnız topu tutan kendi 35 m'sinde baskı altındayken pas adayıdır (30 m içinde ×0,85, 30–35 m ×0,5), pası yeni verene 6 sn içinde ileri gitmeyen geri dönüş pası ×0,55 (baskıda ×0,80).

**2.5 Havadan pas eşiği** (D). Uzaklığı 34 − 20 × (D − 0,5) m'yi geçen pas havadan atılır. Havadan top kesilmez ama hava düellosuna ve ikinci topa gider; yerden pas kesilebilir ama ayağa gelir.

**2.6 Pas hızı ve sapması** (T). Yerden pas hızı (12 + 0,14 × uzaklık, 10–22 m/s), havadan 17 m/s; ikisi de × (1 + 0,5 × (T − 0,5)). Hızlı pas rakibin kesme koşusundan kaçar ama alıcıya sert gelir. Sapma (Gauss, her eksende): 25 m'ye kadar yerden pas σ = 0,8 × (1,35 − 0,7 × kurma/20) × (0,7 + 0,6 T) m (T 0,5'te 0,52–0,94 m); 25 m'den uzun ya da havadan pas σ = (0,8 + 1,8 × (1 − uzun pas/20)) × (0,78 + 0,45 T) m, 30 m'den uzun havadan pasta ayrıca × (1 + (uzaklık − 30) / 40). Pasçının 2 m içinde rakip varsa sapma ×1,25. Sapma büyüdükçe top alıcının önüne değil yanına düşer; alıcı yetişemezse ya da rakip daha yakınsa top el değiştirir.

**2.7 Aceleye gelen pas** (T). Pasların bir bölümü yanlış yöne ve yanlış ağırlıkta çıkar: olasılık clamp(0,015 + 0,06 (T − 0,5) × 2; 0–0,10) × (1,3 − 0,6 × kurma/20) × (baskıda 1,6). Top alıcının 10 m içindeki en yakın rakibine doğru gider (yolun %60–100'ü), hızı ×0,6–1,3; alıcı o topa gitmez, en yakın savunmacı gider. T ≤ 0,375'te hiç yoktur.

**2.8 Kontrol** (T). Alıcı 3 m içindeyse topu tutma olasılığı 0,995 × (rakip 1,5 m'de 0,65, 3 m'de 0,85) × (0,95 + 0,05 × taşıma/20) × (84 m'den ileride 3 m'de rakip varsa 0,85) × (havadan düşen topta 4 m'de rakip varsa 0,80) × (aşırtmada 0,70 + 0,15 × taşıma/20) × (orta dışında takım arkadaşının pasında 1 − 0,10 (T − 0,5) × 2); sonuç en çok 1. Kontrol kaçarsa top boşta kalır ya da yakındaki rakibe geçer.

**2.9 Sürüş payı ve taşıma** (R, Dribble, C, W). Taşıma, açık bir koridora kısa koşudur. Taşıma faydası (0,14 + 0,46 × alan + 0,30 × (alan − 0,6)⁺ / 0,4) × (0,55 + 0,45 × taşıma/20) × bölge × durum (geçişte × (0,9 + 0,25 cf), 2.14) × (0,75 + 0,5 Dribble). Her oyuncunun bir sahiplikte **doğal sürüş payı** vardır: carryCap = ((12 + 10 × taşıma/20 + 8 R) × (rakip yarı sahasındaki ileri / kanat oyuncusu 1,4) × (0,8 + 0,4 Dribble) + (geçişte 4 + 8 C)) × (1 − 0,35 × yorgunluk) m. Payın yarısına kadar sürüş tam değerlidir, sonra faydası doğrusal erir (önü açıkken 0,45, değilse 0,25 tabanına) ve pas öne geçer. Büyük pay, topu tek oyuncunun uzun süre taşımasıdır (yarar ama kaybeder); küçük pay, topu hızla arkadaşa bırakmaktır.

**2.10 Çalım (yön kırma)** (Dribble). Topla süren oyuncu (kendi 40 m'si dışında, 2 m/s+) yanında ya da arkasında 2,6 m içinde kovalayan varken 8 sn'de bir (0,05 + 0,20 × Dribbling/20) × (0,6 + 0,8 Dribble) olasılıkla rakibi geçmeyi dener. Sonuç taşıma bileşiği ile rakibin savunma bileşiğinin düellosudur: eşit nitelikte sürücü %40 kazanır (`MatchDribbleBias`; 5 puan üstünse %56, tavan %70); kazanırsa rakip 1 sn geçilmiş sayılır ve sürücü 8 m kararlı sürüşle kaleye yönelir; kaybederse topu kaptırır. Art arda çalım zorlaşır: bu sahiplikte geçilen her rakip sonraki mücadeleyi kazanma olasılığını ×0,70 (`MatchDribbleChain`: %40 → %28 → %20), sürüş faydasını ×0,6 (`MatchCarryAfterBeat`) yapar — adam geçen topu arkadaşına verir (Motor §13.3).

**2.11 Ara pas eşiği** (R). Hattın arkasına koşan arkadaşa ara pas, hat açıklığı 0,45 − 0,25 R'nin üstündeyse yerden atılır; altındaysa ve hattın arkasında 6 m+ yer varsa aşırtma olur. Faydası × (0,7 + 0,6 R), geçişte ayrıca × cf (2.14). Yüksek risk daha kapalı hatlarda da ara pas dener.

**2.12 Şut faydası** (Shoot, LongShot, Patience, R). Shoot sabır düğmesinden türer (Hit early crosses 0,9 · Standard 0,5 · Work ball into box 0,1) ve ceza sahası içini yönetir; LongShot (Shots from distance: Discourage 0 · Balanced 0,5 · Encourage 1) ceza sahası dışını. Şut adayı xG'ye göre seçilir: fayda = 1,3 × xG × (22 m'den uzakta (0,5 + R) × max(0,05; 1 + 1,8 × (LongShot − 0,5))) + küçük primler (baskısız ceza sahası önü × 2 LongShot, uzaktan şut yeteneği × (0,5 + LongShot)). Zayıf yerden (18 m+, xG < 0,10) şut LongShot'a göre ×0,36 … ×1,8; kaleye 22 m içinde (kale ağzı hariç) zayıf pozisyon (xG < 0,18) × 0,9 × clamp(xG / 0,18, 0,25, 1) × (1,3 − 0,6 × (1 − Shoot)), iyi pozisyon × (1,15 − 0,3 × (1 − Shoot)); Hit early crosses (Patience < 0,5) ceza sahasındaki zayıf pozisyona ayrıca × (1 + 0,6 × (0,5 − Patience) × 2) (×1,6). Son 29 m'de yana / çapraz pas × (1,3 + 0,3 × (Patience − 0,5) × 2) (Work ball into box ×1,6, Hit early crosses ×1,0: top çevrilir ya da ilk fırsatta vurulur). Şut faydası, oyuncunun pas yerine ne sıklıkla vurduğunu belirler.

**2.13 Orta faydası** (W, CrossFreq, Patience). CrossFreq = 0,5 − 0,4 × sabır kademesi (Hit early crosses 0,9 · Standard 0,5 · Work ball into box 0,1). Kanattan son üçlükte orta = 0,8 × (0,07 + 0,035 × min(3, ceza sahasındaki arkadaş) + 0,09 × orta/20) × (0,5 + 1,0 W) × (0,1 + 1,8 CrossFreq) × bölge (88 m+ 1,0 / 78 m+ 0,8 + 0,1 k / geride 0,5 + 0,2 k; k = (CrossFreq − 0,5) × 2). Orta bölgesi x > 68 − 6k ve |y − 34| > 14 − 2k. Erken ortanın sapması: 74 m gerisinden açılan ortada σ × (1 + 0,05 × (74 − x)) (68 m'den ×1,3, 63 m'den ×1,55; `MatchEarlyCrossErr`, `MatchEarlyCrossFrom`) — erken orta çok ama isabetsiz.

**2.14 Geçiş** (`CounterActive`, `cf`, `cb`; C, P). Top kazanıldıktan sonraki 2 + 4 C sn her zaman geçiştir; ondan sonra 12 sn'ye kadar, rakibin savunması kurulmadıysa (topun ilerisinde 6 + 2 (C − 0,5) × 2'den az rakip saha oyuncusu) geçiş sürer. Geçişte ileri pasın (6 m+) faydası × cf, cf = 1 + (0,15 + 0,30 (1 − P)) × (0,5 + C); kendi 70 m'sinde geri pasın faydası × cb, cb = max(0,5; 1 − 0,5 (C − 0,5) × 2) (C < 0,5'te 1'in üstüne çıkar: topu tutan takım geçişte de geriye oynar); taşıma faydası × (0,9 + 0,25 cf) ve sürüş payı + 4 + 8 C m; ara pas faydası × cf; karar süresi (topu kazananınki dahil) × (1 − 0,35 (C − 0,5) × 2); koşucular 15 m'den itibaren ve topu tutan baskıdayken de hatta sprintle çıkar — sayısı geçiş düğmesinden: C ≥ 0,6 iki, 0,3 < C < 0,6 bir, C ≤ 0,3 hiç (şekil korunur); geçişte 25 m+ ileri pasın (uzun çıkış) faydası × (1 + 0,6 (C − 0,5) × 2) (×0,4 … ×1,6); geçişte 6 m+ ileri pasın sapması × (1 + 0,25 (C − 0,5)⁺ × 2) (kontrada acele: top kaybı).

**2.15 Blok kayması ve hücum şekli** (F, W). Hücumda takımın bloğu topu izler: kayma = clamp((top x − 36) × (0,62 + 0,25 F), −7, 46) m (adımda en çok 4 m). Hücum şeklinin eni: her oyuncunun y'si 34 + (ev y − 34) × (0,55 + 1,05 W) × (1 + 0,12 × FocusWide); kanat oyuncuları (top 35 m'yi geçince) çizgiye 19,4 − 20,8 W − 4 × FocusWide m'de durur (en az 2,5, en çok 22); uzak kanattaki bek çizgiye clamp(27,4 − 20,8 W; 8–26) m'de; hücum odağı bir kanattaysa takım o yana 6 m kayar; hücum ortası satırındaki kanat oyuncusu topu tutanın en az 4 + 6 F m önündedir ve top ortadayken (45 m+) yarı alana içeri kesme mesafesi (ters ayak 9 m, düz ayak 4 m) × (0,6 + 0,8 F) × clamp(1 − (W − 0,5) × 2; 0,2–1,8); son üçlükte top ortadayken kanatların ceza sahasındaki yeri ∓ 12 × (W − 0,5) m. Topu tutanın destek noktalarının yanal açıklığı aynı (0,55 + 1,05 W) ölçekle. Geniş şekil savunmayı açar ve uzun / kanat değişimi pasını kolaylaştırır; dar şekil kısa pas seçeneği ve top kaybında yakınlık verir.

**2.16 Bek itişi ve artçı savunma** (F, W). Bek itişi push = clamp(0,4 + 0,8 (F − 0,3) + 0,3 (W − 0,5) + (tek kanat adamı 0,3) + (hücum odağı alanında 0,30), 0, 1); bek x ≥ top − 4 + 22 × push (uzak kanattaki bek − 5 m; kurulumda en az min(top + 8, 26) m; en çok ofsayt çizgisi − 1 ve 88 m). Artçı: stoperler (ve F < 0,7 ise merkez DM) x ≤ 38 + 12 F + 0,3 × (top − 36) + (Line − 0,5) × 8. F ≥ 0,5 iken bek bindirir (aynı kanattaki kanat oyuncusu topla 58 m'yi geçince dışından topun 10 m önüne sprint) ve top kendi kanadındayken çizgideki kanat oyuncusunun en çok 10 m gerisine çıkar (en az 3 m gerisinde kalır); boşa koşucu sayısı 2; dönüşümlü olarak bir merkez orta saha topu tutanın 6 + 8 F m önüne (en çok 84 m) geç koşu yapar; top 68 m'yi geçince orta saha satırı da ceza sahası doldurmaya katılır (kanattaki orta saha uzak direğe, merkez orta saha top kanattayken yakın tarafta ceza yayı önüne, 82 m). F < 0,5 iken koşucu 1, ceza sahasını yalnız forvet ve hücum ortası satırı doldurur (koşarak giren yalnız onlardır). İleri düğmesi hücuma katılan kişi sayısıdır: yüksekse atak kalabalık, geride az kişi kalır.

**2.17 Pres tetiği ve presçiler** (P, CounterPress, W). Topa en yakın oyuncu (ilk presçi) top tetik mesafesi içindeyse ona koşar. Tetik kendi yarı sahamızda (top kalemize 55 m içinde) 14 + 14 P m (karşı pres penceresinde + 12 P × CounterPress), rakip yarı sahasında (55 m'den uzakta) 3 + 12 P m (topu yeni alana + 5, P < 0,5 ise + 2; taç kenarındakine + 3; karşı pres penceresinde + 10 × (CounterPress − 0,5) × 2 m: Gegenpress + 7, Park the Bus − 5); karşı pres penceresinde iki yarıda da + (0,5 − W) × 20 m. Yorgun presçinin tetiği × (1 − 0,6 × yorgunluk). İkinci presçi 15 m içinden; rakip yarı sahasında yalnız P ≥ 0,6, kendi yarımızda P ≥ 0,4 (top kalemize 30 m içinde her zaman); karşı pres penceresinde CounterPress ≥ 0,6 ise her zaman ve 15 + 10 × (CounterPress − 0,5) × 2 m'den (Gegenpress 22 m); onunla birlikte topa 22 m içindeki üçüncü presçi de gelir. **Karşı pres penceresi** top kaybından sonraki 2 + 4 CounterPress sn'dir: pencerede, rakip yarı sahasında, CounterPress ≥ 0,6 olan takımın savunmacısı topu yeni alana bekletmeden dalar (müdahale fırsatı × (1 + 0,7 × (CounterPress − 0,5) × 2); 2.21) ve ileri oyuncuların yerini koruması yalnız topa 25 m içindekiler içindir — uzaktakiler hemen döner. Büyük tetik topu tutana daha uzaktan basar: rakibin karar süresi kısalır, pası baskı altında (sapma ×1,25) çıkar, top yukarıda kazanılır; ama presçi yerinden çıktığı için arkasında alan kalır.

**2.18 Savunma hattı ve satır tavanları** (P, Line). Savunmada en geri hat (defans), topun şimdiki ve 1,5 sn sonraki yerinden kalemize yakın olanının (18 − 8 P) − (Line − 0,5) × 19 m gerisinde, 11 m ile 44 + 12 P + (Line − 0,5) × 10 (+ rakip kendi kalesine indikçe 8 m'ye kadar) + BlockVar arasında; blok merkezi (22 − 8 P) − (Line − 0,5) × 19 m geride, 9 ile 50 + (Line − 0,5) × 10 + BlockVar m arasında. BlockVar her top kaybında yeniden çekilen ± 7 m'lik sapmadır (N(0; 3,5)): blok kimi sahiplikte birkaç metre yukarıda basar, kiminde oturur. Orta saha hattın en çok 9 + 7 P m (top kendi üçlüğümüzdeyse 6 + 4 P) önünde, hücum ortası ve kanatlar 8 + 12 P, forvetler 10 + 18 P m. Yüksek hat ve sıkı tavanlar rakibi kendi yarısına sıkıştırır ve topu yukarıda kazandırır; arkada alan bırakır. Düşük hat arkayı kapatır, rakibe orta sahayı bırakır.

**2.19 Savunma bloğunun eni** (P, rakibin W). Savunmada her oyuncunun y'si 34 + (ev y − 34) × (0,50 + 0,20 P) × (1 + 0,25 (rakip W − 0,5)), üstüne topa doğru kayma (topun yanal sapmasının %45'i). Dar blok ortayı kapatır, kanadı bırakır; geniş hücum eden rakip bloğu açar.

**2.20 Adam alma menzili** (Mark). Top kalemize 80 m içindeyken tehdit eden rakipler (topa 32 m, kalemize 50 m içinde, topun 6 m gerisinden ileride) en yakın boş savunmacılara bağlanır (en çok round(4 + 2 Mark): Zonal 4 … Man-to-man 6, yapışkan çiftler). Savunmacının erişimi (8 + 10 × Marking/20) × (defans ve defansif orta saha satırı 1,1 · orta saha 1,0 · ileri 0,75) × (0,8 + 0,4 Mark) m; adamına kale tarafındaki mesafe 2,6 m (ceza sahasında 1,5) × (1,2 − 0,4 Mark). Markajlı alıcıya (rakip 1,8 m içinde) giden pasın sapması × (1 + 0,6 (Mark − 0,5) × 2); markajcı kendi adamına × (0,7 + 0,6 Mark) fırsatla dalar, faulü × (0,8 + 0,4 Mark). Geniş erişim ve yakın durma rakibin pasını zorlaştırır; adamı takip eden savunmacı bölgesini boşaltır, hareketle geçilir.

**2.21 Müdahale** (Tackle, CounterPress). Topu tutana en yakın iki savunmacı, 2,0 m içindeyse (üstüne gelen sürücüye 2,3 m) her adımda müdahale fırsatı bulur: %20 (ceza sahasında %30, altıpasta %55) × (üstüne gelen sürücüye 2,4) × (topu yeni alana 0,5) × (arkadan 0,35 + 0,5 × Tackling/20) × (arkadan yetişene 2) × (0,6 + 0,8 Tackle); gövdesine takılmış sürücüye sabit %60 (çarpansız); ceza sahası dışında koşu yönünde duran savunmacının fırsatı en az 0,80 × min(1; 0,6 + 0,8 Tackle) (`MatchTackleInPath`: Stay on feet 0,54 · Standard ve Get stuck in 0,80). Karşı pres penceresinde (2.17), rakip yarı sahasında, CounterPress ≥ 0,6 olan takım topu yeni alana bekletmez (0,5 çarpanı yok) ve fırsat × (1 + 0,7 × (CounterPress − 0,5) × 2) (Gegenpress ×1,49). Kazanma olasılığı Logistic(eğim × (savunma − taşıma) − 0,32 × (Tackle − 0,5) × 2) (`MatchTackleRash`: eşit nitelikte Stay on feet %56 · Standard %50 · Get stuck in %44 — adamına giren sık dalar ama daha kolay geçilir; topla üstüne gelen sürücüye karşı taban %60'tır: %66 · %60 · %54 — `MatchDribbleBias`); faul olasılığı × müdahale talimatı (Stay on feet 1,0 · Standard 1 · Get stuck in 1,2) × pres (1 − 0,6 × (Press − 0,5)) (ayrıca Aggression, Dirtiness, arkadan ×1,6; sarı kartı olan oyuncu ×0,75); geçilen savunmacı 1,0 × (0,25 + 1,5 Tackle) sn yerinden çıkmış sayılır (Get stuck in 1,6, Stay on feet 0,4). Sık müdahale daha çok top kazanır ama müdahale başına daha azını, çok faul verir; müdahale başına faul olasılığı talimat ve presle az oynar (takımlar arası faul farkı dar kalır — Motor §13.4).

**2.22 Enerji bedeli** (P). Topsuz koşu enerjisi × (0,8 + 0,4 P), presçinin ayrıca ×1,2. Enerji düştükçe hız, tetik ve etkin nitelikler düşer; çok pres yapan takım maç sonunda daha yorgundur.

## 3. Düğmelerin hesaplanması

**3.1 Stil tabanı.** Sekiz düğme stilden gelir:

| Stil | T tempo | D direkt | W genişlik | P pres | R risk | F ileri | C geçiş | CounterPress karşı pres |
|---|---|---|---|---|---|---|---|---|
| Gegenpress | 0,60 | 0,45 | 0,50 | 0,70 | 0,50 | 0,60 | 0,60 | 0,85 |
| Control Possession | 0,40 | 0,25 | 0,45 | 0,55 | 0,40 | 0,55 | 0,35 | 0,60 |
| Wing Play | 0,55 | 0,50 | 0,80 | 0,50 | 0,50 | 0,60 | 0,50 | 0,50 |
| Counter Attack | 0,50 | 0,70 | 0,55 | 0,30 | 0,55 | 0,45 | 0,85 | 0,35 |
| Park the Bus | 0,40 | 0,60 | 0,40 | 0,20 | 0,30 | 0,30 | 0,65 | 0,25 |

**3.2 Mentalite** kaydırır: m = −2 (Very Defensive) … +2 (Very Attacking); T + 0,05 m, R + 0,10 m, F + 0,10 m, P + 0,05 m, D + 0,03 m, C + 0,05 m, CounterPress + 0,05 m, Line + 0,05 m. Genişlik mentaliteden etkilenmez. İki uç arasında risk ve ileri 0,40, tempo, pres ve geçiş 0,20, direktlik 0,12 fark vardır (bölüm 5).

**3.3 Aşinalık** sekiz stil düğmesini nötre çeker: k = 0,5 + 0,5 × aşinalık/100; düğme = 0,5 + (düğme − 0,5) × k. Aşinalık 100'de stil tam, 0'da stilin yarısı silinir (Gegenpress P 0,80 → aşinalık 40'ta 0,5 + 0,30 × 0,7 = 0,71). Aşinalık ayrıca her oyuncunun etkin değerine takım çarpanı olarak girer: Coord = 0,96 + 0,04 × aşinalık/100 (bölüm 8.2). İnsan kulübünde aşinalık = oynanan dizilişin değeri × %40 + stilin değeri × %40 + mentalitenin değeri × %20 (kulübün seçenek başına tuttuğu değerler — kayıtlı özel dizilişleri dâhil; kayıtsız şekilde diziliş payı 40 — tasarım belgesi §11.7); yapay zekâ kulübünde oynanan stilin değeri (§9).

**3.4 Talimatlar** aşinalıktan sonra, aşinalıktan bağımsız eklenir (talimat anlık emirdir, stil gibi öğrenilmez). Kademe k = −2 … +2; üç kademelilerde −1 … +1:

| Talimat (ekran adı) | Kademeler | Düğme | Formül |
|---|---|---|---|
| Attacking width | Very narrow · Narrow · Normal · Wide · Very wide | W | W + 0,12 k |
| Tempo | Much lower · Lower · Standard · Higher · Much higher | T | T + 0,12 k |
| Passing directness | Much shorter · Shorter · Standard · More direct · Much more direct | D | D + 0,12 k |
| Pass reception | Pass to feet · Balanced · Pass into space | Reception | 0,5 + 0,5 k (0 / 0,5 / 1) |
| Shots from distance | Discourage · Balanced · Encourage | LongShot | 0,5 + 0,5 k (0 / 0,5 / 1) |
| Dribbling | Discourage · Balanced · Encourage | Dribble | 0,5 + 0,40 k (0,1 / 0,5 / 0,9) |
| Time wasting | Never · Standard · More often | TimeWaste | More often 1 · Never en çok 0,5 (min(0,5; 0,5 − 0,08 m)) · Standard 0,5 − 0,08 m (mentalite); maç durumu motorda (6.6); menajer takımında mentalite değişince kendiliğinden (6.6) |
| Attacking transition | Hold shape · Standard · Counter-attack | C | stil tabanı + 0,05 m + 0,35 k |
| Patience | Hit early crosses · Standard · Work ball into box | Patience, Shoot, CrossFreq | Patience 0,5 + 0,5 k (0 / 0,5 / 1); Shoot 0,5 − 0,40 k (0,9 / 0,5 / 0,1); CrossFreq 0,5 − 0,40 k (0,9 / 0,5 / 0,1) |
| Attacking focus | Left wing · Both wings · Mixed · Through the middle · Right wing | FocusSide, FocusWide | Left −1 / Right +1; Both wings +1 / Through the middle −1; Mixed 0, 0 |
| Pressing | Much less · Less · Normal · More · Much more | P | P + 0,12 k |
| Defensive transition | Regroup · Standard · Counter-press | CounterPress | stil tabanı + 0,05 m + 0,35 k |
| Defensive line | Much lower · Lower · Standard · Higher · Much higher | Line | 0,5 + 0,20 k + 0,05 m (0,1 … 0,9; mentalite ±0,10) |
| Tackling | Stay on feet · Standard · Get stuck in | Tackle | 0,5 + 0,40 k (0,1 / 0,5 / 0,9) |
| Marking | Zonal · Looser · Normal · Tighter · Man-to-man | Mark | 0,5 + 0,20 k (0,1 … 0,9) |

Bütün düğmeler sonda 0–1'e kırpılır. Bir kademe (±0,12) stiller arası farkın yaklaşık yarısıdır: Control Possession'ın genişliği 0,45, Very wide ile 0,69 (Wing Play 0,80'e yakın); presi 0,55, Much more ile 0,79 (Gegenpress 0,70; Gegenpress'in tabanı 0,80 / tempo 0,65 / risk 0,55 idi — aynası 23–26 şut ve maç başına 4 gol veriyordu, 0,70 / 0,60 / 0,50 ile 20 şut; pres aynasının açıklığı pres yapısındadır, maç motoru §24.1). Talimat stili ezmez ama belirgin oynatır. Eski kayıtta beş kademeli yazılmış üç kademeli talimatlar (şut, orta, çalım) yüklenirken ±1'e kırpılır.

**3.5 Örnek.** Gegenpress, Attacking (m = +1), aşinalık 60 (k = 0,8), talimatlar Wide (+1) ve Much more pressing (+2): T = 0,5 + (0,70 − 0,5) × 0,8 = 0,66; D = 0,5 + (0,48 − 0,5) × 0,8 = 0,48; W = 0,5 + 0 + 0,12 = 0,62; P = 0,5 + (0,85 − 0,5) × 0,8 + 0,24 = 1,0 (kırpıldı); R = 0,5 + (0,65 − 0,5) × 0,8 = 0,62; F = 0,5 + (0,70 − 0,5) × 0,8 = 0,66; C = 0,5 + (0,60 − 0,5) × 0,8 = 0,58.

**3.6 Maç içinde değişim.** Stil ya da mentalite değişikliği (`ApplyTactic`) hemen uygulanır; aşinalık yeni seçime göre yeniden hesaplanır — insan takımında oynanan dizilişin, stilin ve mentalitenin birleşik puanı (%40 / %40 / %20; mentalite değişimi ve sahadaki şeklin değişmesi de puanı değiştirir), yapay zekâ kulübünde geçilen stilin kendi aşinalığı (§9; mentalite değişimi değiştirmez) —, düğmeler o aşinalıkla yeniden kurulur ve Coord yeniden hesaplanır. Ceza ya da yarılanma yoktur; eski seçime dönünce eski değer geri gelir. Talimat paketi (`ApplyInstructions`) 180 + 0–120 sn sonra yerleşir (`SettleInstructions`: oyuncular talimatı sahada ancak böyle alır); aynı paket ikinci kez gelirse süre yeniden başlamaz. Bağırışlar 10–15 dakika için tempo, pres, risk, hat, müdahale ve ileri düğmelerine küçük paylar ekler (Maç Motoru §19). **Eksik adam** (kırmızı kart, değişiksiz sakatlık) düğmeleri yeniden kurar: fazla olan takım adam başına P + 0,12, Line + 0,06, W + 0,08, R + 0,04; eksik takım adam başına P − 0,15, Line − 0,08, W − 0,08, T − 0,04, D + 0,08; eksik takımın etkin değerleri adam başına ×0,96, enerjisi adam başına %12 hızlı iner; fazla takımın alıcıları adam başına ×1,10 daha serbest sayılır, şut xG'si ×1,08.

**3.7 Takım çarpanları.** Maç başında takım için üç sabit çekilir ve her oyuncunun her etkin değerine girer (bölüm 8.2): günün takım formu DayForm = 1 + N(0; 0,04); ev sahibi Boost = 1 + 0,008 + 0,022 × seyirci doluluğu × rastgele(0,5–1,5) (deplasmanda 1); galibiyet primi iki takımda da ayrıca × (1 + 0,02 × √min(1, prim / aylık maaş yükü) × rastgele(0,5–1,5)); Coord (3.3).

**3.8 Yapay zekânın stili ve talimatları.** Yapay zekâ menajerin maç günü hazırlığı — karakter, stil (kadro uyumu, sezonluk zar), mentalite, bağlama göre stil, maç talimatları (stilin çekirdeği + kulübün serbest talimatları) — §9'dadır; maç içi yönetimi (skora ve süreye göre mentalite ve talimat paketleri, değişiklik, bağırış) Maç Motoru §18.7'dedir. Yapay zekânın talimatları insanınkiyle aynı düğmelere girer (bu belgenin 3. ve 6. bölümleri).

**3.9 Taktik payı (ödünleşim).** Karar: her taktik ayarı bir ödünleşimdir — hiçbir stil, mentalite ya da talimat kademesi ortalamada kazandırmaz (ölçü 6.16; Maç Motoru §22.13, §23.16). Şut sayısını artıran ayar şut kalitesinden öder: her takımın düğmelerinden bir **taktik payı** hesaplanır ve açık oyun şutunun gol logitine vuran takımın payı − rakibin payı farkının yarısı eklenir (penaltı, serbest vuruş ve korner kafası hariç). Terim görelidir — aynı taktikle oynayan iki takımda sıfırdır, maçın toplam golünü değiştirmez.

Pay = Σ katsayı × (düğme − 0,5) × 2 (`MatchTacticTrade`):

| Düğme | Katsayı | Anlamı |
|---|---|---|
| T tempo, 0,5'in altı | −0,25 | ağır tempo: sabırla işlenmiş pozisyon (pay artar) |
| T tempo, 0,5'in üstü | +0,55 | yüksek tempo: savunma yerleşmeden gelen pozisyon (pay artar) |
| D pas uzunluğu | −0,33 | direkt oyun: çok ama zor pozisyon |
| C geçiş | −0,40 | kontraya çıkan: çok ama aceleyle; adam gönderdiği için arkası açık |
| Dribble çalım | −0,13 | çalımcı takım: zor pozisyondan vuruş |
| W genişlik | +0,30 | geniş oyun savunmayı açar |
| P pres, 0,5'in altı | −0,85 | geride bekleyen: rakip kalabalığın içinden vurur (pay artar) |
| P pres, 0,5'in üstü | −0,20 | önde basan: geçilince temiz pozisyon verir |
| Line savunma hattı | −0,28 | yüksek hat: arkası açık |
| F ileri | −0,20 | ileri çıkan takım arkada az adam bırakır |
| Patience sabır | +0,10 | topu ceza sahasına kadar işleyen: az ama temiz pozisyon |

Stillerin payı (Balanced, talimatsız): Gegenpress −0,06 · Control Possession +0,27 · Wing Play +0,20 · Counter Attack −0,02 · Park the Bus +0,39. Mentalitenin payı (beş stilin ortalaması): Very Defensive +0,54 · Defensive +0,33 · Balanced +0,16 · Attacking 0,00 · Very Attacking −0,15. Örnek: Control Possession (+0,27) ile Counter Attack (−0,02) karşılaşınca fark 0,29'dur — Control Possession'ın şutunun gol logiti +0,14 (olasılık oranı ×1,16), Counter Attack'inki −0,14 (×0,87); Counter Attack daha çok şut atar, goller denk gelir.

## 4. Stiller

Stil sekiz düğmenin tabanıdır (3.1); bu bölüm her stilin bu tabanla motor değişkenlerinde aldığı değerleri ve ölçülen sonucu verir. Değerler Balanced, aşinalık 100, talimatsızdır.

**4.1 Stillerin türetilmiş değerleri.**

Topa sahipken:

| Stil | Havadan eşiği | İlerleme eğimi | Kanat çizgiye | Hücum eni | Karar süresi | Geçiş penceresi | cf / cb |
|---|---|---|---|---|---|---|---|
| Gegenpress | 35,0 m | 0,373 | 9,0 m | ×1,08 | ×0,86 | 4,4 sn | ×1,26 / ×0,90 |
| Control Possession | 39,0 m | 0,321 | 10,0 m | ×1,02 | ×1,14 | 3,4 sn | ×1,24 / ×1,15 |
| Wing Play | 34,0 m | 0,386 | 2,8 m | ×1,39 | ×0,93 | 4,0 sn | ×1,30 / ×1,00 |
| Counter Attack | 30,0 m | 0,438 | 8,0 m | ×1,13 | ×1,00 | 5,4 sn | ×1,49 / ×0,65 |
| Park the Bus | 32,0 m | 0,412 | 11,1 m | ×0,97 | ×1,14 | 4,6 sn | ×1,45 / ×0,85 |

Top rakipteyken:

| Stil | Pres tetiği kendi / rakip yarı | Hat (top −) | Forvet (hat +) | Blok eni | Artçı (top 36) | Bek itişi | Koşucu | Karşı pres penceresi · yer koruma | Pencerede rakip yarı tetik · 2. presçi | Pencerede müdahale |
|---|---|---|---|---|---|---|---|---|---|---|
| Gegenpress | 23,8 / 11,4 m | 12,4 m | 22,6 m | ×0,64 | 45,2 m | 0,64 | 2 | 5,4 sn · 3,6 sn | + 4,2 m · 17,1 m | hemen, ×1,49 |
| Control Possession | 21,7 / 9,6 m | 13,6 m | 19,9 m | ×0,61 | 44,6 m | 0,59 | 2 | 4,4 sn · 2,8 sn | + 1,2 m · 15,6 m | hemen, ×1,14 |
| Wing Play | 21,0 / 9,0 m | 14,0 m | 19,0 m | ×0,60 | 45,2 m | 0,73 | 2 | 4,0 sn · 2,5 sn | + 0 · (P ≥ 0,6 yok) | — |
| Counter Attack | 18,2 / 6,6 m | 15,6 m | 15,4 m | ×0,56 | 43,4 m | 0,54 | 1 | 3,4 sn · 2,1 sn | − 1,8 m · yok | — |
| Park the Bus | 16,8 / 5,4 m | 16,4 m | 13,6 m | ×0,54 | 41,6 m | 0,37 | 1 | 3,0 sn · 1,8 sn | − 3,0 m · yok | — |

Sütunlar: havadan eşiği 34 − 20 × (D − 0,5) (2.5); kanat oyuncusunun çizgiye uzaklığı 19,4 − 20,8 W ve hücum şeklinin eni 0,55 + 1,05 W (2.15); karar süresi çarpanı 1 + 1,4 × (0,5 − T) (2.1); ilerleme eğimi 0,256 + 0,26 D (2.4); pres tetiği 14 + 14 P / 3 + 12 P (rakip yarıda topu yeni alana + 5, P < 0,5 ise + 2; 2.17); savunma hattının topa uzaklığı 18 − 8 P ve forvet tavanı 10 + 18 P (2.18); savunma bloğunun eni 0,50 + 0,20 P (2.19); artçı 38 + 12 F ve bek itişi (2.16); geçiş penceresi 2 + 4 C, ileri pas primi cf ve geri pas çarpanı cb (2.14); karşı pres penceresi 2 + 4 CounterPress ve ileri oyuncuların yerini koruması 1 + 3 CounterPress (2.17), pencerede rakip yarı sahasında tetik eki 10 × (CounterPress − 0,5) × 2 ve ikinci presçi menzili 15 + 10 × (CounterPress − 0,5) × 2 (CounterPress ≥ 0,6; 2.17), pencerede topu yeni alana hemen müdahale × (1 + 0,7 × (CounterPress − 0,5) × 2) (2.21).

**4.2 Stillerin karakteri.**

1. **Gegenpress** en hızlı karar veren (×0,86), en yukarıdan basan ve topu kaybettiği yerde geri isteyen stildir: kendi yarımızda 24 m'den, rakip yarısında 11 m'den (topu yeni alana 16 m) basar, rakip yarısında ikinci presçiyi de gönderir (P ≥ 0,6), hattı topun 12,4 m gerisinde tutar ve forvetler hattın 23 m önünde kalır. Karşı pres tabanı 0,85: top kaybından sonraki 5,4 sn'de rakip yarıdaki tetik + 4,2 m (16 m; topu yeni alana 21 m), ikinci presçi 17,1 m'den, topu kazanana bekletmeden dalınır (müdahale fırsatı ×1,49), topa 25 m içindeki ileri oyuncular 3,6 sn yerini korur. Topsuz koşu enerjisi ×1,08 (en yorucu). Yüksek tempo aceleye gelen pası %2,7'ye çıkarır (6.2). Ölçü (50'şer maç): rakip yarıdaki top kaybının 5 sn içinde orada geri kazanılma payı Gegenpress %18–19 (Control Possession %13, Wing Play %8, Counter Attack %7, Park the Bus %5); rakip yarıda top kaybı 93–97 / maç (Control Possession aynası 71–72). Sonuç: top çok el değiştirir, maç açık ve hızlıdır (aynası hâlâ en açık eşleşme — maç motoru §24.1).
2. **Control Possession** en yavaş (×1,14) ve en kısa oynayan stildir: havadan eşiği 39 m, ilerleme eğimi 0,321 (stillerin en düşüğü), kısa pas ×1,15 ve baskısız geri pas ×0,875 (6.3). Geçişte bile topu tutar (C 0,35: geri pas ×1,15). Aceleye gelen pas neredeyse yoktur (%0,3). Sonuç: en yüksek pas isabeti ve topla oynama, az ama temiz pozisyon.
3. **Wing Play** genişlikle tanımlanır (W 0,80): kanat oyuncuları çizgiye 2,8 m, hücum şekli ×1,39, uzak kanattaki bek çizgiye 10,8 m, orta faydası ×1,30, kanattaki boş adama pas ×1,30, kısa pas ×0,79 ve uzun pas ×1,21 (6.1); bek itişi en yüksek (0,73: bek topun 12 m önünde). Rakibin savunma bloğunu %7,5 açar. Sonuç: en çok orta, kanat değişimi ve kafa pozisyonu.
4. **Counter Attack** en direkt (havadan eşiği 30 m, ilerleme eğimi 0,438) ve en uzun geçişi olan stildir (C 0,85: pencere 5,4 sn, rakip bloğu kurulana kadar 12 sn'ye uzar; ileri pas ×1,49, geri pas ×0,65, karar ×0,76). Presi düşük (rakip yarısında 6,6 m'den basar, forvetler adam alır), hattı derindir. Sonuç: az topla oynar, kazandığı topu hızla ileri taşır.
5. **Park the Bus** en derin ve en kapalı stildir: hat topun 16,4 m gerisinde, forvet hattın yalnız 13,6 m önünde, pres tetiği 16,8 / 5,4 m, blok eni ×0,54, artçı 41,6 m, bek itişi 0,37 (bek topun yalnız 4 m önünde; diğer stillerde 8–12 m), koşucu 1. Risk 0,30: markajlı adama pas az, uzaktan şut ×0,80. Sonuç: az şut verir, az şut atar.

**4.3 Risk düğmesi (R).** Talimatı yoktur; stil ve mentaliteden gelir (mentalite kademe başına ± 0,10). Topu tutanın cesaretidir.

| Stil | R | Markajlı alıcı (2 m) | Ara pas eşiği | Ara pas faydası | Uzaktan şut | Sürüş payına + 8 R | Kendi üçlüğünde taşıma |
|---|---|---|---|---|---|---|---|
| Gegenpress | 0,55 | 0,438 | 0,312 | ×1,03 | ×1,05 | 4,4 m | ×1,02 |
| Control Possession | 0,40 | 0,400 | 0,350 | ×0,94 | ×0,90 | 3,2 m | ×0,96 |
| Wing Play | 0,50 | 0,425 | 0,325 | ×1,00 | ×1,00 | 4,0 m | ×1,00 |
| Counter Attack | 0,55 | 0,438 | 0,312 | ×1,03 | ×1,05 | 4,4 m | ×1,02 |
| Park the Bus | 0,30 | 0,375 | 0,375 | ×0,88 | ×0,80 | 2,4 m | ×0,92 |

Formüller: markajlı alıcının serbestliği 0,30 + 0,25 R (2.4); ara pas eşiği 0,45 − 0,25 R ve faydası × (0,7 + 0,6 R) (2.11); 22 m'den uzak şut × (0,5 + R) ve baskısız 20 m+ şuta + 0,02 R × 2 Shoot (2.12); sürüş payına + 8 R m (2.9); kendi üçlüğünde (35 m'ye kadar) taşıma × (0,8 + 0,4 R). Yüksek risk markajlı adama, kapalı hatta ara pasa ve uzaktan şuta daha çok gider; top kaybı da artar.

**4.4 İleri düğmesi (F).** Talimatı yoktur; stil ve mentaliteden gelir (mentalite kademe başına ± 0,10). Hücuma kaç kişinin katıldığıdır.

| Stil | F | Hücumda blok kayması (top 75 m) | Artçı (top 60 m) | Bek itişi | Bek (top 60 m) | Koşucu / ceza sahasına giren satır |
|---|---|---|---|---|---|---|
| Gegenpress | 0,60 | 30,0 m | 52,4 m | 0,64 | 70,1 m | 2 / orta saha satırı da |
| Control Possession | 0,55 | 29,5 m | 51,8 m | 0,59 | 68,9 m | 2 / orta saha satırı da |
| Wing Play | 0,60 | 30,0 m | 52,4 m | 0,73 | 72,1 m | 2 / orta saha satırı da |
| Counter Attack | 0,45 | 28,6 m | 50,6 m | 0,54 | 67,8 m | 1 / forvet ve hücum ortası |
| Park the Bus | 0,30 | 27,1 m | 48,8 m | 0,37 | 64,1 m | 1 / forvet ve hücum ortası |

Formüller (2.15, 2.16): blok kayması (top − 36) × (0,62 + 0,25 F); artçı x ≤ 38 + 12 F + 0,3 × (top − 36); bek itişi clamp(0,4 + 0,8 (F − 0,3) + 0,3 (W − 0,5), 0, 1) ve bek x ≥ top − 4 + 22 × itiş (uzak kanattaki bek − 5 m); F ≥ 0,5 iken bek bindirir ve içeriden koşar (top kendi kanadındayken çizgideki kanat oyuncusunun en çok 10 m gerisine çıkar), boşa koşucu 2, bir merkez orta saha dönüşümlü olarak topun 6 + 8 F m önüne geç koşu yapar, top 68 m'yi geçince orta saha satırı da ceza sahası doldurmaya katılır; F < 0,5 iken bek çaprazda 8 m geride durur, koşucu 1. Hücum ortası satırındaki kanat oyuncusu topu tutanın en az 4 + 6 F m önündedir, içeri kesme mesafesi × (0,6 + 0,8 F). F ≥ 0,7 ise merkez DM de artçıdan çıkar. Yüksek F atağı kalabalıklaştırır, top kaybında geride az kişi bırakır.

**4.5 Ölçü: stiller.** 50'şer maç, aynı kulübün iki kopyası, Balanced, tarafsız (1.3). Önce her stilin kendi aynasıyla oyunu (stilin maç biçimi), sonra eşleşmeler (A'nın gözünden).

| Ayna | Pas / isabet | Şut | xG | Gol | Orta | Son üçlüğe giriş | Kazanılan müdahale | Faul |
|---|---|---|---|---|---|---|---|---|
| Gegenpress v Gegenpress | 553 / %75 | 20,7 | 2,08 | 1,82 | 34 | 50 | 80 | 12,7 |
| Control Possession v Control Possession | 567 / %84 | 13,8 | 1,35 | 1,24 | 25 | 34 | 68 | 10,6 |
| Wing Play v Wing Play | 537 / %80 | 15,8 | 1,54 | 1,30 | 33 | 37 | 66 | 10,4 |
| Counter Attack v Counter Attack | 527 / %82 | 16,0 | 1,42 | 1,09 | 36 | 34 | 64 | 9,0 |
| Park the Bus v Park the Bus | 553 / %89 | 10,4 | 0,87 | 0,92 | 25 | 23 | 53 | 8,5 |

| A v B | G-B-M (A) | Topla oynama A | Pas isabeti A / B | Şut A / B | xG A / B | Gol A / B | Orta A / B | Son üçlüğe giriş A / B |
|---|---|---|---|---|---|---|---|---|
| Gegenpress v Control Possession | 23-10-17 | %47 | %77 / %81 | 19,8 / 15,4 | 1,90 / 1,49 | 1,64 / 1,44 | 32 / 29 | 46 / 38 |
| Gegenpress v Wing Play | 17-13-20 | %51 | %79 / %77 | 18,9 / 17,0 | 1,81 / 1,80 | 1,28 / 1,70 | 34 / 33 | 47 / 40 |
| Gegenpress v Counter Attack | 18-13-19 | %60 | %83 / %74 | 16,6 / 16,5 | 1,53 / 1,68 | 1,12 / 1,30 | 31 / 31 | 44 / 34 |
| Gegenpress v Park the Bus | 20-12-18 | %56 | %84 / %80 | 15,3 / 14,3 | 1,34 / 1,38 | 1,32 / 1,30 | 33 / 26 | 41 / 27 |
| Control Possession v Wing Play | 12-17-21 | %55 | %86 / %79 | 13,1 / 15,0 | 1,25 / 1,59 | 1,12 / 1,54 | 26 / 32 | 35 / 38 |
| Control Possession v Counter Attack | 6-27-17 | %66 | %90 / %76 | 10,0 / 14,6 | 0,84 / 1,50 | 0,82 / 1,28 | 24 / 29 | 27 / 30 |
| Control Possession v Park the Bus | 10-22-18 | %62 | %91 / %83 | 10,1 / 9,8 | 0,95 / 0,98 | 0,74 / 0,92 | 26 / 22 | 28 / 21 |
| Wing Play v Counter Attack | 14-15-21 | %57 | %84 / %79 | 15,0 / 14,5 | 1,40 / 1,42 | 0,96 / 1,34 | 36 / 33 | 38 / 32 |
| Wing Play v Park the Bus | 13-17-20 | %52 | %84 / %85 | 13,1 / 11,1 | 1,16 / 1,11 | 1,00 / 1,18 | 36 / 26 | 36 / 25 |
| Counter Attack v Park the Bus | 16-20-14 | %42 | %82 / %89 | 14,5 / 10,8 | 1,18 / 0,96 | 1,08 / 0,98 | 35 / 25 | 32 / 23 |

Okuma (xG burada bitirici payıyla ölçülür — motor q'yu toplar —, şut seçimi tabanı 0,10 ve bitirici kayması +0,20 ile; bkz. maç motoru §11.5, §14.3): stillerin biçimi belirgin. Gegenpress maçı açar (aynasında iki taraf 21 şut, %75 isabet, maç başına 3,6 gol — tabanı yumuşatılmış hâliyle; bilinen zayıflık, maç motoru §24.1), Park the Bus kapatır (10 şut, 0,87 xG). Control Possession Gegenpress dışındaki eşleşmelerde %55–66 topla oynar ve %86–91 isabetle pas atar; Gegenpress'e karşı bile isabeti (%81) rakibinkinden yüksektir. Counter Attack topu rakibe bırakır (%34–43 topla oynama), Wing Play hemen her eşleşmede en çok ortayı yapar. Şut sayıları gerçek ölçektedir (Gegenpress dışında 10–17). xG'de (net, gürültü ±0,13): Counter Attack Gegenpress'i (+0,15), Control Possession'ı (+0,66) ve Park the Bus'ı (+0,22) geçer, Wing Play'le berabere; Gegenpress Control Possession'ı (+0,41) geçer, Wing Play ve Park the Bus'la berabere; Wing Play Control Possession'ı (+0,34) geçer. Dört eşleşmenin net xG toplamı: Counter Attack +1,05, Gegenpress +0,23, Wing Play +0,38, Park the Bus −0,27, Control Possession −1,44 — Control Possession hücumda en zayıf (derin bloğa karşı pozisyon üretemiyor: Counter Attack'a 10 şut, 0,84 xG), Counter Attack en güçlü; denge çalışması sıradaki iş.

## 5. Mentalite

**5.1 Kayma.** Mentalite kademesi m (Very Defensive −2 … Very Attacking +2) stil tabanına eklenir (3.2): T + 0,05 m, R + 0,10 m, F + 0,10 m, P + 0,05 m, D + 0,03 m, C + 0,05 m, CounterPress + 0,05 m, Line + 0,05 m. Genişlik değişmez. Mentalite tek başına bir talimat değil, altı düğmenin birlikte kaymasıdır: en çok risk ve ileri (topu tutanın cesareti, hücuma katılan kişi sayısı), sonra tempo, pres ve geçiş oynar.

**5.2 Kademelerin türetilmiş değerleri** (Control Possession tabanında):

| Mentalite | T | D | P | R | F |
|---|---|---|---|---|---|
| Very Defensive | 0,30 | 0,19 | 0,45 | 0,20 | 0,35 |
| Defensive | 0,35 | 0,22 | 0,50 | 0,30 | 0,45 |
| Balanced | 0,40 | 0,25 | 0,55 | 0,40 | 0,55 |
| Attacking | 0,45 | 0,28 | 0,60 | 0,50 | 0,65 |
| Very Attacking | 0,50 | 0,31 | 0,65 | 0,60 | 0,75 |

| Mentalite | Karar süresi | Pres tetiği kendi / rakip | Hat (top −) | Forvet (hat +) | Markajlı alıcı | Ara pas eşiği / faydası | Uzaktan şut | Artçı (top 36) | Bek itişi | Koşucu |
|---|---|---|---|---|---|---|---|---|---|---|
| Very Defensive | ×1,28 | 20,3 / 8,4 m | 14,4 m | 18,1 m | 0,350 | 0,400 / ×0,82 | ×0,70 | 41,4 m | 0,43 | 1 |
| Defensive | ×1,21 | 21,0 / 9,0 m | 14,0 m | 19,0 m | 0,375 | 0,375 / ×0,88 | ×0,80 | 43,0 m | 0,51 | 1 |
| Balanced | ×1,14 | 21,7 / 9,6 m | 13,6 m | 19,9 m | 0,400 | 0,350 / ×0,94 | ×0,90 | 44,6 m | 0,59 | 2 |
| Attacking | ×1,07 | 22,4 / 10,2 m | 13,2 m | 20,8 m | 0,425 | 0,325 / ×1,00 | ×1,00 | 46,2 m | 0,67 | 2 |
| Very Attacking | ×1,00 | 23,1 / 10,8 m | 12,8 m | 21,7 m | 0,450 | 0,300 / ×1,06 | ×1,10 | 47,8 m | 0,74 | 2 |

Bindirme, ikinci koşucu ve orta sahanın ceza sahasına girişi F ≥ 0,5 ister: Control Possession'da Defensive ve Very Defensive (F 0,45 / 0,35) bunları kapatır. Rakip yarısında ikinci presçi P ≥ 0,6 ister: Control Possession'da Attacking ve üstü açar.

**5.3 Ölçü: mentalite** (Control Possession, ölçülen takımın mentalitesi değişir, rakip Control Possession / Balanced; 50'şer maç):

| Mentalite | G-B-M | Topla oynama | Pas isabeti | Şut / yenen şut | xG / yenen xG | Son üçlüğe giriş / rakibin | Kazanılan müdahale | Faul |
|---|---|---|---|---|---|---|---|---|
| Very Defensive | 10-17-23 | %49 | %86,3 | 12,3 / 14,0 | 0,81 / 0,97 | 24 / 30 | 61 | 9,7 |
| Defensive | 22-15-13 | %48 | %85,3 | 14,5 / 15,2 | 0,94 / 1,07 | 28 / 32 | 65 | 9,7 |
| Balanced | 14-15-21 | %49 | %84,1 | 17,9 / 16,1 | 1,16 / 1,16 | 34 / 32 | 69 | 9,5 |
| Attacking | 17-18-15 | %48 | %81,6 | 19,0 / 16,9 | 1,27 / 1,24 | 38 / 34 | 72 | 11,3 |
| Very Attacking | 20-12-18 | %47 | %80,3 | 20,1 / 19,2 | 1,51 / 1,36 | 40 / 35 | 75 | 12,2 |

Okuma: hücuma kaydıkça takım daha çok girer (son üçlüğe giriş 24 → 40), daha çok vurur (12,3 → 20,1 şut, xG 0,81 → 1,51), daha yukarıda top kazanır (müdahale 61 → 75) ama daha çok pozisyon da verir (yenen şut 14,0 → 19,2, yenen xG 0,97 → 1,36), pas isabeti düşer (%86,3 → %80,3), faul artar, maç açılır. Net xG Very Defensive − 0,16, Defensive − 0,13, Attacking + 0,03, Very Attacking + 0,15: hücum mentalitesi biraz kazandırır, savunma mentalitesi biraz kaybettirir ama maçı kapatır (iki tarafın şutu da düşer) — sonucu korumaya yarar. Mentalite topla oynamayı değiştirmez (%47–49): topun kimde olduğunu stil ve talimatlar, maçın ne kadar açık olduğunu mentalite belirler.

## 6. Talimatlar

Her talimat için: kademeler ve düğme; dokunduğu her değişken, kademe kademe sayısıyla (stil düğmelerinde Control Possession tabanında); maçta neye yaradığı; FM personel notlarının karşılığı; ölçü. On beş talimatın hepsi ölçüleriyle verilir: on dördü FM notlarına göre, markaj (FM26'da takım talimatı değil) kendi artı/eksilerimizle (6.16). Ölçülerdeki maç başı toplamlar (şut, ikili mücadele, faul, sahiplik) 6.12 dışında duran top süresi 0 iken alınmıştır; duran topun gerçek süresiyle (Maç Motoru §16.1) lig ölçüsünde şut %15, sahiplik %19 daha azdır (Motor §23.14).

### 6.1 Attacking width — Very narrow · Narrow · Normal · Wide · Very wide (W + 0,12 k)

Control Possession'da W 0,21 / 0,33 / 0,45 / 0,57 / 0,69. Sahada gözle görülür (karar; Maç Motoru §22.15): iki uç arasında takımın hücumdaki eni 8 m oynar. Dokunduğu değişkenler:

| Değişken | Formül | Very narrow | Narrow | Normal | Wide | Very wide |
|---|---|---|---|---|---|---|
| Kanat oyuncusu çizgiye (2.15) | 19,4 − 20,8 W | 15,0 m | 12,5 m | 10,0 m | 7,5 m | 5,0 m |
| Hücum şekli eni, destek açıklığı (2.15) | 0,55 + 1,05 W | ×0,77 | ×0,90 | ×1,02 | ×1,15 | ×1,27 |
| Kanat oyuncusunun içeri kesme payı (2.15) | clamp(1 − (W − 0,5) × 2; 0,2–1,8) | ×1,58 | ×1,34 | ×1,10 | ×0,86 | ×0,62 |
| Uzak kanattaki bek çizgiye (2.15) | clamp(27,4 − 20,8 W; 8–26) | 23,0 m | 20,5 m | 18,0 m | 15,5 m | 13,0 m |
| Son üçlükte top ortadayken kanadın yeri | ∓ 12 × (W − 0,5) | 3,5 m içeride | 2,0 m içeride | 0,6 m içeride | 0,8 m dışarıda | 2,3 m dışarıda |
| Kısa pas (< 12 m) faydası | 1 + 0,7 (0,5 − W) | ×1,20 | ×1,12 | ×1,04 | ×0,95 | ×0,87 |
| Uzun pas (> 25 m, kanat değişimi hariç) | 1 − 0,7 (0,5 − W) | ×0,80 | ×0,88 | ×0,97 | ×1,05 | ×1,13 |
| Kanatta boş adama pas | 0,90 + 0,50 W | ×1,00 | ×1,07 | ×1,13 | ×1,19 | ×1,25 |
| Orta faydası (2.13) | 0,5 + 1,0 W | ×0,71 | ×0,83 | ×0,95 | ×1,07 | ×1,19 |
| Sıkışıklık: rakip yarısında orta koridordaki alıcının serbestliği | 1 − 0,5 (0,5 − W)⁺ | ×0,86 | ×0,92 | ×0,98 | ×1 | ×1 |
| Karşı pres tetiği (kayıp sonrası pencerede, 2.17) | + (0,5 − W) × 20 | + 5,8 m | + 3,4 m | + 1,0 m | − 1,4 m | − 3,8 m |
| Rakibin savunma bloğunun eni (2.19) | 1 + 0,25 (W − 0,5) | ×0,93 | ×0,96 | ×0,99 | ×1,02 | ×1,05 |
| Kanatta önü açık sürüş | 1 + 0,35 W | ×1,07 | ×1,12 | ×1,16 | ×1,20 | ×1,24 |
| Bek itişi (2.16) | + 0,3 (W − 0,5) | 0,51 | 0,55 | 0,59 | 0,62 | 0,66 |

Uzak kanattaki bek dar takımda içeri daralır ve stoperlerle üçlü kurar, geniş takımda genişliği tutar (kanat değişiminin adresi). **Maçta:** dar şekil oyuncuları birbirine yakın tutar — kısa pas seçeneği çoğalır, top kaybında presçi yakındadır, ama orta koridor kalabalıktır ve kanat değişimi zordur. Geniş şekil rakibin bloğunu açar, kanat değişimini ve ortayı kolaylaştırır; kısa pas seçeneği azalır, top kaybında oyuncular dağınıktır. **FM notları:** dar → kısa pas seçeneği çok, karşı pres yeri iyi, oyun sıkışık, kanat değişimi zor; geniş → rakip savunması açılır, kanat değişimi kolay, kısa pas seçeneği az, karşı pres yeri kötü. **Ölçü** (kayıttaki ligin yapay zekâ maçları, ev sahibi; Very narrow / Normal / Very wide; saha yeri 15 maç, giriş ve denge 80 maç — Maç Motoru §23.20): hücumda takımın eni 42,1 / 46,2 / 49,8 m; kanat oyuncusunun çizgiye uzaklığı 16,6 / 13,8 / 11,9 m (top kendi kanadındayken 14,5 / 11,6 / 10,2); son üçlüğe giriş orta koridordan 16,0 / 13,1 / 11,6, kanatlardan 17,0 / 18,4 / 19,5; pas 453 / 450 / 427 (isabet %78,7 / 78,3 / 76,5); şut 12,8 / 11,0 / 11,0; nötre göre net xG +0,24 ± 0,14 / — / +0,16 ± 0,12 (ölçüm hassasiyetinin içinde) — dar = orta koridor ve kısa pas, geniş = kanat ve uzun pas. Kanat oyuncusunun kural hedefi (15 … 5 m) ile sahadaki ortalaması arasındaki fark destek noktası, içeri kesme ve ceza sahası koşusu kurallarındandır.

### 6.2 Tempo — Much lower · Lower · Standard · Higher · Much higher (T + 0,12 k)

**Bedeli** (Maç Motoru §22.11): T 0,5'in üstündeyken top bizdeyken koşunun enerji bedeli × (1 + 0,5 × (T − 0,5) × 2) (`MatchTempoRunCost`) — Gegenpress + Higher (0,77) ×1,27, Gegenpress + Much higher + Attacking (0,94) ×1,44; düşük tempo ek dinlendirmez.

Control Possession'da T 0,16 / 0,28 / 0,40 / 0,52 / 0,64. Sahada gözle görülür (karar; Maç Motoru §22.15): Much lower'da top ayakta 3,4 sn kalır, Much higher'da 2,4 sn.

| Değişken | Formül | Much lower | Lower | Standard | Higher | Much higher |
|---|---|---|---|---|---|---|
| Karar süresi (2.1) | max(0,35; 1 + `MatchTempoDecide` (1,4) × (0,5 − T)) | ×1,48 | ×1,31 | ×1,14 | ×0,97 | ×0,80 |
| Pres gelmeden pas eşiği (2.2) | 1,30 − 0,60 T | ×1,20 | ×1,13 | ×1,06 | ×0,99 | ×0,92 |
| Bekleme seçeneği (2.3) | max(0,1; 1 − `MatchTempoWait` (0,9) × (T − 0,5) × 2) | ×1,61 | ×1,40 | ×1,18 | ×0,96 | ×0,75 |
| Kura sıcaklığı (1.2) | 0,12 × (1 + 0,4 (T − 0,5) × 2) | 0,087 | 0,099 | 0,110 | 0,122 | 0,133 |
| Pas hızı (2.6) | 1 + `MatchTempoPass` (0,5) × (T − 0,5) | ×0,83 | ×0,89 | ×0,95 | ×1,01 | ×1,07 |
| 25 m'ye kadar yerden pas sapması (2.6) | 0,7 + 0,6 T | ×0,80 | ×0,87 | ×0,94 | ×1,01 | ×1,08 |
| 25 m'den uzun / havadan pas sapması (2.6) | 0,78 + 0,45 T | ×0,85 | ×0,91 | ×0,96 | ×1,01 | ×1,07 |
| Aceleye gelen pas olasılığı (2.7, kurma 10, baskısız) | clamp(0,015 + 0,06 (T − 0,5) × 2) × 1,0 | 0 | 0 | %0,3 | %1,7 | %3,2 |
| Alıcının kontrolü (2.8; orta hariç, sonuç en çok 1) | 1 − 0,10 (T − 0,5) × 2 | ×1,07 | ×1,04 | ×1,02 | ×1,00 | ×0,97 |

**Maçta:** yüksek tempo topu çabuk ve sert oynar: rakip savunması yerleşmeden son üçlüğe girer, topta oyalanma azalır; karşılığında seçimler acelecidir, pas sapar, bir kısmı doğrudan rakibe gider, sert gelen pas zor kontrol edilir. Düşük tempo topu tutar, en iyi seçeneği bekler, pası temiz atar; rakibe toparlanma zamanı bırakır ve presçiye yakalanma riski taşır. Rakibin toparlanması motorda ayrı bir kural değildir: top daha hızlı dolaştığı için savunma şekline geç kalır. **FM notları:** yüksek → rakibe toparlanma süresi az, topta oyalanma az, top kontrolü az, aceleye gelen pas çok; düşük → tersi. **Ölçü** (kayıttaki ligin yapay zekâ maçları, ev sahibi, 80 maç — Maç Motoru §23.20; Much lower / nötr / Much higher): topu tutma süresi 3,37 / 2,86 / 2,38 sn, 3 sn'den uzun tutuş %43 / 35 / 27, rakip yarısında bekleme kararı %25 / 20 / 14; pas hızı 16,4 / 18,5 / 20,7 m/s; pas 430 / 451 / 486, pas isabeti %81,2 / 78,9 / 75,6; topla oynama %53 / 51 / 48; şut 10,2 / 11,0 / 12,1; nötre göre net xG −0,01 / — / −0,05 (120 maç, ± 0,12) — kademeler denk.

### 6.3 Passing directness — Much shorter · Shorter · Standard · More direct · Much more direct (D + 0,12 k)

Control Possession'da D 0,01 / 0,13 / 0,25 / 0,37 / 0,49. Sahada gözle görülür (karar; Maç Motoru §22.15): maçta uzun top Much shorter'da 27, Much more direct'te 67; kısa oynayan takımın kalecisi kısa başlatır, direkt takımınki uzun vurur.

| Değişken | Formül | Much shorter | Shorter | Standard | More direct | Much more direct |
|---|---|---|---|---|---|---|
| Havadan pas eşiği (2.5) | 34 − `MatchDirectAir` (20) × (D − 0,5) | 43,8 m | 41,4 m | 39,0 m | 36,6 m | 34,2 m |
| İlerleme eğimi (2.4) | 0,256 + 0,26 D | 0,259 | 0,290 | 0,321 | 0,352 | 0,383 |
| 35 m+ pasın uzaklık çarpanı, markajlı / boş (2.4) | 0,37 / 0,47 + `MatchDirectLong` (0,75) × (D − 0,5), en az 0,04 | 0,04 / 0,10 | 0,09 / 0,19 | 0,18 / 0,28 | 0,27 / 0,37 | 0,36 / 0,46 |
| 15 m içinde geri olmayan pas | 1 + 0,6 (0,5 − D) | ×1,29 | ×1,22 | ×1,15 | ×1,08 | ×1,01 |
| Baskısız geri pas (4,5 m+, kendi 60 m'sinde, D < 0,5) | 1 − 0,5 (0,5 − D) | ×0,76 | ×0,82 | ×0,88 | ×0,94 | ×1,00 |
| Kendi 30 m'sinde baskıda uzaklaştırma | 0,45 + 0,45 D | 0,45 | 0,51 | 0,56 | 0,62 | 0,67 |
| Havadan pas: markajlı / boş adama / kanat değişimi | 0,29 + 0,22 dl / 0,405 + 0,25 dl / 0,52 + 0,2 dl; dl = `MatchDirectLoft` (1,7) × (D − 0,5) | 0,11 / 0,20 / 0,35 | 0,15 / 0,25 / 0,39 | 0,20 / 0,30 / 0,44 | 0,24 / 0,35 / 0,48 | 0,29 / 0,40 / 0,52 |
| Kaleci degajının uzun seçeneği | + 0,30 + `MatchDirectKeeper` (1,2) × (D − 0,5) | − 0,29 | − 0,14 | 0,00 | + 0,14 | + 0,29 |

**Maçta:** kısa oyunda yan pas ileri pas kadar değerlidir, kısa pas öne geçer ve top geriye çevrilip durmaz, kısa adımlarla ilerler — topa sahiplik ve pas isabeti artar, rakip savunmaya yerleşme zamanı bulur. Direkt oyunda ileri pas açık ara öne geçer, uzun top ve havadan top çoğalır — hücum alanına çabuk girilir, kendi yarıda riskli pas azalır (tehlikeli top kaybı düşer), ama top hava düellosuna ve ikinci topa gider, sahiplik düşer. Niteliğe bağımlılık kendiliğindendir: kısa oyunun pas sapması kurma bileşiğine, uzun topun sapması uzun pas niteliğine, varıştaki hava düellosu Aerial bileşiğine bağlıdır. **FM notları:** kısa → sahiplik çok, top kaybı az, rakibe toparlanma süresi çok, teknik kalite ister; direkt → hücum alanına çabuk, tehlikeli top kaybı az, sahiplik az, fiziksel güç ister. **Ölçü** (kayıttaki ligin yapay zekâ maçları, ev sahibi, 80 maç — Maç Motoru §23.20; Much shorter / nötr / Much more direct): uzun top 27,4 / 52,9 / 66,5; pas 449 / 451 / 436, pas isabeti %79,1 / 78,9 / 77,8; son üçlüğe giriş 30,6 / 31,4 / 34,8; şut 11,3 / 11,0 / 13,3; nötre göre net xG +0,06 / — / +0,08 (120 maç, ± 0,13) — kademeler denk.

### 6.4 Pass reception — Pass to feet · Balanced · Pass into space (Reception 0 / 0,5 / 1)

FM26'nın Pass Reception'ı; ekran sırasında son üçlük grubunda, Shots from distance'tan sonra. Düğme yalnız talimattan.

| Değişken | Formül | Pass to feet | Balanced | Pass into space |
|---|---|---|---|---|
| Ara pas faydası (2.11) | × (0,7 + 0,6 Reception) | ×0,70 | ×1,00 | ×1,30 |
| İstek koşusu sıklığı (pas almak için boşluğa koşu; Motor §8.18) | × (0,6 + 0,8 Reception) | ×0,60 | ×1,00 | ×1,40 |
| Ara pas sapması σ | × (1 + `MatchReceptionErr` (Reception − 0,5) × 2) | ×0,50 | ×1,00 | ×1,50 |
| Normal pas sapması σ ve aceleci pas olasılığı | × (1 + ½ `MatchReceptionErr` (Reception − 0,5) × 2) | ×0,75 | ×1,00 | ×1,25 |
| Yerleşik hücumda hattın arkasına koşucu | Reception ≥ 0,75: + 1 (en çok 3) | 1–2 | 1–2 | 2–3 |
| Rakip savunma hattı / bloğu | ± `MatchReceptionSqueeze` × (0,5 − Reception) × 2 m | 0 (kapalı) | 0 | 0 |

**Maçta:** Pass to feet ara pası az ve isabetli oynar, her pas daha güvenli, top daha uzun kalır ama pozisyon daha zor üretilir; Pass into space ara pas ve koşucu çoğaltır, pozisyonlar daha tehlikeli (bire bir, büyük pozisyon) ama pas daha çok sapar, top daha çok kaybedilir, ofsayt artar. Hızlı koşucular (Pace, ara pas pace × 0,6 + 0,4 Pace/20) boşluğa oyundan, kurma / yaratıcılık niteliği yüksek oyuncular ayağa oyundan daha çok kazanır (2.11, 2.10). **FM notları:** Pass to feet — top daha iyi tutulur (+), teknik ve soğukkanlı oyuncular öne çıkar (+), rakip alanı daha çok sıkıştırır (−), pozisyon için ince pas örgüsü gerekir (−); Pass into space — başarılı pas daha tehlikeli (+), hızlı ve hareketli oyuncular öne çıkar (+), top kaybı artar (−), pas zor (−); Balanced — esnek, savunma tahmin edemez (+), uzmanlaşma yok (−). **Ölçü** (Control Possession aynası, ev takımı 50'şer maç; Pass to feet / Balanced / Pass into space): ara pas (yerden + aşırtma) 11,1 / 16,1 / 23,7, pas 583 / 572 / 542 (isabet %84,5 / 83,8 / 82,2), topla oynama 2962 / 2883 / 2767 sn, şut 11,4 / 12,0 / 13,1, xG 1,14 / 1,29 / 1,34, büyük pozisyon 1,1 / 1,3 / 1,6, bire bir 0,6 / 0,9 / 0,9, ofsayt 1,2 / 1,0 / 1,7, yenen xG 1,75 / 1,68 / 1,72. Rakip bloğunu kaydırma (`MatchReceptionSqueeze` 3 m: ayağa oynayana karşı hat yukarı, boşluğa oynayana karşı geri) talimatın işaretini ters çeviriyordu — ayağa oynayanın kurulumu baskıya giriyor (pas isabeti 82,1), boşluğa oynayan derin hatta ara pas bulamıyordu (xG 1,14) — kapatıldı (0). Ayağa pasta öndeki payı yarılamak da denendi: top alıcının arkasına düşüyor, isabet ve şut düşüyordu; kaldırıldı.

### 6.5 Dribbling — Discourage · Balanced · Encourage (Dribble 0,1 / 0,5 / 0,9)

| Değişken | Formül | Discourage | Balanced | Encourage |
|---|---|---|---|---|
| Doğal sürüş payı (2.9) | × (0,8 + 0,4 Dribble) | ×0,84 | ×1,00 | ×1,16 |
| Taşıma seçeneğinin faydası (2.9) | × (0,75 + 0,5 Dribble) | ×0,80 | ×1,00 | ×1,20 |
| Yön kırma (çalım) denemesi olasılığı (2.10) | × (0,6 + 0,8 Dribble) | ×0,68 | ×1,00 | ×1,32 |

**Maçta:** çalım isteyen takımın oyuncusu daha uzun sürer, kovalayanı geçmeyi daha sık dener ve pası geç seçer; başarılı çalım bir savunmacıyı 1 sn oyun dışı bırakır ve sürücüyü kaleye yöneltir, başarısız çalım topu kaybettirir. Az çalım topu hızla arkadaşa bırakır, takım şekli bozulmaz. Çalımın sonucu niteliktendir (taşıma bileşiği ile rakibin savunma bileşiği). **FM notları:** Discourage → topu tutar, hücum yapısını korur, savunmayı pasla açmaya muhtaç, hücum öngörülebilir; Encourage → başarılı olursa savunmayı bozar, faul kazanır, topu daha çok kaybeder, olağanüstü 1v1 oyuncusu ister. **Ölçü** (Control Possession v Control Possession, 50'şer maç; Discourage / Balanced / Encourage): topa sahiplik %51 / 49 / 47, pas 644 / 547 / 482, çalım denemesi 18 / 28 / 42 (kazanılan %63 / 62 / 64), sürerken kaybedilen top 19 / 22 / 25, toplam canlı top kaybı 100 / 104 / 107, kazanılan faul 9,0 / 9,6 / 10,3, kazanılan çalımdan 6 sn içinde şut 1,1 / 1,8 / 2,8 (xG 0,09 / 0,14 / 0,20), son üçlüğe girişte ileride kalan oyuncu 5,7 / 6,0 / 6,2, şut 15,8 / 17,7 / 19,3, xG 1,11 / 1,17 / 1,33, yenilen xG 1,03 / 1,12 / 1,17 — kademeler denk. Park the Bus'a karşı xG 0,67 / 0,77 / 0,94, yenilen 0,80 / 0,78 / 0,87; Gegenpress'e karşı xG 1,60 / 1,55 / 1,50, yenilen 1,73 / 1,85 / 1,94.

### 6.6 Time wasting — Never · Standard · More often (TimeWaste ≤ 0,5 / mentaliteye göre / 1)

**Menajer takımında zaman geçirme mentaliteyle kendiliğinden ayarlanır** (karar; `Tactic.AutoTimeWasting`): **Balanced ve üstü Never**, **Defensive Standard**, **Very Defensive More often** — Tactics sayfasında mentalite değişince (`TacticCommand` SetMentality; aynı mentalite yeniden seçilirse dokunulmaz) ve yuva kurulunca talimat bu değere çekilir. **Kilit yok** (karar: önce Tactics'te satır kapatılıp maç başında mentaliteden kuruluyordu — elle seçim ezildiği için kaldırıldı): menajer sonra elle değiştirebilir, seçtiği değer maça öyle gider; maç içinde INSTRUCTIONS'tan değişir (3–5 dakikada yerleşir). Eski kayıtta (v80 ve öncesi) Standard kalmış talimat yüklenince mentalitenin değerine çekilir, elle seçilmiş Never / More often korunur (kayıt v81). Yapay zekâ kulüpleri stillerinin değeriyle çıkar (3.8).

Etkin zaman geçirme tw: More often 1 (olabildiğince), **Never** hiç oyalanmaz — min(0,5; 0,5 − 0,08 m): 0,5 nötr, hücum mentalitesinde Standard gibi biraz acele (Attacking 0,42 · Very Attacking 0,34) — öndeyken de zaman geçirmez, geciktirme kartı görmez (karar: eski "Less often" 0'dı — oyunu her durumda yapay olarak hızlandırıyordu; adı da Never oldu); Standard mentaliteye göre 0,5 − 0,08 m (Very Defensive 0,66 · Defensive 0,58 · Balanced 0,50 · Attacking 0,42 · Very Attacking 0,34). Maç durumu (75. dakikadan sonra): Standard öndeyken en az 0,75 (saati öldürür), gerideyken en çok 0,30; Never öndeyken değişmez, gerideyken 0 (olabildiğince acele — yapay zekânın "her şey ileri" paketi bunu kullanır).

| Değişken | Formül | Never, geride 75+ (0) | Standard (0,5) · Never | Standard, önde 75+ (0,75) | More often (1) |
|---|---|---|---|---|---|
| Bekleme seçeneği (2.3) | 1 + 2,0 (tw − 0,5)⁺ − 0,8 (0,5 − tw)⁺ | ×0,60 | ×1,00 | ×1,50 | ×2,00 |
| Karar süresi (2.1) | 1 + 1,0 (tw − 0,5)⁺ − 0,4 (0,5 − tw)⁺ | ×0,80 | ×1,00 | ×1,25 | ×1,50 |
| Kalecinin topu elinde tutması | 3,0 + U(0; 1,5) + 6 × x − (0,5 − tw)⁺ × 4 sn, en az 1,5 (x = (tw − 0,5)⁺ × 2; `MatchTimeWasteKeeperSec`) | − 2 sn | 0 | + 3 sn | + 6 sn |
| Duran top beklemesi (topu kullanan takımın; santra dahil) | 1 + 3 × x − 0,5 (0,5 − tw)⁺ (`MatchTimeWasteRestart`) | ×0,75 | ×1,00 | ×2,50 | ×4,00 |
| Hakemin eklediği süre | bilerek geçirilen sürenin (duran topun uzayan kısmı + kalecinin fazladan tutması) %35'i o devrenin sonuna (`MatchTimeWasteAddedPct`) | — | — | %35 | %35 |
| Geciktirmeden sarı kart (duran top başına; takımda maçta en çok bir) | 1,5 % × (tw − 0,5)⁺ × 2 (`MatchDelayYellowPct`) | — | — | 0,75 % | 1,5 % |

**Maçta:** zaman geçiren takım topu ayakta tutar, kararı geciktirir, kaleci ve duran top bekletir (More often: taç 4,5 → 18 sn, kale vuruşu 5,5 → 22 sn, kaleci elinde 9–10 sn; top noktaya olağan sürede gelir, vurucu oyalanır) — oynanan süre ve sahiplik sayısı azalır, iki takımın da şutu düşer, kendisininki daha çok; öne geçen takımın sonucu korumasına yarar; hakem vurucuyu geciktirmeden kartla cezalandırabilir ve geçirilen sürenin üçte birini uzatmaya ekler (maç boyu More often: "45+5", "90+8"). **Güç (karar):** eski değerlerle (duran top ×1,6, kaleci +2 sn, uzatma payı yok) More often topun oyunda olduğu süreyi yalnız %1,5 azaltıyor, rakibin şutu %7 düşerken kendi şutu %18 düşüyordu — talimat kendine zarardı; duran top ve kaleci payı büyütüldü, karşılığında uzatma payı ve kart olasılığı (1 → 1,5 %) geldi. Dört sayı GameConfig'tedir (`MatchTimeWasteRestart` 3 · `MatchTimeWasteKeeperSec` 6 · `MatchTimeWasteHold` 1 · `MatchTimeWasteAddedPct` 35). **Güncel ölçü** (`SuperLig.Console zaman`: eşit takımlar, tarafsız saha, 150'şer maç; Never / Standard / More often, rakip Standard): topun oyunda olduğu süre 5.153 / 5.136 / 4.807 sn (More often −%6,4), maçın süresi 5.766 / 5.776 / 5.995 sn (+3,6 dk uzatma), rakibin şutu 13,3 / 13,3 / 12,0 (−%10), rakibin xG'si 1,33 / 1,34 / 1,17 (−%13), kendi şutu 15,0 / 14,8 / 12,5 (−%16), kendi xG'si 1,66 / 1,63 / 1,32, topa sahip olma %49,0 / %49,6 / %56,4, geciktirme kartı 0 / 0,03 / 0,47 maç başına, W-D-L %47-21-33 / %45-21-34 / %37-33-30 (beraberlik artar). Lig geneli değişmedi (kademe eşleşmeleri, 300 maç: maç başına gol 2,95 → 2,97). Never hiç oyalanmaz; geride son çeyrekte acele eder. Yapay zekâ skora göre bu talimatı kendisi açar ve kapatır (3.8). **FM notları:** More often → rakibin akışını keser, rakibin oynayacak süresini azaltır; disiplin cezası riski, kendi gol arama süresi de azalır. Less often (bizde Never) → oyunda daha çok süre, rakibe oyunlar arasında daha az dinlenme; rakibe daha çok atak fırsatı, akışı kesme fırsatı az. Ölü top payı motorda gerçeğin altındadır (~%10, gerçek ~%40; maç motoru §24.1): duran top süreleri sıkıştırıldığı için zaman geçirmenin çarpanları da bu ölçekte seçildi — oyunda süreden götürdüğü pay gerçek maçtaki oranla aynı düzende.

### 6.7 Attacking transition — Hold shape · Standard · Counter-attack (C = stil tabanı + 0,05 m + 0,35 k)

Stil tabanı: Counter Attack 0,85 · Park the Bus 0,65 · Gegenpress 0,60 · Wing Play 0,50 · Control Possession 0,35 (aşinalık çekimine girer); mentalite + 0,05 m (Standard "mentaliteye göre" kontra sıklığı: Very Attacking +0,10). Control Possession / Balanced'da C 0 / 0,35 / 0,70; Counter Attack'ta 0,50 / 0,85 / 1,00.

| Değişken (2.14) | Formül | CP Hold shape | CP Standard | CP Counter | CA Hold shape | CA Standard | CA Counter |
|---|---|---|---|---|---|---|---|
| Her zaman geçiş penceresi | 2 + 4 C | 2,0 sn | 3,4 sn | 4,8 sn | 4,0 sn | 5,4 sn | 6,0 sn |
| Rakip bloğu kurulmadıysa 12 sn'ye uzar: önünde şundan az rakip varken | 6 + 2 (C − 0,5) × 2 | uzamaz (C ≤ 0,05) | 5,4 | 6,8 | 6,0 | 7,4 | 8,0 |
| İleri pas (6 m+) primi cf | 1 + (0,15 + 0,30 (1 − P)) (0,5 + C) | ×1,14 | ×1,24 | ×1,34 | ×1,36 | ×1,49 | ×1,54 |
| Uzun çıkış pası (25 m+ ileri) | × (1 + 0,6 (C − 0,5) × 2) | ×0,40 | ×0,82 | ×1,24 | ×1,00 | ×1,42 | ×1,60 |
| Kendi 70 m'sinde geri pas cb | max(0,5; 1 − 0,5 (C − 0,5) × 2) | ×1,50 | ×1,15 | ×0,80 | ×1,00 | ×0,65 | ×0,50 |
| Karar süresi (topu kazananınki dahil) | 1 − 0,35 (C − 0,5) × 2 | ×1,35 | ×1,11 | ×0,86 | ×1,00 | ×0,76 | ×0,65 |
| Sürüş payına ek | + 4 + 8 C | + 4,0 m | + 6,8 m | + 9,6 m | + 8,0 m | + 10,8 m | + 12,0 m |
| Taşıma faydası | × (0,9 + 0,25 cf) | ×1,19 | ×1,21 | ×1,24 | ×1,24 | ×1,27 | ×1,29 |
| Geçişte hatta koşan | C ≥ 0,6 iki · > 0,3 bir · ≤ 0,3 hiç | 0 | 1 | 2 | 1 | 2 | 2 |
| Geçişte ileri pasın sapması | × (1 + 0,25 (C − 0,5)⁺ × 2) | ×1,00 | ×1,00 | ×1,10 | ×1,00 | ×1,18 | ×1,25 |

**Kontra durumu** (Maç Motoru §22.14): kendi yarı sahada canlı kazanılan topta topun kale tarafında en çok 4 + (C − 0,5) × 2 rakip saha oyuncusu varsa kontra başlar (hemen sürüş, uzun adım, hatta üç koşucu, beklemesiz karar) — C 1,0'da en çok 5, 0,5–0,95'te 4, 0,5'in altında 3 rakip: Control Possession'da Hold shape 3 · Standard 3 · Counter-attack 4; Counter Attack'ta 4 · 4 · 5.

Ara pasın faydası da × cf. Geçişte koşucular top 15 m'yi geçince (normalde 28 m) ve topu tutan baskıdayken de çıkar, hatta sprintle (eşik 1,5 m; normalde 4 m) gider. **Maçta:** Counter-attack kazanılan topu rakip yerleşmeden ileri taşır: hızlı karar, uzun çıkış pası, iki koşucu hatta, uzun sürüş — pozisyonlar artar, ama aceleyle verilen pas daha çok kaybedilir ve destek şekli bozulur; Hold shape geçişte de topu tutar, geriye oynar, kimse hatta koşmaz, takımın yerleşmesini bekler — rakip de yerleşir. **FM notları:** Counter-attack → top kaybından daha çok pozisyon, hücum temposu yüksek; top kaybetme olasılığı yüksek, hücumda yapı az. Hold shape → top kaybından sonra topu tutma şansı yüksek, hücum yapısı korunur; rakibe yerleşme süresi, hücum temposu düşük. **Ölçü** (50'şer maç; Hold shape / Standard / Counter-attack, rakip Control Possession): Control Possession'da şut 12,0 / 11,9 / 13,3, yenen 14,8 / 14,8 / 13,8, pas isabeti %83,4 / 83,3 / 81,7, kendi yarıda kazanılan toptan 15 sn içinde şut 1,1 / 1,4 / 1,5; Counter Attack'ta şut 11,0 / 12,5 / 13,2, yenen 11,8 / 9,7 / 11,6, pas isabeti %76,2 / 74,9 / 73,7, kendi yarıda kazanma → 12 sn içinde son üçlük %4 / 8 / 8, 15 sn içinde şut 1,3 / 1,8 / 2,4 (xG 0,12 / 0,17 / 0,18). **Sayılan kontra** (Maç Motoru §22.14; kayıttaki ligin yapay zekâ maçları, ev sahibi, takım başına, 80 maç): Hold shape 0,74 · Standard 1,30 · Counter-attack 2,28; nötre göre net xG +0,03 ± 0,15 / +0,08 ± 0,14 — talimat sahada belirgindir, eşik büyütülmez (Maç Motoru §22.15). Kalan zayıflık: kendi yarıda kazanılan topların en çok %8'i 12 sn içinde son üçlüğe giriyor (gerçekte %10–15).

### 6.8 Patience — Hit early crosses · Standard · Work ball into box (Patience 0 / 0,5 / 1)

FM26'nın Patience talimatı (eski Shooting'in yerine; kademe sırası FM'inki: üstte Hit early crosses, altta Work ball into box). Üç düğmeyi birden kurar: Patience 0 / 0,5 / 1; Shoot 0,9 / 0,5 / 0,1 (2.12; yalnız ceza sahası içi — ceza sahası dışından şut Shots from distance'ta, 6.9); CrossFreq 0,9 / 0,5 / 0,1 (2.13).

| Değişken | Formül | Hit early crosses | Standard | Work ball into box |
|---|---|---|---|---|
| Orta faydası (2.13) | × (0,1 + 1,8 CrossFreq) | ×1,72 | ×1,00 | ×0,28 |
| Orta bölgesinin başladığı x (2.13; k = (CrossFreq − 0,5) × 2) | 68 − 6 k | 63,2 m | 68 m | 72,8 m |
| Orta bölgesi: orta çizgiden en az | 14 − 2 k | 12,4 m | 14 m | 15,6 m |
| Bölge payı 78–88 m / 78 m gerisi | 0,8 + 0,1 k / 0,5 + 0,2 k | 0,88 / 0,66 | 0,80 / 0,50 | 0,72 / 0,34 |
| Kesme pasının taban faydası | 0,95 + 0,04 (0,5 − CrossFreq) × 2 | 0,92 | 0,95 | 0,98 |
| Ceza sahasında zayıf pozisyon (xG < 0,18) — talimat payı | × (1,3 − 0,6 (1 − Shoot)) × (1 + 0,6 (0,5 − Patience)⁺ × 2) | ×1,98 | ×1,00 | ×0,76 |
| Ceza sahasında iyi pozisyon (xG ≥ 0,18) | × (1,15 − 0,3 (1 − Shoot)) | ×1,12 | ×1,00 | ×0,88 |
| Ceza sahası çevresinde arkadaşa pas: faydası | × (0,7 + 0,8 (1 − Shoot)) | ×0,78 | ×1,10 | ×1,42 |
| Ceza sahası çevresinde arkadaşa pas: aday eşiği | xG_alıcı > xG_tutan × (0,6 − 0,3 (1 − Shoot)) | %57 | %45 | %33 |
| Son 29 m'de yana / çapraz pas | × (1,3 + 0,3 (Patience − 0,5) × 2) | ×1,00 | ×1,30 | ×1,60 |
| Erken ortanın sapması (74 m gerisi) | σ × (1 + 0,05 (74 − x)) | 63 m'den ×1,55 | — | — |

**Maçta:** Hit early crosses topu ilk fırsatta ceza sahasına atar — orta çok ve erken, ceza sahasındaki yarım pozisyona da vurulur; pozisyon sayısı artar, pozisyon başına xG düşer, erken orta isabetsiz olduğundan sahiplik çabuk biter. Work ball into box ortayı çizgi dibine saklar, zayıf yerden vurmaz, topu yana çevirip daha iyi yerdeki arkadaşa bırakır — az ama nitelikli pozisyon; pas sayısı arttığından teknik kalite (pas sapması, kontrol hatası) daha çok belirleyici olur. **FM notları:** Hit early crosses — rakibi ceza sahasında daha sık savunmaya zorlar (+), daha çok pozisyon (+), pozisyon kalitesi düşer (−), sürekli baskı kurmak zor (−); Work ball into box — rakibi geride tutar (+), daha nitelikli pozisyon (+), teknik kalite ister (−), daha az pozisyon (−). **Ölçü** (Control Possession aynası, ev takımı 50'şer maç; Hit early crosses / Standard / Work ball into box; uzaktan şut ayrı talimata alındıktan sonra): şut 13,3 / 12,0 / 12,2, şut başına xG 0,101 / 0,108 / 0,102, xG 1,34 / 1,29 / 1,25, orta 35,9 / 26,9 / 18,0, kafa şutu 3,8 / 2,9 / 2,0, isabetli şut 5,5 / 4,9 / 4,5, yenen xG 1,81 / 1,68 / 1,82; topla oynama 2821 / 2884 / 2823 sn. Uzaktan şut bu talimattayken (Shoot 0,9 / 0,1 ceza sahası dışını da yönetirken) uçlar daha genişti: şut 14,9 / 11,4, zayıf şut 7,4 / 5,3. Erken orta sapması eklenmeden Hit early crosses şut başına xG'yi düşürmüyordu (0,107): ek şutlar iyi pozisyonlardı, net xG +0,13 ile açık ara en iyi seçenekti.

### 6.9 Shots from distance — Discourage · Balanced · Encourage (LongShot 0 / 0,5 / 1)

FM26'nın Shots from Distance'ı; ekran sırasında Patience'tan sonra. Ceza sahası DIŞINDAN şut seçimini yönetir (ceza sahası içi Patience'ın Shoot düğmesinde). Düğme yalnız talimattan.

| Değişken (2.12) | Formül | Discourage | Balanced | Encourage |
|---|---|---|---|---|
| 22 m'den uzak şut | × max(0,05; 1 + `MatchLongShotWill` (1,8) × (LongShot − 0,5)) (ayrıca × (0,5 + R)) | ×0,10 | ×1,00 | ×1,90 |
| Baskısız 20 m+ şut primi | + 0,02 R × 2 LongShot | 0 | 0,02 R | 0,04 R |
| Uzaktan şut yeteneği primi (18–30 m, baskısız, orta koridor) | 0,16 × ((LongShot niteliği − 8) / 10)² × (0,5 + LongShot) | ×0,5 | ×1,0 | ×1,5 |
| Zayıf yerden şut (18 m+, xG < 0,10) | LongShot ≤ 0,5: × (0,2 + 1,6 LongShot); üstü × (1 + 2 (LongShot − 0,5)) | ×0,20 | ×1,00 | ×2,00 |
| Baskısız, 30 m içinde zayıf yerden şuta ek | + `MatchLongShotBonus` (0,10) × (LongShot − 0,5)⁺ × 2 | 0 | 0 | + 0,10 |
| İçeri kırma şutu (kanat hücumcusu, yarı alan) | × (0,6 + 0,8 LongShot) | ×0,60 | ×1,00 | ×1,40 |
| Rakip savunma hattı ve bloğu (7.3) | + `MatchLongShotSit` × (LongShot − 0,5) × 2 m | 1 m derin | 0 | 1 m yukarı |

**Maçta:** Encourage ilk fırsatta uzaktan vurur — şut ve isabetli şut çoğalır, şut başına xG düşer, sahiplik şutla çabuk biter (sürekli baskı zor), bazen pas daha iyi olurdu; derin blokun önünden vuruş olanağı (rakip bloğu 1 m yukarı çıkar, şutçuyu kapatmaya gelir). Discourage uzaktan vurmaz, pozisyon ceza sahasında aranır — sahiplik uzar, zayıf şut azalır; rakip 1 m daha derin oturur, pozisyon ceza sahasında üretilmek zorundadır. **FM notları:** Encourage — kötü havada etkili (motorda hava yok), derin savunan takımı cezalandırır (+), sürekli baskı zor (−), bazen pas daha iyi fırsat yaratırdı (−); Discourage — sürekli baskı kolay (+), daha nitelikli pozisyon fırsatı (+), ceza sahasında pozisyon üretebilmeye bağlı (−), rakip daha derin oturur (−); Balanced — esnek (+), kaleciyi daha az sınar (−), baskıyı daha az sürdürür (−). **Ölçü** (kayıttaki ligin yapay zekâ maçları, ev sahibi, 80 maç; şut uzaklığı 10 maç, ilk 60 dakika — Maç Motoru §23.20; Discourage / Balanced / Encourage): şut 10,9 / 11,0 / 13,4, 25 m'den uzak şut 0,28 / 0,34 / 1,61, 18 m'den uzak şut (ilk 60 dk) 1,8 / 2,7 / 5,2, zayıf şut (xG < 0,06) 2,8 / 2,5 / 4,2; nötre göre net xG +0,13 / — / +0,17 (120 maç, ± 0,11) — denk. Rakip bloğunun payı 1 m'dir (`MatchLongShotSit`).

### 6.10 Attacking focus — Left wing · Both wings · Mixed · Through the middle · Right wing (FocusSide −1 / 0 / +1, FocusWide +1 / 0 / −1)

FM26'nın Progress Through'u (Balanced · Left · Middle · Right · Both Flanks). Left wing FocusSide −1, Right wing + 1; Both wings FocusWide + 1, Through the middle − 1; Mixed ikisi de 0. **Odak alanı** (`InFocus`): Left / Right wing → o kanattaki saha oyuncuları (ev yeri orta çizgiden 10 m+ o yanda, bek dâhil); Both wings → ev yeri 14 m+ dışarıda ya da kanat hücumcusu; Through the middle → ev yeri orta çizgiye 10 m içinde, satır ≤ 2 (forvet, hücum ortası, orta saha); Mixed → kimse. lat = clamp((y_alıcı − 34) / 30, −1, 1) (−1 sol çizgi … + 1 sağ çizgi), wideness = min(1, |y_alıcı − 34| / 24).

| Değişken | Formül | Etki |
|---|---|---|
| 40 m'den ilerideki alıcıya pas ve ara pas (2.10, 2.11) | × (1 + 0,55 × FocusSide × lat) × (1 + 0,60 × FocusWide × (2 × wideness − 1)) | Right wing: sağ çizgideki alıcı ×1,55, soldaki ×0,45; Both wings: çizgideki ×1,60, tam ortadaki ×0,40; Through the middle tersi |
| Takımın yanal kayması (hücumda, top 35 m'den ileride; 2.15) | + `MatchFocusLean` × FocusSide | Left / Right wing: o yana 6 m |
| Hücum şeklinin eni (2.15) | × (1 + `MatchFocusSpread` × FocusWide) | Both wings ×1,12, Through the middle ×0,88 |
| Kanat oyuncusunun çizgiye uzaklığı (2.15) | − `MatchFocusWing` × FocusWide | Both wings 4 m dışarıda, Through the middle 4 m içeride |
| Odak alanındaki bekin itişi (2.16) | + `MatchFocusPush` | + 0,30 (bindirir) |
| Odak alanındaki oyuncunun hücum yeri | + `MatchFocusForward` | 5 m önde |
| Odak alanındaki oyuncunun sürüşü (rakip yarı sahasında, 2.9) | × (1 + `MatchFocusCarry`) | ×1,15 |
| Rakibin odak alanındaki adamı alma erişimi (7.3) | × (1 + `MatchFocusMark`) | ×1,30 (daha erken alınır) |
| Rakip markajcının kale tarafı mesafesi | × (1 − `MatchFocusMark`) | ×0,70 (daha sıkı) |

**Maçta:** odak hücumu o koridora taşır ve sahada gözle görülür (karar; Maç Motoru §22.15) — takım o yana kayar, pas ve ara pas oraya yönelir, oradaki oyuncular önde durup daha çok sürer, bek bindirir; bedeli öngörülebilirlik: rakip savunması odak alanındaki adamı daha erken ve daha sıkı alır, pas isabeti ve topla oynama düşer, kaybedilen toptan rakip daha çok atak kurar. Kazanç rakibin o koridordaki savunmacılarının niteliğine bağlıdır (markaj ve müdahale düelloları onlarla oynanır). **FM notları:** Left / Right / Middle / Both — o bölgedeki rakibe daha çok baskı (+), o bölgedeki hücumculara daha çok top (+), hücum öngörülebilir (−), o bölgenin savunmacıları iyiyse daha az işe yarar (−); Balanced — öngörülemez hücum (+), oyuncular duruma göre karar verir (+), bir odak rakibin zaafını daha iyi kullanabilir (−). **Ölçü** (kayıttaki ligin yapay zekâ maçları, ev sahibi, 80 maç; saha yeri 15 maç — Maç Motoru §23.20; Mixed / Right wing / Both wings / Through the middle): son üçlüğe giriş koridoru sol / orta / sağ 9,2 / 14,6 / 9,5 · 6,1 / 13,2 / 14,5 · 10,0 / 12,6 / 12,2 · 6,9 / 15,3 / 6,7 (Right wing sağdan giriş +%53, soldan −%34; Both wings kanatlardan +%19, ortadan −%14; Through the middle ortadan +%5, kanatlardan −%27); hücumda takımın yanal ortalaması +0,4 / +3,0 / +0,2 / +0,1 m, eni 46,2 / 46,4 / 48,9 / 43,8 m; pas 448 / 443 / 412 / 467 (isabet %78,3 / 77,3 / 76,2 / 79,4); şut 11,8 / 11,4 / 12,1 / 11,5; nötre göre net xG +0,04 ± 0,16 / +0,09 ± 0,17 / +0,10 ± 0,15 — denk (markaj payı 0,30).

### 6.11 Pressing — Much less · Less · Normal · More · Much more (P + 0,12 k)

**Bedeli** (Maç Motoru §22.11): pres koşusu enerjiyi ×1,8 yer (`MatchPressRunCost`); yorgun oyuncu basamaz — tetik × (1 − 0,6 × yorgunluk) (enerji 50'de ×0,75, 35'te ×0,57); pres 0,5'in üstündeyken rakibin ileri pası topun gerisinde beş oyuncu bırakırsa pres kırılır: rakipte geçiş yeniden başlar, geride kalanlar 1 sn × pay dönüş süresi alır.

Control Possession'da P 0,31 / 0,43 / 0,55 / 0,67 / 0,79.

| Değişken | Formül | Much less | Less | Normal | More | Much more |
|---|---|---|---|---|---|---|
| Pres tetiği, kendi yarımız (2.17) | 14 + 14 P | 18,3 m | 20,0 m | 21,7 m | 23,4 m | 25,1 m |
| Pres tetiği, rakip yarısı | 3 + 12 P | 6,7 m | 8,2 m | 9,6 m | 11,0 m | 12,5 m |
| Topu yeni alana ek | P ≥ 0,5 ise + 5, değilse + 2 | + 2 | + 2 | + 5 | + 5 | + 5 |
| İkinci presçi rakip yarısında / kendi yarımızda | P ≥ 0,6 / P ≥ 0,4 | yok / yok | yok / var | yok / var | var / var | var / var |
| Savunma hattı topun gerisinde (2.18) | 18 − 8 P | 15,5 m | 14,6 m | 13,6 m | 12,6 m | 11,7 m |
| Forvet tavanı (hat +) | 10 + 18 P | 15,6 m | 17,7 m | 19,9 m | 22,1 m | 24,2 m |
| Orta saha tavanı (hat +) | 9 + 7 P | 11,2 m | 12,0 m | 12,9 m | 13,7 m | 14,5 m |
| Savunma bloğunun eni (2.19) | 0,50 + 0,20 P | ×0,56 | ×0,59 | ×0,61 | ×0,63 | ×0,66 |
| Forvet adam alır | P < 0,4 | evet | hayır | hayır | hayır | hayır |
| Topsuz koşu enerjisi (2.22) | 0,8 + 0,4 P | ×0,92 | ×0,97 | ×1,02 | ×1,07 | ×1,12 |
| Müdahale başına faul (2.21) | 1 − `MatchFoulPressK` (0,6) × (P − 0,5) | ×1,12 | ×1,05 | ×0,97 | ×0,90 | ×0,82 |
| Geçişte ileri pas primi cf (2.14, C 0,35) | (0,15 + 0,30 (1 − P)) payı | ×1,30 | ×1,27 | ×1,24 | ×1,21 | ×1,18 |

Baskı altındaki (presçi 2 m içinde) rakibin pas sapması ×1,25; 2,5 m'ye gelen presçi rakibin kararını 0,8 sn öne çeker. **Maçta:** yüksek pres topu tutana daha uzaktan ve daha yukarıda basar: rakibe az zaman ve yer bırakır, onu hataya zorlar, topu yukarıda kazanır; karşılığında presçiler yerinden çıkar, savunmanın arkasında ve arasında alan kalır, takım daha çok yorulur. Düşük pres bloğu kurar, rakibe topu verir. **FM notları:** yüksek → rakibe zaman ve alan az, rakibi hataya zorlar, yerinden çıkan savunma, daha çok yorulma; düşük → tersi. **Ölçü** (Control Possession v Control Possession, 40'ar maç; Much less / Less / Normal / More / Much more): rakibin pas sayısı 731 / 662 / 590 / 553 / 505 ve isabeti %90 / 88 / 85 / 83 / 80; kazanılan müdahale 50 / 57 / 62 / 68 / 68, kesme 38 / 42 / 48 / 51 / 53; topla oynama %39 / 44 / 49 / 51 / 55; kendi şutu 12 / 14 / 16 / 18 / 18; rakibin son üçlüğe girişi 25 / 25 / 30 / 32 / 33 ve xG'si 0,76 / 0,88 / 1,05 / 1,27 / 1,26; ilk 11'in maç sonu enerjisi 30,5 / 29,2 / 27,5 / 26,2 / 25,2; faul 7 / 8 / 10 / 10 / 10,5. **Sahadaki yer** (kayıttaki ligin yapay zekâ maçları, ev sahibi, 10 maç; Much less / nötr / Much more — Maç Motoru §23.20): rakip kendi üçlüğünde toptayken en ilerideki üç oyuncumuz 66,7 / 70,2 / 75,7 m'de, topa 12 m içinde 0,60 / 0,94 / 1,24 oyuncu, en gerideki dörtlü 45,4 / 46,4 / 48,4 m'de — talimat sahada belirgindir.

### 6.12 Defensive transition — Regroup · Standard · Counter-press (CounterPress = stil tabanı + 0,05 m ± 0,35)

FM26'nın Defensive Transition'ı. Karşı pres düğmesinin tabanı stilden gelir (3.1: Gegenpress 0,85, Control Possession 0,60, Wing Play 0,50, Counter Attack 0,35, Park the Bus 0,25); mentalite kademe başına ± 0,05 ekler (Standard "mentaliteye göre": Very Attacking + 0,10), talimat ± 0,35 (0–1'e kırpılır). Her mekanizma top kaybından sonraki **karşı pres penceresinde** işler; CounterPress < 0,5 Regroup davranışı, ≥ 0,6 karşı pres davranışı sayılır.

| Değişken | Formül | Control Possession: Regroup 0,25 · Standard 0,60 · Counter-press 0,95 | Gegenpress: Regroup 0,50 · Standard 0,85 · Counter-press 1,00 |
|---|---|---|---|
| Karşı pres penceresi (top kaybından sonra) | 2 + 4 CounterPress | 3,0 · 4,4 · 5,8 sn | 4,0 · 5,4 · 6,0 sn |
| Pencerede kendi yarımızda tetik ek (2.17) | + 12 P × CounterPress | + 1,7 · + 4,0 · + 6,3 m | + 4,2 · + 7,1 · + 8,4 m |
| Pencerede rakip yarı sahasında tetik ek (2.17) | + `MatchCpTrigger` (10) × (CounterPress − 0,5) × 2 (artı payı yeterli adam ister) | − 5,0 · + 2,0 · + 9,0 m | 0 · + 7,0 · + 10,0 m |
| Pencerede ikinci presçi (CounterPress ≥ 0,6, yeterli adam) | her zaman, 15 + `MatchCpPress2` (10) × (CounterPress − 0,5) × 2 m | yok · 17,0 · 24,0 m | yok · 22,0 · 25,0 m |
| Pencerede üçüncü presçi (ikinci presçi varken) | topa `MatchCpPress3` (22) m içindeki üçüncü en yakın oyuncu; topun 5 m gerisinde, ikinci presçinin karşı yanında durur | yok · var · var | yok · var · var |
| Pencerede topu yeni alana müdahale (rakip yarıda, CounterPress ≥ 0,6, yeterli adam; 2.21) | bekleme yok, fırsat × (1 + 0,7 × (CounterPress − 0,5) × 2) | yok · ×1,14 · ×1,63 | yok · ×1,49 · ×1,70 |
| Yeterli adam ("requires enough nearby players") | topa `MatchCpNearbyRange` (20) m içinde en az `MatchCpNearby` (2) saha oyuncusu; yoksa artı pay, ikinci presçi ve hemen müdahale düşer | — | — |
| İleri oyuncuların hücum yerini koruması (CounterPress ≥ 0,5) | 1 + 3 CounterPress (≥ 0,6: yalnız topa 25 m içindekiler) | yok · 2,8 · 3,9 sn | 2,5 · 3,6 · 4,0 sn |
| Regroup (CounterPress < 0,5), rakip yarısında ilk 2 sn | ilk presçi yalnız yavaşlatır (jokey, müdahale yok), ikinci presçi gelmez | var · yok · yok | yok · yok · yok |
| Regroup, top kaybından sonraki 4 sn | ileri oyuncular da hedefinin 4 m önündeyse sprintle döner; hat ve blok `MatchRegroupDrop` (6) × (0,5 − CounterPress) × 2 m daha derin | 3,0 m · 0 · 0 | 0 · 0 · 0 |

**Bedeli** (Maç Motoru §22.11): pencerede bütün takımın topsuz koşusu enerjiyi × (1 + 0,8 × karşı pres payı) yer (`MatchCpRunCost`; Counter-press ×1,8), karşı pres payı (tetik eki, ikinci presçi, hemen müdahale) × (1 − 0,8 × takımın ortalama yorgunluğu) — yorgun takım topu kaybettiği yerde geri isteyemez; pencerede pres kırılırsa (6.11) rakip geçişe çıkar. Pencerede genişliğin karşı pres payı da işler (+ (0,5 − W) × 20 m, 6.1). Pencere kapanınca ya da top kaybedenin yarı sahasına inince her şey olağan prese döner (2.17). **Maçta:** Counter-press topu kaybettiği yerde hemen geri ister: topu kazanan iki adam üstünde, daha uzaktan basılırken ve dalınırken ilk pasını verir; ileri oyuncular yakındaysa yerini korur — top yukarıda geri kazanılır; pres geçilirse savunma açıkta kalır, yakında yeterli adam yoksa karşı pres kurulamaz. Regroup önce şekle döner: ilk presçi topu tutanı yavaşlatır, kimse dalmaz, herkes koşarak yerine iner, hat 4 sn daha derin kurulur — kontraya karşı korur; top rakipte baskısız kalır, çabuk geri kazanılmaz. **FM notları:** Counter-press — topu çok çabuk geri alma şansı (+), rakip baskıda kalır (+), pres geçilirse savunma açık (−), top kaybında yeterli yakın adam ister (−); Regroup — şekle daha çabuk döner (+), kontraya karşı korur (+), topu çabuk geri kazanma şansı az (−), rakip topu daha az baskıyla toparlar (−); Standard — esnek, mentaliteye göre (+), uzmanlaşma yok (−). **Ölçü** (kayıttaki ligin yapay zekâ maçları, ev sahibi, 80 maç; saha yeri 10 maç — Maç Motoru §23.20; Regroup / nötr / Counter-press): rakip yarıdaki top kaybının 5 sn içinde geri kazanılması %9 / 12 / 16; kayıptan 3 sn sonra topa 12 m içindeki oyuncu 2,35 / 2,58 / 2,66, topun kale tarafındaki oyuncu 6,21 / 6,08 / 5,87; faul 6,0 / 6,2 / 7,4; rakibin pası 445 / 442 / 425; şut 11,2 / 11,0 / 12,5; nötre göre net xG +0,07 / — / +0,19 (120 maç, ± 0,11) — Counter-press ölçüm hassasiyetinin sınırındadır, bedeli yorgunluktur (tek maçta görünmez).

### 6.13 Defensive line — Much lower · Lower · Standard · Higher · Much higher (Line 0,1 / 0,3 / 0,5 / 0,7 / 0,9; mentalite ± 0,05 m)

FM26'nın Defensive Line'ı; Standard "mentaliteye göre" (Very Attacking + 0,10 = + 1,9 m). Sahada gözle görülür (karar; Maç Motoru §22.15): top orta bölgedeyken iki uç arasında hat 10 m oynar. Hat kale çizgisine 11 m'den (blok 9 m'den) çok yaklaşmaz ve 44 + 12 P + (Line − 0,5) × 10 m'yi (+ rakip kendi kalesine indikçe 8 m) geçmez. Eksik adamda hat adam başına − 0,08, fazla adamda + 0,06 (3.6).

| Değişken | Formül | Much lower | Lower | Standard | Higher | Much higher |
|---|---|---|---|---|---|---|
| Savunma hattı ve blok merkezi (2.18) | + (Line − 0,5) × `MatchLineShift` (19) m | − 7,6 m | − 3,8 m | 0 | + 3,8 m | + 7,6 m |
| En ileri hat sınırı ve blok tavanı (2.18) | + (Line − 0,5) × `MatchLineCap` (10) m | − 4 m | − 2 m | 0 | + 2 m | + 4 m |
| Topta artçı savunmanın sınırı (2.16) | + (Line − 0,5) × `MatchLineRest` (8) m | − 3,2 m | − 1,6 m | 0 | + 1,6 m | + 3,2 m |
| Hatlar arası boşluk (orta saha ve hücum ortası tavanı) | × (1 − `MatchLineCompact` (0,2) × (Line − 0,5) × 2) | ×1,16 | ×1,08 | ×1,00 | ×0,92 | ×0,84 |
| Kaleci çıkış menzili | 20 + `MatchLineSweep` (8) × (Line − 0,5) × 2 m | 13,6 m | 16,8 m | 20 m | 23,2 m | 26,4 m |
| Rakip koşucusunun erken çıkma payı (ofsayt) | × (1 + `MatchLineOffside` (0,6) × (Line − 0,5) × 2) | ×0,52 | ×0,76 | ×1,00 | ×1,24 | ×1,48 |
| Kendi yarıda pres tetiği (2.17) | + `MatchLineTrigger` (4) × (Line − 0,5) × 2 m | − 3,2 m | − 1,6 m | 0 | + 1,6 m | + 3,2 m |

**Yüksek hattın arkası** (Maç Motoru §22.11): hat kendi kalesinden 49 m'den uzaklaştıkça (46 m'de tam; pres yüksekken hat talimattan bağımsız da oraya çıkar) rakibin ara pası / aşırtması daha derindeki koşucuya (+6 m), daha uzaktan (+12 m), daha uzun koşu payıyla (+10 m) ve iki kat istekle oynanır; hat orta çizgiyi geçtiyse rakibin kendi yarısındaki koşucusu ofsayt olmaz. Kademe tablosu Line'ın talimat payını gösterir; mentalite uçlarda ± 0,10 ekler (Much higher + Very Attacking = 1,0). **Maçta:** yüksek hat rakibi kendi yarısına sıkıştırır, hatlar arası daralır, daha uzaktan basılır, rakip koşucu daha çok ofsayta düşer; arkaya atılan topa (ara pas, aşırtma, bire bir) açıktır ve kaleciye süpürücülük düşer. Düşük hat arkayı kapatır, kaleciyi korur; savunmanın önünde ve ceza sahası kenarında alan bırakır. **FM notları:** Lower / Much lower — ara paslara karşı koruma (+), kaleci korunur (+), savunmanın önünde alan (−), ceza sahası kenarında alan (−); Higher / Much higher — hatlar arasını sıkıştırır (+), ofsayt şansı (+), direkt ara pasa açık (−), kaleciye süpürücülük (−); Standard — mentaliteye göre esnek (+), iki ucun uzmanlığı yok (−). **Ölçü** (kayıttaki ligin yapay zekâ maçları, ev sahibi; Much lower / Standard / Much higher; saha yeri 15 maç, giriş ve denge 160 maç — Maç Motoru §23.20): savunmada en gerideki dört oyuncunun yüksekliği top rakibin üçlüğündeyken 42,0 / 46,0 / 49,6 m, top orta bölgedeyken 29,4 / 35,6 / 39,7 m, top bizim üçlükteyken 15,9 / 20,4 / 24,1 m; rakibin ofsaytı 0,15 / 0,7 / 1,55; son üçlüğe girişimiz 29,2 / 32,7 / 37,0; şut atılan–yenen 11,1–10,5 / 11,7–10,0 / 13,0–9,2; topla oynama %49 / 50 / 53; nötre göre net xG +0,02 ± 0,11 / — / +0,16 ± 0,11 (ölçüm hassasiyetinin içinde). Yüksek hat rakibi kendi yarısına iter: daha çok giriş ve şut, rakibe daha çok ofsayt; arkasına atılan topun bedeli Maç Motoru §22.11'dedir. Düşük hat arkayı kapatır, rakibi nadiren ofsayta düşürür, hücuma daha az çıkar.

### 6.14 Tackling — Stay on feet · Standard · Get stuck in (Tackle 0,1 / 0,5 / 0,9)

FM26'nın Tackling'i (eski beş kademenin uçları; eski kayıttaki ±2 yüklenirken ±1'e kırpılır).

| Değişken (2.21) | Formül | Stay on feet | Standard | Get stuck in |
|---|---|---|---|---|
| Müdahale fırsatı | × (0,6 + 0,8 Tackle) | ×0,68 | ×1,00 | ×1,32 |
| Kazanma olasılığı (eşit nitelikte) | logit − 0,32 × (Tackle − 0,5) × 2 (`MatchTackleRash`) | %56 | %50 | %44 |
| Kazanma olasılığı — topla üstüne gelen sürücüye karşı (eşit nitelikte) | aynı logit + 0,405 (`MatchDribbleBias`) | %66 | %60 | %54 |
| Faul olasılığı (müdahale başına) | `MatchFoulStayFeet` · 1 · `MatchFoulStuckIn`; arası doğrusal | ×1,00 | ×1,00 | ×1,20 |
| Geçilen savunmacının yerinden çıkma süresi | 1,0 × (0,25 + 1,5 Tackle) sn | 0,4 sn | 1,0 sn | 1,6 sn |

Gövdesine takılmış sürücüye fırsat sabit %60'tır, talimat çarpanı uygulanmaz. **Maçta:** Get stuck in adamına girer, çok dalar — top çok geri alınır, atak kaynağında kesilir; karşılığında müdahale başına daha kolay geçilir, faul ve kart artar, geçilen savunmacı daha uzun süre yerinden çıkmış kalır. Stay on feet ayakta kalır, eşlik eder, kale tarafında durur — seyrek ama zamanında girer (müdahale başına daha çok kazanır), faul ve kart az, şekil bozulmaz; rakip topla daha çok zaman bulur, atak kaynağında daha az kesilir. **FM notları:** Get stuck in — rakibi tedirgin eder (+), atağı erken keser (+), savunmacılar yerinden çıkar (−), serbest vuruş riski (−); Stay on feet — savunmacılar yerinden çıkmaz (+), serbest vuruş riski düşük (+), rakibe topla zaman verir (−), atağı kaynağında daha az keser (−). **Ölçü** (Control Possession aynası, ev takımı 50'şer maç; Stay on feet / Standard / Get stuck in): ikili mücadele 123 / 148 / 174, kazanılan 63 / 74 / 85 (oran %51 / 50 / 49), faul Standard'ın 0,77 / 1 / 1,31 katı, sarı kart 0,66 / 1 / 0,98 katı, kırmızı kart 0,5 / 1 / 2 katı (maç başına seviye: maç motoru belgesi §13.5), yenen şut 12,1 / 11,9 / 11,3, yenen xG 1,50 / 1,53 / 1,46, kendi xG 1,75 / 1,71 / 1,97 (kazanılan toptan atak). Kazanma lojitine ±0,2 pay varken Get stuck in hem çok hem iyi kazanıyordu; kaldırıldı. Get stuck in'in bedeli maç içinde değil sezonda: üçte bir fazla faul (tehlikeli bölgede serbest vuruş) ve iki kat kırmızı kart; Stay on feet faulü dörtte bir, sarı kartı üçte bir azaltır.

### 6.15 Marking — Zonal · Looser · Normal · Tighter · Man-to-man (Mark 0,1 / 0,3 / 0,5 / 0,7 / 0,9)

FM26'da takım düzeyinde karşılığı yoktur (markaj oyuncu talimatıdır); artı ve eksileri kendimiz tanımladık: sıkı markaj alıcıya topu zor getirir, markajcı adamına daha çok dalar, bir fazla adam alınır — karşılığında markajcı hareketle geçilir (bire bir), faul ve şekil bozulması; bölge markajı şekli ve kale tarafını korur, az faul yapar — karşılığında alıcı rahat alır, markajcı az dalar. Sıkı markajın kazancı markajcının Marking niteliğine bağlıdır, bedeli zayıf markajcıda büyür.

| Değişken (2.20) | Formül | Zonal | Looser | Normal | Tighter | Man-to-man |
|---|---|---|---|---|---|---|
| Adam alma menzili | × (0,8 + 0,4 Mark) | ×0,84 | ×0,92 | ×1,00 | ×1,08 | ×1,16 |
| Aynı anda adam alan sayısı | round(4 + 2 Mark) | 4 | 5 | 5 | 5 | 6 |
| Adamına kale tarafı mesafe (ceza sahası dışı / içi) | 2,6 / 1,5 m × (1,2 − 0,4 Mark) | 3,0 / 1,7 m | 2,8 / 1,6 m | 2,6 / 1,5 m | 2,4 / 1,4 m | 2,2 / 1,3 m |
| Markajlı alıcıya (rakip 1,8 m içinde) pas sapması | × (1 + `MatchMarkRecvErr` (0,6) × (Mark − 0,5) × 2 × q); sıkı tarafta q = clamp((markajcının Marking'i − 6) / 10; 0; 1,2), gevşek tarafta q = 1 | ×0,52 | ×0,76 | ×1,00 | Marking ≤ 6: ×1,00 · 11: ×1,12 · 16+: ×1,24 | Marking ≤ 6: ×1,00 · 11: ×1,24 · 16: ×1,48 · 18+: ×1,58 |
| Markajcının adamını kaçırması: markaj noktasından sapma (1σ) | `MatchMarkSlop` (2) × (1 − Marking/20) × (0,5 + Mark) m | Marking 8: 0,7 m · 18: 0,1 m | 8: 1,0 · 18: 0,2 | 8: 1,2 · 18: 0,2 | 8: 1,4 · 18: 0,2 | 8: 1,7 · 18: 0,3 |
| Markajcının kendi adamına müdahale fırsatı (2.21) | × (0,7 + 0,6 Mark) | ×0,76 | ×0,88 | ×1,00 | ×1,12 | ×1,24 |
| Markajcının kendi adamına faulü | × (1 + `MatchFoulMarkK` (0,1) × (Mark − 0,5)) × (0,85 + 0,3 (1 − Marking/20)) (Marking 10'da 1) | ×0,96 | ×0,98 | ×1,00 | ×1,02 | ×1,04 (Marking 8: ×1,07 · 18: ×0,92) |

Top tarafındaki mesafe sabittir (0,8 m; ceza sahasında 1,0). Menzil ayrıca Marking niteliğine (8 + 10 × Marking/20) ve satıra (defans ve defansif orta saha ×1,1, orta saha ×1,0, ileri ×0,75) bağlıdır. **Maçta:** Man-to-man savunmacıyı adamına yaklaştırır ve daha uzaktaki adamı da alır — markajlı adama pas sapar, markajcı dalar; adamını izleyen savunmacı bölgesini boşaltır ve hareketle geçilir (bire bir artar), daha çok faul yapar. Zonal adamla arada boşluk bırakır, pas hattını ve bölgeyi tutar, az faul yapar; alıcı topu rahat alır. **Sıkı markajın bedeli markajcının Marking'iyle ölçülür:** Marking 6 ve altındaki markajcı alıcıya hiç pas sapması kazandırmaz (q = 0), 11 yarısını, 16 tamamını; sıkı markajda zayıf markajcı adamını tam bulamaz (Marking 8 Man-to-man'de ~1,7 m yanlış yerde durur — adam serbest kalır, Zonal'da 0,7 m) ve adamına daha çok faul yapar (Marking 8 ×1,19, 18 ×1,02). Gevşek markaj tarafı Marking'den bağımsızdır: Zonal zayıf markajcıyı bölgeyle korur. **Ölçü** (Control Possession aynası, ev takımı 50'şer maç; Zonal / Normal / Man-to-man — rakibin sayıları): Brighton (defans + orta saha Marking ort 11,8) xG 1,62 / 1,58 / 1,83, şut 14,1 / 14,6 / 15,1, bire bir 1,3 / 1,4 / 1,5, pas isabeti %83,7 / 83,9 / 84,4; kendi faul 11,8 / 10,9 / 11,6. Arsenal (Marking ort 13,9) xG 1,21 / 1,18 / 1,06, şut 11,1 / 11,3 / 10,2, bire bir 0,7 / 1,1 / 0,9; kendi faul 12,3 / 12,6 / 13,7; G-B-M 27-14-9 / 24-14-12 / 32-12-6. Ortalama markajcıyla Man-to-man +0,25 xG yedirir, iyi markajcıyla −0,12 kazandırır (gürültü ±0,1); Zonal iki takımda da Normal'e denk. **Sahadaki yer** (kayıttaki ligin yapay zekâ maçları, ev sahibi, 10 maç; Zonal / nötr / Man-to-man — Maç Motoru §23.20): kendi 40 m'mizdeki rakibe en yakın oyuncumuz 5,53 / 5,29 / 5,10 m uzakta, 2,5 m içinde %24 / 24 / 25 — talimat sahada ayırt edilmez; etkisi pas sapması, faul ve bire birdedir. Kale tarafı mesafesi ×0,68 (eski Man-to-man) ve 7 adam alma ile adam adama 1,96–1,99 xG yiyor, büyük pozisyon +%30, bire bir +%60 oluyordu; mesafe ×0,84'e, adam sayısı 6'ya çekildi, pas sapması payı 0,6 eklendi. Nitelik kapısı (Marking − 8)/10 ile ortalama takımda Man-to-man +0,26–0,32 xG yediriyordu (çok cezalı); (Marking − 6)/10'a alındı.

### 6.16 Kalibrasyon durumu

| Talimat | FM notlarına göre kalibre | Ölçü |
|---|---|---|
| Attacking width | evet | iki uç: 80 maç (6.1) |
| Tempo | evet | iki uç: 120 maç (6.2) |
| Passing directness | evet | iki uç: 120 maç (6.3) |
| Pass reception | evet | 50'şer maç (6.4) |
| Dribbling | evet | 50'şer maç (6.5) |
| Transition | evet | 50'şer maç (6.7) |
| Patience | evet | 50'şer maç (6.8) |
| Shots from distance | evet | iki uç: 120 maç (6.9) |
| Pressing | evet | 40'ar maç (6.11) |
| Defensive transition | evet | iki uç: 120 maç (6.12) |
| Time wasting | evet | 50'şer maç (6.6) |
| Attacking focus | evet | üç odak: 80 maç (6.10) |
| Tackling | evet | 50'şer maç (6.14) |
| Defensive line | evet | iki uç: 160 maç (6.13) |
| Marking | kendi artı/eksilerimizle | 50'şer maç (6.15) |

Kalibrasyon yöntemi her talimat için aynıdır: FM'in personel notlarındaki artı ve eksilerin her biri motorda ölçülebilir bir sayıya bağlanır, kademeler 50'şer maçla ölçülür; bir not görünmüyorsa motora mekanizma eklenir ya da çarpan ayarlanır; sonunda kademelerin net xG'si denk olmalıdır (1.3).

**Kademelerin maç sonucuna etkisi ve taktik payı** (3.9; ölçü: iki takımın dizilişi, stili, mentalitesi ve on beş talimatı rastgele çekilen 12.000 maç — Maç Motoru §23.16). Hücredeki ilk sayı kademenin nötr kademeye göre puan/maç etkisidir (standart hata 0,02–0,025), parantezdeki kademenin taktik payına kattığıdır (beş stilin ortalaması, Balanced). Hedef: hiçbir kademe ±0,05'i geçmez.

| Talimat | −2 | −1 | +1 | +2 |
|---|---|---|---|---|
| Attacking width (Very narrow … Very wide) | 6.1 (−0,14) | — (−0,07) | — (+0,07) | 6.1 (+0,14) |
| Tempo (Much lower … Much higher) | 6.2 (+0,07) | — (+0,01) | — (+0,07) | 6.2 (+0,20) |
| Passing directness (Much shorter … Much more direct) | 6.3 (+0,16) | — (+0,08) | — (−0,08) | 6.3 (−0,16) |
| Pressing (Much less … Much more) | −0,04 (+0,33) | −0,03 (+0,16) | +0,01 (−0,11) | 0,00 (−0,21) |
| Defensive line (Much lower … Much higher) | 6.13 (+0,22) | — (+0,11) | — (−0,11) | 6.13 (−0,22) |
| Attacking focus (Left wing · Both wings · Through the middle · Right wing) | 6.10 (0) | 6.10 (0) | 6.10 (0) | 6.10 (0) |
| Marking (Zonal … Man-to-man) | −0,03 (0) | +0,01 (0) | −0,01 (0) | +0,01 (0) |
| Pass reception (Pass to feet · Pass into space) | | −0,03 (0) | +0,01 (0) | |
| Dribbling (Discourage · Encourage) | | −0,01 (+0,10) | −0,03 (−0,10) | |
| Time wasting (Never · More often) | | 0,00 (0) | −0,13 (0) | |
| Attacking transition (Hold shape · Counter-attack) | | 0,00 (+0,28) | +0,02 (−0,25) | |
| Patience (Hit early crosses · Work ball into box) | | −0,04 (−0,10) | −0,03 (+0,10) | |
| Shots from distance (Discourage · Encourage) | | 6.9 (0) | 6.9 (0) | |
| Defensive transition (Regroup · Counter-press) | | 6.12 (0) | 6.12 (0) | |
| Tackling (Stay on feet · Get stuck in) | | −0,06 (0) | −0,05 (0) | |

Attacking width, Defensive line, Attacking focus, Tempo, Passing directness, Shots from distance ve Defensive transition satırlarının puan etkisi bu ölçüde yoktur: kademelerinin sahadaki yeri Maç Motoru §22.15'in katsayılarıyladır ve dengeleri uç kademelerde 80–160 maçla ölçülür (6.1, 6.2, 6.3, 6.9, 6.10, 6.12, 6.13 — net xG farkı ±0,12–0,15 hassasiyetle denk; ara kademeler ölçülmez). Time wasting More often maç boyu açık bırakılınca kaybettirir (−0,13): öndeyken, maçın sonunda kullanılmak içindir (6.6). Tackling'in dengesi taktik payından değil kazanma olasılığından gelir (6.14). Mentalite (Balanced'a göre): Very Defensive −0,04 · Defensive −0,05 · Attacking 0,00 · Very Attacking −0,03. Stil (Gegenpress'e göre): Control Possession +0,08 · Wing Play +0,03 · Counter Attack +0,06 · Park the Bus +0,03.

## 7. Dizilişin etkisi

Diziliş bir düğme değildir: motor dizilişi yalnız on bir **yer kodu** (`Lineup.PitchSlot`) olarak görür ve her yerin **satırı** (Row: 0 forvet · 1 hücum ortası / kanat · 2 orta saha · 3 ön libero / kanat beki · 4 defans · 5 kaleci) ile **sütunu** (Col: 0 sol kanat · 1–3 iç · 4 sağ kanat) bütün rol kurallarına girer. Aynı stil farklı dizilişlerle farklı oynar çünkü kim "forvet", kim "kanat", kim "bek" sayılıyor dizilişten gelir.

**7.1 Ev yerleri** (`Homes`, takım bakışı, m): satır → x: kaleci 5 · defans 17 · ön libero 27 · orta saha 36 · hücum ortası 44 · forvet 52; sütun → y: kanatlar 9 / 59; iç oyuncular tek ise 34, iki ise 23 / 45, üç ve fazlası 16 … 52 eşit aralık. Şekil tabanı her adım ev yeri + blok kayması (4.4, 6.12) + genişlik (6.1) ile kurulur; her oyuncunun kişisel sapması (NoiseX σ 1,2 m, NoiseY σ 1,0 m, hat payı Slack σ 1,3 m) eklenir.

**7.2 Hazır dizilişler ve motorun gördüğü roller:**

| Diziliş | Yerler | Forvet (satır 0) | Kanat (sütun 0/4, satır ≤ 2) | Bek / kanat beki (sütun 0/4, satır ≥ 3) | Yalnız kanat adamı bek (LoneWide) |
|---|---|---|---|---|---|
| 4-2-3-1 | DR DCR DCL DL · MCR MCL · WR AMC WL · STC | 1 | WR, WL | DR, DL | — |
| 4-4-2 | DR DCR DCL DL · MR MCR MCL ML · STL STR | 2 | MR, ML | DR, DL | — |
| 4-3-3 | DR DCR DCL DL · DMC · MCR MCL · WR WL · STC | 1 | WR, WL | DR, DL | — |
| 4-1-4-1 | DR DCR DCL DL · DMC · MR MCR MCL ML · STC | 1 | MR, ML | DR, DL | — |
| 4-4-1-1 | DR DCR DCL DL · MR MCR MCL ML · AMC · STC | 1 | MR, ML | DR, DL | — |
| 3-5-2 | DCR DC DCL · WBR WBL · DMC MCR MCL · STL STR | 2 | — | WBR, WBL | WBR, WBL |
| 3-4-3 | DCR DC DCL · MR MCR MCL ML · STL STC STR | 3 | MR, ML | — | — |
| 5-3-2 | WBR DCR DC DCL WBL · MCR MC MCL · STL STR | 2 | — | WBR, WBL | WBR, WBL |
| 4-3-1-2 | DR DCR DCL DL · MCR MC MCL · AMC · STL STR | 2 | — | DR, DL | DR, DL |

LoneWide bek (kanadında önünde satır ≤ 2 oyuncu yok) kanat hücumcusu (WideAtt) sayılır: genişliği o verir (6.1), boşa koşucu olabilir, kanattan sürüş kuralları ona işler, itişi +0,3 (6,6 m daha önde). 3-4-3'te bek yoktur: kanat orta sahaları geniş durur, stoperler artçı kalır; 4-3-1-2 ve 3-5-2'de kanat orta sahası yoktur: beklerin / kanat beklerinin ileri çıkışı genişliği belirler.

**7.3 Savunmada satır kademeleri** (6.11): defans (satır ≥ 3) hat + Slack; orta saha hat + 9–16 m; hücum ortası ve kanatlar hat + 8–20 m (4-2-3-1 savunmada 4-4-1-1 olur); forvetler hat + 10–28 m. Orta stoperler (satır 4, sütun 1–3) top 25 m'den uzakta ve sürücü yavaşsa presçi sıralamasında 6 m ceza alır (hattan çıkmaz); örtücü stoper (`IsCoverCb`) yalnız satır 4'ten; toparlanma koşusu satır ≤ 2'den; forvetler P < 0,4 iken adam alır (yüksek preste presçi kalırlar); markaj menzili satıra göre (6.15). Bek çıkışı (`FbEngage`) yalnız sütun 0/4, satır ≥ 3'ten: kanattaki topa 20 m (uçuşta 26 m) içindeyse 6 m önüne.

**7.4 Hücumda satır / sütun kuralları** (akış belgesi "hücum kuralları" sırası): forvet ≥ top + 16 (rakip hattının 4 m içinde), iç hücum ortası ≥ top + 8, kanat ≥ top + 2, orta saha ≥ top − 5; kanatlar ve LoneWide bek çizgiye (6.1); uzak kanat içeri (22 / 46), kanattan kaçış sprinti her 4 sn'de kendi evresinde; bindirme, bek itişi, underlap (4.4); stoperler orta çizgiden en çok 18 m açılır; iç hücum ortası forvetin koridorundan (yanal 7 m, boyuna 16 m) kaçar; kanat oyuncusu kendi bekinin 12 m yakınında beklemez; boşa koşucular satır ≤ 1 ya da WideAtt'tan (yorgunluk sıralamada 8 m ceza); ceza sahası doldurma: forvet 92 − 3|Col − 2| m'de penaltı noktası / yakın direk, iç hücum ortası 87 m uzak taraf, uzak kanat 91 / 88 m, yakın orta saha 82 m ceza yayı; hatta bekleyen ileri oyuncu (satır ≤ 1) 2 m salınır (4–6 sn periyot).

**7.5 Destek üçgeni** (`SupportRoles`, dizilişten bağımsız): topu tutanın arkasında emniyet (0), ilerisinde bağlantı (1), yanlarda çıkış (2, 3) — en yakın uygun oyuncular, birkaç saniye yapışkan; `SupportPoint` noktaları çakışmaz.

**7.6 Duran top ve santra dizilişleri.** Korner ve 42 m içindeki serbest vuruşta hücumun satır ≤ 2 oyuncuları ceza sahasına (90 + 4 sin(k) m, 24–44 m yanal), savunmanın satır ≥ 2 oyuncuları önlerine; baraj en yakın 1–6 savunmacı; kale vuruşunda ileri oyuncular hatta. Santra (`KickOffShape`): vuran takımda forvet santra noktasında, diğer ileri / orta saha oyuncuları yuvarlağın kenarında 6,5–8 m geride, kanatlar orta çizgide 21 m açıkta, bekler 14 m, stoperler 19,5 m geride; karşı takımda iki forvet yuvarlağın kenarında, tek forvet 9,5 m geride ortada, hücum ortası 10 (13,5) m, orta saha 11,5 m, ön libero 14 m, kanatlar 13 m, bekler 17 m, stoperler 19 m geride; kaleci ceza noktası civarında.

**7.7 Yapay zekânın dizilişi** §9'dadır (maç günü hazırlığı · diziliş).

**7.8 Ölçülen etki** (Control Possession / Balanced, rakip 4-2-3-1, 16'şar maç; taban 4-2-3-1 v 4-2-3-1 şut 16 / 15, xG 1,15 / 1,05): 4-3-3 şut 15 / 13, xG 0,96 / 0,72; 3-4-3 17 / 15, 0,97 / 1,21; 4-1-4-1 10 / 13, 0,72 / 0,75 (orta 8); 4-4-2 12 / 14, 0,60 / 0,86; 4-3-1-2 13 / 17, 0,62 / 1,25; 3-5-2 10 / 16, 0,48 / 0,91 (topla oynama %59, son üçlüğe giriş 18 / 33); 5-3-2 12 / 17, 0,64 / 1,26. Kanatsız dizilişler topu tutar ama ceza sahasına girişi azdır.

## 8. Oyuncu nitelikleri maça nasıl yansıyor

Oyuncu maça dört katmanla girer: ham nitelikler önce **on yedi bileşik puana** (8.1) dönüşür; her bileşik kullanılacağı anda **etkin değere** (8.2: aşinalık, enerji, keskinlik, moral, maç günü rastgelesi, form, takım çarpanları) çevrilir; birkaç ham nitelik bileşiğe girmeden **doğrudan** okunur (8.5); maç başında oyuncu başına **sabitler** (8.3) kurulur. Aşağıda her bileşiğin hangi fonksiyonda hangi formüle girdiği verilir (8.4).

**Kalite kontrastı** (`MatchQualityContrast` 1,75; Motor §3.6). Motor oyuncunun ham niteliklerini olduğu gibi değil, maça göre kaydırılmış okur: maç başında her oyuncunun bütün nitelikleri yuvarla(0,75 × (OVR − maçın ilk 22'sinin OVR ortalaması)) iç puan kayar (5 iç puan FM ölçeğinde 1). Aşağıdaki bileşikler (8.1) ve doğrudan okunan nitelikler (8.5) bu kaydırılmış değerlerle hesaplanır. Denk takımların maçında kayma sıfıra yakındır; güçlü takımın oyuncuları zayıf rakibe karşı niteliklerinin üstünde, zayıf takımınkiler altında oynar — Best11'de 1 OVR sezonda 5,5 puan eder (Motor §23.17).

**8.1 Ham nitelik → bileşik** (`MatchRatings.Compute`, 1–20'ye kırpılır; boy payı = clamp((boy − 181)/8, −1,5, +1,5)):

| Bileşik | Formül |
|---|---|
| BuildUp (kurma) | ,40 Passing + ,15 FirstTouch + ,15 Vision + ,15 Decisions + ,15 Composure |
| Carry (taşıma) | ,30 Dribbling + ,20 Acceleration + ,15 Pace + ,10 Agility + ,15 FirstTouch + ,10 Flair |
| Create (yaratma) | ,30 Vision + ,25 Passing + ,10 Crossing + ,20 Decisions + ,15 Flair |
| Cross (orta) | ,55 Crossing + ,20 Vision + ,15 FirstTouch + ,10 Decisions |
| Finish (bitiricilik) | ,40 Finishing + ,20 Composure + ,25 OffTheBall + ,15 Anticipation |
| LongShot (uzaktan şut) | ,55 LongShots + ,15 Finishing + ,15 FirstTouch + ,15 Composure |
| Heading (kafa) | ,50 Heading + ,25 JumpingReach + ,15 Strength + ,10 Bravery + boy payı |
| Defend (savunma) | ,25 Tackling + ,22 Marking + ,18 Anticipation + ,10 Concentration + ,10 Strength + ,08 Aggression + ,07 Decisions |
| Press (pres) | ,30 WorkRate + ,20 Stamina + ,15 Acceleration + ,15 Aggression + ,10 Teamwork + ,10 Tackling — motorda kullanılmaz (8.9) |
| Aerial (hava topu) | ,40 Heading + ,30 JumpingReach + ,20 Strength + ,10 Bravery + boy payı |
| Pace (hız) | ,50 Acceleration + ,50 Pace (nitelik) |
| FreeKick | ,60 FreeKickTaking + ,25 LongShots + ,15 Composure |
| Penalty | ,60 PenaltyTaking + ,25 Composure + ,15 Finishing |
| Corner (korner) | ,60 Corners + ,25 Crossing + ,15 Vision |
| GkStop (kurtarış) | ,35 Reflexes + ,20 Handling + ,20 Positioning + ,15 OneOnOnes + ,10 Agility (saha oyuncusu 4) |
| GkAerial (kaleci hava) | ,40 AerialReach + ,20 Communication + ,15 Punching + ,25 Handling + boy payı (saha oyuncusu 5) |
| GkDist (dağıtım) | ,50 Kicking + ,30 Throwing + ,20 Composure — motorda kullanılmaz (8.9) |

**8.2 Etkin değer** (`Eff(p, bileşik)`) — bileşik kullanılacağı her anda:

Eff = bileşik × Fam × EnergyFactor(Energy) × SharpnessFactor × MoraleFactor × Noise × Form × DayForm × Boost × Coord × (1 − 0,04 × eksik adam)

| Çarpan | Formül / değerler |
|---|---|
| Fam (mevki aşinalığı, `PositionFit.FamiliarityAtSlot`) | Natural 1,00 · Accomplished 0,96 · Competent 0,90 · Unconvincing 0,82 · Awkward ve Ineffectual 0,72. Yerin kendi mevkisindeki aşinalık alınır (DCL = CB, DR = RB, ML = LM…; forvet yeri ST / CF'nin yükseği). Kademeler FM27'nin eşikleriyledir: mevki puanı ≥ 18 Natural, ≥ 15 Accomplished, ≥ 12 Competent, ≥ 9 Unconvincing, ≥ 5 Awkward, altı Ineffectual. Kanat beki yerleri (WBL/WBR) oyuncunun kanat bek puanıyla (FM27'nin WB puanı). |
| EnergyFactor | 1 − 0,30 × (1 − Energy/100): 100 → 1,00 · 70 → 0,91 · 50 → 0,85 · 0 → 0,70. Energy maç başında max(30, kondisyon), maç boyunca iner (8.3). |
| SharpnessFactor | 0,97 + 0,06 × keskinlik/100 (0,97 … 1,03). |
| MoraleFactor | Oyuncu başına, maç başına kurayla kademenin aralığından (maç boyunca sabit; `GameConfig.MoraleFactorMin / Max`): Very Poor 0,948–0,974 · Poor 0,9675–0,9935 · Okay 0,9805–1,0065 · Good 0,987–1,013 · Very Good 1,000–1,026 · Superb 1,013–1,039. Aralıklar komşu kademeyle örtüşür. |
| Noise (maç günü rastgelesi) | 1 + N(0, 0,02 + 0,08 × (1 − Consistency/20)); her maç yeniden çekilir — tutarlı oyuncu ±%2–3, tutarsız ±%10 (bütün bileşiklere aynı çarpan). |
| Form | 1 + 0,02 × clamp(son 5 maç ortalama puanı − 6,8, −0,8, +0,8) × n/5 (n = kayıt sayısı, 2'den azsa 1,0): en çok ±%1,6. |
| DayForm, Boost, Coord, eksik adam | Takım çarpanları (3.6–3.7). |

Bileşik olmayan doğrudan nitelikler (8.5) bu çarpanlardan geçmez — yalnız `Passing` pas sapmasında `Eff` ile okunur.

**8.3 Oyuncu başına sabitler** (`Build`, maç başında):

| Sabit | Formül | Nerede |
|---|---|---|
| MaxSpeed | kaleci 6,0; saha 5,4 + 2,8 × Pace/20 m/s (Pace 10 → 6,8; 20 → 8,2) | `Move`: v = MaxSpeed × (1 − 0,04 (1 − E/100)) × (1 − 0,28 × yorgunluk) × tempo × sürüş çarpanı × (geçilmişse 0,45) |
| React | 0,5 + U(0, 1) × (1,2 − 0,6 × Defend/20) sn | `Target`: aktör olmayan oyuncunun hedefe tepki yumuşatması (iyi savunmacı daha çabuk) |
| Tempo (topsuz canlılık) | 0,85 + 0,30 × WorkRate/20 (0,87 … 1,15) | `Move`: topla ilgisi olmayan oyuncunun temposu, topa uzaklıkla (35 m'de ×0,65) birlikte |
| Slack, NoiseX, NoiseY | N(0, 1,3) m hat payı; N(0, 1,2) / N(0, 1,0) m yer sapması | `Behave`: savunma hattı ve şekil yeri |
| Noise, Form, Fam, Base = max(30, kondisyon), Energy = Base | 8.2 | — |
| Burst = 1 (sprint deposu), PaceNoise = 1 | — | `Move` (8.5 Stamina) |

Enerji maç boyunca (`Move`): adımda − koşulan metre × (1 + 0,12 × eksik adam) × (hız > 5,5 m/s 0,0068 · > 3 m/s 0,0038 · yürüyüş 0,0024) × (1,3 − 0,6 × Stamina/20) × (kaleci 0,4) − 0,0012 × 0,5; devre arasında +5. Ölçek: 12 km koşan saha oyuncusu ~54 enerji harcar (devre arasında ~70, bitişte ~50). Yorgunluk `Tire` = clamp((72 − Energy)/52, 0, 1) hız, ivme, sprint tabanı ve deposu, pres tetiği, sürüş payı, markajdan sıyrılma sıklığı ve koşucu sırasına girer.

**8.4 Bileşik → kullanıldığı formül:**

| Bileşik | Fonksiyon | Formül |
|---|---|---|
| BuildUp | `Pass` | kısa / yerden pas sapması σ = 0,8 × (1,35 − 0,7 × Eff/20) m (20'de 0,52 m, 5'te 0,94 m) |
| BuildUp | `ThroughBall` | aşırtmanın boy hatası σ = 1,5 + 2,5 × (1 − Eff/20) + 0,06 × (uzaklık − 20)⁺ m; aşırtma faydası × (0,8 + 0,2 × BuildUp/20) |
| BuildUp | `AutoSubs` | yorgun oyuncunun değeri Eff(BuildUp + Defend); giren bunun %85'inden iyiyse değişiklik |
| Carry | `Move` | sürüş çarpanı 0,66 + 0,12 × Carry/20 + 0,12 × Pace/20 (hızlanmada +0,15, en çok 0,95) |
| Carry | `Decide` | sürüş payı 12 + 10 × Carry/20 (+ …; 2.9); taşıma faydası × (0,55 + 0,45 × Carry/20) |
| Carry | `TryFeint`, `Tackles` | ikili mücadele: p_savunma = Logistic(0,13 × (Defend_d − Carry_h) + …); çalımda sürücüye +0,3 lojit |
| Carry | `TryRoundKeeper` | kaleciyi çalımlama düellosu: p_forvet = Logistic(Logit(0,55) + 0,13 × (Carry_h − GkStop_kaleci)); kazanan boş kaleye vurur (isabet en az %80–92) |
| Carry | `FlightResolve` | kontrol olasılığı × (0,95 + 0,05 × Carry/20); aşırtmayı kontrol 0,70 + 0,15 × Carry/20; varışta rakibin ayağı topun üstündeyse kaptırma 0,7 × Logistic(0,10 × (Defend_o − Carry_r)) |
| Create | `Decide` | alıcı kalitesi q = 0,75 + 0,25 × Create_alıcı/20 (pas faydası çarpanı); ara pas faydası × (0,8 + 0,2 × Create_verici/20) |
| Create | `ThroughBall` | ara pas yanal sapması σ = 0,5 + 1,1 × (1 − Eff/20) m |
| Create | `ReplaceKeeper` | kaleciye geçecek oyuncu seçiminde (en düşük Defend + Create çıkar) |
| Cross | `Decide` | orta faydasında + 0,09 × Cross/20 |
| Cross | `Cross` | açık oyun ve serbest vuruş ortasının sapması σ = 1,2 + 2,6 × (1 − Eff/20) m (20 → 1,2 m, 10 → 2,5 m, 5 → 3,2 m) |
| Corner | `SetRestart` | korner vurucusu: liste yoksa sahadaki en iyi Corner (uzaklığa bakılmaz) |
| Corner | `Cross` | korner ortasının sapması σ = 1,2 + 2,6 × (1 − Eff/20) m |
| Corner | `Cross`, `Xg` | korner tehlikesi: o kornerden vurulan kafanın xG'si × (1 + `MatchCornerDangerSlope` 0,10 × (bileşik − `MatchCornerDangerRef` 12)), en az 0 — statik bileşik (Eff değil); 8'de ×0,60, 16'da ×1,40, 20'de ×1,80 (Motor §16.4) |
| Finish | `Shoot` | fin = Eff(Finish) (ceza sahası şutu, bire bir, kesme pası): q = Logistic(Logit(xG) + 0,13 (fin − 12) − 0,12 (gkv − 12) − 0,05 × baskı); gol olmayan şutun dışarı gitme olasılığı uzaklığa göre taban (5 m 0,03 … 27 m+ 0,78) − 0,012 (fin − 12) — maç motoru §14.5; boş kaleye nişan 0,55 + 0,015 (fin − 10); şut hızı 16 + 10 × fin/20 (+3 uzaktan) ± 2,5 |
| Finish | `Cross` | yerden ortanın alıcısı: 80 m'den ilerideki en iyi Finish (+ U(0, 6)) |
| LongShot | `Shoot` | ceza sahası dışından her vuruşta (bire bir ve serbest vuruş hariç) fin = Eff(LongShot) — gol olasılığına (0,11 lojit / puan; ceza sahası dışından ayrıca + `MatchLongShotBias` 1,40) ve dışarı gitme payına (−0,012 / puan) girer |
| Heading | `Shoot` | kafa / korner golünde fin = Eff(Heading); kafa şutu hızı 12–16 m/s; xG kafada ×0,6; kafa vuruşunun dışarı gitme payı + 0,12; eğim 0,16 lojit / puan (`MatchHeaderSlope`; ayakla vuruşta 0,11); orta / serbest vuruş kafasına + 0,65 lojit (`MatchHeaderBias`) |
| Heading | `Cross`, `Decide` | havadan ortanın alıcısı: en iyi Heading (+ U(0, 6)); kaleci degajının hedefi en iyi Aerial + Heading |
| Aerial | `FlightResolve` | hava düellosu p = Logistic(0,13 × (Eff_alıcı − Eff_rakip) − (orta 0,60 · korner 0,2 / pas 0,4)); kendi ceza sahasında topun 2,5 m içindeki kaleci düelloya girmez, eliyle oynar (`KeeperClaim`) |
| Aerial | `ReplaceKeeper` | değişiksiz kaleci kaybında kaleye geçen: en yüksek boy + Aerial |
| Defend | `FlightResolve` | yol üstü kesme q = Logistic(0,13 × (Eff − 10)): gövdeden geçen top %90, 1,6 m'de 0,75 q, 2,4 m'de 0,30 q |
| Defend | `Tackles`, `TryFeint` | ikili mücadele (yukarıda) |
| Defend | `Xg` | şutçuya 3,5 m içindeki en yakın rakibin baskısı = Eff(Defend) − 12 (lojite −0,05 × baskı) |
| Defend | `Build` | React (8.3); `AutoSubs`, `ReplaceKeeper` |
| Pace | `Build`, `Move` | MaxSpeed; sürüş çarpanı; hızlanma olasılığı (0,25 + 0,45 × Pace/20) × (1 − 0,5 × yorgunluk) |
| Pace | `Decide` | ara pas faydası × (0,6 + 0,4 × Pace_alıcı/20) |
| FreeKick, Penalty | `SetRestart`, `Shoot` | vurucu seçimi (serbest vuruşta FreeKick − uzaklık × 0,3 / 0,6; penaltıda en iyi Penalty); fin = Eff(FreeKick / Penalty); penaltı xG'si sabit 0,76; serbest vuruş xG'si uzaklığa göre 0,28 (20 m ve yakını) … 0,115 (30 m), FreeKick eğimi 0,11 lojit / puan — 15 üstü yarılanmaz, yıldız freni yok (maç motoru §16.3) |
| GkStop | `Shoot` | gkv = Eff(GkStop): q lojitinde −0,12 (gkv − 12) |
| GkStop | `TryRoundKeeper` | kaleciyi çalımlama düellosunda forvetin Carry'sine karşı (0,13 lojit / puan) |
| GkAerial | `Shoot` | kafa / korner şutunda gkv = Eff(GkAerial) |
| GkAerial | `KeeperClaim` | havadan topa eliyle çıkış: başarı = Logistic(2,2 + 0,20 × (Eff − 12) − 0,35 × topun 3 m içindeki rakip); başarırsa tutma payı 0,50 + 0,04 × (Eff − 12) − 0,12 × rakip, kalanı yumruk; başaramazsa ıskalar (kale 2 sn boş) |

Ek olarak kaleci değişiminde `BestSub` ve `Lineup.AutoPick` yerdeki OVR'yi (`PositionFit.BestAtSlot`) kullanır; bu OVR mevki ağırlıklarıyla hesaplanır ve maç motoruna girmez — yalnız kadro seçimine.

**8.5 Doğrudan okunan ham nitelikler** (bileşiğe girmeden):

| Nitelik | Fonksiyon | Formül |
|---|---|---|
| Decisions | `Gain` | ilk karar süresi × (1,12 − 0,25 × Decisions/20) (20 → ×0,87, 1 → ×1,11) |
| Decisions | `Decide` | tek dokunuş süresi oneTouch = 0,75 − 0,45 × Decisions/20 sn (presçi gelirken bu süre dolunca hemen oynar) |
| Acceleration | `Move` | ivme accel = (3,0 + 2,5 × Acceleration/20) × (1 − 0,25 × yorgunluk) m/s²; hızlanma süresi 1,2 + 1,2 × Acceleration/20 sn |
| Stamina | `Move` | enerji tüketimi × (1,3 − 0,6 × Stamina/20); sprint deposu boşalması × (1,3 − 0,6 × Stamina/20) (tam hızda 8–12 sn) |
| WorkRate | `Build` | topsuz canlılık Tempo (8.3) |
| Marking | `Behave` | adam alma menzili 8 + 10 × Marking/20 m (× satır × Mark); markaj noktasından sapma `MatchMarkSlop` × (1 − Marking/20) × (0,5 + Mark) m (Marking 8 Man-to-man'de 1,7 m, 18'de 0,3 m); sıkı markajın alıcıya pas sapması kazancı × clamp((Marking − 6)/10; 0; 1,2) (≤ 6 hiç, 11 yarım, 16 tam); adamına faulü × (0,85 + 0,3 (1 − Marking/20)) (6.15) |
| OffTheBall | `Behave` | açıya kaçma: hedef kayması en iyi yana, OffTheBall/20 > 0,6 ise koşarak (3 m'den uzaksa); markajdan sıyrılma koşusu OffTheBall/20 > 0,6 ise sprint; istek koşusu (boşluğa 8–12 m sprint, Motor §8.18) olasılığı × (0,5 + OffTheBall/20) (8 → ×0,9 · 16 → ×1,3) |
| Dribbling | `TryFeint` | çalım denemesi olasılığı (0,05 + 0,20 × Dribbling/20) × (0,6 + 0,8 Dribble talimatı) (10 → %15, 18 → %23; 8 sn'de bir, 2,6 m'de kovalayan varken) |
| Dribbling | `Decide` (taşıma) | önü kapalıyken sürüş faydasının tabanı `MatchCarryTightK` 0,45 × (0,7 + 0,6 × Dribbling/20) (10 → 0,45, 20 → 0,59): iyi çalımcı dar koridora daha çok girer |
| Dribbling, Flair | `TryRoundKeeper` | bire birde kaleciyi çalımlama denemesi olasılığı: (Dribbling + Flair) / 2 = 8 → %14, 18 → %40 (arası doğrusal) × (0,6 + 0,8 Dribble talimatı); 20 sn'de bir, kaleci önünde 2–9 m'deyken |
| Passing | `Pass` | uzun / havadan pas sapması σ = 0,8 + 1,8 × (1 − Eff/20) m (× tempo payı) |
| Tackling | `Tackles` | arkadan müdahale fırsatı × (0,35 + 0,5 × Tackling/20) |
| Aggression | `Tackles` | faul olasılığı × (0,6 + 0,4 × Aggression/20) |

**8.6 Gizli nitelikler:**

| Gizli nitelik | Etki |
|---|---|
| Consistency | maç günü rastgelesi Noise σ = 0,02 + 0,08 × (1 − Consistency/20) (8.2) |
| Dirtiness | faul × (0,8 + 0,4 × Dirtiness/20); kırmızı kart olasılığı 0,0032 × (0,5 + Dirtiness/20) × (pres faulünde 0,33); sarı 0,195 × (0,7 + 0,6 × Dirtiness/20) × (yaratma evresinde 1,3) × (ev sahibi 0,95 / deplasman 1,05) × (ikinci sarıda 0,15) × (pres faulünde 0,5); pres faulü: faul yiyen kendi yarı sahasında (ileride basan oyuncunun faulü); sarı kartı olan oyuncunun faul olasılığı ×0,75, öfkesi faulünü ve ikinci sarısını artırmaz (Maç Motoru §13.5, §19.2) |
| InjuryProneness | sakatlanacak oyuncu ağırlığı (0,5 + InjuryProneness/20) × (1 + (100 − Energy)/100); takım başına adımda ‰1,3 × 0,5/45 olasılık |
| ImportantMatches, Versatility, kişilik (Adaptability, Ambition, Controversy, Loyalty, Pressure, Professionalism, Sportsmanship, Temperament) | motorda kullanılmaz (Versatility mevki puanı üretiminde) |

**8.7 Boy** (`HeightCm`): Heading, Aerial ve GkAerial bileşiklerine boy payı clamp((boy − 181)/8, −1,5, +1,5) puan; değişiksiz kaleci kaybında kaleye geçecek saha oyuncusu seçiminde boy + Aerial.

**Ayak** (`PreferredFoot`; `WeakFoot` — zayıf ayak 1–5★). Üç yerde okunur: (1) ters ayaklı kanat içeri keser — 9 m, düz ayaklı 4 m (bölüm 2); (2) ters tarafta oynayan stoperin (DCL'de sağ ayaklı, DCR'de sol ayaklı; ortadaki DC değil) aceleci pas olasılığı × (1 + `MatchFootSideRushed` 0,25 × (5 − yıldız)) — 3★ ×1,5, 2★ ×1,75 (Motor §12); (3) ters ayakla açık oyun ortasından vurulan kafanın xG'si × (1 − `MatchFootCrossXg` 0,05 × (5 − yıldız)) — 3★ −%10, 2★ −%15 (Motor §15.2). Şut ile pasın ve ortanın sapması ayağa bakmaz. AUTO PICK ve yapay zekâ kadrosu DCL / DCR'yi ayağa göre dizer (`Lineup.FootSides`).

**8.8 Durum değişkenleri** (maçtan maça değişir): kondisyon → Energy (8.2–8.3; maç sonunda kondisyon = EnergyEnd); keskinlik (maçla +1 … +6, oynamayınca −1); moral (`MoraleModel`); form (son beş maçın puanı); mevki aşinalığı (bireysel antrenmanla değişir); taktik aşinalığı (Coord ve düğmeler, bölüm 1). Enerji 62 − 0,1 × (dakika − 60) altına inen saha oyuncusu `AutoSubs` ile değiştirilir (58. dakikadan sonra, 5 dakikada bir, giren çıkanın %85'inden iyiyse).

**8.9 Maça yansımayan nitelikler.** Press bileşiği ve GkDist bileşiği hesaplanır ama motorun hiçbir formülünde yoktur (Press yalnız yapay zekânın stil seçiminde, bölüm 9); dolayısıyla Teamwork yalnız Press üzerinden, Kicking ve Throwing yalnız GkDist üzerinden tanımlıdır ve maça etkisizdir. FM'in 47 niteliğinden sekizi motorun hiçbir formülünde yoktur: Long Throws, Technique, Leadership, Balance, Natural Fitness, Command of Area, Eccentricity, Rushing Out (Tasarım §3.4). Pres koşusunun hızı ve dayanıklılığı Pace, Acceleration, Stamina ve WorkRate'ten gelir; kaleci dağıtımının isabeti saha oyuncusuyla aynı pas formülünden gelir (BuildUp / Passing).

**8.10 Puan (rating).** Nitelikler puana olaylar üzerinden yansır: Rating = 6,7 + Points (3–10), canlı puan 6,7 + Points × (0,6 + 0,4 × ilerleme) + sonuç payı. Olay puanları: ikili mücadele / kesme kazanma +0,03, kaybetme −0,02; isabetli şut +0,02; büyük fırsat (q ≥ 0,20) kaçırma −0,15; fırsat yaratma +0,08; gol +0,50 (penaltı +0,30), asist +0,30, takım arkadaşlarına +0,04; yenilen golde kaleci −0,20, defans −0,12, orta saha −0,08, ileri −0,05; kurtarış +0,10 (büyük fırsatta +0,20); faul −0,02, sarı −0,10, kırmızı −0,60. Sonuç payı (sahadaki süreyle orantılı): galibiyet +0,15 (fark başına +0,03, en çok +0,24), mağlubiyet −0,15 (fark başına −0,05, en çok −0,30), gol yememiş kaleci ve defans +0,20, olay dengesi −0,12; 30 dakikadan az oynayanın puanı ×0,6. İyi bitirici daha çok gol, iyi savunmacı daha çok kazanılan mücadele ve kesme üretir; puan buradan gelir, nitelikten doğrudan değil.

## 9. Yapay zekâ menajeri — maç günü hazırlığı

Yapay zekâ kulüplerinin maç yönetimi iki parçadır: maç günü hazırlığı (`Sim.AiTactics.Prepare`, maç girdisi hazırlanırken — `GameSession.MatchInputs` — her maç için yeniden; deterministik, tekrar çağrıda aynı sonuç) ve maç içi yönetim (`MatchSim.AiManage`, `AutoSubs`, `InjuryCheck`; Maç Motoru §18.7). Otomatik oynatma kipinde (ana tasarım belgesi, deneme düğmeleri) insan kulüpleri de böyle yönetilir.

**Menajer karakteri** (`AiTactics.ProfileOf`): her yapay zekâ kulübüne sabit bir karakter — dünya seed'i ve kulüp kimliğinden türer, kayda girmez — %30 **temkinli**, %40 **dengeli**, %30 **cesur**. Karakter kararların eşiklerini kaydırır: mentalitede cesur +2 / temkinli −2 fark payı; serbest talimatlarda cesur pres, savunma hattı, tempo ve müdahaleyi yukarı, temkinli aşağı çeker (kademe eğilimi ±0,3; aşağıda); rotasyonda cesur 3 puan daha az, temkinli 3 puan daha çok dinlendirir; maç içinde cesur hamleleri 5 dakika erken, temkinli 5 dakika geç yapar; berabere maçta son 10 dakikada yalnız cesur menajer hücuma geçer; Berate bağırışını yalnız cesur kullanır; öndeyken zaman geçirmeyi temkinli daha sert (+2) uygular.

**Stil aşinalığı** (`Club.AiStyleFam`, `AiTactics.InitStyleFamiliarity` / `WeeklyStyleTraining`; karar: yapay zekâ her taktiğe tam aşina değildir). Her yapay zekâ kulübü beş stilin her biri için ayrı bir aşinalık değeri tutar (0–100; kayda girer). **Kurulum** dünya kurulurken kurayla yapılır (dünya seed'i ve kulüp kimliğinden — aynı dünyada hep aynı değerler): kulübün kendi stili (o günkü sezon stili, `BaseStyle`) `AiStyleFamMain` bandından (80–100), öteki dört stil `AiStyleFamOther` bandından (50–80) çekilir; insan kulübü ve kadrosu 11'den az kulüp kurulmaz. **Haftalık çalışma** (her pazartesi, gün ilerlerken; lig kulüplerinde — Premier League ve Championship; kupa ve Avrupa rakibi öteki kulüpler kurulum değerlerinde kalır): kulüp bir stil geliştirir — kendi stili 100'ün altındaysa %`AiStyleFamTrainOwnPct` (50) olasılıkla onu, değilse öteki stillerden rastgele birini; çalışılan stil + `AiStyleFamWeeklyGain` (4) × geçen haftanın Tactical seans sayısı / `AiStyleFamGainSessions` (2) alır — kazanç kulübün antrenman programındaki Tactical seanslarıyla orantılıdır (Tasarım §11.8, `Sim.AiTraining`: kulübe göre haftada 1–3 seans; 2 seans tam kazanç, 1 seans yarısı, 3 seans bir buçuk katı, seanssız hafta kazanç yok; sayım `GameSession.AiTacticalSessions` — biten 7 günün programından) (kendi stili en çok 100, öteki stil en çok bandın üstü), çalışılmayan öteki stiller − `AiStyleFamWeeklyDecay` (1) kaybeder (bandın altına inmez), kendi stili erimez (her hafta oynanıyor). Sezon stili değişen kulüp yeni stilini bulunduğu değerden yukarı çalışır, eski stili haftada bir erir. Kura dünya seed'i, kulüp ve günden: her makinede aynı. **Maçta** oynanan stilin değeri taktiğin aşinalığıdır (`Prepare` sonunda; kendi stilinde 80–100 → Coord 0,992–1,000, bağlam gereği Counter Attack ya da Park the Bus'a dönen kulüp o stildeki 50–80 değeriyle oynar); maç içinde stil değişince geçilen stilin değeri geçerlidir (3.6). Değerler motora stil başına dizi olarak verilir (`MatchTeamInput.StyleFamiliarity`). Stil aşinalığı kurulmamış kulüp (önceki sürümün kaydı) her stilde 100 sayılır; kurulum kayıt açılırken yapılmaz, konsol aracıyla kayda işlenir (`kayit-yama`, ana tasarım belgesi §10.4).

**Maç günü hazırlığı.** *Bağlam* (`AiTactics.Context`): ev / deplasman, yarışma ve kupa turu, lig haftası, tarih. Rakibin taktiğinden hiçbir şey taşımaz — **bilgi kuralı** (karar): yapay zekâ rakibin stilini, mentalitesini ve talimatlarını bilmez, rakip insan da olsa yapay zekâ da olsa; herkes rakibinde ne görüyorsa onu bilir (kulüp sayfası yalnız son maçın dizilişini gösterir). *Rotasyon*: önceki maç 3 gün içindeyse kondisyonu 78'in altındakiler, maç önemsizse (FA Cup'ın ilk iki turu, Carabao Cup'ın ilk dört turu ya da Best11 farkı +10 ve üstü zayıf rakip) 85'in altındakiler ilk 11'e girmez (`Lineup.AutoPick(minCondition)`; dinlenenler yedekte; kalan havuz 14 oyuncu / 2 kaleciden azsa eşik uygulanmaz) — karakter payıyla. *Menajer hatası*: yapay zekâ kadroyu en iyi kadro olarak değil, **menajerin gördüğü** en iyi kadro olarak kurar — her maçta yeniden çekilen bir **isabet** (%80–95 arası düzgün dağılım; seed + maç günü + kulüp + rakipten deterministik: canlı ekran ve gün sonu tekrarı aynı kadroyu görür, `AiTactics.Judgement`) her oyuncunun her yerdeki OVR'ına σ = (1 − isabet) × 20 (1–4 OVR) Gauss sapması ekler (`Lineup.AutoPick(noiseSeed, noiseSigma)`; aynı maçta her dizilişte aynı algı), çözücü bu algılanan değerlerle çalışır: benzer oyuncular arasında seçim maçtan maça değişir, kadro çeşitlenir; kayıp küçüktür (σ 4'te — en kötü isabet — 12 denemede 12 farklı 11, ortalama −1,4★, en çok −2,5★; sezon ölçüsünde gol ortalaması değişmedi: 3,08 / 3,17 → 3,21 / 3,06). İnsan menajerin AUTO PICK'inde sapma yoktur. *Diziliş*: hazır dizilişlerin her biri için (dinlenme eşiği ve algı sapmasıyla) Quick Pick, ilk 11'in yerdeki **gerçek** OVR toplamı en yüksek olan (0,5'ten küçük fark eskisini değiştirmez; sapma kadroyu değiştirdiğinden diziliş seçimi de biraz çeşitlenir). *Stil*: ilk 11'in (kaleci hariç) bileşik ortalamaları (kurma, pres, hız, orta, hava, yaratıcılık) **lige göre** z-puanına çevrilir — ligin kulüplerinin Quick Pick ilk 11'lerinin ortalaması ve standart sapmasıyla; bu ölçü **dünyada saklanır** (`World.AiLeagueMean` / `AiLeagueSd`, `AiTactics.RefreshLeagueReference`): gün ilerleyişinde her pazartesi (ve hiç yokken) o günkü kadrolardan yenilenir, kayda ve ağ anlık görüntüsüne girer (kayıt v103), durum özetine girer — her bilgisayarda aynıdır, programın ne zaman açıldığına bağlı değildir (karar: çevrimiçi oyunda oyunu sonradan açan menajerin bilgisayarı yapay zekâ takımlarını başka stille oynatmasın) — ve stil puanı seçilir: Gegenpress z(pres) + ½ z(hız) · Control Possession z(kurma) + ½ z(yaratıcılık) · Wing Play z(orta) + ½ z(hız) · Counter Attack z(hız) + ½ z(hava) − ½ z(kurma); kademe payı Top → Gegenpress ve Control Possession +0,3, Mid → Wing Play ve Counter Attack +0,2, Low → Counter Attack +0,5, Wing Play +0,2, Gegenpress −0,5 (zayıf takım yüksek basmaz). Puanlar olasılığa çevrilir — softmax(puan / 0,6) (`AiStyleTemperature`): 1 puan önde olan stil ~%75, 0,5 puan ~%60 — ve kulübün **sezonluk stil zarı** (seed + kulüp + sezon numarasından sabit; sezon içinde değişmez, her sezon yeniden çekilir; deterministik, ağda her uçta aynı) stili seçer — puanlar kulübün olağan ilk 11'inden (Quick Pick) hesaplanır, o maçın rotasyonlu kadrosundan değil (yoksa stil haftadan haftaya kayıyordu): en uygun stil en olası olandır, kesin değil — aynı kadroyla iki menajer iki ayrı stil oynayabilir, profili net kadro (Brighton: Counter Attack %81) hep aynı oynar, kararsız kadro (Newcastle: Gegenpress %37 · Control Possession %39 · Wing Play %19) sezondan sezona değişir. Ham toplamla (pres + ½ hız, 1,5 × kurma…) her kulüp Gegenpress çıkıyordu: bütün sezon Gegenpress aynasıyla oynanıyor, takım başına 33 şut ve maç başına 3,7 gol atılıyordu. Ölçü (16 kulüp × 6 sezon): Gegenpress 25 · Control Possession 28 · Wing Play 16 · Counter Attack 27; en olası stilin ortalama payı %58. *Mentalite*: g = Best11 farkı + ev (+1) / deplasman (−1) + karakter (cesur +2 / temkinli −2) + puan tablosu payı (lig maçında, iki kulüp de 5+ maç oynamışsa: (rakibin sırası − kendi sırası) × 3 / (kulüp − 1) — dipteki takım liderin evine giderken −3, lider dipteki takıma karşı +3; `AiTactics.TableTerm`, sıra oynanmış lig maçlarından) → g ≥ 14 Very Attacking · ≥ 5 Attacking · > −5 Balanced · > −12 Defensive · altı Very Defensive. *Bağlama göre stil*: sezonluk stil çoğu maçta oynanır; g ≤ −10 ise Park the Bus (en çok Defensive), g ≤ −7 ise kendi stili ne olursa olsun Counter Attack (zayıf Gegenpress takımı liderin evinde kontra oynar). Ölçü (sezon aracı, puan tablosu payı olmadan): takım-maçların %68'i kendi stili, %31 kontraya dönüş, %1 otobüs. *Maç talimatları* (`AiTactics.SeasonInstructions`; karar: paket sabit değildir — stilin **çekirdeği** her kulüpte aynıdır, kalan talimatlar **serbesttir** ve kulüp kendi seçer; aynı stili oynayan iki kulüp farklı oynar). Çekirdek (stili o stil yapan iki talimat): Gegenpress → pressing +1, after losing the ball Counter-press; Control Possession → passing directness −1, pass reception Pass to feet; Wing Play → attacking width +1, attacking focus Both wings; Counter Attack → transition Counter-attack, directness +1; Park the Bus → defensive line −2, pressing −2. Serbest talimatın kademesi bir puanın en yakın tam sayısıdır (talimatın aralığına kırpılır): puan = stilin **alışılmış** kademesi × `AiInstrStyleLean` (0,6) + **karakter payı** (pres, savunma hattı, tempo, müdahale: cesur +`AiInstrProfileLean` 0,3 / temkinli −0,3) + **kadro uyumu** × `AiInstrFit` (0,35) + **sezon zarı** × `AiInstrSpread` (0,35). Alışılmış kademeler: Gegenpress → tempo +1; Control Possession → tempo −1, patience Work ball into box, shots from distance Discourage; Wing Play → yok; Counter Attack → defensive line −1, pass reception Pass into space, pressing −1, tempo +1; Park the Bus → directness +1, transition Counter-attack, width −1, marking +1. Kadro uyumu kadronun **göreli** profilidir: olağan ilk 11'in altı bileşiğinin lig ölçüsüne göre z-puanı eksi kendi ortalaması (takımın genel gücü değil, hangi yanının öne çıktığı; ±`AiInstrZCap` 2'ye kırpılır) — orta iyi → geniş; hız iyi → yüksek tempo, yüksek hat, kontra, boşluğa pas (yarı ağırlık), çalım (yarı); pres iyi → pres, karşı pres, sert müdahale; hava iyi ve kurma zayıf → direkt; kurma iyi → kısa pas, şekli koruma, ayağa pas; yaratıcılık iyi → topu ceza sahasına işleme ve çalım, orta / hava iyi → erken orta; hücum odağı kategoriktir (orta − yaratıcılık yüksekse Both wings, düşükse Through the middle; tek kanat seçilmez); markaj ve uzaktan şut kadroya bakmaz (alışılmış kademe + zar). Sezon zarı seed + kulüp + sezon + talimattan çekilir (≈ standart normal): sezon boyunca sabittir, her sezon yenilenir; kadro değişirse uyum payı da değişir — kadroya uyan ayar en olası olandır, kesin değil. **Zaman geçirme maç öncesi seçilmez** (yalnız maç içinde, öndeyken — Maç Motoru §18.7). *Bağlam*: maçın g puanı (mentalitenin ölçüsü) ≥ +`AiInstrContextGap` (5) ise çekirdek olmayan pres, savunma hattı ve tempo bir kademe yukarı, ≤ −5 ise bir kademe aşağı — zayıf rakibe ve evde daha cesur, güçlü rakibe ve deplasmanda daha temkinli. Rakibin stiline göre düzeltme yoktur (bilgi kuralı). Ölçü (maç oynatmadan; kayıttaki ligin 15 yapay zekâ kulübü, bütün sıralı eşleşmelerde 420 hazırlık): aynı stili oynayan kulüplerin talimat dizileri birbirinden farklı (8 kulüplük stilde 8 ayrı dizi); kulüp başına nötr dışı serbest talimat ortalama 3,6 (1–7), çekirdekle birlikte maçta 5,9 (3–11); serbest talimatların %28'i nötr dışı; alışılmış kademeyi seçen %59; hazırlıkların %14'ünde bağlamla bir kademe yukarı, %20'sinde aşağı. Taktik aşinalığı hep 100 (en son yazılır). Lig durumu (puan tablosu, kalan maç), kupa / lig önceliği, form ve moral henüz hesaba girmez.

**Maç içi** (`AiManage`, top ölüyken 45 saniyede bir): skora ve süreye göre mentalite ve talimat paketleri, stil (eksik kalınca geriye yaslanan stil kurası dâhil), diziliş hamleleri, değişiklik, bağırış — hepsi Maç Motoru §18.7'de. Stil değişince takım kulübün o stildeki aşinalığıyla oynar ve talimat tabanı kulübün o stildeki talimatları olur (çekirdek + kulübün serbest talimatları; `MatchTeamInput.StyleInstr`).

**Ölçü.** Konsol hızlı deneme ve maç içi davranış: Maç Motoru §18.7. Sezon simülasyonu: yapay zekâ menajer oyunu açınca maç başına gol 2,6'dan 3,1–3,3'e çıktı; ev / deplasman payı ±1, karakter payı ±2 ve Gegenpress'te hat talimatı kaldırılınca, xG tabanı 0,86 ile 2,75–3,14 (Premier Lig gerçeği 2,9–3,3), 100 gol atan takım yok, hat-trick 9–11 / 240 maç; takım-maç başına şut 23,5 (yüksek, Maç Motoru §24). Yönetim modülü (transfer, kadro yenileme, sözleşme) ayrıdır.
