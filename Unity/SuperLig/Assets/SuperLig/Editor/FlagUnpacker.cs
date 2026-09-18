using System.IO;
using System.IO.Compression;
using UnityEditor;
using UnityEngine;

namespace SuperLig.EditorTools
{
    /// <summary>
    /// Bayrak PNG'leri tek bir zip olarak gelir (Editor/Flags.zip); Resources/Flags boşsa ilk derlemede otomatik çıkarılır.
    /// Elle: SuperLig ▸ Bayrakları Çıkar. Zip'in kendisi oyuna dahil edilmez (Editor klasörü).
    /// </summary>
    [InitializeOnLoad]
    public static class FlagUnpacker
    {
        private const string Zip = "Assets/SuperLig/Editor/Flags.zip";
        private const string Dir = "Assets/SuperLig/Resources/Flags";

        static FlagUnpacker()
        {
            EditorApplication.delayCall += () => { if (File.Exists(Zip) && (!Directory.Exists(Dir) || Directory.GetFiles(Dir, "*.png").Length < 100)) Unpack(); };
        }

        [MenuItem("SuperLig/Bayrakları Çıkar (Flags.zip → Resources/Flags)")]
        public static void Unpack()
        {
            if (!File.Exists(Zip)) { Debug.LogWarning("Flags.zip yok: " + Zip); return; }
            Directory.CreateDirectory(Dir);
            int n = 0;
            using (var z = ZipFile.OpenRead(Zip))
                foreach (var e in z.Entries)
                {
                    if (string.IsNullOrEmpty(e.Name)) continue;
                    e.ExtractToFile(Path.Combine(Dir, e.Name), true); n++;
                }
            AssetDatabase.Refresh();
            Debug.Log($"Bayraklar çıkarıldı: {n} dosya → {Dir}");
        }
    }
}
