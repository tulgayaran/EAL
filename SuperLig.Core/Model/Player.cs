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
        public int Id { get; set; }                 // EA ID (regen'lerde 1.000.000+)
        public string Name { get; set; }
        public int Age { get; set; }
        public string Nation { get; set; }
        public Position Position { get; set; }
        /// <summary>İkincil mevkiler = mevki puanı ≥ 15 olanlar (accomplished); listelerdeki "D (RLC), DM" yazımı bunlardan kurulur. PositionRatings ile eşzamanlı tutulur (SetPosRating).</summary>
        public List<Position> AltPositions { get; } = new List<Position>();
        /// <summary>Mevki puanları 1–20 (FM'in mevki yeteneği): ana mevki 20, ikincil 16–19, komşu mevkiler 10–14 (competent), iki adım uzak 5–9 (unconvincing); puanı olmayan mevki awkward (2).
        /// CSV'deki Positions_FM sütunundan ("CB:20;LB:17;CDM:13") ya da dünya kurulurken Rating.PositionRatingGen üretir; bireysel antrenman yükseltir. Yerdeki güç cezası puandan (Rating.PositionFit).</summary>
        public Dictionary<Position, int> PositionRatings { get; } = new Dictionary<Position, int>();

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
        public int WeakFoot { get; set; }           // 1–5
        public int SkillMoves { get; set; }         // 1–5
        public int HeightCm { get; set; }
        public int WeightKg { get; set; }
        public List<string> PlayStyles { get; } = new List<string>();
        public Attributes Attributes { get; set; } = new Attributes();

        /// <summary>FM'in gizli nitelikleri (ekranda görünmez; CSV'den okunur, yoksa HiddenAttributeGenerator üretir).</summary>
        public HiddenAttributes Hidden { get; set; } = new HiddenAttributes();

        /// <summary>Bağlı olduğu kulüp (null = serbest).</summary>
        public int? ClubId { get; set; }
        /// <summary>Kulübüne katıldığı gün (draft imzası, ikame, takviye, sezon içi transfer); null = veri setindeki kadrosunda (eski oyuncu). Yapay zekâ kulübü yeni aldığı oyuncuyu satmaz (Sim.TransferAi).</summary>
        public DateTime? JoinedOn { get; set; }

        /// <summary>EA verisindeki OVR (kontrol için). Oyun içi OVR niteliklerden hesaplanır.</summary>
        public int SourceOvr { get; set; }

        /// <summary>
        /// Kişisel düzeltme: EA'nın şöhret bonusu vb. yüzünden hesaplanan OVR ile EA OVR arasındaki fark.
        /// Yükleme anında (EA − hesaplanan) olarak sabitlenir; sonra nitelikler değişse de aynı kalır,
        /// böylece başlangıçta OVR = EA OVR olur, gelişim/gerileme ise niteliklerden gelir.
        /// </summary>
        public int OvrAdjust { get; set; }

        /// <summary>Gizli potansiyel (veri setinde yok; oyun üretir, bkz. PotentialGenerator). null = henüz üretilmedi.</summary>
        public int? Potential { get; set; }

        /// <summary>Piyasa değeri / bonservis (€). Transfermarkt'tan (CSV TM_Value) ya da formülden (MarketValue.Estimate); oyun başında hesaplanır.</summary>
        public long Value { get; set; }
        /// <summary>Değer gerçek veriden mi (Transfermarkt) yoksa formülden mi.</summary>
        public bool ValueFromData { get; set; }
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

        /// <summary>Bireysel antrenman: öğrenilen yeni mevki (null = yok) ve ilerleme 0–100 (Sim.IndividualTraining). Bitince mevki AltPositions'a girer.</summary>
        public Position? LearningPosition { get; set; }
        public double LearningProgress { get; set; }
        /// <summary>Bireysel antrenman, ek odak: geliştirilen nitelik (null = yok) ve bir sonraki iç puana (1–99 ölçeği) ilerleme 0–100. Odak kalıcıdır; nitelik 99'a varınca temizlenir.</summary>
        public Attr? FocusAttr { get; set; }
        public double FocusProgress { get; set; }

        // --- Sezon içi durum (iskelet: varsayılanlar; maç/antrenman motoru güncelleyecek) ---
        public int Condition { get; set; } = 100;        // % kondisyon
        public int Sharpness { get; set; } = 50;         // % maç formu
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
        public List<double> RecentRatings { get; } = new List<double>();   // son maçlar (en yeni sonda)
        public double AvgRating => RecentRatings.Count == 0 ? 0 : RecentRatings.Average();
        /// <summary>Son n maçın ortalama puanı (maç yoksa 0).</summary>
        public double AvgRatingLast(int n) => RecentRatings.Count == 0 ? 0 : RecentRatings.Skip(Math.Max(0, RecentRatings.Count - n)).Average();
        /// <summary>Sakatlık (null = sağlam); gerçek süre gizlidir, ekranda aralık (Sim.Injuries.Label). Sezon başı sakatlıkları Sim.Injuries.SeedClub.</summary>
        public Injury Injury { get; set; }
        public bool Injured => Injury != null;

        // --- Türetilmiş değerler (hesaplanır, saklanmaz) ---
        public bool IsGoalkeeper => Position == Position.GK;
        public int Ovr => RatingCalculator.Ovr(this, Position);
        public int OvrAt(Position p) => RatingCalculator.Ovr(this, p);

        public bool CanPlay(Position p) => Position == p || AltPositions.Contains(p);

        /// <summary>Mevcut yetenek yıldızı (1–5, yarım adım; ½★ yok). OVR gizli; menajer bunu görür.</summary>
        public double CurrentStars => StarRating.FromOvr(Ovr);
        /// <summary>GERÇEK potansiyel yıldızı (gizli); menajer bunu değil, PaLow–PaHigh aralığını görür.</summary>
        public double PotentialStars => StarRating.FromOvr(Math.Max(Ovr, Potential ?? Ovr));

        /// <summary>
        /// Menajere gösterilen potansiyel aralığı (belirsizlik, karar 2026-09-12): gerçek PA bu aralığın içindedir.
        /// Alt sınıra kadar mavi, alt–üst arası beyaz (belirsiz) yıldız. Genişlik oyuncu başına rastgele ½–2 yıldız
        /// (yaşlılarda dar), oyun seed'ine bağlı. İleride scout/antrenör bilgisi aralığı daraltır. -1 = henüz atanmadı (kesin gösterilir).
        /// </summary>
        public double PaLow { get; set; } = -1;
        public double PaHigh { get; set; } = -1;
        /// <summary>Bu yaştan itibaren potansiyel kesindir ve mevcut yeteneğe eşittir (PA = CA; belirsizlik aralığı yok) — 30+ oyuncunun "gelişme payı" kalmamıştır.</summary>
        public const int PaCertainAge = 30;
        /// <summary>Gösterilen potansiyel aralığı — iki değişmez kuralla: PA'nın alt sınırı CA'dan küçük olamaz (CA antrenmanla yükselse de aralık onun altında kalmaz) ve 30+ yaşta PA = CA (aralık yok).</summary>
        public (double low, double high) PotentialRange
        {
            get
            {
                double ca = CurrentStars;
                if (Age >= PaCertainAge) return (ca, ca);
                if (PaLow < 0) { double t = PotentialStars; return (t, t); }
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
