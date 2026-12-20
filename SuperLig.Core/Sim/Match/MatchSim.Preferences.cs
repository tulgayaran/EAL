using System;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim.Matches
{
    // Kayıt ve veri dosyasındaki metin korunur. Bayraklar yalnız maç kurulurken üretilir.
    [Flags]
    public enum PlayerPreference
    {
        None = 0, CarryOften = 1, KillerBalls = 2, ComeDeep = 4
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
        // Görülmüş ve uygulanabilir seçenekler. Başarı tahmini ve uygulama hatası değişmez.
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
            return remaining * Clamp(1.5 - p.Own.D.Forward, 0.5, 1);
        }
    }
}
