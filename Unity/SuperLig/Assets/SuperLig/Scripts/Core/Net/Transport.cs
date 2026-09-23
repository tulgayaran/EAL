using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;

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
        }

        private TcpTransport(bool host, int port) { IsHost = host; Port = port; }

        /// <summary>Host: verilen portta dinlemeye başlar (0.0.0.0).</summary>
        public static TcpTransport Host(int port)
        {
            var t = new TcpTransport(true, port);
            t._listener = new TcpListener(IPAddress.Any, port);
            t._listener.Start();
            t._acceptThread = new Thread(t.AcceptLoop) { IsBackground = true, Name = "SuperLig.Accept" };
            t._acceptThread.Start();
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
            var p = new Peer { Client = client, Stream = client.GetStream() };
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
                    int n = BitConverter.ToInt32(len, 0);
                    if (n < 0 || n > MaxFrame) throw new InvalidDataException("çerçeve boyu " + n);
                    var buf = new byte[n];
                    ReadExact(p.Stream, buf, n);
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
                    p.Stream.Write(data, 0, data.Length);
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
