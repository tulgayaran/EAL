# SuperLig — Taktik, Diziliş ve Talimatların Maça Etkisi · Oyuncu Niteliklerinin Maça Yansıması

Bu belge iki soruya formülleriyle yanıt verir: menajerin seçtiği **stil, mentalite, diziliş ve maç talimatları** maçın hangi hesabına nasıl girer; **oyuncunun nitelikleri** (ham FM nitelikleri, gizli nitelikler, boy, kondisyon, keskinlik, moral, form, mevki aşinalığı) hangi bileşik puana dönüşür ve o bileşik motorda nerede kullanılır. Bütün formüller koddaki hâliyle verilir (`MatchRatings.cs`, `MatchSim.cs`, `Tactic.cs`, `Lineup.cs`, `PositionFit.cs`); fonksiyon adları motorun akış belgesindeki (`SuperLig-Akis-MacMotoru`) adlardır. Motorun genel işleyişi `SuperLig-MacMotoru` belgesindedir; bu belge yalnız "taktik ve nitelik → formül" bağını toplar.

Gösterim: düğmeler 0–1 arasında sayılardır ve harfle anılır — **T** tempo, **D** direktlik, **W** genişlik, **P** pres, **R** risk, **F** ileri; talimat düğmeleri adıyla (Line, Dribble, Tackle, TimeWaste, Counter, Shoot, CrossFreq, CrossHigh, GkLong, Mark, Trap, PreventGk, CounterPress, FocusSide, FocusWide, Corner). `(x)⁺` = max(0, x). Nitelikler 1–20 ölçeğindedir (`Attributes.Fm`), "/20" ile 0–1'e indirgenir. Koordinatlar takım bakışıdır: x hücum yönünde 0 (kendi kale çizgisi) … 105 (rakip kale çizgisi), y 0 … 68 (orta 34).

## 1. Taktiğin motora giriş kapısı: düğmeler

Motorda "Gegenpress" ya da "Work into box" diye bir dal yoktur. Stil, mentalite, aşinalık ve on dokuz talimat maç başında (`Build` → `MatchRatings.DialsOf`) **yirmi iki düğmeye** çevrilir ve motor yalnız bu düğmeleri okur (`TS.D`). Dönüşüm dört adımdır ve sıra önemlidir.

**1.1 Stil tabanı.** Altı ana düğme stilden gelir:

| Stil | T tempo | D direkt | W genişlik | P pres | R risk | F ileri |
|---|---|---|---|---|---|---|
| Gegenpress | 0,65 | 0,45 | 0,50 | 0,80 | 0,55 | 0,60 |
| Control Possession | 0,40 | 0,25 | 0,45 | 0,55 | 0,40 | 0,55 |
| Wing Play | 0,55 | 0,50 | 0,80 | 0,50 | 0,50 | 0,60 |
| Counter Attack | 0,50 | 0,70 | 0,55 | 0,30 | 0,55 | 0,45 |
| Park the Bus | 0,40 | 0,60 | 0,40 | 0,20 | 0,30 | 0,30 |

**1.2 Mentalite** kaydırır: m = −2 (Very Defensive) … +2 (Very Attacking); T += 0,05 m, R += 0,10 m, F += 0,10 m, P += 0,05 m, D += 0,03 m. İki uç arasında risk ve ileri 0,40, tempo ve pres 0,20, direktlik 0,12 fark vardır. Genişlik mentaliteden etkilenmez.

