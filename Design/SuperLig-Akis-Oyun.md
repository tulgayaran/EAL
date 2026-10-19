# SuperLig Oyun Akışı — Rutinler, Çağrı Sırası, Karar Noktaları

Bu belge oyunun kodda nereden başladığını, nasıl ilerlediğini ve hangi rutinin ne zaman çağrıldığını anlatır. Amaç kodu takip edebilmektir: her şemada kutuların içinde gerçek sınıf ve yöntem adları vardır (`GameSession.AdvanceDay`, `MatchSim.Play` gibi), metin de aynı adlarla yazılmıştır. Sayısal ayrıntılar (eşikler, çarpanlar, formüller) burada değil, `SuperLig-Tasarim` (oyun tasarımı) ve `SuperLig-MacMotoru` (maç motoru) belgelerindedir; maç motorunun kendi akış şeması ayrı bir belgedir: `SuperLig-Akis-MacMotoru`.

Şemalarda renkler: **mavi** Unity tarafı (ekran, `MonoBehaviour`), **yeşil** çekirdek rutin (`SuperLig.Core`), **turuncu** durum ya da olay, **sarı baklava** karar noktası. Oklar çağrı ya da akış yönüdür; kesikli ok "bir olay / bir sonraki tur" demektir.

## 1. Katmanlar ve dosyalar

Oyun üç katmandır. Çekirdek (`SuperLig.Core`, netstandard 2.1) Unity'ye bağımlı değildir ve bütün oyun kurallarını, dünyayı, komut işlemeyi, maç motorunu, kaydı ve ağı içerir; aynı dosyalar birebir `Assets/SuperLig/Scripts/Core/` altına kopyalanır. Unity katmanı (`Assets/SuperLig/Scripts/Game/`) yalnız ekrandır: kullanıcı eylemini komuta çevirir, çekirdeğin olaylarını dinleyip sayfayı yeniden çizer; hiçbir oyun kuralı burada değildir. Konsol (`SuperLig.Console/Program.cs`) aynı çekirdeği başsız çalıştırıp determinizm ve maç günü testlerini yapar.

