using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using SuperLig.Core.Commands;
using SuperLig.Core.Model;
using SuperLig.Core.WorldGen;

namespace SuperLig.Core.Save
{
    /// <summary>
    /// Kayıt yalnızca host'ta. Dünya, CSV + seed'den yeniden kurulur; yalnızca değişen durum saklanır
    /// (takvim, insan kulüpleri, oyuncu transferleri, fikstür sonuçları, gelen kutuları).
    /// İskelet aşaması: oyuncu nitelik değişimleri henüz yok; eklendiğinde buraya "AttributeDelta" listesi gelir.
    /// </summary>
    [DataContract]
    public sealed class SaveData
    {
        [DataMember] public int Version = 2;
        [DataMember] public int Seed;
        [DataMember] public int HumanCount = 4;
        [DataMember] public string SeasonStart;
        [DataMember] public string Today;
        [DataMember] public int Season;
        [DataMember] public int DayIndex;
        [DataMember] public List<HumanClubData> HumanClubs = new List<HumanClubData>();
        [DataMember] public List<PlayerMove> Moves = new List<PlayerMove>();       // csv kulübünden farklı yerdeki oyuncular
        [DataMember] public List<MatchResult> Results = new List<MatchResult>();
        [DataMember] public List<InboxData> Inbox = new List<InboxData>();
    }

    [DataContract] public sealed class HumanClubData
    {
        [DataMember] public int Seat; [DataMember] public string Name; [DataMember] public string Manager; [DataMember] public long Balance, TransferBudget, WageBudget;
        [DataMember] public string ShortName, PrimaryColor, SecondaryColor, StadiumName;
        [DataMember] public long BudgetTotal, BudgetMainTeam, BudgetFacilities, BudgetStadium, BudgetScout, BudgetCoach, BudgetYouth; [DataMember] public bool BudgetAllocated;
    }
    [DataContract] public sealed class PlayerMove { [DataMember] public int PlayerId; [DataMember] public int? ClubId; }
    [DataContract] public sealed class MatchResult { [DataMember] public int Round; [DataMember] public int Home, Away, Hg, Ag; }
    [DataContract] public sealed class InboxData { [DataMember] public int Seat; [DataMember] public string Date; [DataMember] public string Kind; [DataMember] public string Title, Body; [DataMember] public bool Read; }

    public static class SaveGame
    {
        public static SaveData Capture(GameSession session, World freshWorld)
        {
            var w = session.World;
            var d = new SaveData
            {
                Seed = w.Settings.Seed,
                HumanCount = w.Settings.HumanCount,
                SeasonStart = w.Settings.SeasonStart.ToString("o"),
                Today = w.Calendar.Today.ToString("o"),
                Season = w.Calendar.Season,
                DayIndex = w.Calendar.DayIndex,
            };
            foreach (var c in w.Clubs.Where(c => c.IsHuman))
                d.HumanClubs.Add(new HumanClubData
                {
                    Seat = c.Seat, Name = c.Name, Manager = c.ManagerName, Balance = c.Balance, TransferBudget = c.TransferBudget, WageBudget = c.WageBudgetWeekly,
                    ShortName = c.ShortName, PrimaryColor = c.PrimaryColor, SecondaryColor = c.SecondaryColor, StadiumName = c.StadiumName,
                    BudgetTotal = c.Budget.Total, BudgetMainTeam = c.Budget.MainTeam, BudgetFacilities = c.Budget.Facilities, BudgetStadium = c.Budget.Stadium, BudgetScout = c.Budget.Scout, BudgetCoach = c.Budget.Coach, BudgetYouth = c.Budget.Youth, BudgetAllocated = c.Budget.Allocated
                });
            // CSV'deki kulübünden farklı yerde olan oyuncular
            foreach (var p in w.Players)
            {
                var fresh = freshWorld.GetPlayer(p.Id);
                if (fresh == null || fresh.ClubId != p.ClubId) d.Moves.Add(new PlayerMove { PlayerId = p.Id, ClubId = p.ClubId });
            }
            foreach (var m in w.Fixture.Matches.Where(m => m.Played))
                d.Results.Add(new MatchResult { Round = m.Round, Home = m.HomeClubId, Away = m.AwayClubId, Hg = m.HomeGoals, Ag = m.AwayGoals });
            for (int s = 0; s < World.HumanSeats; s++)
                foreach (var msg in session.Inbox[s])
                    d.Inbox.Add(new InboxData { Seat = s, Date = msg.Date.ToString("o"), Kind = msg.Kind.ToString(), Title = msg.Title, Body = msg.Body, Read = msg.Read });
            return d;
        }

