using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;

namespace SuperLig.Core.WorldGen
{
    /// <summary>
    /// Avrupa kupalarının kurası — draft kapanınca (insan kadroları belli olunca; torbalar Best11'e göre). İki kupa, 36'şar takım; bir kulüp yalnızca birinde oynar.
    ///  · İlk sezon katılımcılar GERÇEK 2026–27 lig evresinin kulüpleridir (oyunun başladığı sezon; kadrolar FM27 verisinden): Şampiyonlar Ligi'nin 36'sı (ChampionsLeagueReal; insan kulüpleri
    ///    ilk sezon girmez) ve Avrupa Ligi'nin 36'sı (EuropaLeagueReal) — Avrupa Ligi'nde insan kulübü sayısı kadar EN ZAYIF gerçek katılımcı (Best11) çıkar, yerlerine insan kulüpleri girer.
    ///  · Veri setinde olmayan gerçek katılımcının yerine: aynı ülkeden veri setindeki en güçlü kulüp (iki kupada da değilse), yoksa 2026–27 Konferans Ligi lig evresinden veri setindeki en güçlü
    ///    (İngiliz olmayan) kulüp (ConferencePool), o da yoksa aday liglerin en güçlü katılmayanı. Gerçek İngiliz katılımcılar ligimizde olmasa da (Championship'te) katılır.
    ///  · Sonraki sezonlarda (RunSeason; karar): her ülkenin iki kupadaki yer sayısı ilk sezonun gerçek dağılımıdır ve hiç değişmez (Quota). Ligi oynanan ülkede yerler ligin bitiş
    ///    sırasından dolar; ligi oynanmayan ülkede en kuvvetli kulüpler arasından kurayla (GameConfig.EuroDrawPoolCl / EuroDrawPoolEl). İngiltere'de Premier League'in sırası ve FA Cup şampiyonu.
    ///  · FA Cup: 3. turdan 64 kulüp — verinin Premier League ve Championship kulüpleri (44) + League One ve League Two'dan kurayla 20 (FaCupReal); ligimizin alanda olmayan kulüpleri girer.
    /// Takvim: ŞL salı, AL perşembe (FA Cup çarşamba, lig pazar). İnsanların kupasının maç günleri takvime olay olarak girer.
    /// </summary>
    public static class EuroDraw
    {
        /// <summary>ÜLKENİN AVRUPA YERLERİ (karar; tasarım §2.5): Champions League ve Europa League'deki yer sayısı ilk sezonun gerçek lig evrelerindeki kulüp sayısıdır
        /// (ChampionsLeagueReal / EuropaLeagueReal) ve her sezon aynıdır — İngiltere 5 + 3, İspanya 5 + 2, Almanya 4 + 2, İtalya 4 + 2, Fransa 3 + 3 …; listelerde olmayan ülkenin yeri yoktur.</summary>
        public static (int cl, int el) Quota(string country)
        {
            int cl = 0, el = 0;
            foreach (var x in ChampionsLeagueReal) if (x.country == country) cl++;
            foreach (var x in EuropaLeagueReal) if (x.country == country) el++;
            return (cl, el);
        }

        /// <summary>Avrupa yeri olan ülkeler, ad sırasıyla.</summary>
        public static List<string> QuotaCountries()
            => ChampionsLeagueReal.Select(x => x.country).Concat(EuropaLeagueReal.Select(x => x.country)).Distinct().OrderBy(c => c, StringComparer.Ordinal).ToList();

        /// <summary>Ligi oynanmayan ülkede kuraya girebilecek kulüp sayısı: Champions League yeri + Europa League yeri + GameConfig.EuroDrawPoolEl (yeri olmayan ülkede 0).</summary>
        public static int PoolSize(string country)
        {
            var (cl, el) = Quota(country);
            return cl + el == 0 ? 0 : cl + el + Math.Max(0, GameConfig.Current.EuroDrawPoolEl);
        }

        /// <summary>KURA HAVUZUNUN KULÜPLERİ — ligi kurulumda seçilmese de dünyaya yüklenenler (karar; tasarım §2.1, §2.5): Avrupa yeri olan her ülkenin birinci kademe liginin en kuvvetli
        /// PoolSize kulübü (lig kataloğunun güç sırasından — LeagueInfo.Strongest). Ligimizin ülkesi dışında. Dönüş: "lig anahtarı|kulüp adı". Oyun dosyasını üreten araç aynı listeyle
        /// lig kataloğundaki kupa kulübü sayılarını hesaplar.</summary>
        public static HashSet<string> PoolClubKeys(IEnumerable<LeagueInfo> catalog, string leagueCountry)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (catalog == null) return set;
            foreach (var li in catalog)
            {
                if (li.Tier != 1 || li.Country == leagueCountry) continue;
                int n = PoolSize(li.Country);
                for (int i = 0; i < n && i < li.Strongest.Count; i++) set.Add(li.Key + "|" + li.Strongest[i]);
            }
            return set;
        }

        /// <summary>Gerçek alanların sezonu (oyunun başladığı sezon) — günlük ve kural metinleri için.</summary>
        public const string RealSeason = "2026–27";

