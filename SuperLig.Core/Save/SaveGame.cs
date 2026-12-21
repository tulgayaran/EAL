using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;

namespace SuperLig.Core.Save
{
    /// <summary>
    /// TAM KAYIT (karar: seed'den yeniden kurma yok; yüklenince her şey dosyadan gelir, CSV/GameConfig değişse de kayıt aynı kalır).
    /// Biçim: ikili (BinaryWriter, UTF-8 metinler) + GZip; dosya uzantısı .slsave. Başlık: "SLSV", sürüm, kayıt zamanı, açıklama.
    /// Sürüm artınca eski dosyalar için Read'de dallanma yapılır. Kayıt yalnızca host'ta (ağ gelince).
    /// İçerik: ayarlar, takvim (+olaylar), TÜM kulüpler (kimlik, bütçe, kasa, kadro, tanınan/red listeleri, ilk 11), TÜM oyuncular
    /// (kimlik, 42 nitelik, 13 gizli, kulüp, OVR düzeltmesi, potansiyel, PA aralığı, değer, maaş, sezon durumu, istatistik), fikstür,
    /// draft durumunun tamamı (listeler, açık artırma, pazarlıklar, transferler), oturum (dolu koltuklar, gelen kutuları, sıcak koltuk).
    /// </summary>
    public static class SaveGame
    {
        public const string Extension = ".slsave";
        private const string Magic = "SLSV";
        /// <summary>Açılabilen en eski kayıt sürümü: 120 ile oyuncu verisi FM27'ye geçti (47 nitelik, CA'dan OVR) — daha eski kayıtlar başka bir nitelik düzeniyle yazılmıştır ve açılmaz.</summary>
        public const int MinVersion = 120;
        private static string TooOld(int version) => $"old save (version {version}): made before the FM27 player data, cannot be loaded";
        private const int Version = 159;   // 159: A takımla çalışma günleri.
          // 158: gol türleri.
        // 157: etkin süre ve oyuncu aralıkları, yarım saniyelik adımlarla.
        // 156: oyuncu özetinde ihraç nedeni (bayrak bitleri 4–5)
        // 155: bağlı kadro işlemleri ve iptal kimliği
        // 154: individual roles, duties and practice
          // 153: başlama vuruşu damgası (GameSession.KickoffStamp — dondurulmuş maç girdilerinin özeti; anlık görüntüyle bağlanan kopya host'un damgasını taşır; eski kayıtta 0) · 152: eleme maçında uzatma ve penaltı atışları — Match.ExtraTime ve atış skoru (Match.PensHome / PensAway; eski kayıttaki maçlarda uzatma yok, atış yok: −1) · 151: scout aramasının yıldız aralığı — ScoutSearch.CaMin / CaMax / PaMin / PaMax (yarım yıldız, bayt; 147–150 kayıtlarındaki kadroya göre seviye yüklemede alt yıldız sınırına çevrilir — ScoutJobs.LegacyLevelStars) · 150: rakip raporu scoutun işi — InboxMessage.OppositionReport (maç günü mesajı raporu taşıyor mu; eski kayıttaki maç günü mesajlarında true), Club.OppositionScoutedKey kalktı (147–149 kayıtlarında okunup atılır) · 149: koç işleri — Club.CoachJobs (koç → işlerinin maskesi) ve CoachJobsSet (eski kayıtta yok: insan kulübünde ilk dağıtım yüklemede yapılır — Sim.CoachJobs.Sync) · 148: emeklilik kurası — Player.RetireAge (son sezonun yaşı; eski kayıtta 0: yüklemede 34 yaşında ve üstündekilere çekilir — Sim.Retirement.Plan) · 147: scout işleri — Club.OppositionScoutId / OppositionScoutedKey / ScoutDefaultsDone / ScoutSearchSeq ve talimatlı aramalar (Club.ScoutSearches: ölçütler, bölge, haftalar, bulunanlar; eski kayıtta yok: oyun başı ataması yüklemede yapılır — Sim.ScoutJobs.EnsureDefaults) · 146: arka plan liglerinin maçlarında da maç sonu özeti (rakip raporu her ligin kulübünde; eski kayıtta lig maçının özeti yok) · 145: maç sonu özetinde rakip raporunun sayıları — takım satırında Tackles / Dribbles / Offsides / Blocked ve oynanan şekiller (MatchSummary.Shapes; eski kayıtta yok: 0 / boş) · 144: Carabao Cup ve Community Shield — World.LeagueCup / CommunityShield ve arşivde aynıları (eski kayıtta yok: ilk sezon geçişinde kurulur) · 143: Player.FocusFrom (ek odağın başlangıç değeri — PROGRESS çubuğu 0'dan başlar; eski kayıtta 0) · 142: Player.RestUntilDay (oyuncu başına dinlenme: takım antrenmanına çıkmadığı son gün; eski kayıtta −1) · 141: biçim aynı — scout listesi de rapor sayılır: eski kayıtta (v140 dahil) listedeki ve hakkında bilgi olan oyunculardan tarihi olmayanlar kaydın gününü alır (Sim.ScoutAge.StampExisting) · 140: scout raporlarının tarihi ve eskimesi — Club.ScoutStamps (oyuncu → son raporun günü, sıradaki kademe düşüşünün günü, düşen kademe sayısı; eski kayıtta scout bilgisi olan oyuncular kaydın gününü alır: Sim.ScoutAge.StampExisting) · 139: sezon önizlemesi — World.SeasonPreview ve SeasonArchive.Preview (yıl, gün, tahmini sırayla kulüp ve oran; eski kayıtta yok: önizleme gelecek sezonun başında yayımlanır) · 138: scout görüşleri — Club.ScoutViews (oyuncu → son rapor veren scout + Judging nitelikleri) ve ScoutAssignment.ScoutId (görevi yapan scout; eski kayıtta 0, görüş kaydı yok: kulübün scout seviyesi geçer); 137: bilgi payları — WorldSettings.KnowShares (scout listesindeki full / good / fair payları, kalan poor; eski kayıtta 13 / 40 / 47: oyun kendi paylarıyla sürer); 136: kaliteli havuz — Club.PoolBest11 (havuz kulübünün verideki tam kadrosundan saklanan gücü; eski kayıtta 0: güç kadrodan hesaplanır); 135: kulüp verisi — Club.Reputation (FM27'nin itibarı; eski kayıtta 0: itibar yerine kadro gücü); 134: oyuncu havuzu — Club.PoolOnly (havuz kulübü); eski kayıtta hiçbir kulüp havuz kulübü değildir; 133: oyuncunun seçimi — TransferDeal.Chosen (eski kayıtta imzalanmış alım seçilmiş sayılır: o sürümde imza oyuncuyu bağlıyordu); 132: yapay zekâ kulüplerinin pazarı — Club.AiBudget / AiBudgetSeason / AiBuysLeft / AiWindow, World.AiTransfers, World.AiMoves; eski kayıtta boş (bütçe ilk gün ilerleyişinde kurulur); 131: Club.ScoutFactors (bir haftalık scout görevlerinin vardığı yer: oyuncu → belirsizlik çarpanı tavanı); eski kayıtta boş; 130: menajer tatili (Club.MgrHoliday — tatilde mi, gidiş ve dönüş günü, teklif seçeneği, yalnız listedekiler, taktik ve kadro kullanımı; yalnız insan kulübünde yazılır); eski kayıtta tatil yok, seçenekler varsayılan; 129: maç formu günlüğü (Player.SharpLog — son 8 günün gün sonu değeri; SHP'nin yönü); eski kayıtta boştur; 128: genç kalıpları (World.TemplatesOf — U18 kuşaklarının girişteki kopyası; tasarım §8 "Üretilmiş gençler"); eski kayıtta kalıp yoktur (o kuşaktan üretim olmaz); 127: U18 listesi (World.Academy — giriş yılına göre gençler; tasarım §8 "Yıllık genç girişi"); eski kayıtta liste boştur (genç girişi olmaz); 126: emeklilik (tasarım §2.9) — oyuncunun açıklaması (Player.Retiring) ve futbolu bırakanların listesi (World.RetiredPlayers; oyuncu kaydıyla aynı biçim); eski kayıtta açıklama ve emekli yok; 125: gerçek personel ve iki bütçe (tasarım §7.0, Finans §1) — personel kaydı sıkı biçimde (nitelikler bayt; kalite yazılmaz, niteliklerden hesaplanır) ve kişinin verideki kulübünün adıyla (Staff.ClubName), kulübün personel bütçesi (Club.StaffBudget) — sürüm 124 ve öncesi kayıtta yapay zekâ kulüplerinin personeli yoktur (çarpanları ×1,00), personel üretilmiş havuzdandır ve personel bütçesi 0'dır; 124: arşivde arka plan liglerinin biten sezonu (SeasonArchive.Leagues: son tablo, çıkan ve düşen kulüpler) ve Championship'ten düşenler (ChampionshipRelegatedIds; tasarım §2.11) — sürüm 123 ve öncesi kayıtta biten sezonların lig tabloları yoktur; 123: arka plan ligleri (World.Leagues: lig, kulüpleri, günü, fikstürü — sıkıştırılmış maç kaydı, özet yok; tasarım §2.11) — sürüm 122 ve öncesi kayıtta lig yoktur (yalnız Premier League ve Championship oynanır); 122: kanat bek puanları (Player.WingBackR / WingBackL; FM27'nin WBR / WBL puanı) — sürüm 121 ve öncesi kayıtta alan 0'dır, puan türetilir; 121: lig seçimi (WorldSettings.SelectedLeagues) ve DraftTransfer.FromYouth — sürüm 120 kayıtta seçim yok (null), FromYouth false; 120: oyuncu verisi FM27 (nitelik dizisi 47 değer; daha eski kayıt açılmaz — MinVersion); 119: gelişim kaydı (Player.DevLog, World.DevStartMonth — eski kayıtta boş / 0: grafik ilk adımdan başlar); 118: değerin ölçüsü (Player.ValueOvr — eski kayıtta 0: ilk aylık gelişim adımı yazar); 117: biten sezonların arşivi (World.History — eski kayıtta boş); 116: Championship play-off'u (World.ChampionshipPlayoff — eski kayıtta yok: Championship'in lig maçları bitince kurulur); 115: yapay zekâ kulübünden alımın ikamesi (TransferDeal.ReplacementId — eski kayıtta 0: ilk gün ilerleyişinde aranır); 114: sakatlıktan dönüş işareti (Player.BackFromInjury — eski kayıtta false); 113: kayıt konuşması (Player.RegTalkDay, RegPromiseCloses, RegUpsetDrop, RegUpsetDays — eski kayıtta 0); 112: sakatlığın iğneli olduğu (Injury.InjectionUsed — sakatlık başına tek iğne; eski kayıtta false); 111: kadronun boş yerleri (Lineup.Vacant: ilk 11'den çıkarılan oyuncunun dizilişte boş kalan yeri; yuva başına sayı + yer kodları; eski kayıtta yok); 110: oynama süresi konuşmasının kura sayacı (Player.PlayTalkTries; eski kayıtta 0). Player.PlayTalkFrom eski PlayTalkQuiet'in yerinde okunur (gün indeksi); 109: form yıldızı (Player.FormStar / FormRated / LastRatedOn; eski kayıtta yok — sayım sıfırdan başlar); 108: oynama süresi konuşması, küskünlüğü ve söz (Player.PlayTalkDay / PlayTalkQuiet / PlayUpsetDrop / PlayUpsetStep / PromiseLeft / PromiseNeed; eski kayıtta yok); 107: liste konuşması ve küskünlüğü (Player.ListTalkKind / ListTalkDay / ListUpsetDrop / ListUpsetDays; eski kayıtta yok); 106: teklif geçmişi (TransferBid.Steps, LoanBid.Steps — masaya konan her teklif ve karşı teklif; eski kayıttaki tekliflerde yok); 105: maç sonu özeti (Match.Summary — takım sayıları ve oyuncu satırları; eski kayıttaki maçlarda yok); 104: Tactical seansı çalışmasının kaynağı (TacticalWork.Src — taktik yuvası / önceki seans / elle); 103: World.AiLeagueMean / AiLeagueSd (yapay zekâ stil ölçüsü dünyada — her bilgisayarda aynı) ve koltuk başına maç ekranı saniyesi (yeniden bağlanan kaldığı yerden); 102: GameSession.SeatTokens (koltuk kimlikleri — yüklenen çevrimiçi oyunda herkes kendi koltuğuna); 101: Club.SetPieceTakers (duran top listeleri: penaltı, serbest vuruş, korner); 100: Club.HomeKit / AwayKit (forma deseni); 99: kiralık — World.LoanBids (Model.LoanBid) ve World.Loans (Model.PlayerLoan); 98: InboxMessage.PlayerId (transfer mesajının oyuncusu — bilgi şeridi); 97: sözleşme süresi isteği — TransferDeal.YearsAsk / YearsPush / YearsDrops; 96: teklif öncesi ilgi — World.Interests (Model.SaleInterest); 95: alımın onay adımı — TransferDeal.Confirmed / ConfirmOn / DelaysLeft / CalledOff (v94 ve öncesinin anlaşılmış alımı onaylanmış okunur: tutarı bütçeden ayrılmıştı); 94: oyuncu satışı — TransferBid.Ceiling / Bumped (yapay zekâ alıcının gizli tavanı, rakip primi), Player.OfferedOn / OfferPrice (kulüplere önerme); 93: kilit alanları kalktı (teklif şartlarında bonservis / kalem kilidi ve pazarlıksız işareti, sözleşme şartlarında satır ve kalem kilidi — eski kayıtta okunur, kullanılmaz); 92: sözleşme kaleminde kilit (ContractItem.Locked), menajer ücretinin masadaki isteği ve iniş sayısı (TransferDeal.AgentAsk / AgentDrops); 91: sözleşme şartları (TransferDeal.Offer / Counter / Agreed) ve oyuncunun sözleşme kalemleri (Player.Clauses); 90: TransferBid.TalksOn (oyuncuyla sözleşme görüşmesinin açılacağı gün); 89: TransferBid.Draw, DrawBase ve Talked (kura sırası, kuranın çekildiği teklif, kulüp görüşmeye girdi); 88: teklifte ret sonrası bekleme günü yok (TransferBid.RetryOn kaldırıldı); 87: kulübe transfer teklifleri (World.Bids — şartlar, karşı teklif, yapay zekânın pazarlık durumu), transfer yükümlülükleri (World.Obligations), TransferDeal.BidId, Player.JoinedOn; 86: kart cezası ve sarı kart sayacı yarışma grubuna göre (Player.Bans / GroupYellows — Sim.Suspension; eski tek sayaç yurt içi grubuna okunur); 85: kulübün kayıtlı özel dizilişleri (TacticFamiliarity.Customs — ad, yerler, değer, taban; diziliş alanında yalnız hazır dizilişler yazılır, özel dizilişler ayrı blokta); 84: taktik aşinalığı kulüpte (Club.Familiarity — diziliş / stil / mentalite seçenekleri başına değer ve taban; diziliş adıyla yazılır) ve Tactical seanslarının çalışmaları (TrainingSchedule.PlanEntries); yuva başına aşinalık (Tactic.StyleFam / MentFam / tabanlar / TrainedFormation / Familiarity) ve çalışılan yuva (Club.TrainingTactic) kalktı — eski kayıtta okunup atılır, kulüp tablosu KURULMAMIŞ kalır (her şey 100 sayılır; konsol yaması `kayit-yama` yeni oyun gibi 40–45 kurar); 83: Club.AiStyleFam (yapay zekâ kulübünün stil başına taktik aşinalığı; eski kayıtta kurulmamış = 100 — konsol yaması `kayit-yama` kurar); 82: Club.SuccessSeasons (menajer başarı sıralaması: biten sezonların puanı; eski kayıtta boş — biten sezon yok); 81: biçim aynı — yüklenince menajer taktiklerinde Standard kalmış zaman geçirme mentaliteye çekilir (Tactic.AutoTimeWasting); 80: Injury.Progress (biriken iyileşme; fizyo tedavi hızı — eski kayıtta takvimden); 79: personel bütçesi (ClubBudget.Staff — teknik ekip ve scout yıllık maaş tavanı; eski kayıtta seçilmiş personelin maaşı); 78: teknik ekip ve scout — World.Staff (havuz), Club.StaffIds, draft personel adımı (StaffList / StaffPicks / StaffDone); eski kayıtta havuz boş → sistem devre dışı (nötr); 77: aylık kalemler ay sonunda (biten ayın son günü tarihiyle) — eski kayıtta ayın 1'ine yazılmış aylık satırlar bir gün geri, önceki aya alınır; 76: açılış bakiyesi sabit (GameConfig.StartCash; kalan transfer bütçesi kasaya girmez) — eski kayıtta Start-up Funds satırı sabit tutara çekilir, kasa yeniden toplanır; 75: vadeli kredi — Club.Loans (ClubLoan: id, tarih, tutar, vade, kalan) + NextLoanId; eski tek anapara varsayılan vadeyle tek krediye, Loan Repaid (41) satırları Loan Repayments and Interest (22) giderine çevrilir; 74: tek kasa (FM) — açılış bakiyesi = kalan transfer bütçesi + ayrılmış ilk yıl maaşları (StartFunds), transfer bütçesi harcama sınırı; iki kasalı (v73) kayıt dönüştürülür; 73: iki kasa (geri alındı); 72: Club.Registered (kadro kayıt listeleri: lig, kupa, Avrupa; eski kayıtta son günü geçmiş listeler kendiliğinden doldurulur); 71: draft kapanışında sınır = kalan − draft'ta imzalananların ilk yıl maaşları (eski kayıt düşülür); 70: Player.LoanListed (kiralık listesi); 69: tek kasa (FM) — transfer bütçesi harcama sınırı, kasa bütün akışları taşır; draft bonservisleri ve draft kredisi Cash = false, kalan bütçe kapanışta kasaya (TransferBudgetIn); eski kayıt dönüştürülür; 68: InboxMessage.MatchKey (maç kartı: önizleme ve sonuç mesajları); 67: iki kasa — genel bakiye (işletme) ve transfer bütçesi (bonservis, satış, kredi anaparası) ayrıldı; eski kayıtta defterden yeniden kurulur; U21 gençlik sözleşmeleri (model maaşı, 3 sezon); 66: mevki puanları harita bitişikliğiyle yeniden üretilir (eski kayıt; biçim aynı); 65: Player.TransferListed / AskingPrice, TransferDeal.Sale (yapay zekâ kulübüne satış); 64: kombine — StadiumSection.SeasonTickets, Club.SeasonTicketSeason / DiscountPct / Sold / Revenue; 63: Club.SponsorMonthly / SponsorSeason / SeasonScore (sezon sonu başarı puanı → sonraki sezonun sponsorluğu); 62: FinanceEntry.Cash (satır kasayı oynattı mı); draft bonservisleri StartUp kasa hareketi, sezon başı dağılımının toplam satırları kalktı (eski kayıtta dönüştürülür), aylık işletme payları Finance.Daily'de; 61: rakip kaleciye baskı (Opposition keeper) talimatı kaldırıldı (eski kayıtta 16 kademeden 13. düşer; komut paketi yeniden sıkıştırılır) — biçim aynı; 60: uzaktan şut (Shots from distance) talimatı sona eklendi (eski kayıtta 16. kademe Balanced; komut paketi 16 basamakla yeniden sıkıştırılır) — biçim aynı; 59: pas alımı (Pass reception) talimatı sona eklendi (eski kayıtta 15. kademe Balanced; komut paketi 15 basamakla yeniden sıkıştırılır) — biçim aynı; 58: orta sıklığı (Crossing) talimatı kaldırıldı (eski kayıtta 15 kademeden 10. düşer) — biçim aynı; 57: orta türü ve korner talimatları kaldırıldı (eski kayıtta 17 kademeden 11. ve 13. düşer), Shooting → Patience (işaret ters çevrilir: Work into box −1 → Work ball into box +1) — biçim aynı; 56: kaleci dağıtımı talimatı kaldırıldı (eski kayıtta 18 kademeden 12. düşer; zaman geçirme ±1'e kırpılır) — biçim aynı; 55: takım antrenmanı alan seviyeleri (Club.TrainingLevels, 5 double; eski kayıtta nötr = şablon dengesi); 54: FA Cup gerçek biçim — 3. turdan 64 kulüp (gerçek 2025–26 alanı), tek maçlı yarı final, Wembley; tarih dizisi 6 (eski 7'li kayıt dönüştürülür, çekilmiş rövanşlı yarı final kalır); 53: yapay zekâ kulüplerine gerçek renkler (ClubColors; eski kayıtta bir kez verilir — biçim aynı); 52: mentalite başına aşinalık (Tactic.MentFam) ve tabanlar (StyleFloor / MentFloor), alışılan mentalite kalktı — eski kayıtta tabanlar 30–35 rastgele, alışılan mentalitenin değeri = seçili stilin değeri; 51: hazırlık maçları genel sayaçlardan (Apps, SubApps, Goals, Assists) çıkarıldı — eski kayıtta hazırlık kaydı (CompStats) düşülür; 50: yapay zekâ kulüplerine gerçek stad (ad + kapasite; eski kayıtta bir kez verilir — biçim aynı); 49: ofsayt tuzağı talimatı kaldırıldı — 19 kademe 18'e (eski kayıtta 16. kademe düşer; maç komutu kaydındaki talimat paketi yeniden sıkıştırılır)
        // 48: Player.CompStats (yarışma başına sezon istatistikleri; eski kayıtta goller ve asistler fikstürden doldurulur)
        // 47: Match.Seed (GO TO MATCH ile kilitlenen maç seed'i)
        // 46:   // 46: Tactic.StyleFam (stil başına öğrenilmiş aşinalık) + TrainedMentality / TrainedFormation (eski kayıtta tek aşinalık seçili stile yazılır); 45: MatchGoal.Added (uzatma dakikası; gol "45+2"); 44: InjurySeverity dört kademe (Minor eklendi; eski kayıtta 0/1/2 = hafif/orta/ağır bir kaydırılır); 43: koltuk başına GO TO MATCH bayrağı ve maç ilerlemesi (anlık görüntü; durum özetindeydi ama kayıtta yoktu → maç günü yeniden bağlanan istemci sonsuz yeniden eşitleme döngüsüne giriyordu); 42: Match.HomeBonus/AwayBonus (galibiyet primi); 41: Club.Stadium (bölümler: kod, ad, kapasite, fiyat, taban) + Match.Attendance/Gate (seyirci ve bilet geliri); 40: Championship fikstürü + WorldSettings.ChampionshipSize / ChampionsLeagueClubs; 39: Premier League kuruluşu — WorldSettings.GuaranteedClubs / ReserveClubs / lig adı, World.ChampionshipClubIds;   // 38: Player.MoralePts/BenchRun + Club.LossRun (moral modeli; eski kayıtta puan kademeden türetilir); 37: Club.TrainingTactic (antrenmanda çalışılan taktik yuvası); 36: Tactic.Instr 19 kademe (sayı yazılır); 35: Tactic.Instr (maç talimatları, sekiz kademe); 34: World.MatchSalt (maç tuzu; yüklemede yenilenir); 33: forma numarası, sarı kart sayacı ve ceza (Player), maç golleri (Match.Goals), maç içi komut kayıtları (World.MatchCommands); 32: gider kalemleri (eski kayıtta sezon başı yatırım kalemleri deftere yazılır); 31: Club.Ledger (finans defteri: gelir/gider satırları); 30: World.Deals (sezon içi transfer görüşmeleri/anlaşmaları); 29: Player.Injury (sakatlık: ad, ağırlık, başlangıç, gizli süre, tuz) + World.InjuriesSeeded (eski kayıtta draft bitmişse sezon başı sakatlıkları verilir); 28: toplam mevki sayısı dağılımı (eski kayıt yeniden üretilir); 27: mevki puanlarında kanat tutarlılığı (eski kayıt yeniden üretilir); 26: Player.PositionRatings (mevki puanları 1–20); 25: Club.ShortlistIds (kısa liste); 24: Player.FocusAttr/FocusProgress (bireysel antrenman: ek odak niteliği); 23: InboxMessage.ActionKey/Answer (yanıt bekleyen mesaj); 22: World.Friendlies (hazırlık maçları); 21: Club.BadgeId (hazır amblem); 20: Player.LearningPosition/Progress (bireysel antrenman: yeni mevki); 19: Club.Training gün gün takvim (16–18'deki dilim planı yerine); 18: World.FaCup (yerli kupa); 17: Match.Competition/Leg + Avrupa kupaları (World.ChampionsLeague/EuropaLeague); 16: Club.Training (antrenman planı: 10 dilim + yoğunluk); 15: SetupDone/Ready bayrakları + SetupComplete + SetupReport (ağ anlık görüntüsü); 14: başlıkta Online/HumanCount/kulüp/menajer/tarih, 5 koltuk (eski kayıtta 4); 13: Club.Tactics (3 yuva: stil, mentalite, aşinalık, kadro) + ActiveTactic; 12: Club.Loan + DraftSeatState.LoanDecided (açık artırma öncesi kredi); 11: DraftState.ListRound + SoldPlayerIds, DraftSeatState.Confirmed (2. liste turu); 10: Player.ContractUntil + DraftSeatState.Picks/ContractYears (doğrudan imza); 9: Negotiation.OpenFeeAsk + pazarlığa özgü diretme/taban yüzdeleri; 8: Negotiation.OpenWageAsk (menajerin yumuşama tabanı; eski kayıtta WageAsk); 6: Club.ScoutReports + ScoutAssignments + ScoutingSpent (scout görevleri); 7: ScoutAssignment.Steps; 2: pazarlıkta sabır puanı (Mood) + taraf satırları; 3: KnownPlayerIds artık scout listesini içermez (eski kayıtta temizlenir); 4: Club.YouthPlayerIds (U21 kadrosu); 5: Club.ScoutedPlayerIds (sezon scout listesi; eski kayıtta draft listesinden kurulur)

