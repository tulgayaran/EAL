using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.Rating;
using SuperLig.Core.Sim.Matches;

namespace SuperLig.Core.Sim
{
    /// <summary>Yapay zekâ menajer karakteri: her kulübe sabit (dünya seed'i + kulüp kimliğinden; kayda girmez) — kararların eşiklerini kaydırır (tasarım §9.3).</summary>
    public enum AiProfile { Cautious, Balanced, Bold }

    /// <summary>
    /// Yapay zekâ kulüplerinin maç günü hazırlığı (tasarım §9.3): menajer karakteri, diziliş (hazır dizilişlerden kadroya en çok puan vereni), kadro (Quick Pick; yoğun fikstürde ve önemsiz maçta
    /// yorgunlar dinlenir), stil (kadro profilinden), mentalite (rakiple Best11 farkı + ev / deplasman + karakter), stile ve rakibin stiline göre maç talimatları. Yapay zekâ taktiği hep tam aşinadır (100).
    /// Deterministiktir (aynı kadro, aynı rakip, aynı gün → aynı taktik) ve tekrar çağrılınca aynı sonucu verir: aşinalık (100) stil, mentalite ve diziliş YAZILDIKTAN SONRA yazılır — aşinalık stile bağlı
    /// öğrenilmiş değerden türer (Tactic.Familiarity); önce yazılınca canlı ekran (ilk çağrı) ile gün sonu tekrarı (ikinci çağrı) farklı girdiyle oynuyordu. Maç içi yönetim motordadır (MatchSim.AiManage).
    /// Yönetim modülü (transfer, kadro yenileme) ayrıdır ve sonra gelir.
    /// </summary>
    public static class AiTactics
    {
        /// <summary>Kulübün menajer karakteri: seed ve kulüp kimliğinden sabit — %30 temkinli, %40 dengeli, %30 cesur.</summary>
        public static AiProfile ProfileOf(World world, Club club)
        {
            if (club == null) return AiProfile.Balanced;
            uint h = (uint)(world.Settings.Seed * 2654435761u) ^ (uint)(club.Id * 40503u + 7); h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
            int r = (int)(h % 10);
            return r < 3 ? AiProfile.Cautious : r < 7 ? AiProfile.Balanced : AiProfile.Bold;
        }
        public static string ProfileLabel(AiProfile p) => p switch { AiProfile.Cautious => "Cautious", AiProfile.Bold => "Bold", _ => "Balanced" };

        /// <summary>Kadro profilinden stil (ilk 11'in kaleci dışı bileşik ortalamaları): pres + ½ hız → Gegenpress, 1,5 × kurma → Control Possession, orta + ½ hız − 0,3 kurma → Wing Play, hız + ½ hava − ½ kurma → Counter Attack.
        /// Rakibin stilini kestirmek için de kullanılır (rakibin hazırlığına bakılmaz: ikisi aynı anda hazırlanır, döngü olmaz).</summary>
        public static TacticStyle BaseStyle(World world, Club club, Lineup lineup = null)
        {
            lineup ??= Lineup.AutoPick(world, club);
            var xi = lineup.Slots.Where(kv => Lineup.IsPitchCode(kv.Value)).Select(kv => world.GetPlayer(kv.Key)).Where(p => p != null && !p.IsGoalkeeper).ToList();
            double Avg(Comp c) => xi.Count == 0 ? 10 : xi.Average(p => MatchRatings.Compute(p)[(int)c]);
            double build = Avg(Comp.BuildUp), press = Avg(Comp.Press), pace = Avg(Comp.Pace), cross = Avg(Comp.Cross), aerial = Avg(Comp.Aerial);
            double gp = press + 0.5 * pace, cp = 1.5 * build, wp = cross + 0.5 * pace - 0.3 * build, ca = pace + 0.5 * aerial - 0.5 * build;
            double mx = Math.Max(Math.Max(gp, cp), Math.Max(wp, ca));
            return mx == cp ? TacticStyle.ControlPossession : mx == gp ? TacticStyle.Gegenpress : mx == wp ? TacticStyle.WingPlay : TacticStyle.CounterAttack;
        }

        /// <summary>Maç bağlamı: ev / deplasman, yarışma, tarih, rakibin beklenen stili (insan rakipte oynadığı taktik; yapay zekâda kadro profili).</summary>
        public sealed class Context
        {
            public bool Home = true; public CompetitionKind Competition = CompetitionKind.SuperLig; public DateTime Date; public TacticStyle? OpponentStyle; public int CupRound;
        }

