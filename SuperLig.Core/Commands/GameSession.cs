using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Data;
using SuperLig.Core.Model;
using SuperLig.Core.Sim;
using SuperLig.Core.WorldGen;

namespace SuperLig.Core.Commands
{
    /// <summary>
    /// Oyun oturumu: World + komut işleyici + günlük senkron bariyeri + gelen kutusu.
    /// Host'ta yaşar. Tek oyunculuda diğer 3 koltuk "otomatik hazır" sayılır.
    /// </summary>
    public sealed class GameSession
    {
        public World World { get; }
        public List<IDayProcessor> DayProcessors { get; } = new List<IDayProcessor>();

        private readonly bool[] _ready = new bool[World.HumanSeats];
        /// <summary>Koltuk dolu mu (tek oyunculuda yalnızca 0 dolu; boş koltuklar otomatik hazır).</summary>
        public bool[] SeatOccupied { get; } = new bool[World.HumanSeats];

        /// <summary>Gelen kutusu (koltuk başına). Ağda her istemci yalnızca kendi kutusunu alır.</summary>
        public List<InboxMessage>[] Inbox { get; } = Enumerable.Range(0, World.HumanSeats).Select(_ => new List<InboxMessage>()).ToArray();

        public event Action<World> DayAdvanced;
        public event Action<int, bool> ReadyChanged;   // seat, ready

        public GameSession(World world, int occupiedSeats = 1)
        {
            World = world;
            for (int s = 0; s < World.HumanSeats; s++) SeatOccupied[s] = s < occupiedSeats;
        }

        public bool IsReady(int seat) => _ready[seat] || !SeatOccupied[seat];
        public bool AllReady => Enumerable.Range(0, World.HumanSeats).All(IsReady);
        /// <summary>Dolu koltuk sayısı (1–4).</summary>
        public int OccupiedCount => SeatOccupied.Count(o => o);
        /// <summary>Sıcak koltuk (aynı ekranda sırayla) için: "from"dan sonraki ilk hazır olmayan dolu koltuk; yoksa -1.</summary>
        public int NextUnreadySeat(int from)
        {
            for (int i = 1; i <= World.HumanSeats; i++)
            {
                int s = (from + i) % World.HumanSeats;
                if (SeatOccupied[s] && !_ready[s]) return s;
            }
            return -1;
        }

