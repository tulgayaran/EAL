using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        // Maç içi dakika eşikleri ilk yarının ek süresini ikinci yarıya taşımaz.
        // Soğuma ve iki değişiklik arası bekleme süreleri ise gerçek oyun saatiyle ölçülür.
        private double MatchMinute => _period == 0 ? Math.Min(45, _tm / 60)
            : _period == 1 ? 45 + (_tm - _r.FirstHalfSeconds) / 60
            : _period == 2 ? 90 + (_tm - _r.EtStartSeconds) / 60
            : 90 + Math.Max(1, _c.ExtraTimeHalfMinutes) + (_tm - _r.EtHalfSeconds) / 60;

        // Aynı görevi iki oyuncu için de hedef mevkide değerlendir. Yedeğin sahaya
        // girmeden önceki Fam değeri 1'dir. Kadroya veya oyuncuya dokunma.
        private static double RotationEnergy(PS p) => p.Energy - 6 * p.Load.Fatigue - 9 * p.ReturnLoad;

        private static double SlotQuality(PS p, PitchSlot slot, int job)
        {
            double A(Attr a) => p.P.Attributes.Fm(a);
            var role = RolePlan.Role(job);
            bool wide = slot.Col == 0 || slot.Col == 4;
            double core;
            if (role == PlayerRole.AdvancedPlaymaker || role == PlayerRole.DeepLyingPlaymaker || role == PlayerRole.WidePlaymaker)
                core = (A(Attr.Passing) + A(Attr.Vision) + A(Attr.Decisions)) / 3;
            else if (slot.Row == 0)
                core = (2 * A(Attr.Finishing) + 2 * A(Attr.OffTheBall) + A(Attr.Composure)) / 5;
            else if (slot.Row >= 3 && !wide)
                core = (2 * A(Attr.Positioning) + A(Attr.Marking) + A(Attr.Tackling) + A(Attr.Anticipation)) / 5;
            else if (wide && slot.Row >= 3)
                core = (A(Attr.Positioning) + A(Attr.Tackling) + A(Attr.Pace) + A(Attr.Crossing)) / 4;
            else if (wide)
                core = (A(Attr.OffTheBall) + A(Attr.Dribbling) + A(Attr.Pace) + A(Attr.Crossing)) / 4;
            else
                core = (A(Attr.Passing) + A(Attr.Decisions) + A(Attr.FirstTouch) +
                    (slot.Row == 1 ? A(Attr.Vision) : A(Attr.Positioning))) / 4;
            double fit = job == 0 ? core : (core + RolePlan.Fit(p.P, job)) / 2;
            return fit * MatchRatings.FamiliarityFactor(PositionFit.FamiliarityAtSlot(p.P, slot))
                * MatchRatings.EnergyFactor(RotationEnergy(p));
        }

        private bool CardDanger(PS p) => p.Rec.Yellow == 1 && p.Rec.Fouls >= 2 &&
            (p.Rec.Fouls >= 3 || p.Anger >= 0.5) && _tm - p.Rec.OnSecond >= 600;

        private bool ExtraPossible(TS t) => _period < 2 && _ko != null && _ko.ExtraTime && ScoreMargin(t.Index) == 0;
        private bool LastChance(TS t) => t.SubsLeft == 1 || (!HalfBreak && !InWindow(t) && t.WindowsLeft == 1);
        private double MinutesLeft => Math.Max(0, (_r.TotalSeconds - _tm) / 60.0);

        private enum ChangeNeed { Fatigue, Card, Chase, Protect, Shape, Red, Injury }

        // Bir satırda ortak bağlam ve bütün adayların puanları. Takımın maç raporundaki
        // mevcut taktik günlüğü kullanılır, karar için yeni rastgele sayı çekilmez.
        private PS ChooseReplacement(TS t, PS off, string code, ChangeNeed need, Func<PS, bool> eligible = null)
        {
            var slot = Lineup.Slot(code);
            if (slot == null || slot.IsGk) return null;
            int job = t.In.Tactic?.Roles.At(code) ?? 0;
            double before = SlotQuality(off, slot, job), energy = RotationEnergy(off);
            bool same = off.Slot == code;
            bool emergency = need == ChangeNeed.Injury || need == ChangeNeed.Red;
            double minimum = need == ChangeNeed.Card ? 0.90 : 0.85;
            double best = double.NegativeInfinity;
            PS chosen = null;
            var choices = new System.Text.StringBuilder();
            foreach (var b in t.Bench)
            {
                if (b.OnPitch || b.Rec.OnSecond >= 0 || b.P.IsGoalkeeper ||
                    _waiting.Any(r => r.Team == t.Index && r.Edits.Any(e => e.Kind == 0 && e.B == b.P.Id))) continue;
                double fresh = RotationEnergy(b);
                var familiarity = PositionFit.FamiliarityAtSlot(b.P, slot);
                string skip = null;
                if (b.Rec.Injury.HasValue || b.Rec.Red) skip = "out";
                else if (eligible != null && !eligible(b)) skip = "profile";
                else if (!emergency && (int)familiarity > (int)Familiarity.Competent) skip = "fit";
                // Mevki değişiyorsa yalnız uyumlu aday için yeni dizilişteki görevi öngör.
                int targetJob = !same && skip == null && !emergency && t.In.Tactic != null
                    ? ProjectRoles(t, off, b, code).At(code) : job;
                double value = SlotQuality(b, slot, targetJob);
                if (skip == null && same && !emergency && value < before * minimum) skip = "quality";
                else if (skip == null && !emergency && (need == ChangeNeed.Card ? fresh < Math.Max(70, energy - 5) :
                    same ? fresh <= energy + (need == ChangeNeed.Protect ? 15 : 0) : fresh < 60)) skip = "energy";
                else if (skip == null && need == ChangeNeed.Chase && value < before && fresh < energy + 12) skip = "gain";
                if (skip == null && value > best) { chosen = b; best = value; }
                if (choices.Length > 0) choices.Append(", ");
                choices.Append(b.P.Id).Append('/').Append(Fd(value)).Append('/').Append((int)fresh)
                    .Append('/').Append(familiarity).Append('/').Append(targetJob).Append('/').Append(skip ?? "ok");
            }
            TacLog(t.Index, "SUB REVIEW", $"{need} {off.P.Id} {off.Slot} → {code} {RolePlan.Label(job)} " +
                $"quality {Fd(before)}, energy {(int)energy}, load {Fd(off.Load.Fatigue)}, return {Fd(off.ReturnLoad)}, " +
                $"injury {off.Rec.Injury.HasValue}, card risk {CardDanger(off)}, margin {ScoreMargin(t.Index)}, " +
                $"left {Fd(MinutesLeft)}m, ET {ExtraPossible(t)}, subs {t.SubsLeft}, windows {t.WindowsLeft}, " +
                $"open {InWindow(t) || HalfBreak}, last {LastChance(t)}, best {chosen?.P.Id ?? -1}. " +
                $"ID/quality/energy/fit/job/check {choices}");
            return chosen;
        }

        private void AutoSubs()
        {
            if (!EligibleStop || _period == 0) return;
            foreach (var t in _t)
            {
                if (t.In.Human || !CanSub(t) || t.AiHoles.Count != 0 || t.LastReviewStop == _stop || t.PlanStop == _stop) continue;
                if (_tm - t.LastSubCheck < 45) continue;
                double min = MatchMinute;
                int margin = ScoreMargin(t.Index);
                double threshold = 62 - 0.1 * (min - 60);
                bool last = LastChance(t), extra = ExtraPossible(t);
                bool preserve = last && (min < 75 || extra);
                bool Risk(PS p) => p.Row >= 2 && CardDanger(p);
                var field = t.Pitch.Where(p => !p.Gk && _tm - p.Rec.OnSecond >= 600).ToList();
                bool urgent = field.Any(p => RotationEnergy(p) < 45 || p.Rec.Injury.HasValue);
                bool danger = field.Any(Risk);
                // Saat tek başına değişiklik sebebi değildir. Erken tükenme ve maç
                // olayları ilk olağan kontrolü öne çeker. Aynı duruşu iki kez işleme.
                bool changed = t.ReviewMargin != margin || t.ReviewMen != t.Men || t.ReviewDanger != danger || t.ReviewUrgent != urgent;
                if (!urgent && min < (danger ? 55 : 60 + t.AiJit)) continue;
                if (_tm - t.LastSubCheck < (changed ? 45 : 150)) continue;
                if (!HalfBreak && !InWindow(t) && _tm - t.WindowAt < (urgent ? 150 : _c.MatchSubAiGap)) continue;
                t.LastReviewStop = _stop;
                t.LastSubCheck = _tm;
                t.ReviewMargin = margin; t.ReviewMen = t.Men; t.ReviewDanger = danger; t.ReviewUrgent = urgent;
                if (MinutesLeft < 1 && !extra && !urgent && !danger) continue;
                if (preserve && !urgent)
                {
                    TacLog(t.Index, "SUB REVIEW", $"reserve last opportunity, margin {margin}, ET {extra}, left {Fd(MinutesLeft)}m");
                    continue;
                }
                // Skoru korurken kartlı savunmacı, gol ararken bitkin hücumcu öncelikli.
                double Priority(PS p) => threshold - RotationEnergy(p) +
                    (Risk(p) && !(last && margin < 0) ? (margin > 0 ? 32 : 24) : 0) +
                    (margin < 0 && p.Row <= 1 ? 4 : 0) + (p.Rec.Injury.HasValue ? 30 : 0);
                int used = 0;
                foreach (var p in field.OrderByDescending(Priority))
                {
                    if (!CanSub(t) || used >= (last && !extra ? 3 : 2)) break;
                    if (used > 0 && (t.SubsLeft <= t.WindowsLeft || extra && t.SubsLeft == 1 ||
                        margin < 0 && min >= 65 && t.AiAttSubs < 2 && !urgent)) break;
                    double e = RotationEnergy(p);
                    bool severe = e < 45 || p.Rec.Injury.HasValue;
                    bool card = Risk(p) && !severe && !(last && (preserve || margin < 0));
                    if (!card && !severe && (e >= threshold || preserve || MinutesLeft < 3 && !extra && margin == 0)) continue;
                    var sub = ChooseReplacement(t, p, p.Slot, card ? ChangeNeed.Card : ChangeNeed.Fatigue,
                        card ? new Func<PS, bool>(b => AiNatural(b.P, p.Slot)) : null);
                    if (sub == null) continue;
                    TacLog(t.Index, "SUB", (card ? "second yellow risk" : "fatigue") +
                        (used > 0 ? " (same stoppage)" : "") +
                        $" — {Surname(sub.P.Name)} for {Surname(p.P.Name)} ({p.Slot}, energy {Fd(e)} → {Fd(RotationEnergy(sub))}, fouls {p.Rec.Fouls})");
                    Substitute(t, p, sub, p.Slot);
                    used++;
                }
            }
        }

        // =====================================================================
        // Yapay zekâ menajer — maç içi kararlar (seçenekli, ağırlıklı kura)
        // =====================================================================
        private int _matchSeed;   // maçın seed'i (Begin): oyuncu başına moral kuralarının tuzu (MoraleModel.Salt — oyunun zar sırasını kaydırmaz)
        private Random _aiRng;   // yapay zekâ menajerin kura zarı (Begin'de seed'den): ana zardan ayrı akış — kura çekmek oyunun zar sırasını kaydırmaz; aynı seed + aynı komutlar aynı kararları verir (canlı maç = gün sonu)

        /// <summary>SEÇENEKLİ KARAR: seçeneklerin ağırlığına göre kura (ağırlığı 0 olan çekilmez; hepsi 0 ise −1). Yapay zekâ menajer her durumda tek doğruyu oynamaz: seçenekleri tartar,
        /// çoğunlukla ağır basanı, bazen ötekini seçer — aynı durum iki maçta farklı hamleyle karşılanabilir. Ağırlıkların hepsi GameConfig.Ai*.</summary>
        private int AiPick(params double[] w)
        {
            double sum = 0; foreach (var x in w) sum += Math.Max(0, x);
            if (sum <= 0) return -1;
            double r = _aiRng.NextDouble() * sum;
            for (int i = 0; i < w.Length; i++) { r -= Math.Max(0, w[i]); if (r < 0) return i; }
            return w.Length - 1;
        }
        /// <summary>Karakterin "dokunma" seçeneğine çarpanı: hamle karakterine uyuyorsa (temkinli menajer için savunma önlemi, cesur menajer için hücum hamlesi) dokunmama seyrekleşir (AiProfileActK),
        /// tersiyse sıklaşır (AiProfileHoldK); dengeli menajerde 1.</summary>
        private double AiStayK(AiProfile prof, bool defensive)
            => prof == AiProfile.Balanced ? 1.0 : (prof == AiProfile.Cautious) == defensive ? _c.AiProfileActK : _c.AiProfileHoldK;
        private static double AiW(double[] w, int i) => w != null && i < w.Length ? Math.Max(0, w[i]) : 0;
        private static int AiFit(PS p, string slotCode) => PositionFit.BestAtSlot(p.P, slotCode).ovr;
        private static bool AiNatural(Player p, string slotCode) => (int)PositionFit.FamiliarityAtSlot(p, slotCode) <= (int)Familiarity.Accomplished;
        private static string AiFreeSlot(TS t, params string[] codes) { foreach (var code in codes) if (!t.Pitch.Any(p => p.Slot == code)) return code; return null; }
        private static RolePlan ProjectRoles(TS t, PS off = null, PS sub = null, string target = null)
        {
            var shape = new Lineup();
            foreach (var p in t.Pitch)
                if (p != off) shape.Slots[p.P.Id] = p.Slot;
            if (sub != null) shape.Slots[sub.P.Id] = target;
            var tac = t.In.Tactic;
            var plan = new Tactic { Lineup = shape, Style = tac.Style, Mentality = tac.Mentality };
            return AiTactics.RolesFor(plan, id => t.All.First(p => p.P.Id == id).P, t.In.Practice);
        }

        private void RefreshAiRoles(TS t)
        {
            if (t.In.Human || t.In.Tactic == null) return;
            t.In.Tactic.Roles = ProjectRoles(t);
            TacLog(t.Index, "ROLES", string.Join(", ", t.Pitch.Select(p => $"{p.Slot} {RolePlan.Label(p.Job)}")));
        }

        private bool CanPlanChange(TS t) => CanSub(t) && t.PlanStop != _stop && t.AiHoles.Count == 0 &&
            (HalfBreak || _tm - t.WindowAt >= _c.MatchSubAiGap || InWindow(t) && t.SubsLeft > t.WindowsLeft) &&
            !(LastChance(t) && (MatchMinute < 75 || ExtraPossible(t)));

        // Yedek forvet sahaya ancak boş ve uygun bir hücum mevkisinde girer.
        private void ChaseWithForward(TS t)
        {
            var fs = AiFreeSlot(t, "STL", "STR", "STC");
            if (fs == null || t.Pitch.Count(p => p.Row == 0) >= 2) return;
            var mids = t.Pitch.Where(p => IsCentralMid(p)).ToList();
            var off = t.Pitch.Where(p => p.Row == 1 || mids.Count >= 2 && p.Row == 2 && IsCentralMid(p))
                .Where(p => _tm - p.Rec.OnSecond >= 600)
                .OrderBy(p => p.Row).ThenBy(RotationEnergy).FirstOrDefault();
            if (off == null) return;
            var sub = ChooseReplacement(t, off, fs, ChangeNeed.Shape, b => AiNatural(b.P, fs));
            if (sub == null) return;
            TacLog(t.Index, "SUB", $"forward on — {Surname(sub.P.Name)} at {fs} for {Surname(off.P.Name)} ({off.Slot})");
            t.PlanStop = _stop;
            Substitute(t, off, sub, fs);
            t.AiAttSubs = 2;
        }

        private static bool IsCentralMid(PS p) => (p.Row == 2 || p.Row == 3) && p.Col >= 1 && p.Col <= 3;



        /// <summary>Yapay zekâ takımında boş kalan yer (kırmızı kart, değişiksiz sakatlık, kaleye geçen ya da kaleci için çıkan oyuncunun yeri): menajer ilk ölü topta karar verir (AiCoverHole).</summary>
        private void AiHole(TS t, string slotCode)
        {
            if (t.In.Human || slotCode == null || slotCode == "GK" || Lineup.Slot(slotCode) == null) return;
            t.AiHoles.Add(slotCode); t.AiNext = Math.Min(t.AiNext, _tm);
        }
        /// <summary>Sahadaki oyuncuyu başka yere alır (olay yazmaz; yer aşinalığı yenilenir). Şekil AiReshaped ile kurulur.</summary>
        private void AiPlace(PS p, string slotCode)
        {
            var slot = Lineup.Slot(slotCode); if (slot == null || slot.IsGk || p.Gk) return;
            if (p.Slot == slotCode) return;
            PlaceInSlot(p, slot);
        }
        private void AiReshaped(TS t)
        {
            RefreshShape(t);
            if (_halfKick) HalfKickReshape();
        }
        /// <summary>Sahadaki diziliş "4-4-1" biçiminde (defans-DM-orta-hücum ortası-forvet; boş hat atlanır).</summary>
        private static string ShapeName(TS t)
        {
            var byRow = new int[6]; foreach (var p in t.Pitch) if (!p.Gk && p.Row >= 0 && p.Row <= 4) byRow[p.Row]++;
            var parts = new List<string>(); for (int r = 4; r >= 0; r--) if (byRow[r] > 0) parts.Add(byRow[r].ToString());
            return parts.Count == 0 ? "—" : string.Join("-", parts);
        }
        /// <summary>Ölçüm (konsol): takımın o anki dizilişi ve sahadaki yer kodları.</summary>
        public string ShapeOf(int team) => ShapeName(_t[team]);
        public List<string> SlotsOf(int team) => _t[team].Pitch.Where(p => !p.Gk).Select(p => p.Slot).ToList();
        /// <summary>Ölçüm (konsol): belirli bir yerdeki oyuncuyu hemen oyundan atar (kırmızı kart) — yapay zekâ menajerin eksik kalınca verdiği kararların ölçümü. false: o yerde oyuncu yok.</summary>
        public bool DebugSendOffSlot(int team, string slotCode)
        {
            var t = _t[team]; var p = t.Pitch.FirstOrDefault(x => x.Slot == slotCode); if (p == null) return false;
            SendOff(t, p, "Red card (debug)", true); return true;
        }

        /// <summary>EKSİK KALINCA (kırmızı kart; değişiksiz sakatlık; kaleci için çıkan ya da kaleye geçen oyuncunun yeri) — karar, kaybedilen hatta göre üç seçenekten kurayla:
        /// (1) DEĞİŞİKLİK: bir hücumcu çıkar, boşalan yere o yeri iyi oynayan (Natural / Accomplished) yedek girer; (2) KAYDIRMA: değişiklik yok, sahadakilerle hat yeniden kurulur — vazgeçilen hücumcu
        /// boşluğa geçer ya da (yerdeki OVR toplamı daha yüksekse) başka bir oyuncu boşluğa, vazgeçilen onun yerine; (3) DOKUNMA: diziliş eksik haliyle kalır.
        /// Ağırlıklar: savunma oyuncusu (kanat bek dâhil) kaybında AiRedDefender, orta saha (ön libero dâhil) kaybında AiRedMidfield [değişiklik, kaydırma, dokunma]; uygun yedek ya da değişiklik hakkı yoksa
        /// değişikliğin payının %60'ı kaydırmaya geçer. "Dokunma" karaktere göre (temkinli × AiProfileActK, cesur × AiProfileHoldK) ve geride AiRedChaseMinute'tan sonra × AiRedChaseKeep (hücumcu feda edilmez).
        /// Vazgeçilecek yer hücumdan seçilir, sırayla: iki forvetten biri · hücum ortası · kanat · (savunma kaybında) üç ve daha çok orta sahadan biri — her grupta en düşük puanlısı; aralarında
        /// AiSacrificePick ağırlığıyla kura. Hücumcu kaybında diziliş kalır; yalnız forvetsiz kalındıysa %AiRedPushUpPct ile hücum hattından biri (hücum hattı yoksa orta sahadan forvete en yatkını) forvete çıkar.</summary>
        private void AiCoverHole(int ti, string holeCode)
        {
            var t = _t[ti]; var hole = Lineup.Slot(holeCode);
            if (hole == null || hole.IsGk || t.Pitch.Any(p => p.Slot == holeCode)) return;
            var outf = t.Pitch.Where(p => !p.Gk).ToList(); if (outf.Count == 0) return;
            var prof = t.In.AiProfile; double min = MatchMinute, prog = _tm / Math.Max(1.0, _r.TotalSeconds);
            int diff = ScoreMargin(ti);
            bool wide = hole.Col == 0 || hole.Col == 4;
            int line = hole.Row >= 4 || hole.Row == 3 && wide ? 0 : hole.Row >= 2 ? 1 : 2;   // kaybedilen hat: 0 savunma (kanat bek dâhil) · 1 orta saha (ön libero dâhil) · 2 hücum
            string was = ShapeName(t);
            double Rate(PS p) => p.Rec.RatingAt(prog);
            if (line == 2)
            {
                var up = outf.Any(p => p.Row == 0) ? null : outf.Where(p => p.Row == 1).OrderByDescending(p => AiFit(p, "STC")).FirstOrDefault() ?? outf.Where(p => p.Row == 2).OrderByDescending(p => AiFit(p, "STC")).FirstOrDefault();   // hücum hattı yoksa (4-1-4-1) orta sahadan forvete en yatkını
                if (up == null || AiPick(_c.AiRedPushUpPct, 100 - _c.AiRedPushUpPct) != 0) { TacLog(ti, "MAN DOWN", $"{holeCode} lost — shape left as it is ({was})"); return; }
                string from = up.Slot; AiPlace(up, "STC"); AiReshaped(t);
                Emit(MatchEventType.Substitution, ti, player: up.P.Id, text: $"{t.In.Name} reshuffle ({ShapeName(t)}): {Surname(up.P.Name)} moves up front");
                TacLog(ti, "MAN DOWN", $"{holeCode} lost, no striker left — {Surname(up.P.Name)} {from} → STC ({was} → {ShapeName(t)})");
                return;
            }
            var cand = new List<PS>();
            if (outf.Count(p => p.Row == 0) >= 2) cand.Add(outf.Where(p => p.Row == 0).OrderBy(Rate).ThenBy(p => p.Energy).First());
            var am = outf.Where(p => p.Row == 1 && p.Col >= 1 && p.Col <= 3).OrderBy(Rate).ThenBy(p => p.Energy).FirstOrDefault(); if (am != null) cand.Add(am);
            var wg = outf.Where(p => p.Row == 1 && (p.Col == 0 || p.Col == 4)).OrderBy(Rate).ThenBy(p => p.Energy).FirstOrDefault(); if (wg != null) cand.Add(wg);
            if (line == 0) { var mids = outf.Where(p => p.Row == 2 || p.Row == 3 && p.Col >= 1 && p.Col <= 3).OrderBy(Rate).ThenBy(p => p.Energy).ToList(); if (mids.Count >= 3) cand.Add(mids[0]); }
            int si = cand.Count == 0 ? -1 : AiPick(AiW(_c.AiSacrificePick, 0), cand.Count > 1 ? AiW(_c.AiSacrificePick, 1) : 0, cand.Count > 2 ? AiW(_c.AiSacrificePick, 2) : 0);
            var sac = si < 0 ? null : cand[Math.Min(si, cand.Count - 1)];
            var wts = line == 0 ? _c.AiRedDefender : _c.AiRedMidfield;
            var inP = sac != null && CanSub(t) ? ChooseReplacement(t, sac, holeCode, ChangeNeed.Red, b => AiNatural(b.P, holeCode)) : null;
            bool chasing = diff < 0 && min >= _c.AiRedChaseMinute;
            double wSub = inP != null ? AiW(wts, 0) : 0, wMove = sac != null ? AiW(wts, 1) + (inP == null ? 0.6 * AiW(wts, 0) : 0) : 0, wStay = AiW(wts, 2) * AiStayK(prof, true) * (chasing ? _c.AiRedChaseKeep : 1);
            int pick = AiPick(wSub, wMove, wStay);
            if (pick == 0)
            {
                TacLog(ti, "MAN DOWN", $"{holeCode} lost — substitution to restore the line: {Surname(inP.P.Name)} on at {holeCode} for {Surname(sac.P.Name)} ({sac.Slot}); {was} → {ShapeAfter(t, sac.Slot, holeCode)}");
                Substitute(t, sac, inP, holeCode);
            }
            else if (pick == 1)
            {
                // Kaydırma: vazgeçilen oyuncu doğrudan boşluğa, ya da iki adımlı — başka biri boşluğa, vazgeçilen onun yerine (yerdeki OVR toplamı doğrudan geçişten en az 1 puan iyiyse)
                PS mover = null; double best = 0.5;
                foreach (var m in outf) { if (m == sac) continue; double v = AiFit(m, holeCode) + AiFit(sac, m.Slot) - AiFit(m, m.Slot) - AiFit(sac, holeCode); if (v > best) { best = v; mover = m; } }
                string text;
                if (mover != null) { string ms = mover.Slot; AiPlace(mover, holeCode); AiPlace(sac, ms); text = $"{Surname(mover.P.Name)} to {holeCode}, {Surname(sac.P.Name)} to {ms}"; }
                else { AiPlace(sac, holeCode); text = $"{Surname(sac.P.Name)} to {holeCode}"; }
                AiReshaped(t);
                Emit(MatchEventType.Substitution, ti, text: $"{t.In.Name} reshuffle ({ShapeName(t)}): {text}");
                TacLog(ti, "MAN DOWN", $"{holeCode} lost — reshuffle without a substitution: {text}; {was} → {ShapeName(t)}");
            }
            else TacLog(ti, "MAN DOWN", $"{holeCode} lost — shape left as it is ({was})" + (chasing ? "; behind late, no attacker sacrificed" : ""));
        }
        /// <summary>Bir yer boşalıp bir yer dolunca dizilişin adı (kayıt satırı için; değişiklikten önce yazılır).</summary>
        private static string ShapeAfter(TS t, string leave, string fill)
        {
            var byRow = new int[6]; foreach (var p in t.Pitch) if (!p.Gk && p.Slot != leave && p.Row >= 0 && p.Row <= 4) byRow[p.Row]++;
            var f = Lineup.Slot(fill); if (f != null && !f.IsGk) byRow[f.Row]++;
            var parts = new List<string>(); for (int r = 4; r >= 0; r--) if (byRow[r] > 0) parts.Add(byRow[r].ToString());
            return parts.Count == 0 ? "—" : string.Join("-", parts);
        }

        /// <summary>GERİDEYKEN DİZİLİŞ HAMLESİ (maçta bir kez, AiChaseShapeMinute'tan sonra; karakter ve maçın sapmasıyla) — AiChaseShape ağırlıklarıyla kura:
        /// [0] FORVET GİRER: en düşük puanlı merkez orta saha çıkar, yedekteki en iyi hücumcu boş forvet yerine girer (tek forvetli diziliş çift forvete döner);
        /// [1] ÖNE ÇIKAR: değişiklik yok, hücum ortası forvet hattına geçer — hücum ortası yoksa üç ve daha çok merkez orta sahadan hücuma en yatkını hücum ortasına çıkar; [2] ÜÇLÜ SAVUNMA: en düşük puanlı savunmacı çıkar, hücumcu girer (yalnız 2+ farkla geride ya da 82'den sonra; eksik oynarken yok;
        /// temkinli ×0,3, cesur ×2); [3] DOKUNMA (cesur × AiProfileActK, temkinli × AiProfileHoldK). İki forvet zaten varsa ilk iki seçenek ×0,4.</summary>
        private void AiChaseShape(int ti, int diff, double min)
        {
            var t = _t[ti]; var prof = t.In.AiProfile; double prog = _tm / Math.Max(1.0, _r.TotalSeconds);
            var outf = t.Pitch.Where(p => !p.Gk && _tm - p.Rec.OnSecond >= 600).ToList(); double Rate(PS p) => p.Rec.RatingAt(prog);
            string was = ShapeName(t), fs = AiFreeSlot(t, "STL", "STR", "STC");
            bool Attacker(PS b) => b.P.Position.Group() == PositionGroup.Forward || b.P.Position == Position.CAM || b.P.Position == Position.LW || b.P.Position == Position.RW;

            var cms = outf.Where(IsCentralMid).OrderBy(Rate).ThenBy(p => p.Energy).ToList();
            // Bek veya üçüncü stoper çıkabilir. Son iki merkez savunmacıyı koru.
            int backs = outf.Count(p => p.Row == 4 && p.Col >= 1 && p.Col <= 3);
            var defs = outf.Where(p => (p.Row == 4 || p.Row == 3 && (p.Col == 0 || p.Col == 4)) &&
                (p.Col == 0 || p.Col == 4 || backs >= 3)).OrderBy(Rate).ThenBy(p => p.Energy).ToList();
            bool spareBack = defs.Count > 0 && outf.Count(p => p.Row == 4 || p.Row == 3 && (p.Col == 0 || p.Col == 4)) >= 4;
            bool canCommitBack = spareBack && t.Men >= 11 && (diff <= -2 || min >= 82);
            var leaving = cms.Count >= 2 ? cms[0] : canCommitBack ? defs[0] : null;
            var fwdIn = fs != null && leaving != null && CanPlanChange(t) && t.Pitch.Count(p => p.Row == 0) < 2
                ? ChooseReplacement(t, leaving, fs, ChangeNeed.Shape, b => Attacker(b) && AiNatural(b.P, fs)) : null;
            var amc = fs == null || t.Pitch.Count(p => p.Row == 0) >= 2 ? null : outf.Where(p => p.Row == 1 && p.Col >= 1 && p.Col <= 3 && (int)PositionFit.FamiliarityAtSlot(p.P, fs) <= (int)Familiarity.Competent).OrderByDescending(p => AiFit(p, fs)).FirstOrDefault(); string upTo = fs;
            if (amc == null && cms.Count >= 3) { string ams = AiFreeSlot(t, "AMC", "AMCL", "AMCR"); if (ams != null) { amc = cms.Where(p => p.Row == 2).OrderByDescending(p => AiFit(p, ams)).FirstOrDefault(); upTo = ams; } }
            var ws = _c.AiChaseShape; double many = t.Pitch.Count(p => p.Row == 0) >= 2 ? 0.4 : 1.0;
            double w0 = fwdIn != null && cms.Count >= 2 ? AiW(ws, 0) * many : 0;
            double w1 = amc != null ? AiW(ws, 1) * many : 0;
            double w2 = fwdIn != null && canCommitBack ? AiW(ws, 2) * (prof == AiProfile.Cautious ? 0.3 : prof == AiProfile.Bold ? 2.0 : 1.0) : 0;
            double w3 = AiW(ws, 3) * AiStayK(prof, false);
            switch (AiPick(w0, w1, w2, w3))
            {
                case 0:
                    TacLog(ti, "SHAPE", $"behind — extra forward: {Surname(fwdIn.P.Name)} on at {fs} for {Surname(cms[0].P.Name)} ({cms[0].Slot}); {was} → {ShapeAfter(t, cms[0].Slot, fs)}");
                    t.PlanStop = _stop; Substitute(t, cms[0], fwdIn, fs); t.AiAttSubs = Math.Max(t.AiAttSubs, 2); break;
                case 1:
                    { string from = amc.Slot; AiPlace(amc, upTo); AiReshaped(t); RefreshAiRoles(t); t.PlanStop = _stop;
                      Emit(MatchEventType.Substitution, ti, player: amc.P.Id, text: $"{t.In.Name} reshuffle ({ShapeName(t)}): {Surname(amc.P.Name)} pushed {(Lineup.Slot(upTo).Row == 0 ? "up front" : "forward")}");
                      TacLog(ti, "SHAPE", $"behind — pushed up: {Surname(amc.P.Name)} {from} → {upTo}, no substitution; {was} → {ShapeName(t)}"); }
                    break;
                case 2:
                    if (leaving != defs[0])
                        fwdIn = ChooseReplacement(t, defs[0], fs, ChangeNeed.Shape, b => Attacker(b) && AiNatural(b.P, fs));
                    if (fwdIn == null) break;
                    TacLog(ti, "SHAPE", $"behind — defender off for a forward: {Surname(fwdIn.P.Name)} on at {fs} for {Surname(defs[0].P.Name)} ({defs[0].Slot}); {was} → {ShapeAfter(t, defs[0].Slot, fs)}");
                    t.PlanStop = _stop; Substitute(t, defs[0], fwdIn, fs); t.AiAttSubs = Math.Max(t.AiAttSubs, 2); break;
                default: TacLog(ti, "SHAPE", $"behind — shape kept ({was})"); break;
            }
        }

        /// <summary>ÖNDEYKEN DİZİLİŞ HAMLESİ (maçta bir kez, AiProtectShapeMinute'tan sonra) — AiProtectShape ağırlıklarıyla kura: [0] STOPER GİRER: bir hücumcu (iki forvetten biri → hücum ortası → kanat;
        /// en düşük puanlı) çıkar, o yeri iyi oynayan yedek boş stoper yerine girer (dörtlü savunma beşliye döner; zaten üç stoper varsa yok); [1] ÖN LİBERO GİRER: aynı hücumcu çıkar, yedek boş ön libero
        /// yerine girer (ön liberosu olan takımda yok); [2] GERİ ÇEKER: değişiklik yok, hücum ortası ön liberoya iner — hücum ortası yoksa kanatlar orta saha hattına çekilir (WL → ML, WR → MR); [3] DOKUNMA (temkinli × AiProfileActK, cesur × AiProfileHoldK; fark 2+ ise ×2).</summary>
        private void AiProtectShape(int ti, int diff, double min)
        {
            var t = _t[ti]; var prof = t.In.AiProfile; double prog = _tm / Math.Max(1.0, _r.TotalSeconds);
            var outf = t.Pitch.Where(p => !p.Gk && _tm - p.Rec.OnSecond >= 600).ToList(); double Rate(PS p) => p.Rec.RatingAt(prog);
            string was = ShapeName(t);
            PS atk = outf.Count(p => p.Row == 0) >= 2 ? outf.Where(p => p.Row == 0).OrderBy(Rate).ThenBy(p => p.Energy).First() : null;
            atk ??= outf.Where(p => p.Row == 1 && p.Col >= 1 && p.Col <= 3).OrderBy(Rate).ThenBy(p => p.Energy).FirstOrDefault();
            atk ??= outf.Where(p => p.Row == 1).OrderBy(Rate).ThenBy(p => p.Energy).FirstOrDefault();
            int cbs = outf.Count(p => p.Row == 4 && p.Col >= 1 && p.Col <= 3), dms = outf.Count(p => p.Row == 3 && p.Col >= 1 && p.Col <= 3);
            string cs = cbs <= 2 ? AiFreeSlot(t, "DC", "DCL", "DCR") : null, ds = dms == 0 ? AiFreeSlot(t, "DMC", "DML", "DMR") : null;
            bool can = atk != null && CanPlanChange(t);
            var cbIn = can && cs != null ? ChooseReplacement(t, atk, cs, ChangeNeed.Shape, b => AiNatural(b.P, cs)) : null;
            var dmIn = can && ds != null ? ChooseReplacement(t, atk, ds, ChangeNeed.Shape, b => AiNatural(b.P, ds)) : null;
            var amc = ds == null ? null : outf.Where(p => p.Row == 1 && p.Col >= 1 && p.Col <= 3 && (int)PositionFit.FamiliarityAtSlot(p.P, ds) <= (int)Familiarity.Competent).OrderByDescending(p => AiFit(p, ds)).FirstOrDefault();
            var wings = amc != null ? new List<PS>() : outf.Where(p => p.Row == 1 && (p.Col == 0 || p.Col == 4) && AiFreeSlot(t, p.Col == 0 ? "ML" : "MR") != null).ToList();
            var ws = _c.AiProtectShape;
            double w0 = cbIn != null ? AiW(ws, 0) : 0, w1 = dmIn != null ? AiW(ws, 1) : 0, w2 = amc != null || wings.Count > 0 ? AiW(ws, 2) : 0, w3 = AiW(ws, 3) * AiStayK(prof, true) * (diff >= 2 ? 2 : 1);
            switch (AiPick(w0, w1, w2, w3))
            {
                case 0:
                    TacLog(ti, "SHAPE", $"ahead — extra centre-back: {Surname(cbIn.P.Name)} on at {cs} for {Surname(atk.P.Name)} ({atk.Slot}); {was} → {ShapeAfter(t, atk.Slot, cs)}");
                    t.PlanStop = _stop; Substitute(t, atk, cbIn, cs); t.AiAttSubs = Math.Max(t.AiAttSubs, 3); break;
                case 1:
                    TacLog(ti, "SHAPE", $"ahead — holding midfielder: {Surname(dmIn.P.Name)} on at {ds} for {Surname(atk.P.Name)} ({atk.Slot}); {was} → {ShapeAfter(t, atk.Slot, ds)}");
                    t.PlanStop = _stop; Substitute(t, atk, dmIn, ds); t.AiAttSubs = Math.Max(t.AiAttSubs, 3); break;
                case 2:
                    if (amc != null)
                    { string from = amc.Slot; AiPlace(amc, ds); AiReshaped(t); RefreshAiRoles(t); t.PlanStop = _stop;
                      Emit(MatchEventType.Substitution, ti, player: amc.P.Id, text: $"{t.In.Name} reshuffle ({ShapeName(t)}): {Surname(amc.P.Name)} drops back");
                      TacLog(ti, "SHAPE", $"ahead — dropped back: {Surname(amc.P.Name)} {from} → {ds}, no substitution; {was} → {ShapeName(t)}"); }
                    else
                    { foreach (var wgp in wings) AiPlace(wgp, wgp.Col == 0 ? "ML" : "MR"); AiReshaped(t); RefreshAiRoles(t); t.PlanStop = _stop;
                      Emit(MatchEventType.Substitution, ti, text: $"{t.In.Name} reshuffle ({ShapeName(t)}): the wingers drop back");
                      TacLog(ti, "SHAPE", $"ahead — dropped back: wingers into the midfield line ({string.Join(", ", wings.Select(x => Surname(x.P.Name)))}), no substitution; {was} → {ShapeName(t)}"); }
                    break;
                default: TacLog(ti, "SHAPE", $"ahead — shape kept ({was})"); break;
            }
        }

        private enum LeadPlan { Continue, Control, Protect }

        // Rövanşta anlık maç skoru ile turun skoru farklı olabilir.
        private int ScoreMargin(int side)
        {
            int difference = _r.HomeGoals - _r.AwayGoals;
            if (_ko != null && _ko.SecondLeg) difference += _ko.HomeCarry - _ko.AwayCarry;
            return side == 0 ? difference : -difference;
        }

        // Yalnız o pozisyondaki tercihi etkiler. Ne taktik paketine ne de
        // oyuncuların başarı ihtimaline yazılır. Uzatma devrelerinin ayrı saati var.
        // İNSAN MENAJERİN TAKIMINA KARIŞILMAZ (karar; MatchScoreReadHuman): motor insan takımının davranışını skora göre KENDİLİĞİNDEN değiştirmez — geride daha çok öne çıkmak / risk almak, önde çekilmek
        // menajerin kararıdır (mentalite, talimat, bağırış). Bu eğilim yalnız yapay zekânın yönettiği takımda işler ([0] > 0: insan takımında da).
        private double ScoreIntent(TS t)
        {
            if (_period == 0 || _period >= 4) return 0;
            if (t.In.Human && _c.MatchScoreReadHuman[0] <= 0) return 0;
            int margin = ScoreMargin(t.Index);
            if (margin == 0) return 0;
            double minute = MatchMinute;
            double late = _period == 1 ? Clamp((minute - 60) / 30, 0, 1)
                : Clamp((minute - 90) / (2 * Math.Max(1, _c.ExtraTimeHalfMinutes)), 0, 1);
            int level = (int)(t.In.Tactic?.Mentality ?? Mentality.Balanced) - (int)Mentality.Balanced;
            // Maçın gereği ile menajerin tercihi çatışırsa seçilen uç mentaliteyi koru.
            double room = 1 - 0.5 * Math.Max(0, Math.Sign(margin) * level);
            double tilt = Math.Abs(margin) == 1 ? 0.08 : 0.10;
            return -Math.Sign(margin) * late * room * tilt;
        }

        /// <summary>OYUNUN GİDİŞİ (karar; MatchAiFlow): yapay zekâ menajerin sahada gördüğü denge — son [1] dakikada iki takımın şutları (şut başına xG + 0,03) farkı / [2], −1 (eziliyor) … +1 (baskın).
        /// Yalnız atılan şutlara bakar (rakibin taktiğini, mentalitesini, talimatını bilmez); zar çekmez. Hamle dakikalarını kaydırır: geride ama baskın takım acele etmez, geride ve pozisyon bulamayan erken açılır,
        /// önde ama ezilen erken kapanır.</summary>
        private double AiFlow(TS t)
        {
            var fw = _c.MatchAiFlow; double from = _tm - 60 * fw[1];
            double Sum(TS x) { double v = 0; for (int i = x.FlowShots.Count - 1; i >= 0 && x.FlowShots[i].at >= from; i--) v += x.FlowShots[i].xg + 0.03; return v; }
            return Clamp((Sum(t) - Sum(_t[1 - t.Index])) / Math.Max(0.05, fw[2]), -1, 1);
        }

        // Önde olmak tek başına geri çekilme emri değildir. Maçın kendi AI zaman
        // sapmasını kullan. Her duraklamada yeni kura çekip fikrini değiştirme.
        private LeadPlan AiLeadPlan(TS t, int margin, double minute, int early)
        {
            var rival = _t[1 - t.Index];
            bool threatened = t.Men < rival.Men || rival.Stats.BigChances >= t.Stats.BigChances + 2;
            bool tired = t.Pitch.Count(p => !p.Gk && p.Energy < 60) >= 3;
            double clock = minute + early - t.AiJit; // Temkinli daha erken, cesur daha geç önlem alır.
            // OYUNUN GİDİŞİ (karar; MatchAiFlow): önde ama eziliyorsa önlem erken gelir (saat en çok [6] dk ileri sayılır); aynı farkta verilen skoru koruma kararı geri alınmaz.
            var fw = _c.MatchAiFlow;
            if (fw[0] > 0)
            {
                if (t.AiLeadKey != margin) { t.AiLeadKey = margin; t.AiLeadHeld = false; }
                if (t.AiLeadHeld) return LeadPlan.Protect;
                clock += fw[0] * fw[6] * Math.Max(0, -AiFlow(t));
            }

            if (margin == 1 || threatened)
            {
                if (clock >= (threatened ? 70 : 75)) { if (fw[0] > 0) t.AiLeadHeld = true; return LeadPlan.Protect; }
                return tired && clock >= 60 ? LeadPlan.Control : LeadPlan.Continue;
            }

            // Rahat üstünlükte topu tutmak için savunmayı gereksiz yere geriye çekme.
            if (tired && clock >= 60) return LeadPlan.Control;
            if (t.In.AiProfile == AiProfile.Bold || clock < 70) return LeadPlan.Continue;
            return LeadPlan.Control;
        }

        /// <summary>Yapay zekâ menajerin maç içi yönetimi (tasarım §9.3; yalnız insan olmayan takımlar — otomatik oynatmada insan kulübü de): top ölüyken, 45 saniyede bir veya skor değişince. Eşikler karaktere göre
        /// (cesur 5 dk erken, temkinli 5 dk geç) ve maçtan maça ± AiJitterMinutes oynar (maçın yapay zekâ zarından; her maçta aynı dakikada aynı hamle olmaz).
        /// EKSİK KALINCA (kırmızı kart, değişiksiz sakatlık): ilk ölü topta karar — değişiklik / kaydırma / dokunmama (AiCoverHole). RAKİP EKSİK KALINCA: %AiManUpPushPct (cesur +20, temkinli −20) ile
        /// berabere ya da gerideyken mentalite +1 (maç boyu geçerli tek kura).
        /// Mentalite: geride 60'tan sonra +1, 78'den sonra +2, 85'ten sonra (ya da 2+ geride 80'den sonra) Very Attacking + "her şey ileri" paketi (pres +1, hat +1, sabır −1, tempo +1, zaman geçirme kapalı);
        /// öndeyken AiLeadPlan ile devam, tempo kontrolü veya skor koruma. Berabere cesur 80'den sonra +1;
        /// on kişi kalınca −1 ve "eksik adam" paketi (hat −1, pres −1, genişlik −1) — son 15 dakikada geride değilse. Paketler ApplyInstructions ile 3–5 dakikada yerleşir; skor dönünce zaman geçirme paketi geri alınır.
        /// Stil (maçta bir kura): geride AiChaseShapeMinute'tan sonra Park the Bus → Counter Attack, Counter Attack → Wing Play (%AiStyleChasePct); bir farkla önde AiProtectShapeMinute'tan sonra
        /// Gegenpress → Counter Attack (%AiStyleProtectPct; temkinli ×1,6, cesur ×0,4). "Her şey ileri"de otobüs her zaman çekilir. Yeni seçimde diziliş, stil ve mentalite birlikte değerlendirilir.
        /// EKSİK KALINCA STİL (maçta bir kura, on kişi kalındığı ilk kararda; geride 75'ten sonra değil): takım geriye yaslanır — AiManDownStyle ağırlıklarıyla [Gegenpress, Control Possession, Wing Play,
        /// Counter Attack, Park the Bus] kura: büyük olasılıkla Counter Attack ya da Park the Bus, az olasılıkla Control Possession, çok az Gegenpress / Wing Play; gerideyken otobüsün ağırlığı
        /// × AiManDownBehindPtbK, öndeyken × AiManDownAheadPtbK. Kura oynanan stili çekerse stil kalır. Eksikken geride stil açma kurası (yukarıdaki) çekilmez.
        /// Diziliş: geride AiChaseShape, önde AiProtectShape (birer kez; yukarıda).
        /// Değişiklik: geride 65'ten sonra en düşük puanlı hücumcunun (satır 0–1) yerine o yerin en iyi yedeği, 80'den sonra boş bir forvet mevkisine uygun yedek (merkezde koruma kalır ve
        /// diziliş hamlesiyle forvet girmediyse); önde 80'den sonra en yorgun hücumcunun yerine taze yedek. Bağırış (AiShout): insanla aynı hak —
        /// sayı sınırı yok, bekleme süresi bitince skora göre kendi listesinden kurayla seçtiği bağırış (nasıl karşılanacağını bilmez); devre arasında (sayaç sıfırlanmışken, ikinci yarı başlamadan) bir kez
        /// soyunma odası konuşması; maç içinde ilk bağırış 25. dakikadan önce yapılmaz.</summary>
        private void AiManage()
        {
            if (_b.State != BallState.Dead) return;
            for (int ti = 0; ti < 2; ti++)
            {
                var t = _t[ti];
                if (t.In.Human)
                {
                    // BAĞLANTI PERDESİ İNSAN TAKIMINDA DA (karar; MatchScreenHuman): oyuncular rakibin tekrar eden pas bağlantısını duran topta gözden geçirir (en sık 45 sn'de bir) — menajerin kararı değil,
                    // sahadaki oyuncunun okuması; yapay zekâ takımındakiyle aynı kural (eşik nötr). Menajerin taktiğine, değişikliğine, bağırışına dokunulmaz.
                    if (_c.MatchScreenHuman > 0 && _tm >= t.ReviewAfter) { ReviewConnections(t, ScoreMargin(ti)); if (t.ReviewAfter < _tm + 45) t.ReviewAfter = _tm + 45; }
                    continue;
                }
                if (_halfKick && !t.AiHalfTalk) { t.AiHalfTalk = true; AiShout(ti, true); }   // devre arası: ikinci yarı başlamadan (karar aralığını beklemez)
                int diff = ScoreMargin(ti);
                if (t.LoggedCoast != t.CoastOn)
                {
                    t.LoggedCoast = t.CoastOn;
                    TacLog(ti, "GAME PLAN", $"margin {diff}, ease off {t.CoastOn}, tempo {Fd(t.D.Tempo)}");
                }
                if (t.AiHoles.Count > 0 && !EligibleStop) continue;
                if (_tm < t.AiNext && t.AiLastMargin == diff) continue;
                t.AiLastMargin = diff;
                t.AiNext = _tm + 45;
                ReviewConnections(t, diff);
                if (t.AiHoles.Count > 0)
                {
                    var holes = t.AiHoles.Distinct().ToList();
                    t.AiHoles.Clear();
                    t.PlanStop = _stop;
                    foreach (var holeCode in holes) AiCoverHole(ti, holeCode);
                    RefreshAiRoles(t);
                }   // eksik kalındı: ilk ölü topta karar
                var tac = t.In.Tactic; if (tac == null) continue;
                double min = MatchMinute; var prof = t.In.AiProfile;
                int early = prof == AiProfile.Bold ? -5 : prof == AiProfile.Cautious ? 5 : 0; double jit = t.AiJit;
                int baseM = (int)t.AiBaseMent, want = baseM; bool allOut = false;
                var lead = diff > 0 ? AiLeadPlan(t, diff, min, early) : LeadPlan.Continue;
                if (diff >= 0) { t.AiChaseKey = 0; t.AiChaseStep = 0; }
                if (diff <= 0) { t.AiLeadKey = 0; t.AiLeadHeld = false; }
                if (diff < 0)
                {
                    // OYUNUN GİDİŞİ (karar; MatchAiFlow): gerideyken hücuma dönme dakikaları oyunun gidişine göre kayar — baskın oynayan (akış +1) ilk kademeyi [3], ikinciyi [4] dk geç alır; pozisyon bulamayan (akış −1)
                    // o kadar erken, "her şey ileri"yi en çok [5] dk erken (baskın takımda gecikmez). Aynı skorda alınan kademe geri alınmaz (akış dalgalanınca fikir değiştirmez).
                    var fw = _c.MatchAiFlow; double f1 = 0, f2 = 0, f3 = 0;
                    if (fw[0] > 0)
                    {
                        double flow = AiFlow(t);
                        f1 = fw[0] * fw[3] * flow; f2 = fw[0] * fw[4] * flow; f3 = fw[0] * fw[5] * Math.Min(0, flow);
                        if (t.AiChaseKey != diff) { t.AiChaseKey = diff; t.AiChaseStep = 0; }
                    }
                    int step = 0;
                    if (min >= 60 + early + jit + f1) step = 1;
                    if (min >= 78 + early + jit + f2) step = 2;
                    if (min >= 85 + early + jit + f3 || diff <= -2 && min >= 80 + early + jit + f3) step = 3;
                    if (fw[0] > 0) { if (step < t.AiChaseStep) step = t.AiChaseStep; else t.AiChaseStep = step; }
                    if (step == 1) want = baseM + 1;
                    else if (step == 2) want = baseM + 2;
                    else if (step == 3) { want = (int)Mentality.VeryAttacking; allOut = true; }
                }
                else if (diff > 0)
                {
                    if (lead == LeadPlan.Protect)
                        want = baseM - (prof == AiProfile.Cautious && min >= 85 - early + jit ? 2 : 1);
                }
                else if (prof == AiProfile.Bold && min >= 80 + jit && tac.Style != TacticStyle.ParkTheBus) want = baseM + 1;
                // rakip eksik: baskı kararı (maçta bir kura) — berabere ya da gerideyken bir kademe hücum
                bool manUp = _t[1 - ti].Men < t.Men;
                if (manUp && !t.AiManUpAsked)
                {
                    t.AiManUpAsked = true; double pushPct = Clamp(_c.AiManUpPushPct + (prof == AiProfile.Bold ? 20 : prof == AiProfile.Cautious ? -20 : 0), 0, 100);
                    t.AiManUp = AiPick(pushPct, 100 - pushPct) == 0;
                    TacLog(ti, "MAN UP", t.AiManUp ? "opponent a man down — pushes on while level or behind (mentality +1)" : "opponent a man down — no change of approach");
                }
                if (manUp && t.AiManUp && diff <= 0) want = Math.Max(want, baseM + 1);
                bool menDown = t.Men <= 10 && !(diff < 0 && min >= 75);
                if (menDown) want = Math.Min(want, baseM - 1);
                want = Math.Max(0, Math.Min(4, want));
                var wantStyle = allOut && tac.Style == TacticStyle.ParkTheBus ? TacticStyle.CounterAttack : tac.Style;   // her şey ileri: otobüs çekilir (kontra — kulübün o stildeki aşinalığıyla)
                if (t.Men <= 10 && !t.AiDownStyleAsked && wantStyle == tac.Style && !(diff < 0 && min >= 75))
                {   // eksik kalındı: geriye yaslanan stil kurası (maçta bir kez) — çoğunlukla Counter Attack / Park the Bus
                    t.AiDownStyleAsked = true; var ws = _c.AiManDownStyle; var w5 = new double[5];
                    for (int i = 0; i < 5; i++) w5[i] = AiW(ws, i);
                    w5[(int)TacticStyle.ParkTheBus] *= diff < 0 ? _c.AiManDownBehindPtbK : diff > 0 ? _c.AiManDownAheadPtbK : 1.0;
                    int ps = AiPick(w5);
                    if (ps >= 0 && (TacticStyle)ps != tac.Style) { wantStyle = (TacticStyle)ps; TacLog(ti, "MAN DOWN", $"style for ten men: {Tactic.StyleLabel(tac.Style)} → {Tactic.StyleLabel(wantStyle)}"); }
                    else TacLog(ti, "MAN DOWN", $"style for ten men: stays {Tactic.StyleLabel(tac.Style)}");
                }
                if (!t.AiStyleTried && wantStyle == tac.Style && t.Men >= 11)
                {   // stil seçeneği (maçta bir kura): geride kapalı stil açılır, bir farkla önde yüksek pres kontraya çekilir
                    if (diff < 0 && min >= _c.AiChaseShapeMinute + early + jit && (tac.Style == TacticStyle.ParkTheBus || tac.Style == TacticStyle.CounterAttack))
                    {
                        t.AiStyleTried = true;
                        if (AiPick(_c.AiStyleChasePct, 100 - _c.AiStyleChasePct) == 0) wantStyle = tac.Style == TacticStyle.ParkTheBus ? TacticStyle.CounterAttack : TacticStyle.WingPlay;
                    }
                    else if (diff == 1 && min >= _c.AiProtectShapeMinute - early + jit && tac.Style == TacticStyle.Gegenpress)
                    {
                        t.AiStyleTried = true; double stylePct = Clamp(_c.AiStyleProtectPct * (prof == AiProfile.Cautious ? 1.6 : prof == AiProfile.Bold ? 0.4 : 1.0), 0, 100);
                        if (AiPick(stylePct, 100 - stylePct) == 0) wantStyle = TacticStyle.CounterAttack;
                    }
                }
                bool restyled = false;
                if ((Mentality)want != tac.Mentality || wantStyle != tac.Style)
                {
                    restyled = wantStyle != tac.Style;
                    ApplyTactic(ti, wantStyle, (Mentality)want);
                    if (restyled)
                    {
                        var all = t.In.StyleInstr;
                        int si = (int)wantStyle;
                        // Stil değişimi, menajerin maç başındaki süre tercihini silmez.
                        int clock = t.AiBaseInstr[(int)Instruction.TimeWasting];
                        t.AiBaseInstr = all != null && si < all.Length && all[si] != null
                            ? (int[])all[si].Clone() : new int[Tactic.InstructionCount];
                        t.AiBaseInstr[(int)Instruction.TimeWasting] = clock;
                        t.AiAllOut = t.AiMenDown = false;
                    }
                }
                // talimat paketleri (stilin talimatlarının üstüne)
                int[] Pack() => (int[])t.AiBaseInstr.Clone();
                void Set(int[] a, Instruction i, int d) { int r = Tactic.Range(i); a[(int)i] = Math.Max(-r, Math.Min(r, a[(int)i] + d)); }
                long Packed(int[] a) { long v = 0; for (int i = Tactic.InstructionCount - 1; i >= 0; i--) v = v * 5 + (a[i] + 2); return v; }
                // eksik adam paketi: hat, pres ve genişlik EN ÇOK −1 (kısık değilse bir kademe kısılır; stilin paketi zaten kısıksa — Counter Attack, Park the Bus — üstüne binmez: aşırı edilgen blok daha çok gol yer)
                void Down(int[] a) { foreach (var ins in new[] { Instruction.DefensiveLine, Instruction.Pressing, Instruction.Width }) a[(int)ins] = Math.Min(a[(int)ins], -1); }
                // Kararı son skordan kur. Bekleyen eski emir eşitlikte yürürlüğe girmesin.
                if (restyled || allOut != t.AiAllOut || lead != t.AiLead || menDown != t.AiMenDown)
                {
                    t.AiAllOut = allOut;
                    if (lead != t.AiLead)
                        TacLog(ti, "GAME PLAN", $"{prof}, margin {diff:+0;-0;0} — " +
                            (lead == LeadPlan.Protect ? "protect the lead" :
                             lead == LeadPlan.Control ? "control the tempo, keep the line" : "release the lead instructions"));
                    t.AiLead = lead;
                    t.AiMenDown = menDown;
                    var a = Pack();
                    if (allOut)
                    {
                        Set(a, Instruction.Pressing, 1);
                        Set(a, Instruction.DefensiveLine, 1);
                        Set(a, Instruction.Patience, -1);
                        Set(a, Instruction.Tempo, 1);
                        a[(int)Instruction.TimeWasting] = -1;
                        if (t.Men <= 10) Set(a, Instruction.DefensiveLine, -1);
                    }
                    else if (lead == LeadPlan.Control)
                    {
                        // Zaten düşük tempolu bir takıma ikinci kez yavaşlama yükleme.
                        if (a[(int)Instruction.Tempo] >= 0) Set(a, Instruction.Tempo, -1);
                    }
                    else if (lead == LeadPlan.Protect)
                    {
                        // Skoru korumaya karar veren YZ için bu doğrudan bir tercih.
                        // Başlangıç "Never" ise tek kademe artış yalnız "Standard" olur.
                        a[(int)Instruction.TimeWasting] = 1;
                        Set(a, Instruction.DefensiveLine, -1);
                        Set(a, Instruction.Tempo, -1);
                    }
                    if (menDown) Down(a);
                    long next = Packed(a);
                    if (next != t.In.Tactic.PackInstructions()) ApplyInstructions(ti, next);
                    else CancelInstructions(t);
                }
                // diziliş hamlesi (maçta birer kura; son 5 dakikada yok): geride forvet / öne çıkarma / üçlü savunma, önde stoper / ön libero / geri çekme — ya da dokunmama
                if (EligibleStop && MinutesLeft > 2 && t.PlanStop != _stop)
                {
                    if (diff < 0 && (t.AiShape & 1) == 0 && min >= _c.AiChaseShapeMinute + early + jit) { t.AiShape |= 1; AiChaseShape(ti, diff, min); }
                    else if (lead == LeadPlan.Protect && (t.AiShape & 2) == 0 && min >= _c.AiProtectShapeMinute - early + jit) { t.AiShape |= 2; AiProtectShape(ti, diff, min); }
                }
                // değişiklikler (son 6 dakikada yok; AutoSubs yorgunluğu ayrıca yapar)
                if (CanPlanChange(t) && MinutesLeft >= 1 && _tm >= t.NextPlanReview)
                {
                    double prog = _tm / Math.Max(1.0, _r.TotalSeconds);
                    if (diff < 0 && t.AiAttSubs == 0 && min >= 65 + early + jit)
                    {
                        var outP = t.Pitch.Where(p => !p.Gk && p.Row <= 1 && _tm - p.Rec.OnSecond >= 600).OrderBy(p => p.Rec.RatingAt(prog)).ThenBy(p => p.Energy).FirstOrDefault();
                        t.NextPlanReview = _tm + 150;
                        var inP = outP == null ? null : ChooseReplacement(t, outP, outP.Slot, diff < 0 ? ChangeNeed.Chase : ChangeNeed.Protect);
                        if (outP != null && inP != null) { t.AiAttSubs = 1; TacLog(ti, "SUB", $"attacking change — {Surname(inP.P.Name)} for {Surname(outP.P.Name)} ({outP.Slot}; rating {outP.Rec.RatingAt(prog):0.0}, energy {outP.Energy:0} → {inP.Energy:0})"); t.PlanStop = _stop; Substitute(t, outP, inP, outP.Slot); }
                    }
                    else if (diff < 0 && t.AiAttSubs == 1 && min >= 80 + early + jit)
                    {
                        t.NextPlanReview = _tm + 150;
                        ChaseWithForward(t);
                    }
                    else if (diff > 0 && min >= 80 - early + jit && t.AiAttSubs < 3)
                    {
                        var outP = t.Pitch.Where(p => !p.Gk && p.Row <= 1 && p.Energy < 70 && _tm - p.Rec.OnSecond >= 600).OrderBy(p => p.Energy).FirstOrDefault();
                        t.NextPlanReview = _tm + 150;
                        var inP = outP == null ? null : ChooseReplacement(t, outP, outP.Slot, diff < 0 ? ChangeNeed.Chase : ChangeNeed.Protect);
                        if (outP != null && inP != null) { t.AiAttSubs = 3; TacLog(ti, "SUB", $"fresh legs while ahead — {Surname(inP.P.Name)} for {Surname(outP.P.Name)} ({outP.Slot}; energy {outP.Energy:0} → {inP.Energy:0})"); t.PlanStop = _stop; Substitute(t, outP, inP, outP.Slot); }   // taze bacak: öndeyken yorgun hücumcu çıkar
                    }
                }
                // bağırış: insanla aynı hak — bekleme süresi bitince skora göre listesinden kurayla (ilki 25. dakikadan sonra)
                if (min >= 25 && !_halfKick) AiShout(ti, false);
            }
        }

        /// <summary>Yapay zekânın bağırışı: bekleme süresi bitmişse her zaman bağırır. Menajer yalnız skora bakar (geride / berabere / önde) ve o durumun listesinden sıraya göre ağırlıklı kurayla seçer
        /// (GameConfig.AiShoutPick); bağırışın nasıl karşılanacağını bilmez — motorun bağlam değerlendirmesine (ShoutFit) bakmaz, seçtiği bağırış yerinde de çıkabilir, nötr de, ters de.
        /// Maç içi liste: geride Encourage · Demand More · Berate (yalnız cesur); önde Concentrate · Praise · Calm Down; berabere Encourage · Demand More · Calm Down · Concentrate.
        /// Devre arası (soyunma odası) listesi: geride cesur Berate · Encourage, öteki Encourage; berabere Encourage; önde Praise · Calm Down · Concentrate.</summary>
        private void AiShout(int ti, bool halfTime)
        {
            var t = _t[ti];
            if (t.ShoutAt > -1e8 && _tm < t.ShoutAt + t.ShoutCd) return;
            int diff = ScoreMargin(ti); var prof = t.In.AiProfile;
            Shout[] order = halfTime
                ? (diff < 0 ? (prof == AiProfile.Bold ? new[] { Shout.Berate, Shout.Encourage } : new[] { Shout.Encourage })
                   : diff > 0 ? new[] { Shout.Praise, Shout.CalmDown, Shout.Concentrate }
                   : new[] { Shout.Encourage })
                : (diff < 0 ? (prof == AiProfile.Bold ? new[] { Shout.Encourage, Shout.DemandMore, Shout.Berate } : new[] { Shout.Encourage, Shout.DemandMore })
                   : diff > 0 ? new[] { Shout.Concentrate, Shout.Praise, Shout.CalmDown }
                   : new[] { Shout.Encourage, Shout.DemandMore, Shout.CalmDown, Shout.Concentrate });
            // menajer yalnız skora bakar: listesinden sıraya göre ağırlıklı kura (GameConfig.AiShoutPick) — bağırışın nasıl karşılanacağını bilmez (ShoutFit'e bakmaz); yerinde de olabilir, nötr de, ters de
            var w = new double[order.Length]; for (int i = 0; i < order.Length; i++) w[i] = i < _c.AiShoutPick.Length ? _c.AiShoutPick[i] : 0;
            int k = AiPick(w); if (k < 0) k = 0;
            if (ApplyShout(ti, order[k])) t.AiShouts++;
        }
    }
}