| Dosya | Sorumluluk |
|---|---|
| `Core/Commands/GameSession.cs` | Oyun oturumu: dünya + komut işleyici (`Execute`/`ExecuteCore`) + günlük hazırlık bariyeri (`Continue` → `AdvanceDay`) + draft evreleri + transfer / scout / kredi işleri + gelen kutusu (`Post`, `Ask`, `Broadcast`). Oyunun "ana döngüsü" burasıdır. |
| `Core/Commands/Commands.cs` | Komut sınıfları (`ContinueCommand`, `LineupCommand`, `TransferOfferCommand` …), `CommandResult`, `IDayProcessor`. |
| `Core/Model/*` | Veri: `World`, `Club`, `Player`, `Contract`, `Budget`, `Finance`, `Draft`, `Knowledge`, `GameConfig` (ayar sabitleri), `Enums`. |
| `Core/World/WorldBuilder.cs` | Yeni oyun: CSV'den dünya kurulumu (yükleme, kalibrasyon, kura, fikstür, takvim). Yardımcıları `DraftGenerator`, `SquadFiller`, `YouthAcademy`, `EuroDraw`, `DevSquadFiller`. |
| `Core/Data/*` | `PlayerCsvLoader`, `CsvReader`, `FmMerge` (FM23 birleştirme), `PlayerSearch`, `GameLog` (günlük dosyası), `NationFlags`. |
| `Core/Rating/*` | Oyuncu üretimi ve puanlama: `RatingCalculator`, `PositionFit`, `PositionRatingGen`, `PotentialGenerator`, `HiddenAttributeGenerator`, `GkAttributeGenerator`, `MarketValue`, `WageModel`, `StarRating`. |
| `Core/Sim/*` | Sezon sistemleri: `Fixture`, `GameCalendar`, `EuroCompetition`, `DomesticCup`, `Friendlies`, `Lineup`, `Tactic`, `AiTactics`, `Training`, `IndividualTraining`, `Injuries`, `Fitness`, `MoraleModel`, `Finance`, `Negotiator`, `SquadNumbers`. |
| `Core/Sim/Match/*` | Maç motoru: `MatchSim` (motor), `MatchModel` (rapor, olay, kare, girdi), `MatchRatings` (bileşik puanlar, taktik düğmeleri). |
| `Core/Save/SaveGame.cs` | Kayıt dosyası (ikili): `WriteFile` / `ReadFile`, `ToBytes` / `FromBytes` (ağ anlık görüntüsü de aynı biçim). |
| `Core/Net/*` | Çok oyunculu: `NetHost`, `NetClient`, `Transport`, `CommandCodec`, `NetProtocol`. |
| `Game/GameBootstrap.cs` | Unity giriş noktası (`MonoBehaviour`): veri klasörü, dünya kurulumu (arka planda), oturum, komut gönderme (`Send`), kayıt / yükleme, ağ (host / istemci). |
| `Game/UIShell.cs` | Kabuk: sayfa kaydı, menü, üst şerit, CONTINUE düğmesi (`OnContinue`), maç ekranına geçiş (`OpenMatch`), pencereler (`ShowModal`, `Confirm`, `Prompt`), sıcak koltuk devri. |
| `Game/IntroScreen.cs`, `Game/SetupFlow.cs` | Açılış ekranı; yeni oyun kurulum ekranları (menajer sayısı, kimlik, bütçe, lobi). |
| `Game/SaveBrowser.cs`, `Game/ClubLogos.cs`, `Game/MatchAudio.cs` | Kayıt listesi; kulüp armaları; maç sesleri. |
| `Game/Pages/Page.cs` | Sayfa taban sınıfı (`Build`, sekmeler, ortak tablolar / parçalar). |
| `Game/Pages/*` | Sayfalar: `HomeInboxPages` (`HomePage`, `InboxPage`), `SquadPage` (+ `ClubSquadPage`), `TacticsPage`, `TrainingPage`, `SchedulePages`, `CompetitionPage` (+ `CompetitionRules`), `ScoutingPage`, `TransfersPage`, `FinancesPage`, `PlayerPage`, `ComparePage`, `SearchPage`, draft evreleri (`DraftPage`, `AuctionPrepPage`, `AuctionPage`, `NegotiationPage`, `SigningPage`), `MatchPage` (canlı maç) ve `MatchScene` (saha çizimi); yardımcılar `PlayerCols`, `NameLinks`, `Flags`. |

## 2. Açılış: oyun nereden başlıyor

![Açılış ve dünya kurulumu](akis_acilis.svg)