        /// <summary>Dosya başlığındaki özet (yükleme ekranı için hızlı okuma).</summary>
        public sealed class Header { public int Version; public DateTime SavedAt; public string Description; public bool Online; public int HumanCount; public string Club; public string Manager; public string Date; }

        // ============================ YAZMA ============================
        public static void WriteFile(string path, GameSession session, int localSeat)
        {
            var bytes = ToBytes(session, localSeat);
            string tmp = path + ".tmp";
            File.WriteAllBytes(tmp, bytes);
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        /// <summary>seatTokens: koltuk kimlikleri yazılsın mı (host'un dosya kaydı: evet; istemciye giden ağ anlık görüntüsü: hayır — başkasının kimliği dağıtılmaz).</summary>
        public static byte[] ToBytes(GameSession session, int localSeat, bool seatTokens = true)
        {
            session.FinishDayEndIfPending();   // arka planda oynanan gün sonu bitmeden kayıt / anlık görüntü alınmaz
            using var ms = new MemoryStream();
            using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            using (var w = new BinaryWriter(gz, Encoding.UTF8, leaveOpen: true))
            {
                var world = session.World;
                // Başlık
                w.Write(Encoding.ASCII.GetBytes(Magic));
                w.Write(Version);
                w.Write(DateTime.UtcNow.Ticks);
                var humans = world.Clubs.Where(c => c.IsHuman && session.SeatOccupied[c.Seat]).OrderBy(c => c.Seat).ToList();
                w.Write($"{string.Join(", ", humans.Select(c => $"{c.Name} ({c.ManagerName})"))} · {world.Calendar.Today:dd.MM.yyyy} · season {world.Calendar.Season}");
                // v14 başlık ekleri: çevrimiçi mi, insan sayısı, yerel koltuğun kulübü/menajeri, oyun tarihi (yükleme listesi için)
                w.Write(session.Online); w.Write(world.HumanCount);
                var mine = world.GetHumanClub(localSeat);
                w.Write(mine?.Name ?? ""); w.Write(mine?.ManagerName ?? ""); w.Write(world.Calendar.Today.ToString("yyyy-MM-dd"));

                WriteSettings(w, world.Settings);
                WriteCalendar(w, world.Calendar);
                // Kulüpler
                w.Write(world.Clubs.Count);
                foreach (var c in world.Clubs.OrderBy(c => c.Id)) WriteClub(w, c);
                WriteInts(w, world.SuperLigClubIds);
                // Oyuncular
                w.Write(world.Players.Count);
                foreach (var p in world.Players.OrderBy(p => p.Id)) WritePlayer(w, p);
                w.Write(world.RetiredCount);   // v126: futbolu bırakanlar (numaralarıyla bulunurlar: arşiv, geçmiş maçlar)
                foreach (var p in world.RetiredPlayers) WritePlayer(w, p);
                { var years = world.AcademyYears.ToList(); w.Write(years.Count);   // v127: U18 listesi (giriş yılı → gençler; oyuncu kaydıyla aynı biçim)
                  foreach (int y in years) { var l = world.AcademyOf(y); w.Write(y); w.Write(l.Count); foreach (var p in l) WritePlayer(w, p); } }
                { var years = world.TemplateYears.ToList(); w.Write(years.Count);   // v128: genç kalıpları (giriş yılı → kalıplar; oyuncu kaydıyla aynı biçim)
                  foreach (int y in years) { var l = world.TemplatesOf(y); w.Write(y); w.Write(l.Count); foreach (var p in l) WritePlayer(w, p); } }
                // Fikstür
                w.Write(world.Fixture.Matches.Count);
                foreach (var m in world.Fixture.Matches) WriteMatch(w, m);
                WriteDraft(w, world.Draft);
                // v17: Avrupa kupaları
                WriteEuro(w, world.ChampionsLeague); WriteEuro(w, world.EuropaLeague);
                WriteCup(w, world.FaCup);   // v18
                w.Write(world.Friendlies.Count); foreach (var m in world.Friendlies) WriteMatch(w, m);   // v22
                w.Write(world.InjuriesSeeded);   // v29
                w.Write(world.Deals.Count);   // v30
                foreach (var dl in world.Deals)
                {
                    w.Write(dl.Id); w.Write(dl.PlayerId); w.Write(dl.Seat); w.Write(dl.BuyerClubId); WriteNullableInt(w, dl.SellerClubId);
                    w.Write(dl.Fee); w.Write(dl.Wage); w.Write(dl.Years); w.Write((int)dl.Status); w.Write(dl.Opened.Ticks);
                    w.Write(dl.AgreedOn.HasValue); if (dl.AgreedOn.HasValue) w.Write(dl.AgreedOn.Value.Ticks);
                    w.Write(dl.CompletesOn.HasValue); if (dl.CompletesOn.HasValue) w.Write(dl.CompletesOn.Value.Ticks);
                    w.Write(dl.Talks != null); if (dl.Talks != null) WriteNegotiation(w, dl.Talks);
                    w.Write(dl.Sale);   // v65
                    w.Write(dl.BidId);   // v87
                    Net.CommandCodec.WriteContract(w, dl.Offer); Net.CommandCodec.WriteContract(w, dl.Counter); Net.CommandCodec.WriteContract(w, dl.Agreed);   // v91
                    w.Write(dl.AgentAsk); w.Write(dl.AgentDrops);   // v92
                    w.Write(dl.Confirmed); WriteNullableDate(w, dl.ConfirmOn); w.Write(dl.DelaysLeft); w.Write(dl.CalledOff);   // v95
                    w.Write(dl.YearsAsk); w.Write(dl.YearsPush); w.Write(dl.YearsDrops);   // v97
                    w.Write(dl.ReplacementId);   // v115
                    w.Write(dl.Chosen);   // v133
                }
                w.Write(world.MatchCommands.Count);   // v33
                foreach (var mc in world.MatchCommands)
                {
                    WriteStr(w, mc.MatchKey); w.Write(mc.Chain); w.Write(mc.ClubId); w.Write(mc.Kind); w.Write(mc.A); w.Write(mc.B);
                    if (mc.Kind == GameSession.MatchCmdLineup || mc.Kind == GameSession.MatchCmdCancel)
                    { w.Write(mc.RequestId.ToByteArray()); Net.CommandCodec.WriteEdits(w, mc.Edits); }
                }
                w.Write(world.MatchSalt);   // v34
                { var lm = world.AiLeagueMean; var ls = world.AiLeagueSd; bool has = lm != null && ls != null; w.Write(has ? lm.Length : 0); if (has) { foreach (var v in lm) w.Write(v); foreach (var v in ls) w.Write(v); } }   // v103: yapay zekâ stil ölçüsü (ortalama + sapma; 0 = henüz yok)
                WriteInts(w, world.ChampionshipClubIds);   // v39
                // v78: personel (Model.Staff) — kulüp bağları Club.StaffIds'te. v125: sıkı biçim — yaş, rol ve 16 nitelik bayt; kalite yazılmaz (Staff.QualityOf); verideki kulübünün adı
                w.Write(world.Staff.Count);
                foreach (var st in world.Staff)
                {
                    w.Write(st.Id); WriteStr(w, st.Name); WriteStr(w, st.Nation); w.Write((byte)Math.Max(0, Math.Min(255, st.Age))); w.Write((byte)st.Role);
                    for (int k = 0; k < Staff.AttrCount; k++) w.Write((byte)Math.Max(0, Math.Min(255, st.Attr[k])));
                    w.Write(st.Wage); WriteNullableInt(w, st.ClubId); w.Write((short)st.ContractUntil); WriteStr(w, st.ClubName);
                }
                w.Write(world.ChampionshipFixture != null); if (world.ChampionshipFixture != null) { w.Write(world.ChampionshipFixture.Matches.Count); foreach (var m in world.ChampionshipFixture.Matches) WriteMatch(w, m); }   // v40
                WritePlayoff(w, world.ChampionshipPlayoff);   // v116
                WriteLeagues(w, world);   // v123
                // v87: kulübe transfer teklifleri ve transfer yükümlülükleri
                w.Write(world.Bids.Count);
                foreach (var b in world.Bids)
                {
                    w.Write(b.Id); w.Write(b.PlayerId); w.Write(b.BuyerClubId); w.Write(b.SellerClubId); w.Write(b.BuyerSeat); w.Write(b.SellerSeat); w.Write((int)b.Status); w.Write(b.Round);
                    Net.CommandCodec.WriteTerms(w, b.Offer); Net.CommandCodec.WriteTerms(w, b.Counter); Net.CommandCodec.WriteTerms(w, b.Previous); Net.CommandCodec.WriteTerms(w, b.Agreed);
                    w.Write(b.Opened.Ticks); WriteNullableDate(w, b.ReplyOn); WriteNullableDate(w, b.ClosedOn);
                    w.Write(b.Standing); w.Write(b.OpenAsk); w.Write(b.Ask); w.Write(b.AskFloor); w.Write(b.MaxRounds); w.Write(b.Final); WriteStr(w, b.Response); w.Write(b.Draw); w.Write(b.DrawBase); w.Write(b.Talked); WriteNullableDate(w, b.TalksOn);
                    w.Write(b.Ceiling); w.Write(b.Bumped);   // v94
                    w.Write(b.Steps.Count); foreach (var st in b.Steps) { w.Write(st.Date.Ticks); w.Write(st.ClubId); w.Write(st.Final); Net.CommandCodec.WriteTerms(w, st.Terms); }   // v106
                }
                w.Write(world.Obligations.Count);
                foreach (var o in world.Obligations)
                {
                    w.Write(o.Id); w.Write((int)o.Kind); w.Write(o.PlayerId); w.Write(o.PayerClubId); w.Write(o.PayeeClubId); w.Write(o.Amount); w.Write(o.N); w.Write(o.Pct); w.Write(o.MonthsLeft); w.Write(o.Achievement);
                    w.Write(o.Count); w.Write(o.BaseFee); w.Write(o.Start.Ticks); WriteNullableDate(w, o.NextDue); w.Write(o.Done);
                }
                w.Write(world.Interests.Count);   // v96: teklif öncesi ilgi
                foreach (var it in world.Interests) { w.Write(it.PlayerId); w.Write(it.BuyerClubId); w.Write(it.SellerClubId); w.Write(it.Since.Ticks); w.Write(it.BidOn.Ticks); w.Write(it.Loan); }
                // v132: yapay zekâ kulüpleri arasındaki transferler ve bekleyen yapay zekâ alımları
                w.Write(world.AiTransfers.Count);
                foreach (var t in world.AiTransfers) { w.Write(t.Id); w.Write(t.PlayerId); w.Write(t.FromClubId); w.Write(t.ToClubId); w.Write(t.Fee); w.Write(t.Date.Ticks); }
                w.Write(world.AiMoves.Count);
                foreach (var m in world.AiMoves) { w.Write(m.PlayerId); w.Write(m.BuyerClubId); w.Write(m.SellerClubId); w.Write(m.Fee); w.Write(m.Since.Ticks); w.Write(m.DueOn.Ticks); }
                // v99: kiralık teklifleri ve kiralık sözleşmeleri
                w.Write(world.LoanBids.Count);
                foreach (var b in world.LoanBids)
                {
                    w.Write(b.Id); w.Write(b.PlayerId); w.Write(b.BuyerClubId); w.Write(b.SellerClubId); w.Write(b.BuyerSeat); w.Write(b.SellerSeat); w.Write((int)b.Status); w.Write(b.Round);
                    Net.CommandCodec.WriteLoanTerms(w, b.Offer); Net.CommandCodec.WriteLoanTerms(w, b.Counter); Net.CommandCodec.WriteLoanTerms(w, b.Previous); Net.CommandCodec.WriteLoanTerms(w, b.Agreed);
                    w.Write(b.Opened.Ticks); WriteNullableDate(w, b.ReplyOn); WriteNullableDate(w, b.ClosedOn);
                    w.Write(b.Class); w.Write(b.OpenAsk); w.Write(b.Ask); w.Write(b.AskFloor); w.Write(b.WageFloor); w.Write(b.MaxRounds); w.Write(b.Final); w.Write(b.Talked); w.Write(b.Ceiling); WriteStr(w, b.Response);
                    w.Write(b.Steps.Count); foreach (var st in b.Steps) { w.Write(st.Date.Ticks); w.Write(st.ClubId); w.Write(st.Final); Net.CommandCodec.WriteLoanTerms(w, st.Terms); }   // v106
                }
                w.Write(world.Loans.Count);
                foreach (var l in world.Loans)
                {
                    w.Write(l.Id); w.Write(l.PlayerId); w.Write(l.FromClubId); w.Write(l.ToClubId); w.Write(l.BidId); Net.CommandCodec.WriteLoanTerms(w, l.Terms); w.Write((int)l.Status);
                    w.Write(l.AgreedOn.Ticks); w.Write(l.Starts.Ticks); w.Write(l.Ends.Ticks); w.Write(l.FromYouth);
                    w.Write(l.Matches); w.Write(l.Apps); w.Write(l.Starts11); w.Write(l.Missed); w.Write(l.MonthsPlayed); w.Write(l.MonthsUnused); w.Write(l.TotalApps); WriteStr(w, l.EndReason);
                }
                WriteHistory(w, world.History);   // v117
                w.Write(world.DevStartMonth);   // v119
                WritePreview(w, world.SeasonPreview);   // v139
                WriteLeagueCup(w, world.LeagueCup); WriteShield(w, world.CommunityShield);   // v144
                // Oturum
                for (int s = 0; s < World.HumanSeats; s++) w.Write(session.SeatOccupied[s]);
                // v15: kurulum bayrakları + Continue bayrakları (ağ anlık görüntüsü: istemci host'un tam durumundan başlar)
                for (int s = 0; s < World.HumanSeats; s++) { w.Write(session.SetupDone[s]); w.Write(session.ReadyFlag(s)); }
                for (int s = 0; s < World.HumanSeats; s++) { w.Write(session.MatchReadyFlag(s)); var pg = session.MatchProgressRaw(s); WriteStr(w, pg.key ?? ""); w.Write(pg.chain); }   // v43
                w.Write(session.KickoffStamp);   // v153: başlama vuruşu damgası
                w.Write(session.SetupComplete);
                w.Write(session.SetupReport ?? "");
                for (int s = 0; s < World.HumanSeats; s++)
                {
                    w.Write(session.Inbox[s].Count);
                    foreach (var m in session.Inbox[s]) { w.Write(m.Date.Ticks); w.Write((int)m.Kind); WriteStr(w, m.Title); WriteStr(w, m.Body); w.Write(m.Read); WriteStr(w, m.ActionKey); w.Write(m.Answer.HasValue ? (m.Answer.Value ? 1 : 0) : -1); WriteStr(w, m.MatchKey); w.Write(m.PlayerId); w.Write(m.OppositionReport); }   // v23; MatchKey v68; PlayerId v98
                }
                for (int s = 0; s < World.HumanSeats; s++) WriteStr(w, seatTokens ? session.SeatTokens[s] : null);   // v102: koltuk kimlikleri
                for (int s = 0; s < World.HumanSeats; s++) { var mk = session.MatchClockRaw(s); WriteStr(w, mk.key); w.Write(mk.clock); }   // v103: koltuğun maç ekranının saniyesi (yeniden bağlanan kaldığı yerden)
                w.Write(localSeat);
                w.Write(0x454E4421);   // "!DNE" sonu işareti (bütünlük)
            }
            return ms.ToArray();
        }

        private static void WriteStr(BinaryWriter w, string s) => w.Write(s ?? "");
        private static void WriteInts(BinaryWriter w, IEnumerable<int> xs) { var l = xs.ToList(); w.Write(l.Count); foreach (var x in l) w.Write(x); }
        private static void WriteStrs(BinaryWriter w, IEnumerable<string> xs) { var l = xs.ToList(); w.Write(l.Count); foreach (var x in l) WriteStr(w, x); }
        private static void WriteNegotiation(BinaryWriter w, Negotiation n)
        {
            w.Write(n.PlayerId); w.Write(n.Round); w.Write(n.FeeAsk); w.Write(n.WageAsk); w.Write(n.Patience); w.Write((int)n.Status);
            w.Write(n.LastFee); w.Write(n.LastWage); w.Write(n.CounterFee); w.Write(n.CounterWage); WriteStr(w, n.LastResponse); w.Write(n.ClubAgreed); w.Write(n.PlayerAgreed);
            w.Write(n.Mood); WriteStr(w, n.ClubLine); WriteStr(w, n.PlayerLine);   // v2
            w.Write(n.OpenWageAsk);   // v8
            w.Write(n.OpenFeeAsk); w.Write(n.PlayerHoldPct); w.Write(n.ClubHoldPct); w.Write(n.PlayerFloorPct); w.Write(n.ClubFloorPct);   // v9
        }

        private static Negotiation ReadNegotiation(BinaryReader r, int version)
        {
            var n = new Negotiation { PlayerId = r.ReadInt32(), Round = r.ReadInt32(), FeeAsk = r.ReadInt64(), WageAsk = r.ReadInt64(), Patience = r.ReadInt32(), Status = (NegotiationStatus)r.ReadInt32() };
            n.LastFee = r.ReadInt64(); n.LastWage = r.ReadInt64(); n.CounterFee = r.ReadInt64(); n.CounterWage = r.ReadInt64(); n.LastResponse = r.ReadString(); n.ClubAgreed = r.ReadBoolean(); n.PlayerAgreed = r.ReadBoolean();
            if (version >= 2) { n.Mood = r.ReadInt32(); n.ClubLine = r.ReadString(); n.PlayerLine = r.ReadString(); }
            else n.Mood = n.Status != NegotiationStatus.Open ? (n.Status == NegotiationStatus.Agreed ? n.Mood : 0) : Math.Max(5, 100 - n.Round * 100 / Math.Max(1, n.Patience));   // v1: tur sayısından türet
            n.OpenWageAsk = version >= 8 ? r.ReadInt64() : n.WageAsk;
            if (version >= 9) { n.OpenFeeAsk = r.ReadInt64(); n.PlayerHoldPct = r.ReadDouble(); n.ClubHoldPct = r.ReadDouble(); n.PlayerFloorPct = r.ReadDouble(); n.ClubFloorPct = r.ReadDouble(); }
            else { var cfg = GameConfig.Current; n.OpenFeeAsk = n.FeeAsk; n.PlayerHoldPct = cfg.NegPlayerHoldPct; n.ClubHoldPct = cfg.NegClubHoldPct; n.PlayerFloorPct = cfg.NegPlayerFloorPct; n.ClubFloorPct = cfg.NegClubFloorPct; }
            return n;
        }

        private static void WriteNullableInt(BinaryWriter w, int? v) { w.Write(v.HasValue); if (v.HasValue) w.Write(v.Value); }
        private static void WriteNullableDate(BinaryWriter w, DateTime? v) { w.Write(v.HasValue); if (v.HasValue) w.Write(v.Value.Ticks); }
        private static DateTime? ReadNullableDate(BinaryReader r) => r.ReadBoolean() ? new DateTime(r.ReadInt64()) : (DateTime?)null;

        private static void WriteSettings(BinaryWriter w, WorldSettings s)
        {
            w.Write(s.Seed); w.Write(s.HumanCount); w.Write(s.TopThreshold); w.Write(s.MidThreshold);
            w.Write(s.TopCount); w.Write(s.MidCount); w.Write(s.LowCount); w.Write(s.MaxPerCountryInGroup);
            w.Write(s.MinSquadForDraw); w.Write(s.TargetSquadSize); w.Write(s.NoHumanClashRounds);
            w.Write(s.SeasonStart.Ticks); w.Write(s.FirstMatchDay.Ticks);
            WriteStrs(w, s.CandidateLeagues); WriteStrs(w, s.HumanClubNames);
            WriteStr(w, s.LeagueName); WriteStr(w, s.LeagueKey); WriteStr(w, s.LeagueCountry); WriteStrs(w, s.GuaranteedClubs); WriteStrs(w, s.ReserveClubs);   // v39
            w.Write(s.ChampionshipSize); WriteStrs(w, s.ChampionsLeagueClubs);   // v40
            w.Write(s.SelectedLeagues != null); if (s.SelectedLeagues != null) WriteStrs(w, s.SelectedLeagues);   // v121
            { var ks = s.KnowShares; var kc = GameConfig.Current; bool has = ks != null && ks.Length >= 3; w.Write(has ? ks[0] : kc.KnowPublicPct); w.Write(has ? ks[1] : kc.KnowGoodPct); w.Write(has ? ks[2] : kc.KnowFairPct); }   // v137: bilgi payları (payı yazılmamış dünyada ayar dosyasındakiler)
        }

        private static void WriteCalendar(BinaryWriter w, GameCalendar c)
        {
            w.Write(c.Today.Ticks); w.Write(c.Season); w.Write(c.DayIndex);
            w.Write(c.Events.Count);
            foreach (var e in c.Events) { w.Write(e.Date.Ticks); w.Write((int)e.Type); w.Write(e.Round); WriteStr(w, e.Text); }
        }

        private static void WriteClub(BinaryWriter w, Club c)
        {
            w.Write(c.Id); WriteStr(w, c.Name); WriteStr(w, c.Country); WriteStr(w, c.LeagueKey); WriteStr(w, c.LeagueName);
            w.Write(c.IsHuman); w.Write(c.Seat); WriteStr(w, c.ManagerName); WriteStr(w, c.ShortName); WriteStr(w, c.PrimaryColor); WriteStr(w, c.SecondaryColor); WriteStr(w, c.StadiumName);
            var b = c.Budget ?? ClubBudget.Default();
            w.Write(b.Total); w.Write(b.Facilities); w.Write(b.Scout); w.Write(b.Coach); w.Write(b.Youth); w.Write(b.Allocated); w.Write(b.Staff);   // Staff v79
            w.Write(c.InSuperLig); w.Write(c.Tier.HasValue ? (int)c.Tier.Value : -1);
            WriteStr(w, c.BadgeId);   // v21
            WriteInts(w, c.PlayerIds); WriteInts(w, c.KnownPlayerIds); WriteInts(w, c.RefusedPlayerIds); WriteInts(w, c.YouthPlayerIds); WriteInts(w, c.ScoutedPlayerIds);
            w.Write(c.ScoutReports.Count); foreach (var kv in c.ScoutReports) { w.Write(kv.Key); w.Write(kv.Value); }
            w.Write(c.ScoutAssignments.Count); foreach (var a in c.ScoutAssignments) { w.Write(a.PlayerId); w.Write(a.Start.Ticks); w.Write(a.Due.Ticks); w.Write(a.Full); w.Write(a.Fee); w.Write(a.Steps); w.Write(a.ScoutId); }   // ScoutId v138
            w.Write(c.ScoutingSpent);
            w.Write(c.ScoutFactors.Count); foreach (var kv in c.ScoutFactors) { w.Write(kv.Key); w.Write(kv.Value); }   // v131
            w.Write(c.ScoutViews.Count); foreach (var kv in c.ScoutViews) { w.Write(kv.Key); w.Write(kv.Value.ScoutId); w.Write(kv.Value.Ability); w.Write(kv.Value.Potential); }   // v138
            w.Write(c.ScoutStamps.Count); foreach (var kv in c.ScoutStamps) { w.Write(kv.Key); w.Write(kv.Value.Date.Ticks); w.Write(kv.Value.Decay.Ticks); w.Write(kv.Value.Drops); }   // v140
            w.Write(c.AiBudget); w.Write(c.AiBudgetSeason); w.Write(c.AiBuysLeft); w.Write(c.AiWindow);   // v132: yapay zekâ kulübünün sanal transfer bütçesi ve alım hakkı
            w.Write(c.PoolOnly);   // v134: havuz kulübü
            w.Write(c.Reputation);   // v135: FM27'nin kulüp itibarı
            w.Write(c.PoolBest11);   // v136: havuz kulübünün saklanan gücü
            w.Write(c.OppositionScoutId); w.Write(c.ScoutDefaultsDone); w.Write(c.ScoutSearchSeq);   // v147: scout işleri
            w.Write(c.ScoutSearches.Count);
            foreach (var s in c.ScoutSearches)
            {
                w.Write(s.Id); w.Write(s.ScoutId); w.Write(s.Start.Ticks); w.Write(s.Weeks); w.Write(s.WeekFee);
                w.Write(s.Positions.Count); foreach (var ps in s.Positions) w.Write((byte)ps);
                w.Write(s.AgeMin); w.Write(s.AgeMax); w.Write((byte)s.CaMin); w.Write((byte)s.CaMax); w.Write((byte)s.PaMin); w.Write((byte)s.PaMax); w.Write(s.MaxFee); w.Write((byte)s.Contract); w.Write((byte)s.Region); WriteStr(w, s.RegionKey);
                w.Write(s.WeeksDone); w.Write(s.Found.Count); foreach (var (fpid, flv) in s.Found) { w.Write(fpid); w.Write((byte)flv); }
            }
            w.Write(c.CoachJobsSet); w.Write(c.CoachJobs.Count); foreach (var kv in c.CoachJobs.OrderBy(k => k.Key)) { w.Write(kv.Key); w.Write((byte)kv.Value); }   // v149: koç işleri
            // v13: 3 taktik yuvası (stil, mentalite, aşinalık, kadro) + etkin yuva; eski sürümde tek Lineup
            w.Write(c.ActiveTactic); w.Write(c.LossRun);
            foreach (var t in c.Tactics)
            {
                w.Write((int)t.Style); w.Write((int)t.Mentality);   // v84: yuvada aşinalık yok (kulüpte — aşağıda)
                w.Write(Sim.Tactic.InstructionCount); for (int k = 0; k < Sim.Tactic.InstructionCount; k++) w.Write(t.Instr[k]);   // v36: sayı + kademeler (v35: sekiz kademe, sayısız)
                w.Write(t.Roles.Selected().Count());
                foreach (int i in t.Roles.Selected()) { WriteStr(w, Sim.Lineup.Pitch[i].Code); w.Write(t.Roles[i]); }
                w.Write(t.Lineup != null);
                if (t.Lineup != null) { w.Write(t.Lineup.Slots.Count); foreach (var kv in t.Lineup.Slots) { w.Write(kv.Key); WriteStr(w, kv.Value); } w.Write(t.Lineup.Vacant.Count); foreach (var vc in t.Lineup.Vacant) WriteStr(w, vc); }   // v111: boş yerler
            }
            w.Write(c.Familiarity.RolePractice.Count);
            foreach (var pair in c.Familiarity.RolePractice) { w.Write(pair.Key); w.Write(pair.Value); }
            w.Write(c.Balance); w.Write(c.TransferBudget);
            w.Write(c.Loans.Count); foreach (var l in c.Loans) { w.Write(l.Id); w.Write(l.Taken.Ticks); w.Write(l.Amount); w.Write(l.TermMonths); w.Write(l.Outstanding); } w.Write(c.NextLoanId);   // v75 (v12–74: tek anapara)
            WriteInts(w, c.StaffIds); w.Write(c.ScoutLevel);   // v78: teknik ekip ve scoutlar (World.Staff id), saklanan scout seviyesi
            w.Write(c.StaffBudget);   // v125: personel bütçesi (yıllık maaş tavanı)
            w.Write(c.SponsorMonthly); w.Write(c.SponsorSeason); w.Write(c.SeasonScore);   // v63
            w.Write(c.SeasonTicketSeason); w.Write(c.SeasonTicketDiscountPct); w.Write(c.SeasonTicketsSold); w.Write(c.SeasonTicketRevenue);   // v64
            WriteInts(w, c.SuccessSeasons);   // v82: menajer başarı sıralaması — biten sezonların puanı
            foreach (var sfv in c.AiStyleFam) w.Write(sfv);   // v83: yapay zekâ kulübünün stil başına taktik aşinalığı (5 değer; hepsi 0 = kurulmamış)
            // v84: kulübün taktik aşinalığı — alan başına (diziliş, stil, mentalite) seçenek sayısı, sonra her seçenek için (dizilişte ad,) değer ve taban; hepsi 0 = kurulmamış
            foreach (var fa in TacticFamiliarity.Areas)
            {
                var fv = c.Familiarity.Values(fa); var ff = c.Familiarity.Floors(fa); int fnw = fa == FamArea.Formation ? Lineup.Formations.Length : fv.Length;   // dizilişte yalnız hazır dizilişler (kayıtlı özel dizilişler aşağıda)
                w.Write(fnw);
                for (int i = 0; i < fnw; i++) { if (fa == FamArea.Formation) WriteStr(w, Lineup.Formations[i].name); w.Write(fv[i]); w.Write(ff[i]); }
            }
            // v85: kulübün kayıtlı özel dizilişleri — ad, yerler, değer, taban (diziliş alanındaki dizinleri hazır dizilişlerden sonra, bu sırayla)
            w.Write(c.Familiarity.Customs.Count);
            for (int k = 0; k < c.Familiarity.Customs.Count; k++)
            {
                var cf = c.Familiarity.Customs[k]; int fi = Lineup.Formations.Length + k;
                WriteStr(w, cf.Name); w.Write((byte)cf.Slots.Length); foreach (var sc in cf.Slots) WriteStr(w, sc);
                w.Write(c.Familiarity.Form[fi]); w.Write(c.Familiarity.FormFloor[fi]);
            }
            // v19: antrenman takvimi (ayarlanmış günler)
            w.Write(c.Training.Count);
            foreach (var (day, am, pm) in c.Training.Entries) { w.Write(day); w.Write((byte)am); w.Write((byte)pm); }
            // v84: Tactical seanslarının çalışmaları (gün, yarı, çalışma sayısı, her çalışmanın dizilişi / stili / mentalitesi; −1 = seçilmedi); v104: her çalışmanın kaynağı (Src)
            w.Write(c.Training.PlanCount);
            foreach (var (day, half, works) in c.Training.PlanEntries) { w.Write(day); w.Write((byte)half); w.Write((byte)works.Length); foreach (var wk in works) { w.Write((sbyte)wk.Form); w.Write((sbyte)wk.Style); w.Write((sbyte)wk.Ment); w.Write((sbyte)wk.Src); } }
            WriteInts(w, c.ShortlistIds);   // v25
            // v31: finans defteri
            w.Write(c.Ledger.Count);
            foreach (var e in c.Ledger) { w.Write(e.Date.Ticks); w.Write((byte)e.Kind); w.Write(e.Competition.HasValue ? (sbyte)e.Competition.Value : (sbyte)-1); w.Write(e.Amount); WriteStr(w, e.Note); w.Write(e.Cash); }
            // v41: stad bölümleri
            var st = c.Stadium ?? Stadium.Default();
            w.Write(st.Sections.Count);
            foreach (var sec in st.Sections) { WriteStr(w, sec.Code); WriteStr(w, sec.Name); w.Write(sec.Capacity); w.Write(sec.Price); w.Write(sec.BasePrice); w.Write(sec.SeasonTickets); }   // SeasonTickets v64
            // v55: takım antrenmanı alan seviyeleri (5)
            var lv = TeamTraining.LevelsOf(c);
            for (int i = 0; i < TeamTraining.Areas; i++) w.Write(lv[i]);
            // v72: kadro kayıt listeleri (lig, kupa, Avrupa)
            w.Write(Registration.Lists); foreach (var set in c.Registered) WriteInts(w, set);
            w.Write((byte)c.HomeKit); w.Write((byte)c.AwayKit);   // v100: forma desenleri
            foreach (var spl in c.SetPieceTakers) WriteInts(w, spl);   // v101: duran top listeleri (SetPieceKind sırasıyla)
            w.Write(c.IsHuman);   // v130: menajer tatili (yalnız insan kulübü)
            if (c.IsHuman) { var h = c.MgrHoliday; w.Write(h.On); w.Write(h.From.Ticks); w.Write(h.Until?.Ticks ?? 0L); w.Write((byte)h.Offers); w.Write(h.ListedOnly); w.Write(h.UseTactics); w.Write(h.UseSelection); }
        }

        // 157 ve öncesinde tek baytlık bool 0/1 idi. Eski gol türlerini aynen koru.
        private static byte GoalFlags(MatchGoal g) => (byte)((g.Penalty ? 1 : 0) | (g.OwnGoal ? 2 : 0) | (g.NonShotGoal ? 4 : 0));
        private static void ReadGoalFlags(MatchGoal g, int flags)
        {
            g.Penalty = (flags & 1) != 0;
            g.OwnGoal = (flags & 2) != 0;
            g.NonShotGoal = (flags & 4) != 0;
        }

        private static void WriteMatch(BinaryWriter w, Match m)
        {
            w.Write(m.Round); w.Write(m.Date.Ticks); w.Write(m.HomeClubId); w.Write(m.AwayClubId); w.Write(m.Played); w.Write(m.HomeGoals); w.Write(m.AwayGoals);
            w.Write((int)m.Competition); w.Write(m.Leg);   // v17
            w.Write(m.Goals.Count); foreach (var g in m.Goals) { w.Write(g.Minute); w.Write(g.Added); w.Write(g.PlayerId); w.Write(g.ClubId); w.Write(GoalFlags(g)); w.Write(g.AssistId); }   // v33 (+Added v45)
            w.Write(m.Attendance); w.Write(m.Gate);   // v41
            w.Write(m.HomeBonus); w.Write(m.AwayBonus);   // v42
            w.Write(m.Seed);   // v47
            w.Write(m.ExtraTime); w.Write((short)m.PensHome); w.Write((short)m.PensAway);   // v152
            // v105: maç sonu özeti (yoksa tek bayt). Sayılar sıkıştırılmış: şut, isabet, net pozisyon, top, korner, faul, kart bayt; pas, müdahale, pas kesme ushort; xG float; oyuncu satırı ≈ 14 bayt
            WriteSummary(w, m.Summary);
        }
        /// <summary>Maç sonu özeti (v105; rakip raporunun sayıları v145): yoksa tek bayt. Fikstür maçları (WriteMatch) ve arka plan liglerinin maçları (WriteLeagues, v146) aynı bloğu yazar.</summary>
        private static int TimeTicks(double seconds) => seconds < 0 ? -1 : (int)Math.Round(seconds / Sim.Matches.MatchSim.Dt);
        private static double ReadTime(BinaryReader r)
        {
            long ticks = ReadVar(r);
            if (ticks < -1 || ticks > int.MaxValue) throw new InvalidDataException("Geçersiz maç süresi.");
            return ticks < 0 ? -1 : ticks * Sim.Matches.MatchSim.Dt;
        }

        private static void WriteSummary(BinaryWriter w, MatchSummary sm)
        {
            w.Write(sm != null);
            if (sm != null)
            {
                foreach (var t in sm.Teams)
                {
                    w.Write(B(t.Shots)); w.Write(B(t.OnTarget)); w.Write(B(t.BigChances)); w.Write(t.Possession < 0 ? byte.MaxValue : B(t.Possession)); w.Write(B(t.Corners)); w.Write(B(t.Fouls)); w.Write(B(t.Yellows)); w.Write(B(t.Reds));
                    w.Write(U(t.Passes)); w.Write(U(t.PassesOk)); w.Write(U(t.TacklesWon)); w.Write(U(t.Interceptions)); w.Write((float)t.Xg);
                    w.Write(U(t.Tackles)); w.Write(U(t.Dribbles)); w.Write(B(t.Offsides)); w.Write(B(t.Blocked));   // v145
                }
                // -1 = eski kayıtta ölçülmemiş. Sıfırdan farklı tutulur.
            foreach (var t in sm.Teams) WriteVar(w, TimeTicks(t.ControlSeconds));
            WriteVar(w, TimeTicks(sm.NeutralSeconds));
            foreach (var sh in sm.Shapes) { int ns = Math.Min(255, sh.Count); w.Write((byte)ns); for (int i = 0; i < ns; i++) { w.Write(sh[i].Mask); w.Write(U(sh[i].Seconds)); w.Write(B(sh[i].BigChances)); } }   // v145: oynanan şekiller
                int np = Math.Min(255, sm.Players.Count); w.Write((byte)np);
                for (int i = 0; i < np; i++)
                {
                    var p = sm.Players[i];
                    w.Write(p.PlayerId); w.Write((byte)((p.Team == 1 ? 1 : 0) | (p.Started ? 2 : 0) | (p.Yellow ? 4 : 0) | (p.Red ? 8 | ((int)p.Dismissal << 4) : 0))); w.Write(p.Slot ?? "");
                    w.Write(B(p.Minutes)); w.Write(B(p.Goals)); w.Write(B(p.Assists)); w.Write(B(p.Shots)); w.Write(B((int)Math.Round(p.Rating * 10)));
                WriteVar(w, TimeTicks(p.OnSecond)); WriteVar(w, TimeTicks(p.OffSecond));
                }
            }
        }
        // ---- v123: arka plan ligleri (Sim.League). Maç kaydı sıkıştırılmıştır (değişken uzunluklu sayılar; oynanmamış maç ≈ 12 bayt, gol başına ≈ 7 bayt): on binlerce maç kayda ve ağ anlık
        // görüntüsüne girer. Yarışma türü (League), ayak (0) ve prim (0) yazılmaz; oynanmış maçın özeti gollerin ardından (v146). Tarih gün olarak (lig maçlarının saati yoktur). ----
        private static readonly DateTime LeagueEpoch = new DateTime(2000, 1, 1);
        private static void WriteVar(BinaryWriter w, long v) { ulong u = (ulong)((v << 1) ^ (v >> 63)); while (u >= 0x80) { w.Write((byte)(u | 0x80)); u >>= 7; } w.Write((byte)u); }
        private static long ReadVar(BinaryReader r) { ulong u = 0; int shift = 0; while (true) { byte b = r.ReadByte(); u |= (ulong)(b & 0x7F) << shift; if ((b & 0x80) == 0) break; shift += 7; } return (long)(u >> 1) ^ -(long)(u & 1); }
        private static void WriteLeagues(BinaryWriter w, World world)
        {
            w.Write(world.Leagues.Count);
            foreach (var lg in world.Leagues)
            {
                WriteStr(w, lg.Key); WriteStr(w, lg.Name); WriteStr(w, lg.Country);
                w.Write(B(lg.Tier)); w.Write(B(lg.Legs)); w.Write(B(lg.Promotion)); w.Write(B(lg.Playoff)); w.Write(B(lg.Relegation)); w.Write((byte)lg.Day);
                WriteInts(w, lg.ClubIds);
                w.Write(lg.Fixture.Matches.Count);
                foreach (var m in lg.Fixture.Matches)
                {
                    WriteVar(w, m.Round); WriteVar(w, (long)Math.Round((m.Date.Date - LeagueEpoch).TotalDays)); WriteVar(w, m.HomeClubId); WriteVar(w, m.AwayClubId);
                    WriteVar(w, m.Attendance); WriteVar(w, m.Gate); WriteVar(w, m.Seed);
                    w.Write(m.Played); if (!m.Played) continue;
                    WriteVar(w, m.HomeGoals); WriteVar(w, m.AwayGoals); WriteVar(w, m.Goals.Count);
                    foreach (var g in m.Goals) { WriteVar(w, g.Minute); WriteVar(w, g.Added); WriteVar(w, g.PlayerId); w.Write((byte)((g.ClubId == m.HomeClubId ? 0 : 1) | (GoalFlags(g) << 1))); WriteVar(w, g.AssistId); }
                    WriteSummary(w, m.Summary);   // v146: lig maçının özeti (rakip raporu)
                }
            }
        }
        private static void ReadLeagues(BinaryReader r, World world, int version)
        {
            world.Leagues.Clear();
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                var lg = new League { Key = r.ReadString(), Name = r.ReadString(), Country = r.ReadString() };
                lg.Tier = r.ReadByte(); lg.Legs = r.ReadByte(); lg.Promotion = r.ReadByte(); lg.Playoff = r.ReadByte(); lg.Relegation = r.ReadByte(); lg.Day = (DayOfWeek)r.ReadByte();
                lg.ClubIds.AddRange(ReadInts(r));
                int nm = r.ReadInt32();
                for (int k = 0; k < nm; k++)
                {
                    var m = new Match { Competition = CompetitionKind.League, Round = (int)ReadVar(r), Date = LeagueEpoch.AddDays(ReadVar(r)), HomeClubId = (int)ReadVar(r), AwayClubId = (int)ReadVar(r) };
                    m.Attendance = (int)ReadVar(r); m.Gate = ReadVar(r); m.Seed = (int)ReadVar(r);
                    m.Played = r.ReadBoolean();
                    if (m.Played)
                    {
                        m.HomeGoals = (int)ReadVar(r); m.AwayGoals = (int)ReadVar(r); int ng = (int)ReadVar(r);
                        for (int q = 0; q < ng; q++)
                        {
                            var g = new MatchGoal { Minute = (int)ReadVar(r), Added = (int)ReadVar(r), PlayerId = (int)ReadVar(r) };
                            byte fl = r.ReadByte(); g.ClubId = (fl & 1) == 0 ? m.HomeClubId : m.AwayClubId; ReadGoalFlags(g, fl >> 1); g.AssistId = (int)ReadVar(r);
                            m.Goals.Add(g);
                        }
                        if (version >= 146) m.Summary = ReadSummary(r, version);
                    }
                    lg.Fixture.Matches.Add(m);
                }
                world.Leagues.Add(lg);
            }
            world.LeaguesChanged();
        }

