using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SuperLig.Core.Model;

namespace SuperLig.Core.Data
{
    /// <summary>
    /// Kulüp dosyasının okuyucusu: FM27_Kulupler.dat (oyuncu dosyasının yanında, Unity'nin StreamingAssets klasöründe; paketli CSV — GameDataFile). Dosyayı konsolun <c>oyun-verisi</c> komutu
    /// FM27 verisinden (Data/Oyun/Kulupler.csv) üretir: oyun dosyasındaki her kulübün FM27'deki itibarı ve stad kapasitesi (tasarım §3.3 "Kulüp dosyası").
    /// Sütunlar (<see cref="Header"/>): LeagueKey, Team, Country (oyuncu dosyasındaki kulüp alanlarıyla aynı), Reputation (FM'in ölçeği, 1–10.000), StadiumCapacity (FM27'de yoksa boş).
    /// Dünya kurulurken bir kez yüklenir (WorldBuilder.Build'in çağıranı: GameBootstrap / konsol): kulüp lig anahtarı + adla bulunur (lig anahtarı dünya kurulurken değişen kulüp ülke + adla),
    /// itibarı Club.Reputation'a yazılır, kapasitesi gerçek stad tablosunda olmayan kulübün stadını kurar (StadiumData.ApplyFm). İnsan kulüplerine dokunmaz.
    /// Dosya yoksa kulüpler itibarsız kalır (itibar yerine kadro gücü — Sim.ClubAppeal.RepOvr) ve stadlar tablodan ya da kadro değerinden gelir. İtibar kayıtta taşınır.
    /// </summary>
    public static class ClubCsvLoader
    {
        public const string FileName = "FM27_Kulupler.dat";
        public const string ColLeagueKey = "LeagueKey", ColTeam = "Team", ColCountry = "Country", ColReputation = "Reputation", ColCapacity = "StadiumCapacity";

        /// <summary>Dosyanın sütunları, sırasıyla (oyun-verisi komutu bu sırayla yazar).</summary>
        public static string[] Header() => new[] { ColLeagueKey, ColTeam, ColCountry, ColReputation, ColCapacity };

        /// <summary>Oyuncu dosyasının yanındaki kulüp dosyasının yolu.</summary>
        public static string PathBeside(string playerFilePath) => Path.Combine(Path.GetDirectoryName(playerFilePath) ?? "", FileName);

        /// <summary>Yüklemenin özeti: dosyadaki satır, dünyada bulunan kulüp, itibarı yazılan kulüp, stadı FM27'nin kapasitesiyle kurulan kulüp.</summary>
        public sealed class Report
        {
            public int Rows, Found, Reputations, Capacities;
            public override string ToString() => $"{Rows} satır: {Found} kulüp dünyada, {Reputations} kulübe itibar, {Capacities} kulübün stadı FM27 kapasitesiyle";
        }

        /// <summary>Dosyayı okuyup kulüplere işler (varsa). Dosya yoksa boş özet döner (Rows = 0).</summary>
        public static Report LoadInto(World world, string path)
        {
            if (world == null || string.IsNullOrEmpty(path) || !File.Exists(path)) return new Report();
            return Apply(world, CsvReader.ReadFile(path));
        }

        /// <summary>Satırları kulüplere işler: itibar ve (tabloda olmayan kulüpte) FM27 kapasitesi. Kulüpler numara sırasıyla dizinlenir: sonuç deterministiktir.</summary>
        public static Report Apply(World world, IEnumerable<string[]> rows)
        {
            var rep = new Report();
            var byKey = new Dictionary<string, Club>(StringComparer.Ordinal);
            var byName = new Dictionary<string, List<Club>>(StringComparer.Ordinal);
            foreach (var c in world.Clubs)
            {
                if (c.IsHuman) continue;
                byKey[(c.LeagueKey ?? "") + "|" + c.Name] = c;
                string nk = (c.Country ?? "") + "|" + c.Name;
                if (!byName.TryGetValue(nk, out var same)) byName[nk] = same = new List<Club>();
                same.Add(c);
            }
            string[] header = null; var idx = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                if (header == null) { header = row; for (int i = 0; i < header.Length; i++) idx[header[i].Trim().TrimStart('﻿')] = i; continue; }
                string Get(string col) => idx.TryGetValue(col, out int i) && i < row.Length ? row[i].Trim() : "";
                int Int(string col) => int.TryParse(Get(col), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;
                string team = Get(ColTeam); if (team.Length == 0) continue;
                rep.Rows++;
                if (!byKey.TryGetValue(Get(ColLeagueKey) + "|" + team, out var club))
                    club = byName.TryGetValue(Get(ColCountry) + "|" + team, out var same) && same.Count == 1 ? same[0] : null;   // lig anahtarı dünya kurulurken değişen kulüp (Championship'e yerleşen)
                if (club == null) continue;
                rep.Found++;
                int r = Int(ColReputation);
                if (r > 0) { club.Reputation = r; rep.Reputations++; }
                if (StadiumData.ApplyFm(club, Int(ColCapacity))) rep.Capacities++;
            }
            return rep;
        }
    }
}
