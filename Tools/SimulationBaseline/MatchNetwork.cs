using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using SuperLig.Core.Commands;
using SuperLig.Core.Net;
using SuperLig.Core.Save;
using SuperLig.Core.Sim;
using SuperLig.Core.Sim.Matches;

internal sealed partial class MatchAudit
{
    // Üretimdeki Host() tüm arabirimleri dinler. Testte gerçek TCP okuyucusunu sadece
    // yerel porttan kabul edilen soketlere bağla. Dışarıdan bağlantı kabul edilmez.
    public void MatchNetwork(TextWriter file,bool delayed=false)
    {
        // Sadece bu testin geçici dünyasında. İki ayrı süreç aynı maç girdilerini tekrarlayabilsin.
        world.MatchSalt=713041;
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var listener = new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        using var local = listener;
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var transport = (TcpTransport)Activator.CreateInstance(typeof(TcpTransport),flags,null,new object[]{true,port},null)!;
        var accept = typeof(TcpTransport).GetMethod("AddPeer",flags)!;

        // Bu süreçte kurulan geçici dünyada iki hazır kadroyu insan koltuklarına bağla.
        var (a,b) = fixtures[0];
        for (int seat=0;seat<2;seat++)
        {
            var old=world.GetHumanClub(seat);
            old.IsHuman=false; old.Seat=-1;
            var club=seat==0?a:b;
            club.IsHuman=true; club.Seat=seat;
            club.ManagerName=seat==0?"LocalHost":"LocalGuest";
            club.Tactic.Lineup=starters[club.Id];
        }
        var day=world.Calendar.Today;
        var fixturesToPlay=Enumerable.Range(0,count).Select(i=>new Match {
            HomeClubId=i%2==0?a.Id:b.Id, AwayClubId=i%2==0?b.Id:a.Id,
            Competition=CompetitionKind.Friendly, Round=1+i, Date=day.AddDays(i)
        }).ToArray();
        world.Friendlies.AddRange(fixturesToPlay);
        var session=new GameSession(world, occupiedSeats:2){ Online=true,SetupComplete=true };
        var host=new NetHost(session,transport,"LocalHost");
        host.Log += message=>Console.WriteLine("Host "+message);
        typeof(TcpTransport).GetMethod("StartKeepAlive",flags)!.Invoke(transport,null);
        var clients=new List<NetClient>();
        void Pump()
        {
            host.Poll();
            foreach(var c in clients) c.Poll();
        }
        void Until(Func<bool> condition,string step)
        {
            var t=Stopwatch.StartNew();
            while(!condition())
            {
                if(t.ElapsedMilliseconds>15000) throw new TimeoutException(step);
                Pump();Thread.Sleep(2);
            }
        }
        int nextPeer=0;
        var connections=new List<Task>();
        // TCP sırası ve içerik korunur. Her iki yönde de ilk baytlar ve gövde ayrı ulaşır.
        // Yalnız bu test için açılan loopback soketlerini kullan.
        static async Task Link(TcpClient left,TcpClient right)
        {
            using (left)
            using (right)
            {
                var a=left.GetStream();var b=right.GetStream();
                async Task Forward(NetworkStream source, NetworkStream target)
                {
                    byte[] data=new byte[65536];
                    int step=0;
                    while(true)
                    {
                        int n=await source.ReadAsync(data);
                        if(n==0)return;
                        await Task.Delay(20+step++%4*5);
                        int first=Math.Min(n,2);
                        await target.WriteAsync(data.AsMemory(0,first));
                        if(n==first)continue;
                        await Task.Delay(2);
                        await target.WriteAsync(data.AsMemory(first,n-first));
                    }
                }
                var up=Forward(a,b);var down=Forward(b,a);
                await Task.WhenAny(up,down);
                left.Close();right.Close();
                try { await Task.WhenAll(up,down); }
                catch(Exception ex) when(ex is IOException or ObjectDisposedException) { /* bağlantı kesme deneyi */ }
            }
        }
        NetClient Join()
        {
            var remote=TcpTransport.Connect("127.0.0.1",port);
            var socket=listener.AcceptTcpClient();
            socket.NoDelay=true;
            if(delayed)
            {
                var upstream=new TcpClient {NoDelay=true};
                upstream.Connect(IPAddress.Loopback,port);
                connections.Add(Link(socket,upstream));
                socket=listener.AcceptTcpClient();
                socket.NoDelay=true;
            }
            accept.Invoke(transport,new object[]{++nextPeer,socket});
            var c=new NetClient(remote,"LocalGuest","test-local-guest") { WhileWaiting=host.Poll };
            clients.Add(c);
            c.Log+=message=>Console.WriteLine("Client "+message);
            if(!c.WaitJoin(15000) || c.Seat!=1 || c.Session.StateHash()!=session.StateHash())
                throw new InvalidDataException("Oturum alınamadı: "+c.RefuseReason);
            return c;
        }
        void Disconnect(NetClient client)
        {
            clients.Remove(client);
            client.Dispose();
            Until(()=>host.MissingSeats().Contains(1),"istemci ayrılması");
        }
        try
        {
            var client=Join();
            file.WriteLine("day,mode,homeGoals,awayGoals,shots,offside,xg,reportHash,localState,hostState,clientState,reloadState,seq,resync,resumedClock,resumedChain");
            foreach (var match in fixturesToPlay)
            {
                string key=match.Key;
                var before=world.Calendar.Today;
                void Check(CommandResult r) { if(!r.Ok)throw new InvalidDataException(r.Message); }
                int slot=Array.FindIndex(Lineup.Pitch,p=>p.Code=="DR");
                int role=RolePlan.Encode(PlayerRole.FullBack,match.Round%2==0?RoleDuty.Defend:RoleDuty.Attack);
                Check(client.Submit(new TacticCommand { Op=TacticOp.SetRole, Slot=b.ActiveTactic, Instr=slot, Level=role }));
                Until(()=>client.Seq==host.Seq && b.Tactic.Roles[slot]==role,"rol komutu");
                if(client.Session.World.GetHumanClub(1).Tactic.Roles[slot]!=role)throw new InvalidDataException("rol eşleşmedi");
                Check(client.Submit(new MatchProgressCommand { MatchKey=key, Chain=5, Clock=300 }));
                Check(client.Submit(new MatchTacticCommand { MatchKey=key, Chain=7,
                    Style=(int)TacticStyle.Gegenpress,Mentality=(int)Mentality.Attacking }));
                Check(host.Submit(new MatchShoutCommand { MatchKey=key, Chain=15, Shout=(int)Shout.Encourage }));
                Until(()=>client.Seq==host.Seq,"komutlar");
                if (session.MatchClock(1,key)!=300 || client.Session.MatchClock(1,key)!=300 ||
                    session.StateHash()!=client.Session.StateHash()) throw new InvalidDataException("Maç komutları farklı");
                // Aynı koltuk, maç bitmeden yeni bir TCP bağlantısıyla döner.
                int retries=client.ResyncCount;
                var progress=session.MatchProgressRaw(1);
                // Yerel karşılaştırma, kesintiden önce ayrılır. Son komut iki yolda bağımsız uygulanır.
                var reference=SaveGame.FromBytes(SaveGame.ToBytes(session,0),out _);
                reference.RemoteDayEnd=false;
                Check(reference.Execute(new MatchProgressCommand { Seat=1, MatchKey=key, Chain=17, Clock=600 }));
                Disconnect(client);
                client=Join();
                int clock=client.Session.MatchClock(1,key);
                var restored=client.Session.MatchProgressRaw(1);
                if(clock!=300 || restored!=progress || restored.key!=key || restored.chain<5 ||
                    client.Seq!=host.Seq || retries!=0)
                    throw new InvalidDataException($"Maça dönüş {clock}, {restored.chain}, {progress.chain}");
                Check(client.Submit(new MatchProgressCommand { MatchKey=key, Chain=17, Clock=600 }));
                Until(()=>client.Seq==host.Seq,"dönüşten sonra komut");
                if(session.MatchClock(1,key)!=600 || client.Session.MatchClock(1,key)!=600 ||
                    session.StateHash()!=client.Session.StateHash())
                    throw new InvalidDataException("Maç saati ilerlemedi");
                if(reference.MatchClock(1,key)!=600 || reference.StateHash()!=session.StateHash())
                    throw new InvalidDataException("Kesintisiz yerel oturumla komut farkı");
                Check(reference.Execute(new AutoPlayCommand { Seat=0, On=true }));
                Check(reference.Execute(new ContinueCommand { Seat=0 }));
                reference.FinishDayEndIfPending();
                session.DeferDayEnd=match.Round%2==0;
                Check(host.Submit(new AutoPlayCommand { On=true }));
                Check(host.Submit(new ContinueCommand()));
                Until(()=>{
                    if(session.DayEndPending)session.PumpDayEnd();
                    if(client.Session.DayEndPending)client.Session.PumpDayEnd();
                    return world.Calendar.Today>before && client.Session.World.Calendar.Today==world.Calendar.Today && host.Seq==client.Seq;
                },"gün sonu");
                var r=session.LastReport(key);
                var remoteReport=client.Session.LastReport(key);
                var localReport=reference.LastReport(key);
                if(r==null || remoteReport==null || localReport==null || hash(localReport)!=hash(r) || hash(remoteReport)!=hash(r))
                    throw new InvalidDataException("Yerel, host ve istemci raporu farklı "+key);
                CheckStats(r,match.Round);
                long expected=reference.StateHash(), server=session.StateHash(), guest=client.Session.StateHash();
                long loaded=SaveGame.FromBytes(SaveGame.ToBytes(session,0),out _).StateHash();
                file.WriteLine($"{match.Round},{(session.DeferDayEnd?"deferred":"sync")},{r.HomeGoals},{r.AwayGoals},{r.Stats.Sum(s=>s.Shots)},{r.Stats.Sum(s=>s.Offsides)},{r.Stats.Sum(s=>s.Xg):F6},{hash(r)},{expected},{server},{guest},{loaded},{host.Seq},{client.ResyncCount},{clock},{restored.chain}");
                file.Flush();
                if(expected!=server || guest!=server || loaded!=server || client.ResyncCount!=0)
                    throw new InvalidDataException("Gün sonu durumları farklı "+key);
            }
            Disconnect(client);
            Join();
            Console.WriteLine("Yeniden katılım ve oturum özeti aynı.");
        }
        finally
        {
            foreach(var c in clients)c.Dispose();
            host.Dispose();
            if(!Task.WaitAll(connections.ToArray(),5000))throw new TimeoutException("Yerel bağlantılar kapanmadı");
        }
    }
}
