# SuperLig — Tasarım Belgesi

Son güncelleme: 2026-09-23

Bu belge oyunun nasıl çalıştığını anlatır: dünya nasıl kurulur, veri nereden gelir, oyuncular nasıl değerlendirilir, sezon başı ve draft nasıl işler, arayüz neye benzer. Henüz yapılmamış sistemler için niyet ve açık sorular en sonda ayrı bir bölümde toplanmıştır. Sayısal ayarların çoğu `GameConfig.json` dosyasındadır; buradaki rakamlar o dosyanın bugünkü değerleridir.

## 1. Oyunun çerçevesi

SuperLig, 1–5 arkadaşın birlikte oynadığı, Football Manager tarzı bir menajerlik oyunudur. Kurgusal bir **Süper Lig** vardır: 20 takım, çift devreli lig (38 hafta), bir yerli kupa (FA Cup) ve iki Avrupa kupası (Champions League, Europa League; insanlar ilk sezon Europa League'de). İnsan menajerlerin kulüpleri hayalidir; ligin geri kalanı gerçek Avrupa kulüpleridir ve oyun başında kura ile seçilir. İki oyun türü vardır: **çevrimdışı** (tek menajer, Team 1, 19 gerçek kulübe karşı) ve **çevrimiçi** (2–5 menajer, her biri kendi bilgisayarında; biri host olur, diğerleri ona bağlanır). Beş insanla 15 gerçek kulüp ligde oynar; insan sayısı azaldıkça boş koltuklar gerçek kulüple dolar.

Oyun gün gün ilerler. Gün içinde herkes eş zamanlı hareket eder; herkes Continue deyince bir sonraki güne geçilir. Ağ katmanı §10'da anlatılır; aynı ekranda sırayla oynanan **sıcak koltuk** kipi de vardır (aynı bilgisayarda deneme için). Kayıt host'ta tutulur.

Oyun dili İngilizcedir (menüler, sütun başlıkları, mesajlar, tarih biçimi en-GB). Nitelik adları ve ülke adları da İngilizcedir. Bu tasarım belgesi, oyun günlüğü (`SuperLig.log`) ve kod yorumları Türkçedir. Özel adlar olduğu gibi kalır.

Teknoloji: Unity 6 ve UI Toolkit. Kod üç parçadır — `SuperLig.Core` (saf C#, netstandard2.1, Unity'den bağımsız çekirdek), `SuperLig.Console` (test ve veri araçları) ve Unity projesi `Unity/SuperLig` (Assets/SuperLig altında Scripts/Core kopyası, Scripts/Game, UI, Editor). Proje klasörü `D:\04 unity\SuperLig`, depo github.com/tulgayaran/SuperLig (özel). Eski BASIC portu genişletilmez; ondan yalnızca çekirdek–arayüz ayrımı fikri alınmıştır. Görünüm modern ve koyudur; retro ya da terminal görünümü yoktur.

## 2. Dünya kurulumu

### 2.1 Aday ligler ve güç grupları

Lige girebilecek kulüpler yedi ülkenin birinci liglerinden gelir: İngiltere, Almanya, İspanya, Fransa, İtalya, Hollanda, Portekiz (132 kulüp). Diğer tüm ligler ve kulüpler yalnızca transfer havuzudur; maç oynamazlar.

Bir kulübün gücü, **en iyi 11'inin ortalama OVR'ı**dır (Best11: 1 kaleci + en iyi 10 saha oyuncusu, mevki dengesine bakılmaz). Bu değere göre kulüpler üç gruba ayrılır: ÜST (Best11 ≥ 80), ORTA (75–79,9), ALT (< 75). Eşikler ayarlanabilir. Kadrosu 18'in altındaki kulüpler kuraya girmez; EA verisinde kadrosu eksik dört kulüp (Telstar, Tondela, Estrela Amadora, Alverca) bu yüzden dışarıda kalır.

### 2.2 Kura

Beş insanla kura her gruptan sırasıyla 6 / 6 / 3 kulüp çeker. İnsan azaldıkça boşalan koltuklar sırayla ÜST, ORTA, ALT, ÜST… grubuna bir kulüp ekleyerek dolar: 4 insan 7/6/3, 3 insan 7/7/3, 2 insan 7/7/4, 1 insan 8/7/4. Bir grupta aynı ülkeden en fazla 3 kulüp olabilir; aşılırsa o grup yeniden çekilir. Ülkeler arası eşitlik şartı yoktur.

Kura seed'e bağlıdır: aynı seed aynı ligi ve aynı fikstürü verir. Seed 0 her yeni oyunda rastgele üretilir; kullanılan seed günlüğe ve kayda yazılır. Torbalar, her deneme ve sonuç günlükte görünür.

### 2.3 Fikstür ve takvim

Fikstür daire (Berger) şablonuyla kurulur; takımlar seed ile koltuklara dizilir. Lig maçları pazar günleridir (ilk maç Ağustos ortası). Çift devreli; ikinci devre birincinin ev/deplasman aynasıdır, devre arası iki haftadır. Herkes 19 ev / 19 deplasman oynar, art arda en fazla iki ev ya da iki deplasman maçı gelir. İlk üç haftada insan–insan maçı yoktur; şablon bunu sağlayana kadar yeniden karıştırılır.

Takvimde sezon başı, transfer pencereleri — kuruluş sezonunda **yaz penceresi yoktur** (kadrolar draft'la kurulur; ilk pencere kış, 1 Ocak – 1 Şubat), sonraki sezonlarda yaz (sezon başı – 1 Eylül) ve kış —, 38 maç günü, Avrupa kupası maç günleri (§2.5), FA Cup tur günleri (§2.6) ve sezon sonu (son lig haftasından iki hafta sonra; arada FA Cup ve Avrupa finalleri) olayları vardır. Haftanın günleri sabittir ve çakışmaz: **lig pazar**, **Champions League salı**, **FA Cup çarşamba** (finali dahil), **Europa League perşembe**. Bir kulübün bütün rakipleri aynı gün oynar.

### 2.4 Lig kulüplerinin kadroları

Kuradaki gerçek kulüplerin kadroları EA verisinden gelir. Draft'ta insanların aldığı oyuncuların yerine **ikame** konur ve kadrosu 25'in altında kalan kulüpler havuzdan **takviye** alır; iki işlem de draft kapanışında tek seferde yapılır (ayrıntı §7.9). Lig kulüplerinin U21 kadroları dünya kurulurken oluşturulur (§8).

### 2.5 Avrupa kupaları

İki Avrupa kupası vardır ve ikisi de aynı biçimdedir: **Champions League** ve **Europa League**, 36'şar takım, **İsviçre usulü lig evresi** (2024'ten beri UEFA'nın kullandığı model). Kura draft kapanışında çekilir (insan kadroları belli olunca; güç sırası Best11'e göre). Bir kulüp aynı sezonda iki Avrupa kupasında birden oynamaz.

Katılım: **Champions League** ilk sezon Süper Lig dışındaki aday kulüplerden en güçlü 36'dır (yalnızca yapay zekâ); sonraki sezonlarda ligin **ilk 4**'ü girer, kalan yerler lig dışından en güçlülerle dolar. **Europa League**'e Süper Lig'den **4 kulüp** girer — sonraki sezonlarda ligin 5., 6., 7.'si ve FA Cup şampiyonu (kupa şampiyonu ligden zaten Avrupa'ya gittiyse — örneğin lig şampiyonuysa — yer 8.'ye geçer); ilk sezonda önceki sezon olmadığından bütün insan kulüpleri, kalan yerler ligin ORTA gruptaki yapay zekâ kulüplerinden rastgele (4 ve üstü insanla ligden başka kulüp alınmaz; 5 insanda beşi de girer). Kalan 32 (ya da 31) yer lig dışı havuzdan **güçlü : orta : zayıf = 7 : 6 : 3** oranıyla doldurulur — Champions League'e gidenler çıkarıldıktan sonra kalan havuz Best11'e göre üçe bölünür, 32 yer için 14 / 12 / 6 rastgele (kura oranıyla aynı; bazı rakipler zor, bazıları rahat). Bütün bu kurallar oyunda her turnuvanın RULES penceresinde yazılıdır (§11.11).

Lig evresi: 36 takım Best11'e göre 9'ar kişilik **4 torbaya** ayrılır; her takım her torbadan 2 rakiple (biri evinde, biri deplasmanda) toplam **8 maç** oynar, aynı rakiple iki kez karşılaşmaz, tek tablo. Eşleştirmede aynı ülkeden eşleşme en aza indirilir (200 deneme; sıfır garanti değildir). 144 maç 8 maç gününe dağıtılır; her maç gününde herkes tam bir kez oynar. Puan durumu: puan, averaj, atılan gol, güç sırası. Sonunda **1–8 doğrudan son 16**'ya, **9–24 play-off**'a (9–16 seri başı: 9 v 24, 10 v 23 … 16 v 17; rövanş seri başının evinde), **25–36 elenir**. Son 16'da ilk 8, play-off kazananlarıyla eşleşir (1. en düşük sıralı kazananla, 2. bir sonrakiyle …); çeyrek ve yarı finaller rövanşlı, final tek maç. Toplam skor eşitse uzatma/penaltı — maç motoru gelene kadar yazı-tura. Tur geçişleri maçlar oynandıkça kendiliğinden olur (`EuroCompetition.TryAdvance`); her tur kurulunca ilgili menajerlere gelen kutusuna mesaj düşer.

Takvim (sezon başı yılına göre, haftanın gününe çekilir — Champions League salı, Europa League perşembe): lig evresi 8 maç günü — Eylül ortası, Eylül sonu, Ekim, Kasım başı, Kasım sonu, Aralık, Ocak (iki) — play-off Şubat, son 16 Mart, çeyrek Nisan, yarı Nisan sonu/Mayıs başı, final Mayıs sonu (lig bittikten sonra). Insanların kupasının maç günleri takvim olayıdır ("Europa League — Matchday 3"). Maç sonuçları maç motoruyla gelir; bugün yapı, kura, fikstür, tablo ve tur mekaniği vardır (konsolda rastgele sonuçlarla final dahil denendi). Sonraki sezonlarda katılımın lig sırasına bağlanması, kupa gelirleri ve FA Cup formatı açık noktadır (§13).

### 2.6 FA Cup

Tek yerli kupa. **64 takım**: Süper Lig'in 20 kulübünün tamamı + lig dışı havuzdan 44. Ağırlık orta takımlardadır: havuz Best11'e göre üçe bölünür, üst üçte birden yalnızca **4** kulüp, kalan 40'ın **%70'i** (28) orta, **%30'u** (12) alt üçte birden rastgele. Format: **tek maç eleme** — 1. tur 64→32 (Ekim), 2. tur 32→16 (Aralık), 3. tur 16→8 (Şubat), çeyrek final 8→4 (Mart); **yarı final rövanşlı** (Nisan / Mayıs); **final tek maç**, son lig maçından sonraki ilk çarşamba. Bütün tur günleri **çarşamba**dır (herkes aynı gün oynar) ve Avrupa haftalarına denk gelmez. Her turun kurası bir önceki tur bitince çekilir (gerçek FA Cup gibi; ilk çekilen ev sahibi); tek maçta beraberlik uzatma ve penaltıya gider (maç motoru gelene kadar yazı-tura). Kura draft kapanışında çekilir; her menajere 1. tur rakibi gelen kutusuna düşer, sonraki turlarda kura ya da eleme mesajı gelir. Şampiyon bir sonraki sezon Europa League'e gider (§2.5). Bir kulüp Avrupa kupasında da FA Cup'ta da oynayabilir; iki Avrupa kupasında birden oynayamaz.

## 3. Veri

### 3.1 Kaynaklar ve dosyalar

Kimlik verisi EA FC 26'dan gelir (16.228 oyuncu, 45 lig, 644 kulüp): ad, yaş, kulüp, mevki, boy/kilo, ayak. Nitelikler FM23 veri setinden alınır; piyasa değerleri Transfermarkt'tan. `Data/` klasöründeki dosyalar:

| Dosya | Ne | Not |
|---|---|---|
| `EAFC26Men.csv` | Ham EA kaynağı (Kaggle): 16.228 satır, 59 sütun | Lisans/sponsor adları içerir ("Trendyol Süper Lig", "Bergamo Calcio"). Oyun bu dosyayı okumaz |
| `transfermarkt/` | Kaggle Transfermarkt ham dosyaları (`players.csv`, `player_valuations.csv`, `clubs.csv`) | Yüzlerce MB, depoya girmez. Eşleştirme bir kez yapıldı, sonuç `TM_Value` / `TM_Name` sütunlarına yazıldı |
| `isim_duzeltme.csv` | Ad düzeltme tablosu: `Tur` (Lig/Takim) · `EA_Ad` · `Gercek_Ad` · `Ulke` — 45 lig + 112 kulüp | Elle hazırlandı |
| `FC26_Oyuncular_Duzeltilmis.csv` | EA kimlik dosyası: ham dosyanın satırları + düzeltmeler ve türetilmiş sütunlar (137 sütun) | `csv-fm` aracının girdisi |
| `FM2023_players.csv` · `FM 2023_limited.csv` | FM23 verisi (Kaggle): 91.672 oyuncu, 47 görünür + 13 gizli nitelik (1–20); "limited" 8.452 oyuncu için CA/PA ve tam uyruk adı | Yalnızca `csv-fm` okur; depoya girmez |
| `FC26_Oyuncular_FM.csv` | **Oyunun okuduğu dosya**, temiz FM20 biçimi, 87 sütun | `csv-fm` üretir; Unity kopyası `StreamingAssets/` altında |
| `GameConfig.json` | Oyun ayarları: bütçe, draft, bilgi, pazarlık, scouting katsayıları | `Data/` ve `StreamingAssets/` kopyaları aynı tutulur; dosya yoksa varsayılanlarla yazılır, eksik alanlar varsayılanla eklenir |
| `Editor/Flags.zip` → `Resources/Flags/*.png` | 206 ülke bayrağı (48×36, flag-icons, MIT) | İlk açılışta otomatik çıkarılır; uyruk → kod eşlemesi `NationFlags.cs` |

Oyun dosyasının sütunları: `Format`=FM20; kimlik (ID, Name, Age, Nation, Position, Alternative positions, ayak, Weak foot, Skill moves, Height, Weight, play style, Country, League, LeagueKey, Team, EA_Team, EA_League, TM_Value, TM_Name); `OVR` (bizim hesap), `EA_OVR` (bilgi), `Potansiyel`, `CA_Yildiz`, `PA_Yildiz`; 42 nitelik ve 13 gizli nitelik (1–20); bilgi sütunları `FM_UID`, `FM_Match`, `FM_Age2023`, `FM_CA`, `FM_PA`, `FM_Shift`.

### 3.2 Ad ve lig düzeltmeleri

Kulüp ve lig adları `isim_duzeltme.csv` ile gerçek adlarına çevrilmiştir: 112 kulüp (Bergamo Calcio → Atalanta, Frankfurt → Eintracht Frankfurt, Athletic Club → Athletic Bilbao…) ve 36 lig (LALIGA EA SPORTS → La Liga, Serie A Enilive → Serie A…). EA'nın orijinal adları `EA_Team` ve `EA_League` sütunlarında saklanır.

Her lig için `Country` (ligin ülkesi, İngilizce) ve `LeagueKey` ("England - Premier League") eklenmiştir. Tekil anahtar gerekliydi çünkü aynı lig adı birden çok ülkede var ("Super League": İsviçre, Çin, Yunanistan; "Bundesliga": Almanya, Avusturya). Oyun ligleri ve kulüpleri bu anahtarla kurar; aday ligler de bu anahtarlarla yazılır.

### 3.3 FM23 birleştirmesi

Nitelikler EA'dan değil FM23'ten alınır, çünkü FM23 değerleri FM26'ya EA'dan dönüştürülen değerlerden çok daha yakındır (Mbappé kafa vuruşu FM'de 7, EA dönüşümünde 16 çıkıyordu; Çalhanoğlu tackling 11'e karşı 17). EA→1–20 dönüşümü sistematik olarak şişkindi (+1,2…+3,9) ve bazı niteliklerin FM ile korelasyonu sıfıra yakındı.

**Eşleştirme.** Ad normalize edilir (aksan ve büyük/küçük harf duyarsız), doğum yılı ±1 ile ve uyrukla eşlenir; ikinci geçişte soyad + doğum yılı + uyruk + ad baş harfi kullanılır; Transfermarkt adı ikinci anahtardır ("Vini Jr." → Vinícius Júnior). Sonuç: 10.594 tam, 489 bulanık eşleşme; 5.145 oyuncu (%32) eşleşmez — bunların çoğu FM23'te henüz olmayan gençlerdir (≤21 yaşta %59: Yamal, Cubarsí, Mastantuono…).

**Eşleşen olgun oyuncular** (2023'te ≥ 26 yaş) FM23'ün 42 görünür ve 13 gizli niteliğini doğrudan alır. 30 yaş üstü veteranlarda aradan geçen 2,5 yıl hesaba katılır: fiziksel nitelikler yaşa göre düşer (33+ −1, 35+ −2, 37+ −3); EA'nın bugünkü seviyesi daha düşükse fiziksel nitelikler tam, diğerleri yarım o kadar iner (en çok −4).

**Eşleşen gençlerde** (2023'te < 26) FM profili (hangi nitelik güçlü, hangisi zayıf) korunur, seviye bugünkü kalibre EA seviyesine kaydırılır: EA'da da olan 27 nitelik üzerinden mevki ağırlıklı ortalama farkı tüm görünür niteliklere eklenir (≤23 yaş tam, 24–25 yarım; −3…+6). 4.671 oyuncu, ortalama +0,4 (Wirtz +3, Kenan Yıldız +3, Bellingham +2). Gizli nitelikler kaydırılmaz.

**Eşleşmeyen oyuncularda** EA'nın 27 niteliği kantil eşlemeyle FM ölçeğine kalibre edilir (mevki grubu × nitelik; 4.964 olgun eşleşen çiftten öğrenildi; örneğin Jumping ortalaması 14,8'den 10,9'a iner ve dağılım FM'inkiyle aynı olur). EA'da olmayan 9 mental nitelik, 6 kaleci eki ve 13 gizli nitelik, eşleşen kümede öğrenilen ridge regresyonla üretilir (kalibre 27 nitelik + yaş + yaş² + boy + EA OVR + genç×OVR + mevki grubu; R² 0,10–0,55) ve artık σ×0,7 deterministik gürültü eklenir.

**Potansiyel.** FM PA'sı bilinen 4.204 oyuncuda PA → OVR doğrusal eşlemeyle (OVR ≈ 35 + 0,294·CA; negatif PA kodları orta değerle: −10 → 185, −95 → 175, −9 → 165…; en az OVR, en çok 96). Diğerlerinde yaşa göre büyüme formülü (§4.4).

Bilinen sınırlar: FM23'te olmayan genç yıldızların mentali regresyondan gelir (Cubarsí Ant 10 / Dec 10 → OVR 82 yerine 76); FM26'ya göre toplu ±1 ayarı ve elle düzeltme listesi ileride yapılacak. Rapor `Data/FM_Birlestirme_Raporu.md`'dedir; araç yeniden koşulursa aynı sonucu verir.

### 3.4 Nitelik seti

Nitelik seti FM'in setidir: **32 saha niteliği + 10 kaleci niteliği = 42 ham nitelik**, FM ölçeğinde 1–20. Oyun içinde 1–99 bant ortası (5v−2) saklanır ki gelişim ince adımlarla işlesin; ekranda 1–20 gösterilir. Yükleyici `Format` sütunundan FM20 biçimini tanır; eski EA düzeni (1–99) yedek olarak okunabilir.

FM'den ad farkları: Off the Ball → **Positioning**, First Touch → **Ball Control**, FM'in tek Passing'i → Short ve Long Passing (ikisi aynı değer; kalecide ekranda tek Passing satırı), FM'in Positioning'i → **GK Positioning**. EA'da olup FM'de olmayan Shot Power, Volleys, Curve, Reactions, Interceptions ve GK Diving alınmadı; FM'in Technique, Corners, Long Throws, Natural Fitness, Command of Area ve Rushing Out'u da alınmadı (ileride eklenebilir). Mevkiler FC kodlarıyladır (GK, RB, LB, CB, CDM, CM, CAM, RM, LM, RW, LW, ST, CF); alternatif mevkiler kullanılır.

| # | Nitelik | Kod | Oyuncu sayfası bloğu | Kaynak (FM23 kodu; eşleşmeyende EA sütunu kalibre) |
|---|---|---|---|---|
| 1 | Acceleration | `Acc` | Physical | FM `Acc` (EA Acceleration) |
| 2 | Sprint Speed | `Spr` | Physical | FM `Pac` (EA Sprint Speed) |
| 3 | Positioning | `Pos` | Mental | FM `OtB` (EA Positioning) |
| 4 | Finishing | `Fin` | Technical | FM `Fin` (EA Finishing) |
| 5 | Long Shots | `LSh` | Technical | FM `Lon` (EA Long Shots) |
| 6 | Penalties | `Pen` | Technical | FM `Pen` (EA Penalties) |
| 7 | Vision | `Vis` | Mental | FM `Vis` (EA Vision) |
| 8 | Crossing | `Cro` | Technical | FM `Cro` (EA Crossing) |
| 9 | Free Kick Accuracy | `FK` | Technical | FM `Fre` (EA Free Kick Accuracy) |
| 10 | Short Passing | `SPa` | Technical (kalecide Passing) | FM `Pas` (EA Short Passing) |
| 11 | Long Passing | `LPa` | Technical (kalecide Passing) | FM `Pas` (EA Long Passing) |
| 12 | Dribbling | `Dri` | Technical | FM `Dri` (EA Dribbling) |
| 13 | Agility | `Agi` | Physical | FM `Agi` (EA Agility) |
| 14 | Balance | `Bal` | Physical | FM `Bal` (EA Balance) |
| 15 | Ball Control | `BCt` | Technical | FM `Fir` (EA Ball Control) |
| 16 | Composure | `Com` | Mental | FM `Cmp` (EA Composure) |
| 17 | Heading | `Hea` | Technical | FM `Hea` (EA Heading Accuracy) |
| 18 | Marking | `Mar` | Technical | FM `Mar` (EA Def Awareness) |
| 19 | Tackling | `Tck` | Technical | FM `Tck` (EA Standing + Sliding ortalaması) |
| 20 | Jumping | `Jum` | Physical | FM `Jum` (EA Jumping) |
| 21 | Stamina | `Sta` | Physical | FM `Sta` (EA Stamina) |
| 22 | Strength | `Str` | Physical | FM `Str` (EA Strength) |
| 23 | Aggression | `Agg` | Mental | FM `Agg` (EA Aggression) |
| 24 | Anticipation | `Ant` | Mental | FM `Ant`; eşleşmeyende regresyon |
| 25 | Bravery | `Bra` | Mental | FM `Bra`; regresyon |
| 26 | Concentration | `Cnt` | Mental | FM `Cnt`; regresyon |
| 27 | Decisions | `Dec` | Mental | FM `Dec`; regresyon |
| 28 | Determination | `Det` | Mental | FM `Det`; regresyon |
| 29 | Flair | `Fla` | Mental | FM `Fla`; regresyon |
| 30 | Leadership | `Ldr` | Mental | FM `Ldr`; regresyon |
| 31 | Teamwork | `Tea` | Mental | FM `Tea`; regresyon |
| 32 | Work Rate | `Wor` | Mental | FM `Wor`; regresyon |
| 33 | GK Handling | `Han` | Goalkeeping | FM `Han` (EA GK Handling) |
| 34 | GK Kicking | `Kic` | Goalkeeping | FM `Kic` (EA GK Kicking) |
| 35 | GK Positioning | `GPo` | Goalkeeping | FM `Pos` (EA GK Positioning) |
| 36 | GK Reflexes | `Ref` | Goalkeeping | FM `Ref` (EA GK Reflexes) |
| 37 | Aerial Reach | `Aer` | Goalkeeping | FM `Aer`; regresyon |
| 38 | Communication | `Cmn` | Goalkeeping | FM `Com`; regresyon |
| 39 | Eccentricity | `Ecc` | Goalkeeping | FM `Ecc`; regresyon |
| 40 | One on Ones | `1v1` | Goalkeeping | FM `1v1`; regresyon |
| 41 | Punching | `Pun` | Goalkeeping | FM `Pun`; regresyon |
| 42 | Throwing | `Thr` | Goalkeeping | FM `Thr`; regresyon |

CSV'de her nitelik için `<ad>_20` sütunu vardır (42 adet). Kaleci ekleri saha oyuncusunda 1–5 arasındadır (FM'deki gibi düşük) ve kaleci OVR'ına girerler (Reflexes 16, Handling 14, Positioning 12, One on Ones 10, Aerial Reach 9…). Punching ve Eccentricity FM'de de eğilimdir: yüksek değer "daha çok yapar" demektir, kalite değil; ekranda yine aynı renk sınıflarıyla gösterilir.

### 3.5 Gizli nitelikler

FM'in 13 gizli niteliği oyundadır ve ekranda hiç görünmez: Consistency, Important Matches, Injury Proneness, Versatility, Dirtiness ve kişilik grubu Adaptability, Ambition, Controversy, Loyalty, Pressure, Professionalism, Sportsmanship, Temperament. Eşleşen oyuncularda FM23 değeri, eşleşmeyenlerde regresyon + deterministik gürültü. Menajer bunları oyuncunun davranışından ve ileride staff raporlarından sezer; FM'deki görünür kişilik tanımı (Model Professional, Ambitious, Balanced…) ileride bunlardan türetilecek.

Planlanan kullanım, her sistem yazılırken bağlanır: maç motoru — Consistency (maç maç dalgalanma), Important Matches (derbi, kupa, insan–insan maçı), Pressure (skor gerideyken); sakatlık — Injury Proneness; faul ve kart — Dirtiness, Temperament, Sportsmanship; mevki dışı oynama ve mevki antrenmanı — Versatility; transfer ve sözleşme — Loyalty, Ambition, Adaptability; gelişim ve antrenman — Professionalism, Ambition; basın ve moral — Controversy, Pressure, Temperament.

### 3.6 Yedek üretim formülleri

CSV'de ilgili sütun yoksa oyun kaleci eklerini ve gizli nitelikleri aşağıdaki formüllerle üretir (`csv-turet` aracı da bunları yazar). Bugünkü dosyada sütunlar dolu olduğu için bu formüller yalnızca yedektir.

Kaleci ekleri, EA GK nitelikleriyle aynı ölçekte (ortalama kaleci ≈ 63, en iyiler 85–95). Ara puanlar: `cScore = 40 + 0,6·Composure`, `pScore = 40 + 0,9·Long Passing`, `hScore = 65 + 1,8·(boy − 189)` (30…95), `ageScore = 35 + 3,5·(yaş − 18)` (35…90). Gürültü oyuncu id'sine bağlı deterministiktir; play style bonusları EA'nın kaleci etiketlerinden gelir ("+" sürümü daha büyük).

| Nitelik | Formül (1–99) | Play style bonusu | Gürültü |
|---|---|---|---|
| Aerial Reach | 0,50·GK Positioning + 0,20·GK Handling + 0,15·Jumping + 0,15·hScore | Cross Claimer / Far Reach +5 (+8) | ±4 |
| One on Ones | 0,45·GK Reflexes + 0,35·GK Positioning + 0,20·cScore | Rush Out +4 (+6) | ±4 |
| Throwing | 0,40·GK Kicking + 0,25·Strength + 0,35·pScore | Far Throw +6 (+9) | ±4 |
| Communication | 0,45·GK Positioning + 0,10·GK Handling + 0,20·cScore + 0,25·ageScore | — | ±8 |
| Punching (eğilim) | 50 − 0,5·(GK Handling − 63) | Deflector +18 (+22) | ±12 |
| Eccentricity (eğilim) | 40 − 0,3·(cScore − 63) | Footwork +8, Rush Out +10 (+14) | ±15 |

Gizli nitelikler için gürültü üçgen dağılımlıdır (iki zarın ortalaması: çoğu oyuncu ortada, uçlar seyrek). `comp` = Composure (kalecide 40 + 0,6·Composure).

| Gizli nitelik | Formül (1–99) | Gürültü | Not |
|---|---|---|---|
| Consistency | 45 + 0,3·(comp − 60) + 1,2·min(10, yaş − 22) | ±15 | Deneyimle artar |
| Important Matches | 45 + 0,3·(comp − 60) + 0,3·(OVR − 65) | ±15 | |
| Injury Proneness | 40 + 2,5·max(0, yaş − 28) | ±18 | Yüksek = sakatlanmaya yatkın |
| Versatility | alternatif mevki sayısı: 0 → 30, 1 → 50, 2 → 68, 3+ → 84 | ±8 | |
| Dirtiness | 30 + 0,5·(Aggression − 60) | ±15 | |
| Adaptability | 50 (+12 yabancı: uyruk ≠ ligin ülkesi) | ±18 | |
| Ambition | 50 + 1,5·(Potansiyel − OVR) | ±18 | Genç ve yüksek potansiyelli → hırslı |
| Controversy | 28 + 0,3·(Aggression − 60) | ±18 | |
| Loyalty | 52 | ±20 | Veride ipucu yok |
| Pressure | 45 + 0,5·(comp − 60) | ±15 | |
| Professionalism | 50 + 0,3·(OVR − 65) + 1,0·min(10, yaş − 24) | ±18 | |
| Sportsmanship | 58 − 0,4·(Aggression − 60) | ±18 | |
| Temperament | 55 − 0,4·(Aggression − 60) | ±18 | Yüksek = soğukkanlı |

### 3.7 Araçlar

`SuperLig.Console csv-fm [EA.csv] [FM2023_players.csv] ["FM 2023_limited.csv"] [hedef.csv]` FM23 birleştirmesini yapar, oyunun okuduğu `FC26_Oyuncular_FM.csv`'yi ve raporu üretir, OVR kalibrasyon tablosunu `GameConfig.json`'a yazar. Yıldız eşikleri ya da potansiyel formülü değişirse CSV'deki bilgi amaçlı CA/PA sütunlarını yenilemek için yeniden koşulur.

`SuperLig.Console csv-turet [kaynak.csv] [hedef.csv]` eski yoldur: türetilmiş tüm sütunları (potansiyel, yıldızlar, üretilen kaleci ve gizli nitelikler, `_20` sütunları) sabit seed 2026 ile yazar, mevcut değerleri korur — **yalnızca EA biçimindeki kaynak dosyaya** uygulanır; FM biçimindeki `FC26_Oyuncular_FM.csv`'ye uygulanırsa 1–20 sütunlarına 1–99 yazar ve dosyayı bozar.

**Mevki puanları (`Positions_FM` sütunu).** EA'nın dar mevki listesi (ana + 0–2 ikincil) FM'in kademeli mevki yeteneğine genişletilmiştir: her oyuncu için mevki → puan (1–20) sözlüğü, CSV'de `"CB:20;LB:17;CDM:13;RB:12;CM:7"` biçiminde. Ana mevki 20; EA'nın ikincil mevkileri 16–19 (**accomplished**). **Toplam mevki sayısı** (ana + ikincil + ekler; awkward sayılmaz) oyuncu başına bir dağılımdan çekilir: 2 → %8, 3 → %36, 4 → %34, 5 → %14, 6 → %6, 7 → %2 (`PositionRatingGen.TotalDist`; Versatility 15+ → +1, 6 ve altı → −1, sınır 2–7) — çoğu oyuncu 3–4 mevkide oynar, 5 az, 6 daha az, 7 çok azdır; ekler = toplam − EA'dan gelenler (EA 4 mevki verdiyse ek gelmeyebilir). Ekler oynadığı mevkilere komşu olanlardan 10–14 (**competent**; komşuluk §4.1), oyuncuların yarısında eklerden biri iki adım uzaktan 5–9 (**unconvincing**); puanı olmayan mevki **awkward** (2) sayılır; kaleci ek almaz. **Uygunluk kuralı:** mevkinin anahtar niteliklerinden (OVR ağırlığı olanlar — oyuncu sayfasında Highlight'ta çerçevelenenler) 2'den fazlası kırmızıysa (<10) o mevki ek olarak verilmez; stoper nitelikli bir oyuncu forvet almaz. Sonuç: zayıf oyuncuların (çoğu 1–2★, 1.950 saha oyuncusu) ek mevkisi kalmaz, yalnızca kendi ve EA'nın ikincil mevkilerini oynarlar. **Kanat tutarlılığı:** ek kanat mevkileri oyuncunun kendi kanadında kalır — kanadı, oynadığı (≥ 15) mevkilerin kanatları belirler; hiç kanadı olmayan orta oyuncuda tercih ayağı seçer (sol ayak → sol kanat). Böylece M (C) bir oyuncu M (L) competent iken AM (R) competent çıkmaz; ek kanat mevkileri aynı kanatta üst üste dizilir (sağ ayaklı Driussi: ST 20, CM 18, CAM 16, CDM 14, RW 10). Kanat oyuncusunun karşı kanattaki aynası (RM → LM) komşu adımında gelebilir (iki kanadı da oynar), ama iki adım uzaktan karşı kanat verilmez. CF ayrı mevki değildir: üreteç CF girdisi yazmaz, `PosRating(ST)` ve `PosRating(CF)` ikisinin büyüğünü verir (FM yazımında tek mevki "ST (C)"). Kayıt yüklenirken üretilmiş ek mevkiler (puan ≤ 14) uygunluk kuralından yeniden geçirilir; kural sonradan değişirse eski kayıtlar da düzelir (ana ve EA ikincil mevkilerine dokunulmaz). Üretim oyuncu id'si + seed ile deterministiktir. `SuperLig.Console mevki-yaz [kaynak.csv] [hedef.csv]` sütunu ekler/günceller ve **başka hiçbir sütuna dokunmaz** (var olan değerler korunur, elle düzenlenebilir; sonuna `yeniden` eklenirse hepsi baştan üretilir); sütun yoksa oyun dünya kurulurken aynı üretimi yapar. Bugünkü dosyada 16.228 oyuncu için sütun yazılmıştır: 16.228 natural, 17.041 accomplished, 10.280 competent, 2.239 unconvincing kayıt; saha oyuncularında toplam mevki dağılımı 1: %14 (uygunluk kuralına takılan zayıflar), 2: %19, 3: %31, 4: %25, 5: %8, 6: %2, 7: %1 (Salah: RM 20, RW 18, ST 12; Haaland: ST 20, CAM 14, LW 12, CM 8, LM 6; Iván Gómez: CM 20, CDM 19, CAM 16, RM 16 — EA'nın dört mevkisi, ek yok; Tom Ducrocq: CDM 20, CM 19 — kırmızıları çok, forvet almaz). Listelerdeki POSITION metni yalnızca ≥ 15 olanları yazar ("D (RLC), DM"); competent ve altı krokide görünür. Kayıt oyuncu başına sözlüğü tutar; kanat tutarlılığı kuralından önceki kayıtlar açılınca ek mevkiler aynı seed'le yeniden üretilir (CSV ile aynı sonuç; antrenmanla 20'ye çıkmış mevkiler korunur, öğrenilmiş mevkiler accomplished kalır), daha eski kayıtlarda sözlük yoksa üretilir.

