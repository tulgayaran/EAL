using System.Collections.Generic;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using UnityEngine.UIElements;
using Position = SuperLig.Core.Model.Position;   // UIElements.Position ile çakışmayı önler

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// Sol menüdeki bir sayfa. Alt sekmeleri varsa Tabs döner (yoksa şerit gizlenir — Home/Inbox/Competitions/Scouting).
    /// Sayfalar dünyayı okur; değiştirmek için GameBootstrap.Send(komut) kullanır.
    /// </summary>
    public abstract class Page
    {
        public abstract string Id { get; }
        public abstract string Title { get; }
        public abstract string Icon { get; }
        public virtual IReadOnlyList<string> Tabs => null;

        protected GameBootstrap Boot => GameBootstrap.Instance;
        protected World World => Boot.World;
        protected GameSession Session => Boot.Session;
        protected Club MyClub => Boot.MyClub;

        /// <summary>Sekme için içerik üret (sekme yoksa tab = null).</summary>
        public abstract VisualElement Build(string tab);

        // --- Yardımcılar ---
        protected static VisualElement Panel(string title, out VisualElement body)
        {
            var p = new VisualElement(); p.AddToClassList("panel");
            if (title != null) { var t = new Label(title); t.AddToClassList("panel-title"); p.Add(t); }
            body = new VisualElement(); p.Add(body);
            return p;
        }

        protected static Label Muted(string text) { var l = new Label(text); l.AddToClassList("muted"); return l; }

        protected static VisualElement Placeholder(string text)
        {
            var v = new VisualElement(); v.AddToClassList("placeholder"); v.AddToClassList("page");
            v.Add(new Label(text));
            return v;
        }

        protected static string PosClass(Position p) => p.Group() switch
        {
            PositionGroup.Goalkeeper => "gk", PositionGroup.Defender => "def", PositionGroup.Midfielder => "mid", _ => "fwd"
        };

        protected static string AttrClass(int v) => v >= 75 ? "attr-hi" : v >= 60 ? "attr-mid" : "attr-lo";
    }

    /// <summary>Henüz tasarlanmamış sayfalar için: sekmeleri doğru, içerik boş.</summary>
    public sealed class PlaceholderPage : Page
    {
        private readonly string _id, _title, _icon; private readonly string[] _tabs;
        public PlaceholderPage(string id, string title, string icon, params string[] tabs) { _id = id; _title = title; _icon = icon; _tabs = tabs.Length == 0 ? null : tabs; }
        public override string Id => _id;
        public override string Title => _title;
        public override string Icon => _icon;
        public override IReadOnlyList<string> Tabs => _tabs;
        public override VisualElement Build(string tab) => Placeholder($"{_title}{(tab != null ? " › " + tab : "")} — henüz tasarlanmadı");
    }
}
