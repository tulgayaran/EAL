using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using Cmd = SuperLig.Core.Commands.GameSession;

namespace SuperLig.Core.Sim.Matches
{
    public sealed partial class MatchSim
    {
        public enum ChangeState { Pending, Applied, Rejected, Cancelled }

        public sealed class ChangeResult
        {
            public ChangeState State { get; internal set; }
            public string Message { get; internal set; }
            public double At { get; internal set; } = -1;
            internal int Team;
            internal LineupEdit[] Edits;
            internal bool Medical;
        }

        // Kimlik ve sonuçlar bir motor koşusuna aittir. Geri sarmada aynı komutlar yeniden yürütülür.
        private readonly List<ChangeResult> _waiting = new List<ChangeResult>();
        private readonly Dictionary<(int, Guid), ChangeResult> _requests = new Dictionary<(int, Guid), ChangeResult>();
        private int _stop;
        private bool _placing;

        private bool EligibleStop => !Done && _period < 4 && _b.State == BallState.Dead &&
            _restart != Restart.None && !_pendingKickOff && !_offGoal && _lateP == null &&
            (_restart != Restart.Penalty || _penState < 3);
        private bool HalfBreak => _halfKick && _restart == Restart.KickOff;
        private bool InWindow(TS t) => EligibleStop && t.LastStop == _stop;
        private bool HasBudget(TS t) => t.SubsLeft > 0 && (HalfBreak || InWindow(t) || t.WindowsLeft > 0);
        private bool CanSub(TS t) => EligibleStop && HasBudget(t) &&
            (_placing || t.In.Human || _waiting.Count == 0 || !_waiting.Any(r => r.Team == t.Index && r.Medical));
        public bool WindowOpen(int team) => InWindow(_t[team]) || HalfBreak;

        public ChangeResult RequestStatus(int team, Guid id) =>
            _requests.TryGetValue((team, id), out var value) ? value : null;

        private ChangeResult Complete(ChangeResult result, ChangeState state, string error = null)
        {
            result.State = state;
            result.Message = error;
            result.At = _tm;
            _waiting.Remove(result);
            return result;
        }

        private void ExpireChanges(string reason)
        {
            while (_waiting.Count != 0) Complete(_waiting[0], ChangeState.Cancelled, reason);
        }

        // Canlı ekran ve kayıtlı maçın tek komut yolu. Sıra, aynı sahiplikte kayıt sırasıdır.
        public ChangeResult DispatchCommand(int team, MatchCommandRecord c)
        {
            switch (c.Kind)
            {
                case Cmd.MatchCmdLineup: return Enqueue(team, c.RequestId, c.Edits);
                case Cmd.MatchCmdCancel:
                    var request = RequestStatus(team, c.RequestId);
                    if (request == null || request.State != ChangeState.Pending)
                        return Complete(new ChangeResult(), ChangeState.Rejected, "This change is no longer pending.");
                    return Complete(request, ChangeState.Cancelled, "Cancelled by manager.");
                case Cmd.MatchCmdSub:
                case Cmd.MatchCmdWithdraw:
                    return Enqueue(team, c.RequestId, new[] { new LineupEdit(c.Kind, c.A, c.B) });
                case Cmd.MatchCmdMove:
                    if (c.B >= 0 && c.B < Lineup.Pitch.Length) ApplyMove(team, c.A, Lineup.Pitch[c.B].Code);
                    break;
                case Cmd.MatchCmdInstructions: ApplyInstructions(team, c.A, c.B); break;
                case Cmd.MatchCmdShout: ApplyShout(team, (Shout)c.A); break;
                case Cmd.MatchCmdTakeover: ApplyTakeover(team); break;
                case Cmd.MatchCmdPreset: ApplyPreset(team, c.A); break;
                case Cmd.MatchCmdTactic: ApplyTactic(team, (TacticStyle)c.A, (Mentality)c.B); break;
                case Cmd.MatchCmdShootoutOrder: ApplyShootoutOrder(team, c.A, c.B); break;
            }
            return null;
        }

