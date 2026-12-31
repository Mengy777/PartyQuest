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
        private static float stairStart;
        private static int stage;
        private static HouseActor stairActor;
        private static Vector3 lower, upper;
        private static readonly Dictionary<int, Vector3> positions = new Dictionary<int, Vector3>();

        static LifePlayChecks()
        {
            if (SessionState.GetBool(Flag, false)) EditorApplication.update += Tick;
        }

        public static void RunSoak()
        {
            SessionState.SetBool(Flag + ".Soak",true);
            Run();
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
            SessionState.SetBool(Flag + ".Soak",false);
            EditorApplication.update -= Tick;
            EditorApplication.Exit(ok ? 0 : 1);
        }

        private static bool CheckTransfers(HouseActor actor)
        {
            GameObject itemObject = null;
            PhysicalHandDriver left = null, right = null;
            try
            {
                actor.Rig.SetNpcPose(0f, 0f, 0f, false, Vector3.zero, 1f, 0f);
                if (actor.Rig.NpcGrip == null) throw new System.Exception("missing NPC grip");
                Vector3 point = actor.Rig.NpcGrip.position;
                itemObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
                itemObject.name = "Temporary interaction check";
                itemObject.transform.position = point;
                itemObject.transform.localScale = Vector3.one * 0.12f;
                var rb = itemObject.AddComponent<Rigidbody>(); rb.isKinematic = true;
                var item = itemObject.AddComponent<Grabbable>();
                left = PhysicalHandDriver.Create("Left test", null);
                right = PhysicalHandDriver.Create("Right test", null);
                left.SetTracked(true); right.SetTracked(true);
                left.SetTarget(new Pose(point, Quaternion.identity), true, true);
                right.SetTarget(new Pose(point + Vector3.right * 0.1f, Quaternion.identity), true, true);
                Physics.SyncTransforms();
                if (!item.TryHold(left) || !item.TryHold(right)) throw new System.Exception("two-hand item grip");
                item.ReleaseHand(right);
                if (!actor.ReceiveItem(item, left) || actor.CarriedSnapshotId >= 0)
                    throw new System.Exception("NPC handoff");
                if (actor.TakeCarried(left) != item || !item.IsHeld) throw new System.Exception("NPC pickup");
                item.ReleaseHand(left);
                var door = Object.FindFirstObjectByType<DoorHinge>();
                if (door == null) throw new System.Exception("missing door");
                float amount = door.SnapshotAmount; bool open = door.IsOpen;
                door.RestoreState(0.5f, true);
                if (Mathf.Abs(door.SnapshotAmount - 0.5f) > 0.01f || !door.IsOpen)
                    throw new System.Exception("door snapshot");
                door.RestoreState(amount, open);
                return true;
            }
            catch (System.Exception e) { Finish(false, e.Message); return false; }
            finally
            {
                if (itemObject != null) Object.Destroy(itemObject);
                if (left != null) Object.Destroy(left.gameObject);
                if (right != null) Object.Destroy(right.gameObject);
            }
        }

        private static void Tick()
        {
            if (EditorApplication.timeSinceStartup - SessionState.GetFloat(Flag + ".Start", 0) > (SessionState.GetBool(Flag + ".Soak",false) ? 2700 : 600))
            { Finish(false, "timeout"); return; }
            if (!EditorApplication.isPlaying) return;
            var life = Object.FindFirstObjectByType<HouseLife>();
            if (life == null || !life.Ready) return;
            if (!life.Navigation.Available) { Finish(false, "navigation unavailable"); return; }
            if (stage == 4)
            {
                if (life.Actors.Count != 17) { Finish(false,"roster changed"); return; }
                foreach (var npc in life.Actors)
                {
                    if (npc == null || !(npc.transform.position.sqrMagnitude < 2500f) || npc.transform.position.y < -2f)
                    { Finish(false,"invalid NPC pose"); return; }
                }
                int cycle = (int)((Time.time-stairStart)/60);
                HouseWeather.Mode = cycle%3;
                HouseWeather.Day = cycle%2==0;
                if (cycle>=30) Finish(true,"30 minute house soak");
                return;
            }
            if (life.Actors.Count < 17) return;
            if (started < 0)
            {
                started = Time.time;
                foreach (var actor in life.Actors) if (actor != null) positions[actor.GetInstanceID()] = actor.transform.position;
                Debug.Log("Life checks: roster " + life.Actors.Count);
                return;
            }
            if (stage == 1)
            {
                if (stairActor != null && stairActor.transform.position.y > 2.9f)
                {
                    if (!stairActor.NavigateTo(lower)) { Finish(false, "descending path rejected"); return; }
                    stage = 2; stairStart = Time.time; return;
                }
                if (Time.time - stairStart > 45f) Finish(false, "ascent stalled at " + stairActor.transform.position + " " + stairActor.NavigationDebug);
                return;
            }
            if (stage == 2)
            {
                if (stairActor != null && Vector3.Distance(stairActor.transform.position, lower) < 0.4f)
                {
                    stairActor.Command(LifeActivity.Roam, null);
                    stairActor.Command(LifeActivity.Pause, null);
                    var contacts = stairActor.GetComponent<CharacterContacts>();
                    if (contacts == null || !contacts.GetComponent<Rigidbody>().isKinematic)
                    { Finish(false, "unstable body"); return; }
                    if (!CheckTransfers(stairActor)) return;
                    stairActor.Command(LifeActivity.Roam, null);
                    stairActor.NavigateTo(lower);
                    contacts.Push(new Vector3(12f, 25f, 0f), lower);
                    stage = 3; stairStart = Time.time; return;
                }
                if (Time.time - stairStart > 45f) Finish(false, "descent stalled at " + stairActor.transform.position + " " + stairActor.NavigationDebug);
                return;
            }
            if (stage == 3)
            {
                if (Time.time - stairStart < 0.3f) return;
                var shift = stairActor.transform.position - lower;
                if (Mathf.Abs(shift.y) > 0.3f || shift.magnitude > 0.8f || Vector3.Dot(stairActor.transform.up, Vector3.up) < 0.99f)
                { Finish(false, "unstable push " + shift); return; }
                if (Object.FindFirstObjectByType<SandboxController>() != null) { Finish(false, "sandbox active"); return; }
                var player = Object.FindFirstObjectByType<QuestPlayer>();
                var sandbox = player.gameObject.AddComponent<SandboxController>();
                sandbox.Prepare(player.transform.Find("Head"));
                if (sandbox.Count(false)==0) { Finish(false,"empty item catalog"); return; }
                int id=0;
                string result=sandbox.SpawnAt(false,id,lower+Vector3.up*0.4f,Quaternion.identity);
                if (!result.StartsWith("Spawned") || sandbox.SpawnedCount!=1) { Finish(false,"spawn: "+result); return; }
                sandbox.ClearSpawned();
                if (sandbox.SpawnedCount!=0) { Finish(false,"catalog cleanup"); return; }
                foreach (var key in new[]{"PartyQuestRain","PartyQuestSurface","PartyQuestNightSky","PartyQuestMenu"})
                {
                    var shader = Resources.Load<Shader>(key);
                    if (shader==null || ShaderUtil.ShaderHasError(shader)) { Finish(false,key); return; }
                }
                if (SessionState.GetBool(Flag + ".Soak",false)) { stage=4; stairStart=Time.time; return; }
                Finish(true, "normal mode, stairs, roster, seat, upright push, transfer, catalog and shaders");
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
            if (life.Navigation.Sample(new Vector3(-1.4f, 3.19f, 0.2f), 1.2f, out var upstairsPoint))
                foreach (var actor in life.Actors)
                    if (actor != null && actor.transform.position.y < 0.7f && actor.CanReach(upstairsPoint)) { upstairs = true; break; }
            if (life.Navigation.Sample(new Vector3(-5.5f, 0.03f, -10.8f), 1.2f, out var outside))
                foreach (var actor in life.Actors)
                    if (actor != null && actor.transform.position.z > -6f && actor.CanReach(outside)) { yard = true; break; }
            var first = life.Actors[0];
            foreach (var actor in life.Actors)
            {
                if (CharacterLibrary.IsPlayerAvatar(actor.CharacterName)) { Finish(false, "player in roster"); return; }
                if (actor.GetComponent<CharacterContacts>() == null || actor.GetComponentsInChildren<CapsuleCollider>().Length < 8)
                { Finish(false, "missing body contacts: " + actor.CharacterName); return; }
                if (actor.IsFrank && !actor.Seated) { Finish(false, "Frank not seated at assigned chair"); return; }
            }
            first.Command(LifeActivity.Pause, null);
            if (!first.IsPaused) { Finish(false, "pause command"); return; }
            first.Command(LifeActivity.Roam, null);
            if (first.IsPaused) { Finish(false, "resume command"); return; }
            var json = JsonUtility.ToJson(new SandboxSnapshot.Entry { id = 4, position = upper, rotation = Quaternion.identity });
            if (JsonUtility.FromJson<SandboxSnapshot.Entry>(json).id != 4) { Finish(false, "snapshot JSON"); return; }
            if (!upstairs || !yard) { Finish(false, "upstairs " + upstairs + ", yard " + yard); return; }
            if (!life.Navigation.Sample(new Vector3(-0.65f, 0.25f, 4.15f), 1.1f, out lower)
                || !life.Navigation.Sample(new Vector3(-0.65f, 3.18f, -0.25f), 1.1f, out upper))
            { Finish(false, "stair endpoints unavailable"); return; }
            Debug.Log("Stair test from " + lower + " to " + upper);
            life.SetPaused(true);
            stairActor = life.Actors.Find(a => a != null && !a.IsFrank && !a.Seated);
            if (stairActor == null) { Finish(false, "no mobile resident"); return; }
            stairActor.ApplyGlobalPause(false);
            if (!stairActor.PlaceAt(lower) || !stairActor.NavigateTo(upper))
            { Finish(false, "ascent path rejected"); return; }
            stage = 1; stairStart = Time.time;
        }
    }
}
