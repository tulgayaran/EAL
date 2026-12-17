# Maç motoru test raporu · 15 Aralık 2026

[Plan](Simulasyon-Plani.md) · [İlk ölçüm](Simulasyon-Baslangic.md) · [Test aracı](../Tools/SimulationBaseline/Program.cs)

**İlk müdahale için iki aday var.** Motor, bazı ara paslarda oyuncuyu pas anında ileri taşıyor. Ayrıca stoperin pozisyon alma becerisi, savunma konumu seçimine doğrudan bağlanmamış. Birincisi gözle görülen bir hareket hatası, ikincisi oyuncu kimliği sorunu. İkisi de savunma çizgisini etkilediği için önce ofsayt anındaki yapay yer değiştirmeyi ayırmak daha güvenilir ölçüm sağlar.

## Deney düzeni

- [Nitelikler](Simulasyon-Nitelikler.csv) için 63 oyuncu ve özellik kombinasyonu, 12 eşlenik tohum ve iki değer ile 1.512 tam maç oynatıldı. Her koşuda yalnız seçilen oyuncu değişti. Genel güçten diğer özelliklere aktarılan toplu etki bu deneyde kapatıldı.
- [Maç senaryoları](Simulasyon-Maclar.csv) için 153 senaryoya 12'şer maç düşüyor. 1.836 tam maçın içinde yinelenen kontroller var. Bunlar 1.836 bağımsız karşılaşma sayılmaz. Toplam 1.544 farklı rapor özeti oluştu. Aynı tohumda nötr talimatların 180 kontrolü de referansla aynı sonucu verdi.
- [Özel kontroller](Simulasyon-Kontroller.csv), [hareket kayıtları](Simulasyon-Hareket.csv) ve [ofsayt deneyi](Simulasyon-Ofsayt.csv) ayrı tutuldu. İlk şuta kadar oynatılan veya tek adımda durdurulan tekrarlar tam maç sayılarına eklenmedi.
- Dünya tohumu 2026. Her 4 tohumda sırayla Bournemouth–Aston Villa, Aston Villa–Bournemouth, Arsenal–Hull City ve Hull City–Arsenal oynadı. Kimlikler sırasıyla 499, 501, 500 ve 509. Tarafsız saha, dengeli mentalite, 4-3-3, tam aşinalık ve sabit kadro kullanıldı. Bir senaryonun açıkça değiştirdiği koşullar bundan ayrıdır. İlk taraf deney takımıdır.
- Ana senaryolarda oyun ayarları kullanıldı. Oyuncu, kulüp ve ayar değişiklikleri test sürecinin belleğinde kaldı. Bu dosyalar oyun ayarı veya kariyer kaydı içermez.
- Aynı başlangıç tohumu kararlar değiştikten sonra aynı pozisyonları garanti etmez. Rapor farklılığı bir etkinin varlığına işaret eder. Etkinin doğru yönde ve yeterli büyüklükte olması için sahadaki göstergeler ayrıca incelendi. Özellikle seyrek olaylar ve gol farklarında bu örneklemle kesin denge kararı verilemez.

## 1. Ofsayt anındaki hız sıçraması

Maç başına ilk tarafın sahadaki kaleci dışı oyuncularının ardışık 0,5 saniyelik konumları incelendi. Duran toplar ve oyuncunun sahada olmadığı kareler ayıklandı. 11 m/sn inceleme eşiğidir. Oyunculara bir hız sınırı uygulanmadı.

