# SuperLig Maç Motoru Akışı — Başlama Vuruşundan Bitiş Düdüğüne

Bu belge `MatchSim`'in çağrı akışını anlatır: hangi fonksiyon nereden, ne zaman çağrılır; oyuncu hareketi ve kararı hangi prosedürde doğar; top hangi durumda hangi rutine girer. Kutulardaki adlar koddaki adlardır (`Behave`, `Decide`, `FlightResolve` …). Eşikler, çarpanlar ve formüllerin tamamı `SuperLig-MacMotoru` belgesindedir; burada yalnız akışı izlemeye yetecek kadarı vardır. Oyunun genel akışı (motoru kimin çağırdığı, sonucun nasıl işlendiği) `SuperLig-Akis-Oyun` belgesindedir.

Şemalarda **yeşil** kutu bir rutin, **turuncu** kutu bir durum, **sarı baklava** karar noktasıdır. Bütün motor tek dosyadadır: `SuperLig.Core/Sim/Match/MatchSim.cs` (Unity kopyası `Assets/SuperLig/Scripts/Core/Sim/Match/MatchSim.cs`); veri tipleri `MatchModel.cs`, bileşik puanlar ve taktik düğmeleri `MatchRatings.cs`.

## 1. Motoru kim çağırır, dış yüzü

Motor iki yerden kullanılır. Gün sonunda **`GameSession.PlayMatchesOfDay`** her maç için `MatchSim.Play(home, away, seed, commands)` çağırır: `Play` = `Begin` + `while (Step()) {}` ve `Report` döner. Canlı ekranda **`MatchPage.Setup`** her maç için bir motor kurar, `Begin` çağırır ve her karede gösterim saatinin `Lookahead` kadar önüne gelene dek `Step` çağırır (izlenen maçta `KeepFrames = true`: her adımın karesi saklanır). Konsol testi ve kalibrasyon aracı da aynı iki yöntemi kullanır. Motorun dışarıya açık yüzü:

| Üye | Ne yapar |
|---|---|
| `Play(home, away, seed, commands)` | Maçı baştan sona koşar; `MatchReport` döner. |
| `Begin(home, away, seed, commands)` / `Step()` | Kurulum; bir adım (0,5 sn). `Step` maç bitince `false` döner. |
| `SeedFor(world, match)` | Maç seed'i (dünya seed'i, maç tuzu, tarih, kulüpler, yarışma, tur). |
| `ApplySub`, `ApplyMove`, `ApplyInstructions` → `SettleInstructions`, `ApplyTactic`, `DebugSendOff` | Maç içi komutlar (canlı ekrandan hemen; gün sonu tekrarında kayıttan sahiplik sırasıyla). Talimat değişikliği 3–5 dakika sonra yerleşir. |
| `Report`, `Clock`, `Time`, `Done`, `HalfTimeReached`, `NextChain` | Rapor ve saat. |
| `KeepFrames`, `Frames`, `FrameAt`, `FrameIndexAfter`, `FrameIds`, `Decisions`, `PassLog` | Maç kaydı (kareler, kararlar, pas günlüğü) — yalnız izlenen maçta. |
| `Live(team)`, `Dials`, `TacticOf`, `PendingInstructions`, `SubsLeft`, `PassStats`, `PlayStats` | Canlı ekranın okuduğu durum. |
| `OnDecide`, `OnFlightEnd`, `DbgCross` | Ayıklama kancaları (harness). |

İç veri: her takım bir `TS` (girdi, düğmeler `D` / `BaseD`, oyuncular `All` / `Pitch` / `Bench`, istatistik, önceki adımın presçisi `Press1`, markaj çiftleri `Marks`, destek rolleri `Support`); her oyuncu bir `PS` (`P` oyuncu, `Row`/`Col` yer, `X/Y` konum, `TX/TY` hedef, `HX/HY` ev yeri, `VX/VY` hız, `SVX/SVY` yumuşatılmış hız, `KX/KY` santra yeri, `Comp` bileşikler, `Energy`, bayraklar `Sprint`/`Chase`/`Carrying`/`Committed`/`Idle`/`MustPass`, sayaçlar `NextDecision`/`TackleCd`/`BeatenUntil`/`DuelUntil`/`BurstUntil`/`ShakeUntil`/`RunUntil`, `Rec` maç kaydı); top tek `Ball` (`State`, `X/Y/Z`, `VX/VY/VZ`, `Holder`, `Receiver`, `Passer`, uçuş `FX0/FY0 → FX1/FY1`, `FT0..FT1`, `Lofted`/`Chip`/`IsShot`/`IsCross`, `Rolled`, `LastTeam`).

## 2. Maç başı: Begin

![Begin](akis_begin.svg)

