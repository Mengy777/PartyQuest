using System;
using UnityEditor;
using UnityEngine;

namespace PartyQuest.Editor
{
    public static class InteractionChecks
    {
        public static void ReviewHousePickups()
        {
            var root = new GameObject("House pickup review");
            try
            {
                Require(ImportedHouse.TryCreate(root.transform, out _, out _, false), "House loads");
                var items = root.GetComponentsInChildren<Grabbable>(true);
                Require(items.Length >= 250, "Broad household pickup coverage");
                foreach (var item in items)
                    Require(item.GetComponent<Rigidbody>() != null && item.GetComponent<Collider>() != null,
                        "Pickup physics: " + item.name);
                foreach (string prefix in new[] { "Book", "Vase", "Remote", "DiningFrankChair", "Canned" })
                    Require(Array.Exists(items, item => item.name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)),
                        "Missing house pickup: " + prefix);
                Debug.Log("PartyQuest house pickup objects verified: " + items.Length);
            }
            finally
            {
                ImportedHouse.ReleasePreviewResources(root.transform);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [MenuItem("PartyQuest/Check interactions")]
        public static void Run()
        {
            var root = new GameObject("Interaction checks");
            root.transform.position = new Vector3(1000, 0, 1000);
            try
            {
                var small = new Bounds(Vector3.zero, Vector3.one * 0.15f);
                Require(ImportedHouse.CanPickUp("BookA", small) &&
                    ImportedHouse.CanPickUp("VaseF_LOD0", small) &&
                    ImportedHouse.CanPickUp("Remote", small) &&
                    ImportedHouse.CanPickUp("DiningBottle_Liquor_Rum", small), "Portable household items");
                Require(!ImportedHouse.CanPickUp("DiningBottle_Liquor_Rum_Liquid", small) &&
                    !ImportedHouse.CanPickUp("Outlet", small) &&
                    !ImportedHouse.CanPickUp("BookA", new Bounds(Vector3.zero, Vector3.one * 3)),
                    "Fixed, attached and oversized objects");
                Require(ImportedHouse.CanPickUp("DiningFrankChair",
                    new Bounds(Vector3.zero, new Vector3(.6f, 1.1f, .6f))), "Portable chair");
                var floor = Cube(root.transform, "Floor", new Vector3(0, -0.1f, 0), new Vector3(8, 0.2f, 8));
                floor.AddComponent<FloorSurface>();
                var doorObject = Cube(root.transform, "Door", new Vector3(0, 1, 2), new Vector3(1, 2, 0.12f));
                var door = doorObject.AddComponent<DoorHinge>();
                var itemObject = Cube(root.transform, "Item", new Vector3(2, 1, 0), Vector3.one * 0.2f);
                var body = itemObject.AddComponent<Rigidbody>();
                body.isKinematic = true;
                var item = itemObject.AddComponent<Grabbable>();
                // Awake is not called automatically for ordinary components in edit mode.
                typeof(Grabbable).GetMethod("Awake", System.Reflection.BindingFlags.Instance |
                    System.Reflection.BindingFlags.NonPublic).Invoke(item, null);
                Physics.SyncTransforms();
                var origin = root.transform.position + Vector3.up;
                Require(InteractionQueries.DoorAt(origin, Vector3.forward) == door, "Door ray");
                Require(InteractionQueries.Hint(origin, Vector3.forward, true) == "", "No XR door label");
                door.Toggle();
                Require(door.IsOpen, "Door opens");
                door.Toggle();
                Require(!door.IsOpen, "Door closes");
                Require(InteractionQueries.ItemAt(origin, Vector3.right) == item, "Item ray");
                Require(InteractionQueries.NearestItem(itemObject.transform.position, 0.25f) == item, "Nearby item");
                var home = itemObject.transform.position;
                Require(item.TryHold() && !item.TryHold() && !item.ResetToHome(), "Exclusive holding");
                item.Release(Vector3.zero);
                body.position += Vector3.up;
                Require(item.ResetToHome() && body.isKinematic && Vector3.Distance(body.position, home) < 0.01f, "Item reset");
                var drawerObject = Cube(root.transform, "Drawer", new Vector3(2, 1, 2), new Vector3(1, 0.3f, 0.1f));
                var drawer = drawerObject.AddComponent<DoorHinge>();
                drawer.SetSlide(Vector3.back * 0.38f);
                itemObject.transform.position = drawerObject.transform.position;
                Physics.SyncTransforms();
                Require(drawer.ContainsItem(itemObject.transform.position, out _), "Drawer contents detection");
                item.AttachTo(drawer.transform);
                var local = itemObject.transform.localPosition;
                drawer.Toggle(); drawer.Advance(1);
                Require(itemObject.transform.parent == drawer.transform && itemObject.transform.localPosition == local &&
                    Vector3.Distance(itemObject.transform.position, drawer.transform.TransformPoint(local)) < 0.01f,
                    "Drawer contents move");
                Require(item.TryHold() && itemObject.transform.parent == null, "Remove drawer contents");
                item.Release(Vector3.zero);
                Require(item.ResetToHome() && itemObject.transform.parent == drawer.transform, "Return drawer contents");
                Physics.SyncTransforms();
                var floorOrigin = root.transform.position + new Vector3(-2, 2, 0);
                Require(InteractionQueries.Raycast(floorOrigin, Vector3.down, out var hit) &&
                    InteractionQueries.CanTeleport(hit), "Clear teleport destination");
                Cube(root.transform, "Obstacle", new Vector3(-2, 0.9f, 0), new Vector3(0.5f, 1.8f, 0.5f));
                Physics.SyncTransforms();
                // Reuse the floor hit from before the obstacle was placed.
                Require(!InteractionQueries.CanTeleport(hit), "Blocked teleport destination");
                Debug.Log("PartyQuest interaction checks passed.");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private static GameObject Cube(Transform parent, string name, Vector3 position, Vector3 scale)
        {
            var obj = GameObject.CreatePrimitive(PrimitiveType.Cube);
            obj.name = name;
            obj.transform.SetParent(parent, false);
            obj.transform.localPosition = position;
            obj.transform.localScale = scale;
            return obj;
        }

        private static void Require(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException("Interaction check failed: " + label);
        }
    }
}
