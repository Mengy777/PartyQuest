using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PartyQuest.Editor
{
    // Runs against the imported house in Play mode, without producing an APK.
    [InitializeOnLoad]
    public static class LifePlayChecks
    {
        private const string Flag = "PartyQuest.LifeChecks.Active";
        private static float started = -1f, beginPlay;
        private static readonly Dictionary<int, Vector3> positions = new Dictionary<int, Vector3>();

        static LifePlayChecks()
        {
            if (SessionState.GetBool(Flag, false)) EditorApplication.update += Tick;
        }

        public static void Run()
        {
            EditorSceneManager.OpenScene("Assets/PartyQuest/Scenes/House.unity");
            SessionState.SetBool(Flag, true);
            SessionState.SetFloat(Flag + ".Start", (float)EditorApplication.timeSinceStartup);
            EditorApplication.update += Tick;
            EditorApplication.EnterPlaymode();
        }

        private static void Finish(bool ok, string message)
        {
            Debug.Log((ok ? "PARTYQUEST LIFE CHECK PASSED " : "PARTYQUEST LIFE CHECK FAILED ") + message);
            SessionState.SetBool(Flag, false);
            EditorApplication.update -= Tick;
            EditorApplication.Exit(ok ? 0 : 1);
        }

        private static void Tick()
        {
            if (EditorApplication.timeSinceStartup - SessionState.GetFloat(Flag + ".Start", 0) > 600)
            { Finish(false, "timeout"); return; }
            if (!EditorApplication.isPlaying) return;
            var life = Object.FindFirstObjectByType<HouseLife>();
            if (life == null || !life.Ready) return;
            if (!life.Navigation.Available) { Finish(false, "navigation unavailable"); return; }
            if (life.Actors.Count < 19) return;
            if (started < 0)
            {
                started = Time.time;
                foreach (var actor in life.Actors) if (actor != null) positions[actor.GetInstanceID()] = actor.transform.position;
                Debug.Log("Life checks: roster " + life.Actors.Count);
                return;
            }
            if (Time.time - started < 18f) return;
            int moved = 0;
            foreach (var actor in life.Actors)
                if (actor != null && positions.TryGetValue(actor.GetInstanceID(), out var p)
                    && (actor.transform.position - p).sqrMagnitude > 0.25f) moved++;
            if (moved < 2) { Finish(false, "only " + moved + " actors moved"); return; }
            var filter = new UnityEngine.AI.NavMeshQueryFilter { agentTypeID = life.Navigation.AgentType, areaMask = UnityEngine.AI.NavMesh.AllAreas };
            var diagnosticPath = new UnityEngine.AI.NavMeshPath();
            foreach (var p in new[] { new Vector3(-5.5f, 0.03f, -10.8f), new Vector3(-3,0,-7.5f),
                new Vector3(0.8f,0,-10), new Vector3(4.6f,0,-13.4f), new Vector3(0,0,-5.5f),
                new Vector3(0,0,-6.5f), new Vector3(3,0,-7.5f) })
            {
                bool sampled = UnityEngine.AI.NavMesh.SamplePosition(p, out var hit, 2f, filter);
                bool path = sampled && UnityEngine.AI.NavMesh.CalculatePath(life.Actors[0].transform.position, hit.position, filter, diagnosticPath);
                Debug.Log("Yard probe " + p + " sample " + sampled + " hit " + hit.position + " path " + path + " status " + diagnosticPath.status);
            }
            bool upstairs = false, yard = false;
            if (life.Navigation.Sample(new Vector3(-1.4f, 3.19f, 0.2f), 1.2f, out var upper))
                foreach (var actor in life.Actors)
                    if (actor != null && actor.transform.position.y < 0.7f && actor.CanReach(upper)) { upstairs = true; break; }
            if (life.Navigation.Sample(new Vector3(-5.5f, 0.03f, -10.8f), 1.2f, out var outside))
                foreach (var actor in life.Actors)
                    if (actor != null && actor.transform.position.z > -6f && actor.CanReach(outside)) { yard = true; break; }
            var first = life.Actors[0];
            first.Command(LifeActivity.Pause, null);
            if (!first.IsPaused) { Finish(false, "pause command"); return; }
            first.Command(LifeActivity.Roam, null);
            if (first.IsPaused) { Finish(false, "resume command"); return; }
            var json = JsonUtility.ToJson(new SandboxSnapshot.Entry { id = 4, position = upper, rotation = Quaternion.identity });
            if (JsonUtility.FromJson<SandboxSnapshot.Entry>(json).id != 4) { Finish(false, "snapshot JSON"); return; }
            Finish(upstairs && yard, "moved " + moved + ", upstairs " + upstairs + ", yard " + yard);
        }
    }
}