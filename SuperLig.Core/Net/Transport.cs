using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using SuperLig.Core.Model;

namespace SuperLig.Core.Net
{
    /// <summary>
    /// Taşıma katmanı soyutlaması: eşler (peer) arasında sıralı, güvenilir, çerçeveli bayt paketleri. Host'ta her istemci bir eş numarasıdır; istemcide tek eş (host) 0.
    /// Olaylar arka plan iş parçacığında kuyruğa girer, <see cref="Poll"/> ana iş parçacığında (Unity Update / konsol döngüsü) dağıtır — oyun mantığı tek iş parçacığında kalır.
    /// Bugün TCP (LAN / port yönlendirme / VPN); ileride Unity Relay ile aynı arayüz.
    /// </summary>
    public interface INetTransport : IDisposable
    {
        bool IsHost { get; }
        event Action<int> PeerConnected;
        event Action<int> PeerDisconnected;
        event Action<int, byte[]> Received;
        void Send(int peer, byte[] data);
        /// <summary>Kuyruktaki olayları dağıtır (ana iş parçacığında çağrılır).</summary>
        void Poll();
        void Disconnect(int peer);
    }

    /// <summary>
    /// TCP taşıma: çerçeve = 4 bayt uzunluk (little-endian) + veri. Host TcpListener ile dinler, her istemci için okuma iş parçacığı; istemci tek bağlantı.
    /// Bağlantı kopunca PeerDisconnected. Nagle kapalı (küçük komut paketleri gecikmesin).
    ///
    /// KALP ATIŞI (her iki uçta, ARKA PLAN iş parçacığında — oyunun ana iş parçacığından bağımsız): her GameConfig.NetPingSeconds saniyede her eşe boş çerçeve (uzunluk 0; Received'a gitmez) yollanır, okuma iş parçacığı
    /// her çerçevede eşin son görülme anını yazar; NetTimeoutSeconds boyunca hiç çerçeve gelmeyen eş kopmuş sayılır (Disconnect → PeerDisconnected). Ana iş parçacığı uzun süre meşgul olsa da
    /// (kayıt yükleme, 1,5 MB anlık görüntü çözme, gün sonu maçlarını bekleme) kalp atışı sürer — sahte kopma olmaz; yalnız ağ gidince, makine uyuyunca ya da süreç ölünce kesilir. KeepAlive = false: bu uç ne yollar ne
    /// zaman aşımı sayar (yalnız konsol denemesinde sessiz eşi taklit etmek için).
    /// </summary>
    public sealed class TcpTransport : INetTransport
    {
        public const int MaxFrame = 64 * 1024 * 1024;   // anlık görüntü ~1,3 MB; üst sınır güvenlik için
        public bool IsHost { get; }
        public int Port { get; }
        public event Action<int> PeerConnected;
        public event Action<int> PeerDisconnected;
        public event Action<int, byte[]> Received;

        private readonly ConcurrentQueue<Action> _events = new ConcurrentQueue<Action>();
        private readonly ConcurrentDictionary<int, Peer> _peers = new ConcurrentDictionary<int, Peer>();
        private TcpListener _listener;
        private Thread _acceptThread;
        private int _nextPeer = 1;
        private volatile bool _closed;

        private sealed class Peer
        {
            public TcpClient Client; public NetworkStream Stream; public readonly object SendLock = new object(); public Thread Reader;
            public long LastSeen;   // son çerçevenin geldiği an (Stopwatch zaman damgası; okuma iş parçacığı yazar)
        }

        /// <summary>Kalp atışı açık mı (varsayılan açık). Kapalıyken bu uç boş çerçeve yollamaz ve zaman aşımı saymaz — konsol denemesinde sessiz (donmuş / ağı gitmiş) eşi taklit eder.</summary>
        public bool KeepAlive { get; set; } = true;
        private Thread _keepAliveThread;
        private static readonly byte[] Empty = new byte[0];

        private void StartKeepAlive()
        {
            _keepAliveThread = new Thread(KeepAliveLoop) { IsBackground = true, Name = "SuperLig.KeepAlive" };
            _keepAliveThread.Start();
        }

        /// <summary>Arka plan: her NetPingSeconds'ta boş çerçeve, her turda sessiz eş denetimi (NetTimeoutSeconds).</summary>
        private void KeepAliveLoop()
        {
            long lastPing = 0;
            while (!_closed)
            {
                Thread.Sleep(50);
                if (!KeepAlive) continue;
                var c = GameConfig.Current; long now = System.Diagnostics.Stopwatch.GetTimestamp(); double f = System.Diagnostics.Stopwatch.Frequency;
                bool ping = (now - lastPing) / f >= c.NetPingSeconds; if (ping) lastPing = now;
                foreach (var kv in _peers.ToArray())
                {
                    if (ping) Send(kv.Key, Empty);
                    if ((now - Interlocked.Read(ref kv.Value.LastSeen)) / f > c.NetTimeoutSeconds) { LastTimeout = $"eş {kv.Key} {c.NetTimeoutSeconds:0.#} sn sessiz — kopmuş sayıldı"; Disconnect(kv.Key); }
                }
            }
        }
        /// <summary>Son zaman aşımı açıklaması (günlük için; NetHost / NetClient kopma olayında okur).</summary>
        public string LastTimeout { get; private set; }
        /// <summary>Eşten son çerçevenin (kalp atışı dâhil) üstünden geçen süre (sn); eş yoksa 0. Kalp atışı her NetPingSeconds'ta geldiğinden bundan belirgin uzun sessizlik bağlantının takıldığını gösterir
        /// (henüz kopmuş sayılmadan — NetStallSeconds; NetClient.Stalled).</summary>
        public double SilenceSeconds(int peer) => _peers.TryGetValue(peer, out var p) ? (System.Diagnostics.Stopwatch.GetTimestamp() - Interlocked.Read(ref p.LastSeen)) / (double)System.Diagnostics.Stopwatch.Frequency : 0;

