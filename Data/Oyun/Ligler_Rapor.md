# Lig verisi — üretim raporu

Kaynak: `Data/FM27/ligler/` (sezonu başlamış kaydın lig tabloları ve yarışma kuralları) + `Data/FM27/duzeltme/lig_adlari.csv` (elle). Üreten: `Data/Tools/fm27_ligler.py`.

| Dosya | Satır | Sütun | Boyut |
|---|---|---|---|
| `Ligler.csv` | 133 | 21 | 16 KB |
| `LigUyelik.csv` | 2.008 | 17 | 297 KB |

**Yarışmalar.** Tablolarda kulüp satırı olan 438 yarışma, 808 tablo. En az 4 satırlı tablosu olan 436 yarışmanın türü: alt takım ligi 231, lig 105, genç / yedek ligi 46, eyalet 27, kupa 14, kıta 8, kadrosuz 2, kadın 2, genç 1. Yalnız eleme eşleşmesi tablosu olan 2 yarışma dışarıda.

**Ligler.** 106 lig, 47 ülke: kayıttaki tablodan 105, tablosuz 1. Kademe: 1. kademe 47, 2. kademe 39, 3. kademe 17, 4. kademe 3. 1.740 takım: 1.688 kulüp + 52 alt takım (17 takım yuvası, 35 üst kulübe bağlı kulüp kaydı); kulüplerin A takım oyuncusu 41.140. Eyalet şampiyonası 27 (268 kulüp satırı; 228 kulübün ülke liginde yeri yok).

**Lig adı (elle).** Güven kesin 39, yüksek 67, orta 0.

**Kural satırı.** 106 ligin 78'inde maç sayısı takım sayısına uyuyor (devre sayısı: 1 devre 2 lig, 2 devre 63 lig, 3 devre 5 lig, 4 devre 8 lig); 10 ligde uymuyor (gruplu ya da aşamalı lig), 18 ligde kural satırı yok.

**Alt takımlı ligler (24).** Austria - 2. Liga (4: FC Liefering → FC RB Salzburg, SK Rapid II → SK Rapid, SK Sturm Graz II → SK Sturm Graz, Young Violets Austria → FK Austria Vienna); Belgium - Challenger Pro League (4: Club NXT → Club Brugge, RSCA Futures → RSC Anderlecht, Jong Genk → KRC Genk, Jong KAA Gent → KAA Gent); Belgium - Division 1 ACFF (3: SL16 FC → Standard, Zébra Élites → Charleroi, Union SG U23 → Union SG); Belgium - Division 1 VV (2: OHL U23 → OH Leuven, Jong Cercle → Cercle Brugge); Bulgaria - Vtora Liga (2: Ludogorets (1. yuva), CSKA Sofia (1. yuva)); Croatia - Prva NL (1: Dinamo (1. yuva)); Czech Republic - Chance Národní Liga (2: Slavia (1. yuva), Baník Ostrava (1. yuva)); Finland - Ykkösliiga (2: Klubi 04 → HJK, SJK Akatemia → SJK); Finland - Ykkönen (3: FC Inter 2 → FC Inter, KuPS Akatemia → KuPS, ACO OLS → AC Oulu); Germany - 3. Liga (2: VfB Stuttgart II → VfB Stuttgart, TSG 1899 Hoffenheim II → TSG Hoffenheim); Greece - Super League 2 (3: Olympiacos (1. yuva), PAOK (1. yuva), Asteras Tripolis (1. yuva)); Italy - Serie C Girone A (1: Juventus (1. yuva)); Italy - Serie C Girone B (1: Bergamo (1. yuva)); Italy - Serie C Girone C (1: Blu-neri Milano (1. yuva)); Mexico - Liga de Expansión MX (1: Tapatío → Chivas); Netherlands - Eerste Divisie (4: PSV (1. yuva), Ajax (1. yuva), AZ (1. yuva), FC Utrecht (1. yuva)); Portugal - Liga Portugal 2 (3: SLB B → Benfica, FC Porto B → FC Porto, Sporting CP B → Sporting CP); Portugal - Liga 3 Série A (1: VTSC B → VTSC); Serbia - Prva Liga (1: Teleoptik → Partizan); Slovakia - 2. Liga (2: Slovan Bratislava (1. yuva), Žilina (1. yuva)); Spain - La Liga 2 (2: Real San Sebastián B → Real San Sebastián, Vigo B → Vigo); Spain - Primera Federación Grupo 1 (2: A. Bilbao B → A. Bilbao, Coruña B → Coruña); Spain - Primera Federación Grupo 2 (3: R. Madrid B → R. Madrid, Villarreal B → Villarreal, A. Madrid B → A. Madrid); Ukraine - Persha Liha (2: Kolos-2 → Kolos, Polisiia-2 → Polissia).

