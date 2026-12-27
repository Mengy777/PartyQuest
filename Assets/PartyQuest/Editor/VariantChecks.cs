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
            try
            {
                var baseObject = new GameObject("Base environment object");
                baseObject.transform.SetParent(environment.transform, false);
                if (!WinterContent.IsAvailable) throw new Exception("Local Winter scene is missing.");
                if (!WinterContent.Apply(environment.transform))
                    throw new Exception("Winter scene failed to load.");
                var winter = environment.transform.Find("Winter environment");
                if (!baseObject.activeSelf || winter == null ||
                    winter.GetComponentsInChildren<MeshRenderer>().Length == 0)
                    throw new Exception("Winter decorations or base environment are missing.");
                Debug.Log("PartyQuest map variant checks passed.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(environment);
            }
        }
    }
}
