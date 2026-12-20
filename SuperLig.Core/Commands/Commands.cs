using System;
using System.Collections.Generic;
using SuperLig.Core.Model;

namespace SuperLig.Core.Commands
{
    /// <summary>
    /// Menajerin her hareketi bir komuttur. Tek oyunculuda yerel işlenir; ağda istemci komutu host'a gönderir,
    /// host aynı işleyiciyle uygular. UI dünyayı doğrudan değiştirmez.
    /// </summary>
    public abstract class Command
    {
        /// <summary>Komutu veren insan koltuğu (0–3).</summary>
        public int Seat { get; set; }
        public abstract string Describe();
        /// <summary>Günlük satırı (dünya ile: oyuncu kimliği yerine adı). Varsayılan Describe().</summary>
        public virtual string Describe(World world) => Describe();
        /// <summary>Günlüğe genel "komut" satırı yazılsın mı (false: işleyici kendi ayrıntılı satırını yazar — liste ekle/çıkar gibi sık komutlar iki kez görünmesin).</summary>
        public virtual bool LogCommand => true;
        protected static string PlayerName(World world, int id) => world?.GetPlayer(id)?.Name ?? id.ToString();
    }

    /// <summary>Günü bitirdim — 4 koltuk da deyince gün ilerler.</summary>
    public sealed class ContinueCommand : Command
    {
        public override string Describe() => "Continue";
    }

    /// <summary>Continue'yu geri al (henüz gün ilerlemediyse).</summary>
    public sealed class CancelContinueCommand : Command
    {
        public override string Describe() => "Continue iptal";
    }

    /// <summary>GO TO MATCH: menajer bugünkü maçına hazır (kadro kurulu). Çevrimiçi oyunda bugün maçı olan bütün menajerler deyince maç ekranları birlikte açılır; o zamana kadar WAITING.</summary>
    public sealed class MatchReadyCommand : Command
    {
        public override string Describe() => "Maça hazır";
    }

    /// <summary>Canlı maç ilerlemesi (kilit adım — iki insan kulübünün maçı): "motorum şu sahipliğe girdi; bu ve daha küçük sahiplikler için başka komut göndermeyeceğim".
    /// Karşı taraf bu sahipliğe ancak bu mesaj geldikten sonra girer, böylece iki ekrandaki motor aynı komutları aynı sahiplikte uygular. int.MaxValue = maç bitti / EXIT (artık beklenmez).
    /// Dünyayı değiştirmez, günlüğe yazılmaz, kayda girmez.</summary>
    public sealed class MatchProgressCommand : Command
    {
        public string MatchKey { get; set; }
        public int Chain { get; set; }
        /// <summary>Menajerin EKRANININ o maçtaki saniyesi (−1: bildirilmedi). Öteki bilgisayarlar o maçın skorunu ve dakikasını bu ana kadar gösterir (GameSession.MatchClock): gol, menajerin kendi ekranında
        /// olduktan SONRA skor tablolarına düşer — motorlar önden hesapladığından (bildirilen sahipliğin sonuna kadar) gol tablolara 3–5 sn erken yansıyordu. Yalnız gösterim içindir: oyunun durumuna ve kayda girmez.</summary>
        public int Clock { get; set; } = -1;
        /// <summary>Menajer maçını DURDURDU mu (❚❚, devre arası, başlama vuruşundan önce, sakatlık / kırmızı kart duraklaması; EXIT). Her bildirim o anki durumu taşır. Öteki bilgisayarlar bununla
        /// "Waiting for <menajer>…" yazar: iki insanın maçında rakibin ekranı da bekler (ikisi aynı anı izlesin), o maçı seyreden menajerin ekranı da. Yalnız gösterim: oyunun durumuna ve kayda girmez.</summary>
        public bool Paused { get; set; }
        /// <summary>Ekranın o maçtaki anı, milisaniye (−1: bildirilmedi) ve o anki akış hızı (maç sn / gerçek sn: 0 duruyor, ×1 ≈ 1,2, haylayt arası ileri sarma 60). O maçı SEYREDEN ekranlar (LATEST SCORES › WATCH ▶)
        /// menajerin ekranını bununla birebir izler — aynı an, aynı hız, ileri sarma dâhil (kısa bir gecikmeyle). Hız değişince hemen, yoksa yarım saniyede bir gider. Yalnız gösterim: oyunun durumuna ve kayda girmez.</summary>
        public int ScreenMs { get; set; } = -1;
        public float Rate { get; set; }
        /// <summary>İLERİ SARMAYA HAZIR (HIGHLIGHTS görünümü): ekranımda gösterilecek haylayt kalmadı — ileri sarmak istiyorum ya da sarıyorum. İki insanın maçında ekranlar birlikte ileri sarar
        /// (MatchPage — ekran eşitlemesi): biri hazır olunca öteki de hazır olana kadar sahayı izlemeyi sürdürür; ikisi de hazırken sarılır. Yalnız gösterim: oyunun durumuna ve kayda girmez.</summary>
        public bool Want { get; set; }
        public override bool LogCommand => false;
        public override string Describe() => $"Maç ilerlemesi: {MatchKey} sahiplik {Chain}";
    }

    /// <summary>Maç SEYRİ bildirimi (LATEST SCORES › WATCH ▶): "şu maçı seyrediyorum" (MatchKey) ya da "seyirden çıktım" (MatchKey boş). Öteki bilgisayarlar o maçın ekranının üstüne seyredenleri yazar
    /// ("Watchers: Memo, Erenov" — maçı oynayan menajerin ve öteki seyircilerin ekranında; GameSession.WatcherMask). Kopan koltuk için host üretir (seyirden düşer).
    /// Dünyayı değiştirmez, günlüğe yazılmaz, kayda / anlık görüntüye / durum özetine girmez; gün geçince silinir.</summary>
    public sealed class MatchWatchCommand : Command
    {
        public string MatchKey { get; set; }
        public override bool LogCommand => false;
        public override string Describe() => string.IsNullOrEmpty(MatchKey) ? "Maç seyri: çıktı" : $"Maç seyri: {MatchKey}";
    }

    /// <summary>Çevrimdışı kalan menajerin maçını yapay zekâ devralır (yalnız HOST üretir, kopan koltuk adına — NetHost.Poll, GameConfig.NetTakeoverSeconds): maç kaydına Kind 5 komutu girer (Chain = koltuğun bildirdiği
    /// son sahiplik + 1 — kimse o sahipliği geçmediği için canlı görüntü herkeste aynı kalır), motor o takımı o sahiplikten AI kulübü gibi yönetir (MatchSim.ApplyTakeover), koltuğun ilerlemesi "bitti" sayılır, o maça bir daha komut verilemez.</summary>
    public sealed class MatchTakeoverCommand : Command
    {
        public string MatchKey { get; set; }
        public int Chain { get; set; }
        public override string Describe() => $"Maç devralma (AI): {MatchKey} sahiplik {Chain}";
    }

