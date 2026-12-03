using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// TEKNİK EKİP VE SCOUT SEÇİMİ — draft'ın son adımı, oyuncular imzalandıktan sonra (DraftStage.Staff; GameSession.OpenStaffStage; Tasarım "Teknik ekip ve scout kadrosu"). Adaylar FM27'nin gerçek
    /// personelidir (World.Staff): havuzdakiler ve yapay zekâ kulüplerinin personeli — HERKES ALINABİLİR (StaffPool.Draftable), yıldızı StaffListMinStars'ın altındakiler dışında. Her insan
    /// menajere AYRI bir liste sunulur (toplam 126 aday): genel koç StaffListCoaches, kaleci koçu StaffListGkCoaches, kondisyon koçu StaffListFitnessCoaches, fizyoterapist StaffListPhysios, scout StaffListScouts kişi. Liste YILDIZ BANTLARINDAN
    /// kurulur (GameConfig.StaffBandMinStars / StaffBandPct / StaffBandMin): üst bant 4–5★ (listenin %10'u, en az 3), orta bant 3–3½★ (%25, en az 4), kalanı alt bant 2–2½★ — her rolde
    /// (genel koç 40 → 4 / 10 / 26; kaleci, kondisyon, fizyo 12 → 3 / 4 / 5; scout 50 → 5 / 13 / 32). Adalet: her bantta koltuk sayısı kadar kişi rastgele seçilir, kaliteye göre sıralanıp
    /// koltuklara yılan sırasıyla (1-2-3-3-2-1…) dağıtılır — herkes aynı sayıda ve neredeyse aynı kalitede aday görür; kişiler farklı, listeler ayrık (seed ile deterministik). Bantta kişi
    /// yetmezse eksik bir alt banttan tamamlanır. Menajer en az StaffCoachMin / en çok StaffCoachMax koç (dört tür karışık) ve en az StaffScoutMin / en çok StaffScoutMax scout seçer (alt sınırın altında gönderilemez); seçilenlerin YILLIK maaşları
    /// (FM27'deki gerçek maaşları) toplamı personel bütçesine (Club.StaffBudget) sığmalıdır. Gönderince kişiler kulübe bağlanır (Staff.ClubId, Club.StaffIds; sözleşme sezon + StaffContractYears); bir yapay
    /// zekâ kulübünden alınan kişinin yerine o kulübe havuzdan aynı rolde, kalitesi en yakın kişi gelir (StaffPool.Replace). Herkes gönderince draft kapanır (GameSession.FinishDraft). Personel yoksa adım atlanır.
    /// </summary>
    public static class StaffDraft
    {
        public static bool Enabled(World world) => world != null && world.Staff.Count > 0;

        /// <summary>Rolün liste büyüklüğü (GameConfig).</summary>
        public static int ListSize(StaffRole r)
        {
            var c = GameConfig.Current;
            return Math.Max(0, r switch { StaffRole.Coach => c.StaffListCoaches, StaffRole.GkCoach => c.StaffListGkCoaches, StaffRole.FitnessCoach => c.StaffListFitnessCoaches, StaffRole.Physio => c.StaffListPhysios, _ => c.StaffListScouts });
        }

        /// <summary>Her dolu koltuğa listesini kurar (DraftSeatState.StaffList): rol rol, bant bant (BandTakes), yılan sırasıyla ve ayrık. Havuz yetmezse olan kadar.</summary>
        public static void BuildLists(World world, DraftState d, bool[] occupied, int seed)
        {
            var rnd = new Random(unchecked(seed * 7919 + 11));
            var seats = Enumerable.Range(0, World.HumanSeats).Where(s => occupied[s] && d.Seats[s] != null).ToList();
            foreach (var s in seats) d.Seats[s].StaffList.Clear();
            foreach (StaffRole role in Staff.AllRoles)
            {
                double minStars = GameConfig.Current.StaffListMinStars;
                var pool = world.Staff.Where(x => x.Role == role && x.Stars >= minStars && StaffPool.Draftable(world, x)).OrderBy(x => x.Id).ToList();
                int n = ListSize(role); if (n <= 0 || pool.Count == 0 || seats.Count == 0) continue;
                var takes = BandTakes(n); int carry = 0;
                for (int b = 0; b < takes.Length; b++)
                {
                    // bandın kişileri karıştırılır, koltuk sayısı × pay kadarı alınır, kaliteye göre sıralanıp yılan sırasıyla dağıtılır; eksik kalırsa fark alt banda geçer
                    var band = pool.Where(x => BandOf(x, takes.Length) == b).ToList();
                    for (int i = band.Count - 1; i > 0; i--) { int j = rnd.Next(i + 1); (band[i], band[j]) = (band[j], band[i]); }
                    int per = takes[b] + carry;
                    var subset = band.Take(per * seats.Count).OrderByDescending(x => x.Quality).ThenBy(x => x.Id).ToList();
                    for (int k = 0; k < subset.Count; k++)
                    {
                        int round = k / seats.Count, pos = k % seats.Count;
                        d.Seats[seats[round % 2 == 0 ? pos : seats.Count - 1 - pos]].StaffList.Add(subset[k].Id);
                    }
                    carry = per - subset.Count / seats.Count;
                }
            }
            foreach (var s in seats)
            {
                var st = d.Seats[s]; var club = world.GetHumanClub(s);
                GameLog.Line($"Koltuk {s} {club?.Name}: personel listesi {st.StaffList.Count} kişi — " + string.Join(", ", Staff.AllRoles
                    .Select(r => { var xs = st.StaffList.Select(world.GetStaff).Where(x => x != null && x.Role == r).ToList(); return $"{Staff.RoleShort(r).ToLowerInvariant()} {xs.Count} (kalite {(xs.Count > 0 ? xs.Min(x => x.Quality) : 0)}–{(xs.Count > 0 ? xs.Max(x => x.Quality) : 0)})"; })));
            }
        }

        /// <summary>n kişilik listenin bant bant payı (en iyi banttan): üst bantlar max(StaffBandMin, yuvarla(n × StaffBandPct / 100)), son bant kalan. 40 → 4/10/26, 12 → 3/4/5, 50 → 5/13/32.</summary>
        public static int[] BandTakes(int n)
        {
            var c = GameConfig.Current; var stars = c.StaffBandMinStars ?? new double[0];
            int upper = stars.Length; var take = new int[upper + 1]; int used = 0;
            for (int b = 0; b < upper; b++)
            {
                double pct = c.StaffBandPct != null && b < c.StaffBandPct.Length ? c.StaffBandPct[b] : 0;
                int min = c.StaffBandMin != null && b < c.StaffBandMin.Length ? c.StaffBandMin[b] : 0;
                take[b] = Math.Min(n - used, Math.Max(min, (int)Math.Round(n * pct / 100.0, MidpointRounding.AwayFromZero)));
                used += take[b];
            }
            take[upper] = n - used;
            return take;
        }

        /// <summary>Kişinin bandı: yıldızı StaffBandMinStars[b] eşiğini geçen ilk bant (0 = en iyi); hiçbirini geçmiyorsa son bant.</summary>
        public static int BandOf(Staff x, int bands)
        {
            var stars = GameConfig.Current.StaffBandMinStars ?? new double[0];
            for (int b = 0; b < stars.Length && b < bands - 1; b++) if (x.Stars >= stars[b]) return b;
            return bands - 1;
        }

        public static int CoachCount(World world, DraftSeatState st) => st.StaffPicks.Select(world.GetStaff).Count(x => x != null && x.IsCoach);
        public static int ScoutCount(World world, DraftSeatState st) => st.StaffPicks.Select(world.GetStaff).Count(x => x != null && x.Role == StaffRole.Scout);
        public static long PickedWages(World world, DraftSeatState st) => st.StaffPicks.Select(world.GetStaff).Where(x => x != null).Sum(x => x.Wage);

        /// <summary>Personel bütçesinden kalan (draft'ta): Club.StaffBudget − seçilenlerin yıllık maaşları.</summary>
        public static long BudgetLeft(World world, Club club, DraftSeatState st) => (club?.StaffBudget ?? 0) - PickedWages(world, st);

        /// <summary>Seçimi açar / kapatır: listede olmalı; açarken rolün sınırı (koç StaffCoachMax, scout StaffScoutMax) ve personel bütçesi (yıllık maaş ≤ BudgetLeft) aranır.</summary>
        public static string Toggle(World world, Club club, DraftSeatState st, int staffId)
        {
            var c = GameConfig.Current; var x = world.GetStaff(staffId);
            if (x == null || !st.StaffList.Contains(staffId)) return "That person is not on your list";
            if (st.StaffDone) return "Your staff is already submitted";
            if (st.StaffPicks.Remove(staffId)) return null;
            if (x.IsCoach && CoachCount(world, st) >= c.StaffCoachMax) return $"You can hire at most {c.StaffCoachMax} coaches";
            if (!x.IsCoach && ScoutCount(world, st) >= c.StaffScoutMax) return $"You can hire at most {c.StaffScoutMax} scouts";
            long left = BudgetLeft(world, club, st);
            if (x.Wage > left) return $"Not enough staff budget for {x.Name}'s wage ({Money.Format(x.Wage)} a year; {Money.Format(Math.Max(0, left))} left)";
            st.StaffPicks.Add(staffId);
            return null;
        }

        /// <summary>Gönderim: seçilenler kulübe bağlanır (sözleşme sezon yılı + StaffContractYears), seçilmeyenler yerlerinde kalır. Bir yapay zekâ kulübünden alınan kişi o kulüpten çıkar ve
        /// yerine havuzdan aynı rolde, kalitesi en yakın kişi gelir (StaffPool.Replace; menajerlerin listelerindeki kişiler ikame olamaz). Etkiler yenilenir. Dönüş: (kulüp, giden, gelen) ikameler.</summary>
        public static List<(Club club, Staff gone, Staff rep)> Submit(World world, Club club, DraftSeatState st)
        {
            int until = world.Settings.SeasonStart.Year + Math.Max(1, GameConfig.Current.StaffContractYears);
            var moved = new List<(Club from, Staff x)>();
            foreach (var id in st.StaffPicks.OrderBy(i => i))
            {
                var x = world.GetStaff(id); if (x == null || !StaffPool.Draftable(world, x)) continue;
                var from = x.ClubId != null ? world.GetClub(x.ClubId.Value) : null;
                if (from != null) { from.StaffIds.Remove(id); moved.Add((from, x)); }
                x.ClubId = club.Id; x.ContractUntil = until;
                if (!club.StaffIds.Contains(id)) club.StaffIds.Add(id);
            }
            st.StaffDone = true;
            var reps = new List<(Club, Staff, Staff)>();
            if (moved.Count > 0)
            {
                var listed = new HashSet<int>();
                if (world.Draft != null) foreach (var seat in world.Draft.Seats) if (seat != null) foreach (var id in seat.StaffList) listed.Add(id);
                foreach (var (from, x) in moved) reps.Add((from, x, StaffPool.Replace(world, from, x, listed)));
            }
            StaffEffects.Refresh(world, club);
            return reps;
        }

        /// <summary>Gönderim engelleri: en az StaffCoachMin koç ve StaffScoutMin scout ("Hire at least 10 coaches (6 so far)"). Boşsa gönderilebilir.</summary>
        public static List<string> Problems(World world, DraftSeatState st)
        {
            var c = GameConfig.Current; var list = new List<string>();
            int nc = CoachCount(world, st), ns = ScoutCount(world, st);
            if (nc < c.StaffCoachMin) list.Add($"Hire at least {c.StaffCoachMin} coaches ({nc} so far)");
            if (ns < c.StaffScoutMin) list.Add($"Hire at least {c.StaffScoutMin} scouts ({ns} so far)");
            return list;
        }

        /// <summary>Otomatik seçim sırası (deneme kipi, konsol testi), personel bütçesine göre: önce ALT SINIRLAR — koçlarda en iyi kaleci, kondisyon koçu ve fizyo, sonra genel koçlar
        /// (StaffCoachMin'e kadar), scoutlar (StaffScoutMin'e kadar) — her adımda rolün en iyisi, ama kalan zorunlu yerlerin en ucuzlarına para kalacak şekilde (bütçe yetmezse rolün en ucuzu);
        /// sonra kalan bütçeyle üst sınıra kadar kaliteye göre ekler.</summary>
        public static List<Staff> AutoPickOrder(World world, Club club, DraftSeatState st)
        {
            var c = GameConfig.Current;
            var pool = st.StaffList.Select(world.GetStaff).Where(x => x != null && !st.StaffPicks.Contains(x.Id)).ToList();
            var order = new List<Staff>(); long budget = BudgetLeft(world, club, st);
            int coaches = CoachCount(world, st), scouts = ScoutCount(world, st);
            // zorunlu yerler: rol sırası
            var slots = new List<Func<Staff, bool>>();
            if (coaches < c.StaffCoachMin) { slots.Add(x => x.Role == StaffRole.GkCoach); slots.Add(x => x.Role == StaffRole.FitnessCoach); slots.Add(x => x.Role == StaffRole.Physio); }
            while (slots.Count + coaches < c.StaffCoachMin) slots.Add(x => x.Role == StaffRole.Coach);
            for (int i = scouts; i < c.StaffScoutMin; i++) slots.Add(x => x.Role == StaffRole.Scout);
            for (int i = 0; i < slots.Count; i++)
            {
                long reserve = 0;   // kalan zorunlu yerlerin en ucuzları
                for (int j = i + 1; j < slots.Count; j++) { var cheapest = pool.Where(slots[j]).OrderBy(x => x.Wage).FirstOrDefault(); if (cheapest != null) reserve += cheapest.Wage; }
                var pick = pool.Where(slots[i]).Where(x => x.Wage <= budget - reserve).OrderByDescending(x => x.Quality).FirstOrDefault()
                           ?? pool.Where(slots[i]).OrderBy(x => x.Wage).FirstOrDefault();
                if (pick == null) continue;
                order.Add(pick); pool.Remove(pick); budget -= pick.Wage;
            }
            // kalan bütçeyle üst sınıra kadar: kaliteye göre, koç / scout sınırları içinde
            int nc = coaches + order.Count(x => x.IsCoach), ns = scouts + order.Count(x => !x.IsCoach);
            foreach (var x in pool.OrderByDescending(x => x.Quality).ThenBy(x => x.Wage))
            {
                if (x.Wage > budget) continue;
                if (x.IsCoach ? nc >= c.StaffCoachMax : ns >= c.StaffScoutMax) continue;
                order.Add(x); budget -= x.Wage; if (x.IsCoach) nc++; else ns++;
            }
            return order;
        }

        /// <summary>Otomatik seçim: AutoPickOrder sırasıyla (alt sınırlar önce, bütçe elverdiğince).</summary>
        public static void AutoPick(World world, Club club, DraftSeatState st)
        {
            foreach (var x in AutoPickOrder(world, club, st)) if (!st.StaffPicks.Contains(x.Id)) Toggle(world, club, st, x.Id);
        }
    }
}
