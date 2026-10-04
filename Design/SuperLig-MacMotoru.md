# SuperLig Maç Motoru — Ne Yapıyor, Nasıl Çalışıyor

Bu belge maç motorunun (`MatchSim`) bugünkü halini madde madde anlatır: dosyalar, adım döngüsü, oyuncu davranışları, karar mekanizması, çözümler, duran toplar, taktik düğmeleri, çıktılar, kalibrasyon durumu ve bilinen zayıflıklar. Rakamlar koddaki değerlerdir.

## 1. Dosyalar

- **`SuperLig.Core/Sim/Match/MatchSim.cs`** — motorun tamamı (~1.300 satır). Aynı dosya Unity'ye de kopyalanır: `Unity/SuperLig/Assets/SuperLig/Scripts/Core/Sim/Match/MatchSim.cs`. İki kopya her zaman birebir aynıdır.
- `SuperLig.Core/Sim/Match/MatchModel.cs` — veri tipleri: `MatchReport` (sonuç, olaylar, zincirler, istatistikler, oyuncu kayıtları), `MatchEvent`, `MatchChain`, `TeamStats`, `PlayerMatch`, `SimFrame` (bir adımın oyuncu ve top yerleri), `MatchTeamInput` (kulüp, kadro, taktik, ev sahibi, doluluk).
- `SuperLig.Core/Sim/Match/MatchRatings.cs` — oyuncu niteliklerinden 16 bileşik puan (`Compute`), taktik düğmeleri (`DialsOf`), lojistik/enerji/aşinalık/moral çarpanları.
- `SuperLig.Core/Sim/Match/MatchEngine.cs` — eski zincir motoru; artık kullanılmıyor, kaldırılacak.
- `SuperLig.Core/Commands/GameSession.cs` — gün sonunda maçları `MatchSim` ile oynatır ve işler (`PlayMatchesOfDay`).
- `SuperLig.Console/MatchCalibration.cs` — kalibrasyon aracı (`mac-kalibrasyon`); `Program.cs` içindeki maç günü testi aynı seed ve komutlarla canlı maç ile gün sonu sonucunun aynı çıktığını doğrular.
- Unity tarafı: `Scripts/Game/Pages/MatchPage.cs` (ekran, haylayt akışı, hız, komutlar), `MatchScene.cs` (motor karelerini gösterim saatine göre ara değerleyen katman; ikinci yarıda görüntüyü aynalar), `MatchAudio.cs` (sesler). Görüntü katmanı hiçbir karar vermez; sahada görünen hareket motorun ürettiği harekettir.

## 2. Temel model

1. Saha 105 × 68 m, genel koordinatlar: ev sahibi +x yönüne hücum eder. Her takım kendi bakışıyla hesap yapar (`Gx/Gy` dönüşümü: deplasman için x → 105 − x, y → 68 − y); böylece bütün davranış kuralları "kendi kalem solda, rakip kale sağda" diye yazılmıştır.
2. Adım 0,5 sn (`Dt`). Yarılar 45 + 1–3 dk ve 45 + 2–6 dk; maç ≈ 11.000 adım, maç başına ~160 ms.
3. Tamamen deterministik: seed = dünya seed'i × 1.000.003 + maç tuzu (`World.MatchSalt`, her yüklemede yenilenir) × 48.271 + tarih × 7.919 + kulüpler + yarışma + tur. Aynı seed ve aynı maç içi komutlar → aynı maç (canlı ekran ile gün sonu sonucu birebir aynı; konsol testi doğrular).
4. Top dört durumda olur: **oyuncuda** (`Held`), **uçuşta** (`Flight`: pas, orta, şut, uzaklaştırma, aşırtma), **boşta** (`Loose`: sönümlenerek yuvarlanır), **ölü** (`Dead`: duran top bekleniyor ya da gol sevinci).
5. `KeepFrames` açıkken her adımın oyuncu ve top yerleri saklanır (`SimFrame`); yalnızca izlenen maçta açılır. Canlı ekran motorun 25 sn önünde koştuğu kareleri oynatır.

