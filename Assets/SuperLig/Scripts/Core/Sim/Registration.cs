using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>Kadro kayıt listeleri: lig (Premier Lig / Championship — FA Cup da bu listeyle oynanır), Avrupa (Şampiyonlar / Avrupa Ligi). Cup KULLANILMAZ (karar: FA Cup için ayrı liste yok);
    /// değer kayıt biçimi için durur (Club.Registered[1] eski kayıtta dolu olabilir, okunur ama hiçbir yerde sayılmaz).</summary>
    public enum RegList { League = 0, Cup = 1, Europe = 2 }

    /// <summary>
    /// KADRO KAYDI (FM'in squad registration'ı; insan kulüpleri). İki liste vardır — lig (FA Cup da bu listeyle; karar: kupa için ayrı liste yok) ve Avrupa — ve ikisinde de kural aynıdır: en az RegistrationMin (20), en çok RegistrationMax (25)
    /// A takımı oyuncusu; U21MaxAge (21) yaş ve altındaki oyuncular listede olmadan da oynar (listeye yazılabilirler, yer tutarlar). U21 kadrosundaki gençler A takımına alınmadan zaten oynamaz;
    /// alınınca yaşları gereği kayıtsız oynar. Yapay zekâ kulüplerinde kayıt yoktur (hep uygun).
    ///
    /// SON GÜN: listenin yarışmasının ilk maçından bir gün önce (lig: ligin ilk haftası; Avrupa: lig evresinin ilk günü — kulüp o yarışmada değilse liste yok). O gün kulübün
    /// listesi geçerli değilse (20–25 arası değil) gelen kutusuna MUST RESPOND mesajı düşer ve gün ilerlemez (GameSession.AskRegistrations); liste geçerli olunca mesaj kendiliğinden kapanır.
    /// Otomatik oynatmada (deneme kipi) liste kendiliğinden doldurulur (AutoFill). Son günden sonra liste yalnız TRANSFER PENCERESİ AÇIKKEN değişir (CanEdit); satılan oyuncu her zaman
    /// kendiliğinden düşer, U21'e indirilen de. PENCERE KAPANINCA (kapanış günü, son günün akşamından sonra) son günü geçmiş ve yarışması süren her liste için menajere aynı kilitli soru gelir —
    /// liste geçerli olsa da (GameSession.RegistrationCloseKey): yeni gelenler yazılır, satışla azalan liste U21'den alınan oyuncuyla tamamlanır; soru liste gönderilince kapanır ve liste sıradaki pencereye kadar kilitlenir.
    ///
    /// UYGUNLUK (Eligible): maçın yarışmasının listesinde olan ya da yaşı gereği muaf oyuncu. Kayıtsız oyuncu kadroda olunca kadro sorunu sayılır (Lineup.Problems; maç günü kilidi), AUTO PICK yalnız
    /// uygun oyuncuları seçer (sıradaki maçın yarışmasına göre); hazırlık maçında kayıt aranmaz. Liste henüz geçerli değilken (kayıt yapılmadı) son güne kadar herkes uygundur — oyun başında
    /// AUTO PICK bütün kadrodan seçer. Kadro kaydı Squad › Registration sekmesinde yapılır.
    /// </summary>
    public static class Registration
    {
        /// <summary>Club.Registered dizisinin boyu (kayıt biçimi; Cup yeri dahil).</summary>
        public const int Lists = 3;
        /// <summary>Kullanılan listeler: lig ve Avrupa (FA Cup lig listesiyle).</summary>
        public static readonly RegList[] All = { RegList.League, RegList.Europe };

        public static int Min => Math.Max(0, GameConfig.Current.RegistrationMin);
        public static int Max => Math.Max(Min, GameConfig.Current.RegistrationMax);

        /// <summary>Yarışmanın listesi; hazırlık maçında yok. FA Cup, Carabao Cup ve Community Shield lig listesiyle oynanır.</summary>
        public static RegList? ListFor(CompetitionKind c) => c switch
        {
            CompetitionKind.SuperLig => RegList.League, CompetitionKind.Championship => RegList.League,
            CompetitionKind.FaCup => RegList.League, CompetitionKind.LeagueCup => RegList.League, CompetitionKind.CommunityShield => RegList.League,
            CompetitionKind.ChampionsLeague => RegList.Europe, CompetitionKind.EuropaLeague => RegList.Europe,
            _ => null,
        };

        /// <summary>Listenin ekrandaki adı: kulübün o yarışmasının adı ("Premier League", "FA Cup", "Europa League"); kulüp o yarışmada değilse türün adı.</summary>
        public static string Name(World world, Club club, RegList l)
        {
            var comp = CompetitionOf(world, club, l);
            return comp.HasValue ? EuroCompetition.KindName(comp.Value) : l == RegList.League ? "League" : l == RegList.Cup ? "Cup" : "Europe";
        }

        /// <summary>Kulübün bu listeye bağlı yarışması (lig: Premier Lig ya da Championship; Avrupa: bulunduğu kupa); yoksa null. Cup listesi kullanılmaz → null (liste yok, sorulmaz).</summary>
        public static CompetitionKind? CompetitionOf(World world, Club club, RegList l)
        {
            if (world == null || club == null) return null;
            switch (l)
            {
                case RegList.League: return club.InSuperLig ? CompetitionKind.SuperLig : club.InChampionship ? CompetitionKind.Championship : (CompetitionKind?)null;
                case RegList.Cup: return null;   // FA Cup lig listesiyle oynanır
                default:
                    foreach (var e in world.EuroCompetitions) if (e.Has(club.Id)) return e.Kind;
                    return null;
            }
        }

        /// <summary>Listenin yarışmasındaki ilk maçın tarihi (yarışmanın takvimi: lig 1. hafta, Avrupa lig evresinin 1. günü); kulüp o yarışmada değilse null.</summary>
        public static DateTime? FirstMatch(World world, Club club, RegList l)
        {
            var comp = CompetitionOf(world, club, l); if (comp == null) return null;
            switch (l)
            {
                case RegList.League:
                {
                    var fx = comp == CompetitionKind.SuperLig ? world.Fixture : world.ChampionshipFixture;
                    var ms = fx?.Of(club.Id).ToList(); if (ms == null || ms.Count == 0) return null;
                    return ms.Min(m => m.Date.Date);
                }
                case RegList.Cup: return null;
                default:
                {
                    var e = world.EuroCompetitions.FirstOrDefault(x => x.Has(club.Id));
                    return e?.Dates?.League != null && e.Dates.League.Length > 0 ? e.Dates.League[0].Date : (DateTime?)null;
                }
            }
        }

        /// <summary>Son teslim günü: ilk maçtan bir gün önce; kulüp o yarışmada değilse null (liste yok).</summary>
        public static DateTime? Deadline(World world, Club club, RegList l) { var f = FirstMatch(world, club, l); return f?.AddDays(-1); }

        /// <summary>Kulübün bu listesi var mı (yarışmada mı).</summary>
        public static bool Applies(World world, Club club, RegList l) => club != null && club.IsHuman && Deadline(world, club, l) != null;

        /// <summary>Yaşı gereği muaf: U21MaxAge ve altı listede olmadan oynar.</summary>
        public static bool Exempt(Player p) => p != null && p.Age <= GameConfig.Current.U21MaxAge;

        /// <summary>Listedeki A takımı oyuncuları (listede olup kadroda olmayan sayılmaz).</summary>
        public static int Count(Club club, RegList l) => club.Registered[(int)l].Count(id => club.PlayerIds.Contains(id));

        /// <summary>Liste geçerli mi: Min ≤ sayı ≤ Max.</summary>
        public static bool Valid(Club club, RegList l) { int n = Count(club, l); return n >= Min && n <= Max; }

        /// <summary>Oyuncu bu yarışmada oynayabilir mi: yapay zekâ kulübü, hazırlık maçı ya da yaşı gereği muaf → evet; yoksa listede olmalı. Kulüp o yarışmada değilse (liste yok) → evet.
        /// Kayıt henüz yapılmadıysa (liste geçerli değil — 20'den az) son güne kadar herkes uygun sayılır: oyun başında AUTO PICK bütün kadrodan seçer, Tactics boş kalmaz; liste geçerli olunca
        /// ya da son gün geçince (maç günü) yalnız listedekiler.</summary>
        public static bool Eligible(World world, Club club, Player p, CompetitionKind comp)
        {
            if (club == null || p == null || !club.IsHuman) return true;
            var l = ListFor(comp); if (l == null) return true;
            if (Exempt(p)) return true;
            var d = Deadline(world, club, l.Value); if (d == null) return true;   // kulüp o yarışmada değil
            if (world.Calendar.Today.Date <= d.Value.Date && !Valid(club, l.Value)) return true;   // kayıt henüz yapılmadı: son güne kadar kayıt aranmaz
            return club.Registered[(int)l.Value].Contains(p.Id);
        }

        /// <summary>Liste şu an düzenlenebilir mi: son güne kadar (son gün dâhil) her zaman; sonra yalnız transfer penceresi açıkken ya da bekleyen kayıt sorusu varken (pendingAsk).</summary>
        public static bool CanEdit(World world, Club club, RegList l, bool pendingAsk = false)
        {
            var d = Deadline(world, club, l); if (d == null) return false;
            if (world.Calendar.Today.Date <= d.Value.Date) return true;
            if (pendingAsk) return true;
            return world.Calendar.TransferWindow(world.Calendar.Today).open;
        }

        /// <summary>Listenin yarışması kulüp için bitti mi (oynanmamış maçı kalmadı): bitmişse kayıt sorulmaz.</summary>
        public static bool Finished(World world, Club club, RegList l)
        {
            var comp = CompetitionOf(world, club, l); if (comp == null) return true;
            return !world.MatchesOf(club.Id).Any(m => !m.Played && ListFor(m.Competition) == l);
        }

        /// <summary>Kendiliğinden dolan listenin oyuncuları (uygulamaz; arayüzün AUTO-FILL taslağı ve AutoFill): önce muaf olmayanlar yıldıza göre, sonra muaflar, en çok Max; A takımı Max'tan azsa hepsi.</summary>
        public static List<int> AutoFillIds(World world, Club club)
            => world.PlayersOf(club).OrderBy(p => Exempt(p) ? 1 : 0).ThenByDescending(p => p.BaseStars).ThenByDescending(p => p.Ovr).ThenBy(p => p.Name).Take(Max).Select(p => p.Id).ToList();

        /// <summary>Listeyi kendiliğinden doldurur (otomatik oynatma, boş koltuk, eski kayıt): AutoFillIds.</summary>
        public static void AutoFill(World world, Club club, RegList l)
        {
            var set = club.Registered[(int)l]; set.Clear();
            foreach (var id in AutoFillIds(world, club)) set.Add(id);
        }

        /// <summary>Oyuncu kulüpten ayrılınca ya da U21'e inince bütün listelerden düşer.</summary>
        public static void Remove(Club club, int playerId) { foreach (var s in club.Registered) s.Remove(playerId); }

        /// <summary>Kadroda olmayan id'leri temizler (kayıt yükleme, satış sonrası emniyet).</summary>
        public static void Prune(Club club) { foreach (var s in club.Registered) s.RemoveWhere(id => !club.PlayerIds.Contains(id)); }

        /// <summary>Kayıtsız (listede olmayan ve muaf olmayan) oyuncular — kadro sorunları ve ekran için.</summary>
        public static bool Unregistered(World world, Club club, Player p, CompetitionKind comp) => !Eligible(world, club, p, comp);
    }
}