- 142.881.412 konum adımının 49'unda 11 m/sn aşıldı. **49 olayın tamamı pas anında alıcıda oluştu.** Her maç tekrar oynatılıp rapor özeti ve tepe hızın aynı olduğu doğrulandı.
- İkinci tekrarda önceki karede alıcının konumu, topun konumu ve topu tutan oyuncu eşleştirildi. Sadece pasın çıktığı adımda `MatchOffsideNudge` sıfırlandı. Aynı oyuncuya aynı anda pas atıldı. 49 olayın hepsi 11 m/sn altına indi. Ortalama hız 11,43'ten 6,59 m/sn'ye düştü. Fazladan ileri kayma ortalama 2,49 metreydi.
- Örnek olarak 41006 tohumunda Aston Villa'nın 62350 numaralı oyuncusu maç saati 13:04'te, iki kanada odaklanma talimatıyla 7,20 → 12,10 → 7,12 m/sn dizisini gösterdi. Kaydırma kapalıyken ortadaki değer 7,13 m/sn oldu.
- [MarkOffside](../SuperLig.Core/Sim/Match/MatchSim.cs) koşucuyu 2,5 metreye kadar ileri, savunma çizgisini 1,75 metreye kadar öne taşıyabiliyor. Kaydırma kapalıyken bu 49 adımın hiçbirinde yeni ofsayt işareti konmadı. Bu sayı hakemin çaldığı ofsayt sayısıyla eşdeğer değildir. Sadece ayarı sıfırlamak kurala da etki eder.
- Düzeltme deneyinde erken çıkış, koşunun zamanlamasından doğmalı. Pas anında oyuncu ve savunma konumları sabit kalmalı. Sonra pasın çıktığı anda top, ikinci son rakip ve koşucunun gerçek konumlarıyla karar ölçülmeli. Kaçan ofsaytlar ve gereksiz bayraklar ayrı sayılmalı.
- Ayrıca her iki adımda da en az 3 m/sn hızla 135 dereceden fazla yön değişimi 51 kez görüldü. Bunlar henüz tek tek sınıflandırılmadı. İvmelenme ve fren eşikleri konumdan türetilen tarama göstergeleridir.

## 2. Oyuncu kimliği ve kaleci

47 görünür ve 13 gizli özellik test edildi. Pozisyon alma stoperde ve kalecide, zayıf ayak kanatta ve stoperde ayrıca ölçüldü. Ekran ölçeğinde 5 ve 18, zayıf ayakta 1 ve 5 karşılaştırıldı.

| Bulgu | Gözlem ve yorum |
| --- | --- |
| Stoper ve kaleci | Positioning değişikliği stoperde 0/12, kalecide 12/12 maç raporuna yansıdı. Önceki 48 çiftte stoperin konumu da aynıydı. |
| Markaj ve müdahale | Stoperin maç başına kazandığı ikili mücadele markaj deneyinde 9,25 → 10,92, müdahale deneyinde 9,75 → 11,42 oldu. Doğru yer seçimi ayrıca ölçülmeli. |
| Dayanıklılık | Orta sahanın bitiş enerjisi 29,17 → 41,56 oldu. |
| Teknik ve fiziksel özellikler | Teknik, denge, uzun taç, liderlik ve doğal kondisyon denenen rollerde 0/12. Aktif maç hesaplarında bu özelliklerin kendisine doğrudan başvuru bulunamadı. Doğal kondisyonun maçlar arasındaki toparlanma etkisi ayrıca incelenmeli. |
| Takım oyunu | Orta sahada 0/12. [MatchRatings](../SuperLig.Core/Sim/Match/MatchRatings.cs) pres bileşenini hesaplıyor. Aktif presçi seçiminde bu bileşenin tüketildiği bir çağrı bulunamadı. |
| Kaleci | Refleks ve top tutma ayrı ayrı 12/12 raporu değiştirdi. Ceza sahası hâkimiyeti, sıra dışılık, ayakla vuruş, öne çıkış ve elle dağıtım ayrı ayrı 0/12. GkDist hesaplanıyor. Aktif pas hatasında genel pas veya oyun kurma puanı kullanılıyor. |
| Zayıf ayak | Kanatta 0/12, sol stoperde 2/12. Etki ters ayakla orta ve ters taraftaki stoperin acele pası gibi dar bağlamlarla sınırlı. |
| Kararlılık | Kenar komutu yokken 0/12. Aynı orta sahaya beşinci topa sahip olma zincirinde takımın azarlandığı deneyde ilk 12 tohumun 11'inde, toplam 48 tohumun 44'ünde rapor değişti. Kodda tepki 10 dakika gecikmeli. |
| Gizli özellikler | Tutarlılık 12/12, sportmenlik dışı sertlik 5/12. Kalan 11 özellik bu düzenekte 0/12. Sakatlığa yatkınlık, sakatlık olayı seçilince oyuncu seçim ağırlığını etkiliyor. Önemli maçlar ve kariyer kişiliği için bu test yeterli değil. |

