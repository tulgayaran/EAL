using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// ARKA PLAN LİGLERİNİN TAKVİMİ (tasarım §2.11). Kurulumda seçilen ligler haftanın yedi gününe EŞİT SAYIDA LİG düşecek şekilde dağıtılır (karar: hepsi aynı gün oynanırsa gün geçişi
    /// uzar); her lig bütün sezon kendi gününde oynar, maçları o günün gün sonunda arka planda oynanır, tablo ve skorlar haftada bir — pazar gün sonunda — yayımlanır.
    /// KISIT: kulübü hafta içi bir kupada oynayan lig, o kupanın gününe ve komşu günlerine konmaz (kulüp iki gün üst üste oynamaz): Champions League salı, yurt içi kupası çarşamba,
    /// Europa League perşembe. Günü önceden belli ligler (Premier League pazar, Championship cumartesi) dağıtıma girmez, günlerinin sayısına sayılır.
    /// BİÇİM: tek tablo, k devreli; devre sayısı FM27'nin kuralından (katalog: LeagueInfo.Legs), kuralı olmayan ligde kulüp başına maç sayısı GameConfig.LeagueTargetMatches'e en yakın
    /// olacak şekilde. Kulüp sayısı tekse her turda bir kulüp boş geçer.
    /// TARİHLER: sezonun haftaları Premier League'in ilk ve son maç haftası arasıdır (hafta = pazartesi–pazar; son gün ligin pazarı). Tur sayısı hafta sayısını geçmiyorsa turlar haftalara eşit
    /// aralıkla dağılır; geçiyorsa artan turlar ligin gününe en uzak izinli günde, sezona eşit aralıkla yerleşir (hafta içi tur).
    /// Hepsi girdilerden deterministiktir (kura yok): aynı lig seçimi her kopyada aynı takvimi verir.
    /// </summary>
    public static class LeaguePlan
    {
        /// <summary>Hafta içi kupaların günleri (EuroDraw / DomesticCup ile aynı): kısıt bunlardan kurulur.</summary>
        public const DayOfWeek ChampionsLeagueDay = DayOfWeek.Tuesday, DomesticCupDay = DayOfWeek.Wednesday, EuropaLeagueDay = DayOfWeek.Thursday;

        /// <summary>Haftanın günleri takvim sırasıyla (pazartesi ilk, pazar son): hafta, ligin pazarında biter.</summary>
        public static readonly DayOfWeek[] Week = { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday };
        /// <summary>Günün haftadaki sırası: pazartesi 0 … pazar 6.</summary>
        public static int Index(DayOfWeek d) => ((int)d + 6) % 7;

        /// <summary>YAYIM (karar): arka plan liglerinin tablosu, skorları ve fikstürü haftada bir, pazar gün sonunda yayımlanır. Dönüş: bugün ekranda görünen son gün — bugünden önceki son pazar
        /// (pazar günü, o günün gün sonu henüz işlenmediği için bir önceki pazar). Takvimden hesaplanır; kayda girmez.</summary>
        public static DateTime PublishedThrough(DateTime today) { int dow = (int)today.DayOfWeek; return today.Date.AddDays(-(dow == 0 ? 7 : dow)); }

        /// <summary>Bir ligin takvim girdisi ve sonucu.</summary>
        public sealed class Entry
        {
            public string Key = "";
            public int Clubs;
            /// <summary>Katalogdaki devre sayısı (0 = kuralı yok: Legs seçer).</summary>
            public int CatalogLegs;
            /// <summary>Kulüplerinden biri bu hafta içi kupada oynuyor.</summary>
            public bool ChampionsLeague, EuropaLeague, DomesticCup;
            /// <summary>Günü önceden belli lig: dağıtıma girmez, o günün lig sayısına sayılır.</summary>
            public DayOfWeek? Fixed;
            /// <summary>Sonuç: ligin günü.</summary>
            public DayOfWeek Day;
            public int Legs => LeaguePlan.Legs(Clubs, CatalogLegs);
            public int Rounds => LeaguePlan.Rounds(Clubs, Legs);
            /// <summary>Bir turdaki maç sayısı.</summary>
            public int MatchesPerRound => Clubs / 2;
        }

        /// <summary>Devre sayısı: katalogda varsa o; yoksa kulüp başına maç sayısı (devre × (kulüp − 1)) GameConfig.LeagueTargetMatches'e en yakın olan (eşitlikte az devre), 1 … LeagueMaxLegs.</summary>
        public static int Legs(int clubs, int catalogLegs)
        {
            var c = GameConfig.Current; int max = Math.Max(1, c.LeagueMaxLegs);
            if (catalogLegs > 0) return Math.Min(max, catalogLegs);
            if (clubs < 2) return 1;
            int best = 1, bestGap = int.MaxValue;
            for (int k = 1; k <= max; k++) { int gap = Math.Abs(k * (clubs - 1) - c.LeagueTargetMatches); if (gap < bestGap) { bestGap = gap; best = k; } }
            return best;
        }

        /// <summary>Tur sayısı: çift sayıda kulüpte devre × (kulüp − 1); tek sayıda devre × kulüp (her turda bir kulüp boş).</summary>
        public static int Rounds(int clubs, int legs) => clubs < 2 ? 0 : legs * (clubs % 2 == 0 ? clubs - 1 : clubs);

        /// <summary>Ligin oynayabileceği günler (Week sırasıyla): kulübünün oynadığı hafta içi kupanın gününe ve komşu günlerine konmaz. Kupası olmayan lig her gün oynayabilir.</summary>
        public static bool[] AllowedDays(bool championsLeague, bool europaLeague, bool domesticCup)
        {
            var ok = new bool[7]; for (int i = 0; i < 7; i++) ok[i] = true;
            void Block(DayOfWeek cup) { int k = Index(cup); for (int d = -1; d <= 1; d++) ok[(k + d + 7) % 7] = false; }
            if (championsLeague) Block(ChampionsLeagueDay);
            if (domesticCup) Block(DomesticCupDay);
            if (europaLeague) Block(EuropaLeagueDay);
            return ok;
        }
        public static bool[] AllowedDays(Entry e) => AllowedDays(e.ChampionsLeague, e.EuropaLeague, e.DomesticCup);

        /// <summary>
        /// Ligleri günlere dağıtır (Entry.Day yazılır): önce günü belli ligler sayılır; kalanlar en kısıtlıdan (izinli günü az olan) başlayarak, o an EN AZ LİGİ olan izinli güne konur —
        /// eşitlikte o gün en az maçı olan, o da eşitse haftanın erken günü. Sıra girdilerden kurulur (izinli gün sayısı, kulüp sayısı çoktan aza, anahtar): aynı ligler hep aynı günü alır.
        /// </summary>
        public static void AssignDays(IList<Entry> leagues)
        {
            var count = new int[7]; var matches = new int[7];
            foreach (var e in leagues.Where(x => x.Fixed.HasValue)) { e.Day = e.Fixed.Value; int i = Index(e.Day); count[i]++; matches[i] += e.MatchesPerRound; }
            foreach (var e in leagues.Where(x => !x.Fixed.HasValue)
                                     .OrderBy(x => AllowedDays(x).Count(b => b)).ThenByDescending(x => x.Clubs).ThenBy(x => x.Key, StringComparer.Ordinal))
            {
                var ok = AllowedDays(e); int best = -1;
                for (int i = 0; i < 7; i++)
                {
                    if (!ok[i]) continue;
                    if (best < 0 || count[i] < count[best] || (count[i] == count[best] && matches[i] < matches[best])) best = i;
                }
                if (best < 0) best = Index(DayOfWeek.Saturday);   // üç kupada da kulübü olan lig: cumartesi ve pazar izinlidir; buraya düşmez
                e.Day = Week[best]; count[best]++; matches[best] += e.MatchesPerRound;
            }
        }

        /// <summary>
        /// Ligin tur tarihleri (tur r → sonuç[r − 1], artan sırada). <paramref name="firstSunday"/> ve <paramref name="lastSunday"/> Premier League'in ilk ve son maç pazarıdır; hafta w,
        /// firstSunday + 7w pazarında biten pazartesi–pazar haftasıdır. Tur sayısı hafta sayısını geçmiyorsa turlar haftalara eşit aralıkla dağılır (hafta = ⌊r × hafta / tur⌋), her biri ligin
        /// gününde. Geçiyorsa her haftanın günü dolar ve artan turlar hafta içi günde oynanır: ligin gününe en uzak izinli gün (önceki ve sonraki tura en az 2 gün ara; izinli gün yoksa en uzak gün), haftalara
        /// eşit aralıkla. Tur sayısı iki katını da geçerse kalan turlar sezonun sonuna haftalık eklenir.
        /// </summary>
        public static List<DateTime> RoundDates(DateTime firstSunday, DateTime lastSunday, DayOfWeek day, int rounds, bool[] allowed = null)
        {
            var dates = new List<DateTime>();
            if (rounds <= 0) return dates;
            int weeks = Math.Max(1, (int)Math.Round((lastSunday.Date - firstSunday.Date).TotalDays / 7.0) + 1);
            DateTime On(int week, DayOfWeek d) => firstSunday.Date.AddDays(7 * week - (6 - Index(d)));
            if (rounds <= weeks)
            {
                for (int r = 0; r < rounds; r++) dates.Add(On((int)Math.Floor(r * (double)weeks / rounds), day));
                return dates;
            }
            for (int w = 0; w < weeks; w++) dates.Add(On(w, day));
            // hafta içi gün: ligin gününe en uzak gün — önce izinliler arasında
            int k0 = Index(day), mid = -1, midGap = -1;
            for (int pass = 0; pass < 2 && mid < 0; pass++)
                for (int i = 0; i < 7; i++)
                {
                    if (i == k0 || (pass == 0 && allowed != null && !allowed[i])) continue;
                    int gap = Math.Min(Math.Abs(i - k0), 7 - Math.Abs(i - k0)); if (gap < 2) continue;   // dairesel ara: önceki ve sonraki haftanın lig gününe de en az 2 gün
                    if (gap > midGap) { midGap = gap; mid = i; }
                }
            if (mid < 0) mid = (k0 + 3) % 7;
            int extra = Math.Min(rounds - weeks, weeks);
            double step = weeks / (double)(extra + 1);
            var used = new HashSet<int>();
            for (int i = 1; i <= extra; i++)
            {
                int w = Math.Min(weeks - 1, (int)Math.Round(i * step));
                while (used.Contains(w) && w < weeks - 1) w++;
                while (used.Contains(w) && w > 0) w--;
                used.Add(w); dates.Add(On(w, Week[mid]));
            }
            for (int r = dates.Count; r < rounds; r++) dates.Add(On(weeks + (r - 2 * weeks), day));   // iki katını da aşan lig: sezon sonuna haftalık
            dates.Sort();
            return dates;
        }
    }
}
