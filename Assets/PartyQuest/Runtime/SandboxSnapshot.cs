using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PartyQuest
{
    [Serializable]
    public sealed class SandboxSnapshot
    {
        [Serializable] public sealed class Entry
        {
            public int id;
            public Vector3 position;
            public Quaternion rotation;
            public bool seated, paused;
        }
        public int version = 1;
        public List<Entry> items = new List<Entry>();
        public List<Entry> actors = new List<Entry>();
        public List<Entry> spawnedItems = new List<Entry>();
        public List<Entry> spawnedActors = new List<Entry>();
        private static SandboxSnapshot pending;
        private static string PathName => System.IO.Path.Combine(Application.persistentDataPath, "partyquest-sandbox.json");
        public static bool Exists => File.Exists(PathName);

        private static bool Finite(Vector3 p) => !float.IsNaN(p.x) && !float.IsNaN(p.y) && !float.IsNaN(p.z)
            && !float.IsInfinity(p.x) && !float.IsInfinity(p.y) && !float.IsInfinity(p.z) && p.sqrMagnitude < 10000f;
        private static bool Valid(Entry e) => e != null && Finite(e.position)
            && !float.IsNaN(e.rotation.x) && !float.IsNaN(e.rotation.y)
            && !float.IsNaN(e.rotation.z) && !float.IsNaN(e.rotation.w)
            && Quaternion.Dot(e.rotation, e.rotation) > 0.5f;

        public static string Save(HouseLife life, SandboxController sandbox)
        {
            if (life == null || !life.Ready || sandbox == null) return "World not ready";
            var data = new SandboxSnapshot();
            foreach (var item in UnityEngine.Object.FindObjectsByType<Grabbable>(FindObjectsSortMode.None))
            {
                if (item.IsHeld || item.SnapshotId < 0 || item.AtHome) continue;
                data.items.Add(new Entry { id = item.SnapshotId, position = item.transform.position, rotation = item.transform.rotation });
            }
            foreach (var actor in life.Actors)
            {
                if (actor == null) continue;
                var e = new Entry { id = actor.IsSpawned ? sandbox.SpawnIndex(actor.gameObject) : actor.RosterIndex,
                    position = actor.SavePosition, rotation = actor.transform.rotation, seated = actor.Seated, paused = actor.IsPaused };
                if (actor.IsSpawned) data.spawnedActors.Add(e); else data.actors.Add(e);
            }
            foreach (var obj in sandbox.Spawned)
            {
                if (obj == null || obj.GetComponent<HouseActor>() != null) continue;
                var item = obj.GetComponent<Grabbable>();
                if (item == null || item.IsHeld) continue;
                data.spawnedItems.Add(new Entry { id = sandbox.SpawnIndex(obj), position = obj.transform.position, rotation = obj.transform.rotation });
            }
            try
            {
                string tmp = PathName + ".tmp";
                File.WriteAllText(tmp, JsonUtility.ToJson(data));
                if (File.Exists(PathName))
                {
                    File.Copy(PathName, PathName + ".bak", true);
                    File.Delete(PathName);
                }
                File.Move(tmp, PathName);
                return "Sandbox saved";
            }
            catch (Exception e) { Debug.LogWarning("PartyQuest save: " + e.Message); return "Save failed"; }
        }

        public static bool Load()
        {
            try
            {
                if (!Exists || new FileInfo(PathName).Length > 1000000) return false;
                var data = JsonUtility.FromJson<SandboxSnapshot>(File.ReadAllText(PathName));
                if (data == null || data.version != 1 || data.items == null || data.actors == null
                    || data.spawnedItems == null || data.spawnedActors == null) return false;
                pending = data;
                SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex, LoadSceneMode.Single);
                return true;
            }
            catch (Exception e) { Debug.LogWarning("PartyQuest load: " + e.Message); return false; }
        }

        public static void RestorePending(HouseLife life, CharacterLibrary library)
        {
            var data = pending; pending = null;
            if (data == null || life == null) return;
            var items = new Dictionary<int, Grabbable>();
            foreach (var item in UnityEngine.Object.FindObjectsByType<Grabbable>(FindObjectsSortMode.None))
                if (item.SnapshotId >= 0) items[item.SnapshotId] = item;
            foreach (var e in data.items)
                if (Valid(e) && items.TryGetValue(e.id, out var item)) item.RestoreWorldPose(e.position, e.rotation);
            foreach (var e in data.actors)
                if (Valid(e))
                    foreach (var actor in life.Actors)
                        if (actor != null && !actor.IsSpawned && actor.RosterIndex == e.id)
                        { actor.RestorePose(e.position, e.rotation, e.seated, e.paused); break; }
            var sandbox = UnityEngine.Object.FindFirstObjectByType<SandboxController>();
            var player = UnityEngine.Object.FindFirstObjectByType<QuestPlayer>();
            if (sandbox == null || player == null) return;
            sandbox.Prepare(player.transform.Find("Head"));
            foreach (var e in data.spawnedItems)
                if (Valid(e)) sandbox.SpawnAt(false, e.id, e.position, e.rotation);
            foreach (var e in data.spawnedActors)
            {
                if (!Valid(e)) continue;
                var actor = sandbox.RestoreActor(e.id, e.position, e.rotation);
                if (actor != null) actor.RestorePose(e.position, e.rotation, e.seated, e.paused);
            }
            Physics.SyncTransforms();
            Debug.Log("PartyQuest sandbox snapshot restored.");
        }
    }
}