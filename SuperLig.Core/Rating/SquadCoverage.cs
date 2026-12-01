using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;

namespace SuperLig.Core.Rating
{
    /// <summary>
    /// Mevki kapsama planı (draft listesi, imza listesi, Squad › Coverage): sahadaki 14 rol için bir oyuncu kümesinde o rolü oynayabilenlerin SAYISI ve o yerdeki
    /// YILDIZ ORTALAMASI. Rol = sahadaki yerlerin tek temsilcisi (DCL/DC/DCR → DC, MCL/MC/MCR → MC, STL/STC/STR → ST…); yerdeki puan = yerin tercih mevkilerinden
    /// oyuncunun en yüksek mevki puanı (1–20; kanat bek yerinde kanat bek puanı — PositionFit.WingBackRating; kaleci ↔ saha 1). "Oynayabilir" = puan ≥ 15 (natural ve accomplished — oyuncunun listelenen mevkileri;
    /// filtredeki mevki seçimiyle aynı küme). Competent (12–14) oyuncular sayıya ve ortalamaya girmez; yalnız ipucunda "yedek" olarak anılır (Backups).
    /// Yıldız = oyuncunun o YERDEKİ yıldızı (PositionFit.StarsAtSlot: yerin ağırlıklarıyla OVR − aşinalık cezası → StarRating); plan sayılanların yıldız ortalamasını gösterir.
    /// BİLGİ: tam tanınmayan oyuncuda (Knowledge.CaRange bir aralık) yerdeki yıldız da aralıktır — bilinen CA aralığı, oyuncunun o yerdeki yıldızı ile ana mevki yıldızı arasındaki
    /// farkla kaydırılır (aralık genişliği korunur; gerçek CA sızmaz). Ortalama alt ve üst sınır ayrı tutulur: plan altta kesin kısmı sarı, aradaki belirsizliği beyaz çizer.
    /// </summary>
    public static class SquadCoverage
    {
        /// <summary>Oynayabilir eşiği (mevki puanı): accomplished ve üstü (≥ 15; natural dahil) — sayı ve yıldız ortalaması yalnız bunlarla.</summary>
        public const int MinRating = PositionFit.AccomplishedMin;
        /// <summary>Yedek eşiği: competent (12–14) — sayılmaz, ipucunda anılır.</summary>
        public const int BackupRating = PositionFit.CompetentMin;

        /// <summary>Plan rolleri: kod, temsil ettiği saha yeri, rolün MEVKİSİ (aşinalık ve yıldız bu mevkiden — yerin yedek tercihleri değil: STC yerine forvet "WL" yerinde de oynayabilir ama bu kanat aşinalığı değildir),
        /// plan satırı (0 forvet … 5 kaleci) ve sütunu (0 sol, 1 orta, 2 sağ). WBL/WBR: kanat bek puanı (PositionFit.WingBackRating).</summary>
        public sealed class Role { public string Code; public string Slot; public Position Pos; public int Row; public int Col; public string Title; public bool WingBack => Code == "WBL" || Code == "WBR"; }

        public static readonly Role[] Roles =
        {
            new Role { Code = "ST",  Slot = "STC",  Pos = Position.ST,  Row = 0, Col = 1, Title = "Striker" },
            new Role { Code = "AML", Slot = "WL",   Pos = Position.LW,  Row = 1, Col = 0, Title = "Winger (left)" },
            new Role { Code = "AMC", Slot = "AMC",  Pos = Position.CAM, Row = 1, Col = 1, Title = "Attacking mid" },
            new Role { Code = "AMR", Slot = "WR",   Pos = Position.RW,  Row = 1, Col = 2, Title = "Winger (right)" },
            new Role { Code = "ML",  Slot = "ML",   Pos = Position.LM,  Row = 2, Col = 0, Title = "Wide mid (left)" },
            new Role { Code = "MC",  Slot = "MC",   Pos = Position.CM,  Row = 2, Col = 1, Title = "Central mid" },
            new Role { Code = "MR",  Slot = "MR",   Pos = Position.RM,  Row = 2, Col = 2, Title = "Wide mid (right)" },
            new Role { Code = "WBL", Slot = "WBL",  Pos = Position.LB,  Row = 3, Col = 0, Title = "Wing-back (left)" },
            new Role { Code = "DM",  Slot = "DMC",  Pos = Position.CDM, Row = 3, Col = 1, Title = "Defensive mid" },
            new Role { Code = "WBR", Slot = "WBR",  Pos = Position.RB,  Row = 3, Col = 2, Title = "Wing-back (right)" },
            new Role { Code = "DL",  Slot = "DL",   Pos = Position.LB,  Row = 4, Col = 0, Title = "Full-back (left)" },
            new Role { Code = "DC",  Slot = "DC",   Pos = Position.CB,  Row = 4, Col = 1, Title = "Centre-back" },
            new Role { Code = "DR",  Slot = "DR",   Pos = Position.RB,  Row = 4, Col = 2, Title = "Full-back (right)" },
            new Role { Code = "GK",  Slot = "GK",   Pos = Position.GK,  Row = 5, Col = 1, Title = "Goalkeeper" },
        };

