using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace PartyQuest
{
    // Builds navigation from the same colliders used by the player. Movable doors
    // are handled by the agents at runtime and never baked into the mesh.
    public sealed class HouseNavigation : MonoBehaviour
    {
        public bool Ready { get; private set; }
        public bool Available { get; private set; }
        public int AgentType { get; private set; }
        private NavMeshData data;
        private NavMeshDataInstance instance;
        private readonly List<NavMeshLinkInstance> links = new List<NavMeshLinkInstance>();
        private bool createdSettings;
        private int settingsId;

        public void Begin(Transform environment)
        {
            StartCoroutine(Build(environment));
        }

        private IEnumerator Build(Transform environment)
        {
            if (environment == null) { Ready = true; yield break; }
            createdSettings = NavMesh.GetSettingsCount() == 0;
            var settings = createdSettings ? NavMesh.CreateSettings() : NavMesh.GetSettingsByIndex(0);
            settingsId = settings.agentTypeID;
            AgentType = settings.agentTypeID;
            settings.agentHeight = 1.65f;
            settings.agentRadius = 0.22f;
            settings.agentClimb = 0.33f;
            settings.agentSlope = 42f;
            settings.overrideVoxelSize = true;
            settings.voxelSize = 0.10f;
            var sources = new List<NavMeshBuildSource>(1500);
            var colliders = environment.GetComponentsInChildren<Collider>(true);
            var bounds = new Bounds(new Vector3(0, 2.6f, -5.5f), new Vector3(32, 12, 32));
            for (int i = 0; i < colliders.Length; i++)
            {
                var c = colliders[i];
                if (c == null || !c.enabled || c.isTrigger || !bounds.Intersects(c.bounds)
                    || c.GetComponentInParent<DoorHinge>() != null
                    || c.GetComponentInParent<Grabbable>() != null
                    || c.GetComponentInParent<WorldControl>() != null
                    || c.GetComponentInParent<CharacterContacts>() != null
                    || c.name == "Reverse collision") continue;
                bool floor = c.GetComponent<FloorSurface>() != null;
                if (c is MeshCollider mesh && mesh.sharedMesh != null)
                {
                    sources.Add(new NavMeshBuildSource
                    {
                        shape = NavMeshBuildSourceShape.Mesh, sourceObject = mesh.sharedMesh,
                        transform = c.transform.localToWorldMatrix, area = floor ? 0 : 1
                    });
                }
                else if (c is BoxCollider box)
                {
                    sources.Add(new NavMeshBuildSource
                    {
                        shape = NavMeshBuildSourceShape.Box, size = box.size,
                        transform = c.transform.localToWorldMatrix * Matrix4x4.Translate(box.center),
                        area = floor ? 0 : 1
                    });
                }
                if ((i & 127) == 127) yield return null;
            }
            if (sources.Count == 0) { Ready = true; yield break; }
            data = new NavMeshData(AgentType);
            var operation = NavMeshBuilder.UpdateNavMeshDataAsync(data, settings, sources, bounds);
            if (operation == null) { Ready = true; yield break; }
            yield return operation;
            if (data != null)
            {
                instance = NavMesh.AddNavMeshData(data);
                Available = instance.valid;
                if (Available)
                {
                    // Door frames and deck lips can split otherwise adjacent surfaces.
                    // Connect only sampled surfaces at the actual openings.
                    Connect(new Vector3(0.1f, 0.27f, -3.85f), new Vector3(0.1f, 0.27f, -5.35f), "rear door");
                    Connect(new Vector3(0.8f, 0.27f, -8.35f), new Vector3(0.8f, 0.03f, -9.5f), "deck path");
                    Connect(new Vector3(0.84f, 0.27f, 4.08f), new Vector3(0.84f, 0.03f, 5.55f), "front door", 1.1f);
                }
            }
            Ready = true;
            Debug.Log("PartyQuest navigation ready: " + Available + ", sources " + sources.Count);
        }

        private void Connect(Vector3 a, Vector3 b, string label, float radius = 0.65f)
        {
            if (!Sample(a, radius, out var start) || !Sample(b, radius, out var end))
            { Debug.LogWarning("PartyQuest navigation: no surface at " + label); return; }
            var filter = new NavMeshQueryFilter { agentTypeID = AgentType, areaMask = NavMesh.AllAreas };
            var path = new NavMeshPath();
            if (NavMesh.CalculatePath(start, end, filter, path) && path.status == NavMeshPathStatus.PathComplete) return;
            var link = NavMesh.AddLink(new NavMeshLinkData
            {
                startPosition = start, endPosition = end, width = 0.65f,
                bidirectional = true, area = 0, agentTypeID = AgentType, costModifier = -1f
            });
            if (NavMesh.IsLinkValid(link)) links.Add(link);
            Debug.Log("PartyQuest navigation: connected " + label + " " + start + " to " + end);
        }

        public bool Sample(Vector3 point, float radius, out Vector3 result)
        {
            result = point;
            if (!Available) return false;
            var filter = new NavMeshQueryFilter { agentTypeID = AgentType, areaMask = NavMesh.AllAreas };
            if (!NavMesh.SamplePosition(point, out var hit, radius, filter)
                || Mathf.Abs(hit.position.y - point.y) > 0.65f) return false;
            result = hit.position;
            return true;
        }

        private void OnDestroy()
        {
            foreach (var link in links) if (NavMesh.IsLinkValid(link)) NavMesh.RemoveLink(link);
            links.Clear();
            if (instance.valid) instance.Remove();
            if (data != null) Destroy(data);
            if (createdSettings) NavMesh.RemoveSettings(settingsId);
        }
    }
}