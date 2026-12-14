using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using UnityEngine.UIElements;

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// STAFF › COACHING — koç işleri tablosu (karar; tasarım §7.0 "Koç işleri", §11 "Staff"; FM'in Set Coach Assignments ekranı; kurallar Sim.CoachJobs):
    /// satırlarda kulübün koçları (bayrak + ad, altında türü — genel koçlar türüne ve kalitesine göre, sonra kaleci ve kondisyon koçları), sütunlarda sekiz iş. Hücre: işaret kutusu + koçun
    /// o işteki yıldızı (nitelik / 4 × emek — birden çok işe bakan koçun yıldızı düşer); işaretli olmayan kutunun yanında yıldız yoktur (karar); rolünün alamadığı iş boştur. Koçun son
    /// işi kapatılamaz (Youth da iş sayılır — komut reddeder, kutu eski haline döner).
    /// Altta sabit iki satır: COACH WORKLOAD (Light · Average · Heavy — işe atanan koçların kadroya yetişmesi) ve RATING (işin yıldızı: antrenman çarpanı bundan çıkar).
    /// Üstte ASK ASSISTANT TO ASSIGN (oyun dengeli dağıtır). Kutu CoachJobCommand gönderir; tablo yerinde yenilenir (kaydırma korunur).
    /// Sağda KOÇ KARTI (karar: iş dağıtırken nitelikler göz önünde olsun): seçili koçun adı, türü, kalite yıldızı ve nitelikleri (Staff.ShownAttrs — renkli sayı; rolünün ana nitelikleri kalın).
    /// Koçun satırına tıklanınca (satırın her yeri — kutular dâhil) o koç seçilir ve satırı vurgulanır; sekme ilk koç seçili açılır, seçim sekmeye dönünce korunur.
    /// </summary>
    internal static class CoachingPanel
    {
        private static GameBootstrap Boot => GameBootstrap.Instance;
        // Sütun sırası (FM'deki gibi: saha işleri, sonra kaleci ve kondisyon) — yalnız arayüz
        private static readonly CoachJob[] Cols = { CoachJob.Attacking, CoachJob.Defending, CoachJob.Possession, CoachJob.Technical, CoachJob.Tactical, CoachJob.Youth, CoachJob.Goalkeeping, CoachJob.Physical };
        private const int StarSize = 10;   // yalnız arayüz
        private static int s_sel = -1;     // koç kartında gösterilen koç (yalnız arayüz; sekmeye dönünce korunur)

        public static VisualElement Build(Club club)
        {
            var w = Boot.World;
            var root = new VisualElement(); root.AddToClassList("cj-table");
            if (w.Draft.Active) { var l = new Label("Coaching assignments open once the draft is over"); l.AddToClassList("muted"); root.Add(l); return root; }
            if (!w.StaffOf(club).Any(CoachJobs.InTable)) { var l = new Label("You have no coaches — hire them on the Hire tab"); l.AddToClassList("muted"); root.Add(l); return root; }

            var tools = new VisualElement(); tools.AddToClassList("row"); tools.AddToClassList("tools");
            var sp = new VisualElement(); sp.AddToClassList("grow"); tools.Add(sp);
            var auto = new Button { text = "ASK ASSISTANT TO ASSIGN", tooltip = "Your assistant spreads the coaches over the jobs" }; auto.AddToClassList("setup-btn"); auto.AddToClassList("compact"); tools.Add(auto);
            root.Add(tools);

            var head = new VisualElement(); head.AddToClassList("cj-head");
            var hn = new Label("COACH"); hn.AddToClassList("cj-hcell"); hn.AddToClassList("cj-name-col"); head.Add(hn);
            foreach (var j in Cols) { var h = new Label(CoachJobs.Label(j).ToUpperInvariant()) { tooltip = Staff.AttrLabel(CoachJobs.AttrOf(j)) }; h.AddToClassList("cj-hcell"); h.AddToClassList("cj-cell"); head.Add(h); }

            var sv = new ScrollView(ScrollViewMode.Vertical); sv.AddToClassList("cj-body");
            var foot = new VisualElement(); foot.AddToClassList("cj-foot");
            // tablo solda (başlık, kayan satırlar, alt şerit), koç kartı sağda
            var wrap = new VisualElement(); wrap.AddToClassList("cj-wrap");
            var main = new VisualElement(); main.AddToClassList("cj-main"); main.Add(head); main.Add(sv); main.Add(foot);
            var side = new VisualElement(); side.AddToClassList("cj-side");
            wrap.Add(main); wrap.Add(side); root.Add(wrap);

            void Side(Staff x)
            {
                side.Clear(); side.style.display = x == null ? DisplayStyle.None : DisplayStyle.Flex;
                if (x == null) return;
                var hd = new VisualElement(); hd.AddToClassList("row"); hd.style.alignItems = Align.Center;
                var fl = new VisualElement(); fl.AddToClassList("flag"); Flags.Set(fl, x.Nation); hd.Add(fl);
                var ht = new VisualElement(); ht.style.marginLeft = 8; ht.style.flexShrink = 1;
                var hnm = new Label(x.Name); hnm.AddToClassList("cj-name"); ht.Add(hnm);
                var htp = new Label(CoachJobs.TypeLabel(x)); htp.AddToClassList("cj-type"); ht.Add(htp);
                hd.Add(ht); side.Add(hd);
                var st = Page.StarsOf(x.Stars, StarSize + 2); st.AddToClassList("cj-side-stars"); side.Add(st);
                var keyAttrs = Staff.KeyAttrs(x.Role);
                foreach (var a in Staff.ShownAttrs(x.Role))
                {
                    int v = x[a]; bool key = Array.IndexOf(keyAttrs, a) >= 0;
                    var ar = new VisualElement(); ar.AddToClassList("cj-arow");
                    var al = new Label(Staff.AttrLabel(a)); al.AddToClassList("cj-alabel"); if (key) al.AddToClassList("key"); ar.Add(al);
                    var av = new Label(v.ToString()); av.AddToClassList("cj-aval"); av.AddToClassList(v >= 16 ? "attr-hi" : v >= 10 ? "attr-mid" : "attr-lo"); if (key) av.AddToClassList("key"); ar.Add(av);
                    side.Add(ar);
                }
            }

            void Fill()
            {
                var off = sv.scrollOffset;
                sv.Clear(); foot.Clear();
                var map = CoachJobs.Map(w, club);
                var coaches = w.StaffOf(club).Where(CoachJobs.InTable).OrderBy(CoachJobs.TypeOrder).ThenByDescending(x => x.Quality).ThenBy(x => x.Name).ToList();
                if (!coaches.Any(c => c.Id == s_sel)) s_sel = coaches.Count > 0 ? coaches[0].Id : -1;   // seçili koç ayrıldıysa / ilk açılış: listenin ilki
                Side(coaches.FirstOrDefault(c => c.Id == s_sel));
                foreach (var x in coaches)
                {
                    int mask = map.TryGetValue(x.Id, out int m) ? CoachJobs.Clean(x, m) : 0;
                    var row = new VisualElement(); row.AddToClassList("cj-row"); row.EnableInClassList("sel", x.Id == s_sel);
                    var nc = new VisualElement(); nc.AddToClassList("cj-name-col"); nc.AddToClassList("row"); nc.style.alignItems = Align.Center;
                    int pickId = x.Id; row.RegisterCallback<ClickEvent>(_ => { if (s_sel != pickId) { s_sel = pickId; root.schedule.Execute(Fill); } });   // satıra tık (her yeri): koç kartı bu koçu gösterir, satır vurgulanır (satırlar olay bittikten sonra yeniden kurulur)
                    var flag = new VisualElement(); flag.AddToClassList("flag"); Flags.Set(flag, x.Nation); nc.Add(flag);
                    var nt = new VisualElement(); nt.style.marginLeft = 8; nt.style.flexShrink = 1;
                    var name = new Label(x.Name); name.AddToClassList("cj-name"); nt.Add(name);
                    var type = new Label(CoachJobs.TypeLabel(x)); type.AddToClassList("cj-type"); nt.Add(type);
                    nc.Add(nt); row.Add(nc);
                    foreach (var j in Cols)
                    {
                        var cell = new VisualElement(); cell.AddToClassList("cj-cell");
                        if (CoachJobs.Can(x, j))
                        {
                            bool on = CoachJobs.Has(mask, j); int attr = x[CoachJobs.AttrOf(j)];
                            var tg = new Toggle { value = on }; tg.AddToClassList("cj-toggle");
                            var job = j; var who = x;
                            tg.RegisterValueChangedCallback(e =>
                            {
                                var r = Boot.Send(new CoachJobCommand { Op = CoachJobOp.Set, StaffId = who.Id, Job = (int)job, On = e.newValue });
                                if (!string.IsNullOrEmpty(r.Message)) UIShell.Instance.Toast(r.Message);
                                root.schedule.Execute(Fill);   // kutunun kendi olayı bittikten sonra (satırlar yeniden kurulur)
                            });
                            cell.Add(tg);
                            if (on) cell.Add(Page.StarsOf(CoachJobs.CoachStars(attr, CoachJobs.Share(mask)), StarSize));   // yıldız yalnız işaretli işte (bugünkü emeğiyle)
                        }
                        row.Add(cell);
                    }
                    sv.Add(row);
                }
                // Alt şerit: yük ve işin yıldızı
                var loadRow = new VisualElement(); loadRow.AddToClassList("cj-frow");
                var ll = new Label("COACH WORKLOAD"); ll.AddToClassList("cj-flabel"); ll.AddToClassList("cj-name-col"); loadRow.Add(ll);
                var rateRow = new VisualElement(); rateRow.AddToClassList("cj-frow");
                var rl = new Label("RATING"); rl.AddToClassList("cj-flabel"); rl.AddToClassList("cj-name-col"); rateRow.Add(rl);
                foreach (var j in Cols)
                {
                    double q = CoachJobs.Quality(w, club, j, map, CoachJobs.Players(w, club, j), out _, out _, out double load);
                    string lbl = CoachJobs.LoadLabel(load);
                    var lc = new VisualElement(); lc.AddToClassList("cj-cell");
                    var dot = new VisualElement(); dot.AddToClassList("cj-dot"); if (lbl.Length > 0) dot.AddToClassList(lbl.ToLowerInvariant()); lc.Add(dot);
                    var lt = new Label(lbl.Length > 0 ? lbl : "Nobody"); lt.AddToClassList("cj-load"); if (lbl.Length == 0) lt.AddToClassList("dim"); lc.Add(lt);
                    loadRow.Add(lc);
                    var rc = new VisualElement(); rc.AddToClassList("cj-cell"); rc.Add(Page.StarsOf(CoachJobs.Stars(q), StarSize + 1)); rateRow.Add(rc);
                }
                foot.Add(loadRow); foot.Add(rateRow);
                sv.schedule.Execute(() => sv.scrollOffset = off);
            }
            void Send(CoachJobOp op)
            {
                var r = Boot.Send(new CoachJobCommand { Op = op });
                if (!string.IsNullOrEmpty(r.Message)) UIShell.Instance.Toast(r.Message);
                Fill();
            }
            auto.clicked += () => Send(CoachJobOp.Auto);
            Fill();
            return root;
        }
    }
}