        public static void Prepare(World world, Club club, Club opponent) => Prepare(world, club, opponent, null, null);
        /// <summary>target verilirse taktik oraya yazılır (otomatik oynatmada insan kulübü: kulübün kayıtlı yuvalarına dokunulmaz); yoksa kulübün 1. yuvasına, etkin yuva 1 olur. ctx yoksa ev sahibi lig maçı sayılır.</summary>
        public static void Prepare(World world, Club club, Club opponent, Tactic target, Context ctx)
        {
            Tactic t; if (target != null) t = target; else { t = club.Tactics[0]; club.ActiveTactic = 0; }
            ctx ??= new Context { Date = world.Calendar.Today };
            var profile = ProfileOf(world, club);
            double gap = opponent == null ? 0 : club.Best11(world) - opponent.Best11(world);

            // Rotasyon: yoğun fikstür (önceki maç 3 gün içinde) → kondisyonu 78'in altındakiler dinlenir; önemsiz maç (kupanın ilk iki turu ya da 10+ zayıf rakip) → 85'in altındakiler (ikinci 11'e şans);
            // kadro yetmezse (14'ten az oyuncu / 2'den az kaleci) eşik düşer. Cesur menajer biraz daha az dinlendirir, temkinli biraz daha çok.
            bool congested = world.AllMatches().Any(m => m.Played && m.Date.Date < ctx.Date.Date && m.Date.Date >= ctx.Date.Date.AddDays(-3) && (m.HomeClubId == club.Id || m.AwayClubId == club.Id));
            bool lowKey = (ctx.Competition == CompetitionKind.FaCup && ctx.CupRound > 0 && ctx.CupRound <= 2) || gap >= 10;
            int rest = lowKey ? 85 : congested ? 78 : 0; if (rest > 0) rest += profile == AiProfile.Cautious ? 3 : profile == AiProfile.Bold ? -3 : 0;

            // Menajer hatası: her maçta yeniden çekilen isabet %80–95 (seed + tarih + kulüp + rakip; deterministik — canlı ekran ve gün sonu tekrarı aynı) → her oyuncunun her yerdeki OVR'ına σ = (1 − isabet) × 20 (1–4 OVR) Gauss sapması:
            // kadro en iyi kadro değil, menajerin gördüğü en iyi kadro — benzer oyuncular arasında seçim maçtan maça değişir, kadro çeşitlenir
            var (noiseSeed, accuracy) = Judgement(world, club, opponent, ctx.Date);
            double sigma = (1 - accuracy) * 20;

            // Diziliş: her hazır dizilişte Quick Pick (dinlenme eşiği ve algı sapmasıyla) ile ilk 11'in yerdeki GERÇEK OVR toplamı
            string bestName = Lineup.DefaultFormation; double best = double.MinValue; Lineup bestLineup = null;
            foreach (var (name, _) in Lineup.Formations)
            {
                var lu = Lineup.AutoPick(world, club, name, rest, noiseSeed, sigma);
                double sum = 0;
                foreach (var kv in lu.Slots)
                {
                    if (!Lineup.IsPitchCode(kv.Value)) continue;
                    var p = world.GetPlayer(kv.Key); if (p == null) continue;
                    sum += PositionFit.BestAtSlot(p, kv.Value).ovr;
                }
                if (sum > best + 0.5) { best = sum; bestName = name; bestLineup = lu; }
            }
            t.Lineup = bestLineup ?? Lineup.AutoPick(world, club);
            t.Style = BaseStyle(world, club, t.Lineup);

            // Mentalite: Best11 farkı + ev (+1) / deplasman (−1) + karakter (cesur +2, temkinli −2): ≥ 14 Very Attacking · ≥ 5 Attacking · > −5 Balanced · > −12 Defensive · altı Very Defensive
            double g = gap + (ctx.Home ? 1 : -1) + (profile == AiProfile.Bold ? 2 : profile == AiProfile.Cautious ? -2 : 0);
            t.Mentality = g >= 14 ? Mentality.VeryAttacking : g >= 5 ? Mentality.Attacking : g > -5 ? Mentality.Balanced : g > -12 ? Mentality.Defensive : Mentality.VeryDefensive;
            if (g <= -10) { t.Style = TacticStyle.ParkTheBus; if (t.Mentality > Mentality.Defensive) t.Mentality = Mentality.Defensive; }
            else if (g <= -5 && t.Style == TacticStyle.ControlPossession) t.Style = TacticStyle.CounterAttack;

            // Maç talimatları: stile göre 3–5 talimat, rakibin stiline göre düzeltme, karakter payı (Tactic.Set kademeyi kırpar)
            Array.Clear(t.Instr, 0, t.Instr.Length);
            switch (t.Style)
            {
                case TacticStyle.Gegenpress: t.Set(Instruction.Pressing, 1); t.Set(Instruction.CounterPress, 1); t.Set(Instruction.Tempo, 1); break;
                case TacticStyle.ControlPossession: t.Set(Instruction.Tempo, -1); t.Set(Instruction.Directness, -1); t.Set(Instruction.Shooting, -1); t.Set(Instruction.GkDistribution, -1); break;
                case TacticStyle.WingPlay: t.Set(Instruction.Width, 1); t.Set(Instruction.Crossing, 1); t.Set(Instruction.Focus, -1); if (TallStrikers(world, t.Lineup)) t.Set(Instruction.CrossType, 1); break;
                case TacticStyle.CounterAttack: t.Set(Instruction.DefensiveLine, -1); t.Set(Instruction.Directness, 1); t.Set(Instruction.CounterAttack, 1); t.Set(Instruction.Pressing, -1); t.Set(Instruction.Tempo, 1); t.Set(Instruction.GkDistribution, 1); break;
                default: t.Set(Instruction.DefensiveLine, -2); t.Set(Instruction.Pressing, -2); t.Set(Instruction.TimeWasting, 1); t.Set(Instruction.Directness, 1); t.Set(Instruction.CounterAttack, 1); t.Set(Instruction.Width, -1); t.Set(Instruction.Marking, 1); break;
            }
            if (ctx.OpponentStyle == TacticStyle.Gegenpress) { Bump(t, Instruction.Directness, 1); t.Set(Instruction.CounterAttack, 1); t.Set(Instruction.GkDistribution, 1); }           // rakip yüksek basar: direkt, kontra, uzun kaleci
            else if (ctx.OpponentStyle == TacticStyle.ParkTheBus) { Bump(t, Instruction.Width, 1); t.Set(Instruction.Crossing, 1); Bump(t, Instruction.Tempo, -1); t.Set(Instruction.Shooting, -1); }   // rakip otobüs: genişlik, orta, sabır
            else if (ctx.OpponentStyle == TacticStyle.CounterAttack) { Bump(t, Instruction.DefensiveLine, -1); t.Set(Instruction.CounterPress, 1); }   // rakip kontra: hat geride, top kaybında bastır
            if (profile == AiProfile.Bold) { if (t.Style == TacticStyle.Gegenpress || t.Style == TacticStyle.ControlPossession || t.Style == TacticStyle.WingPlay) Bump(t, Instruction.Pressing, 1); }
            else if (profile == AiProfile.Cautious) { Bump(t, Instruction.DefensiveLine, -1); Bump(t, Instruction.Tackling, -1); }
            t.Familiarity = 100;   // en sonda: seçilen stil, mentalite ve diziliş tam aşina (alışılan = bugünkü) — çağrı sayısından bağımsız
        }

