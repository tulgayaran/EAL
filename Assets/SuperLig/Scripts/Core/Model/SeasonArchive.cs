using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Sim;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// BİTEN SEZONUN ARŞİVİ (karar; tasarım §2.10 "Geçmiş sezonlar"). Sezon geçişi (GameSession.SeasonRollover) fikstürleri, kupaları ve oyuncuların sezon istatistiklerini yenisiyle değiştirmeden
    /// önce biten sezonu buraya alır (<see cref="Capture"/>); World.History'de sezon sırasıyla durur, kayda ve ağ anlık görüntüsüne girer (SaveGame v117), durum özetine girer.
    /// İçerik: iki ligin kulüpleri ve bitiş sırası, lig ve Championship fikstürü, Championship play-off'u, iki Avrupa kupası, FA Cup, düşen ve çıkan kulüpler,
    /// oyuncuların yarışma başına istatistikleri (<see cref="PlayerSeason"/> — en az bir maça çıkanlar; kulüp = sezonun son günündeki kulübü).
    /// Maçlar skor, golcü, seyirci ve hasılatla saklanır; maç sonu özeti (Match.Summary) yalnız bir insan kulübünün oynadığı maçlarda kalır. Hazırlık maçları ve onların istatistikleri arşive girmez.
    /// Arayüz: yarışma sayfasının SEASON seçicisi ve Competitions › Past Seasons (tasarım §11.10).
    /// </summary>
    public sealed class SeasonArchive
    {
        /// <summary>Arşive giren yarışmalar (oyuncu istatistikleri bu anahtarlarla saklanır).</summary>
        public static readonly CompetitionKind[] Kinds = { CompetitionKind.SuperLig, CompetitionKind.Championship, CompetitionKind.FaCup, CompetitionKind.ChampionsLeague, CompetitionKind.EuropaLeague };

        /// <summary>Sezon sayacı (1 = ilk sezon) ve sezonun başladığı yıl (2026/27 için 2026).</summary>
        public int Season { get; set; }
        public int Year { get; set; }
        public string Label => $"{Year}/{(Year + 1) % 100:00}";

        public List<int> SuperLigClubIds { get; } = new List<int>();
        public List<int> ChampionshipClubIds { get; } = new List<int>();
        /// <summary>Bitiş sırası (Sim.Promotion.Order; en iyi önce): ilk kulüp şampiyon.</summary>
        public List<int> LeagueOrder { get; } = new List<int>();
        public List<int> ChampionshipOrder { get; } = new List<int>();
        public List<int> RelegatedIds { get; } = new List<int>();
        public List<int> PromotedIds { get; } = new List<int>();

        public Fixture Fixture { get; set; } = new Fixture();
        public Fixture ChampionshipFixture { get; set; }
        public ChampionshipPlayoff ChampionshipPlayoff { get; set; }
        public EuroCompetition ChampionsLeague { get; set; }
        public EuroCompetition EuropaLeague { get; set; }
        public DomesticCup FaCup { get; set; }

        /// <summary>Sezonda en az bir maça çıkan oyuncuların istatistikleri, oyuncu id sırasıyla.</summary>
        public List<PlayerSeason> Players { get; } = new List<PlayerSeason>();
        private Dictionary<int, PlayerSeason> _byPlayer;
        /// <summary>Oyuncunun bu sezonki kaydı (maça çıkmadıysa null).</summary>
        public PlayerSeason Of(int playerId)
        {
            if (_byPlayer == null || _byPlayer.Count != Players.Count) { _byPlayer = new Dictionary<int, PlayerSeason>(Players.Count); foreach (var ps in Players) _byPlayer[ps.PlayerId] = ps; }
            return _byPlayer.TryGetValue(playerId, out var r) ? r : null;
        }

        /// <summary>Yarışmanın kazananı: lig ve Championship'te bitiş sırasının ilki, kupalarda kupayı alan; bitmemiş kupada null.</summary>
        public int? WinnerOf(CompetitionKind kind)
        {
            switch (kind)
            {
                case CompetitionKind.SuperLig: return LeagueOrder.Count > 0 ? LeagueOrder[0] : (int?)null;
                case CompetitionKind.Championship: return ChampionshipOrder.Count > 0 ? ChampionshipOrder[0] : (int?)null;
                case CompetitionKind.ChampionsLeague: return ChampionsLeague?.WinnerId;
                case CompetitionKind.EuropaLeague: return EuropaLeague?.WinnerId;
                case CompetitionKind.FaCup: return FaCup?.WinnerId;
                default: return null;
            }
        }

        /// <summary>Finalin kaybedeni (Avrupa kupaları ve FA Cup; final oynanmadıysa null).</summary>
        public int? RunnerUpOf(CompetitionKind kind)
        {
            Tie final = kind == CompetitionKind.FaCup ? FaCup?.Rounds.LastOrDefault(r => r.Stage == CupStage.Final)?.Ties.FirstOrDefault()
                : kind == CompetitionKind.ChampionsLeague ? ChampionsLeague?.Rounds.LastOrDefault(r => r.Stage == EuroStage.Final)?.Ties.FirstOrDefault()
                : kind == CompetitionKind.EuropaLeague ? EuropaLeague?.Rounds.LastOrDefault(r => r.Stage == EuroStage.Final)?.Ties.FirstOrDefault() : null;
            if (final == null || !final.WinnerId.HasValue) return null;
            return final.WinnerId.Value == final.HighId ? final.LowId : final.HighId;
        }

        /// <summary>Arşivdeki bütün maçlar (lig, Championship ve play-off'u, Avrupa kupaları, FA Cup).</summary>
        public IEnumerable<Match> AllMatches() => Fixture.Matches.AsEnumerable()
            .Concat(ChampionshipFixture?.Matches ?? Enumerable.Empty<Match>())
            .Concat(ChampionshipPlayoff?.AllMatches ?? Enumerable.Empty<Match>())
            .Concat(ChampionsLeague?.AllMatches ?? Enumerable.Empty<Match>())
            .Concat(EuropaLeague?.AllMatches ?? Enumerable.Empty<Match>())
            .Concat(FaCup?.AllMatches ?? Enumerable.Empty<Match>());

        /// <summary>
        /// Biten sezonu dünyadan alır. Sezon geçişinde, kulüpler lig değiştirmeden ve fikstürler yenilenmeden çağrılır: yarışma nesneleri kopyalanmaz, arşive geçer (dünya ardından yenilerini kurar).
        /// Oyuncu istatistikleri kopyalanır (dünyadaki sayaçlar ardından sıfırlanır). İnsan kulübü oynamayan maçların özeti atılır.
        /// </summary>
        /// <param name="clubOf">Oyuncuların sezonun son günündeki kulüpleri (oyuncu id → kulüp id): sözleşmeler arşivden önce biter, serbest kalan oyuncu oynadığı kulüple saklanır. null: bugünkü kulüp.</param>
        public static SeasonArchive Capture(World w, IEnumerable<int> relegated, IEnumerable<int> promoted, IDictionary<int, int> clubOf = null)
        {
            var a = new SeasonArchive
            {
                Season = w.Calendar.Season, Year = w.SeasonYear,
                Fixture = w.Fixture, ChampionshipFixture = w.ChampionshipFixture, ChampionshipPlayoff = w.ChampionshipPlayoff,
                ChampionsLeague = w.ChampionsLeague, EuropaLeague = w.EuropaLeague, FaCup = w.FaCup,
            };
            a.SuperLigClubIds.AddRange(w.SuperLigClubIds); a.ChampionshipClubIds.AddRange(w.ChampionshipClubIds);
            a.LeagueOrder.AddRange(Promotion.LeagueOrder(w)); a.ChampionshipOrder.AddRange(Promotion.ChampionshipOrder(w));
            a.RelegatedIds.AddRange(relegated); a.PromotedIds.AddRange(promoted);
            foreach (var m in a.AllMatches())
                if (m.Summary != null && w.GetClub(m.HomeClubId)?.IsHuman != true && w.GetClub(m.AwayClubId)?.IsHuman != true) m.Summary = null;
            foreach (var p in w.Players)
            {
                PlayerSeason ps = null;
                foreach (var kind in Kinds)
                {
                    var cs = p.StatsIn((int)kind); if (cs == null || cs.Played == 0) continue;
                    ps ??= new PlayerSeason { PlayerId = p.Id, ClubId = clubOf != null ? (clubOf.TryGetValue(p.Id, out int cid) ? cid : -1) : p.ClubId ?? -1 };
                    ps.Stats[(int)kind] = new CompStats
                    {
                        Apps = cs.Apps, SubApps = cs.SubApps, Goals = cs.Goals, Assists = cs.Assists, MotM = cs.MotM, Yellows = cs.Yellows, Reds = cs.Reds,
                        CleanSheets = cs.CleanSheets, Shots = cs.Shots, Minutes = cs.Minutes, Rated = cs.Rated, RatingSum = cs.RatingSum,
                    };
                }
                if (ps != null) a.Players.Add(ps);
            }
            return a;
        }
    }

    /// <summary>Oyuncunun arşivlenmiş bir sezonu: sezonun son günündeki kulübü (−1: kulüpsüz) ve yarışma başına istatistikleri (anahtar (int)CompetitionKind; SeasonArchive.Players).</summary>
    public sealed class PlayerSeason
    {
        public int PlayerId { get; set; }
        public int ClubId { get; set; } = -1;
        public Dictionary<int, CompStats> Stats { get; } = new Dictionary<int, CompStats>();
        public CompStats StatsIn(int comp) => Stats.TryGetValue(comp, out var cs) ? cs : null;
    }
}
