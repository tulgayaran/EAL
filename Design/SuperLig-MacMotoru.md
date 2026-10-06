# SuperLig Maç Motoru — Ne Yapıyor, Nasıl Çalışıyor

Bu belge maç motorunun (`MatchSim`) bugünkü halini madde madde anlatır: dosyalar, adım döngüsü, oyuncu davranışları, karar mekanizması, çözümler, duran toplar, taktik düğmeleri, çıktılar, kalibrasyon durumu ve bilinen zayıflıklar. Rakamlar koddaki değerlerdir.

## 1. Dosyalar

- **`SuperLig.Core/Sim/Match/MatchSim.cs`** — motorun tamamı (~1.450 satır). Aynı dosya Unity'ye de kopyalanır: `Assets/SuperLig/Scripts/Core/Sim/Match/MatchSim.cs` (depo kökü Unity proje köküdür). İki kopya her zaman birebir aynıdır.
- `SuperLig.Core/Sim/Match/MatchModel.cs` — veri tipleri: `MatchReport` (sonuç, olaylar, zincirler, istatistikler, oyuncu kayıtları), `MatchEvent`, `MatchChain`, `TeamStats`, `PlayerMatch`, `SimFrame` (bir adımın oyuncu ve top yerleri), `MatchTeamInput` (kulüp, kadro, taktik, ev sahibi, doluluk).
- `SuperLig.Core/Sim/Match/MatchRatings.cs` — oyuncu niteliklerinden 16 bileşik puan (`Compute`), taktik düğmeleri (`DialsOf`), lojistik/enerji/aşinalık/moral çarpanları.
- `SuperLig.Core/Commands/GameSession.cs` — gün sonunda maçları `MatchSim` ile oynatır ve işler (`PlayMatchesOfDay`).
- `SuperLig.Console/MatchCalibration.cs` — kalibrasyon aracı (`mac-kalibrasyon`); `Program.cs` içindeki maç günü testi aynı seed ve komutlarla canlı maç ile gün sonu sonucunun aynı çıktığını doğrular.
- Unity tarafı: `Assets/SuperLig/Scripts/Game/Pages/MatchPage.cs` (ekran, haylayt akışı, hız, komutlar), `MatchScene.cs` (motor karelerini gösterim saatine göre ara değerleyen katman; ikinci yarıda görüntüyü aynalar), `MatchAudio.cs` (sesler). Görüntü katmanı hiçbir karar vermez; sahada görünen hareket motorun ürettiği harekettir.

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
2. Zaman ilerler; devre arası ve maç sonu kontrol edilir (uçuştaki şut tamamlanmadan yarı bitmez — bekleme süresi maçın toplam süresine eklenir, saat geri sarılmaz; devre arasında +5 enerji).
3. **Top güncellenir** (`UpdateBall`): oyuncudaysa oyuncunun 1,4 m önünde taşınır; uçuştaysa `FlightTick` (kesme, varış, hava düellosu, kontrol); boştaysa yuvarlanır, 1,5 m'ye gelen alır; ölüyse başlama vuruşu bekler, duran top yolunu izler ya da duran topu uygular.
4. **Davranış** (`Behave`): 22 oyuncunun her biri için hedef nokta ve koşu/yürüme seçilir (§6–8).
5. **Hareket** (`Move`): hedefe doğru hızla ilerleme, yorgunluk, ayrışma (§9).
6. **Karar** (`Decide`): top oyuncudaysa ve karar zamanı geldiyse pas / taşıma / şut / orta / ara pas / uzaklaştırma / bekleme (§10).
7. **Müdahale** (`Tackles`) (§12).
8. Sahiplik ve zincir muhasebesi, sakatlık kontrolü, otomatik değişiklikler.
9. **Top yerleşimi** (`SyncBallPosition`): kare kaydından önce top, topu tutanın hareket yönünde 1,4 m önüne (duruyorsa hücum yönünde) yerleştirilir; vuruş karesinde çıkış noktasında kalır. Görüntüde top oyuncunun yarım saniye gerisinden gelmez.
10. Kare kaydı.
11. `Begin` her maçta kareleri, ölü top yolunu, geçiş ve boşta top sayaçlarını, duran top, sevinç ve top durumunun tamamını sıfırlar: gün sonunda aynı motor peş peşe maç oynatırken önceki maçtan hiçbir durum taşınmaz.

## 5. Topun durumları ve geçişleri

