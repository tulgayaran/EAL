using System;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim.Matches
{
    // Kayıt ve veri dosyasındaki metin korunur. Bayraklar yalnız maç kurulurken üretilir.
    [Flags]
    public enum PlayerPreference
    {
        None = 0, CarryOften = 1, KillerBalls = 2, ComeDeep = 4,
        // Topa sahipken verilen kararlar: uzaktan şut · uzun pas · erken orta · top sürme koridoru (sol / sağ / orta) · topu rakibin arkasına atıp koşma · zayıf ayaktan kaçınma
        ShootsFar = 8, LongPasses = 16, CrossEarly = 32, CarryLeft = 64, CarryRight = 128, CarryCentre = 256, KnockPast = 512, AvoidWeakFoot = 1024,
        // Topsuz hareket ve savunma: ileri çıkma · stoper–bek arasına koşu · savunma arkasına koşu · oyunu yönlendirme (arkadaşları onu arar) · müdahaleye dalma
        GetsForward = 2048, Channels = 4096, BeatOffside = 8192, DictatesTempo = 16384, DivesIn = 32768
    }

    public static class MatchPreferences
    {
        // Yalnız sahada uygulanan etiketler tanınır. Diğer metinler raporda ayrı ayrı sayılır.
        public static PlayerPreference Identify(string label)
        {
            switch (label?.Trim())
            {
                case "Runs With Ball Often": return PlayerPreference.CarryOften;
                case "Tries Killer Balls Often": return PlayerPreference.KillerBalls;
                case "Comes Deep To Get Ball": return PlayerPreference.ComeDeep;
                case "Shoots From Distance": return PlayerPreference.ShootsFar;
                case "Tries Long Range Passes": return PlayerPreference.LongPasses;
                case "Crosses Early": return PlayerPreference.CrossEarly;
                case "Runs With Ball Down Left": return PlayerPreference.CarryLeft;
                case "Runs With Ball Down Right": return PlayerPreference.CarryRight;
                case "Runs With Ball Through Centre": return PlayerPreference.CarryCentre;
                case "Knocks Ball Past Opponent": return PlayerPreference.KnockPast;
                case "Avoids Using Weaker Foot": return PlayerPreference.AvoidWeakFoot;
                case "Gets Forward Whenever Possible": return PlayerPreference.GetsForward;
                case "Moves Into Channels": return PlayerPreference.Channels;
                case "Likes To Try To Beat Offside Trap": return PlayerPreference.BeatOffside;
                case "Dictates Tempo": return PlayerPreference.DictatesTempo;
                case "Dives Into Tackles": return PlayerPreference.DivesIn;
                default: return PlayerPreference.None;
            }
        }

        public static PlayerPreference Read(Player player)
        {
            var result = PlayerPreference.None;
            foreach (string label in player.PlayStyles) result |= Identify(label);
            return result;
        }
    }

    public sealed partial class MatchSim
    {
        // Görülmüş ve uygulanabilir seçenekler. Başarı tahmini ve uygulama hatası değişmez. Bütün alışkanlık etkileri GameConfig.MatchTraitScale ile çarpılır (0 = kapalı).
        private double PreferenceWeight(PS p, int kind, bool air, PS target, double chance, double role)
        {
            if (p.Preferences == PlayerPreference.None || p.Gk || p.MustPass || p.Throwing ||
                _restart != Restart.None || _b.State != BallState.Held || _b.Holder != p) return role;
            var d = p.Own.D;
            double order, strength;
            if (kind == 1 && !air && (p.Preferences & PlayerPreference.CarryOften) != 0)
            {
                // Kaleye serbest koşu ve kapalı koridorlar dahil değil.
                if (d.Dribble < 0.5 || Gx(p.Team, p.X) < 25 || chance <= 0.55) return role;
                order = 0.75 + 0.50 * d.Dribble;
                strength = 0.16 * Clamp((chance - 0.55) / 0.30, 0, 1);
            }
            else if (kind == 5 && target != null && (p.Preferences & PlayerPreference.KillerBalls) != 0)
            {
                if (d.Reception < 0.5 || chance <= 0.20 || Gx(p.Team, target.X) <= Gx(p.Team, p.X) + 3)
                    return role;
                order = 0.70 + 0.60 * d.Reception;
                strength = 0.20 * Clamp((chance - 0.20) / 0.35, 0, 1);
            }
            else return role;

            // Mevcut rol, görev ve talimatların kendi değerlerini azaltma. Birlikte 1,50'ye
            // ulaşmışlarsa tercih daha fazla ağırlık ekleyemez. Savunma görevini tersine çevirme.
            strength *= _c.MatchTraitScale;
            if (p.Intent < 0) strength *= 0.5;
            double limit = 1.50 / order;
            if (role < 1) limit = Math.Min(limit, 1);
            return Math.Max(role, Math.Min(limit, role * (1 + strength)));
        }

        // Sırtı kaleye destek olma ile savunma arkasına koşma birbirine karışmasın.
        private double CheckToBall(PS p, PS h)
        {
            if ((p.Preferences & PlayerPreference.ComeDeep) == 0 || p.Gk || p.Row > 2 || p == h ||
                h.Gk || h.MustPass || _restart != Restart.None || _b.State != BallState.Held ||
                _b.Holder != h || p == _b.Receiver || HasPassRun(p) || p.Own.Runners.Contains(p) ||
                CounterActive(p.Team) || p.Own.D.Reception > 0.5 || p.Role == PlayerRole.Poacher ||
                p.Role == PlayerRole.AdvancedForward || p.Role == PlayerRole.ShadowStriker) return 0;
            double hx = Gx(p.Team, h.X), ahead = Gx(p.Team, p.X) - hx;
            if (hx < 24 || hx > 72 || ahead < 10 || ahead > 30 || Dist(p, h) > 32) return 0;
            // Sahte dokuz zaten yaklaşır. Ayağa pas talimatında aynı tercihi iki kez güçlendirme.
            double remaining = p.Role == PlayerRole.FalseNine ? 0.45 : 1;
            if (p.Intent > 0) remaining *= 0.5;
            if (p.Own.D.Reception < 0.5) remaining *= 0.7;
            return Math.Min(1, _c.MatchTraitScale * remaining * Clamp(1.5 - p.Own.D.Forward, 0.5, 1));
        }

        // ---------- Topa sahipken verilen kararlar: uzaktan şut, uzun pas, erken orta, sürüş koridoru, rakibin arkasına atma, zayıf ayak ----------
        // ALIŞKANLIK PRİMİ: seçeneğin faydasına EKLENİR (çarpılmaz). Seçim kurası faydaların farkına bakar (DrawOption: sıcaklık ≈ 0,12): faydası küçük seçenekte (uzak şut ≈ 0,06, erken orta ≈ 0,11)
        // çarpan seçilme oranını neredeyse hiç değiştirmez; eklenen HabitStep = 0,06 koşullar tamken seçilme oranını ≈ 1,6 katına çıkarır (hareketine göre 0,6–2,5 katı) — alışkanlığı olan oyuncu o hareketi
        // belirgin biçimde daha sık yapar, alışkanlık az oyuncuda olduğundan lig ortalamaları değişmez. Prim yalnız görülmüş ve makul seçeneğe eklenir (faydası tabanın altındaysa söner).
        // Ölçü (alışkanlık HERKESE verildiğinde, 30 maç): uzaktan şut +%35 · uzun pas +%18 · erken orta +%30 · sürüşün alışkanlık koridoruna yönelmesi %23 → %40–44 · bire bir denemesi +%34 ·
        // zayıf ayak tarafından şutun payı %34 → %30 · müdahaleye dalmada ikili mücadele +%11, faul +%21. Gerçek veriyle (alışkanlık oyuncuların küçük bir bölümünde) 300 maçta şut sayısı ve gol
        // beklentisi yaklaşık %3 düşük, gol ortalaması aynı düzeyde (2,99 → 2,95).
        private const double HabitStep = 0.06;
        private const PlayerPreference Lanes = PlayerPreference.CarryLeft | PlayerPreference.CarryRight | PlayerPreference.CarryCentre;
        private const PlayerPreference OnBall = PlayerPreference.ShootsFar | PlayerPreference.LongPasses | PlayerPreference.CrossEarly | Lanes | PlayerPreference.AvoidWeakFoot;
        private const double LeftLane = 10, RightLane = W - 10, CentreLane = W / 2;   // takım bakışı: sol = küçük y

        /// <summary>Topu tutanın seçeneğine alışkanlık primi (fayda birimi; zayıf ayaktan kaçınmada eksi). Çelişen takım talimatında yok. Başarı tahmini ve uygulama hatası değişmez.</summary>
        private double HabitBonus(PS p, int kind, bool air, PS target, double chance, double u)
        {
            var pref = p.Preferences;
            if ((pref & OnBall) == 0 || p.Gk || p.MustPass || p.Throwing ||
                _restart != Restart.None || _b.State != BallState.Held || _b.Holder != p) return 0;
            var d = p.Own.D;
            double x = Gx(p.Team, p.X), y = Gy(p.Team, p.Y), step = HabitStep * _c.MatchTraitScale, bonus = 0;
            if (kind == 2)
            {
                double goal = Dist(x, y, L, 34);
                bool box = x > 88.5 && Math.Abs(y - 34) < 20.16;
                // Uzaktan şut: ceza sahası dışından (18–36 m), baskı altında daha az. "Uzaktan şut çekme" talimatında yok; sabırlı hücumda (şut seçimi düğmesi 0,5'in altı) zayıflar.
                if ((pref & PlayerPreference.ShootsFar) != 0 && !box && d.LongShot >= 0.5 && goal >= 18)
                    bonus += 1.5 * step * Clamp((goal - 18) / 4, 0, 1) * Clamp((36 - goal) / 6, 0, 1) * Clamp(d.Shoot / 0.5, 0.4, 1)
                        * (1 - 0.5 * Clamp(ClosingPressure(p), 0, 1)) * Clamp(u / 0.04, 0, 1);
                // Zayıf ayaktan kaçınan: net olmayan fırsatta zayıf ayağına gelen topa vurmayı daha az seçer.
                if ((pref & PlayerPreference.AvoidWeakFoot) != 0 && chance < 0.25)
                    bonus -= 2.0 * step * WeakFootAvoid(p, Gx(p.Team, L), 34) * Clamp((0.25 - chance) / 0.15, 0, 1);
            }
            else if (kind == 4)
            {
                // Erken orta: çizgiye inmeden (88 m'den geride). Takım "az orta" diyorsa yok. Seçeneğin daha geriden kurulması CrossHabit'te.
                if ((pref & PlayerPreference.CrossEarly) != 0 && d.CrossFreq >= 0.5)
                    bonus += 1.5 * step * Clamp((88 - x) / 8, 0, 1) * Clamp(u / 0.05, 0, 1);
                if ((pref & PlayerPreference.AvoidWeakFoot) != 0)
                    bonus -= 1.5 * step * WeakFootAvoid(p, Gx(p.Team, L - 9), 34);
            }
            else if (kind == 0 && target != null)
            {
                // Uzun pas: 24 m'den uzun (30 m'de tam), geriye gitmeyen, makul pas. Kısa pas oynayan takımda söner (pas uzunluğu düğmesi 0,2'de sıfır).
                if ((pref & PlayerPreference.LongPasses) != 0)
                {
                    double length = Dist(p, target), fit = Clamp((d.Direct - 0.2) / 0.3, 0, 1);
                    if (length >= 24 && Gx(p.Team, target.X) >= x - 4)
                        bonus += 2.5 * step * fit * Clamp((length - 24) / 6, 0, 1) * Clamp((chance - 0.30) / 0.20, 0, 1) * Clamp(u / 0.05, 0, 1);
                }
            }
            else if (kind == 1 && !air)
            {
                // Koridor alışkanlığı: kendi koridorundayken topu sürmeye daha istekli (yönü CarryPoint seçer — LaneHabit). Takım "az çalım" diyorsa yok.
                if (InLane(pref, y) && d.Dribble >= 0.5 && x >= 25 && chance > 0.55)
                    bonus += 0.6 * step * Clamp((chance - 0.55) / 0.30, 0, 1);
                // Zayıf ayaktan kaçınan: son üçlükte top zayıf ayağındaysa vurmak yerine topu güçlü ayağına alır.
                if ((pref & PlayerPreference.AvoidWeakFoot) != 0 && x > 66)
                    bonus += step * WeakFootAvoid(p, Gx(p.Team, L), 34);
            }
            return bonus;
        }

        // Oyuncu alışkanlığındaki koridorda mı (kenar koridorları çizgiden 18 m, orta koridor ± 10 m)?
        private static bool InLane(PlayerPreference pref, double y) =>
            (pref & PlayerPreference.CarryLeft) != 0 && y < LeftLane + 8 ||
            (pref & PlayerPreference.CarryRight) != 0 && y > RightLane - 8 ||
            (pref & PlayerPreference.CarryCentre) != 0 && Math.Abs(y - CentreLane) < 10;

        // Sürüş yönü adayına koridor primi (CarryPoint puanına eklenir; koridor açıklığıyla çarpılır): alışkanlığın koridoruna yaklaşan yön, koridordayken dümdüz ileri.
        // Takım "az çalım" diyorsa yok. turn: aday yönün sırası (0 = dümdüz ileri).
        private double LaneHabit(PS h, double hy, double cy, int turn)
        {
            var pref = h.Preferences;
            if ((pref & Lanes) == 0 || h.Gk || h.Own.D.Dribble < 0.5) return 0;
            double best = 0;
            if ((pref & PlayerPreference.CarryLeft) != 0) best = Math.Max(best, LaneGain(hy, cy, LeftLane, turn));
            if ((pref & PlayerPreference.CarryRight) != 0) best = Math.Max(best, LaneGain(hy, cy, RightLane, turn));
            if ((pref & PlayerPreference.CarryCentre) != 0) best = Math.Max(best, LaneGain(hy, cy, CentreLane, turn));
            return 0.15 * _c.MatchTraitScale * best;
        }
        private static double LaneGain(double hy, double cy, double lane, int turn)
        {
            double off = Math.Abs(hy - lane);
            if (off < 8) return turn == 0 ? 0.6 : 0;
            return Clamp((off - Math.Abs(cy - lane)) / 6.0, 0, 1);
        }

        // Top, (tx, ty) noktasına vuruş hattının zayıf ayak tarafında mı (0 … 1; FootCost'un geometrisi)? Zayıf ayağı iyi olanda kaçınma azalır.
        private double WeakFootAvoid(PS p, double tx, double ty)
        {
            double dx = tx - p.X, dy = ty - p.Y, dist = Math.Max(0.1, Dist(p.X, p.Y, tx, ty));
            double side = (dx * (_b.Y - p.Y) - dy * (_b.X - p.X)) / dist;
            double opposite = Clamp((p.P.PreferredFoot == Foot.Left ? side : -side) / 0.75, 0, 1);
            return Clamp((opposite - 0.35) / 0.65, 0, 1) * Clamp((5 - p.P.WeakFoot) / 3.0, 0.4, 1);
        }

        // Erken orta alışkanlığı: orta sıklığı düğmesi bu oyuncu için bir kademe yukarıdaymış gibi — orta, çizgiye inmeden daha geriden seçenek olur. Takım "az orta" diyorsa yok.
        private double CrossHabit(PS h, double frequency) =>
            (h.Preferences & PlayerPreference.CrossEarly) != 0 && frequency >= 0.5 && !h.Gk && !h.MustPass
                ? Math.Min(1, frequency + 0.10 * _c.MatchTraitScale) : frequency;

        // Topu rakibin arkasına atıp koşma: çalım yolunun ilerisi boşsa ve hız üstünlüğü varsa bire biri denemeye daha istekli (deneme isteğinin çarpanı; kazanma tahmini değişmez).
        // Takım "az çalım" diyorsa yok.
        private double KnockPastUrge(PS h, PS defender, TS opp, double exitX, double exitY, double speed)
        {
            if ((h.Preferences & PlayerPreference.KnockPast) == 0 || h.Own.D.Dribble < 0.5) return 1;
            double fx = exitX + 7 * h.VX / speed, fy = exitY + 7 * h.VY / speed;
            if (fx < 1 || fx > L - 1 || fy < 1 || fy > W - 1) return 1;
            double room = PredictedRoom(opp, fx, fy, 1.2);
            double pace = (h.A.Fm(Attr.Pace) + h.A.Fm(Attr.Acceleration) - defender.A.Fm(Attr.Pace) - defender.A.Fm(Attr.Acceleration)) / 2.0;
            return 1 + 1.00 * _c.MatchTraitScale * Clamp((room - 3) / 3, 0, 1) * Clamp(0.5 + pace / 8, 0, 1);
        }

        // ---------- Topsuz hareket ve savunma ----------
        // İleri çıkma (Gets Forward Whenever Possible): bek hücumda daha ileri çıkar (FullBack itişine eklenir); orta saha oyuncusu top rakip yarı sahasındayken savunma arkasına koşu adayı olur.
        // Savunma görevinde yok.
        private double ForwardHabit(PS p) =>
            (p.Preferences & PlayerPreference.GetsForward) != 0 && p.Intent >= 0 ? 0.25 * _c.MatchTraitScale : 0;
        private bool JoinsRuns(PS p) =>
            (p.Preferences & PlayerPreference.GetsForward) != 0 && p.Row == 2 && p.Intent >= 0 && _c.MatchTraitScale > 0;

        // Koşucu seçiminde öncelik (küçük = önce): savunma arkasına koşmayı seven (Likes To Try To Beat Offside Trap) ve ileri çıkan orta saha öne alınır. Savunma görevinde yok.
        private double RunHabit(PS p)
        {
            if (p.Intent < 0) return 0;
            double gain = 0;
            if ((p.Preferences & PlayerPreference.BeatOffside) != 0) gain += 2.5;
            if ((p.Preferences & PlayerPreference.GetsForward) != 0 && p.Row >= 2) gain += 1.2;
            return gain * _c.MatchTraitScale;
        }

        // Koridora koşu (Moves Into Channels): arkaya koşunun enlemi, rakip savunma hattının kenardaki iki oyuncusunun arasına (stoper–bek boşluğu) kayar — boşluk en az 5 m ise, en çok 6 m.
        private readonly double[] _lineY = new double[8];
        private double ChannelHabit(PS p, TS opp, double ty)
        {
            if ((p.Preferences & PlayerPreference.Channels) == 0 || p.Row > 1) return ty;
            int n = 0;
            foreach (var o in opp.Pitch)
            {
                if (o.Gk || o.Row != 4 || n >= _lineY.Length) continue;
                double y = Gy(p.Team, o.Y); int k = n++;
                while (k > 0 && _lineY[k - 1] > y) { _lineY[k] = _lineY[k - 1]; k--; }
                _lineY[k] = y;
            }
            if (n < 3) return ty;
            double low = (_lineY[0] + _lineY[1]) / 2, high = (_lineY[n - 2] + _lineY[n - 1]) / 2;
            bool useLow = Math.Abs(low - ty) <= Math.Abs(high - ty);
            double gap = useLow ? _lineY[1] - _lineY[0] : _lineY[n - 1] - _lineY[n - 2], channel = useLow ? low : high;
            if (gap < 5 || Math.Abs(channel - ty) > 16) return ty;
            return ty + Clamp(channel - ty, -6, 6) * Math.Min(1, _c.MatchTraitScale);
        }

        // Oyunu yönlendiren (Dictates Tempo): oyun kurulurken (18–78 m) arkadaşları onu arar — ona giden yerden, isabet tahmini yüksek pasa prim. Kontrada, duran topta ve çok direkt oyunda yok.
        private double TempoPull(PS h, bool air, double chance, double u)
        {
            if (air || h.MustPass || h.Throwing || _restart != Restart.None || CounterActive(h.Team)) return 0;
            double x = Gx(h.Team, h.X);
            if (x < 18 || x > 78) return 0;
            return HabitStep * _c.MatchTraitScale * Clamp((0.8 - h.Own.D.Direct) / 0.3, 0, 1)
                * Clamp((chance - 0.5) / 0.3, 0, 1) * Clamp(u / 0.05, 0, 1);
        }

        // Müdahaleye dalan (Dives Into Tackles): bekleyip karşılamak yerine müdahale fırsatını daha sık kullanır (fırsatın çarpanı; kazanma ve faul hesabı aynı). "Ayakta kal" talimatında yok.
        private double DiveUrge(PS d, double tackle) =>
            (d.Preferences & PlayerPreference.DivesIn) != 0 && tackle >= 0.5 ? 1 + 0.40 * _c.MatchTraitScale : 1;
    }
}
