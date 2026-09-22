# FM2026 — Tasarım Notları (yaşayan belge)

Son güncelleme: 2026-09-22

Proje klasörü: `D:\04 unity\SuperLig` (eski BASIC portu genişletilmez; yapı sıfırdan kurulur).

## 1. Kararlar

### Dünya
- Kurgusal **Süper Lig**, 20 takım, çift devreli lig (38 hafta) + kupa (detay belirlenecek).
- **1–4 insan menajer** (oyun başında sorulur; **1 = tek kişilik oyun**, 19 gerçek kulübe karşı) + gerçek Avrupa kulüpleri (20 − N): 4 insanla 16 gerçek kulüp **7 üst, 6 orta, 3 alt**; insan azaldıkça boş koltuklar gerçek kulüple dolar (1. fazla → üst, 2. fazla → orta, 3. fazla → alt: 3 insan 8/6/3, 2 insan 8/7/3, 1 insan 8/7/4). Tek kişilik oyunda draft'ta çakışma olmaz → açık artırma atlanır, liste gönderilince doğrudan pazarlık; sıcak koltuk devri yok. Kulüpler önce üç güç grubuna ayrılır, sonra gruplardan seçilir.

### Gruplar ve kura (karar verildi)
- Aday ligler: İngiltere, Almanya, İspanya, Fransa, İtalya, Hollanda, Portekiz — yalnızca 1. ligler (132 kulüp).
- Takım gücü = **en iyi 11'in ortalama OVR'ı** (1 kaleci + en iyi 10 saha oyuncusu, mevki dengesine bakılmaz).
- Eşikler: ÜST ≥ 80 (26 kulüp), ORTA 75-79.9 (54), ALT < 75 (52). Ayarlanabilir.
- Kura: her gruptan gerektiği kadar rastgele; bir grupta aynı ülkeden en fazla 3 kulüp, aşılırsa o grup yeniden çekilir. Ülkeler arası eşitlik şartı yok. Seed kaydedilir (host paylaşır); **seed 0 = her yeni oyunda rastgele** (kullanılan seed günlüğe yazılır).
- **Kadrosu 18'in altındaki kulüpler kuraya girmez** (EA verisi eksik: Telstar 11, Tondela 14, Estrela Amadora 15, Alverca 17 — 11 bile kurulamıyor).
- **Kadro takviyesi (kodlandı):** lige seçilen kulüplerden kadrosu **25'in altında** olanlara, insan kadroları (draft) belli olduktan sonra havuzdan ilave oyuncu atanır (kulübün yedek seviyesine ve eksik mevkiye göre; günlükte kurada "takviye bekleyenler", draft kapanışında gelenler listelenir; bkz. Kuruluş draft'ı › Kapanış). Draft sonrası yapılmasının nedeni: draft'ta insanların aldığı oyuncuların yerine konacak ikamelerle birlikte tek seferde tamamlamak.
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
| `Unity/…/Editor/Flags.zip` → `Resources/Flags/*.png` | Ülke bayrakları (206, 48×36 PNG; flag-icons, MIT lisansı yanında). Zip Editor klasöründe, ilk açılışta otomatik çıkarılır (SuperLig ▸ Bayrakları Çıkar); uyruk adı → kod eşlemesi `NationFlags.cs` | Oyunda NAT sütunları, oyuncu sayfası, açık artırma/pazarlık kartlarında bayrak |
| `GameConfig.json` | Oyun ayarları (kolay değiştirilsin diye kod dışında): başlangıç bütçesi, slider adımı, bütçe kalemlerinin alt/üst/varsayılan yüzdeleri, transfer alt sınırı, maaş/değer katsayıları, U21 eşikleri, draft (liste boyu, bantlar, karışım, ön seçim sayısı, istek sınırları) | Data/ ve StreamingAssets/ kopyaları aynı tutulur; dosya yoksa oyun varsayılanlarla yazar; sonradan eklenen bir alan dosyada yoksa varsayılanla dosyaya eklenir (0 kalmaz) |
| `isim_duzeltme.csv` | **Ad düzeltme tablosu**: `Tur` (Lig/Takim) · `EA_Ad` · `Gercek_Ad` · `Ulke` — 45 lig + 112 kulüp satırı | Elle hazırlandı; ham dosyadan düzeltilmiş dosya bununla üretildi |
| `FC26_Oyuncular_Duzeltilmis.csv` | **EA kaynağı (kimlik dosyası).** Ham dosyanın aynı 16.228 satırı ve sütunları (ad, ülke, EA nitelikleri, ID **değişmedi**) + düzeltmeler ve türetilmiş sütunlar (137 sütun) | `csv-fm`'in girdisi; oyun artık bunu değil birleştirilmiş dosyayı okur |
| `FM2023_players.csv` · `FM 2023_limited.csv` | **FM23 verisi (Kaggle):** 91.672 oyuncu, 47 görünür + 13 gizli nitelik (1–20), UID, doğum tarihi, uyruk kodu; "limited" 8.452 oyuncu için ek olarak **CA/PA** ve tam uyruk adı (aynı veritabanı, UID ile birleşir) | Yalnızca `csv-fm` okur; depoya girmez (.gitignore), Data/ altında durur |
| `FC26_Oyuncular_FM.csv` | **Oyunun okuduğu dosya** (`SuperLig.Console csv-fm` üretir), **temiz FM20 biçimi, 87 sütun**: `Format`=FM20; kimlik (ID, Name, Age, Nation, Position, Alternative positions, ayak, Weak foot, Skill moves, Height, Weight, play style, Country, League, LeagueKey, Team, EA_Team, EA_League, TM_Value, TM_Name); `OVR` (**bizim hesap**), `EA_OVR` (bilgi), `Potansiyel`, `CA_Yildiz`, `PA_Yildiz`; **42 nitelik 1–20** (bizim adlarla: Acceleration … Throwing) ve **13 gizli nitelik 1–20**; bilgi sütunları `FM_UID`, `FM_Match` (exact/fuzzy/-), `FM_Age2023`, `FM_CA`, `FM_PA`, `FM_Shift`. EA'nın kart özetleri, alınmayan nitelikleri ve 1–99 sütunları yok | Unity kopyası `StreamingAssets/` altında; rapor `Data/FM_Birlestirme_Raporu.md`; OVR kalibrasyon tablosu `GameConfig.json`'a yazılır |

Düzeltilmiş dosyanın ham dosyadan farkları:

- `Team` ve `League` **gerçek adlarla** değiştirildi (isim_duzeltme.csv ile): 112 kulüp (Bergamo Calcio → Atalanta, AS Roma → Roma, Frankfurt → Eintracht Frankfurt, Athletic Club → Athletic Bilbao, Brighton → Brighton & Hove Albion…), 36 lig (Trendyol Süper Lig → Süper Lig, LALIGA EA SPORTS → La Liga, Serie A Enilive → Serie A, Ö. Bundesliga → Bundesliga…). EA'nın orijinal adları `EA_Team`, `EA_League` sütunlarında saklandı.
- `Country` eklendi: ligin ülkesi, İngilizce ("England", "Germany"; "South America" = Libertadores/Sudamericana kulüpleri).
- `LeagueKey` eklendi: `"Country - League"` biçiminde **tekil lig anahtarı** ("England - Premier League"). Gerekti çünkü aynı lig adı birden çok ülkede var ("Super League": Switzerland, China PR, Greece; "Bundesliga": Germany, Austria). Oyun ligleri ve kulüp id'lerini bu anahtarla kurar; aday ligler (`WorldSettings.CandidateLeagues`) bu anahtarlarla yazılır.
- (Eski EA düzeni — artık yalnızca kaynak.) Türetilmiş sütunlar (`SuperLig.Console csv-turet`): `Potansiyel`, `CA_Yildiz`, `PA_Yildiz`, `Tackling` (1–99), üretilen 6 kaleci niteliği (1–99, yalnızca kalecilerde dolu: `Aerial Reach`, `Communication`, `Eccentricity`, `One on Ones`, `Punching`, `Throwing`), FM'in 13 gizli niteliği (1–99: `Consistency`, `Important Matches`, `Injury Proneness`, `Versatility`, `Dirtiness`, `Adaptability`, `Ambition`, `Controversy`, `Loyalty`, `Pressure`, `Professionalism`, `Sportsmanship`, `Temperament`), 9 yer tutucu Mental niteliği (1–99, şimdilik 1: `Anticipation`, `Bravery`, `Concentration`, `Decisions`, `Determination`, `Flair`, `Leadership`, `Teamwork`, `Work Rate`), 42 adet `<nitelik>_20`, Transfermarkt eşleşmesi `TM_Value` (€) ve `TM_Name`. Alınmayan EA niteliklerinin (Shot Power, Volleys, Curve, Reactions, Interceptions, GK Diving) kaynak sütunları dosyada durur, oyun okumaz; `_20` sütunları yok.

