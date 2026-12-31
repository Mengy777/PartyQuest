using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace PartyQuest
{
    public enum LifeActivity { Roam, Seat, Kitchen, Fireplace, HotTub, Control, Conversation, Follow, Pause }

    // Shared reservations prevent two people from using the same chair or appliance.
    public sealed class HouseLife : MonoBehaviour
    {
        public sealed class Stop
        {
            public LifeActivity kind;
            public Vector3 approach, seat, facing;
            public DoorHinge door;
            public WorldControl control;
            public Vector3 center;
            public HouseActor owner;
            public bool frankOnly, reservedByPlayer;
            public float eyeHeight = 1.2f;
        }

        internal Stop PlayerChair(Vector3 feet)
        {
            float best = 1.6f * 1.6f;
            Stop result = null;
            foreach (var chair in stops)
            {
                if (chair.kind != LifeActivity.Seat || chair.frankOnly || chair.owner != null || chair.reservedByPlayer) continue;
                float distance = (chair.approach - feet).sqrMagnitude;
                if (distance >= best || Mathf.Abs(feet.y - chair.approach.y) > 0.22f) continue;
                if (Physics.Linecast(feet + Vector3.up, chair.seat + Vector3.up, 1, QueryTriggerInteraction.Ignore)) continue;
                result = chair; best = distance;
            }
            return result;
        }

        public HouseNavigation Navigation { get; private set; }
        public readonly List<HouseActor> Actors = new List<HouseActor>();
        private readonly List<Stop> stops = new List<Stop>();
        private readonly List<Vector3> roam = new List<Vector3>();
        private readonly List<Grabbable> food = new List<Grabbable>();
        private readonly List<HouseActor> stairQueue = new List<HouseActor>();
        private HouseActor stairOwner;
        private Transform environment;
        public bool RosterReady { get; internal set; }
        public bool Ready { get; private set; }
        public bool Paused { get; private set; }
        private Camera view;
        public Camera View { get { if (view == null) view = Camera.main; return view; } }

        private static readonly Vector3[] Rooms = {
            new Vector3(-4.8f,0,-3.2f), new Vector3(-2.5f,0,-4.8f), new Vector3(-1.5f,0,-1.8f),
            new Vector3(1.1f,0,-2.8f), new Vector3(3.6f,0,-2.1f), new Vector3(6.1f,0,-1.9f),
            new Vector3(7.0f,0,1.0f), new Vector3(5.0f,0,1.6f), new Vector3(0,0,3.6f),
            new Vector3(-1.4f,3.16f,0.2f), new Vector3(-4.6f,3.16f,0.1f),
            new Vector3(-6.0f,3.16f,3.5f), new Vector3(3.0f,3.16f,0.6f),
            new Vector3(5.7f,3.16f,2.3f), new Vector3(7.7f,3.16f,-1.8f),
            new Vector3(-3.0f,0,-7.5f), new Vector3(-5.5f,0,-10.8f),
            new Vector3(0.8f,0,-10.0f), new Vector3(4.6f,0,-13.4f), new Vector3(1.8f,0,-15.1f)
        };

        public void Initialize(HouseNavigation navigation, Transform root)
        {
            Navigation = navigation; environment = root;
            StartCoroutine(Discover());
        }

        private System.Collections.IEnumerator Discover()
        {
            while (Navigation != null && !Navigation.Ready) yield return null;
            if (Navigation == null || !Navigation.Available || environment == null) { Ready = true; yield break; }
            foreach (var p in Rooms)
                if (Navigation.Sample(p + Vector3.up * 0.03f, 0.85f, out var point)) roam.Add(point);
            var renderers = environment.GetComponentsInChildren<MeshRenderer>(true);
            foreach (var r in renderers)
            {
                string n = r.name;
                if (n == "DiningFrankChair") AddFrankChair(r.bounds);
                else if (n == "SofaSmall" || n == "SofaBig" || n == "SofaBigLeather" ||
                    n == "ChairLeather_LOD0" ||
                    n.StartsWith("LawnChair", System.StringComparison.Ordinal))
                    AddFurnitureSeats(r);
                else if (n == "Fridge_Prefab") AddStop(r.bounds, LifeActivity.Kitchen,
                    FindDoor("SM_Door_Top"), null);
                else if (n == "Fireplace") AddStop(r.bounds, LifeActivity.Fireplace, null, null);
                else if (n == "mHEP_HotTub") AddStop(r.bounds, LifeActivity.HotTub, null, null);
            }
            foreach (var c in environment.GetComponentsInChildren<WorldControl>(true))
            {
                if (c.IsLight || (c.Surface != null && c.name == "Screen"))
                    AddStop(new Bounds(c.Center, Vector3.one * 0.25f), LifeActivity.Control, null, c);
            }
            foreach (var item in environment.GetComponentsInChildren<Grabbable>(true))
                if (item.name.StartsWith("FridgeFood_", System.StringComparison.Ordinal)) food.Add(item);
            Ready = true;
            Debug.Log("PartyQuest life ready. Rooms " + roam.Count + ", stops " + stops.Count + ", food " + food.Count);
        }

        private void AddFrankChair(Bounds bounds)
        {
            // The source chair faces the dining table along -X. Its back is on +X.
            Vector3 seat = new Vector3(bounds.center.x - 0.025f, bounds.min.y, bounds.center.z);
            Vector3 entry = seat + Vector3.left * 0.85f;
            if (!Navigation.Sample(entry, 0.85f, out var approach)) return;
            seat.y = approach.y;
            stops.Add(new Stop { kind = LifeActivity.Seat, approach = approach, seat = seat,
                facing = Vector3.right, center = bounds.center, frankOnly = true });
        }

        private void AddFurnitureSeats(MeshRenderer renderer)
        {
            var filter = renderer.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null || !filter.sharedMesh.isReadable)
            { AddStop(renderer.bounds, LifeActivity.Seat, null, null); return; }
            Bounds b = renderer.bounds;
            var vertices = filter.sharedMesh.vertices;
            Vector3 upper = Vector3.zero; int count = 0;
            float top = b.min.y + b.size.y * 0.78f;
            int stride = Mathf.Max(1, vertices.Length / 2500);
            for (int i = 0; i < vertices.Length; i += stride)
            {
                Vector3 p = renderer.transform.TransformPoint(vertices[i]);
                if (p.y < top) continue;
                upper += p; count++;
            }
            Vector3 back = count > 0 ? Vector3.ProjectOnPlane(upper / count - b.center, Vector3.up) : Vector3.zero;
            if (back.sqrMagnitude < 0.0025f)
                back = Vector3.ProjectOnPlane(b.center - new Vector3(0, b.center.y, -2), Vector3.up);
            if (back.sqrMagnitude < 0.001f) back = Vector3.forward;
            back.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, back);
            float depth = Mathf.Abs(back.x) * b.extents.x + Mathf.Abs(back.z) * b.extents.z;
            float width = Mathf.Abs(side.x) * b.extents.x + Mathf.Abs(side.z) * b.extents.z;
            int seats = Mathf.Clamp(Mathf.FloorToInt(width * 2f / 0.78f), 1, 3);
            for (int i = 0; i < seats; i++)
            {
                float lateral = (i - (seats - 1) * 0.5f) * Mathf.Min(0.88f, width * 1.5f / seats);
                Vector3 seat = b.center + side * lateral - back * Mathf.Min(depth * 0.10f, 0.10f);
                seat.y = b.min.y;
                Vector3 entry = seat - back * (depth + 0.48f);
                if (!Navigation.Sample(entry, 0.7f, out var approach)) continue;
                seat.y = approach.y;
                float cushion = 0.46f;
                float nearest = 0.16f;
                for (int j = 0; j < vertices.Length; j += stride)
                {
                    Vector3 d = renderer.transform.TransformPoint(vertices[j]) - seat;
                    float r = d.x * d.x + d.z * d.z;
                    if (r >= nearest || d.y < 0.32f || d.y > 0.59f) continue;
                    nearest = r; cushion = d.y;
                }
                stops.Add(new Stop { kind = LifeActivity.Seat, approach = approach, seat = seat,
                    eyeHeight = cushion + 0.74f, facing = back, center = seat + Vector3.up * 0.5f });
            }
        }

        private DoorHinge FindDoor(string name)
        {
            foreach (var door in environment.GetComponentsInChildren<DoorHinge>(true))
                if (door.name.Equals(name, System.StringComparison.OrdinalIgnoreCase)) return door;
            return null;
        }

        private void AddStop(Bounds b, LifeActivity kind, DoorHinge door, WorldControl control)
        {
            Vector3 center = b.center;
            float y = b.min.y + 0.03f;
            if (kind == LifeActivity.Control) y -= 1.3f;
            var dirs = new[] { Vector3.forward, Vector3.back, Vector3.right, Vector3.left };
            float best = float.MaxValue;
            Vector3 approach = Vector3.zero, facing = Vector3.forward;
            bool found = false;
            foreach (var dir in dirs)
            {
                float extent = Mathf.Abs(dir.x) * b.extents.x + Mathf.Abs(dir.z) * b.extents.z;
                var p = center + dir * (extent + 0.52f); p.y = y;
                if (!Navigation.Sample(p, 0.72f, out var hit)) continue;
                float score = (hit - p).sqrMagnitude;
                // Prefer the side facing the main part of the house.
                Vector3 inside = Vector3.ProjectOnPlane(new Vector3(0, y, -2) - center, Vector3.up).normalized;
                score += (1f - Vector3.Dot(dir, inside)) * 0.12f;
                if (score >= best) continue;
                best = score; approach = hit; facing = dir; found = true;
            }
            if (!found) return;
            var seat = center; seat.y = approach.y;
            stops.Add(new Stop { kind = kind, approach = approach, seat = seat, facing = facing,
                door = door, control = control, center = center });
        }

        public void Register(HouseActor actor) { if (!Actors.Contains(actor)) Actors.Add(actor); actor.ApplyGlobalPause(Paused); }
        public void Unregister(HouseActor actor) { Actors.Remove(actor); Release(actor); ReleaseStairPass(actor); }
        public void SetPaused(bool value)
        {
            Paused = value;
            if (value) { stairOwner = null; stairQueue.Clear(); }
            foreach (var actor in Actors) if (actor != null) actor.ApplyGlobalPause(value);
        }

        public void ResetActors()
        {
            SetPaused(false);
            foreach (var actor in Actors)
            {
                if (actor == null || actor.IsSpawned) continue;
                int index = actor.RosterIndex;
                actor.RestorePose(SpawnPoint(index), Quaternion.Euler(0, (index * 137.5f) % 360f, 0), false, false);
                if (actor.IsFrank) actor.SeatAtAssignedChair();
            }
        }

        // A narrow staircase admits one walking agent at a time. Requests are FIFO.
        public bool RequestStairPass(HouseActor actor)
        {
            if (stairOwner == actor) return true;
            if (stairOwner == null && stairQueue.Count == 0) { stairOwner = actor; return true; }
            if (!stairQueue.Contains(actor)) stairQueue.Add(actor);
            while (stairQueue.Count > 0 && stairQueue[0] == null) stairQueue.RemoveAt(0);
            if (stairOwner != null || stairQueue.Count == 0 || stairQueue[0] != actor) return false;
            stairQueue.RemoveAt(0); stairOwner = actor; return true;
        }

        public void ReleaseStairPass(HouseActor actor)
        {
            if (stairOwner == actor) stairOwner = null;
            stairQueue.Remove(actor);
        }

        public Vector3 SpawnPoint(int index)
        {
            var p = Rooms[index % Rooms.Length];
            if (Navigation != null && Navigation.Sample(p + Vector3.up * 0.03f, 1.15f, out var hit))
            {
                foreach (var a in Actors)
                    if (a != null && (a.transform.position - hit).sqrMagnitude < 0.65f * 0.65f)
                    {
                        foreach (var dir in new[] { Vector3.right, Vector3.left, Vector3.forward, Vector3.back })
                            if (Navigation.Sample(p + dir * 0.9f, 0.5f, out var alternate)) return alternate;
                    }
                return hit;
            }
            foreach (var r in roam) return r;
            return p;
        }

        public bool Pick(HouseActor actor, out Stop stop, out Vector3 destination)
        {
            stop = null; destination = actor.transform.position;
            if (Random.value < 0.58f)
            {
                LifeActivity preferred = PreferredActivity(actor);
                Stop best = null; float score = float.PositiveInfinity;
                foreach (var candidate in stops)
                {
                    if (candidate.kind != preferred || candidate.reservedByPlayer || candidate.owner != null || (candidate.frankOnly && !actor.IsFrank)
                        || (preferred == LifeActivity.Kitchen && food.Count == 0)) continue;
                    float d = (candidate.approach - actor.transform.position).sqrMagnitude + Random.Range(0f, 8f);
                    if (d >= score || !actor.CanReach(candidate.approach)) continue;
                    best = candidate; score = d;
                }
                if (best != null) { best.owner = actor; stop = best; destination = best.approach; return true; }
            }
            // Most activities are ordinary walks. Stops are reserved until the actor leaves.
            int start = Random.Range(0, stops.Count + 3);
            if (start < stops.Count)
            {
                for (int i = 0; i < stops.Count; i++)
                {
                    var candidate = stops[(start + i) % stops.Count];
                    if (candidate.reservedByPlayer || candidate.owner != null || (candidate.frankOnly && !actor.IsFrank)
                        || (candidate.kind == LifeActivity.Kitchen && food.Count == 0)) continue;
                    if (!actor.CanReach(candidate.approach)) continue;
                    candidate.owner = actor; stop = candidate; destination = candidate.approach; return true;
                }
            }
            if (roam.Count == 0) return false;
            int offset = Random.Range(0, roam.Count);
            for (int i = 0; i < roam.Count; i++)
            {
                var p = roam[(offset + i) % roam.Count];
                if ((p - actor.transform.position).sqrMagnitude > 2f && actor.CanReach(p))
                { destination = p; return true; }
            }
            return false;
        }

        private static LifeActivity PreferredActivity(HouseActor actor)
        {
            if (actor.IsFrank) return LifeActivity.Seat;
            // A staggered, repeating evening schedule keeps the house active.
            float hour = ((HouseWeather.Day ? 12f : 22f) + Time.time / 60f + (actor.RosterIndex % 4) * 0.4f) % 24f;
            if (hour >= 23f || hour < 2f) return LifeActivity.Seat;
            switch (actor.CharacterName.ToLowerInvariant())
            {
                case "amy": case "lety": case "vickie": return LifeActivity.HotTub;
                case "ashley": case "brittney": case "leah": case "rachael": return LifeActivity.Kitchen;
                case "dan": case "derek": case "patrick": return LifeActivity.Fireplace;
                default: return actor.RosterIndex % 2 == 0 ? LifeActivity.Seat : LifeActivity.Control;
            }
        }

        public Stop Reserve(HouseActor actor, LifeActivity kind)
        {
            if (kind == LifeActivity.Seat && actor.IsFrank)
                foreach (var chair in stops)
                    if (chair.frankOnly && chair.owner == null && actor.CanReach(chair.approach))
                    { chair.owner = actor; return chair; }
            foreach (var stop in stops)
                if (stop.kind == kind && !stop.frankOnly && !stop.reservedByPlayer && stop.owner == null && actor.CanReach(stop.approach))
                { stop.owner = actor; return stop; }
            return null;
        }

        public Stop ReserveNearest(HouseActor actor, LifeActivity kind, Vector3 point, float radius)
        {
            Stop best = null; float distance = radius * radius;
            foreach (var candidate in stops)
            {
                float d = (candidate.approach - point).sqrMagnitude;
                if (candidate.kind != kind || (candidate.frankOnly && !actor.IsFrank) || candidate.reservedByPlayer || candidate.owner != null
                    || d >= distance || !actor.CanReach(candidate.approach)) continue;
                best = candidate; distance = d;
            }
            if (best != null) best.owner = actor;
            return best;
        }

        public void Release(HouseActor actor)
        {
            foreach (var stop in stops) if (stop.owner == actor) stop.owner = null;
        }

        public Grabbable TakeFood(HouseActor actor, Vector3 center)
        {
            foreach (var item in food)
                if (item != null && !item.IsHeld && (item.transform.position - center).sqrMagnitude < 4f
                    && item.TakeForNpc(actor.Rig.NpcGrip)) return item;
            return null;
        }

        public Grabbable TakeCarriedNear(PhysicalHandDriver hand, Vector3 point)
        {
            HouseActor best = null; float distance = 0.24f * 0.24f;
            foreach (var actor in Actors)
            {
                if (actor == null) continue;
                float d = actor.CarriedDistanceSquared(point);
                if (d < distance) { distance = d; best = actor; }
            }
            return best != null ? best.TakeCarried(hand) : null;
        }

        public bool OfferToNearbyActor(Grabbable item, PhysicalHandDriver hand)
        {
            if (item == null) return false;
            HouseActor best = null; float distance = 0.45f * 0.45f;
            foreach (var actor in Actors)
            {
                if (actor == null || !actor.CanReceiveItem(item.transform.position, 0.45f)) continue;
                float d = (actor.Rig.NpcGrip.position - item.transform.position).sqrMagnitude;
                if (d < distance) { distance = d; best = actor; }
            }
            return best != null && best.ReceiveItem(item, hand);
        }

        public bool Pair(HouseActor actor)
        {
            HouseActor best = null; float distance = 4f * 4f;
            foreach (var other in Actors)
            {
                if (other == null || other == actor || !other.CanChat) continue;
                float d = (other.transform.position - actor.transform.position).sqrMagnitude;
                if (d < distance) { best = other; distance = d; }
            }
            if (best == null) return false;
            Vector3 direction = Vector3.ProjectOnPlane(best.transform.position - actor.transform.position, Vector3.up).normalized;
            if (direction.sqrMagnitude < 0.1f) direction = actor.transform.forward;
            Vector3 mid = (best.transform.position + actor.transform.position) * 0.5f;
            if (!Navigation.Sample(mid - direction * 0.65f, 0.6f, out var a)
                || !Navigation.Sample(mid + direction * 0.65f, 0.6f, out var b)
                || !actor.CanReach(a) || !best.CanReach(b)) return false;
            actor.BeginChat(best, a); best.BeginChat(actor, b);
            Vector3 side = Vector3.Cross(Vector3.up, direction);
            if (Navigation.Sample(mid + side * 1.05f, 0.35f, out var c))
                foreach (var guest in Actors)
                {
                    if (guest == null || guest == actor || guest == best || !guest.CanChat ||
                        (guest.transform.position - c).sqrMagnitude > 6.25f || !guest.CanReach(c)) continue;
                    guest.BeginChat(actor, c);
                    break;
                }
            return true;
        }

        public HouseActor Nearest(Vector3 position, Vector3 forward)
        {
            HouseActor best = null; float score = float.MaxValue;
            foreach (var a in Actors)
            {
                if (a == null) continue;
                Vector3 d = a.transform.position + Vector3.up * 1.3f - position;
                if (d.magnitude > 7f || Vector3.Dot(d.normalized, forward) < 0.25f) continue;
                float s = d.sqrMagnitude / Mathf.Max(0.25f, Vector3.Dot(d.normalized, forward));
                if (s < score) { score = s; best = a; }
            }
            return best;
        }
    }
}
