using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using SuperLig.Core.Sim;
using UnityEngine;
using UnityEngine.UIElements;
using Position = SuperLig.Core.Model.Position;   // UIElements.Position ile çakışmayı önler

namespace SuperLig.Game.Pages
{
    /// <summary>
    /// TACTICS › Overview (ilk sürüm: yalnızca diziliş ve kadro; stil/mentalite/talimatlar sonra). Solda yeşil saha — 6 satır, 24 olası yer
    /// (forvet STL·STC·STR · WL·AMCL·AMC·AMCR·WR · ML·MCL·MC·MCR·MR · WBL·DML·DMC·DMR·WBR · DL·DCL·DC·DCR·DR · GK), 11'i dolu; ortada yedekler — sıradaki maçın sınırı kadar yer (Avrupa S1…S12, öbürleri S1…S9); sağda kadro tablosu.
    /// Etkileşim yalnızca SÜRÜKLE-BIRAK: saha kartı, yedek satırı ya da tablodaki bir satır tutulup başka bir kartın / bir yerin / bir yedek slotunun üstüne bırakılır
    /// (doluysa yer değişir, boşsa taşınır; diziliş = dolu yerler). Boş yerler normalde görünmez, sürükleme başlayınca halkalar belirir. Tek tık (sahada, yedekte, tabloda) oyuncu sayfasını açar;
    /// sağ tık oyuncuyu kadro dışına alır. Sahanın SOLUNDA dikey TACTIC kartı: 3 taktik yuvası (Club.Tactics; her birinin stili, mentalitesi, dizilişi/kadrosu ve aşinalığı var),
    /// aşinalık çubuğu, STYLE / MENTALITY / FORMATION açılır listeleri ve AUTO PICK — saha böylece gerçek oranına yakın dar ve uzun kalır. Hamleler LineupCommand / TacticCommand ile çekirdeğe gider.
    /// Oyun başında üç yuva da KURULMAMIŞTIR ("+", Tactic.Lineup null): saha boş, diziliş "----", tablo sürüklenmez; diziliş seçilince (ya da AUTO PICK) yuva o dizilişin en güçlü kadrosuyla kurulur
    /// ve numarasını alır. En az bir yuva kurulmadan gün ilerlemez ("Set your tactics"); maç günü etkin yuva kurulmamışsa maça çıkılmaz.
    /// </summary>
    public sealed class TacticsPage : Page
    {
        private static string _emptyRepaired;   // boş kadro onarımı yapılan gün:koltuk
        public override string Id => "tactics";
        public override string Title => "Tactics";
        public override string Icon => "◈";
        public override IReadOnlyList<string> Tabs => new[] { "Overview" };

        // Sürükle-bırak: bırakma hedefleri (eleman → yer kodu), hayalet kart, sürüklenen oyuncu
        private readonly List<(VisualElement el, string code)> _targets = new List<(VisualElement, string)>();
        /// <summary>Kadro tablosu bırakma hedefi olarak: satırın oyuncusunun yeri (yedek satırı → o yedek yeri, ilk 11 satırı → o saha yeri, kadro dışı satır ya da boşluk → ilk boş yedek yeri). Ayrı SUBS paneli yok.</summary>
        private MultiColumnListView _table; private Func<UnityEngine.Vector2, int> _tableRowAt; private Func<UnityEngine.Vector2, string> _tableCodeAt;
        private readonly PlayerCols.SortState _sort = new PlayerCols.SortState();   // kadro tablosunun sütun sıralaması

        /// <summary>Kadro tablosunun sıralama anahtarları (Squad sayfasıyla aynı küme): PKD iki yönde de yer sırası (diziliş düzeni), INF, CA (yerdeki yıldız / CA), CON, SHP, MOR, son 5, APPS, GLS, AST, AV RAT…</summary>
        private Dictionary<string, Func<Player, IComparable>> SquadKeys(Lineup lu)
        {
            var k = PlayerCols.DefaultKeys();
            k["pkd"] = p => _sort.Descending ? -Lineup.Order(SquadPage.MatchSlot(lu, p.Id, _benchLim)) : Lineup.Order(SquadPage.MatchSlot(lu, p.Id, _benchLim));   // sıradaki maçın kağıdı (yurt içinde S10–S12 kadro dışıyla)
            k["inf"] = p => SquadPage.InfKey(p);   // kartlar sıradaki resmî maçın grubunda, kayıt sıradaki maçın yarışmasında
            k["ca"] = p => { var code = lu.SlotOf(p.Id); return Lineup.IsPitchCode(code) ? PositionFit.StarsAtSlot(p, code) : Knowledge.CaRange(World, MyClub, p).high; };
            k["con"] = p => p.Condition; k["shp"] = p => p.Sharpness; k["mor"] = p => p.MoralePts;
            k["l5"] = p => p.AvgRatingLast(5); k["l5av"] = p => p.AvgRatingLast(5); k["apps"] = p => p.Apps; k["gls"] = p => p.Goals; k["ast"] = p => p.Assists; k["avr"] = p => p.AvgRating;
            return k;
        }
        private VisualElement _page, _pitch, _ghost;
        /// <summary>Sıradaki maçın yedek sınırı (GameSession.BenchLimit: lig, FA Cup, hazırlık 9 · Avrupa 12): kadro tablosu bunu aşan yedek yerini (yurt içinde S10–S12) kadro dışı gösterir ("–", SquadPage.MatchSlot).</summary>
        private int _benchLim = Lineup.BenchSize;
        private int _dragId = -1; private bool _dragging; private UnityEngine.Vector2 _downPos;

        /// <summary>Sütun enleri: soldaki TACTIC kartı (maç günü altında WIN BONUS) ve LINEUP paneli (saha 604 × 720 px — USS .tac-pitch-lg); kadro tablosu kalan yeri alır.</summary>
        private const float LeftW = 192f, LineupW = 624f;
        /// <summary>Saha kartının üstündeki forma (FM gibi): kare boy ve kartın üst kenarına binme payı (px; az — üst şeritteki mevki kodu açıkta kalır).</summary>
        private const float KitSize = 44f, KitOverlap = 3f;
        /// <summary>Yedek şeridindeki formalar (kartlar küçük: 92 × 42): boy ve binme payı; her yedek kartının üstünde forma kadar boşluk (BenchKit − KitOverlap) bırakılır, şerit sıraları hizalı kalsın diye boş yerde de.</summary>
        private const float BenchKit = 36f;
        /// <summary>Saha kartının eni (USS .tac-card-lg ile aynı): beşli hatta kartlar arası 121 px — 13 px boşluk kalır. Sürüklerken çakışma eşiği buradan: (kart yarısı + halka yarıçapı 12,5 px) / saha eni.</summary>
        private const float CardW = 108f, ClashPct = (CardW / 2f + 12.5f) / (LineupW - 20f) * 100f;
        private static readonly float[] ColX = { 10f, 30f, 50f, 70f, 90f };
        /// <summary>Satırların dikey yeri (%): formalı kart (forma kartın üstünde, KitSize − KitOverlap) en üst satırda sahanın içinde kalsın diye 2 puan aşağıda başlar — 11 … 93; satırlar arası %16,5 (119 px).</summary>
        private static readonly float[] RowY = { 11f, 27.5f, 44f, 60.5f, 77f, 93f };

        // ---------- Geri alma (UNDO) ----------
        /// <summary>Sayfaya girişten beri yapılan hamlelerin öncesi (en yeni sonda): etkin yuva | stil | mentalite | kadro ("id:yer;…"). Sayfaya her girişte ve gün değişince boşalır;
        /// talimatlar (kendi penceresinde RESET var) girmez. Her geri alma bir hamleyi geri sarar.</summary>
        private readonly List<string> _undo = new List<string>();
        private DateTime _undoDay;
        private const int UndoMax = 100;

        public override void OnShow() { _undo.Clear(); _undoDay = World?.Calendar.Today ?? default; }

        private static string Pack(Lineup lu) => lu == null ? "" : string.Join(";", lu.Slots.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}:{kv.Value}").Concat(lu.Vacant.OrderBy(v => v, StringComparer.Ordinal).Select(v => "v:" + v)));   // "v:yer": dizilişin boş yeri (Lineup.Vacant)
        private static string Snap(Club c) { var t = c.Tactic; return $"{c.ActiveTactic}|{t.Style}|{t.Mentality}|{Pack(c.Lineup)}|{string.Join(",", Lineup.Pitch.Select(s => t.Roles.At(s.Code)))}"; }

        /// <summary>Kadro / taktik hamlesini gönderir; başarılıysa önceki hali geri alma yığınına yazar (aynı hal üst üste yazılmaz).</summary>
        private CommandResult Do(Command cmd)
        {
            var club = MyClub; if (_undoDay != World.Calendar.Today) { _undo.Clear(); _undoDay = World.Calendar.Today; }
            string before = Snap(club);
            var r = Boot.Send(cmd);
            if (r.Ok && (_undo.Count == 0 || _undo[_undo.Count - 1] != before) && Snap(club) != before)
            {
                _undo.Add(before); if (_undo.Count > UndoMax) _undo.RemoveAt(0);
            }
            return r;
        }

        /// <summary>Son hamleyi geri alır: gerekirse önce etkin yuva, sonra stil, mentalite ve kadro (LineupOp.Restore) eski haline döner.</summary>
        private void Undo()
        {
            var club = MyClub; string cur = Snap(club);
            while (_undo.Count > 0 && _undo[_undo.Count - 1] == cur) _undo.RemoveAt(_undo.Count - 1);
            if (_undo.Count == 0) { UIShell.Instance.Rebuild(); return; }
            var s = _undo[_undo.Count - 1]; _undo.RemoveAt(_undo.Count - 1);
            var f = s.Split(new[] { '|' }, 5);
            int slot = int.Parse(f[0]);
            CommandResult Fail(CommandResult r) { _undo.Clear(); UIShell.Instance.Toast("Cannot undo: " + r.Message); UIShell.Instance.Rebuild(); return r; }
            if (club.ActiveTactic != slot) { var r = Boot.Send(new TacticCommand { Op = TacticOp.Select, Slot = slot }); if (!r.Ok) { Fail(r); return; } }
            var t = club.Tactics[slot];
            if (t.Style.ToString() != f[1]) { var r = Boot.Send(new TacticCommand { Op = TacticOp.SetStyle, Slot = slot, Style = f[1] }); if (!r.Ok) { Fail(r); return; } }
            if (t.Mentality.ToString() != f[2]) { var r = Boot.Send(new TacticCommand { Op = TacticOp.SetMentality, Slot = slot, Mentality = f[2] }); if (!r.Ok) { Fail(r); return; } }
            if (Pack(club.Lineup) != f[3]) { var r = Boot.Send(new LineupCommand { Op = LineupOp.Restore, Slot = f[3] }); if (!r.Ok) { Fail(r); return; } }
            var jobs = f[4].Split(',');
            for (int i = 0; i < jobs.Length; i++)
            {
                int job = int.Parse(jobs[i]);
                if (t.Roles[i] == job) continue;
                var r = Boot.Send(new TacticCommand { Op = TacticOp.SetRole, Slot = slot, Instr = i, Level = job });
                if (!r.Ok) { Fail(r); return; }
            }
            UIShell.Instance.Rebuild();
        }

        public override VisualElement Build(string tab)
        {
            var club = MyClub;
            if (_undoDay != World.Calendar.Today) { _undo.Clear(); _undoDay = World.Calendar.Today; }
            _benchLim = Session.BenchLimit(club.Id);   // sıradaki maçın yedek sınırı: şerit, tablo (PKD) ve tabloya bırakma
            var page = new VisualElement(); page.AddToClassList("page"); page.style.flexGrow = 1;
            _page = page; _targets.Clear(); _ghost = null; _dragId = -1; _dragging = false; _slotPop = null; _table = null; _tableRowAt = null; _tableCodeAt = null; _formPop = null; _formBtn = null;
            page.RegisterCallback<PointerDownEvent>(e =>
            {
                if (_slotPop != null && !IsInside(e.target as VisualElement, _slotPop) && !InDd(e.target)) CloseSlotMenu();   // dışarı tıklayınca yer menüsü kapanır
                if (_formPop != null && !IsInside(e.target as VisualElement, _formPop) && !IsInside(e.target as VisualElement, _formBtn)) CloseFormationMenu();   // diziliş menüsü de (düğmenin kendisi açıp kapar)
            }, TrickleDown.TrickleDown);
            var players = World.PlayersOf(club).ToList();
            if (players.Count < 11) { page.Add(Placeholder("Tactics open once you have a squad (at least 11 players).")); return page; }
            // Kurulmamış yuva ("+", Tactic.Lineup null): saha boş, diziliş "----" — diziliş seçilince (ya da AUTO PICK) kurulur; kendiliğinden kurulmaz.
            // Kurulmuş ama sahada kimse yoksa (eski kayıt: kayıt yapılmadı diye boş kurulmuştu) gün ve koltuk başına bir kez AUTO PICK (yine boş çıkarsa döngüye girmesin)
            string repairKey = World.Calendar.Today.ToString("yyyyMMdd") + ":" + Boot.LocalSeat;
            if (club.Lineup != null && !club.Lineup.Slots.Values.Any(Lineup.IsPitchCode) && _emptyRepaired != repairKey) { _emptyRepaired = repairKey; Boot.Send(new LineupCommand { Op = LineupOp.AutoPick }); }
            bool blank = club.Lineup == null;
            var lu = club.Lineup ?? new Lineup();

            page.Add(HeaderRow(club, lu, blank));
            var body = new VisualElement(); body.AddToClassList("row"); body.style.flexGrow = 1;
            var md = Session.MatchToday(club.Id);
            if (md == null) body.Add(ControlsPanel(club, lu, blank));
            else
            {   // maç günü (GO TO MATCH'ten önceki son ekran): TACTIC kartının altında WIN BONUS
                var left = new VisualElement(); left.style.width = LeftW; left.style.flexShrink = 0; left.style.marginRight = 8;
                var cp = ControlsPanel(club, lu, blank); cp.style.marginRight = 0; left.Add(cp);
                var bw = BonusWidget(club, md); bw.style.marginTop = 8; left.Add(bw);
                body.Add(left);
            }
            body.Add(PitchPanel(club, lu, blank));
            body.Add(TablePanel(club, lu, players, blank));   // yedekler ayrı panelde değil: kadro tablosunda (PKD S1…S12, ilk 11'den kalın çizgiyle ayrılır); tabloya bırakmak yedek yapar
            page.Add(body);
            return page;
        }