    /// <summary>VEKİL YÖNETİM (AI koltuğu; karar): çevrimiçi oyunda gelmeyen / dönemeyen menajerin kulübünü HOST yapay zekâya emanet eder (On) — yalnız host (koltuk 0) verir, yalnız draft bittikten sonra, hedef dolu bir
    /// insan koltuğu (host'un kendisi değil). Vekil yalnız İDARE eder: koltuk hep hazır sayılır (gün ve maç onu beklemez), maç kadrosu menajerin taktiğiyle kurulur ve maçı yapay zekâ yönetir, antrenman boş günlerde
    /// şablonla yürür, son günü gelen kadro kaydı kendiliğinden dolar; oyuncu alınmaz / satılmaz (satış teklifi gelmez), gelen kutusundaki sorular menajeri bekler. Off: koltuk yine menajerindir — host elle verir ya da
    /// menajer bağlanınca host kendiliğinden üretir (NetHost.HandleHello). Oturum düzeyindedir: kayda girmez (diskten yüklenen oyunda bütün koltuklar yeniden insandır), anlık görüntüyle (Welcome) gider.</summary>
    public sealed class SeatAiCommand : Command
    {
        public int TargetSeat { get; set; }
        public bool On { get; set; }
        public override string Describe() => $"Vekil yönetim (AI): koltuk {TargetSeat} {(On ? "devredildi" : "menajerine döndü")}";
    }

    /// <summary>Galibiyet primi (MATCH DAY sayfası): bugünkü maç için takıma vadedilen toplam para (€; 0 = prim yok). GO TO MATCH'e basılana kadar değiştirilebilir; kazanılırsa maç sonunda kasadan düşer.</summary>
    public sealed class MatchBonusCommand : Command
    {
        public long Amount { get; set; }
        public override string Describe() => $"Galibiyet primi: {Money.Format(Amount)}";
    }

    /// <summary>Bilet fiyatı (FINANCES › Tickets): stadın bir bölümüne (Stadium.Section kodu) € fiyat — karşı tribündeki eşine de yazılır (Stadium.MirrorCode: dört fiyat grubu); sonraki ev maçından geçerli (günün maçı sabah kesinleşmiştir).</summary>
    public sealed class TicketPriceCommand : Command
    {
        public string Section { get; set; }
        public int Price { get; set; }
        public override string Describe() => $"Bilet fiyatı: {Section} €{Price}";
    }

    /// <summary>Transfer listesi (Loan = false; oyuncu sayfası › Contract ya da sağ tık menüsü, kendi oyuncum): Listed = true listeye koyar (AskingPrice: istenen bonservis, €; 0 = fiyat yok),
    /// false çıkarır; listedeki oyuncuya yapay zekâ kulüpleri teklif getirir (Sim.SaleAi). Kiralık listesi: Loan = true, Listed → kiralığa açık.</summary>
    /// <summary>Kadro kaydı (Squad › Registration; Sim.Registration): List 0 lig / 1 kupa / 2 Avrupa. AutoFill → liste kendiliğinden doldurulur (en iyiler, 25); değilse PlayerId listeye yazılır (Register) ya da
    /// listeden çıkarılır. Yalnız düzenlenebilirken (son güne kadar, sonra transfer penceresi açıkken ya da bekleyen kayıt sorusu varken); liste Max'ı aşamaz.</summary>
    /// <summary>Kadro kaydı. Arayüz listeyi TASLAK olarak düzenler ve SUBMIT ile bütün listeyi tek seferde gönderir (Ids; 20–25 A takımı oyuncusu, gelen kutusuna onay düşer). Tek oyuncu ekle / çıkar (PlayerId, Register)
    /// ve kendiliğinden doldur (AutoFill) biçimleri konsol testleri ve otomatik oynatma içindir.</summary>
    public sealed class RegistrationCommand : Command
    {
        public int List { get; set; }
        public int PlayerId { get; set; }
        public bool Register { get; set; }
        public bool AutoFill { get; set; }
        /// <summary>Bütün liste (SUBMIT): null değilse PlayerId / Register / AutoFill yok sayılır.</summary>
        public int[] Ids { get; set; }
        public override string Describe() => Ids != null ? $"Kadro kaydı {List}: liste gönderildi ({Ids.Length} oyuncu)" : AutoFill ? $"Kadro kaydı {List}: otomatik doldur" : $"Kadro kaydı {List}: {PlayerId} {(Register ? "listeye" : "listeden")}";
    }

    public sealed class TransferListCommand : Command
    {
        public int PlayerId { get; set; }
        public bool Listed { get; set; }
        public long AskingPrice { get; set; }
        public bool Loan { get; set; }
        public override string Describe() => $"{(Loan ? "Kiralık" : "Transfer")} listesi: {PlayerId} {(Listed ? "listeye" : "listeden")} {AskingPrice}";
    }

    /// <summary>Kendi oyuncusunu kulüplere önerir (Offer to Clubs): Price istenen bonservis (€; 0 = piyasa değeri). İlgilenen yapay zekâ kulüpleri birkaç gün içinde teklif getirir ya da ilgilenmez
    /// (GameSession.OfferToClubs, Sim.SaleAi).</summary>
    public sealed class OfferToClubsCommand : Command
    {
        public int PlayerId { get; set; }
        public long Price { get; set; }
        public override string Describe() => $"Kulüplere önerme: {PlayerId} {Price}";
        public override string Describe(World world) => $"Kulüplere önerme: {PlayerName(world, PlayerId)} {Money.Format(Price)}";
    }

    /// <summary>Kombine satışı (FINANCES › Tickets, PUT ON SALE): sezon başındaki MUST RESPOND sorusunun yanıtı — maç bileti fiyatları teyit edilmiş sayılır, indirim yüzdesiyle kombineler satılır (Sim.SeasonTickets.Sell), sonuç tablosu gelen kutusuna.</summary>
    /// <summary>Forma seçimi (Squad › Kits): iç saha (Away = false) ya da deplasman forması için dört seçenekten biri (KitStyle: Plain · PlainAlt · Stripes · Halves). Her zaman verilebilir; ağda taşınır (CommandCodec), kayda girer.</summary>
    public sealed class KitCommand : Command
    {
        public bool Away { get; set; }
        public KitStyle Style { get; set; }
        public override string Describe() => $"Forma: {(Away ? "deplasman" : "iç saha")} → {Style}";
    }

    /// <summary>Duran top vurucu listesi (Squad › Set Pieces): Kind listesinin yeni hâli — sıralı oyuncu kimlikleri (A takımından, tekrarsız, en çok GameConfig.SetPieceListMax; boş = liste yok, motor seçer).
    /// GO TO MATCH'ten gün sonuna kadar kilitlidir (kadro ve taktik gibi — gün sonu tekrarı canlı maçla aynı vurucuları görmeli); ağda taşınır (CommandCodec), kayda girer (Club.SetPieceTakers).</summary>
    public sealed class SetPieceCommand : Command
    {
        public SetPieceKind Kind { get; set; }
        public int[] PlayerIds { get; set; }
        public override string Describe() => $"Duran top ({Kind}): {string.Join(", ", PlayerIds ?? new int[0])}";
    }

    public sealed class SeasonTicketCommand : Command
    {
        public int DiscountPct { get; set; }
        public override string Describe() => $"Kombine satışı: %{DiscountPct} indirim";
    }

    public sealed class SetManagerNameCommand : Command
    {
        public string ManagerName { get; set; }
        public string ClubName { get; set; }
        public override string Describe() => $"Ad: {ManagerName} / {ClubName}";
    }