**Kadro.** A takımında 16'dan az oyuncusu olan kulüp: 23 (en küçük kadro 9) — Northern Ireland - NIFL Championship: 8, Northern Ireland - NIFL Premier Intermediate League: 7, Mexico - Liga de Expansión MX: 2, Belgium - Division 1 VV: 1, Italy - Serie C Girone A: 1, Poland - I liga: 1, Slovakia - 2. Liga: 1, Turkey - 1. Lig: 1, Ukraine - Persha Liha: 1. Kulüp başına A takım oyuncusu: ortanca 24.

**Dökümün yarışma numarasıyla karşılaştırma.** `Kulupler.csv`'de yarışma numarası taşıyan 1.701 kulüp: 1.539 kulüp katalogda aynı yarışmanın liginde, 0 kulüp başka ligde; 137 kulübün numarası eyalet şampiyonası, 14 kulübünki kupa, 11 kulübünki genç ya da yedek ligi. Katalogda ligi olup kulüp dosyasında yarışma numarası taşımayan kulüp: 149.

**Ülke ülke.**

| Ülke | Kademe | Lig | Takım | Alt takım | Maç | Çıkan | Play-off | Düşen | Kural |
|---|---|---|---|---|---|---|---|---|---|
| Argentina | 1 | Liga Profesional | 30 |  | 16 | 8 | 0 | 0 | uymuyor |
| Argentina | 2 | Primera Nacional | 36 |  | 36 | 1 | 0 | 2 | uymuyor |
| Australia | 1 | A-League | 12 |  |  |  |  |  | yok |
| Austria | 1 | Bundesliga | 12 |  |  |  |  |  | yok |
| Austria | 2 | 2. Liga | 16 | 4 | 30 | 1 | 0 | 2 | uyuyor |
| Belgium | 1 | Pro League | 18 |  | 34 | 0 | 0 | 2 | uyuyor |
| Belgium | 2 | Challenger Pro League | 15 | 4 | 30 | 1 | 4 | 2 | uymuyor |
| Belgium | 3 | Division 1 ACFF | 12 | 3 |  |  |  |  | yok |
| Belgium | 3 | Division 1 VV | 16 | 2 | 30 | 1 | 0 | 2 | uyuyor |
| Brazil | 1 | Série A | 20 |  | 38 | 0 | 0 | 4 | uyuyor |
| Brazil | 2 | Série B | 20 |  | 38 | 2 | 4 | 4 | uyuyor |
| Bulgaria | 1 | Parva Liga | 14 |  |  |  |  |  | yok |
| Bulgaria | 2 | Vtora Liga | 18 | 2 | 34 | 1 | 2 | 5 | uyuyor |
| Canada | 1 | Canadian Premier League | 8 |  | 28 | 4 | 0 | 0 | uyuyor |
| Chile | 1 | Primera División | 16 |  | 30 | 0 | 0 | 2 | uyuyor |
| Chile | 2 | Primera B | 16 |  | 30 | 1 | 7 | 1 | uyuyor |
| Colombia | 1 | Primera A | 20 |  |  |  |  |  | yok |
| Colombia | 2 | Primera B | 16 |  | 6 | 1 | 0 | 0 | uymuyor |
| Croatia | 1 | HNL | 10 |  | 36 | 0 | 0 | 1 | uyuyor |
| Croatia | 2 | Prva NL | 16 | 1 |  |  |  |  | yok |
| Czech Republic | 1 | Chance Liga | 16 |  |  |  |  |  | yok |
| Czech Republic | 2 | Chance Národní Liga | 16 | 2 |  |  |  |  | yok |
| Denmark | 1 | Superliga | 12 |  |  |  |  |  | yok |
| Denmark | 2 | 1. Division | 12 |  |  |  |  |  | yok |
| Denmark | 3 | 2. Division | 12 |  |  |  |  |  | yok |
| Denmark | 4 | 3. Division | 12 |  |  |  |  |  | yok |
| Egypt | 1 | Egyptian Premier League | 20 |  | 19 | 0 | 0 | 4 | uyuyor |
| England | 1 | Premier League | 20 |  | 38 | 0 | 0 | 3 | uyuyor |
| England | 2 | Championship | 24 |  | 46 | 2 | 6 | 3 | uyuyor |
| England | 3 | League One | 24 |  | 46 | 2 | 4 | 4 | uyuyor |
| England | 4 | League Two | 24 |  | 46 | 3 | 4 | 2 | uyuyor |
| Finland | 1 | Veikkausliiga | 12 |  | 5 | 2 | 0 | 0 | uymuyor |
| Finland | 2 | Ykkösliiga | 10 | 2 | 5 | 2 | 0 | 0 | uymuyor |
| Finland | 3 | Ykkönen | 12 | 3 | 22 | 0 | 0 | 0 | uyuyor |
| France | 1 | Ligue 1 | 18 |  | 34 | 0 | 0 | 2 | uyuyor |
| France | 2 | Ligue 2 | 18 |  | 34 | 2 | 3 | 2 | uyuyor |
| France | 3 | National | 18 |  | 34 | 2 | 4 | 3 | uyuyor |
| Germany | 1 | Bundesliga | 18 |  | 34 | 0 | 0 | 2 | uyuyor |
| Germany | 2 | 2. Bundesliga | 18 |  | 34 | 2 | 1 | 2 | uyuyor |
| Germany | 3 | 3. Liga | 20 | 2 | 38 | 2 | 1 | 4 | uyuyor |
| Greece | 1 | Super League | 14 |  | 26 | 4 | 0 | 0 | uyuyor |
| Greece | 2 | Super League 2 | 16 | 3 | 30 | 2 | 0 | 4 | uyuyor |
| Hungary | 1 | NB I | 12 |  | 33 | 0 | 0 | 1 | uyuyor |
| Hungary | 2 | NB II | 16 |  | 30 | 1 | 1 | 2 | uyuyor |
| Iceland | 1 | Besta deild | 12 |  | 22 | 0 | 0 | 0 | uyuyor |
| Iceland | 2 | 1. deild | 12 |  | 22 | 1 | 4 | 2 | uyuyor |
| Italy | 1 | Serie A | 20 |  | 38 | 0 | 0 | 3 | uyuyor |
| Italy | 2 | Serie B | 20 |  | 38 | 2 | 0 | 3 | uyuyor |
| Italy | 3 | Serie C Girone A | 20 | 1 | 38 | 1 | 9 | 1 | uyuyor |
| Italy | 3 | Serie C Girone B | 20 | 1 | 38 | 1 | 9 | 1 | uyuyor |
| Italy | 3 | Serie C Girone C | 20 | 1 | 38 | 1 | 9 | 1 | uyuyor |
| Japan | 1 | J1 League | 20 |  | 38 | 0 | 0 | 3 | uyuyor |
| Japan | 2 | J2 League | 20 |  | 38 | 2 | 4 | 3 | uyuyor |
| Japan | 3 | J3 League | 20 |  | 38 | 2 | 4 | 1 | uyuyor |
| Korea Republic | 1 | K League 1 | 12 |  | 33 | 0 | 0 | 0 | uyuyor |
| Korea Republic | 2 | K League 2 | 17 |  | 34 | 2 | 4 | 0 | uymuyor |
| Mexico | 1 | Liga MX | 18 |  |  |  |  |  | yok |
| Mexico | 2 | Liga de Expansión MX | 16 | 1 |  |  |  |  | yok |
| Netherlands | 1 | Eredivisie | 18 |  | 34 | 0 | 0 | 2 | uyuyor |
| Netherlands | 2 | Eerste Divisie | 20 | 4 | 38 | 2 | 6 | 0 | uyuyor |
| Northern Ireland | 1 | NIFL Premiership | 12 |  | 33 | 0 | 0 | 1 | uyuyor |
| Northern Ireland | 2 | NIFL Championship | 16 |  | 30 | 1 | 1 | 1 | uyuyor |
| Northern Ireland | 3 | NIFL Premier Intermediate League | 12 |  | 22 | 1 | 1 | 1 | uyuyor |
| Norway | 1 | Eliteserien | 16 |  | 30 | 0 | 0 | 2 | uyuyor |
| Norway | 2 | 1. divisjon | 16 |  | 30 | 2 | 4 | 2 | uyuyor |
| Peru | 1 | Liga 1 | 18 |  |  |  |  |  | yok |
| Poland | 1 | Ekstraklasa | 18 |  | 34 | 0 | 0 | 3 | uyuyor |
| Poland | 2 | I liga | 18 |  | 34 | 2 | 4 | 3 | uyuyor |
| Portugal | 1 | Primeira Liga | 18 |  | 34 | 0 | 0 | 2 | uyuyor |
| Portugal | 2 | Liga Portugal 2 | 18 | 3 | 34 | 2 | 1 | 2 | uyuyor |
| Portugal | 3 | Liga 3 Série A | 10 | 1 | 18 | 0 | 4 | 0 | uyuyor |
| Portugal | 3 | Liga 3 Série B | 10 |  | 18 | 0 | 4 | 0 | uyuyor |
| Republic of Ireland | 1 | Premier Division | 10 |  | 36 | 0 | 0 | 1 | uyuyor |
| Republic of Ireland | 2 | First Division | 10 |  | 36 | 1 | 4 | 0 | uyuyor |
| Romania | 1 | Liga I | 16 |  |  |  |  |  | yok |
| Romania | 2 | Liga II | 22 |  | 21 | 0 | 6 | 0 | uyuyor |
| Russia | 1 | Russian Premier League | 16 |  | 30 | 0 | 0 | 2 | uyuyor |
| Russia | 2 | First League | 18 |  | 34 | 2 | 2 | 3 | uyuyor |
| Saudi Arabia | 1 | Saudi Pro League | 18 |  | 34 | 0 | 0 | 3 | uyuyor |
| Scotland | 1 | Premiership | 12 |  | 33 | 0 | 0 | 1 | uyuyor |
| Scotland | 2 | Scottish Championship | 10 |  | 36 | 1 | 3 | 1 | uyuyor |
| Scotland | 3 | Scottish League One | 10 |  | 36 | 1 | 3 | 1 | uyuyor |
| Scotland | 4 | Scottish League Two | 10 |  | 36 | 1 | 3 | 0 | uyuyor |
| Serbia | 1 | SuperLiga | 14 |  |  |  |  |  | yok |
| Serbia | 2 | Prva Liga | 16 | 1 |  | 2 | 0 | 4 | uymuyor |
| Slovakia | 1 | Niké Liga | 12 |  | 22 | 0 | 0 | 1 | uyuyor |
| Slovakia | 2 | 2. Liga | 16 | 2 | 30 | 1 | 1 | 3 | uyuyor |
| South Africa | 1 | South African Premiership | 16 |  |  |  |  |  | yok |
| South Africa | 2 | National First Division | 16 |  | 30 | 1 | 2 | 2 | uyuyor |
| Spain | 1 | La Liga | 20 |  | 38 | 0 | 0 | 3 | uyuyor |
| Spain | 2 | La Liga 2 | 22 | 2 | 42 | 2 | 4 | 4 | uyuyor |
| Spain | 3 | Primera Federación Grupo 1 | 20 | 2 | 38 | 1 | 4 | 5 | uyuyor |
| Spain | 3 | Primera Federación Grupo 2 | 20 | 3 | 38 | 1 | 4 | 5 | uyuyor |
| Sweden | 1 | Allsvenskan | 16 |  | 30 | 0 | 0 | 2 | uyuyor |
| Sweden | 2 | Superettan | 16 |  | 30 | 2 | 2 | 2 | uyuyor |
| Switzerland | 1 | Super League | 12 |  | 33 | 0 | 0 | 1 | uyuyor |
| Switzerland | 2 | Challenge League | 10 |  | 36 | 1 | 1 | 1 | uyuyor |
| Turkey | 1 | Süper Lig | 18 |  | 34 | 0 | 0 | 3 | uyuyor |
| Turkey | 2 | 1. Lig | 20 |  | 38 | 2 | 5 | 4 | uyuyor |
| Ukraine | 1 | Premier Liga | 16 |  | 30 | 0 | 0 | 2 | uyuyor |
| Ukraine | 2 | Persha Liha | 16 | 2 | 30 | 2 | 2 | 2 | uyuyor |
| United Arab Emirates | 1 | UAE Pro League | 14 |  | 26 | 0 | 0 | 2 | uyuyor |
| United States | 1 | MLS | 30 |  | 34 | 0 | 9 | 0 | uymuyor |
| Uruguay | 1 | Primera División | 16 |  | 7 | 1 | 0 | 0 | uymuyor |
| Uruguay | 2 | Segunda División | 14 |  | 26 | 2 | 4 | 0 | uyuyor |
| Wales | 1 | Cymru Premier | 16 |  | 30 | 0 | 0 | 2 | uyuyor |

