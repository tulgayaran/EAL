using System;
using System.Collections.Generic;
using System.Linq;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// ARKA PLAN LİGİ (tasarım §2.11): kurulumda seçilen ya da zorunlu olan, Premier League ve Championship dışındaki her lig. Yalnız yapay zekâ kulüpleri oynar; maçları ligin gününün gün sonunda
    /// öteki maçlarla aynı motorla oynanır (World.AllMatches'tedir), ekranda maç gösterilmez. Tek tablo, <see cref="Legs"/> devreli; takvim Sim.LeaguePlan'dan, fikstür Fixture.GenerateLegs'ten.
    /// YAYIM: tablo, skorlar ve fikstür haftada bir — pazar gün sonunda — yayımlanır (LeaguePlan.PublishedThrough): hafta içinde oynanmış maç ekranda oynanmamış görünür (<see cref="Shown"/>);
    /// maçın oyunculara etkisi (kondisyon, sakatlık, ceza, maç ve gol sayıları) oynandığı gün işlenir.
    /// Maçlarda maç sonu özeti tutulmaz (Match.Summary boş); seyirci hesaplanır (ev sahibi etkisi), gelir ve gider işlenmez (kasa yalnız ligimizin kulüplerinde tutulur).
    /// </summary>
    public sealed class League
    {
        /// <summary>Lig anahtarı (katalog ve Club.LeagueKey ile aynı: "Germany - Bundesliga").</summary>
        public string Key = "";
        public string Name = "", Country = "";
        /// <summary>Ülke içi kademe (1 = en üst).</summary>
        public int Tier;
        /// <summary>Devre sayısı ve çıkma – düşme sayıları (katalogdan; çıkma ve düşme sezon geçişinde kullanılır).</summary>
        public int Legs, Promotion, Playoff, Relegation;
        /// <summary>Ligin günü (LeaguePlan.AssignDays).</summary>
        public DayOfWeek Day;
        public List<int> ClubIds { get; } = new List<int>();
        public Fixture Fixture { get; set; } = new Fixture();

        // Tarih dizini (kayda girmez): fikstür değişince yeniden kurulur
        private Dictionary<DateTime, List<Match>> _byDay; private Fixture _byDayOf; private int _byDayCount;
        private static readonly List<Match> None = new List<Match>();
        /// <summary>Ligin o günkü maçları (tur ve ev sahibi sırasıyla).</summary>
        public List<Match> On(DateTime day)
        {
            if (_byDay == null || !ReferenceEquals(_byDayOf, Fixture) || _byDayCount != Fixture.Matches.Count)
            {
                var map = new Dictionary<DateTime, List<Match>>();
                foreach (var m in Fixture.Matches) { if (!map.TryGetValue(m.Date.Date, out var list)) map[m.Date.Date] = list = new List<Match>(); list.Add(m); }
                _byDay = map; _byDayOf = Fixture; _byDayCount = Fixture.Matches.Count;
            }
            return _byDay.TryGetValue(day.Date, out var res) ? res : None;
        }

        /// <summary>Maçın sonucu ekranda görünür mü: oynandı ve günü son yayımın (bugünden önceki son pazar) içinde.</summary>
        public static bool Shown(Match m, DateTime today) => m != null && m.Played && (m.Competition != CompetitionKind.League || m.Date.Date <= LeaguePlan.PublishedThrough(today));
        /// <summary>Yayımlanmış maçlar (tablo ve sonuç listesi bunlardan kurulur).</summary>
        public IEnumerable<Match> Published(DateTime today) { var through = LeaguePlan.PublishedThrough(today); return Fixture.Matches.Where(m => m.Played && m.Date.Date <= through); }
        /// <summary>Yayımlanmış son tur (hiç yoksa 0).</summary>
        public int PublishedRound(DateTime today) { int r = 0; foreach (var m in Published(today)) if (m.Round > r) r = m.Round; return r; }
        public bool Finished => Fixture.Matches.Count > 0 && Fixture.Matches.All(m => m.Played);
        public override string ToString() => $"{Key}: {ClubIds.Count} kulüp, {Legs} devre, {Fixture.RoundCount} tur, {Day}";
    }
}
