using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;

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
        /// <summary>Dolu koltuk sayısı (2–4).</summary>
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

        /// <summary>Tek giriş noktası: komutu doğrula, uygula, gerekirse günü ilerlet.</summary>
        public CommandResult Execute(Command cmd)
        {
            if (cmd.Seat < 0 || cmd.Seat >= World.HumanSeats || !SeatOccupied[cmd.Seat])
                return CommandResult.Fail("geçersiz koltuk");
            GameLog.Event(World.Calendar.Today, $"komut (koltuk {cmd.Seat}): {cmd.Describe()}");

            switch (cmd)
            {
                case ContinueCommand _:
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
                    if (!string.IsNullOrWhiteSpace(sc.ManagerName)) hc.ManagerName = sc.ManagerName.Trim();
                    if (!string.IsNullOrWhiteSpace(sc.ClubName)) hc.Name = sc.ClubName.Trim();
                    hc.ShortName = string.IsNullOrWhiteSpace(sc.ShortName) ? MakeShortName(hc.Name) : sc.ShortName.Trim().ToUpperInvariant();
                    if (!string.IsNullOrWhiteSpace(sc.PrimaryColor)) hc.PrimaryColor = sc.PrimaryColor;
                    if (!string.IsNullOrWhiteSpace(sc.SecondaryColor)) hc.SecondaryColor = sc.SecondaryColor;
                    hc.StadiumName = string.IsNullOrWhiteSpace(sc.StadiumName) ? hc.Name + " Arena" : sc.StadiumName.Trim();
                    return CommandResult.Success();
                }

                case SetBudgetCommand bc:
                {
                    var hc = World.GetHumanClub(cmd.Seat);
                    if (hc == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    var b = new ClubBudget { Total = hc.Budget.Total, MainTeam = bc.MainTeam, Facilities = bc.Facilities, Stadium = bc.Stadium, Scout = bc.Scout, Coach = bc.Coach, Youth = bc.Youth, Allocated = true };
                    if (!BudgetRules.Validate(b, out var err)) return CommandResult.Fail(err);
                    hc.Budget = b;
                    hc.TransferBudget = b.MainTeam;
                    hc.Balance = b.Reserve;
                    GameLog.Event(World.Calendar.Today, $"bütçe ({hc.Name}): ana takım {Money.Format(b.MainTeam)}, tesis {Money.Format(b.Facilities)}, stad {Money.Format(b.Stadium)}, scout {Money.Format(b.Scout)}, coach {Money.Format(b.Coach)}, U21 {Money.Format(b.Youth)} → rezerv {Money.Format(b.Reserve)}");
                    return CommandResult.Success();
                }

                case DraftToggleCommand dt:
                    return DraftToggle(cmd.Seat, dt.PlayerId);

                case DraftSubmitCommand _:
                    return DraftSubmit(cmd.Seat);

                default:
                    return CommandResult.Fail("bilinmeyen komut: " + cmd.GetType().Name);
            }
        }

        // ---- Kuruluş draft'ı ----
        /// <summary>İstek listesi hatası (gönderilebilir mi); null = tamam.</summary>
        public string DraftProblem(int seat)
        {
            var c = GameConfig.Current; var st = World.Draft.Seats[seat]; var club = World.GetHumanClub(seat);
            if (st == null || club == null) return "No draft list";
            if (st.Wish.Count < c.DraftWishMin) return $"Pick at least {c.DraftWishMin} players ({st.Wish.Count} so far)";
            int gk = st.Wish.Count(id => World.GetPlayer(id).IsGoalkeeper);
            if (gk < c.DraftMinGoalkeepers) return $"Pick at least {c.DraftMinGoalkeepers} goalkeepers ({gk} so far)";
            long total = st.Wish.Sum(id => World.GetPlayer(id).Value);
            if (total > club.Budget.MainTeam) return $"Total value {Money.Format(total)} exceeds your main-team budget {Money.Format(club.Budget.MainTeam)}";
            return null;
        }

        private CommandResult DraftToggle(int seat, int playerId)
        {
            var c = GameConfig.Current; var st = World.Draft.Seats[seat];
            if (!World.Draft.Active || st == null) return CommandResult.Fail("draft açık değil");
            if (st.Submitted) return CommandResult.Fail("liste gönderildi, değiştirilemez");
            var p = World.GetPlayer(playerId);
            if (p == null) return CommandResult.Fail("oyuncu yok");
            if (st.Wish.Remove(playerId)) { st.Wildcards.Remove(playerId); return CommandResult.Success("removed"); }
            if (st.Wish.Count >= c.DraftWishMax) return CommandResult.Fail($"Your list is full ({c.DraftWishMax})");
            if (p.ClubId.HasValue && World.GetClub(p.ClubId.Value).IsHuman) return CommandResult.Fail("already at a human club");
            bool wild = !st.IsOffered(playerId);
            if (wild && st.Wildcards.Count >= c.DraftWildcards) return CommandResult.Fail($"You can add at most {c.DraftWildcards} players from outside your list");
            st.Wish.Add(playerId); if (wild) st.Wildcards.Add(playerId);
            return CommandResult.Success(wild ? "added (wildcard)" : "added");
        }

        private CommandResult DraftSubmit(int seat)
        {
            var st = World.Draft.Seats[seat];
            if (!World.Draft.Active || st == null) return CommandResult.Fail("draft açık değil");
            if (st.Submitted) return CommandResult.Fail("zaten gönderildi");
            var problem = DraftProblem(seat);
            if (problem != null) return CommandResult.Fail(problem);
            st.Submitted = true;
            var club = World.GetHumanClub(seat);
            GameLog.Event(World.Calendar.Today, $"draft listesi ({club?.Name}): {st.Wish.Count} oyuncu, {st.Wildcards.Count} liste dışı, toplam {Money.Format(st.Wish.Sum(id => World.GetPlayer(id).Value))}");
            if (World.Draft.AllSubmitted(SeatOccupied))
            {
                Broadcast(InboxKind.System, "Draft lists are in", "All managers have submitted their lists. Contested players go to auction (coming next).");
                GameLog.Event(World.Calendar.Today, "draft: tüm listeler geldi → çözüm (açık artırma) bekliyor");
            }
            return CommandResult.Success();
        }

        private void AdvanceDay()
        {
            for (int s = 0; s < World.HumanSeats; s++) _ready[s] = false;
            World.Calendar.AdvanceDay();
            GameLog.Event(World.Calendar.Today, $"gün ilerledi → gün {World.Calendar.DayIndex}");
            foreach (var e in World.Calendar.EventsOn(World.Calendar.Today))
            {
                GameLog.Event(World.Calendar.Today, $"takvim olayı: {e.Type} {e.Text}");
                Broadcast(InboxKind.Calendar, e.Text, e.Type.ToString());
            }
            foreach (var p in DayProcessors) p.OnDayStart(World, this);
            DayAdvanced?.Invoke(World);
        }

        /// <summary>"Yeşilköy SK" → "YEŞ", "Team 1" → "TE1" gibi 3 harfli kısa ad (harf/rakam; boşluklar atlanır).</summary>
        public static string MakeShortName(string name)
        {
            var chars = (name ?? "").Where(char.IsLetterOrDigit).Take(3).ToArray();
            return chars.Length == 0 ? "CLB" : new string(chars).ToUpperInvariant();
        }

        public void Post(int seat, InboxKind kind, string title, string body = null)
            => Inbox[seat].Add(new InboxMessage { Date = World.Calendar.Today, Kind = kind, Title = title, Body = body });

        public void Broadcast(InboxKind kind, string title, string body = null)
        {
            for (int s = 0; s < World.HumanSeats; s++) if (SeatOccupied[s]) Post(s, kind, title, body);
        }
    }

    public enum InboxKind { Calendar, Board, Press, Scout, Player, Transfer, RivalManager, Match, System }

    public sealed class InboxMessage
    {
        public DateTime Date { get; set; }
        public InboxKind Kind { get; set; }
        public string Title { get; set; }
        public string Body { get; set; }
        public bool Read { get; set; }
    }
}
