using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Data
{
    /// <summary>
    /// Oyunun oyuncu dosyasını okur: FM27_Oyun.dat (paketli CSV — GameDataFile; biçim "FM27"). Dosyayı konsolun <c>oyun-verisi</c> komutu FM27 verisinden (Data/Oyun) üretir (tasarım §3.3).
    /// Bir satır bir oyuncudur: kimlik, kulüp, kademe (A takım / alt takım) ve lig, FM'in 47 niteliği (ham ölçek 1–100), 13 gizli nitelik (1–20), mevki puanları, CA / PA, değer, maaş, sözleşme bitişi.
    /// Oyuncuları ve kulüpleri World'e ekler. Kulüp numaraları deterministiktir (LeagueKey + Team sıralı).
    ///   Kapsam       dosya seçilebilir bütün liglerin kulüplerini taşır; hangi kulüplerin yükleneceğini çağıran söyler (include: lig anahtarı + kulüp adı → yüklensin mi;
    ///                WorldBuilder kurulumda seçilen ligleri, zorunlu ligleri ve kupa kulüplerini yükler). include verilmezse dosyanın hepsi yüklenir.
    ///   Kademe       Squad sütunu "A" olan oyuncu kulübün A takımına, "B" olan kulübün U21 kadrosuna (Club.YouthPlayerIds — FM'deki alt takımı) girer.
    ///   Nitelikler   ham değer iç ölçeğe Attributes.FromFmRaw ile çevrilir (ekrandaki sayı FM'dekiyle aynıdır); 47 niteliğin hepsi her oyuncuda doludur.
    ///   OVR          CA'dan: RatingCalculator.OvrFromCa. Niteliklerden hesaplanan OVR ile farkı oyuncunun kişisel düzeltmesine yazılır (Player.OvrAdjust),
    ///                böylece oyun başında OVR tam olarak CA'nın karşılığıdır; gelişim ve gerileme niteliklerden gelir.
    ///   Potansiyel   PA'dan, aynı çevirmeyle (OVR'dan küçük olamaz).
    ///   Ayak         güçlü ayak = puanı yüksek olan (eşitse sağ); zayıf ayak yıldızı = (zayıf ayağın puanı + 3) / 4 → 1–5.
    ///   Değer        formülden (MarketValue; karar — dosyanın Value sütunu okunur ama kullanılmaz): dünyanın oyuncularına dünya kurulurken, U18 listesinin gençlerine burada atanır.
    ///   Maaş         dosyadaki sayı (€, yıllık). Boş olan dünya kurulurken formülden gelir (WageModel).
    /// </summary>
    public static class PlayerCsvLoader
    {
        /// <summary>Oyunun oyuncu dosyası (Unity'nin StreamingAssets klasöründe; tek kopya — konsol da oradan okur). Paketlidir: sıkıştırılmış ve şifreli (GameDataFile); içeriği CSV'dir.</summary>
        public const string GameFileName = "FM27_Oyun.dat";
        /// <summary>"Format" sütununun değeri.</summary>
        public const string FormatTag = "FM27";

        public const string ColFormat = "Format", ColId = "ID", ColUid = "FM_UID", ColName = "Name", ColBirth = "BirthDate", ColAge = "Age", ColNation = "Nation", ColHeight = "Height",
            ColLeftFoot = "LeftFoot", ColRightFoot = "RightFoot", ColPosition = "Position", ColTeam = "Team", ColSquad = "Squad", ColLeague = "League", ColCountry = "Country", ColLeagueKey = "LeagueKey",
            ColCa = "CA", ColPa = "PA", ColValue = "Value", ColValueSource = "ValueSource", ColWage = "Wage", ColContractEnd = "ContractEnd", ColTraits = "Traits";
        /// <summary>ValueSource sütunu: değer FM'in kaydından mı ("FM"), yoksa benzer oyunculardan tahmin mi ("est" — kayıtta değeri yazılmamış oyuncu).</summary>
        public const string ValueFromFm = "FM", ValueEstimated = "est";
        /// <summary>Squad sütunu: A takım ("A") ya da alt takım ("B" — kulübün U21 kadrosu olur).</summary>
        public const string SquadFirst = "A", SquadYouth = "B";

        /// <summary>Dosyanın sütunları, sırasıyla: kimlik sütunları, 47 nitelik (AttrInfo.Name), 13 gizli nitelik (HiddenInfo.Name). oyun-verisi komutu bu sırayla yazar.</summary>
        public static string[] Header()
        {
            var h = new List<string>
            {
                ColFormat, ColId, ColUid, ColName, ColBirth, ColAge, ColNation, ColHeight, ColLeftFoot, ColRightFoot, ColPosition, Rating.PositionRatingGen.CsvColumn,
                ColTeam, ColSquad, ColLeague, ColCountry, ColLeagueKey, ColCa, ColPa, ColValue, ColValueSource, ColWage, ColContractEnd, ColTraits
            };
            foreach (Attr a in Enum.GetValues(typeof(Attr))) h.Add(AttrInfo.Name(a));
            foreach (var x in HiddenInfo.All) h.Add(HiddenInfo.Name(x));
            return h.ToArray();
        }

        public sealed class LoadReport
        {
            public int Players, Clubs, Leagues, SkippedRows;
            /// <summary>Alt takım oyuncuları (kulüplerin U21 kadrosuna giren; Players'ın içinde) ve kapsam dışı kaldığı için yüklenmeyen satırlar (seçilmeyen ligler).</summary>
            public int YouthPlayers, FilteredRows;
            /// <summary>Değeri, maaşı ve sözleşme bitişi dosyadan gelen oyuncu sayıları (kalanlara dünya kurulurken formül / kura).</summary>
            public int ValuesLoaded, ValuesEstimated, WagesLoaded, ContractsLoaded;
            public List<string> Warnings { get; } = new List<string>();
            public override string ToString() => $"{Players} oyuncu (A takım {Players - YouthPlayers}, alt takım {YouthPlayers}), {Clubs} kulüp, {Leagues} lig; kapsam dışı satır {FilteredRows}, atlanan satır {SkippedRows}; değer FM'den {ValuesLoaded} + tahmin {ValuesEstimated}, maaş FM'den {WagesLoaded}, sözleşme bitişi FM'den {ContractsLoaded}";
        }

        /// <summary>Zayıf ayağın FM puanı (1–20) → yıldız (1–5): 1–4 → 1 · 5–8 → 2 · 9–12 → 3 · 13–16 → 4 · 17–20 → 5.</summary>
        public static int WeakFootStars(int weakRating) => Math.Max(1, Math.Min(5, (weakRating + 3) / 4));

        /// <param name="include">Lig anahtarı + kulüp adı → kulüp yüklensin mi. null: dosyanın bütün kulüpleri.</param>
        public static LoadReport Load(World world, IEnumerable<string[]> rows, Func<string, string, bool> include = null) => LoadCore(world, rows, include, false);

        /// <summary>U18 LİSTESİNİN DOSYASI (karar; tasarım §8 "Yıllık genç girişi"): FM27_U18.dat — oyuncu dosyasının yanında, aynı biçimde (paketli CSV, aynı sütunlar); konsolun
        /// <c>oyun-verisi</c> komutu Data/Oyun/U18.csv'den üretir. Kulübü oyun dosyasında olmayan oyuncuda lig alanları boştur.</summary>
        public const string AcademyFileName = "FM27_U18.dat";
        public static string AcademyPathBeside(string playerFilePath) => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(playerFilePath) ?? "", AcademyFileName);

        /// <summary>U18 listesini okur: oyuncular dünyaya GİRMEZ, giriş yıllarıyla World.Academy'ye konur (yıl = doğum yılı + GameConfig.U18IntakeAge, en erken ilk sezon geçişi).
        /// Oyuncunun kulübü dünyadaysa (lig anahtarı + ad; lig anahtarı dünya kurulurken değişen kulüpte ülke + ad) ClubId'si yazılır; insan kulüplerine bağlanmaz.
        /// Raporda Players = okunan genç, YouthPlayers = kulübü dünyada olan.</summary>
        public static LoadReport LoadAcademy(World world, IEnumerable<string[]> rows) => LoadCore(world, rows, null, true);

        /// <summary>Dosya varsa U18 listesini yükler (dünya kurulduktan sonra çağrılır — personel dosyası gibi). Dönüş: okunan genç sayısı (0 = dosya yok / boş: genç girişi olmaz).</summary>
        public static int LoadAcademyInto(World world, string path)
        {
            if (world == null || string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return 0;
            return LoadAcademy(world, CsvReader.ReadFile(path)).Players;
        }

        private static int BirthYear(string date)
        {
            date = (date ?? "").Trim();
            return date.Length >= 4 && int.TryParse(date.Substring(0, 4), NumberStyles.Integer, CultureInfo.InvariantCulture, out int y) ? y : 0;
        }

        private static LoadReport LoadCore(World world, IEnumerable<string[]> rows, Func<string, string, bool> include, bool academy)
        {
            var report = new LoadReport();
            using var e = rows.GetEnumerator();
            if (!e.MoveNext()) throw new InvalidOperationException("CSV boş");
            var header = e.Current;
            var col = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < header.Length; i++) col[header[i].Trim()] = i;

            int Idx(string name) => col.TryGetValue(name, out var i) ? i : throw new InvalidOperationException($"CSV sütunu yok: {name} (dosya {GameFileName} biçiminde değil; konsolun oyun-verisi komutu üretir)");
            int iFmt = Idx(ColFormat), iId = Idx(ColId), iName = Idx(ColName), iAge = Idx(ColAge), iNation = Idx(ColNation), iH = Idx(ColHeight), iLf = Idx(ColLeftFoot), iRf = Idx(ColRightFoot),
                iPos = Idx(ColPosition), iPosR = Idx(Rating.PositionRatingGen.CsvColumn), iTeam = Idx(ColTeam), iSquad = Idx(ColSquad), iLeague = Idx(ColLeague), iCountry = Idx(ColCountry), iKey = Idx(ColLeagueKey),
                iCa = Idx(ColCa), iPa = Idx(ColPa), iVal = Idx(ColValue), iValSrc = Idx(ColValueSource), iWage = Idx(ColWage), iEnd = Idx(ColContractEnd), iTraits = Idx(ColTraits);
            var attrCols = ((Attr[])Enum.GetValues(typeof(Attr))).Select(a => (a, idx: Idx(AttrInfo.Name(a)))).ToArray();
            var hidCols = HiddenInfo.All.Select(h => (h, idx: Idx(HiddenInfo.Name(h)))).ToArray();

            // Kulüpler: (LeagueKey, Team) → Club. Deterministik numara için önce topla, sonra sırala.
            var clubKeys = new Dictionary<(string key, string team), (string country, string league)>();
            var pending = new List<(Player p, string key, string team, bool youth)>();
            var pendingAcademy = new List<(Player p, string key, string team, string country, int year)>();
            int iBirth = academy ? Idx(ColBirth) : -1, firstIntake = world.Settings.SeasonStart.Year + 1;
            bool formatChecked = false;

            while (e.MoveNext())
            {
                var r = e.Current;
                if (r.Length < header.Length) { if (!(r.Length == 1 && string.IsNullOrWhiteSpace(r[0]))) report.SkippedRows++; continue; }
                if (!formatChecked)
                {
                    if (!string.Equals(r[iFmt].Trim(), FormatTag, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException($"CSV biçimi '{r[iFmt].Trim()}'; beklenen '{FormatTag}'");
                    formatChecked = true;
                }
                if (include != null && r[iTeam].Trim().Length > 0 && !include(r[iKey].Trim(), r[iTeam].Trim())) { report.FilteredRows++; continue; }
                try
                {
                    var p = new Player { Id = Int(r[iId]), Name = r[iName].Trim(), Age = Int(r[iAge]), Nation = r[iNation].Trim(), HeightCm = Int(r[iH]) };
                    int lf = Int(r[iLf]), rf = Int(r[iRf]);
                    p.PreferredFoot = lf > rf ? Foot.Left : Foot.Right;
                    p.WeakFoot = WeakFootStars(Math.Min(lf, rf));
                    if (!PositionExtensions.TryParse(r[iPos], out var pos)) report.Warnings.Add($"{p.Name}: bilinmeyen mevki '{r[iPos]}'");
                    p.Position = pos;
                    Rating.PositionRatingGen.Parse(p, r[iPosR]);
                    foreach (var t in r[iTraits].Split(';')) { var s = t.Trim(); if (s.Length > 0) p.PlayStyles.Add(s); }
                    foreach (var (a, idx) in attrCols) p.Attributes[a] = Attributes.FromFmRaw(Int(r[idx]));
                    foreach (var (h, idx) in hidCols) { int v = Int(r[idx]); p.Hidden[h] = v <= 0 ? 0 : Math.Min(99, 5 * v - 2); }   // 1–20 → iç ölçek, bant ortası

                    // OVR ve potansiyel FM'in CA / PA'sından; niteliklerden hesaplananla fark kişisel düzeltmeye
                    int ca = Int(r[iCa]), pa = Math.Max(ca, Int(r[iPa]));
                    p.SourceOvr = Rating.RatingCalculator.OvrFromCa(ca);
                    p.OvrAdjust = p.SourceOvr - Rating.RatingCalculator.RawOvr(p.Attributes, p.Position, p.IsGoalkeeper);
                    p.Potential = Math.Max(p.SourceOvr, Rating.RatingCalculator.OvrFromCa(pa));

                    long val = Long(r[iVal]);
                    if (val > 0)
                    {
                        p.Value = val;
                        p.ValueFromData = !string.Equals(r[iValSrc].Trim(), ValueEstimated, StringComparison.OrdinalIgnoreCase);
                        if (p.ValueFromData) report.ValuesLoaded++; else report.ValuesEstimated++;
                    }
                    long wage = Long(r[iWage]);
                    if (wage > 0) { p.Wage = wage; report.WagesLoaded++; }
                    int end = Int(r[iEnd]);
                    if (end > 0) { p.ContractUntil = end; report.ContractsLoaded++; }

                    string key = r[iKey].Trim(), team = r[iTeam].Trim();
                    if (academy)
                    {   // U18 listesi: dünyaya girmez; giriş yılı doğum yılından
                        int by = BirthYear(r[iBirth]);
                        pendingAcademy.Add((p, key, team, r[iCountry].Trim(), Math.Max(firstIntake, by > 0 ? by + GameConfig.Current.U18IntakeAge : firstIntake)));
                        continue;
                    }
                    if (string.IsNullOrEmpty(team)) { p.ContractUntil = 0; world.AddPlayer(p); report.Players++; continue; }   // serbest
                    clubKeys[(key, team)] = (r[iCountry].Trim(), r[iLeague].Trim());
                    pending.Add((p, key, team, string.Equals(r[iSquad].Trim(), SquadYouth, StringComparison.OrdinalIgnoreCase)));
                }
                catch (Exception ex)
                {
                    report.SkippedRows++;
                    report.Warnings.Add($"satır atlandı ({r.ElementAtOrDefault(iName)}): {ex.Message}");
                }
            }

            if (academy)
            {
                var byKey = new Dictionary<string, Club>(StringComparer.Ordinal); var byName = new Dictionary<string, List<Club>>(StringComparer.Ordinal);
                foreach (var c in world.Clubs)
                {
                    if (c.IsHuman) continue;
                    byKey[(c.LeagueKey ?? "") + "|" + c.Name] = c;
                    string nk = (c.Country ?? "") + "|" + c.Name;
                    if (!byName.TryGetValue(nk, out var same)) byName[nk] = same = new List<Club>();
                    same.Add(c);
                }
                foreach (var (p, key, team, country, year) in pendingAcademy.OrderBy(x => x.p.Id))
                {
                    Club c = null;
                    if (team.Length > 0 && !byKey.TryGetValue(key + "|" + team, out c)) c = byName.TryGetValue(country + "|" + team, out var same) && same.Count == 1 ? same[0] : null;
                    p.ClubId = c?.Id;
                    p.Value = Rating.MarketValue.Estimate(p);   // değer formülden (dünyanın oyuncularıyla aynı ölçek — MarketValue.Assign); yaz değerlemesi listede beklerken de işler
                    world.AddAcademy(p, year); report.Players++; if (c != null) report.YouthPlayers++;
                }
                return report;
            }

            var clubMap = new Dictionary<(string, string), Club>();
            int id = world.NextClubId();
            foreach (var kv in clubKeys.OrderBy(k => k.Key.key, StringComparer.Ordinal).ThenBy(k => k.Key.team, StringComparer.Ordinal))
            {
                var c = new Club { Id = id++, Name = kv.Key.team, LeagueKey = kv.Key.key, Country = kv.Value.country, LeagueName = kv.Value.league };
                world.AddClub(c);
                clubMap[kv.Key] = c;
            }
            foreach (var (p, key, team, youth) in pending)
            {
                world.AddPlayer(p);
                if (youth) { world.MoveToYouth(p, clubMap[(key, team)]); report.YouthPlayers++; }
                else world.MovePlayer(p, clubMap[(key, team)]);
                report.Players++;
            }
            report.Clubs = clubMap.Count;
            report.Leagues = clubKeys.Keys.Select(k => k.key).Distinct().Count();
            return report;
        }

        private static int Int(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length == 0) return 0;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)) return v;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return (int)Math.Round(d);
            throw new FormatException($"sayı değil: '{s}'");
        }

        private static long Long(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length == 0) return 0;
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)) return v;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return (long)Math.Round(d);
            throw new FormatException($"sayı değil: '{s}'");
        }
    }
}
