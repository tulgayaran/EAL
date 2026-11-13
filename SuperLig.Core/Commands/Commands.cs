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
        public override bool LogCommand => false;
        public override string Describe() => $"Maç ilerlemesi: {MatchKey} sahiplik {Chain}";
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

    /// <summary>Transfer listesi (oyuncu sayfası › Contract, kendi oyuncum): Listed = true listeye koyar (AskingPrice: istenen bonservis, €; 0 = piyasa değeri), false çıkarır. Listedeki oyuncuya yapay zekâ kulüpleri
    /// teklif getirir (gelen kutusu, Yes/No); gelen teklif yanıtlanmadan listeden çıkarılamaz.</summary>
    /// <summary>Transfer listesi (Loan = false: Listed → listeye, AskingPrice 0 = piyasa değeri) ya da kiralık listesi (Loan = true: Listed → kiralığa açık). Oyuncu sayfası › Contract.</summary>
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

    /// <summary>Kombine satışı (FINANCES › Tickets, PUT ON SALE): sezon başındaki RESPONSE REQUIRED sorusunun yanıtı — maç bileti fiyatları teyit edilmiş sayılır, indirim yüzdesiyle kombineler satılır (Sim.SeasonTickets.Sell), sonuç tablosu gelen kutusuna.</summary>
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

    /// <summary>Oyun başı bütçe dağılımı (€): tesis, U21, personel (yıllık maaş tavanı); kalan = transfer bütçesi. Scout / Coach eski kalemler (yok sayılır). Sınırlar BudgetRules'ta doğrulanır.</summary>
    public sealed class SetBudgetCommand : Command
    {
        public long Facilities { get; set; }
        public long Scout { get; set; }
        public long Coach { get; set; }
        public long Youth { get; set; }
        /// <summary>Personel bütçesi (teknik ekip ve scout yıllık maaş tavanı; ağ protokolü 48).</summary>
        public long Staff { get; set; }
        public override string Describe() => $"Bütçe: tesis {Model.Money.Format(Facilities)}, U21 {Model.Money.Format(Youth)}, personel {Model.Money.Format(Staff)}/yıl";
    }

    /// <summary>Oyun başı kurulum tamamlandı (kimlik + bütçe girildi). Herkes gönderince oturum kurulumu kapatır: karşılama mesajları, draft açılır.</summary>
    public sealed class SetupDoneCommand : Command
    {
        public override string Describe() => "Kurulum tamam";
    }

    /// <summary>Draft istek listesine ekle / çıkar (varsa çıkarır, yoksa ekler). Ön seçim adımında herkes (en çok DraftPrePicks), scout adımında yalnızca sunulanlar.</summary>
    public sealed class DraftToggleCommand : Command
    {
        public int PlayerId { get; set; }
        public override string Describe() => $"Draft istek: {PlayerId}";
        public override bool LogCommand => false;   // DraftToggle kendi satırını yazar (+ / − ad, bant, bilgi, değer)
    }

    /// <summary>Draft 1. adım: ön seçimleri gönder (0–DraftPrePicks oyuncu; Σ bonservis + maaş ≤ transfer bütçesi) → scout listesi üretilir.</summary>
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
    /// <summary>Maç içi değişiklik: sahiplik sırası Chain'den önce uygulanır (canlı ekranda hemen, gün sonu simülasyonunda aynı noktada).</summary>
    public sealed class MatchSubCommand : Command
    {
        public string MatchKey { get; set; } = ""; public int Chain { get; set; } public int OutId { get; set; } public int InId { get; set; }
        public override string Describe() => $"Maç değişikliği {MatchKey} @{Chain}: {OutId} → {InId}";
        public override string Describe(World world) => $"Maç değişikliği @{Chain}: {PlayerName(world, InId)} ↔ {PlayerName(world, OutId)}";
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

    public sealed class TransferOfferCommand : Command
    {
        public int PlayerId { get; set; }
        public long Fee { get; set; } = -1;
        public long Wage { get; set; }
        public int Years { get; set; } = 3;
        public override string Describe() => Fee < 0 ? $"Transfer görüşmesi açıldı {PlayerId}" : $"Transfer teklifi {PlayerId}: bonservis {Model.Money.Format(Fee)}, maaş {Model.Money.Format(Wage)}, {Years} yıl";
        public override string Describe(World world) => Fee < 0 ? $"Transfer görüşmesi açıldı {PlayerName(world, PlayerId)}" : $"Transfer teklifi {PlayerName(world, PlayerId)}: bonservis {Model.Money.Format(Fee)}, maaş {Model.Money.Format(Wage)}, {Years} yıl";
    }

    /// <summary>Sezon içi görüşmeden vazgeç (yalnızca pazarlık sürerken; anlaşılmış transfer geri alınmaz).</summary>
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

    /// <summary>Antrenmanda çalışılan taktik yuvası (TRAINING › TACTIC FAMILIARITY): Tactical seansların kazancı bu yuvaya; −1 = etkin taktik.</summary>
    public sealed class TrainingTacticCommand : Command
    {
        public int Slot { get; set; } = -1;
        public override string Describe() => $"Antrenman taktiği: {(Slot < 0 ? "etkin" : (Slot + 1).ToString())}";
    }

    /// <summary>Bireysel antrenman sütunu: yeni mevki ya da ek odak (nitelik).</summary>
    public enum IndividualTarget : byte { Position, Attribute }

    /// <summary>Bireysel antrenman (TRAINING › Individual): Target=Position → oyuncuya yeni mevki hedefi (NewPosition null = iptal); Target=Attribute → ek odak niteliği (FocusAttr null = iptal).</summary>
    public sealed class IndividualTrainingCommand : Command
    {
        public int PlayerId { get; set; }
        public IndividualTarget Target { get; set; } = IndividualTarget.Position;
        public Model.Position? NewPosition { get; set; }
        public Model.Attr? FocusAttr { get; set; }
        public override string Describe() => Target == IndividualTarget.Attribute
            ? $"Bireysel antrenman (odak): oyuncu {PlayerId} → {(FocusAttr.HasValue ? FocusAttr.Value.ToString() : "yok")}"
            : $"Bireysel antrenman (mevki): oyuncu {PlayerId} → {(NewPosition.HasValue ? NewPosition.Value.ToString() : "yok")}";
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

    public enum StaffOp { Toggle, Submit }

    /// <summary>Teknik ekip ve scout seçimi (draft'ın son adımı, oyuncular imzalandıktan sonra; DraftStage.Staff; Sim.StaffDraft): Toggle = listedeki kişiyi seç / bırak (yıllık maaşı draft'tan kalan transfer bütçesinden düşer / döner;
    /// koç ve scout üst sınırları), Submit = seçimi gönder (kişiler kulübe bağlanır; herkes gönderince draft kapanır).</summary>
    public sealed class StaffCommand : Command
    {
        public StaffOp Op { get; set; }
        public int StaffId { get; set; }
        public override string Describe() => Op == StaffOp.Submit ? "Personel: gönder" : $"Personel: seç/bırak {StaffId}";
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
    /// <summary>Kadro hamlesi: AutoPick (Formation: diziliş adı, boş = mevcut/varsayılan) · SetFormation (Formation) · Swap (PlayerId ↔ OtherId) · MoveTo (PlayerId → Slot: yer kodu ya da S1…S12) · Drop (PlayerId kadro dışı) ·
    /// Restore (Slot: "id:yer;id:yer;…" — kadronun tamamı verilen hale döner; Tactics sayfasındaki UNDO).</summary>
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

    public enum TacticOp { Select, SetStyle, SetMentality, SetInstruction }
    /// <summary>Taktik yuvası hamlesi: Select (Slot 0–2 etkin olur; boşsa etkin taktiğin kadrosu kopyalanır) · SetStyle (Slot, Style etiketi/adı) · SetMentality (Slot, Mentality) · SetInstruction (Slot, Instr 0–7, Level −2 … +2).</summary>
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
            TacticOp.SetInstruction => $"Taktik: yuva {Slot + 1} talimat {Instr} = {Level}",
            _ => $"Taktik: yuva {Slot + 1} mentalite {Mentality}"
        };
    }

    /// <summary>İki seçenek (karar: "1 ay" kaldırıldı — üç düğme oyuncu sayfasında yıldızları boğuyordu): Week → 1 hafta (bir basamak), Full → tam rapor.</summary>
    public enum ScoutMode { Week, Full }

    /// <summary>Oyuncu sayfasından scout görevi: Week → 1 hafta (bir basamak, en çok good), Full → tam rapor (ücret ve süre kalan bilinmezliğe göre: vague ~2 ay / fair ~1 ay / good ~2 hafta, ±1 hafta). Ücret kasadan düşer.</summary>
    public sealed class ScoutPlayerCommand : Command
    {
        public int PlayerId { get; set; }
        public ScoutMode Mode { get; set; }
        public override string Describe() => $"Scout görevi {PlayerId} ({Mode})";
        public override string Describe(World world) => $"Scout görevi {PlayerName(world, PlayerId)} ({Mode})";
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
