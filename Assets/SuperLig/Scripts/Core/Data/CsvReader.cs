using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SuperLig.Core.Data
{
    /// <summary>Basit RFC-4180 CSV okuyucu (tırnak içi virgül ve çift tırnak destekli). UTF-8 BOM'u atar. ReadFile paketli oyun dosyasını (GameDataFile) kendiliğinden açar.</summary>
    public static class CsvReader
    {
        public static IEnumerable<string[]> ReadRows(TextReader reader)
        {
            var fields = new List<string>();
            var sb = new StringBuilder();
            bool inQuotes = false;
            bool first = true;
            int ch;
            while ((ch = reader.Read()) != -1)
            {
                char c = (char)ch;
                if (first) { first = false; if (c == '﻿') continue; }
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (reader.Peek() == '"') { sb.Append('"'); reader.Read(); }
                        else inQuotes = false;
                    }
                    else sb.Append(c);
                }
                else
                {
                    if (c == '"') inQuotes = true;
                    else if (c == ',') { fields.Add(sb.ToString()); sb.Clear(); }
                    else if (c == '\r') { /* yut */ }
                    else if (c == '\n')
                    {
                        fields.Add(sb.ToString()); sb.Clear();
                        yield return fields.ToArray(); fields.Clear();
                    }
                    else sb.Append(c);
                }
            }
            if (sb.Length > 0 || fields.Count > 0)
            {
                fields.Add(sb.ToString());
                yield return fields.ToArray();
            }
        }

        public static IEnumerable<string[]> ReadFile(string path)
        {
            using var sr = GameDataFile.OpenText(path);   // paketli oyun dosyası (FM27_Oyun.dat) açılarak, düz CSV olduğu gibi
            foreach (var row in ReadRows(sr)) yield return row;
        }

        public static IEnumerable<string[]> ReadText(string text)
        {
            using var sr = new StringReader(text);
            foreach (var row in ReadRows(sr)) yield return row;
        }
    }
}
