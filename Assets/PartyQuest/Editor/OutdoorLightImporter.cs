using UnityEditor;
using UnityEngine;

namespace PartyQuest.Editor
{
    public sealed class OutdoorLightImporter : AssetPostprocessor
    {
        private void OnPreprocessTexture()
        {
            bool outdoor = assetPath.StartsWith("Assets/LocalGame/Resources/PartyQuestMap/OutdoorLight");
            bool contact = assetPath.StartsWith("Assets/LocalGame/Resources/PartyQuestMap/FloorContact");
            if ((!outdoor && !contact) || !assetPath.EndsWith(".png")) return;
            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = false;
            importer.mipmapEnabled = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.maxTextureSize = contact ? 1024 : 512;
        }
    }
}