1. **`GameBootstrap.Awake`** sahnedeki tek örnek olur (`DontDestroyOnLoad`), veri klasörünü (`DataDir`: Belgeler\SuperLig) belirler ve eski kayıtları taşır (`MigrateOldSaves`). `Start`, geliştirici bayrağı `skipSetup` açıksa kurulum ekranlarını atlayıp dünyayı hemen varsayılanlarla kurar (`BuildWorldAsync` + `ApplyDefaultSetup`).
2. **`UIShell.Start`** kabuğun girişidir: `GameReady` olayına abone olur; açılış ekranı açıksa `IntroScreen.Begin`, sonra `StartSetup` → **`SetupFlow.Begin`** (kaç menajer, kimlik, bütçe ekranları). Menajer sayısı seçilir seçilmez `SetupFlow` **`GameBootstrap.BuildWorldAsync`** çağırır: `GameConfig.Load` (StreamingAssets/GameConfig.json), CSV yolu (FM23 ile birleştirilmiş dosya varsa o), seed (0 ise saatten) ve `Task.Run(WorldBuilder.Build)` — dünya, kullanıcı kimlik ve bütçe girerken arka planda kurulur.
3. **`WorldBuilder.Build`** sırayla: `PlayerCsvLoader.Load` (kulüpler, oyuncular) → `CalibrateOvr` → eksik verileri üreten jeneratörler (`GkAttributeGenerator`, `PotentialGenerator`, `HiddenAttributeGenerator`, `PositionRatingGen`, `MarketValue`, `WageModel`, `ContractTerms.AssignContractEnds`) → başlangıç morali / kondisyonu / keskinliği → güç grupları (`Club.Best11` eşikleri → `Tier`) → kura (`DrawGroup` ÜST / ORTA / ALT; insan sayısına göre kontenjan) → AI kulüplerinin U21'i (`YouthAcademy.BuildAi`) → insan kulüpleri (kadro boş, draft bekler) → fikstür (`Fixture.Generate`) → takvim (`GameCalendar` + sezon başı, transfer penceresi, maç günleri, sezon sonu olayları). Her adım `GameLog`'a yazılır.
4. **`GameBootstrap.Update`** her karede ağ kuyruklarını (`Host.Poll` / `Client.Poll`) işler ve kurulum görevini yoklar; görev bitince **`new GameSession(world)`** kurar, `SetupCompleted` olayına bağlanır ve `WorldReady` yayınlar.
5. Kurulum ekranı bitince **`GameBootstrap.FinishSetup(data)`** her dolu koltuk için üç komut gönderir: `SetupClubCommand` (ad, kısa ad, renkler, stadyum, arma), `SetBudgetCommand`, `SetupDoneCommand`. Ağda host yalnız kendi koltuğunu, istemci yalnız kendisininkini gönderir.
6. Dolu koltukların hepsi `SetupDone` olunca çekirdek **`GameSession.FinishSetup`** çalıştırır: karşılama ve kurulum raporu mesajları, **`DraftGenerator.Start`** (scout havuzu ve koltuk durumları), `SetupComplete = true`, `SetupCompleted` olayı → `GameBootstrap.OnSetupCompleted` → `GameReady`.
7. **`UIShell.OnGameReady`** oturumun olaylarına bağlanır (`DayAdvanced`, `ReadyChanged`, `SessionReplaced`, `RemoteApplied`, `LobbyChanged`, `NetDisconnected`), menüyü ve üst şeridi kurar ve **`StartPage`** ile açılış sayfasını seçer: draft sürüyorsa evresine göre draft / auction-prep / auction / signing, değilse home.
8. **Kayıt yükleme** aynı yere çıkar: `UIShell.OnLoad` → `GameBootstrap.LoadGameFromFile` → `SaveGame.ReadFile` (yeni `GameSession`) → `SessionReplaced` → `UIShell.OnSessionReplaced` → `OnGameReady`.

## 3. Komut döngüsü: her değişiklik bir komuttur

![Komut döngüsü](akis_komut.svg)

Oyun durumunu (dünyayı) yalnız komutlar değiştirir; ekran dünyayı doğrudan yazmaz. Her sayfa kullanıcı eylemini bir `Command` nesnesine çevirip **`GameBootstrap.Send(cmd)`** çağırır. `Send` koltuğu damgalar ve ağ kipine göre yönlendirir: tek oyunculuda doğrudan **`GameSession.Execute`**, host'ta **`NetHost.Submit`** (önce kendi oturumunda uygular, sonra aynı komutu istemcilere yayınlar), istemcide **`NetClient.Submit`** (host'a gönderir, yanıtı bekler; host uygulayınca komut geri yayınlanır ve istemci de kendi kopyasında aynı sırayla uygular — determinizm bu sayede korunur). `Execute` koltuğu doğrular, komutu günlüğe yazar ve **`ExecuteCore`**'a geçer; `ExecuteCore` tek bir `switch`tir ve her komut türünü ilgili özel rutine dağıtır:

