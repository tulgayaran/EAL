# SuperLig simülasyon ve 3D maç planı

[Genişletilmiş test raporu ve açık kalan kontroller](Simulasyon-Tarama.md) · [İlk ölçüm](Simulasyon-Baslangic.md)

## İki temel kural

1. **Bir futbolcunun sahadaki davranışlarını izleyerek hangi özelliklerinin güçlü, hangilerinin zayıf olduğunu anlayabilmeliyiz.** Örneğin iyi stoper, ara pas atılmadan önce doğru açıyı almalı. İyi bitirici, benzer koşullardaki şutları daha isabetli değerlendirmeli.
2. **Stil, mentalite, diziliş ve talimatlar sahada gözlemlenebilir fırsatlar ve riskler üretmeli.** Belirsizlik korunmalı. Güçlü bir gegenpres topu önde kazanabilir. İlk baskı geçildiğinde arkada alan bırakabilir. Bunun büyüklüğü kadro, rakip ve yorgunluğa bağlı olmalı.

Önce davranışı ve sonuçlarını ölç. Sonra tek bir mekanizmayı değiştirip aynı senaryoları tekrar oynat. Her oyuncu için aynı başarı oranını veya her stil için aynı galibiyet oranını hedefleme.

## Kullanıcının denge tercihleri

- **Yıldız oyuncular** için mevcut baskı ve şut cezalarını ayrı ayrı ölç. Şut kalitesi, savunma uyumu, markaj ve yorgunluk gol dağılımını açıklayabiliyorsa yapay cezaları kademeli kaldır. Aynı tehdidi iki kez cezalandırma. Olağanüstü sezonlara izin ver.
- **Peş peşe goller** için bir dakika arayla tekrar gol çıkmasını önleme isteğini koru. Mevcut motor son golden sonra 180–360 saniye boyunca yeni golü engelliyor. Bu daha uzun aralığın kaç şutu ve kaleci puanını etkilediğini ayrıca ölç. Bu aşamada kural değişmedi.
- **Erken sakatlık** için maç başına çekilen 10–15 dakikalık eşiği koru. Kart eşiğini ve sonraki dakikalardaki telafi katsayısını ayrı izle.
- **Tek maç sonucu** canlı gösterimde, gün sonu tekrarında ve çevrim içi raporda tutarlı kalmalı. Görsel oynatım, kamera, animasyon ve kare hızı maç sonucuna müdahale etmemeli.

## I. Geri dönüş ve ölçüm

1. Başlangıç dosyalarını, kayda alınmamış çalışmaları ve veriyi arşivle. Derlemeyi ve ortak Unity / .NET kaynaklarını doğrula.
2. [Başlangıç ölçümünü](Simulasyon-Baslangic.md) aynı rastgelelik tohumlarıyla tekrarla. Tek nitelik deneylerini gerçek oyun ayarlarıyla oynanan stil deneylerinden ayır. İlerleyen aşamalarda farklı güç seviyelerini ve saha değişimini ekle.

## II. Oyuncu kimliği ve hareket

3. Stoperin pozisyon almasını test et. Savunma hattına uzaklık, rakiple kale arasına girme ve ara pas kanalını kapatma zamanını ölç. Markaj, sezgi ve hızın ayrı etkilerini koru.
4. Görünen ve gizli her niteliği ilgili karara, uygulamaya ve ölçülebilir sonuca bağla. Genel gücün bütün nitelikleri topluca değiştirdiği kalite kontrastını ayrıca sınayarak çift sayımı azalt.
5. İvmelenme, yön değiştirme, frenleme, sprint, top sürerken hız ve toparlanmayı birlikte değerlendir. Ani yön tersine dönüşlerini ve fiziksel sınırı aşan adımları kaydet.
6. Topsuz koşu, boş alan bulma, pas açısı, bek bindirmesi, ofsayt çizgisi ve koşuyu iptal etme kararlarını takım arkadaşlarıyla uyumlu hale getir.
7. İlk ve ikinci presçinin seçimini, destek mesafesini, pas kanalını kapatmayı, presi bırakmayı ve blok halinde geri dönüşü birlikte test et.

## III. Top ve kale

8. Pas hedefini ve zamanlamasını görüş, karar verme, takım arkadaşının hareketi ve rakibin yetişme süresine bağla.
9. İlk kontrol, zayıf ayak, baskı, topun geliş yönü ve hızı üzerinden sonraki dokunuşun zorluğunu ölç.
10. Çalım, top saklama, taşıma, ikili mücadele, seken top ve yeniden top kazanma davranışlarını ayır.
11. Açı ve mesafeye dayalı pozisyon kalitesiyle oyuncu ve kaleci etkisi eklenmiş gol olasılığını ayrı raporla. Şut kararı, isabet, blok ve golü ayrı doğrula.
12. Kalecinin konumunu, açıyı daraltmasını, öne çıkmasını, ortalara müdahalesini, refleksini, sektirmeyi ve dağıtımı ölç.
13. Duran toplar, faul, kart, penaltı, ofsayt, sakatlık ve yeniden başlatmalarda saat ve olay tutarlılığını sınayarak yıldızların gol ve şut paylarını kontrol et.

