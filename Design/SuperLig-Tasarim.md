# FM2026 — Tasarım Notları (yaşayan belge)

Son güncelleme: 2026-09-11 (v23)

Proje klasörü: `D:\04 unity\SuperLig` (eski BASIC portu genişletilmez; yapı sıfırdan kurulur).

## 1. Kararlar

### Dünya
- Kurgusal **Süper Lig**, 20 takım, çift devreli lig (38 hafta) + kupa (detay belirlenecek).
- 16 gerçek Avrupa kulübü: 6 üst grup, 5 orta grup, 5 alt grup. Kulüpler önce üç güç grubuna ayrılır, sonra gruplardan seçilir.

### Gruplar ve kura (karar verildi)
- Aday ligler: İngiltere, Almanya, İspanya, Fransa, İtalya, Hollanda, Portekiz — yalnızca 1. ligler (132 kulüp).
- Takım gücü = **en iyi 11'in ortalama OVR'ı** (1 kaleci + en iyi 10 saha oyuncusu, mevki dengesine bakılmaz).
- Eşikler: ÜST ≥ 80 (26 kulüp), ORTA 75-79.9 (54), ALT < 75 (52). Ayarlanabilir.
- Kura: her gruptan gerektiği kadar rastgele; bir grupta aynı ülkeden en fazla 3 kulüp, aşılırsa o grup yeniden çekilir. Ülkeler arası eşitlik şartı yok. Seed kaydedilir (host paylaşır).
- Belge: `Data/SuperLig_Gruplar.xlsx` (Tercihler, Takimlar, Gruplar, Kura Ornek) + `SuperLig_Gruplar.csv`.
- Veri dosyaları: `EAFC26Men.csv` (ham), `FC26_Oyuncular_Duzeltilmis.csv` (gerçek ad + ülke sütunlu), `isim_duzeltme.csv`.
- 4 insan takımı, ağ üzerinden çok oyunculu.
- Diğer tüm ligler/kulüpler yalnızca transfer havuzu (maç oynamazlar).

