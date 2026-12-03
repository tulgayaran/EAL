using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SuperLig.Core.Data
{
    /// <summary>Lig kataloğundaki bir lig (FM27_Ligler.csv'nin bir satırı).</summary>
    public sealed class LeagueInfo
    {
        public string Key = "", Country = "", Name = "";
        /// <summary>Ülke içi kademe (1 = en üst).</summary>
        public int Tier;
        /// <summary>required: her oyunda yüklenir (kurulumda kilitli); optional: kurulumda seçilir; cup: listede görünmez — kulüpleri yalnız kupa kulübü olarak yüklenir.</summary>
        public string Kind = Optional;
        /// <summary>Ligin kulüp sayısı, A takım ve alt takım oyuncu sayıları.</summary>
        public int Clubs, Players, Youth;
        /// <summary>Ligin kupa kulüpleri (lig seçilmese de yüklenenler) ve oyuncuları.</summary>
        public int CupClubs, CupPlayers, CupYouth;
        /// <summary>Lig biçimi (FM27'nin yarışma kuralından; tasarım §2.11): devre sayısı — kulüp başına maç sayısı takım sayısına uyan ligde 1–4, kuralı uymayan ya da olmayan ligde 0
        /// (oyun Sim.LeaguePlan.Legs ile seçer); doğrudan çıkan, play-off'a giden ve düşen takım sayıları (kuralı olmayan ligde 0).</summary>
        public int Legs, Promotion, Playoff, Relegation;
        /// <summary>Ligin kulüpleri güç sırasıyla (en kuvvetli önce; FM27 verisinde A takımının en iyi 11 oyuncusunun CA ortalaması) — yalnız birinci kademe liglerde dolu.
        /// Ligi seçilmeyen ülkeden Avrupa kupalarının kurasına girecek kulüpler bu sıradan yüklenir (WorldGen.EuroDraw.PoolClubKeys; tasarım §2.5).</summary>
        public List<string> Strongest = new List<string>();

        public const string Required = "required", Optional = "optional", Cup = "cup";
        public bool IsRequired => Kind == Required;
        public bool IsSelectable => Kind == Optional;
    }

    /// <summary>
    /// Lig kataloğu: FM27_Ligler.csv (oyun dosyasının yanında — Unity'nin StreamingAssets klasörü). Konsolun <c>oyun-verisi</c> komutu oyun dosyasıyla birlikte üretir (tasarım §3.3).
    /// Kurulumdaki lig seçimi ekranı bu listeyi gösterir; seçim WorldSettings.SelectedLeagues'e yazılır.
    /// </summary>
    public static class LeagueCatalog
    {
        public const string FileName = "FM27_Ligler.csv";
        public static readonly string[] Header = { "LeagueKey", "Country", "League", "Tier", "Kind", "Clubs", "Players", "Youth", "CupClubs", "CupPlayers", "CupYouth" };
        /// <summary>Lig biçimi sütunları: dosyada yoksa 0 okunur (bu sütunlar eklenmeden önce üretilmiş katalog da yüklenir).</summary>
        public static readonly string[] FormatHeader = { "Legs", "Promotion", "Playoff", "Relegation" };
        /// <summary>Güç sırası sütunu (kulüp adları ';' ile ayrılır): dosyada yoksa boş okunur.</summary>
        public const string StrongestHeader = "Strongest";

        public static List<LeagueInfo> Load(IEnumerable<string[]> rows)
        {
            var list = new List<LeagueInfo>(); Dictionary<string, int> col = null;
            foreach (var r in rows)
            {
                if (col == null) { col = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); for (int i = 0; i < r.Length; i++) col[r[i].Trim()] = i; foreach (var h in Header) if (!col.ContainsKey(h)) throw new InvalidOperationException($"{FileName}: sütun yok: {h}"); continue; }
                if (r.Length < col.Count) continue;
                string S(string name) => r[col[name]].Trim();
                int N(string name) => col.ContainsKey(name) && int.TryParse(S(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : 0;
                var li = new LeagueInfo { Key = S("LeagueKey"), Country = S("Country"), Name = S("League"), Tier = N("Tier"), Kind = S("Kind"), Clubs = N("Clubs"), Players = N("Players"), Youth = N("Youth"),
                                          CupClubs = N("CupClubs"), CupPlayers = N("CupPlayers"), CupYouth = N("CupYouth"),
                                          Legs = N("Legs"), Promotion = N("Promotion"), Playoff = N("Playoff"), Relegation = N("Relegation") };
                if (col.ContainsKey(StrongestHeader)) foreach (var name in S(StrongestHeader).Split(';')) { var t = name.Trim(); if (t.Length > 0) li.Strongest.Add(t); }
                list.Add(li);
            }
            return list;
        }

        /// <summary>Seçimle kurulacak dünyanın büyüklüğü: seçilen ve zorunlu liglerin hepsi + öteki liglerin kupa kulüpleri. (lig, kulüp, A takım oyuncusu, alt takım oyuncusu)</summary>
        public static (int leagues, int clubs, int players, int youth) Totals(IEnumerable<LeagueInfo> catalog, ICollection<string> selected)
        {
            int l = 0, c = 0, p = 0, y = 0;
            foreach (var x in catalog)
            {
                bool on = x.IsRequired || (x.IsSelectable && selected != null && selected.Contains(x.Key));
                if (on) { l++; c += x.Clubs; p += x.Players; y += x.Youth; }
                else { c += x.CupClubs; p += x.CupPlayers; y += x.CupYouth; }
            }
            return (l, c, p, y);
        }
    }
}
