using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SuperLig.Core.Net
{
    /// <summary>
    /// Ağ iletişim kuralları (host otoriter, kilit-adım): istemci komut GÖNDERİR, host doğrulayıp uygular, kabul edilen komutu SIRA NUMARASIYLA herkese yayınlar (Apply);
    /// her uç aynı komutları aynı sırayla kendi dünya kopyasında çalıştırır (çekirdek deterministik — aynı seed, aynı komutlar → aynı durum). Katılan istemciye host TAM ANLIK GÖRÜNTÜ
    /// (kayıt dosyasının aynısı + ayarlar) gönderir; her Apply'da host'un durum özeti (hash) de gider, tutmazsa istemci yeniden anlık görüntü ister (Resync).
    /// </summary>
    public static class NetProtocol
    {
        /// <summary>Oyunun sürüm etiketi (menünün altında "version X.Y.Z"). Arkadaşlara gönderilen her derlemede artar.</summary>
        public const string GameVersion = "0.5.0";
        /// <summary>Protokol sürümü: Hello'da gönderilir, tutmazsa host Refuse der. Kayıt / kodek / anlık görüntü biçimi değişen her yayında artırılır — eski derleme yeni host'a bağlanamaz (yoksa farklı kodla aynı maçı oynayıp ayrı sonuçlar görürlerdi).</summary>
        public const int Version = 12;   // 12: yorgunluk kalibrasyonu (metre başı enerji yarıya — motor değişti); 11: maç formu yorgunluğu (motor değişti), hazırlık maçları genel sayaçlara yazılmaz, kayıt v51; 10: kadro geri alma komutu (LineupOp.Restore); 9: yapay zekâ kulüplerine gerçek stad kapasitesi, tam dolu stat 5–50 eksik (seyirci ev sahibi çarpanını değiştirir), kayıt v50; 8: orta çözümü (hava düellosu), pres (baskıda pas hatası, enerji), üç kademeli şut / orta, otomatik oynatma komutu — motor değişti; 7: bağırış komutu (MatchShout) ve maç içi ruh hali — motor değişti; 6: talimat paketi 18 kademe (ofsayt tuzağı kaldırıldı), kayıt v49; 5: maç motoru değişti (yapay zekâ taktiği hazırlığı, yıldız freni, kanat şutu, ceza sahası boş topu) — eski derleme aynı seed'le farklı maç hesaplar, bağlanamasın
        public const int DefaultPort = 7777;

        public enum Msg : byte { Hello = 1, Welcome, Refuse, Cmd, Apply, Reject, Lobby, Resync, Ping, Pong }

        public sealed class LobbySeat { public int Seat; public string Name; public string Club; public bool Connected; public bool SetupDone; public bool Ready; }

        public static byte[] Pack(Msg type, Action<BinaryWriter> body)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, Encoding.UTF8, true)) { w.Write((byte)type); body?.Invoke(w); }
            return ms.ToArray();
        }

        public static void WriteBytes(BinaryWriter w, byte[] b) { w.Write(b?.Length ?? 0); if (b != null && b.Length > 0) w.Write(b); }
        public static byte[] ReadBytes(BinaryReader r) { int n = r.ReadInt32(); return n > 0 ? r.ReadBytes(n) : Array.Empty<byte>(); }

        public static void WriteLobby(BinaryWriter w, List<LobbySeat> seats)
        {
            w.Write(seats.Count);
            foreach (var s in seats) { w.Write(s.Seat); w.Write(s.Name ?? ""); w.Write(s.Club ?? ""); w.Write(s.Connected); w.Write(s.SetupDone); w.Write(s.Ready); }
        }
        public static List<LobbySeat> ReadLobby(BinaryReader r)
        {
            int n = r.ReadInt32(); var list = new List<LobbySeat>();
            for (int i = 0; i < n; i++) list.Add(new LobbySeat { Seat = r.ReadInt32(), Name = r.ReadString(), Club = r.ReadString(), Connected = r.ReadBoolean(), SetupDone = r.ReadBoolean(), Ready = r.ReadBoolean() });
            return list;
        }
    }
}