        /// <summary>2026–27 UEFA Şampiyonlar Ligi lig evresi (36; veri setindeki adlarla — Wikipedia "2026–27 UEFA Champions League" ve UEFA'nın lig evresi takımları sayfası). (ad, ülke): ülke yerine geçecek kulüp için.</summary>
        public static readonly (string name, string country)[] ChampionsLeagueReal =
        {
            ("Liverpool", "England"), ("Arsenal", "England"), ("Manchester City", "England"), ("Aston Villa", "England"), ("Manchester United", "England"),
            ("Real Madrid", "Spain"), ("FC Barcelona", "Spain"), ("Atlético de Madrid", "Spain"), ("Real Betis", "Spain"), ("Villarreal CF", "Spain"),
            ("FC Bayern München", "Germany"), ("Borussia Dortmund", "Germany"), ("VfB Stuttgart", "Germany"), ("RB Leipzig", "Germany"),
            ("Inter", "Italy"), ("Napoli", "Italy"), ("Roma", "Italy"), ("Como", "Italy"),
            ("Paris Saint-Germain", "France"), ("Lille", "France"), ("RC Lens", "France"),
            ("Sporting CP", "Portugal"), ("Porto", "Portugal"), ("PSV Eindhoven", "Netherlands"), ("Feyenoord", "Netherlands"),
            ("Club Brugge", "Belgium"), ("Galatasaray", "Turkey"), ("Fenerbahçe", "Turkey"), ("FK Bodø/Glimt", "Norway"), ("Viking FK", "Norway"), ("LASK", "Austria"),
            ("Shakhtar Donetsk", "Ukraine"), ("AEK Athens", "Greece"), ("Slavia Praha", "Czech Republic"), ("ŠK Slovan Bratislava", "Slovakia"), ("Sabah Futbol Klubu", "Azerbaijan"),
        };
        /// <summary>2026–27 UEFA Avrupa Ligi lig evresi (36; Wikipedia "2026–27 UEFA Europa League" ve UEFA'nın lig evresi takımları sayfası).</summary>
        public static readonly (string name, string country)[] EuropaLeagueReal =
        {
            ("AFC Bournemouth", "England"), ("Crystal Palace", "England"), ("Sunderland", "England"),
            ("Juventus", "Italy"), ("AC Milan", "Italy"), ("Olympique Lyon", "France"), ("Olympique Marseille", "France"), ("Rennes", "France"),
            ("Real Sociedad", "Spain"), ("Celta Vigo", "Spain"), ("Bayer Leverkusen", "Germany"), ("TSG Hoffenheim", "Germany"),
            ("Benfica", "Portugal"), ("Sport Clube União Torreense", "Portugal"), ("AZ Alkmaar", "Netherlands"), ("NEC Nijmegen", "Netherlands"),
            ("RSC Anderlecht", "Belgium"), ("Union Saint-Gilloise", "Belgium"), ("Beşiktaş", "Turkey"), ("Olympiacos FC", "Greece"), ("OFI Crete", "Greece"),
            ("Celtic", "Scotland"), ("RB Salzburg", "Austria"), ("SK Sturm Graz", "Austria"), ("Sparta Praha", "Czech Republic"), ("Viktoria Plzeň", "Czech Republic"),
            ("Dinamo Zagreb", "Croatia"), ("Ferencvárosi TC", "Hungary"), ("Jagiellonia", "Poland"), ("Lech Poznań", "Poland"), ("Levski Sofia", "Bulgaria"), ("Lillestrøm SK", "Norway"),
            ("Omonoia Nicosia", "Cyprus"), ("Ararat-Armenia Yerevan", "Armenia"), ("NK Celje", "Slovenia"), ("Hapoel Be'er-Sheva", "Israel"),
        };
        /// <summary>Yedek havuz: 2026–27 UEFA Konferans Ligi lig evresinin veri setinde olan, İngiliz olmayan kulüpleri (UEFA'nın lig evresi takımları sayfası).</summary>
        public static readonly string[] ConferencePool =
        {
            "Atalanta", "Ajax", "AS Monaco", "SC Freiburg", "Braga", "Getafe CF", "Trabzonspor", "Panathinaikos", "FC København", "FK Crvena zvezda Beograd", "FC Twente", "FC Midtjylland", "FC Lugano",
            "FC Nordsjælland", "AGF", "SK Brann", "CSKA Sofia", "KAA Gent", "Sint-Truiden", "Universitatea Craiova", "Heart of Midlothian", "Hajduk Split", "Jablonec", "FC Thun", "Mjällby AIF", "Kuopion Palloseura",
        };

