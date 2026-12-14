using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Data
{
    /// <summary>
    /// Personel dosyasının okuyucusu: FM27_Personel.dat (oyuncu dosyasının yanında, Unity'nin StreamingAssets klasöründe; paketli CSV — GameDataFile). Dosyayı konsolun <c>oyun-verisi</c> komutu
    /// FM27 verisinden (Data/Oyun/Personel.csv) üretir: FM27'nin gerçek teknik ekipleri ve scoutları, oyunun beş rolünde (tasarım §7.0, §3.3).
    /// Sütunlar (<see cref="Header"/>): ID, FM_UID, Name, Nation, BirthDate, Age, Role (Coach / GkCoach / FitnessCoach / Physio / Scout), Quality, 16 nitelik (StaffAttr sırası, 1–20),
    /// Wage (yıllık €), ContractEnd (sezon yılı; 0 = yok), Team (verideki kulübünün adı), Country, LeagueKey (kulübün oyun dosyasındaki lig anahtarı; kulüp oyun dosyasında değilse boş).
    /// Kalite dosyadan okunmaz, niteliklerden hesaplanır (Staff.QualityOf) — dosyadaki sütun bakmak içindir. Dosya yoksa dünya personelsiz kurulur (World.Staff boş → personel sistemi devre dışı).
    /// Dünya kurulurken bir kez yüklenir (WorldBuilder.Build'in çağıranı: GameBootstrap / konsol) ve herkes kulübüne bağlanır (Sim.StaffPool.Attach); kayıtta taşınır.
    /// </summary>
    public static class StaffCsvLoader
    {
        public const string FileName = "FM27_Personel.dat";
        public const string ColId = "ID", ColUid = "FM_UID", ColName = "Name", ColNation = "Nation", ColBirth = "BirthDate", ColAge = "Age", ColRole = "Role", ColQuality = "Quality",
            ColWage = "Wage", ColContractEnd = "ContractEnd", ColTeam = "Team", ColCountry = "Country", ColLeagueKey = "LeagueKey";

        /// <summary>Dosyanın sütunları, sırasıyla (oyun-verisi komutu bu sırayla yazar).</summary>
        public static string[] Header()
        {
            var h = new List<string> { ColId, ColUid, ColName, ColNation, ColBirth, ColAge, ColRole, ColQuality };
            foreach (StaffAttr a in Enum.GetValues(typeof(StaffAttr))) h.Add(a.ToString());
            h.AddRange(new[] { ColWage, ColContractEnd, ColTeam, ColCountry, ColLeagueKey });
            return h.ToArray();
        }

        /// <summary>Oyuncu dosyasının yanındaki personel dosyasının yolu.</summary>
        public static string PathBeside(string playerCsvPath) => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(playerCsvPath) ?? "", FileName);

        /// <summary>Dosyayı okuyup dünyaya ekler (varsa) ve herkesi kulübüne bağlar (Sim.StaffPool.Attach). Dönüş: okunan kişi sayısı (0 = dosya yok / boş).</summary>
        public static int LoadInto(World world, string path)
        {
            if (world == null || string.IsNullOrEmpty(path) || !File.Exists(path)) return 0;
            var list = Parse(CsvReader.ReadFile(path));
            world.Staff.Clear(); world.Staff.AddRange(list.OrderBy(s => s.Id));
            Sim.StaffPool.ModelWages(world);   // maaş kaliteden (GameConfig.StaffWageFromQuality): verideki maaş kulübün zenginliğini yansıtıyordu
            foreach (var c in world.Clubs) c.StaffIds.Clear();
            Sim.StaffPool.Attach(world);
            return world.Staff.Count;
        }

        public static List<Staff> Parse(IEnumerable<string[]> rows)
        {
            var result = new List<Staff>(); var seen = new HashSet<int>();
            string[] header = null; var idx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var attrs = (StaffAttr[])Enum.GetValues(typeof(StaffAttr)); int[] ai = null;
            foreach (var row in rows)
            {
                if (header == null)
                {
                    header = row; for (int i = 0; i < header.Length; i++) idx[header[i].Trim().TrimStart('\uFEFF')] = i;
                    ai = attrs.Select(a => idx.TryGetValue(a.ToString(), out int k) ? k : -1).ToArray();
                    continue;
                }
                string Get(string col) => idx.TryGetValue(col, out int i) && i < row.Length ? row[i].Trim() : "";
                int Int(string col) => int.TryParse(Get(col), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;
                long Long(string col) => long.TryParse(Get(col), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : 0;
                if (!Enum.TryParse(Get(ColRole), true, out StaffRole role)) continue;
                var s = new Staff
                {
                    Id = Int(ColId), Name = Get(ColName), Nation = Get(ColNation), Age = Int(ColAge), Role = role, Wage = Staff.RoundWage(Long(ColWage)), ContractUntil = Math.Max(0, Int(ColContractEnd)),
                    ClubName = Get(ColTeam), SourceCountry = Get(ColCountry), SourceLeagueKey = Get(ColLeagueKey),
                };
                if (s.Id <= 0 || string.IsNullOrEmpty(s.Name) || !seen.Add(s.Id)) continue;
                for (int k = 0; k < attrs.Length; k++)
                {
                    int v = ai[k] >= 0 && ai[k] < row.Length && int.TryParse(row[ai[k]].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) ? x : 0;
                    s.Attr[(int)attrs[k]] = Math.Max(1, Math.Min(20, v));
                }
                s.Quality = Staff.QualityOf(role, s.Attr);
                result.Add(s);
            }
            return result;
        }
    }
}