        /// <summary>Tek giriş noktası: komutu doğrula, uygula, gerekirse günü ilerlet.</summary>
        public CommandResult Execute(Command cmd)
        {
            if (cmd.Seat < 0 || cmd.Seat >= World.HumanSeats || !SeatOccupied[cmd.Seat])
                return CommandResult.Fail("geçersiz koltuk");
            GameLog.Event(World.Calendar.Today, $"komut (koltuk {cmd.Seat}): {cmd.Describe()}");

            switch (cmd)
            {
                case ContinueCommand _:
                    _ready[cmd.Seat] = true; ReadyChanged?.Invoke(cmd.Seat, true);
                    if (AllReady) AdvanceDay();
                    return CommandResult.Success();

                case CancelContinueCommand _:
                    _ready[cmd.Seat] = false; ReadyChanged?.Invoke(cmd.Seat, false);
                    return CommandResult.Success();

                case SetManagerNameCommand c:
                    var club = World.GetHumanClub(cmd.Seat);
                    if (club == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    if (!string.IsNullOrWhiteSpace(c.ManagerName)) club.ManagerName = c.ManagerName.Trim();
                    if (!string.IsNullOrWhiteSpace(c.ClubName)) club.Name = c.ClubName.Trim();
                    return CommandResult.Success();

                case SetupClubCommand sc:
                {
                    var hc = World.GetHumanClub(cmd.Seat);
                    if (hc == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    if (!string.IsNullOrWhiteSpace(sc.ManagerName)) hc.ManagerName = sc.ManagerName.Trim();
                    if (!string.IsNullOrWhiteSpace(sc.ClubName)) hc.Name = sc.ClubName.Trim();
                    hc.ShortName = string.IsNullOrWhiteSpace(sc.ShortName) ? MakeShortName(hc.Name) : sc.ShortName.Trim().ToUpperInvariant();
                    if (!string.IsNullOrWhiteSpace(sc.PrimaryColor)) hc.PrimaryColor = sc.PrimaryColor;
                    if (!string.IsNullOrWhiteSpace(sc.SecondaryColor)) hc.SecondaryColor = sc.SecondaryColor;
                    hc.StadiumName = string.IsNullOrWhiteSpace(sc.StadiumName) ? hc.Name + " Arena" : sc.StadiumName.Trim();
                    return CommandResult.Success();
                }

                case SetBudgetCommand bc:
                {
                    var hc = World.GetHumanClub(cmd.Seat);
                    if (hc == null) return CommandResult.Fail("koltuğa bağlı kulüp yok");
                    var b = new ClubBudget { Total = hc.Budget.Total, Facilities = bc.Facilities, Scout = bc.Scout, Coach = bc.Coach, Youth = bc.Youth, Allocated = true };
                    if (!BudgetRules.Validate(b, out var err)) return CommandResult.Fail(err);
                    hc.Budget = b;
                    hc.TransferBudget = b.Transfer;    // tek kasa: bonservis + sezon içi maaşlar
                    hc.Balance = b.Transfer;           // yatırım kalemleri harcandı
                    GameLog.Event(World.Calendar.Today, $"bütçe ({hc.Name}): tesis {Money.Format(b.Facilities)}, scout {Money.Format(b.Scout)}, coach {Money.Format(b.Coach)}, U21 {Money.Format(b.Youth)} → transfer {Money.Format(b.Transfer)}");
                    return CommandResult.Success();
                }

                case DraftToggleCommand dt:
                    return DraftToggle(cmd.Seat, dt.PlayerId);

                case DraftPicksSubmitCommand _:
                    return DraftPicksSubmit(cmd.Seat);

                case DraftSubmitCommand _:
                    return DraftSubmit(cmd.Seat);

                case AuctionBidCommand ab:
                    return AuctionBid(cmd.Seat, ab);

                case NegotiateOfferCommand no:
                    return NegotiateOffer(cmd.Seat, no);

                case NegotiateDropCommand nd:
                    return NegotiateDrop(cmd.Seat, nd.PlayerId);

                case NegotiationDoneCommand _:
                    return NegotiationDone(cmd.Seat);

                case ScoutPlayerCommand sc:
                    return ScoutPlayer(cmd.Seat, sc);

                default:
                    return CommandResult.Fail("bilinmeyen komut: " + cmd.GetType().Name);
            }
        }

        // ---- Kuruluş draft'ı (iki adım: ön seçim → scout listesi) ----
        /// <summary>Bulunduğu adımda gönderme engeli; null = gönderilebilir. Ön seçim adımında engel yok; scout adımında sayı ve kaleci.
        /// Bütçe aşımı ENGEL DEĞİL (kaç oyuncuyla anlaşılacağı belli değil — çekişmeliler açık artırmada kaybedilebilir); ekranda uyarı olarak gösterilir (DraftBudgetWarning).</summary>
        public string DraftProblem(int seat) => DraftProblems(seat).FirstOrDefault();

        /// <summary>Tüm engeller (ekranda alt alta): "Pick at least 20 players: 17/20", "Pick at least 2 goalkeepers: 0/2".</summary>
        public List<string> DraftProblems(int seat)
        {
            var c = GameConfig.Current; var st = World.Draft.Seats[seat]; var club = World.GetHumanClub(seat);
            var list = new List<string>();
            if (st == null || club == null) { list.Add("No draft list"); return list; }
            if (st.Phase == DraftPhase.Scouting)
            {
                if (st.Wish.Count < c.DraftWishMin) list.Add($"Pick at least {c.DraftWishMin} players: {st.Wish.Count}/{c.DraftWishMin}");
                int gk = st.Wish.Count(id => World.GetPlayer(id).IsGoalkeeper);
                if (gk < c.DraftMinGoalkeepers) list.Add($"Pick at least {c.DraftMinGoalkeepers} goalkeepers: {gk}/{c.DraftMinGoalkeepers}");
            }
            return list;
        }

        /// <summary>Bütçe uyarısı (engel değil): istek listesinin bonservis + yıllık maaş toplamı transfer bütçesini aşıyorsa mesaj, yoksa null.</summary>
        public string DraftBudgetWarning(int seat)
        {
            var st = World.Draft.Seats[seat]; var club = World.GetHumanClub(seat);
            if (st == null || club == null) return null;
            long fees = st.Wish.Sum(id => World.GetPlayer(id).Value), wages = st.Wish.Sum(id => World.GetPlayer(id).Wage);
            long over = fees + wages - club.TransferBudget;
            return over > 0 ? $"Over budget by {Money.Format(over)} — allowed, but you will not be able to sign everyone (unsigned targets are dropped at resolution)" : null;
        }

        private CommandResult DraftToggle(int seat, int playerId)
        {
            var c = GameConfig.Current; var st = World.Draft.Seats[seat];
            if (!World.Draft.Active || st == null) return CommandResult.Fail("draft açık değil");
            if (st.Submitted) return CommandResult.Fail("liste gönderildi, değiştirilemez");
            var p = World.GetPlayer(playerId);
            if (p == null) return CommandResult.Fail("oyuncu yok");
            if (st.Wish.Remove(playerId)) { st.PrePicks.Remove(playerId); return CommandResult.Success("removed"); }
            if (st.Wish.Count >= c.DraftWishMax) return CommandResult.Fail($"Your list is full ({c.DraftWishMax})");
            if (p.ClubId.HasValue && World.GetClub(p.ClubId.Value).IsHuman) return CommandResult.Fail("already at a human club");
            if (st.Phase == DraftPhase.PrePicks)
            {
                if (st.PrePicks.Count >= c.DraftPrePicks) return CommandResult.Fail($"You can pick at most {c.DraftPrePicks} players before your scouts report");
                st.Wish.Add(playerId); st.PrePicks.Add(playerId);
                return CommandResult.Success("added (own pick)");
            }
            if (!st.IsOffered(playerId)) return CommandResult.Fail("Only players on your scouting list can be added now (own picks were chosen in step 1)");
            st.Wish.Add(playerId);
            return CommandResult.Success("added");
        }

        /// <summary>1. adım: ön seçimleri gönder → scout listesi üretilir (ön seçimler listeden çıkarılır, yerine aynı sınıftan başkası).</summary>
        private CommandResult DraftPicksSubmit(int seat)
        {
            var c = GameConfig.Current; var st = World.Draft.Seats[seat];
            if (!World.Draft.Active || st == null) return CommandResult.Fail("draft açık değil");
            if (st.Phase != DraftPhase.PrePicks) return CommandResult.Fail("ön seçim zaten gönderildi");
            var problem = DraftProblem(seat);
            if (problem != null) return CommandResult.Fail(problem);
            var club = World.GetHumanClub(seat);
            GameLog.Event(World.Calendar.Today, $"draft ön seçim ({club?.Name}): {st.PrePicks.Count} oyuncu, toplam {Money.Format(st.Wish.Sum(id => World.GetPlayer(id).Value))} → scout listesi üretiliyor");
            st.Phase = DraftPhase.Scouting;
            DraftGenerator.Generate(World, seat, World.Settings.Seed);
            Post(seat, InboxKind.Scout, "Draft: your scouting list is ready",
                $"Your scouts offer {st.Offered.Count} players (scouting budget {st.ScoutPct:0.#}%). Your {st.PrePicks.Count} own picks are already on your list" +
                (st.ReplacedInBandA > 0 ? $"; {st.ReplacedInBandA} of them would have been on the scouting list and were replaced by other players" : "") +
                $". Complete your list to {c.DraftWishMin}–{c.DraftWishMax} players from the scouting list only, with at least {c.DraftMinGoalkeepers} goalkeepers. Exceeding the transfer budget is allowed, but you will not be able to sign everyone.");
            return CommandResult.Success();
        }

        private CommandResult DraftSubmit(int seat)
        {
            var st = World.Draft.Seats[seat];
            if (!World.Draft.Active || st == null) return CommandResult.Fail("draft açık değil");
            if (st.Phase == DraftPhase.PrePicks) return CommandResult.Fail("önce ön seçimler gönderilmeli");
            if (st.Submitted) return CommandResult.Fail("zaten gönderildi");
            var problem = DraftProblem(seat);
            if (problem != null) return CommandResult.Fail(problem);
            st.Phase = DraftPhase.Submitted;
            var club = World.GetHumanClub(seat);
            GameLog.Event(World.Calendar.Today, $"draft listesi ({club?.Name}): {st.Wish.Count} oyuncu, {st.PrePicks.Count} ön seçim, toplam {Money.Format(st.Wish.Sum(id => World.GetPlayer(id).Value))} + maaş {Money.Format(st.Wish.Sum(id => World.GetPlayer(id).Wage))}");
            if (World.Draft.AllSubmitted(SeatOccupied)) StartAuction();
            return CommandResult.Success();
        }

        // ---- Açık artırma (çakışan oyuncular; oyuncular tek tek, değere göre sırayla) ----
        /// <summary>Tüm listeler gelince: ≥ 2 listede olan oyuncular sıraya girer (değer ↓); yoksa doğrudan pazarlık evresi.</summary>
        private void StartAuction()
        {
            var d = World.Draft;
            d.Auction.Clear();
            var bySeat = new Dictionary<int, List<int>>();
            for (int s = 0; s < World.HumanSeats; s++)
                if (SeatOccupied[s] && d.Seats[s] != null)
                    foreach (var id in d.Seats[s].Wish) { if (!bySeat.TryGetValue(id, out var l)) bySeat[id] = l = new List<int>(); l.Add(s); }
            foreach (var kv in bySeat.Where(kv => kv.Value.Count >= 2).OrderByDescending(kv => World.GetPlayer(kv.Key).Value))
            {
                var item = new AuctionItem { PlayerId = kv.Key };
                item.Bidders.AddRange(kv.Value);
                d.Auction.Add(item);
            }
            GameLog.Section("Kuruluş draft'ı — açık artırma");
            GameLog.Line($"Çakışan oyuncu: {d.Auction.Count}; tek tek, değere göre; en az artış %{GameConfig.Current.AuctionMinRaisePct} (≥ €{Money.Step / 1e6:0.#}M)");
            foreach (var a in d.Auction) GameLog.Line($"  {World.GetPlayer(a.PlayerId).Name} ({Money.Format(World.GetPlayer(a.PlayerId).Value)}): koltuk {string.Join(",", a.Bidders)}");
            if (d.Auction.Count == 0) { StartNegotiation(); return; }
            d.Stage = DraftStage.Auction; d.AuctionRound = 1;
            OpenAuctionItem(0);
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                int mine = d.Auction.Count(a => a.Bidders.Contains(s));
                Post(s, InboxKind.Transfer, "Draft: auction for contested players",
                    $"All lists are in. {d.Auction.Count} players appear on more than one list — {mine} of them on yours. They are auctioned one by one, most valuable first: the managers involved bid in turn; on your turn you either raise (at least {GameConfig.Current.AuctionMinRaisePct:0.#}% of the player's value; the first bid is the market value) or pass — passing is final. " +
                    "The player is sold when everyone else has passed; the winner pays their own bid. If nobody bids at all, the player is dropped from every list. Bids you lead plus first-year wages cannot exceed your transfer budget. Uncontested players are negotiated afterwards.");
            }
        }

        /// <summary>k. oyuncuyu açar: ilk söz, adalet için dönüşümlü (k'ya göre kayan) sıradaki ilgili koltukta.</summary>
        private void OpenAuctionItem(int k)
        {
            var d = World.Draft;
            d.AuctionIndex = k;
            var a = d.Auction[k];
            int start = k % World.HumanSeats;
            d.AuctionTurnSeat = Enumerable.Range(0, World.HumanSeats).Select(i => (start + i) % World.HumanSeats).First(s => a.Bidders.Contains(s));
            GameLog.Event(World.Calendar.Today, $"açık artırma {k + 1}/{d.Auction.Count}: {World.GetPlayer(a.PlayerId).Name} (değer {Money.Format(World.GetPlayer(a.PlayerId).Value)}), ilk söz koltuk {d.AuctionTurnSeat}");
        }

        /// <summary>Şu anki oyuncuda from'dan sonraki karar verecek koltuk (aktif ve lider değil); −1 = yok.</summary>
        private int NextBidderSeat(AuctionItem a, int from)
        {
            for (int i = 1; i <= World.HumanSeats; i++)
            {
                int s = (from + i) % World.HumanSeats;
                if (a.NeedsDecision(s)) return s;
            }
            return -1;
        }

        /// <summary>Koltuğun açık artırmadaki taahhüdü: lider olduğu açık teklif + o oyuncunun yıllık maaşı (tek oyuncu açık olduğu için en çok bir kalem).</summary>
        public long AuctionCommitted(int seat) => World.Draft.Auction.Where(a => !a.Closed && a.LeaderSeat == seat).Sum(a => a.Bid + World.GetPlayer(a.PlayerId).Wage);

        private CommandResult AuctionBid(int seat, AuctionBidCommand cmd)
        {
            var d = World.Draft; var club = World.GetHumanClub(seat);
            if (!d.Active || d.Stage != DraftStage.Auction) return CommandResult.Fail("auction is not running");
            var a = d.CurrentAuction;
            if (a == null) return CommandResult.Fail("no player under the hammer");
            if (d.AuctionTurnSeat != seat) return CommandResult.Fail("It is not your turn");
            if (!a.NeedsDecision(seat)) return CommandResult.Fail("nothing to decide");
            var p = World.GetPlayer(a.PlayerId);
            if (cmd.Pass)
            {
                a.Passed.Add(seat);
                GameLog.Event(World.Calendar.Today, $"açık artırma: {club.Name} pas → {p.Name}");
            }
            else
            {
                long min = a.MinBid(p.Value);
                if (cmd.Amount < min) return CommandResult.Fail($"Bid must be at least {Money.Format(min)}");
                if (cmd.Amount + p.Wage > club.TransferBudget) return CommandResult.Fail($"Bid + first-year wage ({Money.Format(cmd.Amount + p.Wage)}) exceeds your transfer budget {Money.Format(club.TransferBudget)}");
                a.LeaderSeat = seat; a.Bid = cmd.Amount; a.History.Add(new AuctionBid { Seat = seat, Amount = cmd.Amount, Round = d.AuctionRound });
                GameLog.Event(World.Calendar.Today, $"açık artırma: {club.Name} → {p.Name} {Money.Format(cmd.Amount)}");
            }
            // Kapanış kontrolü
            var active = a.Active.ToList();
            if (active.Count == 0 || (a.LeaderSeat >= 0 && active.All(x => x == a.LeaderSeat)))
            {
                a.Closed = true;
                SettleAuctionItem(a);
                if (d.AuctionIndex + 1 < d.Auction.Count) { d.AuctionRound = 1; OpenAuctionItem(d.AuctionIndex + 1); }
                else FinishAuction();
                return CommandResult.Success();
            }
            int next = NextBidderSeat(a, seat);
            if (next <= seat) d.AuctionRound++;
            d.AuctionTurnSeat = next;
            return CommandResult.Success();
        }

        /// <summary>Kapanan oyuncu: satıldıysa kazanan kulübe (bonservis kasadan), vazgeçildiyse (kimse teklif vermedi) tüm listelerden çıkar.</summary>
        private void SettleAuctionItem(AuctionItem a)
        {
            var d = World.Draft; var p = World.GetPlayer(a.PlayerId);
            if (a.Sold)
            {
                var club = World.GetHumanClub(a.LeaderSeat);
                var from = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value) : null;
                World.MovePlayer(p, club);
                club.TransferBudget -= a.Bid; club.Balance -= a.Bid;
                club.KnownPlayerIds.Add(p.Id);
                d.Transfers.Add(new DraftTransfer { PlayerId = p.Id, FromClubId = from?.Id, Seat = a.LeaderSeat, Fee = a.Bid, Auction = true });
                GameLog.Event(World.Calendar.Today, $"açık artırma SATIŞ: {p.Name} → {club.Name} {Money.Format(a.Bid)} (değer {Money.Format(p.Value)}; {from?.Name ?? "serbest"}'ten; {a.History.Count} teklif)");
                foreach (int s in a.Bidders)
                    Post(s, InboxKind.Transfer, s == a.LeaderSeat ? $"Auction won: {p.Name}" : $"Auction lost: {p.Name}",
                        s == a.LeaderSeat ? $"{p.Name} joins {club.Name} for {Money.Format(a.Bid)} (value {Money.Format(p.Value)}). Transfer budget now {Money.Format(club.TransferBudget)}."
                                          : $"{p.Name} goes to {club.Name} for {Money.Format(a.Bid)}.");
            }
            else
            {
                GameLog.Event(World.Calendar.Today, $"açık artırma VAZGEÇİLDİ (kimse teklif vermedi): {p.Name} → listelerden çıktı");
                foreach (int s in a.Bidders) Post(s, InboxKind.Transfer, $"Auction: {p.Name} dropped", $"Nobody bid for {p.Name}; he is removed from every list.");
            }
            for (int s = 0; s < World.HumanSeats; s++) d.Seats[s]?.Wish.Remove(p.Id);   // satıldı ya da vazgeçildi: istek listelerinden çık
        }

