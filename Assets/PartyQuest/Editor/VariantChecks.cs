using System;
using UnityEditor;
using UnityEngine;

namespace PartyQuest.Editor
{
    public static class VariantChecks
    {
        [MenuItem("PartyQuest/Check map variants")]
        public static void Run()
        {
            var environment = new GameObject("Variant check environment");
            var source = new GameObject("Variant check overlay");
            var content = ScriptableObject.CreateInstance<WinterContent>();
            try
            {
                if (content.IsAvailable) throw new Exception("Empty Winter content must be unavailable.");
                var baseObject = new GameObject("Replaceable base object");
                baseObject.transform.SetParent(environment.transform, false);
                content.environmentOverlay = source;
                content.hiddenBaseObjectNames = new[] { baseObject.name };
                if (!content.IsAvailable) throw new Exception("Winter overlay was not recognized.");
                content.Apply(environment.transform);
                if (baseObject.activeSelf || environment.transform.Find("Winter environment overlay") == null)
                    throw new Exception("Winter overlay or base-object replacement failed.");
                Debug.Log("PartyQuest map variant checks passed.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(environment);
                UnityEngine.Object.DestroyImmediate(source);
                UnityEngine.Object.DestroyImmediate(content);
            }
        }
    }
}
