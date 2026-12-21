using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;
using SuperLig.Core.WorldGen;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// YAPAY ZEKÂ KULÜPLERİNİN PAZARI (karar; tasarım §9 "Yapay zekâ kulüplerinin pazarı"; GameConfig Ai* anahtarları). Saf hesap: dünyayı yalnız EnsureSeason değiştirir (sanal bütçeyi kurar);
    /// transferin kendisini GameSession.AiClubs yapar.
    ///   KİM: ligi oynanan yapay zekâ kulüpleri alır ve satar (Trades: Premier League, Championship, kurulumda seçilen ligler, Avrupa kupalarının kulüpleri — dönem başına alım hakkı çekerler);
    ///     ligi oynanmayan kulüpler satar ve yalnız AYRILANIN YERİNE alır: dönem hakları yoktur; satılan, sözleşmesi bitip bırakılan ve futbolu bırakan her A takım oyuncusu bir alım hakkı
    ///     kazandırır (GameSession.AiTransferExecute / AiSoldToHuman / AiContractsExpire / RetirePlayers). Önce serbest oyuncular arasında arar (FindDeal freeOnly), bulamazsa kulüplerden alır.
    ///   NE ZAMAN: transfer penceresi açıkken; kuruluş sezonunda — takvimde yaz penceresi yokken — draft kapanışından 1 Eylül'e kadar (AiMarketFirstSummer).
    ///   BÜTÇE: Club.AiBudget — sezon başında kadro değerinin AiBudgetPct yüzdesi + önceki sezondan kalanın AiBudgetCarryPct yüzdesi; satış geliri eklenir, bonservis düşer. İnsan kulübünün
    ///     oyuncusuna gelen teklifler de bu bütçeye bağlıdır (Available: bütçe − açık tekliflerin tavanları − bekleyen alımlar).
    ///   ALIM: kulüp pazar dönemi başına AiBuysSummer / AiBuysWinter hak çeker, her gün kalan hak ÷ kalan gün olasılıkla pazara çıkar (FindDeal): mevki sınıfı ihtiyaca göre kurayla seçilir,
    ///     adaylar puanlanır, en iyilerine sırayla gidilir — satan kulüp Sim.TransferAi'nin satış kararını verir, oyuncu gelmeye razı olmalıdır (ClubAppeal.Willing).
    ///     GEREKSİZ ALIM YOK (karar; SlotNeed): gelen oyuncu her durumda en az kulübün yedek seviyesindedir; mevki sınıfı doluysa kulüp o sınıf için yalnız ilk tercihleri ilk 11 ortalamasının
    ///     altındaysa pazara çıkar ve gelen, hedef sıradaki son oyuncudan iyi olmalıdır. Uygun aday yoksa alım olmaz (bütçe sonraki döneme kalır).
    ///   TALİP: insan menajerin peşinde olduğu oyuncuya yapay zekâ kulübü iki yoldan talip olur — kendi pazar kurası o oyuncuya denk gelir (FindDeal) ya da menajer bonserviste anlaşınca kurayla
    ///     yarışa girer (FindRival: oyuncu kadrosuna uyan, bonservisi karşılayan, alım hakkı olan kulüp). İkisinde de transfer beklemeye alınır (World.AiMoves) ve oyuncu karar günü seçer.
    ///   TAKAS: kulüp başka yapay zekâ kulübünden alırken bonservisin bir kısmını kendi oyuncusuyla öder (FindDeal → ExchangePick) — bonservis harcanabilir tutarı aşıyorsa her zaman,
    ///     aşmıyorsa AiExchangePct olasılıkla dener; satıcı oyuncuya insan takasındaki değeri biçer (TransferAi.ExchangeCreditAt), iki oyuncu aynı gün geçer.
    ///   KİRALIK: ligi oynanan yapay zekâ kulübü (Borrows) dönem başına AiLoansSummer / AiLoansWinter oyuncu kiralar (LoanQuota; FindLoan) — kendisinden güçlü yapay zekâ kulübünün U21 kadrosundaki
    ///     genci ya da A takımında rotasyonun dışında kalan oyuncusu, sezon sonuna kadar, görüşmesiz ve parasız; kiralığı GameSession.AiLoansDaily kurar (Model.PlayerLoan — ay hesabı, söz ve geri çağırma kiralığın olağan kurallarıdır).
    /// Bütün kuralar dünya seed'i + kulüp + gün + oyuncudan çekilir: her bilgisayarda aynıdır.
    /// </summary>
    public static class AiClubs
    {
        public const int ItBudget = 9101, ItQuota = 9102, ItDay = 9103, ItSlot = 9104, ItSpend = 9105, ItNoise = 9106, ItRelax = 9107, ItRefuse = 9108, ItAsk = 9109, ItFloor = 9110, ItCeil = 9111, ItYears = 9112, ItWarn = 9113, ItSells = 9114, ItRival = 9115, ItRivalPick = 9116, ItLoanQuota = 9117, ItLoanDay = 9118, ItLoanSlot = 9119, ItLoanNoise = 9120, ItExchange = 9121;

        /// <summary>Kadro şablonunun (SquadFiller.Slots) her sınıfında ilk tercih sayısı: kaleci 1 · stoper 2 · sağ bek 1 · sol bek 1 · ön libero 1 · merkez orta saha 2 · on numara 1 · kanat 2 · forvet 1.</summary>
        private static readonly int[] First = { 1, 2, 1, 1, 1, 2, 1, 2, 1 };

        /// <summary>Kulüp alım yapar mı: ligi oynanan yapay zekâ kulübü (Premier League, Championship, arka plan ligi) ya da Avrupa kupalarından birinin kulübü.</summary>
        public static bool Trades(World w, Club c)
        {
            if (c == null || c.IsHuman) return false;
            if (c.InSuperLig || c.InChampionship || w.LeagueOf(c.Id) != null) return true;
            foreach (var e in w.EuroCompetitions) if (e.Has(c.Id)) return true;
            return false;
        }

        /// <summary>Yapay zekâ kadro tabanının (GameSession.AiSquadsDaily) kulübü mü: Premier League, Championship ve Avrupa kupası kulüpleri — tabanın altına düşünce ertesi gün tamamlanırlar.</summary>
        public static bool Floored(World w, Club c)
        {
            if (c == null || c.IsHuman) return false;
            if (c.InSuperLig || c.InChampionship) return true;
            foreach (var e in w.EuroCompetitions) if (e.Has(c.Id)) return true;
            return false;
        }

        /// <summary>Pazarın bugünkü durumu. Id: dönemin kimliği (kapanış yılı × 100 + ay); Closes: pazarın kapalı olduğu ilk gün; Summer: yaz dönemi (kapanışı Temmuz ve sonrası).</summary>
        public struct MarketState { public bool Open; public DateTime Closes; public int Id; public bool Summer; }

        public static MarketState Market(World w)
        {
            var none = new MarketState();
            if (w?.Calendar == null || w.Draft != null && !w.Draft.Resolved) return none;   // draft sürerken pazar yok
            var today = w.Calendar.Today.Date;
            var tw = w.Calendar.TransferWindow(today);
            DateTime? closes = null;
            if (tw.open) closes = tw.closes ?? today.AddDays(1);
            else if (GameConfig.Current.AiMarketFirstSummer && w.Calendar.Season == 1)
            {
                var end = new DateTime(w.Settings.SeasonStart.Year, 9, 1);   // kuruluş sezonu: yaz penceresinin olağan kapanışı
                if (today < end) closes = end;
            }
            if (closes == null) return none;
            return new MarketState { Open = true, Closes = closes.Value, Id = closes.Value.Year * 100 + closes.Value.Month, Summer = closes.Value.Month >= 7 };
        }

        /// <summary>Dönemin satış hakkı (kulüp + dönem başına kura): kulüp bir pazar döneminde yapay zekâ kulüplerine en çok bu kadar oyuncu satar.</summary>
        public static int SellQuota(World w, Club c, MarketState mk)
            => Math.Max(0, MoraleModel.Pick(mk.Summer ? GameConfig.Current.AiSellsSummer : GameConfig.Current.AiSellsWinter, MoraleModel.Salt(w.Settings.Seed, c.Id, mk.Id, ItSells)));

        /// <summary>Dönemin başladığı gün: yaz döneminde sezonun ilk günü, kış döneminde kapanış yılının 1 Ocak'ı.</summary>
        public static DateTime MarketStart(World w, MarketState mk) => mk.Summer ? w.SeasonStartDate : new DateTime(mk.Closes.Year, 1, 1);

        /// <summary>Dönemin alım hakkı (kulüp + dönem başına kura).</summary>
        public static int Quota(World w, Club c, MarketState mk)
            => Math.Max(0, MoraleModel.Pick(mk.Summer ? GameConfig.Current.AiBuysSummer : GameConfig.Current.AiBuysWinter, MoraleModel.Salt(w.Settings.Seed, c.Id, mk.Id, ItQuota)));

        /// <summary>Kulüp yapay zekâ kulüplerinden oyuncu kiralar mı: ligi oynanan yapay zekâ kulübü (LoanAi.Tracked — kiralık oyuncunun ayı gerçek maçlardan sayılır); havuz kulübü kiralamaz.</summary>
        public static bool Borrows(World w, Club c) => c != null && !c.IsHuman && !c.PoolOnly && LoanAi.Tracked(w, c);

        /// <summary>Dönemin kiralama hakkı (kulüp + dönem başına kura; AiLoansSummer / AiLoansWinter).</summary>
        public static int LoanQuota(World w, Club c, MarketState mk)
            => Math.Max(0, MoraleModel.Pick(mk.Summer ? GameConfig.Current.AiLoansSummer : GameConfig.Current.AiLoansWinter, MoraleModel.Salt(w.Settings.Seed, c.Id, mk.Id, ItLoanQuota)));

        private static long Round100k(double v) => (long)Math.Round(v / 100_000.0) * 100_000;

        /// <summary>Sezonun sanal bütçesini kurar: bütçesi bu sezon için kurulmamış her yapay zekâ kulübünde (yeni sezon, yeni oyun, eski kayıt). Dönüş: kurulan kulüp sayısı.</summary>
        public static int EnsureSeason(World w)
        {
            if (w?.Calendar == null || w.Draft != null && !w.Draft.Resolved) return 0;   // draft: kadrolar kurulmadı
            var cfg = GameConfig.Current; int season = w.Calendar.Season, n = 0;
            foreach (var c in w.Clubs)
            {
                if (c.IsHuman || c.AiBudgetSeason == season) continue;
                long value = 0; foreach (var p in w.PlayersOf(c)) value += p.Value;
                double pct = MoraleModel.PickD(cfg.AiBudgetPct, MoraleModel.Salt(w.Settings.Seed, c.Id, season, ItBudget), 15);
                long carry = c.AiBudgetSeason > 0 ? Round100k(Math.Max(0, c.AiBudget) * cfg.AiBudgetCarryPct / 100.0) : 0;
                c.AiBudget = Round100k(value * pct / 100.0) + carry;
                c.AiBudgetSeason = season; n++;
            }
            return n;
        }

        /// <summary>Bütçede ayrılmış tutar: kulübün insan kulüplerinin oyuncularına açık tekliflerinin tavanları (reddedilip geri dönecek teklif de), anlaşılmış ama tamamlanmamış alımlarının
        /// garanti bonservisi ve bekleyen yapay zekâ alımları (World.AiMoves).</summary>
        public static long Reserved(World w, Club c)
        {
            long r = 0;
            foreach (var b in w.Bids)
            {
                if (b.BuyerClubId != c.Id || !b.AiBuyer) continue;
                if (b.Open || b.Returning) r += b.Ceiling;
                else if (b.Status == BidStatus.Accepted) r += b.Agreed != null ? b.Agreed.Guaranteed : b.Ceiling;
            }
            foreach (var m in w.AiMoves) if (m.BuyerClubId == c.Id) r += m.Fee;
            return r;
        }

        /// <summary>Kullanılabilir bütçe (€): bütçe − ayrılmış tutar; eksi olmaz.</summary>
        public static long Available(World w, Club c) => c == null ? 0 : Math.Max(0, c.AiBudget - Reserved(w, c));

        /// <summary>Kulüp bu oyuncunun en düşük açılış teklifini karşılayabilir mi (insan kulübünün oyuncusu; açılış SaleOpenListed / SaleOpenUnlisted aralığının alt ucu).</summary>
        public static bool Affords(World w, Club buyer, Player p, bool listed)
        {
            var r = listed ? GameConfig.Current.SaleOpenListed : GameConfig.Current.SaleOpenUnlisted;
            double lo = r != null && r.Length > 0 ? r[0] : 60;
            return Available(w, buyer) >= p.Value * lo / 100.0;
        }

        /// <summary>OVR önbelleği (oturum boyunca yaşar; kayda ve ağa girmez): OVR niteliklerden her soruluşta yeniden hesaplanır ve pazar günde on binlerce kez sorar. Önbellek her soruluşta
        /// oyuncunun nitelik özeti (Attributes.Signature), mevkisi ve kişisel düzeltmesiyle doğrulanır — biri değiştiyse yeniden hesaplanır; dönen değer her zaman Player.Ovr'a eşittir.</summary>
        public sealed class OvrCache
        {
            private readonly Dictionary<int, (long sig, int ovr)> _d = new Dictionary<int, (long, int)>();
            public int Of(Player p)
            {
                long sig = unchecked(p.Attributes.Signature() * 31 + (int)p.Position * 1009 + p.OvrAdjust);
                if (_d.TryGetValue(p.Id, out var v) && v.sig == sig) return v.ovr;
                int o = p.Ovr; _d[p.Id] = (sig, o); return o;
            }
        }

        /// <summary>Aday: oyuncu ve o günkü OVR'ı; dizin kurulurken hesaplanan satış koşulları — Spare: kulübü onu verebilir (satış hakkı, kaleci ve kadro sayısı), First11: kulübünün ilk 11'inde
        /// (yalnız yeterince güçlü alıcıya verilir), SellerBest: kulübünün ilk 11 ortalaması. Kulübü o gün transfer yapan oyuncuda (Ctx.Dirty) koşullar taranırken yeniden hesaplanır.</summary>
        public struct Cand { public Player P; public int Ovr; public bool Spare, First11; public double SellerBest; }

        /// <summary>Bulunan alım: oyuncu, satan kulüp (serbest oyuncuda null), ödenecek bonservis (Fee). Takaslı alımda Exchange alıcının verdiği oyuncu, Credit satıcının ona biçtiği değer,
        /// Price satıcının istediği bedeldir (Fee = Price − Credit); takassız alımda Price = Fee.</summary>
        public sealed class Deal { public Player P; public Club Seller; public long Fee; public string Slot; public int Ovr; public Player Exchange; public long Credit, Price; }

        /// <summary>Günün pazar bağlamı: adayların mevkiye göre dizini (OVR bir kez hesaplanır), kulüplerin Best11'i ve alınamayan oyuncular. İlk alım denemesinde kurulur; o gün gerçekleşen
        /// her transferden sonra Moved ile güncellenir.</summary>
        public sealed class Ctx
        {
            public World W;
            public OvrCache Cache;
            public int OvrOf(Player p) => Cache != null ? Cache.Of(p) : p.Ovr;
            /// <summary>Adayların dizini: [mevki][OVR] → adaylar (alıcının OVR aralığı doğrudan okunur).</summary>
            public List<Cand>[][] ByPos;
            public readonly Dictionary<int, double> Best = new Dictionary<int, double>();
            /// <summary>Bugün alınamayan oyuncular: kiralığı anlaşılmış ya da süren, bir kulübe bağlanmış (insan kulübünü seçti ya da menajer transferi onayladı; satışı onaylandı), bekleyen yapay zekâ alımı olan ve bugün kulüp değiştiren.</summary>
            public readonly HashSet<int> Blocked = new HashSet<int>();
            /// <summary>Kulüplerin bu pazar döneminde yapay zekâ kulüplerine sattığı oyuncu sayısı (World.AiTransfers'tan; satış hakkı — AiClubs.SellQuota).</summary>
            public readonly Dictionary<int, int> Sold = new Dictionary<int, int>();
            public MarketState Mk; public DateTime SeasonStart;
            public int SoldBy(Club c) => Sold.TryGetValue(c.Id, out int n) ? n : 0;
            /// <summary>Bugün transfer yapan kulüpler: oyuncularının dizindeki satış koşulları eskidir, taranırken yeniden hesaplanır.</summary>
            public readonly HashSet<int> Dirty = new HashSet<int>();

            /// <summary>Kulübün en iyi 11 ortalaması (Club.Best11 ile aynı hesap; OVR önbellekten) — kulübün günlük özetinden.</summary>
            public double BestOf(Club c) => Best.TryGetValue(c.Id, out double v) ? v : Info(c).Best;

            /// <summary>Satan kulübün günlük özeti (aday taraması için ucuz ölçüler): A takımının OVR ve değer listeleri, kaleci sayısı, satış hakkı kaldı mı, kadro tabanı var mı.</summary>
            public sealed class ClubInfo { public Player[] Players; public int[] Ovr; public long[] Val; public int Count, Gk; public bool CanSell, Floored, Pool; public double Best; }
            private readonly Dictionary<int, ClubInfo> _info = new Dictionary<int, ClubInfo>();
            public ClubInfo Info(Club c)
            {
                if (_info.TryGetValue(c.Id, out var i)) return i;
                int n = c.PlayerIds.Count, k = 0, gk = 0, gkBest = -1;
                var ps = new Player[n]; var ov = new int[n]; var val = new long[n]; var outfield = new List<int>(n);
                foreach (int id in c.PlayerIds)
                {
                    var p = W.GetPlayer(id); if (p == null) continue;
                    int o = OvrOf(p); ps[k] = p; ov[k] = o; val[k] = p.Value; k++;
                    if (p.IsGoalkeeper) { gk++; if (o > gkBest) gkBest = o; } else outfield.Add(o);
                }
                if (k < n) { Array.Resize(ref ps, k); Array.Resize(ref ov, k); Array.Resize(ref val, k); }
                double best = 0;   // Club.Best11 ile aynı hesap: en iyi kaleci + en iyi 10 saha oyuncusu; eksikse 0
                if (gkBest >= 0 && outfield.Count >= 10) { outfield.Sort(); int sum = gkBest; for (int q = outfield.Count - 1; q >= outfield.Count - 10; q--) sum += outfield[q]; best = sum / 11.0; }
                if (c.PoolOnly && c.PoolBest11 > 0) best = c.PoolBest11;   // havuz kulübü: gücü verideki tam kadrosundan (Club.PoolBest11) — oyundaki kadrosu eksiktir
                Best[c.Id] = best;
                i = new ClubInfo { Players = ps, Ovr = ov, Val = val, Count = k, Gk = gk, CanSell = SoldBy(c) < SellQuota(W, c, Mk), Floored = Floored(W, c), Pool = c.PoolOnly, Best = best };
                return _info[c.Id] = i;
            }

            /// <summary>Oyuncunun satış koşulları (kuradan bağımsız). Spare: satan kulübün satış hakkı var; kaleciyse kulübün kalecisi AiSquadDonorKeepGk'den çok; kadro tabanı olmayan kulübün
            /// A takımı AiSquadDonorKeep'ten kalabalık (U21 kadrosundaki oyuncuda kadroya bakılmaz; havuz kulübünde de bakılmaz — oyundaki kadrosu eksiktir, gerçek kadrosu değil). First11: A takımındaki OVR sırası ile değer sırasının iyisi ≤ 11 (U21 oyuncusunda değer sırası) —
            /// Sim.TransferAi.StandingOf'un ölçüsü; böyle oyuncu yalnız ilk 11 ortalaması satanınkinden en az AiBuyStarterGap yüksek alıcıya verilir.</summary>
            public Cand Conditions(Cand cd, Club seller)
            {
                var i = Info(seller); var p = cd.P;
                return Conditions(cd, i, seller.PlayerIds.Contains(p.Id));
            }
            private static Cand Conditions(Cand cd, ClubInfo i, bool inSquad)
            {
                var c = GameConfig.Current; var p = cd.P;
                cd.Spare = i.CanSell && !(inSquad && !i.Pool && (p.IsGoalkeeper && i.Gk <= c.AiSquadDonorKeepGk || !i.Floored && i.Count <= c.AiSquadDonorKeep));
                int rank = 1, vrank = 1;
                foreach (int o in i.Ovr) if (o > cd.Ovr) rank++;
                foreach (long v in i.Val) if (v > p.Value) vrank++;
                cd.First11 = (inSquad ? Math.Min(rank, vrank) : vrank) <= 11; cd.SellerBest = i.Best;
                return cd;
            }

            public static Ctx Build(World w, MarketState mk, OvrCache cache = null)
            {
                var x = new Ctx { W = w, Mk = mk, SeasonStart = w.SeasonStartDate, Cache = cache }; var cfg = GameConfig.Current;
                var from = MarketStart(w, mk);
                foreach (var t in w.AiTransfers) if (t.FromClubId != 0 && t.Date.Date >= from) x.Sold[t.FromClubId] = (x.Sold.TryGetValue(t.FromClubId, out int sn) ? sn : 0) + 1;
                foreach (var l in w.Loans) if (l.Live) x.Blocked.Add(l.PlayerId);
                foreach (var d in w.Deals) if (d.Status == DealStatus.Agreed && (d.Sale ? d.CompletesOn.HasValue : d.Bound)) x.Blocked.Add(d.PlayerId);
                foreach (var m in w.AiMoves) x.Blocked.Add(m.PlayerId);
                int n = Enum.GetValues(typeof(Position)).Length;
                x.ByPos = new List<Cand>[n][];
                for (int i = 0; i < n; i++) { x.ByPos[i] = new List<Cand>[100]; for (int o = 0; o < 100; o++) x.ByPos[i][o] = new List<Cand>(); }
                bool Eligible(Player p) => !p.Retiring && p.Age <= cfg.AiBuyMaxAge && !x.Blocked.Contains(p.Id);
                // Kulüpler (id sırasıyla): kulübün özeti ve oyuncularının satış koşulları tek geçişte — OVR oyuncu başına bir kez okunur
                foreach (var c in w.Clubs)
                {
                    if (c.IsHuman) continue;   // insan kulübünün oyuncusu: teklifle alınır (Sim.SaleAi)
                    var info = x.Info(c);
                    for (int k = 0; k < info.Count; k++)   // A takımı (OVR özetten)
                    {
                        var p = info.Players[k]; if (!Eligible(p) || p.JoinedOn.HasValue && p.JoinedOn.Value.Date >= x.SeasonStart) continue;   // bu sezon gelen oyuncu satılmaz
                        var cd = Conditions(new Cand { P = p, Ovr = info.Ovr[k] }, info, true);
                        x.ByPos[(int)p.Position][cd.Ovr].Add(cd);
                    }
                    foreach (int id in c.YouthPlayerIds)   // U21 kadrosu
                    {
                        var p = w.GetPlayer(id); if (p == null || !Eligible(p) || p.JoinedOn.HasValue && p.JoinedOn.Value.Date >= x.SeasonStart) continue;
                        var cd = Conditions(new Cand { P = p, Ovr = x.OvrOf(p) }, info, false);
                        x.ByPos[(int)p.Position][cd.Ovr].Add(cd);
                    }
                }
                foreach (var p in w.Players)   // serbest oyuncular
                    if (!p.ClubId.HasValue && Eligible(p)) { var cd = new Cand { P = p, Ovr = x.OvrOf(p), Spare = true }; x.ByPos[(int)p.Position][cd.Ovr].Add(cd); }
                return x;
            }

            /// <summary>Transfer gerçekleşti: oyuncu bugün yeniden alınmaz; iki kulübün Best11'i ve özeti yeniden hesaplanır, oyuncularının satış koşulları taranırken yenilenir (Dirty).</summary>
            public void Moved(Player p, Club seller, Club buyer)
            {
                Blocked.Add(p.Id);
                if (seller != null) { Sold[seller.Id] = SoldBy(seller) + 1; Best.Remove(seller.Id); _info.Remove(seller.Id); Dirty.Add(seller.Id); }
                Best.Remove(buyer.Id); _info.Remove(buyer.Id); Dirty.Add(buyer.Id);   // özet sıradaki soruluşta yeniden kurulur (Info)
            }

            /// <summary>Kiralık gerçekleşti: oyuncu bugün alınmaz ve yeniden kiralanmaz; iki kulübün özeti yeniden kurulur. Satış hakkından düşmez.</summary>
            public void Loaned(Player p, Club from, Club to)
            {
                Blocked.Add(p.Id);
                Best.Remove(from.Id); _info.Remove(from.Id); Dirty.Add(from.Id);
                Best.Remove(to.Id); _info.Remove(to.Id); Dirty.Add(to.Id);
            }
        }

        private static double U(double[] r, long salt, double fallback) => MoraleModel.PickD(r, salt, fallback);

        /// <summary>Satan yapay zekâ kulübünün kararı (Sim.TransferAi'nin kuralları, görüşmesiz): ilk 11 oyuncusu (vazgeçilmez / ilk 11) yalnız ilk 11 ortalaması satanınkinden en az AiBuyStarterGap
        /// yüksek kulübe verilir; sonra oyuncunun kulüpteki yerine göre ret olasılığı (alıcı satandan güçlüyse küçülür) ve fiyat —
        /// değer × TransferAsk* (yerin aralığı) × TransferAskFloor (pazarlığın varacağı taban). Dönüş: bonservis (€); −1 = satmıyor. why: günlük için kısa açıklama.</summary>
        public static long SellerPrice(World w, Club seller, Player p, double buyerBest, double sellerBest, long salt, out string why, Func<Player, int> ovrOf = null)
        {
            var c = GameConfig.Current; why = null;
            bool relaxed = MoraleModel.Unit(MoraleModel.Salt(salt, ItRelax)) * 100.0 < c.TransferKeyRelaxPct;
            var st = TransferAi.StandingOf(w, seller, p, out _, relaxed, ovrOf);
            if ((st == SquadStanding.Indispensable || st == SquadStanding.Starter) && buyerBest - sellerBest < c.AiBuyStarterGap) { why = "ilk 11 oyuncusunu dengi ya da zayıf kulübe vermez"; return -1; }
            double[] range = st == SquadStanding.NewSigning ? c.TransferRefuseNew : st == SquadStanding.Indispensable ? c.TransferRefuseKey : st == SquadStanding.Starter ? c.TransferRefuseStarter : st == SquadStanding.Rotation ? c.TransferRefuseRotation : null;
            if (range != null)
            {
                double pct = U(range, MoraleModel.Salt(salt, ItRefuse), 0);
                if (st != SquadStanding.NewSigning && c.TransferRefuseGapCut > 0) { double gap = buyerBest - sellerBest; if (gap > 0) pct *= 1 - Math.Min(1.0, gap * c.TransferRefuseGapCut / 100.0); }
                if (MoraleModel.Unit(MoraleModel.Salt(salt, ItRefuse, 99)) * 100.0 < pct) { why = "satmıyor (" + TransferAi.StandingLabel(st) + ")"; return -1; }
            }
            double[] ask = st == SquadStanding.Surplus ? c.TransferAskSurplus : st == SquadStanding.Rotation ? c.TransferAskRotation : st == SquadStanding.Starter ? c.TransferAskStarter : c.TransferAskKey;
            double k = U(ask, MoraleModel.Salt(salt, ItAsk), 1.0) * U(c.TransferAskFloor, MoraleModel.Salt(salt, ItFloor), 0.9);
            long fee = Money.RoundFee((long)Math.Round(p.Value * k));
            if (p.TransferListed && p.AskingPrice > 0) fee = Math.Min(fee, p.AskingPrice);
            return fee;
        }

        /// <summary>
        /// Kulübün bugünkü alımı (yoksa null; log: günlük satırı). freeOnly: adaylar yalnız serbest oyuncular (ligi oynanmayan kulüp önce serbest oyuncu arar — GameSession.AiClubsDaily). decisionDay: oyuncuyla bir insan menajerin işi sürüyorsa oyuncunun karar günü (sürmüyorsa null) — dönemin kalanına sığmıyorsa o adaya gidilmez.
        ///   1) Mevki sınıfı kurayla (SlotNeed): sınıfta eksik varsa ağırlık = AiNeedBase + eksik × AiNeedDepth + (ilk 11 ortalaması − sınıfın ilk tercihlerinin ortalaması; eksi değilse);
        ///      sınıf doluysa yalnız son terim — ilk tercihleri ilk 11 ortalamasından zayıf olmayan dolu sınıf kuraya girmez.
        ///   2) Alt sınır (SlotNeed): her durumda en az yedek seviyesi; sınıf doluysa (planın hedef sayısı) ayrıca hedef sıradaki son oyuncu + AiBuyMinGain — gelen oyuncu kadroyu güçlendirir.
        ///      Üst sınır: ilk 11 ortalaması + AiBuyFitHigh. Kuradan bağımsız koşulları tutmayan aday listeye girmez (Ctx.Conditions: satış hakkı, kadro, ilk 11 koruması).
        ///   3) Harcanabilir tutar: kullanılabilir bütçe × AiBuySpendPct (kura).
        ///   4) Adaylar puan sırasıyla (en çok AiBuyTries): satan kulüp satıyor mu (SellerPrice), bonservis harcanabilir tutarı ve kulübün tavanını (değer × SaleCeiling*) aşmıyor mu,
        ///      oyuncu gelmeye razı mı (ClubAppeal.Willing).
        /// </summary>
        public static Deal FindDeal(Ctx x, Club buyer, MarketState mk, Func<Player, DateTime?> decisionDay, out string log, bool freeOnly = false)
        {
            var w = x.W; var c = GameConfig.Current; int day = w.Calendar.DayIndex; long seed = MoraleModel.Salt(w.Settings.Seed, buyer.Id, day, ItSlot);
            var bi = x.Info(buyer); var squad = new List<Cand>(bi.Count); for (int k = 0; k < bi.Count; k++) squad.Add(new Cand { P = bi.Players[k], Ovr = bi.Ovr[k] });
            if (squad.Count == 0) { log = "kadro boş"; return null; }
            double best = bi.Best; if (best <= 0) best = squad.Average(q => (double)q.Ovr);
            double depth;   // yedek seviyesi (SquadFiller.DepthLevel ile aynı hesap: OVR sırasında 12.–22. oyuncuların ortalaması; kadro küçükse ortalama − 2)
            { var so = squad.Select(q => q.Ovr).OrderByDescending(o => o).ToList(); var d = so.Skip(11).Take(11).ToList(); depth = d.Count >= 3 ? d.Average() : so.Average() - 2; }
            var plan = new CoverPlan(x.W, buyer, bi);
            var slots = SquadFiller.Slots;

            // 1) mevki sınıfı
            var weights = new double[slots.Length]; var lows = new double[slots.Length]; double total = 0;
            for (int i = 0; i < slots.Length; i++)
            {
                if (plan.Targets[i] == 0) continue;
                SlotNeed(plan.Ratings[i], plan.Starters[i], plan.Targets[i], best, depth, out weights[i], out lows[i]);
                total += weights[i];
            }
            if (total <= 0) { log = "ihtiyaç yok"; return null; }
            double pick = MoraleModel.Unit(seed) * total; int si = 0;
            for (; si < slots.Length - 1; si++) { pick -= weights[si]; if (pick < 0) break; }
            var slot = slots[si]; double low = lows[si] - (freeOnly ? Math.Max(0, c.AiPoolFreeSlack) : 0), high = best + c.AiBuyFitHigh;   // serbest oyuncu aramasında alt sınır gevşer

            // 3) harcanabilir tutar
            long avail = Available(w, buyer);
            long cap = (long)Math.Round(avail * U(c.AiBuySpendPct, MoraleModel.Salt(seed, ItSpend), 100) / 100.0);
            double minK = Lo(c.TransferAskSurplus, 0.68) * Lo(c.TransferAskFloor, 0.85);   // en ucuz satışın çarpanı: bundan pahalıya gelemeyecek oyuncu baştan elenir

            // 2) + 4) adaylar
            int seen = 0, keep = Math.Max(1, c.AiBuyTries); var top = new List<(Cand cd, double score)>(keep + 1);   // puanı en yüksek AiBuyTries aday (eşitlikte küçük oyuncu id'si)
            int hi = Math.Min(99, (int)Math.Floor(high)), lo = Math.Max(0, (int)Math.Ceiling(low));
            foreach (var bucket in x.ByPos)
                for (int o = hi; o >= lo; o--)
                    foreach (var cd0 in bucket[o])
                    {
                        var cd = cd0; var p = cd.P;
                        if (!CoverPlan.Covers(p, si, plan.Tactical)) continue;
                        if (freeOnly && p.ClubId.HasValue) continue;   // yalnız serbest oyuncular (ligi oynanmayan kulübün ilk araması)
                        if (p.ClubId.HasValue)
                        {
                            int cid = p.ClubId.Value;
                            if (cid == buyer.Id || p.Value * minK > cap) continue;
                            if (x.Dirty.Contains(cid)) cd = x.Conditions(cd, w.GetClub(cid));
                            if (!cd.Spare || cd.First11 && best - cd.SellerBest < c.AiBuyStarterGap) continue;
                        }
                        if (x.Blocked.Contains(p.Id)) continue;
                        double pot = ObservedPotential(w, buyer, p, cd.Ovr);
                        double noise = (MoraleModel.Unit(MoraleModel.Salt(seed, ItNoise, p.Id)) * 2 - 1) * c.AiBuyNoise;
                        double score = cd.Ovr + (pot - cd.Ovr) * Development.AgeFactor(p) * c.AiBuyPotentialWeight - Math.Max(0, p.Age - c.AiBuyAgeFrom) * c.AiBuyAgePenalty + noise + RolePreference(buyer, p);   // potansiyel, gelişimin yaş çarpanı kadar sayılır
                        seen++;
                        if (top.Count == keep && !Better(score, p.Id, top[keep - 1])) continue;
                        int at = top.Count; while (at > 0 && Better(score, p.Id, top[at - 1])) at--;
                        top.Insert(at, (cd, score)); if (top.Count > keep) top.RemoveAt(keep);
                    }
            int tries = 0, refused = 0, dear = 0, unwilling = 0, late = 0;
            foreach (var (cd, _) in top)
            {
                tries++;
                var p = cd.P; var seller = p.ClubId.HasValue ? w.GetClub(p.ClubId.Value) : null; long fee = 0;
                long salt = MoraleModel.Salt(seed, p.Id, seller?.Id ?? 0);
                var due = decisionDay?.Invoke(p);
                Player ex = null; long credit = 0, price = 0;
                if (seller != null)
                {
                    fee = SellerPrice(w, seller, p, best, x.BestOf(seller), salt, out _, x.OvrOf);
                    if (fee < 0) { refused++; continue; }
                    double ceil = p.Value * U(p.TransferListed ? c.SaleCeilingListed : c.SaleCeilingUnlisted, MoraleModel.Salt(salt, ItCeil), 120) / 100.0;
                    if (fee > ceil) { dear++; continue; }
                    // TAKAS: bonservis harcanabilir tutarı aşıyorsa her zaman, aşmıyorsa AiExchangePct olasılıkla alıcı kendi oyuncusunu verir (insan menajerin işi süren oyuncuda takas yok)
                    price = fee;
                    if (!due.HasValue && c.AiExchangePct > 0 && (fee > cap || MoraleModel.Unit(MoraleModel.Salt(salt, ItExchange)) * 100.0 < c.AiExchangePct))
                        ex = ExchangePick(x, buyer, seller, p, fee, decisionDay, out credit);
                    if (fee - credit > cap) { dear++; continue; }
                    fee -= credit;
                }
                if (due.HasValue && due.Value.Date >= mk.Closes) { late++; continue; }   // karar günü döneme sığmıyor
                if (!ClubAppeal.Willing(w, p, buyer)) { unwilling++; continue; }
                log = $"{slot.slot} (ağırlık {weights[si]:0.0} / {total:0.0}; OVR {low:0}–{high:0}; harcanabilir {Money.Format(cap)} / {Money.Format(avail)}); aday {seen}, denenen {tries}";
                log += "; " + ExplainFit(x, buyer, plan, si, p, cd.Ovr);
                if (ex != null) log += $"; TAKAS {ex.Name} ({ex.Position} {x.OvrOf(ex)}, {ex.Age}; değer {Money.Format(ex.Value)}, sayılan {Money.Format(credit)}) — istenen {Money.Format(price)}, nakit {Money.Format(fee)}";
                return new Deal { P = p, Seller = seller, Fee = fee, Slot = slot.slot, Ovr = cd.Ovr, Exchange = ex, Credit = credit, Price = price };
            }
            log = $"{slot.slot} (OVR {low:0}–{high:0}; harcanabilir {Money.Format(cap)} / {Money.Format(avail)}): alım yok — aday {seen}, satmayan {refused}, pahalı {dear}, gelmeyen {unwilling}{(late > 0 ? $", süresi yetmeyen {late}" : "")}";
            return null;
        }

        // A small tie-break within the existing position, budget and availability filters.
        // No effect on market value, fee negotiations or the willingness to sell.
        internal static double RolePreference(Club buyer, Player player)
        {
            if (buyer == null || buyer.IsHuman || player == null) return 0;
            var t = buyer.Tactic;
            if (t.Lineup == null) return 0;
            double best = -1;
            foreach (int i in t.Roles.Selected())
            {
                var slot = Lineup.Pitch[i];
                bool fits = slot.Prefs[0] == player.Position ||
                    (slot.Row == 0 && player.Position == Position.CF) ||
                    (slot.Row == 1 || slot.Row == 2) && (slot.Col == 0 || slot.Col == 4) && slot.Prefs[1] == player.Position;
                if (!fits || !t.Lineup.PlayerAt(slot.Code).HasValue) continue;
                best = Math.Max(best, RolePlan.Fit(player, t.Roles[i]));
            }
            return best < 0 ? 0 : Math.Max(-1.5, Math.Min(1.5, (best - 12) * 0.25));
        }

        // Bir oyuncu en fazla bir kadro yerini doldurur. Önce ilk 11, ardından
        // rotasyon. Alternatif diziliş aynı anda ikinci bir ilk 11 gerektirmez.
        internal sealed class CoverPlan
        {
            internal readonly int[] Starters, Targets, Minutes;
            internal readonly List<int>[] Ratings;
            internal readonly Dictionary<int, int> Assigned = new Dictionary<int, int>();
            internal readonly bool Tactical;
            private readonly int maxMinutes;
            internal CoverPlan(World w, Club club, Ctx.ClubInfo info)
            {
                var slots = SquadFiller.Slots;
                int n = slots.Length;
                Starters = new int[n]; Targets = new int[n]; Minutes = new int[n];
                Ratings = Enumerable.Range(0, n).Select(_ => new List<int>()).ToArray();
                int[] Shape(Tactic t)
                {
                    var codes = t?.Lineup?.ShapeCodes.Distinct().ToArray();
                    if (codes == null || codes.Length != 11 || !codes.Contains("GK")) return null;
                    var counts = new int[n];
                    foreach (var code in codes)
                    {
                        var slot = Lineup.Slot(code);
                        if (slot == null) return null;
                        int group = Array.FindIndex(slots, s => s.positions.Contains(slot.Prefs[0]));
                        if (group < 0) return null;
                        counts[group]++;
                    }
                    return counts;
                }
                var main = Shape(club.Tactic);
                Tactical = main != null;
                var today = w.Calendar.Today.Date;
                int matches = w.MatchesOf(club.Id).Count(m => !m.Played && m.Date.Date >= today && m.Date.Date < today.AddDays(28));
                maxMinutes = matches * 90;
                if (!Tactical)
                {
                    for (int i = 0; i < n; i++)
                    {
                        Starters[i] = First[i]; Targets[i] = slots[i].target;
                        Minutes[i] = First[i] * maxMinutes;
                    }
                }
                else
                {
                    var alternate = club.Tactics.Where(t => t != club.Tactic).Select(Shape)
                        .FirstOrDefault(a => a != null && !a.SequenceEqual(main)) ?? main;
                    // Önümüzdeki dört haftanın toplam dakika ihtiyacı. Ana plan iki
                    // maç, alternatif bir maç ağırlığında. En yoğun hatlara derinlik ekle.
                    for (int i = 0; i < n; i++)
                    {
                        Starters[i] = main[i];
                        Targets[i] = main[i] + alternate[i];
                        Minutes[i] = matches * 30 * (2 * main[i] + alternate[i]);
                    }
                    Targets[0] = slots[0].target;
                    int depth = slots.Sum(s => s.target) - Targets.Sum();
                    foreach (int i in Enumerable.Range(1, n - 1).Where(i => Targets[i] > 0)
                        .OrderByDescending(i => 2 * main[i] + alternate[i]).ThenBy(i => i).Take(depth))
                        Targets[i]++;
                }

                // Önce tek mevkili oyuncular. Çok yönlü oyuncu yalnız en çok
                // açık kalan uygun gruba yazılır. Ana mevki ve OVR eşitlikleri kararlıdır.
                var players = Enumerable.Range(0, info.Count).Where(k => !info.Players[k].Retiring)
                    .Select(k => (k, groups: Enumerable.Range(0, n).Where(i => Targets[i] > 0 &&
                        Covers(info.Players[k], i, Tactical)).ToArray()))
                    .OrderBy(q => q.groups.Length).ThenByDescending(q => info.Ovr[q.k]).ThenBy(q => info.Players[q.k].Id).ToArray();
                foreach (var q in players)
                {
                    if (q.groups.Length == 0) continue;
                    var p = info.Players[q.k];
                    int g = q.groups.OrderByDescending(i => Starters[i] > Ratings[i].Count)
                        .ThenByDescending(i => (Targets[i] - Ratings[i].Count) / (double)Targets[i])
                        .ThenByDescending(i => slots[i].positions.Contains(p.Position))
                        .ThenByDescending(i => Minutes[i]).ThenBy(i => i).First();
                    Assigned[p.Id] = g;
                    Ratings[g].Add(info.Ovr[q.k]);
                }
                foreach (var group in Ratings) group.Sort((a,b) => b.CompareTo(a));
            }

            internal static bool Covers(Player p, int group, bool flexible)
            {
                foreach (var pos in SquadFiller.Slots[group].positions)
                    if (p.Position == pos || flexible && !p.IsGoalkeeper && pos != Position.GK && p.PosRating(pos) >= Rating.PositionFit.AccomplishedMin) return true;
                return false;
            }

            internal int ExpectedMinutes(int group, int rating)
            {
                int rank = 1 + Ratings[group].Count(o => o > rating);
                return Math.Min(maxMinutes, Minutes[group] / Math.Max(Starters[group], rank));
            }
        }

        // İki ayrı on bir kur. Bir A takım oyuncusu iki farklı yerin yedeği sayılamaz.
        // Her terfi en zayıf karşılığı değiştirir. Aynı yerde üçüncü bir adaya boş yer açılmaz.
        internal static List<Player> AcademyPromotions(World w, Club club, List<Player> candidates)
        {
            var promoted = new List<Player>();
            int room = GameConfig.Current.AiSquadMax - club.PlayerIds.Count;
            if (room <= 0 || candidates.Count == 0 || club.IsHuman || club.PoolOnly) return promoted;

            var tactic = club.Tactic;
            var codes = tactic.Lineup?.ShapeCodes.Distinct().ToArray();
            if (codes == null || codes.Length != 11 || !codes.Contains("GK") || codes.Any(code => Lineup.Slot(code) == null))
                codes = Lineup.FormationSlots(null);
            var seniors = w.PlayersOf(club).Where(p => !p.Retiring && w.Leaving(p) == null).ToList();
            double depth = SquadFiller.DepthLevel(seniors);
            double Score(Player p, PitchSlot slot)
            {
                int role = tactic.Roles.At(slot.Code);
                double fit = role == 0 ? 0 : Math.Max(-1.5, Math.Min(1.5, (RolePlan.Fit(p, role) - 12) * 0.25));
                return Rating.PositionFit.BestAtSlot(p, slot).ovr + fit;
            }
            bool Familiar(Player p, PitchSlot slot) =>
                p != null && Rating.PositionFit.FamiliarityAtSlot(p, slot) <= Rating.Familiarity.Accomplished;

            var places = new List<(PitchSlot slot, double level)>();
            for (int pass = 0; pass < 2; pass++)
            {
                var xi = Rating.BestXi.Solve(seniors, null, Score, false, codes);
                foreach (var pick in xi.Picks)
                {
                    // Boş veya zorunluluktan yabancı mevkide oynanan yerde takımın rotasyon düzeyini ara.
                    var p = pick.Player;
                    places.Add((pick.PitchSlot, Familiar(p, pick.PitchSlot) ? Score(p, pick.PitchSlot) : depth));
                    if (p != null) seniors.Remove(p);
                }
            }
            var upgrades = candidates.SelectMany(p => places.Select((place, i) => (p, i, place))
                    .Where(x => Familiar(p, x.place.slot))
                    .Select(x => (p, x.i, score: Score(p, x.place.slot), x.place.level)))
                .Where(x => x.score > x.level)
                .OrderByDescending(x => x.score - x.level).ThenByDescending(x => x.score)
                .ThenBy(x => x.p.Id).ThenBy(x => x.i);
            var filled = new HashSet<int>();
            foreach (var x in upgrades)
            {
                if (promoted.Contains(x.p) || !filled.Add(x.i)) continue;
                promoted.Add(x.p);
                if (promoted.Count == room) break;
            }
            return promoted;
        }

        private static CoverPlan CurrentPlan(World w, Club club)
        {
            var ctx = new Ctx { W = w, Mk = Market(w) };
            return new CoverPlan(w, club, ctx.Info(club));
        }

        /// <summary>Kadro planındaki eksikler. İkinci sayı ilk 11 dahil tüm hedef kadroyu kapsar.</summary>
        public static (bool tactical, int missingStarters, int missingTotal) Coverage(World w, Club club)
        {
            var plan = CurrentPlan(w, club);
            int Missing(int[] required) => required.Select((n, i) => Math.Max(0, n - plan.Ratings[i].Count)).Sum();
            return (plan.Tactical, Missing(plan.Starters), Missing(plan.Targets));
        }

        // Kulüp ve oyuncu başına aynı gözlem. Gün içinde yeniden arama yapmak
        // daha isabetli yeni bir tahmin üretmez. Kulüp izleme kalitesi Knowledge ile aynı ölçekte.
        internal static int ObservedPotential(World w, Club club, Player p, int ovr)
        {
            int pa = Math.Max(ovr, p.Potential ?? ovr);
            long key = MoraleModel.Salt(w.Settings.Seed, club.Id, p.Id, ScoutJobs.ItJudge + (int)StaffAttr.JudgingPotential);
            if (MoraleModel.Unit(key) * 100 < Knowledge.CorrectPct(club.ScoutLevel)) return pa;
            int spread = Math.Max(1, GameConfig.Current.ScoutSearchJudgeDev);
            int dev = Math.Min(spread, 1 + (int)(MoraleModel.Unit(MoraleModel.Salt(key, 1)) * spread));
            return Math.Max(ovr, Math.Min(99, pa + (MoraleModel.Unit(MoraleModel.Salt(key, 2)) < 0.5 ? -dev : dev)));
        }

        private static string ExplainFit(Ctx x, Club buyer, CoverPlan plan, int group, Player p, int ovr)
        {
            return $"açık {Math.Max(0, plan.Targets[group] - plan.Ratings[group].Count)}, yaş {p.Age}, " +
                $"beklenen dakika {plan.ExpectedMinutes(group, ovr)}/{plan.Minutes[group]}, rol {RolePreference(buyer,p):0.00}, " +
                $"potansiyel tahmini {ObservedPotential(x.W,buyer,p,ovr)}, plan {(plan.Tactical ? "taktik" : "şablon")}";
        }

        private static bool Better(double score, int id, (Cand cd, double score) other) => score > other.score || score == other.score && id < other.cd.P.Id;

        /// <summary>MEVKİ SINIFININ ALIM ÖLÇÜLERİ — GEREKSİZ ALIM YOK (karar; FindDeal ve Fits aynı kuralı kullanır). ovrs: kulübün o sınıftaki oyuncularının OVR'ları, büyükten küçüğe;
        /// first: sınıfın ilk tercih sayısı (First); target: planın hedef sayısı; best: ilk 11 ortalaması; depth: yedek seviyesi.
        ///   need — pazara çıkma ağırlığı. Sınıfta EKSİK varsa AiNeedBase + eksik × AiNeedDepth + (ilk 11 ortalaması − ilk tercihlerin ortalaması; eksi değilse). SINIF DOLUYSA yalnız son terim:
        ///          ilk tercihleri ilk 11 ortalamasından zayıf değilse 0 — kulüp dolu mevki için pazara çıkmaz.
        ///   low  — gelenin en düşük OVR'ı. Her durumda en az kulübün YEDEK SEVİYESİ; sınıf doluysa ayrıca hedef sıradaki son oyuncudan AiBuyMinGain yüksek (sınıfın en zayıfından değil:
        ///          fazla dolu sınıftaki genç ya da üçüncü kaleci çıtayı düşürmez).</summary>
        private static void SlotNeed(List<int> ovrs, int first, int target, double best, double depth, out double need, out double low)
        {
            var c = GameConfig.Current; first = Math.Max(1, first); int deficit = Math.Max(0, target - ovrs.Count);
            double sum = 0; for (int k = 0; k < first; k++) sum += k < ovrs.Count ? ovrs[k] : depth - 5;   // ilk tercihi olmayan yer: yedek seviyesinin altı sayılır
            double gap = Math.Max(0, best - sum / first);
            need = deficit > 0 ? Math.Max(0, c.AiNeedBase) + deficit * Math.Max(0, c.AiNeedDepth) + gap : gap;
            low = deficit > 0 || target <= 0 || ovrs.Count == 0 ? depth : Math.Max(depth, ovrs[target - 1] + c.AiBuyMinGain);
        }

        /// <summary>
        /// TAKAS — yapay zekâ kulüpleri arasında (karar; tasarım §9 "Yapay zekâ kulüplerinin pazarı", Takas satırı): alıcının bonservise karşılık vereceği oyuncusu ve satıcının ona biçtiği değer
        /// (credit, €); yoksa null. Aday alıcının A takımındadır ve
        ///   · alıcının rotasyon ya da fazlalık oyuncusudur (TransferAi.StandingOf), bu sezon gelmemiştir, futbolu bırakmıyordur, yaşı AiBuyMaxAge'i aşmaz, kiralığı / transferi kesinleşmemiştir (Ctx.Blocked),
        ///     bir insan menajerin onunla işi yoktur (decisionDay); alıcının satış hakkı kalmıştır; kaleci yalnız kaleci karşılığında verilir;
        ///   · değeri bonservisin SaleExchangeShare payları arasındadır (insan kulübüne gelen takaslı teklifle aynı aralık);
        ///   · satıcı onu ister: A takımındaki yeri (OVR sırası ile değer sırasının iyisi) ilk 11 ya da rotasyon — biçilen değer piyasa değerinin ExchangeCreditPct yüzdesi (TransferAi.ExchangeCreditAt);
        ///   · alıcıya maliyeti (ExchangeOwnCostPct — TransferAi.ExchangeCostAt) biçilen değeri aşmaz;
        ///   · satan kulübe gitmeye razıdır (ClubAppeal.Willing).
        /// Biçilen değeri en yüksek aday seçilir (eşitlikte küçük oyuncu kimliği). Havuz kulübü takas oyuncusu almaz.
        /// </summary>
        public static Player ExchangePick(Ctx x, Club buyer, Club seller, Player target, long fee, Func<Player, DateTime?> decisionDay, out long credit)
        {
            credit = 0; var w = x.W; var c = GameConfig.Current;
            if (buyer == null || seller == null || target == null || fee <= 0 || seller.PoolOnly || seller.IsHuman) return null;
            var bi = x.Info(buyer); var si = x.Info(seller);
            if (!bi.CanSell) return null;
            var share = c.SaleExchangeShare;
            double lo = fee * (share != null && share.Length > 0 ? share[0] : 0.15), hi = fee * (share != null && share.Length > 1 ? share[1] : 0.60);
            var list = new List<(Player y, long cr)>();
            for (int k = 0; k < bi.Count; k++)
            {
                var y = bi.Players[k];
                if (y.Value < lo || y.Value > hi || y.Retiring || y.Age > c.AiBuyMaxAge || x.Blocked.Contains(y.Id)) continue;
                if (y.IsGoalkeeper && !target.IsGoalkeeper) continue;
                if (y.JoinedOn.HasValue && y.JoinedOn.Value.Date >= x.SeasonStart) continue;
                int oy = bi.Ovr[k], ovr = 1, val = 1;
                for (int q = 0; q < si.Count; q++) { if (si.Ovr[q] > oy) ovr++; if (si.Val[q] > y.Value) val++; }
                long cr = TransferAi.ExchangeCreditAt(y.Value, Math.Min(ovr, val)); if (cr <= 0) continue;   // satıcı onu istemiyor
                var st = TransferAi.StandingOf(w, buyer, y, out _, false, x.OvrOf);
                if (st < SquadStanding.Rotation || TransferAi.ExchangeCostAt(y.Value, st) > cr) continue;
                if (decisionDay != null && decisionDay(y).HasValue) continue;
                list.Add((y, cr));
            }
            foreach (var (y, cr) in list.OrderByDescending(e => e.cr).ThenBy(e => e.y.Id))
            {
                if (!ClubAppeal.Willing(w, y, seller)) continue;
                credit = Math.Min(cr, fee);
                return y;
            }
            return null;
        }

        private static double Lo(double[] r, double fallback) => r != null && r.Length > 0 ? r[0] : fallback;

        /// <summary>Bulunan kiralık: oyuncu, veren kulüp, oyuncunun OVR'ı ve kiralayan kulübe uyumu (OVR − ilk 11 ortalaması).</summary>
        public sealed class LoanPick { public Player P; public Club From; public int Ovr; public double Fit; public string Slot; }

        /// <summary>
        /// Kulübün bugünkü kiralığı (yoksa null; log: günlük satırı) — yapay zekâ kulüpleri arasında, görüşmesiz (GameSession.AiLoansDaily).
        ///   1) Mevki sınıfı alımdaki ihtiyaç kurasıyla (FindDeal'in ağırlıkları; kendi tohumuyla).
        ///   2) OVR aralığı: alt sınır sınıfın ilk tercihlerinin en zayıfı + AiBuyMinGain (gelen oyuncu oynayacak; ilk tercihi eksik sınıfta yedek seviyesi), üst sınır ilk 11 ortalaması + AiBuyFitHigh
        ///      (alımdaki sınır: oyuncu kendi düzeyine yakın kulübe gider).
        ///   3) Aday: başka yapay zekâ kulübünün (havuz kulübü değil; ilk 11 ortalaması kiralayanınkinden en az LoanLowerGap yüksek; kiralıktaki oyuncusu AiLoanMaxOut'tan az) kiralığa verebileceği oyuncusu —
        ///      U21 kadrosundaki genç (U21MaxAge ve altı) ya da A takımında rotasyonun dışında kalan oyuncu (OVR sırasıyla TransferRotationRank. sıradan sonra; rotasyondaki genç de verilmez). A takımından giden
        ///      oyuncu veren kulübü kadro tabanının altına düşürmez (tabanı olan kulüpte AiSquadMin / AiSquadMinGk, olmayanda AiSquadDonorKeep / AiSquadDonorKeepGk). Kulübüne son TransferNewDays günde
        ///      gelmiş oyuncu ve bir insan menajerin peşinde olduğu oyuncu (chased) verilmez; dizin futbolu bırakacak, yaşı AiBuyMaxAge'i aşan, kiralığı / transferi kesinleşmiş oyuncuyu zaten taşımaz.
        ///   4) Puanı en yüksek aday kiralanır: OVR + (potansiyel − OVR) × AiLoanPotentialWeight ± AiBuyNoise (kura; eşitlikte küçük oyuncu kimliği) — potansiyel farkı gelişimin yaş çarpanı
        ///      (Development.AgeFactor) kadar sayılır.
        /// loansOut: kulübün süren ya da anlaşılmış kiralıkta olan oyuncu sayısı.
        /// </summary>
        public static LoanPick FindLoan(Ctx x, Club buyer, Func<Club, int> loansOut, Func<Player, bool> chased, out string log)
        {
            var w = x.W; var c = GameConfig.Current; int day = w.Calendar.DayIndex; long seed = MoraleModel.Salt(w.Settings.Seed, buyer.Id, day, ItLoanSlot);
            var today = w.Calendar.Today.Date;
            var bi = x.Info(buyer);
            if (bi.Count == 0) { log = "kadro boş"; return null; }
            var all = new List<int>(bi.Count); for (int k = 0; k < bi.Count; k++) all.Add(bi.Ovr[k]);
            all.Sort((a, b) => b.CompareTo(a));
            double best = bi.Best; if (best <= 0) best = all.Average();
            var bench = all.Skip(11).Take(11).ToList(); double depth = bench.Count >= 3 ? bench.Average() : all.Average() - 2;   // yedek seviyesi (FindDeal ile aynı hesap)
            var plan = new CoverPlan(x.W, buyer, bi);
            var slots = SquadFiller.Slots;

            // 1) mevki sınıfı ve 2) alt sınır
            var weights = new double[slots.Length]; var lows = new double[slots.Length]; double total = 0;
            for (int i = 0; i < slots.Length; i++)
            {
                if (plan.Targets[i] == 0) continue;
                var have = plan.Ratings[i];
                int first = Math.Max(1, plan.Starters[i]), deficit = Math.Max(0, plan.Targets[i] - have.Count);
                double sum = 0; for (int k = 0; k < first; k++) sum += k < have.Count ? have[k] : depth - 5;   // ilk tercihi olmayan yer: yedek seviyesinin altı sayılır
                weights[i] = Math.Max(0, c.AiNeedBase) + Math.Max(0, best - sum / first) + deficit * Math.Max(0, c.AiNeedDepth);
                lows[i] = have.Count >= first ? have[first - 1] + c.AiBuyMinGain : depth;   // ilk tercihlerin en zayıfından iyi: oynayacak
                total += weights[i];
            }
            if (total <= 0) { log = "ihtiyaç yok"; return null; }
            double pick = MoraleModel.Unit(seed) * total; int si = 0;
            for (; si < slots.Length - 1; si++) { pick -= weights[si]; if (pick < 0) break; }
            var slot = slots[si]; double low = lows[si], high = best + c.AiBuyFitHigh;

            // 3) + 4) adaylar
            int seen = 0, weak = 0, kept = 0, wanted = 0; Cand top = default; Club topFrom = null; double topScore = 0;
            int hi = Math.Min(99, (int)Math.Floor(high)), lo = Math.Max(0, (int)Math.Ceiling(low));
            foreach (var bucket in x.ByPos)
                for (int o = hi; o >= lo; o--)
                    foreach (var cd in bucket[o])
                    {
                        var p = cd.P;
                        if (!p.ClubId.HasValue || p.ClubId.Value == buyer.Id || x.Blocked.Contains(p.Id)) continue;
                        if (!CoverPlan.Covers(p, si, plan.Tactical)) continue;
                        var from = w.GetClub(p.ClubId.Value); if (from == null || from.IsHuman || from.PoolOnly) continue;
                        var fi = x.Info(from);
                        if (fi.Best < best + c.LoanLowerGap) { weak++; continue; }   // veren kulüp kiralayandan güçlü olmalı
                        if (p.JoinedOn.HasValue && (today - p.JoinedOn.Value.Date).TotalDays < c.TransferNewDays) continue;   // yeni transfer
                        if (from.PlayerIds.Contains(p.Id))
                        {
                            int rank = 1; foreach (int v in fi.Ovr) if (v > cd.Ovr) rank++;
                            if (rank <= Math.Max(11, c.TransferRotationRank)) continue;   // ilk 11 ve rotasyon oyuncusu verilmez (genç de olsa)
                            int keep = fi.Floored ? Math.Max(c.AiSquadMin, c.AiSquadDonorKeep) : c.AiSquadDonorKeep, keepGk = fi.Floored ? Math.Max(c.AiSquadMinGk, c.AiSquadDonorKeepGk) : c.AiSquadDonorKeepGk;
                            if (fi.Count <= keep || p.IsGoalkeeper && fi.Gk <= keepGk) { kept++; continue; }   // kadro tabanı
                        }
                        else if (p.Age > c.U21MaxAge) continue;   // U21 kadrosundan yalnız genç
                        if (loansOut != null && loansOut(from) >= c.AiLoanMaxOut) { kept++; continue; }
                        if (chased != null && chased(p)) { wanted++; continue; }
                        seen++;
                        double pot = cd.Ovr + (ObservedPotential(w, buyer, p, cd.Ovr) - cd.Ovr) * Development.AgeFactor(p);   // potansiyel, gelişimin yaş çarpanı kadar sayılır
                        double noise = (MoraleModel.Unit(MoraleModel.Salt(seed, ItLoanNoise, p.Id)) * 2 - 1) * c.AiBuyNoise;
                        double score = cd.Ovr + (pot - cd.Ovr) * c.AiLoanPotentialWeight + noise + RolePreference(buyer, p);
                        if (topFrom == null || score > topScore || score == topScore && p.Id < top.P.Id) { top = cd; topFrom = from; topScore = score; }
                    }
            string range = $"{slot.slot} (ağırlık {weights[si]:0.0} / {total:0.0}; OVR {low:0}–{high:0})";
            if (topFrom == null) { log = $"{range}: kiralık yok — zayıf kulübün oyuncusu {weak}, kadro sınırı {kept}, insan menajerin peşinde {wanted}"; return null; }
            log = $"{range}; aday {seen}; " + ExplainFit(x, buyer, plan, si, top.P, top.Ovr);
            return new LoanPick { P = top.P, From = topFrom, Ovr = top.Ovr, Fit = top.Ovr - best, Slot = slot.slot };
        }

        /// <summary>İnsan menajerin peşinde olduğu oyuncuda karar gününe kadar geçecek gün (AiSnatchWarnDays; alıcı + oyuncu + sezon başına kura, en az 1) — oyuncunun imzalı anlaşması yoksa.</summary>
        public static int WarnDays(World w, Club buyer, Player p)
            => Math.Max(1, MoraleModel.Pick(GameConfig.Current.AiSnatchWarnDays, MoraleModel.Salt(w.Settings.Seed, buyer.Id, p.Id, ItWarn + w.Calendar.Season)));

        /// <summary>Oyuncu kulübün kadrosuna uyuyor mu — FindDeal'in kuralı (SlotNeed): kulüp o mevki sınıfı için pazara çıkar mı (dolu sınıfta yalnız ilk tercihleri ilk 11 ortalamasının altındaysa)
        /// ve OVR aralığı: alt sınır en az yedek seviyesi, sınıf doluysa ayrıca hedef sıradaki son oyuncu + AiBuyMinGain; üst sınır ilk 11 ortalaması + AiBuyFitHigh.</summary>
        private static bool Fits(Ctx x, Club buyer, Player p, int ovr)
        {
            var c = GameConfig.Current; var bi = x.Info(buyer); if (bi.Count == 0) return false;
            var all = new List<int>(bi.Count); for (int k = 0; k < bi.Count; k++) all.Add(bi.Ovr[k]);
            all.Sort((a, b) => b.CompareTo(a));
            double best = bi.Best; if (best <= 0) best = all.Average();
            var d = all.Skip(11).Take(11).ToList(); double depth = d.Count >= 3 ? d.Average() : all.Average() - 2;
            int hi = Math.Min(99, (int)Math.Floor(best + c.AiBuyFitHigh));
            var plan = new CoverPlan(x.W, buyer, bi);
            var slots = SquadFiller.Slots;
            for (int i = 0; i < slots.Length; i++)
            {
                if (plan.Targets[i] == 0 || !CoverPlan.Covers(p, i, plan.Tactical)) continue;
                SlotNeed(plan.Ratings[i], plan.Starters[i], plan.Targets[i], best, depth, out double need, out double low);
                if (need > 0 && ovr >= Math.Max(0, (int)Math.Ceiling(low)) && ovr <= hi) return true;   // kulübün pazara çıkmayacağı (dolu, ilk tercihleri güçlü) sınıfın oyuncusuna talip de olmaz
            }
            return false;
        }

        /// <summary>
        /// YAPAY ZEKÂ TALİBİ (kurayla; GameSession.AiRivalDraw): insan menajerin bonserviste anlaştığı (serbest oyuncuda görüşmeye başladığı) oyuncuya talip olacak kulüp; yoksa null.
        /// Aday kulüp: alım yapan (Trades), alım hakkı kalan, kadrosu AiSquadMax'ın altında, oyuncu kadrosuna uyan (Fits), menajerin anlaştığı bonservisi (fee) kullanılabilir bütçesinden karşılayan ve
        /// kendi tavanını (değer × SaleCeiling*) aşmayan, oyuncunun gelmeye razı olduğu (ClubAppeal.Willing) kulüp. Satan kulüp oyuncuyu zaten satıyor: talip aynı bonservisi verir. Adaylar arasından
        /// kurayla (salt) biri seçilir. candidates: aday sayısı (günlük).
        /// </summary>
        public static Club FindRival(World w, MarketState mk, OvrCache cache, Player p, Club seller, long fee, long salt, out int candidates)
        {
            var c = GameConfig.Current; candidates = 0;
            if (p == null || p.Retiring || p.Age > c.AiBuyMaxAge) return null;
            var x = new Ctx { W = w, Mk = mk, SeasonStart = w.SeasonStartDate, Cache = cache };
            int ovr = x.OvrOf(p); var fit = new List<Club>();
            foreach (var club in w.Clubs)
            {
                if (club.IsHuman || club.AiBuysLeft <= 0 || club.PlayerIds.Count >= c.AiSquadMax) continue;
                if (seller != null && club.Id == seller.Id || p.ClubId == club.Id || !Trades(w, club)) continue;
                if (fee > 0)
                {
                    if (Available(w, club) < fee) continue;
                    double ceil = p.Value * U(p.TransferListed ? c.SaleCeilingListed : c.SaleCeilingUnlisted, MoraleModel.Salt(salt, club.Id, ItCeil), 120) / 100.0;
                    if (fee > ceil) continue;
                }
                if (!Fits(x, club, p, ovr) || !ClubAppeal.Willing(w, p, club)) continue;
                fit.Add(club);
            }
            candidates = fit.Count;
            return fit.Count == 0 ? null : fit[Math.Min(fit.Count - 1, (int)(MoraleModel.Unit(MoraleModel.Salt(salt, ItRivalPick)) * fit.Count))];
        }

        /// <summary>Yeni sözleşmenin süresi (yıl; AiContractYears — alıcı + oyuncu + sezon başına kura, en az 1).</summary>
        public static int ContractYears(World w, Club buyer, Player p)
            => Math.Max(1, MoraleModel.Pick(GameConfig.Current.AiContractYears, MoraleModel.Salt(w.Settings.Seed, buyer.Id, p.Id, ItYears + w.Calendar.Season)));

        /// <summary>Alımdan sonra transfer listesine konacak oyuncu: kadro AiSquadMax'a vardıysa ve gelen oyuncunun mevki sınıfı planın hedef sayısını aştıysa o sınıfın listede olmayan,
        /// OVR'ı en düşük (eşitlikte yaşlı) oyuncusu — gelenin kendisi değil; yoksa null.</summary>
        public static Player Surplus(World w, Club club, Player arrived)
        {
            if (club.PlayerIds.Count < GameConfig.Current.AiSquadMax) return null;
            var plan = CurrentPlan(w, club);
            if (!plan.Assigned.TryGetValue(arrived.Id, out int group) || plan.Ratings[group].Count <= plan.Targets[group]) return null;
            var have = w.PlayersOf(club).Where(p => plan.Assigned.TryGetValue(p.Id, out int i) && i == group);
            return have.Where(p => p.Id != arrived.Id && !p.TransferListed && !p.Retiring && w.LoanLive(p.Id) == null).OrderBy(p => p.Ovr).ThenByDescending(p => p.Age).ThenBy(p => p.Id).FirstOrDefault();
        }

        /// <summary>Dönem başında kadrosu AiSquadMax'tan kalabalık kulübün transfer listesine koyacağı fazlalar: listede olmayan, OVR'ı en düşük (eşitlikte yaşlı) saha oyuncuları — fazla sayısı kadar.</summary>
        public static List<Player> Excess(World w, Club club)
        {
            int over = club.PlayerIds.Count - GameConfig.Current.AiSquadMax - w.PlayersOf(club).Count(p => p.TransferListed);
            if (over <= 0) return new List<Player>();
            return w.PlayersOf(club).Where(p => !p.TransferListed && !p.Retiring && !p.IsGoalkeeper && w.LoanLive(p.Id) == null).OrderBy(p => p.Ovr).ThenByDescending(p => p.Age).ThenBy(p => p.Id).Take(over).ToList();
        }
    }
}
