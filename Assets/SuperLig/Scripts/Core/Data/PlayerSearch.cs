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

        /// <summary>AD / SOYAD BAŞLANGICI (FILTER penceresinin Name ve Surname kutuları): aksan ve büyük-küçük harf duyarsız; tek harf yeter, boş kutu her oyuncuya uyar.
        /// first, last: kutulara yazılanın parçaları (Tokens). AD adın ilk kelimesidir: yazılan adın başına uymalı ("a" → Aljaž; "jean p" → Jean-Pierre).
        /// SOYAD ilk kelimeden sonrasıdır: yazılan soyadın herhangi bir kelimesinden başlayarak uymalı ("h" ve "van h" → Rein van Hedel). Tek kelimelik ad (Gean) hem ad hem soyad sayılır.</summary>
        public static bool NameStarts(Player p, string[] first, string[] last)
        {
            bool f = first != null && first.Length > 0, l = last != null && last.Length > 0;
            if (!f && !l) return true;
            NormName(p); var words = Words[p.Id];
            if (words.Length == 0) return false;
            if (f && !StartsAt(words, 0, first)) return false;
            if (l)
            {
                bool hit = false;
                for (int s = words.Length > 1 ? 1 : 0; s < words.Length && !hit; s++) hit = StartsAt(words, s, last);
                if (!hit) return false;
            }
            return true;
        }

        /// <summary>Kelimeler start'tan başlayarak sorguya uyuyor mu: sorgunun son parçası kelimenin başı, öncekiler kelimenin tamamı.</summary>
        private static bool StartsAt(string[] words, int start, string[] query)
        {
            if (start + query.Length > words.Length) return false;
            for (int i = 0; i < query.Length - 1; i++) if (words[start + i] != query[i]) return false;
            return words[start + query.Length - 1].StartsWith(query[query.Length - 1], StringComparison.Ordinal);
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
