using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Sim
{
    /// <summary>
    /// AYIN MENAJERİ — karar (insan menajerler arası; gelen kutusu mesajı: GameSession.ManagerOfTheMonth, her ayın 1'inde biten ay için).
    /// BAŞARI ORANI = ayın Premier League maçlarında alınan puan / alınabilecek puan (galibiyet 3 · beraberlik 1 · mağlubiyet 0): 4 maçta 2 galibiyet 2 beraberlik = 8 / 12 = %67.
    /// Yalnız lig maçları sayılır (FA Cup, Avrupa ve hazırlık maçları sayılmaz): her menajer ayda aynı sayıda maç oynar (fikstürde 3–5), karşılaştırma eşit olur.
    /// ADAY: o ay en az GameConfig.ManagerMonthMinMatches lig maçı oynamış VE oranı en az %GameConfig.ManagerMonthMinPct olan menajer (%60: 3 maçta 6, 4 maçta 8, 5 maçta 9 puan).
    /// SIRA: oran → averaj → atılan gol → koltuk. Birinci ödülü alır; ikinci de adaysa mesajda "Runner-up" olarak yazılır. Aday yoksa "No Manager of the Month" mesajı gider;
    /// hiçbir insan kulübü o ay lig maçı oynamadıysa (Haziran, Temmuz) mesaj yoktur.
    /// Yalnız mesajdır: para, moral, yönetim ve başarı puanı (ManagerRanking) değişmez. Kayıtta tutulmaz — oynanmış fikstürden hesaplanır (ağda her uçta aynı).
    /// </summary>
    public static class ManagerOfMonth
    {
        public sealed class Row
        {
            public int Seat, ClubId;
            public string Manager, Club;
            public int Played, Won, Drawn, Lost, GoalsFor, GoalsAgainst;
            public int Points => Won * 3 + Drawn;
            public int GoalDiff => GoalsFor - GoalsAgainst;
            /// <summary>Başarı oranı (%): puan / (3 × maç); maç yoksa 0.</summary>
            public double Pct => Played == 0 ? 0 : 100.0 * Points / (3.0 * Played);
            /// <summary>Ödüle aday: en az maç sayısı ve en az başarı oranı (tam sayı hesabı — yuvarlama yok: 4 maçta %60 → 7,2 puan → 8 puan gerekir).</summary>
            public bool Eligible(GameConfig c) => Played >= Math.Max(1, c.ManagerMonthMinMatches) && Points * 100 >= c.ManagerMonthMinPct * 3 * Played;
            /// <summary>Mesajdaki ad: menajerin adı (boşsa kulübün adı).</summary>
            public string Name => string.IsNullOrWhiteSpace(Manager) ? Club : Manager;
        }

        /// <summary>İnsan kulüplerinin o aydaki (month'un yılı ve ayı) oynanmış lig maçlarının dökümü — ödül sırasıyla (oran, averaj, atılan gol, koltuk). Maç oynamayan da listededir (Played 0).</summary>
        public static List<Row> Table(World w, DateTime month)
        {
            var rows = new List<Row>();
            if (w?.Fixture == null) return rows;
            foreach (var club in w.Clubs.Where(x => x.IsHuman).OrderBy(x => x.Seat))
            {
                var r = new Row { Seat = club.Seat, ClubId = club.Id, Manager = club.ManagerName ?? "", Club = club.Name };
                foreach (var m in w.Fixture.Of(club.Id))
                {
                    if (!m.Played || !m.IsLeague || m.Date.Year != month.Year || m.Date.Month != month.Month) continue;
                    bool home = m.HomeClubId == club.Id;
                    int gf = home ? m.HomeGoals : m.AwayGoals, ga = home ? m.AwayGoals : m.HomeGoals;
                    r.Played++; r.GoalsFor += gf; r.GoalsAgainst += ga;
                    if (gf > ga) r.Won++; else if (gf == ga) r.Drawn++; else r.Lost++;
                }
                rows.Add(r);
            }
            return rows.OrderByDescending(r => r.Pct).ThenByDescending(r => r.GoalDiff).ThenByDescending(r => r.GoalsFor).ThenBy(r => r.Seat).ToList();
        }

        /// <summary>Ödülü alanlar, sırayla: birinci ve (adaysa) ikinci. Aday yoksa boş liste.</summary>
        public static List<Row> Winners(World w, DateTime month, GameConfig c = null)
        {
            c ??= GameConfig.Current;
            return Table(w, month).Where(r => r.Eligible(c)).Take(2).ToList();
        }

        /// <summary>Ayın mesajı (başlık + gövde; gövde gelen kutusu biçiminde — **vurgu**, boş satır paragraf). false: o ay hiçbir insan kulübü lig maçı oynamadı — mesaj yok.</summary>
        public static bool TryMessage(World w, DateTime month, out string title, out string body, GameConfig c = null)
        {
            title = body = null;
            c ??= GameConfig.Current;
            var table = Table(w, month);
            if (!table.Any(r => r.Played > 0)) return false;
            string name = month.ToString("MMMM", CultureInfo.GetCultureInfo("en-GB"));
            var win = table.Where(r => r.Eligible(c)).Take(2).ToList();
            if (win.Count == 0)
            {
                title = $"No Manager of the Month for {name}";
                body = $"No manager reached the standard in **{name}**.";
                return true;
            }
            var first = win[0];
            title = $"Manager of the Month — {name}: {first.Name}";
            body = $"**{first.Name}** ({first.Club}) is the Manager of the Month for **{name}**: {first.Played} matches — {Record(first)}.";
            if (win.Count > 1) body += $"\n\nRunner-up: **{win[1].Name}** ({win[1].Club}) — {Record(win[1])}.";
            return true;
        }

        private static string Record(Row r) => $"{r.Won} won, {r.Drawn} drawn, {r.Lost} lost, goals {r.GoalsFor}–{r.GoalsAgainst}";
    }
}
