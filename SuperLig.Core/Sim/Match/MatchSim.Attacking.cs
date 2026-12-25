using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        // Hücum odağı, savunma görevini veya eksik kademeyi geçersiz kılmasın.
        private static double FocusAdvance(PS p, double forward)
        {
            if (p.Intent < 0 || !InFocus(p.Own, p)) return 0;
            return p.Intent > 0 ? 1 : Clamp(forward / 0.5, 0, 1);
        }

        // Aynı karede takımdaki tüm oyuncular aynı koşu görevlerini görür.
        // Hedef listesi ise sırayla dolar, sonraki oyuncu önceki hedefleri hesaba katar.
        private struct AttackShape
        {
            public double BallX, BallY, OffsideLine, Shift, Forward;
            public bool Wide, Counter, Settled;
            public Dictionary<PS, int> Support;
            public PS Arriving, CrossMate;
            public (PS pull, PS arrive) Rotation;
            public (PS player, double x, double y) Edge, Late, Far;
        }

        /// <summary>CEZA SAHASI YERİ (mevkiye göre): forvet kale önü / yakın direk, hücum ortası topun uzak tarafında penaltı noktası hizası, uzak kanat uzak direk (top ortadayken iki kanat da direk hizası).
        /// Yeri olmayan oyuncuda (orta saha, top kendi kanadındayken yakın kanat) false. Top kanatta mı kararı histerezisli (t.BoxWideH: 15 m'de açılır, 13 m'de kapanır — yer her adımda değişmez).</summary>
        private bool BoxSlotSpot(PS p, TS t, double by, bool shapeWide, out double x, out double y)
        {
            bool wing = p.Col == 0 || p.Col == 4, left = p.HY < 34, wideBall = t.BoxWideH, nearSide = (by > 34) == (p.HY > 34); double side = by > 34 ? 1 : -1;
            x = 0; y = 0;
            if (p.Row == 0 && !wing) { x = (shapeWide ? 94 : 92) - 3 * Math.Abs(p.Col - 2); y = (wideBall ? 34 + side * 4 : 34) + 5 * (p.Col - 2); return true; }
            if (p.Row == 1 && !wing) { x = 89 - 2 * Math.Abs(p.Col - 2); y = 34 - side * 6 + 6 * (p.Col - 2); return true; }
            // HÜCUM GÖREVLİ ORTA SAHA CEZA SAHASINA GİRER — karar (MatchMidAttack): top [1] m'yi geçince hücum görevindeki (ya da Box to Box) merkez orta sahanın da ceza sahasında yeri vardır —
            // penaltı noktası hizası ([2] m), topun bulunduğu yanda ([3] m; sütun başına [4] m).
            if (p.Row == 2 && !wing && MidAttacker(p)) { var ma = _c.MatchMidAttack; if (t.BallXS < ma[1]) return false; x = ma[2]; y = 34 + side * ma[3] + ma[4] * (p.Col - 2); return true; }
            if (wing && (!nearSide || !wideBall)) { double wb = _c.MatchWidthBox * (t.D.Width - 0.5); x = wideBall ? 94 : 90; y = wideBall ? 34 - side * 8 : (left ? 24 - wb : 44 + wb); return true; }
            return false;
        }

        /// <summary>HÜCUM GÖREVLİ ORTA SAHA — karar (MatchMidAttack): hücum görevindeki merkez orta saha ve Box to Box (savunma görevinde değilse). Top son üçlüğe girince ceza sahasında yer alır,
        /// topun gerisindeki destek ve kademe görevlerine yazılmaz. Görevi menajer verir; yapay zekâ kulübü bir merkez orta sahasına verir (AiTactics.RolesFor). [0] = 0: kapalı.</summary>
        private bool MidAttacker(PS p) => _c.MatchMidAttack[0] > 0 && p.Row == 2 && p.Col > 0 && p.Col < 4 && !p.Gk && (p.Intent > 0 || p.Role == PlayerRole.BoxToBox && p.Intent >= 0 || p == MidLead(p.Own));
        /// <summary>ROLÜ SEÇİLMEMİŞ TAKIMDA DA BİR ORTA SAHA HÜCUMA KATILIR — karar (MatchMidAttack[7]): merkez orta sahalarından hiçbirine hücum görevi ya da Box to Box verilmemiş takımda, rolü
        /// "Team default" olan merkez orta sahalardan hücum görevine en uygun olanı (Central Midfielder · Attack uygunluğu) hücum görevli sayılır — ceza sahasına girer. Ortada (merkez orta saha + ön libero)
        /// en az iki oyuncu varsa: biri geride kalır. Menajerin rol verdiği oyuncuya dokunulmaz. Adımda bir kez hesaplanır; rastgelelik yok. [7] = 0: kapalı.</summary>
        private PS MidLead(TS t)
        {
            if (t.MidLeadT == _tm) return t.MidLead;
            t.MidLeadT = _tm; t.MidLead = null;
            var ma = _c.MatchMidAttack;
            if (ma[0] <= 0 || ma.Length < 8 || ma[7] <= 0) return null;
            int central = 0, code = RolePlan.Encode(PlayerRole.CentralMidfielder, RoleDuty.Attack); bool given = false;
            PS best = null; double bestFit = double.NegativeInfinity;
            foreach (var q in t.Pitch)
            {
                if (q.Gk || q.Col == 0 || q.Col == 4 || q.Row < 2 || q.Row > 3) continue;
                central++;
                if (q.Row != 2) continue;
                if (q.Intent > 0 || q.Role == PlayerRole.BoxToBox && q.Intent >= 0) given = true;
                else if (q.Job == 0) { double fit = RolePlan.Fit(q.P, code); if (fit > bestFit) { best = q; bestFit = fit; } }
            }
            return t.MidLead = given || central < 2 ? null : best;
        }
        private readonly List<PS> _boxRun = new List<PS>(); private readonly double[] _boxX = new double[6], _boxY = new double[6], _boxW = new double[6]; private readonly PS[] _boxOwner = new PS[6]; private readonly int[] _boxPick = new int[5], _boxBest = new int[5];
        /// <summary>CEZA SAHASI YERLERİ YAKINLIĞA GÖRE (karar: ceza sahasında kim nereye girer — mevkiye göre değil, kim hangi yere yakınsa). Yerler aynı (BoxSlotSpot); bir önceki adımda ceza sahası yeri almış
        /// oyuncular (en çok 4) bu yerleri toplam koşu en kısa olacak biçimde paylaşır. Topu tutan forvet / hücum ortası / kanat kendi yerinden MatchBoxSpot[3] m'den uzaktaysa yeri boştur ve havuza girer:
        /// kale önü boş kalmaz. Dolu kalan yerin değeri kale önü (forvet yeri) MatchBoxSpot[0] m, ötekiler [1] m; oyuncu elindeki yeri [2] m fark olmadan bırakmaz (her adımda yer değiştirme yok). [0] = 0: kapalı.</summary>
        private void AssignBoxSpots(TS t, PS holder, double by, bool shapeWide)
        {
            double off = Math.Abs(by - 34); if (off > 15) t.BoxWideH = true; else if (off < 13) t.BoxWideH = false;
            if (_c.MatchBoxSpot[0] <= 0) return;
            int ti = t.Index; var run = _boxRun; run.Clear();
            // Aday: bir önceki adımda ceza sahası yeri almış ve bu adımda da mevkisinin yeri olan oyuncu; yerler bu adımın topuna göre yeniden hesaplanır (dalın hesaplayacağıyla aynı).
            foreach (var p in t.Pitch)
            {
                if (p != holder && !p.Gk && _tm - p.BoxOwnT < 1.5 * Dt && run.Count < 5 && BoxSlotSpot(p, t, by, shapeWide, out double ox, out double oy)) { int i = run.Count; run.Add(p); _boxX[i] = ox; _boxY[i] = oy; _boxW[i] = BoxSpotValue(p); _boxOwner[i] = p; }
                else p.BoxTake = null;
            }
            int n = run.Count; if (n == 0) return;
            if (n > 4) { foreach (var p in run) p.BoxTake = null; return; }
            int m = n;
            if (holder != null && !holder.Gk && holder.Row <= 2 && BoxSlotSpot(holder, t, by, shapeWide, out double vx, out double vy)
                && Dist(Gx(ti, holder.X), Gy(ti, holder.Y), vx, vy) > _c.MatchBoxSpot[3])
            { _boxX[m] = vx; _boxY[m] = vy; _boxW[m] = BoxSpotValue(holder); _boxOwner[m] = holder; m++; }
            for (int i = 0; i < n; i++) _boxPick[i] = i;
            double best = BoxCost(run, n); for (int i = 0; i < n; i++) _boxBest[i] = i;
            BoxSearch(run, n, m, 0, 0, ref best);
            for (int i = 0; i < n; i++) { var p = run[i]; int s = _boxBest[i]; p.BoxGiveX = _boxX[s]; p.BoxGiveY = _boxY[s]; p.BoxGiveT = _tm; p.BoxTake = _boxOwner[s]; }
        }
        private double BoxSpotValue(PS p) => p.Row == 0 && p.Col != 0 && p.Col != 4 ? _c.MatchBoxSpot[0] : _c.MatchBoxSpot[1];
        private double BoxCost(List<PS> run, int n)
        {
            double c = 0; int ti = run[0].Team;
            for (int i = 0; i < n; i++) { var p = run[i]; int s = _boxPick[i]; c += Dist(Gx(ti, p.X), Gy(ti, p.Y), _boxX[s], _boxY[s]) - _boxW[s] - (p.BoxTake == _boxOwner[s] ? _c.MatchBoxSpot[2] : 0); }
            return c;
        }
        private void BoxSearch(List<PS> run, int n, int m, int i, int used, ref double best)
        {
            if (i == n) { double c = BoxCost(run, n); if (c < best - 1e-9) { best = c; for (int k = 0; k < n; k++) _boxBest[k] = _boxPick[k]; } return; }
            for (int s = 0; s < m; s++) { if ((used & (1 << s)) != 0) continue; _boxPick[i] = s; BoxSearch(run, n, m, i + 1, used | (1 << s), ref best); }
        }

        private (bool box, bool pass, bool supporting, bool boxTarget) AttackPosition(
            PS p, TS t, PS holder, in AttackShape shape, double runLimit, bool depthRun,
            bool rotating, bool boxTarget, ref double tx, ref double ty)
        {
            int ti = t.Index;
            var opp = _t[1 - ti];
            var D = t.D;
            var pitch = t.Pitch;
            var support = shape.Support;
            var runners = t.Runners;
            var supportTargets = t.SupportTargets;
            double bx = shape.BallX, by = shape.BallY, oppLine = shape.OffsideLine;
            // Ortak risk hesabının üzerine oyuncunun rolü ve görevi ayrıca uygulanır.
            double forward = shape.Forward;
            bool boxRun = false, passRun = false, supporting = false;
            if (p == holder)
            {
                double dh = Dist(p.X, p.Y, p.TX, p.TY);
                if (p.Carrying && dh < 3.0) p.NextDecision = Math.Min(p.NextDecision, _tm);   // taşıma hedefi kararla verildi; hedefe 3 m kala yeni karar — sıradaki koridor koşu bozulmadan seçilir (önü boşken ara noktada yavaşlama yok)
                else if (!p.Carrying && !p.Throwing && dh < 0.6 && _tm < p.NextDecision - 0.2 && _restart == Restart.None)   // taç atıcısı çizginin dışında durur, kaymaz
                {   // kontrol noktasına vardı ama karar henüz gelmedi: dikilmez, topla güvenli yöne 2,5 m daha kayar (hafif ileri eğilimli)
                    var dr = SafeDrift(p, opp, 2.0, 0.0, false); p.TX = Gx(ti, dr.x); p.TY = Gy(ti, dr.y);
                }
                tx = Gx(ti, p.TX); ty = Gy(ti, p.TY);
            }
            else if (p == _b.Receiver || p == shape.CrossMate) { tx = Gx(ti, _b.FX1); ty = Gy(ti, _b.FY1); p.Sprint = true; }
            else
            {
                bool wing = p.Col == 0 || p.Col == 4; bool left = p.HY < 34;
                bool fbk = wing && p.Row >= 3;   // bek ya da kanat beki (WBL/WBR): hücumda bek kuralları (itiş, bindirme, içeriden koşu) satır 3'te de geçerli — 3-5-2 / 5-3-2'nin kanat bekleri çizgide dikili kalmaz
                bool loneWide = p.LoneWide;   // kanadında önünde kanat oyuncusu yok (4-4-2 elması, 4-3-1-2, 3-5-2, 5-3-2): bek takımın genişliğini kendisi verir
                double hx = holder != null ? Gx(ti, holder.X) : bx, hy = holder != null ? Gy(ti, holder.Y) : by;
                // Hücum hatları topun gerisinde erimesin: önde derinlik, arada bağlantı, geride emniyet.
                // Hücum hatları topun gerisinde erimesin (orta sahada kurulumda): önde derinlik, arada bağlantı, geride emniyet; son üçlükte ceza sahası kuralları geçerli.
                if (!support.ContainsKey(p))
                {
                    if (p.Row == 0) tx = Math.Max(tx, bx > 25 ? Math.Max(hx + 16, oppLine - 4) : hx + 16);               // forvet rakip yarı sahasında hattın 6 m içinde kalır: orta gelince ceza sahasına iki adımda girer
                    else if (p.Row == 1 && !wing)
                    {   // hücum ortası da hattın 14 m içinde. ROL GÜÇLENDİRME (karar, MatchRoleBoost[13]): Attacking Midfielder hatta daha yakın bekler (14 − [13] × rol ağırlığı m) — koşuya ve ceza sahasına yakın
                        var rbA = _c.MatchRoleBoost;
                        double back = 14 - (p.Role == PlayerRole.AttackingMidfielder && rbA.Length > 13 ? rbA[13] * RoleWeight(p) : 0);
                        tx = Math.Max(tx, bx > 40 ? Math.Max(hx + 8, oppLine - back) : hx + 8);
                    }
                    else if (p.Row == 1) tx = Math.Max(tx, hx + 4 + 6 * forward);   // kanat oyuncusu topu tutanın 4–10 m önünde, çizgide (kanat değişiminin adresi yüksek ve geniş; eskiden top hizasına iniyordu — bek de onun gerisinde orta çizgide kalıyordu)
                    else if (p.Row == 2) tx = Math.Max(tx, hx - 5);
                }
                // genişlik: kanatlar top orta/son üçlükteyken çizgiye yakın durur (hücum enini açar); uzak kanat oyuncusu top rakip yarı sahasında öbür kanattayken içeri girmeye başlar (yarı alan, hattın 8 m içinde) — uzak direğe iki adımda
                if ((wing && p.Row <= 2 || loneWide) && bx > 35) { double wo = WingOff(D); ty = (left ? wo : W - wo) + p.PhaseDY * 0.6; }   // çizgiye uzaklık genişlik düğmesinden (WingOff: Very narrow 15 m … Very wide 5 m; hücum odağı ∓ MatchFocusWing)
                // içeri kesme: kanat oyuncusu (satır ≤ 1) top ortadayken ve takım ilerlemişken yarı alana / ceza sahası köşesine doğru kayar — ters ayaklı kanat (sol kanatta sağ ayak) 9 m'ye kadar, düz ayaklı 4 m;
                // bek dışından geçer, kanat oyuncusu şut pozisyonuna gelir (goller yalnız forvete kalmasın); top kendi kanadındayken çizgide kalır (pas adresi)
                if (wing && p.Row <= 1 && bx > 45 && Math.Abs(by - 34) < 12)
                {
                    bool inverted = left ? p.P.PreferredFoot == Foot.Right : p.P.PreferredFoot == Foot.Left;
                    double adv = Clamp((shape.Shift - 6) / 30.0, 0, 1) * (inverted ? 9 : 4) * (0.6 + 0.8 * forward) * Clamp(1 - _c.MatchWidthCut * (D.Width - 0.5) * 2, 0.2, 1.8);   // genişlik düğmesi: geniş takımın kanadı çizgide kalır (Very wide ×0,5), dar takımınki daha çok içeri keser (Very narrow ×1,5)
                    ty += left ? adv : -adv;
                }
                if (wing && p.Row <= 1 && bx > 60 && Math.Abs(by - 34) > 10 && (by > 34) == left) { ty = left ? 22 : 46; tx = Math.Max(tx, Math.Min(oppLine - 8, 86)); }
                // Çizgiye koşu: top aynı kanada aktarılabilir ve ileride boş bir koridor var.
                if ((wing && p.Row <= 2 || loneWide) && !support.ContainsKey(p) && !runners.Contains(p)
                    && holder != null && !holder.Gk && bx > 30 && bx < 80 && Math.Abs(hy - ty) < 24
                    && oppLine > hx + 10 && Gx(ti, p.X) < hx + 15)
                {
                    double wideX = Math.Min(oppLine - 1.0, hx + 18);
                    if (Nearest(1 - ti, Gx(ti, wideX), Gy(ti, ty), 4.0) == null)
                    { tx = Math.Max(tx, wideX); p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 4; }
                }
                if (p.Row == 2 && !wing && !support.ContainsKey(p) && bx > 45 && holder != null)
                {
                    if (p == shape.Arriving)
                        tx = Math.Max(tx, Math.Min(hx + 6 + 8 * forward, Math.Min(oppLine - 1, 84)));
                    else tx = Math.Min(tx, hx - 4);
                }
                // Baskıdaki orta sahaya boş bir bağlantı noktası sun. Saatle geri gelme.
                if (p.Row == 0 && !wing && !runners.Contains(p) && holder != null && holder.Row == 2
                    && bx < 50 && Dist(p, holder) < 23 && Nearest(1 - ti, holder.X, holder.Y, 3.0) != null
                    && Nearest(1 - ti, Gx(ti, hx + 8), Gy(ti, ty), 4.0) == null)
                    tx = Math.Min(tx, hx + 8);
                // stoper hücumda kenara açılmaz: orta çizgiden en çok 18 m
                if (p.Row == 4 && !wing) ty = Clamp(ty, 16, W - 16);
                // artçı savunma: iki stoper ve bir DM hücumda da geride kalır (kontraya karşı)
                if ((p.Row == 4 && !wing) || (p.Row == 3 && p.Col == 2 && forward < 0.7)) tx = Math.Min(tx, 38 + 12 * forward + (bx - 36) * 0.3 + (D.Line - 0.5) * _c.MatchLineRest);   // savunma hattı talimatı topta da: yüksek hat artçıları öne alır (Much higher +3,2 m), derin hat geride tutar
                // bekler stoperlerle aynı çizgide beklemez: top orta / son üçlükteyken ileri çıkar — görevi stil ve mentaliteden (ileri + genişlik): Park the Bus topun 7 m gerisinde,
                // Control Possession top hizasında, Wing Play / Gegenpress topun önünde; uzak kanattaki bek 8 m daha geride (içeri daralır); ofsayt çizgisi ve 88 m sınır
                if (fbk)
                {
                    p.FbRule = 1;
                    double push = Clamp(RoleWeight(p) * (0.31 * p.Intent + (p.Role == PlayerRole.WingBack ? 0.14 : 0)) + 0.4 + 0.8 * (forward - 0.3) + 0.3 * (D.Width - 0.5) + (loneWide ? 0.3 : 0) + _c.MatchFocusPush * FocusAdvance(p, forward) + ForwardHabit(p), 0, 1);   // tek kanat adamı olan bek 6,6 m daha önde (kanat oyuncusunun işini yapar)
                    if (Math.Abs(by - 34) > 5) p.FbNear = (by > 34) == (p.HY > 34);   // top ortada (±5 m) iken yakın / uzak kanat kararı değişmez: hedef her adımda 8 m ileri geri sıçramaz
                    bool nearSideFb = p.FbNear; double bxs = t.BallXS;
                    double fb = bxs - 4 + 22 * push - (nearSideFb ? 0 : 5) + p.PhaseDX;   // dengeli takımda (itiş 0,56) yakın bek topun 8 m önünde, uzak bek 3 m önünde (eskiden +2 / −6: ısı haritasında bek orta çizginin gerisinde bant oluşturuyordu); yakın bek kanat oyuncusunun 6 m gerisiyle sınırlanır
                    // kurulum (top kendi üçlüğünde, kaleci dâhil): bek topun 8 m önünde, çizgide çıkış adresi olur — stoperlerle birlikte ceza sahasına / köşeye çökmez; 26 m'de üstteki kurala bağlanır (sıçrama yok)
                    fb = Math.Max(fb, Math.Min(bxs + 8, 26) - (nearSideFb ? 0 : 3));
                    tx = Math.Max(tx, Math.Min(fb, Math.Min(oppLine - 1, 88)));
                    if (!nearSideFb && bx > 35 && Math.Abs(by - 34) > 12 && !loneWide) { double fo = Clamp(_c.MatchWidthFarBack[0] - _c.MatchWidthFarBack[1] * D.Width, 8, 26); ty = left ? fo : W - fo; }   // uzak kanattaki bek: dar takımda içeri daralır (yarı alan — stoperlerle üçlü kurar), geniş takımda genişliği tutar (kanat değişiminin adresi); çizgiye uzaklık MatchWidthFarBack[0] − [1] × W (Very narrow 23 m · Normal 18 m · Very wide 13 m)
                }
                if (support.TryGetValue(p, out int supportRole) && holder != null)
                {
                    if (supportRole == 2 || supportRole == 3) tx = Math.Max(tx, hx + 8);
                    var point = SupportPoint(p, holder, t, opp, tx, ty, supportRole, supportTargets, oppLine);
                    tx = point.x; ty = point.y; supportTargets.Add(point);
                }
                else if (bx > 45 && holder != null && holder != p)
                {
                    // Blok topun gerisinde erimesin (top rakip yarı sahasında): bek topun en çok 8 m (uzak kanatta 18 m) gerisinde, iç orta saha 16 m, DM 24 m — ofsayt çizgisi ve 86 m sınır
                    // (ölçü: top 70–80 m'deyken bek 61, orta saha 64 m'de kalıyordu; gerçekte bek 65–75, orta saha 65–70)
                    bool nearSideP = fbk ? p.FbNear : (by > 34) == (p.HY > 34);
                    double minBehind = fbk ? (nearSideP ? 8 : 18) : p.Row == 2 && !wing ? 16 : p.Row == 3 && !wing ? 24 : -1;
                    if (minBehind >= 0) tx = Math.Max(tx, Math.Min(t.BallXS - minBehind, Math.Min(oppLine - 1, 86)));
                }
                // Top kanattaysa bek tek bir dış/iç koşu ya da geride destek seçer.
                // Seçim pas veya verkaç göreviyle çakışırsa topa giden görev önceliklidir.
                var flank = fbk && holder != null && !HasPassRun(p)
                    ? FullbackRoute(p, holder, opp, runLimit) : (rule: 0, x: 0.0, y: 0.0);
                if (fbk && flank.rule == 0 && bx > 35)
                {
                    PS wg = null; double wgx = 0;
                    foreach (var q in pitch) { if (q == p || q.Gk || q.Row > 2 || (q.Col != 0 && q.Col != 4) || (q.Col == 0) != (p.Col == 0)) continue; double qx = Gx(ti, q.X); if (wg == null || qx > wgx) { wg = q; wgx = qx; } }
                    if (wg != null)
                    {
                        double wgy = Gy(ti, wg.Y), wgd = Math.Abs(wgy - 34);
                        if (wgd > 20) p.WgOut = true; else if (wgd < 15) p.WgOut = false;
                        bool ballMySide = Math.Abs(by - 34) < 10 || (by < 34) == left;
                        if (p.WgOut && wgx > t.BallXS + 2)   // kanat oyuncusu çizgide VE topun önünde; topa inmiş (pas almaya gelmiş, geri pas vermiş) kanat oyuncusunun gerisine dizilmez — o zaman dışından geçer (rotasyon)
                        {
                            tx = Math.Min(tx, wgx - 3); if (forward >= 0.5 && ballMySide) tx = Math.Max(tx, Math.Min(wgx - 10, Math.Min(oppLine - 1, 82)));
                            ty = (left ? 16 : 52) + p.PhaseDY * 0.6; p.FbRule = 4;
                        }
                        else if (ballMySide && forward >= 0.5 && Tire(p) < 0.7 && !support.ContainsKey(p)
                        && p.Intent >= 0 && p.Role != PlayerRole.InvertedFullBack && !NeedsCover(p, opp, hx)
                        && !FlankExposed(p, opp, Gx(ti, p.X), hx, left ? -1 : 1)) { ty = left ? 5 : 63; tx = Math.Max(tx, Math.Min(wgx + 6, Math.Min(oppLine - 1, 88))); if (Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 6) p.Sprint = true; p.FbRule = 5; }
                    }
                }
                // Hücum ortası forvetin kuyruğuna takılmaz: hedefi forvetin koridoruna (yanal 7 m, boyuna 16 m) düşüyorsa topun uzak tarafındaki yarı alana (8 m yana) açılır — forvet, hücum ortası ve top üçgen kurar
                if (p.Row == 1 && !wing)
                {
                    foreach (var q in pitch)
                    {
                        if (q.Row != 0 || q.Gk || q == holder) continue;
                        double stx = Gx(ti, q.X), sty = Gy(ti, q.Y), qtx = Gx(ti, q.TX), qty = Gy(ti, q.TY);
                        if (Math.Abs(ty - sty) < 7 && Math.Abs(tx - stx) < 16 || Math.Abs(ty - qty) < 7 && Math.Abs(tx - qtx) < 16) { ty = Clamp(Math.Max(Math.Abs(ty - sty), Math.Abs(ty - qty)) < 7 ? (by > 34 ? Math.Min(sty, qty) - 8 : Math.Max(sty, qty) + 8) : ty, 10, W - 10); break; }
                    }
                }
                // Kanat oyuncusu, topu tutan kendi kanadının beki ise onun 12 m'den yakınında aynı koridorda beklemez: ileri açılır (çizgi boyunca uzun pas adresi)
                if (wing && p.Row <= 2 && holder != null && holder.Row >= 3 && (holder.Col == 0 || holder.Col == 4) && (holder.Col == 0) == (p.Col == 0) && !support.ContainsKey(p) && !runners.Contains(p))
                    tx = Math.Max(tx, hx + 12);
                // Açılma: topu tutanın 4 m içinde kalan takım arkadaşı (alıcı değilse) pas alabilmek için ondan 7 m uzağa — hafif ileri eğimle — koşarak açılır; topu tutanın dibinde bekleyen olmaz
                if (holder != null && p != _b.Receiver && Dist(p, holder) < 5.0)
                {
                    double ox = Gx(ti, p.X) - hx, oy = Gy(ti, p.Y) - hy, ol = Math.Sqrt(ox * ox + oy * oy);
                    if (ol < 0.3) { ox = 0; oy = p.HY > holder.HY ? 1 : -1; ol = 1; }
                    double ux = ox / ol * 0.7 + 0.5, uy = oy / ol; double ul = Math.Sqrt(ux * ux + uy * uy);
                    tx = Clamp(hx + ux / ul * 7.0, 6, Math.Max(oppLine, bx) - 0.8); ty = Clamp(hy + uy / ul * 7.0, 2, W - 2); p.Sprint = true;
                }
                // Açıya kaçma (pas alabilmek için): topu tutanın 32 m içindeki oyuncu (koşucu değilse), hedef noktasına yerden pas hattı kapalıysa (hat kuralı pasçınınkiyle aynı: rakip 2,6 m içinde)
                // hatta dik yönde 3 ya da 5 m yana açılır — iki yandan en açık olana; rakibin 2 m yakınına gitmez. Topsuz oyun niteliğine (Positioning) göre: iyi oyuncu 6 m'ye kadar ve koşarak açılır, zayıf 3 m ve yürüyerek.
                if (holder != null && p != holder && !runners.Contains(p) && Dist(p, holder) < 32)
                {
                    double gtx = Gx(ti, tx), gty = Gy(ti, ty);
                    double lx = gtx - _b.X, ly = gty - _b.Y, ll = Math.Sqrt(lx * lx + ly * ly);
                    double laneDistance = ll > 6 ? GroundLaneMinD(holder, _b.X, _b.Y, gtx, gty, opp, null) : 99;
                    if (laneDistance < 2.6)
                    {
                        double offBall = p.A.Fm(Attr.OffTheBall) / 20.0;
                        double reach = 3.0 + 3.0 * offBall;   // 3,2–6 m
                        double bestOpen = Math.Max(0.15, GroundLaneOpen(laneDistance)), bestX = tx, bestY = ty;
                        for (int j = 0; j < 2; ++j)
                        for (int side = -1; side <= 1; side += 2)
                            {
                            double step = j == 0 ? 3.0 : reach;
                                double cx = gtx + (-ly / ll) * step * side, cy = gty + (lx / ll) * step * side;
                                if (cx < 1 || cx > L - 1 || cy < 1 || cy > W - 1) continue;
                                if (Nearest(1 - ti, cx, cy, 2.0) != null) continue;
                                double o = GroundLaneOpen(GroundLaneMinD(holder, _b.X, _b.Y, cx, cy, opp, null)) - 0.03 * step;
                            // Benzer iki kanalda daha önce yöneldiği tarafı koru.
                            o -= 0.03 * Math.Min(6, Dist(p.TX, p.TY, cx, cy));
                                if (o > bestOpen) { bestOpen = o; bestX = Gx(ti, cx); bestY = Gy(ti, cy); }
                            }
                        if (bestX != tx || bestY != ty) { tx = bestX; ty = bestY; if (offBall > 0.6 && Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 3) p.Sprint = true; }
                    }
                }
                // Markajdan sıyrılma (boşa açılma): topu tutanın 30 m içindeki oyuncu (koşucu / alıcı değilse) 2,5 m'sinde markajcı varsa, 4 sn'de bir, markajcıdan uzağa — hattı açık ve rakibi en uzak yöne — 5 m'lik kısa bir kaçış yapar (1,5 sn);
                // iyi topsuz oyuncu (Positioning) koşarak. Savunma boştaki adamı kapatır, hücumcu yeniden boşa çıkar: markaj–kaçış döngüsü oyunun kendisidir.
                if (flank.rule == 0 && holder != null && p != holder && p != _b.Receiver && !HasPassRun(p) && !runners.Contains(p) && Dist(p, holder) < 30 && _tm >= p.ShakeCd && _tm >= p.ShakeUntil)
                {
                    var mk = Nearest(1 - ti, p.X, p.Y, 2.5);
                    if (mk != null)
                    {
                        double ax = p.X - mk.X, ay = p.Y - mk.Y, al = Math.Sqrt(ax * ax + ay * ay); if (al < 0.1) { ax = 1; ay = 0; al = 1; }
                        double bestS = -1, bx2 = 0, by2 = 0;
                        // BOŞA KAÇIŞ TOPUN GERİSİNE YAPILMAZ (karar, MatchSupportMove[3]): kaçış noktası topu tutanın (sürüyorsa [0] sn sonraki yerinin) gerisinde kalamaz — topu süren arkadaşının arkasına kaçıp bekleyen olmaz.
                        var smv = _c.MatchSupportMove; bool shakeFwd = smv[3] > 0; double shakeHx = Gx(ti, holder.X);
                        if (shakeFwd && holder.Carrying && holder.VX * holder.VX + holder.VY * holder.VY > smv[1] * smv[1]) shakeHx += smv[0] * (ti == 0 ? holder.VX : -holder.VX);
                        foreach (var (dx, dy) in new[] { (ax / al, ay / al), (-ay / al, ax / al), (ay / al, -ax / al) })
                        {
                            // Kısa sıyrılma koşusu dönüşte kaybedilecek süreye değmeli.
                            if (dx * p.VX + dy * p.VY < -1.5) continue;
                            double cx = p.X + dx * 5, cy = p.Y + dy * 5; if (cx < 1 || cx > L - 1 || cy < 1 || cy > W - 1) continue;
                            if (shakeFwd && Gx(ti, cx) < shakeHx) continue;
                            if (Gx(ti, cx) > Math.Max(oppLine, bx) - 0.8 && p.Row <= 2) continue;   // ofsayta kaçmaz
                            var no = Nearest(1 - ti, cx, cy, 8.0); double room = no == null ? 8 : Dist(no.X, no.Y, cx, cy);
                            double open = LaneOpenTo(holder, cx, cy, opp);
                            double separation = SeparationWindow(holder, p, mk, cx, cy);
                            if (separation <= 0 || open < 0.1) continue;
                            double sc = room + 3.0 * open + 3.0 * open * BlindSide(holder, p, mk, cx, cy)
                                + 2.0 * (separation - 0.5);
                            if (sc > bestS) { bestS = sc; bx2 = cx; by2 = cy; }
                        }
                        if (bestS > 3.5) { p.ShakeX = bx2; p.ShakeY = by2; p.ShakeUntil = _tm + 1.5; p.ShakeCd = _tm + (4.0 + Rnd() * 2.0) * (1 + Tire(p)); }   // yorgun oyuncu daha seyrek sıyrılır (bekleme iki katına kadar)
                        else p.ShakeCd = _tm + 2.0;
                    }
                }
                boxRun = false; bool slotRun = false;
                if (bx > 68 && (boxTarget || p.Row <= (forward >= 0.5 ? 2 : 1)) && p != holder)
                {
                    // Ceza sahası doldurma: top son üçlüğe girince (68 m) ileri oyuncular ceza sahasını önceden alır — orta geldiğinde içeride üç adam olur (ofsayt koruması hatta tutar, hat çekildikçe girerler):
                    // forvet yakın direk (top kanattaysa) / kale önü, hücum ortası topun uzak tarafında penaltı noktası hizası (89 m), uzak kanat uzak direk (93 m), top ortadayken iki kanat da içeri (90 m, yarı alan),
                    // yakın taraftaki orta saha (ileri ≥ 0,5) ceza yayı önünde kesme pası adresi (82 m)
                    bool wideBall = Math.Abs(by - 34) > 14, nearSide = (by > 34) == (p.HY > 34); double side = by > 34 ? 1 : -1;
                    if (rotating)
                    {
                        var arrive = shape.Rotation.arrive;
                        var lanes = RotationLanes(by, runLimit, arrive.Col == 0 || arrive.Col == 4);
                        (tx, ty) = p == arrive ? (lanes.arriveX, lanes.arriveY) : (lanes.pullX, lanes.pullY);
                    }
                    else if (BoxSlotSpot(p, t, by, shape.Wide, out double slotX, out double slotY))
                    {
                        // Mevkinin yeri kaydedilir; yerler adım başında yakınlığa göre dağıtılmışsa (AssignBoxSpots) oyuncu kendisine verilen yere gider.
                        tx = slotX; ty = slotY; p.BoxOwnX = slotX; p.BoxOwnY = slotY; p.BoxOwnT = _tm; slotRun = p.Row == 2 && !wing;   // merkez orta sahada yer yalnız hücum görevlisinde vardır (MatchMidAttack): o da koşarak girer
                        if (p.BoxGiveT == _tm) { tx = p.BoxGiveX; ty = p.BoxGiveY; }
                    }
                    else if (p == shape.Edge.player) { tx = shape.Edge.x; ty = shape.Edge.y; }
                    else if (p == shape.Late.player) { tx = shape.Late.x; ty = shape.Late.y; }
                    else if (!shape.Wide && p.Row == 2 && !wing && nearSide && wideBall) { tx = Math.Max(tx, 82); ty = 34 + side * 5; }
                    if (shape.Wide && !rotating && p.Row <= 1 && (!wing || !nearSide) && !HasPassRun(p))
                    {
                        // Bir koşu ceza sahasına vardığında genel derinlik hedefi onu kale çizgisine sürüklemesin.
                        if (p == shape.Far.player)
                            (tx, ty) = (shape.Far.x, shape.Far.y);
                        else
                            (tx, ty) = BoxLane(p, holder, opp, Math.Min(tx, runLimit), ty,
                                p.Row == 1 && p.Col == 2 ? shape.Far : default);
                        boxTarget = true;
                    }
                    boxRun = boxTarget || p.Row <= 1 || slotRun;
                    if (boxRun && Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 3) p.Sprint = true;
                }
                // boşa koşu: topu tutan orta/son üçlükte ve baskısızken ileri oyuncular hatta yapışır (ara pas gelince hattın arkasına koşarlar)
                if (shape.Settled && wing && p.Row <= 2 && bx > 66 && Math.Abs(by - 34) > 10 &&
                    (by > 34) == left && !HasPassRun(p) && !depthRun && !support.ContainsKey(p) &&
                    p != shape.Edge.player && p != shape.Late.player && !rotating && holder != null)
                {
                    if (p != shape.Far.player)
                    {
                        var destination = WeakWing(p, bx, by, runLimit);
                        (tx, ty) = BoxLane(p, holder, opp, destination.x, destination.y);
                    }
                    boxTarget = true;
                    // Ters kanat aynı derinlikten uzak direğe çapraz da gelebilir.
                    p.Sprint = tx > 86 && Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 5;
                }
                if (depthRun && !boxTarget)
                {
                    tx = runLimit;
                    // Seçimdeki boş koridor oyuncunun mevcut enlemindeydi.
                    // Ceza sahası rolü yoksa genel yerleşim onu diğer koridora çekmesin.
                    if (!boxRun)
                    {
                        var lane = DepthLane(holder, p, opp, tx, ty, runners);
                        if (lane.HasValue) ty = ChannelHabit(p, opp, lane.Value);   // stoper–bek arasına koşma alışkanlığı
                        else { tx = Math.Min(tx, Gx(ti, p.X)); ty = Gy(ti, p.Y); }
                    }
                    p.Sprint = Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > (shape.Counter || holder.NextDecision <= _tm + 1 ? 1.5 : 3);
                }
                // Hücumda geri düşme yok: ileri oyuncu / orta saha (destek emniyeti değilse), top orta / son üçlükte ve kendisinden 8 m'den fazla geride değilken, şekil hedefi 2 m+ gerisinde kalsa da yerini tutar (adımda en çok 1 m geri) —
                // kanat koşusundan sonra 10 m geri yürüyüp takım hücumdayken kendi yarı sahasında kalan olmaz; top geri oynanınca (8 m+ gerisine) ya da sahiplik bitince şekle döner
                if (!boxTarget && p.Row <= 2 && p != holder && p != _b.Receiver && bx > 35 && !(support.TryGetValue(p, out int sr0) && sr0 == 0))
                {
                    double pxg = Gx(ti, p.X);
                    if (pxg > tx + 2.0 && hx >= pxg - 8.0) tx = pxg - 1.0;
                }
                // İSTEK KOŞUSU (karar: pas almak için boşluğa koşu). Top ayaktayken (kaleci değil; MatchReqRunFrom – 88 m), topu tutanın 8–28 m çevresinde ve en çok 3 m gerisindeki orta saha / ileri oyuncu
                // (satır ≤ 2; koşucu, alıcı, ceza sahası koşucusu değil), takımın ve kendisinin bekleme süresi dolmuşsa, adım başına MatchReqRunChance × (0,5 + Off the Ball/20) × pas alımı talimatı × çalışma azmi × kalan enerji
                // Koşunun sonu kadar pasın alıcıya yetişeceği noktayı da değerlendir.
                // Arkadaşı ve rakibi yalnız durdukları yerde değil, hareket yönlerinde de hesaba kat.
                // Topu tutan koşana pası daha çok seçer ve topu koşunun yoluna atar (Decide, Pass).
                if (holder != null && p != holder && p != _b.Receiver && !holder.Gk && _b.State == BallState.Held && !runners.Contains(p) && !boxRun && p.Row <= 2 && _c.MatchReqRunChance > 0
                    && bx > _c.MatchReqRunFrom && bx < 88 && _tm >= p.ReqCd && _tm >= t.ReqCd && _tm >= p.ShakeUntil && !HasPassRun(p))
                {
                    double dh = Dist(p, holder), pxr = Gx(ti, p.X), pyr = Gy(ti, p.Y);
                    if (dh >= 8 && dh <= 28 && pxr >= hx - 3)
                    {
                        double offBallR = p.A.Fm(Attr.OffTheBall) / 20.0;
                        double willingness = (1 + 0.32 * WorkDrive(p)) * (1 - 0.5 * Tire(p));
                        if (Rnd() < _c.MatchReqRunChance * (0.5 + offBallR) * (0.6 + 0.8 * D.Reception) * willingness)
                        {
                            double len = Range(_c.MatchReqRunLen, 10), lineX = Math.Max(L / 2, Math.Max(oppLine, bx)) - 0.8, bestR = 0, rX = 0, rY = 0;
                            for (int ai = 0; ai < 5; ai++)
                            {
                                double ang = (ai == 0 ? 0 : ai == 1 ? 30 : ai == 2 ? -30 : ai == 3 ? 55 : -55) * Math.PI / 180;
                                double cxr = Math.Min(pxr + DMath.Cos(ang) * len, lineX), cyr = pyr + DMath.Sin(ang) * len;
                                if (cxr - pxr < 4 || cxr > L - 3 || cyr < 3 || cyr > W - 3) continue;
                                double cx = Gx(ti, cxr), cy = Gy(ti, cyr);
                                double route = Dist(p.X, p.Y, cx, cy);
                                if ((cx - p.X) * p.VX + (cy - p.Y) * p.VY < -1.5 * route) continue;
                                double sc = RunOption(holder, p, cx, cy, opp);
                                if (sc <= 0) continue;
                                sc += 0.4 * (cxr - pxr) / len;
                                if (sc > bestR) { bestR = sc; rX = cx; rY = cy; }
                            }
                            if (bestR > 0) RequestRun(p, rX, rY);
                        }
                    }
                }
                // YAN DESTEK — karar (MatchSideSupport): yarım pozisyonda pas kuralının açık olduğu hattan bir oyuncu (forvet) topla ceza sahasındayken (kale çizgisine [5] m'den ileride), ona en yakın
                // orta saha / ileri oyuncu (5 m'den uzak) yanına koşar: topu tutanın [2] (ya da [2] + 2) m gerisinde, [1] (ya da [1] + 4) m sağında ya da solunda — o noktada [4] m içinde rakip yoksa, pas yolu açıksa, yer boşsa ve
                // koşusu [3] m'yi geçmiyorsa. Koşu istek koşusudur (pas ona, koşu yoluna oynanır; takımda iki koşu arası bekleme geçerli). [0] = 0: kapalı.
                var ss = _c.MatchSideSupport;
                // KANAT CEZA SAHASINA YAKLAŞIR ([6]): kanat oyuncusu en yakın arkadaş olmasa da kendi yanındaki destek noktasına koşar (rotası [3] + [6] m'ye kadar; takım beklemesi yerine kendi beklemesi).
                bool wingS = ss.Length > 6 && ss[6] > 0 && p.WideAtt;
                if (ss[0] > 0 && holder != null && p != holder && !holder.Gk && !p.Gk && _b.State == BallState.Held && p.Row <= 2 && !HasPassRun(p) && _tm >= (wingS ? p.ReqCd : t.ReqCd)
                    && _c.MatchShotPass[0] * _c.MatchShotPass[2 + Math.Min(4, Math.Max(0, holder.Row))] > 0 && hx >= ss[5] && Math.Abs(hy - 34) <= 20.16)
                {
                    double dhs = Dist(p, holder), reachS = ss[3] + (wingS ? ss[6] : 0);
                    bool nearest = dhs >= 5 && dhs <= reachS + ss[1];
                    if (nearest && !wingS)
                        foreach (var q in pitch)
                        {
                            if (q == p || q == holder || q.Gk || q.Row > 2 || HasPassRun(q) || ss.Length > 6 && ss[6] > 0 && q.WideAtt) continue;
                            double dq = Dist(q, holder);
                            if (dq >= 5 && dq < dhs) { nearest = false; break; }
                        }
                    if (nearest)
                    {
                        double limitS = Math.Max(L / 2, Math.Max(oppLine, bx)) - 0.8, bestS = 0, sX = 0, sY = 0;
                        int ownSide = Gy(ti, p.Y) >= hy ? 1 : -1;
                        for (int k = 0; k < 8; k++)
                        {
                            int s = (k & 1) == 0 ? -1 : 1;
                            if (wingS && s != ownSide) continue;
                            double cxr = Math.Min(hx - ss[2] - ((k & 2) == 0 ? 0 : 2), limitS), cyr = hy + s * (ss[1] + ((k & 4) == 0 ? 0 : 4));
                            if (Math.Abs(cyr - 34) > 24) continue;
                            double cx = Gx(ti, cxr), cy = Gy(ti, cyr), route = Dist(p.X, p.Y, cx, cy);
                            if (route > reachS || PredictedRoom(opp, cx, cy, Math.Max(0.5, route / 6.5)) < ss[4]) continue;
                            double laneS = LaneOpenTo(holder, cx, cy, opp, 2.5);
                            if (laneS < 0.3) continue;
                            bool taken = false;
                            foreach (var q in pitch) if (q != p && q != holder && Dist(q.X + q.VX * 0.7, q.Y + q.VY * 0.7, cx, cy) < 4) { taken = true; break; }
                            if (taken) continue;
                            double sc = laneS + 1 - route / reachS;
                            if (sc > bestS) { bestS = sc; sX = cx; sY = cy; }
                        }
                        if (bestS > 0) RequestRun(p, sX, sY);
                    }
                }
                // Pası atan da aynı önceliği kullanır. Süreli koşu bitmeden yeni şekil hedefi seçme.
                passRun = HasPassRun(p);
                if (passRun)
                {
                    bool request = _tm < p.ReqUntil;
                    tx = Gx(ti, request ? p.ReqX : p.RunX);
                    ty = Gy(ti, request ? p.ReqY : p.RunY);
                    p.Sprint = true;
                }
                else if (flank.rule != 0)
                {
                    tx = flank.x; ty = flank.y; p.FbRule = flank.rule;
                    supporting = true;
                    p.Sprint = flank.rule != 1 && Dist(p.X, p.Y, Gx(ti, tx), Gy(ti, ty)) > 4;
                }
                else if (!boxRun && !depthRun && _tm < p.ShakeUntil)
                {
                    tx = Gx(ti, p.ShakeX); ty = Gy(ti, p.ShakeY);
                    p.Sprint = p.A.Fm(Attr.OffTheBall) > 12;
                }
                else if (!boxRun && !depthRun && holder != null && !fbk && support.ContainsKey(p)
                    && p.SupportHolder == holder.P.Id && _tm < p.SupportUntil
                    && p.SupportX <= runLimit && Dist(p, holder) > 5)
                {
                    // Pas açısını bulan oyuncuyu daha sonraki şekil sapmaları koridordan çıkarmasın.
                    double sx = Gx(ti, p.SupportX), sy = Gy(ti, p.SupportY);
                    if (Nearest(1 - ti, sx, sy, 2.5) == null && LaneOpenTo(holder, sx, sy, opp) > 0.12)
                    {
                        supporting = true;
                        tx = p.SupportX; ty = p.SupportY;
                        p.Sprint = shape.Counter && Dist(p.X, p.Y, sx, sy) > 6;
                    }
                }
                // Destek hedefi, henüz başlamamış ikinci dalgayı tek başına tetiklemesin.
                if (!passRun && !rotating && p != shape.Edge.player && p != shape.Late.player &&
                    (!depthRun || p.Role == PlayerRole.Poacher) && _tm >= p.ShakeUntil &&
                    PartnerMove(p, holder, opp, bx, by, Math.Max(L / 2, Math.Max(oppLine, bx)) - 0.8, ref tx, ref ty))
                {
                    supporting = true;
                    p.Sprint = (p.Role == PlayerRole.ShadowStriker || p.Role == PlayerRole.Poacher)
                        && tx > Gx(ti, p.X) + 4;
                }
                if (shape.Wide && p.Row == 2 && !wing && p != holder && !boxTarget && !slotRun && !passRun
                    && !depthRun && Gx(ti, p.X) < L - 16.5 && Math.Abs(ty - 34) <= 20.16)
                    tx = Math.Min(tx, Clamp(hx - 2, 82, 86));
                if (p.Row <= 2) tx = Math.Min(tx, runLimit);
            }
            return (boxRun, passRun, supporting, boxTarget);
        }

    }
}