| Komut grubu | Komutlar | Çağrılan rutin / etki |
|---|---|---|
| Gün | `ContinueCommand`, `CancelContinueCommand` | Hazırlık bayrağı; herkes hazırsa `AdvanceDay` (bölüm 5). Gelen kutusunda yanıt bekleyen soru, boş antrenman haftası ya da maç günü kadro sorunu (`LineupProblem`) varsa reddedilir. |
| Kurulum | `SetManagerName`, `SetupClub`, `SetBudget`, `SetupDone` | Kulüp kimliği, bütçe payları; hepsi bitince `FinishSetup`. |
| Draft | `DraftToggle`, `DraftPicksSubmit`, `DraftSubmit`, `LoanDecide`, `Loan`, `AuctionBid`, `NegotiateOffer` / `Drop` / `Done`, `SignToggle` / `Years` / `Submit` | Bölüm 4'teki evre rutinleri. |
| Kadro / taktik | `LineupCommand` → `LineupMove`, `TacticCommand` → `TacticMove`, `TrainingCommand`, `TrainingTacticCommand`, `IndividualTrainingCommand` | `Lineup.MoveTo` / `Swap` / `SetFormation`, taktik yuvaları, haftalık antrenman tablosu, bireysel antrenman hedefi. |
| Transfer / scout | `TransferOffer`, `TransferWithdraw`, `Shortlist`, `ScoutPlayer`, `Friendly`, `InboxReply` | `TransferOffer` (teklif → `TransferDeal`, pencere açılınca katılır), `ScoutPlayer` (`ScoutTerms` → görev), `Friendlies.Arrange` / `Cancel`, `Reply` (gelen kutusundaki evet / hayır). |
| Maç içi | `MatchSub`, `MatchTactic`, `MatchInstructions`, `MatchMove` | `RecordMatchCommand`: `World.MatchCommands`'a sahiplik numarasıyla yazılır (bölüm 6). |