    /// <summary>Oyun başı kimlik: menajer adı, kulüp adı, kısa ad (3 harf), renkler (#RRGGBB), stad adı.</summary>
    public sealed class SetupClubCommand : Command
    {
        public string ManagerName { get; set; }
        public string ClubName { get; set; }
        public string ShortName { get; set; }
        public string PrimaryColor { get; set; }
        public string SecondaryColor { get; set; }
        public string StadiumName { get; set; }
        /// <summary>Hazır amblem kimliği ("" = yok). Başka bir insan kulübü aynı amblemi almışsa komut reddedilir (ilk seçen alır).</summary>
        public string BadgeId { get; set; }
        public override string Describe() => $"Kimlik: {ManagerName} / {ClubName} ({ShortName}) {PrimaryColor}/{SecondaryColor}, stad {StadiumName}, amblem {BadgeId}";
    }

    /// <summary>İKİ BÜTÇENİN PAYLAŞIMI (Finans §1): personel bütçesi (teknik ekip ve scoutların yıllık maaş tavanı, €) — transfer bütçesi toplamdan kalanıdır. Kurulumda bütçeyi kurar
    /// (Budget, TransferBudget, StaffBudget); kurulumdan sonra aynı komut kaydırıcıdır: personel bütçesi yeni değere gelir, fark transfer bütçesinden düşer ya da ona eklenir
    /// (GameSession.StaffBudgetRange içinde; oyuncu draft'ı sürerken kapalı).</summary>
    public sealed class SetBudgetCommand : Command
    {
        public long Staff { get; set; }
        public override string Describe() => $"Bütçe: personel {Model.Money.Format(Staff)}/yıl";
    }

    /// <summary>Oyun başı kurulum tamamlandı (kimlik + bütçe girildi). Herkes gönderince oturum kurulumu kapatır: karşılama mesajları, draft açılır.</summary>
    public sealed class SetupDoneCommand : Command
    {
        public override string Describe() => "Kurulum tamam";
    }

    /// <summary>Draft istek listesine ekle / çıkar (varsa çıkarır, yoksa ekler). Scout listesindeki de, arayarak bulunan liste dışı oyuncu da eklenir (liste dışı: NONE, değeri aralık — GameSession.DraftFee).</summary>
    public sealed class DraftToggleCommand : Command
    {
        public int PlayerId { get; set; }
        public override string Describe() => $"Draft istek: {PlayerId}";
        public override bool LogCommand => false;   // DraftToggle kendi satırını yazar (+ / − ad, bant, bilgi, değer)
    }

    /// <summary>Offline hazırlık listesini yükle (tasarım §7.10; hazırlık dosyası Data.PrepFile): draft istek listesi ve kısa liste tek komutla. İstek listesindeki her oyuncu DraftToggle'ın
    /// ekleme kurallarıyla eklenir (zaten listedeki atlanır; alınamayan sayılır, ötekiler yine eklenir); kısa listedekiler kısa listeye girer. Liste adımı açık ve liste gönderilmemiş olmalı.</summary>
    public sealed class DraftImportCommand : Command
    {
        public int[] Wish { get; set; } = new int[0];
        public int[] Shortlist { get; set; } = new int[0];
        /// <summary>Ağ kodlamasının sınırları (bozuk ya da kötü niyetli komut bellek ve süre yemesin): fazlası gönderilmez, fazlasını taşıyan komut okunmaz.</summary>
        public const int MaxWish = 100, MaxShortlist = 1000;
        public override string Describe() => $"Draft hazırlık listesi: {Wish?.Length ?? 0} oyuncu, kısa liste {Shortlist?.Length ?? 0}";
    }

    /// <summary>Ön seçim adımında kaydedilmiş oyun: ön seçimleri gönder → scout listesi üretilir. Yeni oyunda bu adım yoktur (draft scout listesiyle açılır).</summary>
    public sealed class DraftPicksSubmitCommand : Command
    {
        public override string Describe() => "Draft ön seçimleri gönderildi";
    }

    /// <summary>Draft 2. adım: istek listesini gönder (kurallar: min/max, kaleci, Σ bonservis + Σ yıllık maaş ≤ transfer bütçesi).</summary>
    public sealed class DraftSubmitCommand : Command
    {
        public override string Describe() => "Draft listesi gönderildi";
    }

    /// <summary>Açık artırma hamlesi (sırası gelen koltuk, şu an satılan oyuncu için): artır (Amount ≥ MinBid) ya da pas (Pass = true, kesin).</summary>
    public sealed class AuctionBidCommand : Command
    {
        public long Amount { get; set; }
        public bool Pass { get; set; }
        public override string Describe() => Pass ? "Açık artırma: pas" : $"Açık artırma: teklif {Model.Money.Format(Amount)}";
    }

    /// <summary>Pazarlık teklifi: bonservis (kulübe) + yıllık maaş (oyuncuya), € — yanıt anında (kabul / karşı teklif / masadan kalktı).</summary>
    public sealed class NegotiateOfferCommand : Command
    {
        public int PlayerId { get; set; }
        public long Fee { get; set; }
        public long Wage { get; set; }
        public override string Describe() => $"Pazarlık teklifi {PlayerId}: bonservis {Model.Money.Format(Fee)}, maaş {Model.Money.Format(Wage)}";
        public override string Describe(World world) => $"Pazarlık teklifi {PlayerName(world, PlayerId)}: bonservis {Model.Money.Format(Fee)}, maaş {Model.Money.Format(Wage)}";
    }

    /// <summary>Sezon içi transfer teklifi (oyuncu sayfası › Contract › MAKE AN OFFER): Fee &lt; 0 → yalnızca görüşmeyi aç (açılış şartları görünür); değilse bir teklif turu.
    /// Years = sözleşme yılı (1–5). Pencere kapalıyken de görüşülür; anlaşılınca oyuncu pencere açılınca katılır (TransferDeal).</summary>
    /// <summary>Birbirine bağlı kadro işlemlerinin tamamı veya önceki bir talebin iptali.</summary>
    public sealed class MatchLineupCommand : Command
    {
        public string MatchKey { get; set; } = "";
        public int Chain { get; set; }
        public Guid RequestId { get; set; } = Guid.NewGuid();
        public bool Cancel { get; set; }
        public LineupEdit[] Edits { get; set; } = Array.Empty<LineupEdit>();
        public const int MaxEdits = 22;
        public override string Describe() => $"Kadro {MatchKey} @{Chain} {RequestId:N} " + (Cancel ? "iptal" : "onay");
    }

