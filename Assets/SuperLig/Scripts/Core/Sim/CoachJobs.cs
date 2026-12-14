using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>Koçun işi (Coaching tablosunun sütunları): altı genel iş, Physical ve Goalkeeping.</summary>
    public enum CoachJob : byte { Attacking = 0, Defending = 1, Possession = 2, Technical = 3, Tactical = 4, Youth = 5, Physical = 6, Goalkeeping = 7 }

    /// <summary>
    /// KOÇ İŞLERİ (karar; tasarım §7.0 "Koç işleri"; FM'in Coach Assignments tablosu). Antrenmanın antrenör çarpanları koçların sayısından değil, İŞLERİN KALİTESİNDEN çıkar (StaffEffects):
    ///   Attacking · Defending · Possession · Technical → takım antrenmanının o alanı; Tactical → taktik aşinalığı; Youth → 21 yaş ve altındaki oyuncuların gelişimi;
    ///   Physical → fiziksel antrenman, toparlanma, antrenman sakatlığı riski; Goalkeeping → kalecilerin bireysel antrenmanı ve gelişimi.
    /// KİM HANGİ İŞE: genel koç altı genel işe, kondisyon koçu Physical'a, kaleci koçu Goalkeeping'e atanır (<see cref="Can"/>); fizyo ve scout tabloda yoktur.
    /// EN AZ BİR İŞ (karar; <see cref="HasJob"/>): her koçun en az bir işi işaretlidir — genel koçta altı işten biri (Youth da tek başına iş sayılır), kondisyon koçunda Physical, kaleci koçunda
    ///   Goalkeeping; son işi kapatılamaz.
    /// İŞİN KALİTESİ q ∈ [0, 1] (<see cref="Quality"/>): işe atanan koçların o işin niteliğindeki (1–20) gücü. Tam zamanlı koç kadronun 1 / gereken kadarına yetişir (gereken: genel iş ve
    ///   Physical 2, Goalkeeping 1 — GameConfig.CoachJobNeed); koçlar niteliğe göre iyiden kötüye sıralanır, her biri yetiştiği oyuncu payı kadar katkı verir (nitelik / 20 × pay); kadro
    ///   kapsandıktan sonra gelen koç yardımcıdır (payının StaffEffects.AssistShare'i). Üstüne baş koç payı: q = HeadShare × en iyi katkı + (1 − HeadShare) × kapsama.
    /// EMEĞİ BÖLÜNÜR (karar): k işe bakan koç her işine 1 / k sayılır — yetiştiği oyuncu da, baş koç olarak koyduğu çıta da (<see cref="Share"/>). Boş işin kalitesi 0'dır (çarpan ×1,00).
    /// ATAMA: insan kulübünde tablodadır (Club.CoachJobs: koç → işlerinin bit maskesi); oyun bir kez dengeli dağıtır (<see cref="Auto"/>), menajer değiştirir. Yapay zekâ kulübünde her zaman
    ///   otomatiktir (saklanmaz). OTOMATİK DAĞITIM: önce her genel işe en iyi koçu, sonra ikincisi (tur tur, en yüksek nitelikli koç–iş çifti önce); artan koç en güçlü işine yardımcı olur;
    ///   boş kalan işe en az işi olan koçlardan o işte en iyisi ek iş olarak atanır. Kondisyon ve kaleci koçları kendi işlerindedir.
    /// KOÇUN TÜRÜ (<see cref="TypeLabel"/>; ROLE sütunu): genel koç en güçlü niteliğiyle adlanır — Attacking / Defending / Possession / Technical / Tactical / Youth Coach.
    /// </summary>
    public static class CoachJobs
    {
        public const int Count = 8;
        public static readonly CoachJob[] All = { CoachJob.Attacking, CoachJob.Defending, CoachJob.Possession, CoachJob.Technical, CoachJob.Tactical, CoachJob.Youth, CoachJob.Physical, CoachJob.Goalkeeping };
        /// <summary>Genel koçların altı işi (koç türünün de sırası: eşit nitelikte öndeki).</summary>
        public static readonly CoachJob[] General = { CoachJob.Attacking, CoachJob.Defending, CoachJob.Possession, CoachJob.Technical, CoachJob.Tactical, CoachJob.Youth };

        public static string Label(CoachJob j) => j switch
        {
            CoachJob.Attacking => "Attacking", CoachJob.Defending => "Defending", CoachJob.Possession => "Possession", CoachJob.Technical => "Technical", CoachJob.Tactical => "Tactical",
            CoachJob.Youth => "Youth", CoachJob.Physical => "Physical", _ => "Goalkeeping",
        };
        /// <summary>İşin niteliği (kalite yalnız bundan çıkar — karar).</summary>
        public static StaffAttr AttrOf(CoachJob j) => j switch
        {
            CoachJob.Attacking => StaffAttr.Attacking, CoachJob.Defending => StaffAttr.Defending, CoachJob.Possession => StaffAttr.Possession, CoachJob.Technical => StaffAttr.Technical,
            CoachJob.Tactical => StaffAttr.Tactical, CoachJob.Youth => StaffAttr.Youngsters, CoachJob.Physical => StaffAttr.Fitness, _ => StaffAttr.Goalkeeping,
        };
        /// <summary>İşe atanabilen rol: Physical kondisyon koçu, Goalkeeping kaleci koçu, ötekiler genel koç.</summary>
        public static StaffRole RoleOf(CoachJob j) => j == CoachJob.Physical ? StaffRole.FitnessCoach : j == CoachJob.Goalkeeping ? StaffRole.GkCoach : StaffRole.Coach;
        public static bool Can(Staff s, CoachJob j) => s != null && s.Role == RoleOf(j);
        /// <summary>Tabloda satırı olan kişi: genel, kondisyon ve kaleci koçu.</summary>
        public static bool InTable(Staff s) => s != null && (s.Role == StaffRole.Coach || s.Role == StaffRole.FitnessCoach || s.Role == StaffRole.GkCoach);
        /// <summary>Tam etki için gereken tam zamanlı koç (GameConfig.CoachJobNeed: [genel iş, Physical, Goalkeeping]).</summary>
        public static int Need(CoachJob j)
        {
            var n = GameConfig.Current.CoachJobNeed; int i = j == CoachJob.Physical ? 1 : j == CoachJob.Goalkeeping ? 2 : 0;
            return Math.Max(1, n != null && n.Length > i ? n[i] : 1);
        }

        // ---------- maske ----------
        public static int Bit(CoachJob j) => 1 << (int)j;
        public static bool Has(int mask, CoachJob j) => (mask & Bit(j)) != 0;
        /// <summary>Rolün alabildiği işlerin maskesi.</summary>
        public static int Allowed(StaffRole r)
        {
            int m = 0; foreach (var j in All) if (RoleOf(j) == r) m |= Bit(j);
            return m;
        }
        /// <summary>Koçun geçerli işleri (rolünün alamadığı bitler düşer).</summary>
        public static int Clean(Staff s, int mask) => s == null ? 0 : mask & Allowed(s.Role);
        public static int Jobs(int mask) { int n = 0; for (int i = 0; i < Count; i++) if ((mask & (1 << i)) != 0) n++; return n; }
        /// <summary>EN AZ BİR İŞ (karar): maskede koçun rolünün alabildiği işlerden biri var mı (genel koçta Youth da sayılır).</summary>
        public static bool HasJob(Staff s, int mask) => s != null && (mask & Allowed(s.Role)) != 0;
        /// <summary>Koçun bir işine ayırdığı emek: 1 / iş sayısı (işi yoksa 0).</summary>
        public static double Share(int mask) { int k = Jobs(mask); return k > 0 ? 1.0 / k : 0; }

        // ---------- koçun türü ----------
        /// <summary>Koçun en güçlü işi: genel koçta altı genel işin niteliklerinden en yükseği (eşitlikte sırada öndeki), kondisyon koçunda Physical, kaleci koçunda Goalkeeping.</summary>
        public static CoachJob Strongest(Staff s)
        {
            if (s.Role == StaffRole.FitnessCoach) return CoachJob.Physical;
            if (s.Role == StaffRole.GkCoach) return CoachJob.Goalkeeping;
            var best = General[0];
            foreach (var j in General) if (s[AttrOf(j)] > s[AttrOf(best)]) best = j;
            return best;
        }
        /// <summary>ROLE sütununun yazısı: genel koç en güçlü niteliğiyle ("Attacking Coach" … "Youth Coach"); öteki roller kendi adıyla.</summary>
        public static string TypeLabel(Staff s) => s == null ? "" : s.Role == StaffRole.Coach ? Label(Strongest(s)) + " Coach" : Staff.RoleLabel(s.Role);
        /// <summary>Türün kısa yazısı (dar listeler): genel koçta ATT · DEF · POS · TEC · TAC · YOUTH (nitelik sütunlarının kısaltmaları), öteki rollerde Staff.RoleShort.</summary>
        public static string TypeShort(Staff s)
        {
            if (s == null) return "";
            if (s.Role != StaffRole.Coach) return Staff.RoleShort(s.Role);
            return Strongest(s) switch { CoachJob.Attacking => "ATT", CoachJob.Defending => "DEF", CoachJob.Possession => "POS", CoachJob.Technical => "TEC", CoachJob.Tactical => "TAC", _ => "YOUTH" };
        }
        /// <summary>ROLE sütununun sıra anahtarı: rol sırası, genel koçta türün sırası.</summary>
        public static int TypeOrder(Staff s) => Array.IndexOf(Staff.AllRoles, s.Role) * 10 + (s.Role == StaffRole.Coach ? Array.IndexOf(General, Strongest(s)) : 0);

        // ---------- atamalar ----------
        /// <summary>Kulübün geçerli atamaları (koç → maske): insan kulübünde tablo (Club.CoachJobs; ilk dağıtım yapılmışsa), yoksa ve yapay zekâ kulübünde otomatik dağıtım.</summary>
        public static Dictionary<int, int> Map(World w, Club club) => club != null && club.IsHuman && club.CoachJobsSet ? club.CoachJobs : Auto(w, club);

        /// <summary>OTOMATİK DAĞITIM (sınıf özeti): dengeli — her genel işe önce bir, sonra ikinci koç (en yüksek nitelikli çift önce); artanlar en güçlü işine; boş işe ek iş.</summary>
        public static Dictionary<int, int> Auto(World w, Club club)
        {
            var map = new Dictionary<int, int>(); if (w == null || club == null) return map;
            var staff = w.StaffOf(club).Where(InTable).OrderBy(s => s.Id).ToList();
            foreach (var s in staff) if (s.Role != StaffRole.Coach) map[s.Id] = Bit(Strongest(s));
            var gen = staff.Where(s => s.Role == StaffRole.Coach).ToList();
            if (gen.Count == 0) return map;
            var count = new int[Count]; var free = new HashSet<int>(gen.Select(s => s.Id));
            var pairs = new List<(Staff s, CoachJob j, int v)>();
            foreach (var s in gen) foreach (var j in General) pairs.Add((s, j, s[AttrOf(j)]));
            pairs = pairs.OrderByDescending(p => p.v).ThenByDescending(p => p.s.Quality).ThenBy(p => p.s.Id).ThenBy(p => (int)p.j).ToList();
            int need = Need(CoachJob.Attacking);
            for (int round = 1; round <= need && free.Count > 0; round++)
                foreach (var p in pairs)
                {
                    if (!free.Contains(p.s.Id) || count[(int)p.j] >= round) continue;
                    map[p.s.Id] = Bit(p.j); count[(int)p.j]++; free.Remove(p.s.Id);
                }
            foreach (var s in gen) if (free.Contains(s.Id)) { var j = Strongest(s); map[s.Id] = Bit(j); count[(int)j]++; }   // artan koç: en güçlü işine yardımcı
            foreach (var j in General)
            {   // boş iş: en az işi olanlardan o işte en iyisi ek iş alır (emeği bölünür)
                if (count[(int)j] > 0) continue;
                var s = gen.OrderBy(x => Jobs(map[x.Id])).ThenByDescending(x => x[AttrOf(j)]).ThenByDescending(x => x.Quality).ThenBy(x => x.Id).First();
                map[s.Id] |= Bit(j); count[(int)j]++;
            }
            return map;
        }

        /// <summary>İNSAN KULÜBÜNÜN TABLOSUNU DÜZELTİR (personel değişince ve yüklemede — StaffEffects.Refresh): ilk dağıtım bir kez (draft kapandıktan sonra, koç varken); kulüpten ayrılanın
        /// satırı silinir, rolünün alamadığı işler düşer; İŞİ OLMAYAN koça (satırı yok ya da hiçbir kutusu işaretli değil) en güçlü işi verilir. Dönüş: bir şey değişti mi.</summary>
        public static bool Sync(World w, Club club)
        {
            if (w == null || club == null || !club.IsHuman) return false;
            bool changed = false;
            if (!club.CoachJobsSet)
            {
                if (w.Draft == null || !w.Draft.Resolved || !w.StaffOf(club).Any(InTable)) return false;
                club.CoachJobs.Clear(); foreach (var kv in Auto(w, club)) club.CoachJobs[kv.Key] = kv.Value;
                club.CoachJobsSet = true; return true;
            }
            var mine = w.StaffOf(club).Where(InTable).ToDictionary(s => s.Id);
            foreach (int id in club.CoachJobs.Keys.ToList())
            {
                if (!mine.TryGetValue(id, out var s)) { club.CoachJobs.Remove(id); changed = true; continue; }
                int m = Clean(s, club.CoachJobs[id]); if (m != club.CoachJobs[id]) { club.CoachJobs[id] = m; changed = true; }
            }
            foreach (var s in mine.Values.OrderBy(x => x.Id))
            {   // en az bir iş (karar)
                int m = club.CoachJobs.TryGetValue(s.Id, out int cur) ? cur : 0;
                if (!HasJob(s, m)) { club.CoachJobs[s.Id] = m | Bit(Strongest(s)); changed = true; }
            }
            return changed;
        }

        /// <summary>YENİ ALINAN KOÇ kendiliğinden yerleşir (insan kulübü, tablo kuruluyken): kondisyon ve kaleci koçu kendi işine; genel koç, tam zamanlı koçu gerekenin altında olan işlerden
        /// en güçlü olduğuna — hepsi doluysa en güçlü işine.</summary>
        public static void Place(World w, Club club, Staff s)
        {
            if (w == null || club == null || !club.IsHuman || !club.CoachJobsSet || !InTable(s) || club.CoachJobs.ContainsKey(s.Id)) return;   // satırı varsa (ilk dağıtım az önce yapıldı) dokunulmaz
            if (s.Role != StaffRole.Coach) { club.CoachJobs[s.Id] = Bit(Strongest(s)); return; }
            var open = General.Where(j => Load(w, club, j, club.CoachJobs) < 1 - 1e-9).ToList();
            var pick = open.Count > 0 ? open.OrderByDescending(j => s[AttrOf(j)]).ThenBy(j => (int)j).First() : Strongest(s);
            club.CoachJobs[s.Id] = Bit(pick);
        }

        // ---------- kalite ----------
        /// <summary>İşin baktığı oyuncu sayısı: Youth 21 yaş ve altındaki A takım oyuncuları, Goalkeeping kaleciler, ötekiler kadro (en az 1).</summary>
        public static int Players(World w, Club club, CoachJob j)
        {
            if (j == CoachJob.Youth) return Math.Max(1, w.PlayersOf(club).Count(p => p.Age <= GameConfig.Current.U21MaxAge));
            if (j == CoachJob.Goalkeeping) return Math.Max(1, w.PlayersOf(club).Count(p => p.IsGoalkeeper));
            return Math.Max(1, club.PlayerIds.Count);
        }

        /// <summary>İşe atanmış koçlar: (koç, niteliği, emeği) — nitelik azalan, emek azalan, numara.</summary>
        public static List<(Staff s, int v, double share)> Assigned(World w, Club club, CoachJob j, Dictionary<int, int> map)
        {
            var xs = new List<(Staff s, int v, double share)>(); if (w == null || club == null || map == null) return xs;
            var attr = AttrOf(j);
            foreach (var s in w.StaffOf(club))
            {
                if (!Can(s, j) || !map.TryGetValue(s.Id, out int m)) continue;
                m = Clean(s, m); if (!Has(m, j)) continue;
                xs.Add((s, s[attr], Share(m)));
            }
            return xs.OrderByDescending(x => x.v).ThenByDescending(x => x.share).ThenBy(x => x.s.Id).ToList();
        }

        /// <summary>İşin kalitesi q ∈ [0, 1] (sınıf özeti). head: baş koç payının girdisi (en iyi nitelik / 20 × emek), cover: kapsama, load: koçların yetiştiği oyuncu / kadro (yük ölçüsü).</summary>
        public static double Quality(World w, Club club, CoachJob j, Dictionary<int, int> map, int players, out double head, out double cover, out double load)
        {
            head = 0; cover = 0; load = 0;
            var xs = Assigned(w, club, j, map); if (xs.Count == 0 || players <= 0) return 0;
            double cap = Math.Ceiling(players / (double)Need(j)), remaining = players;
            foreach (var x in xs)
            {
                double mine = cap * x.share, val = x.v / 20.0; load += mine / players;
                head = Math.Max(head, val * x.share);
                double take = Math.Min(mine, remaining);
                if (take > 1e-9) { cover += val * take / players; remaining -= take; }
                else cover += val * mine / players * StaffEffects.AssistShare;   // kadro kapsandı: yardımcı
            }
            cover = Math.Min(1, cover);
            return Math.Max(0, Math.Min(1, StaffEffects.HeadShare * head + (1 - StaffEffects.HeadShare) * cover));
        }
        public static double Quality(World w, Club club, CoachJob j, Dictionary<int, int> map) => Quality(w, club, j, map, Players(w, club, j), out _, out _, out _);
        /// <summary>İşin yükü: atanan koçların yetiştiği oyuncu / işin oyuncuları (1 ve üstü: herkese yetişiliyor).</summary>
        public static double Load(World w, Club club, CoachJob j, Dictionary<int, int> map) { Quality(w, club, j, map, Players(w, club, j), out _, out _, out double load); return load; }

        // ---------- ekran ----------
        /// <summary>Kalite → yıldız (0–5, yarım adım).</summary>
        public static double Stars(double q) => Math.Round(Math.Max(0, Math.Min(1, q)) * 10) / 2.0;
        /// <summary>Koçun bir işteki yıldızı: nitelik / 4 × emek (yarım adım) — iki işe bakan koçun yıldızı yarıya iner.</summary>
        public static double CoachStars(int attr, double share) => Math.Round(Math.Max(0, Math.Min(20, attr)) / 4.0 * Math.Max(0, Math.Min(1, share)) * 2) / 2.0;
        /// <summary>Yükün yazısı (FM'in Coach Workload'u; eşikler yalnız arayüz): herkese yetişiliyor Light, kadronun yarısına Average, azına Heavy; kimse yoksa boş.</summary>
        public static string LoadLabel(double load) => load <= 1e-9 ? "" : load >= 1 - 1e-9 ? "Light" : load >= 0.5 - 1e-9 ? "Average" : "Heavy";
    }
}
