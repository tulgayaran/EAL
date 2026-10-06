using System;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Oyuncunun ham nitelikleri (42 değer: FM'in görünür nitelikleri — 23 saha, 9 mental, 10 kaleci; kaynak FM23 birleştirmesi, bkz. FmMerge).
    /// ANA ÖLÇEK FM'in 1–20'si; iç saklama 1–99 (bant ortası 5v−2: 1→3 … 20→98) ki gelişim/gerileme ince adımlarla işlesin (FM de içeride ince ölçek tutar).
    /// EKRANDA 1–20: <see cref="Fm"/> = tavan(değer / 5). CSV'de her niteliğin yanında "_20" sütunu (asıl değer) durur.
    /// Saha oyuncularında GK nitelikleri 0, kalecilerde saha nitelikleri de dolu gelir (EA verisi böyle).
    /// </summary>
    public sealed class Attributes
    {
        public const int Count = 42;
        public const int FmMax = 20;
        private readonly int[] _v = new int[Count];

        public int this[Attr a]
        {
            get => _v[(int)a];
            set => _v[(int)a] = Clamp(value);
        }

        /// <summary>Ekran değeri, FM ölçeği 1–20.</summary>
        public int Fm(Attr a) => ToFm(_v[(int)a]);

        /// <summary>1–99 → 1–20: tavan(v/5); 96–99→20, 91–95→19, 86–90→18, 81–85→17, 76–80→16, 71–75→15 … 6–10→2, 1–5→1.</summary>
        public static int ToFm(int v) => Math.Max(1, Math.Min(FmMax, (v + 4) / 5));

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