        /// <summary>Bir rolün sonucu: oynayabilen sayısı, o yerdeki yıldız ortalamasının alt ve üst sınırı (bilinen aralıklarla; tam tanınanlarda eşit; kimse yoksa 0),
        /// kademe dağılımı ve oyuncular (yıldıza göre azalan).</summary>
        public sealed class Entry
        {
            public Role Role; public int Count; public double Stars, StarsHigh; public int Natural, Accomplished, Competent;
            public List<(Player player, int rating, double stars, double starsHigh)> Players = new List<(Player, int, double, double)>();
            /// <summary>Competent (12–14) oyuncular: sayıya ve ortalamaya girmez, yıldıza göre azalan.</summary>
            public List<(Player player, int rating, double stars, double starsHigh)> Backups = new List<(Player, int, double, double)>();
            /// <summary>Gösterim için yarım yıldıza yuvarlanmış ortalama (alt / üst).</summary>
            public double StarsHalf => Math.Round(Stars * 2) / 2;
            public double StarsHighHalf => Math.Round(StarsHigh * 2) / 2;
            public bool Uncertain => StarsHighHalf > StarsHalf + 1e-9;
        }

        /// <summary>Oyuncunun roldeki MEVKİ puanı (1–20): rolün mevkisinin aşinalığı (oyuncu sayfasındaki krokiyle aynı sayı; ST = ST / CF'nin yükseği); WBL/WBR kanat bek puanı (PositionFit.WingBackRating); kaleci ↔ saha 1.</summary>
        public static int RoleRating(Player p, Role r)
        {
            if (p == null || r == null) return 1;
            if (r.Pos == Position.GK) return p.IsGoalkeeper ? Math.Max(1, p.PosRating(Position.GK)) : 1;
            if (p.IsGoalkeeper) return 1;
            if (r.WingBack) return PositionFit.WingBackRating(p, r.Code == "WBR");
            int v = p.PosRating(r.Pos); if (r.Pos == Position.ST) v = Math.Max(v, p.PosRating(Position.CF));
            return Math.Max(1, Math.Min(20, v));
        }

        /// <summary>Oyuncunun roldeki yıldızı (gerçek): rolün mevkisiyle (PositionFit.StarsAt: mevkinin ağırlıklarıyla OVR − aşinalık cezası); WB kanat bek puanıyla; ST = ST / CF'nin yükseği.</summary>
        public static double RoleStars(Player p, Role r)
        {
            if (p == null || r == null) return StarRating.Min;
            if (r.WingBack) return PositionFit.WingBackStars(p, r.Code == "WBR");
            double s = PositionFit.StarsAt(p, r.Pos); if (r.Pos == Position.ST) s = Math.Max(s, PositionFit.StarsAt(p, Position.CF));
            return s;
        }

        /// <summary>Oyuncunun roldeki yıldız aralığı, bakanın bilgisine göre (StarsRange).</summary>
        public static (double low, double high) RoleStarsRange(World world, Club viewer, Player p, Role r) => StarsRange(world, viewer, p, RoleStars(p, r));

        /// <summary>Herhangi bir mevki / yer yıldızının bakana göre aralığı: bilinen CA aralığı + (gerçek o yıldız − gerçek ana mevki yıldızı); tam tanınanda (ya da world/viewer yoksa) tek değer. Oyuncu sayfasının mevki krokisi de bunu kullanır.</summary>
        public static (double low, double high) StarsRange(World world, Club viewer, Player p, double exactStars)
        {
            if (world == null || viewer == null || p == null) return (exactStars, exactStars);
            var (lo, hi) = Knowledge.CaRange(world, viewer, p);
            if (hi <= lo + 1e-9) return (exactStars, exactStars);
            double delta = exactStars - p.CurrentStars;
            double a = Math.Max(StarRating.Min, Math.Min(5.0, lo + delta)), b = Math.Max(StarRating.Min, Math.Min(5.0, hi + delta));
            return (Math.Round(a * 2) / 2, Math.Round(b * 2) / 2);
        }

        /// <summary>Kendi kadrosu (tam bilgi).</summary>
        public static List<Entry> Compute(IEnumerable<Player> players) => Compute(players, null, null);

        /// <summary>Bakanın bilgisiyle (draft / imza listesi: tanınmayan oyuncuların yıldızı aralık).</summary>
        public static List<Entry> Compute(IEnumerable<Player> players, World world, Club viewer)
        {
            var list = players.Where(p => p != null).ToList(); var result = new List<Entry>();
            foreach (var r in Roles)
            {
                var e = new Entry { Role = r };
                foreach (var p in list)
                {
                    int rt = RoleRating(p, r); if (rt < BackupRating) continue;
                    var (lo, hi) = RoleStarsRange(world, viewer, p, r);
                    if (rt < MinRating) { e.Backups.Add((p, rt, lo, hi)); e.Competent++; continue; }   // competent: sayılmaz
                    e.Players.Add((p, rt, lo, hi));
                    if (PositionFit.Of(rt) == Familiarity.Natural) e.Natural++; else e.Accomplished++;
                }
                e.Players.Sort((a, b) => b.stars != a.stars ? b.stars.CompareTo(a.stars) : b.rating.CompareTo(a.rating));
                e.Backups.Sort((a, b) => b.stars != a.stars ? b.stars.CompareTo(a.stars) : b.rating.CompareTo(a.rating));
                e.Count = e.Players.Count;
                e.Stars = e.Count == 0 ? 0 : e.Players.Average(x => x.stars);
                e.StarsHigh = e.Count == 0 ? 0 : e.Players.Average(x => x.starsHigh);
                result.Add(e);
            }
            return result;
        }
    }
}