`SuperLig.Console ara "kyl mba"` arama motorunu dener; `SuperLig.Console benzer <ad>` ikame algoritmasının en yakın 6 adayını listeler; `SuperLig.Console net [csv] [port]` ağ katmanını aynı süreçte host + 2 istemci ile dener (§10.2). Parametresiz çalıştırma tam bir oyun akışını (dünya kurulumu, draft, açık artırma, imza, scouting, kadro/taktik, kayıt) test eder ve günlüğü yazar.

## 4. Oyuncu değerlendirme

### 4.1 OVR gizlidir ve oyun içinde hesaplanır

Menajer oyuncunun OVR'ını hiçbir yerde görmez; FM'deki gibi oyuncuyu niteliklerinden anlar. OVR yalnızca arka planda kullanılır: kura grupları, U21 dengesi, AI kararları, piyasa değeri ve maaş. EA'nın altı kart özeti (PAC/SHO/PAS/DRI/DEF/PHY) de gösterilmez; formülleri kaynak veriyi anlamak için Ek A'da durur.

OVR bizim formülümüzdür, EA'nın OVR'ı kullanılmaz. Mevkiye göre ağırlıklı ortalama alınır (FM'in anahtar nitelikleri, mental dahil; ağırlık tablosu Ek A'da) ve çıkan ham puan bir **kalibrasyon tablosu** ile 0–99 aralığına oturtulur: 16.228 oyuncunun ham puan dağılımı kantil eşlemeyle EA'nın OVR dağılımına eşlenmiştir (`GameConfig.OvrCalibRaw/OvrCalibOvr`, 58 düğüm). Böylece bant eşikleri, yıldız tablosu, değer ve maaş modelleri EA ölçeğinde çalışmaya devam eder. EA OVR ile korelasyon 0,92–0,94, FM CA ile olgun oyuncularda 0,78. Son adımda kalibre OVR **EA OVR'a bağlanır**: EA'dan en çok ±2 sapabilir (`OvrEaClampDelta`; `csv-fm` kırpar, fark oyuncunun kişisel düzeltmesine yazılır, nitelikler değişmez). FM ağırlıkları ve genç kaydırması bazı oyuncuları EA'nın 3–6 üstüne taşıyordu (Sancet 84 → 88, Murillo 83 → 89) ve bant A'ya sızıyorlardı; şimdi 16.228 oyuncunun 4.738'i kırpılmış durumda, bant A 59 oyuncu, 5★ altı oyuncu. İlk sıralar: Valverde 91, Vini Jr. 91, Mbappé, Haaland, Vitinha, Wirtz, Rice 90. Bir oyuncunun başka mevkideki OVR'ı (`OvrAt`) aynı tabloyla o mevkinin ağırlıklarından hesaplanır; kaleciye saha mevkisi (ya da tersi) yazılırsa 25 düşülür.

**Mevkide güç ve aşinalık** (`Rating.PositionFit`). Bir oyuncunun başka bir mevkideki OVR'ı o mevkinin ağırlıklarıyla hesaplanır (`OvrAt`), sonra mevki puanına (§3, `Positions_FM`) göre düşülür: **ceza = yuvarla((20 − puan) × 0,8)** — natural 20 → 0, accomplished 17 → 2, competent 12 → 6, unconvincing 7 → 10, awkward 2 → 14; kaleci ↔ saha oyuncusu zaten −25. Kademeler: 20 natural · 15–19 accomplished · 10–14 competent · 5–9 unconvincing · 1–4 awkward. Komşuluk: CB–RB/LB/CDM, RB–LB (karşı bek), RB–RM, LB–LM, CDM–CM, CM–CAM/RM/LM, CAM–RW/LW/ST/CF, RM–RW, LM–LW, RM–LM, RW–LW, RW/LW–ST/CF, CF–ST. Sahadaki bir yer için oyuncunun yerin tercih mevkilerinden en yüksek OVR aldığı alınır (yerde en iyi bildiği rolü oynar); **yerdeki yıldız** bu OVR'ın yıldızıdır. Ağırlık tabloları mevkiden mevkiye farklı olduğundan bir oyuncu ikincil mevkisinde ana mevkisinden yüksek çıkabilir (Renato Veiga: D (C) 3★, DM 3½★; Haaland: AM (R) competent 3½★, D (C) awkward 1★) — oynanarak izlenecek. **Aşinalık yetenek değildir:** kademe yalnızca cezayı belirler (accomplished −1…−4), yıldızın büyük kısmı o mevkinin ağırlıklarıyla hesaplanan OVR'dan gelir. Iván Gómez (M (C) natural 71 → 2½★) DM'de accomplished 19 ile ham 74 − 1 = 73 → 2½★, AM (C)'de accomplished 16 ile ham 66 − 3 = 63 → 1½★: mevkiyi bilir ama hücum orta sahanın anahtar nitelikleri (Flair 7, Long Shots 9, Vision, Finishing) zayıftır — FM'de de natural olduğu mevkide zayıf oyuncu vardır. `SuperLig.Console mevki-bak <ad>` bir oyuncunun her mevki için puan, kademe, ham OVR, ceza, yerdeki OVR, yıldız ve kırmızı anahtar niteliklerini döker. Quick Pick mevkisi tutan adayları da yerdeki güce göre sıralar; mevkisi tutan oyuncu bulamadığı yere bu ölçüye göre en güçlüyü koyar.

**Kanat bek (WB L/R)** veri setinde ayrı mevki değildir, FM'deki gibi DM satırının kenarlarında yer alır ve **türetilir**: puan = yuvarla(0,6 × aynı kanattaki bek puanı + 0,4 × aynı kanattaki orta saha puanı). D (R) + M (R) natural bir oyuncu WB (R) natural (20), salt bek competent (13), salt kanat orta saha unconvincing (9), ikisi de yoksa awkward olur; kaleci hep awkward. Kanat bek yerindeki OVR bek ağırlıklarıyla hesaplanır ve bu türetilmiş puanın cezası düşülür; Tactics'teki WBL/WBR yerleri **yalnızca** bu ölçüyle değerlenir (tercih listesindeki bek/kanat mevkilerinin cezasız OVR'ı yarışmaz — yoksa salt kanat oyuncusu kusursuz kanat bek görünürdü). Oyuncu sayfasındaki kroki noktası, Tactics kartındaki yıldız ve Quick Pick aynı sayıyı görür. Bireysel antrenmanda kanat bek hedef değildir: bek ve kanat mevkileri çalışılınca kendiliğinden yükselir. (Platret D (R) 20 + M (R) 19 → WB (R) 20 natural; Petris D (R) 20, M (R) 2 → 13 competent; Yassine M (R) 20, D (R) 2 → 9 unconvincing.)

### 4.2 Nitelik ölçeği ve renkler

Ekranda nitelikler FM gibi 1–20'dir. İçeride 1–99 tutulur; çevirim `tavan(değer/5)`: 96–99 → 20, 91–95 → 19, … 1–5 → 1. Renk üç sabit sınıftır, geçiş yoktur: 16–20 parlak yeşil (#6EDE6E), 10–15 açık sarı (#FDD673), 1–9 kırmızı (#DC4533). Sayı ve değer çubuğu aynı renktedir.

### 4.3 Yetenek yıldızları (CA / PA)

OVR gizli kalır ama FM'deki gibi 1–5 yıldız (yarım adımlı) gösterilir: CA mevcut yetenek, PA potansiyel. Ölçek mutlaktır, kulübe ya da lige göre değişmez. Hiçbir yerde ½★ yoktur; en düşük yıldız 1★'dır.

Eşikler dörder OVR'lık eşit basamaklardır; her eşik yarım yıldız ekler: `<62: 1 · 62: 1½ · 66: 2 · 70: 2½ · 74: 3 · 78: 3½ · 82: 4 · 86: 4½ · 90+: 5`. Bu ölçekte ligin alt kademe kulüpleri (Rio Ave, NAC Breda gibi kadro OVR'ı 60–70 olanlar) 1½–2½★ görünür; 5★ yalnızca OVR ≥ 90 olan yedi oyuncudur. Dağılım (7 aday lig, 3.388 oyuncu): CA 1★ 227 · 1½★ 358 · 2★ 602 · 2½★ 848 · 3★ 657 · 3½★ 462 · 4★ 172 · 4½★ 55 · 5★ 7. Süper Lig'in 16 gerçek kulübünde (429 oyuncu): 1★ 28 · 1½★ 45 · 2★ 61 · 2½★ 74 · 3★ 88 · 3½★ 75 · 4★ 45 · 4½★ 9 · 5★ 4. Draft hedefleri (OVR 75–85) 3–4★'dır. PA aynı eşiklerle potansiyel OVR'dan hesaplanır ve CA'dan küçük olamaz.

### 4.4 Potansiyel ve PA belirsizliği

Potansiyel bir kez üretilip CSV'ye yazılmıştır (`Potansiyel` sütunu); herkes aynı potansiyelleri görür, seed'e bağlı değildir. FM PA'sı bilinen oyuncularda değer FM'den eşlenir (§3.3); diğerlerinde formül: potansiyel = OVR + yaşa göre büyüme (17: +12…20 · 18: +10…18 · 19: +8…16 · 20: +6…13 · 21: +5…11 · 22: +4…9 · 23: +3…7 · 24: +2…5 · 25: +1…3 · 26: +0…2 · 27+: 0), üst sınır 94, oyuncu id'sine bağlı deterministik. Gelişim motoru oyuncuyu bu potansiyele doğru ilerletecektir. Elle düzeltmek için CSV'deki sütun düzenlenir.