### Veri
- Kaynak: EA FC 26 (EAFC26Men.csv) — 16.228 oyuncu, 45 lig, 642 kulüp.
- Oyuncu modeli: **29 alt nitelik gerçek veri** (gelişim/gerileme bunlar üzerinde), PAC/SHO/PAS/DRI/DEF/PHY ve OVR bunlardan hesaplanır. Kaleci için 5 GK niteliği.
- **OVR menajere gösterilmez** (FM'deki CA gibi gizli). Menajer oyuncuyu **niteliklerinden** anlar. OVR yalnızca arka planda kullanılır (grup kurası, U21 dengesi, AI kararları, piyasa değeri).
- BASIC'teki D/O/H terk edildi.
- Mevkiler FC kodlarıyla (GK, RB, LB, CB, CDM, CM, CAM, RM, LM, RW, LW, ST, CF); AM (CAM) var.
- Alternatif mevkiler kullanılır.

### İnsan takımları — kuruluş draft'ı
- Herkese eşit bütçe; isteyene üst limitli faizli kredi; muhtemelen ayrı transfer bütçesi.
- Her menajer havuzdan 25-30 kişilik istek listesi hazırlar (gizli).
- Çakışan oyuncular: açık artırma **ya da** biri vazgeçip başka oyuncu seçer (2. tur). Turlar çakışma kalmayınca biter.
- Seçilen oyuncular gerçek kulüplerinden çıkar; kulüp ligdeki 16'daysa yerine **eşdeğer** oyuncu konur (güç korunur). Lig dışı kulüpler ikame almaz.

### İnsan takımları — U21 / altyapı
- U21 oyuncuları **gerçek havuzdan** alınır (yaş ≤ 21, **OVR < 70**); seçimi menajerler değil **kod otomatik yapar** (draft yok). 4 takıma toplam ~30 genç.
- Bütçe **yok**; **dengeli toplam**: her takımın gençlerinin toplam değeri eşit(e yakın). Değer = OVR **ve potansiyel** birlikte.
- Potansiyel **kesin** var; veri setinde yok, oyun üretir (gizli değer, seed'li). Denge hesabına potansiyel de girer.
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
- **Yepyeni, modern arayüz.** Retro/DOS görünümü, terminal ekranı ve eski BASIC portunun UI'ı **kullanılmaz**.
- **FM gibi yerleşim: solda menü** (Kadro, Taktik, Transfer, Antrenman, Staff, Finans, Lig, Kupalar, Takvim, Gelen Kutusu…), sağda seçilen bölümün içeriği; üstte kulüp/tarih/Continue şeridi.
- Unity 6 ile; UI teknolojisi (UI Toolkit vs uGUI) → açık nokta.
- Eski porttan yalnızca fikir düzeyinde şey alınır: çekirdek–UI ayrımı (async köprü), Unity'den bağımsız saf C# çekirdek.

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
- [ ] Hangi nitelikler görünür: 6 ana (PAC/SHO/PAS/DRI/DEF/PHY) + 29 alt nitelik tam mı, yoksa sadece 29 alt mı (ana nitelikler de bir tür özet)? Kaleci 5 GK niteliği.
- [ ] Scout/coach raporu: yıldız puanı (FM'deki gibi 1-5 yıldız "mevcut / potansiyel") verir mi — scout kalitesine göre hatalı? Potansiyel de gizli, sadece scout tahminiyle görülür.
- [ ] Transfer listelerinde/aramada sıralama ölçütü ne olur (OVR yokken): nitelik filtreleri + scout yıldızı + piyasa değeri.
- [ ] Piyasa değeri gösterilir (OVR'ın dolaylı göstergesi) — kabul mü?

### Lig / gruplar
- [x] Ölçüt, aday ligler, kura kuralı — karar verildi (yukarıda).
- [ ] Eşikler 80/75 uygun mu? (ÜST 26 kulüp: PSG, Real, Barça, Liverpool, City, Arsenal, Bayern, Inter… Sporting ve Benfica sınırda)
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
- [ ] UI teknolojisi: **UI Toolkit** (öneri — veri tabloları, stil dosyaları, FM benzeri panel/sekme yapısı için uygun) mi uGUI mi?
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
| Next Match (rakip, tarih, sıra, stad, hava, rakip menajer, geçmiş karşılaşmalar) | [?] | |
| Team News (iki takımın sakat/cezalı/şüpheli listesi) | [?] | |
| Fixtures (son sonuçlar + gelecek maçlar, lig/kupa etiketi) | [?] | |
| League Table (+ sıra grafiği) | [?] | |
| Player Stats (gol kralı, en yüksek rating, asist, pas %, maçın adamı, sarı kart) | [?] | |
| Team Stats (gol atılan/yenilen, kart, ortalama seyirci — lig içi sıra) | [?] | |
| Targets (yönetim hedefleri) | [?] | |
| Promises (oyunculara verilen sözler) | [?] | |
| Finance & Salary (bakiye grafiği, kâr/zarar, transfer bütçesi, maaş bütçesi) | [?] | |
| Training (haftalık program, taktik stil, en kötü antrenman) | [?] | |

### SQUAD sayfası
Alt sekme şeridi: **Overview · Registration · All Players** — [+]

| Sekme / öğe | Karar | Not |
|---|---|---|
| **Overview** (ilk 11 + yedekler + kadro dışı) | [+] | FM görünümü: solda slot etiketi (GK, DR, DCR, DCL, DL, MCR, MCL, AMR, AMC, AML, STC, S1…S9, –), tıklanabilir/sürüklenebilir |
| Overview sütunları: PKD (slot) · INF (Wnt/Inj/Rst/Agn/Spt…) · NAME · POSITION · CON (kondisyon) · SHP (maç formu) · MORALE · PLAYING TIME HAPPINESS · LAST 5 GAMES (bar + ort.) · APPS · GLS · AST · AV RAT | [?] | Hangileri kalır? **OVR sütunu yok** (OVR gizli) |
| Overview üst araçlar: "Selection Info" görünüm seçici · mevki filtre butonları (GK…STC, S1…S9) · Quick Pick · Filter | [?] | |
| **Registration** (kupa/lig kadro kaydı) | [+] | UEFA listesi + lig listesi; yerli/yabancı kuralı var mı → açık nokta |
| **All Players** (tüm kadro düz liste) | [+] | Sütunlar: INF · NAME · POSITION · NAT · HEIGHT · WEIGHT · AGE · TRANSFER VALUE; "General Info" görünüm seçici + Filter |
| All Players görünüm seçenekleri (General Info / Contract / Stats / Attributes…) | [?] | FM'de görünüm değiştirilebilir; bizde sabit birkaç görünüm? **Attributes görünümü şart** (OVR yok, menajer buradan değerlendirir) |
| Satır etiketleri (INF): Wnt (istenen), Inj (sakat), Rst (dinlenme), Agn (menajer), Spt (spot), Wtg, PR, Prm, Lst, Unr, U18, Yth | [?] | Hangi etiketler bizde var? |
| Sağ altta: "Rules for … match" + lig seçici | [-] | Gerekli değil (tek lig + kupalar; kayıt kuralı Registration'da) |

![Şema 4 — Squad](sema_squad.svg)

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
| Lig sütunu: Recent Form (son 5) + League Positions sıra grafiği + tam puan tablosu (POS, INF, TEAM, P, W, D, L, GD, PTS; UEFA/küme bölgeleri renkli) | [+] | Küme düşme yoksa alt bölge rengi yok |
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
