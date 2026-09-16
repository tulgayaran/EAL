# FM2026 — Tasarım Notları (yaşayan belge)

Son güncelleme: 2026-09-15

Proje klasörü: `D:\04 unity\SuperLig` (eski BASIC portu genişletilmez; yapı sıfırdan kurulur).

## 1. Kararlar

### Dünya
- Kurgusal **Süper Lig**, 20 takım, çift devreli lig (38 hafta) + kupa (detay belirlenecek).
- **2–4 insan menajer** (oyun başında sorulur) + gerçek Avrupa kulüpleri (20 − N): 4 insanla 16 gerçek kulüp **7 üst, 6 orta, 3 alt**; insan azaldıkça boş koltuklar gerçek kulüple dolar (1. fazla → üst, 2. fazla → orta: 3 insan 8/6/3, 2 insan 8/7/3). Kulüpler önce üç güç grubuna ayrılır, sonra gruplardan seçilir.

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

#### Kaynak ve dosyalar
- Kaynak: EA FC 26 (EAFC26Men.csv) — 16.228 oyuncu, 45 lig, 644 kulüp.
- `Data/` klasöründeki üç dosya:

| Dosya | Ne | Not |
|---|---|---|
| `EAFC26Men.csv` | **Ham kaynak** (Kaggle, EA FC 26 erkek oyuncular): 16.228 satır, 59 sütun — kimlik, OVR + 6 özet, 29+5 ham nitelik, mevki/alternatif mevkiler, ayak, boy/kilo, yaş, ülke, lig, takım, play style, kart görseli url | EA'nın **lisans/sponsor adları** var: "Trendyol Süper Lig", "LALIGA EA SPORTS", "Ligue 1 McDonald's", "Bergamo Calcio" (=Atalanta), "Roma FC", "Frankfurt", "Athletic Club"… Oyun bu dosyayı **okumaz**, yalnızca kaynak olarak saklanır |
| `transfermarkt/` (klasör) | Kaggle "Football Data from Transfermarkt" (dcaribou) ham dosyaları: `players.csv` (50 bin oyuncu; `market_value_in_eur`), `player_valuations.csv` (tarihçe), `clubs.csv`… Yüzlerce MB, **depoya girmez** (.gitignore). Eşleştirme bir kez yapıldı → `TM_Value`, `TM_Name` sütunları oyun CSV'sine yazıldı | Yenilemek için `players.csv` güncellenir, eşleştirme betiği tekrar koşulur |
| `GameConfig.json` | Oyun ayarları (kolay değiştirilsin diye kod dışında): başlangıç bütçesi, slider adımı, bütçe kalemlerinin alt/üst/varsayılan yüzdeleri, transfer alt sınırı, maaş/değer katsayıları, U21 eşikleri, draft (liste boyu, bantlar, karışım, ön seçim sayısı, istek sınırları) | Data/ ve StreamingAssets/ kopyaları aynı tutulur; dosya yoksa oyun varsayılanlarla yazar; sonradan eklenen bir alan dosyada yoksa varsayılanla dosyaya eklenir (0 kalmaz) |
| `isim_duzeltme.csv` | **Ad düzeltme tablosu**: `Tur` (Lig/Takim) · `EA_Ad` · `Gercek_Ad` · `Ulke` — 45 lig + 112 kulüp satırı | Elle hazırlandı; ham dosyadan düzeltilmiş dosya bununla üretildi |
| `FC26_Oyuncular_Duzeltilmis.csv` | **Oyunun okuduğu dosya.** Ham dosyanın aynı 16.228 satırı ve aynı sütunları (oyuncu adı, ülke, nitelikler, ID **değişmedi**) + düzeltmeler ve türetilmiş sütunlar (toplam **137 sütun**; EA'nın `url` ve `card` sütunları silindi — gereksiz) | Unity kopyası `Unity/SuperLig/Assets/StreamingAssets/` altında; iki kopya hep aynı tutulur |

Düzeltilmiş dosyanın ham dosyadan farkları:

- `Team` ve `League` **gerçek adlarla** değiştirildi (isim_duzeltme.csv ile): 112 kulüp (Bergamo Calcio → Atalanta, AS Roma → Roma, Frankfurt → Eintracht Frankfurt, Athletic Club → Athletic Bilbao, Brighton → Brighton & Hove Albion…), 36 lig (Trendyol Süper Lig → Süper Lig, LALIGA EA SPORTS → La Liga, Serie A Enilive → Serie A, Ö. Bundesliga → Bundesliga…). EA'nın orijinal adları `EA_Team`, `EA_League` sütunlarında saklandı.
- `Country` eklendi: ligin ülkesi, İngilizce ("England", "Germany"; "South America" = Libertadores/Sudamericana kulüpleri).
- `LeagueKey` eklendi: `"Country - League"` biçiminde **tekil lig anahtarı** ("England - Premier League"). Gerekti çünkü aynı lig adı birden çok ülkede var ("Super League": Switzerland, China PR, Greece; "Bundesliga": Germany, Austria). Oyun ligleri ve kulüp id'lerini bu anahtarla kurar; aday ligler (`WorldSettings.CandidateLeagues`) bu anahtarlarla yazılır.
- Türetilmiş sütunlar (oyun üretti, `SuperLig.Console csv-turet`): `Potansiyel`, `CA_Yildiz`, `PA_Yildiz`, `Tackling` (1–99), üretilen 6 kaleci niteliği (1–99, yalnızca kalecilerde dolu: `Aerial Reach`, `Communication`, `Eccentricity`, `One on Ones`, `Punching`, `Throwing`), FM'in 13 gizli niteliği (1–99: `Consistency`, `Important Matches`, `Injury Proneness`, `Versatility`, `Dirtiness`, `Adaptability`, `Ambition`, `Controversy`, `Loyalty`, `Pressure`, `Professionalism`, `Sportsmanship`, `Temperament`), 9 yer tutucu Mental niteliği (1–99, şimdilik 1: `Anticipation`, `Bravery`, `Concentration`, `Decisions`, `Determination`, `Flair`, `Leadership`, `Teamwork`, `Work Rate`), 42 adet `<nitelik>_20`, Transfermarkt eşleşmesi `TM_Value` (€) ve `TM_Name`. Alınmayan EA niteliklerinin (Shot Power, Volleys, Curve, Reactions, Interceptions, GK Diving) kaynak sütunları dosyada durur, oyun okumaz; `_20` sütunları yok.

#### Oyuncu modeli
- **32 saha niteliği + 10 kaleci niteliği = 42 ham nitelik**: 27'si EA verisinden, 6 kaleci niteliği FM'den alınıp EA verisinden **üretildi** (aşağıda), 9 Mental niteliği FM'den **yer tutucu** olarak (aşağıda). Nitelik seti **FM'in setine göre** kurulur: **EA'da olup FM'de olmayanlar alınmadı** — Shot Power, Volleys, Curve, Reactions, Interceptions, GK Diving (CSV'de kaynak sütun olarak dururlar, oyun okumaz). Gelişim/gerileme bunlar üzerinde işler; OVR bunlardan hesaplanır.
- EA'nın 34 niteliğinden farklar: **Heading Accuracy → Heading**, **Def Awareness → Marking** (Technical bloğunda), **Standing + Sliding Tackle → tek Tackling** (ikisinin ortalaması, yarımlar yukarı). Short ve Long Passing ayrı kalır (kalecide ekranda tek **Passing** satırı: ikisinin ortalaması). Long Throws alınmaz (nitelik yok).
- **Kaleci ekleri (FM'den):** Aerial Reach, Communication, Eccentricity, One on Ones, Punching, Throwing — EA'da yok, EA verisinden formülle üretilip CSV'ye yazıldı (bkz. *Üretilen kaleci nitelikleri*). **Rushing Out alınmadı**; Command of Area ≈ GK Positioning (ayrı nitelik yok). Yalnızca kalecilerde değer var (saha oyuncusunda 0). Şimdilik **OVR'a girmezler** (kaleci OVR'ı EA'nın 4 GK niteliği: Handling, Kicking, Positioning, Reflexes); maç motorunda nerede kullanılacakları belirlenecek.
- **FM'in 13 gizli niteliği eklendi** (ekranda hiç görünmez; EA verisi + seed'li kişilik gürültüsünden üretilir, CSV'de durur — bkz. *Gizli nitelikler*): Consistency, Important Matches, Injury Proneness, Versatility, Dirtiness; kişilik: Adaptability, Ambition, Controversy, Loyalty, Pressure, Professionalism, Sportsmanship, Temperament.
- **Mental bloğu FM'inkiyle tamamlandı — yer tutucu:** FM'in Mental bloğunda olup EA'da olmayan **Anticipation, Bravery, Concentration, Decisions, Determination, Flair, Leadership, Teamwork, Work Rate** nitelik olarak eklendi; üretim yöntemi belirlenene kadar **herkeste 1** (ekranda kırmızı 1). CSV'de sütunları var (1); yöntem belirlenince `csv-turet` gerçek değerleri yazar, oyun CSV'den okur. OVR'a girmezler. Aday üretim ipuçları: Anticipation ← CSV'deki EA Interceptions/Reactions (oyunun okumadığı kaynak sütunlar), Concentration ← Reactions + yaş, Work Rate ← Stamina + "Relentless" play style, Bravery ← Aggression + Strength, Flair ← Skill Moves ★ + "Trickster"/"Flair" play style'ları, Decisions ← Composure/Vision + yaş, Leadership ← yaş/deneyim + OVR, Determination ve Teamwork ← seed'li kişilik (gizli Ambition/Professionalism ile ilişkili). Aday yöntem: potansiyel gibi bir kez üretilip CSV'ye yazılır; Decisions için Composure/Vision/Reactions + yaş, Leadership için yaş/deneyim, Determination ve Teamwork için seed'li kişilik üretimi; play style'lar (Relentless, Anticipate…) ipucu olarak kullanılabilir.
- Mevkiler FC kodlarıyla (GK, RB, LB, CB, CDM, CM, CAM, RM, LM, RW, LW, ST, CF); AM (CAM) var. Alternatif mevkiler kullanılır.
- BASIC'teki D/O/H terk edildi.
- OVR oyun içinde **hesaplanır** (mevkiye göre ağırlıklı toplam). EA'nın OVR'ı ile ham hesap arasındaki fark (ort. 1.1) oyuncu başına **kişisel düzeltme (OvrAdjust)** olarak sabitlenir: başlangıçta OVR = EA OVR, sonra nitelikler değiştikçe OVR onlarla birlikte hareket eder.

Ham niteliklerin tam listesi (ekran adı; kod = dar sütun başlığı; blok = oyuncu sayfasındaki sütun; kaleciye Technical yerine Goalkeeping bloğu gösterilir, orada Short/Long Passing yerine tek **Passing** satırı vardır):

| # | Nitelik (ekranda) | Kod | EA kart kategorisi | Oyuncu sayfası bloğu | Kaynak EA sütunu (1–99) · CSV 1–20 sütunu |
|---|---|---|---|---|---|
| 1 | Acceleration | `Acc` | Pace | Physical | `Acceleration` · `Acceleration_20` |
| 2 | Sprint Speed | `Spr` | Pace | Physical | `Sprint Speed` · `Sprint Speed_20` |
| 3 | Positioning | `Pos` | Shooting | Mental | `Positioning` · `Positioning_20` |
| 4 | Finishing | `Fin` | Shooting | Technical | `Finishing` · `Finishing_20` |
| 5 | Long Shots | `LSh` | Shooting | Technical | `Long Shots` · `Long Shots_20` |
| 6 | Penalties | `Pen` | Shooting | Technical | `Penalties` · `Penalties_20` |
| 7 | Vision | `Vis` | Passing | Mental | `Vision` · `Vision_20` |
| 8 | Crossing | `Cro` | Passing | Technical | `Crossing` · `Crossing_20` |
| 9 | Free Kick Accuracy | `FK` | Passing | Technical | `Free Kick Accuracy` · `Free Kick Accuracy_20` |
| 10 | Short Passing | `SPa` | Passing | Technical (kalecide Passing içinde) | `Short Passing` · `Short Passing_20` |
| 11 | Long Passing | `LPa` | Passing | Technical (kalecide Passing içinde) | `Long Passing` · `Long Passing_20` |
| 12 | Dribbling | `Dri` | Dribbling | Technical | `Dribbling` · `Dribbling_20` |
| 13 | Agility | `Agi` | Dribbling | Physical | `Agility` · `Agility_20` |
| 14 | Balance | `Bal` | Dribbling | Physical | `Balance` · `Balance_20` |
| 15 | Ball Control | `BCt` | Dribbling | Technical | `Ball Control` · `Ball Control_20` |
| 16 | Composure | `Com` | Dribbling | Mental | `Composure` · `Composure_20` |
| 17 | Heading | `Hea` | Defending | Technical | `Heading Accuracy` · `Heading_20` |
| 18 | Marking | `Mar` | Defending | Technical | `Def Awareness` · `Marking_20` |
| 19 | Tackling | `Tck` | Defending | Technical | `Standing Tackle` + `Sliding Tackle` (ortalama) · `Tackling_20` |
| 20 | Jumping | `Jum` | Physical | Physical | `Jumping` · `Jumping_20` |
| 21 | Stamina | `Sta` | Physical | Physical | `Stamina` · `Stamina_20` |
| 22 | Strength | `Str` | Physical | Physical | `Strength` · `Strength_20` |
| 23 | Aggression | `Agg` | Physical | Mental | `Aggression` · `Aggression_20` |
| 24 | Anticipation | `Ant` | — (FM; yer tutucu, şimdilik 1) | Mental | `Anticipation` (1) · `Anticipation_20` |
| 25 | Bravery | `Bra` | — (FM; yer tutucu, şimdilik 1) | Mental | `Bravery` (1) · `Bravery_20` |
| 26 | Concentration | `Cnt` | — (FM; yer tutucu, şimdilik 1) | Mental | `Concentration` (1) · `Concentration_20` |
| 27 | Decisions | `Dec` | — (FM; yer tutucu, şimdilik 1) | Mental | `Decisions` (1) · `Decisions_20` |
| 28 | Determination | `Det` | — (FM; yer tutucu, şimdilik 1) | Mental | `Determination` (1) · `Determination_20` |
| 29 | Flair | `Fla` | — (FM; yer tutucu, şimdilik 1) | Mental | `Flair` (1) · `Flair_20` |
| 30 | Leadership | `Ldr` | — (FM; yer tutucu, şimdilik 1) | Mental | `Leadership` (1) · `Leadership_20` |
| 31 | Teamwork | `Tea` | — (FM; yer tutucu, şimdilik 1) | Mental | `Teamwork` (1) · `Teamwork_20` |
| 32 | Work Rate | `Wor` | — (FM; yer tutucu, şimdilik 1) | Mental | `Work Rate` (1) · `Work Rate_20` |
| 33 | GK Handling | `Han` | Goalkeeping | Goalkeeping | `GK Handling` · `GK Handling_20` |
| 34 | GK Kicking | `Kic` | Goalkeeping | Goalkeeping | `GK Kicking` · `GK Kicking_20` |
| 35 | GK Positioning | `GPo` | Goalkeeping | Goalkeeping | `GK Positioning` · `GK Positioning_20` |
| 36 | GK Reflexes | `Ref` | Goalkeeping | Goalkeeping | `GK Reflexes` · `GK Reflexes_20` |
| 37 | Aerial Reach | `Aer` | — (FM; üretilir) | Goalkeeping | `Aerial Reach` · `Aerial Reach_20` |
| 38 | Communication | `Cmn` | — (FM; üretilir) | Goalkeeping | `Communication` · `Communication_20` |
| 39 | Eccentricity | `Ecc` | — (FM; üretilir, eğilim) | Goalkeeping | `Eccentricity` · `Eccentricity_20` |
| 40 | One on Ones | `1v1` | — (FM; üretilir) | Goalkeeping | `One on Ones` · `One on Ones_20` |
| 41 | Punching | `Pun` | — (FM; üretilir, eğilim) | Goalkeeping | `Punching` · `Punching_20` |
| 42 | Throwing | `Thr` | — (FM; üretilir) | Goalkeeping | `Throwing` · `Throwing_20` |

#### Üretilen kaleci nitelikleri (FM'den)
- Potansiyel gibi **bir kez üretilip CSV'ye yazıldı** (`csv-turet`, sabit seed 2026; mevcut değerler korunur). Oyun başında CSV'den okunur; sütun yoksa aynı formülle üretilir (günlükte "Kaleci nitelikleri" bölümü kaynağı ve en iyi 6 kalecinin tablosunu yazar).
- Ölçek EA GK nitelikleriyle aynı (ortalama kaleci ≈ 63, en iyiler 85–95). Formüller **ilk taslak, ayarlanacak**; sabitler veriden (1.816 kaleci: Composure ort. 39, Long Passing 29, Jumping 56, Strength 60, boy 189 cm). Ara puanlar: `cScore = 40 + 0.6·Composure` · `pScore = 40 + 0.9·Long Passing` · `hScore = 65 + 1.8·(boy − 189)` (30…95) · `ageScore = 35 + 3.5·(yaş − 18)` (35…90). Gürültü ±n oyuncu id'sine bağlı deterministik; sonuç 1–99'a kırpılır. Play style bonusları EA'nın kaleci etiketlerinden ("+" sürümü daha büyük).

| Nitelik | Formül (1–99) | Play style bonusu | Gürültü | Sonuç (kalecilerde ort. / en yüksek) |
|---|---|---|---|---|
| Aerial Reach | .50·GK Positioning + .20·GK Handling + .15·Jumping + .15·hScore | Cross Claimer ya da Far Reach +5 (+8) | ±4 | 63 / 96 (Courtois) |
| One on Ones | .45·GK Reflexes + .35·GK Positioning + .20·cScore | Rush Out +4 (+6) | ±4 | 65 / 95 |
| Throwing | .40·GK Kicking + .25·Strength + .35·pScore | Far Throw +6 (+9) | ±4 | 64 / 96 (Maignan) |
| Communication | .45·GK Positioning + .10·GK Handling + .20·cScore + .25·ageScore | — | ±8 | 64 / 91 (ter Stegen) |
| Punching (eğilim: yüksek = yumruklamayı tercih eder) | 50 − .5·(GK Handling − 63) | Deflector +18 (+22) | ±12 | 51 / 79 |
| Eccentricity (eğilim: kaleden çıkma, riskli oyun) | 40 − .3·(cScore − 63) | Footwork +8, Rush Out +10 (+14) | ±15 | 42 / 74 |

- Punching ve Eccentricity FM'de de **eğilim**dir (yüksek = daha çok yapar), kalite değil; yüksek değer iyi anlamına gelmez — ekranda yine aynı renk sınıflarıyla gösterilir (FM de öyle).
- Highlight: kaleci mevkisi seçiliyken bu altı nitelik çerçevelenmez (OVR ağırlığı 0); ağırlıkları belirlenince eklenir.

#### Gizli nitelikler (FM'den, üretilir)
- FM'in gizli nitelikleri: **Consistency, Important Matches, Injury Proneness, Versatility, Dirtiness** ve kişilik grubu **Adaptability, Ambition, Controversy, Loyalty, Pressure, Professionalism, Sportsmanship, Temperament** (13). Ekranda hiç görünmezler; menajer bunları oyuncunun davranışından ve ileride staff raporlarından sezer. FM'deki görünür kişilik tanımı (Model Professional, Ambitious, Balanced…) ileride bunlardan türetilecek.
- Potansiyel gibi **bir kez üretilip CSV'ye yazıldı** (`csv-turet`, sabit seed 2026; 1–99 sütun adı = FM adı, `_20` sütunu yok; mevcut değerler korunur). Sütun yoksa oyun aynı formülle üretir (günlükte "Gizli nitelikler" bölümü: kaynak, ortalamalar, en iyi 6 oyuncunun tablosu).
- İç ölçek 1–99 (karşılığı 1–20). Gürültü **üçgen dağılımlı** (iki zarın ortalaması: çoğu oyuncu ortada, uçlar seyrek), oyuncu id'sine bağlı deterministik. `comp` = Composure (kalecide 40 + 0.6·Composure). Formüller **ilk taslak, ayarlanacak**:

| Gizli nitelik | Formül (1–99) | Gürültü | Ortalama / en yüksek (1–20) | Not |
|---|---|---|---|---|
| Consistency | 45 + .3·(comp − 60) + 1.2·min(10, yaş − 22) | ±15 | 10.5 / 16 | Deneyimle artar |
| Important Matches | 45 + .3·(comp − 60) + .3·(OVR − 65) | ±15 | 9.5 / 15 | Büyük maç oyuncuları üst kulüplerde |
| Injury Proneness | 40 + 2.5·max(0, yaş − 28) | ±18 | 9.0 / 19 | Yüksek = sakatlanmaya yatkın |
| Versatility | alternatif mevki sayısı: 0→30, 1→50, 2→68, 3+→84 | ±8 | 10.4 / 19 | EA'nın Alternative positions verisinden |
| Dirtiness | 30 + .5·(Aggression − 60) | ±15 | 6.1 / 12 | |
| Adaptability | 50 (+12 yabancı: uyruk ≠ ligin ülkesi) | ±18 | 11.4 / 16 | |
| Ambition | 50 + 1.5·(Potansiyel − OVR) | ±18 | 11.3 / 20 | Genç ve yüksek potansiyelli → hırslı |
| Controversy | 28 + .3·(Aggression − 60) | ±18 | 5.8 / 11 | |
| Loyalty | 52 | ±20 | 10.8 / 15 | Veride ipucu yok |
| Pressure | 45 + .5·(comp − 60) | ±15 | 9.6 / 15 | |
| Professionalism | 50 + .3·(OVR − 65) + 1.0·min(10, yaş − 24) | ±18 | 11.0 / 17 | |
| Sportsmanship | 58 − .4·(Aggression − 60) | ±18 | 12.4 / 19 | |
| Temperament | 55 − .4·(Aggression − 60) | ±18 | 11.6 / 18 | Yüksek = soğukkanlı |

- **Planlanan kullanım** (her biri ilgili sistem yazılırken bağlanır): maç motoru — Consistency (maç maç performans dalgalanması), Important Matches (derbi/kupa/insan–insan maçı), Pressure (skor gerideyken/büyük maçta); sakatlık — Injury Proneness; faul/kart — Dirtiness, Temperament, Sportsmanship; mevki antrenmanı ve mevki dışı oynama — Versatility; transfer/sözleşme — Loyalty (ayrılma isteği), Ambition (büyük kulüp/başarı isteği), Adaptability (yabancı oyuncunun uyumu); gelişim ve antrenman — Professionalism, Ambition; basın toplantısı/moral — Controversy, Pressure, Temperament.

#### Ekranda ne görünür
- **OVR menajere gösterilmez** (FM'deki CA gibi gizli). Menajer oyuncuyu **niteliklerinden** anlar. OVR yalnızca arka planda kullanılır (grup kurası, U21 dengesi, AI kararları, piyasa değeri).
- EA'nın 6 ana özeti (PAC/SHO/PAS/DRI/DEF/PHY) de **gösterilmez**; formülleri Ek A'da referans olarak duruyor. Maç motoru için gerekirse kendi özet niteliklerimizi tanımlarız.
- **Yalnızca ham nitelikler görünür** (FM gibi), oyuncu sayfasında; adları EA'nın İngilizce adları. Kadro ekranında nitelik sütunu/görünümü yok (3 harfli kodlar — Acc, Spr… — sütun başlığı gereken yerler için duruyor).

#### Nitelik ölçeği 1–20
- Ekranda FM gibi **1–20**: en düşük 1, en yüksek 20.
- İçeride EA'nın 1–99 değeri tutulur (OVR, gelişim ve grup hesapları bu hassasiyetle; FM de içeride ince ölçek tutup 1–20 gösterir).
- Çevirim `tavan(değer/5)` — her 5 puan bir basamak: 96–99→20 · 91–95→19 · 86–90→18 · 81–85→17 · 76–80→16 · 71–75→15 · … · 6–10→2 · 1–5→1.
- Renk, üç sabit sınıf (geçiş yok): **16–20 parlak yeşil** (#6EDE6E), **10–15 sarı** (#EFF33B), **1–9 kırmızı** (#DC4533); sayı ve değer çubuğu aynı renkte (çubuk saydam).
- CSV'de her niteliğimiz için `<ad>_20` sütunu (42 adet; Tackling için ayrıca 1–99 `Tackling` sütunu; üretilen kaleci nitelikleri saha oyuncusunda boş) bilgi amaçlı durur; oyun 1–99 sütunlarından çevirir.

#### Yetenek yıldızları (CA / PA)
- OVR gizli kalır ama FM'deki gibi **½–5 yıldız** gösterilir: CA (mevcut) ve PA (potansiyel). Ölçek **mutlak** (kulübe/lige göre değil).
- Eşik tablosu, her eşik yarım yıldız ekler: `<63: ½ · 63: 1 · 68: 1½ · 72: 2 · 75: 2½ · 78: 3 · 81: 3½ · 84: 4 · 87: 4½ · 90+: 5`. Eşikler `StarRating.Thresholds`; değişince `csv-turet` ile CSV yenilenir.
- Dağılım (7 aday lig, 3.388 oyuncu): 5★ = 7 oyuncu (OVR ≥ 90: Salah, Mbappé…), 4½★ = 41, 4★ = 77, 3½★ = 195; potansiyelde 5★ = 33. Süper Lig'in 16 kulübünde (~410 oyuncu): CA 5★ 0, 4½★ 5, 4★ 14; PA 5★ 2, 4½★ 12.
- Günlükteki "Yıldız dağılımı" tabloları (aday ligler + 16 kulüp) kalibrasyonu göstermeye devam eder. PA aynı eşiklerle potansiyel OVR'dan; PA ≥ CA.

#### PA belirsizliği
- Gerçek PA yıldızı **gösterilmez**; menajer bir **alt–üst aralığı** görür: alt sınıra kadar mavi, alt–üst arası **beyaz** (bilinmeyen kısım), gerisi boş.
- Aralık genişliği oyuncu başına rastgele (oyun seed'ine bağlı): ≤26 yaş ½–2★, 27–29 yaş 0–1★, 30+ kesin. Gerçek değer aralığın içinde rastgele bir yerde; alt ≥ CA. Tavana (5★) çarpan aralık aşağı kaydırılır (genişlik korunur). **Tam 5★ hiç gösterilmez:** gerçek PA 5 olsa bile en fazla 4½ mavi + ½ beyaz (CA'sı zaten 5 olan oyuncu hariç). Örnek: gerçek 4½★ → "★★★½ – ★★★★★", gerçek 5★ → "★★★★ – ★★★★★".
- İleride scout/antrenör bilgisi (kendi kadrosunda antrenör raporu, rakipte scout raporu) aralığı daraltır.
- CSV'deki `PA_Yildiz` gerçek değerdir (veri dosyası; oyun içinde görünmez).

#### Potansiyel
- Veride yoktu; **bir kez üretilip CSV'ye yazıldı**: `Potansiyel` (potansiyel OVR), `CA_Yildiz`, `PA_Yildiz`. Oyun başında `Potansiyel` sütunu okunur — herkes aynı potansiyelleri görür, seed'e bağlı değil. Yıldız sütunları bilgi/kontrol amaçlı (formülden türetilir).
- Elle düzeltmek istersek `Potansiyel` sütunu düzenlenir; sütun boşsa/yoksa oyun aynı formülle üretir (yedek yol).
- Formül (ilk taslak, ayarlanacak): oyuncu id'sine bağlı deterministik rastgele; potansiyel = OVR + yaşa göre büyüme (17: +12…20 · 18: +10…18 · 19: +8…16 · 20: +6…13 · 21: +5…11 · 22: +4…9 · 23: +3…7 · 24: +2…5 · 25: +1…3 · 26: +0…2 · 27+: 0), üst sınır 94. Gelişim motoru bu potansiyele doğru ilerletir.
- Araç: `SuperLig.Console csv-turet [kaynak.csv] [hedef.csv]` — türetilmiş tüm sütunları yazar (Potansiyel, CA/PA yıldızı, Tackling, 6 üretilen kaleci niteliği, 13 gizli nitelik, 9 yer tutucu Mental niteliği, 42 adet `_20`; alınmayan EA niteliklerinin eski `_20` sütunlarını siler; sabit seed 2026; mevcut potansiyel ve kaleci değerlerini korur, boşları doldurur). Günlükte "Potansiyel" bölümü kaynağı (CSV / üretim) ve örnek tabloyu yazar.

#### Piyasa değeri (bonservis)
- Para birimi €. Oyun başında hesaplanır, CSV'ye yazılmaz (katsayılar `GameConfig.json`'da; değişince yeniden yüklemek yeter). Ekranda: Squad'da **VALUE** sütunu, All Players'ta Transfer Value, oyuncu sayfasında sözleşme kartı.
- **Gerçek veri önce:** oyun CSV'sindeki `TM_Value` (Transfermarkt, Haziran 2026) olan oyuncu o değeri alır (× `ValueScale`). Eşleştirme: ad + doğum yılı (EA yaşı ± 1) + kulüp; 16.228 oyuncunun **10.186**'sı eşleşti — 7 aday ligde 3.293 / 3.388 (%97). Eşleşmeyenler (Çin, Suudi, MLS, Arjantin… Transfermarkt setinde olmayan ligler) formülle.
- **Formül** (Transfermarkt'a en küçük kareler ile kalibre; tipik hata ×1,65): `Değer = €2,3M × 1,24^(OVR − 70) × yaş × mevki × (1 ± %10 gürültü) × ValueScale`. Yaş çarpanı (25 = 1,00): 17–18 ×4,0 · 19 ×2,85 · 20 ×2,45 · 21 ×1,95 · 22 ×1,55 · 23 ×1,35 · 24 ×1,20 · 26 ×0,89 · 27 ×0,78 · 28 ×0,66 · 29 ×0,56 · 30 ×0,44 · 31 ×0,34 · 32 ×0,27 · 33 ×0,21 · 34 ×0,14 · 35 ×0,11 · 36 ×0,08 · 37+ ×0,06 (gençlerdeki potansiyel primi bu tabloda). Mevki çarpanı: GK 1,00 · CB 1,37 · bek 1,27 · DM/CM 1,33 · AM 1,28 · RM/LM 1,22 · kanat 1,33 · ST 1,47. Yuvarlama <€1M €50K · <€10M €100K · üstü €0,5M. Gürültü oyuncu id'sine bağlı deterministik.
- Ölçek: 25 yaş orta saha için OVR 60 €0,3M · 65 €0,8M · 70 €2,3M · 75 €6,7M · 80 €20M · 85 €58M · 88 €110M · 90 €170M. Havuz: 9.629 oyuncu ≤ €1M, 13 oyuncu > €100M (Haaland, Yamal €200M; Mbappé €180M).
- **Bütçeye etkisi (açık nokta):** €900M'nin %40'ı (€360M) ile 25 kişilik kadro ortalama OVR ~78–79 olur (OVR 78 kadro ≈ €300M, OVR 80 ≈ €480M) — kuradaki kulüplerin Best11'i 78–84. Zorluk `ValueScale` ile (0,5 → her şey yarı fiyat) ya da başlangıç bütçesiyle ayarlanır; oynayınca karar.
- Sezon içinde değer formülle güncellenir (OVR/yaş değiştikçe; TM değerli oyuncular da zamanla formüle kayar) — gelişim motoruyla birlikte.
- Maaş ayrı model (OVR bazlı, listelerde **yıllık**; bkz. Kararlar › oyun başı bütçe dağılımı). Maaşlar transfer bütçesiyle **aynı kasadan** ödenir.

#### Oyun günlüğü
- `SuperLig.log` (proje kökü / exe yanı), her çalıştırmada sıfırlanır.
- Bölümler: ayarlar, veri özeti, kaleci nitelikleri, potansiyel, gizli nitelikler, piyasa değeri, yıldız dağılımı, güç grupları (tam tablo), kura (torba + her deneme), insan koltukları, fikstür (38 hafta + insan–insan maçları), takvim, oyun akışı (her komut, gün ilerlemesi).
- Sonraki her hesap (maç, transfer, moral, finans) kendi bölümüyle buraya yazılır.

### İnsan takımları — oyun başı bütçe dağılımı
Oyunun **en başında** (draft'tan önce) her menajer, herkese eşit verilen **toplam başlangıç bütçesini** (test döneminde **€900M**; para birimi €) beş slider ile dağıtır: en üstte **Transfer budget** (tek kasa: bonservisler **ve** oyuncu maaşları sezon boyunca buradan ödenir), altında dört kalem; her slider birbirinden bağımsız, kendi alt–üst sınırında ve **kalan para elverdiği kadar** oynar (para bitince durur, diğerleri yerinden oynamaz); dağıtılmayan kalan onayda transfer bütçesine eklenir. Nakit rezervi ve ayrı maaş fonu yok (denendi, vazgeçildi: iki zarf arası aktarım hesabı oyunu gereksiz karmaşıklaştırıyordu). Toplam, slider adımı ve kalem yüzdeleri **`GameConfig.json`** dosyasında (Data/ ve Unity StreamingAssets/; yoksa varsayılanlarla yazılır). Karar sezonluk; sonraki sezon başında yeniden dağıtılır. Menajerler sırayla karar verir (test: aynı ekranda; ağda aynı anda, onaya kadar gizli).

| Kalem | Ne alır | Alt–üst sınır (ilk taslak, toplamın %'si; vars.) | Etkisi |
|---|---|---|---|
| **Tesisler** | Antrenman tesisi seviyesi (1–5) | %5 – %25 (10) | Gelişim hızı çarpanı, sakatlık riski (−), kondisyon toparlama; her sezon bakım gideri |
| **Scouting** | Scout seviyesi 1–5 (tüm oyun) | %2 – %15 (5) | Draft listesinin kalitesi (B/C/D karışımı), tanınmayan oyuncuda CA/PA/nitelik aralıklarının genişliği, ileride scout raporu hızı |
| **Coaching** | Coach kalitesi | %2 – %15 (5) | Antrenman verimi |
| **U21 (altyapı)** | Gençlerin toplam **değeri** | **%10** – %20 (10) | Menajer U21 listesinden (yaş ≤ 21, OVR < 70) bu bütçe içinde kendisi seçer; değer = OVR + potansiyel |
| **Transfer budget** (en üstte) | Bonservis + maaşlar (tek kasa) | ≥ %10 (vars. 70) | Draft'ta istek listesi ve açık artırma; sezon içi transferler; kadronun maaşları her ay buradan ödenir |

**Stad genişleme** bu sezon yok (anlamlı bulunmadı); sonraki sezonlarda bütçe kalemi olarak eklenebilir. **Assistant manager** bütçede değil — ayrıca seçilecek. Slider davranışı: adım €0,5M; her slider kendi sınırında durur; dört kalemin toplamı transfer bütçesini alt sınırının altına düşüremez (slider durur); altta **yığılmış renkli çubuk** (dört kalem kendi renginde, dağıtılmayan gri, transfer yeşil en sonda) ve **TRANSFER BUDGET: €X (+ dağıtılmayan)** canlı; sınır ihlalinde hata mesajı, onay kapalı. "Onayla" sonrası sıra: staff atanır → draft → U21 seçimi.

**Tek kasa (sezon içi hesap):** Tesis/scout/coach/U21 sezon başında kasadan çıkar (yatırım); kalan **transfer bütçesi = kasa**. Bonservis ödendi → kasa −X. Maaşlar her ay → kasa −(kadronun yıllık maaş toplamı/12). Gelirler (bilet, kombine, forma, sponsor — sonra) kasaya girer. **Her imzada tek şart:** bonservis + oyuncunun sezon sonuna kadarki maaşı (yıllık × kalan ay/12) ≤ kasa − mevcut kadronun sezon sonuna kadarki maaş taahhüdü. Böylece kasa hiçbir zaman maaşları ödeyemeyecek duruma düşmez; ayrı fon, zarf ve aktarım yok. Sezon sonu artan para yeni sezon bütçesine katılır.

**Maaş modeli (ilk taslak, `GameConfig`):** yıllık brüt = €500K × 1,22^(OVR − 70) ± %8 (deterministik), alt sınır €100K; OVR bazlı (yaşlının değeri düşer, maaşı düşmez). 60 → €0,07M · 65 → €0,18M · 70 → €0,5M · 75 → €1,35M · 80 → €3,65M · 85 → €9,9M · 88 → €18M · 90 → €27M/yıl (Haaland/Salah gerçekte ~€21–23M — tutuyor). Sözleşme yıllık yazılır, ödeme aylık; ekranda da **yıllık** ("€3.65M p/a") — draft ve arama listelerinde **WAGE P/A** sütunu, oyuncu sayfasında yıllık + parantez içinde haftalık. İstek panelinde "Fees €X + wages €Y p/a = €Z · of transfer budget €T · left €L". Home'daki Finance widget'ı WAGE BILL (kadro yıllık toplamı) gösterir.

Açık noktalar bu bölüm için: toplam başlangıç bütçesinin kalıcı değeri (şimdilik €900M) ve kredi; kalem sınırlarının kesin yüzdeleri; tesis/scout/coach seviye eşikleri (€ → seviye); U21 değer formülü; sözleşme süresi/imza parası/primler (maaş modeli şimdilik tek rakam); sonraki sezonlarda stad genişleme ve yeniden dağıtım.

### İnsan takımları — kuruluş draft'ı
- Herkese eşit toplam bütçe; draft'ta bonservisler **ve** ilk yılın maaşları **transfer bütçesinden** (dağıtılmayan kalan, tek kasa) karşılanır. İsteyene üst limitli faizli kredi (sonra).
- **Draft iki adımdır.** **1) Ön seçim (own picks):** scout listesi gelmeden önce her menajer tüm havuzda **arama** yapıp en çok **`DraftPrePicks` = 10** oyuncuyu listesine alır (daha az ya da hiç de olabilir); bu adımda kısıt yok. **SUBMIT PICKS** deyince scout listesi üretilir. **2) Scout listesi:** aşağıdaki gibi; ön seçimler listeden **çıkarılır**, yerlerine **aynı banttan** başka oyuncu gelir (A bandı zaten herkese tam verildiğinden A'daki ön seçimin yeri B/C/D karışımına eklenir). Ön seçimler istek listesinde kalır; menajer listeyi **yalnızca scout listesinden** ekleyerek tamamlar. Ön seçimle alınan oyuncunun verisi **tam mı kısmi mi — KARAR AÇIK**; şimdilik kısmi (scout listesi dışı gibi), `DraftPrePickFullInfo = false` ile değiştirilebilir.
- **Sunulan liste:** her menajere scout'ları **`DraftListSize` = 250** oyuncu sunar (`GameConfig.json`). Bantlar (OVR): **A ≥ 86 · B 75–85 · C 70–74 · D 60–69**. **Bant A herkese tam verilir** (65 oyuncu — en iyiler herkesin listesinde, haksızlık olmasın); kalan 185 yer B/C/D bantlarına **scout bütçesine göre** paylaştırılır — üç çapa arasında doğrusal ara değer (kademe yok, slider sürekli): scout %2 → B/C/D **25/35/40**, %5 (standart) → **34/33/33**, %15 → **55/30/15**; %3,5 ayıran ikisinin ortasını alır. Her bantta mevki dengesi (GK %10 · D %35 · M %35 · F %20), seed'li rastgele (koltuğa göre farklı). U21 listesindekiler (≤ 21 yaş, OVR < 70) draft listesine girmez; lig kulüplerinin oyuncuları girer (ikame kuralı).
- **İstek listesi:** ön seçimler + scout listesinden eklenenler, toplam **en az 25 en çok 30** oyuncu (ön seçimler dahil). 2. adımda liste dışından ekleme yok (eski "5 wildcard" hakkı ön seçime dönüştü). En az **2 kaleci**. **Bütçe engel değil:** istek listesinin toplam değeri + toplam yıllık maaşı transfer bütçesini aşabilir (kaç oyuncuyla anlaşılacağı belli değil — çekişmeliler açık artırmada kaybedilebilir); ekranda kırmızı **OVER BUDGET by €X** uyarısı görünür. Bütçe kontrolü **çözümde** yapılır: sırayla imzalanır, para yetmeyince kalan hedefler düşer (fiyat = piyasa değeri, maaş = maaş modeli; ilk sezonun maaşı peşinen ayrılmış sayılır). Gönderilince değiştirilemez; Continue listesi gönderilmemiş menajere kapalıdır.
- **Oyuncu bilgisi (scouting):** scout'ların sunduğu listedekiler ve kendi kadrosu **tam tanınır**; diğer herkes (arama ile bulunanlar, rakip kadrolar) **kısmen tanınır**; belirsizlik kulübün **scout seviyesine** bağlıdır. **Scout seviyesi 1–5** (`Club.ScoutLevel`, sürekli): oyun başı scout bütçesi yüzdesinden, %2 → 1, %15 → 5 (arada doğrusal); **tüm oyun boyunca** kullanılır (bilgi aralıkları, draft liste karışımı, ileride scout raporu hızı/kalitesi). Aralıklar seviyeye göre (`GameConfig.Know*`): CA yıldız aralığı **1,5★ (sev. 1) → 0,5★ (sev. 5)** (beyaz belirsiz kısım), PA aralığına ek pay **+1★ → 0**, oyuncu sayfasında nitelik aralığı **6 → 2 basamak** ("9–13", çubuk alt sınıra kadar dolu). Çok scout bütçesi ayıran daha net görür. Gerçek değer aralığın içinde oyuncu + kulübe göre deterministik konumda. Tam tanımadan almak menajerin riski; ileride scout raporu bilgiyi tamamlar (`Club.KnownPlayerIds`).
- **Arama:** üst şeritte her zaman bir arama kutusu (ad, Enter → sonuç sayfası: mevki, yaş, CA/PA aralığı, değer, kulüp, INFO full/partial). Arama motoru (`PlayerSearch`): aksan ve büyük/küçük harf duyarsız ("mbappe" → Mbappé, "gundogan" → Gündoğan, ı/i eş), boşlukla ayrılan her parça adın herhangi bir yerinde geçmeli ("kyl mba"), sıralama isabet (kelime başı/tam eşleşme) → değer; normalize adlar bir kez hesaplanır. Draft sayfasındaki arama kutusu yazarken listeyi yerinde yeniler (odak kaybolmaz). Konsol: `SuperLig.Console ara "kyl mba"`. Draft 1. adımında sonuçlardan + ADD ile ön seçim eklenir (Draft sayfasının kendi arama kutusu da aynı işi görür); 2. adımda yalnızca scout listesindekiler eklenebilir (düğme "not on list"); draft bitince genel arama (transfer için).
- Ekran: Draft sayfası (menüde yalnızca draft açıkken), **tek tablo**: seçilen oyuncular tablonun **en üstünde sabit** durur, altına 1. adımda arama sonuçları, 2. adımda scout listesinin kalanı gelir (iki grup kendi içinde sıralanır). 1. adım "STEP 1: YOUR OWN PICKS": arama kutusu (en az 2 harf, yazarken yerinde yenilenir) + mevki filtresi + **fiyat aralığı** filtresi (ALL PRICES · €M min / max kutuları, boş = sınırsız); 2. adımda arama kutusu yok (scout listesi geldi), mevki/fiyat/bant filtresi ve sütun sıralaması var. SOURCE sütunu: ✱ own pick / ✓ picked / search / scouts; her satırda + ADD / − REMOVE, ad → oyuncu sayfası. **OVR bantları oyuncuya gösterilmez** (OVR gizli); bant filtresi ve BAND sütunu test döneminde açık (`GameBootstrap.devShowBands`, sürüm öncesi kapatılacak); sağda yalnızca özet paneli (sayı, ön seçim sayısı, kaleci, bonservis + yıllık maaş toplamı / transfer bütçesi ve kalan, mevki dağılımı) ve SUBMIT — satırlar sağda tekrar gösterilmez. Draft açılınca ilk sayfa Draft'tır; üst şeritteki CONTINUE düğmesi adıma göre "DRAFT: SUBMIT YOUR PICKS" / "SUBMIT YOUR DRAFT LIST" yazar ve gönderilmeden gün ilerlemez.
- **Çözüm sırası (karar):** herkes listesini gönderince **1) çakışanlar açık artırmayla temizlenir → 2) kalanlar için pazarlık** (listeden otomatik alım yok; menajer istediği oyuncuya teklif yapar, istediği sayıda anlaşır). Seçilen oyuncular gerçek kulüplerinden çıkar; kulüp ligdeyse yerine **eşdeğer** oyuncu konur (güç korunur), lig dışı kulüpler ikame almaz.
- **Açık artırma (kodlandı):** ≥ 2 listede olan oyuncular **tek tek, değere göre sırayla** kürsüye çıkar ("AUCTION · PLAYER k OF N"). **Açık usul, sıralı:** o oyuncuyla ilgilenen menajerler koltuk sırasıyla hamle yapar (ilk söz adalet için oyuncudan oyuncuya dönüşümlü); sırası gelen ya **RAISE** (en az güncel teklif + değerin **%2**'si — `AuctionMinRaisePct`, en az €0,5M; ilk teklif = piyasa değeri; +MIN / +5% / +10% kısayolları kutudaki tutarın üstüne ekler) ya **PASS** (kesin). Beraberlik yok. Lider hamle yapmaz. Lider dışında aktif kalmayınca **satılır**: kazanan kendi teklifini öder (bonservis kasadan düşer, oyuncu kadroya geçer, herkesin listesinden silinir). **Kimse teklif vermezse vazgeçilmiş sayılır**: oyuncu tüm listelerden çıkar (pazarlığa gitmez). Bütçe: teklif + oyuncunun yıllık maaşı transfer bütçesini aşamaz. Ekran: kürsüdeki oyuncu kartı (CA/PA, değer, maaş, güncel teklif, lider, teklif geçmişi, teklif verenler: leads/passed/to bid), altında sıra tablosu (★ = listemde; sonuçlar), sağda bütçe. Sıcak koltukta her hamleden sonra devir perdesiyle sıradaki menajere geçilir; sonuçlar gelen kutusuna.
- **Pazarlık (kodlandı):** açık artırmadan sonra her menajerin listesinde kalan oyuncular (hepsi tek listede). Menajer istediği oyuncuya **bonservis** (kulübe) + **yıllık maaş** (oyuncuya) teklif eder; yanıt anında: **kabul** (imza: bonservis kasadan, anlaşılan maaş sözleşmeye), **karşı teklif** (kulübün istediği bonservis / oyuncunun istediği maaş görünür; USE COUNTER ile alınır) ya da **masadan kalkma**. Gizli beklentiler oyuncu+kulüp+seed ile deterministik rastgele: bonservis değerin **%90–115**'i, maaş model maaşın **%90–120**'si (`NegFeeAsk*`, `NegWageAsk*`); her reddedilen turda beklenti **%2** yumuşar (taban %90); **sabır 2–5 tur** (`NegPatience*`) — bitince dönmemek üzere gider; **absürt teklif** (beklentinin **%70**'inin altı, `NegInsultPct`) → anında masadan kalkar, dönmemek üzere (`Club.RefusedPlayerIds`). Kısıt: bonservis + ilk yıl maaşı ≤ transfer bütçesi. Menajer istediği kadar imzalar, DROP ile vazgeçer, **FINISH NEGOTIATIONS** ile evreyi kapatır (kalanlar düşer). Sıcak koltukta üst şerit düğmesiyle sıradaki menajere devir.
- **Kapanış (kodlandı):** herkes bitirince **ikame**: lig kulübünden alınan her oyuncunun yerine aynı mevkiden, OVR ±2 (yaş ±4 tercih), lig dışı bir kulüpten oyuncu konur (kimseye satılmamış); lig dışı kulüpler ikame almaz. Draft kapanır (Resolved), gelen kutusuna özet (imzalar, harcama, kadro; 18'in altındaysa uyarı), gün ilerleyebilir. Draft transferleri `Draft.Transfers`'ta (rapor/kayıt).

### İnsan takımları — U21 / altyapı
- U21 oyuncuları **gerçek havuzdan** alınır (yaş ≤ 21, **OVR < 70** — Yamal 89, Neves/Doué 85, Gavi 83, Cubarsí 82, Güler 81 gibi hazır yıldızlar bu listeye girmez, onlar draft'ın konusu; havuzda 2.528 aday).
- Menajer **listeden kendisi seçer**, **U21 bütçesi** içinde kalarak (oyun başı bütçe dağılımındaki slider): isterse az sayıda pahalı genç, isterse çok sayıda ucuz. Genç değeri = OVR **ve potansiyel** birlikte (formül belirlenecek; potansiyel gizli olduğu için listede yıldız aralığı görünür, fiyat gerçek değere göre). Aynı gence birden çok menajer talipse draft'taki çakışma kuralı (açık artırma / vazgeçme) uygulanır.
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
- **Kovulma yok**: insan menajerler oyun boyunca kulübünde kalır; yönetim beklentisi yalnızca başarı puanını ve güven göstergesini etkiler.
- **Yıllık başarı puanı**: her sezon sonunda her insan menajer için hesaplanır; örn. 5 sezon sonunda kim kazandı bakılır.

### Takım bonusları (prim)
- **Sezon başı genel bonus şeması** ilan edilir, bütçeden ödenir (şampiyonluk, kupa, ilk 4, UEFA turu, maç başı galibiyet primi vb.).
- **Maç başı özel prim** (isteğe bağlı): önemli maçta ekstra prim koyarak o maça motivasyon alınır; bütçeden gider.

### Basın toplantısı / medya
- **Basın toplantısı var** (maç öncesi/sonrası, transfer, kontrat, kriz anları).
- Cevaplar oyuna **etki eder**; etki ve soru veri tabanı → açık nokta. İyi bir soru/cevap veri tabanı gerekli.

### Finans
- Para birimi **€**; gerçekçi değerler: piyasa değeri, yıllık maaş.
- **Herkes eşit başlar.** Gelirler: reklam, stad, **kombine** (başarıya bağlı), **haftalık bilet satışı**, **forma satışı** vb.
- Transfer bütçesi yıllık finansla orantılı (yukarıda).

### Maç motoru
- Tulga tarif edecek (bekleniyor). Fikirler: **2D** görünüm; **diğer insan takımlarının maçını izleme** imkânı.

### Arayüz
- **Açılış ekranı:** oyun açılınca tam ekran koyu katman; ekranda süzülüp kenardan seken toplar (12 adet, beyaz küre + koyu beşgenler, dönerek), ortada **SÜPER LİG** yazısı küçükten büyüğe **yavaşça** büyür (6 sn), altında FOOTBALL MANAGER ve "by Tulga Yaran & Mehmet Atay" belirir; dünya bu sırada arka planda kurulur ("PREPARING THE WORLD…"), hazır olunca yanıp sönen **PRESS ANY KEY**; tuş ya da tık → katman solar, oyun açılır. Müzik `StreamingAssets/start.mp3` (yoksa sessiz) — açılıştan sonra **kurulum ekranları boyunca çalmaya devam eder**, oyun (kabuk) açılınca söner. Geliştirme için `GameBootstrap.skipIntro`.
- **Oyun başı kurulum akışı** (açılıştan sonra, kabuktan önce): 1) **Kaç menajer?** (2 · 3 · 4 — seçilince dünya arka planda kurulur) → 2) her menajer için sırayla **kimlik**: menajer adı, kulüp adı, kısa ad (3 harf, otomatik; rozet önizlemesi), birincil/ikincil renk (14'lük palet), stad adı (isteğe bağlı) → **bütçe dağılımı** (5 slider: en üstte transfer bütçesi — tek kasa, bonservis + maaş; altında tesis, scouting, coaching, U21; alt–üst sınırlı; renkli yığılmış çubuk; sınır ihlalinde slider durur, hata mesajı) → 3) "Preparing the world…" → kabuk, devir perdesiyle 1. menajerden başlar. Kulüp renkleri üst şeritteki rozette görünür. Geliştirme için `GameBootstrap.skipSetup` (+ `devHumanCount`).
- **Oyun dili İngilizce** (FM gibi): menüler, sütun başlıkları, widget'lar, mesajlar, tarih biçimi (en-GB: "Sat 15 Aug 2026"). Nitelik adları İngilizce (EA adları; Heading, Marking, Tackling bizim adlarımız), gruplar Technical / Mental / Physical / Goalkeeping. Ülke adları da İngilizce: CSV'nin `Country` ve `LeagueKey` sütunları İngilizce'ye çevrildi ("England - Premier League"; EA'nın Nation yazımıyla aynı: Korea Republic, China PR, Republic of Ireland…), `isim_duzeltme.csv` Ulke sütunu da. **Türkçe kalanlar:** bu tasarım belgesi, oyun günlüğü (`SuperLig.log`), kod yorumları. Özel adlar olduğu gibi (Süper Lig, kulüp adları).
- **Yepyeni, modern arayüz.** Retro/DOS görünümü, terminal ekranı ve eski BASIC portunun UI'ı **kullanılmaz**.
- **FM gibi yerleşim: solda menü** (Kadro, Taktik, Transfer, Antrenman, Staff, Finans, Lig, Kupalar, Takvim, Gelen Kutusu…), sağda seçilen bölümün içeriği; üstte kulüp/tarih/Continue şeridi.
- Unity 6 ile.
- Eski porttan yalnızca fikir düzeyinde şey alınır: çekirdek–UI ayrımı (async köprü), Unity'den bağımsız saf C# çekirdek.
- **UI Toolkit**. Ölçek: sabit piksel modu, DPI/96'dan otomatik (4K %150 → 1.5), pencere 1600 mantıksal px'ten darsa küçültülür; elle ezilebilir (ileride Ayarlar'a).
- Joystick/gamepad ekseninden gelen yön (Navigation) olayları UI'da engellenir (uçuş donanımı takılıyken merkeze oturmayan eksen listelerde seçimi kaydırır); fare tıklaması etkilenmez.
- Sayfa gezinme: menü sayfaları + menü dışı sayfalar (oyuncu detayı, kulüp kadrosu; ileride staff, maç) `Open` ile açılır, **‹** ile geri (sayfa geçmişi). Oyuncu adı her listede, takım adı puan tablolarında tıklanabilir.
- Kod yapısı: `SuperLig.Core` (saf C#, netstandard2.1) + `SuperLig.Console` (test) + Unity projesi `Unity/SuperLig` (Assets/SuperLig: Scripts/Core kopyası, Scripts/Game, UI, Editor). GitHub: github.com/tulgayaran/SuperLig (private).

## 2. Açık noktalar

### Draft
- [ ] Listeye alınan oyuncunun bedeli: piyasa değeri bütçeden düşer mi, yoksa bedelsiz + sadece maaş mı?
- [x] Mevki kotası: en az 2 kaleci (GameConfig `DraftMinGoalkeepers`); diğer mevkiler serbest (ekranda dağılım görünür).
- [x] Açık artırma kuralları: oyuncular tek tek (değer ↓), açık usul, sıralı, min. artış değerin %2'si, ilk teklif = değer, pas kesin; hiç teklif yoksa oyuncu listelerden düşer.
- [x] Pazarlık: beklenti aralıkları %90–115 / %90–120, sabır 2–5, absürt eşiği %70, yumuşama %2 (hepsi GameConfig; oynanarak ayarlanacak).
- [ ] Kadrosu 18'in altında kalan menajer: sezon başına kadar serbest oyuncu / transfer penceresi; yönetim otomatik doldursun mu?
- [x] İkame oyuncu: aynı mevki + OVR ±2 (yaş ±4 tercih), lig dışı kulüpten alınır (üretilmez).
- [x] Ön seçim en çok 10 (scout listesinden önce, arama ile) + scout listesinden tamamlama; toplam 25–30; bütçe aşımı listede serbest (uyarı), çözümde kesilir (tek kasa).
- [ ] Ön seçimle alınan oyuncunun ham verisi tam gösterilsin mi, kısmi mi (`DraftPrePickFullInfo`, şimdilik false = kısmi)?
- [x] 16 AI kulübün oyuncuları da sunulan listede/aramada çıkar (ikame kuralı bunun için); kadroları puan tablosundan görülebilir.

### U21 / altyapı
- [x] Gerçek havuzdan, yaş ≤ 21, OVR < 70; menajer listeden **kendisi seçer**, U21 bütçesi içinde (oyun başı bütçe dağılımı).
- [ ] Genç **değer formülü** (OVR + potansiyel + yaş → €); listede ne görünür (nitelikler, CA/PA yıldız aralığı, fiyat); sayı sınırı var mı (örn. en çok 12); çakışmada draft kuralı.
- [ ] Havuz sınırı: yalnızca lig dışı kulüplerden mi, 16 AI kulübün gençleri de alınabilir mi (ikame gerekir)?
- [ ] Potansiyel üretimi: yaş + OVR'dan aralık (örn. 18 yaş 62 OVR → 70-85), seed'li; bilinen wonderkid'lere bonus?
- [ ] Sonraki sezonlar: yeni 16-17 yaş üretimi (regen) havuza eklenir mi?

### Oyuncu değerlendirme (OVR gizli)
- [x] OVR gösterilmez; menajer nitelikleri okur.
- [x] Yalnızca 29 ham nitelik (+5 GK) görünür, 1–20 ölçeğinde; EA'nın 6 özeti gösterilmez.
- [ ] Ham niteliklerin ekran kodları (Acc, Spr, Fin, SPa…) ve oyuncu sayfasındaki Technical/Mental/Physical gruplaması — gözden geçirilecek (adlar EA'nın İngilizce adları); maç motoru için kendi özet nitelikleri (örn. hücum/savunma/fizik endeksi) tanımlanacak mı?
- [x] Kadro ekranında CA/PA yıldızı gösterilir (eşik tablosu Veri bölümünde). Ölçek mutlak (kendi kadrosuna göre görece değil); oynayınca yeniden bakılır.
- [ ] Potansiyel büyüme aralıkları (ilk taslak) ve üst sınır 94 — oynayıp ayarlanacak (değişince `csv-turet` ile CSV yenilenir).
- [x] PA belirsiz aralıkla gösterilir (Veri bölümü). Açık: scout/antrenör kalitesine göre aralığın daralma kuralı; kendi kadrosunda mı daha kesin, rakipte mi daha belirsiz?
- [ ] **Mevki uygunluğu** (sonra yapılacak): şimdilik EA'nın Position + Alternative positions sütunları kullanılıyor (ana yeşil, alternatif turuncu). İleride ham niteliklerden her 13 mevki için uygunluk türetilip FM gibi 5 kademe renkle gösterilecek (aday: `OvrAt(mevki)/OVR` oranı; eşikler oynanarak kalibre edilir; maç motorunda mevki dışı oynatma cezası da buradan). Mevki antrenmanı ile gelişebilir mi → açık.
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
- [ ] Başlangıç staff'ı: oyun başı **scouting** ve **coaching** bütçeleri kaliteyi belirler (€ → seviye eşikleri); Assistant manager ayrıca seçilir; Football Director bütçe dışı, otomatik mı?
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
- [ ] Yıllık başarı puanı formülü: lig sırası, kupalar, UEFA, finans, hedef aşımı ağırlıkları. Çok sezonluk toplam (5 sezon?).

### Oyuncu gelişimi
- [ ] Yaş eğrisi, oynanan dakika, performans, sakatlık etkileri; antrenman etkisi; sezon içi mi sezon sonu mu?

### Arayüz
- [x] Modern arayüz, retro yok; FM gibi solda menü, sağda içerik.
- [x] UI teknolojisi: UI Toolkit.
- [ ] Görsel dil: koyu tema? Kulüp renklerine göre tema? Sol menünün alt sekmeleri (FM'deki gibi ikinci seviye)?
- [ ] Gelen kutusu (inbox) / haber akışı var mı (FM'in ana iletişim kanalı)?
- [x] Çözünürlük/ölçekleme: build **Fullscreen Window** (masaüstü çözünürlüğü), Run In Background açık, pencere yeniden boyutlandırılabilir. UI sabit piksel + otomatik ölçek: Windows DPI ölçeği (1080p %100 → 1.0, 4K %150 → 1.5) × **1.15** (`uiScaleBoost`, yazılar 1080p'de bir tık büyük dursun); pencere 1600 mantıksal pikselden darsa sığacak kadar küçülür; elle `uiScale` hepsini ezer.
- [ ] Oyuncu portreleri/kulüp logoları: lisans yok → jenerik ikon/renk mi, EA url'den indirilen görseller mi (sadece arkadaş arası)?

### Ağ
- [x] Model (karar): oyun **gün gün** ilerler (Football Manager gibi). Gün içinde herkes eş zamanlı hareket eder (transfer teklifi, kadro, kontrat…); gün sonunda **4 oyuncu da Continue** deyince bir sonraki güne geçilir. Sıra tabanlı değil, senkron bariyer.
- [x] Mimari: **host otoriter**. Tüm dünya durumu (16.228 oyuncu, kulüpler, takvim, finans) yalnızca host'ta; istemciler görünüm + eylem gönderir (teklif, dizilim, değişiklik). Host doğrular, uygular, sonucu herkese yayınlar. Maç simülasyonu host'ta koşar, olaylar istemcilere akar. İstemcilerde yalnızca ekranda gösterilecek veri (kendi kadrosu, aradığı oyuncular, tablolar) — host'tan istenir/önbelleğe alınır.
- [x] Bağlantı: internet, herkes evinde. Unity **Relay + Netcode for GameObjects** (NAT/port açma derdi yok; ücretsiz kota 4 kişiye fazlasıyla yeter). Host bir kod üretir, diğerleri kodla girer.
- [x] Kopma: herkes bekler, düşen yeniden bağlanır (host oturumu açık tutar; istemci geri gelince tam durum yeniden gönderilir).
- [x] Kayıt yalnızca host'ta; host hep aynı kişi.
- [x] **Kayıt = tam kayıt** (karar: seed'den yeniden kurma yok; CSV/GameConfig değişse de kayıt aynı kalır). Biçim **ikili + gzip**, uzantı `.slsave` (düz metin değil): başlık ("SLSV", sürüm, zaman, açıklama) + ayarlar, takvim ve olaylar, tüm kulüpler (kimlik, bütçe, kasa, kadro, tanınan/red listeleri, ilk 11), tüm oyuncular (42 nitelik, 13 gizli, kulüp, potansiyel, PA aralığı, değer, maaş, sezon durumu, istatistikler), fikstür, draft'ın tamamı (listeler, açık artırma, pazarlıklar, transferler), oturum (koltuklar, gelen kutuları, sıcak koltuk). ~1,3 MB, yazma <1 sn, okuma ~0,2 sn. Test dönemi: üst şeritte SAVE / LOAD (her an; `quicksave.slsave`, Unity persistentDataPath), kurulum ekranında "LOAD SAVED GAME" (altında kaydın özeti). Sürüm numarası artınca eski dosyalar için okuma dallanır.
- [x] Oyuncu sayısı **2–4** (oyun başında sorulur; 4 şart değil). Lobby dolunca başlar.
- [x] **Test dönemi — sıcak koltuk:** ağ yazılana kadar menajerler **aynı ekranda sırayla** oynar: sıradaki menajer kendi kulübünü görür, Continue deyince araya **devir perdesi** girer (kulüp rozeti/rengi, "X — it's your turn", tarih; tuşla kalkar) ve sıra sonrakine geçer; herkes Continue deyince gün ilerler, sıra ilk menajere döner. Ağ gelince bu akış aynı komutlarla (ContinueCommand, koltuk numarası) çalışmaya devam eder.
- [ ] Continue beklerken kim hazır göstergesi (evet). AFK için zorla ilerletme: yok (herkes bekler).
- [ ] Host'un da kendi Unity istemcisi var (host = sunucu + oyuncu, ayrı sunucu programı yok).

- [ ] Potansiyel üretimi: gerçek oyuncular için de (veri setinde yok) — yaş + OVR'dan.

### Finans
- [x] Herkes eşit başlar; gelirler reklam + stad + kombine + haftalık bilet + forma satışı; transfer bütçesi yıllık finansla orantılı.
- [ ] Başlangıç bütçesi (şimdilik €900M), kredi limiti/faizi. Oyun başı dağılım kalemleri ve sınırları için bkz. Kararlar › *Oyun başı bütçe dağılımı* (sayılar ilk taslak).
- [x] Maaş modeli: OVR bazlı üstel (Kararlar › bütçe bölümü). [ ] Kontrat süresi/yenileme, imza parası, primler.
- [ ] Stad kapasitesi: temel kapasite + oyun başı **stad bütçesi** (koltuk başı maliyet — sayı belirlenecek); kombine/bilet/forma satışı başarıya nasıl bağlanır (lig sırası, seri, yıldız oyuncu)?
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
| Targets (yönetim hedefleri) | [-] | Home'da yok; yönetim hedefleri Competitions'taki Board Expectation'da |
| Promises (oyunculara verilen sözler) | [-] | Home'da yok; sözler oyuncu etkileşimi sayfasında |
| Finance & Salary (bakiye grafiği, OVERALL BALANCE / PROFIT (LOSS) THIS SEASON, TRANSFER BUDGET + notlar, WAGE BUDGET + harcanan/taahhüt/kalan) | [~] | FM'deki gibi **geniş**. Alanlar bağlı (Balance / TransferBudget / WAGE BILL = kadro yıllık maaş toplamı — ayrı maaş bütçesi yok, tek kasa), grafik ve rakamlar finans sistemi gelince dolar |
| Training (haftalık program, taktik stil, en kötü antrenman) | [~] | Yer tutucu — Training sayfası ile |
| Inbox özeti widget'ı | [-] | Şema 2'de yok; Inbox kendi sayfasında |

Yerleşim (Şema 2): 1. satır NEXT MATCH (2 sütun) · TEAM NEWS · FIXTURES; 2. satır LEAGUE TABLE (uzun) · PLAYER STATS / TEAM STATS · **FINANCE & SALARY (geniş) / TRAINING**. Sayfa dikey kaydırılır.

### SQUAD sayfası
Alt sekme şeridi: **Overview · Registration · All Players** — [+]

| Sekme / öğe | Karar | Not |
|---|---|---|
| **Overview** (ilk 11 + yedekler + kadro dışı) | [+] | FM görünümü: solda slot etiketi (GK, DR, DCR, DCL, DL, MCR, MCL, AMR, AMC, AML, STC, S1…S9, –). Etiketler FM'deki gibi dropdown değil; **dolgulu rozet** (Şema 4'teki gibi), fon rengi mevki cinsine göre (kaleci sarı, defans mavi, orta saha mor, forvet yeşil), yedekler (S1…S9) lacivert, kadro dışı gri — rozet hücreyi neredeyse doldurur (22 px / 26 px satır); diziliş Tactics'ten. Tablo hücrelerinde metin dikey ortalı. INF de küçük renkli rozet (Inj kırmızı; Wnt/Agn/Spt yeşil, Rst amber, Unr kırmızı) |
| Overview sütunları (FM ile birebir): PKD (slot) · INF · NAME (renksiz) · POSITION (FM yazımı: "D (RC), DM") · **CA** (mevcut yetenek, ½–5 yıldız) · **PA** (potansiyel aralığı: mavi = kesin alt sınır, beyaz = belirsiz kısım) · CON · SHP · MORALE · PLAYING TIME HAPPINESS · LAST 5 GAMES (5 çubuk) · **AV 5** (son 5 maç ortalama puanı) · APPS "x (y)" · GLS · AST · AV RAT | [+] | **OVR sütunu yok**; CA/PA yıldızı OVR'dan formülle (bkz. Veri). Satır sırası: ilk 11 şablon sırası → S1…S9 → kadro dışı (OVR'a göre) |
| Overview üst araçlar: PLAYERS başlığı + kulüp bilgisi · Quick Pick · Filter — nitelik görünümü **yok**, nitelikler oyuncu sayfasında | [+] | Mevki filtre butonları alınmadı. Kadro seçilmemişse ekran ilk açılışta otomatik Quick Pick yapar (4-2-3-1 şablonu, OVR'a göre en iyi 11 + 9 yedek, yedekte 1 kaleci); Tactics gelince formasyon oradan |
| Squad sayfası **yalnızca kendi kulübümüz** (kulüp seçici yok) | [+] | Diğer kulüplerin kadrosu: **puan tablosunda takıma tıkla** (Competitions ve Home) → "kulüp kadrosu" sayfası: aynı Overview tablosu + All Players sekmesi, ‹ ile geri; Quick Pick yok (AI kulüp kendi dizilir), Registration yok. Kendi takımımıza tıklayınca Squad menüsü açılır |
| **Registration** (kupa/lig kadro kaydı) | [+] | UEFA listesi + lig listesi; yerli/yabancı kuralı var mı → açık nokta |
| **All Players** (tüm kadro düz liste) | [+] | Sütunlar: INF · NAME · POSITION · CA · PA · NAT · HEIGHT · WEIGHT · AGE · FOOT · TRANSFER VALUE; "General Info" görünüm seçici + Filter |
| All Players görünüm seçenekleri (General Info / Contract / Stats / Attributes…) | [?] | FM'de görünüm değiştirilebilir; bizde sabit birkaç görünüm? **Attributes görünümü şart** (OVR yok, menajer buradan değerlendirir) |
| Satır etiketleri (INF): Wnt (istenen), Inj (sakat), Rst (dinlenme), Agn (menajer), Spt (spot), Wtg, PR, Prm, Lst, Unr, U18, Yth | [?] | Hangi etiketler bizde var? |
| Sağ altta: "Rules for … match" + lig seçici | [-] | Gerekli değil (tek lig + kupalar; kayıt kuralı Registration'da) |

![Şema 4 — Squad](sema_squad.svg)

### OYUNCU sayfası (Player › Overview)
Menüde yok; **herhangi bir listede oyuncuya tıklayınca** açılır, sol üstteki **‹** ile bir önceki sayfaya dönülür (sayfa geçmişi; menüdeki vurgu açıldığı sayfada kalır). Alt sekme şeridi şimdilik **yok** (yalnızca Overview). FM referansı: Player › Overview ekranı.

| Öğe | Karar | Not |
|---|---|---|
| Üst: kimlik kartı (foto yerine baş harfler, ülke, yaş, boy/kilo, milli maç —) · sözleşme kartı (kulüp; değer/ücret/bitiş/statü —) · **Coach Summary** (CA yıldızı + kısa özet metni, altında POTENTIAL ABILITY yıldızı) | [+] | Özet metni ilk taslak: kulüp içi OVR sırası (ilk 11 / rotasyon / yedek) + PA–CA farkı ("hâlâ gelişebilir"); staff gelince antrenör görüşü olur |
| **POSITIONS**: saha krokisi (bizim kale altta; ana mevki yeşil, alternatifler turuncu; noktalar tıklanabilir → Highlight) + FM yazımı; altında ROLE AND DUTY | [~] | Şimdilik mevkiler **doğrudan veriden** (EA `Position` + `Alternative positions`, en fazla 3). **İleride:** her mevki için ham niteliklerden **uygunluk** hesaplanacak ve FM gibi kademeli renkle gösterilecek (Natural / Accomplished / Competent / Unconvincing / Awkward: yeşil → açık yeşil → sarı → turuncu → soluk). Aday formül: mevkiye göre ağırlıklı OVR zaten var (`OvrAt(mevki)`, RatingCalculator ağırlıkları) → uygunluk = OvrAt(mevki) / OVR; EA'nın ana/alternatif mevkileri "Natural" çapası olur; ileride mevki antrenmanı ile uygunluk gelişir. Rol/görev listesi Tactics ile gelecek |
| **Nitelikler**: üç sütun **Technical · Mental · Physical** (kalecide ilk sütun Technical yerine **Goalkeeping**: Goalkeeping · Mental · Physical), alfabetik, **1–20** sayı + ad sütununun altında değer çubuğu (20 = tam genişlik). **Renk üç sabit sınıf:** 16–20 parlak yeşil, 10–15 sarı, 1–9 kırmızı — sayı ve çubuk aynı renkte; Physical altında boy/kilo. **Highlight** (FM'deki gibi): sahadaki mevki noktasına tıklanınca o mevki seçilir (seçili nokta beyaz halkalı; dropdown yok), seçili mevkinin OVR ağırlığında yer alan nitelik satırları **beyaz çerçeveyle** vurgulanır (ağırlık ≥ 10 parlak çerçeve, 1–9 soluk); üzerine gelince ağırlık görünür | [+] | OVR ve EA özetleri yok. Gruplama: Technical = Ball Control, Crossing, Dribbling, Finishing, Free Kick Accuracy, Heading, Long Shots, Long/Short Passing, Marking, Penalties, Tackling · Mental = Aggression, Anticipation, Bravery, Composure, Concentration, Decisions, Determination, Flair, Leadership, Positioning, Teamwork, Vision, Work Rate (EA'da olmayan 9'u yer tutucu = 1) · Physical = Acceleration, Agility, Balance, Jumping, Sprint Speed, Stamina, Strength · Goalkeeping = 4 EA GK niteliği (Handling, Kicking, Positioning, Reflexes) + 6 üretilen (Aerial Reach, Communication, Eccentricity, One on Ones, Punching, Throwing) + tek Passing satırı (Short + Long ortalaması) |
| Sağ bilgi paneli: PREFERRED FOOT (+ zayıf ayak ★) · SKILL MOVES ★ · REPUTATION · PERSONALITY · MEDIA DESCRIPTION · **PLAYER TRAITS** (EA play style'ları) | [~] | Şöhret / kişilik / medya tanımı yer tutucu (sistemleri yok); play style'lar gerçek veri |
| Widget: **FITNESS** (durum, kondisyon ve maç formu çubuğu, sakatlık riski —) | [+] | |
| Widget: **TRAINING** · **CONTRACT** · **BANS** · **TRANSFER STATUS** | [~] | Yer tutucu; Training / finans / maç motoru / transfer sistemleri gelince dolacak |
| Widget: **FORM** (son maç puanları çubuk grafiği, ort. puan, gol, asist) · **SEASON STATS** (yarışma bazlı APPS/GLS/AST/AV RAT: Süper Lig, Kupa 1, Kupa 2, UEFA) | [+] | Maç motoru gelince dolar |
| Dynamics · Biography · Playing Time Pathway · Plans · Career Stats | [-] | Alınmadı; widget'lar buna göre dağıtıldı: 4 + 3 |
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
| Board Expectation (yönetim hedefi) + Performance barı | [+] | Başarı puanı bu hedeflere bağlanır (kovulma yok) |
| Lig sütunu: Recent Form (son 5) + League Positions sıra grafiği + tam puan tablosu (POS, INF, TEAM, P, W, D, L, GD, PTS; UEFA/küme bölgeleri renkli) | [+] | Küme düşme yoksa alt bölge rengi yok. **Takıma tıklayınca o kulübün kadrosu açılır** (Home'daki tabloda da) |
| UEFA sütunu: lig aşaması tablosu (Q1-Q8 direkt, PI play-off, elenme bölgeleri) ya da grup tablosu — formata göre | [?] | UEFA formatı açık nokta |
| Kupa sütunu: mevcut tur eşleşmeleri listesi ("X or Y v Z"), "Next round" tarihi, bizim eşleşmemiz logolu büyük gösterim; elendiysek "Knocked out in … by …" | [+] | |
| Alt bölüm (her sütun): Top Goalscorer / Highest Avg Rating / Most Assists — kendi takımımız için | [?] | Turnuva geneli mi, takımımız mı? FM: takımımız |
| Alt butonlar: Team Stats · Player Stats · Rules | [?] | Rules: turnuva kuralları sayfası (kayıt, yedek sayısı, kura) |

![Şema 8 — Competitions](sema_competitions.svg)

### SCOUTING sayfası
Tek ekran, alt sekme yok (FM'deki Scouting Centre, Players, Recruitment Focus, Scouting Coverage, Shortlist sekmeleri alınmaz; işlevleri bu ekranda).

| Öğe | Karar | Not |
|---|---|---|
| Üst bilgi şeridi: Transfer Window (açık/kapalı, kalan gün) · Scouting Range (World/Avrupa…) · Scouting Budget · Transfer Budget · Wage Bill | [+] | Scouting bütçesi: gözlemci maliyeti bütçeden düşer; Wage Budget yerine kadro maaş toplamı (tek kasa) |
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
| Üst bilgi şeridi: Transfer/Kontrat sorumlusu (menajer) · Scouting Centre özeti (X öneri, Y aktif) · Transfer Budget Remaining (+ gelecek sezon) · Wage Bill / committed to season end | [+] | Sorumlu her zaman menajer (yetki devri yok) → sadece bilgi |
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
| Sağ panel: Budgets — Transfer Budget (orijinal, transfer gelirinin %'si, gelecek sezon garantisi) · Wage Budget (mevcut/taahhüt) · Scouting Budget · Adjust Budgets (Make Budget Adjustment: transfer↔maaş kaydırma; Make Board Request) | [~] | Tek kasa: Wage Budget yerine kadro maaş taahhüdü (sezon sonuna kadar) gösterilir; transfer↔maaş kaydırma yok | Board Request kapsamı → açık nokta (stad genişletme? kredi isteği burada mı?) |
| Income sekmesi: gelir kalemleri tablo + sezon karşılaştırma | [+] | |
| Expenditure sekmesi: gider kalemleri tablo | [+] | |
| Wages sekmesi: oyuncu/staff maaş listesi, mevkiye göre dağılım, kontrat bitişleri | [+] | |
| FFP sekmesi: kural durumu, 3 yıllık pencere | [?] | FFP kararına bağlı |
| Debt and Loans sekmesi: krediler (anapara, faiz, vade), borç | [+] | **Kuruluş kredisi** (faizli, üst limitli) burada yönetilir |
| Sponsors and Other sekmesi: sponsor anlaşmaları, reklam gelirleri, süre/yenileme | [+] | Reklam geliri başarıya bağlı → sponsor teklifleri sezon sonu |
| Projection sekmesi: sezon sonu tahmini bakiye, gelir/gider projeksiyonu | [+] | |

![Şema 11 — Finances](sema_finances.svg)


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

**OVR düz ortalama değildir:** mevkiye göre **ağırlıklı toplam** — `OVR = Σ(ağırlık × nitelik) / 100` (her mevkide ağırlıklar toplamı 100), sonra oyuncunun kişisel düzeltmesi eklenir: `OVR = ham OVR + OvrAdjust` (OvrAdjust = yükleme anında EA OVR − ham hesap; EA'nın şöhret bonusu vb. yüzünden ortalama 1.1 fark var, böylece başlangıçta OVR = EA OVR olur). Kaleci dışı mevkiye kaleci (ya da tersi) yazılırsa ham OVR'dan 25 düşülür. Bir oyuncunun başka mevkideki OVR'ı (`OvrAt`) aynı tabloyla o mevkinin ağırlıklarından hesaplanır (mevki uygunluğu için kullanılacak). Ağırlıklar EA FC'ninkinden türetildi: alınmayan nitelikler (Shot Power, Volleys, Reactions, Interceptions, GK Diving) çıkarılıp o mevkinin kalan ağırlıkları **oransal büyütüldü** (toplam yine 100); ham hesap ile EA OVR arasındaki ortalama mutlak fark değişmedi (1.10). Üretilen 6 kaleci niteliği OVR'a girmez (ağırlık 0; tabloda yok). Mevki ağırlıkları (sol/sağ aynı):

| Nitelik | GK | RB | LB | CB | CDM | CM | CAM | RM | LM | RW | LW | ST | CF |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Acceleration | · | 6 | 6 | · | · | · | 5 | 8 | 8 | 8 | 8 | 5 | 6 |
| Sprint Speed | · | 9 | 9 | 2 | · | · | 3 | 7 | 7 | 7 | 7 | 6 | 6 |
| Positioning | · | · | · | · | · | 7 | 10 | 9 | 9 | 10 | 10 | 16 | 15 |
| Finishing | · | · | · | · | · | 2 | 8 | 7 | 7 | 12 | 12 | 23 | 13 |
| Long Shots | · | · | · | · | 6 | 5 | 5 | 6 | 6 | 5 | 5 | 4 | 5 |
| Vision | · | · | · | · | 5 | 15 | 16 | 8 | 8 | 7 | 7 | · | 9 |
| Crossing | · | 11 | 11 | · | · | · | · | 11 | 11 | 8 | 8 | · | · |
| Short Passing | · | 9 | 9 | 6 | 18 | 19 | 18 | 12 | 12 | 10 | 10 | · | 11 |
| Long Passing | · | · | · | · | 13 | 15 | 4 | · | · | · | · | · | · |
| Dribbling | · | · | · | · | · | 8 | 15 | 17 | 17 | 16 | 16 | 9 | 17 |
| Agility | · | · | · | · | · | · | · | · | · | 3 | 3 | · | · |
| Ball Control | · | 9 | 9 | 5 | 13 | 16 | 16 | 15 | 15 | 14 | 14 | 13 | 18 |
| Composure | · | · | · | · | · | · | · | · | · | · | · | 6 | · |
| Heading | · | 5 | 5 | 12 | · | · | · | · | · | · | · | 12 | · |
| Marking | · | 10 | 10 | 17 | 11 | · | · | · | · | · | · | · | · |
| Tackling | · | 31 | 31 | 33 | 15 | 6 | · | · | · | · | · | · | · |
| Jumping | · | · | · | 4 | · | · | · | · | · | · | · | · | · |
| Stamina | · | 10 | 10 | · | 8 | 7 | · | · | · | · | · | · | · |
| Strength | · | · | · | 12 | 5 | · | · | · | · | · | · | 6 | · |
| Aggression | · | · | · | 9 | 6 | · | · | · | · | · | · | · | · |
| GK Handling | 31 | · | · | · | · | · | · | · | · | · | · | · | · |
| GK Kicking | 7 | · | · | · | · | · | · | · | · | · | · | · | · |
| GK Positioning | 31 | · | · | · | · | · | · | · | · | · | · | · | · |
| GK Reflexes | 31 | · | · | · | · | · | · | · | · | · | · | · | · |
| **Toplam** | 100 | 100 | 100 | 100 | 100 | 100 | 100 | 100 | 100 | 100 | 100 | 100 | 100 |

## Ek B — FM'deki nitelikler ile EA FC'dekilerin karşılaştırması

Kaynak veri EA FC 26'nın 34 niteliği; FM'in nitelik seti farklı (36 saha + 13 kaleci + gizli nitelikler). Aşağıdaki tablolar hangisinin bizde karşılığı olduğunu gösterir. **Karar:** nitelik seti FM'in setine göre kurulur: EA'dan 27 nitelik (Heading, Marking adlarıyla; Tackling birleşik; Long Throws yok; **EA'da olup FM'de olmayan Shot Power, Volleys, Curve, Reactions, Interceptions, GK Diving alınmadı**) + FM'den alınıp üretilen 6 kaleci niteliği; FM'in **Decisions, Determination, Leadership, Teamwork** nitelikleri eklenecek — hesabı ve ağırlıkları belirlenecek (aşağıda).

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
| Anticipation | — | **Eklendi, yer tutucu (1)**; aday: CSV'deki EA Interceptions/Reactions, "Anticipate" play style |
| Bravery | — | **Eklendi, yer tutucu (1)** |
| Composure | Composure | Birebir |
| Concentration | — | **Eklendi, yer tutucu (1)** |
| Decisions | — | **Eklendi, yer tutucu (1)** |
| Determination | — | **Eklendi, yer tutucu (1)** |
| Flair | — (EA Skill Moves ★ ve "Trickster"/"Flair" play style'ları) | **Eklendi, yer tutucu (1)** |
| Leadership | — | **Eklendi, yer tutucu (1)** |
| Off The Ball | Positioning (EA'da hücum pozisyon alma) | Yakın |
| Positioning (savunma) | Marking (kısmen) | Yaklaşık |
| Teamwork | — | **Eklendi, yer tutucu (1)** |
| Vision | Vision | Birebir |
| Work Rate | — ("Relentless" play style) | **Eklendi, yer tutucu (1)** |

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
| Aerial Reach | — | **Eklendi, üretilir** (GK Positioning, GK Handling, Jumping, boy; Cross Claimer / Far Reach) |
| Command of Area | — (GK Positioning yaklaşık) | Yaklaşık |
| Communication | — | **Eklendi, üretilir** (GK Positioning, GK Handling, Composure, yaş) |
| Eccentricity | — | **Eklendi, üretilir** (eğilim; Composure, Footwork / Rush Out) |
| First Touch | Ball Control | Yakın |
| Handling | GK Handling | Birebir |
| Kicking | GK Kicking | Birebir |
| One on Ones | — | **Eklendi, üretilir** (GK Reflexes, GK Positioning, Composure; Rush Out) |
| Passing | Short / Long Passing | Kaleci bloğunda **tek Passing satırı** (ikisinin ortalaması) |
| Punching (Tendency) | — | **Eklendi, üretilir** (eğilim; GK Handling, Deflector) |
| Reflexes | GK Reflexes | Birebir |
| Rushing Out (Tendency) | — ("Rush Out" play style) | **Alınmayacak** |
| Throwing | — | **Eklendi, üretilir** (GK Kicking, Strength, Long Passing; Far Throw) |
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

Consistency, Important Matches, Injury Proneness, Versatility, Dirtiness; kişilik: Adaptability, Ambition, Controversy, Loyalty, Pressure, Professionalism, Sportsmanship, Temperament. **Hepsi eklendi** — EA verisi + seed'li kişilik gürültüsünden üretilir, CSV'de durur (bkz. Veri › *Gizli nitelikler*).

**Karar:** kaleciye **Aerial Reach, Communication, Eccentricity, One on Ones, Punching, Throwing** eklendi (üretilir; Rushing Out alınmadı); FM'in 13 gizli niteliği eklendi (üretilir); FM Mental bloğunun EA'da olmayan 9 niteliği (Anticipation, Bravery, Concentration, Decisions, Determination, Flair, Leadership, Teamwork, Work Rate) **yer tutucu olarak eklendi (şimdilik 1)** — üretim yöntemi ve hangi sistemlerde ağırlıklı kullanılacakları (maç motoru, moral, gelişim, kaptanlık) belirlenecek. Alınmayan görünür FM nitelikleri: Corners, Technique, Natural Fitness, Command of Area, Rushing Out; gerekirse aynı yöntemle eklenir.