        // ---------- Üst şerit: başlık, diziliş seçici, AUTO PICK, durum ----------
        private VisualElement HeaderRow(Club club, Lineup lu, bool blank)
        {
            var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("tools"); row.style.alignItems = Align.Center;
            var title = new Label("TACTICS"); title.AddToClassList("page-title"); title.style.marginBottom = 0; title.style.marginRight = 14; row.Add(title);
            // Maç günü: günün maçları sayfasına dönüş (akış adımı değişmez, üst düğme GO TO MATCH kalır) ve yanında rakip — amblem (yoksa renk rozeti), "v" / "at" + ad (tıklanınca kulüp sayfası), yarışma
            var md = Session.MatchToday(club.Id);
            if (md != null)
            {
                var back = new Button(() => UIShell.Instance.ShowPage("matchday")) { text = "‹  MATCH DAY" }; back.AddToClassList("tool-btn"); back.style.marginLeft = 0; back.style.marginRight = 12; row.Add(back);
                bool home = md.HomeClubId == club.Id; var opp = World.GetClub(home ? md.AwayClubId : md.HomeClubId);
                if (opp != null)
                {
                    var badge = ClubLogos.Badge(opp, 28); badge.style.flexShrink = 0; badge.style.marginRight = 8; row.Add(badge);
                    var who = new Label($"{(home ? "v" : "at")} {opp.DisplayName}"); who.AddToClassList("tac-opp"); who.AddToClassList("link");
                    var oc = opp; who.RegisterCallback<ClickEvent>(_ => UIShell.Instance.OpenClub(oc)); row.Add(who);
                    var comp = new Label(GameSession.CompetitionLabel(md.Competition)); comp.AddToClassList("muted"); comp.style.marginRight = 14; row.Add(CompLogos.Prefix(md.Competition, comp, 16));   // yarışmanın logosu adın solunda
                }
            }

            var spacer = new VisualElement(); spacer.AddToClassList("grow"); row.Add(spacer);
            var nm = Session.NextMatch(club.Id); var problems = lu.Problems(World, club, nm?.Competition, nm);   // enjeksiyon hakkı olan sakat sorun değil   // sıradaki maçın yarışmasına kayıtsız oyuncu da sorun (Registration)
            bool locked = Session.MatchReady(Boot.LocalSeat);   // GO TO MATCH'ten sonra: kadro / taktik kilitli (yalnız maç ekranından)
            if (blank && !locked) { problems.Clear(); problems.Add($"Tactic {club.ActiveTactic + 1} not set up"); }
            var status = new Label(locked ? "Locked — the squad is on its way to the match; changes only on the match screen" : problems.Count == 0 ? $"{lu.StarterCount} of 11 starters · {BenchFilled(lu, Session.BenchLimit(club.Id))} of {Session.BenchLimit(club.Id)} substitutes" : string.Join(" · ", problems));
            status.AddToClassList("muted"); if (problems.Count > 0 && !locked) status.style.color = AttrLow; if (locked) status.style.color = new Color(1f, 0.70f, 0.29f); row.Add(status);
            return row;
        }

        /// <summary>S1…S(lim) yerlerinden dolu olanların sayısı (sıradaki maçın kadrosuna giren yedekler).</summary>
        /// <summary>Yedek sınırı içinde dolu yedek yeri sayısı (S1…S{lim}) — durum satırı ve GO TO MATCH uyarısı (UIShell.OnContinue).</summary>
        internal static int BenchFilled(Lineup lu, int lim) { int n = 0; for (int i = 1; i <= lim; i++) if (lu.PlayerAt("S" + i).HasValue) n++; return n; }

        // ---------- Saha ----------
        private VisualElement PitchPanel(Club club, Lineup lu, bool blank)
        {
            // 624 px panelde 604 px en, 720 px boy (.tac-pitch-lg): 5'li satırda 80 px kartlar %10/30/50/70/90'da 121 px aralıkla (41 px boşluk), satırlar arası 119 px — kartın üstündeki formaya yer kalır
            var w = Widget("LINEUP", out var body, 0f); w.style.width = LineupW; w.style.flexShrink = 0;
            var pitch = new VisualElement(); pitch.AddToClassList("tac-pitch"); pitch.AddToClassList("tac-pitch-lg"); _pitch = pitch;
            // Çizgiler: orta çizgi, orta yuvarlak, ceza sahaları, kale alanları
            foreach (var cls in new[] { "tac-half", "tac-circle", "tac-box-top", "tac-box-bottom", "tac-six-top", "tac-six-bottom" }) { var l = new VisualElement(); l.AddToClassList(cls); l.pickingMode = PickingMode.Ignore; pitch.Add(l); }

            var x = CardPositions(lu); _cardBySlot.Clear();
            if (blank) { body.Add(pitch); return w; }   // kurulmamış yuva: boş saha (halka da yedek şeridi de yok)
            foreach (var slot in Lineup.Pitch)
            {
                var pid = lu.PlayerAt(slot.Code); bool vacant = !pid.HasValue && lu.IsVacant(slot.Code);   // dizilişin boş yeri: gri formalı boş kart (yer dizilişte kalır)
                VisualElement el = pid.HasValue ? PlayerCard(World.GetPlayer(pid.Value), slot, lu) : vacant ? VacantCard(slot) : EmptySlot(slot);
                if (pid.HasValue || vacant) _cardBySlot[slot.Code] = el;
                el.style.position = UnityEngine.UIElements.Position.Absolute;
                el.style.left = new Length((pid.HasValue || vacant) && x.TryGetValue(slot.Code, out var px) ? px : ColX[slot.Col], LengthUnit.Percent);
                el.style.top = new Length(RowY[slot.Row], LengthUnit.Percent);
                el.style.translate = new Translate(new Length(-50, LengthUnit.Percent), new Length(-50, LengthUnit.Percent));
                pitch.Add(el);
            }
            body.Add(pitch);
            body.Add(BenchStrip(club, lu));
            body.style.flexGrow = 1;   // panelin en altı: sahadaki on birin ortalamaları (aradaki boşluk itilir)
            var push = new VisualElement { pickingMode = PickingMode.Ignore }; push.style.flexGrow = 1; body.Add(push);
            body.Add(XiAverages(lu));
            return w;
        }

        /// <summary>LINEUP panelinin en altı: sahadaki oyuncuların ortalama yıldızı (kartlarındaki o yerdeki yıldız — StarRating.FromOvr(BestAtSlot)) ve ortalama yaşı.
        /// Kadro her değişince sayfa yeniden kurulur, değerler de; sahada kimse yoksa "–".</summary>
        private VisualElement XiAverages(Lineup lu)
        {
            var xi = new List<(Player p, PitchSlot slot)>();
            foreach (var slot in Lineup.Pitch) { var id = lu.PlayerAt(slot.Code); var p = id.HasValue ? World.GetPlayer(id.Value) : null; if (p != null) xi.Add((p, slot)); }
            return XiAveragesRow(xi);
        }
        /// <summary>Ortalama satırı (AVERAGE yıldız · AVERAGE AGE): Tactics sayfasının LINEUP paneli ve maç içi taktik penceresinin sahası (MatchPage — taslaktaki on bir) aynı satırı kullanır.</summary>
        internal static VisualElement XiAveragesRow(List<(Player p, PitchSlot slot)> xi)
        {
            double stars = xi.Count > 0 ? xi.Average(t => StarRating.FromOvr(PositionFit.BestAtSlot(t.p, t.slot).ovr)) : 0;
            double age = xi.Count > 0 ? xi.Average(t => (double)t.p.Age) : 0;
            var row = new VisualElement { pickingMode = PickingMode.Ignore }; row.AddToClassList("tac-xi-avg");
            var l1 = new Label("AVERAGE") { pickingMode = PickingMode.Ignore }; l1.AddToClassList("tac-xi-avg-lbl"); row.Add(l1);
            var st = MakeStars(stars, false, 11); st.pickingMode = PickingMode.Ignore; row.Add(st);
            var v1 = new Label(xi.Count > 0 ? stars.ToString("0.0") : "–") { pickingMode = PickingMode.Ignore }; v1.AddToClassList("tac-xi-avg-val"); row.Add(v1);
            var l2 = new Label("AVERAGE AGE") { pickingMode = PickingMode.Ignore }; l2.AddToClassList("tac-xi-avg-lbl"); l2.AddToClassList("second"); row.Add(l2);
            var v2 = new Label(xi.Count > 0 ? age.ToString("0.0") : "–") { pickingMode = PickingMode.Ignore }; v2.AddToClassList("tac-xi-avg-val"); row.Add(v2);
            return row;
        }

        /// <summary>Sahanın altındaki YEDEKLER şeridi: **sıradaki maçın** yedek sınırı kadar yer (Session.BenchLimit — Avrupa maçı 12, lig / FA Cup / hazırlık 9; ayrı "UEFA" sırası yok), beşerli sıralarda kart — dolu yer: kart (sol üstte yer kodu, sağ üstte mevki, altta ad; mevki grubunun rengi), boş yer: kesik çerçeveli "S7".
        /// Sıradaki maç yurt içindeyse S10–S12 görünmez (o yerlerdeki oyuncular kayıtta kalır; kadro tablosunda kadro dışı "–" görünür ve onlarla sıralanır; Avrupa maçı sıradaki olunca yeniden yedektir).
        /// Kartlar sahadaki kartlar gibi sürüklenir (sahadaki bir karta bırakınca yer değiştirir, boş halkaya bırakınca girer); sahadan bir kart yedek kartına bırakılınca yer değiştirir, boş yedek yerine bırakılınca yedek olur.
        /// Tık → oyuncu sayfası; sağ tık → kadro dışı. Kadro tablosundaki PKD sütunu ve tabloya bırakma aynen çalışır.</summary>
        private VisualElement BenchStrip(Club club, Lineup lu)
        {
            var strip = new VisualElement(); strip.AddToClassList("tac-bench");
            var title = Line("SUBSTITUTES", "tiny-title"); title.style.marginTop = 6; title.style.marginBottom = 2; title.style.width = Length.Percent(100); strip.Add(title);
            int lim = Session.BenchLimit(club.Id);   // sıradaki maçın yedek sınırı
            bool kits = Kits.Available;   // formalar: her yedek kartının üstünde (FM gibi); boş yer de aynı payla iner, sıralar hizalı
            for (int i = 1; i <= lim; i++)
            {
                string code = "S" + i; var pid = lu.PlayerAt(code);
                if (!pid.HasValue)
                {
                    var empty = new VisualElement(); empty.AddToClassList("tac-bench-card"); empty.AddToClassList("empty");
                    if (kits) empty.style.marginTop = BenchKit - KitOverlap;
                    var ec = new Label(code) { pickingMode = PickingMode.Ignore }; ec.AddToClassList("tac-bench-code"); empty.Add(ec);
                    empty.tooltip = $"Substitute {i} — empty; drag a player here";
                    _targets.Add((empty, code)); strip.Add(empty);
                    continue;
                }
                var p = World.GetPlayer(pid.Value); if (p == null) continue;
                var card = new VisualElement(); card.AddToClassList("tac-bench-card"); card.AddToClassList(PosClass(p.Position));
                var head = new VisualElement(); head.AddToClassList("tac-bench-head");
                var sc = new Label(code) { pickingMode = PickingMode.Ignore }; sc.AddToClassList("tac-bench-code"); head.Add(sc);
                var pos = new Label(PositionFormat.Fm(p.Position, Array.Empty<Position>())) { pickingMode = PickingMode.Ignore }; pos.AddToClassList("tac-bench-pos"); head.Add(pos);
                card.Add(head);
                var name = new Label(ShortName(p.Name)) { pickingMode = PickingMode.Ignore }; name.AddToClassList("tac-bench-name"); card.Add(name);
                var nextComp = Session.NextMatch(club.Id)?.Competition;   // ceza sıradaki maçın yarışma grubunda (Suspension)
                var shotFor = p.Injured ? Injuries.InjectionMatch(World, p) : null; bool shot = shotFor != null && shotFor.Key == Session.NextMatch(club.Id)?.Key;   // enjeksiyonla sıradaki maçta oynayabilir
                if (!p.AvailableFor(nextComp) && !shot) card.AddToClassList("out");
                card.tooltip = $"{p.Name} · {PositionFormat.Fm(p.Position, p.AltPositions)} · {p.Age} · {p.CurrentStars:0.0}★ · condition {SuperLig.Core.Sim.Fitness.ConditionText(p.Condition).ToLowerInvariant()}" + (p.Injured ? " · INJURED" + (shotFor != null ? "\n" + Injuries.InjectionHint() : "") : !p.AvailableFor(nextComp) ? " · SUSPENDED" : "") + "\nDrag onto the pitch to bring him in (swaps with the player there) · click: player page · right-click: drop from squad";
                if (kits) { card.style.marginTop = BenchKit - KitOverlap; Kits.OnCard(card, Kits.Shirt(World, club, false, BenchKit, p.Number), BenchKit, KitOverlap); }
                RightClickDrops(card, p);
                Draggable(card, _ => p, OpenPlayer);
                _targets.Add((card, code));
                strip.Add(card);
            }
            return strip;
        }

