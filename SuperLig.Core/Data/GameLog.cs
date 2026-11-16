using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text;

namespace SuperLig.Core.Data
{
    /// <summary>
    /// Oyun günlüğü: her çalıştırmada sıfırlanan, bölüm başlıklı düz metin dosyası.
    /// Dünya kurulumu (veri, gruplar, kura, fikstür), komutlar, gün ilerlemeleri, ileride maç/transfer hesapları
    /// buraya yazılır. Amaç: "kod ne yaptı, neden?" sorusuna dosyadan bakabilmek.
    /// Start çağrılmadıysa tüm çağrılar sessizce yok sayılır (çekirdek Unity'siz de çalışır).
    /// </summary>
    public static class GameLog
    {
        private static readonly CultureInfo Tr = new CultureInfo("tr-TR");   // ı/İ doğru büyüsün
        private static StreamWriter _w;
        private static int _section;
        private static int _sub;
        public static string Path { get; private set; }
        public static bool IsOpen => _w != null;

        /// <summary>Dosyayı sıfırlar ve başlık yazar. Her run'da bir kez çağrılır.</summary>
        public static void Start(string path, string title)
        {
            Close();
            var dir = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            // Bir önceki günlük silinmez: <ad>-prev.log olarak saklanır (ağ oturumundan sonra tek oyunculu açılış eski günlüğü eziyordu, inceleme yapılamıyordu)
            try { if (File.Exists(path)) { string prev = System.IO.Path.Combine(dir ?? "", System.IO.Path.GetFileNameWithoutExtension(path) + "-prev" + System.IO.Path.GetExtension(path)); if (File.Exists(prev)) File.Delete(prev); File.Move(path, prev); } } catch { }
            _w = new StreamWriter(path, false, new UTF8Encoding(false)) { AutoFlush = true };
            Path = path; _section = 0; _sub = 0;
            _w.WriteLine(new string('═', 78));
            _w.WriteLine($" {title}");
            _w.WriteLine($" Başlangıç: {DateTime.Now:dd.MM.yyyy HH:mm:ss}");
            _w.WriteLine(new string('═', 78));
        }

        public static void Close()
        {
            if (_w == null) return;
            _w.WriteLine();
            _w.WriteLine($"— günlük kapandı {DateTime.Now:HH:mm:ss} —");
            _w.Dispose(); _w = null;
            if (_ai != null) { _ai.Dispose(); _ai = null; }
            if (_fam != null) { _fam.Dispose(); _fam = null; }
        }

        private static StreamWriter _fam;
        /// <summary>Taktik aşinalığı günlüğü (GEÇİCİ ölçüm günlüğü — karar: kazanç ve düşme değerleri ayarlanırken gelişim dosyadan izlenir): ana günlüğün yanındaki "<ad>-Familiarity.log".
        /// Aşinalık her değiştiğinde (antrenman seansı, maç, gün sonu düşmesi) bir satır: tarih · kulüp · olay · üç alanın bütün değerleri. Dosya çalıştırmalar arasında SİLİNMEZ (sona eklenir — haftalar
        /// boyunca gelişim görülsün); GameConfig.FamLog kapalıysa yazılmaz. Ana günlük açık değilse yok sayılır.</summary>
        public static void Familiarity(string text)
        {
            if (_w == null || !SuperLig.Core.Model.GameConfig.Current.FamLog) return;
            try
            {
                if (_fam == null)
                {
                    string dir = System.IO.Path.GetDirectoryName(Path) ?? "";
                    string fp = System.IO.Path.Combine(dir, System.IO.Path.GetFileNameWithoutExtension(Path) + "-Familiarity" + System.IO.Path.GetExtension(Path));
                    _fam = new StreamWriter(fp, true, new UTF8Encoding(false)) { AutoFlush = true };
                    _fam.WriteLine();
                    _fam.WriteLine($"— taktik aşinalığı günlüğü · oturum {DateTime.Now:dd.MM.yyyy HH:mm:ss} — tarih · kulüp · olay · Formation / Style / Mentality değerleri");
                }
                _fam.WriteLine(text);
            }
            catch { }
        }

