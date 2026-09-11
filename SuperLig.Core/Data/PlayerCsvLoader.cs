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
        public sealed class LoadReport
        {
            public int Players, Clubs, Leagues, SkippedRows;
            public List<string> Warnings { get; } = new List<string>();
            public override string ToString() => $"{Players} oyuncu, {Clubs} kulüp, {Leagues} lig; atlanan satır {SkippedRows}";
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

            var attrCols = new (Attr a, int idx)[]
            {
                (Attr.Acceleration, Idx("Acceleration")), (Attr.SprintSpeed, Idx("Sprint Speed")),
                (Attr.Positioning, Idx("Positioning")), (Attr.Finishing, Idx("Finishing")), (Attr.ShotPower, Idx("Shot Power")),
                (Attr.LongShots, Idx("Long Shots")), (Attr.Volleys, Idx("Volleys")), (Attr.Penalties, Idx("Penalties")),
                (Attr.Vision, Idx("Vision")), (Attr.Crossing, Idx("Crossing")), (Attr.FreeKickAccuracy, Idx("Free Kick Accuracy")),
                (Attr.ShortPassing, Idx("Short Passing")), (Attr.LongPassing, Idx("Long Passing")), (Attr.Curve, Idx("Curve")),
                (Attr.Dribbling, Idx("Dribbling")), (Attr.Agility, Idx("Agility")), (Attr.Balance, Idx("Balance")),
                (Attr.Reactions, Idx("Reactions")), (Attr.BallControl, Idx("Ball Control")), (Attr.Composure, Idx("Composure")),
                (Attr.Interceptions, Idx("Interceptions")), (Attr.HeadingAccuracy, Idx("Heading Accuracy")),
                (Attr.DefAwareness, Idx("Def Awareness")), (Attr.StandingTackle, Idx("Standing Tackle")), (Attr.SlidingTackle, Idx("Sliding Tackle")),
                (Attr.Jumping, Idx("Jumping")), (Attr.Stamina, Idx("Stamina")), (Attr.Strength, Idx("Strength")), (Attr.Aggression, Idx("Aggression")),
                (Attr.GkDiving, Idx("GK Diving")), (Attr.GkHandling, Idx("GK Handling")), (Attr.GkKicking, Idx("GK Kicking")),
                (Attr.GkPositioning, Idx("GK Positioning")), (Attr.GkReflexes, Idx("GK Reflexes")),
            };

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