        /// <summary>Sahanın solundaki dikey TACTIC kartı: 3 yuva (kurulmuş yuva 1·2·3, kurulmamış "+"; etkin olan vurgulu), aşinalık çubuğu, STYLE / MENTALITY / FORMATION açılır listeleri (kurulmamışta "----"), AUTO PICK.
        /// Aşinalık öğrenilenden türer (Tactic): stil başına hafıza, alışılmamış mentalite −10 / diziliş −15 (gün biterken alışılır); kademeler Unfamiliar → Awkward → Competent → Accomplished → Fluid.</summary>
        private VisualElement ControlsPanel(Club club, Lineup lu, bool blank)
        {
            var t = club.Tactic;
            var w = Widget("TACTIC", out var body, 0f); w.style.width = LeftW; w.style.flexShrink = 0;
            Label VLbl(string text, bool first = false) { var l = new Label(text); l.AddToClassList("tac-vlbl"); if (first) l.style.marginTop = 0; return l; }

            // Yuvalar
            var slots = new VisualElement(); slots.AddToClassList("row"); slots.style.marginBottom = 4;
            for (int i = 0; i < club.Tactics.Length; i++)
            {
                int slot = i; var ti = club.Tactics[i];
                var b = new Button(() => { var r = Do(new TacticCommand { Op = TacticOp.Select, Slot = slot }); if (!r.Ok) UIShell.Instance.Toast(r.Message); UIShell.Instance.Rebuild(); }) { text = ti.Lineup == null ? "+" : (i + 1).ToString() };   // "+": kurulmamış yuva
                b.AddToClassList("tac-slot"); if (i == club.ActiveTactic) b.AddToClassList("active");
                b.tooltip = ti.Lineup == null ? $"Tactic {i + 1} — not set up" : $"Tactic {i + 1}: {ti.StyleName} · {ti.MentalityName} · {club.Familiarity.FormationLabel(ti.Lineup)} · familiarity {TacticFamiliarity.Label(club.Familiarity.Of(ti)).ToLowerInvariant()}";
                if (i == club.Tactics.Length - 1) b.style.marginRight = 0;
                slots.Add(b);
            }
            body.Add(slots);

            // Aşinalık: kulübün diziliş / stil / mentalite değerlerinin birleşik puanı (%40 / %40 / %20 — GameConfig.FamWeights); yuvanın (1-2-3) kendi değeri yoktur
            var cfgF = GameConfig.Current; var famC = club.Familiarity; double famV = famC.Of(t); int formIdx = famC.IndexOf(t.Lineup);   // hazır diziliş, kulübün kayıtlı özel dizilişi ya da −1 (kayıtsız özel şekil)
            var famLbl = VLbl("FAMILIARITY"); famLbl.tooltip = $"Made of the formation, the style and the mentality. The club keeps one familiarity value for every formation, style and mentality — the three tactics share them. Tactical training sessions raise what you choose for them on the Training page; every match raises what was played, by the minutes played; whatever is neither trained nor played that day fades a little, never below where it started.";
            body.Add(famLbl);
            var famRow = new VisualElement(); famRow.AddToClassList("row"); famRow.style.alignItems = Align.Center;
            var bar = new VisualElement(); bar.AddToClassList("tac-fam-bar");
            var fill = new VisualElement(); fill.AddToClassList("tac-fam-fill"); fill.style.width = new Length((float)famV, LengthUnit.Percent);
            fill.style.backgroundColor = famV >= 70 ? AttrHigh : famV >= 45 ? AttrMid : AttrLow;
            bar.Add(fill); famRow.Add(bar);
            // çubuğun açıklaması: üç bileşenin kademe adı — sayı yazılmaz (gizli rakam)
            bar.tooltip = $"Formation {(formIdx >= 0 ? $"{famC.OptionName(FamArea.Formation, formIdx)}: {TacticFamiliarity.Label(famC.Form[formIdx]).ToLowerInvariant()}" : "not registered")} · style {t.StyleName}: {TacticFamiliarity.Label(famC.Style[(int)t.Style]).ToLowerInvariant()} · mentality {t.MentalityName}: {TacticFamiliarity.Label(famC.Ment[(int)t.Mentality]).ToLowerInvariant()}";
            body.Add(famRow);   // çubuğun yanında yüzde yazılmaz (kademe adı altta yeter)
            var famName = new Label(TacticFamiliarity.Label(famV)); famName.AddToClassList("tac-fam-name"); body.Add(famName);

            // Stil
            body.Add(VLbl("STYLE"));
            var styles = Tactic.Styles.Select(Tactic.StyleLabel).ToList();
            var ddStyle = new DropdownField(styles, styles.IndexOf(t.StyleName)) { tooltip = "Changing style keeps your instructions. AI managers choose extra instructions for their starting XI and opponent.\nStyle familiarity\n" + string.Join("\n", Tactic.Styles.Select(x => $"{Tactic.StyleLabel(x)}: {TacticFamiliarity.Label(famC.Style[(int)x]).ToLowerInvariant()}")) };
            ddStyle.AddToClassList("years-dd"); ddStyle.AddToClassList("tac-dd");
            ddStyle.RegisterValueChangedCallback(e => { var r = Do(new TacticCommand { Op = TacticOp.SetStyle, Slot = club.ActiveTactic, Style = e.newValue }); if (!r.Ok) UIShell.Instance.Toast(r.Message); UIShell.Instance.Rebuild(); });
            body.Add(ddStyle);

            // Mentalite
            body.Add(VLbl("MENTALITY"));
            var ments = Tactic.Mentalities.Select(Tactic.MentalityLabel).ToList();
            var ddMent = new DropdownField(ments, ments.IndexOf(t.MentalityName)) { tooltip = "Mentality — how much risk the team takes. Changing mentality keeps your time wasting instruction. Each mentality has its own familiarity:\n" + string.Join("\n", Tactic.Mentalities.Select(x => $"{Tactic.MentalityLabel(x)}: {TacticFamiliarity.Label(famC.Ment[(int)x]).ToLowerInvariant()}")) };
            ddMent.AddToClassList("years-dd"); ddMent.AddToClassList("tac-dd");
            ddMent.RegisterValueChangedCallback(e => { var r = Do(new TacticCommand { Op = TacticOp.SetMentality, Slot = club.ActiveTactic, Mentality = e.newValue }); if (!r.Ok) UIShell.Instance.Toast(r.Message); UIShell.Instance.Rebuild(); });
            body.Add(ddMent);

            // Diziliş: kendi açılır menümüz (Unity'nin DropdownField'ı üstüne gelinen satırı bildirmez) — satırın üstüne gelince sağda dizilişin mini şeması
            body.Add(VLbl("FORMATION"));
            // Kayıtsız özel şekil (hazır dizilişlerden ve kulübün kayıtlı dizilişlerinden biri değil): yazı KIRMIZI ("4-3-2-1 (custom)") ve altında sarı REGISTER düğmesi — ad verilip kaydedilince şekil kulübün
            // dizilişlerine girer (kendi aşinalığı, Tactical çalışmasında seçilir, FORMATION menüsünde durur — RegisterFormationCommand); kayıtlı şekil adıyla, beyaz yazılır.
            // Kayıtsızken UNDO'nun altında kırmızı, büyük harfli uyarı durur (aşağıda): diziliş kayıtlı değil, aşinalığı gelişmez
            string cur = blank ? "" : famC.FormationLabel(lu); bool custom = !blank && formIdx < 0;
            var formBtn = new VisualElement(); formBtn.AddToClassList("form-btn"); if (custom) formBtn.AddToClassList("unreg");
            formBtn.tooltip = custom
                ? $"Not one of your formations: its familiarity counts as {cfgF.FamUnknownFormation:0} and neither training nor matches raise it. REGISTER names it and adds it to your formations."
                : "Formation — starters are re-fitted to the new shape; drag a player to an empty spot to make your own, then REGISTER it. Each formation has its own familiarity:\n" + string.Join("\n", Enumerable.Range(0, famC.FormCount).Select(i => $"{famC.OptionName(FamArea.Formation, i)} {famC.Form[i]:0}"));
            var formTxt = new Label(blank ? "----" : custom ? cur + " (custom)" : cur); formTxt.AddToClassList("form-btn-text"); formBtn.Add(formTxt);
            var formArrow = new VisualElement { pickingMode = PickingMode.Ignore }; formArrow.AddToClassList("form-btn-arrow"); formArrow.style.backgroundImage = new StyleBackground(ArrowTexture()); formBtn.Add(formArrow);
            formBtn.RegisterCallback<PointerDownEvent>(e => { if (e.button != 0) return; e.StopPropagation(); if (_formPop != null) CloseFormationMenu(); else OpenFormationMenu(formBtn, cur); });
            _formBtn = formBtn; body.Add(formBtn);
            bool unreg = custom && famC.IsSet && lu.StarterCount == 11;
            if (unreg)
            {
                var reg = new Button(() =>
                {
                    string def = lu.FormationName; if (Lineup.Formations.Any(f => f.name == def) || famC.CustomSlots(def) != null) def += " B";   // önerilen ad: satır sayıları (alınmışsa " B")
                    UIShell.Instance.Prompt("Register formation", "Name this formation", def, name =>
                    {
                        var r = Do(new RegisterFormationCommand { Name = name });
                        if (!string.IsNullOrEmpty(r.Message)) UIShell.Instance.Toast(r.Message);
                        UIShell.Instance.Rebuild();
                    }, "REGISTER");
                }) { text = "REGISTER", tooltip = "Name this shape and add it to your formations: it gets its own familiarity, can be chosen in Tactical sessions and counts in matches" };
                reg.AddToClassList("tool-btn"); reg.AddToClassList("tac-auto"); reg.AddToClassList("tac-reg"); body.Add(reg);
            }

            // Otomatik seçim
            var auto = new Button(() => { var r = Do(new LineupCommand { Op = LineupOp.AutoPick }); if (!r.Ok) UIShell.Instance.Toast(r.Message); UIShell.Instance.Rebuild(); }) { text = "AUTO PICK", tooltip = "Strongest eleven for the current formation — the Squad Planner's Best XI solver (every fit player tried in every position, highest total of stars; tired players are marked down) — plus 9 substitutes by ability" };
            auto.AddToClassList("tool-btn"); auto.AddToClassList("tac-auto"); body.Add(auto);

            // Maç talimatları: ayrı pencere (19 kaydırıcı karta sığmaz) — AUTO PICK'in altında INSTRUCTIONS düğmesi ve kaç talimatın varsayılandan farklı olduğu
            int set = Tactic.Instructions.Count(i => t.Get(i) != (i == Instruction.TimeWasting ? Tactic.AutoTimeWasting(t.Mentality) : 0));   // zaman geçirmenin varsayılanı mentaliteninki (Tactic.AutoTimeWasting)
            var insBtn = new Button(() => ShowInstructionsModal(club)) { text = "INSTRUCTIONS", tooltip = (set == 0 ? "No changes from the default instructions" : $"{set} instruction{(set > 1 ? "s" : "")} set") + " — in and out of possession; saved as you change them, no familiarity cost" };
            insBtn.AddToClassList("tool-btn"); insBtn.AddToClassList("tac-auto"); insBtn.AddToClassList("tac-ins-btn"); var buttons = new VisualElement(); buttons.AddToClassList("row");
            var roles = new Button(() => ShowRoles(club)) { text = "ROLES", tooltip = "Assign roles and duties for this tactic" };
            roles.AddToClassList("tool-btn"); roles.AddToClassList("tac-auto"); roles.AddToClassList("tac-ins-btn");
            roles.SetEnabled(!blank && !Session.MatchReady(Boot.LocalSeat));
            insBtn.style.width = new Length(62, LengthUnit.Percent); roles.style.width = new Length(37, LengthUnit.Percent);
            buttons.Add(insBtn); buttons.Add(roles); body.Add(buttons);
            // Geri alma (INSTRUCTIONS'ın altında): sayfaya girişten beri yapılan yer / yedek / kadro dışı / diziliş / AUTO PICK / stil / mentalite / yuva hamleleri, sondan başa birer birer
            int n = _undo.Count; bool locked = Session.MatchReady(Boot.LocalSeat);
            var undo = new Button(Undo) { text = n > 0 ? $"UNDO  ({n})" : "UNDO", tooltip = n > 0 ? $"Undo the last change — {n} change{(n > 1 ? "s" : "")} since you opened Tactics" : "Nothing to undo — moves, substitutes, formation, style and mentality changes made on this page can be undone" };
            undo.AddToClassList("tool-btn"); undo.AddToClassList("tac-auto"); undo.AddToClassList("tac-undo"); undo.SetEnabled(n > 0 && !locked); body.Add(undo);
            // Kayıtsız özel şekil uyarısı (UNDO'nun altında; kırmızı, kalın, büyük harf): bu diziliş kayıtlı değil — aşinalığı antrenmanla da maçla da gelişmez; REGISTER ile kaydedilince kalkar
            if (unreg) { var warn = new Label("FORMATION NOT REGISTERED\nFAMILIARITY WILL NOT IMPROVE"); warn.AddToClassList("tac-unreg-warn"); body.Add(warn); }
            return w;
        }