Her komut bir `CommandResult` döndürür (`Ok` / `Message`); ret ekranda uyarı ya da toast olur. Dünyayı değiştiren komutlar olay da yayınlar: `ReadyChanged` (üst şerit yenilenir), `DayAdvanced` (`UIShell.OnDayAdvanced` → `Rebuild`: açık sayfa yeniden çizilir), ağda `RemoteApplied` (başka koltuğun komutu uygulandı → `UIShell.OnRemoteApplied`: evre değişimi toast'u, sayfa yenileme). Sıcak koltukta (aynı ekranda sırayla birkaç menajer) `UIShell.SwitchSeat` yerel koltuğu değiştirir ve `ShowHandover` devir perdesini gösterir; `GameSession.NextUnreadySeat` sıradaki menajeri bulur.

## 4. Kuruluş draft'ı

![Kuruluş draft'ı](akis_draft.svg)

Draft `World.Draft` (`DraftState`) üstünde bir durum makinesidir; `Stage` (`Lists` → `AuctionPrep` → `Auction` → `Negotiation` → `Done`) ve koltuk başına `Phase` / bayraklarla ilerler. Draft sürerken gün ilerlemez: `UIShell.OnContinue` CONTINUE'yu evreye göre yönlendirir (liste gönderilmediyse draft sayfası, kredi sorusu yanıtlanmadıysa auction-prep, sıra sendeyse auction, imza bitmediyse signing / negotiation), sıcak koltukta sıradaki koltuğa geçer.

1. **Listeler.** `FinishSetup` → `DraftGenerator.Start`: her koltuk `Phase = PrePicks`. `DraftToggle` listeye ekler / çıkarır (`DraftProblems`, `DraftBudgetWarning` sayfada denetler), `DraftPicksSubmit` ön seçimleri kapatır ve scout listesini (`Offered`) kurar (`Phase = Scouting`), `DraftSubmit` listeyi gönderir. Herkes gönderince (`Draft.AllSubmitted`) **`StartAuction`** çakışan oyuncuları (birden çok kulübün istediği) açık artırma listesine ayırır; çakışma yoksa doğrudan `AfterListsResolved(false)` → `StartNegotiation`.
2. **Kredi sorusu (`AuctionPrep`).** `LoanDecide` / `LoanMove` (`LoanLimit`, `LoanRemaining`); herkes yanıtlayınca (`AllLoansDecided`) **`OpenAuction`**.
3. **Açık artırma.** `OpenAuctionItem(k)` maddeyi açar, `AuctionBid` (yükselt / pas) `NextBidderSeat` ile sırayı döndürür, herkes pas geçince **`SettleAuctionItem`** (kazanan kulübe transfer kaydı, bütçe düşer); son maddeden sonra **`FinishAuction`** → `AfterListsResolved(true)`.
4. **Yeni liste turu ya da imza.** `AfterListsResolved`: çakışma vardıysa ve `ListRound < DraftListRoundsMax` ise **`StartListRound`** (listeler yeniden açılır, önceki turdan kalanlar onaylı; çakışma olmayan tura kadar döner); değilse **`StartNegotiation`**.
5. **Pazarlık / imza.** `GameConfig.DraftDirectSigning` açıksa doğrudan imza: `SignToggle`, `SignYears`, `SignSubmit` (`SigningTerms`, `SigningTotals`, `SigningProblems`); kapalıysa pazarlık: `NegotiateOffer` → **`Negotiator.Offer`** (teklif / istek farkı, şans), `NegotiateDrop`, `NegotiationDone`. Herkes bitirince (`AllNegotiationsDone`) **`FinishDraft`**.
6. **`FinishDraft`**: `SquadFiller.Run` (lig kulüpleri sizin aldıklarınızın yerine ikame alır, kadrolarını hedef büyüklüğe tamamlar), insan kulüplerine U21 (`YouthAcademy.Build`), scout listesi sabitlenir (`ScoutedPlayerIds`), Avrupa kupaları ve FA Cup kuraları (`EuroDraw.Run`, `EuroDraw.RunFaCup`), sezon başı sakatlıkları (`SeedStartInjuries` → `Injuries.SeedClub`), forma numaraları (`SquadNumbers.Assign`), hazırlık maçı sorusu (`EnsurePreSeasonQuestion` → `Friendlies.AssistantPreSeason`), ilk antrenman haftası (`AskTrainingWeeks`). `Stage = Done`, `Resolved = true`; bundan sonra CONTINUE günü ilerletir.

## 5. Günlük döngü: CONTINUE → AdvanceDay

![CONTINUE düğmesi](akis_continue.svg)

Sezon boyunca oyunun kalbi tek bir düğmedir. **`UIShell.OnContinue`** önce ekran tarafında engelleri denetler: draft sürüyorsa evreye yönlendirir; gelen kutusunda yanıt bekleyen soru ya da doldurulmamış antrenman haftası varsa (`PendingResponse`) inbox'a götürür; koltuk zaten hazırsa düğme geri alır (`CancelContinueCommand`); maç günü kadro sorunu varsa (`LineupProblem`: sakat / cezalı oyuncu ilk 11'de, eksik oyuncu, kaleci yok) Tactics'e yönlendirir; bugün maç varsa ve izlenmediyse (`MatchPending`) önce **`OpenMatch`** ile maç ekranı açılır (bölüm 6) — CONTINUE o ekrandan `AfterMatch` ile döner. Engel yoksa **`ContinueCommand`** gider; çekirdek aynı denetimleri kendisi de yapar (ekran atlatılamaz), koltuğu hazır işaretler ve **`AllReady`** olunca **`AdvanceDay`** çalışır. Çok oyunculuda herkesin hazır olması beklenir; sıcak koltukta `NextUnreadySeat` → `SwitchSeat` ile sıradaki menajere geçilir.

![AdvanceDay adımları](akis_advanceday.svg)

**`GameSession.AdvanceDay`** biten günü kapatıp yeni günü açar; sıra sabittir ve her adım deterministiktir (ağda her uçta aynı sonuç):

1. **`PlayMatchesOfDay`** — biten günün oynanmamış maçları (lig, Avrupa, FA Cup, hazırlık; `MatchesOn(today)`) tek `MatchSim` ile sırayla oynanır ve `ApplyResult` ile işlenir; insan kulüplerinin maçı gelen kutusuna özet olarak düşer (bölüm 6).
2. **`DailyCondition`** — maç oynamayan sağlıklı oyuncuya günlük kondisyon (antrenman seanslarına göre), form düşüşü; Avrupa rakipleri dâhil bütün kulüpler.
3. **`Calendar.AdvanceDay`** — takvim bir gün ilerler (`DayIndex`, `Today`).
4. **`CompleteScoutAssignments`** — süresi dolan scout görevleri rapora dönüşür (`Knowledge` güncellenir, gelen kutusu). **`CompleteDueDeals`** — pencere açılınca katılacak transferler tamamlanır (`CompleteDeal`: oyuncu kulübe geçer, sözleşme). **`ChargeLoanInterest`** — ayın 1'inde kredi faizi kasadan düşer.
5. **`Finance.Daily`** — her lig kulübü için günlük gelir / gider defteri (maç günü hasılatı, maaşlar, yayın geliri vb.; `Finance.Book` / `Log`).
6. **`AdvanceEuroCompetitions`** — `AdvanceFaCup` (`DomesticCup.TryAdvance`: tur bitti → kura / final → şampiyon) ve her Avrupa kupası için `EuroCompetition.TryAdvance` (lig evresi bitti → play-off ve eleme kuraları, final → şampiyon); insanlara kura / eleme mesajları.
7. **Taktik aşinalığı** — her lig kulübü için `Training.TacticalSessions` (biten günün seansları) ve `Tactic.DayTick` (çalışılan yuva artar, diğerleri azalır, etkin taktik maç günü artar).
8. **Bireysel antrenman** — insan kulüplerinin oyuncuları: `IndividualTraining.DayTick` (yeni mevki öğrenme) ve `FocusDayTick` (ek nitelik odağı); eşik geçişlerinde gelen kutusuna mesaj.
9. **`Injuries.DayTick`** — süresi dolan sakatlıklar iyileşir (mesaj).
10. **Takvim olayları** — `Calendar.EventsOn(today)` (sezon başı / sonu, pencere açılış / kapanış, maç günü) `Broadcast` ile herkese; **Pazartesi** ise `AskTrainingWeeks` (haftalık antrenman tablosu boşsa soru + gün kilidi); `DayProcessors.OnDayStart` (takılabilir günlük işler; bugün boş).
11. **`DayAdvanced`** olayı → `UIShell.OnDayAdvanced`: üst şerit (tarih, kasa, hazır durumu) ve açık sayfa yeniden çizilir.

## 6. Maç günü

![Maç günü](akis_macgunu.svg)

Maç günü iki yoldan geçer ve ikisi de aynı motoru aynı girdilerle çalıştırır. **Girdi** her iki yolda `GameSession.MatchInputs(m)`'den gelir: insan kulübü için etkin taktik ve dizilişi (diziliş sorunluysa aynı dizilişle `Lineup.AutoPick`), yapay zekâ için **`AiTactics.Prepare(world, club, opponent)`** (rakibe göre stil / mentalite ve `Lineup.AutoPick` ile ilk 11); seed **`MatchSim.SeedFor(world, m)`** (dünya seed'i, maç tuzu, tarih, kulüpler, yarışma, tur).

