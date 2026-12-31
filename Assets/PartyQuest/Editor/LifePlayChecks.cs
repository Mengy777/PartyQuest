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
        private static PhysicalHandDriver testHand;
        private static CharacterContacts testContacts;
        private static Vector3 handStart;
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
            if (EditorApplication.timeSinceStartup - SessionState.GetFloat(Flag + ".Start", 0) > 600)
            { Finish(false, "timeout"); return; }
            if (!EditorApplication.isPlaying) return;
            var life = Object.FindFirstObjectByType<HouseLife>();
            if (life == null || !life.Ready) return;
            if (!life.Navigation.Available) { Finish(false, "navigation unavailable"); return; }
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
                    stairActor.Command(LifeActivity.Pause, null);
                    var fore = stairActor.Rig.FindBone("lForearmBend", "lForearm", "LeftForeArm");
                    if (fore == null) { Finish(false, "missing forearm"); return; }
                    handStart = fore.position;
                    testHand = PhysicalHandDriver.Create("RightHand", null);
                    testHand.SetTracked(true); testHand.SetTarget(new Pose(handStart, Quaternion.identity), true, true);
                    Physics.SyncTransforms();
                    testContacts = CharacterContacts.TryGrip(testHand, handStart, 0.13f);
                    if (testContacts != stairActor.GetComponent<CharacterContacts>() || testContacts.Puppet == null
                        || !testContacts.Puppet.Active || !testContacts.Puppet.IsHolding || testContacts.Puppet.PartCount < 12)
                    { Finish(false, "physical limb grip"); return; }
                    stage = 3; stairStart = Time.time; return;
                }
                if (Time.time - stairStart > 45f) Finish(false, "descent stalled at " + stairActor.transform.position + " " + stairActor.NavigationDebug);
                return;
            }
            if (stage == 3)
            {
                float t = Time.time - stairStart;
                testHand.SetTarget(new Pose(handStart + Vector3.up * Mathf.Min(0.20f, t * 0.12f), Quaternion.identity), true);
                if (t < 1.5f) return;
                var pose = testContacts.Puppet.CapturePose();
                var entry = new SandboxSnapshot.Entry { id = 1, position = upper, rotation = Quaternion.identity, physicalPose = pose };
                var restored = JsonUtility.FromJson<SandboxSnapshot.Entry>(JsonUtility.ToJson(entry));
                if (restored.physicalPose == null || !testContacts.RestorePhysicalPose(restored.physicalPose))
                { Finish(false, "physical pose snapshot"); return; }
                testContacts.ReleaseGrip(testHand);
                if (testContacts.Puppet.IsHolding) { Finish(false, "physical grip release"); return; }
                Object.Destroy(testHand.gameObject); stage = 4; stairStart = Time.time; return;
            }
            if (stage == 4)
            {
                if (!testContacts.Puppet.Active)
                {
                    if (!CheckTransfers(stairActor)) return;
                    Finish(true, "stairs, roster, Frank seat, body contacts, physical grip, recovery, two-hand hold, NPC transfer and door state");
                    return;
                }
                if (Time.time - stairStart > 25f) Finish(false, "physical recovery timed out");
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
            stairActor = first; stairActor.ApplyGlobalPause(false);
            if (!stairActor.PlaceAt(lower) || !stairActor.NavigateTo(upper))
            { Finish(false, "ascent path rejected"); return; }
            stage = 1; stairStart = Time.time;
        }
    }
}
