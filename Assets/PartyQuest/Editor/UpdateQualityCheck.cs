using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace PartyQuest.Editor
{
    public static class UpdateQualityCheck
    {
        [MenuItem("PartyQuest/Check world update")]
        public static void Run()
        {
            var root = new GameObject("World update check");
            try
            {
                if (!ImportedHouse.TryCreate(root.transform, out _, out _, false))
                    throw new InvalidOperationException("Map could not be loaded.");
                var report = new StringBuilder();
                int renderers = 0, invalid = 0, doors = 0, items = 0;
                foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                {
                    renderers++;
                    var b = renderer.bounds;
                    bool finite = Finite(b.center) && Finite(b.extents);
                    foreach (var material in renderer.sharedMaterials)
                        if (material == null || material.shader == null) finite = false;
                    if (!finite) { invalid++; report.AppendLine("Invalid renderer " + renderer.name); }
                }
                doors = root.GetComponentsInChildren<DoorHinge>(true).Length;
                items = root.GetComponentsInChildren<Grabbable>(true).Length;
                int impacts = root.GetComponentsInChildren<PropImpactAudio>(true).Length;
                int switches = 0, screens = 0;
                foreach (var control in root.GetComponentsInChildren<WorldControl>(true))
                    if (control.IsLight) switches++; else screens++;
                if (switches < 10 || screens < 2)
                    throw new InvalidOperationException("Missing switches or screens.");
                report.Insert(0, "Renderers " + renderers + ", doors " + doors + ", items " + items
                    + ", switches " + switches + ", screens " + screens + ", impact sources " + impacts + ", invalid renderers " + invalid + "\n");
                Directory.CreateDirectory(".cache/coverage");
                File.WriteAllText(".cache/coverage/world-update.txt", report.ToString());
                if (renderers == 0 || doors == 0 || items == 0 || impacts != items || invalid != 0)
                    throw new InvalidOperationException(report.ToString());
                if (Enum.GetValues(typeof(WorldAudio.Effect)).Length != 6)
                    throw new InvalidOperationException("Audio effect table mismatch.");
                if (WorldAudio.InteriorWeight(Vector3.zero) < 0.99f ||
                    WorldAudio.InteriorWeight(new Vector3(30, 0, 30)) > 0.01f)
                    throw new InvalidOperationException("Ambience zone bounds invalid.");
                Debug.Log("PartyQuest world update checks passed. " + report);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private static bool Finite(Vector3 p) =>
            !float.IsNaN(p.x) && !float.IsNaN(p.y) && !float.IsNaN(p.z) &&
            !float.IsInfinity(p.x) && !float.IsInfinity(p.y) && !float.IsInfinity(p.z);
    }
}