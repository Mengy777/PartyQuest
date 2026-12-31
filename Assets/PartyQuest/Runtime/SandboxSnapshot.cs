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
            public int carriedId = -1;
            public int interactions;
            public string template;

        }
        [Serializable] public sealed class DoorEntry
        {
            public string key;
            public float amount;
            public bool open;
        }
        public int version = 3;
        public bool free, day;
        public int weather;
        public List<string> disabledControls = new List<string>();
        internal static bool Loading => pending != null;
        public List<DoorEntry> doors = new List<DoorEntry>();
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
            if (life == null || !life.RosterReady) return "World not ready";
            var data = new SandboxSnapshot { free = sandbox != null, day = HouseWeather.Day, weather = HouseWeather.Mode };
            foreach (var control in UnityEngine.Object.FindObjectsByType<WorldControl>(FindObjectsSortMode.None))
                if (!control.IsOn) data.disabledControls.Add(control.Key);
            foreach (var item in UnityEngine.Object.FindObjectsByType<Grabbable>(FindObjectsSortMode.None))
            {
                if (item.IsHeld || item.SnapshotId < 0 || item.AtHome) continue;
                data.items.Add(new Entry { id = item.SnapshotId, position = item.transform.position, rotation = item.transform.rotation });
            }
            foreach (var door in UnityEngine.Object.FindObjectsByType<DoorHinge>(FindObjectsSortMode.None))
                data.doors.Add(new DoorEntry { key = door.SnapshotKey, amount = door.SnapshotAmount, open = door.IsOpen });
            foreach (var actor in life.Actors)
            {
                if (actor == null || (actor.IsSpawned && sandbox == null)) continue;
                var e = new Entry { id = actor.IsSpawned ? sandbox.SpawnIndex(actor.gameObject) : actor.RosterIndex,
                    interactions = actor.Interactions, position = actor.SavePosition, rotation = actor.transform.rotation, seated = actor.Seated, paused = actor.IsPaused, carriedId = actor.CarriedSnapshotId };
                if (actor.IsSpawned) data.spawnedActors.Add(e); else data.actors.Add(e);
            }
            if (sandbox != null) foreach (var obj in sandbox.Spawned)
            {
                if (obj == null || obj.GetComponent<HouseActor>() != null) continue;
                var item = obj.GetComponent<Grabbable>();
                if (item == null || item.IsHeld) continue;
                data.spawnedItems.Add(new Entry { id = sandbox.SpawnIndex(obj), template = sandbox.NameAt(false,sandbox.SpawnIndex(obj)), position = obj.transform.position, rotation = obj.transform.rotation });
            }
            try
            {
                string tmp = PathName + ".tmp";
                File.WriteAllText(tmp, JsonUtility.ToJson(data));
                if (File.Exists(PathName))
                {
                    File.Replace(tmp, PathName, PathName + ".bak");
                }
                else File.Move(tmp, PathName);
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
                if (data == null || (data.version != 1 && data.version != 2 && data.version != 3) || data.items == null || data.actors == null
                    || data.spawnedItems == null || data.spawnedActors == null) return false;
                pending = data;
                SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex, LoadSceneMode.Single);
                return true;
            }
            catch (Exception e) { pending = null; Debug.LogWarning("PartyQuest load: " + e.Message); return false; }
        }

        private static void RestoreActorState(HouseActor actor, Entry e, Dictionary<int, Grabbable> items)
        {
            actor.Interactions = Mathf.Clamp(e.interactions, 0, 100000);
            actor.RestorePose(e.position, e.rotation, e.seated, e.paused);
            if (e.carriedId >= 0 && items.TryGetValue(e.carriedId, out var item)) actor.RestoreCarried(item);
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
            if (data.doors != null)
            {
                var doors = new Dictionary<string, DoorHinge>();
                foreach (var door in UnityEngine.Object.FindObjectsByType<DoorHinge>(FindObjectsSortMode.None))
                    doors[door.SnapshotKey] = door;
                foreach (var e in data.doors)
                    if (e != null && e.key != null && !float.IsNaN(e.amount) && doors.TryGetValue(e.key, out var door))
                        door.RestoreState(e.amount, e.open);
            }
            foreach (var e in data.actors)
                if (Valid(e))
                    foreach (var actor in life.Actors)
                        if (actor != null && !actor.IsSpawned && actor.RosterIndex == e.id)
                        { RestoreActorState(actor, e, items); break; }
            HouseWeather.Mode = Mathf.Clamp(data.weather,0,2);
            HouseWeather.Day = data.day;
            if (data.disabledControls != null)
                foreach (var control in UnityEngine.Object.FindObjectsByType<WorldControl>(FindObjectsSortMode.None))
                    if (control.Screen == null && control.IsOn == data.disabledControls.Contains(control.Key)) control.Toggle();
            var player = UnityEngine.Object.FindFirstObjectByType<QuestPlayer>();
            if (player == null) return;
            player.BeginSession(data.free || data.version < 3);
            var sandbox = player.Tools;
            Physics.SyncTransforms();
            if (sandbox == null) return;
            foreach (var e in data.spawnedItems)
            {
                if (!Valid(e) || string.IsNullOrEmpty(e.template)) continue;
                for (int i=0; i<sandbox.Count(false); i++)
                    if (sandbox.NameAt(false,i) == e.template) { sandbox.SpawnAt(false,i,e.position,e.rotation); break; }
            }
            foreach (var e in data.spawnedActors)
            {
                if (!Valid(e)) continue;
                var actor = sandbox.RestoreActor(e.id, e.position, e.rotation);
                if (actor != null) RestoreActorState(actor, e, items);
            }
            Physics.SyncTransforms();
            Debug.Log("PartyQuest sandbox snapshot restored.");
        }
    }
}