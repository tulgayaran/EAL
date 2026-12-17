# Maç motoru başlangıç ölçümü · 15 Aralık 2026

[Çalışma planı](Simulasyon-Plani.md) · [Ölçüm aracı](../Tools/SimulationBaseline/Program.cs) · [Maç motoru](../SuperLig.Core/Sim/Match/MatchSim.cs)

**İlk düzeltme için öneri** — Stoperin pozisyon alma özelliğini sahadaki yer seçimine bağlamak. 944 simülasyonun iki ayrı stoper deneyinde pozisyon alma 5'ten 18'e çıkınca oyuncunun genel puanı değişti. Hareketleri aynı kaldı.

## Tekrar çalıştırma

Proje kökünde .NET SDK ile çalıştırılır. İlk komut dokuz senaryoyu aynı 48 tohumda, ikincisi iki bitiricilik düzeyini ayrı 256 tohumda karşılaştırır. Argümansız çalıştırma hızlı kontrol için 12 tohum kullanır.

```powershell
dotnet run --project Tools/SimulationBaseline -c Release -- 48
dotnet run --project Tools/SimulationBaseline -c Release -- 256 --finishing
```

Araç Unity'nin kullandığı GameConfig.json dosyasını GameConfig.LoadJson ile belleğe okur. Eksik veya bozuk ayarda testi durdurur. Oyuncu havuzunu FM27_Oyun.dat dosyasından kurar. Kayıtlı bir kariyer açmaz. Deneyler oyuncuların maç kopyaları üzerinde çalışır.

**Sabit koşullar** — Dünya tohumu 2026. AFC Bournemouth ve Aston Villa, 4-3-3, dengeli mentalite, tam taktik aşinalığı ve tarafsız saha. İki tarafın da maç içi yapay zekâ yönetimi kapalıdır. Kadro ve taktik müdahalesi yapılmaz. Aston Villa her zaman topa sahip olma stilindedir. Karşılaştırma Bournemouth tarafındadır.

**Sınırlar** — Tek eşleşme ve tek kadro sırası kullanıldı. Bu sonuçlar lig geneline, kariyerdeki antrenman etkisine veya yapay zekâ teknik direktörlerine genellenemez. Aynı tohum başlangıçtaki rastgeleliği eşler. Bir karar değiştikten sonra iki maçın pozisyonları farklılaşabilir.

## Stoperin pozisyon alması

James Hill sol stoper oynadı. Pozisyon alma 5 iken genel puanı 73, 18 iken 78 oldu. Aynı rakip ve aynı tohumla oynatılan her iki maçın raporlarını ve oyuncunun tüm karelerdeki zaman, X ve Y değerlerini ayrı ayrı karşılaştırdık.

| Deney | Aynı hareket kaydı | Aynı maç raporu |
| --- | ---: | ---: |
| Oyun ayarı, kalite kontrastı 1,4 | 48 / 48 | 48 / 48 |
| Genel puandan gelen toplu nitelik etkisi kapalı, kontrast 1 | 48 / 48 | 48 / 48 |

[Genel puan hesabı](../SuperLig.Core/Rating/RatingCalculator.cs) bu niteliği stoper için kullanıyor. [Maç içi nitelik hesabında](../SuperLig.Core/Sim/Match/MatchRatings.cs) Positioning kalecinin kurtarışına katılıyor. Saha oyuncusunun savunma hesabında ve MatchSim içindeki yer seçimi kararlarında doğrudan karşılığı bulunamadı. Genel puan üzerinden dolaylı etki başka kadrolarda mümkün.

İlk değişiklikte aynı ara pas tehdidini iki stopere göster. Pas çıkmadan önceki son saniyede savunma hattından kopmayı, rakiple kale arasındaki konumu ve pas kanalına uzaklığı ölç. Başarı için iyi pozisyon alan oyuncu daha sık doğru yerde olmalı. Hızı, müdahale becerisi ve kalecinin kurtarış yeteneği sabit kalmalı. Sadece hareket kayıtlarının farklılaşması başarı ölçütü olamaz.

## Stil karşılaştırması

Maç tohumları 27001–27048. Her satır 48 maçın ortalamasıdır. Gol ve şut sütunlarında ilk değer Bournemouth'a aittir. Enerji, son düdükte sahada kalan kaleci dışındaki Bournemouth oyuncularının ortalamasıdır.

| Stil | Gol | Şut | Pas | Pas isabeti | Enerji | Rakibin presi aşan pası |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Topa sahip olma | 0,94 – 0,52 | 7,27 – 7,08 | 429,7 | %81,1 | 43,27 | 24,44 |
| Gegenpres | 1,02 – 0,96 | 9,06 – 8,50 | 468,7 | %76,7 | 35,43 | 31,46 |
| Derin savunma | 0,85 – 0,67 | 5,65 – 6,92 | 385,9 | %83,0 | 50,03 | 0,00 |

