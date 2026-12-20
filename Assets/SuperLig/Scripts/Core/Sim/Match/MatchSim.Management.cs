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

        /// <summary>Yapay zekâ kulübünün yorgunluk değişiklikleri (58. dakikadan sonra, top ölüyken, 5 dakikada bir). İnsan takımına dokunulmaz: değişiklik yalnız menajerin komutuyla (sakatlık hariç, InjuryCheck).</summary>
        private static double RotationEnergy(PS p) => p.Energy - 6 * p.Load.Fatigue - 9 * p.ReturnLoad;

        // Tek sarı kart tek başına değişiklik nedeni değil. Tekrarlanan fauller
        // ve öfke riski yükseltir. Son hakkı erken veya gol ararken harcama.
        private (PS leaving, PS entering) CardRiskSub(TS t)
        {
            if ((t.SubsLeft <= 1 || (!InWindow(t) && t.WindowsLeft <= 1)) &&
                (MatchMinute < 75 || ScoreMargin(t.Index) < 0)) return (null, null);
            foreach (var p in t.Pitch.Where(q => !q.Gk && q.Row >= 2 && q.Rec.Yellow == 1 &&
                q.Rec.Fouls >= 2 && (q.Rec.Fouls >= 3 || q.Anger >= 0.5) && _tm - q.Rec.OnSecond >= 600)
                .OrderByDescending(q => q.Rec.Fouls + q.Anger).ThenBy(RotationEnergy))
            {
                var sub = AiBench(t, p.Slot, b => AiNatural(b.P, p.Slot) &&
                    RotationEnergy(b) >= Math.Max(70, RotationEnergy(p) - 5));
                if (sub != null && AiFit(sub, p.Slot) >= 0.90 * AiFit(p, p.Slot)) return (p, sub);
            }
            return (null, null);
        }

        private void AutoSubs()
        {
            if (!EligibleStop || MatchMinute < 58) return;
            foreach (var t in _t)
            {
                if (t.In.Human) continue;
                if (!CanSub(t) || _tm - t.LastSubCheck < 300) continue;
                if (!InWindow(t) && t.WindowAt > -1e8 && _tm - t.WindowAt < _c.MatchSubAiGap) continue;   // yeni duraklama son duraklamadan en az MatchSubAiGap (10 dk) sonra: 3 duraklama 58'–85' arasına yayılır
                t.LastSubCheck = _tm;
                if (_tm > _r.TotalSeconds - 6 * 60) continue;
                double thr = 62 - 0.1 * (MatchMinute - 60);
                var tired = t.Pitch.Where(p => !p.Gk && RotationEnergy(p) < thr).OrderBy(RotationEnergy).FirstOrDefault();
                // Çok yorgun oyuncuyu önce koru. Diğer durumlarda kart ve
                // yedek kalitesini aynı değişiklik penceresinde değerlendir.
                bool lastWindow = !InWindow(t) && t.WindowsLeft <= 1;
                (PS leaving, PS entering) risk = tired == null || RotationEnergy(tired) >= thr - 8
                    ? CardRiskSub(t) : (null, null);
                var outgoing = risk.leaving ?? tired;
                if (outgoing == null) continue;
                var sub = risk.entering ?? BestSub(t, outgoing);
                if (sub == null) continue;
                if (risk.leaving != null)
                    TacLog(t.Index, "SUB", $"second yellow risk — {Surname(sub.P.Name)} for {Surname(outgoing.P.Name)} ({outgoing.Slot}; fouls {outgoing.Rec.Fouls})");
                else
                {
                    double outV = Eff(tired, tired.Comp[(int)Comp.BuildUp] + tired.Comp[(int)Comp.Defend]), inV = Eff(sub, sub.Comp[(int)Comp.BuildUp] + sub.Comp[(int)Comp.Defend]);
                    if (inV < outV * 0.85 || RotationEnergy(sub) <= RotationEnergy(tired)) continue;
                    TacLog(t.Index, "SUB", $"fatigue — {Surname(sub.P.Name)} for {Surname(tired.P.Name)} ({tired.Slot}; energy {tired.Energy:0} → {sub.Energy:0}, threshold {62 - 0.1 * (_tm / 60 - 60):0}; quality {inV / Math.Max(1e-9, outV) * 100:0}% of the player leaving)");
                }
                Substitute(t, outgoing, sub, outgoing.Slot);
                // aynı duraklamada ikinci / üçüncü değişiklik: eşiğin altındaki öbür yorgunlar (son duraklamada eşik + 10) — 5 değişiklik 3 duraklamaya sığar
                foreach (var more in t.Pitch.Where(p => !p.Gk && p != sub && RotationEnergy(p) < thr + (lastWindow ? 10 : 0)).OrderBy(RotationEnergy).ToList())
                {
                    int usedW = _c.MatchSubWindows - t.WindowsLeft, usedS = _c.MatchSubs - t.SubsLeft;
                    if (t.SubsLeft <= 0 || (!lastWindow && (t.SubsLeft <= t.WindowsLeft || usedS >= 2 * usedW - 1))) break;   // son duraklama değilse: sonraki duraklamalar için birer hak bırakılır; birinci duraklamada 1, ikincide toplam 3 değişikliğe kadar (gerçek dağılım: ilk değişiklik ~60', yoğunluk 65–80')
                    var s2 = BestSub(t, more); if (s2 == null) break;
                    double ov = Eff(more, more.Comp[(int)Comp.BuildUp] + more.Comp[(int)Comp.Defend]), iv = Eff(s2, s2.Comp[(int)Comp.BuildUp] + s2.Comp[(int)Comp.Defend]);
                    if (iv < ov * 0.85 || RotationEnergy(s2) <= RotationEnergy(more)) continue;
                    TacLog(t.Index, "SUB", $"fatigue (same stoppage) — {Surname(s2.P.Name)} for {Surname(more.P.Name)} ({more.Slot}; energy {more.Energy:0})");
                    Substitute(t, more, s2, more.Slot);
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
        /// <summary>Yedekten, verilen yere en iyi oturan saha oyuncusu (koşulu sağlayanlardan; oyuna girmiş / çıkmış olan sayılmaz).</summary>
        private static PS AiBench(TS t, string slotCode, Func<PS, bool> ok) => t.Bench.Where(b => !b.OnPitch && b.Rec.OnSecond < 0 && !b.P.IsGoalkeeper && ok(b)).OrderByDescending(b => AiFit(b, slotCode)).FirstOrDefault();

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
            int diff = ti == 0 ? _r.HomeGoals - _r.AwayGoals : _r.AwayGoals - _r.HomeGoals;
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
            var inP = sac != null && CanSub(t) ? AiBench(t, holeCode, b => AiNatural(b.P, holeCode)) : null;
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
            var outf = t.Pitch.Where(p => !p.Gk).ToList(); double Rate(PS p) => p.Rec.RatingAt(prog);
            string was = ShapeName(t), fs = AiFreeSlot(t, "STL", "STR", "STC");
            bool Attacker(PS b) => b.P.Position.Group() == PositionGroup.Forward || b.P.Position == Position.CAM || b.P.Position == Position.LW || b.P.Position == Position.RW;
            var fwdIn = fs != null && CanSub(t) ? AiBench(t, fs, Attacker) : null;
            var cms = outf.Where(p => (p.Row == 2 || p.Row == 3) && p.Col >= 1 && p.Col <= 3).OrderBy(Rate).ThenBy(p => p.Energy).ToList();
            var defs = outf.Where(p => p.Row == 4 || p.Row == 3 && (p.Col == 0 || p.Col == 4)).OrderBy(Rate).ThenBy(p => p.Energy).ToList();
            var amc = fs == null ? null : outf.Where(p => p.Row == 1 && p.Col >= 1 && p.Col <= 3).OrderByDescending(p => AiFit(p, fs)).FirstOrDefault(); string upTo = fs;
            if (amc == null && cms.Count >= 3) { string ams = AiFreeSlot(t, "AMC", "AMCL", "AMCR"); if (ams != null) { amc = cms.Where(p => p.Row == 2).OrderByDescending(p => AiFit(p, ams)).FirstOrDefault(); upTo = ams; } }
            var ws = _c.AiChaseShape; double many = outf.Count(p => p.Row == 0) >= 2 ? 0.4 : 1.0;
            double w0 = fwdIn != null && cms.Count >= 2 ? AiW(ws, 0) * many : 0;
            double w1 = amc != null ? AiW(ws, 1) * many : 0;
            double w2 = fwdIn != null && defs.Count >= 4 && t.Men >= 11 && (diff <= -2 || min >= 82) ? AiW(ws, 2) * (prof == AiProfile.Cautious ? 0.3 : prof == AiProfile.Bold ? 2.0 : 1.0) : 0;
            double w3 = AiW(ws, 3) * AiStayK(prof, false);
            switch (AiPick(w0, w1, w2, w3))
            {
                case 0:
                    TacLog(ti, "SHAPE", $"behind — extra forward: {Surname(fwdIn.P.Name)} on at {fs} for {Surname(cms[0].P.Name)} ({cms[0].Slot}); {was} → {ShapeAfter(t, cms[0].Slot, fs)}");
                    Substitute(t, cms[0], fwdIn, fs); t.AiAttSubs = Math.Max(t.AiAttSubs, 2); break;
                case 1:
                    { string from = amc.Slot; AiPlace(amc, upTo); AiReshaped(t);
                      Emit(MatchEventType.Substitution, ti, player: amc.P.Id, text: $"{t.In.Name} reshuffle ({ShapeName(t)}): {Surname(amc.P.Name)} pushed {(Lineup.Slot(upTo).Row == 0 ? "up front" : "forward")}");
                      TacLog(ti, "SHAPE", $"behind — pushed up: {Surname(amc.P.Name)} {from} → {upTo}, no substitution; {was} → {ShapeName(t)}"); }
                    break;
                case 2:
                    TacLog(ti, "SHAPE", $"behind — defender off for a forward: {Surname(fwdIn.P.Name)} on at {fs} for {Surname(defs[0].P.Name)} ({defs[0].Slot}); {was} → {ShapeAfter(t, defs[0].Slot, fs)}");
                    Substitute(t, defs[0], fwdIn, fs); t.AiAttSubs = Math.Max(t.AiAttSubs, 2); break;
                default: TacLog(ti, "SHAPE", $"behind — shape kept ({was})"); break;
            }
        }

        /// <summary>ÖNDEYKEN DİZİLİŞ HAMLESİ (maçta bir kez, AiProtectShapeMinute'tan sonra) — AiProtectShape ağırlıklarıyla kura: [0] STOPER GİRER: bir hücumcu (iki forvetten biri → hücum ortası → kanat;
        /// en düşük puanlı) çıkar, o yeri iyi oynayan yedek boş stoper yerine girer (dörtlü savunma beşliye döner; zaten üç stoper varsa yok); [1] ÖN LİBERO GİRER: aynı hücumcu çıkar, yedek boş ön libero
        /// yerine girer (ön liberosu olan takımda yok); [2] GERİ ÇEKER: değişiklik yok, hücum ortası ön liberoya iner — hücum ortası yoksa kanatlar orta saha hattına çekilir (WL → ML, WR → MR); [3] DOKUNMA (temkinli × AiProfileActK, cesur × AiProfileHoldK; fark 2+ ise ×2).</summary>
        private void AiProtectShape(int ti, int diff, double min)
        {
            var t = _t[ti]; var prof = t.In.AiProfile; double prog = _tm / Math.Max(1.0, _r.TotalSeconds);
            var outf = t.Pitch.Where(p => !p.Gk).ToList(); double Rate(PS p) => p.Rec.RatingAt(prog);
            string was = ShapeName(t);
            PS atk = outf.Count(p => p.Row == 0) >= 2 ? outf.Where(p => p.Row == 0).OrderBy(Rate).ThenBy(p => p.Energy).First() : null;
            atk ??= outf.Where(p => p.Row == 1 && p.Col >= 1 && p.Col <= 3).OrderBy(Rate).ThenBy(p => p.Energy).FirstOrDefault();
            atk ??= outf.Where(p => p.Row == 1).OrderBy(Rate).ThenBy(p => p.Energy).FirstOrDefault();
            int cbs = outf.Count(p => p.Row == 4 && p.Col >= 1 && p.Col <= 3), dms = outf.Count(p => p.Row == 3 && p.Col >= 1 && p.Col <= 3);
            string cs = cbs <= 2 ? AiFreeSlot(t, "DC", "DCL", "DCR") : null, ds = dms == 0 ? AiFreeSlot(t, "DMC", "DML", "DMR") : null;
            bool can = atk != null && CanSub(t);
            var cbIn = can && cs != null ? AiBench(t, cs, b => AiNatural(b.P, cs)) : null;
            var dmIn = can && ds != null ? AiBench(t, ds, b => AiNatural(b.P, ds)) : null;
            var amc = ds == null ? null : outf.Where(p => p.Row == 1 && p.Col >= 1 && p.Col <= 3).OrderByDescending(p => AiFit(p, ds)).FirstOrDefault();
            var wings = amc != null ? new List<PS>() : outf.Where(p => p.Row == 1 && (p.Col == 0 || p.Col == 4) && AiFreeSlot(t, p.Col == 0 ? "ML" : "MR") != null).ToList();
            var ws = _c.AiProtectShape;
            double w0 = cbIn != null ? AiW(ws, 0) : 0, w1 = dmIn != null ? AiW(ws, 1) : 0, w2 = amc != null || wings.Count > 0 ? AiW(ws, 2) : 0, w3 = AiW(ws, 3) * AiStayK(prof, true) * (diff >= 2 ? 2 : 1);
            switch (AiPick(w0, w1, w2, w3))
            {
                case 0:
                    TacLog(ti, "SHAPE", $"ahead — extra centre-back: {Surname(cbIn.P.Name)} on at {cs} for {Surname(atk.P.Name)} ({atk.Slot}); {was} → {ShapeAfter(t, atk.Slot, cs)}");
                    Substitute(t, atk, cbIn, cs); t.AiAttSubs = Math.Max(t.AiAttSubs, 3); break;
                case 1:
                    TacLog(ti, "SHAPE", $"ahead — holding midfielder: {Surname(dmIn.P.Name)} on at {ds} for {Surname(atk.P.Name)} ({atk.Slot}); {was} → {ShapeAfter(t, atk.Slot, ds)}");
                    Substitute(t, atk, dmIn, ds); t.AiAttSubs = Math.Max(t.AiAttSubs, 3); break;
                case 2:
                    if (amc != null)
                    { string from = amc.Slot; AiPlace(amc, ds); AiReshaped(t);
                      Emit(MatchEventType.Substitution, ti, player: amc.P.Id, text: $"{t.In.Name} reshuffle ({ShapeName(t)}): {Surname(amc.P.Name)} drops back");
                      TacLog(ti, "SHAPE", $"ahead — dropped back: {Surname(amc.P.Name)} {from} → {ds}, no substitution; {was} → {ShapeName(t)}"); }
                    else
                    { foreach (var wgp in wings) AiPlace(wgp, wgp.Col == 0 ? "ML" : "MR"); AiReshaped(t);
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
        private double ScoreIntent(TS t)
        {
            if (_period == 0 || _period >= 4) return 0;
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

        // Önde olmak tek başına geri çekilme emri değildir. Maçın kendi AI zaman
        // sapmasını kullan. Her duraklamada yeni kura çekip fikrini değiştirme.
        private LeadPlan AiLeadPlan(TS t, int margin, double minute, int early)
        {
            var rival = _t[1 - t.Index];
            bool threatened = t.Men < rival.Men || rival.Stats.BigChances >= t.Stats.BigChances + 2;
            bool tired = t.Pitch.Count(p => !p.Gk && p.Energy < 60) >= 3;
            double clock = minute + early - t.AiJit; // Temkinli daha erken, cesur daha geç önlem alır.

            if (margin == 1 || threatened)
            {
                if (clock >= (threatened ? 70 : 75)) return LeadPlan.Protect;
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
        /// Değişiklik: geride 65'ten sonra en düşük puanlı hücumcunun (satır 0–1) yerine o yerin en iyi yedeği, 80'den sonra en düşük puanlı orta sahanın yerine yedekteki en iyi forvet / hücum ortası (yerinde oynar —
        /// diziliş hamlesiyle forvet girmediyse); önde 80'den sonra en yorgun hücumcunun yerine taze yedek. Bağırış (AiShout): insanla aynı hak —
        /// sayı sınırı yok, bekleme süresi bitince skora göre kendi listesinden kurayla seçtiği bağırış (nasıl karşılanacağını bilmez); devre arasında (sayaç sıfırlanmışken, ikinci yarı başlamadan) bir kez
        /// soyunma odası konuşması; maç içinde ilk bağırış 25. dakikadan önce yapılmaz.</summary>
        private void AiManage()
        {
            if (_b.State != BallState.Dead) return;
            for (int ti = 0; ti < 2; ti++)
            {
                var t = _t[ti]; if (t.In.Human) continue;
                if (_halfKick && !t.AiHalfTalk) { t.AiHalfTalk = true; AiShout(ti, true); }   // devre arası: ikinci yarı başlamadan (karar aralığını beklemez)
                int diff = ScoreMargin(ti);
                if (_tm < t.AiNext && t.AiLastMargin == diff) continue;
                t.AiLastMargin = diff;
                t.AiNext = _tm + 45;
                ReviewConnections(t, diff);
                if (t.AiHoles.Count > 0) { var holes = t.AiHoles.ToList(); t.AiHoles.Clear(); foreach (var holeCode in holes) AiCoverHole(ti, holeCode); }   // eksik kalındı: ilk ölü topta karar
                var tac = t.In.Tactic; if (tac == null) continue;
                double min = MatchMinute; var prof = t.In.AiProfile;
                int early = prof == AiProfile.Bold ? -5 : prof == AiProfile.Cautious ? 5 : 0; double jit = t.AiJit;
                int baseM = (int)t.AiBaseMent, want = baseM; bool allOut = false;
                var lead = diff > 0 ? AiLeadPlan(t, diff, min, early) : LeadPlan.Continue;
                if (diff < 0)
                {
                    if (min >= 60 + early + jit) want = baseM + 1;
                    if (min >= 78 + early + jit) want = baseM + 2;
                    if (min >= 85 + early + jit || diff <= -2 && min >= 80 + early + jit) { want = (int)Mentality.VeryAttacking; allOut = true; }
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
                if (_tm < _r.TotalSeconds - 5 * 60)
                {
                    if (diff < 0 && (t.AiShape & 1) == 0 && min >= _c.AiChaseShapeMinute + early + jit) { t.AiShape |= 1; AiChaseShape(ti, diff, min); }
                    else if (lead == LeadPlan.Protect && (t.AiShape & 2) == 0 && min >= _c.AiProtectShapeMinute - early + jit) { t.AiShape |= 2; AiProtectShape(ti, diff, min); }
                }
                // değişiklikler (son 6 dakikada yok; AutoSubs yorgunluğu ayrıca yapar)
                if (CanSub(t) && _tm < _r.TotalSeconds - 6 * 60)
                {
                    double prog = _tm / Math.Max(1.0, _r.TotalSeconds);
                    if (diff < 0 && t.AiAttSubs == 0 && min >= 65 + early + jit)
                    {
                        var outP = t.Pitch.Where(p => !p.Gk && p.Row <= 1).OrderBy(p => p.Rec.RatingAt(prog)).ThenBy(p => p.Energy).FirstOrDefault();
                        var inP = outP == null ? null : BestSub(t, outP);
                        if (outP != null && inP != null) { t.AiAttSubs = 1; TacLog(ti, "SUB", $"attacking change — {Surname(inP.P.Name)} for {Surname(outP.P.Name)} ({outP.Slot}; rating {outP.Rec.RatingAt(prog):0.0}, energy {outP.Energy:0} → {inP.Energy:0})"); Substitute(t, outP, inP, outP.Slot); }
                    }
                    else if (diff < 0 && t.AiAttSubs == 1 && min >= 80 + early + jit)
                    {
                        var outP = t.Pitch.Where(p => !p.Gk && p.Row == 2).OrderBy(p => p.Rec.RatingAt(prog)).FirstOrDefault();
                        var inP = t.Bench.Where(b => !b.OnPitch && b.Rec.OnSecond < 0 && !b.P.IsGoalkeeper && (b.P.Position.Group() == PositionGroup.Forward || b.P.Position == Position.CAM || b.P.Position == Position.LW || b.P.Position == Position.RW)).OrderByDescending(b => b.P.Ovr).FirstOrDefault();
                        if (outP != null && inP != null) { t.AiAttSubs = 2; TacLog(ti, "SUB", $"forward on — {Surname(inP.P.Name)} ({PositionFormat.Fm(inP.P.Position, inP.P.AltPositions)}) for {Surname(outP.P.Name)} at {outP.Slot} (rating {outP.Rec.RatingAt(prog):0.0}); plays out of position, familiarity ×{MatchRatings.FamiliarityFactor(PositionFit.FamiliarityAtSlot(inP.P, Lineup.Slot(outP.Slot))):0.00}"); Substitute(t, outP, inP, outP.Slot); }   // forvet sok: orta sahanın yerine (yerinde oynar)
                    }
                    else if (diff > 0 && min >= 80 - early + jit && t.AiAttSubs < 3)
                    {
                        var outP = t.Pitch.Where(p => !p.Gk && p.Row <= 1 && p.Energy < 70).OrderBy(p => p.Energy).FirstOrDefault();
                        var inP = outP == null ? null : BestSub(t, outP);
                        if (outP != null && inP != null && inP.Energy > outP.Energy + 15) { t.AiAttSubs = 3; TacLog(ti, "SUB", $"fresh legs while ahead — {Surname(inP.P.Name)} for {Surname(outP.P.Name)} ({outP.Slot}; energy {outP.Energy:0} → {inP.Energy:0})"); Substitute(t, outP, inP, outP.Slot); }   // taze bacak: öndeyken yorgun hücumcu çıkar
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
            int diff = ti == 0 ? _r.HomeGoals - _r.AwayGoals : _r.AwayGoals - _r.HomeGoals; var prof = t.In.AiProfile;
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
