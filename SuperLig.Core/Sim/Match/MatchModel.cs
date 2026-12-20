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
    public enum ShotOutcome { Goal, Saved, Missed, Blocked, Post, Pending }   // Post: direkten döner (isabetsiz sayılır)
    // Red / RedCard ile birlikte kullanılır. Eski maç özetlerinde ihraç nedeni saklanmıyordu.
    public enum DismissalKind : byte { Unknown = 0, StraightRed = 1, SecondYellow = 2 }

    public enum MatchEventType { KickOff, HalfTime, FullTime, Possession, Step, LongBall, Turnover, Counter, Chance, Goal, Foul, YellowCard, RedCard, Injury, Substitution, Corner, Penalty, Tackle, Interception, Shout, Offside, ExtraTime, EtHalfTime, PenaltiesStart, Shootout, OwnGoal, NonShotGoal }   // Tackle: ikili mücadele (Success = hücumcu kazandı); Interception: pas kesme (Team = pası veren takım); Shout: menajer bağırışı (Success = takım olumlu karşıladı); Penalty: penaltı verildi (Team = kazanan takım, PlayerId = vurucu, OtherId = faulü yapan)

    /// <summary>Kenar bağırışları (SHOUTS): motor bağlama göre (skor, dakika, takımın oyunu, kartlar) olumlu / nötr / olumsuz karşılar — MatchSim.ApplyShout. Biri yapılınca hepsi 15–20 maç dakikası (motorun kurası) kapalı; devre arası sayacı sıfırlar.</summary>
    public enum Shout { Encourage, DemandMore, Concentrate, CalmDown, Praise, Berate }
    public static class Shouts
    {
        public const int Count = 6;
        public static string Label(Shout s) => s switch { Shout.Encourage => "Encourage", Shout.DemandMore => "Demand More", Shout.Concentrate => "Concentrate", Shout.CalmDown => "Calm Down", Shout.Praise => "Praise", _ => "Berate" };
        /// <summary>Kartlardaki yüz: −3 Deflated · −2 Frustrated · −1 Nervous · 0 Calm · 1 Composed · 2 Motivated · 3 Fired up; 4 Angry (öfke), 5 Distracted (dalgınlık) (MatchSim.StateOf).</summary>
        public static string MoodLabel(int state) => state switch { 5 => "Distracted", 4 => "Angry", 3 => "Fired up", 2 => "Motivated", 1 => "Composed", 0 => "Calm", -1 => "Nervous", -2 => "Frustrated", _ => "Deflated" };
        /// <summary>Durumun açıklaması (kart ipucu).</summary>
        public static string MoodHint(int state) => state switch
        {
            5 => "Switched off — hasn't seen the ball for a while", 4 => "Temper up — a foul or a card is close",
            3 => "Playing on the front foot — everything he touches comes off", 2 => "Confident, wants the ball", 1 => "Settled, doing his job", 0 => "Neutral — nothing special either way",
            -1 => "Edgy, a touch hesitant", -2 => "Annoyed, head going down", _ => "Lost belief — needs a lift",
        };
    }

    /// <summary>Oyuncu bileşik puanları (1–20 ölçeği; MatchRatings.Compute). Düellolar bunlarla oynanır.</summary>
    public enum Comp { BuildUp, Carry, Create, Cross, Finish, LongShot, Heading, Defend, Press, Aerial, Pace, GkStop, GkAerial, GkDist, FreeKick, Penalty, Corner, Count }

    /// <summary>Gün sonu raporunda taşınan isteğe bağlı vuruş ayrıntısı. Kariyer kaydındaki maç özetine eklenmez.</summary>
    public enum ShotStyle : byte { Other, Placed, Driven, Volley }

    public sealed class ShotIntent
    {
        public int Id { get; }
        public double KickedAt { get; }
        public ShotStyle Style { get; }
        public double X { get; }
        public double Y { get; }
        public double Z { get; }
        public double AimY { get; }
        public double AimHeight { get; }
        public double Speed { get; }
        public double Xg { get; }
        internal ShotIntent(int id, double kickedAt, ShotStyle style, double x, double y, double z,
            double aimY, double aimHeight, double speed, double xg)
        {
            Id = id; KickedAt = kickedAt; Style = style; X = x; Y = y; Z = z;
            AimY = aimY; AimHeight = aimHeight; Speed = speed; Xg = xg;
        }
    }

    public sealed class ShotMeasurement
    {
        public double Probability { get; }
        public double? Xgot { get; }
        public int KeeperId { get; }
        public double Arrival { get; }
        public bool ProtectedSave { get; }

        public ShotIntent Intent { get; }
        public int ContactPlayerId { get; }
        public double ContactX { get; }
        public double ContactY { get; }
        public double ContactZ { get; }

        internal ShotMeasurement(double probability, double? xgot, int keeperId, double arrival, bool protectedSave,
            ShotIntent intent = null, int contactPlayerId = -1, double x = 0, double y = 0, double z = 0)
        {
            Probability = probability;
            Xgot = xgot;
            KeeperId = keeperId;
            Arrival = arrival;
            ProtectedSave = protectedSave;
            Intent = intent; ContactPlayerId = contactPlayerId;
            ContactX = x; ContactY = y; ContactZ = z;
        }
    }

    /// <summary>Takım veya oyuncunun gösterim saatine kadar gerçekleşen vuruşları.
    /// Kısmi veri bir toplammış gibi sunulmaz. İsabetsiz vuruş için hedef ölçümü gerekmez.</summary>
    public struct ShotTotals
    {
        public int Shots { get; private set; }
        public int Goals { get; private set; }
        public int Saved { get; private set; }
        public int Blocked { get; private set; }
        public int Posts { get; private set; }
        public int BigChances { get; private set; }
        public int OnTarget => Goals + Saved;
        public int Missed => Shots - OnTarget - Blocked - Posts;
        public double Xg { get; private set; }
        private double probability, xgot;
        private int estimated, measured;
        public double? FinishTotal => estimated == Shots ? probability : (double?)null;
        public double? Xgot => measured == OnTarget ? xgot : (double?)null;

        internal void Add(MatchEvent e)
        {
            Shots++;
            Xg += e.Xg;
            if (e.Xg >= 0.20) BigChances++;
            if (e.Measurement != null) { probability += e.Measurement.Probability; estimated++; }
            if (e.Type == MatchEventType.Goal) Goals++;
            else if (e.Outcome == ShotOutcome.Saved) Saved++;
            else
            {
                if (e.Outcome == ShotOutcome.Blocked) Blocked++;
                if (e.Outcome == ShotOutcome.Post) Posts++;
                return;
            }
            if (e.Measurement?.Xgot is double value) { xgot += value; measured++; }
        }
    }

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
        public DismissalKind Dismissal { get; set; }
        // Aynı maçtaki fiziksel müdahale ve varsa doğurduğu sakatlık. 0 = temas yok.
        public int ContactId { get; set; }
        public float ContactRisk { get; set; }
        public int Team { get; set; }
        public Lane Lane { get; set; }
        public MatchPhase Phase { get; set; }
        public int PlayerId { get; set; } = -1;     // oyuncu (hücumda top taşıyan / şutu atan / faulü yiyen; kartta kartı gören)
        public int OtherId { get; set; } = -1;      // rakip (düelloda savunan / kaleci) ya da asist
        public bool Success { get; set; }
        public ChanceType Chance { get; set; }
        [field: NonSerialized] public ShotMeasurement Measurement { get; internal set; }
        public bool IsGoal => Type == MatchEventType.Goal || Type == MatchEventType.OwnGoal || Type == MatchEventType.NonShotGoal;
        public bool IsPlayerGoal => IsGoal && Type != MatchEventType.OwnGoal;
        public bool IsGoalVisible(double clock) => IsGoal && At <= clock && (Measurement == null || Measurement.Arrival <= clock);
        public bool IsShotVisible(double clock) =>
            (Type == MatchEventType.Goal || Type == MatchEventType.Chance) &&
            At <= clock && (Measurement == null || Measurement.Arrival <= clock);
        public double Xg { get; set; }
        /// <summary>Ofsayt olayında: oyuncunun pas anında ofsayt çizgisinin (sondan ikinci rakip) kaç metre ötesinde olduğu — kılpayı ofsayt (0,3 m+).</summary>
        public double Margin { get; set; }
        /// <summary>Şut olayında (Chance / Goal): vuruşun kale ortasına uzaklığı, m (altıpas &lt; 6, ceza sahası çizgisi 16,5) — istatistik ve kalibrasyon (şutların bölgelere dağılımı).</summary>
        public double Dist { get; set; }
        public ShotOutcome Outcome { get; set; }
        /// <summary>Sakatlık olayında: sakatlığın ağırlığı (çıkış ve ağırlaşma dâhil) — maç ekranının afişi bunu yazar ("MODERATE INJURY"); öbür olaylarda null.</summary>
        public InjurySeverity? Severity { get; set; }
        public int Chain { get; set; }              // top sahipliği sırası
        public string Text { get; set; } = "";      // yorum satırı (İngilizce; yalnızca gösterilecek olaylarda)
        /// <summary>Gizli olay (karar: taktik ve bağırış gizli işlerdir): stil / mentalite değişikliği, hazır taktiğe geçiş, talimatların etkimesi ve bağırış — iki takımda da. Olay raporda ve maç kaydında
        /// durur (motor ve kayıt aynı), maç ekranının yorum şeridi göstermez.</summary>
        public bool Secret { get; set; }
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
        public int Goals, Shots, OnTarget, Blocked, BigChances, Corners, Fouls, Yellows, Reds, Offsides;
        public double Xg;
        public double PossessionSeconds { get; internal set; }
        public int Chains, FinalThirdEntries, LongBalls, Counters;
        public int Tackles, TacklesWon, Dribbles, Interceptions;   // ikili mücadele (müdahale) sayısı ve kazanılanı; pas kesme
        public int Passes, PassesOk;   // pas denemesi ve tamamlanan (maç sonunda motordan yazılır — kare kaydı olmadan da maç sonu ekranı pasları gösterir)
        public double PossessionPct(TeamStats other)
        {
            double total = PossessionSeconds + other.PossessionSeconds;
            return total > 0 ? 100.0 * PossessionSeconds / total : -1;
        }
    }

    /// <summary>Oyuncunun maç kaydı: yer, süre, puan (6,0 taban), gol/asist, düellolar, kurtarışlar, kartlar, sakatlık.</summary>
    public sealed class PlayerMatch
    {
        public int PlayerId { get; set; }
        public int Team { get; set; }
        public string Slot { get; set; } = "";
        public bool Started { get; set; }
        // Tam saniye alanları eski olay saatiyle uyumludur. Ortak süre için yarım adımları da sakla.
        public double OnTime { get; set; } = -1;
        public double OffTime { get; set; } = -1;
        public int OnSecond { get => (int)OnTime; set => OnTime = value; }
        public int OffSecond { get => (int)OffTime; set => OffTime = value; }
        public double ExitTime(int end) => OffTime < 0 ? end : Math.Min(end, OffTime);
        public int MinutesPlayed(int totalSeconds) => OnTime < 0 ? 0 : (int)(Math.Max(0, ExitTime(totalSeconds) - OnTime) / 60);
        /// <summary>Puan birikimi (olaylarla değişir); Rating = 6,7 + Points (3–10). Oynamayan 0.</summary>
        public double Points { get; set; }
        public bool Played => OnSecond >= 0;
        public double Rating => Played ? Math.Round(Math.Max(3.0, Math.Min(10.0, 6.7 + Points)), 1) : 0;
        /// <summary>Oyuncunun sahadaki süresine göre motorun güncellediği düzeltme. Bitişte Points'e aktarılır.</summary>
        public double ResultPts { get; set; }
        /// <summary>Süre düzeltmesi zaten ResultPts içinde. Maç saatiyle ikinci kez ölçekleme yapılmaz.</summary>
        public double RatingAt(double progress) => Played ? Math.Round(Math.Max(3.0, Math.Min(10.0, 6.7 + Points + ResultPts)), 1) : 0;
        public int Goals, Assists, Shots, OnTarget, DuelsWon, DuelsLost, ChancesCreated, Saves, Fouls, Yellow;
        public bool Red;
        public DismissalKind Dismissal;
        public InjurySeverity? Injury { get; set; }
        public double EnergyEnd { get; set; }
    }

    /// <summary>Maç raporu: skor, olaylar, zincirler, takım istatistikleri, oyuncu kayıtları. Aynı girdi + seed → aynı rapor (ağ).</summary>
    /// <summary>Skor satırının altına yazılan olayın türü (LATEST SCORES): gol · penaltıdan gol ("(P)") · kırmızı kart (ad kırmızı) · sakatlanıp çıkan ("(inj)", turuncu — hafif sakatlıkta oyuncu değişikliğiyle çıkan sayılmaz).</summary>
    public enum ScoreItemKind { Goal, PenaltyGoal, RedCard, InjuredOff, PenaltyMissed, OwnGoal }   // PenaltyMissed: kaçan penaltı (kurtarılan, direkten dönen, dışarı giden) — gol değildir, skora girmez

    /// <summary>Skor satırının altındaki bir olay (MatchSim.ScoreItems): saniyesi (sıra ve gösterim sınırı için), takımı (0 ev · 1 deplasman), oyuncusu, gösterim dakikası ("34", "45+2"), türü.</summary>
    public sealed class ScoreItem
    {
        public int Second, Team, PlayerId; public string Minute = ""; public ScoreItemKind Kind;
        public bool IsGoal => Kind == ScoreItemKind.OwnGoal || Kind == ScoreItemKind.Goal || Kind == ScoreItemKind.PenaltyGoal;
        /// <summary>Ekrandaki ek (ad ve dakikadan sonra; LATEST SCORES sayfası ve maç ekranındaki LATEST SCORES kutusu aynı yazıyı kullanır): penaltı golü " (P)", kaçan penaltı " (missed P)",
        /// sakatlanıp çıkan " (inj)"; gol ve kırmızı kartta ek yok (kırmızı kart satırın rengiyle gösterilir).</summary>
        public string Suffix => Kind == ScoreItemKind.OwnGoal ? " (OG)" : Kind == ScoreItemKind.PenaltyGoal ? " (P)" : Kind == ScoreItemKind.PenaltyMissed ? " (missed P)" : Kind == ScoreItemKind.InjuredOff ? " (inj)" : "";
    }

    /// <summary>Maçta OYNANAN taktik seçeneklerinin süreleri (saniye; motor her adımda yazar — MatchSim.TrackTactics): diziliş (Lineup.Formations sırası; hazır dizilişlerin dışındaki şekil OtherFormSec),
    /// stil ve mentalite. Maç kazancı bu sürelerle paylaşılır (TacticFamiliarity.AddMatch).</summary>
    public sealed class TacticUsage
    {
        /// <summary>Diziliş başına saniye: hazır dizilişler (Lineup.Formations sırası), ardından takımın kulübünün kayıtlı özel dizilişleri (TacticFamiliarity.Customs sırası — EnsureForms büyütür).</summary>
        public double[] FormSec { get; private set; } = new double[Lineup.Formations.Length];
        public void EnsureForms(int n) { if (n > FormSec.Length) { var a = FormSec; Array.Resize(ref a, n); FormSec = a; } }
        public double[] StyleSec { get; } = new double[5];
        public double[] MentSec { get; } = new double[5];
        public double OtherFormSec, TotalSec;
        /// <summary>ŞEKİL GÜNLÜĞÜ (rakip raporu — MatchSummary.Shapes): takımın sahadaki on bir yerinin maskesi (bit = Lineup.Pitch sırası) her değiştiğinde (saniye, maske); ilk kayıt maça çıkılan
        /// şekildir. Eksik adamla (kırmızı kart, değişikliksiz sakatlık) oynanan süre son tam şekle yazılır — yeni kayıt açılmaz. Sahada herkesin gördüğü bilgidir (stil / mentalite değil).</summary>
        public List<(int second, int mask)> ShapeLog { get; } = new List<(int, int)>();
    }

    public readonly struct PossessionTime
    {
        public readonly double Home, Away, Neutral;
        public double Active => Home + Away + Neutral;
        public PossessionTime(double home, double away, double neutral)
        { Home = home; Away = away; Neutral = neutral; }

        // Veri yoksa yüzde üretilmez. Deplasman yüzdesi ev sahibi yuvarlandıktan sonra hesaplanır.
        public int Percent(int team)
        {
            if (Home + Away <= 0) return -1;
            int home = (int)Math.Round(100 * Home / (Home + Away));
            return team == 0 ? home : 100 - home;
        }
        public string Label(int team)
        {
            int value = Percent(team);
            return value < 0 ? "—" : value + "%";
        }

        internal PossessionTime Advance(ControlSide side, int ticks)
        {
            double seconds = ticks * MatchSim.Dt;
            return new PossessionTime(Home + (side == ControlSide.Home ? seconds : 0),
                Away + (side == ControlSide.Away ? seconds : 0), Neutral + (side == ControlSide.Neutral ? seconds : 0));
        }
    }

    internal enum ControlSide : byte { Home, Away, Neutral, Dead }

    public sealed class MatchReport
    {
        // Tek zaman çizelgesi. Bitişteki toplamlar, canlı ekranın ve geri sarmanın
        // yalnızca gösterilen ana kadar okuma yapmasını sağlar.
        internal readonly struct ControlRun
        {
            public readonly int End;
            public readonly ControlSide Side;
            public readonly PossessionTime Total;
            public ControlRun(int end, ControlSide side, PossessionTime total)
            { End = end; Side = side; Total = total; }
        }
        internal readonly List<ControlRun> ControlRuns = new List<ControlRun>();
        internal int ControlTicks => ControlRuns.Count == 0 ? 0 : ControlRuns[ControlRuns.Count - 1].End;
        public PossessionTime Possession => ControlRuns.Count == 0 ? default : ControlRuns[ControlRuns.Count - 1].Total;

        internal void AddControl(ControlSide side, int ticks)
        {
            int i = ControlRuns.Count - 1;
            var total = Possession.Advance(side, ticks);
            var run = new ControlRun(ControlTicks + ticks, side, total);
            if (i >= 0 && ControlRuns[i].Side == side) ControlRuns[i] = run;
            else ControlRuns.Add(run);
            if (side == ControlSide.Home) Stats[0].PossessionSeconds = total.Home;
            if (side == ControlSide.Away) Stats[1].PossessionSeconds = total.Away;
        }

        public PossessionTime PossessionAt(double clock)
        {
            if (clock <= 0 || ControlRuns.Count == 0) return default;
            if (clock >= ControlTicks * MatchSim.Dt) return Possession;
            int tick = (int)(clock / MatchSim.Dt);
            int lo = 0, hi = ControlRuns.Count - 1;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (ControlRuns[mid].End < tick) lo = mid + 1; else hi = mid;
            }
            var run = ControlRuns[lo];
            return run.Total.Advance(run.Side, tick - run.End);
        }

        /// <summary>Özet için varsayılan olarak maçın tamamını al. Canlı görünüm kendi saatini verir.</summary>
        public ShotTotals ShotsAt(int team, double clock = double.PositiveInfinity, int playerId = -1)
        {
            var result = new ShotTotals();
            foreach (var e in Events)
            {
                if (e.At > clock) break;
                if (e.Team == team && (playerId < 0 || e.PlayerId == playerId) && e.IsShotVisible(clock))
                    result.Add(e);
            }
            return result;
        }

        // Kaleci değişikliklerinde vuruş anındaki kaleciye yaz. Süre kuralıyla oluşan zorunlu
        // kurtarışları performans olarak sayma. Bilinmeyen hedefte kısmi toplam döndürme.
        public (int faced, double? prevented) KeeperAt(int team, int keeperId, double clock = double.PositiveInfinity)
        {
            double prevented = 0;
            int faced = 0;
            foreach (var e in Events)
            {
                if (e.At > clock) break;
                if (e.Team == team || !e.IsShotVisible(clock) ||
                    (e.Type != MatchEventType.Goal && e.Outcome != ShotOutcome.Saved)) continue;
                var measurement = e.Measurement;
                if (measurement == null) return (0, null);
                if (measurement.KeeperId != keeperId || measurement.ProtectedSave) continue;
                if (!measurement.Xgot.HasValue) return (0, null);
                faced++;
                prevented += measurement.Xgot.Value - (e.Type == MatchEventType.Goal ? 1 : 0);
            }
            return (faced, prevented);
        }

        /// <summary>İki takımın oynadığı taktik seçeneklerinin süreleri (0 ev sahibi, 1 deplasman).</summary>
        public TacticUsage[] Usage { get; } = { new TacticUsage(), new TacticUsage() };
        public int Seed { get; set; }
        public string HomeName { get; set; } = "";
        public string AwayName { get; set; } = "";
        public int HomeGoals { get; set; }
        public int AwayGoals { get; set; }
        public int TotalSeconds { get; set; }
        public int FirstHalfSeconds { get; set; }
        /// <summary>Gösterim ve istatistik için gerçek devre düdüğü. Bir şutun uçuşu
        /// devreyi yarım saniyeye taşıyabilir. Eski tam saniye alanı değişmez.</summary>
        public double HalfTimeAt
        {
            get
            {
                foreach (var e in Events)
                    if (e.Type == MatchEventType.HalfTime) return Math.Max(e.At, FirstHalfSeconds);
                return FirstHalfSeconds;
            }
        }
        /// <summary>Uzatma tabelası (dördüncü hakemin gösterdiği uzatma, dakika; 0 = henüz gösterilmedi): devrenin 45. / 90. dakikasından GameConfig.MatchAddedBoardLead dakika önce motor o anki
        /// uzatmayı yazar — EN AZ uzatmadır (tam dakikaya aşağı yuvarlı; sonradan oyalanmayla uzayabilir, kısalmaz). Maç ekranı skorun yanında kırmızı "+3" gösterir.</summary>
        public int AddedFirst { get; set; }
        public int AddedSecond { get; set; }
        /// <summary>UZATMA (eleme; MatchSim.StartExtraTime): uzatmanın başladığı saniye (90 dakikanın bittiği an; 0 = uzatma yok), uzatmanın ikinci yarısının başladığı saniye (0 = henüz değil),
        /// iki uzatma yarısının tabelası (dakika; 0 = henüz gösterilmedi). Maç süresi (TotalSeconds) uzatmanın sonudur; dakikalar 91' … 105+1' … 120+2' (MinuteOf).</summary>
        public int EtStartSeconds { get; set; }
        public int EtHalfSeconds { get; set; }
        public int AddedEt1 { get; set; }
        public int AddedEt2 { get; set; }
        /// <summary>PENALTI ATIŞLARI (MatchSim.StartShootout): başladığı saniye (oyunun bittiği an; 0 = atış yok), bittiği saniye, ilk atan takım (0 ev · 1 deplasman; −1 yok) ve atış skoru
        /// (−1 = atış yok). Atış golleri skora (HomeGoals / AwayGoals) ve istatistiklere girmez; atışlar olay listesindedir (MatchEventType.Shootout). TotalSeconds oyunun sonudur — atışlar ondan sonra.</summary>
        public int ShootoutSeconds { get; set; }
        public int ShootoutEndSeconds { get; set; }
        public int ShootoutFirst { get; set; } = -1;
        public int PensHome { get; set; } = -1;
        public int PensAway { get; set; } = -1;
        public bool ExtraTime => EtStartSeconds > 0;
        public bool HasShootout => PensHome >= 0;
        /// <summary>Maçın (atışlar dâhil) bittiği saniye: canlı ekran maçı bununla bitirir.</summary>
        public int EndSeconds => ShootoutEndSeconds > 0 ? Math.Max(ShootoutEndSeconds, TotalSeconds) : TotalSeconds;
        /// <summary>t anındaki bölüm: 0 ilk yarı · 1 ikinci yarı · 2 uzatmanın ilk yarısı · 3 ikinci yarısı · 4 penaltı atışları (halfReached: devre arası geldi mi — gelmediyse FirstHalfSeconds tahmindir).</summary>
        public int PeriodAt(double t, bool halfReached)
        {
            if (ShootoutSeconds > 0 && t >= ShootoutSeconds) return 4;
            if (EtHalfSeconds > 0 && t >= EtHalfSeconds) return 3;
            if (EtStartSeconds > 0 && t >= EtStartSeconds) return 2;
            return halfReached && t >= FirstHalfSeconds ? 1 : 0;
        }
        /// <summary>Gösterim dakikası (süren dakika; bölümün tavanını aşan kısım ek süre — "45+2", "90+3", "105+1", "120+2"): bölümün başlangıcından geçen süre bölümün taban dakikasına eklenir
        /// (ilk yarının ek süresi ikinci yarıya taşınmaz). Penaltı atışlarında oyunun son bölümü verilmelidir.</summary>
        public (int minute, int added) MinuteOf(int sec, int period)
        {
            int et = Math.Max(1, GameConfig.Current.ExtraTimeHalfMinutes);
            int start = period == 1 ? FirstHalfSeconds : period == 2 ? EtStartSeconds : period == 3 ? EtHalfSeconds : 0;
            int bas = period == 1 ? 45 : period == 2 ? 90 : period == 3 ? 90 + et : 0, cap = bas + (period <= 1 ? 45 : et);
            int minute = bas + Math.Max(0, sec - start) / 60 + 1, added = Math.Max(0, minute - cap);
            return (added > 0 ? cap : minute, added);
        }
        /// <summary>Ekran aynalanır mı (takımlar yer değiştirdi): ikinci yarı ve uzatmanın ikinci yarısı (uzatmanın ilk yarısında ve atışlarda ev sahibi yine sağa hücum eder).</summary>
        public bool Mirrored(double t, bool halfReached) { int p = PeriodAt(t, halfReached); return p == 1 || p == 3; }
        public List<MatchEvent> Events { get; } = new List<MatchEvent>();
        public List<MatchChain> Chains { get; } = new List<MatchChain>();
        public TeamStats[] Stats { get; } = { new TeamStats(), new TeamStats() };
        public List<PlayerMatch> Players { get; } = new List<PlayerMatch>();
        /// <summary>Takımın bağırış dengesi: olumlu karşılanan − olumsuz karşılanan (maç sonu morale ±1, MoraleModel.AfterMatch).</summary>
        public int[] ShoutScore { get; } = new int[2];
        /// <summary>Kalecinin uzun topa süpürücü çıkışları (takım başına): çıkma kararı, ceza sahası dışında topa ilk varıp uzaklaştırdığı sayı ve rakip gerçekte önce varacakken verilen (yanlış tahmin) karar sayısı (ölçüm ve maç kaydı için).</summary>
        public int[] KeeperSweeps { get; } = new int[2]; public int[] KeeperSweepClears { get; } = new int[2]; public int[] KeeperSweepWrong { get; } = new int[2];
        /// <summary>Kalecinin yakın çıkışları (takım başına; ölçüm için): çıkış sayısı (KeeperRushes — kalesine 20 m içine inen / orada duran topa koşmaya başladığı an), bunlardan ortaya olanlar (KeeperRushCross).</summary>
        public int[] KeeperRushes { get; } = new int[2]; public int[] KeeperRushCross { get; } = new int[2];
        /// <summary>Kalecinin havadan topa eliyle çıkışı (takım başına; MatchSim.KeeperClaim): ortaya çıkma kararı (KeeperClaims), tuttuğu (KeeperCatches), yumrukladığı (KeeperPunches) ve ıskaladığı (KeeperFlaps) top sayısı.</summary>
        public int[] KeeperClaims { get; } = new int[2]; public int[] KeeperCatches { get; } = new int[2]; public int[] KeeperPunches { get; } = new int[2]; public int[] KeeperFlaps { get; } = new int[2];
        /// <summary>Taktik kaydı: insan ya da yapay zekâ menajerin maçı etkileyen her hamlesi (stil / mentalite, talimat isteği ve yerleşmesi, bağırış, yapay zekâ değişikliği) dakikası ve sayısal etkisiyle — maç kaydı dosyasına TAC satırları (MatchPage).</summary>
        public List<TacticLogEntry> TacticLog { get; } = new List<TacticLogEntry>();
        public IEnumerable<MatchEvent> Goals => Events.Where(e => e.IsGoal);
        /// <summary>Haylaytlar: goller + en tehlikeli n atak (xG sırası), zaman sırasıyla.</summary>
        public List<MatchChain> Highlights(int dangerous = 6)
        {
            var goals = Chains.Where(c => c.Goal).ToList();
            var others = Chains.Where(c => !c.Goal && c.Shot).OrderByDescending(c => c.Xg).Take(dangerous).ToList();
            return goals.Concat(others).OrderBy(c => c.StartSecond).ToList();
        }
        public string Score => $"{HomeGoals}-{AwayGoals}";
    }

    /// <summary>Taktik kaydı satırı: an (motor saniyesi), gösterim dakikası ("63", "45+2"), takım (0 ev / 1 deplasman), tür (TACTIC · INSTRUCTIONS · IN EFFECT · SHOUT · SUB), kim (manager / AI) ve sayısal etkiler.</summary>
    public sealed class TacticLogEntry { public double At; public string Minute = ""; public int Team; public string Kind = ""; public string Who = ""; public string Text = ""; }

    /// <summary>Canlı ekran için oyuncu görünümü (MatchSim.Live).</summary>
    public sealed class LivePlayer
    {
        public int PlayerId; public string Slot = ""; public bool OnPitch, Gk, Used; public int Row; public double Energy; public PlayerMatch Rec;
        /// <summary>Maç içi ruh hali durumu (−3 … +3; Shouts.MoodLabel) — LiveAt'te gösterim saatine göre (motor önde koşar; gol görünmeden yüz gülmesin).</summary>
        public int Mood;
    }

    /// <summary>ELEME KURALI (Sim.Knockouts.For; motor ev sahibinin girdisinden okur): maç berabere biterse (rövanşta iki maçın toplamı) kazanan bu maçta çıkar — ExtraTime: önce 2 × 15 dakika uzatma,
    /// sonra penaltı atışları; false: doğrudan penaltı atışları. SecondLeg: iki ayaklı turun rövanşı (toplam skor); HomeCarry / AwayCarry: ilk ayakta bu maçın ev sahibinin / deplasman takımının
    /// attığı goller (tek maçta 0).</summary>
    public sealed class KnockoutRule
    {
        public bool ExtraTime { get; set; }
        public bool SecondLeg { get; set; }
        public int HomeCarry { get; set; }
        public int AwayCarry { get; set; }
    }

    /// <summary>Motora verilen takım: kulüp, kadro (ilk 11 + yedekler), taktik, ev sahibi mi, seyirci doluluğu 0–1.</summary>
    public sealed class MatchTeamInput
    {
        public Club Club { get; set; }
        public string Name { get; set; }
        public Lineup Lineup { get; set; }
        public Tactic Tactic { get; set; }
        public bool Home { get; set; }
        // Geçici maç bağlamı. Fikstürden her simülasyonda yeniden türetilir.
        internal bool Final { get; set; }
        internal bool Friendly { get; set; }
        /// <summary>Galibiyet primi / aylık maaş yükü (0 = prim yok): takım canlanması MatchBonusBoost × √min(1, oran) — bkz. MatchSim.Build.</summary>
        public double BonusRatio { get; set; }
        /// <summary>İnsan menajerin takımı: motor kendiliğinden oyuncu değiştirmez (yorgunluk değişikliği yok; yalnız sakatlanan oyuncu zorunlu olarak değiştirilir), taktik tepkisi vermez. Otomatik oynatmada insan kulübü de false (yapay zekâ yönetir).</summary>
        public bool Human { get; set; }
        /// <summary>Yapay zekâ menajer karakteri (AiTactics.ProfileOf; maç içi kararların eşikleri: temkinli / dengeli / cesur).</summary>
        public AiProfile AiProfile { get; set; } = AiProfile.Balanced;
        /// <summary>Kulübün her stildeki maç talimatları ([stil] → kademeler; AiTactics.SeasonInstructionsAll): yapay zekâ menajer maç içinde stil değiştirince talimat tabanı buradan alınır. Boşsa stilin
        /// çekirdeği + alışılmış kademeleri.</summary>
        public int[][] StyleInstr { get; set; }
        public double Crowd { get; set; } = 1.0;
        /// <summary>Takım antrenmanının maça etkisi (TeamTraining.EffectOf; null = nötr — deneme ve harness).</summary>
        public TrainingEffect Training { get; set; }
        /// <summary>Kadro kaynağı (World.PlayersOf yerine; testte klonlar için).</summary>
        public List<Player> Players { get; set; }
        /// <summary>Kulübün taktik yuvaları (yalnız insan takımı; kurulmamış yuva null): maç içinde hazır taktiğe geçiş (MatchSim.ApplyPreset) — her yuvanın stili, mentalitesi ve talimatları
        /// (aşinalık yuvada değil kulüptedir: Fam). ActivePreset: maça çıkılan yuva.</summary>
        public Tactic[] Presets { get; set; }
        /// <summary>Her iki kulüp türünde başlama anındaki diziliş, stil ve mentalite puanları. Maç motoru yalnızca okur.</summary>
        public TacticFamiliarity Fam { get; set; }
        // Frozen with the squad at kickoff. A mid-match preset must not read tomorrow's training.
        internal IReadOnlyDictionary<long, int> RolePractice { get; private set; }
        public void FreezePractice(TacticFamiliarity source)
        {
            RolePractice = source == null || source.RolePractice.Count == 0 ? null :
                new SortedDictionary<long, int>(source.RolePractice);
        }
        internal int Practice(int id, int code) =>
            RolePractice != null && RolePractice.TryGetValue(((long)id << 8) | (byte)code, out int v) ? v : 0;
        /// <summary>Yalnızca Fam sağlamayan eski maç girdilerinin stil puanları.</summary>
        public double[] StyleFamiliarity { get; set; }
        /// <summary>İNSAN KULÜBÜNÜN DURAN TOP LİSTELERİ (Club.SetPieceTakers kopyası; dizin = SetPieceKind: penaltı, serbest vuruş, korner — sıralı oyuncu kimlikleri): listedeki sırayla sahadaki ilk oyuncu vurur
        /// (MatchSim.ListedTaker). null ya da boş liste: motor vurucuyu kendi seçer (yapay zekâ kulübü, ölçüm aracı).</summary>
        public int[][] SetPieces { get; set; }
        public int ActivePreset { get; set; } = -1;
        /// <summary>Eleme kuralı (yalnız ev sahibinin girdisinde; null: berabere biten maç berabere kalır — lig, ilk ayak, hazırlık maçı).</summary>
        public KnockoutRule Knockout { get; set; }
        /// <summary>Motorun kendi kopyası (taktik ayrı nesne): maç içi stil / mentalite / talimat değişiklikleri girdiye yazılmaz — aynı girdiyle kurulan ikinci motor (canlı ekran ile gün sonu tekrarı,
        /// deneme) aynı başlangıçtan oynar. Eskiden motor girdinin taktiğini değiştiriyordu (talimatlar yerinde, stil değişiminde yeni nesne girdiye yazılıyordu).</summary>
        public MatchTeamInput ForEngine()
        {
            var c = (MatchTeamInput)MemberwiseClone();
            if (Tactic != null) c.Tactic = new Tactic { Style = Tactic.Style, Mentality = Tactic.Mentality, Familiarity = Tactic.Familiarity, Instr = Tactic.InstrCopy(), Roles = Tactic.Roles.Copy() };
            return c;
        }
    }
}