Gegenpres bu eşleşmede iki tarafın da şut sayısını artırdı. Bournemouth'un maç sonu enerjisi 7,84 puan daha düşüktü. Stil değişince tempo ve pas tercihi gibi başka kararlar da değiştiği için sonuç sadece pres şiddetine yüklenemez.

**Sayaç uyarısı** — MatchSim.PressBeaten, baskı veya karşı baskı belirli seviyeyi aşınca rakibin uygun ileri paslarını sayar. Derin savunmada görülen sıfır, savunmanın hiç geçilmediği anlamına gelmez. Sonraki testte tehlikeyi ölçmek için baskıdan çıkışı izleyen 10 saniyedeki şutları saymak gerekir.

## Bitiricilik

Evanilson'un yalnızca bitiricilik girişini değiştirdik. İç ölçekte 25 ve 90, oyuncu ekranında 5 ve 18'e karşılık gelir. Genel oyuncu puanının diğer niteliklere etkisini kesmek için iki değer de kalite kontrastı 1 ile oynatıldı.

| Maç tohumları | Bitiricilik | Gol / şut | Dönüşüm | Seçili bitirişlerde gol / şut | Ortalama q |
| --- | ---: | ---: | ---: | ---: | ---: |
| 27001–27048 | 5 | 24 / 130 | %18,5 | 18 / 98 | %13,93 |
| 27001–27048 | 18 | 18 / 135 | %13,3 | 14 / 98 | %19,40 |
| 28001–28256 | 5 | 104 / 764 | %13,6 | 77 / 565 | %14,98 |
| 28001–28256 | 18 | 142 / 771 | %18,4 | 120 / 577 | %21,75 |

Son iki sütun yalnızca BoxShot, CutBack ve OneOnOne olaylarını kapsar. Motorun rapora xG olarak yazdığı q, vuran oyuncunun becerisi, kaleci ve baskı gibi etkileri içerir. Son golden sonra uygulanan engel daha sonra devreye girer. Bu yüzden pozisyon kalitesini oyuncudan bağımsız ölçmek için ayrı bir değer gerekir.

İlk 48 maçta gerçekleşen gol oranı, hesaplanan olasılığın tersine hareket etti. Ayrı 256 maç çiftinde yüksek bitiricilikle dönüşüm 4,8 yüzde puan daha yüksekti. Bu deney, yıldızlara uygulanan ilave şut ve gol cezalarının gerekli olup olmadığını tek başına göstermez.

## Tekrarlanabilirlik

432 senaryo maçı ve 512 ayrı bitiricilik maçı toplam 944 koşu oluşturdu. Aynı tohumla eşleştirilmiş maçlar bağımsız gözlem sayılmamalı. En kısa gol aralığı 212,5 saniye oldu. Kaydedilen 793 sakatlık olayının hiçbiri kendi maçının eşiğinden önce gerçekleşmedi. Olay sayısı farklı sakatlanan oyuncuların sayısını göstermez.

İlk maçlarda kare kaydı açık ve kapalı koşuların ağ raporu baytları aynı çıktı. Gün sonu paketinin kodlanması ve geri okunması da aynı raporu verdi. Hash, MatchReportCodec.Write çıktısından alınır. Ağ bağlantısı, oyuncu komutları, farklı platformlar ve Unity oynatımı ayrıca sınanmalıdır.

| Girdi veya çıktı | SHA-256 |
| --- | --- |
| GameConfig.json | `851972A6BC5DB373C7B9B16A4B5A94242CF61B178E8249B240FBB74C1EE9E4E9` |
| FM27_Oyun.dat | `1EDB8B188AFDBD51BCAA056F3BC89637DC166721EF4F5BDA87500AF981A25531` |
| MatchSim.cs | `59441C974FD184E1287CD4EE2769116DB2C95C3C580A6CEA59CA56DFB4134CFA` |
| MatchRatings.cs | `B1B38A9AE489561A578C62EC761F4D299D7D5EBF20DDB66FE751BAAEFBA3EB11` |
| 27001, kontrol, 11.881 kare | `96D0F23F155EFE98B72AB2A2229F8B44B554A6161E628C755B2900A47855AF88` |
| 28001, kontrol, 11.673 kare | `4A59DF2D1886E1CB66B325681FF4591D6317F6403343C84700E960F0EB87219B` |

Başlangıçta Unity ile .NET arasında ortak 126 C# dosyası bayt düzeyinde aynıydı. Sadece .NET tarafında bulunan eski MatchEngine.cs bu testlerde kullanılmadı. Yerel yedek, 37a70e3 tabanına ek olarak henüz Git'e kaydedilmemiş 58 değişikliği içeriyor. 1.959 dosyanın içeriği arşivle karşılaştırıldı. Yedek çalışma dizinindeki SuperLig.Backups klasöründedir. Karşılaştırmak için ayrı bir klasöre açılabilir.
