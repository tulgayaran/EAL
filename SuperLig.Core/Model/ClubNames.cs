using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Kulübün ekrandaki adı — puan cetvelindeki kısa ad (FM gibi: "Man Utd", "Nottm Forest", "Wolves", "Tottenham"): önce bilinen uzun adlar, sonra baştaki / sondaki kulüp kısaltmaları
    /// (FC, AFC, SC, AS, SS, 1. …) ve sondaki kuruluş yılı atılır ("FC Barcelona" → Barcelona, "Villarreal CF" → Villarreal, "FC Basel 1893" → Basel). Arayüzde kulüp adı her yerde bununla yazılır
    /// (Club.DisplayName); yalnız kulüp sayfasının başlığı tam addır. Kayıt, ağ, amblem dosyası, arama ve günlük tam adla (Club.Name) çalışır.
    /// Çekirdeğin ürettiği yazılar (gelen kutusu, bildirim, finans notu, maç olayı) tam adı taşır; arayüz gösterirken Shorten ile kısaltır.
    /// </summary>
    public static class ClubNames
    {
        public static string Short(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            if (Known.TryGetValue(name, out var known)) return known;
            var parts = name.Split(' ').ToList();
            while (parts.Count > 1 && Prefixes.Contains(parts[0])) parts.RemoveAt(0);
            while (parts.Count > 1 && (Suffixes.Contains(parts[parts.Count - 1]) || parts[parts.Count - 1].Length == 4 && parts[parts.Count - 1].All(char.IsDigit))) parts.RemoveAt(parts.Count - 1);
            return string.Join(" ", parts);
        }
        private static readonly HashSet<string> Prefixes = new HashSet<string> { "FC", "AFC", "SC", "AS", "AC", "SS", "SSC", "RC", "RCD", "CD", "UD", "SD", "CA", "1.", "FSV", "VfB", "VfL", "TSG", "SV", "FK", "SK", "NK", "GNK", "HNK", "KRC", "KAA", "RSC", "OGC", "SL" };
        private static readonly HashSet<string> Suffixes = new HashSet<string> { "FC", "CF", "AFC", "SC", "FK", "SK", "Calcio", "BC", "CFC" };
        private static readonly Dictionary<string, string> Known = new Dictionary<string, string>
        {
            ["Manchester United"] = "Man Utd", ["Manchester City"] = "Man City", ["Wolverhampton Wanderers"] = "Wolves", ["Brighton & Hove Albion"] = "Brighton",
            ["Nottingham Forest"] = "Nottm Forest", ["Tottenham Hotspur"] = "Tottenham", ["West Ham United"] = "West Ham", ["Newcastle United"] = "Newcastle",
            ["AFC Bournemouth"] = "Bournemouth", ["Leeds United"] = "Leeds", ["Leicester City"] = "Leicester", ["Sheffield United"] = "Sheffield Utd",
            ["Sheffield Wednesday"] = "Sheffield Wed", ["West Bromwich Albion"] = "West Brom", ["Queens Park Rangers"] = "QPR", ["Paris Saint-Germain"] = "Paris SG",
            ["Borussia Dortmund"] = "Dortmund", ["Bayer 04 Leverkusen"] = "Leverkusen", ["FC Bayern München"] = "Bayern", ["Borussia Mönchengladbach"] = "M'gladbach",
            ["Eintracht Frankfurt"] = "Frankfurt", ["Atlético de Madrid"] = "Atlético", ["Olympique de Marseille"] = "Marseille", ["Olympique Lyonnais"] = "Lyon",
            ["Huddersfield Town"] = "Huddersfield", ["Blackburn Rovers"] = "Blackburn", ["Preston North End"] = "Preston", ["Wycombe Wanderers"] = "Wycombe",
            ["Amed Sportif Faaliyetler"] = "Amed", ["Çorum Futbol Kulübü A.Ş."] = "Çorumspor", ["Erzurumspor Futbol Kulübü"] = "Erzurumspor", ["İstanbul Başakşehir"] = "Başakşehir",
            ["Bodrum Futbol Kulübü"] = "Bodrum FK", ["Manisa Futbol Kulübü"] = "Manisa FK", ["Van Spor Futbol Kulübü"] = "Vanspor", ["Iğdır Futbol Kulübü"] = "Iğdır FK",
            ["Pendikspor Futbol A.Ş."] = "Pendikspor", ["İstanbulspor A.Ş."] = "İstanbulspor", ["Batman Petrol Spor A.Ş."] = "Batman Petrolspor", ["Muğlaspor Kulübü"] = "Muğlaspor",
        };

        // Shorten için dünya başına önbellek: kısa adı tam adından farklı kulüpler, en uzun ad önce ("Manchester United" "Manchester"dan önce denenir)
        private static World _world; private static int _count; private static List<(string full, string shortName)> _pairs;

        /// <summary>Çekirdeğin ürettiği yazıdaki tam kulüp adlarını kısa adlarla değiştirir (kelime sınırında; en uzun ad önce). Dünya yoksa yazı olduğu gibi döner.</summary>
        public static string Shorten(World world, string text)
        {
            if (string.IsNullOrEmpty(text) || world == null) return text;
            if (_world != world || _count != world.Clubs.Count || _pairs == null)
            {
                _world = world; _count = world.Clubs.Count;
                _pairs = world.Clubs.Where(c => !string.IsNullOrEmpty(c.Name)).Select(c => (c.Name, Short(c.Name))).Where(x => x.Item1 != x.Item2)
                                    .Distinct().OrderByDescending(x => x.Item1.Length).ToList();
            }
            string cur = text;
            foreach (var (full, sh) in _pairs)
            {
                int at = cur.IndexOf(full, System.StringComparison.Ordinal);
                if (at < 0) continue;
                var outp = new StringBuilder(cur.Length); int from = 0;
                while (at >= 0)
                {
                    int after = at + full.Length;
                    bool edge = (at == 0 || !char.IsLetterOrDigit(cur[at - 1])) && (after >= cur.Length || !char.IsLetterOrDigit(cur[after]));
                    outp.Append(cur, from, at - from).Append(edge ? sh : full);
                    from = after; at = cur.IndexOf(full, from, System.StringComparison.Ordinal);
                }
                outp.Append(cur, from, cur.Length - from);
                cur = outp.ToString();
            }
            return cur;
        }
    }
}