        /// <summary>Kaydı, aynı CSV ile yeniden kurulan dünyaya uygular.</summary>
        public static GameSession Restore(SaveData d, IEnumerable<string[]> csvRows, WorldSettings settings, int occupiedSeats, out WorldBuilder.BuildReport report)
        {
            settings.Seed = d.Seed;
            if (d.HumanCount >= 2) settings.HumanCount = d.HumanCount;
            settings.SeasonStart = DateTime.Parse(d.SeasonStart, null, System.Globalization.DateTimeStyles.RoundtripKind);
            var world = WorldBuilder.Build(csvRows, settings, out report);
            var session = new GameSession(world, occupiedSeats);
            world.Calendar.Today = DateTime.Parse(d.Today, null, System.Globalization.DateTimeStyles.RoundtripKind);
            world.Calendar.Season = d.Season;
            world.Calendar.DayIndex = d.DayIndex;
            foreach (var h in d.HumanClubs)
            {
                var c = world.GetHumanClub(h.Seat);
                if (c == null) continue;
                c.Name = h.Name; c.ManagerName = h.Manager; c.Balance = h.Balance; c.TransferBudget = h.TransferBudget; c.WageBudgetWeekly = h.WageBudget;
                if (!string.IsNullOrEmpty(h.ShortName)) c.ShortName = h.ShortName;
                if (!string.IsNullOrEmpty(h.PrimaryColor)) c.PrimaryColor = h.PrimaryColor;
                if (!string.IsNullOrEmpty(h.SecondaryColor)) c.SecondaryColor = h.SecondaryColor;
                if (!string.IsNullOrEmpty(h.StadiumName)) c.StadiumName = h.StadiumName;
                if (h.BudgetTotal > 0)
                    c.Budget = new ClubBudget { Total = h.BudgetTotal, MainTeam = h.BudgetMainTeam, Facilities = h.BudgetFacilities, Stadium = h.BudgetStadium, Scout = h.BudgetScout, Coach = h.BudgetCoach, Youth = h.BudgetYouth, Allocated = h.BudgetAllocated };
            }
            foreach (var mv in d.Moves)
            {
                var p = world.GetPlayer(mv.PlayerId);
                if (p != null) world.MovePlayer(p, mv.ClubId.HasValue ? world.GetClub(mv.ClubId.Value) : null);
            }
            foreach (var r in d.Results)
            {
                var m = world.Fixture.Matches.FirstOrDefault(x => x.Round == r.Round && x.HomeClubId == r.Home && x.AwayClubId == r.Away);
                if (m != null) { m.Played = true; m.HomeGoals = r.Hg; m.AwayGoals = r.Ag; }
            }
            foreach (var i in d.Inbox)
                session.Inbox[i.Seat].Add(new InboxMessage { Date = DateTime.Parse(i.Date, null, System.Globalization.DateTimeStyles.RoundtripKind), Kind = Enum.Parse<InboxKind>(i.Kind), Title = i.Title, Body = i.Body, Read = i.Read });
            return session;
        }

        public static string ToJson(SaveData d)
        {
            var ser = new DataContractJsonSerializer(typeof(SaveData));
            using var ms = new MemoryStream();
            ser.WriteObject(ms, d);
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        public static SaveData FromJson(string json)
        {
            var ser = new DataContractJsonSerializer(typeof(SaveData));
            using var ms = new MemoryStream(Encoding.UTF8.GetBytes(json));
            return (SaveData)ser.ReadObject(ms);
        }

        public static void WriteFile(string path, SaveData d) => File.WriteAllText(path, ToJson(d), Encoding.UTF8);
        public static SaveData ReadFile(string path) => FromJson(File.ReadAllText(path, Encoding.UTF8));
    }
}