Gerçek PA yıldızı gösterilmez; menajer bir **alt–üst aralığı** görür: alt sınıra kadar mavi, alt–üst arası beyaz (bilinmeyen kısım). Aralık genişliği oyuncu başına rastgeledir (oyun seed'ine bağlı): ≤26 yaş ½–2★, 27–29 yaş 0–1★, 30+ kesin. Gerçek değer aralığın içinde rastgele bir yerdedir; alt sınır CA'dan küçük olamaz. Tavana çarpan aralık aşağı kaydırılır. Tam 5★ hiç gösterilmez: gerçek PA 5 olsa bile en fazla 4½ mavi + ½ beyaz görünür (CA'sı zaten 5 olan oyuncu hariç). Örnek: gerçek 4½★ → "★★★½ – ★★★★★". Tanınmayan oyuncularda bu aralık scouting bilgisine göre daha da genişler (§5).

### 4.5 Piyasa değeri

Para birimi €. Değer oyun başında hesaplanır, CSV'ye yazılmaz. Ekranda Squad'da VALUE sütunu, aramada Transfer Value, oyuncu sayfasında sözleşme kartında görünür.

Gerçek veri önceliklidir: Transfermarkt değeri (`TM_Value`, Haziran 2026) olan oyuncu o değeri alır. 16.228 oyuncunun 10.186'sı eşleşmiştir; yedi aday ligde oran %97. Transfermarkt'ın kaba basamakları yüzünden bir sürü oyuncu tam €1,5M olmasın diye değere oyuncu başına deterministik **±%6 esneme** uygulanır (€1,42M · €1,44M · €1,53M gibi). Eşleşmeyenler (Çin, Suudi, MLS, Arjantin gibi Transfermarkt setinde olmayan ligler) formülle değerlenir.

Formül Transfermarkt'a en küçük karelerle kalibre edilmiştir (tipik hata ×1,65): `Değer = €2,3M × 1,24^(OVR − 70) × yaş × mevki × (1 ± %10) × ValueScale`. Yaş çarpanı (25 yaş = 1,00): 17–18 ×4,0 · 19 ×2,85 · 20 ×2,45 · 21 ×1,95 · 22 ×1,55 · 23 ×1,35 · 24 ×1,20 · 26 ×0,89 · 27 ×0,78 · 28 ×0,66 · 29 ×0,56 · 30 ×0,44 · 31 ×0,34 · 32 ×0,27 · 33 ×0,21 · 34 ×0,14 · 35 ×0,11 · 36 ×0,08 · 37+ ×0,06. Mevki çarpanı: GK 1,00 · CB 1,37 · bek 1,27 · DM/CM 1,33 · AM 1,28 · RM/LM 1,22 · kanat 1,33 · ST 1,47. Ölçek olarak 25 yaşında bir orta saha için OVR 60 €0,3M · 70 €2,3M · 75 €6,7M · 80 €20M · 85 €58M · 90 €170M. Havuzda 13 oyuncu €100M'nin üstündedir (Haaland, Yamal ≈ €200M).

Yuvarlama bonservis adımıyla aynıdır: €10M altı €10K, €100M altı €100K, üstü €0,5M. Sezon içinde değer OVR ve yaş değiştikçe formülle güncellenecek; Transfermarkt değerli oyuncular da zamanla formüle kayacak (gelişim motoruyla birlikte).

Bütçe ölçeği: €500M'nin varsayılan %86,5'i (€432,5M) ile 25 kişilik kadro ortalama OVR ~78–79 olur (OVR 78 kadro ≈ €300M, OVR 80 ≈ €480M); kuradaki kulüplerin Best11'i 78–84. Zorluk `ValueScale` (0,5 → her şey yarı fiyat) ya da başlangıç bütçesiyle ayarlanır; oynayınca karar verilecek.

### 4.6 Maaş

Yıllık brüt maaş = €500K × 1,22^(OVR − 70) ± %8 (deterministik), alt sınır €100K. OVR bazlıdır: yaşlı oyuncunun değeri düşer, maaşı düşmez. Ölçek: OVR 60 → €0,07M · 65 → €0,18M · 70 → €0,5M · 75 → €1,35M · 80 → €3,65M · 85 → €9,9M · 88 → €18M · 90 → €27M/yıl (Haaland ve Salah gerçekte ~€21–23M). Sözleşme yıllık yazılır, ödeme aylıktır; ekranda yıllık gösterilir ("€3.65M p/a"; WAGE P/A sütunu, oyuncu sayfasında parantez içinde haftalık). Maaşlar transfer bütçesiyle aynı kasadan ödenir (§6.2).

## 5. Oyuncu bilgisi (scouting)

### 5.1 Tanınırlık derecesi

Her oyuncunun **herkese aynı görünen** bir tanınırlık derecesi vardır; bütçeden bağımsızdır, oyuncu + seed ile deterministik olarak belirlenir. Dört derece vardır: **full** (her şey kesin), **good**, **fair**, **vague**.

Bant A yıldızlarının (OVR ≥ 86, ~60 oyuncu) OVR sırasıyla en ünlü 30'u herkese tamdır; kalanlar seed'e göre karışık bir sırayla 15 good, 10 fair ve gerisi vague olur. Bant dışı oyuncularda paylar %11 full, %34 good, %40 fair, %15 vague'dir. 150 kişilik bir draft listesinde (bant A'nın ~60'ı + 90 diğer) bu yaklaşık 40 full (30'u ünlüler), 45 good, 45 fair, 20 vague eder.

### 5.2 Aralıklar ve nitelik sınıfları

Tam tanınmayan oyuncuda CA bir yıldız aralığı olarak, PA daha geniş bir aralıkla, nitelikler "11–15" gibi aralıklarla görünür (kesin değerle aynı font; çubuk alt sınıra kadar dolu). Aralık genişliği = belirsizlik çarpanı × azami genişlik. Çarpan bandın içinde doğrusaldır: good 0,25–0,45, fair 0,45–0,75, vague 0,75–1.

Nitelikler dört genişlik sınıfındadır: 1 = kesin (tek değer), 2 = dar (azaminin %30'u), 3 = orta (%65), 4 = azami; draft'ta azami 4 basamak olduğundan sınıflar 0 / 1 / 3 / 4 basamak eder. Oyuncunun temel sınıfı derecesinden gelir (good → 2, fair → 3, vague → 4) ve her nitelik ondan −2…+2 sınıf sapar (paylar %10 / %15 / %50 / %15 / %10; 1–4 dışına düşen pay sınır sınıfa eklenir). Sonuç: good oyuncuda niteliklerin %25'i kesin, %50 dar, %15 orta, %10 geniş; fair'de %10 / %15 / %50 / %25; vague'de %0 / %10 / %15 / %75. Sapma nitelik + oyuncu + seed ile deterministiktir; aynı oyuncu her menajere aynı görünür.

Azami genişlik draft boyunca herkese aynıdır (sabit seviye 3: CA 1★, PA +½★, nitelik 4 basamak). Oyun başlayınca kulübün **scout seviyesi** (1–5, scout bütçesinden) geçer: seviye 1'de CA 1,5★ / PA +1★ / nitelik 5 basamak, seviye 5'te CA 0,5★ / PA +0 / nitelik 3 basamak (vague 3, fair 2, good 1). Çok scout bütçesi ayıran sezon boyunca daha net görür.

Bilgi düzeyi oyuncu sayfasında COACH SUMMARY kartında, yıldızların sağında renkli bir rozetle gösterilir ("SCOUTING · GOOD": full yeşil, good açık yeşil, fair sarı, vague kırmızı; üzerine gelince aralık açıklaması).

### 5.3 Kulüp bilgisi: draft'ta ve sezonda

Kendi kadrosu (U21 dahil) ve imzalanan oyuncular her zaman tamdır. Draft'ta listeye eklemek ya da ön seçim yapmak veri açmaz; yalnızca **imza** açar. Tam tanımadan almak menajerin riskidir.

Draft kapanınca scout'ların sunduğu 150 kişilik liste kulübün **scout listesi** olur ve sezon boyunca aynı derecede görünür (good good kalır; yalnızca aralık genişlikleri kulübün scout seviyesine göre daralır). Listede olmayan herkes — bant A yıldızı da olsa, rakip kadroda ya da aramada da — **vague**'dir ve sabit draft genişliğinde görünür; scout bütçesi bunları daraltmaz. Bütçe farkı aralıkta değil, ileride scout raporlarının hızında ve sayısında olacaktır. Scouting sayfası bu listeyi gösterir (kendi kadro hariç; ad / mevki / bilgi derecesi filtreleri, INFO sütunu). **Bilgi derecesi her yerde aynı rozetle** gösterilir (`PlayerCols.KnowledgeTag`): büyük harf, renkli fon, sabit boy (58 × 18 px — VAGUE sığacak kadar, yazı ortalı) — FULL yeşil · SCOUTED mavi · GOOD açık yeşil · FAIR sarı · VAGUE kırmızı (beyaz yazı); listelerin INFO sütunu, oyuncu sayfasının COACH SUMMARY rozeti (görev sürerken mavi SCOUTING…), karşılaştırma başlığı ve seçicisi.

### 5.4 Scout görevi

Tam bilinmeyen bir oyuncunun sayfasında, POTENTIAL ABILITY satırının sağında iki düğme vardır: **SCOUT 1 WEEK** ve **SCOUT UNTIL FULL**. Düğmelerde fiyat ve süre yazmaz; ikisi de onay penceresinde ve ipucunda görünür.

Bir haftalık görev bilgiyi bir basamak yükseltir (vague → fair → good), en çok good'a çıkarır, tam bilgi vermez; oyuncu zaten good ise düğme görünmez. Ücret €10K, süre 7 gün (kesin). Tam görev her değeri kesinleştirir. Ücreti kalan basamağa göredir: vague €250K, fair €200K, good €150K (taban €100K + basamak başına €50K). Süresi bilinmezliğe göredir: vague ~2 ay (60 gün), fair ~1 ay (30), good ~2 hafta (14); gerçek süre ±1 hafta rastgele (oyuncu + gün + seed ile deterministik) ve ekranda yalnızca yaklaşık süre söylenir ("about 2 months — give or take a week").

Onay penceresi FM'deki gibidir (`UIShell.Confirm`: başlık, soru, kısa açıklama, Yes/No; Esc ya da dışarı tık = No): "Ask the scouting pool to scout X for a week / until he is fully scouted?" ve tek satır ücret + kasa ("Costs €10K from your cash (you have €…)") ve ne zaman ne geleceği. Görev sürerken kartta "SCOUTING…" yazar, rozet maviye döner, PA satırında "Scouting… · full report in about a month" ya da "due any day now" görünür; kesin gün yazmaz. Vade gelince gelen kutusuna rapor düşer ("Scout report: X — now known as GOOD"). Kısmi raporlar `Club.ScoutReports`'ta tutulur; görünen düzey = max(liste derecesi, rapor). Rapor oyuncuyu kamu listesine sokmaz. Ücret kasadan hemen düşer ve `Club.ScoutingSpent`'e yazılır; finans defteri gelince gider kalemi olarak görünecektir. Draft sürerken görev verilemez.

**Scout tahmini.** Tam rapor bitince oyuncu aralıkla değil **tek değerle** görünür, ama bu değerler gerçek değil, scout'un tahminidir (INFO: **scouted**; oyuncu sayfasında mavi "SCOUTING · SCOUTED" rozeti). Her niteliğin sapması kulübün scout seviyesine bağlıdır (1–20 ölçeğinde; `KnowScoutExactPct` / `KnowScoutOnePct`): seviye 5'te her nitelik tam; 4'te %80 tam, %20 ±1; 3'te %60 tam, %35 ±1, %5 ±2; 2'de %40 / %45 / %15; 1'de %25 tam, %50 ±1, %25 ±2 (tam sayı seviyeler arasında doğrusal). Sapma (kulüp, oyuncu, nitelik, seed) ile deterministiktir: sayfa her açılışta aynı görünür, iki kulüp aynı oyuncuyu farklı görebilir. CA yıldızı tahmini niteliklerden yeniden hesaplanır (nitelikler ne diyorsa CA odur), PA ise (100 − tam yüzdesi) olasılıkla ±½★ kaymış aralıktır. Kamu bilgisi (herkesin tam bildiği yıldızlar) ve draft'taki görünüm bundan etkilenmez; kısmi raporlar (good/fair) aralık olarak kalır. Oyuncu **imzalanınca** gerçek değerler açılır. Rapor mesajı bunu söyler ("your scouts' estimate … signing him reveals the real values").

### 5.5 Arama

Üst şeritte her zaman bir arama kutusu vardır (ad, Enter → sonuç sayfası: mevki, yaş, CA/PA aralığı, değer, kulüp, INFO). Arama motoru (`PlayerSearch`) aksan ve büyük/küçük harf duyarsızdır ("mbappe" → Mbappé, "gundogan" → Gündoğan, ı/i eş); boşlukla ayrılan her parça adın herhangi bir yerinde geçmelidir ("kyl mba"); sıralama isabet (kelime başı / tam eşleşme) ve sonra değere göredir. Draft sayfasındaki arama kutusu yazarken listeyi yerinde yeniler.

## 6. Sezon başı: bütçe

### 6.1 Dağılım

Oyunun en başında, draft'tan önce, her menajer herkese eşit verilen **€500M** başlangıç bütçesini beş slider ile dağıtır. En üstte **Transfer budget** vardır: tek kasa, bonservisler ve oyuncu maaşları sezon boyunca buradan ödenir. Altında dört yatırım kalemi vardır; her slider kendi alt–üst sınırında ve kalan para elverdiği kadar oynar, dağıtılmayan kalan onayda transfer bütçesine eklenir. Nakit rezervi ve ayrı maaş fonu yoktur (iki zarf arası aktarım hesabı oyunu gereksiz karmaşıklaştırıyordu). Dağılım sezonluktur; sonraki sezon başında yeniden yapılır.

| Kalem | Ne alır | Sınır (toplamın %'si; varsayılan) | Etkisi |
|---|---|---|---|
| **Tesisler** | Antrenman tesisi seviyesi (1–5) | €10M – €30M (%2–6; €20M) | Gelişim hızı, sakatlık riski, kondisyon toparlama; sezonluk bakım gideri |
| **Scouting** | Scout seviyesi 1–5 | €5M – €20M (%1–4; €12,5M) | Yalnızca belirsizlik: sezonda listedeki tanınmayan oyuncuların aralık genişliği; tam rapor sonrası scout tahmininin isabeti; ileride scout raporu hızı. Draft listesinin içeriğine etkisi YOKTUR (herkese aynı karışım) |
| **Coaching** | Coach kalitesi | €10M – €25M (%2–5; €17,5M) | Antrenman verimi |
| **U21** | U21 kadrosunun seviyesi | €5M – €30M (%1–6; €17,5M) | Draft kapanışında kurulan 25 kişilik U21'in seviyesi; gençlerin maaşı bu bütçeden |
| **Transfer budget** | Bonservis + maaşlar (tek kasa) | ≥ %10 (varsayılan %86,5 = €432,5M) | Draft, açık artırma, sezon içi transferler, aylık maaşlar |

Dört kalem en çok %21 eder; transfer kasası her durumda ≥ €395M kalır. Kalemler yüzdeyle kodlanmıştır; scout seviyesi yüzde üzerinden hesaplanır (alt sınır → seviye 1, varsayılan → 3, üst sınır → 5), mutlak € hiçbir yerde kullanılmaz. Kurulum ekranında her slider'ın altında yalnızca alt–üst sınır yazar ("€10M – €30M (2% – 6%)"); kalem açıklaması satırın ipucundadır. Slider adımı €0,5M; altta yığılmış renkli bir çubuk (dört kalem kendi renginde, dağıtılmayan gri, transfer yeşil) ve canlı "TRANSFER BUDGET: €X" görünür. Stad genişleme bu sezon yoktur; assistant manager bütçede değildir, ayrıca seçilecektir.

### 6.2 Tek kasa

Tesis, scout, coach ve U21 payı sezon başında kasadan çıkar; kalan transfer bütçesi kasadır. Bonservis ödenince kasa düşer; maaşlar her ay kadronun yıllık toplamının 1/12'si kadar düşer; gelirler (bilet, kombine, forma, sponsor — ileride) kasaya girer. Her imzada tek şart vardır: bonservis + oyuncunun sezon sonuna kadarki maaşı ≤ kasa − mevcut kadronun sezon sonuna kadarki maaş taahhüdü. Böylece kasa maaşları ödeyemeyecek duruma düşmez. Sezon sonu artan para yeni sezon bütçesine katılır. Home'daki Finance widget'ı WAGE BILL (kadro yıllık toplamı) ve alınan krediyi gösterir.

### 6.3 Kredi

Her menajer başlangıç bütçesinin en çok **%10'u** (€50M) kadar kredi alabilir. Kredi oyunun **her anında** FINANCES › Debt and Loans sayfasından alınır ve geri ödenir (§11.14); draft'ta her açık artırmadan önce de aynı soru sorulur (§7.4). İkisi aynı toplam limiti kullanır; alınan para anında kasaya (transfer bütçesine) girer, geri ödeme kasadan yapılır (anapara ve kasadaki para kadar). Faiz aylık **%0,5**'tir: her ayın 1'inde anapara üzerinden kasadan düşer, gelen kutusuna "Loan interest" mesajı gelir, günlüğe yazılır; kasa eksiye düşebilir. Kredi limiti ve faiz `GameConfig.json`'dadır (`LoanMaxPct`, `LoanInterestMonthlyPct`).

## 7. Kuruluş draft'ı

### 7.1 Akış

İnsan kulüpleri boş kadroyla başlar ve kadrolarını draft ile kurar. Akış şöyledir: her menajer önce **ön seçim** yapar, sonra scout'larının sunduğu **listeden** istek listesini tamamlar. Herkes gönderince birden çok listede olan oyuncular **açık artırmaya** çıkar; açık artırmadan önce herkese **kredi** sorulur. Açık artırmadan sonra listeler yeniden açılır ve bu döngü çakışma olmayan bir tura kadar sürer. Çakışma kalmayınca herkes listesinde kalan oyuncuları **doğrudan imzalar**; kapanışta lig kulüplerinin kadroları tamamlanır ve insan kulüplerinin U21 kadroları kurulur. Tek kişilik oyunda çakışma olmadığından açık artırma atlanır.

Draft açıkken menüde yalnızca o evrenin sayfası görünür (Draft · Auction · Signing); üst şeritteki CONTINUE düğmesi adıma göre "SUBMIT YOUR PICKS" / "SUBMIT YOUR DRAFT LIST" yazar ve gönderilmeden gün ilerlemez. Seçilen oyuncular gerçek kulüplerinden çıkar; kulüp ligdeyse yerine eşdeğer oyuncu konur (§7.9).

### 7.2 Ön seçim ve scout listesi

**Ön seçim.** Scout listesi gelmeden önce her menajer tüm havuzda arama yapıp en çok **10** oyuncuyu listesine alır (daha az ya da hiç de olabilir). Bulunan oyuncular kısmi bilgiyle görünür; eklemek veri açmaz. SUBMIT PICKS deyince scout listesi üretilir.

**Scout listesi.** Scout'lar her menajere **150** oyuncu sunar (`DraftListSize`). Bantlar OVR'a göredir: A ≥ 86, B 75–85, C 70–74, D 60–69. **Bant A herkese tam verilir** (en iyiler herkesin listesinde olsun, ~60 oyuncu); kalan ~90 yer B/C/D bantlarına **sabit** oranla paylaştırılır — B/C/D **34/33/33** (`DraftMix`; son bant yuvarlama kalanını alır, liste tam 150), **scout bütçesinden bağımsız** — bütçe yalnızca aralık belirsizliğine (§5, §6) etki eder. Her bantta mevki dengesi gözetilir (GK %10 · D %35 · M %35 · F %20) ve seçim seed'li rastgeledir (koltuğa göre farklı). Ön seçimler listeden çıkarılır, yerlerine aynı banttan başka oyuncu gelir (A bandındaki ön seçimin yeri B/C/D karışımına eklenir). U21 havuzuna düşenler (≤21 yaş ve OVR < 70) listeye girmez; lig kulüplerinin oyuncuları girer.

### 7.3 İstek listesi

Ön seçimler ve scout listesinden eklenenler birlikte **en az 20, en çok 30** oyuncu eder; en az **2 kaleci** gerekir. İkinci adımda liste dışından ekleme yoktur. Bütçe engel değildir: listenin toplam değeri + yıllık maaşı transfer bütçesini aşabilir (kaç oyuncuyla anlaşılacağı belli değildir), ekranda kırmızı "OVER BUDGET by €X" uyarısı görünür; bütçe imzada kesinleşir. Gönderilen liste değiştirilemez.

Draft sayfası tek tablodur: seçilenler en üstte sabit durur, altına ilk adımda arama sonuçları, ikinci adımda scout listesinin kalanı gelir. Arama kutusu (en az 2 harf, yazarken yenilenir) ilk adımda tüm havuzda, sonraki adımlarda yalnızca 150'lik listenin içinde arar. Mevki, fiyat aralığı, yaş aralığı filtreleri ve sütun sıralaması vardır. SOURCE sütunu kaynağı gösterir (own pick / picked / search / scouts); her satırda + ADD / − REMOVE, ad → oyuncu sayfası. Sağda özet paneli (sayı, ön seçim sayısı, kaleci, bonservis + yıllık maaş toplamı / transfer bütçesi, mevki dağılımı) ve SUBMIT. OVR bantları oyuncuya gösterilmez (test dönemindeki BAND sütunu ve bant filtresi kaldırıldı); başlık satırında scout bütçesi de yazmaz.

### 7.4 Açık artırma öncesi: kredi

Listeler gelip çakışma varsa açık artırma hemen başlamaz. "AUCTION AHEAD — ROUND n" sayfası çakışan oyunculardan **yalnızca menajerin kendi listesindekileri** gösterir (başkalarının arasındaki çakışma onu ilgilendirmez; sıra numarası açık artırma sırasıdır: oyuncu, mevki, yaş, uyruk, değer, maaş, kimler istiyor) ve sağda kredi sorusunu sorar: kasa, limit, alınan, kalan; tutar kutusu (€M) ve altında üç eşit kısayol düğmesi (%25 · %50 · MAX, tutarlarıyla); **TAKE THE LOAN** ya da **NO LOAN — CONTINUE**. Her menajer tek tek yanıtlar; herkes yanıtlayınca açık artırma açılır. Her açık artırmada yeniden sorulur, limit toplamdır (FINANCES'tan alınan kredilerle ortak, §6.3); limit dolduysa yalnızca CONTINUE görünür.

### 7.5 Açık artırma

Birden çok listede olan oyuncular **tek tek, değere göre** kürsüye çıkar ("AUCTION · PLAYER k OF N"). Açık usul ve sıralıdır: o oyuncuyla ilgilenen menajerler koltuk sırasıyla hamle yapar, ilk söz oyuncudan oyuncuya dönüşümlüdür. Sırası gelen ya **RAISE** der ya **PASS** (kesin). İlk teklif piyasa değeridir; en az artış **güncel teklifin %2**'si (teklif yükseldikçe adım da büyür), en az bir bonservis adımıdır (€10K / €100K / €0,5M). Kısayollar kutuyu doldurur: **+2%** (asgari artış; ilk teklifte MIN = piyasa değeri), +5%, +10%; teklif €10K'ya yuvarlanır. Elle yazılan tutar canlı denetlenir: asgarinin altındaysa kutu kırmızı olur ve RAISE kapanır (çekirdek de reddeder). Lider hamle yapmaz; beraberlik yoktur.

Lider dışında aktif kalmayınca oyuncu satılır: kazanan kendi teklifini öder, oyuncu kadroya geçer (3 yıllık sözleşmeyle), herkesin listesinden silinir. Kimse teklif vermezse oyuncu vazgeçilmiş sayılır ve tüm listelerden çıkar. Teklif + oyuncunun yıllık maaşı transfer bütçesini aşamaz. Ekranda kürsüdeki oyuncu kartı (CA/PA, değer, maaş, güncel teklif, lider, teklif geçmişi, kimlerin lead/pass/bid durumunda olduğu), altında sıra tablosu, sağda bütçe görünür. Sıcak koltukta her hamleden sonra devir perdesiyle sıradaki menajere geçilir; sonuçlar gelen kutusuna düşer.

### 7.6 Liste turları

Her açık artırmadan sonra herkesin listesi yeniden açılır: açık artırmada kaybedilenlerin yerine ya da plan değiştiği için ekleme yapılabilir. Sayfa "ROUND n: ADD MORE FROM YOUR SCOUTING LIST" başlığını alır; üstte önceki turdan çakışmasız kalan **onaylı liste** (bilgi amaçlı; bu turda da add/remove serbesttir, çıkarılan oyuncuyu başka menajer alabilir), altında scout listesinin kalanı (açık artırmada satılanlar ve bir insan kulübüne gidenler hariç; başka menajerin onaylı oyuncusu eklenebilir, o zaman çakışma doğar). Kurallar aynıdır: liste en çok 30, liste + kadrodaki açık artırma kazançları en az 20, en az 2 kaleci (kadrodakiler sayılır).

Herkes gönderince çakışanlar yeniden açık artırmaya çıkar (yine kredi sorusuyla) ve liste yeniden açılır. Çakışma olmayan turda imzaya geçilir. Listeyi değiştirmeden göndermek serbesttir; kimse değiştirmezse çakışma çıkmaz ve döngü biter. Tur sayısı için tavan 10'dur.

### 7.7 İmza

Açık artırmadan sonra pazarlık yoktur. Menajerin listesinde kalan oyuncular (hiçbiri başka menajerde değil) tabloda sıralanır; her satırda kulübün **açılış fiyatı** ve oyuncunun **açılış maaşı** vardır (deterministik: değerin %90–115'i, model maaşın %90–120'si; take it or leave it), **+ SIGN / − REMOVE** düğmesi (başta herkes seçilidir) ve **CONTRACT** açılır listesi (1–5 yıl, varsayılan 3; oyuncu itiraz etmez). Sağ panel seçili / gereken sayıyı, imza sonrası kadroyu, kaleci sayısını, bonservis + ilk yıl maaşı çubuğunu ve engelleri gösterir; **SIGN N PLAYERS** ile hepsi birden imzalanır.

Kurallar: kadro en az **20** olmalıdır (açık artırma kazançları sayılır; liste yetmiyorsa listenin tamamı; kasa yetmiyorsa en ucuzdan başlayarak sığan en çok oyuncu — liste evresinde bütçe aşımı serbest olduğundan menajer kilitlenmesin), en az 2 kaleci, Σ bonservis + Σ ilk yıl maaşı ≤ transfer bütçesi. İmzada bonservis kasadan düşer, maaş ve sözleşme bitişi oyuncuya yazılır (yıl + süre, Haziran; oyuncu sayfasında "contract until June 2029"); seçilmeyenler düşer. Herkes gönderince kapanışa geçilir.

### 7.8 Pazarlık (kodda, kapalı)

Doğrudan imzadan önce draft pazarlıkla bitiyordu; pazarlık ekranı ve kuralları kodda durur (`DraftDirectSigning = false` ile geri gelir) ve ileride transfer sisteminde kullanılacaktır. Özeti:

Konuşma açılınca kulüp fiyatını, oyuncunun menajeri maaşını masaya koyar ("THEIR TERMS": bonservis değerin %90–115'i, maaş model maaşın %90–120'si). Menajer bonservis + yıllık maaş teklif eder; yanıt anında gelir: kabul, karşı teklif ya da masadan kalkma. Şartı karşılayan teklif her zaman kabul edilir; "evet" diyen taraf fiyatını yükseltmez.

İki taraf da diretir: beklentinin altındaki her turda menajer ~%70, kulüp ~%25 olasılıkla aynı rakamı tekrarlar ("won't budge"); kalan turlarda menajer %2, kulüp %4 yumuşar, en az bir adım, ve hiçbir zaman açılış rakamının tabanının altına inmez (menajer ~%90, kulüp ~%85; tabana gelen taraf "final price" der). Yüzdelere her pazarlıkta ±5 sapma çekilir. Şanslı kabul: beklentinin altındaki ama absürt olmayan teklif %20'ye kadar olasılıkla yine kabul edilebilir; olasılık absürt eşiğine doğru sıfıra iner.

Sabır yalnızca oyuncunun menajerindedir ve görünür bir puandır (0–100; CALM / UNEASY / FUMING / GONE): maaşın beklentinin altında kaldığı her turda 100 / sabır türü (2–5, gizli) düşer; beklentiden uzaklaştıkça iki kata kadar hızlı, ısrarda (iyileşmeyen teklif) %50 ek ceza. Absürt maaş (beklentinin %70'inin altı) ikinci turdan itibaren menajeri dönmemek üzere kaldırır; ilk teklif ne olursa olsun konuşmayı bitirmez (sabır en az 25 kalır, uyarı gelir). Kulübün sabrı yoktur: istemediği bonservisi reddeder ve fiyatını tekrarlar; absürt bonservise o tur yumuşamaz.

Ekran: teklif satırı tek satırdır (Fee · Wage · TOTAL · USE TERMS/COUNTER · SEND OFFER · DROP; maaş kutusunda eksiz sayı 100 ve üstüyse bin sayılır, bonservis kutusunda eksiz = milyon); yanıt paneli iki sabit satırdır (durum etiketi + cümle; kulüp/oyuncu çipleri + tur bilgisi) ki alttaki hedef listesi hiç zıplamasın. Menajer istediği kadar imzalar, FINISH NEGOTIATIONS ile evreyi kapatır.

### 7.9 Kapanış: ikame ve takviye

Herkes imzayı bitirince ligdeki AI kulüpleri için iki adım işler (`SquadFiller`); insan kulüpleri kadrolarını kendileri kurmuştur, serbest oyuncular havuza girmez.

**İkame.** Lig kulübünden alınan her oyuncunun yerine, lig dışı bir kulüpten, aynı mevkiden ve nitelik profili ona en benzer oyuncu konur. Benzerlik 42 niteliğin ağırlıklı RMS uzaklığıdır: mevkinin OVR ağırlığındaki nitelikler daha ağırdır (w = 1 + ağırlık/2), diğer görünür nitelikler 1. Puan = uzaklık + 0,6·|ΔOVR| + 0,15·|Δyaş|; önce OVR ±3 / yaş ±6 ve aynı ana mevki aranır, bulunamazsa alternatif mevki → aynı sınıf → ±6/±10 → sınırsız. Tipik uzaklık 1,5–2,5 (Haaland → Isak/Osimhen, Rodri → Zubimendi/Tchouaméni). Lig dışı kulüpler ikame almaz.

**Takviye.** Kadrosu 25'in altında kalan lig kulüpleri lig dışı kulüplerden tamamlanır. Eksik mevki şablona göre seçilir (3 GK · 4 CB · 2 RB · 2 LB · 2 CDM · 3 CM · 2 CAM · 4 kanat · 3 ST; en büyük açığı olan sınıf, sınıf içinde en az kapsanan mevki; ana mevki 2, alternatif 1 puan), seviye kulübün yedek seviyesidir (OVR sıralı kadroda 12.–22. oyuncuların ortalaması; küçük kadroda −2), aday OVR'ı buna en yakın (önce ±3, sonra ±6), 20–32 yaş ve ana mevkisi tutan tercih edilir.

Ardından insan kulüplerinin U21 kadroları kurulur (§8), draft kapanır, gelen kutusuna özet (imzalar, harcama, kadro; 18'in altındaysa uyarı) ve bir basın haberi ("Clubs move quickly to replace your signings") düşer; gün ilerleyebilir. Draft transferleri `Draft.Transfers`'ta ikame kimliğiyle saklanır.

## 8. U21 / altyapı

U21 oyuncuları gerçek havuzdan gelir: yaş ≤ 21 ve OVR < 70. Yamal, Neves, Doué, Gavi, Cubarsí, Güler gibi hazır genç yıldızlar bu listeye girmez; onlar draft'ın konusudur. Havuzda ~2.500 aday vardır.

**İnsan kulüpleri.** Menajer seçmez; draft kapanışında (ikame ve takviyeden sonra) her insan kulübüne **25** genç otomatik kurulur, her mevkiye (A takımı takviyesiyle aynı şablon). Seviye U21 bütçesine bağlıdır: L = payın alt–üst sınır arasındaki konumu (0–1); hedef ortalama OVR = 62 + L·3 (yani 62 → 65), oyuncu başına ±3 rastgele; havuz OVR aralığı 58–69. Yıldız olarak kadro 1★–2★ arasında, ortalama ~1½★ çıkar. Potansiyel kotası vardır: her gencin gösterilen PA aralığının üst ucuna göre üç bant (yüksek ≥ 4★, orta 2½–3½★, düşük altı) ve kadro kesin sayılarla kurulur — yüksek bant payı %8 → %16, düşük %25 → %10 (pay alt → üst sınır), orta kalan; 25 gençte yüksek 2 → 4, düşük 6 → 2. Bir mevkiye ana havuzda aday kalmazsa yedek havuz (OVR 53–62) kullanılır; kaleci kıttır. Menajerler sırayla çeker, aynı oyuncu iki kulübe gitmez; seed ile deterministiktir.

**AI lig kulüpleri.** U21 kadroları dünya kurulurken, güçlüden zayıfa (Best11 sırası) oluşturulur: seviye L = Best11'in 74 → 84 arasındaki konumu (Real Madrid 86,9 → 1,00, Leverkusen 80,3 → 0,63, NAC Breda 68,6 → 0), kadro 25 → 30, OVR hedefi ve potansiyel kotası insanlarla aynı eşleme. Havuzun üst ucu sıralamada üstteki kulüplere gider, alttakiler doğal olarak zayıf kalır (Real Madrid ortalama OVR ~64–65 / 1,6★, Breda ~61 / 1,2★). Toplam ~480 genç lig kulüplerine dağılır. AI kulübünün U21'i puan tablosundan açılan kulüp sayfasında U21 sekmesinde görünür.

**Model.** Gençler `Club.YouthPlayerIds` listesindedir, A takımından ayrı: Best11'e, kadro sayısına, maaş faturasına ve transfer kasasına girmezler (maaşları U21 bütçesinden sayılır). Kendi gençlerimiz tam bilgiyle görünür. Ekran: Squad › U21 sekmesi; gelen kutusuna "U21 academy formed" (yaş aralığı, pay, en parlak 3 genç). Terfi, satış, U21 maçları ve sezon içi gelişim transfer ve maç sistemleriyle gelecektir.

## 9. Sezon sistemleri (planlanan)

Aşağıdaki sistemler henüz yazılmadı; burada niyet ve çerçeve vardır, ayrıntılar §13'teki açık noktalarda.

**Transfer ve AI.** Transfer sistemi FM gibi olacak: teklif, karşı teklif, kontrat görüşmesi, bonservis ve kiralık, pencere dönemleri. Pazarlık kuralları (§7.8) burada yeniden kullanılacak. AI kulüpler pazarda tam aktif olacak (ihtiyaç analizi, teklif, kadro yenileme). Transfer parası yıllık finansla orantılı olacak: başarı → gelir → transfer gücü.

**Kupalar.** Tek yerli kupa (FA Cup, §2.6: 64 takım, tek maç eleme, rövanşlı yarı final) ve iki Avrupa kupası (§2.5: Champions League yapay zekâ, Europa League insanlar + karışık rakipler; İsviçre usulü); ikinci yerli kupa (Carabao) çıkarıldı.

**Taktik.** Üç taktik yuvası, stil, mentalite ve aşinalık kodlandı (§11.8); roller ve talimatlar FM'e yakın olacak. Maç içi shout'lar var (Encourage, Demand More, Concentrate, Calm Down, Praise, Berate…); moral ve performansa anlık etki.

**Antrenman ve staff.** Antrenman FM'deki gibi gün gün takvimdir (§11.9): her günde sabah ve öğleden sonra seansı, sekiz seans türü, maç günü antrenman yok, hafta pazartesi dolmadan gün ilerlemez; bireysel antrenmanla oyuncu yeni mevki öğrenir ve bir niteliğini geliştirir (rol antrenmanı sonra). Teknik ekip için ayrı bir sayfa ve staff pazarı yoktur: kalite sezon başı bütçedeki tek kaleme (Coaching) bağlıdır ve otomatik kurulur; scout kalitesi de Scouting kalemiyle gelir. Coaching kalitesi ve tesis seviyesi, maç motoru ve gelişim sistemi gelince antrenman kazançlarının çarpanı olacaktır.

**Oyuncu psikolojisi.** Oyuncu morali, ayrılmak isteyen oyuncular (mutsuzluk + moral → transfer isteği), form ve maç ratingleri.

**Sakatlıklar** (`Sim.Injuries`, `Model.Injury`). Bugün işleyen kısım sezon başı sakatlıkları ve iyileşme takvimidir; maç içi ve antrenman sakatlıkları maç motoruyla gelir (Injury Proneness, Physical yoğunluğu, tesis seviyesi). Draft kapanıp kadrolar belli olunca her insan kulübünün A takımına **4–5 sakat** verilir: yarısı (yukarı yuvarlanır) **hafif** 4–6 hafta, **biri ağır** 2–3 ay, kalanlar **orta** 6–8 hafta; en çok bir kaleci; seed + kulüp id ile deterministik (ağda her kopya aynı). Sakatlanan oyuncular taktik kadrolarından düşer (Quick Pick sakatları zaten atlar) ve gelen kutusuna "Pre-season medical" mesajı düşer (adlar tıklanır; ilk turda Yeşilköy SK: Sergio Gómez bruised ribs, Joe Scally tight hamstring, Mac Allister hamstring tear, Renato Veiga damaged knee cartilage). Gerçek süre saklanır ama **hiç gösterilmez**: menajer yalnızca bir aralık görür ve aralık gün geçtikçe daralır. Aralık = sınıf penceresi (hafif 28–42 gün, orta 42–56, ağır 60–90) eksi geçen gün ile, kalan günün etrafındaki daralan pencerenin kesişimi; daralan pencerenin yarı genişliği u = u₀ × kalan / toplam (u₀ hafif 7, orta 7, ağır 15 gün), merkezi kalan + kayma (kayma = (tuz/100 − 0,5) × u, sakatlığa özgü sabit oran — aralığın ortası gerçek günü ele vermez). Gerçek gün her zaman aralığın içindedir. Yazım: alt sınır ≥ 60 gün → ay ("2–3 months"), üst sınır ≥ 21 → hafta ("4–6 weeks"), altı gün ("10–14 days"), ≤ 3 → "a few days". Örnek: 33 günlük hafif sakatlık — gün 0 "4–6 weeks", gün 12 "2–4 weeks", gün 18 "12–20 days", gün 24 "7–12 days", gün 30 "2–4 days". Sakatlanınca **kondisyon ve maç formu düşer**: kondisyon hafif 35–45, orta 25–35, ağır 15–25; maç formu hafif 30–40, orta 20–30, ağır 10–20 (Exhausted / Missing match fitness). Tedavi boyunca kondisyon günde +1 toparlar (en çok 75); maç formu maç oynamadan yerinde sayar. Her gün ilerleyişinde süresi dolan oyuncu iyileşir (kondisyon en az 70, maç formu düşük kalır — "missing match fitness" ile döner) ve mesaj düşer ("is fit again"). Kayıt sakatlığı (ad, ağırlık, başlangıç, gizli süre, tuz) ve "sezon başı sakatlıkları verildi" bayrağını tutar; bayrağı olmayan eski kayıt açılınca draft bitmişse sakatlıklar o gün bir kez verilir. Yapay zekâ kulüplerine sezon başı sakatlığı verilmez (maç motoruyla gelecek).

**Menajer.** Kovulma yoktur; insan menajerler oyun boyunca kulübünde kalır, yönetim beklentisi yalnızca başarı puanını ve güven göstergesini etkiler. Her sezon sonunda her insan menajer için yıllık başarı puanı hesaplanır; birkaç sezon sonunda kim kazandı bakılır.

**Primler.** Sezon başı genel bonus şeması ilan edilir ve bütçeden ödenir (şampiyonluk, kupa, ilk 4, UEFA turu, galibiyet primi). İsteğe bağlı maç başı özel prim önemli maçta motivasyon sağlar.

**Basın toplantısı.** Maç öncesi/sonrası, transfer, kontrat ve kriz anlarında basın toplantısı vardır; cevaplar oyuna etki eder. Soru ve etki veri tabanı yazılacak.

**Finans.** Para birimi €, gerçekçi değerler. Herkes eşit başlar. Gelirler: reklam, stad, kombine (başarıya bağlı), haftalık bilet, forma satışı. Giderler: maaşlar, scout görevi ücretleri, kredi faizi, tesis bakımı, primler. Transfer bütçesi yıllık finansla orantılı olacak.

**Maç motoru.** Tarif bekleniyor. Fikirler: 2D görünüm; diğer insan takımlarının maçını izleme imkânı.

## 10. Ağ ve kayıt

### 10.1 Model: host otoriter, kilit-adım

Oyun gün gün ilerler; gün içinde herkes eş zamanlı hareket eder, gün sonunda bütün menajerler Continue deyince bir sonraki güne geçilir (sıra tabanlı değil, senkron bariyer). Mimari **host otoriterdir** ve **kilit-adım (lockstep) çoğaltma** ile çalışır: çekirdek deterministiktir (aynı seed, aynı komutlar aynı sırada → aynı dünya), bu yüzden her uç dünyanın tam bir kopyasını tutar ve yalnızca komutlar dolaşır. İstemci bir komut gönderir (`Cmd`), host doğrular ve kendi kopyasında uygular; kabul edilen komutu sıra numarasıyla herkese — gönderen dahil — yayınlar (`Apply`), reddedileni yalnızca gönderene bildirir (`Reject`). Her uç aldığı Apply'ları sırayla kendi kopyasında çalıştırır. Host'un kendi komutları doğrudan uygulanır ve aynı yolla yayınlanır. Komutun koltuğunu host atar: istemci başka koltuk yazsa da komut kendi koltuğuna işlenir.

Her Apply'da host'un **durum özeti** (hash: takvim, Süper Lig kulüplerinin kasaları/kadroları/taktikleri, draft evresi, hazır ve kurulum bayrakları) da gider; istemci kendi kopyasının özetiyle karşılaştırır, tutmazsa ya da sıra numarası atlarsa host'tan yeni anlık görüntü ister (`Resync`). Böylece bir kopya sessizce ayrışırsa hemen düzelir. Maç simülasyonu ve günlük işleyiciler de her kopyada aynı şekilde koşar; determinizm için `world.Players` ve `world.Clubs` her zaman id sırasıyla dolaşılır (CSV'den kurulan dünya ile anlık görüntüden kurulan dünya aynı sırada olsun diye) ve rastgelelik seed'den türetilen yerel üreteçlerle yapılır.

Katılım: istemci `Hello` (protokol sürümü, menajer adı, kalıcı kimlik belirteci) gönderir; host bir koltuk verir (host 0; istemciler dolu koltuklara katılım sırasıyla 1, 2, …; aynı belirteçle geri gelen eski koltuğunu alır) ve `Welcome` yollar: koltuk, sıra numarası, `GameConfig` (JSON — istemci host'un ayarlarını kullanır), tam anlık görüntü (kayıt dosyasının aynısı, ~1,3 MB) ve lobi. Yer yoksa ya da sürüm tutmuyorsa `Refuse`. Kopan oyuncu yeniden bağlanınca aynı belirteçle koltuğunu ve güncel anlık görüntüyü alır; host kayıt yükleyince de herkese yeni anlık görüntü gider. Host kopunca istemciler bekler; oyun host'un kaydından sürer.

İstemcide komut gönderimi **beklemelidir**: arayüz komutu verir, host'un yankısı (Apply) ya da reddi (Reject) gelene kadar bekler (10 sn zaman aşımı), sonucu eskisi gibi anında görür. Beklerken diğer paketler de işlenir. Uzaktan gelen komutlar uygulanınca arayüz bir sonraki karede yenilenir; draft evresi ya da açık artırma sırası değiştiyse açılış sayfasına dönülür ve kısa bir uyarı çıkar ("The auction has started", "Auction: your turn").

### 10.2 Taşıma katmanı

Taşıma katmanı soyuttur (`INetTransport`: eş numaralı, sıralı, güvenilir, çerçeveli bayt paketleri; olaylar arka planda kuyruğa girer, ana iş parçacığında dağıtılır). Bugünkü gerçekleştirme **TCP**'dir: host bir portta dinler (varsayılan 7777), her çerçeve 4 bayt uzunluk + veri, Nagle kapalı. Aynı ağda (LAN) host'un yerel adresi yeter; internet üzerinden üç yol vardır — host'un yönlendiricisinde TCP 7777 portunu iletmek, bir VPN (Radmin VPN, ZeroTier, Tailscale) kurup onun adresini vermek ya da ileride aynı arayüzle eklenecek Unity Relay (kod ile katılım, NAT derdi yok). Ayrı sunucu programı yoktur; host'un kendi oyunu sunucudur.

Ağ katmanı çekirdektedir (`SuperLig.Core/Net`: `CommandCodec` — her komut türünün ikili kodlaması, `NetProtocol`, `Transport`, `NetHost`, `NetClient`) ve Unity olmadan denenir: `SuperLig.Console net` aynı süreçte host + 2 TCP istemci açar; katılım, dolu oyun reddi, kurulum komutları, red yolu, kurulumun kapanıp draft'ın üç kopyada aynı açılması, ön seçim, kopma + aynı belirteçle dönüş, taktik komutu, kayıt yükleyip yeniden dağıtma — her adımda üç kopyanın durum özeti karşılaştırılır. Yeni bir komut türü eklenince `CommandCodec`'e de eklenir; eksikse kodlama hata verir.

### 10.3 Kurulum, lobi ve sıcak koltuk

Çevrimiçi oyunda her menajer **kendi kurulumunu kendi makinesinde** yapar: kimlik ve bütçe komut olarak gider (`SetupClub`, `SetBudget`, `SetupDone`). Sıra herkes için aynıdır: **kimlik → lobi → bütçe → lobi**. Host oyunu kurar (kaç menajer), kimliğini (ad, kulüp, renkler) girer, port dinlemeye başlar ve **lobiye** düşer; kimlik hemen gider ki lobi kulüp adını göstersin. Ekranda kendi yerel adresleri ve port, koltuk listesi (ad, kulüp, bağlı değil / bütçe… / hazır). Diğerleri JOIN ONLINE GAME ile ad ve adres girip bağlanır, anlık görüntüyü alır, kimliğini girip lobiye gelir. **Bütçe herkes bağlanmadan sorulmaz — host'a da.** Bütün koltuklar bağlanınca lobide "Everyone is here — set your budget" yazar, bütçe sayfası bir kez kendiliğinden açılır (geri dönülürse lobideki SET YOUR BUDGET düğmesiyle); CONFIRM — READY bütçeyi ve "tamam"ı gönderir, menajer lobiye döner. Bütün koltuklar hazır olunca çekirdek karşılama mesajlarını atar, draft'ı açar ve herkeste oyun ekranı açılır. Kurulum sırasında kopan oyuncu yeniden bağlanınca kaldığı yerden sürer (kurulumu gönderilmişse doğrudan lobi); oyun başladıktan sonra bağlanan doğrudan oyuna girer.

Üst şeritte bir ağ göstergesi vardır: host'ta "HOST · bağlı/toplam", istemcide ONLINE / OFFLINE; hazır noktaları bağlı olmayan koltuğu kırmızı çerçeveyle gösterir. Bağlantı kopunca istemciye "Reconnect" penceresi çıkar. Kaydetme ve yükleme host'tadır (istemcide düğmeler kapalı); host oyun içinde kayıt yükleyince bağlı herkese yeni anlık görüntü gider. Ana menüden çevrimiçi bir kayıt açılınca sorulur: ağda host olarak sürdür (diğerleri JOIN ile gelir) ya da sıcak koltuk.

**Sıcak koltuk** ağsız çok menajerli kiptir (kaç menajer ekranındaki HOT SEAT anahtarı): menajerler aynı ekranda sırayla oynar; sıradaki menajer kendi kulübünü görür, Continue deyince araya devir perdesi girer (kulüp rozeti ve rengi, "X — it's your turn", tarih; tuşla kalkar) ve sıra sonrakine geçer; herkes Continue deyince gün ilerler. Draft'ta evre ilerleyince perde otomatik gelir: açık artırma varsa sırası kimdeyse ona, yoksa koltuk sırasına göre ilk bitirmemiş menajere. Ağlı oyunda devir yoktur; aynı yerlerde "WAITING FOR X…" görünür.

### 10.4 Kayıt

Kayıt **tam kayıttır**: seed'den yeniden kurma yoktur, CSV ya da GameConfig değişse de kayıt aynı kalır. Biçim ikili + gzip, uzantı `.slsave`: başlık, ayarlar, takvim ve olaylar, tüm kulüpler (kimlik, bütçe, kasa, kredi, kadro, U21, tanınan/red/scout listeleri, raporlar, üç taktik yuvası), tüm oyuncular (42 nitelik, 13 gizli, kulüp, potansiyel, PA aralığı, değer, maaş, sözleşme bitişi, istatistikler, bireysel antrenman hedefi ve odağı), fikstür, draft'ın tamamı ve oturum (koltuklar, kurulum ve hazır bayrakları, kurulum raporu, gelen kutuları). Ağdaki anlık görüntü de aynı baytlardır. ~1,3 MB; yazma bir saniyenin altında, okuma ~0,2 s. Kayıtlar **adlıdır**: SAVE düğmesi ad sorar (varsayılan: yüklenen dosyanın adı ya da "Kulüp – tarih"; aynı ad varsa üzerine yazma onayı), dosya `saves/<ad>.slsave` (Unity persistentDataPath). LOAD — oyun içinde ve ana menüde — kayıt listesini açar: ad, kulüp · menajer, oyun tarihi, Offline / Online (kaç menajer), kayıt zamanı; LOAD ve DELETE düğmeleri. Üst şeritteki QUIT düğmesi onay sorar (kaydedilmemiş ilerleme kaybolur; host ise diğerlerinin kopacağı notu) ve oyundan çıkar. Biçim değişince eski dosyalar için okuma dallanır; büyük değişikliklerde eski kayıtlar yeni oyun gerektirir.

## 11. Arayüz

### 11.1 Açılış ve kurulum

Açılış ekranı ve müziği **şimdilik kapalıdır** (`GameBootstrap.IntroEnabled` / `IntroMusicEnabled` kod sabitleri, Inspector'da değil; sahnede kayıtlı değerler kod varsayılanını ezdiğinden alanlar kaldırıldı) — oyun doğrudan ana menüyle açılır; ekran kodda durur, sabitler true yapılınca döner. Açıkken: oyun açılınca tam ekran koyu bir katman gelir: ekranda süzülüp kenardan seken 12 top, ortada küçükten büyüğe yavaşça (6 sn) büyüyen **SÜPER LİG** yazısı, altında FOOTBALL MANAGER, sonra "by Tulga Yaran" ve CONTRIBUTORS başlığıyla (isimlerle aynı boyda, kalın, geniş harf aralığı) Mehmet Atay · Tunç Badur · Günhan Kantar. Dünya bu sırada arka planda kurulur ("PREPARING THE WORLD…"); hazır olunca yanıp sönen PRESS ANY KEY görünür. Müzik `StreamingAssets/start.mp3`'ten çalar ve kurulum ekranları boyunca sürer, kabuk açılınca söner. Geliştirme için `GameBootstrap.skipIntro`.

Kurulum akışı: **ana menü** — LOAD GAME (kayıt listesi) · START OFFLINE GAME (tek menajer, Team 1, 19 gerçek kulüp; sayı sorulmaz) · START ONLINE GAME (host: kaç menajer, 2–5; HOT SEAT anahtarı) · JOIN ONLINE GAME (istemci: menajer adı ve host adresi, `ip` ya da `ip:port`; son kullanılanlar hatırlanır). Kimlik ekranı: menajer adı, kulüp adı, 3 harfli kısa ad, **hazır amblem seçimi** (`StreamingAssets/Badges` klasöründeki bütün PNG'ler; bugün 30 özgün tasarım — kalkan, daire, altıgen, baklava; şerit, yıldız, şevron, dalga, hilal, çapa, kule, pusula, çam ormanı, deniz feneri, çapraz kılıç, yonca, güneş ve deniz, top, kar tanesi, trident, tapınak…; Fenerbahçe ve Galatasaray renk çiftleri — sarı-lacivert, sarı-kırmızı — bilerek yok — NONE ile renkli harf rozeti; seçilince renkler amblemin varsayılan çiftine döner, sonradan değiştirilebilir ve **amblem seçilen renklerle boyanır** (§11.2); başka menajerin aldığı amblem soluk ve kapalı, ağda iki menajer aynı anda aynısını seçerse host ilk geleni kabul eder, ötekine "already taken" mesajıyla yeniden seçtirir; sıcak koltukta önceki menajerinki alınamaz), rozet önizlemesi, birincil/ikincil renk, isteğe bağlı stad adı; ardından bütçe dağılımı (§6.1). Çevrimdışı ve sıcak koltukta her menajer sırayla girer, "Preparing the world…" ve kabuk (sıcak koltukta devir perdesiyle ilk menajerden). Host ve istemci yalnızca kendi kimliğini girer ve lobiye geçer; bütçe herkes bağlanınca sorulur (§10.3); herkes hazır olunca kabuk açılır. Kulüp renkleri üst şeritteki rozette görünür. Geliştirme için `GameBootstrap.skipSetup` ve `devHumanCount`.

### 11.2 Genel ilkeler

Yerleşim FM gibidir: solda menü, sağda seçilen bölümün içeriği, üstte kulüp / tarih / Continue şeridi. Sayfa gezinmesi: menü sayfaları ve menü dışı sayfalar (oyuncu detayı, kulüp kadrosu; ileride maç) `Open` ile açılır, ‹ ile geri dönülür (sayfa geçmişi). Oyuncu adı her listede, takım adı puan tablolarında tıklanabilir.

Ölçek sabit piksel modudur: Windows DPI ölçeği (1080p %100 → 1,0, 4K %150 → 1,5) × 1,15 (`uiScaleBoost`); pencere 1600 mantıksal pikselden darsa sığacak kadar küçülür; `uiScale` elle hepsini ezer. Build Fullscreen Window, Run In Background açık, pencere yeniden boyutlandırılabilir. Joystick/gamepad ekseninden gelen yön olayları UI'da engellenir (uçuş donanımı takılıyken merkeze oturmayan eksen listelerde seçimi kaydırıyordu).

**Kulüp amblemleri.** `StreamingAssets/Logos/<slug>.png` (slug = kulüp adının sadeleştirilmiş hali: aksan yok, küçük harf, harf-rakam dışı karakterler "-"; "FC Bayern München" → `fc-bayern-munchen`, "Beşiktaş" → `besiktas`). Kaynak: luukhopman/football-logos deposu (25 Avrupa ligi, 139×181 şeffaf PNG); `Data/Logos.zip` ve `Data/logos-map.csv` (kulüp → dosya → kaynak) eşlemeyi tutar — oyunda oynanan yedi ligin 132 kulübünün hepsi, toplam 329 kulüp eşleşti; lig dışı havuzun diğer kulüpleri (İngiltere alt ligleri, Amerika, Asya…) amblemsizdir. İnsan kulüpleri kurulumda `StreamingAssets/Badges/` klasöründeki hazır amblemlerden birini seçer (`Club.BadgeId` = dosya adı; kayıt ve ağda taşınır, iki insan kulübünde aynı amblem olamaz). Amblem dosyaları tasarımın **varsayılan renkleriyle** boyanmış normal PNG'lerdir (klasörde bakınca amblem görünür); oyun ambleme kulübün seçtiği renkleri **çalışma anında** yeniden boyar (`Crests.Texture(id, primary, secondary)`): her piksel tasarımın varsayılan üçlüsüne — birincil, ikincil, vurgu (birincil koyuysa beyaz, açıksa siyah) — en küçük karelerle ağırlıklara ayrıştırılır (kenar yumuşatması ve saydam katmanlar ara ağırlık olur) ve aynı ağırlıklarla yeni renkler toplanır; kimlik + renk çifti başına önbellek. Menajer rengi değiştirince amblem üst şeritte, listelerde ve her yerde o renklere döner; kayıtta yalnızca amblem kimliği ve iki renk durur. Seçim ızgarası tasarımları varsayılan renkleriyle gösterir, büyük önizleme seçili renklerle. 30 tasarım `Data/Badges/gen.py` ile üretilir (SVG, cairosvg → 256 px PNG; `crests.json` ad ve varsayılan çiftleri, `badges-preview.png` önizleme — alt satırda başka renklerle boyanmış örnekler); gömülü tablo (`ClubLogos.cs`) aynı listeyi taşır. Klasör **taranır**: oraya konan her PNG listeye girer, dosya silinince çıkar; ad ve varsayılan çift klasördeki isteğe bağlı `badges.csv`'den (`id,name,primary,secondary`), yoksa gömülü tablodan; ikisinde de yoksa ad dosya adından ("crest31" → "Crest 31") gelir ve amblem olduğu gibi gösterilir (renk çifti bilinmeden boyanamaz, seçilince kulüp renklerine dokunmaz). Kayıttaki amblem dosyası kaldırılmışsa kulüp harf rozetine düşer. Dosyası olmayan kulüp — amblem seçmeyen insan kulüpleri dahil — kulüp renkleriyle yuvarlak harf rozeti alır; insan kulübü gerçek bir kulübün adını taşırsa ya da Logos klasörüne kendi PNG'sini koyarsa onun amblemi görünür. Amblemler üst şeritte (34 px), devir perdesinde (128), kulüp sayfası başlığında (90), oyuncu sayfası başlığında (72; aynı kartta uyruk bayrağı da 42×32, listelerdekinin bir buçuk katı), puan tablolarında ve fikstürün rakip sütununda (24, adın solunda; puan tablosu satırları 27 px), turnuva sayfasının eşleşme ve maç satırlarında (26; satır 30 px), Home'daki sıradaki maçta (40), antrenman takviminin maç hücresinde (30) görünür; dokular bir kez okunup önbellekte kalır (`ClubLogos`).

Tablolar `MultiColumnListView`'dur. Başlık satırı 28 px ve dikey ortalıdır; her sütunun başlığı kendi etiketimizdir (`.hdr-cell`): sayı, yıldız ve rozet sütunlarında ortalı, metin sütunlarında hücreyle aynı 6 px sol iç boşluk; sıralama oku korunur. Kaydırma çubukları incedir: ok düğmeleri gizli, 8 px ray, 6 px yarı saydam tutamaç. Tablo içi açılır listeler (imza sayfasındaki CONTRACT) 112 px sütunda, metin elemanı en az 60 px ve büzülmez. Açılır listelerin açılan penceresi koyu fondadır, kaydırma çubuğu göstermez ve en az 320 px geniştir (alan dar olsa da); bu pencere panelin köküne eklendiği için biçem sayfası (`MainShell.uss`) panelin köküne de yüklenir (`UIShell.ApplyStylesToPanelRoot`), çubuklar ve genişlik ise pencere açılınca kodla düzeltilir (`UIShell.FixDropdownMenu`).

### 11.3 Sol ana menü

FM2025'in menüsünden Squad Planner, Dynamics, Data Hub, Medical Centre, Club Info, Club Vision, Dev. Centre ve Staff alınmadı (teknik ekip bütçedeki tek kaleme bağlı, otomatik). İşaretler: **[+]** alınacak · **[-]** çıkarılacak · **[~]** değişerek alınacak · **[?]** karar bekliyor.

| Menü | Durum | Not |
|---|---|---|
| Home | [+] | |
| Inbox | [+] | |
| Squad | [+] | |
| Tactics | [+] | 3 taktik yuvası (stil, mentalite, aşinalık), diziliş + kadro seçimi (saha 24 yer); talimatlar/roller sonra |
| Training | [+] | Gün gün takvim (AM/PM hücreleri, sekiz seans, boş hücreler, haftalık zorunluluk, maç günleri kilitli) |
| Schedule | [+] | |
| Competitions | [+] | |
| Scouting | [+] | Known Players listesi: scout listesi + görevle raporlananlar + tam bilinenler (kendi kadro hariç); ad / mevki / INFO filtreleri. Başlık satırının sağında **SCOUTING BUDGET**: sezon başı Scouting kalemi, toplam bütçedeki payı ve görevlere harcanan tutar; açıklama satırı yoktur |
| Transfers | [+] | Transfer Centre: pencere durumu (OPEN / CLOSED + tarih), transfer bütçesi, boş hareket listesi, kısa liste; Clauses yer tutucu |
| Finances | [+] | |
| Draft · Auction · Signing | [+] | Yalnızca draft sürerken, evresine göre biri görünür |

Üst şeritte tarih ve CONTINUE (ağda yanında hazır göstergesi) kesindir; kulüp logosu / menajer adı ve arama kutusu / geri-ileri gezinme için karar bekleniyor.

### 11.4 Şemalar

![Şema 1 — Genel yerleşim](sema_genel.svg)

![Şema 2 — Home](sema_home.svg)

![Şema 3 — Inbox](sema_inbox.svg)

### 11.5 HOME

Alt sekme şeridi yoktur (Inbox'ta da yok). Yerleşim: birinci satır NEXT MATCH (2 sütun) · TEAM NEWS · FIXTURES; ikinci satır LEAGUE TABLE (uzun) · PLAYER STATS / TEAM STATS · FINANCE & SALARY (geniş) / TRAINING. Sayfa dikey kaydırılır.

| Widget | Durum | Not |
|---|---|---|
| Next Match (FM düzeni: solda ev sahibi, sağda deplasman amblemi 104 px; ortada tarih ve kaç gün kaldı, çizgi, büyük "Ev v Deplasman" — iki kulüp adı da tıklanır, kulüp sayfası açılır —, sıra vs sıra, turnuva · hafta, ⌂ stad · ☁ hava, çizgi; altta MANAGER ve PREVIOUS MEETINGS) | [+] | Hava ve geçmiş karşılaşmalar maç motoruyla |
| Team News (iki takımın sakat/cezalı listesi) | [+] | Cezalılar maç motoruyla |
| Fixtures (son 3 sonuç + gelecek maçlar) | [+] | Dolu |
| League Table (+ sıra grafiği) | [+] | Dar tablo dolu; grafik maçlar başlayınca |
| Player Stats (gol, rating, asist, pas %, MoM, kart) | [~] | Sayaçlar maç motoru gelince dolar |
| Team Stats (gol atılan/yenilen, kart, seyirci) | [~] | |
| Finance & Salary (bakiye, transfer bütçesi, WAGE BILL, kredi) | [~] | FM'deki gibi geniş; doğal yükseklikte, kalan boşluğu TRAINING alır; grafik finans sistemiyle |
| Training (haftanın özeti) | [~] | Yer tutucu; TRAINING sayfası hazır (§11.9) |
| Targets, Promises, Inbox özeti | [-] | Home'da yok |

**Inbox.** Solda mesaj listesi (başlık, tarih · tür; e-posta gibi en yeni en üstte — aynı günün mesajlarında da sonra gelen önce), sağda seçili mesaj. Okunmamış mesaj belirgin ayrılır: beyaz kalın başlık ve satırın sol başında 4 px mavi bant (zemin değişmez); okunmuş mesajın başlığı gridir, bant yoktur. Seçili mesaj: başlık 18 px, gövde 16 px (temel yazıdan bir kademe büyük — mesaj rahat okunur). Mesaj gövdesi **1–2 paragraftır** ve kilit bilgi (ad, rakam, tarih, sayfa adı) kalın ve turuncu vurgulanır — mesaj başına en çok 3–4 vurgu, fazlası göz yorar. Çekirdek gövdeyi düz metin üretir: boş satır paragraf ayırır, çift yıldız (`**…**`) vurgudur; zengin metin etiketleri yalnızca arayüzde kurulur (`InboxFormat`), konsol ve log düz metni olduğu gibi yazar. Mesaj metni kayıtta saklandığından eski kayıttaki mesajlar işaretsizdir; arayüz işaretsiz uzun bir mesajı ortaya en yakın cümle sonundan ikiye böler (vurgu eklemez). Mesaj metninde geçen her **oyuncu ve kulüp adı tıklanır** (`NameLinks`): arayüz metni dünyadaki oyuncu ve kulüp adlarıyla eşler — en uzun eşleşme kazanır, kelime sınırı aranır ("Roma" "Romain"i yakalamaz) — ve tıklanır parçaya çevirir. Zengin metin kullanılmaz: her paragraf akış düzeninde kelime kelime etiketlerden kurulur (satır sonunda sarar; bir ad tek parçadır, satır içinde bölünmez; noktalama önceki kelimeye bitişik durur). Adlar turuncu yazılır (vurgulu olanlar ayrıca kalın), imleç üstüne gelince beyaz olur, tıklanınca oyuncu sayfası ya da kulüp sayfası açılır. Aynı kural oyunun her yerinde geçerlidir: puan tabloları, fikstür, turnuva sayfaları, antrenman takvimi, Home'daki sıradaki maç kartı, açık artırma ve pazarlık sayfalarındaki adlar tıklanınca ilgili sayfa açılır. Okunmamış görünümü (mavi zemin) yanıt bekleyen soruda yanıt verilene kadar kalır; sayfa açılırken kendiliğinden seçilen mesaj okunmuş sayılmaz, ancak tıklanınca sayılır. Bazı mesajlar **Yes/No yanıtı** bekler (`InboxMessage.ActionKey`; ilk örnek sezon öncesi hazırlık maçı sorusu): listede kırmızı "RESPONSE REQUIRED" etiketi, sayfa açılınca o mesaj seçili gelir, altında YES / NO düğmeleri (uyarı metni yoktur; üst şeritteki kırmızı düğme yeter). Yanıt `InboxReplyCommand` ile çekirdeğe gider (ağda taşınır, kayıt v23), mesajda "You answered YES" olarak kalır. Yanıtsız soru varken üst şeritteki CONTINUE düğmesi kırmızı zeminde beyaz **RESPONSE REQUIRED** yazar; tıklayınca Inbox açılır, çekirdek de Continue'yu reddeder. Her menajerin sorusu kendi gelen kutusundadır; sıcak koltukta ve ağda her koltuk kendi sorusunu yanıtlamadan hazır olamaz.

### 11.6 SQUAD

Alt sekmeler: **Overview · Registration · All Players · U21**. Squad sayfası yalnızca kendi kulübümüzdür; diğer kulüplerin kadrosu puan tablosunda takıma tıklayınca açılan kulüp sayfasında görünür (aynı Overview tablosu + All Players + varsa U21; Quick Pick ve Registration yok).

**Overview** FM görünümüdür: solda slot rozeti (GK, DR, DCR, DCL, DL, MCR, MCL, AMR, AMC, AML, STC, S1…S9, –), fon rengi mevki cinsine göre (kaleci sarı, defans mavi, orta saha mor, forvet yeşil; yedekler lacivert, kadro dışı gri). Sütunlar FM ile birebirdir: PKD · INF · NAME · POSITION (FM yazımı "D (RC), DM") · CA · PA · CON · SHP · MOR · PLAYING TIME HAPPINESS · LAST 5 GAMES · AV 5 · APPS · GLS · AST · AV RAT. OVR sütunu yoktur. **INF** kutusu sakatlıkta "Inj": hafif sakatlık **turuncu**, orta ve ağır **kırmızı**; ipucunda sakatlığın adı ve aralık ("Hamstring tear — out for 6–8 weeks", §9). Sakat oyuncunun **CON** dairesi yerine dolu daire içinde beyaz **artı (+)** çıkar (FM'in sağlık işareti; hafif turuncu, orta/ağır kırmızı; ipucunda sakatlık, aralık ve kondisyon), SHP dairesi düşük değeriyle olduğu gibi. Tactics'teki kadro tablosunda da aynı. **MOR** FM'in ok göstergesidir: renkli daire içinde koyu ok, ok morale göre döner — Superb kuzey, Very Good kuzey-kuzeydoğu (25°), Good kuzeydoğu (50°), Okay doğu, Poor güneydoğu, Very Poor güney; renk yeşil → sarı-yeşil → sarı → turuncu → kırmızı; metin ipucunda. Oyun başında moral seed'e göre rastgele dağıtılır: oyuncuların yarısı Very Good, yarısı Good; moral sistemi (maç sonucu, oynama süresi) sonra bağlanır. **CON** ve **SHP** 14 px **pasta dairelerdir**: değer düştükçe daire boşalır — daire altı dilime bölünür (her biri ≈ %17), dolu dilim sayısı değere göre yuvarlanır, en az bir dilim hep görünür; dolgu saat 12'den saat yönünde, boş kısım koyu, çevrede ince aynı renkte halka. Renk değere göredir (yeşil ≥ 90, açık yeşil ≥ 75, sarı ≥ 60, turuncu ≥ 40, kırmızı). Oyun başında tatil dönüşü değerleri seed'e göre dağıtılır — kondisyon 72–96 (çoğu açık yeşil, dörtte biri yeşil, azı sarı: takım dinlenmiş ama hazır değil), maç formu 45–80 — ve maç motoru / antrenman gelene kadar sabit kalır. Satır sırası ilk 11 şablon sırası → S1…S9 → kadro dışı. Kadro seçilmemişse ilk açılışta otomatik Quick Pick yapılır (4-2-3-1, OVR'a göre en iyi 11 + 9 yedek); Tactics gelince formasyon oradan gelir. Mevki filtre düğmeleri ve nitelik görünümü yoktur; nitelikler oyuncu sayfasındadır.

**All Players** düz listedir: INF · NAME · POSITION · CA · PA · NAT · HEIGHT · WEIGHT · AGE · FOOT · TRANSFER VALUE. **U21** aynı sütunlarla altyapı kadrosunu gösterir. **Registration** UEFA ve lig listesini tutacaktır (yerli/yabancı kuralı açık nokta). Görünüm seçenekleri (Contract / Stats / Attributes) ve INF etiketlerinin hangilerinin alınacağı karar bekliyor; Attributes görünümü şart (OVR yokken menajer buradan değerlendirir).

![Şema 4 — Squad](sema_squad.svg)

### 11.7 Oyuncu sayfası

Menüde yoktur; herhangi bir listede oyuncuya tıklayınca açılır, ‹ ile geri dönülür. Üstte FM'in başlık şeridi gibi **sekmeler**: **Overview · Contract · Compare** (Transfer, Development, Reports… ilgili sistemlerle gelir; sayfa hep Overview ile açılır). **Contract** sekmesi sözleşme kartını (aşağıda) ve başkasının oyuncusunda transfer düğmelerini taşır: **MAKE AN OFFER** (pencere kapalıysa açılış tarihini söyler; teklif akışı transfer sistemiyle), **ADD TO / REMOVE FROM SHORTLIST** (`ShortlistCommand`). **Compare** sekmesinde karşılaştırılacak oyuncu seçilir (aşağıda). ACTIONS açılır menüsü yoktur.

Üstte kimlik kartı (baş harfler, ülke bayrağı, yaş, boy/kilo), sözleşme kartı (kulüp, değer, ücret, bitiş) ve **Coach Summary** (CA yıldızı + kısa özet, altında POTENTIAL ABILITY aralığı, sağında bilgi derecesi rozeti (§5, her yerde aynı) ve scout düğmeleri). Özet metni ilk taslaktır: kulüp içi OVR sırası (ilk 11 / rotasyon / yedek) + PA–CA farkı; staff gelince antrenör görüşü olacak.

**POSITIONS** saha krokisidir, FM 2026'daki gibi (bizim kale altta): sıkı satır–sütun ızgarası (sütunlar %18 / %50 / %82; satırlar ST · AM L/C/R · M L/C/R · **WB (L) / DM / WB (R)** · D L/C/R · GK; kaleci de kendi satırının ortasında, kayıklık yok — D (R) ile M (R) arasında boşluk kalmaz). Izgaradaki **her mevki** bir noktadır, hepsi aynı boyda (18 px, kenarı siyah); renk mevki puanına göre — natural parlak açık yeşil, accomplished belirgin biçimde koyu yeşil (ikisi bir bakışta ayrılır), competent sarı, unconvincing turuncu, **awkward koyu kahve** (çizilmeyen nokta yoktur). CF ayrı satır değildir (FM'de yoktur): ST noktası ST ve CF puanının büyüğünü gösterir; kanat bek noktaları türetilmiş puanı gösterir (§4.1: 0,6 × bek + 0,4 × kanat orta saha); kaleci ↔ saha noktaları hep awkward. Noktalar tıklanabilir (Highlight o mevkiye geçer; seçili noktanın DIŞINA ayrıca ince beyaz bir halka çizilir), ipucunda kademe, puan ve o mevkideki yıldız ("D (L) · Competent (13) · 2½★", "WB (R) · Natural (20) · 3★"). Krokinin altında yazı yoktur (roller ve görevler Tactics ile gelince FM'deki gibi rol başına yıldızlı ROLE AND DUTY satırları buraya gelir). Seçili mevkinin uzun adı, kademesi ve o mevkideki yıldız nitelik panelinin başlığındaki **Highlight** satırındadır ("Highlight: Attacking Midfielder (Centre) · Natural ★★★★½", kanat bekte "Highlight: Wing Back (Right) · Competent ★★"; kanat bek seçiliyken bek ağırlıkları vurgulanır); açıklama notu yoktur. Rol ve görev listesi Tactics ile gelecek.

**Nitelikler** üç sütundur: Technical · Mental · Physical (kalecide Goalkeeping · Mental · Physical), alfabetik, 1–20 sayı ve değer çubuğu, üç renk sınıfı. Gruplama: Technical = Ball Control, Crossing, Dribbling, Finishing, Free Kick Accuracy, Heading, Long Shots, Long/Short Passing, Marking, Penalties, Tackling · Mental = Aggression, Anticipation, Bravery, Composure, Concentration, Decisions, Determination, Flair, Leadership, Positioning, Teamwork, Vision, Work Rate · Physical = Acceleration, Agility, Balance, Jumping, Sprint Speed, Stamina, Strength · Goalkeeping = Handling, Kicking, Positioning, Reflexes + Aerial Reach, Communication, Eccentricity, One on Ones, Punching, Throwing + tek Passing satırı. Nitelik adları her zaman kalındır. **Highlight**: sahadaki mevki noktasına tıklanınca o mevkinin OVR ağırlığındaki satırlar tek tip cyan çerçeveyle vurgulanır (ana/ikincil ayrımı yok; ağırlık üzerine gelince görünür); etiket mevkinin uzun adını, kademesini (natural / accomplished / competent / unconvincing / awkward) ve yanında o mevkideki yıldızı taşır; başlığın solundaki onay kutusu vurguyu açıp kapatır — oyun açılınca kapalıdır, açılınca oturum boyunca hatırlanır.

Sağ panel: PREFERRED FOOT (+ zayıf ayak ★) · SKILL MOVES ★ · REPUTATION · PERSONALITY · MEDIA DESCRIPTION · PLAYER TRAITS (EA play style'ları; şöhret / kişilik / medya yer tutucu). Widget'lar: FITNESS (başlık: sakatsa "Injured — Hamstring tear" ve altında "Out for 6–8 weeks · medium injury, since 1 Jul" — kesin süre yok, aralık zamanla daralır, §9; değilse maç formu 60 altı "Lacking match fitness", kondisyon 60 altı "Needs a rest", yoksa "Fully fit"; altında Condition ve Match sharpness çubukları **yüzdesiz**, FM gibi sözle — kondisyon ≥ 90 Peak condition · ≥ 75 Fresh · ≥ 60 A little tired · ≥ 40 Tired · altı Exhausted; maç formu ≥ 90 Match sharp · ≥ 75 Ready · ≥ 60 Needs match practice · ≥ 40 Lacking match fitness · altı Missing match fitness (`Sim.Fitness`); yüzde yalnızca ipucunda, listelerdeki CON/SHP ipuçlarında da söz + yüzde), TRAINING, CONTRACT (yıllık ve haftalık ücret, bitiş tarihi, kısa liste durumu, **CONTRACT DETAILS ▶**), BANS, TRANSFER STATUS, FORM, SEASON STATS (Süper Lig, FA Cup, UEFA) — ilgili sistemler gelince dolar. Home'daki TEAM NEWS sakatları aralıklarıyla listeler.

**Sözleşme kartı** (Contract sekmesi; Overview'daki CONTRACT widget'ının CONTRACT DETAILS ▶ düğmesi de bu sekmeye götürür; FM düzeni, üç sütun). **CONTRACT**: kulüp amblemi ve adı, "Full Time Contract", yıllık ücret büyük ve haftalık ücret altında, Started / Expires, kulübün toplam maaş yükündeki payı (yüzde + çubuk). **BONUSES**: Appearance Fee, Goal Bonus, Assist Bonus, Unused Substitute Fee. **CLAUSES**: şimdilik "No clauses". Oyuncuda saklanan yalnızca yıllık maaş ve bitiş yılı (30 Haziran); primler haftalık maaştan türetilir (`ContractTerms`: görünme %20, gol %15, asist %10, kullanılmayan yedek %5; €500 adımı) ve finans sistemi gelince maç başına ödenir. Başlangıç tarihi insan kulübünün draft'ta imzaladığı oyuncuda sezon başıdır, yapay zekâ oyuncusunda bilinmez ("—"). Yapay zekâ kulüplerinin oyuncularına dünya kurulurken deterministik sözleşme bitişi verilir: sezon başı yılı + 1–4 yıl (33 yaş ve üstü 1–2). Ligde küme düşme olmadığından küme düşme maaş kesintisi maddesi yoktur; madde sistemi §11.13. Dynamics, Biography, Playing Time Pathway, Plans, Career Stats alınmadı.

**Karşılaştırma** (`ComparePage`; FM'in Comparison sekmesinin Overview + Attributes görünümleri tek sayfada). Oyuncu sayfasının **Compare** sekmesi seçiciyi gömülü gösterir: üstte ad araması, altında iki açılır grup — **kendi kulübümüz** (A takımı + U21) ve **SCOUTED PLAYERS** (scout listesi + kısa liste; draft sürerken draft'ta sunulan liste), ikisi de kapalı başlar, başlığa tıklayınca büyük ▸/▾ okla açılır kapanır, arama iki grubu da süzer ve açar; satırda ad · mevki · yaş · CA yıldızı (aralıklı) · kulüp · scout listesinde bilgi derecesi rozeti (full / scouted / good / fair / vague, oyuncu sayfasındaki renklerle); tıklayınca karşılaştırma sayfası açılır. Liste sayfa kaydırıcısını kullanır (iç kaydırıcı yok). Sol oyuncu (A) **yeşil**, sağ oyuncu (B) **mavi**: üstte iki başlık kartı (amblem, ad, kulüp ve mevki, yaş, boy/kilo, bayrak; değer rozeti, haftalık ücret ve bitiş, CA/PA yıldızları, bilgi düzeyi), altında COACH REPORT / SCOUT REPORT (CA yıldızı + özet cümlesi, sezon istatistikleri, fitness ya da sakatlık) ve iki küçük mevki krokisi (tıklanmaz; altında en iyi mevki ve o mevkideki yıldız), altında yan yana: solda **sekiz eksenli örümcek grafik** — Defending · Physical · Speed · Vision · Attacking · Technical · Aerial · Mental (eksen değeri ilgili niteliklerin ortalaması; iki kaleci karşılaştırılıyorsa Shot stopping · Handling · Aerial · Distribution · Command · Mental · Physical · Speed), dört halka (5/10/15/20), her eksenin ucunda yeşil ve mavi değer rozeti — sağda **nitelik tablosu** üç sütun (Technical / Mental / Physical; iki kalecide Goalkeeping + Passing; sütun başında ad yazmaz, renk yeter): her satırda A değeri (rengi kademesine göre) · **fark çubuğu** (ortadan sola yeşil A üstünse, sağa mavi B üstünse; 10 puan fark = yarım çubuk) · B değeri; grup ortalaması, Physical'ın altında ayak, boy, kilo. Üstte SWAP (taraflar yer değiştirir) ve CHANGE PLAYER (aynı seçici pencerede; yeni B). **Kısmen tanınan oyuncu**: değerler aralık olarak yazılır ("9–13"), fark çubuğu ve grafik aralığın ortasını kullanır, grafik çizgisi daha ince ve soluk, rozetleri yarı saydam; başlık kartındaki KNOWLEDGE rozeti düzeyi söyler (ipucunda açıklama). Değerler bilgi modelinden geçer: kendi oyuncularımız ve tam bilinenler kesin, scout tahminleri tahmin, gerisi aralık.

![Şema 12 — Oyuncu sayfası](sema_player.svg)

### 11.8 TACTICS

Yalnızca Overview sekmesi (FM'in Player, Set Pieces, Penalties, Captains, Match Plans, Opposition Instructions sekmeleri alınmaz). Bugünkü kapsam: üç taktik yuvası, stil, mentalite, diziliş ve kadro seçimi; talimatlar, roller ve görevler sonra eklenecek. Sayfa dört sütundur: en solda dikey **TACTIC** kartı (216 px: 1·2·3 yuva düğmeleri, aşinalık çubuğu ve etiketi, alt alta STYLE / MENTALITY / FORMATION listeleri, AUTO PICK), yanında **LINEUP** paneli (420 px; saha 600 px boyunda — gerçek saha oranına yakın dar ve uzun, kartlar 80 px), sonra yedekler, en sağda kadro tablosu.

**Taktik yuvaları.** Her kulübün FM'deki gibi **üç taktiği** vardır (1 · 2 · 3); biri etkindir ve maçta o oynanır. Her taktik kendi **stilini**, **mentalitesini**, **dizilişini/kadrosunu** ve **aşinalığını** taşır. Stiller: Gegenpress, Control Possession, Wing Play, Counter Attack, Park the Bus. Mentaliteler: Very Defensive, Defensive, Balanced, Attacking, Very Attacking. Maç motoru gelince etkileri buradan gelecek; şimdilik seçim ve aşinalık tutulur. Boş bir yuva ilk seçildiğinde etkin taktiğin kadrosu kopyalanır, aşinalık sıfırdan başlar.

**Aşinalık** 0–100 arasıdır ve etiketle gösterilir (Unfamiliar < 20 · Awkward < 45 · Competent < 70 · Accomplished < 90 · Fluid). Aşinalık antrenman takvimindeki **Tactical** seanslarıyla büyür: etkin taktik her Tactical seansta +1,5 kazanır (günde iki seans → +3), taktik seansı olmayan günde (maç günü dahil) 0,25 kaybeder; etkin olmayan iki taktik her gün 0,25 kaybeder (§11.9). Hafta içi şablonunda üç Tactical seans vardır (salı öğleden sonra, cuma ve cumartesi sabahı) → haftada +3,5, yani bir sezonda tam aşinalık; her gün iki taktik seansı koyan menajer haftada +14,5 alır (yaklaşık yedi haftada tam), ama o hafta başka hiçbir şey çalışmamış olur. Stil değişince aşinalık yarıya iner, mentalite değişince 10, diziliş değişince (hazır diziliş seçmek ya da oyuncuyu boş yere taşıyıp şekli bozmak) 15 düşer. Günlük değişim gün biterken (Continue) işlenir; bütün Süper Lig kulüpleri için çalışır, yapay zekâ kulüpleri hafta içi şablonunu kullanır.

Sahanın üstündeki kontrol bloğu: yuva düğmeleri 1 · 2 · 3 (etkin olan turuncu) ve yanında aşinalık çubuğu (yüzde + etiket; renk kırmızı/sarı/yeşil), altında STYLE ve MENTALITY açılır listeleri, altında FORMATION açılır listesi ve AUTO PICK. Hamleler `TacticCommand` (Select / SetStyle / SetMentality) ve `LineupCommand` ile çekirdeğe gider; kayıt üç yuvayı ve etkin yuvayı içerir, eski kayıtta tek kadro 1. yuvaya yüklenir.

Solda **yeşil saha**: altı satır, ileriden geriye — forvet STL · STC · STR (3 yer), hücum orta saha WL · AMCL · AMC · AMCR · WR (kanatlar WL/WR), orta saha ML · MCL · MC · MCR · MR, defansif orta saha / kanat bek WBL · DML · DMC · DMR · WBR, defans DL · DCL · DC · DCR · DR ve kaleci GK — toplam 24 olası yer, 11'i dolu. Dolu kartlar FM'deki gibi yatayda araları kapanarak dizilir: kanat yerler sabit (%10 / %90), satırın orta yerleri dolu sayısına göre eşit aralıklı (4'lü defansta DCL/DCR %36,7 / %63,3; DC gelince 5'li eşit; tek stoper kalırsa ortaya; kanat yoksa 1 → orta, 2 → %37/%63, 3 → %25/%50/%75). Sürükleme başlayınca kartlar kendi sütununa döner ki boş yerlerin halkaları açıkta kalsın, bırakınca yeniden kapanır. Dolu yerde oyuncu kartı (üst şerit yer kodu, mevki grubunun rengiyle: kaleci sarı, defans mavi, orta saha mor, forvet yeşil; altta ad; onun altında **yerdeki yıldızı** — §4.1 mevki aşinalığı; rol/aşinalık yazısı yoktur, ipucunda yerdeki ve kendi mevkisindeki yıldız ile aşinalık kademesi), boş yerde küçük halka ve kod (yalnızca sürüklerken görünür). Mevki dışı uyarısı ya da ünlem yoktur: bedel yıldız olarak görünür. **Diziliş = dolu yerlerin kümesi**; kontrol bloğundaki FORMATION listesinden hazır dizilişler (4-2-3-1, 4-4-2, 4-3-3, 4-1-4-1, 4-4-1-1, 3-5-2, 3-4-3, 5-3-2, 4-3-1-2) seçilir — mevcut ilk 11 yeni yerlere önce mevkisi tutacak biçimde dağıtılır, boş kalanlar kadrodan dolar — ya da menajer bir oyuncuyu boş yere taşıyarak kendi dizilişini kurar (başlık dizilişi "3-3-2-1-1" gibi satır sayılarıyla yazar). AUTO PICK mevcut dizilişte yeteneğe göre en iyi 11 + 9 yedeği seçer.

Ortada **yedekler** S1…S9 (rozet + ad + mevki), sağda **kadro tablosu**, sıkışık sütunlarla (PKD · INF · NAME · POS · CA · PA · CON · SHP · MOR · LAST 5 · AV 5 · APPS · GLS · AST · AV RAT; sıralama kaleciden forvete, sonra yedekler, sonra kadro dışı). İlk 11'deki oyuncunun CA sütunu atandığı yerdeki yıldızdır; yedek ve kadro dışı normal CA. Saha 460 px, yedek sütunu 150 px — taktik stili ve mentalite açılır listeleri için yer ayrıldı; TACTIC kontrol kutusunun yazıları bir kademe küçüktür (etiket 10 px, açılır liste 12 px, yuva düğmeleri 32 px). Sol menü 170 px.

Etkileşim yalnızca **sürükle-bırak**: saha kartı, yedek satırı ya da kadro tablosundaki bir satır tutulup başka bir kartın, boş bir yerin ya da yedek slotunun üstüne bırakılır (basılı tutup 5 px kayınca hayalet kart belirir; boş yerlerin halkaları yalnızca bu sırada görünür; hedef yeşil çerçeve alır; dolu hedefte yer değişir, boşta taşınır; hedef dışına bırakmak bir şey yapmaz). Tablodan sürüklenen oyuncu böylece ilk 11'e ya da yedeğe girer. Sahada 11 oyuncu varken yedek ya da kadro dışı oyuncu boş yere taşınamaz (önce biri çıkarılır). Tek tık (sahada, yedekte, tabloda) oyuncu sayfasını açar; **sağ tık oyuncuyu kadro dışına alır**. Üst şeritte durum: "11 of 11 starters · 9 of 9 substitutes" ya da kırmızı uyarılar (eksik oyuncu, kalede kaleci yok, sahada kaleci); sürükleme açıklama satırı yoktur. Hamleler `LineupCommand` (AutoPick / SetFormation / Swap / MoveTo / Drop) ile çekirdeğe gider; kadro `Club.Lineup` (oyuncu → yer kodu) olarak kayda girer, eski kayıtların kodları okunurken çevrilir (AML/AMR → WL/WR). Squad sayfasının PKD sütunu ve sıralaması bu dizilişi kullanır.

![Şema 5 — Tactics](sema_tactics.svg)

### 11.9 TRAINING

İki sekme: **Calendar** (takım antrenmanı, gün gün takvim) ve **Individual** (oyuncu oyuncu bireysel antrenman).

**Calendar.** FM'deki gibi **gün gün antrenman takvimi**: büyük, renkli bir çizelge — her hafta bir satır, her gün bir sütun (Pazartesi–Pazar), her günde iki hücre: **AM** (sabah) ve **PM** (öğleden sonra). Her hücreyi menajer doldurur; sekiz seans türü vardır: **Physical** (dayanıklılık, hız, güç; maçta daha az yorulma, o gün kondisyon yer) · **Attacking** (bitiricilik, hareket, orta; uzun vadede forvet ve kanatların hücum nitelikleri) · **Defending** (şekil, adam tutma, müdahale; savunma ve orta saha savunma nitelikleri) · **Technical** (top işi: ilk dokunuş, dribling, pas, orta, duran top; uzun vadede teknik nitelikler) · **Tactical** (etkin taktiğe aşinalık: seans başına +1,5, §11.8) · **Possession** (pas isabeti ve baskı altında soğukkanlılık; pas, vizyon, ilk dokunuş) · **Match Practice** (idman maçı: maç formu yükselir, kondisyon düşer, az taktik aşinalığı) · **Rest** (dinlenme ve tedavi: kondisyon toparlar, sakatlık riski düşer, gelişim yok). Renkler: Physical kırmızı, Attacking yeşil, Defending mavi, Technical turkuaz, Tactical mor, Possession koyu sarı, Match Practice turuncu, Rest gri (birbirinden ve turnuva renklerinden ayrık). Bugün işleyen etki taktik aşinalığıdır; diğer seansların maç ve gelişim etkileri (niteliklere, yorgunluğa, maç formuna, sakatlık riskine) maç motoru ve gelişim sistemiyle bağlanacaktır.

**Boş hücreler ve haftalık zorunluluk.** İnsan kulübünde seçilmemiş hücre boştur: koyu zemin, "Choose a training…" — oyun başında bütün takvim böyledir (şablon yalnızca yapay zekâ kulüplerinde işler). Her hafta başında (pazartesi; ilk hafta oyunun ilk günü) o haftanın maçsız günleri dolu değilse gelen kutusuna **RESPONSE REQUIRED** işaretli "Weekly training schedule needed" mesajı düşer (`GameSession.AskTrainingWeeks`; mesajda GO TO TRAINING düğmesi, YES/NO yoktur) ve **gün ilerlemez** — Continue "Fill in this week's training schedule first…" der. Hafta (bugünden pazara, maç günleri hariç, her günde sabah ve öğleden sonra) tamamlanınca mesaj kendiliğinden kapanır ("Schedule complete."). Seçilmemiş günde taktik seansı yoktur (aşinalık −0,25). » (haftayı tekrarla) boş günleri kopyalamaz; DEFAULTS gelecek günleri hafta içi şablonuyla doldurur.

**Maç günleri** takvimde yazılıdır: o gün iki hücrenin yerini tek bir maç hücresi alır — turnuvadan bağımsız hep Süper Lig mavisi (turnuva renkleri seans renkleriyle karışıyordu; turnuva yazıyla ayırt edilir) — rakip amblemi, turnuva adı ve tur ("EUROPA LEAGUE · MATCHDAY 1", "FA CUP · FIRST ROUND"), rakip (v / at), ev/deplasman, oynandıysa skor ve G/B/M. **Maç gününe antrenman konmaz**: hücre boyanamaz, çekirdek de maç gününü reddeder (o gün taktik seansı 0 sayılır). Geçmiş günler soluk ve kilitlidir; bugünün başlığı turuncudur. Takvim bugünün pazartesisinden sezonun son maç haftasına kadar gider ve kaydırılır; her satırın solunda hafta numarası ve AM/PM etiketleri.

**Doldurma.** Üstteki paletten bir fırça (sekiz seans) seçilir; hücreye tıklamak o seansı yazar, basılı tutup sürüklemek üstünden geçilen hücreleri boyar; **sağ tık Rest**. Onay adımı yoktur: fırça bırakılınca o darbede boyanan günler tek `TrainingCommand` ile hemen çekirdeğe gider (gün → sabah, öğleden sonra listesi; geçmiş ve maç günleri atlanır; reddedilirse hücreler eski değere döner). Sürükleme sırasında işaretçi takvime kilitlenir ve altındaki hücre her harekette bulunur. Hafta satırının başındaki **»** o haftanın düzenini (haftanın gününe göre) sonraki bütün haftaların gelecek, maçsız günlerine kopyalar; **DEFAULTS** gelecek günleri şablona döndürür — ikisi de hemen uygulanır. Hafta içi **şablonu** (lig pazar oynanır): Pzt Physical / Defending · Sal Attacking / Tactical · Çar Defending / Possession · Per Attacking / Defending · Cum Tactical / Rest · Cmt Tactical / Rest · Paz Rest / Rest — haftada Tactical 3, Defending 3, Attacking 2, Physical 1, Possession 1. Yapay zekâ kulüpleri hep şablonla çalışır; insan kulübünde şablon yalnızca DEFAULTS düğmesiyle uygulanır, dokunulmamış günler boştur (yukarıda). Kayıt yalnızca menajerin elle ayarladığı günleri tutar (gün, sabah, öğleden sonra); durum özetine (§10.1) bu günler de girer.

Sağ sütun (kaydırılır; kutular sıkışmaz): **NEXT 7 DAYS** (bugünden itibaren seans sayıları — renkli yığılmış çubuk — ve kaç maç günü var), **TACTIC FAMILIARITY · NEXT 7 DAYS** (üç yuvanın aşinalık çubuğu ve ekrandaki takvimle 7 günlük beklenen değişim; boyadıkça güncellenir). Seans açıklamaları ve aşinalık dipnotu ekranda yoktur; seansın ne yaptığı fırça düğmesinin ipucunda kalır. Üstte bir sonraki maç (tarih, rakip, ev/deplasman, turnuva, kaç gün kaldı), sağ üstte **COACHING BUDGET** (sezon başı Coaching kalemi ve toplam bütçedeki payı — antrenör kalitesi buradan türeyecek); açıklama satırı yoktur (fırça kullanımı kendini anlatır). Home'daki Training kutusu yer tutucudur.

**Individual.** A takımı ve U21 oyuncularının listesi (SQUAD First/U21 · NAME · AGE · POSITION · CA · NEW POSITION · PROGRESS · ADDITIONAL FOCUS · PROGRESS). İki bireysel antrenman sütunu vardır, ikisi de oyuncu başına bir açılır listedir ve seçim hemen `IndividualTrainingCommand` ile çekirdeğe gider (onay yok); ikisi birlikte de seçilebilir, o zaman oyuncunun bireysel süresi bölünür ve **her biri ×0,75** hızla ilerler. İkisi de yalnızca **maç olmayan günlerde** ilerler.

*NEW POSITION — yeni mevki öğrenmek.* "None" ya da oyuncunun henüz oynayamadığı saha mevkileri (FM yazımıyla: D (C), D (R), DM, M (C), AM (L)…; CF ayrı hedef değildir, ST ile aynı yazılır). Kaleci yeni mevki öğrenmez, saha oyuncusu kaleci olmaz. Günlük hız taban 1,0 × Versatility'ye göre 0,6–1,4 (gizli nitelik 1–20), 30 yaş ve üstü ×0,7, 21 ve altı ×1,15 — ortalama oyuncu ~100 günde, çok yönlü genç ~60 günde, yaşlı ve tek tip ~220 günde öğrenir; PROGRESS sütunu yüzdeyi ve kalan gün tahminini gösterir. Açılır liste bugünkü kademeyi ve hedefi yazar ("D (L) · competent → accomplished"); mevki puanı 20'nin altındaki her saha mevkisi seçilebilir. İlerleme 100'e ulaşınca mevki puanı **16** olur (accomplished; ≥ 15 → ikincil mevki listesine girer, Squad ve Tactics'te görünür); zaten 16–19 ise **20** (natural). Hedef temizlenir ve gelen kutusuna mesaj düşer ("X can now play at D (C)" / "X is now natural at D (C)"). Hedef değiştirilirse ilerleme sıfırdan başlar.

*ADDITIONAL FOCUS — bir niteliği geliştirmek.* "None" ya da oyuncunun geliştirebileceği nitelikler, oyuncu sayfasındaki grup sırasıyla ve yanında bugünkü değeriyle ("Finishing  14"): saha oyuncusunda Technical, Mental, Physical; kalecide Goalkeeping, Mental, Physical. Ekran değeri 20 olanlar (iç değer ≥ 96) ve oyuncuda bulunmayanlar (0) listelenmez. Nitelikler içeride 1–99 tutulur, ekranda 1–20 (tavan(iç/5)) gösterilir; odak her gün puan toplar, **100 puan dolunca iç değer +1**, her 5 iç puanda ekran değeri bir basamak atlar. Günlük puan: taban 5 (→ 20 gün/iç puan, ~100 gün/ekran basamağı) × yaş (21 ve altı ×1,5 · 22–25 ×1,2 · 26–29 ×1,0 · 30–32 ×0,6 · 33 ve üstü ×0,35) × Professionalism 0,8–1,2 (gizli nitelik) × tavan etkisi (iç değer ≥ 90 ×0,5; potansiyel biliniyorsa ve CA potansiyele ulaşmışsa ×0,25). Böylece genç ve profesyonel bir oyuncu bir sezonda bir niteliği 2–3 basamak, 30 üstü bir oyuncu en çok 1 basamak geliştirir; niteliğin CA'ya etkisi OVR hesabından kendiliğinden gelir. PROGRESS sütunu "14 → 15 · %62 · ~38 days" biçimindedir (bir sonraki ekran basamağına dolan yüzde ve kalan gün). Odak kalıcıdır: basamak atlayınca gelen kutusuna mesaj düşer ("X: Finishing up to 15") ve çalışma sürer; nitelik 99'a varınca odak biter ve mesajla bildirilir. Odak değiştirilirse puan sıfırdan başlar (kazanılmış iç puanlar kalır). Kayıt oyuncu başına hedef mevki, odak niteliği ve ilerlemeleri tutar; durum özetine (§10.1) insan kulüplerinin öğrenen ve odaklı oyuncuları girer. Rol antrenmanı roller gelince eklenecektir.

### 11.10 SCHEDULE

Alt sekmeler: **Fixtures · Calendar**. Fixtures tek listedir, lig + Avrupa + FA Cup maçları tarih sırasıyla ve **aya göre bölümlü** (her ayın başında "OCTOBER 2026" başlık satırı): DATE (bugün ▶) · TIME (lig 15:00, kupa 20:00) · OPPOSITION · VENUE (H yeşil, A kırmızı) · RESULT (galibiyet yeşil, beraberlik sarı, mağlubiyet kırmızı) · COMPETITION (turnuva adı, dolgusuz, turnuvanın açık renginde kalın yazı) · ROUND (Matchday n, League phase · Matchday n, Play-off · 1st leg, Second round …). Bütün satır turnuvanın renginde belirgin biçimde tonludur (Süper Lig mavi, Europa League turuncu, Champions League lacivert, FA Cup yeşil, hazırlık maçı gri — dolu rozetler yalnızca alttaki lejantta), geçmiş maçlar soluk; liste açılınca sıradaki maçın ayına kayar; altta yalnızca turnuva rozetleri ve ARRANGE FRIENDLY düğmesi (açıklama satırı yok).

**Hazırlık maçları.** Lejantın sağındaki **ARRANGE FRIENDLY** düğmesi bir pencere açar: solda karışık güçte **30 aday kulüp** (Süper Lig dışındaki havuz Best11'e göre üçe bölünür, her dilimden 10; liste güne göre sabittir, ertesi gün değişir; ad, ülke · lig ve kendi kadromuza göre güç etiketi — Best XI farkı ≥ +5 Much stronger, +2…+5 Stronger, ±2 Similar, −5…−2 Weaker, altı Much weaker; yeşil / sarı / kırmızı, üzerine gelince rakamlar), sağda **tarih** listesi (yarından itibaren 90 gün, kulübün maç günleri hariç, sezon sonuna kadar), **HOME / AWAY**, ARRANGE. Maç `FriendlyCommand` ile çekirdeğe gider (`World.Friendlies`; kayıt ve ağda taşınır): tarih yarın ve sonrası, iki kulübün de o gün maçı yok, aynı rakiple sezonda bir kez, kulüp başına en çok 12; gelen kutusuna mesaj düşer. Hazırlık maçı fikstürde gri "FRIENDLY" satırı olarak görünür (15:00), Home'daki sıradaki maçta ve antrenman takviminde maç günü sayılır (o gün antrenman yok). Pencerenin altında YOUR FRIENDLIES listesi (✕ ile iptal). Sonuç ve gelir maç motoruyla.

**Yardımcı antrenörün sezon öncesi maçları.** Draft kapanınca (oyuncular tatilden dönmüştür; ilk lig maçına en az bir hafta varsa) her menajerin gelen kutusuna Yes/No sorusu düşer: "Pre-season: shall the assistant manager arrange friendlies?" — yanıt gelmeden gün ilerlemez (§11.5 Inbox). YES: yardımcı antrenör bugün+3'ten ilk lig maçının üç gün öncesine kadar 7 gün arayla **en çok 4** hazırlık maçı ayarlar; rakipler günün aday listesinden **zayıftan güçlüye** (kamp mantığı: en zayıf, orta-alt, orta-üst, en güçlü), ev/deplasman sırayla (ilki evde), uygun olmayan tarih/rakip atlanır; maçlar gelen kutusuna listelenir ve ARRANGE FRIENDLY penceresinden iptal edilebilir. NO: menajer kendisi ayarlar. Soru yalnızca sezon öncesinde sorulur; sezon içinde yardımcı antrenör devreye girmez. Soru sorulmadan alınmış bir kayıt açıldığında da aynı koşulla (draft bitmiş, ilk maça en az bir hafta var, soru daha önce hiç sorulmamış) sorulur; kayıtta soru zaten varsa tekrar sorulmaz. Sağ panelde sıradaki maç kartı (Home'daki ile aynı bileşen), iki takımın team news'u ve önceki karşılaşmalar. Calendar aylık ızgaradır: maçlar, transfer penceresi, kupa kuraları, sezon başı/sonu. Season seçici, turnuva kuralları paneli, U21 fikstürü ve hazırlık maçı düzenleme karar bekliyor.

![Şema 7 — Schedule](sema_schedule.svg)

### 11.11 COMPETITIONS

Tek ekran, alt sekme yok; menajerin **bu sezon oynadığı** turnuvalar. Üç sütun: **SÜPER LİG · kulübün Avrupa kupası (Europa League ya da Champions League) · FA CUP**. Kulüp Avrupa'da değilse ortadaki sütun bunu söyler ve iki kupayı görüntüleme düğmesi verir. FA CUP sütununda mevcut tur, kulübün eşleşmesi (rakip amblemiyle: rakip, tarih, sonuç; tıklayınca rakibin kadrosu) ya da elendiği tur ve eleyen, çekilmiş bütün turların eşleşmeleri turnuva sayfasındaki satır biçimiyle (amblem 26 px, satır 30 px; ev sahibi sağa dayalı, ortada tarih ya da skor, insan kulüpleri mor, kazanan notu; adlar tıklanınca kulüp sayfası — turnuva sayfasının eşleşme satırlarında da). Lig sütununda tam puan tablosu (POS, TEAM, P, W, D, L, GF, GA, GD, PTS; insan menajerlerin kulüpleri mor, kendi kulübümüz mor ve kalın — bütün tablolarda, maç listelerinde ve fikstürdeki rakip sütununda aynı mor); takıma tıklayınca o kulübün kadrosu açılır; Board Expectation ve performans barı, son 5 form ve sıra grafiği sonra. Avrupa sütununda: evre satırı ("League phase · matchday 3 of 8" ya da tur adı) ve sıramız, hemen altında **36 satırlık tablo** (POS, TEAM, P, W, D, L, GD, PTS; 1–8 yeşil, 9–24 sarı, 25–36 soluk; insan kulüpleri mor, kendi kulübümüz mor ve kalın — bölge renklerinden ayrışsın diye), sonra varsa eleme turları (son tur en üstte: eşleşmeler, tarihler ya da toplam skor, kazanan — bizimki vurgulu) ve MY LEAGUE PHASE (8 maçımız: maç günü, tarih, H/A, rakip, sonuç; tıklayınca rakibin kadrosu). Torbalar ekranda gösterilmez (yalnızca kura kurgusunda kullanılır). Kura çekilmeden önce "The draw is made when the draft closes". Her sütunun başlığında **RULES** düğmesi turnuvanın kurallar penceresini açar (format, kimler katılır, eleme/ödül; Süper Lig için Avrupa'ya gidiş: ilk 4 Champions League, 5–7 Europa League, FA Cup şampiyonu Europa League, şampiyon zaten gittiyse 8.); aynı düğme turnuva sayfasının başlığında da vardır. Kural metni sütunların içinde tekrarlanmaz. Her sütunun başlığı (ya da OPEN düğmesi) **turnuva sayfasını** açar (FM'in Competition › Overview düzeni; ‹ ile geri): başlıkta ad, kupa sahibi ve final tarihi; solda STAGES seçici (lig evresi / play-off / son 16 / çeyrek / yarı / final — kurulmuş olanlar) ve tam tablo — POS · INF (Q1–Q8 son 16, PI play-off) · TEAM · P · W · D · L · GD · PTS, Competitions sütunundaki tabloyla aynı boyama (satır zemini yok; 1–8 yeşil, 9–24 sarı, 25–36 soluk yazı), insan kulüpleri mor ve kendi kulübümüz mor kalın; eleme evresi seçilince eşleşmeler (ilk ayak – rövanş tarihleri ya da toplam skor, kazanan). Sağda FIXTURES / RESULTS: maç günü gezgini (‹ › — lig evresi 8 gün + her eleme ayağı; varsayılan oynanmamış ilk gün) ile o günün bütün maçları (ev · skor · deplasman; takıma tıklayınca kadro), altında PLAYER STATS bloğu (GOALS · AVERAGE RATING · ASSISTS · PLAYER OF THE MATCH · CLEAN SHEETS · YELLOW CARDS — maç motoruyla dolar). Süper Lig için aynı sayfa: tablo ve 38 maç günü. FA Cup için maç günü gezgini yoktur (turla aynı şey olurdu): solda tek geniş panel — STAGES seçici (çekilmiş turlar), seçili turun tarihi ve eşleşmeleri **kura sırasıyla iki sütunda** (8'den çok eşleşmede; tarih ya da skor, kazanan; yarı finalde iki ayak ve toplam skor), altta turun kuralı; sağda **MY CUP RUN**: tur tur rakip (tıklayınca kadro), tarih, sonuç ve Through / Out / CHAMPIONS, altında durum satırı (elendi — tur ve eleyen; kupada; şampiyon → Europa League); PLAYER STATS bloğu sayfanın altında geniş.

![Şema 8 — Competitions](sema_competitions.svg)

### 11.12 SCOUTING

Tek ekran (FM'in Scouting Centre, Players, Recruitment Focus, Coverage, Shortlist sekmeleri bu ekranda toplanır). Üst bilgi şeridi: transfer penceresi durumu, scouting aralığı, scouting bütçesi, transfer bütçesi, wage bill. Solda Recruitment Focuses (lig/ülke + mevki + yaş aralığı odakları), sağda Known Players tablosu — bugün scout listesi, raporlananlar ve tam bilinenler; ileride öneriler (INF · NAME · POSITION · AGE · TYPE · TRANSFER VALUE · REC harf notu · KNOWLEDGE). REC notu ve KNOWLEDGE OVR gizliyken en önemli göstergelerdir: scout kalitesi × bilgi düzeyi → notun doğruluğu. Dünya haritası ve shortlist filtresi karar bekliyor.

![Şema 9 — Scouting](sema_scouting.svg)

### 11.13 TRANSFERS

Alt sekmeler: **Transfer Centre · Clauses** (Director of Football ve Transfer History alınmaz; sorumlu her zaman menajerdir). Üst şerit: **TRANSFER WINDOW · OPEN** (yeşil; kapanış tarihi ve kaç gün kaldı) ya da **CLOSED** (kırmızı; bir sonraki açılış tarihi ve kaç gün kaldı — kuruluş sezonunda oyun açılınca kapalıdır, 1 Ocak yazar ve yanında "new game · first season: squads were built in the draft, no summer window" notu durur), sağda transfer bütçesi. Solda **TRANSFER ACTIVITY**: teklif / karşı teklif sistemi gelince All / In / Out sekmeleriyle mevkiye göre gruplu tek liste (NAME, CLUB, POSITION, STATUS, COST; kabul / bekle / reddet); etkin transfer yoksa liste boştur ("No transfer activity", pencere kapalıysa açılış tarihiyle). Sağda **SHORTLIST**: oyuncu sayfasından eklenen oyuncular (ad, mevki, yaş, CA, PA, değer, ücret, kulüp, INFO; ✕ ile çıkarma; `Club.ShortlistIds`, kayıt ve ağda taşınır). Ağda her insan kendi listesini görür. Clauses sekmesi ve madde sistemi (satış payı, opsiyon, taksit) transfer kararına bağlıdır.

![Şema 10 — Transfers](sema_transfers.svg)

### 11.14 FINANCES

Alt sekmelerin tümü alınır: Summary · Income · Expenditure · Wages · FFP · Debt and Loans · Sponsors and Other · Projection. Bugün ikisi doludur. **Summary**: BUDGET (kasa = transfer bütçesi; sezon dağılımı — toplam, tesis, scouting, coaching, U21, başlangıç transfer kasası, scout görevlerine harcanan), WAGES (yıllık maaş yükü; A takım ve U21 ayrı, aylık karşılığı, en yüksek beş maaş — tıklanınca oyuncu sayfası), LOAN (anapara, aylık faiz ve bir sonraki kesim tarihi, limit ve kalan; Debt and Loans'a düğme). **Debt and Loans**: solda kredi paneli — kasa, anapara ve aylık faiz, limit ve kalan; TAKE A LOAN bölümü (tutar kutusu, %25 · %50 · MAX kısayolları, yazarken canlı faiz bilgisi ya da sınır uyarısı, TAKE THE LOAN) ve REPAY bölümü (tutar, kısayollar, en çok anapara ve kasadaki para kadar — ALL/MAX, REPAY); sağda kısa açıklama. Diğer sekmeler finans sistemiyle gelecek: genel bakiye grafiği, aylık ve sezonluk kâr/zarar, gelir dağılımı (bilet, kombine, TV, forma, oyuncu satışı, ödül) ve gider dağılımı (oyuncu maaşları, primler, teknik ekip gideri, transfer harcaması, scout görevleri, kredi faizi). FFP olup olmayacağı ve Board Request kapsamı açık noktadır.

![Şema 11 — Finances](sema_finances.svg)

## 12. Oyun günlüğü

`SuperLig.log` proje kökünde (exe yanında) her çalıştırmada sıfırlanır. İlke: dünya kurulurken ve draft'ta yapılan **her rastgele seçim ve sonucu** başlık başlık, isim isim günlüğe yazılır; "kod ne yaptı, neden?" sorusu dosyadan yanıtlanabilmelidir. Sonraki her hesap (maç, transfer, moral, finans) kendi bölümüyle buraya yazılacaktır.

Dünya kurulumu bölümleri: ayarlar (seed, eşikler, aday ligler) · veri özeti (ligler; kaleci ekleri, potansiyel, gizli nitelikler, piyasa değeri, yıldız dağılımı) · kamu bilgisi (bant A yıldızlarının tam tablosu — sıra, kulüp, değer, bilgi derecesi, çarpan; draft havuzunun bant × bilgi × mevki dağılımı) · güç grupları (tam tablo) · kura (torba, her deneme, sonuç, 16 kulübün yıldız dağılımı, AI U21 kadroları isim isim) · insan koltukları · fikstür (38 hafta + insan–insan maçları) · takvim · oyun akışı.

Draft bölümleri: her koltuk için scout listesi üretimi (sabit karışım yüzdeleri, bant × bilgi tablosu, bant A'nın adı ve derecesi, B/C/D için mevki kotaları ve havuz büyüklüğü, rastgele seçilen oyuncular) · her istek listesi ekleme/çıkarma satırı (ad, mevki, OVR, yaş, bant, bilgi, değer + maaş; reddedilenler nedeniyle) · her tur gönderilen liste (özet ve tablo) · açık artırma (çakışanlar bant/bilgi ile, kredi kararları, her teklif ve pas, satış/vazgeçme) · liste turları · imza (her imza bant/bilgi ile, kulüp başına özet ve düşenler) · kapanış (ikameler, takviye, insan U21).

Komut satırları oyuncu adıyla yazılır (kimlik numarasıyla değil) ve reddedilen her komut nedeniyle günlüğe düşer ("→ REDDEDİLDİ: …"). Liste ekle/çıkar ve imza seçimi komutları genel satır yerine kendi ayrıntılı satırını yazar. Ağ olayları (katılım, koltuk, anlık görüntü gönderimi, kopma, red) host'un günlüğüne "ağ:" öneki ile düşer; istemcinin günlüğüne kendi uyguladığı komutlar yazılır.

## 13. Açık noktalar

**Draft.** Listeye alınan oyuncunun bedeli piyasa değeri olarak kalacak mı, yoksa bedelsiz + maaş modeli mi denenecek? Kadrosu 18'in altında kalan menajer için sezon başına kadar serbest oyuncu / transfer penceresi mi, yönetim otomatik mı doldursun? Bilgi payları, bant A kotaları, açık artırma artışı ve pazarlık katsayıları oynanarak ayarlanacak.

**U21.** Terfi (U21 → A takımı), satış, U21 maçları ya da ligi; sezon içi gelişim (potansiyele doğru, tesis ve coach etkisi). Sonraki sezonlarda 16–17 yaş üretimi (regen) havuza eklenecek mi?

**Oyuncu değerlendirme.** Nitelik ekran kodları ve Technical/Mental/Physical gruplaması gözden geçirilecek; maç motoru için özet nitelikler (hücum/savunma/fizik endeksi) tanımlanacak mı? Potansiyel formülü ve FM23 birleştirmesinin ince ayarı (FM26'ya göre toplu ±1; FM23'te olmayan genç yıldızlar için elle düzeltme listesi; OVR mevki ağırlıkları). Mevki uygunluğu: niteliklerden 13 mevki için uygunluk türetilip beş kademe renkle gösterilecek (bireysel antrenman bugün mevkiyi ikincil listeye ekler; kademeli uygunluk maç motoruyla). Transfer listelerinde sıralama ölçütü (OVR yokken: nitelik filtreleri + yıldız + değer). Piyasa değerinin OVR'ın dolaylı göstergesi olarak gösterilmesi kabul mü?

**Lig.** ALT grubundaki küçük Eredivisie/Primeira kulüpleri hâlâ zayıf — ALT için alt eşik (Best11 ≥ 70) konsun mu? Küme düşme/çıkma var mı (kapalı lig)?

**Hazırlık maçları.** Hazırlık maçı geliri (bilet) ve kondisyon/sakatlık etkisi; sezon öncesi kampı ve turnuvası; sezon içindeki boş haftalar için yardımcı antrenör önerisi.

**Kupalar.** Sezon geçişinde Avrupa katılımının uygulanması (ilk 4 Champions League, 5–7 ve kupa şampiyonu Europa League; lig dışı yerlerin buna göre azalması), kupa gelirleri, aynı ülke eşleşmesinin tam engellenmesi, Champions League'in yapay zekâ maçlarının simüle edilip edilmeyeceği.

**Transfer.** FM'e yakınlık derecesi: üçlü görüşme, ajan, kiralık, taksit, satış payı, opsiyon maddeleri — hangileri? Pencere tarihleri. Transfer bütçesi formülü (gelirin yüzdesi, devreden bütçe). AI kulüplerin insan takımına teklif yapması.

**Taktik ve maç.** Formasyonlar, roller, takım ve oyuncu talimatlarının kapsamı. Shout listesi ve etkileri (takıma mı oyuncuya mı; sıklık sınırı; kişiliğe göre tepki; devre arası konuşma). Ağda shout host'a komut olarak gider. Maç motoru: 2D görünüm, hız, diğer insan maçını izleme. Rating ölçeği ve form penceresi.

**Antrenman ve staff.** Alanların maç ve gelişim etkileri (maç motoru ve gelişim sistemiyle) — **seans etkileri henüz kodlanmadı**, yalnızca Tactical işler: her seans türünün (Physical, Attacking, Defending, Technical, Possession, Match Practice, Rest) ilgili niteliklere etkisi, yorgunluk (kondisyon) bedeli ve toparlaması, maç formu (Match Practice), sakatlık riski (Physical yoğunluğu, Rest); takım antrenmanı türlerinin niteliklere genel etkisi, yaşla gerileme, yoğunluğun kondisyon ve sakatlık bedeli; Coaching kalitesinin bireysel odak hızına çarpanı. Coaching kaleminden antrenör kalitesinin nasıl türeyeceği (€ → seviye eşikleri) ve antrenman kazançlarına çarpanı.

**Moral.** Moral etkenleri (süre, sonuçlar, maaş, kadro rekabeti, yaş); ayrılma isteğinin eşiği ve sonucu.

**Primler.** Sezon şeması kalemleri ve ödeme zamanı; sezon ortasında değiştirilebilir mi. Maç primi: yalnızca o maça motivasyon, büyüklüğe göre kademeli, azalan getiri ve alışkanlık (sık verilirse etkisi düşer, kesilince moral eksiye döner); üst sınır (bordronun X'i, sezonda N kez); kişi mi takım mı bazlı; kayıpta ödenir mi; AI kulüpler de uygular mı.

**Basın toplantısı.** Ne zaman (her maç mı, önemli maçlar mı; transfer, sezon, kriz); basın sorumlusuna devretme. Etki alanları: oyuncu morali, yönetim güveni, taraftar, rakip motivasyonu, medya ilişkisi, rakip menajerle ilişki (insanlar arası medya savaşı, cevap hakkı). Cevap modeli: her soruya 4–6 hazır cevap, tonu ve etki vektörü; birikimli ama küçük etki, ton tutarsızlığına ceza. Soru bankası: şablonlu (bağlam × değişkenler → 200–300 şablondan binlerce soru), tekrar önleme; gazeteci kişilikleri.

**Menajer.** Yıllık başarı puanı formülü (lig sırası, kupalar, UEFA, finans, hedef aşımı ağırlıkları); kaç sezonluk toplam.

**Gelişim.** Yaş eğrisi, dakika, performans, sakatlık ve antrenman etkileri; sezon içi mi sezon sonu mu.

**Arayüz.** Görsel dil (kulüp renklerine göre tema? alt sekmeler?); oyuncu portreleri ve kulüp logoları (lisans yok → jenerik mi, EA görselleri mi); Squad görünüm seçenekleri ve INF etiketleri; tablo ve sayfa düzeyinde işaretli [?] öğeler.

**Ağ.** Continue beklerken hazır göstergesi (evet); AFK için zorla ilerletme yok, herkes bekler.

**Finans.** Gider defteri: scout görevi ücretleri ve kredi faizi (bugün doğrudan kasadan düşüyor) finans ekranı gelince gider kalemi olarak listelenecek. Sözleşme süresi/yenileme, imza parası, primler. Stad kapasitesi ve gelirlerin başarıya bağlanması (lig sırası, seri, yıldız oyuncu). AI kulüplerin finansı simüle edilir mi. FFP olacak mı. Tesis/scout/coach seviye eşikleri.

**Maç motoru.** Tamamı — tarif bekleniyor.

## Ek A — EA FC ana özet formülleri (kaynak veri bilgisi) ve OVR ağırlıkları

EA'nın 6 kart özeti (PAC/SHO/PAS/DRI/DEF/PHY) ham niteliklerden şu ağırlıklarla hesaplanır (toplam 1.0). **Oyunda hesaplanmaz ve gösterilmez** — Shot Power, Volleys, Curve, Reactions, Interceptions alınmadığı için zaten üretilemez; veri dosyasını anlamak için kaynak bilgisi olarak durur. Kaynak: FIFA/FC topluluğunun EA verisinden çıkardığı bilinen formüller; FC 26 veri setindeki PAC…PHY sütunlarıyla doğrulandı — saha oyuncularının %95–99'unda birebir, kalanı yuvarlama (±1). DRI %97 (FC 26'da Composure 0.05 ile):

| Özet | Formül |
|---|---|
| PAC | 0.45·Acceleration + 0.55·SprintSpeed |
| SHO | 0.45·Finishing + 0.20·LongShots + 0.20·ShotPower + 0.05·Positioning + 0.05·Penalties + 0.05·Volleys |
| PAS | 0.20·Vision + 0.20·Crossing + 0.05·FreeKickAccuracy + 0.35·ShortPassing + 0.15·LongPassing + 0.05·Curve |
| DRI | 0.45·Dribbling + 0.30·BallControl + 0.10·Agility + 0.05·Balance + 0.05·Reactions + 0.05·Composure |
| DEF | 0.20·Interceptions + 0.10·Heading + 0.30·Marking + 0.40·Tackling (EA: 0.30 Standing + 0.10 Sliding; bizde Tackling ikisinin ortalaması) |
| PHY | 0.05·Jumping + 0.25·Stamina + 0.50·Strength + 0.20·Aggression |

**OVR düz ortalama değildir:** mevkiye göre **ağırlıklı ortalama** — `ham = Σ(ağırlık × nitelik) / 100` (iç ölçek 1–99; her mevkide ağırlıklar toplamı 100), sonra **kalibrasyon**: `OVR = Kalibre(ham)` — `GameConfig.OvrCalibRaw/OvrCalibOvr` parçalı doğrusal tablosu (`csv-fm` 16.228 oyuncunun ham puan dağılımını EA OVR dağılımına kantil eşleyerek üretir; tablo yoksa ham puan olduğu gibi). Kaleci dışı mevkiye kaleci (ya da tersi) yazılırsa 25 düşülür. `OvrAdjust` (CSV OVR − ham hesap) csv-fm sonrası ≈ 0. Bir oyuncunun başka mevkideki OVR'ı (`OvrAt`) aynı tabloyla o mevkinin ağırlıklarından hesaplanır. Ağırlıklar FM'in mevki başına anahtar niteliklerine göredir (mental nitelikler dahil; CDM'de regista için pas/vizyon ağırlığı artırıldı) ve oynanarak ayarlanacaktır. Sol/sağ aynı:

| Nitelik | GK | RB | LB | CB | CDM | CM | CAM | RM | LM | RW | LW | ST | CF |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Acceleration | · | 8 | 8 | 3 | · | 4 | 5 | 9 | 9 | 11 | 11 | 6 | 6 |
| Sprint Speed | · | 8 | 8 | 4 | · | · | · | 9 | 9 | 9 | 9 | 6 | · |
| Positioning | · | · | · | · | · | · | 8 | 7 | 7 | 9 | 9 | 14 | 12 |
| Finishing | · | · | · | · | · | · | 7 | 4 | 4 | 10 | 10 | 20 | 12 |
| Long Shots | · | · | · | · | · | 3 | 5 | · | · | · | · | 2 | 3 |
| Vision | · | · | · | · | 7 | 10 | 12 | 5 | 5 | 2 | 2 | · | 8 |
| Crossing | · | 9 | 9 | · | · | · | · | 12 | 12 | 6 | 6 | · | · |
| Short Passing | · | 6 | 6 | 3 | 13 | 14 | 12 | 8 | 8 | 6 | 6 | · | 8 |
| Long Passing | · | · | · | · | 7 | 6 | · | · | · | · | · | · | · |
| Dribbling | · | 5 | 5 | · | · | 5 | 11 | 12 | 12 | 14 | 14 | 5 | 10 |
| Agility | 6 | · | · | · | · | · | 4 | 5 | 5 | 6 | 6 | · | 3 |
| Ball Control | · | · | · | · | 7 | 9 | 10 | 9 | 9 | 9 | 9 | 8 | 12 |
| Composure | 3 | · | · | 4 | 2 | 5 | 7 | · | · | 5 | 5 | 9 | 8 |
| Heading | · | 3 | 3 | 12 | · | · | · | · | · | · | · | 8 | · |
| Marking | · | 10 | 10 | 14 | 7 | · | · | · | · | · | · | · | · |
| Tackling | · | 12 | 12 | 14 | 10 | 6 | · | · | · | · | · | · | · |
| Jumping | · | · | · | 8 | · | · | · | · | · | · | · | 3 | · |
| Stamina | · | 9 | 9 | · | 7 | 8 | · | 8 | 8 | · | · | · | · |
| Strength | · | 2 | 2 | 9 | 4 | · | · | · | · | · | · | 6 | · |
| Anticipation | 6 | 6 | 6 | 10 | 9 | 6 | 4 | · | · | 3 | 3 | 8 | 6 |
| Bravery | · | · | · | 4 | · | · | · | · | · | · | · | · | · |
| Concentration | 6 | 5 | 5 | 8 | 6 | · | · | · | · | · | · | · | · |
| Decisions | 5 | 5 | 5 | 7 | 9 | 10 | 9 | 6 | 6 | 5 | 5 | 5 | 7 |
| Flair | · | · | · | · | · | · | 6 | · | · | 5 | 5 | · | 5 |
| Teamwork | · | 4 | 4 | · | 5 | 6 | · | · | · | · | · | · | · |
| Work Rate | · | 8 | 8 | · | 7 | 8 | · | 6 | 6 | · | · | · | · |
| GK Handling | 14 | · | · | · | · | · | · | · | · | · | · | · | · |
| GK Kicking | 5 | · | · | · | · | · | · | · | · | · | · | · | · |
| GK Positioning | 12 | · | · | · | · | · | · | · | · | · | · | · | · |
| GK Reflexes | 16 | · | · | · | · | · | · | · | · | · | · | · | · |
| Aerial Reach | 9 | · | · | · | · | · | · | · | · | · | · | · | · |
| Communication | 5 | · | · | · | · | · | · | · | · | · | · | · | · |
| One on Ones | 10 | · | · | · | · | · | · | · | · | · | · | · | · |
| Throwing | 3 | · | · | · | · | · | · | · | · | · | · | · | · |
| **Toplam** | 100 | 100 | 100 | 100 | 100 | 100 | 100 | 100 | 100 | 100 | 100 | 100 | 100 |

## Ek B — FM'deki nitelikler ile EA FC'dekilerin karşılaştırması

Kaynak veri EA FC 26'nın 34 niteliği; FM'in nitelik seti farklı (36 saha + 13 kaleci + gizli nitelikler). Aşağıdaki tablolar hangisinin bizde karşılığı olduğunu gösterir. Nitelik seti FM'in setine göre kurulmuştur: EA'dan 27 nitelik (Heading, Marking adlarıyla; Tackling birleşik; Long Throws yok; **EA'da olup FM'de olmayan Shot Power, Volleys, Curve, Reactions, Interceptions, GK Diving alınmadı**) + FM'den alınıp üretilen 6 kaleci niteliği; FM'in mental nitelikleri FM23 verisinden (eşleşmeyenlerde regresyonla) gelir.

#### FM saha oyuncusu nitelikleri → EA karşılığı

| FM (Technical) | EA karşılığı | Durum |
|---|---|---|
| Corners | — (Crossing yaklaşık; EA "Dead Ball" play style) | Yok |
| Crossing | Crossing | Birebir |
| Dribbling | Dribbling | Birebir |
| Finishing | Finishing | Birebir |
| First Touch | Ball Control | Yakın |
| Free Kick Taking | Free Kick Accuracy | Birebir |
| Heading | Heading (EA: Heading Accuracy; bizde adı Heading) | Birebir |
| Long Shots | Long Shots | Birebir |
| Long Throws | — | **Alınmayacak** (nitelik yok; EA "Long Throw" play style'ı var/yok) |
| Marking | Marking (EA: Def Awareness; bizde adı Marking) | Birebir |
| Passing | Short Passing + Long Passing (ayrı kalır) | Yakın |
| Penalty Taking | Penalties | Birebir |
| Tackling | Tackling (EA'nın Standing + Sliding Tackle ortalaması; bizde tek nitelik) | Birebir |
| Technique | Ball Control | Yaklaşık |

| FM (Mental) | EA karşılığı | Durum |
|---|---|---|
| Aggression | Aggression | Birebir |
| Anticipation | — | Eklendi (FM23 / regresyon) |
| Bravery | — | Eklendi (FM23 / regresyon) |
| Composure | Composure | Birebir |
| Concentration | — | Eklendi (FM23 / regresyon) |
| Decisions | — | Eklendi (FM23 / regresyon) |
| Determination | — | Eklendi (FM23 / regresyon) |
| Flair | — (EA Skill Moves ★ ve "Trickster"/"Flair" play style'ları) | Eklendi (FM23 / regresyon) |
| Leadership | — | Eklendi (FM23 / regresyon) |
| Off The Ball | Positioning (EA'da hücum pozisyon alma) | Yakın |
| Positioning (savunma) | Marking (kısmen) | Yaklaşık |
| Teamwork | — | Eklendi (FM23 / regresyon) |
| Vision | Vision | Birebir |
| Work Rate | — ("Relentless" play style) | Eklendi (FM23 / regresyon) |

| FM (Physical) | EA karşılığı | Durum |
|---|---|---|
| Acceleration | Acceleration | Birebir |
| Agility | Agility | Birebir |
| Balance | Balance | Birebir |
| Jumping Reach | Jumping | Birebir |
| Natural Fitness | — (yaşlanma/kondisyon toparlama; bizde üretilebilir) | Yok |
| Pace | Sprint Speed | Birebir |
| Stamina | Stamina | Birebir |
| Strength | Strength | Birebir |

#### FM kaleci nitelikleri → EA karşılığı

| FM (Goalkeeping) | EA karşılığı | Durum |
|---|---|---|
| Aerial Reach | — | Eklendi (FM23 / regresyon) (GK Positioning, GK Handling, Jumping, boy; Cross Claimer / Far Reach) |
| Command of Area | — (GK Positioning yaklaşık) | Yaklaşık |
| Communication | — | Eklendi (FM23 / regresyon) (GK Positioning, GK Handling, Composure, yaş) |
| Eccentricity | — | Eklendi (FM23 / regresyon) (eğilim; Composure, Footwork / Rush Out) |
| First Touch | Ball Control | Yakın |
| Handling | GK Handling | Birebir |
| Kicking | GK Kicking | Birebir |
| One on Ones | — | Eklendi (FM23 / regresyon) (GK Reflexes, GK Positioning, Composure; Rush Out) |
| Passing | Short / Long Passing | Kaleci bloğunda **tek Passing satırı** (ikisinin ortalaması) |
| Punching (Tendency) | — | Eklendi (FM23 / regresyon) (eğilim; GK Handling, Deflector) |
| Reflexes | GK Reflexes | Birebir |
| Rushing Out (Tendency) | — ("Rush Out" play style) | **Alınmayacak** |
| Throwing | — | Eklendi (FM23 / regresyon) (GK Kicking, Strength, Long Passing; Far Throw) |
| — | GK Diving | EA'da var, FM'de yok → **alınmadı** |

#### EA'da olup FM'de doğrudan olmayanlar

| EA | FM'de nasıl | Not |
|---|---|---|
| Shot Power | Yok (Finishing/Long Shots içinde) | **Alınmadı** |
| Volleys | Yok (Technique) | **Alınmadı** |
| Curve | Yok (Technique) | **Alınmadı** |
| Short Passing / Long Passing (ayrı) | Tek "Passing" | Daha ayrıntılı, iyi |
| Standing / Sliding Tackle (ayrı) | Tek "Tackling" | Bizde de tek Tackling (ortalama) |
| Sprint Speed + Acceleration | Pace + Acceleration | Aynı |
| Reactions | Anticipation/Concentration karışımı | **Alınmadı** |
| Interceptions | Anticipation + Positioning | **Alınmadı** |
| GK Diving | Reflexes/Aerial Reach içinde | **Alınmadı** |
| Weak Foot ★, Skill Moves ★, Preferred Foot | Zayıf ayak FM'de "Left/Right Foot" yüzdesi; Skill Moves ≈ Flair | Nitelik değil, oyuncu bilgisi: oyuncu sayfasında gösterilmeye devam eder |
| Play Styles (etiketler: Finesse Shot, Power Header, Long Throw, Dead Ball, Anticipate, Intercept, Relentless, Trickster, Aerial, Cross Claimer, Rush Out, Far Throw…) | FM'de "Player Traits" (Plays One-Twos, Runs With Ball…) | Nitelik değil, oyuncu bilgisi (veride kalır; kaleci üretiminde bonus olarak kullanıldı) |

#### FM'in gizli nitelikleri (ekranda görünmez) — EA'da hiçbiri yok

Consistency, Important Matches, Injury Proneness, Versatility, Dirtiness; kişilik: Adaptability, Ambition, Controversy, Loyalty, Pressure, Professionalism, Sportsmanship, Temperament. Hepsi eklendi — FM23 verisinden, eşleşmeyenlerde regresyon + gürültüyle (bkz. §3.5).

Özet: kaleciye Aerial Reach, Communication, Eccentricity, One on Ones, Punching ve Throwing eklendi (Rushing Out alınmadı); FM'in 13 gizli niteliği eklendi; FM Mental bloğunun EA'da olmayan 9 niteliği (Anticipation, Bravery, Concentration, Decisions, Determination, Flair, Leadership, Teamwork, Work Rate) FM23 verisinden gelir ve OVR'a girer. Alınmayan görünür FM nitelikleri: Corners, Technique, Natural Fitness, Command of Area, Rushing Out; gerekirse aynı yöntemle eklenir.
