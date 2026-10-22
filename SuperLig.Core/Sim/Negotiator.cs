using System;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    public enum NegOutcome { Agreed, WalkedAway, Counter }

    /// <summary>
    /// Pazarlık motoru — kuruluş draft'ı ve sezon içi transfer teklifleri aynı kuralları kullanır (§7.8): kulüp bonservis ister, oyuncunun menajeri maaş ister;
    /// şartı karşılayan teklif kabul edilir, altındakiler küçük şansla; iki taraf da diretir, hiçbir zaman açılış beklentisinin tabanının altına inmez;
    /// sabır yalnızca menajerde, absürt maaş masadan kaldırır. Bu sınıf durumu (Negotiation) günceller ve sonucu döner; kadro/bütçe/liste etkilerini çağıran yapar.
    /// </summary>
    public static class Negotiator
    {
        public static Negotiation Open(World world, int seat, Player p)
        {
            var c = GameConfig.Current;
            var rng = new Random(unchecked(world.Settings.Seed * 31 + p.Id * 17 + seat * 7919 + 101));
            double feePct = c.NegFeeAskMinPct + rng.NextDouble() * (c.NegFeeAskMaxPct - c.NegFeeAskMinPct);
            double wagePct = c.NegWageAskMinPct + rng.NextDouble() * (c.NegWageAskMaxPct - c.NegWageAskMinPct);
            var n = new Negotiation
            {
                PlayerId = p.Id,
                FeeAsk = Money.RoundFee((long)Math.Round(p.Value * feePct / 100.0)),
                WageAsk = Rating.WageModel.Round((long)Math.Round(p.Wage * wagePct / 100.0)),
                Patience = rng.Next(c.NegPatienceMin, c.NegPatienceMax + 1),
            };
            n.OpenWageAsk = n.WageAsk; n.OpenFeeAsk = n.FeeAsk;   // yumuşama tabanları açılışa bağlı (Neg*FloorPct)
            // Diretme olasılığı ve taban bu pazarlığa özgü: 70 ± 5 / 90 ± 5 (karar: "tam %70 olmasın, hep bir sapma olsun; kulüpte de benzer")
            n.PlayerHoldPct = c.NegPlayerHoldPct + (rng.NextDouble() * 2 - 1) * c.NegHoldSpreadPct;
            n.ClubHoldPct = c.NegClubHoldPct + (rng.NextDouble() * 2 - 1) * c.NegHoldSpreadPct;
            n.PlayerFloorPct = c.NegPlayerFloorPct + (rng.NextDouble() * 2 - 1) * c.NegFloorSpreadPct;
            n.ClubFloorPct = c.NegClubFloorPct + (rng.NextDouble() * 2 - 1) * c.NegFloorSpreadPct;
            // Açılış şartları GÖRÜNÜR: kulüp fiyatını, oyuncunun menajeri maaşını masaya koyar (karşı teklif gibi; USE COUNTER ile alınır).
            // Gizli kalan: ne kadar aşağı inecekleri (yumuşama, diretme, şanslı kabul) ve sabır türü. Şartı karşılayan teklif o tarafça hep kabul edilir.
            string who = p.ClubId.HasValue ? world.GetClub(p.ClubId.Value).Name : "The player's agent"; string sur = Surname(p.Name);
            string ask = Money.Format(n.FeeAsk), askW = Money.Format(n.WageAsk);
            n.CounterFee = n.FeeAsk; n.CounterWage = n.WageAsk;
            n.ClubLine = $"asking {ask}"; n.PlayerLine = $"wants {askW} p/a";
            n.LastResponse = Pick(p.Id + seat, $"{who} names its price for {sur}: {ask}. His agent wants {askW} p/a. Meet it — or try your luck below.",
                                              $"Opening terms: {who} wants {ask} for {sur}; the agent asks {askW} a year. Everything below that is a gamble.",
                                              $"{who} puts {ask} on the table for {sur}, and his agent adds {askW} p/a. Pay it, or haggle at your own risk.");
            return n;
        }


        /// <summary>Bir teklif turu: n güncellenir (tur, son teklif, karşı teklif, sabır, satırlar, LastResponse); Agreed → lucky (beklentinin altında kabul) döner.</summary>
        public static NegOutcome Offer(World world, int seat, Club club, Player p, Negotiation n, long offerFee, long offerWage, out bool lucky)
        {
            var c = GameConfig.Current; lucky = false;
            long prevFee = n.LastFee, prevWage = n.LastWage;
            n.Round++; n.LastFee = offerFee; n.LastWage = offerWage;
            string who = p.ClubId.HasValue ? world.GetClub(p.ClubId.Value).Name : "the player's agent";
            string sur = Surname(p.Name); string fee = Money.Format(offerFee), wage = Money.Format(offerWage);
            int pick = p.Id * 7 + n.Round * 3 + seat;                       // cümle çeşidi (deterministik)
            var rng = new Random(unchecked(world.Settings.Seed * 31 + p.Id * 17 + seat * 7919 + n.Round * 131 + 7));
            double insult = c.NegInsultPct / 100.0;
            // SABIR yalnızca oyuncu (menajeri) tarafında: kulüp hiç kalkmaz — istemediği teklifi reddeder, kendi fiyatını tekrar söyler (diretir ya da biraz yumuşar).
            // Absürt MAAŞ (menajerin beklentisinin %NegInsultPct altı) → menajer masadan kalkar, dönmemek üzere — İLK TUR HARİÇ: ilk teklif ne olursa olsun
            // menajer masada kalır (sabrı sert düşer, beklentisi yumuşamaz, şanslı kabul yok). Absürt bonservis → kulüp bu tur yumuşamaz, fiyatını tekrarlar.
            bool insultFee = offerFee < n.FeeAsk * insult, insultWage = offerWage < n.WageAsk * insult;
            if (insultWage && n.Round > 1)
            {
                n.Status = NegotiationStatus.WalkedAway; n.Mood = 0; n.CounterFee = 0; n.CounterWage = 0;
                n.ClubAgreed = offerFee >= n.FeeAsk; n.PlayerAgreed = false;
                n.ClubLine = n.ClubAgreed ? $"was fine with {fee}" : $"wanted {Money.Format(n.FeeAsk)}";
                n.PlayerLine = "agent slammed the door";
                n.LastResponse = Pick(pick, $"{sur}'s agent slams the door on {wage} p/a. He will never talk to you again.",
                                            $"\"{wage} a year? Don't waste my time.\" {sur}'s agent is gone — for good.",
                                            $"{sur}'s agent tears up your {wage} p/a offer. There will be no second meeting.");
                GameLog.Event(world.Calendar.Today, $"pazarlık ({club.Name} → {p.Name}) tur {n.Round}: absürt maaş {wage} (beklenti {Money.Format(n.WageAsk)}) → menajer masadan kalktı");
                return NegOutcome.WalkedAway;
            }
            // Kabul: beklentiyi karşılayan taraf kabul eder; altındaysa küçük bir şansla yine de (beklentiye yakınlıkla orantılı) — kabul eden tarafın beklentisi teklife iner
            bool luckyClub = false, luckyPlayer = false;
            n.ClubAgreed = offerFee >= n.FeeAsk;
            if (!n.ClubAgreed && !insultFee && rng.NextDouble() < c.NegLuckPct / 100.0 * (1 - Gap(offerFee, n.FeeAsk, insult))) { n.ClubAgreed = luckyClub = true; }
            if (n.ClubAgreed) n.FeeAsk = Math.Min(n.FeeAsk, offerFee);
            n.PlayerAgreed = offerWage >= n.WageAsk;
            if (!n.PlayerAgreed && !insultWage && rng.NextDouble() < c.NegLuckPct / 100.0 * (1 - Gap(offerWage, n.WageAsk, insult))) { n.PlayerAgreed = luckyPlayer = true; }
            if (n.PlayerAgreed) n.WageAsk = Math.Min(n.WageAsk, offerWage);
            n.ClubLine = n.ClubAgreed ? (luckyClub ? $"takes {fee} — under their price!" : $"accepts {fee} ✓") : "";
            n.PlayerLine = n.PlayerAgreed ? (luckyPlayer ? $"settles for {wage} p/a — a bargain!" : $"happy with {wage} p/a ✓") : "";
            if (n.ClubAgreed && n.PlayerAgreed)
            {
                n.Status = NegotiationStatus.Agreed; n.CounterFee = 0; n.CounterWage = 0;
                var from = p.ClubId.HasValue ? world.GetClub(p.ClubId.Value) : null;
                lucky = luckyClub || luckyPlayer;
                n.LastResponse = luckyClub || luckyPlayer
                    ? Pick(pick, $"They blinked first! {p.Name} signs for {fee} on {wage} p/a — below what they were holding out for.",
                                 $"A bargain: {p.Name} is yours for {fee} + {wage} p/a, under their asking price.",
                                 $"Surprise handshake — {p.Name} joins for {fee} on {wage} p/a, cheaper than they wanted.")
                    : Pick(pick, $"DEAL! {p.Name} signs for {fee} on {wage} p/a.",
                                 $"Handshakes all round — {p.Name} joins for {fee}, {wage} p/a.",
                                 $"Pens out: {p.Name} is yours for {fee} + {wage} p/a.",
                                 $"Welcome aboard, {sur}! {fee} to {from?.Name ?? "the agent"}, {wage} a year to the player.");
                GameLog.Event(world.Calendar.Today, $"pazarlık ANLAŞMA ({club.Name} ← {p.Name}) tur {n.Round}: {fee} + {wage}/yıl (beklenti {Money.Format(n.FeeAsk)}/{Money.Format(n.WageAsk)}; {from?.Name ?? "serbest"}{(luckyClub || luckyPlayer ? "; şanslı kabul" : "")})");
                return NegOutcome.Agreed;
            }
            // Sabır puanı yalnızca maaş tarafında düşer: temel 100/Patience; maaş beklentiden uzaksa (absürt eşiğine doğru) 2 kata kadar; iyileşmeyen maaş (ısrar) ek ceza.
            // Maaş anlaşıldıysa sabır düşmez — kulüple istediğin kadar pazarlık edebilirsin.
            int drain = 0; bool insist = false;
            if (!n.PlayerAgreed)
            {
                double gap = Gap(offerWage, n.WageAsk, insult);
                insist = n.Round > 1 && offerWage <= prevWage;
                drain = (int)Math.Round(100.0 / Math.Max(1, n.Patience) * (1 + gap) * (insist ? 1 + c.NegInsistPenaltyPct / 100.0 : 1));
                n.Mood -= drain;
                if (n.Round == 1 && n.Mood < c.NegFirstRoundMoodMin) n.Mood = c.NegFirstRoundMoodMin;   // ilk teklif ne olursa olsun masadan kalkmaz (ama sabrı azalmış olur)
                if (n.Mood <= 0)
                {
                    n.Mood = 0; n.Status = NegotiationStatus.WalkedAway; n.CounterFee = 0; n.CounterWage = 0;
                    if (!n.ClubAgreed) n.ClubLine = $"wanted {Money.Format(n.FeeAsk)}";
                    n.PlayerLine = "agent walked out";
                    n.LastResponse = Pick(pick, $"{sur}'s agent has had enough — {n.Round} rounds of haggling over the wage and he is gone for good.",
                                                $"{sur}'s agent stands up mid-sentence: \"We're done here.\" He will not be back.",
                                                $"Too much haggling. {sur}'s agent walks out and blocks your number.");
                    GameLog.Event(world.Calendar.Today, $"pazarlık ({club.Name} → {p.Name}) tur {n.Round}: menajerin sabrı bitti (−{drain}) → masadan kalktı");
                    return NegOutcome.WalkedAway;
                }
            }
            // Karşı teklif — İKİ TARAF DA DİRETİR (karar: düşük teklife "ortada buluşmak" için inmez): reddettiği turda o pazarlığa özgü olasılıkla (~%70 ± 5)
            // aynı rakamı tekrarlar, kalanında NegSoftenPct yumuşar — ve hiçbir zaman açılış beklentisinin tabanının (~%90 ± 5) altına inmez.
            // Absürt bonservise kulüp, absürt maaşa (1. tur) menajer yumuşamaz.
            // Yumuşama en az bir adım (bonservis €0,5M, maaş 10K/50K) — yuvarlama %2'yi yutmasın (€12,5M altı bonserviste yutuyordu: kulüp hiç kıpırdamıyordu).
            // Tabana gelen taraf "final" der (artık inmez; diretme çekilişine bakılmaz).
            double soft = 1 - c.NegSoftenPct / 100.0, softClub = 1 - c.NegClubSoftenPct / 100.0; bool held = false, heldClub = false, clubFinal = false, playerFinal = false;
            if (!n.ClubAgreed && !insultFee)
            {
                long floorF = Money.RoundFee((long)Math.Round((n.OpenFeeAsk > 0 ? n.OpenFeeAsk : n.FeeAsk) * n.ClubFloorPct / 100.0));
                clubFinal = n.FeeAsk <= floorF;
                heldClub = !clubFinal && rng.NextDouble() < n.ClubHoldPct / 100.0;
                if (!clubFinal && !heldClub)
                {
                    long target = Money.RoundFee((long)Math.Round(n.FeeAsk * softClub));
                    if (target >= n.FeeAsk) target = n.FeeAsk - Money.FeeStep(n.FeeAsk);
                    n.FeeAsk = Math.Max(floorF, target);
                }
            }
            if (!n.PlayerAgreed && !insultWage)
            {
                long floorW = Rating.WageModel.Round((long)Math.Round((n.OpenWageAsk > 0 ? n.OpenWageAsk : n.WageAsk) * n.PlayerFloorPct / 100.0));
                playerFinal = n.WageAsk <= floorW;
                held = !playerFinal && rng.NextDouble() < n.PlayerHoldPct / 100.0;
                if (!playerFinal && !held)
                {
                    long target = Rating.WageModel.Round((long)Math.Round(n.WageAsk * soft));
                    if (target >= n.WageAsk) target = n.WageAsk - (n.WageAsk <= 1_000_000 ? 10_000 : 50_000);
                    n.WageAsk = Math.Max(floorW, target);
                }
            }
            // Karşı teklif teklifin üstünde olmalı (yumuşama teklifin altına inerse bir adım üstü istenir)
            if (!n.ClubAgreed && n.FeeAsk <= offerFee) n.FeeAsk = Money.RoundFee(offerFee + Money.FeeStep(offerFee));
            if (!n.PlayerAgreed && n.WageAsk <= offerWage) n.WageAsk = Rating.WageModel.Round(offerWage + Math.Max(Rating.WageModel.Step, offerWage / 50));
            n.CounterFee = n.ClubAgreed ? 0 : n.FeeAsk; n.CounterWage = n.PlayerAgreed ? 0 : n.WageAsk;
            string ask = Money.Format(n.CounterFee), askW = Money.Format(n.CounterWage);
            if (!n.ClubAgreed) n.ClubLine = insultFee ? $"won't even discuss {fee} — {ask}" : clubFinal ? $"final price — {ask}" : heldClub && n.Round > 1 ? $"won't budge — {ask}" : $"wants {ask}";
            if (!n.PlayerAgreed) n.PlayerLine = insultWage ? $"won't even discuss {wage} — {askW}" : playerFinal ? $"final — {askW} p/a" : held && n.Round > 1 ? $"won't budge — {askW} p/a" : $"asks {askW} p/a";
            string mood = n.PlayerAgreed ? "" : insultWage ? $" {sur}'s agent is furious about {wage} p/a — one more offer like that and he is gone." : n.MoodLevel == 0 ? " The agent's patience is wearing thin." : insist ? " The agent is not impressed by the same wage again." : playerFinal ? " That is the agent's final figure." : held && n.Round > 1 ? " The agent is not moving an inch." : "";
            if (!n.ClubAgreed && !n.PlayerAgreed)
                n.LastResponse = Pick(pick, $"{who} wants {ask} for {sur}, and his agent asks {askW} p/a.",
                                            $"Two problems: {who} says {ask}, {sur}'s agent says {askW} p/a.",
                                            $"Not yet. {who} holds out for {ask}; {sur} wants {askW} a year.") + mood;
            else if (!n.ClubAgreed)
                n.LastResponse = insultFee
                    ? Pick(pick, $"{who} doesn't even reply to {fee}. The price for {sur} stays {ask}; the player is on board.",
                                 $"\"{fee}? No.\" {who} repeats its price: {ask}. The wage is agreed.",
                                 $"{who} shrugs off {fee} — {ask}, take it or leave it. {sur} himself is happy.")
                    : Pick(pick, $"{who} won't let {sur} go for {fee} — they want {ask}. The player is on board.",
                                 $"{who}'s board shakes its head at {fee}. Their number is {ask}; {sur} himself is happy.",
                                 $"\"Come back with {ask},\" says {who}. The wage is agreed.");
            else
                n.LastResponse = Pick(pick, $"{who} accepts {fee}, but {sur}'s agent wants {askW} p/a before he signs.",
                                            $"Fee done. {sur} likes the project, not the money — {askW} p/a and it's a deal.",
                                            $"{who} is satisfied; the agent scribbles {askW} p/a on a napkin and slides it over.") + mood;
            GameLog.Event(world.Calendar.Today, $"pazarlık ({club.Name} → {p.Name}) tur {n.Round}: {fee}/{wage} → karşı {ask}/{askW}; sabır {n.Mood}{(drain > 0 ? $" (−{drain}{(insist ? ", ısrar" : "")})" : "")}{(insultFee ? "; absürt bonservis, kulüp yumuşamadı" : n.ClubAgreed ? "" : clubFinal ? "; kulüp tabanda (final)" : heldClub ? "; kulüp diretti" : "; kulüp yumuşadı")}{(insultWage ? "; absürt maaş, ilk tur — menajer masada kaldı" : n.PlayerAgreed ? "" : playerFinal ? "; menajer tabanda (final)" : held ? "; menajer diretti" : "; menajer yumuşadı")}");
            return NegOutcome.Counter;
        }


        /// <summary>Teklifin beklentiden uzaklığı: 0 = beklentide, 1 = absürt eşiğinde (arası doğrusal).</summary>
        public static double Gap(long offer, long ask, double insult)
        {
            double lo = ask * insult; if (ask <= lo || offer >= ask) return 0; if (offer <= lo) return 1;
            return (ask - offer) / (ask - lo);
        }
        public static string Surname(string name) { int i = name.LastIndexOf(' '); return i < 0 ? name : name.Substring(i + 1); }
        public static string Pick(int k, params string[] opts) => opts[((k % opts.Length) + opts.Length) % opts.Length];

    }
}