**Canlı ekran (`MatchPage`)** yalnız gösterim içindir. `Setup` günün her maçı için bir `Runner` kurar (`new MatchSim(World)`, izlenen maçta `KeepFrames = true`) ve `Engine.Begin` çağırır; önce seremoni (`StartIntro` / `IntroTick` / `ShowLineupCard` / `EndIntro`), sonra her karede **`Tick`**: gösterim saati hıza göre ilerler (haylayt içinde normal, haylayt arasında `EnterSkip` ile hızlı; `NextHighlight`, `HighlightStart` / `HighlightEnd`, `EnterHighlight`), her motor gösterim saatinin `Lookahead` kadar önünde **`Engine.Step`** ile ilerletilir, `MatchScene.Update` + `ApplyScene` kareleri çizer, olaylar / skorlar / istatistikler / tablo yenilenir, `PlayKicks` sesleri verir, `LogTick` maç kaydını yazar. Kullanıcının maç içi işlemleri (`MatchSub`, `MatchTactic`, `MatchInstructions`, `MatchMove`) komut olarak gider, `RecordMatchCommand` ile `World.MatchCommands`'a sahiplik numarasıyla yazılır ve **`ApplyNewCommands`** aynı kaydı canlı motora o sahiplik gelince uygular (`ApplySub`, `ApplyTactic`, `ApplyInstructions`, `ApplyMove`). Devre arasında ekran durur (`HalfTimeReached`), bitişte `ShowFullTimeModal` → CONTINUE → `UIShell.AfterMatch` (`MatchWatched`, ana sayfa, `OnContinue`).

