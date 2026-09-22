using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Sim;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>Schedule: Fixtures · Calendar (bkz. Şema 7).</summary>
    public sealed class SchedulePage : Page
    {
        public override string Id => "schedule";
        public override string Title => "Schedule";
        public override string Icon => "▦";
        public override IReadOnlyList<string> Tabs => new[] { "Fixtures", "Calendar" };

        public override VisualElement Build(string tab) => tab == "Calendar" ? Calendar() : Fixtures();

        private VisualElement Fixtures()
        {
            var root = new VisualElement(); root.AddToClassList("page");
            var matches = World.Fixture.Of(MyClub.Id).OrderBy(m => m.Date).ToList();
            var cols = new Columns();
            void Col(string name, string title, float w, Func<Match, string> f, bool center = false)
            {
                var c = new Column { name = name, title = title, width = w };
                SquadPage.Header(c, center);
                c.makeCell = () => { var l = new Label(); l.AddToClassList("cell"); if (center) l.AddToClassList("num"); return l; };
                c.bindCell = (e, i) => ((Label)e).text = f(matches[i]);
                cols.Add(c);
            }
            Col("date", "DATE", 130, m => m.Date.ToString("ddd dd/MM/yyyy", Ui));
            Col("time", "TIME", 60, m => "15:00", true);
            Col("opp", "OPPOSITION", 240, m => World.GetClub(m.HomeClubId == MyClub.Id ? m.AwayClubId : m.HomeClubId).Name);
            Col("venue", "VENUE", 60, m => m.HomeClubId == MyClub.Id ? "H" : "A", true);
            Col("res", "RESULT", 80, m => m.Played ? $"{m.HomeGoals} - {m.AwayGoals}" : "", true);
            Col("comp", "COMPETITION", 200, m => $"Süper Lig · Matchday {m.Round}");
            var lv = new MultiColumnListView(cols) { itemsSource = matches, fixedItemHeight = 26, showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly };
            SquadPage.FixHeader(lv);
            lv.style.flexGrow = 1;
            root.Add(lv);
            return root;
        }

        private VisualElement Calendar()
        {
            var root = new VisualElement(); root.AddToClassList("page");
            var p = Panel($"CALENDAR — {World.Calendar.Today.ToString("MMMM yyyy", Ui)}", out var body); root.Add(p);
            var month = new DateTime(World.Calendar.Today.Year, World.Calendar.Today.Month, 1);
            var events = World.Calendar.Events.Where(e => e.Date.Year == month.Year && e.Date.Month == month.Month).ToList();
            for (int d = 1; d <= DateTime.DaysInMonth(month.Year, month.Month); d++)
            {
                var day = month.AddDays(d - 1);
                var evs = events.Where(e => e.Date.Day == d).Select(e => e.Text).ToList();
                bool today = day.Date == World.Calendar.Today.Date;
                var l = new Label($"{(today ? "▶ " : "   ")}{day.ToString("ddd dd", Ui)}   {string.Join(" · ", evs)}");
                if (!today && evs.Count == 0) l.AddToClassList("muted");
                if (evs.Count > 0) l.AddToClassList("attr-mid");
                body.Add(l);
            }
            root.Add(Muted("Month view skeleton: proper calendar grid and previous/next month navigation later."));
            return root;
        }
    }

    /// <summary>Competitions: tek ekran, 4 sütun (bkz. Şema 8). İskelet: yalnızca lig tablosu dolu.</summary>
    public sealed class CompetitionsPage : Page
    {
        public override string Id => "competitions";
        public override string Title => "Competitions";
        public override string Icon => "🏆";

        public override VisualElement Build(string tab)
        {
            var root = new VisualElement(); root.AddToClassList("page"); root.AddToClassList("row");
            var p1 = Panel("SÜPER LİG", out var b1); p1.style.width = 620; p1.style.marginRight = 10; root.Add(p1);
            b1.Add(Muted("Board target: —   Performance: —"));
            b1.Add(LeagueTable.Build(World, MyClub.Id));
            foreach (var (name, note) in new[] { ("UEFA", "format: to be decided"), ("FA CUP", "format: to be decided"), ("CARABAO CUP", "format: to be decided") })
            {
                var p = Panel(name, out var b); p.style.flexGrow = 1; p.style.marginRight = 10; root.Add(p);
                b.Add(Muted(note));
            }
            return root;
        }
    }
}
