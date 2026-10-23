using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim.Matches
{
    /// <summary>Hücum zincirinin evresi: kendi yarı sahasında kurma → orta sahada ilerleme → son üçlükte pozisyon yaratma → şut.</summary>
    public enum MatchPhase { BuildUp, Progress, Create, Shot }
    public enum Lane { Left, Centre, Right }
    /// <summary>Pozisyon türleri; temel xG değerleri GameConfig.MatchXg (aynı sırayla).</summary>
    public enum ChanceType { Header, OneOnOne, CutBack, BoxShot, LongShot, Penalty, FreeKick, Corner }
    public enum ShotOutcome { Goal, Saved, Missed, Blocked, Post }   // Post: direkten döner (isabetsiz sayılır)
    public enum MatchEventType { KickOff, HalfTime, FullTime, Possession, Step, LongBall, Turnover, Counter, Chance, Goal, Foul, YellowCard, RedCard, Injury, Substitution, Corner, Penalty, Tackle, Interception }   // Tackle: ikili mücadele (Success = hücumcu kazandı); Interception: pas kesme (Team = pası veren takım)

    /// <summary>Oyuncu bileşik puanları (1–20 ölçeği; MatchRatings.Compute). Düellolar bunlarla oynanır.</summary>
    public enum Comp { BuildUp, Carry, Create, Cross, Finish, LongShot, Heading, Defend, Press, Aerial, Pace, GkStop, GkAerial, GkDist, FreeKick, Penalty, Count }

    /// <summary>Maç olayı: saniye, tür, takım (0 ev / 1 deplasman), koridor, evre, oyuncular, sonuç. 2D görsel ve yorum bu akıştan üretilir.</summary>
    public sealed class MatchEvent
    {
        public int Second { get; set; }
        /// <summary>Olayın tam zamanı (motor saniyesi, 0,5 sn çözünürlük). Second tam saniyeye yuvarlanmıştır; ekran yorum satırını ve faul düdüğünü buna göre verir — yoksa olay bir saniyeye kadar erken görünüyor, faul "rakip yakında değilken" çalınıyordu.</summary>
        public double At { get; set; }
        /// <summary>Gösterim dakikası — süren dakika (0:30 → 1'; 10:30 → 11'), ikinci yarıda 45 + ilk yarıdan bu yana geçen süre (ilk yarının uzatması sayılmaz; yoksa ikinci yarı yorumu saatin 2–4 dakika önünde gidiyordu).
        /// Uzatmada 45 / 90'da durur, fazlası Added ("45+2", "90+3"). Motor Emit'te yazar.</summary>
        public int Minute { get; set; }
        /// <summary>Uzatma dakikası (0 = normal süre).</summary>
        public int Added { get; set; }
        /// <summary>"11", "45+2", "90+3" (kesme işareti çağıranın).</summary>
        public string MinuteText => Added > 0 ? $"{Minute}+{Added}" : Minute.ToString();
        public MatchEventType Type { get; set; }
        public int Team { get; set; }
        public Lane Lane { get; set; }
        public MatchPhase Phase { get; set; }
        public int PlayerId { get; set; } = -1;     // oyuncu (hücumda top taşıyan / şutu atan / faulü yiyen; kartta kartı gören)
        public int OtherId { get; set; } = -1;      // rakip (düelloda savunan / kaleci) ya da asist
        public bool Success { get; set; }
        public ChanceType Chance { get; set; }
        public double Xg { get; set; }
        public ShotOutcome Outcome { get; set; }
        public int Chain { get; set; }              // top sahipliği sırası
        public string Text { get; set; } = "";      // yorum satırı (İngilizce; yalnızca gösterilecek olaylarda)
        public int HomeGoals { get; set; }
        public int AwayGoals { get; set; }
    }

    /// <summary>Bir top sahipliği (hücum zinciri): başlangıç/bitiş saniyesi, olayları, tehlike düzeyi. Haylayt seçimi buradan: gol her zaman, sonra xG'ye göre.</summary>
    public sealed class MatchChain
    {
        public int Index { get; set; }
        public int Team { get; set; }
        public int StartSecond { get; set; }
        public int EndSecond { get; set; }
        public MatchPhase StartPhase { get; set; }
        public bool Counter { get; set; }
        public List<MatchEvent> Events { get; } = new List<MatchEvent>();
        public bool Shot { get; set; }
        public bool Goal { get; set; }
        public double Xg { get; set; }
        /// <summary>0 hiç · 1 yarım pozisyon (son üçlüğe girdi) · 2 pozisyon (şut) · 3 büyük pozisyon (xG ≥ 0,2) · 4 gol.</summary>
        public int Highlight { get; set; }
        /// <summary>Sahiplikte topun (tutan oyuncuda, ceza sahası genişliği içinde) rakip kaleye en çok yaklaştığı nokta, takım bakışıyla metre (0 kendi kale çizgisi, 105 rakip kale çizgisi); 88,5 ceza sahası çizgisi. Köşe vuruşu ve kenardan orta sayılmaz.</summary>
        public double Depth { get; set; }
    }

    public sealed class TeamStats
    {
        public int Goals, Shots, OnTarget, Blocked, BigChances, Corners, Fouls, Yellows, Reds, Offsides, OffsideTraps;   // OffsideTraps: ofsayt tuzağı talimatıyla hattın öne bastığı pas sayısı
        public double Xg;
        public int PossessionSeconds;
        public int Chains, FinalThirdEntries, LongBalls, Counters;
        public int Tackles, TacklesWon, Interceptions;   // ikili mücadele (müdahale) sayısı ve kazanılanı; pas kesme
        public double PossessionPct(TeamStats other) { int t = PossessionSeconds + other.PossessionSeconds; return t == 0 ? 50 : 100.0 * PossessionSeconds / t; }
    }

    /// <summary>Oyuncunun maç kaydı: yer, süre, puan (6,0 taban), gol/asist, düellolar, kurtarışlar, kartlar, sakatlık.</summary>
    public sealed class PlayerMatch
    {
        public int PlayerId { get; set; }
        public int Team { get; set; }
        public string Slot { get; set; } = "";
        public bool Started { get; set; }
        public int OnSecond { get; set; } = -1;
        public int OffSecond { get; set; } = -1;
        public int MinutesPlayed(int totalSeconds) => OnSecond < 0 ? 0 : Math.Max(0, ((OffSecond < 0 ? totalSeconds : OffSecond) - OnSecond) / 60);
        /// <summary>Puan birikimi (olaylarla değişir); Rating = 6,7 + Points (3–10). Oynamayan 0.</summary>
        public double Points { get; set; }
        public bool Played => OnSecond >= 0;
        public double Rating => Played ? Math.Round(Math.Max(3.0, Math.Min(10.0, 6.7 + Points)), 1) : 0;
        /// <summary>Sonuç payı (maç sürerken motor her adımda o anki skora göre yazar: galibiyet / mağlubiyet / fark, gol yememe, olay dengesi); maç bitince Points'e katılır ve sıfırlanır. Canlı puanda maçın ilerleyişiyle açılır — son düdükte sıçrama olmaz.</summary>
        public double ResultPts { get; set; }
        /// <summary>Canlı puan (maç sürerken): puan birikimi maçın ilerleyişine göre açılır — 0'da ×0,6, bitişte ×1,0; sonuç payı ilerleyişle doğrusal (bitişte tam) — erken dakikalarda birkaç ikili mücadele puanı uçurmaz, maç ilerledikçe gerçek değerine oturur, son düdükte değişmez.</summary>
        public double RatingAt(double progress) { double pr = Math.Max(0, Math.Min(1, progress)); return Played ? Math.Round(Math.Max(3.0, Math.Min(10.0, 6.7 + Points * (0.6 + 0.4 * pr) + ResultPts)), 1) : 0; }   // sonuç payı motorda sahadaki süreyle zaten ölçekli
        public int Goals, Assists, Shots, OnTarget, DuelsWon, DuelsLost, ChancesCreated, Saves, Fouls, Yellow;
        public bool Red;
        public InjurySeverity? Injury { get; set; }
        public double EnergyEnd { get; set; }
    }

    /// <summary>Maç raporu: skor, olaylar, zincirler, takım istatistikleri, oyuncu kayıtları. Aynı girdi + seed → aynı rapor (ağ).</summary>
    public sealed class MatchReport
    {
        public int Seed { get; set; }
        public string HomeName { get; set; } = "";
        public string AwayName { get; set; } = "";
        public int HomeGoals { get; set; }
        public int AwayGoals { get; set; }
        public int TotalSeconds { get; set; }
        public int FirstHalfSeconds { get; set; }
        public List<MatchEvent> Events { get; } = new List<MatchEvent>();
        public List<MatchChain> Chains { get; } = new List<MatchChain>();
        public TeamStats[] Stats { get; } = { new TeamStats(), new TeamStats() };
        public List<PlayerMatch> Players { get; } = new List<PlayerMatch>();
        public IEnumerable<MatchEvent> Goals => Events.Where(e => e.Type == MatchEventType.Goal);
        /// <summary>Haylaytlar: goller + en tehlikeli n atak (xG sırası), zaman sırasıyla.</summary>
        public List<MatchChain> Highlights(int dangerous = 6)
        {
            var goals = Chains.Where(c => c.Goal).ToList();
            var others = Chains.Where(c => !c.Goal && c.Shot).OrderByDescending(c => c.Xg).Take(dangerous).ToList();
            return goals.Concat(others).OrderBy(c => c.StartSecond).ToList();
        }
        public string Score => $"{HomeGoals}-{AwayGoals}";
    }

    /// <summary>Canlı ekran için oyuncu görünümü (MatchSim.Live).</summary>
    public sealed class LivePlayer
    {
        public int PlayerId; public string Slot = ""; public bool OnPitch, Gk, Used; public int Row; public double Energy; public PlayerMatch Rec;
    }

    /// <summary>Motora verilen takım: kulüp, kadro (ilk 11 + yedekler), taktik, ev sahibi mi, seyirci doluluğu 0–1.</summary>
    public sealed class MatchTeamInput
    {
        public Club Club { get; set; }
        public string Name { get; set; }
        public Lineup Lineup { get; set; }
        public Tactic Tactic { get; set; }
        public bool Home { get; set; }
        /// <summary>Galibiyet primi / aylık maaş yükü (0 = prim yok): takım canlanması MatchBonusBoost × √min(1, oran) — bkz. MatchSim.Build.</summary>
        public double BonusRatio { get; set; }
        /// <summary>İnsan menajerin takımı: motor kendiliğinden oyuncu değiştirmez (yorgunluk değişikliği yok; yalnız sakatlanan oyuncu zorunlu olarak değiştirilir), taktik tepkisi vermez.</summary>
        public bool Human { get; set; }
        public double Crowd { get; set; } = 1.0;
        /// <summary>Kadro kaynağı (World.PlayersOf yerine; testte klonlar için).</summary>
        public List<Player> Players { get; set; }
    }
}