## 3. Oyuncu ve takım verileri

1. Her oyuncunun 16 bileşik puanı vardır (1–20): kurma, taşıma, yaratma, orta, bitiricilik, uzaktan şut, kafa, savunma, pres, hava topu, hız, kaleci kurtarış / hava / dağıtım, serbest vuruş, penaltı.
2. Anlık etkin değer (`Eff`) = bileşik × yer aşinalığı × enerji (1 − 0,30 × (1 − enerji/100)) × keskinlik (0,97–1,03) × moral (0,95–1,02) × tutarlılık gürültüsü (σ %1–7) × takım günü formu (σ %4) × ev sahibi (+%2,5 × doluluk) × taktik aşinalığı.
3. Hareket verileri: azami hız kaleci 6,0 m/s, saha oyuncusu 5,4 + 2,8 × hız/20 (5,4–8,2); tepki süresi 0,5–1,5 sn (savunma niteliği yüksek olan çabuk); savunma hattı payı σ 1,3 m; kişisel sapma ±1 m (her 3 sn'de bir yenilenir); enerji başlangıçta kondisyon.
4. Her oyuncunun diziliş ev yeri vardır (takım bakışı): kaleci x 5, defans 17, DM 27, orta 36, hücum ortası 44, forvet 52; kanatlar y 9/59, ortadakiler eşit aralık (ikili 23/45, üçlü ve fazlası 16–52 arasında).
5. Takım düğmeleri (`DialsOf`, 0–1): tempo, direktlik, genişlik, pres, risk, ileri. Stil değerleri: Gegenpress ,65/,45/,50/,80/,55/,60 · Control Possession ,40/,25/,45/,55/,40/,55 · Wing Play ,55/,50/,80/,50/,50/,60 · Counter Attack ,50/,70/,55/,30/,55/,45 · Park the Bus ,40/,60/,40/,20/,30/,30. Mentalite kademesi başına tempo ±,05, risk ±,10, ileri ±,10, pres ±,05, direktlik ±,03. Aşinalık düğmeleri 0,5'e çeker (aşinalık 0'da farklar yarıya iner). Stil değişince o maç için aşinalık yarıya iner.

## 4. Adım döngüsü (her 0,5 sn, bu sırayla)

1. Sırası gelen maç içi komutlar uygulanır (değişiklik, taktik).
2. Zaman ilerler; devre arası ve maç sonu kontrol edilir (uçuştaki şut tamamlanmadan yarı bitmez; devre arasında +5 enerji).
3. **Top güncellenir** (`UpdateBall`): oyuncudaysa oyuncunun 1,4 m önünde taşınır; uçuştaysa `FlightTick` (kesme, varış, hava düellosu, kontrol); boştaysa yuvarlanır, 1,5 m'ye gelen alır; ölüyse başlama vuruşu bekler, duran top yolunu izler ya da duran topu uygular.
4. **Davranış** (`Behave`): 22 oyuncunun her biri için hedef nokta ve koşu/yürüme seçilir (§6–8).
5. **Hareket** (`Move`): hedefe doğru hızla ilerleme, yorgunluk, ayrışma (§9).
6. **Karar** (`Decide`): top oyuncudaysa ve karar zamanı geldiyse pas / taşıma / şut / orta / ara pas / uzaklaştırma / bekleme (§10).
7. **Müdahale** (`Tackles`) (§12).
8. Sahiplik ve zincir muhasebesi, sakatlık kontrolü, otomatik değişiklikler, kare kaydı.

## 5. Topun durumları ve geçişleri