1. **Oyuncuda → uçuşta:** pas, ara pas, orta, uzaklaştırma, şut.
2. **Uçuşta → oyuncuda:** alıcı 3 m içindeyse kontrol başarılı; havadan topta hava düellosunu kazanan alır; kesen rakip alır.
3. **Uçuşta → boşta:** kontrol başarısız, kimse yoksa, kesmede %45, hava düellosunu kaybedende %35 (ikinci top). Havadan gelen top (uzun pas, uzaklaştırma, aşırtma) yere çarpınca **seker**: iniş hızının %55'iyle yeniden havalanır, her sekmede alçalır, havadayken yer sürtünmesi yok; kafadan seken ikinci top 1,6 m'den küçük bir sıçramayla düşer. 1,3 m'den yüksekteki top alınmaz, düşmesi beklenir.
4. **Boşta → oyuncuda:** 1,5 m'ye gelen alır; iki rakip neredeyse aynı uzaklıktaysa yazı-tura (adım kabalığı bir takımı kayırmasın); 5 sn kimse gelmezse en yakın alır.
5. **Her durum → ölü:** top çizgi dışına çıkınca (taç 3 sn, kale vuruşu 4 sn, korner 6 sn), faulde (serbest vuruş 4 sn, penaltı 4 sn), golde (sevinç 6–9 sn, sonra başlama vuruşu).
6. Ölü topta top ışınlanmaz: korner ve kale vuruşunda top sahadaysa önce direğin yanından çizgi dışına çıkar (0,6 sn), sonra vuruş noktasına taşınır; taçta, serbest vuruşta ve başlama vuruşunda doğrudan noktaya gider.

## 6. Takım şekli (herkesin varsayılan yeri)

1. Hedef = ev yeri + kayma. İstenen kayma **hücumda** (top x − 36) × (0,55 + 0,25 × ileri) (−20…44 m); **savunmada** (top x − 36) × 0,65 + 3 − (7 − 6 × pres) (−24…36 m; az pres yapan daha derin; top rakip yarı sahasındayken savunma hattı orta çizgiye yakın, kendi üçlüğümüzdeyken topun ~15 m gerisinde). Enine kayma top yönüne %15.
2. Blok merkezi takım başına tutulur ve yumuşatılır (`ShapeShift`, `ShapeSide`): her adımda istenen kaymaya farkın yarısı kadar, en çok 4 m (8 m/sn; enine 1 m) yaklaşır. Uzun pasla ilerleyen topa blok ışınlanmaz, koşarak gelir; başlama vuruşunda ve sevinçte kayma sıfır.
3. Genişlik çarpanı hücumda 0,90 + 0,40 × genişlik, savunmada 0,60 + 0,25 × pres (az pres yapan dar).
4. **Savunma hattı** (DM ve defans) topun (18 − 8 × pres) m gerisinden öteye çıkmaz (10–18 m), orta çizgiyi geçmez, kendi kale çizgisine 11 m'den çok yaklaşmaz; oyuncu başına ±1,3 m kişisel pay (dörtlü tek vücut gibi kıpırdamasın).
5. Savunmada orta saha hattın en çok 9 + 7 × pres m önünde (top kendi üçlüğümüzdeyken 6 + 4 × pres: ceza sahası önü dolu), hücum ortası ve kanatlar 12 + 8 × pres m önünde (4-2-3-1 savunmada 4-4-1-1'e iner; forvetle aynı noktaya yığılmaz), forvetler 16 + 12 × pres m önünde durur (Park the Bus 25 m'lik blok, Gegenpress forvetleri önde tutar).
6. **Geçiş savunması:** hedefinin 4 m'den çok önünde kalmış defans ve orta saha koşarak geri döner (yürümez).
7. Şekil hedefleri kişiseldir: ±0,35 m'lik yavaş değişen sapma (her 3 sn'de bir yenilenir), tepki süresi (0,5–1,5 sn) ile hedefe kayarlar; topu tutan, alıcı, presçi, boşta topa koşan ve vuruşu yapan anında tepki verir.
8. Başlama vuruşunda herkes kendi yarı sahasında (ev yeri × 0,92), vuruşu yapan en ileri oyuncu ortada.

## 7. Topsuz davranışlar — takım topa sahipken