        private static byte B(int v) => (byte)Math.Max(0, Math.Min(255, v));
        private static ushort U(int v) => (ushort)Math.Max(0, Math.Min(65535, v));

        private static Match ReadMatch(BinaryReader r, int version)
        {
            var m = new Match { Round = r.ReadInt32(), Date = new DateTime(r.ReadInt64()), HomeClubId = r.ReadInt32(), AwayClubId = r.ReadInt32(), Played = r.ReadBoolean(), HomeGoals = r.ReadInt32(), AwayGoals = r.ReadInt32() };
            if (version >= 17) { m.Competition = (CompetitionKind)r.ReadInt32(); m.Leg = r.ReadInt32(); }
            if (version >= 33)
            {
                int ng = r.ReadInt32();
                for (int i = 0; i < ng; i++)
                {
                    var goal = new MatchGoal { Minute = r.ReadInt32(), Added = version >= 45 ? r.ReadInt32() : 0,
                        PlayerId = r.ReadInt32(), ClubId = r.ReadInt32() };
                    ReadGoalFlags(goal, r.ReadByte());
                    goal.AssistId = r.ReadInt32(); m.Goals.Add(goal);
                }
            }
            if (version >= 41) { m.Attendance = r.ReadInt32(); m.Gate = r.ReadInt64(); }
            if (version >= 42) { m.HomeBonus = r.ReadInt64(); m.AwayBonus = r.ReadInt64(); }
            if (version >= 47) m.Seed = r.ReadInt32();
            if (version >= 152) { m.ExtraTime = r.ReadBoolean(); m.PensHome = r.ReadInt16(); m.PensAway = r.ReadInt16(); }
            if (version >= 105) m.Summary = ReadSummary(r, version);
            return m;
        }
        /// <summary>WriteSummary'nin okuması (özet yoksa null).</summary>
        private static MatchSummary ReadSummary(BinaryReader r, int version)
        {
            if (!r.ReadBoolean()) return null;
            {
                var sm = new MatchSummary();
                foreach (var t in sm.Teams)
                {
                    t.Shots = r.ReadByte(); t.OnTarget = r.ReadByte(); t.BigChances = r.ReadByte(); t.Possession = r.ReadByte(); t.Corners = r.ReadByte(); t.Fouls = r.ReadByte(); t.Yellows = r.ReadByte(); t.Reds = r.ReadByte();
                    t.Passes = r.ReadUInt16(); t.PassesOk = r.ReadUInt16(); t.TacklesWon = r.ReadUInt16(); t.Interceptions = r.ReadUInt16(); t.Xg = r.ReadSingle();
                    if (version >= 145) { t.Tackles = r.ReadUInt16(); t.Dribbles = r.ReadUInt16(); t.Offsides = r.ReadByte(); t.Blocked = r.ReadByte(); }
                }
                if (version >= 157)
            {
                foreach (var t in sm.Teams)
                {
                    if (t.Possession == byte.MaxValue) t.Possession = -1;
                    t.ControlSeconds = ReadTime(r);
                }
                sm.NeutralSeconds = ReadTime(r);
            }
            if (version >= 145) foreach (var sh in sm.Shapes) { int ns = r.ReadByte(); for (int i = 0; i < ns; i++) sh.Add(new MatchShapeLine { Mask = r.ReadInt32(), Seconds = r.ReadUInt16(), BigChances = r.ReadByte() }); }
                int np = r.ReadByte();
                for (int i = 0; i < np; i++)
                {
                    var p = new MatchPlayerLine { PlayerId = r.ReadInt32() }; int fl = r.ReadByte(); p.Team = fl & 1; p.Started = (fl & 2) != 0; p.Yellow = (fl & 4) != 0; p.Red = (fl & 8) != 0;
                    // Eski özetteki sarı kart sayısından ihraç nedeni çıkartılamaz.
                    if (version >= 156 && p.Red) p.Dismissal = (Sim.Matches.DismissalKind)((fl >> 4) & 3);
                    p.Slot = r.ReadString();
                    p.Minutes = r.ReadByte(); p.Goals = r.ReadByte(); p.Assists = r.ReadByte(); p.Shots = r.ReadByte(); p.Rating = r.ReadByte() / 10.0;
                    if (version >= 157) { p.OnSecond = ReadTime(r); p.OffSecond = ReadTime(r); }
                sm.Players.Add(p);
                }
                return sm;
            }
        }

