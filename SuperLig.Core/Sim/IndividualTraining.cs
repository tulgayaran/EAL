using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// Bireysel antrenman (TRAINING › Individual): şimdilik tek odak — YENİ MEVKİ öğrenmek. Menajer oyuncuya bir hedef mevki seçer (kaleci hariç; kaleci de
    /// saha oyuncusu olamaz); oyuncu maç olmayan her gün ilerler, 100'e ulaşınca mevki ikincil mevkilerine (AltPositions) eklenir ve gelen kutusuna mesaj düşer.
    /// Günlük hız: taban 1,0 × Versatility'ye göre 0,6–1,4 (gizli nitelik 1–20), 30 yaş ve üstü ×0,7, 21 yaş ve altı ×1,15 → ortalama oyuncu ~100 gün, çok
    /// yönlü genç ~60 gün, yaşlı ve tek tip ~220 gün. Rol antrenmanı ve nitelik odağı roller gelince eklenecektir.
    /// </summary>
    public static class IndividualTraining
    {
        public const double BaseRate = 1.0;

        /// <summary>Oyuncunun öğrenebileceği mevkiler: kendi ve ikincil mevkileri dışındaki saha mevkileri (kaleciler hiçbir şey öğrenmez, saha oyuncusu kaleci olmaz).</summary>
        public static IEnumerable<Position> Options(Player p)
        {
            if (p.Position == Position.GK) yield break;
            foreach (Position pos in Enum.GetValues(typeof(Position)))
                if (pos != Position.GK && pos != Position.CF && !p.CanPlay(pos)) yield return pos;   // CF, FM yazımında ST ile aynı ("ST (C)"): ayrı hedef değil
        }

        public static bool CanLearn(Player p, Position target) => Options(p).Contains(target);

        /// <summary>Günlük ilerleme (maç olmayan gün).</summary>
        public static double DailyRate(Player p)
        {
            int v = p.Hidden[HiddenAttr.Versatility] == 0 ? 10 : p.Hidden.Fm(HiddenAttr.Versatility);
            double r = BaseRate * (0.6 + Math.Max(1, Math.Min(20, v)) / 20.0 * 0.8);
            if (p.Age >= 30) r *= 0.7; else if (p.Age <= 21) r *= 1.15;
            return r;
        }

        public static int DaysLeft(Player p) => p.LearningPosition == null ? 0 : (int)Math.Ceiling((100 - p.LearningProgress) / DailyRate(p));

        /// <summary>Biten günün ilerlemesi; mevki tamamlandıysa true (AltPositions'a eklenir, odak temizlenir).</summary>
        public static bool DayTick(Player p, bool matchDay)
        {
            if (p.LearningPosition == null || matchDay) return false;
            p.LearningProgress = Math.Min(100, p.LearningProgress + DailyRate(p));
            if (p.LearningProgress < 100) return false;
            var pos = p.LearningPosition.Value;
            if (!p.CanPlay(pos)) p.AltPositions.Add(pos);
            p.LearningPosition = null; p.LearningProgress = 0;
            return true;
        }

        public static string Label(Position pos) => PositionFormat.Fm(pos, Array.Empty<Position>());
    }
}
