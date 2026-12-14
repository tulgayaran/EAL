using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;

namespace SuperLig.Core.WorldGen
{
    /// <summary>
    /// ARKA PLAN LİGLERİNİN KURULUMU (tasarım §2.11). Dünya kurulurken (<see cref="Build"/>) ve her sezon geçişinde (<see cref="NewSeason"/>) çağrılır.
    ///  · HANGİ LİGLER: kurulumda seçilen ve zorunlu ligler — Premier League ve Championship dışında (onlar kendi kodlarıyla oynanır). Seçim verilmeden kurulan dünyada (konsol araçları) oyun
    ///    dosyasının bütün seçilebilir ligleri. Ligi seçilmediği hâlde kupa kulübü olarak yüklenen kulüplerin ligi oynanmaz; dünyada GameConfig.LeagueMinClubs'tan az kulübü olan lig de.
    ///  · KULÜPLER: ligi o lig olan yapay zekâ kulüpleri (Club.LeagueKey — kuruluşta verideki lig; sezon geçişinde çıkan ve düşen kulüpte değişir: Sim.LeagueMoves; lige ya da Championship'e
    ///    alınanlar dışında), kulüp numarası sırasıyla. KADROSU EKSİK KULÜP ELENİR (karar; CanPlay):
    ///    A takımı ve U21'i birlikte GameConfig.LeagueClubMinPlayers'tan (11) az oyunculu ya da LeagueClubMinKeepers'tan (1) az kalecili kulüp lige alınmaz — ligi o kulüp olmadan oynanır; kulüp dünyada
    ///    kalır. (Yapay zekâ kulübü maç kadrosuna U21'inden çağırır: Lineup.AutoPick.) Sezon içinde kalecisiz kalan lig kulübüne kaleci gelir (SquadFiller.KeeperFloor).
    ///  · BİÇİM: devre sayısı ve çıkma – düşme sayıları lig kataloğundan (LeagueInfo); katalog verilmezse ya da ligin kuralı yoksa devre sayısını LeaguePlan.Legs seçer.
    ///  · GÜN: LeaguePlan.AssignDays — Premier League pazar, Championship cumartesi sayılır; kulübü Champions League, Europa League ya da FA Cup'ta oynayan lig kupa gününe ve komşu günlerine konmaz.
    ///    İlk sezon kupaların kurası henüz çekilmemiştir: alanlar kuradan önce de bilinir (EuroDraw.Fields, FaCupReal). Sonraki sezonlarda kuruluş, kupalar kurulduktan sonra çağrılır.
    ///  · FİKSTÜR: Fixture.GenerateLegs; tarihler Premier League'in ilk ve son lig pazarının arasına (LeaguePlan.RoundDates). Kura dünya seed'inden, sezondan ve ligin sırasından.
    /// Hepsi dünyadan deterministiktir: her kopya aynı ligleri, günleri ve fikstürü kurar.
    /// </summary>
    public static class LeagueBuilder
    {
        /// <summary>Kulüp lig maçı oynayabilir mi: A takımında ve U21'inde toplam en az GameConfig.LeagueClubMinPlayers oyuncu ve LeagueClubMinKeepers kaleci.</summary>
        public static bool CanPlay(World world, Club c)
        {
            var cfg = GameConfig.Current; if (c == null || c.PlayerIds.Count + c.YouthPlayerIds.Count < cfg.LeagueClubMinPlayers) return false;
            return Keepers(world, c) >= cfg.LeagueClubMinKeepers;
        }
        /// <summary>Kulübün kalecileri: A takımı ve U21.</summary>
        public static int Keepers(World world, Club c) { int gk = 0; foreach (var p in world.PlayersOf(c)) if (p.IsGoalkeeper) gk++; foreach (var p in world.YouthOf(c)) if (p.IsGoalkeeper) gk++; return gk; }
        /// <summary>Ligin adayları: ligi o lig olan (Club.LeagueKey), lige ya da Championship'e alınmamış yapay zekâ kulüpleri (kulüp numarası sırasıyla).</summary>
        private static List<Club> Candidates(World world, string key) => world.Clubs.Where(c => !c.IsHuman && !c.InSuperLig && !c.InChampionship && c.LeagueKey == key).OrderBy(c => c.Id).ToList();

