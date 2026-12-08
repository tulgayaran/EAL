using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SuperLig.Core.Model;

namespace SuperLig.Core.Data
{
    /// <summary>
    /// OYUN KODU: yeni oyunun dünyasını belirleyen üç seçimin — tohum (WorldSettings.Seed), menajer sayısı (HumanCount), lig seçimi (SelectedLeagues) — tek satırlık metni:
    /// "482137-5-ALL-K7Q2". Aynı kod + aynı oyun verisi + aynı GameConfig → aynı dünya: aynı lig kurası, draft'ın aynı bilinen oyuncuları, aynı bilgi aralıkları (hepsi tohumdan türer).
    /// Host kodu oyundan önce paylaşır; çevrimiçi oyun o kodla kurulur (SetupFlow), offline hazırlık aynı kodla açılır.
    /// Biçim: TOHUM-MENAJER-LİGLER-DENETİM
    ///   TOHUM    1 … int.MaxValue, ondalık (yeni kod 1 … MaxSeed — NewSeed).
    ///   MENAJER  1 … World.HumanSeats.
    ///   LİGLER   "ALL" (seçmeli liglerin hepsi) · "MIN" (hiçbiri: yalnız zorunlu ligler) · "FILE" (seçim yok — SelectedLeagues = null: oyun dosyasının bütün ligleri) ·
    ///            ya da bit maskesi: kataloğun seçmeli ligleri anahtar sırasıyla (Ordinal), lig başına bir bit, 5 bit bir harf (Alphabet); sondaki sıfır harfler yazılmaz.
    ///   DENETİM  4 harf: ilk ikisi kodun kendi sağlaması (yazım hatası), son ikisi kataloğun seçmeli lig listesinin izi (kod başka oyun verisiyle üretildiyse tutmaz).
    /// Okurken boşluk ve harf büyüklüğü önemsizdir; maske ve denetim harflerinde O → 0, I / L → 1 sayılır.
    /// </summary>
    public static class GameCode
    {
        /// <summary>Yeni kodun tohumu bu sayıyı geçmez (kod kısa kalsın: en çok 6 hane).</summary>
        public const int MaxSeed = 999999;
        public const string AllLeagues = "ALL", NoLeagues = "MIN", FileLeagues = "FILE";
        /// <summary>Crockford base32: I, L, O, U yok (0 / 1 ile karışmaz).</summary>
        private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

        /// <summary>Okuma hataları (ekranda yazar).</summary>
        public const string ErrFormat = "Not a game code", ErrTypo = "Check the code — a character is wrong", ErrData = "This code was made with different game data";

        /// <summary>Yeni oyunun tohumu: 1 … MaxSeed, her çağrıda başka (saat ve süreçten bağımsız — Guid).</summary>
        public static int NewSeed()
        {
            uint v = BitConverter.ToUInt32(Guid.NewGuid().ToByteArray(), 0);
            return 1 + (int)(v % MaxSeed);
        }

        /// <summary>Kataloğun seçmeli ligleri, kodun bit sırasıyla (anahtar, Ordinal).</summary>
        public static List<string> Selectable(IEnumerable<LeagueInfo> catalog) =>
            (catalog ?? Enumerable.Empty<LeagueInfo>()).Where(x => x != null && x.IsSelectable).Select(x => x.Key).Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToList();

        /// <summary>Kurulu (ya da kurulacak) oyunun kodu.</summary>
        public static string Of(WorldSettings s, IEnumerable<LeagueInfo> catalog) => s == null ? "" : Encode(s.Seed, s.HumanCount, s.SelectedLeagues, catalog);

        /// <summary>Kodu yazar. selected = null → "FILE" (seçim yok); katalogda olmayan anahtar koda girmez.</summary>
        public static string Encode(int seed, int humans, ICollection<string> selected, IEnumerable<LeagueInfo> catalog)
        {
            var keys = Selectable(catalog);
            string body = seed.ToString(CultureInfo.InvariantCulture) + "-" + humans.ToString(CultureInfo.InvariantCulture) + "-" + LeagueText(keys, selected);
            return body + "-" + Check(body) + Check(string.Join("\n", keys));
        }

