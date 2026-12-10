using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// SCOUT RAPORLARININ ESKİMESİ (karar — tasarım §5.4 "Raporun eskimesi"). Scoutların getirdiği her raporun bir tarihi vardır (Club.ScoutStamps: kulübün scout listesi — draft'ın bilinen
    /// oyuncuları, draft kapanış günü —, iki haftalık rapor, scout görevi, ön scoutlama); rapor eskidikçe menajerin o oyuncudaki bilgisi kötüleşir:
    ///   • ÖMÜR: raporun ömrü GameConfig.ScoutReportLife aydır ([en az, en çok] = 7–9; rapor başına kurayla, gün duyarlığında — <see cref="NextDecay"/>). Ekranda yazmaz.
    ///   • DÜŞÜŞ: ömür dolunca bilgi BİR KADEME iner (FULL → GOOD → FAIR → POOR; Knowledge.Decay) ve yeni bir ömür başlar — düşüş her ömürde bir kademe sürer; POOR'a inen kayıt durur
    ///     (Decay = DateTime.MaxValue). Scout listesinin kamu derecesi de eskir (liste ilk rapordur). Scoutun inandığı sayılar (Club.ScoutViews) kalır: aralık onların çevresinde genişler.
    ///   • ÜNLÜ YILDIZ ESKİMEZ (karar): scout listesindeki, herkese tam görünen bant A yıldızı (Knowledge.Famous) hep tam bilinir; kaydı durmaz, yıldızlıktan düşerse olağan kurala döner.
    ///   • YENİLEME: oyuncuya yeni rapor gelince (<see cref="Stamp"/>) tarih bugün olur, düşüş sayacı sıfırlanır.
    ///   • UYARI (Scouting › Scout Reports, tarihin yanında — <see cref="Warn"/>): ScoutReportWarnMonths ayı geçen rapor "eskiyor", kademesi düşmüş rapor "eskidi".
    /// Kendi oyuncusu ve kadroda bulunduğu için tanınan oyuncu etkilenmez; kulübe katılan ya da futbolu bırakan oyuncunun kaydı silinir. Yalnız insan kulüpleri (yapay zekâ kamu
    /// derecesiyle görür). Kuralar dünya seed'i + kulüp + oyuncu + günden: her makinede aynı. Kayıtlar kayda (v140), ağ anlık görüntüsüne ve durum özetine girer.
    /// </summary>
    public static class ScoutAge
    {
        private const int Item = 73;   // kura ayırıcı (MoraleModel.Salt)

        /// <summary>Raporlar eskiyor mu: ScoutReportLife'ın en az değeri 0'dan büyük.</summary>
        public static bool On { get { var l = GameConfig.Current.ScoutReportLife; return l != null && l.Length > 0 && l[0] > 0; } }

        /// <summary>Sıradaki kademe düşüşünün günü: from gününden ScoutReportLife[0] ay sonrası ile ScoutReportLife[1] ay sonrası arasında, eşit olasılıkla bir gün (kura: seed + kulüp + oyuncu + gün +
        /// kaçıncı düşüş). Eskime kapalıysa DateTime.MaxValue.</summary>
        public static DateTime NextDecay(World world, Club club, int playerId, DateTime from, int drops)
        {
            if (!On) return DateTime.MaxValue;
            var life = GameConfig.Current.ScoutReportLife; int lo = life[0], hi = life.Length > 1 ? Math.Max(lo, life[1]) : lo;
            DateTime a = from.Date.AddMonths(lo), b = from.Date.AddMonths(hi);
            int span = Math.Max(0, (int)(b - a).TotalDays);
            long day = from.Date.Ticks / TimeSpan.TicksPerDay;
            double u = MoraleModel.Unit(MoraleModel.Salt(world.Settings.Seed, club.Id * 1000003L + playerId, day, Item + drops));
            return a.AddDays(Math.Min(span, (int)Math.Floor(u * (span + 1))));
        }

        /// <summary>YENİ RAPOR: oyuncunun rapor tarihi bugün olur, düşüş sayacı sıfırlanır, ilk düşüşün günü çekilir. Yalnız insan kulübü; kendi oyuncusuna yazılmaz.</summary>
        public static void Stamp(World world, Club club, int playerId)
        {
            if (world == null || club == null || !club.IsHuman) return;
            var p = world.GetPlayer(playerId); if (p == null || (p.ClubId.HasValue && p.ClubId.Value == club.Id)) return;
            var today = world.Calendar.Today.Date;
            club.ScoutStamps[playerId] = new ScoutStamp { Date = today, Decay = NextDecay(world, club, playerId, today, 0), Drops = 0 };
        }

        /// <summary>SCOUT LİSTESİ İLK RAPORDUR (karar; draft kapanınca): kulübün scout listesindeki oyuncular (Club.ScoutedPlayerIds — draft'ın bilinen oyuncuları) bugünün tarihini alır; tarihi olan
        /// oyuncuya dokunulmaz. Dönen: tarih yazılan oyuncu sayısı.</summary>
        public static int StampList(World world, Club club)
        {
            if (world == null || club == null || !club.IsHuman) return 0;
            int n = 0;
            foreach (int id in club.ScoutedPlayerIds.OrderBy(k => k).ToList())
            {
                if (club.ScoutStamps.ContainsKey(id)) continue;
                Stamp(world, club, id); if (club.ScoutStamps.ContainsKey(id)) n++;
            }
            return n;
        }

        /// <summary>GÜN İLERLEDİ: kulübün ömrü dolan raporları bir kademe iner (Knowledge.Decay) ve yeni ömürleri çekilir; en alt banda inen rapor durur, eskimeyen ünlü yıldızın kaydı yeni bir ömürle sürer. Kulübe katılan ya da futbolu bırakan
        /// oyuncunun kaydı silinir. Dönen: bugün kademesi inen oyuncu sayısı. Draft sürerken çalışmaz.</summary>
        public static int Process(World world, Club club, DateTime today)
        {
            if (world == null || club == null || club.ScoutStamps.Count == 0 || Knowledge.DraftPhase(world)) return 0;
            int n = 0;
            foreach (int id in club.ScoutStamps.Keys.OrderBy(k => k).ToList())
            {
                var p = world.GetPlayer(id);
                if (p == null || p.Retired || (p.ClubId.HasValue && p.ClubId.Value == club.Id)) { club.ScoutStamps.Remove(id); continue; }
                var st = club.ScoutStamps[id];
                if (st.Decay > today.Date) continue;
                if (Knowledge.Decay(world, club, p)) { st.Drops++; st.Decay = NextDecay(world, club, id, today, st.Drops); n++; }
                else st.Decay = Knowledge.LevelIndex(world, club, p) > 0 ? NextDecay(world, club, id, today, st.Drops) : DateTime.MaxValue;   // en alt bant: kayıt durur; ünlü yıldız eskimez — sonraki ömürde yeniden bakılır
            }
            return n;
        }

        /// <summary>Raporun uyarı durumu (Scouting › Scout Reports, tarihin yanında): 0 yok · 1 eskiyor (ScoutReportWarnMonths ayı geçti, kademe henüz düşmedi) · 2 eskidi (bu rapordan beri kademe düştü).
        /// İnecek kademesi olmayan raporda (scout bilgisi kamu bilgisini aşmıyor) "eskiyor" uyarısı çıkmaz.</summary>
        public static int Warn(World world, Club club, int playerId)
        {
            if (world == null || club == null || !club.ScoutStamps.TryGetValue(playerId, out var st) || st == null) return 0;
            if (st.Drops > 0) return 2;
            int m = GameConfig.Current.ScoutReportWarnMonths;
            if (!On || m <= 0 || st.Decay == DateTime.MaxValue || world.Calendar.Today.Date < st.Date.AddMonths(m)) return 0;
            return Knowledge.CanDecay(world, club, world.GetPlayer(playerId)) ? 1 : 0;
        }

        /// <summary>ESKİ KAYIT (v141 öncesi — raporların tarihi yoktu; karar): insan kulüplerinin hakkında bilgisi olan oyuncuları kaydın o günkü tarihini alır — raporların hepsi o gün yazılmış sayılır,
        /// ilk düşüş ScoutReportLife ay sonra gelir. Bilgisi olan oyuncu: kulübün scout listesindekiler (draft'ın bilinen oyuncuları), scout görüşü, rapor düzeyi ya da görev ilerlemesi kayıtlı olanlar
        /// ve kulübün tam tanıdığı (KnownPlayerIds) ama kendi oyuncusu olmayan herkes — eski kayıtta tam raporun ayrı kaydı yoktur (scout görüşleri v138'de geldi), o yüzden kulüpten ayrılmış eski
        /// oyuncular da rapor sayılır. Tarihi olan oyuncuya dokunulmaz (v140 kaydında yalnız eksikler yazılır). Dönen: tarih yazılan oyuncu sayısı.</summary>
        public static int StampExisting(World world)
        {
            if (world == null || Knowledge.DraftPhase(world)) return 0;
            int n = 0;
            for (int s = 0; s < World.HumanSeats; s++)
            {
                var club = world.GetHumanClub(s); if (club == null) continue;
                var ids = new SortedSet<int>(club.ScoutViews.Keys);
                foreach (var kv in club.ScoutReports) if (kv.Value > 0) ids.Add(kv.Key);
                foreach (int id in club.ScoutFactors.Keys) ids.Add(id);
                foreach (int id in club.KnownPlayerIds) ids.Add(id);   // tam raporlar (kendi oyuncusu Stamp'te elenir)
                foreach (int id in club.ScoutedPlayerIds) ids.Add(id);   // scout listesi: draft'ın bilinen oyuncuları ilk rapordur
                foreach (int id in ids)
                {
                    if (club.ScoutStamps.ContainsKey(id)) continue;
                    var p = world.GetPlayer(id); if (p == null || p.Retired) continue;
                    Stamp(world, club, id); if (club.ScoutStamps.ContainsKey(id)) n++;
                }
            }
            return n;
        }
    }
}
