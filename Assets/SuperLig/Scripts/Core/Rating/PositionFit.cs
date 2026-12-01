using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;

namespace SuperLig.Core.Rating
{
    /// <summary>Mevki aşinalığının altı kademesi (FM27): puan 18–20 natural · 15–17 accomplished · 12–14 competent · 9–11 unconvincing · 5–8 awkward · 1–4 ineffectual (krokide koyu nokta).</summary>
    public enum Familiarity { Natural, Accomplished, Competent, Unconvincing, Awkward, Ineffectual }

    /// <summary>
    /// Oyuncunun bir MEVKİDEKİ gücü: OvrAt(mevki) — mevkinin ağırlıklarıyla hesaplanan OVR, natural olmadığı mevkide doğal tavanla (NaturalCeiling) sınırlı — eksi aşinalık cezası. Ceza = yuvarla((20 − mevki puanı) × 0,8):
    /// natural 20 → 0, accomplished 17 → 2, competent 12 → 6, unconvincing 10 → 8, awkward 7 → 10, ineffectual 2 → 14; kaleci ↔ saha oyuncusu ayrımı zaten OVR'da −25.
    /// Kademe eşikleri FM27'ninkidir (NaturalMin 18 · AccomplishedMin 15 · CompetentMin 12 · UnconvincingMin 9 · AwkwardMin 5); ekran, Quick Pick ve maç motoru aynı kademeyi kullanır.
    /// Komşuluk (mevki puanı üretiminde ve komşu tanımında): CB–RB/LB/CDM, RB–LB (karşı bek), RB–RM, LB–LM, CDM–CM, CM–CAM/RM/LM, CAM–RW/LW/ST/CF, RM–RW, LM–LW,
    /// RM–LM, RW–LW, RW/LW–ST/CF, CF–ST. Sahadaki bir YER (Lineup.PitchSlot) için oyuncunun yerin tercih mevkilerinden en iyisi alınır (oyuncu yerde en iyi bildiği
    /// rolü oynar). Yıldız = StarRating(OVR); Tactics bu yıldızı gösterir, Quick Pick buna göre dizer.
    /// Kanat bek (WB L/R, DM satırının kenarları): oyunun 12 mevkisinden biri değildir; puanı FM27'nin WBL / WBR puanıdır (Player.WingBackL / WingBackR; oyun dosyasının
    /// Positions_FM sütunundaki WBL / WBR girdileri). Verisinde kanat bek puanı olmayan oyuncuda (üretilmiş oyuncu, sürüm 121 ve öncesi kayıt: alan 0) puan TÜRETİLİR —
    /// yuvarla(0,6 × bek puanı + 0,4 × aynı kanattaki orta saha puanı). WB yerindeki OVR = bek ağırlıklarıyla OVR − kanat bek puanının cezası; WBL/WBR yerleri yalnızca
    /// bununla değerlenir (oyuncu sayfası krokisi, Tactics yıldızı, Quick Pick aynı sayıyı görür).
    /// </summary>
    public static class PositionFit
    {
        public const double PenaltyPerPoint = 0.8;

        private static readonly (Position a, Position b)[] Neighbours =
        {
            (Position.CB, Position.RB), (Position.CB, Position.LB), (Position.CB, Position.CDM), (Position.RB, Position.LB),
            (Position.RB, Position.RM), (Position.LB, Position.LM), (Position.CDM, Position.CM),
            (Position.CM, Position.CAM), (Position.CM, Position.RM), (Position.CM, Position.LM),
            (Position.CAM, Position.RW), (Position.CAM, Position.LW), (Position.CAM, Position.ST), (Position.CAM, Position.CF),
            (Position.RM, Position.RW), (Position.LM, Position.LW), (Position.RM, Position.LM), (Position.RW, Position.LW),
            (Position.RW, Position.ST), (Position.LW, Position.ST), (Position.RW, Position.CF), (Position.LW, Position.CF), (Position.CF, Position.ST),
        };

        public static bool AreNeighbours(Position x, Position y) => x == y || Neighbours.Any(n => (n.a == x && n.b == y) || (n.a == y && n.b == x));

