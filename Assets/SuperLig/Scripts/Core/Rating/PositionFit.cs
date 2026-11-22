using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;

namespace SuperLig.Core.Rating
{
    /// <summary>Mevki aşinalığı (FM kademeleri): natural 20 · accomplished 15–19 · competent 10–14 · unconvincing 5–9 · awkward 1–4.</summary>
    public enum Familiarity { Natural, Accomplished, Competent, Unconvincing, Awkward }

    /// <summary>
    /// Oyuncunun bir MEVKİDEKİ gücü: OvrAt(mevki) — mevkinin ağırlıklarıyla hesaplanan OVR, natural olmadığı mevkide doğal tavanla (NaturalCeiling) sınırlı — eksi aşinalık cezası. Ceza = yuvarla((20 − mevki puanı) × 0,8):
    /// natural 20 → 0, accomplished 17 → 2, competent 12 → 6, unconvincing 7 → 10, awkward 2 → 14; kaleci ↔ saha oyuncusu ayrımı zaten OVR'da −25.
    /// Komşuluk (mevki puanı üretiminde ve komşu tanımında): CB–RB/LB/CDM, RB–LB (karşı bek), RB–RM, LB–LM, CDM–CM, CM–CAM/RM/LM, CAM–RW/LW/ST/CF, RM–RW, LM–LW,
    /// RM–LM, RW–LW, RW/LW–ST/CF, CF–ST. Sahadaki bir YER (Lineup.PitchSlot) için oyuncunun yerin tercih mevkilerinden en iyisi alınır (oyuncu yerde en iyi bildiği
    /// rolü oynar). Yıldız = StarRating(OVR); Tactics bu yıldızı gösterir, Quick Pick buna göre dizer.
    /// Kanat bek (WB L/R, DM satırının kenarları): veri setinde ayrı mevki yok, TÜRETİLİR — puan = yuvarla(0,6 × bek puanı + 0,4 × aynı kanattaki orta saha puanı):
    /// D (R) + M (R) natural → WB (R) natural 20; salt bek → competent 13; salt kanat orta saha → unconvincing 9; ikisi de yoksa awkward. WB yerindeki OVR = bek
    /// ağırlıklarıyla OVR − bu türetilmiş puanın cezası; WBL/WBR yerleri yalnızca bununla değerlenir (oyuncu sayfası krokisi, Tactics yıldızı, Quick Pick aynı sayıyı görür).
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
            (Position.LM, Position.LB), (Position.RM, Position.RB),   // kanat bek hücresi (WB) türetilmiştir: M (L) ↔ D (L) bitişik sayılır
            (Position.CDM, Position.CB), (Position.CB, Position.LB), (Position.CB, Position.RB),
            (Position.LB, Position.RB), (Position.LM, Position.RM), (Position.LW, Position.RW),   // aynalar: iki kanadı da oynar
        };
        private static Position MapPos(Position x) => x == Position.CF ? Position.ST : x;
        public static bool AreMapNeighbours(Position x, Position y) { x = MapPos(x); y = MapPos(y); return x == y || MapNeighbours.Any(n => (n.a == x && n.b == y) || (n.a == y && n.b == x)); }
        public static IEnumerable<Position> MapNeighboursOf(Position x) { x = MapPos(x); foreach (var n in MapNeighbours) { if (n.a == x) yield return n.b; else if (n.b == x) yield return n.a; } }

        /// <summary>Oyuncunun mevkiye aşinalığı (mevki puanından; kaleci ↔ saha her zaman awkward).</summary>
        public static Familiarity FamiliarityAt(Player p, Position pos)
        {
            if ((pos == Position.GK) != p.IsGoalkeeper) return Familiarity.Awkward;
            return Of(p.PosRating(pos));
        }

        public static Familiarity Of(int rating) => rating >= 20 ? Familiarity.Natural : rating >= 15 ? Familiarity.Accomplished : rating >= 10 ? Familiarity.Competent : rating >= 5 ? Familiarity.Unconvincing : Familiarity.Awkward;

        /// <summary>Mevki puanından ceza (OVR puanı).</summary>
        public static int Penalty(int rating) => (int)Math.Round((20 - Math.Max(1, Math.Min(20, rating))) * PenaltyPerPoint);
        public static int Penalty(Player p, Position pos) => (pos == Position.GK) != p.IsGoalkeeper ? Penalty(1) : Penalty(p.PosRating(pos));

        private static readonly Position[] AllPositions = (Position[])Enum.GetValues(typeof(Position));

        /// <summary>Doğal tavan: oyuncunun natural (20) olduğu mevkilerdeki en yüksek ham OVR (en az ana mevkisininki). Natural olmadığı hiçbir yerde ham OVR bunun üstüne çıkamaz:
        /// ağırlık tabloları mevkiden mevkiye farklı olduğundan hücumcu bir bek sağ orta sahanın ağırlıklarıyla kendi mevkisinden yüksek çıkıyordu (Hakimi: D (R) natural 4★, M (R)
        /// accomplished 4½★) — oyuncu bilmediği yerde bildiği yerden iyi olamaz (FM: yetenek tek sayıdır, aşinalık yalnız düşürür). Tavan ceza öncesi uygulanır; natural mevkiler arasında
        /// fark kalır (stoper ve bek ikisi de natural ise ikisinin OVR'ı ayrı ayrı hesaplanır), natural olmayan mevkide yıldız en çok ana mevkininki kadardır, eksi ceza.</summary>
        public static int NaturalCeiling(Player p)
        {
            int best = p.Ovr;
            foreach (var pos in AllPositions)
                if (pos != p.Position && (pos == Position.GK) == p.IsGoalkeeper && p.PosRating(pos) >= 20) { int o = p.OvrAt(pos); if (o > best) best = o; }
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

        // ---- Kanat bek (WB L/R): ayrı mevki değil, türetilmiş — puan = 0,6 × bek + 0,4 × kanat orta saha (D (R) + M (R) natural → WB (R) natural; salt bek → competent 13; salt kanat → unconvincing 9) ----
        public static int WingBackRating(Player p, bool right)
        {
            if (p.IsGoalkeeper) return 1;
            int fb = p.PosRating(right ? Position.RB : Position.LB), wm = p.PosRating(right ? Position.RM : Position.LM);
            return Math.Max(1, Math.Min(20, (int)Math.Round(0.6 * fb + 0.4 * wm)));
        }

        /// <summary>Kanat bek yerindeki OVR: bek ağırlıklarıyla OVR (türetilmiş puan natural değilse doğal tavanla sınırlı) − türetilmiş puanın cezası.</summary>
        public static int WingBackOvr(Player p, bool right)
        {
            int rt = WingBackRating(p, right), ovr = p.OvrAt(right ? Position.RB : Position.LB);
            if (rt < 20 || p.IsGoalkeeper) ovr = Math.Min(ovr, NaturalCeiling(p));
            return Attributes.Clamp(ovr - Penalty(rt) + p.FormOvr);
        }
        public static double WingBackStars(Player p, bool right) => StarRating.FromOvr(WingBackOvr(p, right));

        public static bool IsWingBackSlot(string slotCode) => slotCode == "WBR" || slotCode == "WBL";

        /// <summary>Sahadaki yerin mevkisi ve oyuncunun o mevkideki OVR'ı (aşinalık cezasıyla). Yer = tek mevki: DC/DCL/DCR = CB, DL = LB, DR = RB, ML = LM, MR = RM, DM = CDM, MC = CM, AMC = CAM, WL = LW, WR = RW,
        /// ST yerleri = ST ya da CF'nin yükseği; WBL/WBR türetilmiş kanat bek puanı. Eskiden yerin tercih listesinden en iyi mevki alınıyordu (DCL: CB, LB, CDM) — bek stoper yerine konunca
        /// bek puanıyla 4★ görünüyor ve motor onu natural sayıyordu; oyuncu sayfasındaki kroki ise CB'de awkward 1,5★ diyordu. Artık taktik sahası, kroki, mini harita ve motor aynı sayıyı kullanır.</summary>
        public static (Position pos, int ovr) BestAtSlot(Player p, PitchSlot slot)
        {
            if (IsWingBackSlot(slot.Code)) { bool right = slot.Code == "WBR"; return (right ? Position.RB : Position.LB, WingBackOvr(p, right)); }
            Position pos = slot.Prefs[0]; int ovr = OvrAt(p, pos);
            if (pos == Position.ST) { int cf = OvrAt(p, Position.CF); if (cf > ovr) { ovr = cf; pos = Position.CF; } }   // forvet yeri: ST ya da CF — hangisi yüksekse
            return (pos, ovr);
        }

        /// <summary>Yerdeki aşinalık: WBL/WBR için türetilmiş kanat bek puanının kademesi, diğer yerlerde en iyi mevkinin aşinalığı.</summary>
        public static Familiarity FamiliarityAtSlot(Player p, PitchSlot slot)
        {
            if (IsWingBackSlot(slot.Code)) return p.IsGoalkeeper ? Familiarity.Awkward : Of(WingBackRating(p, slot.Code == "WBR"));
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

        public static string Label(Familiarity f) => f switch { Familiarity.Natural => "Natural", Familiarity.Accomplished => "Accomplished", Familiarity.Competent => "Competent", Familiarity.Unconvincing => "Unconvincing", _ => "Awkward" };
    }
}