1. **Oyuncuda → uçuşta:** pas, ara pas, orta, uzaklaştırma, şut.
2. **Uçuşta → oyuncuda:** alıcı 3 m içindeyse kontrol başarılı; havadan topta hava düellosunu kazanan alır; kesen rakip alır.
3. **Uçuşta → boşta:** kontrol başarısız, kimse yoksa, kesmede %45, hava düellosunu kaybedende %35 (ikinci top).
4. **Boşta → oyuncuda:** 1,5 m'ye gelen alır; iki rakip neredeyse aynı uzaklıktaysa yazı-tura (adım kabalığı bir takımı kayırmasın); 5 sn kimse gelmezse en yakın alır.
5. **Her durum → ölü:** top çizgi dışına çıkınca (taç 3 sn, kale vuruşu 4 sn, korner 6 sn), faulde (serbest vuruş 4 sn, penaltı 4 sn), golde (sevinç 6–9 sn, sonra başlama vuruşu).
6. Ölü topta top ışınlanmaz: korner ve kale vuruşunda top sahadaysa önce direğin yanından çizgi dışına çıkar (0,6 sn), sonra vuruş noktasına taşınır; taçta, serbest vuruşta ve başlama vuruşunda doğrudan noktaya gider.

## 6. Takım şekli (herkesin varsayılan yeri)