Tüm görünür özellikleri her pozisyonda veya gizli kişilik değerlerini her maçta skor çarpanına dönüştürmek uygun olmaz. İlk öncelik, özelliğin doğal olarak devreye gireceği aksiyonu sınamak.

## 3. Taktiklerin şut sonucuna doğrudan etkisi

Gegenpres ve topa sahip olma eşleşmesinde 48 ilk şut iki kez oynatıldı. Sadece `MatchTacticTrade` katsayıları ikinci koşuda sıfırlandı. Şut zamanı, oyuncu ve şut türü ile önceki karede bütün oyuncuların konumları, top ve top sahibi aynı kaldı.

**38/48 şutta hesaplanan gol olasılığı değişti.** Tohum 51009, saniye 21, oyuncu 22380, bire bir pozisyon. Mevcut olasılık %50,57, doğrudan taktik payı kapalıyken %54,58. Bu, gerçekleşen gol sayısı farkı değildir. [ChanceTrade ve şut hesabı](../SuperLig.Core/Sim/Match/MatchSim.cs) iki takımın taktik farkını vuruş olasılığına da ekliyor. İlk öneri, taktiğin yarattığı alan, baskı ve şut kalitesini ayrı ölçüp doğrudan düzeltmenin aynı etkiyi tekrar sayıp saymadığını araştırmak.

## 4. Stil, diziliş ve mentalite

Beş stil birbiriyle 25 farklı sırada oynadı. Her satır 60 koşunun ortalaması. Beş saniyede geri kazanım, rakip yarı alandaki kayıplardan sonra yine rakip yarı alanda geri alınan topların oranı. Son sütun, motorun presi aşan pas olarak işaretlediği olaylardan sonraki on saniyede rakibin şut çektiği pencere sayısıdır. Bir şut birkaç pencereye girebilir.

| Stil | Şut | Rakip şutu | Genişlik m | Geri kazanım | Bitiş enerjisi | Şutlu pencere |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Gegenpres | 9,80 | 7,85 | 48,41 | %20,3 | 33,81 | 2,30 |
| Topa sahip olma | 8,87 | 6,80 | 47,87 | %16,9 | 41,15 | 1,68 |
| Kanat oyunu | 7,93 | 7,02 | 52,48 | %8,1 | 41,05 | 0,08 |
| Kontra | 7,73 | 7,15 | 49,12 | %7,9 | 44,77 | 0,02 |
| Derin savunma | 6,13 | 7,92 | 46,87 | %6,3 | 46,11 | 0,00 |

Gegenpres daha çabuk top kazandı, daha çok enerji harcadı ve daha çok şut verdi. Son 15 dakikadaki ortalama kayıp 6,65 ve 6,11 puandı. Pres kırılma sayacı düşük baskıda devreye girmediği için derin savunmanın sıfırı, rakibin hiç savunmayı geçemediği anlamına gelmez. Kanat oyununda en belirgin fark genişlikti. Maç başına orta sayısı 20,52 ile topa sahip olmanın 22,32 ortasının altında kaldı.

Beş mentalite arasında çok savunmacıdan çok hücumcuya geçince rakibe verilen şut 7,75 → 8,67, en gerideki saha oyuncusunun kendi kale çizgisine ortalama uzaklığı 31,86 → 33,83 m ve bitiş enerjisi 46,12 → 35,86 oldu. Hücumcuda 9,17, çok hücumcuda 8,50 şut gözlendi. Her artış daha fazla şut getirmedi.

Dokuz dizilişte ilk 11'in kimlikleri sabit tutularak motorun Refit yerleşimi çalıştırıldı. 3-4-3'te topun arkasında ortalama 4,48 oyuncu kalırken 4-1-4-1'de 5,03 oyuncu kaldı. Rakip şutları 11,00 ve 7,17 oldu. Aynı 4-3-3 tekrar uygulandığında Aston Villa'da iki oyuncunun yeri değişti. Diğer üç kulüpte yer değişmedi. Dolayısıyla diziliş testi mevki uyumunun ve oyuncu atamasının etkisini de içeriyor.

