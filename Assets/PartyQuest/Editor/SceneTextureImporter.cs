using System;
using UnityEditor;
using UnityEngine;

namespace PartyQuest.Editor
{
    public sealed class SceneTextureImporter : AssetPostprocessor
    {
        private void OnPreprocessTexture()
        {
            if (assetPath.StartsWith("Assets/LocalGame/Resources/PartyQuestCharacters/Textures/", StringComparison.OrdinalIgnoreCase))
            {
                var character = (TextureImporter)assetImporter;
                string file = System.IO.Path.GetFileName(assetPath);
                character.textureType = TextureImporterType.Default;
                character.sRGBTexture = !file.StartsWith("n_", StringComparison.OrdinalIgnoreCase);
                character.mipmapEnabled = true;
                character.isReadable = false;
                character.alphaSource = TextureImporterAlphaSource.FromInput;
                character.alphaIsTransparency = false;
                character.filterMode = FilterMode.Trilinear;
                character.maxTextureSize = 4096;
                character.anisoLevel = 8;
                if (file.StartsWith("cutout_", StringComparison.OrdinalIgnoreCase))
                {
                    character.mipMapsPreserveCoverage = true;
                    character.alphaTestReferenceValue = 0.4f;
                }
                var quest = character.GetPlatformTextureSettings("Android");
                quest.overridden = true;
                quest.maxTextureSize = 4096;
                quest.format = TextureImporterFormat.ASTC_4x4;
                quest.compressionQuality = 100;
                character.SetPlatformTextureSettings(quest);
                return;
            }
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
