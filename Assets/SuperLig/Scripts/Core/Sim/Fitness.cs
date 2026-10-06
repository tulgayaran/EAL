namespace SuperLig.Core.Sim
{
    /// <summary>Kondisyon ve maç formu için ekran sözleri (FM gibi; yüzde oyuncu sayfasında gösterilmez, yalnızca listelerdeki ipucunda).
    /// Kondisyon: ≥ 90 Peak condition · ≥ 75 Fresh · ≥ 60 A little tired · ≥ 40 Tired · altı Exhausted.
    /// Maç formu: ≥ 90 Match sharp · ≥ 75 Ready · ≥ 60 Needs match practice · ≥ 40 Lacking match fitness · altı Missing match fitness.</summary>
    public static class Fitness
    {
        public static string ConditionText(int v) => v >= 90 ? "Peak condition" : v >= 75 ? "Fresh" : v >= 60 ? "A little tired" : v >= 40 ? "Tired" : "Exhausted";
        public static string SharpnessText(int v) => v >= 90 ? "Match sharp" : v >= 75 ? "Ready" : v >= 60 ? "Needs match practice" : v >= 40 ? "Lacking match fitness" : "Missing match fitness";

        /// <summary>Oyuncu sayfası FITNESS başlığı (sakat değilse): maç formu 60 altı → Lacking match fitness · kondisyon 60 altı → Needs a rest · yoksa Fully fit.</summary>
        public static string Headline(int condition, int sharpness) => sharpness < 60 ? "Lacking match fitness" : condition < 60 ? "Needs a rest" : "Fully fit";
    }
}