**1.3 Aşinalık** altı ana düğmeyi nötre çeker: k = 0,5 + 0,5 × aşinalık/100; düğme = 0,5 + (düğme − 0,5) × k. Aşinalık 100'de stil tam, 0'da stilin yarısı silinir (Gegenpress P 0,80 → aşinalık 40'ta 0,5 + 0,30 × 0,7 = 0,71). Aşinalık ayrıca her oyuncunun etkin değerine takım çarpanı olarak girer: Coord = 0,96 + 0,04 × aşinalık/100 (bölüm 6.2).

**1.4 Talimatlar** aşinalıktan sonra, aşinalıktan bağımsız eklenir (kademe k = −2 … +2; üç kademeli talimatlarda −1 … +1):

| Talimat (ekran adı) | Düğme | Formül |
|---|---|---|
| Attacking width | W | W += 0,12 k |
| Tempo | T | T += 0,12 k |
| Passing directness | D | D += 0,12 k |
| Pressing | P | P += 0,12 k |
| Defensive line | Line | 0,5 + 0,20 k |
| Dribbling | Dribble | 0,5 + 0,20 k |
| Tackling | Tackle | 0,5 + 0,20 k |
| Time wasting | TimeWaste | 0,5 + 0,25 k |
| Shooting | Shoot | 0,5 + 0,20 k (Work into box 0,1 … Shoot on sight 0,9) |
| Crossing | CrossFreq | 0,5 + 0,20 k |
| Marking | Mark | 0,5 + 0,20 k (Zonal 0,1 … Man-to-man 0,9) |
| Transition | Counter | 0,5 + 0,5 k (Hold up play 0 · Normal 0,5 · Counter-attack 1) |
| Cross type | CrossHigh | 0,5 + 0,5 k (Low 0 · Mixed 0,5 · Floated 1) |
| GK distribution | GkLong | 0,5 + 0,5 k (Short 0 · Mixed 0,5 · Long 1) |
| Offside trap | Trap | 0,5 + 0,5 k (Drop off 0 · Normal 0,5 · Offside trap 1) |
| Opposition keeper | PreventGk | 0,5 + 0,5 k (Sit off 0 · Normal 0,5 · Prevent short 1) |
| After losing the ball | CounterPress | 0,5 + 0,5 k (Regroup 0 · Normal 0,5 · Counter-press 1) |
| Attacking focus | FocusSide, FocusWide | Left wing: FocusSide −1 · Right wing: +1 · Both wings: FocusWide +1 · Through the middle: FocusWide −1 · Mixed: 0, 0 |
| Corners | Corner | k olduğu gibi: Short −2 · Near post −1 · Mixed 0 · Far post +1 · Edge of box +2 |

Bir kademe talimat (±0,12) stiller arası farkın yaklaşık yarısıdır: Control Possession genişliği 0,45, Very wide ile 0,69 (Wing Play 0,80'e yakın); presi 0,55, Much more ile 0,79 (Gegenpress 0,80). Bütün düğmeler sonda 0–1'e kırpılır.

**1.5 Örnek.** Gegenpress, Attacking (m = +1), aşinalık 60 (k = 0,8), talimatlar "Wide" (+1) ve "Much more pressing" (+2): T = 0,5 + (0,70 − 0,5) × 0,8 = 0,66; D = 0,5 + (0,48 − 0,5) × 0,8 = 0,48; W = 0,5 + 0 + 0,12 = 0,62; P = 0,5 + (0,85 − 0,5) × 0,8 + 0,24 = 1,0 (kırpıldı); R = 0,5 + (0,65 − 0,5) × 0,8 = 0,62; F = 0,5 + (0,70 − 0,5) × 0,8 = 0,66.

**1.6 Maç içinde değişim.** `ApplyTactic(stil, mentalite)` hemen uygular; stil değişirse aşinalık yarıya iner (düğmeler o aşinalıkla kurulur) ve Coord yeniden hesaplanır. `ApplyInstructions` yeni paketi 180 + 0–120 sn sonra yerleştirir (`SettleInstructions`; oyuncular talimatı sahada ancak böyle alır); aynı paket ikinci kez gelirse süre yeniden başlamaz. **Eksik adam** (kırmızı kart, değişiksiz sakatlık) düğmeleri `RefreshMenDials` ile yeniden kurar: fazla olan takım adam başına P +0,12, Line +0,06, W +0,08, R +0,04; eksik takım adam başına P −0,15, Line −0,08, W −0,08, T −0,04, D +0,08; ayrıca eksik takımın bütün etkin değerleri adam başına ×0,96, enerjisi adam başına %12 hızlı iner, fazla takımın alıcıları adam başına ×1,10 daha serbest sayılır, şut xG'si adam başına ×1,08 ve baskı −1,5.

**1.7 Takım çarpanları.** Maç başında takım için üç sabit çekilir ve her oyuncunun her etkin değerine girer (bölüm 6.2): günün takım formu DayForm = 1 + N(0, 0,04); ev sahibi Boost = 1 + 0,025 × seyirci (0–1; sahada 1,0); Coord (1.3). Deplasman takımında Boost = 1.

## 2. Topa sahipken: düğme → formül

Her düğme için dokunduğu her formül, kodda geçtiği fonksiyonla.

**2.1 Tempo (T).**

- İlk karar süresi (`Gain`): NextDecision = 0,8 + U(0, 1,0) sn (top kazanılmışsa 0,6 + U(0, 0,8)) × tf × (1,12 − 0,25 × Decisions/20); tf = (1,15 − 0,30 T) × zaman geçirme payı × kontra payı. T = 0,4 → ×1,03; T = 0,65 → ×0,955.
- Sürüşte yeniden karar aralığı (`Decide`, taşıma): 2,0 sn (8 m'den sonra 1,2 sn) × (1,15 − 0,30 T); ceza sahasında sabit 0,6 sn.
- Pas hızı (`Pass`): v = (havadan 17; yerden 12 + 0,14 × uzaklık, 10–22 m/s) × (0,92 + 0,16 T).
- Pas sapması (`Pass`): kısa / yerden σ = 0,8 × (1,35 − 0,7 × BuildUp_etkin/20) × (0,8 + 0,4 T) m; uzun / havadan σ = (0,8 + 1,8 × (1 − LongPassing_etkin/20)) × (0,85 + 0,3 T) × (30 m'den uzun havadan pasta 1 + (uzaklık − 30)/40) m. Yüksek tempo hızlı ama daha isabetsiz pas.

**2.2 Direktlik (D).**

- Havadan pas eşiği (`Decide`): uzaklık > 40 − 12 D m (D = 0,25 → 37 m; 0,7 → 31,6 m).
- İlerleme ödülü: pf = 0,52 + (0,18 + 0,25 D) × clamp(ilerleme/30 m, −1, 1) + (son üçlüğe ileri pas 0,10).
- Uzaklık çarpanı: 35 m'den uzun pasta distF = (boş alıcı 0,32 / markajlı 0,22) + 0,25 D; kanat değişiminde 0,50; 10 m'den kısa pasta 0,6 + 0,04 × uzaklık.
- Havadan pas çarpanı: kanat değişimi 0,42 + 0,2 D; boş alıcı 0,28 + 0,25 D; markajlı 0,18 + 0,22 D.
- Uzaklaştırma (kendi üçlüğünde baskıda en ileri arkadaşa uzun top): fayda 0,45 + 0,45 D.
- Kaleci degajı: uzun seçeneğin faydasında + 0,60 D (bölüm 2.15).

**2.3 Genişlik (W).**

- Kanat oyuncusunun (satır ≤ 2 kanat ya da yalnız kanat adamı bek) çizgiye uzaklığı, top 35 m'yi geçince (`Behave`): y = 14 − 10 W (sol) / 54 + 10 W (sağ). W = 0,8 → çizgiye 6 m.
- Hücum şeklinin eni: her oyuncunun y'si 34 + (HY − 34) × (0,90 + 0,40 W) (taç çizgisine 4 m'den çok yaklaşmaz).
- Orta faydası × (0,6 + 0,8 W); kanatta boş adama pas × (1 + 0,30 W) (yanal 20 m+, rakip yok, geriye değil, 30 m'den ileride); kanatta önü açık sürüş × (1 + 0,35 W).
- Bek itişi: push = clamp(0,4 + 0,8 (F − 0,3) + 0,3 (W − 0,5) + (yalnız kanat adamı 0,3), 0, 1) (bölüm 2.6).

**2.4 Risk (R).**

- Markajlı alıcıya pas: alıcı serbestliği recv = 0,30 + 0,25 R + (0,70 − 0,25 R) × clamp((rakibe uzaklık × (1 + 0,10 × adam farkı) − 2)/4, 0, 1); 6 m'de rakip yoksa 1.
- Ara pas: hat eşiği gate = 0,45 − 0,25 R (hat açıklığı bunun altındaysa yerden ara pas yok, 15–36 m'de ve hattın arkasında 6 m+ yer varsa aşırtma); fayda × (0,7 + 0,6 R).
- Uzaktan şut (22 m+): fayda × (0,5 + R) × (0,4 + 1,2 Shoot); baskısız 20 m+ şuta + 0,02 R × 2 Shoot.
- Taşıma: kendi üçlüğünde (35 m'ye kadar) × (0,8 + 0,4 R); doğal sürüş payı carryCap'te + 8 R m (2.8).

**2.5 Tempo dışı karar hızlandırıcılar** düğme değildir ama aynı yere girer: presçi 2,5 m'ye gelince karar 0,8 sn erkene çekilir; 0,6 sn içinde presçi geleceği belliyse ve topu alalı oneTouch = 0,75 − 0,45 × Decisions/20 sn geçtiyse hemen oynanır.

**2.6 İleri (F).**

- Hücumda blokun öne kayması (`Behave`, takım): shift = clamp((top x − 36) × (0,55 + 0,25 F), −7, 44) m; blok merkezi adımda en çok 4 m kayar.
- Artçı savunma: stoperler (ve F < 0,7 ise merkez DM) x ≤ 38 + 12 F + 0,3 × (top − 36).
- Bekler: itiş push (2.3) ile x ≥ top − 10 + 22 push (uzak kanattaki bek −8 m); kurulumda top kendi üçlüğündeyken x ≥ min(top + 8, 26); üst sınır ofsayt çizgisi − 1 ve 88 m. F ≥ 0,5 iken kanattaki topu tutana bindirme, çizgideki kanat oyuncusunun 8 m gerisine kadar çıkma, son üçlükte içeriden koşu (underlap); F < 0,5 iken çaprazda 8 m geride durur.
- Boşa koşucu sayısı: F ≥ 0,5 → 2, değilse 1. Ceza sahası doldurma (top 68 m'yi geçince): giren satırlar F ≥ 0,5 iken ≤ 2 (orta saha da girer), değilse ≤ 1.

**2.7 Çalım (Dribble).** Doğal sürüş payı × (0,7 + 0,6 Dribble) (×0,76 … ×1,24); taşıma seçeneğinin faydası × (0,6 + 0,8 Dribble) (×0,68 … ×1,32). Çalım (yön kırma, `TryFeint`) talimattan değil nitelikten gelir (bölüm 6.5).

**2.8 Sürüş payı (birleşik).** carryCap = ((12 + 10 × Carry/20 + 8 R) × (rakip yarı sahasında ileri / kanat oyuncusu 1,4) × (0,7 + 0,6 Dribble) + (geçişte 4 + 8 Counter)) × (1 − 0,35 × yorgunluk) m; bu payın yarısına kadar tam, sonra sürüş faydası doğrusal iner (önü açıkken 0,45, değilse 0,25 tabanına).

**2.9 Zaman geçirme (TimeWaste).**

- Bekleme seçeneğinin faydası × (1 + 3,0 (TW − 0,5)⁺ − 0,8 (0,5 − TW)⁺) (×0,6 … ×2,5).
- Karar süresi tf × (1 + 1,0 (TW − 0,5)⁺ − 0,4 (0,5 − TW)⁺) (×0,8 … ×1,5).
- Kalecinin topu elinde tutması: 3,0 + U(0, 1,5) + (TW − 0,5) × 4 sn (en az 1,5).
- Duran top beklemesi × (1 + 1,2 (TW − 0,5)⁺ − 0,5 (0,5 − TW)⁺) (×0,75 … ×1,6).

**2.10 Geçiş / kontra (Counter).** Geçiş penceresi: top kazanıldıktan sonraki 2 + 4 Counter sn (2 / 4 / 6). Pencerede ileri pas (ilerleme > 0,2 × 30 m) × cf, cf = 1 + (0,10 + 0,30 (1 − P)) × (0,5 + Counter) — düşük presli takım kontrayı daha çok sever; ara pas faydası da × cf. Taşıma: sürüş payı + 4 + 8 Counter m, fayda × (0,9 + 0,25 cf). Topu alanın karar süresi × (1 − 0,35 (Counter − 0,5) × 2) (kontra ×0,65, topu tut ×1,35).

**2.11 Şut (Shoot).** workBox = 1 − Shoot.

- 22 m'den uzak şut × (0,5 + R) × (0,4 + 1,2 Shoot); baskısız 20 m+ şuta + 0,02 R × 2 Shoot.
- Zayıf pozisyon (18 m+, xG < 0,10): Shoot ≤ 0,5 → × (0,2 + 1,6 Shoot), > 0,5 → × (1 + 2 (Shoot − 0,5)); baskısız 30 m içinde + 0,06 (Shoot − 0,5)⁺ × 2.
- Ceza sahası içi (22 m içinde, altıpas dışı): xG < 0,15 → × 0,8 × (1,3 − 0,6 workBox) (×0,6 … ×1,0); xG ≥ 0,15 → × (1,15 − 0,3 workBox) (×0,88 … ×1,12).
- Ceza sahası çevresinde arkadaşa pas (`boxPass`): aday eşiği xG_alıcı > max(0,04; xG_tutan × (0,6 − 0,3 workBox)); fayda = max(mevcut; 1,3 × xG_alıcı × hat_açıklığı × (0,55 + 0,45 recv) × (0,7 + 0,8 workBox) × rel), rel = 1,0 (alıcı ≥ 1,15 ×) / 0,75 (≥ 0,7 ×) / 0,55; hat açıklığı kesme / bırakma payıyla (1,5 m/s) ölçülür ve geri pas yasağından muaftır.

**2.12 Orta sıklığı (CrossFreq).** Orta faydası = 0,8 × (0,07 + 0,035 × min(3, ceza sahasındaki arkadaş) + 0,09 × Cross/20) × (0,6 + 0,8 W) × (0,5 + CrossFreq) × (88 m+ 1,0 / 78 m+ 0,8 / 0,5).

**2.13 Orta türü (CrossHigh).** Yerden orta olasılığı (korner hariç) = (1 − CrossHigh) × (86 m+ 1,0 / 0,5). Yerden orta: hedef altıpas değil penaltı noktası / ceza sahası önü (altıpas noktaları −0,8), alıcı Finish'e göre, 22 m/s, kafa yok — alıcı topu alır ve gelişine vuruş kuralı işler. Havadan: alıcı Heading'e göre, 16 m/s, varışta hava düellosu.

**2.14 Hücum odağı (FocusSide, FocusWide).** Rakip yarı sahasına (40 m+) pas: × (1 + 0,25 FocusSide × lat) × (1 + 0,20 FocusWide × (2 wideness − 1)); lat = clamp((y_alıcı − 34)/30, −1, 1), wideness = min(1, |y_alıcı − 34|/24). Sağ kanat odağı çizgideki sağ alıcıya ×1,25, sol çizgidekine ×0,75; "both wings" çizgiye ×1,20, ortaya ×0,80; "through the middle" tersi.

**2.15 Kaleci dağıtımı (GkLong).** Uzun seçenek (orta üçlükteki en ileri dört oyuncudan en iyi kafacı: Aerial + Heading) faydası = ((kale vuruşu / elinde 0,22, pas 0,12) + 0,60 D + (kısa adres yoksa 0,35) + (10 m'de rakip varsa 0,30)) × (0,5 + GkLong) + 0,6 (GkLong − 0,5)⁺ × 2; GkLong < 0,5 ise 30 m içindeki yerden paslar ×1,4. Kaleciye geri pas faydası ×0,5 (baskı altında kendi üçlüğünde ×0,85).

**2.16 Korner (Corner).** −2 kısa: %75 bayrağın 9 m yakınına gelen kanat oyuncusuna yerden pas (oyun sürer). −1 / +1 / +2: dokuz aday teslim noktasından yakın direk / uzak direk / ceza sahası önü sütununa +2 puan (seçimi belirler; kalabalık yalnız kendi içinde ayırır).

## 3. Top rakipteyken: düğme → formül

**3.1 Pres (P).**

- İlk presçi tetiği (`Behave`): top rakip yarı sahasında (55 m+) 3 + 12 P m (+5 topu yeni alana — P < 0,5 ise +2 —, +3 taç kenarındakine); kendi yarı sahamızda 14 + 14 P m (+ karşı pres penceresinde 6 P × 2 CounterPress). P = 0,2: 5 / 17 m; P = 0,8: 13 / 25 m. Yorgun presçi tetiği × (1 − 0,4 × yorgunluk).
- İkinci presçi: 15 m × (1 − 0,4 × yorgunluk) içinden; rakip yarı sahasında yalnız P ≥ 0,6, kendi yarı sahamızda P ≥ 0,4 (kendi üçlüğümüzde her zaman).
- Savunma hattı: blok merkezi topun 1,5 sn sonraki yerinin (22 − 8 P) m gerisinde; bireysel hat line = top_ileri − (18 − 8 P) + (Line − 0,5) × 12, 11–50 m. Satır tavanları: orta saha ≤ line + (top kendi üçlüğümüzdeyse 6 + 4 P, değilse 9 + 7 P); hücum ortası ve kanatlar ≤ line + 8 + 12 P; forvetler ≤ line + 10 + 18 P − (PreventGk < 0,5 ise 6). Düşük preste forvet hat + 15 m'de bekler, yüksek preste hat + 24 m'de önde kalır.
- Savunmada blokun eni × (0,50 + 0,20 P); forvetler yalnız P < 0,4 iken adam alır.
- Kontra çarpanında (1 − P) payı (2.10).

**3.2 Savunma hattı (Line).** Hat ve blok kayması + (Line − 0,5) × 12 m: Very high +4,8 m, Very low −4,8 m (3.1'deki iki formülde).

**3.3 Müdahale (Tackle).** Müdahale fırsatı × (0,6 + 0,8 Tackle) (×0,68 … ×1,32); kazanma lojiti + 0,5 (Tackle − 0,5) (±0,2); faul olasılığı × (0,5 + 1,0 Tackle) (×0,6 … ×1,4). Fırsat tabanı adım başına %20 (ceza sahası %30, altıpas %55, gövdeye takılmış sürücüye %60) × sürücüye 2,4 × topu yeni alana 0,5 × arkadan (0,35 + 0,5 × Tackling/20) × arkadan yetişene 2 × Tackle payı; kazanma p = Logistic(0,13 × (Defend_d − Carry_h) + 0,5 (Tackle − 0,5)).

**3.4 Ofsayt tuzağı (Trap).** `PassOffside`: alıcı rakip yarı sahada, topun önünde ve hattın 3 m yakınındaysa, hat kuruluysa (en az üç savunmacı hattın 2,5 m içinde): Trap > 0,5 → olasılık 0,35 + 0,35 (Trap − 0,5) × 2 (Offside trap %70) ile hat pas anında 2 m öne basar — alıcı hattı erken geçtiyse ofsayt, zamanlamayı tutturduysa savunma 2 m ileride kalır; Trap < 0,5 (Drop off) → hat 1,5 m geri çekilir.

**3.5 Markaj (Mark).** Adam alma menzili Tether = (8 + 10 × Marking/20) × (satır ≥ 3: 1,1 · satır 2: 1,0 · satır ≤ 1: 0,75) × (0,8 + 0,4 Mark) m (Zonal ×0,84 … Man-to-man ×1,16); adamın kale tarafındaki mesafe (ceza sahası dışı 2,6 m, içi 1,5 m) × (1,4 − 0,8 Mark) (×1,32 … ×0,68), top tarafı 0,8 / 1,0 m sabit. En çok 5 adam, yapışkan çiftler, ceza sahasındaki tehditte savunmacı erişimi ×1,5.

**3.6 Rakip kaleci (PreventGk).** > 0,5: rakip kaleci topu tutarken forvet ve merkez hücum ortası rakip stoperle kalecinin arasına (stoperin 2,5 m kale tarafı; her forvet ayrı stoper, `PreventTarget`). < 0,5: ayaktaki kaleciye de basılmaz (presçi yok), forvetler savunmada 6 m daha derin.

**3.7 Karşı pres (CounterPress).** Pencere 2 + 4 CounterPress sn: kendi yarı sahada tetik + 6 P × 2 CounterPress; ileri oyuncuların (satır ≤ 1, presçi değil) top kaybından sonra hücum yerini koruması 1 + 3 CounterPress sn (1 / 2,5 / 4); CounterPress < 0,5 ("Regroup"): top kaybından sonraki 2 sn rakip yarı sahasında pres yok, şekil kurulur.

**3.8 Mentalite ve stilin savunmaya dolaylı etkisi.** Pres (3.1) ve ileri (2.6) düğmeleri mentaliteyle kayar; Very Defensive'de P −0,10 ve F −0,20: hat 0,8 m daha derin, forvet blokla geri, iki stoper + DM 2,4 m daha geride, boşa koşucu 1.

## 4. Stil ve mentalite birleşimleri: sayılarla

**4.1 Beş stil, Balanced, aşinalık 100 — doğrudan okunan sonuçlar:**

| Stil | Havadan pas eşiği 40 − 12 D | Kanat y (sol) 14 − 10 W | Pres tetiği (kendi / rakip yarı) | Hat: top − (18 − 8 P) | Artçı x ≤ 38 + 12 F (top 36'da) | Kontra cf (Counter 0,5) |
|---|---|---|---|---|---|---|
| Gegenpress | 34,6 m | 9 m | 25,2 / 12,6 m | top − 11,6 | 45,2 | 1,16 |
| Control Possession | 37,0 m | 9,5 m | 21,7 / 9,6 m | top − 13,6 | 44,6 | 1,24 |
| Wing Play | 34,0 m | 6 m | 21,0 / 9,0 m | top − 14,0 | 45,2 | 1,25 |
| Counter Attack | 31,6 m | 8,5 m | 18,2 / 6,6 m | top − 15,6 | 43,4 | 1,31 |
| Park the Bus | 32,8 m | 10 m | 16,8 / 5,4 m | top − 16,4 | 41,6 | 1,34 |

**4.2 Mentalitenin uçları (Control Possession):** Very Attacking → T 0,50, D 0,31, P 0,65, R 0,60, F 0,75: pres tetiği 23,1 / 10,8 m, artçı 47 m, boşa koşucu 2, ara pas eşiği 0,30, uzaktan şut ×1,10; Very Defensive → T 0,30, D 0,19, P 0,45, R 0,20, F 0,35: tetik 20,3 / 8,4 m, artçı 42,2 m, koşucu 1, ara pas eşiği 0,40, uzaktan şut ×0,70, kendi üçlüğünde taşıma ×0,88.

**4.3 Ölçülen etki** (aynı kulübün iki kopyası, 12'şer maç; gürültü ±0,15 xG): Control Possession v aynısı şut 16,8 / 14,1, xG 1,15 / 1,10, topla oynama %50 / %50. Very Attacking v Very Defensive: şut 19,7 / 9,4, xG 1,43 / 0,65, son üçlüğe giriş 38 / 18, topla oynama %43 / %57, faul 10,1 / 7,3. Gegenpress v Park the Bus: şut 20,6 / 9,4, xG 1,23 / 0,74, orta 32,6 / 8,3, korner 3,4 / 0,9, son üçlüğe giriş 46 / 17. Wing Play v Counter Attack: orta 35,0 / 19,1, şut 19,4 / 13,6, xG 1,34 / 1,04. Talimat ölçüleri (Control Possession / Balanced, taban şut 16 / 16, müdahale 89, faul 7,6, pas 643): tackling +2 müdahale 102, faul 12,5; −2 müdahale 74, faul 3,7; time wasting +2 pas 595, şut 14; line +2 ve pressing +2 müdahale 101, kesme 57, şut 20; line −2 ve pressing −2 rakibin topla oynaması %57, şut 12, xG 0,77; topa sahipken dördü +2 topla oynama %43, pas 454 (%79), şut 21, orta 29, xG 1,39; dördü −2 topla oynama %58, pas 901 (%89), şut 10, orta 7, xG 0,60; Counter-attack şut 15 → 17; Shoot on sight şut 18 (uzaktan 4,5), Work into box 14 (2,3); crossing +2 orta 21 / −2 11; Low cross kafa 0,4 → 0,2, Floated 1,0; GK Long uzun dağıtım 0,1 → 9,7; offside trap rakibin ofsaytı 0,2 → 1,5.

## 5. Dizilişin etkisi

Diziliş bir düğme değildir: motor dizilişi yalnız on bir **yer kodu** (`Lineup.PitchSlot`) olarak görür ve her yerin **satırı** (Row: 0 forvet · 1 hücum ortası / kanat · 2 orta saha · 3 ön libero / kanat beki · 4 defans · 5 kaleci) ile **sütunu** (Col: 0 sol kanat · 1–3 iç · 4 sağ kanat) bütün rol kurallarına girer. Aynı stil farklı dizilişlerle farklı oynar çünkü kim "forvet", kim "kanat", kim "bek" sayılıyor dizilişten gelir.

**5.1 Ev yerleri** (`Homes`, takım bakışı, m): satır → x: kaleci 5 · defans 17 · ön libero 27 · orta saha 36 · hücum ortası 44 · forvet 52; sütun → y: kanatlar 9 / 59; iç oyuncular tek ise 34, iki ise 23 / 45, üç ve fazlası 16 … 52 eşit aralık. Şekil tabanı her adım ev yeri + blok kayması (2.6, 3.1) + genişlik (2.3) ile kurulur; her oyuncunun kişisel sapması (NoiseX σ 1,2 m, NoiseY σ 1,0 m, hat payı Slack σ 1,3 m) eklenir.

**5.2 Hazır dizilişler ve motorun gördüğü roller:**

| Diziliş | Yerler | Forvet (satır 0) | Kanat (sütun 0/4, satır ≤ 2) | Bek / kanat beki (sütun 0/4, satır ≥ 3) | Yalnız kanat adamı bek (LoneWide) |
|---|---|---|---|---|---|
| 4-2-3-1 | DR DCR DCL DL · MCR MCL · WR AMC WL · STC | 1 | WR, WL | DR, DL | — |
| 4-4-2 | DR DCR DCL DL · MR MCR MCL ML · STL STR | 2 | MR, ML | DR, DL | — |
| 4-3-3 | DR DCR DCL DL · DMC · MCR MCL · WR WL · STC | 1 | WR, WL | DR, DL | — |
| 4-1-4-1 | DR DCR DCL DL · DMC · MR MCR MCL ML · STC | 1 | MR, ML | DR, DL | — |
| 4-4-1-1 | DR DCR DCL DL · MR MCR MCL ML · AMC · STC | 1 | MR, ML | DR, DL | — |
| 3-5-2 | DCR DC DCL · WBR WBL · DMC MCR MCL · STL STR | 2 | — | WBR, WBL | WBR, WBL |
| 3-4-3 | DCR DC DCL · MR MCR MCL ML · STL STC STR | 3 | MR, ML | — | — |
| 5-3-2 | WBR DCR DC DCL WBL · MCR MC MCL · STL STR | 2 | — | WBR, WBL | WBR, WBL |
| 4-3-1-2 | DR DCR DCL DL · MCR MC MCL · AMC · STL STR | 2 | — | DR, DL | DR, DL |

LoneWide bek (kanadında önünde satır ≤ 2 oyuncu yok) kanat hücumcusu (WideAtt) sayılır: genişliği o verir (2.3), boşa koşucu olabilir, kanattan sürüş kuralları ona işler, itişi +0,3 (6,6 m daha önde). 3-4-3'te bek yoktur: kanat orta sahaları geniş durur, stoperler artçı kalır; 4-3-1-2 ve 3-5-2'de kanat orta sahası yoktur: beklerin / kanat beklerinin ileri çıkışı genişliği belirler.

**5.3 Savunmada satır kademeleri** (3.1): defans (satır ≥ 3) hat + Slack; orta saha hat + 9–16 m; hücum ortası ve kanatlar hat + 8–20 m (4-2-3-1 savunmada 4-4-1-1 olur); forvetler hat + 10–28 m. Orta stoperler (satır 4, sütun 1–3) top 25 m'den uzakta ve sürücü yavaşsa presçi sıralamasında 6 m ceza alır (hattan çıkmaz); örtücü stoper (`IsCoverCb`) yalnız satır 4'ten; toparlanma koşusu satır ≤ 2'den; forvetler P < 0,4 iken adam alır (yüksek preste presçi kalırlar); markaj menzili satıra göre (3.5); rakip kaleciye baskıda forvet ve iç hücum ortası (satır 0, satır 1 iç) görev alır. Bek çıkışı (`FbEngage`) yalnız sütun 0/4, satır ≥ 3'ten: kanattaki topa 20 m (uçuşta 26 m) içindeyse 6 m önüne.

**5.4 Hücumda satır / sütun kuralları** (akış belgesi "hücum kuralları" sırası): forvet ≥ top + 16 (rakip hattının 4 m içinde), iç hücum ortası ≥ top + 8, kanat ≥ top + 2, orta saha ≥ top − 5; kanatlar ve LoneWide bek çizgiye (2.3); uzak kanat içeri (22 / 46), kanattan kaçış sprinti her 4 sn'de kendi evresinde; bindirme, bek itişi, underlap (2.6); stoperler orta çizgiden en çok 18 m açılır; iç hücum ortası forvetin koridorundan (yanal 7 m, boyuna 16 m) kaçar; kanat oyuncusu kendi bekinin 12 m yakınında beklemez; boşa koşucular satır ≤ 1 ya da WideAtt'tan (yorgunluk sıralamada 8 m ceza); ceza sahası doldurma: forvet 92 − 3|Col − 2| m'de penaltı noktası / yakın direk, iç hücum ortası 87 m uzak taraf, uzak kanat 91 / 88 m, yakın orta saha 82 m ceza yayı; hatta bekleyen ileri oyuncu (satır ≤ 1) 2 m salınır (4–6 sn periyot).

**5.5 Destek üçgeni** (`SupportRoles`, dizilişten bağımsız): topu tutanın arkasında emniyet (0), ilerisinde bağlantı (1), yanlarda çıkış (2, 3) — en yakın uygun oyuncular, birkaç saniye yapışkan; `SupportPoint` noktaları çakışmaz.

**5.6 Duran top ve santra dizilişleri.** Korner ve 42 m içindeki serbest vuruşta hücumun satır ≤ 2 oyuncuları ceza sahasına (90 + 4 sin(k) m, 24–44 m yanal), savunmanın satır ≥ 2 oyuncuları önlerine; baraj en yakın 1–6 savunmacı; kale vuruşunda ileri oyuncular hatta. Santra (`KickOffShape`): vuran takımda forvet santra noktasında, diğer ileri / orta saha oyuncuları yuvarlağın kenarında 6,5–8 m geride, kanatlar orta çizgide 21 m açıkta, bekler 14 m, stoperler 19,5 m geride; karşı takımda iki forvet yuvarlağın kenarında, tek forvet 9,5 m geride ortada, hücum ortası 10 (13,5) m, orta saha 11,5 m, ön libero 14 m, kanatlar 13 m, bekler 17 m, stoperler 19 m geride; kaleci ceza noktası civarında.

**5.7 Yapay zekânın dizilişi** (`AiTactics.Prepare`): her hazır dizilişte Quick Pick (`Lineup.AutoPick`) ile ilk 11'in yerdeki OVR toplamı hesaplanır, en yüksek olan seçilir (0,5 puan histerezis); stil ilk 11'in bileşik ortalamalarından — gp = Press + 0,5 Pace, cp = 1,5 BuildUp, wp = Cross + 0,5 Pace − 0,3 BuildUp, ca = Pace + 0,5 Aerial − 0,5 BuildUp — en büyüğü (Gegenpress / Control Possession / Wing Play / Counter Attack); mentalite Best11 farkından (≥ +6 Attacking, ≤ −6 Defensive; ≤ −10 Park the Bus + Defensive; ≤ −6 ve Control Possession ise Counter Attack); aşinalık 100.

**5.8 Ölçülen etki** (Control Possession / Balanced, rakip 4-2-3-1, 16'şar maç; taban 4-2-3-1 v 4-2-3-1 şut 16 / 15, xG 1,15 / 1,05): 4-3-3 şut 15 / 13, xG 0,96 / 0,72; 3-4-3 17 / 15, 0,97 / 1,21; 4-1-4-1 10 / 13, 0,72 / 0,75 (orta 8); 4-4-2 12 / 14, 0,60 / 0,86; 4-3-1-2 13 / 17, 0,62 / 1,25; 3-5-2 10 / 16, 0,48 / 0,91 (topla oynama %59, son üçlüğe giriş 18 / 33); 5-3-2 12 / 17, 0,64 / 1,26. Kanatsız dizilişler topu tutar ama ceza sahasına girişi azdır.

## 6. Alt belge: oyuncu nitelikleri maça nasıl yansıyor

Oyuncu maça dört katmanla girer: ham nitelikler önce **on altı bileşik puana** (6.1) dönüşür; her bileşik kullanılacağı anda **etkin değere** (6.2: aşinalık, enerji, keskinlik, moral, maç günü rastgelesi, form, takım çarpanları) çevrilir; birkaç ham nitelik bileşiğe girmeden **doğrudan** okunur (6.5); maç başında oyuncu başına **sabitler** (6.3) kurulur. Aşağıda her bileşiğin hangi fonksiyonda hangi formüle girdiği verilir (6.4).

**6.1 Ham nitelik → bileşik** (`MatchRatings.Compute`, 1–20'ye kırpılır; boy payı = clamp((boy − 181)/8, −1,5, +1,5)):

| Bileşik | Formül |
|---|---|
| BuildUp (kurma) | ,30 ShortPassing + ,15 BallControl + ,15 Vision + ,15 Decisions + ,15 Composure + ,10 LongPassing |
| Carry (taşıma) | ,30 Dribbling + ,20 Acceleration + ,15 SprintSpeed + ,10 Agility + ,15 BallControl + ,10 Flair |
| Create (yaratma) | ,30 Vision + ,15 ShortPassing + ,10 Crossing + ,10 LongPassing + ,20 Decisions + ,15 Flair |
| Cross (orta) | ,55 Crossing + ,20 Vision + ,15 BallControl + ,10 Decisions |
| Finish (bitiricilik) | ,40 Finishing + ,20 Composure + ,25 Positioning + ,15 Anticipation |
| LongShot (uzaktan şut) | ,55 LongShots + ,15 Finishing + ,15 BallControl + ,15 Composure |
| Heading (kafa) | ,50 Heading + ,25 Jumping + ,15 Strength + ,10 Bravery + boy payı |
| Defend (savunma) | ,25 Tackling + ,22 Marking + ,18 Anticipation + ,10 Concentration + ,10 Strength + ,08 Aggression + ,07 Decisions |
| Press (pres) | ,30 WorkRate + ,20 Stamina + ,15 Acceleration + ,15 Aggression + ,10 Teamwork + ,10 Tackling — motorda kullanılmaz (6.9) |
| Aerial (hava topu) | ,40 Heading + ,30 Jumping + ,20 Strength + ,10 Bravery + boy payı |
| Pace (hız) | ,50 Acceleration + ,50 SprintSpeed |
| FreeKick | ,60 FreeKickAccuracy + ,25 LongShots + ,15 Composure |
| Penalty | ,60 Penalties + ,25 Composure + ,15 Finishing |
| GkStop (kurtarış) | ,35 GkReflexes + ,20 GkHandling + ,20 GkPositioning + ,15 GkOneOnOnes + ,10 Agility (saha oyuncusu 4) |
| GkAerial (kaleci hava) | ,40 GkAerialReach + ,20 GkCommunication + ,15 GkPunching + ,25 GkHandling + boy payı (saha oyuncusu 5) |
| GkDist (dağıtım) | ,50 GkKicking + ,30 GkThrowing + ,20 Composure — motorda kullanılmaz (6.9) |

**6.2 Etkin değer** (`Eff(p, bileşik)`) — bileşik kullanılacağı her anda:

Eff = bileşik × Fam × EnergyFactor(Energy) × SharpnessFactor × MoraleFactor × Noise × Form × DayForm × Boost × Coord × (1 − 0,04 × eksik adam)

| Çarpan | Formül / değerler |
|---|---|
| Fam (mevki aşinalığı, `PositionFit.FamiliarityAtSlot`) | Natural 1,00 · Accomplished 0,96 · Competent 0,90 · Unconvincing 0,82 · Awkward 0,72. Yerin tercih mevkilerinden (ör. DR: RB, RM, CB) oyuncunun en iyi bildiği alınır; mevki puanı ≥ 20 Natural, ≥ 15 Accomplished, ≥ 10 Competent, ≥ 5 Unconvincing. Kanat beki yerleri (WBL/WBR) ayrı puanla. |
| EnergyFactor | 1 − 0,30 × (1 − Energy/100): 100 → 1,00 · 70 → 0,91 · 50 → 0,85 · 0 → 0,70. Energy maç başında max(30, kondisyon), maç boyunca iner (6.3). |
| SharpnessFactor | 0,97 + 0,06 × keskinlik/100 (0,97 … 1,03). |
| MoraleFactor | Very Poor 0,95 · Poor 0,97 · Okay 0,99 · Good 1,00 · Very Good 1,01 · Superb 1,02. |
| Noise (maç günü rastgelesi) | 1 + N(0, 0,02 + 0,08 × (1 − Consistency/20)); her maç yeniden çekilir — tutarlı oyuncu ±%2–3, tutarsız ±%10 (bütün bileşiklere aynı çarpan). |
| Form | 1 + 0,02 × clamp(son 5 maç ortalama puanı − 6,8, −0,8, +0,8) × n/5 (n = kayıt sayısı, 2'den azsa 1,0): en çok ±%1,6. |
| DayForm, Boost, Coord, eksik adam | Takım çarpanları (1.6–1.7). |

Bileşik olmayan doğrudan nitelikler (6.5) bu çarpanlardan geçmez — yalnız `LongPassing` pas sapmasında `Eff` ile okunur.

**6.3 Oyuncu başına sabitler** (`Build`, maç başında):

| Sabit | Formül | Nerede |
|---|---|---|
| MaxSpeed | kaleci 6,0; saha 5,4 + 2,8 × Pace/20 m/s (Pace 10 → 6,8; 20 → 8,2) | `Move`: v = MaxSpeed × (1 − 0,04 (1 − E/100)) × (1 − 0,28 × yorgunluk) × tempo × sürüş çarpanı × (geçilmişse 0,45) |
| React | 0,5 + U(0, 1) × (1,2 − 0,6 × Defend/20) sn | `Target`: aktör olmayan oyuncunun hedefe tepki yumuşatması (iyi savunmacı daha çabuk) |
| Tempo (topsuz canlılık) | 0,85 + 0,30 × WorkRate/20 (0,87 … 1,15) | `Move`: topla ilgisi olmayan oyuncunun temposu, topa uzaklıkla (35 m'de ×0,65) birlikte |
| Slack, NoiseX, NoiseY | N(0, 1,3) m hat payı; N(0, 1,2) / N(0, 1,0) m yer sapması | `Behave`: savunma hattı ve şekil yeri |
| Noise, Form, Fam, Base = max(30, kondisyon), Energy = Base | 6.2 | — |
| Burst = 1 (sprint deposu), PaceNoise = 1 | — | `Move` (6.5 Stamina) |

Enerji maç boyunca (`Move`): adımda − koşulan metre × (1 + 0,12 × eksik adam) × (hız > 5,5 m/s 0,0068 · > 3 m/s 0,0038 · yürüyüş 0,0024) × (1,3 − 0,6 × Stamina/20) × (kaleci 0,4) − 0,0012 × 0,5; devre arasında +5. Ölçek: 12 km koşan saha oyuncusu ~54 enerji harcar (devre arasında ~70, bitişte ~50). Yorgunluk `Tire` = clamp((72 − Energy)/52, 0, 1) hız, ivme, sprint tabanı ve deposu, pres tetiği, sürüş payı, markajdan sıyrılma sıklığı ve koşucu sırasına girer.

**6.4 Bileşik → kullanıldığı formül:**

| Bileşik | Fonksiyon | Formül |
|---|---|---|
| BuildUp | `Pass` | kısa / yerden pas sapması σ = 0,8 × (1,35 − 0,7 × Eff/20) m (20'de 0,52 m, 5'te 0,94 m) |
| BuildUp | `ThroughBall` | aşırtmanın boy hatası σ = 1,5 + 2,5 × (1 − Eff/20) + 0,06 × (uzaklık − 20)⁺ m; aşırtma faydası × (0,8 + 0,2 × BuildUp/20) |
| BuildUp | `AutoSubs` | yorgun oyuncunun değeri Eff(BuildUp + Defend); giren bunun %85'inden iyiyse değişiklik |
| Carry | `Move` | sürüş çarpanı 0,66 + 0,12 × Carry/20 + 0,12 × Pace/20 (hızlanmada +0,15, en çok 0,95) |
| Carry | `Decide` | sürüş payı 12 + 10 × Carry/20 (+ …; 2.8); taşıma faydası × (0,55 + 0,45 × Carry/20) |
| Carry | `TryFeint`, `Tackles` | ikili mücadele: p_savunma = Logistic(0,13 × (Defend_d − Carry_h) + …); çalımda sürücüye +0,3 lojit |
| Carry | `FlightResolve` | kontrol olasılığı × (0,95 + 0,05 × Carry/20); aşırtmayı kontrol 0,70 + 0,15 × Carry/20; varışta rakibin ayağı topun üstündeyse kaptırma 0,7 × Logistic(0,10 × (Defend_o − Carry_r)) |
| Create | `Decide` | alıcı kalitesi q = 0,75 + 0,25 × Create_alıcı/20 (pas faydası çarpanı); ara pas faydası × (0,8 + 0,2 × Create_verici/20) |
| Create | `ThroughBall` | ara pas yanal sapması σ = 0,5 + 1,1 × (1 − Eff/20) m |
| Create | `ReplaceKeeper` | kaleciye geçecek oyuncu seçiminde (en düşük Defend + Create çıkar) |
| Cross | `Decide` | orta faydasında + 0,09 × Cross/20 |
| Cross | `Cross` | orta sapması σ = 2,0 + 3,5 × (1 − Eff/20) m (20 → 2 m, 5 → 4,6 m) |
| Cross | `SetRestart` | korner vurucusu: 32 m içindeki en iyi Cross |
| Finish | `Shoot` | fin = Eff(Finish) (ceza sahası şutu, bire bir, kesme pası): q = Logistic(Logit(xG) + 0,13 (fin − 12) − 0,12 (gkv − 12) − 0,05 × baskı); kaleyi bulma 0,33 + 0,015 (fin − 10); boş kaleye nişan 0,55 + 0,015 (fin − 10); şut hızı 16 + 10 × fin/20 (+3 uzaktan) ± 2,5 |
| Finish | `Cross` | yerden ortanın alıcısı: 80 m'den ilerideki en iyi Finish (+ U(0, 6)) |
| LongShot | `Shoot` | 25 m'den uzak şutta fin = Eff(LongShot) |
| Heading | `Shoot` | kafa / korner golünde fin = Eff(Heading); kafa şutu hızı 12–16 m/s; xG kafada ×0,5 |
| Heading | `Cross`, `Decide` | havadan ortanın alıcısı: en iyi Heading (+ U(0, 6)); kaleci degajının hedefi en iyi Aerial + Heading |
| Aerial | `FlightResolve` | hava düellosu p = Logistic(0,13 × (Eff_alıcı − Eff_rakip) − (orta 0,85 / pas 0,4)) |
| Aerial | `ReplaceKeeper` | değişiksiz kaleci kaybında kaleye geçen: en yüksek boy + Aerial |
| Defend | `FlightResolve` | yol üstü kesme q = Logistic(0,13 × (Eff − 10)): gövdeden geçen top %90, 1,6 m'de 0,75 q, 2,4 m'de 0,30 q |
| Defend | `Tackles`, `TryFeint` | ikili mücadele (yukarıda) |
| Defend | `Xg` | şutçuya 3,5 m içindeki en yakın rakibin baskısı = Eff(Defend) − 12 (lojite −0,05 × baskı) |
| Defend | `Build` | React (6.3); `AutoSubs`, `ReplaceKeeper` |
| Pace | `Build`, `Move` | MaxSpeed; sürüş çarpanı; hızlanma olasılığı (0,25 + 0,45 × Pace/20) × (1 − 0,5 × yorgunluk) |
| Pace | `Decide` | ara pas faydası × (0,6 + 0,4 × Pace_alıcı/20) |
| FreeKick, Penalty | `SetRestart`, `Shoot` | vurucu seçimi (serbest vuruşta FreeKick − uzaklık × 0,3 / 0,6; penaltıda en iyi Penalty); fin = Eff(FreeKick / Penalty); xG sabit: penaltı 0,76, serbest vuruş 0,06 |
| GkStop | `Shoot` | gkv = Eff(GkStop): q lojitinde −0,12 (gkv − 12) |
| GkAerial | `Shoot` | kafa / korner şutunda gkv = Eff(GkAerial) |

Ek olarak kaleci değişiminde `BestSub` ve `Lineup.AutoPick` yerdeki OVR'yi (`PositionFit.BestAtSlot`) kullanır; bu OVR mevki ağırlıklarıyla hesaplanır ve maç motoruna girmez — yalnız kadro seçimine.

**6.5 Doğrudan okunan ham nitelikler** (bileşiğe girmeden):

| Nitelik | Fonksiyon | Formül |
|---|---|---|
| Decisions | `Gain` | ilk karar süresi × (1,12 − 0,25 × Decisions/20) (20 → ×0,87, 1 → ×1,11) |
| Decisions | `Decide` | tek dokunuş süresi oneTouch = 0,75 − 0,45 × Decisions/20 sn (presçi gelirken bu süre dolunca hemen oynar) |
| Acceleration | `Move` | ivme accel = (3,0 + 2,5 × Acceleration/20) × (1 − 0,25 × yorgunluk) m/s²; hızlanma süresi 1,2 + 1,2 × Acceleration/20 sn |
| Stamina | `Move` | enerji tüketimi × (1,3 − 0,6 × Stamina/20); sprint deposu boşalması × (1,3 − 0,6 × Stamina/20) (tam hızda 8–12 sn) |
| WorkRate | `Build` | topsuz canlılık Tempo (6.3) |
| Marking | `Behave` | adam alma menzili 8 + 10 × Marking/20 m (× satır × Mark; 3.5) |
| Positioning | `Behave` | açıya kaçma: hedef kayması en iyi yana, Positioning/20 > 0,6 ise koşarak (3 m'den uzaksa); markajdan sıyrılma koşusu Positioning/20 > 0,6 ise sprint |
| Dribbling | `TryFeint` | çalım denemesi olasılığı 0,05 + 0,20 × Dribbling/20 (10 → %15, 18 → %23; 8 sn'de bir, 2,6 m'de kovalayan varken) |
| LongPassing | `Pass` | uzun / havadan pas sapması σ = 0,8 + 1,8 × (1 − Eff/20) m (× tempo payı) |
| Tackling | `Tackles` | arkadan müdahale fırsatı × (0,35 + 0,5 × Tackling/20) |
| Aggression | `Tackles` | faul olasılığı × (0,6 + 0,4 × Aggression/20) |

**6.6 Gizli nitelikler:**

| Gizli nitelik | Etki |
|---|---|
| Consistency | maç günü rastgelesi Noise σ = 0,02 + 0,08 × (1 − Consistency/20) (6.2) |
| Dirtiness | faul × (0,8 + 0,4 × Dirtiness/20); kırmızı kart olasılığı 0,005 × (0,5 + Dirtiness/20); sarı 0,11 × (0,7 + 0,6 × Dirtiness/20) × (yaratma evresinde 1,3) × (ev sahibi 0,95 / deplasman 1,05) × (ikinci sarıda 0,40) |
| InjuryProneness | sakatlanacak oyuncu ağırlığı (0,5 + InjuryProneness/20) × (1 + (100 − Energy)/100); takım başına adımda ‰1,3 × 0,5/45 olasılık |
| ImportantMatches, Versatility, kişilik (Adaptability, Ambition, Controversy, Loyalty, Pressure, Professionalism, Sportsmanship, Temperament) | motorda kullanılmaz (Versatility mevki puanı üretiminde) |

**6.7 Boy** (`HeightCm`): Heading, Aerial ve GkAerial bileşiklerine boy payı clamp((boy − 181)/8, −1,5, +1,5) puan; değişiksiz kaleci kaybında kaleye geçecek saha oyuncusu seçiminde boy + Aerial.

**6.8 Durum değişkenleri** (maçtan maça değişir): kondisyon → Energy (6.2–6.3; maç sonunda kondisyon = EnergyEnd); keskinlik (maçla +1 … +6, oynamayınca −1); moral (`MoraleModel`); form (son beş maçın puanı); mevki aşinalığı (bireysel antrenmanla değişir); taktik aşinalığı (Coord ve düğmeler, bölüm 1). Enerji 62 − 0,1 × (dakika − 60) altına inen saha oyuncusu `AutoSubs` ile değiştirilir (58. dakikadan sonra, 5 dakikada bir, giren çıkanın %85'inden iyiyse).

**6.9 Maça yansımayan nitelikler.** Press bileşiği ve GkDist bileşiği hesaplanır ama motorun hiçbir formülünde yoktur (Press yalnız yapay zekânın stil seçiminde, bölüm 5.7); dolayısıyla Teamwork yalnız Press üzerinden, GkKicking ve GkThrowing yalnız GkDist üzerinden tanımlıdır ve maça etkisizdir. Balance, Determination, Leadership, GkEccentricity hiçbir bileşiğe girmez. Pres koşusunun hızı ve dayanıklılığı Pace, Acceleration, Stamina ve WorkRate'ten gelir; kaleci dağıtımının isabeti saha oyuncusuyla aynı pas formülünden (BuildUp / LongPassing — kalecide bunlar EA'dan gelen ham değerlerdir).

**6.10 Puan (rating).** Nitelikler puana olaylar üzerinden yansır: Rating = 6,7 + Points (3–10), canlı puan 6,7 + Points × (0,6 + 0,4 × ilerleme) + sonuç payı. Olay puanları: ikili mücadele / kesme kazanma +0,03, kaybetme −0,02; isabetli şut +0,02; büyük fırsat (q ≥ 0,20) kaçırma −0,15; fırsat yaratma +0,08; gol +0,50 (penaltı +0,30), asist +0,30, takım arkadaşlarına +0,04; yenilen golde kaleci −0,20, defans −0,12, orta saha −0,08, ileri −0,05; kurtarış +0,10 (büyük fırsatta +0,20); faul −0,02, sarı −0,10, kırmızı −0,60. Sonuç payı (sahadaki süreyle orantılı): galibiyet +0,15 (fark başına +0,03, en çok +0,24), mağlubiyet −0,15 (fark başına −0,05, en çok −0,30), gol yememiş kaleci ve defans +0,20, olay dengesi −0,12; 30 dakikadan az oynayanın puanı ×0,6. İyi bitirici daha çok gol, iyi savunmacı daha çok kazanılan mücadele ve kesme üretir; puan buradan gelir, nitelikten doğrudan değil.
