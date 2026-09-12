# FM2026 — Tasarım Notları (yaşayan belge)

Son güncelleme: 2026-09-12 (v36)

Proje klasörü: `D:\04 unity\SuperLig` (eski BASIC portu genişletilmez; yapı sıfırdan kurulur).

## 1. Kararlar

### Dünya
- Kurgusal **Süper Lig**, 20 takım, çift devreli lig (38 hafta) + kupa (detay belirlenecek).
- 16 gerçek Avrupa kulübü: **7 üst, 6 orta, 3 alt** (son karar 2026-09-12; 6/5/5 ve 6/6/4 çok zayıf çıkıyordu). Kulüpler önce üç güç grubuna ayrılır, sonra gruplardan seçilir.

### Gruplar ve kura (karar verildi)
- Aday ligler: İngiltere, Almanya, İspanya, Fransa, İtalya, Hollanda, Portekiz — yalnızca 1. ligler (132 kulüp).
- Takım gücü = **en iyi 11'in ortalama OVR'ı** (1 kaleci + en iyi 10 saha oyuncusu, mevki dengesine bakılmaz).
- Eşikler: ÜST ≥ 80 (26 kulüp), ORTA 75-79.9 (54), ALT < 75 (52). Ayarlanabilir.
- Kura: her gruptan gerektiği kadar rastgele; bir grupta aynı ülkeden en fazla 3 kulüp, aşılırsa o grup yeniden çekilir. Ülkeler arası eşitlik şartı yok. Seed kaydedilir (host paylaşır); **seed 0 = her yeni oyunda rastgele** (kullanılan seed günlüğe yazılır).
- **Kadrosu 18'in altındaki kulüpler kuraya girmez** (EA verisi eksik: Telstar 11, Tondela 14, Estrela Amadora 15, Alverca 17 — 11 bile kurulamıyor).
- **Kadro takviyesi:** lige seçilen kulüplerden kadrosu **25'in altında** olanlara, insan kadroları (draft) belli olduktan sonra havuzdan ilave oyuncu atanır (kulübün seviyesine uygun; günlükte "takviye bekleyenler" listelenir). Draft sonrası yapılmasının nedeni: draft'ta insanların aldığı oyuncuların yerine konacak ikamelerle birlikte tek seferde tamamlamak.
- Fikstür: daire (Berger) şablonu, takımlar seed ile koltuklara dizilir; çift devreli, 2. devre 1.'in ev/dep aynası, devre arası 2 hafta. **Kural: ilk 3 haftada insan–insan maçı yok** (şablon sağlayana kadar yeniden karıştırılır). Herkes 19 ev / 19 dep, art arda en fazla 2 ev ya da 2 dep.
- Belge: `Data/SuperLig_Gruplar.xlsx` (Tercihler, Takimlar, Gruplar, Kura Ornek) + `SuperLig_Gruplar.csv`.
- Veri dosyaları: `EAFC26Men.csv` (ham), `FC26_Oyuncular_Duzeltilmis.csv` (oyunun okuduğu), `isim_duzeltme.csv` — ayrıntı Veri bölümünde.
- 4 insan takımı, ağ üzerinden çok oyunculu.
- Diğer tüm ligler/kulüpler yalnızca transfer havuzu (maç oynamazlar).

### Veri
- Kaynak: EA FC 26 (EAFC26Men.csv) — 16.228 oyuncu, 45 lig, 644 kulüp.
- **Veri dosyaları (Data/ klasörü) — hangisi ne?**

