using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SuperLig.Core.Model;

namespace SuperLig.Core.Data
{
    /// <summary>
    /// Oyuncu adı araması (draft, üst şerit, transfer). Aksan/büyük-küçük harf duyarsız ("mbappe" → Mbappé, "gundogan" → Gündoğan, "ı/i" eş),
    /// boşlukla ayrılan her parça adın herhangi bir yerinde geçmeli ("kyl mba" → Kylian Mbappé). Sıralama: parça bir kelimenin başında
    /// geçiyorsa önce (ada göre isabet), sonra piyasa değeri. Normalize adlar oyuncu başına bir kez hesaplanıp saklanır.
    /// </summary>
    public static class PlayerSearch
    {
        private static readonly Dictionary<int, string> Cache = new Dictionary<int, string>();
        private static readonly Dictionary<int, string[]> Words = new Dictionary<int, string[]>();

        public static string Normalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (var ch in s.Replace('ı', 'i').Replace('İ', 'i').Replace('ł', 'l').Replace('Ł', 'l').Replace('ø', 'o').Replace('Ø', 'o').Replace('đ', 'd').Replace('Đ', 'd').Replace('ß', 's').Normalize(NormalizationForm.FormD))
            {
                var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
                if (cat == UnicodeCategory.NonSpacingMark) continue;
                sb.Append(ch == '-' || ch == '\'' || ch == '.' ? ' ' : char.ToLowerInvariant(ch));
            }
            return sb.ToString();
        }

        private static string NormName(Player p)
        {
            if (!Cache.TryGetValue(p.Id, out var n)) { n = Normalize(p.Name); Cache[p.Id] = n; Words[p.Id] = n.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); }
            return n;
        }

        public static string[] Tokens(string query) => Normalize(query ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

        /// <summary>Tüm parçalar adın içinde geçiyor mu.</summary>
        public static bool Matches(Player p, string[] tokens)
        {
            if (tokens.Length == 0) return true;
            var n = NormName(p);
            foreach (var t in tokens) if (n.IndexOf(t, StringComparison.Ordinal) < 0) return false;
            return true;
        }

        /// <summary>İsabet puanı: her parça bir kelimenin başında geçiyorsa +2, kelimeye tam eşitse +3, sadece içinde geçiyorsa +1.</summary>
        public static int Score(Player p, string[] tokens)
        {
            NormName(p); var words = Words[p.Id]; int score = 0;
            foreach (var t in tokens)
            {
                int best = 1;
                foreach (var w in words) { if (w == t) { best = 3; break; } if (w.StartsWith(t, StringComparison.Ordinal)) best = Math.Max(best, 2); }
                score += best;
            }
            return score;
        }

        /// <summary>Sorguya uyanlar, isabet puanı → değer sırasıyla; en çok max. Sorgu boşsa boş döner (minLen altında da).</summary>
        public static List<Player> Find(IEnumerable<Player> pool, string query, int max = 300, int minLen = 2)
        {
            var tokens = Tokens(query);
            if (tokens.Length == 0 || tokens.Sum(t => t.Length) < minLen) return new List<Player>();
            return pool.Where(p => Matches(p, tokens))
                       .Select(p => (p, s: Score(p, tokens)))
                       .OrderByDescending(x => x.s).ThenByDescending(x => x.p.Value).ThenBy(x => x.p.Name)
                       .Take(max).Select(x => x.p).ToList();
        }
    }
}
