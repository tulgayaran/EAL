using System;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// FM'in GİZLİ nitelikleri (ekranda hiç görünmez; menajer bunları oyuncunun davranışından ve staff raporlarından sezer).
    /// EA verisinde yok — bir kez üretilip CSV'ye yazılır (bkz. HiddenAttributeGenerator). İç ölçek 1–99 (diğer nitelikler gibi).
    /// İlk 5'i "gizli", son 8'i FM'in "kişilik" grubu.
    /// Planlanan kullanım: maç motoru (Consistency, Important Matches, Pressure), sakatlık (Injury Proneness), faul/kart (Dirtiness, Temperament,
    /// Sportsmanship), mevki antrenmanı (Versatility), transfer/sözleşme (Loyalty, Ambition, Adaptability), gelişim (Professionalism, Ambition),
    /// basın/moral (Controversy, Pressure, Temperament). FM'deki görünür "kişilik" tanımı (Model Professional, Ambitious…) ileride bunlardan türetilir.
    /// </summary>
    public enum HiddenAttr
    {
        Consistency, ImportantMatches, InjuryProneness, Versatility, Dirtiness,
        // Kişilik
        Adaptability, Ambition, Controversy, Loyalty, Pressure, Professionalism, Sportsmanship, Temperament
    }

    public static class HiddenInfo
    {
        public const int Count = 13;

        /// <summary>FM'in İngilizce adı; CSV'de 1–99 sütun adı olarak da kullanılır.</summary>
        public static string Name(HiddenAttr h) => h switch
        {
            HiddenAttr.Consistency => "Consistency", HiddenAttr.ImportantMatches => "Important Matches", HiddenAttr.InjuryProneness => "Injury Proneness",
            HiddenAttr.Versatility => "Versatility", HiddenAttr.Dirtiness => "Dirtiness",
            HiddenAttr.Adaptability => "Adaptability", HiddenAttr.Ambition => "Ambition", HiddenAttr.Controversy => "Controversy", HiddenAttr.Loyalty => "Loyalty",
            HiddenAttr.Pressure => "Pressure", HiddenAttr.Professionalism => "Professionalism", HiddenAttr.Sportsmanship => "Sportsmanship", HiddenAttr.Temperament => "Temperament",
            _ => h.ToString()
        };

        public static bool IsPersonality(HiddenAttr h) => h >= HiddenAttr.Adaptability;

        public static readonly HiddenAttr[] All = (HiddenAttr[])Enum.GetValues(typeof(HiddenAttr));
    }

    /// <summary>Oyuncunun 13 gizli niteliği (1–99; 0 = henüz üretilmedi).</summary>
    public sealed class HiddenAttributes
    {
        private readonly int[] _v = new int[HiddenInfo.Count];

        public int this[HiddenAttr h]
        {
            get => _v[(int)h];
            set => _v[(int)h] = Attributes.Clamp(value);
        }

        /// <summary>FM ölçeği 1–20 (günlük / staff raporu için).</summary>
        public int Fm(HiddenAttr h) => Attributes.ToFm(_v[(int)h]);

        public bool IsEmpty { get { foreach (var v in _v) if (v > 0) return false; return true; } }

        public HiddenAttributes Clone()
        {
            var c = new HiddenAttributes();
            Array.Copy(_v, c._v, _v.Length);
            return c;
        }

        public int[] ToArray() => (int[])_v.Clone();

        public static HiddenAttributes FromArray(int[] values)
        {
            var h = new HiddenAttributes();
            int n = Math.Min(HiddenInfo.Count, values.Length);
            for (int i = 0; i < n; i++) h._v[i] = Attributes.Clamp(values[i]);
            return h;
        }
    }
}