## 5. On beş talimatın 59 kademesi

Her satırda sadece ilgili talimat değişti. Sayılar en düşük, normal ve en yüksek kademeyi gösteriyor. Beş kademeli talimatların ara değerleri de [maç tablosunda](Simulasyon-Maclar.csv) yer alıyor. Sayaçlar ilk takımın maç ortalaması veya belirtilen oranıdır.

| Talimat | Ölçü | Düşük | Normal | Yüksek |
| --- | --- | ---: | ---: | ---: |
| Hücum genişliği | Top bizdeyken genişlik, m | 42,57 | 47,24 | 51,71 |
| Tempo | Topu bırakma süresi, sn | 3,15 | 2,81 | 2,42 |
| Zaman geçirme | Topun oyunda kaldığı süre, sn | 3.952 | 3.953 | 3.614 |
| Top sürme | Çalım denemesi | 12,00 | 18,75 | 26,75 |
| Pas uzunluğu | Uzun top | 11,92 | 20,17 | 53,92 |
| Müdahale | Faul | 12,67 | 16,33 | 25,67 |
| Savunma çizgisi | En gerideki saha oyuncusu, m | 28,87 | 32,82 | 36,42 |
| Pres | İlk presçi rolü görülen rakip kontrol kareleri | %38,1 | %56,6 | %71,4 |
| Hücum geçişi | Motorun saydığı kontra | 0,25 | 0,25 | 1,17 |
| Sabır | Orta | 30,00 | 22,67 | 14,92 |
| Hücum odağı | Sol / sağ koridordan son üçlüğe giriş | 8,08 / 5,17 | 7,00 / 6,83 | 4,50 / 10,33 |
| Markaj | Rakipte top varken markaj rolündeki oyuncu | 1,37 | 1,35 | 1,36 |
| Savunma geçişi | Beş saniyede önde geri kazanım | %10,1 | %15,1 | %22,0 |
| Pas alımı | Ara pas | 6,83 | 10,83 | 12,25 |
| Uzaktan şut | Uzak şut | 0,08 | 0,25 | 1,17 |

- **Markaj** için kişi sayısı yeterli bir ölçü değil. Rakibe uzaklık, rakibin dönmesine izin verilen süre ve arkada bırakılan alan ölçülmeli. En düşük zaman geçirme ile normal seviye arasındaki fark da çok küçük.
- **Gegenpres ve geri çekilme talimatı** birlikte verildiğinde aynı topa sahip olma rakibine karşı hızlı geri kazanım %19,4'ten %14,3'e indi. Yüksek hat ve düşük pres birlikte verildiğinde son adam 36,39 m'deyken ilk presçi oranı %46,0 oldu.
- Hücum odağı sayısal olarak artan bir şiddet değildir. Sırasıyla sol, iki kanat, karma, merkez ve sağ yönü seçer.

## 6. Kondisyon, keskinlik, moral ve antrenman

Bu bölümde ilgili giriş tüm ilk 11'de değiştirildi. Etkiler tek bir oyuncuya mal edilemez.

| Değişiklik | Maç sonu enerji | Takım şutu | Rakip şutu |
| --- | ---: | ---: | ---: |
| Kondisyon 60 → 100 | 24,54 → 53,31 | 4,33 → 11,75 | 11,67 → 6,67 |
| Maç keskinliği 20 → 100 | 33,45 → 43,43 | 7,50 → 8,75 | 8,25 → 6,58 |
| Moral çok kötü → mükemmel | 40,07 → 41,31 | 7,08 → 9,67 | 8,00 → 8,58 |
| Son beş maç notu 6,0 → 7,6 | 40,39 → 40,51 | 7,17 → 8,17 | 8,17 → 6,42 |
| Yaş 22 → 35 | 41,57 → 34,64 | 8,17 → 7,17 | 7,92 → 8,75 |
| Sakatlık dönüşü kapalı → açık | 41,02 → 37,84 | 7,58 → 7,33 | 7,83 → 5,83 |