**Lig sayılmayan yarışmalar (elle).** Wales Cymru North (kadrosuz, 16 kulüp); Wales Cymru South (kadrosuz, 16 kulüp); Brazil Copa do Nordeste (kupa, 20 kulüp); Brazil Copa Sul-Sudeste (kupa, 12 kulüp); Chile Copa Chile (kupa, 32 kulüp); Colombia Copa Colombia (kupa, 20 kulüp); England EFL Trophy (kupa, 48 kulüp); England National League Cup (kupa, 16 kulüp); Greece Greek Cup (kupa, 16 kulüp); Iceland League Cup (kupa, 24 kulüp); Peru kupa grupları (kupa, 16 kulüp); Republic of Ireland kupa grupları (kupa, 11 kulüp); Romania Cupa României (kupa, 24 kulüp); Scotland Challenge Cup (kupa, 30 kulüp); Scotland League Cup (kupa, 40 kulüp); Uruguay kupa grupları (kupa, 24 kulüp); Iceland U19 ligi; takımlar ayrı kulüp kaydı (genç, 9 kulüp).

**Denetim.** Sorun yok: her yarışma sınıflandı, hiçbir kulüp iki ligde değil, katalogdaki her ligin kulüplerinin dökümde kadrosu var, elle tablodaki ülkeler tablolardaki kulüplerin ülkesiyle aynı, dökümün yarışma numarası katalogdaki ligle çelişmiyor, her ülkede kademe sırası reputation ortalamasıyla tutarlı.

