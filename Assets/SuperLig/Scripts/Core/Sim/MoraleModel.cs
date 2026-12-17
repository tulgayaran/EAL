using System;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Sim.Matches;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// Oyuncu morali: gizli 0–100 puan (Player.MoralePts), kademe (Player.Morale) bundan türer — Superb ≥ 88 · Very Good ≥ 74 · Good ≥ 58 · Okay ≥ 42 · Poor ≥ 26 · Very Poor altı.
    /// PUANLAR ARALIKTIR (karar: hiçbir puan tek sayı değildir; GameConfig.Morale* — [en az, en çok]): her oyuncu her kalem için KENDİ kurasını çeker (Pick: dünya seed'i + maç + oyuncu + kalem —
    /// deterministik, her makinede aynı). Aynı galibiyet birine +3, ötekine +5 yazar: kadronun morali tek seviyede yürümez (sabit puanlarla bütün oyuncular aynı kademede geziyordu).
    /// Her resmî maçtan sonra kulübün bütün oyuncuları (oynamayan dâhil) sonuçtan etkilenir: galibiyet +3…+5, beraberlik −1…+1, mağlubiyet −5…−3; 3+ farkla ek 0…+2 / −2…−1;
    /// lig maçından sonra puan tablosundaki yer: son 4 sıra −2…0, 15.–16. −1…0, ilk 4 0…+2; üst üste 3+ resmî mağlubiyette her mağlubiyete ek −1…0.
    /// Kişisel (20 dk+ oynayan): maç puanı ≥ 7,5 +1…+3, ≥ 7,0 0…+2, ≤ 6,2 −2…0; gol ya da asist 0…+2; bağırış dengesi olumluysa 0…+2, olumsuzsa −2…0. Oynamayan 22 yaş ve üstü: üst üste 3+ maç
    /// oynayabilecek durumdayken yeterli süre alamayınca her maç −2…0. Hazırlık maçı yalnız sonuca göre 0…±2 (tablo ve seri etkisi yok). Her 3 günde 0…2 puan 62'ye (Good'un ortası) doğru gevşer: seri bitince moral kendiliğinden
    /// toparlanır, galibiyet serisi de sonsuza dek kalmaz.
    /// ÇÖKÜŞ YUMUŞAKTIR (karar): mağlubiyet galibiyetle aynı ağırlıktadır (ortalama ∓4; sabitken +4 / −5), dip sıra ve yenilgi serisi cezaları yarıdır (ortalama −1 ve −0,5; sabitken −2 ve −1) —
    /// dipteki takım kazanınca toparlanabilir (sabitken kazanınca +2, kaybedince −8 alıyordu: zayıf takım sezonun üçte birini Very Poor'da geçiriyordu).
    /// Zorunlu yoklukta ve hazırlıkta süre sayacı değişmez. Maça etkisi (MatchSim.Build): oyuncu başına, maç başına kurayla nitelik çarpanı ve maç başı ruh hali (GameConfig.MoraleFactorMin/Max, MoraleMoodMin/Max).
    /// Oynama süresi mutluluğu (Player.PlayingTimeHappiness) kadro dışı kalma serisinden türer: 0 → Happy (ilk 11'de başladıysa Very Happy), 1–2 → Satisfied, 3–5 → Concerned, 6+ → Unhappy (21 yaş ve altı bir kademe yumuşak).
    /// OYNAMAYAN MUTSUZ OYUNCU (BenchUnhappy: Unhappy ve MoraleBenchAgeFrom yaş ve üstü) — morali takımın gidişinden bağımsız, yaklaşık bir kademe aşağı oturur: oynamadığı her maç MoraleBenchUnhappy (−3…−1);
    /// takımın olumlu payından (galibiyet, farklı galibiyet, üst sıra) yalnız MoraleUnhappyTeamShare (%30–70, maç başına kura) kadarını alır; gevşeme merkezi 62 değil, oyuncuya özgü MoraleUnhappyCenter (50–58).
    /// Kadro dışı cezası (Concerned'ınki de) oyuncuya özgü tabanın (MoraleBenchFloor, 26–34) altına indirmez — oradan aşağısı yalnız takımın sonuçlarından gelir. Oynayınca (20 dk+) hepsi kalkar.
    /// </summary>
    public static class MoraleModel
    {
        public const int Center = 62;

        public static Morale Of(int pts) => pts >= 88 ? Morale.Superb : pts >= 74 ? Morale.VeryGood : pts >= 58 ? Morale.Good : pts >= 42 ? Morale.Okay : pts >= 26 ? Morale.Poor : Morale.VeryPoor;
        /// <summary>Eski kayıt / kademeden puana: kademenin ortası.</summary>
        public static int PtsOf(Morale m) => m switch { Morale.Superb => 94, Morale.VeryGood => 80, Morale.Good => 65, Morale.Okay => 50, Morale.Poor => 33, _ => 15 };

        public static void Set(Player p, int pts)
        {
            if (p.ListUpset || p.PlayUpset || p.RegUpset) pts = Math.Min(pts, Math.Min(Math.Min(ListUpsetCap(p), PlayUpsetCap(p)), RegUpsetCap(p)));   // küskün (listeye kondu / oynatılmıyor / kaydedilmedi): moral tavanı — küskünlüklerin en düşüğü
            p.MoralePts = Math.Max(0, Math.Min(100, pts)); p.Morale = Of(p.MoralePts);
        }

        // ---------- Liste küskünlüğü (GameSession.ListTalks): moral tavanı ----------
        /// <summary>Küskün oyuncunun moral tavanı: Center − Player.ListUpsetDrop (küskün değilse 100). Moral bu tavanın üstüne çıkamaz (Set); galibiyetler ve gevşeme onu ancak tavana kadar yükseltir.</summary>
        public static int ListUpsetCap(Player p) => p.ListUpset ? Center - (int)Math.Round(p.ListUpsetDrop) : 100;

        /// <summary>Oyuncu küser: tavan drop puan düşer ve days günde doğrusal olarak normale döner; moral hemen tavana iner.</summary>
        public static void ListUpsetStart(Player p, int drop, int days)
        {
            p.ListUpsetDrop = Math.Max(0, drop); p.ListUpsetDays = Math.Max(0, days);
            Set(p, p.MoralePts);
        }

        // ---------- Kayıt küskünlüğü (GameSession.RegTalks): moral tavanı, haftalar içinde söner ----------
        /// <summary>Kayıt listesine alınmadığı için küskün oyuncunun moral tavanı: Center − Player.RegUpsetDrop (küskün değilse 100).</summary>
        public static int RegUpsetCap(Player p) => p.RegUpset ? Center - (int)Math.Round(p.RegUpsetDrop) : 100;

        /// <summary>Oyuncu küser (kayıt konuşması, bozulan kayıt sözü): tavan drop puan düşer ve days günde doğrusal olarak normale döner; zaten küsküyse düşüklüğün ve sürenin büyüğü geçerli. Moral hemen tavana iner.</summary>
        public static void RegUpsetStart(Player p, int drop, int days)
        {
            p.RegUpsetDrop = Math.Max(p.RegUpset ? p.RegUpsetDrop : 0, Math.Max(0, drop)); p.RegUpsetDays = Math.Max(p.RegUpsetDays, Math.Max(0, days));
            Set(p, p.MoralePts);
        }

        /// <summary>Kayıt küskünlüğünün günlük sönmesi: tavanın düşüklüğü ve kalan süre birlikte, günde 1 gün, doğrusal; süre bitince tavan kalkar. Zar çekmez.</summary>
        public static void RegUpsetTick(Player p)
        {
            if (!p.RegUpset) return;
            double r = Math.Min(p.RegUpsetDays, 1.0);
            p.RegUpsetDrop -= p.RegUpsetDrop * r / p.RegUpsetDays; p.RegUpsetDays -= r;
            if (p.RegUpsetDays < 1e-6) { p.RegUpsetDays = 0; p.RegUpsetDrop = 0; }
        }

        // ---------- Oynamama küskünlüğü (GameSession.PlayTalks): moral tavanı, yalnız oynadıkça yükselir ----------
        /// <summary>Oynatılmadığı için küskün oyuncunun moral tavanı: Center − Player.PlayUpsetDrop (küskün değilse 100).</summary>
        public static int PlayUpsetCap(Player p) => p.PlayUpset ? Center - (int)Math.Round(p.PlayUpsetDrop) : 100;

        /// <summary>Oyuncu küser (söz verilmedi ya da söz tutulmadı): tavan drop puan düşer ve games maç oynayınca (20+ dk) kalkar — her maçta drop / games puan yükselir; zamanla sönmez.
        /// Zaten küsküyse düşüklüğün büyüğü geçerli olur. Moral hemen tavana iner.</summary>
        public static void PlayUpsetStart(Player p, int drop, int games)
        {
            double d = Math.Max(p.PlayUpsetDrop, Math.Max(0, drop));
            p.PlayUpsetDrop = d; p.PlayUpsetStep = d / Math.Max(1, games);
            Set(p, p.MoralePts);
        }

        /// <summary>Küskün oyuncu resmî maçta oynadı (20+ dk): tavan bir basamak yükselir; düşüklük bitince tavan kalkar.</summary>
        public static void PlayUpsetOnAppearance(Player p)
        {
            if (!p.PlayUpset) return;
            p.PlayUpsetDrop -= p.PlayUpsetStep;
            if (p.PlayUpsetDrop < 0.01 || p.PlayUpsetStep <= 0) { p.PlayUpsetDrop = 0; p.PlayUpsetStep = 0; }
        }

        /// <summary>Günlük sönme: tavanın düşüklüğü ve kalan süre birlikte, doğrusal — oyuncu bir listedeyken (transfer ya da kiralık) günde 1 gün, listede değilken GameConfig.ListUpsetOffListSpeed gün
        /// (listeden çıkarılan oyuncu daha çabuk toparlanır; yeniden listeye konursa olağan hıza döner). Süre bitince tavan kalkar. Zar çekmez.</summary>
        public static void ListUpsetTick(Player p)
        {
            if (!p.ListUpset) return;
            double r = Math.Min(p.ListUpsetDays, p.TransferListed || p.LoanListed ? 1.0 : Math.Max(1.0, GameConfig.Current.ListUpsetOffListSpeed));
            p.ListUpsetDrop -= p.ListUpsetDrop * r / p.ListUpsetDays; p.ListUpsetDays -= r;
            if (p.ListUpsetDays < 1e-6) { p.ListUpsetDays = 0; p.ListUpsetDrop = 0; }
        }

        /// <summary>Süper Lig'de oynanmış maçlara göre sıra (1 = lider): puan, averaj, atılan gol, ad. Ligde değilse 0.</summary>
        public static int LeagueRank(World w, int clubId)
        {
            if (!w.SuperLigClubIds.Contains(clubId)) return 0;
            var pts = w.SuperLigClubIds.ToDictionary(id => id, id => (p: 0, gd: 0, gf: 0));
            foreach (var m in w.Fixture.Matches)
            {
                if (!m.Played || !pts.ContainsKey(m.HomeClubId) || !pts.ContainsKey(m.AwayClubId)) continue;
                var h = pts[m.HomeClubId]; var a = pts[m.AwayClubId];
                int hp = m.HomeGoals > m.AwayGoals ? 3 : m.HomeGoals == m.AwayGoals ? 1 : 0, ap = m.AwayGoals > m.HomeGoals ? 3 : m.HomeGoals == m.AwayGoals ? 1 : 0;
                pts[m.HomeClubId] = (h.p + hp, h.gd + m.HomeGoals - m.AwayGoals, h.gf + m.HomeGoals);
                pts[m.AwayClubId] = (a.p + ap, a.gd + m.AwayGoals - m.HomeGoals, a.gf + m.AwayGoals);
            }
            var order = pts.OrderByDescending(kv => kv.Value.p).ThenByDescending(kv => kv.Value.gd).ThenByDescending(kv => kv.Value.gf).ThenBy(kv => w.GetClub(kv.Key)?.Name).Select(kv => kv.Key).ToList();
            return order.IndexOf(clubId) + 1;
        }

        // ---------- Kura (aralıktan puan): deterministik karma — System.Random değil (yakın seed'lerde ilk çekilişler birbirine bağlı çıkar; ayırma da gerektirmez) ----------
        private static ulong Hash(ulong x) { ulong z = unchecked(x + 0x9E3779B97F4A7C15UL); z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL); z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL); return z ^ (z >> 31); }
        /// <summary>Kuranın tuzu: tohum ve en çok üç ayırıcı (maç, oyuncu, kalem) art arda karılır.</summary>
        public static long Salt(long seed, long a, long b = 0, long c = 0) => unchecked((long)Hash(Hash(Hash(Hash((ulong)seed) ^ (ulong)a) ^ (ulong)b) ^ (ulong)c));
        /// <summary>Aralıktan tam sayı [en az, en çok] (iki uç dâhil; tek değerli dizi o değeri, boş dizi 0 verir).</summary>
        public static int Pick(int[] range, long salt)
        {
            if (range == null || range.Length == 0) return 0;
            int lo = range[0], hi = range.Length > 1 ? range[1] : range[0]; if (hi < lo) { int t = lo; lo = hi; hi = t; }
            return lo + (int)(Hash(unchecked((ulong)salt)) % (ulong)(hi - lo + 1));
        }
        /// <summary>[0, 1) kura.</summary>
        public static double Unit(long salt) => (Hash(unchecked((ulong)salt)) >> 11) * (1.0 / 9007199254740992.0);
        /// <summary>Kademenin [en az, en çok] aralığından değer (diziler kademe sırasıyla: Very Poor … Superb); dizi yoksa fallback.</summary>
        public static double Band(double[] min, double[] max, Morale m, double u, double fallback)
        {
            int i = (int)m; if (min == null || max == null || i < 0 || i >= min.Length || i >= max.Length) return fallback;
            return min[i] + (max[i] - min[i]) * Math.Max(0, Math.Min(1, u));
        }
        // kalem numaraları (tuzun son ayırıcısı)
        private const int ItResult = 1, ItMargin = 2, ItTable = 3, ItStreak = 4, ItRating = 5, ItGoal = 6, ItShout = 7, ItBench = 8, ItRelax = 9, ItShare = 10, ItCenter = 11, ItFloor = 12;
        /// <summary>Liste konuşmasının kura kalemleri (GameSession.ListTalks): konuşmaya gelme · geliş günü · küsme · tavanın düşüşü · süre.</summary>
        public const int ItListTalk = 20, ItListDelay = 21, ItListUpset = 22, ItListDrop = 23, ItListDays = 24;
        /// <summary>Oynama süresi konuşmasının kura kalemleri (GameSession.PlayTalks): konuşmaya gelme · geliş günü · küsme · tavanın düşüşü · toparlanma maçı · bozulan sözün düşüşü · tutulan sözün artışı · bekleme süresi.</summary>
        public const int ItPlayTalk = 30, ItPlayDelay = 31, ItPlayUpset = 32, ItPlayDrop = 33, ItPlayGames = 34, ItPromiseBroken = 35, ItPromiseKept = 36, ItPlayWait = 37;
        /// <summary>Kayıt konuşmasının kura kalemleri (GameSession.RegTalks): geliş günü · sözü kabul · küsme · tavanın düşüşü · süre · bozulan sözün düşüşü.</summary>
        public const int ItRegDelay = 40, ItRegAccept = 41, ItRegUpset = 42, ItRegDrop = 43, ItRegDays = 44, ItRegBroken = 45;
        /// <summary>Oynama süresi mutluluğunun eşikleri (üst üste oynamadığı resmî maç, BenchRunFelt): UnhappyRun ve üstü Unhappy, ConcernedRun ve üstü Concerned.</summary>
        public const int UnhappyRun = 6, ConcernedRun = 3;
        /// <summary>Oyuncunun hissettiği kadro dışı serisi: 21 yaş ve altı iki maç toleranslıdır (BenchRun − 2).</summary>
        public static int BenchRunFelt(Player p) => p.Age <= 21 ? Math.Max(0, p.BenchRun - 2) : p.BenchRun;
        /// <summary>Aralıktan ondalık değer [en az, en çok] (tek değerli dizi o değeri, boş dizi fallback verir).</summary>
        public static double PickD(double[] range, long salt, double fallback)
        {
            if (range == null || range.Length == 0) return fallback;
            double lo = range[0], hi = range.Length > 1 ? range[1] : range[0];
            return lo + (hi - lo) * Unit(salt);
        }

        /// <summary>Oynama süresinden mutsuz ve kadro dışı cezasının yaşında (MoraleBenchAgeFrom ve üstü): morali takımdan ayrışan oyuncu.</summary>
        public static bool BenchUnhappy(Player p) => p != null && p.PlayingTimeHappiness == Happiness.Unhappy && p.Age >= GameConfig.Current.MoraleBenchAgeFrom;
        /// <summary>Gevşemenin merkezi: olağan 62; oynamayan mutsuz oyuncuda oyuncuya özgü (dünya seed'i + oyuncu) MoraleUnhappyCenter aralığından.</summary>
        public static int CenterOf(Player p, int seed) => BenchUnhappy(p) ? Pick(GameConfig.Current.MoraleUnhappyCenter, Salt(seed, p.Id, ItCenter)) : Center;
        /// <summary>Kadro dışı cezasının tabanı: oyuncuya özgü (dünya seed'i + oyuncu) MoraleBenchFloor aralığından — ceza morali bunun altına indirmez.</summary>
        public static int BenchFloorOf(Player p, int seed) => Pick(GameConfig.Current.MoraleBenchFloor, Salt(seed, p.Id, ItFloor));

        /// <summary>Maçın tuzu: dünya seed'i + ev sahibi / deplasman + gün + yarışma.</summary>
        public static long MatchSalt(World w, Match m) => Salt(w.Settings.Seed, m.HomeClubId * 100003L + m.AwayClubId, m.Date.Ticks / TimeSpan.TicksPerDay, (int)m.Competition);

        // Oyunda şehir veya rekabet kimliği yok. Yalnız açıkça tanımlı kulüp
        // eşleşmelerini say; aynı ligde oynamak veya adı benzemek yeterli değil.
        private static readonly (string a, string b)[] LocalRivals =
        {
            ("Arsenal", "Tottenham Hotspur"), ("Everton", "Liverpool"),
            ("Manchester City", "Manchester United"), ("Newcastle United", "Sunderland"),
            ("Chelsea", "Fulham"), ("Brentford", "Fulham"), ("West Ham United", "Millwall"),
            ("Aston Villa", "Birmingham City"), ("Sheffield United", "Sheffield Wednesday"),
            ("West Bromwich Albion", "Wolverhampton Wanderers"),
            ("Beşiktaş", "Fenerbahçe"), ("Beşiktaş", "Galatasaray"), ("Fenerbahçe", "Galatasaray"),
            ("Celtic", "Rangers"), ("AC Milan", "Inter"), ("Lazio", "Roma"), ("Juventus", "Torino"),
            ("Benfica", "Sporting CP"), ("Atlético de Madrid", "Real Madrid")
        };

        public static bool IsDerby(Club first, Club second)
        {
            if (first == null || second == null || first.Country != second.Country) return false;
            foreach (var (a, b) in LocalRivals)
                if ((first.Name == a && second.Name == b) || (first.Name == b && second.Name == a)) return true;
            return false;
        }

        internal enum PlayingTime { Unavailable, Short, Appearance }

        // Aynı karar hem moral hem de süre sözü için geçerli. Maç sonucu uygulandığında
        // yeni kartlar zaten yazılmıştır. Bu maçta oynayana sonraki maçın cezasını uygulama.
        internal static PlayingTime Participation(Player p, Match m, PlayerMatch line, int seconds)
        {
            bool played = line != null && line.Played;
            if (played && line.MinutesPlayed(seconds) >= GameConfig.Current.MoraleMinMinutes)
                return PlayingTime.Appearance;
            if (p.Injured || (!played && p.BanFor(m.Competition) > 0) ||
                (played && (line.Injury.HasValue || line.Red)))
                return PlayingTime.Unavailable;
            return PlayingTime.Short;
        }

        /// <summary>Maç sonucu işlendikten sonra (maç Played, skor yazılmış) iki kulübün oyuncularının moralini günceller — her oyuncu her kalemi kendi kurasıyla alır (GameConfig.Morale* aralıkları).</summary>
        public static void AfterMatch(World w, Match m, MatchReport r)
        {
            var c = GameConfig.Current; long ms = MatchSalt(w, m);
            bool friendly = m.Competition == CompetitionKind.Friendly;
            for (int team = 0; team < 2; team++)
            {
                var club = w.GetClub(team == 0 ? m.HomeClubId : m.AwayClubId); if (club == null) continue;
                int gf = team == 0 ? r.HomeGoals : r.AwayGoals, ga = team == 0 ? r.AwayGoals : r.HomeGoals, diff = gf - ga;
                int tableKind = 0;   // −2 dip sıralar · −1 onların üstü · +1 ilk sıralar
                if (m.Competition == CompetitionKind.SuperLig)
                {
                    int rank = LeagueRank(w, club.Id), n = w.SuperLigClubIds.Count;
                    if (rank > 0) tableKind = rank > n - c.MoraleTableBottomSpots ? -2 : rank > n - c.MoraleTableBottomSpots - c.MoraleTableLowSpots ? -1 : rank <= c.MoraleTableTopSpots ? 1 : 0;
                }
                if (!friendly) club.LossRun = diff < 0 ? club.LossRun + 1 : 0;
                bool streak = !friendly && diff < 0 && club.LossRun >= c.MoraleLossStreakFrom;
                int shout = Math.Sign(r.ShoutScore[team]);
                var calls = shout == 0 ? null : r.Events.Where(e => e.Team == team &&
                    e.Type == MatchEventType.Shout && e.Success == (shout > 0)).ToArray();   // menajerin bağırışları: olumlu karşılananlar olumsuzlardan çoksa +, azsa − (MatchSim.ApplyShout)
                var played = r.Players.Where(pm => pm.Team == team).ToDictionary(pm => pm.PlayerId);
                foreach (var p in w.PlayersOf(club))
                {
                    long ps = Salt(ms, p.Id); int tp, d = 0, bench = 0;   // tp: takımın payı (sonuç, fark, tablo, seri) · d: kişisel · bench: kadro dışı cezası
                    if (friendly) tp = Math.Sign(diff) * Pick(c.MoraleFriendly, Salt(ps, ItResult));
                    else
                    {
                        tp = Pick(diff > 0 ? c.MoraleWin : diff == 0 ? c.MoraleDraw : c.MoraleLoss, Salt(ps, ItResult));
                        if (Math.Abs(diff) >= c.MoraleBigMargin) tp += Pick(diff > 0 ? c.MoraleBigWin : c.MoraleBigLoss, Salt(ps, ItMargin));
                        if (tableKind != 0) tp += Pick(tableKind == -2 ? c.MoraleTableBottom : tableKind == -1 ? c.MoraleTableLow : c.MoraleTableTop, Salt(ps, ItTable));
                        if (streak) tp += Pick(c.MoraleLossStreak, Salt(ps, ItStreak));
                    }
                    played.TryGetValue(p.Id, out var pm);
                    var time = Participation(p, m, pm, r.TotalSeconds);
                    if (!friendly && time == PlayingTime.Appearance)
                    {
                        if (pm.Rating >= c.MoraleRatingHighFrom) d += Pick(c.MoraleRatingHigh, Salt(ps, ItRating));
                        else if (pm.Rating >= c.MoraleRatingGoodFrom) d += Pick(c.MoraleRatingGood, Salt(ps, ItRating));
                        else if (pm.Rating <= c.MoraleRatingLowTo) d += Pick(c.MoraleRatingLow, Salt(ps, ItRating));
                        if (pm.Goals + pm.Assists > 0) d += Pick(c.MoraleGoalAssist, Salt(ps, ItGoal));
                        if (calls != null && calls.Any(e => e.Second >= pm.OnSecond &&
                            (pm.OffSecond < 0 || e.Second < pm.OffSecond)))
                            d += shout * Pick(c.MoraleShout, Salt(ps, ItShout));
                        p.BenchRun = 0;
                        p.PlayingTimeHappiness = pm.Started ? Happiness.VeryHappy : Happiness.Happy;
                    }
                    else if (!friendly && time == PlayingTime.Short)
                    {
                        p.BenchRun++;
                        int run = BenchRunFelt(p);
                        p.PlayingTimeHappiness = run >= UnhappyRun ? Happiness.Unhappy : run >= ConcernedRun ? Happiness.Concerned : Happiness.Satisfied;
                        if (p.BenchRun >= c.MoraleBenchRunFrom && p.Age >= c.MoraleBenchAgeFrom)
                        {
                            bench = Pick(BenchUnhappy(p) ? c.MoraleBenchUnhappy : c.MoraleBench, Salt(ps, ItBench));
                            if (bench < 0) bench = Math.Max(bench, Math.Min(0, BenchFloorOf(p, w.Settings.Seed) - p.MoralePts));   // ceza tabanın altına indirmez
                        }
                    }
                    // oynamayan mutsuz oyuncu takımın olumlu payından azını alır (olumsuz pay tamdır)
                    if (tp > 0 && BenchUnhappy(p)) tp = (int)Math.Round(tp * PickD(c.MoraleUnhappyTeamShare, Salt(ps, ItShare), 1.0));
                    Set(p, p.MoralePts + tp + d + bench);
                }
            }
        }

        /// <summary>Günlük gevşeme: GameConfig.MoraleRelaxDays günde bir, MoraleRelax aralığından çekilen puan kadar merkeze doğru (olağan 62; oynamayan mutsuz oyuncuda CenterOf) — merkezi aşmaz.
        /// Kura dünya seed'i + oyuncu + günden.</summary>
        public static void Daily(Player p, int dayIndex, int seed)
        {
            var c = GameConfig.Current; int every = Math.Max(1, c.MoraleRelaxDays);
            if (dayIndex % every != 0) return;
            int center = CenterOf(p, seed); if (p.MoralePts == center) return;
            int step = Math.Max(0, Pick(c.MoraleRelax, Salt(seed, p.Id, dayIndex, ItRelax))); if (step == 0) return;
            Set(p, p.MoralePts < center ? Math.Min(center, p.MoralePts + step) : Math.Max(center, p.MoralePts - step));
        }
    }
}
