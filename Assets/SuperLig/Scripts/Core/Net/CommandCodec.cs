using System;
using System.IO;
using System.Text;
using SuperLig.Core.Commands;

namespace SuperLig.Core.Net
{
    /// <summary>
    /// Komutların ikili kodlaması (ağ): tür etiketi + koltuk + alanlar. Her komut türü burada listelenir; yeni komut eklenince buraya da eklenir
    /// (eksikse kodlama NotSupportedException atar — ağ testinde hemen görünür).
    /// </summary>
    public static class CommandCodec
    {
        internal static void WriteEdits(BinaryWriter w, Model.LineupEdit[] edits)
        {
            if (edits == null || edits.Length > MatchLineupCommand.MaxEdits) throw new InvalidDataException("Kadro işlemi sayısı");
            w.Write(edits.Length);
            foreach (var edit in edits) { w.Write(edit.Kind); w.Write(edit.A); w.Write(edit.B); }
        }

        internal static Model.LineupEdit[] ReadEdits(BinaryReader r)
        {
            int n = r.ReadInt32();
            if (n < 0 || n > MatchLineupCommand.MaxEdits) throw new InvalidDataException("Kadro işlemi sayısı");
            var edits = new Model.LineupEdit[n];
            for (int i = 0; i < n; i++) edits[i] = new Model.LineupEdit(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
            return edits;
        }

        private enum Tag : byte
        {
            Continue = 1, CancelContinue, SetManagerName, SetupClub, SetBudget, SetupDone, DraftToggle, DraftPicksSubmit, DraftSubmit, AuctionBid,
            NegotiateOffer, NegotiateDrop, NegotiationDone, LoanDecide, SignToggle, SignYears, SignSubmit, Lineup, Tactic, ScoutPlayer, Loan, Training, IndividualTraining, Friendly, InboxReply, Shortlist, ContractOffer, TransferWithdraw, MatchSub, MatchTactic, MatchInstructions, MatchMove, TrainingPlan, MatchReady, TicketPrice, MatchBonus, MatchProgress, SquadMove, MatchShout, AutoPlay, SeasonTicket, TransferList, Registration, Staff, MatchTakeover, SeatAi, TrainingPlanRepeat, RegisterFormation, MatchWatch, TransferBid, TransferBidRespond, TransferBidWithdraw, OfferToClubs, TransferConfirm,
            LoanBid, LoanBidRespond, LoanBidWithdraw, LoanEnd, Kit, SetPiece, InboxRead, MatchWithdraw, Holiday, DraftImport, IndividualAuto, ScoutJob, CoachJob, MatchShootoutOrder, MatchLineup
        }

        /// <summary>Kimlik listesi (sayı + kimlikler): en çok max kimlik yazılır; okurken sınırı aşan sayı bozuk veri sayılır.</summary>
        private static void WriteIds(BinaryWriter w, int[] ids, int max)
        {
            int n = Math.Min(max, ids?.Length ?? 0);
            w.Write(n); for (int i = 0; i < n; i++) w.Write(ids[i]);
        }
        private static int[] ReadIds(BinaryReader r, int max)
        {
            int n = r.ReadInt32();
            if (n < 0 || n > max) throw new InvalidDataException("kimlik listesi sınırı aşıyor: " + n);
            var ids = new int[n]; for (int i = 0; i < n; i++) ids[i] = r.ReadInt32();
            return ids;
        }

        /// <summary>Teklif şartları (Model.BidTerms; kayıt ve ağ aynı biçimi kullanır): var mı, bonservis, kalemler (tür, tutar, sayı, yüzde, ay, başarı).
        /// legacyLocks: kilit alanlarını taşıyan kayıt sürümü okunuyor (v87–v92: bonservis kilidi, pazarlıksız işareti, kalem kilidi — okunur, kullanılmaz).</summary>
        public static void WriteLoanTerms(BinaryWriter w, SuperLig.Core.Model.LoanTerms t)
        {
            w.Write(t != null); if (t == null) return;
            w.Write(t.PlayingFee); w.Write(t.UnusedFee); w.Write(t.PlayingWagePct); w.Write(t.UnusedWagePct); w.Write((byte)t.Duration); w.Write((byte)t.PlayingTime); w.Write(t.PreferredPosition);
            w.Write(t.CupMatches); w.Write(t.AgainstOwnTeam); w.Write(t.Recall); w.Write(t.NoTermination);
        }
        /// <summary>Kiralık şartları (Model.LoanTerms; kayıt ve ağ aynı biçimi kullanır).</summary>
        public static SuperLig.Core.Model.LoanTerms ReadLoanTerms(BinaryReader r)
        {
            if (!r.ReadBoolean()) return null;
            var t = new SuperLig.Core.Model.LoanTerms { PlayingFee = r.ReadInt64(), UnusedFee = r.ReadInt64(), PlayingWagePct = r.ReadInt32(), UnusedWagePct = r.ReadInt32(), Duration = (SuperLig.Core.Model.LoanDuration)r.ReadByte(), PlayingTime = (SuperLig.Core.Model.LoanPlayingTime)r.ReadByte(), PreferredPosition = r.ReadInt32() };
            t.CupMatches = r.ReadBoolean(); t.AgainstOwnTeam = r.ReadBoolean(); t.Recall = r.ReadBoolean(); t.NoTermination = r.ReadBoolean();
            return t;
        }
        public static void WriteTerms(BinaryWriter w, SuperLig.Core.Model.BidTerms t)
        {
            w.Write(t != null); if (t == null) return;
            w.Write(t.Fee); w.Write((byte)Math.Min(255, t.Items.Count));
            for (int i = 0; i < t.Items.Count && i < 255; i++) { var it = t.Items[i]; w.Write((byte)it.Kind); w.Write(it.Amount); w.Write(it.N); w.Write(it.Pct); w.Write(it.Months); w.Write(it.Achievement); }
        }
        public static SuperLig.Core.Model.BidTerms ReadTerms(BinaryReader r, bool legacyLocks = false)
        {
            if (!r.ReadBoolean()) return null;
            var t = new SuperLig.Core.Model.BidTerms { Fee = r.ReadInt64() }; if (legacyLocks) { r.ReadBoolean(); r.ReadBoolean(); }
            int n = r.ReadByte();
            for (int i = 0; i < n; i++)
            {
                t.Items.Add(new SuperLig.Core.Model.BidItem { Kind = (SuperLig.Core.Model.BidItemKind)r.ReadByte(), Amount = r.ReadInt64(), N = r.ReadInt32(), Pct = r.ReadInt32(), Months = r.ReadInt32(), Achievement = r.ReadInt32() });
                if (legacyLocks) r.ReadBoolean();
            }
            return t;
        }

        /// <summary>Sözleşme kalemleri (Model.ContractItem; kayıt ve ağ aynı biçimi kullanır): sayı, her kalemde tür, tutar, sayı / yüzde, sayaç.
        /// legacyLock: kalem kilidini taşıyan kayıt sürümü okunuyor (v92 — okunur, kullanılmaz).</summary>
        public static void WriteContractItems(BinaryWriter w, System.Collections.Generic.List<SuperLig.Core.Model.ContractItem> items)
        {
            int n = items == null ? 0 : Math.Min(255, items.Count); w.Write((byte)n);
            for (int i = 0; i < n; i++) { var it = items[i]; w.Write((byte)it.Kind); w.Write(it.Amount); w.Write(it.N); w.Write(it.Count); }
        }
        public static System.Collections.Generic.List<SuperLig.Core.Model.ContractItem> ReadContractItems(BinaryReader r, bool legacyLock = false)
        {
            var list = new System.Collections.Generic.List<SuperLig.Core.Model.ContractItem>(); int n = r.ReadByte();
            for (int i = 0; i < n; i++)
            {
                list.Add(new SuperLig.Core.Model.ContractItem { Kind = (SuperLig.Core.Model.ContractItemKind)r.ReadByte(), Amount = r.ReadInt64(), N = r.ReadInt32(), Count = r.ReadInt32() });
                if (legacyLock) r.ReadBoolean();
            }
            return list;
        }
        /// <summary>Sözleşme şartları (Model.ContractOffer): var mı, maaş, süre, imza parası, menajer ücreti, kalemler.
        /// legacy: kilit alanlarını taşıyan kayıt sürümü okunuyor — 1 = v91 (maaş, imza parası ve menajer ücreti kilidi), 2 = v92 (ayrıca kalem kilidi); okunur, kullanılmaz.</summary>
        public static void WriteContract(BinaryWriter w, SuperLig.Core.Model.ContractOffer t)
        {
            w.Write(t != null); if (t == null) return;
            w.Write(t.Wage); w.Write(t.Years); w.Write(t.SigningFee); w.Write(t.AgentFee);
            WriteContractItems(w, t.Items);
        }
        public static SuperLig.Core.Model.ContractOffer ReadContract(BinaryReader r, int legacy = 0)
        {
            if (!r.ReadBoolean()) return null;
            var t = new SuperLig.Core.Model.ContractOffer();
            t.Wage = r.ReadInt64(); if (legacy > 0) r.ReadBoolean();
            t.Years = r.ReadInt32();
            t.SigningFee = r.ReadInt64(); if (legacy > 0) r.ReadBoolean();
            t.AgentFee = r.ReadInt64(); if (legacy > 0) r.ReadBoolean();
            t.Items = ReadContractItems(r, legacy >= 2);
            return t;
        }

        public static byte[] Encode(Command c)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, Encoding.UTF8, true)) Write(w, c);
            return ms.ToArray();
        }

        public static Command Decode(byte[] bytes)
        {
            using var ms = new MemoryStream(bytes);
            using var r = new BinaryReader(ms, Encoding.UTF8);
            return Read(r);
        }

        private static void Str(BinaryWriter w, string s) => w.Write(s ?? "");

        public static void Write(BinaryWriter w, Command c)
        {
            switch (c)
            {
                case ContinueCommand _: w.Write((byte)Tag.Continue); w.Write(c.Seat); break;
                case CancelContinueCommand _: w.Write((byte)Tag.CancelContinue); w.Write(c.Seat); break;
                case SetManagerNameCommand x: w.Write((byte)Tag.SetManagerName); w.Write(c.Seat); Str(w, x.ManagerName); Str(w, x.ClubName); break;
                case SetupClubCommand x: w.Write((byte)Tag.SetupClub); w.Write(c.Seat); Str(w, x.ManagerName); Str(w, x.ClubName); Str(w, x.ShortName); Str(w, x.PrimaryColor); Str(w, x.SecondaryColor); Str(w, x.StadiumName); Str(w, x.BadgeId); break;
                case SetBudgetCommand x: w.Write((byte)Tag.SetBudget); w.Write(c.Seat); w.Write(x.Staff); break;
                case SetupDoneCommand _: w.Write((byte)Tag.SetupDone); w.Write(c.Seat); break;
                case DraftToggleCommand x: w.Write((byte)Tag.DraftToggle); w.Write(c.Seat); w.Write(x.PlayerId); break;
                case IndividualAutoCommand x: w.Write((byte)Tag.IndividualAuto); w.Write(c.Seat); WriteIds(w, x.PlayerIds, IndividualAutoCommand.MaxPlayers); break;
                case DraftImportCommand x: w.Write((byte)Tag.DraftImport); w.Write(c.Seat); WriteIds(w, x.Wish, DraftImportCommand.MaxWish); WriteIds(w, x.Shortlist, DraftImportCommand.MaxShortlist); break;
                case DraftPicksSubmitCommand _: w.Write((byte)Tag.DraftPicksSubmit); w.Write(c.Seat); break;
                case DraftSubmitCommand _: w.Write((byte)Tag.DraftSubmit); w.Write(c.Seat); break;
                case AuctionBidCommand x: w.Write((byte)Tag.AuctionBid); w.Write(c.Seat); w.Write(x.Amount); w.Write(x.Pass); break;
                case NegotiateOfferCommand x: w.Write((byte)Tag.NegotiateOffer); w.Write(c.Seat); w.Write(x.PlayerId); w.Write(x.Fee); w.Write(x.Wage); break;
                case NegotiateDropCommand x: w.Write((byte)Tag.NegotiateDrop); w.Write(c.Seat); w.Write(x.PlayerId); break;
                case NegotiationDoneCommand _: w.Write((byte)Tag.NegotiationDone); w.Write(c.Seat); break;
                case LoanDecideCommand x: w.Write((byte)Tag.LoanDecide); w.Write(c.Seat); w.Write(x.Amount); w.Write(x.Term); break;
                case SignToggleCommand x: w.Write((byte)Tag.SignToggle); w.Write(c.Seat); w.Write(x.PlayerId); break;
                case SignYearsCommand x: w.Write((byte)Tag.SignYears); w.Write(c.Seat); w.Write(x.PlayerId); w.Write(x.Years); break;
                case SignSubmitCommand _: w.Write((byte)Tag.SignSubmit); w.Write(c.Seat); break;
                case LineupCommand x: w.Write((byte)Tag.Lineup); w.Write(c.Seat); w.Write((int)x.Op); w.Write(x.PlayerId); w.Write(x.OtherId); Str(w, x.Slot); Str(w, x.Formation); break;
                case TacticCommand x: w.Write((byte)Tag.Tactic); w.Write(c.Seat); w.Write((int)x.Op); w.Write(x.Slot); Str(w, x.Style); Str(w, x.Mentality); w.Write(x.Instr); w.Write(x.Level); break;
                case ScoutPlayerCommand x: w.Write((byte)Tag.ScoutPlayer); w.Write(c.Seat); w.Write(x.PlayerId); w.Write((int)x.Mode); w.Write(x.ScoutId); w.Write(x.Replace); break;
                case ScoutJobCommand x:
                    w.Write((byte)Tag.ScoutJob); w.Write(c.Seat); w.Write((int)x.Job); w.Write(x.ScoutId); w.Write(x.Replace); w.Write(x.Weeks); WriteIds(w, x.Positions, 16);
                    w.Write(x.AgeMin); w.Write(x.AgeMax); w.Write(x.CaMin); w.Write(x.CaMax); w.Write(x.PaMin); w.Write(x.PaMax); w.Write(x.MaxFee); w.Write(x.Contract); w.Write(x.Region); w.Write(x.RegionKey ?? ""); break;
                case CoachJobCommand x: w.Write((byte)Tag.CoachJob); w.Write(c.Seat); w.Write((byte)x.Op); w.Write(x.StaffId); w.Write((byte)x.Job); w.Write(x.On); break;
                case LoanCommand x: w.Write((byte)Tag.Loan); w.Write(c.Seat); w.Write((int)x.Op); w.Write(x.Amount); w.Write(x.Term); w.Write(x.LoanId); break;
                case InboxReplyCommand x: w.Write((byte)Tag.InboxReply); w.Write(c.Seat); w.Write(x.MessageIndex); w.Write(x.Yes); break;
                case FriendlyCommand x: w.Write((byte)Tag.Friendly); w.Write(c.Seat); w.Write(x.OpponentClubId); w.Write(x.Day); w.Write(x.Home); w.Write(x.Cancel); break;
                case ShortlistCommand x: w.Write((byte)Tag.Shortlist); w.Write(c.Seat); w.Write(x.PlayerId); w.Write(x.Add); break;
                case ContractOfferCommand x: w.Write((byte)Tag.ContractOffer); w.Write(c.Seat); w.Write(x.PlayerId); w.Write(x.AcceptCounter); WriteContract(w, x.Terms); break;
                case TransferWithdrawCommand x: w.Write((byte)Tag.TransferWithdraw); w.Write(c.Seat); w.Write(x.PlayerId); break;
                case TransferBidCommand x: w.Write((byte)Tag.TransferBid); w.Write(c.Seat); w.Write(x.PlayerId); w.Write(x.AcceptCounter); WriteTerms(w, x.Terms); break;
                case TransferBidRespondCommand x: w.Write((byte)Tag.TransferBidRespond); w.Write(c.Seat); w.Write(x.BidId); w.Write(x.Action); WriteTerms(w, x.Terms); break;
                case TransferBidWithdrawCommand x: w.Write((byte)Tag.TransferBidWithdraw); w.Write(c.Seat); w.Write(x.BidId); break;
                case MatchLineupCommand x:
                    w.Write((byte)Tag.MatchLineup); w.Write(c.Seat); w.Write(x.MatchKey ?? ""); w.Write(x.Chain);
                    w.Write(x.RequestId.ToByteArray()); w.Write(x.Cancel); WriteEdits(w, x.Edits); break;
                case MatchSubCommand x: w.Write((byte)Tag.MatchSub); w.Write(c.Seat); w.Write(x.MatchKey ?? ""); w.Write(x.Chain); w.Write(x.OutId); w.Write(x.InId); w.Write(x.RequestId.ToByteArray()); break;
                case MatchShootoutOrderCommand x: w.Write((byte)Tag.MatchShootoutOrder); w.Write(c.Seat); w.Write(x.MatchKey ?? ""); w.Write(x.Chain); WriteIds(w, x.PlayerIds, MatchShootoutOrderCommand.MaxPlayers); break;
                case MatchWithdrawCommand x: w.Write((byte)Tag.MatchWithdraw); w.Write(c.Seat); w.Write(x.MatchKey ?? ""); w.Write(x.Chain); w.Write(x.PlayerId); w.Write(x.RequestId.ToByteArray()); break;
                case MatchTacticCommand x: w.Write((byte)Tag.MatchTactic); w.Write(c.Seat); w.Write(x.MatchKey ?? ""); w.Write(x.Chain); w.Write(x.Style); w.Write(x.Mentality); w.Write(x.Preset); break;
                case MatchInstructionsCommand x: w.Write((byte)Tag.MatchInstructions); w.Write(c.Seat); w.Write(x.MatchKey ?? ""); w.Write(x.Chain); w.Write(x.Packed); break;   // Packed: long
                case MatchMoveCommand x: w.Write((byte)Tag.MatchMove); w.Write(c.Seat); w.Write(x.MatchKey ?? ""); w.Write(x.Chain); w.Write(x.PlayerId); w.Write(x.Slot ?? ""); break;
                case MatchShoutCommand x: w.Write((byte)Tag.MatchShout); w.Write(c.Seat); w.Write(x.MatchKey ?? ""); w.Write(x.Chain); w.Write(x.Shout); break;
                case AutoPlayCommand x: w.Write((byte)Tag.AutoPlay); w.Write(c.Seat); w.Write(x.On); break;
                case MatchWatchCommand x: w.Write((byte)Tag.MatchWatch); w.Write(c.Seat); w.Write(x.MatchKey ?? ""); break;
                case RegisterFormationCommand x: w.Write((byte)Tag.RegisterFormation); w.Write(c.Seat); w.Write(x.Name ?? ""); break;
                case TrainingPlanRepeatCommand x: w.Write((byte)Tag.TrainingPlanRepeat); w.Write(c.Seat); w.Write(x.WeekStart); w.Write(x.To); break;
                case TrainingPlanCommand x: w.Write((byte)Tag.TrainingPlan); w.Write(c.Seat); w.Write(x.Day); w.Write((byte)x.Half); w.Write((byte)x.Work); w.Write((sbyte)x.Form); w.Write((sbyte)x.Style); w.Write((sbyte)x.Ment); w.Write((sbyte)x.Src); break;
                case MatchReadyCommand _: w.Write((byte)Tag.MatchReady); w.Write(c.Seat); break;
                case TicketPriceCommand x: w.Write((byte)Tag.TicketPrice); w.Write(c.Seat); Str(w, x.Section); w.Write(x.Price); break;
                case MatchBonusCommand x: w.Write((byte)Tag.MatchBonus); w.Write(c.Seat); w.Write(x.Amount); break;
                case SeasonTicketCommand x: w.Write((byte)Tag.SeasonTicket); w.Write(c.Seat); w.Write(x.DiscountPct); break;
                case TransferListCommand x: w.Write((byte)Tag.TransferList); w.Write(c.Seat); w.Write(x.PlayerId); w.Write(x.Listed); w.Write(x.AskingPrice); w.Write(x.Loan); break;
                case OfferToClubsCommand x: w.Write((byte)Tag.OfferToClubs); w.Write(c.Seat); w.Write(x.PlayerId); w.Write(x.Price); break;
                case TransferConfirmCommand x: w.Write((byte)Tag.TransferConfirm); w.Write(c.Seat); w.Write(x.PlayerId); w.Write(x.Action); break;
                case LoanBidCommand x: w.Write((byte)Tag.LoanBid); w.Write(c.Seat); w.Write(x.PlayerId); w.Write(x.AcceptCounter); WriteLoanTerms(w, x.Terms); break;
                case LoanBidRespondCommand x: w.Write((byte)Tag.LoanBidRespond); w.Write(c.Seat); w.Write(x.BidId); w.Write(x.Action); WriteLoanTerms(w, x.Terms); break;
                case LoanBidWithdrawCommand x: w.Write((byte)Tag.LoanBidWithdraw); w.Write(c.Seat); w.Write(x.BidId); break;
                case LoanEndCommand x: w.Write((byte)Tag.LoanEnd); w.Write(c.Seat); w.Write(x.LoanId); break;
                case RegistrationCommand x: w.Write((byte)Tag.Registration); w.Write(c.Seat); w.Write(x.List); w.Write(x.PlayerId); w.Write(x.Register); w.Write(x.AutoFill); w.Write(x.Ids == null ? -1 : x.Ids.Length); if (x.Ids != null) foreach (var id in x.Ids) w.Write(id); break;
                case StaffCommand x: w.Write((byte)Tag.Staff); w.Write(c.Seat); w.Write((int)x.Op); w.Write(x.StaffId); break;
                case MatchProgressCommand x: w.Write((byte)Tag.MatchProgress); w.Write(c.Seat); Str(w, x.MatchKey); w.Write(x.Chain); w.Write(x.Clock); w.Write(x.Paused); w.Write(x.ScreenMs); w.Write(x.Rate); w.Write(x.Want); break;
                case MatchTakeoverCommand x: w.Write((byte)Tag.MatchTakeover); w.Write(c.Seat); Str(w, x.MatchKey); w.Write(x.Chain); break;
                case SeatAiCommand x: w.Write((byte)Tag.SeatAi); w.Write(c.Seat); w.Write(x.TargetSeat); w.Write(x.On); break;
                case HolidayCommand x: w.Write((byte)Tag.Holiday); w.Write(c.Seat); w.Write(x.On); w.Write(x.UntilTicks); w.Write((byte)x.Offers); w.Write(x.ListedOnly); w.Write(x.UseTactics); w.Write(x.UseSelection); break;
                case SquadMoveCommand x: w.Write((byte)Tag.SquadMove); w.Write(c.Seat); w.Write(x.PlayerId); w.Write(x.ToYouth); break;
                case KitCommand x: w.Write((byte)Tag.Kit); w.Write(c.Seat); w.Write(x.Away); w.Write((byte)x.Style); break;
                case InboxReadCommand x: w.Write((byte)Tag.InboxRead); w.Write(c.Seat); w.Write(x.MessageIndex); w.Write(x.DateTicks); w.Write(x.TitleHash); break;
                case SetPieceCommand x: { w.Write((byte)Tag.SetPiece); w.Write(c.Seat); w.Write((byte)x.Kind); int n = x.PlayerIds?.Length ?? 0; w.Write(n); for (int i = 0; i < n; i++) w.Write(x.PlayerIds[i]); break; }
                case IndividualTrainingCommand x: w.Write((byte)Tag.IndividualTraining); w.Write(c.Seat); w.Write(x.PlayerId); w.Write((byte)x.Target); w.Write(x.NewPosition.HasValue); if (x.NewPosition.HasValue) w.Write((int)x.NewPosition.Value); w.Write(x.FocusAttr.HasValue); if (x.FocusAttr.HasValue) w.Write((int)x.FocusAttr.Value); w.Write(x.RestDays); break;
                case TrainingCommand x: w.Write((byte)Tag.Training); w.Write(c.Seat); int nd = x.Days?.Length ?? 0; w.Write(nd); for (int i = 0; i < nd; i++) { w.Write(x.Days[i]); w.Write((byte)x.Am[i]); w.Write((byte)x.Pm[i]); } break;
                default: throw new NotSupportedException("ağ kodlaması yok: " + c.GetType().Name);
            }
        }

        public static Command Read(BinaryReader r)
        {
            var tag = (Tag)r.ReadByte();
            int seat = r.ReadInt32();
            Command c;
            switch (tag)
            {
                case Tag.Continue: c = new ContinueCommand(); break;
                case Tag.CancelContinue: c = new CancelContinueCommand(); break;
                case Tag.SetManagerName: c = new SetManagerNameCommand { ManagerName = r.ReadString(), ClubName = r.ReadString() }; break;
                case Tag.SetupClub: c = new SetupClubCommand { ManagerName = r.ReadString(), ClubName = r.ReadString(), ShortName = r.ReadString(), PrimaryColor = r.ReadString(), SecondaryColor = r.ReadString(), StadiumName = r.ReadString(), BadgeId = r.ReadString() }; break;
                case Tag.SetBudget: c = new SetBudgetCommand { Staff = r.ReadInt64() }; break;
                case Tag.SetupDone: c = new SetupDoneCommand(); break;
                case Tag.DraftToggle: c = new DraftToggleCommand { PlayerId = r.ReadInt32() }; break;
                case Tag.IndividualAuto: c = new IndividualAutoCommand { PlayerIds = ReadIds(r, IndividualAutoCommand.MaxPlayers) }; break;
                case Tag.DraftImport: c = new DraftImportCommand { Wish = ReadIds(r, DraftImportCommand.MaxWish), Shortlist = ReadIds(r, DraftImportCommand.MaxShortlist) }; break;
                case Tag.DraftPicksSubmit: c = new DraftPicksSubmitCommand(); break;
                case Tag.DraftSubmit: c = new DraftSubmitCommand(); break;
                case Tag.AuctionBid: c = new AuctionBidCommand { Amount = r.ReadInt64(), Pass = r.ReadBoolean() }; break;
                case Tag.NegotiateOffer: c = new NegotiateOfferCommand { PlayerId = r.ReadInt32(), Fee = r.ReadInt64(), Wage = r.ReadInt64() }; break;
                case Tag.NegotiateDrop: c = new NegotiateDropCommand { PlayerId = r.ReadInt32() }; break;
                case Tag.NegotiationDone: c = new NegotiationDoneCommand(); break;
                case Tag.LoanDecide: c = new LoanDecideCommand { Amount = r.ReadInt64(), Term = r.ReadInt32() }; break;
                case Tag.SignToggle: c = new SignToggleCommand { PlayerId = r.ReadInt32() }; break;
                case Tag.SignYears: c = new SignYearsCommand { PlayerId = r.ReadInt32(), Years = r.ReadInt32() }; break;
                case Tag.SignSubmit: c = new SignSubmitCommand(); break;
                case Tag.Lineup: c = new LineupCommand { Op = (LineupOp)r.ReadInt32(), PlayerId = r.ReadInt32(), OtherId = r.ReadInt32(), Slot = r.ReadString(), Formation = r.ReadString() }; break;
                case Tag.Tactic: c = new TacticCommand { Op = (TacticOp)r.ReadInt32(), Slot = r.ReadInt32(), Style = r.ReadString(), Mentality = r.ReadString(), Instr = r.ReadInt32(), Level = r.ReadInt32() }; break;
                case Tag.ScoutPlayer: c = new ScoutPlayerCommand { PlayerId = r.ReadInt32(), Mode = (ScoutMode)r.ReadInt32(), ScoutId = r.ReadInt32(), Replace = r.ReadBoolean() }; break;
                case Tag.ScoutJob:
                    c = new ScoutJobCommand { Job = (ScoutJobAction)r.ReadInt32(), ScoutId = r.ReadInt32(), Replace = r.ReadBoolean(), Weeks = r.ReadInt32(), Positions = ReadIds(r, 16),
                        AgeMin = r.ReadInt32(), AgeMax = r.ReadInt32(), CaMin = r.ReadInt32(), CaMax = r.ReadInt32(), PaMin = r.ReadInt32(), PaMax = r.ReadInt32(), MaxFee = r.ReadInt64(), Contract = r.ReadInt32(), Region = r.ReadInt32(), RegionKey = r.ReadString() };
                    break;
                case Tag.CoachJob: c = new CoachJobCommand { Op = (CoachJobOp)r.ReadByte(), StaffId = r.ReadInt32(), Job = r.ReadByte(), On = r.ReadBoolean() }; break;
                case Tag.Loan: c = new LoanCommand { Op = (LoanOp)r.ReadInt32(), Amount = r.ReadInt64(), Term = r.ReadInt32(), LoanId = r.ReadInt32() }; break;
                case Tag.InboxReply: c = new InboxReplyCommand { MessageIndex = r.ReadInt32(), Yes = r.ReadBoolean() }; break;
                case Tag.Friendly: c = new FriendlyCommand { OpponentClubId = r.ReadInt32(), Day = r.ReadInt32(), Home = r.ReadBoolean(), Cancel = r.ReadBoolean() }; break;
                case Tag.Shortlist: c = new ShortlistCommand { PlayerId = r.ReadInt32(), Add = r.ReadBoolean() }; break;
                case Tag.ContractOffer: c = new ContractOfferCommand { PlayerId = r.ReadInt32(), AcceptCounter = r.ReadBoolean(), Terms = ReadContract(r) }; break;
                case Tag.TransferWithdraw: c = new TransferWithdrawCommand { PlayerId = r.ReadInt32() }; break;
                case Tag.TransferBid: c = new TransferBidCommand { PlayerId = r.ReadInt32(), AcceptCounter = r.ReadBoolean(), Terms = ReadTerms(r) }; break;
                case Tag.TransferBidRespond: c = new TransferBidRespondCommand { BidId = r.ReadInt32(), Action = r.ReadInt32(), Terms = ReadTerms(r) }; break;
                case Tag.TransferBidWithdraw: c = new TransferBidWithdrawCommand { BidId = r.ReadInt32() }; break;
                case Tag.MatchLineup:
                    c = new MatchLineupCommand { MatchKey = r.ReadString(), Chain = r.ReadInt32(),
                        RequestId = new Guid(r.ReadBytes(16)), Cancel = r.ReadBoolean(), Edits = ReadEdits(r) }; break;
                case Tag.MatchSub: c = new MatchSubCommand { MatchKey = r.ReadString(), Chain = r.ReadInt32(), OutId = r.ReadInt32(), InId = r.ReadInt32(), RequestId = new Guid(r.ReadBytes(16)) }; break;
                case Tag.MatchShootoutOrder: c = new MatchShootoutOrderCommand { MatchKey = r.ReadString(), Chain = r.ReadInt32(), PlayerIds = ReadIds(r, MatchShootoutOrderCommand.MaxPlayers) }; break;
                case Tag.MatchWithdraw: c = new MatchWithdrawCommand { MatchKey = r.ReadString(), Chain = r.ReadInt32(), PlayerId = r.ReadInt32(), RequestId = new Guid(r.ReadBytes(16)) }; break;
                case Tag.MatchTactic: c = new MatchTacticCommand { MatchKey = r.ReadString(), Chain = r.ReadInt32(), Style = r.ReadInt32(), Mentality = r.ReadInt32(), Preset = r.ReadInt32() }; break;
                case Tag.MatchInstructions: c = new MatchInstructionsCommand { MatchKey = r.ReadString(), Chain = r.ReadInt32(), Packed = r.ReadInt64() }; break;
                case Tag.MatchMove: c = new MatchMoveCommand { MatchKey = r.ReadString(), Chain = r.ReadInt32(), PlayerId = r.ReadInt32(), Slot = r.ReadString() }; break;
                case Tag.MatchShout: c = new MatchShoutCommand { MatchKey = r.ReadString(), Chain = r.ReadInt32(), Shout = r.ReadInt32() }; break;
                case Tag.AutoPlay: c = new AutoPlayCommand { On = r.ReadBoolean() }; break;
                case Tag.MatchWatch: c = new MatchWatchCommand { MatchKey = r.ReadString() }; break;
                case Tag.RegisterFormation: c = new RegisterFormationCommand { Name = r.ReadString() }; break;
                case Tag.TrainingPlanRepeat: c = new TrainingPlanRepeatCommand { WeekStart = r.ReadInt32(), To = r.ReadInt32() }; break;
                case Tag.TrainingPlan: c = new TrainingPlanCommand { Day = r.ReadInt32(), Half = r.ReadByte(), Work = r.ReadByte(), Form = r.ReadSByte(), Style = r.ReadSByte(), Ment = r.ReadSByte(), Src = r.ReadSByte() }; break;
                case Tag.MatchReady: c = new MatchReadyCommand(); break;
                case Tag.TicketPrice: c = new TicketPriceCommand { Section = r.ReadString(), Price = r.ReadInt32() }; break;
                case Tag.MatchBonus: c = new MatchBonusCommand { Amount = r.ReadInt64() }; break;
                case Tag.SeasonTicket: c = new SeasonTicketCommand { DiscountPct = r.ReadInt32() }; break;
                case Tag.TransferList: c = new TransferListCommand { PlayerId = r.ReadInt32(), Listed = r.ReadBoolean(), AskingPrice = r.ReadInt64(), Loan = r.ReadBoolean() }; break;
                case Tag.OfferToClubs: c = new OfferToClubsCommand { PlayerId = r.ReadInt32(), Price = r.ReadInt64() }; break;
                case Tag.TransferConfirm: c = new TransferConfirmCommand { PlayerId = r.ReadInt32(), Action = r.ReadInt32() }; break;
                case Tag.LoanBid: c = new LoanBidCommand { PlayerId = r.ReadInt32(), AcceptCounter = r.ReadBoolean(), Terms = ReadLoanTerms(r) }; break;
                case Tag.LoanBidRespond: c = new LoanBidRespondCommand { BidId = r.ReadInt32(), Action = r.ReadInt32(), Terms = ReadLoanTerms(r) }; break;
                case Tag.LoanBidWithdraw: c = new LoanBidWithdrawCommand { BidId = r.ReadInt32() }; break;
                case Tag.LoanEnd: c = new LoanEndCommand { LoanId = r.ReadInt32() }; break;
                case Tag.Registration: { var rc = new RegistrationCommand { List = r.ReadInt32(), PlayerId = r.ReadInt32(), Register = r.ReadBoolean(), AutoFill = r.ReadBoolean() }; int n = r.ReadInt32(); if (n >= 0) { rc.Ids = new int[n]; for (int i = 0; i < n; i++) rc.Ids[i] = r.ReadInt32(); } c = rc; break; }
                case Tag.Staff: c = new StaffCommand { Op = (StaffOp)r.ReadInt32(), StaffId = r.ReadInt32() }; break;
                case Tag.MatchProgress: c = new MatchProgressCommand { MatchKey = r.ReadString(), Chain = r.ReadInt32(), Clock = r.ReadInt32(), Paused = r.ReadBoolean(), ScreenMs = r.ReadInt32(), Rate = r.ReadSingle(), Want = r.ReadBoolean() }; break;
                case Tag.MatchTakeover: c = new MatchTakeoverCommand { MatchKey = r.ReadString(), Chain = r.ReadInt32() }; break;
                case Tag.SeatAi: c = new SeatAiCommand { TargetSeat = r.ReadInt32(), On = r.ReadBoolean() }; break;
                case Tag.Holiday: c = new HolidayCommand { On = r.ReadBoolean(), UntilTicks = r.ReadInt64(), Offers = (SuperLig.Core.Model.HolidayOffers)r.ReadByte(), ListedOnly = r.ReadBoolean(), UseTactics = r.ReadBoolean(), UseSelection = r.ReadBoolean() }; break;
                case Tag.SquadMove: c = new SquadMoveCommand { PlayerId = r.ReadInt32(), ToYouth = r.ReadBoolean() }; break;
                case Tag.Kit: c = new KitCommand { Away = r.ReadBoolean(), Style = (SuperLig.Core.Model.KitStyle)r.ReadByte() }; break;
                case Tag.InboxRead: c = new InboxReadCommand { MessageIndex = r.ReadInt32(), DateTicks = r.ReadInt64(), TitleHash = r.ReadInt32() }; break;
                case Tag.SetPiece: { var sp = new SetPieceCommand { Kind = (SuperLig.Core.Model.SetPieceKind)r.ReadByte() }; int n = r.ReadInt32(); sp.PlayerIds = new int[Math.Max(0, n)]; for (int i = 0; i < sp.PlayerIds.Length; i++) sp.PlayerIds[i] = r.ReadInt32(); c = sp; break; }
                case Tag.IndividualTraining: { int pid = r.ReadInt32(); var tg = (IndividualTarget)r.ReadByte(); bool has = r.ReadBoolean(); SuperLig.Core.Model.Position? np = has ? (SuperLig.Core.Model.Position?)(SuperLig.Core.Model.Position)r.ReadInt32() : null; bool hasA = r.ReadBoolean(); SuperLig.Core.Model.Attr? fa = hasA ? (SuperLig.Core.Model.Attr?)(SuperLig.Core.Model.Attr)r.ReadInt32() : null; int rd = r.ReadInt32(); c = new IndividualTrainingCommand { PlayerId = pid, Target = tg, NewPosition = np, FocusAttr = fa, RestDays = rd }; break; }
                case Tag.Training: { int n = r.ReadInt32(); var days = new int[n]; var am = new SuperLig.Core.Sim.TrainingSession[n]; var pm = new SuperLig.Core.Sim.TrainingSession[n]; for (int i = 0; i < n; i++) { days[i] = r.ReadInt32(); am[i] = (SuperLig.Core.Sim.TrainingSession)r.ReadByte(); pm[i] = (SuperLig.Core.Sim.TrainingSession)r.ReadByte(); } c = new TrainingCommand { Days = days, Am = am, Pm = pm }; break; }
                default: throw new InvalidDataException("bilinmeyen komut etiketi " + tag);
            }
            c.Seat = seat;
            return c;
        }
    }
}