`Begin` önce bütün hareket ve top durumunu sıfırlar (aynı motor gün sonunda arka arkaya maç oynar), `_rng = new Random(seed)` ve boş bir `MatchReport` kurar. **`Build`** her takım için `TS` kurar: taktik düğmeleri `MatchRatings.DialsOf`, günün takım formu (`Gauss`), ev sahibi çarpanı, taktik aşinalığı; diziliş yoksa ya da 11 kişiden azsa `Lineup.AutoPick`. Her oyuncu için `PS`: bileşikler `MatchRatings.Compute`, yer aşinalığı (`PositionFit.FamiliarityAtSlot` → `FamiliarityFactor`), maç günü rastgelesi (`Noise`, tutarlılığa göre), form (`FormFactor`), enerji = kondisyon, en yüksek hız (`Pace`), tepki süresi (`React`, savunmaya göre), kişisel sapmalar (`Slack`, `NoiseX/Y`), topsuz canlılık (`Tempo`, çalışkanlık), ev yeri `Homes(slot)` (satır → x, sütun → y). `RefreshWide` kanat rollerini (`LoneWide`, `WideAtt`) çıkarır. Sonra `_all` listesi, komut kaydı sahiplik sırasına dizilir, yarı süreleri kurayla belirlenir, `Emit(KickOff)` ve **`SetKickOff(0)`**: `SetRestart(KickOff)` + `KickOffTaker` + `KickOffShape` (her oyuncunun santra yeri `KX/KY`, herkes oraya konur). `Record` ilk kareyi yazar.

## 3. Adım döngüsü: Step

![Step](akis_step.svg)

Her çağrı 0,5 saniyedir ve sıra sabittir:

1. **Komutlar.** Sahiplik numarası gelen kayıtlı komutlar uygulanır (`ApplySub` / `ApplyInstructions` / `ApplyMove` / `ApplyTactic`); süresi dolan talimat paketi `SettleInstructions` ile yerleşir (`DialsOf`, `RefreshMenDials`).
2. **Saat.** `_tm += Dt`. Devre arası: `_tm ≥ _half1` ve şut havada değilse `Emit(HalfTime)`, herkese +5 enerji, `EndChain`, `SetKickOff(1)`. Bitiş: `_tm ≥ TotalSeconds` ve şut havada değilse `Emit(FullTime)`, **`Finish`**, `Done = true`, `Record`, `false` döner.
3. **`UpdateBall`** — top kendi durumuna göre ilerler (bölüm 4). Sahip değiştiyse kaybeden takımın `LostAt` damgalanır.
4. **`Behave`** — her oyuncuya hedef nokta, sprint ve rol (bölüm 5).
5. Adım başı yerleri saklanır (`X0/Y0`), `BlockedBy` temizlenir.
6. **`Move`** — herkes hedefine doğru hareket eder (bölüm 6).
7. **`FlightResolve`** — uçuştaki top oyuncular hareket ettikten sonra çözülür: kesme, varış, hava düellosu, şutun inişi (bölüm 7).
8. Top boştaysa **`TryLoosePickup`** (topa varan aynı adımda alır).
9. Top ayaktaysa **`Decide`** (topu tutan karar verir, bölüm 8) ve **`Tackles`** (yakın savunmacı müdahale dener, bölüm 10).
10. Zincir istatistiği (sahiplik süresi, atağın derinliği), **`InjuryCheck`**, **`AutoSubs`**, **`RefreshResultPts`** (canlı puanın sonuç payı), **`SyncBallPosition`** (top, hareket etmiş oyuncunun önüne), **`Record`** (kare).

## 4. Top: UpdateBall ve durumlar

![Top durumları](akis_top.svg)

Topun dört durumu vardır ve `UpdateBall` yalnız "topu ilerletir"; durum geçişleri başka rutinlerde doğar (şemadaki numaralı geçişler).

