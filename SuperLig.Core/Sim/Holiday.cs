using System;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// TATİL (karar; tasarım §2.8 "Sezon sonu tatili"): kulübün sezondaki son maçı oynanınca oyuncuları tatile çıkar ve sıradaki sezonun başına kadar (<see cref="Ends"/>) tatilde kalır.
    /// Kulüp tatildedir ⇔ bu sezon en az bir maçı oynanmıştır, çizilmiş oynanmamış maçı yoktur (lig, kupalar, Championship play-off'u, hazırlık maçı) ve süren hiçbir eleme yarışmasında
    /// yoluna devam etmiyordur (turu geçmiş ama sıradaki turu henüz çekilmemiş kulüp tatilde değildir — Avrupa lig evresini ilk sekizde bitirip son 16'yı bekleyen kulüp gibi).
    /// Durum kayıtta tutulmaz: maçlardan her seferinde hesaplanır — ağda her makinede aynı çıkar; yeni sezonun fikstürü kurulunca kendiliğinden biter.
    /// Tatilde antrenman yoktur: kulübün günlük seansları Rest / Rest sayılır (GameSession.SessionsOf — yapay zekâ kulüpleri de), haftalık antrenman takvimi sorulmaz, bireysel antrenman
    /// ilerlemez, hazırlık maçı ayarlanmaz. Kondisyon, maç formu, alan seviyeleri ve taktik aşinalığı dinlenme gününün olağan kurallarıyla değişir. Hiç maçı olmayan kulüp (yarışmalara
    /// girmeyen yabancı kulüp) tatil kuralına girmez.
    /// </summary>
    public static class Holiday
    {
        public static bool On(World w, Club c) => c != null && On(w, c.Id);

        public static bool On(World w, int clubId)
        {
            if (w.Draft != null && w.Draft.Active && !w.Draft.Resolved) return false;
            bool any = false;
            foreach (var m in w.MatchesOf(clubId))
            {
                if (m.HomeClubId != clubId && m.AwayClubId != clubId) continue;
                if (!m.Played) return false;
                any = true;
            }
            if (!any) return false;
            foreach (var e in w.EuroCompetitions) if (e.Stage != EuroStage.Finished && e.Alive(clubId)) return false;
            if (w.FaCup != null && w.FaCup.Stage != CupStage.Finished && w.FaCup.Alive(clubId)) return false;
            if (w.LeagueCup != null && w.LeagueCup.Stage != LeagueCupStage.Finished && w.LeagueCup.Alive(clubId)) return false;
            var po = w.ChampionshipPlayoff;
            if (po != null && po.Stage != PlayoffStage.Finished && po.Alive(clubId)) return false;
            return true;
        }

        /// <summary>Tatilin bittiği gün: sıradaki sezonun başı (1 Temmuz).</summary>
        public static DateTime Ends(World w) => w.Settings.SeasonStart.Date.AddYears(Math.Max(1, w.Calendar.Season));
    }
}
