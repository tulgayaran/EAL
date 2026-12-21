using System.Collections.Generic;
using System.Linq;
using System;
using SuperLig.Core.Rating;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Oyuncu. Ham nitelikler + kimlik bilgileri. OVR/ana nitelikler <see cref="RatingCalculator"/> ile türetilir;
    /// OVR menajere gösterilmez, yalnızca arka planda kullanılır.
    /// </summary>
    public sealed class Player
    {
        public int Id { get; set; }                 // oyun dosyasının ID sütunu (FM'in oyuncu numarası FM_UID sütununda durur)
        public string Name { get; set; }
        public int Age { get; set; }
        public string Nation { get; set; }
        public Position Position { get => _position; set { _position = value; Attributes.Touch(); } }   // ana mevki OVR'ı belirler: atama oyuncu sürümünü artırır (Attributes.Version)
        private Position _position;
        /// <summary>İkincil mevkiler = mevki puanı ≥ 15 olanlar (accomplished); listelerdeki "D (RLC), DM" yazımı bunlardan kurulur. PositionRatings ile eşzamanlı tutulur (SetPosRating).</summary>
        public List<Position> AltPositions { get; private set; } = new List<Position>();
        /// <summary>Mevki puanları 1–20 (FM'in mevki yeteneği; kademeler Rating.PositionFit: 18–20 natural · 15–17 accomplished · 12–14 competent · 9–11 unconvincing · 5–8 awkward · 1–4 ineffectual): ana mevki 20; puanı olmayan mevki 2.
        /// Oyun dosyasının Positions_FM sütunundan ("CB:20;LB:17;CDM:13" — FM27'nin mevki yatkınlıkları); bireysel antrenman yükseltir. Yerdeki güç cezası puandan (Rating.PositionFit).</summary>
        public Dictionary<Position, int> PositionRatings { get; private set; } = new Dictionary<Position, int>();

        /// <summary>Kanat bek puanları (WB R / WB L; FM27'nin WBR / WBL puanı, natural 20 yazılır). Oyunun 12 mevkisinden biri olmadığı için ayrı durur; 0 = veride yok (üretilmiş oyuncu, sürüm 121 ve öncesi
        /// kayıt): puan bek ve kanat orta saha puanından türetilir (Rating.PositionFit.WingBackRating).</summary>
        public int WingBackR { get; set; }
        public int WingBackL { get; set; }

        public int PosRating(Position pos)
        {
            if (pos == Position.ST || pos == Position.CF) return Math.Max(RatingOf(Position.ST), RatingOf(Position.CF));   // CF = ST (FM yazımında tek mevki "ST (C)")
            return RatingOf(pos);
        }

        private int RatingOf(Position pos)
        {
            if (pos == Position) return 20;
            if (PositionRatings.TryGetValue(pos, out var r)) return r;
            return AltPositions.Contains(pos) ? 17 : 2;
        }

        /// <summary>Mevki puanını yazar; ≥ 15 ise ikincil mevki listesine girer, altındaysa çıkar (ana mevki değişmez).</summary>
        public void SetPosRating(Position pos, int rating)
        {
            if (pos == Position) return;
            rating = Math.Max(1, Math.Min(20, rating));
            PositionRatings[pos] = rating;
            if (rating >= 15) { if (!AltPositions.Contains(pos)) AltPositions.Add(pos); }
            else AltPositions.Remove(pos);
        }
        public Foot PreferredFoot { get; set; }
        public int WeakFoot { get; set; }           // 1–5 (zayıf ayağın FM puanından: PlayerCsvLoader.WeakFootStars)
        public int SkillMoves { get; set; }         // kullanılmıyor (veride yok; kayıt düzeninde durur)
        public int HeightCm { get; set; }
        public int WeightKg { get; set; }           // kullanılmıyor (veride yok; kayıt düzeninde durur)
        /// <summary>Oyuncu özellikleri (FM'in "player traits"i: "Runs With Ball Often" …); oyuncu sayfasının PLAYER TRAITS listesi.</summary>
        public List<string> PlayStyles { get; private set; } = new List<string>();
        public Attributes Attributes { get; set; } = new Attributes();

        /// <summary>FM'in gizli nitelikleri (ekranda görünmez; oyun dosyasından okunur).</summary>
        public HiddenAttributes Hidden { get; set; } = new HiddenAttributes();

        /// <summary>Bağlı olduğu kulüp (null = serbest).</summary>
        public int? ClubId { get; set; }
        /// <summary>Kulübüne katıldığı gün (draft imzası, ikame, takviye, sezon içi transfer); null = veri setindeki kadrosunda (eski oyuncu). Yapay zekâ kulübü yeni aldığı oyuncuyu satmaz (Sim.TransferAi).</summary>
        public DateTime? JoinedOn { get; set; }

        /// <summary>Oyun başındaki OVR: FM'in CA'sının karşılığı (RatingCalculator.OvrFromCa). Oyun içi OVR niteliklerden hesaplanır.</summary>
        public int SourceOvr { get; set; }

        /// <summary>
        /// Kişisel düzeltme: CA'dan gelen OVR ile niteliklerden hesaplanan OVR arasındaki fark (FM'in CA'sı kendi mevki ağırlıklarıyla oluşur; bizim ağırlıklarımız onu tam vermez).
        /// Yükleme anında (CA'nın OVR'ı − hesaplanan) olarak sabitlenir; sonra nitelikler değişse de aynı kalır,
        /// böylece başlangıçta OVR tam olarak CA'nın karşılığıdır, gelişim/gerileme ise niteliklerden gelir.
        /// </summary>
        public int OvrAdjust { get => _ovrAdjust; set { _ovrAdjust = value; Attributes.Touch(); } }   // atama oyuncu sürümünü artırır (Attributes.Version)
        private int _ovrAdjust;

        /// <summary>Gizli potansiyel (OVR ölçeğinde): FM'in PA'sının karşılığı (RatingCalculator.OvrFromCa). null = henüz belirlenmedi.</summary>
        public int? Potential { get; set; }

        /// <summary>Piyasa değeri / bonservis (€). Formülden (MarketValue.Estimate — Transfermarkt ölçeği; karar: FM27'nin değeri kullanılmaz); dünya kurulurken belirlenir.</summary>
        public long Value { get => _value; set { _value = value; Attributes.Touch(); } }   // atama oyuncu sürümünü artırır (Attributes.Version: bant A sırası değere de bakar)
        private long _value;
        /// <summary>Oyun dosyasında FM27'nin kendi değeri var mıydı (dosyanın ValueSource sütunu). Değer formülden geldiği için oyunda kullanılmaz; kayıt biçiminde durur.</summary>
        public bool ValueFromData { get; set; }
        /// <summary>Değerin ölçüsü: değerin son belirlendiği andaki OVR (0 = henüz yazılmadı — ilk aylık gelişim adımı o günkü OVR'yi yazar). Yaz değerlemesi (Sim.Development.Revalue)
        /// değeri, formülün bugünkü OVR ve yaşla verdiği değerin bu OVR ve bir önceki yaşla verdiğine oranıyla çarpar; sonra bugünkü OVR'yi yazar. Kayda girer (v118).</summary>
        public int ValueOvr { get; set; }
        /// <summary>GELİŞİM KAYDI (Sim.Development.Log; tasarım §9.4): kalıcı nitelik değişimleri — gelişim, gerileme, zihinsel artış ve bireysel antrenmanın verdiği iç puanlar — ay ay,
        /// paketli (ay sayacı · nitelik · fark). Geçici dalgalanma kaydedilmez (hesaplanır). Son GameConfig.DevHistoryMonths ayı tutar; oyuncu sayfasının DEVELOPMENT grafiği
        /// bundan çizilir (Development.History). Kayda girer (v119).</summary>
        public List<int> DevLog { get; } = new List<int>();
        /// <summary>Yıllık maaş (€), bkz. WageModel; listelerde yıllık gösterilir (oyuncu sayfasında haftalık da).</summary>
        public long Wage { get; set; }
        /// <summary>Sözleşme bitiş yılı (sezon sonu, Haziran; 0 = bilinmiyor/yok — AI kulüp oyuncuları şimdilik). Draft'ta doğrudan imzada menajer seçer (1–5 yıl).</summary>
        public int ContractUntil { get; set; }
        /// <summary>Sözleşmenin yürürlükteki ek kalemleri (primler ve maddeler — Model.ContractItem; sözleşme ekranında imzalanan şartlardan). Oyuncu kulüp değiştirince kapanır
        /// (GameSession.CompleteDeal / CompleteSale); yeni kulübüyle imzaladığı sözleşmenin kalemleri yazılır. Boş liste = ek kalem yok.</summary>
        public List<ContractItem> Clauses { get; set; } = new List<ContractItem>();
        public ContractItem Clause(ContractItemKind kind) { foreach (var c in Clauses) if (c.Kind == kind) return c; return null; }
        /// <summary>Transfer listesi (menajer, TransferListCommand): listedeki oyuncuya yapay zekâ kulüpleri teklif getirir (GameSession.AiSaleOffers; Sim.SaleAi); AskingPrice istenen bonservis (€; 0 = fiyat yok — açılışı kulüp belirler): yazıldıysa kulübün açılış teklifi bunu aşmaz.
        /// Kadro listesinde INF rozeti "Lst"; liste filtresinin TRANSFER STATUS ölçütü.</summary>
        public bool TransferListed { get; set; }
        public long AskingPrice { get; set; }
        /// <summary>EMEKLİLİK (karar; Sim.Retirement; tasarım §2.9): oyuncu futbolu bırakacağını açıkladı — içinde bulunulan sezonun sonunda (30 Haziran) bırakır. Herkese görünür
        /// (kadro listesinde INF rozeti "Ret"). Sözleşmesi uzatılamaz, yapay zekâ kulüpleri teklif getirmez, kiralık verilemez.</summary>
        public bool Retiring { get; set; }
        /// <summary>EMEKLİLİK KURASI (karar; Sim.Retirement; tasarım §2.9): son sezonunun yaşı — RetireDrawAge yaşına girince bir kez çekilir (saha 35–38, kaleci 37–40); 0 = çekilmedi.
        /// Yaşı buna varınca sezon başında açıklar (Retiring); o güne kadar herkese "Thinking of retiring in N years" görünür (Retirement.YearsLeft). Kayıt v148.</summary>
        public int RetireAge { get; set; }
        /// <summary>Futbolu bıraktı: dünyanın oyuncuları arasında değildir (World.Players saymaz; aranmaz, teklif almaz), numarasıyla bulunur (World.GetPlayer — arşiv, geçmiş maçlar, mesajlar).</summary>
        public bool Retired { get; set; }
        /// <summary>Kulüplere önerme (menajer, OfferToClubsCommand): son önerme günü ve istenen fiyat (€). İlgilenen kulüpler birkaç gün içinde yanıtlar (GameSession.AiSaleOffers);
        /// oyuncu kulüp değiştirince sıfırlanır.</summary>
        public DateTime? OfferedOn { get; set; }
        public long OfferPrice { get; set; }
        /// <summary>Kiralık listesinde (menajer, TransferListCommand Loan = true; oyuncu sayfası › Contract › MAKE AVAILABLE FOR LOAN): kadro listesinde INF rozeti "Loa"; liste filtresinin LOAN STATUS ölçütü.
        /// Listedeki oyuncuya yapay zekâ kulüplerinin kiralık isteği sırasına bakılmadan ve daha sık gelir (Sim.LoanAi.Wanted / ApproachRoll; GameSession.AiLoanOffers). Oyuncu kiralığa gidince işaret kalkar.</summary>
        public bool LoanListed { get; set; }
        /// <summary>LİSTE KONUŞMASI (GameSession.ListTalks; tasarım "Listeye konan mutlu oyuncu"): kulüpte mutluyken transfer ya da kiralık listesine konan A takımı oyuncusu kurayla menajere gelir.
        /// ListTalkKind: bekleyen konuşma (0 yok · 1 transfer listesi · 2 kiralık listesi), ListTalkDay: geleceği gün (gün indeksi). Soru sorulunca ya da oyuncu listeden çıkınca / kulüpten ayrılınca sıfırlanır.</summary>
        public int ListTalkKind { get; set; }
        public int ListTalkDay { get; set; }
        /// <summary>LİSTE KÜSKÜNLÜĞÜ (menajer oyuncuyu listede bıraktı, oyuncu kurayla küstü): moral tavanı. ListUpsetDrop: tavanın bugünkü düşüklüğü (puan — moral en çok MoraleModel.Center − bu kadar olabilir),
        /// ListUpsetDays: kalan süre (gün; 0 = küskün değil). İkisi birlikte doğrusal söner (MoraleModel.ListUpsetTick): listedeyken günde 1 gün, listede değilken GameConfig.ListUpsetOffListSpeed gün.
        /// Oyuncu kulüp değiştirince sıfırlanır (World.MovePlayer / MoveToYouth).</summary>
        public double ListUpsetDrop { get; set; }
        public double ListUpsetDays { get; set; }
        /// <summary>Listeye konduğu için küskün mü (moral tavanı sürüyor).</summary>
        public bool ListUpset => ListUpsetDays > 0;
        /// <summary>Liste konuşması ve küskünlüğünü sıfırlar (kulüp değişimi).</summary>
        public void ClearListTalk() { ListTalkKind = 0; ListTalkDay = 0; ListUpsetDrop = 0; ListUpsetDays = 0; }
        /// <summary>OYNAMA SÜRESİ KONUŞMASI (GameSession.PlayTalks; tasarım "Oynamayan mutsuz oyuncu"): oynama süresinden mutsuz (Unhappy) A takımı saha oyuncusu önce yıldızına bağlı bir süre bekler,
        /// sonra oynamadığı her resmî maçtan sonra kurayla menajere gelir. PlayTalkDay: bekleyen konuşmanın günü (gün indeksi; 0 = yok). PlayTalkFrom: bekleme süresinin bittiği, kuranın başladığı gün
        /// (gün indeksi; 0 = süre çekilmedi — mutsuz olduğu maçta ya da "sabret" yanıtını kabul edince çekilir; oynayıp mutsuzluğu geçince sıfırlanır). PlayTalkTries: bekleme bittikten sonra
        /// çekilen kura sayısı (olasılık bununla artar).</summary>
        public int PlayTalkDay { get; set; }
        public int PlayTalkFrom { get; set; }
        public int PlayTalkTries { get; set; }
        /// <summary>OYNAMAMA KÜSKÜNLÜĞÜ (menajer söz vermedi ve oyuncu küstü, ya da verilen söz tutulmadı): moral tavanı. PlayUpsetDrop: tavanın düşüklüğü (puan — moral en çok MoraleModel.Center − bu kadar),
        /// PlayUpsetStep: oynadığı her resmî maçta (20+ dk) tavanın yükseldiği puan. ZAMANLA SÖNMEZ: yalnız oynadıkça yükselir (MoraleModel.PlayUpsetOnAppearance).</summary>
        public double PlayUpsetDrop { get; set; }
        public double PlayUpsetStep { get; set; }
        public bool PlayUpset => PlayUpsetDrop > 0;
        /// <summary>SÖZ (menajer daha çok oynatacağına söz verdi): PromiseLeft = pencerede kalan resmî maç (0 = söz yok), PromiseNeed = o pencerede hâlâ oynaması gereken maç (20+ dk). Sakat ya da cezalı olduğu
        /// maç pencereden düşmez. PromiseNeed 0'a inince söz tutulmuştur; kalan maç gerekenden azalınca bozulmuştur (GameSession.PlayTalksAfterMatch). Kadro listesinde INF rozeti "Prm".</summary>
        public int PromiseLeft { get; set; }
        public int PromiseNeed { get; set; }
        public bool Promised => PromiseLeft > 0;
        /// <summary>KAYIT KONUŞMASI (GameSession.RegTalks; tasarım "Kayıt dışı kalan oyuncu"): RegTalkDay — lig listesinde yer verilmeyen oyuncunun menajere geleceği gün (gün indeksi; 0 = yok);
        /// RegPromiseCloses — NEXT WINDOW sözünün vadesine kalan pencere kapanışı (0 = söz yok; sıradaki pencerenin kapanışında listede değilse söz bozulur); RegUpsetDrop / RegUpsetDays — kayıt
        /// küskünlüğü: moral tavanının bugünkü düşüklüğü (puan) ve kalan süre (gün; 0 = küskün değil), ikisi birlikte doğrusal söner (MoraleModel.RegUpsetTick).</summary>
        public int RegTalkDay { get; set; }
        public int RegPromiseCloses { get; set; }
        public double RegUpsetDrop { get; set; }
        public double RegUpsetDays { get; set; }
        public bool RegUpset => RegUpsetDays > 0;
        public bool RegPromised => RegPromiseCloses > 0;

        /// <summary>Bütün konuşma, küskünlük ve söz durumunu sıfırlar (kulüp değişimi: World.MovePlayer / MoveToYouth).</summary>
        public void ClearTalks() { ClearListTalk(); PlayTalkDay = 0; PlayTalkFrom = 0; PlayTalkTries = 0; PlayUpsetDrop = 0; PlayUpsetStep = 0; PromiseLeft = 0; PromiseNeed = 0; RegTalkDay = 0; RegPromiseCloses = 0; RegUpsetDrop = 0; RegUpsetDays = 0; }

        /// <summary>Bireysel antrenman: öğrenilen yeni mevki (null = yok) ve ilerleme 0–100 (Sim.IndividualTraining). Bitince mevki AltPositions'a girer.</summary>
        public Position? LearningPosition { get; set; }
        public double LearningProgress { get; set; }
        /// <summary>Bireysel antrenman, ek odak: geliştirilen nitelik (null = yok) ve bir sonraki iç puana (1–99 ölçeği) ilerleme 0–100. Odak kalıcıdır; nitelik 99'a varınca temizlenir.</summary>
        public Attr? FocusAttr { get; set; }
        public double FocusProgress { get; set; }

        // --- Sezon içi durum (iskelet: varsayılanlar; maç/antrenman motoru güncelleyecek) ---
        public int Condition { get; set; } = 100;        // % kondisyon
        public int Sharpness { get; set; } = 50;         // % maç formu
        /// <summary>Maç formu günlüğü (SHP'nin yönü — Sim.Fitness.SharpState): son Fitness.SharpLogDays (8) günün gün sonu değeri, halka (gün indeksi % 8); yazılmamış gün Fitness.SharpUnset. Kayıt v129.</summary>
        public byte[] SharpLog { get; } = Sim.Fitness.NewSharpLog();
        /// <summary>OYUNCU BAŞINA DİNLENME (karar; TRAINING › Individual › REST — IndividualTrainingCommand, Target = Rest): oyuncunun takım antrenmanına çıkmadığı SON günün indeksi (GameCalendar.DayIndex;
        /// o gün dâhil); −1 = dinlenmiyor. İnsan kulübünün A takımında işler (Sim.TeamTraining.Resting; GameSession.DailyCondition): o günlerde iki seans da onun için Rest sayılır, antrenman sakatlığı,
        /// idman maçının maç formu ve bireysel antrenman yoktur; takım kazançları antrenmana çıkanların payıyla çarpılır (TeamTraining.Participation). Kayda girer (v142).</summary>
        public int RestUntilDay { get; set; } = -1;

        // En düşük bit en son kaydedilen çalışmadır. Bilinmeyen gün devamsızlık değildir.
        internal int SquadWorkDay = -1;
        internal ushort SquadWorkDays, SquadAttended;
        internal void ClearSquadWork()
        {
            SquadWorkDay = -1; SquadWorkDays = SquadAttended = 0;
        }
        /// <summary>EK ODAĞIN BAŞLANGICI (Sim.IndividualTraining.FocusStepPercent — TRAINING › Individual'ın PROGRESS çubuğu): odak seçildiğinde, ya da nitelik son ekran basamağını atladığında, niteliğin iç değeri
        /// (1–99); 0 = yazılmamış (odak yok, ya da alan eklenmeden önce başlamış odak — ilk antrenman gününde bugünkü değeri alır). Çubuk bu değerden bir sonraki basamağa giden yolu gösterir: 0'dan başlar. Kayda girer (v143).</summary>
        public int FocusFrom { get; set; }
        public Morale Morale { get; set; } = Morale.Good;   // kademe; MoralePts'ten türer (Sim.MoraleModel)
        public int MoralePts { get; set; } = 65;             // gizli moral puanı 0–100 (Sim.MoraleModel: sonuçlar, tablo, kişisel maç, kadro dışı kalma; 3 günde 1 puan 62'ye gevşer)
        public int BenchRun { get; set; }                    // üst üste 20 dk'dan az oynadığı resmî maç sayısı (oynama süresi mutluluğu ve moral)
        public Happiness PlayingTimeHappiness { get; set; } = Happiness.Satisfied;
        /// <summary>Forma numarası (0 = verilmedi; Sim.SquadNumbers). Klasik dağılım: 1 kaleci, 2 sağ bek, 3 sol bek, 4–6 stoper/DM, 7/11 kanat, 8 orta, 9 forvet, 10 hücum ortası; kalanlar 12'den.</summary>
        public int Number { get; set; }
        /// <summary>KART CEZALARI YARIŞMA GRUBUNA GÖRE (Sim.Suspension: 0 yurt içi — lig + FA Cup, 1 Avrupa — Champions League + Europa League; hazırlık maçı gruba girmez).
        /// Bans: grubun kalan ceza maçı (kırmızı: ikinci sarı SuspensionSecondYellow, doğrudan SuspensionStraightRed); yalnız o grubun maçlarında, kadroda olmadığı her maçla bir düşer.
        /// GroupYellows: grubun sarı kart sayacı (SuspensionYellowLimit'e ulaşınca o grupta 1 maç ceza, sayaçtan düşülür).</summary>
        public int[] Bans { get; } = new int[Sim.Suspension.Groups];
        public int[] GroupYellows { get; } = new int[Sim.Suspension.Groups];
        /// <summary>Bu yarışmanın grubundaki kalan ceza maçı (hazırlık maçında 0).</summary>
        public int BanFor(Sim.CompetitionKind comp) { int g = Sim.Suspension.Group(comp); return g < 0 ? 0 : Bans[g]; }
        /// <summary>Herhangi bir grupta cezası var mı.</summary>
        public bool Suspended => Bans.Any(b => b > 0);
        /// <summary>Oynayabilir mi: sakat değil ve cezasız — yarışma verilirse yalnız o yarışmanın grubundaki ceza sayılır, verilmezse (maç bağlamı yok) herhangi bir ceza.</summary>
        public bool AvailableFor(Sim.CompetitionKind? comp) => !Injured && (comp.HasValue ? BanFor(comp.Value) <= 0 : !Suspended);
        public bool Available => AvailableFor(null);
        public int Apps { get; set; }
        public int SubApps { get; set; }
        public int Goals { get; set; }
        public int Assists { get; set; }
        /// <summary>Yarışma başına sezon istatistikleri (anahtar: CompetitionKind sayısı — lig, Championship, Avrupa, kupa, hazırlık ayrı): maç, gol, asist, puan, maçın oyuncusu, kart,
        /// gol yemeden biten maç (kaleci), şut, dakika. Her maç sonunda GameSession.ApplyResult yazar; kayda girer (v48). Oynamadığı yarışmanın kaydı yoktur.</summary>
        public Dictionary<int, CompStats> CompStats { get; } = new Dictionary<int, CompStats>();
        /// <summary>Yarışmadaki sezon istatistiği (yoksa null).</summary>
        public CompStats StatsIn(int comp) => CompStats.TryGetValue(comp, out var cs) ? cs : null;
        /// <summary>Yarışmadaki sezon istatistiği (yoksa açılır).</summary>
        public CompStats StatsFor(int comp) { if (!CompStats.TryGetValue(comp, out var cs)) CompStats[comp] = cs = new CompStats(); return cs; }
        public List<double> RecentRatings { get; private set; } = new List<double>();   // son maçlar (en yeni sonda)
        /// <summary>MAÇ KOPYASI (karar: maç girdisi başlama vuruşunda donar — GameSession.FreezeAtKickoff): oyuncunun o andaki hâlinin bağımsız kopyası; yalnız maç motoruna verilir
        /// (MatchTeamInput.Players), dünyaya eklenmez. Motorun okuduğu her şey kopyalanır: sayılar ve işaretler değer olarak geçer, nitelikler / gizli nitelikler / mevkiler / oyun stilleri /
        /// son puanlar / sakatlık ayrı nesne olur — sonradan dünyadaki oyuncuda ne değişirse değişsin kopya aynı kalır. Maçın okumadığı kayıtlar (sezon istatistikleri, gelişim ve maç formu
        /// günlükleri, cezalar, sözleşme maddeleri) asıl oyuncuyla paylaşılır.</summary>
        public Player MatchCopy()
        {
            var c = (Player)MemberwiseClone();
            c.Attributes = Attributes.Clone(); c.Hidden = Hidden.Clone();
            c.AltPositions = new List<Position>(AltPositions); c.PositionRatings = new Dictionary<Position, int>(PositionRatings); c.PlayStyles = new List<string>(PlayStyles);
            c.RecentRatings = new List<double>(RecentRatings);
            if (Injury != null) c.Injury = Injury.Copy();
            return c;
        }
        /// <summary>Son puan belleği: RecentRatings en çok bu kadar resmî maç tutar (LAST 5, AV RAT, form çarpanı ve form yıldızı bundan okur).</summary>
        public const int RecentCap = 10;
        /// <summary>FORM YILDIZI (Sim.FormStars): +1 = uzun süredir seviyesinin üstünde oynuyor (CA yarım yıldız yüksek), −1 = altında (yarım yıldız düşük), 0 = olağan. Puanlı resmî maçtan sonra belirlenir.</summary>
        public int FormStar { get; set; }
        /// <summary>Form yıldızının saydığı puanlı resmî maç (son uzun aradan beri; en çok RecentCap) ve son puanlı resmî maçın günü (uzun ara ölçüsü: GameConfig.FormStarIdleDays).</summary>
        public int FormRated { get; set; }
        public DateTime? LastRatedOn { get; set; }
        /// <summary>Form yıldızının OVR karşılığı: kademe × GameConfig.FormStarOvr (yarım yıldız = 4 OVR). Gösterilen yıldıza (CurrentStars), yerdeki OVR'a (Rating.PositionFit) ve maç çarpanına
        /// (Sim.FormStars.Factor) girer; Ovr'ın kendisi değişmez — değer, maaş, potansiyel ondan okunur.</summary>
        public int FormOvr => FormStar * GameConfig.Current.FormStarOvr;
        public double AvgRating => RecentRatings.Count == 0 ? 0 : RecentRatings.Average();
        /// <summary>Son n maçın ortalama puanı (maç yoksa 0).</summary>
        public double AvgRatingLast(int n) => RecentRatings.Count == 0 ? 0 : RecentRatings.Skip(Math.Max(0, RecentRatings.Count - n)).Average();
        /// <summary>Sakatlık (null = sağlam); gerçek süre gizlidir, ekranda aralık (Sim.Injuries.Label). Sezon başı sakatlıkları Sim.Injuries.SeedClub.</summary>
        public Injury Injury { get; set; }
        public bool Injured => Injury != null;
        /// <summary>Sakatlıktan yeni döndü (Sim.Injuries.DayTick iyileşince işaretler; kayıt v114): kulübünün sıradaki maçında oynarsa daha çok yorulur, sakatlık riski artar, sakatlanırsa derecesi
        /// GameConfig.InjuryReturnSeverity (MatchSim). Kulübün o maçı oynanınca kalkar (GameSession.ApplyResult — oyuncu oynamasa da).</summary>
        public bool BackFromInjury { get; set; }

        // --- Türetilmiş değerler (hesaplanır, saklanmaz) ---
        public bool IsGoalkeeper => Position == Position.GK;
        public int Ovr => RatingCalculator.Ovr(this, Position);
        public int OvrAt(Position p) => RatingCalculator.Ovr(this, p);

        public bool CanPlay(Position p) => Position == p || AltPositions.Contains(p);

        /// <summary>Mevcut yetenek yıldızı (1–5, yarım adım; ½★ yok). OVR gizli; menajer bunu görür. Form yıldızı içindedir (FormOvr): formda oyuncu yarım yıldız yüksek, formsuz yarım yıldız düşük görünür.</summary>
        public double CurrentStars => StarRating.FromOvr(Ovr + FormOvr);
        /// <summary>Form yıldızı sayılmadan yetenek yıldızı (yalnız niteliklerden): para ve kural hesapları bunu kullanır (forma geliri, kayıt sırası, sezon başı sakatlık dağıtımı).</summary>
        public double BaseStars => StarRating.FromOvr(Ovr);
        /// <summary>GERÇEK potansiyel yıldızı (gizli); menajer bunu değil, PaLow–PaHigh aralığını görür.</summary>
        public double PotentialStars => StarRating.FromOvr(Math.Max(Ovr, Potential ?? Ovr));

        /// <summary>
        /// Menajere gösterilen potansiyel aralığı (belirsizlik; PotentialGenerator.AssignUncertainty): gerçek PA bu aralığın içindedir.
        /// Alt sınıra kadar mavi, alt–üst arası beyaz (belirsiz) yıldız. Üst uç gerçek PA'dır ya da ondan en çok GameConfig.PaTopOverHalf yarım yıldız yukarıdadır;
        /// aralık üst uçtan aşağı açılır, genişlik oyuncu başına rastgele ½–2 yıldız (yaşlılarda dar), oyun seed'ine bağlı. -1 = henüz atanmadı (kesin gösterilir).
        /// </summary>
        public double PaLow { get; set; } = -1;
        public double PaHigh { get; set; } = -1;
        /// <summary>Potansiyel ekranda kesindir ve mevcut yeteneğe eşittir (PA = CA; belirsizlik aralığı yok): gelişim yaşı (kalecide DevGkAgeShift yıl geç) GameConfig.PaCertainAge ve üstünde —
        /// saha oyuncusunda 27, kalecide 30 yaşından itibaren. O yaştaki oyuncu gelişimin yaş çarpanıyla (Sim.Development.AgeFactor) yalnız az gelişir: görünen potansiyele çıkamaz;
        /// yıldızı yükselirse potansiyeli de onunla yükselir.</summary>
        public bool PaCertain { get { var c = GameConfig.Current; return Age - (IsGoalkeeper ? c.DevGkAgeShift : 0) >= c.PaCertainAge; } }
        /// <summary>Gösterilen potansiyel aralığı — iki değişmez kuralla: PA'nın alt sınırı CA'dan küçük olamaz (CA antrenmanla yükselse de aralık onun altında kalmaz) ve PaCertain yaşında PA = CA (aralık yok).</summary>
        public (double low, double high) PotentialRange
        {
            get
            {
                double ca = CurrentStars;
                if (PaCertain) return (ca, ca);
                if (PaLow < 0) { double t = Math.Max(PotentialStars, ca); return (t, t); }
                double low = Math.Max(PaLow, ca), high = Math.Max(PaHigh, low);
                return (low, high);
            }
        }

        public override string ToString() => $"{Name} ({Position}, {Age}) OVR {Ovr}";
    }
}

namespace SuperLig.Core.Model
{
    /// <summary>Oyuncunun bir yarışmadaki sezon istatistikleri (Player.CompStats): ilk 11 / yedekten maç, gol, asist, maçın oyuncusu (maçın en yüksek puanı), sarı / kırmızı kart,
    /// gol yemeden biten maç (ilk 11'de kaleci), şut, dakika; puan ortalaması = puan toplamı / puanlanan maç.</summary>
    public sealed class CompStats
    {
        public int Apps, SubApps, Goals, Assists, MotM, Yellows, Reds, CleanSheets, Shots, Minutes, Rated;
        public double RatingSum;
        public int Played => Apps + SubApps;
        public double AvgRating => Rated == 0 ? 0 : RatingSum / Rated;
    }
}
