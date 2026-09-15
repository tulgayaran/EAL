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
        /// <summary>En çok insan koltuğu (diziler bu boyda). Gerçek oyuncu sayısı Settings.HumanCount (2–4).</summary>
        public const int HumanSeats = 4;
        public const int SuperLigSize = 20;
        public int HumanCount => Settings.HumanCount;

        public WorldSettings Settings { get; set; } = new WorldSettings();

        private readonly Dictionary<int, Player> _players = new Dictionary<int, Player>();
        private readonly Dictionary<int, Club> _clubs = new Dictionary<int, Club>();

        public IReadOnlyCollection<Player> Players => _players.Values;
        public IReadOnlyCollection<Club> Clubs => _clubs.Values;

        /// <summary>Süper Lig'deki 20 kulübün id'leri (16 gerçek + 4 insan).</summary>
        public List<int> SuperLigClubIds { get; } = new List<int>();

        public GameCalendar Calendar { get; set; } = new GameCalendar();
        public Fixture Fixture { get; set; } = new Fixture();
        /// <summary>Kuruluş draft'ı (oyun başı; bkz. DraftGenerator / GameSession).</summary>
        public DraftState Draft { get; set; } = new DraftState();

        // --- Erişim ---
        public Player GetPlayer(int id) => _players.TryGetValue(id, out var p) ? p : null;
        public Club GetClub(int id) => _clubs.TryGetValue(id, out var c) ? c : null;
        public Club GetHumanClub(int seat) => _clubs.Values.FirstOrDefault(c => c.IsHuman && c.Seat == seat);
        public IEnumerable<Club> SuperLigClubs => SuperLigClubIds.Select(GetClub);
        public IEnumerable<Player> PlayersOf(Club c) => c.PlayerIds.Select(GetPlayer).Where(p => p != null);

        /// <summary>Transfer havuzu: Süper Lig dışındaki kulüplerin oyuncuları + serbestler.</summary>
        public IEnumerable<Player> TransferPool =>
            _players.Values.Where(p => p.ClubId == null || !GetClub(p.ClubId.Value).InSuperLig);

        // --- Değişiklik ---
        public void AddPlayer(Player p) => _players[p.Id] = p;
        public void AddClub(Club c) => _clubs[c.Id] = c;

        public void MovePlayer(Player p, Club to)
        {
            if (p.ClubId.HasValue) GetClub(p.ClubId.Value)?.PlayerIds.Remove(p.Id);
            p.ClubId = to?.Id;
            to?.PlayerIds.Add(p.Id);
        }

        public int NextClubId() => _clubs.Count == 0 ? 1 : _clubs.Keys.Max() + 1;
        public int NextPlayerId() => Math.Max(1_000_000, _players.Count == 0 ? 0 : _players.Keys.Max() + 1);
    }

    /// <summary>Dünya kurulum ayarları; seed ile aynı dünya yeniden üretilir (host paylaşır).</summary>
    public sealed class WorldSettings
    {
        public int Seed { get; set; } = 2026;
        public double TopThreshold { get; set; } = 80.0;
        public double MidThreshold { get; set; } = 75.0;
        public int TopCount { get; set; } = 7;
        public int MidCount { get; set; } = 6;
        public int LowCount { get; set; } = 3;
        public int MaxPerCountryInGroup { get; set; } = 3;
        /// <summary>Kadrosu bundan küçük kulüpler kuraya girmez (veri eksik; oynanamaz).</summary>
        public int MinSquadForDraw { get; set; } = 18;
        /// <summary>Ligdeki kulüplerin hedef kadro büyüklüğü; altında kalanlar insan kadroları belli olunca havuzdan takviye alır.</summary>
        public int TargetSquadSize { get; set; } = 25;
        /// <summary>Fikstür kuralı: ilk N haftada insan takımları birbiriyle oynamaz.</summary>
        public int NoHumanClashRounds { get; set; } = 3;
        public DateTime SeasonStart { get; set; } = new DateTime(2026, 7, 1);
        public DateTime FirstMatchDay { get; set; } = new DateTime(2026, 8, 15);

        /// <summary>Aday ligler (yalnızca 1. ligler). LeagueKey sütunuyla eşleşir.</summary>
        public List<string> CandidateLeagues { get; set; } = new List<string>
        {
            "England - Premier League", "Germany - Bundesliga", "Spain - La Liga",
            "France - Ligue 1", "Italy - Serie A", "Netherlands - Eredivisie", "Portugal - Primeira Liga"
        };

        public string[] HumanClubNames { get; set; } = { "Team 1", "Team 2", "Team 3", "Team 4" };

        private int _humanCount = 4;
        /// <summary>İnsan menajer sayısı 2–4 (oyun başında sorulur). Gerçek kulüp sayısı = 20 − HumanCount; fazla kulüpler önce ÜST, sonra ORTA gruba eklenir.</summary>
        public int HumanCount { get => _humanCount; set => _humanCount = Math.Max(2, Math.Min(World.HumanSeats, value)); }

        /// <summary>GEÇİCİ: draft yazılana kadar insan kulüplerine havuzdan test kadrosu doldur (bkz. DevSquadFiller).</summary>
        public bool DevFillHumanSquads { get; set; } = false;
    }
}