- **Held.** Top, tutan oyuncunun 1,4 m önündedir; yön `HeldBallDir` (koşuyorsa koşu yönü, duruyorsa ya da kaleciyse hücum yönü). Tutan sahadan çıktıysa (`Substitute`, sakatlık) `Loose`. Bu durumda her adım `Decide` ve `Tackles` çalışır.
- **Flight.** `FlightTick` topu başlangıç–varış doğrusunda zamanla ilerletir ve yüksekliği (`ApexZ`: havadan pasta uzaklıkla, şutta sabit, üstten kaçan şutta yükselen) verir; bu adımda geçilen parça (`_segX0/Y0 → X/Y`) saklanır ki `FlightResolve` kesmeyi oyuncular hareket ettikten sonra arasın.
- **Loose.** Hız ve sekme fiziği (yere çarpma anı adım içinde çözülür), yerde / havada sürtünme; `OutOfPlay` (taç, korner, kale vuruşu → `SetRestart`), `TryLoosePickup` (1,5 m içindeki en yakın; iki rakip eşitse yazı-tura; 15 sn kimse almazsa en yakın) → `Gain`.
- **Dead.** Gol sonrası: sevinç bitince `BeginKickOffWalk` (herkes santra yerine yürür, top 5 sn'de ortaya taşınır) ve herkes yerine gelince `SetKickOff`. Duran top: `DeadBallTravel` topu yolunda (`_deadPath`) taşır; `_restartAt` gelince ve vurucu topun 2,5 m'sine varınca (en çok 5 sn ek) **`ExecuteRestart`** (bölüm 11).

Topu alan her yol **`Gain(p, turnover)`**'dan geçer: alıcı kimden aldığını hatırlar (`ReceivedFrom`, asist için), `Held` olur, ilk karar zamanı (`NextDecision`) sahiplik türüne, tempoya, zaman geçirme ve kontra talimatlarına, oyuncunun karar niteliğine göre kurulur (kale önünde çok kısa, altıpasta anında; kaleci elle aldıysa topu 3–4,5 sn tutar), ilk dokunuş hedefi verilir (kale önünde kaleye 2 m; kanatta ileri oyuncunun önü açıksa `CarryPoint` ile kararlı sürüş; değilse `SafeDrift` ile rakipten uzağa yarım dönüş) ve sahiplik değiştiyse **`StartChain`** yeni zincir açar (`_turnoverAt`, `Emit(Possession)`).

## 5. Davranış: Behave — herkes nereye koşar

![Behave](akis_behave.svg)

`Behave` iki takım için sırayla çalışır ve her oyuncunun bu adımdaki **hedef noktasını** (`TX/TY`), `Sprint` bayrağını ve rolünü (`DbgRole`, kayıtta görünür) belirler; kimse hareket etmez, hareket `Move`'dadır. Takım başına önce ortak hesaplar yapılır, sonra oyuncu oyuncu dallanılır.

**Ön hesap (takım).** `inPoss` (son dokunan biz miyiz), `dead`, `kickOff`, `celeb`, `holder`, `looseNear` (boş topa en yakınımız); `bx/by` topun 1,5 sn sonraki yeri (uçuşta varış yönü, sürüşte hız yönü — savunma topla değil toptan önce kayar); `oppLine = OffsideLine` (sondan ikinci rakip ya da top). Savunmadaysak **presçi seçimi**: tetik mesafesi (kendi yarı sahada `Press` düğmesine göre, rakip yarıda seçici, top yeni kaybedildiyse geniş), hedef noktası sürücünün 0,5–1,4 sn sonraki yeri, orta stoperlere uzak topa koşmama cezası (`CbPen`), önceki adımın presçisi yapışkan (2,5 m), yorgunluk tetiği kısar (`Tire`), rakip kaleci topu elinde tutuyorsa ya da top kaybından sonraki 2 sn'de "regroup" talimatıysa presçi yok; ikinci presçi 15 m içinden. **Pas okuma (`antic`)**: yerden pas havadayken çizginin kalan parçasına yakın en fazla iki savunmacı çizgiye koşar; aşırtmada varış noktasına yetişebilen iki savunmacı sprint atar. Hücumdaysak **`SupportRoles`** (emniyet geride, bağlantı, çıkış yanda; birkaç saniye yapışkan) ve **koşucular** (`runners`: topu tutan baskısızken hatta yapışıp ara pas bekleyen ileri oyuncular). Savunmadaysak **markaj (`markOf`)**: tehdit listesi (topa ve kaleye yakınlık, boşta olma), savunmacı erişimi `Tether` (markaj niteliği × satır × `Mark` düğmesi), önceki çiftler yapışkan, en çok beş adam, "üçüncü adam kuralı" (ilk presçi topun üstündeyse ikinci presçi boş adamı alır).

**Kaleci.** Topu tutuyorsa `Gain`'de verilen yerinde durur; rakip ceza sahası civarındaysa top–kale doğrusunda öne çıkıp açı kapatır; top boşta ya da uçuştaysa ve rakipten önce varacaksa çıkar (`rush`); şut geliyorsa çizgide topun hizasına; santrada `KX/KY`.

**Saha oyuncusu — şekil tabanı.** Hedef önce ev yerinden başlar ve blok kaymasıyla (topun yeri; hücumda ileri / geniş, savunmada derin / dar; `ShapeShift` ani sıçramayı yumuşatır) kaydırılır; santrada `KX/KY`. Sonra takım topa sahipse hücum dalları, değilse savunma dalları bu tabanı değiştirir.

![Savunma dalları](akis_savunma.svg)

**Savunma dalları (öncelik sırası; ilk tutan uygulanır).** Geçiş gecikmesi: top yeni kaybedildiyse presçi olmayan ileri oyuncular hücum yerlerini korur (`holdPos`). Hat kademeleri: savunma hattı topun gerisinde (`line + Slack`), orta saha hattın önünde, hücum ortası ve kanatlar orta sahanın hemen önünde, forvetler pres düğmesine göre; hedefinin önünde kalan geri koşar. **İlk presçi** (`p == press1`): havadan pasta varış noktasına; topu tutana karşı hedef her zaman topla kendi kalesi arasında kurulur (`GoalDir`), uzaktan gelen presçi sürücüyle kesişme noktasına koşar (4 yinelemeli varış süresi), yetişemeyen presçi örtme kipine geçer (`CoverMode`: sürücünün 0,8 sn sonraki yerinin 3,5 m kale tarafı), arkadan / yandan gelen presçi iç omuz noktasıyla jokey noktasının karışımına (`JockeyMix`) koşar, hedef gövde yarıçapına girmez, kanatta taç tarafına düşmez, sürücüyü karşılayan presçi adımda en çok 0,3 m geriler. **Pas okuyucu** (`antic`): çizgi noktasına sprint. **İkinci presçi** (`press2`): örtme noktası (kale tarafı; ceza sahasında zaten kale tarafındaysa geri koşmaz). **Kaleciye baskı** (`PreventGk` düğmesi): forvet `PreventTarget` ile rakip stoper–kaleci arasına. **Markaj** (`markOf`): adamın kale tarafına ve top tarafına, ceza sahasında dibine. **Bek çıkışı** (`FbEngageNow` → `FbEngage`): kanattaki topu tutana ya da kanada uçan pasın alıcısına 6 m önüne. **Toparlanma koşusu**: kendi yarı sahada topun 8 m içindeki (ve ondan ileride olmayan) orta saha / hücum oyuncusu topun kale tarafına. **Örtücü stoper** (`IsCoverCb`): boşta kalan stoperlerden top–kale doğrusuna en yakını topla kale arasına.

![Hücum kuralları](akis_hucum.svg)

**Hücum dalları.** Topu tutan: taşıma hedefine 3 m kala karar yenilenir; hedefe varmış ve kararı gelmemişse `SafeDrift` ile küçük güvenli kayma. Pasın alıcısı (`_b.Receiver`): varış noktasına sprint. Diğerleri şemadaki sırayla düzeltilir: hatların topun gerisinde erimemesi (forvet / hücum ortası / kanat / orta saha asgari ilerilikleri), genişlik (kanatlar çizgiye, uzak kanat içeri, kanattan kaçış sprinti), beklerin bindirmesi ve ileri çıkışı, stoper sınırları ve artçı savunma, destek rolü varsa **`SupportPoint`** (ayrılmış noktalar çakışmaz), bekin içeriden koşusu (underlap) ve kanat oyuncusuyla koridor paylaşımı, hücum ortasının forvet koridorundan kaçması, kanat oyuncusunun bekin dibinde beklememesi, topu tutandan açılma ve pas hattı kapalıysa açıya kaçma (`GroundLaneMinD`), markajdan sıyrılma (`ShakeX/Y`, 4–6 sn'de bir), ceza sahası doldurma (top son üçlükteyken forvet / hücum ortası / uzak kanat / yakın orta saha yerleri), ver-kaç koşusu (`RunUntil`), koşucuların hatta yapışması, hücumda geri düşmeme, ofsayt sınırı ve hatta bekleyen ileri oyuncunun salınımı (`Sway`).

**Herkes için son adımlar.** Gol sevinci (`celeb`: golcü `_celebKind`'e göre köşe bayrağı / tribün / kale önü / diz kayma / kulübe, takım halka); boş topa en yakın oyuncu topun varacağı yere; ölü topta vurucu (`_taker`), baraj (`_wall`), korner / serbest vuruş dizilişleri (`ShortCornerMate` kısa korner için). `chasing` / `actor` bayrakları (topa / rakibe koşan, topu tutan, alıcı, vurucu, baraj: gürültüsüz ve anında); diğerlerine kişisel gürültü (`NoiseX/Y`). Yerel ayrışma tek sınırlı düzeltmede: komşulardan itiş (topu tutanın 10 m önü boş bırakılır), hedef çakışması, omuz omuza koşuda yana açılma, aynı koridorda arka arkaya koşmama. Hücumda topsuz oyuncu rakibin 5 m'sinden uzağa; savunmada presçi olmayan topu tutanın 4 m'sine girmez (çullanma yok) ve yolu topu tutanın 2,2 m'sinden geçiyorsa 3 m'den dolanır; ileri oyuncu ofsayt sınırının ötesine itilmez. En sonda **`Target(p, ti, tx, ty, react)`** hedefi genel koordinata çevirir (aktörlerde anında, diğerlerinde tepki süresiyle yumuşatılmış).

## 6. Hareket: Move

![Move](akis_move.svg)

`Move` her oyuncuyu hedefine doğru bir adım götürür. Sıra: tempo dalgalanması (`PaceNoise`, 3 sn'de bir), hedefe uzaklık ve sprint kararı (`Sprint` bayrağı, 18 m'den uzak hedef, topla 8 m'den uzak hedef); sürücünün kısa hızlanması (`Burst`: arkadan kovalayan var ve önü açıksa, hıza göre olasılıkla); tempo (sprint / topla / topsuz, uzaklıkla sürekli; santraya yürüyüş; uzaktaki topsuz oyuncu acelesiz; önündeki arkadaşla aynı yönde koşana fren); yerinde durma ve yürüyüş (`Idle` / `idleWalk`: hedef küçük kaymalarda yürünür, çakılı kalınmaz); yorgunluk (`Tire`: enerji 72'nin altında büyür — en yüksek hız, ivme, sprint tabanı ve sprint deposu bundan etkilenir); topla koşma yavaşlığı (`dribble`, taşıma ve hız bileşiklerine göre); hız sınırı `v`; ivme (`accel`, hızlanma niteliği) ve istenen hıza yaklaşma (varışta fren; topu tutana gelen presçi son 3,5 m'de kaçan sürücünün hızını da hesaba katarak frenler); **gövde engeli** (topu tutan geçilmemiş rakibin 1,3 m'sine, rakip topu tutanın 1,3 m'sine giremez; adım teğete çevrilir, `BlockedBy` yazılır — ikili mücadele buradan doğar); adım uygulanır, `CarryM` (topla koşulan metre) ve enerji (koşulan metre ve sürede, dayanıklılığa göre) güncellenir. Döngüden sonra **temas çözümü**: bütün oyuncu çiftleri (takım arkadaşı 2,2 m, rakip 1,4 m, barajda 1,2 m) küçük itişlerle ayrılır; topu tutan ve alıcı itilmez.

## 7. Uçuş çözümü: FlightResolve

![FlightResolve](akis_flight.svg)

Yalnız `FlightTick` bu adımda koştuysa çalışır. Şutsa ve uçuş bittiyse **`ShotLanded`** (bölüm 9). Yoksa önce **yol üstü kesme**: yerden pasta (havadan pasta yalnız son %20'de ve top 1,6 m'den alçakken) her rakip için topun bu adımda geçtiği parçaya göre yeri hesaplanır (rakibin de adım başı → adım sonu yolu), topun çıkış noktasının 1 m'si ve alıcının hizasındaki / arkasındaki markajcı hariç tutulur, uzaklığa ve savunma bileşiğine göre olasılıkla keser (gövdeden geçen top %90); kesen `Gain(d, turnover)` ya da top seker (`Loose`), `Emit(Interception)`. Uçuş bitmediyse çıkılır. **Varış**: alıcı `r`, en yakın rakip `oppNear`. Havadan topta hava düellosu (ortada her zaman; pasta rakip alıcı kadar yakınsa): `Aerial` bileşiklerinin lojistiği, ortada savunmacı avantajlı; kazanan `HeaderChance` (kale yakınında kafa → `Shoot`) ya da `Gain`; kaybeden tarafta `Clearance` ya da ikinci top. Yerden / alçak topta alıcı 3 m içindeyse: rakibin ayağı topun üstündeyse ona da çarpabilir, yoksa kontrol olasılığı (baskı, ceza sahası, havadan düşen top, aşırtma, ilk kontrol niteliği) → başarılıysa `PassesOk`, **`PressBeaten`** (pasçının dibindeki presçiler 1,2 sn geçilmiş sayılır), `HeaderChance` / `Gain(r)`. Alıcı yoksa ya da kontrol başarısızsa rakip topun dibindeyse `Clearance` (orta) / `Gain(opp)`; hiçbiri değilse top düşer ve seker (`Loose`, yükseklikten `VZ`). Her çıkış `FlightEnd(kod)` ile harness kancasına bildirilir.

## 8. Karar: Decide — topu tutan ne yapar

![Decide](akis_decide.svg)

`Decide` her adımda çağrılır ama çoğu adımda hemen çıkar: `NextDecision` gelmediyse — presçi 2,5 m'ye geldiyse 0,8 sn erken, 0,6 sn içinde presçi geleceği belliyse ve topu alalı tek dokunuş süresi (`oneTouch`, karar niteliğine göre) geçtiyse hemen; kaleci topu elinde tutuyorsa baskı onu acele ettirmez. Önce **`TryFeint`** (çalım: taşıyor, 2,6 m'de kovalayan var, 8 sn'de bir, çalım niteliğine göre; taşıma–savunma düellosu; kazanırsa rakip geçilmiş ve 8 m kararlı sürüş, kaybederse top rakibe / açığa) — çalım olduysa bu adımda başka karar yok.

Sonra **seçenek listesi** kurulur; her seçeneğin bir faydası (`u`) vardır:

- **Pas (0)** — her takım arkadaşı için: uzaklık penceresi, kaleciye yalnız kendi üçlüğünde baskıda, ofsayt sınırı; havadan mı (`Direct`), hat açıklığı **`LaneOpen`** (yerden `GroundLaneMinD`: hattın rakibe en yakın geçişi; havadan ayrı), alıcı serbestliği (`recv`: 6 m'deki rakip, `Risk`; havadan pasta uçuş süresince yetişecek rakip), ilerleme (`pf`, `Direct`), kesme pası ve bırakma (`cutBack`, `layOff`; hat payı daha gevşek), kanat değişimi (`switchPlay`), uzaklık çarpanı, alıcının yaratıcılığı; çarpanlar: kontra (`cf`), ilerleme dürtüsü (uzun sahiplik), sürüşten sonra bırakma, kanatta boş adam (`Width`), hücum odağı (`FocusSide` / `FocusWide`), gidip gelen pas cezası, duvar pası primi, **ceza sahası çevresinde pas** (`boxPass`: arkadaşın `Xg`'si topu tutanınkinden iyiyse, `Shoot` düğmesine göre eşik); yasaklar: son 29 m'den tam geriye, ceza sahası içinden uzağa, altıpas çevresinden dışarı. Aday olması için hat açık olmalı (`open > 0,08`) ya da havadan olmalı. **Ara pas (5)**: hatta yapışmış ileri oyuncuya hattın arkasına (`LaneOpenTo`, hat kapalıysa aşırtma `chip`, alıcının hızı, koşunun derinliği).
- **Taşıma (1)** — **`CarryPoint`** en açık koridoru ve boşluğunu bulur; fayda boşluğa, taşıma bileşiğine, sürüş bütçesine (`carryCap`: taşıma, `Risk`, kanat, `Dribble`, kontra; `carryFade` bütçe tükendikçe), peşindeki rakiplere ve yorgunluğa göre; kaleci neredeyse hiç.
- **Şut (2)** — son 39 m'de: **`Xg`** (uzaklık, açı, baskı, tür), uzaklık ve açı kapıları, xG eşiği (baskıda, altıpasta, uzaktan farklı); fayda xG'den, uzaktan şutta `Risk` ve `Shoot`, zayıf pozisyonda `Shoot` düğmesi ("work into box" pası, "shoot on sight" şutu büyütür), altıpasta taban, kesme pasına / bırakmaya gelişte büyük prim.
- **Orta (4)** — kanattan son üçlükte, ceza sahasında arkadaş varsa (orta bileşiği, `Width`, `CrossFreq`, erken orta cezası). **Uzaklaştırma** — kendi üçlüğünde baskı altında en ileri arkadaşa uzun top. **Kaleci dağıtımı** — kısa adres yoksa ya da baskı varsa uzun (`GkLong`), kısa dağıtım talimatında yerden paslar prim.
- **Bekleme (3)** — baskıya, bölgeye ve `TimeWaste`'e göre küçük sabit fayda; önü boş sürücü beklemez.

Duran top vurucusu (`MustPass`) taşıma / şut / bekleme yapamaz. Paslar en iyi dörde indirilir, 0,02'nin altındaki pas / orta / ara pas elenir, kalanlar **softmax (T = 0,12)** ile kuraya girer; seçim `Decisions`'a (maç kaydı) ve `OnDecide`'a yazılır. Dağıtım: `Pass`, taşıma (hedef = koridor, `Carrying`, `Committed`, sonraki karar 0,6–2 sn), `Shoot` (asist: 4 sn içinde pası veren), `Cross`, `ThroughBall`, bekleme (`SafeDrift` 3 m, 0,7 sn sonra yeni karar).

## 9. Vuruşlar: Pass, ThroughBall, Cross, Clearance, Shoot

**`Pass(h, m, lofted)`** önce **`PassOffside`** (alıcı rakip yarı sahada hattın önündeyse pas verilmez / ofsayt), pas sayacı, kanat değişimi damgası; hedef alıcının önü (uçuş süresi kadar), isabet sapması (kısa pas kurma bileşiği, uzun / havadan pas uzun pas niteliği, tempo; taç dibindeki alıcıya içeriden); top `Flight` olur (`FX0/FY0 → FX1/FY1`, hız uzaklıkla, `Receiver`, `Passer`, `_kick`); son üçlükte kısa ileri pastan sonra pasçıya ver-kaç koşusu (`RunUntil`, `RunX/Y`). **`ThroughBall(h, m, chip)`** aynı yolu alıcının koşu yönünde hattın arkasına kurar (yaratıcılık ve kurma niteliğine göre sapma; aşırtmada boy hatası). **`Cross(h, corner)`**: kısa korner talimatı (yakındaki arkadaşa `Pass`), yerden / havadan orta türü (`CrossHigh`), hedef oyuncu (kafacı ya da bitirici), ceza sahasında dokuz aday nokta puanlanır (takım arkadaşı +, rakip −, korner talimatı yakın / uzak direk / ceza sahası önü), orta niteliğine göre sapma; `IsCross`, `Assist`, `Chance` (korner / kafa). **`Clearance(d)`**: kendi kalesi yakınında bazen çizgi arkasına (korner olur), değilse 18–30 m ileri havadan; sahiplik değişirse `StartChain`.

![Shoot ve ShotLanded](akis_shot.svg)

**`Shoot(shooter, type, assist)`** pozisyon türünü kesinleştirir (`LongShot` 25 m üstü, `CutBack` kesme pasına geliş, `OneOnOne` kale önünde baskısız, kafa / korner / penaltı / serbest vuruş dışarıdan gelir), **`Xg`** ile beklenen golü alır, bitirici bileşiği (`fin`), kalecinin kurtarış / hava bileşiği (`gkv`) ve baskıyla gol olasılığını `q` olarak lojistikte birleştirir (`GameConfig` eğimleri); kaleci çıkmışsa (`gkOut`: uçuş süresinde dönemeyecek kadar uzak) kaleyi bulan şut goldür. İstatistik ve zincir damgaları (büyük fırsat `q ≥ 0,20`). Sonuç ağacı: `Rnd < q` → **Goal**; değilse kaleyi buldu mu (bitiriciye göre; kaleci çıkmışsa hayır) → **Saved** (`_saveKind`: tutar / kornere çeler / yumruklar); blok var mı (2,5 m'deki savunmacı ya da `Blockers`) → **Blocked**; %12 **Post**, kalanı **Missed** (`_missOver` üstten, `_missWide` yandan ne kadar). Puanlar ve olay (`Emit(Goal)` / `Emit(Chance)`), sonra topun uçuşu: hedef sonuca göre (ağ, direğin iç yüzü, kalecinin yetiştiği yer, 2,5 m öne, direğin dışından / üstünden), hız türe ve bitiriciye göre; `IsShot`, `Outcome`, `_lastShotTeam`; golde `_scorer` ve sevinç türü.

**`ShotLanded`** uçuş bitince sonucu sahaya işler: **Goal** → top ölü, `EndChain`, `_pendingKickOff` (sevinç 6–9 sn; sonra `BeginKickOffWalk` → `SetKickOff`); **Saved** → tutarsa `Gain(gk)` (elinde bekler), kornere çelerse **`DeflectBehind`** (top direğin yanından çizgi arkasına uçar, çizgiyi geçince `OutOfPlay` korner verir), yumruklarsa öne seker (`Loose`); **Blocked** → %22 `DeflectBehind`, kalanı geriye seker; **Post** → %30 kale vuruşu, kalanı sahaya döner; **Missed** → `SetRestart(GoalKick)`.

## 10. Müdahale ve faul: Tackles, Foul, SendOff

![Tackles](akis_tackle.svg)

`Tackles` top ayaktayken (duran top beklenmiyorsa, kaleci elinde değilse) topu tutana en yakın iki savunmacıyı dener (kaleci yalnız ceza sahasında). Aday gövdeye takılmadıysa (`BlockedBy`) bekleme süreleri aranır (`TackleCd`, `BeatenUntil`); müdahale **fırsatı** her adımda küçük bir olasılıktır (ceza sahasında ve altıpasta büyür, sürücüye karşı büyür, topu yeni alana karşı küçülür, arkadan gelende müdahale niteliğine bağlı, arkadan yetişende büyür, `Tackle` talimatıyla ölçeklenir). Giren müdahalede `TackleCd` kurulur, taşıma bileşiği ile savunma bileşiğinin lojistiği (`MatchDuelSlope`, sert talimat primi) kazananı verir, ikisi de yarım saniye durur (`DuelUntil`; ekranda vurgu), `Emit(Tackle)`. **Faul** olasılığı bölgeye, agresifliğe, gizli "kirlilik" niteliğine, arkadan müdahaleye ve talimata bağlıdır → **`Foul`**: istatistik, olay, kart kurası (kırmızı; sarı — ikinci sarı kırmızı; `SendOff` → oyuncu sahadan, kaleciyse `ReplaceKeeper`, iki takımın düğmeleri `RefreshMenDials` ile eksik / fazla adama göre yeniden kurulur) ve ceza sahasındaysa `SetRestart(Penalty)`, değilse `SetRestart(FreeKick)`. Faul yoksa: savunmacı kazandıysa topu tutan 1,5 sn geçilmiş ve 3 sn müdahale edemez, top %35 savunmacıya (`Gain`) %65 açığa (`Loose`); hücumcu geçtiyse savunmacı 1 sn geçilmiş ve topu tutan hemen yeni karar alır.

## 11. Duran toplar: SetRestart ve ExecuteRestart

![Duran toplar](akis_restart.svg)

Bütün duran toplar **`SetRestart(kind, team, x, y, wait)`**'tan geçer: top ölü, bekleme süresi (santra hariç +1,5 sn; `TimeWaste` ile ölçekli), topun yolu (`_deadPath`: korner / kale vuruşunda önce çizgi dışına, sonra noktaya — ışınlanma yok), vurucu seçimi (korner en iyi orta, serbest vuruş uzmanlık eksi uzaklık, penaltı en iyi penaltıcı, kale vuruşu kaleci, taç en yakın), gerekirse `StartChain`, serbest vuruşta baraj (`_wall`: uzaklığa göre 1–6 kişi, 9,15 m, omuz omuza). Kaynaklar: `OutOfPlay` (taç, korner, kale vuruşu), `Foul` (penaltı, serbest vuruş), `ShotLanded` (kale vuruşu), `SetKickOff` (santra). `Behave` bu sırada vurucuyu topun başına, barajı yerine, hücum ve savunmayı korner / serbest vuruş dizilişine götürür; `UpdateBall` `DeadBallTravel` ile topu taşır ve zamanı gelince **`ExecuteRestart`**: vurucu topun başına, top ayakta; santrada en yakın arkadaşa `Pass`, kornerde `Cross(corner)`, penaltıda `Shoot(Penalty)`, serbest vuruşta uzaklığa ve açıya göre `Shoot(FreeKick)` / `Cross` / pasla başla (`MustPass`), taç ve kale vuruşunda `MustPass` ile `Decide`'a bırakılır. **`SetKickOff(team, shape)`** santrayı kurar (`KickOffTaker`, `KickOffShape` iki takımın başlama dizilişi; gol sonrası `BeginKickOffWalk` ile yürüyerek).

## 12. Adım sonu işleri, devre arası, bitiş

- **`InjuryCheck`** — adıma ölçekli küçük olasılıkla bir takımdan bir oyuncu sakatlanır (sakatlık eğilimi ve yorgunluk ağırlıklı); `Emit(Injury)`; `BestSub` ile değişiklik, yoksa kaleciyse `ReplaceKeeper`, ağır sakatlıkta oyundan çıkar (`RefreshMenDials`), hafifse enerjisi düşer; topu tutuyorsa top boşa çıkar.
- **`AutoSubs`** — 58. dakikadan sonra, top ölüyken, takım başına 5 dakikada bir: en yorgun saha oyuncusu için `BestSub` (yerdeki OVR'ye göre), yeterince iyiyse **`Substitute`** (çıkan dışarı, giren kenardan yerine; `RefreshWide`, `Emit(Substitution)`). Kullanıcı değişiklikleri `ApplySub` → `Substitute` ile aynı yoldan; `ApplyMove` yer değişikliğini `Homes` ile yeniden kurar.
- **`RefreshResultPts`** — her adımda o anki skora göre sonuç payı (galibiyet / mağlubiyet, gol yememe), oyuncunun sahada geçirdiği süre oranıyla; canlı puan `PlayerMatch.RatingAt` bunu `Points`'e ekleyerek gösterir.
- **`SyncBallPosition`** — top, hareket etmiş topu tutanın önüne alınır; vuruş adımında top çıkış noktasında gösterilir.
- **`Record`** — `KeepFrames` açıksa kare: herkesin yeri, hedefi (`TX/TY`), rolü (`DbgRole`), bayrakları (sprint, taşıma, kovalama, hızlanma, geçilmiş), top (yer, yükseklik, durum, havadan / şut / orta), tutan, alıcı, vuran, mücadele edenler, kesen. `Emit` her olayı rapora ve açık zincire yazar.
- **Devre arası** — `Step` başında: `Emit(HalfTime)`, herkese +5 enerji, `EndChain`, `SetKickOff(1)`; motor takımları yer değiştirmez (ekran ikinci yarıyı aynalar).
- **Bitiş** — `Emit(FullTime)`, **`Finish`**: son `RefreshResultPts`, her oyuncuda `EnergyEnd`, sonuç payı puana katılır, 30 dakikadan az oynayanın puanı kısılır; `Done = true`. `Report` artık tamdır: skor, olaylar, zincirler, takım istatistikleri, oyuncu kayıtları — `GameSession.ApplyResult` bunu dünyaya işler.

## 13. Fonksiyon dizini

| Fonksiyon | Çağıran | İş |
|---|---|---|
| `Play` | `GameSession.PlayMatchesOfDay`, konsol, harness | `Begin` + `Step` döngüsü |
| `Begin` | `Play`, `MatchPage.Setup` | sıfırlama, `Build` ×2, yarı süreleri, `SetKickOff(0)`, `Record` |
| `Build` / `Homes` / `RefreshWide` | `Begin`; `ApplyMove`, `Substitute` | takım ve oyuncu durumu; ev yerleri; kanat rolleri |
| `Step` | `Play`, `MatchPage.Tick` | adım sırası (bölüm 3) |
| `ApplySub` / `ApplyMove` / `ApplyInstructions` / `SettleInstructions` / `ApplyTactic` | `Step` (kayıt), `MatchPage.ApplyNewCommands` | maç içi komutlar |
| `UpdateBall` / `HeldBallDir` / `FlightTick` / `ApexZ` / `DeadBallTravel` | `Step` | top ilerletme |
| `OutOfPlay` / `TryLoosePickup` / `Loose` / `DeflectBehind` | `UpdateBall`, `Step`, `ShotLanded`, `Tackles`, `FlightResolve` | boş top, çizgi dışı, sekme |
| `Gain` / `StartChain` / `EndChain` | `TryLoosePickup`, `FlightResolve`, `Tackles`, `ShotLanded`, `TryFeint` | topu alma, sahiplik zinciri |
| `SetRestart` / `SetKickOff` / `KickOffTaker` / `KickOffShape` / `BeginKickOffWalk` / `ExecuteRestart` | `OutOfPlay`, `Foul`, `ShotLanded`, `Begin`, `Step`, `UpdateBall` | duran toplar |
| `Behave` | `Step` | hedefler ve roller (bölüm 5) |
| `OffsideLine` / `SupportRoles` / `SupportPoint` / `PreventTarget` / `FbEngageNow` / `FbEngage` / `IsCoverCb` / `ShortCornerMate` / `Nearest` / `GoalDir` / `Target` | `Behave` (`OffsideLine` ayrıca `Decide`) | davranış yardımcıları |
| `Move` / `Tire` / `SegDist` | `Step` (`Tire` ayrıca `Behave`, `Decide`) | hareket, yorgunluk |
| `FlightResolve` / `PressBeaten` / `HeaderChance` / `FlightEnd` | `Step` | uçuş çözümü |
| `Decide` / `TryFeint` / `CarryPoint` / `SafeDrift` / `LaneOpen` / `LaneOpenTo` / `GroundLaneMinD` / `PassOffside` / `Xg` | `Step`; `Gain` (`CarryPoint`, `SafeDrift`); `Behave` (`SafeDrift`, `GroundLaneMinD`) | karar ve yardımcıları |
| `Pass` / `ThroughBall` / `Cross` / `Clearance` / `Shoot` / `Blockers` | `Decide`, `ExecuteRestart`, `FlightResolve`, `HeaderChance` | vuruşlar (`Blockers`: şut yolundaki savunmacı sayısı) |
| `ShotLanded` | `FlightResolve` | şutun inişi |
| `Tackles` / `Foul` / `SendOff` / `ReplaceKeeper` / `RefreshMenDials` | `Step`; `Foul`; `InjuryCheck`; `SettleInstructions`, `ApplyTactic` | müdahale, faul, kart, eksik adam |
| `InjuryCheck` / `AutoSubs` / `BestSub` / `Substitute` | `Step`; `ApplySub` | sakatlık ve değişiklik |
| `RefreshResultPts` / `Finish` | `Step` | puanlar, bitiş |
| `Emit` / `Record` / `LaneOf` / `PhaseOf` / `Eff` / `Rnd` / `Gauss` / `Gx` / `Gy` | her yerden | olay, kare, koordinat ve nitelik yardımcıları |
