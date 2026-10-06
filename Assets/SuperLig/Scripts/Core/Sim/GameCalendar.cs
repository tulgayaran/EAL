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

        /// <summary>Transfer penceresi durumu (takvim olaylarından): açık mı, açıksa ne zaman kapanır, kapalıysa bir sonraki açılış. Kuruluş sezonunda yaz penceresi yoktur (draft pazarın yerine geçer):
        /// pencere 1 Ocak'ta açılır, 1 Şubat'ta kapanır; sonraki sezonlarda yaz (sezon başı – 1 Eylül) ve kış (1 Ocak – 1 Şubat).</summary>
        public (bool open, DateTime? closes, DateTime? opens) TransferWindow(DateTime day)
        {
            day = day.Date;
            CalendarEvent last = null;
            foreach (var e in Events)
                if ((e.Type == CalendarEventType.TransferWindowOpen || e.Type == CalendarEventType.TransferWindowClose) && e.Date.Date <= day && (last == null || e.Date >= last.Date)) last = e;
            bool open = last != null && last.Type == CalendarEventType.TransferWindowOpen;
            DateTime? closes = null, opens = null;
            foreach (var e in Events)
            {
                if (e.Date.Date <= day) continue;
                if (open && e.Type == CalendarEventType.TransferWindowClose && (closes == null || e.Date < closes)) closes = e.Date.Date;
                if (!open && e.Type == CalendarEventType.TransferWindowOpen && (opens == null || e.Date < opens)) opens = e.Date.Date;
            }
            return (open, closes, opens);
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