#### Oyuncu modeli
- **32 saha niteliği + 10 kaleci niteliği = 42 ham nitelik — kaynak FM23 (karar, 2026-09-18).** Nitelik seti FM'in setidir; değerler **FM ölçeğinde 1–20** (CSV'de 1–20; oyun içinde 1–99 bant ortası 5v−2 saklanır ki gelişim ince adımlarla işlesin; ekranda 1–20). Yükleyici `Format` sütunundan FM20 biçimini tanır; eski EA düzeni (1–99) yedek olarak okunabilir. EA FC 26 yalnızca **kimlik** verir: ad, 2025-26 kulübü/ligi, yaş, boy/kilo, ayak, mevki + alternatifler, Transfermarkt değeri. Nitelikler `csv-fm` birleştirmesinden gelir (bkz. *FM23 birleştirmesi*): eşleşen 11.083 oyuncuda (%68) doğrudan FM23, eşleşmeyenlerde FM ölçeğine kalibre EA + regresyon. EA'da olup FM'de olmayanlar alınmadı (Shot Power, Volleys, Curve, Reactions, Interceptions, GK Diving). Gelişim/gerileme bunlar üzerinde işler; OVR bunlardan hesaplanır.
- FM → bizim adlar: **Off the Ball → Positioning**, **First Touch → Ball Control**, FM'in tek **Passing**'i → Short ve Long Passing (ikisi aynı değer; kalecide ekranda tek Passing satırı), **Positioning (FM) → GK Positioning**. FM'in Technique, Corners, Long Throws, Natural Fitness, Command of Area, Rushing Out alınmadı (ileride eklenebilir).
- **Kaleci ekleri (FM'den):** Aerial Reach, Communication, Eccentricity, One on Ones, Punching, Throwing — eşleşen kalecilerde FM23 değeri, eşleşmeyenlerde regresyon (eski EA'dan üretme formülü yalnızca CSV'de sütun yoksa yedek). Saha oyuncusunda 1–5 (FM'deki gibi düşük). **Kaleci OVR'ına girerler** (Reflexes 16, Handling 14, Positioning 12, One on Ones 10, Aerial Reach 9…).
- **FM'in 13 gizli niteliği** (ekranda hiç görünmez): eşleşenlerde FM23 değeri, eşleşmeyenlerde regresyon + seed'li gürültü (eski EA'dan üretme yalnızca yedek) — Consistency, Important Matches, Injury Proneness, Versatility, Dirtiness; kişilik: Adaptability, Ambition, Controversy, Loyalty, Pressure, Professionalism, Sportsmanship, Temperament.
- **Mental bloğu gerçek:** Anticipation, Bravery, Concentration, Decisions, Determination, Flair, Leadership, Teamwork, Work Rate — eşleşenlerde FM23, eşleşmeyenlerde regresyon (kalibre EA nitelikleri + yaş + boy + EA OVR + mevki grubu; R² 0,10–0,55, artık σ 1,8–3,2 basamak; gürültü deterministik). Yer tutucu dönemi bitti; **OVR'a girerler**.
- Mevkiler FC kodlarıyla (GK, RB, LB, CB, CDM, CM, CAM, RM, LM, RW, LW, ST, CF); AM (CAM) var. Alternatif mevkiler kullanılır.
- BASIC'teki D/O/H terk edildi.
- **OVR oyun içinde hesaplanır, EA'nın OVR'ı kullanılmaz** (karar): mevkiye göre ağırlıklı ortalama (FM'in anahtar nitelikleri, mental dahil; Ek A) → ham puan → **kalibrasyon tablosu** ile 0–99 OVR (kantil eşleme: 16.228 oyuncunun ham puan dağılımı EA'nın OVR dağılımına oturtuldu; `GameConfig.OvrCalibRaw/Ovr`, `csv-fm` üretir). Böylece bant eşikleri, yıldız tablosu, değer/maaş modeli, kura grupları aynı kaldı. `OvrAdjust` ≈ 0 (CSV'deki OVR aynı formülden yazılır). EA'nın OVR'ı `EA_OVR` sütununda bilgi olarak durur; grup bazında korelasyon 0,92–0,94; FM CA ile korelasyon olgunlarda 0,78.

Ham niteliklerin tam listesi (ekran adı; kod = dar sütun başlığı; blok = oyuncu sayfasındaki sütun; kaleciye Technical yerine Goalkeeping bloğu gösterilir, orada Short/Long Passing yerine tek **Passing** satırı vardır):

| # | Nitelik (ekranda) | Kod | EA kart kategorisi (bilgi) | Oyuncu sayfası bloğu | FM23 kodu (eşleşmeyende: EA sütunu kalibre) · CSV 1–20 sütunu |
|---|---|---|---|---|---|
| 1 | Acceleration | `Acc` | Pace | Physical | FM `Acc` (EA `Acceleration`) · `Acceleration_20` |
| 2 | Sprint Speed | `Spr` | Pace | Physical | FM `Pac` (EA `Sprint Speed`) · `Sprint Speed_20` |
| 3 | Positioning | `Pos` | Shooting | Mental | FM `OtB` (EA `Positioning`) · `Positioning_20` |
| 4 | Finishing | `Fin` | Shooting | Technical | FM `Fin` (EA `Finishing`) · `Finishing_20` |
| 5 | Long Shots | `LSh` | Shooting | Technical | FM `Lon` (EA `Long Shots`) · `Long Shots_20` |
| 6 | Penalties | `Pen` | Shooting | Technical | FM `Pen` (EA `Penalties`) · `Penalties_20` |
| 7 | Vision | `Vis` | Passing | Mental | FM `Vis` (EA `Vision`) · `Vision_20` |
| 8 | Crossing | `Cro` | Passing | Technical | FM `Cro` (EA `Crossing`) · `Crossing_20` |
| 9 | Free Kick Accuracy | `FK` | Passing | Technical | FM `Fre` (EA `Free Kick Accuracy`) · `Free Kick Accuracy_20` |
| 10 | Short Passing | `SPa` | Passing | Technical (kalecide Passing içinde) | FM `Pas` (EA `Short Passing`) · `Short Passing_20` |
| 11 | Long Passing | `LPa` | Passing | Technical (kalecide Passing içinde) | FM `Pas` (EA `Long Passing`) · `Long Passing_20` |
| 12 | Dribbling | `Dri` | Dribbling | Technical | FM `Dri` (EA `Dribbling`) · `Dribbling_20` |
| 13 | Agility | `Agi` | Dribbling | Physical | FM `Agi` (EA `Agility`) · `Agility_20` |
| 14 | Balance | `Bal` | Dribbling | Physical | FM `Bal` (EA `Balance`) · `Balance_20` |
| 15 | Ball Control | `BCt` | Dribbling | Technical | FM `Fir` (EA `Ball Control`) · `Ball Control_20` |
| 16 | Composure | `Com` | Dribbling | Mental | FM `Cmp` (EA `Composure`) · `Composure_20` |
| 17 | Heading | `Hea` | Defending | Technical | FM `Hea` (EA `Heading Accuracy`) · `Heading_20` |
| 18 | Marking | `Mar` | Defending | Technical | FM `Mar` (EA `Def Awareness`) · `Marking_20` |
| 19 | Tackling | `Tck` | Defending | Technical | FM `Tck` (EA `Standing Tackle` + Sliding, ortalama) · `Tackling_20` |
| 20 | Jumping | `Jum` | Physical | Physical | FM `Jum` (EA `Jumping`) · `Jumping_20` |
| 21 | Stamina | `Sta` | Physical | Physical | FM `Sta` (EA `Stamina`) · `Stamina_20` |
| 22 | Strength | `Str` | Physical | Physical | FM `Str` (EA `Strength`) · `Strength_20` |
| 23 | Aggression | `Agg` | Physical | Mental | FM `Agg` (EA `Aggression`) · `Aggression_20` |
| 24 | Anticipation | `Ant` | — (FM `Ant`; eşleşmeyende regresyon) | Mental | `Anticipation` · `Anticipation_20` |
| 25 | Bravery | `Bra` | — (FM `Bra`; eşleşmeyende regresyon) | Mental | `Bravery` · `Bravery_20` |
| 26 | Concentration | `Cnt` | — (FM `Cnt`; eşleşmeyende regresyon) | Mental | `Concentration` · `Concentration_20` |
| 27 | Decisions | `Dec` | — (FM `Dec`; eşleşmeyende regresyon) | Mental | `Decisions` · `Decisions_20` |
| 28 | Determination | `Det` | — (FM `Det`; eşleşmeyende regresyon) | Mental | `Determination` · `Determination_20` |
| 29 | Flair | `Fla` | — (FM `Fla`; eşleşmeyende regresyon) | Mental | `Flair` · `Flair_20` |
| 30 | Leadership | `Ldr` | — (FM `Ldr`; eşleşmeyende regresyon) | Mental | `Leadership` · `Leadership_20` |
| 31 | Teamwork | `Tea` | — (FM `Tea`; eşleşmeyende regresyon) | Mental | `Teamwork` · `Teamwork_20` |
| 32 | Work Rate | `Wor` | — (FM `Wor`; eşleşmeyende regresyon) | Mental | `Work Rate` · `Work Rate_20` |
| 33 | GK Handling | `Han` | Goalkeeping | Goalkeeping | FM `Han` (EA `GK Handling`) · `GK Handling_20` |
| 34 | GK Kicking | `Kic` | Goalkeeping | Goalkeeping | FM `Kic` (EA `GK Kicking`) · `GK Kicking_20` |
| 35 | GK Positioning | `GPo` | Goalkeeping | Goalkeeping | FM `Pos` (EA `GK Positioning`) · `GK Positioning_20` |
| 36 | GK Reflexes | `Ref` | Goalkeeping | Goalkeeping | FM `Ref` (EA `GK Reflexes`) · `GK Reflexes_20` |
| 37 | Aerial Reach | `Aer` | — (FM `Aer`; eşleşmeyende regresyon) | Goalkeeping | `Aerial Reach` · `Aerial Reach_20` |
| 38 | Communication | `Cmn` | — (FM `Com`; eşleşmeyende regresyon) | Goalkeeping | `Communication` · `Communication_20` |
| 39 | Eccentricity | `Ecc` | — (FM `Ecc`; eşleşmeyende regresyon) | Goalkeeping | `Eccentricity` · `Eccentricity_20` |
| 40 | One on Ones | `1v1` | — (FM `1v1`; eşleşmeyende regresyon) | Goalkeeping | `One on Ones` · `One on Ones_20` |
| 41 | Punching | `Pun` | — (FM `Pun`; eşleşmeyende regresyon) | Goalkeeping | `Punching` · `Punching_20` |
| 42 | Throwing | `Thr` | — (FM `Thr`; eşleşmeyende regresyon) | Goalkeeping | `Throwing` · `Throwing_20` |

#### FM23 birleştirmesi (karar, 2026-09-18) — `SuperLig.Console csv-fm`
- **Neden:** FM23 nitelikleri FM26'ya EA dönüşümünden çok daha yakın (Mbappé kafa 7 vs EA'dan 16; Çalhanoğlu tackling 11 vs 17). EA→1–20 dönüşümümüz sistematik şişkindi (+1,2…+3,9; Jumping +3,9, Strength +3,6); Balance'ın FM ile korelasyonu −0,06.
- **Eşleştirme:** ad normalize (aksan/büyük-küçük, PlayerSearch) + doğum yılı ±1 (EA yaşı 2025'ten) + uyruk (8 bin dosyadan öğrenilen tam ad ↔ 3 harfli kod eşlemesi) → **tam 10.594**; ikinci geçiş soyad + doğum yılı + uyruk (+ ad baş harfi) → **bulanık 489**; Transfermarkt adı ikinci anahtar ("Vini Jr." → Vinícius Júnior). Eşleşmeyen **5.145 (%32)**: ≤21 yaşta %59 (FM23'te yoklar: Yamal, Cubarsí, Mastantuono…), 30+'da %21. Bir FM oyuncusu bir EA oyuncusuna gider.
- **Eşleşen, 2023'te ≥ 26 yaş:** FM23'ün 42 görünür + 13 gizli niteliği doğrudan. **30+ veteran:** 2,5 yıl geçti — fiziksel nitelikler yaşa göre düşer (33+ −1, 35+ −2, 37+ −3); EA'nın bugünkü seviyesi daha düşükse fiziksel tam, diğerleri yarım o kadar iner (en çok −4).
- **Eşleşen genç (2023'te < 26):** FM profili (hangi nitelik güçlü/zayıf) korunur, **seviye** bugünkü kalibre EA seviyesine kaydırılır: mevki ağırlıklı ortalama farkı (EA'da olan 27 nitelik üzerinden) tüm görünür niteliklere eklenir (≤23 yaş tam, 24–25 yarım; −3…+6). 4.671 oyuncu, ortalama +0,4 (Wirtz +3, Yıldız +3, Bellingham +2). Gizli nitelikler kaydırılmaz.
- **Eşleşmeyen:** EA'nın 27 niteliği **kantil eşlemeyle** FM ölçeğine kalibre (mevki grubu × nitelik, 4.964 olgun eşleşen çiftten; dağılım FM'inkiyle aynı olur — örn. Jumping ort. 14,8 → 10,9). EA'da olmayan 9 mental + 6 kaleci eki + 13 gizli: eşleşen kümede öğrenilen **ridge regresyon** (kalibre 27 nitelik + yaş + yaş² + boy + EA OVR + genç×OVR + mevki grubu) + artık σ×0,7 deterministik gürültü.
- **OVR:** yeni formül (Ek A), ham puan → kantil eşlemeyle EA OVR dağılımına kalibre (58 düğüm, kuyruklar ince). Sonuç: gruplarda ortalama aynı (64,4–66,8), EA OVR ile korelasyon 0,92–0,94, FM CA ile olgunlarda 0,78; bant A (≥86) 65 → 71 oyuncu. İlk 15: Valverde 91, Vini Jr. 91, Mbappé 90, Haaland 90, Vitinha 90, Wirtz 90, Rice 90, Van Dijk 89, Bellingham 89, Donnarumma 89, Pedri 89, Courtois 89, Lewandowski 89, Saka 89, F. de Jong 89. Çalhanoğlu 86 → 78 (FM CA 153'e uygun).
- **Potansiyel:** FM PA bilinen 4.204 oyuncuda PA → OVR doğrusal eşlemeyle (OVR ≈ 35 + 0,294·CA; negatif PA kodları orta değerle: −10→185, −95→175, −9→165, −85→155, −8→145…; en az OVR, en çok 96); diğerlerinde eski üretici (yaşa göre büyüme).
- **Bilinen sınırlar (sonra):** FM23'te olmayan genç yıldızların mentali regresyondan (Cubarsí Ant 10 / Dec 10 → OVR 82 → 76); FM26'ya göre toplu ±1 ayarı; ad çakışmalarında doğum yılı ayırt eder ("Rodri" 2 kişi → doğru olan).
- Rapor: `Data/FM_Birlestirme_Raporu.md` (eşleşme, kalibrasyon, regresyon R², OVR dağılımı, 20 örnek). Araç yeniden koşulursa aynı sonuç (deterministik).

#### Üretilen kaleci nitelikleri (FM'den — YEDEK, yalnızca CSV'de sütun yoksa)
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
- Renk, üç sabit sınıf (geçiş yok): **16–20 parlak yeşil** (#6EDE6E), **10–15 açık sarı** (#FDD673 — Tulga'nın seçtiği ton, karar 2026-09-21; önce #EFF33B → #E7A31E → #E0C060 → #FBBB1A denendi, oturmadı), **1–9 kırmızı** (#DC4533); sayı ve değer çubuğu aynı renkte (çubuk saydam).
- CSV'de her niteliğimiz için `<ad>_20` sütunu (42 adet; Tackling için ayrıca 1–99 `Tackling` sütunu; üretilen kaleci nitelikleri saha oyuncusunda boş) bilgi amaçlı durur; oyun 1–99 sütunlarından çevirir.

#### Yetenek yıldızları (CA / PA)
- OVR gizli kalır ama FM'deki gibi **1–5 yıldız** (yarım adım) gösterilir: CA (mevcut) ve PA (potansiyel). Ölçek **mutlak** (kulübe/lige göre değil). **Karar (2026-09-19): hiçbir yerde ½★ yok** — en düşük yıldız 1★ (`StarRating.Min`); aralıkların alt sınırı da 1★.
- **Kalibrasyon 4 (karar 2026-09-21):** eşik tablosu, 4'er OVR'lık eşit basamaklar, her eşik yarım yıldız ekler: `<62: 1 · 62: 1½ · 66: 2 · 70: 2½ · 74: 3 · 78: 3½ · 82: 4 · 86: 4½ · 90+: 5`. Gerekçe: eski ölçekte (`<68: 1 · 68: 1½ · 72: 2 · 75: 2½ · 78: 3 · 81: 3½ · 84: 4 · 87: 4½ · 90+: 5`) ligin alt kademe kulüpleri (Rio Ave, NAC Breda: kadro OVR 60–70) baştan sona 1★ görünüyordu — "Portekiz 1. liginde bu kadar zayıf takım olmaz"; 16 gerçek kulübün 429 oyuncusunun 100'ü 1★ idi, şimdi 28. Tepe aynı: 5★ yine yalnızca OVR ≥ 90 (7 oyuncu), Haaland 5★. Eşikler `StarRating.Thresholds`; değişince `csv-fm` ile CSV'deki bilgi amaçlı CA/PA sütunları yenilenir (oyun bu sütunları okumaz, OVR'dan hesaplar).
- Dağılım (7 aday lig, 3.388 oyuncu; yeni ölçek): CA 1★ 227 · 1½★ 358 · 2★ 602 · 2½★ 848 · 3★ 657 · 3½★ 462 · 4★ 172 · 4½★ 55 · 5★ 7; PA 5★ 18, 4½★ 106. Süper Lig'in 16 gerçek kulübünde (429 oyuncu): CA 1★ 28 · 1½★ 45 · 2★ 61 · 2½★ 74 · 3★ 88 · 3½★ 75 · 4★ 45 · 4½★ 9 · 5★ 4. Draft hedefleri (OVR 75–85) 3–4★.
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
- Araç: `SuperLig.Console csv-fm [EA.csv] [FM2023_players.csv] ["FM 2023_limited.csv"] [hedef.csv]` — FM23 birleştirmesi (yukarıda), oyunun okuduğu `FC26_Oyuncular_FM.csv`'yi ve raporu üretir, OVR kalibrasyonunu GameConfig.json'a yazar. `SuperLig.Console csv-turet [kaynak.csv] [hedef.csv]` (eski yol, yedek) — türetilmiş tüm sütunları yazar (Potansiyel, CA/PA yıldızı, Tackling, 6 üretilen kaleci niteliği, 13 gizli nitelik, 9 yer tutucu Mental niteliği, 42 adet `_20`; alınmayan EA niteliklerinin eski `_20` sütunlarını siler; sabit seed 2026; mevcut potansiyel ve kaleci değerlerini korur, boşları doldurur). Günlükte "Potansiyel" bölümü kaynağı (CSV / üretim) ve örnek tabloyu yazar.

#### Piyasa değeri (bonservis)
- Para birimi €. Oyun başında hesaplanır, CSV'ye yazılmaz (katsayılar `GameConfig.json`'da; değişince yeniden yüklemek yeter). Ekranda: Squad'da **VALUE** sütunu, All Players'ta Transfer Value, oyuncu sayfasında sözleşme kartı.
- **Gerçek veri önce:** oyun CSV'sindeki `TM_Value` (Transfermarkt, Haziran 2026) olan oyuncu o değeri alır (× `ValueScale`), üstüne **oyuncu başına deterministik esneme payı ±%6** (`ValueDataJitterPct`; karar 2026-09-21: TM'nin kaba basamakları yüzünden bir sürü oyuncu tam €1,5M idi — şimdi €1,42M · €1,44M · €1,53M gibi dağılır; 16.228 oyuncuda 1.258 farklı değer). Eşleştirme: ad + doğum yılı (EA yaşı ± 1) + kulüp; 16.228 oyuncunun **10.186**'sı eşleşti — 7 aday ligde 3.293 / 3.388 (%97). Eşleşmeyenler (Çin, Suudi, MLS, Arjantin… Transfermarkt setinde olmayan ligler) formülle.
- **Formül** (Transfermarkt'a en küçük kareler ile kalibre; tipik hata ×1,65): `Değer = €2,3M × 1,24^(OVR − 70) × yaş × mevki × (1 ± %10 gürültü) × ValueScale`. Yaş çarpanı (25 = 1,00): 17–18 ×4,0 · 19 ×2,85 · 20 ×2,45 · 21 ×1,95 · 22 ×1,55 · 23 ×1,35 · 24 ×1,20 · 26 ×0,89 · 27 ×0,78 · 28 ×0,66 · 29 ×0,56 · 30 ×0,44 · 31 ×0,34 · 32 ×0,27 · 33 ×0,21 · 34 ×0,14 · 35 ×0,11 · 36 ×0,08 · 37+ ×0,06 (gençlerdeki potansiyel primi bu tabloda). Mevki çarpanı: GK 1,00 · CB 1,37 · bek 1,27 · DM/CM 1,33 · AM 1,28 · RM/LM 1,22 · kanat 1,33 · ST 1,47. Yuvarlama = bonservis adımı `Money.RoundFee`: <€10M €10K · <€100M €100K · üstü €0,5M (karar: eski €50K/€100K/€0,5M yuvarlama değerleri kabalaştırıyordu). Gürültü oyuncu id'sine bağlı deterministik.
- Ölçek: 25 yaş orta saha için OVR 60 €0,3M · 65 €0,8M · 70 €2,3M · 75 €6,7M · 80 €20M · 85 €58M · 88 €110M · 90 €170M. Havuz: 9.629 oyuncu ≤ €1M, 13 oyuncu > €100M (Haaland, Yamal €200M; Mbappé €180M).
- **Bütçeye etkisi (açık nokta):** €500M'nin varsayılan %86,5'i (€432,5M; maaşlar da bu kasadan) ile 25 kişilik kadro ortalama OVR ~78–79 olur (OVR 78 kadro ≈ €300M, OVR 80 ≈ €480M) — kuradaki kulüplerin Best11'i 78–84; 750M döneminde ~78–80 idi. Zorluk `ValueScale` ile (0,5 → her şey yarı fiyat) ya da başlangıç bütçesiyle ayarlanır; oynayınca karar.
- Sezon içinde değer formülle güncellenir (OVR/yaş değiştikçe; TM değerli oyuncular da zamanla formüle kayar) — gelişim motoruyla birlikte.
- Maaş ayrı model (OVR bazlı, listelerde **yıllık**; bkz. Kararlar › oyun başı bütçe dağılımı). Maaşlar transfer bütçesiyle **aynı kasadan** ödenir.

#### Oyun günlüğü
- `SuperLig.log` (proje kökü / exe yanı), her çalıştırmada sıfırlanır. **İlke (karar 2026-09-22):** dünya kurulurken ve draft'ta yapılan **her rastgele seçim ve sonucu** başlık başlık, isim isim günlüğe yazılır — "kod ne yaptı, neden?" sorusu dosyadan yanıtlanabilmeli.
- Dünya kurulumu bölümleri: ayarlar (seed, eşikler) · veri özeti (ligler; kaleci nitelikleri, potansiyel, gizli nitelikler, piyasa değeri — TM ±%6 esneme ve yuvarlama notuyla —, yıldız dağılımı) · **kamu bilgisi** (yeni: bant A yıldızlarının tam tablosu — sıra, kulüp, değer, bilgi derecesi full/good/fair/vague ve çarpan; draft havuzunun bant × bilgi × mevki dağılımı) · güç grupları (tam tablo) · kura (torba + her deneme + sonuç + 16 kulübün yıldız dağılımı + AI U21 kadroları isim isim) · insan koltukları · fikstür (38 hafta + insan–insan maçları) · takvim · oyun akışı.
- Draft bölümleri: her koltuk için **scout listesi üretimi** alt başlığı (karışım yüzdeleri ve çapalar, bant × bilgi tablosu — kaç tam / good / fair / vague, ort. OVR, kaleci, Σ değer —, bant A'nın tam adı-derecesi, B/C/D için mevki kotaları GK/D/M/F, havuz büyüklüğü ve **rastgele seçilen oyuncular** isim isim) · her **istek listesi ekleme/çıkarma** satırı (ad, mevki, OVR, yaş, bant, bilgi, değer + maaş; ön seçim / önceki turdan onaylı; reddedilen istekler nedeniyle) · her tur **gönderilen liste** alt başlığı (özet: bant, bilgi, kaleci, ön seçim/onaylı, Σ değer + maaş / kasa, aşım; tablo: her oyuncu mevki, yaş, OVR, bant, bilgi, değer, maaş, kulüp, kaynak) · açık artırma (çakışanlar bant/bilgi ile, kredi kararları, her teklif/pas, satış/vazgeçme) · liste turları · imza (her imza bant/bilgi ile; kulüp başına özet ve düşenler) · kapanış (ikameler, takviye, insan U21).
- Komutlar: genel `komut (koltuk n)` satırı oyuncu **adıyla** (kimlik değil); **reddedilen her komut** nedeniyle (`→ REDDEDİLDİ: …`). Liste ekle/çıkar ve imza seçimi komutları genel satır yerine kendi ayrıntılı satırını yazar (iki kez görünmesin).
- Sonraki her hesap (maç, transfer, moral, finans) kendi bölümüyle buraya yazılır.

### İnsan takımları — oyun başı bütçe dağılımı
Oyunun **en başında** (draft'tan önce) her menajer, herkese eşit verilen **toplam başlangıç bütçesini** (**€500M** — toplantı kararı 2026-09-21; önce 750M/900M; para birimi €) beş slider ile dağıtır: en üstte **Transfer budget** (tek kasa: bonservisler **ve** oyuncu maaşları sezon boyunca buradan ödenir), altında dört kalem; her slider birbirinden bağımsız, kendi alt–üst sınırında ve **kalan para elverdiği kadar** oynar (para bitince durur, diğerleri yerinden oynamaz); dağıtılmayan kalan onayda transfer bütçesine eklenir. Nakit rezervi ve ayrı maaş fonu yok (denendi, vazgeçildi: iki zarf arası aktarım hesabı oyunu gereksiz karmaşıklaştırıyordu). Toplam, slider adımı ve kalem yüzdeleri **`GameConfig.json`** dosyasında (Data/ ve Unity StreamingAssets/; yoksa varsayılanlarla yazılır). Karar sezonluk; sonraki sezon başında yeniden dağıtılır. Menajerler sırayla karar verir (test: aynı ekranda; ağda aynı anda, onaya kadar gizli).

| Kalem | Ne alır | Alt–üst sınır (toplantı kararı 2026-09-21, € ve toplamın %'si; vars.) | Etkisi |
|---|---|---|---|
| **Tesisler** | Antrenman tesisi seviyesi (1–5) | **€10M – €30M** (%2–6; vars. €20M) | Gelişim hızı çarpanı, sakatlık riski (−), kondisyon toparlama; her sezon bakım gideri |
| **Scouting** | Scout seviyesi 1–5 (tüm oyun) | **€5M – €20M** (%1–4; vars. €12,5M) | Draft listesinin kalitesi (B/C/D karışımı), tanınmayan oyuncuda CA/PA/nitelik aralıklarının genişliği, ileride scout raporu hızı |
| **Coaching** | Coach kalitesi | **€10M – €25M** (%2–5; vars. €17,5M) | Antrenman verimi |
| **U21 (altyapı)** | U21 kadrosunun **seviyesi** | **€5M – €30M** (%1–6; vars. €17,5M) | Draft kapanışında otomatik kurulan 25 kişilik U21 kadrosunun seviyesi (payın alt sınırı → CA ~1⅓★, üst sınırı → ~1¾★; bkz. U21 bölümü); gençlerin maaşı bu bütçeden |
| **Transfer budget** (en üstte) | Bonservis + maaşlar (tek kasa) | ≥ %10 (vars. 86,5 = €432,5M) | Draft'ta istek listesi ve açık artırma; sezon içi transferler; kadronun maaşları her ay buradan ödenir |

**Toplantı kararı (2026-09-21):** toplam **€500M**, kalemler € olarak verildi (tesis 10–30M, scout 5–20M, coach 10–25M, U21 5–30M) ve 500M'nin yüzdesi olarak kodlandı (%2–6 / %1–4 / %2–5 / %1–6; varsayılanlar orta nokta 4 / 2,5 / 3,5 / 3,5 = %13,5 → transfer kasası %86,5 = €432,5M; dört kalem en çok %21 → transfer ≥ €395M). Kurulum ekranında her slider'ın altında yalnızca **alt–üst sınır** ("€10M – €30M (2% – 6%)", 13 px; karar 2026-09-21: kalem açıklamaları kaldırıldı, satırın ipucunda duruyor). Önceki adımlar: sınırlar daraltıldı (önce tesis %5–25, scout %2–15, coach %2–15, U21 %10–20; toplam €900M; sonra €750M ile %5–15 / %1–5 / %2–5 / %5–10): scouting'e toplamın %15'ine kadar para gömmek anlamsız büyüklükteydi (€135M) — artık scout seviyesi 5 için %5 (€37,5M) yeter, dört kalemin toplamı en çok %35 olabilir, transfer kasası her durumda ≥ €487,5M kalır. Varsayılanlar (10 + 3 + 3 + 7 = %23) transfer kasasını %77'de bırakır. U21 payı sonradan %10–15'ten **%5–10**'a çekildi (25 kişilik U21 için %10 = €75M yeterli; oyundaki tek karşılığı akademi seviyesi). Scout seviyesi (1–5) ve draft listesi karışımı yine `ScoutMinPct → ScoutDefaultPct → ScoutMaxPct` üzerinden hesaplanır (alt sınır → seviye 1 / en zayıf B-C-D karışımı, varsayılan → seviye 3 / standart, üst sınır → seviye 5 / en iyi); mutlak € tutarı hiçbir yerde kullanılmaz, yüzdeler değişince oyuncu kalitesi ve bilgi aralıkları otomatik uyar.

**Stad genişleme** bu sezon yok (anlamlı bulunmadı); sonraki sezonlarda bütçe kalemi olarak eklenebilir. **Assistant manager** bütçede değil — ayrıca seçilecek. Slider davranışı: adım €0,5M; her slider kendi sınırında durur; dört kalemin toplamı transfer bütçesini alt sınırının altına düşüremez (slider durur); altta **yığılmış renkli çubuk** (dört kalem kendi renginde, dağıtılmayan gri, transfer yeşil en sonda) ve **TRANSFER BUDGET: €X (+ dağıtılmayan)** canlı; sınır ihlalinde hata mesajı, onay kapalı. "Onayla" sonrası sıra: staff atanır → draft → U21 seçimi.

**Tek kasa (sezon içi hesap):** Tesis/scout/coach/U21 sezon başında kasadan çıkar (yatırım); kalan **transfer bütçesi = kasa**. Bonservis ödendi → kasa −X. Maaşlar her ay → kasa −(kadronun yıllık maaş toplamı/12). Gelirler (bilet, kombine, forma, sponsor — sonra) kasaya girer. **Her imzada tek şart:** bonservis + oyuncunun sezon sonuna kadarki maaşı (yıllık × kalan ay/12) ≤ kasa − mevcut kadronun sezon sonuna kadarki maaş taahhüdü. Böylece kasa hiçbir zaman maaşları ödeyemeyecek duruma düşmez; ayrı fon, zarf ve aktarım yok. Sezon sonu artan para yeni sezon bütçesine katılır.

**Maaş modeli (ilk taslak, `GameConfig`):** yıllık brüt = €500K × 1,22^(OVR − 70) ± %8 (deterministik), alt sınır €100K; OVR bazlı (yaşlının değeri düşer, maaşı düşmez). 60 → €0,07M · 65 → €0,18M · 70 → €0,5M · 75 → €1,35M · 80 → €3,65M · 85 → €9,9M · 88 → €18M · 90 → €27M/yıl (Haaland/Salah gerçekte ~€21–23M — tutuyor). Sözleşme yıllık yazılır, ödeme aylık; ekranda da **yıllık** ("€3.65M p/a") — draft ve arama listelerinde **WAGE P/A** sütunu, oyuncu sayfasında yıllık + parantez içinde haftalık. İstek panelinde "Fees €X + wages €Y p/a = €Z · of transfer budget €T · left €L". Home'daki Finance widget'ı WAGE BILL (kadro yıllık toplamı) gösterir.

Açık noktalar bu bölüm için: kredi; kalem sınırlarının kesin yüzdeleri; tesis/scout/coach seviye eşikleri (€ → seviye); U21 değer formülü; sözleşme süresi/imza parası/primler (maaş modeli şimdilik tek rakam); sonraki sezonlarda stad genişleme ve yeniden dağıtım.

### İnsan takımları — kuruluş draft'ı
- Herkese eşit toplam bütçe; draft'ta bonservisler **ve** ilk yılın maaşları **transfer bütçesinden** (dağıtılmayan kalan, tek kasa) karşılanır. **Kredi (toplantı kararı 2026-09-21, kodlandı):** her menajer toplam başlangıç bütçesinin en çok **%10'u** (€50M; `LoanMaxPct`) kadar kredi alabilir — **her açık artırmadan önce** sorulur (aşağıda "Açık artırma öncesi ara sayfa"), kalan limit kadar, kasaya anında girer (`Club.Loan`). **Faiz aylık %5** (`LoanInterestMonthlyPct`; şimdilik) — anapara üzerinden her ay **aylık giderlere yazılacak** (finans sistemi gelince — **unutma**; şimdilik yalnızca gösteriliyor: kredi sayfasında, kutuya yazarken canlı, Finance widget'ında "interest €1.5M/month"). Geri ödeme de finans sistemiyle.
- **Draft iki adımdır.** **1) Ön seçim (own picks):** scout listesi gelmeden önce her menajer tüm havuzda **arama** yapıp en çok **`DraftPrePicks` = 10** oyuncuyu listesine alır (daha az ya da hiç de olabilir); bu adımda kısıt yok. **SUBMIT PICKS** deyince scout listesi üretilir. **2) Scout listesi:** aşağıdaki gibi; ön seçimler listeden **çıkarılır**, yerlerine **aynı banttan** başka oyuncu gelir (A bandı zaten herkese tam verildiğinden A'daki ön seçimin yeri B/C/D karışımına eklenir). Ön seçimler istek listesinde kalır; menajer listeyi **yalnızca scout listesinden** ekleyerek tamamlar. Ön seçimle alınan oyuncunun verisi **kısmi kalır (karar)**: listeye eklemek veri açmaz, yalnızca imza açar.
- **Sunulan liste:** her menajere scout'ları **`DraftListSize` = 250** oyuncu sunar (`GameConfig.json`). Bantlar (OVR): **A ≥ 86 · B 75–85 · C 70–74 · D 60–69**. **Bant A herkese tam verilir** (65 oyuncu — en iyiler herkesin listesinde, haksızlık olmasın); kalan 185 yer B/C/D bantlarına **scout bütçesine göre** paylaştırılır — üç çapa arasında doğrusal ara değer (kademe yok, slider sürekli): scout %2 → B/C/D **25/35/40**, %5 (standart) → **34/33/33**, %15 → **55/30/15**; %3,5 ayıran ikisinin ortasını alır. Her bantta mevki dengesi (GK %10 · D %35 · M %35 · F %20), seed'li rastgele (koltuğa göre farklı). U21 listesindekiler (≤ 21 yaş, OVR < 70) draft listesine girmez; lig kulüplerinin oyuncuları girer (ikame kuralı).
- **İstek listesi:** ön seçimler + scout listesinden eklenenler, toplam **en az 20 en çok 30** oyuncu (ön seçimler dahil). 2. adımda liste dışından ekleme yok (eski "5 wildcard" hakkı ön seçime dönüştü). En az **2 kaleci**. **Bütçe engel değil:** istek listesinin toplam değeri + toplam yıllık maaşı transfer bütçesini aşabilir (kaç oyuncuyla anlaşılacağı belli değil — çekişmeliler açık artırmada kaybedilebilir); ekranda kırmızı **OVER BUDGET by €X** uyarısı görünür. Bütçe kontrolü **çözümde** yapılır: sırayla imzalanır, para yetmeyince kalan hedefler düşer (fiyat = piyasa değeri, maaş = maaş modeli; ilk sezonun maaşı peşinen ayrılmış sayılır). Gönderilince değiştirilemez; Continue listesi gönderilmemiş menajere kapalıdır.
- **Oyuncu bilgisi (scouting) — karar:** her oyuncunun **herkese aynı görünen bir tanınırlık derecesi** vardır (bütçeden bağımsız, oyuncu + seed ile deterministik). **Bant A yıldızlarının (OVR ≥ 86, ~65–71 oyuncu) en ünlü 30'u (OVR sırası) herkese tam; kalan yıldızlar seed'e göre karışık sırayla 15 good / 10 fair / gerisi vague** (karar 2026-09-22: "en ünlü 65'in hepsi tam çok fazla" — `KnowBandAFull/Good/Fair` = 30/15/10, herkese aynı; eskiden bandın tamamı tamdı) **+ bant dışının %11'i herkese tam** (`KnowPublicPct=11`; karar 2026-09-20: 20 oyuncu good'dan tama kaydırıldı) — 250'lik listede ≈ **65 full** (ölçüm: full 65 · good 74 · fair 78 · vague 34); gerisi **full ile partial arası**: paylar **%34 good** (dar: CA ±½★, nitelik ±1–2) / **%40 fair** (CA ±½–1★, nitelik ±2–3) / **%15 vague** (en geniş: CA ±1★, nitelik ±3–4, PA +½★) (`KnowGoodPct`, `KnowFairPct`; kalan vague) — 250'lik listede ≈ 62 good, 72 fair, 26 vague (ölçüm: 93 / 61 / 74 / 23); belirsizlik çarpanı bandın içinde doğrusal **0,25–0,45 / 0,45–0,75 / 0,75–1** (`KnowMinFactor`), aralık genişliği = çarpan × azami genişlik. **Nitelik başına sapma (karar):** nitelikler **4 genişlik sınıfında** — **1 = kesin** (tek değer), 2 = dar (azaminin %30'u), 3 = orta (%65), 4 = azami; draft'ta azami 4 basamak → 0 / 1 / 3 / 4. Oyuncunun temel sınıfı bilgi düzeyinden: **good → 2, fair → 3, vague → 4**; her nitelik ondan **−2/−1/0/+1/+2 sınıf** sapar, paylar **%10 / %15 / %50 / %15 / %10** (`KnowAttrSpread`); 1–4 dışına düşen pay sınır sınıfa eklenir → good oyuncuda niteliklerin **%25'i kesin** / %50 dar / %15 orta / %10 geniş; fair: %10 kesin / %15 dar / %50 orta / %25 geniş; vague: %10 dar / %15 orta / %75 geniş. Nitelik + oyuncu + seed ile deterministik, herkese aynı (ölçüldü: good %25/50/14/10, fair %10/15/51/25, vague %0/10/15/76). CA/PA aralığı oyuncu sınıfına göre tek değer. Oyuncu sayfasında açıklama paragrafı yok; bilgi düzeyi COACH SUMMARY kartında yıldızların sağında **renkli rozet** ("SCOUTING · GOOD": full yeşil, good açık yeşil, fair sarı, vague kırmızı; üzerine gelince aralık açıklaması) — kurallar bu dokümanda. Aynı oyuncu her menajere aynı derecede ve aynı aralıkta görünür. **Kulüp bilgisi:** kendi kadrosu + imzalananlar (`Club.KnownPlayerIds`; ileride scout raporları) tam. Kısmi görünüm: CA yıldız aralığı, PA'ya ek pay, oyuncu sayfasında nitelik aralığı ("11–15", kesin değerle aynı font; çubuk alt sınıra kadar dolu). **Azami genişlik:** draft boyunca herkese aynı (sabit seviye `KnowDraftLevel` = 3: CA 1★, PA +½★, nitelik 4 basamak — bütçe adaleti, belirsizlik abartısız); **oyun başlayınca** (draft kapandı) kulübün **scout seviyesi 1–5** geçer (`Club.ScoutLevel`, sürekli; scout bütçesi %2 → 1, %15 → 5): CA **1,5★ → 0,5★**, PA **+1★ → 0**, nitelik **5 → 3 basamak** (`GameConfig.Know*`; seviye 3 = 4, draft ile aynı) — çok scout bütçesi ayıran sezon boyunca daha net görür, ileride scout raporu hızı/kalitesi de buna bağlı. Karar (2026-09-20): ilk değer 6 → 2 idi; seviye 5'te vague/fair/good hepsi 1–2 basamağa iniyor, sınıflar ayırt edilemiyordu — şimdi seviye 5'te vague 3 / fair 2 / good 1, seviye 1'de 5 / 3 / 2. Listeye eklemek veri açmaz; **imza** açar. Tam tanımadan almak menajerin riski. **Sezon bilgi modeli (karar, 2026-09-20):** draft kapanınca scout'ların sunduğu 250'lik liste kulübün **scout listesi** olur (`Club.ScoutedPlayerIds`; kayıt sürümü 5, eski kayıtta draft listesinden kurulur) ve sezon boyunca **aynı derecede** görünür (good good kalır; yalnızca aralık genişlikleri kulübün scout seviyesine göre daralır). **Listede olmayan herkes vague** — bant A yıldızı da olsa, rakip lig kulübünün kadrosunda ya da aramada da (kamu payı sezon içinde geçmez; vague bandında oyuncu + seed ile deterministik çarpan) — ve **scout bütçesinden bağımsız**: aralıkları sabit draft genişliğinde (seviye 3: CA 1★, PA +½★, nitelik 4 basamak), kulübün scout seviyesi yalnızca listedekileri daraltır (karar: bütçe farkı aralıkta değil, ileride scout raporlarının hızında/sayısında olacak). **Scout görevi (karar, kodlandı):** tam bilinmeyen bir oyuncunun sayfasında, POTENTIAL ABILITY satırının sağında **iki düğme** (karar: üçüncü "1 ay" düğmesi yıldızları boğuyordu, kaldırıldı) — **SCOUT 1 WEEK** (bir basamak, en çok **good**'a çıkarır, tam bilgi vermez; oyuncu zaten good ise gösterilmez) ve **SCOUT UNTIL FULL** (düğmede fiyat ve süre yazmaz — karar: ikisi de onay penceresinde ve ipucunda; tam rapor; ücret kalan basamağa göre vague €250K · fair €200K · good €150K — `ScoutFullFeeBase` 100K + `ScoutFullFeePerStep` 50K × kalan; **süre bilinmezliğe göre** vague **~2 ay** · fair **~1 ay** · good **~2 hafta** (`ScoutFullDaysVague/Fair/Good` 60 / 30 / 14), gerçek süre **± 1 hafta** rastgele (`ScoutFullDaysJitter` 7; oyuncu+gün+seed ile deterministik) — ekranda ve onay penceresinde yalnızca yaklaşık süre ("about 2 months — give or take a week"), görev sürerken **kartta "SCOUTING…"** — COACH SUMMARY rozeti maviye döner (ipucunda rapor ne zaman) ve PA satırında "Scouting… · full report in about a month" / "due any day now", kesin gün yazmaz; 1 haftalık görevde kalan gün kesin). Karar: 1 hafta tam rapor vermesin, tam bilgi ayrı ve pahalı olsun (`ScoutWeekDays/Fee`). Ücret kasadan (transfer bütçesi) hemen düşer, `Club.ScoutingSpent`'e yazılır (**finans defteri gelince gider kalemi — unutma**; aynı deftere **kredi faizi** aylık %5 de girecek); scout'lar zaten kendi bütçeleriyle arka planda çalıştığı için bu öncelikli görev ücretidir. Vade gelince (gün ilerledikçe) rapor: **hafta/ay → bilgi 1/2 basamak yükselir** (vague → fair → good; good'da durur), **tam görev → full** (her değer kesin; `KnownPlayerIds`). Kısmi rapor `Club.ScoutReports`'ta (oyuncu → düzey), oyuncunun görünen düzeyi = max(liste derecesi, rapor); rapor oyuncuyu **kamu listesine sokmaz** (yoksa bir haftalık görev bant A yıldızını tam açardı). Düğmeye basınca FM'deki gibi **onay penceresi** (`UIShell.Confirm`, genel: başlık · soru · açıklama · Yes/No, Esc ya da dışarı tık = No): "Ask the scouting pool to scout X for a week / until he is fully scouted?" + tek kısa satır: **ücret ve kasa** ("Costs €10K from your cash (you have €…)") + ne zaman ne gelecek ("Report in 7 days: one step better") — gerekçe paragrafı kaldırıldı (karar 2026-09-21: çok uzundu). Aynı oyuncuya süren görev varsa düğmeler yerine "Scout assigned · report in N days"; gelen kutusuna "Scout report: X — now known as GOOD" haberi. Draft sürerken kapalı. Kayıt sürümü 7. Ölçüm: Saliba (vague) 1 hafta → fair; Güler (vague) 1 hafta + 1 hafta → good; Gabriel (vague) tam görev → 61 gün sonra (60 ± 7) full; kasa −€280K. Listeyi **Scouting** sayfası gösterir (kendi kadromuz hariç; ad / mevki sınıfı / bilgi derecesi filtreleri, sütun sıralaması, INFO sütunu).
- **Arama:** üst şeritte her zaman bir arama kutusu (ad, Enter → sonuç sayfası: mevki, yaş, CA/PA aralığı, değer, kulüp, INFO full/partial). Arama motoru (`PlayerSearch`): aksan ve büyük/küçük harf duyarsız ("mbappe" → Mbappé, "gundogan" → Gündoğan, ı/i eş), boşlukla ayrılan her parça adın herhangi bir yerinde geçmeli ("kyl mba"), sıralama isabet (kelime başı/tam eşleşme) → değer; normalize adlar bir kez hesaplanır. Draft sayfasındaki arama kutusu yazarken listeyi yerinde yeniler (odak kaybolmaz). Konsol: `SuperLig.Console ara "kyl mba"`. Draft 1. adımında sonuçlardan + ADD ile ön seçim eklenir (eklemek veriyi açmaz) (Draft sayfasının kendi arama kutusu da aynı işi görür); 2. adımda yalnızca scout listesindekiler eklenebilir (düğme "not on list"); draft bitince genel arama (transfer için).
- Ekran: Draft sayfası (menüde yalnızca draft açıkken), **tek tablo**: seçilen oyuncular tablonun **en üstünde sabit** durur, altına 1. adımda arama sonuçları, 2. adımda scout listesinin kalanı gelir (iki grup kendi içinde sıralanır). 1. adım "STEP 1: YOUR OWN PICKS" (bulunanlar kısmi bilgiyle; imzaya kadar açılmaz): arama kutusu (en az 2 harf, yazarken yerinde yenilenir; 2. adımda ve sonraki turlarda da var ama **yalnızca 250'lik scout listesinin içinde** arar — karar 2026-09-21) + mevki filtresi + **fiyat aralığı** filtresi (ALL PRICES · €M min / max kutuları, boş = sınırsız) + **yaş aralığı** filtresi (ALL AGES · Age min / max, aynı davranış); 2. adımda arama kutusu yok (scout listesi geldi), mevki/fiyat/yaş/bant filtresi ve sütun sıralaması var. SOURCE sütunu: ✱ own pick / ✓ picked / search / scouts; her satırda + ADD / − REMOVE, ad → oyuncu sayfası. **OVR bantları oyuncuya gösterilmez** (OVR gizli); bant filtresi ve BAND sütunu test döneminde açık (`GameBootstrap.devShowBands`, sürüm öncesi kapatılacak); sağda yalnızca özet paneli (sayı, ön seçim sayısı, kaleci, bonservis + yıllık maaş toplamı / transfer bütçesi ve kalan, mevki dağılımı) ve SUBMIT — satırlar sağda tekrar gösterilmez. Draft açılınca ilk sayfa Draft'tır; üst şeritteki CONTINUE düğmesi adıma göre "DRAFT: SUBMIT YOUR PICKS" / "SUBMIT YOUR DRAFT LIST" yazar ve gönderilmeden gün ilerlemez.
- **Çözüm sırası (karar):** herkes listesini gönderince **1) çakışanlar açık artırmayla temizlenir → 2) listeler yeniden açılır (aşağıda) → 3) yeni çakışanlar açık artırmaya → … çakışma olmayan tura kadar (3., 4. tur olabilir) → kalanlar için doğrudan imza** (toplantı kararı 2026-09-21; önce pazarlıktı — menajer istediği oyuncuya teklif yapar, istediği sayıda anlaşırdı; pazarlık ekranı ve kuralları kodda duruyor, `DraftDirectSigning = false` ile geri gelir, ileride transfer sisteminde kullanılacak). Seçilen oyuncular gerçek kulüplerinden çıkar; kulüp ligdeyse yerine **eşdeğer** oyuncu konur (güç korunur), lig dışı kulüpler ikame almaz.
- **Açık artırma öncesi ara sayfa (toplantı kararı 2026-09-21, kodlandı — `AuctionPrepPage`, `DraftStage.AuctionPrep`):** listeler gelip çakışma varsa açık artırma hemen başlamaz: "AUCTION AHEAD — ROUND n" sayfası çakışan oyuncuları (sıra, oyuncu, mevki, yaş, uyruk, değer, maaş, kimler istiyor; ★ benim listemde) gösterir ve sağda **kredi sorusu** — kasa, limit €50M, alınan, kalan; tutar kutusu (€M) + 25% / 50% / MAX düğmeleri; **TAKE THE LOAN** ya da **NO LOAN — CONTINUE**. Her menajer **tek tek** yanıtlar (sıcak koltukta yanıtlayınca sıradakine devir; üst düğme "AUCTION: ANSWER THE LOAN QUESTION"), herkes yanıtlayınca açık artırma açılır. Her açık artırmada (2., 3. tur) yeniden sorulur, limit toplamdır. Limit dolduysa yalnızca CONTINUE. Home'daki Finance widget'ında "Loan taken". Kayıt sürümü 12. Ölçüm: 60M denemesi red (limit 50M), 30M alındı → kasa €462,5M; 2. açık artırmada kalan 20M.
- **Açık artırma (kodlandı):** ≥ 2 listede olan oyuncular **tek tek, değere göre sırayla** kürsüye çıkar ("AUCTION · PLAYER k OF N"). **Açık usul, sıralı:** o oyuncuyla ilgilenen menajerler koltuk sırasıyla hamle yapar (ilk söz adalet için oyuncudan oyuncuya dönüşümlü); sırası gelen ya **RAISE** (en az güncel teklif + değerin **%1**'i — `AuctionMinRaisePct`; karar 2026-09-21: %2 → %1, en az bir bonservis adımı 10K/100K/500K (`Money.FeeStep`; eskiden €0,5M slider adımıydı: değerler 10K'ya inince MIN düğmesi 3.09M'i 3.0M'e yuvarlayıp "yetersiz teklif" diyordu); ilk teklif = piyasa değeri; MIN / +5% / +10% kısayolları kutuyu doldurur, teklif 10K'ya yuvarlanır) ya **PASS** (kesin). Beraberlik yok. Lider hamle yapmaz. Lider dışında aktif kalmayınca **satılır**: kazanan kendi teklifini öder (bonservis kasadan düşer, oyuncu kadroya geçer, herkesin listesinden silinir). **Kimse teklif vermezse vazgeçilmiş sayılır**: oyuncu tüm listelerden çıkar (pazarlığa gitmez). Bütçe: teklif + oyuncunun yıllık maaşı transfer bütçesini aşamaz. Ekran: kürsüdeki oyuncu kartı (CA/PA, değer, maaş, güncel teklif, lider, teklif geçmişi, teklif verenler: leads/passed/to bid), altında sıra tablosu (★ = listemde; sonuçlar), sağda bütçe. Sıcak koltukta her hamleden sonra devir perdesiyle sıradaki menajere geçilir; sonuçlar gelen kutusuna.
- **Liste turları (toplantı kararı 2026-09-21, kodlandı — `DraftState.ListRound`, tavan `GameConfig.DraftListRoundsMax = 10`):** her açık artırmadan sonra herkesin listesi **yeniden açılır** — açık artırmada kaybettiklerinin yerine ya da plan değiştiği için — ve bu **çakışma olmayan tura kadar** sürer: herkes gönderdiğinde çakışan yoksa imzaya geçilir (3., 4. tur olabilir; listeyi değiştirmeden göndermek serbest, kimse değiştirmezse çakışma çıkmaz ve biter). Draft sayfası "ROUND 2: ADD MORE FROM YOUR SCOUTING LIST": üstte **onaylı liste** (1. turdan çakışmasız kalanlar, `DraftSeatState.Confirmed`; bilgi amaçlı — karar: bu turda da **add/remove serbest**, vazgeçilebilir; çıkarılan oyuncuyu başka menajer alabilir), altında scout listesinin kalanı (**açık artırmada satılanlar** `DraftState.SoldPlayerIds` ve bir insan kulübüne gidenler **hariç**; başka menajerin onaylı oyuncusu eklenebilir → çakışma → açık artırma). Kurallar: liste en çok 30, toplam (liste + kadrodaki açık artırma kazançları) en az 20, en az 2 kaleci. Herkes gönderince **çakışanlar yeniden açık artırmaya** (aynı mekanizma) ve liste yine açılır; çakışma yoksa imza. Kaleci ve en az 20 sayımında kadrodaki açık artırma kazançları da sayılır. Kayıt sürümü 11. Ölçüm: koltuk 0 satılanı ekleyemedi, bir onaylıyı çıkardı, koltuk 1'in Alisson'unu istedi → 2. açık artırma → Yeşilköy €15,3M → 3. tur (değişiklik yok, çakışma yok) → imza.
- **Doğrudan imza (toplantı kararı 2026-09-21, kodlandı — `SigningPage`, `GameConfig.DraftDirectSigning = true`):** açık artırmadan sonra pazarlık YOK. Menajerin listesinde kalan oyuncular (hiçbiri başka menajerde değil) tabloda; her satırda kulübün **açılış fiyatı** ve menajerin **açılış maaşı** (pazarlıktaki "THEIR TERMS" ile aynı deterministik rakamlar: değerin %90–115'i, model maaşın %90–120'si — take it or leave it), **+ SIGN / − REMOVE** (başta herkes seçili gelir; menajer istemediklerini çıkarır) ve **CONTRACT** açılır listesi (**1–5 yıl**, varsayılan 3; oyuncu hiç itiraz etmez — `DraftContractMin/Max/DefaultYears`). Sağ panel: seçili / gereken, imza sonrası kadro, kaleci sayısı, bonservis + ilk yıl maaşı çubuğu, engeller, **SIGN N PLAYERS**. Kurallar (`GameSession.SigningProblems`): kadro **en az `DraftSignMin` = 20** olsun (açık artırma kazançları sayılır; liste yetmiyorsa listenin tamamı; **kasa yetmiyorsa en ucuzdan başlayarak sığan en çok oyuncu** — liste evresinde bütçe aşımı serbest olduğundan menajer kilitlenmesin), en az 2 kaleci (varsa), **Σ bonservis + Σ ilk yıl maaşı ≤ transfer bütçesi**. SUBMIT → hepsi birden imzalanır (bonservis kasadan, maaş ve sözleşme bitişi oyuncuya: `Player.ContractUntil` = yıl + süre, Haziran; oyuncu sayfasında "contract until June 2029"), seçilmeyenler düşer; herkes gönderince kapanış. Açık artırma kazançları varsayılan süreyle (3 yıl) sözleşme alır. Sıcak koltukta gönderince sıradaki menajere devir. Kayıt sürümü 10. Ölçüm: koltuk 0 listede 24, kasa €142,8M → en ucuz 14 sığdı, 14 imza, kadro 17; koltuk 1 21 → 14 imza (Alisson 1 yıl → 2027, Oblak 5 yıl → 2031).
- **Pazarlık (kodlandı; şu an KAPALI — doğrudan imza yerine geçti, ileride transfer sisteminde):** açık artırmadan sonra her menajerin listesinde kalan oyuncular (hepsi tek listede). **Açılış şartları görünür (karar):** konuşma açılınca kulüp fiyatını, oyuncunun menajeri maaşını masaya koyar (kompakt "THEIR TERMS" satırı: etiket + CLUB "asking €6.5M" / PLAYER "wants €15.25M p/a" çipleri, cümle yok; USE TERMS ile kutulara alınır) — açılış fiyatı oyuncu+kulüp+seed ile deterministik rastgele: bonservis değerin **%90–115**'i, maaş model maaşın **%90–120**'si (`NegFeeAsk*`, `NegWageAsk*`); piyasa değeri kulübün fiyatı DEĞİLDİR, sadece bilgi. Şartı karşılayan teklif o tarafça **her zaman** kabul edilir; bir taraf "evet" dedikten sonra fiyatını yükseltmez. Menajer **bonservis** (kulübe) + **yıllık maaş** (oyuncuya) teklif eder; yanıt anında: **kabul** (imza: bonservis kasadan, anlaşılan maaş sözleşmeye), **karşı teklif** (kulübün istediği bonservis / oyuncunun istediği maaş; USE COUNTER ile alınır) ya da **masadan kalkma**. Gizli olan: ne kadar aşağı inecekleri, sabır türü, şans. **İki taraf da diretir (karar):** düşük teklife "ortada buluşmak" için inmezler — teklifin beklentinin altında kaldığı (absürt olmayan) her turda taraf aynı rakamı tekrarlar: menajer **~%70**, kulüp **~%25** olasılıkla (`NegPlayerHoldPct` / `NegClubHoldPct`; çip "won't budge — €X", menajerde cümle sonu "The agent is not moving an inch."; karar: kulüp 70 ve 40 ile denendi, sabrı olmayan kulüp duvar gibi görünüyordu — "hiç / çok az pazarlık yapıyor"), kalan turlarda yumuşar: menajer **%2**, kulüp **%4** (`NegSoftenPct` / `NegClubSoftenPct`), **en az bir adım** (bonservis `Money.FeeStep`: <€10M 10K · <€100M 100K · üstü €0,5M — karar: bütçe slider'ının €0,5M adımı €1,5M'lik oyuncuda pazarlığı imkânsız kılıyordu; maaş 10K/50K) ve **hiçbir zaman açılış beklentisinin tabanının altına inmez** (menajer ~%90, kulüp ~%85) (`NegPlayerFloorPct` 90 / `NegClubFloorPct` 85; taban model maaşa/değere değil, o pazarlığın kendi açılış rakamına bağlı — `Negotiation.OpenWageAsk` / `OpenFeeAsk`). **Tam %70 / %90 değil (karar):** her pazarlıkta oyuncu+kulüp+seed ile deterministik **± 5** sapma çekilir (`NegHoldSpreadPct`, `NegFloorSpreadPct` → diretme %65–75, taban %85–95; `Negotiation.PlayerHoldPct/ClubHoldPct/PlayerFloorPct/ClubFloorPct`, kayıt sürümü 9; eski kayıtta taban = o anki beklenti, yüzdeler varsayılan). Tabana gelen taraf bunu söyler: çip **"final price — €X"** / **"final — €X p/a"** (artık inmez; gizli olan taban değil, tabana ne zaman gelineceği). Sabır 3–5 tur sürdüğünden pratikte menajerin beklentisi ya hiç kıpırdamaz ya bir-iki kez iner; kulüple sınırsız tur pazarlık edilebilir, çoğu turda biraz iner, tabanda durur — beklentinin altında imza atmanın asıl yolu şanslı kabuldür. Ölçüm: Oblak (açılış €15.8M, kulüp %23 diretme, taban %87): €15.8M · €15.2M · €14.6M · €14M · €13.8M · final price (açılışın %87'si, değerin %98'i). **Şanslı kabul:** beklentinin altındaki ama absürt olmayan teklifi taraf yine de kabul edebilir — şans teklif beklentideyken **%20** (`NegLuckPct`; 15'ten yükseltildi — "arada sırada az düşük teklif de geçsin"), absürt eşiğine doğru doğrusal olarak sıfıra iner (ör. beklentinin %5 altı ≈ %17, %10 altı ≈ %13, her turda yeniden atılır); kabul eden tarafın beklentisi teklife iner (bir kez "evet" dedi mi geri almaz). **Sabır yalnızca oyuncunun menajerinde (karar):** kulübün sabrı yoktur — istemediği bonservisi reddeder, kendi fiyatını tekrarlar (diretir ya da %2 yumuşar; **absürt bonservise** (beklentinin %70 altı) o tur yumuşamaz, "won't even discuss"), menajer kulüple istediği kadar tur pazarlık edebilir. Menajerin sabrı **görünür bir puandır** (`Negotiation.Mood`, 0–100; kartta sağ üstte "MANAGER'S PATIENCE" çubuğu: yeşil > 50, turuncu > 25, kırmızı; CALM / UNEASY / FUMING / GONE): **maaşın beklentinin altında kaldığı** her turda **100 / sabır türü** düşer (sabır türü 2–5 tur, oyuncu başına gizli rastgele, `NegPatience*`); maaş beklentiden uzaksa absürt eşiğine doğru **2 kata kadar** daha hızlı; önceki tura göre iyileşmeyen maaş (**ısrar**) **%50** ek ceza (`NegInsistPenaltyPct`); Maaş anlaşıldıysa sabır düşmez. Puan sıfırlanınca menajer dönmemek üzere gider. **Absürt maaş** (beklentinin **%70**'inin altı, `NegInsultPct`) → menajer masadan kalkar, dönmemek üzere (`Club.RefusedPlayerIds`) — **2. turdan itibaren**. **İlk teklif ne olursa olsun konuşmayı bitirmez (karar):** 1. turda menajer masada kalır; sabır puanı 1. tur sonunda en az **25** kalır (`NegFirstRoundMoodMin`), absürt maaşta beklentisi yumuşamaz ("won't even discuss"), şanslı kabul yok ve uyarı gelir ("furious — one more offer like that and he is gone"); 2. turda yine absürt ya da sabrı bitiren teklif → gider. Kısıt: bonservis + ilk yıl maaşı ≤ transfer bütçesi. **Ekran:** maaş kutusunda eksiz sayı 100 ve üstüyse BİN sayılır ("300" → €300K, "1.2" → €1,2M; bonservis kutusunda eksiz = milyon); teklif satırı tek satır (Fee · Wage · TOTAL · USE TERMS/COUNTER · SEND OFFER · DROP), altında açıklama satırı yok (kurallar kutu ipuçlarında) ki alttaki hedef listesine yer kalsın; **kart yüksekliği her durumda aynı (karar, 3. düzenleme):** yanıt paneli **iki sabit satır** (76 px): 1) durum etiketi + renkli cümle (açılışta cümle yok, çipler bu satırda), 2) kulüp/oyuncu çipleri + sağda tur bilgisi ("Round 1 · your last offer … = …" / "… is in your squad."; açılışta yalnızca bilgi); altında **32 px tek şerit**: açıkken teklif satırı, kapanınca sağda NEXT TARGET. Açılış, karşı teklif, anlaşma, kopma, vazgeçme — hepsi aynı boy; alttaki liste hiç zıplamaz (önceki iki deneme: sabit-boy sonuç şeridi çok yer tutuyordu; şeridi kaldırınca da THEIR TERMS → COUNTER-OFFER geçişinde panel bir satır büyüyordu); teklif kutularının yanında anlık **TOTAL** (bonservis + ilk yıl maaşı; imza sonrası kalan; bütçeyi aşarsa kırmızı ve SEND OFFER kapalı; kutu sabit genişlikte — değer değişince düğmeler kıpırdamaz); yanıt paneli: durum etiketi (COUNTER-OFFER sarı / DEAL AGREED yeşil / TALKS OVER kırmızı) + oyuncuya göre değişen renkli cümle + **kulüp** ve **oyuncu** çipleri (kabul yeşil ✓ / istek sarı / kalktı kırmızı; "takes €24M — under their price!" gibi şanslı kabul vurgusu). Menajer istediği kadar imzalar, DROP ile vazgeçer, **FINISH NEGOTIATIONS** ile evreyi kapatır (kalanlar düşer). Sıcak koltukta üst şerit düğmesiyle sıradaki menajere devir.
- **Kapanış (kodlandı, `SquadFiller`):** herkes bitirince iki adım, yalnızca ligdeki AI kulüpleri için (insan kulüpleri kadrolarını kendileri kurar; serbest oyuncular havuza girmez, insanlara kalır):
  - **İkame (karar):** lig kulübünden alınan her oyuncunun yerine, lig dışı bir kulüpten, **aynı mevkiden ve nitelik profili ona en benzer** oyuncu konur. Benzerlik = 42 niteliğin FM ölçeğinde **ağırlıklı RMS uzaklığı**: mevkinin OVR ağırlığındaki nitelikler daha ağır (w = 1 + ağırlık/2; ağırlığı 20 olan nitelik 11 kat), diğer görünür nitelikler 1 (kalecide kaleci + mental + fizik; saha oyuncusunda kaleci nitelikleri hariç hepsi). Puan = uzaklık + 0,6·|ΔOVR| + 0,15·|Δyaş|; önce OVR ±3 / yaş ±6 ve aynı ana mevki, bulunamazsa alternatif mevkisi o olan → aynı sınıf → ±6/±10 → sınırsız. Tipik uzaklık 1,5–2,5 (Haaland → Isak/Osimhen, Rodri → Zubimendi/Tchouaméni). Kimseye satılmamış, lig dışı kulüpler ikame almaz. Konsol: `SuperLig.Console benzer <ad>` en yakın 6 adayı listeler.
  - **Takviye (karar):** kadrosu **25**'in (`TargetSquadSize`) altında kalan lig kulüpleri lig dışı kulüplerden tamamlanır: eksik mevki **şablona** göre seçilir (3 GK · 4 CB · 2 RB · 2 LB · 2 CDM · 3 CM · 2 CAM · 4 kanat RM/LM/RW/LW · 3 ST; en büyük açığı olan sınıf, sınıf içinde en az kapsanan mevki — ana mevki 2, alternatif 1 puan; veride CF ana mevki olarak yok, ST alınır), seviye = kulübün **yedek seviyesi** (OVR sıralı kadroda 12.–22. oyuncuların ortalaması; küçük kadroda ortalama −2), aday OVR'ı buna en yakın (önce ±3, sonra ±6), 20–32 yaş tercih, ana mevkisi tutan önce. Günlükte kulüp başına gelenler.
  - Draft kapanır (Resolved), gelen kutusuna özet (imzalar, harcama, kadro; 18'in altındaysa uyarı) + **basın haberi** ("Clubs move quickly to replace your signings": sizin aldığınız oyuncuların yerine kim geldi; takviye toplamı), gün ilerleyebilir. Draft transferleri `Draft.Transfers`'ta (`ReplacementId` ile).

### İnsan takımları — U21 / altyapı
- U21 oyuncuları **gerçek havuzdan** alınır (yaş ≤ 21, **OVR < 70** — Yamal 89, Neves/Doué 85, Gavi 83, Cubarsí 82, Güler 81 gibi hazır yıldızlar bu listeye girmez, onlar draft'ın konusu; havuzda 2.528 aday).
- **Kuruluş (karar, kodlandı — `YouthAcademy`):** menajer seçmez; draft kapanışında (ikame ve takviyeden sonra) her insan kulübüne **`U21SquadSize` = 25** genç **otomatik** kurulur, **her mevkiye** (A takımı takviyesiyle aynı şablon: 3 GK · 4 CB · 2 RB · 2 LB · 2 CDM · 3 CM · 2 CAM · 4 kanat · 3 ST; sınıf içinde en az kapsanan mevki önce; ana mevkisi tutan tercih, yoksa alternatif). **Rastgele ama bütçeye bağlı:** seviye L = U21 bütçesi payının %5 → %10 arasındaki konumu (0–1); hedef ortalama OVR = `U21SquadOvrLow` + L·(`U21SquadOvrHigh` − Low) = **62 → 65** (yıldız ölçeği 4 ile; havuz OVR 58–69 = 1★–2★; eski ölçekte 68 → 71 / 63–74 idi — yıldız hedefi aynı: en az 1★, en çok 2★, ortalama ~1½★; ölçüm %3,5 → 1,58★, %6 → 1,64★), oyuncu başına hedef ±3 (`U21SquadOvrSpread`) rastgele. **Potansiyel kotası (karar):** ilk sürümde neredeyse herkes 4–5★ potansiyel gösteriyordu; şimdi her genç için **gösterilen PA aralığının üst ucuna** (beyazlar dahil) göre üç bant var — yüksek ≥ 4★ (`U21PaHighStar`), orta 2½–3½★ (`U21PaMidStar`–), düşük altı — ve kadro **kesin sayılarla** kurulur: yüksek bant payı %8 → %16, düşük %25 → %10 (U21 payı alt → üst sınır; `U21PaHighPctLo/Hi`, `U21PaLowPctLo/Hi`), orta kalan; 25 gençte yüksek 2 → 4, düşük 6 → 2, orta 17–19. Bantlar slotlara karışık dağıtılır, her slotta istenen banttaki aday tercih edilir (bant dışı aday ağır ceza; bulunamazsa en yakın bant). **Yıldız kararı:** U21 kadrosunda CA **en az 1★, en çok 2★, ortalama ~1½★** → havuz OVR aralığı `U21SquadOvrMin`–`U21SquadOvrMax` = **63–74** (ilk deneme 60–65 hep ½–1★ çıktı, zayıf bulundu). Bu aralık `U21MaxOvr` (70, draft dışı bırakma eşiği) ile bağımsızdır: 70–74 arası gençler draft listelerinde de kalır; draft'ta alınmayanlar akademiye gelebilir. Ölçüm (3 seed): pay %5 (alt sınır) → ortalama OVR ~68, CA ~1,3★ (1–2★), gerçek PA ort. ~2,5★, gösterilen üst uç ≥4★ 2 / orta 17 / düşük 6; %10 (üst sınır) → ~70,5, CA ~1,6★, PA ort. ~2,9★, ≥4★ 4 / orta 19 / düşük 2; varsayılan %7 ≈ CA 1,4★, ≥4★ 3. Havuz: lig dışı kulüplerin yaş ≤ 21, OVR 63–74 oyuncuları (~750; serbestler hariç; kaynak kulüpler lig dışı olduğundan ikame yok); bir mevkiye ana havuzda aday kalmazsa **yedek havuz** OVR 53–62 (en yakın OVR seçilir; kaleci kıt: ~30 genç kaleci var, 18 kulüp × 3 gerekir); menajerler sırayla çeker, aynı oyuncu iki kulübe gitmez. Seed ile deterministik. Neden U21 bütçesi (scout değil): scout payı zaten draft listesini ve bilgi kesinliğini belirliyor; U21 payının oyundaki tek karşılığı bu kadro.
- **AI lig kulüpleri de U21 alır (karar):** **dünya kurulurken** (karar 2026-09-22: eskiden draft kapanışında insanlardan sonra kuruluyordu — draft boyunca kulüp sayfalarında U21 yoktu, "AI takımların U21'i gitmiş?"; havuz binlerce genç olduğu için insanların önce seçme avantajı önemsiz; insan kulüplerinin U21'i yine draft kapanışında, kalan havuzdan), güçlüden zayıfa (Best11 sırası): seviye L = Best11 OVR'ının **74 → 84** arasındaki konumu (`U21AiBest11Lo/Hi`; Real Madrid 86,9 → 1,00, Leverkusen 80,3 → 0,63, Hoffenheim 76,5 → 0,25, NAC Breda 68,6 → 0), kadro **25 → 30** (`U21AiSizeMin/Max`, seviyeyle doğrusal), OVR hedefi ve potansiyel kotası insanlarla aynı eşleme. Ölçüm (seed 2026): Real Madrid 30 genç, ort. OVR 70,7 / CA 1,7★; Arsenal 69,6; Milan–Juve–United ~67,8; Leverkusen–Benfica–West Ham ~66; Leeds–Hoffenheim–Elche–HSV ~64,5; Utrecht–Guimarães–Breda ~64 (1★). Havuz üst ucu (70–74: ~130 genç) sıralamada üstteki kulüplere gider, alttakiler doğal olarak zayıf kalır. Toplam ~480 genç lig kulüplerine dağılır. AI'nin U21'i puan tablosundan açılan kulüp sayfasında **U21** sekmesinde görünür.
- **Model:** gençler `Club.YouthPlayerIds` listesinde — A takımından **ayrı**: Best11, kadro sayısı (25 hedefi), maaş faturası ve transfer kasasına girmez (maaşları U21 bütçesinden sayılır; ayrıca hesap yok). Kendi gençlerimiz tam bilgiyle görünür. Kayıt sürümü 4. Ekran: Squad › **U21** sekmesi (All Players sütunları; başka kulübün sayfasında yalnızca U21'i varsa), gelen kutusuna "U21 academy formed" (yaş aralığı, pay, en parlak 3 genç). Terfi/satış ve U21 maçları transfer ve maç sistemiyle.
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
- **Açılış ekranı:** oyun açılınca tam ekran koyu katman; ekranda süzülüp kenardan seken toplar (12 adet, beyaz küre + koyu beşgenler, dönerek), ortada **SÜPER LİG** yazısı küçükten büyüğe **yavaşça** büyür (6 sn), altında FOOTBALL MANAGER, sonra **"by Tulga Yaran"** (büyük) ve altında küçük **CONTRIBUTORS** başlığıyla Mehmet Atay · Tunç Badur · Günhan Kantar (karar 2026-09-21; soru işaretleri kaldırıldı) belirir; dünya bu sırada arka planda kurulur ("PREPARING THE WORLD…"), hazır olunca yanıp sönen **PRESS ANY KEY**; tuş ya da tık → katman solar, oyun açılır. Müzik `StreamingAssets/start.mp3` (yoksa sessiz; **şimdilik kapalı** — `GameBootstrap.introMusicOn`, Inspector'dan açılır; not: sahnede kayıtlı değer kod varsayılanını ezer, koddan açmak gerekirse alan yeniden adlandırılır) — açılıştan sonra **kurulum ekranları boyunca çalmaya devam eder**, oyun (kabuk) açılınca söner. Geliştirme için `GameBootstrap.skipIntro`.
- **Oyun başı kurulum akışı** (açılıştan sonra, kabuktan önce): 1) **Kaç menajer?** (1 · 2 · 3 · 4 — seçilince dünya arka planda kurulur) → 2) her menajer için sırayla **kimlik**: menajer adı, kulüp adı, kısa ad (3 harf, otomatik; rozet önizlemesi), birincil/ikincil renk (14'lük palet), stad adı (isteğe bağlı) → **bütçe dağılımı** (5 slider: en üstte transfer bütçesi — tek kasa, bonservis + maaş; altında tesis, scouting, coaching, U21; alt–üst sınırlı; renkli yığılmış çubuk; sınır ihlalinde slider durur, hata mesajı) → 3) "Preparing the world…" → kabuk, devir perdesiyle 1. menajerden başlar. Kulüp renkleri üst şeritteki rozette görünür. Geliştirme için `GameBootstrap.skipSetup` (+ `devHumanCount`).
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
- [x] Bant A bilgisi (2026-09-22): en ünlü 30 tam, kalan yıldızlar 15 good / 10 fair / gerisi vague (herkese aynı).
- [x] Yıldız ölçeği 4 (2026-09-21): <62 → 1★ … 90+ → 5★, 4'er basamak — alt kademe lig kulüpleri artık 1½–2½★; U21 havuzu 58–69'a kaydı (yıldız hedefi aynı).
- [x] Kredi (toplantı kararı 2026-09-21): en çok %10 (€50M), her açık artırma öncesi ara sayfada tek tek sorulur; faiz aylık %5 — aylık giderlere yazılacak (finans sistemi; unutma), geri ödeme de orada.
- [x] Draft 2. adım ve sonraki turlarda ad araması (yalnızca scout listesi içinde).
- [x] Liste turları (toplantı kararı 2026-09-21): her açık artırmadan sonra listeler yeniden açılır (onaylılar da serbest, satılanlar hariç), çakışanlar yeniden açık artırmaya — çakışma olmayan tura kadar; sonra imza.
- [x] Doğrudan imza (toplantı kararı 2026-09-21): pazarlık yerine listeden açılış şartlarıyla imza, sözleşme yılı menajerden (1–5), en az 20 (bütçe/liste sığdığı kadar), Σ ücret + maaş ≤ kasa; pazarlık kodu kapalı duruyor.
- [x] Pazarlık (kapalı): beklenti aralıkları %90–115 / %90–120; sabır yalnızca oyuncu menajerinde (tür 2–5, görünür puan 100, uzak maaşta 2×, ısrarda +%50), kulüp kalkmaz sadece fiyatını tekrarlar; şanslı kabul en çok %20, absürt eşiği %70 (ilk turda kalkmaz; sabır en az 25 kalır), iki taraf da diretir (menajer ~%70 / %2 / taban %90, kulüp ~%25 / %4 / taban %85; en az bir adım; tabanda "final price"; pazarlık başına ±5 sapma; bonservis adımı 10K/100K/0,5M) (hepsi GameConfig; oynanarak ayarlanacak).
- [ ] Kadrosu 18'in altında kalan menajer: sezon başına kadar serbest oyuncu / transfer penceresi; yönetim otomatik doldursun mu?
- [x] İkame oyuncu: aynı mevki + nitelik profili en benzer (ağırlıklı RMS; OVR ±3, yaş ±6 tercih), lig dışı kulüpten alınır (üretilmez). Kadro < 25 lig kulüpleri şablona göre yedek seviyesinde tamamlanır (`SquadFiller`).
- [x] Ön seçim en çok 10 (scout listesinden önce, arama ile) + scout listesinden tamamlama; toplam 20–30; bütçe aşımı listede serbest (uyarı), çözümde kesilir (tek kasa).
- [x] Ön seçimler (arama ile eklenenler) **kısmi kalır**; hiçbir oyuncunun verisi listeye eklenince açılmaz — yalnızca **anlaşma sağlanınca (imza)** açılır. (`DraftPrePickFullInfo` ayarı kaldırıldı.)
- [x] Bilgi herkese eşit ve dereceli (karar): bant A + %11 herkese full (250'de ~90); kalan %34 good / %40 fair / %15 vague, draft'ta sabit seviye 3; sezonda scout listesi (draft'ın 250'si) aynı derecede, liste dışı herkes vague; bütçe farkı (scout seviyesi) oyun başlayınca (GameConfig `KnowPublic*`, `KnowMinFactor`, `KnowDraftLevel`; oynanarak ayarlanacak).
- [x] 16 AI kulübün oyuncuları da sunulan listede/aramada çıkar (ikame kuralı bunun için); kadroları puan tablosundan görülebilir.

### U21 / altyapı
- [x] Gerçek havuzdan, yaş ≤ 21, OVR < 70; draft kapanışında **otomatik** 25 kişilik U21 kadrosu, her mevkiye, seviye U21 bütçesi payına göre (CA 1★–2★, ortalama ~1½★; OVR 62 → 65, havuz 58–69 — yıldız ölçeği 4; `YouthAcademy`). Menajerin kendi seçmesi ve genç değer formülü **vazgeçildi** (bütçe payı seviyeyi belirler).
- [x] Havuz: yalnızca lig dışı kulüpler (ikame gerekmez).
- [ ] Terfi (U21 → A takımı), satış, U21 maçları/ligi; sezon içi gelişim (potansiyele doğru, tesis/coach etkisi).
- [ ] Potansiyel üretimi: yaş + OVR'dan aralık (örn. 18 yaş 62 OVR → 70-85), seed'li; bilinen wonderkid'lere bonus?
- [ ] Sonraki sezonlar: yeni 16-17 yaş üretimi (regen) havuza eklenir mi?

### Oyuncu değerlendirme (OVR gizli)
- [x] OVR gösterilmez; menajer nitelikleri okur.
- [x] 42 ham nitelik görünür (32 saha + 10 kaleci), FM ölçeği 1–20; EA'nın 6 özeti gösterilmez.
- [ ] Ham niteliklerin ekran kodları (Acc, Spr, Fin, SPa…) ve oyuncu sayfasındaki Technical/Mental/Physical gruplaması — gözden geçirilecek (adlar EA'nın İngilizce adları); maç motoru için kendi özet nitelikleri (örn. hücum/savunma/fizik endeksi) tanımlanacak mı?
- [x] Kadro ekranında CA/PA yıldızı gösterilir (eşik tablosu Veri bölümünde). Ölçek mutlak (kendi kadrosuna göre görece değil); oynayınca yeniden bakılır.
- [ ] Potansiyel: FM PA bilinenlerde PA→OVR eşlemesi, diğerlerinde yaşa göre büyüme aralıkları (ilk taslak, üst sınır 94/96) — oynayıp ayarlanacak (değişince `csv-fm` ile CSV yenilenir).
- [ ] FM23 birleştirmesi ince ayar: FM26'ya göre toplu ±1; FM23'te olmayan genç yıldızlar (Yamal, Cubarsí…) için mental/OVR elle düzeltme listesi; OVR mevki ağırlıkları oynanarak.
- [x] OVR bizim formülümüz (FM nitelikleri + mental, kalibre); EA OVR kullanılmaz.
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
- [x] **Kayıt = tam kayıt** (karar: seed'den yeniden kurma yok; CSV/GameConfig değişse de kayıt aynı kalır). Biçim **ikili + gzip**, uzantı `.slsave` (düz metin değil): başlık ("SLSV", sürüm, zaman, açıklama) + ayarlar, takvim ve olaylar, tüm kulüpler (kimlik, bütçe, kasa, kadro, tanınan/red listeleri, ilk 11), tüm oyuncular (42 nitelik, 13 gizli, kulüp, potansiyel, PA aralığı, değer, maaş, sezon durumu, istatistikler), fikstür, draft'ın tamamı (listeler, açık artırma, pazarlıklar, transferler), oturum (koltuklar, gelen kutuları, sıcak koltuk). ~1,3 MB, yazma <1 sn, okuma ~0,2 sn. Test dönemi: üst şeritte SAVE / LOAD (her an; `quicksave.slsave`, Unity persistentDataPath), kurulum ekranında "LOAD SAVED GAME" (altında kaydın özeti). Sürüm numarası artınca eski dosyalar için okuma dallanır (sürüm 2: pazarlıkta sabır puanı + taraf satırları; sürüm 1 kayıtlarda sabır tur sayısından türetilir; sürüm 3: KnownPlayerIds scout listesini içermez — eski kayıt yüklenirken kadro dışı kayıtlar temizlenir; sürüm 4: kulüp başına U21 kadrosu `YouthPlayerIds`).
- [x] Oyuncu sayısı **1–4** (oyun başında sorulur; 1 = tek kişilik, çevrimdışı). Lobby dolunca başlar.
- [x] **Test dönemi — sıcak koltuk:** ağ yazılana kadar menajerler **aynı ekranda sırayla** oynar: sıradaki menajer kendi kulübünü görür, Continue deyince araya **devir perdesi** girer (kulüp rozeti/rengi, "X — it's your turn", tarih; tuşla kalkar) ve sıra sonrakine geçer; herkes Continue deyince gün ilerler, sıra ilk menajere döner. Draft'ta: son liste gönderilince evre ilerler ve perde otomatik gelir — açık artırma varsa sırası kimdeyse ona, açık artırma atlandıysa (çakışma yok) **koltuk sırasına göre ilk bitirmemiş menajere** (yoksa son gönderen kendi pazarlığına kalıyordu); açık artırma hamlesinden sonra sıradaki menajere; pazarlığı bitirince sıradaki bitirmemişe. Ağ gelince bu akış aynı komutlarla (ContinueCommand, koltuk numarası) çalışmaya devam eder.
- [ ] Continue beklerken kim hazır göstergesi (evet). AFK için zorla ilerletme: yok (herkes bekler).
- [ ] Host'un da kendi Unity istemcisi var (host = sunucu + oyuncu, ayrı sunucu programı yok).

- [ ] Potansiyel üretimi: gerçek oyuncular için de (veri setinde yok) — yaş + OVR'dan.

### Finans
- [x] Herkes eşit başlar; gelirler reklam + stad + kombine + haftalık bilet + forma satışı; transfer bütçesi yıllık finansla orantılı.
- [ ] Başlangıç bütçesi €500M (toplantı kararı 2026-09-21), kredi limiti/faizi. Oyun başı dağılım kalemleri ve sınırları için bkz. Kararlar › *Oyun başı bütçe dağılımı* (sayılar ilk taslak).
- [x] Maaş modeli: OVR bazlı üstel (Kararlar › bütçe bölümü). [ ] Kontrat süresi/yenileme, imza parası, primler.
- [ ] **Gider defteri:** scout görevi ücretleri (€10K/€30K, `Club.ScoutingSpent`) şimdilik yalnızca kasadan düşüyor — finans ekranı gelince gider kalemi olarak listelenecek (Tulga: "giderlere yazacağız, unutma").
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
| Scouting | [+] | **Known Players** listesi: scout listesi (draft'ın 250'si) + görevle raporlananlar + tam bilinenler (kendi kadrosu hariç) — ad / mevki / INFO filtreleri, sıralama. Görev verme oyuncu sayfasından (1 hafta / 1 ay) |
| Transfers | [+] | |
| Finances | [+] | |
| Draft · Auction (prep) · Auction · Signing | [+] | Yalnızca draft sürerken, evresine göre biri görünür (Auction prep = çakışma listesi + kredi sorusu; Signing = doğrudan imza; Negotiation sayfası kodda, `DraftDirectSigning = false` ile gelir) |

### Tablolar ve kaydırma (genel)
- Tüm tablolar `MultiColumnListView`; başlık satırı 28 px, dikey ortalı (`SquadPage.FixHeader` — Unity varsayılanı yazıyı alta yaslıyor; Home lig tablosu ve Schedule de artık aynı düzeltmeyi alır). **Her sütunun başlığı kendi etiketimiz** (`SquadPage.Header(c, center)`: `.hdr-cell`; karar 2026-09-21 — Unity'nin varsayılan başlığı bazı sütunlarda kenara yapışıyor, ortalı sütunlarda solda kalıyordu; sıralama oku korunur): ortalı sütunlarda (sayılar, yıldızlar CA/PA, PKD/INF/CON/SHP, LAST 5 GAMES, CONTRACT) başlık ortalı; metin sütunlarında (NAME, POSITION, CLUB, NAT…) hücreyle aynı 6 px sol iç boşluk.
- **Kaydırma çubukları ince** (karar 2026-09-21: Unity'nin oklu kalın varsayılanı kabaydı): ok düğmeleri gizli, 8 px ray, yuvarlak 6 px yarı saydam tutamaç, üzerine gelince belirginleşir (USS `.unity-scroller--vertical/horizontal`).
- **Tablo içi açılır liste** (imza sayfası CONTRACT, `.years-dd`): sütun 112 px; metin elemanı en az 60 px ve büzülmez, taşma görünür, ok sağda dar — Unity'nin varsayılanı metni kırpıyordu ("3 yea"; düzeltme 2026-09-22).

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
| Finance & Salary (bakiye grafiği, OVERALL BALANCE / PROFIT (LOSS) THIS SEASON, TRANSFER BUDGET + notlar, WAGE BUDGET + harcanan/taahhüt/kalan) | [~] | FM'deki gibi **geniş**. Alanlar bağlı (Balance / TransferBudget / WAGE BILL = kadro yıllık maaş toplamı — ayrı maaş bütçesi yok, tek kasa), grafik ve rakamlar finans sistemi gelince dolar. Widget doğal yükseklikte (grow 0; karar 2026-09-21: TRAINING ile eşit paylaşınca içerik sıkışıp satırlar üst üste biniyordu), kalan boşluğu TRAINING alır; para € (`Money.Format`; eskiden £ tam rakam) |
| Training (haftalık program, taktik stil, en kötü antrenman) | [~] | Yer tutucu — Training sayfası ile |
| Inbox özeti widget'ı | [-] | Şema 2'de yok; Inbox kendi sayfasında |

Yerleşim (Şema 2): 1. satır NEXT MATCH (2 sütun) · TEAM NEWS · FIXTURES; 2. satır LEAGUE TABLE (uzun) · PLAYER STATS / TEAM STATS · **FINANCE & SALARY (geniş) / TRAINING**. Sayfa dikey kaydırılır.

### SQUAD sayfası
Alt sekme şeridi: **Overview · Registration · All Players · U21** — [+]

| Sekme / öğe | Karar | Not |
|---|---|---|
| **Overview** (ilk 11 + yedekler + kadro dışı) | [+] | FM görünümü: solda slot etiketi (GK, DR, DCR, DCL, DL, MCR, MCL, AMR, AMC, AML, STC, S1…S9, –). Etiketler FM'deki gibi dropdown değil; **dolgulu rozet** (Şema 4'teki gibi), fon rengi mevki cinsine göre (kaleci sarı, defans mavi, orta saha mor, forvet yeşil), yedekler (S1…S9) lacivert, kadro dışı gri — rozet hücreyi neredeyse doldurur (22 px / 26 px satır); diziliş Tactics'ten. Tablo hücrelerinde metin dikey ortalı. INF de küçük renkli rozet (Inj kırmızı; Wnt/Agn/Spt yeşil, Rst amber, Unr kırmızı) |
| Overview sütunları (FM ile birebir): PKD (slot) · INF · NAME (renksiz) · POSITION (FM yazımı: "D (RC), DM") · **CA** (mevcut yetenek, 1–5 yıldız) · **PA** (potansiyel aralığı: mavi = kesin alt sınır, beyaz = belirsiz kısım) · CON · SHP · MORALE · PLAYING TIME HAPPINESS · LAST 5 GAMES (5 çubuk) · **AV 5** (son 5 maç ortalama puanı) · APPS "x (y)" · GLS · AST · AV RAT | [+] | **OVR sütunu yok**; CA/PA yıldızı OVR'dan formülle (bkz. Veri). Satır sırası: ilk 11 şablon sırası → S1…S9 → kadro dışı (OVR'a göre) |
| Overview üst araçlar: PLAYERS başlığı + kulüp bilgisi · Quick Pick · Filter — nitelik görünümü **yok**, nitelikler oyuncu sayfasında | [+] | Mevki filtre butonları alınmadı. Kadro seçilmemişse ekran ilk açılışta otomatik Quick Pick yapar (4-2-3-1 şablonu, OVR'a göre en iyi 11 + 9 yedek, yedekte 1 kaleci); Tactics gelince formasyon oradan |
| Squad sayfası **yalnızca kendi kulübümüz** (kulüp seçici yok) | [+] | Diğer kulüplerin kadrosu: **puan tablosunda takıma tıkla** (Competitions ve Home) → "kulüp kadrosu" sayfası: aynı Overview tablosu + All Players sekmesi, ‹ ile geri; Quick Pick yok (AI kulüp kendi dizilir), Registration yok. Kendi takımımıza tıklayınca Squad menüsü açılır |
| **Registration** (kupa/lig kadro kaydı) | [+] | UEFA listesi + lig listesi; yerli/yabancı kuralı var mı → açık nokta |
| **U21** (altyapı kadrosu, ayrı liste) | [+] | All Players sütunları; üstte yaş aralığı notu; draft kapanışında kurulur (bkz. U21 bölümü) |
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
| **Nitelikler**: üç sütun **Technical · Mental · Physical** (kalecide ilk sütun Technical yerine **Goalkeeping**: Goalkeeping · Mental · Physical), alfabetik, **1–20** sayı + ad sütununun altında değer çubuğu (20 = tam genişlik). **Renk üç sabit sınıf:** 16–20 parlak yeşil, 10–15 sarı, 1–9 kırmızı — sayı ve çubuk aynı renkte; Physical altında boy/kilo. **Highlight** (FM'deki gibi): sahadaki mevki noktasına tıklanınca o mevki seçilir (seçili nokta beyaz halkalı; dropdown yok), seçili mevkinin OVR ağırlığında yer alan nitelik satırları çerçevelenir: **ana nitelikler** (ağırlık ≥ 8/100) **cyan** (rgb 72,214,232), **ikincil** (2–7) **soluk teal** (rgb 38,118,134); çubuk ve sayı değişmez; üzerine gelince ağırlık görünür (ör. ST: ana = Finishing 20, Positioning 14, Composure 9, Anticipation/Heading/Ball Control 8; ikincil = Acceleration/Sprint Speed/Strength 6, Dribbling/Decisions 5, Jumping 3, Long Shots 2). Nitelik adları **her zaman kalın** (karar: kalın deneme beğenildi, daha iyi okunuyor). Denenip vazgeçilenler: beyaz çerçeve (karışık), koyu tonlu çubuk, yalnızca kalın ad. Üzerine gelince ağırlık görünür. Başlığın solunda **onay kutusu**: vurguyu açar/kapatır (sayfa yeniden çizilmez, seçim oturum boyunca hatırlanır) | [+] | OVR ve EA özetleri yok. Gruplama: Technical = Ball Control, Crossing, Dribbling, Finishing, Free Kick Accuracy, Heading, Long Shots, Long/Short Passing, Marking, Penalties, Tackling · Mental = Aggression, Anticipation, Bravery, Composure, Concentration, Decisions, Determination, Flair, Leadership, Positioning, Teamwork, Vision, Work Rate (EA'da olmayan 9'u yer tutucu = 1) · Physical = Acceleration, Agility, Balance, Jumping, Sprint Speed, Stamina, Strength · Goalkeeping = 4 EA GK niteliği (Handling, Kicking, Positioning, Reflexes) + 6 üretilen (Aerial Reach, Communication, Eccentricity, One on Ones, Punching, Throwing) + tek Passing satırı (Short + Long ortalaması) |
| Sağ bilgi paneli: PREFERRED FOOT (+ zayıf ayak ★) · SKILL MOVES ★ · REPUTATION · PERSONALITY · MEDIA DESCRIPTION · **PLAYER TRAITS** (EA play style'ları) | [~] | Şöhret / kişilik / medya tanımı yer tutucu (sistemleri yok); play style'lar gerçek veri |
| Widget: **FITNESS** (durum, kondisyon ve maç formu çubuğu, sakatlık riski —) | [+] | |
| Widget: **TRAINING** · **CONTRACT** · **BANS** · **TRANSFER STATUS** | [~] | Yer tutucu; Training / finans / maç motoru / transfer sistemleri gelince dolacak |
| Widget: **FORM** (son maç puanları çubuk grafiği, ort. puan, gol, asist) · **SEASON STATS** (yarışma bazlı APPS/GLS/AST/AV RAT: Süper Lig, FA Cup, Carabao Cup, UEFA) | [+] | Maç motoru gelince dolar |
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
Tek ekran, alt sekme yok. Her turnuva bir sütun: **Süper Lig · UEFA · FA Cup · Carabao Cup** (karar 2026-09-21: kupaların adı artık doğrudan FA Cup ve Carabao Cup; eski "Kupa 1 / Kupa 2") (FM'deki 5. sütun Community Shield bizde yok — sezon açılış maçı istenirse eklenir).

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

**OVR düz ortalama değildir:** mevkiye göre **ağırlıklı ortalama** — `ham = Σ(ağırlık × nitelik) / 100` (iç ölçek 1–99; her mevkide ağırlıklar toplamı 100), sonra **kalibrasyon**: `OVR = Kalibre(ham)` — `GameConfig.OvrCalibRaw/OvrCalibOvr` parçalı doğrusal tablosu (`csv-fm` 16.228 oyuncunun ham puan dağılımını EA OVR dağılımına kantil eşleyerek üretir; tablo yoksa ham puan olduğu gibi). Kaleci dışı mevkiye kaleci (ya da tersi) yazılırsa 25 düşülür. `OvrAdjust` (CSV OVR − ham hesap) csv-fm sonrası ≈ 0. Bir oyuncunun başka mevkideki OVR'ı (`OvrAt`) aynı tabloyla o mevkinin ağırlıklarından hesaplanır. Ağırlıklar **FM'in mevki başına anahtar nitelikleri**ne göre ilk taslak (mental nitelikler dahil; CDM'de regista için pas/vizyon ağırlığı artırıldı) — oynanarak ayarlanacak. Sol/sağ aynı:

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