**Gün sonu (`PlayMatchesOfDay`)** sonucu dünyaya işleyen tek yerdir: `MatchSim.Play(h, a, seed, MatchCommandsFor(m))` maçı baştan sona koşar (aynı seed + aynı komut kaydı = izlenen maçla aynı sonuç), **`ApplyResult`** skoru, golleri, oyuncu istatistiklerini (`Apps`, `Goals`, `Assists`, `RecentRatings`), kondisyonu (`EnergyEnd`), keskinliği, sakatlıkları (`Injuries.Make` / `Apply`) ve kart cezalarını (`BanMatches`, sarı birikimi) yazar, **`MoraleModel.AfterMatch`** morali günceller; sonra komut kaydı temizlenir ve insan kulüplerine özet mesaj gider. Motorun kendi içi `SuperLig-Akis-MacMotoru` belgesindedir.

## 7. Karar mekanizmaları: kim neye karar veriyor

| Karar | Rutin | Nerede | Ne zaman |
|---|---|---|---|
| Yapay zekâ ilk 11 ve diziliş | `Lineup.AutoPick(world, club, formation)` | `Sim/Lineup.cs` | `MatchInputs` (her maç), sorunlu insan dizilişi |
| Yapay zekâ taktiği (stil, mentalite) | `AiTactics.Prepare(world, club, opponent)` | `Sim/AiTactics.cs` | `MatchInputs` (her maç, rakibe göre) |
| Maçın akışı, skor | `MatchSim` (`Behave`, `Decide`, `Shoot` …) | `Sim/Match/MatchSim.cs` | `PlayMatchesOfDay`, canlı ekran |
| Maç içi otomatik değişiklik | `MatchSim.AutoSubs` / `BestSub` | `MatchSim.cs` | 58. dakikadan sonra, top ölüyken, 5 dakikada bir |
| Oyuncu puanı | `MatchSim.RefreshResultPts` / `Finish`, `PlayerMatch.RatingAt` | `MatchSim.cs`, `MatchModel.cs` | her adım (canlı), bitişte |
| Transfer pazarlığı | `Negotiator.Open` / `Offer` / `Gap` | `Sim/Negotiator.cs` | draft pazarlığı, sezon içi `TransferOffer` |
| Transfer penceresi ve anlaşmalar | `TransferOffer`, `CompleteDueDeals`, `CompleteDeal` | `GameSession.cs` | komutla; her gün |
| Scout raporu | `ScoutPlayer` (`ScoutTerms`), `CompleteScoutAssignments`, `Knowledge` | `GameSession.cs`, `Model/Knowledge.cs` | komutla; görev dolunca |
| Günlük kondisyon / form | `DailyCondition`, `ApplyResult` | `GameSession.cs` | her gün, maç sonrası |
| Sakatlık | `Injuries.Make` / `Apply` / `DayTick` / `SeedClub`; motor `InjuryCheck` | `Sim/Injuries.cs`, `MatchSim.cs` | maçta, sezon başı, iyileşme her gün |
| Moral | `MoraleModel.AfterMatch` / `Daily` / `Set` | `Sim/MoraleModel.cs` | maç sonrası, günlük |
| Antrenman etkisi | `Training.TacticalSessions`, `Tactic.DayTick`, `IndividualTraining.DayTick` / `FocusDayTick` | `Sim/Training.cs`, `Sim/Tactic.cs`, `Sim/IndividualTraining.cs` | her gün (`AdvanceDay`) |
| Finans | `Finance.Daily` / `Book` / `Log`, `ChargeLoanInterest`, `LoanLimit` | `Sim/Finance.cs`, `GameSession.cs` | her gün, ayın 1'i |
| Kupalar | `EuroCompetition.Create` / `TryAdvance`, `DomesticCup.Create` / `TryAdvance`, `EuroDraw.Run` / `RunFaCup` | `Sim/EuroCompetition.cs`, `Sim/DomesticCup.cs`, `World/EuroDraw.cs` | draft kapanışı (kura), her gün (tur geçişi) |
| Hazırlık maçları | `Friendlies.AssistantPreSeason` / `CandidatesFor` / `Validate` / `Arrange` / `Cancel` | `Sim/Friendlies.cs` | draft kapanışı, `FriendlyCommand` |
| Dünya kurulumu | `WorldBuilder.Build`, `DrawGroup`, `CalibrateOvr`, jeneratörler | `World/WorldBuilder.cs`, `Rating/*` | yeni oyun |
| Draft havuzu ve ikameler | `DraftGenerator.Start`, `SquadFiller.Run`, `YouthAcademy.Build` / `BuildAi` | `World/*` | kurulum, draft kapanışı |
| Gün ilerleyebilir mi | `PendingResponse`, `LineupProblem`, `AllReady` | `GameSession.cs` | her CONTINUE |