## IV. Takım taktiği

14. Beş stili aynı rakibe ve farklı karşı stillere karşı dene. Topa sahip olma, kanat oyunu, kontra, derin savunma ve gegenpres için başarı koşulunu ve bedelini yaz.
15. Gegenpreste kayıptan sonraki 5 saniyede kazanım, kırılan ilk baskı sonrası 10 saniyede verilen şut, boşalan alan ve son bölümde enerji kaybını birlikte izle.
16. Beş mentalite düzeyinde risk, tempo, öne çıkış ve geride bırakılan oyuncu sayılarını skor ve dakikaya göre incele.
17. Dizilişleri top takımdayken, rakipteyken ve geçişte ayrı değerlendir. Merkez sayısı, kanat genişliği, hat arası mesafe ve bek arkası koşularını ölç.
18. On beş talimatı tek tek alt, normal ve üst düzeylerde çalıştır. Ardından çelişen talimatları, aşinalığı, oyuncu rollerini ve maç içi değişikliklerin gecikmesini sınayarak birleşik etkiyi kontrol et.

## V. Oyuncu durumu ve gelişimi

19. Kondisyonu o anki fiziksel kapasite, maç keskinliğini ritim olarak ele al. Birinin düşüşünün aynı aksiyonu birden çok kez cezalandırıp cezalandırmadığını ölç.
20. Morali, son maç formunu, tutarlılığı ve anlık psikolojiyi ayrı değiştir. Gol, hata, takım konuşması ve kenar talimatlarının süre ve büyüklüğünü izle.
21. Antrenman yükü, dinlenme, hazırlık etkisi, taktik aşinalığı, keskinlik ve sakatlık riskini hem tek maç hem yoğun fikstürde karşılaştır.
22. Bireysel gelişimi yaş, süre, potansiyel, teknik ekip ve sakatlık dönüşüyle sezonlar boyunca doğrula. Maç puanlarının mevkilere göre dağılımını kontrol et.

## VI. Yapay zekâ kulüpleri

23. Kadro planlama, teknik direktör tercihleri, ilk 11, yedekler, rotasyon ve taktik hazırlığında mevcut oyuncu profillerini ve yalnızca erişilebilir rakip bilgisini kullan.
24. Maç içi yönetimde skor, süre, sarı kart, yorgunluk, kırmızı kart ve rakibin gözlenebilir davranışına göre değişiklik, talimat ve taktik tepkisini incele.
25. Antrenman, altyapı, gelişim süresi, kiralama, sakatlık sonrası dönüş ve personel seçimlerini kulübün sezon hedefiyle ilişkilendir.
26. Gözlemcilik, transfer, satış, sözleşme ve maaş kararlarını ihtiyaç, stil, yaş, bütçe, oyuncunun rolü ve bilgi belirsizliğiyle test et.
27. Birden fazla sezonda kadro derinliği, kullanılmayan transferler, gençlere verilen süre, maaş yükü ve kulüp gücü dağılımını takip et.

## VII. Doğrulama ve çevrim içi oyun

28. Farklı güçlerde takımlar ve ters saha eşleşmeleriyle çok sayıda maç ve sezon oynat. Ortalamalara ek olarak dağılımın uçlarını, gol aralıklarını ve bireysel rekorları incele.
29. Aynı girdide canlı maç, hızlandırılmış maç, komut tekrarı, sunucu ve istemci raporlarını karşılaştır. Yeniden bağlanma, kayıt uyumluluğu ve farklı platformları ayrıca dene.
30. 2D görünümde sorunlu pozisyonları aynı zaman damgasında tekrar oynat. Hız, karar, hedef, top ve performans kayıtlarını doğruladıktan sonra 3D katmanına geç.

## VIII. En son 3D maç

31. Mevcut Unity 6000.3.11f1 projesinde ayrı bir test sahnesi aç. Kalite ayarları UniversalRP üzerinden Renderer2D kullanıyor. Mevcut ekranları koruyarak maç kamerası için URP 3D renderer ekle.
32. MatchSim ve SimFrame verilerini kullanarak 105 × 68 metrelik saha düzlemini Unity X/Z eksenlerine, top yüksekliğini Y eksenine eşle. Temas ve tekrar zamanlarını aynı saatten üret.
33. Önce basit karakterlerle koşu, dönüş, top, saha ve kamera prototipi hazırla. 0,5 saniyelik motor adımları arasında hız ve yönü koruyan ara konumları dene.
34. Blender'da özgün futbolcu ve kaleci modellerini ortak iskelet, ağırlıklar, forma varyasyonları ve farklı ayrıntı seviyeleriyle üret. Tekrarlanabilir işlemler için Blender Python kullan.
35. Koşu, pas, ilk kontrol, şut, müdahale, kafa ve kaleci animasyonlarını motorun temas anına bağla. Ayak kayması ve topa erişimi ters kinematikle düzelt.
36. Kamera, stadyum, ışık, seyirci, tekrar ve performansı tamamla. Aynı maçın 2D ve 3D gösteriminde aynı olay sırası, skor ve raporu doğrula.
