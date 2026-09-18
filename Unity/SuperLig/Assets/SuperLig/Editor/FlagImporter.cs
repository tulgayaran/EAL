using UnityEditor;

namespace SuperLig.EditorTools
{
    /// <summary>Resources/Flags (bayrak) ve Resources/Stars (yıldız şekli) PNG'leri: sıkıştırma yok, mipmap yok, bilineer — küçük simgeler net görünsün.</summary>
    public sealed class FlagImporter : AssetPostprocessor
    {
        private void OnPreprocessTexture()
        {
            string ap = assetPath.Replace('\\', '/');
            if (!ap.Contains("/Resources/Flags/") && !ap.Contains("/Resources/Stars/")) return;
            var imp = (TextureImporter)assetImporter;
            imp.textureType = TextureImporterType.Default;
            imp.textureCompression = TextureImporterCompression.Uncompressed;
            imp.mipmapEnabled = false;
            imp.filterMode = UnityEngine.FilterMode.Bilinear;
            imp.npotScale = TextureImporterNPOTScale.None;
            imp.alphaIsTransparency = true;
            imp.sRGBTexture = true;
        }
    }
}
