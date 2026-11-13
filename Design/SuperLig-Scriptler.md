# SuperLig — Scriptler: hangi dosya ne yapar

Bu belge projedeki bütün C# scriptlerini tek tek tarif eder: dosyanın içinde ne vardır ve oyunda hangi işi görür. Tasarım kararları ve sayılar burada değil, ilgili belgelerdedir (Tasarım, Maç Motoru, Taktik ve Nitelikler, Finans); bu belge yalnızca "hangi kod nerede" sorusunu yanıtlar.

## 1. Genel düzen

### 1.1 Katmanlar

Kod üç katmandır:

| Katman | Yer | Görevi |
|---|---|---|
| **SuperLig.Core** | `SuperLig.Core\` | Oyunun bütün kuralları ve durumu: dünya, kulüpler, oyuncular, takvim, draft, transfer, finans, antrenman, maç motoru, kayıt, ağ. Saf C# (netstandard2.1), Unity'ye hiç bağlı değildir; Unity, konsol ve ağ istemcisi aynı kodu çalıştırır. |
| **SuperLig.Console** | `SuperLig.Console\` | Çekirdeği Unity olmadan deneyen konsol programı: kural testleri, sezon ve maç motoru ölçümleri, veri dosyası araçları. |
| **Unity oyunu** | `Assets\SuperLig\Scripts\Game\`, `Assets\SuperLig\Editor\` | Arayüz (UI Toolkit): kabuk, sayfalar, maç ekranı, ses, amblem ve bayraklar; editör menü araçları. |

Unity projesindeki `Assets\SuperLig\Scripts\Core\` klasörü `SuperLig.Core`'un birebir kopyasıdır (Unity aynı kaynak dosyaları derler). Tek fark eski maç motoru `MatchEngine.cs`'in yalnızca `SuperLig.Core`'da durmasıdır.

### 1.2 Akış

Arayüz dünyayı hiçbir zaman doğrudan değiştirmez. Menajerin her hareketi bir **komuttur** (`Commands.cs`); sayfa komutu `GameBootstrap.Send` ile gönderir, `GameSession.Execute` doğrular ve `World`'ü değiştirir. Çevrimdışı oyunda komut yerel işlenir; çevrimiçi oyunda host uygular ve sıra numarasıyla herkese yayınlar, her uç aynı komutları aynı sırayla kendi dünya kopyasında çalıştırır. Bunun için çekirdek tamamen deterministiktir: aynı seed ve aynı komutlar her makinede aynı sonucu verir (platformdan bağımsız matematik `DMath`).

Gün, bütün insan menajerler CONTINUE deyince ilerler (`GameSession.AdvanceDay`): maçlar oynanır, antrenman, kondisyon, sakatlık, moral, finans, transfer ve takvim işlenir, gelen kutusuna mesajlar düşer.

## 2. SuperLig.Core › Commands

| Script | Görevi |
|---|---|
| `Commands.cs` | Bütün komut sınıfları ve ortak tipler. `Command` tabanı (koltuk numarası) ve ondan türeyen her menajer hareketi: gün akışı (`ContinueCommand`, `CancelContinueCommand`, `MatchReadyCommand`, `AutoPlayCommand`), oyun başı kurulum (`SetupClubCommand`, `SetBudgetCommand`, `SetupDoneCommand`), kuruluş draft'ı (ön seçim, istek listesi, açık artırma teklifi, kredi kararı, pazarlık, doğrudan imza), kadro ve taktik (`LineupCommand`: Quick Pick, diziliş, yer değiştirme, S1–S12 yedek yerleri, kadro dışı, geri alma; `TacticCommand`: yuva, stil, mentalite, talimat; `SquadMoveCommand`: A takımı ↔ U21), maç içi (`MatchSubCommand`, `MatchTacticCommand`, `MatchMoveCommand`, `MatchInstructionsCommand`, `MatchShoutCommand`, `MatchProgressCommand`, `MatchTakeoverCommand` — kopan menajerin maçını yapay zekâ devralır, host koltuk adına üretir —, `MatchBonusCommand`), antrenman (takvim, taktik çalışması, bireysel antrenman), transfer ve scout (teklif, vazgeçme, kısa liste, scout görevi), finans (bilet fiyatı, kredi al / öde), hazırlık maçı ve gelen kutusu yanıtı; çevrimiçi oyunda host'un koltuğu yapay zekâya emanet etmesi / geri alması (`SeatAiCommand`, vekil yönetim). Ayrıca `CommandResult` (başarı / hata + mesaj) ve `IDayProcessor` arayüzü. |
| `GameSession.cs` | Oyun oturumu: `World` + komut işleyici + gün bariyeri + gelen kutusu. `Execute` her komutu doğrulayıp uygular. Koltukların hazır bayrakları (CONTINUE, GO TO MATCH, canlı maçın kilit adım ilerlemesi). Draft'ın bütün akışı: ön seçim, scout listesi, çakışmalar, açık artırma, kredi sorusu, pazarlık ya da doğrudan imza, personel adımı (imzalardan sonra), kapanış (AI kadroları, U21, forma numaraları, Avrupa kurası). Sezon içi transferlerin tamamlanması; transfer listesi ve yapay zekâ kulüplerinin satış teklifleri (gelen kutusu Yes/No), satışın tamamlanması. Maç günü: günün maçları, maç girdileri (kadro yarışmaya göre süzülür: lig ve kupada 9, Avrupa'da 12 yedek), gün sonu simülasyonu (hazırla → arka planda oynat → uygula), sonuçların işlenmesi, yarışma istatistikleri. Günlük kondisyon, maç formu ve sakatlık iyileşmesi (bütün kulüpler), oyun başı taktik kurulumu zorunluluğu ("Set your tactics"), haftalık antrenman zorunluluğu, scout görevlerinin bitişi, Avrupa kupası ve FA Cup turlarının ilerletilmesi, aylık kredi faizi. Gelen kutusu (`InboxMessage`, `Ask` / `Post` / `Broadcast`, Yes/No yanıtları). Ağ için durum özeti (`StateHash`). Vekil yönetim (`SeatAi`, `SetSeatAi`): gelmeyen menajerin koltuğu hazır sayılır, günlük maçı kilitlenir (`CaretakerMatchToday`, `CaretakerMatch`), maç girdisi menajerin taktiği + vekil kadrosuyla kurulur (`MatchInputs`), antrenman şablonla, kadro kaydı kendiliğinden, satış teklifi yok; dönüşte eskiyen sorular kapanır. |

## 3. SuperLig.Core › Data

| Script | Görevi |
|---|---|
| `ClubColors.cs` | Yapay zekâ kulüplerinin gerçek forma renkleri (ana renk + ikinci renk), kod içi tablo: İngiltere'nin dört ligi, Avrupa'nın büyük ligleri ve Avrupa kupası kulüpleri. Tabloda olmayan kulübe 16 çiftlik paletten kulüp kimliğiyle sabit bir çift verilir. İnsan kulüplerinin seçtiği renklere dokunmaz. |
| `CsvReader.cs` | Basit RFC-4180 CSV okuyucu (tırnak içi virgül, çift tırnak, UTF-8 BOM). |
| `FmMerge.cs` | Oyuncu veri dosyasını üreten tek seferlik araç (konsol `csv-fm`): kimlik EA FC verisinden, nitelikler FM23'ten. Oyuncu eşleştirme (ad + doğum yılı + uyruk, bulanık ikinci geçiş), gençlerde FM profilini bugünkü seviyeye kaydırma, eşleşmeyenlerde EA niteliklerini FM ölçeğine kalibre etme ve eksik nitelikleri regresyonla üretme, OVR kalibrasyonu, potansiyel. Çıktı oyunun okuduğu FM biçimli CSV ve bir Markdown rapordur. Oyun sırasında çalışmaz. |
| `GameLog.cs` | Oyun günlüğü: her çalıştırmada sıfırlanan, bölüm başlıklı düz metin dosyası (dünya kurulumu, kura, komutlar, gün ilerlemeleri, maç ve transfer hesapları). Başlatılmadıysa sessizce hiçbir şey yazmaz. |
| `NationFlags.cs` | Uyruk adı → bayrak kodu eşlemesi (Unity'deki `Resources/Flags/<kod>.png` dosyaları için). |
| `PlayerCsvLoader.cs` | Oyuncu dosyasını (`FC26_Oyuncular_FM.csv`, FM biçimi; eski EA biçimi de) okur, oyuncuları ve kulüpleri `World`'e ekler. Kulüp kimlikleri deterministiktir. Eksik türetilmiş sütunları (mevki puanları, kaleci ekleri) üreticilerle tamamlar. |
| `PlayerSearch.cs` | Oyuncu adı araması: aksan ve büyük-küçük harf duyarsız, parçalı ("kyl mba" → Kylian Mbappé), kelime başı isabeti önce, sonra piyasa değeri. Draft, üst şerit araması ve karşılaştırma kullanır. |
| `StaffCsvLoader.cs` | Personel havuzunu okur (`Data/Staff.csv`: ad, ülke, yaş, rol, kalite, 16 nitelik, yıllık maaş) ve dünyaya ekler; dosya yoksa personel sistemi devre dışı. |
| `StadiumData.cs` | Yapay zekâ kulüplerinin gerçek stadı (ad ve kapasite), kod içi tablo. Tabloda olmayan kulübe kadro değerinden türetilmiş bir kapasite ve "kulüp adı + Stadium" verilir. |

## 4. SuperLig.Core › Model

| Script | Görevi |
|---|---|
| `Attributes.cs` | Oyuncunun 42 görünür niteliği (saha, mental, kaleci). İçeride 1–99 ince ölçekte saklanır (gelişim küçük adımlarla işlesin), ekranda FM'in 1–20'si gösterilir (`Fm`). |
| `Budget.cs` | Oyun başı bütçe dağılımı (`ClubBudget`: tesis, U21, personel bütçesi — teknik ekip ve scout yıllık maaş tavanı, yalnız draft'ta; kapanışta kullanılmayanı transfer bütçesine katılır — ve kalan transfer bütçesi; Scout / Coach alanları eski kayıt için, hep 0), kalem sınırları (`BudgetRules`, GameConfig'ten) ve para biçimi (`Money`: "€12.5M", "€850K", yuvarlama adımları). |
| `Club.cs` | Kulüp: kimlik, renkler, stad, kadro ve U21 listeleri, taktik yuvaları, kasa ve finans defteri, krediler (`ClubLoan`: tutar, vade, kalan anapara, taksit, aylık faiz, kalan ay — FM gibi vadeli), antrenman, scout listesi ve görevleri, kısa liste, bilinen oyuncular, biten sezonların menajer başarı puanı (`SuccessSeasons`), yapay zekâ kulübünün stil başına taktik aşinalığı (`AiStyleFam`). `ScoutAssignment` (oyuncu sayfasından verilen scout görevi). |
| `Contract.cs` | Sözleşme şartları: haftalık maaş, bitiş tarihi ve kalan ay ("36 months left"), başlangıç, maaş payı; yapay zekâ oyuncularına sözleşme bitişi. Sözleşme primi yoktur. Oyuncu sayfasının Contract bölümü bunu gösterir. |
| `Draft.cs` | Kuruluş draft'ının durumu: aşama (personel seçimi, ön seçim, scout listesi, açık artırma öncesi, açık artırma, pazarlık / imza), koltuk başına listeler (personel listesi ve seçimleri dâhil), açık artırma kalemleri ve teklifleri, pazarlıklar (`Negotiation`: gizli beklenti, diretme, sabır). |
| `Enums.cs` | Ortak sayılar: mevkiler (`Position`), kulüp güç grubu (`Tier`), ayak, 42 nitelik (`Attr`) ve ekran kodları / adları (`AttrInfo`), mevki grupları, moral ve mutluluk kademeleri, mevki biçimleme yardımcıları. |
| `Finance.cs` | Finans defteri: kalem türleri (`FinanceKind`: gelirler, giderler, kasa hareketleri — alınan kredi anaparası, kuruluş bonservisleri ve draft kapanışındaki yönetim açılış parası Start-up Funds), defter satırı (`FinanceEntry`, kasayı oynatıp oynatmadığıyla) ve yardımcılar (tek kasa, FM gibi; transfer bütçesini — bonservis sınırını — oynatan türler `MovesTransferBudget`; Players Sold gelir, Transfer Fees ve Loan Repayments and Interest — kredi taksiti, faizi ve erken ödemesi — gider). FINANCES sekmeleri bu satırları toplar. |
| `GameConfig.cs` | Bütün ayarlanabilir sayılar (`GameConfig.json`; Unity'de StreamingAssets, konsolda Data). Dosyada olmayan alan varsayılanı alır; her yer `GameConfig.Current`'ı okur. Bütçe, draft, piyasa değeri, maaş, bilgi (scouting), antrenman, sakatlık, finans, seyirci ve maç motorunun bütün düğmeleri (hızlar, mesafeler, olasılıklar, değişiklik kuralları) burada tanımlıdır. Oyunun kültürü (`Culture`, `ApplyCulture`: ondalık nokta, en-GB — bölge ayarından bağımsız). |
| `HiddenAttr.cs` | Oyuncunun 13 gizli niteliği (Consistency, Important Matches, Injury Proneness, Versatility, Dirtiness; kişilik: Adaptability, Ambition, Controversy, Loyalty, Pressure, Professionalism, Sportsmanship, Temperament). Ekranda görünmez; maç motoru, sakatlık ve gelişim kullanır. |
| `Injury.cs` | Sakatlık: ağırlık sınıfı (çok hafif, hafif, orta, ağır), gerçek süre (menajere gösterilmez), biriken iyileşme (`Progress`; günde tedavi hızı kadar) ve ekrandaki daralan süre aralığı için gereken bilgiler. |
| `Knowledge.cs` | Oyuncu bilgisi (scouting): her oyuncunun herkese aynı görünen tanınırlık derecesi (full / good / fair / vague), CA/PA yıldız aralıkları ve nitelik aralıkları, kulübün scout seviyesine göre daralma, kendi kadrosu ve bilinen oyuncuların tam görünmesi. Arayüzdeki bütün aralıklar buradan gelir. Değer görünümü: draft sonrası başkasının oyuncusunda değer aralığı (`ValueRange`, sıralama için ortası) ve maaşın gizliliği (`WageKnown`). |
| `Player.cs` | Oyuncu: kimlik, nitelikler, gizli nitelikler, mevki puanları, OVR ve potansiyel, değer ve maaş, sözleşme, kondisyon, maç formu, moral, sakatlık, ceza, forma numarası, yarışma başına sezon istatistikleri (`CompStats`). |
| `Staff.cs` | Teknik ekip üyesi ve scout (`Staff`: rol — genel koç, kaleci koçu, kondisyon koçu, fizyoterapist, scout —, kalite 1–200, FM gibi 1–20 nitelikler `StaffAttr`, yıllık maaş, kulüp ve sözleşme); rol etiketleri, gösterilen ve ana nitelikler. |
| `Stadium.cs` | Stad: sekiz bölüm (dört tribün × iki kat), bölüm kapasitesi, bilet fiyatı ve taban fiyat; karşılıklı tribünlerin eşliği (`MirrorCode`, `PairName` — dört fiyat grubu). |
| `Transfer.cs` | Sezon içi transfer teklifi (`TransferDeal`): pazarlık turları, durum (görüşülüyor, anlaşıldı, tamamlandı, iptal, başarısız), katılım tarihi; `Sale` = yapay zekâ kulübünün insan kulübünün oyuncusuna teklifi. |
| `World.cs` | Oyun dünyasının tamamı: kulüpler, oyuncular, takvim, fikstürler (lig, Championship, Avrupa kupaları, FA Cup, hazırlık), draft, transferler, maç içi komut kayıtları, kurulum ayarları (`WorldSettings`, seed). Ağda yalnızca host'taki kopya asıldır. |

## 5. SuperLig.Core › Rating

| Script | Görevi |
|---|---|
| `BestXi.cs` | Squad Planner'ın Best XI'i: seçilen dizilişin 11 yerine, yerdeki yıldız toplamını en büyük yapan oyuncu dağılımı (Quick Pick'in açgözlü sırasından farklı olarak en iyi eşleştirme). |
| `GkAttributeGenerator.cs` | EA verisinde olmayan altı kaleci niteliğini (Aerial Reach, Communication, Eccentricity, One on Ones, Punching, Throwing) üretir; CSV'de varsa okunanı kullanılır. |
| `HiddenAttributeGenerator.cs` | 13 gizli niteliği veriden ve seed'li kişilik gürültüsünden üretir; CSV'de varsa okunanı kullanılır. |
| `MarketValue.cs` | Piyasa değeri (bonservis): Transfermarkt değeri varsa o, yoksa OVR, yaş ve mevkiden kalibre edilmiş formül. |
| `PositionFit.cs` | Oyuncunun bir mevkideki gücü: mevki ağırlıklarıyla OVR, doğal tavan, aşinalık cezası; yerdeki yıldız (`StarsAtSlot`). Aşinalık kademeleri (natural, accomplished, competent, unconvincing, awkward); mevki komşulukları ve kroki bitişikliği (`MapNeighbours`). |
| `PositionRatingGen.cs` | Mevki puanlarının (1–20) üretimi: ana mevki 20, EA ikincilleri accomplished, ekler krokide bitişik hücrelerden kademeli (harita bitişikliği; kopuk EA ikinciline köprü hücre); oyuncu başına toplam mevki sayısı dağılımdan çekilir. |
| `PotentialGenerator.cs` | Gizli potansiyel ve CA/PA yıldızları; ekranda gösterilen potansiyel belirsizlik aralığı. CSV'de varsa okunanı kullanılır. |
| `RatingCalculator.cs` | Ham niteliklerden mevkiye göre OVR (FM'in mevki başına anahtar nitelik ağırlıkları, 0–99 ölçeğine kalibre). |
| `SquadCoverage.cs` | Mevki kapsama planı (draft listesi, imza listesi, Squad › Coverage): sahadaki 14 rol için oynayabilen oyuncu sayısı ve yerdeki yıldız ortalaması. |
| `StarRating.cs` | OVR → yıldız (1–5, yarım adım). Menajer OVR'ı görmez, bu yıldızı görür. |
| `WageModel.cs` | Yıllık maaş modeli (OVR, yaş, gürültü) ve maaş yuvarlama. |

## 6. SuperLig.Core › Sim (sezon sistemleri)

| Script | Görevi |
|---|---|
| `AiTactics.cs` | Yapay zekâ kulüplerinin maç günü hazırlığı: menajer karakteri (`AiProfile`), diziliş, kadro (yoğun fikstürde yorgunlar dinlenir), stil, mentalite ve maç talimatları; stilin talimat paketi (`StyleInstructions` — maç içi stil değişiminde de kullanılır). Kulübün stil başına taktik aşinalığı: kurulum kurası (`InitStyleFamiliarity`), haftalık çalışma (`WeeklyStyleTraining`), motor girdisi (`StyleFamiliarityOf`). |
| `Attendance.cs` | Seyirci ve bilet geliri: bölüm bölüm talep (kombine sonrası kalan koltuk × başarıya bağlı taban doluluk × maç önemi × fiyat etkisi × rastgele), maç sabahı kesinleşen seyirci; bilet geliri yalnız maç bileti satışından. |
| `DMath.cs` | Platformdan bağımsız matematik (Exp, Log, Sin, Cos, Atan, Atan2, Pow). Windows ve Mac'te bit bit aynı sonucu verir; maç motoru ve dünyayı değiştiren her hesap bunu kullanır. |
| `DomesticCup.cs` | FA Cup: 64 takımla 3. turdan başlayan tek maçlık turlar, her turun kurası, tarafsız sahada yarı final ve final. |
| `EuroCompetition.cs` | Avrupa kupaları (Şampiyonlar Ligi, Avrupa Ligi): 36 takımlı İsviçre usulü lig evresi, play-off, rövanşlı eleme turları, tek maçlık final; tarih takvimi (`EuroDates`). |
| `Finance.cs` | Kulüp gelir ve giderlerinin günlük akışı: sponsorluk, ürün, kombine, TV, bilet ve maç günü geliri, ödül parası, maaşlar, sezon başı dağılımının aylık işletme payları (kasayı oynatmayan satırlar); her satır deftere ve kaleminin kasasına — işletme akışları genel bakiyeye, bonservis / satış / kredi anaparası transfer bütçesine. Sezon sonu başarı puanı (lig sırası, Avrupa, FA Cup) ve ondan sonraki sezonun sponsorluğu. Ay başında gelen kutusuna giden aylık finans raporunun metni (ayın ve sezonun gelir / gider tabloları, kâr / zarar, kasa durumu). |
| `Fitness.cs` | Kondisyon ve maç formu yüzdelerinin ekran sözleri (Peak condition, Match sharp…). Yaş yükü (30 yaş üstü; kaleci 34): toparlanma, maç içi yorulma, sakatlık riski ve iyileşme çarpanları (`AgeYears`, `AgeRecovery`, `AgeFatigue`, `AgeInjuryRisk`, `AgeHeal`) ve günlük kondisyon kazanımı (`DailyRecovery`). |
| `Fixture.cs` | Lig fikstürü (20 takım, çift devre, Berger tablosu), yarışma türleri (`CompetitionKind`), maç kaydı (`Match`) ve gol (`MatchGoal`). |
| `Friendlies.cs` | Hazırlık maçları: aday rakipler, tarih kuralları, fikstüre ekleme ve iptal. |
| `GameCalendar.cs` | Gün gün ilerleyen takvim: bugün, sezon başı, olay listesi. |
| `IndividualTraining.cs` | Bireysel antrenman: yeni mevki öğrenme ve ek nitelik odağı, günlük ilerleme, tamamlanınca mesaj. |
| `Injuries.cs` | Sakatlıklar: dört ağırlık sınıfının süre pencereleri, sezon başı sakatlıkları, antrenman sakatlığı, günlük iyileşme (fizyo tedavi hızıyla biriken ilerleme) ve ekrandaki daralan süre aralığı. |
| `Lineup.cs` | Kadro ve diziliş: 24 yerlik saha (`PitchSlot`), hazır dizilişler, Quick Pick (`AutoPick`; AI'da eksik kadroyu U21'den tamamlar), yer taşıma ve değiştirme, yedekler S1–S12 ve yarışmaya göre yedek sayısı (`BenchFor`, `ForCompetition`: lig ve kupada 9, Avrupa'da 12). Vekil kadrosu (`Caretaker`): menajerin kadrosu ve şekli korunur, yalnız oynayamayan ve yorgun oyuncunun yerine o yerin en güçlü dinç oyuncusu. |
| `SeasonTickets.cs` | Kombine (sezonluk bilet): sezon başında bölüm bölüm satış (başarı puanı, indirimli fiyat ve rastgele payla), gelir, gelen kutusu tablosu; satılan koltuklar lig maçlarında baştan dolu. |
| `MatchDayPreview.cs` | Maç günü gelen kutusu mesajı: kulübün o günkü maçı (takımlar, yarışma, saat, stad, seyirci), sıra ve puan, form, önceki karşılaşmalar, iki tarafın eksikleri (kulüp o gün oynamıyorsa günün maçları); öbür takvim olaylarının gövdeleri. |
| `StaffDraft.cs` | Draft'ın personel adımı (son adım, imzalardan sonra): koltuk başına ayrık listeler, yıldız bantlarından (4–5★ en az 3, 3–3½★ en az 4, kalanı 2–2½★; `BuildLists`, `BandTakes`, `BandOf`; bant içinde yılan sırası), seç / bırak (sınırlar, yıllık maaşlar personel bütçesine — `ClubBudget.Staff` — sığmalı; `BudgetLeft`), gönderim (kulübe bağlama), otomatik seçim sırası (konsol / deneme). |
| `StaffEffects.cs` | Teknik ekibin ve scoutların etkileri: kalite ölçüsü q = KAPSAMA (`Coverage`: koç başına kapasite, en iyi koç önce, koçsuz oyuncu 0, yardımcı koçlar, baş koç payı — ortalama değil, koç eklemek düşürmez), alan başına antrenman çarpanı, taktik ve bireysel çarpan (kaleci koçu, gençler), toparlanma ve sakatlık riski çarpanları (kondisyon), sakatların günlük tedavi hızı (`TreatmentRates`: fizyo başına 4 sakat, en iyi fizyo en uzun sakata, fizyosuz 0,85), scout seviyesi (6 bölge kapsaması) ve görev sığası; personelsiz oyunda nötr. |
| `Registration.cs` | Kadro kaydı: lig (FA Cup da bu listeyle) ve Avrupa listeleri (20–25 A takımı oyuncusu; 21 yaş ve altı muaf), son gün (ilk maçtan bir gün önce), düzenlenebilirlik (son güne kadar, sonra pencere açıkken), uygunluk, otomatik doldurma (`AutoFillIds` arayüzün AUTO-FILL taslağı için uygulamadan verir). Liste arayüzden SUBMIT ile bütün olarak gönderilir (`RegistrationCommand.Ids`). |
| `ManagerRanking.cs` | Menajer başarı sıralaması (Home › MANAGER RANKING): insan menajerlerin sezon içi başarı puanı — o anki lig sırasının puanı, menajerler arası lig puanı farkı, Avrupa kupasında ve FA Cup'ta ulaşılan en ileri tur. Süren sezon kayıtta tutulmaz, dünyanın durumundan hesaplanır; sezon sonu günü kesinleşen puan kulübe işlenir (`CloseSeason` → `Club.SuccessSeasons`), `History` grafiklerin serisini verir (sezon puanı ve birikimli toplam); `LeagueTable` / `CupTable` penceredeki puan tablosunun satırlarını verir (lig sırası → puan; kupa → şampiyon / ikinci / yarı final / çeyrek final, oyunda olmayan yarışma `Active = false`). Puanlar `GameConfig.Success*`. |
| `MoraleModel.cs` | Oyuncu morali: maç sonucundan, lig sırasından, oynama süresinden etkilenen gizli puan ve kademe. Puanlar aralıktan, oyuncu başına deterministik kurayla (`Pick`, `Salt`, `Unit`, `Band` — maç motoru moralin nitelik çarpanını ve maç başı ruh halini de bunlarla çeker); günlük gevşeme (`Daily`). |
| `Negotiator.cs` | Pazarlık motoru (draft ve sezon içi transfer ortak): kulübün bonservis ve oyuncunun maaş beklentisi, diretme, yumuşama, kabul ya da masadan kalkma, yanıt cümleleri. |
| `SquadNumbers.cs` | Forma numaraları: draft kapanınca klasik ilk 11 numaraları, kalanlar sırayla; sonradan gelen ilk boş numarayı alır. |
| `Tactic.cs` | Taktik: stil (`TacticStyle`), mentalite (`Mentality`), 19 maç talimatı (`Instruction`), diziliş / kadro, öğrenilenden türeyen aşinalık ve günlük değişimi, başka bir stilde görünen aşinalık (`FamiliarityIn` — maç içi stil değişimi), ekranlar için 7 günlük projeksiyon (`ProjectFamiliarity`). Kulübün üç taktik yuvası bu sınıftandır. |
| `Training.cs` | Antrenman: gün gün sabah / öğleden sonra seans takvimi (`TrainingSchedule`), seans türleri, takım antrenmanının beş alan seviyesi ve maça etkisi (`TeamTraining`, `TrainingEffect`; nötr plan `NeutralPlan` — 1 dinlenme günü, 2 Match Practice, 1 Physical, beş alana 1,8'er — ve dengesi `Neutral`; alan başına antrenör çarpanı StaffEffects'ten), maç formu kuralları tek yerde (`SharpnessAfterMatch / AfterBench / AfterRestDay`, kadro ortalaması ve 7 günlük projeksiyon `SquadSharpness / ProjectSharpness`), ekran satır sırası `DisplayRows`, nitelik gelişimi ve antrenman sakatlığı. |

## 7. SuperLig.Core › Sim/Match (maç motoru)

| Script | Görevi |
|---|---|
| `MatchSim.cs` | Oyunun maç motoru: yarım saniyelik adımlarla 105×68 m sahada 2D simülasyon, tamamen deterministik. Bölümleri: kurulum (kadrolar, taktik ve talimatlardan davranış parametreleri, antrenman etkisi); top (oyuncuda, uçuşta, boşta, ölü; aut, korner, kale vuruşu, taç, serbest vuruş, penaltı); oyuncu davranışı ve hareket (takım şekli, destek, boşa koşu, pres, örtme, adam alma, savunma hattı, geçilen savunmacının takibi, açık alanda hızlanma, kaleci); topu tutanın kararı (pas, taşıma, şut, orta, ara pas, uzaklaştırma, bekleme); müdahale ve faul (düello, kart); ruh hali ve bağırışlar; şut (xG, bitirici ve kaleci); değişiklik (5 hak, 3 duraklama, devre arası serbest), sakatlık, yorgunluk, maç sonu; olaylar, canlı ekran kareleri ve kayıtlar; skor tablosunun olay listesi (`ScoreItems`: gol, penaltıdan gol, kırmızı kart, sakatlanıp çıkan — verilen saniyeye kadar). Canlı maç ekranı da gün sonu simülasyonu da bu sınıfı çalıştırır. |
| `MatchModel.cs` | Motorun ortak veri tipleri: olay türleri ve olay (`MatchEvent`; şut olayında vuruşun kale ortasına uzaklığı `Dist`), zincir (kesintisiz sahiplik; haylayt seçimi), takım ve oyuncu istatistikleri, maç raporu (`MatchReport`), taktik kaydı, canlı oyuncu görünümü, skor tablosu olayı (`ScoreItem`), motora verilen takım (`MatchTeamInput`; stil başına aşinalık `StyleFamiliarity`, hazır taktik yuvalarınınki `PresetStyleFamiliarity`), bağırışlar (`Shout`). |
| `MatchRatings.cs` | Motorun sayısal temeli: niteliklerden oyuncu bileşik puanları (1–20), stil + mentalite + aşinalıktan taktik düğmeleri, yer kodlarının koridor ve evre ağırlıkları. |
| `MatchEngine.cs` | Eski maç motoru (top sahipliği zinciri modeli). Oyunda kullanılmaz; yalnızca `SuperLig.Core`'da durur, Unity kopyasında yoktur. |

## 8. SuperLig.Core › World (dünya kurulumu)

| Script | Görevi |
|---|---|
| `WorldBuilder.cs` | Yeni oyun dünyası: CSV → kulüpler ve oyuncular → güç grupları → seed'li kura (lig kulüpleri) → insan koltukları → fikstürler → takvim. Aynı seed aynı dünyayı verir. |
| `DraftGenerator.cs` | Her insan koltuğuna sunulan scout listesini üretir (bantlar, sabit karışım, ön seçimlerin yerine aynı banttan oyuncu). |
| `SquadFiller.cs` | Draft kapanışı: insanların lig kulüplerinden aldığı her oyuncunun yerine, lig dışından nitelik profili en benzer oyuncuyu koyar; AI kadrolarını şablona göre tamamlar. |
| `YouthAcademy.cs` | Draft kapanışında her insan kulübüne U21 kadrosunu kurar (25 genç, mevki şablonuyla, gerçek havuzdan). |
| `EuroDraw.cs` | Avrupa kupalarının kurası: ilk sezon gerçek 2025–26 katılımcıları, sonraki sezonlar lig sıralamasından; torbalar ve maç takvimi. |
| `DevSquadFiller.cs` | Draft yazılmadan önceki geçici test kadrosu doldurucusu. Hiçbir yerden çağrılmaz; silinebilir. |

## 9. SuperLig.Core › Net (çevrimiçi oyun)

| Script | Görevi |
|---|---|
| `NetProtocol.cs` | Ağ kuralları ve mesaj türleri (Hello, Welcome, Cmd, Apply, Reject, Lobby, Resync, Ping / Pong, Notice), protokol sürümü ve oyun sürümü. |
| `CommandCodec.cs` | Komutların ikili kodlaması: tür etiketi + koltuk + alanlar. Yeni komut eklenince buraya da eklenir (etiketler sona eklenir; sıra değişmez). |
| `NetHost.cs` | Host tarafı: asıl dünya, koltuk dağıtımı, istemci komutlarını doğrulayıp uygulama ve sıra numarasıyla yayınlama, katılana tam anlık görüntü, kopan istemcinin aynı token ile geri dönüşü. Maça gitmiş kopuk koltuğun maçını yapay zekâya devretme (`TakeoverCheck` → koltuk adına `MatchTakeoverCommand`, `SubmitFor`; `NetTakeoverSeconds`). Herkese kısa bildirim (`Notice`; kayıt sırasında "Saving game…"). Koltuk eşleme: aynı belirteç → başlamış oyunda menajer adı → ilk boş koltuk. Vekil yönetim: bağlı olmayan koltukları yapay zekâya emanet etme / geri alma (`MissingSeats`, `AiForMissing`, `ReleaseAi`), bağlanan menajerin koltuğunu kendiliğinden geri verme, `Welcome`'da vekil maskesi. |
| `NetClient.cs` | İstemci tarafı: bağlanma, anlık görüntüden dünyayı kurma, komut gönderme, host'un yayınladığı komutları sırayla uygulama; durum özeti tutmazsa yeniden eşitleme isteme; host bildirimi (`Notice` olayı → arayüzde bildirim); `Welcome`'daki vekil maskesini oturuma yazma. |
| `Transport.cs` | Taşıma katmanı: soyut arayüz (`INetTransport`) ve TCP uygulaması (çerçeveli paketler, arka plan okuma, ana iş parçacığında dağıtım); kalp atışı arka plan iş parçacığında (boş çerçeve her `NetPingSeconds`, `NetTimeoutSeconds` sessiz eş düşer — ana iş parçacığı meşgulken de sürer). |

## 10. SuperLig.Core › Save

| Script | Görevi |
|---|---|
| `SaveGame.cs` | Tam kayıt (`.slsave`: ikili + GZip): ayarlar, takvim, bütün kulüpler, bütün oyuncular, fikstürler, draft, transferler, oturum (koltuklar, gelen kutuları). Yüklenince her şey dosyadan gelir; eski sürüm dosyalar için okuma dallanır. Ağda katılana gönderilen anlık görüntü de bu biçimdir. |

## 11. SuperLig.Console

| Script | Görevi |
|---|---|
| `Program.cs` | Konsol giriş noktası. Varsayılan kip çekirdeğin uçtan uca testidir: dünya kurulumu, draft, imza, maç günü, finans, sakatlık, kadro, değişiklik kuralları, kayıt / yükleme ve sezon akışı; her bölüm "→ OK" yazar (`hizli` ile uzun sezon bölümleri atlanır). Araç kipleri: `csv-fm` (veri birleştirme), `csv-turet` (türetilmiş sütunlar), `mevki-yaz` / `mevki-bak` (mevki puanları), `ara` (ad araması), `benzer` (ikame adayları), `tek` (tek kişilik akış), `net` (ağ testi), `vekil` (vekil yönetim denemesi), `ai-menajer` (yapay zekâ menajerin maç içi kararları), `basari <kayıt.slsave>` (kayıt dosyasını açıp menajer başarı sıralamasını ve puan tablosunu yazar; kayda dokunmaz), `kayit-yama <kayıt.slsave> [çıktı]` (önceki sürümün kaydına yapay zekâ kulüplerinin stil aşinalığını kurar ve bugünkü biçimle yazar; üstüne yazarken `.bak` kopyası alır), `mac-kalibrasyon`, `sezon`, `gol-dagilim` (maç motoru ölçümleri; `mac-kalibrasyon … kisa Anahtar=Değer` kısa ölçüm ve o koşuluk GameConfig değeri, `sezon … Anahtar=Değer` aynı biçimde). |
| `AiManagerTool.cs` | Yapay zekâ menajerin maç içi kararlarının ölçümü (`ai-menajer`): yere göre zorla kırmızı kartta karar dağılımı (değişiklik / kaydırma / dokunma), sonraki dizilişler ve menajer dokunmazken aynı maçlar; eksik kalınca stil kurası (maç başındaki stile göre geçilen stil ve aşinalık; aynı maçlar stil kurası kapalıyken); olağan maçlarda skora göre diziliş / stil hamlelerinin sıklığı, eski davranışla gol, şut ve geri dönüş karşılaştırması. Ek argümanlar: `kart` (yalnız kırmızı kart bölümü), `skor` (yalnız olağan maçlar), `hizli`, `Anahtar=Değer` (o koşuluk GameConfig değeri). |
| `MatchCalibration.cs` | Maç motoru ölçümleri: kademe eşleşmeleri (savunma dökümüyle: pas kesme ve kaynağı, yerden pasın sonu, pozisyon türüne göre şut / xG, şut bölgesi dökümü — kale ortasına uzaklığa göre altı bölgede şut ve gol / kurtarış / blok / dışarı payı, isabet oranı, dışarı gidenlerin ceza sahası dışı payı, altıpastan dışarı giden şut), ev sahibi avantajı, stil matrisi, skor dağılımı, örnek maç; sezon simülasyonu (gol, gol atan oyuncu çeşitliliği, şut mesafeleri); gol dağılımı ve hareket yayılımı. |
| `NetTest.cs` | Ağ katmanının loopback testi: aynı süreçte host + iki TCP istemci; katılım, oyun dolu reddi, kurulum komutları, red yolu, durum özeti karşılaştırması, kopma ve geri dönme, sessiz kopma (kalp atışı zaman aşımı), draft ve Continue. |
| `TimeWastingTool.cs` | Zaman geçirme ölçüsü (`zaman` aracı; `Program`'ın parçası): eşit takımlarda Never / Standard / More often — topun oyunda olduğu süre, maç süresi, şut / xG / gol, topa sahip olma, geciktirme kartı; aynı seed'in aynı maçı verdiği denetimi (uzayan devre). `Anahtar=Değer` ile GameConfig alanı o koşu için değişir. |
| `CaretakerTest.cs` | Vekil yönetim denemesi (`vekil` aracı; `Program`'ın parçası): üç menajerli çevrimiçi oyun, draft ayrık listelerle kapatılır; devir kuralları, vekildeki koltuğun beklenmemesi, maç kilidi ve girdisi, canlı hesap = gün sonu tekrarı, sorular / kadro kaydı / satış teklifi, vekil kadrosu, geri dönüş, anlık görüntü ve disk yüklemesi, ağ döngüsü (ada göre koltuk, host devri, vekil maskesi, dönen menajer). |

## 12. Unity › Game (kabuk ve altyapı)

| Script | Görevi |
|---|---|
| `GameBootstrap.cs` | Oyunu ayağa kaldıran MonoBehaviour: ayarları ve CSV'yi StreamingAssets'ten okur, dünyayı kurar, oturumu açar. Üç kip: yerel (çevrimdışı ya da sıcak koltuk), host, istemci. Komut gönderme (`Send`), ağ olaylarının ana iş parçacığında dağıtılması, kayıt / yükleme, kayıt klasörü. |
| `UIShell.cs` | Ana kabuk (UI Toolkit): sol menü, üst şerit (kulüp, tarih, hazır noktaları, arama kutusu, CONTINUE / GO TO MATCH), alt sekme şeridi, sayfa alanı, geri gitme. Sayfaların listesi, onay ve ad sorma pencereleri, kayıt / yükleme / çıkış, AUTOSAVE (her pazartesi mevcut kaydın üstüne, sormadan), gün ilerletme ve maç günü akışı, bağlantı kopması. Host'un MANAGERS penceresi (üst şeritteki HOST göstergesi tıklanınca; kayıtlı çevrimiçi oyun host edilince kendiliğinden): adres, koltuk listesi, AI TAKES OVER FOR MISSING MANAGERS / WAIT FOR THEM AGAIN; vekildeki koltuğun mavi noktası. Maç seyretme: LATEST SCORES'taki WATCH ▶ için seyir sayfasını açar / kapatır (`WatchMatch`, `ExitWatch`), bugün maçı olmayan menajerin skor / seyir örneğini kurar (`EnsureWatchHost`) ve yapay zekâ maçlarını kısa dilimlerle hesaplatır (`PumpLiveScores`). |
| `SetupFlow.cs` | Oyun başı ekranları: ana menü (LOAD GAME, START OFFLINE GAME, START ONLINE GAME, JOIN ONLINE GAME), kimlik (menajer, kulüp adı, kısa ad, renkler, stad adı), lobi ve bütçe dağılımı (transfer, tesis, U21, personel bütçesi slider'ları). |
| `IntroScreen.cs` | Açılış ekranı: süzülen toplar, büyüyen "SÜPER LİG" yazısı, müzik, "PRESS ANY KEY". |
| `SaveBrowser.cs` | Kayıt dosyaları listesi (ad, kulüp, menajer, oyun tarihi, çevrimiçi / çevrimdışı, kayıt zamanı; LOAD ve DELETE); yalnız Saves klasörü — yedekler (Backups) listelenmez, klasör yolu altta yazar. |
| `ClubLogos.cs` | Kulüp amblemleri: StreamingAssets/Logos altındaki PNG'ler (kulüp adından türetilen dosya adı); yoksa renkli harf rozeti. |
| `MatchAudio.cs` | Maç sesleri: topa vuruş, düdük, gol, karışık sırayla çalınan stat atmosferi (çapraz geçiş, golde yükselme). |
| `MatchIcons.cs` | Maç ekranının çizilmiş simgeleri (gol topu, asist kramponu), Painter2D ile. |

## 13. Unity › Game/Pages (sayfalar)

| Script | Görevi |
|---|---|
| `Page.cs` | Bütün sayfaların tabanı (`Page`: başlık, sekmeler, çizim) ve ortak yardımcılar: tablolar, yıldızlar, kartlar, mevki kapsama kutusu ve Best XI çizimi, renk ve biçim yardımcıları. `PlaceholderPage` (henüz dolmamış sayfa). |
| `HomeInboxPages.cs` | Home (FM düzeni: sonraki maç ve önceki karşılaşmalar, takım haberleri, fikstür, sıra grafikli lig tablosu, oyuncu ve takım istatistikleri, yarışmalar, kadro durumu, menajer başarı sıralaması, bakiye grafikli finans, haftalık antrenman ve alan seviyeleri), Inbox (liste + seçili mesaj, Yes/No yanıtları), gelen kutusu metin biçimi (`InboxFormat`: paragraf, vurgu, tıklanır adlar) ve puan tablosu bileşeni (`LeagueTable`: tam, Home için kısa, Competitions için dar sürüm; kısa kulüp adları `Short`). |
| `SquadPage.cs` | Squad: Overview (FM kadro ekranı düzeni), Squad Planner (dizilişe göre yer yer oyuncular), Registration, All Players (nitelikler), U21; Position Coverage. Başka kulübün sayfası (`ClubSquadPage`: Overview, All Players, U21, Fixtures — oyunda maçı olan her kulübün fikstürü). |
| `TacticsPage.cs` | Tactics: 24 yerlik saha, sürükle-bırak ile kadro ve diziliş, yedek şeridi (S1–S9 ve Avrupa için S10–S12), taktik kartı (üç yuva — kurulmamış yuva "+", boş saha, diziliş "----"; aşinalık, stil, mentalite, diziliş, AUTO PICK), maç günü WIN BONUS kartı (taktik kartının altında; kutu vadedilen tutarı gösterir, kısa yollar kutuya yazıp vadeder), maç talimatları penceresi, kadro tablosu (PKD sıradaki maçın kağıdına göre: yurt içinde 9 yedek, S10–S12 kadro dışı görünür), geri alma. |
| `TrainingPage.cs` | Training: Calendar (gün gün sabah / öğleden sonra seans takvimi, fırçayla boyama, » haftayı tekrarla, DEFAULTS, CLEAR NEXT WEEK, taktik çalışması, alan seviyeleri) ve Individual (yeni mevki ve ek odak). |
| `MatchDayPage.cs` | Maç günü: günün bütün maçları (yarışmaya göre gruplu, seyirci) ve ilgili ligin puan tablosu; maç akışının ilk adımı. |
| `ManagerRankingWindow.cs` | MANAGER RANKING penceresi (Home › MANAGER RANKING başlığındaki ›): insan menajerlerin başarı puanı sezon sezon, alt alta iki grafikte (Painter2D) — üstte birikimli toplam (menajer başına ayrı renkte çizgi), altta her sezonun kendi puanı (o da çizgi); solda menajerler, o sezonun puanı ve toplamı; üstüne gelince o sezon işaretlenir. Sol altta POINTS tablosu: lig sırası ve kupa turlarının puanları (oyunda henüz olmayan yarışma soluk). |
| `LeaguePositionsWindow.cs` | LEAGUE POSITIONS penceresi (Home › LEAGUE TABLE'daki ▶): solda ligin kulüpleri (tıkla: seç / çıkar; açılışta insan menajerlerin kulüpleri), sağda seçilenlerin hafta hafta lig sırası grafiği (Painter2D), üstüne gelince o haftanın sıraları. Haftalık sıralar (`Compute`), insan kulüpleri sırası (`HumanIds`) ve grafik (`Chart`) Premier League sayfasıyla ortak. |
| `LatestScoresPage.cs` | Latest Scores: maç sonrasında günün bütün maçları o anki skorlarıyla (durum rozeti FT / canlı dakika; takım adlarının altında golcüler — penaltı "(P)", kaçan penaltı "(missed P)" —, kırmızı kart görenler kırmızı, sakatlanıp çıkanlar turuncu "(inj)"; maç ekranındaki LATEST SCORES kutusu aynı listeyi aynı yazıyla gösterir), ilgili ligin puan tablosu; maç ekranının motorlarını okur, öteki maçları ilerletir. Süren insan maçının satırında WATCH ▶ (maçı seyret — çevrimiçi; maçı biten ya da bugün maçı olmayan menajer). |
| `MatchPage.cs` | Canlı maç ekranı: 2D saha ve oyuncu daireleri, top (havadaki yükseklik, taç atışları), skor ve dakika, hız düğmeleri, haylaytlar, bilgi afişi (kırmızı kart · oyundan çıkan sakatlık · penaltı — sahanın ortasında takım renklerinde), maç içi taktik paneli (değişiklik, kalan hak ve duraklama, mevki değişikliği, stil / mentalite, talimatlar, bağırışlar), olay akışı, istatistikler, oyuncu puanları, taktik kaydı, galibiyet primi. Maç içi taktik penceresinde hazır taktikler (kulübün üç yuvası, 1 · 2 · 3: taslak o taktiğin dizilişine, stiline ve mentalitesine geçer; motor yuvanın kendi aşinalığını kullanır). Çevrimiçi iki insan maçında kilit adım ilerleme (rakip vekildeyse insan–yapay zekâ maçı gibi); ekran bildirimi (duraklama, ekranın tam anı ve hızı; rakip durdurunca "Waiting for <rakip>…", ekran onun durduğu anda bekler). **Seyirci kipi** (LATEST SCORES › WATCH ▶): aynı ekran, maçla ilgili hiçbir düğme yok (komut bloğu ve akış düğmeleri gizli; ses ve EXIT kalır) — ayrı bir sayfa örneği izlenen maçı kendi motoruyla baştan oynatıp şimdiki ana getirir ve o maçın menajerinin ekranını birebir izler (aynı an, aynı hız, ileri sarma; 0,6 sn geriden), menajer durdurunca "Waiting for <menajer>…" yazar; maçı olmayan menajerin skor / seyir örneği (sayfa açılmadan kurulur, yapay zekâ maçları bütçeli ilerler). |
| `MatchScene.cs` | Maç ekranının sahne katmanı: motorun sakladığı kareleri gösterim saatine göre ara değerler, yer yüzdesine çevirir (devre arasında taraflar değişir), yön, topu tutan ve topun yüksekliğini verir. |
| `PlayerPage.cs` | Oyuncu sayfası: kimlik, sözleşme ve antrenör özeti kartları; mevki haritası, nitelikler (bilgi derecesine göre aralıklı), bilgi paneli; kondisyon, antrenman, sözleşme, ceza, form, sezon istatistikleri widget'ları; Contract sekmesi (teklif / pazarlık), scout görevi, kısa liste, karşılaştırma. |
| `ComparePage.cs` | İki oyuncunun karşılaştırması: başlık kartları, mevki krokisi, sekiz eksenli örümcek grafik, nitelik nitelik karşılaştırma. |
| `PlayerCols.cs` | Oyuncu listelerinin ortak sütunları ve sıralama durumu: ad bağlantısı, mevki, yaş, CA/PA aralığı, değer (fiyat etiketi sütunu), maaş, draft düğmeleri. |
| `PriceTag.cs` | Fiyat etiketi: sol ucu sivri, delikli gri etiket; içinde tek değer ya da değer aralığı. Bütün değer gösterimleri bunu kullanır. |
| `PlayerFilter.cs` | Oyuncu listelerinin FILTER penceresi: mevki krokisi, yaş aralığı, transfer / kiralık listesi durumu, en az scout bilgi derecesi, değer, yıllık maliyet, CA ve PA aralıkları; bütün oyuncu listelerinde ortak. |
| `NameLinks.cs` | Metindeki oyuncu ve kulüp adlarını bulup tıklanır parçalara ayırır (gelen kutusu, maç olayları). |
| `Flags.cs` | Ülke bayrağı dokularını yükler ve önbellekte tutar. |
| `SearchPage.cs` | Üst şerit aramasının sonuç sayfası: tüm havuzda ada göre oyuncular. |
| `ScoutingPage.cs` | Scouting: kulübün scout listesi (bilgi derecesiyle), filtreler; başlığın sağında scout kadrosu özeti (sayı, seviye, görev / sığa). |
| `StaffPages.cs` | Personel: ortak sıralanabilir listeler (`StaffTable.List` — `MultiColumnListView`; koçlar 13, scoutlar 4 nitelikle, kalite yıldızı, maaş, sözleşme; başlığa tıklayınca sıralama), draft'ın personel adımı sayfası (`StaffDraftPage`: rol filtresi, HIRE / ✓, sağda MY BACKROOM TEAM paneli — sayılar, rol kutuları, ortalama yıldız, bütçe çubuğu, seçilenler, SUBMIT STAFF) ve menüdeki Staff sayfası (`StaffPage`: özet kutuları + tablolar). |
| `TransfersPage.cs` | Transfers: pencere durumu ve transfer bütçesi, benim teklif görüşmelerim, kısa liste; Clauses sekmesi. |
| `FinancesPage.cs` | Finances: Summary (kasa, aylık kâr / zarar, gelir ve gider kırılımı, bütçeler, kredi, en yüksek maaşlar), Income ve Expenditure (kalem seçimli aylık grafikler), Tickets (stad planı; karşılıklı tribünler birlikte seçilir — dört fiyat grubu), Debt and Loans. FFP ve Projection sekmeleri yer tutucudur. |
| `SchedulePages.cs` | Schedule (Fixtures: bütün maçlar, hazırlık maçı ayarlama — liste ortaktır, başka kulübün Fixtures sekmesini de çizer: `FillFixtures`; Calendar), Competitions (FM düzeni: dört eşit sütun — Premier League, kulübün Avrupa kupası, FA Cup, öbür Avrupa kupası; renkli başlık kartları, dar tablolar) ve Avrupa lig evresi tablosu (`EuroTable`). |
| `CompetitionPage.cs` | Tek turnuvanın sayfası: evre seçici, tablo ya da eleme eşleşmeleri (Premier League'de tablonun altında insan kulüplerinin LEAGUE POSITIONS grafiği), maç günü gezginiyle fikstür ve sonuçlar, oyuncu istatistikleri; FA Cup'ta tur seçici ve kulübün kupa yolu. |
| `CompetitionRules.cs` | Turnuva kuralları penceresi (RULES); format ve katılım bilgisi çekirdekteki sabitlerden okunur. |
| `DraftPage.cs` | Kuruluş draft'ı: OWN PICKS (tüm havuzda arama ve ön seçim) ve SCOUTING LIST (scout listesinden istek listesi), bütçe ve kapsama özeti. `MyDraftListPage`: açık artırmada SEE YOUR LIST — imzalananlar + listedekiler (pick tablosu, salt okunur). |
| `AuctionPrepPage.cs` | Açık artırma öncesi ara sayfa: çakışan oyuncular ve her menajere kredi sorusu. |
| `AuctionPage.cs` | Açık artırma: çakışan oyuncular sırayla, artır ya da pas. |
| `NegotiationPage.cs` | Draft pazarlığı: liste, teklif kartı (bonservis + maaş), yanıt paneli, karşı tarafın şartları. |
| `SigningPage.cs` | Draft'ın doğrudan imza kipi: listedeki oyuncuları açılış şartlarıyla imzalama, sözleşme yılı. |

## 14. Unity › Editor

| Script | Görevi |
|---|---|
| `SceneSetup.cs` | Menü SuperLig ▸ Sahneyi Kur: PanelSettings, tema ve Main sahnesini (UIDocument + GameBootstrap) oluşturur; tekrar çalıştırmak güvenlidir. |
| `FlagUnpacker.cs` | Bayrak PNG'lerini `Editor/Flags.zip`'ten `Resources/Flags`'a çıkarır (boşsa ilk derlemede kendiliğinden; menüden elle de). |
| `FlagImporter.cs` | Bayrak ve yıldız PNG'lerinin içe aktarma ayarları (sıkıştırma ve mipmap yok, bilineer) — küçük simgeler net görünsün. |
| `MatchMovementChecks.cs` | Menü SuperLig ▸ Checks ▸ Match movement: gerçek maç motoruyla yalıtılmış kontroller (tekrarlanabilirlik, kare ve başsız çalışma eşliği, koordinatlar, top sahipliği, maç sonu, karar ve ilerleme ölçümleri). Kayıtlı oyuna dokunmaz. |
| `GameViewNudge.cs` | Boş dosya (eski bir denemeden kaldı); silinebilir. |
