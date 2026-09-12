using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SuperLig.Core.Model;

namespace SuperLig.Core.Data
{
    /// <summary>
    /// FC26_Oyuncular_Duzeltilmis.csv okur: gerçek kulüp/lig adları (isim_duzeltme uygulanmış), Country ve LeagueKey sütunları hazır.
    /// Oyuncuları ve kulüpleri World'e ekler. Kulüp id'leri deterministiktir (LeagueKey+Team sıralı).
    /// </summary>
    public static class PlayerCsvLoader
    {
        public const string PotentialColumn = "Potansiyel";
        public const string CaStarsColumn = "CA_Yildiz";
        public const string PaStarsColumn = "PA_Yildiz";
        /// <summary>EA 1–99 niteliğinin yanındaki FM ölçeği (1–20) sütunu: "<EA adı>_20" (bilgi amaçlı; oyun EA sütunundan çevirir).</summary>
        public const string FmSuffix = "_20";

        /// <summary>Nitelik → CSV sütun adı (EA 1–99).</summary>
        public static readonly (Attr a, string col)[] AttrColumns =
        {
            (Attr.Acceleration, "Acceleration"), (Attr.SprintSpeed, "Sprint Speed"),
            (Attr.Positioning, "Positioning"), (Attr.Finishing, "Finishing"), (Attr.ShotPower, "Shot Power"),
            (Attr.LongShots, "Long Shots"), (Attr.Volleys, "Volleys"), (Attr.Penalties, "Penalties"),
            (Attr.Vision, "Vision"), (Attr.Crossing, "Crossing"), (Attr.FreeKickAccuracy, "Free Kick Accuracy"),
            (Attr.ShortPassing, "Short Passing"), (Attr.LongPassing, "Long Passing"), (Attr.Curve, "Curve"),
            (Attr.Dribbling, "Dribbling"), (Attr.Agility, "Agility"), (Attr.Balance, "Balance"),
            (Attr.Reactions, "Reactions"), (Attr.BallControl, "Ball Control"), (Attr.Composure, "Composure"),
            (Attr.Interceptions, "Interceptions"), (Attr.HeadingAccuracy, "Heading Accuracy"),
            (Attr.DefAwareness, "Def Awareness"), (Attr.StandingTackle, "Standing Tackle"), (Attr.SlidingTackle, "Sliding Tackle"),
            (Attr.Jumping, "Jumping"), (Attr.Stamina, "Stamina"), (Attr.Strength, "Strength"), (Attr.Aggression, "Aggression"),
            (Attr.GkDiving, "GK Diving"), (Attr.GkHandling, "GK Handling"), (Attr.GkKicking, "GK Kicking"),
            (Attr.GkPositioning, "GK Positioning"), (Attr.GkReflexes, "GK Reflexes"),
        };
        public sealed class LoadReport
        {
            public int Players, Clubs, Leagues, SkippedRows;
            public bool PotentialColumnPresent;
            public int PotentialsLoaded;
            public List<string> Warnings { get; } = new List<string>();
            public override string ToString() => $"{Players} oyuncu, {Clubs} kulüp, {Leagues} lig; atlanan satır {SkippedRows}" +
                                                 (PotentialColumnPresent ? $"; potansiyel CSV'den ({PotentialsLoaded})" : "; potansiyel sütunu yok");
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
            report.PotentialColumnPresent = iPot >= 0;

            var attrCols = AttrColumns.Select(c => (c.a, idx: Idx(c.col))).ToArray();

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
                    p.PlayStyles.AddRange(ParseList(r[iStyle]));
                    foreach (var (a, idx) in attrCols) p.Attributes[a] = Int(r[idx]);
                    // Kişisel düzeltme: başlangıç OVR'ı EA ile aynı olsun (fark = şöhret bonusu vb.)
                    if (p.SourceOvr > 0) p.OvrAdjust = p.SourceOvr - Rating.RatingCalculator.RawOvr(p.Attributes, p.Position, p.IsGoalkeeper);
                    if (iPot >= 0 && iPot < r.Length && !string.IsNullOrWhiteSpace(r[iPot])) { p.Potential = Int(r[iPot]); report.PotentialsLoaded++; }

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
