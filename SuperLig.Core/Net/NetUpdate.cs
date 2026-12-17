using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SuperLig.Core.Net
{
    /// <summary>
    /// GÜNCELLEMEYİ HOST VERİR (karar; tasarım §10.6). Oyunun kurulu klasörü (Windows build'i: SuperLig.exe, SuperLig_Data, …) bir DOSYA LİSTESİYLE (Manifest: göreli yol, boy, SHA-256) tanımlanır;
    /// listenin parmak izi (<see cref="Fingerprint"/>) iki kurulumun aynı olup olmadığını söyler. İstemci Hello'nun sonuna güncelleyici sürümünü, oyun sürümünü ve kendi parmak izini ekler; host'un parmak izi farklıysa
    /// host katılım yerine GÜNCELLEME ÖNERİR (Msg.UpdateOffer: host'un sürümü, protokolü, zorunlu mu, dosya listesi). İstemci kendi listesiyle karşılaştırıp yalnız eksik ya da farklı dosyaları ister (UpdateGet);
    /// host onları arka plan iş parçacığında parça parça gönderir (UpdateFile, ChunkSize), bitince UpdateDone. İstemci dosyaları kurulum klasörünün içindeki <see cref="StageDir"/> klasörüne yazar ve her dosyanın
    /// özetini doğrular; oyun kapanınca komut dosyası (Windows <see cref="Script"/>, Mac <see cref="MacScript"/>) dosyaları yerine taşır ve oyunu yeniden açar — açık oyun kendi dosyalarının üstüne yazamaz.
    ///
    /// İKİ PLATFORM: Windows kurulumu SuperLig.exe'nin klasörüdür; Mac kurulumu SuperLig.app paketidir (yollar "Contents/…"). Host her platform için ayrı kaynak tutar ve katılanın platformuna göre verir:
    /// kendi kurulumu + (Windows host'ta) build klasörünün yanındaki "&lt;klasör&gt;_Mac" klasöründeki .app (<see cref="MacRoot"/>). Mac kaynağının sürümü Info.plist'ten okunur (<see cref="BundleVersion"/>).
    ///
    /// DONDURULMUŞ BİÇİM (karar): güncelleme mesajlarının (UpdateOffer, UpdateGet, UpdateFile, UpdateDone) numaraları ve biçimi ASLA DEĞİŞMEZ; Hello'nun güncelleme eki yalnız SONA EKLENEREK büyür
    /// (<see cref="Updater"/> 1: oyun sürümü + parmak izi · 2: + platform) — eski bir istemci yeni host'tan güncelleme alabilsin diye. Güncelleme yolu bozulursa herkes yine elle kurar.
    /// Liste dışı: <see cref="StageDir"/>, komut dosyaları, ".log" / ".tmp" / ".DS_Store" dosyaları ve adı "_DoNotShip" ile biten klasörler. Yollar NFC biçimindedir (Mac'te Türkçe harfli dosya adları aynı yolu versin).
    /// Host'taki fazla dosyayı istemci almaz; istemcideki fazla dosya silinmez.
    /// </summary>
    public static class NetUpdate
    {
        /// <summary>GÜNCELLEME ASKIDA (karar): false iken oyun kurulumun dosya listesini çıkarmaz (GameBootstrap.LocalBuild null), istemci Hello'ya güncelleme ekini koymaz, host güncelleme önermez —
        /// her sürüm herkese elle kurulur; protokolü tutmayan katılan reddedilir. true: aşağıdaki düzen çalışır.</summary>
        public static readonly bool Enabled = false;
        /// <summary>Güncelleme el sıkışmasının sürümü (Hello eki; yalnız sona eklenerek artar): 1 oyun sürümü + parmak izi · 2 + platform.</summary>
        public const int Updater = 2;
        /// <summary>Platform adları (Hello eki; Updater 1'de platform yok = Windows).</summary>
        public const string PlatformWindows = "win", PlatformMac = "mac";
        /// <summary>Platformun ekrandaki adı (ret mesajları).</summary>
        public static string PlatformName(string p) => p == PlatformMac ? "Mac" : "Windows";
        /// <summary>İnen dosyaların bekletildiği klasör (kurulum klasörünün içinde).</summary>
        public const string StageDir = "_update";
        /// <summary>Dosyaları yerine koyup oyunu yeniden açan komut dosyası (kurulum klasöründe; iş bitince kendini siler).</summary>
        public const string ScriptName = "SuperLig_Update.cmd";
        /// <summary>Mac'teki komut dosyası (SuperLig.app paketinin içinde; iş bitince kendini siler).</summary>
        public const string MacScriptName = "SuperLig_Update.sh";
        /// <summary>Bir UpdateFile çerçevesindeki en çok bayt — yavaş bağlantıda da bir çerçeve kalp atışı süresini aşmasın (yalnız ağ).</summary>
        public const int ChunkSize = 256 * 1024;
        /// <summary>Kabul edilen en büyük güncelleme (bayt) — bozuk ya da kötü niyetli listeye karşı sınır.</summary>
        public const long MaxTotal = 8L * 1024 * 1024 * 1024;

        public sealed class Entry
        {
            public string Path;   // kuruluma göre, '/' ayraçlı
            public long Size;
            public string Hash;   // SHA-256, küçük harf onaltılık
            internal string Local;   // bu bilgisayardaki tam yol (ağa gitmez; NFC yol diskteki addan farklı yazılmış olabilir)
        }

        // ---------- Dosya listesi ----------

        /// <summary>Kurulum klasörünün dosya listesi (yola göre sıralı). cache: yol → (boy, değişme zamanı, özet) — boy ve zaman tutan dosyanın özeti yeniden hesaplanmaz.</summary>
        public static List<Entry> Build(string root, Dictionary<string, (long size, long ticks, string hash)> cache = null)
        {
            var list = new List<Entry>();
            root = System.IO.Path.GetFullPath(root);
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                string rel = Rel(root, file).Normalize(NormalizationForm.FormC);
                if (Excluded(rel)) continue;
                var fi = new FileInfo(file);
                long ticks = fi.LastWriteTimeUtc.Ticks;
                string hash = cache != null && cache.TryGetValue(rel, out var c) && c.size == fi.Length && c.ticks == ticks ? c.hash : HashFile(file);
                list.Add(new Entry { Path = rel, Size = fi.Length, Hash = hash, Local = file });
            }
            list.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
            return list;
        }

        /// <summary>Liste dışı mı: bekletme klasörü, komut dosyaları, günlük ve geçici dosyalar, Finder'ın .DS_Store'u, "_DoNotShip" klasörleri.</summary>
        public static bool Excluded(string rel)
        {
            var parts = rel.Split('/');
            if (parts[0].Equals(StageDir, StringComparison.OrdinalIgnoreCase)) return true;
            if (rel.Equals(ScriptName, StringComparison.OrdinalIgnoreCase) || rel.Equals(MacScriptName, StringComparison.OrdinalIgnoreCase)) return true;
            if (rel.EndsWith(".log", StringComparison.OrdinalIgnoreCase) || rel.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) return true;
            if (parts[parts.Length - 1].Equals(".DS_Store", StringComparison.OrdinalIgnoreCase)) return true;
            for (int i = 0; i < parts.Length - 1; i++) if (parts[i].EndsWith("_DoNotShip", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static string Rel(string root, string file)
        {
            string r = file.Substring(root.Length).TrimStart(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
            return r.Replace('\\', '/');
        }

        public static string HashFile(string file)
        {
            using var sha = SHA256.Create();
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
            return Hex(sha.ComputeHash(fs));
        }

        private static string Hex(byte[] b)
        {
            var sb = new StringBuilder(b.Length * 2);
            foreach (var x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }

        /// <summary>Listenin parmak izi: yol, boy ve özetlerin SHA-256'sı. Aynı dosyalar → aynı iz.</summary>
        public static string Fingerprint(List<Entry> m)
        {
            using var sha = SHA256.Create();
            var sb = new StringBuilder();
            foreach (var e in m) sb.Append(e.Path).Append('\n').Append(e.Size).Append('\n').Append(e.Hash).Append('\n');
            return Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString())));
        }

        /// <summary>Host listesindeki, yerelde olmayan ya da özeti farklı dosyalar (yol sırasıyla).</summary>
        public static List<Entry> Needed(List<Entry> host, List<Entry> local)
        {
            var mine = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (local != null) foreach (var e in local) mine[e.Path] = e.Hash;
            return host.Where(e => !mine.TryGetValue(e.Path, out var h) || h != e.Hash).ToList();
        }

        /// <summary>Güvenli göreli yol mu: boş değil, kök değil, sürücü harfi ya da ".." yok, liste dışı değil. İstemci host'un listesindeki her yolu yazmadan önce bununla denetler.</summary>
        public static bool SafePath(string rel)
        {
            if (string.IsNullOrEmpty(rel) || rel.Length > 400) return false;
            if (rel.StartsWith("/") || rel.StartsWith("\\") || rel.Contains(":") || rel.Contains("\\")) return false;
            foreach (var p in rel.Split('/')) if (p.Length == 0 || p == "." || p == "..") return false;
            if (rel.IndexOfAny(System.IO.Path.GetInvalidPathChars()) >= 0) return false;
            return !Excluded(rel);
        }

        public static void Write(BinaryWriter w, List<Entry> m)
        {
            w.Write(m.Count);
            foreach (var e in m) { w.Write(e.Path); w.Write(e.Size); w.Write(e.Hash); }
        }

        public static List<Entry> Read(BinaryReader r)
        {
            int n = r.ReadInt32(); if (n < 0 || n > 1_000_000) throw new InvalidDataException("dosya sayısı " + n);
            var list = new List<Entry>(n);
            for (int i = 0; i < n; i++) list.Add(new Entry { Path = r.ReadString(), Size = r.ReadInt64(), Hash = r.ReadString() });
            return list;
        }

        // ---------- Özet önbelleği (kurulum klasörünün dışında; Unity'de persistentDataPath) ----------

        public static Dictionary<string, (long size, long ticks, string hash)> LoadCache(string file)
        {
            var d = new Dictionary<string, (long, long, string)>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (string.IsNullOrEmpty(file) || !File.Exists(file)) return d;
                foreach (var line in File.ReadAllLines(file, Encoding.UTF8))
                {
                    var p = line.Split(new[] { '|' }, 4); if (p.Length < 4) continue;
                    if (long.TryParse(p[0], out long s) && long.TryParse(p[1], out long t)) d[p[3]] = (s, t, p[2]);
                }
            }
            catch { }
            return d;
        }

        public static void SaveCache(string file, string root, List<Entry> m)
        {
            try
            {
                if (string.IsNullOrEmpty(file)) return;
                var sb = new StringBuilder();
                foreach (var e in m)
                {
                    long ticks = new FileInfo(e.Local ?? System.IO.Path.Combine(root, e.Path)).LastWriteTimeUtc.Ticks;
                    sb.Append(e.Size).Append('|').Append(ticks).Append('|').Append(e.Hash).Append('|').Append(e.Path).Append('\n');
                }
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file));
                File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        // ---------- Kurulum (host'ta kaynak, istemcide kendi kurulumu) ----------

        /// <summary>Bir kurulum klasörü ve dosya listesi — arka planda hesaplanır (ilk seferde birkaç saniye; sonra önbellekten). Hazır değilken Manifest null.</summary>
        public sealed class Source
        {
            public string Root { get; }
            /// <summary>Kurulumun platformu (<see cref="PlatformWindows"/> / <see cref="PlatformMac"/>).</summary>
            public string Platform { get; }
            /// <summary>Mac kaynağında Info.plist'teki sürüm (host bununla eski Mac kopyasını tanır); Windows'ta null.</summary>
            public string Version { get; private set; }
            public List<Entry> Manifest { get; private set; }
            public string Fingerprint { get; private set; }
            public string Error { get; private set; }
            public bool Ready => Manifest != null;
            private readonly Task _task;

            public Source(string root, string cacheFile, string platform = PlatformWindows)
            {
                Root = System.IO.Path.GetFullPath(root); Platform = platform ?? PlatformWindows;
                _task = Task.Run(() =>
                {
                    try
                    {
                        if (Platform == PlatformMac) Version = BundleVersion(Root);
                        var m = Build(Root, LoadCache(cacheFile));
                        SaveCache(cacheFile, Root, m);
                        Fingerprint = NetUpdate.Fingerprint(m);
                        Manifest = m;
                    }
                    catch (Exception ex) { Error = ex.Message; }
                });
            }

            /// <summary>Liste hazır olana kadar bekler (en çok ms); hazırsa true.</summary>
            public bool Wait(int ms) { try { _task.Wait(ms); } catch { } return Ready; }
        }

        /// <summary>Windows host'un Mac kaynağı: build klasörünün yanındaki "&lt;klasör&gt;_Mac" klasöründeki tek .app paketi (D:\EAL → D:\EAL_Mac\SuperLig.app); yoksa null.</summary>
        public static string MacRoot(string winRoot)
        {
            try
            {
                string dir = System.IO.Path.GetFullPath(winRoot).TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar) + "_Mac";
                if (!Directory.Exists(dir)) return null;
                var apps = Directory.GetDirectories(dir, "*.app");
                return apps.Length == 1 ? apps[0] : null;
            }
            catch { return null; }
        }

        /// <summary>Mac paketinin sürümü (Contents/Info.plist → CFBundleShortVersionString; Unity'nin bundleVersion'ı); okunamazsa null.</summary>
        public static string BundleVersion(string appRoot)
        {
            try
            {
                string plist = System.IO.Path.Combine(appRoot, "Contents", "Info.plist");
                if (!File.Exists(plist)) return null;
                var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(plist), @"<key>\s*CFBundleShortVersionString\s*</key>\s*<string>\s*([^<]*?)\s*</string>");
                return m.Success ? m.Groups[1].Value : null;
            }
            catch { return null; }
        }

        // ---------- Yerine koyma ----------

        /// <summary>Windows komut dosyası: pid süreci kapanana kadar bekler, <see cref="StageDir"/>'deki dosyaları kurulum klasörüne taşır (robocopy /MOVE), oyunu (exe) yeniden açar ve kendini siler.
        /// Taşıma başarısız olursa pencere açık kalır ve ne yapılacağını söyler.</summary>
        public static string Script(int pid, string exe)
        {
            var sb = new StringBuilder();
            sb.Append("@echo off\r\n");
            sb.Append("cd /d \"%~dp0\"\r\n");
            sb.Append(":wait\r\n");
            sb.Append($"tasklist /FI \"PID eq {pid}\" /NH 2>NUL | find \" {pid} \" >NUL\r\n");
            sb.Append("if not errorlevel 1 (\r\n  ping -n 2 127.0.0.1 >NUL\r\n  goto wait\r\n)\r\n");
            sb.Append($"robocopy \"{StageDir}\" \".\" /E /MOVE /R:10 /W:1 /NFL /NDL /NJH /NJS /NP >NUL\r\n");
            sb.Append("if errorlevel 8 (\r\n");
            sb.Append($"  echo The update could not be copied. Copy everything in the {StageDir} folder into this folder by hand, then start the game.\r\n");
            sb.Append("  pause\r\n  exit /b 1\r\n)\r\n");
            sb.Append($"start \"\" \"{exe}\"\r\n");
            sb.Append("(goto) 2>nul & del \"%~f0\"\r\n");
            return sb.ToString();
        }

        /// <summary>Mac komut dosyası (SuperLig.app paketinin içinde; /bin/sh ile çalıştırılır): önce kendini arka plana alır, pid süreci kapanana kadar bekler, <see cref="StageDir"/>'i pakete
        /// katar (ditto), bekletme klasörünü siler, Contents/MacOS'taki dosyalara çalıştırma izni verir, karantina işaretini kaldırır, kendini siler ve oyunu yeniden açar. Kopyalama olmazsa uyarı penceresi.</summary>
        public static string MacScript(int pid)
        {
            var sb = new StringBuilder();
            sb.Append("#!/bin/sh\n");
            sb.Append("if [ \"$1\" != \"run\" ]; then nohup /bin/sh \"$0\" run >/dev/null 2>&1 & exit 0; fi\n");
            sb.Append("cd \"$(dirname \"$0\")\" || exit 1\n");
            sb.Append("APP=\"$(pwd)\"\n");
            sb.Append($"while kill -0 {pid} 2>/dev/null; do sleep 1; done\n");
            sb.Append($"if ditto \"{StageDir}\" \".\"; then\n");
            sb.Append($"  rm -rf \"{StageDir}\"\n");
            sb.Append("else\n");
            sb.Append($"  osascript -e 'display alert \"SuperLig\" message \"The update could not be copied. Open SuperLig.app with Show Package Contents, copy everything in the {StageDir} folder into it by hand, then start the game.\"' >/dev/null 2>&1\n");
            sb.Append("  exit 1\n");
            sb.Append("fi\n");
            sb.Append("chmod +x Contents/MacOS/* 2>/dev/null\n");
            sb.Append("xattr -cr \"$APP\" 2>/dev/null\n");
            sb.Append("rm -f \"$0\"\n");
            sb.Append("open \"$APP\"\n");
            return sb.ToString();
        }

        /// <summary>Bayt sayısının kısa yazımı ("18.0 MB").</summary>
        public static string Size(long bytes)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return bytes >= 1024L * 1024 * 1024 ? (bytes / (1024.0 * 1024 * 1024)).ToString("0.0", inv) + " GB" : bytes >= 1024 * 1024 ? (bytes / (1024.0 * 1024)).ToString("0.0", inv) + " MB" : Math.Max(1, bytes / 1024) + " KB";
        }
    }
}