        private static StreamWriter _ai;
        /// <summary>Yapay zekâ taktik günlüğü: ana günlüğün yanındaki "<ad>-AI.log" dosyası (ana günlük açıksa; ilk satırda açılır, Close ile kapanır). Her lig maçından önce yapay zekâ kulübünün diziliş / stil / mentalite / talimat seçimi tek satır (AiTactics.Prepare).</summary>
        public static void Ai(string text)
        {
            if (_w == null) return;
            try
            {
                if (_ai == null)
                {
                    string dir = System.IO.Path.GetDirectoryName(Path) ?? "";
                    string ap = System.IO.Path.Combine(dir, System.IO.Path.GetFileNameWithoutExtension(Path) + "-AI" + System.IO.Path.GetExtension(Path));
                    _ai = new StreamWriter(ap, false, new UTF8Encoding(false)) { AutoFlush = true };
                    _ai.WriteLine($"Yapay zekâ taktik günlüğü — lig maçları, maç öncesi hazırlık (AiTactics.Prepare) · {DateTime.Now:dd.MM.yyyy HH:mm:ss}");
                    _ai.WriteLine("tarih · hafta · kulüp (ev/dep) v rakip · diziliş · stil (sezon stili; olasılıklar GP/CP/WP/CA) · mentalite (g = Best11 farkı + ev + karakter + tablo) · dinlenme eşiği · talimatlar");
                }
                _ai.WriteLine(text);
            }
            catch { }
        }

        /// <summary>Ana bölüm: "1. VERİ YÜKLEME" gibi numaralı başlık.</summary>
        public static void Section(string title)
        {
            if (_w == null) return;
            _section++; _sub = 0;
            _w.WriteLine();
            _w.WriteLine($"{_section}. {title.ToUpper(Tr)}");
            _w.WriteLine(new string('─', 78));
        }

        /// <summary>Alt bölüm: "1.2 Kura — ÜST grup" gibi.</summary>
        public static void Sub(string title)
        {
            if (_w == null) return;
            _sub++;
            _w.WriteLine();
            _w.WriteLine($"{_section}.{_sub} {title}");
        }

        public static void Line(string text = "")
        {
            if (_w == null) return;
            _w.WriteLine("   " + text);
        }

        public static void Lines(IEnumerable<string> lines)
        {
            foreach (var l in lines) Line(l);
        }

        /// <summary>Zaman damgalı olay satırı (komutlar, gün ilerlemesi).</summary>
        public static void Event(DateTime gameDate, string text)
        {
            if (_w == null) return;
            _w.WriteLine($"   [{gameDate:dd.MM.yyyy}] {text}");
        }

        /// <summary>Hizalı tablo. rightAlign: sayısal sütunlar sağa yaslanır.</summary>
        public static void Table(string[] header, IEnumerable<string[]> rows, bool[] rightAlign = null)
        {
            if (_w == null) return;
            var data = rows.ToList();
            int n = header.Length;
            var width = new int[n];
            for (int i = 0; i < n; i++)
                width[i] = Math.Max(header[i].Length, data.Count == 0 ? 0 : data.Max(r => i < r.Length ? (r[i] ?? "").Length : 0));
            string Fmt(string[] r)
            {
                var sb = new StringBuilder("   ");
                for (int i = 0; i < n; i++)
                {
                    string v = i < r.Length ? (r[i] ?? "") : "";
                    bool right = rightAlign != null && i < rightAlign.Length && rightAlign[i];
                    sb.Append(right ? v.PadLeft(width[i]) : v.PadRight(width[i]));
                    if (i < n - 1) sb.Append("  ");
                }
                return sb.ToString().TrimEnd();
            }
            _w.WriteLine(Fmt(header));
            _w.WriteLine("   " + string.Join("  ", width.Select(w => new string('-', w))));
            foreach (var r in data) _w.WriteLine(Fmt(r));
        }
    }
}
