using System.Collections.Generic;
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

        /// <summary>Gizli potansiyel (veri setinde yok; oyun üretir). null = henüz üretilmedi.</summary>
        public int? Potential { get; set; }

        // --- Türetilmiş değerler (hesaplanır, saklanmaz) ---
        public bool IsGoalkeeper => Position == Position.GK;
        public int Ovr => RatingCalculator.Ovr(this, Position);
        public int OvrAt(Position p) => RatingCalculator.Ovr(this, p);
        public int Main(MainAttr m) => RatingCalculator.Main(Attributes, m);

        public bool CanPlay(Position p) => Position == p || AltPositions.Contains(p);

        public override string ToString() => $"{Name} ({Position}, {Age}) OVR {Ovr}";
    }
}
