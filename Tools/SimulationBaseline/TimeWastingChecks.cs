using SuperLig.Core.Commands;
using SuperLig.Core.Net;
using SuperLig.Core.Save;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Menajerin emri ile bu emrin sahadaki şiddetini ayrı sınar.
    public void TimeWastingChecks(TextWriter file)
    {
        const Instruction clock = Instruction.TimeWasting;
        var levels = new[] { -1, 0, 1 };
        int faults = 0;
        file.WriteLine("case,slot,style,from,to,requested,stored,live,waste,restartSeconds,ok");
        void Check(string kind, int slot, Tactic t, Mentality from, int want, bool ok,
            int? live = null, double? waste = null, double? seconds = null)
        {
            if (!ok) faults++;
            file.WriteLine(FormattableString.Invariant($"{kind},{slot},{t.Style},{from},{t.Mentality},{want},{t.Get(clock)},{live},{waste:F3},{seconds:F3},{(ok ? 1 : 0)}"));
        }

        var initial = world.GetHumanClub(0)!;
        foreach (var t in initial.Tactics)
            Check("initial", Array.IndexOf(initial.Tactics,t), t, t.Mentality, -1,
                t.Get(clock) == -1 && t.Mentality == Mentality.Balanced);

        // Geçici dünyada gerçek komut işleyicisini kadrosu dolu bir kulüple çalıştır.
        initial.IsHuman = false;
        initial.Seat = -1;
        var club = fixtures[0].A;
        club.IsHuman = true;
        club.Seat = 0;
        var session = new GameSession(world, occupiedSeats:1);
        void Send(Command command)
        {
            command.Seat = 0;
            var result = session.Execute(CommandCodec.Decode(CommandCodec.Encode(command)));
            Expect(result.Ok, result.Message);
        }
        void Order(Instruction key, int value) => Send(new TacticCommand {
            Op=TacticOp.SetInstruction, Slot=club.ActiveTactic, Instr=(int)key, Level=value });
        void Change(Mentality m) => Send(new TacticCommand {
            Op=TacticOp.SetMentality, Slot=club.ActiveTactic, Mentality=Tactic.MentalityLabel(m) });

        var stored = new long[club.Tactics.Length];
        for (int slot = 0; slot < club.Tactics.Length; slot++)
        {
            Send(new TacticCommand { Op=TacticOp.Select, Slot=slot });
            var t = club.Tactic;
            Expect(t.Lineup == null, "Test için boş taktik yuvası gerekli");
            Order(clock, levels[slot]);
            Order(Instruction.Width, 1);
            Send(new LineupCommand { Op=LineupOp.SetFormation, Formation="4-3-3" });
            Check("lineup", slot, t, t.Mentality, levels[slot],
                t.Lineup != null && t.Get(clock) == levels[slot] && t.Get(Instruction.Width) == 1);
            var side = slot % 2;
            var game = new ScoreCase(this,side,197301+slot);
            foreach (var style in Tactic.Styles)
            {
                Send(new TacticCommand { Op=TacticOp.SetStyle, Slot=slot, Style=Tactic.StyleLabel(style) });
                foreach (var from in Tactic.Mentalities)
                foreach (int level in levels)
                foreach (var to in Tactic.Mentalities)
                {
                    Change(from);
                    Order(clock,level);
                    Order(Instruction.Tempo,1);
                    long before = t.PackInstructions();
                    Change(to);
                    game.Sim.ApplyTactic(side,style,from);
                    game.Sim.ApplyInstructions(side,before);
                    if (game.Waiting >= 0) game.Settle();
                    else Expect(game.Input.Tactic.PackInstructions()==before,"Etkin paketin tekrarı");
                    game.Sim.ApplyTactic(side,style,to);
                    game.At(82,slot == 0 ? -2 : slot == 1 ? 0 : 3);
                    game.Call("AiManage");
                    var live = game.Input.Tactic;
                    var expected = MatchRatings.DialsOf(t);
                    bool ok = t.Mentality == to && live.Mentality == to && t.Style == style &&
                        t.PackInstructions() == before && live.PackInstructions() == before &&
                        game.Waste == expected.TimeWaste && game.Waiting < 0;
                    Check("mentality",slot,t,from,level,ok,live.Get(clock),game.Waste);
                }
            }
            // Henüz sahaya ulaşmamış talimatın ne değeri ne teslim saati değişmeli.
            Order(clock,levels[slot]);
            // Bekleme testi her yuvada gerçekten farklı bir paket göndermeli.
            if (game.Input.Tactic.PackInstructions()==t.PackInstructions()) Order(Instruction.Tempo,-1);
            long pending = stored[slot] = t.PackInstructions();
            game.Sim.ApplyInstructions(side,pending);
            double due = (double)Read(game.Squad,"PendingInstrAt");
            game.Sim.ApplyTactic(side,t.Style,Mentality.VeryDefensive);
            bool kept = game.Waiting == pending && due == (double)Read(game.Squad,"PendingInstrAt");
            game.Settle();
            Check("pending",slot,t,t.Mentality,levels[slot],kept && game.Input.Tactic.PackInstructions() == pending,
                game.Input.Tactic.Get(clock),game.Waste);
        }

        var loaded = SaveGame.FromBytes(SaveGame.ToBytes(session,0),out _).World.GetHumanClub(0)!;
        for (int i=0; i<stored.Length; i++)
        {
            var t=loaded.Tactics[i];
            Check("reload",i,t,t.Mentality,levels[i],t.PackInstructions()==stored[i] && t.Get(clock)==levels[i]);
        }

        // Aynı taç ve aynı kaleci topu. Zaman geçirme dışındaki koşullar eşit.
        for (int side=0; side<2; side++)
        foreach (var mental in Tactic.Mentalities)
        {
            double earlier=0,firstHold=0;
            foreach (int level in levels)
            {
                var game = new ScoreCase(this,side,197320+side);
                var t = new Tactic { Mentality=mental };
                t.Set(clock,level);
                game.Sim.ApplyTactic(side,t.Style,mental);
                game.Sim.ApplyInstructions(side,t.PackInstructions());
                game.Settle();
                game.At(82,1);
                var sim = game.Sim;
                var restart = Read(sim,"_restart").GetType();
                double now=(double)Read(sim,"_tm");
                game.Call("SetRestart",Enum.Parse(restart,"ThrowIn"),side,52d,0d,4d);
                double wait=(double)Read(sim,"_restartAt")-now;
                bool timing=level<0 ? game.Waste<=0.5 : wait>earlier;
                Check("throw",side,t,mental,level,timing,game.Input.Tactic.Get(clock),game.Waste,wait);
                earlier=wait;
                Set(sim,"_restart",Enum.Parse(restart,"None"));
                var gk=game.Squad.GetType().GetProperty("Gk")!.GetValue(game.Squad)!;
                // Önceki taç örneğinin topu hâlâ taç çizgisindeydi. Bekleme
                // için kalecinin ceza alanında elle aldığı rakip topunu kur.
                var ball=Read(sim,"_b");
                double x=side==0?5d:100d;
                Set(ball,"State",Enum.Parse(Read(ball,"State").GetType(),"Loose"));
                Set(ball,"LastTeam",1-side);Set(ball,"PassFlight",false);
                Set(gk,"X",x);Set(gk,"Y",34d);Set(ball,"X",x);Set(ball,"Y",34d);
                game.Call("Gain",gk,false,0d);
                Expect((bool)Read(gk,"GkHands"),"Kaleci topu elinde tutmalı");
                double hold=(double)Read(gk,"NextDecision")-now;
                Check("keeper",side,t,mental,level,hold>0 && (level<0 || hold>firstHold),
                    game.Input.Tactic.Get(clock),game.Waste,hold);
                firstHold=hold;
            }
        }
        file.Flush();
        Expect(faults==0,$"Zaman geçirme kontrolünde {faults} uyuşmazlık");
    }
}
