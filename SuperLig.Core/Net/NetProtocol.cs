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
        public const string GameVersion = "0.6.2";
        /// <summary>Protokol sürümü: Hello'da gönderilir, tutmazsa host Refuse der. Kayıt / kodek / anlık görüntü biçimi değişen her yayında artırılır — eski derleme yeni host'a bağlanamaz (yoksa farklı kodla aynı maçı oynayıp ayrı sonuçlar görürlerdi).</summary>
        public const int Version = 60;   // 60: antrenman takviminde boşaltılan gün kayıttan düşer (CLEAR NEXT WEEK — TrainingCommand iki seans None; durum değişti); 59: scoutların aylık masrafı (Scouting; GameConfig.ScoutExpenseMonthly*) ve Coaching kalemi Staff Wages'a (defter değişti); 58: FA Cup lig kadro listesiyle (ayrı kupa listesi kalktı — uygunluk ve gün kilidi değişti); 57: vekil yönetim (SeatAiCommand, Welcome'da vekil maskesi; kayıtlı oyunda koltuk menajer adına göre); 56: top hızının dengesi (pas okuma payı MatchBallRead, kesme olasılıkları MatchIntercept*, MatchFinishBias 0,15 — motor değişti); 55: yaş yükü (GameConfig.Age* — 30 üstü oyuncuda toparlanma, maç içi yorulma, sakatlık riski ve iyileşme; motor ve günlük adım değişti); 54: top hızı ×1,25 (GameConfig.MatchBallSpeed — motor değişti: eski derleme aynı seed'le farklı maç hesaplar); 53: host bildirimi (Msg.Notice — kayıt sırasında "Saving game…" herkese); 52: kalp atışı (Ping / Pong zorunlu, sessiz kopma tespiti) ve maç devralma komutu (MatchTakeoverCommand — kopan menajerin maçını AI sürdürür; paket biçimi değişti); 51: kadro kaydı bütün liste (RegistrationCommand.Ids — SUBMIT; paket biçimi değişti); 50: draft kapanışında ön scoutlama (scout kadrosu listenin derecelerini yükseltir; durum değişti); 49: personel etkileri kapsama ölçüsüyle, sakatlık iyileşmesi fizyo tedavi hızıyla birikir (kayıt v80 Injury.Progress; durum değişti); 48: personel bütçesi (SetBudgetCommand.Staff; kayıt v79 ClubBudget.Staff — personel maaşları ayrı tavandan, toplam €700M); 47: teknik ekip ve scout (StaffCommand; kayıt v78 World.Staff, Club.StaffIds, draft personel adımı; bütçede Coaching / Scouting kalemi yok); 46: sabit açılış bakiyesi (kayıt v76; StartCash, SaleToTransferBudgetPct); 45: vadeli kredi (LoanDecideCommand.Term; LoanCommand.Term / LoanId; kayıt v75 Club.Loans); 44: tek kasa (FM; kayıt v74 — açılış bakiyesi kalan transfer bütçesi + ayrılmış maaşlar, transfer bütçesi sınır); 43: iki kasa (geri alındı); 42: kadro kaydı (RegistrationCommand; anlık görüntüde Club.Registered, kayıt v72); 41: maç motoru değişti — şut payı freni, tehlikeli adama markaj, çalım tavanı, yıldız freni (gol / şut başına) — eski derleme aynı seed'le farklı maç hesaplar; 40: kiralık listesi (TransferListCommand.Loan; paket biçimi değişti, kayıt v70); 39: tek kasa — transfer bütçesi harcama sınırı, kasa bütün akışları taşır (kayıt v69 — kasa akışı değişti); 38: gelen kutusu mesajında MatchKey (kayıt v68 — anlık görüntü biçimi değişti); 37: iki kasa (genel bakiye / transfer bütçesi; kayıt v67 — kasa akışı değişti), U21 gençlik sözleşmeleri; 36: transfer listesi komutu ve yapay zekâ kulübüne satış (kayıt v65 — paket ve anlık görüntü biçimi değişti); 35: kombine komutu (SeasonTicketCommand) ve alanları (kayıt v64 — paket ve anlık görüntü biçimi değişti), maç günü geliri / gideri seyirci başına; 34: kulüpte sponsorluk alanları (kayıt v63 — anlık görüntü biçimi değişti); 33: finans defteri satırında Cash bayrağı, draft bonservisleri StartUp, aylık işletme payları (kayıt v62 — anlık görüntü biçimi değişti); motor kadro havuzu A takımı + U21, çözülemeyen kağıt yeniden kurulur, seçeneksiz karar güvencesi (motor değişti); yapay zekâ U21 takviyesi dinlenme süzgecinden sonra; 32: değişiklik duraklamaları (5 değişiklik / 3 duraklama, devre arası hariç), yedek yuvası 12 (Avrupa'da 12, yurt içinde 9 kadroya girer); 31: sakatlık bütün kulüplerde iyileşir, maç / antrenman sakatlık oranı ve ağırlık payları, yapay zekâ kadrosu eksikse U21'den (durum değişti); 30: geçilen savunmacı sürücüyü peşinden kovalar, arkadan kovalayanın yolu sürücünün gövdesinden geçmez, ileri oyuncunun önü açıkken serbest koşusu (motor değişti); 29: taç (çizgi dibi mücadelesi ve uzaklaştırma taça çıkar, elden atış — motor değişti); 28: markaj (adam alan sayısı, markajcının müdahale ve faul payı — motor değişti); 27: savunma hattı (mentalite payı, hatlar arası boşluk, kaleci çıkış menzili — motor değişti); 26: savunma geçişi (Regroup yavaşlatır, hemen şekle koşar; karşı pres yeterli adam ister; mentalite payı — motor değişti); 25: müdahale talimatı üç kademe (0,1 / 0,5 / 0,9; geçilen savunmacının çıkış süresi talimatla — motor değişti); 24: rakip kaleciye baskı talimatı kaldırıldı (15 kademe; paket biçimi değişti, motor değişti: kaleciye baskı yok); 23: uzaktan şut talimatı (16 kademe; paket biçimi değişti, motor değişti: uzaktan şut düğmesi sabırdan ayrıldı, blok derinliği); 22: pas alımı talimatı (15 kademe; paket biçimi değişti, motor değişti: ara pas, koşucu, blok sıkıştırma); 21: orta sıklığı (Crossing) talimatı kaldırıldı (14 kademe; paket biçimi değişti); 20: orta türü ve korner talimatları kaldırıldı, Shooting → Patience (15 kademe; paket biçimi değişti, motor değişti); 19: geçiş talimatı (koşucu sayısı, uzun çıkış, geçiş pas sapması, mentalite payı — motor değişti); 18: kaleci dağıtımı talimatı kaldırıldı (17 kademe; paket biçimi değişti), zaman geçirme üç kademe + maç durumu + geciktirme kartı — motor değişti; 17: yapay zekâ sezon stili olağan ilk 11'den (maç kadrosundan değil) — iki uç aynı taktiği kurmalı; 16: yapay zekâ stil zarı ve bağlama göre stil (kontra / otobüs, puan tablosu payı) — iki uç aynı taktiği kurmalı; 15: karşı pres (stil tabanı, rakip yarıda tetik, ikinci presçi, hemen müdahale, toparlanma sprinti — motor değişti), kayıt v55; 14: takım antrenmanının maça etkisi (alan seviyeleri; motor değişti), kayıt v55; 13: tempo / pas doğrudanlığı / çalım (3 kademe) kalibrasyonu, top kazanma geçiş sırası düzeltmesi (motor değişti); draft kuralları (liste ≥ 25 ve bütçe ≥ 0, açık artırma teklif sınırı, tamamlama turu) — kayıt biçimi aynı (v54); 12: yorgunluk kalibrasyonu (metre başı enerji yarıya — motor değişti); 11: maç formu yorgunluğu (motor değişti), hazırlık maçları genel sayaçlara yazılmaz, kayıt v51; 10: kadro geri alma komutu (LineupOp.Restore); 9: yapay zekâ kulüplerine gerçek stad kapasitesi, tam dolu stat 5–50 eksik (seyirci ev sahibi çarpanını değiştirir), kayıt v50; 8: orta çözümü (hava düellosu), pres (baskıda pas hatası, enerji), üç kademeli şut / orta, otomatik oynatma komutu — motor değişti; 7: bağırış komutu (MatchShout) ve maç içi ruh hali — motor değişti; 6: talimat paketi 18 kademe (ofsayt tuzağı kaldırıldı), kayıt v49; 5: maç motoru değişti (yapay zekâ taktiği hazırlığı, yıldız freni, kanat şutu, ceza sahası boş topu) — eski derleme aynı seed'le farklı maç hesaplar, bağlanamasın
        public const int DefaultPort = 7777;

        public enum Msg : byte { Hello = 1, Welcome, Refuse, Cmd, Apply, Reject, Lobby, Resync, Ping, Pong, Notice }   // Notice: host'tan herkese kısa bildirim (metin; ör. "Saving game…") — durumu değiştirmez, arayüz bildirim olarak gösterir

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