        private ChangeResult Enqueue(int team, Guid id, LineupEdit[] edits, bool medical = false)
        {
            if (id != Guid.Empty && _requests.TryGetValue((team, id), out var prior)) return prior;
            var r = new ChangeResult { Team = team, Edits = edits, Medical = medical };
            if (id != Guid.Empty) _requests.Add((team, id), r);
            if (Done || _period == 4) return Complete(r, ChangeState.Cancelled, "The match is over.");
            if (edits == null || edits.Length == 0) return Complete(r, ChangeState.Rejected, "No changes.");
            var t = _t[team];
            if (t.ManagerReplaced && !medical)
                return Complete(r, ChangeState.Cancelled, "The assistant took charge.");
            foreach (var op in edits)
            {
                if (op.Kind == Cmd.MatchCmdMove) continue;
                if (_waiting.Any(x => x.Team == team && x.Edits.Any(y => y.Kind != Cmd.MatchCmdMove &&
                    (y.A == op.A || (op.Kind == Cmd.MatchCmdSub && y.Kind == Cmd.MatchCmdSub && y.B == op.B)))))
                    return Complete(r, ChangeState.Rejected, "A player is already involved in another pending change.");
            }
            int need = edits.Count(e => e.Kind == Cmd.MatchCmdSub);
            if (need > 0 && need + _waiting.Where(x => x.Team == team).Sum(x => x.Edits.Count(e => e.Kind == Cmd.MatchCmdSub)) > t.SubsLeft)
                return Complete(r, ChangeState.Rejected, "No substitutions left.");
            var error = CheckLineup(t, edits);
            if (error != null) return Complete(r, ChangeState.Rejected, error);
            if (edits.All(e => e.Kind == Cmd.MatchCmdMove)) Commit(r);
            else _waiting.Add(r);
            return r;
        }

        // Doğrudan motor çağrısı da top oyundayken yalnız talep oluşturur.
        public bool ApplySub(int team, int outId, int inId, out string error) =>
            RequestSingle(team, new LineupEdit(Cmd.MatchCmdSub, outId, inId), out error);
        public bool ApplyWithdraw(int team, int playerId, out string error) =>
            RequestSingle(team, new LineupEdit(Cmd.MatchCmdWithdraw, playerId), out error);
        private bool RequestSingle(int team, LineupEdit edit, out string error)
        {
            var r = Enqueue(team, Guid.Empty, new[] { edit });
            ResolveChanges();
            error = r.Message;
            return r.State == ChangeState.Applied || r.State == ChangeState.Pending;
        }

        // Son kadroyu bir kopya üzerinde oluştur. Sahada, sayaçlarda ve olaylarda kısmi değişiklik bırakma.
        private string CheckLineup(TS t, LineupEdit[] edits)
        {
            int count = edits.Count(e => e.Kind == Cmd.MatchCmdSub);
            if (count > t.SubsLeft) return "No substitutions left.";
            if (count > 0 && !HasBudget(t)) return "No substitution opportunities left.";
            var slots = t.Pitch.ToDictionary(p => p.P.Id, p => p.Slot);
            var moving = new HashSet<int>();
            var leaving = new HashSet<int>();
            bool keeperOff = false;
            foreach (var e in edits)
            {
                if (e.Kind == Cmd.MatchCmdMove) continue;
                if (!leaving.Add(e.A)) return "Player selected twice.";
                var p = t.All.FirstOrDefault(x => x.P.Id == e.A);
                if (p == null || p.Rec.Red) return "Player unavailable or sent off.";
                bool gap = t.Gaps.Contains(p);
                if (!slots.TryGetValue(e.A, out string slot) && !gap) return "That player is not on the pitch.";
                if (gap) slot = HoleOf(t, p);
                else if (!p.OnPitch) return "Player is not available.";
                slots.Remove(e.A);
                if (e.Kind == Cmd.MatchCmdWithdraw)
                {
                    if (gap || !t.In.Human || !p.Rec.Injury.HasValue) return "Only an injured player can be taken off.";
                    keeperOff |= p.Gk;
                }
                else if (e.Kind == Cmd.MatchCmdSub)
                {
                    if (!t.Bench.Any(b => b.P.Id == e.B && !b.OnPitch && !b.Rec.Red && b.Rec.OnSecond < 0) || slots.ContainsKey(e.B))
                        return "That player is not available on the bench.";
                    slots.Add(e.B, slot);
                }
                else return "Invalid line-up operation.";
            }
            foreach (var e in edits)
            {
                if (e.Kind != Cmd.MatchCmdMove) continue;
                if (!slots.ContainsKey(e.A) || !moving.Add(e.A) || e.B < 0 || e.B >= Lineup.Pitch.Length)
                    return "Position change is no longer valid.";
                slots[e.A] = Lineup.Pitch[e.B].Code;
            }
            if (slots.Count < MinMen && slots.Count < t.Men) return "A team cannot play with fewer than seven players.";
            if (slots.Count > 11 || slots.Values.Distinct().Count() != slots.Count) return "Two players would occupy the same position.";
            if (!slots.ContainsValue("GK") && !keeperOff) return "Someone has to go in goal.";
            return null;
        }

