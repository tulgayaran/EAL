using System;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Oyuncunun ham nitelikleri (42 değer: 27 EA + 6 üretilen kaleci + 9 yer tutucu Mental; EA'da olup FM'de olmayan 6 nitelik alınmadı). İç ölçek EA'nın 1–99'u (OVR, gelişim ve grup hesapları bu hassasiyetle çalışır);
    /// EKRANDA FM gibi 1–20 gösterilir: <see cref="Fm"/> = tavan(değer / 5) — her 5 puan bir basamak.
    /// FM de içeride daha ince bir ölçek tutup 1–20 gösterir. CSV'de her niteliğin yanında "_20" sütunu bilgi amaçlı durur.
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