        private static void WriteDates(BinaryWriter w, DateTime[] d) { w.Write(d.Length); foreach (var x in d) w.Write(x.Ticks); }
        private static DateTime[] ReadDates(BinaryReader r) { int n = r.ReadInt32(); var d = new DateTime[n]; for (int i = 0; i < n; i++) d[i] = new DateTime(r.ReadInt64()); return d; }

        /// <summary>Avrupa kupası: kimlik, kulüpler ve torbalar, lig evresi maçları, tarihler, evre, eleme turları (eşleşmeler + ayaklar), şampiyon. null → false.</summary>
        private static void WriteEuro(BinaryWriter w, EuroCompetition c)
        {
            w.Write(c != null); if (c == null) return;
            w.Write((int)c.Kind); WriteStr(w, c.Name); WriteStr(w, c.ShortName);
            w.Write(c.ClubIds.Count); foreach (var id in c.ClubIds) { w.Write(id); w.Write(c.Pot.TryGetValue(id, out var p) ? p : 0); }
            w.Write(c.League.Count); foreach (var m in c.League) WriteMatch(w, m);
            WriteDates(w, c.Dates.League); WriteDates(w, c.Dates.Playoff); WriteDates(w, c.Dates.R16); WriteDates(w, c.Dates.QF); WriteDates(w, c.Dates.SF); w.Write(c.Dates.Final.Ticks);
            w.Write((int)c.Stage); w.Write(c.WinnerId ?? -1);
            w.Write(c.Rounds.Count);
            foreach (var rd in c.Rounds)
            {
                w.Write((int)rd.Stage); WriteStr(w, rd.Name); w.Write(rd.Ties.Count);
                foreach (var t in rd.Ties)
                {
                    w.Write(t.HighId); w.Write(t.LowId); w.Write(t.WinnerId ?? -1); w.Write(t.PenaltyWinnerId ?? -1);
                    w.Write(t.First != null); if (t.First != null) WriteMatch(w, t.First);
                    w.Write(t.Second != null); if (t.Second != null) WriteMatch(w, t.Second);
                }
            }
        }

        private static EuroCompetition ReadEuro(BinaryReader r, int version)
        {
            if (!r.ReadBoolean()) return null;
            var c = new EuroCompetition { Kind = (CompetitionKind)r.ReadInt32(), Name = r.ReadString(), ShortName = r.ReadString() };
            int n = r.ReadInt32(); for (int i = 0; i < n; i++) { int id = r.ReadInt32(); c.ClubIds.Add(id); c.Pot[id] = r.ReadInt32(); }
            int nm = r.ReadInt32(); for (int i = 0; i < nm; i++) c.League.Add(ReadMatch(r, version));
            c.Dates = new EuroDates { League = ReadDates(r), Playoff = ReadDates(r), R16 = ReadDates(r), QF = ReadDates(r), SF = ReadDates(r), Final = new DateTime(r.ReadInt64()) };
            c.Stage = (EuroStage)r.ReadInt32(); int win = r.ReadInt32(); c.WinnerId = win < 0 ? (int?)null : win;
            int nr = r.ReadInt32();
            for (int i = 0; i < nr; i++)
            {
                var rd = new KnockoutRound { Stage = (EuroStage)r.ReadInt32(), Name = r.ReadString() };
                int nt = r.ReadInt32();
                for (int k = 0; k < nt; k++)
                {
                    var t = new Tie { HighId = r.ReadInt32(), LowId = r.ReadInt32() };
                    int wid = r.ReadInt32(); t.WinnerId = wid < 0 ? (int?)null : wid;
                    int pid = r.ReadInt32(); t.PenaltyWinnerId = pid < 0 ? (int?)null : pid;
                    if (r.ReadBoolean()) t.First = ReadMatch(r, version);
                    if (r.ReadBoolean()) t.Second = ReadMatch(r, version);
                    rd.Ties.Add(t);
                }
                c.Rounds.Add(rd);
            }
            return c;
        }

        private static void WriteTie(BinaryWriter w, Tie t)
        {
            w.Write(t.HighId); w.Write(t.LowId); w.Write(t.WinnerId ?? -1); w.Write(t.PenaltyWinnerId ?? -1);
            w.Write(t.First != null); if (t.First != null) WriteMatch(w, t.First);
            w.Write(t.Second != null); if (t.Second != null) WriteMatch(w, t.Second);
        }
        private static Tie ReadTie(BinaryReader r, int version)
        {
            var t = new Tie { HighId = r.ReadInt32(), LowId = r.ReadInt32() };
            int wid = r.ReadInt32(); t.WinnerId = wid < 0 ? (int?)null : wid;
            int pid = r.ReadInt32(); t.PenaltyWinnerId = pid < 0 ? (int?)null : pid;
            if (r.ReadBoolean()) t.First = ReadMatch(r, version);
            if (r.ReadBoolean()) t.Second = ReadMatch(r, version);
            return t;
        }

        /// <summary>Championship play-off'u: sıralı dört kulüp, tarihler, evre, kazanan, yarı finaller, final. null → false.</summary>
        private static void WritePlayoff(BinaryWriter w, ChampionshipPlayoff p)
        {
            w.Write(p != null); if (p == null) return;
            WriteInts(w, p.SeedIds); WriteDates(w, p.Dates);
            w.Write((int)p.Stage); w.Write(p.WinnerId ?? -1);
            w.Write(p.SemiFinals.Count); foreach (var t in p.SemiFinals) WriteTie(w, t);
            w.Write(p.Final != null); if (p.Final != null) WriteTie(w, p.Final);
        }
        private static ChampionshipPlayoff ReadPlayoff(BinaryReader r, int version)
        {
            if (!r.ReadBoolean()) return null;
            var p = new ChampionshipPlayoff();
            p.SeedIds.AddRange(ReadInts(r)); p.Dates = ReadDates(r);
            p.Stage = (PlayoffStage)r.ReadInt32(); int win = r.ReadInt32(); p.WinnerId = win < 0 ? (int?)null : win;
            int nt = r.ReadInt32(); for (int i = 0; i < nt; i++) p.SemiFinals.Add(ReadTie(r, version));
            if (r.ReadBoolean()) p.Final = ReadTie(r, version);
            return p;
        }

        /// <summary>v117: biten sezonların arşivi (Model.SeasonArchive; tasarım §2.10) — sezon başına kimlik, kulüp listeleri ve sıralar, lig ve Championship fikstürü, play-off, Avrupa kupaları, FA Cup,
        /// oyuncu istatistikleri (oyuncu, kulüp, yarışma başına sayaçlar). Yarışmalar süren sezonunkilerle aynı yazıcılarla yazılır.
        /// v124: Championship'ten düşenler ve arka plan liglerinin biten sezonu (lig başına kimlik, son tablo — satır başına kulüp ve sekiz sayı, değişken uzunlukta —, çıkan ve düşen kulüpler).</summary>
        private static void WriteHistory(BinaryWriter w, List<SeasonArchive> history)
        {
            w.Write(history.Count);
            foreach (var a in history)
            {
                w.Write(a.Season); w.Write(a.Year);
                WriteInts(w, a.SuperLigClubIds); WriteInts(w, a.ChampionshipClubIds); WriteInts(w, a.LeagueOrder); WriteInts(w, a.ChampionshipOrder); WriteInts(w, a.RelegatedIds); WriteInts(w, a.PromotedIds);
                w.Write(a.Fixture.Matches.Count); foreach (var m in a.Fixture.Matches) WriteMatch(w, m);
                w.Write(a.ChampionshipFixture != null); if (a.ChampionshipFixture != null) { w.Write(a.ChampionshipFixture.Matches.Count); foreach (var m in a.ChampionshipFixture.Matches) WriteMatch(w, m); }
                WritePlayoff(w, a.ChampionshipPlayoff);
                WriteEuro(w, a.ChampionsLeague); WriteEuro(w, a.EuropaLeague);
                WriteCup(w, a.FaCup);
                w.Write(a.Players.Count);
                foreach (var ps in a.Players)
                {
                    w.Write(ps.PlayerId); w.Write(ps.ClubId); w.Write((byte)ps.Stats.Count);
                    foreach (var kv in ps.Stats.OrderBy(k => k.Key))
                    {
                        var c = kv.Value; w.Write((byte)kv.Key);
                        w.Write(c.Apps); w.Write(c.SubApps); w.Write(c.Goals); w.Write(c.Assists); w.Write(c.MotM); w.Write(c.Yellows); w.Write(c.Reds); w.Write(c.CleanSheets); w.Write(c.Shots); w.Write(c.Minutes); w.Write(c.Rated); w.Write(c.RatingSum);
                    }
                }
                // v124: Championship'ten düşenler ve arka plan liglerinin biten sezonu
                WriteInts(w, a.ChampionshipRelegatedIds);
                w.Write(a.Leagues.Count);
                foreach (var ls in a.Leagues)
                {
                    WriteStr(w, ls.Key); WriteStr(w, ls.Name); WriteStr(w, ls.Country); w.Write(B(ls.Tier)); w.Write(ls.Finished);
                    WriteVar(w, ls.Table.Count);
                    foreach (var row in ls.Table) { WriteVar(w, row.ClubId); WriteVar(w, row.P); WriteVar(w, row.W); WriteVar(w, row.D); WriteVar(w, row.L); WriteVar(w, row.GF); WriteVar(w, row.GA); WriteVar(w, row.Pts); }
                    WriteInts(w, ls.PromotedIds); WriteInts(w, ls.RelegatedIds);
                }
                WritePreview(w, a.Preview);   // v139: sezonun önizlemesi
                WriteLeagueCup(w, a.LeagueCup); WriteShield(w, a.CommunityShield);   // v144
            }
        }

        /// <summary>v139: sezon önizlemesi (Model.SeasonPreview) — var mı, sezonun yılı, yayım günü, tahmini sırayla kulüp ve oran (pay, payda; değişken uzunlukta).</summary>
        private static void WritePreview(BinaryWriter w, SeasonPreview p)
        {
            w.Write(p != null); if (p == null) return;
            w.Write(p.Year); w.Write(p.Date.Ticks);
            WriteVar(w, p.Rows.Count);
            foreach (var row in p.Rows) { WriteVar(w, row.ClubId); WriteVar(w, row.Num); WriteVar(w, row.Den); }
        }
        private static SeasonPreview ReadPreview(BinaryReader r)
        {
            if (!r.ReadBoolean()) return null;
            var p = new SeasonPreview { Year = r.ReadInt32(), Date = new DateTime(r.ReadInt64()) };
            int n = (int)ReadVar(r);
            for (int i = 0; i < n; i++) p.Rows.Add(new PreviewRow { ClubId = (int)ReadVar(r), Num = (int)ReadVar(r), Den = (int)ReadVar(r) });
            return p;
        }
        private static void ReadHistory(BinaryReader r, int version, World world)
        {
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                var a = new SeasonArchive { Season = r.ReadInt32(), Year = r.ReadInt32() };
                a.SuperLigClubIds.AddRange(ReadInts(r)); a.ChampionshipClubIds.AddRange(ReadInts(r)); a.LeagueOrder.AddRange(ReadInts(r)); a.ChampionshipOrder.AddRange(ReadInts(r)); a.RelegatedIds.AddRange(ReadInts(r)); a.PromotedIds.AddRange(ReadInts(r));
                int nm = r.ReadInt32(); for (int k = 0; k < nm; k++) a.Fixture.Matches.Add(ReadMatch(r, version));
                if (r.ReadBoolean()) { var cf = new Fixture(); int ncm = r.ReadInt32(); for (int k = 0; k < ncm; k++) cf.Matches.Add(ReadMatch(r, version)); a.ChampionshipFixture = cf; }
                a.ChampionshipPlayoff = ReadPlayoff(r, version);
                a.ChampionsLeague = ReadEuro(r, version); a.EuropaLeague = ReadEuro(r, version);
                a.FaCup = ReadCup(r, version);
                int np = r.ReadInt32();
                for (int k = 0; k < np; k++)
                {
                    var ps = new PlayerSeason { PlayerId = r.ReadInt32(), ClubId = r.ReadInt32() };
                    int nk = r.ReadByte();
                    for (int j = 0; j < nk; j++)
                    {
                        int key = r.ReadByte();
                        ps.Stats[key] = new CompStats { Apps = r.ReadInt32(), SubApps = r.ReadInt32(), Goals = r.ReadInt32(), Assists = r.ReadInt32(), MotM = r.ReadInt32(), Yellows = r.ReadInt32(), Reds = r.ReadInt32(), CleanSheets = r.ReadInt32(), Shots = r.ReadInt32(), Minutes = r.ReadInt32(), Rated = r.ReadInt32(), RatingSum = r.ReadDouble() };
                    }
                    a.Players.Add(ps);
                }
                if (version >= 124)
                {
                    a.ChampionshipRelegatedIds.AddRange(ReadInts(r));
                    int nl = r.ReadInt32();
                    for (int k = 0; k < nl; k++)
                    {
                        var ls = new LeagueSeason { Key = r.ReadString(), Name = r.ReadString(), Country = r.ReadString(), Tier = r.ReadByte(), Finished = r.ReadBoolean() };
                        int nr = (int)ReadVar(r);
                        for (int j = 0; j < nr; j++) ls.Table.Add(new LeagueRow { ClubId = (int)ReadVar(r), P = (int)ReadVar(r), W = (int)ReadVar(r), D = (int)ReadVar(r), L = (int)ReadVar(r), GF = (int)ReadVar(r), GA = (int)ReadVar(r), Pts = (int)ReadVar(r) });
                        ls.PromotedIds.AddRange(ReadInts(r)); ls.RelegatedIds.AddRange(ReadInts(r));
                        a.Leagues.Add(ls);
                    }
                }
                if (version >= 139) a.Preview = ReadPreview(r);
                if (version >= 144) { a.LeagueCup = ReadLeagueCup(r, version); a.CommunityShield = ReadShield(r, version); }
                world.History.Add(a);
            }
        }

