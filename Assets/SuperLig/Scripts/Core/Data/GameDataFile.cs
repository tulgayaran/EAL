using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace SuperLig.Core.Data
{
    /// <summary>
    /// PAKETLİ OYUN DOSYASI (karar; tasarım §3.3). Oyunun oyuncu dosyası (FM27_Oyun.dat) derlemede düz metin durmaz: CSV metni önce sıkıştırılır (GZip), sonra şifrelenir (ChaCha20, RFC 8439;
    /// anahtar bu sınıfta). Dosya: 4 bayt imza "SLD1" · 12 bayt nonce · şifreli gövde. Nonce içerikten türetilir: aynı içerik aynı dosyayı verir.
    /// KİM AÇAR: oyun ve konsol araçları kendiliğinden (CsvReader.ReadFile imzaya bakar — paketli dosyayı açar, düz CSV'yi olduğu gibi okur). Elle bakmak için konsol komutu:
    /// <c>SuperLig.Console oyun-ac [paketli dosya] [çıktı.csv]</c>; düz CSV'yi paketlemek için <c>oyun-paketle &lt;girdi.csv&gt; [çıktı.dat]</c>. Dosyayı <c>oyun-verisi</c> komutu paketli yazar.
    /// KORUMANIN SINIRI: anahtar derlemenin içindedir — dosyayı Excel'le açmak isteyeni durdurur, derlemeyi çözüp anahtarı arayanı durdurmaz. Kayıt dosyaları (.slsave) bu biçimde değildir.
    /// Şifre saf C#'tır (platformun şifreleme kitaplığına bağlı değildir): Unity'de ve konsolda aynı sonucu verir.
    /// </summary>
    public static class GameDataFile
    {
        private const int MagicLen = 4, NonceLen = 12, HeaderLen = MagicLen + NonceLen;
        private static readonly byte[] Magic = { (byte)'S', (byte)'L', (byte)'D', (byte)'1' };
        private static readonly byte[] Key =
        {
            0x18, 0x7E, 0x5D, 0x5E, 0x63, 0x83, 0x78, 0xE0, 0x28, 0x2B, 0xC9, 0x2F, 0xF5, 0x55, 0x2D, 0x0F,
            0xDC, 0x98, 0xCA, 0x42, 0x70, 0xB3, 0xF7, 0xE1, 0x87, 0xCD, 0xB7, 0xF7, 0x80, 0x6F, 0xA6, 0x18,
        };

        /// <summary>Veri paketli mi (imzayla başlıyor mu).</summary>
        public static bool IsPacked(byte[] data) => data != null && data.Length >= HeaderLen && data[0] == Magic[0] && data[1] == Magic[1] && data[2] == Magic[2] && data[3] == Magic[3];
        public static bool IsPacked(string path)
        {
            var head = new byte[MagicLen]; int n;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) n = fs.Read(head, 0, MagicLen);
            return n == MagicLen && head[0] == Magic[0] && head[1] == Magic[1] && head[2] == Magic[2] && head[3] == Magic[3];
        }

        /// <summary>Düz içeriği paketler: GZip + ChaCha20. Aynı içerik aynı baytları verir (nonce içerikten).</summary>
        public static byte[] Pack(byte[] plain)
        {
            byte[] gz;
            using (var ms = new MemoryStream())
            {
                using (var z = new GZipStream(ms, CompressionLevel.Optimal, true)) z.Write(plain, 0, plain.Length);
                gz = ms.ToArray();
            }
            var nonce = NonceOf(plain);
            var res = new byte[HeaderLen + gz.Length];
            Buffer.BlockCopy(Magic, 0, res, 0, MagicLen); Buffer.BlockCopy(nonce, 0, res, MagicLen, NonceLen); Buffer.BlockCopy(gz, 0, res, HeaderLen, gz.Length);
            ChaCha20(Key, nonce, 1, res, HeaderLen, gz.Length);
            return res;
        }

        /// <summary>Paketi açar (düz içerik). Paket değilse ya da bozuksa InvalidDataException.</summary>
        public static byte[] Unpack(byte[] packed)
        {
            using (var z = OpenPacked(packed)) using (var ms = new MemoryStream()) { z.CopyTo(ms); return ms.ToArray(); }
        }

        private static Stream OpenPacked(byte[] packed)
        {
            if (!IsPacked(packed)) throw new InvalidDataException("paketli oyun dosyası değil (imza yok)");
            var nonce = new byte[NonceLen]; Buffer.BlockCopy(packed, MagicLen, nonce, 0, NonceLen);
            var body = new byte[packed.Length - HeaderLen]; Buffer.BlockCopy(packed, HeaderLen, body, 0, body.Length);
            ChaCha20(Key, nonce, 1, body, 0, body.Length);
            if (body.Length < 2 || body[0] != 0x1F || body[1] != 0x8B) throw new InvalidDataException("paketli oyun dosyası açılamadı (anahtar tutmuyor ya da dosya bozuk)");
            return new GZipStream(new MemoryStream(body, false), CompressionMode.Decompress);
        }

        /// <summary>Dosyayı metin olarak açar: paketliyse açarak, değilse olduğu gibi (UTF-8; BOM tanınır).</summary>
        public static TextReader OpenText(string path)
        {
            if (!IsPacked(path)) return new StreamReader(path, Encoding.UTF8, true);
            return new StreamReader(OpenPacked(File.ReadAllBytes(path)), Encoding.UTF8, true);
        }

        public static void WritePacked(string path, byte[] plain) => File.WriteAllBytes(path, Pack(plain));

        /// <summary>Nonce: içeriğin FNV-1a özeti (64 bit) ve uzunluğu — rastgele değil, içerikten: dosya yeniden üretilince aynı çıkar.</summary>
        private static byte[] NonceOf(byte[] plain)
        {
            ulong h = 14695981039346656037UL;
            unchecked { foreach (byte b in plain) { h ^= b; h *= 1099511628211UL; } }
            var n = new byte[NonceLen]; uint len = unchecked((uint)plain.Length);
            for (int i = 0; i < 8; i++) n[i] = (byte)(h >> (8 * i));
            for (int i = 0; i < 4; i++) n[8 + i] = (byte)(len >> (8 * i));
            return n;
        }

        // ---- ChaCha20 (RFC 8439): 256 bit anahtar, 96 bit nonce, 32 bit sayaç; şifreleme ve çözme aynı işlemdir (akışla XOR) ----
        private static uint Le32(byte[] b, int i) => (uint)(b[i] | b[i + 1] << 8 | b[i + 2] << 16 | b[i + 3] << 24);
        private static uint Rotl(uint v, int c) => (v << c) | (v >> (32 - c));
        private static void Quarter(uint[] x, int a, int b, int c, int d)
        {
            unchecked
            {
                x[a] += x[b]; x[d] = Rotl(x[d] ^ x[a], 16);
                x[c] += x[d]; x[b] = Rotl(x[b] ^ x[c], 12);
                x[a] += x[b]; x[d] = Rotl(x[d] ^ x[a], 8);
                x[c] += x[d]; x[b] = Rotl(x[b] ^ x[c], 7);
            }
        }
        private static void ChaCha20(byte[] key, byte[] nonce, uint counter, byte[] buf, int offset, int count)
        {
            var st = new uint[16]; var x = new uint[16]; var block = new byte[64];
            st[0] = 0x61707865; st[1] = 0x3320646E; st[2] = 0x79622D32; st[3] = 0x6B206574;
            for (int i = 0; i < 8; i++) st[4 + i] = Le32(key, 4 * i);
            st[12] = counter; st[13] = Le32(nonce, 0); st[14] = Le32(nonce, 4); st[15] = Le32(nonce, 8);
            int pos = 0;
            while (pos < count)
            {
                Array.Copy(st, x, 16);
                for (int r = 0; r < 10; r++)
                {
                    Quarter(x, 0, 4, 8, 12); Quarter(x, 1, 5, 9, 13); Quarter(x, 2, 6, 10, 14); Quarter(x, 3, 7, 11, 15);
                    Quarter(x, 0, 5, 10, 15); Quarter(x, 1, 6, 11, 12); Quarter(x, 2, 7, 8, 13); Quarter(x, 3, 4, 9, 14);
                }
                for (int i = 0; i < 16; i++) { uint v = unchecked(x[i] + st[i]); block[4 * i] = (byte)v; block[4 * i + 1] = (byte)(v >> 8); block[4 * i + 2] = (byte)(v >> 16); block[4 * i + 3] = (byte)(v >> 24); }
                int n = Math.Min(64, count - pos);
                for (int i = 0; i < n; i++) buf[offset + pos + i] ^= block[i];
                pos += n; st[12] = unchecked(st[12] + 1);
            }
        }
    }
}
