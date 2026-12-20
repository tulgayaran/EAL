# SuperLig | Aşama 0 referans testleri

Bu klasör oyun derlemesine bağlı değildir. Testler geçici bir kopyayı okur. Kaynak kod, oyuncu verisi ve Unity projesi pakete dahil değildir. Unity'yi açmak gerekmez. Kendi proje kopyanız ve mevcut Tools/SimulationBaseline aracı gereklidir.

## Tam koşu

Windows'ta Python 3.12, .NET SDK 9, .NET 8 hedefleme ve çalışma zamanı paketleri ile sınandı. Python tarafında ek paket yoktur. Yerel TCP bağlantısına ve çevrimdışı .NET derlemesine izin verilmeli. PowerShell'de proje kökünden çalıştırın. Her seferinde yeni, proje dışı bir dizin seçin. Python komutu kurulumunuza göre python veya py olabilir.

~~~powershell
$job = Join-Path $env:TEMP ('SuperLig-S0-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
python -B .\Tools\Stage0\suite.py . $job
~~~

Teslim ZIP'ini açtıysanız paket kökünden aşağıdaki komutu kullanabilirsiniz. Bu komut aynı zamanda arşivdeki sonuçlarla karşılaştırır.

~~~powershell
$job = Join-Path $env:TEMP ('SuperLig-S0-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
python -B .\Tools\Stage0\suite.py 'E:\Unity Projects\SuperLig' $job --against .\results
~~~

Koşu sırasında yalnızca yeni çalışma dizini kullanılır. Bu dizindeki snapshot, kendi dosyalarınızın bir kopyasını içerir. Paylaşmak için yalnız test klasörünü ve results çıktılarını seçin. Önceki koşuların üstüne yazılmaz. Derleme, yükleme ya da ağ testi hata verirse ilgili sonuç dizinindeki .log ve .json dosyalarına bakın. Proje kökündeki mevcut dosyalar geliştirme sırasında değişmişse son doğrulama başarısız olur.

## Ölçümler

- run.py dosyaları SHA-256 ile kaydeder. İki çekirdeğin ortak dosyalarını sınar. .NET derlemeleri çevrimdışı çalışır. unitysources yalnızca Unity kaynak kümesinin .NET Standard 2.1 derlemesidir.
- Her ana deney üç ayrı süreçte tekrarlanır. Aynı anda birkaç işlem çalışabilir. Süreler tek maçın maliyeti olarak yorumlanmamalıdır. Sonuç tablolarında yalnız ilk tekrar sayılır.
- integrity1 ve reuse1 toplam 12 fikstür kullanır. Kimlik, fikstür sırası ile tohumun birleşimidir. Her dörtlüde A takımının stili değişir. network1 ve networkdelay1 iki koltuk ve üçer günlük yerel TCP deneyidir. Komut senaryosu Tools/SimulationBaseline/MatchNetwork.cs içinde sabittir.
- xg.csv iki ayrı tohum kümesi içerir. 110001–110256 referans, 120001–120256 doğrulama. Dünya 2026, her iki taraf 4-3-3, ControlPossession, Balanced, Familiarity 100, Home false, Human true, Crowd 0. Komut yoktur. probe1/rosters.jsonl kadro ve taraf ayarlarını, matches.jsonl eşleşmeleri saklar. İlk 240 eşleşme çift devreyi kapsar. Son 16 eşleşme yeni tohumlarla ilk turu tekrarlar.
- Probe.cs maç ve şut düzeyinde salt gözlem yapar. Kontrol deneyleri başka simülatör nesnelerinde çalışır. controls.jsonl içinde ilk 12 referansın bitişten ve 600. saniyeden tekrarları, ayrıca oyuncu değişikliği vardır. events-*.jsonl dosyaları bu 12 başlangıç maçının olay akışıdır.
- shots.jsonl ile xg.csv aynı şutları taşır. Anahtar seed ve sıfırdan başlayan n / shot değeridir. At ve Arrival saniyedir. gap önceki golden beri geçen süredir. q çekiliş olasılığı, roll çekiliş başarısı, locked zaman engeli, goal kaydedilen sonuçtur. ProtectedSave yalnız korumalı kurtarışları içerir. Direkler de görülebildiği için tüm etkilenen vuruşları locked ve roll birlikte belirler.
- league.csv 16 takımlı 240 AI fikstürünü kapsar. balance.csv 16 eşleşme ve beş koşulu ayrı gösterir. Son dört kolda mevcut aracın özel oyuncu kopyaları kullanılır.
- goal1.jsonl.gz ve frame1.jsonl.gz iki tam maçın kare ve olay kaydıdır. İlk satırda girişler, son satırda özet bulunur. Kullanılmayan koordinatlar "NaN" olarak korunur. Ekran görüntüsü veya resmî maç kaydı içermez.
- checks.json içindeki checks ve failed test akışının tutarlılığını belirtir. issues ise gözlenen oyun davranışlarıdır. Bu bölümdeki sorunlar için sıfır çıkış kodu düzeltme anlamına gelmez. Bir sürüm karşılaştırması için --against kullanın. comparison.json girdilerdeki ve test dosyalarındaki değişimlerle her farklı çıktının ilk ayrışan satırını verir. Sadece dosya değiştiyse bunu ayrıca bildirir. Çıktı farkları ve başarısız kontroller sıfırdan farklı çıkış kodu verir.

## Dar tekrar ve ilk fark

Tam koşunun ardından aynı çalışma kopyasında tek maç veya kontrol yeniden üretilebilir. Aşağıdaki adlar kullanılmamış olmalıdır. integrity son parametresi 0 tabanlı fikstür sırasıdır. xg için son parametre maç tohumudur.

~~~powershell
python -B .\Tools\Stage0\run.py trace $job ornekA xg 110002
python -B .\Tools\Stage0\run.py trace $job ornekB integrity 0
python -B .\Tools\Stage0\check.py diff "$job\results\goal1.jsonl.gz" "$job\results\ornekA.jsonl.gz"
python -B .\Tools\Stage0\check.py "$job\results" "$job\ikinci-kontrol.json"
~~~

diff, CSV / JSONL / sıkıştırılmış JSONL için ilk farklı satırı ve varsa saniyesini yazdırır. Eşitlikte null ve çıkış kodu 0 döner. Zaman adımı saklanmayan bir deneyde ilk farklı maç veya şut bulunur. Daha ayrıntılı analiz için iki sürümün ayrı çalışma dizinlerinde aynı girdiyi trace ile üretin. Referans testinde farklılık örnekleri controls.jsonl ve matches.jsonl içinde iki değer birlikte saklanarak korunur. Bunlar oyunun beklenen nihai kabul ölçütü değildir.