        /// <summary>Tüm çakışanlar kapandı → pazarlık evresi.</summary>
        private void FinishAuction()
        {
            var d = World.Draft;
            d.AuctionIndex = -1; d.AuctionTurnSeat = -1;
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                int won = d.Auction.Count(a => a.Sold && a.LeaderSeat == s), lost = d.Auction.Count(a => a.Sold && a.Bidders.Contains(s) && a.LeaderSeat != s), dropped = d.Auction.Count(a => a.Dropped && a.Bidders.Contains(s));
                Post(s, InboxKind.Transfer, "Draft: auction finished",
                    $"Won {won}, lost {lost}, dropped {dropped}. Transfer budget now {Money.Format(World.GetHumanClub(s).TransferBudget)}. Next: negotiate with the remaining players on your list ({d.Seats[s]?.Wish.Count ?? 0}).");
            }
            StartNegotiation();
        }

        // ---- Pazarlık evresi (kalan istek listeleri: her oyuncu tek menajerde) ----
        private void StartNegotiation()
        {
            var d = World.Draft;
            d.Stage = DraftStage.Negotiation;
            GameLog.Section("Kuruluş draft'ı — pazarlık");
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s] || d.Seats[s] == null) continue;
                var st = d.Seats[s];
                st.NegotiationDone = st.Wish.Count == 0;   // listesi boş kalan menajerin pazarlığı yoktur
                Post(s, InboxKind.Transfer, "Draft: negotiations",
                    $"{st.Wish.Count} players remain on your list, none of them wanted by another manager. Make offers — a fee to the club and an annual wage to the player. " +
                    "The club and the player's agent state their opening terms up front (a price and a wage): meet them and the deal is done at once; offer less and they counter — both mostly dig in, give a little ground now and then, and never stray far from their opening figures — or, with some luck, they accept anyway. " +
                    "The club never walks away — it simply repeats its price until you meet it. The player's agent is different: watch his patience bar, lowball wages and stubborn haggling drain it fast, and at zero he walks away for good; from the second round on, an insulting wage ends the talks at once. Your first offer never ends the talks, whatever it is — but a bad one leaves the agent on a very short fuse. " +
                    "Sign as many as you like, then press FINISH NEGOTIATIONS.");
                GameLog.Line($"Koltuk {s} {World.GetHumanClub(s)?.Name}: {st.Wish.Count} oyuncu ile pazarlık");
            }
            if (d.AllNegotiationsDone(SeatOccupied)) FinishDraft();
        }

        /// <summary>Gizli beklentiler (oyuncu + kulüp + seed ile deterministik): bonservis, maaş, sabır.</summary>
        private Negotiation OpenNegotiation(int seat, Player p)
        {
            var c = GameConfig.Current;
            var rng = new Random(unchecked(World.Settings.Seed * 31 + p.Id * 17 + seat * 7919 + 101));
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
            string who = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).Name : "The player's agent"; string sur = Surname(p.Name);
            string ask = Money.Format(n.FeeAsk), askW = Money.Format(n.WageAsk);
            n.CounterFee = n.FeeAsk; n.CounterWage = n.WageAsk;
            n.ClubLine = $"asking {ask}"; n.PlayerLine = $"wants {askW} p/a";
            n.LastResponse = Pick(p.Id + seat, $"{who} names its price for {sur}: {ask}. His agent wants {askW} p/a. Meet it — or try your luck below.",
                                              $"Opening terms: {who} wants {ask} for {sur}; the agent asks {askW} a year. Everything below that is a gamble.",
                                              $"{who} puts {ask} on the table for {sur}, and his agent adds {askW} p/a. Pay it, or haggle at your own risk.");
            return n;
        }

        public Negotiation GetNegotiation(int seat, int playerId)
        {
            var st = World.Draft.Seats[seat]; if (st == null) return null;
            if (!st.Negotiations.TryGetValue(playerId, out var n)) { var p = World.GetPlayer(playerId); if (p == null) return null; st.Negotiations[playerId] = n = OpenNegotiation(seat, p); }
            return n;
        }

        private CommandResult NegotiateOffer(int seat, NegotiateOfferCommand cmd)
        {
            var d = World.Draft; var st = d.Seats[seat]; var club = World.GetHumanClub(seat); var c = GameConfig.Current;
            if (!d.Active || d.Stage != DraftStage.Negotiation) return CommandResult.Fail("negotiations are not open");
            if (st == null || st.NegotiationDone) return CommandResult.Fail("you have finished negotiating");
            if (!st.InWish(cmd.PlayerId)) return CommandResult.Fail("player is not on your list");
            var p = World.GetPlayer(cmd.PlayerId);
            if (p.ClubId.HasValue && World.GetClub(p.ClubId.Value).IsHuman) return CommandResult.Fail("already at a human club");
            var n = GetNegotiation(seat, cmd.PlayerId);
            if (n.Status != NegotiationStatus.Open) return CommandResult.Fail("talks are over with this player");
            if (cmd.Fee < 0 || cmd.Wage < 0) return CommandResult.Fail("invalid offer");
            if (cmd.Fee + cmd.Wage > club.TransferBudget) return CommandResult.Fail($"Fee + first-year wage ({Money.Format(cmd.Fee + cmd.Wage)}) exceeds your transfer budget {Money.Format(club.TransferBudget)}");
            long prevFee = n.LastFee, prevWage = n.LastWage;
            n.Round++; n.LastFee = cmd.Fee; n.LastWage = cmd.Wage;
            string who = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).Name : "the player's agent";
            string sur = Surname(p.Name); string fee = Money.Format(cmd.Fee), wage = Money.Format(cmd.Wage);
            int pick = p.Id * 7 + n.Round * 3 + seat;                       // cümle çeşidi (deterministik)
            var rng = new Random(unchecked(World.Settings.Seed * 31 + p.Id * 17 + seat * 7919 + n.Round * 131 + 7));
            double insult = c.NegInsultPct / 100.0;
            // SABIR yalnızca oyuncu (menajeri) tarafında: kulüp hiç kalkmaz — istemediği teklifi reddeder, kendi fiyatını tekrar söyler (diretir ya da biraz yumuşar).
            // Absürt MAAŞ (menajerin beklentisinin %NegInsultPct altı) → menajer masadan kalkar, dönmemek üzere — İLK TUR HARİÇ: ilk teklif ne olursa olsun
            // menajer masada kalır (sabrı sert düşer, beklentisi yumuşamaz, şanslı kabul yok). Absürt bonservis → kulüp bu tur yumuşamaz, fiyatını tekrarlar.
            bool insultFee = cmd.Fee < n.FeeAsk * insult, insultWage = cmd.Wage < n.WageAsk * insult;
            if (insultWage && n.Round > 1)
            {
                n.Status = NegotiationStatus.WalkedAway; n.Mood = 0; n.CounterFee = 0; n.CounterWage = 0;
                n.ClubAgreed = cmd.Fee >= n.FeeAsk; n.PlayerAgreed = false;
                n.ClubLine = n.ClubAgreed ? $"was fine with {fee}" : $"wanted {Money.Format(n.FeeAsk)}";
                n.PlayerLine = "agent slammed the door";
                n.LastResponse = Pick(pick, $"{sur}'s agent slams the door on {wage} p/a. He will never talk to you again.",
                                            $"\"{wage} a year? Don't waste my time.\" {sur}'s agent is gone — for good.",
                                            $"{sur}'s agent tears up your {wage} p/a offer. There will be no second meeting.");
                st.Wish.Remove(p.Id); club.RefusedPlayerIds.Add(p.Id);
                GameLog.Event(World.Calendar.Today, $"pazarlık ({club.Name} → {p.Name}) tur {n.Round}: absürt maaş {wage} (beklenti {Money.Format(n.WageAsk)}) → menajer masadan kalktı");
                return CommandResult.Success(n.LastResponse);
            }
            // Kabul: beklentiyi karşılayan taraf kabul eder; altındaysa küçük bir şansla yine de (beklentiye yakınlıkla orantılı) — kabul eden tarafın beklentisi teklife iner
            bool luckyClub = false, luckyPlayer = false;
            n.ClubAgreed = cmd.Fee >= n.FeeAsk;
            if (!n.ClubAgreed && !insultFee && rng.NextDouble() < c.NegLuckPct / 100.0 * (1 - Gap(cmd.Fee, n.FeeAsk, insult))) { n.ClubAgreed = luckyClub = true; }
            if (n.ClubAgreed) n.FeeAsk = Math.Min(n.FeeAsk, cmd.Fee);
            n.PlayerAgreed = cmd.Wage >= n.WageAsk;
            if (!n.PlayerAgreed && !insultWage && rng.NextDouble() < c.NegLuckPct / 100.0 * (1 - Gap(cmd.Wage, n.WageAsk, insult))) { n.PlayerAgreed = luckyPlayer = true; }
            if (n.PlayerAgreed) n.WageAsk = Math.Min(n.WageAsk, cmd.Wage);
            n.ClubLine = n.ClubAgreed ? (luckyClub ? $"takes {fee} — under their price!" : $"accepts {fee} ✓") : "";
            n.PlayerLine = n.PlayerAgreed ? (luckyPlayer ? $"settles for {wage} p/a — a bargain!" : $"happy with {wage} p/a ✓") : "";
            if (n.ClubAgreed && n.PlayerAgreed)
            {
                n.Status = NegotiationStatus.Agreed; n.CounterFee = 0; n.CounterWage = 0;
                var from = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value) : null;
                World.MovePlayer(p, club);
                p.Wage = cmd.Wage;                                   // anlaşılan maaş sözleşmeye yazılır
                club.TransferBudget -= cmd.Fee; club.Balance -= cmd.Fee;
                club.KnownPlayerIds.Add(p.Id);
                st.Wish.Remove(p.Id);
                d.Transfers.Add(new DraftTransfer { PlayerId = p.Id, FromClubId = from?.Id, Seat = seat, Fee = cmd.Fee, Auction = false });
                n.LastResponse = luckyClub || luckyPlayer
                    ? Pick(pick, $"They blinked first! {p.Name} signs for {fee} on {wage} p/a — below what they were holding out for.",
                                 $"A bargain: {p.Name} is yours for {fee} + {wage} p/a, under their asking price.",
                                 $"Surprise handshake — {p.Name} joins for {fee} on {wage} p/a, cheaper than they wanted.")
                    : Pick(pick, $"DEAL! {p.Name} signs for {fee} on {wage} p/a.",
                                 $"Handshakes all round — {p.Name} joins for {fee}, {wage} p/a.",
                                 $"Pens out: {p.Name} is yours for {fee} + {wage} p/a.",
                                 $"Welcome aboard, {sur}! {fee} to {from?.Name ?? "the agent"}, {wage} a year to the player.");
                GameLog.Event(World.Calendar.Today, $"pazarlık ANLAŞMA ({club.Name} ← {p.Name}) tur {n.Round}: {fee} + {wage}/yıl (beklenti {Money.Format(n.FeeAsk)}/{Money.Format(n.WageAsk)}; {from?.Name ?? "serbest"}{(luckyClub || luckyPlayer ? "; şanslı kabul" : "")})");
                return CommandResult.Success(n.LastResponse);
            }
            // Sabır puanı yalnızca maaş tarafında düşer: temel 100/Patience; maaş beklentiden uzaksa (absürt eşiğine doğru) 2 kata kadar; iyileşmeyen maaş (ısrar) ek ceza.
            // Maaş anlaşıldıysa sabır düşmez — kulüple istediğin kadar pazarlık edebilirsin.
            int drain = 0; bool insist = false;
            if (!n.PlayerAgreed)
            {
                double gap = Gap(cmd.Wage, n.WageAsk, insult);
                insist = n.Round > 1 && cmd.Wage <= prevWage;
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
                    st.Wish.Remove(p.Id); club.RefusedPlayerIds.Add(p.Id);
                    GameLog.Event(World.Calendar.Today, $"pazarlık ({club.Name} → {p.Name}) tur {n.Round}: menajerin sabrı bitti (−{drain}) → masadan kalktı");
                    return CommandResult.Success(n.LastResponse);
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
            if (!n.ClubAgreed && n.FeeAsk <= cmd.Fee) n.FeeAsk = Money.RoundFee(cmd.Fee + Money.FeeStep(cmd.Fee));
            if (!n.PlayerAgreed && n.WageAsk <= cmd.Wage) n.WageAsk = Rating.WageModel.Round(cmd.Wage + Math.Max(10_000, cmd.Wage / 50));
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
            GameLog.Event(World.Calendar.Today, $"pazarlık ({club.Name} → {p.Name}) tur {n.Round}: {fee}/{wage} → karşı {ask}/{askW}; sabır {n.Mood}{(drain > 0 ? $" (−{drain}{(insist ? ", ısrar" : "")})" : "")}{(insultFee ? "; absürt bonservis, kulüp yumuşamadı" : n.ClubAgreed ? "" : clubFinal ? "; kulüp tabanda (final)" : heldClub ? "; kulüp diretti" : "; kulüp yumuşadı")}{(insultWage ? "; absürt maaş, ilk tur — menajer masada kaldı" : n.PlayerAgreed ? "" : playerFinal ? "; menajer tabanda (final)" : held ? "; menajer diretti" : "; menajer yumuşadı")}");
            return CommandResult.Success(n.LastResponse);
        }

        /// <summary>Teklifin beklentiden uzaklığı: 0 = beklentide, 1 = absürt eşiğinde (arası doğrusal).</summary>
        private static double Gap(long offer, long ask, double insult)
        {
            double lo = ask * insult; if (ask <= lo || offer >= ask) return 0; if (offer <= lo) return 1;
            return (ask - offer) / (ask - lo);
        }
        private static string Surname(string name) { int i = name.LastIndexOf(' '); return i < 0 ? name : name.Substring(i + 1); }
        private static string Pick(int k, params string[] opts) => opts[((k % opts.Length) + opts.Length) % opts.Length];

        private CommandResult NegotiateDrop(int seat, int playerId)
        {
            var d = World.Draft; var st = d.Seats[seat];
            if (!d.Active || d.Stage != DraftStage.Negotiation || st == null) return CommandResult.Fail("negotiations are not open");
            if (!st.Wish.Remove(playerId)) return CommandResult.Fail("player is not on your list");
            var n = GetNegotiation(seat, playerId); n.Status = NegotiationStatus.Dropped; n.LastResponse = "You dropped the target.";
            GameLog.Event(World.Calendar.Today, $"pazarlık ({World.GetHumanClub(seat)?.Name} → {World.GetPlayer(playerId)?.Name}): vazgeçildi");
            return CommandResult.Success();
        }

        private CommandResult NegotiationDone(int seat)
        {
            var d = World.Draft; var st = d.Seats[seat];
            if (!d.Active || d.Stage != DraftStage.Negotiation || st == null) return CommandResult.Fail("negotiations are not open");
            if (st.NegotiationDone) return CommandResult.Fail("already finished");
            foreach (var id in st.Wish.ToList()) { var n = GetNegotiation(seat, id); if (n.Status == NegotiationStatus.Open) n.Status = NegotiationStatus.Dropped; }
            st.Wish.Clear();
            st.NegotiationDone = true;
            GameLog.Event(World.Calendar.Today, $"pazarlık bitti: {World.GetHumanClub(seat)?.Name} (kadro {World.GetHumanClub(seat)?.PlayerIds.Count})");
            if (d.AllNegotiationsDone(SeatOccupied)) FinishDraft();
            return CommandResult.Success();
        }

        // ---- Draft kapanışı: ikame + takviye (SquadFiller), kayıt, raporlar ----
        /// <summary>Lig kulüplerinden alınan her oyuncunun yerine en benzer profilli oyuncu konur, 25'in altındaki lig kulüpleri tamamlanır (bkz. SquadFiller); draft kapanır.</summary>
        private void FinishDraft()
        {
            var d = World.Draft;
            GameLog.Section("Kuruluş draft'ı — kapanış: ikameler ve takviye");
            var fill = SquadFiller.Run(World, d);
            // U21 kadroları: her insan kulübüne 25 genç (bütçe payına göre seviye; bkz. YouthAcademy)
            GameLog.Sub("U21 kadroları (insan kulüpleri; U21 bütçesi payına göre seviye)");
            var youthTaken = new HashSet<int>(); var youth = new Dictionary<int, YouthAcademy.Result>();
            for (int s = 0; s < World.HumanSeats; s++) if (SeatOccupied[s]) youth[s] = YouthAcademy.Build(World, World.GetHumanClub(s), youthTaken, World.Settings.Seed);
            // AI lig kulüpleri: insanlardan sonra, güçlüden zayıfa (Best11) — seviye ve kadro büyüklüğü kulübün gücüyle orantılı
            GameLog.Sub("U21 kadroları (AI lig kulüpleri; Best11'e göre seviye, 25–30 genç)");
            foreach (var ai in World.SuperLigClubs.Where(x => !x.IsHuman).OrderByDescending(x => x.Best11(World)).ToList()) YouthAcademy.BuildAi(World, ai, youthTaken, World.Settings.Seed);
            d.Stage = DraftStage.Done; d.Resolved = true; d.Active = false;
            // Scout listesi sabitlenir: draft'ta sunulan 250 sezon boyunca aynı bilgi derecesiyle görünür; listede olmayan herkes vague (bkz. Knowledge)
            for (int s = 0; s < World.HumanSeats; s++)
                if (SeatOccupied[s] && d.Seats[s] != null) { var hc = World.GetHumanClub(s); foreach (var id in d.Seats[s].Offered) hc.ScoutedPlayerIds.Add(id); }
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                var club = World.GetHumanClub(s);
                var mine = d.Transfers.Where(t => t.Seat == s).ToList();
                int n = club.PlayerIds.Count;
                Post(s, InboxKind.Board, "Draft complete — welcome to the squad",
                    $"You signed {mine.Count} players ({mine.Count(t => t.Auction)} at auction, {mine.Count(t => !t.Auction)} by negotiation) for {Money.Format(mine.Sum(t => t.Fee))}. Squad: {n} players; transfer budget {Money.Format(club.TransferBudget)}. " +
                    (n < 18 ? "Your squad is short — sign free agents or buy in the transfer window before the season starts. " : "") + "Set your line-up on the Squad page (Quick Pick) and press Continue.");
                // U21 akademisi
                if (youth.TryGetValue(s, out var y) && y.Players.Count > 0)
                {
                    var top = y.Players.OrderByDescending(p => p.PotentialStars).ThenByDescending(p => p.Ovr).Take(3).ToList();
                    Post(s, InboxKind.Scout, $"U21 academy formed — {y.Players.Count} youngsters",
                        $"Your academy has signed {y.Players.Count} players aged {y.Players.Min(p => p.Age)}–{y.Players.Max(p => p.Age)}, covering every position (U21 budget {Money.Format(club.Budget.Youth)}, " +
                        $"{100.0 * club.Budget.Youth / Math.Max(1, club.Budget.Total):0.#}% of the total — a bigger share brings better prospects). They train with the club, play in the U21 side and cost nothing from your transfer budget. " +
                        $"Brightest prospects: {string.Join(", ", top.Select(p => $"{p.Name} ({PositionFormat.Fm(p.Position, System.Array.Empty<Position>())}, {p.Age})"))}. See Squad › U21.");
                }
                // Basın: rakip lig kulüpleri sizin aldığınız oyuncuların yerine kimi getirdi + kadro tamamlama haberi
                if (fill.BySeat.TryGetValue(s, out var reps) && reps.Count > 0)
                    Post(s, InboxKind.Press, "Clubs move quickly to replace your signings",
                        string.Join(" ", reps.Select(r => $"{r.club.Name} bring in {r.rep.Name} ({PositionFormat.Fm(r.rep.Position, System.Array.Empty<Position>())}, {r.rep.Age}) to fill the gap left by {r.gone.Name}.")) +
                        (fill.Reinforcements > 0 ? $" Across the league, clubs also completed their squads to {World.Settings.TargetSquadSize} players ({fill.Reinforcements} signings)." : ""));
                else if (fill.Reinforcements > 0)
                    Post(s, InboxKind.Press, "League clubs complete their squads", $"Clubs below {World.Settings.TargetSquadSize} players filled their ranks from abroad before the season: {fill.Reinforcements} signings in total.");
            }
            GameLog.Event(World.Calendar.Today, "draft KAPANDI: " + string.Join("; ", Enumerable.Range(0, World.HumanSeats).Where(s => SeatOccupied[s]).Select(s => $"{World.GetHumanClub(s).Name} {World.GetHumanClub(s).PlayerIds.Count} oyuncu, kasa {Money.Format(World.GetHumanClub(s).TransferBudget)}")));
        }

        // ---- Scout görevi (oyuncu sayfası): ücret kasadan, rapor bitiş gününde ----
        private CommandResult ScoutPlayer(int seat, ScoutPlayerCommand cmd)
        {
            var club = World.GetHumanClub(seat); var c = GameConfig.Current;
            if (club == null) return CommandResult.Fail("no club");
            if (World.Draft.Active) return CommandResult.Fail("Scouting assignments open once the draft is over");
            var p = World.GetPlayer(cmd.PlayerId); if (p == null) return CommandResult.Fail("player not found");
            if (Knowledge.IsKnown(World, club, p)) return CommandResult.Fail($"{Surname(p.Name)} is already fully known");
            if (club.ScoutAssignments.Any(a => a.PlayerId == p.Id)) return CommandResult.Fail($"A scout is already watching {Surname(p.Name)}");
            int level = Knowledge.LevelIndex(World, club, p);                       // 0 vague · 1 fair · 2 good
            bool full = cmd.Mode == ScoutMode.Full;
            if (!full && level >= 2) return CommandResult.Fail($"{Surname(p.Name)} is already known as good — only a full assignment can reveal more");
            var (fee, days, steps) = ScoutTerms(cmd.Mode, level);
            if (club.TransferBudget < fee) return CommandResult.Fail($"Not enough cash: the assignment costs {Money.Format(fee)}");
            club.TransferBudget -= fee; club.Balance -= fee; club.ScoutingSpent += fee;   // gider: finans defteri gelince oraya (karar)
            // Tam raporun gerçek süresi ± jitter (karar: "yaklaşık süre versin, ±1 hafta") — oyuncu + gün + seed ile deterministik; ekranda yalnızca yaklaşık süre görünür
            if (full && c.ScoutFullDaysJitter > 0)
            {
                var jr = new Random(unchecked(World.Settings.Seed * 13 + p.Id * 101 + World.Calendar.DayIndex * 7 + 3));
                days = Math.Max(1, days + jr.Next(-c.ScoutFullDaysJitter, c.ScoutFullDaysJitter + 1));
            }
            var due = World.Calendar.Today.AddDays(days);
            club.ScoutAssignments.Add(new ScoutAssignment { PlayerId = p.Id, Start = World.Calendar.Today, Due = due, Full = full, Steps = steps, Fee = fee });
            GameLog.Event(World.Calendar.Today, $"scout görevi ({club.Name} → {p.Name}): {cmd.Mode} ({(full ? "tam rapor" : steps + " basamak")}), ücret {Money.Format(fee)}, rapor {due:dd.MM.yyyy} ({days} gün)");
            return CommandResult.Success(full
                ? $"A scout is on {Surname(p.Name)} — full report in {ApproxDuration(ScoutTerms(cmd.Mode, level).days)}, give or take a week ({Money.Format(fee)} paid)."
                : $"A scout is on {Surname(p.Name)} — report due {due:d MMM} ({Money.Format(fee)} paid).");
        }

        /// <summary>Görev şartları: (ücret, nominal gün, basamak). Week 1 basamak (en çok good); Full: kalan basamak = 3 − düzey → ücret Base + PerStep × kalan,
        /// süre düzeye göre vague ScoutFullDaysVague / fair ScoutFullDaysFair / good ScoutFullDaysGood (gerçek süre ± ScoutFullDaysJitter, görevde çekilir).</summary>
        public static (long fee, int days, int steps) ScoutTerms(ScoutMode mode, int level)
        {
            var c = GameConfig.Current;
            if (mode == ScoutMode.Week) return (c.ScoutWeekFee, c.ScoutWeekDays, 1);
            int rem = Math.Max(1, 3 - level);
            int days = level <= 0 ? c.ScoutFullDaysVague : level == 1 ? c.ScoutFullDaysFair : c.ScoutFullDaysGood;
            return (c.ScoutFullFeeBase + c.ScoutFullFeePerStep * rem, days, rem);
        }

        /// <summary>Yaklaşık süre metni (ekranda kesin gün yazmaz): 60 → "about 2 months", 30 → "about a month", 14 → "about 2 weeks", 7 → "about a week".</summary>
        public static string ApproxDuration(int days)
        {
            if (days >= 45) { int m = (int)Math.Round(days / 30.0); return $"about {m} months"; }
            if (days >= 21) return "about a month";
            int w = Math.Max(1, (int)Math.Round(days / 7.0));
            return w == 1 ? "about a week" : $"about {w} weeks";
        }

        /// <summary>Gün ilerledi: vadesi gelen scout görevleri rapora dönüşür (1 hafta → bir basamak; tam görev → full), gelen kutusuna haber. Scouting sayfası raporluları da listeler.</summary>
        private void CompleteScoutAssignments()
        {
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                var club = World.GetHumanClub(s); if (club == null) continue;
                foreach (var a in club.ScoutAssignments.Where(a => a.Due <= World.Calendar.Today).ToList())
                {
                    club.ScoutAssignments.Remove(a);
                    var p = World.GetPlayer(a.PlayerId); if (p == null) continue;
                    int before = Knowledge.LevelIndex(World, club, p);
                    int after = a.Full ? 3 : Math.Min(2, before + Math.Max(1, a.Steps));   // kısmi görev en çok "good"a çıkarır; tam bilgi yalnızca tam görevle
                    // Not: ScoutedPlayerIds'e EKLENMEZ — o liste kamu derecesini açar (bir haftalık görev yıldızı tam açardı); rapor düzeyi ScoutReports'ta, tam rapor KnownPlayerIds'te
                    if (after >= 3) club.KnownPlayerIds.Add(p.Id);
                    else club.ScoutReports[p.Id] = Math.Max(club.ScoutReports.TryGetValue(p.Id, out int old) ? old : 0, after);
                    string lbl = Knowledge.InfoLabel(World, club, p);
                    Post(s, InboxKind.Scout, $"Scout report: {p.Name}",
                        $"{p.Name} ({PositionFormat.Fm(p.Position, System.Array.Empty<Position>())}, {p.Age}, {(p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).Name : "free agent")}) is now known as {lbl.ToUpperInvariant()}" +
                        (after >= 3 ? " — every attribute is exact." : " — ranges have narrowed; a full assignment gives the complete picture.") + " See his profile or the Scouting page.");
                    GameLog.Event(World.Calendar.Today, $"scout raporu ({club.Name} ← {p.Name}): {before} → {after} ({lbl})");
                }
            }
        }

        private void AdvanceDay()
        {
            for (int s = 0; s < World.HumanSeats; s++) _ready[s] = false;
            World.Calendar.AdvanceDay();
            GameLog.Event(World.Calendar.Today, $"gün ilerledi → gün {World.Calendar.DayIndex}");
            CompleteScoutAssignments();
            foreach (var e in World.Calendar.EventsOn(World.Calendar.Today))
            {
                GameLog.Event(World.Calendar.Today, $"takvim olayı: {e.Type} {e.Text}");
                Broadcast(InboxKind.Calendar, e.Text, e.Type.ToString());
            }
            foreach (var p in DayProcessors) p.OnDayStart(World, this);
            DayAdvanced?.Invoke(World);
        }

        /// <summary>"Yeşilköy SK" → "YEŞ", "Team 1" → "TE1" gibi 3 harfli kısa ad (harf/rakam; boşluklar atlanır).</summary>
        public static string MakeShortName(string name)
        {
            var chars = (name ?? "").Where(char.IsLetterOrDigit).Take(3).ToArray();
            return chars.Length == 0 ? "CLB" : new string(chars).ToUpperInvariant();
        }

        public void Post(int seat, InboxKind kind, string title, string body = null)
            => Inbox[seat].Add(new InboxMessage { Date = World.Calendar.Today, Kind = kind, Title = title, Body = body });

        public void Broadcast(InboxKind kind, string title, string body = null)
        {
            for (int s = 0; s < World.HumanSeats; s++) if (SeatOccupied[s]) Post(s, kind, title, body);
        }
    }

    public enum InboxKind { Calendar, Board, Press, Scout, Player, Transfer, RivalManager, Match, System }

    public sealed class InboxMessage
    {
        public DateTime Date { get; set; }
        public InboxKind Kind { get; set; }
        public string Title { get; set; }
        public string Body { get; set; }
        public bool Read { get; set; }
    }
}
