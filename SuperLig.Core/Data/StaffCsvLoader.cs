using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Data
{
    /// <summary>
    /// Teknik ekip ve scout havuzu okuyucu: Staff.csv (oyuncu CSV'sinin yanında, Unity'nin StreamingAssets klasöründe; Data/Tools/make_staff.py üretir — adlar oyuncu veritabanından ülke ülke ad + soyad, nitelikler kalitenin
    /// etrafında; deterministik). Sütunlar: ID, Name, Nation, Age, Role (Coach / GkCoach / FitnessCoach / Scout), Quality, 15 nitelik (StaffAttr sırası), Wage (yıllık €). Dosya yoksa dünya
    /// personelsiz kurulur (World.Staff boş → personel sistemi devre dışı). Dünya kurulurken bir kez yüklenir (WorldBuilder.Build çağıranı: GameBootstrap / konsol); kayıtta taşınır.
    /// </summary>
    public static class StaffCsvLoader
    {
        public const string FileName = "Staff.csv";

        /// <summary>Oyuncu CSV'sinin yanındaki Staff.csv yolu.</summary>
        public static string PathBeside(string playerCsvPath) => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(playerCsvPath) ?? "", FileName);

        /// <summary>Dosyayı okuyup dünyaya ekler (varsa). Dönüş: okunan kişi sayısı (0 = dosya yok / boş).</summary>
        public static int LoadInto(World world, string path)
        {
            if (world == null || string.IsNullOrEmpty(path) || !File.Exists(path)) return 0;
            var list = Parse(CsvReader.ReadFile(path));
            world.Staff.Clear(); world.Staff.AddRange(list.OrderBy(s => s.Id));
            return world.Staff.Count;
        }

        public static List<Staff> Parse(IEnumerable<string[]> rows)
        {
            var result = new List<Staff>();
            string[] header = null; var idx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                if (header == null)
                {
                    header = row; for (int i = 0; i < header.Length; i++) idx[header[i].Trim().TrimStart('﻿')] = i;
                    continue;
                }
                string Get(string col) => idx.TryGetValue(col, out int i) && i < row.Length ? row[i].Trim() : "";
                int Int(string col) => int.TryParse(Get(col), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;
                long Long(string col) => long.TryParse(Get(col), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : 0;
                if (!Enum.TryParse(Get("Role"), true, out StaffRole role)) continue;
                var s = new Staff { Id = Int("ID"), Name = Get("Name"), Nation = Get("Nation"), Age = Int("Age"), Role = role, Quality = Int("Quality"), Wage = Long("Wage") };
                if (s.Id <= 0 || string.IsNullOrEmpty(s.Name)) continue;
                foreach (StaffAttr a in Enum.GetValues(typeof(StaffAttr))) s.Attr[(int)a] = Math.Max(0, Math.Min(20, Int(a.ToString())));
                result.Add(s);
            }
            return result;
        }
    }
}