    /// <summary>Değişiklik emri Chain ile sıraya girer ve ilk uygun duruşta uygulanır.</summary>
    public sealed class MatchSubCommand : Command
    {
        public Guid RequestId { get; set; } = Guid.NewGuid();
        public string MatchKey { get; set; } = ""; public int Chain { get; set; } public int OutId { get; set; } public int InId { get; set; }
        public override string Describe() => $"Maç değişikliği {MatchKey} @{Chain}: {OutId} → {InId}";
        public override string Describe(World world) => $"Maç değişikliği @{Chain}: {PlayerName(world, InId)} ↔ {PlayerName(world, OutId)}";
    }
    /// <summary>Maç içi sakatı yerine oyuncu almadan oyundan alma (taktik penceresi › yer menüsü › TAKE OFF): yalnız sahada sakatlıkla oynamayı sürdüren oyuncu; değişiklik hakkı ve duraklama harcamaz,
    /// takım bir kişi eksik oynar (yeri boşluk olur — hak ve duraklama kaldıysa sonradan yedekle doldurulabilir). Sahiplik sırası Chain'den önce uygulanır.</summary>
    public sealed class MatchWithdrawCommand : Command
    {
        public Guid RequestId { get; set; } = Guid.NewGuid();
        public string MatchKey { get; set; } = ""; public int Chain { get; set; } public int PlayerId { get; set; }
        public override string Describe() => $"Maç sakat çıkışı {MatchKey} @{Chain}: {PlayerId}";
        public override string Describe(World world) => $"Maç sakat çıkışı @{Chain}: {PlayerName(world, PlayerId)}";
    }
    /// <summary>Penaltı atışlarının atıcı sırası (maç ekranı › PENALTY TAKERS penceresi): menajer sahadakilerin hepsini sıralar (en çok MaxPlayers). Her oyuncu bir maç komutu kaydı olur
    /// (GameSession.MatchCmdShootoutOrder; B = sıra) — atışların sahiplik numarasıyla (MatchSim.ShootoutChain), sahne kurulmadan uygulanır. Sıralanmayan sahadakiler motorun otomatik sırasıyla ardından gelir.</summary>
    public sealed class MatchShootoutOrderCommand : Command
    {
        public const int MaxPlayers = 11;
        public string MatchKey { get; set; } = ""; public int Chain { get; set; } public int[] PlayerIds { get; set; } = new int[0];
        public override string Describe() => $"Maç atıcı sırası {MatchKey} @{Chain}: {string.Join(",", PlayerIds ?? new int[0])}";
        public override string Describe(World world) => $"Maç atıcı sırası @{Chain}: {string.Join(", ", System.Linq.Enumerable.Select(PlayerIds ?? new int[0], id => PlayerName(world, id)))}";
    }
    /// <summary>Maç içi taktik değişikliği (stil, mentalite). Preset ≥ 0: HAZIR TAKTİĞE geçiş — kulübün o taktik yuvası (0–2): stil ve mentalite yuvanınki olur, aşinalık yuvanın kendi (çalışılmış)
    /// aşinalığıdır (elle stil değişiminde de yarılanma yoktur: oynanan taktiğin o stildeki değeri geçerli olur), talimatları olağan kuralla 3–5 dakikada yerleşir; Style / Mentality okunmaz. Diziliş ayrıca mevki komutlarıyla gider.</summary>
    public sealed class MatchTacticCommand : Command
    {
        public string MatchKey { get; set; } = ""; public int Chain { get; set; } public int Style { get; set; } public int Mentality { get; set; } public int Preset { get; set; } = -1;
        public override string Describe() => Preset >= 0 ? $"Maç taktiği {MatchKey} @{Chain}: hazır taktik {Preset + 1}" : $"Maç taktiği {MatchKey} @{Chain}: stil {Style}, mentalite {Mentality}";
    }
    /// <summary>Maç içi mevki değişikliği: sahadaki oyuncu başka bir yere (boş yere taşıma ya da iki oyuncunun yer değiştirmesi — ikincisi iki komutla). Kaleci yeri yalnız kaleciye.</summary>
    public sealed class MatchMoveCommand : Command
    {
        public string MatchKey { get; set; } = ""; public int Chain { get; set; } public int PlayerId { get; set; } public string Slot { get; set; } = "";
        public override string Describe() => $"Maç mevki {MatchKey} @{Chain}: {PlayerId} → {Slot}";
        public override string Describe(World world) => $"Maç mevki @{Chain}: {PlayerName(world, PlayerId)} → {Slot}";
    }
    /// <summary>Maç içi talimat değişikliği: on dokuz kademe tek sayıda (Tactic.PackInstructions); motor 3–5 maç dakikası sonra uygular.</summary>
    public sealed class MatchInstructionsCommand : Command
    {
        public string MatchKey { get; set; } = ""; public int Chain { get; set; } public long Packed { get; set; }   // 19 kademe, 5 tabanı (Tactic.PackInstructions)
        public override string Describe() => $"Maç talimatları {MatchKey} @{Chain}: {Packed}";
    }
    /// <summary>MENAJER TATİLİ (HOLIDAY penceresi › CONFIRM HOLIDAY / üst şerit STOP; tasarım §2.8 "Menajer tatili"): On = tatile çık (UntilTicks: dönüş günü, 0 = süresiz; seçenekler kulübe yazılır, hatırlanır),
    /// Off = dön. Tatildeyken kulübü yardımcı yönetir (GameSession.SeatAway); kayda ve ağa girer.</summary>
    public sealed class HolidayCommand : Command
    {
        public bool On { get; set; }
        public long UntilTicks { get; set; }
        public HolidayOffers Offers { get; set; } = HolidayOffers.RejectAll;
        public bool ListedOnly { get; set; }
        public bool UseTactics { get; set; } = true;
        public bool UseSelection { get; set; } = true;
        public override string Describe() => On ? $"Tatil: {(UntilTicks > 0 ? new DateTime(UntilTicks).ToString("dd.MM.yyyy") : "süresiz")}; teklifler {Offers}{(ListedOnly ? " (yalnız listedekiler)" : "")}; taktik {(UseTactics ? "menajerin" : "yardımcının")}, kadro {(UseSelection ? "menajerin" : "yardımcının")}" : "Tatil: dönüş";
    }
    /// <summary>Geçici deneme kipi (üst şerit INSTANT RESULT / RUN SEASON): açıkken insan kulüplerinin maç kadrosunu ve taktiğini de yapay zekâ kurar (kulübün kayıtlı taktiğine dokunmadan), CONTINUE gelen kutusu / kadro / antrenman
    /// kilitlerine takılmaz ve bütün koltukları hazır sayar; antrenman şablonla yürür, haftalık antrenman sorusu sorulmaz. Oturum düzeyindedir (kayda ve anlık görüntüye girmez: yalnız tek oyuncu).</summary>
    public sealed class AutoPlayCommand : Command
    {
        public bool On { get; set; }
        public override string Describe() => On ? "Otomatik oynatma açık" : "Otomatik oynatma kapalı";
    }
    /// <summary>Maç içi bağırış (SHOUTS): Shout = Sim.Matches.Shout (0 Encourage · 1 Demand More · 2 Concentrate · 3 Calm Down · 4 Praise · 5 Berate); motor sahiplik başında uygular, bekleme süresindeyse (15–20 dk) yok sayar.</summary>
    public sealed class MatchShoutCommand : Command
    {
        public string MatchKey { get; set; } = ""; public int Chain { get; set; } public int Shout { get; set; }
        public override string Describe() => $"Maç bağırışı {MatchKey} @{Chain}: {Shout}";
    }

    /// <summary>Oyuncuyla sözleşme görüşmesi (sözleşme sayfası; GameSession.ContractOffer, Sim.ContractAi): Terms = teklif turu; AcceptCounter = oyuncunun menajerinin masadaki şartlarını aynen kabul;
    /// ikisi de yoksa serbest oyuncuyla görüşmeyi açar (kulübü olan oyuncunun görüşmesi kulüple anlaşınca kendiliğinden açılır).</summary>
    public sealed class ContractOfferCommand : Command
    {
        public int PlayerId { get; set; }
        public ContractOffer Terms { get; set; }
        public bool AcceptCounter { get; set; }
        private string What => AcceptCounter ? "menajerin şartları kabul edildi" : Terms == null ? "görüşme açıldı" : Sim.ContractAi.Describe(Terms, true);
        public override string Describe() => $"Sözleşme teklifi {PlayerId}: {What}";
        public override string Describe(World world) => $"Sözleşme teklifi {PlayerName(world, PlayerId)}: {What}";
    }

