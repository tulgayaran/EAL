using System.Collections.Generic;
using System.Linq;
using System;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Oyuncu. Ham nitelikler + kimlik bilgileri. OVR/ana nitelikler <see cref="RatingCalculator"/> ile türetilir;
    /// OVR menajere gösterilmez, yalnızca arka planda kullanılır.
    /// </summary>
    public sealed class Player
    {
        public int Id { get; set; }                 // EA ID (regen'lerde 1.000.000+)
        public string Name { get; set; }
        public int Age { get; set; }
        public string Nation { get; set; }
        public Position Position { get; set; }
        public List<Position> AltPositions { get; } = new List<Position>();
        public Foot PreferredFoot { get; set; }
        public int WeakFoot { get; set; }           // 1–5
        public int SkillMoves { get; set; }         // 1–5
        public int HeightCm { get; set; }
        public int WeightKg { get; set; }
        public List<string> PlayStyles { get; } = new List<string>();
        public Attributes Attributes { get; set; } = new Attributes();

        /// <summary>Bağlı olduğu kulüp (null = serbest).</summary>
        public int? ClubId { get; set; }

        /// <summary>EA verisindeki OVR (kontrol için). Oyun içi OVR niteliklerden hesaplanır.</summary>
        public int SourceOvr { get; set; }

        /// <summary>
        /// Kişisel düzeltme: EA'nın şöhret bonusu vb. yüzünden hesaplanan OVR ile EA OVR arasındaki fark.
        /// Yükleme anında (EA − hesaplanan) olarak sabitlenir; sonra nitelikler değişse de aynı kalır,
        /// böylece başlangıçta OVR = EA OVR olur, gelişim/gerileme ise niteliklerden gelir.
        /// </summary>
        public int OvrAdjust { get; set; }

        /// <summary>Gizli potansiyel (veri setinde yok; oyun üretir, bkz. PotentialGenerator). null = henüz üretilmedi.</summary>
        public int? Potential { get; set; }

        // --- Sezon içi durum (iskelet: varsayılanlar; maç/antrenman motoru güncelleyecek) ---
        public int Condition { get; set; } = 100;        // % kondisyon
        public int Sharpness { get; set; } = 50;         // % maç formu
        public Morale Morale { get; set; } = Morale.Good;
        public Happiness PlayingTimeHappiness { get; set; } = Happiness.Satisfied;
        public int Apps { get; set; }
        public int SubApps { get; set; }
        public int Goals { get; set; }
        public int Assists { get; set; }
        public List<double> RecentRatings { get; } = new List<double>();   // son maçlar (en yeni sonda)
        public double AvgRating => RecentRatings.Count == 0 ? 0 : RecentRatings.Average();
        public bool Injured { get; set; }

        // --- Türetilmiş değerler (hesaplanır, saklanmaz) ---
        public bool IsGoalkeeper => Position == Position.GK;
        public int Ovr => RatingCalculator.Ovr(this, Position);
        public int OvrAt(Position p) => RatingCalculator.Ovr(this, p);
        public int Main(MainAttr m) => RatingCalculator.Main(Attributes, m);

        public bool CanPlay(Position p) => Position == p || AltPositions.Contains(p);

        /// <summary>Mevcut yetenek yıldızı (0.5–5, yarım adım). OVR gizli; menajer bunu görür.</summary>
        public double CurrentStars => StarRating.FromOvr(Ovr);
        /// <summary>Potansiyel yıldızı; potansiyel üretilmemişse mevcut.</summary>
        public double PotentialStars => StarRating.FromOvr(Math.Max(Ovr, Potential ?? Ovr));

        public override string ToString() => $"{Name} ({Position}, {Age}) OVR {Ovr}";
    }
}