        /// <summary>Dünya kurulurken: ligler kurulur, günleri ve ilk sezonun fikstürü yazılır. catalog: lig kataloğu (FM27_Ligler.csv) — biçim ve adlar için; null olabilir.</summary>
        public static void Build(World world, IEnumerable<LeagueInfo> catalog)
        {
            var st = world.Settings; var cfg = GameConfig.Current;
            var info = new Dictionary<string, LeagueInfo>(StringComparer.Ordinal);
            if (catalog != null) foreach (var x in catalog) info[x.Key] = x;
            string champKey = (st.LeagueCountry ?? "") + " - Championship";
            HashSet<string> on = null;
            if (st.SelectedLeagues != null) { on = new HashSet<string>(st.RequiredLeagues(), StringComparer.Ordinal); foreach (var k in st.SelectedLeagues) on.Add(k); }
            world.Leagues.Clear();
            foreach (var g in world.Clubs.Where(c => !c.IsHuman && !c.InSuperLig && !c.InChampionship && !string.IsNullOrEmpty(c.LeagueKey) && c.LeagueKey != st.LeagueKey && c.LeagueKey != champKey)
                                         .GroupBy(c => c.LeagueKey).OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                info.TryGetValue(g.Key, out var li);
                if (on != null ? !on.Contains(g.Key) : (li != null && !li.IsSelectable && !li.IsRequired)) continue;   // seçilmeyen ligin kupa kulüpleri
                var all = g.OrderBy(c => c.Id).ToList();
                var clubs = all.Where(c => CanPlay(world, c)).ToList();
                if (clubs.Count < all.Count) GameLog.Line($"{g.Key}: kadrosu eksik, lige alınmayan {string.Join(", ", all.Where(c => !clubs.Contains(c)).Select(c => $"{c.Name} (A takım {c.PlayerIds.Count} + U21 {c.YouthPlayerIds.Count} oyuncu, {Keepers(world, c)} kaleci)"))}");
                if (clubs.Count < Math.Max(2, cfg.LeagueMinClubs)) continue;
                int sep = g.Key.IndexOf(" - ", StringComparison.Ordinal);
                var lg = new League
                {
                    Key = g.Key, Country = li?.Country ?? clubs[0].Country ?? "", Name = !string.IsNullOrEmpty(li?.Name) ? li.Name : sep >= 0 ? g.Key.Substring(sep + 3) : g.Key,
                    Tier = li?.Tier ?? 0, Promotion = li?.Promotion ?? 0, Playoff = li?.Playoff ?? 0, Relegation = li?.Relegation ?? 0,
                };
                lg.Legs = LeaguePlan.Legs(clubs.Count, li?.Legs ?? 0);
                foreach (var c in clubs) lg.ClubIds.Add(c.Id);
                world.Leagues.Add(lg);
            }
            world.LeaguesChanged();
            Schedule(world);
        }

        /// <summary>Sezon geçişi: ligler aynı kalır; her ligin kulüpleri yeniden belirlenir (ligi o lig olan kulüpler — çıkma ve düşme uygulandıktan sonra, Sim.LeagueMoves.Apply; CanPlay kuralı o günkü
        /// kadroyla — kadrosu eksilen kulüp elenir, tamamlanan girer), devre sayısı yeni kulüp sayısına göre, günler yeni sezonun kupa kulüplerine göre yeniden dağıtılır, yeni fikstür çekilir.
        /// Lig ve kupalar kurulduktan sonra çağrılır.</summary>
        public static void NewSeason(World world)
        {
            foreach (var lg in world.Leagues)
            {
                lg.ClubIds.Clear(); foreach (var c in Candidates(world, lg.Key)) if (CanPlay(world, c)) lg.ClubIds.Add(c.Id);
                lg.Legs = LeaguePlan.Legs(lg.ClubIds.Count, lg.Legs);
            }
            world.Leagues.RemoveAll(lg => lg.ClubIds.Count < 2);
            world.LeaguesChanged();
            Schedule(world);
        }

