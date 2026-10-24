using System;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// Platformdan bağımsız matematik. Maç motoru ve dünyayı değiştiren her hesap bunu kullanır, System.Math'in Sin / Cos / Atan / Exp / Log / Pow'unu DEĞİL:
    /// o fonksiyonlar işletim sisteminin matematik kütüphanesinden gelir ve Windows x64 ile Mac (Apple silicon) son bitte farklı sonuç verir; motor kaotik olduğundan
    /// birkaç saniyede ayrışır (Mac'teki oyuncu her maçı başka görüyordu). Burada yalnız IEEE 754'ün her platformda bit bit aynı olan işlemleri var: toplama, çarpma,
    /// bölme, karekök, yuvarlama ve bit işlemleri. Doğruluk ~1 ulp (son bit), determinizm tam.
    ///
    /// Exp: x = k·ln2 + r (Cody–Waite ayrımı), e^r Taylor (13. derece), 2^k bitlerden kurulur. Log: x = m·2^e, m ∈ [√½, √2), log m = 2·atanh((m−1)/(m+1)) serisi.
    /// Sin / Cos: x = k·π/2 + r (üç parçalı π/2), r üstünde Taylor (15. / 16. derece). Atan: |t| ≤ tan(π/12)'ye indirgeme (1/t, (t−1)/(t+1), (t√3−1)/(√3+t)), seri.
    /// Atan2: çeyrek düzlem kuralları. Pow(a, b) = Exp(b·Log(a)).
    /// </summary>
    public static class DMath
    {
        public const double PI = 3.141592653589793;
        private const double LN2_HI = 6.93147180369123816490e-01, LN2_LO = 1.90821492927058770002e-10, INV_LN2 = 1.44269504088896338700e+00;
        private const double PIO2_1 = 1.57079632673412561417e+00, PIO2_1T = 6.07710050650619224932e-11;   // π/2 = PIO2_1 + PIO2_1T (fdlibm)
        private const double PIO4 = 0.7853981633974483, PIO6 = 0.5235987755982988;
        private const double SQRT3 = 1.7320508075688772;
        private const double TAN_PI12 = 0.2679491924311227;   // tan(π/12)

        /// <summary>x · 2^k (tam; k aşırıysa iki adımda).</summary>
        private static double Scale(double x, int k)
        {
            if (k > 1023) { x *= BitConverter.Int64BitsToDouble(0x7FE0000000000000L); k -= 1023; if (k > 1023) { x *= BitConverter.Int64BitsToDouble(0x7FE0000000000000L); k -= 1023; if (k > 1023) k = 1023; } }
            else if (k < -1022) { x *= BitConverter.Int64BitsToDouble(0x0010000000000000L); k += 1022; if (k < -1022) { x *= BitConverter.Int64BitsToDouble(0x0010000000000000L); k += 1022; if (k < -1022) k = -1022; } }
            return x * BitConverter.Int64BitsToDouble((long)(k + 1023) << 52);
        }

        public static double Exp(double x)
        {
            if (double.IsNaN(x)) return x;
            if (x > 709.782712893384) return double.PositiveInfinity;
            if (x < -745.1332191019412) return 0.0;
            double kd = Math.Floor(x * INV_LN2 + 0.5); int k = (int)kd;
            double r = (x - kd * LN2_HI) - kd * LN2_LO;   // |r| ≤ ~0.35
            double p = 1.0 + r * (1.0 + r * (1.0 / 2 + r * (1.0 / 6 + r * (1.0 / 24 + r * (1.0 / 120 + r * (1.0 / 720 + r * (1.0 / 5040 + r * (1.0 / 40320 + r * (1.0 / 362880 + r * (1.0 / 3628800 + r * (1.0 / 39916800 + r * (1.0 / 479001600 + r * (1.0 / 6227020800.0)))))))))))));
            return Scale(p, k);
        }

        public static double Log(double x)
        {
            if (double.IsNaN(x) || x < 0) return double.NaN;
            if (x == 0) return double.NegativeInfinity;
            if (double.IsPositiveInfinity(x)) return x;
            long bits = BitConverter.DoubleToInt64Bits(x);
            int e = (int)((bits >> 52) & 0x7FF);
            if (e == 0) { x *= 4503599627370496.0; bits = BitConverter.DoubleToInt64Bits(x); e = (int)((bits >> 52) & 0x7FF) - 52; }   // altnormal: 2^52 ile büyüt
            e -= 1023;
            double m = BitConverter.Int64BitsToDouble((bits & 0x000FFFFFFFFFFFFFL) | 0x3FF0000000000000L);   // [1, 2)
            if (m > 1.4142135623730951) { m *= 0.5; e += 1; }                                                 // [√½, √2)
            double s = (m - 1.0) / (m + 1.0), t = s * s;   // |s| ≤ 0.1716, t ≤ 0.0295
            double sum = 1.0 + t * (1.0 / 3 + t * (1.0 / 5 + t * (1.0 / 7 + t * (1.0 / 9 + t * (1.0 / 11 + t * (1.0 / 13 + t * (1.0 / 15 + t * (1.0 / 17 + t * (1.0 / 19 + t * (1.0 / 21 + t * (1.0 / 23 + t * (1.0 / 25))))))))))));
            double lm = 2.0 * s * sum;
            return e * LN2_HI + (e * LN2_LO + lm);
        }

        public static double Pow(double a, double b)
        {
            if (b == 0) return 1.0;
            if (a == 1.0) return 1.0;
            if (double.IsNaN(a) || double.IsNaN(b)) return double.NaN;
            if (a == 0) return b > 0 ? 0.0 : double.PositiveInfinity;
            if (a < 0)
            {
                // negatif taban: yalnız tam sayı üs anlamlı (işaret üssün tekliğinden)
                double bi = Math.Floor(b); if (bi != b) return double.NaN;
                double r = Exp(b * Log(-a)); return ((long)bi & 1) == 1 ? -r : r;
            }
            return Exp(b * Log(a));
        }

        /// <summary>Sin / Cos ortak indirgeme: x = k·π/2 + r, |r| ≤ π/4; n = k mod 4.</summary>
        private static double Reduce(double x, out int n)
        {
            double kd = Math.Floor(x * 0.6366197723675814 + 0.5);   // x·2/π
            double r = (x - kd * PIO2_1) - kd * PIO2_1T;
            long k = (long)kd; n = (int)(k & 3);
            return r;
        }

        private static double SinPoly(double r)
        {
            double r2 = r * r;
            return r * (1.0 + r2 * (-1.0 / 6 + r2 * (1.0 / 120 + r2 * (-1.0 / 5040 + r2 * (1.0 / 362880 + r2 * (-1.0 / 39916800 + r2 * (1.0 / 6227020800.0 + r2 * (-1.0 / 1307674368000.0))))))));
        }

        private static double CosPoly(double r)
        {
            double r2 = r * r;
            return 1.0 + r2 * (-1.0 / 2 + r2 * (1.0 / 24 + r2 * (-1.0 / 720 + r2 * (1.0 / 40320 + r2 * (-1.0 / 3628800 + r2 * (1.0 / 479001600 + r2 * (-1.0 / 87178291200.0 + r2 * (1.0 / 20922789888000.0))))))));
        }

        public static double Sin(double x)
        {
            if (double.IsNaN(x) || double.IsInfinity(x)) return double.NaN;
            double r = Reduce(x, out int n);
            switch (n) { case 0: return SinPoly(r); case 1: return CosPoly(r); case 2: return -SinPoly(r); default: return -CosPoly(r); }
        }

        public static double Cos(double x)
        {
            if (double.IsNaN(x) || double.IsInfinity(x)) return double.NaN;
            double r = Reduce(x, out int n);
            switch (n) { case 0: return CosPoly(r); case 1: return -SinPoly(r); case 2: return -CosPoly(r); default: return SinPoly(r); }
        }

        public static double Atan(double t)
        {
            if (double.IsNaN(t)) return t;
            if (double.IsPositiveInfinity(t)) return PIO4 * 2; if (double.IsNegativeInfinity(t)) return -PIO4 * 2;
            bool neg = t < 0; if (neg) t = -t;
            double add = 0;
            if (t > 1.0) { t = 1.0 / t; add = PIO4 * 2; }                       // atan(t) = π/2 − atan(1/t)
            bool inv = add != 0;
            double add2 = 0;
            if (t > 0.41421356237309503) { t = (t - 1.0) / (t + 1.0); add2 = PIO4; }   // atan(t) = π/4 + atan((t−1)/(t+1)); şimdi |t| ≤ 0.4142
            double add3 = 0;
            if (t > TAN_PI12) { t = (t * SQRT3 - 1.0) / (SQRT3 + t); add3 = PIO6; }   // atan(t) = π/6 + atan((t√3−1)/(√3+t)); şimdi |t| ≤ 0.2679
            else if (t < -TAN_PI12) { t = (t * SQRT3 + 1.0) / (SQRT3 - t); add3 = -PIO6; }
            double t2 = t * t;   // ≤ 0.0718
            double series = t * (1.0 + t2 * (-1.0 / 3 + t2 * (1.0 / 5 + t2 * (-1.0 / 7 + t2 * (1.0 / 9 + t2 * (-1.0 / 11 + t2 * (1.0 / 13 + t2 * (-1.0 / 15 + t2 * (1.0 / 17 + t2 * (-1.0 / 19 + t2 * (1.0 / 21 + t2 * (-1.0 / 23 + t2 * (1.0 / 25 + t2 * (-1.0 / 27 + t2 * (1.0 / 29)))))))))))))));
            double a = add2 + add3 + series;
            if (inv) a = add - a;
            return neg ? -a : a;
        }

        public static double Atan2(double y, double x)
        {
            if (double.IsNaN(x) || double.IsNaN(y)) return double.NaN;
            if (x > 0) return Atan(y / x);
            if (x < 0) return y >= 0 ? Atan(y / x) + PI : Atan(y / x) - PI;
            if (y > 0) return PIO4 * 2; if (y < 0) return -PIO4 * 2;
            return 0.0;
        }
    }
}
