using System;
using System.Collections.Generic;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// Gün gün ilerleyen takvim (FM gibi). Gün, 4 insan da Continue deyince ilerler (senkron bariyer).
    /// Takvim yalnızca tarih ve olay listesini tutar; ilerletme <see cref="Commands.CommandProcessor"/> üzerinden.
    /// </summary>
    public sealed class GameCalendar
    {
        public DateTime Today { get; set; }
        public int Season { get; set; } = 1;
        public int DayIndex { get; set; }          // sezon başından itibaren gün sayısı

        /// <summary>Tarihe bağlı olaylar (maç günü, transfer penceresi açılış/kapanış, kupa kurası …).</summary>
        public List<CalendarEvent> Events { get; } = new List<CalendarEvent>();

        public IEnumerable<CalendarEvent> EventsOn(DateTime day)
        {
            foreach (var e in Events) if (e.Date.Date == day.Date) yield return e;
        }

        public void AdvanceDay()
        {
            Today = Today.AddDays(1);
            DayIndex++;
        }
    }

    public enum CalendarEventType { MatchDay, TransferWindowOpen, TransferWindowClose, CupDraw, SeasonStart, SeasonEnd, Custom, EuroMatchDay, CupMatchDay }

    public sealed class CalendarEvent
    {
        public DateTime Date { get; set; }
        public CalendarEventType Type { get; set; }
        /// <summary>MatchDay için tur numarası (1..38), diğerleri için 0.</summary>
        public int Round { get; set; }
        public string Text { get; set; }
        public override string ToString() => $"{Date:dd.MM.yyyy} {Type}{(Round > 0 ? " R" + Round : "")} {Text}";
    }
}
