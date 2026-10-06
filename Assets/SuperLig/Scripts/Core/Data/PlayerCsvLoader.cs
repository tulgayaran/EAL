using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Data
{
    /// <summary>
    /// Oyun dosyasını okur: FC26_Oyuncular_FM.csv (FM20 biçimi: 42 nitelik + 13 gizli 1–20, csv-fm çıktısı) ya da eski EA düzeni (FC26_Oyuncular_Duzeltilmis.csv, 1–99).
    /// Gerçek kulüp/lig adları (isim_duzeltme uygulanmış), Country ve LeagueKey sütunları hazır.
    /// Oyuncuları ve kulüpleri World'e ekler. Kulüp id'leri deterministiktir (LeagueKey+Team sıralı).
    /// </summary>
    public static class PlayerCsvLoader
    {
        /// <summary>EA kaynağı (isim düzeltmeli, TM değerli) ve FM23 ile birleştirilmiş oyun dosyası (bkz. FmMerge). Oyun birleştirilmişi yükler.</summary>
        public const string SourceFileName = "FC26_Oyuncular_Duzeltilmis.csv";
        public const string MergedFileName = "FC26_Oyuncular_FM.csv";
        /// <summary>Birleştirilmiş dosyanın "Format" sütunu değeri: nitelikler ve gizli nitelikler FM ölçeğinde (1–20), sütun adları AttrInfo.Name / HiddenInfo.Name.</summary>
        public const string FmFormat = "FM20";
        public const string PotentialColumn = "Potansiyel";
        public const string CaStarsColumn = "CA_Yildiz";
        public const string PaStarsColumn = "PA_Yildiz";
        /// <summary>Türetilmiş FM ölçeği (1–20) sütunu: "<bizim nitelik adı>_20" (bilgi amaçlı; oyun EA sütunlarından çevirir). Tackling için ayrıca 1–99 "Tackling" sütunu yazılır.</summary>
        public const string FmSuffix = "_20";

        /// <summary>Transfermarkt piyasa değeri (€), isteğe bağlı sütun (Data/transfermarkt eşleştirmesiyle bir kez yazıldı); yoksa formül (MarketValue).</summary>
        public const string TmValueColumn = "TM_Value";

        /// <summary>Üretilen kaleci niteliğinin 1–99 CSV sütunu: ekran adı ("Aerial Reach", "One on Ones"…). İsteğe bağlı; yoksa GkAttributeGenerator üretir.</summary>
        public static string GeneratedGkColumn(Attr a) => AttrInfo.Name(a);

        /// <summary>Nitelik → EA CSV sütun(lar)ı (1–99). Birden çok sütun → ortalaması (Tackling = Standing + Sliding Tackle / 2). Üretilen kaleci nitelikleri burada yok.</summary>
        public static readonly (Attr a, string[] cols)[] AttrColumns =
        {
            (Attr.Acceleration, new[] { "Acceleration" }), (Attr.SprintSpeed, new[] { "Sprint Speed" }),
            (Attr.Positioning, new[] { "Positioning" }), (Attr.Finishing, new[] { "Finishing" }), (Attr.LongShots, new[] { "Long Shots" }), (Attr.Penalties, new[] { "Penalties" }),
            (Attr.Vision, new[] { "Vision" }), (Attr.Crossing, new[] { "Crossing" }), (Attr.FreeKickAccuracy, new[] { "Free Kick Accuracy" }),
            (Attr.ShortPassing, new[] { "Short Passing" }), (Attr.LongPassing, new[] { "Long Passing" }),
            (Attr.Dribbling, new[] { "Dribbling" }), (Attr.Agility, new[] { "Agility" }), (Attr.Balance, new[] { "Balance" }),
            (Attr.BallControl, new[] { "Ball Control" }), (Attr.Composure, new[] { "Composure" }),
            (Attr.Heading, new[] { "Heading Accuracy" }), (Attr.Marking, new[] { "Def Awareness" }), (Attr.Tackling, new[] { "Standing Tackle", "Sliding Tackle" }),
            (Attr.Jumping, new[] { "Jumping" }), (Attr.Stamina, new[] { "Stamina" }), (Attr.Strength, new[] { "Strength" }), (Attr.Aggression, new[] { "Aggression" }),
            (Attr.GkHandling, new[] { "GK Handling" }), (Attr.GkKicking, new[] { "GK Kicking" }), (Attr.GkPositioning, new[] { "GK Positioning" }), (Attr.GkReflexes, new[] { "GK Reflexes" }),
            // Okunmayan EA sütunları (FM'de karşılığı yok, karar): Shot Power, Volleys, Curve, Reactions, Interceptions, GK Diving
        };
        public sealed class LoadReport
        {
            public int Players, Clubs, Leagues, SkippedRows;
            public bool PotentialColumnPresent;
            public int PotentialsLoaded;
            /// <summary>Üretilen kaleci niteliklerinin (Aerial Reach…) sütunları CSV'de var mı / kaç kaleciye okundu.</summary>
            public bool GkColumnsPresent;
            public int GkAttrsLoaded;
            /// <summary>FM gizli niteliklerinin (Consistency…) 13 sütunu CSV'de var mı / kaç oyuncuya okundu.</summary>
            public bool HiddenColumnsPresent;
            public int HiddenLoaded;
            public int TmValuesLoaded;
            public List<string> Warnings { get; } = new List<string>();
            public override string ToString() => $"{Players} oyuncu, {Clubs} kulüp, {Leagues} lig; atlanan satır {SkippedRows}" +
                                                 (PotentialColumnPresent ? $"; potansiyel CSV'den ({PotentialsLoaded})" : "; potansiyel sütunu yok") +
                                                 (GkColumnsPresent ? $"; kaleci ekleri CSV'den ({GkAttrsLoaded})" : "; kaleci ek sütunları yok") +
                                                 (HiddenColumnsPresent ? $"; gizli nitelikler CSV'den ({HiddenLoaded})" : "; gizli nitelik sütunları yok");
        }

        public static LoadReport Load(World world, IEnumerable<string[]> rows)
        {
            var report = new LoadReport();
            using var e = rows.GetEnumerator();
            if (!e.MoveNext()) throw new InvalidOperationException("CSV boş");
            var header = e.Current;
            var col = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < header.Length; i++) col[header[i].Trim()] = i;

            int Idx(string name) => col.TryGetValue(name, out var i) ? i : throw new InvalidOperationException($"CSV sütunu yok: {name}");
            int iId = Idx("ID"), iName = Idx("Name"), iOvr = Idx("OVR"), iPos = Idx("Position"), iWeak = Idx("Weak foot"),
                iSkill = Idx("Skill moves"), iFoot = Idx("Preferred foot"), iH = Idx("Height"), iW = Idx("Weight"),
                iAlt = Idx("Alternative positions"), iAge = Idx("Age"), iNation = Idx("Nation"), iLeague = Idx("League"),
                iTeam = Idx("Team"), iStyle = Idx("play style"), iCountry = Idx("Country"), iKey = Idx("LeagueKey");
            // İsteğe bağlı: oyunun bir kez üretip CSV'ye yazdığı gizli potansiyel (bkz. PotentialGenerator / konsol "csv-turet").
            // Sütun yoksa potansiyel dünya kurulurken üretilir. CA_Yildiz / PA_Yildiz sütunları bilgi amaçlıdır (formülden türetilir, okunmaz).
            int iPot = col.TryGetValue(PotentialColumn, out var ip) ? ip : -1;
            int iPosR = col.TryGetValue(Rating.PositionRatingGen.CsvColumn, out var ipr) ? ipr : -1;   // Positions_FM: mevki puanları (elle düzenlenebilir; yoksa dünya kurulurken üretilir)
            int iTm = col.TryGetValue(TmValueColumn, out var itm) ? itm : -1;
            report.PotentialColumnPresent = iPot >= 0;

            // Biçim: FM20 (csv-fm çıktısı: 42 nitelik + 13 gizli, 1–20, bizim adlarla) ya da eski EA düzeni (1–99 EA sütunları)
            bool fm = col.TryGetValue("Format", out var iFmt);
            var attrCols = fm
                ? ((Attr[])Enum.GetValues(typeof(Attr))).Select(a => (a, idx: new[] { Idx(AttrInfo.Name(a)) })).ToArray()
                : AttrColumns.Select(c => (c.a, idx: c.cols.Select(Idx).ToArray())).ToArray();
            // İsteğe bağlı: FM'den alınan, bir kez üretilip CSV'ye yazılan kaleci nitelikleri (bkz. GkAttributeGenerator). Yoksa dünya kurulurken üretilir.
            var gkCols = Rating.GkAttributeGenerator.Generated
                .Select(a => (a, idx: col.TryGetValue(GeneratedGkColumn(a), out var gi) ? gi : -1)).Where(x => x.idx >= 0).ToArray();
            report.GkColumnsPresent = fm || gkCols.Length == Rating.GkAttributeGenerator.Generated.Length;
            // Yer tutucu Mental nitelikleri (Anticipation…): CSV'de sütun varsa okunur, yoksa herkeste AttrInfo.PlaceholderValue (1)
            var phCols = AttrInfo.Placeholder.Select(a => (a, idx: col.TryGetValue(AttrInfo.Name(a), out var pi) ? pi : -1)).ToArray();
            // İsteğe bağlı: FM'in gizli nitelikleri (bkz. HiddenAttributeGenerator). Yoksa dünya kurulurken üretilir.
            var hidCols = HiddenInfo.All.Select(h => (h, idx: col.TryGetValue(HiddenInfo.Name(h), out var hi) ? hi : -1)).Where(x => x.idx >= 0).ToArray();
            report.HiddenColumnsPresent = hidCols.Length == HiddenInfo.Count;
            if (fm && !report.HiddenColumnsPresent) throw new InvalidOperationException("FM20 biçiminde 13 gizli nitelik sütunu eksik");

            // Kulüpler: (LeagueKey, Team) → Club. Deterministik id için önce topla, sonra sırala.
            var clubKeys = new Dictionary<(string key, string team), (string country, string league)>();
            var pending = new List<(Player p, string key, string team)>();

            while (e.MoveNext())
            {
                var r = e.Current;
                if (r.Length < header.Length - 2) { report.SkippedRows++; continue; }
                try
                {
                    var p = new Player
                    {
                        Id = Int(r[iId]),
                        Name = r[iName].Trim(),
                        SourceOvr = Int(r[iOvr]),
                        Age = Int(r[iAge]),
                        Nation = r[iNation].Trim(),
                        WeakFoot = Int(r[iWeak]),
                        SkillMoves = Int(r[iSkill]),
                        PreferredFoot = r[iFoot].Trim().StartsWith("L", StringComparison.OrdinalIgnoreCase) ? Foot.Left : Foot.Right,
                        HeightCm = LeadingInt(r[iH]),
                        WeightKg = LeadingInt(r[iW]),
                    };
                    if (!PositionExtensions.TryParse(r[iPos], out var pos))
                        report.Warnings.Add($"{p.Name}: bilinmeyen mevki '{r[iPos]}'");
                    p.Position = pos;
                    foreach (var code in ParseList(r[iAlt]))
                        if (PositionExtensions.TryParse(code, out var ap) && ap != pos && !p.AltPositions.Contains(ap)) p.AltPositions.Add(ap);
                    if (iPosR >= 0 && iPosR < r.Length) Rating.PositionRatingGen.Parse(p, r[iPosR]);
                    p.PlayStyles.AddRange(ParseList(r[iStyle]));
                    if (fm)
                    {
                        // FM20: her nitelik 1–20 → iç ölçek bant ortası (5v−2); 0/boş = yok
                        foreach (var (a, idx) in attrCols) { int v = idx[0] < r.Length ? Int(r[idx[0]]) : 0; p.Attributes[a] = v <= 0 ? 0 : Math.Min(99, 5 * v - 2); }
                        if (p.IsGoalkeeper && Rating.GkAttributeGenerator.HasValues(p)) report.GkAttrsLoaded++;
                        foreach (var (h, hi) in hidCols) if (hi < r.Length) { int v = Int(r[hi]); p.Hidden[h] = v <= 0 ? 0 : Math.Min(99, 5 * v - 2); }
                        if (!p.Hidden.IsEmpty) report.HiddenLoaded++;
                    }
                    else
                    {
                        foreach (var (a, idx) in attrCols) p.Attributes[a] = (int)Math.Round(idx.Average(i => (double)Int(r[i])), MidpointRounding.AwayFromZero);
                        foreach (var (a, pi) in phCols)
                            p.Attributes[a] = pi >= 0 && pi < r.Length && !string.IsNullOrWhiteSpace(r[pi]) ? Int(r[pi]) : AttrInfo.PlaceholderValue;
                        if (p.IsGoalkeeper && report.GkColumnsPresent)
                        {
                            foreach (var (a, gi) in gkCols) if (gi < r.Length) p.Attributes[a] = Int(r[gi]);
                            if (Rating.GkAttributeGenerator.HasValues(p)) report.GkAttrsLoaded++;
                        }
                        if (report.HiddenColumnsPresent)
                        {
                            foreach (var (h, hi) in hidCols) if (hi < r.Length) p.Hidden[h] = Int(r[hi]);
                            if (!p.Hidden.IsEmpty) report.HiddenLoaded++;
                        }
                    }
                    // Kişisel düzeltme: başlangıç OVR'ı EA ile aynı olsun (fark = şöhret bonusu vb.)
                    if (p.SourceOvr > 0) p.OvrAdjust = p.SourceOvr - Rating.RatingCalculator.RawOvr(p.Attributes, p.Position, p.IsGoalkeeper);
                    if (iPot >= 0 && iPot < r.Length && !string.IsNullOrWhiteSpace(r[iPot])) { p.Potential = Int(r[iPot]); report.PotentialsLoaded++; }
                    if (iTm >= 0 && iTm < r.Length && long.TryParse(r[iTm].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var tmv) && tmv > 0) { p.Value = tmv; p.ValueFromData = true; report.TmValuesLoaded++; }

                    string key = r[iKey].Trim(), team = r[iTeam].Trim();
                    if (string.IsNullOrEmpty(team)) { world.AddPlayer(p); report.Players++; continue; } // serbest
                    clubKeys[(key, team)] = (r[iCountry].Trim(), r[iLeague].Trim());
                    pending.Add((p, key, team));
                }
                catch (Exception ex)
                {
                    report.SkippedRows++;
                    report.Warnings.Add($"satır atlandı ({r.ElementAtOrDefault(iName)}): {ex.Message}");
                }
            }

            var clubMap = new Dictionary<(string, string), Club>();
            int id = world.NextClubId();
            foreach (var kv in clubKeys.OrderBy(k => k.Key.key, StringComparer.Ordinal).ThenBy(k => k.Key.team, StringComparer.Ordinal))
            {
                var c = new Club { Id = id++, Name = kv.Key.team, LeagueKey = kv.Key.key, Country = kv.Value.country, LeagueName = kv.Value.league };
                world.AddClub(c);
                clubMap[kv.Key] = c;
            }
            foreach (var (p, key, team) in pending)
            {
                world.AddPlayer(p);
                world.MovePlayer(p, clubMap[(key, team)]);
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

        /// <summary>"175cm / 5'9\"" → 175 ; "72kg / 159lb" → 72</summary>
        private static int LeadingInt(string s)
        {
            int n = 0; bool any = false;
            foreach (char c in s ?? "")
            {
                if (char.IsDigit(c)) { n = n * 10 + (c - '0'); any = true; }
                else if (any) break;
            }
            return n;
        }

        /// <summary>"['RW', 'LM']" → RW, LM</summary>
        private static IEnumerable<string> ParseList(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) yield break;
            foreach (var part in s.Trim().TrimStart('[').TrimEnd(']').Split(','))
            {
                var t = part.Trim().Trim('\'', '"', ' ');
                if (t.Length > 0) yield return t;
            }
        }
    }
}
