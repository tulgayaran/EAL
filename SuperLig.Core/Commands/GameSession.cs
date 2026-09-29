using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.WorldGen;

namespace SuperLig.Core.Commands
{
    /// <summary>
    /// Oyun oturumu: World + komut işleyici + günlük senkron bariyeri + gelen kutusu.
    /// Host'ta yaşar. Tek oyunculuda diğer 3 koltuk "otomatik hazır" sayılır.
    /// </summary>
    public sealed class GameSession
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

        /// <summary>Gelen kutusu (koltuk başına). Ağda her istemci yalnızca kendi kutusunu alır.</summary>
        public List<InboxMessage>[] Inbox { get; } = Enumerable.Range(0, World.HumanSeats).Select(_ => new List<InboxMessage>()).ToArray();

        public event Action<World> DayAdvanced;
        public event Action<int, bool> ReadyChanged;   // seat, ready

        public GameSession(World world, int occupiedSeats = 1)
        {
            World = world;
            for (int s = 0; s < World.HumanSeats; s++) SeatOccupied[s] = s < occupiedSeats;
        }

        public bool IsReady(int seat) => _ready[seat] || !SeatOccupied[seat];
        public bool AllReady => Enumerable.Range(0, World.HumanSeats).All(IsReady);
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
            if (cmd.Seat < 0 || cmd.Seat >= World.HumanSeats || !SeatOccupied[cmd.Seat])
                return CommandResult.Fail("geçersiz koltuk");
            if (cmd.LogCommand) GameLog.Event(World.Calendar.Today, $"komut (koltuk {cmd.Seat}): {cmd.Describe(World)}");
            var result = ExecuteCore(cmd);
            if (!result.Ok && cmd.LogCommand) GameLog.Event(World.Calendar.Today, $"   → REDDEDİLDİ: {result.Message}");
            return result;
        }

        private CommandResult ExecuteCore(Command cmd)
        {
            switch (cmd)
            {
                case ContinueCommand _:
                    if (PendingResponse(cmd.Seat))
                        return CommandResult.Fail(Inbox[cmd.Seat].Any(m => m.Pending && m.ActionKey != AskTrainingWeek) ? "Response required — answer the question in your inbox first."
                                                                                                                       : "Fill in this week's training schedule first — every day needs a morning and an afternoon session (Training page).");
                    _ready[cmd.Seat] = true; ReadyChanged?.Invoke(cmd.Seat, true);
                    if (AllReady) AdvanceDay();
                    return CommandResult.Success();

                case CancelContinueCommand _:
                    _ready[cmd.Seat] = false; ReadyChanged?.Invoke(cmd.Seat, false);
                    return CommandResult.Success();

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
                    var b = new ClubBudget { Total = hc.Budget.Total, Facilities = bc.Facilities, Scout = bc.Scout, Coach = bc.Coach, Youth = bc.Youth, Allocated = true };
                    if (!BudgetRules.Validate(b, out var err)) return CommandResult.Fail(err);
                    hc.Budget = b;
                    hc.TransferBudget = b.Transfer;    // tek kasa: bonservis + sezon içi maaşlar
                    hc.Balance = b.Transfer;           // yatırım kalemleri harcandı
                    GameLog.Event(World.Calendar.Today, $"bütçe ({hc.Name}): tesis {Money.Format(b.Facilities)}, scout {Money.Format(b.Scout)}, coach {Money.Format(b.Coach)}, U21 {Money.Format(b.Youth)} → transfer {Money.Format(b.Transfer)}");
                    return CommandResult.Success();
                }

                case DraftToggleCommand dt:
                    return DraftToggle(cmd.Seat, dt.PlayerId);

                case LineupCommand lc:
                    return LineupMove(cmd.Seat, lc);

                case TacticCommand tc:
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
                    return LoanDecide(cmd.Seat, ld.Amount);

                case LoanCommand lc:
                    return LoanMove(cmd.Seat, lc.Op, lc.Amount);

                case InboxReplyCommand rp:
                    return Reply(cmd.Seat, rp.MessageIndex, rp.Yes);

                case ShortlistCommand sl:
                {
                    var hc = World.GetHumanClub(cmd.Seat);
                    if (hc == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    var p = World.GetPlayer(sl.PlayerId);
                    if (p == null) return CommandResult.Fail("player not found");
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
                    if (it.Target == IndividualTarget.Attribute)
                    {
                        if (!it.FocusAttr.HasValue)
                        {
                            p.FocusAttr = null; p.FocusProgress = 0;
                            return CommandResult.Success($"{p.Name}: no additional focus.");
                        }
                        var fa = it.FocusAttr.Value;
                        if (p.FocusAttr == fa) return CommandResult.Success($"{p.Name} is already working on {Sim.IndividualTraining.FocusLabel(fa)}.");
                        if (!Sim.IndividualTraining.CanFocus(p, fa)) return CommandResult.Fail($"{p.Name} cannot focus on {Sim.IndividualTraining.FocusLabel(fa)}.");
                        p.FocusAttr = fa; p.FocusProgress = 0;
                        GameLog.Event(World.Calendar.Today, $"bireysel antrenman, ek odak ({hc.Name}): {p.Name} → {fa}");
                        return CommandResult.Success($"{p.Name} starts working on {Sim.IndividualTraining.FocusLabel(fa)} ({p.Attributes.Fm(fa)} → {p.Attributes.Fm(fa) + 1} in about {Sim.IndividualTraining.FocusDaysToNextStep(p)} days).");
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
                    return CommandResult.Success($"{p.Name} starts working on {Sim.IndividualTraining.Label(target)} ({Rating.PositionRatingGen.Level(p.PosRating(target)).ToLowerInvariant()} → {Rating.PositionRatingGen.Level(Sim.IndividualTraining.TargetRating(p, target)).ToLowerInvariant()}) — about {Sim.IndividualTraining.DaysLeft(p)} days.");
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
                        hc.Training.Set(tr.Days[i], tr.Am[i], tr.Pm[i]); changed++;
                    }
                    GameLog.Event(World.Calendar.Today, $"antrenman takvimi ({hc.Name}): {changed} gün ayarlandı");
                    ResolveTrainingWeek(cmd.Seat);   // hafta dolduysa "response required" mesajı kapanır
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

                default:
                    return CommandResult.Fail("bilinmeyen komut: " + cmd.GetType().Name);
            }
        }

        // ---- Kuruluş draft'ı (iki adım: ön seçim → scout listesi) ----
        /// <summary>Bulunduğu adımda gönderme engeli; null = gönderilebilir. Ön seçim adımında engel yok; scout adımında sayı ve kaleci.
        /// Bütçe aşımı ENGEL DEĞİL (kaç oyuncuyla anlaşılacağı belli değil — çekişmeliler açık artırmada kaybedilebilir); ekranda uyarı olarak gösterilir (DraftBudgetWarning).</summary>
        public string DraftProblem(int seat) => DraftProblems(seat).FirstOrDefault();

        /// <summary>Tüm engeller (ekranda alt alta): "Pick at least 20 players: 17/20", "Pick at least 2 goalkeepers: 0/2".</summary>
        public List<string> DraftProblems(int seat)
        {
            var c = GameConfig.Current; var st = World.Draft.Seats[seat]; var club = World.GetHumanClub(seat);
            var list = new List<string>();
            if (st == null || club == null) { list.Add("No draft list"); return list; }
            if (st.Phase == DraftPhase.Scouting)
            {
                int have = st.Wish.Count + club.PlayerIds.Count;   // 2. turda açık artırma kazançları kadroda — sayılır
                if (have < c.DraftWishMin) list.Add($"Pick at least {c.DraftWishMin} players: {have}/{c.DraftWishMin}");
                int gk = st.Wish.Count(id => World.GetPlayer(id).IsGoalkeeper) + World.PlayersOf(club).Count(p => p.IsGoalkeeper);   // kadrodaki (açık artırma) kaleciler sayılır
                if (gk < c.DraftMinGoalkeepers) list.Add($"Pick at least {c.DraftMinGoalkeepers} goalkeepers: {gk}/{c.DraftMinGoalkeepers}");
            }
            return list;
        }

        /// <summary>Bütçe uyarısı (engel değil): istek listesinin bonservis + yıllık maaş toplamı transfer bütçesini aşıyorsa mesaj, yoksa null.</summary>
        public string DraftBudgetWarning(int seat)
        {
            var st = World.Draft.Seats[seat]; var club = World.GetHumanClub(seat);
            if (st == null || club == null) return null;
            long fees = st.Wish.Sum(id => World.GetPlayer(id).Value), wages = st.Wish.Sum(id => World.GetPlayer(id).Wage);
            long over = fees + wages - club.TransferBudget;
            return over > 0 ? (GameConfig.Current.DraftDirectSigning ? $"Over budget by {Money.Format(over)} — allowed; at signing you choose whom to sign within your budget" : $"Over budget by {Money.Format(over)} — allowed, but you will not be able to sign everyone (unsigned targets are dropped at resolution)") : null;
        }

        /// <summary>Listeye eklenebilir mi: açık artırmada satılmamış ve bir insan kulübünde değil (2. tur için).</summary>
        public bool DraftAvailable(int playerId)
        {
            var p = World.GetPlayer(playerId); if (p == null) return false;
            if (World.Draft.SoldPlayerIds.Contains(playerId)) return false;
            return !(p.ClubId.HasValue && World.GetClub(p.ClubId.Value).IsHuman);
        }

        /// <summary>Tur çözüldü: çakışma vardı (açık artırma yapıldı) → listeler yeniden açılır; çakışma yoktu → imza/pazarlık (karar: her tur aynı mantık, çakışma olmayana kadar).</summary>
        private void AfterListsResolved(bool hadConflicts)
        {
            var d = World.Draft; var c = GameConfig.Current;
            if (hadConflicts && d.ListRound < c.DraftListRoundsMax) { StartListRound(d.ListRound + 1); return; }
            StartNegotiation();
        }

        /// <summary>Yeni liste turu (toplantı kararı 2026-09-21): herkesin listesi yeniden açılır — önceki turdan kalanlar onaylı ama serbest (karar: vazgeçilebilir, add/remove), scout listesinden
        /// (açık artırmada satılanlar ve insan kulübüne gidenler hariç) yeniden eklenebilir; herkes gönderince çakışanlar yine açık artırmaya, sonra yine liste — çakışma olmayan tura kadar.</summary>
        private void StartListRound(int round)
        {
            var d = World.Draft; var c = GameConfig.Current;
            d.ListRound = round; d.Stage = DraftStage.Lists; d.AuctionIndex = -1; d.AuctionTurnSeat = -1;
            GameLog.Section($"Kuruluş draft'ı — liste turu {round}");
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s] || d.Seats[s] == null) continue;
                var st = d.Seats[s]; var club = World.GetHumanClub(s);
                st.Phase = DraftPhase.Scouting;
                st.Confirmed.Clear(); foreach (var id in st.Wish) st.Confirmed.Add(id);
                int avail = st.Offered.Count(id => !st.InWish(id) && DraftAvailable(id));
                Post(s, InboxKind.Transfer, $"Draft: round {round} — add more players",
                    $"Your list is open again. **{st.Confirmed.Count} players** from the first round are confirmed (nobody else wanted them — keep or remove them as you like) and **{club.PlayerIds.Count}** are already in your squad from the auction. " +
                    $"Add more from your scouting list (**{avail} still available** — players sold at auction are gone) or remove anyone, up to {c.DraftWishMax} on the list and at least {c.DraftWishMin} in total.\n\n" +
                    "When every manager has submitted, players wanted by more than one club go to auction again and the list opens once more; a round with no contested players ends the draft and you sign. Submitting your list unchanged is fine.");
                GameLog.Line($"Koltuk {s} {club?.Name}: onaylı {st.Confirmed.Count}, kadro {club?.PlayerIds.Count}, eklenebilir {avail}");
            }
        }

        /// <summary>Kurulum kapanışı (herkes kimlik + bütçe girdi): karşılama ve rapor mesajları, kuruluş draft'ı açılır (1. adım: ön seçim). Deterministik — ağda her uçta aynı komut sırasıyla çalışır.</summary>
        private void FinishSetup()
        {
            var c = GameConfig.Current; var settings = World.Settings;
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                var club = World.GetHumanClub(s);
                Post(s, InboxKind.Board, "Welcome", $"The board has appointed you as manager of **{club.Name}**. The season starts on **{settings.SeasonStart.ToString("d MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-GB"))}**.\n\n" +
                    $"Your allocation: transfer budget **{Money.Format(club.Budget.Transfer)}** (fees and wages are paid from it), facilities {Money.Format(club.Budget.Facilities)}, scouting {Money.Format(club.Budget.Scout)}, coaching {Money.Format(club.Budget.Coach)}, U21 {Money.Format(club.Budget.Youth)}.");
                if (!string.IsNullOrEmpty(SetupReport)) Post(s, InboxKind.System, "World setup report (log summary)", SetupReport);
            }
            DraftGenerator.Start(World, SeatOccupied, settings.Seed);
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                Post(s, InboxKind.Board, "Draft: choose your own picks first",
                    $"**Step 1:** before your scouts report, search the whole database (search box at the top, or the Draft page) and add up to **{c.DraftPrePicks} players** to your list — you may also pick fewer, or none. " +
                    $"Submit your picks; your scouting list will then be built around them (any of your picks the scouts would have offered is replaced by another player of the same class).\n\n" +
                    $"**Step 2:** complete your list to **{c.DraftWishMin}–{c.DraftWishMax} players** from the scouting list only. You may exceed your transfer budget (fees + first-year wages), but then you will not be able to sign everyone.");
            }
            SetupComplete = true;
            GameLog.Event(World.Calendar.Today, "kurulum kapandı → draft açıldı");
            SetupCompleted?.Invoke();
        }

        /// <summary>Durum özeti (ağ eş-zamanlılık denetimi): gün, kasalar, kadrolar, draft evresi, kadro seçimleri — uçlar arasında farklıysa istemci anlık görüntü ister.</summary>
        public long StateHash()
        {
            unchecked
            {
                long h = 1469598103934665603L;
                void Mix(long v) { h = (h ^ v) * 1099511628211L; }
                Mix(World.Calendar.DayIndex); Mix(World.Calendar.Today.Ticks);
                foreach (var c in World.Clubs.Where(x => x.InSuperLig).OrderBy(x => x.Id))
                {
                    Mix(c.Id); Mix(c.TransferBudget); Mix(c.Balance); Mix(c.Loan); Mix(c.PlayerIds.Count); Mix(c.YouthPlayerIds.Count);
                    { long bh = 0; foreach (var ch in c.BadgeId ?? "") bh = bh * 31 + ch; Mix(bh); }
                    { long sh = 0; foreach (var id in c.ShortlistIds) sh += id * 17L; Mix(sh); }
                    foreach (var (day, am, pm) in c.Training.Entries) { Mix(day); Mix((int)am * 7 + (int)pm); }
                    long ids = 0; foreach (var id in c.PlayerIds) ids += id * 31L; Mix(ids);
                    if (c.IsHuman) foreach (var id in c.PlayerIds.Concat(c.YouthPlayerIds)) { var pl = World.GetPlayer(id); if (pl?.LearningPosition != null) { Mix(id); Mix((int)pl.LearningPosition.Value); Mix((long)(pl.LearningProgress * 100)); } if (pl?.FocusAttr != null) { Mix(id); Mix((int)pl.FocusAttr.Value); Mix((long)(pl.FocusProgress * 100)); Mix(pl.Attributes[pl.FocusAttr.Value]); } if (pl != null) { long pr = 0; foreach (var kv in pl.PositionRatings) pr += ((int)kv.Key + 1) * 23L * kv.Value; Mix(pr); } if (pl?.Injury != null) { Mix(id); Mix((int)pl.Injury.Severity); Mix(pl.Injury.TotalDays); Mix(pl.Injury.Start.Ticks); Mix(pl.Injury.Salt); } }
                Mix(World.InjuriesSeeded ? 1 : 0);
                    Mix(c.ActiveTactic); foreach (var t in c.Tactics) { Mix((int)t.Style); Mix((int)t.Mentality); Mix((long)(t.Familiarity * 100)); Mix(t.Lineup?.Slots.Count ?? -1); }
                }
                foreach (var comp in World.EuroCompetitions)
                {
                    Mix((int)comp.Stage); Mix(comp.League.Count(m => m.Played)); Mix(comp.Rounds.Count); foreach (var id in comp.ClubIds) Mix(id);
                }
                if (World.FaCup != null) { Mix((int)World.FaCup.Stage); Mix(World.FaCup.Rounds.Count); Mix(World.FaCup.AllMatches.Count(m => m.Played)); }
                Mix(World.Friendlies.Count); foreach (var f in World.Friendlies) { Mix(f.Date.Ticks); Mix(f.HomeClubId * 131 + f.AwayClubId); }
                var d = World.Draft;
                if (d != null)
                {
                    Mix((int)d.Stage); Mix(d.ListRound); Mix(d.AuctionIndex); Mix(d.AuctionTurnSeat); Mix(d.SoldPlayerIds.Count);
                    foreach (var st in d.Seats) { if (st == null) { Mix(-7); continue; } Mix((int)st.Phase); Mix(st.Offered.Count); Mix(st.Wish.Count); Mix(st.Picks.Count); Mix(st.LoanDecided ? 1 : 0); Mix(st.NegotiationDone ? 1 : 0); }
                    foreach (var a in d.Auction) { Mix(a.PlayerId); Mix(a.Bid); Mix(a.LeaderSeat); Mix(a.Closed ? 1 : 0); }
                }
                for (int s = 0; s < World.HumanSeats; s++) { Mix(_ready[s] ? 1 : 0); Mix(SetupDone[s] ? 1 : 0); Mix(Inbox[s].Count(m => m.Pending)); Mix(Inbox[s].Count(m => m.Answer == true)); }
                Mix(SetupComplete ? 1 : 0);
                return h;
            }
        }

        /// <summary>Taktik yuvası hamlesi: yuva seçimi (boş yuvaya etkin taktiğin kadrosu kopyalanır, aşinalık 0), stil (aşinalık yarıya iner), mentalite (aşinalık −10).</summary>
        private CommandResult TacticMove(int seat, TacticCommand c)
        {
            var club = World.GetHumanClub(seat);
            if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
            if (c.Slot < 0 || c.Slot >= club.Tactics.Length) return CommandResult.Fail("unknown tactic slot");
            var t = club.Tactics[c.Slot];
            switch (c.Op)
            {
                case TacticOp.Select:
                    if (t.Lineup == null && club.Lineup != null) { t.Lineup = new Sim.Lineup(); foreach (var kv in club.Lineup.Slots) t.Lineup.Slots[kv.Key] = kv.Value; }
                    club.ActiveTactic = c.Slot;
                    break;
                case TacticOp.SetStyle:
                    if (!Sim.Tactic.TryParseStyle(c.Style, out var st)) return CommandResult.Fail("unknown style");
                    if (t.Style != st) { t.Style = st; t.Familiarity *= Sim.Tactic.StyleChangeFactor; }
                    break;
                case TacticOp.SetMentality:
                    if (!Sim.Tactic.TryParseMentality(c.Mentality, out var m)) return CommandResult.Fail("unknown mentality");
                    if (t.Mentality != m) { t.Mentality = m; t.Familiarity = Math.Max(0, t.Familiarity - Sim.Tactic.MentalityChangePenalty); }
                    break;
            }
            GameLog.Event(World.Calendar.Today, $"taktik ({club.Name}): yuva {c.Slot + 1} {t.StyleName} / {t.MentalityName} / {t.Lineup?.FormationName ?? "-"}, aşinalık {t.Familiarity:0}{(club.ActiveTactic == c.Slot ? " (etkin)" : "")}");
            return CommandResult.Success();
        }

        /// <summary>Kadro/diziliş hamlesi (Tactics): kulübün Lineup'ı yoksa kurulur; Swap/MoveTo/Drop yalnızca kendi oyuncularıyla; yedekler yeniden numaralanır. Diziliş değişirse etkin taktiğin aşinalığı düşer.</summary>
        private CommandResult LineupMove(int seat, LineupCommand c)
        {
            var club = World.GetHumanClub(seat);
            if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
            if (club.PlayerIds.Count == 0) return CommandResult.Fail("Your squad is empty");
            if (club.Lineup == null) club.Lineup = Sim.Lineup.AutoPick(World, club);
            var lu = club.Lineup;
            string formationBefore = lu.FormationName;
            bool Mine(int id) => club.PlayerIds.Contains(id);
            switch (c.Op)
            {
                case LineupOp.AutoPick:
                    club.Lineup = Sim.Lineup.AutoPick(World, club, string.IsNullOrEmpty(c.Formation) ? (Sim.Lineup.Formations.Any(f => f.name == lu.FormationName) ? lu.FormationName : null) : c.Formation);
                    break;
                case LineupOp.SetFormation:
                    if (!Sim.Lineup.Formations.Any(f => f.name == c.Formation)) return CommandResult.Fail("unknown formation");
                    lu.SetFormation(World, club, c.Formation);
                    break;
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
            }
            if (club.Lineup.FormationName != formationBefore) club.Tactic.Familiarity = Math.Max(0, club.Tactic.Familiarity - Sim.Tactic.FormationChangePenalty);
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
                GameLog.Event(World.Calendar.Today, $"draft istek ({club?.Name}): − {who}{(wasPre ? " [ön seçim]" : st.Confirmed.Contains(playerId) ? " [önceki turdan onaylıydı]" : "")} → liste {st.Wish.Count}");
                return CommandResult.Success("removed");
            }
            if (st.Wish.Count >= c.DraftWishMax) return Refuse($"Your list is full ({c.DraftWishMax})");
            if (!DraftAvailable(playerId)) return Refuse(World.Draft.SoldPlayerIds.Contains(playerId) ? "sold at auction" : "already at a human club");
            if (st.Phase == DraftPhase.PrePicks)
            {
                if (st.PrePicks.Count >= c.DraftPrePicks) return Refuse($"You can pick at most {c.DraftPrePicks} players before your scouts report");
                st.Wish.Add(playerId); st.PrePicks.Add(playerId);
                GameLog.Event(World.Calendar.Today, $"draft istek ({club?.Name}): + {who} [ön seçim {st.PrePicks.Count}/{c.DraftPrePicks}] → liste {st.Wish.Count}");
                return CommandResult.Success("added (own pick)");
            }
            if (!st.IsOffered(playerId)) return Refuse("Only players on your scouting list can be added now (own picks were chosen in step 1)");
            st.Wish.Add(playerId);
            GameLog.Event(World.Calendar.Today, $"draft istek ({club?.Name}): + {who} → liste {st.Wish.Count}");
            return CommandResult.Success("added");
        }

        /// <summary>1. adım: ön seçimleri gönder → scout listesi üretilir (ön seçimler listeden çıkarılır, yerine aynı sınıftan başkası).</summary>
        private CommandResult DraftPicksSubmit(int seat)
        {
            var c = GameConfig.Current; var st = World.Draft.Seats[seat];
            if (!World.Draft.Active || st == null) return CommandResult.Fail("draft açık değil");
            if (st.Phase != DraftPhase.PrePicks) return CommandResult.Fail("ön seçim zaten gönderildi");
            var problem = DraftProblem(seat);
            if (problem != null) return CommandResult.Fail(problem);
            var club = World.GetHumanClub(seat);
            GameLog.Event(World.Calendar.Today, $"draft ön seçim ({club?.Name}): {st.PrePicks.Count} oyuncu, toplam {Money.Format(st.Wish.Sum(id => World.GetPlayer(id).Value))} → scout listesi üretiliyor");
            st.Phase = DraftPhase.Scouting;
            DraftGenerator.Generate(World, seat, World.Settings.Seed);
            Post(seat, InboxKind.Scout, "Draft: your scouting list is ready",
                $"Your scouts offer **{st.Offered.Count} players** (scouting budget {st.ScoutPct:0.#}%). Your {st.PrePicks.Count} own picks are already on your list" +
                (st.ReplacedInBandA > 0 ? $"; {st.ReplacedInBandA} of them would have been on the scouting list and were replaced by other players" : "") +
                $".\n\nComplete your list to **{c.DraftWishMin}–{c.DraftWishMax} players** from the scouting list only, with at least **{c.DraftMinGoalkeepers} goalkeepers**. Exceeding the transfer budget is allowed, but you will not be able to sign everyone.");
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
            if (World.Draft.AllSubmitted(SeatOccupied)) StartAuction();
            return CommandResult.Success();
        }

        /// <summary>Günlük: gönderilen istek listesi — özet (bant / bilgi / kaleci / bütçe) + tablo (her oyuncu: mevki, OVR, bant, kamu bilgisi, değer, maaş, kulüp, kaynak).</summary>
        private void LogWishList(int seat, DraftSeatState st, Club club)
        {
            var d = World.Draft;
            var list = st.Wish.Select(World.GetPlayer).Where(p => p != null).ToList();
            long fees = list.Sum(p => p.Value), wages = list.Sum(p => p.Wage);
            GameLog.Sub($"Koltuk {seat} {club?.Name} — istek listesi gönderildi (tur {d.ListRound})");
            GameLog.Line($"{list.Count} oyuncu: bant {DraftGenerator.BandSummary(list)}; kamu bilgisi {DraftGenerator.InfoSummary(World, list)}; kaleci {list.Count(p => p.IsGoalkeeper)}; " +
                         $"ön seçim {st.PrePicks.Count}, önceki turdan onaylı {list.Count(p => st.Confirmed.Contains(p.Id))}; Σ değer {Money.Format(fees)} + Σ maaş {Money.Format(wages)} = {Money.Format(fees + wages)} / kasa {Money.Format(club?.TransferBudget ?? 0)}" +
                         (fees + wages > (club?.TransferBudget ?? 0) ? $" (aşım {Money.Format(fees + wages - (club?.TransferBudget ?? 0))} — imzada seçilir)" : ""));
            GameLog.Table(new[] { "#", "Oyuncu", "Mev", "Yaş", "OVR", "Bant", "Bilgi", "Değer", "Maaş", "Kulüp", "Kaynak" },
                list.OrderByDescending(p => p.Value).Select((p, i) => new[]
                {
                    (i + 1).ToString(), p.Name, p.Position.ToString(), p.Age.ToString(), p.Ovr.ToString(), DraftGenerator.Band(p), Knowledge.PublicLabel(World, p),
                    Money.Format(p.Value), Money.Format(p.Wage), p.ClubId.HasValue ? World.GetClub(p.ClubId.Value)?.Name : "serbest",
                    st.PrePicks.Contains(p.Id) ? "ön seçim" : st.Confirmed.Contains(p.Id) ? $"onaylı (tur {d.ListRound - 1})" : "scout listesi"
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
                Post(s, InboxKind.Transfer, "Draft: auction ahead — contested players",
                    $"All lists are in. **{d.Auction.Count} players** appear on more than one list — **{mine} of them on yours**.\n\n" +
                    $"Before the bidding starts you can take a loan: up to **{Money.Format(LoanRemaining(s))}** more (your limit is {Money.Format(LoanLimit())} in total, {Money.Format(club.Loan)} taken so far). " +
                    $"The loan goes straight into your transfer budget. Interest is {GameConfig.Current.LoanInterestMonthlyPct:0.#}% per month on the amount borrowed, charged to your monthly expenses. Answer the loan question on the **Auction page** — the auction opens once every manager has answered.");
            }
            GameLog.Line("Açık artırma öncesi: kredi sorusu (herkes yanıtlayınca açılır)");
        }

        /// <summary>Kredi limiti (toplam, €): LoanMaxPct × başlangıç bütçesi.</summary>
        public long LoanLimit() => Money.RoundStep((long)Math.Round(GameConfig.Current.StartingBudget * GameConfig.Current.LoanMaxPct / 100.0));
        public long LoanRemaining(int seat) { var c = World.GetHumanClub(seat); return c == null ? 0 : Math.Max(0, LoanLimit() - c.Loan); }
        /// <summary>Aylık faiz (€): anapara × LoanInterestMonthlyPct — her ay başı kasadan düşer (ChargeLoanInterest).</summary>
        public static long LoanMonthlyInterest(Club club) => club == null ? 0 : (long)Math.Round(club.Loan * GameConfig.Current.LoanInterestMonthlyPct / 100.0);

        /// <summary>Açık artırma öncesi kredi kararı (0 = kredi yok). Kalan limit kadar; kasaya ve transfer bütçesine girer. Herkes yanıtlayınca açık artırma açılır.</summary>
        private CommandResult LoanDecide(int seat, long amount)
        {
            var d = World.Draft; var st = d.Seats[seat]; var club = World.GetHumanClub(seat);
            if (!d.Active || d.Stage != DraftStage.AuctionPrep || st == null || club == null) return CommandResult.Fail("the loan question is not open");
            if (st.LoanDecided) return CommandResult.Fail("you have already answered");
            if (amount < 0) return CommandResult.Fail("invalid amount");
            amount = Money.RoundStep(amount);
            if (amount > LoanRemaining(seat)) return CommandResult.Fail($"You can borrow at most {Money.Format(LoanRemaining(seat))} more (limit {Money.Format(LoanLimit())})");
            if (amount > 0) { club.Loan += amount; club.TransferBudget += amount; club.Balance += amount; }
            st.LoanDecided = true;
            GameLog.Event(World.Calendar.Today, $"kredi kararı ({club.Name}): {(amount > 0 ? Money.Format(amount) + " alındı" : "kredi yok")}; toplam kredi {Money.Format(club.Loan)}, kasa {Money.Format(club.TransferBudget)}");
            if (d.AllLoansDecided(SeatOccupied)) OpenAuction();
            return CommandResult.Success(amount > 0 ? $"Loan of {Money.Format(amount)} added to your transfer budget ({Money.Format(club.TransferBudget)}); interest {Money.Format(LoanMonthlyInterest(club))} per month." : "No loan.");
        }

        /// <summary>
        /// Kredi (oyunun her anında, FINANCES sayfasından): Take → kalan limit kadar (limit toplam LoanMaxPct × başlangıç bütçesi), kasaya ve transfer bütçesine girer;
        /// Repay → anapara kadar ve kasadaki para kadar, kasadan düşer. Faiz her ay başı anapara × LoanInterestMonthlyPct kasadan düşer (ChargeLoanInterest).
        /// </summary>
        private CommandResult LoanMove(int seat, LoanOp op, long amount)
        {
            var club = World.GetHumanClub(seat);
            if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
            if (!club.Budget.Allocated) return CommandResult.Fail("set the budget first");
            amount = Money.RoundStep(amount);
            if (amount <= 0) return CommandResult.Fail("Enter an amount");
            if (op == LoanOp.Take)
            {
                if (amount > LoanRemaining(seat)) return CommandResult.Fail($"You can borrow at most {Money.Format(LoanRemaining(seat))} more (limit {Money.Format(LoanLimit())}, {Money.Format(club.Loan)} taken)");
                club.Loan += amount; club.TransferBudget += amount; club.Balance += amount;
                GameLog.Event(World.Calendar.Today, $"kredi alındı ({club.Name}): {Money.Format(amount)}; toplam kredi {Money.Format(club.Loan)}, kasa {Money.Format(club.TransferBudget)}");
                return CommandResult.Success($"Loan of {Money.Format(amount)} added to your transfer budget ({Money.Format(club.TransferBudget)}); interest {Money.Format(LoanMonthlyInterest(club))} per month.");
            }
            if (amount > club.Loan) return CommandResult.Fail($"You owe {Money.Format(club.Loan)}");
            if (amount > club.TransferBudget) return CommandResult.Fail($"Not enough money in the transfer budget ({Money.Format(club.TransferBudget)})");
            club.Loan -= amount; club.TransferBudget -= amount; club.Balance -= amount;
            GameLog.Event(World.Calendar.Today, $"kredi ödendi ({club.Name}): {Money.Format(amount)}; kalan kredi {Money.Format(club.Loan)}, kasa {Money.Format(club.TransferBudget)}");
            return CommandResult.Success(club.Loan == 0 ? "Loan repaid in full." : $"Repaid {Money.Format(amount)}; {Money.Format(club.Loan)} outstanding (interest {Money.Format(LoanMonthlyInterest(club))} per month).");
        }

        /// <summary>Avrupa kupalarında tur geçişi (maçlar oynandıkça; maç motoru gelince işler): lig evresi bitti → play-off, tur bitti → sonraki tur, final → şampiyon.</summary>
        private void AdvanceEuroCompetitions()
        {
            AdvanceFaCup();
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
                        if (comp.Stage == EuroStage.Finished) Post(s, InboxKind.Calendar, $"{comp.Name}: {World.GetClub(comp.WinnerId ?? 0)?.Name} are champions", comp.WinnerId == hc.Id ? "**Congratulations — the trophy is yours!**" : "The final has been played.");
                        else if (stage != null)
                        {
                            var tie = stage.Ties.FirstOrDefault(t => t.HighId == hc.Id || t.LowId == hc.Id);
                            if (tie != null) { int opp = tie.HighId == hc.Id ? tie.LowId : tie.HighId; Post(s, InboxKind.Calendar, $"{comp.Name} — {stage.Name}: v {World.GetClub(opp)?.Name}", $"First leg **{tie.First.Date:d MMM}** ({(tie.First.HomeClubId == hc.Id ? "home" : "away")}){(tie.Second != null ? $", second leg **{tie.Second.Date:d MMM}**" : "")}."); }
                            else if (comp.Stage == EuroStage.Playoffs) Post(s, InboxKind.Calendar, $"{comp.Name}: league phase over", comp.RankOf(hc.Id) <= 8 ? $"You finished **{comp.RankOf(hc.Id)}th** — straight into the round of 16." : $"You finished **{comp.RankOf(hc.Id)}th** and are out of Europe.");
                            else Post(s, InboxKind.Calendar, $"{comp.Name} — {stage.Name}", "You are no longer in the competition.");
                        }
                    }
                }
            }
        }

        /// <summary>Kulübün o gün (sezon başından gün sayısı) maçı var mı — lig, Avrupa ya da FA Cup.</summary>
        public bool IsMatchDay(int clubId, int dayIndex)
        {
            var date = World.Settings.SeasonStart.Date.AddDays(dayIndex);
            return World.MatchesOf(clubId).Any(m => m.Date.Date == date);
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
                    if (cup.Stage == CupStage.Finished) { Post(s, InboxKind.Calendar, $"{cup.Name}: {World.GetClub(cup.WinnerId ?? 0)?.Name} lift the trophy", cup.WinnerId == hc.Id ? "**Congratulations — the cup is yours**, and with it a place in next season's Europa League!" : "The final has been played."); continue; }
                    var rd = cup.CurrentRound; var tie = rd.Ties.FirstOrDefault(t => t.HighId == hc.Id || t.LowId == hc.Id);
                    if (tie != null) { bool home = tie.LowId == hc.Id; int opp = home ? tie.HighId : tie.LowId; Post(s, InboxKind.Calendar, $"{cup.Name} {rd.Name.ToLowerInvariant()} draw: {(home ? "v" : "at")} {World.GetClub(opp)?.Name}", $"**{World.GetClub(tie.LowId)?.Name} v {World.GetClub(tie.HighId)?.Name}** on **{tie.First.Date:d MMMM}**{(tie.Second != null ? $", second leg {tie.Second.Date:d MMMM}" : "")}."); }
                    else { var ko = cup.KnockedOut(hc.Id); if (ko != null && ko.Value.round == cup.Rounds[cup.Rounds.Count - 2]) Post(s, InboxKind.Calendar, $"{cup.Name}: out in the {ko.Value.round.Name.ToLowerInvariant()}", $"Knocked out by **{World.GetClub(ko.Value.tie.WinnerId.Value)?.Name}** ({ko.Value.tie.Aggregate}{(ko.Value.tie.PenaltyWinnerId.HasValue ? ", on penalties" : "")})."); }
                }
            }
        }

        /// <summary>Her ay başı (ayın 1'i): kredisi olan her insan kulübünden aylık faiz kasadan (transfer bütçesi + bakiye) düşer, gelen kutusuna yazılır. Kasa eksiye düşebilir (borç).</summary>
        private void ChargeLoanInterest()
        {
            if (World.Calendar.Today.Day != 1) return;
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                var club = World.GetHumanClub(s); if (club == null || club.Loan <= 0) continue;
                long interest = LoanMonthlyInterest(club); if (interest <= 0) continue;
                club.TransferBudget -= interest; club.Balance -= interest;
                GameLog.Event(World.Calendar.Today, $"kredi faizi ({club.Name}): {Money.Format(interest)} (anapara {Money.Format(club.Loan)}, aylık %{GameConfig.Current.LoanInterestMonthlyPct:0.##}); kasa {Money.Format(club.TransferBudget)}");
                Post(s, InboxKind.Board, "Loan interest", $"**{Money.Format(interest)}** interest was paid on your loan of {Money.Format(club.Loan)} ({GameConfig.Current.LoanInterestMonthlyPct:0.##}% per month).\n\nTransfer budget: **{Money.Format(club.TransferBudget)}**. You can repay the loan on the Finances page.");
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
                Post(s, InboxKind.Transfer, "Draft: auction for contested players",
                    $"All lists are in. **{d.Auction.Count} players** appear on more than one list — **{mine} of them on yours**. They are auctioned one by one, most valuable first: the managers involved bid in turn; on your turn you either raise (at least {GameConfig.Current.AuctionMinRaisePct:0.#}% of the player's value; the first bid is the market value) or pass — **passing is final**.\n\n" +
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
            GameLog.Event(World.Calendar.Today, $"açık artırma {k + 1}/{d.Auction.Count}: {World.GetPlayer(a.PlayerId).Name} (değer {Money.Format(World.GetPlayer(a.PlayerId).Value)}), ilk söz koltuk {d.AuctionTurnSeat}");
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
            }
            else
            {
                long min = a.MinBid(p.Value);
                if (cmd.Amount < min) return CommandResult.Fail($"Bid must be at least {Money.Format(min)}");
                if (cmd.Amount + p.Wage > club.TransferBudget) return CommandResult.Fail($"Bid + first-year wage ({Money.Format(cmd.Amount + p.Wage)}) exceeds your transfer budget {Money.Format(club.TransferBudget)}");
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
                var from = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value) : null;
                World.MovePlayer(p, club);
                club.TransferBudget -= a.Bid; club.Balance -= a.Bid;
                club.KnownPlayerIds.Add(p.Id);
                p.ContractUntil = World.Calendar.Today.Year + GameConfig.Current.DraftContractDefaultYears;   // açık artırmada yıl seçimi yok: varsayılan süre
                d.SoldPlayerIds.Add(p.Id);   // sonraki liste turunda eklenemez
                d.Transfers.Add(new DraftTransfer { PlayerId = p.Id, FromClubId = from?.Id, Seat = a.LeaderSeat, Fee = a.Bid, Auction = true });
                GameLog.Event(World.Calendar.Today, $"açık artırma SATIŞ: {p.Name} → {club.Name} {Money.Format(a.Bid)} (değer {Money.Format(p.Value)}; {from?.Name ?? "serbest"}'ten; {a.History.Count} teklif)");
                foreach (int s in a.Bidders)
                    Post(s, InboxKind.Transfer, s == a.LeaderSeat ? $"Auction won: {p.Name}" : $"Auction lost: {p.Name}",
                        s == a.LeaderSeat ? $"**{p.Name}** joins {club.Name} for **{Money.Format(a.Bid)}** (value {Money.Format(p.Value)}).\n\nTransfer budget now **{Money.Format(club.TransferBudget)}**."
                                          : $"**{p.Name}** goes to {club.Name} for **{Money.Format(a.Bid)}**.");
            }
            else
            {
                GameLog.Event(World.Calendar.Today, $"açık artırma VAZGEÇİLDİ (kimse teklif vermedi): {p.Name} → listelerden çıktı");
                foreach (int s in a.Bidders) Post(s, InboxKind.Transfer, $"Auction: {p.Name} dropped", $"Nobody bid for **{p.Name}**; he is removed from every list.");
            }
            for (int s = 0; s < World.HumanSeats; s++) d.Seats[s]?.Wish.Remove(p.Id);   // satıldı ya da vazgeçildi: istek listelerinden çık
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
                Post(s, InboxKind.Transfer, "Draft: auction finished",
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
                    Post(s, InboxKind.Transfer, "Draft: sign your players",
                        $"**{st.Wish.Count} players** remain on your list, none of them wanted by another manager. No haggling: each club has named its price and each agent his wage — take it or leave it. " +
                        $"Remove anyone you no longer want, pick a contract length for each signing (players accept any length), and submit when at least **{need}** are selected and the total (fees + first-year wages) fits your transfer budget of **{Money.Format(club.TransferBudget)}**.\n\n" +
                        $"Right now everyone is selected: {Money.Format(fees)} in fees + {Money.Format(wages)} in wages = **{Money.Format(fees + wages)}**.");
                    GameLog.Line($"Koltuk {s} {club?.Name}: {st.Wish.Count} oyuncu imzaya hazır, toplam {Money.Format(fees + wages)} / kasa {Money.Format(club?.TransferBudget ?? 0)}, en az {need}");
                }
                if (d.AllNegotiationsDone(SeatOccupied)) FinishDraft();
                return;
            }
            GameLog.Section("Kuruluş draft'ı — pazarlık");
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s] || d.Seats[s] == null) continue;
                var st = d.Seats[s];
                st.NegotiationDone = st.Wish.Count == 0;   // listesi boş kalan menajerin pazarlığı yoktur
                Post(s, InboxKind.Transfer, "Draft: negotiations",
                    $"**{st.Wish.Count} players** remain on your list, none of them wanted by another manager. Make offers — a fee to the club and an annual wage to the player. " +
                    "The club and the player's agent state their opening terms up front (a price and a wage): meet them and the deal is done at once; offer less and they counter — both mostly dig in, give a little ground now and then, and never stray far from their opening figures — or, with some luck, they accept anyway.\n\n" +
                    "The club never walks away — it simply repeats its price until you meet it. The player's agent is different: **watch his patience bar**, lowball wages and stubborn haggling drain it fast, and at zero he walks away for good; from the second round on, an insulting wage ends the talks at once. Your first offer never ends the talks, whatever it is — but a bad one leaves the agent on a very short fuse. " +
                    "Sign as many as you like, then press **FINISH NEGOTIATIONS**.");
                GameLog.Line($"Koltuk {s} {World.GetHumanClub(s)?.Name}: {st.Wish.Count} oyuncu ile pazarlık");
            }
            if (d.AllNegotiationsDone(SeatOccupied)) FinishDraft();
        }

        /// <summary>Gizli beklentiler (oyuncu + kulüp + seed ile deterministik): bonservis, maaş, sabır.</summary>
        private Negotiation OpenNegotiation(int seat, Player p)
        {
            var c = GameConfig.Current;
            var rng = new Random(unchecked(World.Settings.Seed * 31 + p.Id * 17 + seat * 7919 + 101));
            double feePct = c.NegFeeAskMinPct + rng.NextDouble() * (c.NegFeeAskMaxPct - c.NegFeeAskMinPct);
            double wagePct = c.NegWageAskMinPct + rng.NextDouble() * (c.NegWageAskMaxPct - c.NegWageAskMinPct);
            var n = new Negotiation
            {
                PlayerId = p.Id,
                FeeAsk = Money.RoundFee((long)Math.Round(p.Value * feePct / 100.0)),
                WageAsk = Rating.WageModel.Round((long)Math.Round(p.Wage * wagePct / 100.0)),
                Patience = rng.Next(c.NegPatienceMin, c.NegPatienceMax + 1),
            };
            n.OpenWageAsk = n.WageAsk; n.OpenFeeAsk = n.FeeAsk;   // yumuşama tabanları açılışa bağlı (Neg*FloorPct)
            // Diretme olasılığı ve taban bu pazarlığa özgü: 70 ± 5 / 90 ± 5 (karar: "tam %70 olmasın, hep bir sapma olsun; kulüpte de benzer")
            n.PlayerHoldPct = c.NegPlayerHoldPct + (rng.NextDouble() * 2 - 1) * c.NegHoldSpreadPct;
            n.ClubHoldPct = c.NegClubHoldPct + (rng.NextDouble() * 2 - 1) * c.NegHoldSpreadPct;
            n.PlayerFloorPct = c.NegPlayerFloorPct + (rng.NextDouble() * 2 - 1) * c.NegFloorSpreadPct;
            n.ClubFloorPct = c.NegClubFloorPct + (rng.NextDouble() * 2 - 1) * c.NegFloorSpreadPct;
            // Açılış şartları GÖRÜNÜR: kulüp fiyatını, oyuncunun menajeri maaşını masaya koyar (karşı teklif gibi; USE COUNTER ile alınır).
            // Gizli kalan: ne kadar aşağı inecekleri (yumuşama, diretme, şanslı kabul) ve sabır türü. Şartı karşılayan teklif o tarafça hep kabul edilir.
            string who = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).Name : "The player's agent"; string sur = Surname(p.Name);
            string ask = Money.Format(n.FeeAsk), askW = Money.Format(n.WageAsk);
            n.CounterFee = n.FeeAsk; n.CounterWage = n.WageAsk;
            n.ClubLine = $"asking {ask}"; n.PlayerLine = $"wants {askW} p/a";
            n.LastResponse = Pick(p.Id + seat, $"{who} names its price for {sur}: {ask}. His agent wants {askW} p/a. Meet it — or try your luck below.",
                                              $"Opening terms: {who} wants {ask} for {sur}; the agent asks {askW} a year. Everything below that is a gamble.",
                                              $"{who} puts {ask} on the table for {sur}, and his agent adds {askW} p/a. Pay it, or haggle at your own risk.");
            return n;
        }

        public Negotiation GetNegotiation(int seat, int playerId)
        {
            var st = World.Draft.Seats[seat]; if (st == null) return null;
            if (!st.Negotiations.TryGetValue(playerId, out var n)) { var p = World.GetPlayer(playerId); if (p == null) return null; st.Negotiations[playerId] = n = OpenNegotiation(seat, p); }
            return n;
        }

        private CommandResult NegotiateOffer(int seat, NegotiateOfferCommand cmd)
        {
            var d = World.Draft; var st = d.Seats[seat]; var club = World.GetHumanClub(seat); var c = GameConfig.Current;
            if (!d.Active || d.Stage != DraftStage.Negotiation) return CommandResult.Fail("negotiations are not open");
            if (st == null || st.NegotiationDone) return CommandResult.Fail("you have finished negotiating");
            if (!st.InWish(cmd.PlayerId)) return CommandResult.Fail("player is not on your list");
            var p = World.GetPlayer(cmd.PlayerId);
            if (p.ClubId.HasValue && World.GetClub(p.ClubId.Value).IsHuman) return CommandResult.Fail("already at a human club");
            var n = GetNegotiation(seat, cmd.PlayerId);
            if (n.Status != NegotiationStatus.Open) return CommandResult.Fail("talks are over with this player");
            if (cmd.Fee < 0 || cmd.Wage < 0) return CommandResult.Fail("invalid offer");
            if (cmd.Fee + cmd.Wage > club.TransferBudget) return CommandResult.Fail($"Fee + first-year wage ({Money.Format(cmd.Fee + cmd.Wage)}) exceeds your transfer budget {Money.Format(club.TransferBudget)}");
            long prevFee = n.LastFee, prevWage = n.LastWage;
            n.Round++; n.LastFee = cmd.Fee; n.LastWage = cmd.Wage;
            string who = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).Name : "the player's agent";
            string sur = Surname(p.Name); string fee = Money.Format(cmd.Fee), wage = Money.Format(cmd.Wage);
            int pick = p.Id * 7 + n.Round * 3 + seat;                       // cümle çeşidi (deterministik)
            var rng = new Random(unchecked(World.Settings.Seed * 31 + p.Id * 17 + seat * 7919 + n.Round * 131 + 7));
            double insult = c.NegInsultPct / 100.0;
            // SABIR yalnızca oyuncu (menajeri) tarafında: kulüp hiç kalkmaz — istemediği teklifi reddeder, kendi fiyatını tekrar söyler (diretir ya da biraz yumuşar).
            // Absürt MAAŞ (menajerin beklentisinin %NegInsultPct altı) → menajer masadan kalkar, dönmemek üzere — İLK TUR HARİÇ: ilk teklif ne olursa olsun
            // menajer masada kalır (sabrı sert düşer, beklentisi yumuşamaz, şanslı kabul yok). Absürt bonservis → kulüp bu tur yumuşamaz, fiyatını tekrarlar.
            bool insultFee = cmd.Fee < n.FeeAsk * insult, insultWage = cmd.Wage < n.WageAsk * insult;
            if (insultWage && n.Round > 1)
            {
                n.Status = NegotiationStatus.WalkedAway; n.Mood = 0; n.CounterFee = 0; n.CounterWage = 0;
                n.ClubAgreed = cmd.Fee >= n.FeeAsk; n.PlayerAgreed = false;
                n.ClubLine = n.ClubAgreed ? $"was fine with {fee}" : $"wanted {Money.Format(n.FeeAsk)}";
                n.PlayerLine = "agent slammed the door";
                n.LastResponse = Pick(pick, $"{sur}'s agent slams the door on {wage} p/a. He will never talk to you again.",
                                            $"\"{wage} a year? Don't waste my time.\" {sur}'s agent is gone — for good.",
                                            $"{sur}'s agent tears up your {wage} p/a offer. There will be no second meeting.");
                st.Wish.Remove(p.Id); club.RefusedPlayerIds.Add(p.Id);
                GameLog.Event(World.Calendar.Today, $"pazarlık ({club.Name} → {p.Name}) tur {n.Round}: absürt maaş {wage} (beklenti {Money.Format(n.WageAsk)}) → menajer masadan kalktı");
                return CommandResult.Success(n.LastResponse);
            }
            // Kabul: beklentiyi karşılayan taraf kabul eder; altındaysa küçük bir şansla yine de (beklentiye yakınlıkla orantılı) — kabul eden tarafın beklentisi teklife iner
            bool luckyClub = false, luckyPlayer = false;
            n.ClubAgreed = cmd.Fee >= n.FeeAsk;
            if (!n.ClubAgreed && !insultFee && rng.NextDouble() < c.NegLuckPct / 100.0 * (1 - Gap(cmd.Fee, n.FeeAsk, insult))) { n.ClubAgreed = luckyClub = true; }
            if (n.ClubAgreed) n.FeeAsk = Math.Min(n.FeeAsk, cmd.Fee);
            n.PlayerAgreed = cmd.Wage >= n.WageAsk;
            if (!n.PlayerAgreed && !insultWage && rng.NextDouble() < c.NegLuckPct / 100.0 * (1 - Gap(cmd.Wage, n.WageAsk, insult))) { n.PlayerAgreed = luckyPlayer = true; }
            if (n.PlayerAgreed) n.WageAsk = Math.Min(n.WageAsk, cmd.Wage);
            n.ClubLine = n.ClubAgreed ? (luckyClub ? $"takes {fee} — under their price!" : $"accepts {fee} ✓") : "";
            n.PlayerLine = n.PlayerAgreed ? (luckyPlayer ? $"settles for {wage} p/a — a bargain!" : $"happy with {wage} p/a ✓") : "";
            if (n.ClubAgreed && n.PlayerAgreed)
            {
                n.Status = NegotiationStatus.Agreed; n.CounterFee = 0; n.CounterWage = 0;
                var from = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value) : null;
                World.MovePlayer(p, club);
                p.Wage = cmd.Wage;                                   // anlaşılan maaş sözleşmeye yazılır
                club.TransferBudget -= cmd.Fee; club.Balance -= cmd.Fee;
                club.KnownPlayerIds.Add(p.Id);
                st.Wish.Remove(p.Id);
                d.Transfers.Add(new DraftTransfer { PlayerId = p.Id, FromClubId = from?.Id, Seat = seat, Fee = cmd.Fee, Auction = false });
                n.LastResponse = luckyClub || luckyPlayer
                    ? Pick(pick, $"They blinked first! {p.Name} signs for {fee} on {wage} p/a — below what they were holding out for.",
                                 $"A bargain: {p.Name} is yours for {fee} + {wage} p/a, under their asking price.",
                                 $"Surprise handshake — {p.Name} joins for {fee} on {wage} p/a, cheaper than they wanted.")
                    : Pick(pick, $"DEAL! {p.Name} signs for {fee} on {wage} p/a.",
                                 $"Handshakes all round — {p.Name} joins for {fee}, {wage} p/a.",
                                 $"Pens out: {p.Name} is yours for {fee} + {wage} p/a.",
                                 $"Welcome aboard, {sur}! {fee} to {from?.Name ?? "the agent"}, {wage} a year to the player.");
                GameLog.Event(World.Calendar.Today, $"pazarlık ANLAŞMA ({club.Name} ← {p.Name}) tur {n.Round}: {fee} + {wage}/yıl (beklenti {Money.Format(n.FeeAsk)}/{Money.Format(n.WageAsk)}; {from?.Name ?? "serbest"}{(luckyClub || luckyPlayer ? "; şanslı kabul" : "")})");
                return CommandResult.Success(n.LastResponse);
            }
            // Sabır puanı yalnızca maaş tarafında düşer: temel 100/Patience; maaş beklentiden uzaksa (absürt eşiğine doğru) 2 kata kadar; iyileşmeyen maaş (ısrar) ek ceza.
            // Maaş anlaşıldıysa sabır düşmez — kulüple istediğin kadar pazarlık edebilirsin.
            int drain = 0; bool insist = false;
            if (!n.PlayerAgreed)
            {
                double gap = Gap(cmd.Wage, n.WageAsk, insult);
                insist = n.Round > 1 && cmd.Wage <= prevWage;
                drain = (int)Math.Round(100.0 / Math.Max(1, n.Patience) * (1 + gap) * (insist ? 1 + c.NegInsistPenaltyPct / 100.0 : 1));
                n.Mood -= drain;
                if (n.Round == 1 && n.Mood < c.NegFirstRoundMoodMin) n.Mood = c.NegFirstRoundMoodMin;   // ilk teklif ne olursa olsun masadan kalkmaz (ama sabrı azalmış olur)
                if (n.Mood <= 0)
                {
                    n.Mood = 0; n.Status = NegotiationStatus.WalkedAway; n.CounterFee = 0; n.CounterWage = 0;
                    if (!n.ClubAgreed) n.ClubLine = $"wanted {Money.Format(n.FeeAsk)}";
                    n.PlayerLine = "agent walked out";
                    n.LastResponse = Pick(pick, $"{sur}'s agent has had enough — {n.Round} rounds of haggling over the wage and he is gone for good.",
                                                $"{sur}'s agent stands up mid-sentence: \"We're done here.\" He will not be back.",
                                                $"Too much haggling. {sur}'s agent walks out and blocks your number.");
                    st.Wish.Remove(p.Id); club.RefusedPlayerIds.Add(p.Id);
                    GameLog.Event(World.Calendar.Today, $"pazarlık ({club.Name} → {p.Name}) tur {n.Round}: menajerin sabrı bitti (−{drain}) → masadan kalktı");
                    return CommandResult.Success(n.LastResponse);
                }
            }
            // Karşı teklif — İKİ TARAF DA DİRETİR (karar: düşük teklife "ortada buluşmak" için inmez): reddettiği turda o pazarlığa özgü olasılıkla (~%70 ± 5)
            // aynı rakamı tekrarlar, kalanında NegSoftenPct yumuşar — ve hiçbir zaman açılış beklentisinin tabanının (~%90 ± 5) altına inmez.
            // Absürt bonservise kulüp, absürt maaşa (1. tur) menajer yumuşamaz.
            // Yumuşama en az bir adım (bonservis €0,5M, maaş 10K/50K) — yuvarlama %2'yi yutmasın (€12,5M altı bonserviste yutuyordu: kulüp hiç kıpırdamıyordu).
            // Tabana gelen taraf "final" der (artık inmez; diretme çekilişine bakılmaz).
            double soft = 1 - c.NegSoftenPct / 100.0, softClub = 1 - c.NegClubSoftenPct / 100.0; bool held = false, heldClub = false, clubFinal = false, playerFinal = false;
            if (!n.ClubAgreed && !insultFee)
            {
                long floorF = Money.RoundFee((long)Math.Round((n.OpenFeeAsk > 0 ? n.OpenFeeAsk : n.FeeAsk) * n.ClubFloorPct / 100.0));
                clubFinal = n.FeeAsk <= floorF;
                heldClub = !clubFinal && rng.NextDouble() < n.ClubHoldPct / 100.0;
                if (!clubFinal && !heldClub)
                {
                    long target = Money.RoundFee((long)Math.Round(n.FeeAsk * softClub));
                    if (target >= n.FeeAsk) target = n.FeeAsk - Money.FeeStep(n.FeeAsk);
                    n.FeeAsk = Math.Max(floorF, target);
                }
            }
            if (!n.PlayerAgreed && !insultWage)
            {
                long floorW = Rating.WageModel.Round((long)Math.Round((n.OpenWageAsk > 0 ? n.OpenWageAsk : n.WageAsk) * n.PlayerFloorPct / 100.0));
                playerFinal = n.WageAsk <= floorW;
                held = !playerFinal && rng.NextDouble() < n.PlayerHoldPct / 100.0;
                if (!playerFinal && !held)
                {
                    long target = Rating.WageModel.Round((long)Math.Round(n.WageAsk * soft));
                    if (target >= n.WageAsk) target = n.WageAsk - (n.WageAsk <= 1_000_000 ? 10_000 : 50_000);
                    n.WageAsk = Math.Max(floorW, target);
                }
            }
            // Karşı teklif teklifin üstünde olmalı (yumuşama teklifin altına inerse bir adım üstü istenir)
            if (!n.ClubAgreed && n.FeeAsk <= cmd.Fee) n.FeeAsk = Money.RoundFee(cmd.Fee + Money.FeeStep(cmd.Fee));
            if (!n.PlayerAgreed && n.WageAsk <= cmd.Wage) n.WageAsk = Rating.WageModel.Round(cmd.Wage + Math.Max(10_000, cmd.Wage / 50));
            n.CounterFee = n.ClubAgreed ? 0 : n.FeeAsk; n.CounterWage = n.PlayerAgreed ? 0 : n.WageAsk;
            string ask = Money.Format(n.CounterFee), askW = Money.Format(n.CounterWage);
            if (!n.ClubAgreed) n.ClubLine = insultFee ? $"won't even discuss {fee} — {ask}" : clubFinal ? $"final price — {ask}" : heldClub && n.Round > 1 ? $"won't budge — {ask}" : $"wants {ask}";
            if (!n.PlayerAgreed) n.PlayerLine = insultWage ? $"won't even discuss {wage} — {askW}" : playerFinal ? $"final — {askW} p/a" : held && n.Round > 1 ? $"won't budge — {askW} p/a" : $"asks {askW} p/a";
            string mood = n.PlayerAgreed ? "" : insultWage ? $" {sur}'s agent is furious about {wage} p/a — one more offer like that and he is gone." : n.MoodLevel == 0 ? " The agent's patience is wearing thin." : insist ? " The agent is not impressed by the same wage again." : playerFinal ? " That is the agent's final figure." : held && n.Round > 1 ? " The agent is not moving an inch." : "";
            if (!n.ClubAgreed && !n.PlayerAgreed)
                n.LastResponse = Pick(pick, $"{who} wants {ask} for {sur}, and his agent asks {askW} p/a.",
                                            $"Two problems: {who} says {ask}, {sur}'s agent says {askW} p/a.",
                                            $"Not yet. {who} holds out for {ask}; {sur} wants {askW} a year.") + mood;
            else if (!n.ClubAgreed)
                n.LastResponse = insultFee
                    ? Pick(pick, $"{who} doesn't even reply to {fee}. The price for {sur} stays {ask}; the player is on board.",
                                 $"\"{fee}? No.\" {who} repeats its price: {ask}. The wage is agreed.",
                                 $"{who} shrugs off {fee} — {ask}, take it or leave it. {sur} himself is happy.")
                    : Pick(pick, $"{who} won't let {sur} go for {fee} — they want {ask}. The player is on board.",
                                 $"{who}'s board shakes its head at {fee}. Their number is {ask}; {sur} himself is happy.",
                                 $"\"Come back with {ask},\" says {who}. The wage is agreed.");
            else
                n.LastResponse = Pick(pick, $"{who} accepts {fee}, but {sur}'s agent wants {askW} p/a before he signs.",
                                            $"Fee done. {sur} likes the project, not the money — {askW} p/a and it's a deal.",
                                            $"{who} is satisfied; the agent scribbles {askW} p/a on a napkin and slides it over.") + mood;
            GameLog.Event(World.Calendar.Today, $"pazarlık ({club.Name} → {p.Name}) tur {n.Round}: {fee}/{wage} → karşı {ask}/{askW}; sabır {n.Mood}{(drain > 0 ? $" (−{drain}{(insist ? ", ısrar" : "")})" : "")}{(insultFee ? "; absürt bonservis, kulüp yumuşamadı" : n.ClubAgreed ? "" : clubFinal ? "; kulüp tabanda (final)" : heldClub ? "; kulüp diretti" : "; kulüp yumuşadı")}{(insultWage ? "; absürt maaş, ilk tur — menajer masada kaldı" : n.PlayerAgreed ? "" : playerFinal ? "; menajer tabanda (final)" : held ? "; menajer diretti" : "; menajer yumuşadı")}");
            return CommandResult.Success(n.LastResponse);
        }

        /// <summary>Teklifin beklentiden uzaklığı: 0 = beklentide, 1 = absürt eşiğinde (arası doğrusal).</summary>
        private static double Gap(long offer, long ask, double insult)
        {
            double lo = ask * insult; if (ask <= lo || offer >= ask) return 0; if (offer <= lo) return 1;
            return (ask - offer) / (ask - lo);
        }
        private static string Surname(string name) { int i = name.LastIndexOf(' '); return i < 0 ? name : name.Substring(i + 1); }
        private static string Pick(int k, params string[] opts) => opts[((k % opts.Length) + opts.Length) % opts.Length];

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
            if (d.AllNegotiationsDone(SeatOccupied)) FinishDraft();
            return CommandResult.Success();
        }

        // ---- Doğrudan imza (DraftDirectSigning): listede kalanlar açılış şartlarıyla, sözleşme yılı menajerden, tek SUBMIT ----
        /// <summary>Oyuncunun imza şartları: kulübün açılış fiyatı + menajerin açılış maaşı (pazarlıktaki "THEIR TERMS" ile aynı; deterministik).</summary>
        public (long fee, long wage) SigningTerms(int seat, int playerId)
        {
            var n = GetNegotiation(seat, playerId);
            return n == null ? (0, 0) : (n.OpenFeeAsk > 0 ? n.OpenFeeAsk : n.FeeAsk, n.OpenWageAsk > 0 ? n.OpenWageAsk : n.WageAsk);
        }

        /// <summary>Seçilenlerin toplam bonservisi ve ilk yıl maaşı.</summary>
        public (long fees, long wages) SigningTotals(int seat)
        {
            var st = World.Draft.Seats[seat]; if (st == null) return (0, 0);
            long fees = 0, wages = 0;
            foreach (var id in st.Wish) { if (!st.Picks.Contains(id)) continue; var (f, w) = SigningTerms(seat, id); fees += f; wages += w; }
            return (fees, wages);
        }

        /// <summary>Kaç oyuncu seçilmeli: kadro DraftSignMin'e ulaşsın (açık artırma kazançları dahil); liste yetmiyorsa listenin tamamı; bütçe yetmiyorsa
        /// en ucuzdan başlayarak kasaya sığan en çok oyuncu sayısı (liste evresinde bütçe aşımı serbest — menajer burada kimi imzalayacağını seçer, kilitlenmesin).</summary>
        public int SigningNeed(int seat)
        {
            var st = World.Draft.Seats[seat]; var club = World.GetHumanClub(seat); if (st == null || club == null) return 0;
            int need = Math.Max(0, Math.Min(GameConfig.Current.DraftSignMin - club.PlayerIds.Count, st.Wish.Count));
            long cash = club.TransferBudget; int affordable = 0;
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
            if (picked < need) list.Add($"Sign at least {need} players to reach a squad of {c.DraftSignMin}: {picked}/{need}");
            int gkHave = World.PlayersOf(club).Count(p => p.IsGoalkeeper), gkPicked = st.Wish.Where(st.Picks.Contains).Count(id => World.GetPlayer(id).IsGoalkeeper);
            int gkAvail = gkHave + st.Wish.Count(id => World.GetPlayer(id).IsGoalkeeper);
            int gkNeed = Math.Min(c.DraftMinGoalkeepers, gkAvail);
            if (gkHave + gkPicked < gkNeed) list.Add($"Keep at least {gkNeed} goalkeepers: {gkHave + gkPicked}/{gkNeed}");
            var (fees, wages) = SigningTotals(seat);
            if (fees + wages > club.TransferBudget) list.Add($"Over budget by {Money.Format(fees + wages - club.TransferBudget)}: fees {Money.Format(fees)} + first-year wages {Money.Format(wages)} = {Money.Format(fees + wages)} of {Money.Format(club.TransferBudget)}");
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
                var from = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value) : null;
                World.MovePlayer(p, club);
                p.Wage = wage; p.ContractUntil = World.Calendar.Today.Year + years;
                club.TransferBudget -= fee; club.Balance -= fee; club.KnownPlayerIds.Add(p.Id);
                n.Status = NegotiationStatus.Agreed; n.Round = 1; n.LastFee = fee; n.LastWage = wage; n.CounterFee = 0; n.CounterWage = 0; n.ClubAgreed = true; n.PlayerAgreed = true;
                n.LastResponse = $"Signed at the asking terms: {Money.Format(fee)} + {Money.Format(wage)} p/a, {years}-year contract.";
                d.Transfers.Add(new DraftTransfer { PlayerId = p.Id, FromClubId = from?.Id, Seat = seat, Fee = fee, Auction = false });
                fees += fee; wages += wage; signed++; names.Add($"{p.Name} ({Money.Format(fee)} + {Money.Format(wage)} p/a, {years}y)"); signedPlayers.Add(p);
                GameLog.Event(World.Calendar.Today, $"imza ({club.Name} ← {p.Name} [{p.Position} {p.Ovr}, {p.Age}, bant {DraftGenerator.Band(p)}, {Knowledge.PublicLabel(World, p)}]): {Money.Format(fee)} + {Money.Format(wage)}/yıl, {years} yıl (sözleşme {p.ContractUntil}); {from?.Name ?? "serbest"}");
            }
            GameLog.Line($"İmzalananlar ({club.Name}): bant {DraftGenerator.BandSummary(signedPlayers)}; imza öncesi kamu bilgisi {DraftGenerator.InfoSummary(World, signedPlayers)} (imza tam açar); kaleci {signedPlayers.Count(p => p.IsGoalkeeper)}" +
                         (droppedNames.Count > 0 ? $"; düşenler ({droppedNames.Count}): {string.Join(", ", droppedNames)}" : ""));
            st.Wish.Clear(); st.NegotiationDone = true;
            Post(seat, InboxKind.Transfer, $"Signings complete — {signed} players",
                $"You signed **{signed} players** for **{Money.Format(fees)}** in fees and {Money.Format(wages)} in first-year wages{(dropped > 0 ? $"; {dropped} left unsigned" : "")}. Transfer budget now **{Money.Format(club.TransferBudget)}**.\n\n" + string.Join("; ", names) + ".");
            GameLog.Event(World.Calendar.Today, $"imzalar gönderildi: {club.Name} {signed} oyuncu, {Money.Format(fees)} + {Money.Format(wages)}/yıl; düşen {dropped}; kadro {club.PlayerIds.Count}, kasa {Money.Format(club.TransferBudget)}");
            if (d.AllNegotiationsDone(SeatOccupied)) FinishDraft();
            return CommandResult.Success($"{signed} players signed.");
        }

        // ---- Draft kapanışı: ikame + takviye (SquadFiller), kayıt, raporlar ----
        /// <summary>Lig kulüplerinden alınan her oyuncunun yerine en benzer profilli oyuncu konur, 25'in altındaki lig kulüpleri tamamlanır (bkz. SquadFiller); draft kapanır.</summary>
        private void FinishDraft()
        {
            var d = World.Draft;
            GameLog.Section("Kuruluş draft'ı — kapanış: ikameler ve takviye");
            var fill = SquadFiller.Run(World, d);
            // U21 kadroları: her insan kulübüne 25 genç (bütçe payına göre seviye; bkz. YouthAcademy). AI kulüplerinki dünya kurulurken kuruldu (WorldBuilder; karar 2026-09-22).
            GameLog.Sub("U21 kadroları (insan kulüpleri; U21 bütçesi payına göre seviye)");
            var youthTaken = new HashSet<int>(); var youth = new Dictionary<int, YouthAcademy.Result>();
            for (int s = 0; s < World.HumanSeats; s++) if (SeatOccupied[s]) youth[s] = YouthAcademy.Build(World, World.GetHumanClub(s), youthTaken, World.Settings.Seed);
            d.Stage = DraftStage.Done; d.Resolved = true; d.Active = false;
            // Scout listesi sabitlenir: draft'ta sunulan 250 sezon boyunca aynı bilgi derecesiyle görünür; listede olmayan herkes vague (bkz. Knowledge)
            for (int s = 0; s < World.HumanSeats; s++)
                if (SeatOccupied[s] && d.Seats[s] != null) { var hc = World.GetHumanClub(s); foreach (var id in d.Seats[s].Offered) hc.ScoutedPlayerIds.Add(id); }
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                var club = World.GetHumanClub(s);
                var mine = d.Transfers.Where(t => t.Seat == s).ToList();
                int n = club.PlayerIds.Count;
                Post(s, InboxKind.Board, "Draft complete — welcome to the squad",
                    $"You signed **{mine.Count} players** ({mine.Count(t => t.Auction)} at auction, {mine.Count(t => !t.Auction)} {(GameConfig.Current.DraftDirectSigning ? "at the asking terms" : "by negotiation")}) for **{Money.Format(mine.Sum(t => t.Fee))}**. Squad: **{n} players**; transfer budget {Money.Format(club.TransferBudget)}.\n\n" +
                    (n < 18 ? "**Your squad is short** — sign free agents or buy in the transfer window before the season starts. " : "") + "Set your line-up on the **Squad page** (Quick Pick) and press Continue.");
                // U21 akademisi
                if (youth.TryGetValue(s, out var y) && y.Players.Count > 0)
                {
                    var top = y.Players.OrderByDescending(p => p.PotentialStars).ThenByDescending(p => p.Ovr).Take(3).ToList();
                    Post(s, InboxKind.Scout, $"U21 academy formed — {y.Players.Count} youngsters",
                        $"Your academy has signed **{y.Players.Count} players** aged {y.Players.Min(p => p.Age)}–{y.Players.Max(p => p.Age)}, covering every position (U21 budget {Money.Format(club.Budget.Youth)}, " +
                        $"{100.0 * club.Budget.Youth / Math.Max(1, club.Budget.Total):0.#}% of the total — a bigger share brings better prospects). They train with the club, play in the U21 side and cost nothing from your transfer budget.\n\n" +
                        $"Brightest prospects: **{string.Join(", ", top.Select(p => $"{p.Name} ({PositionFormat.Fm(p.Position, System.Array.Empty<Position>())}, {p.Age})"))}**. See Squad › U21.");
                }
                // Basın: rakip lig kulüpleri sizin aldığınız oyuncuların yerine kimi getirdi + kadro tamamlama haberi
                if (fill.BySeat.TryGetValue(s, out var reps) && reps.Count > 0)
                    Post(s, InboxKind.Press, "Clubs move quickly to replace your signings",
                        string.Join(" ", reps.Select(r => $"{r.club.Name} bring in **{r.rep.Name}** ({PositionFormat.Fm(r.rep.Position, System.Array.Empty<Position>())}, {r.rep.Age}) to fill the gap left by {r.gone.Name}.")) +
                        (fill.Reinforcements > 0 ? $"\n\nAcross the league, clubs also completed their squads to {World.Settings.TargetSquadSize} players ({fill.Reinforcements} signings)." : ""));
                else if (fill.Reinforcements > 0)
                    Post(s, InboxKind.Press, "League clubs complete their squads", $"Clubs below {World.Settings.TargetSquadSize} players filled their ranks from abroad before the season: **{fill.Reinforcements} signings** in total.");
            }
            GameLog.Event(World.Calendar.Today, "draft KAPANDI: " + string.Join("; ", Enumerable.Range(0, World.HumanSeats).Where(s => SeatOccupied[s]).Select(s => $"{World.GetHumanClub(s).Name} {World.GetHumanClub(s).PlayerIds.Count} oyuncu, kasa {Money.Format(World.GetHumanClub(s).TransferBudget)}")));
            // Avrupa kupaları kurası: kadrolar belli → torbalar Best11'e göre (Şampiyonlar Ligi yapay zekâ, Avrupa Ligi insanlar + karışık)
            EuroDraw.Run(World, s => SeatOccupied[s], (seat, title, body) => Post(seat, InboxKind.Board, title, body), World.Settings.Seed);
            EuroDraw.RunFaCup(World, (seat, title, body) => Post(seat, InboxKind.Board, title, body), World.Settings.Seed);
            SeedStartInjuries();
            EnsurePreSeasonQuestion();
            AskTrainingWeeks();
        }

        // ---------- Haftalık antrenman zorunluluğu ----------
        public const string AskTrainingWeek = "training-week";

        /// <summary>Haftanın sonu (pazar) gün indeksi.</summary>
        private int WeekEndIndex(DateTime today) => World.Calendar.DayIndex + (6 - (((int)today.DayOfWeek + 6) % 7));

        /// <summary>Bugünden pazara kadar kulübün maçsız her gününde iki seans da seçilmiş mi.</summary>
        public bool TrainingWeekFilled(Club club)
        {
            if (club == null) return true;
            int end = WeekEndIndex(World.Calendar.Today);
            for (int d = World.Calendar.DayIndex; d <= end; d++)
            {
                if (IsMatchDay(club.Id, d)) continue;
                var v = club.Training.Get(d, World.Settings.SeasonStart.AddDays(d).DayOfWeek, template: false);
                if (v.am == Sim.TrainingSession.None || v.pm == Sim.TrainingSession.None) return false;
            }
            return true;
        }

        /// <summary>Pazartesi (ve oyunun ilk günü): haftası dolu olmayan her koltuğa RESPONSE REQUIRED mesajı; hafta dolunca kendiliğinden kapanır (ResolveTrainingWeek). Gün dolmadan ilerlemez (Continue).</summary>
        public void AskTrainingWeeks()
        {
            if (World.Draft == null || !World.Draft.Resolved) return;
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                var hc = World.GetHumanClub(s); if (hc == null || TrainingWeekFilled(hc)) continue;
                if (Inbox[s].Any(m => m.ActionKey == AskTrainingWeek && m.Answer == null)) continue;
                var today = World.Calendar.Today; var sunday = World.Settings.SeasonStart.AddDays(WeekEndIndex(today));
                Ask(s, InboxKind.Board, "Weekly training schedule needed",
                    $"The coaching staff are waiting for this week's plan (**{today:d MMM} – {sunday:d MMM}**). Please fill in the training schedule on the Training page — a morning and an afternoon session for every day without a match.\n\nThe day will not advance until the week is complete.", AskTrainingWeek);
            }
        }

        /// <summary>Hafta dolduysa bekleyen antrenman mesajı yanıtlanmış sayılır.</summary>
        private void ResolveTrainingWeek(int seat)
        {
            var hc = World.GetHumanClub(seat); if (hc == null || !TrainingWeekFilled(hc)) return;
            foreach (var m in Inbox[seat].Where(m => m.ActionKey == AskTrainingWeek && m.Answer == null)) { m.Answer = true; m.Read = true; }
        }

        /// <summary>Sezon başı sakatlıkları (Sim.Injuries): draft kapanınca her insan kulübüne 4–5 sakat; bir kez (World.InjuriesSeeded). Eski kayıt açılınca da çağrılır.</summary>
        public void SeedStartInjuries()
        {
            if (World.InjuriesSeeded || World.Draft == null || !World.Draft.Resolved) return;
            World.InjuriesSeeded = true;
            for (int s = 0; s < World.HumanSeats; s++)
            {
                var club = World.GetHumanClub(s); if (club == null) continue;
                var hurt = Sim.Injuries.SeedClub(World, club, World.Calendar.Today, World.Settings.Seed);
                if (hurt.Count == 0) continue;
                GameLog.Event(World.Calendar.Today, $"sezon başı sakatlıkları {club.Name}: " + string.Join(", ", hurt.Select(p => $"{p.Name} {p.Injury.Name} {p.Injury.TotalDays}g")));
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
            if (Knowledge.IsKnown(World, club, p)) return CommandResult.Fail($"{Surname(p.Name)} is already fully known");
            if (club.ScoutAssignments.Any(a => a.PlayerId == p.Id)) return CommandResult.Fail($"A scout is already watching {Surname(p.Name)}");
            int level = Knowledge.LevelIndex(World, club, p);                       // 0 vague · 1 fair · 2 good
            bool full = cmd.Mode == ScoutMode.Full;
            if (!full && level >= 2) return CommandResult.Fail($"{Surname(p.Name)} is already known as good — only a full assignment can reveal more");
            var (fee, days, steps) = ScoutTerms(cmd.Mode, level);
            if (club.TransferBudget < fee) return CommandResult.Fail($"Not enough cash: the assignment costs {Money.Format(fee)}");
            club.TransferBudget -= fee; club.Balance -= fee; club.ScoutingSpent += fee;   // gider: finans defteri gelince oraya (karar)
            // Tam raporun gerçek süresi ± jitter (karar: "yaklaşık süre versin, ±1 hafta") — oyuncu + gün + seed ile deterministik; ekranda yalnızca yaklaşık süre görünür
            if (full && c.ScoutFullDaysJitter > 0)
            {
                var jr = new Random(unchecked(World.Settings.Seed * 13 + p.Id * 101 + World.Calendar.DayIndex * 7 + 3));
                days = Math.Max(1, days + jr.Next(-c.ScoutFullDaysJitter, c.ScoutFullDaysJitter + 1));
            }
            var due = World.Calendar.Today.AddDays(days);
            club.ScoutAssignments.Add(new ScoutAssignment { PlayerId = p.Id, Start = World.Calendar.Today, Due = due, Full = full, Steps = steps, Fee = fee });
            GameLog.Event(World.Calendar.Today, $"scout görevi ({club.Name} → {p.Name}): {cmd.Mode} ({(full ? "tam rapor" : steps + " basamak")}), ücret {Money.Format(fee)}, rapor {due:dd.MM.yyyy} ({days} gün)");
            return CommandResult.Success(full
                ? $"A scout is on {Surname(p.Name)} — full report in {ApproxDuration(ScoutTerms(cmd.Mode, level).days)}, give or take a week ({Money.Format(fee)} paid)."
                : $"A scout is on {Surname(p.Name)} — report due {due:d MMM} ({Money.Format(fee)} paid).");
        }

        /// <summary>Görev şartları: (ücret, nominal gün, basamak). Week 1 basamak (en çok good); Full: kalan basamak = 3 − düzey → ücret Base + PerStep × kalan,
        /// süre düzeye göre vague ScoutFullDaysVague / fair ScoutFullDaysFair / good ScoutFullDaysGood (gerçek süre ± ScoutFullDaysJitter, görevde çekilir).</summary>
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

        /// <summary>Gün ilerledi: vadesi gelen scout görevleri rapora dönüşür (1 hafta → bir basamak; tam görev → full), gelen kutusuna haber. Scouting sayfası raporluları da listeler.</summary>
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
                    int before = Knowledge.LevelIndex(World, club, p);
                    int after = a.Full ? 3 : Math.Min(2, before + Math.Max(1, a.Steps));   // kısmi görev en çok "good"a çıkarır; tam bilgi yalnızca tam görevle
                    // Not: ScoutedPlayerIds'e EKLENMEZ — o liste kamu derecesini açar (bir haftalık görev yıldızı tam açardı); rapor düzeyi ScoutReports'ta, tam rapor KnownPlayerIds'te
                    if (after >= 3) club.KnownPlayerIds.Add(p.Id);
                    else club.ScoutReports[p.Id] = Math.Max(club.ScoutReports.TryGetValue(p.Id, out int old) ? old : 0, after);
                    string lbl = Knowledge.InfoLabel(World, club, p);
                    Post(s, InboxKind.Scout, $"Scout report: {p.Name}",
                        $"**{p.Name}** ({PositionFormat.Fm(p.Position, System.Array.Empty<Position>())}, {p.Age}, {(p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).Name : "free agent")}) is now known as **{lbl.ToUpperInvariant()}**" +
                        (after >= 3 ? " — his profile now shows your scouts' estimate of every attribute (how close it is to the truth depends on your scouting budget; signing him reveals the real values)." : " — ranges have narrowed; a full assignment gives the complete picture.") + "\n\nSee his profile or the Scouting page.");
                    GameLog.Event(World.Calendar.Today, $"scout raporu ({club.Name} ← {p.Name}): {before} → {after} ({lbl})");
                }
            }
        }

        private void AdvanceDay()
        {
            for (int s = 0; s < World.HumanSeats; s++) _ready[s] = false;
            int dayDone = World.Calendar.DayIndex; var dowDone = World.Calendar.Today.DayOfWeek;   // biten günün antrenmanı işlenir (bugünün hücreleri Continue'ya kadar değiştirilebilir)
            World.Calendar.AdvanceDay();
            GameLog.Event(World.Calendar.Today, $"gün ilerledi → gün {World.Calendar.DayIndex}");
            CompleteScoutAssignments();
            ChargeLoanInterest();
            AdvanceEuroCompetitions();
            // Taktik aşinalığı: BİTEN günün Tactical seansları (maç gününde yok) etkin taktiğe +0,75/seans; seans yoksa −0,25; etkin olmayan taktikler −0,25
            foreach (var club in World.Clubs)
            {
                if (!club.InSuperLig) continue;
                int k = club.Training.TacticalSessions(dayDone, dowDone, IsMatchDay(club.Id, dayDone), template: !club.IsHuman);   // insan kulübünde seçilmemiş gün = seans yok
                for (int i = 0; i < club.Tactics.Length; i++) club.Tactics[i].DayTick(i == club.ActiveTactic, k);
            }
            // Bireysel antrenman (yeni mevki + ek odak niteliği): insan kulüplerinin oyuncuları biten günde ilerler; mevki tamamlanınca / nitelik basamak atlayınca gelen kutusuna mesaj
            foreach (var club in World.Clubs)
            {
                if (!club.IsHuman) continue;
                bool md = IsMatchDay(club.Id, dayDone);
                foreach (var pid in club.PlayerIds.Concat(club.YouthPlayerIds).ToList())
                {
                    var p = World.GetPlayer(pid);
                    if (p == null) continue;
                    if (p.LearningPosition != null)
                    {
                        var pos = p.LearningPosition.Value;
                        int reached = Sim.IndividualTraining.DayTick(p, md);
                        if (reached > 0 && club.Seat >= 0)
                            Post(club.Seat, InboxKind.Player, reached >= 20 ? $"{p.Name} is now natural at {Sim.IndividualTraining.Label(pos)}" : $"{p.Name} can now play at {Sim.IndividualTraining.Label(pos)}",
                                $"His individual training is complete: **{Sim.IndividualTraining.Label(pos)}** is now {(reached >= 20 ? "a natural position" : "an accomplished position")} for him ({PositionFormat.Fm(p.Position, p.AltPositions)}).");
                    }
                    if (p.FocusAttr != null)
                    {
                        var fa = p.FocusAttr.Value; string fname = Sim.IndividualTraining.FocusLabel(fa);
                        int step = Sim.IndividualTraining.FocusDayTick(p, md);
                        if (step > 0 && club.Seat >= 0)
                            Post(club.Seat, InboxKind.Player, $"{p.Name}: {fname} up to {step}", $"His additional focus is paying off — **{fname} has risen to {step}**.\n\nHe keeps working on it; the next step is about {Sim.IndividualTraining.FocusDaysToNextStep(p)} days away.");
                        else if (step < 0 && club.Seat >= 0)
                            Post(club.Seat, InboxKind.Player, $"{p.Name}: {fname} at its maximum", $"**{fname}** can improve no further, so his additional focus has ended.\n\nPick a new one on the Training page if you wish.");
                    }
                }
            }
            // Sakatlıklar: süresi dolanlar iyileşir (insan kulüpleri; mesaj)
            foreach (var club in World.Clubs)
            {
                if (!club.IsHuman) continue;
                foreach (var p in Sim.Injuries.DayTick(World, club, World.Calendar.Today))
                    if (club.Seat >= 0) Post(club.Seat, InboxKind.Player, $"{p.Name} is fit again", $"**{p.Name}** has recovered from his injury and is back in full training. He is available for selection — pick him on the Squad page.");
            }
            foreach (var e in World.Calendar.EventsOn(World.Calendar.Today))
            {
                GameLog.Event(World.Calendar.Today, $"takvim olayı: {e.Type} {e.Text}");
                Broadcast(InboxKind.Calendar, e.Text, e.Type.ToString());
            }
            if (World.Calendar.Today.DayOfWeek == DayOfWeek.Monday) AskTrainingWeeks();   // yeni hafta: takvim dolu değilse mesaj + gün kilidi
            foreach (var p in DayProcessors) p.OnDayStart(World, this);
            DayAdvanced?.Invoke(World);
        }

        /// <summary>"Yeşilköy SK" → "YEŞ", "Team 1" → "TE1" gibi 3 harfli kısa ad (harf/rakam; boşluklar atlanır).</summary>
        public static string MakeShortName(string name)
        {
            var chars = (name ?? "").Where(char.IsLetterOrDigit).Take(3).ToArray();
            return chars.Length == 0 ? "CLB" : new string(chars).ToUpperInvariant();
        }

        /// <summary>Koltuğun gelen kutusunda yanıtlanmamış soru var mı (Continue kilidi).</summary>
        public bool PendingResponse(int seat) => seat >= 0 && seat < World.HumanSeats && Inbox[seat].Any(m => m.Pending);

        /// <summary>Yes/No sorusu: yanıt gelene kadar gün ilerlemez.</summary>
        public void Ask(int seat, InboxKind kind, string title, string body, string actionKey)
            => Inbox[seat].Add(new InboxMessage { Date = World.Calendar.Today, Kind = kind, Title = title, Body = body, ActionKey = actionKey });

        public const string AskAssistantFriendlies = "assistant-friendlies";

        /// <summary>Gelen kutusundaki soruya yanıt (mesaj dizini = gelen kutusu listesindeki sıra). Yanıt kaydedilir ve eylem koşar.</summary>
        private CommandResult Reply(int seat, int index, bool yes)
        {
            if (index < 0 || index >= Inbox[seat].Count) return CommandResult.Fail("message not found");
            var m = Inbox[seat][index];
            if (!m.RequiresResponse) return CommandResult.Fail("This message needs no answer.");
            if (m.ActionKey == AskTrainingWeek) return CommandResult.Fail("Fill in the training schedule on the Training page — the message closes by itself.");
            if (m.Answer != null) return CommandResult.Fail("Already answered.");
            m.Answer = yes; m.Read = true;
            GameLog.Event(World.Calendar.Today, $"gelen kutusu yanıtı (koltuk {seat}): {m.ActionKey} = {(yes ? "yes" : "no")}");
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

        public void Post(int seat, InboxKind kind, string title, string body = null)
            => Inbox[seat].Add(new InboxMessage { Date = World.Calendar.Today, Kind = kind, Title = title, Body = body });

        public void Broadcast(InboxKind kind, string title, string body = null)
        {
            for (int s = 0; s < World.HumanSeats; s++) if (SeatOccupied[s]) Post(s, kind, title, body);
        }
    }

    public enum InboxKind { Calendar, Board, Press, Scout, Player, Transfer, RivalManager, Match, System }

    /// <summary>Gelen kutusu mesajı. Body düz metindir, iki küçük işaretle: boş satır ("\n\n") paragraf ayırır (mesajlar 1–2 paragraf), **çift yıldız** kilit bilgiyi
    /// (ad, rakam, tarih, sayfa adı) vurgular — arayüz kalın ve vurgu renginde gösterir; mesaj başına en çok 3–4 vurgu. Konsol ve log düz metni olduğu gibi yazar.</summary>
    public sealed class InboxMessage
    {
        public DateTime Date { get; set; }
        public InboxKind Kind { get; set; }
        public string Title { get; set; }
        public string Body { get; set; }
        public bool Read { get; set; }
        /// <summary>Yes/No yanıtı bekleyen mesaj: ActionKey yanıtın ne yapacağını söyler (GameSession.Reply), Answer null ise yanıtlanmamıştır → o koltuk Continue diyemez (RESPONSE REQUIRED).</summary>
        public string ActionKey { get; set; }
        public bool? Answer { get; set; }
        public bool RequiresResponse => !string.IsNullOrEmpty(ActionKey);
        public bool Pending => RequiresResponse && Answer == null;
    }
}
