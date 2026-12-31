using UnityEngine;

namespace PartyQuest
{
    public static class InteractionQueries
    {
        public const float Reach = 3f;
        private static readonly Collider[] Nearby = new Collider[64];

        public static bool Raycast(Vector3 origin, Vector3 direction, out RaycastHit hit, float distance = Reach)
        {
            // The first solid surface blocks interaction, including walls and closed furniture.
            return Physics.Raycast(origin, direction, out hit, distance, ~4, QueryTriggerInteraction.Ignore);
        }

        public static DoorHinge DoorAt(Vector3 origin, Vector3 direction)
        {
            return Raycast(origin, direction, out var hit) ? hit.collider.GetComponentInParent<DoorHinge>() : null;
        }

        public static bool Activate(Vector3 origin, Vector3 direction)
        {
            if (!Raycast(origin, direction, out var hit)) return false;
            var door = hit.collider.GetComponentInParent<DoorHinge>();
            if (door != null) { door.Toggle(); return true; }
            var control = hit.collider.GetComponentInParent<WorldControl>();
            if (control == null) return false;
            control.Toggle();
            return true;
        }

        public static bool ActivateNear(Vector3 point)
        {
            int count = Physics.OverlapSphereNonAlloc(point, 0.10f, Nearby, ~4, QueryTriggerInteraction.Ignore);
            WorldControl best = null;
            float distance = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                var control = Nearby[i].GetComponentInParent<WorldControl>();
                if (control == null) continue;
                float d = ((Nearby[i] is MeshCollider m && !m.convex ? Nearby[i].bounds.ClosestPoint(point) : Nearby[i].ClosestPoint(point)) - point).sqrMagnitude;
                if (d < distance) { distance = d; best = control; }
            }
            if (best == null) return false;
            best.Toggle();
            return true;
        }

        public static Grabbable ItemAt(Vector3 origin, Vector3 direction)
        {
            return Raycast(origin, direction, out var hit) ? hit.collider.GetComponentInParent<Grabbable>() : null;
        }

        public static Grabbable NearestItem(Vector3 position, float radius, PhysicalHandDriver hand = null)
        {
            int count = Physics.OverlapSphereNonAlloc(position, radius, Nearby, ~4, QueryTriggerInteraction.Ignore);
            Grabbable nearest = null;
            float best = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                var item = Nearby[i].GetComponentInParent<Grabbable>();
                if (item == null || (item.IsHeld && (hand == null || !item.CanJoin(hand)))) continue;
                Vector3 delta = Nearby[i].ClosestPoint(position) - position;
                float distance = delta.sqrMagnitude;
                if (distance >= best) continue;
                if (distance > 0.000225f && Physics.Raycast(position, delta.normalized, out var obstruction,
                    Mathf.Sqrt(distance) + 0.005f, ~4, QueryTriggerInteraction.Ignore)
                    && obstruction.collider.GetComponentInParent<Grabbable>() != item) continue;
                best = distance; nearest = item;
            }
            return nearest;
        }

        public static string Hint(Vector3 origin, Vector3 direction, bool xr)
        {
            if (!Raycast(origin, direction, out var hit)) return string.Empty;
            var door = hit.collider.GetComponentInParent<DoorHinge>();
            if (door != null) return xr ? string.Empty : (door.IsOpen ? "E: Close" : "E: Open");
            var control = hit.collider.GetComponentInParent<WorldControl>();
            if (control != null) return xr ? string.Empty : "E: Toggle";
            var item = hit.collider.GetComponentInParent<Grabbable>();
            return item != null && !item.IsHeld ? (xr ? "Grip: Pick up" : "F: Pick up") : string.Empty;
        }

        public static bool CanTeleport(RaycastHit hit, float radius = 0.20f, float height = 1.7f)
        {
            if (hit.collider == null || hit.collider.GetComponent<FloorSurface>() == null || hit.normal.y < 0.7f)
                return false;
            // Raise the lower sphere slightly so the destination floor does not block the query.
            Vector3 bottom = hit.point + Vector3.up * (radius + 0.06f);
            Vector3 top = hit.point + Vector3.up * (height - radius + 0.06f);
            var overlaps = Physics.OverlapCapsuleNonAlloc(bottom, top, radius, Nearby, ~4, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < overlaps; i++)
                if (Nearby[i].GetComponent<FloorSurface>() == null) return false;
            return overlaps < Nearby.Length;
        }

        public static int ResetLooseItems()
        {
            int count = 0;
            foreach (var item in Object.FindObjectsByType<Grabbable>(FindObjectsSortMode.None))
                if (item.ResetToHome()) count++;
            Physics.SyncTransforms();
            return count;
        }
    }
}