1. **Destek üçgeni** (`SupportRoles`): topu tutan değişmedikçe 3 sn sabit üç destekçi seçilir (36 m içindekilerden; stoperler top 35 m'yi geçince, forvetler top 78 m'ye gelene kadar destek vermez — forvet derinlik verir): **emniyet** — orta, DM ya da bek; topun ~12 m gerisine, aynı hizaya en yakın olan —, **bağlantı** — orta ya da hücum ortası; topun ~10 m ilerisine en yakın olan (ileri pas seçeneği) — ve **yan destek** — ev yeri topun 14 m yanına yakın olan, bağlantının öbür tarafında (top kenara 12 m'den yakınsa içeri tarafta). Bağlantı bulunamazsa ikinci yan destek seçilir. Diğerleri dizilişi tutar.
2. **Hücum hatları** topun gerisinde erimez: destekçi olmayan forvet topu tutanın en az 16 m, hücum ortası 8 m, kanat oyuncusu 2 m önünde (kanat değişimi için topla aynı hizada açık adres), orta saha en çok 5 m gerisinde durur (önde derinlik, arada bağlantı, geride emniyet); ofsayt koruması yine geçerlidir.
3. **Destek noktası** (`SupportPoint`): her destekçi 13 adayı puanlar — emniyet için topun 8/13/18 m gerisi × ±10 m yanı; bağlantı için topun 6/10/14 m ilerisi × saha ortasına doğru ±9 m; yan destek için topun −8/0/+8/+14 m ilerisi × 9/14/19 m yanı; artı şekil yeri. Puan = 1,5 × pas hattı açıklığı + 0,8 × min(1, en yakın rakip/7 m) − 1,6 × kalabalık (7 m içinde takım arkadaşı, 9 m içinde başka destekçinin hedefi) − 0,025 × şekil yerine uzaklık − 0,012 × kendi uzaklığı + emniyet dışında 0,28 × ilerilik (−1…1); 2,5 m'de rakip varsa −1. Elenenler: topa 7 m'den yakın ya da 34 m'den uzak, şekil yerinden defansta 14 / diğerlerinde 20 m'den uzak, ofsayt çizgisinin ya da topun önünde, emniyet için topun 4 m gerisinden ileride, bağlantı için topun 5 m ilerisinden geride, yan destek için yana 5 m'den az açılan, ileri oyuncu (forvet, hücum ortası, kanat) için top 80 m'ye gelene kadar topun 4 m ilerisinden geride, kanat oyuncusu için öbür kanat. Seçilen nokta 1,8–2,55 sn tutulur (oyuncuya göre değişir): hâlâ ofsayt çizgisinin gerisinde, 2,5 m'de rakip yok ve başka destekçinin hedefine 6 m'den uzaksa yenilenmez.
4. **Hat açma:** destekçi ve koşucu olmayan, topu tutana 30 m içindeki takım arkadaşı: pas hattının 2 m içinde rakip varsa rakipten uzak tarafa 3 m kaçar (pas almak için boşluğa çıkar).
5. **Dağılım:** hedefi takım arkadaşlarının yakınına düşen oyuncu bütün komşularından uzağa tek bir birleşik vektörle kayar — topsuz oyuncuda 7 m, presçi ve koşanlarda 3 m, toplam en çok 2,5 m; topu tutan, alıcı ve boşta topa koşan hariç. Üç bileşen: komşunun bulunduğu yer, komşunun hedefi (yarım ağırlık — ikisi aynı noktaya koşmasın) ve omuz omuza koşu (3 m içindeki takım arkadaşıyla aynı yöne 8 m'den uzun koşuda koşu yönüne dik 2 m açılma). Aynı noktadaki iki oyuncu sıra numarasına göre zıt yönlere açılır. Kayma ileri oyuncuyu ofsayt çizgisinin ötesine taşımaz. Hücumda hedefi bir rakibin 3 m içine düşen topsuz oyuncu rakipten yana 3 m açılır (rakibin üstünde değil yanında durur). (Komşunun öbür tarafına ışınlanan hedef ve zincirleme itme yok.)
6. **Genişlik:** kanat oyuncuları top orta/son üçlükteyken çizgiye yakın durur: kenardan 14 − 10 × genişlik m (4–14 m).
7. **Bindirme:** ileri ≥ 0,5 ve bek destekçi değilse: aynı kanattaki kanat oyuncusu topla 58 m'den ileride içeri girmişse bek dışından koşar (topun 10 m önüne, çizgiye).
8. **Artçı savunma:** iki stoper ve — ileri < 0,7 ise — orta DM hücumda da 38 + 12 × ileri m + top ilerleyişinin %30'undan öteye geçmez (kontraya karşı).
   **Bekler** stoperlerle aynı çizgide beklemez: top 25 m'den ilerideyken ileri çıkar; görev = 0,4 + 0,8 × (ileri − 0,3) + 0,3 × (genişlik − 0,5) (0–1): hedef top − 10 + 22 × görev m — Park the Bus (0,37) topun 2 m gerisinde, Counter Attack (0,53) 2 m önünde, Control Possession (0,59) 3 m önünde, Gegenpress (0,64) 4 m, Wing Play (0,73) 6 m önünde; mentalite ileri düğmesiyle görevi kaydırır. Uzak kanattaki bek 8 m daha geride (içeri daralır); ofsayt çizgisi ve 88 m sınırdır. Bindirme kuralı bunun üstüne biner.
9. **Boşa koşu:** topu tutan 28–82 m arasında, 3 m içinde baskısız ve kaleci değilken, destekçi olmayan ileri oyuncular (forvet ve hücum ortası) arasından ofsayt çizgisine ve top hizasına en yakın olan — forvet öncelikli — 1 koşucu (ileri ≥ 0,5 ise 2; ikincisi yalnızca ev yeri ilkinden 8 m'den fazla yanda olan — aynı hizadaki forvet ve hücum ortası yan yana hatta yapışmaz) seçilir ve rakibin ofsayt çizgisine yapışır; ara pas gelince hattın arkasına koşar. Kalan ileri oyuncular dizilişi tutar.
10. **Ceza sahasına giriş:** top kanatta son üçlükteyken forvet yakın direk (96 m), hücum ortası penaltı noktası (88 m), uzak kanat uzak direk (94 m); aynı sıradaki ikinci forvet/hücum ortası sütununa göre 5–6 m yana, 2–3 m geriye (aynı noktaya gitmezler); ileri < 0,5 ise yalnızca forvet ve hücum ortası.
11. **Alıcı:** pas oynanınca varış noktasına koşar (anında tepki).
12. **Ofsayt koruması:** ileri oyuncular (hücum ortası dahil) pas gelmeden rakibin ofsayt çizgisinin (`OffsideLine`: kaleci dahil sondan ikinci rakip; top daha ilerideyse top) 0,8 m gerisinde kalır.
13. **Topu tutan hiç dikilmez:** kararla verilen taşıma hedefine (açık koridor) gider, varınca hemen yeni karar; bekleme kararında rakipten uzak güvenli yöne (yana ya da geriye de olur) 3 m sürüklenir (`SafeDrift`: sekiz yön, rakiplerden uzaklık + hafif ileri primi, kendi kale önüne sürme yok). Kaleci topu tutarken yerinde kalır. Topu yeni alan **kontrol dokunuşu** yapar: koşusunun devamında 1 m + rakipten uzağa yana / geriye 2,5 m (yarım dönüşle alma). **Kanattaki ileri oyuncu** (forvet / hücum ortası / kanat, rakip yarı sahasında, orta çizgiden 15 m'den uzak) önü boş topu alırsa durmaz, hemen kararlı sürüşe geçer (merkezde alırken ileri sürme şutu iki katına çıkarıyordu). **Kararlı sürüş:** koridor yeterince açıkken (alan > 0,55) başlayan sürüşte oyuncu rakip 1,2 m'ye gelmeden karardan vazgeçmez (normalde 2,5 m içinde rakip karar süresini 0,8 sn öne çeker). **Kale önünde** (84 m'den ileride, kaleye 22 m içinde) topu alan bekleyip durmaz: kaleye doğru 2 m sürer ve 0,2–0,6 sn içinde karar verir (tek dokunuşla ya da bir sürüşle vuruş); **altıpas içinde** oyalanma yok: 0,05–0,2 sn içinde ilk dokunuşta şut ya da pas.

## 8. Topsuz davranışlar — takım savunmadayken

1. **Pres:** topa en yakın iki saha oyuncusu — tetik mesafesi 14 + 14 × pres m, top kaybedildikten sonraki 4 sn'de 6 × pres m daha — topa koşar. Birincisi topu tutanın 0,6 sn sonraki yerinin 2 m kale tarafında durur (üstüne binmez); havadan pasta varış noktasına koşar (hava topunu karşılar). İkincisi pres ≥ 0,4 ise — top kendi üçlüğümüzdeyken (30 m içinde) her zaman — 7 m geride, 4 m yanda örter (topu tutanın üstüne gitmez). **Çullanma yok:** presçi olmayan savunmacının hedefi topu tutanın 4 m içine düşüyorsa (top kendi üçlüğümüz dışındayken) kale tarafına 4 m'ye çekilir — ikili mücadele presçinin işi, diğerleri pas hatlarını ve alanı tutar.
2. **Pres kırılması:** 4 m'den uzun ileri pas tamamlanınca pas verenin 3,5 m içindeki ve varış noktasının gerisinde kalan rakipler 1,2 sn geçilmiş sayılır (yarı hız, müdahale ve kesme yok).
3. **Adam alma:** top kendi üçlüğümüzdeyken (32 m içinde) defans ve orta saha — pres < 0,4 ise ikinci forvet de — kaleye 28 m içindeki rakip hücumcuları 10–12 m içinde tutar: 2,6 m kale tarafında, 0,8 m top tarafında (pas hattını kapatır, üstüne yapışmaz). Her hücumcuyu bir kişi alır.
4. **Bölge:** kalanlar şekille kayar (§6).
5. **Boşta top:** her takımın topa en yakını (20 m içinde) koşar.
6. **Kaleci:** top–kale doğrultusunda çizgisinde (top uzaktayken 4 m'ye kadar öne); kendi 20 m'si içine gelen ara pas ya da boşta topa — kendi takımında topa en yakınsa ya da 12 m içindeyse — çıkar. Dağıtımda 25 m içinde boş takım arkadaşı (6 m'de rakip yok) varsa kısa, yoksa orta üçlükteki en iyi kafacıya uzun (direktlik uzunu sever).
7. **Korner ve son üçlük serbest vuruşunda:** hücumun ileri oyuncuları ceza sahasına, savunmanın gerideki oyuncuları önlerine dizilir.

## 9. Hareket

1. Hız sınırı = azami hız × (0,75 + 0,25 × enerji/100) × tempo × (topla 0,70–0,88: iyi sürücü ve hızlı oyuncu daha az yavaşlar) × (geçilmişse 0,45). **Tempo hedefe uzaklıkla sürekli değişir:** yakın hedefe yürür (0,30), 10 m'den uzağa koşar (0,80), koşu istenmişse ya da hedef 18 m'den uzaksa (topu tutan 8 m) tam hız — herkes aynı hızda koşmaz. **Yerinde durma:** topla / rakiple ilgisi olmayan oyuncu hedefine 1 m yaklaşınca durur, hedef 2,5 m'den fazla uzaklaşınca yeniden yürür (sürekli kıpırdanma yok). Kare başına hız dağılımı: %24 duruyor (< 1 m/s), %31 yürüyor (1–3), %28 koşuyor (3–5), %17 hızlı (5+).
2. **Hızlanma ve frenleme:** hız anında değişmez. İstenen hız = min(hız sınırı, hedefe 0,85 sn'de varacak hız); hız vektörü ona 3 + 2,5 × Acceleration/20 m/sn² ivmeyle yaklaşır, yavaşlarken ve yön değiştirirken 1,6 kat çabuk. Hedefe yaklaşan frenler, 0,8 m'de durur. Topa ya da rakibe koşanlar (presçi, alıcı, boşta topa koşan, çıkan kaleci) frenlemez: müdahale menziline tam hızla gelir, son adımda tam hedefte durur, hedefi aşmaz (`Chase`; aşsaydı alıcı pasın 3–5 m uzağına düşer, maç başına yüz pas boşa giderdi).
3. Yorgunluk: koşulan metreden (yürüyüş 0,003 · koşu 0,0075 enerji/m, Stamina ×0,7–1,3; kaleci ×0,4) + 0,0024/sn; devre arası +5. Maç sonunda enerji tipik 35–45.
4. Ayrışma: rakipler 1,8 m'den, takım arkadaşları 2,2 m'den yakınsa adım başına en çok 0,35 m itilir (topu tutan ve alıcı yerinde kalır; gol sevincinde itilme yok) — iki daire (ekranda 18 px ≈ 1,9 m) üst üste binmez. Yalnızca gerçek temas çözülür; dizilişi bozmaz.
5. Gol sevinci 6–9 sn, beş çeşit (seed'den): köşe bayrağı, tribün önü, kale önü, sahanın ortasında diz kayma, yedek kulübesi; golü atan oraya koşar, takım çevresinde 3–5 m halka olur.

## 10. Karar fonksiyonu (topu tutan)

1. **Zamanlama:** topu alınca 1,1–2,3 sn (kazanılan topta 0,8–1,7) × (1,15 − 0,30 × tempo); kale önünde (84 m'den ileride, kaleye 22 m içinde) 0,2–0,6 sn; altıpas içinde 0,05–0,2 sn; taşıma bunun iki katı (hedefe varınca hemen); bekleme 0,7 sn (yerinde durur; rakibin üstüne sürüklenme yok). 2,5 m içinde rakip varsa 0,8 sn erken karar.
2. **Seçenekler ve faydaları** (hepsi aynı ölçekte; pas seçenekleri en iyi dörde indirilir — sekiz güvenli pas tek taşıma / şut seçeneğine sekiz oyla üstün gelmesin —, sonra softmax sıcaklık 0,12 ile seed'den seçilir):
   - **Pas** (her takım arkadaşı 4–55 m; hat açıklığı 0,08'in altındaki yerden pas seçeneğe girmez — kapalı yerden pas seçenek çokluğundan kura kazanmaz; rakip yarı sahasında ofsayt çizgisinin ve topun önündeki alıcı seçeneğe girmez): fayda = hat açıklığı × alıcı baskısı × ilerleme × uzaklık × alıcı niteliği. Alıcı baskısı: 6 m içinde rakip yoksa 1; varsa 2 m'de 0,30 + 0,25 × risk, 6 m'ye doğru 1'e çıkar; ceza sahasında 2 m içinde markajlıysa ayrıca ×0,8. **Pinpon cezası:** topu 6 sn içinde aldığı oyuncuya ilerlemeden geri pas ×0,55 (baskı altında ×0,80). **Kanat:** kanatta (orta çizgiden 20 m'den uzak) 6 m içinde rakibi olmayan, geriye gitmeyen alıcı ×(1 + 0,30 × genişlik) — kanat değişimi ve kanada açılma. **Kesme pası (cut-back):** çizgi dibinden (84 m'den ileride, orta çizgiden 12 m'den uzak) ceza sahası önüne / penaltı noktasına (76–92 m, orta çizgiye 12 m) gelen arkadaşa yerden geri pas: ilerleme çarpanı en az 0,95 (geri pas cezası yok) — hat açıksa en iyi seçeneklerden biri. Hat açıklığı: pas doğrusuna 1,5 m içinde rakip varsa 0,03 (kapalı), yoksa (uzaklık − 1,5)/3,5 (5 m'de tam açık; havadan pasta yalnızca varış bölgesi /4,5). İlerleme 0,52 + (0,34 + 0,22 × direktlik) × (kazanç/30 m) + son üçlüğe ileri pas ise 0,15. 10 m altı ×(0,6 + 0,04 × m); 35 m üstü ×(0,28 + 0,27 × direktlik); 40 − 12 × direktlik m üstü havadan oynanır ve ×(0,25 + 0,25 × direktlik). Kaleciye yalnızca kendi 35 m'si içinde baskı altında, ×0,5. Geçişte (top kazanıldıktan sonraki 5 sn) ileri paslar × (1,15 + 0,4 × (1 − pres)).
   - **Taşıma** (`CarryPoint`): sabit 10 m ileri değil, açık koridora koşu. Beş açıda (±56°, 28° adımla) 7 m'lik koridor; koridora en yakın rakip (topun 1 m gerisinde kalanlar sayılmaz) 1 m'den 4,5 m'ye alanı 0→1 ölçer; en iyi koridor = alan + 0,12 × ilerilik − 0,03 × açı sapması. Koridor açıksa (alan > 0,45) koşu uzar: 7 m'nin ötesi de boşsa 10 ya da 14 m (**uzun sürüş**). Fayda = (0,14 + 0,46 × alan + 0,4 × (alan − 0,6)⁺/0,4) × taşıma niteliği (0,55–1,0) — önü boşsa sürüş neredeyse kesin seçenek; kendi 35 m'sinde ×(0,8 + 0,4 × risk); son 20 m'de yarı; geçişte primli; kanatta (orta çizgiden 20 m'den uzak, 40 m'den ileride) önü açıksa ×(1 + 0,35 × genişlik) — kanat oyuncusu çizgi boyunca sürer; kaleci 0,02.
   - **Şut** (kaleye 34 m içinde): 2,4 × xG (22 m'den uzaksa ×(0,5 + risk)) + kale önünde 0,03 + 24 m içinde baskısızsa 0,04 + daha iyi seçenek yoksa 0,05.
   - **Orta** (kanattan 68 m'den ileride, ceza sahasında takım arkadaşı varsa): (0,16 + 0,06 × sayı + 0,14 × orta niteliği) × (0,6 + 0,8 × genişlik); 78 m'den geriden erken orta ×0,7. Maç başına takım başına ~18 orta (Wing Play 35–40), %30'u kafa düellosunu kazanır.
   - **Ara pas** (hatta yapışmış ileri oyuncuya — hattın 6 m gerisi ile 0,3 m önü arasında, 30–97 m, topun 3 m önünde, 42 m içinde): hattın 14 m arkasındaki koşu noktasına yerden; hat açıklığı 0,45 − 0,25 × risk'in altındaysa yerden oynanmaz, ama hattın arkasında alan varsa **aşırtma** olur (havadan, kesilemez, alıcı koşarak alır). Fayda = açıklık × alıcının hızı × (0,48 + 0,27 × ilerleme) × yaratıcılık × (0,7 + 0,6 × risk) × geçiş primi.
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

1. Topa en yakın iki savunmacı 2 m içindeyken her adımda %28 olasılıkla (kendi ceza sahasında %18) müdahale eder, aynı oyuncu 5 sn arayla. **Sürücüye karşı ikili mücadele:** top ayakta 3 m/s'den hızlı ilerlerken önündeki savunmacı 2,3 m'den girer, fırsat ×1,8.
2. P(savunan kazanır) = lojistik(logit(0,45) + 0,13 × (savunma − taşıma)). Kazanan %60 topu alır, yoksa top boşta; topu kaptıran 1,5 sn dönemez ve 3 sn geri müdahale edemez (pinpon olmaz). Kaybeden savunmacı 1,5 sn geçilmiş sayılır; topu tutan 0,3 sn içinde yeni karar verir.
3. Faul müdahale başına %30 × 0,36 × agresiflik (0,6–1,0) × Dirtiness (0,8–1,2) ≈ %10 (ceza sahasında %4). Sarı %11 (son üçlükte ×1,3, sarısı olan ×0,4, ev sahibi ×0,95), doğrudan kırmızı %0,5 × kirlilik. Ceza sahasında penaltı, yoksa serbest vuruş.

## 13. Şut

1. xG = 0,78 × e^(−0,105 × uzaklık) × (0,35 + 0,65 × min(1, kale açısı/35°)); kafa ×0,5; topu alalı 0,7 sn olmadan (aceleyle, tek dokunuşla) vuruş ×0,75; 22 m üstü ×0,7, 30 m üstü ×0,5; 1,5 m içinde rakip ×0,55, 3 m ×0,8; 3,5 m içinde iki ve daha çok rakip ×0,7; şut konisinde duran her rakip için ÷(1 + 0,35 × sayı); en çok 0,6. Penaltı 0,76, serbest vuruş 0,06 sabit.
2. Gol olasılığı q = lojistik(logit(xG) + 0,13 × (bitirici − 12) − 0,12 × (kaleci − 12) − 0,05 × baskı) (0,005–0,95). Takım xG'si q'ların toplamıdır.
3. Gol değilse: isabet 0,28 + 0,015 × (bitirici − 10) → kurtarış (kaleci %60 tutar, kalanın %45'i korner, gerisi sekip boşta); 2,5 m'de savunmacı ya da konide rakip varsa blok %30 + %15 × konidekiler + %15 dipteki (en çok %70; %22 korner); yoksa dışarı → kale vuruşu.
4. Şut türü: 25 m üstü uzaktan, kanattan 20 m içinde cut-back, kale önünde 2,5 m'de rakip yoksa bire bir, yoksa ceza sahası içi; kafa ve korner kafası ayrı.
5. Top gerçekten uçar: gol ağa, kurtarış kaleciye, blok 2,5 m öne; dışarı giden şut gol gibi görünmez — yarısı direğin en az 3,5 m yanından çizgi dışına, yarısı üstten yükselerek kalenin 5–9 m gerisine düşer, kale dikdörtgenine hiç girmez. Golde 6–9 sn sevinç, sonra yiyen takım ortadan başlar.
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
2. **Zincirler** (`MatchChain`): kesintisiz sahiplik — başlangıç/bitiş saniyesi ve evresi, şut, gol, xG, haylayt düzeyi (0 hiç · 1 son üçlüğe giriş · 2 şut · 3 büyük pozisyon · 4 gol). `Highlights(n)`: goller + en tehlikeli n sahiplik. Canlı ekranda haylayt seçimi: gol ve büyük pozisyon her zaman, sıradan şut %55, şutsuz biten son üçlük atağı (≥ 8 sn: kanat atağı, sürüş, ikili mücadele) %12, tehlikeli duran top (korner, son üçlükte serbest vuruş, penaltı) %50, kart / sakatlık her zaman. Haylayt sahipliğin başından — duran top varsa doğrudan duran toptan — başlar; sahiplik kilit olaydan (şut, gol, kart, sakatlık) 20 sn'den kısaysa geriye uzatılır — rakibin ceza sahamızdaki atağından değil: en yakın duran toptan (45 sn içinde) ya da hücum eden takımın topu kendi yarı sahasında tuttuğu ilk andan; devre arası aşılmaz.
3. **Takım istatistikleri:** şut, isabet, blok, büyük pozisyon, xG, top sahipliği süresi, korner, faul, kart, ofsayt, uzun top, son üçlük girişi, zincir sayısı; pas sayısı ve isabeti (`PassStats`), orta ve uzun top sayısı (`PlayStats`).
4. **Oyuncu kayıtları:** yer, süre, puan, gol, asist, şut, düello, kurtarış, faul, kart, sakatlık, bitiş enerjisi.
5. **Kareler** (`SimFrame`): adım başına oyuncu ve top yerleri, topu tutan, alıcı, vuruş işareti (ses için), top ölü mü (haylayt başlangıcı için). Canlı ekran `FrameAt(t)` ile ara değerler.

## 17. Taktik düğmeleri nereye bağlı

- **Tempo:** karar aralığı (±%15), pas hızı, pas isabeti.
- **Direktlik:** havadan pas eşiği (28–40 m), uzun pasın faydası, ilerleme ödülü, uzaklaştırma, kaleci dağıtımı.
- **Genişlik:** kanat oyuncularının çizgiye yakınlığı, hücum eni, orta faydası.
- **Pres:** tetik mesafesi (14–28 m), ikinci presçi, savunma hattı yüksekliği, blokun derinliği ve darlığı, forvetlerin savunmaya inişi, adam alma menzili, kontra primi (az pres yapan kontrayı sever).
- **Risk:** markajlı alıcıya pas, ara pas eşiği ve faydası, uzaktan şut, kendi yarı sahasında taşıma.
- **İleri:** hücumda blokun öne kayması, artçı savunma, boşa koşan ve ceza sahasına giren sayısı.

## 18. Kalibrasyon durumu

1. Araç: `SuperLig.Console mac-kalibrasyon [csv] [maç] [seed]` — kademe eşleşmeleri, ev avantajı, stil matrisi, mentalite, aşinalık, skor dağılımı, örnek maç, determinizm, süre.
2. Bugünkü değerler (Quick Pick kadrolar, 16 maç/hücre): eşit takımlar tarafsız sahada 1,2–1,3 gol/takım, beraberlik %20–30; üst v üst (ev) 1,2–1,4; şut 15–17 (isabet 6–7); xG/şut ~0,09; pas ~730/takım, %82 isabet; korner 4–5; orta ~28/takım; faul 21–26/maç; sarı 2,5; kırmızı ~0,1; maç başına ~170 ms.
3. Hedefler: 1,4 gol/takım, 12–14 şut, %26 beraberlik, ev %46, pas 450/takım ve %82, korner 5, faul 12/takım, xG/şut 0,10, stiller arası galibiyet payı %35–60.
4. Topu tutan karelerin %89'unda hareket halinde (önceden %13); maç başına takım başına ~160 taşıma kararı, maçta ~120 sürüş 8 m'den, ~50'si 15 m'den uzun; topu tutanın ortalama hızı 2,2 m/s.
5. Dağılım ölçümü (kare başına): bir oyuncunun en yakın rakibi ortalama 12 m (2 m içinde %5), en yakın takım arkadaşı 12 m (3 m içinde %2, 5 m içinde %6), topun 10 m içinde ortalama 3,0 oyuncu; topun 6 m içinde 4+ kişi karelerin %5'i; 2 m'den yakın takım arkadaşı çifti kare başına 0,08 (önceden 0,12; forvet–hücum ortası yapışması 0,05 → 0,02), rakip çifti 0,47 (çoğu ikili mücadele ve adam alma, 1,8–2 m). Top sahipliğinin %37'si kanat kuşağında (orta çizgiden 20 m'den uzak), %23'ü kanat oyuncularında. Topu tutanın en yakın rakibi ortalama 5,9 m (3 m içinde %35).
6. Takım şekli (topa göre ortalama): hücumda defans −20 m, orta −3, kanat ve hücum ortası +8, forvet +15; savunmada defans +27, orta +10, kanatlar top hizasında, forvet −4 (pres).
7. Şut anı (örnek maç): şutta 6 m içinde ortalama 2 savunmacı, ceza sahasında 4–5 savunmacı ve 3 hücumcu; şutla biten sahipliklerin %40'ı 15 sn'den uzun (kurulu hücum), %5'i 5 sn'den kısa (kontra).

## 19. Bilinen zayıflıklar (açıkça)

1. **Pas sayısı gerçeğin 1,6 katı** (730 vs ~450), isabet biraz yüksek (%85 vs %82): oyuncular topu 1–2 sn tutup paslaşıyor; daha uzun taşıma ve bekleme eklemek şut sayısını fırlatıyor (denendi). Karar süresi ve taşıma dengesi birlikte yeniden kurulmalı.
2. **Stil matrisi çarpık:** Wing Play üstün (genişlik + ortalar), Park the Bus ve Control Possession zayıf.
3. **Korner az** (2–3; gerçek 5): blok ve uzaklaştırma kornere az dönüşüyor.
4. **Hareketin görünümü:** ivmelenme ve frenleme var, ama dönüş yarıçapı yok (yön değişimi hâlâ keskin); ikili mücadele ve adam almada iki daire 1,8–2 m'de yan yana durur (18 px daire ≈ 1,9 m: değmez, binmez).
5. **Pres ve kesme ayarı hassas:** kesme gücü, presçi mesafesi ve karar süresi birbirine çok bağlı; birini oynatınca şut ve gol sayısı 2–3 kat değişebiliyor.
6. **Roller ve talimatlar yok:** bütün oyuncular aynı kurallarla oynuyor; mevkiye göre yalnızca sıra/sütun (Row/Col) ayrımı var.
7. **Set piece çeşitliliği yok:** korner hep havadan orta, serbest vuruş şut/orta/normal.
