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

                default:
                    return CommandResult.Fail("bilinmeyen komut: " + cmd.GetType().Name);
            }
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