Kondisyon 60'tan 100'e çıkınca canlı oyunda 5,5 m/sn üzerindeki takım mesafesi 6,33 km'den 19,08 km'ye çıktı. **Bu farkın büyüklüğü kalibrasyon adayı.** Keskinlik hem uygulama kalitesini hem yorulmayı etkiliyor. Altı moral kademesinde sonuçlar düzenli ilerlemedi. Moral puanının sezon içinde nasıl oluştuğu bu tek maç testiyle doğrulanmadı. Form yıldızı ile son beş maç notu ayrı değiştirildi.

Beş antrenman alanını ayrı ayrı 0 ve 100'e getirip diğerlerini nötr bıraktık. Bunlar programın gerçek haftalık kazancı değil, motorun uç düzey tepkileridir.

| Alan | 0 → 100 düzeyinde gözlem |
| --- | --- |
| Hücum | Şut sayısı 8,83'te kaldı. Vuruş olasılıkları toplamı 1,03 → 1,39 oldu. |
| Savunma | Rakip şutu 7,50 → 6,00 oldu. |
| Topa sahip olma | Tamamlanan pas oranı %80,5 → %81,1 oldu. |
| Teknik | Çalım kazanma oranı %40,4 → %50,0 oldu. |
| Fizik | Bitiş enerjisi 37,86 → 47,71 oldu. |

Kondisyon 70 ve keskinlik 50 başlangıcından 2 ve 6 gün boyunca sabah seçili seans, öğleden sonra dinlenme uygulandı. Antrenör çarpanı 1. İki gün tam dinlenme 95,02 kondisyon ve 49 keskinlik, maç pratiği 83,00 ve 53 verdi. Altı günde aynı sonuçlar 100 ve 47 ile 98,80 ve 59 oldu. Fizik çalışması altı günde 99,89 kondisyona ulaştı. Yoğun programın bedeli için gerçek maç yükü, antrenörler, sakatlıklar ve bireysel çalışma ile haftalık test gerekiyor.

## 7. Top, kaleci, olaylar ve yıldız dengesi

- 300 stil karşılaşmasında iki takım toplam 208.467 yerden pas sonucunda 181.814 kontrol, 18.694 kesilme veya rakibe geçiş ve 7.959 boş top kaydetti. Kaleci çıkış pasları, ortalar ve havadan paslar bu sayaçtan hariç. Rakip topa 2 m'den yakınken 26.201 olayda kontrol oranı %34,1 oldu. Uçuş sonu mesafe ve kesilen paslar birlikte sayıldığından bu değer saf ilk dokunuş başarısı değildir.
- Kaleci çıkış kararı, uzaklaştırma, top tutma, yumruklama ve ıskalama ayrı kaydedildi. Bazı uzaklaştırmalar önceden süpürücü çıkış kararı olmadan da sayılıyor. Bu iki sayacı birbirine bölmek geçerli bir başarı oranı vermez.
- 1.836 koşuda şut olayları sayısıyla takım şutlarının toplamı tutarlıydı. En kısa gol aralığı 194 saniyeydi. Maça özgü eşiklerden önce kart veya sakatlık kaydı oluşmadı. İlk 180 saniyelik gol engeline denk gelen 781 şut olayı bulundu. Bunların kaçı normalde gol olurdu sorusu ayrı ölçüm gerektiriyor.
- Yıldız testinde santrforun bitiricilik, soğukkanlılık, topsuz oyun ve sezgisi 19 yapıldı. Gol cezası tek başına kaldırılınca 12 raporun 2'si, şut cezası kaldırılınca 7'si, ilave markaj kaldırılınca 12'si değişti. Gol cezasını tek başına kaldırmak bu grupta toplam golü değiştirmedi. Genel şut payı sınırlaması ve üst düzey bitiricilikteki azalan etki devam etti. Sezon dağılımı ölçülmeden kalıcı karar verilmemeli.

## 8. Yapay zekâ ve çevrim içi doğrulama