        private void Commit(ChangeResult request)
        {
            var t = _t[request.Team];
            var error = CheckLineup(t, request.Edits);
            if (error != null)
            {
                if (request.Medical)
                    foreach (var gap in t.Gaps.Where(g => request.Edits.Any(e => e.Kind == Cmd.MatchCmdSub && e.A == g.P.Id)))
                        AiHole(t, HoleOf(t, gap));
                Complete(request, ChangeState.Rejected, error);
                return;
            }
            _placing = true;
            try
            {
                foreach (var e in request.Edits)
                {
                    if (e.Kind == Cmd.MatchCmdSub)
                    {
                        var p = t.All.First(x => x.P.Id == e.A);
                        var sub = t.Bench.First(x => x.P.Id == e.B);
                        string slot = p.OnPitch ? p.Slot : HoleOf(t, p);
                        if (t.Gaps.Remove(p)) t.Holes.Remove(e.A);
                        Substitute(t, p, sub, slot);
                    }
                    else if (e.Kind == Cmd.MatchCmdWithdraw) WithdrawInjured(request.Team, e.A);
                }
                foreach (var e in request.Edits)
                    if (e.Kind == Cmd.MatchCmdMove) ApplyMove(t.Index, e.A, Lineup.Pitch[e.B].Code);
            }
            finally { _placing = false; }
            // Paket içindeki takas bitene kadar geçici çift mevkilerden şekil üretme.
            RefreshShape(t);
            if (t.Gk == null) ReplaceKeeper(t, t.Gaps.LastOrDefault(g => g.Gk));
            RefreshMenDials();
            if (_halfKick) HalfKickReshape();
            Complete(request, ChangeState.Applied);
        }

        private void MedicalExit(TS t, PS p)
        {
            if (!p.OnPitch) return;   // ikinci bir boşluk açma, bekleyen değişiklik aynı boşluğu doldurur
            p.OnPitch = false; p.Rec.OffTime = _tm;
            t.Gaps.Add(p);
            if (p.Gk) ReplaceKeeper(t, p);
            RefreshWide(t); ResetSupport(t);
            RefreshMenDials();
            if (_b.Holder == p) Loose(_b.X, _b.Y, 0, 0, _b.LastTeam);
        }

        private void AiInjury(TS t, PS p, bool forced)
        {
            var reserve = BestSub(t, p);
            if (forced) MedicalExit(t, p);
            if (_waiting.Any(r => r.Team == t.Index && r.Edits.Any(e => e.Kind == Cmd.MatchCmdSub && e.A == p.P.Id))) return;
            if (reserve != null && HasBudget(t))
            {
                var edits = new List<LineupEdit> { new LineupEdit(Cmd.MatchCmdSub, p.P.Id, reserve.P.Id) };
                if (!p.OnPitch && p.Gk && t.Gk != null && t.Holes.TryGetValue(p.P.Id, out var slot))
                {
                    edits.Add(new LineupEdit(Cmd.MatchCmdMove, t.Gk.P.Id, Array.FindIndex(Lineup.Pitch, x => x.Code == slot)));
                    edits.Add(new LineupEdit(Cmd.MatchCmdMove, reserve.P.Id, Array.FindIndex(Lineup.Pitch, x => x.IsGk)));
                }
                if (Enqueue(t.Index, Guid.Empty, edits.ToArray(), true).State == ChangeState.Pending) return;
            }
            if (p.OnPitch && !HasBudget(t) && Rnd() < 0.5) MedicalExit(t, p);
            if (!p.OnPitch) AiHole(t, HoleOf(t, p));
            else { p.Energy = Math.Min(p.Energy, 45); LogEnergy(p); }
        }

        // Bir kırmızı kartta kaleyi önce saha oyuncusu korur. Yedek kaleci ancak duruşta girer.
        private void AiKeeperAtStop(TS t)
        {
            var stand = t.Gk;
            if (stand == null || stand.P.IsGoalkeeper) return;
            if (!CanSub(t)) { AiHole(t, t.StandSlot); return; }
            var keeper = t.Bench.FirstOrDefault(p => !p.OnPitch && p.Rec.OnSecond < 0 && p.P.IsGoalkeeper);
            if (keeper == null) { AiHole(t, t.StandSlot); return; }
            var victim = t.Pitch.OrderBy(p => Eff(p, p.Comp[(int)Comp.Defend] + p.Comp[(int)Comp.Create])).First();
            string slot = victim.Slot;
            if (victim != stand) ApplyMove(t.Index, stand.P.Id, t.StandSlot);
            Substitute(t, victim, keeper, "GK");
            AiHole(t, victim == stand ? t.StandSlot : slot);
        }

        private void TakeOverChanges(TS t)
        {
            t.ManagerReplaced = true;
            foreach (var r in _waiting.Where(x => x.Team == t.Index && !x.Medical).ToArray())
                Complete(r, ChangeState.Cancelled, "The assistant took charge.");
            foreach (var gap in t.Gaps) AiInjury(t, gap, false);
        }

        public void ResolveChanges()
        {
            if (!EligibleStop) return;
            while (_waiting.Count != 0) Commit(_waiting[0]);
            foreach (var t in _t)
                if (!t.In.Human && t.StandSlot != null)
                {
                    AiKeeperAtStop(t);
                    t.StandSlot = null;
                }
        }
    }
}