    /// <summary>Kulübe transfer teklifi (FM düzeni; GameSession.TransferBid): Terms = yeni teklif ya da karşı teklife yeniden teklif; AcceptCounter = satan kulübün karşı teklifini aynen kabul.</summary>
    public sealed class TransferBidCommand : Command
    {
        public int PlayerId { get; set; }
        public BidTerms Terms { get; set; }
        public bool AcceptCounter { get; set; }
        public override string Describe() => AcceptCounter ? $"Karşı teklif kabul edildi {PlayerId}" : $"Kulübe teklif {PlayerId}: {(Terms == null ? "-" : Sim.TransferAi.Describe(Terms))}";
        public override string Describe(World world) => AcceptCounter ? $"Karşı teklif kabul edildi {PlayerName(world, PlayerId)}" : $"Kulübe teklif {PlayerName(world, PlayerId)}: {(Terms == null ? "-" : Sim.TransferAi.Describe(Terms))}";
    }

    /// <summary>İnsan satıcının gelen teklife yanıtı: Action 1 kabul · 2 ret · 3 karşı teklif (Terms). Alıcı insan kulübü de yapay zekâ kulübü de olabilir (yapay zekâ alıcının son teklifine karşı teklif verilmez).</summary>
    public sealed class TransferBidRespondCommand : Command
    {
        public int BidId { get; set; }
        public int Action { get; set; }
        public BidTerms Terms { get; set; }
        public override string Describe() => $"Teklife yanıt {BidId}: {(Action == 1 ? "kabul" : Action == 2 ? "ret" : "karşı teklif " + (Terms == null ? "-" : Sim.TransferAi.Describe(Terms)))}";
    }

    /// <summary>Alıcı açık teklifini geri çeker (yanıt beklerken ya da karşı teklif masadayken).</summary>
    public sealed class TransferBidWithdrawCommand : Command
    {
        public int BidId { get; set; }
        public override string Describe() => $"Teklif geri çekildi {BidId}";
    }

    /// <summary>Kiralık teklifi (GameSession.MakeLoanBid; teklif sayfasının Loan Offer sekmesi): Terms = yeni teklif ya da karşı teklife yeniden teklif; AcceptCounter = veren kulübün karşı teklifini aynen kabul.</summary>
    public sealed class LoanBidCommand : Command
    {
        public int PlayerId { get; set; }
        public LoanTerms Terms { get; set; }
        public bool AcceptCounter { get; set; }
        public override string Describe() => AcceptCounter ? $"Kiralık karşı teklifi kabul edildi {PlayerId}" : $"Kiralık teklifi {PlayerId}: {Sim.LoanAi.Describe(Terms)}";
        public override string Describe(World world) => AcceptCounter ? $"Kiralık karşı teklifi kabul edildi {PlayerName(world, PlayerId)}" : $"Kiralık teklifi {PlayerName(world, PlayerId)}: {Sim.LoanAi.Describe(Terms)}";
    }

    /// <summary>Veren insan kulübünün gelen kiralık teklifine yanıtı: Action 1 kabul · 2 ret · 3 karşı teklif (Terms). Alan insan kulübü de yapay zekâ kulübü de olabilir (yapay zekânın son teklifine karşı teklif verilmez).</summary>
    public sealed class LoanBidRespondCommand : Command
    {
        public int BidId { get; set; }
        public int Action { get; set; }
        public LoanTerms Terms { get; set; }
        public override string Describe() => $"Kiralık teklifine yanıt {BidId}: {(Action == 1 ? "kabul" : Action == 2 ? "ret" : "karşı teklif " + Sim.LoanAi.Describe(Terms))}";
    }

    /// <summary>Alan kulüp açık kiralık teklifini geri çeker.</summary>
    public sealed class LoanBidWithdrawCommand : Command
    {
        public int BidId { get; set; }
        public override string Describe() => $"Kiralık teklifi geri çekildi {BidId}";
    }

    /// <summary>Süren kiralığı bitirir: veren kulüp geri çağırır (geri çağırma hakkı varsa ya da oynatma sözü üst üste tutulmadıysa), alan kulüp erken bitirir ("Loan cannot be terminated" yoksa).</summary>
    public sealed class LoanEndCommand : Command
    {
        public int LoanId { get; set; }
        public override string Describe() => $"Kiralık bitirildi {LoanId}";
    }

    /// <summary>Sözleşmesi imzalanmış alımın onay sorusuna yanıt (gelen kutusu, ActionKey "confirm:&lt;anlaşma id&gt;"): Action 1 onay (tutar transfer bütçesinden ayrılır; bütçe yetmiyorsa reddedilir) ·
    /// 2 ertele (kalan hak varsa) · 3 iptal (anlaşma düşer, oyuncu o sezon bu kulüple görüşmez). Yalnız soru geldikten sonra geçerlidir (GameSession.ConfirmTransfer).
    /// Kendi oyuncumun satışında (oyuncu yapay zekâ alıcıyla sözleşmede anlaştı) aynı komut satışın onayıdır: 1 onay (oyuncu ilk açık transfer gününde gider) · 2 ertele · 3 iptal (satış düşer, oyuncu kalır)
    /// — GameSession.ConfirmSale.</summary>
    public sealed class TransferConfirmCommand : Command
    {
        public int PlayerId { get; set; }
        public int Action { get; set; }
        public override string Describe() => $"Transfer onayı {PlayerId}: {(Action == 1 ? "onay" : Action == 2 ? "ertele" : "iptal")}";
        public override string Describe(World world) => $"Transfer onayı {PlayerName(world, PlayerId)}: {(Action == 1 ? "onay" : Action == 2 ? "ertele" : "iptal")}";
    }

    /// <summary>Sözleşme görüşmesinden vazgeç (yalnızca görüşme sürerken; imzalanmış sözleşmeden onay adımında TransferConfirmCommand ile vazgeçilir).</summary>
    public sealed class TransferWithdrawCommand : Command
    {
        public int PlayerId { get; set; }
        public override string Describe() => $"Transfer görüşmesinden vazgeçildi {PlayerId}";
        public override string Describe(World world) => $"Transfer görüşmesinden vazgeçildi {PlayerName(world, PlayerId)}";
    }

    /// <summary>Pazarlıktan vazgeç: oyuncu listeden çıkar.</summary>
    public sealed class NegotiateDropCommand : Command
    {
        public int PlayerId { get; set; }
        public override string Describe() => $"Pazarlıktan vazgeçildi {PlayerId}";
        public override string Describe(World world) => $"Pazarlıktan vazgeçildi {PlayerName(world, PlayerId)}";
    }

    /// <summary>Menajer pazarlık evresini bitirdi (kalan listedekiler düşer); herkes bitirince draft kapanır.</summary>
    public sealed class NegotiationDoneCommand : Command
    {
        public override string Describe() => "Pazarlık bitti";
    }

    /// <summary>Açık artırma öncesi kredi kararı: Amount = alınan kredi (0 = kredi yok); kalan limit kadar; Term = vade (ay; GameConfig.LoanTermMonths'tan, 0 = varsayılan). Herkes yanıtlayınca açık artırma başlar.</summary>
    public sealed class LoanDecideCommand : Command
    {
        public long Amount { get; set; }
        public int Term { get; set; }
        public override string Describe() => $"Kredi kararı: {(Amount > 0 ? Model.Money.Format(Amount) + $" / {Term} ay" : "kredi yok")}";
    }

