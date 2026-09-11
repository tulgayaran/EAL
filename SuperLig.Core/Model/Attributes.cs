using System;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Oyuncunun ham nitelikleri (34 değer, 1–99). Saha oyuncularında GK nitelikleri 0,
    /// kalecilerde saha nitelikleri de dolu gelir (EA verisi böyle).
    /// </summary>
    public sealed class Attributes
    {
        public const int Count = 34;
        private readonly int[] _v = new int[Count];

        public int this[Attr a]
        {
            get => _v[(int)a];
            set => _v[(int)a] = Clamp(value);
        }

        public static int Clamp(int v) => v < 0 ? 0 : (v > 99 ? 99 : v);

        public Attributes Clone()
        {
            var c = new Attributes();
            Array.Copy(_v, c._v, Count);
            return c;
        }

        /// <summary>Gelişim/gerileme için: bir niteliği delta kadar değiştir (sınırlar korunur).</summary>
        public void Add(Attr a, int delta) => this[a] = _v[(int)a] + delta;

        public int[] ToArray() => (int[])_v.Clone();

        public static Attributes FromArray(int[] values)
        {
            var a = new Attributes();
            int n = Math.Min(Count, values.Length);
            for (int i = 0; i < n; i++) a._v[i] = Clamp(values[i]);
            return a;
        }
    }
}