| Dosya | Ne | Not |
|---|---|---|
| `EAFC26Men.csv` | **Ham kaynak** (Kaggle, EA FC 26 erkek oyuncular): 16.228 satır, 59 sütun — kimlik, OVR + 6 özet, 29+5 ham nitelik, mevki/alternatif mevkiler, ayak, boy/kilo, yaş, ülke, lig, takım, play style, kart görseli url | EA'nın **lisans/sponsor adları** var: "Trendyol Süper Lig", "LALIGA EA SPORTS", "Ligue 1 McDonald's", "Bergamo Calcio" (=Atalanta), "Roma FC", "Frankfurt", "Athletic Club"… Oyun bu dosyayı **okumaz**, yalnızca kaynak olarak saklanır |
| `isim_duzeltme.csv` | **Ad düzeltme tablosu**: `Tur` (Lig/Takim) · `EA_Ad` · `Gercek_Ad` · `Ulke` — 45 lig + 112 kulüp satırı | Elle hazırlandı; ham dosyadan düzeltilmiş dosya bununla üretildi |
| `FC26_Oyuncular_Duzeltilmis.csv` | **Oyunun okuduğu dosya.** Ham dosyanın aynı 16.228 satırı ve aynı sütunları (oyuncu adı, ülke, nitelikler, ID **değişmedi**) + düzeltmeler ve türetilmiş sütunlar (toplam **100 sütun**) | Unity kopyası `Unity/SuperLig/Assets/StreamingAssets/` altında; iki kopya hep aynı tutulur |

  Düzeltilmiş dosyada ham dosyaya göre farklar:
  - `Team` ve `League` **gerçek adlarla** değiştirildi (isim_duzeltme.csv ile): 112 kulüp (Bergamo Calcio → Atalanta, AS Roma → Roma, Frankfurt → Eintracht Frankfurt, Athletic Club → Athletic Bilbao, Brighton → Brighton & Hove Albion…), 36 lig (Trendyol Süper Lig → Süper Lig, LALIGA EA SPORTS → La Liga, Serie A Enilive → Serie A, Ö. Bundesliga → Bundesliga, Libertadores → Copa Libertadores (kulüpler)…). EA'nın orijinal adları `EA_Team`, `EA_League` sütunlarında saklandı.
  - `Country` eklendi: ligin ülkesi, İngilizce ("England", "Germany", "South America" = Libertadores/Sudamericana kulüpleri; ilk sürüm Türkçeydi, 2026-09-12'de oyun dili İngilizce kararıyla çevrildi).
  - `LeagueKey` eklendi: `"Country - League"` biçiminde **tekil lig anahtarı** ("England - Premier League") — aynı lig adı birden çok ülkede var ("Super League": Switzerland, China PR, Greece; "Bundesliga": Germany, Austria); oyun ligleri ve kulüp id'lerini bu anahtarla kurar; aday ligler (WorldSettings.CandidateLeagues) bu anahtarlarla yazılır.
  - Türetilmiş sütunlar (oyun üretti, `SuperLig.Console csv-turet`): `Potansiyel`, `CA_Yildiz`, `PA_Yildiz`, 34 adet `<nitelik>_20` (aşağıda).
- Oyuncu modeli: **29 alt nitelik gerçek veri** (gelişim/gerileme bunlar üzerinde), PAC/SHO/PAS/DRI/DEF/PHY ve OVR bunlardan hesaplanır. Kaleci için 5 GK niteliği.
- **OVR menajere gösterilmez** (FM'deki CA gibi gizli). Menajer oyuncuyu **niteliklerinden** anlar. OVR yalnızca arka planda kullanılır (grup kurası, U21 dengesi, AI kararları, piyasa değeri).
- **Ekranda yalnızca ham nitelikler görünür** (FM gibi). EA'nın 6 ana özeti (PAC/SHO/PAS/DRI/DEF/PHY) de OVR gibi **gösterilmez**; formülleri Ek A'da referans olarak duruyor. Maç motoru için gerekirse kendi özet niteliklerimizi tanımlarız (karar 2026-09-12).
- **Nitelik ölçeği 1–20** (karar 2026-09-12, FM gibi): en düşük 1, en yüksek 20. Nitelik adları ekranda **İngilizce** (EA adları). İçeride EA'nın 1–99 değeri tutulur (OVR, gelişim ve grup hesapları bu hassasiyetle; FM de içeride ince ölçek tutup 1–20 gösterir), ekranda `tavan(değer/5)` gösterilir — her 5 puan bir basamak: 96–99→20 · 91–95→19 · 86–90→18 · 81–85→17 · 76–80→16 · 71–75→15 · … · 6–10→2 · 1–5→1. Renk: 1–9 kırmızı, 10–15 turuncu→sarı, 16–20 parlayan yeşil (oyuncu sayfası). CSV'de her EA niteliğinin yanında **`<ad>_20` sütunu** (34 adet) bilgi amaçlı durur; oyun EA sütunundan çevirir.
- Kadro ekranında nitelik sütunu/görünümü **yok** (karar 2026-09-12): ham nitelikler yalnızca oyuncu sayfasında (satıra tıkla). Görünüm seçici kaldırıldı. (3 harfli kodlar — Acc, Spr… — sütun başlığı gereken yerler için duruyor.)
- **Mevcut yetenek (CA) ve potansiyel (PA) yıldızı** (karar 2026-09-12): OVR gizli kalır ama FM'deki gibi ½–5 yıldız gösterilir; ölçek **mutlak** (kulübe/lige göre değil). **Kalibrasyon 2 (2026-09-12):** eşik tablosu, her eşik yarım yıldız ekler — `<63: ½ · 63: 1 · 68: 1½ · 72: 2 · 75: 2½ · 78: 3 · 81: 3½ · 84: 4 · 87: 4½ · 90+: 5`. 7 aday ligde (3.388 oyuncu): 5★ = 7 oyuncu (OVR ≥ 90: Salah, Mbappé…), 4½★ = 41, 4★ = 77, 3½★ = 195; potansiyelde 5★ = 33. Süper Lig'in 16 kulübünde (~410 oyuncu) tipik dağılım: CA 5★ 0, 4½★ 5, 4★ 14; PA 5★ 2, 4½★ 12. İlk formül `(OVR−50)/8` 88+'ı 5★ yapıyordu ve yuvarlama basamakları düzensiz dağıtıyordu (fazla cömert). Günlükte "Yıldız dağılımı" tabloları (aday ligler + 16 kulüp) kalibrasyonu göstermeye devam eder; eşikler `StarRating.Thresholds` — değişince `csv-turet` ile CSV yenilenir. PA aynı eşiklerle potansiyel OVR'dan; PA ≥ CA.
- **Potansiyel ve yıldızlar CSV'de** (karar 2026-09-12): potansiyel veride yoktu; **bir kez üretilip CSV'ye yazıldı** — `FC26_Oyuncular_Duzeltilmis.csv` sonuna üç sütun: `Potansiyel` (potansiyel OVR), `CA_Yildiz`, `PA_Yildiz`. Oyun başında `Potansiyel` sütunu okunur (herkes aynı potansiyelleri görür, seed'e bağlı değil); yıldız sütunları bilgi/kontrol amaçlı (formülden türetilir). Elle düzeltmek istersek `Potansiyel` sütunu düzenlenir; sütun boşsa/yoksa oyun aynı formülle üretir (yedek yol). Araç: `SuperLig.Console csv-turet [kaynak.csv] [hedef.csv]` — türetilmiş tüm sütunları yazar: Potansiyel, CA/PA yıldızı, 34 adet `_20` (sabit seed 2026; mevcut potansiyelleri korur, boşları doldurur). CSV şimdi 100 sütun.
- Potansiyel formülü (ilk taslak, ayarlanacak): oyuncu id'sine bağlı deterministik rastgele; potansiyel = OVR + yaşa göre büyüme (17: +12…20 · 18: +10…18 · 19: +8…16 · 20: +6…13 · 21: +5…11 · 22: +4…9 · 23: +3…7 · 24: +2…5 · 25: +1…3 · 26: +0…2 · 27+: 0), üst sınır 94. Günlükte "Potansiyel" bölümü kaynağı (CSV / üretim) ve örnek tabloyu yazar. Gelişim motoru bu potansiyele doğru ilerletir.
- OVR oyun içinde **hesaplanır** (mevkiye göre ağırlıklı toplam). EA'nın OVR'ı ile ham hesap arasındaki fark (ort. 1.1) oyuncu başına **kişisel düzeltme (OvrAdjust)** olarak sabitlenir: başlangıçta OVR = EA OVR, sonra nitelikler değiştikçe OVR onlarla birlikte hareket eder.
- **Oyun günlüğü** (`SuperLig.log`, proje kökü / exe yanı, her çalıştırmada sıfırlanır): ayarlar, veri özeti, güç grupları (tam tablo), kura (torba + her deneme), insan koltukları, fikstür (38 hafta + insan–insan maçları), takvim, oyun akışı (her komut, gün ilerlemesi). Sonraki her hesap (maç, transfer, moral, finans) kendi bölümüyle buraya yazılır.
- BASIC'teki D/O/H terk edildi.
- Mevkiler FC kodlarıyla (GK, RB, LB, CB, CDM, CM, CAM, RM, LM, RW, LW, ST, CF); AM (CAM) var.
- Alternatif mevkiler kullanılır.

### İnsan takımları — kuruluş draft'ı
- Herkese eşit bütçe; isteyene üst limitli faizli kredi; muhtemelen ayrı transfer bütçesi.
- Her menajer havuzdan 25-30 kişilik istek listesi hazırlar (gizli).
- Çakışan oyuncular: açık artırma **ya da** biri vazgeçip başka oyuncu seçer (2. tur). Turlar çakışma kalmayınca biter.
- Seçilen oyuncular gerçek kulüplerinden çıkar; kulüp ligdeki 16'daysa yerine **eşdeğer** oyuncu konur (güç korunur). Lig dışı kulüpler ikame almaz.
- **GEÇİCİ (2026-09-12):** draft yazılana kadar insan kulüplerine havuzdan **test kadrosu** doldurulur ki Squad/oyuncu sayfaları kendi takımımızla denenebilsin: aday liglerde Süper Lig dışı kulüplerden OVR 68–80, 3 GK · 8 D · 8 M · 6 F = 25 (seed'e bağlı; Best11 ≈ 75–76, ORTA seviye). Unity'de `GameBootstrap.devFillHumanSquads` ile kapatılır; günlükte "5.1 GEÇİCİ test kadroları". Draft gelince kaldırılacak.

### İnsan takımları — U21 / altyapı
- U21 oyuncuları **gerçek havuzdan** alınır (yaş ≤ 21, **OVR < 70**); seçimi menajerler değil **kod otomatik yapar** (draft yok). 4 takıma toplam ~30 genç.
- Bütçe **yok**; **dengeli toplam**: her takımın gençlerinin toplam değeri eşit(e yakın). Değer = OVR **ve potansiyel** birlikte.
- Potansiyel **kesin** var; veri setinde yoktu, bir kez üretilip CSV'ye yazıldı (bkz. Veri). Denge hesabına potansiyel de girer.
- Havuz yeterli: sette 21 yaş altı 2.752 gerçek oyuncu, OVR < 70 olan ~2.500 (7 ligde ~500). Seçilenler gerçek kulüplerinden çıkar (ligdeki 16'dan alınırsa ikame kuralı geçerli).

### Transfer / AI
- Transfer sistemi **FM gibi** olacak (teklif, karşı teklif, kontrat görüşmesi, bonservis/kiralık, pencere dönemleri).
- AI kulüpler transfer pazarında **tam aktif** (ihtiyaç analizi, teklif, kadro yenileme).
- **Transfer parası yıllık finansla orantılı** (bütçe = gelirin bir fonksiyonu; başarı → gelir → transfer gücü).

### Kupalar
- **İki domestik kupa** (FA Cup + Carabao Cup benzeri).
- **UEFA / Şampiyonlar Ligi var.** Katılımcılar Süper Lig dışından gerçek takımlar ya da karışık. **İlk sezon herkes (4 insan takımı) UEFA'da başlar.**

### Taktik
- Taktikler / roller / talimatlar (instructions) **FM'e yakın** olacak.
- **Maç içi shout'lar** var (FM gibi: Encourage, Demand More, Concentrate, Calm Down, Praise, Berate…); moral/performansa anlık etki.

### Antrenman
- Genel antrenman takım düzeyinde; **bireysel antrenman** için antrenör (coach) atanır.
- Antrenman etkisi antrenörlerin kalitesine/özelliklerine bağlı.

### Staff (teknik ekip)
- Oyun başında **otomatik ve dengeli** staff kadrosu: Scout, Coach, Football Director, Assistant Manager.
- **Staff transferi** var (AI kulüplerden/serbest havuzdan alınabilir, kaybedilebilir).

### Oyuncu psikolojisi / form
- **Oyuncu morali** var.
- **Ayrılmak isteyen oyuncular** (özellikle yıldızlar): mutsuzluk + moral → transfer isteği.
- **Form / maç ratingleri** (maç başı puan, form eğrisi).

### Menajer
- **Kovulma** var: yönetim beklentiyi karşılamayan menajeri kovar (insan menajer için ne olur → açık nokta).
- **Yıllık başarı puanı**: her sezon sonunda her insan menajer için hesaplanır; örn. 5 sezon sonunda kim kazandı bakılır.

### Takım bonusları (prim)
- **Sezon başı genel bonus şeması** ilan edilir, bütçeden ödenir (şampiyonluk, kupa, ilk 4, UEFA turu, maç başı galibiyet primi vb.).
- **Maç başı özel prim** (isteğe bağlı): önemli maçta ekstra prim koyarak o maça motivasyon alınır; bütçeden gider.

### Basın toplantısı / medya
- **Basın toplantısı var** (maç öncesi/sonrası, transfer, kontrat, kriz anları).
- Cevaplar oyuna **etki eder**; etki ve soru veri tabanı → açık nokta. İyi bir soru/cevap veri tabanı gerekli.

### Finans
- Gerçekçi £: piyasa değeri, haftalık maaş.
- **Herkes eşit başlar.** Gelirler: reklam, stad, **kombine** (başarıya bağlı), **haftalık bilet satışı**, **forma satışı** vb.
- Transfer bütçesi yıllık finansla orantılı (yukarıda).

### Maç motoru
- Tulga tarif edecek (bekleniyor). Fikirler: **2D** görünüm; **diğer insan takımlarının maçını izleme** imkânı.

### Arayüz
- **Oyun dili İngilizce** (karar 2026-09-12, FM gibi): menüler, sütun başlıkları, widget'lar, mesajlar, tarih biçimi (en-GB: "Sat 15 Aug 2026"). Nitelik adları EA'nın İngilizce adları (Acceleration, Sprint Speed, Def Awareness…), gruplar Technical / Mental / Physical / Goalkeeping. Ülke adları da İngilizce: CSV'nin `Country` ve `LeagueKey` sütunları İngilizce'ye çevrildi ("England - Premier League"; EA'nın Nation yazımıyla aynı: Korea Republic, China PR, Republic of Ireland…), `isim_duzeltme.csv` Ulke sütunu da. **Türkçe kalanlar:** bu tasarım belgesi, oyun günlüğü (`SuperLig.log`), kod yorumları. Özel adlar olduğu gibi (Süper Lig, kulüp adları).
- **Yepyeni, modern arayüz.** Retro/DOS görünümü, terminal ekranı ve eski BASIC portunun UI'ı **kullanılmaz**.
- **FM gibi yerleşim: solda menü** (Kadro, Taktik, Transfer, Antrenman, Staff, Finans, Lig, Kupalar, Takvim, Gelen Kutusu…), sağda seçilen bölümün içeriği; üstte kulüp/tarih/Continue şeridi.
- Unity 6 ile.
- Eski porttan yalnızca fikir düzeyinde şey alınır: çekirdek–UI ayrımı (async köprü), Unity'den bağımsız saf C# çekirdek.
- **UI Toolkit** (karar, 2026-09-11). Ölçek: sabit piksel modu, DPI/96'dan otomatik (4K %150 → 1.5), pencere 1600 mantıksal px'ten darsa küçültülür; elle ezilebilir (ileride Ayarlar'a).
- Joystick/gamepad ekseninden gelen yön (Navigation) olayları UI'da engellenir — uçuş donanımı takılıyken listelerde seçim kendi kendine yürüyordu.
- Sayfa gezinme: menü sayfaları + menü dışı sayfalar (oyuncu detayı, kulüp kadrosu; ileride staff, maç) `Open` ile açılır, **‹** ile geri (sayfa geçmişi). Oyuncu adı her listede, takım adı puan tablolarında tıklanabilir.
- Kod yapısı: `SuperLig.Core` (saf C#, netstandard2.1) + `SuperLig.Console` (test) + Unity projesi `Unity/SuperLig` (Assets/SuperLig: Scripts/Core kopyası, Scripts/Game, UI, Editor). GitHub: github.com/tulgayaran/SuperLig (private).

## 2. Açık noktalar

### Draft
- [ ] Listeye alınan oyuncunun bedeli: piyasa değeri bütçeden düşer mi, yoksa bedelsiz + sadece maaş mı?
- [ ] Mevki kotası var mı (örn. en az 2 kaleci, en fazla X forvet)?
- [ ] Açık artırma kuralları: minimum artış, süre/tur sayısı, başlangıç fiyatı.
- [ ] Vazgeçme/2. tur: vazgeçen kim (rastgele mi, düşük teklif mi)? Yeni seçim tekrar çakışırsa?
- [ ] İkame oyuncu nasıl seçilir: aynı mevki + OVR ±1, lig dışı bir kulüpten mi alınır, üretilir mi?
- [ ] Liste büyüklüğü 25-30: alt/üst sınır sabit mi, bütçeyle mi sınırlanır?
- [ ] Draft sırasında 16 AI kulübün kadrosu görülebilir mi (onlardan da oyuncu alınabilir — evet, ikame kuralı bunun için)?

### U21 / altyapı
- [x] Gerçek havuzdan, yaş ≤ 21, OVR < 70; kod otomatik seçer; bütçe yok, dengeli toplam; potansiyel var ve denge hesabında.
- [ ] Kişi başı sayı (30/4 ≈ 7-8?) ve alt OVR sınırı var mı (örn. ≥ 55)?
- [ ] Denge yöntemi (öneri: aynı mevki şablonu her takıma — 1 GK, 2 CB, 1 bek, 2 orta, 1 kanat, 1 ST; her slot için OVR+potansiyel değeri birbirine en yakın 4 oyuncu bulunup takımlara dağıtılır; toplam farkı ±2 içinde).
- [ ] Havuz sınırı: yalnızca lig dışı kulüplerden mi, 16 AI kulübün gençleri de alınabilir mi (ikame gerekir)?
- [ ] Potansiyel üretimi: yaş + OVR'dan aralık (örn. 18 yaş 62 OVR → 70-85), seed'li; bilinen wonderkid'lere bonus?
- [ ] Sonraki sezonlar: yeni 16-17 yaş üretimi (regen) havuza eklenir mi?

### Oyuncu değerlendirme (OVR gizli)
- [x] OVR gösterilmez; menajer nitelikleri okur.
- [x] Yalnızca 29 ham nitelik (+5 GK) görünür, 1–20 ölçeğinde; EA'nın 6 özeti gösterilmez.
- [ ] Ham niteliklerin ekran kodları (Acc, Spr, Fin, SPa…) ve oyuncu sayfasındaki Technical/Mental/Physical gruplaması — gözden geçirilecek (adlar EA'nın İngilizce adları); maç motoru için kendi özet nitelikleri (örn. hücum/savunma/fizik endeksi) tanımlanacak mı?
- [x] Kadro ekranında CA/PA yıldızı gösterilir (eşik tablosu Veri bölümünde). Ölçek mutlak (kendi kadrosuna göre görece değil); oynayınca yeniden bakılır.
- [ ] Potansiyel büyüme aralıkları (ilk taslak) ve üst sınır 94 — oynayıp ayarlanacak (değişince `csv-turet` ile CSV yenilenir). Kendi kadrosunda PA tam görünür mü, yoksa scout/coach kalitesine göre bulanık mı (FM'de coach raporu ±)? Rakip kadrolarda PA kesin gizli/scout tahmini.
- [ ] **Mevki uygunluğu** (karar 2026-09-12, sonra yapılacak): şimdilik EA'nın Position + Alternative positions sütunları kullanılıyor (ana yeşil, alternatif turuncu). İleride ham niteliklerden her 13 mevki için uygunluk türetilip FM gibi 5 kademe renkle gösterilecek (aday: `OvrAt(mevki)/OVR` oranı; eşikler oynanarak kalibre edilir; maç motorunda mevki dışı oynatma cezası da buradan). Mevki antrenmanı ile gelişebilir mi → açık.
- [ ] Transfer listelerinde/aramada sıralama ölçütü ne olur (OVR yokken): nitelik filtreleri + scout yıldızı + piyasa değeri.
- [ ] Piyasa değeri gösterilir (OVR'ın dolaylı göstergesi) — kabul mü?

### Lig / gruplar
- [x] Ölçüt, aday ligler, kura kuralı — karar verildi (yukarıda).
- [x] Eşikler 80/75 kaldı; kura 7/6/3 (ALT grubu çok zayıf). Kadro < 18 kulüpler kura dışı; kadro < 25 olanlar draft sonrası takviye alır.
- [ ] Takviye kuralı: kaç oyuncu, hangi mevkiler (eksik mevkiler önce), OVR bandı (kulübün Best11 ±5?), havuzun hangi liglerinden?
- [ ] ALT grubundaki Eredivisie/Primeira küçük kulüpleri (Best11 64-68) hâlâ çok zayıf — ALT için alt eşik (örn. Best11 ≥ 70) konsun mu?
- [x] Tüm lig ve kulüp adları gerçek/tam adlarıyla (arkadaş arası oyun). Eşleme tablosu: `Data/isim_duzeltme.csv` (157 kayıt: 45 lig + kısaltma/lisanssız kulüp adları). Oyun bu tabloyu yükleyerek CSV'yi okur.
- [ ] Küme düşme/çıkma var mı (kapalı lig?)

### Kupalar
- [x] İki domestik kupa + UEFA var; ilk sezon herkes UEFA'da.
- [ ] Domestik kupa formatları: 20 takım mı, alt liglerden (havuzdan) takım eklenir mi? Tek maç mı, rövanşlı mı? Carabao benzeri kupa hangi turdan başlar?
- [ ] UEFA formatı: kaç takım, gruplu mu lig usulü mü (yeni ŞL formatı), Süper Lig dışı katılımcılar hangi ölçütle seçilir (Best11)? 2. sezondan sonra katılım lig sırasına göre mi?
- [ ] Avrupa Ligi / Konferans Ligi de var mı, yoksa tek kupa?
- [ ] UEFA gelirleri (katılım + tur primi).

### Transfer
- [ ] FM'e yakınlık derecesi: menajer/oyuncu/kulüp üçlü görüşme, karşı teklif, ajan, bonservis + kiralık, taksit, satış payı, opsiyon maddeleri — hangileri?
- [ ] Transfer pencereleri (yaz/kış) ve tarihleri.
- [ ] Transfer bütçesi formülü: yıllık gelirin yüzdesi? yönetim kararı? kalan bütçe devreder mi?
- [ ] AI kulüplerin insan takımına teklif yapması (yıldızı kapmaya çalışması) — evet mi?

### Taktik / maç
- [ ] Formasyonlar, roller (FM rol adları?), takım talimatları, oyuncu talimatları — kapsam.
- [x] Maç içi shout'lar var.
- [ ] Shout listesi ve etkileri: takıma mı, tek oyuncuya mı; sıklık sınırı (aynı shout art arda → etkisiz/ters etki); oyuncu kişiliğine göre farklı tepki (Berate → bazıları motive olur, bazıları çöker); devre arası konuşma da var mı?
- [ ] Ağda: shout host'a komut olarak gider, maç motoru bir sonraki dakikada uygular.
- [ ] Maç motoru: 2D görünüm; hız; diğer insan maçını izleme (aynı anda oynanan maçlar arasında geçiş?).
- [ ] Oyuncu rating ölçeği (FM 6-10?), form penceresi (son 5 maç?).

### Antrenman / staff
- [ ] Antrenman kategorileri (FM'deki gibi programlar mı, basit odak mı?), haftalık takvim.
- [ ] Bireysel antrenman: hangi nitelikler hedeflenebilir, coach kalitesi nasıl etki eder.
- [ ] Staff modeli: her staff'ın nitelikleri (scout: yetenek görme; coach: alan uzmanlığı; FD: kontrat/pazarlık; AsMan: taktik/moral?). Sayı kotaları (kaç coach, kaç scout).
- [ ] Başlangıç staff dengesi: 4 takıma eşdeğer nitelik toplamı (U21 gibi şablon).
- [ ] Staff transferi: maaş, kontrat, AI kulüplerin staff'ı da gerçek mi (veri yok → üretilir).

### Moral / oyuncu psikolojisi
- [ ] Moral etkenleri: süre, sonuçlar, maaş, kadro rekabeti, yaş/hedef.
- [ ] Ayrılma isteği eşiği ve sonucu: transfer listesi mi, zorunlu satış mı, performans düşüşü mü?

### Takım bonusları
- [x] Sezon başı şema + maç başı özel prim, ikisi de bütçeden.
- [ ] Sezon şeması kalemleri ve ödeme zamanı (hedef tutunca mı, sezon sonunda mı); şema sezon ortasında değiştirilebilir mi (düşürmek moral bozar)?
- [ ] Maç primi etkisi: yalnızca o maça motivasyon (+); büyüklüğe göre kademeli, **azalan getiri** ve **alışkanlık**: sık verilirse etkisi düşer, kesilince moral eksiye döner ("prim bekleyen takım"). Böylece parası çok olan spam yapamaz.
- [ ] Üst sınır: maç primi ≤ haftalık maaş bordrosunun X'i; sezonda en fazla N kez?
- [ ] Prim kişi bazlı mı takım bazlı mı (kadroda oynayanlara mı herkese mi); kaybedilen maçta ödenir mi (galibiyet şartı)?
- [ ] AI kulüpler de prim uygular mı (aynı kural setiyle)?

### Basın toplantısı
- [x] Var; cevaplar etki eder.
- [ ] Ne zaman: maç öncesi (her maç mı, sadece önemli maçlar mı?), maç sonrası, transfer açıklaması, yeni sezon, kriz (kötü seri, yıldızın ayrılma isteği). Basın sorumlusuna devretme seçeneği (FM gibi) var mı?
- [ ] Etki alanları (öneri): **oyuncu morali** (övülen/eleştirilen oyuncu, takım), **yönetim güveni**, **taraftar**/kombine talebi, **rakip motivasyonu** (kışkırtma), **medya ilişkisi** (agresif cevaplar → daha sert sorular), **rakip menajerle ilişki** (4 insan arası gündem: rakibe laf atma diğer oyuncuların ekranına haber olarak düşer).
- [ ] Cevap modeli (öneri): her soruya 4-6 hazır cevap, her cevabın bir **tonu** (kendinden emin / mütevazı / saldırgan / kaçamak / oyuncuyu öv / oyuncuyu eleştir) ve etki vektörü (moral ±, yönetim ±, taraftar ±, rakip ±). Cevap etkisi küçük ama birikimli; ton tutarsızlığı (bir hafta öv, ertesi hafta yerden yere vur) ek ceza.
- [ ] **Soru veri tabanı** (öneri): kendi yazacağımız **şablonlu soru bankası** (CSV/JSON): bağlam (maç öncesi/sonrası, sonuç tipi: farklı galibiyet/mağlubiyet/beraberlik, seri, derbi, kupa, transfer, kontrat, sakatlık, disiplin) × değişkenler ({rakip}, {oyuncu}, {skor}, {sıra}, {rakip menajer}) → 200-300 şablondan binlerce farklı soru. Tekrar önleme: son N soruyu hatırla. Türkçe yazılır; ileride İngilizce dil dosyası eklenebilir.
- [ ] Gazeteci kişilikleri (yandaş/tarafsız/muhalif) soru seçimini etkiler mi?
- [ ] 4 insan arası "medya savaşı": rakip menajer hakkında söylenenler ona haber olarak gider, cevap hakkı doğar (eğlence öğesi).

### Menajer
- [ ] Kovulma ölçütü: yönetim beklentisi (hedef sıra/kupa), güven puanı, kaç kötü sonuç.
- [ ] İnsan menajer kovulunca ne olur: başka takıma mı geçer (kalan 16'dan?), o sezon izleyici mi, oyun biter mi?
- [ ] Yıllık başarı puanı formülü: lig sırası, kupalar, UEFA, finans, hedef aşımı ağırlıkları. Çok sezonluk toplam (5 sezon?).

### Oyuncu gelişimi
- [ ] Yaş eğrisi, oynanan dakika, performans, sakatlık etkileri; antrenman etkisi; sezon içi mi sezon sonu mu?

### Arayüz
- [x] Modern arayüz, retro yok; FM gibi solda menü, sağda içerik.
- [x] UI teknolojisi: UI Toolkit.
- [ ] Görsel dil: koyu tema? Kulüp renklerine göre tema? Sol menünün alt sekmeleri (FM'deki gibi ikinci seviye)?
- [ ] Gelen kutusu (inbox) / haber akışı var mı (FM'in ana iletişim kanalı)?
- [ ] Çözünürlük/ölçekleme hedefi (1080p/1440p, pencere modu).
- [ ] Oyuncu portreleri/kulüp logoları: lisans yok → jenerik ikon/renk mi, EA url'den indirilen görseller mi (sadece arkadaş arası)?

### Ağ
- [x] Model (karar): oyun **gün gün** ilerler (Football Manager gibi). Gün içinde herkes eş zamanlı hareket eder (transfer teklifi, kadro, kontrat…); gün sonunda **4 oyuncu da Continue** deyince bir sonraki güne geçilir. Sıra tabanlı değil, senkron bariyer.
- [x] Mimari: **host otoriter**. Tüm dünya durumu (16.228 oyuncu, kulüpler, takvim, finans) yalnızca host'ta; istemciler görünüm + eylem gönderir (teklif, dizilim, değişiklik). Host doğrular, uygular, sonucu herkese yayınlar. Maç simülasyonu host'ta koşar, olaylar istemcilere akar. İstemcilerde yalnızca ekranda gösterilecek veri (kendi kadrosu, aradığı oyuncular, tablolar) — host'tan istenir/önbelleğe alınır.
- [x] Bağlantı: internet, herkes evinde. Unity **Relay + Netcode for GameObjects** (NAT/port açma derdi yok; ücretsiz kota 4 kişiye fazlasıyla yeter). Host bir kod üretir, diğerleri kodla girer.
- [x] Kopma: herkes bekler, düşen yeniden bağlanır (host oturumu açık tutar; istemci geri gelince tam durum yeniden gönderilir).
- [x] Kayıt yalnızca host'ta; host hep aynı kişi.
- [x] Tam 4 oyuncu şart (şimdilik). Lobby 4 dolunca başlar.
- [ ] Continue beklerken kim hazır göstergesi (evet). AFK için zorla ilerletme: yok (herkes bekler).
- [ ] Host'un da kendi Unity istemcisi var (host = sunucu + oyuncu, ayrı sunucu programı yok).

- [ ] Potansiyel üretimi: gerçek oyuncular için de (veri setinde yok) — yaş + OVR'dan.

### Finans
- [x] Herkes eşit başlar; gelirler reklam + stad + kombine + haftalık bilet + forma satışı; transfer bütçesi yıllık finansla orantılı.
- [ ] Başlangıç bütçesi (£), kredi limiti/faizi.
- [ ] Maaş = piyasa değeri fonksiyonu? Kontrat süresi/yenileme.
- [ ] Stad kapasitesi insan takımları için nasıl belirlenir; kombine/bilet/forma satışı başarıya nasıl bağlanır (lig sırası, seri, yıldız oyuncu)?
- [ ] AI kulüplerin finansı da simüle edilir mi (gerçek gelir tahminleri) yoksa sadece transfer bütçesi mi?

### Maç motoru
- [ ] Tamamı — Tulga'nın tarifi bekleniyor.

## 3. Menü yapısı (FM2025 referans — tek tek üstünden geçilecek)

İşaretler: **[+]** alınacak · **[-]** çıkarılacak · **[~]** değişerek alınacak · **[?]** karar bekliyor

### Sol ana menü
FM2025'ten alınan menüler (çıkarılanlar: Squad Planner, Dynamics, Data Hub, Medical Centre, Club Info, Club Vision, Dev. Centre — listeye girmez).

| Menü | Karar | Not |
|---|---|---|
| Home | [+] | |
| Inbox | [+] | |
| Squad | [+] | |
| Tactics | [+] | |
| Staff | [+] | |
| Training | [+] | |
| Schedule | [+] | |
| Competitions | [+] | |
| Scouting | [+] | |
| Transfers | [+] | |
| Finances | [+] | |

### Üst şerit (genel, her sayfada)
| Öğe | Karar | Not |
|---|---|---|
| Kulüp logosu + kulüp – menajer adı | [?] | |
| Tarih + CONTINUE | [+] | Ağda: 4 kişi hazır göstergesi yanında |
| Arama kutusu, geri/ileri gezinme | [?] | |

### Şemalar
![Şema 1 — Genel yerleşim](sema_genel.svg)

![Şema 2 — Home](sema_home.svg)

![Şema 3 — Inbox](sema_inbox.svg)

### HOME sayfası
Alt sekme şeridi **yok** (Inbox'ta da yok) (FM'deki My Profile / My Contract / Promises / Targets / Relationships / My History / Notebook sekmeleri alınmaz).

| Widget | Karar | Not |
|---|---|---|
| Next Match (rakip, tarih, saat, sıra v sıra, ev/dep, stad, hava, rakip menajer, geçmiş karşılaşmalar) | [+] | İskelette dolu: rakip, tarih, lig sırası, ev/dep, rakip menajer (insan/AI). Stad, hava, geçmiş karşılaşmalar yer tutucu |
| Team News (iki takımın sakat/cezalı listesi) | [+] | Sakatlar gerçek veriden; cezalılar maç motoru (kart) ile |
| Fixtures (son 3 sonuç + gelecek maçlar, lig/kupa etiketi) | [+] | Dolu |
| League Table (+ sıra grafiği) | [+] | Dar tablo (POS · TEAM · P · GD · PTS) dolu; sıra grafiği maçlar başlayınca |
| Player Stats (gol kralı, en yüksek rating, asist, pas %, maçın adamı, sarı kart) | [~] | Gol/rating/asist gerçek sayaçlardan (maç motoru gelince dolar); pas %, MoM, kart yer tutucu |
| Team Stats (gol atılan/yenilen + lig içi sıra, kart, ortalama seyirci) | [~] | Gol atılan/yenilen ve lig sırası tablodan; kart, seyirci yer tutucu |
| Targets (yönetim hedefleri) | [~] | Yer tutucu — yönetim/beklenti sistemi ile |
| Promises (oyunculara verilen sözler) | [~] | Yer tutucu — oyuncu etkileşimi ile |
| Finance (bakiye, kâr/zarar, transfer bütçesi, maaş bütçesi, bakiye grafiği) | [~] | Alanlar bağlı (Balance / TransferBudget / WageBudget), finans sistemi gelince dolar |
| Training (haftalık program, taktik stil, en kötü antrenman) | [~] | Yer tutucu — Training sayfası ile |
| Inbox özeti widget'ı | [-] | Şema 2'de yok; Inbox kendi sayfasında (iskeletteki geçici INBOX kutusu kaldırıldı, 2026-09-12) |

Yerleşim (Şema 2 ile aynı): 1. satır NEXT MATCH (2 sütun) · TEAM NEWS · FIXTURES; 2. satır LEAGUE TABLE (uzun) · PLAYER STATS / TEAM STATS · TARGETS / PROMISES · FINANCE / TRAINING. Sayfa dikey kaydırılır.

### SQUAD sayfası
Alt sekme şeridi: **Overview · Registration · All Players** — [+]

| Sekme / öğe | Karar | Not |
|---|---|---|
| **Overview** (ilk 11 + yedekler + kadro dışı) | [+] | FM görünümü: solda slot etiketi (GK, DR, DCR, DCL, DL, MCR, MCL, AMR, AMC, AML, STC, S1…S9, –), tıklanabilir/sürüklenebilir |
| Overview sütunları (karar 2026-09-12, FM ile birebir): PKD (slot) · INF · NAME (renksiz) · POSITION (FM yazımı: "D (RC), DM") · **CA** (mevcut yetenek, ½–5 yıldız) · **PA** (potansiyel, ½–5 yıldız, mavi) · CON · SHP · MORALE · PLAYING TIME HAPPINESS · LAST 5 GAMES (5 çubuk) · APPS "x (y)" · GLS · AST · AV RAT | [+] | **OVR sütunu yok**; CA/PA yıldızı OVR'dan formülle (bkz. Veri). Satır sırası: ilk 11 şablon sırası → S1…S9 → kadro dışı (OVR'a göre) |
| Overview üst araçlar: PLAYERS başlığı + kulüp bilgisi · Quick Pick · Filter — nitelik görünümü **yok**, nitelikler oyuncu sayfasında | [+] | Mevki filtre butonları alınmadı. Kadro seçilmemişse ekran ilk açılışta otomatik Quick Pick yapar (4-2-3-1 şablonu, OVR'a göre en iyi 11 + 9 yedek, yedekte 1 kaleci); Tactics gelince formasyon oradan |
| Squad sayfası **yalnızca kendi kulübümüz** (karar 2026-09-12); kulüp seçici dropdown kaldırıldı | [+] | Diğer kulüplerin kadrosu: **puan tablosunda takıma tıkla** (Competitions ve Home) → "kulüp kadrosu" sayfası: aynı Overview tablosu + All Players sekmesi, ‹ ile geri; Quick Pick yok (AI kulüp kendi dizilir), Registration yok. Kendi takımımıza tıklayınca Squad menüsü açılır |
| **Registration** (kupa/lig kadro kaydı) | [+] | UEFA listesi + lig listesi; yerli/yabancı kuralı var mı → açık nokta |
| **All Players** (tüm kadro düz liste) | [+] | Sütunlar: INF · NAME · POSITION · CA · PA · NAT · HEIGHT · WEIGHT · AGE · FOOT · TRANSFER VALUE; "General Info" görünüm seçici + Filter |
| All Players görünüm seçenekleri (General Info / Contract / Stats / Attributes…) | [?] | FM'de görünüm değiştirilebilir; bizde sabit birkaç görünüm? **Attributes görünümü şart** (OVR yok, menajer buradan değerlendirir) |
| Satır etiketleri (INF): Wnt (istenen), Inj (sakat), Rst (dinlenme), Agn (menajer), Spt (spot), Wtg, PR, Prm, Lst, Unr, U18, Yth | [?] | Hangi etiketler bizde var? |
| Sağ altta: "Rules for … match" + lig seçici | [-] | Gerekli değil (tek lig + kupalar; kayıt kuralı Registration'da) |

![Şema 4 — Squad](sema_squad.svg)

### OYUNCU sayfası (Player › Overview)
Menüde yok; **herhangi bir listede oyuncuya tıklayınca** açılır, sol üstteki **‹** ile bir önceki sayfaya dönülür (sayfa geçmişi; menüdeki vurgu açıldığı sayfada kalır). Alt sekme şeridi şimdilik **yok** (yalnızca Overview). FM referansı: Player › Overview ekranı (karar 2026-09-12).

| Öğe | Karar | Not |
|---|---|---|
| Üst: kimlik kartı (foto yerine baş harfler, ülke, yaş, boy/kilo, milli maç —) · sözleşme kartı (kulüp; değer/ücret/bitiş/statü —) · **Coach Summary** (CA yıldızı + kısa özet metni, altında POTENTIAL ABILITY yıldızı) | [+] | Özet metni ilk taslak: kulüp içi OVR sırası (ilk 11 / rotasyon / yedek) + PA–CA farkı ("hâlâ gelişebilir"); staff gelince antrenör görüşü olur |
| **POSITIONS**: saha krokisi (bizim kale altta; ana mevki yeşil, alternatifler turuncu) + FM yazımı; altında ROLE AND DUTY | [~] | Şimdilik mevkiler **doğrudan veriden** (EA `Position` + `Alternative positions`, en fazla 3). **İleride (karar 2026-09-12):** her mevki için ham niteliklerden **uygunluk** hesaplanacak ve FM gibi kademeli renkle gösterilecek (Natural / Accomplished / Competent / Unconvincing / Awkward: yeşil → açık yeşil → sarı → turuncu → soluk). Aday formül: mevkiye göre ağırlıklı OVR zaten var (`OvrAt(mevki)`, RatingCalculator ağırlıkları) → uygunluk = OvrAt(mevki) / OVR; EA'nın ana/alternatif mevkileri "Natural" çapası olur; ileride mevki antrenmanı ile uygunluk gelişir. Rol/görev listesi Tactics ile gelecek |
| **Nitelikler**: üç sütun **Technical · Mental · Physical** (kaleciye Technical yerine **Goalkeeping** bloğu), alfabetik, **1–20** sayı + ad sütununun altında değer çubuğu (20 = tam genişlik). **Renk FM gibi (karar 2026-09-12):** 1–9 kırmızı (koyudan parlağa), 10–15 turuncudan sarıya, 16–20 gittikçe parlayan yeşil — sayı ve çubuk aynı renkte; Physical altında boy/kilo | [+] | OVR ve EA özetleri yok. Gruplama: Technical = Crossing, Curve, Dribbling, Finishing, Free Kick Accuracy, Heading Accuracy, Long Shots, Long/Short Passing, Penalties, Shot Power, Volleys, Ball Control, Standing/Sliding Tackle · Mental = Aggression, Composure, Def Awareness, Interceptions, Positioning, Reactions, Vision · Physical = Acceleration, Agility, Balance, Jumping, Sprint Speed, Stamina, Strength · Goalkeeping = 5 GK + Short/Long Passing |
| Sağ bilgi paneli: PREFERRED FOOT (+ zayıf ayak ★) · SKILL MOVES ★ · REPUTATION · PERSONALITY · MEDIA DESCRIPTION · **PLAYER TRAITS** (EA play style'ları) | [~] | Şöhret / kişilik / medya tanımı yer tutucu (sistemleri yok); play style'lar gerçek veri |
| Widget: **FITNESS** (durum, kondisyon ve maç formu çubuğu, sakatlık riski —) | [+] | |
| Widget: **TRAINING** · **CONTRACT** · **BANS** · **TRANSFER STATUS** | [~] | Yer tutucu; Training / finans / maç motoru / transfer sistemleri gelince dolacak |
| Widget: **FORM** (son maç puanları çubuk grafiği, ort. puan, gol, asist) · **SEASON STATS** (yarışma bazlı APPS/GLS/AST/AV RAT: Süper Lig, Kupa 1, Kupa 2, UEFA) | [+] | Maç motoru gelince dolar |
| Dynamics · Biography · Playing Time Pathway · Plans · Career Stats | [-] | Alınmadı (karar 2026-09-12); widget'lar buna göre dağıtıldı: 4 + 3 |
| FM'in üst sekmeleri: Contract · Transfer · Development · Reports · Discuss · Comparison · History | [?] | Hangileri alınacak? Şimdilik yalnızca Overview |

![Şema 12 — Oyuncu sayfası](sema_player.svg)

### TACTICS sayfası
Alt sekme şeridi: **yalnızca Overview** (FM'deki Player, Set Pieces, Penalties, Captains, Match Plans, Opposition Instructions sekmeleri alınmaz).

| Öğe (Overview) | Karar | Not |
|---|---|---|
| Taktik slotları 1/2/3 (kayıtlı taktikler) + taktik adı/formasyon seçici | [?] | Kaç slot? |
| Familiarity (aşinalık) ve Intensity (yoğunluk) barları | [?] | |
| Sol panel: Tactical Style · Mentality · In Possession / In Transition / Out of Possession talimatları (CHANGE) | [?] | FM talimat listesinin kapsamı → Taktik açık noktası |
| Saha: formasyon şeması, oyuncu kartları (numara, ad, Rol–Görev: AF-At, AM-Su, DLP-Su, BPD-De, WB-Su, SK-Su…), sürükle-bırak | [+] | Roller FM'e yakın |
| Subs (yedekler 9/9) listesi, "Pick Player" boş slot | [+] | Yedek sayısı lig kuralı (9? 7?) → açık nokta |
| Team Fluidity göstergesi | [?] | |
| Recent Matches Analysis (Positives / Negatives) | [?] | Analiz motoru ister; ilk sürümde [-] önerisi |
| Sağ tablo: POSITION/ROLE/DUTY · ROLE ABILITY (yıldız) · PI (oyuncu talimatı) · PLAYER · INF · CON · SHP · MO · POSITION · TAC FAMI · MATCH LOAD · LAST 5 · GWIN% · APPS · AST/90 · GLS · AV RAT | [?] | Hangi sütunlar? Role Ability yıldızı = niteliklerden rol uyumu (OVR gizli olduğu için önemli gösterge) |
| Üst araçlar: Selection Info · Selection Advice · Quick Pick · Filter | [?] | Quick Pick = asistanın otomatik 11 seçmesi |

![Şema 5 — Tactics](sema_tactics.svg)

### STAFF sayfası
Alt sekme şeridi: **Overview · Coaching Team · Recruitment Team · Medical Team · Staff Search** (FM'deki Responsibilities, Staff Shortlist, Job Centre, Job Security alınmaz).

| Öğe | Karar | Not |
|---|---|---|
| Overview: üç kart — Coaching Team / Recruitment Team / Medical Team (kişi sayısı, "yönetim ekip büyüklüğünden memnun" notu, kişi ikonları dolu/boş) | [+] | |
| Kartlarda rol listesi "dolu/kota" (örn. 1/1 Assistant Manager, 9/9 Coaches, 13/14 Scout, 4/4 Physio…) | [+] | Bizim rol kümesi FM'den küçük → açık nokta |
| Overview: her ekip için lig karşılaştırma bar grafiği (ligdeki en yüksek/en düşük çizgisi, kendi değerimiz) | [?] | Güzel gösterge; 20 takım verisi bizde var, ucuz |
| Coaching Team sekmesi: coach listesi + nitelikleri (GkS, GkH, GkD, Def, Att, Fit, Men, Tec, TCo, SPC, Mgm) | [+] | Antrenman etkisi buradan |
| Recruitment Team sekmesi: DoF, Chief Scout, scout'lar (Judge P / Judge A / Ana D nitelikleri), Loan Manager | [+] | |
| Medical Team sekmesi: Head Physio, Doctor, Sports Scientist (Phy, SpS) | [+] | Medical Centre menüsü yok; sakatlık yönetimi buradan mı? → açık nokta |
| Staff Search: staff transfer pazarı (filtre, teklif, kontrat) | [+] | Staff transferi kararı için ekran |
| Alt butonlar: Board Staff · U21 Staff · U18 Staff | [?] | U21 takımımız var → U21 staff'ı gerekli mi? |
| Responsibilities (yetki dağılımı) butonu | [-] | Sekme de kaldırıldı; yetkiler sabit |

![Şema 6 — Staff](sema_staff.svg)

### TRAINING sayfası
- Şimdilik geçildi; **sade** bir şey olacak (FM'in tam antrenman takvimi değil). Detay sonra.

### SCHEDULE sayfası
Alt sekme şeridi: **Fixtures · Calendar** (FM'deki Events, Reminders alınmaz).

| Öğe | Karar | Not |
|---|---|---|
| Fixtures listesi, aya göre gruplu: DATE · TIME · OPPOSITION (logo) · TV · VENUE (H/A) · RESULT (G/B/M renkli nokta + skor) · COMPETITION | [+] | Kupa/UEFA maçları farklı zemin rengi (FM'deki gibi) |
| Üst araçlar: görünüm seçici (Fixtures) · Season seçici (‹ ›) · Filter | [?] | Sezon geçmişine bakmak için Season seçici faydalı |
| Sağ panel: sıradaki maç kartı — rakip logosu, sıra, H/A, turnuva, tarih, stad, hava | [+] | Home'daki Next Match ile aynı bileşen |
| Sağ panel: turnuva kuralları (kayıt, U21 muafiyeti, 5 değişiklik / 3 duraklama, 9 yedek) | [?] | Kurallarımız netleşince |
| Sağ panel: iki takımın Team News (sakat/cezalı) + Previous Meetings | [+] | |
| Calendar sekmesi: aylık takvim ızgarası (maçlar, transfer penceresi, kupa kuraları, sezon başı/sonu) | [+] | Ağda "gün" kavramı burada görünür |
| Alt butonlar: U21 Fixtures · U18 Fixtures | [?] | U21 takımı maç oynar mı (U21 ligi var mı)? → açık nokta |
| Alt butonlar: Responsibilities · Arrange Friendly | [?] | Hazırlık maçı düzenleme: sezon öncesi gelir/form için mantıklı; Responsibilities [-] |

![Şema 7 — Schedule](sema_schedule.svg)

### COMPETITIONS sayfası
Tek ekran, alt sekme yok. Her turnuva bir sütun: **Süper Lig · UEFA · Kupa 1 (FA Cup benzeri) · Kupa 2 (Carabao benzeri)** (FM'deki 5. sütun Community Shield bizde yok — sezon açılış maçı istenirse eklenir).

| Öğe (her sütunda) | Karar | Not |
|---|---|---|
| Turnuva başlık kartı (logo + ad, turnuvaya özel renk) | [+] | Gerçek logolar lisanssız → jenerik ikon/renk |
| Board Expectation (yönetim hedefi) + Performance barı | [+] | Kovulma/başarı puanı bu hedeflere bağlanır |
| Lig sütunu: Recent Form (son 5) + League Positions sıra grafiği + tam puan tablosu (POS, INF, TEAM, P, W, D, L, GD, PTS; UEFA/küme bölgeleri renkli) | [+] | Küme düşme yoksa alt bölge rengi yok. **Takıma tıklayınca o kulübün kadrosu açılır** (Home'daki tabloda da; karar 2026-09-12) |
| UEFA sütunu: lig aşaması tablosu (Q1-Q8 direkt, PI play-off, elenme bölgeleri) ya da grup tablosu — formata göre | [?] | UEFA formatı açık nokta |
| Kupa sütunu: mevcut tur eşleşmeleri listesi ("X or Y v Z"), "Next round" tarihi, bizim eşleşmemiz logolu büyük gösterim; elendiysek "Knocked out in … by …" | [+] | |
| Alt bölüm (her sütun): Top Goalscorer / Highest Avg Rating / Most Assists — kendi takımımız için | [?] | Turnuva geneli mi, takımımız mı? FM: takımımız |
| Alt butonlar: Team Stats · Player Stats · Rules | [?] | Rules: turnuva kuralları sayfası (kayıt, yedek sayısı, kura) |

![Şema 8 — Competitions](sema_competitions.svg)

### SCOUTING sayfası
Tek ekran, alt sekme yok (FM'deki Scouting Centre, Players, Recruitment Focus, Scouting Coverage, Shortlist sekmeleri alınmaz; işlevleri bu ekranda).

| Öğe | Karar | Not |
|---|---|---|
| Üst bilgi şeridi: Transfer Window (açık/kapalı, kalan gün) · Scouting Range (World/Avrupa…) · Scouting Budget · Transfer Budget · Wage Budget | [+] | Scouting bütçesi: gözlemci maliyeti bütçeden düşer |
| Sol: Recruitment Focuses — bölge/lig/ülke odakları listesi (ekle/düzenle/sil), mevki filtresi | [+] | Bizde havuz = 45 lig; odak = lig/ülke + mevki + yaş aralığı |
| Sol alt: Scouting Coverage dünya haritası (taranan bölgeler renkli) | [?] | Görsel şıklık; harita SVG gerekir |
| Sağ: Scouting Recommendations tablosu — INF · RF MATCHES · NAME (kulüp logosu) · POSITION (+ rol) · AGE · TYPE (Requested Reports / Ongoing Priority Focus / Agent Offers) · TRANSFER VALUE (aralık veya "Not for Sale") · REC (A/B+/B/B-… harf notu) · KNOWLEDGE (Extensive/Marginal/Minimal) | [+] | **REC notu ve KNOWLEDGE, OVR gizliyken en önemli göstergeler**: scout kalitesi × bilgi düzeyi → notun doğruluğu |
| Oyuncu satırına tıkla → oyuncu profili (nitelikler, scout raporu, teklif ver, kısa listeye al) | [+] | Profil ekranı ayrı tasarlanacak |
| Shortlist (kısa liste) | [?] | Sekme yok; sağ tabloda filtre ("sadece kısa listem") olarak mı? |
| Satır etiketleri: Wnt (istenen), Loa (kiralık), Bid (teklif var) + ülke bayrağı/ad | [?] | |

![Şema 9 — Scouting](sema_scouting.svg)

### TRANSFERS sayfası
Alt sekme şeridi: **Transfer Centre · Clauses** (FM'deki Director of Football, Transfer History alınmaz).

| Öğe | Karar | Not |
|---|---|---|
| Üst bilgi şeridi: Transfer/Kontrat sorumlusu (menajer) · Scouting Centre özeti (X öneri, Y aktif) · Transfer Budget Remaining (+ gelecek sezon) · Wage Budget Available | [+] | Sorumlu her zaman menajer (yetki devri yok) → sadece bilgi |
| Clauses özeti: "N madde alınıp satılabilir" + madde kartları (örn. %30 satış payı) | [?] | Madde (clause) sistemi Transfer açık noktasına bağlı: satış payı, opsiyon, taksit var mı? |
| Transfer Activity: All / In / Out sekmeleri; Hide Inactive Deals; Show Filters | [+] | |
| Aktivite listesi, mevkiye göre gruplu: NAME (yaş, tür: bonservis/kiralık) · CLUB (N teklif) · POSITION (+ rol) · STATUS · COST; satır ucunda kabul / bekle / reddet ikonları | [+] | Gelen ve giden bütün müzakereler tek listede; ağda her insan kendi listesini görür |
| Alt bilgi: Potential Wages Saved · Potential Total Transfer Income | [?] | |
| Clauses sekmesi: kontrat/transfer maddelerinin listesi (kendi oyuncularımızda ve satılanlarda) | [+] | Kapsam madde sistemine göre |

![Şema 10 — Transfers](sema_transfers.svg)

### FINANCES sayfası
Alt sekme şeridi: **tümü alınır** — Summary · Income · Expenditure · Wages · FFP · Debt and Loans · Sponsors and Other · Projection.

| Öğe | Karar | Not |
|---|---|---|
| Summary: Overall Balance (alan grafiği, aylık, çok sezon) | [+] | |
| Summary: Profit/Loss this month · This Season · Last Season + aylık kâr/zarar grafiği | [+] | |
| Summary: Income this month (grafik + breakdown: Gate Receipts, Season Tickets, TV Revenue, Merchandising, Players Sold, Prize Money, Investments) | [+] | Gelir kalemleri finans kararıyla uyumlu (bilet, kombine, TV, forma/merch, transfer, ödül) |
| Summary: Expenditure this month (grafik + breakdown: Player Wages, Bonuses, Loyalty Bonuses, Staff Wages, Non-Football Costs, Director Emoluments, Transfer Expenditure) | [+] | Bonuses = prim sistemi burada görünür |
| Summary alt: Financial Fair Play Progress (lig + UEFA kartları) | [?] | Bizde FFP var mı? Kredi + eşit bütçe dünyasında bir harcama sınırı kuralı mantıklı olabilir → Finans açık noktası |
| Sağ panel: Budgets — Transfer Budget (orijinal, transfer gelirinin %'si, gelecek sezon garantisi) · Wage Budget (mevcut/taahhüt) · Scouting Budget · Adjust Budgets (Make Budget Adjustment: transfer↔maaş kaydırma; Make Board Request) | [+] | Board Request kapsamı → açık nokta (stad genişletme? kredi isteği burada mı?) |
| Income sekmesi: gelir kalemleri tablo + sezon karşılaştırma | [+] | |
| Expenditure sekmesi: gider kalemleri tablo | [+] | |
| Wages sekmesi: oyuncu/staff maaş listesi, mevkiye göre dağılım, kontrat bitişleri | [+] | |
| FFP sekmesi: kural durumu, 3 yıllık pencere | [?] | FFP kararına bağlı |
| Debt and Loans sekmesi: krediler (anapara, faiz, vade), borç | [+] | **Kuruluş kredisi** (faizli, üst limitli) burada yönetilir |
| Sponsors and Other sekmesi: sponsor anlaşmaları, reklam gelirleri, süre/yenileme | [+] | Reklam geliri başarıya bağlı → sponsor teklifleri sezon sonu |
| Projection sekmesi: sezon sonu tahmini bakiye, gelir/gider projeksiyonu | [+] | |

![Şema 11 — Finances](sema_finances.svg)


## Ek A — EA FC ana özet formülleri (referans; ekranda gösterilmez)

Ham niteliklerden (iç ölçek 1–99) EA'nın 6 kart özeti (ağırlıklar toplamı 1.0):

| Özet | Formül |
|---|---|
| PAC | 0.45·Acceleration + 0.55·SprintSpeed |
| SHO | 0.45·Finishing + 0.20·LongShots + 0.20·ShotPower + 0.05·Positioning + 0.05·Penalties + 0.05·Volleys |
| PAS | 0.20·Vision + 0.20·Crossing + 0.05·FreeKickAccuracy + 0.35·ShortPassing + 0.15·LongPassing + 0.05·Curve |
| DRI | 0.10·Agility + 0.05·Balance + 0.05·Reactions + 0.30·BallControl + 0.50·Dribbling |
| DEF | 0.20·Interceptions + 0.10·HeadingAccuracy + 0.30·DefAwareness + 0.30·StandingTackle + 0.10·SlidingTackle |
| PHY | 0.05·Jumping + 0.25·Stamina + 0.50·Strength + 0.20·Aggression |

OVR: mevkiye göre ağırlıklı toplam (toplam 100), örn. ST = 18 Finishing, 13 Positioning, 10 ShotPower, 10 HeadingAccuracy, 10 BallControl, 8 Reactions, 7 Dribbling, 5 SprintSpeed, 5 Strength, 5 Composure, 4 Acceleration, 3 LongShots, 2 Volleys; CB = 17 StandingTackle, 14 DefAwareness, 13 Interceptions, 10 HeadingAccuracy, 10 SlidingTackle, 10 Strength, 7 Aggression, 5 Reactions, 5 ShortPassing, 4 BallControl, 3 Jumping, 2 SprintSpeed; GK = 21 Diving, 21 Handling, 21 Positioning, 21 Reflexes, 11 Reactions, 5 Kicking. Tüm mevkiler kodda (`RatingCalculator`). EA OVR ile ham hesap farkı oyuncu başına `OvrAdjust` ile kapatılır.