        private TcpTransport(bool host, int port) { IsHost = host; Port = port; }

        /// <summary>Host: verilen portta dinlemeye başlar (0.0.0.0).</summary>
        public static TcpTransport Host(int port)
        {
            var t = new TcpTransport(true, port);
            t._listener = new TcpListener(IPAddress.Any, port);
            t._listener.Start();
            t._acceptThread = new Thread(t.AcceptLoop) { IsBackground = true, Name = "SuperLig.Accept" };
            t._acceptThread.Start();
            t.StartKeepAlive();
            return t;
        }

        /// <summary>İstemci: host'a bağlanır (zaman aşımı ms). Eş numarası 0.</summary>
        public static TcpTransport Connect(string host, int port, int timeoutMs = 5000)
        {
            var t = new TcpTransport(false, port);
            var client = new TcpClient { NoDelay = true };
            var task = client.ConnectAsync(host, port);
            if (!task.Wait(timeoutMs)) { client.Close(); throw new TimeoutException($"{host}:{port} yanıt vermedi"); }
            t.AddPeer(0, client);
            t.StartKeepAlive();
            return t;
        }

        private void AcceptLoop()
        {
            while (!_closed)
            {
                TcpClient c;
                try { c = _listener.AcceptTcpClient(); } catch { break; }
                c.NoDelay = true;
                int id = Interlocked.Increment(ref _nextPeer);
                AddPeer(id, c);
            }
        }

        private void AddPeer(int id, TcpClient client)
        {
            var p = new Peer { Client = client, Stream = client.GetStream(), LastSeen = System.Diagnostics.Stopwatch.GetTimestamp() };
            _peers[id] = p;
            p.Reader = new Thread(() => ReadLoop(id, p)) { IsBackground = true, Name = "SuperLig.Read" + id };
            p.Reader.Start();
            _events.Enqueue(() => PeerConnected?.Invoke(id));
        }

        private void ReadLoop(int id, Peer p)
        {
            var len = new byte[4];
            try
            {
                while (!_closed)
                {
                    ReadExact(p.Stream, len, 4);
                    Interlocked.Exchange(ref p.LastSeen, System.Diagnostics.Stopwatch.GetTimestamp());   // her çerçeve (kalp atışı dâhil) eşi canlı gösterir
                    int n = BitConverter.ToInt32(len, 0);
                    if (n < 0 || n > MaxFrame) throw new InvalidDataException("çerçeve boyu " + n);
                    if (n == 0) continue;   // kalp atışı: oyuna gitmez
                    var buf = new byte[n];
                    ReadExact(p.Stream, buf, n);
                    Interlocked.Exchange(ref p.LastSeen, System.Diagnostics.Stopwatch.GetTimestamp());   // büyük çerçeve (anlık görüntü) okunurken geçen süre sessizlik sayılmasın
                    _events.Enqueue(() => Received?.Invoke(id, buf));
                }
            }
            catch { }
            finally
            {
                if (_peers.TryRemove(id, out _)) { try { p.Client.Close(); } catch { } _events.Enqueue(() => PeerDisconnected?.Invoke(id)); }
            }
        }

        private static void ReadExact(NetworkStream s, byte[] buf, int n)
        {
            int off = 0;
            while (off < n)
            {
                int k = s.Read(buf, off, n - off);
                if (k <= 0) throw new IOException("bağlantı kapandı");
                off += k;
            }
        }

        public void Send(int peer, byte[] data)
        {
            if (!_peers.TryGetValue(peer, out var p)) return;
            try
            {
                lock (p.SendLock)
                {
                    p.Stream.Write(BitConverter.GetBytes(data.Length), 0, 4);
                    if (data.Length > 0) p.Stream.Write(data, 0, data.Length);
                    p.Stream.Flush();
                }
            }
            catch { Disconnect(peer); }
        }

        public void Poll()
        {
            while (_events.TryDequeue(out var a)) { try { a(); } catch (Exception ex) { Console.Error.WriteLine("net olay hatası: " + ex); } }
        }

        public void Disconnect(int peer)
        {
            if (_peers.TryRemove(peer, out var p)) { try { p.Client.Close(); } catch { } _events.Enqueue(() => PeerDisconnected?.Invoke(peer)); }
        }

        public IEnumerable<int> Peers => _peers.Keys.ToList();

        public void Dispose()
        {
            _closed = true;
            try { _listener?.Stop(); } catch { }
            foreach (var id in _peers.Keys.ToList()) { if (_peers.TryRemove(id, out var p)) { try { p.Client.Close(); } catch { } } }
        }

        /// <summary>Bu makinenin yerel ağ adresleri (host'un arkadaşlarına söyleyeceği IP'ler; loopback hariç, IPv4).</summary>
        public static List<string> LocalAddresses()
        {
            var list = new List<string>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                        if (ua.Address.AddressFamily == AddressFamily.InterNetwork) list.Add(ua.Address.ToString());
                }
            }
            catch { }
            return list;
        }
    }
}