- Sabit kadro, yalnız otomatik maç yönetimi ve hazırlık dahil otomatik yönetim karşılaştırıldı. Yalnız maç yönetiminde ilk takım 12 maçın hepsinde 5 değişiklik yaptı. Ortalama 4,92 kenar komutu ve 1,33 taktik değişimi kaydedildi. Skora ve yorgunluğa göre kararların uygunluğu henüz doğrulanmadı.
- Hazırlık denemesinde dört kulübün dördü de 4-3-3 seçti. Arsenal hücumcu, Hull City savunmacı çıktı. Hazırlık deneyi aynı zamanda ev avantajı içeriyor. Hazırlığın tek başına skora payı buradan çıkarılamaz.
- 12 maçta pres ve genişlik talimatı, stil ve mentalite değişikliği, teşvik komutu canlı verildi. Geri oynatılan komutlarda ve gün sonu paketinde rapor özetleri birebir aynıydı. Talimatlar 189–290,5 saniyede devreye girdi. Gerçek istemci, bağlantı kesilmesi ve platformlar arası eşitlik bu deneyden ayrı.

## 9. Planın kapsamı ve açık kalanlar

| [Plan](Simulasyon-Plani.md) adımları | Bu turda ölçülen | Açık kalan doğrulama |
| --- | --- | --- |
| 1–2 | Yedek, derleme, başlangıç ve eşlenik senaryolar | Daha çok lig, rakip ve bağımsız tohum |
| 3–7 | Nitelikler, hızı aşan adımlar, sprint, pres rolleri, markaj, koşu ve verkaç sayaçları | Stoperin pas kanalına uzaklığı, karar gecikmesi, koşuyu iptal etme, bindirme, destek açısı, blokların toparlanması |
| 8–13 | Pas, kontrol, çalım, şut, kaleci, faul, kart, duran top, ofsayt ve yıldız deneyleri | Hedef alternatiflerinin kalitesi, seken top takibi, bağımsız xG, kaleci açısı, kaleci notlarına gol engelinin etkisi, duran top yerleşimi |
| 14–18 | Stil matrisi, beş mentalite, dokuz diziliş, tüm talimat kademeleri, iki çelişki ve aşinalık | Skora ve dakikaya göre ayrım, geçişte boş alan, bek arkası, markaj mesafesi, daha fazla etkileşim |
| 19–22 | Kondisyon, keskinlik, moral, form, yaş, sakatlık dönüşü, hazırlık ve toparlanma | Gerçek yoğun fikstür, moral döngüsü, personel, gelişim, not adaleti ve sezonlar |
| 23–27 | İlk 11 ve taktik hazırlama, maç içi yönetim | Rotasyon, transfer, maaş, satış, altyapı, kiralama, gözlemcilik ve çok sezonlu kulüp kararları |
| 28–30 | Güç farkı, taraf değişimi, komut tekrarı, rapor paketi, karelerden hareket tekrarı | Gerçek ağ, farklı platformlar, kayıt uyumu, tam sezon, Unity 2D ekranında görsel doğrulama |
| 31–36 | Başlanmadı | Simülasyon doğrulamasından sonra 3D |

## Yeniden çalıştırma

Proje kökünde PowerShell ile aşağıdaki komutlar çalışır. Yeni çıktılar için boş bir klasör kullanılır. Araç mevcut sonuç dosyalarının üzerine yazmaz. Her maç senaryosu grubu bittiğinde satırlar diske aktarılır.

```powershell
$dir = Join-Path 'Tools/SimulationBaseline/obj' ([guid]::NewGuid().ToString())
New-Item -ItemType Directory -Path $dir
dotnet build Tools/SimulationBaseline/SimulationBaseline.csproj -c Release
$tool = 'Tools/SimulationBaseline/bin/Release/net8.0/SimulationBaseline.dll'
dotnet $tool 12 --traits "$dir/traits.csv"
dotnet $tool 12 --match "$dir/matches.csv"
dotnet $tool 48 --checks "$dir/checks.csv"
dotnet $tool --trace "$dir/matches.csv" "$dir/track.csv"
dotnet $tool --isolate "$dir/track.csv" "$dir/offside.csv"
```

[Senaryolar](../Tools/SimulationBaseline/MatchScenarios.cs) · [Maç göstergeleri](../Tools/SimulationBaseline/MatchMetrics.cs) · [Özellikler](../Tools/SimulationBaseline/MatchAudit.cs) · [Hareket incelemesi](../Tools/SimulationBaseline/Movement.cs) · [Özel kontroller](../Tools/SimulationBaseline/Checks.cs)