        /// <summary>Günlerin dağıtımı ve fikstür (bkz. sınıf özeti).</summary>
        private static void Schedule(World world)
        {
            if (world.Leagues.Count == 0 || world.Fixture == null || world.Fixture.Matches.Count == 0) return;
            // Hafta içi kupaların kulüpleri: kura çekildiyse yarışmalardan, çekilmediyse alanlardan
            var cl = new HashSet<int>(); var el = new HashSet<int>(); var cup = new HashSet<int>();
            if (world.ChampionsLeague != null || world.EuropaLeague != null)
            {
                if (world.ChampionsLeague != null) foreach (int id in world.ChampionsLeague.ClubIds) cl.Add(id);
                if (world.EuropaLeague != null) foreach (int id in world.EuropaLeague.ClubIds) el.Add(id);
            }
            else { var (f1, f2) = EuroDraw.Fields(world); foreach (var c in f1) cl.Add(c.Id); foreach (var c in f2) el.Add(c.Id); }
            if (world.FaCup != null) foreach (int id in world.FaCup.ClubIds) cup.Add(id);
            else foreach (var c in EuroDraw.FaCupReal(world, new HashSet<int>(), null)) cup.Add(c.Id);
            if (world.LeagueCup != null) foreach (int id in world.LeagueCup.ClubIds) cup.Add(id);
            else foreach (var c in EuroDraw.LeagueCupReal(world)) cup.Add(c.Id);

            var entries = new List<LeaguePlan.Entry>();
            entries.Add(new LeaguePlan.Entry { Key = "*1", Clubs = world.SuperLigClubIds.Count, CatalogLegs = 2, Fixed = DayOfWeek.Sunday });
            if (world.ChampionshipFixture != null) entries.Add(new LeaguePlan.Entry { Key = "*2", Clubs = world.ChampionshipClubIds.Count, CatalogLegs = 2, Fixed = DayOfWeek.Saturday });
            var entryOf = new Dictionary<League, LeaguePlan.Entry>();
            foreach (var lg in world.Leagues)
            {
                var e = new LeaguePlan.Entry { Key = lg.Key, Clubs = lg.ClubIds.Count, CatalogLegs = lg.Legs, ChampionsLeague = lg.ClubIds.Any(cl.Contains), EuropaLeague = lg.ClubIds.Any(el.Contains), DomesticCup = lg.ClubIds.Any(cup.Contains) };
                entries.Add(e); entryOf[lg] = e;
            }
            LeaguePlan.AssignDays(entries);
            DateTime first = world.Fixture.Matches.Min(m => m.Date).Date, last = world.Fixture.Matches.Max(m => m.Date).Date;
            int season = world.Calendar?.Season ?? 1, index = 0, total = 0;
            GameLog.Section($"Arka plan ligleri (sezon {season}): {world.Leagues.Count} lig");
            foreach (var lg in world.Leagues)
            {
                var e = entryOf[lg]; lg.Day = e.Day;
                var dates = LeaguePlan.RoundDates(first, last, lg.Day, e.Rounds, LeaguePlan.AllowedDays(e));
                var rng = new Random(unchecked(world.Settings.Seed * 733 + 91 + (season - 1) * 7919 + index * 31)); index++;
                lg.Fixture = Fixture.GenerateLegs(lg.ClubIds, rng, dates, lg.Legs, CompetitionKind.League);
                total += lg.Fixture.Matches.Count;
                GameLog.Line($"{lg.Key}: {lg.ClubIds.Count} kulüp, {lg.Legs} devre, {lg.Fixture.RoundCount} tur, {lg.Fixture.Matches.Count} maç; gün {lg.Day}{(e.ChampionsLeague ? " · ŞL" : "")}{(e.EuropaLeague ? " · AL" : "")}{(e.DomesticCup ? " · kupa" : "")}; {(dates.Count > 0 ? $"{dates[0]:dd.MM.yyyy} → {dates[dates.Count - 1]:dd.MM.yyyy}" : "—")}");
            }
            var perDay = new int[7]; foreach (var e in entries) perDay[LeaguePlan.Index(e.Day)]++;
            GameLog.Line($"Toplam {total} maç; gün başına lig (Pzt…Paz, Premier League ve Championship dâhil): {string.Join(" · ", perDay)}");
        }
    }
}
