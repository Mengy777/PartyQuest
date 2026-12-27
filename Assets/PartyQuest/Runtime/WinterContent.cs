using System;
using UnityEngine;

namespace PartyQuest
{
    // The local manifest is optional. No Winter assets are included in the project.
    public sealed class WinterContent : ScriptableObject
    {
        public GameObject environmentOverlay;
        public Material skybox;
        [Tooltip("Exact names of base objects to hide before adding the overlay.")]
        public string[] hiddenBaseObjectNames = Array.Empty<string>();

        public static WinterContent Load()
        {
            return Resources.Load<WinterContent>("PartyQuestWinterContent");
        }

        public bool IsAvailable => environmentOverlay != null;

        public void Apply(Transform environment)
        {
            if (!IsAvailable || environment == null) return;
            if (hiddenBaseObjectNames != null && hiddenBaseObjectNames.Length != 0)
            {
                var names = new System.Collections.Generic.HashSet<string>(hiddenBaseObjectNames, StringComparer.Ordinal);
                var objects = environment.GetComponentsInChildren<Transform>(true);
                foreach (var item in objects)
                    if (item != environment && names.Contains(item.name))
                        item.gameObject.SetActive(false);
            }
            var overlay = Instantiate(environmentOverlay, environment, false);
            overlay.name = "Winter environment overlay";
            if (skybox != null) RenderSettings.skybox = skybox;
        }
    }
}
