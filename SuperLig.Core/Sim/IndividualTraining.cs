using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// Bireysel antrenman (TRAINING › Individual): iki sütun — YENİ MEVKİ ve EK ODAK (bir nitelik). İkisi birlikte de seçilebilir; ikisi de doluysa
    /// oyuncunun bireysel süresi bölünür, her biri ×0,75 hızla ilerler. Maç günü ikisi de durur.
    ///
    /// SONUÇ KURAYLA (karar; Succeeds): çalışma bitince (çubuk dolunca) sonuç GameConfig.IndSuccess olasılığıyla gelir — Professionalism 1'de alt uç, 20'de üst uç (%70–80). Tutmazsa oyuncu o çalışmadan
    /// bir şey kazanmaz, çubuk baştan başlar ve çalışma sürer; menajere iki durumda da mesaj gider. Kura: dünya seed'i + oyuncu + gün (her makinede aynı).
    ///
    /// Yeni mevki: kaleci hariç (kaleci de saha oyuncusu olamaz); 100'e ulaşınca sonuç kurası — tutarsa mevki AltPositions'a eklenir, odak temizlenir, gelen kutusuna mesaj düşer.
    /// Günlük hız: taban 1,0 × Versatility'ye göre 0,6–1,4, 30+ yaş ×0,7, ≤21 yaş ×1,15 → ortalama ~100 gün, çok yönlü genç ~60 gün, yaşlı ve tek tip ~220 gün.
    ///
    /// Ek odak (nitelik): oyuncu maç olmayan her gün puan toplar; hedef niteliğin bir sonraki EKRAN basamağıdır (1–20 = tavan(iç/5)): kalan iç puan (1–5) başına 100 puan. Çalışma dolunca sonuç kurası —
    /// tutarsa nitelik basamağı atlar (kalan iç puanların hepsi birden verilir), tutmazsa değişmez. Arada nitelik oynamaz. Günlük hız: taban 5 (→ 20 gün/iç puan, ~100 gün/ekran basamağı) × yaş (≤21 ×1,5 · 22–25 ×1,2 · 26–29 ×1,0 · 30–32 ×0,6 ·
    /// 33+ ×0,35) × Professionalism 0,8–1,2 × tavan etkisi (iç değer ≥ 90 ×0,5; OVR potansiyele ulaşmışsa ilerleme durur). Genç ve profesyonel
    /// bir oyuncu bir sezonda bir niteliği 2–3 basamak, 30 üstü bir oyuncu en çok 1 basamak geliştirebilir. Nitelik 99'a varınca odak biter (mesaj).
    /// Her iki hız da kulübün antrenör çarpanıyla çarpılır (StaffEffects.IndividualFactor: ×1,00–×1,30, gençte × Working with Youngsters ×1,00–×1,15; çağıran verir — yapay zekâ kulübünde bireysel antrenman yok).
    /// Seçilebilen nitelikler: saha oyuncusu → Technical + Mental + Physical; kaleci → Goalkeeping + Mental + Physical. Ekran değeri 20 olan (iç ≥ 96)
    /// ve değeri 0 olan (oyuncuda bulunmayan) nitelikler listelenmez.
    /// </summary>
    public static class IndividualTraining
    {
        public const double BaseRate = 1.0;
        public const double FocusBaseRate = 5.0;
        public const double SharedFactor = 0.75;   // yeni mevki + ek odak birlikte: her biri bu katsayıyla

        /// <summary>Çalışmanın sonuç kurası (sınıf özeti): olasılık GameConfig.IndSuccess aralığında Professionalism'e göre.</summary>
        private static bool Succeeds(Player p, long seed, int day, int item)
        {
            var r = GameConfig.Current.IndSuccess; if (r == null || r.Length < 2) return true;
            int prof = p.Hidden[HiddenAttr.Professionalism] == 0 ? 10 : p.Hidden.Fm(HiddenAttr.Professionalism);
            double chance = r[0] + (r[1] - r[0]) * (Math.Max(1, Math.Min(20, prof)) - 1) / 19.0;
            return MoraleModel.Unit(MoraleModel.Salt(seed, p.Id, day, item)) < chance;
        }

        // ---------- Yeni mevki ----------

        /// <summary>Oyuncunun çalışabileceği mevkiler: mevki puanı 20'nin altındaki saha mevkileri (kaleciler hiçbir şey öğrenmez, saha oyuncusu kaleci olmaz).
        /// Tamamlanınca puan 16 (accomplished) olur; zaten 16+ ise 20 (natural).</summary>
        public static IEnumerable<Position> Options(Player p)
        {
            if (p.Position == Position.GK) yield break;
            foreach (Position pos in Enum.GetValues(typeof(Position)))
                if (pos != Position.GK && pos != Position.CF && p.PosRating(pos) < 20) yield return pos;   // CF, FM yazımında ST ile aynı ("ST (C)"): ayrı hedef değil
        }

        /// <summary>Öğrenme bitince ulaşılacak puan: &lt;16 → 16 (accomplished), 16 ve üstü → 20 (natural).</summary>
        public static int TargetRating(Player p, Position pos) => p.PosRating(pos) >= 16 ? 20 : 16;

        public static bool CanLearn(Player p, Position target) => Options(p).Contains(target);

        /// <summary>Günlük ilerleme (maç olmayan gün). Ek odak da doluysa ×0,75; antrenör çarpanı (coach: StaffEffects.IndividualFactor, ×1,00–×1,30) çarpar.</summary>
        public static double DailyRate(Player p, double coach = 1.0)
        {
            int v = p.Hidden[HiddenAttr.Versatility] == 0 ? 10 : p.Hidden.Fm(HiddenAttr.Versatility);
            double r = BaseRate * (0.6 + Math.Max(1, Math.Min(20, v)) / 20.0 * 0.8);
            if (p.Age >= 30) r *= 0.7; else if (p.Age <= 21) r *= 1.15;
            if (p.FocusAttr != null) r *= SharedFactor;
            return r * coach;
        }

        public static int DaysLeft(Player p, double coach = 1.0) => p.LearningPosition == null ? 0 : (int)Math.Ceiling((100 - p.LearningProgress) / DailyRate(p, coach));

        /// <summary>Kanat bek puanı hedef değildir: bek ya da kanat orta saha mevkisi öğrenilince aynı kanattaki kanat bek puanı, türetilen değerin (0,6 × bek + 0,4 × kanat orta saha)
        /// altındaysa ona yükselir. Verisinde kanat bek puanı olmayan oyuncuda (alan 0) puan zaten türetilir.</summary>
        private static void RaiseWingBack(Player p, Position learned)
        {
            bool right = learned == Position.RB || learned == Position.RM, left = learned == Position.LB || learned == Position.LM;
            if (!right && !left) return;
            int d = Rating.PositionFit.DerivedWingBackRating(p, right);
            if (right) { if (p.WingBackR > 0 && p.WingBackR < d) p.WingBackR = d; }
            else if (p.WingBackL > 0 && p.WingBackL < d) p.WingBackL = d;
        }

        /// <summary>Biten günün ilerlemesi (seed, day: sonuç kurası); mevki tamamlandıysa ulaşılan puan (16 ya da 20), çalışma dolup sonuç tutmadıysa −1 (çubuk baştan başlar), yoksa 0. Puan yazılır (≥ 15 → ikincil mevki listesine), hedef temizlenir.</summary>
        public static int DayTick(Player p, bool matchDay, long seed, int day, double coach = 1.0)
        {
            if (p.Injured || p.LearningPosition == null || matchDay) return 0;
            p.LearningProgress = Math.Min(100, p.LearningProgress + DailyRate(p, coach));
            if (p.LearningProgress < 100) return 0;
            if (!Succeeds(p, seed, day, Fitness.ItPositionResult)) { p.LearningProgress = 0; return -1; }
            var pos = p.LearningPosition.Value;
            int target = TargetRating(p, pos);
            p.SetPosRating(pos, target);
            RaiseWingBack(p, pos);
            Rating.PositionRatingGen.Bridge(p, pos);   // öğrenilen mevki krokide bölgeye bitişik değilse aradaki hücreler köprü olur (CB → ST: CDM, CM, CAM); öteki mevki puanlarına dokunulmaz
            p.LearningPosition = null; p.LearningProgress = 0;
            return target;
        }

        public static string Label(Position pos) => PositionFormat.Fm(pos, Array.Empty<Position>());

        // ---------- Ek odak: nitelik ----------

        public const int FocusMaxInternal = 99;
        public const int FocusListCeiling = 96;   // ekran 20 → listelenmez

        /// <summary>Oyuncunun odaklanabileceği nitelikler (grup sırasıyla): saha oyuncusu Technical/Mental/Physical, kaleci Goalkeeping/Mental/Physical; 0 ve ekran-20 olanlar hariç.</summary>
        public static IEnumerable<Attr> FocusOptions(Player p)
        {
            bool gk = p.Position == Position.GK;
            var groups = gk ? AttrInfo.Groups.Where(g => g.name != "Technical").OrderBy(g => g.name == "Goalkeeping" ? 0 : 1) : AttrInfo.Groups.Where(g => g.name != "Goalkeeping");
            foreach (var g in groups)
            {
                foreach (var a in g.attrs)
                {
                    int v = p.Attributes[a];
                    if (v <= 0 || v >= FocusListCeiling) continue;
                    yield return a;
                }
            }
        }

        public static bool CanFocus(Player p, Attr a) => FocusOptions(p).Contains(a);

        /// <summary>Günlük ilerleme puanı (maç olmayan gün); bir sonraki ekran basamağına kalan her iç puan 100 puandır. Antrenör çarpanı (coach) çarpar.</summary>
        public static double FocusDailyRate(Player p, double coach = 1.0)
        {
            if (p.FocusAttr == null) return 0;
            double r = FocusBaseRate;
            if (p.Age <= 21) r *= 1.5; else if (p.Age <= 25) r *= 1.2; else if (p.Age <= 29) r *= 1.0; else if (p.Age <= 32) r *= 0.6; else r *= 0.35;
            int prof = p.Hidden[HiddenAttr.Professionalism] == 0 ? 10 : p.Hidden.Fm(HiddenAttr.Professionalism);
            r *= 0.8 + Math.Max(1, Math.Min(20, prof)) / 20.0 * 0.4;
            if (p.Attributes[p.FocusAttr.Value] >= 90) r *= 0.5;
            if (Development.AtPotential(p)) return 0;
            if (p.LearningPosition != null) r *= SharedFactor;
            return r * coach;
        }

        /// <summary>Bir sonraki EKRAN basamağına (1–20) kaç iç puan kaldı (1–5).</summary>
        public static int PointsToNextStep(Player p)
        {
            if (p.FocusAttr == null) return 0;
            int v = p.Attributes[p.FocusAttr.Value];
            int fm = Attributes.ToFm(v);
            int next = fm >= Attributes.FmMax ? FocusMaxInternal : 5 * fm + 1;   // ekran fm → iç 5(fm−1)+1 … 5fm; bir sonraki basamak 5fm+1'de
            return Math.Max(1, next - v);
        }

        /// <summary>Bir sonraki ekran basamağına kalan gün (bugünkü hızla).</summary>
        public static int FocusDaysToNextStep(Player p, double coach = 1.0)
        {
            double r = FocusDailyRate(p, coach); if (r <= 0) return 0;
            double pts = (PointsToNextStep(p) - 1) * 100 + (100 - p.FocusProgress);
            return Math.Max(0, (int)Math.Ceiling(pts / r));
        }

        /// <summary>EK ODAĞIN İLERLEMESİ (PROGRESS çubuğu; karar: çubuk odak seçilince 0'dan başlar): odağın başladığı — ya da niteliğin son ekran basamağını atladığı — değerden (Player.FocusFrom) bir sonraki ekran
        /// basamağına giden yolun yüzdesi. Verideki nitelik bandının ortasında durur (ekran 16 = iç 78; basamak 81'de): bandın dolan kısmı gösterilseydi her yeni odak %40'tan başlardı.
        /// Başlangıcı yazılmamış odakta (FocusFrom 0) ve nitelik başlangıcın altına indiyse bugünkü değerden sayılır.</summary>
        public static double FocusStepPercent(Player p)
        {
            if (p.FocusAttr == null) return 0;
            int v = p.Attributes[p.FocusAttr.Value];
            int from = p.FocusFrom > 0 ? Math.Min(p.FocusFrom, v) : v, next = v + PointsToNextStep(p);
            double total = (next - from) * 100.0, done = (v - from) * 100.0 + p.FocusProgress;
            return total <= 0 ? 0 : Math.Max(0, Math.Min(100, 100.0 * done / total));
        }

        /// <summary>Ek odak, biten gün (seed, day: sonuç kurası). Dönüş: ekran değeri arttıysa yeni ekran değeri (1–20), nitelik 99'a varıp odak bittiyse −1, çalışma dolup sonuç tutmadıysa −2
        /// (nitelik değişmez, çubuk baştan başlar), yoksa 0. Aylık gelişim niteliği çalışma sürerken yeni basamağa taşırsa toplanan puan kalır, hedef sonraki basamak olur.</summary>
        public static int FocusDayTick(Player p, bool matchDay, long seed, int day, double coach = 1.0)
        {
            if (p.Injured || p.FocusAttr == null || matchDay || Development.AtPotential(p)) return 0;
            var a = p.FocusAttr.Value;
            if (p.FocusFrom <= 0 || Attributes.ToFm(p.FocusFrom) < p.Attributes.Fm(a)) p.FocusFrom = p.Attributes[a];   // başlangıcı yazılmamış odak ya da aylık gelişimin atlattığı basamak: bugünkü değerden (FocusStepPercent)
            int before = p.Attributes.Fm(a), need = PointsToNextStep(p);
            p.FocusProgress += FocusDailyRate(p, coach);
            if (p.FocusProgress < need * 100.0) return 0;
            p.FocusProgress = 0;
            if (!Succeeds(p, seed, day, Fitness.ItFocusResult)) { p.FocusFrom = p.Attributes[a]; return -2; }
            for (int i = 0; i < need && !Development.AtPotential(p); i++) if (!Development.TryGain(p, a)) break;   // potansiyel tavanına çarpan çalışma basamağı tamamlamadan durabilir
            if (p.Attributes[a] >= FocusMaxInternal) { p.FocusAttr = null; p.FocusFrom = 0; return -1; }
            int after = p.Attributes.Fm(a);
            if (after > before) p.FocusFrom = p.Attributes[a];   // yeni ekran basamağı: çubuk baştan başlar
            return after > before ? after : 0;
        }

        public static string FocusLabel(Attr a) => AttrInfo.Name(a);

        // ---------- AUTO PICK (IndividualAutoCommand): boş hücrelere öneri ----------

        /// <summary>Eğitim bitince oyuncunun mevkide oynayacağı OVR: mevkinin nitelik ağırlıklarıyla OVR'ı (natural olmayacaksa doğal tavanla sınırlı — PositionFit.NaturalCeiling) eksi ulaşılacak
        /// puanın (16 ya da 20) aşinalık cezası. Form sayılmaz (geçici).</summary>
        public static int OvrAfter(Player p, Position pos)
        {
            int target = TargetRating(p, pos);
            int raw = p.OvrAt(pos);
            if (target < Rating.PositionFit.NaturalMin) raw = Math.Min(raw, Rating.PositionFit.NaturalCeiling(p));
            return raw - Rating.PositionFit.Penalty(target);
        }

        /// <summary>AUTO PICK — YENİ MEVKİ: oyuncunun oynadığı BÖLGEYE (ana mevkisi + accomplished ve üstü mevkileri) ait ya da mevki haritasında bitişik (aynalar dâhil — PositionFit.AreMapNeighbours)
        /// öğrenilebilir mevkilerden, eğitim bitince en yüksek OVR'la oynayacağı (OvrAfter; eşitlikte mevki sırası). O OVR ana mevkisindekinden GameConfig.IndAutoPosMaxGap'ten fazla düşükse,
        /// aday yoksa ya da oyuncu kaleciyse null. Kura yoktur.</summary>
        public static Position? AutoPosition(Player p)
        {
            if (p == null || p.Position == Position.GK) return null;
            var region = new List<Position> { p.Position };
            foreach (Position pos in Enum.GetValues(typeof(Position)))
                if (pos != Position.GK && pos != p.Position && p.PosRating(pos) >= Rating.PositionFit.AccomplishedMin) region.Add(pos);
            Position? best = null; int bestOvr = int.MinValue;
            foreach (var pos in Options(p))
            {
                bool near = false;
                foreach (var r in region) if (Rating.PositionFit.AreMapNeighbours(r, pos)) { near = true; break; }
                if (!near) continue;
                int o = OvrAfter(p, pos);
                if (o > bestOvr) { bestOvr = o; best = pos; }
            }
            if (best == null || p.Ovr - bestOvr > GameConfig.Current.IndAutoPosMaxGap) return null;
            return best;
        }

        /// <summary>AUTO PICK — EK ODAK: oyuncunun ana mevkisinin OVR ağırlığı en yüksek GameConfig.IndAutoFocusTop niteliğinden (eşitlikte nitelik sırası) geliştirilebilir olanlar (CanFocus)
        /// arasından kurayla biri — kura dünya seed'i + oyuncu + gün (her makinede aynı; kalem Fitness.ItAutoFocus). İlk IndAutoFocusTop'un hiçbiri geliştirilemiyorsa ağırlık sırasında
        /// geliştirilebilir ilk nitelik; o da yoksa null.</summary>
        public static Attr? AutoFocus(Player p, int seed, int dayIndex)
        {
            if (p == null) return null;
            var ordered = Rating.RatingCalculator.WeightsOf(p.Position).Where(x => x.w > 0).OrderByDescending(x => x.w).ThenBy(x => (int)x.a).Select(x => x.a).ToList();
            var open = new HashSet<Attr>(FocusOptions(p));
            var top = ordered.Take(Math.Max(1, GameConfig.Current.IndAutoFocusTop)).Where(open.Contains).ToList();
            if (top.Count == 0)
            {
                foreach (var a in ordered) if (open.Contains(a)) return a;
                return null;
            }
            int k = (int)(MoraleModel.Unit(MoraleModel.Salt(seed, p.Id, dayIndex, Fitness.ItAutoFocus)) * top.Count);
            return top[Math.Max(0, Math.Min(top.Count - 1, k))];
        }

        // İnsan menajerin Auto Pick komutu ile AI aynı seçimi yapar.
        // Mevcut çalışmanın hedefini ve birikmiş ilerlemeyi koru.
        public static (bool position, bool focus) FillEmpty(Player p, int seed, int day)
        {
            if (p == null || p.Retired) return (false, false);
            bool position = false, focus = false;
            if (!p.LearningPosition.HasValue)
            {
                var next = AutoPosition(p);
                if (next.HasValue && CanLearn(p, next.Value))
                {
                    p.LearningPosition = next; p.LearningProgress = 0; position = true;
                }
            }
            if (!p.FocusAttr.HasValue)
            {
                var attr = AutoFocus(p, seed, day);
                if (attr.HasValue && CanFocus(p, attr.Value))
                {
                    p.FocusAttr = attr; p.FocusProgress = 0; p.FocusFrom = p.Attributes[attr.Value]; focus = true;
                }
            }
            return (position, focus);
        }
    }
}