    /// <summary>Antrenman takvimi (TRAINING sayfası, APPLY): bir ya da birçok günün sabah/öğleden sonra seansları (Days[i] = sezon başından gün sayısı).</summary>
    public sealed class TrainingCommand : Command
    {
        public int[] Days { get; set; }
        public Sim.TrainingSession[] Am { get; set; }
        public Sim.TrainingSession[] Pm { get; set; }
        public override string Describe() => $"Antrenman takvimi: {Days?.Length ?? 0} gün" + (Days != null && Days.Length > 0 ? $" (gün {System.Linq.Enumerable.Min(Days)}–{System.Linq.Enumerable.Max(Days)})" : "");
    }

    /// <summary>Tactical seansının ayarı (TRAINING › TACTIC FAMILIARITY): Day günü (sezon başından gün sayısı), Half yarısı (0 sabah, 1 öğleden sonra), Work çalışması (TrainingSchedule.WorksPerSession: 0) —
    /// diziliş (Lineup.Formations sırası), stil, mentalite; −1 = seçilmedi; Src ayarın kaynağı (TacticalWork.Src: 0 elle, 1–3 taktik yuvası, −1 önceki seans). Günü gelene kadar değiştirilebilir;
    /// kazanç günü gelince o andaki ayarla işlenir.</summary>
    public sealed class TrainingPlanCommand : Command
    {
        public int Day { get; set; }
        public int Half { get; set; }
        public int Work { get; set; }
        public int Form { get; set; } = -1;
        public int Style { get; set; } = -1;
        public int Ment { get; set; } = -1;
        public int Src { get; set; } = Sim.TacticalWork.SrcCustom;
        public override string Describe() => $"Tactical çalışması: gün {Day} {(Half == 0 ? "sabah" : "öğleden sonra")} → {(Form >= Sim.Lineup.Formations.Length ? $"özel diziliş #{Form - Sim.Lineup.Formations.Length + 1}" : Sim.TacticFamiliarity.OptionLabel(Sim.FamArea.Formation, Form))} / {Sim.TacticFamiliarity.OptionLabel(Sim.FamArea.Style, Style)} / {Sim.TacticFamiliarity.OptionLabel(Sim.FamArea.Mentality, Ment)} ({(Src == Sim.TacticalWork.SrcPrev ? "önceki seanstan" : Src > 0 ? $"Tactic {Src}" : "elle")})";
    }

    /// <summary>Özel dizilişin kaydı (Tactics › REGISTER): etkin taktiğin sahadaki şekli — hazır dizilişlerden ve kulübün kayıtlı dizilişlerinden biri olmayan 11 yer — Name adıyla kulübün dizilişlerine eklenir
    /// (TacticFamiliarity.Customs; yalnız o kulübün). O andan sonra şeklin kendi aşinalığı vardır: Tactical çalışmasında seçilir, maçta oynandığı süreyle kazanır.</summary>
    public sealed class RegisterFormationCommand : Command
    {
        public string Name { get; set; }
        public override string Describe() => $"Özel diziliş kaydı: {Name}";
    }

    /// <summary>"»" (haftayı sonraki haftaya kopyala) düğmesinin ikinci adımı: WeekStart haftasının (pazartesinin gün sayısı) Tactical seanslarındaki çalışma ayarları, YALNIZ bir sonraki haftada aynı gün ve aynı yarıdaki
    /// Tactical seanslarına kopyalanır (bugünden önceki günlere ve maç günlerine dokunulmaz). Kaynak seansın ayarı yoksa ondan önce en son ayarlanmış Tactical seansının ayarı alınır (önce aynı gün ve yarı)
    /// ve kaynak haftanın ayarsız seanslarına da yazılır. Takvim önce TrainingCommand ile kopyalanır.</summary>
    public sealed class TrainingPlanRepeatCommand : Command
    {
        public int WeekStart { get; set; }
        /// <summary>Hedef haftanın pazartesisi (gün sayısı; Training sayfasındaki COPY Wn TO Wm). int.MinValue = kaynak haftadan sonraki hafta.</summary>
        public int To { get; set; } = int.MinValue;
        public override string Describe() => $"Tactical çalışmaları: {WeekStart}. günün haftası {(To == int.MinValue ? "sonraki haftaya" : To + ". günün haftasına")} kopyalanır";
    }

    /// <summary>Bireysel antrenman sütunu: yeni mevki, ek odak (nitelik) ya da dinlenme (REST — takım antrenmanından izin).</summary>
    public enum IndividualTarget : byte { Position, Attribute, Rest }

    /// <summary>Bireysel antrenman (TRAINING › Individual): Target=Position → oyuncuya yeni mevki hedefi (NewPosition null = iptal); Target=Attribute → ek odak niteliği (FocusAttr null = iptal);
    /// Target=Rest → OYUNCU BAŞINA DİNLENME: A takımı oyuncusu bugünden başlayarak RestDays gün (1 … GameConfig.PlayerRestMaxDays; 0 = iptal) takım antrenmanına çıkmaz (Player.RestUntilDay).</summary>
    public sealed class IndividualTrainingCommand : Command
    {
        public int PlayerId { get; set; }
        public IndividualTarget Target { get; set; } = IndividualTarget.Position;
        public Model.Position? NewPosition { get; set; }
        public Model.Attr? FocusAttr { get; set; }
        /// <summary>Target = Rest: dinlenilecek gün sayısı (bugün dâhil); 0 = dinlenmeyi kaldır.</summary>
        public int RestDays { get; set; }
        public override string Describe() => Target == IndividualTarget.Rest ? $"Dinlenme: oyuncu {PlayerId} → {(RestDays > 0 ? RestDays + " gün" : "yok")}" : Target == IndividualTarget.Attribute
            ? $"Bireysel antrenman (odak): oyuncu {PlayerId} → {(FocusAttr.HasValue ? FocusAttr.Value.ToString() : "yok")}"
            : $"Bireysel antrenman (mevki): oyuncu {PlayerId} → {(NewPosition.HasValue ? NewPosition.Value.ToString() : "yok")}";
    }

    /// <summary>Bireysel antrenman — AUTO PICK (TRAINING › Individual): verilen oyuncuların BOŞ hücreleri doldurulur — yeni mevki (Sim.IndividualTraining.AutoPosition) ve ek odak (AutoFocus; kura
    /// çekirdekte, her uçta aynı). Süren çalışmaya dokunulmaz (değiştirmek ilerlemeyi sıfırlar). Kulübün olmayan oyuncu atlanır.</summary>
    public sealed class IndividualAutoCommand : Command
    {
        public int[] PlayerIds { get; set; } = new int[0];
        /// <summary>Ağ kodlamasının sınırı (A takımı + U21 en çok bu kadar oyuncu).</summary>
        public const int MaxPlayers = 200;
        public override string Describe() => $"Bireysel antrenman (auto pick): {PlayerIds?.Length ?? 0} oyuncu";
    }