        /// <summary>KUPA KULÜPLERİNİN ADLARI: iki Avrupa kupasının gerçek alanları ve yerine geçecek Konferans Ligi kulüpleri (FA Cup'ın alanı zorunlu liglerin kulüpleridir). Bu kulüpler ligleri kurulumda seçilmese de
        /// A takımları ve alt takımlarıyla dünyaya yüklenir (karar; tasarım §2.1) — kupalar az lig seçilen oyunda da gerçek alanlarıyla oynanır. Oyun dosyasını üreten araç aynı listeyi kullanır
        /// (lig kataloğundaki kupa kulübü sayıları; seçilebilir liglerin dışındaki kupa kulüpleri).</summary>
        public static HashSet<string> CupClubNames()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var x in ChampionsLeagueReal) set.Add(x.name);
            foreach (var x in EuropaLeagueReal) set.Add(x.name);
            foreach (var n in ConferencePool) set.Add(n);
            return set;
        }

        /// <summary>İki kupanın GERÇEK ALANLARI (insan kulüpleri ve Avrupa Ligi'nden çıkarılacak en zayıflar hesaba katılmadan): listelerdeki kulüpler adlarıyla, veri setinde olmayanın yerine
        /// aynı ülkeden en güçlü katılmayan → Konferans Ligi'nin en güçlü katılmayanı → aday liglerin en güçlü katılmayanı (İngiliz kulübü yerine geçmez). Kura (Run) ve kadro korunması
        /// (Entrants — draft kapanışının ikame / takviye / U21 havuzu bu kulüplerden oyuncu almaz) aynı seçimi kullanır.</summary>
        public static (List<Club> cl, List<Club> elReal) Fields(World world, List<string> subLog = null)
        {
            var settings = world.Settings;
            var used = new HashSet<int>();
            Club Find(string name) => world.Clubs.FirstOrDefault(c => !c.IsHuman && !c.PoolOnly && c.PlayerIds.Count >= 11 && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));   // havuz kulübü (eksik kadro) yarışmaya girmez
            Club Substitute((string name, string country) want)
            {
                bool Free(Club c) => c != null && !c.IsHuman && !c.PoolOnly && !used.Contains(c.Id) && c.PlayerIds.Count >= 11 && c.Country != settings.LeagueCountry;
                var pick = world.Clubs.Where(c => Free(c) && c.Country == want.country).OrderByDescending(c => c.Best11(world)).ThenBy(c => c.Id).FirstOrDefault()
                        ?? ConferencePool.Select(Find).Where(Free).OrderByDescending(c => c.Best11(world)).ThenBy(c => c.Id).FirstOrDefault()
                        ?? world.Clubs.Where(c => Free(c) && c.Tier.HasValue).OrderByDescending(c => c.Best11(world)).ThenBy(c => c.Id).FirstOrDefault();
                subLog?.Add($"{want.name} ({want.country}) veri setinde yok → {pick?.Name ?? "—"}{(pick != null ? $" ({pick.Country}, {pick.Best11(world):0.0})" : "")}");
                return pick;
            }
            List<Club> Field((string name, string country)[] list)
            {
                var res = new List<Club>(); var missing = new List<(string, string)>();
                foreach (var w in list) { var c = Find(w.name); if (c != null && used.Add(c.Id)) res.Add(c); else missing.Add(w); }
                foreach (var w in missing) { var c = Substitute(w); if (c != null && used.Add(c.Id)) res.Add(c); }
                return res;
            }
            var cl = Field(ChampionsLeagueReal);   // önce Şampiyonlar Ligi: yerine geçenlerin en güçlüsü ona
            var elReal = Field(EuropaLeagueReal);
            return (cl, elReal);
        }

        /// <summary>İLK SEZONUN YARIŞMALARINDA OYNAYACAK KULÜPLER (kura çekilmeden bilinir): insan kulüpleri, lig, Championship, iki Avrupa kupasının gerçek alanları (Fields), FA Cup'ın gerçek alanı
        /// (FaCupReal) ve Carabao Cup'ın alanı (LeagueCupReal: League One ve League Two'nun bütün kulüpleri). Draft kapanışının ikame / takviye havuzu ve U21 kadroları bu kulüplerden oyuncu almaz (SquadFiller, YouthAcademy — karar: maç oynayan kulüp oyuncu havuzu değildir).</summary>
        public static HashSet<int> Entrants(World world)
        {
            var ids = new HashSet<int>();
            foreach (var c in world.Clubs) if (c.IsHuman || c.InSuperLig || c.InChampionship) ids.Add(c.Id);
            var (cl, elReal) = Fields(world);
            foreach (var c in cl.Concat(elReal)) ids.Add(c.Id);
            foreach (var c in FaCupReal(world, new HashSet<int>(), null)) ids.Add(c.Id);
            foreach (var c in LeagueCupReal(world)) ids.Add(c.Id);
            return ids;
        }

        public static void Run(World world, Func<int, bool> seatOccupied, Action<int, string, string, string> post, int seed)
        {
            var rng = new Random(unchecked(seed * 977 + 4242));
            var settings = world.Settings;
            GameLog.Section($"Avrupa kupaları kurası (draft kapanışı) — gerçek {RealSeason} lig evreleri");
            var humans = world.Clubs.Where(c => c.IsHuman).OrderByDescending(c => c.Best11(world)).ToList();
            var subLog = new List<string>();
            var (cl, elReal) = Fields(world, subLog);   // önce Şampiyonlar Ligi: yerine geçenlerin en güçlüsü ona
            // Avrupa Ligi: insan kulübü sayısı kadar en zayıf gerçek katılımcı çıkar (Best11), yerlerine insan kulüpleri
            int drop = Math.Min(humans.Count, elReal.Count);
            var dropped = elReal.OrderBy(c => c.Best11(world)).ThenBy(c => c.Id).Take(drop).ToList();
            var el = elReal.Except(dropped).Concat(humans).OrderByDescending(c => c.Best11(world)).ToList();
            foreach (var l in subLog) GameLog.Line(l);
            GameLog.Line($"Şampiyonlar Ligi: {cl.Count} kulüp (gerçek {RealSeason} lig evresi; İngiltere'den {string.Join(", ", cl.Where(c => c.Country == settings.LeagueCountry).Select(c => c.Name))})");
            GameLog.Line($"Avrupa Ligi: gerçek {elReal.Count} − en zayıf {drop} ({string.Join(", ", dropped.Select(c => $"{c.Name} {c.Best11(world):0.0}"))}) + {humans.Count} insan kulübü = {el.Count}; iki kupada ortak kulüp yok: {(!cl.Intersect(el).Any() ? "doğru" : "HATA")}");
            if (cl.Count != EuroCompetition.Teams || el.Count != EuroCompetition.Teams) { GameLog.Line($"UYARI: kupa takım sayısı {cl.Count} / {el.Count}, {EuroCompetition.Teams} gerekir — kura atlandı"); return; }

            Create(world, cl, el, rng, post);
            GameLog.Event(world.Calendar.Today, $"Avrupa kupaları kuruldu (gerçek {RealSeason} lig evreleri): {world.ChampionsLeague.Name} 36 kulüp, {world.EuropaLeague.Name} 36 kulüp ({humans.Count} insan; çıkan en zayıf gerçek katılımcılar: {string.Join(", ", dropped.Select(c => c.Name))})");
        }

        /// <summary>SONRAKİ SEZONLARIN AVRUPA KUPALARI (sezon geçişi — GameSession.SeasonRollover; karar, tasarım §2.5 ve §2.9). Her ülkenin iki kupadaki yer sayısı sabittir (Quota).
        ///  · İNGİLTERE (ligimizin ülkesi): Champions League'e biten sezonun Premier League'indeki ilk sıralar (5), Europa League'e FA Cup şampiyonu ve ligde sıradaki kulüpler (toplam 3:
        ///    6. ve 7.; kupa şampiyonu zaten Champions League'deyse ya da yoksa yeri ligde sıradaki kulübe geçer). İnsan kulübü de yalnız lig sırasıyla ya da kupayla girer.
        ///  · LİGİ OYNANAN ÜLKE: yerler birinci kademe ligin biten sezonundaki bitiş sırasından dolar (arşivdeki son tablo — SeasonArchive.Leagues): üst sıralar Champions League'e,
        ///    sonrakiler Europa League'e. Yabancı ülkelerin kupası oynanmaz: kupa yeri ligde sıradaki kulübündür.
        ///  · LİGİ OYNANMAYAN ÜLKE: ülkenin dünyadaki kulüpleri kadro gücüne (Best11) göre dizilir. Champions League yerleri en kuvvetli (yer + GameConfig.EuroDrawPoolCl) kulüp arasından,
        ///    Europa League yerleri en kuvvetli (iki kupanın yerleri + EuroDrawPoolEl) kulüpten Champions League'e çekilmeyenler arasından KURAYLA dolar.
        ///  · DOLMAYAN YER (ülkenin oynanabilir kadrolu kulübü yetmez; veri setinde kulübü olmayan ülke): 2026–27 Konferans Ligi kulüplerinin (ConferencePool) en kuvvetli katılmayanına,
        ///    o da yoksa en kuvvetli katılmayan yabancı kulübe geçer.
        /// Oynanabilir kadro: A takımında en az 11 oyuncu. leagueOrder: biten sezonun lig sırası (kulüpler lig değiştirmeden önce). Kura dünya seed'inden ve sezondan: her kopyada aynı.</summary>
        public static void RunSeason(World world, IList<int> leagueOrder, int? cupWinnerId, Action<int, string, string, string> post, int seed)
        {
            string country = world.Settings.LeagueCountry; var cfg = GameConfig.Current;
            var rng = new Random(unchecked(seed * 977 + 4242 + world.Calendar.Season * 7919));
            var lots = new Random(unchecked(seed * 613 + 77 + world.Calendar.Season * 7919));   // yer kuraları (kupa kurasının sayı dizisinden ayrı)
            GameLog.Section($"Avrupa kupaları kurası — sezon {world.Calendar.Season} ({world.SeasonYear}/{(world.SeasonYear + 1) % 100:00})");
            bool Playable(Club c) => c != null && !c.PoolOnly && c.PlayerIds.Count >= 11;   // havuz kulübü (eksik kadro) yarışmaya girmez

            // ---- İngiltere: lig sırası + FA Cup şampiyonu ----
            var (engQCl, engQEl) = Quota(country);
            var order = leagueOrder.Select(world.GetClub).Where(c => c != null).ToList();
            var engCl = order.Take(engQCl).ToList();
            var cupW = cupWinnerId.HasValue ? world.GetClub(cupWinnerId.Value) : null;
            var engEl = new List<Club>();
            if (cupW != null && engQEl > 0 && !engCl.Contains(cupW)) engEl.Add(cupW);
            foreach (var c in order.Skip(engCl.Count)) { if (engEl.Count >= engQEl) break; if (!engEl.Contains(c)) engEl.Add(c); }
            GameLog.Line($"İngiltere ({engQCl} + {engQEl}): Şampiyonlar Ligi {string.Join(", ", engCl.Select(c => c.Name))}; Avrupa Ligi {string.Join(", ", engEl.Select(c => c.Name))} (FA Cup şampiyonu {cupW?.Name ?? "—"})");

            // ---- Öteki ülkeler: ligi oynandıysa bitiş sırası, oynanmadıysa en kuvvetliler arasından kura ----
            var cl = new List<Club>(engCl); var el = new List<Club>(engEl);
            var used = new HashSet<int>(cl.Concat(el).Select(c => c.Id));
            var arch = world.History.Count > 0 ? world.History[world.History.Count - 1] : null;
            int shortCl = 0, shortEl = 0, byTable = 0, byLot = 0;
            List<Club> Draw(List<Club> pool, int n)
            {
                if (n <= 0) return new List<Club>();
                if (pool.Count <= n) return new List<Club>(pool);
                var bag = new List<Club>(pool);
                for (int i = bag.Count - 1; i > 0; i--) { int j = lots.Next(i + 1); var t = bag[i]; bag[i] = bag[j]; bag[j] = t; }
                return bag.Take(n).OrderByDescending(c => c.Best11(world)).ThenBy(c => c.Id).ToList();
            }
            foreach (var cn in QuotaCountries())
            {
                if (cn == country) continue;
                var (q1, q2) = Quota(cn);
                var ls = arch?.Leagues.Where(x => x.Country == cn && x.Tier == 1 && x.Table.Count > 0).OrderBy(x => x.Key, StringComparer.Ordinal).FirstOrDefault();
                List<Club> c1, c2; string how;
                if (ls != null)
                {
                    var table = ls.Table.Select(r => world.GetClub(r.ClubId)).Where(c => Playable(c) && !c.IsHuman && !used.Contains(c.Id)).ToList();
                    c1 = table.Take(q1).ToList(); c2 = table.Skip(c1.Count).Take(q2).ToList(); how = $"lig sırası — {ls.Name}"; byTable++;
                }
                else
                {
                    var strong = world.Clubs.Where(c => !c.IsHuman && c.Country == cn && Playable(c) && !used.Contains(c.Id)).OrderByDescending(c => c.Best11(world)).ThenBy(c => c.Id).ToList();
                    c1 = Draw(strong.Take(q1 + Math.Max(0, cfg.EuroDrawPoolCl)).ToList(), q1);
                    c2 = Draw(strong.Take(q1 + q2 + Math.Max(0, cfg.EuroDrawPoolEl)).Where(c => !c1.Contains(c)).ToList(), q2);
                    how = $"kura — en kuvvetli {Math.Min(strong.Count, q1 + q2 + Math.Max(0, cfg.EuroDrawPoolEl))} kulüp: {string.Join(", ", strong.Take(q1 + q2 + Math.Max(0, cfg.EuroDrawPoolEl)).Select(c => $"{c.Name} {c.Best11(world):0.0}"))}"; byLot++;
                }
                foreach (var c in c1) { used.Add(c.Id); cl.Add(c); }
                foreach (var c in c2) { used.Add(c.Id); el.Add(c); }
                shortCl += q1 - c1.Count; shortEl += q2 - c2.Count;
                GameLog.Line($"{cn} ({q1} + {q2}; {how}): Şampiyonlar Ligi {(c1.Count == 0 ? "—" : string.Join(", ", c1.Select(c => c.Name)))}; Avrupa Ligi {(c2.Count == 0 ? "—" : string.Join(", ", c2.Select(c => c.Name)))}{(c1.Count < q1 || c2.Count < q2 ? $" — dolmayan yer {q1 - c1.Count} + {q2 - c2.Count}" : "")}");
            }

            // ---- Dolmayan yerler: Konferans Ligi kulüplerinin en kuvvetli katılmayanı, yoksa en kuvvetli katılmayan yabancı kulüp ----
            int needCl = EuroCompetition.Teams - cl.Count, needEl = EuroCompetition.Teams - el.Count;
            if (needCl > 0 || needEl > 0)
            {
                bool Spare(Club c) => c != null && !c.IsHuman && c.Country != country && Playable(c) && !used.Contains(c.Id);
                var conf = new HashSet<string>(ConferencePool, StringComparer.OrdinalIgnoreCase);
                var spare = world.Clubs.Where(c => Spare(c) && conf.Contains(c.Name)).OrderByDescending(c => c.Best11(world)).ThenBy(c => c.Id)
                    .Concat(world.Clubs.Where(c => Spare(c) && !conf.Contains(c.Name)).OrderByDescending(c => c.Best11(world)).ThenBy(c => c.Id)).ToList();
                var filled = new List<string>();
                foreach (var c in spare)
                {
                    if (needCl > 0) { cl.Add(c); needCl--; filled.Add($"{c.Name} ({c.Country}, {c.Best11(world):0.0}) → Şampiyonlar Ligi"); }
                    else if (needEl > 0) { el.Add(c); needEl--; filled.Add($"{c.Name} ({c.Country}, {c.Best11(world):0.0}) → Avrupa Ligi"); }
                    else break;
                    used.Add(c.Id);
                }
                GameLog.Line($"Dolmayan yer {shortCl} + {shortEl}: " + (filled.Count == 0 ? "—" : string.Join("; ", filled)));
            }
            cl = cl.OrderByDescending(c => c.Best11(world)).ThenBy(c => c.Id).ToList();
            el = el.OrderByDescending(c => c.Best11(world)).ThenBy(c => c.Id).ToList();
            GameLog.Line($"Yabancı ülkeler: lig sırasıyla {byTable}, kurayla {byLot}; Şampiyonlar Ligi {cl.Count}, Avrupa Ligi {el.Count} kulüp; iki kupada ortak kulüp yok: {(!cl.Intersect(el).Any() ? "doğru" : "HATA")}");
            if (cl.Count != EuroCompetition.Teams || el.Count != EuroCompetition.Teams) { GameLog.Line($"UYARI: kupa takım sayısı {cl.Count} / {el.Count}, {EuroCompetition.Teams} gerekir — kura atlandı"); world.ChampionsLeague = null; world.EuropaLeague = null; return; }
            Create(world, cl, el, rng, post);
            GameLog.Event(world.Calendar.Today, $"Avrupa kupaları kuruldu (sezon {world.Calendar.Season}): {world.ChampionsLeague.Name} — İngiltere'den {string.Join(", ", engCl.Select(c => c.Name))}; {world.EuropaLeague.Name} — {string.Join(", ", engEl.Select(c => c.Name))}; yabancı ülkelerde lig sırasıyla {byTable}, kurayla {byLot}");
        }

        /// <summary>İki kupayı kurar (36'şar kulüp, güç sırasıyla; tarihler süren sezonun yılına göre — World.SeasonYear), günlüğe torbaları ve maç günlerini yazar, insan kulübü olan her kupanın
        /// maç günlerini takvime ekler ve her insan menajere kendi kupasının kura mesajını yollar (rakipleri satır satır).</summary>
        private static void Create(World world, List<Club> cl, List<Club> el, Random rng, Action<int, string, string, string> post)
        {
            var log = new List<string>();
            world.ChampionsLeague = EuroCompetition.Create(CompetitionKind.ChampionsLeague, cl.Select(c => c.Id).ToList(), id => world.GetClub(id)?.Country, EuroDates.For(world.SeasonYear, DayOfWeek.Tuesday), rng, log);
            world.EuropaLeague = EuroCompetition.Create(CompetitionKind.EuropaLeague, el.Select(c => c.Id).ToList(), id => world.GetClub(id)?.Country, EuroDates.For(world.SeasonYear, DayOfWeek.Thursday), rng, log);
            foreach (var l in log) GameLog.Line(l);

            foreach (var comp in new[] { world.ChampionsLeague, world.EuropaLeague })
            {
                GameLog.Sub($"{comp.Name} — 36 takım, torbalar (Best11'e göre)");
                for (int p = 1; p <= EuroCompetition.Pots; p++)
                    GameLog.Line($"Torba {p}: " + string.Join(", ", comp.ClubIds.Where(id => comp.Pot[id] == p).Select(id => { var c = world.GetClub(id); return $"{c.Name} ({c.Country}, {c.Best11(world):0.0}){(c.IsHuman ? " [insan]" : "")}"; })));
                GameLog.Sub($"{comp.Name} — lig evresi maç günleri");
                for (int md = 1; md <= EuroCompetition.LeagueMatchdays; md++)
                {
                    var ms = comp.League.Where(m => m.Round == md).ToList();
                    GameLog.Line($"{md}. maç günü {ms[0].Date:ddd dd.MM.yyyy}: " + string.Join(" · ", ms.Select(m => $"{world.GetClub(m.HomeClubId).Name} v {world.GetClub(m.AwayClubId).Name}")));
                }
                GameLog.Line($"Eleme: play-off {comp.Dates.Playoff[0]:dd.MM}/{comp.Dates.Playoff[1]:dd.MM} · son 16 {comp.Dates.R16[0]:dd.MM}/{comp.Dates.R16[1]:dd.MM} · çeyrek {comp.Dates.QF[0]:dd.MM}/{comp.Dates.QF[1]:dd.MM} · yarı {comp.Dates.SF[0]:dd.MM}/{comp.Dates.SF[1]:dd.MM} · final {comp.Dates.Final:dd.MM.yyyy}");
            }

            foreach (var e in new[] { world.ChampionsLeague, world.EuropaLeague })
            {
                var mineClubs = world.Clubs.Where(c => c.IsHuman && e.Has(c.Id)).OrderByDescending(c => c.Best11(world)).ThenBy(c => c.Id).ToList();
                if (mineClubs.Count == 0) continue;
                // Takvim: insan kulübü olan kupanın maç günleri ve eleme tarihleri
                for (int md = 1; md <= EuroCompetition.LeagueMatchdays; md++)
                    world.Calendar.Events.Add(new CalendarEvent { Date = e.Dates.League[md - 1], Type = CalendarEventType.EuroMatchDay, Round = md, Text = $"{e.Name} — Matchday {md}" });
                void Ko(string name, DateTime[] d) { world.Calendar.Events.Add(new CalendarEvent { Date = d[0], Type = CalendarEventType.EuroMatchDay, Text = $"{e.Name} — {name}, 1st leg" }); world.Calendar.Events.Add(new CalendarEvent { Date = d[1], Type = CalendarEventType.EuroMatchDay, Text = $"{e.Name} — {name}, 2nd leg" }); }
                Ko("Knockout play-offs", e.Dates.Playoff); Ko("Round of 16", e.Dates.R16); Ko("Quarter-finals", e.Dates.QF); Ko("Semi-finals", e.Dates.SF);
                world.Calendar.Events.Add(new CalendarEvent { Date = e.Dates.Final, Type = CalendarEventType.EuroMatchDay, Text = $"{e.Name} — Final" });
                // Gelen kutusu: her insan menajere kendi rakipleri
                string days = e.Kind == CompetitionKind.ChampionsLeague ? "Matches are on Tuesdays (Europa League Thursdays, FA Cup Wednesdays, league Sundays)." : "Matches are on Thursdays (Champions League Tuesdays, FA Cup Wednesdays, league Sundays).";
                foreach (var h in mineClubs)
                {
                    var mine = e.League.Where(m => m.HomeClubId == h.Id || m.AwayClubId == h.Id).OrderBy(m => m.Round).ToList();
                    string opps = string.Join("\n", mine.Select(m => { bool home = m.HomeClubId == h.Id; var o = world.GetClub(home ? m.AwayClubId : m.HomeClubId); return $"MD{m.Round} · {m.Date:ddd d MMM} · {(home ? "v" : "at")} **{o.Name}** (pot {e.Pot[o.Id]})"; }));   // her maç kendi satırında
                    post(h.Seat, $"{e.Name} draw — pot {e.Pot[h.Id]}",
                        $"**{h.Name}** are in the {e.Name} league phase: 36 clubs, one table, 8 matches against 8 different opponents (two from each pot, one home and one away). " +
                        $"The top 8 go straight to the round of 16, 9th–24th play a two-legged play-off, 25th–36th are out. {days}\n\n**Your fixtures:**\n{opps}\n\nSee Competitions.",
                        Commands.GameSession.CompBannerKey(e.Kind));
                }
            }
            world.Calendar.Events.Sort((a, b) => a.Date.CompareTo(b.Date));
        }

        private static bool FaCupFree(World world, Club c, HashSet<int> used)
        {
            string country = world.Settings.LeagueCountry ?? "";
            return c != null && !c.IsHuman && !c.PoolOnly && !used.Contains(c.Id) && c.PlayerIds.Count >= 11 && c.LeagueKey != null && c.LeagueKey.StartsWith(country) && !c.InSuperLig;
        }

        /// <summary>FA Cup'ın ALANI (ligimizin alanda olmayan kulüpleri eklenmeden, fazlalık düşülmeden) — 3. turun 64 kulübü: ligi Premier League ya da Championship olan yapay zekâ kulüpleri
        /// (Club.LeagueKey — kulübün oynadığı lig; ilk sezonda verinin 20 + 24 kulübü, sonraki sezonlarda çıkan ve düşenlerle değişir: 44 kulüp) ve 2. turdan gelen 20 kulübün yerine
        /// League One'dan GameConfig.FaCupLeagueOne (13), League Two'dan FaCupLeagueTwo (7) kulüp, KURAYLA
        /// (dünya seed'i + sezon: aynı dünyada her çağrıda aynı kulüpler; gerçek 2. tur oyun verisi hazırlanırken oynanmamıştı). Kadrosu 11'den az kulüp girmez; eksik kalan yer en güçlü
        /// katılmayan alt lig kulübüyle dolar. used: alınan kulüpler (doldurulur). Kura (RunFaCup) ve kadro korunması (Entrants) aynı alanı kullanır.</summary>
        public static List<Club> FaCupReal(World world, HashSet<int> used, List<string> subLog)
        {
            var field = new List<Club>(); var cfg = GameConfig.Current;
            string country = world.Settings.LeagueCountry ?? "";
            bool Ok(Club c) => !c.IsHuman && !c.PoolOnly && c.PlayerIds.Count >= 11 && c.LeagueKey != null;
            foreach (var c in world.Clubs.Where(c => Ok(c) && (c.LeagueKey == world.Settings.LeagueKey || c.LeagueKey == country + " - Championship")).OrderBy(c => c.Id)) if (used.Add(c.Id)) field.Add(c);
            int top = field.Count;
            var rng = new Random(unchecked(world.Settings.Seed * 409 + 17 + (world.Calendar.Season - 1) * 7919));
            foreach (var (suffix, want) in new[] { (" - League One", cfg.FaCupLeagueOne), (" - League Two", cfg.FaCupLeagueTwo) })
            {
                var pool = world.Clubs.Where(c => Ok(c) && c.LeagueKey == country + suffix && !used.Contains(c.Id)).OrderBy(c => c.Id).ToList();
                var drawn = pool.OrderBy(_ => rng.Next()).Take(Math.Max(0, want)).OrderBy(c => c.Id).ToList();
                foreach (var c in drawn) if (used.Add(c.Id)) field.Add(c);
                subLog?.Add($"{country}{suffix}: {pool.Count} kulüpten kurayla {drawn.Count} — {string.Join(", ", drawn.Select(c => c.Name))}");
            }
            if (field.Count < DomesticCup.Teams)
                foreach (var c in world.Clubs.Where(c => FaCupFree(world, c, used)).OrderByDescending(c => c.Best11(world)).ThenBy(c => c.Id).ToList()) { if (field.Count >= DomesticCup.Teams) break; if (used.Add(c.Id)) field.Add(c); }
            subLog?.Insert(0, $"Premier League ve Championship: {top} kulüp");
            return field;
        }

        /// <summary>FA Cup kurulumu (draft kapanışı): 3. turun alanı (FaCupReal: verinin Premier League ve Championship kulüpleri + League One ve League Two'dan kurayla 20) + ligimizin alanda olmayan kulüpleri
        /// (insan kulüpleri ve lige alınmış öteki kulüpler); 64'ü aşan kadar en zayıf (Best11) lig dışı gerçek katılımcı düşer — insan kulübü yerine zayıflardan çıkarılır. Seri başı yok: 3. tur kurası
        /// hemen çekilir, sonraki turlar bir önceki tur bitince. Tur günleri takvim olayı (herkes kupada).</summary>
        public static void RunFaCup(World world, Action<int, string, string, string> post, int seed)
        {
            var rng = new Random(unchecked(seed * 613 + 777 + (world.Calendar.Season - 1) * 7919));   // ilk sezonda tohum değişmez
            GameLog.Section($"FA Cup kurası (sezon {world.Calendar.Season}) — 3. tur alanı: Premier League, Championship ve alt liglerden kurayla 20");
            string country = world.Settings.LeagueCountry ?? "";
            var used = new HashSet<int>(); var subLog = new List<string>();
            var field = FaCupReal(world, used, subLog);
            bool Free(Club c) => FaCupFree(world, c, used);
            // Ligimizin alanda olmayan kulüpleri (insanlar; lige alınmış ama gerçek alanda olmayan kulüp) girer; fazlalık kadar en zayıf lig dışı gerçek katılımcı düşer
            var league = world.SuperLigClubs.ToList();
            var added = league.Where(c => used.Add(c.Id)).ToList(); field.AddRange(added);
            var dropped = new List<Club>();
            while (field.Count > DomesticCup.Teams)
            {
                var weakest = field.Where(c => !c.IsHuman && !c.InSuperLig).OrderBy(c => c.Best11(world)).ThenBy(c => c.Id).FirstOrDefault();
                if (weakest == null) break;
                field.Remove(weakest); dropped.Add(weakest);
            }
            if (field.Count < DomesticCup.Teams)   // veri değişirse: en güçlü katılmayan alt lig kulüpleriyle tamamlanır
                foreach (var c in world.Clubs.Where(Free).OrderByDescending(c => c.Best11(world)).ThenBy(c => c.Id)) { if (field.Count >= DomesticCup.Teams) break; if (used.Add(c.Id)) field.Add(c); }
            if (field.Count != DomesticCup.Teams) { GameLog.Line($"UYARI: alan {field.Count} kulüp, {DomesticCup.Teams} gerekir — FA Cup atlandı"); return; }
            var dates = DomesticCup.DefaultDates(world.SeasonYear, world.Fixture.Matches.Max(m => m.Date));
            world.FaCup = DomesticCup.Create(field.Select(c => c.Id).ToList(), dates, rng);
            foreach (var l in subLog) GameLog.Line(l);
            GameLog.Line($"Katılımcılar: alan {field.Count - added.Count + dropped.Count}; lige alınan ve alanda olmayan {added.Count} ({string.Join(", ", added.Select(c => c.Name))}); " +
                         $"düşen en zayıf {dropped.Count} ({string.Join(", ", dropped.Select(c => $"{c.Name} {c.Best11(world):0.0}"))}); {world.Settings.LeagueName} {league.Count}, Championship {field.Count(c => c.InChampionship)}, diğer {field.Count(c => !c.InSuperLig && !c.InChampionship)}");
            GameLog.Line($"Tur günleri: 3. tur {dates[0]:dd.MM.yyyy} · 4. tur {dates[1]:dd.MM} · 5. tur {dates[2]:dd.MM} · çeyrek {dates[3]:dd.MM} · yarı {dates[4]:dd.MM} (Wembley) · final {dates[5]:dd.MM.yyyy} (Wembley, cumartesi)");
            GameLog.Sub("3. tur kurası");
            foreach (var t in world.FaCup.Rounds[0].Ties) GameLog.Line($"{world.GetClub(t.LowId).Name} v {world.GetClub(t.HighId).Name}");
            // Takvim
            string[] names = { "Third round", "Fourth round", "Fifth round", "Quarter-finals", "Semi-finals (Wembley)", "Final (Wembley)" };
            for (int i = 0; i < names.Length; i++) world.Calendar.Events.Add(new CalendarEvent { Date = dates[i], Type = CalendarEventType.CupMatchDay, Round = i + 1, Text = $"{world.FaCup.Name} — {names[i]}" });
            world.Calendar.Events.Sort((a, b) => a.Date.CompareTo(b.Date));
            // Gelen kutusu
            foreach (var h in world.Clubs.Where(c => c.IsHuman))
            {
                var t = world.FaCup.Rounds[0].Ties.First(x => x.LowId == h.Id || x.HighId == h.Id);
                bool home = t.LowId == h.Id; var opp = world.GetClub(home ? t.HighId : t.LowId);
                post(h.Seat, $"{world.FaCup.Name} third round draw: {(home ? "v" : "at")} {opp.Name}",
                    $"64 clubs enter at the third round: all of the Premier League and the Championship and 20 clubs drawn from League One and League Two, the weakest making way for the clubs in our league. " +
                    $"Every round is a single match, no replays — extra time and penalties if level. The semi-finals and the final are played at Wembley (neutral venue), the final on {dates[5]:d MMMM}.\n\n" +
                    $"Third round on **{t.First.Date:d MMMM}**: **{world.GetClub(t.LowId).Name} v {world.GetClub(t.HighId).Name}**. Each round is drawn after the previous one; the first club drawn plays at home. The winner goes into next season's Europa League.",
                    Commands.GameSession.CompBannerKey(CompetitionKind.FaCup));
            }
            GameLog.Event(world.Calendar.Today, $"FA Cup kuruldu: 64 kulüp (Premier League, Championship ve alt liglerden kurayla 20), 3. tur {dates[0]:dd.MM.yyyy}");
        }

        /// <summary>CARABAO CUP'IN ALANI (Sim.LeagueCup): insan kulüpleri ve ligi Premier League, Championship, League One ya da League Two olan oynanabilir yapay zekâ kulüpleri (Club.LeagueKey;
        /// kadrosu 11'den az kulüp ve havuz kulübü girmez). Kura (RunLeagueCup) ve kadro korunması (Entrants) aynı alanı kullanır.</summary>
        public static List<Club> LeagueCupReal(World world)
        {
            string country = world.Settings.LeagueCountry ?? "";
            string l1 = country + " - League One", l2 = country + " - League Two";
            return world.Clubs.Where(c => c.IsHuman || !c.PoolOnly && c.PlayerIds.Count >= 11 && (c.InSuperLig || c.InChampionship || c.LeagueKey == l1 || c.LeagueKey == l2)).OrderBy(c => c.Id).ToList();
        }

        /// <summary>
        /// CARABAO CUP KURULUMU (karar; tasarım §2.5): draft kapanışında ve her sezon geçişinde, Avrupa kupaları ve FA Cup kurulduktan sonra. Alan LeagueCupReal; giriş turları:
        /// 3. tur — insan kulüpleri ve Avrupa kupasında oynayanlar; 2. tur — öteki Premier League kulüpleri ve Premier League'den düşenlerden ligi en iyi bitiren GameConfig.LeagueCupRelegatedByes kulüp
        /// (relegated: lig sırasıyla, üstteki önce; null = ilk sezon → Championship'in kadro gücü en yüksek kulüpleri); 1. tur — kalanlar (Championship, League One, League Two).
        /// 3. tur 32 kulübe denkleşir: 1. turda fazla kulüp varsa kadro gücü en zayıf olanlar kupaya alınmaz. Tur günleri takvim olayıdır (insan kulüplerinin girdiği 3. turdan itibaren);
        /// her insan menajere girdiği tur ve günleri yazılır. Kura dünya seed'i + sezondan: her kopyada aynı.
        /// </summary>
        public static void RunLeagueCup(World world, IList<int> relegated, Action<int, string, string, string> post, int seed)
        {
            var cfg = GameConfig.Current;
            var rng = new Random(unchecked(seed * 467 + 31 + (world.Calendar.Season - 1) * 7919));
            world.LeagueCup = null;
            var dates = LeagueCup.DefaultDates(world.SeasonYear);
            GameLog.Section($"{LeagueCup.DefaultName} kurası (sezon {world.Calendar.Season})");
            if (dates[0].Date <= world.Calendar.Today.Date) { GameLog.Line($"UYARI: 1. tur günü ({dates[0]:dd.MM.yyyy}) geçti — kupa bu sezon kurulmadı"); return; }
            var field = LeagueCupReal(world);
            var euro = new HashSet<int>(world.EuroCompetitions.SelectMany(e => e.ClubIds));
            var third = field.Where(c => c.IsHuman || euro.Contains(c.Id)).ToList();
            var rest = field.Where(c => !third.Contains(c)).ToList();
            int nb = Math.Max(0, cfg.LeagueCupRelegatedByes);
            var byes = relegated != null
                ? relegated.Select(world.GetClub).Where(c => c != null && c.InChampionship && rest.Contains(c)).Take(nb).ToList()
                : rest.Where(c => c.InChampionship).OrderByDescending(c => c.Best11(world)).ThenBy(c => c.Id).Take(nb).ToList();
            var second = rest.Where(c => c.InSuperLig).Concat(byes).ToList();
            var first = rest.Where(c => !c.InSuperLig && !byes.Contains(c)).ToList();
            int target1 = LeagueCup.FirstRoundTarget(second.Count, third.Count);
            var cut = new List<Club>();
            if (first.Count > 2 * target1) { cut = first.OrderBy(c => c.Best11(world)).ThenBy(c => c.Id).Take(first.Count - 2 * target1).ToList(); first = first.Where(c => !cut.Contains(c)).ToList(); }
            world.LeagueCup = LeagueCup.Create(first.Select(c => c.Id).ToList(), second.Select(c => c.Id).ToList(), third.Select(c => c.Id).ToList(), dates, rng);
            var cup = world.LeagueCup; var r1 = cup.Rounds[0];
            GameLog.Line($"Alan {field.Count} kulüp; 1. tur {first.Count} (Championship {first.Count(c => c.InChampionship)}, alt ligler {first.Count(c => !c.InChampionship)}; {r1.Ties.Count} maç, {r1.Byes.Count} bay), 2. turda giren {second.Count} (düşen {string.Join(", ", byes.Select(c => c.Name))}), 3. turda giren {third.Count}; katılmayan {cut.Count}{(cut.Count > 0 ? " (" + string.Join(", ", cut.Select(c => c.Name)) + ")" : "")}");
            GameLog.Line($"Tur günleri: 1. tur {dates[0]:dd.MM.yyyy} · 2. tur {dates[1]:dd.MM} · 3. tur {dates[2]:dd.MM} · 4. tur {dates[3]:dd.MM} · çeyrek {dates[4]:dd.MM} · yarı {dates[5]:dd.MM} / {dates[6]:dd.MM} · final {dates[7]:dd.MM.yyyy} (Wembley)");
            // Takvim: insan kulüplerinin girdiği 3. turdan itibaren
            string n = cup.Name;
            void Ev(DateTime d, string t) => world.Calendar.Events.Add(new CalendarEvent { Date = d, Type = CalendarEventType.CupMatchDay, Text = $"{n} — {t}" });
            Ev(dates[2], "Third round"); Ev(dates[3], "Fourth round"); Ev(dates[4], "Quarter-finals"); Ev(dates[5], "Semi-finals, 1st leg"); Ev(dates[6], "Semi-finals, 2nd leg"); Ev(dates[7], "Final (Wembley)");
            world.Calendar.Events.Sort((a, b) => a.Date.CompareTo(b.Date));
            foreach (var h in world.Clubs.Where(c => c.IsHuman && cup.Has(c.Id)))
                post(h.Seat, $"{n}: you enter in the third round",
                    $"The {n} starts on **{dates[0]:d MMMM}** with the Championship, League One and League Two clubs; the other Premier League clubs join in the second round. " +
                    $"**{h.Name}** enter in the **third round** on **{dates[2]:d MMMM}**, drawn after the second round.\n\n" +
                    $"Every round is a single match, penalties if level; the semi-finals are over two legs. The final is at Wembley on **{dates[7]:d MMMM}**.",
                    Commands.GameSession.CompBannerKey(CompetitionKind.LeagueCup));
            GameLog.Event(world.Calendar.Today, $"{n} kuruldu: {cup.ClubIds.Count} kulüp, 1. tur {dates[0]:dd.MM.yyyy}, final {dates[7]:dd.MM.yyyy}");
        }

        /// <summary>
        /// COMMUNITY SHIELD KURULUMU (karar; tasarım §2.5): Carabao Cup'la aynı anda. Premier League şampiyonu – FA Cup şampiyonu (kupayı da şampiyon aldıysa ya da kupa bitmediyse ligin ikincisi);
        /// leagueOrder: biten sezonun lig sırası (null = ilk sezon → gerçek 2026 eşleşmesi Arsenal – Manchester City; kulüp ligde yoksa ligin kadro gücü en yüksek yapay zekâ kulübü).
        /// Gün: sezonun ilk lig maçından önceki pazar; Wembley. Takvim olayı herkese, mesaj yalnız oynayan insan kulübüne.
        /// </summary>
        public static void RunCommunityShield(World world, IList<int> leagueOrder, int? cupWinnerId, Action<int, string, string, string> post)
        {
            world.CommunityShield = null;
            if (world.Fixture == null || world.Fixture.Matches.Count == 0) return;
            var date = world.Fixture.Matches.Min(m => m.Date).Date.AddDays(-1); while (date.DayOfWeek != DayOfWeek.Sunday) date = date.AddDays(-1);
            GameLog.Section($"{CommunityShield.DefaultName} (sezon {world.Calendar.Season})");
            if (date <= world.Calendar.Today.Date) { GameLog.Line($"UYARI: gün ({date:dd.MM.yyyy}) geçti — bu sezon oynanmaz"); return; }
            bool Ok(Club c) => c != null && (c.IsHuman || !c.PoolOnly && c.PlayerIds.Count >= 11);
            Club champ, other;
            if (leagueOrder == null)
            {
                Club Find(string name) => world.Clubs.FirstOrDefault(c => !c.IsHuman && c.InSuperLig && Ok(c) && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
                Club Strongest(Club not) => world.SuperLigClubs.Where(c => !c.IsHuman && Ok(c) && c != not).OrderByDescending(c => c.Best11(world)).ThenBy(c => c.Id).FirstOrDefault();
                champ = Find("Arsenal"); other = Find("Manchester City");
                champ ??= Strongest(other); other ??= Strongest(champ);
            }
            else
            {
                champ = leagueOrder.Count > 0 ? world.GetClub(leagueOrder[0]) : null;
                var cw = cupWinnerId.HasValue ? world.GetClub(cupWinnerId.Value) : null;
                other = cw != null && cw != champ && Ok(cw) ? cw : leagueOrder.Count > 1 ? world.GetClub(leagueOrder[1]) : null;
            }
            if (!Ok(champ) || !Ok(other) || champ == other) { GameLog.Line("UYARI: iki kulüp bulunamadı — bu sezon oynanmaz"); return; }
            var sh = world.CommunityShield = CommunityShield.Create(champ.Id, other.Id, date);
            GameLog.Line($"{champ.Name} – {other.Name}, {date:dd.MM.yyyy} (Wembley)");
            world.Calendar.Events.Add(new CalendarEvent { Date = date, Type = CalendarEventType.CupMatchDay, Text = $"{sh.Name} (Wembley)" });
            world.Calendar.Events.Sort((a, b) => a.Date.CompareTo(b.Date));
            foreach (var h in new[] { champ, other }.Where(c => c.IsHuman))
            {
                var opp = h == champ ? other : champ;
                post(h.Seat, $"{sh.Name}: v {opp.Name}",
                    $"**{champ.Name} v {other.Name}** at Wembley on **{date:d MMMM}**, the Sunday before the league starts: the league champions against the FA Cup winners. Penalties if level.",
                    Commands.GameSession.CompBannerKey(CompetitionKind.CommunityShield));
            }
        }
    }
}
