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
        private readonly Dictionary<int, Player> _retired = new Dictionary<int, Player>();
        private readonly SortedDictionary<int, List<Player>> _academy = new SortedDictionary<int, List<Player>>();
        private readonly SortedDictionary<int, List<Player>> _templates = new SortedDictionary<int, List<Player>>();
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
        /// <summary>Yapay zekâ kulüpleri arasındaki transferler (Model.AiTransfer; Sim.AiClubs — Transfer News) ve insan menajerin peşinde olduğu oyuncuda bekleyen yapay zekâ alımları (Model.AiMove). Kayıt v132.</summary>
        public List<AiTransfer> AiTransfers { get; } = new List<AiTransfer>();
        public List<AiMove> AiMoves { get; } = new List<AiMove>();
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
        /// <summary>Kiralık oyuncu bu maçta oynayamaz mı (kiralık şartları): "cup" — kupa maçında oynayamaz (FA Cup, Carabao Cup, Community Shield), "own" — kendi kulübüne karşı oynayamaz; engel yoksa null. oppClubId 0 = rakip bilinmiyor.</summary>
        public string LoanBar(Player p, Sim.CompetitionKind? comp, int oppClubId)
        {
            var l = LoanOf(p); if (l == null) return null;
            if ((comp == Sim.CompetitionKind.FaCup || comp == Sim.CompetitionKind.LeagueCup || comp == Sim.CompetitionKind.CommunityShield) && !l.Terms.CupMatches) return "cup";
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
        /// <summary>Lig kupası (Carabao Cup; Sim.LeagueCup): yeni oyunda draft kapanışında, sonra her sezon geçişinde kurulur. Kayda girer (v144); daha eski kayıtta süren sezonda yoktur
        /// (ilk sezon geçişinde kurulur). null: bu sezon oynanmıyor.</summary>
        public LeagueCup LeagueCup { get; set; }
        /// <summary>Community Shield (Sim.CommunityShield): lig kupasıyla aynı anda kurulur; null: bu sezon oynanmıyor.</summary>
        public CommunityShield CommunityShield { get; set; }
        /// <summary>Hazırlık maçları (menajerin ayarladığı; Sim.Friendlies). Fikstüre, takvime ve maç günü kilidine girer.</summary>
        public List<Match> Friendlies { get; } = new List<Match>();
        /// <summary>Biten sezonların arşivi (Model.SeasonArchive; tasarım §2.10), sezon sırasıyla: sezon geçişi biten sezonun tablolarını, fikstürlerini, kupalarını ve oyuncu istatistiklerini buraya alır.</summary>
        public List<SeasonArchive> History { get; } = new List<SeasonArchive>();
        /// <summary>Aylık gelişim adımının (Sim.Development.MonthlyStep) ilk atıldığı ay (ay sayacı: yıl × 12 + ay − 1; 0 = henüz atılmadı): gelişim grafiği bir önceki aydan başlar. Kayda girer (v119).</summary>
        public int DevStartMonth { get; set; }
        /// <summary>Süren sezonun önizlemesi (Model.SeasonPreview; tasarım §2.13): Premier League'in ilk maçından önce yayımlanır (GameSession.SeasonPreviewDaily), o güne kadar null;
        /// sezon geçişinde arşive geçer (SeasonArchive.Preview). Kayda girer (v139).</summary>
        public SeasonPreview SeasonPreview { get; set; }
        /// <summary>Verilen sezonun arşivi (sezon sayacıyla; 1 = ilk sezon); süren sezon ya da olmayan sezon için null.</summary>
        public SeasonArchive ArchiveOf(int season) { foreach (var a in History) if (a.Season == season) return a; return null; }
        /// <summary>Personel (FM27_Personel.dat; Model.Staff): id sırasıyla; kulübü olanlar Club.StaffIds'te, ötekiler havuzdadır (ClubId null). Boşsa (dosya yok) personel sistemi devre dışıdır —
        /// etkiler nötr, draft'ta personel adımı atlanır. Dünya kurulurken yüklenir ve kulüplere bağlanır (StaffCsvLoader.LoadInto → Sim.StaffPool.Attach); kayıtta taşınır.</summary>
        public List<Staff> Staff { get; } = new List<Staff>();
        private Dictionary<int, Staff> _staffIndex; private int _staffIndexCount = -1;
        /// <summary>Id → kişi. Dizin listeden kurulur ve liste boyu değişince yenilenir (liste dışarıdan doldurulur: yükleyici, kayıt).</summary>
        public Staff GetStaff(int id)
        {
            var ix = _staffIndex;
            if (ix == null || _staffIndexCount != Staff.Count)
            {
                ix = new Dictionary<int, Staff>(Staff.Count); foreach (var s in Staff) ix[s.Id] = s;
                _staffIndex = ix; _staffIndexCount = Staff.Count;
            }
            return ix.TryGetValue(id, out var x) ? x : null;
        }
        public IEnumerable<Staff> StaffOf(Club c) => c.StaffIds.Select(GetStaff).Where(s => s != null);
        /// <summary>ARKA PLAN LİGLERİ (Sim.League; tasarım §2.11): kurulumda seçilen ve zorunlu ligler — Premier League ve Championship dışında. Anahtar sırasıyla. Listeyi değiştiren LeaguesChanged çağırır.</summary>
        public List<Sim.League> Leagues { get; } = new List<Sim.League>();
        private Dictionary<int, Sim.League> _leagueOf;
        /// <summary>Lig listesi ya da liglerin kulüpleri değişti: kulüp → lig dizini yeniden kurulur.</summary>
        public void LeaguesChanged() { _leagueOf = null; }
        /// <summary>Kulübün arka plan ligi (Premier League, Championship ve ligsiz kulüpte null).</summary>
        public Sim.League LeagueOf(int clubId)
        {
            var map = _leagueOf;
            if (map == null) { map = new Dictionary<int, Sim.League>(); foreach (var l in Leagues) foreach (int id in l.ClubIds) map[id] = l; _leagueOf = map; }
            return map.TryGetValue(clubId, out var res) ? res : null;
        }
        public Sim.League GetLeague(string key) { foreach (var l in Leagues) if (l.Key == key) return l; return null; }

        /// <summary>Bütün yarışmaların çizilmiş maçları (lig, Avrupa, kupa, hazırlık, Championship ve play-off'u, arka plan ligleri); kupa ve play-off turları çekildikçe eklenir.
        /// Arka plan ligleriyle on binlerce maçtır: kulübün maçları için MatchesOf, bir günün maçları için GameSession.MatchesOn kullanılır.</summary>
        public IEnumerable<Match> AllMatches() => MainMatches().Concat(Leagues.SelectMany(l => l.Fixture.Matches));
        /// <summary>Arka plan ligleri dışındaki bütün maçlar.</summary>
        public IEnumerable<Match> MainMatches() => Fixture.Matches.AsEnumerable()
            .Concat(EuroCompetitions.SelectMany(c => c.AllMatches))
            .Concat(FaCup?.Rounds.SelectMany(r => r.Ties).SelectMany(t => new[] { t.First, t.Second }).Where(m => m != null) ?? Enumerable.Empty<Match>())
            .Concat(LeagueCup?.AllMatches ?? Enumerable.Empty<Match>())
            .Concat(CommunityShield?.AllMatches ?? Enumerable.Empty<Match>())
            .Concat(Friendlies)
            .Concat(ChampionshipFixture?.Matches ?? Enumerable.Empty<Match>())
            .Concat(ChampionshipPlayoff?.AllMatches ?? Enumerable.Empty<Match>());
        /// <summary>Kulübün bütün maçları (lig — Premier League, Championship ya da arka plan ligi — + Avrupa + FA Cup + Carabao Cup + Community Shield + Championship play-off'u + hazırlık), tarih sırasıyla.</summary>
        public IEnumerable<Match> MatchesOf(int clubId) => Fixture.Of(clubId).Concat(LeagueOf(clubId)?.Fixture.Of(clubId) ?? Enumerable.Empty<Match>()).Concat(ChampionshipFixture?.Of(clubId) ?? Enumerable.Empty<Match>()).Concat(ChampionshipPlayoff?.MatchesOf(clubId) ?? Enumerable.Empty<Match>()).Concat(EuroCompetitions.SelectMany(c => c.MatchesOf(clubId))).Concat(FaCup?.MatchesOf(clubId) ?? Enumerable.Empty<Match>()).Concat(LeagueCup?.MatchesOf(clubId) ?? Enumerable.Empty<Match>()).Concat(CommunityShield?.MatchesOf(clubId) ?? Enumerable.Empty<Match>()).Concat(Friendlies.Where(m => m.HomeClubId == clubId || m.AwayClubId == clubId)).OrderBy(m => m.Date);

        // --- Erişim ---
        public Player GetPlayer(int id) => _players.TryGetValue(id, out var p) ? p : _retired.TryGetValue(id, out var r) ? r : null;
        /// <summary>Futbolu bırakanlar (Sim.Retirement): Players'ta yokturlar — havuzlar, aramalar ve yapay zekâ onları görmez —, GetPlayer numarasıyla bulur (arşiv, geçmiş maçlar, mesajlar).</summary>
        public IEnumerable<Player> RetiredPlayers => _retired.Values.OrderBy(p => p.Id);
        public int RetiredCount => _retired.Count;

        /// <summary>U18 LİSTESİ (karar; tasarım §8 "Yıllık genç girişi"; FM27_U18.dat — Data.PlayerCsvLoader.LoadAcademy): FM27'nin U18 takımlarının oyuncuları, giriş yılına göre. Dünyanın
        /// oyuncuları arasında DEĞİLLERDİR (Players saymaz, GetPlayer bulmaz: aranmaz, görünmez, teklif almaz); her ay gelişir ve her 1 Temmuz'da bir yaş büyürler (Sim.Development,
        /// sezon geçişi). Sırası gelen yılın kuşağı sezon geçişinde alınır (TakeAcademy → GameSession.YouthIntake). Oyuncunun ClubId'si verideki kulübüdür — kulüp dünyadaysa; kulübün
        /// kadro listelerinde yer almaz. Kayıtta taşınır.</summary>
        public IEnumerable<int> AcademyYears => _academy.Keys;
        public IEnumerable<Player> AcademyPlayers { get { foreach (var kv in _academy) foreach (var p in kv.Value) yield return p; } }
        public int AcademyCount { get { int n = 0; foreach (var kv in _academy) n += kv.Value.Count; return n; } }
        public IReadOnlyList<Player> AcademyOf(int year) => _academy.TryGetValue(year, out var l) ? l : (IReadOnlyList<Player>)Array.Empty<Player>();
        public void AddAcademy(Player p, int year) { if (!_academy.TryGetValue(year, out var l)) _academy[year] = l = new List<Player>(); l.Add(p); }
        /// <summary>Verilen yılın (ve alınmamış daha eski yılların) kuşağını listeden çıkarıp numara sırasıyla verir.</summary>
        public List<Player> TakeAcademy(int year)
        {
            var res = new List<Player>();
            foreach (int y in _academy.Keys.Where(k => k <= year).ToList()) { res.AddRange(_academy[y]); _academy.Remove(y); }
            res.Sort((a, b) => a.Id.CompareTo(b.Id));
            return res;
        }

        /// <summary>GENÇ KALIPLARI (karar; tasarım §8 "Üretilmiş gençler"; WorldGen.YouthGen): U18 listesinin her kuşağı U21'e girerken gençlerin o günkü hâlinin kopyası, giriş yılına göre.
        /// Liste bittikten sonra her yılın kuşağı bu kalıplardan üretilir (kuşaklar sırayla döner). Kalıp oyuncu değildir: gelişmez, yaş almaz, Players saymaz, GetPlayer bulmaz.
        /// Kayıtta taşınır.</summary>
        public IEnumerable<int> TemplateYears => _templates.Keys;
        public int TemplateCount { get { int n = 0; foreach (var kv in _templates) n += kv.Value.Count; return n; } }
        public IReadOnlyList<Player> TemplatesOf(int year) => _templates.TryGetValue(year, out var l) ? l : (IReadOnlyList<Player>)Array.Empty<Player>();
        public void AddTemplate(Player p, int year) { if (!_templates.TryGetValue(year, out var l)) _templates[year] = l = new List<Player>(); l.Add(p); }
        public Club GetClub(int id) => _clubs.TryGetValue(id, out var c) ? c : null;
        public Club GetHumanClub(int seat) => Clubs.FirstOrDefault(c => c.IsHuman && c.Seat == seat);
        public IEnumerable<Club> SuperLigClubs => SuperLigClubIds.Select(GetClub);
        public IEnumerable<Club> ChampionshipClubs => ChampionshipClubIds.Select(GetClub);
        public IEnumerable<Player> PlayersOf(Club c) => c.PlayerIds.Select(GetPlayer).Where(p => p != null);
        public IEnumerable<Player> YouthOf(Club c) => c.YouthPlayerIds.Select(GetPlayer).Where(p => p != null);

        /// <summary>Transfer havuzu (draft kapanışının bedelsiz dağıtımları — U21 dağıtımı, deneme kadrosu): Süper Lig dışındaki kulüplerin oyuncuları + serbestler. Havuz kulüplerinin
        /// (Club.PoolOnly) oyuncuları girmez: onlar yalnız pazarda işlem görür.</summary>
        public IEnumerable<Player> TransferPool =>
            Players.Where(p => p.ClubId == null || !GetClub(p.ClubId.Value).InSuperLig && !GetClub(p.ClubId.Value).PoolOnly);

        /// <summary>Oyuncu kuruluş draft'ının kapsamında mı: havuz kulübünün (Club.PoolOnly — ligi oynanmayan, yalnız oyuncu havuzu için yüklenen kulüp) oyuncusu değil.</summary>
        public bool InDraftScope(Player p)
        {
            if (p == null) return false;
            if (!p.ClubId.HasValue) return true;
            var c = GetClub(p.ClubId.Value); return c == null || !c.PoolOnly;
        }

        // --- Değişiklik ---
        public void AddPlayer(Player p) { _players[p.Id] = p; _playersSorted = null; }
        /// <summary>Kayıttan yüklenen emekli oyuncu.</summary>
        public void AddRetired(Player p) { p.Retired = true; p.Retiring = false; p.ClubId = null; _retired[p.Id] = p; }
        /// <summary>Oyuncu futbolu bırakır: kulübünden çıkar (kadro, U21 ve kayıt listeleri), dünyanın oyuncularından emekliler deposuna geçer. Öteki bağların (teklif, kiralık, diziliş,
        /// scout ve kısa listeler) temizliği çağıranındır (GameSession.RetirePlayers).</summary>
        public void Retire(Player p)
        {
            Detach(p);
            p.ClearTalks(); p.ClubId = null; p.Retired = true; p.Retiring = false;
            if (_players.Remove(p.Id)) _playersSorted = null;
            _retired[p.Id] = p;
        }
        public void AddClub(Club c) { _clubs[c.Id] = c; _clubsSorted = null; }

        public void MovePlayer(Player p, Club to)
        {
            Detach(p);
            if (p.ClubId != to?.Id) { p.ClearTalks(); p.ClearSquadWork(); }   // kulüp değişti: konuşmalar, küskünlükler ve söz eski kulüpte kalır
            p.ClubId = to?.Id;
            to?.PlayerIds.Add(p.Id);
        }

        /// <summary>Oyuncuyu kulübün U21 kadrosuna alır (A takımı listesine değil).</summary>
        public void MoveToYouth(Player p, Club to)
        {
            Detach(p);
            if (p.ClubId != to?.Id) { p.ClearTalks(); p.ClearSquadWork(); }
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
        public int NextPlayerId() => Math.Max(1_000_000, Math.Max(_players.Count == 0 ? 0 : _players.Keys.Max() + 1, _retired.Count == 0 ? 0 : _retired.Keys.Max() + 1));
    }

    /// <summary>Dünya kurulum ayarları; seed ile aynı dünya yeniden üretilir (host paylaşır).</summary>
    /// <summary>Maç içi komut kaydı: Kind 0 = değişiklik (A çıkan, B giren), 1 = taktik (A stil, B mentalite).</summary>
    public sealed class MatchCommandRecord
    {
        public string MatchKey = "";
        public int Chain, ClubId, Kind, A, B;
        // Bir onayın birbirine bağlı parçaları birlikte doğrulanır. İptal aynı kimliği kullanır.
        public System.Guid RequestId;
        public LineupEdit[] Edits;
    }

    public readonly struct LineupEdit
    {
        public readonly int Kind, A, B;
        public LineupEdit(int kind, int player, int value = 0) { Kind = kind; A = player; B = value; }
    }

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
        /// <summary>Ligde yeri garanti gerçek kulüpler (veri setindeki Team adıyla). İnsan kulüpleri bunlara eklenir; 20'ye kalan yer yedek listesinden kurayla dolar.
        /// Garanti 15 + yedek 5 = FM27 verisinin 2026/27 Premier League'indeki 20 kulüp (karar: yedek torbayı menajer seçti; Hull City garantidedir).</summary>
        public List<string> GuaranteedClubs { get; set; } = new List<string>
        {
            "Arsenal", "Manchester City", "Liverpool", "Chelsea", "Manchester United", "Tottenham Hotspur", "Aston Villa", "Brighton & Hove Albion",
            "Newcastle United", "Crystal Palace", "Nottingham Forest", "Brentford", "Everton", "Fulham", "Hull City"
        };
        /// <summary>Championship'in takım sayısı (çift devreli, 46 tur): lige giremeyen İngiliz kulüpleri + veri setinin Championship kulüplerinden Best11'e göre en güçlüler.</summary>
        public int ChampionshipSize { get; set; } = 24;
        /// <summary>Eski alan (kayıtta durur, kullanılmaz): ilk sezonun Avrupa katılımcıları EuroDraw.ChampionsLeagueReal / EuropaLeagueReal listelerinden (gerçek 2026–27 lig evreleri).</summary>
        public List<string> ChampionsLeagueClubs { get; set; } = new List<string> { "Liverpool", "Arsenal", "Manchester City", "Chelsea", "Newcastle United", "Tottenham Hotspur" };
        /// <summary>Yedek torba: 20 − insan − garanti kadar kulüp buradan kurayla (seed) lige girer; kalanlar Championship'e (bir alt lig) düşer.</summary>
        public List<string> ReserveClubs { get; set; } = new List<string>
        {
            "AFC Bournemouth", "Leeds United", "Sunderland", "Ipswich Town", "Coventry City"
        };
        /// <summary>Kadrosu bundan küçük kulüpler kuraya girmez (veri eksik; oynanamaz).</summary>
        public int MinSquadForDraw { get; set; } = 18;
        /// <summary>Ligdeki kulüplerin hedef kadro büyüklüğü; altında kalanlar insan kadroları belli olunca havuzdan takviye alır.</summary>
        public int TargetSquadSize { get; set; } = 25;
        /// <summary>Fikstür kuralı: ilk N haftada insan takımları birbiriyle oynamaz. Karar: 0 — kural kapalı (insan–insan maçı ilk haftadan itibaren gelebilir). Oyunun ayarıdır, kayda girer:
        /// yeni oyunlarda geçerli; eski kayıt kendi değeriyle sürer.</summary>
        public int NoHumanClashRounds { get; set; } = 0;
        /// <summary>Scout listesindeki bilgi payları (%): full, good, fair — kalan poor (Knowledge.Shares). Oyunun ayarıdır, kayda girer (v137): yeni oyun kurulurken GameConfig.KnowPublicPct /
        /// KnowGoodPct / KnowFairPct yazılır (WorldBuilder); eski kayıt kendi paylarıyla sürer (13 / 40 / 47). null: GameConfig'ten okunur (kayıtsız kurulan dünya — araçlar).</summary>
        public double[] KnowShares { get; set; }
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
