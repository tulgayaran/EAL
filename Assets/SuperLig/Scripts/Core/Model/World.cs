using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Sim;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Oyun dünyasının tamamı. Ağ modelinde yalnızca host'ta yaşar; istemciler görünüm alır.
    /// Tüm oyun durumu buradan erişilir; UI doğrudan değiştirmez, komutlar üzerinden değiştirir.
    /// </summary>
    public sealed class World
    {
        /// <summary>En çok insan koltuğu (diziler bu boyda). Gerçek oyuncu sayısı Settings.HumanCount (1–4; 1 = tek kişilik oyun).</summary>
        public const int HumanSeats = 5;   // en çok 5 insan menajer (çevrimiçi); çevrimdışı oyun tek koltuk
        public const int SuperLigSize = 20;
        public int HumanCount => Settings.HumanCount;

        public WorldSettings Settings { get; set; } = new WorldSettings();

        private readonly Dictionary<int, Player> _players = new Dictionary<int, Player>();
        private readonly Dictionary<int, Club> _clubs = new Dictionary<int, Club>();

        // Dolaşma sırası her zaman id sırası (ağ/kayıt determinizmi: CSV'den kurulan dünya ile anlık görüntüden kurulan dünya aynı sırada dolaşır;
        // rastgele seçimler ve eşitlik bozmalar sıraya bağlı olduğundan farklı sıra farklı sonuç verirdi). Sıralı liste ekleme/çıkarmada yenilenir.
        private List<Player> _playersSorted;
        private List<Club> _clubsSorted;
        public IReadOnlyCollection<Player> Players => _playersSorted ??= _players.Values.OrderBy(p => p.Id).ToList();
        public IReadOnlyCollection<Club> Clubs => _clubsSorted ??= _clubs.Values.OrderBy(c => c.Id).ToList();

        /// <summary>Ligdeki (Premier League) 20 kulübün id'leri: insan kulüpleri + garanti 15 + yedek torbadan kurayla gelenler. Ad tarihseldir (lig eskiden Süper Lig'di): InSuperLig / SuperLigClubIds "ligde" demektir.</summary>
        public List<int> SuperLigClubIds { get; } = new List<int>();
        /// <summary>Championship (bir alt lig, 24 kulüp): lige giremeyen yedek kulüpler + veri setinde Premier League'de olup lige alınmayanlar + veri setinin Championship kulüplerinden en güçlüler. Yapay zekâ oynar; sezon sonunda lige çıkma ve ligden düşme buradan (Sim.Promotion: ilk iki + play-off kazananı çıkar, ligin son üç yapay zekâ kulübü düşer).</summary>
        public List<int> ChampionshipClubIds { get; } = new List<int>();
        /// <summary>Championship fikstürü (24 takım, 46 tur; cumartesi + gerektiğinde salı). Yalnız yapay zekâ kulüpleri; gün sonunda ligle aynı motorla oynanır, Competitions'tan izlenir.</summary>
        public Fixture ChampionshipFixture { get; set; }
        /// <summary>Championship play-off'u (Sim.ChampionshipPlayoff): Championship'in lig maçları bitince kurulur (3.–6.; yarı finaller iki ayak, final Wembley); kazanan üçüncü çıkan kulüptür. null: henüz kurulmadı.</summary>
        public ChampionshipPlayoff ChampionshipPlayoff { get; set; }

        public GameCalendar Calendar { get; set; } = new GameCalendar();
        /// <summary>Süren sezonun başı (1 Temmuz). Settings.SeasonStart İLK sezonun başıdır ve gün indeksinin sıfırıdır — oyun boyunca değişmez (gün indeksi ↔ tarih çevrimleri onu kullanır);
        /// sezon n'in başı ondan n − 1 yıl sonradır.</summary>
        public DateTime SeasonStartDate => Settings.SeasonStart.Date.AddYears(Math.Max(1, Calendar?.Season ?? 1) - 1);
        /// <summary>Süren sezonun başladığı yıl (2026/27 sezonunda 2026): sözleşme bitiş yılı, Avrupa ve FA Cup tarihleri, sezon etiketi bundan.</summary>
        public int SeasonYear => SeasonStartDate.Year;
        /// <summary>Süren sezonun etiketi ("2026/27").</summary>
        public string SeasonLabel => $"{SeasonYear}/{(SeasonYear + 1) % 100:00}";
        /// <summary>Verilen günün düştüğü sezonun başladığı yıl (1 Temmuz sınırı): pencere açılışında katılacak oyuncunun sözleşme yılı katılım gününün sezonundan sayılır.</summary>
        public int SeasonYearOf(DateTime day) { var s = Settings.SeasonStart; int y = day.Year; return day.Date < new DateTime(y, s.Month, s.Day) ? y - 1 : y; }
        public Fixture Fixture { get; set; } = new Fixture();
        /// <summary>Kuruluş draft'ı (oyun başı; bkz. DraftGenerator / GameSession).</summary>
        public DraftState Draft { get; set; } = new DraftState();
        /// <summary>Sezon başı sakatlıkları verildi mi (draft kapanınca; eski kayıt açılınca da bir kez).</summary>
        public bool InjuriesSeeded { get; set; }
        /// <summary>Maç içi komut kayıtları (değişiklik, taktik): maç anahtarı + sahiplik sırası; gün sonu simülasyonu aynı noktada uygular (deterministik tekrar). Maç oynanınca temizlenir.</summary>
        public List<MatchCommandRecord> MatchCommands { get; } = new List<MatchCommandRecord>();
        /// <summary>Maç tuzu: maç seed'lerine karışır. Yeni oyunda ve her kayıt yüklemede rastgele yenilenir (aynı maç yeniden oynanınca aynı skor çıkmasın);
        /// ağda host'un anlık görüntüsüyle istemcilere gider, oturum içinde sabittir (izlenen maç = gün sonu sonucu).</summary>
        public int MatchSalt { get; set; }
        /// <summary>YAPAY ZEKÂ STİL ÖLÇÜSÜ (AiTactics.LeagueReference): ligin kulüplerinin (Quick Pick ilk 11) profil ortalaması ve standart sapması, altışar değer — yapay zekâ kulübü stilini kadrosunun
        /// bu ölçüye göre z-puanından seçer. Dünyada durur: gün ilerleyişinde pazartesi günü (ve hiç yokken) yenilenir, diskten yüklenen eski kayıtta yükleme anında kurulur (AiTactics.RefreshLeagueReference);
        /// kayda ve ağ anlık görüntüsüne girer (v103), durum özetine girer — her bilgisayarda aynıdır, programın ne zaman açıldığına bağlı değildir. null: henüz hesaplanmadı (yeni dünyanın ilk günü).</summary>
        public double[] AiLeagueMean { get; set; }
        public double[] AiLeagueSd { get; set; }
        public void Reseed() { unchecked { MatchSalt = (int)(DateTime.UtcNow.Ticks * 2654435761L) ^ Guid.NewGuid().GetHashCode(); } }
        /// <summary>Sezon içi transfer görüşmeleri ve anlaşmaları (insan kulüpleri; Model.TransferDeal).</summary>
        public List<TransferDeal> Deals { get; } = new List<TransferDeal>();
        /// <summary>Kulüplere yapılan transfer teklifleri (FM düzeni; Model.TransferBid) ve tamamlanan transferlerin süren yükümlülükleri (taksit, koşullu ödeme, satış payı…).</summary>
        public List<TransferBid> Bids { get; } = new List<TransferBid>();
        public List<TransferObligation> Obligations { get; } = new List<TransferObligation>();
        /// <summary>İnsan kulüplerinin oyuncularına teklif öncesi ilgi (Model.SaleInterest): ilgi günü doğar, teklif günü teklife döner ya da söner.</summary>
        public List<SaleInterest> Interests { get; } = new List<SaleInterest>();
        /// <summary>Kiralık teklifleri (Model.LoanBid) ve kiralık sözleşmeleri (Model.PlayerLoan; anlaşılmış, süren ve bitmiş) — tasarım §9 "Kiralık".</summary>
        public List<LoanBid> LoanBids { get; } = new List<LoanBid>();
        public List<PlayerLoan> Loans { get; } = new List<PlayerLoan>();
        /// <summary>Oyuncunun SÜREN kiralığı (oyuncu alan kulüpte); yoksa null.</summary>
        public PlayerLoan LoanOf(Player p)
        {
            if (p == null || Loans.Count == 0) return null;
            for (int i = Loans.Count - 1; i >= 0; i--) { var l = Loans[i]; if (l.PlayerId == p.Id && l.Status == LoanStatus.Active) return l; }
            return null;
        }
        /// <summary>Oyuncunun anlaşılmış (gidişi bekleyen) ya da süren kiralığı; yoksa null.</summary>
        public PlayerLoan LoanLive(int playerId)
        {
            for (int i = Loans.Count - 1; i >= 0; i--) { var l = Loans[i]; if (l.PlayerId == playerId && l.Live) return l; }
            return null;
        }
        /// <summary>Kiralık oyuncu bu maçta oynayamaz mı (kiralık şartları): "cup" — kupa maçında oynayamaz (FA Cup), "own" — kendi kulübüne karşı oynayamaz; engel yoksa null. oppClubId 0 = rakip bilinmiyor.</summary>
        public string LoanBar(Player p, Sim.CompetitionKind? comp, int oppClubId)
        {
            var l = LoanOf(p); if (l == null) return null;
            if (comp == Sim.CompetitionKind.FaCup && !l.Terms.CupMatches) return "cup";
            if (oppClubId != 0 && oppClubId == l.FromClubId && !l.Terms.AgainstOwnTeam && comp != Sim.CompetitionKind.Friendly) return "own";
            return null;
        }
        /// <summary>Oyuncunun kesinleşmiş gidişi (kadro listesinde Trn rozeti): onayladığım satışı (yapay zekâ alıcı) ya da başka insan kulübünün onayladığı transferi — oyuncu pencere açılışını bekliyor; yoksa null.</summary>
        public TransferDeal Leaving(Player p) => p == null || !p.ClubId.HasValue ? null
            : Deals.FirstOrDefault(d => d.PlayerId == p.Id && d.Status == DealStatus.Agreed && d.SellerClubId == p.ClubId && (d.Sale ? d.CompletesOn.HasValue : d.Confirmed));
        /// <summary>Oyuncuyla ilgilenen kulüpler (kadro listesinde Wnt rozeti): teklif öncesi ilgi (Interests, ilgi sırasıyla), teklifi açık kulüpler, reddedilip yükseltilmiş teklifle geri dönecek kulüpler
        /// (TransferBid.Returning) ve bonservisi anlaşılmış, henüz onaylamadığım satışın alıcısı (TransferDeal.SalePending); kulüp başına bir satır. loan: kiralık ilgisi.</summary>
        public List<(Club club, bool loan)> WantedBy(Player p)
        {
            var list = new List<(Club club, bool loan)>(); if (p == null || !p.ClubId.HasValue) return list;
            foreach (var it in Interests.Where(i => i.PlayerId == p.Id && i.SellerClubId == p.ClubId).OrderBy(i => i.Since))
            { var c = GetClub(it.BuyerClubId); if (c != null && !list.Any(x => x.club.Id == c.Id)) list.Add((c, it.Loan)); }
            foreach (var b in Bids.Where(b => b.PlayerId == p.Id && b.SellerClubId == p.ClubId && (b.Open || b.Returning)).OrderBy(b => b.Opened))
            { var c = GetClub(b.BuyerClubId); if (c != null && !list.Any(x => x.club.Id == c.Id)) list.Add((c, false)); }
            foreach (var d in Deals.Where(d => d.PlayerId == p.Id && d.SellerClubId == p.ClubId && d.SalePending))
            { var c = GetClub(d.BuyerClubId); if (c != null && !list.Any(x => x.club.Id == c.Id)) list.Add((c, false)); }
            foreach (var b in LoanBids.Where(b => b.PlayerId == p.Id && b.SellerClubId == p.ClubId && b.Open).OrderBy(b => b.Opened))
            { var c = GetClub(b.BuyerClubId); if (c != null && !list.Any(x => x.club.Id == c.Id)) list.Add((c, true)); }
            return list;
        }
        /// <summary>Avrupa kupaları (draft kapanışında kurulur; bkz. EuroDraw). İlk sezon insanlar Avrupa Ligi'nde.</summary>
        public EuroCompetition ChampionsLeague { get; set; }
        public EuroCompetition EuropaLeague { get; set; }
        public IEnumerable<EuroCompetition> EuroCompetitions { get { if (ChampionsLeague != null) yield return ChampionsLeague; if (EuropaLeague != null) yield return EuropaLeague; } }
        /// <summary>Yerli kupa (FA Cup; draft kapanışında kurulur, bütün Süper Lig + 44 lig dışı kulüp).</summary>
        public DomesticCup FaCup { get; set; }
        /// <summary>Hazırlık maçları (menajerin ayarladığı; Sim.Friendlies). Fikstüre, takvime ve maç günü kilidine girer.</summary>
        public List<Match> Friendlies { get; } = new List<Match>();
        /// <summary>Biten sezonların arşivi (Model.SeasonArchive; tasarım §2.10), sezon sırasıyla: sezon geçişi biten sezonun tablolarını, fikstürlerini, kupalarını ve oyuncu istatistiklerini buraya alır.</summary>
        public List<SeasonArchive> History { get; } = new List<SeasonArchive>();
        /// <summary>Aylık gelişim adımının (Sim.Development.MonthlyStep) ilk atıldığı ay (ay sayacı: yıl × 12 + ay − 1; 0 = henüz atılmadı): gelişim grafiği bir önceki aydan başlar. Kayda girer (v119).</summary>
        public int DevStartMonth { get; set; }
        /// <summary>Verilen sezonun arşivi (sezon sayacıyla; 1 = ilk sezon); süren sezon ya da olmayan sezon için null.</summary>
        public SeasonArchive ArchiveOf(int season) { foreach (var a in History) if (a.Season == season) return a; return null; }
        /// <summary>Teknik ekip ve scout havuzu (Staff.csv; Model.Staff): id sırasıyla; kulübü olanlar Club.StaffIds'te. Boşsa (eski kayıt, dosya yok) personel sistemi devre dışıdır — etkiler nötr, draft'ta personel adımı atlanır.</summary>
        public List<Staff> Staff { get; } = new List<Staff>();
        public Staff GetStaff(int id) { foreach (var s in Staff) if (s.Id == id) return s; return null; }
        public IEnumerable<Staff> StaffOf(Club c) => c.StaffIds.Select(GetStaff).Where(s => s != null);
        /// <summary>Bütün yarışmaların çizilmiş maçları (lig, Avrupa, kupa, hazırlık, Championship ve play-off'u); kupa ve play-off turları çekildikçe eklenir.</summary>
        public IEnumerable<Match> AllMatches() => Fixture.Matches.AsEnumerable()
            .Concat(EuroCompetitions.SelectMany(c => c.AllMatches))
            .Concat(FaCup?.Rounds.SelectMany(r => r.Ties).SelectMany(t => new[] { t.First, t.Second }).Where(m => m != null) ?? Enumerable.Empty<Match>())
            .Concat(Friendlies)
            .Concat(ChampionshipFixture?.Matches ?? Enumerable.Empty<Match>())
            .Concat(ChampionshipPlayoff?.AllMatches ?? Enumerable.Empty<Match>());
        /// <summary>Kulübün bütün maçları (lig + Avrupa + FA Cup + Championship play-off'u), tarih sırasıyla.</summary>
        public IEnumerable<Match> MatchesOf(int clubId) => Fixture.Of(clubId).Concat(ChampionshipFixture?.Of(clubId) ?? Enumerable.Empty<Match>()).Concat(ChampionshipPlayoff?.MatchesOf(clubId) ?? Enumerable.Empty<Match>()).Concat(EuroCompetitions.SelectMany(c => c.MatchesOf(clubId))).Concat(FaCup?.MatchesOf(clubId) ?? Enumerable.Empty<Match>()).Concat(Friendlies.Where(m => m.HomeClubId == clubId || m.AwayClubId == clubId)).OrderBy(m => m.Date);

        // --- Erişim ---
        public Player GetPlayer(int id) => _players.TryGetValue(id, out var p) ? p : null;
        public Club GetClub(int id) => _clubs.TryGetValue(id, out var c) ? c : null;
        public Club GetHumanClub(int seat) => Clubs.FirstOrDefault(c => c.IsHuman && c.Seat == seat);
        public IEnumerable<Club> SuperLigClubs => SuperLigClubIds.Select(GetClub);
        public IEnumerable<Club> ChampionshipClubs => ChampionshipClubIds.Select(GetClub);
        public IEnumerable<Player> PlayersOf(Club c) => c.PlayerIds.Select(GetPlayer).Where(p => p != null);
        public IEnumerable<Player> YouthOf(Club c) => c.YouthPlayerIds.Select(GetPlayer).Where(p => p != null);

        /// <summary>Transfer havuzu: Süper Lig dışındaki kulüplerin oyuncuları + serbestler.</summary>
        public IEnumerable<Player> TransferPool =>
            Players.Where(p => p.ClubId == null || !GetClub(p.ClubId.Value).InSuperLig);

        // --- Değişiklik ---
        public void AddPlayer(Player p) { _players[p.Id] = p; _playersSorted = null; }
        public void AddClub(Club c) { _clubs[c.Id] = c; _clubsSorted = null; }

        public void MovePlayer(Player p, Club to)
        {
            Detach(p);
            if (p.ClubId != to?.Id) p.ClearTalks();   // kulüp değişti: konuşmalar, küskünlükler ve söz eski kulüpte kalır
            p.ClubId = to?.Id;
            to?.PlayerIds.Add(p.Id);
        }

        /// <summary>Oyuncuyu kulübün U21 kadrosuna alır (A takımı listesine değil).</summary>
        public void MoveToYouth(Player p, Club to)
        {
            Detach(p);
            if (p.ClubId != to?.Id) p.ClearTalks();
            p.ClubId = to?.Id;
            to?.YouthPlayerIds.Add(p.Id);
        }

        private void Detach(Player p)
        {
            if (!p.ClubId.HasValue) return;
            var c = GetClub(p.ClubId.Value); if (c == null) return;
            c.PlayerIds.Remove(p.Id); c.YouthPlayerIds.Remove(p.Id);
            foreach (var set in c.Registered) set.Remove(p.Id);   // kulüpten ayrılan ya da U21'e inen kadro kayıt listelerinden düşer (Sim.Registration)
        }

        public int NextClubId() => _clubs.Count == 0 ? 1 : _clubs.Keys.Max() + 1;
        public int NextPlayerId() => Math.Max(1_000_000, _players.Count == 0 ? 0 : _players.Keys.Max() + 1);
    }

    /// <summary>Dünya kurulum ayarları; seed ile aynı dünya yeniden üretilir (host paylaşır).</summary>
    /// <summary>Maç içi komut kaydı: Kind 0 = değişiklik (A çıkan, B giren), 1 = taktik (A stil, B mentalite).</summary>
    public sealed class MatchCommandRecord { public string MatchKey = ""; public int Chain; public int ClubId; public int Kind; public int A; public int B; }

    public sealed class WorldSettings
    {
        public int Seed { get; set; } = 2026;
        public double TopThreshold { get; set; } = 80.0;
        public double MidThreshold { get; set; } = 75.0;
        /// <summary>Eski kura ayarları (ÜST / ORTA / ALT grup kurası). Lig artık Premier League'dir ve kura yerine garanti + yedek listesi kullanılır (aşağıda); alanlar kayıt uyumu için duruyor.</summary>
        public int TopCount { get; set; } = 6;
        public int MidCount { get; set; } = 6;
        public int LowCount { get; set; } = 3;
        public int MaxPerCountryInGroup { get; set; } = 3;
        /// <summary>Oynanan lig: adı, veri setindeki lig anahtarı ve ülke (insan kulüpleri de bu ligde / ülkede kurulur).</summary>
        public string LeagueName { get; set; } = "Premier League";
        public string LeagueKey { get; set; } = "England - Premier League";
        public string LeagueCountry { get; set; } = "England";
        /// <summary>Ligde yeri garanti gerçek kulüpler (veri setindeki Team adıyla). İnsan kulüpleri bunlara eklenir; 20'ye kalan yer yedek listesinden kurayla dolar.</summary>
        public List<string> GuaranteedClubs { get; set; } = new List<string>
        {
            "Arsenal", "Aston Villa", "Brighton & Hove Albion", "Chelsea", "Crystal Palace", "Everton", "Liverpool", "Manchester City",
            "Manchester United", "Newcastle United", "Tottenham Hotspur", "Brentford", "Fulham", "West Ham United", "Wolverhampton Wanderers"
        };
        /// <summary>Championship'in takım sayısı (çift devreli, 46 tur): lige giremeyen İngiliz kulüpleri + veri setinin Championship kulüplerinden Best11'e göre en güçlüler.</summary>
        public int ChampionshipSize { get; set; } = 24;
        /// <summary>Eski alan (kayıtta durur, kullanılmaz): ilk sezonun Avrupa katılımcıları artık EuroDraw.ChampionsLeague2025 / EuropaLeague2025 listelerinden (gerçek 2025–26 lig evreleri).</summary>
        public List<string> ChampionsLeagueClubs { get; set; } = new List<string> { "Liverpool", "Arsenal", "Manchester City", "Chelsea", "Newcastle United", "Tottenham Hotspur" };
        /// <summary>Yedek torba: 20 − insan − garanti kadar kulüp buradan kurayla (seed) lige girer; kalanlar Championship'e (bir alt lig) düşer.</summary>
        public List<string> ReserveClubs { get; set; } = new List<string>
        {
            "AFC Bournemouth", "Leeds United", "Nottingham Forest", "Burnley", "Leicester City", "Southampton"
        };
        /// <summary>Kadrosu bundan küçük kulüpler kuraya girmez (veri eksik; oynanamaz).</summary>
        public int MinSquadForDraw { get; set; } = 18;
        /// <summary>Ligdeki kulüplerin hedef kadro büyüklüğü; altında kalanlar insan kadroları belli olunca havuzdan takviye alır.</summary>
        public int TargetSquadSize { get; set; } = 25;
        /// <summary>Fikstür kuralı: ilk N haftada insan takımları birbiriyle oynamaz.</summary>
        public int NoHumanClashRounds { get; set; } = 3;
        public DateTime SeasonStart { get; set; } = new DateTime(2026, 7, 1);
        /// <summary>İlk lig maçı günü — PAZAR (lig maçları pazar; Şampiyonlar Ligi salı, FA Cup çarşamba, Europa League perşembe).</summary>
        public DateTime FirstMatchDay { get; set; } = new DateTime(2026, 8, 16);

        /// <summary>Kurulumda seçilen ligler (lig anahtarları; tasarım §2.1). Dünyaya bu liglerin, zorunlu liglerin (RequiredLeagues) ve kupa kulüplerinin
        /// (WorldGen.EuroDraw.CupClubNames) kulüpleri A takımları ve alt takımlarıyla yüklenir. null: oyun dosyasının bütün ligleri yüklenir (araçlar; lig seçimi olmadan kurulan dünya).</summary>
        public List<string> SelectedLeagues { get; set; }
        /// <summary>Her oyunda yüklenen ligler: oynanan lig, Championship ve FA Cup'ın alanını veren League One ile League Two.</summary>
        public List<string> RequiredLeagues() => new List<string> { LeagueKey, LeagueCountry + " - Championship", LeagueCountry + " - League One", LeagueCountry + " - League Two" };

        /// <summary>Aday ligler (yalnızca 1. ligler). LeagueKey sütunuyla eşleşir.</summary>
        public List<string> CandidateLeagues { get; set; } = new List<string>
        {
            "England - Premier League", "Germany - Bundesliga", "Spain - La Liga",
            "France - Ligue 1", "Italy - Serie A", "Netherlands - Eredivisie", "Portugal - Primeira Liga"
        };

        public string[] HumanClubNames { get; set; } = { "Team 1", "Team 2", "Team 3", "Team 4", "Team 5" };

        private int _humanCount = 4;
        /// <summary>İnsan menajer sayısı 1–4 (oyun başında sorulur; 1 = tek kişilik). Gerçek kulüp sayısı = 20 − HumanCount; boş koltuklar sırayla ÜST, ORTA, ALT gruba gerçek kulüp olarak eklenir.</summary>
        public int HumanCount { get => _humanCount; set => _humanCount = Math.Max(1, Math.Min(World.HumanSeats, value)); }

    }
}
