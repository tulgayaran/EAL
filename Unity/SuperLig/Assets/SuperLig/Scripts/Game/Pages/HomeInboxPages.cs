using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Sim;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>Home: alt sekme yok. İskelet widget'ları: Next Match, Fixtures, League Table, Gelen kutusu özeti (bkz. Şema 2).</summary>
    public sealed class HomePage : Page
    {
        public override string Id => "home";
        public override string Title => "Home";
        public override string Icon => "⌂";

        public override VisualElement Build(string tab)
        {
            var root = new VisualElement(); root.AddToClassList("page");
            var row = new VisualElement(); row.AddToClassList("row"); root.Add(row);

            // Sıradaki maç
            var next = World.Fixture.Of(MyClub.Id).Where(m => !m.Played).OrderBy(m => m.Date).FirstOrDefault();
            var p1 = Panel("NEXT MATCH", out var b1); p1.style.width = 340; p1.style.marginRight = 10; row.Add(p1);
            if (next == null) b1.Add(Muted("Fikstür yok"));
            else
            {
                var h = World.GetClub(next.HomeClubId); var a = World.GetClub(next.AwayClubId);
                int days = (next.Date - World.Calendar.Today).Days;
                b1.Add(new Label($"{h.Name}  v  {a.Name}"));
                b1.Add(Muted($"{next.Date:dddd, d MMMM yyyy}  ({days} gün)  ·  {next.Round}. hafta  ·  Süper Lig"));
                b1.Add(Muted(h.Id == MyClub.Id ? "Ev sahibi" : "Deplasman"));
            }

            // Fikstür (son 3 + sonraki 5)
            var p2 = Panel("FIXTURES", out var b2); p2.style.width = 360; p2.style.marginRight = 10; row.Add(p2);
            foreach (var m in World.Fixture.Of(MyClub.Id).OrderBy(m => m.Date).Take(6))
            {
                bool home = m.HomeClubId == MyClub.Id;
                var opp = World.GetClub(home ? m.AwayClubId : m.HomeClubId);
                b2.Add(new Label($"{m.Date:dd/MM}  {(home ? "H" : "A")}  {opp.Name}" + (m.Played ? $"   {m.HomeGoals}-{m.AwayGoals}" : "   LIG")));
            }

            // Gelen kutusu
            var inbox = Session.Inbox[Boot.LocalSeat];
            var p3 = Panel("INBOX", out var b3); p3.style.flexGrow = 1; row.Add(p3);
            b3.Add(new Label($"{inbox.Count(m => !m.Read)} okunmamış / {inbox.Count} mesaj"));
            foreach (var m in inbox.OrderByDescending(m => m.Date).Take(4)) b3.Add(Muted($"{m.Date:dd/MM} [{m.Kind}] {m.Title}"));

            // Lig tablosu
            var p4 = Panel("LEAGUE TABLE", out var b4); root.Add(p4);
            b4.Add(LeagueTable.Build(World, MyClub.Id));
            return root;
        }
    }

    /// <summary>Inbox: alt sekme yok. Solda liste, sağda seçili mesaj (bkz. Şema 3).</summary>
    public sealed class InboxPage : Page
    {
        public override string Id => "inbox";
        public override string Title => "Inbox";
        public override string Icon => "✉";

        public override VisualElement Build(string tab)
        {
            var root = new VisualElement(); root.AddToClassList("page"); root.AddToClassList("row");
            var msgs = Session.Inbox[Boot.LocalSeat].OrderByDescending(m => m.Date).ToList();

            var list = new ListView
            {
                itemsSource = msgs,
                fixedItemHeight = 44,
                selectionType = SelectionType.Single,
                makeItem = () =>
                {
                    var v = new VisualElement(); v.AddToClassList("inbox-row");
                    var t = new Label(); t.AddToClassList("inbox-title"); v.Add(t);
                    var s = new Label(); s.AddToClassList("inbox-meta"); v.Add(s);
                    return v;
                },
                bindItem = (v, i) =>
                {
                    var m = msgs[i];
                    var t = (Label)v[0]; t.text = m.Title; t.EnableInClassList("unread", !m.Read);
                    ((Label)v[1]).text = $"{m.Date:dd MMM yyyy} · {m.Kind}";
                }
            };
            list.style.width = 320; list.style.marginRight = 10; list.AddToClassList("panel");

            var detail = Panel(null, out var body); detail.style.flexGrow = 1;
            var title = new Label(); title.AddToClassList("page-title"); body.Add(title);
            var text = new Label(); text.AddToClassList("inbox-body"); body.Add(text);
            list.selectionChanged += sel =>
            {
                var m = sel.OfType<InboxMessage>().FirstOrDefault();
                if (m == null) return;
                m.Read = true; title.text = m.Title; text.text = m.Body ?? "";
                list.RefreshItems();
            };
            root.Add(list); root.Add(detail);
            if (msgs.Count > 0) list.SetSelection(0);
            return root;
        }
    }

    /// <summary>Puan tablosu bileşeni (Home ve Competitions kullanır).</summary>
    public static class LeagueTable
    {
        public sealed class Row { public int Rank; public string Name; public int P, W, D, L, GF, GA, Pts; public bool Mine; public int GD => GF - GA; }

        public static List<Row> Compute(Core.Model.World world, int myClubId)
        {
            var rows = world.SuperLigClubs.ToDictionary(c => c.Id, c => new Row { Name = c.Name, Mine = c.Id == myClubId });
            foreach (var m in world.Fixture.Matches.Where(m => m.Played))
            {
                var h = rows[m.HomeClubId]; var a = rows[m.AwayClubId];
                h.P++; a.P++; h.GF += m.HomeGoals; h.GA += m.AwayGoals; a.GF += m.AwayGoals; a.GA += m.HomeGoals;
                if (m.HomeGoals > m.AwayGoals) { h.W++; a.L++; h.Pts += 3; }
                else if (m.HomeGoals < m.AwayGoals) { a.W++; h.L++; a.Pts += 3; }
                else { h.D++; a.D++; h.Pts++; a.Pts++; }
            }
            var list = rows.Values.OrderByDescending(r => r.Pts).ThenByDescending(r => r.GD).ThenByDescending(r => r.GF).ThenBy(r => r.Name).ToList();
            for (int i = 0; i < list.Count; i++) list[i].Rank = i + 1;
            return list;
        }

        public static VisualElement Build(Core.Model.World world, int myClubId)
        {
            var rows = Compute(world, myClubId);
            var cols = new Columns();
            void Col(string name, string title, float w, System.Func<Row, string> f, bool center = true)
            {
                var c = new Column { name = name, title = title, width = w };
                c.makeCell = () => { var l = new Label(); l.AddToClassList("cell"); if (center) l.AddToClassList("num"); return l; };
                c.bindCell = (e, i) => { var l = (Label)e; l.text = f(rows[i]); l.EnableInClassList("attr-hi", rows[i].Mine); };
                cols.Add(c);
            }
            Col("pos", "POS", 44, r => r.Rank.ToString());
            Col("team", "TEAM", 220, r => r.Name, false);
            Col("p", "P", 36, r => r.P.ToString()); Col("w", "W", 36, r => r.W.ToString()); Col("d", "D", 36, r => r.D.ToString()); Col("l", "L", 36, r => r.L.ToString());
            Col("gf", "GF", 40, r => r.GF.ToString()); Col("ga", "GA", 40, r => r.GA.ToString()); Col("gd", "GD", 40, r => r.GD.ToString()); Col("pts", "PTS", 44, r => r.Pts.ToString());
            var lv = new MultiColumnListView(cols) { itemsSource = rows, fixedItemHeight = 24, showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly };
            lv.style.height = 24 * (rows.Count + 1) + 8;
            return lv;
        }
    }
}
