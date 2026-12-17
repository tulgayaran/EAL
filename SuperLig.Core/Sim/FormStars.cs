using System;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// FORM YILDIZI (karar): uzun süre seviyesinin üstünde oynayan oyuncunun CA yıldızı yarım yıldız yükselir, uzun süre altında oynayanınki yarım yıldız düşer (Player.FormStar: +1 / 0 / −1).
    /// Nitelikler değişmez; yarım yıldız = GameConfig.FormStarOvr (4) OVR. Kayma yıldız gösterimi ve kadro seçimi içindir.
    /// Maçta aynı notlara ikinci bir OVR çarpanı uygulanmaz. Değer, maaş, potansiyel ve
    /// forma geliri Player.Ovr / BaseStars'tan okunur, etkilenmez.
    ///
    /// ÖLÇÜ — oyuncunun kendi seviyesine göre: sapma = son FormStarMatches (10) puanlı resmî maçın ortalaması − beklenen puan. Beklenen puan yıldız basamağıyla artar
    /// (FormExpectByStar: 1★ … 5★, basamağın OVR eşiğinde; arada OVR'la doğrusal) ve mevki grubuna göre kayar (FormExpectGroup: kaleci, defans, orta saha, forvet) — sabit eşik yüksek OVR'lıyı
    /// ve forveti kayırırdı. Sapma ≥ +FormStarEnter → +1; ≤ −FormStarEnter → −1; kademedeki oyuncu sapması ±FormStarExit'in içine dönünce olağana iner (iki eşik: yıldız her maç gidip gelmez).
    /// Kademedeki oyuncunun beklentisi kaymış OVR'ından hesaplanır (yıldızı yükselenden yükselmiş yıldızının puanı beklenir — kendini besleyen döngü olmaz).
    /// En az FormStarMinMatches (8) maç gerekir; FormStarIdleDays (42) gün puanlı resmî maçı olmayanın yıldızı olağana döner ve sayımı sıfırdan başlar (Player.FormRated).
    /// Kura yoktur: aynı puanlar aynı sonucu verir.
    /// </summary>
    public static class FormStars
    {
        /// <summary>Pencere: sayılan maç sayısı (son uzun aradan beri, en çok FormStarMatches ve puan belleği kadar).</summary>
        public static int Window(Player p) => Math.Max(0, Math.Min(Math.Min(p.FormRated, p.RecentRatings.Count), Math.Min(Player.RecentCap, GameConfig.Current.FormStarMatches)));

        /// <summary>Beklenen maç puanı: oyuncunun (form yıldızıyla kaymış) OVR'ına ve mevki grubuna göre.</summary>
        public static double Expected(Player p) => Expected(p, p.Ovr + p.FormOvr);

        internal static double Expected(Player p, int ovr)
        {
            var c = GameConfig.Current; int g = (int)p.Position.Group();
            double group = c.FormExpectGroup != null && g >= 0 && g < c.FormExpectGroup.Length ? c.FormExpectGroup[g] : 0;
            return ExpectedAt(ovr) + group;
        }

        /// <summary>OVR'a göre beklenen puan (mevki payı hariç): FormExpectByStar'ın yıldız basamakları OVR eşiklerine oturur (1★: ilk eşiğin bir basamak altı; sonrakiler StarRating.Thresholds);
        /// iki eşik arasında doğrusal, ilk eşiğin altında ve son eşiğin üstünde uçtaki dilimin eğimiyle sürer (5★'ın üstünde de beklenti artar).</summary>
        public static double ExpectedAt(double ovr)
        {
            var v = GameConfig.Current.FormExpectByStar; var th = Rating.StarRating.Thresholds;
            if (v == null || v.Length == 0) return MatchRatingCenter;
            int n = Math.Min(v.Length, th.Length + 1); if (n < 2) return v[0];
            double Anchor(int i) => i == 0 ? th[0] - (th.Length > 1 ? th[1] - th[0] : 4) : th[i - 1];
            int k = 0; while (k < n - 2 && ovr >= Anchor(k + 1)) k++;
            double a0 = Anchor(k), a1 = Anchor(k + 1);
            return a1 <= a0 ? v[k] : v[k] + (v[k + 1] - v[k]) * (ovr - a0) / (a1 - a0);
        }
        /// <summary>Tablo boşsa beklenen puan (maç puanının orta değeri; MatchRatings.FormCenter ile aynı).</summary>
        private const double MatchRatingCenter = 6.8;

        /// <summary>Sapma: pencerenin ortalaması − beklenen puan; pencere FormStarMinMatches'ten kısaysa null (karar verilmez).</summary>
        public static double? Deviation(Player p)
        {
            int n = Window(p); if (n < Math.Max(1, GameConfig.Current.FormStarMinMatches)) return null;
            return p.AvgRatingLast(n) - Expected(p);
        }

        // Kısa, olaysız bir giriş önceki bir tam maçı form belleğinden atmasın.
        // Maç raporu ve süre istatistiği her durumda korunur.
        public static bool CountsForForm(Matches.PlayerMatch match, int minutes) =>
            match.Played && (minutes >= 15 || match.Goals + match.Assists > 0 || match.Red
                || match.Rating >= 7.0 || match.Rating <= 6.4);

        /// <summary>Puanlı resmî maçtan sonra (puan RecentRatings'e eklendikten sonra, GameSession.ApplyResult): araya uzun boşluk girdiyse sayım sıfırlanır, maç sayılır, kademe yeniden belirlenir.</summary>
        public static void AfterRating(Player p, DateTime day)
        {
            Idle(p, day);
            p.FormRated = Math.Min(Player.RecentCap, p.FormRated + 1); p.LastRatedOn = day;
            var d = Deviation(p); if (d == null) return;
            var c = GameConfig.Current;
            if (p.FormStar > 0) { if (d.Value < c.FormStarExit) p.FormStar = 0; }
            else if (p.FormStar < 0) { if (d.Value > -c.FormStarExit) p.FormStar = 0; }
            else if (d.Value >= c.FormStarEnter) p.FormStar = 1;
            else if (d.Value <= -c.FormStarEnter) p.FormStar = -1;
        }

        /// <summary>Uzun ara: son puanlı resmî maçın üstünden FormStarIdleDays günden çok geçtiyse yıldız olağana döner, sayım sıfırlanır (her gün ve her maç sonunda bakılır). Döner: sıfırlandı mı.</summary>
        public static bool Idle(Player p, DateTime day)
        {
            if (!(p.LastRatedOn is DateTime last) || (day.Date - last.Date).Days <= GameConfig.Current.FormStarIdleDays) return false;
            if (p.FormStar == 0 && p.FormRated == 0) return false;
            p.FormStar = 0; p.FormRated = 0; return true;
        }

        /// <summary>Maçta kullanılan tek form etkisi. Yıldızın kendisi tekrar güç eklemez.</summary>
        public static double Factor(Player p) => Matches.MatchRatings.FormFactor(p);

        /// <summary>Günlük satırı için kademe yazımı (+1 / 0 / −1).</summary>
        public static string Sign(int tier) => tier > 0 ? "+1" : tier < 0 ? "−1" : "0";

        /// <summary>Günlük satırı: pencere, ortalama, beklenen, sapma.</summary>
        public static string Describe(Player p)
        {
            int n = Window(p); if (n == 0) return "puanlı maç yok";
            double avg = p.AvgRatingLast(n), exp = Expected(p);
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, "son {0} maç {1:0.00} · beklenen {2:0.00} · sapma {3:+0.00;-0.00;0.00}", n, avg, exp, avg - exp);
        }
    }
}