        /// <summary>WIN BONUS (maç günü, TACTIC kartının altında — maçtan önceki son ekran): bu maç için takıma vadedilen toplam para (MatchBonusCommand). Kutu VADEDİLEN TUTARI gösterir (yoksa boş).
        /// Karar (vadedilip vadedilmediği anlaşılmıyordu): kutuya yazılan ya da kısa yol düğmesiyle (€250K · €500K · €1M · €2M; yönetimin üst sınırını aşanlar kapalı) kutuya konan tutar henüz VADEDİLMEMİŞTİR —
        /// SET düğmesi SARI yanar; SET (ya da Enter) vadeder, vadedilen tutar kutuda KALIN KIRMIZI yazar. Kilitli değildir: başka bir tutar yazılınca (kutudaki tutar vadedilenden farklıysa) SET yine sarı yanar,
        /// yazı kırmızılığını kaybeder. Kutudaki tutara eşit kısa yol vurgulu. NONE vadedilen primi hemen kaldırır.
        /// Primsiz maça çıkılırken GO TO MATCH onay sorar (UIShell.OnContinue).
        /// Altında yönetimin üst sınırı (GameSession.BonusCap). GO TO MATCH'ten sonra kilitlenir (kutu ve düğmeler kapalı). Kazanılırsa maç sonunda Bonuses kalemiyle kasadan düşer; motordaki etkisi gösterilmez.
        /// Kutuda ek yoksa BİN sayılır (ParseBonus: "200" → €200K, "200,000" → €200K); kutudan çıkılınca yazı düzgün biçime döner ("€200K").</summary>
        private const double BonusEuroFrom = 10_000;   // eksiz yazılan sayı bundan büyükse euro olarak yazılmıştır ("200000"), küçükse bin ("200"); yalnız arayüz
        /// <summary>WIN BONUS kutusunu okur: ek yoksa BİN ("200" → €200K, "1500" → €1,5M); tam yazılmış tutar da olur — binlik ayraçlı ("200,000" · "200.000") ya da BonusEuroFrom ve üstü ("200000") → €200K;
        /// ekli yazım olağan ("500K", "1.5M", "€2M" — Page.ParseMoney). 10K'ya yuvarlanır. Geçersiz → 0.</summary>
        private static long ParseBonus(string text)
        {
            string t = (text ?? "").Trim().Replace("€", "").Replace(" ", "");
            if (t.Length == 0) return 0;
            char last = char.ToUpperInvariant(t[t.Length - 1]);
            if (last == 'K' || last == 'M' || last == 'B') return ParseMoney(t);
            if (System.Text.RegularExpressions.Regex.IsMatch(t, @"^\d{1,3}([.,]\d{3})+$")) t = t.Replace(".", "").Replace(",", "");   // binlik ayraçlı tam sayı
            if (!double.TryParse(t.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) || d < 0) return 0;
            return (long)Math.Round((d >= BonusEuroFrom ? d : d * 1000) / 10_000) * 10_000;
        }
        private VisualElement BonusWidget(Club club, Match m)
        {
            var w = Widget("WIN BONUS", out var body, 0f); w.style.width = LeftW; w.style.flexShrink = 0; w.style.marginRight = 0;
            long cur = m.HomeClubId == club.Id ? m.HomeBonus : m.AwayBonus; long cap = Session.BonusCap(club);
            bool locked = Session.MatchReady(Boot.LocalSeat);
            w.tooltip = "Paid to the squad from the transfer budget if they win this match — nothing on a draw or a defeat";
            var tf = new TextField { value = cur > 0 ? Money.Format(cur) : "" }; tf.AddToClassList("draft-search"); tf.AddToClassList("bonus-box"); tf.tooltip = "Total bonus for this match in thousands, e.g. 200 = €200K — SET or Enter";
            void Send(long v)
            {
                var r = Boot.Send(new MatchBonusCommand { Amount = v });
                if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }   // reddedilen tutar kutuda kalır (düzeltilsin)
                UIShell.Instance.Rebuild();   // kutu vadedilen tutarı gösterir
            }
            void Apply() { long v = ParseBonus(tf.value); if (v <= 0 && (tf.value ?? "").Trim().Length > 0) { UIShell.Instance.Toast("Enter an amount, e.g. 200 or 1.5M"); return; } Send(Math.Max(0, v)); }
            tf.RegisterCallback<FocusOutEvent>(_ => { long v = ParseBonus(tf.value); if (v > 0) tf.value = Money.Format(v); });   // kutudan çıkınca düzgün biçim: "200" · "200,000" → "€200K" (SET'e basılırken de)
            tf.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) { Apply(); e.StopPropagation(); } }, TrickleDown.TrickleDown);
            var row = new VisualElement(); row.AddToClassList("row"); row.style.alignItems = Align.Center;
            row.Add(tf);
            var set = new Button(Apply) { text = "SET", tooltip = "Promise the amount in the box to the players" }; set.AddToClassList("tool-btn"); set.AddToClassList("bonus-set"); row.Add(set);
            body.Add(row);
            var grid = new VisualElement(); grid.AddToClassList("bonus-grid");
            var quick = new List<(Button b, long v)>();
            foreach (long v in new[] { 250_000L, 500_000L, 1_000_000L, 2_000_000L })
            {
                long amount = v;
                var b = new Button(() => tf.value = Money.Format(amount)) { text = Money.Format(v), tooltip = "Put this amount in the box — press SET to promise it" };   // kısa yol: yalnız kutuya yazar (SET sarı yanar), vadetmez
                b.AddToClassList("tool-btn"); b.AddToClassList("bonus-quick"); b.SetEnabled(!locked && v <= cap); grid.Add(b); quick.Add((b, v));
            }
            var none = new Button(() => { tf.SetValueWithoutNotify(""); Send(0); }) { text = "NONE", tooltip = "Remove the promised bonus" }; none.AddToClassList("tool-btn"); none.AddToClassList("bonus-none"); none.SetEnabled(!locked && cur > 0); grid.Add(none);
            body.Add(grid);
            var lim = Line($"Board limit {Money.Format(cap)}", "muted"); lim.style.fontSize = 11; lim.style.marginTop = 6; body.Add(lim);
            tf.SetEnabled(!locked); set.SetEnabled(!locked);
            // Durum: kutudaki tutar vadedilenden farklıysa SET sarı (bekleyen); vadedilen tutar kutudaysa yazı kalın kırmızı; kutudaki tutara eşit kısa yol vurgulu
            void Mark()
            {
                bool empty = (tf.value ?? "").Trim().Length == 0; long v = empty ? 0 : ParseBonus(tf.value);
                set.EnableInClassList("pending", !locked && v != cur && (v > 0 || empty));
                tf.EnableInClassList("committed", cur > 0 && v == cur);
                foreach (var (b, qv) in quick) b.EnableInClassList("active", v == qv);
            }
            tf.RegisterValueChangedCallback(_ => Mark());
            Mark();
            return w;
        }

        /// <summary>Talimat penceresi (hafta içi): on dokuz kaydırıcı iki sütunda (IN POSSESSION / OUT OF POSSESSION); her kaydırma anında `TacticCommand` (SetInstruction) ile etkin yuvaya kaydedilir, aşinalığı etkilemez; CLOSE sayfayı yeniler.</summary>
        private void ShowRoles(Club club)
        {
            var t = club.Tactic;
            if (t.Lineup == null) return;
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.style.width = 920;
            var title = new Label($"PLAYER ROLES  ·  TACTIC {club.ActiveTactic + 1}"); title.AddToClassList("modal-title"); card.Add(title);
            card.Add(new Label("A substitute takes over the position’s duty. Fit uses the player’s own attributes. Team default removes the assignment."));
            var list = new ScrollView(); list.style.height = 392; list.style.marginTop = 10; card.Add(list);
            foreach (var slot in Lineup.Pitch.OrderBy(s => Lineup.Order(s.Code)))
            {
                var id = t.Lineup.PlayerAt(slot.Code);
                if (!id.HasValue && !t.Lineup.Vacant.Contains(slot.Code)) continue;
                var player = id.HasValue ? World.GetPlayer(id.Value) : null;
                int index = Array.IndexOf(Lineup.Pitch, slot);
                var options = RolePlan.Choices(index).ToList();
                var labels = options.Select(RolePlan.Label).ToList();
                var row = new VisualElement(); row.AddToClassList("row"); row.style.height = 35;
                var name = new Label($"{slot.Code}   {player?.Name ?? "Vacant"}"); name.style.width = 200;
                name.tooltip = name.text; name.style.overflow = Overflow.Hidden; row.Add(name);
                var field = new DropdownField(labels, options.IndexOf(t.Roles[index]));
                field.AddToClassList("years-dd"); field.style.width = 268; row.Add(field);
                var hint = new Label(); hint.style.fontSize = 11; hint.style.marginLeft = 8; row.Add(hint);
                void Refresh()
                {
                    int value = t.Roles[index];
                    hint.text = value == 0 ? "Follows team instructions" :
                        (player == null ? "" : $"Fit {RolePlan.Fit(player, value):0.0}/20  ·  Practice {club.Familiarity.Practice(player.Id, value)}%   ") + RolePlan.Keys(value);
                    field.SetValueWithoutNotify(RolePlan.Label(value));
                }
                field.RegisterValueChangedCallback(e =>
                {
                    var result = Do(new TacticCommand { Op = TacticOp.SetRole, Slot = club.ActiveTactic, Instr = index, Level = options[labels.IndexOf(e.newValue)] });
                    if (!result.Ok) UIShell.Instance.Toast(result.Message);
                    Refresh();
                });
                Refresh(); list.Add(row);
            }
            var close = new Button(() => { UIShell.Instance.CloseModal(); UIShell.Instance.Rebuild(); }) { text = "CLOSE" };
            close.AddToClassList("tool-btn"); close.style.height = 32; card.Add(close);
            UIShell.Instance.ShowModal(card);
        }

        private void ShowInstructionsModal(Club club)
        {
            var t = club.Tactic;
            var card = new VisualElement(); card.AddToClassList("modal-card"); card.style.width = InstructionWindowWidth;
            var title = new Label($"MATCH INSTRUCTIONS — TACTIC {club.ActiveTactic + 1}"); title.AddToClassList("modal-title"); card.Add(title);
            card.Add(InstructionColumns(t.InstrCopy(), (i, lv) => { var r = Boot.Send(new TacticCommand { Op = TacticOp.SetInstruction, Slot = club.ActiveTactic, Instr = i, Level = lv }); if (!r.Ok) UIShell.Instance.Toast(r.Message); }, t));
            var note = new Label("Changes are saved automatically and do not affect familiarity. Standard time wasting follows mentality. RESET ALL restores its default."); note.AddToClassList("muted"); note.style.fontSize = 11; note.style.marginTop = 4; note.style.whiteSpace = WhiteSpace.Normal; card.Add(note);
            var actions = new VisualElement(); actions.AddToClassList("row"); actions.AddToClassList("modal-actions"); actions.style.marginTop = 10;
            var reset = new Button(() =>
            {
                foreach (var ins in Tactic.Instructions) { int def = ins == Instruction.TimeWasting ? Tactic.AutoTimeWasting(t.Mentality) : 0; if (t.Get(ins) == def) continue; var r = Boot.Send(new TacticCommand { Op = TacticOp.SetInstruction, Slot = club.ActiveTactic, Instr = (int)ins, Level = def }); if (!r.Ok) { UIShell.Instance.Toast(r.Message); break; } }   // zaman geçirme mentalitenin değerine
                UIShell.Instance.CloseModal(); UIShell.Instance.Rebuild(); ShowInstructionsModal(club);
            }) { text = "RESET ALL" }; reset.AddToClassList("tool-btn"); reset.style.height = 32; actions.Add(reset);
            var close = new Button(() => { UIShell.Instance.CloseModal(); UIShell.Instance.Rebuild(); }) { text = "CLOSE" }; close.AddToClassList("tool-btn"); close.style.marginLeft = 10; close.style.height = 32; actions.Add(close);
            card.Add(actions);
            UIShell.Instance.ShowModal(card);
        }

        /// <summary>Üç sütun (her biri 390 px): IN POSSESSION — BUILD-UP (6) · IN POSSESSION — FINAL THIRD (6) · OUT OF POSSESSION (7); MatchPage'in talimat penceresi de bunu kullanır. Pencere eni 1270 px.</summary>
        public const int InstructionWindowWidth = 1270;
        /// <summary>Üç talimat sütunu ve altında çelişki uyarıları (InstructionWarnings; her kaydırmada yenilenir). tac: stil / mentalite bağlamı (stil ve mentaliteyle çelişen talimat uyarıları için; null olabilir).</summary>
        public static VisualElement InstructionColumns(int[] values, Action<int, int> onChange, Tactic tac = null)
        {
            Label VLbl(string text) { var l = new Label(text); l.AddToClassList("tac-vlbl"); l.AddToClassList("tac-ins-group"); l.style.marginTop = 0; return l; }
            var box = new VisualElement(); box.style.alignSelf = Align.Stretch;
            var cols = new VisualElement(); cols.AddToClassList("row"); cols.style.alignItems = Align.FlexStart; cols.style.alignSelf = Align.Stretch; cols.style.justifyContent = Justify.Center;
            var warn = new VisualElement(); warn.AddToClassList("tac-warn-box");
            var summary = new Label { name = "instruction-summary" };
            summary.AddToClassList("muted");
            summary.style.fontSize = 12;
            summary.style.whiteSpace = WhiteSpace.Normal;
            summary.style.marginBottom = 6;
            if (tac != null) box.Add(summary);
            void Refresh()
            {
                if (tac != null)
                {
                    int count = Tactic.Instructions.Count(i => values[(int)i] !=
                        (i == Instruction.TimeWasting ? Tactic.AutoTimeWasting(tac.Mentality) : 0));
                    string changes = count == 0 ? "Default instructions" : $"{count} custom instruction{(count == 1 ? "" : "s")}";
                    summary.text = $"{tac.StyleName}  ·  {changes}     Changing style keeps your instructions. AI managers choose their own for the starting XI and opponent.";
                }
                warn.Clear();
                foreach (var w in InstructionWarnings(values, tac))
                {
                    var l = new Label("!  " + w); l.AddToClassList("tac-warn"); warn.Add(l);
                }
                warn.style.display = warn.childCount > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }
            string[] titles = { "IN POSSESSION — BUILD-UP", "IN POSSESSION — FINAL THIRD", "OUT OF POSSESSION" };
            for (int g = 0; g < 3; g++)
            {
                var c = new VisualElement(); c.style.width = 390; c.style.flexShrink = 0; if (g < 2) c.style.marginRight = 24;
                c.Add(VLbl(titles[g])); c.Add(InstructionRows(values, g, (i, lv) => { onChange?.Invoke(i, lv); Refresh(); })); cols.Add(c);
            }
            box.Add(cols); box.Add(warn); Refresh();
            return box;
        }

        /// <summary>Birbiriyle, stille ya da mentaliteyle çelişen talimatlar için uyarı cümleleri (FM'in taktik ekranındaki uyarılar gibi; engellemez, yalnız söyler).
        /// Kurallar kademelerle: yüksek hat + az pres, derin hat + çok pres, yüksek tempo + zaman geçirme, direkt + yavaş tempo, dar + erken orta, erken orta + ortadan hücum, gör-vur + topu ceza sahasına işleme, kanat odağı + dar, kontra + yüksek hat ve çok pres, Wing Play + az orta,
        /// karşı pres + az pres, kaleciye baskı + derin hat, uzun kaleci dağıtımı + Control Possession, zaman geçirme + hücum mentalitesi, Park the Bus + çok pres / yüksek hat.</summary>
        public static List<string> InstructionWarnings(int[] v, Tactic tac)
        {
            int L(Instruction i) => v[(int)i];
            var w = new List<string>();
            if (L(Instruction.DefensiveLine) >= 1 && L(Instruction.Pressing) <= -1) w.Add("A high defensive line with little pressing leaves space behind the defence.");
            if (L(Instruction.DefensiveLine) <= -1 && L(Instruction.Pressing) >= 1) w.Add("Heavy pressing with a deep line stretches the team — gaps open between the lines.");
            if (L(Instruction.Tempo) >= 1 && L(Instruction.TimeWasting) >= 1) w.Add("A high tempo and time wasting pull in opposite directions.");
            if (L(Instruction.Directness) >= 1 && L(Instruction.Tempo) <= -1) w.Add("Direct passing at a slow tempo: long balls arrive before the support does.");
            if (L(Instruction.Width) <= -1 && L(Instruction.Patience) <= -1) w.Add("A narrow shape with early crosses — few players wide enough to cross.");
            if (L(Instruction.Patience) <= -1 && L(Instruction.Focus) == 1) w.Add("Hitting early crosses while attacking through the middle — the ball rarely reaches the wings.");
            if (L(Instruction.PassReception) >= 1 && L(Instruction.CounterAttack) <= -1) w.Add("Passing into space while holding shape: few runners for those passes to find.");
            if (L(Instruction.LongShots) >= 1 && L(Instruction.Patience) >= 1) w.Add("Shooting from distance while working the ball into the box: one waits for the clear chance, the other takes the first.");
            if (L(Instruction.PassReception) >= 1 && L(Instruction.Directness) <= -1) w.Add("Passing into space with much shorter passing: through balls need length.");
            if (L(Instruction.Width) <= -1 && (L(Instruction.Focus) == -1 || L(Instruction.Focus) == 1)) w.Add("Attacking through the wings with a narrow shape.");
            if (L(Instruction.CounterAttack) >= 1 && L(Instruction.DefensiveLine) >= 1 && L(Instruction.Pressing) >= 1) w.Add("Counter-attacks need space to run into — a high line and heavy pressing leave little.");
            if (L(Instruction.CounterPress) >= 1 && L(Instruction.Pressing) <= -1) w.Add("Counter-press with little pressing: the trigger is weak.");
            if (tac != null)
            {
                if (L(Instruction.TimeWasting) >= 1 && (tac.Mentality == Mentality.Attacking || tac.Mentality == Mentality.VeryAttacking)) w.Add("Time wasting with an attacking mentality.");
                if (tac.Style == TacticStyle.ParkTheBus && (L(Instruction.Pressing) >= 1 || L(Instruction.DefensiveLine) >= 1)) w.Add("Park the Bus with heavy pressing or a high line is no longer a low block.");
                if (tac.Style == TacticStyle.Gegenpress && L(Instruction.Pressing) <= -1) w.Add("Gegenpress with little pressing loses what the style is built on.");
                if (tac.Style == TacticStyle.WingPlay && L(Instruction.Width) <= -1) w.Add("Wing Play with a narrow shape loses its width.");
                if (tac.Style == TacticStyle.WingPlay && L(Instruction.Patience) >= 1) w.Add("Wing Play working the ball into the box keeps its crosses for the byline — it loses its main weapon.");
                if (tac.Style == TacticStyle.CounterAttack && L(Instruction.DefensiveLine) >= 1 && L(Instruction.Pressing) >= 1) w.Add("Counter Attack with a high line and heavy pressing leaves no space to counter into.");
            }
            return w;
        }

        /// <summary>Talimat satırları (ekran sırası Tactic.Instructions; inPossession: topa sahipken olanlar, değilse top rakipteyken): üstte ad ve kademe adı, altta beş ya da üç kademeli kaydırıcı. onChange(talimat indeksi, kademe).
        /// Kademe adı kaydırırken anında güncellenir; MatchPage'in taktik penceresi de aynı satırları kullanır.</summary>
        /// <summary>Pencere grupları: 0 topa sahipken — kurulum (genişlik, tempo, direktlik, çalım, zaman geçirme); 1 topa sahipken — son üçlük (geçiş, sabır, uzaktan şut, pas alımı, odak); 2 top rakipteyken.</summary>
        public static int GroupOf(Instruction i) => !Tactic.InPossession(i) ? 2 : i == Instruction.CounterAttack || i == Instruction.Patience || i == Instruction.LongShots || i == Instruction.PassReception || i == Instruction.Focus ? 1 : 0;

        public static VisualElement InstructionRows(int[] values, int group, Action<int, int> onChange)
        {
            var box = new VisualElement(); box.style.width = new Length(100, LengthUnit.Percent);
            foreach (var ins in Tactic.Instructions)
            {
                if (GroupOf(ins) != group) continue;
                int idx = (int)ins; var insC = ins;
                var row = new VisualElement(); row.AddToClassList("row"); row.AddToClassList("tac-ins-row"); row.style.alignItems = Align.Center;
                // küçük saha resmi (Painter2D, yazı tipine ve görsel dosyasına bağlı değil): kademeye göre değişir
                var icon = new VisualElement { pickingMode = PickingMode.Ignore }; icon.AddToClassList("tac-ins-icon");
                icon.generateVisualContent += ctx => InstructionArt.Draw(ctx, insC, values[idx]);
                row.Add(icon);
                var right = new VisualElement(); right.style.flexGrow = 1; right.style.minWidth = 0;
                var head = new VisualElement(); head.AddToClassList("row"); head.style.justifyContent = Justify.SpaceBetween;
                var name = new Label(Tactic.InstructionLabel(ins)); name.AddToClassList("tac-ins-name"); head.Add(name);
                var lvl = new Label(Tactic.LevelLabel(ins, values[idx])); lvl.AddToClassList("tac-ins-level"); head.Add(lvl);
                right.Add(head);
                int r = Tactic.Range(ins); var sl = new SliderInt(-r, r) { value = values[idx] }; sl.AddToClassList("tac-ins-slider");   // beş ya da üç kademe
                sl.RegisterValueChangedCallback(ev => { values[idx] = ev.newValue; lvl.text = Tactic.LevelLabel(ins, ev.newValue); icon.MarkDirtyRepaint(); onChange?.Invoke(idx, ev.newValue); });
                right.Add(sl);
                row.Add(right);
                box.Add(row);
            }
            return box;
        }

        /// <summary>Talimat resimleri: 48×32 px küçük saha (hücum sağa), üstünde kademeye göre değişen bir işaret — genişlikte hücum hattının açıklığı, tempoda ok sayısı, savunma hattında hattın yeri…
        /// Painter2D ile çizilir; görsel dosyası ve yazı tipi gerektirmez.</summary>
        public static class InstructionArt
        {
            static readonly Color Line = new Color(1f, 1f, 1f, 0.35f), Mark = new Color(1f, 0.70f, 0.29f), Mark2 = new Color(0.47f, 0.67f, 1f);
            static float K = 1f;   // ölçek: 48 px taban enine göre (nokta yarıçapı, ok başı, çizgi kalınlığı)
            public static void Draw(MeshGenerationContext ctx, Instruction ins, int level)
            {
                var p = ctx.painter2D; var rc = ctx.visualElement.contentRect; float w = rc.width, h = rc.height; if (w < 8 || h < 8) return;
                K = w / 48f;
                float t = (level + Tactic.Range(ins)) / (2f * Tactic.Range(ins));   // 0 … 1
                // saha
                p.lineWidth = 1f; p.strokeColor = Line; p.fillColor = new Color(0.16f, 0.36f, 0.22f);
                Rect(p, 0.5f, 0.5f, w - 1, h - 1, true);
                p.strokeColor = Line; p.BeginPath(); p.MoveTo(new Vector2(w / 2, 1)); p.LineTo(new Vector2(w / 2, h - 1)); p.Stroke();
                Rect(p, 0.5f, h * 0.3f, w * 0.14f, h * 0.4f, false); Rect(p, w - 0.5f - w * 0.14f, h * 0.3f, w * 0.14f, h * 0.4f, false);
                p.lineWidth = 2f * K; p.strokeColor = Mark; p.fillColor = Mark;
                switch (ins)
                {
                    case Instruction.Width: { float sp = h * (0.10f + 0.36f * t); for (int i = -1; i <= 1; i++) Dot(p, w * 0.70f, h / 2 + i * sp, 2.2f); break; }
                    case Instruction.Tempo: { int n = 1 + (int)Math.Round(t * 4); for (int i = 0; i < n; i++) Chevron(p, w * 0.25f + i * w * 0.13f, h / 2, 4f); break; }
                    case Instruction.Directness: { Arrow(p, w * 0.22f, h / 2, w * (0.30f + 0.48f * t), h / 2); break; }
                    // Pas alımı: alıcı noktası; Pass to feet — pas ayağına (ok noktaya), Balanced — biraz önüne, Pass into space — önündeki boşluğa (ok noktayı geçer, alıcı koşar)
                    // Uzaktan şut: şutçu noktası ve kaleye çizgi — Discourage ceza sahası içinden (kısa), Balanced ceza yayından, Encourage uzaktan (uzun)
                    case Instruction.LongShots: { float sx = w * (0.82f - 0.30f * t); Dot(p, sx, h / 2, 2.4f); p.lineWidth = 1.5f * K; p.BeginPath(); p.MoveTo(new Vector2(sx, h / 2)); p.LineTo(new Vector2(w - 1, h * 0.45f)); p.Stroke(); break; }
                    case Instruction.PassReception: { float rx = w * 0.55f; Dot(p, rx, h / 2, 2.4f); float ax = rx + (level < 0 ? -3f * K : level == 0 ? 5f * K : 13f * K); Arrow(p, w * 0.22f, h * 0.7f, ax, level < 0 ? h / 2 + 1f * K : h / 2 - 2f * K); if (level > 0) { p.lineWidth = 1f * K; p.BeginPath(); p.MoveTo(new Vector2(rx + 3f * K, h / 2)); p.LineTo(new Vector2(ax - 2f * K, h / 2)); p.Stroke(); } break; }
                    case Instruction.Dribbling: { float a = 1.5f + 4f * t; p.BeginPath(); p.MoveTo(new Vector2(w * 0.25f, h / 2)); for (int i = 1; i <= 6; i++) p.LineTo(new Vector2(w * 0.25f + i * w * 0.08f, h / 2 + (i % 2 == 0 ? a : -a))); p.Stroke(); break; }
                    case Instruction.TimeWasting: { float cx = w / 2, cy = h / 2, r = h * 0.32f; p.lineWidth = 1.5f * K; p.BeginPath(); p.Arc(new Vector2(cx, cy), r, 0, 360); p.Stroke(); double ang = -90 + 300 * t; p.BeginPath(); p.MoveTo(new Vector2(cx, cy)); p.LineTo(new Vector2(cx + r * 0.8f * (float)Math.Cos(ang * Math.PI / 180), cy + r * 0.8f * (float)Math.Sin(ang * Math.PI / 180))); p.Stroke(); break; }
                    case Instruction.CounterAttack: { if (level > 0) { Arrow(p, w * 0.2f, h * 0.42f, w * 0.85f, h * 0.42f); Arrow(p, w * 0.2f, h * 0.62f, w * 0.85f, h * 0.62f); } else if (level == 0) Arrow(p, w * 0.2f, h / 2, w * 0.8f, h / 2); else { Dot(p, w * 0.35f, h / 2, 2.5f); Dot(p, w * 0.5f, h * 0.3f, 2f); Dot(p, w * 0.5f, h * 0.7f, 2f); } break; }
                    // Sabır: Hit early crosses — geriden iki erken orta; Standard — bir orta, bir pas; Work ball into box — ceza sahası çevresinde pas üçgeni, sonra kaleye
                    case Instruction.Patience:
                    {
                        p.lineWidth = 1.5f * K;
                        if (level < 0) { Curve(p, w * 0.60f, h * 0.12f, w * 0.90f, h * 0.45f); Curve(p, w * 0.60f, h * 0.88f, w * 0.90f, h * 0.55f); }
                        else if (level == 0) { Curve(p, w * 0.74f, h * 0.14f, w * 0.90f, h / 2); Dot(p, w * 0.66f, h * 0.66f, 2f); Arrow(p, w * 0.66f, h * 0.66f, w * 0.82f, h * 0.56f); }
                        else { Dot(p, w * 0.62f, h * 0.30f, 2f); Dot(p, w * 0.70f, h * 0.70f, 2f); Dot(p, w * 0.80f, h * 0.40f, 2f); p.BeginPath(); p.MoveTo(new Vector2(w * 0.62f, h * 0.30f)); p.LineTo(new Vector2(w * 0.70f, h * 0.70f)); p.LineTo(new Vector2(w * 0.80f, h * 0.40f)); p.LineTo(new Vector2(w * 0.91f, h * 0.52f)); p.Stroke(); }
                        break;
                    }
                    case Instruction.Focus: { p.fillColor = new Color(1f, 0.70f, 0.29f, 0.45f); if (level == -2) Rect(p, w * 0.5f, 1, w * 0.5f - 1, h * 0.3f, true, false); else if (level == 2) Rect(p, w * 0.5f, h * 0.7f, w * 0.5f - 1, h * 0.3f - 1, true, false); else if (level == -1) { Rect(p, w * 0.5f, 1, w * 0.5f - 1, h * 0.3f, true, false); Rect(p, w * 0.5f, h * 0.7f, w * 0.5f - 1, h * 0.3f - 1, true, false); } else if (level == 1) Rect(p, w * 0.5f, h * 0.33f, w * 0.5f - 1, h * 0.34f, true, false); else Rect(p, w * 0.5f, h * 0.15f, w * 0.5f - 1, h * 0.7f, true, false); break; }
                    case Instruction.Pressing: { float px = w * (0.30f + 0.45f * t); for (int i = -1; i <= 1; i++) Arrow(p, px - w * 0.14f, h / 2 + i * h * 0.28f, px, h / 2 + i * h * 0.12f); break; }
                    case Instruction.CounterPress: { if (level > 0) { Dot(p, w * 0.7f, h / 2, 2.2f); for (int i = -1; i <= 1; i += 2) Arrow(p, w * 0.5f, h / 2 + i * h * 0.3f, w * 0.64f, h / 2 + i * h * 0.08f); } else if (level == 0) Arrow(p, w * 0.5f, h / 2, w * 0.66f, h / 2); else { for (int i = -1; i <= 1; i += 2) Arrow(p, w * 0.6f, h / 2 + i * h * 0.25f, w * 0.3f, h / 2 + i * h * 0.25f); } break; }
                    case Instruction.DefensiveLine: { float lx = w * (0.18f + 0.40f * t); p.BeginPath(); p.MoveTo(new Vector2(lx, h * 0.12f)); p.LineTo(new Vector2(lx, h * 0.88f)); p.Stroke(); for (int i = -1; i <= 1; i++) Dot(p, lx, h / 2 + i * h * 0.3f, 2f); break; }
                    case Instruction.Tackling: { p.fillColor = Mark2; Dot(p, w * 0.5f, h / 2, 2.4f); p.fillColor = Mark; p.strokeColor = Mark; float d = (9f - 4f * t) * K; Dot(p, w * 0.5f - d, h / 2, 2.2f + 1.5f * t); p.lineWidth = (1f + 1.5f * t) * K; p.BeginPath(); p.MoveTo(new Vector2(w * 0.5f - d + 2 * K, h / 2)); p.LineTo(new Vector2(w * 0.5f - 2.5f * K, h / 2)); p.Stroke(); break; }
                    case Instruction.Marking: { for (int i = -1; i <= 1; i += 2) { p.fillColor = Mark2; Dot(p, w * 0.42f, h / 2 + i * h * 0.26f, 2.2f); p.fillColor = Mark; Dot(p, w * 0.42f - (9f - 6f * t) * K, h / 2 + i * h * 0.26f, 2.2f); } break; }
                    default: break;
                }
            }
            static void Rect(Painter2D p, float x, float y, float w, float h, bool fill, bool stroke = true) { p.BeginPath(); p.MoveTo(new Vector2(x, y)); p.LineTo(new Vector2(x + w, y)); p.LineTo(new Vector2(x + w, y + h)); p.LineTo(new Vector2(x, y + h)); p.ClosePath(); if (fill) p.Fill(); if (stroke) p.Stroke(); }
            static void Dot(Painter2D p, float x, float y, float r) { p.BeginPath(); p.Arc(new Vector2(x, y), r * K, 0, 360); p.Fill(); }
            static void Chevron(Painter2D p, float x, float y, float s) { s *= K; p.BeginPath(); p.MoveTo(new Vector2(x - s * 0.6f, y - s)); p.LineTo(new Vector2(x + s * 0.4f, y)); p.LineTo(new Vector2(x - s * 0.6f, y + s)); p.Stroke(); }
            static void Arrow(Painter2D p, float x0, float y0, float x1, float y1)
            {
                p.BeginPath(); p.MoveTo(new Vector2(x0, y0)); p.LineTo(new Vector2(x1, y1)); p.Stroke();
                float dx = x1 - x0, dy = y1 - y0, l = (float)Math.Sqrt(dx * dx + dy * dy); if (l < 0.5f) return; dx /= l; dy /= l;
                float a = 4f * K, b = 2.5f * K; p.BeginPath(); p.MoveTo(new Vector2(x1, y1)); p.LineTo(new Vector2(x1 - dx * a - dy * b, y1 - dy * a + dx * b)); p.LineTo(new Vector2(x1 - dx * a + dy * b, y1 - dy * a - dx * b)); p.ClosePath(); p.Fill();
            }
            static void Curve(Painter2D p, float x0, float y0, float x1, float y1) { p.lineWidth = 1.5f * K; p.BeginPath(); p.MoveTo(new Vector2(x0, y0)); p.QuadraticCurveTo(new Vector2((x0 + x1) / 2 + 4, (y0 + y1) / 2), new Vector2(x1, y1)); p.Stroke(); Dot(p, x1, y1, 1.8f); }
        }

        /// <summary>Dolu kartların yatay konumu (FM gibi araları kapanır): kanat yerler (sütun 0/4) sabit %10/%90; satırın orta yerleri dolu olanlara göre eşit aralıklı —
        /// satırda kanat da doluysa %10–%90 arası (k+1) parçaya (4'lü defans: DCL %36,7 · DCR %63,3; 5'li: %30/%50/%70), kanat yoksa 1 → %50, 2 → %37/%63, 3 → %25/%50/%75.
        /// Tek stoper kalırsa ortaya gelir. Sürükleme sırasında kartlar yerinde kalır; kart bırakılınca yeni kadroya göre yeniden kapanır.</summary>
        private static Dictionary<string, float> CardPositions(Lineup lu, bool columns = false) => columns
            ? Lineup.Pitch.Where(sl => lu.PlayerAt(sl.Code).HasValue).ToDictionary(sl => sl.Code, sl => ColX[sl.Col])
            : SpreadX(lu.ShapeCodes);   // dizilişin yerleri: dolu + boş (boş yerin kartı da yerinde durur)

        /// <summary>Dolu yerlerin yatay konumu (%): satırdaki kenar yerleri 10 / 90, ortadakiler kenarlar arasında eşit aralıkla (dörtlü defans 10 · 36,7 · 63,3 · 90); kenarsız satırda 1 → 50, 2 → 37 / 63, 3 → 25 / 50 / 75.
        /// Taktik sahasının kartları ve diziliş menüsünün mini şeması aynı hesabı kullanır.</summary>
        internal static Dictionary<string, float> SpreadX(IEnumerable<string> codes)
        {
            var pos = new Dictionary<string, float>();
            var set = new HashSet<string>(codes);
            for (int r = 0; r < Lineup.Rows; r++)
            {
                var occ = Lineup.Pitch.Where(sl => sl.Row == r && set.Contains(sl.Code)).OrderBy(sl => sl.Col).ToList();
                bool wide = occ.Any(sl => sl.Col == 0 || sl.Col == 4);
                var central = occ.Where(sl => sl.Col >= 1 && sl.Col <= 3).ToList();
                foreach (var sl in occ) if (sl.Col == 0) pos[sl.Code] = 10f; else if (sl.Col == 4) pos[sl.Code] = 90f;
                int k = central.Count;
                for (int i = 0; i < k; i++)
                    pos[central[i].Code] = wide ? 10f + 80f * (i + 1) / (k + 1) : k == 1 ? 50f : k == 2 ? (i == 0 ? 37f : 63f) : 25f + 25f * i;
            }
            return pos;
        }

        private readonly Dictionary<string, VisualElement> _cardBySlot = new Dictionary<string, VisualElement>();

        /// <summary>Sürüklerken kartların yeri: kapanmış düzen, ama bir satırda boş bir yerin halkası bir kartın altında kalıyorsa (yatay fark kart yarısı + halka yarıçapı — ClashPct, %11'den az)
        /// o satırın kartları kendi sütununa açılır — ör. üçlü ortada tek kalan MCR ortaya (%50) kayar, boş MC halkası da %50'dedir: sürüklerken MCR %70'e döner, MC halkası açıkta kalır.
        /// Çakışmayan satırlar (üçlü defans, dörtlü defans, ikili orta) yerinden oynamaz.</summary>
        private static Dictionary<string, float> DragPositions(Lineup lu)
        {
            var pos = SpreadX(lu.ShapeCodes);
            var occ = new HashSet<string>(lu.ShapeCodes);
            for (int r = 0; r < Lineup.Rows; r++)
            {
                var cards = Lineup.Pitch.Where(sl => sl.Row == r && occ.Contains(sl.Code)).ToList();
                var empties = Lineup.Pitch.Where(sl => sl.Row == r && !occ.Contains(sl.Code)).ToList();
                bool clash = empties.Any(e => cards.Any(c => pos.TryGetValue(c.Code, out var cx) && Math.Abs(ColX[e.Col] - cx) < ClashPct));
                if (clash) foreach (var c in cards) pos[c.Code] = ColX[c.Col];
            }
            return pos;
        }

        /// <summary>Kartları yeniden yerleştirir: sürüklerken halkaları örtmeyen düzen (DragPositions), değilse kapanmış düzen.</summary>
        private void LayoutCards(bool dragging)
        {
            var lu = MyClub?.Lineup; if (lu == null) return;
            var x = dragging ? DragPositions(lu) : CardPositions(lu);
            foreach (var kv in _cardBySlot) if (x.TryGetValue(kv.Key, out var px)) kv.Value.style.left = new Length(px, LengthUnit.Percent);
        }

        /// <summary>Sahadaki oyuncu kartı: üstte yer kodu (mevki grubunun rengi), altta ad; mevkisi tutmuyorsa turuncu "!". Tık → oyuncu sayfası; sürükle → taşı; sağ tık → kadro dışı.</summary>
        private VisualElement PlayerCard(Player p, PitchSlot slot, Lineup lu)
        {
            var card = new VisualElement(); card.AddToClassList("tac-card"); card.AddToClassList("tac-card-lg"); card.AddToClassList(SquadPage.SlotGroupClass(slot.Code));   // geniş kart, ince yazılı ad (FM gibi)
            // Üst şerit: yer kodu ortada, sağ köşede ▾ (FM: bu yerde oynayabilecek alternatifler) — ad satırı kartın tam enini kullanır
            var head = new VisualElement(); head.AddToClassList("tac-card-head");
            var code = new Label(slot.Code); code.AddToClassList("tac-card-code"); head.Add(code);
            head.Add(DdButton(slot.Code, "tac-card-dd"));
            card.Add(head);
            var name = new Label(ShortName(p.Name)); name.AddToClassList("tac-card-name"); card.Add(name);
            // Yerdeki yıldız: oyuncunun bu yerde (aşinalık cezasıyla) gücü; ana mevkisinden farklı bir rol oynuyorsa altında hangi mevki
            var (bestPos, bestOvr) = PositionFit.BestAtSlot(p, slot);
            double starsHere = StarRating.FromOvr(bestOvr);
            var fam = PositionFit.FamiliarityAtSlot(p, slot);   // WBL/WBR: kanat bek puanının kademesi
            var stars = MakeStars(starsHere, false, 9); stars.AddToClassList("tac-card-stars"); stars.pickingMode = PickingMode.Ignore; card.Add(stars);
            // Forma (FM gibi): kulübün İÇ SAHA forması (Squad › Kits; Kits.Of) kartın üstünde ortalı, alt kenarı üst şeride biner; üstünde forma numarası — düz formada desen renginde,
            // çubuklu / parçalı formada beyaz ve koyu dış hatlı (desenin üstünde okunsun). Görsel yoksa forma çizilmez, kart eskisi gibi.
            Kits.OnCard(card, Kits.Shirt(World, MyClub, false, KitSize, p.Number), KitSize, KitOverlap);   // en son: üst şeridin üstünde çizilir
            card.tooltip = $"{p.Name} · {PositionFormat.Fm(p.Position, p.AltPositions)} · {p.Age} · {slot.Title}\n{starsHere:0.0}★ here ({PositionFit.Label(fam).ToLowerInvariant()}{(fam != Familiarity.Natural ? $" — {p.CurrentStars:0.0}★ in his own position" : "")})\nDrag to move · click: player page · right-click: drop from squad";
            RightClickDrops(card, p);
            Draggable(card, _ => p, OpenPlayer);
            _targets.Add((card, slot.Code));
            return card;
        }

        /// <summary>Gri forma dokusu (boş yerin forması): düz forma, gri zemin ve koyu gri yaka (Kits.Texture önbelleğinde).</summary>
        internal static Texture2D VacantKit() => Kits.Texture(KitStyle.Plain, new Color(0.56f, 0.58f, 0.62f), new Color(0.40f, 0.42f, 0.46f));

        /// <summary>Dizilişin BOŞ YERİ (Lineup.Vacant — ilk 11'den çıkarılan oyuncunun yeri): oyuncu kartının ölçüsünde gri kart — üstte yer kodu ve ▾ (o yere oyuncu seç), adın yerinde "–", üstünde numarasız gri forma.
        /// Bırakma hedefidir: üstüne bırakılan oyuncu o yere geçer. Sürüklenmez, sağ tıkı yoktur.</summary>
        private VisualElement VacantCard(PitchSlot slot)
        {
            var card = new VisualElement(); card.AddToClassList("tac-card"); card.AddToClassList("tac-card-lg"); card.AddToClassList("vacant");
            var head = new VisualElement(); head.AddToClassList("tac-card-head");
            var code = new Label(slot.Code); code.AddToClassList("tac-card-code"); head.Add(code);
            head.Add(DdButton(slot.Code, "tac-card-dd"));
            card.Add(head);
            var name = new Label("–") { pickingMode = PickingMode.Ignore }; name.AddToClassList("tac-card-name"); card.Add(name);
            var pad = new VisualElement { pickingMode = PickingMode.Ignore }; pad.AddToClassList("tac-card-vacant-pad"); card.Add(pad);   // yıldız satırının yeri: kart oyuncu kartıyla aynı boyda
            var tex = VacantKit(); if (tex != null) Kits.OnCard(card, Kits.Image(tex, KitSize), KitSize, KitOverlap);
            card.tooltip = $"{slot.Title} — empty\nDrag a player here, or pick one with ▾";
            _targets.Add((card, slot.Code));
            return card;
        }

        /// <summary>Boş yer: halka + kod; yalnızca sürükleme sırasında görünür (USS: .tac-pitch.dragging .tac-empty).</summary>
        private VisualElement EmptySlot(PitchSlot slot)
        {
            var box = new VisualElement(); box.AddToClassList("tac-empty");
            var dot = new VisualElement(); dot.AddToClassList("tac-empty-dot"); box.Add(dot);
            var code = new Label(slot.Code); code.AddToClassList("tac-empty-code"); box.Add(code);
            var st = new Label("") { pickingMode = PickingMode.Ignore }; st.AddToClassList("tac-empty-stars"); box.Add(st);   // sürüklerken: sürüklenen oyuncunun bu yerdeki yıldızı
            box.tooltip = slot.Title;
            _targets.Add((box, slot.Code));
            return box;
        }

        // ---------- Yedekler ----------
        // ---------- Kadro tablosu ----------
        private VisualElement TablePanel(Club club, Lineup lu, List<Player> players, bool blank)
        {
            var w = Widget("SQUAD", out var body, 1f); w.style.marginRight = 0; body.style.flexGrow = 1;
            var rows = players.OrderBy(p => Lineup.Order(SquadPage.MatchSlot(lu, p.Id, _benchLim))).ThenByDescending(p => p.Ovr).ThenBy(p => p.Name).ToList();   // yalnız sıradaki maçın yedekleri yedek sırasında (lig: 9)
            var keys = SquadKeys(lu); PlayerCols.Apply(rows, keys, _sort);   // başlığa tıklayarak sıralama (yeniden çizimde korunur); PKD her iki yönde de diziliş düzeni
            // Sıkışık sütunlar (sayfada taktik stili / mentalite paneline yer kalsın): PKD · INF · NAME · POS · CA · PA · CON · SHP · MOR · LAST 5 · AV 5 · APPS · GLS · AST · AV RAT
            var cols = new Columns();
            // Dizilişin boş yerleri (Lineup.Vacant): tabloda ilk 11 sırasındaki yerinde BOŞ SATIR (rows'ta null; PKD yer kodu, NAME "–", ▾ o yere oyuncu seçer, öbür hücreler boş) — yalnız diziliş sırasında
            // (sütun sıralaması yokken ya da PKD). Satırlar sütunlar kurulduktan sonra eklenir; sütunların bağlayıcıları null satırı görmez (aşağıda sarılır).
            var vacRow = new Dictionary<int, string>();   // satır dizini → boş yerin kodu
            bool withVacant = !blank && lu != null && lu.Vacant.Count > 0 && (_sort.Column == null || _sort.Column == "pkd");
            cols.Add(TacSlotCol(rows, lu, vacRow));
            cols.Add(SquadPage.InfCol(rows));
            cols.Add(SquadPage.TextCol(rows, "name", "NAME", 140, p => p.Name));
            cols.Add(DdCol(rows, lu));   // ayrı dar sütun: ▾ (yeri olan satırlarda: o yer için alternatifler)
            cols.Add(SquadPage.TextCol(rows, "pos", "POS", 96, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(SquadPage.StarCol(rows, "ca", "CA", p => { var code = lu.SlotOf(p.Id); if (Lineup.IsBenchCode(code) || code == "-" ) return Knowledge.CaRange(World, MyClub, p); double st = PositionFit.StarsAtSlot(p, code); return (st, st); }, false, 80));   // ilk 11: yerdeki yıldız
            cols.Add(PlayerCols.Pa(rows, 80));
            cols.Add(SquadPage.ConditionCol(rows, p => p.Condition));   // çubuklu gösterge
            cols.Add(SquadPage.SharpCol(rows));
            cols.Add(SquadPage.MoraleCol(rows));   // FM ok göstergesi (Squad ile aynı)
            cols.Add(SquadPage.Last5Col(rows, 84, "LAST 5"));
            cols.Add(SquadPage.RatingCol(rows, "l5av", "AV 5", 54, p => p.AvgRatingLast(5)));
            cols.Add(SquadPage.TextCol(rows, "apps", "APPS", 50, p => p.SubApps > 0 ? $"{p.Apps} ({p.SubApps})" : p.Apps.ToString(), center: true));
            cols.Add(SquadPage.TextCol(rows, "gls", "GLS", 40, p => p.Goals.ToString(), center: true));
            cols.Add(SquadPage.TextCol(rows, "ast", "AST", 40, p => p.Assists.ToString(), center: true));
            cols.Add(SquadPage.RatingCol(rows, "avr", "AV RAT", 58, p => p.AvgRating));
            if (withVacant)
            {
                var vac = lu.Vacant.OrderBy(Lineup.Order).ToList();
                foreach (var code in vac)
                {   // boş satır, yer sırasındaki yerine: kendinden küçük sıralı oyunculardan ve önceki boş satırlardan sonra
                    int ord = Lineup.Order(code), at = 0;
                    while (at < rows.Count && (rows[at] == null || Lineup.Order(SquadPage.MatchSlot(lu, rows[at].Id, _benchLim)) < ord)) at++;
                    rows.Insert(at, null);
                }
                for (int i = 0, k = 0; i < rows.Count && k < vac.Count; i++) if (rows[i] == null) vacRow[i] = vac[k++];
                foreach (var c in cols)
                {
                    if (c.name == "pkd") continue;   // TacSlotCol boş satırı kendi çizer
                    var col = c; var bind = c.bindCell;
                    c.bindCell = (e, i) =>
                    {
                        if (i < 0 || i >= rows.Count || rows[i] != null) { e.style.visibility = Visibility.Visible; bind(e, i); return; }
                        if (col.name == "name") { var l = (Label)e; l.text = "–"; l.ClearClassList(); l.AddToClassList("cell"); l.AddToClassList("dim"); e.style.visibility = Visibility.Visible; }
                        else if (col.name == "dd") { var dd = e[0]; dd.userData = vacRow.TryGetValue(i, out var vc) ? vc : null; dd.style.display = DisplayStyle.Flex; e.style.visibility = Visibility.Visible; }   // ▾: boş yere oyuncu seç
                        else e.style.visibility = Visibility.Hidden;   // öbür hücreler boş (hücre geri dönüşümlü: dolu satırda yeniden görünür)
                    };
                }
            }
            var lv = SquadPage.MakeList(rows, cols, openOnClick: blank, menu: false);   // tık/sürükle aşağıda kendi işleyicimizle (listenin seçimi yalnızca vurgu); kurulmamış yuvada sürükleme yok, tık oyuncu sayfası
            if (blank) { body.Add(lv); return w; }
            PlayerCols.EnableSorting(lv, rows, keys, _sort, lu.Vacant.Count > 0 ? (Action)(() => lv.schedule.Execute(() => UIShell.Instance.Rebuild())) : null);   // boş yer varken sıralama değişince tablo yeniden kurulur (boş satırlar yalnız diziliş sırasında)
            // İmlecin altındaki satır: kaydırma içeriğinin yerel koordinatı / sabit satır yüksekliği (içerik kaydırmayı içerir; başlık içeriğin dışında)
            Player RowAt(UnityEngine.Vector2 worldPos)
            {
                var sv = lv.Q<ScrollView>(); if (sv == null) return null;
                var local = sv.contentContainer.WorldToLocal(worldPos);
                if (local.y < 0) return null;
                int idx = (int)(local.y / lv.fixedItemHeight);
                return idx >= 0 && idx < rows.Count ? rows[idx] : null;
            }
            lv.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 1) return;
                var pp = RowAt(e.position); if (pp == null) return;
                e.StopImmediatePropagation(); lv.schedule.Execute(() => DropPlayer(pp));
            }, TrickleDown.TrickleDown);
            Draggable(lv, RowAt, OpenPlayer);   // satırı tut → sahaya / tabloda bir satıra sürükle; kaymadan bırak → oyuncu sayfası
            // Tablo bırakma hedefi: yedek satırı → o yedek yeri (yer değiştirir), ilk 11 satırı → o saha yeri, kadro dışı satır ya da satırların altı → ilk boş yedek yeri (yoksa uyarı)
            _table = lv;
            _tableRowAt = pos => { var sv = lv.Q<ScrollView>(); if (sv == null) return -1; var local = sv.contentContainer.WorldToLocal(pos); if (local.y < 0) return -1; int idx = (int)(local.y / lv.fixedItemHeight); return idx >= 0 && idx < rows.Count ? idx : -1; };
            _tableCodeAt = pos =>
            {
                int idx = _tableRowAt(pos); string code = idx < 0 ? "-" : rows[idx] == null ? (vacRow.TryGetValue(idx, out var vcode) ? vcode : "-") : SquadPage.MatchSlot(lu, rows[idx].Id, _benchLim);   // boş satır → o boş yer; sınırı aşan yedek yeri kadro dışı satırı gibi
                if (code != "-") return code;
                for (int i = 1, lim = Session.BenchLimit(club.Id); i <= lim; i++) if (!lu.PlayerAt("S" + i).HasValue) return "S" + i;   // sıradaki maçın sınırı içinde
                return "";   // yedek dolu
            };
            body.Add(lv);
            return w;
        }

        // ---------- Sürükle-bırak ----------
        /// <summary>Elemanı sürüklenebilir yapar (formalı kartta formadan da tutulur; hedef isabeti Kits.Hit — kart ya da forması). pick: basılan noktadaki oyuncu (kart/satırda sabit, tabloda satırdan). Basılı tutup 5 px'den çok kayınca hayalet kart belirir ve sahadaki boş
        /// yerler görünür; bırakınca altındaki hedefe (kart / boş yer / yedek slotu) taşınır. Kaymadıysa onClick(oyuncu) — oyuncu sayfası (olay dışında).</summary>
        private void Draggable(VisualElement el, Func<UnityEngine.Vector2, Player> pick, Action<Player> onClick)
        {
            el.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0 || InDd(e.target)) return;   // ▾ düğmesi sürükleme / tık başlatmaz
                var p = pick(e.position); if (p == null) return;
                _dragId = p.Id; _dragging = false; _downPos = e.position;
            }, TrickleDown.TrickleDown);
            el.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (_dragId < 0) return;
                if (!_dragging)
                {
                    if (((UnityEngine.Vector2)e.position - _downPos).magnitude < 5f) return;
                    _dragging = true;
                    el.CapturePointer(e.pointerId);
                    var p = World.GetPlayer(_dragId);
                    _ghost = new VisualElement(); _ghost.AddToClassList("tac-ghost"); _ghost.AddToClassList("tac-ghost-lg"); _ghost.pickingMode = PickingMode.Ignore;
                    var name = new Label(ShortName(p?.Name ?? "")); name.AddToClassList("tac-ghost-name"); _ghost.Add(name);
                    _page.Add(_ghost);
                    ShowFit(p);   // sahadaki her yer sürüklenen oyuncunun o yerdeki yıldızına göre renklenir (FM): kırmızı < 2½ · turuncu 2½ · sarı 3 · koyu yeşil 3½ · parlak yeşil 4+
                    _pitch?.AddToClassList("dragging");   // kartlar yerinde kalır; yalnız boş bir halkayı örten kartın satırı kendi sütununa açılır (DragPositions — hiçbir halka kartın altında kalmaz)
                    LayoutCards(dragging: true);
                }
                var local = _page.WorldToLocal(e.position);
                _ghost.style.left = local.x - CardW / 2f; _ghost.style.top = local.y - 20;   // hayalet kartın eninde, imleç ortasında
                foreach (var (t, _) in _targets) t.EnableInClassList("drop-hover", Kits.Hit(t, e.position));
                if (_table != null) { int idx = _table.worldBound.Contains(e.position) ? _tableRowAt(e.position) : -1; if (idx >= 0) _table.SetSelectionWithoutNotify(new[] { idx }); else _table.ClearSelection(); }   // tabloda altındaki satır vurgulanır (bırakma hedefi)
            }, TrickleDown.TrickleDown);
            el.RegisterCallback<PointerUpEvent>(e =>
            {
                if (_dragId < 0) return;
                int id = _dragId; bool wasDrag = _dragging;
                if (el.HasPointerCapture(e.pointerId)) el.ReleasePointer(e.pointerId);
                EndDrag();
                if (!wasDrag) { var cp = World.GetPlayer(id); if (cp != null && onClick != null) el.schedule.Execute(() => onClick(cp)); return; }
                string code = null;
                foreach (var (t, c) in _targets) if (Kits.Hit(t, e.position)) { code = c; break; }
                if (code == null && _table != null && _table.worldBound.Contains(e.position)) { code = _tableCodeAt(e.position); if (code == "") { UIShell.Instance.Toast("The bench is full — drop him onto a substitute to swap"); return; } }
                if (code == null) return;                             // hedef dışına bırakıldı → hiçbir şey
                if (MyClub.Lineup == null || MyClub.Lineup.SlotOf(id) == code) return;         // kurulmamış yuva / kendi yerine
                var r = Do(new LineupCommand { Op = LineupOp.MoveTo, PlayerId = id, Slot = code });   // doluysa yer değiştirir, boşsa taşır
                if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
                el.schedule.Execute(() => UIShell.Instance.Rebuild());
            }, TrickleDown.TrickleDown);
            el.RegisterCallback<PointerCaptureOutEvent>(_ => { if (_dragId >= 0) EndDrag(); });
        }

        private static readonly string[] FitClasses = { "fit-s1", "fit-s2", "fit-s3", "fit-s4", "fit-s5" };
        private static string FitClass(double stars) => stars >= 3.5 ? "fit-s5" : stars >= 3.0 ? "fit-s4" : stars >= 2.5 ? "fit-s3" : stars >= 2.0 ? "fit-s2" : "fit-s1";
        private static string HalfStarText(double stars) => stars - Math.Floor(stars) >= 0.5 ? $"{(int)Math.Floor(stars)}½" : ((int)Math.Floor(stars)).ToString();

        /// <summary>Sürükleme başlarken: sahadaki her yer (boş halka ve dolu kart) sürüklenen oyuncunun O YERDEKİ yıldızına göre renklenir (PositionFit.StarsAtSlot — kartların yıldızıyla aynı hesap;
        /// kapsama planıyla aynı ölçek: kırmızı &lt; 2½ · turuncu 2½ · sarı 3 · yeşil 3½ · koyu yeşil 4+), boş halkanın üstünde yıldız sayısı yazar. Yedek yerleri renklenmez.</summary>
        private void ShowFit(Player p)
        {
            if (p == null) return;
            foreach (var (t, code) in _targets)
            {
                if (!Lineup.IsPitchCode(code)) continue;
                double st = PositionFit.StarsAtSlot(p, code);
                t.AddToClassList(FitClass(st));
                var l = t.Q<Label>(className: "tac-empty-stars"); if (l != null) l.text = HalfStarText(st);
            }
        }

        private void ClearFit()
        {
            foreach (var (t, _) in _targets) { foreach (var c in FitClasses) t.RemoveFromClassList(c); var l = t.Q<Label>(className: "tac-empty-stars"); if (l != null) l.text = ""; }
        }

        private void EndDrag()
        {
            _dragId = -1; _dragging = false;
            if (_ghost != null) { _ghost.RemoveFromHierarchy(); _ghost = null; }
            _pitch?.RemoveFromClassList("dragging");
            ClearFit();
            LayoutCards(dragging: false);   // bırakınca kapanmış düzen (çakışan satır yoksa zaten değişmez)
            foreach (var (t, _) in _targets) t.EnableInClassList("drop-hover", false);
            _table?.ClearSelection();
        }

        // ---------- Diziliş menüsü: solda hazır dizilişler, sağda üstüne gelinenin mini şeması ----------
        private VisualElement _formPop, _formBtn;

        /// <summary>Mini diziliş şeması: yeşil saha (orta çizgi, orta yuvarlak, ceza sahaları) ve 11 yerin noktası — renk yerin mevki grubunun (kaleci sarı, defans mavi, orta saha mor, forvet yeşil).</summary>
        internal static VisualElement MiniFormation(IEnumerable<string> codes)
        {
            var pitch = new VisualElement { pickingMode = PickingMode.Ignore }; pitch.AddToClassList("form-mini");
            foreach (var cls in new[] { "mp-form-half", "mp-form-circle", "mp-form-box-top", "mp-form-box-bottom" }) { var l = new VisualElement { pickingMode = PickingMode.Ignore }; l.AddToClassList(cls); pitch.Add(l); }
            if (codes != null)
            {
                var list = codes.ToList(); var x = SpreadX(list);   // satırdaki noktalar eşit aralıkla (taktik sahasının kartlarıyla aynı hesap)
                foreach (var code in list)
                {
                    var sl = Lineup.Slot(code); if (sl == null) continue;
                    var dot = new VisualElement { pickingMode = PickingMode.Ignore }; dot.AddToClassList("form-dot"); dot.AddToClassList(SquadPage.SlotGroupClass(code));
                    dot.style.left = new Length(x.TryGetValue(code, out var px) ? px : ColX[sl.Col], LengthUnit.Percent); dot.style.top = new Length(RowY[sl.Row], LengthUnit.Percent);
                    pitch.Add(dot);
                }
            }
            return pitch;
        }

        /// <summary>Diziliş menüsü: düğmenin altında; solda hazır dizilişlerin adları (etkin olan vurgulu), sağda üstüne gelinen dizilişin mini şeması (açılışta bugünkü diziliş — hazır değilse sahadaki dolu yerler).
        /// Satıra tıklayınca diziliş o olur (ilk 11 yeni şekle yeniden oturtulur); dışarı tıklayınca ya da düğmeyle kapanır.</summary>
        private void OpenFormationMenu(VisualElement anchor, string cur)
        {
            CloseFormationMenu(); CloseSlotMenu();
            var lu = MyClub?.Lineup; if (_page == null) return;   // lu null: kurulmamış yuva — seçilen diziliş yuvayı kurar
            var pop = new VisualElement(); pop.AddToClassList("form-pop"); _formPop = pop;
            var list = new VisualElement(); list.AddToClassList("form-list"); pop.Add(list);
            var preview = new VisualElement(); preview.AddToClassList("form-preview"); pop.Add(preview);
            var title = new Label(""); title.AddToClassList("form-preview-title"); preview.Add(title);
            VisualElement mini = null;
            void Show(string name, IEnumerable<string> codes) { title.text = name; if (mini != null) preview.Remove(mini); mini = MiniFormation(codes); preview.Add(mini); }
            var famM = MyClub.Familiarity; var all = famM.AllFormations().ToList(); int curIdx = famM.IndexOf(lu);   // hazır dizilişler + kulübün kayıtlı özel dizilişleri; curIdx −1: kayıtsız özel şekil / kurulmamış yuva
            for (int fi = 0; fi < all.Count; fi++)
            {
                var (name, slots) = all[fi]; bool isCur = fi == curIdx;
                var item = new Label(name); item.AddToClassList("form-item"); if (isCur) item.AddToClassList("active");
                string nm = name; string[] sl = slots;
                item.RegisterCallback<MouseEnterEvent>(_ => Show(nm, sl));
                item.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (e.button != 0) return; e.StopPropagation();
                    var page = _page; CloseFormationMenu();
                    if (isCur) return;
                    var r = Do(new LineupCommand { Op = LineupOp.SetFormation, Formation = nm });
                    if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
                    page.schedule.Execute(() => UIShell.Instance.Rebuild());   // sayfanın zamanlayıcısıyla (menü kapandı, kendi elemanları panelden ayrıldı)
                });
                list.Add(item);
            }
            if (lu == null) Show("----", Array.Empty<string>());
            else if (curIdx >= 0) Show(all[curIdx].name, all[curIdx].slots);
            else Show(cur + " (custom)", lu.ShapeCodes.ToArray());
            _page.Add(pop);
            // Konum: düğmenin altında, sığmazsa üstünde / sola kaydırılmış
            const float W = 340f; float H = 8 + all.Count * 30 + 8;
            var a = _page.WorldToLocal(new UnityEngine.Vector2(anchor.worldBound.xMin, anchor.worldBound.yMax));
            float pw = _page.resolvedStyle.width, ph = _page.resolvedStyle.height;
            float left = a.x, top = a.y + 4;
            if (!float.IsNaN(pw) && pw > 0 && left + W > pw - 8) left = Math.Max(8, pw - W - 8);
            if (!float.IsNaN(ph) && ph > 0 && top + H > ph - 8) { float above = _page.WorldToLocal(new UnityEngine.Vector2(0, anchor.worldBound.yMin)).y - H - 4; top = above >= 0 ? above : Math.Max(8, ph - H - 8); }
            pop.style.left = left; pop.style.top = top; pop.style.width = W;
        }

        private void CloseFormationMenu()
        {
            if (_formPop == null) return;
            _formPop.RemoveFromHierarchy(); _formPop = null;
        }

        // ---------- Yer menüsü (FM: kartta adın altındaki ▾ ve kadro tablosunda adın yanındaki ▾) ----------
        private VisualElement _slotPop;

        private static bool IsInside(VisualElement v, VisualElement root) { while (v != null) { if (v == root) return true; v = v.parent; } return false; }
        private static bool InDd(IEventHandler t) { var v = t as VisualElement; while (v != null) { if (v.ClassListContains("dd-arrow")) return true; v = v.parent; } return false; }

        private static Texture2D _arrowTex;
        /// <summary>Aşağı üçgen dokusu (18×12, beyaz, kenarlar 4×4 örneklemeyle yumuşak); USS'de background-size / position ile kutuya oturur.</summary>
        internal static Texture2D ArrowTexture()
        {
            if (_arrowTex != null) return _arrowTex;
            const int W = 18, H = 12; var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { name = "dd-arrow", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            // üçgen (resim koordinatı, y aşağı): A(1.5, 2.5) · B(16.5, 2.5) · C(9, 10)
            float ax = 1.5f, ay = 2.5f, bx = 16.5f, by = 2.5f, cx = 9f, cy = 10f;
            bool Inside(float x, float y)
            {
                float d1 = (x - bx) * (ay - by) - (ax - bx) * (y - by), d2 = (x - cx) * (by - cy) - (bx - cx) * (y - cy), d3 = (x - ax) * (cy - ay) - (cx - ax) * (y - ay);
                bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0; return !(neg && pos);
            }
            for (int py = 0; py < H; py++) for (int px = 0; px < W; px++)
            {
                int hit = 0; for (int sy = 0; sy < 4; sy++) for (int sx = 0; sx < 4; sx++) if (Inside(px + (sx + 0.5f) / 4f, py + (sy + 0.5f) / 4f)) hit++;
                tex.SetPixel(px, H - 1 - py, new Color(1f, 1f, 1f, hit / 16f));
            }
            tex.Apply(); _arrowTex = tex; return tex;
        }

        /// <summary>▾ düğmesi: basınca o yerin menüsü açılır (sürükleme başlatmaz — Draggable "tac-dd" sınıfını atlar).</summary>
        private VisualElement DdButton(string code, string cls)
        {
            // Ok: yazı tipi glifi (kartta çıkmıyordu) ya da Painter2D (kartta çıkmıyordu) yerine ARKA PLAN RESMİ — çalışma zamanında üretilen 18×12 px üçgen dokusu (arka plan rengi kartta da çiziliyor)
            var dd = new VisualElement(); dd.AddToClassList("dd-arrow"); dd.AddToClassList(cls); dd.tooltip = "Who else can play here";   // sınıf adı "dd-arrow": "tac-dd" taktik açılır listelerinin sınıfıydı (width 100% / height 32 px) — kartta ok kartın dışına taşıp görünmüyordu
            dd.style.backgroundImage = new StyleBackground(ArrowTexture());
            dd.RegisterCallback<PointerDownEvent>(e => { if (e.button != 0) return; e.StopPropagation(); string c = dd.userData as string ?? code; if (_slotPop != null && _slotPopCode == c) { CloseSlotMenu(); return; } OpenSlotMenu(c, dd); });
            return dd;
        }

        /// <summary>Tactics tablosunun PKD sütunu (SquadPage.SlotCol'un eşi): sıradaki maçın kağıdındaki yer; BOŞ SATIRDA (rows'ta null — dizilişin boş yeri, vacRow: satır → yer kodu) yerin kodu soluk rozetle.
        /// İlk 11 ile yedeklerin sınırındaki turuncu çizgi boş satırları da ilk 11'den sayar.</summary>
        private Column TacSlotCol(List<Player> rows, Lineup lu, Dictionary<int, string> vacRow)
        {
            var c = new Column { name = "pkd", title = "PKD", width = 58, resizable = false }; SquadPage.CenterHeader(c);
            c.makeCell = () =>
            {
                var w = new VisualElement(); w.AddToClassList("icon-cell");
                var l = new Label(); l.AddToClassList("slot-badge"); w.Add(l);
                return w;
            };
            c.bindCell = (e, i) =>
            {
                var p = i >= 0 && i < rows.Count ? rows[i] : null; bool vacant = p == null;
                string s = vacant ? (vacRow.TryGetValue(i, out var vc) ? vc : "-") : SquadPage.MatchSlot(lu, p.Id, _benchLim);
                var l = (Label)e[0]; l.text = s == "-" ? "–" : s;
                l.ClearClassList(); l.AddToClassList("slot-badge");
                bool bench = Lineup.IsBenchCode(s);
                if (s == "-") l.AddToClassList("out");
                else if (bench) { l.AddToClassList("bench"); l.AddToClassList(PosClass(p.Position)); }
                else { l.AddToClassList(SquadPage.SlotGroupClass(s)); if (vacant) l.AddToClassList("vacant"); }
                e.tooltip = vacant ? "Starting XI — empty" : s == "-" ? "Not in the matchday squad" : bench ? "Substitute" : "Starting XI";
                bool Starter(int k) => k >= 0 && k < rows.Count && (rows[k] == null ? vacRow.ContainsKey(k) : Lineup.IsPitchCode(lu?.SlotOf(rows[k].Id) ?? "-"));
                bool sep = bench && i > 0 && i == (lu?.StarterCount ?? -1) + vacRow.Count && Starter(i - 1);
                void MarkRow() { var row = e.parent; while (row != null && !row.ClassListContains("unity-multi-column-view__row-container")) row = row.parent; row?.EnableInClassList("pick-sep", sep); }
                if (e.parent != null) MarkRow(); else e.schedule.Execute(MarkRow);
            };
            return c;
        }

        /// <summary>Kadro tablosunda NAME'in sağındaki dar sütun: ▾ (yalnız sahada yeri olan satırlarda; o yerin alternatiflerini açar).</summary>
        private Column DdCol(List<Player> rows, Lineup lu)
        {
            var c = new Column { name = "dd", title = "", width = 28, resizable = false, sortable = false };
            SquadPage.CenterHeader(c);
            c.makeCell = () => { var w = new VisualElement(); w.AddToClassList("icon-cell"); w.Add(DdButton("", "name-dd")); return w; };
            c.bindCell = (e, i) =>
            {
                var p = rows[i]; var code = lu?.SlotOf(p.Id) ?? "-"; var dd = e[0];
                dd.userData = code; dd.style.display = Lineup.IsPitchCode(code) ? DisplayStyle.Flex : DisplayStyle.None;   // yalnız sahadaki yerler (yedek yerinde menü yok)
            };
            return c;
        }

        private string _slotPopCode;

        /// <summary>Yer menüsü: o yerde oynayabilecek herkes (kadrodaki oyuncunun kendisi hariç) o yerdeki yıldızına göre büyükten küçüğe — PKD · POS · yıldız · NAME · INF · CON · SHP · MOR · AV RAT
        /// (yedek yeri için yıldız = kendi mevkisindeki). Satıra tıklayınca oyuncu o yere geçer (yer doluysa yer değiştirirler: çıkan, gelenin eski yerine — yedeğe ya da kadro dışına).
        /// Menü çapanın altında açılır, sayfaya sığmazsa sola / yukarı kayar; dışarı tıklayınca, ✕ ile ya da seçimle kapanır.</summary>
        private void OpenSlotMenu(string code, VisualElement anchor)
        {
            CloseSlotMenu();
            var club = MyClub; var lu = club?.Lineup; if (lu == null || _page == null) return;
            var slot = Lineup.Slot(code); bool bench = Lineup.IsBenchCode(code);
            if (slot == null) return;   // menü yalnız saha yerleri için (yedek yerinde açılmaz)
            var occupant = lu.PlayerAt(code);
            double StarsAt(Player p) => bench || slot == null ? p.CurrentStars : PositionFit.StarsAtSlot(p, code);
            // Saha yeri: o yerde Ineffectual (puan 1–4) olanlar listeye girmez (yedek yeri için herkes)
            var cands = World.PlayersOf(club).Where(p => (!occupant.HasValue || p.Id != occupant.Value) && (bench || slot == null || PositionFit.FamiliarityAtSlot(p, slot) != Familiarity.Ineffectual)).OrderByDescending(StarsAt).ThenBy(p => p.Name).ToList();
            var pop = new VisualElement(); pop.AddToClassList("slot-pop"); _slotPop = pop; _slotPopCode = code;
            var head = new VisualElement(); head.AddToClassList("slot-pop-head");
            var occ = occupant.HasValue ? World.GetPlayer(occupant.Value) : null;
            // Başlık: "SWAP <yerdeki> WITH…" (yer boşsa "<yer> (kod) — PICK A PLAYER"); altta açıklama satırı yok
            string title = occ != null ? $"SWAP {occ.Name.ToUpperInvariant()} ({code}, {StarsAt(occ):0.#}★) WITH…" : $"{(slot?.Title ?? code).ToUpperInvariant()} ({code}) — PICK A PLAYER";
            var tl = new Label(title); tl.AddToClassList("slot-pop-title"); head.Add(tl);
            var close = new Button(CloseSlotMenu) { text = "✕" }; close.AddToClassList("slot-pop-close"); head.Add(close);
            pop.Add(head);
            var cols = new Columns();
            cols.Add(SquadPage.SlotCol(cands, lu, _benchLim));
            cols.Add(SquadPage.InfCol(cands));   // Squad'daki gibi yer rozetinin hemen yanında
            cols.Add(SquadPage.TextCol(cands, "pos", "POS", 92, p => PositionFormat.Fm(p.Position, p.AltPositions)));
            cols.Add(SquadPage.StarCol(cands, "here", bench ? "CA" : $"AT {code}", p => { double st = StarsAt(p); return (st, st); }, false, 80));
            cols.Add(SquadPage.TextCol(cands, "name", "NAME", 150, p => p.Name));
            cols.Add(SquadPage.ConditionCol(cands, p => p.Condition));   // çubuklu gösterge
            cols.Add(SquadPage.SharpCol(cands));
            cols.Add(SquadPage.MoraleCol(cands));
            cols.Add(SquadPage.RatingCol(cands, "avr", "AV RAT", 58, p => p.AvgRating));
            var lv = SquadPage.MakeList(cands, cols, openOnClick: false, menu: false);
            int shown = Math.Min(8, cands.Count); lv.style.height = 28 + shown * 26 + 4; lv.style.flexGrow = 0;
            lv.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                var sv = lv.Q<ScrollView>(); if (sv == null) return;
                var local = sv.contentContainer.WorldToLocal(e.position); if (local.y < 0) return;
                int idx = (int)(local.y / lv.fixedItemHeight); if (idx < 0 || idx >= cands.Count) return;
                var pick = cands[idx]; e.StopPropagation();
                var r = Do(new LineupCommand { Op = LineupOp.MoveTo, PlayerId = pick.Id, Slot = code });   // doluysa yer değiştirir (yerdeki, seçilenin eski yerine: yedeğe ya da kadro dışına), boşsa taşır
                if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
                var page = _page; CloseSlotMenu();
                page.schedule.Execute(() => UIShell.Instance.Rebuild());   // SAYFANIN zamanlayıcısıyla: menü kapanınca listenin (lv) zamanlanmış işi çalışmaz (panelden ayrılan elemanın zamanlayıcısı durur) — komut işleniyor ama ekran yenilenmiyordu, değişiklik görünmüyordu
            }, TrickleDown.TrickleDown);
            pop.Add(lv);
            _page.Add(pop);
            // Konum: çapanın altında; sağa / aşağı taşarsa sola / yukarı
            const float W = 660f; float H = 28 + 6 + 28 + shown * 26 + 4 + 12;
            var a = _page.WorldToLocal(new UnityEngine.Vector2(anchor.worldBound.xMin, anchor.worldBound.yMax));
            float pw = _page.resolvedStyle.width, ph = _page.resolvedStyle.height;
            float left = a.x, top = a.y + 4;
            if (!float.IsNaN(pw) && pw > 0 && left + W > pw - 8) left = Math.Max(8, pw - W - 8);
            if (!float.IsNaN(ph) && ph > 0 && top + H > ph - 8) { float above = _page.WorldToLocal(new UnityEngine.Vector2(0, anchor.worldBound.yMin)).y - H - 4; top = above >= 0 ? above : Math.Max(8, ph - H - 8); }
            pop.style.left = left; pop.style.top = top; pop.style.width = W;
        }

        private void CloseSlotMenu()
        {
            if (_slotPop == null) return;
            _slotPop.RemoveFromHierarchy(); _slotPop = null; _slotPopCode = null;
        }

        /// <summary>Sağ tık (PointerDown, düğme 1; ContextClickEvent çalışma zamanında gelmiyor) → kadro dışı. Yeniden çizim olay dışında.</summary>
        private void RightClickDrops(VisualElement el, Player p)
        {
            el.RegisterCallback<PointerDownEvent>(e => { if (e.button == 1) { e.StopImmediatePropagation(); el.schedule.Execute(() => DropPlayer(p)); } }, TrickleDown.TrickleDown);
        }

        /// <summary>Sağ tık. Kadrodaki oyuncu (ilk 11 ya da yedek) kadro dışına alınır — sahadaysa yeri dizilişte boş kalır, yedekse yedekler yeniden numaralanır. KADRO DIŞINDAKİ oyuncu (sıradaki maçın kağıdında
        /// olmayan; yurt içi maçta S10–S12'deki de) sıradaki maçın ilk boş yedek yerine girer; yedek doluysa bildirim. Başarılı hamlede bildirim çıkmaz — değişiklik ekranda görünür.</summary>
        private void DropPlayer(Player p)
        {
            var lu = MyClub.Lineup; if (lu == null) return;
            if (SquadPage.MatchSlot(lu, p.Id, _benchLim) == "-")
            {
                string free = null;
                for (int i = 1; i <= _benchLim; i++) if (!lu.PlayerAt("S" + i).HasValue) { free = "S" + i; break; }
                if (free == null) { UIShell.Instance.Toast("The bench is full"); return; }
                var rb = Do(new LineupCommand { Op = LineupOp.MoveTo, PlayerId = p.Id, Slot = free });
                if (!rb.Ok) { UIShell.Instance.Toast(rb.Message); return; }
                UIShell.Instance.Rebuild();
                return;
            }
            var r = Do(new LineupCommand { Op = LineupOp.Drop, PlayerId = p.Id });
            if (!r.Ok) { UIShell.Instance.Toast(r.Message); return; }
            UIShell.Instance.Rebuild();
        }

        /// <summary>Kartta ad: uzun adlarda ilk adın baş harfi ("K. Mbappé"); 14 karakterden kısa ad olduğu gibi.</summary>
        private static string ShortName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length <= 14) return name;
            var parts = name.Split(' ');
            if (parts.Length < 2) return name;
            return parts[0].Substring(0, 1) + ". " + string.Join(" ", parts.Skip(1));
        }
    }
}