        /// <summary>v144: Carabao Cup — ad, kulüpler, 2. ve 3. turda girenler, tarihler, evre, şampiyon, turlar (evre, ad, eşleşmeler, bay geçenler). null → false.</summary>
        private static void WriteLeagueCup(BinaryWriter w, LeagueCup c)
        {
            w.Write(c != null); if (c == null) return;
            WriteStr(w, c.Name); WriteInts(w, c.ClubIds); WriteInts(w, c.SecondRoundEntrants); WriteInts(w, c.ThirdRoundEntrants); WriteDates(w, c.Dates);
            w.Write((int)c.Stage); w.Write(c.WinnerId ?? -1);
            w.Write(c.Rounds.Count);
            foreach (var rd in c.Rounds) { w.Write((int)rd.Stage); WriteStr(w, rd.Name); w.Write(rd.Ties.Count); foreach (var t in rd.Ties) WriteTie(w, t); WriteInts(w, rd.Byes); }
        }
        private static LeagueCup ReadLeagueCup(BinaryReader r, int version)
        {
            if (!r.ReadBoolean()) return null;
            var c = new LeagueCup { Name = r.ReadString() };
            c.ClubIds.AddRange(ReadInts(r)); c.SecondRoundEntrants.AddRange(ReadInts(r)); c.ThirdRoundEntrants.AddRange(ReadInts(r)); c.Dates = ReadDates(r);
            c.Stage = (LeagueCupStage)r.ReadInt32(); int win = r.ReadInt32(); c.WinnerId = win < 0 ? (int?)null : win;
            int nr = r.ReadInt32();
            for (int i = 0; i < nr; i++)
            {
                var rd = new LeagueCupRound { Stage = (LeagueCupStage)r.ReadInt32(), Name = r.ReadString() };
                int nt = r.ReadInt32(); for (int k = 0; k < nt; k++) rd.Ties.Add(ReadTie(r, version));
                rd.Byes.AddRange(ReadInts(r));
                c.Rounds.Add(rd);
            }
            return c;
        }
        /// <summary>v144: Community Shield — ad, maç (eşleşme), şampiyon. null → false.</summary>
        private static void WriteShield(BinaryWriter w, CommunityShield s)
        {
            w.Write(s != null && s.Tie != null); if (s == null || s.Tie == null) return;
            WriteStr(w, s.Name); WriteTie(w, s.Tie); w.Write(s.WinnerId ?? -1);
        }
        private static CommunityShield ReadShield(BinaryReader r, int version)
        {
            if (!r.ReadBoolean()) return null;
            var s = new CommunityShield { Name = r.ReadString() };
            s.Tie = ReadTie(r, version); int win = r.ReadInt32(); s.WinnerId = win < 0 ? (int?)null : win;
            return s;
        }

        /// <summary>FA Cup: kulüpler, tarihler, evre, turlar (eşleşmeler), şampiyon. null → false.</summary>
        private static void WriteCup(BinaryWriter w, DomesticCup c)
        {
            w.Write(c != null); if (c == null) return;
            w.Write((int)c.Kind); WriteStr(w, c.Name); WriteInts(w, c.ClubIds); WriteDates(w, c.Dates);
            w.Write((int)c.Stage); w.Write(c.WinnerId ?? -1);
            w.Write(c.Rounds.Count);
            foreach (var rd in c.Rounds) { w.Write((int)rd.Stage); WriteStr(w, rd.Name); w.Write(rd.Ties.Count); foreach (var t in rd.Ties) WriteTie(w, t); }
        }
        private static DomesticCup ReadCup(BinaryReader r, int version)
        {
            if (!r.ReadBoolean()) return null;
            var c = new DomesticCup { Kind = (CompetitionKind)r.ReadInt32(), Name = r.ReadString() };
            c.ClubIds.AddRange(ReadInts(r)); c.Dates = ReadDates(r);
            if (c.Dates.Length == 7) c.Dates = new[] { c.Dates[0], c.Dates[1], c.Dates[2], c.Dates[3], c.Dates[4], c.Dates[6] };   // eski biçim: iki ayaklı yarı final ([4],[5]) + final [6] → tek yarı final + final (çekilmiş rövanşlar kayıtta kalır)
            c.Stage = (CupStage)r.ReadInt32(); int win = r.ReadInt32(); c.WinnerId = win < 0 ? (int?)null : win;
            int nr = r.ReadInt32();
            for (int i = 0; i < nr; i++)
            {
                var rd = new CupRound { Stage = (CupStage)r.ReadInt32(), Name = r.ReadString() };
                int nt = r.ReadInt32(); for (int k = 0; k < nt; k++) rd.Ties.Add(ReadTie(r, version));
                c.Rounds.Add(rd);
            }
            return c;
        }

