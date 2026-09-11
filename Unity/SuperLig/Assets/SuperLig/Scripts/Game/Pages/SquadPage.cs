using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using UnityEngine.UIElements;
using Position = SuperLig.Core.Model.Position;   // UIElements.Position ile çakışmayı önler

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Squad: Overview · Registration · All Players (bkz. Şema 4). OVR gösterilmez; 6 ana nitelik gösterilir.
    /// İnsan kadrosu draft'a kadar boş olduğu için ligdeki diğer kulüpler de seçilip incelenebilir.
    /// </summary>
    public sealed class SquadPage : Page
    {
        public override string Id => "squad";
        public override string Title => "Squad";
        public override string Icon => "👕";
        public override IReadOnlyList<string> Tabs => new[] { "Overview", "Registration", "All Players" };

        private Club _club;

        public override VisualElement Build(string tab)
        {
            _club ??= MyClub;
            var root = new VisualElement(); root.AddToClassList("page");

            // Kulüp seçici (iskelet: rakip kadrolarını da görmek için)
            var header = new VisualElement(); header.AddToClassList("row");
            var clubs = World.SuperLigClubs.OrderBy(c => !c.IsHuman).ThenBy(c => c.Name).ToList();
            var dd = new DropdownField(clubs.Select(c => c.Name).ToList(), Math.Max(0, clubs.IndexOf(_club)));
            dd.style.width = 260;
            dd.RegisterValueChangedCallback(e => { _club = clubs.First(c => c.Name == e.newValue); UIShell.Instance.Rebuild(); });
            header.Add(dd);
            var info = Muted($"   {_club.PlayerIds.Count} oyuncu · {_club.Country} · {_club.LeagueName}" + (_club.IsHuman ? "   (kadro draft ile dolacak)" : $"   Grup: {_club.Tier}"));
            info.style.alignSelf = Align.Center;
            header.Add(info);
            root.Add(header);

            var players = World.PlayersOf(_club).OrderBy(p => p.Position).ThenBy(p => p.Name).ToList();
            if (players.Count == 0) { root.Add(Placeholder("Kadro boş — kuruluş draft'ı henüz yapılmadı.")); return root; }

            switch (tab)
            {
                case "All Players": root.Add(AllPlayersTable(players)); break;
                case "Registration": root.Add(Placeholder("Registration — kupa/lig kadro kaydı (kurallar netleşince).")); break;
                default: root.Add(OverviewTable(players)); break;
            }
            return root;
        }

        private static readonly string[] OutfieldMain = { "PAC", "SHO", "PAS", "DRI", "DEF", "PHY" };
        private static readonly string[] GkMain = { "DIV", "HAN", "KIC", "POS", "REF", "SPD" };

        private VisualElement OverviewTable(List<Player> players)
        {
            var cols = new Columns();
            cols.Add(TextCol("name", "NAME", 200, p => p.Name, p => PosClass(p.Position)));
            cols.Add(TextCol("pos", "POS", 50, p => p.Position.ToString(), p => PosClass(p.Position), center: true));
            cols.Add(TextCol("alt", "ALT", 90, p => string.Join("/", p.AltPositions), p => "dim"));
            cols.Add(TextCol("age", "AGE", 44, p => p.Age.ToString(), center: true));
            for (int i = 0; i < 6; i++)
            {
                int k = i;
                cols.Add(AttrCol("m" + k, i, p => p.IsGoalkeeper ? RatingCalculator.GkMain(p.Attributes, k) : p.Main((MainAttr)k)));
            }
            cols.Add(TextCol("foot", "FOOT", 50, p => p.PreferredFoot == Foot.Left ? "L" : "R", center: true));
            cols.Add(TextCol("nat", "NAT", 120, p => p.Nation, p => "dim"));
            cols.Add(TextCol("style", "PLAY STYLES", 260, p => string.Join(", ", p.PlayStyles), p => "dim"));
            var lv = MakeList(players, cols);
            // Kaleci sütun başlıkları: kadroda kaleci seçiliyse başlık değişmez; basitlik için iki set yan yana yazıyoruz
            for (int i = 0; i < 6; i++) lv.columns["m" + i].title = $"{OutfieldMain[i]}\n{GkMain[i]}";
            return lv;
        }

        private VisualElement AllPlayersTable(List<Player> players)
        {
            var cols = new Columns();
            cols.Add(TextCol("name", "NAME", 220, p => p.Name, p => PosClass(p.Position)));
            cols.Add(TextCol("pos", "POSITION", 140, p => p.Position + (p.AltPositions.Count > 0 ? " (" + string.Join(", ", p.AltPositions) + ")" : "")));
            cols.Add(TextCol("nat", "NAT", 130, p => p.Nation, p => "dim"));
            cols.Add(TextCol("h", "HEIGHT", 70, p => p.HeightCm + " cm", center: true));
            cols.Add(TextCol("w", "WEIGHT", 70, p => p.WeightKg + " kg", center: true));
            cols.Add(TextCol("age", "AGE", 50, p => p.Age.ToString(), center: true));
            cols.Add(TextCol("foot", "FOOT", 60, p => p.PreferredFoot == Foot.Left ? "Sol" : "Sağ", center: true));
            cols.Add(TextCol("wf", "WEAK FOOT", 80, p => new string('★', p.WeakFoot), center: true));
            cols.Add(TextCol("sm", "SKILL", 70, p => new string('★', p.SkillMoves), center: true));
            cols.Add(TextCol("val", "TRANSFER VALUE", 120, p => "—", p => "dim", center: true));
            return MakeList(players, cols);
        }

        // ---- Sütun yardımcıları ----
        private static Column TextCol(string name, string title, float width, Func<Player, string> text, Func<Player, string> cls = null, bool center = false)
        {
            var c = new Column { name = name, title = title, width = width, resizable = true, sortable = false };
            c.makeCell = () => { var l = new Label(); l.AddToClassList("cell"); if (center) l.AddToClassList("num"); return l; };
            c.bindCell = (e, i) =>
            {
                var p = (Player)((MultiColumnListView)e.GetFirstAncestorOfType<MultiColumnListView>()).itemsSource[i];
                var l = (Label)e; l.text = text(p);
                l.ClearClassList(); l.AddToClassList("cell"); if (center) l.AddToClassList("num");
                var k = cls?.Invoke(p); if (k != null) l.AddToClassList(k);
            };
            return c;
        }

        private static Column AttrCol(string name, int index, Func<Player, int> value)
        {
            var c = new Column { name = name, title = OutfieldMain[index], width = 46, resizable = false };
            c.makeCell = () => { var l = new Label(); l.AddToClassList("cell"); l.AddToClassList("num"); return l; };
            c.bindCell = (e, i) =>
            {
                var p = (Player)((MultiColumnListView)e.GetFirstAncestorOfType<MultiColumnListView>()).itemsSource[i];
                int v = value(p);
                var l = (Label)e; l.text = v.ToString();
                l.ClearClassList(); l.AddToClassList("cell"); l.AddToClassList("num"); l.AddToClassList(AttrClass(v));
            };
            return c;
        }

        private static MultiColumnListView MakeList(List<Player> items, Columns cols)
        {
            var lv = new MultiColumnListView(cols)
            {
                itemsSource = items,
                fixedItemHeight = 26,
                showAlternatingRowBackgrounds = AlternatingRowBackground.ContentOnly,
                selectionType = SelectionType.Single,
                sortingMode = ColumnSortingMode.None,
            };
            lv.style.flexGrow = 1;
            return lv;
        }
    }
}