1. Hedef = ev yeri + kayma. **Hücumda** blok (top x − 36) × (0,60 + 0,30 × ileri) kadar öne kayar; **savunmada** (top x − 36) × 0,55 − (7 − 6 × pres) (az pres yapan daha derin). Enine kayma top yönüne %30.
2. Genişlik çarpanı hücumda 0,90 + 0,40 × genişlik, savunmada 0,60 + 0,25 × pres (az pres yapan dar).
3. **Savunma hattı** (DM ve defans) topun (18 − 8 × pres) m gerisinden öteye çıkmaz (10–18 m), orta çizgiyi geçmez, kendi kale çizgisine 8 m'den çok yaklaşmaz; oyuncu başına ±1,3 m kişisel pay (dörtlü tek vücut gibi kıpırdamasın).
4. Savunmada orta saha hattın en çok 9 + 7 × pres m önünde, forvetler 16 + 12 × pres m önünde durur (Park the Bus 25 m'lik blok, Gegenpress forvetleri önde tutar).
5. Şekil hedefleri kişiseldir: ±1 m sapma, tepki süresi (0,5–1,5 sn) ile hedefe kayarlar; topu tutan, alıcı, presçi, boşta topa koşan ve vuruşu yapan anında tepki verir.
6. Başlama vuruşunda herkes kendi yarı sahasında (ev yeri × 0,92), vuruşu yapan en ileri oyuncu ortada.

## 7. Topsuz davranışlar — takım topa sahipken

1. **Boş alan arama (destek):** topu tutana en yakın üç oyuncu 15 m halkasında beş adayı (önde ±70°) ve şekil yerini tartar: pas hattı açıklığı × (4 m içinde rakip yoksa 1 / varsa 0,45) × (6 m içinde takım arkadaşı ya da 9 m içinde başka destekçinin hedefi varsa 0,3) × ilerilik; şekil yeri ×1,15 ile önceliklidir. Üç destekçi üç ayrı noktaya gider.
2. **Hat açma:** destekçi olmayan, topu tutana 30 m içindeki takım arkadaşı: pas hattının 2 m içinde rakip varsa rakipten uzak tarafa 5 m kaçar (pas almak için boşluğa çıkar).
3. **Dağılım:** hedefi bir takım arkadaşının yakınına düşen herkes ondan uzağa kayar (topsuz oyuncuda 6 m, presçi ve koşanlarda 3 m; topu tutan, alıcı ve boşta topa koşan hariç).
4. **Genişlik:** kanat oyuncuları top orta/son üçlükteyken çizgiye yakın durur: kenardan 14 − 10 × genişlik m (4–14 m).
5. **Bindirme:** aynı kanattaki kanat oyuncusu topla içeri girmişse bek dışından koşar (topun 10 m önüne, çizgiye).
6. **Artçı savunma:** iki stoper ve — ileri < 0,7 ise — orta DM hücumda da 38 + 12 × ileri m + top ilerleyişinin %30'undan öteye geçmez (kontraya karşı).
7. **Boşa koşu:** topu tutan 25–85 m arasında ve 3 m içinde baskısızken ileri oyuncular (ileri ≥ 0,65 ise hücum ortası da) rakibin ofsayt çizgisine yapışır; ara pas gelince hattın arkasına koşarlar.
8. **Ceza sahasına giriş:** top kanatta son üçlükteyken forvet yakın direk (96 m), hücum ortası penaltı noktası (88 m), uzak kanat uzak direk (94 m); aynı sıradaki ikinci forvet/hücum ortası sütununa göre 5–6 m yana, 2–3 m geriye (aynı noktaya gitmezler); ileri < 0,5 ise yalnızca forvet ve hücum ortası.
9. **Alıcı:** pas oynanınca varış noktasına koşar (anında tepki).
10. **Ofsayt koruması:** ileri oyuncular pas gelmeden rakibin ofsayt çizgisinin 0,5 m önüne geçmez.
11. **Topu tutan:** kararla verilen taşıma hedefine gider; varınca hemen yeni karar. Topu yeni alan durmaz, geldiği yönde 1 m daha sürer (duruyorsa 0,8 m ileri).

## 8. Topsuz davranışlar — takım savunmadayken

1. **Pres:** topa en yakın iki saha oyuncusu — tetik mesafesi 14 + 14 × pres m, top kaybedildikten sonraki 4 sn'de 6 × pres m daha — topa koşar. Birincisi topu tutanın 0,6 sn sonraki yerinin 2 m kale tarafında durur (üstüne binmez); havadan pasta varış noktasına koşar (hava topunu karşılar). İkincisi yalnızca pres ≥ 0,4 ise 6 m geride, 3,5 m yanda örter.
2. **Pres kırılması:** 4 m'den uzun ileri pas tamamlanınca pas verenin 3,5 m içindeki ve varış noktasının gerisinde kalan rakipler 1,2 sn geçilmiş sayılır (yarı hız, müdahale ve kesme yok).
3. **Adam alma:** top kendi üçlüğümüzdeyken (36 m içinde) defans ve orta saha — pres < 0,4 ise ikinci forvet de — kaleye 32 m içindeki rakip hücumcuları 10–12 m içinde tutar: 2,2 m kale tarafında, 0,8 m top tarafında (pas hattını kapatır, üstüne yapışmaz). Her hücumcuyu bir kişi alır.
4. **Bölge:** kalanlar şekille kayar (§6).
5. **Boşta top:** her takımın topa en yakını (20 m içinde) koşar.
6. **Kaleci:** top–kale doğrultusunda çizgisinde (top uzaktayken 4 m'ye kadar öne); kendi 20 m'si içine gelen ara pas ya da boşta topa — kendi takımında topa en yakınsa ya da 12 m içindeyse — çıkar. Dağıtımda 25 m içinde boş takım arkadaşı (6 m'de rakip yok) varsa kısa, yoksa orta üçlükteki en iyi kafacıya uzun (direktlik uzunu sever).
7. **Korner ve son üçlük serbest vuruşunda:** hücumun ileri oyuncuları ceza sahasına, savunmanın gerideki oyuncuları önlerine dizilir.

## 9. Hareket

1. Hız = azami hız × (0,75 + 0,25 × enerji/100) × (koşuyorsa 1,0 / yürüyorsa 0,62) × (topla 0,78) × (geçilmişse 0,45). Koşu: davranış koşu istemişse, hedef 14 m'den uzaksa, topu tutan 5 m'den uzaksa.
2. Yorgunluk: koşulan metreden (yürüyüş 0,003 · koşu 0,0075 enerji/m, Stamina ×0,7–1,3; kaleci ×0,4) + 0,0024/sn; devre arası +5. Maç sonunda enerji tipik 35–45.
3. Ayrışma: rakipler 1,6 m'den, takım arkadaşları 2,5 m'den yakınsa itilir (topu tutan ve alıcı yerinde kalır; gol sevincinde itilme yok).
4. Gol sevinci 6–9 sn, beş çeşit (seed'den): köşe bayrağı, tribün önü, kale önü, sahanın ortasında diz kayma, yedek kulübesi; golü atan oraya koşar, takım çevresinde 3–5 m halka olur.

## 10. Karar fonksiyonu (topu tutan)

1. **Zamanlama:** topu alınca 1,1–2,3 sn (kazanılan topta 0,8–1,7) × (1,15 − 0,30 × tempo); taşıma bunun iki katı (hedefe varınca hemen); bekleme 0,7 sn (topla 3 m sürüklenir). 2,5 m içinde rakip varsa 0,8 sn erken karar.
2. **Seçenekler ve faydaları** (hepsi aynı ölçekte; softmax sıcaklık 0,12 ile seed'den seçilir):
   - **Pas** (her takım arkadaşı 6–55 m): fayda = hat açıklığı × alıcı baskısı × ilerleme × uzaklık × alıcı niteliği. Hat açıklığı: pas doğrusuna 1,5 m içinde rakip varsa 0,03 (kapalı), yoksa (uzaklık − 1,5)/3,5 (5 m'de tam açık; havadan pasta yalnızca varış bölgesi /4,5). Alıcının 5 m içinde rakip varsa ×(0,30 + 0,25 × risk), ceza sahasında 2 m içinde markajlıysa ayrıca ×0,8. İlerleme 0,52 + (0,34 + 0,22 × direktlik) × (kazanç/30 m) + son üçlüğe ileri pas ise 0,15. 10 m altı ×(0,6 + 0,04 × m); 35 m üstü ×(0,28 + 0,27 × direktlik); 40 − 12 × direktlik m üstü havadan oynanır ve ×(0,25 + 0,25 × direktlik). Kaleciye yalnızca kendi 35 m'si içinde baskı altında, ×0,5. Geçişte (top kazanıldıktan sonraki 5 sn) ileri paslar × (1,15 + 0,4 × (1 − pres)).
   - **Taşıma:** önünde 6 m ve ±27° konide rakip yoksa 0,62 × taşıma niteliği; kendi 35 m'sinde ×(0,8 + 0,4 × risk); son 20 m'de yarı; geçişte primli. Hedef 10 m ileri, en yakın rakipten uzağa.
   - **Şut** (son 39 m'de): 3,4 × xG (22 m'den uzaksa ×(0,5 + risk)) + kale önünde 0,04 + 24 m içinde baskısızsa 0,06 + daha iyi seçenek yoksa 0,05.
   - **Orta** (kanattan son üçlükte, ceza sahasında takım arkadaşı varsa): (0,12 + 0,05 × sayı + orta niteliği) × (0,6 + 0,8 × genişlik).
   - **Ara pas** (hatta yapışmış ileri oyuncuya, 30 m'den ileride, topun 3 m önünde, 42 m içinde): hattın 14 m arkasındaki koşu noktasına yerden; hat açıklığı 0,45 − 0,25 × risk'in altındaysa yerden oynanmaz, ama hattın arkasında alan varsa **aşırtma** olur (havadan, kesilemez, alıcı koşarak alır). Fayda = açıklık × alıcının hızı × (0,48 + 0,27 × ilerleme) × yaratıcılık × (0,7 + 0,6 × risk) × geçiş primi.
   - **Uzaklaştırma** (kendi 30 m'sinde baskı altında): en ileri oyuncuya havadan, 0,30 + 0,45 × direktlik.
   - **Bekleme:** 0,20 (baskı altında 0,06).
3. Pas hedefi alıcının önüne atılır (uçuş süresinin %60'ı kadar); kurma niteliğine göre sapma σ 0,5–0,8 m (düşük tempoda daha isabetli). Yerden 12–22 m/s × (0,92 + 0,16 × tempo), havadan 17 m/s ve 4,5 m yükseklik, aşırtma 15 m/s ve 3 m.
4. Ofsayt: pas ve ara pas anında alıcı rakip yarı sahasında, topun önünde ve sondan ikinci rakibin önündeyse ofsayt, rakibe serbest vuruş.

## 11. Pas çözümü (top uçuşta)

1. **Kesme:** yerden pas rakibin içinden geçmez. Topun o adımda geçtiği çizgiye 1,3 m içinde olan rakip 0,70 × lojistik(0,13 × (savunma − 10)) olasılıkla (ortalama savunmacı ~%35, iyi ~%50), 2,2 m'ye kadar uzanan 0,20 × aynı olasılıkla keser; her rakip pas başına bir kez dener; kesen %55 topu alır, yoksa top boşta. Top 1,6 m'den yüksekteyse (havadan pasın ortası) ve aşırtmada kesilemez. Pas verenin 2,5 m içindeki rakip yolun ilk %30'unda kesemez (o müdahale eder); alıcının 3 m içindeki rakip kesmez (kontrol düellosuna girer).
2. **Kontrol:** varışta alıcı 3 m içindeyse 0,995 × (1,5 m'de rakip varsa 0,65 · 3 m'de 0,85) × taşıma niteliği (0,95–1,0), ceza sahasında baskı altında ayrıca ×0,85. Başarısızsa 1,8 m'deki rakip alır, yoksa top boşta.
3. **Hava düellosu:** havadan topta 3,2 m'deki alıcı ile 2,6 m'deki rakip arasında; P(alıcı) = lojistik(0,13 × fark − 0,4) (ortada −0,7; savunan avantajlı). Kazanan alıcı ortada kaleye 21 m'den yakınsa %70 kafa vurur, %30 indirir; kaybeden %65 uzaklaştırır, %35 ikinci top. Alıcısız düşen ortayı 2,6 m'deki savunmacı uzaklaştırır.
4. **Uzaklaştırma:** 18–30 m ileri havadan; kaleye 12 m'den yakınsa %18 korner.

## 12. Müdahale ve faul

1. Topa en yakın iki savunmacı 2 m içindeyken her adımda %28 olasılıkla (kendi ceza sahasında %14) müdahale eder, aynı oyuncu 5 sn arayla.
2. P(savunan kazanır) = lojistik(logit(0,45) + 0,13 × (savunma − taşıma)). Kazanan %60 topu alır, yoksa top boşta; topu kaptıran 1,5 sn dönemez ve 3 sn geri müdahale edemez (pinpon olmaz). Kaybeden savunmacı 1,5 sn geçilmiş sayılır; topu tutan 0,3 sn içinde yeni karar verir.
3. Faul müdahale başına %30 × 0,36 × agresiflik (0,6–1,0) × Dirtiness (0,8–1,2) ≈ %10 (ceza sahasında %4). Sarı %11 (son üçlükte ×1,3, sarısı olan ×0,4, ev sahibi ×0,95), doğrudan kırmızı %0,5 × kirlilik. Ceza sahasında penaltı, yoksa serbest vuruş.

## 13. Şut

1. xG = 1,15 × e^(−0,105 × uzaklık) × (0,35 + 0,65 × min(1, kale açısı/35°)); kafa ×0,5; 22 m üstü ×0,7, 30 m üstü ×0,5; 1,5 m içinde rakip ×0,55, 3 m ×0,8; 3,5 m içinde iki ve daha çok rakip ×0,7; şut konisinde duran her rakip için ÷(1 + 0,35 × sayı); en çok 0,6. Penaltı 0,76, serbest vuruş 0,06 sabit.
2. Gol olasılığı q = lojistik(logit(xG) + 0,13 × (bitirici − 12) − 0,12 × (kaleci − 12) − 0,05 × baskı) (0,005–0,95). Takım xG'si q'ların toplamıdır.
3. Gol değilse: isabet 0,28 + 0,015 × (bitirici − 10) → kurtarış (kaleci %60 tutar, kalanın %45'i korner, gerisi sekip boşta); 2,5 m'de savunmacı ya da konide rakip varsa blok %30 + %15 × konidekiler + %15 dipteki (en çok %70; %22 korner); yoksa dışarı → kale vuruşu.
4. Şut türü: 25 m üstü uzaktan, kanattan 20 m içinde cut-back, kale önünde 2,5 m'de rakip yoksa bire bir, yoksa ceza sahası içi; kafa ve korner kafası ayrı.
5. Top gerçekten uçar: gol ağa, kurtarış kaleciye, blok 2,5 m öne, dışarı direğin yanından çizgi dışına. Golde 6–9 sn sevinç, sonra yiyen takım ortadan başlar.
6. Puanlar: pozisyon yaratan +0,10, asist +0,30, gol +0,50 (penaltı +0,30), büyük pozisyon (q ≥ 0,2) kaçırma −0,15, yenilen golde kaleci −0,20 / defans −0,08 / orta −0,03, kurtarış +0,15 (büyük pozisyonda +0,30), düello ±0,04/−0,03, faul −0,02, sarı −0,10, kırmızı −0,60; maç sonu galibiyet +0,15 / beraberlik +0,05 / yenilgi −0,10, gol yememe kaleci-defans +0,20; 30 dakikadan az oynayanda ×0,6.

## 14. Duran toplar

1. Taç (3 sn): atan normal karar verir (şut yok).
2. Kale vuruşu (4 sn): kaleci dağıtım kuralıyla (kısa/uzun) oynar.
3. Korner (6 sn): en iyi orta vuran bayraktan ceza sahasına havadan (91–98 m, orta); hava düellosu, kazanan kafa.
4. Serbest vuruş (4 sn): kaleye 28 m'den yakın ve ortadaysa doğrudan şut, 42 m'den yakınsa orta, yoksa normal oyun.
5. Penaltı (4 sn): en iyi penaltıcı, xG 0,76.
6. Başlama vuruşu: en yakın takım arkadaşına kısa pas.

## 15. Yorgunluk, sakatlık, değişiklik

1. Sakatlık: takım başına her adımda ‰1,3 × 0,5/45 (≈ 45 sn'de bir sahiplik başına ‰1,3); sakatlanan sakatlık eğilimi ve yorgunlukla ağırlıklı seçilir; hafif %65, orta %27, ağır %8; sakatlanan oynamaya devam ederse enerjisi 45'e düşer, otomatik değişiklik sırası ona gelir.
2. Otomatik değişiklik: 58. dakikadan sonra, ölü topta, 5 dk arayla, son 6 dakikada yok; enerjisi 62 − 0,1 × (dakika − 60)'ın altındaki en yorgun saha oyuncusu, yerine en iyi uygun yedek (etkin değeri çıkanın %85'inin altında olmayan). Kaleci atılınca yedek kaleci, yoksa en uzun saha oyuncusu kaleye.
3. İnsan menajerin maç içi komutları (`ApplySub`, `ApplyTactic`) sahiplik sırasıyla kaydedilir (`World.MatchCommands`) ve gün sonu simülasyonunda aynı sırada uygulanır.

## 16. Çıktılar

1. **Olaylar** (`MatchEvent`): saniye, tür (başlama, devre, bitiş, sahiplik, düello, hava topu, kayıp, kontra, pozisyon, gol, faul, sarı, kırmızı, sakatlık, değişiklik, korner, penaltı), takım, koridor, evre, oyuncular, xG, sonuç, yorum satırı.
2. **Zincirler** (`MatchChain`): kesintisiz sahiplik — başlangıç/bitiş saniyesi ve evresi, şut, gol, xG, haylayt düzeyi (0 hiç · 1 son üçlüğe giriş · 2 şut · 3 büyük pozisyon · 4 gol). `Highlights(n)`: goller + en tehlikeli n sahiplik.
3. **Takım istatistikleri:** şut, isabet, blok, büyük pozisyon, xG, top sahipliği süresi, korner, faul, kart, ofsayt, uzun top, son üçlük girişi, zincir sayısı; pas sayısı ve isabeti (`PassStats`), orta ve uzun top sayısı (`PlayStats`).
4. **Oyuncu kayıtları:** yer, süre, puan, gol, asist, şut, düello, kurtarış, faul, kart, sakatlık, bitiş enerjisi.
5. **Kareler** (`SimFrame`): adım başına oyuncu ve top yerleri, topu tutan, alıcı, vuruş işareti (ses için). Canlı ekran `FrameAt(t)` ile ara değerler.

## 17. Taktik düğmeleri nereye bağlı

- **Tempo:** karar aralığı (±%15), pas hızı, pas isabeti.
- **Direktlik:** havadan pas eşiği (28–40 m), uzun pasın faydası, ilerleme ödülü, uzaklaştırma, kaleci dağıtımı.
- **Genişlik:** kanat oyuncularının çizgiye yakınlığı, hücum eni, orta faydası.
- **Pres:** tetik mesafesi (14–28 m), ikinci presçi, savunma hattı yüksekliği, blokun derinliği ve darlığı, forvetlerin savunmaya inişi, adam alma menzili, kontra primi (az pres yapan kontrayı sever).
- **Risk:** markajlı alıcıya pas, ara pas eşiği ve faydası, uzaktan şut, kendi yarı sahasında taşıma.
- **İleri:** hücumda blokun öne kayması, artçı savunma, boşa koşan ve ceza sahasına giren sayısı.

## 18. Kalibrasyon durumu

1. Araç: `SuperLig.Console mac-kalibrasyon [csv] [maç] [seed]` — kademe eşleşmeleri, ev avantajı, stil matrisi, mentalite, aşinalık, skor dağılımı, örnek maç, determinizm, süre.
2. Bugünkü değerler (Quick Pick kadrolar, 16 maç/hücre): eşit takımlar tarafsız sahada 1,6–1,25 gol; üst v üst (ev) 1,7–1,3; üst v alt 2,3–0,4; şut 11–15 (isabet 4–6); xG/şut ~0,09; pas ~840/takım, %82 isabet; korner 2–3; faul 17/maç; sarı 1,5–2; kırmızı ~0,1.
3. Hedefler: 1,4 gol/takım, 12–14 şut, %26 beraberlik, ev %46, pas 450/takım ve %82, korner 5, faul 12/takım, xG/şut 0,10, stiller arası galibiyet payı %35–60.
4. Dağılım ölçümü (kare başına): bir oyuncunun en yakın rakibi ortalama 12 m (2 m içinde %5), en yakın takım arkadaşı 11,5 m (3 m içinde %3, 5 m içinde %10), topun 10 m içinde ortalama 3,7 oyuncu; 4+ kişilik topluluk karelerin %9'u.

## 19. Bilinen zayıflıklar (açıkça)

1. **Pas sayısı gerçeğin iki katı** (840 vs ~450): oyuncular topu 1–2 sn tutup paslaşıyor; daha uzun taşıma ve bekleme eklemek şut sayısını fırlatıyor (denendi). Karar süresi ve taşıma dengesi birlikte yeniden kurulmalı.
2. **Stil matrisi çarpık:** Gegenpress ve Wing Play üstün; Counter Attack ve Park the Bus pres karşısında yarı sahadan çıkamıyor (uzun topları kesiliyor, kontra koşuları yetersiz, derin blok ceza sahasında yeterince etkili değil).
3. **Korner az** (2–3; gerçek 5): blok ve uzaklaştırma kornere az dönüşüyor.
4. **Hareketin görünümü:** oyuncular hedefe düz çizgide yürür/koşar (eğri, ivmelenme, dönüş yok); topu alan 1 m sürüp duruyor; daireler 2 m çapında olduğu için 2 m'den yakın oyuncular üst üste görünüyor.
5. **Pres ve kesme ayarı hassas:** kesme gücü, presçi mesafesi ve karar süresi birbirine çok bağlı; birini oynatınca şut ve gol sayısı 2–3 kat değişebiliyor.
6. **Roller ve talimatlar yok:** bütün oyuncular aynı kurallarla oynuyor; mevkiye göre yalnızca sıra/sütun (Row/Col) ayrımı var.
7. **Set piece çeşitliliği yok:** korner hep havadan orta, serbest vuruş şut/orta/normal.
8. **Eski motor (`MatchEngine.cs`) hâlâ dosyada**, kullanılmıyor.
