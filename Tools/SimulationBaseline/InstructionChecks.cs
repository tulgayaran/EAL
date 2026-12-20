using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Seviye farkını tek ayarda değil, talimatın etkilediği bütün alanlarda ara.
    public void Orders61(TextWriter file)
    {
        file.WriteLine("kind,style,mentality,instruction,level,tempo,direct,width,press,risk,forward,line,dribble,tackle,waste,counter,patience,shoot,cross,mark,cp,reception,longShot,focusSide,focusWide");
        int combos=0,duplicates=0;
        foreach(var style in Tactic.Styles)
        foreach(var mentality in Tactic.Mentalities)
        foreach(var order in Tactic.Instructions)
        {
            var seen=new HashSet<string>();
            var t=new Tactic{Style=style,Mentality=mentality};
            double previous=-1;
            for(int level=-Tactic.Range(order);level<=Tactic.Range(order);level++)
            {
                t.Set(order,level);
                Expect(Tactic.UnpackInstructions(t.PackInstructions()).SequenceEqual(t.Instr),"Talimat kodlaması");
                var d=MatchRatings.DialsOf(t);
                double[] v={d.Tempo,d.Direct,d.Width,d.Press,d.Risk,d.Forward,d.Line,d.Dribble,d.Tackle,d.TimeWaste,
                    d.Counter,d.Patience,d.Shoot,d.CrossFreq,d.Mark,d.CounterPress,d.Reception,d.LongShot,d.FocusSide,d.FocusWide};
                Expect(v.Take(18).All(x=>x>=0 && x<=1) && v.Skip(18).All(x=>Math.Abs(x)<=1),"Aralık");
                string row=string.Join(",",v.Select(x=>x.ToString("F6",System.Globalization.CultureInfo.InvariantCulture)));
                if(!seen.Add(row))duplicates++;
                file.WriteLine($"dial,{style},{mentality},{order},{level},{row}");
                combos++;
                double effect=order switch{
                    Instruction.Tempo=>d.Tempo,Instruction.Directness=>d.Direct,Instruction.Width=>d.Width,
                    Instruction.Pressing=>d.Press,Instruction.DefensiveLine=>d.Line,Instruction.Dribbling=>d.Dribble,
                    Instruction.Tackling=>d.Tackle,Instruction.TimeWasting=>d.TimeWaste,Instruction.Marking=>d.Mark,
                    Instruction.Patience=>d.Patience,Instruction.PassReception=>d.Reception,Instruction.LongShots=>d.LongShot,
                    Instruction.CounterAttack=>d.Counter,Instruction.CounterPress=>d.CounterPress,
                    Instruction.Focus=>level+2,_=>throw new InvalidDataException(order.ToString())};
                
                {
                    Expect(effect>previous,$"Kademe {style} {mentality} {order} {level}");
                    if(order==Instruction.DefensiveLine && style==TacticStyle.ParkTheBus)
                        Expect(Math.Abs(d.Line-(0.34+0.12*level))<1e-10,"Derin savunma çizgisi");
                    if(order==Instruction.Patience)Expect(Math.Abs(d.CrossFreq-(0.5-0.4*level))<1e-10,"Orta sıklığı");
                }
                previous=effect;
            }
        }
        Expect(combos==1475 && duplicates==0,"Talimat kapsamı");
        Console.WriteLine($"Dial rows {combos}, duplicate levels {duplicates}");
    }

    public void Timing61(TextWriter output)
    {
        output.WriteLine("seed,side,type,remaining,delay,styleImmediate,missed");
        for(int n=0;n<count;n++)
        for(int side=0;side<2;side++)
        foreach(string kind in new[]{"single","preset","mentality"})
        {
            int seed=610001+n;
            var c=new ScoreCase(this,side,seed);
            var live=c.Input.Tactic;
            var style=live.Style==TacticStyle.WingPlay?TacticStyle.CounterAttack:TacticStyle.WingPlay;
            var mental=live.Mentality==Mentality.Attacking?Mentality.Defensive:Mentality.Attacking;
            var plan=new Tactic{Style=style,Mentality=mental,Instr=live.InstrCopy()};
            plan.Set(Instruction.Pressing,live.Get(Instruction.Pressing)>0?-1:1);
            c.Input.Presets=new[]{plan};
            long want=plan.PackInstructions(),active=live.PackInstructions();
            c.At(94,0); // 100:00 bitişli örnekte son dakika
            double now=c.Sim.Time;
            void Send()
            {
                if(kind=="single")c.Sim.ApplyInstructions(side,want);
                else if(kind=="preset")Expect(c.Sim.ApplyPreset(side,0),"Hazır taktik");
                else c.Sim.ApplyTactic(side,live.Style,mental);
            }
            Send();
            bool immediate=c.Input.Tactic.Mentality==mental;
            Expect(immediate==(kind!="single") && c.Input.Tactic.Style==(kind=="preset"?style:live.Style),"Stil ve mentalite");
            bool delayed=kind!="mentality";
            double due=delayed?(double)Read(c.Squad,"PendingInstrAt"):now;
            Expect(c.Waiting==(delayed?want:-1) && c.Input.Tactic.PackInstructions()==active,"Paket sırası");
            Expect(!delayed || due-now>=180 && due-now<=300,"Mevcut gecikme aralığı");
            // Komut motora ulaştıktan sonraki zaman bütçesi. Ek duraklama veya uzatma yok.
            foreach(int left in new[]{60,240,360})
                output.WriteLine(FormattableString.Invariant($"{seed},{side},{kind},{left},{due-now:F5},{(immediate?1:0)},{(due-now>=left?1:0)}"));
            if(!delayed)continue;
            Set(c.Sim,"_tm",now+20);
            Send();
            Expect((double)Read(c.Squad,"PendingInstrAt")==due,"Tekrar süreyi değiştirdi");
            var status=c.Sim.InstructionTimes(side);
            Expect(status.sent==now && status.due>=due && status.due-due<MatchSim.Dt && status.active<0,"Gönderim saati");
            c.Sim.ApplyInstructions(side,active);
            Expect(c.Waiting==-1 && c.Sim.InstructionTimes(side).cancelled==now+20,"İptal");
            c.Sim.ApplyInstructions(side,active);
            Expect(c.Waiting==-1,"Aktif talimat yeniden sıraya girdi");
            var early=new ScoreCase(this,side,seed);
            early.At(15,0);
            early.Sim.ApplyInstructions(side,want);
            double sent=early.Sim.Time;
            var next=new Tactic{Instr=plan.InstrCopy()};
            next.Set(Instruction.Width,-2);
            Set(early.Sim,"_tm",sent+12);
            early.Sim.ApplyInstructions(side,next.PackInstructions());
            var latest=early.Sim.InstructionTimes(side);
            Expect(latest.sent==sent+12 && latest.replaces==sent && latest.due>=sent+192,"Yeni emir öncekinin yerine geçti");
            early.Sim.ApplyTactic(side,style,mental);
            Expect(early.Sim.InstructionTimes(side)==latest,"Mentalite bekleyen emri bozdu");
            Set(early.Sim,"_tm",latest.due-MatchSim.Dt);
            early.Sim.Step();
            Expect(early.Waiting==next.PackInstructions(),"Talimat erken etkinleşti");
            early.Sim.Step();
            var settled=early.Sim.InstructionTimes(side);
            Expect(early.Waiting==-1 && settled.active==latest.due && settled.due<0 &&
                early.Input.Tactic.PackInstructions()==next.PackInstructions(),"Etkinleşme");
            early.Sim.ApplyInstructions(side,next.PackInstructions());
            Expect(early.Sim.InstructionTimes(side)==settled,"Etkin talimatın saati değişti");
        }
    }
}