        /// <summary>Oyuncunun bağımsız kopyası — kayda yazılan bütün alanlarıyla (genç kalıbı ve kalıptan üretilen genç; WorldGen.YouthGen).</summary>
        public static Player Clone(Player p)
        {
            using (var ms = new MemoryStream())
            {
                using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true)) WritePlayer(w, p);
                ms.Position = 0;
                using (var r = new BinaryReader(ms, Encoding.UTF8, leaveOpen: true)) return ReadPlayer(r, Version);
            }
        }

        private static void WritePlayer(BinaryWriter w, Player p)
        {
            w.Write(p.Id); WriteStr(w, p.Name); w.Write(p.Age); WriteStr(w, p.Nation); w.Write((int)p.Position);
            w.Write(p.AltPositions.Count); foreach (var a in p.AltPositions) w.Write((int)a);
            w.Write((int)p.PreferredFoot); w.Write((byte)p.WeakFoot); w.Write((byte)p.SkillMoves); w.Write((short)p.HeightCm); w.Write((short)p.WeightKg);
            WriteStrs(w, p.PlayStyles);
            var at = p.Attributes.ToArray(); w.Write((byte)at.Length); foreach (var v in at) w.Write((byte)v);
            w.Write((byte)HiddenInfo.Count); for (int i = 0; i < HiddenInfo.Count; i++) w.Write((byte)p.Hidden[(HiddenAttr)i]);
            WriteNullableInt(w, p.ClubId);
            w.Write(p.SourceOvr); w.Write(p.OvrAdjust); WriteNullableInt(w, p.Potential);
            w.Write(p.Value); w.Write(p.ValueFromData); w.Write(p.Wage);
            w.Write(p.PaLow); w.Write(p.PaHigh);
            w.Write(p.Condition); w.Write(p.Sharpness); w.Write((int)p.Morale); w.Write((int)p.PlayingTimeHappiness); w.Write(p.MoralePts); w.Write(p.BenchRun);
            w.Write(p.Apps); w.Write(p.SubApps); w.Write(p.Goals); w.Write(p.Assists);
            w.Write(p.RecentRatings.Count); foreach (var r in p.RecentRatings) w.Write(r);
            w.Write(p.Injured);
            if (p.Injury != null) { w.Write(p.Injury.Name ?? ""); w.Write((int)p.Injury.Severity); w.Write(p.Injury.Start.Ticks); w.Write(p.Injury.TotalDays); w.Write(p.Injury.Salt); w.Write(p.Injury.Progress); w.Write(p.Injury.InjectionUsed); }   // v29; Progress v80; InjectionUsed v112
            w.Write(p.ContractUntil);   // v10
            w.Write(p.LearningPosition.HasValue); if (p.LearningPosition.HasValue) { w.Write((int)p.LearningPosition.Value); w.Write(p.LearningProgress); }   // v20
            w.Write(p.FocusAttr.HasValue); if (p.FocusAttr.HasValue) { w.Write((int)p.FocusAttr.Value); w.Write(p.FocusProgress); }   // v24
            w.Write(p.PositionRatings.Count); foreach (var kv in p.PositionRatings) { w.Write((int)kv.Key); w.Write(kv.Value); }   // v26
            w.Write(p.Number); w.Write((byte)Sim.Suspension.Groups); for (int g = 0; g < Sim.Suspension.Groups; g++) { w.Write(p.GroupYellows[g]); w.Write(p.Bans[g]); }   // v33; v86: yarışma grubuna göre sarı sayacı ve ceza
            w.Write(p.TransferListed); w.Write(p.AskingPrice);   // v65
            w.Write(p.LoanListed);   // v70
            w.Write(p.Retiring);   // v126: emeklilik açıklaması
            w.Write((byte)Math.Max(0, Math.Min(255, p.RetireAge)));   // v148: emeklilik kurası (son sezonun yaşı)
            WriteNullableDate(w, p.OfferedOn); w.Write(p.OfferPrice);   // v94
            w.Write(p.CompStats.Count);   // v48: yarışma başına sezon istatistikleri (anahtar sırasıyla)
            foreach (var kv in p.CompStats.OrderBy(k => k.Key)) { var c = kv.Value; w.Write(kv.Key); w.Write(c.Apps); w.Write(c.SubApps); w.Write(c.Goals); w.Write(c.Assists); w.Write(c.MotM); w.Write(c.Yellows); w.Write(c.Reds); w.Write(c.CleanSheets); w.Write(c.Shots); w.Write(c.Minutes); w.Write(c.Rated); w.Write(c.RatingSum); }
            WriteNullableDate(w, p.JoinedOn);   // v87
            Net.CommandCodec.WriteContractItems(w, p.Clauses);   // v91
            w.Write(p.ListTalkKind); w.Write(p.ListTalkDay); w.Write(p.ListUpsetDrop); w.Write(p.ListUpsetDays);   // v107
            w.Write(p.PlayTalkDay); w.Write(p.PlayTalkFrom); w.Write(p.PlayUpsetDrop); w.Write(p.PlayUpsetStep); w.Write(p.PromiseLeft); w.Write(p.PromiseNeed);   // v108
            w.Write(p.FormStar); w.Write(p.FormRated); WriteNullableDate(w, p.LastRatedOn);   // v109
            w.Write(p.PlayTalkTries);   // v110
            w.Write(p.RegTalkDay); w.Write(p.RegPromiseCloses); w.Write(p.RegUpsetDrop); w.Write(p.RegUpsetDays);   // v113
            w.Write(p.BackFromInjury);   // v114
            w.Write(p.ValueOvr);   // v118
            w.Write(p.DevLog.Count); foreach (int e in p.DevLog) w.Write(e);   // v119: gelişim kaydı (paketli: ay sayacı · nitelik · fark)
            w.Write((byte)p.WingBackR); w.Write((byte)p.WingBackL);   // v122
            w.Write(p.SharpLog);   // v129: maç formu günlüğü (Fitness.SharpLogDays bayt)
            w.Write(p.RestUntilDay);   // v142: oyuncu başına dinlenme
            w.Write(p.FocusFrom);
            w.Write(p.SquadWorkDay); w.Write(p.SquadWorkDays); w.Write(p.SquadAttended);   // v143: ek odağın başlangıç değeri
        }

        private static void WriteDraft(BinaryWriter w, DraftState d)
        {
            w.Write(d.Active); w.Write(d.Resolved); w.Write((int)d.Stage); w.Write(d.AuctionIndex); w.Write(d.AuctionTurnSeat); w.Write(d.AuctionRound);
            w.Write(d.ListRound); WriteInts(w, d.SoldPlayerIds);   // v11
            for (int s = 0; s < World.HumanSeats; s++)
            {
                var st = d.Seats[s];
                w.Write(st != null);
                if (st == null) continue;
                w.Write(st.Seat); w.Write((int)st.Phase); WriteInts(w, st.Offered); WriteInts(w, st.Wish); WriteInts(w, st.PrePicks);
                w.Write(st.BandCounts.Length); foreach (var b in st.BandCounts) w.Write(b);
                w.Write(st.ScoutPct); w.Write(st.ReplacedInBandA); w.Write(st.NegotiationDone);
                WriteInts(w, st.Picks); w.Write(st.ContractYears.Count); foreach (var kv in st.ContractYears) { w.Write(kv.Key); w.Write(kv.Value); }   // v10
                WriteInts(w, st.Confirmed);   // v11
                w.Write(st.LoanDecided);   // v12
                WriteInts(w, st.StaffList); WriteInts(w, st.StaffPicks); w.Write(st.StaffDone);   // v78
                w.Write(st.Negotiations.Count);
                foreach (var n in st.Negotiations.Values) WriteNegotiation(w, n);
            }
            w.Write(d.Auction.Count);
            foreach (var a in d.Auction)
            {
                w.Write(a.PlayerId); WriteInts(w, a.Bidders); WriteInts(w, a.Passed); w.Write(a.LeaderSeat); w.Write(a.Bid); w.Write(a.Closed);
                w.Write(a.History.Count); foreach (var h in a.History) { w.Write(h.Seat); w.Write(h.Amount); w.Write(h.Round); }
            }
            w.Write(d.Transfers.Count);
            foreach (var t in d.Transfers) { w.Write(t.PlayerId); WriteNullableInt(w, t.FromClubId); w.Write(t.Seat); w.Write(t.Fee); w.Write(t.Auction); WriteNullableInt(w, t.ReplacementId); w.Write(t.FromYouth); }
        }

        // ============================ OKUMA ============================
        /// <summary>Yalnızca başlığı okur (yükleme ekranında özet göstermek için).</summary>
        public static Header ReadHeader(string path)
        {
            using var fs = File.OpenRead(path);
            using var gz = new GZipStream(fs, CompressionMode.Decompress);
            using var r = new BinaryReader(gz, Encoding.UTF8);
            CheckMagic(r);
            var h = new Header { Version = r.ReadInt32(), SavedAt = new DateTime(r.ReadInt64(), DateTimeKind.Utc), Description = r.ReadString() };
            if (h.Version < MinVersion) throw new InvalidDataException(TooOld(h.Version));
            if (h.Version >= 14) { h.Online = r.ReadBoolean(); h.HumanCount = r.ReadInt32(); h.Club = r.ReadString(); h.Manager = r.ReadString(); h.Date = r.ReadString(); }
            else { h.HumanCount = 0; }
            return h;
        }

        /// <summary>Dosyadan yükleme: maç tuzu yenilenir — kayıt yüklenip aynı maç yeniden oynanınca farklı bir maç oynanır (oyuncuların günü, şutlar, haylaytlar). Ağ anlık görüntüsü (<see cref="FromBytes"/>) tuzu korur: iki bilgisayar aynı maçı hesaplar.</summary>
        public static GameSession ReadFile(string path, out int localSeat) { var s = FromBytes(File.ReadAllBytes(path), out localSeat); s.World.Reseed(); s.ResetTurnFlags(); if (s.World.AiLeagueMean == null) AiTactics.RefreshLeagueReference(s.World); return s; }   // diskten: maç tuzu yenilenir, günün bayrakları sıfırlanır

        /// <summary>Eski kayıttaki maç içi talimat komutu (Kind 2: paket iki int'e bölünmüş): v49 öncesi 19 kademelik paket açılır ve 16. kademe (ofsayt tuzağı) düşer; v56 öncesi 18 kademeden 13. (kaleci dağıtımı) düşer;
        /// v57 öncesi 17 kademeden 14. (korner) ve 12. (orta türü) düşer, 10. (Shooting → Patience) ters çevrilir; v58 öncesi 15 kademeden 11. (orta sıklığı) düşer; v59 öncesi 14 kademeye 15. (pas alımı, Balanced), v60 öncesi 16. (uzaktan şut, Balanced) eklenir; v61 öncesi 13. (rakip kaleciye baskı) düşer; bugünkü kademe sayısıyla yeniden paketlenir (kademeler bugünkü aralığa kırpılır).</summary>
        private static MatchCommandRecord RemapInstr(int version, MatchCommandRecord c)
        {
            if (version >= 61 || c.Kind != 2) return c;
            int n = version < 49 ? 19 : version < 56 ? 18 : version < 57 ? 17 : version < 58 ? 15 : version < 59 ? 14 : version < 60 ? 15 : 16;
            long packed = (long)c.A | ((long)c.B << 30); var old = new int[n]; for (int i = 0; i < n; i++) { old[i] = (int)(packed % 5) - 2; packed /= 5; }
            var kept = new List<int>(); for (int i = 0; i < n; i++) { if (version < 49 && i == 15) continue; kept.Add(old[i]); }
            if (version < 56) kept.RemoveAt(12);   // kaleci dağıtımı (18 kademelik dizide 13.)
            if (version < 57) { kept.RemoveAt(13); kept.RemoveAt(11); kept[9] = -kept[9]; }   // korner (17 kademelik dizide 14.), orta türü (12.); Shooting → Patience işareti ters
            if (version < 58) kept.RemoveAt(10);   // orta sıklığı (15 kademelik dizide 11.)
            if (kept.Count > 12) kept.RemoveAt(12);   // rakip kaleciye baskı (13.; v61 öncesi her dizide aynı yerde — sona eklenen pas alımı ve uzaktan şut bir geri kayar)
            var t = new Sim.Tactic(); for (int k = 0; k < kept.Count && k < Sim.Tactic.InstructionCount; k++) t.Instr[k] = Sim.Tactic.Clamp((Sim.Instruction)k, kept[k]);
            long np = t.PackInstructions(); c.A = (int)(np & 0x3FFFFFFF); c.B = (int)(np >> 30); return c;
        }

        /// <summary>v48 öncesi kayıt: oynanmış bütün maçların gol kayıtlarından (golcü, asist, yarışma) oyuncuların yarışma istatistiğine gol ve asist yazılır — ligin gol / asist krallığı
        /// eski kayıtta da dolu açılır; maç sayısı, puan, kart ve maçın oyuncusu yalnız bundan sonraki maçlardan birikir.</summary>
        private static void BackfillCompStats(World world)
        {
            var all = world.Fixture.Matches
                .Concat(world.EuroCompetitions.SelectMany(c => c.AllMatches))
                .Concat(world.FaCup?.AllMatches ?? Enumerable.Empty<Match>())
                .Concat(world.LeagueCup?.AllMatches ?? Enumerable.Empty<Match>())
                .Concat(world.Friendlies)
                .Concat(world.ChampionshipFixture?.Matches ?? Enumerable.Empty<Match>());
            foreach (var m in all)
            {
                if (m == null || !m.Played) continue;
                foreach (var g in m.Goals)
                {
                    if (g.OwnGoal) continue;
                        var sc = world.GetPlayer(g.PlayerId); if (sc != null) sc.StatsFor((int)m.Competition).Goals++;
                    var asP = g.AssistId >= 0 ? world.GetPlayer(g.AssistId) : null; if (asP != null) asP.StatsFor((int)m.Competition).Assists++;
                }
            }
        }

        /// <summary>Okunurken bulunan eski (v147–150) aramalar: kulüp, arama, kadroya göre seviye (yetenek, potansiyel) — oyuncular okunduktan sonra yıldıza çevrilir.</summary>
        [ThreadStatic] private static List<(Club club, ScoutSearch s, int ability, int potential)> _legacySearches;

        public static GameSession FromBytes(byte[] bytes, out int localSeat)
        {
            _legacySearches = new List<(Club, ScoutSearch, int, int)>();
            using var ms = new MemoryStream(bytes);
            using var gz = new GZipStream(ms, CompressionMode.Decompress);
            using var r = new BinaryReader(gz, Encoding.UTF8);
            CheckMagic(r);
            int version = r.ReadInt32();
            if (version > Version) throw new InvalidDataException($"kayıt sürümü {version} bu oyundan yeni (desteklenen {Version})");
            if (version < MinVersion) throw new InvalidDataException(TooOld(version));
            r.ReadInt64(); r.ReadString();   // kayıt zamanı, açıklama
            bool online = false;
            if (version >= 14) { online = r.ReadBoolean(); r.ReadInt32(); r.ReadString(); r.ReadString(); r.ReadString(); }   // v14 başlık ekleri
            int seats = version >= 14 ? World.HumanSeats : 4;   // v≤13 kayıtlarda 4 koltuk yazılıydı

            var world = new World { Settings = ReadSettings(r, version) };
            ReadCalendar(r, world.Calendar);
            int nc = r.ReadInt32();
            for (int i = 0; i < nc; i++) world.AddClub(ReadClub(r, version));
            world.SuperLigClubIds.AddRange(ReadInts(r));
            int np = r.ReadInt32();
            for (int i = 0; i < np; i++) world.AddPlayer(ReadPlayer(r, version));
            if (version >= 126) { int nr = r.ReadInt32(); for (int i = 0; i < nr; i++) world.AddRetired(ReadPlayer(r, version)); }
            if (version >= 127) { int ny = r.ReadInt32(); for (int i = 0; i < ny; i++) { int y = r.ReadInt32(), n = r.ReadInt32(); for (int k = 0; k < n; k++) world.AddAcademy(ReadPlayer(r, version), y); } }
            if (version >= 128) { int ny = r.ReadInt32(); for (int i = 0; i < ny; i++) { int y = r.ReadInt32(), n = r.ReadInt32(); for (int k = 0; k < n; k++) world.AddTemplate(ReadPlayer(r, version), y); } }
            if (version < 80) foreach (var p in world.Players) p.Injury?.ProgressFromDates(world.Calendar.Today);   // eski kayıt: biriken iyileşme takvimden (başlangıçtan bugüne)
            if (version < 81)   // zaman geçirme mentaliteyle (karar): menajer taktiklerinde Standard kalmış talimat mentalitenin değerine — elle seçilmiş Never / More often korunur
                foreach (var c in world.Clubs.Where(c => c.IsHuman)) foreach (var t in c.Tactics) if (t.Get(Sim.Instruction.TimeWasting) == 0) t.Set(Sim.Instruction.TimeWasting, Sim.Tactic.AutoTimeWasting(t.Mentality));
            int nm = r.ReadInt32();
            for (int i = 0; i < nm; i++) world.Fixture.Matches.Add(ReadMatch(r, version));
            world.Draft = ReadDraft(r, version, seats);
            if (version >= 17) { world.ChampionsLeague = ReadEuro(r, version); world.EuropaLeague = ReadEuro(r, version); }
            if (version >= 18) world.FaCup = ReadCup(r, version);
            if (version >= 22) { int nf = r.ReadInt32(); for (int i = 0; i < nf; i++) world.Friendlies.Add(ReadMatch(r, version)); }
            if (version >= 29) world.InjuriesSeeded = r.ReadBoolean();
            if (version >= 30)
            {
                int nd = r.ReadInt32();
                for (int i = 0; i < nd; i++)
                {
                    var dl = new TransferDeal { Id = r.ReadInt32(), PlayerId = r.ReadInt32(), Seat = r.ReadInt32(), BuyerClubId = r.ReadInt32(), SellerClubId = ReadNullableInt(r) };
                    dl.Fee = r.ReadInt64(); dl.Wage = r.ReadInt64(); dl.Years = r.ReadInt32(); dl.Status = (DealStatus)r.ReadInt32(); dl.Opened = new DateTime(r.ReadInt64());
                    if (r.ReadBoolean()) dl.AgreedOn = new DateTime(r.ReadInt64());
                    if (r.ReadBoolean()) dl.CompletesOn = new DateTime(r.ReadInt64());
                    if (r.ReadBoolean()) dl.Talks = ReadNegotiation(r, version);
                    if (version >= 65) dl.Sale = r.ReadBoolean();
                    if (version >= 87) dl.BidId = r.ReadInt32();
                    if (version >= 91) { int lg = version >= 93 ? 0 : version == 92 ? 2 : 1; dl.Offer = Net.CommandCodec.ReadContract(r, lg); dl.Counter = Net.CommandCodec.ReadContract(r, lg); dl.Agreed = Net.CommandCodec.ReadContract(r, lg); }
                    if (version >= 92) { dl.AgentAsk = r.ReadInt64(); dl.AgentDrops = r.ReadInt32(); }
                    if (version >= 95) { dl.Confirmed = r.ReadBoolean(); dl.ConfirmOn = ReadNullableDate(r); dl.DelaysLeft = r.ReadInt32(); dl.CalledOff = r.ReadBoolean(); }
                    else dl.Confirmed = dl.Status == DealStatus.Agreed || dl.Status == DealStatus.Completed;   // onay adımından önceki kayıt: anlaşılmış alımın tutarı bütçeden ayrılmıştı
                    if (version >= 97) { dl.YearsAsk = r.ReadInt32(); dl.YearsPush = r.ReadInt32(); dl.YearsDrops = r.ReadInt32(); }
                    if (version >= 115) dl.ReplacementId = r.ReadInt32();
                    if (version >= 133) dl.Chosen = r.ReadBoolean(); else dl.Chosen = !dl.Sale && dl.Status == DealStatus.Agreed;   // eski kayıt: imza oyuncuyu bağlıyordu
                    world.Deals.Add(dl);
                }
            }
            if (version >= 33)
            {
                int nmc = r.ReadInt32();
                for (int i = 0; i < nmc; i++)
                {
                    var mc = RemapInstr(version, new MatchCommandRecord { MatchKey = r.ReadString(), Chain = r.ReadInt32(), ClubId = r.ReadInt32(), Kind = r.ReadInt32(), A = r.ReadInt32(), B = r.ReadInt32() });
                    if (version >= 155 && (mc.Kind == GameSession.MatchCmdLineup || mc.Kind == GameSession.MatchCmdCancel))
                    { mc.RequestId = new Guid(r.ReadBytes(16)); mc.Edits = Net.CommandCodec.ReadEdits(r); }
                    world.MatchCommands.Add(mc);
                }
            }
            if (version >= 34) world.MatchSalt = r.ReadInt32();
            if (version >= 103) { int nl = r.ReadInt32(); if (nl > 0) { var lm = new double[nl]; var ls = new double[nl]; for (int i = 0; i < nl; i++) lm[i] = r.ReadDouble(); for (int i = 0; i < nl; i++) ls[i] = r.ReadDouble(); world.AiLeagueMean = lm; world.AiLeagueSd = ls; } }
            if (version >= 39) { world.ChampionshipClubIds.AddRange(ReadInts(r)); foreach (var id in world.ChampionshipClubIds) { var cc = world.GetClub(id); if (cc != null) cc.InChampionship = true; } }
            if (version >= 78)
            {
                int nst = r.ReadInt32();
                for (int i = 0; i < nst; i++)
                {
                    Staff st;
                    if (version >= 125)
                    {
                        st = new Staff { Id = r.ReadInt32(), Name = r.ReadString(), Nation = r.ReadString(), Age = r.ReadByte(), Role = (StaffRole)r.ReadByte() };
                        for (int k = 0; k < Staff.AttrCount; k++) st.Attr[k] = r.ReadByte();
                        st.Wage = r.ReadInt64(); st.ClubId = ReadNullableInt(r); st.ContractUntil = r.ReadInt16(); st.ClubName = r.ReadString();
                        st.Quality = Staff.QualityOf(st.Role, st.Attr);
                    }
                    else
                    {
                        st = new Staff { Id = r.ReadInt32(), Name = r.ReadString(), Nation = r.ReadString(), Age = r.ReadInt32(), Role = (StaffRole)r.ReadInt32(), Quality = r.ReadInt32() };
                        int na = r.ReadInt32(); for (int k = 0; k < na; k++) { int v = r.ReadInt32(); if (k < st.Attr.Length) st.Attr[k] = v; }
                        st.Wage = r.ReadInt64(); st.ClubId = ReadNullableInt(r); st.ContractUntil = r.ReadInt32();
                    }
                    world.Staff.Add(st);
                }
            }
            if (version >= 40 && r.ReadBoolean()) { var cf = new Fixture(); int ncm = r.ReadInt32(); for (int i = 0; i < ncm; i++) cf.Matches.Add(ReadMatch(r, version)); world.ChampionshipFixture = cf; }
            if (version >= 116) world.ChampionshipPlayoff = ReadPlayoff(r, version);
            if (version >= 123) ReadLeagues(r, world, version);
            if (version >= 87)
            {
                int nb = r.ReadInt32();
                for (int i = 0; i < nb; i++)
                {
                    var b = new TransferBid { Id = r.ReadInt32(), PlayerId = r.ReadInt32(), BuyerClubId = r.ReadInt32(), SellerClubId = r.ReadInt32(), BuyerSeat = r.ReadInt32(), SellerSeat = r.ReadInt32(), Status = (BidStatus)r.ReadInt32(), Round = r.ReadInt32() };
                    bool tl = version < 93;   // v87–v92: şartlarda kilit alanları
                    b.Offer = Net.CommandCodec.ReadTerms(r, tl) ?? new BidTerms(); b.Counter = Net.CommandCodec.ReadTerms(r, tl); b.Previous = Net.CommandCodec.ReadTerms(r, tl); b.Agreed = Net.CommandCodec.ReadTerms(r, tl);
                    b.Opened = new DateTime(r.ReadInt64()); b.ReplyOn = ReadNullableDate(r); b.ClosedOn = ReadNullableDate(r); if (version < 88) ReadNullableDate(r);   // v87: ret sonrası bekleme günü (okunur, kullanılmaz)
                    b.Standing = r.ReadInt32(); b.OpenAsk = r.ReadInt64(); b.Ask = r.ReadInt64(); b.AskFloor = r.ReadInt64(); b.MaxRounds = r.ReadInt32(); b.Final = r.ReadBoolean(); b.Response = r.ReadString(); if (version >= 89) { b.Draw = r.ReadInt32(); b.DrawBase = r.ReadInt64(); b.Talked = r.ReadBoolean(); } if (version >= 90) b.TalksOn = ReadNullableDate(r);
                    if (version >= 94) { b.Ceiling = r.ReadInt64(); b.Bumped = r.ReadBoolean(); }
                    if (version >= 106) { int ns = r.ReadInt32(); for (int k = 0; k < ns; k++) b.Steps.Add(new BidStep { Date = new DateTime(r.ReadInt64()), ClubId = r.ReadInt32(), Final = r.ReadBoolean(), Terms = Net.CommandCodec.ReadTerms(r, false) ?? new BidTerms() }); }
                    world.Bids.Add(b);
                }
                int no = r.ReadInt32();
                for (int i = 0; i < no; i++)
                {
                    var o = new TransferObligation { Id = r.ReadInt32(), Kind = (BidItemKind)r.ReadInt32(), PlayerId = r.ReadInt32(), PayerClubId = r.ReadInt32(), PayeeClubId = r.ReadInt32(), Amount = r.ReadInt64(), N = r.ReadInt32(), Pct = r.ReadInt32(), MonthsLeft = r.ReadInt32(), Achievement = r.ReadInt32() };
                    o.Count = r.ReadInt32(); o.BaseFee = r.ReadInt64(); o.Start = new DateTime(r.ReadInt64()); o.NextDue = ReadNullableDate(r); o.Done = r.ReadBoolean();
                    world.Obligations.Add(o);
                }
                if (version >= 96)
                {
                    int ni = r.ReadInt32();
                    for (int i = 0; i < ni; i++)
                        world.Interests.Add(new SaleInterest { PlayerId = r.ReadInt32(), BuyerClubId = r.ReadInt32(), SellerClubId = r.ReadInt32(), Since = new DateTime(r.ReadInt64()), BidOn = new DateTime(r.ReadInt64()), Loan = r.ReadBoolean() });
                }
                if (version >= 132)
                {
                    int nat = r.ReadInt32();
                    for (int i = 0; i < nat; i++) world.AiTransfers.Add(new AiTransfer { Id = r.ReadInt32(), PlayerId = r.ReadInt32(), FromClubId = r.ReadInt32(), ToClubId = r.ReadInt32(), Fee = r.ReadInt64(), Date = new DateTime(r.ReadInt64()) });
                    int nam = r.ReadInt32();
                    for (int i = 0; i < nam; i++) world.AiMoves.Add(new AiMove { PlayerId = r.ReadInt32(), BuyerClubId = r.ReadInt32(), SellerClubId = r.ReadInt32(), Fee = r.ReadInt64(), Since = new DateTime(r.ReadInt64()), DueOn = new DateTime(r.ReadInt64()) });
                }
                if (version >= 99)
                {
                    int nlb = r.ReadInt32();
                    for (int i = 0; i < nlb; i++)
                    {
                        var b = new LoanBid { Id = r.ReadInt32(), PlayerId = r.ReadInt32(), BuyerClubId = r.ReadInt32(), SellerClubId = r.ReadInt32(), BuyerSeat = r.ReadInt32(), SellerSeat = r.ReadInt32(), Status = (BidStatus)r.ReadInt32(), Round = r.ReadInt32() };
                        b.Offer = Net.CommandCodec.ReadLoanTerms(r) ?? new LoanTerms(); b.Counter = Net.CommandCodec.ReadLoanTerms(r); b.Previous = Net.CommandCodec.ReadLoanTerms(r); b.Agreed = Net.CommandCodec.ReadLoanTerms(r);
                        b.Opened = new DateTime(r.ReadInt64()); b.ReplyOn = ReadNullableDate(r); b.ClosedOn = ReadNullableDate(r);
                        b.Class = r.ReadInt32(); b.OpenAsk = r.ReadInt64(); b.Ask = r.ReadInt64(); b.AskFloor = r.ReadInt64(); b.WageFloor = r.ReadInt32(); b.MaxRounds = r.ReadInt32(); b.Final = r.ReadBoolean(); b.Talked = r.ReadBoolean(); b.Ceiling = r.ReadInt64(); b.Response = r.ReadString();
                        if (version >= 106) { int ns = r.ReadInt32(); for (int k = 0; k < ns; k++) b.Steps.Add(new LoanStep { Date = new DateTime(r.ReadInt64()), ClubId = r.ReadInt32(), Final = r.ReadBoolean(), Terms = Net.CommandCodec.ReadLoanTerms(r) ?? new LoanTerms() }); }
                        world.LoanBids.Add(b);
                    }
                    int nln = r.ReadInt32();
                    for (int i = 0; i < nln; i++)
                    {
                        var l = new PlayerLoan { Id = r.ReadInt32(), PlayerId = r.ReadInt32(), FromClubId = r.ReadInt32(), ToClubId = r.ReadInt32(), BidId = r.ReadInt32() };
                        l.Terms = Net.CommandCodec.ReadLoanTerms(r) ?? new LoanTerms(); l.Status = (LoanStatus)r.ReadInt32();
                        l.AgreedOn = new DateTime(r.ReadInt64()); l.Starts = new DateTime(r.ReadInt64()); l.Ends = new DateTime(r.ReadInt64()); l.FromYouth = r.ReadBoolean();
                        l.Matches = r.ReadInt32(); l.Apps = r.ReadInt32(); l.Starts11 = r.ReadInt32(); l.Missed = r.ReadInt32(); l.MonthsPlayed = r.ReadInt32(); l.MonthsUnused = r.ReadInt32(); l.TotalApps = r.ReadInt32(); l.EndReason = r.ReadString();
                        world.Loans.Add(l);
                    }
                }
            }
            if (version >= 117) ReadHistory(r, version, world);
            if (version >= 119) world.DevStartMonth = r.ReadInt32();
            if (version >= 139) world.SeasonPreview = ReadPreview(r);
            if (version >= 144) { world.LeagueCup = ReadLeagueCup(r, version); world.CommunityShield = ReadShield(r, version); }
            if (version < 48) BackfillCompStats(world);   // eski kayıt: yarışma istatistiklerinin goller ve asistleri oynanmış maçların gol kayıtlarından (maç, puan, kart bilgisi yok)
            // v≤4: scout listesi yoktu → draft kapandıysa her insan kulübüne draft'ta sunulan liste yazılır (aynı bilgi modeli)
            if (version <= 4 && world.Draft != null && world.Draft.Resolved)
                for (int s = 0; s < World.HumanSeats; s++)
                {
                    var st = world.Draft.Seats[s]; var hc = world.GetHumanClub(s);
                    if (st != null && hc != null) foreach (var id in st.Offered) hc.ScoutedPlayerIds.Add(id);
                }

            var occupied = new bool[World.HumanSeats];
            for (int s = 0; s < seats; s++) occupied[s] = r.ReadBoolean();
            var session = new GameSession(world, occupied.Count(o => o)) { Online = online };
            for (int s = 0; s < World.HumanSeats; s++) session.SeatOccupied[s] = occupied[s];
            if (version >= 15)
            {
                for (int s = 0; s < seats; s++) { session.SetupDone[s] = r.ReadBoolean(); session.SetReadyFlag(s, r.ReadBoolean()); }
                if (version >= 43) for (int s = 0; s < seats; s++) { session.SetMatchReadyFlag(s, r.ReadBoolean()); string pk = r.ReadString(); int pc = r.ReadInt32(); session.SetMatchProgressRaw(s, pk.Length == 0 ? null : pk, pc); }
                if (version >= 153) session.SetKickoffStamp(r.ReadInt64());
                session.SetupComplete = r.ReadBoolean();
                session.SetupReport = r.ReadString(); if (session.SetupReport.Length == 0) session.SetupReport = null;
            }
            else { for (int s = 0; s < World.HumanSeats; s++) session.SetupDone[s] = occupied[s]; session.SetupComplete = true; }   // eski kayıtlar: kurulum kapanmış, draft açılmıştı
            for (int s = 0; s < seats; s++)
            {
                int n = r.ReadInt32();
                for (int i = 0; i < n; i++)
                    {
                        var m = new InboxMessage { Date = new DateTime(r.ReadInt64()), Kind = (InboxKind)r.ReadInt32(), Title = r.ReadString(), Body = r.ReadString(), Read = r.ReadBoolean() };
                        if (version >= 23) { m.ActionKey = r.ReadString(); if (m.ActionKey.Length == 0) m.ActionKey = null; int a = r.ReadInt32(); m.Answer = a < 0 ? (bool?)null : a == 1; }
                        if (version >= 68) { m.MatchKey = r.ReadString(); if (m.MatchKey.Length == 0) m.MatchKey = null; }
                        if (version >= 98) m.PlayerId = r.ReadInt32();
                        m.OppositionReport = version >= 150 ? r.ReadBoolean() : m.Kind == InboxKind.Calendar && m.MatchKey != null;   // eski kayıt: maç günü mesajının raporu scoutsuz çiziliyordu — yerinde kalır
                        session.Inbox[s].Add(m);
                    }
            }
            if (version >= 102) for (int s = 0; s < seats; s++) { string tk = r.ReadString(); session.SeatTokens[s] = tk.Length == 0 ? null : tk; }   // eski kayıt: kimlik yok (koltuk menajer adından bulunur)
            if (version >= 103) for (int s = 0; s < seats; s++) { string mk = r.ReadString(); int mc = r.ReadInt32(); session.SetMatchClockRaw(s, mk.Length == 0 ? null : mk, mc); }
            localSeat = r.ReadInt32();
            if (r.ReadInt32() != 0x454E4421) throw new InvalidDataException("kayıt dosyası eksik/bozuk (son işareti yok)");
            for (int s = 0; s < seats; s++) session.Inbox[s].RemoveAll(GameSession.IsDraftMessage);
            // FA Cup için ayrı kadro listesi kalktı (kupa lig listesiyle oynanır): eski kayıtta bekleyen kupa kayıt sorusu yanıtlanmış sayılır — yoksa günü yanıtlanamayan soruyla kilitlerdi (biçim aynı)
            for (int s = 0; s < seats; s++) foreach (var m in session.Inbox[s]) if (m.ActionKey == GameSession.RegistrationKey(RegList.Cup) && m.Answer == null) { m.Answer = true; m.Read = true; }   // draft mesajları artık gelmiyor (karar): eski kayıtta kalanlar silinir — biçim aynı, her yüklemede (idempotent; ağ anlık görüntüsü de aynı listeyi verir)
            session.EnsurePreSeasonQuestion();   // eski kayıt: draft bitmiş ama soru hiç sorulmamışsa şimdi sorulur (anlık görüntüde zaten varsa tekrar sorulmaz)
            if (version < 25) ContractTerms.AssignContractEnds(session.World, session.World.Settings.SeasonStart.Year, session.World.Settings.Seed);   // eski kayıt: yapay zekâ oyuncularına sözleşme bitişi
            // Eski kayıt (v26 öncesi): mevki puanları yok → üretilir (öğrenilmiş mevkiler AltPositions'ta, accomplished sayılır)
            if (version < 26) Rating.PositionRatingGen.AssignMissing(session.World, Rating.PotentialGenerator.CsvSeed);
            else if (version < 28) Rating.PositionRatingGen.Regenerate(session.World, Rating.PotentialGenerator.CsvSeed);   // üretim kuralı değişti (kanat tutarlılığı, toplam sayı dağılımı): ek mevkiler yeniden üretilir (CSV ile aynı seed → aynı sonuç)
            else if (version < 66) Rating.PositionRatingGen.Regenerate(session.World, Rating.PotentialGenerator.CsvSeed);   // üretim kuralı değişti (harita bitişikliği: ek mevkiler krokide bitişik bölge, köprüler)
            if (version < 119) Rating.PositionRatingGen.ApplyEligibility(session.World);   // kural değişikliği süzgeci (üretilmiş ek mevkiler) yalnız eski kayıtta: nitelikler ay ay değişir (Sim.Development) — her yüklemede süzmek, niteliği düşen oyuncunun mevkisini yalnız yükleyen bilgisayarda silerdi (ağda durum ayrışır)
            if (version < 33 && session.World.Draft != null && session.World.Draft.Resolved) foreach (var c in session.World.SuperLigClubs) Sim.SquadNumbers.Assign(session.World, c);   // forma numaraları
            if (version < 62) foreach (var c in session.World.Clubs)
            {
                // Eski kayıt: dağılımın toplam satırları (kuruluş parası) silinir; draft günündeki bonservisler StartUp olur (sezon içi katılım notunda "from" geçer, o kalır)
                c.Ledger.RemoveAll(e => e.Note.EndsWith("season allocation") && (e.Kind == FinanceKind.Facilities || e.Kind == FinanceKind.Scouting || e.Kind == FinanceKind.Coaching || e.Kind == FinanceKind.YouthSetup));
                foreach (var e in c.Ledger) if (e.Kind == FinanceKind.TransferFees && e.Date.Date == session.World.Settings.SeasonStart.Date && !e.Note.Contains(" from ")) e.Kind = FinanceKind.StartUp;
            }
            if (version < 67)
            {
                // İki kasa: işletme akışları (kasayı oynatan gelir / gider satırları) genel bakiyeye, bonservis / satış / kredi anaparası transfer bütçesine. İnsan kulübünde transfer bütçesi
                // eskiden bütün akışları taşıyordu: yenisi = eskisi − işletme akışları (ayrılmış bonservisler düşük kalır); yapay zekâda iki kasa da defterden.
                foreach (var c in session.World.Clubs)
                {
                    static bool Pot(FinanceKind k) => k == FinanceKind.StartUp || k == FinanceKind.TransferFees || k == FinanceKind.PlayersSold || k == FinanceKind.LoanTaken || k == (FinanceKind)41;   // v67'nin transfer kasası türleri (v69'da tek kasa)
                    long op = c.Ledger.Where(e => e.Cash && !Pot(e.Kind)).Sum(e => e.Amount);
                    if (c.IsHuman) c.TransferBudget -= op; else c.TransferBudget = c.Ledger.Where(e => e.Cash && Pot(e.Kind)).Sum(e => e.Amount);
                    c.Balance = op;
                }
                // U21 gençlik sözleşmeleri: akademideki her gence model maaşı ve 3 sezonluk sözleşme (yeni oyunda akademi kurulurken yazılır)
                foreach (var c in session.World.Clubs) foreach (var p in session.World.YouthOf(c).ToList()) WorldGen.YouthAcademy.YouthContract(session.World, p);
            }
            if (version < 69)
            {
                // Tek kasa (FM): transfer bütçesi bonservise harcama sınırı oldu, kasa (Balance) bütün akışları taşır. Eski kayıtta draft bonservisleri (StartUp) ve draft kredisi (draft gününe kadarki
                // Loan Taken) kasayı oynatmaz olur (Cash = false); draft kapanmışsa kalan transfer bütçesi (kuruluş bütçesi − draft bonservisleri + draft kredisi) draft günüyle kasaya yatırılmış sayılır
                // (TransferBudgetIn); kasa = Cash satırlarının toplamı. Sınır eskisi gibi kalır (geri ödenen kredi eskiden düşmüştü, geri eklenir). Yapay zekâ: transfer kasasındaki para kasaya katılır.
                bool draftOpen = session.World.Draft != null && session.World.Draft.Active && !session.World.Draft.Resolved;
                foreach (var c in session.World.Clubs)
                {
                    if (!c.IsHuman) { c.Balance += c.TransferBudget; c.TransferBudget = 0; continue; }
                    var when = c.Ledger.Where(e => e.Kind == FinanceKind.StartUp).Select(e => e.Date).DefaultIfEmpty(session.World.Settings.SeasonStart.Date).Max();
                    foreach (var e in c.Ledger) if ((e.Kind == FinanceKind.StartUp && e.Amount < 0) || (e.Kind == FinanceKind.LoanTaken && e.Date <= when)) e.Cash = false;
                    if (!draftOpen && c.Budget != null && c.Budget.Allocated && !c.Ledger.Any(e => e.Kind == FinanceKind.StartFunds))
                    {
                        long dep = c.Budget.Transfer + c.Ledger.Where(e => !e.Cash && (e.Kind == FinanceKind.StartUp || e.Kind == FinanceKind.LoanTaken)).Sum(e => e.Amount);
                        if (dep != 0) c.Ledger.Insert(c.Ledger.FindLastIndex(e => e.Date <= when) + 1, new FinanceEntry { Date = when, Kind = FinanceKind.StartFunds, Amount = dep, Note = "season start" });
                    }
                    c.TransferBudget -= c.Ledger.Where(e => e.Kind == (FinanceKind)41).Sum(e => e.Amount);
                    c.Balance = c.Ledger.Where(e => e.Cash).Sum(e => e.Amount);
                }
            }
            if (version < 71 && session.World.Draft != null && !session.World.Draft.Active)
            {
                // Draft kapanışında sınır (transfer bütçesi) draft'ta harcanabilir paradır: kalan − draft'ta imzalananların ilk yıl maaşları (eski kayıtta maaşlar sınıra geri dönmüştü; kasa değişmez)
                for (int s = 0; s < World.HumanSeats; s++)
                {
                    var c = session.World.GetHumanClub(s); if (c == null) continue;
                    c.TransferBudget = Math.Max(0, c.TransferBudget - session.DraftSigned(s).wages);
                }
            }
            if (version < 72 && session.World.Draft != null && !session.World.Draft.Active)
            {
                // Kadro kaydı eski kayıtta yoktu: son günü geçmiş (ya da bugün olan) listeler kendiliğinden doldurulur — en iyiler, 25 (oyun kilitlenmesin); gelecek son günler menajere sorulur
                for (int s2 = 0; s2 < World.HumanSeats; s2++)
                {
                    var c = session.World.GetHumanClub(s2); if (c == null) continue;
                    foreach (var l in Registration.All)
                    {
                        var d = Registration.Deadline(session.World, c, l);
                        if (d != null && session.World.Calendar.Today.Date >= d.Value.Date && !Registration.Valid(c, l)) Registration.AutoFill(session.World, c, l);
                    }
                }
            }
            if (version == 73 && session.World.Draft != null && !session.World.Draft.Active)
            {
                // TEK KASAYA DÖNÜŞ (iki kasalı v73 kayıttan): kasa = genel bakiye + transfer bütçesi + anlaşılmış ama tamamlanmamış bonservisler (tek kasada para katılım gününe kadar kasadadır); sezon içi
                // bonservis, satış ve kredi anaparası satırları yine kasa hareketidir (Cash = true; draft'takiler — StartUp ve draft kredisi — değil); açılış bakiyesi satırı (StartFunds) defter toplamı kasaya eşit olacak şekilde düzeltilir
                foreach (var c in session.World.Clubs)
                {
                    if (!c.IsHuman) continue;
                    long pending = session.World.Deals.Where(d => !d.Sale && d.BuyerClubId == c.Id && d.Status == DealStatus.Agreed).Sum(d => d.Fee);
                    long newBal = c.Balance + c.TransferBudget + pending;
                    var dep = c.Ledger.LastOrDefault(e => e.Kind == FinanceKind.StartFunds);
                    var when = dep?.Date ?? session.World.Settings.SeasonStart.Date;
                    foreach (var e in c.Ledger) if ((e.Kind == FinanceKind.TransferFees || e.Kind == FinanceKind.PlayersSold || e.Kind == (FinanceKind)41 || (e.Kind == FinanceKind.LoanTaken && e.Date > when))) e.Cash = true;
                    if (dep == null) { dep = new FinanceEntry { Date = when, Kind = FinanceKind.StartFunds }; c.Ledger.Insert(0, dep); }
                    dep.Note = "transfer money left after the draft and first-year wages set aside"; long others = c.Ledger.Where(e => e.Cash && e != dep).Sum(e => e.Amount); dep.Amount = newBal - others;
                    c.Balance = c.Ledger.Where(e => e.Cash).Sum(e => e.Amount);
                }
            }
            if (version < 77)
            {
                // AYLIK KALEMLER AY SONUNDA: eskiden ayın 1'inde o ayın kalemleri yazılıyordu (oyunun ilk ayı Temmuz hiç yazılmıyordu); şimdi biten ayın son gününe biten ayın kalemleri yazılır.
                // Ayın 1'ine yazılmış aylık satırlar (maaş, sponsorluk, ürün, işletme payları — notu o ayın adı) bir gün geri alınır ve önceki ayın adını taşır: 1 Ağustos'takiler Temmuz olur,
                // tutarlar ve kasa değişmez; bulunulan ayın kalemleri ay sonunda yeniden yazılır (çift sayılmaz, eksik ay kalmaz).
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                var kinds = new[] { FinanceKind.Wages, FinanceKind.Sponsorship, FinanceKind.Merchandising, FinanceKind.Coaching, FinanceKind.Scouting, FinanceKind.Facilities, FinanceKind.YouthSetup };
                foreach (var c in session.World.Clubs)
                    foreach (var e in c.Ledger)
                    {
                        if (e.Date.Day != 1 || Array.IndexOf(kinds, e.Kind) < 0) continue;
                        string m = e.Date.ToString("MMMM", inv); if (e.Note == null || !e.Note.StartsWith(m)) continue;
                        var prev = e.Date.AddDays(-1);
                        e.Date = prev; e.Note = prev.ToString("MMMM", inv) + e.Note.Substring(m.Length);
                    }
            }
            if (version < 76 && session.World.Draft != null && !session.World.Draft.Active)
            {
                // SABİT AÇILIŞ BAKİYESİ (FM): v74–75'te kalan transfer bütçesi kasaya yatırılmıştı; artık Start-up Funds = GameConfig.StartCash, kasa Cash satırlarından yeniden toplanır (transfer bütçesi — sınır — değişmez)
                foreach (var c in session.World.Clubs)
                {
                    if (!c.IsHuman) continue;
                    var dep = c.Ledger.LastOrDefault(e => e.Kind == FinanceKind.StartFunds); if (dep == null) continue;
                    dep.Amount = GameConfig.Current.StartCash; dep.Note = "start-up funds from the board";
                    c.Balance = c.Ledger.Where(e => e.Cash).Sum(e => e.Amount);
                }
            }
            if (version < 75)
            {
                // VADELİ KREDİ: eski tek anapara yüklemede varsayılan vadeyle tek krediye çevrildi (yukarıda); alınış tarihi sezon başı; eski Loan Repaid (41) satırları FM gibi gider olur (Loan Repayments and Interest, 22)
                foreach (var c in session.World.Clubs)
                {
                    foreach (var l in c.Loans) if (l.Taken == DateTime.MinValue) l.Taken = session.World.Settings.SeasonStart.Date;
                    foreach (var e in c.Ledger) if ((int)e.Kind == 41) e.Kind = FinanceKind.LoanRepayment;
                }
            }
            if (version < 50) Data.StadiumData.Assign(session.World);
            if (version < 53) Data.ClubColors.Assign(session.World);   // yapay zekâ kulüpleri hep varsayılan mavi-beyazdı
            if (version < 51)   // eski kayıt: hazırlık maçları genel sayaçlara da yazılmıştı → hazırlık kaydı düşülür (son puanlar listesinde hangisinin hazırlık olduğu bilinmez, o kalır)
                foreach (var p in session.World.Players)
                {
                    var fr = p.StatsIn((int)CompetitionKind.Friendly); if (fr == null) continue;
                    p.Apps = Math.Max(0, p.Apps - fr.Apps); p.SubApps = Math.Max(0, p.SubApps - fr.SubApps); p.Goals = Math.Max(0, p.Goals - fr.Goals); p.Assists = Math.Max(0, p.Assists - fr.Assists);
                }   // eski kayıt: yapay zekâ kulüplerinin hepsi 50.000'di → gerçek stad (ad + kapasite) ya da kadro değerinden üretilen
            foreach (var c in session.World.Clubs) if (c.IsHuman) Registration.Prune(c);   // kadroda olmayan id listede kalmasın (emniyet)
            session.SeedStartInjuries();   // eski kayıt (v29 öncesi): draft bitmişse sezon başı sakatlıkları bir kez verilir (bayrakla; yeni kayıtta zaten verilmiştir)
            if (session.World.Calendar.Today.DayOfWeek == DayOfWeek.Monday || session.World.Calendar.DayIndex == 0) session.AskTrainingWeeks();   // pazartesi / ilk gün: hafta dolu değilse mesaj (idempotent)
            Sim.StaffEffects.RefreshAll(session.World);   // personelden türeyen saklı değerler (scout seviyesi) yenilenir; eski kayıtta havuz boş → nötr
            foreach (var c in session.World.Clubs) Sim.ScoutJobs.EnsureDefaults(session.World, c);   // scout işlerinin oyun başı ataması (eski kayıtta: yüklemede bir kez)
            foreach (var (lc, ls, ab, pot) in _legacySearches) { ls.CaMin = Sim.ScoutJobs.LegacyLevelStars(session.World, lc, ab); ls.PaMin = Sim.ScoutJobs.LegacyLevelStars(session.World, lc, pot); }   // eski kayıt: seviye → alt yıldız sınırı
            _legacySearches.Clear();
            if (version < 148) Sim.Retirement.Plan(session.World);   // eski kayıt: 34 yaşında ve üstündekiler son sezonlarının yaşını çeker (açıklama sezon başında)
            if (version < 79)   // eski kayıt: personel bütçesi yoktu (maaşlar transfer bütçesinden düşmüştü) → tavan = seçilmiş personelin maaşı (personel adımı sürüyorsa varsayılan); toplam aynı oranda büyür, ilk transfer payı değişmez
                foreach (var c in session.World.Clubs.Where(c => c.IsHuman && c.Budget != null && c.Budget.Allocated))
                {
                    long staffB = Sim.StaffEffects.YearlyWages(session.World, c);
                    var dr = session.World.Draft; if (dr != null && dr.Active && dr.Stage == DraftStage.Staff && staffB == 0) staffB = GameConfig.Current.StaffBudgetDefault;
                    c.Budget.Staff = staffB; c.Budget.Total += staffB;
                }
            session.AskRegistrations();   // kadro kaydı: son günü gelmiş geçersiz liste varsa mesaj (idempotent)
            // Eski kayıt: moral hiç dağıtılmamışsa (herkes aynı) başlangıç dağılımı uygulanır — yarısı Very Good, yarısı Good (seed'e göre)
            if (session.World.Players.Count > 1 && session.World.Players.Select(p => p.Morale).Distinct().Count() == 1)
            {
                var mr = new Random(unchecked(session.World.Settings.Seed * 7 + 101));
                foreach (var p in session.World.Players) p.Morale = mr.Next(2) == 0 ? Morale.VeryGood : Morale.Good;
            }
            // Eski kayıt: kondisyon / maç formu hiç dağıtılmamışsa (herkes 100 / 50) başlangıç dağılımı uygulanır
            if (session.World.Players.Count > 1 && session.World.Players.All(p => p.Condition == 100 && p.Sharpness == 50))
            {
                var fr = new Random(unchecked(session.World.Settings.Seed * 11 + 202));
                foreach (var p in session.World.Players) { p.Condition = 72 + fr.Next(25); p.Sharpness = 45 + fr.Next(36); }
            }
            // Eski kayıt (v25 öncesi): kuruluş sezonunda yaz transfer penceresi olayları kayıtta duruyordu → kaldır (takvim olayları kayıtta saklanır; ilk pencere kış)
            if (version < 25 && session.World.Calendar.Season == 1)
            {
                int y = session.World.Settings.SeasonStart.Year;
                session.World.Calendar.Events.RemoveAll(e => (e.Type == CalendarEventType.TransferWindowOpen || e.Type == CalendarEventType.TransferWindowClose) && e.Date.Year == y);
            }
            // Coaching gider kalemi kalktı (teknik ekibin parası Staff Wages): eski kayıttaki Coaching satırları Staff Wages olur — Expenditure dökümü toplamla tutsun (biçim aynı; eski dönüşümlerden sonra)
            foreach (var c in session.World.Clubs) foreach (var e in c.Ledger) if (e.Kind == FinanceKind.Coaching) e.Kind = FinanceKind.StaffWages;
            if (version < 141) Sim.ScoutAge.StampExisting(session.World);   // eski kayıt: raporların tarihi yoktu → scout listesindeki ve hakkında bilgi olan oyuncular kaydın gününü alır (karar; ilk düşüş ScoutReportLife ay sonra)
            return session;
        }

        private static void CheckMagic(BinaryReader r)
        {
            var m = Encoding.ASCII.GetString(r.ReadBytes(4));
            if (m != Magic) throw new InvalidDataException("bu bir SuperLig kayıt dosyası değil");
        }

        private static List<int> ReadInts(BinaryReader r) { int n = r.ReadInt32(); var l = new List<int>(n); for (int i = 0; i < n; i++) l.Add(r.ReadInt32()); return l; }
        private static List<string> ReadStrs(BinaryReader r) { int n = r.ReadInt32(); var l = new List<string>(n); for (int i = 0; i < n; i++) l.Add(r.ReadString()); return l; }
        private static int? ReadNullableInt(BinaryReader r) => r.ReadBoolean() ? r.ReadInt32() : (int?)null;

        /// <summary>v137'den önceki kayıtların bilgi payları (%; full / good / fair — poor yok): o kayıtlar bu paylarla kurulmuştu, yüklenince aynı paylarla sürer.</summary>
        private static readonly double[] LegacyKnowShares = { 13, 40, 47 };

        private static WorldSettings ReadSettings(BinaryReader r, int version)
        {
            var s = new WorldSettings();
            s.Seed = r.ReadInt32(); s.HumanCount = r.ReadInt32(); s.TopThreshold = r.ReadDouble(); s.MidThreshold = r.ReadDouble();
            s.TopCount = r.ReadInt32(); s.MidCount = r.ReadInt32(); s.LowCount = r.ReadInt32(); s.MaxPerCountryInGroup = r.ReadInt32();
            s.MinSquadForDraw = r.ReadInt32(); s.TargetSquadSize = r.ReadInt32(); s.NoHumanClashRounds = r.ReadInt32();
            s.SeasonStart = new DateTime(r.ReadInt64()); s.FirstMatchDay = new DateTime(r.ReadInt64());
            s.CandidateLeagues = ReadStrs(r); s.HumanClubNames = ReadStrs(r).ToArray();
            if (version >= 39) { s.LeagueName = r.ReadString(); s.LeagueKey = r.ReadString(); s.LeagueCountry = r.ReadString(); s.GuaranteedClubs = ReadStrs(r); s.ReserveClubs = ReadStrs(r); }
            if (version >= 40) { s.ChampionshipSize = r.ReadInt32(); s.ChampionsLeagueClubs = ReadStrs(r); }
            if (version >= 121) s.SelectedLeagues = r.ReadBoolean() ? ReadStrs(r) : null;
            s.KnowShares = version >= 137 ? new[] { r.ReadDouble(), r.ReadDouble(), r.ReadDouble() } : (double[])LegacyKnowShares.Clone();   // eski kayıt: kurulduğu günün payları
            return s;
        }

        private static void ReadCalendar(BinaryReader r, GameCalendar c)
        {
            c.Today = new DateTime(r.ReadInt64()); c.Season = r.ReadInt32(); c.DayIndex = r.ReadInt32();
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++) c.Events.Add(new CalendarEvent { Date = new DateTime(r.ReadInt64()), Type = (CalendarEventType)r.ReadInt32(), Round = r.ReadInt32(), Text = r.ReadString() });
        }

        private static Club ReadClub(BinaryReader r, int version)
        {
            var c = new Club { Id = r.ReadInt32(), Name = r.ReadString(), Country = r.ReadString(), LeagueKey = r.ReadString(), LeagueName = r.ReadString() };
            c.IsHuman = r.ReadBoolean(); c.Seat = r.ReadInt32(); c.ManagerName = r.ReadString(); c.ShortName = r.ReadString(); c.PrimaryColor = r.ReadString(); c.SecondaryColor = r.ReadString(); c.StadiumName = r.ReadString();
            c.Budget = new ClubBudget { Total = r.ReadInt64(), Facilities = r.ReadInt64(), Scout = r.ReadInt64(), Coach = r.ReadInt64(), Youth = r.ReadInt64(), Allocated = r.ReadBoolean() };
            if (version >= 79) c.Budget.Staff = r.ReadInt64();
            c.InSuperLig = r.ReadBoolean(); int tier = r.ReadInt32(); c.Tier = tier < 0 ? (Tier?)null : (Tier)tier;
            if (version >= 21) c.BadgeId = r.ReadString();
            c.PlayerIds.AddRange(ReadInts(r)); foreach (var id in ReadInts(r)) c.KnownPlayerIds.Add(id); foreach (var id in ReadInts(r)) c.RefusedPlayerIds.Add(id);
            if (version >= 4) c.YouthPlayerIds.AddRange(ReadInts(r));
            if (version >= 5) foreach (var id in ReadInts(r)) c.ScoutedPlayerIds.Add(id);
            if (version >= 6)
            {
                int nr = r.ReadInt32(); for (int i = 0; i < nr; i++) { int k = r.ReadInt32(); c.ScoutReports[k] = r.ReadInt32(); }
                int na = r.ReadInt32(); for (int i = 0; i < na; i++) { var a = new ScoutAssignment { PlayerId = r.ReadInt32(), Start = new DateTime(r.ReadInt64()), Due = new DateTime(r.ReadInt64()), Full = r.ReadBoolean(), Fee = r.ReadInt64() }; if (version >= 7) a.Steps = r.ReadInt32(); if (version >= 138) a.ScoutId = r.ReadInt32(); c.ScoutAssignments.Add(a); }
                c.ScoutingSpent = r.ReadInt64();
                if (version >= 131) { int nsf = r.ReadInt32(); for (int i = 0; i < nsf; i++) { int k = r.ReadInt32(); c.ScoutFactors[k] = r.ReadDouble(); } }
                if (version >= 138) { int nsv = r.ReadInt32(); for (int i = 0; i < nsv; i++) { int k = r.ReadInt32(); c.ScoutViews[k] = new ScoutView { ScoutId = r.ReadInt32(), Ability = r.ReadInt32(), Potential = r.ReadInt32() }; } }
                if (version >= 140) { int nst = r.ReadInt32(); for (int i = 0; i < nst; i++) { int k = r.ReadInt32(); c.ScoutStamps[k] = new ScoutStamp { Date = new DateTime(r.ReadInt64()), Decay = new DateTime(r.ReadInt64()), Drops = r.ReadInt32() }; } }
                if (version >= 132) { c.AiBudget = r.ReadInt64(); c.AiBudgetSeason = r.ReadInt32(); c.AiBuysLeft = r.ReadInt32(); c.AiWindow = r.ReadInt32(); }
                if (version >= 134) c.PoolOnly = r.ReadBoolean();
                if (version >= 135) c.Reputation = r.ReadInt32();
                if (version >= 136) c.PoolBest11 = r.ReadDouble();
                if (version >= 147)
                {
                    c.OppositionScoutId = r.ReadInt32(); if (version < 150) r.ReadString();   // 147–149: en son analiz edilen maçın anahtarı (kalktı)
                    c.ScoutDefaultsDone = r.ReadBoolean(); c.ScoutSearchSeq = r.ReadInt32();
                    int nss = r.ReadInt32();
                    for (int i = 0; i < nss; i++)
                    {
                        var s = new ScoutSearch { Id = r.ReadInt32(), ScoutId = r.ReadInt32(), Start = new DateTime(r.ReadInt64()), Weeks = r.ReadInt32(), WeekFee = r.ReadInt64() };
                        int np = r.ReadInt32(); for (int k = 0; k < np; k++) s.Positions.Add((Position)r.ReadByte());
                        s.AgeMin = r.ReadInt32(); s.AgeMax = r.ReadInt32();
                        if (version >= 151) { s.CaMin = r.ReadByte(); s.CaMax = r.ReadByte(); s.PaMin = r.ReadByte(); s.PaMax = r.ReadByte(); }
                        else { int ab = r.ReadByte(), pot = r.ReadByte(); if (ab != 0 || pot != 0) _legacySearches.Add((c, s, ab, pot)); }   // 147–150: kadroya göre seviye — yükleme sonunda yıldıza çevrilir
                        s.MaxFee = r.ReadInt64();
                        s.Contract = (ScoutSearchContract)r.ReadByte(); s.Region = (ScoutSearchRegion)r.ReadByte(); s.RegionKey = r.ReadString();
                        s.WeeksDone = r.ReadInt32(); int nf = r.ReadInt32(); for (int k = 0; k < nf; k++) { int pid = r.ReadInt32(); s.Found.Add((pid, r.ReadByte())); }
                        c.ScoutSearches.Add(s);
                    }
                }
                if (version >= 149) { c.CoachJobsSet = r.ReadBoolean(); int ncj = r.ReadInt32(); for (int i = 0; i < ncj; i++) { int sid = r.ReadInt32(); c.CoachJobs[sid] = r.ReadByte(); } }
            }
            Lineup ReadLineup()
            {
                var lu = new Lineup(); int n = r.ReadInt32(); for (int i = 0; i < n; i++) lu.Slots[r.ReadInt32()] = Lineup.Migrate(r.ReadString());
                if (version >= 111) { int nv = r.ReadInt32(); for (int i = 0; i < nv; i++) { string vc = r.ReadString(); if (Lineup.IsPitchCode(vc) && !lu.Vacant.Contains(vc) && !lu.PlayerAt(vc).HasValue) lu.Vacant.Add(vc); } }   // v111: dizilişin boş yerleri
                return lu;
            }
            if (version >= 13)
            {
                c.ActiveTactic = r.ReadInt32(); if (version >= 37 && version < 84) r.ReadInt32();   // eski: çalışılan yuva (v84'te kalktı)
                c.LossRun = version >= 38 ? r.ReadInt32() : 0;
                foreach (var t in c.Tactics)
                {
                    t.Style = (TacticStyle)r.ReadInt32(); t.Mentality = (Mentality)r.ReadInt32();
                    if (version < 84)
                    {   // eski kayıt: yuva başına aşinalık okunup ATILIR (v84: aşinalık kulüpte — kurulmamış kalır; konsol yaması kurar)
                        r.ReadDouble();
                        if (version >= 46)
                        {
                            for (int k = 0; k < 5; k++) r.ReadDouble();
                            if (version >= 52) for (int k = 0; k < 15; k++) r.ReadDouble(); else r.ReadInt32();
                            if (r.ReadBoolean()) r.ReadString();
                        }
                    }
                    if (version >= 36) { int n = r.ReadInt32(); for (int k = 0; k < n; k++) { int v = r.ReadInt32(); int kk = version < 49 ? (k == 15 ? -1 : k > 15 ? k - 1 : k) : k; if (version < 56 && kk >= 0) kk = kk == 12 ? -1 : kk > 12 ? kk - 1 : kk; if (version < 57 && kk >= 0) { kk = kk == 11 || kk == 13 ? -1 : kk > 13 ? kk - 2 : kk > 11 ? kk - 1 : kk; if (kk == 9) v = -v; } if (version < 58 && kk >= 0) kk = kk == 10 ? -1 : kk > 10 ? kk - 1 : kk; if (version < 61 && kk >= 0) kk = kk == 12 ? -1 : kk > 12 ? kk - 1 : kk; if (kk >= 0 && kk < Sim.Tactic.InstructionCount) t.Instr[kk] = Sim.Tactic.Clamp((Sim.Instruction)kk, v); } }   // v<49: 16. kademe (ofsayt tuzağı) düşer; v<56: 13. (kaleci dağıtımı); v<57: 12. (orta türü) ve 14. (korner) düşer, 10. (Shooting → Patience) ters çevrilir; v<58: 11. (orta sıklığı) düşer; üç kademeliler ±1'e kırpılır
                    else if (version >= 35) for (int k = 0; k < 8; k++) t.Instr[k] = r.ReadInt32();
                    if (version >= 154)
                    {
                        int nr = r.ReadInt32();
                        if (nr < 0 || nr > Sim.Lineup.Pitch.Length) throw new InvalidDataException("Invalid role count");
                        for (int j = 0; j < nr; j++)
                        {
                            string code = r.ReadString();
                            int idx = Array.FindIndex(Sim.Lineup.Pitch, s => s.Code == code);
                            if (!t.Roles.Set(idx, r.ReadInt32())) throw new InvalidDataException("Invalid position or role");
                        }
                    }
                    if (r.ReadBoolean()) t.Lineup = ReadLineup();
                }
            }
            else if (r.ReadBoolean()) c.Tactics[0].Lineup = ReadLineup();
            if (version >= 154)
            {
                int nr = r.ReadInt32();
                if (nr < 0 || nr > 1000000) throw new InvalidDataException("Invalid practice count");
                for (int j = 0; j < nr; j++)
                {
                    long key = r.ReadInt64(); int level = r.ReadInt32();
                    if (level < 0 || level > 100) throw new InvalidDataException("Invalid practice level");
                    c.Familiarity.RolePractice.Add(key, level);
                }
            }
            c.Balance = r.ReadInt64(); c.TransferBudget = r.ReadInt64();
            if (version >= 75)
            {
                int nl = r.ReadInt32();
                for (int i = 0; i < nl; i++) c.Loans.Add(new ClubLoan { Id = r.ReadInt32(), Taken = new DateTime(r.ReadInt64()), Amount = r.ReadInt64(), TermMonths = r.ReadInt32(), Outstanding = r.ReadInt64() });
                c.NextLoanId = r.ReadInt32();
            }
            else if (version >= 12)
            {
                long loan = r.ReadInt64();   // eski tek anapara → varsayılan vadeyle tek kredi (Taken yükleme sonrası sezon başına çekilir)
                if (loan > 0) { c.Loans.Add(new ClubLoan { Id = 1, Taken = DateTime.MinValue, Amount = loan, TermMonths = Commands.GameSession.DefaultLoanTerm(), Outstanding = loan }); c.NextLoanId = 2; }
            }
            if (version >= 78) { c.StaffIds.AddRange(ReadInts(r)); c.ScoutLevel = r.ReadDouble(); }
            if (version >= 125) c.StaffBudget = r.ReadInt64();
            if (version >= 63) { c.SponsorMonthly = r.ReadInt64(); c.SponsorSeason = r.ReadInt32(); c.SeasonScore = r.ReadDouble(); }
            if (version >= 64) { c.SeasonTicketSeason = r.ReadInt32(); c.SeasonTicketDiscountPct = r.ReadInt32(); c.SeasonTicketsSold = r.ReadInt32(); c.SeasonTicketRevenue = r.ReadInt64(); }
            if (version >= 82) c.SuccessSeasons.AddRange(ReadInts(r));
            if (version >= 83) for (int i = 0; i < c.AiStyleFam.Length; i++) c.AiStyleFam[i] = r.ReadDouble();
            if (version >= 84)
                foreach (var fa in TacticFamiliarity.Areas)
                {
                    var fv = c.Familiarity.Values(fa); var ff = c.Familiarity.Floors(fa); int fn = r.ReadInt32();
                    for (int i = 0; i < fn; i++)
                    {
                        int idx = fa == FamArea.Formation ? TacticFamiliarity.FormationIndex(r.ReadString()) : i;   // diziliş adıyla (liste değişirse değer doğru dizilişe gider; listede olmayan atılır)
                        double v = r.ReadDouble(), fl = r.ReadDouble();
                        if (idx >= 0 && idx < fv.Length) { fv[idx] = v; ff[idx] = fl; }
                    }
                }
            if (version >= 85)
            {
                int nc = r.ReadInt32();
                for (int k = 0; k < nc; k++)
                {
                    string cn = r.ReadString(); int ns = r.ReadByte(); var sl = new string[ns]; for (int j = 0; j < ns; j++) sl[j] = r.ReadString();
                    double v = r.ReadDouble(), fl = r.ReadDouble();
                    c.Familiarity.AddCustom(cn, sl, v, fl);
                }
            }
            if (version >= 19)
            {
                int nt = r.ReadInt32();
                for (int i = 0; i < nt; i++) { int day = r.ReadInt32(); var am = (TrainingSession)r.ReadByte(); var pm = (TrainingSession)r.ReadByte(); c.Training.Set(day, am, pm); }
                if (version >= 84)
                {
                    int np = r.ReadInt32();
                    for (int i = 0; i < np; i++)
                    {
                        int day = r.ReadInt32(), half = r.ReadByte(), nw = r.ReadByte();
                        for (int k = 0; k < nw; k++) { var wk = new TacticalWork { Form = r.ReadSByte(), Style = r.ReadSByte(), Ment = r.ReadSByte() }; wk.Src = version >= 104 ? r.ReadSByte() : TacticalWork.SrcCustom; if (k < TrainingSchedule.WorksPerSession) c.Training.SetWork(day, half, k, wk); }
                    }
                }
            }
            else if (version >= 16) { for (int i = 0; i < 11; i++) r.ReadInt32(); }   // eski dilim planı (10 dilim + yoğunluk) atılır
            // (v55 alan seviyeleri stad bölümlerinden sonra okunur — aşağıda)
            if (version >= 25) foreach (var id in ReadInts(r)) c.ShortlistIds.Add(id);
            if (version >= 31)
            {
                int nl = r.ReadInt32();
                for (int i = 0; i < nl; i++)
                {
                    var e = new FinanceEntry { Date = new DateTime(r.ReadInt64()), Kind = (FinanceKind)r.ReadByte() };
                    sbyte comp = r.ReadSByte(); e.Competition = comp < 0 ? (CompetitionKind?)null : (CompetitionKind)comp;
                    e.Amount = r.ReadInt64(); e.Note = r.ReadString();
                    if (version >= 62) e.Cash = r.ReadBoolean();
                    c.Ledger.Add(e);
                }
            }
            if (version >= 41)
            {
                int ns = r.ReadInt32(); var st = new Stadium();
                for (int i = 0; i < ns; i++) st.Sections.Add(new StadiumSection { Code = r.ReadString(), Name = r.ReadString(), Capacity = r.ReadInt32(), Price = Stadium.RoundTo5(r.ReadInt32()), BasePrice = Stadium.RoundTo5(r.ReadInt32()), SeasonTickets = version >= 64 ? r.ReadInt32() : 0 });   // fiyatlar 5'in katı (eski kayıt 48 / 34 → 50 / 35)
                if (ns > 0) c.Stadium = st;
            }
            if (version >= 55) { var lv = new double[TeamTraining.Areas]; for (int i = 0; i < lv.Length; i++) lv[i] = r.ReadDouble(); c.TrainingLevels = lv; }   // eski kayıt: null → nötr (şablon dengesi)
            if (version >= 72) { int nl = r.ReadInt32(); for (int i = 0; i < nl; i++) { var ids = ReadInts(r); if (i < c.Registered.Length) foreach (var id in ids) c.Registered[i].Add(id); } }
            if (version >= 100) { c.HomeKit = (KitStyle)r.ReadByte(); c.AwayKit = (KitStyle)r.ReadByte(); }   // eski kayıt: varsayılan (iç saha düz ana renk, deplasman düz ikinci renk)
            if (version >= 101) foreach (var spl in c.SetPieceTakers) spl.AddRange(ReadInts(r));   // eski kayıt: listeler boş (motor seçer)
            if (version >= 130 && r.ReadBoolean())   // eski kayıt: tatil yok, seçenekler varsayılan
            {
                var h = c.MgrHoliday; h.On = r.ReadBoolean(); h.From = new DateTime(r.ReadInt64()); long ut = r.ReadInt64(); h.Until = ut > 0 ? new DateTime(ut) : (DateTime?)null;
                h.Offers = (HolidayOffers)r.ReadByte(); h.ListedOnly = r.ReadBoolean(); h.UseTactics = r.ReadBoolean(); h.UseSelection = r.ReadBoolean();
            }
            // v≤2: scout listesinin tamamı KnownPlayerIds'e yazılıyordu (tam bilgi). Yeni modelde bilgi dereceli ve herkese eşit; imzalananlar zaten kadroda → eski listeyi at.
            if (version <= 2) c.KnownPlayerIds.RemoveWhere(id => !c.PlayerIds.Contains(id));
            return c;
        }

        /// <summary>Sakatlık ağırlığı: v44 öncesi kayıtta 0/1/2 = hafif/orta/ağır (Minor yoktu) — bir kaydırılır.</summary>
        private static InjurySeverity ReadSeverity(BinaryReader r, int version) { int v = r.ReadInt32(); return (InjurySeverity)(version >= 44 ? v : v + 1); }

        private static Player ReadPlayer(BinaryReader r, int version)
        {
            var p = new Player { Id = r.ReadInt32(), Name = r.ReadString(), Age = r.ReadInt32(), Nation = r.ReadString(), Position = (Position)r.ReadInt32() };
            int na = r.ReadInt32(); for (int i = 0; i < na; i++) p.AltPositions.Add((Position)r.ReadInt32());
            p.PreferredFoot = (Foot)r.ReadInt32(); p.WeakFoot = r.ReadByte(); p.SkillMoves = r.ReadByte(); p.HeightCm = r.ReadInt16(); p.WeightKg = r.ReadInt16();
            p.PlayStyles.AddRange(ReadStrs(r));
            int ac = r.ReadByte(); for (int i = 0; i < ac; i++) { int v = r.ReadByte(); if (i < Attributes.Count) p.Attributes[(Attr)i] = v; }
            int hc = r.ReadByte(); for (int i = 0; i < hc; i++) { int v = r.ReadByte(); if (i < HiddenInfo.Count) p.Hidden[(HiddenAttr)i] = v; }
            p.ClubId = ReadNullableInt(r);
            p.SourceOvr = r.ReadInt32(); p.OvrAdjust = r.ReadInt32(); p.Potential = ReadNullableInt(r);
            p.Value = r.ReadInt64(); p.ValueFromData = r.ReadBoolean(); p.Wage = r.ReadInt64();
            p.PaLow = r.ReadDouble(); p.PaHigh = r.ReadDouble();
            p.Condition = r.ReadInt32(); p.Sharpness = r.ReadInt32(); p.Morale = (Morale)r.ReadInt32(); p.PlayingTimeHappiness = (Happiness)r.ReadInt32();
            if (version >= 38) { p.MoralePts = r.ReadInt32(); p.BenchRun = r.ReadInt32(); } else p.MoralePts = Sim.MoraleModel.PtsOf(p.Morale);
            p.Apps = r.ReadInt32(); p.SubApps = r.ReadInt32(); p.Goals = r.ReadInt32(); p.Assists = r.ReadInt32();
            int nr = r.ReadInt32(); for (int i = 0; i < nr; i++) p.RecentRatings.Add(r.ReadDouble());
            bool injured = r.ReadBoolean();
            if (injured && version >= 29) { p.Injury = new Injury { Name = r.ReadString(), Severity = ReadSeverity(r, version), Start = new DateTime(r.ReadInt64()), TotalDays = r.ReadInt32(), Salt = r.ReadInt32() }; if (version >= 80) p.Injury.Progress = r.ReadDouble(); if (version >= 112) p.Injury.InjectionUsed = r.ReadBoolean(); }   // v80: biriken iyileşme; eski kayıtta takvimden
            if (version >= 10) p.ContractUntil = r.ReadInt32();
            if (version >= 20 && r.ReadBoolean()) { p.LearningPosition = (Position)r.ReadInt32(); p.LearningProgress = r.ReadDouble(); }
            if (version >= 24 && r.ReadBoolean()) { p.FocusAttr = (Attr)r.ReadInt32(); p.FocusProgress = r.ReadDouble(); }
            if (version >= 26) { int npr = r.ReadInt32(); for (int i = 0; i < npr; i++) { var pos = (Position)r.ReadInt32(); int rt = r.ReadInt32(); p.PositionRatings[pos] = rt; } }
            if (version >= 86) { p.Number = r.ReadInt32(); int ng = r.ReadByte(); for (int g = 0; g < ng; g++) { int y = r.ReadInt32(), b = r.ReadInt32(); if (g < Sim.Suspension.Groups) { p.GroupYellows[g] = y; p.Bans[g] = b; } } }
            else if (version >= 33) { p.Number = r.ReadInt32(); p.GroupYellows[0] = r.ReadInt32(); p.Bans[0] = r.ReadInt32(); }   // eski tek sayaç: yurt içi grubuna
            if (version >= 65) { p.TransferListed = r.ReadBoolean(); p.AskingPrice = r.ReadInt64(); }
            if (version >= 70) p.LoanListed = r.ReadBoolean();
            if (version >= 126) p.Retiring = r.ReadBoolean();
            if (version >= 148) p.RetireAge = r.ReadByte();
            if (version >= 94) { p.OfferedOn = ReadNullableDate(r); p.OfferPrice = r.ReadInt64(); }
            if (version >= 48)
            {
                int ncs = r.ReadInt32();
                for (int i = 0; i < ncs; i++) { int key = r.ReadInt32(); p.CompStats[key] = new CompStats { Apps = r.ReadInt32(), SubApps = r.ReadInt32(), Goals = r.ReadInt32(), Assists = r.ReadInt32(), MotM = r.ReadInt32(), Yellows = r.ReadInt32(), Reds = r.ReadInt32(), CleanSheets = r.ReadInt32(), Shots = r.ReadInt32(), Minutes = r.ReadInt32(), Rated = r.ReadInt32(), RatingSum = r.ReadDouble() }; }
            }
            if (version >= 87) p.JoinedOn = ReadNullableDate(r);
            if (version >= 91) p.Clauses = Net.CommandCodec.ReadContractItems(r, version == 92);
            if (version >= 107) { p.ListTalkKind = r.ReadInt32(); p.ListTalkDay = r.ReadInt32(); p.ListUpsetDrop = r.ReadDouble(); p.ListUpsetDays = r.ReadDouble(); }
            if (version >= 108) { p.PlayTalkDay = r.ReadInt32(); p.PlayTalkFrom = r.ReadInt32(); p.PlayUpsetDrop = r.ReadDouble(); p.PlayUpsetStep = r.ReadDouble(); p.PromiseLeft = r.ReadInt32(); p.PromiseNeed = r.ReadInt32(); }
            if (version >= 109) { p.FormStar = r.ReadInt32(); p.FormRated = r.ReadInt32(); p.LastRatedOn = ReadNullableDate(r); }
            if (version >= 110) p.PlayTalkTries = r.ReadInt32();
            if (version >= 113) { p.RegTalkDay = r.ReadInt32(); p.RegPromiseCloses = r.ReadInt32(); p.RegUpsetDrop = r.ReadDouble(); p.RegUpsetDays = r.ReadDouble(); }
            if (version >= 114) p.BackFromInjury = r.ReadBoolean();
            if (version >= 118) p.ValueOvr = r.ReadInt32();
            if (version >= 119) { int nd = r.ReadInt32(); for (int i = 0; i < nd; i++) p.DevLog.Add(r.ReadInt32()); }
            if (version >= 122) { p.WingBackR = r.ReadByte(); p.WingBackL = r.ReadByte(); }
            if (version >= 129) { var log = r.ReadBytes(Sim.Fitness.SharpLogDays); Array.Copy(log, p.SharpLog, Math.Min(log.Length, p.SharpLog.Length)); }
            if (version >= 142) p.RestUntilDay = r.ReadInt32();
            if (version >= 143) p.FocusFrom = r.ReadInt32();
            if (version >= 159)
            {
                p.SquadWorkDay = r.ReadInt32(); p.SquadWorkDays = r.ReadUInt16(); p.SquadAttended = r.ReadUInt16();
            }
            return p;
        }

        private static DraftState ReadDraft(BinaryReader r, int version, int seats)
        {
            var d = new DraftState { Active = r.ReadBoolean(), Resolved = r.ReadBoolean(), Stage = (DraftStage)r.ReadInt32(), AuctionIndex = r.ReadInt32(), AuctionTurnSeat = r.ReadInt32(), AuctionRound = r.ReadInt32() };
            if (version >= 11) { d.ListRound = r.ReadInt32(); foreach (var id in ReadInts(r)) d.SoldPlayerIds.Add(id); }
            for (int s = 0; s < seats; s++)
            {
                if (!r.ReadBoolean()) continue;
                var st = new DraftSeatState { Seat = r.ReadInt32(), Phase = (DraftPhase)r.ReadInt32() };
                st.Offered.AddRange(ReadInts(r)); st.Wish.AddRange(ReadInts(r)); foreach (var id in ReadInts(r)) st.PrePicks.Add(id);
                int nb = r.ReadInt32(); st.BandCounts = new int[Math.Max(4, nb)]; for (int i = 0; i < nb; i++) st.BandCounts[i] = r.ReadInt32();
                st.ScoutPct = r.ReadDouble(); st.ReplacedInBandA = r.ReadInt32(); st.NegotiationDone = r.ReadBoolean();
                if (version >= 10) { foreach (var id in ReadInts(r)) st.Picks.Add(id); int ny = r.ReadInt32(); for (int i = 0; i < ny; i++) { int k = r.ReadInt32(); st.ContractYears[k] = r.ReadInt32(); } }
                if (version >= 11) foreach (var id in ReadInts(r)) st.Confirmed.Add(id);
                if (version >= 12) st.LoanDecided = r.ReadBoolean();
                if (version >= 78) { st.StaffList.AddRange(ReadInts(r)); foreach (var id in ReadInts(r)) st.StaffPicks.Add(id); st.StaffDone = r.ReadBoolean(); }
                int nn = r.ReadInt32();
                for (int i = 0; i < nn; i++) { var n = ReadNegotiation(r, version); st.Negotiations[n.PlayerId] = n; }
                d.Seats[s] = st;
            }
            int na = r.ReadInt32();
            for (int i = 0; i < na; i++)
            {
                var a = new AuctionItem { PlayerId = r.ReadInt32() };
                a.Bidders.AddRange(ReadInts(r)); foreach (var x in ReadInts(r)) a.Passed.Add(x);
                a.LeaderSeat = r.ReadInt32(); a.Bid = r.ReadInt64(); a.Closed = r.ReadBoolean();
                int nh = r.ReadInt32(); for (int k = 0; k < nh; k++) a.History.Add(new AuctionBid { Seat = r.ReadInt32(), Amount = r.ReadInt64(), Round = r.ReadInt32() });
                d.Auction.Add(a);
            }
            int nt = r.ReadInt32();
            for (int i = 0; i < nt; i++) d.Transfers.Add(new DraftTransfer { PlayerId = r.ReadInt32(), FromClubId = ReadNullableInt(r), Seat = r.ReadInt32(), Fee = r.ReadInt64(), Auction = r.ReadBoolean(), ReplacementId = ReadNullableInt(r), FromYouth = version >= 121 && r.ReadBoolean() });
            return d;
        }
    }
}
