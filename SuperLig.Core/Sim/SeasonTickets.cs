using System;
using System.Collections.Generic;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// Kombine (sezonluk bilet). Sezon başında bölüm bölüm satılır; satılan koltuk her ev lig maçında doludur ve maç bileti olarak bir daha satılmaz (Attendance: kalan koltuklara talep).
    /// Satış sayısı: bölüm kapasitesi × pay; pay = U(alt, üst) × fiyat etkisi — alt ve üst sınır başarı puanına göre doğrusal (SeasonTicketShareMin / Max: S = 0 ve S = 1 değerleri),
    /// fiyat etkisi Attendance.PriceFactor(indirimli fiyat / taban fiyat, S) (indirim talebi büyütür, zam küçültür), en çok SeasonTicketMaxShare (maç bileti için koltuk kalır).
    /// Başarı puanı S: bir önceki sezonun puanı (Club.SeasonScore, Finance.SeasonSuccess); ilk sezon herkese SeasonTicketFirstScore. Kura kulüp + sezon + dünya seed'inden deterministik.
    /// Kombine fiyatı = bölümün maç bileti fiyatı × (1 − indirim) × ev lig maçı sayısı; gelir = Σ satılan × kombine fiyatı, satış günü kasaya girer (Season Tickets).
    /// İnsan kulübü: sezon başında gelen kutusunda RESPONSE REQUIRED — fiyatlar FINANCES › Tickets'ta teyit edilir, indirim seçilir, PUT ON SALE (SeasonTicketCommand); yapay zekâ kulübü SeasonTicketAiDiscountPct ile hemen satar.
    /// </summary>
    public static class SeasonTickets
    {
        public sealed class Line { public StadiumSection Section; public int Sold; public int PricePerMatch; public long Revenue; }
        public sealed class Result { public int DiscountPct; public int Matches; public int Sold; public long Revenue; public List<Line> Lines = new List<Line>(); }

        /// <summary>Satışa esas başarı puanı: önceki sezonun puanı; yoksa (ilk sezon) herkese aynı orta değer.</summary>
        public static double Score(Club club) => club.SeasonScore >= 0 ? club.SeasonScore : GameConfig.Current.SeasonTicketFirstScore;

        /// <summary>Ev lig maçı sayısı (kombinenin kapsadığı maçlar).</summary>
        public static int HomeMatches(World w) => Math.Max(1, (w.Fixture?.RoundCount ?? 38) / 2);

        /// <summary>Bölümün kombine fiyatı (€, sezonluk): maç bileti × (1 − indirim) × ev lig maçı; maç başına fiyat tam € (aşağı yuvarlı).</summary>
        public static int PricePerMatch(StadiumSection s, int discountPct) => (int)Math.Floor(s.Price * (100 - Math.Max(0, Math.Min(100, discountPct))) / 100.0);

        /// <summary>Beklenen satış (rastgelesiz, aralığın ortası) — bilet sayfası için; kesin satış Sell'dedir.</summary>
        public static Result Preview(World w, Club club, int discountPct) => Compute(w, club, discountPct, null);

        /// <summary>Satışı yapar: bölümlere kombine adedi yazılır, gelir kasaya ve deftere girer, kulüp alanları dolar. Sezonda bir kez (SeasonTicketSeason).</summary>
        public static Result Sell(World w, Club club, int discountPct)
        {
            var rng = new Random(unchecked(w.Settings.Seed * 2654435 + club.Id * 7919 + w.Calendar.Season * 104729 + 0x5EA5));
            var r = Compute(w, club, discountPct, rng);
            foreach (var l in r.Lines) l.Section.SeasonTickets = l.Sold;
            club.SeasonTicketSeason = w.Calendar.Season; club.SeasonTicketDiscountPct = r.DiscountPct; club.SeasonTicketsSold = r.Sold; club.SeasonTicketRevenue = r.Revenue;
            if (r.Revenue > 0) Finance.Book(club, w.Calendar.Today, FinanceKind.SeasonTickets, r.Revenue, null, $"{r.Sold:N0} season tickets · {r.DiscountPct}% off");
            return r;
        }

        private static Result Compute(World w, Club club, int discountPct, Random rng)
        {
            var c = GameConfig.Current;
            int d = Math.Max(0, Math.Min(c.SeasonTicketDiscountMax, discountPct));
            double S = Score(club);
            double lo = Lerp(c.SeasonTicketShareMin, S), hi = Lerp(c.SeasonTicketShareMax, S);
            var res = new Result { DiscountPct = d, Matches = HomeMatches(w) };
            var st = club.Stadium ?? Stadium.Default();
            foreach (var s in st.Sections)
            {
                int ppm = PricePerMatch(s, d);
                double ratio = s.BasePrice > 0 ? (double)ppm / s.BasePrice : 1.0;
                double u = rng == null ? 0.5 : rng.NextDouble();
                double share = Math.Min(c.SeasonTicketMaxShare, (lo + (hi - lo) * u) * Attendance.PriceFactor(ratio, S));
                int sold = Math.Max(0, Math.Min(s.Capacity, (int)Math.Round(s.Capacity * share)));
                long rev = (long)sold * ppm * res.Matches;
                res.Lines.Add(new Line { Section = s, Sold = sold, PricePerMatch = ppm, Revenue = rev });
                res.Sold += sold; res.Revenue += rev;
            }
            return res;
        }

        private static double Lerp(double[] pair, double t) => pair == null || pair.Length == 0 ? 0 : pair.Length == 1 ? pair[0] : pair[0] + (pair[1] - pair[0]) * Math.Max(0, Math.Min(1, t));

        /// <summary>Gelen kutusu metni: özet paragraf + tablo (satırlar "|" ile başlar; arayüz tablo çizer) + bir cümle.</summary>
        public static string InboxBody(Result r)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"**{r.Sold:N0} season tickets** sold at **{r.DiscountPct}% off** the match price, covering {r.Matches} home league matches: **{Money.Format(r.Revenue)}** in the bank.\n\n");
            sb.Append("| Stand | Seats | Sold | Per match | Income |\n");
            foreach (var l in r.Lines) sb.Append($"| {l.Section.Name} | {l.Section.Capacity:N0} | {l.Sold:N0} | €{l.PricePerMatch} | {Money.Format(l.Revenue)} |\n");
            int cap = r.Lines.Sum(l => l.Section.Capacity);
            sb.Append($"| Total | {cap:N0} | {r.Sold:N0} | | {Money.Format(r.Revenue)} |\n\n");
            sb.Append("Season ticket holders fill their seats at every home league match; the rest of the ground goes on sale match by match.");
            return sb.ToString();
        }
    }
}
