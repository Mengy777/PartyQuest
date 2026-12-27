using System.IO;
using UnityEditor;
using UnityEngine;

namespace PartyQuest.Editor
{
    public static class WinterContentSetup
    {
        [MenuItem("PartyQuest/Create local Winter content manifest")]
        public static void Create()
        {
            const string directory = "Assets/LocalGame/Resources";
            const string path = directory + "/PartyQuestWinterContent.asset";
            Directory.CreateDirectory(directory);
            AssetDatabase.Refresh();
            var content = AssetDatabase.LoadAssetAtPath<WinterContent>(path);
            if (content == null)
            {
                content = ScriptableObject.CreateInstance<WinterContent>();
                AssetDatabase.CreateAsset(content, path);
                AssetDatabase.SaveAssets();
            }
            Selection.activeObject = content;
            EditorGUIUtility.PingObject(content);
        }
    }
}
