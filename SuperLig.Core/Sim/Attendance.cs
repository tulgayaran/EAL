using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Sim.Matches;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// Seyirci ve bilet geliri (§6.6). Her ev maçında stadın her bölümü için talep = kapasite × taban doluluk × maç önemi × fiyat etkisi × maç günü rastgelesi;
    /// seyirci = min(kapasite, talep). Taban doluluk takımın **başarısına** bağlıdır (0–1: lig sırası, son beş maçın formu, kadro gücü — sezon başında yalnız kadro gücü):
    /// 0,30 + 1,00 × başarı — en kötü takım boş statta %30, en iyi takım taban fiyatta taşan talep. Maç önemi: lig 1,0 · Champions League 1,35 · Europa League 1,2 ·
    /// FA Cup ve Carabao Cup 0,85 · Championship 0,8 · hazırlık 0,5 (Community Shield 1,0); eleme ayağı ×1,1, final ×1,2; iki insan kulübünün maçı (derbi) ×1,3; güçlü rakip (kadro gücü ligin üst %40'ı) ×1,15'e kadar.
    /// Fiyat etkisi bölümün taban fiyatına oranla (r = fiyat / taban): ucuzlayınca 1 + 0,4 × (1 − r) (bedava bilet bile en çok +%40 — başarısız takıma kimse gelmez);
    /// pahalanınca exp(−ε × (r − 1)), ε = 2,2 − 1,6 × başarı: başarılı takım fiyat 1,3 katına çıksa da stadı doldurur, 2 katında yarıya düşer; başarısız takımda 1,5 kat fiyat seyirciyi %60 düşürür.
    /// Maç günü rastgelesi ±%8 (standart sapma; seed'den deterministik — canlı ekran ve gün sonu tekrarı aynı sayıyı görür). Talep stadı doldursa da tam dolu olmaz: 5–50 koltuk boş kalır
    /// (aynı kuradan, rastgele bölümlerden). Bilet geliri = Σ bölüm seyircisi × bölüm fiyatı.
    /// Maç gününün başında (AdvanceDay) günün bütün maçları için kesinleşir ve Match.Attendance / Gate'e yazılır: o günkü fiyat değişikliği sonraki ev maçına kalır.
    /// </summary>
    public static class Attendance
    {
        /// <summary>Takımın başarısı 0–1: lig sırası (0,5), son beş maçın puanı (0,3), itibar sırası (0,2; Reputation — insan kulübünde kadro gücü sırası); oynanmış lig maçı azken (ilk beş hafta) itibar ağır basar.</summary>
        public static double Success(World w, Club c)
        {
            if (c == null) return 0.5;
            double rep = Reputation(w, c);
            if (!w.SuperLigClubIds.Contains(c.Id)) return 0.3 + 0.2 * rep + 0.2 * Form(w, c);
            int n = w.SuperLigClubIds.Count;
            int played = w.Fixture.Matches.Count(m => m.Played && (m.HomeClubId == c.Id || m.AwayClubId == c.Id));
            if (played == 0 || n < 2) return rep;
            int rank = MoraleModel.LeagueRank(w, c.Id);
            double pos = rank <= 0 ? rep : (double)(n - rank) / (n - 1);
            double form = Form(w, c);
            double k = Math.Min(1.0, played / 5.0);
            return Math.Max(0, Math.Min(1, (1 - 0.8 * k) * rep + 0.5 * k * pos + 0.3 * k * form));
        }

        /// <summary>Kulübün ligindeki sırası, 0–1 (1 = en üstte). Yapay zekâ kulübü İTİBAR sırasıyla ölçülür (ClubAppeal.RepOvr: FM27'nin itibarı, eşdeğer Best XI gücü; itibarı olmayan
        /// kulüp Best XI'iyle sıraya girer); insan kulübü kadro gücü sırasıyla (herkes Best XI'iyle — insan kulübünün itibar verisi yoktur). Lig dışı kulüpte aynı ölçünün kaba ölçeği.</summary>
        public static double Reputation(World w, Club c)
        {
            Func<Club, double> key;
            if (c.IsHuman) key = x => x == null ? 0 : x.Best11(w); else key = x => ClubAppeal.RepOvr(w, x);
            var ids = w.SuperLigClubIds.Contains(c.Id) ? w.SuperLigClubIds : w.ChampionshipClubIds.Contains(c.Id) ? w.ChampionshipClubIds : null;
            if (ids == null || ids.Count < 2) return Math.Max(0, Math.Min(1, (key(c) - 65) / 20.0));
            var order = ids.Select(id => (id, b: key(w.GetClub(id)))).OrderByDescending(x => x.b).ThenBy(x => x.id).Select(x => x.id).ToList();
            int rank = order.IndexOf(c.Id);
            return rank < 0 ? 0.5 : (double)(ids.Count - 1 - rank) / (ids.Count - 1);
        }

        /// <summary>Son beş resmî maçın puanı / 15 (hazırlık sayılmaz); maç yoksa 0,5.</summary>
        public static double Form(World w, Club c)
        {
            var last = w.MatchesOf(c.Id).Where(m => m.Played && m.Competition != CompetitionKind.Friendly).OrderByDescending(m => m.Date).Take(5).ToList();
            if (last.Count == 0) return 0.5;
            int pts = 0;
            foreach (var m in last)
            {
                int gf = m.HomeClubId == c.Id ? m.HomeGoals : m.AwayGoals, ga = m.HomeClubId == c.Id ? m.AwayGoals : m.HomeGoals;
                pts += gf > ga ? 3 : gf == ga ? 1 : 0;
            }
            return pts / (3.0 * last.Count);
        }

        /// <summary>Maçın önemi (talep çarpanı): yarışma, eleme/final, derbi (iki insan kulübü), rakibin gücü.</summary>
        public static double Importance(World w, Match m)
        {
            double imp = m.Competition switch
            {
                CompetitionKind.ChampionsLeague => 1.35, CompetitionKind.EuropaLeague => 1.20, CompetitionKind.FaCup => 0.85, CompetitionKind.LeagueCup => 0.85,
                CompetitionKind.Championship => 0.80, CompetitionKind.Friendly => 0.50, _ => 1.0,
            };
            if (m.Leg == 3) imp *= 1.2; else if (m.Leg >= 1) imp *= 1.1;
            var h = w.GetClub(m.HomeClubId); var a = w.GetClub(m.AwayClubId);
            if (h != null && a != null && h.IsHuman && a.IsHuman) imp *= 1.3;
            if (a != null) { double rep = Reputation(w, a); if (rep > 0.6) imp *= 1 + 0.15 * (rep - 0.6) / 0.4; }
            return imp;
        }

        /// <summary>Bölüm fiyatının talebe etkisi (r = fiyat / taban fiyat).</summary>
        public static double PriceFactor(double r, double success)
        {
            if (r <= 1) return 1 + 0.4 * (1 - r);
            double eps = 2.2 - 1.6 * Math.Max(0, Math.Min(1, success));
            return DMath.Exp(-eps * (r - 1));
        }

        /// <summary>Maçın oynandığı stat: tarafsız maçta (FA Cup yarı final ve final, Carabao Cup finali, Community Shield, play-off finali) Wembley (DomesticCup.NeutralStadium), yoksa ev sahibinin stadı.</summary>
        public static Stadium StadiumOf(World w, Match m) => DomesticCup.IsNeutral(m) ? DomesticCup.NeutralStadium : w.GetClub(m.HomeClubId)?.Stadium ?? Stadium.Default();

        /// <summary>Kombine koltukları bu maçta dolu mu: ev sahibinin lig maçı (tarafsız saha ve kupalar değil) — kombineli seyirci gelir, koltuğu maç bileti olarak satılmaz.</summary>
        public static bool SeasonTicketsApply(Match m) => m.Competition == CompetitionKind.SuperLig && !DomesticCup.IsNeutral(m);

        /// <summary>Bölüm bölüm beklenen seyirci (rastgelesiz) — bilet sayfası tahmini. noise 1 = beklenen. Lig maçında kombineli koltuklar baştan doludur; kalan koltuklara talep = (kapasite − kombine) × doluluk × fiyat etkisi.</summary>
        public static int[] PerSection(World w, Match m, Stadium stadium, double noise = 1.0)
        {
            var c = GameConfig.Current;
            var home = w.GetClub(m.HomeClubId);
            double success = Success(w, home);
            double fill = (c.AttendanceBaseFill + c.AttendanceSuccessFill * success) * Importance(w, m) * noise;
            bool st = SeasonTicketsApply(m);
            var r = new int[stadium.Sections.Count];
            for (int i = 0; i < r.Length; i++)
            {
                var s = stadium.Sections[i];
                int reserved = st ? Math.Min(s.Capacity, s.SeasonTickets) : 0;
                double ratio = s.BasePrice > 0 ? (double)s.Price / s.BasePrice : 1.0;
                double demand = (s.Capacity - reserved) * fill * PriceFactor(ratio, success);
                r[i] = reserved + Math.Max(0, Math.Min(s.Capacity - reserved, (int)Math.Round(demand)));
            }
            return r;
        }

        /// <summary>Bölümün bu maçta satılan maç bileti: seyirci − kombineli (lig maçında).</summary>
        public static int Sold(Match m, StadiumSection s, int attendance) => Math.Max(0, attendance - (SeasonTicketsApply(m) ? Math.Min(s.Capacity, s.SeasonTickets) : 0));

        /// <summary>Beklenen seyirci ve bilet geliri (rastgelesiz; bilet sayfası ve Home). Bilet geliri yalnız maç bileti satışıdır (kombine parası sezon başında alınmıştır).</summary>
        public static (int attendance, long gate) Expected(World w, Match m, Stadium stadium = null)
        {
            stadium ??= StadiumOf(w, m);
            var per = PerSection(w, m, stadium);
            long gate = 0; int att = 0;
            for (int i = 0; i < per.Length; i++) { att += per[i]; gate += (long)Sold(m, stadium.Sections[i], per[i]) * stadium.Sections[i].Price; }
            return (att, gate);
        }

        /// <summary>Maçın seyircisini ve bilet gelirini kesinleştirir (rastgeleli, seed'den deterministik). Oynanmış ya da zaten kesinleşmiş maça dokunmaz.</summary>
        public static void Settle(World w, Match m)
        {
            if (m.Played || m.Attendance > 0) return;
            var stadium = StadiumOf(w, m);
            var rng = new Random(unchecked(MatchSim.SeedFor(w, m) * 31 + 0x2A7));
            double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
            double g = Math.Sqrt(-2.0 * DMath.Log(u1)) * DMath.Cos(2.0 * Math.PI * u2);
            double noise = Math.Max(0.75, Math.Min(1.25, 1.0 + g * GameConfig.Current.AttendanceNoisePct / 100.0));
            var per = PerSection(w, m, stadium, noise);
            if (per.Length > 0 && per.Sum() >= stadium.Capacity)
            {   // tam dolu stat hiç olmaz: 5–50 koltuk boş kalır (rastgele bölümlerden; aynı kuradan — canlı ekran ve gün sonu tekrarı aynı sayıyı görür)
                int empty = rng.Next(5, 51);
                for (int k = 0; k < empty; k++) { int i = rng.Next(per.Length); if (per[i] > 0) per[i]--; else k--; }
            }
            long gate = 0; int att = 0;
            for (int i = 0; i < per.Length; i++) { att += per[i]; gate += (long)Sold(m, stadium.Sections[i], per[i]) * stadium.Sections[i].Price; }
            m.Attendance = Math.Max(1, att); m.Gate = gate;
        }

        /// <summary>Doluluk 0–1 (motorun ev sahibi çarpanı için).</summary>
        public static double Fill(World w, Match m)
        {
            int cap = StadiumOf(w, m).Capacity;
            return cap <= 0 ? 1.0 : Math.Max(0, Math.Min(1, (double)m.Attendance / cap));
        }
    }
}
