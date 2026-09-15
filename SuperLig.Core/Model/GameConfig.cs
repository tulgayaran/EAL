using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace SuperLig.Core.Model
{
    /// <summary>
    /// Oyun ayarları (kolay değiştirilsin diye kodun dışında): <c>GameConfig.json</c> — Unity'de StreamingAssets, konsolda Data klasörü.
    /// Dosya yoksa ya da bir alan eksikse varsayılan kullanılır; oyun başında yüklenir (GameConfig.Load), her yer GameConfig.Current'ı okur.
    /// Buraya zamanla diğer ayar sabitleri de taşınır (eşikler, kura sayıları, sezon tarihleri…).
    /// </summary>
    [DataContract]
    public sealed class GameConfig
    {
        public const string FileName = "GameConfig.json";

        /// <summary>Herkese eşit başlangıç bütçesi (€). Test dönemi 900M.</summary>
        [DataMember(Order = 1)] public long StartingBudget = 900_000_000;

        /// <summary>Bütçe slider adımı (€).</summary>
        [DataMember(Order = 2)] public long BudgetStep = 500_000;

        // Kalem sınırları, toplamın yüzdesi (bkz. tasarım "Oyun başı bütçe dağılımı"). Kalan = nakit rezervi (maaş/işletme).
        [DataMember(Order = 10)] public double MainTeamMinPct = 10, MainTeamMaxPct = 60, MainTeamDefaultPct = 40;
        [DataMember(Order = 11)] public double FacilitiesMinPct = 5, FacilitiesMaxPct = 25, FacilitiesDefaultPct = 10;
        [DataMember(Order = 12)] public double StadiumMinPct = 0, StadiumMaxPct = 30, StadiumDefaultPct = 10;
        [DataMember(Order = 13)] public double ScoutMinPct = 2, ScoutMaxPct = 15, ScoutDefaultPct = 5;
        [DataMember(Order = 14)] public double CoachMinPct = 2, CoachMaxPct = 15, CoachDefaultPct = 5;
        [DataMember(Order = 15)] public double YouthMinPct = 10, YouthMaxPct = 20, YouthDefaultPct = 10;
        /// <summary>Kalan (nakit rezervi) en az bu yüzde (0 = tamamı dağıtılabilir).</summary>
        [DataMember(Order = 16)] public double ReserveMinPct = 0;

        // ---- Piyasa değeri (bonservis) — bkz. MarketValue. Transfermarkt ile kalibre edildi (9.848 eşleşen oyuncu, Haziran 2026). ----
        /// <summary>Tüm değerlere çarpan (1.0 = Transfermarkt ölçeği; 0.5 → her şey yarı fiyat). Bütçeye göre zorluk ayarı.</summary>
        [DataMember(Order = 20)] public double ValueScale = 1.0;
        /// <summary>CSV'de Transfermarkt değeri (TM_Value) varsa onu kullan; false → herkes formülle.</summary>
        [DataMember(Order = 21)] public bool UseTransfermarktValues = true;
        /// <summary>Formül: 25 yaş, orta saha, OVR 70 → bu değer (€).</summary>
        [DataMember(Order = 22)] public double ValueBaseAt70 = 2_300_000;
        /// <summary>Her OVR puanı değeri bu kadar çarpar (üstel).</summary>
        [DataMember(Order = 23)] public double ValuePerOvr = 1.24;
        /// <summary>Oyuncu başına deterministik gürültü ±%.</summary>
        [DataMember(Order = 24)] public double ValueNoisePct = 10;
        /// <summary>Yaş çarpanı, 17'den 37'ye (25 yaş = 1.00); 17 altı ilkini, 37 üstü sonuncuyu kullanır.</summary>
        [DataMember(Order = 25)] public double[] ValueAgeFactor = { 4.0, 4.0, 2.85, 2.45, 1.95, 1.55, 1.35, 1.20, 1.00, 0.89, 0.78, 0.66, 0.56, 0.44, 0.34, 0.27, 0.21, 0.14, 0.11, 0.08, 0.06 };
        /// <summary>Mevki çarpanı (kaleci = 1.00).</summary>
        [DataMember(Order = 26)] public double ValuePosGK = 1.00, ValuePosCB = 1.37, ValuePosFB = 1.27, ValuePosDM = 1.33, ValuePosCM = 1.33, ValuePosAM = 1.28, ValuePosWM = 1.22, ValuePosW = 1.33, ValuePosST = 1.47;

        // ---- U21 listesi ----
        [DataMember(Order = 30)] public int U21MaxAge = 21;
        /// <summary>U21 listesi: OVR bu değerin altında (Yamal gibi yıldızlar draft'ın konusu).</summary>
        [DataMember(Order = 31)] public int U21MaxOvr = 70;

        // ---- Kuruluş draft'ı (bkz. DraftGenerator) ----
        /// <summary>Her menajere sunulan liste büyüklüğü.</summary>
        [DataMember(Order = 40)] public int DraftListSize = 200;
        /// <summary>Bant alt sınırları (OVR): A herkese tam; B, C, D scout karışımıyla.</summary>
        [DataMember(Order = 41)] public int DraftBandA = 86, DraftBandB = 75, DraftBandC = 70, DraftBandD = 60;
        /// <summary>B/C/D karışımı (%): scout bütçesi min / standart / max iken; arada doğrusal ara değer.</summary>
        [DataMember(Order = 42)] public double[] DraftMixMin = { 25, 35, 40 };
        [DataMember(Order = 43)] public double[] DraftMixStd = { 34, 33, 33 };
        [DataMember(Order = 44)] public double[] DraftMixMax = { 55, 30, 15 };
        /// <summary>İstek listesi: en az / en çok oyuncu; liste dışından (arama) en çok kaç oyuncu; en az kaleci.</summary>
        [DataMember(Order = 45)] public int DraftWishMin = 25, DraftWishMax = 30, DraftWildcards = 5, DraftMinGoalkeepers = 2;

        /// <summary>Yüklü ayar (Load çağrılmadıysa varsayılanlar).</summary>
        public static GameConfig Current { get; private set; } = new GameConfig();

        /// <summary>Dosyadan yükler; yoksa varsayılanları kullanır ve (writeDefaultIfMissing) dosyayı yazar ki düzenlenebilsin. Yüklenen kaynağı döner.</summary>
        public static string Load(string path, bool writeDefaultIfMissing = true)
        {
            try
            {
                if (File.Exists(path))
                {
                    var ser = new DataContractJsonSerializer(typeof(GameConfig));
                    using var fs = File.OpenRead(path);
                    Current = (GameConfig)ser.ReadObject(fs) ?? new GameConfig();
                    return path;
                }
                Current = new GameConfig();
                if (writeDefaultIfMissing) Save(path);
                return "varsayılan (dosya yoktu" + (writeDefaultIfMissing ? ", yazıldı: " + path : "") + ")";
            }
            catch (Exception ex)
            {
                Current = new GameConfig();
                return "varsayılan (okunamadı: " + ex.Message + ")";
            }
        }

        public static void Save(string path)
        {
            var ser = new DataContractJsonSerializer(typeof(GameConfig));
            using var ms = new MemoryStream();
            using (var w = JsonReaderWriterFactory.CreateJsonWriter(ms, Encoding.UTF8, true, true, "  ")) { ser.WriteObject(w, Current); w.Flush(); }
            File.WriteAllText(path, Encoding.UTF8.GetString(ms.ToArray()), new UTF8Encoding(false));
        }

        public override string ToString() =>
            $"başlangıç bütçesi {Money.Format(StartingBudget)}; ana takım {MainTeamMinPct}–{MainTeamMaxPct}%, tesis {FacilitiesMinPct}–{FacilitiesMaxPct}%, stad {StadiumMinPct}–{StadiumMaxPct}%, scout {ScoutMinPct}–{ScoutMaxPct}%, coach {CoachMinPct}–{CoachMaxPct}%, U21 {YouthMinPct}–{YouthMaxPct}%, rezerv ≥ {ReserveMinPct}%";
    }
}