        private static void Bump(Tactic t, Instruction i, int d) => t.Set(i, t.Get(i) + d);

        /// <summary>Yapay zekâ menajerin bu maçtaki kadro isabeti (%80–95 arası düzgün dağılım) ve algı gürültüsünün tohumu: seed + maç günü + kulüp + rakipten, deterministik (her maç yeni değer).</summary>
        public static (int seed, double accuracy) Judgement(World world, Club club, Club opponent, DateTime date)
        {
            uint h = (uint)(world.Settings.Seed * 2654435761u) ^ (uint)((date.Ticks / TimeSpan.TicksPerDay) * 40503L) ^ (uint)(club.Id * 97 + (opponent?.Id ?? 0) * 7919 + 5);
            h ^= h >> 15; h *= 2246822519u; h ^= h >> 13; h *= 3266489917u; h ^= h >> 16;
            return ((int)h, AccuracyMin + (AccuracyMax - AccuracyMin) * (h % 10007) / 10006.0);
        }
        public const double AccuracyMin = 0.80, AccuracyMax = 0.95;

        /// <summary>Forvet satırında iyi kafacı var mı (kafa bileşiği ≥ 14): Wing Play havadan orta kullanır.</summary>
        private static bool TallStrikers(World world, Lineup lu)
        {
            foreach (var kv in lu.Slots)
            {
                var slot = Lineup.Slot(kv.Value); if (slot == null || slot.Row != 0) continue;
                var p = world.GetPlayer(kv.Key); if (p != null && MatchRatings.Compute(p)[(int)Comp.Heading] >= 14) return true;
            }
            return false;
        }
    }
}
