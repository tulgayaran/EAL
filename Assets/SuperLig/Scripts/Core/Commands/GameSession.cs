using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;
using SuperLig.Core.WorldGen;

namespace SuperLig.Core.Commands
{
    /// <summary>
    /// Oyun oturumu: World + komut işleyici + günlük senkron bariyeri + gelen kutusu.
    /// Host'ta yaşar. Tek oyunculuda diğer 3 koltuk "otomatik hazır" sayılır.
    /// </summary>
    public sealed partial class GameSession
    {
        public World World { get; }
        public List<IDayProcessor> DayProcessors { get; } = new List<IDayProcessor>();

        private readonly bool[] _ready = new bool[World.HumanSeats];
        /// <summary>Koltuk dolu mu (tek oyunculuda yalnızca 0 dolu; boş koltuklar otomatik hazır).</summary>
        public bool[] SeatOccupied { get; } = new bool[World.HumanSeats];
        /// <summary>Çevrimiçi oyun (birden çok menajer, ileride ağ) mı, çevrimdışı tek kişilik mi. Kayıt başlığına yazılır.</summary>
        public bool Online { get; set; }
        /// <summary>Koltuk kurulumunu (kimlik + bütçe) bitirdi mi (SetupDoneCommand). Dolu koltukların hepsi bitince FinishSetup: karşılama, draft açılır.</summary>
        public bool[] SetupDone { get; } = new bool[World.HumanSeats];
        /// <summary>Kurulum kapandı, draft açıldı (oyun başladı). Kayda girer; ağda istemciler bunu görünce kabuğu açar.</summary>
        public bool SetupComplete { get; set; }
        /// <summary>Dünya kurulum raporu (yalnızca host'ta; kuruluş bitince gelen kutusuna bilgi mesajı). İstemcide boş.</summary>
        public string SetupReport { get; set; }
        /// <summary>Kurulum kapanınca (draft açılınca) — kabuk açılır.</summary>
        public event Action SetupCompleted;
        /// <summary>Hazırlık (Continue) bayrağı — ağ anlık görüntüsü için.</summary>
        public bool ReadyFlag(int seat) => _ready[seat];
        public void SetReadyFlag(int seat, bool v) => _ready[seat] = v;
        public bool MatchReadyFlag(int seat) => _matchReady[seat];
        public void SetMatchReadyFlag(int seat, bool v) => _matchReady[seat] = v;
        /// <summary>GO TO MATCH'ten sonra Tactics / Squad sayfalarından kadro ve taktik değişikliği reddedilir (gün ilerleyene kadar): canlı motor GO TO MATCH anındaki girdiyle oynar, gün sonu yeniden
        /// oynatması o anki dünyadan alır — arada yapılan değişiklik resmi sonucu canlı maçtan ayırıyordu (Cockfoster 1-1 canlı, 3-3 resmi). Maç ekranındaki komutlar (değişiklik, mevki, talimat, taktik) ayrı kayıtla sürer.</summary>
        public const string MatchLockedMessage = "The squad is already on its way to the match — line-up and tactics are locked until the match is over. Changes during the match are made on the match screen.";
        /// <summary>GO TO MATCH'ten sonra duran top listeleri de kilitlidir (karar): gün sonu tekrarı listeleri o anki dünyadan okur (MatchInputs) — maç başladıktan sonra doldurulan liste resmî sonucu
        /// canlı maçtan ayırıyordu (ekranda 2-0 biten maç tabloya 1-0 geçti). Kilit gün ilerleyince kalkar.</summary>
        public const string SetPiecesLockedMessage = "The squad is already on its way to the match — set-piece takers are locked until the day is over.";
        public (string key, int chain) MatchProgressRaw(int seat) => _matchProgress[seat];
        public void SetMatchProgressRaw(int seat, string key, int chain) => _matchProgress[seat] = (key, chain);
        /// <summary>Diskten yüklenen oyun: günün geçici bayrakları (Continue hazır, GO TO MATCH, maç ilerlemesi) sıfırdan başlar — kayıttaki bayrak yeni oturumda ilk CONTINUE'u "iptal"e çeviriyordu.
        /// Ağ anlık görüntüsü (NetClient) sıfırlamaz: bağlanan koltuk host'un o anki bayraklarını alır (durum özeti eşit olsun).</summary>
        public void ResetTurnFlags()
        {
            for (int s = 0; s < World.HumanSeats; s++) { _ready[s] = false; _matchReady[s] = false; _matchProgress[s] = (null, -1); _matchClock[s] = (null, -1); SeatAi[s] = false; _watching[s] = null; }
            // YARIM KALAN MAÇ GÜNÜ (karar): kayıt maç günü ortasında alınmışsa günün maçları yeni oturumda BAŞTAN oynanır (maç tuzu yenilenir — başka bir maçtır; herkes yeniden GO TO MATCH der). Önceki oturumun
            // maç komutları (değişiklik, mevki, stil / mentalite, talimat, bağırış, devir ve vekil kilidi) o oynanışa aittir: HEPSİ silinir. Silinmeyince eski komutlar yeni maçta kendi sahipliklerinde yeniden
            // uygulanıyordu — maç başından "pending" değişiklikler, girmeyi bekleyen oyuncular, kendiliğinden bağırışlar; bekleyen eski bağırış yüzünden SHOUTS maç boyu kapalı kalıyordu. Yeni oturumda bütün
            // koltuklar insandır (vekil kayda girmez). Liste yalnız oynanmamış maçların komutlarını tutar (gün sonu oynananlarınkini siler).
            World.MatchCommands.Clear();
            Unfreeze();   // başlama vuruşu da sıfırdan: herkes yeniden GO TO MATCH der
            for (int s = 0; s < World.HumanSeats; s++) if (SeatOccupied[s] && OnHoliday(s)) CaretakerMatchToday(s);   // menajer tatili kayda girer: tatildeki koltuğun bugünkü maçı yeniden yardımcıya
        }

        /// <summary>Gelen kutusu (koltuk başına). Ağda her istemci yalnızca kendi kutusunu alır.</summary>
        public List<InboxMessage>[] Inbox { get; } = Enumerable.Range(0, World.HumanSeats).Select(_ => new List<InboxMessage>()).ToArray();

        public event Action<World> DayAdvanced;
        /// <summary>Draft uyarısı (gelen kutusuna gitmez — draft boyunca mesaj yok): koltuk, başlık, düz metin. Arayüz o koltuğun ekranında pencereyle gösterir (UIShell; sıcak koltukta sırası gelince).
        /// Her kopyada aynı komutla tetiklenir (açık artırmada tek istekli kalıp parası yetmediği için düşen oyuncu).</summary>
        public event Action<int, string, string> DraftNotice;
        public event Action<int, bool> ReadyChanged;   // seat, ready

        public GameSession(World world, int occupiedSeats = 1)
        {
            World = world;
            TransferAi.PlayerName = id => World?.GetPlayer(id)?.Name;   // takas kalemlerinin metninde oyuncu adı (TransferAi.Describe)
            for (int s = 0; s < World.HumanSeats; s++) SeatOccupied[s] = s < occupiedSeats;
        }

        public bool IsReady(int seat) => _ready[seat] || !SeatOccupied[seat] || SeatAway(seat);   // vekildeki ya da tatildeki koltuk hep hazır: gün onu beklemez

        // ---------- VEKİL YÖNETİM (AI koltuğu; SeatAiCommand) ----------
        /// <summary>Koltuğu yapay zekâ idare ediyor mu (host verdi; menajer bağlanınca kapanır). Oturum düzeyinde: kayda girmez, ağ anlık görüntüsüyle (Welcome) gider, durum özetine girer.
        /// Etkileri: IsReady / SeatDone hep hazır · maç günü maçı kilitlenir (CaretakerMatchToday) · antrenman boş günlerde şablon · kadro kaydı son gününde kendiliğinden · satış teklifi gelmez ·
        /// haftalık antrenman ve taktik kurulum sorusu sorulmaz. Gelen kutusundaki bekleyen sorular (kombine, hazırlık maçları, eski teklifler) menajeri bekler, günü kilitlemez.</summary>
        public bool[] SeatAi { get; } = new bool[World.HumanSeats];
        /// <summary>KOLTUK KİMLİKLERİ (yalnız host; dizin = koltuk): o koltuğa en son oturan bilgisayarın kalıcı kimliği (NetClient.Token). Host'un kaydına girer (kayıt v102): yüklenen oyunda geri dönen
        /// menajer adını nasıl yazarsa yazsın, hangi sırayla katılırsa katılsın kendi koltuğuna oturur (NetHost.HandleHello). İstemciye giden anlık görüntüde boştur; durum özetine girmez.</summary>
        public string[] SeatTokens { get; } = new string[World.HumanSeats];
        /// <summary>Kulübü menajer değil yardımcı mı yönetiyor (insan kulübü; koltuğu vekilde ya da menajeri tatilde — SeatAway).</summary>
        public bool AiSeatClub(Club c) => c != null && c.IsHuman && c.Seat >= 0 && c.Seat < World.HumanSeats && SeatAway(c.Seat);
        /// <summary>Menajer tatilde mi (Club.MgrHoliday; HolidayCommand) — kayda girer.</summary>
        public bool OnHoliday(int seat) { if (seat < 0 || seat >= World.HumanSeats) return false; var c = World.GetHumanClub(seat); return c != null && c.MgrHoliday.On; }
        /// <summary>Koltuğu menajer değil yardımcı mı yönetiyor: vekilde (SeatAi — çevrimiçi, menajer bağlı değil) ya da menajer tatilde (OnHoliday). Etkileri vekilinkiyle aynıdır (IsReady / SeatDone hep hazır,
        /// bugünkü maç yardımcıya kilitlenir, antrenman boş günlerde şablonla, kadro kaydı son gününde kendiliğinden, haftalık antrenman / taktik sorusu ve oyuncu konuşmaları menajer dönünce, gelen kutusundaki
        /// sorular günü kilitlemez, kiralık teklifi ve öbür menajerlerin teklifi gelmez). Tatilin farkı: yapay zekâ kulüplerinin transfer teklifleri gelir ve seçeneğe göre yanıtlanır (HolidayBidAnswer),
        /// yardımcının anlaştığı satış onaylanır; maçta taktik ve kadro seçeneğe göre kurulur (CaretakerMatchToday → MatchInputs).</summary>
        public bool SeatAway(int seat) => seat >= 0 && seat < World.HumanSeats && (SeatAi[seat] || OnHoliday(seat));
        /// <summary>Koltuk vekile verildi / menajerine döndü (koltuk, açık mı) — her kopyada; arayüz üst şeridi yeniler, bekleyen maç ekranını açar.</summary>
        public event Action<int, bool> SeatAiChanged;
        /// <summary>Vekil maç kilidinin işareti (MatchCommandRecord.A; Kind = MatchCmdTakeover, Chain = 0): "bu maçta kulübü baştan vekil yönetir, kadroyu da vekil kurar". Maça kendi giden menajerin
        /// kopmasıyla doğan devralma (A = 0) kadroya dokunmaz.</summary>
        public const int CaretakerMark = 1;
        /// <summary>Yardımcı kilidinin seçenek bitleri (MatchCommandRecord.B; menajer tatilinde — vekilde 0): kadro seçimi kullanılmaz (taktiğin dizilişinde en iyi kadro) · taktik kullanılmaz (yardımcı kendi taktiğini kurar).</summary>
        public const int CaretakerNoSelection = 1, CaretakerNoTactics = 2;
        /// <summary>Bu maçın yardımcı kilidi (kayıt) ya da null.</summary>
        private MatchCommandRecord CaretakerRecord(Match m, Club c) => m == null || c == null ? null : World.MatchCommands.FirstOrDefault(k => k.MatchKey == m.Key && k.ClubId == c.Id && k.Kind == MatchCmdTakeover && k.Chain == 0 && k.A == CaretakerMark);
        /// <summary>Bu maçta kulüp baştan vekilde mi (kilit kaydı var): MatchInputs kadroyu vekil kuralıyla kurar, takım motorda baştan yapay zekâdır; canlı ekran ve gün sonu tekrarı aynı kayda bakar.</summary>
        public bool CaretakerMatch(Match m, Club c) => m != null && c != null && World.MatchCommands.Any(k => k.MatchKey == m.Key && k.ClubId == c.Id && k.Kind == MatchCmdTakeover && k.Chain == 0 && k.A == CaretakerMark);

        /// <summary>Vekildeki koltuğun BUGÜNKÜ maçı kilitlenir (devir anında ve her gün başında): maç kaydına vekil kilidi, koltuk "maça gitti ve maçı bitti" sayılır (GO TO MATCH beklenmez, izleyenler onun ilerlemesini
        /// beklemez), maç seed'i kilitlenir. Koltuk maça kendisi gitmişse (GO TO MATCH demiş, sonra kopmuş) dokunulmaz — o maç onun kadrosuyla oynanır, kopma devralması (NetHost) sürdürür.
        /// Kilit gün boyunca kalır: gün içinde menajer dönse de canlı ekranların hesapladığı maç ile gün sonu tekrarı aynı girdiyle oynar.</summary>
        private void CaretakerMatchToday(int seat)
        {
            var club = World.GetHumanClub(seat); var m = club != null ? MatchToday(club.Id) : null;
            if (m == null || _matchReady[seat] || TakenOver(m.Key, club.Id)) return;
            var h = club.MgrHoliday; bool hol = h.On && !SeatAi[seat];   // tatil: kadro ve taktik seçeneklere göre (vekilde hep menajerin taktiği ve kadrosu)
            int opt = hol ? (h.UseSelection ? 0 : CaretakerNoSelection) | (h.UseTactics ? 0 : CaretakerNoTactics) : 0;
            World.MatchCommands.Add(new MatchCommandRecord { MatchKey = m.Key, Chain = 0, ClubId = club.Id, Kind = MatchCmdTakeover, A = CaretakerMark, B = opt });
            _matchReady[seat] = true; _matchProgress[seat] = (m.Key, int.MaxValue);
            if (m.Seed == 0) m.Seed = MatchSim.SeedFor(World, m);
            var opp = World.GetClub(m.HomeClubId == club.Id ? m.AwayClubId : m.HomeClubId);
            GameLog.Event(World.Calendar.Today, $"{(hol ? "tatil" : "vekil")} maçı ({club.Name} v {opp?.Name}, {m.Key}): kadro ve maç yönetimi yapay zekâda" + (hol ? $" — taktik {(h.UseTactics ? "menajerin" : "yardımcının")}, kadro {(h.UseTactics && h.UseSelection ? "menajerin" : "yardımcının")}" : ""));
            MatchReadyChanged?.Invoke(seat);
        }

        /// <summary>Host koltuğu vekile verir / geri alır (SeatAiCommand). Verince: bugünkü maç kilitlenir, gelen kutusuna not, herkes hazırsa gün ilerler. Geri alınca: bugün kimse maça gitmediyse bugünkü
        /// kilit kalkar (menajer maçını kendi oynar), gittiyse kilit kalır (maçı vekil bitirir, menajer izler; kadro / taktik gün sonuna kadar kilitli); haftası boşsa antrenman, taktiği yoksa taktik sorusu sorulur.</summary>
        private CommandResult SetSeatAi(int by, SeatAiCommand c)
        {
            if (!Online) return CommandResult.Fail("The AI can only stand in for a manager in an online game.");
            if (by != 0) return CommandResult.Fail("Only the host can hand a club to the AI.");
            int s = c.TargetSeat;
            if (s <= 0 || s >= World.HumanSeats || !SeatOccupied[s]) return CommandResult.Fail("No such manager.");
            var club = World.GetHumanClub(s); if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
            string who = string.IsNullOrEmpty(club.ManagerName) ? club.Name : club.ManagerName;
            if (c.On)
            {
                if (!SetupComplete || World.Draft == null || !World.Draft.Resolved) return CommandResult.Fail("The AI can only stand in once the draft is over.");
                if (SeatAi[s]) return CommandResult.Fail($"The AI is already in charge of {club.Name}.");
                SeatAi[s] = true;
                CaretakerMatchToday(s);
                Post(s, InboxKind.Board, "The assistant is running the club",
                    $"You were not connected, so the host put the assistant in charge of **{club.Name}** from **{World.Calendar.Today:d MMMM}**.\n\n" +
                    "It picks the match squad with your tactic and runs the matches, keeps training going on days you had not planned, and files a squad list on its last day. It buys and sells nobody, and the questions in your inbox are left for you.\n\n" +
                    "The club is yours again the moment you connect.");
                GameLog.Event(World.Calendar.Today, $"vekil yönetim AÇIK ({club.Name}, koltuk {s}): menajer {who} bağlı değil");
                ReadyChanged?.Invoke(s, true); SeatAiChanged?.Invoke(s, true);
                if (AllReady && Enumerable.Range(0, World.HumanSeats).Any(k => _ready[k])) AdvanceDay();   // herkes yalnız onu bekliyordu
                return CommandResult.Success($"The AI is now in charge of {club.Name} ({who}).");
            }
            if (!SeatAi[s]) return CommandResult.Fail($"{club.Name} is not run by the AI.");
            SeatAi[s] = false;
            GameLog.Event(World.Calendar.Today, $"vekil yönetim KAPALI ({club.Name}, koltuk {s}): menajer {who}");
            ManagerBack(s, club);
            ReadyChanged?.Invoke(s, _ready[s]); SeatAiChanged?.Invoke(s, false);
            return CommandResult.Success($"{who} is back in charge of {club.Name}.");
        }

        /// <summary>Menajer kulübüne döndü (vekil kapandı ya da tatil bitti; koltuk artık yardımcıda değilse — SeatAway): bugün kimse maça gitmediyse bugünkü yardımcı kilidi kalkar (menajer maçını kendi
        /// oynar), gittiyse kalır (maçı yardımcı bitirir; kadro / taktik gün sonuna kadar kilitli). Yardımcıdayken eskiyen sorular kapanır, sorulmayanlar (taktik kurulumu, boş antrenman haftası) şimdi sorulur.</summary>
        private void ManagerBack(int s, Club club)
        {
            if (SeatAway(s)) return;   // hâlâ yardımcıda (vekil kapandı ama tatil sürüyor ya da tersi)
            var m = MatchToday(club.Id);
            if (m != null && CaretakerMatch(m, club))
            {
                bool started = Enumerable.Range(0, World.HumanSeats).Any(k => k != s && SeatOccupied[k] && _matchReady[k] && !SeatAway(k));   // bir menajer maça gitti: canlı ekranlar bugünün maçlarını hesaplamaya başlamış olabilir
                if (!started)
                {
                    World.MatchCommands.RemoveAll(k => k.MatchKey == m.Key && k.ClubId == club.Id && k.Kind == MatchCmdTakeover && k.A == CaretakerMark);
                    _matchReady[s] = false; _matchProgress[s] = (null, -1);
                    Unfreeze();   // maça kendi gidecek: başlama vuruşu o da hazır olunca
                    MatchReadyChanged?.Invoke(s);
                }
                GameLog.Event(World.Calendar.Today, $"yardımcı maçı ({club.Name}, {m.Key}): menajer döndü — {(started ? "maç başlamış, yardımcı bitirir" : "kimse maça gitmemişti, kilit kalktı")}");
            }
            ResolveTactics(s); ResolveTrainingWeek(s); ResolveRegistration(s);   // devirden önce sorulup yardımcıdayken eskiyen sorular (geçmiş haftanın antrenmanı, yardımcının doldurduğu kadro kaydı) kapanır — yoksa dönen menajerin günü yanıtlanamayan soruyla kilitlenirdi
            AskTacticsSetup(); AskTrainingWeeks();   // yardımcıdayken sorulmayanlar: taktiği / bu haftası boşsa şimdi sorulur
        }

        // ---------- MENAJER TATİLİ (HolidayCommand; Club.MgrHoliday — tasarım §2.8 "Menajer tatili") ----------
        /// <summary>Tatile çıkış (On) ya da dönüş (Off). Çıkış: seçenekler kulübe yazılır (tatil sürerken yeniden verilirse yalnız dönüş günü ve seçenekler değişir), bugünkü maç yardımcıya kilitlenir
        /// (GO TO MATCH denmediyse), herkes yalnız bu koltuğu bekliyorsa gün ilerler. Dönüş: EndHoliday. Draft bitmeden tatil yok; dönüş günü bugünden sonra olmalı.</summary>
        private CommandResult SetHoliday(int seat, HolidayCommand c)
        {
            var club = World.GetHumanClub(seat); if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
            var h = club.MgrHoliday; var today = World.Calendar.Today.Date;
            if (!c.On)
            {
                if (!h.On) return CommandResult.Fail("You are not on holiday.");
                EndHoliday(seat, club, "menajer döndü");
                return CommandResult.Success("Back from holiday.");
            }
            if (!SetupComplete || World.Draft == null || (World.Draft.Active && !World.Draft.Resolved)) return CommandResult.Fail("You can go on holiday once the draft is over.");
            var until = c.UntilTicks > 0 ? new DateTime(c.UntilTicks).Date : (DateTime?)null;
            if (until.HasValue && until.Value <= today) return CommandResult.Fail("Pick a return date after today.");
            if (c.Offers != HolidayOffers.AcceptAll && c.Offers != HolidayOffers.AskingPrice && c.Offers != HolidayOffers.RejectAll) return CommandResult.Fail("invalid option");
            bool was = h.On;
            var mt = MatchToday(club.Id);
            if (!was && mt != null && _matchReady[seat] && !CaretakerMatch(mt, club)) return CommandResult.Fail("Finish today's match first.");   // GO TO MATCH dedi: maçı kendisi oynar (izleyenler onun ilerlemesini bekler)
            h.On = true; if (!was) h.From = today;
            h.Until = until; h.Offers = c.Offers; h.ListedOnly = c.ListedOnly; h.UseTactics = c.UseTactics; h.UseSelection = c.UseSelection;
            GameLog.Event(World.Calendar.Today, $"menajer tatili {(was ? "GÜNCELLENDİ" : "BAŞLADI")} ({club.Name}, koltuk {seat}): dönüş {(until.HasValue ? until.Value.ToString("dd.MM.yyyy") : "süresiz")}; teklifler {h.Offers}{(h.ListedOnly ? " (yalnız listedekiler)" : "")}; taktik {(h.UseTactics ? "menajerin" : "yardımcının")}, kadro {(h.UseTactics && h.UseSelection ? "menajerin" : "yardımcının")}");
            if (!was) CaretakerMatchToday(seat);   // bugünkü maç yardımcıya (GO TO MATCH denmediyse)
            ReadyChanged?.Invoke(seat, true);
            if (!was && AllReady && Enumerable.Range(0, World.HumanSeats).Any(k => _ready[k])) AdvanceDay();   // herkes yalnız onu bekliyordu
            return CommandResult.Success(until.HasValue ? $"On holiday until {until.Value.ToString("d MMMM", GameConfig.Culture)}." : "On holiday.");
        }

        /// <summary>Tatil biter (dönüş günü sabahı — HolidayReturns — ya da STOP): menajer kulübüne döner (ManagerBack). Seçenekler kulüpte kalır.</summary>
        private void EndHoliday(int seat, Club club, string why)
        {
            var h = club.MgrHoliday; if (!h.On) return;
            h.On = false;
            GameLog.Event(World.Calendar.Today, $"menajer tatili BİTTİ ({club.Name}, koltuk {seat}): {why}; {h.From:dd.MM.yyyy} → {World.Calendar.Today:dd.MM.yyyy}");
            ManagerBack(seat, club);
            ReadyChanged?.Invoke(seat, _ready[seat]);
        }

        /// <summary>Günün başında: dönüş günü gelen menajerler tatilden döner (sorulardan ve maç kilidinden önce — dönüş günü olağan bir gündür).</summary>
        private void HolidayReturns()
        {
            var today = World.Calendar.Today.Date;
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                var c = World.GetHumanClub(s); var h = c?.MgrHoliday;
                if (h == null || !h.On || !h.Until.HasValue || h.Until.Value.Date > today) continue;
                EndHoliday(s, c, "dönüş günü");
            }
        }

        /// <summary>Tatildeki menajerin yardımcısının transfer teklifine yanıtı (yapay zekâ alıcı; menajer tatilde değilse null): Reject all → ret · Only sell transfer listed players işaretliyse listede olmayana ret ·
        /// Accept all → kabul · Only accept offers matching asking price → teklifin satan kulüp için değeri (TransferAi.ValueOf) istenen fiyatı karşılıyorsa kabul (fiyat yazılmamışsa ölçü piyasa değeri), değilse ret.
        /// Yardımcı karşı teklif vermez. Döner: 1 kabul, 2 ret.</summary>
        private int? HolidayBidAnswer(TransferBid bid, Player p, Club seller)
        {
            if (seller == null || !seller.IsHuman || !seller.MgrHoliday.On || SeatAi[seller.Seat] || !bid.AiBuyer) return null;
            var h = seller.MgrHoliday;
            if (h.Offers == HolidayOffers.RejectAll || (h.ListedOnly && !p.TransferListed)) return 2;
            if (h.Offers == HolidayOffers.AcceptAll) return 1;
            long ask = p.TransferListed && p.AskingPrice > 0 ? p.AskingPrice : p.Value;
            return TransferAi.ValueOf(World, bid, p, bid.Offer) >= ask ? 1 : 2;
        }
        public bool AllReady => Enumerable.Range(0, World.HumanSeats).All(IsReady);
        // Maça hazırlık (GO TO MATCH): bugün maçı olan dolu koltuklar; gün ilerleyince sıfırlanır. Kayda girmez (yeniden yüklemede herkes yeniden basar).
        private readonly bool[] _matchReady = new bool[World.HumanSeats];
        public bool MatchReady(int seat) => _matchReady[seat];
        /// <summary>Bugün maçı olan ve henüz GO TO MATCH demeyen dolu koltuklar.</summary>
        public IEnumerable<int> MatchWaitingSeats()
        {
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s] || _matchReady[s]) continue;
                var c = World.GetHumanClub(s); if (c != null && MatchToday(c.Id) != null) yield return s;
            }
        }
        public bool AllMatchReady => !MatchWaitingSeats().Any();

        /// <summary>Koltuğun bulunduğu adımdaki işini bitirip bitirmediği — üst çubuktaki hazır noktaları bunu gösterir (yalnız CONTINUE bayrağı draft boyunca hep "bekliyor" gösteriyordu).
        /// Draft: liste evresinde liste gönderildi mi · kredi sorusu yanıtlandı mı · açık artırmada sıra onda değilse bitmiş sayılır · pazarlık / imza bitti mi. Maç günü: GO TO MATCH diyen yeşil —
        /// maçı bitirene (ilerlemesini "sonsuz" bildirene: maç sonu ya da EXIT) kadar; sonra yeniden CONTINUE bayrağı (maçtan sonra herkes CONTINUE der). Eskiden "herkes basınca gri" kuralı vardı:
        /// maçı olmayan koltuklar sayılmadığından tek maçlı günde basan hemen griye dönüyor, kimin beklendiği görünmüyordu. Diğer zamanlarda CONTINUE bayrağı. Boş koltuk hep bitmiş.</summary>
        public bool SeatDone(int seat)
        {
            if (seat < 0 || seat >= World.HumanSeats || !SeatOccupied[seat] || SeatAway(seat)) return true;   // vekildeki ya da tatildeki koltuk hep bitmiş
            var d = World.Draft;
            if (d != null && d.Active && !d.Resolved)
            {
                var st = d.Seats[seat];
                switch (d.Stage)
                {
                    case DraftStage.Staff: return st?.StaffDone ?? true;
                    case DraftStage.Lists: return st?.Submitted ?? true;
                    case DraftStage.AuctionPrep: return st?.LoanDecided ?? true;
                    case DraftStage.Auction: return d.AuctionTurnSeat != seat;
                    case DraftStage.Negotiation: return st?.NegotiationDone ?? true;
                }
            }
            if (_ready[seat]) return true;
            if (!_matchReady[seat]) return false;
            var mc = World.GetHumanClub(seat); var m = mc != null ? MatchToday(mc.Id) : null;
            return m != null && MatchProgress(seat, m.Key) != int.MaxValue;   // maça gitti, maçı henüz bitirmedi → yeşil; bitirdi (sonsuz ilerleme) → CONTINUE bekleniyor → gri
        }
        // Kilit adım (iki insanın maçı): koltuğun bildirdiği son sahiplik (maç anahtarıyla); gün geçince silinir, kayda girmez
        private readonly (string key, int chain)[] _matchProgress = new (string, int)[World.HumanSeats];
        /// <summary>Koltuğun bu maç için bildirdiği sahiplik; bildirmediyse −1.</summary>
        public int MatchProgress(int seat, string key) => seat >= 0 && seat < World.HumanSeats && _matchProgress[seat].key == key ? _matchProgress[seat].chain : -1;
        /// <summary>Koltuğun o maçta ekranında geldiği saniye (MatchProgressCommand.Clock; −1: bildirilmedi — yeni bağlanan). Yalnız gösterim: öteki bilgisayarların skor tabloları o maçı bu ana kadar gösterir.
        /// Oturumda tutulur; anlık görüntüyle gider (yeniden bağlanan kaldığı saniyeden sürer), durum özetine girmez.</summary>
        public int MatchClock(int seat, string key) => seat >= 0 && seat < World.HumanSeats && _matchClock[seat].key == key ? _matchClock[seat].clock : -1;
        /// <summary>Ağ anlık görüntüsü için (kayıt v103): yeniden bağlanan menajerin maç ekranı kaldığı saniyeden açılır (MatchPage — ResumeMine).</summary>
        public (string key, int clock) MatchClockRaw(int seat) => _matchClock[seat];
        public void SetMatchClockRaw(int seat, string key, int clock) => _matchClock[seat] = (key, clock);
        private readonly (string key, int clock)[] _matchClock = new (string, int)[World.HumanSeats];
        /// <summary>Koltuk o maçı şu an DURDURMUŞ mu (MatchProgressCommand.Paused): öteki ekranlar "Waiting for <menajer>…" yazar ve bekler — iki insanın maçında rakip, o maçı seyreden menajer.
        /// Maçını bitiren / çıkan / devredilen (ilerlemesi sonsuz) durdurmuş sayılmaz. Oturumda tutulur (kayda / anlık görüntüye / durum özetine girmez).</summary>
        public bool MatchPaused(int seat, string key) => seat >= 0 && seat < World.HumanSeats && _matchPaused[seat].key == key && _matchPaused[seat].paused && MatchProgress(seat, key) != int.MaxValue;
        private readonly (string key, bool paused)[] _matchPaused = new (string, bool)[World.HumanSeats];
        /// <summary>Koltuğun o maçta EKRANININ tam anı (sn) ve akış hızı (maç sn / gerçek sn; 0 duruyor, ileri sarma 60) — MatchProgressCommand.ScreenMs / Rate. O maçı seyreden ekran menajerin ekranını bununla izler
        /// (MatchPage — seyirci kipi). false: bildirilmedi (başka maç, yeni bağlanan). Yalnız gösterim.</summary>
        public bool MatchScreen(int seat, string key, out double clock, out double rate)
        {
            clock = 0; rate = 0;
            if (seat < 0 || seat >= World.HumanSeats || _matchScreen[seat].key != key) return false;
            clock = _matchScreen[seat].ms / 1000.0; rate = _matchScreen[seat].rate; return true;
        }
        private readonly (string key, int ms, float rate)[] _matchScreen = new (string, int, float)[World.HumanSeats];
        /// <summary>Koltuk o maçta İLERİ SARMAYA HAZIR mı (MatchProgressCommand.Want — HIGHLIGHTS: gösterilecek haylaytı kalmadı / ileri sarıyor). İki insanın maçında rakibin ekranı bununla birlikte ileri sarar
        /// (MatchPage — ekran eşitlemesi). Maçını bitiren / çıkan / devredilen koltuk hazır sayılmaz. Yalnız gösterim.</summary>
        public bool MatchWant(int seat, string key) => seat >= 0 && seat < World.HumanSeats && _matchWant[seat].key == key && _matchWant[seat].want && MatchProgress(seat, key) != int.MaxValue;
        private readonly (string key, bool want)[] _matchWant = new (string, bool)[World.HumanSeats];
        // MAÇ SEYRİ (LATEST SCORES › WATCH ▶ — MatchWatchCommand): koltuğun şu an seyrettiği maç (null: seyretmiyor). Yalnız gösterim: o maçın ekranının üstünde "Watchers: Memo, Erenov".
        // Oturumda tutulur (kayda / anlık görüntüye / durum özetine girmez); gün geçince silinir.
        private readonly string[] _watching = new string[World.HumanSeats];
        /// <summary>Koltuğun seyrettiği maçın anahtarı (seyretmiyorsa null).</summary>
        public string Watching(int seat) => seat >= 0 && seat < World.HumanSeats ? _watching[seat] : null;
        /// <summary>O maçı seyreden koltukların maskesi (bit = koltuk; 0: seyreden yok).</summary>
        public int WatcherMask(string matchKey)
        {
            int m = 0; if (string.IsNullOrEmpty(matchKey)) return 0;
            for (int s = 0; s < World.HumanSeats; s++) if (SeatOccupied[s] && _watching[s] == matchKey) m |= 1 << s;
            return m;
        }
        public event Action<int> MatchReadyChanged;   // seat
        /// <summary>Dolu koltuk sayısı (1–4).</summary>
        public int OccupiedCount => SeatOccupied.Count(o => o);
        /// <summary>Sıcak koltuk (aynı ekranda sırayla) için: "from"dan sonraki ilk hazır olmayan dolu koltuk; yoksa -1.</summary>
        public int NextUnreadySeat(int from)
        {
            for (int i = 1; i <= World.HumanSeats; i++)
            {
                int s = (from + i) % World.HumanSeats;
                if (SeatOccupied[s] && !_ready[s]) return s;
            }
            return -1;
        }

        /// <summary>Tek giriş noktası: komutu doğrula, uygula, gerekirse günü ilerlet. Günlük: komut satırı (LogCommand) + reddedilen komutun nedeni.</summary>
        public CommandResult Execute(Command cmd)
        {
            FinishDayEndIfPending();   // arka planda oynanan gün sonu maçları bitmeden hiçbir komut işlenmez (bekler): her kopyada komut sırası gün sonundan sonradır — determinizm, durum özeti
            if (cmd.Seat < 0 || cmd.Seat >= World.HumanSeats || !SeatOccupied[cmd.Seat])
                return CommandResult.Fail("geçersiz koltuk");
            if (cmd.LogCommand) GameLog.Event(World.Calendar.Today, $"komut (koltuk {cmd.Seat}): {cmd.Describe(World)}");
            StaffEffects.InvalidateAll(World);   // SAKLANAN HESAP KOMUTTAN ÖTEYE YAŞAMAZ (karar): koç işlerinin saklanan ölçüleri her komutun başında silinir — her kopya o anki durumdan hesaplar
            var result = ExecuteCore(cmd);
            ExchangeSweep();   // takas: bir bacağı düşen takas düşer, bütün bacakları hazır olan birlikte tamamlanır (GameSession.Exchange.cs)
            FreezeAtKickoff();   // BAŞLAMA VURUŞU: bu komutla maçı olan herkes maça gitmiş olduysa günün maç girdileri dondurulur (her kopyada aynı komutun sonunda)
            if (!result.Ok && cmd.LogCommand) GameLog.Event(World.Calendar.Today, $"   → REDDEDİLDİ: {result.Message}");
            return result;
        }

        private CommandResult ExecuteCore(Command cmd)
        {
            switch (cmd)
            {
                case AutoPlayCommand ap:
                    AutoPlay = ap.On;
                    return CommandResult.Success();

                case ContinueCommand _:
                    if (AutoPlay) { for (int s = 0; s < World.HumanSeats; s++) if (SeatOccupied[s]) { _ready[s] = true; ReadyChanged?.Invoke(s, true); } AdvanceDay(); return CommandResult.Success(); }   // deneme kipi: kilitlere bakılmaz, herkes hazır
                    if (!OnHoliday(cmd.Seat) && PendingResponse(cmd.Seat))   // tatilde sorular menajeri bekler, günü kilitlemez
                        return CommandResult.Fail(Inbox[cmd.Seat].Any(m => m.Pending && m.ActionKey == AskTactics) ? "Set up your tactics first — choose a formation for at least one tactic on the Tactics page."   // yanıt bekleyenlerin ilki
                            : Inbox[cmd.Seat].Any(m => m.Pending && m.ActionKey == AskSeasonTickets) ? "Season tickets are waiting to go on sale — confirm your ticket prices on the Finances › Tickets page and put them on sale."
                            : Inbox[cmd.Seat].Any(m => m.Pending && m.ActionKey != null && m.ActionKey.StartsWith(AskRegistration)) ? $"Squad registration needed — register {Registration.Min} to {Registration.Max} players on the Squad › Registration page first."
                            : Inbox[cmd.Seat].Any(m => m.Pending && m.ActionKey != AskTrainingWeek) ? "Must respond — answer the question in your inbox first."
                                                                                                                       : "Fill in this week's training schedule first — every day needs a morning and an afternoon session (Training page).");
                    { string lp = OnHoliday(cmd.Seat) ? null : LineupProblem(cmd.Seat); if (lp != null) return CommandResult.Fail(lp); }   // maç günü: sakat / cezalı oyuncuyla ya da eksik kadroyla maça çıkılmaz
                    { string tpp = TacticalPlanProblem(cmd.Seat); if (tpp != null) return CommandResult.Fail(tpp); }   // bugünün Tactical seansında ne çalışılacağı seçilmeden gün ilerlemez (seans boşa gitmesin)
                    _ready[cmd.Seat] = true; ReadyChanged?.Invoke(cmd.Seat, true);
                    if (AllReady) AdvanceDay();
                    return CommandResult.Success();

                case CancelContinueCommand _:
                    _ready[cmd.Seat] = false; ReadyChanged?.Invoke(cmd.Seat, false);
                    return CommandResult.Success();

                case MatchProgressCommand mp:
                {
                    var pc = World.GetHumanClub(cmd.Seat); if (pc == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    var pm = MatchesOn(World.Calendar.Today).FirstOrDefault(x => x.Key == mp.MatchKey);
                    if (pm == null || (pm.HomeClubId != pc.Id && pm.AwayClubId != pc.Id)) return CommandResult.Fail("Not your match.");
                    if (mp.Chain > _matchProgress[cmd.Seat].chain || _matchProgress[cmd.Seat].key != mp.MatchKey) _matchProgress[cmd.Seat] = (mp.MatchKey, mp.Chain);   // geriye gitmez
                    if (mp.Clock >= 0 && (_matchClock[cmd.Seat].key != mp.MatchKey || mp.Clock > _matchClock[cmd.Seat].clock)) _matchClock[cmd.Seat] = (mp.MatchKey, mp.Clock);   // ekranının saniyesi (yalnız gösterim; geriye gitmez)
                    _matchPaused[cmd.Seat] = (mp.MatchKey, mp.Paused);   // maçını durdurdu mu (her bildirim o anki durumu taşır; yalnız gösterim)
                    if (mp.ScreenMs >= 0) _matchScreen[cmd.Seat] = (mp.MatchKey, mp.ScreenMs, mp.Rate);   // ekranının tam anı ve hızı (seyirciler ve iki insanın maçında rakibin ekranı için; yalnız gösterim)
                    _matchWant[cmd.Seat] = (mp.MatchKey, mp.Want);   // ileri sarmaya hazır mı (iki insanın maçı: ekranlar birlikte sarar; yalnız gösterim)
                    return CommandResult.Success();
                }

                case MatchWatchCommand mw:
                    _watching[cmd.Seat] = string.IsNullOrEmpty(mw.MatchKey) ? null : mw.MatchKey;   // seyrediyor / çıktı (yalnız gösterim)
                    return CommandResult.Success();

                case MatchTakeoverCommand tk: return MatchTakeover(cmd.Seat, tk);
                case SeatAiCommand sa: return SetSeatAi(cmd.Seat, sa);
                case HolidayCommand hc: return SetHoliday(cmd.Seat, hc);

                case MatchReadyCommand _:
                {
                    var mc = World.GetHumanClub(cmd.Seat); if (mc == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    if (MatchToday(mc.Id) == null) return CommandResult.Fail("No match today.");
                    string lp = LineupProblem(cmd.Seat); if (lp != null) return CommandResult.Fail(lp);   // sakat / cezalı oyuncuyla ya da eksik kadroyla maça çıkılmaz
                    _matchReady[cmd.Seat] = true;
                    { var mr = MatchToday(mc.Id); if (mr.Seed == 0) mr.Seed = MatchSim.SeedFor(World, mr); }   // maç seed'i kilitlenir ve kayda girer: izlenen maç ile gün sonu tekrarı arada kayıt / yükleme olsa da aynı
                    FreezeAtKickoff();   // son menajer de maça gitti: girdiler ekranlar açılmadan önce donar
                    MatchReadyChanged?.Invoke(cmd.Seat);
                    return CommandResult.Success();
                }

                case MatchBonusCommand mb:
                {
                    var hc = World.GetHumanClub(cmd.Seat); if (hc == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    var m = MatchToday(hc.Id); if (m == null) return CommandResult.Fail("You have no match today.");
                    if (_matchReady[cmd.Seat]) return CommandResult.Fail("The match squad is already on its way — the bonus is locked.");
                    long step = Math.Max(1, GameConfig.Current.BonusStep);   // €10K adım, yarım adım yukarı (bonservis adımı €100K'ya bankacı yuvarlamasıyla €250K → €200K oluyordu)
                    long amount = (long)Math.Round(Math.Max(0, mb.Amount) / (double)step, MidpointRounding.AwayFromZero) * step; long cap = BonusCap(hc);
                    if (amount > cap) return CommandResult.Fail($"The board allows a win bonus of at most {Money.Format(cap)} for this match.");
                    if (m.HomeClubId == hc.Id) m.HomeBonus = amount; else m.AwayBonus = amount;
                    GameLog.Event(World.Calendar.Today, $"galibiyet primi ({hc.Name}): {Money.Format(amount)} ({m.Key})");
                    return CommandResult.Success(amount > 0 ? $"Win bonus of {Money.Format(amount)} promised to the squad for today's match." : "No win bonus for today's match.");
                }

                case TicketPriceCommand tp:
                {
                    var hc = World.GetHumanClub(cmd.Seat); if (hc == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    var sec = hc.Stadium?.Section(tp.Section ?? ""); if (sec == null) return CommandResult.Fail("No such stand.");
                    var cfg = GameConfig.Current;
                    if (tp.Price < cfg.TicketMin || tp.Price > cfg.TicketMax) return CommandResult.Fail($"Ticket prices run from €{cfg.TicketMin} to €{cfg.TicketMax}.");
                    if (tp.Price % 5 != 0) return CommandResult.Fail("Ticket prices move in steps of €5.");
                    // Karşılıklı tribünler simetrik: fiyat bölümün eşine de yazılır (kuzey ↔ güney, batı ↔ doğu — dört fiyat grubu)
                    sec.Price = tp.Price; var twin = hc.Stadium.Mirror(sec); if (twin != null) twin.Price = tp.Price;
                    string grp = Stadium.PairName(sec.Code);
                    GameLog.Event(World.Calendar.Today, $"bilet fiyatı ({hc.Name}): {grp} €{tp.Price}");
                    return CommandResult.Success($"{grp}: €{tp.Price} a ticket (from your next home match).");
                }

                case SeasonTicketCommand stc:
                    return SellSeasonTickets(cmd.Seat, stc.DiscountPct);

                case KitCommand kc:
                {
                    var kcl = World.GetHumanClub(cmd.Seat); if (kcl == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    if (!Enum.IsDefined(typeof(KitStyle), kc.Style)) return CommandResult.Fail("unknown kit");
                    if (kc.Away) kcl.AwayKit = kc.Style; else kcl.HomeKit = kc.Style;
                    GameLog.Event(World.Calendar.Today, $"forma ({kcl.Name}): {(kc.Away ? "deplasman" : "iç saha")} {kc.Style}");
                    return CommandResult.Success();
                }

                case SetPieceCommand spc:
                {
                    var scl = World.GetHumanClub(cmd.Seat); if (scl == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    if (_matchReady[cmd.Seat]) return CommandResult.Fail(SetPiecesLockedMessage);   // GO TO MATCH'ten gün sonuna kadar (kadro ve taktik gibi): gün sonu tekrarı canlı maçla aynı vurucuları görmeli
                    if (!Enum.IsDefined(typeof(SetPieceKind), spc.Kind)) return CommandResult.Fail("unknown set piece");
                    var spIds = (spc.PlayerIds ?? new int[0]).Distinct().ToList();
                    if (spIds.Count > GameConfig.Current.SetPieceListMax) return CommandResult.Fail($"At most {GameConfig.Current.SetPieceListMax} players per list.");
                    if (spIds.Any(id => !scl.PlayerIds.Contains(id))) return CommandResult.Fail("That player is not in your first-team squad.");
                    var spl = scl.SetPieceTakers[(int)spc.Kind]; spl.Clear(); spl.AddRange(spIds);
                    GameLog.Event(World.Calendar.Today, $"duran top ({scl.Name}): {spc.Kind} — {string.Join(", ", spIds.Select(id => World.GetPlayer(id)?.Name ?? id.ToString()))}");
                    return CommandResult.Success();
                }

                case RegistrationCommand rg: return RegistrationMove(cmd.Seat, rg);
                case TransferListCommand tl:
                    return TransferList(cmd.Seat, tl);
                case OfferToClubsCommand oc:
                    return OfferToClubs(cmd.Seat, oc);
                case TransferConfirmCommand tc:
                    return ConfirmTransfer(cmd.Seat, tc);

                case SetManagerNameCommand c:
                    var club = World.GetHumanClub(cmd.Seat);
                    if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    if (!string.IsNullOrWhiteSpace(c.ManagerName)) club.ManagerName = c.ManagerName.Trim();
                    if (!string.IsNullOrWhiteSpace(c.ClubName)) club.Name = c.ClubName.Trim();
                    return CommandResult.Success();

                case SetupClubCommand sc:
                {
                    var hc = World.GetHumanClub(cmd.Seat);
                    if (hc == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    string badge = (sc.BadgeId ?? "").Trim();
                    if (badge.Length > 0)
                    {
                        var taken = World.Clubs.FirstOrDefault(c => c.IsHuman && c.Id != hc.Id && c.BadgeId == badge);
                        if (taken != null) return CommandResult.Fail($"That badge is already taken by {taken.Name} ({taken.ManagerName}). Pick another one.");
                    }
                    hc.BadgeId = badge;
                    if (!string.IsNullOrWhiteSpace(sc.ManagerName)) hc.ManagerName = sc.ManagerName.Trim();
                    if (!string.IsNullOrWhiteSpace(sc.ClubName)) hc.Name = sc.ClubName.Trim();
                    hc.ShortName = string.IsNullOrWhiteSpace(sc.ShortName) ? MakeShortName(hc.Name) : sc.ShortName.Trim().ToUpperInvariant();
                    if (!string.IsNullOrWhiteSpace(sc.PrimaryColor)) hc.PrimaryColor = sc.PrimaryColor;
                    if (!string.IsNullOrWhiteSpace(sc.SecondaryColor)) hc.SecondaryColor = sc.SecondaryColor;
                    hc.StadiumName = string.IsNullOrWhiteSpace(sc.StadiumName) ? hc.Name + " Arena" : sc.StadiumName.Trim();
                    return CommandResult.Success();
                }

                case SetupDoneCommand _:
                {
                    if (SetupComplete) return CommandResult.Fail("setup is already complete");
                    var hc = World.GetHumanClub(cmd.Seat);
                    if (hc == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    if (!hc.Budget.Allocated) return CommandResult.Fail("set the budget first");
                    SetupDone[cmd.Seat] = true;
                    GameLog.Event(World.Calendar.Today, $"kurulum tamam ({hc.Name})");
                    if (Enumerable.Range(0, World.HumanSeats).All(s => !SeatOccupied[s] || SetupDone[s])) FinishSetup();
                    return CommandResult.Success();
                }

                case SetBudgetCommand bc:
                {
                    var hc = World.GetHumanClub(cmd.Seat);
                    if (hc == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    if (SetupComplete) return MoveStaffBudget(cmd.Seat, hc, bc.Staff);   // kurulumdan sonra: kaydırıcı (personel bütçesi ↔ transfer bütçesi)
                    // Kurulum: iki bütçe — transfer ve personel (yıllık maaş tavanı); toplam sabit, aralarında tek kaydırıcı. Tesis sorulmaz (her kulüpte aynı sabit değer).
                    var b = new ClubBudget { Total = hc.Budget.Total, Facilities = BudgetRules.Facilities, Scout = 0, Coach = 0, Youth = 0, Staff = BudgetRules.RoundStep(bc.Staff), Allocated = true };
                    if (!BudgetRules.Validate(b, out var err)) return CommandResult.Fail(err);
                    hc.Budget = b;
                    hc.TransferBudget = b.Transfer;    // transfer bütçesi: bonservise harcama sınırı (draft'ta harcanır; kalanı kapanışta sınır olarak kalır)
                    hc.StaffBudget = b.Staff;          // personel bütçesi: teknik ekip ve scoutların yıllık maaş tavanı (oyun boyunca durur)
                    hc.Balance = 0;                    // kasa (genel bakiye) draft'ta boştur: draft kapanışında yönetimin açılış parası yatırılır
                    GameLog.Event(World.Calendar.Today, $"bütçe ({hc.Name}): personel {Money.Format(b.Staff)}/yıl → transfer {Money.Format(b.Transfer)}");
                    return CommandResult.Success();
                }

                case DraftToggleCommand dt:
                    return DraftToggle(cmd.Seat, dt.PlayerId);

                case DraftImportCommand di:
                    return DraftImport(cmd.Seat, di);

                case LineupCommand lc:
                    if (_matchReady[cmd.Seat]) return CommandResult.Fail(MatchLockedMessage);   // GO TO MATCH'ten sonra kadro / taktik yalnız maç ekranından (gün sonu yeniden oynatması canlı maçla aynı girdiyi kullanmalı)
                    { var lr = LineupMove(cmd.Seat, lc); if (lr.Ok) ResolveTactics(cmd.Seat); return lr; }   // ilk taktik kurulunca "Set your tactics" kapanır

                case TacticCommand tc:
                    if (_matchReady[cmd.Seat]) return CommandResult.Fail(MatchLockedMessage);
                    return TacticMove(cmd.Seat, tc);

                case DraftPicksSubmitCommand _:
                    return DraftPicksSubmit(cmd.Seat);

                case DraftSubmitCommand _:
                    return DraftSubmit(cmd.Seat);

                case AuctionBidCommand ab:
                    return AuctionBid(cmd.Seat, ab);

                case NegotiateOfferCommand no:
                    return NegotiateOffer(cmd.Seat, no);

                case NegotiateDropCommand nd:
                    return NegotiateDrop(cmd.Seat, nd.PlayerId);

                case NegotiationDoneCommand _:
                    return NegotiationDone(cmd.Seat);

                case LoanDecideCommand ld:
                    return LoanDecide(cmd.Seat, ld.Amount, ld.Term);
                case StaffCommand sc:
                    return StaffMove(cmd.Seat, sc.Op, sc.StaffId);

                case CoachJobCommand cj:
                    return CoachJobMove(cmd.Seat, cj);

                case LoanCommand lc:
                    return LoanMove(cmd.Seat, lc.Op, lc.Amount, lc.Term, lc.LoanId);

                case InboxReplyCommand rp:
                    return Reply(cmd.Seat, rp.MessageIndex, rp.Yes);

                case InboxReadCommand rd:
                    return MarkRead(cmd.Seat, rd);

                case ContractOfferCommand to:
                    { var r = ContractOffer(cmd.Seat, to); CloseContractQuestions(); if (r.Ok) OfferShortlist(cmd.Seat, to.PlayerId); return r; }   // görüşme bitti (anlaşma / kopma): sözleşme sorusu kapanır

                case TransferWithdrawCommand tw:
                    { var r = TransferWithdraw(cmd.Seat, tw.PlayerId); CloseContractQuestions(); return r; }
                case TransferBidCommand tb:
                    { var r = MakeBid(cmd.Seat, tb); if (r.Ok) OfferShortlist(cmd.Seat, tb.PlayerId); return r; }
                case TransferBidRespondCommand tr:
                    return RespondBid(cmd.Seat, tr);
                case TransferBidWithdrawCommand tx:
                    return WithdrawBid(cmd.Seat, tx);
                case LoanBidCommand lb:
                    { var r = MakeLoanBid(cmd.Seat, lb); if (r.Ok) OfferShortlist(cmd.Seat, lb.PlayerId); return r; }
                case LoanBidRespondCommand lr:
                    return RespondLoanBid(cmd.Seat, lr);
                case LoanBidWithdrawCommand lx:
                    return WithdrawLoanBid(cmd.Seat, lx);
                case LoanEndCommand le:
                    return LoanEnd(cmd.Seat, le);
                case MatchLineupCommand lineup:
                    return RecordMatchCommand(cmd.Seat, lineup.MatchKey, lineup.Chain, lineup.Cancel ? MatchCmdCancel : MatchCmdLineup, 0, 0, lineup.RequestId, lineup.Edits);
                case MatchSubCommand ms:
                    return RecordMatchCommand(cmd.Seat, ms.MatchKey, ms.Chain, MatchCmdLineup, 0, 0, ms.RequestId, new[] { new LineupEdit(MatchCmdSub, ms.OutId, ms.InId) });
                case MatchWithdrawCommand mw:
                    return RecordMatchCommand(cmd.Seat, mw.MatchKey, mw.Chain, MatchCmdLineup, 0, 0, mw.RequestId, new[] { new LineupEdit(MatchCmdWithdraw, mw.PlayerId) });
                case MatchShootoutOrderCommand mso:
                {   // atıcı sırası: önce hepsi denetlenir (yarım kayıt kalmasın), sonra oyuncu başına bir kayıt (B = sıra)
                    var ids = mso.PlayerIds ?? new int[0]; var oc = World.GetHumanClub(cmd.Seat);
                    if (oc == null || ids.Length == 0 || ids.Length > MatchShootoutOrderCommand.MaxPlayers || ids.Distinct().Count() != ids.Length || ids.Any(id => World.GetPlayer(id)?.ClubId != oc.Id)) return CommandResult.Fail("Check the penalty takers.");
                    for (int i = 0; i < ids.Length; i++) { var rr = RecordMatchCommand(cmd.Seat, mso.MatchKey, mso.Chain, MatchCmdShootoutOrder, ids[i], i); if (!rr.Ok) return rr; }
                    return CommandResult.Success();
                }
                case MatchTacticCommand mt:
                    if (mt.Preset >= 0) return RecordMatchCommand(cmd.Seat, mt.MatchKey, mt.Chain, MatchCmdPreset, mt.Preset, 0);   // hazır taktiğe geçiş (yuva): stil / mentalite / talimat / aşinalık yuvadan
                    return RecordMatchCommand(cmd.Seat, mt.MatchKey, mt.Chain, 1, mt.Style, mt.Mentality);
                case MatchInstructionsCommand mi:
                    return RecordMatchCommand(cmd.Seat, mi.MatchKey, mi.Chain, 2, (int)(mi.Packed & 0x3FFFFFFF), (int)(mi.Packed >> 30));
                case MatchShoutCommand msh:
                    return RecordMatchCommand(cmd.Seat, msh.MatchKey, msh.Chain, 4, msh.Shout, 0);
                case MatchMoveCommand mm:
                {
                    int si = Array.FindIndex(Sim.Lineup.Pitch, s => s.Code == mm.Slot); if (si < 0) return CommandResult.Fail("unknown slot");
                    return RecordMatchCommand(cmd.Seat, mm.MatchKey, mm.Chain, 3, mm.PlayerId, si);   // B: yerin Lineup.Pitch dizinindeki sırası
                }   // 19 kademelik paket iki int'e bölünür (A: alt 30 bit, B: üst)

                case SquadMoveCommand sm:
                {
                    var hc = World.GetHumanClub(cmd.Seat);
                    if (hc == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    var p = World.GetPlayer(sm.PlayerId);
                    if (p == null || p.ClubId != hc.Id) return CommandResult.Fail("not your player");
                    bool inYouth = hc.YouthPlayerIds.Contains(p.Id);
                    if (sm.ToYouth == inYouth) return CommandResult.Success(sm.ToYouth ? $"{Surname(p.Name)} is already in the U21 squad." : $"{Surname(p.Name)} is already in the first team.");
                    if (sm.ToYouth)
                    {
                        if (World.LoanOf(p) != null) return CommandResult.Fail($"{Surname(p.Name)} is here on loan — he stays in the first-team squad.");
                        int maxAge = GameConfig.Current.U21MaxAge;
                        if (p.Age > maxAge) return CommandResult.Fail($"{Surname(p.Name)} is {p.Age} — only players aged {maxAge} or under can go to the U21 squad.");
                        if (_matchReady[cmd.Seat] && hc.Tactics.Any(t => t.Lineup != null && t.Lineup.SlotOf(p.Id) != "-")) return CommandResult.Fail(MatchLockedMessage);
                        if (hc.PlayerIds.Count <= 11) return CommandResult.Fail("The first team needs at least 11 players.");
                        p.RestUntilDay = -1;   // U21'e inen oyuncunun dinlenmesi kalkar (U21 takım antrenmanında değil)
                        foreach (var t in hc.Tactics) if (t.Lineup != null && t.Lineup.SlotOf(p.Id) != "-") { t.Lineup.Drop(p.Id); t.Lineup.RenumberBench(); }   // bütün yuvaların kadrosundan çıkar
                        World.MoveToYouth(p, hc);
                        GameLog.Event(World.Calendar.Today, $"kadro ({hc.Name}): {p.Name} U21'e indirildi (A takımı {hc.PlayerIds.Count}, U21 {hc.YouthPlayerIds.Count})");
                        return CommandResult.Success($"{Surname(p.Name)} moved to the U21 squad — his wage leaves the first-team bill.");
                    }
                    World.MovePlayer(p, hc);
                    GameLog.Event(World.Calendar.Today, $"kadro ({hc.Name}): {p.Name} A takımına yükseltildi (A takımı {hc.PlayerIds.Count}, U21 {hc.YouthPlayerIds.Count})");
                    return CommandResult.Success($"{Surname(p.Name)} promoted to the first team — {Money.Format(p.Wage)} a year joins the wage bill.");
                }

                case ShortlistCommand sl:
                {
                    var hc = World.GetHumanClub(cmd.Seat);
                    if (hc == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    var p = World.GetPlayer(sl.PlayerId);
                    if (p == null) return CommandResult.Fail("player not found");
                    if (p.Retired) return CommandResult.Fail($"{Surname(p.Name)} has retired.");
                    if (p.ClubId == hc.Id) return CommandResult.Fail($"{Surname(p.Name)} is already your player.");
                    if (sl.Add) { if (!hc.ShortlistIds.Add(p.Id)) return CommandResult.Success($"{Surname(p.Name)} is already on your shortlist."); return CommandResult.Success($"{Surname(p.Name)} added to your shortlist."); }
                    hc.ShortlistIds.Remove(p.Id);
                    return CommandResult.Success($"{Surname(p.Name)} removed from your shortlist.");
                }

                case FriendlyCommand fr:
                {
                    var hc = World.GetHumanClub(cmd.Seat);
                    if (hc == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    var date = World.Settings.SeasonStart.Date.AddDays(fr.Day);
                    if (fr.Cancel)
                    {
                        if (!Sim.Friendlies.Cancel(World, hc, date)) return CommandResult.Fail("No friendly on that day.");
                        GameLog.Event(World.Calendar.Today, $"hazırlık maçı iptal ({hc.Name}): {date:dd.MM}");
                        return CommandResult.Success($"Friendly on {date:d MMM} cancelled.");
                    }
                    var opp = World.GetClub(fr.OpponentClubId);
                    string err = Sim.Friendlies.Validate(World, hc, opp, date);
                    if (err != null) return CommandResult.Fail(err);
                    Sim.Friendlies.Arrange(World, hc, opp, date, fr.Home);
                    GameLog.Event(World.Calendar.Today, $"hazırlık maçı ({hc.Name}): {(fr.Home ? "v" : "at")} {opp.Name}, {date:dd.MM}");
                    Post(cmd.Seat, InboxKind.Calendar, $"Friendly arranged: {(fr.Home ? "v" : "at")} {opp.Name}", $"**{date:dddd d MMMM yyyy}**, {(fr.Home ? "at home" : "away")}.\n\nThe day is now a match day — no training.");
                    return CommandResult.Success($"Friendly arranged: {(fr.Home ? "v" : "at")} {opp.Name} on {date:d MMM}.");
                }

                case IndividualTrainingCommand it:
                {
                    var hc = World.GetHumanClub(cmd.Seat);
                    if (hc == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    var p = World.GetPlayer(it.PlayerId);
                    if (p == null || p.ClubId != hc.Id) return CommandResult.Fail("Not your player.");
                    if (it.Target == IndividualTarget.Rest)
                    {   // OYUNCU BAŞINA DİNLENME (karar): A takımı oyuncusu bugünden başlayarak RestDays gün takım antrenmanına çıkmaz (Player.RestUntilDay; 0 = kaldır) — U21 takım antrenmanında değildir
                        if (!hc.PlayerIds.Contains(p.Id)) return CommandResult.Fail("Only first-team players can be rested.");
                        int restMax = Math.Max(1, GameConfig.Current.PlayerRestMaxDays);
                        if (it.RestDays <= 0) { p.RestUntilDay = -1; return CommandResult.Success($"{p.Name} is back in training."); }
                        if (it.RestDays > restMax) return CommandResult.Fail($"A player can rest for {restMax} days at most.");
                        if (p.Injured) return CommandResult.Fail($"{p.Name} is injured.");
                        p.RestUntilDay = World.Calendar.DayIndex + it.RestDays - 1;
                        return CommandResult.Success($"{p.Name} rests for {it.RestDays} {(it.RestDays == 1 ? "day" : "days")}.");
                    }
                    if (it.Target == IndividualTarget.Attribute)
                    {
                        if (!it.FocusAttr.HasValue)
                        {
                            p.FocusAttr = null; p.FocusProgress = 0; p.FocusFrom = 0;
                            return CommandResult.Success($"{p.Name}: no additional focus.");
                        }
                        var fa = it.FocusAttr.Value;
                        if (p.FocusAttr == fa) return CommandResult.Success($"{p.Name} is already working on {Sim.IndividualTraining.FocusLabel(fa)}.");
                        if (!Sim.IndividualTraining.CanFocus(p, fa)) return CommandResult.Fail($"{p.Name} cannot focus on {Sim.IndividualTraining.FocusLabel(fa)}.");
                        p.FocusAttr = fa; p.FocusProgress = 0; p.FocusFrom = p.Attributes[fa];   // çubuğun başlangıcı (IndividualTraining.FocusStepPercent)
                        GameLog.Event(World.Calendar.Today, $"bireysel antrenman, ek odak ({hc.Name}): {p.Name} → {fa}");
                        return CommandResult.Success($"{p.Name} starts working on {Sim.IndividualTraining.FocusLabel(fa)}.");   // karar: bireysel antrenman yazılarında rakam yok (basamak, yüzde, kalan gün yazılmaz)
                    }
                    if (!it.NewPosition.HasValue)
                    {
                        p.LearningPosition = null; p.LearningProgress = 0;
                        return CommandResult.Success($"{p.Name}: no new position.");
                    }
                    var target = it.NewPosition.Value;
                    if (p.LearningPosition == target) return CommandResult.Success($"{p.Name} is already learning {Sim.IndividualTraining.Label(target)}.");
                    if (!Sim.IndividualTraining.CanLearn(p, target)) return CommandResult.Fail($"{p.Name} cannot train for {Sim.IndividualTraining.Label(target)}.");
                    p.LearningPosition = target; p.LearningProgress = 0;
                    GameLog.Event(World.Calendar.Today, $"bireysel antrenman ({hc.Name}): {p.Name} → {target} (puan {p.PosRating(target)} → {Sim.IndividualTraining.TargetRating(p, target)})");
                    return CommandResult.Success($"{p.Name} starts working on {Sim.IndividualTraining.Label(target)} ({Rating.PositionRatingGen.Level(p.PosRating(target)).ToLowerInvariant()} → {Rating.PositionRatingGen.Level(Sim.IndividualTraining.TargetRating(p, target)).ToLowerInvariant()}).");   // kalan gün yazılmaz (karar)
                }

                case IndividualAutoCommand ia:
                {
                    // AUTO PICK: yalnız boş hücreler; yeni mevki bölgeye bitişik en güçlü aday (eşik: IndAutoPosMaxGap), ek odak ana mevkinin en ağırlıklı niteliklerinden kurayla (seed + oyuncu + gün)
                    var hc = World.GetHumanClub(cmd.Seat);
                    if (hc == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    int nPos = 0, nFocus = 0; var seenIds = new HashSet<int>();
                    foreach (int id in ia.PlayerIds ?? new int[0])
                    {
                        if (!seenIds.Add(id)) continue;
                        var p = World.GetPlayer(id);
                        if (p == null || p.ClubId != hc.Id || p.Retired) continue;
                        var assigned = Sim.IndividualTraining.FillEmpty(p, World.Settings.Seed, World.Calendar.DayIndex);
                        if (assigned.position) nPos++;
                        if (assigned.focus) nFocus++;
                    }
                    GameLog.Event(World.Calendar.Today, $"bireysel antrenman, auto pick ({hc.Name}): {seenIds.Count} oyuncu → yeni mevki {nPos}, ek odak {nFocus}");
                    if (nPos + nFocus == 0) return CommandResult.Success("Nothing to pick — no empty cells");
                    return CommandResult.Success($"Auto pick — {nPos} new position{(nPos == 1 ? "" : "s")}, {nFocus} additional focus{(nFocus == 1 ? "" : "es")}");
                }

                case TrainingPlanCommand tp2:
                {
                    // Tactical seansının ayarı: günü gelene kadar değiştirilebilir (kazanç günü gelince o andaki ayarla işlenir — FinishAdvanceDay); Src = ayarın kaynağı (yalnız ekran)
                    var hc = World.GetHumanClub(cmd.Seat);
                    if (hc == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    if (tp2.Day < World.Calendar.DayIndex) return CommandResult.Fail("That session has already taken place.");
                    if (tp2.Half < 0 || tp2.Half > 1 || tp2.Work < 0 || tp2.Work >= TrainingSchedule.WorksPerSession) return CommandResult.Fail("invalid session");
                    var (pam, ppm) = hc.Training.Get(tp2.Day, World.Settings.SeasonStart.AddDays(tp2.Day).DayOfWeek, template: false);
                    if ((tp2.Half == 0 ? pam : ppm) != TrainingSession.Tactical || IsMatchDay(hc.Id, tp2.Day)) return CommandResult.Fail("There is no Tactical session there.");
                    if (tp2.Form < -1 || tp2.Form >= hc.Familiarity.FormCount || tp2.Style < -1 || tp2.Style >= 5 || tp2.Ment < -1 || tp2.Ment >= 5
                        || tp2.Src < TacticalWork.SrcPrev || tp2.Src > hc.Tactics.Length) return CommandResult.Fail("invalid choice");
                    hc.Training.SetWork(tp2.Day, tp2.Half, tp2.Work, new TacticalWork { Form = tp2.Form, Style = tp2.Style, Ment = tp2.Ment, Src = tp2.Src });
                    GameLog.Event(World.Calendar.Today, $"Tactical çalışması ({hc.Name}): {tp2.Describe()}");
                    return CommandResult.Success();
                }

                case RegisterFormationCommand rf:
                    if (_matchReady[cmd.Seat]) return CommandResult.Fail(MatchLockedMessage);   // maç yolundayken diziliş listesi değişmez (gün sonu tekrarı canlı maçla aynı aşinalık tablosunu görmeli)
                    return RegisterFormation(cmd.Seat, rf.Name);

                case TrainingPlanRepeatCommand tpr:
                {
                    // COPY Wn TO Wm (haftayı başka haftaya kopyala): kaynak haftanın Tactical ayarları YALNIZ hedef haftanın (To; verilmediyse bir sonraki hafta) aynı gün / aynı yarıdaki Tactical seanslarına (takvim önce TrainingCommand ile kopyalandı).
                    // Kaynak seansın ayarı yoksa (ayarlanmamış ya da kaynak günü maç günü) ondan önce en son ayarlanmış Tactical seansının ayarı alınır — önce haftanın aynı günü ve aynı yarısı,
                    // yoksa herhangi biri; bu ayar kaynak haftanın ayarsız (gelecek) Tactical seanslarına da yazılır: hangi haftada basılırsa basılsın kopyalanan haftada Tactical seansı boş kalmaz.
                    var hc = World.GetHumanClub(cmd.Seat);
                    if (hc == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    int todayR = World.Calendar.DayIndex, copied = 0, filled = 0;
                    int toR = tpr.To == int.MinValue ? tpr.WeekStart + 7 : tpr.To, shiftR = toR - tpr.WeekStart;   // hedef haftanın pazartesisi ve kaynakla arasındaki gün
                    if (shiftR == 0 || shiftR % 7 != 0) return CommandResult.Fail("invalid week");
                    var known = hc.Training.PlanEntries.ToList();   // kopyalamadan önceki ayarlar (gün × yarı sırasıyla)
                    DayOfWeek Dow(int d) => World.Settings.SeasonStart.AddDays(d).DayOfWeek;
                    TacticalWork[] Source(int src, int half)
                    {
                        var own = hc.Training.Plan(src, half); if (own != null) return own;
                        int key = TrainingSchedule.PlanKey(src, half); TacticalWork[] same = null, any = null;
                        foreach (var (pd, ph, pw) in known)
                        {
                            if (TrainingSchedule.PlanKey(pd, ph) >= key) break;
                            any = pw; if (ph == half && Dow(pd) == Dow(src)) same = pw;
                        }
                        return same ?? any;
                    }
                    void Copy(int day, int half, TacticalWork[] plan) { for (int k = 0; k < plan.Length; k++) hc.Training.SetWork(day, half, k, plan[k]); }
                    // kaynak haftanın ayarsız gelecek Tactical seansları
                    for (int s = tpr.WeekStart; s < tpr.WeekStart + 7; s++)
                    {
                        if (s < todayR || IsMatchDay(hc.Id, s)) continue;
                        var (sam, spm) = hc.Training.Get(s, Dow(s), template: false);
                        for (int half = 0; half < 2; half++)
                        {
                            if ((half == 0 ? sam : spm) != TrainingSession.Tactical || hc.Training.Plan(s, half) != null) continue;
                            var plan = Source(s, half); if (plan == null) continue;
                            Copy(s, half, plan); filled++;
                        }
                    }
                    foreach (var (day, am, pm) in hc.Training.Entries.ToList())
                    {
                        if (day < todayR || day < toR || day >= toR + 7 || IsMatchDay(hc.Id, day)) continue;   // yalnız hedef hafta
                        int src = day - shiftR;
                        for (int half = 0; half < 2; half++)
                        {
                            if ((half == 0 ? am : pm) != TrainingSession.Tactical) continue;
                            var plan = Source(src, half); if (plan == null) continue;
                            Copy(day, half, plan); copied++;
                        }
                    }
                    GameLog.Event(World.Calendar.Today, $"Tactical çalışmaları ({hc.Name}): {tpr.WeekStart}. günün haftasından {toR}. günün haftasının {copied} seansına kopyalandı{(filled > 0 ? $"; haftanın ayarsız {filled} seansı son ayardan dolduruldu" : "")}");
                    return CommandResult.Success();
                }

                case TrainingCommand tr:
                {
                    var hc = World.GetHumanClub(cmd.Seat);
                    if (hc == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    if (tr.Days == null || tr.Am == null || tr.Pm == null || tr.Days.Length != tr.Am.Length || tr.Days.Length != tr.Pm.Length || tr.Days.Length == 0) return CommandResult.Fail("invalid schedule");
                    int today = World.Calendar.DayIndex, changed = 0;
                    for (int i = 0; i < tr.Days.Length; i++)
                    {
                        if (tr.Days[i] < today) continue;                              // geçmiş gün değişmez
                        if (IsMatchDay(hc.Id, tr.Days[i])) continue;                     // maç gününe antrenman konmaz
                        if (tr.Am[i] == Sim.TrainingSession.None && tr.Pm[i] == Sim.TrainingSession.None) hc.Training.Clear(tr.Days[i]);   // boşaltılan gün kayıttan düşer (CLEAR NEXT WEEK): vekil / otomatik oynatma o gün şablonla çalışır
                        else hc.Training.Set(tr.Days[i], tr.Am[i], tr.Pm[i]);
                        changed++;
                    }
                    GameLog.Event(World.Calendar.Today, $"antrenman takvimi ({hc.Name}): {changed} gün ayarlandı");
                    ResolveTrainingWeek(cmd.Seat);   // hafta dolduysa "must respond" mesajı kapanır
                    return CommandResult.Success(changed == 0 ? "Nothing to change (past days and match days are locked)." : $"Training schedule saved for {changed} day{(changed == 1 ? "" : "s")}.");
                }

                case SignToggleCommand sg:
                    return SignToggle(cmd.Seat, sg.PlayerId);

                case SignYearsCommand sy:
                    return SignYears(cmd.Seat, sy.PlayerId, sy.Years);

                case SignSubmitCommand _:
                    return SignSubmit(cmd.Seat);

                case ScoutPlayerCommand sc:
                    return ScoutPlayer(cmd.Seat, sc);

                case ScoutJobCommand sj:
                    return ScoutJob(cmd.Seat, sj);

                default:
                    return CommandResult.Fail("bilinmeyen komut: " + cmd.GetType().Name);
            }
        }

        // ---- Kuruluş draft'ı (tek adım, tek ortak Player Database: bilinen oyuncular herkese aynı, öteki herkes NONE) ----
        /// <summary>Bulunduğu adımda gönderme engeli; null = gönderilebilir. Ön seçim adımında bütçe; scout adımında sayı (en az 25, gevşeme yok), kaleci ve bütçe (liste harcanabilir parayı aşamaz).</summary>
        public string DraftProblem(int seat) => DraftProblems(seat).FirstOrDefault();

        /// <summary>Tüm engeller (ekranda alt alta): "Pick at least 20 players: 17/20", "Pick at least 2 goalkeepers: 0/2".</summary>
        public List<string> DraftProblems(int seat)
        {
            var c = GameConfig.Current; var st = World.Draft.Seats[seat]; var club = World.GetHumanClub(seat);
            var list = new List<string>();
            if (st == null || club == null) { list.Add("No draft list"); return list; }
            if (st.Phase == DraftPhase.PrePicks)
            {
                long cost = OwnPickCost(st), cash = DraftSpendable(seat);
                if (cost > cash) list.Add($"Own picks exceed your transfer budget by {Money.Format(cost - cash)}");
            }
            if (st.Phase == DraftPhase.Scouting)
            {
                int have = st.Wish.Count + club.PlayerIds.Count;   // 2. turda açık artırma kazançları kadroda — sayılır
                if (have < c.DraftWishMin) list.Add($"Pick at least {c.DraftWishMin} players: {have}/{c.DraftWishMin}");   // gevşeme yok: hiçbir adımda 25'in altında gönderilemez
                int gk = st.Wish.Count(id => World.GetPlayer(id).IsGoalkeeper) + World.PlayersOf(club).Count(p => p.IsGoalkeeper);   // kadrodaki (açık artırma) kaleciler sayılır
                if (gk < c.DraftMinGoalkeepers) list.Add($"Pick at least {c.DraftMinGoalkeepers} goalkeepers: {gk}/{c.DraftMinGoalkeepers}");
                // Bütçe: listenin TAMAMI (bonservis + ilk yıl maaşı) harcanabilir paraya sığmalı — eksi bütçeyle hiçbir adımda gönderilemez. Kural bu kadar: liste ≥ 25 ve bütçe ≥ 0 (DraftOutlook burada bakılmaz). Liste dışı oyuncuda bonservis değer aralığının alt sınırıdır (DraftFee)
                long cost = st.Wish.Sum(id => DraftCost(seat, World.GetPlayer(id))), cash = DraftSpendable(seat);
                if (cost > cash) list.Add($"Over budget by {Money.Format(cost - cash)}");   // kısa: bütçe çubuğu zaten OVER BY gösterir; metin yalnız gönderme reddinde (komut mesajı)
            }
            return list;
        }

        /// <summary>Liste dışı seçimlerin toplam maliyeti (bonservis — aralığın alt sınırı — + ilk yıl maaşı).</summary>
        public long OwnPickCost(DraftSeatState st) => st.PrePicks.Sum(id => { var p = World.GetPlayer(id); return p == null ? 0 : DraftCost(st.Seat, p); });

        /// <summary>LİSTE DIŞI OYUNCU (karar): menajerin arayarak eklediği, scout listesinde olmayan oyuncu (DraftSeatState.PrePicks). Bu menajere NONE görünür, değeri aralıktır.</summary>
        public bool DraftBlind(int seat, int playerId)
        {
            var st = World.Draft?.Seats[seat];
            return st != null && st.PrePicks.Contains(playerId) && !st.IsOffered(playerId);
        }

        /// <summary>DRAFT'TA BONSERVİS (karar): serbest oyuncuda (kulübü yok — Knowledge.DraftFreeAgent) €0; scout listesindeki oyuncuda piyasa değeri; liste dışı oyuncuda (DraftBlind) değer aralığının ALT SINIRI (Knowledge.RangeOf) — bütçe çubuğu, liste
        /// gönderme engeli, kadro hesabı, çekişmesiz imza ve imza sayfası aynı rakamı kullanır. Açık artırmanın açılış fiyatı AuctionOpen'dadır.</summary>
        public long DraftFee(int seat, Player p)
        {
            if (p == null || !p.ClubId.HasValue) return 0;   // serbest oyuncu bonservissiz (Knowledge.DraftFreeAgent)
            return p.Value > 0 && DraftBlind(seat, p.Id) ? Math.Min(p.Value, Knowledge.RangeOf(World, p).low) : p.Value;
        }
        /// <summary>Draft'ta oyuncunun bu koltuğa bir yıllık maliyeti: bonservis (DraftFee) + ilk yıl maaşı.</summary>
        public long DraftCost(int seat, Player p) => p == null ? 0 : DraftFee(seat, p) + p.Wage;

        /// <summary>AÇIK ARTIRMANIN AÇILIŞ FİYATI (karar): oyuncuyu isteyenlerden biri onu liste dışından eklediyse (DraftBlind) değer aralığının alt sınırı, değilse piyasa değeri.
        /// En az teklif, kısayol teklifleri ve tek istekli kalana verilen fiyat bununla hesaplanır.</summary>
        public long AuctionOpen(AuctionItem a)
        {
            var p = a == null ? null : World.GetPlayer(a.PlayerId); if (p == null) return 0;
            long v = p.Value;
            foreach (int s in a.Bidders) v = Math.Min(v, DraftFee(s, p));
            return v;
        }

        public bool AllPicksSubmitted => World.Draft != null && World.Draft.Seats.Where((x, i) => SeatOccupied[i]).All(x => x != null && x.PicksSubmitted);

        /// <summary>Draft boyunca bu koltuğun imzaladıkları (DraftTransfer; oyuncu hâlâ kulüpte): sayı, bonservis toplamı, ilk yıl maaşı toplamı. Bonservis imzada kasadan düşer; maaş sezon içinde
        /// ödenir ama draft bütçesinde AYRILMIŞ sayılır — "bonservis + ilk yıl maaşı bütçeye sığar" kuralı draft'ın tamamına uygulanır (adım geçişinde kalan para artmaz).</summary>
        public (int count, long fees, long wages) DraftSigned(int seat)
        {
            var d = World.Draft; var club = World.GetHumanClub(seat);
            if (d == null || club == null) return (0, 0, 0);
            int n = 0; long f = 0, w = 0;
            foreach (var t in d.Transfers) { if (t.Seat != seat) continue; var p = World.GetPlayer(t.PlayerId); if (p == null || p.ClubId != club.Id) continue; n++; f += t.Fee; w += p.Wage; }
            return (n, f, w);
        }

        /// <summary>BÜTÇE KAYDIRICISI kapalı mı (Finans §1): oyuncu draft'ı sürerken (liste, açık artırma, imza) iki bütçe arasında para kaydırılamaz — listeler ve teklifler transfer bütçesine
        /// göre denetlenmiştir. Kurulumda, draft'ın personel adımında ve draft kapandıktan sonra açıktır. Kapalıysa İngilizce neden, açıksa null.</summary>
        public string StaffBudgetBlocked(int seat)
        {
            var club = World.GetHumanClub(seat);
            if (club == null || club.Budget == null || !club.Budget.Allocated) return "Set the budget first";
            var d = World.Draft;
            if (SetupComplete && d != null && d.Active && d.Stage != DraftStage.Staff) return "The budgets can be changed again when the signings are complete";
            return null;
        }

        /// <summary>Kaydırıcının aralığı (personel bütçesi; BudgetRules.StaffRange): alt uç kulübün personelinin yıllık maaş toplamının — personel adımında gönderilmemiş seçimlerin — altına inmez,
        /// üst uç harcanabilir transfer parası kadar çıkar (StaffBudgetMin–StaffBudgetMax içinde).</summary>
        public (long min, long max) StaffBudgetRange(int seat)
        {
            var club = World.GetHumanClub(seat); if (club == null) return (0, 0);
            return BudgetRules.StaffRange(club.StaffBudget, DraftSpendable(seat), StaffWagesCommitted(seat));
        }

        /// <summary>Kulübün personele ödediği yıllık maaş toplamı — draft'ın personel adımında, seçimler gönderilene kadar, seçilenlerin maaşları (kaydırıcının alt ucu ve
        /// altındaki "currently spending" satırı aynı sayıyı kullanır).</summary>
        public long StaffWagesCommitted(int seat)
        {
            var club = World.GetHumanClub(seat); if (club == null) return 0;
            var d = World.Draft; var st = d != null && d.Active && seat >= 0 && seat < d.Seats.Length ? d.Seats[seat] : null;
            return st != null && d.Stage == DraftStage.Staff && !st.StaffDone ? StaffDraft.PickedWages(World, st) : StaffEffects.YearlyWages(World, club);
        }

        /// <summary>Kaydırıcı (kurulumdan sonraki SetBudgetCommand): personel bütçesi yeni değere gelir, fark transfer bütçesinden düşer (ya da ona eklenir) — toplam değişmez.</summary>
        private CommandResult MoveStaffBudget(int seat, Club club, long value)
        {
            string blocked = StaffBudgetBlocked(seat); if (blocked != null) return CommandResult.Fail(blocked);
            long v = BudgetRules.RoundStep(value);
            if (v == club.StaffBudget) return CommandResult.Success();
            var (lo, hi) = StaffBudgetRange(seat);
            if (v < lo || v > hi) return CommandResult.Fail($"Staff budget must be between {Money.Format(lo)} and {Money.Format(hi)}");
            long delta = v - club.StaffBudget;
            club.StaffBudget = v; club.TransferBudget -= delta;
            GameLog.Event(World.Calendar.Today, $"bütçe kaydırma ({club.Name}): personel {Money.Format(v)}/yıl ({(delta >= 0 ? "+" : "−")}{Money.Format(Math.Abs(delta))}) → transfer {Money.Format(club.TransferBudget)}");
            return CommandResult.Success($"Staff budget {Money.Format(v)} a year · transfer budget {Money.Format(DraftSpendable(seat))}");   // draft sürerken harcanabilir para (ayrılmış ilk yıl maaşları düşülmüş) — kaydırıcının gösterdiği rakam
        }

        /// <summary>Draft'ta harcanabilir para: transfer bütçesi − draft'ta imzalananların ilk yıl maaşları (draft kapalıyken transfer bütçesi). Ön seçim, açık artırma, pazarlık ve imza kontrolleri bunu kullanır.</summary>
        public long DraftSpendable(int seat)
        {
            var club = World.GetHumanClub(seat); if (club == null) return 0;
            return World.Draft != null && World.Draft.Active ? club.TransferBudget - DraftSigned(seat).wages : club.TransferBudget;
        }

        /// <summary>Draft'ın "muhtemel kadro" görünümü: bu koltuğun kadrosu (imzalananlar) + listesinden bütçe içinde imzalanabilecek en çok oyuncu (piyasa değeri + ilk yıl maaşıyla, en ucuzdan; eksik kaleciler önce).
        /// Açık artırmada teklif verirken (AuctionMaxBid) ve son liste turundan sonra (tamamlama turu) bu bakılır — imza sayfasına bütçesi 25 kişiye yetmeyen liste ulaşmasın (orada geri dönüş yok).
        /// Liste gönderme engeli daha basittir (DraftProblems): liste ≥ 25 ve liste toplamı ≤ harcanabilir para.</summary>
        public sealed class DraftOutlookInfo
        {
            public int Squad, Target, Affordable, Listed, GkHave, GkGot, GkTarget; public long Cash, Cost, NeedCost;
            /// <summary>Bütçe içinde ulaşılabilen kadro: imzalananlar + listeden sığanlar.</summary>
            public int Reachable => Squad + Affordable;
            public int Need => Math.Max(0, Target - Squad);
            public bool Ok => Reachable >= Target && GkHave + GkGot >= GkTarget;
        }


        /// <summary>Adaylardan en çok kaç oyuncu cash'e sığar (cap'e kadar): önce eksik kaleciler (en ucuzdan), sonra kalan en ucuzlar. Döner: sayı, içlerinde kaleci, toplam maliyet.
        /// tier verilirse önce küçük kademe, kademe içinde en ucuz (AuctionMaxBid: çekişmesizler önce).</summary>
        private (int count, int gk, long cost) CheapestFit(int seat, List<Player> cands, long cash, int gkNeed, int cap, Func<Player, int> tier = null)
        {
            int n = 0, gk = 0; long cost = 0; var used = new HashSet<int>(); var t = tier ?? (_ => 0);
            var stc = World.Draft?.Seats[seat];
            long MarketCost(Player x) => stc != null && !stc.InWish(x.Id) ? DraftCostIfListed(seat, x) : DraftCost(seat, x);   // bu koltuğa maliyet: bilinmeyen (NONE) oyuncuda aralığın alt sınırı + maaş; listede olmayan aday listeye alınırsa sayılacak maliyetle
            foreach (var p in cands.Where(x => x.IsGoalkeeper).OrderBy(t).ThenBy(MarketCost).ThenBy(x => x.Id)) { if (gk >= gkNeed || n >= cap) break; long c = MarketCost(p); if (cost + c > cash) break; cost += c; n++; gk++; used.Add(p.Id); }
            foreach (var p in cands.Where(x => !used.Contains(x.Id)).OrderBy(t).ThenBy(MarketCost).ThenBy(x => x.Id)) { if (n >= cap) break; long c = MarketCost(p); if (cost + c > cash) break; cost += c; n++; if (p.IsGoalkeeper) gk++; used.Add(p.Id); }
            return (n, gk, cost);
        }

        /// <summary>Listedeki imzalanabilir adaylar (henüz bir insan kulübüne geçmemiş, açık artırmada satılmamış).</summary>
        private List<Player> DraftListCandidates(int seat, int exceptId = -1)
        {
            var st = World.Draft?.Seats[seat]; if (st == null) return new List<Player>();
            return st.Wish.Where(id => id != exceptId && DraftAvailable(id)).Select(World.GetPlayer).Where(p => p != null).Distinct().ToList();
        }

        private DraftOutlookInfo Outlook(int seat, List<Player> cands, long cash, int squadExtra, int gkExtra)
        {
            var c = GameConfig.Current; var club = World.GetHumanClub(seat);
            int squad = (club?.PlayerIds.Count ?? 0) + squadExtra, gkHave = (club == null ? 0 : World.PlayersOf(club).Count(p => p.IsGoalkeeper)) + gkExtra;
            int need = Math.Max(0, c.DraftSignMin - squad), gkNeed = Math.Max(0, c.DraftMinGoalkeepers - gkHave);
            var (n, gk, cost) = CheapestFit(seat, cands, cash, gkNeed, need);
            var (_, _, needCost) = CheapestFit(seat, cands, long.MaxValue, gkNeed, need);   // bütçesiz: ihtiyacın en ucuz maliyeti
            return new DraftOutlookInfo { Squad = squad, Target = c.DraftSignMin, Affordable = n, Listed = cands.Count, GkHave = gkHave, GkGot = gk, GkTarget = c.DraftMinGoalkeepers, Cash = cash, Cost = cost, NeedCost = needCost };
        }

        /// <summary>Bu listeyle bütçe içinde ulaşılabilen kadro (bkz. DraftOutlookInfo).</summary>
        public DraftOutlookInfo DraftOutlook(int seat) => Outlook(seat, DraftListCandidates(seat), DraftSpendable(seat), 0, 0);

        /// <summary>Oyuncu bu koltuğun listesine alınırsa sayılacak bir yıllık maliyet (bonservis + ilk yıl maaşı): bilinen oyuncuda piyasa değeri, bilinmeyen (NONE) oyuncuda değer aralığının
        /// alt sınırı. Listedeki oyuncuda DraftCost ile aynıdır.</summary>
        private long DraftCostIfListed(int seat, Player p)
        {
            if (p == null) return 0;
            var st = World.Draft?.Seats[seat];
            long fee = !p.ClubId.HasValue ? 0 : p.Value > 0 && st != null && !st.IsOffered(p.Id) ? Math.Min(p.Value, Knowledge.RangeOf(World, p).low) : p.Value;   // serbest oyuncu bonservissiz
            return fee + p.Wage;
        }

        /// <summary>Veritabanından eklenebilecek oyuncularla birlikte ulaşılabilecek en iyi kadro (engelin üst sınırı: listenin yapamayacağını istemeyiz). onlyUnclaimed: başka menajerin listesindekiler hariç (tamamlama turu).
        /// Aday: Player Database'in tamamı (karar: menajere özel liste yok) — listede olmayan, eklenebilir (DraftAvailable), süperstar olmayan oyuncular. Ulaşılabilir kadro en ucuzlardan kurulduğundan (CheapestFit)
        /// adaylardan yalnız en ucuz DraftSignMin oyuncu ve en ucuz DraftMinGoalkeepers kaleci alınır.</summary>
        private DraftOutlookInfo DraftBestOutlook(int seat, bool onlyUnclaimed)
        {
            var st = World.Draft.Seats[seat]; var c = GameConfig.Current; var wish = new HashSet<int>(st.Wish);
            var pool = World.Players.Where(p => !wish.Contains(p.Id) && DraftAvailable(p.Id) && !DraftGenerator.StarLocked(World, p) && !(onlyUnclaimed && ClaimedByOther(seat, p.Id)))
                .Select(p => (p, cost: DraftCostIfListed(seat, p))).ToList();
            var extra = pool.OrderBy(x => x.cost).ThenBy(x => x.p.Id).Take(Math.Max(0, c.DraftSignMin)).Select(x => x.p)
                .Concat(pool.Where(x => x.p.IsGoalkeeper).OrderBy(x => x.cost).ThenBy(x => x.p.Id).Take(Math.Max(0, c.DraftMinGoalkeepers)).Select(x => x.p));
            return Outlook(seat, DraftListCandidates(seat).Concat(extra).Distinct().ToList(), DraftSpendable(seat), 0, 0);
        }

        /// <summary>Oyuncu başka bir (dolu) koltuğun listesinde mi.</summary>
        private bool ClaimedByOther(int seat, int playerId)
        {
            var d = World.Draft;
            for (int s = 0; s < World.HumanSeats; s++) if (s != seat && SeatOccupied[s] && d.Seats[s] != null && d.Seats[s].InWish(playerId)) return true;
            return false;
        }

        /// <summary>Tamamlama turu: en çok liste turundan (DraftListRoundsMax) sonra açılan ek tur — yalnız kadrosu 25'e yetmeyen menajerler listesini düzeltir, yalnız kimsenin listesinde olmayan oyuncuları ekleyebilir (açık artırma çıkmaz).</summary>
        public bool DraftCompletionRound => World.Draft != null && World.Draft.ListRound > GameConfig.Current.DraftListRoundsMax;

        /// <summary>Bu koltuğun listesi kadroyu tamamlayamıyor ama veritabanından (başkasının listesinde olmayan) oyuncularla düzelebilir mi.</summary>
        private bool DraftNeedsCompletion(int seat)
        {
            var o = DraftOutlook(seat); if (o.Ok) return false;
            var best = DraftBestOutlook(seat, true);
            return best.Reachable > o.Reachable || best.GkHave + best.GkGot > o.GkHave + o.GkGot;
        }

        /// <summary>Açık artırmada bu oyuncu için verilebilecek en yüksek teklif: harcanabilir − ilk yıl maaşı − kadroyu 25'e (ve 2 kaleciye) tamamlayacak liste oyuncularının maliyeti (bu oyuncu hariç;
        /// teklif kadronun ulaşılabilir büyüklüğünü — en çok 25 — düşürmesin). Ayrılan para önce YALNIZ BU MENAJERİN LİSTESİNDE olanlardan hesaplanır (karar: çekişmesizler açık artırmaya çıkmaz,
        /// draft bonservisinden — DraftFee — imzalanır; fiyatları kesin); yetmezse başka menajerin listesinde de olanlar (ClaimedByOther) eklenir; her grupta en ucuzdan, eksik kaleciler önce. Böylece ucuz ama
        /// çekişmeli bir oyuncu açık artırmada pahalanır ya da kaybedilirse kadro yine tamamlanır. Tek istekli kalan oyuncunun açılış fiyatından (AuctionOpen) verilmesi de buna bakar.</summary>
        public long AuctionMaxBid(int seat, int playerId)
        {
            var p = World.GetPlayer(playerId); if (p == null) return 0;
            var c = GameConfig.Current; var now = DraftOutlook(seat);
            int floor = Math.Min(now.Target, now.Reachable), gkFloor = Math.Min(c.DraftMinGoalkeepers, now.GkHave + now.GkGot);
            int needAfter = Math.Max(0, floor - (now.Squad + 1)), gkNeedAfter = Math.Max(0, gkFloor - (now.GkHave + (p.IsGoalkeeper ? 1 : 0)));
            var (_, _, reserve) = CheapestFit(seat, DraftListCandidates(seat, playerId), long.MaxValue, gkNeedAfter, needAfter, x => ClaimedByOther(seat, x.Id) ? 1 : 0);
            long v = DraftSpendable(seat) - p.Wage - reserve;
            return v <= 0 ? v : v / Money.FeeStep(v) * Money.FeeStep(v);   // bonservis adımına aşağı yuvarlı (teklifler adım katı)
        }

        /// <summary>Bütçe aşımı (ENGEL — DraftProblems'ta): istek listesinin bonservis + yıllık maaş toplamı harcanabilir parayı (DraftSpendable) aşıyorsa mesaj, yoksa null.</summary>
        public string DraftBudgetWarning(int seat)
        {
            var st = World.Draft.Seats[seat]; var club = World.GetHumanClub(seat);
            if (st == null || club == null) return null;
            long over = st.Wish.Sum(id => DraftCost(seat, World.GetPlayer(id))) - DraftSpendable(seat);
            return over > 0 ? $"Over budget by {Money.Format(over)} — remove or swap players; the list cannot be submitted over budget" : null;
        }

        /// <summary>Listeye eklenebilir mi: açık artırmada satılmamış, bir insan kulübünde değil (2. tur için) ve draft'ın kapsamında (havuz kulübünün oyuncusu değil — World.InDraftScope).</summary>
        public bool DraftAvailable(int playerId)
        {
            var p = World.GetPlayer(playerId); if (p == null) return false;
            if (!World.InDraftScope(p)) return false;
            if (World.Draft.SoldPlayerIds.Contains(playerId)) return false;
            return !(p.ClubId.HasValue && World.GetClub(p.ClubId.Value).IsHuman);
        }

        /// <summary>Tur çözüldü: çakışma vardı (açık artırma yapıldı) → listeler yeniden açılır; çakışma yoktu → imza/pazarlık (karar: her tur aynı mantık, çakışma olmayana kadar).</summary>
        private void AfterListsResolved(bool hadConflicts)
        {
            var d = World.Draft; var c = GameConfig.Current;
            if (hadConflicts && d.ListRound < c.DraftListRoundsMax) { StartListRound(d.ListRound + 1); return; }
            // Son liste turundan sonra kadrosu bütçe içinde 25'e yetmeyen ve veritabanından düzelebilecek menajer varsa: tamamlama turu (yalnız o menajerler; yalnız kimsenin listesinde olmayan oyuncular — açık artırma çıkmaz)
            if (!DraftCompletionRound && Enumerable.Range(0, World.HumanSeats).Any(s => SeatOccupied[s] && d.Seats[s] != null && DraftNeedsCompletion(s))) { StartListRound(Math.Max(d.ListRound, c.DraftListRoundsMax) + 1); return; }
            StartNegotiation();
        }

        /// <summary>Yeni liste turu (toplantı kararı 2026-09-21): herkesin listesi yeniden açılır — önceki turdan kalanlar onaylı ama serbest (karar: vazgeçilebilir, add/remove), veritabanından
        /// (açık artırmada satılanlar ve insan kulübüne gidenler hariç) yeniden eklenebilir; herkes gönderince çakışanlar yine açık artırmaya, sonra yine liste — çakışma olmayan tura kadar.</summary>
        private void StartListRound(int round)
        {
            var d = World.Draft; var c = GameConfig.Current;
            d.ListRound = round; d.Stage = DraftStage.Lists; d.AuctionIndex = -1; d.AuctionTurnSeat = -1;
            bool completion = DraftCompletionRound;
            GameLog.Section(completion ? $"Kuruluş draft'ı — tamamlama turu (liste turu {round})" : $"Kuruluş draft'ı — liste turu {round}");
            // Tamamlama turunda yalnız kadrosu bütçe içinde 25'e yetmeyenler listesini açar; diğerleri gönderilmiş sayılır (bekler)
            var opens = Enumerable.Range(0, World.HumanSeats).Where(s => SeatOccupied[s] && d.Seats[s] != null && (!completion || DraftNeedsCompletion(s))).ToList();
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s] || d.Seats[s] == null) continue;
                var st = d.Seats[s]; var club = World.GetHumanClub(s);
                st.Confirmed.Clear(); foreach (var id in st.Wish) st.Confirmed.Add(id);
                if (completion)
                {
                    var o = DraftOutlook(s);
                    if (!opens.Contains(s))
                    {
                        st.Phase = DraftPhase.Submitted;
                        DraftNote(s, InboxKind.Transfer, "Draft: completion round — please wait",
                            $"The list rounds are over. {string.Join(", ", opens.Select(x => World.GetHumanClub(x)?.Name))} cannot complete a squad of {c.DraftSignMin} within budget and may add players nobody else has on his list (no auction). Your list stays as it is ({st.Wish.Count} players); signing starts when they are done.");
                        GameLog.Line($"Koltuk {s} {club?.Name}: tamamlama gerekmiyor (ulaşılabilir {o.Reachable}/{o.Target}, kaleci {o.GkHave + o.GkGot}/{o.GkTarget}) → bekler");
                        continue;
                    }
                    st.Phase = DraftPhase.Scouting;
                    DraftNote(s, InboxKind.Transfer, "Draft: completion round — complete your squad",
                        $"The list rounds are over, but your list cannot complete a squad of **{c.DraftSignMin}** within budget: you have **{o.Squad}** signed and money for **{o.Affordable}** more of the players on your list (cheapest first; you have {Money.Format(o.Cash)} left to spend)" +
                        (o.GkHave + o.GkGot < o.GkTarget ? $", and only {o.GkHave + o.GkGot} of the {o.GkTarget} goalkeepers you need" : "") + ".\n\n" +
                        "Swap expensive players for cheaper ones from the player database — only players no other manager has on his list; there is no auction. After this round you sign.");
                    GameLog.Line($"Koltuk {s} {club?.Name}: TAMAMLAMA — ulaşılabilir {o.Reachable}/{o.Target}, kaleci {o.GkHave + o.GkGot}/{o.GkTarget}, kasa {Money.Format(o.Cash)}");
                    continue;
                }
                st.Phase = DraftPhase.Scouting;
                DraftNote(s, InboxKind.Transfer, $"Draft: round {round} — add more players",
                    $"Your list is open again. **{st.Confirmed.Count} players** from the first round are confirmed (nobody else wanted them — keep or remove them as you like) and **{club.PlayerIds.Count}** are already in your squad from the auction. " +
                    $"Add more from the player database (players sold at auction are gone) or remove anyone, up to {c.DraftWishMax} on the list, at least {c.DraftWishMin} in total, and within your transfer budget.\n\n" +
                    "When every manager has submitted, players wanted by more than one club go to auction again and the list opens once more; a round with no contested players ends the draft and you sign. Submitting your list unchanged is fine.");
                GameLog.Line($"Koltuk {s} {club?.Name}: onaylı {st.Confirmed.Count}, kadro {club?.PlayerIds.Count}");
            }
        }

        /// <summary>Kurulum kapanışı (herkes kimlik + bütçe girdi): karşılama ve rapor mesajları, kuruluş draft'ı açılır (scout listeleri üretilir). Deterministik — ağda her uçta aynı komut sırasıyla çalışır.</summary>
        private void FinishSetup()
        {
            var c = GameConfig.Current; var settings = World.Settings;
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                var club = World.GetHumanClub(s);
                Post(s, InboxKind.Board, "Welcome", $"The board has appointed you as manager of **{club.Name}**. The season starts on **{settings.SeasonStart.ToString("d MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-GB"))}**.\n\n" +
                    $"Transfer budget **{Money.Format(club.Budget.Transfer)}** (draft fees and first-year wages) · staff budget **{Money.Format(club.Budget.Staff)}** a year (your coaches' and scouts' wages).", ClubCardKey(club));   // kulüp kartı (amblem); draft kapanışında gövde sezon başı özetiyle yenilenir (RewriteWelcome)
                if (!string.IsNullOrEmpty(SetupReport)) Post(s, InboxKind.System, "World setup report (log summary)", SetupReport);
            }
            DraftGenerator.Start(World, SeatOccupied, settings.Seed);
            OpenDraftLists();   // önce oyuncu draft'ı (takım kurulur), sonra personel adımı (EndPlayerDraft → OpenStaffStage)
            SetupComplete = true;
            GameLog.Event(World.Calendar.Today, "kurulum kapandı → draft açıldı");
            SetupCompleted?.Invoke();
        }

        /// <summary>Draft'ın liste adımı açılır (kurulum kapanışında; eski kayıtta personel adımı önce yapılmışsa herkes personelini gönderince): scout listesi mesajları.</summary>
        /// <summary>Oyuncu draft'ı bitti (herkes imzaladı): personel havuzu varsa ve personel henüz seçilmediyse personel adımı açılır (DraftStage.Staff), yoksa draft kapanır.</summary>
        private void EndPlayerDraft()
        {
            var d = World.Draft;
            if (StaffDraft.Enabled(World) && !d.AllStaffDone(SeatOccupied)) OpenStaffStage();
            else FinishDraft();
        }

        /// <summary>Personel adımı (oyuncu draft'ından sonra): her koltuğa listesi kurulur (Sim.StaffDraft.BuildLists; aynı kalite dağılımı), yönerge mesajı. Yıllık maaşlar toplamı personel
        /// bütçesine (Club.StaffBudget) sığmalıdır; menajer bu adımda transfer bütçesiyle arasında para kaydırabilir (SetBudgetCommand). Herkes gönderince draft kapanır (FinishDraft).</summary>
        private void OpenStaffStage()
        {
            var c = GameConfig.Current; var d = World.Draft;
            d.Stage = DraftStage.Staff;
            GameLog.Sub($"Personel adımı: her koltuğa {c.StaffListCoaches} genel koç + {c.StaffListGkCoaches} kaleci koçu + {c.StaffListFitnessCoaches} kondisyon koçu + {c.StaffListPhysios} fizyo + {c.StaffListScouts} scout (yıldız bantları ≥{string.Join("/≥", c.StaffBandMinStars ?? new double[0])}★/kalan; genel koç {string.Join("/", StaffDraft.BandTakes(c.StaffListCoaches))}, kaleci koçu {string.Join("/", StaffDraft.BandTakes(c.StaffListGkCoaches))}, scout {string.Join("/", StaffDraft.BandTakes(c.StaffListScouts))}); en çok {c.StaffCoachMax} koç, {c.StaffScoutMax} scout; yıllık maaşlar personel bütçesinden");
            StaffDraft.BuildLists(World, d, SeatOccupied, World.Settings.Seed);
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s] || d.Seats[s] == null) continue;
                var st = d.Seats[s];
                int nCoach = st.StaffList.Select(World.GetStaff).Count(x => x != null && x.IsCoach), nScout = st.StaffList.Count - nCoach;
                DraftNote(s, InboxKind.Board, "Draft: hire your coaches and scouts",
                    $"Your squad is complete — now build your backroom team on the **Staff page**: **{nCoach} coaches** (general, goalkeeping, fitness and physiotherapists) and **{nScout} scouts** are offering their services — every manager sees a list of the same quality. " +
                    $"Hire **{c.StaffCoachMin}–{c.StaffCoachMax} coaches** and **{c.StaffScoutMin}–{c.StaffScoutMax} scouts**; their yearly wages together must fit your **staff budget** (**{Money.Format(World.GetHumanClub(s).StaffBudget)}** a year — you can move money between it and your transfer budget on that page) and are paid monthly from the overall balance.\n\n" +
                    "Coaches drive training (attacking, defending, possession, technical, tactics), goalkeeping coaches the keepers, fitness coaches recovery and injury risk, physiotherapists how long injuries last; scouts decide how accurately you see players and how many can be watched at once. Submit your staff when you are done — the season opens when every manager has.", null);
            }
            GameLog.Event(World.Calendar.Today, "draft: personel adımı açıldı");
        }

        private void OpenDraftLists()
        {
            var c = GameConfig.Current;
            World.Draft.Stage = DraftStage.Lists;
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                var st = World.Draft.Seats[s];
                DraftNote(s, InboxKind.Scout, "Draft: the player database is open",
                    $"Every manager picks from the same **player database**. Build a list of **{c.DraftWishMin}–{c.DraftWishMax} players** with at least **{c.DraftMinGoalkeepers} goalkeepers**; the whole list (fees + first-year wages) must fit your transfer budget.\n\n" +
                    $"**{st?.Offered.Count ?? 0} players** are scouted — the same ones for everybody: their information is FULL, GOOD, FAIR or POOR and their price is exact. Everyone else is **NONE**: his attributes stay vague and his price is shown as a range — the lower end is what your budget counts, and where the bidding opens if he goes to auction.\n\n" +
                    $"Players on more than one manager's list go to auction. Your coaches and scouts are hired after the signings, within your staff budget ({Money.Format(World.GetHumanClub(s).StaffBudget)} a year).");
            }
            GameLog.Event(World.Calendar.Today, "draft: liste adımı açıldı");
        }

        /// <summary>Durum özeti (ağ eş-zamanlılık denetimi): gün, kasalar, kadrolar, draft evresi, kadro seçimleri — uçlar arasında farklıysa istemci anlık görüntü ister.</summary>
        /// <summary>Durum özeti bölümleri (ad, özet): ağda host her Apply ile yollar, istemci tutmayan bölümü günlüğe yazar (tek sayı neyin ayrıştığını söylemiyordu).
        /// Yapay zekâ kulüplerinin taktiği özete girmez (maç girdisi hazırlanırken — MatchInputs / AiTactics.Prepare — değişir; host ile istemci ayrı anlarda hazırlar).</summary>
        public static readonly string[] HashPartNames = { "calendar", "finance", "training", "squads", "tactics", "deals", "competitions", "draft", "seats", "kickoff" };

        public long[] StateHashParts()
        {
            unchecked
            {
                var parts = new long[HashPartNames.Length];
                for (int i = 0; i < parts.Length; i++) parts[i] = 1469598103934665603L;
                void Mix(int part, long v) { parts[part] = (parts[part] ^ v) * 1099511628211L; }
                Mix(0, World.Calendar.DayIndex); Mix(0, World.Calendar.Today.Ticks); Mix(0, World.InjuriesSeeded ? 1 : 0); Mix(0, SetupComplete ? 1 : 0); Mix(0, World.DevStartMonth);
                if (World.AiLeagueMean != null && World.AiLeagueSd != null) { foreach (var v in World.AiLeagueMean) Mix(4, (long)Math.Round(v * 10000)); foreach (var v in World.AiLeagueSd) Mix(4, (long)Math.Round(v * 10000)); }   // yapay zekâ stil ölçüsü
                foreach (var c in World.Clubs.Where(x => x.InSuperLig).OrderBy(x => x.Id))
                {
                    Mix(1, c.Id); Mix(1, c.TransferBudget); Mix(1, c.StaffBudget); Mix(1, c.Balance); Mix(1, c.Loan); Mix(1, c.StaffIds.Count); foreach (var sid in c.StaffIds) { Mix(1, sid); var hst = World.GetStaff(sid); if (hst != null) { Mix(1, hst.Wage); Mix(1, hst.ContractUntil); } } Mix(1, c.Loans.Count); foreach (var ln in c.Loans) { Mix(1, ln.Id); Mix(1, ln.Outstanding); Mix(1, ln.TermMonths); } Mix(1, c.Ledger.Count);
                    { long bh = 0; foreach (var ch in c.BadgeId ?? "") bh = bh * 31 + ch; Mix(1, bh); }
                    Mix(1, (int)c.HomeKit * 4 + (int)c.AwayKit);   // formalar (dört seçenek)
                    foreach (var spl in c.SetPieceTakers) { Mix(1, spl.Count); foreach (var id in spl) Mix(1, id); }   // duran top listeleri
                    { long sh = 0; foreach (var id in c.ShortlistIds) sh += id * 17L; Mix(1, sh); }
                    if (c.Stadium != null) foreach (var sec in c.Stadium.Sections) Mix(1, sec.Price);
                    foreach (var (day, am, pm) in c.Training.Entries) { Mix(2, day); Mix(2, (int)am * 7 + (int)pm); }
                    foreach (var tlv in c.TrainingLevels ?? TeamTraining.Neutral) Mix(2, (long)Math.Round(tlv * 1000));   // antrenman seviyeleri (karar): maç girdisidir (TeamTraining.EffectOf) — bir kopyada ayrışırsa o gün yeniden eşitlemeyle düzelir, yanlış maç izlenmez; kurulmamış (null) = nötr
                    Mix(3, c.PlayerIds.Count); Mix(3, c.YouthPlayerIds.Count);
                    if (!c.IsHuman) foreach (var sfv in c.AiStyleFam) Mix(4, (long)Math.Round(sfv * 10));   // yapay zekâ kulübünün stil aşinalıkları (haftalık çalışmayla değişir; maç hazırlığı yalnız okur)
                    long ids = 0; foreach (var id in c.PlayerIds) ids += id * 31L; Mix(3, ids);
                    { long at = 0, vs = 0; foreach (var id in c.PlayerIds.Concat(c.YouthPlayerIds)) { var dp = World.GetPlayer(id); if (dp == null) continue; for (int k = 0; k < Attributes.Count; k++) at += dp.Attributes[(Attr)k] * (k + 1L); vs += dp.Value / 1000 + dp.ValueOvr + dp.Age * 7L; } Mix(3, at); Mix(3, vs); }   // nitelikler, değer ve yaş (gelişim ve yaşlanma — Sim.Development)
                    {   // OYUNCULARIN MAÇ DURUMU (karar): motorun okuduğu günlük değerler — kondisyon, maç formu, moral, form yıldızı, sakatlık — özettedir; bir kopyada ayrışırsa o gün yeniden eşitlenir
                        long pst = 0;
                        foreach (var id in c.PlayerIds.Concat(c.YouthPlayerIds))
                        {
                            var sp = World.GetPlayer(id); if (sp == null) continue;
                            long one = sp.Condition * 3L + sp.Sharpness * 5L + sp.MoralePts * 7L + sp.FormStar * 11L + (sp.Injury != null ? 13L + sp.Injury.TotalDays * 17L + (long)Math.Round(sp.Injury.Progress * 100) * 19L : 0);
                            Mix(3, id); Mix(3, sp.SquadWorkDay);
                        Mix(3, sp.SquadWorkDays | (sp.SquadAttended << 16));
                        if (!c.IsHuman)
                        {
                            Mix(3, sp.FocusAttr.HasValue ? (int)sp.FocusAttr.Value : -1);
                            Mix(3, (long)(sp.FocusProgress * 100));
                            Mix(3, sp.LearningPosition.HasValue ? (int)sp.LearningPosition.Value : -1);
                            Mix(3, (long)(sp.LearningProgress * 100));
                        }
                        pst += one * (id % 1009 + 1);
                        }
                        Mix(3, pst);
                    }
                    { long bk = 0; foreach (var id in c.PlayerIds.Concat(c.YouthPlayerIds)) { var bpl = World.GetPlayer(id); if (bpl != null && bpl.BackFromInjury) bk += id * 13L + 1; } if (bk != 0) Mix(3, bk); }   // sakatlıktan dönüş işaretleri (maç motoru okur)
                    if (c.IsHuman)
                    {
                        foreach (var id in c.PlayerIds.Concat(c.YouthPlayerIds)) { var pl = World.GetPlayer(id); if (pl?.LearningPosition != null) { Mix(3, id); Mix(3, (int)pl.LearningPosition.Value); Mix(3, (long)(pl.LearningProgress * 100)); } if (pl?.FocusAttr != null) { Mix(3, id); Mix(3, (int)pl.FocusAttr.Value); Mix(3, (long)(pl.FocusProgress * 100)); Mix(3, pl.Attributes[pl.FocusAttr.Value]); } if (pl != null) { long pr = 0; foreach (var kv in pl.PositionRatings) pr += ((int)kv.Key + 1) * 23L * kv.Value; Mix(3, pr); } if (pl?.Injury != null) { Mix(3, id); Mix(3, (int)pl.Injury.Severity); Mix(3, pl.Injury.TotalDays); Mix(3, pl.Injury.Start.Ticks); Mix(3, pl.Injury.Salt); Mix(3, pl.Injury.InjectionUsed ? 1 : 0); } }
                        foreach (var id in c.PlayerIds.Concat(c.YouthPlayerIds)) { var pl = World.GetPlayer(id); if (pl != null && (pl.ListTalkKind != 0 || pl.ListUpset)) { Mix(3, id); Mix(3, pl.ListTalkKind * 100000L + pl.ListTalkDay); Mix(3, (long)Math.Round(pl.ListUpsetDrop * 100)); Mix(3, (long)Math.Round(pl.ListUpsetDays * 100)); }
                                                                                    if (pl != null && (pl.PlayTalkDay != 0 || pl.PlayTalkFrom != 0 || pl.PlayTalkTries != 0 || pl.PlayUpset || pl.Promised)) { Mix(3, id); Mix(3, pl.PlayTalkDay); Mix(3, pl.PlayTalkFrom * 100L + pl.PlayTalkTries); Mix(3, (long)Math.Round(pl.PlayUpsetDrop * 100)); Mix(3, (long)Math.Round(pl.PlayUpsetStep * 100)); Mix(3, pl.PromiseLeft * 100L + pl.PromiseNeed); }
                                                                                    if (pl != null && (pl.FormStar != 0 || pl.FormRated != 0)) { Mix(3, id); Mix(3, pl.FormStar * 100L + pl.FormRated); }
                                                                                    if (pl != null && (pl.RegTalkDay != 0 || pl.RegPromised || pl.RegUpset)) { Mix(3, id); Mix(3, pl.RegTalkDay * 10L + pl.RegPromiseCloses); Mix(3, (long)Math.Round(pl.RegUpsetDrop * 100)); Mix(3, (long)Math.Round(pl.RegUpsetDays * 100)); } }   // kayıt konuşması, sözü, küskünlüğü   // liste ve oynama süresi konuşmaları, küskünlükler, söz; form yıldızı
                        { long rs = 0; foreach (var id in c.PlayerIds) { var rpl = World.GetPlayer(id); if (rpl != null && rpl.RestUntilDay >= World.Calendar.DayIndex) rs += id * 31L + rpl.RestUntilDay; } if (rs != 0) Mix(3, rs); }   // oyuncu başına dinlenme (süren)
                        if (c.ScoutReports.Count > 0) { long sr = 0; foreach (var kv in c.ScoutReports) sr += kv.Key * 7L + kv.Value; Mix(3, c.ScoutReports.Count); Mix(3, sr); }
                        if (c.ScoutFactors.Count > 0) { long sf = 0; foreach (var kv in c.ScoutFactors) sf += kv.Key * 11L + BitConverter.DoubleToInt64Bits(kv.Value) % 1000003L; Mix(3, c.ScoutFactors.Count); Mix(3, sf); }   // bir haftalık görevlerin vardığı yer   // scout raporları (kulübün bildiği düzeyler; sıra bağımsız toplam)
                        if (c.ScoutViews.Count > 0) { long sv = 0; foreach (var kv in c.ScoutViews) sv += kv.Key * 17L + kv.Value.ScoutId * 3L + kv.Value.Ability * 101L + kv.Value.Potential; Mix(3, c.ScoutViews.Count); Mix(3, sv); }   // scout görüşleri (oyuncuya son rapor veren scout)
                        { long sa = 0; foreach (var a in c.ScoutAssignments) sa += a.PlayerId * 5L + a.ScoutId; if (sa != 0) Mix(3, sa); }   // süren görevler ve scoutları
                        if (c.CoachJobsSet) { long cjh = 1; foreach (var kv in c.CoachJobs) cjh += kv.Key * 131L + kv.Value * 7919L; Mix(3, cjh); }   // koç işleri (sıradan bağımsız toplam)
                        { long sj = c.OppositionScoutId * 7L + c.ScoutSearchSeq * 3L + (c.ScoutDefaultsDone ? 1 : 0); foreach (var s in c.ScoutSearches) sj += s.Id * 101L + s.ScoutId * 13L + s.WeeksDone * 7L + s.Found.Count; if (sj != 0) Mix(3, sj); }   // scout işleri: rakip analizi, talimatlı aramalar
                        if (c.ScoutStamps.Count > 0) { long ss = 0; foreach (var kv in c.ScoutStamps) ss += kv.Key * 13L + kv.Value.Date.Ticks / TimeSpan.TicksPerDay * 3L + (kv.Value.Decay == DateTime.MaxValue ? 7L : kv.Value.Decay.Ticks / TimeSpan.TicksPerDay) + kv.Value.Drops * 1009L; Mix(3, c.ScoutStamps.Count); Mix(3, ss); }   // scout raporlarının tarihi ve eskimesi
                        if (c.KnownPlayerIds.Count > 0) { long kn = 0; foreach (var id in c.KnownPlayerIds) kn += id; Mix(3, c.KnownPlayerIds.Count); Mix(3, kn); }   // tam bilinen oyuncular (imza, tam görev, scout raporu)
                        foreach (var fa in TacticFamiliarity.Areas) foreach (var fv in c.Familiarity.Values(fa)) Mix(4, (long)Math.Round(fv * 100));
                        foreach (var cf in c.Familiarity.Customs) { long nh = cf.Mask; foreach (var ch in cf.Name) nh = nh * 31 + ch; Mix(4, nh); }   // kayıtlı özel dizilişler (yerler + ad)   // kulübün taktik aşinalığı (diziliş / stil / mentalite değerleri)
                        foreach (var (pd, ph, pw) in c.Training.PlanEntries) { Mix(4, pd * 2 + ph); foreach (var wk in pw) Mix(4, (wk.Form + 1) * 10000L + (wk.Style + 1) * 100 + (wk.Ment + 1)); }   // Tactical seanslarının çalışmaları
                        foreach (var pair in c.Familiarity.RolePractice) { Mix(4, pair.Key); Mix(4, pair.Value); }
                Mix(4, c.ActiveTactic); foreach (var t in c.Tactics) { Mix(4, (int)t.Style); Mix(4, (int)t.Mentality); foreach (int i in t.Roles.Selected()) Mix(4, i * 256 + t.Roles[i]); Mix(4, t.Lineup?.Slots.Count ?? -1); if (t.Lineup != null) { long ls = 0; foreach (var kv in t.Lineup.Slots) ls += kv.Key * 131L + Lineup.Order(kv.Value); foreach (var vc in t.Lineup.Vacant) ls += 7919L * (Lineup.Order(vc) + 1); Mix(4, ls); } }
                    }
                }
                foreach (var dl in World.Deals) { Mix(5, dl.PlayerId); Mix(5, dl.Seat); Mix(5, (int)dl.Status); Mix(5, dl.Fee); Mix(5, dl.Wage); Mix(5, dl.Talks?.Round ?? -1); Mix(5, dl.Talks?.Mood ?? -1); Mix(5, dl.Talks?.WageAsk ?? -1); Mix(5, dl.AgentAsk); Mix(5, dl.AgentDrops); Mix(5, dl.YearsAsk); Mix(5, dl.YearsPush); Mix(5, dl.YearsDrops); Mix(5, dl.Chosen ? 1 : 0); foreach (var co in new[] { dl.Offer, dl.Counter, dl.Agreed }) { Mix(5, co?.Wage ?? -1); Mix(5, co?.Years ?? -1); Mix(5, co?.SigningFee ?? -1); Mix(5, co?.AgentFee ?? -1); if (co != null) foreach (var ci in co.Items) { Mix(5, (int)ci.Kind); Mix(5, ci.Amount); Mix(5, ci.N); } } }
                Mix(5, World.AcademyCount); Mix(5, World.TemplateCount);   // U18 listesinde bekleyen genç sayısı; genç kalıbı sayısı
                { long ab = 0; foreach (var cl in World.Clubs) if (!cl.IsHuman) ab += cl.AiBudget / 100_000 * (cl.Id % 97 + 1) + cl.AiBuysLeft * 7L + cl.AiWindow % 13; Mix(5, ab); Mix(5, World.AiTransfers.Count); Mix(5, World.AiMoves.Count); }   // yapay zekâ kulüplerinin sanal bütçesi, alım hakkı, transferleri
                Mix(5, World.RetiredCount); foreach (var pl in World.Players) if (pl.Retiring) Mix(5, pl.Id);   // emeklilik: bırakanların sayısı ve açıklayanlar
                foreach (var pl in World.Players) if (pl.Clauses.Count > 0) { Mix(5, pl.Id); foreach (var ci in pl.Clauses) { Mix(5, (int)ci.Kind); Mix(5, ci.Amount); Mix(5, ci.N); Mix(5, ci.Count); } }   // imzalanmış sözleşmelerin primleri ve maddeleri
                foreach (var b in World.Bids) { Mix(5, b.Id); Mix(5, b.PlayerId); Mix(5, (int)b.Status); Mix(5, b.Round); Mix(5, b.Offer?.Fee ?? -1); Mix(5, b.Offer?.Items.Count ?? -1); Mix(5, b.Counter?.Fee ?? -1); Mix(5, b.Ask); Mix(5, b.Draw); Mix(5, b.DrawBase); Mix(5, b.Talked ? 1 : 0); Mix(5, b.TalksOn?.Ticks ?? -1); }
                foreach (var b in World.LoanBids) { Mix(5, b.Id); Mix(5, b.PlayerId); Mix(5, (int)b.Status); Mix(5, b.Round); Mix(5, b.Offer?.PlayingFee ?? -1); Mix(5, b.Offer?.PlayingWagePct ?? -1); Mix(5, b.Counter?.PlayingFee ?? -1); Mix(5, b.Ask); Mix(5, b.Talked ? 1 : 0); }
                foreach (var l in World.Loans) { Mix(5, l.Id); Mix(5, l.PlayerId); Mix(5, (int)l.Status); Mix(5, l.Matches); Mix(5, l.Apps); Mix(5, l.Missed); Mix(5, l.Ends.Ticks); }
                foreach (var o in World.Obligations) { Mix(5, o.Id); Mix(5, (int)o.Kind); Mix(5, o.Amount); Mix(5, o.Count); Mix(5, o.MonthsLeft); Mix(5, o.Done ? 1 : 0); }
                foreach (var comp in World.EuroCompetitions)
                {
                    Mix(6, (int)comp.Stage); Mix(6, comp.League.Count(m => m.Played)); Mix(6, comp.Rounds.Count); foreach (var id in comp.ClubIds) Mix(6, id);
                }
                if (World.FaCup != null) { Mix(6, (int)World.FaCup.Stage); Mix(6, World.FaCup.Rounds.Count); Mix(6, World.FaCup.AllMatches.Count(m => m.Played)); }
                if (World.LeagueCup != null) { var lc = World.LeagueCup; Mix(6, (int)lc.Stage); Mix(6, lc.Rounds.Count); Mix(6, lc.ClubIds.Count); Mix(6, lc.WinnerId ?? -1); foreach (var lm in lc.AllMatches) { Mix(6, lm.HomeClubId * 131 + lm.AwayClubId); Mix(6, lm.Played ? lm.HomeGoals * 3 + lm.AwayGoals + 1 : 0); } }
                if (World.CommunityShield != null) { var sh = World.CommunityShield; Mix(6, sh.Tie.LowId * 131 + sh.Tie.HighId); Mix(6, sh.WinnerId ?? -1); Mix(6, sh.Tie.First.Played ? sh.Tie.First.HomeGoals * 3 + sh.Tie.First.AwayGoals + 1 : 0); }
                if (World.ChampionshipPlayoff != null) { var po = World.ChampionshipPlayoff; Mix(6, (int)po.Stage); Mix(6, po.WinnerId ?? -1); foreach (var pm in po.AllMatches) { Mix(6, pm.HomeClubId * 131 + pm.AwayClubId); Mix(6, pm.Played ? pm.HomeGoals * 3 + pm.AwayGoals + 1 : 0); } }
                Mix(6, World.Fixture.Matches.Count(m => m.Played)); Mix(6, World.Fixture.Matches.Sum(m => m.HomeGoals * 3 + m.AwayGoals)); Mix(6, World.MatchCommands.Count); Mix(6, World.Fixture.Matches.Sum(m => (long)m.Attendance)); Mix(6, World.Fixture.Matches.Sum(m => m.HomeBonus + m.AwayBonus));
                foreach (var mc in World.MatchCommands) { Mix(6, mc.Chain); Mix(6, mc.ClubId); Mix(6, mc.Kind); Mix(6, mc.A); Mix(6, mc.B); }
                foreach (var hc in World.Clubs.Where(x => x.IsHuman)) { Mix(6, hc.SuccessSeasons.Count); foreach (var sp in hc.SuccessSeasons) Mix(6, sp); }   // menajer başarı sıralaması: biten sezonların puanı
                Mix(6, World.Leagues.Count); foreach (var lg in World.Leagues) { int lp = 0, lgs = 0; foreach (var lm in lg.Fixture.Matches) if (lm.Played) { lp++; lgs += lm.HomeGoals * 3 + lm.AwayGoals; } int lids = 0; foreach (int lid in lg.ClubIds) lids = unchecked(lids * 31 + lid); Mix(6, lg.ClubIds.Count); Mix(6, lids); Mix(6, (int)lg.Day); Mix(6, lg.Fixture.Matches.Count); Mix(6, lp); Mix(6, lgs); }   // arka plan ligleri (tasarım §2.11): kulüpleri (çıkma ve düşmeyle değişir), günü, maçları
                Mix(6, World.Friendlies.Count); foreach (var f in World.Friendlies) { Mix(6, f.Date.Ticks); Mix(6, f.HomeClubId * 131 + f.AwayClubId); }
                Mix(6, World.History.Count); foreach (var ar in World.History) { Mix(6, ar.Season); Mix(6, ar.WinnerOf(CompetitionKind.SuperLig) ?? -1); Mix(6, ar.Fixture.Matches.Count); Mix(6, ar.Players.Count); Mix(6, ar.Leagues.Count); foreach (var als in ar.Leagues) { Mix(6, als.ChampionId ?? -1); Mix(6, als.PromotedIds.Count * 64 + als.RelegatedIds.Count); } }   // biten sezonların arşivi (tasarım §2.10): arka plan liglerinin şampiyonları ve hareketleri de
                var d = World.Draft;
                if (d != null)
                {
                    Mix(7, (int)d.Stage); Mix(7, d.ListRound); Mix(7, d.AuctionIndex); Mix(7, d.AuctionTurnSeat); Mix(7, d.SoldPlayerIds.Count);
                    foreach (var st in d.Seats) { if (st == null) { Mix(7, -7); continue; } Mix(7, (int)st.Phase); Mix(7, st.Offered.Count); Mix(7, st.Wish.Count); Mix(7, st.Picks.Count); Mix(7, st.LoanDecided ? 1 : 0); Mix(7, st.NegotiationDone ? 1 : 0); Mix(7, st.StaffDone ? 1 : 0); Mix(7, st.StaffPicks.Count); foreach (var sid in st.StaffPicks.OrderBy(x => x)) Mix(7, sid); }
                    foreach (var a in d.Auction) { Mix(7, a.PlayerId); Mix(7, a.Bid); Mix(7, a.LeaderSeat); Mix(7, a.Closed ? 1 : 0); }
                }
                for (int s = 0; s < World.HumanSeats; s++) { Mix(8, _ready[s] ? 1 : 0); Mix(8, _matchReady[s] ? 1 : 0); Mix(8, SetupDone[s] ? 1 : 0); Mix(8, SeatAi[s] ? 1 : 0); Mix(8, OnHoliday(s) ? 1 : 0); Mix(8, Inbox[s].Count(m => m.Pending)); Mix(8, Inbox[s].Count(m => m.Answer == true)); }
                Mix(9, _kickoffStamp);   // başlama vuruşu damgası: dondurulmuş maç girdilerinin özeti (0 = başlama vuruşu olmadı)
                return parts;
            }
        }

        public long StateHash()
        {
            unchecked { long h = 1469598103934665603L; foreach (var p in StateHashParts()) h = (h ^ p) * 1099511628211L; return h; }
        }

        /// <summary>Taktik yuvası hamlesi: yuva seçimi (kadro tektir — ayrılınan yuvanın ilk 11'i ve yedekleri kurulu öteki yuvalara taşınır; kurulmamış yuva boş kalır, ilk kadro hamlesi kurar), stil, mentalite. Aşinalığı DEĞİŞTİRMEZ: yuvanın aşinalığı
        /// kulübün o diziliş / stil / mentalitedeki değerlerinden okunur (Club.Familiarity.Of) — seçenekleri gezmek hiçbir değeri silmez.</summary>
        private CommandResult TacticMove(int seat, TacticCommand c)
        {
            var club = World.GetHumanClub(seat);
            if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
            if (c.Slot < 0 || c.Slot >= club.Tactics.Length) return CommandResult.Fail("unknown tactic slot");
            var t = club.Tactics[c.Slot];
            switch (c.Op)
            {
                case TacticOp.Select:
                    // KADRO TEKTİR (karar): ayrılınan yuvanın ilk 11'i ve yedekleri kurulu öteki yuvalara taşınır — her yuva kendi şeklini ve oyuncuların o şekildeki yerlerini korur, yeni gelen en uygun
                    // boş yere oturur (Lineup.TakeSquad). Taktik değişince oyuncu değişmez.
                    if (c.Slot != club.ActiveTactic && club.Lineup != null)
                    {
                        var squad = club.Lineup;
                        for (int k = 0; k < club.Tactics.Length; k++) if (k != club.ActiveTactic) club.Tactics[k].Lineup?.TakeSquad(World, squad);
                    }
                    club.ActiveTactic = c.Slot;   // kurulmamış yuva ("+") boş kalır: diziliş seçilince (ya da AUTO PICK / oyuncu sürükleme) kurulur
                    break;
                case TacticOp.SetStyle:
                    if (!Sim.Tactic.TryParseStyle(c.Style, out var st)) return CommandResult.Fail("unknown style");
                    t.Style = st;
                    break;
                case TacticOp.SetMentality:
                    if (!Sim.Tactic.TryParseMentality(c.Mentality, out var m)) return CommandResult.Fail("unknown mentality");
                    // Canlı maçtaki ApplyTactic gibi talimatları koru. Standard da bir menajer seçimidir.
                    t.Mentality = m;
                    break;
                case TacticOp.SetRole:
                    if (!t.Roles.Set(c.Instr, c.Level)) return CommandResult.Fail("Invalid role or duty for this position");
                    break;
                case TacticOp.SetInstruction:
                    if (c.Instr < 0 || c.Instr >= Sim.Tactic.InstructionCount) return CommandResult.Fail("unknown instruction");
                    t.Set((Sim.Instruction)c.Instr, c.Level);   // talimat aşinalığı etkilemez
                    break;
            }
            GameLog.Event(World.Calendar.Today, $"taktik ({club.Name}): yuva {c.Slot + 1} {t.StyleName} / {t.MentalityName} / {t.Lineup?.FormationName ?? "-"}, aşinalık {club.Familiarity.Of(t):0}{(club.ActiveTactic == c.Slot ? " (etkin)" : "")}");
            return CommandResult.Success();
        }

        /// <summary>Kadro/diziliş hamlesi (Tactics): kulübün Lineup'ı yoksa kurulur (kurulu başka yuva varsa onun kadrosuyla); Swap/MoveTo/Drop yalnızca kendi oyuncularıyla; yedekler yeniden numaralanır. Diziliş değişince ilk 11 değişmez (oyuncular yeni şekle oturur); yuvanın aşinalığı yeni dizilişin değeriyle okunur (Club.Familiarity.Of); hiçbir değer değişmez.</summary>
        private CommandResult LineupMove(int seat, LineupCommand c)
        {
            var club = World.GetHumanClub(seat);
            if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
            if (club.PlayerIds.Count == 0) return CommandResult.Fail("Your squad is empty");
            if (club.Lineup == null)
            {   // kurulmamış yuva ("+"): ilk hamle kurar; boş geri alma ("+"a dönüş) bir şey yapmaz. KADRO TEKTİR (karar): kurulu başka yuva varsa yeni yuva onun ilk 11'i ve yedekleriyle kurulur
                // (yuva değişirken kurulu yuvaların kadrosu eşitlenir — TacticMove) — diziliş seçildiyse oyuncular aşağıda o şekle oturur, öteki hamleler kopyanın üstüne işler. Kurulu yuva yoksa ya da hamle
                // AUTO PICK ise en güçlü kadro seçilir (diziliş seçilince o dizilişle, öteki hamlelerde en güçlü dizilişle).
                if (c.Op == LineupOp.Restore && string.IsNullOrEmpty(c.Slot)) return CommandResult.Success();
                var newSlots = c.Op == LineupOp.SetFormation ? club.Familiarity.CustomSlots(c.Formation) : null;   // kulübün kayıtlı özel dizilişi (adıyla)
                if (c.Op == LineupOp.SetFormation && newSlots == null && !Sim.Lineup.Formations.Any(f => f.name == c.Formation)) return CommandResult.Fail("unknown formation");
                var seed = c.Op == LineupOp.AutoPick ? null : club.Tactics.Select(x => x.Lineup).FirstOrDefault(x => x != null);
                if (seed != null) club.Lineup = seed.Copy();
                else { var nm = NextMatch(club.Id); club.Lineup = Sim.Lineup.AutoPick(World, club, c.Op == LineupOp.SetFormation && newSlots == null ? c.Formation : null, comp: nm?.Competition, customSlots: newSlots, oppClubId: nm == null ? 0 : nm.HomeClubId == club.Id ? nm.AwayClubId : nm.HomeClubId); }
            }
            var lu = club.Lineup;
            bool Mine(int id) => club.PlayerIds.Contains(id);
            switch (c.Op)
            {
                case LineupOp.AutoPick:
                {
                    // dizilişi korur: hazır diziliş adıyla, kulübün kayıtlı özel dizilişi yerleriyle (kayıtsız özel şekil varsayılan dizilişe döner)
                    string af = c.Formation; string[] aSlots = null;
                    if (string.IsNullOrEmpty(af)) { int ci = club.Familiarity.IndexOf(lu); if (ci >= Sim.Lineup.Formations.Length) aSlots = club.Familiarity.Customs[ci - Sim.Lineup.Formations.Length].Slots; else af = Sim.Lineup.Formations.Any(f => f.name == lu.FormationName) ? lu.FormationName : null; }
                    else aSlots = club.Familiarity.CustomSlots(af);
                    { var nm = NextMatch(club.Id); club.Lineup = Sim.Lineup.AutoPick(World, club, aSlots != null ? null : af, comp: nm?.Competition, customSlots: aSlots, oppClubId: nm == null ? 0 : nm.HomeClubId == club.Id ? nm.AwayClubId : nm.HomeClubId); }   // sıradaki maçın yarışmasına uygun (kayıtlı ya da muaf) oyuncular
                    break;
                }
                case LineupOp.SetFormation:
                {
                    var cs = club.Familiarity.CustomSlots(c.Formation);   // ilk 11 ve yedekler aynı kalır; oyuncular yeni şeklin en uygun yerlerine kayar (Lineup.SetFormation)
                    if (cs != null) { lu.SetFormation(World, cs); break; }
                    if (!Sim.Lineup.Formations.Any(f => f.name == c.Formation)) return CommandResult.Fail("unknown formation");
                    lu.SetFormation(World, c.Formation);
                    break;
                }
                case LineupOp.Swap:
                    if (!Mine(c.PlayerId) || !Mine(c.OtherId)) return CommandResult.Fail("not your player");
                    lu.Swap(c.PlayerId, c.OtherId); lu.RenumberBench();
                    break;
                case LineupOp.MoveTo:
                    if (!Mine(c.PlayerId)) return CommandResult.Fail("not your player");
                    var err = lu.MoveTo(c.PlayerId, c.Slot); if (err != null) return CommandResult.Fail(err);
                    lu.RenumberBench();
                    break;
                case LineupOp.Drop:
                    if (!Mine(c.PlayerId)) return CommandResult.Fail("not your player");
                    lu.Drop(c.PlayerId); lu.RenumberBench();
                    break;
                case LineupOp.Restore:
                {   // UNDO: kadro verilen hale döner — yalnız kendi oyuncuları, geçerli yer kodları (saha / S1…S12), her yer ve her oyuncu bir kez, en çok 11 + 9; "v:yer" dizilişin boş yeridir (Lineup.Vacant)
                    var map = new Dictionary<int, string>(); var codes = new HashSet<string>(); var vac = new List<string>();
                    foreach (var part in (c.Slot ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        int k = part.IndexOf(':');
                        if (k == 1 && part[0] == 'v') { string vc = part.Substring(2); if (!Sim.Lineup.IsPitchCode(vc) || !codes.Add(vc)) return CommandResult.Fail("invalid line-up"); vac.Add(vc); continue; }
                        if (k <= 0 || !int.TryParse(part.Substring(0, k), out int id)) return CommandResult.Fail("invalid line-up");
                        string code = part.Substring(k + 1);
                        if (!Mine(id)) return CommandResult.Fail("That player is no longer in your squad");
                        if (!(Sim.Lineup.IsPitchCode(code) || Sim.Lineup.IsBenchCode(code)) || map.ContainsKey(id) || !codes.Add(code)) return CommandResult.Fail("invalid line-up");
                        map[id] = code;
                    }
                    if (map.Values.Count(Sim.Lineup.IsPitchCode) + vac.Count > 11 || map.Values.Count(Sim.Lineup.IsBenchCode) > Sim.Lineup.BenchSize) return CommandResult.Fail("invalid line-up");
                    if (map.Count == 0) { club.Lineup = null; return CommandResult.Success(); }   // UNDO yuvanın kurulmadan önceki haline: yeniden "+" (kurulmamış)
                    lu.SetAll(map, vac); lu.RenumberBench();
                    break;
                }
            }
            GameLog.Event(World.Calendar.Today, $"kadro ({club.Name}): diziliş {club.Lineup.FormationName}, ilk 11 {club.Lineup.StarterCount}, yedek {club.Lineup.BenchCount}" +
                                                (club.Lineup.Problems(World).Count > 0 ? "; uyarı: " + string.Join(", ", club.Lineup.Problems(World)) : ""));
            return CommandResult.Success();
        }

        private CommandResult DraftToggle(int seat, int playerId)
        {
            var c = GameConfig.Current; var st = World.Draft.Seats[seat];
            if (!World.Draft.Active || st == null) return CommandResult.Fail("draft açık değil");
            if (st.Submitted) return CommandResult.Fail("liste gönderildi, değiştirilemez");
            var p = World.GetPlayer(playerId);
            if (p == null) return CommandResult.Fail("oyuncu yok");
            var club = World.GetHumanClub(seat);
            string who = $"{p.Name} ({p.Position} {p.Ovr}, {p.Age}, bant {DraftGenerator.Band(p)}, {Knowledge.PublicLabel(World, p)}, {Money.Format(p.Value)} + {Money.Format(p.Wage)}/yıl)";
            CommandResult Refuse(string why) { GameLog.Event(World.Calendar.Today, $"draft istek ({club?.Name}): {who} → REDDEDİLDİ: {why}"); return CommandResult.Fail(why); }
            if (st.Wish.Remove(playerId))
            {
                bool wasPre = st.PrePicks.Remove(playerId);
                GameLog.Event(World.Calendar.Today, $"draft istek ({club?.Name}): − {who}{(wasPre ? " [liste dışı]" : st.Confirmed.Contains(playerId) ? " [önceki turdan onaylıydı]" : "")} → liste {st.Wish.Count}");
                return CommandResult.Success("removed");
            }
            if (st.Wish.Count >= c.DraftWishMax) return Refuse($"Your list is full ({c.DraftWishMax})");
            if (!World.InDraftScope(p)) return Refuse($"{p.Name} is not in the draft — he can be signed once the season starts.");   // havuz kulübünün oyuncusu: yalnız sezon içi
            if (!DraftAvailable(playerId)) return Refuse(World.Draft.SoldPlayerIds.Contains(playerId) ? "sold at auction" : "already at a human club");
            if (DraftGenerator.StarLocked(World, p)) return Refuse($"{p.Name} is a superstar — not available in your first season.");
            if (st.Phase == DraftPhase.PrePicks)
            {
                if (st.PrePicks.Count >= c.DraftPrePicks) return Refuse($"You can pick at most {c.DraftPrePicks} players before your scouts report");
                long cost = OwnPickCost(st) + (p.ClubId.HasValue ? p.Value : 0) + p.Wage;   // ön seçimler bütçeye sığmalı: çekişmesiz kalanlar hemen bu fiyattan imzalanır (serbest oyuncu bonservissiz)
                if (club != null && cost > DraftSpendable(seat)) return Refuse($"Your own picks must fit your transfer budget: {Money.Format(cost)} with him, budget {Money.Format(DraftSpendable(seat))}");
                st.Wish.Add(playerId); st.PrePicks.Add(playerId);
                GameLog.Event(World.Calendar.Today, $"draft istek ({club?.Name}): + {who} [ön seçim {st.PrePicks.Count}/{c.DraftPrePicks}] → liste {st.Wish.Count}");
                return CommandResult.Success("added (own pick)");
            }
            if (DraftCompletionRound && ClaimedByOther(seat, playerId)) return Refuse("In the completion round you can only add players no other manager has on his list (there is no auction)");
            if (!st.IsOffered(playerId))
            {   // LİSTE DIŞI (karar): arayarak bulunan oyuncu da eklenir, sayı sınırı yok — bu menajere NONE görünür, değeri aralıktır; bütçede aralığın alt sınırı sayılır (DraftFee)
                st.Wish.Add(playerId); st.PrePicks.Add(playerId);
                GameLog.Event(World.Calendar.Today, $"draft istek ({club?.Name}): + {who} [liste dışı; bütçede {Money.Format(DraftFee(seat, p))}] → liste {st.Wish.Count}");
                return CommandResult.Success("added (not scouted)");
            }
            st.Wish.Add(playerId);
            GameLog.Event(World.Calendar.Today, $"draft istek ({club?.Name}): + {who} → liste {st.Wish.Count}");
            return CommandResult.Success("added");
        }

        /// <summary>OFFLINE HAZIRLIK LİSTESİNİ YÜKLE (DraftImportCommand; tasarım §7.10): istek listesindeki oyuncular sırayla, DraftToggle'ın ekleme kurallarıyla eklenir — zaten listedeki ve
        /// yinelenen atlanır (çıkarılmaz), alınamayan (liste dolu, satılmış, süper yıldız, kapsam dışı…) sayılır ve geçilir; kısa listedekiler kısa listeye girer (emekli ve kendi oyuncum hariç).
        /// Liste adımı açık ve liste gönderilmemiş olmalı. Yanıt: "Prep list loaded — 27 players, 2 skipped · shortlist 6".</summary>
        private CommandResult DraftImport(int seat, DraftImportCommand di)
        {
            var d = World.Draft; var st = d.Seats[seat]; var hc = World.GetHumanClub(seat);
            if (!d.Active || d.Resolved || st == null || hc == null) return CommandResult.Fail("The draft is not open");
            if (d.Stage != DraftStage.Lists) return CommandResult.Fail("The draft list is not open");
            if (st.Submitted) return CommandResult.Fail("Your list is already submitted");
            int added = 0, skipped = 0, shortlisted = 0;
            var seen = new HashSet<int>();
            foreach (int id in di.Wish ?? new int[0])
            {
                if (!seen.Add(id) || st.InWish(id)) continue;
                if (DraftToggle(seat, id).Ok && st.InWish(id)) added++; else skipped++;
            }
            foreach (int id in di.Shortlist ?? new int[0])
            {
                var p = World.GetPlayer(id);
                if (p == null || p.Retired || p.ClubId == hc.Id) continue;
                if (hc.ShortlistIds.Add(id)) shortlisted++;
            }
            GameLog.Event(World.Calendar.Today, $"draft hazırlık listesi ({hc.Name}): {added} eklendi, {skipped} atlandı → liste {st.Wish.Count}; kısa listeye {shortlisted}");
            if (added + skipped + shortlisted == 0) return CommandResult.Success("Nothing to load");
            return CommandResult.Success($"Prep list loaded — {added} player{(added == 1 ? "" : "s")}" + (skipped > 0 ? $", {skipped} skipped" : "") + (shortlisted > 0 ? $" · shortlist {shortlisted}" : ""));
        }

        /// <summary>ÖN SEÇİM ADIMINDA KAYDEDİLMİŞ OYUN: ön seçimleri gönder → scout listesi üretilir. Yeni oyunda bu adım yoktur (draft scout listesiyle açılır); seçimler listede liste dışı oyuncu olarak kalır.</summary>
        private CommandResult DraftPicksSubmit(int seat)
        {
            var c = GameConfig.Current; var st = World.Draft.Seats[seat];
            if (!World.Draft.Active || st == null) return CommandResult.Fail("draft açık değil");
            if (st.Phase != DraftPhase.PrePicks) return CommandResult.Fail("ön seçim zaten gönderildi");
            var problem = DraftProblem(seat);
            if (problem != null) return CommandResult.Fail(problem);
            var club = World.GetHumanClub(seat);
            GameLog.Event(World.Calendar.Today, $"draft ön seçim ({club?.Name}): {st.PrePicks.Count} oyuncu, toplam {Money.Format(OwnPickCost(st))} (bütçe {Money.Format(club?.TransferBudget ?? 0)}) → scout listesi üretiliyor");
            st.Phase = DraftPhase.Scouting;
            DraftGenerator.Generate(World, seat, World.Settings.Seed);
            DraftNote(seat, InboxKind.Scout, "Draft: your scouting list is ready",
                $"Your scouts offer **{st.Offered.Count} players** (scouting budget {st.ScoutPct:0.#}%). Your {st.PrePicks.Count} own picks are already on your list" +
                (st.ReplacedInBandA > 0 ? $"; {st.ReplacedInBandA} of them would have been on the scouting list and were replaced by other players" : "") +
                $".\n\nComplete your list to **{c.DraftWishMin}–{c.DraftWishMax} players** with at least **{c.DraftMinGoalkeepers} goalkeepers**. The whole list (fees + first-year wages) must fit your transfer budget.");
            return CommandResult.Success();
        }

        private CommandResult DraftSubmit(int seat)
        {
            var st = World.Draft.Seats[seat];
            if (!World.Draft.Active || st == null) return CommandResult.Fail("draft açık değil");
            if (st.Phase == DraftPhase.PrePicks) return CommandResult.Fail("önce ön seçimler gönderilmeli");
            if (st.Submitted) return CommandResult.Fail("zaten gönderildi");
            var problem = DraftProblem(seat);
            if (problem != null) return CommandResult.Fail(problem);
            st.Phase = DraftPhase.Submitted;
            var club = World.GetHumanClub(seat);
            LogWishList(seat, st, club);
            if (World.Draft.AllSubmitted(SeatOccupied))
            {
                StartAuction();
            }
            return CommandResult.Success();
        }

        /// <summary>Günlük: gönderilen istek listesi — özet (bant / bilgi / kaleci / bütçe) + tablo (her oyuncu: mevki, OVR, bant, kamu bilgisi, değer, maaş, kulüp, kaynak).</summary>
        private void LogWishList(int seat, DraftSeatState st, Club club)
        {
            var d = World.Draft;
            var list = st.Wish.Select(World.GetPlayer).Where(p => p != null).ToList();
            long fees = list.Sum(p => DraftFee(seat, p)), wages = list.Sum(p => p.Wage);
            GameLog.Sub($"Koltuk {seat} {club?.Name} — istek listesi gönderildi (tur {d.ListRound})");
            GameLog.Line($"{list.Count} oyuncu: bant {DraftGenerator.BandSummary(list)}; kamu bilgisi {DraftGenerator.InfoSummary(World, list)}; kaleci {list.Count(p => p.IsGoalkeeper)}; " +
                         $"liste dışı {st.PrePicks.Count}, önceki turdan onaylı {list.Count(p => st.Confirmed.Contains(p.Id))}; Σ değer {Money.Format(fees)} + Σ maaş {Money.Format(wages)} = {Money.Format(fees + wages)} / harcanabilir {Money.Format(DraftSpendable(seat))} (kasa {Money.Format(club?.TransferBudget ?? 0)} − imzalananların maaşı {Money.Format(DraftSigned(seat).wages)})" +
                         (fees + wages > DraftSpendable(seat) ? $" (aşım {Money.Format(fees + wages - DraftSpendable(seat))} — imzada seçilir)" : ""));
            GameLog.Table(new[] { "#", "Oyuncu", "Mev", "Yaş", "OVR", "Bant", "Bilgi", "Değer", "Maaş", "Kulüp", "Kaynak" },
                list.OrderByDescending(p => p.Value).Select((p, i) => new[]
                {
                    (i + 1).ToString(), p.Name, p.Position.ToString(), p.Age.ToString(), p.Ovr.ToString(), DraftGenerator.Band(p), Knowledge.PublicLabel(World, p),
                    Money.Format(DraftFee(seat, p)), Money.Format(p.Wage), p.ClubId.HasValue ? World.GetClub(p.ClubId.Value)?.Name : "serbest",
                    st.PrePicks.Contains(p.Id) ? "liste dışı" : st.Confirmed.Contains(p.Id) ? $"onaylı (tur {d.ListRound - 1})" : "scout listesi"
                }), new[] { true, false, false, true, true, false, false, true, true, false, false });
        }

        // ---- Açık artırma (çakışan oyuncular; oyuncular tek tek, değere göre sırayla) ----
        /// <summary>Tüm listeler gelince: ≥ 2 listede olan oyuncular sıraya girer (değer ↓); yoksa doğrudan pazarlık evresi.</summary>
        private void StartAuction()
        {
            var d = World.Draft;
            d.Auction.Clear();
            var bySeat = new Dictionary<int, List<int>>();
            for (int s = 0; s < World.HumanSeats; s++)
                if (SeatOccupied[s] && d.Seats[s] != null)
                    foreach (var id in d.Seats[s].Wish) { if (!bySeat.TryGetValue(id, out var l)) bySeat[id] = l = new List<int>(); l.Add(s); }
            foreach (var kv in bySeat.Where(kv => kv.Value.Count >= 2).OrderByDescending(kv => World.GetPlayer(kv.Key).Value))
            {
                var item = new AuctionItem { PlayerId = kv.Key };
                item.Bidders.AddRange(kv.Value);
                d.Auction.Add(item);
            }
            GameLog.Section("Kuruluş draft'ı — açık artırma");
            GameLog.Line($"Çakışan oyuncu: {d.Auction.Count}; tek tek, değere göre; en az artış %{GameConfig.Current.AuctionMinRaisePct} (≥ bonservis adımı 10K/100K/500K)");
            foreach (var a in d.Auction)
            {
                var ap = World.GetPlayer(a.PlayerId);
                GameLog.Line($"  {ap.Name} ({ap.Position} {ap.Ovr}, bant {DraftGenerator.Band(ap)}, {Knowledge.PublicLabel(World, ap)}, {Money.Format(ap.Value)}): {string.Join(", ", a.Bidders.Select(b => $"koltuk {b} {World.GetHumanClub(b)?.Name}"))}");
            }
            if (d.Auction.Count == 0) { GameLog.Line("Çakışma yok → imza"); AfterListsResolved(false); return; }
            // ARA SAYFA (toplantı kararı 2026-09-21): açık artırma başlamadan çakışma listesi gösterilir ve her menajere tek tek kredi sorulur (kalan limit kadar); herkes yanıtlayınca açılır
            d.Stage = DraftStage.AuctionPrep;
            for (int s = 0; s < World.HumanSeats; s++) if (d.Seats[s] != null) d.Seats[s].LoanDecided = !SeatOccupied[s];
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                int mine = d.Auction.Count(a => a.Bidders.Contains(s)); var club = World.GetHumanClub(s);
                DraftNote(s, InboxKind.Transfer, "Draft: auction ahead — contested players",
                    $"All lists are in. **{d.Auction.Count} players** appear on more than one list — **{mine} of them on yours**.\n\n" +
                    $"Before the bidding starts you can take a loan: up to **{Money.Format(LoanRemaining(s))}** more (your limit is {Money.Format(LoanLimit())} in total, {Money.Format(club.Loan)} taken so far). " +
                    $"The loan goes straight into your transfer budget and is repaid in monthly instalments over the term you choose ({LoanTermsText()}) plus {GameConfig.Current.LoanInterestMonthlyPct:0.#}% interest a month on the outstanding amount, from your overall balance on the 1st of every month; you can pay off the rest at any time on the Finances page. Answer the loan question on the **Auction page** — the auction opens once every manager has answered.");
            }
            GameLog.Line("Açık artırma öncesi: kredi sorusu (herkes yanıtlayınca açılır)");
        }

        /// <summary>Personel adımı (DraftStage.Staff, oyuncu draft'ından sonra; Sim.StaffDraft): Toggle seç / bırak (yıllık maaşlar toplamı personel bütçesine sığmalı — Club.StaffBudget; koç ve scout sınırları), Submit gönder — kişiler kulübe bağlanır
        /// (yapay zekâ kulübünden alınanın yerine o kulübe havuzdan eşdeğeri gelir), herkes gönderince draft kapanır (FinishDraft). Gönderim koşulu: en az StaffCoachMin koç ve StaffScoutMin scout (StaffDraft.Problems).</summary>
        private CommandResult StaffMove(int seat, StaffOp op, int staffId)
        {
            var d = World.Draft; var club = World.GetHumanClub(seat);
            if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
            if (op == StaffOp.Hire || op == StaffOp.Fire || op == StaffOp.Renew) return StaffMarket(club, op, staffId);   // draft kapandıktan sonra: işe alım, kovma, sözleşme yenileme
            if (d == null || !d.Active || d.Stage != DraftStage.Staff || d.Seats[seat] == null) return CommandResult.Fail("Staff hiring is not open");
            var st = d.Seats[seat];
            if (st.StaffDone) return CommandResult.Fail("Your staff is already submitted");
            if (op == StaffOp.Toggle)
            {
                var err = StaffDraft.Toggle(World, club, st, staffId); if (err != null) return CommandResult.Fail(err);   // personel bütçesi (yıllık maaş tavanı)
                var x = World.GetStaff(staffId); bool on = st.StaffPicks.Contains(staffId); long left = StaffDraft.BudgetLeft(World, club, st);
                return CommandResult.Success(on ? $"{x.Name} hired — {Money.Format(x.Wage)} a year; staff budget left {Money.Format(left)}" : $"{x.Name} released; staff budget left {Money.Format(left)}");
            }
            var problems = StaffDraft.Problems(World, st); if (problems.Count > 0) return CommandResult.Fail(string.Join(" · ", problems));   // alt sınırlar: en az StaffCoachMin koç, StaffScoutMin scout
            var staffReps = StaffDraft.Submit(World, club, st);
            int nc = Staff.CoachRoles.Sum(r => StaffEffects.Count(World, club, r)), ns = StaffEffects.Count(World, club, StaffRole.Scout);
            GameLog.Event(World.Calendar.Today, $"personel ({club.Name}): {nc} koç + {ns} scout, yıllık maaş {Money.Format(StaffEffects.YearlyWages(World, club))} / personel bütçesi {Money.Format(club.StaffBudget)}; scout seviyesi {club.ScoutLevel:0.0}, antrenman çarpanları {string.Join("/", StaffEffects.CoachFactors(World, club).Select(f => f.ToString("0.00")))}");
            foreach (var (from, gone, rep) in staffReps)
                GameLog.Line($"  personel ikamesi: {from.Name} — {gone.Name} ({Staff.RoleShort(gone.Role).ToLowerInvariant()}, kalite {gone.Quality}) yerine " + (rep != null ? $"{rep.Name} (kalite {rep.Quality}; {(string.IsNullOrEmpty(rep.ClubName) ? "havuz" : rep.ClubName)})" : "havuzda kimse yok — eksik kaldı"));
            DraftNote(seat, InboxKind.Board, "Backroom team complete",
                $"You hired **{nc} coaches** and **{ns} scouts** for **{Money.Format(StaffEffects.YearlyWages(World, club))}** a year (paid monthly from the overall balance) — staff budget {Money.Format(club.StaffBudget)}, **{Money.Format(StaffEffects.BudgetLeft(World, club))}** left.\n\n" +
                $"Training: attacking ×{StaffEffects.CoachFactors(World, club)[0]:0.00} · defending ×{StaffEffects.CoachFactors(World, club)[1]:0.00} · possession ×{StaffEffects.CoachFactors(World, club)[2]:0.00} · technical ×{StaffEffects.CoachFactors(World, club)[3]:0.00} · physical ×{StaffEffects.CoachFactors(World, club)[4]:0.00}; scouting level **{club.ScoutLevel:0.0}** of 5 ({ns} assignments at a time).");
            if (d.AllStaffDone(SeatOccupied)) { if (d.AllNegotiationsDone(SeatOccupied)) FinishDraft(); else OpenDraftLists(); }   // oyuncu draft'ı bitmişse draft kapanır (eski kayıtta personel önce seçilmişse liste adımı açılır)
            return CommandResult.Success($"Staff submitted: {nc} coaches, {ns} scouts.");
        }

        /// <summary>SEZON İÇİ İŞE ALIM VE KOVMA (karar; draft kapandıktan sonra, oyunun her anında; StaffCommand Hire / Fire). Havuz oyun boyunca durur.
        /// HIRE: havuzdaki ya da bir yapay zekâ kulübündeki herkes alınabilir (başka bir menajerin personeli alınamaz); üst sınırlar (StaffCoachMax koç, StaffScoutMax scout) ve personel bütçesi
        /// (yıllık maaşlar ≤ Club.StaffBudget) aranır; sözleşme sezon yılı + StaffContractYears. Yapay zekâ kulübünden alınan kişinin yerine o kulübe havuzdan aynı rolde, kalitesi en yakın
        /// kişi gelir (StaffPool.Replace — draft'taki ikame kuralı). Bedel yoktur.
        /// FIRE: kendi personeli; alt sınırların (StaffCoachMin koç, StaffScoutMin scout) altına inilmez, süren scout görevi sayısı kalan scoutlardan çok olamaz. KALAN SÖZLEŞMENİN MAAŞI
        /// kasadan peşin ödenir (StaffPool.PayOff; Staff Wages gideri). Kovulan kişi havuza döner (sözleşmesiz).
        /// RENEW: sözleşmesinin son sezonundaki kendi personeli (StaffPool.Expiring) — zamlı maaş (StaffPool.RenewWage) personel bütçesine sığmalıdır; sözleşme StaffPool.RenewUntil'e uzar.</summary>
        private CommandResult StaffMarket(Club club, StaffOp op, int staffId)
        {
            var c = GameConfig.Current; var d = World.Draft;
            if (!StaffDraft.Enabled(World)) return CommandResult.Fail("There is no staff in this game");
            if (d != null && d.Active) return CommandResult.Fail("Staff can be hired and released when the draft is over");
            var x = World.GetStaff(staffId); if (x == null) return CommandResult.Fail("No such person");
            int coaches = World.StaffOf(club).Count(s => s.IsCoach), scouts = World.StaffOf(club).Count(s => !s.IsCoach);
            if (op == StaffOp.Hire)
            {
                if (x.ClubId == club.Id) return CommandResult.Fail($"{x.Name} already works for you");
                if (!StaffPool.Draftable(World, x)) return CommandResult.Fail($"{x.Name} works for another manager");
                if (x.IsCoach && coaches >= c.StaffCoachMax) return CommandResult.Fail($"You can have at most {c.StaffCoachMax} coaches");
                if (!x.IsCoach && scouts >= c.StaffScoutMax) return CommandResult.Fail($"You can have at most {c.StaffScoutMax} scouts");
                long left = StaffEffects.BudgetLeft(World, club);
                if (x.Wage > left) return CommandResult.Fail($"Not enough staff budget for {x.Name}'s wage ({Money.Format(x.Wage)} a year; {Money.Format(Math.Max(0, left))} left)");
                var from = x.ClubId != null ? World.GetClub(x.ClubId.Value) : null;
                if (from != null) from.StaffIds.Remove(x.Id);
                x.ClubId = club.Id; x.ContractUntil = World.SeasonYear + Math.Max(1, c.StaffContractYears);
                if (!club.StaffIds.Contains(x.Id)) club.StaffIds.Add(x.Id);
                var rep = from != null ? StaffPool.Replace(World, from, x, null) : null;
                StaffEffects.Refresh(World, club);
                CoachJobs.Place(World, club, x);   // yeni koç kendiliğinden bir işe yerleşir (Staff › Coaching'den değiştirilir)
                GameLog.Event(World.Calendar.Today, $"personel alımı ({club.Name}): {x.Name} ({Staff.RoleShort(x.Role).ToLowerInvariant()}, kalite {x.Quality}, {Money.Format(x.Wage)}/yıl, Haziran {x.ContractUntil})"
                    + (from != null ? $" — {from.Name} kulübünden; yerine " + (rep != null ? $"{rep.Name} (kalite {rep.Quality})" : "kimse bulunamadı") : " — havuzdan"));
                return CommandResult.Success($"{x.Name} hired — {Money.Format(x.Wage)} a year until June {x.ContractUntil}; staff budget left {Money.Format(StaffEffects.BudgetLeft(World, club))}");
            }
            if (x.ClubId != club.Id) return CommandResult.Fail($"{x.Name} does not work for you");
            if (op == StaffOp.Renew)
            {
                // RENEW (karar): sözleşmesinin son sezonundaki kişi; yeni maaş zamlıdır (StaffPool.RenewWage) ve personel bütçesine sığmalıdır; sözleşme bu sezonun bitişinden StaffContractYears sezon sonrasına
                if (!StaffPool.Expiring(World, x)) return CommandResult.Fail($"{x.Name}'s contract runs until June {x.ContractUntil}");
                long wage = StaffPool.RenewWage(World, x), room = StaffEffects.BudgetLeft(World, club);
                if (wage - x.Wage > room) return CommandResult.Fail($"Not enough staff budget for {x.Name}'s new wage ({Money.Format(wage)} a year; {Money.Format(Math.Max(0, room))} left)");
                long old = x.Wage; x.Wage = wage; x.ContractUntil = StaffPool.RenewUntil(World);
                StaffEffects.Refresh(World, club);
                GameLog.Event(World.Calendar.Today, $"personel sözleşmesi yenilendi ({club.Name}): {x.Name} ({Staff.RoleShort(x.Role).ToLowerInvariant()}, kalite {x.Quality}) — {Money.Format(old)} → {Money.Format(wage)}/yıl, Haziran {x.ContractUntil}");
                return CommandResult.Success($"{x.Name} renewed — {Money.Format(wage)} a year until June {x.ContractUntil}");
            }
            if (x.IsCoach && coaches - 1 < c.StaffCoachMin) return CommandResult.Fail($"You need at least {c.StaffCoachMin} coaches — hire a replacement first");
            if (!x.IsCoach && scouts - 1 < c.StaffScoutMin) return CommandResult.Fail($"You need at least {c.StaffScoutMin} scouts — hire a replacement first");
            if (!x.IsCoach && club.ScoutAssignments.Any(a => a.ScoutId == x.Id)) return CommandResult.Fail($"{x.Name} is on a scouting assignment — wait for his report first");
            if (!x.IsCoach && club.ScoutSearches.Any(s => s.ScoutId == x.Id)) return CommandResult.Fail($"{x.Name} is on a search — move him to general scouting first");
            if (!x.IsCoach && club.ScoutAssignments.Count(a => a.ScoutId == 0) > StaffEffects.FreeScouts(World, club).Count - 1) return CommandResult.Fail("All your scouts are busy — wait for an assignment to finish first");   // scoutu yazılmamış eski görevler
            if (!x.IsCoach && club.OppositionScoutId == x.Id) club.OppositionScoutId = 0;   // rakip analizi boşalır
            long cost = StaffPool.PayOff(World, x);
            if (cost > 0) Finance.Book(club, World.Calendar.Today, FinanceKind.StaffWages, -cost, null, $"pay-off: {x.Name}");
            club.StaffIds.Remove(x.Id); x.ClubId = null; x.ContractUntil = 0;
            StaffEffects.Refresh(World, club);
            GameLog.Event(World.Calendar.Today, $"personel kovuldu ({club.Name}): {x.Name} ({Staff.RoleShort(x.Role).ToLowerInvariant()}, kalite {x.Quality}); kalan sözleşmenin maaşı {Money.Format(cost)} kasadan ödendi");
            return CommandResult.Success(cost > 0 ? $"{x.Name} released — {Money.Format(cost)} paid for the rest of the contract" : $"{x.Name} released");
        }

        /// <summary>Kredi limiti (toplam, €): LoanMaxPct × başlangıç bütçesi.</summary>
        public long LoanLimit() => Money.RoundStep((long)Math.Round(GameConfig.Current.StartingBudget * GameConfig.Current.LoanMaxPct / 100.0));
        public long LoanRemaining(int seat) { var c = World.GetHumanClub(seat); return c == null ? 0 : Math.Max(0, LoanLimit() - c.Loan); }
        /// <summary>Yönetimin galibiyet primi üst sınırı (Finans §5.2): kasanın (artıysa) %BonusCapCashPct'i + bu sezonun net kârının (artıysa) %BonusCapProfitPct'i; en az BonusCapFloor (kulüp zararda ya da kasa eksideyken de),
        /// en çok BonusCapWageMonths aylık maaş yükü; €100K'ya yuvarlı.</summary>
        public long BonusCap(Club club)
        {
            var c = GameConfig.Current; if (club == null) return 0;
            var ss = World.SeasonStartDate;   // süren sezon
            long net = FinanceInfo.Sum(club.Ledger, e => FinanceInfo.IsIncome(e.Kind) || FinanceInfo.IsExpense(e.Kind), ss, ss.AddYears(1));
            double cap = Math.Max(0, club.Balance) * c.BonusCapCashPct / 100.0 + Math.Max(0, net) * c.BonusCapProfitPct / 100.0;   // transfer bütçesi kasa değil, yönetimin izni: düşülmez
            long monthly = World.PlayersOf(club).Sum(p => p.Wage) / 12;
            cap = Math.Min(cap, monthly * c.BonusCapWageMonths);
            return Math.Max(c.BonusCapFloor, Money.RoundFee((long)Math.Round(cap)));
        }

        /// <summary>Bir sonraki ay başı faizi (€): her kredinin kalan anaparası × LoanInterestMonthlyPct — taksitle birlikte kasadan düşer (PayLoanInstalments).</summary>
        public static long LoanMonthlyInterest(Club club) => club == null ? 0 : club.LoanInterestDue();
        /// <summary>Seçilebilir vadeler (ay; GameConfig.LoanTermMonths, boşsa 12) ve varsayılan (ortadaki).</summary>
        public static int[] LoanTerms() { var t = GameConfig.Current.LoanTermMonths; return t == null || t.Length == 0 ? new[] { 12 } : t; }
        public static int DefaultLoanTerm() { var t = LoanTerms(); return t[t.Length / 2]; }
        public static string LoanTermsText() { var t = LoanTerms(); return t.Length == 1 ? $"{t[0]} months" : string.Join(", ", t.Take(t.Length - 1)) + $" or {t[t.Length - 1]} months"; }
        /// <summary>Yeni kredi: vade doğrulanır (0 = varsayılan), kulübün listesine eklenir; dönen metin aylık ödemeyi anlatır.</summary>
        private ClubLoan AddLoan(Club club, long amount, ref int term, out string error)
        {
            error = null;
            if (term <= 0) term = DefaultLoanTerm();
            if (!LoanTerms().Contains(term)) { error = $"Choose a term of {LoanTermsText()}"; return null; }
            var l = new ClubLoan { Id = club.NextLoanId++, Taken = World.Calendar.Today, Amount = amount, TermMonths = term, Outstanding = amount };
            club.Loans.Add(l);
            return l;
        }
        private static string LoanPaymentText(ClubLoan l) => $"{Money.Format(l.InstalmentDue + l.InterestDue)} a month over {l.TermMonths} months (instalment {Money.Format(l.Instalment)} + interest {Money.Format(l.InterestDue)} at first)";

        /// <summary>Açık artırma öncesi kredi kararı (0 = kredi yok). Kalan limit kadar, seçilen vadeyle (Club.Loans); transfer bütçesine (sınır) girer. Herkes yanıtlayınca açık artırma açılır.</summary>
        private CommandResult LoanDecide(int seat, long amount, int term)
        {
            var d = World.Draft; var st = d.Seats[seat]; var club = World.GetHumanClub(seat);
            if (!d.Active || d.Stage != DraftStage.AuctionPrep || st == null || club == null) return CommandResult.Fail("the loan question is not open");
            if (st.LoanDecided) return CommandResult.Fail("you have already answered");
            if (amount < 0) return CommandResult.Fail("invalid amount");
            amount = Money.RoundStep(amount);
            if (amount > LoanRemaining(seat)) return CommandResult.Fail($"You can borrow at most {Money.Format(LoanRemaining(seat))} more (limit {Money.Format(LoanLimit())})");
            ClubLoan l = null;
            if (amount > 0)
            {
                l = AddLoan(club, amount, ref term, out var err); if (l == null) return CommandResult.Fail(err);
                club.TransferBudget += amount; Finance.LogNoCash(club, World.Calendar.Today, FinanceKind.LoanTaken, amount, $"before the auction · {term} months");   // draft'ta yalnız transfer bütçesine (kasa boş; kalanla kapanışta kasaya yatırılır)
            }
            st.LoanDecided = true;
            GameLog.Event(World.Calendar.Today, $"kredi kararı ({club.Name}): {(amount > 0 ? Money.Format(amount) + $" / {term} ay alındı" : "kredi yok")}; toplam kredi {Money.Format(club.Loan)}, transfer bütçesi {Money.Format(club.TransferBudget)}");
            if (d.AllLoansDecided(SeatOccupied)) OpenAuction();
            return CommandResult.Success(l != null ? $"Loan of {Money.Format(amount)} added to your transfer budget ({Money.Format(club.TransferBudget)}); {LoanPaymentText(l)}." : "No loan.");
        }

        /// <summary>
        /// Kredi (oyunun her anında, FINANCES sayfasından): Take → kalan limit kadar yeni kredi (limit toplam LoanMaxPct × başlangıç bütçesi; vade term), kasaya ve transfer bütçesine (sınır) girer —
        /// draft sürerken yalnız bütçeye (kasa boş; kalanla kapanışta yatırılır); Repay → kalan anapara kadar ve kasadaki para kadar erken ödeme, kasadan düşer (sınır değişmez; gider Loan Repayments and Interest):
        /// loanId &gt; 0 yalnız o krediye, 0 en eski krediden başlayarak; taksit değişmez, kredi erken biter. Taksit + faiz her ay başı kasadan düşer (PayLoanInstalments).
        /// </summary>
        private CommandResult LoanMove(int seat, LoanOp op, long amount, int term, int loanId)
        {
            var club = World.GetHumanClub(seat);
            if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
            if (!club.Budget.Allocated) return CommandResult.Fail("set the budget first");
            if (op == LoanOp.Take) amount = Money.RoundStep(amount);
            if (amount <= 0) return CommandResult.Fail("Enter an amount");
            if (op == LoanOp.Take)
            {
                if (amount > LoanRemaining(seat)) return CommandResult.Fail($"You can borrow at most {Money.Format(LoanRemaining(seat))} more (limit {Money.Format(LoanLimit())}, {Money.Format(club.Loan)} taken)");
                bool draft = World.Draft != null && World.Draft.Active && !World.Draft.Resolved;   // draft sürerken kasa boştur: kredi yalnız transfer bütçesine (kapanışta kalanla kasaya yatırılır)
                var l = AddLoan(club, amount, ref term, out var err); if (l == null) return CommandResult.Fail(err);
                if (draft) { club.TransferBudget += amount; Finance.LogNoCash(club, World.Calendar.Today, FinanceKind.LoanTaken, amount, $"{term} months · {Money.Format(club.Loan)} outstanding"); }
                else Finance.BookTransfer(club, World.Calendar.Today, FinanceKind.LoanTaken, amount, $"{term} months · {Money.Format(club.Loan)} outstanding");   // kasaya ve transfer bütçesine (sınır)
                GameLog.Event(World.Calendar.Today, $"kredi alındı ({club.Name}): {Money.Format(amount)} / {term} ay; toplam kredi {Money.Format(club.Loan)}, kasa {Money.Format(club.Balance)}, transfer bütçesi {Money.Format(club.TransferBudget)}");
                return CommandResult.Success($"Loan of {Money.Format(amount)} added to your {(draft ? "transfer budget" : "overall balance and transfer budget")} ({Money.Format(club.TransferBudget)}); {LoanPaymentText(l)}.");
            }
            var target = loanId > 0 ? club.Loans.FirstOrDefault(x => x.Id == loanId) : null;
            if (loanId > 0 && target == null) return CommandResult.Fail("That loan is already paid off");
            long owed = target?.Outstanding ?? club.Loan;
            if (owed <= 0) return CommandResult.Fail("Nothing to repay");
            if (amount >= owed && amount <= owed + Money.Step) amount = owed;   // kalanın tamamı: ekrandaki yuvarlak rakam ("€9.2M") kalana (€9.166.667) oturur; PAY OFF tam kalanı gönderir
            else amount = Money.RoundStep(amount);
            if (amount > owed) return CommandResult.Fail($"You owe {Money.Format(owed)}");
            if (amount <= 0) return CommandResult.Fail("Enter an amount");
            if (amount > club.Balance) return CommandResult.Fail($"Not enough money in the overall balance ({Money.Format(club.Balance)})");
            long left = amount; var paidOff = new List<ClubLoan>();
            foreach (var x in target != null ? new[] { target } : club.Loans.OrderBy(x => x.Taken).ThenBy(x => x.Id).ToArray())   // en eski krediden başlayarak
            {
                long pay = Math.Min(left, x.Outstanding); x.Outstanding -= pay; left -= pay;
                if (x.Outstanding <= 0) paidOff.Add(x);
                if (left <= 0) break;
            }
            foreach (var x in paidOff) club.Loans.Remove(x);
            Finance.BookTransfer(club, World.Calendar.Today, FinanceKind.LoanRepayment, -amount, (paidOff.Count > 0 ? "early repayment, " + (club.Loan == 0 ? "all loans paid off" : $"{paidOff.Count} loan{(paidOff.Count > 1 ? "s" : "")} paid off") : "early repayment") + $" · {Money.Format(club.Loan)} outstanding", limit: false);   // kasadan; gider; transfer bütçesi (sınır) değişmez
            GameLog.Event(World.Calendar.Today, $"kredi ödendi ({club.Name}): {Money.Format(amount)}{(target != null ? $" (#{target.Id})" : "")}; kapanan {paidOff.Count}, kalan kredi {Money.Format(club.Loan)}, kasa {Money.Format(club.Balance)}");
            return CommandResult.Success(club.Loan == 0 ? "All loans paid off." : paidOff.Count > 0 ? $"Loan paid off; {Money.Format(club.Loan)} still outstanding on your other loan{(club.Loans.Count > 1 ? "s" : "")}." : $"Repaid {Money.Format(amount)}; {Money.Format(club.Loan)} outstanding, next payment {Money.Format(club.LoanNextPayment())}.");
        }

        /// <summary>ÖDÜL PARASI — kupa ve Avrupa (karar; Finans §4.7; Sim.Finance.PrizeItems): her gün, tur geçişlerinden sonra, ligin her kulübü için kazanılan kalemlerin deftere yazılmamış
        /// kısmı kasaya yazılır (Prize Money, yarışmasıyla): Avrupa lig evresinde galibiyet / beraberlik (maçın ertesi günü), kalınan eleme turu (tur kurulunca), kupa; FA Cup'ta kazanılan tur,
        /// yarı finalde ve finalde elenme; Carabao Cup'ta kazanılan tur ve kaybedilen final. Mesaj gitmez (Finances'ta görünür).</summary>
        private void PrizeMoneyDaily()
        {
            var w = World; if (w.Draft != null && !w.Draft.Resolved) return;
            var today = w.Calendar.Today;
            foreach (int id in w.SuperLigClubIds)
            {
                var club = w.GetClub(id); if (club == null) continue;
                foreach (var (comp, note, amount) in Finance.PrizeItems(w, club))
                {
                    long due = amount - Finance.PrizeBooked(w, club, comp, note); if (due <= 0) continue;
                    Finance.Book(club, today, FinanceKind.PrizeMoney, due, comp, note);
                    GameLog.Event(today, $"ödül parası ({club.Name}, {comp}): {note} +{Money.Format(due)}");
                }
            }
        }

        /// <summary>ÖDÜL PARASI — lig sırası (karar; Finans §4.7; Sim.Finance.PrizeLeague): takvimdeki sezon sonu günü ligin her kulübüne sırasına göre ödül kasaya yazılır (sezonda bir kez);
        /// insan kulübüne tek mesaj: sıra ve tutar.</summary>
        private void PrizeLeagueSeasonEnd()
        {
            var w = World; var today = w.Calendar.Today;
            foreach (int id in w.SuperLigClubIds)
            {
                var club = w.GetClub(id); if (club == null) continue;
                long amount = Finance.PrizeLeague(w, club, out int rank);
                if (amount <= 0 || Finance.PrizeBooked(w, club, CompetitionKind.SuperLig) > 0) continue;
                Finance.Book(club, today, FinanceKind.PrizeMoney, amount, CompetitionKind.SuperLig, $"League position: {Finance.Ordinal(rank)}");
                GameLog.Event(today, $"ödül parası ({club.Name}, lig): {rank}. sıra +{Money.Format(amount)}");
                if (club.IsHuman && SeatHere(club.Seat)) Post(club.Seat, InboxKind.Board, $"Prize money: {Money.Format(amount)}", $"**{Finance.Ordinal(rank)}** in the league: **{Money.Format(amount)}** prize money.");
            }
        }

        /// <summary>Avrupa kupalarında tur geçişi (maçlar oynandıkça; maç motoru gelince işler): lig evresi bitti → play-off, tur bitti → sonraki tur, final → şampiyon.</summary>
        private void AdvanceEuroCompetitions()
        {
            AdvanceFaCup();
            AdvanceLeagueCup();
            AdvanceCommunityShield();
            AdvancePromotion();
            foreach (var comp in World.EuroCompetitions)
            {
                var log = new List<string>();
                var rng = new Random(unchecked(World.Settings.Seed * 53 + World.Calendar.DayIndex * 7 + (int)comp.Kind));
                while (comp.TryAdvance(rng, log)) { }
                foreach (var l in log)
                {
                    GameLog.Event(World.Calendar.Today, l);
                    var stage = comp.CurrentRound;
                    for (int s = 0; s < World.HumanSeats; s++)
                    {
                        if (!SeatOccupied[s]) continue; var hc = World.GetHumanClub(s); if (hc == null || !comp.Has(hc.Id)) continue;
                        if (comp.Stage == EuroStage.Finished) Post(s, InboxKind.Calendar, $"{comp.Name}: {World.GetClub(comp.WinnerId ?? 0)?.Name} are champions", comp.WinnerId == hc.Id ? "**Congratulations — the trophy is yours!**" : "The final has been played.", CompBannerKey(comp.Kind));
                        else if (stage != null)
                        {
                            var tie = stage.Ties.FirstOrDefault(t => t.HighId == hc.Id || t.LowId == hc.Id);
                            if (tie != null) { int opp = tie.HighId == hc.Id ? tie.LowId : tie.HighId; Post(s, InboxKind.Calendar, $"{comp.Name} — {stage.Name}: v {World.GetClub(opp)?.Name}", $"First leg **{tie.First.Date:d MMM}** ({(tie.First.HomeClubId == hc.Id ? "home" : "away")}){(tie.Second != null ? $", second leg **{tie.Second.Date:d MMM}**" : "")}.", CompBannerKey(comp.Kind)); }
                            else if (comp.Stage == EuroStage.Playoffs) Post(s, InboxKind.Calendar, $"{comp.Name}: league phase over", comp.RankOf(hc.Id) <= 8 ? $"You finished **{comp.RankOf(hc.Id)}th** — straight into the round of 16." : $"You finished **{comp.RankOf(hc.Id)}th** and are out of Europe.", CompBannerKey(comp.Kind));
                            else Post(s, InboxKind.Calendar, $"{comp.Name} — {stage.Name}", "You are no longer in the competition.", CompBannerKey(comp.Kind));
                        }
                    }
                }
                if (comp.Kind == CompetitionKind.ChampionsLeague) PostEuroResults(comp);   // tur geçişinden sonra: rövanşta toplam skor ve tur atlayan bellidir
            }
        }

        /// <summary>TATİLİN BAŞLANGICI (karar; tasarım §2.8; Sim.Holiday): insan kulübünün sezondaki son maçının ertesi sabahı — kulüp tatildeyse ve son maçı dün oynandıysa — menajere
        /// "The players go on holiday" mesajı gider (dönüş günü: sıradaki sezonun başı); bekleyen haftalık antrenman sorusu kapanır. Rozet (Hol), seansların Rest sayılması ve öteki
        /// tatil kuralları mesaja bağlı değildir — durum her gün maçlardan hesaplanır.</summary>
        private void PostHolidayStart()
        {
            var yesterday = World.Calendar.Today.Date.AddDays(-1);
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue; var hc = World.GetHumanClub(s); if (hc == null || !Holiday.On(World, hc.Id)) continue;
                DateTime last = DateTime.MinValue;
                foreach (var m in World.AllMatches()) if ((m.HomeClubId == hc.Id || m.AwayClubId == hc.Id) && m.Date > last) last = m.Date;
                if (last.Date != yesterday) continue;
                ResolveTrainingWeek(s);
                Post(s, InboxKind.Calendar, "The players go on holiday", $"The season is over for **{hc.Name}**. The squad are on holiday until **{Holiday.Ends(World):d MMMM}**.");
                GameLog.Event(World.Calendar.Today, $"tatil başladı ({hc.Name}): son maç {last:dd.MM.yyyy}, dönüş {Holiday.Ends(World):dd.MM.yyyy}");
            }
        }

        /// <summary>CHAMPIONSHIP PLAY-OFF'U VE LİG SONU KARARLARI (karar; tasarım §2.7 "Lige çıkma ve ligden düşme"; Sim.Promotion, Sim.ChampionshipPlayoff) — her gün ilerleyişinde:
        /// 1) Championship'in lig maçları bitince (son turun ertesi sabahı) play-off kurulur ve "Championship: A and B are promoted" mesajı gider: doğrudan çıkan iki kulüp, yarı final
        ///    eşleşmeleri (ilk maçın ev sahibi önce) ve günleri, final günü. 2) Play-off maçları oynandıkça tur geçer (yarı finaller → final → lige çıkan); maç gününün ertesi sabahı sonuç
        ///    mesajı (PostPlayoffResults). 3) Premier League'in son turunun ertesi sabahı "Premier League: X are champions" mesajı: şampiyon ve düşen üç kulüp (Promotion.RelegatedIds —
        ///    insan menajerin kulübü düşmez). Mesajlar dolu her koltuğa gider (play-off'ta insan kulübü yoktur); üstte yarışmanın bandı (CompBannerKey). Kulüplerin lig değiştirmesi sezon geçişindedir.</summary>
        private void AdvancePromotion()
        {
            var w = World; var today = w.Calendar.Today.Date;
            string N(int id) => w.GetClub(id)?.Name;
            IEnumerable<int> Seats() { for (int s = 0; s < World.HumanSeats; s++) if (SeatOccupied[s] && w.GetHumanClub(s) != null) yield return s; }
            if (w.ChampionshipFixture != null)
            {
                var po = w.ChampionshipPlayoff;
                if (po == null)
                {
                    var order = Promotion.ChampionshipOver(w) ? Promotion.ChampionshipOrder(w) : null;
                    if (order != null && order.Count >= Promotion.Direct + ChampionshipPlayoff.Teams)
                    {
                        var last = w.ChampionshipFixture.Matches.Max(m => m.Date).Date;
                        po = w.ChampionshipPlayoff = ChampionshipPlayoff.Create(order.Skip(Promotion.Direct).Take(ChampionshipPlayoff.Teams).ToList(), ChampionshipPlayoff.DefaultDates(last));
                        var up = order.Take(Promotion.Direct).ToList();
                        GameLog.Event(w.Calendar.Today, $"Championship bitti: doğrudan çıkan {string.Join(", ", up.Select(N))}; play-off {string.Join(" · ", po.SemiFinals.Select(t => $"{N(t.LowId)} v {N(t.HighId)}"))} ({po.Dates[0]:dd.MM} / {po.Dates[1]:dd.MM}), final {po.Dates[2]:dd.MM.yyyy}");
                        string body = $"**{N(up[0])}** win the Championship and go up to the Premier League{(up.Count > 1 ? $" with **{string.Join("** and **", up.Skip(1).Select(N))}**" : "")}.\n\n"
                            + $"Play-off semi-finals — first legs **{po.Dates[0]:d MMM}**, second legs **{po.Dates[1]:d MMM}**:\n" + string.Join("\n", po.SemiFinals.Select(t => $"{N(t.LowId)} v {N(t.HighId)}"))
                            + $"\n\nFinal: **{po.Dates[2]:d MMM}**, {DomesticCup.NeutralVenue}.";
                        foreach (int s in Seats()) Post(s, InboxKind.Calendar, $"Championship: {string.Join(" and ", up.Select(N))} are promoted", body, CompBannerKey(CompetitionKind.Championship));
                    }
                }
                else if (po.Stage != PlayoffStage.Finished)
                {
                    var log = new List<string>();
                    var rng = new Random(unchecked(w.Settings.Seed * 59 + w.Calendar.DayIndex * 11 + 5));
                    while (po.TryAdvance(rng, log)) { }
                    foreach (var l in log) GameLog.Event(w.Calendar.Today, l);
                    PostPlayoffResults(po);   // tur geçişinden sonra: rövanşta toplam skor ve tur atlayan, finalde lige çıkan bellidir
                }
            }
            // Premier League bitti (son turun ertesi sabahı): şampiyon ve düşenler
            if (Promotion.LeagueOver(w) && w.Fixture.Matches.Max(m => m.Date).Date == today.AddDays(-1))
            {
                var order = Promotion.LeagueOrder(w); var down = Promotion.RelegatedIds(w);
                if (order.Count > 0)
                {
                    string rel = down.Count == 0 ? "" : "\n\nRelegated to the Championship: " + (down.Count == 1 ? $"**{N(down[0])}**" : $"**{string.Join("**, **", down.Take(down.Count - 1).Select(N))}** and **{N(down[down.Count - 1])}**") + ".";
                    GameLog.Event(w.Calendar.Today, $"Premier League bitti: şampiyon {N(order[0])}; düşen {(down.Count == 0 ? "—" : string.Join(", ", down.Select(N)))}");
                    foreach (int s in Seats())
                        Post(s, InboxKind.Calendar, $"Premier League: {N(order[0])} are champions", (w.GetHumanClub(s).Id == order[0] ? "**Congratulations — the title is yours!**" : $"**{N(order[0])}** are the Premier League champions.") + rel, CompBannerKey(CompetitionKind.SuperLig));
                }
            }
        }

        /// <summary>CHAMPIONSHIP PLAY-OFF SONUÇLARI (karar): maç gününün ertesi sabahı dünkü play-off maçlarının sonuçları her menajerin gelen kutusuna düşer (Şampiyonlar Ligi sonuç mesajıyla
        /// aynı biçim — tür Match, üstte Championship bandı; arayüz satırları LATEST SCORES gibi çizer): maç başına "Ev sahibi **2-1** Deplasman"; rövanşta toplam skor (o maçın ev–deplasman
        /// sırasıyla) ve penaltıyla geçen; finalde penaltıyla kazanan ve lige çıkan kulüp.</summary>
        private void PostPlayoffResults(ChampionshipPlayoff po)
        {
            var day = World.Calendar.Today.AddDays(-1).Date;
            var played = po.AllMatches.Where(m => m.Played && m.Date.Date == day).ToList();
            if (played.Count == 0) return;
            var sb = new System.Text.StringBuilder(); string promoted = null;
            foreach (var m in played)
            {
                var h = World.GetClub(m.HomeClubId); var a = World.GetClub(m.AwayClubId);
                if (sb.Length > 0) sb.Append('\n');
                sb.Append($"{h?.Name} **{m.HomeGoals}-{m.AwayGoals}** {a?.Name}{(m.ExtraTime ? " aet" : "")}");
                var tie = po.TieOf(m); if (tie == null) continue;
                string pens = PensText(m);
                if (m.Leg == 2) sb.Append($" (agg {tie.GoalsOf(m.HomeClubId)}-{tie.GoalsOf(m.AwayClubId)}{(pens != null ? ", " + pens : "")})");
                else if (m.Leg == 3) { if (pens != null) sb.Append($" ({pens})"); if (tie.WinnerId.HasValue) promoted = World.GetClub(tie.WinnerId.Value)?.Name; }
            }
            if (promoted != null) sb.Append($"\n\n**{promoted}** are promoted to the Premier League.");
            string title = $"Championship results: {EuroCompetition.MatchLabel(played[0])}", body = sb.ToString();
            for (int s = 0; s < World.HumanSeats; s++) if (SeatOccupied[s] && World.GetHumanClub(s) != null) Post(s, InboxKind.Match, title, body, CompBannerKey(CompetitionKind.Championship));
            GameLog.Event(World.Calendar.Today, $"sonuç mesajı: {title} ({played.Count} maç)");
        }

        /// <summary>ŞAMPİYONLAR LİGİ SONUÇLARI (karar): maç gününün ertesi sabahı (gün ilerleyince; maçlar salı, mesaj çarşamba) dünkü bütün maçların sonuçları her menajerin gelen kutusuna düşer —
        /// yarışmada insan kulübü olmasa da. Tür Match, üstte yarışmanın bandı (CompBannerKey); gövde: maç başına bir satır "Ev sahibi **2-1** Deplasman" (insan menajerlerin maçları üstte; sonra lig evresinde ev sahibi adına göre,
        /// eleme turunda eşleşme sırasıyla); rövanşta toplam skor (o maçın ev–deplasman sırasıyla) ve penaltıyla geçen, finalde penaltıyla kazanan ve şampiyon.</summary>
        private void PostEuroResults(EuroCompetition comp)
        {
            var day = World.Calendar.Today.AddDays(-1).Date;
            var played = comp.AllMatches.Where(m => m.Played && m.Date.Date == day).ToList();
            if (played.Count == 0) return;
            if (played[0].Leg == 0) played = played.OrderBy(m => World.GetClub(m.HomeClubId)?.Name).ToList();
            played = played.OrderBy(m => World.GetClub(m.HomeClubId)?.IsHuman == true || World.GetClub(m.AwayClubId)?.IsHuman == true ? 0 : 1).ToList();   // insan menajerlerin maçları üstte (kararlı sıralama: gerisi aynı sırada)
            var ties = comp.Rounds.SelectMany(r => r.Ties).ToList();
            var sb = new System.Text.StringBuilder(); string champion = null;
            foreach (var m in played)
            {
                var h = World.GetClub(m.HomeClubId); var a = World.GetClub(m.AwayClubId);
                if (sb.Length > 0) sb.Append('\n');
                sb.Append($"{h?.Name} **{m.HomeGoals}-{m.AwayGoals}** {a?.Name}{(m.ExtraTime ? " aet" : "")}");
                var tie = m.Leg == 0 ? null : ties.FirstOrDefault(t => t.First == m || t.Second == m);
                if (tie == null) continue;
                string pens = PensText(m);
                if (m.Leg == 2) sb.Append($" (agg {tie.GoalsOf(m.HomeClubId)}-{tie.GoalsOf(m.AwayClubId)}{(pens != null ? ", " + pens : "")})");
                else if (m.Leg == 3) { if (pens != null) sb.Append($" ({pens})"); if (tie.WinnerId.HasValue) champion = World.GetClub(tie.WinnerId.Value)?.Name; }
            }
            if (champion != null) sb.Append($"\n\n**{champion}** are the champions.");
            string title = $"{comp.Name} results: {EuroCompetition.MatchLabel(played[0])}", body = sb.ToString();
            for (int s = 0; s < World.HumanSeats; s++) if (SeatOccupied[s] && World.GetHumanClub(s) != null) Post(s, InboxKind.Match, title, body, CompBannerKey(comp.Kind));
            GameLog.Event(World.Calendar.Today, $"sonuç mesajı: {title} ({played.Count} maç)");
        }


        /// <summary>Yapay zekâ kadrolarına oyuncunun nereden geleceği (AiSquadsDaily ve sezon geçişindeki kaleci tabanı kullanır). Oyuncu veren kulüpler: hiçbir yarışmada oynamayanlar
        /// (insan, lig, Championship, Avrupa kupası ve FA Cup kulüpleri vermez — SquadFiller.Donor). taken: alınmayan oyuncular — insanların ilgilendikleri (süren teklif, görüşme, kiralık;
        /// kısa liste, scout edilen ve raporu olan oyuncular).</summary>
        private Func<Club, bool> SquadSources(out HashSet<int> taken)
        {
            var playing = new HashSet<int>(World.Clubs.Where(cl => cl.IsHuman || cl.InSuperLig || cl.InChampionship).Select(cl => cl.Id));
            foreach (var e in World.EuroCompetitions) foreach (int id in e.ClubIds) playing.Add(id);
            if (World.FaCup != null) foreach (int id in World.FaCup.ClubIds) playing.Add(id);
            if (World.LeagueCup != null) foreach (int id in World.LeagueCup.ClubIds) playing.Add(id);
            taken = new HashSet<int>();
            foreach (var b in World.Bids) if (b.Open || b.Status == BidStatus.Accepted) taken.Add(b.PlayerId);
            foreach (var b in World.LoanBids) if (b.Open || b.Status == BidStatus.Accepted) taken.Add(b.PlayerId);
            foreach (var dl in World.Deals) if (dl.Status == DealStatus.Talks || dl.Status == DealStatus.Agreed) taken.Add(dl.PlayerId);
            foreach (var l in World.Loans) if (l.Status == LoanStatus.Arranged || l.Status == LoanStatus.Active) taken.Add(l.PlayerId);
            foreach (var hc in World.Clubs.Where(cl => cl.IsHuman)) { taken.UnionWith(hc.ShortlistIds); taken.UnionWith(hc.ScoutedPlayerIds); taken.UnionWith(hc.ScoutReports.Keys); taken.UnionWith(hc.ScoutFactors.Keys); }
            return cl => SquadFiller.Donor(cl, playing);
        }

        /// <summary>YAPAY ZEKÂ KADROLARI — her gün (karar; tasarım "Yapay zekâ kadroları"; WorldGen.SquadFiller): maç oynayan yapay zekâ kulüplerinde (lig, Championship, Avrupa kupaları)
        /// 1) İKAME: insanların KURULUŞ DRAFT'INDA bu kulüplerden aldığı ve yerine henüz kimse gelmemiş her oyuncunun (DraftTransfer.ReplacementId boş) yerine en benzer profilli oyuncu gelir;
        ///    alan menajere basın mesajı. Bulunamazsa SquadFiller.NoReplacement yazılır (yeniden aranmaz). Sezon içi alımın ikamesi yoktur (karar): bonservis kulübün sanal bütçesine girer,
        ///    kulüp yerine kendi transferini yapar (Sim.AiClubs).
        /// 2) TABAN: A takımı GameConfig.AiSquadMin (25) oyuncunun ya da kaleci sayısı AiSquadMinGk'nin (3) altındaki kulüp yedek seviyesinde oyuncuyla tamamlanır.
        /// Oyuncular yalnız hiçbir yarışmada oynamayan kulüplerden gelir (insan, lig, Championship, Avrupa kupası, FA Cup kulübü değil; kadrosu AiSquadDonorKeep'ten kalabalık); insanların ilgilendiği oyuncular
        /// alınmaz (açık teklif / görüşme / anlaşma / kiralık, kısa liste, scouting listesi, scout raporu). Transfer penceresi aranmaz, para akışı yoktur, Transfer News'e girmez; kura dünya seed'i ve günden.</summary>
        private void AiSquadsDaily()
        {
            var d = World.Draft; if (d == null || !d.Resolved) return;
            var c = GameConfig.Current;
            bool Fill(Club cl) => cl != null && !cl.IsHuman && (cl.InSuperLig || cl.InChampionship || World.EuroCompetitions.Any(e => e.Has(cl.Id)));
            // bekleyen ikameler: (giden, kulüp, alan koltuk, sonucu yazan)
            var gone = new List<(Player p, Club club, int seat, Action<int> mark)>();
            foreach (var t in d.Transfers)
            {
                if (t.ReplacementId.HasValue || !t.FromClubId.HasValue) continue;
                var cl = World.GetClub(t.FromClubId.Value); if (!Fill(cl)) continue;
                var p = World.GetPlayer(t.PlayerId); var tt = t;
                if (p == null || p.ClubId == cl.Id) { t.ReplacementId = SquadFiller.NoReplacement; continue; }   // oyuncu kulübüne dönmüş: ikame gerekmez
                gone.Add((p, cl, t.Seat, id => tt.ReplacementId = id));
            }
            bool Thin(Club cl) => cl.PlayerIds.Count < c.AiSquadMin || (c.AiSquadMinGk > 0 && World.PlayersOf(cl).Count(p => p.IsGoalkeeper) < c.AiSquadMinGk);
            // arka plan liglerinde kalecisiz kalan kulüp (insanların tek kalecisini aldığı kulüp): kaleci tabanı (SquadFiller.KeeperFloor)
            bool noKeeper = c.LeagueClubMinKeepers > 0 && World.Leagues.Any(lg => lg.ClubIds.Any(id => { var lc = World.GetClub(id); return lc != null && LeagueBuilder.Keepers(World, lc) < c.LeagueClubMinKeepers; }));
            if (gone.Count == 0 && !noKeeper && !World.Clubs.Any(cl => Fill(cl) && Thin(cl))) return;

            var donor = SquadSources(out var taken);
            var rng = new Random(unchecked(World.Settings.Seed * 29 + World.Calendar.DayIndex * 131 + 17));
            var today = World.Calendar.Today;

            // ---- 1) İkameler ----
            var news = new Dictionary<int, List<string>>(); int reps = 0, repsMissing = 0;
            foreach (var (p, cl, seat, mark) in gone)
            {
                var rep = SquadFiller.FindSimilar(World, p, taken, rng, donor, out double dist);
                if (rep == null) { mark(SquadFiller.NoReplacement); repsMissing++; GameLog.Event(today, $"yapay zekâ kadrosu — ikame bulunamadı ({cl.Name}): {p.Name} ({p.Position} {p.Ovr}, {p.Age})"); continue; }
                var from = World.GetClub(rep.ClubId.Value);
                SquadFiller.Move(World, rep, cl, number: true); taken.Add(rep.Id); mark(rep.Id); reps++;
                GameLog.Event(today, $"yapay zekâ kadrosu — ikame ({cl.Name}): {p.Name} ({p.Position} {p.Ovr}, {p.Age}) yerine {rep.Name} ({rep.Position} {rep.Ovr}, {rep.Age}, {from?.Name}); benzerlik uzaklığı {dist:0.00}; kadro {cl.PlayerIds.Count}");
                if (seat >= 0 && seat < World.HumanSeats && SeatOccupied[seat])
                {
                    if (!news.TryGetValue(seat, out var lines)) news[seat] = lines = new List<string>();
                    lines.Add($"{cl.Name} bring in **{rep.Name}** ({PositionFormat.Fm(rep.Position, System.Array.Empty<Position>())}, {rep.Age}) to fill the gap left by {p.Name}.");
                }
            }
            foreach (var kv in news.OrderBy(k => k.Key))
                Post(kv.Key, InboxKind.Press, "Clubs replace the players you signed", string.Join("\n", kv.Value));   // her ikame kendi satırında

            // ---- 2) Taban ----
            int adds = 0, clubs = 0;
            if (c.AiSquadMin > 0 || c.AiSquadMinGk > 0)
                foreach (var cl in World.Clubs.Where(Fill).OrderBy(x => x.Id))
                {
                    if (!Thin(cl)) continue;
                    int before = cl.PlayerIds.Count;
                    var added = SquadFiller.FillToFloor(World, cl, c.AiSquadMin, c.AiSquadMinGk, taken, rng, donor, number: true, out string missing);
                    if (added.Count > 0) { adds += added.Count; clubs++; GameLog.Event(today, $"yapay zekâ kadrosu — takviye ({cl.Name}): {before} → {cl.PlayerIds.Count}; " + string.Join(", ", added.Select(p => $"{p.Name} ({p.Position} {p.Ovr}, {p.Age})"))); }
                    if (missing != null) GameLog.Event(today, $"yapay zekâ kadrosu — {cl.Name}: {missing}");
                }
            // ---- 3) Kaleci tabanı (arka plan ligleri) ----
            int keepersIn = 0;
            if (noKeeper)
            {
                var kfMissing = new List<string>();
                foreach (var (kc, kp) in SquadFiller.KeeperFloor(World, taken, rng, donor, number: false, kfMissing)) { keepersIn++; GameLog.Event(today, $"yapay zekâ kadrosu — kaleci tabanı ({kc.Name}): {kp.Name} ({kp.Position} {kp.Ovr}, {kp.Age})"); }
                foreach (var l in kfMissing) GameLog.Event(today, $"yapay zekâ kadrosu — kaleci tabanı: {l}");
            }
            if (reps + repsMissing + adds + keepersIn > 0) GameLog.Event(today, $"yapay zekâ kadroları: ikame {reps} (bulunamayan {repsMissing}), takviye {adds} oyuncu / {clubs} kulüp{(keepersIn > 0 ? $", kaleci tabanı {keepersIn}" : "")}");
        }

        /// <summary>Kulübün o gün (sezon başından gün sayısı) maçı var mı — lig, Avrupa ya da FA Cup.</summary>
        public bool IsMatchDay(int clubId, int dayIndex)
        {
            var date = World.Settings.SeasonStart.Date.AddDays(dayIndex);
            return World.MatchesOf(clubId).Any(m => m.Date.Date == date);
        }

        /// <summary>Kulübün dayIndex gününe göre son maçından bu yana geçen gün ve sıradaki maçına kalan gün (lig, Avrupa, FA Cup, hazırlık maçı; yoksa TrainingSchedule.NoMatch). O günün kendi maçı sayılmaz.</summary>
        public (int sinceLast, int toNext) MatchGaps(int clubId, int dayIndex) { var (since, next, _) = MatchGapsNext(clubId, dayIndex); return (since, next); }
        /// <summary>MatchGaps + sıradaki maçın kendisi (yapay zekânın antrenman kalıbı rakibe bakar — Sim.AiTraining); aynı gün iki maç olmaz, eşitlikte fikstür sırasındaki ilki.</summary>
        public (int sinceLast, int toNext, Match next) MatchGapsNext(int clubId, int dayIndex)
        {
            var start = World.Settings.SeasonStart.Date; int since = TrainingSchedule.NoMatch, next = TrainingSchedule.NoMatch; Match nm = null;
            foreach (var m in World.MatchesOf(clubId)) { int d = (m.Date.Date - start).Days - dayIndex; if (d < 0) since = Math.Min(since, -d); else if (d > 0 && d < next) { next = d; nm = m; } }
            return (since, next, nm);
        }
        /// <summary>TATİLDE ANTRENMAN — karar: menajer tatildeyken (Club.MgrHoliday) antrenmanı seçilmemiş gün, takvimde geriye doğru en yakın ayarlı AYNI GÜNÜN (7, 14, … gün önce; en çok
        /// HolidayLookbackWeeks hafta) iki seansıyla ve Tactical ayarıyla geçer — tatile çıkılan haftanın programı tatil boyunca gün gün tekrarlanır (pazartesi pazartesinin, salı salının). Ayarlı gün
        /// yoksa (ya da o gün kendisi ayarlıysa) -1: ayarlı gün aynen, bulunamazsa yardımcının fikstüre bakan planı (TrainingSchedule.PlanFor, seat). Vekil (çevrimdışı menajer) bu kurala girmez.</summary>
        public int HolidaySourceDay(Club club, int day)
        {
            if (club == null || !club.IsHuman || !club.MgrHoliday.On || club.Training.IsSet(day)) return -1;
            for (int k = 1; k <= HolidayLookbackWeeks; k++) { int d = day - 7 * k; if (d < 0) break; if (club.Training.IsSet(d)) return d; }
            return -1;
        }
        /// <summary>HolidaySourceDay'in geriye bakma sınırı (hafta; arama sınırı — oyun değeri değil).</summary>
        private const int HolidayLookbackWeeks = 8;
        /// <summary>Tatil penceresinin uyarısı: from (dahil) ile toExcl arasında maç günü olmayan, antrenmanı seçilmemiş gün sayısı (UIShell.AskHoliday).</summary>
        public int UnsetTrainingDays(Club club, int from, int toExcl)
        {
            if (club == null) return 0; int n = 0;
            for (int d = Math.Max(0, from); d < toExcl; d++) if (!club.Training.IsSet(d) && !IsMatchDay(club.Id, d)) n++;
            return n;
        }

        /// <summary>Son yedi gündeki taktik seanslarının sayısı. Maç günleri sayılmaz.</summary>
        public int AiTacticalSessions(Club club, int lastDay)
        {
            int n = 0; var start = World.Settings.SeasonStart.Date;
            for (int d = lastDay - 6; d <= lastDay; d++)
            {
                if (IsMatchDay(club.Id, d)) continue;
                var (am, pm) = SessionsOf(club, d, start.AddDays(d).DayOfWeek);
                if (am == TrainingSession.Tactical) n++; if (pm == TrainingSession.Tactical) n++;
            }
            return n;
        }

        /// <summary>Kulübün o günkü iki seansı (gün sonu işlemleri: kondisyon, alan seviyeleri, maç formu, aşinalık — hepsi aynı seansları okur). Menajerin ayarladığı gün aynen. Ayarsız gün: yapay zekâ kulübü
        /// kulübe ve rakibe göre seçilen kalıpla çalışır (Sim.AiTraining — Tactical alışkanlığı, normal / defansif / hücum haftası); vekil / otomatik oynatmadaki insan kulübü fikstüre bakan tek planla
        /// (TrainingSchedule.PlanFor, seat); menajerin yönettiği insan kulübünde seans yoktur (None). Tatildeki kulüpte (Sim.Holiday) takvim ne olursa olsun iki seans da Rest'tir.</summary>
        public (TrainingSession am, TrainingSession pm) SessionsOf(Club club, int day, DayOfWeek dow)
        {
            if (Holiday.On(World, club.Id)) return (TrainingSession.Rest, TrainingSession.Rest);   // tatil (sezonun son maçından sıradaki sezonun başına): antrenman yok — insan ve yapay zekâ kulübü aynı
            if (club.IsHuman && !(AutoPlay || AiSeatClub(club))) return club.Training.Get(day, dow, template: false);
            var (since, next, nm) = MatchGapsNext(club.Id, day);
            if (club.IsHuman)
            {
                int src = HolidaySourceDay(club, day);   // menajer tatilde: seçilmemiş gün bu haftanın programını tekrarlar
                if (src >= 0 && club.Training.TryGet(src, out var rep)) return rep;
                return club.Training.Get(day, dow, since, next, seat: true);
            }
            return club.Training.TryGet(day, out var set) ? set : AiTraining.SessionsFor(World, club, dow, since, next, nm);
        }

        /// <summary>FA Cup tur geçişi: tur bitti → kazananlar, sonraki tur kurası; final → şampiyon. İnsanlara kura mesajı / eleme mesajı.</summary>
        private void AdvanceFaCup()
        {
            var cup = World.FaCup; if (cup == null) return;
            var log = new List<string>();
            var rng = new Random(unchecked(World.Settings.Seed * 71 + World.Calendar.DayIndex * 3 + 9));
            while (cup.TryAdvance(rng, log)) { }
            foreach (var l in log)
            {
                GameLog.Event(World.Calendar.Today, l);
                for (int s = 0; s < World.HumanSeats; s++)
                {
                    if (!SeatOccupied[s]) continue; var hc = World.GetHumanClub(s); if (hc == null) continue;
                    if (cup.Stage == CupStage.Finished) { Post(s, InboxKind.Calendar, $"{cup.Name}: {World.GetClub(cup.WinnerId ?? 0)?.Name} lift the trophy", cup.WinnerId == hc.Id ? "**Congratulations — the cup is yours**, and with it a place in next season's Europa League!" : "The final has been played.", CompBannerKey(CompetitionKind.FaCup)); continue; }
                    var rd = cup.CurrentRound; var tie = rd.Ties.FirstOrDefault(t => t.HighId == hc.Id || t.LowId == hc.Id);
                    if (tie != null) { bool home = tie.LowId == hc.Id; int opp = home ? tie.HighId : tie.LowId; Post(s, InboxKind.Calendar, $"{cup.Name} {rd.Name.ToLowerInvariant()} draw: {(home ? "v" : "at")} {World.GetClub(opp)?.Name}", $"**{World.GetClub(tie.LowId)?.Name} v {World.GetClub(tie.HighId)?.Name}** on **{tie.First.Date:d MMMM}**{(tie.Second != null ? $", second leg {tie.Second.Date:d MMMM}" : "")}.", CompBannerKey(CompetitionKind.FaCup)); }
                    else { var ko = cup.KnockedOut(hc.Id); if (ko != null && ko.Value.round == cup.Rounds[cup.Rounds.Count - 2]) Post(s, InboxKind.Calendar, $"{cup.Name}: out in the {ko.Value.round.Name.ToLowerInvariant()}", $"Knocked out by **{World.GetClub(ko.Value.tie.WinnerId.Value)?.Name}** ({ko.Value.tie.Aggregate}{(ko.Value.tie.PenaltyWinnerId.HasValue ? ", on penalties" : "")}).", CompBannerKey(CompetitionKind.FaCup)); }
                }
            }
        }

        /// <summary>CARABAO CUP tur geçişi (Sim.LeagueCup): tur bitti → kazananlar (bay geçenler ve o turda girenlerle) sonraki turun kurası; final → şampiyon. Kura mesajı yeni turda eşleşmesi
        /// olan insan menajere (rakip, gün; yarı finalde iki ayak), eleme mesajı az önce elenen insan menajere, şampiyonluk mesajı herkese. Üstte yarışmanın bandı.</summary>
        private void AdvanceLeagueCup()
        {
            var cup = World.LeagueCup; if (cup == null) return;
            var log = new List<string>();
            var rng = new Random(unchecked(World.Settings.Seed * 83 + World.Calendar.DayIndex * 5 + 13));
            while (cup.TryAdvance(rng, log)) { }
            if (log.Count == 0) return;
            foreach (var l in log) GameLog.Event(World.Calendar.Today, l);
            string N(int id) => World.GetClub(id)?.Name;
            var key = CompBannerKey(CompetitionKind.LeagueCup);
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue; var hc = World.GetHumanClub(s); if (hc == null) continue;
                if (cup.Stage == LeagueCupStage.Finished) { Post(s, InboxKind.Calendar, $"{cup.Name}: {N(cup.WinnerId ?? 0)} lift the trophy", cup.WinnerId == hc.Id ? "**Congratulations — the cup is yours!**" : "The final has been played.", key); continue; }
                var rd = cup.CurrentRound; var tie = cup.TieOf(rd, hc.Id);
                if (tie != null)
                {
                    bool home = tie.LowId == hc.Id; int opp = home ? tie.HighId : tie.LowId; bool final = rd.Stage == LeagueCupStage.Final;
                    string when = tie.Second != null ? $" — first leg **{tie.First.Date:d MMMM}**, second leg **{tie.Second.Date:d MMMM}**" : final ? $" at Wembley on **{tie.First.Date:d MMMM}**" : $" on **{tie.First.Date:d MMMM}**";
                    Post(s, InboxKind.Calendar, $"{cup.Name} {rd.Name.ToLowerInvariant()} draw: {(home || final ? "v" : "at")} {N(opp)}", $"**{N(tie.LowId)} v {N(tie.HighId)}**{when}.", key);
                }
                else
                {
                    var ko = cup.KnockedOut(hc.Id);
                    if (ko != null && cup.Rounds.Count >= 2 && ko.Value.round == cup.Rounds[cup.Rounds.Count - 2])
                        Post(s, InboxKind.Calendar, $"{cup.Name}: out in the {ko.Value.round.Name.ToLowerInvariant()}", $"Knocked out by **{N(ko.Value.tie.WinnerId.Value)}** ({ko.Value.tie.Aggregate}{(ko.Value.tie.PenaltyWinnerId.HasValue ? ", on penalties" : "")}).", key);
                }
            }
        }

        /// <summary>COMMUNITY SHIELD (Sim.CommunityShield): maç oynanınca kazanan belirlenir (beraberlikte penaltı); herkese sonuç mesajı, üstte yarışmanın bandı.</summary>
        private void AdvanceCommunityShield()
        {
            var sh = World.CommunityShield; if (sh == null || sh.Finished) return;
            var rng = new Random(unchecked(World.Settings.Seed * 89 + World.Calendar.DayIndex * 7 + 21));
            if (!sh.TryAdvance(rng)) return;
            string N(int id) => World.GetClub(id)?.Name;
            var t = sh.Tie; var m = t.First;
            string res = $"{N(m.HomeClubId)} **{m.HomeGoals}-{m.AwayGoals}** {N(m.AwayClubId)}" + (PensText(m) is string pt ? " — " + pt : t.PenaltyWinnerId.HasValue ? $" — {N(t.PenaltyWinnerId.Value)} win on penalties" : "") + ".";
            GameLog.Event(World.Calendar.Today, $"{sh.Name}: {N(m.HomeClubId)} {m.HomeGoals}-{m.AwayGoals} {N(m.AwayClubId)}, kazanan {N(sh.WinnerId.Value)}");
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue; var hc = World.GetHumanClub(s); if (hc == null) continue;
                Post(s, InboxKind.Calendar, $"{sh.Name}: {N(sh.WinnerId.Value)} win", (sh.WinnerId == hc.Id ? "**Congratulations — the shield is yours!**\n\n" : "") + res, CompBannerKey(CompetitionKind.CommunityShield));
            }
        }

        /// <summary>Her ay başı (ayın 1'i): kredisi olan her insan kulübünden her kredinin anapara taksidi (tutar / vade; kalan daha azsa kalan) + kalan anapara × LoanInterestMonthlyPct faizi kasadan düşer —
        /// tek gider satırı "Loan Repayments and Interest" (FM gibi), gelen kutusuna yazılır; biten krediler listeden çıkar. Bakiye eksiye düşebilir.</summary>
        private void PayLoanInstalments()
        {
            if (World.Calendar.Today.Day != 1) return;
            var c = GameConfig.Current; string month = World.Calendar.Today.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture);
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                var club = World.GetHumanClub(s); if (club == null || club.Loans.Count == 0) continue;
                long principal = 0, interest = 0; var finished = new List<ClubLoan>();
                foreach (var l in club.Loans)
                {
                    long i = l.InterestDue, p = l.InstalmentDue;
                    interest += i; principal += p; l.Outstanding -= p;
                    if (l.Outstanding <= 0) finished.Add(l);
                }
                foreach (var l in finished) club.Loans.Remove(l);
                long total = principal + interest; if (total <= 0) continue;
                Finance.Book(club, World.Calendar.Today, FinanceKind.LoanRepayment, -total, null, $"{month}: instalment {Money.Format(principal)} + interest {Money.Format(interest)}");   // gider, kasadan
                GameLog.Event(World.Calendar.Today, $"kredi taksidi ({club.Name}): {Money.Format(total)} = anapara {Money.Format(principal)} + faiz {Money.Format(interest)} (%{c.LoanInterestMonthlyPct:0.##}); kalan kredi {Money.Format(club.Loan)}, biten {finished.Count}; kasa {Money.Format(club.Balance)}");
                string done = finished.Count == 0 ? "" : "\n\n" + string.Join("\n", finished.Select(l => $"Your loan of {Money.Format(l.Amount)} taken on {l.Taken:d MMMM yyyy} is now fully repaid."));
                string rest = club.Loans.Count == 0 ? "You have no loans left." : $"Outstanding: **{Money.Format(club.Loan)}** on {club.Loans.Count} loan{(club.Loans.Count > 1 ? "s" : "")} · {club.LoanMonthsLeft()} months left · next payment {Money.Format(club.LoanNextPayment())}.";
                Post(s, InboxKind.Board, "Loan repayment", $"**{Money.Format(total)}** was paid on your loan{(club.Loans.Count + finished.Count > 1 ? "s" : "")}: instalment **{Money.Format(principal)}** and interest **{Money.Format(interest)}** ({c.LoanInterestMonthlyPct:0.##}% a month on the outstanding amount).{done}\n\n{rest}\n\nOverall balance: **{Money.Format(club.Balance)}**. You can pay off the rest at any time on the Finances page.");
            }
        }

        /// <summary>Her ay başı (ayın 1'i): biten ayın finans raporu her insan kulübünün gelen kutusuna (Finance.MonthReport — ayın ve sezonun gelir / gider kalemleri, kâr / zarar, kasa durumu).
        /// Oyunun başlamadığı ay için rapor yoktur.</summary>
        /// <summary>YÖNETİMİN TRANSFER BÜTÇESİ (Finans §2.1): kış (GameConfig.BoardWinterDate — 1 Ocak, ara transfer penceresi) ve sezon sonu (BoardSummerDate — 1 Haziran, yeni sezon) günü her insan
        /// kulübünün transfer bütçesine, o günkü kasaya ve lig sırasına göre hesaplanan tutar eklenir (Sim.Finance.BoardBudget; kasaya para girmez, sınır büyür) ve menajere yönetim mesajı gider.
        /// Günün gelirleri ve ay sonu ödemeleri işlendikten sonra çağrılır; kasa o günün kasasıdır, O GÜN işlenen transfer paraları hariç (Finance.BoardBalance — pencere açılışında tamamlanan satış ve
        /// alımlar hesaba girmez). Sezon başlamadan (draft) çalışmaz.</summary>
        private void BoardBudgets()
        {
            var today = World.Calendar.Today.Date; var cfg = GameConfig.Current;
            if (World.Settings.SeasonStart.Date >= today) return;
            bool On(int[] d) => d != null && d.Length >= 2 && today.Month == d[0] && today.Day == d[1];
            bool winter = On(cfg.BoardWinterDate), summer = On(cfg.BoardSummerDate);
            if (!winter && !summer) return;
            foreach (var club in World.Clubs)
            {
                if (!club.IsHuman) continue;
                var (amount, kind, rank) = Finance.BoardBudget(World, club, today, summer);
                long before = club.TransferBudget; club.TransferBudget += amount;
                long bb = Finance.BoardBalance(club, today);
                GameLog.Event(today, $"yönetimin transfer bütçesi ({club.Name}, {(summer ? "sezon sonu" : "kış")}): kasa {Money.Format(club.Balance)} (hesaptaki {Money.Format(bb)} — bugünün transfer paraları {Money.Format(club.Balance - bb)} hariç), lig sırası {rank}, durum {(kind == 0 ? "kasa artıda" : kind == 1 ? "ekside, başarılı" : "ekside, başarısız")} → +{Money.Format(amount)}; transfer bütçesi {Money.Format(before)} → {Money.Format(club.TransferBudget)}");
                if (club.Seat < 0) continue;
                string when = summer ? "the new season" : "the January transfer window";
                Post(club.Seat, InboxKind.Board, summer ? "Transfer budget for the new season" : "Transfer budget for the January window",
                    amount > 0 ? $"The board has added **{Money.Format(amount)}** to your transfer budget for {when}.\n\nTransfer budget now **{Money.Format(club.TransferBudget)}**."
                               : $"The board cannot add to your transfer budget for {when}.\n\nTransfer budget **{Money.Format(club.TransferBudget)}**.");
            }
        }

        private void PostMonthlyFinanceReports()
        {
            var today = World.Calendar.Today.Date;
            if (today.Day != 1 || World.Settings.SeasonStart.Date >= today) return;
            var month = today.AddMonths(-1);
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                var club = World.GetHumanClub(s); if (club == null) continue;
                var (title, body, income, expense) = Finance.MonthReport(World, club, month);
                Post(s, InboxKind.Finance, title, body);
                GameLog.Event(today, $"aylık finans raporu ({club.Name}, {month.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture)}): gelir {Money.Format(income)}, gider {Money.Format(expense)}, kâr/zarar {Money.Format(income - expense)}");
            }
        }

        /// <summary>Kredi soruları bitti: açık artırma açılır.</summary>
        private void OpenAuction()
        {
            var d = World.Draft;
            d.Stage = DraftStage.Auction; d.AuctionRound = 1;
            OpenAuctionItem(0);
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                int mine = d.Auction.Count(a => a.Bidders.Contains(s));
                DraftNote(s, InboxKind.Transfer, "Draft: auction for contested players",
                    $"All lists are in. **{d.Auction.Count} players** appear on more than one list — **{mine} of them on yours**. They are auctioned one by one, most valuable first: the managers involved bid in turn; on your turn you either raise (at least {GameConfig.Current.AuctionMinRaisePct:0.#}% of the current bid; the first bid is the opening price) or pass — **passing is final**.\n\n" +
                    "The player is sold when everyone else has passed; the winner pays their own bid. If nobody bids at all, the player is dropped from every list. Bids you lead plus first-year wages cannot exceed your transfer budget. Uncontested players are negotiated afterwards.");
            }
        }

        /// <summary>k. oyuncuyu açar: ilk söz, adalet için dönüşümlü (k'ya göre kayan) sıradaki ilgili koltukta.</summary>
        private void OpenAuctionItem(int k)
        {
            var d = World.Draft;
            d.AuctionIndex = k;
            var a = d.Auction[k];
            int start = k % World.HumanSeats;
            d.AuctionTurnSeat = Enumerable.Range(0, World.HumanSeats).Select(i => (start + i) % World.HumanSeats).First(s => a.Bidders.Contains(s));
            GameLog.Event(World.Calendar.Today, $"açık artırma {k + 1}/{d.Auction.Count}: {World.GetPlayer(a.PlayerId).Name} (değer {Money.Format(World.GetPlayer(a.PlayerId).Value)}, açılış {Money.Format(AuctionOpen(a))}), ilk söz koltuk {d.AuctionTurnSeat}");
        }

        /// <summary>Şu anki oyuncuda from'dan sonraki karar verecek koltuk (aktif ve lider değil); −1 = yok.</summary>
        private int NextBidderSeat(AuctionItem a, int from)
        {
            for (int i = 1; i <= World.HumanSeats; i++)
            {
                int s = (from + i) % World.HumanSeats;
                if (a.NeedsDecision(s)) return s;
            }
            return -1;
        }

        /// <summary>Koltuğun açık artırmadaki taahhüdü: lider olduğu açık teklif + o oyuncunun yıllık maaşı (tek oyuncu açık olduğu için en çok bir kalem).</summary>
        public long AuctionCommitted(int seat) => World.Draft.Auction.Where(a => !a.Closed && a.LeaderSeat == seat).Sum(a => a.Bid + World.GetPlayer(a.PlayerId).Wage);

        private CommandResult AuctionBid(int seat, AuctionBidCommand cmd)
        {
            var d = World.Draft; var club = World.GetHumanClub(seat);
            if (!d.Active || d.Stage != DraftStage.Auction) return CommandResult.Fail("auction is not running");
            var a = d.CurrentAuction;
            if (a == null) return CommandResult.Fail("no player under the hammer");
            if (d.AuctionTurnSeat != seat) return CommandResult.Fail("It is not your turn");
            if (!a.NeedsDecision(seat)) return CommandResult.Fail("nothing to decide");
            var p = World.GetPlayer(a.PlayerId);
            if (cmd.Pass)
            {
                a.Passed.Add(seat);
                GameLog.Event(World.Calendar.Today, $"açık artırma: {club.Name} pas → {p.Name}");
                // Henüz teklif yokken tek istekli kaldıysa sorulmaz: oyuncu ona açılış fiyatından (piyasa değeri) kalır — karşılayamıyorsa (değer + ilk yıl maaşı > kasa) o da düşer, oyuncu vazgeçilmiş sayılır
                var remaining = a.Active.ToList();
                if (a.LeaderSeat < 0 && remaining.Count == 1)
                {
                    int w = remaining[0]; var wc = World.GetHumanClub(w);
                    long cap = wc == null ? 0 : AuctionMaxBid(w, p.Id);
                    long open = AuctionOpen(a);   // açılış fiyatı: piyasa değeri; liste dışından eklenen oyuncuda değer aralığının alt sınırı
                    if (wc != null && open <= cap)
                    {
                        a.LeaderSeat = w; a.Bid = open; a.History.Add(new AuctionBid { Seat = w, Amount = open, Round = d.AuctionRound });
                        GameLog.Event(World.Calendar.Today, $"açık artırma: tek istekli kaldı → {p.Name} {wc.Name}'e açılış fiyatından ({Money.Format(open)}), sorulmadan");
                    }
                    else
                    {
                        a.Passed.Add(w);
                        bool cash = wc != null && open + p.Wage > DraftSpendable(w);
                        GameLog.Event(World.Calendar.Today, $"açık artırma: tek istekli {wc?.Name} açılış fiyatından alamıyor ({Money.Format(open)} > en yüksek teklif {Money.Format(cap)}; harcanabilir {Money.Format(DraftSpendable(w))}{(cash ? "" : " — kadro 25'e tamamlanamaz")}) → {p.Name} düşer");
                        string why = cash
                            ? $"Everyone else passed on {p.Name}, but his opening price plus first-year wage ({Money.Format(open + p.Wage)}) is more than you have left to spend ({Money.Format(DraftSpendable(w))}). He is removed from your list."
                            : $"Everyone else passed on {p.Name}, but signing him at his opening price ({Money.Format(open)}) would leave too little money to complete a squad of {GameConfig.Current.DraftSignMin} from your list (you can pay at most {Money.Format(Math.Max(0, cap))} for him). He is removed from your list.";
                        if (wc != null) DraftNotice?.Invoke(w, $"{p.Name} dropped", why);   // ekranda pencere (draft boyunca gelen kutusu yok)
                        if (wc != null) DraftNote(w, InboxKind.Transfer, $"Auction: {p.Name} dropped", why);
                    }
                }
            }
            else
            {
                long min = a.MinBid(AuctionOpen(a));
                long rounded = Money.RoundOffer(cmd.Amount);   // €0,1M / €0,5M katı; yuvarlama asgarinin altına düşürdüyse asgari (adım katı) alınır
                cmd.Amount = rounded < min && cmd.Amount >= min ? min : rounded;
                if (cmd.Amount < min) return CommandResult.Fail($"Bid must be at least {Money.Format(min)}");
                if (cmd.Amount + p.Wage > DraftSpendable(seat)) return CommandResult.Fail($"Bid + first-year wage ({Money.Format(cmd.Amount + p.Wage)}) exceeds what you have left to spend: {Money.Format(DraftSpendable(seat))}");
                long maxBid = AuctionMaxBid(seat, p.Id);   // teklif kadronun bütçe içinde 25'e tamamlanmasını engellemesin
                if (cmd.Amount > maxBid) return CommandResult.Fail(maxBid < min ? $"You cannot bid for {p.Name}: even {Money.Format(min)} would leave too little to complete a squad of {GameConfig.Current.DraftSignMin} from your list — pass, or the money for the rest of your squad is gone"
                                                                   : $"At most {Money.Format(maxBid)} for {p.Name}: a higher bid would leave too little to complete a squad of {GameConfig.Current.DraftSignMin} from your list");
                a.LeaderSeat = seat; a.Bid = cmd.Amount; a.History.Add(new AuctionBid { Seat = seat, Amount = cmd.Amount, Round = d.AuctionRound });
                GameLog.Event(World.Calendar.Today, $"açık artırma: {club.Name} → {p.Name} {Money.Format(cmd.Amount)}");
            }
            // Kapanış kontrolü
            var active = a.Active.ToList();
            if (active.Count == 0 || (a.LeaderSeat >= 0 && active.All(x => x == a.LeaderSeat)))
            {
                a.Closed = true;
                SettleAuctionItem(a);
                if (d.AuctionIndex + 1 < d.Auction.Count) { d.AuctionRound = 1; OpenAuctionItem(d.AuctionIndex + 1); }
                else FinishAuction();
                return CommandResult.Success();
            }
            int next = NextBidderSeat(a, seat);
            if (next <= seat) d.AuctionRound++;
            d.AuctionTurnSeat = next;
            return CommandResult.Success();
        }

        /// <summary>Kapanan oyuncu: satıldıysa kazanan kulübe (bonservis kasadan), vazgeçildiyse (kimse teklif vermedi) tüm listelerden çıkar.</summary>
        private void SettleAuctionItem(AuctionItem a)
        {
            var d = World.Draft; var p = World.GetPlayer(a.PlayerId);
            if (a.Sold)
            {
                var club = World.GetHumanClub(a.LeaderSeat);
                var from = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value) : null; bool fromYouth = from != null && from.YouthPlayerIds.Contains(p.Id);
                World.MovePlayer(p, club); p.JoinedOn = World.Calendar.Today;
                club.TransferBudget -= a.Bid; Finance.LogNoCash(club, World.Calendar.Today, FinanceKind.StartUp, -a.Bid, p.Name + " (auction)");
                club.KnownPlayerIds.Add(p.Id);
                p.ContractUntil = World.Calendar.Today.Year + GameConfig.Current.DraftContractDefaultYears;   // açık artırmada yıl seçimi yok: varsayılan süre
                d.SoldPlayerIds.Add(p.Id);   // sonraki liste turunda eklenemez
                d.Transfers.Add(new DraftTransfer { PlayerId = p.Id, FromClubId = from?.Id, Seat = a.LeaderSeat, Fee = a.Bid, Auction = true, FromYouth = fromYouth });
                GameLog.Event(World.Calendar.Today, $"açık artırma SATIŞ: {p.Name} → {club.Name} {Money.Format(a.Bid)} (değer {Money.Format(p.Value)}; {from?.Name ?? "serbest"}'ten; {a.History.Count} teklif)");
                foreach (int s in a.Bidders)
                    DraftNote(s, InboxKind.Transfer, s == a.LeaderSeat ? $"Auction won: {p.Name}" : $"Auction lost: {p.Name}",
                        s == a.LeaderSeat ? $"**{p.Name}** joins {club.Name} for **{Money.Format(a.Bid)}** (value {Money.Format(p.Value)}).\n\nTransfer budget now **{Money.Format(club.TransferBudget)}**."
                                          : $"**{p.Name}** goes to {club.Name} for **{Money.Format(a.Bid)}**.");
            }
            else
            {
                GameLog.Event(World.Calendar.Today, $"açık artırma VAZGEÇİLDİ (kimse teklif vermedi): {p.Name} → listelerden çıktı");
                foreach (int s in a.Bidders) DraftNote(s, InboxKind.Transfer, $"Auction: {p.Name} dropped", $"Nobody bid for **{p.Name}**; he is removed from every list.");
            }
            for (int s = 0; s < World.HumanSeats; s++) { d.Seats[s]?.Wish.Remove(p.Id); d.Seats[s]?.PrePicks.Remove(p.Id); }   // satıldı ya da vazgeçildi: istek listelerinden (ve liste dışı seçimlerden) çık
        }

        /// <summary>Tüm çakışanlar kapandı → pazarlık evresi.</summary>
        private void FinishAuction()
        {
            var d = World.Draft;
            d.AuctionIndex = -1; d.AuctionTurnSeat = -1;
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                int won = d.Auction.Count(a => a.Sold && a.LeaderSeat == s), lost = d.Auction.Count(a => a.Sold && a.Bidders.Contains(s) && a.LeaderSeat != s), dropped = d.Auction.Count(a => a.Dropped && a.Bidders.Contains(s));
                DraftNote(s, InboxKind.Transfer, "Draft: auction finished",
                    $"Won **{won}**, lost **{lost}**, dropped {dropped}. Transfer budget now **{Money.Format(World.GetHumanClub(s).TransferBudget)}**.\n\nNext: {(d.ListRound < GameConfig.Current.DraftListRoundsMax ? "your list opens again — add or remove players; a round with no contested players ends the draft and you sign" : GameConfig.Current.DraftDirectSigning ? "sign the remaining players on your list" : "negotiate with the remaining players on your list")} ({d.Seats[s]?.Wish.Count ?? 0} on it now).");
            }
            AfterListsResolved(true);
        }

        // ---- Pazarlık evresi (kalan istek listeleri: her oyuncu tek menajerde) ----
        private void StartNegotiation()
        {
            var d = World.Draft; var c = GameConfig.Current;
            d.Stage = DraftStage.Negotiation;
            if (c.DraftDirectSigning)
            {
                // DOĞRUDAN İMZA (toplantı kararı 2026-09-21): pazarlık yok — listede kalanlar açılış şartlarıyla imzalanır; başta hepsi seçili, yıl varsayılan; SUBMIT ile hepsi birden
                GameLog.Section("Kuruluş draft'ı — doğrudan imza (pazarlık yok)");
                for (int s = 0; s < World.HumanSeats; s++)
                {
                    if (!SeatOccupied[s] || d.Seats[s] == null) continue;
                    var st = d.Seats[s]; var club = World.GetHumanClub(s);
                    st.Picks.Clear(); st.ContractYears.Clear();
                    foreach (var id in st.Wish) { st.Picks.Add(id); st.ContractYears[id] = c.DraftContractDefaultYears; }
                    st.NegotiationDone = st.Wish.Count == 0;
                    var (fees, wages) = SigningTotals(s);
                    int need = SigningNeed(s);
                    DraftNote(s, InboxKind.Transfer, "Draft: sign your players",
                        $"**{st.Wish.Count} players** remain on your list, none of them wanted by another manager. No haggling: each club has named its price and each agent his wage — take it or leave it. " +
                        $"Remove anyone you no longer want, pick a contract length for each signing (players accept any length), and submit when at least **{need}** are selected and the total (fees + first-year wages) fits the **{Money.Format(DraftSpendable(s))}** you have left to spend (transfer budget minus first-year wages of players already signed).\n\n" +
                        $"Right now everyone is selected: {Money.Format(fees)} in fees + {Money.Format(wages)} in wages = **{Money.Format(fees + wages)}**.");
                    GameLog.Line($"Koltuk {s} {club?.Name}: {st.Wish.Count} oyuncu imzaya hazır, toplam {Money.Format(fees + wages)} / harcanabilir {Money.Format(DraftSpendable(s))}, en az {need}");
                }
                if (d.AllNegotiationsDone(SeatOccupied)) EndPlayerDraft();
                return;
            }
            GameLog.Section("Kuruluş draft'ı — pazarlık");
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s] || d.Seats[s] == null) continue;
                var st = d.Seats[s];
                st.NegotiationDone = st.Wish.Count == 0;   // listesi boş kalan menajerin pazarlığı yoktur
                DraftNote(s, InboxKind.Transfer, "Draft: negotiations",
                    $"**{st.Wish.Count} players** remain on your list, none of them wanted by another manager. Make offers — a fee to the club and an annual wage to the player. " +
                    "The club and the player's agent state their opening terms up front (a price and a wage): meet them and the deal is done at once; offer less and they counter — both mostly dig in, give a little ground now and then, and never stray far from their opening figures — or, with some luck, they accept anyway.\n\n" +
                    "The club never walks away — it simply repeats its price until you meet it. The player's agent is different: **watch his patience bar**, lowball wages and stubborn haggling drain it fast, and at zero he walks away for good; from the second round on, an insulting wage ends the talks at once. Your first offer never ends the talks, whatever it is — but a bad one leaves the agent on a very short fuse. " +
                    "Sign as many as you like, then press **FINISH NEGOTIATIONS**.");
                GameLog.Line($"Koltuk {s} {World.GetHumanClub(s)?.Name}: {st.Wish.Count} oyuncu ile pazarlık");
            }
            if (d.AllNegotiationsDone(SeatOccupied)) EndPlayerDraft();
        }

        /// <summary>Gizli beklentiler (oyuncu + kulüp + seed ile deterministik): bonservis, maaş, sabır.</summary>
        public Negotiation GetNegotiation(int seat, int playerId)
        {
            var st = World.Draft.Seats[seat]; if (st == null) return null;
            if (!st.Negotiations.TryGetValue(playerId, out var n)) { var p = World.GetPlayer(playerId); if (p == null) return null; st.Negotiations[playerId] = n = Sim.Negotiator.Open(World, seat, p); }
            return n;
        }

        private CommandResult NegotiateOffer(int seat, NegotiateOfferCommand cmd)
        {
            var d = World.Draft; var st = d.Seats[seat]; var club = World.GetHumanClub(seat);
            if (!d.Active || d.Stage != DraftStage.Negotiation) return CommandResult.Fail("negotiations are not open");
            if (st == null || st.NegotiationDone) return CommandResult.Fail("you have finished negotiating");
            if (!st.InWish(cmd.PlayerId)) return CommandResult.Fail("player is not on your list");
            var p = World.GetPlayer(cmd.PlayerId);
            if (p.ClubId.HasValue && World.GetClub(p.ClubId.Value).IsHuman) return CommandResult.Fail("already at a human club");
            var n = GetNegotiation(seat, cmd.PlayerId);
            if (n.Status != NegotiationStatus.Open) return CommandResult.Fail("talks are over with this player");
            if (cmd.Fee < 0 || cmd.Wage < 0) return CommandResult.Fail("invalid offer");
            cmd.Fee = Money.RoundOffer(cmd.Fee); cmd.Wage = Rating.WageModel.Round(cmd.Wage);   // oyuncu parası €0,1M katı (listeler tek ondalık, toplamlar gizli yuvarlamasız)
            if (cmd.Fee + cmd.Wage > DraftSpendable(seat)) return CommandResult.Fail($"Fee + first-year wage ({Money.Format(cmd.Fee + cmd.Wage)}) exceeds what you have left to spend: {Money.Format(DraftSpendable(seat))}");
            var outcome = Sim.Negotiator.Offer(World, seat, club, p, n, cmd.Fee, cmd.Wage, out _);
            if (outcome == NegOutcome.WalkedAway) { st.Wish.Remove(p.Id); club.RefusedPlayerIds.Add(p.Id); }
            else if (outcome == NegOutcome.Agreed)
            {
                // Draft: anlaşma anında kadroya girer (sezon başı, pencere kavramı yok)
                var from = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value) : null; bool fromYouth = from != null && from.YouthPlayerIds.Contains(p.Id);
                World.MovePlayer(p, club); p.JoinedOn = World.Calendar.Today;
                p.Wage = cmd.Wage;                                   // anlaşılan maaş sözleşmeye yazılır
                club.TransferBudget -= cmd.Fee; Finance.LogNoCash(club, World.Calendar.Today, FinanceKind.StartUp, -cmd.Fee, p.Name + " (draft)");
                club.KnownPlayerIds.Add(p.Id);
                st.Wish.Remove(p.Id);
                d.Transfers.Add(new DraftTransfer { PlayerId = p.Id, FromClubId = from?.Id, Seat = seat, Fee = cmd.Fee, Auction = false, FromYouth = fromYouth });
            }
            return CommandResult.Success(n.LastResponse);
        }

        private static string Surname(string name) => Sim.Negotiator.Surname(name);
        private static string Pick(int k, params string[] opts) => Sim.Negotiator.Pick(k, opts);

        private CommandResult NegotiateDrop(int seat, int playerId)
        {
            var d = World.Draft; var st = d.Seats[seat];
            if (!d.Active || d.Stage != DraftStage.Negotiation || st == null) return CommandResult.Fail("negotiations are not open");
            if (!st.Wish.Remove(playerId)) return CommandResult.Fail("player is not on your list");
            var n = GetNegotiation(seat, playerId); n.Status = NegotiationStatus.Dropped; n.LastResponse = "You dropped the target.";
            GameLog.Event(World.Calendar.Today, $"pazarlık ({World.GetHumanClub(seat)?.Name} → {World.GetPlayer(playerId)?.Name}): vazgeçildi");
            return CommandResult.Success();
        }

        private CommandResult NegotiationDone(int seat)
        {
            var d = World.Draft; var st = d.Seats[seat];
            if (!d.Active || d.Stage != DraftStage.Negotiation || st == null) return CommandResult.Fail("negotiations are not open");
            if (st.NegotiationDone) return CommandResult.Fail("already finished");
            foreach (var id in st.Wish.ToList()) { var n = GetNegotiation(seat, id); if (n.Status == NegotiationStatus.Open) n.Status = NegotiationStatus.Dropped; }
            st.Wish.Clear();
            st.NegotiationDone = true;
            GameLog.Event(World.Calendar.Today, $"pazarlık bitti: {World.GetHumanClub(seat)?.Name} (kadro {World.GetHumanClub(seat)?.PlayerIds.Count})");
            if (d.AllNegotiationsDone(SeatOccupied)) EndPlayerDraft();
            return CommandResult.Success();
        }

        // ---- Doğrudan imza (DraftDirectSigning): listede kalanlar açılış şartlarıyla, sözleşme yılı menajerden, tek SUBMIT ----
        /// <summary>Oyuncunun imza şartları. Doğrudan imzada (DraftDirectSigning) bonservis = draft bonservisi (DraftFee: piyasa değeri; liste dışı oyuncuda değer aralığının alt sınırı), maaş = model maaşı —
        /// listelerdeki VALUE / WAGE P/A / 1Y COST ve bütçe çubuğuyla aynı,
        /// draft sayfasındaki bütçe çubuğu ile imza sayfası çelişmez. Pazarlık modunda kulübün açılış fiyatı + menajerin açılış maaşı ("THEIR TERMS": değerin %90–115'i, maaşın %90–120'si; deterministik).</summary>
        public (long fee, long wage) SigningTerms(int seat, int playerId)
        {
            if (GameConfig.Current.DraftDirectSigning) { var p = World.GetPlayer(playerId); return p == null ? (0, 0) : (DraftFee(seat, p), p.Wage); }   // liste dışı oyuncu: değer aralığının alt sınırı
            var n = GetNegotiation(seat, playerId);
            return n == null ? (0, 0) : (n.OpenFeeAsk > 0 ? n.OpenFeeAsk : n.FeeAsk, n.OpenWageAsk > 0 ? n.OpenWageAsk : n.WageAsk);
        }

        /// <summary>Seçilenlerin toplam bonservisi ve ilk yıl maaşı (imza şartlarıyla; doğrudan imzada değer + maaş).</summary>
        public (long fees, long wages) SigningTotals(int seat)
        {
            var st = World.Draft.Seats[seat]; if (st == null) return (0, 0);
            long fees = 0, wages = 0;
            foreach (var id in st.Wish) { if (!st.Picks.Contains(id)) continue; var (f, w) = SigningTerms(seat, id); fees += f; wages += w; }
            return (fees, wages);
        }

        /// <summary>Kadro hedefi için gereken imza sayısı (bütçe kısıtı olmadan): DraftSignMin − kadro, listede olandan çok olamaz.</summary>
        public int SigningTarget(int seat)
        {
            var st = World.Draft.Seats[seat]; var club = World.GetHumanClub(seat); if (st == null || club == null) return 0;
            return Math.Max(0, Math.Min(GameConfig.Current.DraftSignMin - club.PlayerIds.Count, st.Wish.Count));
        }

        /// <summary>Gereken en az imza: hedef (SigningTarget); bütçe listenin en ucuzlarından bu kadarını karşılamıyorsa en ucuzdan başlayarak kasaya sığan en çok sayı (liste evresinde bütçe aşımı serbest —
        /// menajer burada kimi imzalayacağını seçer, kilitlenmesin; eksik kadro draft kapanışında SquadFiller ile tamamlanır).</summary>
        public int SigningNeed(int seat)
        {
            var st = World.Draft.Seats[seat]; var club = World.GetHumanClub(seat); if (st == null || club == null) return 0;
            int need = SigningTarget(seat);
            long cash = DraftSpendable(seat); int affordable = 0;
            foreach (var cost in st.Wish.Select(id => { var (f, w) = SigningTerms(seat, id); return f + w; }).OrderBy(x => x)) { if (cost > cash) break; cash -= cost; affordable++; }
            return Math.Min(need, affordable);
        }

        public int SigningYears(int seat, int playerId)
        {
            var st = World.Draft.Seats[seat]; var c = GameConfig.Current;
            return st != null && st.ContractYears.TryGetValue(playerId, out var y) ? y : c.DraftContractDefaultYears;
        }

        /// <summary>SUBMIT engelleri (ekranda alt alta): sayı, kaleci, bütçe. Boş = gönderilebilir.</summary>
        public List<string> SigningProblems(int seat)
        {
            var list = new List<string>(); var d = World.Draft; var st = d.Seats[seat]; var club = World.GetHumanClub(seat); var c = GameConfig.Current;
            if (st == null || club == null) { list.Add("No draft list"); return list; }
            int picked = st.Wish.Count(st.Picks.Contains), need = SigningNeed(seat);
            if (picked < need) list.Add($"Sign at least {need} more players to reach a squad of {c.DraftSignMin} ({club.PlayerIds.Count} already signed): {picked}/{need}");
            int gkHave = World.PlayersOf(club).Count(p => p.IsGoalkeeper), gkPicked = st.Wish.Where(st.Picks.Contains).Count(id => World.GetPlayer(id).IsGoalkeeper);
            int gkAvail = gkHave + st.Wish.Count(id => World.GetPlayer(id).IsGoalkeeper);
            int gkNeed = Math.Min(c.DraftMinGoalkeepers, gkAvail);
            if (gkHave + gkPicked < gkNeed) list.Add($"Keep at least {gkNeed} goalkeepers: {gkHave + gkPicked}/{gkNeed}");
            var (fees, wages) = SigningTotals(seat);
            long cash = DraftSpendable(seat);
            if (fees + wages > cash) list.Add($"Over budget by {Money.Format(fees + wages - cash)}: fees {Money.Format(fees)} + first-year wages {Money.Format(wages)} = {Money.Format(fees + wages)} of {Money.Format(cash)} left to spend");
            return list;
        }

        private CommandResult SignToggle(int seat, int playerId)
        {
            var d = World.Draft; var st = d.Seats[seat];
            if (!GameConfig.Current.DraftDirectSigning || !d.Active || d.Stage != DraftStage.Negotiation || st == null) return CommandResult.Fail("signing is not open");
            if (st.NegotiationDone) return CommandResult.Fail("you have already submitted");
            if (!st.InWish(playerId)) return CommandResult.Fail("player is not on your list");
            bool on = !st.Picks.Remove(playerId);
            if (on) st.Picks.Add(playerId);
            var p = World.GetPlayer(playerId); var (fee, wage) = SigningTerms(seat, playerId);
            GameLog.Event(World.Calendar.Today, $"imza seçimi ({World.GetHumanClub(seat)?.Name}): {(on ? "+" : "−")} {p?.Name} ({Money.Format(fee)} + {Money.Format(wage)}/yıl) → seçili {st.Picks.Count}");
            return CommandResult.Success();
        }

        private CommandResult SignYears(int seat, int playerId, int years)
        {
            var d = World.Draft; var st = d.Seats[seat]; var c = GameConfig.Current;
            if (!c.DraftDirectSigning || !d.Active || d.Stage != DraftStage.Negotiation || st == null) return CommandResult.Fail("signing is not open");
            if (st.NegotiationDone) return CommandResult.Fail("you have already submitted");
            if (!st.InWish(playerId)) return CommandResult.Fail("player is not on your list");
            if (years < c.DraftContractMinYears || years > c.DraftContractMaxYears) return CommandResult.Fail($"contract must be {c.DraftContractMinYears}–{c.DraftContractMaxYears} years");
            st.ContractYears[playerId] = years;
            return CommandResult.Success();
        }

        /// <summary>Seçilenlerin hepsi açılış şartlarıyla imzalanır (bonservis kasadan, maaş ve sözleşme yılı oyuncuya); seçilmeyenler düşer. Herkes gönderince draft kapanır.</summary>
        private CommandResult SignSubmit(int seat)
        {
            var d = World.Draft; var st = d.Seats[seat]; var club = World.GetHumanClub(seat); var c = GameConfig.Current;
            if (!c.DraftDirectSigning || !d.Active || d.Stage != DraftStage.Negotiation || st == null) return CommandResult.Fail("signing is not open");
            if (st.NegotiationDone) return CommandResult.Fail("you have already submitted");
            var problems = SigningProblems(seat);
            if (problems.Count > 0) return CommandResult.Fail(problems[0]);
            int signed = 0, dropped = 0; long fees = 0, wages = 0; var names = new List<string>(); var signedPlayers = new List<Player>(); var droppedNames = new List<string>();
            foreach (var id in st.Wish.ToList())
            {
                var p = World.GetPlayer(id); var n = GetNegotiation(seat, id);
                if (!st.Picks.Contains(id) || (p.ClubId.HasValue && World.GetClub(p.ClubId.Value).IsHuman))
                {
                    n.Status = NegotiationStatus.Dropped; n.LastResponse = "Not signed."; dropped++; droppedNames.Add($"{p.Name} ({p.Position} {p.Ovr}, {Money.Format(p.Value)})"); continue;
                }
                var (fee, wage) = SigningTerms(seat, id); int years = SigningYears(seat, id);
                var from = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value) : null; bool fromYouth = from != null && from.YouthPlayerIds.Contains(p.Id);
                World.MovePlayer(p, club); p.JoinedOn = World.Calendar.Today;
                p.Wage = wage; p.ContractUntil = World.Calendar.Today.Year + years;
                club.TransferBudget -= fee; club.KnownPlayerIds.Add(p.Id); if (fee > 0) Finance.LogNoCash(club, World.Calendar.Today, FinanceKind.StartUp, -fee, p.Name + " (draft)");
                n.Status = NegotiationStatus.Agreed; n.Round = 1; n.LastFee = fee; n.LastWage = wage; n.CounterFee = 0; n.CounterWage = 0; n.ClubAgreed = true; n.PlayerAgreed = true;
                n.LastResponse = $"Signed: {Money.Format(fee)} + {Money.Format(wage)} p/a, {years}-year contract.";
                d.Transfers.Add(new DraftTransfer { PlayerId = p.Id, FromClubId = from?.Id, Seat = seat, Fee = fee, Auction = false, FromYouth = fromYouth });
                fees += fee; wages += wage; signed++; names.Add($"**{p.Name}** — {Money.Format(fee)} + {Money.Format(wage)} p/a, {years}y"); signedPlayers.Add(p);
                GameLog.Event(World.Calendar.Today, $"imza ({club.Name} ← {p.Name} [{p.Position} {p.Ovr}, {p.Age}, bant {DraftGenerator.Band(p)}, {Knowledge.PublicLabel(World, p)}]): {Money.Format(fee)} + {Money.Format(wage)}/yıl, {years} yıl (sözleşme {p.ContractUntil}); {from?.Name ?? "serbest"}");
            }
            GameLog.Line($"İmzalananlar ({club.Name}): bant {DraftGenerator.BandSummary(signedPlayers)}; imza öncesi kamu bilgisi {DraftGenerator.InfoSummary(World, signedPlayers)} (imza tam açar); kaleci {signedPlayers.Count(p => p.IsGoalkeeper)}" +
                         (droppedNames.Count > 0 ? $"; düşenler ({droppedNames.Count}): {string.Join(", ", droppedNames)}" : ""));
            st.Wish.Clear(); st.NegotiationDone = true;
            DraftNote(seat, InboxKind.Transfer, $"Signings complete — {signed} players",
                $"You signed **{signed} players** for **{Money.Format(fees)}** in fees and {Money.Format(wages)} in first-year wages{(dropped > 0 ? $"; {dropped} left unsigned" : "")}. Transfer budget now **{Money.Format(club.TransferBudget)}**.\n\n" + string.Join("\n", names));   // her imza kendi satırında
            GameLog.Event(World.Calendar.Today, $"imzalar gönderildi: {club.Name} {signed} oyuncu, {Money.Format(fees)} + {Money.Format(wages)}/yıl; düşen {dropped}; kadro {club.PlayerIds.Count}, kasa {Money.Format(club.TransferBudget)}");
            if (d.AllNegotiationsDone(SeatOccupied)) EndPlayerDraft();
            return CommandResult.Success($"{signed} players signed.");
        }

        // ---- Draft kapanışı: ikame + takviye (SquadFiller), kayıt, raporlar ----
        /// <summary>Maç oynayan yapay zekâ kulüplerinden (lig, Championship, Avrupa kupalarının gerçek alanları) alınan her oyuncunun yerine en benzer profilli oyuncu konur, tabanın altındakiler tamamlanır
        /// (bkz. SquadFiller); oyuncular yalnız hiçbir yarışmada oynamayan kulüplerden alınır (EuroDraw.Entrants korunur — insan kulüplerinin U21'i de); draft kapanır.</summary>
        private void FinishDraft()
        {
            var d = World.Draft;
            GameLog.Section("Kuruluş draft'ı — kapanış: ikameler ve takviye");
            var entrants = EuroDraw.Entrants(World);   // yarışmalarda oynayacak kulüpler: oyuncu havuzu değil
            var fillClubs = new HashSet<int>(World.Clubs.Where(c => !c.IsHuman && (c.InSuperLig || c.InChampionship)).Select(c => c.Id));
            { var (ecl, eel) = EuroDraw.Fields(World); foreach (var ec in ecl.Concat(eel)) if (!ec.IsHuman) fillClubs.Add(ec.Id); }
            var fill = SquadFiller.Run(World, d, entrants, fillClubs);
            // U21 kadroları: bütün insan kulüplerine BİRLİKTE dağıtılır — herkese aynı kalıp (üç sınıf, aynı mevkiler), toplamı eşit (bkz. YouthAcademy.Distribute; karar).
            // Yapay zekâ kulüplerinin U21'i verideki alt takımdır (yükleyici; alt takımı olmayan lig kulübüne dünya kurulurken — WorldBuilder).
            GameLog.Sub("U21 kadroları (insan kulüpleri; üç sınıf, herkese aynı kalıp, toplamı eşit)");
            var youth = new Dictionary<int, YouthAcademy.Result>();
            {
                var seats = new List<int>(); var clubs = new List<Club>();
                for (int s = 0; s < World.HumanSeats; s++) { var hc = SeatOccupied[s] ? World.GetHumanClub(s) : null; if (hc != null) { seats.Add(s); clubs.Add(hc); } }
                var dist = YouthAcademy.Distribute(World, clubs, new HashSet<int>(), World.Settings.Seed, entrants);
                for (int i = 0; i < seats.Count; i++) youth[seats[i]] = dist[clubs[i].Id];
            }
            d.Stage = DraftStage.Done; d.Resolved = true; d.Active = false;
            StaffEffects.RefreshAll(World);   // scout seviyesi draft boyunca 3'tü: artık seçilen scoutlardan
            for (int s = 0; s < World.HumanSeats; s++) { var hc = SeatOccupied[s] ? World.GetHumanClub(s) : null; if (hc != null) ScoutJobs.EnsureDefaults(World, hc); }   // scout işlerinin oyun başı ataması (rakip analizi)
            // Scout listesi sabitlenir: draft'ta sunulan 250 sezon boyunca aynı bilgi derecesiyle görünür; listede olmayan herkes none (bkz. Knowledge)
            for (int s = 0; s < World.HumanSeats; s++)
                if (SeatOccupied[s] && d.Seats[s] != null) { var hc = World.GetHumanClub(s); foreach (var id in d.Seats[s].Offered) hc.ScoutedPlayerIds.Add(id); ScoutAge.StampList(World, hc); }   // liste ilk rapordur: tarihi bugün (eskime — Sim.ScoutAge)
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                var club = World.GetHumanClub(s);
                var mine = d.Transfers.Where(t => t.Seat == s).ToList();
                int n = club.PlayerIds.Count;
                // FM gibi: kasa (overall balance) yönetimin koyduğu sabit açılış parasıyla başlar (GameConfig.StartCash; Start-up Funds); kalan transfer bütçesi kasaya GİRMEZ — yönetimin bonservis
                // harcama izni (sınır) olarak durur: draft'ın son "left to spend" rakamı = kalan − draft'ta ayrılmış ilk yıl maaşları (maaşlar kasadan aylık ödenir). Satışın SaleToTransferBudgetPct'si ve kredi sınıra eklenir.
                // Personel bütçesi (Club.StaffBudget) ayrı durur: kullanılmayan kısmını menajer isterse FINANCES'taki kaydırıcıyla transfer bütçesine kaydırır.
                long left = club.TransferBudget, draftWages = Math.Min(left, DraftSigned(s).wages), dep = GameConfig.Current.StartCash;
                if (dep != 0) Finance.Book(club, World.Calendar.Today, FinanceKind.StartFunds, dep, null, "start-up funds from the board");
                club.TransferBudget = left - draftWages;
                RewriteWelcome(s, club, mine.Count, n, dep);
                // Ön scoutlama: scout kadrosu listeyi (draft'ın 250'si) ilk kez tarar — sayı kaç oyuncuya bakıldığını, kalite ne kadar netleştiğini belirler (StaffEffects.PreScout)
                var ps = StaffEffects.PreScout(World, club);
                if (ps.looked > 0)
                    Post(s, InboxKind.Scout, $"Scouts' first reports — {ps.looked} players on your list",
                        $"Your **{StaffEffects.Count(World, club, StaffRole.Scout)} scouts** went through your scouting list and reported on the **{ps.looked} most valuable players** not yet fully known" +
                        (ps.good > 0 && ps.fair > 0 ? $": **{ps.good}** are now known as **GOOD**, **{ps.fair}** as **FAIR**." : ps.good > 0 ? $": all **{ps.good}** are now known as **GOOD**." : $": all **{ps.fair}** are now known as **FAIR**.") +
                        $"\n\nMore scouts cover more players; better scouts see more clearly. Scouting level **{club.ScoutLevel:0.0}** of 5 — ranges on the rest of your list narrow accordingly. See Scouting.");
                GameLog.Event(World.Calendar.Today, $"ön scoutlama ({club.Name}): {StaffEffects.Count(World, club, StaffRole.Scout)} scout ({string.Join(", ", World.StaffOf(club).Where(x => x.Role == StaffRole.Scout).Select(x => $"{x.Stars:0.#}★"))}) → {ps.looked} oyuncu ({ps.good} good, {ps.fair} fair); listede {club.ScoutedPlayerIds.Count}, tam {club.ScoutedPlayerIds.Select(World.GetPlayer).Count(p => p != null && Knowledge.LevelIndex(World, club, p) >= 3)}, good {club.ScoutedPlayerIds.Select(World.GetPlayer).Count(p => p != null && Knowledge.LevelIndex(World, club, p) == 2)}, fair {club.ScoutedPlayerIds.Select(World.GetPlayer).Count(p => p != null && Knowledge.LevelIndex(World, club, p) == 1)}, none {club.ScoutedPlayerIds.Select(World.GetPlayer).Count(p => p != null && Knowledge.LevelIndex(World, club, p) == 0)}; seviye {club.ScoutLevel:0.0}");
                // U21 akademisi
                if (youth.TryGetValue(s, out var y) && y.Players.Count > 0)
                {
                    var top = y.Players.OrderByDescending(p => p.PotentialStars).ThenByDescending(p => p.Ovr).Take(3).ToList();
                    Post(s, InboxKind.Scout, $"U21 academy formed — {y.Players.Count} youngsters",
                        $"Your academy has signed **{y.Players.Count} players** aged {y.Players.Min(p => p.Age)}–{y.Players.Max(p => p.Age)}, covering every position. They train with the club, play in the U21 side and cost nothing from your transfer budget.\n\n" +
                        $"Brightest prospects: **{string.Join(", ", top.Select(p => $"{p.Name} ({PositionFormat.Fm(p.Position, System.Array.Empty<Position>())}, {p.Age})"))}**. See Squad › U21.");
                }
                PostRetiringNotice(s, club, World.PlayersOf(club).Where(p => p.Retiring).ToList());   // emeklilik: aldığı oyunculardan sezon sonunda bırakacak olanlar
                // Basın: maç oynayan yapay zekâ kulüpleri (lig, Championship, Avrupa) sizin aldığınız oyuncuların yerine kimi getirdi + kadro tamamlama haberi
                if (fill.BySeat.TryGetValue(s, out var reps) && reps.Count > 0)
                    Post(s, InboxKind.Press, "Clubs move quickly to replace your signings",
                        string.Join("\n", reps.Select(r => $"{r.club.Name} bring in **{r.rep.Name}** ({PositionFormat.Fm(r.rep.Position, System.Array.Empty<Position>())}, {r.rep.Age}) to fill the gap left by {r.gone.Name}.")) +   // her ikame kendi satırında (arayüz tek satır sonunu satır başı yapar)
                        (fill.Reinforcements > 0 ? $"\n\nClubs short of players also completed their squads to {World.Settings.TargetSquadSize} ({fill.Reinforcements} signings)." : ""));
                else if (fill.Reinforcements > 0)
                    Post(s, InboxKind.Press, "Clubs complete their squads", $"Clubs below {World.Settings.TargetSquadSize} players filled their ranks before the season: **{fill.Reinforcements} signings** in total.");
            }
            GameLog.Event(World.Calendar.Today, "draft KAPANDI: " + string.Join("; ", Enumerable.Range(0, World.HumanSeats).Where(s => SeatOccupied[s]).Select(s => $"{World.GetHumanClub(s).Name} {World.GetHumanClub(s).PlayerIds.Count} oyuncu, kasa {Money.Format(World.GetHumanClub(s).Balance)}, transfer bütçesi {Money.Format(World.GetHumanClub(s).TransferBudget)}")));
            // Avrupa kupaları kurası: kadrolar belli → torbalar Best11'e göre (Şampiyonlar Ligi yapay zekâ, Avrupa Ligi insanlar + karışık). Haberler sırayla sonraki günlere düşer (PostOn):
            // +1 gün lig fikstürü, +2 gün FA Cup kurası, +3 gün Avrupa kurası, +4 gün Carabao Cup ve Community Shield
            var today = World.Calendar.Today.Date;
            for (int s = 0; s < World.HumanSeats; s++) if (SeatOccupied[s]) PostFixturesNews(s, today.AddDays(1));
            EuroDraw.Run(World, s => SeatOccupied[s], (seat, title, body, key) => PostOn(seat, today.AddDays(3), InboxKind.Board, title, body, key), World.Settings.Seed);
            EuroDraw.RunFaCup(World, (seat, title, body, key) => PostOn(seat, today.AddDays(2), InboxKind.Board, title, body, key), World.Settings.Seed);
            EuroDraw.RunLeagueCup(World, null, (seat, title, body, key) => PostOn(seat, today.AddDays(4), InboxKind.Board, title, body, key), World.Settings.Seed);   // ilk sezon: düşen yok → Championship'in en güçlüleri 2. turda
            EuroDraw.RunCommunityShield(World, null, null, (seat, title, body, key) => PostOn(seat, today.AddDays(4), InboxKind.Board, title, body, key));   // ilk sezon: gerçek 2026 eşleşmesi
            CleanDraftInbox();   // kurulum raporu silinir (draft mesajları zaten gelmez — DraftNote)
            SeedStartInjuries();
            foreach (var c in World.SuperLigClubs) SquadNumbers.Assign(World, c);   // forma numaraları (kadrolar kesinleşti)
            AskTacticsSetup();   // yanıt bekleyenlerin ilki: taktik kurulumu
            EnsurePreSeasonQuestion();
            OpenSeasonTicketSales();
            AskTrainingWeeks();
        }

        // ---------- Taktik kurulumu (oyun başı) ----------
        public const string AskTactics = "tactics";

        /// <summary>Oyun başında insan kulübünün üç taktik yuvası boştur ("+"; Tactic.Lineup null). MUST RESPOND "Set your tactics": en az bir yuvaya diziliş seçilip (ya da AUTO PICK / oyuncu sürüklenip)
        /// taktik kurulmadan gün ilerlemez; kurulunca mesaj kendiliğinden kapanır (ResolveTactics). Otomatik oynatmada sorulmaz (yapay zekâ kurar).</summary>
        public void AskTacticsSetup()
        {
            if (World.Draft == null || !World.Draft.Resolved || AutoPlay) return;
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s] || SeatAway(s)) continue;   // vekilde / tatilde sorulmaz (maçı yapay zekâ kurar); menajer dönünce sorulur
                var hc = World.GetHumanClub(s); if (hc == null || TacticCreated(hc)) continue;
                if (Inbox[s].Any(m => m.ActionKey == AskTactics && m.Answer == null)) continue;
                Ask(s, InboxKind.Board, "Set your tactics",
                    $"Your three tactic slots are empty. On the **Tactics page**, open a slot (**+**), choose a **formation** — your starting eleven is picked for it — and set the style and mentality.\n\n" +
                    "At least one tactic must be ready before the day can advance; the one you play is the slot you select.", AskTactics);   // yanıt yok: GO TO TACTICS düğmesi (arayüz), yuva kurulunca kapanır
            }
        }

        /// <summary>En az bir taktik yuvası kurulmuş mu (kadrosu var).</summary>
        public static bool TacticCreated(Club club) => club != null && club.Tactics.Any(t => t.Lineup != null);

        /// <summary>Bir yuva kurulduysa bekleyen "Set your tactics" mesajı yanıtlanmış sayılır.</summary>
        private void ResolveTactics(int seat)
        {
            var hc = World.GetHumanClub(seat); if (hc == null || !TacticCreated(hc)) return;
            foreach (var m in Inbox[seat].Where(m => m.ActionKey == AskTactics && m.Answer == null)) { m.Answer = true; m.Read = true; }
        }

        // ---------- Kombine (sezonluk bilet) ----------
        public const string AskSeasonTickets = "season-tickets";

        /// <summary>Sezon başı kombine satışı: yapay zekâ kulüpleri hemen satar (SeasonTicketAiDiscountPct); insan kulübüne MUST RESPOND — fiyatları FINANCES › Tickets'ta teyit edip indirimi seçer, PUT ON SALE
        /// (SeasonTicketCommand); yanıtlanana kadar gün ilerlemez. Draft kapanışında (ilk sezon) ve her sezon başında çağrılır; sezonda bir kez.</summary>
        public void OpenSeasonTicketSales()
        {
            foreach (var club in World.SuperLigClubs)
            {
                if (club.SeasonTicketSeason == World.Calendar.Season) continue;
                if (club.IsHuman)
                {
                    if (club.Seat < 0 || Inbox[club.Seat].Any(m => m.ActionKey == AskSeasonTickets && m.Answer == null)) continue;
                    Ask(club.Seat, InboxKind.Board, "Season tickets go on sale",
                        $"The ticket office is ready to sell season tickets for the **{SeasonTickets.HomeMatches(World)} home league matches**. Check the match ticket prices on the **Finances › Tickets** page, choose the season ticket discount and put them on sale.\n\n" +
                        "Season ticket holders keep their seats for every home league match; the remaining seats are sold match by match. Demand follows the discounted price and last season's results. The day will not advance until the tickets are on sale.", AskSeasonTickets);
                }
                else
                {
                    var r = SeasonTickets.Sell(World, club, GameConfig.Current.SeasonTicketAiDiscountPct);
                    GameLog.Event(World.Calendar.Today, $"kombine ({club.Name}): {r.Sold:N0} adet, %{r.DiscountPct} indirim → {Money.Format(r.Revenue)}");
                }
            }
        }

        private CommandResult SellSeasonTickets(int seat, int discountPct)
        {
            var club = World.GetHumanClub(seat); if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
            if (club.SeasonTicketSeason == World.Calendar.Season) return CommandResult.Fail("Season tickets are already on sale this season.");
            var c = GameConfig.Current;
            if (discountPct < 0 || discountPct > c.SeasonTicketDiscountMax) return CommandResult.Fail($"The season ticket discount runs from 0% to {c.SeasonTicketDiscountMax}%.");
            var r = SeasonTickets.Sell(World, club, discountPct);
            foreach (var m in Inbox[seat].Where(m => m.ActionKey == AskSeasonTickets && m.Answer == null)) { m.Answer = true; m.Read = true; }
            Post(seat, InboxKind.Board, $"Season tickets: {r.Sold:N0} sold", SeasonTickets.InboxBody(r));
            GameLog.Event(World.Calendar.Today, $"kombine ({club.Name}): {r.Sold:N0} adet, %{r.DiscountPct} indirim → {Money.Format(r.Revenue)}; bölümler " + string.Join(", ", r.Lines.Select(l => $"{l.Section.Code} {l.Sold}/{l.Section.Capacity} €{l.PricePerMatch}")));
            return CommandResult.Success($"{r.Sold:N0} season tickets sold at {r.DiscountPct}% off: {Money.Format(r.Revenue)}.");
        }

        // ---------- Sezon içi transferler (TransferDeal) ----------
        public TransferDeal GetDeal(int seat, int playerId) => World.Deals.LastOrDefault(d => !d.Sale && d.Seat == seat && d.PlayerId == playerId && d.Active)
                                                              ?? World.Deals.LastOrDefault(d => !d.Sale && d.Seat == seat && d.PlayerId == playerId);
        /// <summary>Oyuncunun satış kaydı (yapay zekâ teklifi): bekleyen ya da anlaşılmış; yoksa en son.</summary>
        public TransferDeal GetSale(int seat, int playerId) => World.Deals.LastOrDefault(d => d.Sale && d.Seat == seat && d.PlayerId == playerId && d.Active)
                                                              ?? World.Deals.LastOrDefault(d => d.Sale && d.Seat == seat && d.PlayerId == playerId);

        // Sözleşme teklifi (ContractOfferCommand) ve imzalanan sözleşmenin primleri / maddeleri: GameSession.Contracts.cs

        private CommandResult TransferWithdraw(int seat, int playerId)
        {
            var deal = World.Deals.LastOrDefault(d => d.Seat == seat && d.PlayerId == playerId && d.Status == DealStatus.Talks);
            if (deal == null) return CommandResult.Fail("No open talks with this player.");
            deal.Status = DealStatus.Cancelled; deal.Talks.Status = NegotiationStatus.Dropped; deal.Talks.LastResponse = "You walked away from the talks.";
            var p = World.GetPlayer(playerId);
            var wb = deal.BidId != 0 ? GetBid(deal.BidId) : null;
            if (wb != null)
            {
                wb.Status = BidStatus.Withdrawn; wb.ClosedOn = World.Calendar.Today;
                if (wb.SellerSeat >= 0 && wb.SellerSeat < World.HumanSeats && SeatOccupied[wb.SellerSeat]) Post(wb.SellerSeat, InboxKind.Transfer, $"{p?.Name} stays: {World.GetHumanClub(seat)?.Name} pull out", $"**{World.GetHumanClub(seat)?.Name}** have pulled out of the deal for **{p?.Name}**.", playerId: p?.Id ?? 0);
            }
            GameLog.Event(World.Calendar.Today, $"transfer görüşmesi bırakıldı ({World.GetHumanClub(seat)?.Name} → {p?.Name})");
            return CommandResult.Success($"Talks with {Surname(p?.Name ?? "the player")} ended.");
        }

        // ---------- Oyuncu satışı: transfer listesi; yapay zekâ kulüplerinin teklifleri ve pazarlığı GameSession.Sales.cs'te ----------
        public const string AskSaleOffer = "sale-offer:";

        /// <summary>Listeye koyma / çıkarma (TransferListCommand): kendi A takımı ya da U21 oyuncusu; istenen fiyat €0,1M katı (isteğe bağlı; 0 = fiyat yok); bonservisi anlaşılmış satışta değiştirilemez.
        /// Loan = true: kiralık listesi — listedeki oyuncuya kiralık isteği sırasına bakılmadan ve daha sık gelir (Sim.LoanAi.Wanted / ApproachRoll). Kiralık gelmiş ya da kiralığı anlaşılmış oyuncu listelenemez.</summary>
        private CommandResult TransferList(int seat, TransferListCommand cmd)
        {
            var club = World.GetHumanClub(seat); if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
            var p = World.GetPlayer(cmd.PlayerId); if (p == null || p.ClubId != club.Id) return CommandResult.Fail("Not your player.");
            if (World.Draft != null && World.Draft.Active && !World.Draft.Resolved) return CommandResult.Fail("The transfer list opens when the draft is over.");
            { var ln = World.LoanLive(p.Id); if (ln != null && cmd.Listed) return CommandResult.Fail(ln.ToClubId == club.Id ? $"{Surname(p.Name)} is here on loan from {World.GetClub(ln.FromClubId)?.Name} — he is not yours to list." : $"{Surname(p.Name)} has already agreed to go out on loan."); }
            bool wasListed = p.TransferListed || p.LoanListed;   // liste konuşması yalnız hiçbir listede değilken listeye konunca (ListTalkOnListed)
            if (cmd.Loan)
            {
                p.LoanListed = cmd.Listed;
                if (cmd.Listed) { if (!wasListed) ListTalkOnListed(club, p, true); } else ListTalkOnDelisted(seat, p, 2);
                GameLog.Event(World.Calendar.Today, $"kiralık listesi ({club.Name}): {p.Name} {(cmd.Listed ? "kiralığa açık" : "listeden çıktı")}");
                return CommandResult.Success(cmd.Listed ? $"{Surname(p.Name)} is available for loan." : $"{Surname(p.Name)} is no longer available for loan.");
            }
            var open = World.Deals.FirstOrDefault(d => d.Sale && d.PlayerId == p.Id && d.Active);
            if (open != null) return CommandResult.Fail(open.SalePending ? $"{Surname(p.Name)}'s move to {World.GetClub(open.BuyerClubId)?.Name} is being finalised."
                                                      : open.Status == DealStatus.Agreed ? $"{Surname(p.Name)} has already been sold to {World.GetClub(open.BuyerClubId)?.Name} — he leaves on {open.CompletesOn:d MMMM}." : "Answer the offer in your inbox first.");
            if (cmd.Listed)
            {
                long ask = cmd.AskingPrice <= 0 ? 0 : Money.RoundOffer(cmd.AskingPrice);   // 0 = fiyat yok
                p.TransferListed = true; p.AskingPrice = ask;
                if (!wasListed) ListTalkOnListed(club, p, false);
                GameLog.Event(World.Calendar.Today, $"transfer listesi ({club.Name}): {p.Name} listede, istenen {(ask > 0 ? Money.Format(ask) : "fiyat yok")} (değer {Money.Format(p.Value)})");
                return CommandResult.Success(ask > 0 ? $"{Surname(p.Name)} is on the transfer list at {Money.Format(ask)} — clubs will come to you with offers." : $"{Surname(p.Name)} is on the transfer list — clubs will come to you with offers.");
            }
            p.TransferListed = false; p.AskingPrice = 0;
            ListTalkOnDelisted(seat, p, 1);
            GameLog.Event(World.Calendar.Today, $"transfer listesi ({club.Name}): {p.Name} listeden çıktı");
            return CommandResult.Success($"{Surname(p.Name)} is off the transfer list.");
        }

        // ---------- Liste konuşması: listeye konan mutlu oyuncu menajere gelir (tasarım "Listeye konan mutlu oyuncu") ----------
        /// <summary>Liste konuşması sorusunun anahtarı (InboxMessage.ActionKey): "list-talk:" + oyuncu + ":" + tür (1 transfer listesi · 2 kiralık listesi). YES = listeden çıkar, NO = listede kalsın.</summary>
        public const string AskListTalk = "list-talk:";
        private static string ListTalkKey(int playerId, int kind) => $"{AskListTalk}{playerId}:{kind}";
        public static bool ParseListTalk(string key, out int playerId, out int kind)
        {
            playerId = 0; kind = 0;
            if (key == null || !key.StartsWith(AskListTalk)) return false;
            var parts = key.Substring(AskListTalk.Length).Split(':');
            return parts.Length == 2 && int.TryParse(parts[0], out playerId) && int.TryParse(parts[1], out kind) && (kind == 1 || kind == 2);
        }

        /// <summary>Oyuncu kulüpte mutlu mu (liste konuşmasının ölçüsü): moral puanı ≥ GameConfig.ListTalkMinMorale (Good) ve oynama süresi mutluluğu en az Satisfied.</summary>
        public static bool HappyAtClub(Player p) => p != null && p.MoralePts >= GameConfig.Current.ListTalkMinMorale && p.PlayingTimeHappiness >= Happiness.Satisfied;

        /// <summary>Oyuncu hiçbir listede değilken listeye kondu (TransferList): A takımı oyuncusu, kulüpte mutlu, küskün değil ve bekleyen konuşması yoksa — kiralık listesinde ayrıca ListTalkLoanMinAge yaş ve
        /// üstüyse — ListTalkChancePct olasılıkla konuşmaya gelir: geliş günü yazılır (bugün + ListTalkDelayDays; ListTalksDaily sorar). Kura dünya seed'i + oyuncu + günden (aynı gün çıkarıp yeniden koymak sonucu değiştirmez).</summary>
        private void ListTalkOnListed(Club club, Player p, bool loan)
        {
            var c = GameConfig.Current;
            if (!club.PlayerIds.Contains(p.Id) || p.ListUpset || p.ListTalkKind != 0 || !HappyAtClub(p)) return;
            if (loan && p.Age < c.ListTalkLoanMinAge) return;   // genç oyuncuda kiralık gelişim fırsatıdır: itiraz etmez
            int day = World.Calendar.DayIndex, seed = World.Settings.Seed, idx = loan ? 1 : 0;
            double pct = c.ListTalkChancePct != null && c.ListTalkChancePct.Length > idx ? c.ListTalkChancePct[idx] : 0;
            bool comes = MoraleModel.Unit(MoraleModel.Salt(seed, p.Id, day, MoraleModel.ItListTalk)) * 100 < pct;
            if (comes) { p.ListTalkKind = loan ? 2 : 1; p.ListTalkDay = day + Math.Max(1, MoraleModel.Pick(c.ListTalkDelayDays, MoraleModel.Salt(seed, p.Id, day, MoraleModel.ItListDelay))); }
            GameLog.Event(World.Calendar.Today, $"liste konuşması ({club.Name}): {p.Name} {(loan ? "kiralık" : "transfer")} listesine kondu — mutlu (moral {p.MoralePts}, {p.PlayingTimeHappiness}), olasılık %{pct:0} → {(comes ? $"konuşmaya gelecek (gün {p.ListTalkDay})" : "gelmeyecek")}");
        }

        /// <summary>Oyuncu listeden çıkarıldı (elle ya da konuşmanın yanıtıyla): o listenin bekleyen konuşması düşer, sorulmuş sorusu kendiliğinden kapanır.</summary>
        private void ListTalkOnDelisted(int seat, Player p, int kind)
        {
            if (p.ListTalkKind == kind) { p.ListTalkKind = 0; p.ListTalkDay = 0; }
            string key = ListTalkKey(p.Id, kind);
            if (seat >= 0 && seat < World.HumanSeats) foreach (var m in Inbox[seat]) if (m.ActionKey == key && m.Answer == null) { m.Answer = true; m.Read = true; }
        }

        /// <summary>Form yıldızının günlük bakımı (Sim.FormStars.Idle): GameConfig.FormStarIdleDays gündür puanlı resmî maçı olmayan oyuncunun yıldızı olağana döner, sayımı sıfırlanır
        /// (sakat, kadro dışı, sezon arası). Bütün oyuncular, id sırasıyla.</summary>
        private void FormStarsDaily()
        {
            var today = World.Calendar.Today;
            foreach (var p in World.Players)
            {
                if (p.FormStar == 0 && p.FormRated == 0) continue;
                int was = p.FormStar; if (!FormStars.Idle(p, today) || was == 0) continue;
                var club = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value) : null;
                if (club != null && club.IsHuman) GameLog.Event(today, $"form yıldızı ({club.Name}, {p.Name}): {FormStars.Sign(was)} → 0 · {GameConfig.Current.FormStarIdleDays} gündür puanlı resmî maçı yok · CA {Rating.StarRating.Text(p.CurrentStars)}");
            }
        }

        /// <summary>Gün başı (FinishAdvanceDay): insan kulüplerinin A takımı ve U21 oyuncularında liste küskünlüğü söner (MoraleModel.ListUpsetTick); günü gelen oynama süresi konuşması sorulur (PlayTalkDue);
        /// günü gelen liste konuşması sorulur — oyuncu hâlâ o listede, A takımında ve
        /// satışı anlaşılmamışsa (değilse konuşma düşer); koltuk vekildeyse ya da otomatik oynatmada soru menajer dönene kadar bekler. Geçersizleşen sorular (oyuncu listeden çıktı ya da kulüpten ayrıldı)
        /// kendiliğinden kapanır.</summary>
        private void ListTalksDaily()
        {
            int day = World.Calendar.DayIndex;
            var yday = World.Calendar.Today.Date.AddDays(-1);
            bool closedYesterday = World.Calendar.Events.Any(e => e.Type == CalendarEventType.TransferWindowClose && e.Date.Date == yday);   // dün pencere kapandı: kayıt sözlerinin vadesi sayılır (liste kapanış günü gönderildi)
            foreach (var club in World.Clubs)
            {
                if (!club.IsHuman) continue;
                int seat = club.Seat; bool hasSeat = seat >= 0 && seat < World.HumanSeats;
                foreach (int id in club.PlayerIds.Concat(club.YouthPlayerIds).ToList())
                {
                    var p = World.GetPlayer(id); if (p == null) continue;
                    MoraleModel.ListUpsetTick(p);
                    PlayTalkDue(club, p, day, hasSeat ? seat : -1);
                    RegTalkDue(club, p, day, hasSeat ? seat : -1, closedYesterday);
                    if (p.ListTalkKind == 0) continue;
                    bool loan = p.ListTalkKind == 2;
                    if (!(loan ? p.LoanListed : p.TransferListed) || !club.PlayerIds.Contains(p.Id) || World.Leaving(p) != null) { p.ListTalkKind = 0; p.ListTalkDay = 0; continue; }
                    if (day < p.ListTalkDay || !hasSeat || !SeatOccupied[seat] || SeatAway(seat) || AutoPlay) continue;
                    Ask(seat, InboxKind.Player, $"{p.Name} wants a word",
                        $"**{p.Name}** has come to see you. He is happy at {club.Name} and wants to know why he has been {(loan ? "made **available for loan**" : "put on the **transfer list**")}.\n\nWill you take him off the list?",
                        ListTalkKey(p.Id, p.ListTalkKind), p.Id);
                    GameLog.Event(World.Calendar.Today, $"liste konuşması ({club.Name}): {p.Name} menajere geldi ({(loan ? "kiralık" : "transfer")} listesi)");
                    p.ListTalkKind = 0; p.ListTalkDay = 0;
                }
                if (!hasSeat) continue;
                foreach (var m in Inbox[seat])
                {
                    if (m.Answer != null) continue;
                    if (ParsePlayTalk(m.ActionKey, out int ppid)) { var pp = World.GetPlayer(ppid); if (pp == null || pp.ClubId != club.Id) { m.Answer = false; m.Read = true; } continue; }   // oyuncu kulüpten ayrıldı
                    if (ParseRegTalk(m.ActionKey, out int rpid)) { var rp = World.GetPlayer(rpid); if (rp == null || rp.ClubId != club.Id || club.Registered[(int)RegList.League].Contains(rpid)) { m.Answer = true; m.Read = true; } continue; }   // oyuncu ayrıldı ya da listeye yazıldı: soru kapanır
                    if (!ParseListTalk(m.ActionKey, out int pid, out int kind)) continue;
                    var p = World.GetPlayer(pid);
                    if (p == null || p.ClubId != club.Id || !(kind == 2 ? p.LoanListed : p.TransferListed)) { m.Answer = true; m.Read = true; }
                }
            }
        }

        /// <summary>Liste konuşmasının yanıtı (InboxReplyCommand; yanıt zorunlu soru). YES: oyuncu o listeden çıkar (TransferList — çıkarılamıyorsa, örneğin satışı sürüyorsa, soru açık kalır), küsmez.
        /// NO: listede kalır; ListUpsetChancePct olasılıkla küser — moral tavanı ListUpsetDrop puan düşer, ListUpsetWeeks haftada normale döner (MoraleModel.ListUpsetStart), menajere oyuncu mesajı gider;
        /// değilse kararı kabul eder. Kura dünya seed'i + oyuncu + günden. Oyuncu artık o listede ya da kulüpte değilse soru etkisiz kapanır.</summary>
        private CommandResult AnswerListTalk(int seat, InboxMessage m, bool yes)
        {
            var club = World.GetHumanClub(seat);
            if (club == null || !ParseListTalk(m.ActionKey, out int pid, out int kind)) { m.Answer = yes; m.Read = true; return CommandResult.Success(); }
            var p = World.GetPlayer(pid); bool loan = kind == 2;
            if (p == null || p.ClubId != club.Id || !(loan ? p.LoanListed : p.TransferListed)) { m.Answer = true; m.Read = true; return CommandResult.Success("He is no longer on the list."); }
            string sur = Surname(p.Name); var c = GameConfig.Current; int day = World.Calendar.DayIndex, seed = World.Settings.Seed;
            if (yes)
            {
                var r = TransferList(seat, new TransferListCommand { Seat = seat, PlayerId = pid, Listed = false, Loan = loan });
                if (!r.Ok) return r;
                m.Answer = true; m.Read = true;
                GameLog.Event(World.Calendar.Today, $"liste konuşması ({club.Name}): {p.Name} — menajer listeden çıkardı");
                return CommandResult.Success(loan ? $"{sur} is no longer available for loan — he leaves your office reassured." : $"{sur} is off the transfer list — he leaves your office reassured.");
            }
            m.Answer = false; m.Read = true;
            bool upset = MoraleModel.Unit(MoraleModel.Salt(seed, pid, day, MoraleModel.ItListUpset)) * 100 < c.ListUpsetChancePct;
            if (!upset)
            {
                GameLog.Event(World.Calendar.Today, $"liste konuşması ({club.Name}): {p.Name} — listede kaldı, kararı kabul etti (küsme olasılığı %{c.ListUpsetChancePct})");
                return CommandResult.Success($"{sur} accepts your decision.");
            }
            int drop = MoraleModel.Pick(c.ListUpsetDrop, MoraleModel.Salt(seed, pid, day, MoraleModel.ItListDrop));
            int w0 = c.ListUpsetWeeks != null && c.ListUpsetWeeks.Length > 0 ? c.ListUpsetWeeks[0] : 0, w1 = c.ListUpsetWeeks != null && c.ListUpsetWeeks.Length > 1 ? c.ListUpsetWeeks[1] : w0;
            int days = MoraleModel.Pick(new[] { w0 * 7, w1 * 7 }, MoraleModel.Salt(seed, pid, day, MoraleModel.ItListDays));
            int before = p.MoralePts;
            MoraleModel.ListUpsetStart(p, drop, days);
            Post(seat, InboxKind.Player, $"{p.Name} is unhappy", $"**{p.Name}** did not take it well: he is upset at being {(loan ? "made available for loan" : "transfer listed")} and his morale has dropped.\n\nHe will need time to get over it.", null, pid);
            GameLog.Event(World.Calendar.Today, $"liste konuşması ({club.Name}): {p.Name} — listede kaldı, KÜSTÜ (olasılık %{c.ListUpsetChancePct}): moral {before} → {p.MoralePts}, tavan {MoraleModel.ListUpsetCap(p)} (düşüş {drop}), süre {days} gün (listede değilken ×{c.ListUpsetOffListSpeed:0.##})");
            return CommandResult.Success($"{sur} is upset — his morale has dropped.");
        }

        // ---------- Kayıt konuşması: lig listesinde yer verilmeyen kaliteli oyuncu menajere gelir (tasarım "Kayıt dışı kalan oyuncu") ----------
        /// <summary>Kayıt konuşması sorusunun anahtarı (InboxMessage.ActionKey): "reg-talk:" + oyuncu. YES = NEXT WINDOW (sıradaki pencerede kaydedeceğim), NO = NOT IN MY PLANS.</summary>
        public const string AskRegTalk = "reg-talk:";
        private static string RegTalkKey(int playerId) => AskRegTalk + playerId;
        public static bool ParseRegTalk(string key, out int playerId) { playerId = 0; return key != null && key.StartsWith(AskRegTalk) && int.TryParse(key.Substring(AskRegTalk.Length), out playerId); }

        /// <summary>Kayıt konuşmasına gelebilir mi: A takımı oyuncusu, U21MaxAge yaşın üstünde (muaf değil), sakat değil, transfer / kiralık listesinde değil, satışı anlaşılmamış, nitelik yıldızı (BaseStars)
        /// RegTalkMinStars ve üstü; kayıt küskünü değil, kayıt sözü beklemiyor.</summary>
        private bool RegTalkEligible(Club club, Player p) =>
            p != null && club.PlayerIds.Contains(p.Id) && !Registration.Exempt(p) && !p.Injured && !p.TransferListed && !p.LoanListed && World.Leaving(p) == null
            && p.BaseStars >= GameConfig.Current.RegTalkMinStars - 1e-9 && !p.RegUpset && !p.RegPromised;

        /// <summary>Lig listesi gönderildi (SUBMIT): listede olmayan, konuşmaya gelebilecek (RegTalkEligible) her A takımı oyuncusunun geliş günü yazılır (bugün + RegTalkDelayDays; kura dünya seed'i + oyuncu + günden);
        /// listeye yazılanın bekleyen konuşması düşer. Avrupa listesi konuşma açmaz (karar: kayıt konuşması lig listesine göredir — FA Cup da o listeyle oynanır).</summary>
        private void RegTalksOnSubmit(int seat, Club hc, RegList l)
        {
            if (l != RegList.League) return;
            var c = GameConfig.Current; int day = World.Calendar.DayIndex, seed = World.Settings.Seed; var set = hc.Registered[(int)l];
            foreach (int id in hc.PlayerIds.OrderBy(x => x).ToList())
            {
                var p = World.GetPlayer(id); if (p == null) continue;
                if (set.Contains(id)) { p.RegTalkDay = 0; continue; }
                if (p.RegTalkDay != 0 || !RegTalkEligible(hc, p)) continue;
                if (seat >= 0 && seat < World.HumanSeats && Inbox[seat].Any(m => m.Answer == null && m.ActionKey == RegTalkKey(id))) continue;   // sorusu yanıt bekliyor
                p.RegTalkDay = day + Math.Max(1, MoraleModel.Pick(c.RegTalkDelayDays, MoraleModel.Salt(seed, id, day, MoraleModel.ItRegDelay)));
                GameLog.Event(World.Calendar.Today, $"kayıt konuşması ({hc.Name}): {p.Name} lig listesinde yok ({p.BaseStars:0.#}★) — konuşmaya gelecek (gün {p.RegTalkDay})");
            }
        }

        /// <summary>Gün başı, insan kulübünün her oyuncusu için (ListTalksDaily): kayıt küskünlüğü söner (MoraleModel.RegUpsetTick); dün transfer penceresi kapandıysa kayıt sözünün vadesi bir kapanış
        /// azalır — vadesi dolunca oyuncu lig listesindeyse söz tutulmuştur, değilse BOZULUR: oyuncu küser (moral tavanı RegPromiseBrokenDrop puan, RegUpsetWeeks haftada söner) ve menajere mesaj gider.
        /// Geliş günü gelen kayıt konuşması sorulur — oyuncu hâlâ listede değil ve konuşmaya gelebiliyorsa (değilse konuşma düşer); koltuk vekildeyse ya da otomatik oynatmada soru menajer dönene kadar bekler.</summary>
        private void RegTalkDue(Club club, Player p, int day, int seat, bool closedYesterday)
        {
            MoraleModel.RegUpsetTick(p);
            var c = GameConfig.Current; int seed = World.Settings.Seed;
            bool registered = club.Registered[(int)RegList.League].Contains(p.Id);
            if (p.RegPromised && closedYesterday && --p.RegPromiseCloses <= 0)
            {
                p.RegPromiseCloses = 0;
                if (registered || !club.PlayerIds.Contains(p.Id)) GameLog.Event(World.Calendar.Today, $"kayıt konuşması ({club.Name}): {p.Name} — söz tutuldu{(registered ? " (listede)" : " (A takımında değil)")}");
                else
                {
                    int drop = MoraleModel.Pick(c.RegPromiseBrokenDrop, MoraleModel.Salt(seed, p.Id, day, MoraleModel.ItRegBroken)), days = RegUpsetDaysPick(p.Id, day), before = p.MoralePts;
                    MoraleModel.RegUpsetStart(p, drop, days);
                    if (seat >= 0) Post(seat, InboxKind.Player, $"{p.Name} is unhappy", $"**{p.Name}** is furious: you promised him a place on the squad list in this transfer window and he is still not registered. His morale has dropped.\n\nHe will need time to get over it.", null, p.Id);
                    GameLog.Event(World.Calendar.Today, $"kayıt konuşması ({club.Name}): {p.Name} — söz BOZULDU (pencere kapandı, listede yok): moral {before} → {p.MoralePts}, tavan {MoraleModel.RegUpsetCap(p)} (düşüş {drop}), süre {days} gün");
                }
            }
            if (p.RegTalkDay == 0 || day < p.RegTalkDay) return;
            if (registered || !RegTalkEligible(club, p)) { p.RegTalkDay = 0; return; }   // listeye yazıldı, sakatlandı, listeye kondu, satıldı…: konuşma düşer
            if (seat < 0 || !SeatOccupied[seat] || SeatAway(seat) || AutoPlay) return;
            string list = Registration.Name(World, club, RegList.League);
            Ask(seat, InboxKind.Player, $"{p.Name} wants a word",
                $"**{p.Name}** has come to see you. He is not on the **{list}** squad list and wants to know why he has been left out.\n\nWhat will you tell him?",
                RegTalkKey(p.Id), p.Id);
            GameLog.Event(World.Calendar.Today, $"kayıt konuşması ({club.Name}): {p.Name} menajere geldi ({list} listesinde yok)");
            p.RegTalkDay = 0;
        }

        /// <summary>Kayıt küskünlüğünün süresi (gün): RegUpsetWeeks [en az, en çok] haftadan kura.</summary>
        private int RegUpsetDaysPick(int playerId, int day)
        {
            var c = GameConfig.Current; int w0 = c.RegUpsetWeeks != null && c.RegUpsetWeeks.Length > 0 ? c.RegUpsetWeeks[0] : 0, w1 = c.RegUpsetWeeks != null && c.RegUpsetWeeks.Length > 1 ? c.RegUpsetWeeks[1] : w0;
            return MoraleModel.Pick(new[] { w0 * 7, w1 * 7 }, MoraleModel.Salt(World.Settings.Seed, playerId, day, MoraleModel.ItRegDays));
        }

        /// <summary>Kayıt konuşmasının yanıtı (InboxReplyCommand; yanıt zorunlu soru). YES (NEXT WINDOW): oyuncu sözü RegTalkAcceptPct olasılıkla kabul eder — söz sıradaki pencerenin kapanışına kadardır
        /// (bugün pencere açıksa bu pencerenin kapanışı sayılmaz: RegPromiseCloses 2, değilse 1); kabul etmezse küser. NO (NOT IN MY PLANS): RegTalkNoUpsetPct olasılıkla küser, değilse kararı kabul eder.
        /// Küsme: moral tavanı RegUpsetDrop puan düşer, RegUpsetWeeks haftada söner; menajere oyuncu mesajı gider. Kura dünya seed'i + oyuncu + günden. Oyuncu artık kulüpte değilse ya da listeye
        /// yazıldıysa soru etkisiz kapanır.</summary>
        private CommandResult AnswerRegTalk(int seat, InboxMessage m, bool yes)
        {
            var club = World.GetHumanClub(seat);
            if (club == null || !ParseRegTalk(m.ActionKey, out int pid)) { m.Answer = yes; m.Read = true; return CommandResult.Success(); }
            var p = World.GetPlayer(pid);
            if (p == null || p.ClubId != club.Id || club.Registered[(int)RegList.League].Contains(pid)) { m.Answer = true; m.Read = true; return CommandResult.Success("He no longer needs an answer."); }
            m.Answer = yes; m.Read = true;
            var c = GameConfig.Current; int day = World.Calendar.DayIndex, seed = World.Settings.Seed; string sur = Surname(p.Name);
            if (yes)
            {
                bool accept = MoraleModel.Unit(MoraleModel.Salt(seed, pid, day, MoraleModel.ItRegAccept)) * 100 < c.RegTalkAcceptPct;
                if (accept)
                {
                    p.RegPromiseCloses = World.Calendar.TransferWindow(World.Calendar.Today).open ? 2 : 1;
                    GameLog.Event(World.Calendar.Today, $"kayıt konuşması ({club.Name}): {p.Name} — NEXT WINDOW, sözü kabul etti (olasılık %{c.RegTalkAcceptPct}); vade {p.RegPromiseCloses} pencere kapanışı");
                    return CommandResult.Success($"{sur} accepts — he expects to be registered by the end of the next transfer window.");
                }
                return RegTalkUpset(seat, club, p, day, $"**{p.Name}** does not believe you: he is upset at being left off the squad list and his morale has dropped.\n\nHe will need time to get over it.",
                                    $"NEXT WINDOW, inanmadı (kabul olasılığı %{c.RegTalkAcceptPct})");
            }
            bool upset = MoraleModel.Unit(MoraleModel.Salt(seed, pid, day, MoraleModel.ItRegUpset)) * 100 < c.RegTalkNoUpsetPct;
            if (!upset)
            {
                GameLog.Event(World.Calendar.Today, $"kayıt konuşması ({club.Name}): {p.Name} — NOT IN MY PLANS, kararı kabul etti (küsme olasılığı %{c.RegTalkNoUpsetPct})");
                return CommandResult.Success($"{sur} accepts your decision.");
            }
            return RegTalkUpset(seat, club, p, day, $"**{p.Name}** did not take it well: he is upset at being left out of your plans and his morale has dropped.\n\nHe will need time to get over it.",
                                $"NOT IN MY PLANS, KÜSTÜ (olasılık %{c.RegTalkNoUpsetPct})");
        }

        private CommandResult RegTalkUpset(int seat, Club club, Player p, int day, string body, string why)
        {
            var c = GameConfig.Current;
            int drop = MoraleModel.Pick(c.RegUpsetDrop, MoraleModel.Salt(World.Settings.Seed, p.Id, day, MoraleModel.ItRegDrop)), days = RegUpsetDaysPick(p.Id, day), before = p.MoralePts;
            MoraleModel.RegUpsetStart(p, drop, days);
            Post(seat, InboxKind.Player, $"{p.Name} is unhappy", body, null, p.Id);
            GameLog.Event(World.Calendar.Today, $"kayıt konuşması ({club.Name}): {p.Name} — {why}: moral {before} → {p.MoralePts}, tavan {MoraleModel.RegUpsetCap(p)} (düşüş {drop}), süre {days} gün");
            return CommandResult.Success($"{Surname(p.Name)} is upset — his morale has dropped.");
        }

        // ---------- Oynama süresi konuşması: oynamayan mutsuz oyuncu menajere gelir; söz (tasarım "Oynamayan mutsuz oyuncu") ----------
        /// <summary>Oynama süresi konuşması sorusunun anahtarı (InboxMessage.ActionKey): "play-talk:" + oyuncu. YES = söz ver (PROMISE HIM MORE GAMES), NO = sabretmesini iste (ASK HIM TO BE PATIENT).</summary>
        public const string AskPlayTalk = "play-talk:";
        private static string PlayTalkKey(int playerId) => AskPlayTalk + playerId;
        public static bool ParsePlayTalk(string key, out int playerId) { playerId = 0; return key != null && key.StartsWith(AskPlayTalk) && int.TryParse(key.Substring(AskPlayTalk.Length), out playerId); }

        /// <summary>Konuşmaya gelme olasılığı (%): bekleme süresi bittikten sonraki ilk kurada PlayTalkChancePct[0]; çekilen her kurada (Player.PlayTalkTries) PlayTalkChanceStepPct artar,
        /// en çok PlayTalkChancePct[1].</summary>
        public static double PlayTalkChance(Player p)
        {
            var c = GameConfig.Current; var a = c.PlayTalkChancePct;
            double lo = a != null && a.Length > 0 ? a[0] : 0, hi = a != null && a.Length > 1 ? a[1] : lo;
            return Math.Min(Math.Max(lo, hi), lo + c.PlayTalkChanceStepPct * Math.Max(0, p.PlayTalkTries));
        }

        /// <summary>Bekleme dilimi: oyuncunun nitelik yıldızının (Player.BaseStars — form yıldızı sayılmaz) aştığı PlayTalkStars eşiği sayısı (0 = ilk eşiğin altı).</summary>
        public static int PlayTalkTier(Player p)
        {
            var st = GameConfig.Current.PlayTalkStars; int tier = 0; double stars = p.BaseStars;
            if (st != null) foreach (var x in st) if (stars >= x - 1e-9) tier++;
            return tier;
        }

        /// <summary>Oyuncunun bekleme süresi aralığı (gün): diliminin PlayTalkWaitWeeksMin … PlayTalkWaitWeeksMax haftası (dizi kısaysa son değer; boşsa 0).</summary>
        public static (int min, int max) PlayTalkWaitRange(Player p)
        {
            var c = GameConfig.Current; int tier = PlayTalkTier(p);
            int At(int[] a) => a == null || a.Length == 0 ? 0 : Math.Max(0, a[Math.Min(tier, a.Length - 1)]);
            int lo = At(c.PlayTalkWaitWeeksMin) * 7, hi = At(c.PlayTalkWaitWeeksMax) * 7;
            return (Math.Min(lo, hi), Math.Max(lo, hi));
        }

        /// <summary>Bekleme süresi (gün): aralıktan kurayla (MoraleModel.Pick).</summary>
        private static int PlayTalkWaitDays(Player p, long salt) { var (lo, hi) = PlayTalkWaitRange(p); return MoraleModel.Pick(new[] { lo, hi }, salt); }

        /// <summary>Resmî maçtan sonra (ApplyResult; MoraleModel.AfterMatch seriyi ve oynama süresi mutluluğunu güncelledikten sonra), insan kulüplerinin A takımı oyuncuları:
        /// (1) küskün oyuncu oynadıysa (MoraleMinMinutes ve üstü) moral tavanı bir basamak yükselir; (2) sözü olan oyuncunun penceresi sayılır — oynadıysa gereken maç ve pencere birer düşer, oynamadıysa yalnız
        /// pencere (sakat ya da bu maçın cezalısıysa düşmez); gereken maç bitince söz TUTULMUŞTUR (moral PromiseKeptBoost artar, mesaj), kalan maç gerekenden azalınca BOZULMUŞTUR (oyuncu küser: tavan
        /// PromiseBrokenDrop düşer, mesaj); (3) oynamayan, oynama süresinden mutsuz (Unhappy) saha oyuncusu — sakat / cezalı değil, sözü, küskünlüğü, bekleyen konuşması ya da yanıtsız sorusu yok:
        /// bekleme süresi çekilmemişse yıldızından çekilir (PlayTalkWaitDays → Player.PlayTalkFrom; mutsuz olduğu maç); süre dolmadıysa bekler; dolduysa PlayTalkChance olasılıkla konuşmaya gelir
        /// (geliş günü yazılır; ListTalksDaily sorar) ve kura sayacı artar. Mutsuzluğu geçen oyuncunun (oynadı) bekleme süresi ve kura sayacı sıfırlanır. Kuralar maç + oyuncudan.</summary>
        private void PlayTalksAfterMatch(Match m, MatchReport r)
        {
            if (m.Competition == CompetitionKind.Friendly) return;
            var c = GameConfig.Current; long ms = MoraleModel.MatchSalt(World, m); int day = World.Calendar.DayIndex;
            for (int team = 0; team < 2; team++)
            {
                var club = World.GetClub(team == 0 ? m.HomeClubId : m.AwayClubId); if (club == null || !club.IsHuman) continue;
                int seat = club.Seat; bool hasSeat = seat >= 0 && seat < World.HumanSeats && SeatOccupied[seat];
                var played = r.Players.Where(pm => pm.Team == team).ToDictionary(pm => pm.PlayerId);
                foreach (var p in World.PlayersOf(club).ToList())
                {
                    played.TryGetValue(p.Id, out var pm);
                    var time = MoraleModel.Participation(p, m, pm, r.TotalSeconds);
                    if (time == MoraleModel.PlayingTime.Unavailable) continue;
                    bool app = time == MoraleModel.PlayingTime.Appearance;
                    long ps = MoraleModel.Salt(ms, p.Id);
                    if (app && p.PlayUpset)
                    {
                        MoraleModel.PlayUpsetOnAppearance(p);
                        GameLog.Event(World.Calendar.Today, $"oynama süresi ({club.Name}): {p.Name} oynadı — küskünlük tavanı {(p.PlayUpset ? MoraleModel.PlayUpsetCap(p).ToString() : "kalktı")}");
                    }
                    if (p.Promised)
                    {
                        if (app) { p.PromiseNeed--; p.PromiseLeft--; } else p.PromiseLeft--;
                        if (p.PromiseNeed <= 0)
                        {
                            p.PromiseLeft = 0; p.PromiseNeed = 0;
                            int boost = MoraleModel.Pick(c.PromiseKeptBoost, MoraleModel.Salt(ps, MoraleModel.ItPromiseKept)); MoraleModel.Set(p, p.MoralePts + boost);
                            if (hasSeat) Post(seat, InboxKind.Player, $"{p.Name}: promise kept", $"**{p.Name}** is pleased: you promised him more games and kept your word.", null, p.Id);
                            GameLog.Event(World.Calendar.Today, $"oynama süresi ({club.Name}): {p.Name} — söz TUTULDU (moral +{boost} → {p.MoralePts})");
                        }
                        else if (p.PromiseLeft < p.PromiseNeed)
                        {
                            p.PromiseLeft = 0; p.PromiseNeed = 0; int before = p.MoralePts;
                            int drop = MoraleModel.Pick(c.PromiseBrokenDrop, MoraleModel.Salt(ps, MoraleModel.ItPromiseBroken)), games = Math.Max(1, MoraleModel.Pick(c.PlayUpsetGames, MoraleModel.Salt(ps, MoraleModel.ItPlayGames)));
                            MoraleModel.PlayUpsetStart(p, drop, games);
                            if (hasSeat) Post(seat, InboxKind.Player, $"{p.Name}: promise broken", $"**{p.Name}** feels you broke your promise of more games: he is upset and his morale has dropped.\n\nOnly playing will bring him round.", null, p.Id);
                            GameLog.Event(World.Calendar.Today, $"oynama süresi ({club.Name}): {p.Name} — söz BOZULDU: moral {before} → {p.MoralePts}, tavan {MoraleModel.PlayUpsetCap(p)} (düşüş {drop}), {games} maç oynayınca kalkar");
                        }
                        continue;
                    }
                    if (p.PlayingTimeHappiness != Happiness.Unhappy) { p.PlayTalkFrom = 0; p.PlayTalkTries = 0; }   // mutsuzluğu geçti (oynadı): bekleme ve kura baştan
                    if (app) continue;
                    if (p.PlayTalkDay != 0 || p.PlayUpset || p.IsGoalkeeper || p.PlayingTimeHappiness != Happiness.Unhappy || World.Leaving(p) != null) continue;
                    if (hasSeat && Inbox[seat].Any(x => x.Answer == null && x.ActionKey == PlayTalkKey(p.Id))) continue;   // sorusu yanıt bekliyor
                    if (p.PlayTalkFrom == 0)
                    {   // mutsuz olduğu maç: bekleme süresi yıldızından çekilir (klası yüksek oyuncu daha kısa bekler); kura süre dolunca başlar
                        int wait = PlayTalkWaitDays(p, MoraleModel.Salt(ps, MoraleModel.ItPlayWait));
                        p.PlayTalkFrom = Math.Max(1, day + wait); p.PlayTalkTries = 0;
                        GameLog.Event(World.Calendar.Today, $"oynama süresi ({club.Name}): {p.Name} mutsuz ({p.BaseStars:0.0}★, {p.BenchRun} maçtır oynamıyor) — bekleme {wait} gün (gün {p.PlayTalkFrom}); sonra kura başlar");
                        continue;
                    }
                    if (day < p.PlayTalkFrom) continue;   // bekleme süresi dolmadı
                    double pct = PlayTalkChance(p);
                    bool comes = MoraleModel.Unit(MoraleModel.Salt(ps, MoraleModel.ItPlayTalk)) * 100 < pct;
                    p.PlayTalkTries++;
                    if (comes) p.PlayTalkDay = day + Math.Max(1, MoraleModel.Pick(c.PlayTalkDelayDays, MoraleModel.Salt(ps, MoraleModel.ItPlayDelay)));
                    GameLog.Event(World.Calendar.Today, $"oynama süresi ({club.Name}): {p.Name} mutsuz, {p.BenchRun} maçtır oynamıyor — {p.PlayTalkTries}. kura, olasılık %{pct:0.#} → {(comes ? $"konuşmaya gelecek (gün {p.PlayTalkDay})" : "gelmedi")}");
                }
            }
        }

        /// <summary>Gün başı (ListTalksDaily): günü gelen oynama süresi konuşması sorulur — oyuncu hâlâ A takımında, mutsuz, sözsüz, küskün değil ve satışı anlaşılmamışsa (değilse konuşma düşer);
        /// koltuk vekildeyse ya da otomatik oynatmada soru menajer dönene kadar bekler.</summary>
        private void PlayTalkDue(Club club, Player p, int day, int seat)
        {
            if (p.PlayTalkDay <= 0) return;
            if (!club.PlayerIds.Contains(p.Id) || p.PlayingTimeHappiness != Happiness.Unhappy || p.Promised || p.PlayUpset || World.Leaving(p) != null) { p.PlayTalkDay = 0; return; }
            if (p.Injured || day < p.PlayTalkDay || seat < 0 || !SeatOccupied[seat] || SeatAway(seat) || AutoPlay) return;
            Ask(seat, InboxKind.Player, $"{p.Name} is unhappy with his playing time",
                $"**{p.Name}** has come to see you. He has hardly played in the last **{p.BenchRun}** matches and wants to know why he is not getting enough games.\n\nWill you promise him more playing time?",
                PlayTalkKey(p.Id), p.Id);
            GameLog.Event(World.Calendar.Today, $"oynama süresi ({club.Name}): {p.Name} menajere geldi ({p.BenchRun} maçtır oynamıyor)");
            p.PlayTalkDay = 0;
        }

        /// <summary>Oynama süresi konuşmasının yanıtı (InboxReplyCommand; yanıt zorunlu soru). YES — SÖZ: sonraki PromiseMatches resmî maçın en az PromiseApps'inde oynatılacak (PlayTalksAfterMatch sayar);
        /// moral değişmez, kadro listesinde Prm rozeti. NO — SABIR: PlayUpsetChancePct olasılıkla küser (moral tavanı PlayUpsetDrop düşer; PlayUpsetGames maç oynayınca kalkar, zamanla sönmez), menajere
        /// oyuncu mesajı gider; değilse sabreder ve bekleme süresi yıldızından yeniden çekilir (kura o süre dolunca baştan başlar). Kura dünya seed'i + oyuncu + günden. Oyuncu kulüpten ayrıldıysa soru etkisiz kapanır.</summary>
        private CommandResult AnswerPlayTalk(int seat, InboxMessage m, bool yes)
        {
            var club = World.GetHumanClub(seat);
            if (club == null || !ParsePlayTalk(m.ActionKey, out int pid)) { m.Answer = yes; m.Read = true; return CommandResult.Success(); }
            var p = World.GetPlayer(pid);
            if (p == null || p.ClubId != club.Id) { m.Answer = false; m.Read = true; return CommandResult.Success("He is no longer at the club."); }
            string sur = Surname(p.Name); var c = GameConfig.Current; int day = World.Calendar.DayIndex, seed = World.Settings.Seed;
            m.Answer = yes; m.Read = true;
            if (yes)
            {
                p.PromiseLeft = Math.Max(1, c.PromiseMatches); p.PromiseNeed = Math.Max(1, Math.Min(c.PromiseApps, p.PromiseLeft)); p.PlayTalkFrom = 0; p.PlayTalkTries = 0;
                GameLog.Event(World.Calendar.Today, $"oynama süresi ({club.Name}): {p.Name} — SÖZ verildi: sonraki {p.PromiseLeft} resmî maçın {p.PromiseNeed}'inde oynayacak");
                return CommandResult.Success($"{sur} takes you at your word — {p.PromiseNeed} of the next {p.PromiseLeft} matches.");
            }
            bool upset = MoraleModel.Unit(MoraleModel.Salt(seed, pid, day, MoraleModel.ItPlayUpset)) * 100 < c.PlayUpsetChancePct;
            if (!upset)
            {
                int wait = PlayTalkWaitDays(p, MoraleModel.Salt(seed, pid, day, MoraleModel.ItPlayWait));
                p.PlayTalkFrom = Math.Max(1, day + wait); p.PlayTalkTries = 0;
                GameLog.Event(World.Calendar.Today, $"oynama süresi ({club.Name}): {p.Name} — söz verilmedi, sabredecek (küsme olasılığı %{c.PlayUpsetChancePct}); {wait} gün bekler (gün {p.PlayTalkFrom}), sonra kura yeniden başlar");
                return CommandResult.Success($"{sur} accepts that he has to be patient.");
            }
            int drop = MoraleModel.Pick(c.PlayUpsetDrop, MoraleModel.Salt(seed, pid, day, MoraleModel.ItPlayDrop)), games = Math.Max(1, MoraleModel.Pick(c.PlayUpsetGames, MoraleModel.Salt(seed, pid, day, MoraleModel.ItPlayGames)));
            int before = p.MoralePts;
            MoraleModel.PlayUpsetStart(p, drop, games);
            Post(seat, InboxKind.Player, $"{p.Name} is unhappy", $"**{p.Name}** did not take it well: he is upset about his lack of games and his morale has dropped.\n\nOnly playing will bring him round.", null, pid);
            GameLog.Event(World.Calendar.Today, $"oynama süresi ({club.Name}): {p.Name} — söz verilmedi, KÜSTÜ (olasılık %{c.PlayUpsetChancePct}): moral {before} → {p.MoralePts}, tavan {MoraleModel.PlayUpsetCap(p)} (düşüş {drop}), {games} maç oynayınca kalkar");
            return CommandResult.Success($"{sur} is upset — his morale has dropped.");
        }

        /// <summary>Yanıt bekleyen tek bedelli satış teklifinin (Yes / No sorusu, ActionKey "sale-offer:") yanıtı: YES → anlaşma (pencere açıksa bugün gider, değilse açılışta); NO → reddedildi
        /// (kulüp SaleRebidDays gün sonra yeniden gelebilir). Yapay zekâ kulüplerinin teklifleri teklif sayfasında yanıtlanır (GameSession.Sales.cs).</summary>
        private CommandResult AnswerSaleOffer(int seat, InboxMessage m, bool yes)
        {
            int id = int.TryParse(m.ActionKey.Substring(AskSaleOffer.Length), out var v) ? v : -1;
            var deal = World.Deals.FirstOrDefault(d => d.Sale && d.Id == id && d.Seat == seat);
            if (deal == null || deal.Status != DealStatus.Talks) return CommandResult.Success("This offer is no longer open.");
            var p = World.GetPlayer(deal.PlayerId); var buyer = World.GetClub(deal.BuyerClubId); var club = World.GetHumanClub(seat);
            if (!yes || p == null || buyer == null || club == null || p.ClubId != club.Id)
            {
                deal.Status = DealStatus.Cancelled;
                GameLog.Event(World.Calendar.Today, $"satış teklifi REDDEDİLDİ ({buyer?.Name} → {club?.Name}): {p?.Name} {Money.Format(deal.Fee)}");
                return CommandResult.Success($"{buyer?.Name} have been told no.");
            }
            deal.Status = DealStatus.Agreed; deal.AgreedOn = World.Calendar.Today;
            deal.CompletesOn = TransferJoinDate();
            GameLog.Event(World.Calendar.Today, $"satış ANLAŞMA ({club.Name} → {buyer.Name}): {p.Name} {Money.Format(deal.Fee)}; gidiş {deal.CompletesOn:dd.MM.yyyy}");
            if (deal.CompletesOn.Value.Date <= World.Calendar.Today.Date) { CompleteSale(deal); SigningNews(deal); return CommandResult.Success($"{Surname(p.Name)} has joined {buyer.Name}: {Money.Format(deal.Fee)} received."); }
            SigningNews(deal);
            return CommandResult.Success($"Agreed — {Surname(p.Name)} leaves for {buyer.Name} on {deal.CompletesOn:d MMMM}; {Money.Format(deal.Fee)} arrives then.");
        }

        /// <summary>Satışı tamamlar: oyuncu bütün taktik kadrolarından çıkar, yapay zekâ kulübüne geçer; peşin bonservis insan kulübünün kasasına girer ve transfer bütçesine (sınır) eklenir (Players Sold),
        /// yapay zekânın kasasından çıkar; teklifle anlaşılan satışta (BidId) ek kalemler yükümlülüğe çevrilir (taksit, koşullu ödeme, satış payı — CreateObligations) ve teklif Completed olur; mesaj.</summary>
        private void CompleteSale(TransferDeal deal)
        {
            var p = World.GetPlayer(deal.PlayerId); var buyer = World.GetClub(deal.BuyerClubId); var club = deal.SellerClubId.HasValue ? World.GetClub(deal.SellerClubId.Value) : null;
            if (p == null || buyer == null || club == null || p.ClubId != club.Id) { deal.Status = DealStatus.Cancelled; return; }
            foreach (var t in club.Tactics) if (t.Lineup != null && t.Lineup.SlotOf(p.Id) != "-") { t.Lineup.Drop(p.Id); t.Lineup.RenumberBench(); }
            var oldClauses = p.Clauses;   // eski sözleşmenin kalemleri kulüple birlikte biter (oyuncunun satış payı aşağıda ödenir)
            var bid = deal.BidId != 0 ? GetBid(deal.BidId) : null;
            long saleFee = bid?.Agreed != null ? bid.Agreed.Guaranteed : deal.Fee;   // garanti bonservis (peşin + taksitler): önceki transferin ve sözleşmenin satış payları bunun üzerinden
            World.MovePlayer(p, buyer); p.JoinedOn = World.Calendar.Today; p.Clauses = new List<ContractItem>();
            p.TransferListed = false; p.AskingPrice = 0; p.LoanListed = false; p.OfferedOn = null; p.OfferPrice = 0; p.Number = 0;
            bool swapLeg = ExchangeParentId(bid) != 0;   // takas bacağı: bonservis yok — defter satırı yazılmaz, mesaj "satıldı" demez
            if (!swapLeg) Finance.BookTransfer(club, World.Calendar.Today, FinanceKind.PlayersSold, deal.Fee, p.Name + " to " + buyer.Name);   // satış kasaya tam, transfer bütçesine (sınır) SaleToTransferBudgetPct kadar
            if (!swapLeg) Finance.Book(buyer, World.Calendar.Today, FinanceKind.TransferFees, -deal.Fee, null, p.Name + " from " + club.Name);   // alan yapay zekâ kulübünün kasasından
            ObligationsOnSale(p, club, saleFee);   // önceki transferinin satış payı / kâr payı (TransferObligation)
            ContractSellOn(p, club, saleFee, oldClauses);   // sözleşmesindeki satış payı oyuncuya
            if (bid?.Agreed != null) { CreateObligations(bid, p, buyer, club); bid.Status = BidStatus.Completed; }   // teklifin ek kalemleri: alan kulüp öder
            AiBoughtFromHuman(buyer, p, saleFee);   // alan yapay zekâ kulübünün sanal bütçesinden (Sim.AiClubs)
            SquadNumbers.AssignOne(World, buyer, p);
            deal.Status = DealStatus.Completed;
            if (deal.Seat >= 0 && deal.Seat < World.HumanSeats && SeatOccupied[deal.Seat])
                if (swapLeg) Post(deal.Seat, InboxKind.Transfer, $"{p.Name} joins {buyer.Name}", $"**{p.Name}** completed his move to **{buyer.Name}** today as part of the exchange for **{World.GetPlayer(GetBid(ExchangeParentId(bid))?.PlayerId ?? 0)?.Name}**.", playerId: p.Id);
                else Post(deal.Seat, InboxKind.Transfer, $"{p.Name} sold to {buyer.Name}", $"**{p.Name}** completed his move to **{buyer.Name}** today: **{Money.Format(deal.Fee)}** received{(bid?.Agreed != null && bid.Agreed.Items.Count > 0 ? " up front (" + TransferAi.Describe(bid.Agreed) + ")" : "")} — overall balance now {Money.Format(club.Balance)}, transfer budget {Money.Format(club.TransferBudget)}; his wage of {Money.Format(p.Wage)} a year leaves the bill from next month.", playerId: p.Id);
            GameLog.Event(World.Calendar.Today, $"satış TAMAMLANDI ({club.Name} → {buyer.Name}): {p.Name} {Money.Format(deal.Fee)}; kasa {Money.Format(club.Balance)}, transfer bütçesi {Money.Format(club.TransferBudget)}");
        }

        /// <summary>Anlaşılmış transferi tamamlar: oyuncu kadroya girer, maaş ve sözleşme yazılır, bonservis kasadan çıkar (transfer bütçesinden anlaşma günü ayrılmıştı) ve satan kulübün kasasına geçer, mesaj.</summary>
        private void CompleteDeal(TransferDeal deal)
        {
            var p = World.GetPlayer(deal.PlayerId); var club = World.GetClub(deal.BuyerClubId);
            if (p == null || club == null) { deal.Status = DealStatus.Cancelled; return; }
            var from = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value) : null;
            var bid = deal.BidId != 0 ? GetBid(deal.BidId) : null;
            if (bid != null && (from == null || from.Id != bid.SellerClubId))   // oyuncu bu arada kulüp değiştirmiş: anlaşma düşer, ayrılan bütçe geri döner
            {
                deal.Status = DealStatus.Cancelled; bid.Status = BidStatus.Lapsed; club.TransferBudget += (bid.Agreed?.Guaranteed ?? deal.Fee) + (deal.Agreed?.OnSigning ?? 0);
                if (deal.Seat >= 0 && deal.Seat < World.HumanSeats && SeatOccupied[deal.Seat]) Post(deal.Seat, InboxKind.Transfer, $"{p.Name}: transfer off", $"**{p.Name}** is no longer a {World.GetClub(bid.SellerClubId)?.Name} player — the agreed transfer is off and the money set aside returns to your transfer budget.", playerId: p.Id);
                return;
            }
            if (bid == null && deal.PreContract && from != null && from.Id != deal.SellerClubId.Value)   // ön sözleşme: oyuncu bu arada başka kulübe geçmiş — anlaşma düşer, ayrılan bütçe geri döner
            {
                deal.Status = DealStatus.Cancelled; club.TransferBudget += deal.Agreed?.OnSigning ?? 0;
                if (deal.Seat >= 0 && deal.Seat < World.HumanSeats && SeatOccupied[deal.Seat]) Post(deal.Seat, InboxKind.Transfer, $"{p.Name}: pre-contract off", $"**{p.Name}** has moved to {from.Name} — the pre-contract is off and the money set aside returns to your transfer budget.", playerId: p.Id);
                return;
            }
            if (from != null && from.IsHuman) foreach (var t in from.Tactics) if (t.Lineup != null && t.Lineup.SlotOf(p.Id) != "-") { t.Lineup.Drop(p.Id); t.Lineup.RenumberBench(); }   // insan satıcı: oyuncu bütün taktik kadrolarından çıkar
            long saleFee = bid?.Agreed != null ? bid.Agreed.Guaranteed : deal.Fee;
            var oldClauses = p.Clauses;   // eski sözleşmenin kalemleri kulüple birlikte biter (oyuncunun satış payı aşağıda ödenir)
            World.MovePlayer(p, club); p.JoinedOn = World.Calendar.Today;
            p.TransferListed = false; p.AskingPrice = 0; p.LoanListed = false; p.OfferedOn = null; p.OfferPrice = 0; p.Number = 0;
            p.Wage = deal.Wage;
            p.ContractUntil = World.SeasonYear + deal.Years;   // sezon sonu Haziran: katıldığı sezonun başlangıç yılı + yıl
            p.Clauses = deal.Agreed != null ? deal.Agreed.Items.Select(i => i.Clone()).ToList() : new List<ContractItem>();   // yeni sözleşmenin primleri ve maddeleri
            if (deal.Fee > 0) Finance.BookTransfer(club, World.Calendar.Today, FinanceKind.TransferFees, -deal.Fee, p.Name + (from != null ? " from " + from.Name : ""), limit: false);   // kasadan katılım günü (sınırdan anlaşma günü ayrılmıştı)
            if (deal.Agreed != null && deal.Agreed.SigningFee > 0) Finance.BookTransfer(club, World.Calendar.Today, FinanceKind.TransferFees, -deal.Agreed.SigningFee, p.Name + " (signing-on fee)", limit: false);   // imza parası oyuncuya
            if (deal.Agreed != null && deal.Agreed.AgentFee > 0) Finance.BookTransfer(club, World.Calendar.Today, FinanceKind.TransferFees, -deal.Agreed.AgentFee, p.Name + " (agent fee)", limit: false);   // menajer ücreti
            if (from != null && deal.Fee > 0) Finance.BookTransfer(from, World.Calendar.Today, FinanceKind.PlayersSold, deal.Fee, p.Name + " to " + club.Name);   // satan kulübün kasasına (insansa sınırına da)
            club.KnownPlayerIds.Add(p.Id); club.ShortlistIds.Remove(p.Id);
            ObligationsOnSale(p, from, saleFee);   // satan kulübün bu oyuncudaki satış payı / kâr payı borcu (önceki transferinden)
            ContractSellOn(p, from, saleFee, oldClauses);   // eski sözleşmesindeki satış payı oyuncuya
            if (bid != null && from != null) { CreateObligations(bid, p, club, from); bid.Status = BidStatus.Completed; }
            if (from != null && !from.IsHuman && club.IsHuman) AiSoldToHuman(from, p, saleFee);   // satan yapay zekâ kulübünün sanal bütçesine; yerine alım hakkı (Sim.AiClubs)
            SquadNumbers.AssignOne(World, club, p);
            deal.Status = DealStatus.Completed;
            if (from != null && from.IsHuman && from.Seat >= 0 && from.Seat < World.HumanSeats && SeatOccupied[from.Seat])
                if (ExchangeParentId(bid) != 0) Post(from.Seat, InboxKind.Transfer, $"{p.Name} joins {club.Name}", $"**{p.Name}** completed his move to **{club.Name}** today as part of the exchange for **{World.GetPlayer(GetBid(ExchangeParentId(bid))?.PlayerId ?? 0)?.Name}**.", playerId: p.Id);
                else Post(from.Seat, InboxKind.Transfer, $"{p.Name} sold to {club.Name}", $"**{p.Name}** completed his move to **{club.Name}** today: **{Money.Format(deal.Fee)}** received{(bid?.Agreed != null && bid.Agreed.Items.Count > 0 ? " up front (" + TransferAi.Describe(bid.Agreed) + ")" : "")} — overall balance now {Money.Format(from.Balance)}, transfer budget {Money.Format(from.TransferBudget)}.", playerId: p.Id);
            if (deal.Seat >= 0 && deal.Seat < World.HumanSeats && SeatOccupied[deal.Seat])
                Post(deal.Seat, InboxKind.Transfer, $"{p.Name} has joined {club.Name}", $"**{p.Name}** completed his move from {from?.Name ?? "free agency"} today: **{Money.Format(deal.Fee + (deal.Agreed?.OnSigning ?? 0))}** paid{(deal.Agreed != null && deal.Agreed.OnSigning > 0 ? $" ({Money.Format(deal.Fee)} fee, {Money.Format(deal.Agreed.SigningFee)} signing-on fee, {Money.Format(deal.Agreed.AgentFee)} agent fee)" : "")}, contract to **June {p.ContractUntil}** at **{Money.Format(deal.Wage)}** a year. He is available for selection — pick him on the Squad page.", playerId: p.Id);
            GameLog.Event(World.Calendar.Today, $"transfer TAMAMLANDI ({club.Name} ← {p.Name}, {from?.Name ?? "serbest"}): {Money.Format(deal.Fee)}");
        }

        // ---------- Transfer penceresinin son günü ve pencere dışı katılım (karar) ----------
        private bool _deadlineClosing;   // son gün akşamının işlemi sürüyor (TransferDeadlineEvening): gün içi kısaltmalar işlemez
        /// <summary>Bugün transfer penceresinin son açık günü mü (kapanış olayı yarın).</summary>
        public bool DeadlineDay { get { var t = World.Calendar.Today.Date; var tw = World.Calendar.TransferWindow(t); return tw.open && tw.closes.HasValue && tw.closes.Value.Date == t.AddDays(1); } }
        /// <summary>Son gün, gün içi: bekleme yok — kulüple anlaşınca oyuncunun menajeri hemen gelir, sözleşme imzalanınca onay sorusu hemen sorulur, satışta oyuncunun sözleşme sonucu hemen belli olur.</summary>
        private bool DeadlineRush => !_deadlineClosing && DeadlineDay;
        /// <summary>Bugünden sonraki ilk pencere açılışı: takvimdeki olay; takvimde yoksa beklenen açılış — sıradaki sezon başı (yaz penceresi) ya da 1 Ocak (kış), hangisi önceyse.
        /// Sezon geçişi takvimi kurana kadar pencere dışında onaylanan transferin katılım günü budur; transfer ancak pencere gerçekten açıkken gerçekleşir (CompleteDueDeals).</summary>
        public DateTime NextWindowOpening()
        {
            var today = World.Calendar.Today.Date; DateTime? ev = null;
            foreach (var e in World.Calendar.Events) if (e.Type == CalendarEventType.TransferWindowOpen && e.Date.Date > today && (ev == null || e.Date.Date < ev)) ev = e.Date.Date;
            if (ev.HasValue) return ev.Value;
            var st = World.Settings.SeasonStart.Date; var summer = new DateTime(today.Year, st.Month, st.Day); if (summer <= today) summer = summer.AddYears(1);
            var winter = new DateTime(today.Year + 1, 1, 1);
            return summer < winter ? summer : winter;
        }
        /// <summary>Bugün onaylanan transferin gerçekleşeceği gün: pencere açıksa bugün, değilse sıradaki açılış (NextWindowOpening).</summary>
        public DateTime TransferJoinDate() { var today = World.Calendar.Today.Date; return World.Calendar.TransferWindow(today).open ? today : NextWindowOpening(); }

        /// <summary>Gün ilerleyince: katılım günü gelen anlaşmalar tamamlanır.</summary>
        private void CompleteDueDeals()
        {
            if (!World.Calendar.TransferWindow(World.Calendar.Today).open) return;   // pencere kapalıyken hiçbir transfer gerçekleşmez: onaylanan iş sıradaki açılışı bekler
            foreach (var deal in World.Deals.Where(d => d.Status == DealStatus.Agreed && d.CompletesOn.HasValue && d.CompletesOn.Value.Date <= World.Calendar.Today.Date).ToList()) { if (ExchangeHold(deal)) continue; if (deal.Sale) CompleteSale(deal); else CompleteDeal(deal); }   // takasın bacağı tek başına tamamlanmaz
        }

        // ---------- Maç günü (§9.2): günün maçları, sonuçların işlenmesi, maç içi komut kayıtları ----------
        /// <summary>Günün tüm maçları (lig, Avrupa, FA Cup, hazırlık, arka plan ligleri — ligler tarih dizininden: League.On); sıra deterministik (yarışma, tur, ev sahibi id).</summary>
        public List<Match> MatchesOn(DateTime day) => World.MainMatches().Where(m => m.Date.Date == day.Date).Concat(World.Leagues.SelectMany(l => l.On(day))).OrderBy(m => (int)m.Competition).ThenBy(m => m.Round).ThenBy(m => m.Leg).ThenBy(m => m.HomeClubId).ToList();
        /// <summary>Günün ekranda gösterilen maçları: arka plan ligleri dışındakiler (günün maçları, son skorlar, maç ekranının öteki maçları — arka plan liglerinin sonuçları haftada bir yayımlanır).</summary>
        public List<Match> MainMatchesOn(DateTime day) => World.MainMatches().Where(m => m.Date.Date == day.Date).OrderBy(m => (int)m.Competition).ThenBy(m => m.Round).ThenBy(m => m.Leg).ThenBy(m => m.HomeClubId).ToList();
        /// <summary>Bütün yarışmaların maçları (lig, Avrupa, kupa, hazırlık, Championship) — çizilmiş olanlar; kupa turları çekildikçe eklenir.</summary>
        public IEnumerable<Match> AllMatches() => World.AllMatches();
        /// <summary>Otomatik oynatma (deneme kipi, AutoPlayCommand): açıkken insan kulüplerinin maç kadrosunu yapay zekâ kurar, CONTINUE kilitsiz ilerler. Oturum düzeyinde, kayda girmez.</summary>
        public bool AutoPlay { get; private set; }
        /// <summary>Bugünden itibaren oynanmamış maçı olan ilk gün (INSTANT RESULT hedefi); yoksa null. Arka plan ligleri sayılmaz (her gün maçları vardır).</summary>
        public DateTime? NextMatchDate() { DateTime? best = null; foreach (var m in World.MainMatches()) if (!m.Played && m.Date.Date >= World.Calendar.Today.Date && (best == null || m.Date.Date < best)) best = m.Date.Date; return best; }
        /// <summary>Sezonda oynanacak maç kaldı mı: çizilmiş oynanmamış maç ya da bitmemiş kupa / Avrupa yarışması / Championship play-off'u (sonraki turu henüz çekilmemiş olabilir) — RUN SEASON bitiş koşulu.</summary>
        public bool SeasonMatchesLeft => AllMatches().Any(m => !m.Played) || (World.FaCup != null && World.FaCup.Stage != CupStage.Finished) || (World.LeagueCup != null && World.LeagueCup.Stage != LeagueCupStage.Finished)
            || (World.CommunityShield != null && !World.CommunityShield.Finished) || World.EuroCompetitions.Any(c => c.Stage != EuroStage.Finished)
            || (World.ChampionshipFixture != null && World.ChampionshipClubIds.Count >= Promotion.Direct + ChampionshipPlayoff.Teams && (World.ChampionshipPlayoff == null || World.ChampionshipPlayoff.Stage != PlayoffStage.Finished));

        /// <summary>Kulübün bugünkü maçı (oynanmamış) ya da null.</summary>
        public Match MatchToday(int clubId) => MatchesOn(World.Calendar.Today).FirstOrDefault(m => !m.Played && (m.HomeClubId == clubId || m.AwayClubId == clubId));
        /// <summary>Kulübün sıradaki (oynanmamış, bugün ya da sonra) maçı; yoksa null.</summary>
        public Match NextMatch(int clubId) => World.MatchesOf(clubId).Where(m => !m.Played && m.Date.Date >= World.Calendar.Today.Date).OrderBy(m => m.Date).ThenBy(m => (int)m.Competition).FirstOrDefault();
        /// <summary>Sıradaki maçın yedek sınırı (Lineup.BenchFor: UEFA 12, öbürleri 9; sıradaki maç yoksa 9) — Tactics'in yedek şeridi bu kadar yer gösterir.</summary>
        public int BenchLimit(int clubId) => Sim.Lineup.BenchFor(NextMatch(clubId)?.Competition ?? CompetitionKind.SuperLig);

        /// <summary>Bir maçın motor girdileri: insan kulübü etkin taktiğiyle (kadro sorunluysa aynı dizilişle Quick Pick), yapay zekâ AiTactics ile; VEKİL maçında (CaretakerMatch) insan kulübü etkin taktiğiyle,
        /// kadrosu Lineup.Caretaker ile ve motorda yapay zekâ olarak (Human = false: değişiklik, mentalite, talimat AiManage'de; taban menajerin mentalitesi ve talimatları). Deterministik.
        /// BAŞLAMA VURUŞUNDAN SONRA günün ana maçlarında DONDURULMUŞ girdiyi verir (<see cref="FreezeAtKickoff"/>): canlı ekran ve gün sonu tekrarı aynı nesneleri alır, dünya sonradan değişse de.</summary>
        public (MatchTeamInput home, MatchTeamInput away, int seed) MatchInputs(Match m)
        {
            if (m != null && _frozenInputs.TryGetValue(m.Key, out var fz)) return fz;
            if (!_kickoffDone && _kickoffStamp != 0) { FreezeAtKickoff(); if (m != null && _frozenInputs.TryGetValue(m.Key, out fz)) return fz; }   // yeni yüklenmiş kopya (damgası host'tan geldi): başlama vuruşu geçmiş — şimdi dondurulur
            return BuildMatchInputs(m);
        }
        /// <summary>Girdileri o anki dünyadan kurar (MatchInputs'un asıl işi).</summary>
        private (MatchTeamInput home, MatchTeamInput away, int seed) BuildMatchInputs(Match m)
        {
            var hc = World.GetClub(m.HomeClubId); var ac = World.GetClub(m.AwayClubId);
            Attendance.Settle(World, m);   // olağan akışta günün başında kesinleşmiştir (AdvanceDay); eski kayıt / ilk gün için güvence
            double crowd = Attendance.Fill(World, m);
            bool final = Knockouts.IsFinal(m);
            bool neutral = final || DomesticCup.IsNeutral(m);   // FA Cup yarı final / final Wembley'de: iki takım da "deplasman" — ev sahibi çarpanı ve kart yanlılığı yok
            MatchTeamInput Input(Club c, Club opp, bool home)
            {
                if (c == null) return new MatchTeamInput { Name = "?", Home = home, Players = new List<Player>(), Lineup = new Lineup(), Tactic = new Tactic { Familiarity = 100 } };
                Tactic tactic; Lineup lineup;
                var ctRec = c.IsHuman && !AutoPlay ? CaretakerRecord(m, c) : null;
                bool caretaker = ctRec != null;   // yardımcı maçı (vekil / tatil): menajerin taktiği, kadro vekil kuralıyla, takım motorda baştan yapay zekâ — tatilde seçeneğe göre (kilidin B bitleri)
                if (caretaker && c.Tactic?.Lineup != null && (ctRec.B & CaretakerNoTactics) == 0)
                {
                    tactic = c.Tactic;
                    lineup = (ctRec.B & CaretakerNoSelection) == 0
                        ? Lineup.Caretaker(World, c, tactic.Lineup, GameConfig.Current.CaretakerRestCondition, m.Competition, opp?.Id ?? 0)   // menajerin kadrosu ve şekli; oynayamayan ve yorgun olanın yerine o yerin en iyisi (kayıtlı kadroya yazılmaz)
                        : Lineup.AutoPick(World, c, tactic.Lineup.FormationName, comp: m.Competition, oppClubId: opp?.Id ?? 0);   // tatil, kadro seçimi kullanılmaz: taktiğin dizilişinde yardımcının en iyi kadrosu
                }
                else if (c.IsHuman && !AutoPlay && !caretaker)
                {
                    tactic = c.Tactic;
                    lineup = tactic.Lineup;
                    if (lineup == null || lineup.ForCompetition(m.Competition).Problems(World, c, m.Competition, m).Count > 0) lineup = Lineup.AutoPick(World, c, lineup?.FormationName, comp: m.Competition, oppClubId: opp?.Id ?? 0);   // kayıtsız oyuncu da sorun: yalnız uygun oyuncular   // yalnız bu maçın kağıdındaki yedekler sayılır (yurt içinde S10–S12 dışarıda)
                }
                else
                {
                    // yapay zekâ hazırlığı (AiTactics): bağlam = ev / deplasman, yarışma, kupa turu, lig haftası, tarih — rakibin taktiğinden hiçbir şey verilmez (bilgi kuralı: yapay zekâ rakibin stilini bilmez)
                    var ctx = new AiTactics.Context { Home = home, Competition = m.Competition, Date = m.Date, Round = m.Competition == CompetitionKind.SuperLig ? m.Round : 0, CupRound = m.Competition == CompetitionKind.FaCup || m.Competition == CompetitionKind.LeagueCup ? m.Round : 0 };
                    if (c.IsHuman) { tactic = new Tactic(); AiTactics.Prepare(World, c, opp, tactic, ctx); }   // otomatik oynatma (ve hiç taktik kurmamış menajerin vekil maçı): insan kulübünü de yapay zekâ kurar (kayıtlı taktik yuvalarına dokunmadan)
                    else { AiTactics.Prepare(World, c, opp, null, ctx); tactic = c.Tactic; }
                    lineup = tactic.Lineup;
                }
                lineup = lineup?.ForCompetition(m.Competition);   // maç kağıdı: yurt içinde 9 yedek (S1–S9), Avrupa'da 12 (S1–S12)
                long bonus = c.Id == m.HomeClubId ? m.HomeBonus : m.AwayBonus; long monthly = Math.Max(1, World.PlayersOf(c).Sum(p => p.Wage) / 12);
                var fam = AiTactics.MatchFamiliarity(World, c).Clone();
                var input = new MatchTeamInput { Club = c, Name = c.Name, Home = home, Final = final, Friendly = m.Competition == CompetitionKind.Friendly, Human = c.IsHuman && !AutoPlay && !caretaker, AiProfile = AiTactics.ProfileOf(World, c), Crowd = crowd, BonusRatio = bonus > 0 ? (double)bonus / monthly : 0, Lineup = lineup, Training = TeamTraining.EffectOf(World, c, m.Date), Tactic = new Tactic { Style = tactic.Style, Mentality = tactic.Mentality, Familiarity = fam.Combined(fam.IndexOf(lineup), tactic.Style, tactic.Mentality), Instr = tactic.InstrCopy(), Roles = tactic.Roles.Copy() },
                    // Maç boyunca yalnız başlama anındaki seçenekler kullanılır.
                    Fam = fam,
                    // İNSAN KULÜBÜ: duran top listeleri (Squad › Set Pieces; kopya). Canlı ekran ile gün sonu tekrarı aynı vurucuları görür: listeler GO TO MATCH'ten gün sonuna kilitlidir (SetPieceCommand); vekil / otomatik oynatmada da geçerli
                    SetPieces = c.IsHuman ? c.SetPieceTakers.Select(l => l.ToArray()).ToArray() : null,
                    // Stil değişiminde YZ, maça seçilen kadronun ek tercihlerini kullanır.
                    StyleInstr = AiTactics.SeasonInstructionsAll(World, c, lineup),
                    // insan menajerin hazır taktikleri (üç yuva; maç içinde 1 · 2 · 3 ile geçilir): stil, mentalite, talimatlar — kurulmamış yuva null (aşinalık yuvada değil: Fam)
                    Presets = c.IsHuman && !AutoPlay && !caretaker ? c.Tactics.Select(x => x?.Lineup == null ? null : new Tactic { Style = x.Style, Mentality = x.Mentality, Instr = x.InstrCopy(), Roles = x.Roles.Copy() }).ToArray() : null,
                    ActivePreset = c.IsHuman && !AutoPlay && !caretaker ? c.ActiveTactic : -1 };
                input.FreezePractice(c.Familiarity);
                return input;
            }
            var hin = Input(hc, ac, !neutral); hin.Knockout = Knockouts.For(World, m);   // eleme kuralı (uzatma / penaltı atışları; motor ev sahibinin girdisinden okur)
            return (hin, Input(ac, hc, false), m.Seed != 0 ? m.Seed : MatchSim.SeedFor(World, m));   // GO TO MATCH ile kilitlenen seed varsa o (kayıt / yükleme maç tuzunu yeniler, izlenen maç değişmez)
        }

        public IEnumerable<MatchCommandRecord> MatchCommandsFor(Match m) => World.MatchCommands.Where(c => c.MatchKey == m.Key).OrderBy(c => c.Chain);
        /// <summary>Maçın komutları, kayıt sırasındaki konumlarıyla (bu maçın kaçıncı komutu), gün sonuyla aynı sırada (sahiplik, eşitte kayıt sırası). Canlı ekran uygulananları bu konumla izler:
        /// aynı değerli iki komut (stil A → B → A, talimat aç / kapa / aç, aynı yere geri taşıma) ayrı komuttur, ikisi de uygulanır — eskiden değerle izleniyor, tekrarı canlıda atlanıp gün sonunda uygulanıyordu.</summary>
        public IEnumerable<(int seq, MatchCommandRecord c)> MatchCommandsIndexed(Match m) => World.MatchCommands.Where(c => c.MatchKey == m.Key).Select((c, i) => (i, c)).OrderBy(z => z.c.Chain);

        /// <summary>Maç komutu türleri (MatchCommandRecord.Kind): 0 değişiklik · 1 stil / mentalite · 2 talimat paketi · 3 mevki taşıma · 4 bağırış · 5 AI devralma (menajer çevrimdışı) ·
        /// 6 hazır taktiğe geçiş (A = yuva) · 7 sakatı yerine oyuncu almadan oyundan alma (A = oyuncu; değişiklik hakkı saymaz) · 8 penaltı atışlarının atıcı sırası (A = oyuncu, B = sıra 0…;
        /// atışların sahiplik numarasıyla — MatchSim.ShootoutChain; menajer sahadakilerin hepsini sıralar, her oyuncu bir kayıt).</summary>
        public const int MatchCmdSub = 0, MatchCmdTactic = 1, MatchCmdInstructions = 2, MatchCmdMove = 3, MatchCmdShout = 4, MatchCmdTakeover = 5, MatchCmdPreset = 6, MatchCmdWithdraw = 7, MatchCmdShootoutOrder = 8, MatchCmdLineup = 9, MatchCmdCancel = 10;
        public const string TakenOverMessage = "The AI is in charge of your match — it took over while you were offline. No more changes can be made.";

        /// <summary>Bu kulübün bu maçı yapay zekâya devredilmiş mi (Kind 5 kaydı var).</summary>
        public bool TakenOver(string matchKey, int clubId) => World.MatchCommands.Any(c => c.MatchKey == matchKey && c.ClubId == clubId && c.Kind == MatchCmdTakeover);

        /// <summary>Kopan menajerin maçını yapay zekâ devralır (host, koltuk adına; NetHost.Poll). Koşullar: koltuğun bugün maçı var, GO TO MATCH demiş (maça gitmiş), maçı bitmemiş (ilerlemesi sonsuz değil), daha önce devredilmemiş.
        /// Sahiplik = en az koltuğun bildirdiği son sahiplik + 1 (kimse onu geçmemiştir: izleyenler orada bekler) — canlı görüntü herkeste aynı, gün sonu tekrarı aynı sonucu verir. Koltuğun ilerlemesi "bitti" sayılır (beklenmez, nokta gri),
        /// o maça başka komut alınmaz (RecordMatchCommand), gelen kutusuna not düşer; dönen menajer maçı izler.</summary>
        private CommandResult MatchTakeover(int seat, MatchTakeoverCommand c)
        {
            var club = World.GetHumanClub(seat); if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
            var m = MatchesOn(World.Calendar.Today).FirstOrDefault(x => x.Key == c.MatchKey);
            if (m == null || m.Played) return CommandResult.Fail("No such match today.");
            if (m.HomeClubId != club.Id && m.AwayClubId != club.Id) return CommandResult.Fail("Not your match.");
            if (!_matchReady[seat]) return CommandResult.Fail("The manager has not gone to the match yet.");
            int progress = MatchProgress(seat, m.Key);
            if (progress == int.MaxValue) return CommandResult.Fail("The match is already over for this manager.");
            if (TakenOver(m.Key, club.Id)) return CommandResult.Fail("The AI already has this match.");
            int chain = Math.Max(Math.Max(0, c.Chain), progress + 1);
            World.MatchCommands.Add(new MatchCommandRecord { MatchKey = m.Key, Chain = chain, ClubId = club.Id, Kind = MatchCmdTakeover });
            _matchProgress[seat] = (m.Key, int.MaxValue);
            var opp = World.GetClub(m.HomeClubId == club.Id ? m.AwayClubId : m.HomeClubId);
            Post(seat, InboxKind.Board, "Connection lost — the AI took charge of your match",
                $"Your connection dropped during **{World.GetClub(m.HomeClubId)?.Name} v {World.GetClub(m.AwayClubId)?.Name}**. The assistant took charge of **{club.Name}** from that moment to the final whistle — fatigue substitutions, injuries and the mentality for the score, with the instructions you had set.\n\nYou can still watch the match from the match screen; no more changes can be made to it.");
            GameLog.Event(World.Calendar.Today, $"maç devralma ({club.Name} v {opp?.Name}): menajer çevrimdışı, sahiplik {chain}'den yapay zekâ");
            return CommandResult.Success($"{(string.IsNullOrEmpty(club.ManagerName) ? club.Name : club.ManagerName)} dropped — the AI has taken charge of {club.Name}'s match.");
        }

        /// <summary>Maç içi komut kaydı (canlı ekran gönderir; gün sonu simülasyonu aynı sahiplikte uygular). Koltuğun kulübü maçta olmalı, maç oynanmamış olmalı, maç yapay zekâya devredilmemiş olmalı.</summary>
        private CommandResult RecordMatchCommand(int seat, string key, int chain, int kind, int a, int b, Guid requestId = default, LineupEdit[] edits = null)
        {
            var club = World.GetHumanClub(seat); if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
            var m = MatchesOn(World.Calendar.Today).FirstOrDefault(x => x.Key == key);
            if (m == null || m.Played) return CommandResult.Fail("No such match today.");
            if (m.HomeClubId != club.Id && m.AwayClubId != club.Id) return CommandResult.Fail("Not your match.");
            if (TakenOver(key, club.Id)) return CommandResult.Fail(TakenOverMessage);
            if (kind == 3 || kind == MatchCmdWithdraw || kind == MatchCmdShootoutOrder) { var pm = World.GetPlayer(a); if (pm == null || pm.ClubId != club.Id) return CommandResult.Fail("player not found"); }
            if (kind == MatchCmdShootoutOrder && (b < 0 || b > 20)) return CommandResult.Fail("unknown position in the order");
            if (kind == 4 && (a < 0 || a >= Sim.Matches.Shouts.Count)) return CommandResult.Fail("unknown shout");
            if (kind == MatchCmdPreset && (a < 0 || a >= club.Tactics.Length || club.Tactics[a]?.Lineup == null)) return CommandResult.Fail("That tactic is not set up.");
            if (kind == MatchCmdLineup || kind == MatchCmdCancel)
            {
                if (requestId == Guid.Empty || edits == null || edits.Length > MatchLineupCommand.MaxEdits ||
                    (kind == MatchCmdCancel) != (edits.Length == 0)) return CommandResult.Fail("Invalid line-up request.");
                var previous = World.MatchCommands.Where(c => c.MatchKey == key && c.ClubId == club.Id && c.RequestId == requestId);
                var same = previous.FirstOrDefault(c => c.Kind == kind);
                if (same != null) return same.Edits.SequenceEqual(edits) ? CommandResult.Success() : CommandResult.Fail("Request ID already used.");
                if (kind == MatchCmdCancel)
                {
                    var original = previous.FirstOrDefault(c => c.Kind == MatchCmdLineup);
                    if (original == null) return CommandResult.Fail("Unknown substitution request.");
                    chain = Math.Max(chain, original.Chain);
                }
                foreach (var edit in edits)
                {
                    if (World.GetPlayer(edit.A)?.ClubId != club.Id) return CommandResult.Fail("Player not found.");
                    if (edit.Kind == MatchCmdSub)
                    {
                        if (edit.A == edit.B || World.GetPlayer(edit.B)?.ClubId != club.Id) return CommandResult.Fail("Invalid substitute.");
                    }
                    else if (edit.Kind == MatchCmdMove)
                    {
                        if (edit.B < 0 || edit.B >= Sim.Lineup.Pitch.Length) return CommandResult.Fail("Unknown position.");
                    }
                    else if (edit.Kind != MatchCmdWithdraw) return CommandResult.Fail("Unknown line-up operation.");
                }
                // Hakları yalnız motor bilir. Önceki reddedilmiş/iptal edilmiş talepler kotaya girmez.
            }
            // Komut, koltuğun BİLDİRDİĞİ sahipliğin altına yazılmaz ("bu sahipliğe girdim, bu ve altı için başka komutum yok" — öteki bilgisayarların motorları oraya kadar koşmuştur): ekranı geride kalan /
            // yeniden kurulan menajerin komutu maçın oynanmış kısmını değiştiremez, sıradaki sahipliğe yazılır (maç ekranı zaten bildirdiğinin üstüne damgalar — StampChain).
            int declared = MatchProgress(seat, key);
            if (declared >= 0 && declared != int.MaxValue) chain = Math.Max(chain, declared + 1);
            World.MatchCommands.Add(new MatchCommandRecord { MatchKey = key, Chain = Math.Max(1, chain), ClubId = club.Id, Kind = kind, A = a, B = b, RequestId = requestId, Edits = edits?.ToArray() });
            return CommandResult.Success();
        }

        /// <summary>Gün sonu maçları arka planda oynatılır (Unity açar; konsol kapalı — senkron): Continue ile gün sonu geldiğinde girdiler hazırlanır, motorlar başka iş parçacıklarında koşar, ekran donmaz;
        /// sonuçlar `PumpDayEnd` (her kare) ile ana iş parçacığında işlenir ve gün ilerler. Arada gelen her komut (`Execute`) ve kayıt (`SaveGame.ToBytes`) önce bekleyen gün sonunu bitirir (bloklar): bütün kopyalarda
        /// komut sırası gün sonundan sonradır, durum özeti tutar.</summary>
        public bool DeferDayEnd { get; set; }
        private sealed class DayEndJob
        {
            public int DayDone; public DayOfWeek DowDone; public DateTime Today; public List<Match> List;
            public List<(Match m, MatchTeamInput h, MatchTeamInput a, int seed, List<MatchCommandRecord> cmds)> Inputs; public MatchReport[] Reps;
            public System.Threading.Tasks.Task Task; public System.Diagnostics.Stopwatch Sw;
            /// <summary>İstemci kopyası (RemoteDayEnd): maçlar oynatılmaz, host'un raporları beklenir. Have: raporlar geldi; Bad: paket bu kopyanın maç listesine uymadı (maçlar burada oynatılır).
            /// Prep: arka plan liglerinin burada hazırlanan girdileri (yapay zekâ kadrosu kulübün taktik yuvasına yazılır — her kopyada yapılır).</summary>
            public bool Remote, Have, Bad; public (MatchTeamInput h, MatchTeamInput a, int seed)[] Prep;
        }
        private DayEndJob _dayEnd;

        /// <summary>GÜN SONU YALNIZ HOST'TA (karar; tasarım §10.1): çevrimiçi oyunda istemcinin oturumu gün sonu maçlarını oynatmaz — host'un raporlarını bekler ve aynı kodla işler (ApplyDayEnd).
        /// Net.NetClient açar (Welcome), bağlantı kopunca kapatır; host'ta ve tek bilgisayarda kapalıdır. Kayda girmez.</summary>
        public bool RemoteDayEnd { get; set; }
        /// <summary>Host: günün maçları oynandı — (biten günün numarası, raporların kodlayıcısı). Net.NetHost bağlı istemci varsa kodlayıcıyı çağırır ve paketi herkese yollar (Msg.DayEnd);
        /// raporlar işlenmeden önce, komut yayınlarından önce gider (istemcide sıra: gün sonu paketi → sonraki komut).</summary>
        public event Action<int, Func<byte[]>> DayEndSimulated;
        /// <summary>Sayaçlar (oturum boyunca; kayda girmez): bu kopyanın kendi oynattığı ve host'un raporundan işlediği gün sonu maçı sayısı — istemcide ilki 0 kalmalıdır (güvence yolu dışında).</summary>
        public int DayEndPlayedHere => _playedHere;
        public int DayEndFromHost { get; private set; }
        private int _playedHere;
        /// <summary>İstemci: host'tan gelen gün sonu paketi (gün numarası → paket). İş henüz kurulmadıysa (paket Continue yankısından önce geldi) bekletilir.</summary>
        private readonly Dictionary<int, byte[]> _remoteDays = new Dictionary<int, byte[]>();

        /// <summary>İstemci: host'un gün sonu paketi geldi (Net.NetClient). Biten günün işi bekliyorsa PumpDayEnd bir sonraki çağrıda raporları işler; o gün çoktan işlendiyse paket yok sayılır.</summary>
        public void ReceiveDayEnd(int dayIndex, byte[] data)
        {
            if (!RemoteDayEnd || data == null || dayIndex < World.Calendar.DayIndex) return;
            _remoteDays.Clear(); _remoteDays[dayIndex] = data;
        }

        /// <summary>Bekleyen paketi işin raporlarına çevirir; paket yoksa false. Paket bu kopyanın maç listesine uymuyorsa (kopyalar ayrışmış) iş Bad olur: maçlar burada oynatılır, durum özeti ayrışmayı yakalar.</summary>
        private bool TakeRemoteReports(DayEndJob job)
        {
            if (!_remoteDays.TryGetValue(job.DayDone, out var data)) return false;
            _remoteDays.Remove(job.DayDone);
            try
            {
                var (keys, reps) = Net.MatchReportCodec.DecodeDay(data);
                bool ok = reps.Length == job.Inputs.Count;
                for (int i = 0; ok && i < reps.Length; i++) ok = keys[i] == job.Inputs[i].m.Key;
                if (!ok) { job.Bad = true; GameLog.Event(job.Today, $"UYARI — host'un gün sonu paketi bu kopyanın maç listesine uymuyor (host {reps.Length} maç, burada {job.Inputs.Count}): maçlar burada oynatılır"); return false; }
                job.Reps = reps; job.Have = true; return true;
            }
            catch (Exception ex) { job.Bad = true; GameLog.Event(job.Today, "UYARI — host'un gün sonu paketi çözülemedi (" + ex.Message + "): maçlar burada oynatılır"); return false; }
        }

        /// <summary>Günün raporlarının paketi (host): maç anahtarı + rapor, liste sırasıyla.</summary>
        private static byte[] EncodeDayEnd(DayEndJob job) => Net.MatchReportCodec.EncodeDay(job.Inputs.Select(x => x.m.Key).ToList(), job.Reps);
        private static readonly List<MatchCommandRecord> NoCommands = new List<MatchCommandRecord>();
        /// <summary>Arka planda oynanan gün sonu sürüyor mu (gün henüz ilerlemedi; Continue düğmesi beklemeli).</summary>
        public bool DayEndPending => _dayEnd != null;
        /// <summary>Ana iş parçacığından her kare: arka plandaki gün sonu bittiyse sonuçları işler ve günü ilerletir (DayAdvanced). true = bu çağrıda gün ilerledi.</summary>
        public bool PumpDayEnd()
        {
            var job = _dayEnd; if (job == null || !job.Task.IsCompleted) return false;
            if (job.Remote && !job.Have && !TakeRemoteReports(job) && !job.Bad && RemoteDayEnd) return false;   // istemci: host'un raporları bekleniyor
            CompleteDayEnd(); return true;
        }
        /// <summary>Bekleyen gün sonu varsa bitmesini bekler ve işler (komut, kayıt, anlık görüntü öncesi).</summary>
        public void FinishDayEndIfPending() { if (_dayEnd != null) CompleteDayEnd(); }
        private void CompleteDayEnd()
        {
            var job = _dayEnd; _dayEnd = null;
            job.Task.GetAwaiter().GetResult();   // motordaki hata burada ana iş parçacığına çıkar
            if (job.Remote && !job.Have && !TakeRemoteReports(job))
            {
                // güvence: host'un raporları gelmeden günü bitirmek gerekti (kayıt, kopan bağlantı, uymayan paket) — maçlar burada oynatılır; motor deterministik olduğundan sonuç host'unkiyle aynıdır
                GameLog.Event(job.Today, "gün sonu: host'un raporları olmadan bitirildi — maçlar burada oynatıldı");
                SimulateDayEnd(job);
            }
            if (!job.Remote) DayEndSimulated?.Invoke(job.DayDone, () => EncodeDayEnd(job));   // host: raporlar herkese (işlenmeden önce)
            ApplyDayEnd(job);
            FinishAdvanceDay(job.DayDone, job.DowDone);
        }

        /// <summary>Canlı izlenen maçın sonucu (maç anahtarı → skor, olay sayısı; kayda girmez): gün sonu tekrarı bununla karşılaştırılır, tutmazsa günlüğe UYARI yazılır — "izlenen 2-1, tabloda 3-1" türü sapmaların kaynağı günlükten görülsün.</summary>
        private readonly Dictionary<string, (int hg, int ag, int events)> _liveResults = new Dictionary<string, (int, int, int)>();
        /// <summary>Gün sonunda oynanan insan kulübü maçlarının raporları (maç anahtarı → rapor; kayda girmez, son gün sonunda yenilenir): INSTANT RESULT bitince maç sonu ekranı bununla açılır.</summary>
        private readonly Dictionary<string, MatchReport> _lastReports = new Dictionary<string, MatchReport>();
        public MatchReport LastReport(string matchKey) => matchKey != null && _lastReports.TryGetValue(matchKey, out var r) ? r : null;
        public void NoteLiveResult(string matchKey, int homeGoals, int awayGoals, int events) { if (matchKey != null) _liveResults[matchKey] = (homeGoals, awayGoals, events); }

        /// <summary>TANI SATIRI (karar): canlı maç resmî sonuçtan ayrışırsa build'de de görülsün — GameLog yalnız Unity Editor'de tutulur; bu olayı Unity tarafı Player.log'a yazar
        /// (UIShell.OnDiagnostic). Satır içerik taşımaz: maçın adı ve iki skor.</summary>
        public event Action<string> Diagnostic;

        // ---------- MAÇ GİRDİSİ BAŞLAMA VURUŞUNDA DONAR (karar; tasarım §9.2) ----------
        /// <summary>Günün maçlarının DONDURULMUŞ girdileri (maç anahtarı → ev, deplasman, seed). Başlama vuruşunda — bugün maçı olan dolu koltukların hepsi GO TO MATCH deyince (vekildeki ve
        /// tatildeki koltuk gün başında kilitlidir) — günün bütün ana maçlarının girdileri BİR KEZ kurulur; oyuncular o andaki hâlleriyle kopyalanır (Player.MatchCopy → MatchTeamInput.Players),
        /// öteki her şey zaten kopyadır (diziliş, taktik, hazır yuvalar, aşinalık, duran top listeleri, antrenman etkisi, prim oranı, seyirci). Canlı ekranlar da gün sonu tekrarı da BUNU kullanır
        /// (<see cref="MatchInputs"/>): başlama vuruşundan sonra dünyada ne değişirse değişsin — kayıt listesi, U21 hareketi, maaş, duran toplar, oyuncu konuşması, transfer — resmî sonuç izlenen
        /// maçtır. Gün sonu işlenince silinir; kayda girmez (yüklenen kopya başlama vuruşu geçmişse o andaki dünyadan yeniden kurar).</summary>
        private readonly Dictionary<string, (MatchTeamInput h, MatchTeamInput a, int seed)> _frozenInputs = new Dictionary<string, (MatchTeamInput, MatchTeamInput, int)>();
        private bool _kickoffDone;
        /// <summary>BAŞLAMA VURUŞU DAMGASI: dondurulan girdilerin özeti (0 = bugün başlama vuruşu olmadı). Durum özetine girer ("kickoff" bölümü): bir kopyanın maç girdisi host'unkinden
        /// HERHANGİ bir yerde farklıysa — özetin başka bölümlerinin görmediği bir değerde bile — maç başlarken yeniden eşitlenir, o bilgisayarda başka bir maç izlenmez. Kayda ve anlık görüntüye
        /// yazılır (kayıt v153): sonradan bağlanan kopya host'un damgasını taşır, kendi hesabını özetle karşılaştırmaz. Gün ilerleyince ve bayraklar sıfırlanınca 0.</summary>
        private long _kickoffStamp;
        public long KickoffStamp => _kickoffStamp;
        public void SetKickoffStamp(long v) => _kickoffStamp = v;
        public bool KickoffDone => _kickoffDone;
        /// <summary>Başlama vuruşu anı mı: bugün insan kulübünün oynanmamış maçı var ve maçı olan dolu koltukların hepsi maça gitti.</summary>
        private bool KickoffNow()
        {
            if (AutoPlay || !SetupComplete) return false;
            List<Match> todays = null; bool any = false;
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                var c = World.GetHumanClub(s); if (c == null) continue;
                todays ??= MatchesOn(World.Calendar.Today).Where(x => !x.Played).ToList();
                if (!todays.Any(x => x.HomeClubId == c.Id || x.AwayClubId == c.Id)) continue;   // bugün maçı yok
                if (!_matchReady[s]) return false;
                any = true;
            }
            return any;
        }
        /// <summary>Başlama vuruşundaysa (ve bugün henüz yapılmadıysa) günün ana maçlarının girdilerini dondurur. Her kopyada aynı anda çağrılır: komutun sonunda (Execute), gün başında
        /// (FinishAdvanceDay — maçı olan herkes vekilde / tatildeyse); damgası olan yeni yüklenmiş kopyada ilk gereken yerde (MatchInputs). Diskten yüklenen oyunda bayraklarla birlikte sıfırlanır
        /// (ResetTurnFlags → Unfreeze); bir koltuk yeniden "maça gitmedi" olursa da (ManagerBack).</summary>
        private void FreezeAtKickoff()
        {
            if (_kickoffDone || !KickoffNow()) return;
            _kickoffDone = true;
            unchecked
            {
                long st = 1469598103934665603L;
                foreach (var m in MainMatchesOn(World.Calendar.Today))
                {
                    if (m.Played || _frozenInputs.ContainsKey(m.Key)) continue;
                    var (h, a, seed) = BuildMatchInputs(m);
                    h.Players = MatchCopies(h.Club); a.Players = MatchCopies(a.Club);
                    _frozenInputs[m.Key] = (h, a, seed);
                    foreach (char ch in m.Key) st = (st ^ ch) * 1099511628211L;
                    st = (st ^ seed) * 1099511628211L;
                    foreach (var v in InputStamp(h)) st = (st ^ v) * 1099511628211L;
                    foreach (var v in InputStamp(a)) st = (st ^ v) * 1099511628211L;
                }
                if (_kickoffStamp == 0) _kickoffStamp = st == 0 ? 1 : st;   // anlık görüntüden gelen damga korunur (host'unki)
            }
            GameLog.Event(World.Calendar.Today, $"başlama vuruşu: {_frozenInputs.Count} maçın girdisi donduruldu");
        }
        /// <summary>Kulübün maça verilen oyuncu kopyaları: A takımı + U21 (motorun okuduğu sırayla).</summary>
        private List<Player> MatchCopies(Club c) => c == null ? null : World.PlayersOf(c).Concat(World.YouthOf(c)).Select(p => p.MatchCopy()).ToList();
        /// <summary>Başlama vuruşu geri alınır (bir koltuk yeniden "maça gitmedi" oldu, bayraklar sıfırlandı): dondurulmuş girdiler ve damga silinir; herkes yeniden hazır olunca yeniden dondurulur.</summary>
        private void Unfreeze() { _frozenInputs.Clear(); _kickoffDone = false; _kickoffStamp = 0; }

        /// <summary>Maç girdisinin bölümleri (<see cref="InputStamp"/> bölüm başına bir sayı üretir).</summary>
        private static readonly string[] InputPartNames = { "kadro", "taktik", "duran toplar", "antrenman seviyesi", "taktik aşinalığı", "prim", "seyirci", "oyuncuların durumu", "yapay zekâ ayarı" };
        /// <summary>Takım girdisinin damgası: InputPartNames sırasıyla bölüm başına bir sayı (motorun okuduğu her şey: diziliş ve kadro, taktik ve hazır yuvalar, duran top listeleri, antrenman etkisi,
        /// aşinalık, prim oranı, seyirci, oyuncuların kondisyonu / maç formu / morali / form yıldızı / sakatlığı / nitelikleri / son puanları, yapay zekâ profili ve stil talimatları).</summary>
        private long[] InputStamp(MatchTeamInput t)
        {
            unchecked
            {
                var p = new long[InputPartNames.Length]; for (int i = 0; i < p.Length; i++) p[i] = 1469598103934665603L;
                void Mix(int k, long v) { p[k] = (p[k] ^ v) * 1099511628211L; }
                long D(double v) => (long)Math.Round(v * 1000000.0);   // milyonda bire yuvarlı: gerçek fark yakalanır, son bitteki işletim sistemi farkı (Windows ↔ Mac) her maç başında yeniden eşitleme yaptırmaz
                long S(string s) { long h = 7; foreach (char ch in s ?? "") h = h * 31 + ch; return h; }
                void Tac(Tactic x) { if (x == null) { Mix(1, -1); return; } Mix(1, (int)x.Style); Mix(1, (int)x.Mentality); Mix(1, x.PackInstructions()); foreach (int i in x.Roles.Selected()) Mix(1, i * 256 + x.Roles[i]); }
                var lu = t.Lineup;
                if (lu != null) { Mix(0, S(lu.FormationName)); foreach (var kv in lu.Slots.OrderBy(k => k.Key)) { Mix(0, kv.Key); Mix(0, S(kv.Value)); } foreach (var vc in lu.Vacant) Mix(0, S(vc)); }
                Tac(t.Tactic); Mix(1, t.Human ? 1 : 0); Mix(1, t.Home ? 1 : 0); Mix(1, t.ActivePreset);
                if (t.Presets != null) foreach (var x in t.Presets) Tac(x);
                if (t.RolePractice != null)
                    foreach (var pair in t.RolePractice) { Mix(1, pair.Key); Mix(1, pair.Value); }
                if (t.SetPieces != null) foreach (var l in t.SetPieces) { Mix(2, l.Length); foreach (int id in l) Mix(2, id); }
                var tr = t.Training; if (tr != null) { Mix(3, D(tr.Attacking)); Mix(3, D(tr.Defending)); Mix(3, D(tr.Possession)); Mix(3, D(tr.Technical)); Mix(3, D(tr.Physical)); }
                if (t.Tactic != null) Mix(4, D(t.Tactic.Familiarity));
                if (t.Fam != null) foreach (var fa in TacticFamiliarity.Areas) foreach (var v in t.Fam.Values(fa)) Mix(4, D(v));
                if (t.StyleFamiliarity != null) foreach (var v in t.StyleFamiliarity) Mix(4, D(v));
                Mix(5, D(t.BonusRatio));
                Mix(6, D(t.Crowd));
                Dictionary<int, Player> own = null; if (t.Players != null) { own = new Dictionary<int, Player>(t.Players.Count); foreach (var q in t.Players) own[q.Id] = q; }   // dondurulmuş girdide oyuncu kopyaları
                if (lu != null) foreach (int pid in lu.Slots.Keys.OrderBy(x => x))
                {   // maç kadrosundaki oyuncular (ilk 11 ve yedekler): motor yalnız onları oynatır — girdide kopyaları varsa onlardan, yoksa dünyadan
                    Player pl = null; if (own == null || !own.TryGetValue(pid, out pl)) pl = World.GetPlayer(pid);
                    if (pl == null) continue;
                    Mix(7, pl.Id); Mix(7, pl.Condition); Mix(7, pl.Sharpness); Mix(7, (int)pl.Morale); Mix(7, pl.FormStar); Mix(7, pl.Injured ? 1 : 0); Mix(7, pl.BackFromInjury ? 1 : 0);
                    long at = 0; for (int k = 0; k < Attributes.Count; k++) at += pl.Attributes[(Attr)k] * (k + 1L); Mix(7, at);
                    foreach (var rr in pl.RecentRatings) Mix(7, D(rr));
                }
                Mix(8, (int)t.AiProfile);
                if (t.StyleInstr != null) foreach (var si in t.StyleInstr) if (si != null) foreach (int v in si) Mix(8, v);
                return p;
            }
        }

        /// <summary>Biten günün oynanmamış maçlarının girdileri sırayla hazırlanır (yapay zekâ taktiği kulübün yuvasına yazılır — ana iş parçacığında); maç yoksa null.</summary>
        private DayEndJob PrepareDayEnd(int dayDone, DayOfWeek dowDone)
        {
            var today = World.Calendar.Today;
            var list = MatchesOn(today).Where(m => !m.Played).ToList();
            if (list.Count == 0) return null;
            // Girdiler sırayla hazırlanır, maçlar PARALEL oynanır (her maçın kendi motoru ve seed'i; motor dünyayı okur ama yazmaz), sonuçlar yine liste sırasıyla işlenir — sonuç sıralı oynatmayla bit bit aynı
            // (determinizm), süre çekirdek sayısına bölünür. Eskiden 18 Avrupa / 12 Championship maçlı gün 0,5 sn × maç = 6–10 sn donduruyordu ("maç gününden bir gün önce oyun takılıyor").
            var job = new DayEndJob { DayDone = dayDone, DowDone = dowDone, Today = today, List = list, Sw = System.Diagnostics.Stopwatch.StartNew(), Inputs = new List<(Match, MatchTeamInput, MatchTeamInput, int, List<MatchCommandRecord>)>() };
            foreach (var m in list)
            {
                // Arka plan ligi (yalnız yapay zekâ kulüpleri, günde onlarca maç): girdiler burada değil, maçla birlikte paralel iş parçacığında hazırlanır (SimulateDayEnd) — yapay zekâ hazırlığı her dizilişte
                // kadro çözer (maç başına ~60 ms), ana iş parçacığında sırayla yapılınca gün geçişi saniyelerce donar. Her kulüp günde en çok bir maç oynar: hazırlık yalnız o iki kulübün taktik yuvasına yazar.
                if (m.Competition == CompetitionKind.League) { job.Inputs.Add((m, null, null, 0, NoCommands)); continue; }
                var (h, a, seed) = MatchInputs(m); job.Inputs.Add((m, h, a, seed, MatchCommandsFor(m).ToList()));
            }
            job.Reps = new MatchReport[job.Inputs.Count];
            return job;
        }

        /// <summary>Maçlar paralel oynanır (dünya yalnız okunur; ana iş parçacığında ya da arka planda).</summary>
        private void SimulateDayEnd(DayEndJob job)
        {
            System.Threading.Interlocked.Add(ref _playedHere, job.Inputs.Count);
            System.Threading.Tasks.Parallel.For(0, job.Inputs.Count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, i =>
            {
                var (m, h, a, seed, cmds) = job.Inputs[i];
                if (h == null && job.Prep != null && job.Prep[i].h != null) (h, a, seed) = job.Prep[i];   // istemcinin güvence yolu: girdiler PrepareInputsOnly'de hazırlandı (ikinci kez hazırlanmaz)
                else if (h == null) (h, a, seed) = MatchInputs(m);   // arka plan ligi: girdiler burada (dünya gün sonu boyunca değişmez: sonuçlar bütün maçlar bitince işlenir — sıradan bağımsız, her kopyada aynı)
                job.Reps[i] = new MatchSim(World).Play(h, a, seed, cmds);
            });
        }

        /// <summary>İstemci kopyası (RemoteDayEnd): maç oynatılmaz, yalnız arka plan liglerinin girdileri hazırlanır (paralel) — hazırlık yapay zekâ kulübünün kadrosunu taktik yuvasına yazar,
        /// atlanırsa kopya host'tan ayrışır. Maç başına ~60 ms (maçın kendisi ~0,4 sn).</summary>
        private void PrepareInputsOnly(DayEndJob job)
        {
            job.Prep = new (MatchTeamInput h, MatchTeamInput a, int seed)[job.Inputs.Count];
            System.Threading.Tasks.Parallel.For(0, job.Inputs.Count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, i =>
            {
                var (m, h, _, _, _) = job.Inputs[i];
                if (h == null) job.Prep[i] = MatchInputs(m);
            });
        }

        /// <summary>Sonuçlar liste sırasıyla işlenir: skor, goller, istatistikler, kondisyon/form, sakatlık, kart cezaları, gelen kutusu.</summary>
        private void ApplyDayEnd(DayEndJob job)
        {
            var today = job.Today; var list = job.List; var inputs = job.Inputs; var reps = job.Reps; var sw = job.Sw;
            var results = new List<(Match m, MatchReport r)>();
            if (job.Have) DayEndFromHost += inputs.Count;
            _lastReports.Clear();
            for (int i = 0; i < inputs.Count; i++)
            {
                ApplyResult(inputs[i].m, reps[i]); results.Add((inputs[i].m, reps[i]));
                { var hcl = World.GetClub(inputs[i].m.HomeClubId); var acl = World.GetClub(inputs[i].m.AwayClubId); if ((hcl != null && hcl.IsHuman) || (acl != null && acl.IsHuman)) _lastReports[inputs[i].m.Key] = reps[i]; }   // insan kulübünün maçı: maç sonu ekranı için
                if (_liveResults.TryGetValue(inputs[i].m.Key, out var lv))
                {
                    var rp = reps[i]; bool same = lv.hg == rp.HomeGoals && lv.ag == rp.AwayGoals && lv.events == rp.Events.Count;
                    if (!same) Diagnostic?.Invoke($"canlı maç resmî sonuçtan farklı: {World.GetClub(inputs[i].m.HomeClubId)?.Name} – {World.GetClub(inputs[i].m.AwayClubId)?.Name} · canlı {lv.hg}-{lv.ag}, resmî {rp.HomeGoals}-{rp.AwayGoals}");
                    GameLog.Event(today, same ? $"gün sonu tekrarı canlı maçla aynı: {inputs[i].m.Key} {rp.HomeGoals}-{rp.AwayGoals} ({rp.Events.Count} olay)"
                                             : $"UYARI — gün sonu tekrarı canlı maçtan FARKLI: {inputs[i].m.Key} canlı {lv.hg}-{lv.ag} ({lv.events} olay), tekrar {rp.HomeGoals}-{rp.AwayGoals} ({rp.Events.Count} olay); seed {inputs[i].seed}, komut {inputs[i].cmds.Count}");
                }
            }
            _liveResults.Clear();
            GameLog.Event(today, job.Have ? $"gün sonu maçları: {inputs.Count} maç host'un raporlarından, {sw.ElapsedMilliseconds} ms"
                                          : $"gün sonu maçları: {inputs.Count} maç, {sw.ElapsedMilliseconds} ms ({Math.Max(1, Environment.ProcessorCount - 1)} iş parçacığı{(DeferDayEnd ? ", arka planda" : "")})");
            World.MatchCommands.RemoveAll(c => list.Any(m => m.Key == c.MatchKey));
            // gelen kutusu: insan kulüplerinin maçı
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue; var hc = World.GetHumanClub(s); if (hc == null) continue;
                foreach (var (m, r) in results)
                {
                    if (m.HomeClubId != hc.Id && m.AwayClubId != hc.Id) continue;
                    bool home = m.HomeClubId == hc.Id; int gf = home ? m.HomeGoals : m.AwayGoals, ga = home ? m.AwayGoals : m.HomeGoals;
                    var opp = World.GetClub(home ? m.AwayClubId : m.HomeClubId);
                    var motm = r.Players.Where(p => p.Team == (home ? 0 : 1) && p.Played).OrderByDescending(p => p.Rating).FirstOrDefault();
                    string scorers = string.Join(", ", m.Goals.Where(g => g.ClubId == hc.Id).Select(g => $"{World.GetPlayer(g.PlayerId)?.Name} {g.MinuteText}'{(g.OwnGoal ? " (OG)" : g.Penalty ? " (pen)" : "")}"));
                    string oppScorers = string.Join(", ", m.Goals.Where(g => g.ClubId != hc.Id).Select(g => $"{World.GetPlayer(g.PlayerId)?.Name} {g.MinuteText}'{(g.OwnGoal ? " (OG)" : "")}"));
                    string verdict = gf > ga ? "won" : gf < ga ? "lost" : "drew";
                    long gate = home && !DomesticCup.IsNeutral(m) ? m.Gate : DomesticCup.IsNeutral(m) ? m.Gate / 2 : 0;   // o günkü bilet geliri (Sim.Finance ile aynı: ev maçında tamamı, tarafsız sahada yarısı)
                    int pf = home ? m.PensHome : m.PensAway, pa = home ? m.PensAway : m.PensHome;   // penaltı atışları (eleme): kendi – rakip
                    string after = m.ExtraTime ? " after extra time" : "", pensLine = m.HasShootout ? $" You **{(pf > pa ? "won" : "lost")} {pf}-{pa} on penalties**." : "";
                    Post(s, InboxKind.Match, $"{CompetitionLabel(m.Competition)}: {hc.Name} {gf}-{ga} {opp?.Name}{(m.HasShootout ? $" ({pf}-{pa} p)" : m.ExtraTime ? " aet" : "")}",
                        $"You **{verdict}** {gf}-{ga}{after} {(home ? "at home to" : "away at")} **{opp?.Name}**.{pensLine}{(scorers.Length > 0 ? " Goals: " + scorers + "." : "")}{(oppScorers.Length > 0 ? " Their goals: " + oppScorers + "." : "")}\n\n" +
                        $"Shots {r.Stats[home ? 0 : 1].Shots}–{r.Stats[home ? 1 : 0].Shots} (on target {r.Stats[home ? 0 : 1].OnTarget}–{r.Stats[home ? 1 : 0].OnTarget}), possession {r.Possession.Label(home ? 0 : 1)}, xG {r.Stats[home ? 0 : 1].Xg:0.00}–{r.Stats[home ? 1 : 0].Xg:0.00}." +
                        (motm != null ? $" Best player: **{World.GetPlayer(motm.PlayerId)?.Name} {motm.Rating:0.0}**." : "") +
                        (gate > 0 ? $"\n\nGate receipts: **{Money.Format(gate)}**." : "") +
                        string.Join("", r.Players.Where(p => p.Team == (home ? 0 : 1) && p.Injury != null).Select(p => $"\n\n**{World.GetPlayer(p.PlayerId)?.Name}** was injured ({Injuries.SeverityLabel(p.Injury.Value).ToLowerInvariant()}).")) +
                        string.Join("", r.Players.Where(p => p.Team == (home ? 0 : 1) && p.Red).Select(p => $"\n\n**{World.GetPlayer(p.PlayerId)?.Name}** was sent off and is suspended.")), m.Key);   // maç kartı (amblemler ve skor)
                }
            }
            int bg = results.Count(x => x.m.Competition == CompetitionKind.League);   // arka plan ligleri günlüğe yalnız sayıyla girer
            GameLog.Event(today, "maçlar: " + string.Join("; ", results.Where(x => x.m.Competition != CompetitionKind.League).Select(x => $"{World.GetClub(x.m.HomeClubId)?.Name} {x.m.HomeGoals}-{x.m.AwayGoals} {World.GetClub(x.m.AwayClubId)?.Name} ({x.m.Competition})")) + (bg > 0 ? $"; arka plan ligleri {bg} maç, {results.Where(x => x.m.Competition == CompetitionKind.League).Sum(x => x.m.HomeGoals + x.m.AwayGoals)} gol" : ""));
        }

        /// <summary>Penaltı atışlarının sonucu (sonuç mesajları): "Arsenal win 4-3 on penalties"; atış yoksa null.</summary>
        private string PensText(Match m) => m != null && m.HasShootout ? $"{World.GetClub(m.ShootoutWinnerId.Value)?.Name} win {Math.Max(m.PensHome, m.PensAway)}-{Math.Min(m.PensHome, m.PensAway)} on penalties" : null;

        public static string CompetitionLabel(CompetitionKind c) => c switch { CompetitionKind.SuperLig => "Premier League", CompetitionKind.Championship => "Championship", CompetitionKind.ChampionsLeague => "Champions League", CompetitionKind.EuropaLeague => "Europa League", CompetitionKind.FaCup => "FA Cup", CompetitionKind.LeagueCup => LeagueCup.DefaultName, CompetitionKind.CommunityShield => CommunityShield.DefaultName, CompetitionKind.League => "League", _ => "Friendly" };

        /// <summary>Maç günü kadro sorunu (sakat ya da cezalı oyuncu ilk 11'de, eksik oyuncu, kaleci yok): varsa gün ilerlemez — menajer Tactics sayfasında düzeltir. Maç günü değilse ya da sorun yoksa null.</summary>
        public string LineupProblem(int seat)
        {
            var club = World.GetHumanClub(seat); if (club == null || World.Draft == null || (World.Draft.Active && !World.Draft.Resolved)) return null;
            var today = MatchToday(club.Id); if (today == null) return null;
            if (CaretakerMatch(today, club)) return null;   // bugünkü maçı vekil oynuyor (kendi kadrosunu kurdu; kayıtlı kadro gün sonuna kadar kilitli): dönen menajerin günü bununla kilitlenmez
            if (club.Tactic != null && club.Tactic.Lineup == null && !AutoPlay) return $"Tactic {club.ActiveTactic + 1} is not set up — choose a formation on the Tactics page (or switch to a tactic you have created) before the match.";
            var problems = club.Tactic?.Lineup?.ForCompetition(today.Competition).Problems(World, club, today.Competition, today); if (problems == null || problems.Count == 0) return null;   // enjeksiyon hakkı olan sakat sorun değil   // yalnız bu maçın kağıdı: yurt içinde S10–S12'deki sakat sorun değil; kayıtsız oyuncu da sorun
            return "Line-up problem — " + string.Join("; ", problems.Take(3)) + ". Fix your line-up on the Tactics page before the match.";
        }

        /// <summary>Bugünkü maçın kadrosunda (ilk 11 ve yedekler — o maçın kağıdı) iğneyle oynayacak sakatlar (Injuries.InjectionFor). GO TO MATCH uyarısı (UIShell.OnContinue). Maç günü değilse boş.</summary>
        public List<Player> InjectionPlayers(int seat)
        {
            var list = new List<Player>();
            var club = World.GetHumanClub(seat); var today = club == null ? null : MatchToday(club.Id);
            var lu = today == null ? null : club.Tactic?.Lineup?.ForCompetition(today.Competition); if (lu == null) return list;
            foreach (var kv in lu.Slots.OrderBy(kv => kv.Key))
            {
                if (!Lineup.IsPitchCode(kv.Value) && !Lineup.IsBenchCode(kv.Value)) continue;
                var p = World.GetPlayer(kv.Key); if (p != null && p.Injured && Injuries.InjectionFor(World, p, today)) list.Add(p);
            }
            return list;
        }

        // Hazırlık maçı, diğer ceza grubu ve maç kadrosundaki oyuncular sayılmaz.
        // Sakat ve kadro dışı oyuncular da kulübün bu gruptaki maçında ceza çeker.
        private void ServeSuspensions(Match match, int group, IEnumerable<PlayerMatch> squad)
        {
            var seen = new HashSet<int>(squad.Select(p => p.PlayerId));
            foreach (int id in new[] { match.HomeClubId, match.AwayClubId })
            {
                var club = World.GetClub(id);
                if (club == null) continue;
                foreach (int playerId in club.PlayerIds.Concat(club.YouthPlayerIds))
                {
                    var p = World.GetPlayer(playerId);
                    if (p == null || p.ClubId != id || p.Bans[group] <= 0 || !seen.Add(playerId)) continue;
                    p.Bans[group]--;
                }
            }
        }

        /// <summary>Raporu dünyaya işler: maç, goller, oyuncu istatistikleri (maç, gol, asist, puan), kondisyon = enerji, form +, sakatlıklar, sarı/kırmızı cezaları, ceza sayaçları.</summary>
        private void ApplyResult(Match m, MatchReport r)
        {
            m.Played = true; m.HomeGoals = r.HomeGoals; m.AwayGoals = r.AwayGoals; m.Goals.Clear();
            m.ExtraTime = r.ExtraTime; m.PensHome = r.HasShootout ? r.PensHome : -1; m.PensAway = r.HasShootout ? r.PensAway : -1;   // uzatma ve penaltı atışları (eleme)
            foreach (var e in r.Goals) m.Goals.Add(new MatchGoal { Minute = e.Minute, Added = e.Added, PlayerId = e.PlayerId, ClubId = e.Team == 0 ? m.HomeClubId : m.AwayClubId, Penalty = e.Chance == ChanceType.Penalty, OwnGoal = e.Type == MatchEventType.OwnGoal, NonShotGoal = e.Type == MatchEventType.NonShotGoal, AssistId = e.OtherId });
            m.Summary = MatchSummary.From(r);   // arka plan liginin maçında da (karar: rakip raporu her ligin kulübünde; kayıt büyür — tasarım §2.11) — maç sonu özeti (takım sayıları, oyuncu satırları): fikstürde maç satırına tıklayınca açılan pencere — rapor gün bitince tutulmaz
            var rng = new Random(unchecked(r.Seed * 3 + 11));
            var priorLoads = Fitness.RecentLoads(World, m.Date, new HashSet<int>(r.Players.Select(x => x.PlayerId)));
            int sg = Suspension.Group(m.Competition); var cfgS = GameConfig.Current;   // kart cezası grubu (yurt içi / Avrupa; hazırlık −1: ceza yok)
            foreach (var pm in r.Players)
            {
                var p = World.GetPlayer(pm.PlayerId); if (p == null) continue;
                if (p.Injured && cfgS.InjuryInjectionCost > 0)
                {   // İĞNE ÜCRETİ: maç kadrosundaki her iğneli sakat (ilk 11 ya da yedek, oyuna girse de girmese de; yalnız insan kulübü sakatı kadroya alabilir) — kulübünden Match Day Expenses
                    var payer = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value) : null;
                    if (payer != null && payer.IsHuman)
                    {
                        var opp = World.GetClub(m.HomeClubId == payer.Id ? m.AwayClubId : m.HomeClubId);
                        Finance.Book(payer, World.Calendar.Today, FinanceKind.MatchDayExpenses, -cfgS.InjuryInjectionCost, null, $"Painkilling injection: {p.Name} ({(m.HomeClubId == payer.Id ? "v" : "at")} {opp?.Name ?? "?"})");
                        GameLog.Event(World.Calendar.Today, $"iğne ücreti ({payer.Name}, {p.Name}): {Money.Format(cfgS.InjuryInjectionCost)}{(pm.Played ? "" : " — oyuna girmedi")}");
                    }
                }
                if (!pm.Played) continue;   // Kadro dışında kalanlarla aynı günlük ritim hesabı.
                int mins = pm.MinutesPlayed(r.TotalSeconds);
                priorLoads.TryGetValue(p.Id, out var priorLoad);
                bool earlyReturn = priorLoad.EarlyReturn(p);
                if (p.BackFromInjury)
                {
                    if (priorLoad.AdaptedAfter(mins)) p.BackFromInjury = false;
                    if (World.GetClub(pm.Team == 0 ? m.HomeClubId : m.AwayClubId)?.IsHuman == true)
                        GameLog.Event(m.Date, $"dönüş maçı ({p.Name}): {mins} dk, kondisyon {p.Condition} → {(int)Math.Round(pm.EnergyEnd)}");
                }
                if (m.Competition != CompetitionKind.Friendly)
                {   // genel sayaçlar (APPS, GLS, AST, son puanlar — LAST 5, AV RAT, maç formu çarpanı) yalnız resmî maçlardan; hazırlık maçı yalnız kendi yarışma kaydına (CompStats) yazılır
                    if (pm.Started) p.Apps++; else p.SubApps++;
                    p.Goals += pm.Goals; p.Assists += pm.Assists;
                    if (FormStars.CountsForForm(pm, mins))
                    {
                        p.RecentRatings.Add(pm.Rating);
                        while (p.RecentRatings.Count > Player.RecentCap) p.RecentRatings.RemoveAt(0);
                        int formWas = p.FormStar; FormStars.AfterRating(p, World.Calendar.Today);
                        if (p.FormStar != formWas)
                        {
                            var formClub = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value) : null;
                            if (formClub != null && formClub.IsHuman) GameLog.Event(World.Calendar.Today, $"form yıldızı ({formClub.Name}, {p.Name}): {FormStars.Sign(formWas)} → {FormStars.Sign(p.FormStar)} · {FormStars.Describe(p)} · CA {Rating.StarRating.Text(p.CurrentStars)}");
                        }
                    }
                }
                p.Condition = Fitness.AfterMatch(p.Condition, pm.EnergyEnd);
                if (!p.Injured && !pm.Injury.HasValue)
                    p.Sharpness = TeamTraining.SharpnessAfterMatch(p.Sharpness, mins, m.Competition == CompetitionKind.Friendly, priorLoad.WeekMinutes, earlyReturn);
                if (p.Injured)
                {   // ENJEKSİYONLA OYNADI (Injuries.InjectionFor; yalnız insan kulübü sakatı kadroya alabilir): maç biter bitmez sakatlık uzar (7–21 gün), sınıfı büyüyebilir; maçta yeniden sakatlandıysa uzun olanı geçerli; sakatlık iğneli sayılır
                    var was = p.Injury.Severity; int left0 = p.Injury.DaysLeft(World.Calendar.Today);
                    int extra = Injuries.Aggravate(p.Injury, MoraleModel.Salt(MoraleModel.MatchSalt(World, m), 0x1A3D, p.Id));
                    if (pm.Injury.HasValue) { var inj = Injuries.Make(pm.Injury.Value, World.Calendar.Today, rng, Injuries.MatchCause(r, pm.PlayerId)); if (inj.TotalDays > p.Injury.DaysLeft(World.Calendar.Today)) Injuries.Apply(p, inj, rng); }
                    p.Injury.InjectionUsed = true;   // sakatlık başına tek iğne: iyileşene kadar bir daha hak çıkmaz (maçta yeniden sakatlanıp sakatlık değişse de)
                    var owner = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value) : null;
                    GameLog.Event(World.Calendar.Today, $"enjeksiyonla oynadı ({owner?.Name}, {p.Name}): kalan {left0} gün → {p.Injury.DaysLeft(World.Calendar.Today)} gün (+{extra}), {Injuries.SeverityLabel(was)} → {Injuries.SeverityLabel(p.Injury.Severity)}{(pm.Injury.HasValue ? "; maçta yeniden sakatlandı" : "")}");
                    if (owner != null && owner.IsHuman && owner.Seat >= 0 && owner.Seat < World.HumanSeats && SeatOccupied[owner.Seat])
                        Post(owner.Seat, InboxKind.Player, $"{p.Name}: injury aggravated", $"**{p.Name}** played through his injury with a painkilling injection and it has got worse: **{p.Injury.Name}**, {Injuries.OutFor(p.Injury, World.Calendar.Today)} ({Injuries.SeverityLabel(p.Injury.Severity).ToLowerInvariant()}).");
                }
                else if (pm.Injury.HasValue) { var inj = Injuries.Make(pm.Injury.Value, World.Calendar.Today, rng, Injuries.MatchCause(r, pm.PlayerId)); Injuries.Apply(p, inj, rng); }   // iyileşme hızı fizyo kadrosuna göre (Injuries.DayTick)
                if (sg >= 0)
                {   // ceza ve sarı sayacı maçın grubunda (Sim.Suspension): ikinci sarı SuspensionSecondYellow, doğrudan kırmızı SuspensionStraightRed maç; grubun sarıları SuspensionYellowLimit'te 1 maç
                    int lim = Math.Max(1, cfgS.SuspensionYellowLimit);
                    if (pm.Red)
                    {
                        if (pm.Dismissal == DismissalKind.StraightRed) p.Bans[sg] += cfgS.SuspensionStraightRed;
                        else if (pm.Dismissal == DismissalKind.SecondYellow) p.Bans[sg] += cfgS.SuspensionSecondYellow;
                    }
                    // Sarı kart birikimi: ikinci sarıdan atılanın iki sarısı kırmızıya dönmüştür, sayılmaz; sarıdan sonra doğrudan kırmızı görenin sarısı sayılır.
                    if (pm.Yellow > 0 && (!pm.Red || pm.Dismissal == DismissalKind.StraightRed)) { p.GroupYellows[sg] += pm.Yellow; if (p.GroupYellows[sg] >= lim) { p.GroupYellows[sg] -= lim; p.Bans[sg] += 1; } }
                }
            }
            RecordCompStats(m, r);   // yarışma başına sezon istatistikleri (gol, asist, puan, maçın oyuncusu, kart, gol yemeden biten maç)
            ObligationsAfterMatch(m, r);   // transferlerin maç sayısı / gol kalemleri (lig maçı)
            LoansAfterMatch(m, r);   // kiralık oyuncuların ay sayaçları (resmî maç)
            ContractsAfterMatch(m, r);   // sözleşmelerin maç başı, gol ve asist primleri; N maçtan sonra maaş maddesi (lig maçı)
            MoraleModel.AfterMatch(World, m, r);   // moral: sonuç, tablo, seri, kişisel maç, kadro dışı kalma (Sim.MoraleModel)
            PlayTalksAfterMatch(m, r);   // oynama süresi: konuşmaya gelme kurası, sözün sayımı, küskünlüğün oynayarak geçmesi (ceza sayacı düşmeden önce: bu maçın cezalısı belli)
            // Galibiyet primi: kazanan tarafın vadettiği toplam para maç sonunda kasadan düşer (Bonuses); beraberlik ve mağlubiyette ödenmez
            if (m.HomeBonus > 0 && m.HomeGoals > m.AwayGoals) { var hcb = World.GetClub(m.HomeClubId); if (hcb != null) Finance.Book(hcb, World.Calendar.Today, FinanceKind.Bonuses, -m.HomeBonus, m.Competition, $"win bonus v {World.GetClub(m.AwayClubId)?.Name}"); }
            if (m.AwayBonus > 0 && m.AwayGoals > m.HomeGoals) { var acb = World.GetClub(m.AwayClubId); if (acb != null) Finance.Book(acb, World.Calendar.Today, FinanceKind.Bonuses, -m.AwayBonus, m.Competition, $"win bonus at {World.GetClub(m.HomeClubId)?.Name}"); }
            // Moral ve oynama süresi değerlendirilirken oyuncu hâlâ cezalıdır.
            // Maç kadrosu hariç tutulur, yeni cezalar bu maçta eksilmez.
            if (sg >= 0) ServeSuspensions(m, sg, r.Players);
            // İki takımın da gerçekte oynadığı seçenekler dakika payına göre gelişir.
            // O gün oynanan seçenekler gün sonunda düşmez (TacticFamiliarity.EndDay — FinishAdvanceDay).
            for (int side = 0; side < 2; side++)
            {
                var fc = World.GetClub(side == 0 ? m.HomeClubId : m.AwayClubId); if (fc == null) continue;
                var u = r.Usage[side]; if (u == null || u.TotalSec <= 0) continue;
                AiTactics.InitStyleFamiliarity(World, fc);
                fc.Familiarity.AddMatch(u, GameConfig.Current.FamMatchGain);
                AiTactics.SyncStyleFamiliarity(fc);
                if (fc.IsHuman) FamLog(fc, $"match {r.HomeName} {r.HomeGoals}-{r.AwayGoals} {r.AwayName} (+{GameConfig.Current.FamMatchGain:0.##} per area, by minutes: {UsageText(u, fc.Familiarity)})");
            }
            // TAKIM GÜNLÜĞÜ — maç günü bloğu (insan kulüpleri): maça giren antrenman seviyeleri, motor çarpanları, rakip, maçın sayıları (seviyeler henüz bugünün erimesini görmedi — DailyCondition gün sonunda)
            if (GameLog.IsOpen && GameConfig.Current.TeamLog)
                for (int side = 0; side < 2; side++)
                {
                    var tc = World.GetClub(side == 0 ? m.HomeClubId : m.AwayClubId); if (tc == null || !tc.IsHuman || !GameLog.TeamWanted(tc.Seat)) continue;
                    try { TeamLogMatch(tc, World.GetClub(side == 0 ? m.AwayClubId : m.HomeClubId), m, r, side); } catch { }   // günlük oyunu durdurmaz
                }
        }

        /// <summary>Maçta oynanan seçeneklerin süreleri (dakika) — günlük satırı.</summary>
        private static string UsageText(TacticUsage u, TacticFamiliarity fam)
        {
            var parts = new List<string>();
            string M(double sec) => (sec / 60.0).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "'";
            for (int i = 0; i < u.FormSec.Length; i++) if (u.FormSec[i] > 0) parts.Add($"{fam.OptionName(FamArea.Formation, i)} {M(u.FormSec[i])}");
            if (u.OtherFormSec > 0) parts.Add($"other shape {M(u.OtherFormSec)}");
            for (int i = 0; i < 5; i++) if (u.StyleSec[i] > 0) parts.Add($"{TacticFamiliarity.OptionLabel(FamArea.Style, i)} {M(u.StyleSec[i])}");
            for (int i = 0; i < 5; i++) if (u.MentSec[i] > 0) parts.Add($"{TacticFamiliarity.OptionLabel(FamArea.Mentality, i)} {M(u.MentSec[i])}");
            return string.Join(" · ", parts) + $" of {M(u.TotalSec)}";
        }

        /// <summary>Familiarity günlüğü (GameLog.Familiarity — geçici ölçüm günlüğü): tarih · kulüp · olay · üç alanın bütün değerleri.</summary>
        private void FamLog(Club club, string what) => GameLog.Familiarity($"{World.Calendar.Today:yyyy-MM-dd} · {club.Name} · {what}\n      {club.Familiarity.Dump()}");

        /// <summary>Bugünün Tactical seansında ne çalışılacağı seçilmemişse (çalışmalardan biri eksik) Continue'nun ret gerekçesi; yoksa null. Maç günü, vekil ve otomatik oynatmada sorulmaz
        /// (vekilde ayarsız seans etkin taktiğin dizilişini, stilini ve mentalitesini çalışır — AutoWorks).</summary>
        public string TacticalPlanProblem(int seat)
        {
            var club = World.GetHumanClub(seat); if (club == null || AutoPlay || AiSeatClub(club) || !club.Familiarity.IsSet || World.Draft == null || (World.Draft.Active && !World.Draft.Resolved)) return null;
            int d = World.Calendar.DayIndex; if (IsMatchDay(club.Id, d) || Holiday.On(World, club.Id)) return null;   // tatilde seans yok
            var (am, pm) = club.Training.Get(d, World.Calendar.Today.DayOfWeek, template: false);
            for (int half = 0; half < 2; half++)
                if ((half == 0 ? am : pm) == TrainingSession.Tactical && !club.Training.PlanComplete(d, half))
                    return $"Today's {(half == 0 ? "morning" : "afternoon")} Tactical session is not set — choose what to work on on the Training page.";
            return null;
        }

        /// <summary>ÖZEL DİZİLİŞİN KAYDI (Tactics › REGISTER): etkin taktiğin sahadaki şekli — on bir yer; hazır dizilişlerden ve kulübün kayıtlı dizilişlerinden biri değil — verilen adla kulübün
        /// dizilişlerine eklenir (TacticFamiliarity.Customs; en çok GameConfig.FamCustomMax; ad boş olamaz, en çok FamCustomNameMax karakter, hazır diziliş ve öteki kayıtlı adlarla çakışamaz).
        /// Değeri ve tabanı öteki seçenekler gibi GameConfig.FamStart aralığından çekilir (dünya seed'i + kulüp + şekil: aynı kayıt hep aynı değer). Kayıttan sonra şekil Tactical çalışmasında seçilir,
        /// maçta oynandığı süreyle kazanır, FORMATION menüsünde durur.</summary>
        private CommandResult RegisterFormation(int seat, string rawName)
        {
            var club = World.GetHumanClub(seat); if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
            var fam = club.Familiarity; var lu = club.Lineup; var cfg = GameConfig.Current;
            if (!fam.IsSet) return CommandResult.Fail("Tactic familiarity is not set up in this saved game.");
            if (lu == null || lu.StarterCount != 11) return CommandResult.Fail("Put eleven players on the pitch first.");
            if (fam.IndexOf(lu) >= 0) return CommandResult.Fail("This formation is already in your list.");
            string name = (rawName ?? "").Trim();
            if (name.Length == 0) return CommandResult.Fail("Give the formation a name.");
            if (name.Length > cfg.FamCustomNameMax) return CommandResult.Fail($"The name can be at most {cfg.FamCustomNameMax} characters.");
            if (name.IndexOf('/') >= 0 || name.IndexOf('\\') >= 0) return CommandResult.Fail("The name cannot contain a slash.");   // açılır listeler "/" işaretini alt menü sayar
            if (Sim.Lineup.Formations.Any(f => string.Equals(f.name, name, StringComparison.OrdinalIgnoreCase)) || fam.CustomSlots(name) != null) return CommandResult.Fail("That name is already used by another formation.");
            if (fam.Customs.Count >= cfg.FamCustomMax) return CommandResult.Fail($"You can register at most {cfg.FamCustomMax} formations.");
            int mask = lu.PitchMask;
            var rnd = new Random(unchecked(World.Settings.Seed * 31 + club.Id * 131 + fam.Customs.Count * 7919 + mask));
            double lo = cfg.FamStart != null && cfg.FamStart.Length > 0 ? cfg.FamStart[0] : 40, hi = cfg.FamStart != null && cfg.FamStart.Length > 1 ? cfg.FamStart[1] : lo;
            double v = lo + rnd.NextDouble() * Math.Max(0, hi - lo);
            fam.AddCustom(name, lu.OccupiedCodes, v, v);
            GameLog.Event(World.Calendar.Today, $"özel diziliş kaydı ({club.Name}): {name} [{string.Join(" ", fam.Customs[fam.Customs.Count - 1].Slots)}] aşinalık {v:0.0}");
            FamLog(club, $"formation registered: {name} [{string.Join(" ", fam.Customs[fam.Customs.Count - 1].Slots)}] (starts at {v:0.00})");
            return CommandResult.Success($"{name} registered.");
        }

        /// <summary>Önümüzdeki `days` günün sonunda kulübün aşinalık tablosu (ekran projeksiyonu — Training / Home; durumu değiştirmez): takvimdeki Tactical seansları O ANDAKİ ayarlarıyla (× antrenör),
        /// maç günlerinde etkin taktiğin dizilişi / stili / mentalitesi tam maç oynanmış sayılır, her gün sonunda düşme.</summary>
        public TacticFamiliarity ProjectFamiliarity(Club club, int days)
        {
            var f = club.Familiarity.Clone(); if (!f.IsSet) return f;
            var cfg = GameConfig.Current; double coachT = StaffEffects.TacticalFactor(World, club); var t = club.Tactic;
            for (int i = 0; i < days; i++)
            {
                int d = World.Calendar.DayIndex + i;
                if (IsMatchDay(club.Id, d))
                {
                    if (t != null) { f.Gain(FamArea.Formation, f.IndexOf(t.Lineup), cfg.FamMatchGain); f.Gain(FamArea.Style, (int)t.Style, cfg.FamMatchGain); f.Gain(FamArea.Mentality, (int)t.Mentality, cfg.FamMatchGain); }
                }
                else
                {
                    var (am, pm) = club.Training.Get(d, World.Settings.SeasonStart.AddDays(d).DayOfWeek, template: false);
                    for (int half = 0; half < 2; half++)
                    {
                        if ((half == 0 ? am : pm) != TrainingSession.Tactical) continue;
                        var works = club.Training.Plan(d, half); if (works == null) continue;
                        double g = cfg.FamSessionGain / TrainingSchedule.WorksPerSession * coachT * TeamTraining.Participation(World, club, d);   // × katılım payı (oyuncu başına dinlenme)
                        foreach (var wk in works) { f.Gain(FamArea.Formation, wk.Form, g); f.Gain(FamArea.Style, wk.Style, g); f.Gain(FamArea.Mentality, wk.Ment, g); }
                    }
                }
                f.EndDay(cfg.FamDecayPerDay);
            }
            return f;
        }

        // Biten günün seansları, maçta kullanılan seçenekler ve kullanılmayanların
        // aşınması iki menajer türünde de aynı sırayla uygulanır.
        private void FinishFamiliarityDay(Club club, int dayDone, DayOfWeek dowDone)
        {
            if (!club.IsHuman && club.PlayerIds.Count < 11 && !club.Familiarity.IsSet) return;
            AiTactics.InitStyleFamiliarity(World, club);
            var cfg = GameConfig.Current;
            var fam = club.Familiarity;
            if (!IsMatchDay(club.Id, dayDone))
            {
                var (am, pm) = SessionsOf(club, dayDone, dowDone);
                bool auto = !club.IsHuman || AutoPlay || AiSeatClub(club);
                for (int half = 0; half < 2; half++)
                {
                    if ((half == 0 ? am : pm) != TrainingSession.Tactical) continue;
                    int src = HolidaySourceDay(club, dayDone);
                    var works = club.Training.Plan(dayDone, half)
                        ?? (src >= 0 && club.Training.PlanComplete(src, half) ? club.Training.Plan(src, half) : null)
                        ?? (auto ? AutoWorks(club) : null);
                    string hn = half == 0 ? "morning" : "afternoon";
                    if (works == null)
                    {
                        if (club.IsHuman) FamLog(club, $"Tactical session ({hn}) — nothing chosen, nothing trained");
                        continue;
                    }
                    double coachT = StaffEffects.TacticalFactor(World, club);
                    double gain = cfg.FamSessionGain / TrainingSchedule.WorksPerSession
                        * coachT * TeamTraining.Participation(World, club, dayDone);
                    foreach (var wk in works)
                    {
                        fam.Gain(FamArea.Formation, wk.Form, gain);
                        fam.Gain(FamArea.Style, wk.Style, gain);
                        fam.Gain(FamArea.Mentality, wk.Ment, gain);
                    }
                    if (club.IsHuman) FamLog(club, $"Tactical session ({hn}): " + string.Join(" + ", works.Select(wk => $"[{fam.OptionName(FamArea.Formation, wk.Form)} / {TacticFamiliarity.OptionLabel(FamArea.Style, wk.Style)} / {TacticFamiliarity.OptionLabel(FamArea.Mentality, wk.Ment)}]")) + $" (+{gain:0.###} each, coaching ×{coachT:0.00})");
                }
            }
            fam.EndDay(cfg.FamDecayPerDay);
            AiTactics.SyncStyleFamiliarity(club);
            if (club.IsHuman) FamLog(club, $"day end (−{cfg.FamDecayPerDay:0.###} for everything not trained or played today)");
        }

        // İlk maçtan önce henüz bir on bir yoksa YZ kadrosuna uyan temel planı çalışır.
        private TacticalWork[] AutoWorks(Club club)
        {
            var t = club.Tactic;
            if (!club.IsHuman && (t?.Lineup == null || t.Lineup.StarterCount < 11))
            {
                var lineup = Lineup.AutoPick(World, club);
                t = new Tactic { Lineup = lineup, Style = AiTactics.BaseStyle(World, club, lineup), Mentality = Mentality.Balanced };
            }
            var w = new TacticalWork { Form = club.Familiarity.IndexOf(t?.Lineup), Style = t == null ? -1 : (int)t.Style, Ment = t == null ? -1 : (int)t.Mentality, Src = club.ActiveTactic + 1 };
            var a = new TacticalWork[TrainingSchedule.WorksPerSession];
            for (int i = 0; i < a.Length; i++) a[i] = w;
            return a;
        }

        /// <summary>Maçın oyuncu istatistiklerini oyuncuların yarışma kaydına (Player.CompStats, anahtar maçın yarışması) işler: maç (ilk 11 / yedek), gol, asist, şut, dakika, sarı / kırmızı,
        /// puan; maçın oyuncusu = maçtaki en yüksek puan (iki takımdan, eşitlikte rapordaki ilk); gol yemeden biten maç = ilk 11'de kalede başlayan, takımı gol yemedi.</summary>
        private void RecordCompStats(Match m, MatchReport r)
        {
            int comp = (int)m.Competition;
            PlayerMatch motm = null;
            foreach (var pm in r.Players) if (pm.Played && (motm == null || pm.Rating > motm.Rating)) motm = pm;
            foreach (var pm in r.Players)
            {
                if (!pm.Played) continue;
                var p = World.GetPlayer(pm.PlayerId); if (p == null) continue;
                var cs = p.StatsFor(comp);
                if (pm.Started) cs.Apps++; else cs.SubApps++;
                cs.Goals += pm.Goals; cs.Assists += pm.Assists; cs.Shots += pm.Shots; cs.Minutes += pm.MinutesPlayed(r.TotalSeconds);
                cs.Yellows += pm.Yellow; if (pm.Red) cs.Reds++;
                cs.RatingSum += pm.Rating; cs.Rated++;
                if (pm == motm) cs.MotM++;
                if (pm.Started && pm.Slot == "GK" && (pm.Team == 0 ? r.AwayGoals : r.HomeGoals) == 0) cs.CleanSheets++;
            }
        }

        // ---------- Takım günlüğü (GameLog.Team — insan kulübü başına ayrı dosya; geçici ölçüm günlüğü, GameConfig.TeamLog; ağ istemcisinde yalnız kendi kulübü — GameLog.TeamSeat) ----------
        // Günlük yalnız okur, oyun durumunu değiştirmez: ağda kopyalar farklı kulüpleri yazar, durum özeti aynı kalmalı.
        private readonly Dictionary<int, System.Text.StringBuilder> _teamLogDay = new Dictionary<int, System.Text.StringBuilder>();

        /// <summary>Gün sonu kaydı (insan kulübü): günün seansları, antrenör çarpanlarının hesabı (StaffEffects.CoachDetail), beş alanın hesabı adım adım (TeamTraining.DayTick izi: dünkü seviye − erime, her seansın
        /// kazanımı), yeni seviye · nötr · normalize değer · motordaki karşılığı. Metin hazırlanır; Tactical ve maç formu satırı eklenip gün sonunda yazılır (TeamLogFlush).</summary>
        private System.Text.StringBuilder TeamLogDay(Club club, int dayDone, TrainingSession am, TrainingSession pm, bool matchDay, bool template, string[] trace)
        {
            var date = World.Settings.SeasonStart.AddDays(dayDone); var lv = club.TrainingLevels ?? TeamTraining.Neutral; var neutral = TeamTraining.Neutral; var c = GameConfig.Current;   // yalnız okunur: günlük oyun durumunu değiştirmez
            string Ses(TrainingSession s) => s == TrainingSession.None ? "seçilmedi" : TrainingSchedule.Label(s);
            string pad = new string(' ', 15);
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(new string('─', 110));
            sb.AppendLine($"{date:yyyy-MM-dd ddd} · GÜN SONU · " + (matchDay ? "maç günü — seans yok, yalnız erime" : $"sabah {Ses(am)} · öğleden sonra {Ses(pm)}" + (template ? " (vekil / otomatik oynatma — ayarsız gün fikstür planıyla)" : "")));
            if (!matchDay)   // maç günü seans yok: antrenör çarpanı işlemez, yazılmaz
            {
                sb.AppendLine("  antrenör çarpanları (seans kazanımını çarpar):");
                foreach (var a in TeamTraining.All) sb.AppendLine($"    {TeamTraining.Label(a),-11}{StaffEffects.CoachDetail(World, club, a)}");
            }
            sb.AppendLine($"  alan seviyeleri (0–100): dün − erime = … · seans + kazanım [kazanç × antrenör × pay × (1 − seviye/100)] = …   (kazanç: beceri alanları {c.TrainSessionGain:0.##}, Physical {c.TrainPhysicalSessionGain:0.##}; Match Practice dört beceri alanına pay {TeamTraining.MatchPracticeShare:0.##})");
            foreach (var a in TeamTraining.All)
            {
                int i = (int)a; double v = TeamTraining.Normalized(lv[i], a);
                sb.AppendLine($"    {TeamTraining.Label(a),-11}{trace[i]}");
                sb.AppendLine($"{pad}→ bugün {lv[i]:0.00} · nötr {neutral[i]:0.00} · normalize {v:+0.000;-0.000;0.000} · maçta: {TeamTraining.MatchEffectText(a, v)}");
            }
            return sb;
        }

        /// <summary>Gün sonu kayıtlarını yazar: DailyCondition'da hazırlanan hesap + Training sayfasındaki öteki iki satırın gün sonu değeri (Tactical: etkin taktiğin aşinalığı — aşinalığın gün sonu
        /// işlendikten sonra; Match Practice: kadronun ortalama maç formu). Kulüp id sırasıyla.</summary>
        private void TeamLogFlush()
        {
            foreach (var kv in _teamLogDay.OrderBy(k => k.Key))
            {
                var club = World.GetClub(kv.Key); if (club == null) continue;
                try
                {
                    string fam = club.Familiarity.IsSet ? club.Familiarity.Of(club.Tactic).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : "—";
                    kv.Value.Append($"  öteki satırlar: Tactical — etkin taktiğin aşinalığı {fam} (ayrıntısı Familiarity günlüğünde) · Match Practice — kadronun ortalama maç formu {TeamTraining.SquadSharpness(World, club):0.0}");
                    GameLog.Team(club.Name, kv.Value.ToString());
                }
                catch { }   // günlük oyunu durdurmaz
            }
            _teamLogDay.Clear();
        }

        /// <summary>Maç günü bloğu (insan kulübü; çift çizgiyle ayrılır): maça giren seviyeler (dünün gün sonu değerleri — maç gününün erimesi maçtan sonra işlenir), her alanın motordaki çarpanları
        /// (TeamTraining.MatchEffectText), rakibin seviyeleri ve maçın sayıları (biz – rakip).</summary>
        private void TeamLogMatch(Club club, Club opp, Match m, MatchReport r, int side)
        {
            var lv = club.TrainingLevels ?? TeamTraining.Neutral; var neutral = TeamTraining.Neutral; var st = r.Stats[side]; var so = r.Stats[1 - side];   // yalnız okunur: günlük oyun durumunu değiştirmez
            int gf = side == 0 ? r.HomeGoals : r.AwayGoals, ga = side == 0 ? r.AwayGoals : r.HomeGoals;
            string bar = new string('═', 110);
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(bar);
            sb.AppendLine($"{World.Calendar.Today:yyyy-MM-dd ddd} · MAÇ GÜNÜ · {r.HomeName} {r.HomeGoals}-{r.AwayGoals} {r.AwayName} · {CompetitionLabel(m.Competition)} · {(side == 0 ? "ev sahibi" : "deplasman")}");
            sb.AppendLine("  maça giren seviyeler (dünün gün sonu değerleri — maç gününün erimesi maçtan sonra işlenir) ve motordaki çarpanları:");
            foreach (var a in TeamTraining.All)
            {
                int i = (int)a; double v = TeamTraining.Normalized(lv[i], a);
                sb.AppendLine($"    {TeamTraining.Label(a),-11}{lv[i],6:0.00} · nötr {neutral[i]:0.00} · normalize {v:+0.000;-0.000;0.000} → {TeamTraining.MatchEffectText(a, v)}");
            }
            if (opp != null)
            {
                var lo = opp.TrainingLevels ?? TeamTraining.Neutral;
                sb.AppendLine($"  rakip {opp.Name} ({(opp.IsHuman ? "insan" : "yapay zekâ")}): " + string.Join(" · ", TeamTraining.All.Select(a => $"{TeamTraining.Label(a)} {lo[(int)a]:0.0} ({TeamTraining.Normalized(lo[(int)a], a):+0.00;-0.00;0.00})")));
            }
            sb.AppendLine($"  maçın sayıları (biz – rakip): gol {gf}-{ga} · xG {st.Xg:0.00}-{so.Xg:0.00} · şut {st.Shots}-{so.Shots} (isabetli {st.OnTarget}-{so.OnTarget}) · büyük fırsat {st.BigChances}-{so.BigChances} · topla oynama {r.Possession.Label(side)}"
                        + $" · pas {st.PassesOk}/{st.Passes} – {so.PassesOk}/{so.Passes} · müdahale {st.TacklesWon}/{st.Tackles} – {so.TacklesWon}/{so.Tackles} · pas kesme {st.Interceptions}-{so.Interceptions}");
            sb.Append(bar);
            GameLog.Team(club.Name, sb.ToString());
        }

        private bool HasIndividualPlan(Club club) =>
            (club.IsHuman || LoanAi.Tracked(World, club)) && !Holiday.On(World, club.Id);

        private void AdvanceIndividualTraining(int dayDone)
        {
            foreach (var club in World.Clubs)
            {
                if (!HasIndividualPlan(club) || IsMatchDay(club.Id, dayDone)) continue;
                foreach (var pid in club.PlayerIds.Concat(club.YouthPlayerIds).Distinct())
                {
                    var p = World.GetPlayer(pid);
                    if (p == null || p.Injured || p.Retired || (club.IsHuman && TeamTraining.Resting(p, dayDone))) continue;
                    if (!p.LearningPosition.HasValue && !p.FocusAttr.HasValue) continue;
                    double coachI = StaffEffects.IndividualFactor(World, club, p);   // antrenör çarpanı iki hızı da çarpar (kaleciye kaleci koçu; gence gençlerle çalışma)
                    bool mail = club.IsHuman && club.Seat >= 0;   // sonuç mesajı: altında oyuncunun nitelikleri (IndividualCardPrefix)
                    if (p.LearningPosition != null)
                    {
                        var pos = p.LearningPosition.Value;
                        int reached = Sim.IndividualTraining.DayTick(p, false, World.Settings.Seed, dayDone, coachI);
                        if (reached < 0 && mail)
                            Post(club.Seat, InboxKind.Player, $"{p.Name}: not ready at {Sim.IndividualTraining.Label(pos)}",
                                $"His individual training did not come off — **he is still not ready to play at {Sim.IndividualTraining.Label(pos)}**.\n\nHe starts work on it again.", IndividualCardPrefix + "-1", p.Id);
                        if (reached > 0 && mail)
                            Post(club.Seat, InboxKind.Player, reached >= 20 ? $"{p.Name} is now natural at {Sim.IndividualTraining.Label(pos)}" : $"{p.Name} can now play at {Sim.IndividualTraining.Label(pos)}",
                                $"His individual training is complete: **{Sim.IndividualTraining.Label(pos)}** is now {(reached >= 20 ? "a natural position" : "an accomplished position")} for him ({PositionFormat.Fm(p.Position, p.AltPositions)}).", IndividualCardPrefix + "-1", p.Id);
                    }
                    if (p.FocusAttr != null)
                    {
                        var fa = p.FocusAttr.Value; string fname = Sim.IndividualTraining.FocusLabel(fa);
                        int faBefore = p.Attributes[fa];
                        int step = Sim.IndividualTraining.FocusDayTick(p, false, World.Settings.Seed, dayDone, coachI);
                        Development.Log(p, Development.MonthIndex(World.Calendar.Today), fa, p.Attributes[fa] - faBefore);   // gelişim kaydı (oyuncu sayfası › DEVELOPMENT grafiği)
                        string card = IndividualCardPrefix + (int)fa;   // yazıda rakam yok (karar); altında oyuncunun nitelikleri
                        if (step > 0 && mail)
                            Post(club.Seat, InboxKind.Player, $"{p.Name}: {fname} improved", $"His additional focus has paid off — **{fname} has gone up a step**.\n\nHe keeps working on it.", card, p.Id);
                        else if (step == -2 && mail)
                            Post(club.Seat, InboxKind.Player, $"{p.Name}: no progress in {fname}", $"His additional focus did not come off — **{fname} has not improved**.\n\nHe starts work on it again.", card, p.Id);
                        else if (step == -1 && mail)
                            Post(club.Seat, InboxKind.Player, $"{p.Name}: {fname} at its maximum", $"**{fname}** can improve no further, so his additional focus has ended.\n\nPick a new one on the Training page if you wish.", card, p.Id);
                    }
                }
            }
        }

        // Son yedi günün takım planı. Kayıtlı seans yoksa o güne ait fikstür planı
        // kullanılır. Önceki bireysel katılımlar saklanmadığı için bu bir takım tahminidir.
        private int WeeklyTrainingLoad(Club club, int day, int today)
        {
            int total = today;
            for (int d = Math.Max(0, day - 6); d < day; d++)
            {
                if (IsMatchDay(club.Id, d)) continue;
                var slots = club.Training.TryGet(d, out var saved) ? saved
                    : SessionsOf(club, d, World.Settings.SeasonStart.AddDays(d).DayOfWeek);
                total += TeamTraining.Load(slots.am) + TeamTraining.Load(slots.pm);
            }
            return total;
        }

        /// <summary>Günlük kondisyon, form, takım antrenmanı (§9.2, §11.8): maç oynamayan sağlıklı oyuncu günde (taban + kondisyon açığının yüzdesi — ikisi de oyuncu başına her gün aralıktan kurayla, Fitness.DailyRecovery) kondisyon + seansların etkisi (TeamTraining.ConditionMod — aralıktan oyuncu ve gün başına
        /// kurayla, GameConfig.TrainCond*: Rest [+2, +4], sakin seanslar [0, +1], Attacking / Defending [−2, −1], Physical [−3, −2], Match Practice [−4, −3]; Fitness.DailyGain; maç günü oynamayan yalnız normal toparlanmayı alır), tavan 100; form iki günde 1 düşer, Match Practice seans başına +2 (80'e kadar). Kulübün beş alan seviyesi güncellenir (TeamTraining.DayTick; antrenör çarpanı).
        /// Antrenman sakatlığı: maç olmayan günde yük × yatkınlık × kondisyon eksikliğiyle (TeamTraining); insan kulübüne mesaj. Bütün kulüpler (Avrupa rakipleri dâhil).</summary>
        private void DailyCondition(int dayDone, DayOfWeek dowDone)
        {
            var c = GameConfig.Current;
            // Maç özeti, bir dakikadan az oynayanları da içerir. Kullanılmayan yedekler özette yoktur.
            var played = new HashSet<int>();
            var date = World.Settings.SeasonStart.AddDays(dayDone);
            var recent = Fitness.RecentLoads(World, date);
            foreach (var match in MatchesOn(date))
                if (match.Played && match.Summary != null)
                    foreach (var line in match.Summary.Players) played.Add(line.PlayerId);
            foreach (var club in World.Clubs)
            {
                bool md = IsMatchDay(club.Id, dayDone);
                var (am, pm) = SessionsOf(club, dayDone, dowDone);   // yapay zekâ ve vekil: ayarsız gün fikstüre bakan planla (TrainingSchedule.PlanFor)
                // Gerçekte uygulanan uzmanlık seansı, otomatik planlarda da aynı
                // takvimden okunur. Tatilde iptal edilen bir seansa katkı verme.
                if (!md && (TeamTraining.Special(am) || TeamTraining.Special(pm)
                    || (club.Training.TryGet(dayDone, out var planned) && (TeamTraining.Special(planned.am) || TeamTraining.Special(planned.pm)))))
                    club.Training.Set(dayDone, am, pm);
                bool indOn = HasIndividualPlan(club);
                // Dönem başında ve ay başında yalnız boş hedeflere bak.
                bool assign = indOn && !club.IsHuman && (dayDone == 0 || date.Day == 1);
                int load = md ? 0 : TeamTraining.Load(am) + TeamTraining.Load(pm);
                int week = load > 0 ? WeeklyTrainingLoad(club, dayDone, load) : 0;
                int practice = md ? 0 : (am == TrainingSession.MatchPractice ? 1 : 0) + (pm == TrainingSession.MatchPractice ? 1 : 0);
                bool tlog = club.IsHuman && GameLog.TeamWanted(club.Seat);   // takım günlüğü (insan kulüpleri; ağ istemcisinde yalnız kendi kulübü): günün hesabı adım adım toplanır, gün sonunda yazılır (TeamLogFlush)
                string[] trace = tlog ? new string[TeamTraining.Areas] : null;
                TeamTraining.DayTick(TeamTraining.LevelsOf(club), am, pm, md, TeamTraining.DayFactors(World, club, dayDone, StaffEffects.CoachFactors(World, club)), trace);   // alan başına antrenör çarpanı (teknik ekip) × katılım payı (oyuncu başına dinlenme: dinlenenler kazancı azaltır)
                if (tlog) { try { _teamLogDay[club.Id] = TeamLogDay(club, dayDone, am, pm, md, AutoPlay || AiSeatClub(club), trace); } catch { } }   // günlük oyunu durdurmaz
                double recover = StaffEffects.RecoveryFactor(World, club), injRisk = StaffEffects.InjuryRiskFactor(World, club);   // kondisyon koçları
                var hurt = new List<(Player p, Injury inj, int sessionLoad)>();
                void Train(int pid, bool matchDay, TrainingSession morning, TrainingSession afternoon,
                    int dailyLoad, int weeklyLoad, int rehearsals, bool individual)
                {
                    var p = World.GetPlayer(pid); if (p == null) return;
                    // Yoklama A takımın çalışma takvimine göre tutulur.
                    // Altyapı çalışması, kişisel izin ve maç katılım sayılmaz.
                    bool rest = club.IsHuman && TeamTraining.Resting(p, dayDone);
                    if (load > 0)
                        TeamTraining.RecordAttendance(p, dayDone, club.PlayerIds.Contains(pid) &&
                            !p.Injured && !rest && !played.Contains(pid));
                    if (assign && !p.Injured)
                        Sim.IndividualTraining.FillEmpty(p, World.Settings.Seed, dayDone);
                    MoraleModel.Daily(p, dayDone, World.Settings.Seed);   // moral 3 günde 0–2 puan (kura) merkeze gevşer (sakat da)
                    if (p.Injured) return;
                    if (played.Contains(pid)) return;
                    recent.TryGetValue(pid, out var previous);
                    double returnLoad = !rest && dailyLoad > 0 ? previous.ReturnLoad(p) : 0;
                    double strain = rest ? 0 : Fitness.TrainingStrain(previous, weeklyLoad, dailyLoad) * Fitness.TrainingDose(returnLoad);   // OYUNCU BAŞINA DİNLENME: antrenmana çıkmaz — sakatlık riski yok, iki seans da Rest sayılır, idman maçının maç formu ve bireysel antrenmanın yükü yok
                    // antrenman sakatlığı (önce: o günkü antrenmanda olur): olasılık yük × yatkınlık (0,5–1,5) × (1 + kondisyon eksikliği); deterministik (seed, gün, kulüp, oyuncu)
                    if (dailyLoad > 0 && !rest)
                    {
                        double prone = 0.5 + p.Hidden.Fm(HiddenAttr.InjuryProneness) / 20.0;
                        double risk = c.TrainingInjuryPerMille / 1000.0 * Fitness.TrainingExposure(dailyLoad, returnLoad) * prone * (1.0 + Math.Max(0, 75 - p.Condition) / 25.0) * injRisk * Fitness.AgeInjuryRisk(p) * (1 + 0.24 * strain);   // yaş yükü: 30 üstü yıl başına +%8
                        var rng = new Random(unchecked(World.Settings.Seed * 31 + dayDone * 7919 + club.Id * 131 + p.Id * 17));
                        if (rng.NextDouble() < risk)
                        {
                            double sr = rng.NextDouble(); var tsp = c.TrainingInjurySharePct; double q0 = (tsp != null && tsp.Length > 0 ? tsp[0] : 41) / 100.0, q1 = q0 + (tsp != null && tsp.Length > 1 ? tsp[1] : 41) / 100.0, q2 = q1 + (tsp != null && tsp.Length > 2 ? tsp[2] : 15) / 100.0;   // ağırlık payları GameConfig.TrainingInjurySharePct (kalanı ağır)
                            var sev = sr < q0 ? InjurySeverity.Minor : sr < q1 ? InjurySeverity.Light : sr < q2 ? InjurySeverity.Medium : InjurySeverity.Serious;
                            var inj = Injuries.Make(sev, World.Settings.SeasonStart.AddDays(dayDone), rng, rehearsals > 0 ? Injuries.Cause.Unspecified : Injuries.Cause.Muscle);   // iyileşme hızı fizyo kadrosuna göre (Injuries.DayTick)
                            Injuries.Apply(p, inj, rng); hurt.Add((p, inj, dailyLoad));
                            return;
                        }
                    }
                    if (!matchDay && !rest && dailyLoad > 0 && club.Lineup != null && club.Lineup.IsStarter(pid))
                    {
                        int sessions = rehearsals + (morning == TrainingSession.Tactical ? 1 : 0)
                            + (afternoon == TrainingSession.Tactical ? 1 : 0);
                        if (sessions > 0)
                            club.Familiarity.Rehearse(pid, club.Tactic.Roles.At(club.Lineup.SlotOf(pid)), sessions);
                    }
                    int gain = matchDay ? Fitness.DailyRecovery(p, recover, dayDone, World.Settings.Seed)
                        : rest ? Fitness.DailyGain(p, recover, dayDone, World.Settings.Seed, TrainingSession.Rest, TrainingSession.Rest)
                        : Fitness.DailyGain(p, recover, dayDone, World.Settings.Seed, morning, afternoon, individual, returnLoad);
                    int extra = (int)Math.Round(2 * strain);
                    p.Condition = Math.Max(1, Math.Min(100, p.Condition + gain - extra));
                    p.Sharpness = TeamTraining.SharpnessAfterRestDay(p.Sharpness, dayDone, rest ? 0 : rehearsals);   // iki günde −1, idman maçı seans başına +2 (tavan 80) — kurallar TeamTraining'de (ekranların projeksiyonu aynı adımlar)
                }

                foreach (int pid in club.PlayerIds) Train(pid, md, am, pm, load, week, practice, indOn);
                if (club.YouthPlayerIds.Count > 0)
                {
                    bool holiday = Holiday.On(World, club.Id);
                    var (yam, ypm) = TeamTraining.YouthSessions(dowDone, holiday);
                    int youthLoad = TeamTraining.Load(yam) + TeamTraining.Load(ypm);
                    int youthWeek = youthLoad;
                    for (int i = 1; i <= Math.Min(dayDone, 6); i++)
                    {
                        var prev = TeamTraining.YouthSessions(date.AddDays(-i).DayOfWeek, holiday);
                        youthWeek += TeamTraining.Load(prev.am) + TeamTraining.Load(prev.pm);
                    }
                    foreach (int pid in club.YouthPlayerIds)
                    {
                        if (club.PlayerIds.Contains(pid)) continue;
                        Train(pid, false, yam, ypm, youthLoad, youthWeek, yam == TrainingSession.MatchPractice ? 1 : 0, indOn && !md);
                    }
                }
                foreach (var (p, inj, sessionLoad) in hurt)
                {
                    GameLog.Event(World.Settings.SeasonStart.AddDays(dayDone), $"antrenman sakatlığı ({club.Name}): {p.Name} — {inj.Name} ({Injuries.SeverityLabel(inj.Severity)}), yük {sessionLoad}, kondisyon {p.Condition}");
                    if (club.IsHuman && club.Seat >= 0) Post(club.Seat, InboxKind.Player, $"{p.Name} injured in training", $"**{p.Name}** picked up an injury in training: **{inj.Name}** ({Injuries.SeverityLabel(inj.Severity).ToLowerInvariant()}), {Injuries.OutFor(inj, World.Calendar.Today)}.\n\nTraining load that day was {load}/6{(load >= 4 ? " — heavy sessions and low condition raise the risk; Rest days carry none." : ".")}");
                }
            }
        }

        // ---------- Teklif verdiğim oyuncular ----------
        /// <summary>TEKLİF → KISA LİSTE (karar): kulübe transfer / kiralık teklifi ya da oyuncuyla sözleşme teklifi kabul edilince (komut başarılı) oyuncu sormadan kısa listeye girer
        /// (Club.ShortlistIds; zaten varsa değişmez). Teklif sonuçlanınca listede kalır; oyuncu katılınca kısa listeden düşer (imza).</summary>
        private void OfferShortlist(int seat, int playerId)
        {
            var hc = World.GetHumanClub(seat); var p = World.GetPlayer(playerId);
            if (hc == null || p == null || p.ClubId == hc.Id) return;
            hc.ShortlistIds.Add(p.Id);
        }

        /// <summary>Kulübün süren alış teklifleri (arayüz bu oyuncuların adını listelerde sarı yazar — PlayerCols.OfferPending): kulübe transfer teklifi yanıt bekliyor ya da karşı teklif masada
        /// (TransferBid.Open), kulüple anlaşıldı ama oyuncuyla görüşme henüz açılmadı (Accepted + TalksOn), kiralık teklifi açık, oyuncuyla sözleşme görüşmesi sürüyor (Talks) ya da sözleşme
        /// anlaşıldı ama onayım bekleniyor (Agreed, onaysız). Teklif sonuçlanınca (ret, çekilme, düşme, onaylanmış anlaşma, katılım) oyuncu listeden çıkar.</summary>
        public HashSet<int> OfferPlayerIds(Club club)
        {
            var set = new HashSet<int>(); if (club == null) return set;
            foreach (var b in World.Bids) if (b.BuyerClubId == club.Id && (b.Open || b.Status == BidStatus.Accepted && b.TalksOn.HasValue)) set.Add(b.PlayerId);
            foreach (var b in World.LoanBids) if (b.BuyerClubId == club.Id && b.Open) set.Add(b.PlayerId);
            foreach (var d in World.Deals) if (!d.Sale && d.BuyerClubId == club.Id && (d.Status == DealStatus.Talks || d.Status == DealStatus.Agreed && !d.Confirmed)) set.Add(d.PlayerId);
            return set;
        }

        // ---------- Haftalık antrenman zorunluluğu ----------
        public const string AskTrainingWeek = "training-week";

        /// <summary>Haftanın sonu (pazar) gün indeksi.</summary>
        private int WeekEndIndex(DateTime today) => World.Calendar.DayIndex + (6 - (((int)today.DayOfWeek + 6) % 7));

        /// <summary>Bugünden pazara kadar kulübün maçsız her gününde iki seans da seçilmiş mi.</summary>
        public bool TrainingWeekFilled(Club club)
        {
            if (club == null || Holiday.On(World, club.Id)) return true;   // tatilde takvim sorulmaz
            int end = WeekEndIndex(World.Calendar.Today);
            for (int d = World.Calendar.DayIndex; d <= end; d++)
            {
                if (IsMatchDay(club.Id, d)) continue;
                var v = club.Training.Get(d, World.Settings.SeasonStart.AddDays(d).DayOfWeek, template: false);
                if (v.am == Sim.TrainingSession.None || v.pm == Sim.TrainingSession.None) return false;
            }
            return true;
        }

        /// <summary>Pazartesi (ve oyunun ilk günü): haftası dolu olmayan her koltuğa MUST RESPOND mesajı; hafta dolunca kendiliğinden kapanır (ResolveTrainingWeek). Gün dolmadan ilerlemez (Continue).</summary>
        public void AskTrainingWeeks()
        {
            if (World.Draft == null || !World.Draft.Resolved || AutoPlay) return;
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s] || SeatAway(s)) continue;   // vekilde / tatilde sorulmaz (boş günler şablonla); menajer dönünce sorulur
                var hc = World.GetHumanClub(s); if (hc == null || TrainingWeekFilled(hc)) continue;
                if (Inbox[s].Any(m => m.ActionKey == AskTrainingWeek && m.Answer == null)) continue;
                var today = World.Calendar.Today; var sunday = World.Settings.SeasonStart.AddDays(WeekEndIndex(today));
                Ask(s, InboxKind.Training, "Weekly training schedule needed",
                    $"The coaching staff are waiting for this week's plan (**{today:d MMM} – {sunday:d MMM}**). Please fill in the training schedule on the Training page — a morning and an afternoon session for every day without a match.\n\nThe day will not advance until the week is complete.", AskTrainingWeek);
            }
        }

        /// <summary>Antrenman takvimi mesajının anahtarı (InboxMessage.MatchKey): "training:" + haftanın pazartesisinin gün indeksi — arayüz mesajın altına o haftanın ve sonraki haftanın takvimini çizer
        /// (salt okunur; günün takvimi, mesajın anı değil) ve GO TO TRAINING düğmesini koyar.</summary>
        public const string TrainingCardPrefix = "training:";
        /// <summary>Bireysel antrenmanın sonuç mesajı (InboxMessage.MatchKey "individual:&lt;nitelik no&gt;"; yeni mevkide −1): arayüz yazının altına oyuncunun bütün niteliklerini eğilim oklarıyla çizer, çalışılan niteliği çerçeveler.</summary>
        public const string IndividualCardPrefix = "individual:";

        /// <summary>Scout raporu mesajının anahtarı (InboxMessage.MatchKey): "scoutrep:" + raporlanan oyuncuların id'leri (virgüllü) — arayüz mesajın altına oyuncu listesini çizer
        /// (günün bilgisiyle) ve GO TO SCOUTING düğmesini koyar.</summary>
        public const string ScoutReportPrefix = "scoutrep:";
        public static bool ParseScoutReport(string key, out List<int> playerIds)
        {
            playerIds = new List<int>(); if (key == null || !key.StartsWith(ScoutReportPrefix)) return false;
            foreach (var part in key.Substring(ScoutReportPrefix.Length).Split(',')) if (int.TryParse(part, out int id)) playerIds.Add(id);
            return true;
        }

        /// <summary>SCOUT RAPORU (Sim.ScoutReport; karar): rapor günü (iki haftada bir pazartesi — ScoutReport.Due) her insan kulübünün scout kadrosu scout listesinden bağımsız yeni oyuncular bildirir.
        /// Raporlanan oyuncuların bilgi düzeyi kulübe yazılır (tam → Club.KnownPlayerIds, good → Club.ScoutReports — oyuncu Scouting › Player Database'in "Scouted players only" listesine girer), oyuncuyu getiren scout
        /// görüş olarak kaydedilir (Club.ScoutViews) ve koltuğa oyuncu listeli Scout mesajı düşer. Kuruluş draft'ı
        /// bitmeden rapor yok; koltuk vekildeyken ve otomatik oynatmada da gelir (bilgi kulübündür). Kura dünya seed'i + kulüp + günden.</summary>
        public void PostScoutReports()
        {
            if (World.Draft == null || !World.Draft.Resolved) return;
            var today = World.Calendar.Today.Date; if (!ScoutReport.Due(today)) return;
            int day = World.Calendar.DayIndex, every = Math.Max(1, GameConfig.Current.ScoutReportDays);
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                var club = World.GetHumanClub(s); if (club == null) continue;
                var items = ScoutReport.Build(World, club, MoraleModel.Salt(World.Settings.Seed, club.Id, day, 41), day / every);
                if (items.Count == 0) continue;
                foreach (var it in items)
                {   // tam rapor: scout tahminiyle tek değer (KnownPlayerIds — tam görevin sonucuyla aynı); good: aralık daralır (ScoutReports)
                    if (it.Level >= 3) club.KnownPlayerIds.Add(it.PlayerId);
                    else club.ScoutReports[it.PlayerId] = Math.Max(club.ScoutReports.TryGetValue(it.PlayerId, out int old) ? old : 0, it.Level);
                    StaffEffects.RecordView(club, it.PlayerId, World.GetStaff(it.ScoutId));   // oyuncuyu getiren scoutun görüşü (Knowledge.Viewed)
                    ScoutAge.Stamp(World, club, it.PlayerId);   // raporun tarihi: bugün (eskime — Sim.ScoutAge)
                }
                int full = items.Count(x => x.Level >= 3), good = items.Count - full, scouts = items.Select(x => x.ScoutId).Distinct().Count();
                Post(s, InboxKind.Scout, $"Scouting report — {items.Count} player{(items.Count == 1 ? "" : "s")}",
                    (scouts == 1 ? $"Your scout reports on **{items.Count} player{(items.Count == 1 ? "" : "s")}**" : $"Your **{scouts} scouts** report on **{items.Count} players**") + (full > 0 && good > 0 ? $": **{full} fully scouted**, **{good} GOOD**." : full > 0 ? $": all **fully scouted**." : $": all **GOOD**."),
                    ScoutReportPrefix + string.Join(",", items.Select(x => x.PlayerId)));
                GameLog.Event(World.Calendar.Today, $"scout raporu ({club.Name}): {scouts} scout → {items.Count} oyuncu ({full} tam, {good} good) · dilimler {string.Join(" / ", items.Select(x => World.GetPlayer(x.PlayerId)).GroupBy(p => ScoutReport.BandOf(p)).OrderByDescending(g => g.Key).Select(g => g.Count()))} · " +
                    string.Join(", ", items.Select(x => { var p = World.GetPlayer(x.PlayerId); return $"{p.Name} {p.BaseStars:0.0}★ {(x.Level >= 3 ? "tam" : "good")}"; })));
            }
        }

        /// <summary>Pazartesi: her insan koltuğuna bu haftanın ve gelecek haftanın antrenman takvimi (tür Training; FM'in haftalık antrenman mesajı) — yanıt beklemez, değişiklik Training sayfasında.
        /// Haftası dolu olmasa da gelir (boş hücreler takvimde görünür; doldurma zorunluluğu ayrı mesajdır — AskTrainingWeeks). Draft bitmeden ve vekildeki koltuğa gelmez.
        /// OTOMATİK OYNATMADA DA GELİR (karar): INSTANT RESULT maç gününü otomatik oynatmayla geçer — lig maçı pazar olduğundan pazartesiye hep o kipte girilir; mesaj kilit değil bilgidir.</summary>
        public void PostTrainingWeeks()
        {
            if (World.Draft == null || !World.Draft.Resolved) return;
            var today = World.Calendar.Today.Date; if (today.DayOfWeek != DayOfWeek.Monday) return;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s] || SeatAway(s) || World.GetHumanClub(s) == null || Holiday.On(World, World.GetHumanClub(s).Id)) continue;   // tatilde haftalık takvim mesajı gelmez
                Post(s, InboxKind.Training, $"Training schedule: {today.ToString("d MMM", inv)} – {today.AddDays(13).ToString("d MMM", inv)}",
                    "Here is the training plan for this week and next. Please review it and make any changes you think are necessary.", TrainingCardPrefix + World.Calendar.DayIndex);
            }
        }

        /// <summary>Hafta dolduysa bekleyen antrenman mesajı yanıtlanmış sayılır.</summary>
        private void ResolveTrainingWeek(int seat)
        {
            var hc = World.GetHumanClub(seat); if (hc == null || !TrainingWeekFilled(hc)) return;
            foreach (var m in Inbox[seat].Where(m => m.ActionKey == AskTrainingWeek && m.Answer == null)) { m.Answer = true; m.Read = true; }
        }

        // ---------- Kadro kaydı (Sim.Registration) ----------
        public const string AskRegistration = "registration:";   // + liste (0 lig / 1 kupa / 2 Avrupa)
        public static string RegistrationKey(RegList l) => AskRegistration + (int)l;
        /// <summary>Transfer penceresi kapanınca sorulan kayıt sorusunun anahtarı ("registration:&lt;liste&gt;:close"): liste geçerli olsa da sorulur ve yalnız menajer listeyi gönderince (SUBMIT) kapanır.</summary>
        public static string RegistrationCloseKey(RegList l) => AskRegistration + (int)l + ":close";

        /// <summary>Koltukta bu liste için bekleyen kayıt sorusu var mı (varken liste pencere kapalı olsa da düzenlenir).</summary>
        public bool RegistrationPending(int seat, RegList l) => seat >= 0 && seat < World.HumanSeats && Inbox[seat].Any(m => (m.ActionKey == RegistrationKey(l) || m.ActionKey == RegistrationCloseKey(l)) && m.Answer == null);
        /// <summary>Koltukta bu liste için pencere kapanışının kayıt sorusu bekliyor mu (liste olduğu gibi de gönderilebilir — SUBMIT değişiklik olmadan açık).</summary>
        public bool RegistrationClosePending(int seat, RegList l) => seat >= 0 && seat < World.HumanSeats && Inbox[seat].Any(m => m.ActionKey == RegistrationCloseKey(l) && m.Answer == null);

        /// <summary>Liste düzenlenebilir mi (Registration.CanEdit + bekleyen soru).</summary>
        public bool RegistrationEditable(int seat, RegList l) { var hc = World.GetHumanClub(seat); return hc != null && Registration.CanEdit(World, hc, l, RegistrationPending(seat, l)); }

        /// <summary>Her gün: listesi olan (yarışmada) ve son günü gelmiş ya da geçmiş, yarışması bitmemiş her kulüpte liste geçersizse (20–25 değil) MUST RESPOND mesajı — gün ilerlemez; liste geçerli olunca
        /// kendiliğinden kapanır (ResolveRegistration). Otomatik oynatmada ve boş koltukta liste kendiliğinden doldurulur. Pencere kapanınca satışla 20'nin altına düşen liste de aynı yoldan sorulur.
        /// PENCERE KAPANIŞI (karar): transfer penceresinin kapandığı gün (son günün akşamından sonra — bütün geliş ve gidişler bitti) son günü geçmiş, yarışması süren her liste için menajere MUST RESPOND
        /// soru gelir, LİSTE GEÇERLİ OLSA DA (RegistrationCloseKey): yeni gelenler yazılır, gidenlerin yeri doldurulur. Soru yalnız liste gönderilince (SUBMIT / otomatik doldurma) kapanır; beklerken liste
        /// düzenlenir, gönderildikten sonra sıradaki pencereye kadar kilitlenir. Vekilde, boş koltukta ve otomatik oynatmada sorulmaz (liste geçersizse kendiliğinden dolar).</summary>
        public void AskRegistrations()
        {
            if (World.Draft == null || !World.Draft.Resolved) return;
            bool closedToday = World.Calendar.Events.Any(e => e.Type == CalendarEventType.TransferWindowClose && e.Date.Date == World.Calendar.Today.Date);   // pencere bu sabah kapandı
            for (int s = 0; s < World.HumanSeats; s++)
            {
                var hc = World.GetHumanClub(s); if (hc == null) continue;
                foreach (var l in Registration.All)
                {
                    var d = Registration.Deadline(World, hc, l); if (d == null || World.Calendar.Today.Date < d.Value.Date) continue;
                    if (closedToday && World.Calendar.Today.Date > d.Value.Date && !Registration.Finished(World, hc, l) && !AutoPlay && SeatOccupied[s] && !SeatAway(s))
                    {   // pencere kapanışı: liste geçerli olsa da sorulur — menajer son listesini gönderir
                        if (RegistrationPending(s, l)) continue;
                        string cname = Registration.Name(World, hc, l); int cn = Registration.Count(hc, l);
                        int off = World.PlayersOf(hc).Count(p => !Registration.Exempt(p) && !hc.Registered[(int)l].Contains(p.Id));   // listede olmayan, muaf da olmayan A takımı oyuncusu: oynayamaz
                        Ask(s, InboxKind.Board, $"Squad registration — {cname}",
                            $"The transfer window has closed. Submit your {cname} squad list **today**: between **{Registration.Min} and {Registration.Max} first-team players** (players aged {GameConfig.Current.U21MaxAge} or under play without a place on the list). " +
                            $"You have {cn} registered{(off > 0 ? $"; **{off} first-team player{(off == 1 ? " is" : "s are")} not on the list** and cannot play" : "")}. Pick the players on the **Squad › Registration** page and **SUBMIT** the list.\n\nThe day will not move on until the list is in; after that it stays locked until the next transfer window opens.",
                            RegistrationCloseKey(l));
                        GameLog.Event(World.Calendar.Today, $"kadro kaydı sorusu — pencere kapandı ({hc.Name}, {cname}): listede {cn}, kayıtsız {off}");
                        continue;
                    }
                    if (Registration.Valid(hc, l) || Registration.Finished(World, hc, l)) continue;
                    if (World.Calendar.Today.Date != d.Value.Date && World.Calendar.TransferWindow(World.Calendar.Today).open) continue;   // pencere açıkken liste zaten düzenlenir; eksik liste pencere kapanınca sorulur (son gün hariç)
                    if (AutoPlay || !SeatOccupied[s] || SeatAway(s)) { Registration.AutoFill(World, hc, l); GameLog.Event(World.Calendar.Today, $"kadro kaydı kendiliğinden ({hc.Name}, {Registration.Name(World, hc, l)}): {Registration.Count(hc, l)} oyuncu"); if (SeatOccupied[s]) ResolveRegistration(s); continue; }
                    if (RegistrationPending(s, l)) continue;
                    string name = Registration.Name(World, hc, l); int n = Registration.Count(hc, l);
                    Ask(s, InboxKind.Board, $"Squad registration needed — {name}",
                        $"The {name} squad list must be in **today**: between **{Registration.Min} and {Registration.Max} first-team players** (players aged {GameConfig.Current.U21MaxAge} or under play without a place on the list). " +
                        $"You have {n} registered. Pick the players on the **Squad › Registration** page and **SUBMIT** the list.\n\nThe day will not move on until the list is in; after today the list can only be changed while the transfer window is open.",
                        RegistrationKey(l));
                    GameLog.Event(World.Calendar.Today, $"kadro kaydı sorusu ({hc.Name}, {name}): listede {n}");
                }
            }
        }

        /// <summary>Liste geçerli olunca bekleyen kayıt sorusu yanıtlanmış sayılır.</summary>
        private void ResolveRegistration(int seat)
        {
            var hc = World.GetHumanClub(seat); if (hc == null) return;
            foreach (var l in Registration.All)
                if (Registration.Valid(hc, l)) foreach (var m in Inbox[seat].Where(m => m.ActionKey == RegistrationKey(l) && m.Answer == null)) { m.Answer = true; m.Read = true; }
        }

        /// <summary>Liste gönderilince (SUBMIT / otomatik doldurma) pencere kapanışının kayıt sorusu yanıtlanmış sayılır — liste geçerliyse.</summary>
        private void ResolveRegistrationClose(int seat, RegList l)
        {
            var hc = World.GetHumanClub(seat); if (hc == null || !Registration.Valid(hc, l)) return;
            string key = RegistrationCloseKey(l);
            foreach (var m in Inbox[seat].Where(m => m.ActionKey == key && m.Answer == null)) { m.Answer = true; m.Read = true; }
        }

        /// <summary>Kadro kaydı komutu: listeye yaz / listeden çıkar / kendiliğinden doldur — yalnız düzenlenebilirken; Max aşılamaz; yalnız A takımı oyuncusu.</summary>
        private CommandResult RegistrationMove(int seat, RegistrationCommand c)
        {
            var hc = World.GetHumanClub(seat); if (hc == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
            if (c.List < 0 || c.List >= Registration.Lists) return CommandResult.Fail("unknown list");
            if (c.List == (int)RegList.Cup) return CommandResult.Fail("The FA Cup is played with the league squad list.");   // kupa için ayrı liste yok (karar)
            var l = (RegList)c.List; string name = Registration.Name(World, hc, l);
            if (!Registration.Applies(World, hc, l)) return CommandResult.Fail($"You are not in the {name} this season.");
            if (!RegistrationEditable(seat, l))
            {
                return CommandResult.Fail($"The {name} list is locked — it can be changed when the transfer window opens ({NextWindowOpening().ToString("d MMMM", GameConfig.Culture)}).");
            }
            var set = hc.Registered[c.List];
            if (c.Ids != null)
            {   // SUBMIT: bütün liste tek seferde (arayüzün taslağı) — yalnız A takımı oyuncusu, Min–Max arası; liste değişir, bekleyen soru kapanır, gelen kutusuna onay düşer
                var ids = c.Ids.Distinct().ToList();
                if (ids.Any(id => !hc.PlayerIds.Contains(id))) return CommandResult.Fail("Only first-team players can be registered.");
                if (ids.Count > Registration.Max) return CommandResult.Fail($"At most {Registration.Max} players on the {name} list — you picked {ids.Count}.");
                if (ids.Count < Registration.Min) return CommandResult.Fail($"At least {Registration.Min} first-team players on the {name} list — you picked {ids.Count}.");
                set.Clear(); foreach (var id in ids) set.Add(id);
                ResolveRegistration(seat); ResolveRegistrationClose(seat, l);
                RegTalksOnSubmit(seat, hc, l);   // lig listesinde yer verilmeyen kaliteli oyuncular 1–2 gün sonra menajere gelir
                var names = ids.Select(id => World.GetPlayer(id)).Where(p => p != null).OrderBy(p => Registration.Exempt(p) ? 1 : 0).ThenByDescending(p => p.Ovr).ThenBy(p => p.Name).ToList();
                int exempt = World.PlayersOf(hc).Count(p => Registration.Exempt(p) && !set.Contains(p.Id));
                Post(seat, InboxKind.Board, $"{name} squad list submitted",
                    $"**{ids.Count} players** registered for the {name}:\n" + string.Join("\n", names.Select(p => $"**{p.Name}** · {PositionFormat.Fm(p.Position, p.AltPositions)} · {p.Age}")) +
                    (exempt > 0 ? $"\n\n{exempt} player{(exempt == 1 ? "" : "s")} aged {GameConfig.Current.U21MaxAge} or under play without a place on the list." : "") +
                    (RegistrationEditable(seat, l) ? "" : "\n\nThe list can next be changed when the transfer window opens."));
                GameLog.Event(World.Calendar.Today, $"kadro kaydı ({hc.Name}, {name}): liste gönderildi, {ids.Count} oyuncu");
                return CommandResult.Success($"{name} list submitted — {ids.Count} of {Registration.Max} registered.");
            }
            if (c.AutoFill)
            {
                Registration.AutoFill(World, hc, l); ResolveRegistration(seat); ResolveRegistrationClose(seat, l);
                GameLog.Event(World.Calendar.Today, $"kadro kaydı ({hc.Name}, {name}): otomatik dolduruldu, {Registration.Count(hc, l)} oyuncu");
                return CommandResult.Success($"{name} list filled: {Registration.Count(hc, l)} players registered.");
            }
            var p = World.GetPlayer(c.PlayerId);
            if (p == null || !hc.PlayerIds.Contains(p.Id)) return CommandResult.Fail("Only first-team players can be registered.");
            if (c.Register)
            {
                if (set.Contains(p.Id)) return CommandResult.Success($"{Surname(p.Name)} is already on the {name} list.");
                if (Registration.Count(hc, l) >= Registration.Max) return CommandResult.Fail($"The {name} list is full ({Registration.Max}) — remove a player first.");
                set.Add(p.Id);
            }
            else
            {
                if (!set.Remove(p.Id)) return CommandResult.Success($"{Surname(p.Name)} is not on the {name} list.");
            }
            ResolveRegistration(seat);
            int n = Registration.Count(hc, l);
            GameLog.Event(World.Calendar.Today, $"kadro kaydı ({hc.Name}, {name}): {p.Name} {(c.Register ? "listeye" : "listeden")} → {n}");
            return CommandResult.Success($"{Surname(p.Name)} {(c.Register ? "registered for" : "removed from")} the {name} list ({n} of {Registration.Max}).");
        }

        /// <summary>Sezon başı sakatlıkları (Sim.Injuries.SeedHumanClubs): draft kapanınca bütün insan kulüplerine tek planla 4–5 sakat — aynı ağırlık listesi, yuva başına ortak hedef yıldız,
        /// her kulüpte hedefe en yakın yıldızlı oyuncu (kulüpler arasında dengeli); bir kez (World.InjuriesSeeded). Eski kayıt açılınca da çağrılır.</summary>
        public void SeedStartInjuries()
        {
            if (World.InjuriesSeeded || World.Draft == null || !World.Draft.Resolved) return;
            World.InjuriesSeeded = true;
            var clubs = new List<Club>();
            for (int s = 0; s < World.HumanSeats; s++) { var c = World.GetHumanClub(s); if (c != null) clubs.Add(c); }
            var all = Sim.Injuries.SeedHumanClubs(World, clubs, World.Calendar.Today, World.Settings.Seed);
            for (int s = 0; s < World.HumanSeats; s++)
            {
                var club = World.GetHumanClub(s); if (club == null || !all.TryGetValue(club.Id, out var hurt)) continue;
                if (hurt.Count == 0) continue;
                GameLog.Event(World.Calendar.Today, $"sezon başı sakatlıkları {club.Name}: " + string.Join(", ", hurt.Select(p => $"{p.Name} {Rating.StarRating.Text(p.CurrentStars)} {Sim.Injuries.SeverityLabel(p.Injury.Severity)} {p.Injury.Name} {p.Injury.TotalDays}g")));
                if (!SeatOccupied[s]) continue;
                Post(s, InboxKind.Player, $"Pre-season medical: {hurt.Count} players injured",
                    "The medical staff report the following after the pre-season checks:\n\n" +
                    string.Join("\n", hurt.Select(p => $"**{p.Name}** — {p.Injury.Name}, {Sim.Injuries.OutFor(p.Injury, World.Calendar.Today)}.")) +
                    "\n\nRecovery estimates firm up as treatment progresses. Injured players have been taken out of your line-ups.");
            }
        }

        /// <summary>Sezon öncesi sorusu: yardımcı antrenör hazırlık maçlarını ayarlasın mı? Draft kapanınca sorulur; eski bir kayıt açılınca da (draft bitmiş, sezon başlamamış, soru hiç sorulmamışsa) sorulur.
        /// İlk lig maçına en az bir hafta kalmışsa; yanıt gelmeden gün ilerlemez.</summary>
        public void EnsurePreSeasonQuestion()
        {
            if (World.Draft == null || !World.Draft.Resolved) return;
            if ((World.Settings.FirstMatchDay.Date - World.Calendar.Today.Date).Days < Sim.Friendlies.AssistantMinDaysBeforeSeason) return;
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s] || Inbox[s].Any(m => m.ActionKey == AskAssistantFriendlies)) continue;
                Ask(s, InboxKind.Board, "Pre-season: shall the assistant manager arrange friendlies?",
                    $"The players are back from their holidays and the first league match is on **{World.Settings.FirstMatchDay:d MMMM}**. The assistant manager can arrange up to **{Sim.Friendlies.AssistantMax} friendlies** before then — roughly one a week, opponents getting stronger as the season nears, home and away in turn.\n\n" +
                    "Answer **YES** to let him do it, or **NO** to arrange your own from the Schedule page (ARRANGE FRIENDLY). The day will not advance until you answer.", AskAssistantFriendlies);
            }
        }

        // ---- Scout görevi (oyuncu sayfası): ücret kasadan, rapor bitiş gününde ----
        private CommandResult ScoutPlayer(int seat, ScoutPlayerCommand cmd)
        {
            var club = World.GetHumanClub(seat); var c = GameConfig.Current;
            if (club == null) return CommandResult.Fail("no club");
            if (World.Draft.Active) return CommandResult.Fail("Scouting assignments open once the draft is over");
            var p = World.GetPlayer(cmd.PlayerId); if (p == null) return CommandResult.Fail("player not found");
            if (p.Retired) return CommandResult.Fail($"{Surname(p.Name)} has retired.");
            if (Knowledge.IsKnown(World, club, p)) return CommandResult.Fail($"{Surname(p.Name)} is already fully known");
            if (club.ScoutAssignments.Any(a => a.PlayerId == p.Id)) return CommandResult.Fail($"A scout is already watching {Surname(p.Name)}");
            int cap = StaffEffects.ScoutCapacity(World, club);
            if (cap <= 0) return CommandResult.Fail("You have no scouts");
            int level = Knowledge.LevelIndex(World, club, p);                       // 0 poor / none · 1 fair · 2 good
            bool full = cmd.Mode == ScoutMode.Full;
            if (!full && level >= 2) return CommandResult.Fail($"{Surname(p.Name)} is already known as good — only a full assignment can reveal more");
            // GÖREVİ YAPAN SCOUT (karar; tasarım §5.4 "Scout işleri"): istenen scout ya da otomatik — genel taramadaki en iyi scout. Başka işi olan scout yalnız Replace ile alınır: eski işi biter
            // (GameSession.Scouting EndScoutJob). Genel taramada scout yoksa görev verilmez. Oyuncunun değerleri onun inandığı sayılara göre görünecek (Knowledge.Viewed)
            var freeScouts = StaffEffects.FreeScouts(World, club); Staff scout = null; string ended = "";
            if (cmd.ScoutId != 0)
            {
                scout = StaffEffects.Scouts(World, club).FirstOrDefault(x => x.Id == cmd.ScoutId);
                if (scout == null) return CommandResult.Fail("That scout is not on your staff");
                if (!freeScouts.Contains(scout))
                {
                    if (!cmd.Replace) return CommandResult.Fail($"{scout.Name} {ScoutJobText(club, scout)}");
                    ended = EndScoutJob(seat, club, scout, "you gave him a new job");
                }
            }
            else
            {
                scout = freeScouts.FirstOrDefault();
                if (scout == null && cap != int.MaxValue) return CommandResult.Fail("All your scouts are busy — free one on Scouting › Assignments");
            }
            var (fee, days, steps) = ScoutTerms(cmd.Mode, level);
            club.Balance -= fee; club.ScoutingSpent += fee; Finance.Log(club, World.Calendar.Today, FinanceKind.Scouting, -fee, null, p.Name);   // işletme gideri: genel bakiyeden (eksiye düşebilir)
            // Tam raporun gerçek süresi ± jitter (karar: "yaklaşık süre versin, ±1 hafta") — oyuncu + gün + seed ile deterministik; ekranda yalnızca yaklaşık süre görünür
            if (full && c.ScoutFullDaysJitter > 0)
            {
                var jr = new Random(unchecked(World.Settings.Seed * 13 + p.Id * 101 + World.Calendar.DayIndex * 7 + 3));
                days = Math.Max(1, days + jr.Next(-c.ScoutFullDaysJitter, c.ScoutFullDaysJitter + 1));
            }
            var due = World.Calendar.Today.AddDays(days);
            club.ScoutAssignments.Add(new ScoutAssignment { PlayerId = p.Id, ScoutId = scout?.Id ?? 0, Start = World.Calendar.Today, Due = due, Full = full, Steps = steps, Fee = fee });
            GameLog.Event(World.Calendar.Today, $"scout görevi ({club.Name} → {p.Name}): {cmd.Mode} ({(full ? "tam rapor" : steps + " basamak")}), scout {(scout == null ? "—" : $"{scout.Name} ({scout.Stars:0.#}★{(cmd.ScoutId != 0 ? ", elle" : ", otomatik")})")}, ücret {Money.Format(fee)}, rapor {due:dd.MM.yyyy} ({days} gün)");
            string who = scout == null ? "A scout" : scout.Name;
            return CommandResult.Success(full
                ? $"{who} is on {Surname(p.Name)} — full report in {ApproxDuration(ScoutTerms(cmd.Mode, level).days)}, give or take a week ({Money.Format(fee)} paid){ended}."
                : $"{who} is on {Surname(p.Name)} — report due {due:d MMM} ({Money.Format(fee)} paid){ended}.");
        }

        /// <summary>Görev şartları: (ücret, nominal gün, basamak). Week 1 basamak (en çok good); Full: kalan basamak = 3 − düzey → ücret Base + PerStep × kalan,
        /// süre düzeye göre none ScoutFullDaysVague / fair ScoutFullDaysFair / good ScoutFullDaysGood (gerçek süre ± ScoutFullDaysJitter, görevde çekilir).</summary>
        public static (long fee, int days, int steps) ScoutTerms(ScoutMode mode, int level)
        {
            var c = GameConfig.Current;
            if (mode == ScoutMode.Week) return (c.ScoutWeekFee, c.ScoutWeekDays, 1);
            int rem = Math.Max(1, 3 - level);
            int days = level <= 0 ? c.ScoutFullDaysVague : level == 1 ? c.ScoutFullDaysFair : c.ScoutFullDaysGood;
            return (c.ScoutFullFeeBase + c.ScoutFullFeePerStep * rem, days, rem);
        }

        /// <summary>Yaklaşık süre metni (ekranda kesin gün yazmaz): 60 → "about 2 months", 30 → "about a month", 14 → "about 2 weeks", 7 → "about a week".</summary>
        public static string ApproxDuration(int days)
        {
            if (days >= 45) { int m = (int)Math.Round(days / 30.0); return $"about {m} months"; }
            if (days >= 21) return "about a month";
            int w = Math.Max(1, (int)Math.Round(days / 7.0));
            return w == 1 ? "about a week" : $"about {w} weeks";
        }

        /// <summary>Gün ilerledi: scout raporları eskir (Sim.ScoutAge.Process; karar — tasarım §5.4 "Raporun eskimesi"): ömrü dolan raporun oyuncusunda bilgi bir kademe iner, yeni ömür çekilir.
        /// Bütün insan kulüplerinde (koltuk boş, vekilde ya da tatilde olsa da); mesaj yazılmaz — durum Scouting › Scout Reports sekmesinde tarihin yanında görünür.</summary>
        private void AgeScoutReports()
        {
            var today = World.Calendar.Today.Date;
            for (int s = 0; s < World.HumanSeats; s++) { var club = World.GetHumanClub(s); if (club != null) ScoutAge.Process(World, club, today); }
        }

        /// <summary>Gün ilerledi: vadesi gelen scout görevleri rapora dönüşür (1 hafta → kesirli kademe ScoutWeekGain kadar ilerler, en çok good; tam görev → full), gelen kutusuna rapor:
        /// mesaj oyuncuya bağlıdır (InboxMessage.PlayerId) — arayüz oyuncunun şeridini ve niteliklerini mesajın içinde çizer. Scouting sayfası raporluları da listeler.</summary>
        private void CompleteScoutAssignments()
        {
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                var club = World.GetHumanClub(s); if (club == null) continue;
                foreach (var a in club.ScoutAssignments.Where(a => a.Due <= World.Calendar.Today).ToList())
                {
                    club.ScoutAssignments.Remove(a);
                    var p = World.GetPlayer(a.PlayerId); if (p == null) continue;
                    int before = Knowledge.LevelIndex(World, club, p); double gain = 0;
                    // Not: ScoutedPlayerIds'e EKLENMEZ — o liste kamu derecesini açar (bir haftalık görev yıldızı tam açardı); tam rapor KnownPlayerIds'te, bir haftalık görevin vardığı yer ScoutFactors'ta
                    if (a.Full) club.KnownPlayerIds.Add(p.Id);
                    else
                    {
                        // BİR HAFTALIK GÖREV (karar; tasarım §5.4): oyuncu kesirli kademe olarak ScoutWeekGain kadar ilerler (kulüp + oyuncu + gün kurası) — kademe içindeki yerine göre rozet atlar ya da aynı kalır;
                        // en çok good'un içine varır (tam bilgi yalnız tam görevle)
                        var wg = GameConfig.Current.ScoutWeekGain; double lo = wg != null && wg.Length > 0 ? wg[0] : 1, hi = wg != null && wg.Length > 1 ? wg[1] : lo;
                        double u = new Random(unchecked(World.Settings.Seed * 17 + club.Id * 131 + p.Id * 7 + World.Calendar.DayIndex * 3 + 5)).NextDouble();
                        gain = (lo + (hi - lo) * u) * Math.Max(1, a.Steps);
                        double f = Knowledge.FactorOf(Math.Min(2.999, Knowledge.LevelOf(Knowledge.Factor(World, club, p)) + gain));
                        club.ScoutFactors[p.Id] = club.ScoutFactors.TryGetValue(p.Id, out double oldF) ? Math.Min(oldF, f) : f;
                    }
                    // Raporu veren scout (karar): oyuncunun değerleri artık ONUN inandığı sayılara göre görünür — başka scoutun eski görüşünün yerini alır (Club.ScoutViews)
                    var scout = a.ScoutId != 0 ? World.GetStaff(a.ScoutId) : null;
                    StaffEffects.RecordView(club, p.Id, scout);
                    ScoutAge.Stamp(World, club, p.Id);   // raporun tarihi: bugün (eskime — Sim.ScoutAge)
                    int after = Knowledge.LevelIndex(World, club, p);
                    string lbl = Knowledge.InfoLabel(World, club, p);
                    Post(s, InboxKind.Scout, $"Scout report: {p.Name}",
                        $"**{p.Name}** ({PositionFormat.Fm(p.Position, System.Array.Empty<Position>())}, {p.Age}, {(p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).Name : "free agent")}) is known as **{(lbl == "scouted" ? "FULL" : lbl.ToUpperInvariant())}**" +   // tam rapor: rozetteki ad (FULL)
                        (scout != null ? $" — report by **{scout.Name}**" : "") +
                        (a.Full ? $"{(scout != null ? "; " : " — ")}the values are {(scout != null ? "his" : "your scouts'")} estimate (signing the player reveals the real values)." : ".") +
                        (p.Retiring ? " He is **retiring at the end of the season**." : ""), null, p.Id);   // emeklilik: rapor bırakacağını açıklamış oyuncuyu yazıyla söyler
                    GameLog.Event(World.Calendar.Today, $"scout raporu ({club.Name} ← {p.Name}): {before} → {after} ({lbl}{(a.Full ? "" : $"; +{gain:0.00} kademe")}){(scout != null ? $" · scout {scout.Name} ({scout.Stars:0.#}★, JA {scout[StaffAttr.JudgingAbility]} / JP {scout[StaffAttr.JudgingPotential]})" : "")}");
                }
            }
        }

        private void AdvanceDay()
        {
            for (int s = 0; s < World.HumanSeats; s++) { _ready[s] = false; _matchReady[s] = false; _matchProgress[s] = (null, -1); _watching[s] = null; }
            _kickoffDone = false; _kickoffStamp = 0;   // gün bitiyor: damga kalkar; dondurulmuş girdiler gün sonu tekrarı için durur (FinishAdvanceDay siler)
            StaffEffects.InvalidateAll(World);   // saklanan koç ölçüleri günden öteye yaşamaz
            int dayDone = World.Calendar.DayIndex; var dowDone = World.Calendar.Today.DayOfWeek;   // biten günün antrenmanı işlenir (bugünün hücreleri Continue'ya kadar değiştirilebilir)
            var job = PrepareDayEnd(dayDone, dowDone);                                           // biten günün maçları (gün sonu simülasyonu; canlı ekran aynı motoru aynı seed ve komutlarla koşar)
            if (job != null && RemoteDayEnd)
            {
                // İSTEMCİ: maçları host oynatır. Paket çoktan geldiyse (host eşzamanlı oynattı) hemen işlenir; gelmediyse iş bekler — PumpDayEnd paketi görünce günü ilerletir
                job.Remote = true;
                if (TakeRemoteReports(job)) { PrepareInputsOnly(job); ApplyDayEnd(job); FinishAdvanceDay(dayDone, dowDone); return; }
                if (!job.Bad) { job.Task = System.Threading.Tasks.Task.Run(() => PrepareInputsOnly(job)); _dayEnd = job; return; }
                job.Remote = false;   // paket uymadı: maçlar burada oynatılır (aşağıdaki olağan yol)
            }
            if (job != null && DeferDayEnd) { job.Task = System.Threading.Tasks.Task.Run(() => SimulateDayEnd(job)); _dayEnd = job; return; }   // arka planda: gün PumpDayEnd ile ilerler
            if (job != null) { SimulateDayEnd(job); if (!RemoteDayEnd) DayEndSimulated?.Invoke(job.DayDone, () => EncodeDayEnd(job)); ApplyDayEnd(job); }
            FinishAdvanceDay(dayDone, dowDone);
        }

        /// <summary>Gün sonu maçlarından sonraki gün ilerletme: kondisyon, takvim, gözlemci, transfer, faiz, seyirci, gelirler, ay başı finans raporu, Avrupa, aşinalık, bireysel antrenman, sakatlık, takvim olayları.</summary>
        private void FinishAdvanceDay(int dayDone, DayOfWeek dowDone)
        {
            _frozenInputs.Clear();   // biten günün dondurulmuş maç girdileri (maçlar işlendi)
            DailyCondition(dayDone, dowDone);
            // Aynı günün yükü ve gelişimi aynı kulübe yazılır. Gece yarısı
            // transferleri ve aylık gelişim biten günü geriye dönük etkilemez.
            AdvanceIndividualTraining(dayDone);
            foreach (var p in World.Players) Fitness.LogSharpness(p, dayDone);   // maç formu günlüğü: biten günün değeri (maçlar ve antrenmandan sonra; SHP'nin yönü — Fitness.StateOf)
            TransferDeadlineEvening();   // pencerenin son günü akşamı (maçlardan sonra, pencere hâlâ açık): bekleyen yanıtlar gelir, yapay zekâ alıcıların açık işleri kapanır
            World.Calendar.AdvanceDay();
            GameLog.Event(World.Calendar.Today, $"gün ilerledi → gün {World.Calendar.DayIndex}");
            HolidayReturns();   // dönüş günü gelen menajerler tatilden döner (günün sorularından ve maç kilidinden önce)
            ContractReminders();   // ön sözleşme döneminin açıldığı gün ve 1 Haziran: sözleşmesi bu yaz biten oyuncular
            MonthlyDevelopment();   // ayın 1'i: oyuncu gelişimi ve yaşlanmanın aylık adımı (1 Temmuz'da sezon geçişinden önce — biten sezonun dakikaları ve yaşıyla)
            ManagerOfTheMonth();   // ayın 1'i: biten ayın menajeri mesajı (sezon geçişinden önce — biten sezonun fikstürüyle)
            if (SeasonRolloverDue) SeasonRollover();   // 1 Temmuz: yeni sezon günün öteki işlerinden önce kurulur (yaz penceresi bugün açılır — bekleyen transferler aşağıda gerçekleşir)
            DeadlinePullForward();   // pencerenin son günü sabahı: bekleyen bütün yanıt, görüşme ve onay günleri bugüne çekilir
            PruneInbox();
            AiSquadsDaily();   // yapay zekâ kadroları: dün giden oyuncunun ikamesi, tabanın altına düşen kadronun takviyesi (bugünün gelişlerinden önce — "ertesi gün")
            AgeScoutReports();   // scout raporları eskir: ömrü dolan raporun oyuncusu bir kademe iner (bugün gelen rapordan önce — yeni rapor tarihi yeniler)
            CompleteScoutAssignments();
            ScoutJobsDaily();   // scout işleri: oyun başı ataması, talimatlı aramaların haftaları ve sonu (GameSession.Scouting)
            CompleteDueDeals();
            ProcessBids();
            LoansDaily();   // kiralık: gidiş / dönüş, ay hesabı (ayın 1'i), tekliflerin yanıtları
            PlayerChoicesDaily();   // oyuncunun seçimi: karar günü gelen oyuncu anlaştığı kulüplerden birini seçer (onay sorularından önce)
            AskTransferConfirms();
            SaleConfirmsDaily();   // satış: sözleşme görüşmesinin sonucu, satan menajere onay sorusu
            ExchangeSweep();   // takas: düşen bacak takası düşürür, hazır takas birlikte tamamlanır
            ListTalksDaily();   // listeye konan mutlu oyuncu menajere gelir; liste küskünlüğü söner
            FormStarsDaily();   // form yıldızı: uzun süredir puanlı resmî maçı olmayan olağana döner
            ObligationsDaily();
            AiClubsDaily();   // yapay zekâ kulüplerinin pazarı: sanal bütçe, bekleyen alımlar, kulüpler arası transferler ve serbest oyuncu imzaları (insan oyuncusuna tekliflerden önce — bütçe güncel)
            AiSaleOffers();
            AiLoanOffers();   // yapay zekâ kulüplerinin kiralık ilgisi ve teklifi
            SeasonPreviewDaily();   // sezon önizlemesi: ilk lig maçından SeasonPreviewDaysBefore gün önce (günün transferlerinden sonra — o günkü kadrolarla)
            PayLoanInstalments();
            foreach (var m in MatchesOn(World.Calendar.Today)) Attendance.Settle(World, m);   // günün maçlarının seyircisi ve bilet geliri kesinleşir (bugünkü fiyat değişikliği sonraki ev maçına kalır)
            foreach (var club in World.Clubs) if (club.InSuperLig) Finance.Daily(World, club, World.Calendar.Today);   // gelirler (kasa + defter), kulüp id sırası
            PostMonthlyFinanceReports();
            BoardBudgets();   // yönetimin transfer bütçesi: 1 Ocak (ara transfer) ve 1 Haziran (yeni sezon) — o günkü kasaya göre
            AdvanceEuroCompetitions();
            PrizeMoneyDaily();   // ödül parası: kupa ve Avrupa — tur geçişlerinden sonra (dünün sonuçları ve yeni turlar bellidir)
            PostHolidayStart();   // kupa / play-off tur geçişlerinden sonra: yoluna devam eden kulüp tatile çıkmaz
            // Sezon sonu (takvimdeki SeasonEnd günü): lig kulüplerinin başarı puanı → sonraki sezonun aylık sponsorluğu (Finance.CloseSeason); insan kulübüne yönetim mesajı, hepsi günlüğe
            if (World.Calendar.Events.Any(e => e.Type == CalendarEventType.SeasonEnd && e.Date.Date == World.Calendar.Today.Date))
            {
                // Menajer başarı sıralaması: sezonun kesinleşen puanı kulübe işlenir (Club.SuccessSeasons — Home › MANAGER RANKING › grafiği birikimli toplamı çizer)
                PrizeLeagueSeasonEnd();   // lig sırası ödülü (kasaya; insan kulübüne mesaj)
                ObligationsSeasonEnd();   // transferlerin yarışma başarısı kalemleri
                ContractsSeasonEnd();   // sözleşmelerin yarışma primleri ve yıllık maaş artışı
                foreach (var mr in ManagerRanking.CloseSeason(World))
                    GameLog.Event(World.Calendar.Today, $"sezon sonu — menajer başarı puanı ({mr.Manager}, {mr.Club}): {mr.Total} (lig sırası {mr.League} · fark {mr.Gap} · Avrupa {mr.Europe} · kupa {mr.Cup}); birikimli {World.GetClub(mr.ClubId)?.SuccessSeasons.Sum()}");
                foreach (var (club, score, sponsor, text) in Finance.CloseSeason(World))
                {
                    GameLog.Event(World.Calendar.Today, $"sezon sonu ({club.Name}): başarı {score:0.00} ({text}) → sonraki sezon sponsorluk {Money.Format(sponsor)}/ay (bu sezon {Money.Format(Finance.SponsorshipOf(World, club))})");
                    if (club.IsHuman && club.Seat >= 0)
                        Post(club.Seat, InboxKind.Board, "Sponsorship for next season", $"The season is over: **{text}**.\n\nOur sponsors have renewed at **{Money.Format(sponsor)} a month** for next season (this season {Money.Format(Finance.SponsorshipOf(World, club))} a month). League position, European and FA Cup runs set the figure.");
                }
            }
            // Yapay zekâ stil ölçüsü (ligin profil ortalaması): pazartesi ve hiç yokken yenilenir, dünyaya yazılır — her kopyada aynı gün, aynı dünyadan (AiTactics.RefreshLeagueReference)
            if (World.Calendar.Today.DayOfWeek == DayOfWeek.Monday || World.AiLeagueMean == null) AiTactics.RefreshLeagueReference(World);
            foreach (var club in World.Clubs) FinishFamiliarityDay(club, dayDone, dowDone);
            TeamLogFlush();   // takım günlüğü: günün antrenman hesabı (DailyCondition) + Tactical ve maç formunun gün sonu değeri
            // Bugün sakatlananlar ve henüz tedavisi tamamlanmayanlar bu günü çalışmış sayılmaz.
            // Sakatlıklar: süresi dolanlar iyileşir — BÜTÜN kulüpler (mesaj yalnız insan kulübüne). Eskiden yalnız insan kulüpleri iyileşiyordu: yapay zekâ kulüplerinde maç ve antrenman sakatlıkları
            // birikiyor, sezon sonunda kadronun yarısı sakat kalıyordu (Chelsea 30 oyuncudan 20'si; forvete kaleci çıkıyordu). Eski kayıtta süresi çoktan dolmuş sakatlıklar ilk gün ilerleyişinde iyileşir.
            foreach (var club in World.Clubs)
            {
                foreach (var p in Sim.Injuries.DayTick(World, club, World.Calendar.Today))
                    if (club.IsHuman && club.Seat >= 0) Post(club.Seat, InboxKind.Player, $"{p.Name} is fit again", $"**{p.Name}** has recovered from his injury and is back in full training. He is available for selection — pick him on the Squad page.");
            }
            foreach (var e in World.Calendar.EventsOn(World.Calendar.Today))
            {
                GameLog.Event(World.Calendar.Today, $"takvim olayı: {e.Type} {e.Text}");
                bool league = e.Type == CalendarEventType.MatchDay, euro = e.Type == CalendarEventType.EuroMatchDay, cup = e.Type == CalendarEventType.CupMatchDay;
                if (!league && !euro && !cup) { Broadcast(InboxKind.Calendar, e.Text, Sim.MatchDayPreview.EventBody(World, e)); continue; }
                // Maç günü: koltuk başına önizleme (iki takım, sıra, form, eksikler; günün öbür maçları yalnız kulüp oynamıyorsa). Avrupa ve kupa gününde yalnız o gün o yarışmada oynayan kulübe gider;
                // lig haftası herkese gider (oynamayan kulübe yalnız günün maçları)
                for (int s = 0; s < World.HumanSeats; s++)
                {
                    if (!SeatOccupied[s]) continue; var hc = World.GetHumanClub(s); if (hc == null) continue;
                    var m = MatchToday(hc.Id);
                    bool fits = m != null && (league ? m.Competition == CompetitionKind.SuperLig || m.Competition == CompetitionKind.Championship
                                            : cup ? (m.Competition == CompetitionKind.FaCup || m.Competition == CompetitionKind.LeagueCup || m.Competition == CompetitionKind.CommunityShield) && e.Text.StartsWith(EuroCompetition.KindName(m.Competition))
                                            : (m.Competition == CompetitionKind.ChampionsLeague || m.Competition == CompetitionKind.EuropaLeague) && e.Text.StartsWith(EuroCompetition.KindName(m.Competition)));
                    if (!fits && !league) continue;
                    var others = league ? World.Fixture.Round(e.Round) : Enumerable.Empty<Match>();
                    var (title, body) = Sim.MatchDayPreview.Build(World, hc, e, fits ? m : null, others);
                    Post(s, InboxKind.Calendar, title, body, fits ? m.Key : null);   // arayüz maç kartını (amblemler, takımlar, yarışma, stad) bu anahtarla çizer
                    if (fits && Sim.ScoutJobs.OppositionScout(World, hc) != null) Inbox[s][Inbox[s].Count - 1].OppositionReport = true;   // rakip raporu: mesaj düştüğünde rakip analizinde scout varsa hazırdır (sonradan atanan scout bu maçın raporunu getirmez)
                }
            }
            if (World.Calendar.Today.DayOfWeek == DayOfWeek.Monday) { AskTrainingWeeks(); PostTrainingWeeks(); PostScoutReports(); }   // yeni hafta: takvim dolu değilse mesaj + gün kilidi; iki haftalık antrenman takvimi mesajı
            AskRegistrations();   // kadro kaydı: son günü gelen ya da geçen listesi geçersiz olan kulübe mesaj + gün kilidi (otomatik oynatmada kendiliğinden doldurulur)
            for (int s = 0; s < World.HumanSeats; s++) if (SeatOccupied[s] && SeatAway(s)) CaretakerMatchToday(s);   // vekildeki / tatildeki koltukların bugünkü maçı kilitlenir (kadro kaydından sonra: kayıtlı oyuncularla)
            StaffEffects.InvalidateAll(World);   // yeni gün: saklanan koç ölçüleri yeni günün durumundan
            foreach (var p in DayProcessors) p.OnDayStart(World, this);
            FreezeAtKickoff();   // bugün maçı olan herkes vekilde / tatildeyse başlama vuruşu gün başıdır (günün bütün işleri bittikten sonra, ekranlar yenilenmeden önce)
            DayAdvanced?.Invoke(World);
        }

        /// <summary>"Yeşilköy SK" → "YEŞ", "Team 1" → "TE1" gibi 3 harfli kısa ad (harf/rakam; boşluklar atlanır).</summary>
        public static string MakeShortName(string name)
        {
            var chars = (name ?? "").Where(char.IsLetterOrDigit).Take(3).ToArray();
            return chars.Length == 0 ? "CLB" : new string(chars).ToUpperInvariant();
        }

        /// <summary>Gelen kutusu temizliği (gün ilerleyince): GameConfig.InboxKeepMonths aydan eski mesajlar silinir — kutuda yalnız son ayların mesajları kalır.
        /// Yanıt bekleyen soru (Pending) yaşı ne olursa olsun kalır. InboxKeepMonths 0 ya da altı: temizlik yok.</summary>
        private void PruneInbox()
        {
            int months = GameConfig.Current.InboxKeepMonths; if (months <= 0) return;
            var cutoff = World.Calendar.Today.Date.AddMonths(-months);
            for (int s = 0; s < Inbox.Length; s++) Inbox[s].RemoveAll(m => !m.Pending && m.Date.Date < cutoff);
        }

        /// <summary>Koltuğun gelen kutusunda yanıtlanmamış soru var mı (Continue kilidi).</summary>
        public bool PendingResponse(int seat) => seat >= 0 && seat < World.HumanSeats && Inbox[seat].Any(m => m.Pending);

        /// <summary>Yes/No sorusu: yanıt gelene kadar gün ilerlemez.</summary>
        public void Ask(int seat, InboxKind kind, string title, string body, string actionKey, int playerId = 0)
            => Inbox[seat].Add(new InboxMessage { Date = World.Calendar.Today, Kind = kind, Title = title, Body = body, ActionKey = actionKey, PlayerId = playerId });

        public const string AskAssistantFriendlies = "assistant-friendlies";

        /// <summary>Gelen kutusundaki soruya yanıt (mesaj dizini = gelen kutusu listesindeki sıra). Yanıt kaydedilir ve eylem koşar.</summary>
        private CommandResult Reply(int seat, int index, bool yes)
        {
            if (index < 0 || index >= Inbox[seat].Count) return CommandResult.Fail("message not found");
            var m = Inbox[seat][index];
            if (!m.RequiresResponse) return CommandResult.Fail("This message needs no answer.");
            if (m.ActionKey == AskTrainingWeek) return CommandResult.Fail("Fill in the training schedule on the Training page — the message closes by itself.");
            if (m.ActionKey == AskTactics) return CommandResult.Fail("Set up a tactic on the Tactics page — the message closes by itself.");
            if (m.ActionKey == AskSeasonTickets) return CommandResult.Fail("Put the season tickets on sale on the Finances › Tickets page — the message closes by itself.");
            if (m.ActionKey != null && m.ActionKey.StartsWith(AskRegistration)) return CommandResult.Fail("Register the squad on the Squad › Registration page — the message closes by itself.");
            if (m.ActionKey != null && m.ActionKey.StartsWith(AskBid)) return CommandResult.Fail("Accept, reject or negotiate the offer below the message — it closes by itself.");
            if (m.ActionKey != null && m.ActionKey.StartsWith(AskLoan)) return CommandResult.Fail("Accept, reject or negotiate the loan offer below the message — it closes by itself.");
            if (m.ActionKey != null && m.ActionKey.StartsWith(AskContract)) return CommandResult.Fail("Open the contract talks to agree terms with the player, or withdraw — the message closes by itself.");
            if (m.Answer != null) return CommandResult.Fail("Already answered.");
            if (m.ActionKey != null && m.ActionKey.StartsWith(AskRegTalk)) return AnswerRegTalk(seat, m, yes);   // kayıt konuşması: YES = NEXT WINDOW (söz), NO = NOT IN MY PLANS
            if (m.ActionKey != null && m.ActionKey.StartsWith(AskPlayTalk)) return AnswerPlayTalk(seat, m, yes);   // oynama süresi konuşması: YES söz verir, NO sabretmesini ister
            if (m.ActionKey != null && m.ActionKey.StartsWith(AskListTalk)) return AnswerListTalk(seat, m, yes);   // liste konuşması: YES listeden çıkarır (çıkarılamıyorsa soru açık kalır), NO listede bırakır
            m.Answer = yes; m.Read = true;
            GameLog.Event(World.Calendar.Today, $"gelen kutusu yanıtı (koltuk {seat}): {m.ActionKey} = {(yes ? "yes" : "no")}");
            if (m.ActionKey != null && m.ActionKey.StartsWith(AskSaleOffer)) return AnswerSaleOffer(seat, m, yes);
            if (m.ActionKey == AskAssistantFriendlies)
            {
                if (!yes) return CommandResult.Success("The assistant will leave the pre-season to you.");
                var club = World.GetHumanClub(seat);
                var arranged = Sim.Friendlies.AssistantPreSeason(World, club, World.Settings.Seed * 31 + club.Id);
                string list = arranged.Count == 0 ? "no free dates were left" : string.Join(" · ", arranged.Select(x => $"{x.Date:ddd d MMM} {(x.HomeClubId == club.Id ? "v" : "at")} {World.GetClub(x.HomeClubId == club.Id ? x.AwayClubId : x.HomeClubId)?.Name}"));
                Post(seat, InboxKind.Calendar, $"Pre-season friendlies arranged ({arranged.Count})", $"The assistant manager has set up **{arranged.Count} friendlies** before the first league match: {list}.\n\nThey are in your fixtures; cancel any of them from ARRANGE FRIENDLY on the Schedule page.");
                return CommandResult.Success($"{arranged.Count} friendlies arranged — see your inbox.");
            }
            return CommandResult.Success();
        }

        /// <summary>DRAFT BİLDİRİMİ (karar: draft süresince gelen kutusuna mesaj gelmez — liste turları, açık artırma, imza / pazarlık, personel adımı; her adım kendi sayfasında anlatılır):
        /// yalnız oyun günlüğüne başlık yazılır. Eski kayıttaki draft mesajları yüklenirken silinir (IsDraftMessage, SaveGame).</summary>
        private void DraftNote(int seat, InboxKind kind, string title, string body = null, string matchKey = null)
            => GameLog.Event(World.Calendar.Today, $"draft bildirimi (koltuk {seat}, gelen kutusuna gitmez): {title}");

        /// <summary>Draft mesajı mı (eski kayıtlarda kalanlar yüklenirken silinir): "Draft: …", "Auction: …", "Auction won / lost: …", "Own picks: …", "Signings complete — …", "Backroom team complete".</summary>
        public static bool IsDraftMessage(InboxMessage m) => m?.Title != null && (m.Title.StartsWith("Draft:") || m.Title.StartsWith("Auction:") || m.Title.StartsWith("Auction won:") || m.Title.StartsWith("Auction lost:")
            || m.Title.StartsWith("Own picks:") || m.Title.StartsWith("Signings complete —") || m.Title == "Backroom team complete");

        public void Post(int seat, InboxKind kind, string title, string body = null, string matchKey = null, int playerId = 0)
            => Inbox[seat].Add(new InboxMessage { Date = World.Calendar.Today, Kind = kind, Title = title, Body = body, MatchKey = matchKey, PlayerId = playerId });

        /// <summary>İleri tarihli mesaj (zamanlanmış haber): gelen kutusuna şimdi eklenir ama tarihi gelene kadar görünmez (VisibleInbox; arayüz ve okunmamış sayısı yalnız görünenleri sayar) —
        /// gün o tarihe ilerleyince "yeni mesaj" olarak gelir. Ayrı kuyruk yoktur: kayıt ve ağ anlık görüntüsü gelen kutusunu zaten taşır.</summary>
        public void PostOn(int seat, DateTime date, InboxKind kind, string title, string body = null, string matchKey = null, int playerId = 0)
            => Inbox[seat].Add(new InboxMessage { Date = date.Date, Kind = kind, Title = title, Body = body, MatchKey = matchKey, PlayerId = playerId });

        /// <summary>Koltuğun bugün görünen mesajları (tarihi gelmemiş zamanlanmış haberler hariç), gelen kutusu sırasıyla.</summary>
        /// <summary>Başlığın kimlik özeti (InboxReadCommand.TitleHash): FNV-1a, her bilgisayarda aynı (string.GetHashCode süreç ve çalışma zamanına göre değişir).</summary>
        public static int InboxTitleHash(string title)
        {
            unchecked { uint h = 2166136261; if (title != null) foreach (char ch in title) { h ^= ch; h *= 16777619; } return (int)h; }
        }
        /// <summary>Mesaj okundu (InboxReadCommand): sıradaki mesaj tarih ve başlıkla tutuyorsa o, tutmuyorsa (sıra kaymış) aynı tarihli ve başlıklı son mesaj; yoksa bir şey yapılmaz. Okundu bilgisi
        /// durum özetine girmez (yalnız gösterim).</summary>
        private CommandResult MarkRead(int seat, InboxReadCommand rd)
        {
            var box = Inbox[seat];
            bool Is(InboxMessage x) => x.Date.Ticks == rd.DateTicks && InboxTitleHash(x.Title) == rd.TitleHash;
            var m = rd.MessageIndex >= 0 && rd.MessageIndex < box.Count && Is(box[rd.MessageIndex]) ? box[rd.MessageIndex] : box.LastOrDefault(Is);
            if (m != null) m.Read = true;
            return CommandResult.Success();
        }
        public List<InboxMessage> VisibleInbox(int seat) => seat < 0 || seat >= Inbox.Length ? new List<InboxMessage>() : Inbox[seat].Where(m => m.Date.Date <= World.Calendar.Today.Date).ToList();

        /// <summary>Kulüp kartı anahtarı (InboxMessage.MatchKey "club:&lt;id&gt;"): arayüz mesajın üstüne kulübün amblemli kartını çizer (Welcome).</summary>
        /// <summary>Yarışma bandı anahtarı ("comp:&lt;CompetitionKind&gt;"): kura / tur mesajlarında arayüz gövdenin üstüne yarışmanın renkli bandını çizer (ad, turnuva sayfasına gider, RULES).</summary>
        public const string CompBannerPrefix = "comp:";
        public static string CompBannerKey(CompetitionKind k) => CompBannerPrefix + (int)k;
        public const string ClubCardPrefix = "club:";
        public static string ClubCardKey(Club club) => club == null ? null : ClubCardPrefix + club.Id;
        /// <summary>Sezon önizlemesi anahtarı ("preview:&lt;sezonun yılı&gt;"): arayüz gövdenin üstüne Premier League bandını, altına önizleme tablosunu çizer (tahmini sıra, kulüp, şampiyonluk oranı).</summary>
        public const string PreviewPrefix = "preview:";
        public static string PreviewKey(int year) => PreviewPrefix + year;

        /// <summary>SEZON ÖNİZLEMESİ — karar (Sim.SeasonPreviewModel; tasarım §2.13): Premier League'in ilk maçından GameConfig.SeasonPreviewDaysBefore gün önce (geç kalındıysa ilk maç gününe kadar ilk fırsatta;
        /// lig maçı oynandıysa o sezon yayımlanmaz) kulüplerin o günkü kadrolarından sezon tahmini çıkarılır — tahmini bitiş sırası ve şampiyonluk oranları —, World.SeasonPreview'a yazılır ve bütün
        /// menajerlere basın mesajı olarak gider (favori ve iki takipçisi; menajerin kendi kulübünün tahmini sırası ve oranı; tablo arayüzde, anahtar PreviewKey). Sezonda bir kez. Zar yok.</summary>
        private void SeasonPreviewDaily()
        {
            var w = World;
            if (w.Draft == null || !w.Draft.Resolved || w.Fixture == null || w.Fixture.Matches.Count == 0) return;
            if (w.SeasonPreview != null && w.SeasonPreview.Year == w.SeasonYear) return;
            if (w.Fixture.Matches.Any(m => m.Played)) return;
            DateTime first = w.Fixture.Matches.Min(m => m.Date).Date, today = w.Calendar.Today.Date;
            if (today < first.AddDays(-Math.Max(0, GameConfig.Current.SeasonPreviewDaysBefore)) || today > first) return;
            var pv = SeasonPreviewModel.Build(w); if (pv == null || pv.Rows.Count == 0) return;
            w.SeasonPreview = pv;
            string league = CompetitionLabel(CompetitionKind.SuperLig), season = w.SeasonLabel;
            string Nm(PreviewRow r) => w.GetClub(r.ClubId)?.Name ?? "?";
            var fav = pv.Rows[0];
            string chasers = pv.Rows.Count > 2 ? $", ahead of {Nm(pv.Rows[1])} ({pv.Rows[1].Odds}) and {Nm(pv.Rows[2])} ({pv.Rows[2].Odds})" : pv.Rows.Count > 1 ? $", ahead of {Nm(pv.Rows[1])} ({pv.Rows[1].Odds})" : "";
            string lead = $"**{Nm(fav)}** are the bookmakers' favourites for the {season} {league} title at **{fav.Odds}**{chasers}.";
            GameLog.Line($"Sezon önizlemesi {season} yayımlandı ({pv.Rows.Count} kulüp)");   // günlüğe yalnız olay yazılır (sıra ve oranlar oyunun içinde)
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                var club = w.GetHumanClub(s); int rank = club == null ? 0 : pv.RankOf(club.Id);
                string mine = rank > 1 ? $"\n\n**{club.Name}** are tipped to finish **{Finance.Ordinal(rank)}** — {pv.Rows[rank - 1].Odds} for the title." : "";
                Post(s, InboxKind.Press, $"{league} season preview", lead + mine, PreviewKey(pv.Year));
            }
        }

        /// <summary>Draft kapanışı: kurulumdaki Welcome mesajının gövdesi sezon başı özetiyle yenilenir ve okunmamış olur (kulüp kartı aynı kalır) — ayrı "Draft complete" mesajı yoktur.</summary>
        private void RewriteWelcome(int seat, Club club, int signed, int squad, long openingBalance)
        {
            var c = GameConfig.Current; var inv = System.Globalization.CultureInfo.GetCultureInfo("en-GB");
            var first = World.Fixture?.Of(club.Id).OrderBy(m => m.Date).FirstOrDefault();
            string firstLine = first == null ? "" : $" The first league match is on **{first.Date.ToString("dddd d MMMM", inv)}**.";   // yalnız gün — rakip ertesi günün fikstür haberiyle açıklanır (FixturesOut)
            int nStaff = club.StaffIds.Count; long staffW = StaffEffects.YearlyWages(World, club);
            string body = $"The board has appointed you as manager of **{club.Name}** and welcomes you to **{World.Settings.SeasonStart.Year}/{(World.Settings.SeasonStart.Year + 1) % 100:00}**.{firstLine}\n\n" +
                          $"Squad: **{squad} players** from the draft ({signed} signed), plus {club.YouthPlayerIds.Count} in the U21 squad" + (nStaff > 0 ? $"; backroom team of **{nStaff}** ({Money.Format(staffW)} a year)" : "") + ".\n\n" +
                          (openingBalance != 0 ? $"Your opening balance is **{Money.Format(openingBalance)}**, start-up funds from the board; wages and running costs come out of it every month and all income goes into it. "
                                               : "Your club's bank balance starts at **€0**: wages and running costs come out of it every month and all income goes into it. ") +
                          $"Your **transfer budget** is **{Money.Format(club.TransferBudget)}**: the board's limit for fees this season (player sales add {c.SaleToTransferBudgetPct:0}% of the fee, loans add the full amount). Your **staff budget** is **{Money.Format(club.StaffBudget)}** a year; money moves between the two on Finances.\n\n" +
                          (squad < 18 ? "**Your squad is short** — sign free agents or buy in the transfer window before the season starts. " : "") + "Set your line-up on the **Tactics page** and press Continue.";
            var w = Inbox[seat].FirstOrDefault(m => m.MatchKey == ClubCardKey(club)) ?? Inbox[seat].FirstOrDefault(m => m.Title == "Welcome");
            if (w == null) { Inbox[seat].Insert(0, new InboxMessage { Date = World.Calendar.Today, Kind = InboxKind.Board, Title = "Welcome", Body = body, MatchKey = ClubCardKey(club) }); return; }
            w.Body = body; w.Read = false; w.MatchKey = ClubCardKey(club);
        }

        /// <summary>Draft kapanışı: draft adımlarının yönerge ve duyuru mesajları gelen kutusundan silinir (oyun başında yalnız sezonun mesajları kalır): kurulum raporu, "Draft: …" yönergeleri,
        /// "Own picks: …", "Backroom team complete", "Auction: … dropped". İmza özeti (Signings complete), U21, basın ve kura haberleri kalır.</summary>
        private void CleanDraftInbox()
        {
            for (int s = 0; s < World.HumanSeats; s++)
                Inbox[s].RemoveAll(m => !m.Pending && (m.Title == "World setup report (log summary)" || IsDraftMessage(m)));   // draft mesajları zaten gelmez (DraftNote); kurulum raporu burada kalkar
        }

        // ---------- Lig fikstürünün açıklanması (tasarım §2.3) ----------
        /// <summary>Fikstür haberinin başlığının sonu ("Premier League fixtures released"): haberi yazan (PostFixturesNews) ve tanıyan (IsFixturesNews) aynı metni kullanır.</summary>
        private const string FixturesNewsTitle = "fixtures released";
        /// <summary>Lig fikstürü haberi mi (PostFixturesNews'in mesajı): takvim haberi, başlığı "… fixtures released".</summary>
        public static bool IsFixturesNews(InboxMessage m) => m != null && m.Kind == InboxKind.Calendar && m.Title != null && m.Title.EndsWith(FixturesNewsTitle, StringComparison.Ordinal);
        /// <summary>LİG FİKSTÜRÜ AÇIKLANDI MI (koltuğun gözünden; karar). Fikstür dünya kurulurken ve sezon geçişinde çekilir (arka plan liglerinin günleri, takvim olayları ve kupa tarihleri ona dayanır)
        /// ama menajere "fixtures released" haberi gelene kadar GÖSTERİLMEZ: draft sürerken ve haberin günü gelene kadar (draft kapanışının / sezon geçişinin ertesi günü — PostFixturesNews, ileri tarihli mesaj) hayır.
        /// Ayrı durum tutulmaz: ölçü gelen kutusundaki haberin kendisidir — tarihi gelmemiş fikstür haberi varsa fikstür kapalıdır (haber görününce açılır; VisibleInbox ile aynı gün ölçüsü);
        /// haberi olmayan koltukta (boş koltuk, izleyici) draft bitince açıktır. Yalnız GÖSTERİM kuralıdır: oyun mantığı (NextMatch, AutoPick, IsMatchDay, antrenman, hazırlık maçı günleri) fikstürün tamamını görür.</summary>
        public bool FixturesOut(int seat)
        {
            var d = World.Draft; if (d != null && d.Active && !d.Resolved) return false;
            if (seat < 0 || seat >= Inbox.Length) return true;
            var today = World.Calendar.Today.Date; var box = Inbox[seat];
            for (int i = box.Count - 1; i >= 0; i--) if (box[i].Date.Date > today && IsFixturesNews(box[i])) return false;
            return true;
        }
        /// <summary>Fikstürü haberle açıklanan yarışma mı: Premier League ve Championship (iki ligin fikstürü birlikte açıklanır). Kupalar, hazırlık maçları ve arka plan ligleri bu kuralın dışındadır.</summary>
        public static bool ReleasedWithFixtures(CompetitionKind k) => k == CompetitionKind.SuperLig || k == CompetitionKind.Championship;
        /// <summary>Koltuğa GÖSTERİLEN maçlar (arayüz: Schedule, Home, üst şerit, Training takvimi, tatil takvimi, başka kulübün Fixtures sekmesi): kulübün bütün maçları (World.MatchesOf, aynı sıra);
        /// lig fikstürü açıklanmadıysa oynanmamış lig maçları yoktur.</summary>
        public IEnumerable<Match> ShownMatchesOf(int seat, int clubId)
        {
            var all = World.MatchesOf(clubId);
            return FixturesOut(seat) ? all : all.Where(m => m.Played || !ReleasedWithFixtures(m.Competition));
        }
        /// <summary>Koltuğa gösterilen sıradaki maç (üst şerit): NextMatch'in gösterim karşılığı — lig fikstürü açıklanmadıysa sıradaki lig maçı sayılmaz.</summary>
        public Match NextShownMatch(int seat, int clubId) => ShownMatchesOf(seat, clubId).Where(m => !m.Played && m.Date.Date >= World.Calendar.Today.Date).OrderBy(m => m.Date).ThenBy(m => (int)m.Competition).FirstOrDefault();

        /// <summary>Lig fikstürü haberi (draft kapanışının / sezon geçişinin ertesi günü görünür): sezonun ilk maçı (amblemli maç kartı) ve ilk beş lig maçı; tamamı Schedule'da.
        /// Haber görünene kadar lig fikstürü hiçbir ekranda gösterilmez (FixturesOut).</summary>
        private void PostFixturesNews(int seat, DateTime date)
        {
            var club = World.GetHumanClub(seat); if (club == null) return;
            var ms = World.Fixture?.Of(club.Id).OrderBy(m => m.Date).ToList(); if (ms == null || ms.Count == 0) return;
            var inv = System.Globalization.CultureInfo.GetCultureInfo("en-GB"); var first = ms[0];
            string Opp(Match m) => World.GetClub(m.HomeClubId == club.Id ? m.AwayClubId : m.HomeClubId)?.Name ?? "?";
            string lines = string.Join("\n", ms.Take(5).Select(m => $"{m.Date.ToString("ddd d MMM", inv)} — {(m.HomeClubId == club.Id ? "v" : "at")} **{Opp(m)}**"));
            PostOn(seat, date, InboxKind.Calendar, $"{CompetitionLabel(CompetitionKind.SuperLig)} {FixturesNewsTitle}",
                $"The fixtures for the **{World.SeasonYear}/{(World.SeasonYear + 1) % 100:00} {CompetitionLabel(CompetitionKind.SuperLig)}** are out: {ms.Count} matches, starting {(first.HomeClubId == club.Id ? "at home to" : "away at")} **{Opp(first)}** on **{first.Date.ToString("dddd d MMMM", inv)}**.\n\n" +
                $"Opening matches:\n{lines}\n\nThe full season is on the **Schedule** page.", first.Key);
        }

        /// <summary>AYIN MENAJERİ — karar (Sim.ManagerOfMonth): ayın 1'inde, biten ayın lig maçlarına göre insan menajerlerin birincisi ve (adaysa) ikincisi bütün menajerlere aynı mesajla
        /// bildirilir; eşiği (GameConfig.ManagerMonthMinPct, ManagerMonthMinMatches) geçen yoksa "No Manager of the Month" mesajı gider, o ay lig maçı yoksa mesaj yoktur. Yalnız mesaj.</summary>
        private void ManagerOfTheMonth()
        {
            var today = World.Calendar.Today.Date;
            if (today.Day != 1 || World.Settings.SeasonStart.Date >= today) return;
            if (!ManagerOfMonth.TryMessage(World, today.AddMonths(-1), out var title, out var body)) return;
            Broadcast(InboxKind.Press, title, body);
        }

        public void Broadcast(InboxKind kind, string title, string body = null)
        {
            for (int s = 0; s < World.HumanSeats; s++) if (SeatOccupied[s]) Post(s, kind, title, body);
        }
    }

    public enum InboxKind { Calendar, Board, Press, Scout, Player, Transfer, RivalManager, Match, System, Finance, Training }   // kayıtta sayı olarak; yeni tür sona eklenir

    /// <summary>Gelen kutusu mesajı. Body düz metindir, iki küçük işaretle: boş satır ("\n\n") paragraf ayırır (mesajlar 1–2 paragraf), **çift yıldız** kilit bilgiyi
    /// (ad, rakam, tarih, sayfa adı) vurgular — arayüz kalın ve vurgu renginde gösterir; mesaj başına en çok 3–4 vurgu. Konsol ve log düz metni olduğu gibi yazar.</summary>
    public sealed class InboxMessage
    {
        public DateTime Date { get; set; }
        public InboxKind Kind { get; set; }
        public string Title { get; set; }
        public string Body { get; set; }
        public bool Read { get; set; }
        /// <summary>Yes/No yanıtı bekleyen mesaj: ActionKey yanıtın ne yapacağını söyler (GameSession.Reply), Answer null ise yanıtlanmamıştır → o koltuk Continue diyemez (MUST RESPOND).</summary>
        public string ActionKey { get; set; }
        public bool? Answer { get; set; }
        /// <summary>Mesajın ilgili olduğu maç (Match.Key; maç günü önizlemesi ve maç sonucu): arayüz gövdenin üstüne amblemli maç kartını çizer (takımlar, skor, yarışma, tarih, stad);
        /// önizlemede gövdenin ilk paragrafı ("**Ev v Deplasman** — …") kartın söylediğidir, arayüz onu atlar (konsol ve log için durur). null: kart yok.</summary>
        public string MatchKey { get; set; }
        /// <summary>Maç günü mesajı RAKİP RAPORUNU taşıyor mu (tasarım §9.2): mesaj düştüğünde kulübün rakip analizinde scoutu varsa true — arayüz raporu yalnız o zaman çizer (yoksa tek satır yazı).
        /// Kayıt v150; eski kayıttaki maç günü mesajlarında true (rapor o zaman scoutsuz çiziliyordu).</summary>
        public bool OppositionReport { get; set; }
        /// <summary>Mesajın ilgili olduğu oyuncu (transfer mesajları: gelen ya da giden oyuncu; 0 = yok): arayüz gövdenin üstüne oyuncunun bilgi şeridini çizer (scouting listesindeki satır).</summary>
        public int PlayerId { get; set; }
        public bool RequiresResponse => !string.IsNullOrEmpty(ActionKey);
        public bool Pending => RequiresResponse && Answer == null;
    }
}
