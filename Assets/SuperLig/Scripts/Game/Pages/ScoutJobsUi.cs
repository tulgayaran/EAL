using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using UnityEngine.UIElements;
using Position = SuperLig.Core.Model.Position;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// SCOUT İŞLERİNİN ARAYÜZÜ (tasarım §5.4 "Scout işleri", §11.11 "Assignments"; çekirdek Sim.ScoutJobs, GameSession.Scouting):
    /// • <see cref="OpenSearch"/> — SCOUT SEARCH penceresi (talimatlı arama): scout, mevkiler (kroki), yaş, bölge (World · Continent · Country · League + seçim), yetenek ve potansiyel yıldız
    ///   aralığı (min – max: Any · 1★ … 5★), en çok bonservis,
    ///   sözleşme, süre (hafta) ve ücret satırı; ✓ SEND SCOUT → ScoutJobCommand (Search). Pencere FILTER penceresinin düzenindedir (pf-*). Seçimler oturum boyunca korunur (<see cref="Draft"/>).
    /// • <see cref="Opposition"/> — scoutu rakip analizine atar; <see cref="Stop"/> — scoutun işini bitirir (genel taramaya alır), önce sorar.
    /// • <see cref="MenuItems"/> — scoutun sağ tık menüsü (Assignments tablosu): Send on a Search… · Opposition Reports · Stop Assignment; o an yapılamayan seçenek soluktur.
    /// • İşi olan scouta yeni iş: önce onay penceresi (<see cref="Busy"/>; karar — "o anda başka işi olan scout diğer işi bıraksın mı"); Yes → komut Replace ile; aramada No pencereyi aynı seçimlerle yeniden açar.
    /// </summary>
    internal static class ScoutJobsUi
    {
        private static GameBootstrap Boot => GameBootstrap.Instance;

        /// <summary>Pencerenin seçimleri (oturum boyunca; pencere yeniden açılınca korunur).</summary>
        private sealed class Draft
        {
            public int ScoutId;
            public readonly HashSet<Position> Positions = new HashSet<Position>();
            public int AgeMin = PlayerFilter.AgeLo, AgeMax = PlayerFilter.AgeHi;
            public int CaMin, CaMax, PaMin, PaMax;   // yarım yıldız (2 = 1★ … 10 = 5★; 0 = Any)
            public int FeeIdx;   // FeeLabels / FeeValues
            public ScoutSearchContract Contract;
            public ScoutSearchRegion Region = ScoutSearchRegion.Country;
            public string Continent = "", Country = "", League = "";
            public int Weeks;
        }
        private static Draft _draft;

        // Mevki krokisi: oyunun 12 mevkisi (FILTER penceresindeki yerler; kanat bek noktası yok — arama oyuncunun ana ve yan mevkisine bakar)
        private static readonly (Position pos, string code, float x, float y)[] Dots =
        {
            (Position.ST, "ST", 50, 11),
            (Position.LW, "AML", 22, 27), (Position.CAM, "AMC", 50, 27), (Position.RW, "AMR", 78, 27),
            (Position.LM, "ML", 22, 43), (Position.CM, "MC", 50, 43), (Position.RM, "MR", 78, 43),
            (Position.CDM, "DM", 50, 59),
            (Position.LB, "DL", 22, 75), (Position.CB, "DC", 50, 75), (Position.RB, "DR", 78, 75),
            (Position.GK, "GK", 50, 91),
        };
        /// <summary>Yıldız seçenekleri: Any (0) ve ScoutJobs.StarHalfMin … StarHalfMax (yarım yıldız) — FILTER penceresinin yıldız listeleri gibi.</summary>
        private static readonly int[] StarHalves = new[] { 0 }.Concat(Enumerable.Range(ScoutJobs.StarHalfMin, ScoutJobs.StarHalfMax - ScoutJobs.StarHalfMin + 1)).ToArray();
        private static string StarLabel(int h) => h <= 0 ? "Any" : (h / 2.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "★";
        private static readonly string[] ContractLabels = { "Any", "Expiring", "Free agents", "Listed" };
        private static readonly string[] ContractTips = { "Any contract", "Contract ends this season", "Without a club", "On the transfer list" };
        private static readonly string[] RegionLabels = { "World", "Continent", "Country", "League" };
        private static readonly string[] FeeLabels = { "Any", "€1M", "€2M", "€5M", "€10M", "€20M", "€50M", "€100M" };
        private static readonly long[] FeeValues = { 0, 1_000_000, 2_000_000, 5_000_000, 10_000_000, 20_000_000, 50_000_000, 100_000_000 };

        /// <summary>Scoutun bir satırlık adı: "Ad — 3.5★" ve işi varsa " · on a search" gibi.</summary>
        public static string ScoutLabel(Club club, Staff x)
        {
            string job = ScoutJobs.KindOf(club, x.Id) switch
            {
                ScoutJobKind.Opposition => " · on opposition reports", ScoutJobKind.Player => " · watching a player", ScoutJobKind.Search => " · on a search", _ => ""
            };
            return $"{x.Name} — {x.Stars:0.#}★{job}";
        }

        /// <summary>Scoutun işi bitince ne olur (onay penceresinin açıklaması; yalnız söz).</summary>
        public static string EndText(Club club, Staff x) => ScoutJobs.KindOf(club, x.Id) switch
        {
            ScoutJobKind.Player => "His player report is dropped; the weeks he has not used are refunded.",
            ScoutJobKind.Search => "He reports the players found so far; the weeks not yet started are refunded.",
            ScoutJobKind.Opposition => "You get no opposition reports until you send another scout.",
            _ => ""
        };

        /// <summary>İşi olan scouta yeni iş: "X is on a search (…)." — devam edilsin mi; Yes → onYes, No → onNo.</summary>
        public static void Busy(Club club, Staff x, string newJob, Action onYes, Action onNo = null)
        {
            UIShell.Instance.Confirm("Scout busy", $"{x.Name} {Boot.Session.ScoutJobText(club, x)}.", $"Stop that and {newJob}? {EndText(club, x)}", onYes, "Yes", "No", onNo);
        }

        private static void Done(CommandResult r)
        {
            UIShell.Instance.Toast(r.Message);
            if (r.Ok) { UIShell.Instance.Rebuild(); UIShell.Instance.RefreshTopbarPublic(); }
        }

        /// <summary>Scoutun sağ tık menüsü (PlayerMenu.ShowItems — oyuncu menüsünün görünümü): arama penceresi o scoutla, rakip analizine atama, işi bitirme. Zaten yaptığı iş soluk ve
        /// tıklanmaz (ipucunda nedeni, sayısız).</summary>
        public static List<(string text, Action act, string why)> MenuItems(Club club, Staff x)
        {
            var kind = ScoutJobs.KindOf(club, x.Id);
            return new List<(string, Action, string)>
            {
                ("Send on a Search…", () => OpenSearch(x), null),
                ("Opposition Reports", kind == ScoutJobKind.Opposition ? (Action)null : () => Opposition(x), "He already prepares your opposition reports"),
                ("Stop Assignment", kind == ScoutJobKind.General ? (Action)null : () => Stop(x), "He is on general scouting"),
            };
        }

        /// <summary>Rakip analizine atar — rakip raporunu o hazırlar (işi varsa önce sorar).</summary>
        public static void Opposition(Staff x)
        {
            var club = Boot.MyClub; if (club == null || x == null) return;
            void Go(bool replace) => Done(Boot.Send(new ScoutJobCommand { Job = ScoutJobAction.Opposition, ScoutId = x.Id, Replace = replace }));
            if (ScoutJobs.IsGeneral(club, x.Id)) Go(false);
            else Busy(club, x, "prepare your opposition reports", () => Go(true));
        }

        /// <summary>Scoutun işini bitirir: genel taramaya alır (önce sorar).</summary>
        public static void Stop(Staff x)
        {
            var club = Boot.MyClub; if (club == null || x == null || ScoutJobs.IsGeneral(club, x.Id)) return;
            UIShell.Instance.Confirm("Stop assignment", $"Move {x.Name} back to general scouting?", EndText(club, x),
                () => Done(Boot.Send(new ScoutJobCommand { Job = ScoutJobAction.General, ScoutId = x.Id })));
        }

        /// <summary>SCOUT SEARCH penceresi (talimatlı arama). scout verilirse o seçili açılır; verilmezse son seçilen ya da genel taramadaki en iyi scout.</summary>
        public static void OpenSearch(Staff scout = null)
        {
            var w = Boot.World; var club = Boot.MyClub; if (w == null || club == null) return;
            var scouts = StaffEffects.Scouts(w, club).OrderBy(x => ScoutJobs.IsGeneral(club, x.Id) ? 0 : 1).ToList();   // genel taramadakiler önce (en iyisi başta), sonra işi olanlar
            if (scouts.Count == 0) { UIShell.Instance.Toast("You have no scouts"); return; }
            var weeks = (GameConfig.Current.ScoutSearchWeeks ?? new[] { 4 }).ToList();
            if (_draft == null)
            {
                _draft = new Draft { Country = club.Country ?? "", League = club.LeagueKey ?? "", Continent = ScoutJobs.Continent(club.Country), Weeks = weeks.Contains(4) ? 4 : weeks[0] };
                if (string.IsNullOrEmpty(_draft.Continent)) _draft.Continent = ScoutJobs.Continents[0];
            }
            if (scout != null) _draft.ScoutId = scout.Id;
            if (!scouts.Any(x => x.Id == _draft.ScoutId)) _draft.ScoutId = scouts[0].Id;
            if (!weeks.Contains(_draft.Weeks)) _draft.Weeks = weeks[0];
            Build(_draft, scouts, weeks);
        }

        private static void Build(Draft d, List<Staff> scouts, List<int> weeks)
        {
            var w = Boot.World; var club = Boot.MyClub;
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.AddToClassList("pf-card"); card.AddToClassList("sj-card");
            var title = new Label("SCOUT SEARCH"); title.AddToClassList("modal-title"); title.AddToClassList("pf-title"); card.Add(title);
            var body = new VisualElement(); body.AddToClassList("row"); body.AddToClassList("pf-body"); card.Add(body);
            Label cost = new Label(), warn = new Label();

            // ---- Sol sütun: scout, mevkiler, yaş ----
            var left = new VisualElement(); left.AddToClassList("pf-col"); left.AddToClassList("pf-left"); body.Add(left);
            left.Add(Cap("SCOUT"));
            var sdd = new DropdownField(scouts.Select(x => ScoutLabel(club, x)).ToList(), Math.Max(0, scouts.FindIndex(x => x.Id == d.ScoutId)));
            sdd.AddToClassList("years-dd"); sdd.AddToClassList("tac-dd"); sdd.AddToClassList("sj-scout-dd");
            sdd.RegisterValueChangedCallback(_ => { d.ScoutId = scouts[Math.Max(0, Math.Min(scouts.Count - 1, sdd.index))].Id; Refresh(); });
            left.Add(sdd);

            left.Add(Cap("POSITIONS"));
            var pitch = new VisualElement(); pitch.AddToClassList("pf-pitch");
            foreach (var cls in new[] { "pf-half", "pf-circle", "pf-box-top", "pf-box-bottom", "pf-goal-top", "pf-goal-bottom" }) { var l = new VisualElement { pickingMode = PickingMode.Ignore }; l.AddToClassList(cls); pitch.Add(l); }
            var posNote = new Label(); posNote.AddToClassList("pf-note");
            void RefreshPos()
            {
                foreach (var ch in pitch.Children()) if (ch.userData is Position p) ch.EnableInClassList("on", d.Positions.Contains(p));
                posNote.text = d.Positions.Count == 0 ? "Any position — click the dots to pick" : string.Join(", ", Dots.Where(x => d.Positions.Contains(x.pos)).Select(x => x.code));
            }
            foreach (var dot in Dots)
            {
                var e = new VisualElement { userData = dot.pos, tooltip = $"{dot.code} — {PositionFormat.LongName(dot.pos)}" }; e.AddToClassList("pf-dot");
                e.style.left = new Length(dot.x, LengthUnit.Percent); e.style.top = new Length(dot.y, LengthUnit.Percent);
                var p = dot.pos; e.RegisterCallback<ClickEvent>(_ => { if (!d.Positions.Remove(p)) d.Positions.Add(p); RefreshPos(); });
                pitch.Add(e);
            }
            left.Add(pitch); left.Add(posNote); RefreshPos();

            left.Add(Cap("AGED BETWEEN"));
            var ages = Enumerable.Range(PlayerFilter.AgeLo, PlayerFilter.AgeHi - PlayerFilter.AgeLo + 1).Select(a => a.ToString()).ToList();
            DropdownField minDd = null, maxDd = null;
            VisualElement AgeRow(bool isMin)
            {
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("pf-age-row");
                var dd = new DropdownField(ages, (isMin ? d.AgeMin : d.AgeMax) - PlayerFilter.AgeLo); dd.AddToClassList("years-dd"); dd.AddToClassList("tac-dd"); dd.AddToClassList("pf-dd");
                dd.RegisterValueChangedCallback(ev => { int v = int.Parse(ev.newValue); if (isMin) { d.AgeMin = v; if (d.AgeMax < v) { d.AgeMax = v; maxDd.SetValueWithoutNotify(v.ToString()); } } else { d.AgeMax = v; if (d.AgeMin > v) { d.AgeMin = v; minDd.SetValueWithoutNotify(v.ToString()); } } });
                row.Add(dd);
                var minus = new Button(() => { int v = Math.Max(PlayerFilter.AgeLo, (isMin ? d.AgeMin : d.AgeMax) - 1); dd.value = v.ToString(); }) { text = "−" }; minus.AddToClassList("pf-step"); row.Add(minus);
                var plus = new Button(() => { int v = Math.Min(PlayerFilter.AgeHi, (isMin ? d.AgeMin : d.AgeMax) + 1); dd.value = v.ToString(); }) { text = "+" }; plus.AddToClassList("pf-step"); row.Add(plus);
                if (isMin) minDd = dd; else maxDd = dd;
                return row;
            }
            left.Add(AgeRow(true)); left.Add(AgeRow(false));

            // ---- Sağ sütun: bölge, seviye, potansiyel, bonservis, sözleşme, süre ----
            var right = new VisualElement(); right.AddToClassList("pf-col"); right.AddToClassList("pf-right"); body.Add(right);
            right.Add(Cap("REGION"));
            var keyRow = new VisualElement(); keyRow.AddToClassList("row"); keyRow.AddToClassList("pf-age-row"); keyRow.style.marginTop = 6;
            var countries = w.Clubs.Select(c => c.Country).Where(c => !string.IsNullOrEmpty(c)).Distinct().OrderBy(c => c, StringComparer.Ordinal).ToList();
            var leagues = w.Clubs.Where(c => !string.IsNullOrEmpty(c.LeagueKey)).GroupBy(c => c.LeagueKey)
                .Select(g => (key: g.Key, name: $"{(string.IsNullOrEmpty(g.First().LeagueName) ? g.Key : g.First().LeagueName)} ({g.First().Country})", country: g.First().Country ?? ""))
                .OrderBy(x => x.country, StringComparer.Ordinal).ThenBy(x => x.name, StringComparer.Ordinal).ToList();
            void RefreshKey()
            {
                keyRow.Clear();
                List<string> items; int idx; Action<int> set;
                switch (d.Region)
                {
                    case ScoutSearchRegion.Continent: items = ScoutJobs.Continents.ToList(); idx = items.IndexOf(d.Continent); set = i => d.Continent = items[i]; break;
                    case ScoutSearchRegion.Country: items = countries; idx = items.IndexOf(d.Country); set = i => d.Country = items[i]; break;
                    case ScoutSearchRegion.League: items = leagues.Select(x => x.name).ToList(); idx = leagues.FindIndex(x => x.key == d.League); set = i => d.League = leagues[i].key; break;
                    default: keyRow.style.display = DisplayStyle.None; return;
                }
                keyRow.style.display = DisplayStyle.Flex;
                if (items.Count == 0) return;
                if (idx < 0) { idx = 0; set(0); }
                var dd = new DropdownField(items, idx); dd.AddToClassList("years-dd"); dd.AddToClassList("tac-dd"); dd.AddToClassList("sj-key-dd");
                dd.RegisterValueChangedCallback(_ => { if (dd.index >= 0) set(dd.index); });
                keyRow.Add(dd);
            }
            right.Add(Segments(RegionLabels, null, () => (int)d.Region, v => { d.Region = (ScoutSearchRegion)v; RefreshKey(); Refresh(); }));
            right.Add(keyRow); RefreshKey();
            right.Add(Cap("CURRENT ABILITY"));
            right.Add(StarRange(() => d.CaMin, v => d.CaMin = v, () => d.CaMax, v => d.CaMax = v));
            right.Add(Cap("POTENTIAL ABILITY"));
            right.Add(StarRange(() => d.PaMin, v => d.PaMin = v, () => d.PaMax, v => d.PaMax = v));
            right.Add(Cap("CONTRACT"));
            right.Add(Segments(ContractLabels, ContractTips, () => (int)d.Contract, v => d.Contract = (ScoutSearchContract)v));
            {
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("pf-age-row"); row.style.marginTop = 12;
                var fl = new Label("Maximum fee"); fl.AddToClassList("pf-lbl"); row.Add(fl);
                var fdd = new DropdownField(FeeLabels.ToList(), Math.Max(0, Math.Min(FeeLabels.Length - 1, d.FeeIdx))) { tooltip = "Players your scouts value above this are left out" };
                fdd.AddToClassList("years-dd"); fdd.AddToClassList("tac-dd"); fdd.AddToClassList("pf-dd"); fdd.AddToClassList("pf-dd-wide");
                fdd.RegisterValueChangedCallback(_ => d.FeeIdx = Math.Max(0, fdd.index));
                row.Add(fdd); right.Add(row);
            }
            right.Add(Cap("WEEKS"));
            right.Add(Segments(weeks.Select(x => x.ToString()).ToArray(), null, () => weeks.IndexOf(d.Weeks), v => { d.Weeks = weeks[v]; Refresh(); }));
            cost.AddToClassList("sj-cost"); right.Add(cost);
            warn.AddToClassList("sj-warn"); right.Add(warn);

            // ---- Alt şerit ----
            var foot = new VisualElement(); foot.AddToClassList("row"); foot.AddToClassList("pf-foot"); card.Add(foot);
            var clear = new Button(() =>
            {
                var keep = d.ScoutId; var nd = new Draft { ScoutId = keep, Country = club.Country ?? "", League = club.LeagueKey ?? "", Continent = ScoutJobs.Continent(club.Country), Weeks = weeks.Contains(4) ? 4 : weeks[0] };
                if (string.IsNullOrEmpty(nd.Continent)) nd.Continent = ScoutJobs.Continents[0];
                _draft = nd; UIShell.Instance.CloseModal(); Build(nd, scouts, weeks);
            }) { text = "CLEAR" };
            clear.AddToClassList("tool-btn"); clear.AddToClassList("pf-clear"); foot.Add(clear);
            var sp = new VisualElement(); sp.AddToClassList("grow"); foot.Add(sp);
            var cancel = new Button(() => UIShell.Instance.CloseModal()) { text = "CANCEL" }; cancel.AddToClassList("tool-btn"); cancel.AddToClassList("pf-cancel"); foot.Add(cancel);
            var ok = new Button(() => Send(d, scouts, weeks)) { text = "✓  SEND SCOUT" }; ok.AddToClassList("setup-btn"); ok.AddToClassList("compact"); ok.AddToClassList("pf-ok"); foot.Add(ok);

            void Refresh()
            {
                var x = scouts.FirstOrDefault(s => s.Id == d.ScoutId);
                long fee = ScoutJobs.WeekFee(d.Region) * d.Weeks;
                cost.text = $"Costs {Money.Format(fee)} from your cash (you have {Money.Format(club.Balance)}).";
                bool busy = x != null && !ScoutJobs.IsGeneral(club, x.Id);
                warn.text = busy ? $"{x.Name} {Boot.Session.ScoutJobText(club, x)} — sending him ends that job." : "";
                warn.style.display = busy ? DisplayStyle.Flex : DisplayStyle.None;
            }
            Refresh();
            UIShell.Instance.ShowModal(card);
        }

        /// <summary>✓ SEND SCOUT: komut; scoutun işi varsa önce sorar (No → pencere aynı seçimlerle yeniden açılır).</summary>
        private static void Send(Draft d, List<Staff> scouts, List<int> weeks)
        {
            var club = Boot.MyClub; var x = scouts.FirstOrDefault(s => s.Id == d.ScoutId); if (club == null || x == null) return;
            string key = d.Region == ScoutSearchRegion.Continent ? d.Continent : d.Region == ScoutSearchRegion.Country ? d.Country : d.Region == ScoutSearchRegion.League ? d.League : "";
            CommandResult Go(bool replace) => Boot.Send(new ScoutJobCommand
            {
                Job = ScoutJobAction.Search, ScoutId = x.Id, Replace = replace, Weeks = d.Weeks, Positions = d.Positions.Select(p => (int)p).OrderBy(p => p).ToArray(),
                AgeMin = d.AgeMin, AgeMax = d.AgeMax, CaMin = d.CaMin, CaMax = d.CaMax, PaMin = d.PaMin, PaMax = d.PaMax, MaxFee = FeeValues[Math.Max(0, Math.Min(FeeValues.Length - 1, d.FeeIdx))],
                Contract = (int)d.Contract, Region = (int)d.Region, RegionKey = key,
            });
            void Result(CommandResult r) { if (r.Ok) { UIShell.Instance.CloseModal(); Done(r); } else UIShell.Instance.Toast(r.Message); }
            if (ScoutJobs.IsGeneral(club, x.Id)) { Result(Go(false)); return; }
            Busy(club, x, "start this search", () => { var r = Go(true); if (r.Ok) Done(r); else { UIShell.Instance.Toast(r.Message); Build(d, scouts, weeks); } }, () => Build(d, scouts, weeks));
        }

        private static Label Cap(string text) { var l = new Label(text); l.AddToClassList("pf-cap"); return l; }

        /// <summary>Yıldız min – max listeleri (FILTER penceresinin CA / PA satırı gibi): Any · 1★ … 5★. Biri ötekini geçerse öteki ona eşitlenir (yaş satırı gibi).</summary>
        private static VisualElement StarRange(Func<int> getMin, Action<int> setMin, Func<int> getMax, Action<int> setMax)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("pf-age-row");
            var labels = StarHalves.Select(StarLabel).ToList();
            int Idx(int h) => Math.Max(0, Array.IndexOf(StarHalves, h));
            var minDd = new DropdownField(labels, Idx(getMin())); var maxDd = new DropdownField(labels, Idx(getMax()));
            foreach (var dd in new[] { minDd, maxDd }) { dd.AddToClassList("years-dd"); dd.AddToClassList("tac-dd"); dd.AddToClassList("pf-dd"); }
            minDd.RegisterValueChangedCallback(_ =>
            {
                int v = StarHalves[Math.Max(0, minDd.index)]; setMin(v);
                if (v > 0 && getMax() > 0 && getMax() < v) { setMax(v); maxDd.SetValueWithoutNotify(StarLabel(v)); }
            });
            maxDd.RegisterValueChangedCallback(_ =>
            {
                int v = StarHalves[Math.Max(0, maxDd.index)]; setMax(v);
                if (v > 0 && getMin() > v) { setMin(v); minDd.SetValueWithoutNotify(StarLabel(v)); }
            });
            row.Add(minDd);
            var dash = new Label("–"); dash.AddToClassList("pf-dash"); row.Add(dash);
            row.Add(maxDd);
            return row;
        }

        /// <summary>Seçim şeridi (FILTER penceresindeki gibi; seçili olan turuncu), isteğe bağlı ipuçlarıyla.</summary>
        private static VisualElement Segments(string[] labels, string[] tips, Func<int> get, Action<int> set)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("pf-seg-row");
            var btns = new List<Button>();
            for (int i = 0; i < labels.Length; i++)
            {
                int v = i; var b = new Button(() => { for (int k = 0; k < btns.Count; k++) btns[k].EnableInClassList("on", k == v); set(v); }) { text = labels[i] };
                if (tips != null && i < tips.Length) b.tooltip = tips[i];
                b.AddToClassList("pf-seg"); b.AddToClassList("sj-seg"); b.EnableInClassList("on", get() == i); btns.Add(b); row.Add(b);
            }
            return row;
        }
    }
}
