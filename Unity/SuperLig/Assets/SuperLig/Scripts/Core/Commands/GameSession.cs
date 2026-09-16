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
        /// <summary>Dolu koltuk sayısı (2–4).</summary>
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

                default:
                    return CommandResult.Fail("bilinmeyen komut: " + cmd.GetType().Name);
            }
        }

        // ---- Kuruluş draft'ı (iki adım: ön seçim → scout listesi) ----
        /// <summary>Bulunduğu adımda gönderme engeli; null = gönderilebilir. Ön seçim adımında engel yok; scout adımında sayı ve kaleci.
        /// Bütçe aşımı ENGEL DEĞİL (kaç oyuncuyla anlaşılacağı belli değil — çekişmeliler açık artırmada kaybedilebilir); ekranda uyarı olarak gösterilir (DraftBudgetWarning).</summary>
        public string DraftProblem(int seat)
        {
            var c = GameConfig.Current; var st = World.Draft.Seats[seat]; var club = World.GetHumanClub(seat);
            if (st == null || club == null) return "No draft list";
            if (st.Phase == DraftPhase.Scouting)
            {
                if (st.Wish.Count < c.DraftWishMin) return $"Pick at least {c.DraftWishMin} players ({st.Wish.Count} so far)";
                int gk = st.Wish.Count(id => World.GetPlayer(id).IsGoalkeeper);
                if (gk < c.DraftMinGoalkeepers) return $"Pick at least {c.DraftMinGoalkeepers} goalkeepers ({gk} so far)";
            }
            return null;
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
                    "They answer at once: accept, counter, or walk away. Expectations differ from player to player and soften a little each round, but patience is limited (2–5 rounds) and an insulting offer ends the talks for good. " +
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
                FeeAsk = Money.RoundStep((long)Math.Round(p.Value * feePct / 100.0)),
                WageAsk = Rating.WageModel.Round((long)Math.Round(p.Wage * wagePct / 100.0)),
                Patience = rng.Next(c.NegPatienceMin, c.NegPatienceMax + 1),
            };
            if (n.FeeAsk < Money.Step) n.FeeAsk = Money.Step;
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
            n.Round++; n.LastFee = cmd.Fee; n.LastWage = cmd.Wage;
            string who = p.ClubId.HasValue ? World.GetClub(p.ClubId.Value).Name : "the player's agent";
            // Absürt teklif → masadan kalkar, dönmemek üzere
            bool insultFee = cmd.Fee < n.FeeAsk * c.NegInsultPct / 100.0, insultWage = cmd.Wage < n.WageAsk * c.NegInsultPct / 100.0;
            if (insultFee || insultWage)
            {
                n.Status = NegotiationStatus.WalkedAway;
                n.LastResponse = insultFee ? $"{who} found the offer insulting and ended the talks — {p.Name} will not negotiate with you again."
                                           : $"{p.Name}'s agent found the wage insulting and ended the talks — he will not negotiate with you again.";
                st.Wish.Remove(p.Id); club.RefusedPlayerIds.Add(p.Id);
                GameLog.Event(World.Calendar.Today, $"pazarlık ({club.Name} → {p.Name}) tur {n.Round}: absürt teklif {Money.Format(cmd.Fee)}/{Money.Format(cmd.Wage)} (beklenti {Money.Format(n.FeeAsk)}/{Money.Format(n.WageAsk)}) → masadan kalktı");
                return CommandResult.Success(n.LastResponse);
            }
            n.ClubAgreed = cmd.Fee >= n.FeeAsk; n.PlayerAgreed = cmd.Wage >= n.WageAsk;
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
                n.LastResponse = $"Deal! {p.Name} signs for {Money.Format(cmd.Fee)} on {Money.Format(cmd.Wage)} p/a.";
                GameLog.Event(World.Calendar.Today, $"pazarlık ANLAŞMA ({club.Name} ← {p.Name}) tur {n.Round}: {Money.Format(cmd.Fee)} + {Money.Format(cmd.Wage)}/yıl (beklenti {Money.Format(n.FeeAsk)}/{Money.Format(n.WageAsk)}; {from?.Name ?? "serbest"})");
                return CommandResult.Success(n.LastResponse);
            }
            // Sabır bitti mi?
            if (n.Round >= n.Patience)
            {
                n.Status = NegotiationStatus.WalkedAway;
                n.LastResponse = $"{(n.ClubAgreed ? p.Name + "'s agent" : who)} lost patience after {n.Round} rounds and walked away for good.";
                st.Wish.Remove(p.Id); club.RefusedPlayerIds.Add(p.Id);
                GameLog.Event(World.Calendar.Today, $"pazarlık ({club.Name} → {p.Name}) tur {n.Round}: sabır bitti → masadan kalktı");
                return CommandResult.Success(n.LastResponse);
            }
            // Karşı teklif: beklenti biraz yumuşar (taban: değerin / model maaşın %90'ı)
            double soft = 1 - c.NegSoftenPct / 100.0;
            n.FeeAsk = Math.Max(Money.RoundStep((long)Math.Round(p.Value * 0.9)), Money.RoundStep((long)Math.Round(n.FeeAsk * soft)));
            n.WageAsk = Math.Max(Rating.WageModel.Round((long)Math.Round(Rating.WageModel.Estimate(p) * 0.9)), Rating.WageModel.Round((long)Math.Round(n.WageAsk * soft)));
            // Karşı teklif teklifin üstünde olmalı (yumuşama teklifin altına inerse bir adım üstü istenir)
            if (!n.ClubAgreed && n.FeeAsk <= cmd.Fee) n.FeeAsk = cmd.Fee + Money.Step;
            if (!n.PlayerAgreed && n.WageAsk <= cmd.Wage) n.WageAsk = Rating.WageModel.Round(cmd.Wage + Math.Max(10_000, cmd.Wage / 50));
            n.CounterFee = n.ClubAgreed ? 0 : n.FeeAsk; n.CounterWage = n.PlayerAgreed ? 0 : n.WageAsk;
            string parts = (n.ClubAgreed ? "" : $"{who} wants {Money.Format(n.CounterFee)}") + (!n.ClubAgreed && !n.PlayerAgreed ? "; " : "") + (n.PlayerAgreed ? "" : $"{p.Name} asks {Money.Format(n.CounterWage)} p/a");
            n.LastResponse = $"Counter-offer: {parts}." + (n.ClubAgreed ? " The club accepts your fee." : "") + (n.PlayerAgreed ? " The player accepts your wage." : "");
            GameLog.Event(World.Calendar.Today, $"pazarlık ({club.Name} → {p.Name}) tur {n.Round}: {Money.Format(cmd.Fee)}/{Money.Format(cmd.Wage)} → karşı {Money.Format(n.CounterFee)}/{Money.Format(n.CounterWage)}");
            return CommandResult.Success(n.LastResponse);
        }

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

        // ---- Draft kapanışı: ikame oyuncular, kayıt, raporlar ----
        /// <summary>Lig kulüplerinden alınan her oyuncunun yerine eşdeğer bir oyuncu (aynı mevki, OVR ±2, lig dışı kulüpten) konur; draft kapanır.</summary>
        private void FinishDraft()
        {
            var d = World.Draft;
            GameLog.Section("Kuruluş draft'ı — kapanış ve ikameler");
            var rng = new Random(unchecked(World.Settings.Seed * 13 + 77));
            var taken = new HashSet<int>(d.Transfers.Select(t => t.PlayerId));
            foreach (var t in d.Transfers)
            {
                var from = t.FromClubId.HasValue ? World.GetClub(t.FromClubId.Value) : null;
                if (from == null || !from.InSuperLig || from.IsHuman) continue;
                var gone = World.GetPlayer(t.PlayerId);
                var cands = World.Players.Where(x => x.ClubId.HasValue && !taken.Contains(x.Id) && x.Position == gone.Position && Math.Abs(x.Ovr - gone.Ovr) <= 2)
                    .Where(x => { var cl = World.GetClub(x.ClubId.Value); return !cl.InSuperLig && !cl.IsHuman; })
                    .OrderBy(x => Math.Abs(x.Ovr - gone.Ovr)).ThenBy(_ => rng.Next()).ToList();
                var rep = cands.FirstOrDefault(x => Math.Abs(x.Age - gone.Age) <= 4) ?? cands.FirstOrDefault();
                if (rep == null) { GameLog.Line($"  {from.Name}: {gone.Name} ({gone.Position} {gone.Ovr}) için ikame bulunamadı"); continue; }
                var repFrom = World.GetClub(rep.ClubId.Value);
                World.MovePlayer(rep, from); taken.Add(rep.Id); t.ReplacementId = rep.Id;
                GameLog.Line($"  {from.Name}: {gone.Name} ({gone.Position} {gone.Ovr}) → yerine {rep.Name} ({rep.Position} {rep.Ovr}, {repFrom.Name})");
            }
            d.Stage = DraftStage.Done; d.Resolved = true; d.Active = false;
            for (int s = 0; s < World.HumanSeats; s++)
            {
                if (!SeatOccupied[s]) continue;
                var club = World.GetHumanClub(s);
                var mine = d.Transfers.Where(t => t.Seat == s).ToList();
                int n = club.PlayerIds.Count;
                Post(s, InboxKind.Board, "Draft complete — welcome to the squad",
                    $"You signed {mine.Count} players ({mine.Count(t => t.Auction)} at auction, {mine.Count(t => !t.Auction)} by negotiation) for {Money.Format(mine.Sum(t => t.Fee))}. Squad: {n} players; transfer budget {Money.Format(club.TransferBudget)}. " +
                    (n < 18 ? "Your squad is short — sign free agents or buy in the transfer window before the season starts. " : "") + "Set your line-up on the Squad page (Quick Pick) and press Continue.");
            }
            GameLog.Event(World.Calendar.Today, "draft KAPANDI: " + string.Join("; ", Enumerable.Range(0, World.HumanSeats).Where(s => SeatOccupied[s]).Select(s => $"{World.GetHumanClub(s).Name} {World.GetHumanClub(s).PlayerIds.Count} oyuncu, kasa {Money.Format(World.GetHumanClub(s).TransferBudget)}")));
        }

        private void AdvanceDay()
        {
            for (int s = 0; s < World.HumanSeats; s++) _ready[s] = false;
            World.Calendar.AdvanceDay();
            GameLog.Event(World.Calendar.Today, $"gün ilerledi → gün {World.Calendar.DayIndex}");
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