        /// <summary>Kodu okur. Tutmazsa false ve error (ErrFormat · ErrTypo · ErrData). leagues: seçilen lig anahtarları (anahtar sırasıyla); "FILE" kodunda null.</summary>
        public static bool TryDecode(string text, IEnumerable<LeagueInfo> catalog, out int seed, out int humans, out List<string> leagues, out string error)
        {
            seed = 0; humans = 0; leagues = null; error = ErrFormat;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var sb = new StringBuilder(text.Length);
            foreach (char ch in text) if (!char.IsWhiteSpace(ch)) sb.Append(char.ToUpperInvariant(ch));
            var parts = sb.ToString().Split('-');
            if (parts.Length != 4) return false;
            if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out seed) || seed < 1) return false;
            if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out humans) || humans < 1 || humans > World.HumanSeats) return false;
            string lg = parts[2]; bool word = lg == AllLeagues || lg == NoLeagues || lg == FileLeagues;
            if (!word) lg = Fold(lg);
            string chk = Fold(parts[3]);
            if (lg.Length == 0 || chk.Length != 4 || !Valid(chk) || !word && !Valid(lg)) return false;
            // Sağlama: sayılar yeniden yazılır ("007" ile "7" aynı kod sayılmaz — tek yazım)
            string body = seed.ToString(CultureInfo.InvariantCulture) + "-" + humans.ToString(CultureInfo.InvariantCulture) + "-" + lg;
            if (parts[0] != seed.ToString(CultureInfo.InvariantCulture) || Check(body) != chk.Substring(0, 2)) { error = ErrTypo; return false; }
            var keys = Selectable(catalog);
            if (Check(string.Join("\n", keys)) != chk.Substring(2, 2)) { error = ErrData; return false; }
            if (lg == FileLeagues) { leagues = null; error = null; return true; }
            leagues = new List<string>();
            if (lg == AllLeagues) leagues.AddRange(keys);
            else if (lg != NoLeagues)
            {
                if (lg.Length > (keys.Count + 4) / 5) { leagues = null; error = ErrData; return false; }
                for (int c = 0; c < lg.Length; c++)
                {
                    int v = Alphabet.IndexOf(lg[c]);
                    for (int b = 0; b < 5; b++)
                    {
                        if ((v & (16 >> b)) == 0) continue;
                        int i = c * 5 + b;
                        if (i >= keys.Count) { leagues = null; error = ErrData; return false; }
                        leagues.Add(keys[i]);
                    }
                }
            }
            error = null; return true;
        }

        /// <summary>Lig bölümü: ALL · MIN · FILE ya da bit maskesi.</summary>
        private static string LeagueText(List<string> keys, ICollection<string> selected)
        {
            if (selected == null) return FileLeagues;
            var set = new HashSet<string>(selected, StringComparer.Ordinal);
            int n = keys.Count, on = keys.Count(set.Contains);
            if (on == 0) return NoLeagues;
            if (on == n) return AllLeagues;
            int chars = (n + 4) / 5; var sb = new StringBuilder(chars);
            for (int c = 0; c < chars; c++)
            {
                int v = 0;
                for (int b = 0; b < 5; b++) { int i = c * 5 + b; v <<= 1; if (i < n && set.Contains(keys[i])) v |= 1; }
                sb.Append(Alphabet[v]);
            }
            return sb.ToString().TrimEnd('0');
        }

        /// <summary>Okuma kolaylığı: O → 0, I / L → 1 (alfabede bu harfler yok).</summary>
        private static string Fold(string s) => s.Replace('O', '0').Replace('I', '1').Replace('L', '1');
        private static bool Valid(string s) { foreach (char ch in s) if (Alphabet.IndexOf(ch) < 0) return false; return true; }

        /// <summary>İki harflik sağlama (10 bit): FNV-1a 32 — her bilgisayarda aynı (string.GetHashCode kullanılmaz).</summary>
        private static string Check(string s)
        {
            uint h = 2166136261u;
            unchecked { foreach (byte b in Encoding.UTF8.GetBytes(s)) { h ^= b; h *= 16777619u; } h ^= h >> 15; h *= 2246822519u; h ^= h >> 13; }
            int v = (int)(h & 1023);
            return new string(new[] { Alphabet[v >> 5], Alphabet[v & 31] });
        }
    }
}
