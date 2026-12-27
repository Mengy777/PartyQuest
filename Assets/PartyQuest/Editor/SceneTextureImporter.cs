using System;
using UnityEditor;
using UnityEngine;

namespace PartyQuest.Editor
{
    public sealed class SceneTextureImporter : AssetPostprocessor
    {
        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith("Assets/LocalGame/Resources/PartyQuestMap/SceneV3/Textures/", StringComparison.OrdinalIgnoreCase))
                return;
            var importer = (TextureImporter)assetImporter;
            string filename = System.IO.Path.GetFileName(assetPath);
            bool linear = filename.StartsWith("n_", StringComparison.OrdinalIgnoreCase) ||
                          filename.StartsWith("m_", StringComparison.OrdinalIgnoreCase) ||
                          filename.StartsWith("d_", StringComparison.OrdinalIgnoreCase);
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = !linear;
            importer.mipmapEnabled = true;
            importer.isReadable = false;
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.alphaIsTransparency = false;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 4;
            importer.maxTextureSize = 8192;
            var android = importer.GetPlatformTextureSettings("Android");
            android.overridden = true;
            android.maxTextureSize = 8192;
            android.format = TextureImporterFormat.ASTC_4x4;
            android.compressionQuality = 100;
            importer.SetPlatformTextureSettings(android);
        }
    }
}