    /// <summary>A takımı ↔ U21 kadrosu: ToYouth=true oyuncuyu U21'e indirir (yaş ≤ U21MaxAge; bütün taktik yuvalarının kadrosundan çıkar), false A takımına yükseltir.</summary>
    public sealed class SquadMoveCommand : Command
    {
        public int PlayerId { get; set; }
        public bool ToYouth { get; set; }
        public override string Describe() => $"Kadro: oyuncu {PlayerId} → {(ToYouth ? "U21" : "A takımı")}";
    }

    /// <summary>Kısa liste (oyuncu sayfası ACTIONS): Add=true ekler, false çıkarır.</summary>
    public sealed class ShortlistCommand : Command
    {
        public int PlayerId { get; set; }
        public bool Add { get; set; }
        public override string Describe() => $"Kısa liste: oyuncu {PlayerId} {(Add ? "eklendi" : "çıkarıldı")}";
    }

    /// <summary>Hazırlık maçı (SCHEDULE › Fixtures › ARRANGE FRIENDLY): rakip, tarih (gün sayısı: sezon başından), ev/deplasman; Cancel = o günkü hazırlık maçını iptal.</summary>
    public sealed class FriendlyCommand : Command
    {
        public int OpponentClubId { get; set; }
        public int Day { get; set; }
        public bool Home { get; set; } = true;
        public bool Cancel { get; set; }
        public override string Describe() => Cancel ? $"Hazırlık maçı iptal: gün {Day}" : $"Hazırlık maçı: rakip {OpponentClubId}, gün {Day}, {(Home ? "ev" : "deplasman")}";
    }

    /// <summary>Gelen kutusundaki Yes/No sorusuna yanıt (MessageIndex = koltuğun gelen kutusundaki sıra).</summary>
    public sealed class InboxReplyCommand : Command
    {
        public int MessageIndex { get; set; }
        public bool Yes { get; set; }
        public override string Describe() => $"Gelen kutusu yanıtı: mesaj {MessageIndex} → {(Yes ? "yes" : "no")}";
    }

    /// <summary>Gelen kutusu mesajı okundu (çevrimiçi istemci → host; yankısı beklenmez — NetClient.Post): okundu bilgisi host'un oturumunda ve kaydında da durur, yeniden bağlanınca / yeniden
    /// eşitlenince / oyuna yeniden girince mesajlar okunmamışa dönmez. MessageIndex koltuğun gelen kutusundaki sıra; DateTicks + TitleHash mesajın kimliği (sıra arada kaydıysa — eski mesajların
    /// silinmesi — aynı tarihli ve başlıklı mesaj aranır; bulunamazsa bir şey yapılmaz). Günlüğe yazılmaz.</summary>
    public sealed class InboxReadCommand : Command
    {
        public int MessageIndex { get; set; }
        public long DateTicks { get; set; }
        public int TitleHash { get; set; }
        public override bool LogCommand => false;
        public override string Describe() => $"Gelen kutusu: mesaj {MessageIndex} okundu";
    }

    public enum StaffOp { Toggle, Submit, Hire, Fire, Renew }

    /// <summary>Teknik ekip ve scoutlar. DRAFT'IN SON ADIMI (oyuncular imzalandıktan sonra; DraftStage.Staff; Sim.StaffDraft): Toggle = listedeki kişiyi seç / bırak (yıllık maaşlar personel
    /// bütçesine sığmalı; koç ve scout üst sınırları), Submit = seçimi gönder (kişiler kulübe bağlanır; herkes gönderince draft kapanır). DRAFT KAPANDIKTAN SONRA, oyunun her anında
    /// (GameSession.StaffMarket): Hire = kişiyi işe al (havuzdan ya da bir yapay zekâ kulübünden — kulübüne eşdeğeri gelir; personel bütçesi ve üst sınırlar içinde), Fire = kendi
    /// personelini kov (kalan sözleşmesinin maaşı kasadan ödenir; koç ve scout alt sınırlarının altına inilmez).</summary>
    public sealed class StaffCommand : Command
    {
        public StaffOp Op { get; set; }
        public int StaffId { get; set; }
        public override string Describe() => Op == StaffOp.Submit ? "Personel: gönder" : Op == StaffOp.Hire ? $"Personel: işe al {StaffId}" : Op == StaffOp.Fire ? $"Personel: kov {StaffId}" : Op == StaffOp.Renew ? $"Personel: sözleşme yenile {StaffId}" : $"Personel: seç/bırak {StaffId}";
    }

    public enum LoanOp { Take, Repay }

    /// <summary>Kredi (FINANCES › Debt and Loans, oyunun her anında): Take = kalan limit kadar yeni kredi al (Term = vade, ay; 0 = varsayılan; kasaya ve sınıra girer), Repay = kalan anaparadan
    /// Amount kadar kasadan öde — LoanId &gt; 0 ise yalnız o kredinin (PAY OFF), 0 ise en eski krediden başlayarak. Taksit + faiz her ay başı kasadan düşer (gider).</summary>
    public sealed class LoanCommand : Command
    {
        public LoanOp Op { get; set; }
        public long Amount { get; set; }
        public int Term { get; set; }
        public int LoanId { get; set; }
        public override string Describe() => $"Kredi: {(Op == LoanOp.Take ? $"al {Model.Money.Format(Amount)} / {Term} ay" : $"öde {Model.Money.Format(Amount)}" + (LoanId > 0 ? $" (#{LoanId})" : ""))}";
    }

    // ---- Doğrudan imza (DraftDirectSigning; pazarlık yerine) ----
    /// <summary>İmza seçimini aç/kapat (listedeki oyuncu).</summary>
    public sealed class SignToggleCommand : Command
    {
        public int PlayerId { get; set; }
        public override string Describe() => $"İmza seçimi: {PlayerId}";
        public override bool LogCommand => false;   // SignToggle kendi satırını yazar
    }
    /// <summary>Sözleşme yılı (DraftContractMinYears–MaxYears).</summary>
    public sealed class SignYearsCommand : Command
    {
        public int PlayerId { get; set; }
        public int Years { get; set; }
        public override string Describe() => $"Sözleşme yılı: {PlayerId} → {Years}";
        public override string Describe(World world) => $"Sözleşme yılı: {PlayerName(world, PlayerId)} → {Years} yıl";
    }
    /// <summary>Seçilenlerin hepsini açılış şartlarıyla imzala (en az DraftSignMin, bütçe içinde); herkes gönderince draft kapanır.</summary>
    public sealed class SignSubmitCommand : Command
    {
        public override string Describe() => "İmzalar gönderildi";
    }

    // ---- Kadro / diziliş (Tactics sayfası) ----
    public enum LineupOp { AutoPick, SetFormation, Swap, MoveTo, Drop, Restore }
    /// <summary>Kadro hamlesi: AutoPick (Formation: diziliş adı, boş = mevcut/varsayılan) · SetFormation (Formation; ilk 11 ve yedekler aynı kalır, oyuncular yeni şeklin en uygun yerlerine kayar) · Swap (PlayerId ↔ OtherId) · MoveTo (PlayerId → Slot: yer kodu ya da S1…S12) · Drop (PlayerId kadro dışı; sahadaysa yeri dizilişte boş kalır) ·
    /// Restore (Slot: "id:yer;id:yer;…;v:yer" — kadronun tamamı verilen hale döner, "v:yer" dizilişin boş yeridir; Tactics sayfasındaki UNDO).</summary>
    public sealed class LineupCommand : Command
    {
        public LineupOp Op { get; set; }
        public int PlayerId { get; set; }
        public int OtherId { get; set; }
        public string Slot { get; set; }
        public string Formation { get; set; }
        public override string Describe() => $"Kadro: {Op} {PlayerId} {OtherId} {Slot} {Formation}".TrimEnd();
        public override string Describe(World world) => Op switch
        {
            LineupOp.AutoPick => $"Kadro: otomatik seçim ({Formation ?? "mevcut diziliş"})",
            LineupOp.SetFormation => $"Kadro: diziliş {Formation}",
            LineupOp.Swap => $"Kadro: {PlayerName(world, PlayerId)} ↔ {PlayerName(world, OtherId)}",
            LineupOp.MoveTo => $"Kadro: {PlayerName(world, PlayerId)} → {Slot}",
            LineupOp.Restore => "Kadro: geri alındı",
            _ => $"Kadro: {PlayerName(world, PlayerId)} kadro dışı"
        };
    }