        /// <summary>Mevki haritası komşuluğu (oyuncu sayfasındaki saha krokisi: ST · AM L/C/R · M L/C/R · DM · D L/C/R): yalnız YAN YANA ve ALT ALTA hücreler + aynalar (iki kanat).
        /// Ek mevkiler bu komşulukla büyür ki oynanan mevkiler krokide BİTİŞİK bir bölge olsun — çapraz atlama yok (RW'den ST'ye CAM üzerinden, RB'den CDM'ye CB üzerinden); bkz. PositionRatingGen.</summary>
        private static readonly (Position a, Position b)[] MapNeighbours =
        {
            (Position.ST, Position.CAM),
            (Position.CAM, Position.LW), (Position.CAM, Position.RW), (Position.CAM, Position.CM),
            (Position.LW, Position.LM), (Position.RW, Position.RM),
            (Position.LM, Position.CM), (Position.CM, Position.RM), (Position.CM, Position.CDM),
            (Position.LM, Position.LB), (Position.RM, Position.RB),   // kanat bek (WB) mevki sözlüğünde değildir: M (L) ↔ D (L) bitişik sayılır
            (Position.CDM, Position.CB), (Position.CB, Position.LB), (Position.CB, Position.RB),
            (Position.LB, Position.RB), (Position.LM, Position.RM), (Position.LW, Position.RW),   // aynalar: iki kanadı da oynar
        };
        private static Position MapPos(Position x) => x == Position.CF ? Position.ST : x;
        public static bool AreMapNeighbours(Position x, Position y) { x = MapPos(x); y = MapPos(y); return x == y || MapNeighbours.Any(n => (n.a == x && n.b == y) || (n.a == y && n.b == x)); }
        public static IEnumerable<Position> MapNeighboursOf(Position x) { x = MapPos(x); foreach (var n in MapNeighbours) { if (n.a == x) yield return n.b; else if (n.b == x) yield return n.a; } }

        /// <summary>Oyuncunun mevkiye aşinalığı (mevki puanından; kaleci ↔ saha her zaman ineffectual).</summary>
        public static Familiarity FamiliarityAt(Player p, Position pos)
        {
            if ((pos == Position.GK) != p.IsGoalkeeper) return Familiarity.Ineffectual;
            return Of(p.PosRating(pos));
        }

        /// <summary>FM27'nin kademe eşikleri (mevki puanı 1–20). Oyun dosyası FM'in natural puanlarını (18–20) 20 yazar; 18 ve 19 oyun içinde yalnız türetilen kanat bek puanında çıkar.</summary>
        public const int NaturalMin = 18, AccomplishedMin = 15, CompetentMin = 12, UnconvincingMin = 9, AwkwardMin = 5;
        public static Familiarity Of(int rating) => rating >= NaturalMin ? Familiarity.Natural : rating >= AccomplishedMin ? Familiarity.Accomplished : rating >= CompetentMin ? Familiarity.Competent
            : rating >= UnconvincingMin ? Familiarity.Unconvincing : rating >= AwkwardMin ? Familiarity.Awkward : Familiarity.Ineffectual;

        /// <summary>Mevki puanından ceza (OVR puanı).</summary>
        public static int Penalty(int rating) => (int)Math.Round((20 - Math.Max(1, Math.Min(20, rating))) * PenaltyPerPoint);
        public static int Penalty(Player p, Position pos) => (pos == Position.GK) != p.IsGoalkeeper ? Penalty(1) : Penalty(p.PosRating(pos));

        private static readonly Position[] AllPositions = (Position[])Enum.GetValues(typeof(Position));

        /// <summary>Doğal tavan: oyuncunun natural olduğu mevkilerdeki en yüksek ham OVR (en az ana mevkisininki). Natural olmadığı hiçbir yerde ham OVR bunun üstüne çıkamaz:
        /// ağırlık tabloları mevkiden mevkiye farklı olduğundan hücumcu bir bek sağ orta sahanın ağırlıklarıyla kendi mevkisinden yüksek çıkıyordu (Hakimi: D (R) natural 4★, M (R)
        /// accomplished 4½★) — oyuncu bilmediği yerde bildiği yerden iyi olamaz (FM: yetenek tek sayıdır, aşinalık yalnız düşürür). Tavan ceza öncesi uygulanır; natural mevkiler arasında
        /// fark kalır (stoper ve bek ikisi de natural ise ikisinin OVR'ı ayrı ayrı hesaplanır), natural olmayan mevkide yıldız en çok ana mevkininki kadardır, eksi ceza.</summary>
        public static int NaturalCeiling(Player p)
        {
            int best = p.Ovr;
            foreach (var pos in AllPositions)
                if (pos != p.Position && (pos == Position.GK) == p.IsGoalkeeper && p.PosRating(pos) >= NaturalMin) { int o = p.OvrAt(pos); if (o > best) best = o; }
            return best;
        }

        /// <summary>Mevkideki OVR (doğal tavan ve aşinalık cezasıyla) + form yıldızının kayması (Player.FormOvr): yerdeki yıldız, kadro seçimi ve yapay zekânın değişiklik kararı formu görür.</summary>
        public static int OvrAt(Player p, Position pos)
        {
            int ovr = p.OvrAt(pos);
            if (FamiliarityAt(p, pos) != Familiarity.Natural) ovr = Math.Min(ovr, NaturalCeiling(p));
            return Attributes.Clamp(ovr - Penalty(p, pos) + p.FormOvr);
        }

        /// <summary>Mevkideki yıldız (1–5, yarım adım).</summary>
        public static double StarsAt(Player p, Position pos) => StarRating.FromOvr(OvrAt(p, pos));

