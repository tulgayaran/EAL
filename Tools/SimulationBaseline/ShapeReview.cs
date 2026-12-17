using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Canlı oyunda top rakibe geçtiğinde kayıp başlar. Pas uçuşu süreyi kesmez.
    // Top durduğunda sonuçsuz pencereyi savunma başarısızlığı sayma.
    sealed class PossessionWindows
    {
        double loss=-1,press=-1;
        bool? owned;
        public int Starts, Won, Failed, Interrupted, Losses, LostToStop;
        public readonly List<double> Times=new();

        public void Stop()
        {
            if(press>=0)Interrupted++;
            if(loss>=0)LostToStop++;
            loss=press=-1;owned=null;
        }

        public void Sample(double t,bool? ours,bool primary)
        {
            if (press>=0 && t>press+5) {Failed++;press=-1;}
            if (ours.HasValue)
            {
                if(ours==true)
                {
                    if(press>=0){Won++;press=-1;}
                    if(loss>=0){Times.Add(t-loss);loss=-1;}
                }
                else if(owned==true){Losses++;loss=t;}
                owned=ours;
            }
            if(press>=0 && t>=press+5){Failed++;press=-1;}
            if(press<0 && primary && ours==false){Starts++;press=t;}
        }

        public void Validate()
        {
            Expect(Starts==Won+Failed+Interrupted && Losses==Times.Count+LostToStop &&
                Times.All(x=>x>0 && double.IsFinite(x)),"Pres ve top kazanma pencereleri");
        }
    }

    static void TestWindows()
    {
        var s=new PossessionWindows();
        s.Sample(0,true,false);s.Sample(1,false,true);s.Sample(3,null,false);s.Sample(6,true,false);
        s.Sample(7,false,true);s.Sample(11,false,true);s.Sample(12.5,true,false);
        s.Sample(13,false,true);s.Stop();s.Sample(14,true,false);s.Stop();
        s.Validate();
        Expect(s.Starts==3 && s.Won==1 && s.Failed==1 && s.Interrupted==1 && s.LostToStop==1 &&
            s.Times.SequenceEqual(new[]{5.0,5.5}),"Beşinci saniye, geç kazanım ve durma");
    }

    sealed class ShapeSample
    {
        public readonly PossessionWindows Windows=new();
        public int Frames, Under55, Under25, Under2, TeamUnder2;
        public int AttackingSamples, ThinCover, CentralCover;
        public double Opponent, Mate;
    }

    static ShapeSample[] Shape(MatchSim sim,bool distances)
    {
        var r=sim.Report;var frames=sim.Frames;
        var ids=sim.FrameIds.Select((id,i)=>(id,i)).ToDictionary(x=>x.id,x=>x.i);
        var roster=r.Players;
        if(!roster.Select(p=>p.PlayerId).SequenceEqual(sim.FrameIds))throw new InvalidDataException("Kare sırası");
        var positions=Enumerable.Range(0,roster.Count).Where(i=>roster[i].Slot!="GK").ToArray();
        var sample=new[]{new ShapeSample(),new ShapeSample()};
        var squad=new int[positions.Length];
        for(int k=0;k<frames.Count;k++)
        {
            var a=frames[k];
            if(a.Dead || (k>0 && !Continuous(frames[k-1],a,r)))
                foreach(var s in sample)s.Windows.Stop();
            if(a.Dead)continue;
            int? owner=ids.TryGetValue(a.Holder,out int h)?roster[h].Team:null;
            int defender=-1;
            if(owner.HasValue && roster[h].Slot!="GK" && k+1<frames.Count)
            {
                var b=frames[k+1];
                foreach(int i in positions)
                    if(roster[i].Team!=owner.Value && Present(a,i) && b.Role[i]==1)
                    {defender=roster[i].Team;break;}
            }
            for(int t=0;t<2;t++)
                sample[t].Windows.Sample(a.T,owner.HasValue ? owner==t : null,defender==t);
            // Saniyede bir, kaleciler ve saha dışındaki oyuncular hariç.
            if(!distances || !owner.HasValue || a.T%1!=0)continue;
            int count=0;
            foreach(int i in positions)if(Present(a,i))squad[count++]=i;
            int attacking=owner.Value;
            double Depth(double x)=>attacking==0?x:105-x;
            // Son üçte birde top kontrol altındayken topun en az 10 m gerisindeki merkez koruması.
            if(Depth(a.BallX)>=70 && !a.Kick)
            {
                int cover=0;
                for(int m=0;m<count;m++)
                {
                    int i=squad[m];
                    if(roster[i].Team==attacking && Depth(a.X[i])<=Depth(a.BallX)-10 &&
                        Math.Abs(a.Y[i]-34)<=20)cover++;
                }
                var shell=sample[attacking];
                shell.AttackingSamples++;
                shell.CentralCover+=cover;
                if(cover<3)shell.ThinCover++;
            }
            for(int m=0;m<count;m++)
            {
                int i=squad[m],t=roster[i].Team;
                double mate=double.PositiveInfinity,opp=double.PositiveInfinity;
                for(int n=0;n<count;n++)
                {
                    if(m==n)continue;
                    int j=squad[n];
                    double dx=a.X[i]-a.X[j],dy=a.Y[i]-a.Y[j],d2=dx*dx+dy*dy;
                    if(roster[j].Team==t)mate=Math.Min(mate,d2);else opp=Math.Min(opp,d2);
                }
                if(!double.IsFinite(mate+opp))continue;
                var s=sample[t];
                s.Frames++;s.Mate+=Math.Sqrt(mate);s.Opponent+=Math.Sqrt(opp);
                if(mate<4)s.TeamUnder2++;
                if(opp<4)s.Under2++;
                if(Math.Min(opp,mate)<0.55*0.55)s.Under55++;
                if(Math.Min(opp,mate)<0.25*0.25)s.Under25++;
            }
        }
        foreach(var s in sample){s.Windows.Stop();s.Windows.Validate();}
        return sample;
    }

    public void ShapeReview(TextWriter file)
    {
        TestWindows();
        var jobs=Enumerable.Range(0,count).Select(MethodFixture).ToArray();
        var lines=new string[2*count];
        file.WriteLine("fixture,seed,style,team,starts,won5,failed5,stopped,losses,regained,stoppedLoss,within5,seconds,personSamples,nearestMate,nearestOpponent,mateUnder2,oppUnder2,under55,under25,regainTimes,hash,attackSamples,thinCover,centralCover");
        Parallel.For(0,count,Workers,i=>{
            var (a,b,seed)=jobs[i];
            var sim=new MatchSim(world){KeepFrames=true};
            var r=sim.Play(a,b,seed);
            CheckStats(r,seed);
            var samples=Shape(sim,true);
            string digest=hash(r);
            for(int t=0;t<2;t++)
            {
                var s=samples[t]; var e=s.Windows;
                Expect(s.Frames>0 && s.Under25<=s.Under55 && s.Under2<=s.Frames && s.TeamUnder2<=s.Frames,"Mesafe örnekleri");
                lines[2*i+t]=FormattableString.Invariant($"{i},{seed},{a.Tactic.Style},{t},{e.Starts},{e.Won},{e.Failed},{e.Interrupted},{e.Losses},{e.Times.Count},{e.LostToStop},{e.Times.Count(d=>d<=5)},{e.Times.Sum():F1},{s.Frames},{s.Mate/s.Frames:F5},{s.Opponent/s.Frames:F5},{s.TeamUnder2},{s.Under2},{s.Under55},{s.Under25},{string.Join("|",e.Times)},{digest},{s.AttackingSamples},{s.ThinCover},{s.CentralCover}");
            }
        });
        foreach(string line in lines)file.WriteLine(line);
    }
}