    public enum TacticOp { Select, SetStyle, SetMentality, SetInstruction, SetRole }
    /// <summary>Taktik yuvası hamlesi: Select (Slot 0–2 etkin olur; kadro tektir — ayrılınan yuvanın ilk 11'i ve yedekleri kurulu öteki yuvalara taşınır, kurulmamış yuva boş kalır) · SetStyle (Slot, Style etiketi/adı) · SetMentality (Slot, Mentality) · SetInstruction (Slot, Instr 0–7, Level −2 … +2).</summary>
    public sealed class TacticCommand : Command
    {
        public TacticOp Op { get; set; }
        public int Slot { get; set; }
        public string Style { get; set; }
        public string Mentality { get; set; }
        public int Instr { get; set; }
        public int Level { get; set; }
        public override string Describe() => Op switch
        {
            TacticOp.Select => $"Taktik: yuva {Slot + 1} etkin",
            TacticOp.SetStyle => $"Taktik: yuva {Slot + 1} stil {Style}",
            TacticOp.SetRole => $"Taktik {Slot + 1} mevki {Instr} rol ve görev {Level}",
            TacticOp.SetInstruction => $"Taktik: yuva {Slot + 1} talimat {Instr} = {Level}",
            _ => $"Taktik: yuva {Slot + 1} mentalite {Mentality}"
        };
    }

    /// <summary>İki seçenek (karar: "1 ay" kaldırıldı — üç düğme oyuncu sayfasında yıldızları boğuyordu): Week → 1 hafta (bir basamak), Full → tam rapor.</summary>
    public enum ScoutMode { Week, Full }

    /// <summary>Oyuncu sayfasından scout görevi: Week → 1 hafta (bir basamak, en çok good), Full → tam rapor (ücret ve süre kalan bilinmezliğe göre: none ~2 ay / fair ~1 ay / good ~2 hafta, ±1 hafta). Ücret kasadan düşer.
    /// ScoutId: görevi yapacak scout (World.Staff id); 0 = otomatik — genel taramadaki en iyi scout (kalite, sonra id). Başka işi olan scout yalnız Replace ile alınır: eski işi biter
    /// (GameSession.EndScoutJob — talimatlı aramanın bulduğu oyuncular gelir, başlamamış haftaların ücreti geri gelir).</summary>
    public sealed class ScoutPlayerCommand : Command
    {
        public int PlayerId { get; set; }
        public ScoutMode Mode { get; set; }
        public int ScoutId { get; set; }
        public bool Replace { get; set; }
        public override string Describe() => $"Scout görevi {PlayerId} ({Mode})";
        public override string Describe(World world) => $"Scout görevi {PlayerName(world, PlayerId)} ({Mode})";
    }

    /// <summary>Koç işi komutunun türü: bir koçun bir işini aç / kapa · oyun dağıtsın (Ask Assistant to Assign) · bütün atamaları kaldır.</summary>
    public enum CoachJobOp { Set, Auto }

    /// <summary>KOÇ İŞLERİ (Staff › Coaching; Sim.CoachJobs): Set — StaffId'deki koçun Job işini On'a göre açar ya da kapatır (rolünün alabildiği iş: genel koç altı genel iş, kondisyon koçu
    /// Physical, kaleci koçu Goalkeeping; birden çok işi olan koçun emeği bölünür; koçun son işi kapatılamaz — Youth da iş sayılır); Auto — oyun koçları işlere dengeli dağıtır.</summary>
    public sealed class CoachJobCommand : Command
    {
        public CoachJobOp Op { get; set; }
        public int StaffId { get; set; }
        public int Job { get; set; }
        public bool On { get; set; }
        public override string Describe() => Op == CoachJobOp.Set ? $"Koç işi {StaffId}: {(Sim.CoachJob)Job} {(On ? "+" : "−")}" : "Koç işleri: otomatik dağıt";
    }

    /// <summary>Scout işi komutunun türü: genel taramaya al (ya da işini bitir) · rakip analizine ata · talimatlı arama başlat.</summary>
    public enum ScoutJobAction { General, Opposition, Search }

    /// <summary>SCOUT İŞİ (Scouting › Assignments; Sim.ScoutJobs): ScoutId'deki scouta iş verir. General: işini bitirip genel taramaya alır. Opposition: rakip analizine atar (öncekisi genel taramaya
    /// döner). Search: talimatlı arama — ölçütler (Positions boşsa hepsi, AgeMin–AgeMax, Ability, Potential, MaxFee 0 = sınırsız, Contract), bölge (Region + RegionKey: kıta / ülke / lig anahtarı)
    /// ve süre (Weeks, ScoutSearchWeeks'ten); ücret (haftalık ücret × hafta) kasadan düşer. Scoutun başka işi varsa (oyuncu izleme, arama, rakip analizi) Replace olmadan reddedilir.</summary>
    public sealed class ScoutJobCommand : Command
    {
        public ScoutJobAction Job { get; set; }
        public int ScoutId { get; set; }
        public bool Replace { get; set; }
        public int Weeks { get; set; }
        public int[] Positions { get; set; } = new int[0];
        public int AgeMin { get; set; } = 16;
        public int AgeMax { get; set; } = 40;
        /// <summary>Yetenek ve potansiyel yıldız aralığı, yarım yıldız biriminde (2 = 1★ … 10 = 5★; 0 = sınırsız).</summary>
        public int CaMin { get; set; }
        public int CaMax { get; set; }
        public int PaMin { get; set; }
        public int PaMax { get; set; }
        public long MaxFee { get; set; }
        public int Contract { get; set; }
        public int Region { get; set; }
        public string RegionKey { get; set; } = "";
        public override string Describe() => $"Scout işi {ScoutId}: {Job}{(Job == ScoutJobAction.Search ? $" ({Weeks} hafta, bölge {(Model.ScoutSearchRegion)Region} {RegionKey})" : "")}";
    }

    /// <summary>Komut sonucu: başarı/hata + kullanıcıya mesaj.</summary>
    public sealed class CommandResult
    {
        public bool Ok { get; set; }
        public string Message { get; set; }
        public static CommandResult Success(string msg = null) => new CommandResult { Ok = true, Message = msg };
        public static CommandResult Fail(string msg) => new CommandResult { Ok = false, Message = msg };
    }

    /// <summary>Gün ilerlerken çağrılan işleyiciler (maç günü, transfer AI, moral, finans…). Sırayla çalışır.</summary>
    public interface IDayProcessor
    {
        void OnDayStart(World world, GameSession session);
    }
}