        // ---- Kanat bek (WB L/R): oyunun 12 mevkisinden biri değil; puanı FM27'den (Player.WingBackR / WingBackL), verisi olmayan oyuncuda türetilir ----
        public static int WingBackRating(Player p, bool right)
        {
            if (p.IsGoalkeeper) return 1;
            int stored = right ? p.WingBackR : p.WingBackL;
            return stored > 0 ? Math.Min(20, stored) : DerivedWingBackRating(p, right);
        }

        /// <summary>Türetilen kanat bek puanı: yuvarla(0,6 × bek puanı + 0,4 × aynı kanattaki orta saha puanı). Verisinde kanat bek puanı olmayan oyuncuda puanın kendisidir; verisi olan oyuncuda
        /// yalnız bek ya da kanat orta saha mevkisi öğrenilince alt sınır olarak kullanılır (Sim.IndividualTraining).</summary>
        public static int DerivedWingBackRating(Player p, bool right)
        {
            if (p.IsGoalkeeper) return 1;
            int fb = p.PosRating(right ? Position.RB : Position.LB), wm = p.PosRating(right ? Position.RM : Position.LM);
            return Math.Max(1, Math.Min(20, (int)Math.Round(0.6 * fb + 0.4 * wm)));
        }

        /// <summary>Kanat bek yerindeki OVR: bek ağırlıklarıyla OVR (kanat bek puanı natural değilse doğal tavanla sınırlı) − kanat bek puanının cezası.</summary>
        public static int WingBackOvr(Player p, bool right)
        {
            int rt = WingBackRating(p, right), ovr = p.OvrAt(right ? Position.RB : Position.LB);
            if (rt < NaturalMin || p.IsGoalkeeper) ovr = Math.Min(ovr, NaturalCeiling(p));
            return Attributes.Clamp(ovr - Penalty(rt) + p.FormOvr);
        }
        public static double WingBackStars(Player p, bool right) => StarRating.FromOvr(WingBackOvr(p, right));

        public static bool IsWingBackSlot(string slotCode) => slotCode == "WBR" || slotCode == "WBL";

        /// <summary>Sahadaki yerin mevkisi ve oyuncunun o mevkideki OVR'ı (aşinalık cezasıyla). Yer = tek mevki: DC/DCL/DCR = CB, DL = LB, DR = RB, ML = LM, MR = RM, DM = CDM, MC = CM, AMC = CAM, WL = LW, WR = RW,
        /// ST yerleri = ST ya da CF'nin yükseği; WBL/WBR kanat bek puanı. Eskiden yerin tercih listesinden en iyi mevki alınıyordu (DCL: CB, LB, CDM) — bek stoper yerine konunca
        /// bek puanıyla 4★ görünüyor ve motor onu natural sayıyordu; oyuncu sayfasındaki kroki ise CB'de awkward 1,5★ diyordu. Artık taktik sahası, kroki, mini harita ve motor aynı sayıyı kullanır.</summary>
        public static (Position pos, int ovr) BestAtSlot(Player p, PitchSlot slot)
        {
            if (IsWingBackSlot(slot.Code)) { bool right = slot.Code == "WBR"; return (right ? Position.RB : Position.LB, WingBackOvr(p, right)); }
            Position pos = slot.Prefs[0]; int ovr = OvrAt(p, pos);
            if (pos == Position.ST) { int cf = OvrAt(p, Position.CF); if (cf > ovr) { ovr = cf; pos = Position.CF; } }   // forvet yeri: ST ya da CF — hangisi yüksekse
            return (pos, ovr);
        }

        /// <summary>Yerdeki aşinalık: WBL/WBR için kanat bek puanının kademesi, diğer yerlerde en iyi mevkinin aşinalığı.</summary>
        public static Familiarity FamiliarityAtSlot(Player p, PitchSlot slot)
        {
            if (IsWingBackSlot(slot.Code)) return p.IsGoalkeeper ? Familiarity.Ineffectual : Of(WingBackRating(p, slot.Code == "WBR"));
            return FamiliarityAt(p, BestAtSlot(p, slot).pos);
        }
        public static Familiarity FamiliarityAtSlot(Player p, string slotCode) { var slot = Lineup.Slot(slotCode); return slot == null ? FamiliarityAt(p, p.Position) : FamiliarityAtSlot(p, slot); }

        public static (Position pos, int ovr) BestAtSlot(Player p, string slotCode)
        {
            var slot = Lineup.Slot(slotCode);
            return slot == null ? (p.Position, Attributes.Clamp(p.Ovr + p.FormOvr)) : BestAtSlot(p, slot);
        }

        /// <summary>Yerdeki yıldız.</summary>
        public static double StarsAtSlot(Player p, string slotCode) => StarRating.FromOvr(BestAtSlot(p, slotCode).ovr);

        public static string Label(Familiarity f) => f switch { Familiarity.Natural => "Natural", Familiarity.Accomplished => "Accomplished", Familiarity.Competent => "Competent", Familiarity.Unconvincing => "Unconvincing", Familiarity.Awkward => "Awkward", _ => "Ineffectual" };
    }
}