## 8. Gelen kutusu, kayıt, ağ

**Gelen kutusu** koltuk başına bir listedir (`GameSession.Inbox[seat]`). Çekirdek her yerden `Post(seat, kind, title, body)` ile bilgi mesajı, `Ask(seat, kind, title, body, actionKey)` ile yanıt bekleyen soru, `Broadcast` ile herkese mesaj bırakır; kullanıcı `InboxReplyCommand` ile yanıtlar (`Reply` → `actionKey`'e göre iş: antrenman haftası, hazırlık maçı, kredi vb.). Yanıtlanmamış soru (`PendingResponse`) günü kilitler. Ağda her istemci yalnız kendi kutusunu alır.

**Kayıt.** `UIShell.OnSave` → `GameBootstrap.SaveGameToFile(name)` → `SaveGame.WriteFile(path, session, localSeat)` (ikili; `ToBytes` aynı biçimi ağ anlık görüntüsü için üretir). Yükleme bölüm 2'deki yoldur. Yalnız host kaydeder / yükler; istemci yeni oturumu anlık görüntüyle alır (`SessionReplaced`). Her oyun ayrıca `GameLog` ile `SuperLig.log` dosyasına kurulum raporunu, her komutu ve her günün olaylarını yazar; maç kaydı dosyaları canlı maçta `MatchPage.LogOpen` / `LogTick` / `LogClose` ile `Documents\SuperLig\MatchLogs\` altına düşer.

**Ağ.** `GameBootstrap.StartHost` (`NetHost` + `Transport`) ve `JoinAsync` (`NetClient.WaitJoin`); lobi (`Lobby`, `LobbyChanged`), yeniden bağlanma (`Reconnect`), kopma (`NetDisconnected`). Komut yolu bölüm 3'tedir; her uç `GameSession.StateHash` ile durumunu karşılaştırır, fark çıkarsa istemci `NetClient.RequestResync` ile anlık görüntü ister ve oturumu değiştirir. `Update` içindeki `Poll` çağrıları ağ olaylarını ana iş parçacığına taşır.

## 9. Ekran kabuğu kısa haritası

`UIShell` sayfaları (`Page` türevleri) bir listede tutar ve `Show(page, tab)` / `ShowPage(id)` / `Open` / `Back` (geçmiş yığını) ile gezer; `BuildMenu` kenar menüsünü, `RefreshTopbar` üst şeridi (tarih, kulüp, kasa, hazır durumu, CONTINUE) kurar; `Rebuild` açık sayfayı yeniden çizer (gün ilerleyince, uzaktan komut gelince). Pencereler `ShowModal` / `CloseModal`, `Confirm`, `Info`, `Prompt`, `Toast`. Maç ekranı tam ekrandır: `OpenMatch` günün `MatchPage` örneğini korur (EXIT ile çıkıp PLAY MATCH ile aynı yerden dönülür), `SetChrome(false)` kenar çubuğu ve şeridi gizler. Sayfaların içi (tablolar, saha çizimleri, sürükle-bırak) kendi dosyalarındadır ve hepsi aynı kuralı izler: durumu dünyadan okur, değişikliği komutla gönderir, olay gelince yeniden çizer.
