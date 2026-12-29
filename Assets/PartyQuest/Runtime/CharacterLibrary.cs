using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace PartyQuest
{
    // The character data is generated locally from the installed game.
    public sealed class CharacterLibrary : MonoBehaviour
    {
        private SceneAppearance appearance;
        private readonly List<string> names = new List<string>();

        public void Initialize(bool placeRoster = true)
        {
            var roster = Resources.Load<TextAsset>("PartyQuestCharacters/roster");
            if (roster == null) { Debug.LogError("PartyQuest: character roster is missing."); return; }
            names.AddRange(roster.text.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries));
            Resources.UnloadAsset(roster);
            appearance = new SceneAppearance("PartyQuestCharacters/materials");
            if (placeRoster) StartCoroutine(PlaceRoster());
        }

        public CharacterRig Create(string name, Transform parent, bool firstPerson)
        {
            if (appearance == null) return null;
            var asset = Resources.Load<TextAsset>("PartyQuestCharacters/" + name);
            if (asset == null) return null;
            try { return CharacterRig.Load(asset.bytes, parent, appearance, name, firstPerson); }
            finally { Resources.UnloadAsset(asset); }
        }

        private IEnumerator PlaceRoster()
        {
            for (int i = 0; i < names.Count; i++)
            {
                var point = RosterPoint(i);
                try
                {
                    var rig = Create(names[i], transform, false);
                    if (rig == null) Debug.LogError("PartyQuest: missing character " + names[i]);
                    else
                    {
                        rig.transform.SetPositionAndRotation(point, Quaternion.identity);
                        rig.Freeze();
                    }
                }
                catch (Exception e) { Debug.LogError("PartyQuest: could not place " + names[i] + " " + e); }
                yield return null;
            }
            Debug.Log("PartyQuest: backyard roster placement finished.");
        }

        public static Vector3 RosterPoint(int index)
        {
            // The lawn just beyond the rear deck is visible from the sliding door.
            float x = -7.2f + index * 0.70f, z = -10.1f;
            var point = new Vector3(x, -0.005f, z);
            float ground = float.NegativeInfinity;
            foreach (var hit in Physics.RaycastAll(new Vector3(x, 5, z), Vector3.down, 8,
                ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.point.y > 0.30f || hit.point.y < -0.7f) continue;
                string n = hit.collider.name.ToLowerInvariant();
                if (hit.collider.GetComponent<FloorSurface>() != null || n.Contains("grass") || n.Contains("ground"))
                    ground = Mathf.Max(ground, hit.point.y);
            }
            if (!float.IsNegativeInfinity(ground)) point.y = ground + 0.015f;
            return point;
        }

        private void OnDestroy() { appearance?.Dispose(); }
    }

    public sealed class CharacterRig : MonoBehaviour
    {
        private Transform[] bones;
        private Quaternion[] rest;
        private readonly List<Mesh> meshes = new List<Mesh>();
        private Transform leftArm, leftForearm, leftHand, rightArm, rightForearm, rightHand;
        private Transform leftThigh, rightThigh, leftShin, rightShin;
        private Transform leftTarget, rightTarget;
        private Vector2 movement;
        private bool firstPerson, tracked;
        private float phase;

        private static string ReadName(BinaryReader reader)
        {
            int length = reader.ReadUInt16();
            return Encoding.UTF8.GetString(reader.ReadBytes(length));
        }

        private static Vector3 ReadVector(BinaryReader reader) =>
            new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

        internal static CharacterRig Load(byte[] bytes, Transform parent, SceneAppearance appearance,
            string name, bool firstPerson)
        {
            using (var reader = new BinaryReader(new MemoryStream(bytes)))
            {
                if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "PQC1")
                    throw new InvalidDataException("Invalid character data.");
                var root = new GameObject(name);
                root.transform.SetParent(parent, false);
                var rig = root.AddComponent<CharacterRig>();
                rig.firstPerson = firstPerson;
                try
                {
                    int count = reader.ReadUInt16();
                    rig.bones = new Transform[count];
                    rig.rest = new Quaternion[count];
                    var parents = new int[count];
                    var positions = new Vector3[count];
                    var scales = new Vector3[count];
                    for (int i = 0; i < count; i++)
                    {
                        var bone = new GameObject(ReadName(reader)).transform;
                        rig.bones[i] = bone;
                        parents[i] = reader.ReadInt32();
                        positions[i] = ReadVector(reader);
                        rig.rest[i] = new Quaternion(reader.ReadSingle(), reader.ReadSingle(),
                            reader.ReadSingle(), reader.ReadSingle());
                        scales[i] = ReadVector(reader);
                    }
                    for (int i = 0; i < count; i++)
                    {
                        var bone = rig.bones[i];
                        bone.SetParent(parents[i] < 0 ? root.transform : rig.bones[parents[i]], false);
                        bone.localPosition = positions[i];
                        bone.localRotation = rig.rest[i];
                        bone.localScale = scales[i];
                    }
                    var bind = new Matrix4x4[count];
                    for (int i = 0; i < count; i++)
                        bind[i] = rig.bones[i].worldToLocalMatrix * root.transform.localToWorldMatrix;
                    int parts = reader.ReadUInt16();
                    for (int p = 0; p < parts; p++)
                    {
                        string partName = ReadName(reader);
                        bool head = reader.ReadByte() != 0;
                        int vertices = reader.ReadInt32();
                        var v = new Vector3[vertices];
                        var n = new Vector3[vertices];
                        var uv = new Vector2[vertices];
                        var weights = new BoneWeight[vertices];
                        for (int j = 0; j < vertices; j++)
                        {
                            v[j] = ReadVector(reader); n[j] = ReadVector(reader);
                            uv[j] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                            var w = new BoneWeight {
                                boneIndex0 = reader.ReadUInt16(), boneIndex1 = reader.ReadUInt16(),
                                boneIndex2 = reader.ReadUInt16(), boneIndex3 = reader.ReadUInt16(),
                                weight0 = reader.ReadSingle(), weight1 = reader.ReadSingle(),
                                weight2 = reader.ReadSingle(), weight3 = reader.ReadSingle()
                            };
                            weights[j] = w;
                        }
                        int subCount = reader.ReadUInt16();
                        var mesh = new Mesh { name = name + " " + partName };
                        rig.meshes.Add(mesh);
                        if (vertices > 65535) mesh.indexFormat = IndexFormat.UInt32;
                        mesh.vertices = v; mesh.normals = n; mesh.uv = uv;
                        mesh.boneWeights = weights; mesh.bindposes = bind;
                        mesh.subMeshCount = subCount;
                        var materials = new Material[subCount];
                        for (int s = 0; s < subCount; s++)
                        {
                            int material = reader.ReadInt32(), indexCount = reader.ReadInt32();
                            var indices = new int[indexCount];
                            for (int j = 0; j < indexCount; j++) indices[j] = reader.ReadInt32();
                            if (firstPerson && (partName == "Skin" || partName == "Shirt"))
                            {
                                // Keep the camera outside the avatar's neck surface.
                                var visible = new List<int>(indices.Length);
                                for (int j = 0; j < indices.Length; j += 3)
                                {
                                    var center = (v[indices[j]] + v[indices[j + 1]] + v[indices[j + 2]]) / 3f;
                                    if (center.y > 1.42f && Vector3.Distance(center,
                                        new Vector3(0, 1.685f, 0.055f)) < 0.20f) continue;
                                    visible.Add(indices[j]); visible.Add(indices[j + 1]); visible.Add(indices[j + 2]);
                                }
                                indices = visible.ToArray();
                            }
                            mesh.SetTriangles(indices, s, false);
                            materials[s] = appearance.Get(material, -1, false);
                        }
                        mesh.RecalculateBounds();
                        // The surface shader needs a tangent basis for skin,
                        // hair and fabric normal maps.
                        if (Array.Exists(materials, m => m != null && m.GetFloat("_HasNormal") > 0.5f)
                            || Array.Exists(materials, m => m != null && m.GetFloat("_HasDetailNormal") > 0.5f)
                            || Array.Exists(materials, m => m != null && m.GetFloat("_HairSurface") > 0.5f))
                            mesh.RecalculateTangents();
                        var part = new GameObject(partName);
                        part.transform.SetParent(root.transform, false);
                        var skin = part.AddComponent<SkinnedMeshRenderer>();
                        skin.sharedMesh = mesh; skin.sharedMaterials = materials;
                        skin.bones = rig.bones; skin.rootBone = rig.bones[0];
                        skin.localBounds = mesh.bounds;
                        skin.updateWhenOffscreen = true;
                        if (firstPerson && head) skin.enabled = false;
                    }
                    rig.Configure();
                    return rig;
                }
                catch
                {
                    if (Application.isPlaying) Destroy(root);
                    else DestroyImmediate(root);
                    throw;
                }
            }
        }

        private Transform Bone(params string[] names)
        {
            foreach (string name in names)
                foreach (var bone in bones)
                    if (bone.name.Equals(name, StringComparison.OrdinalIgnoreCase)) return bone;
            return null;
        }

        private void Configure()
        {
            leftArm = Bone("lShldrBend", "lShldr", "LeftArm");
            rightArm = Bone("rShldrBend", "rShldr", "RightArm");
            leftForearm = Bone("lForearmBend", "lForearm", "LeftForeArm");
            rightForearm = Bone("rForearmBend", "rForearm", "RightForeArm");
            leftHand = Bone("lHand", "LeftHand"); rightHand = Bone("rHand", "RightHand");
            leftThigh = Bone("lThighBend", "lThigh", "LeftUpLeg");
            rightThigh = Bone("rThighBend", "rThigh", "RightUpLeg");
            leftShin = Bone("lShin", "LeftLeg"); rightShin = Bone("rShin", "RightLeg");
        }

        public void SetMotion(Vector2 input, Transform left, Transform right, bool useTracking)
        {
            movement = input; leftTarget = left; rightTarget = right; tracked = useTracking;
        }

        private void ResetBone(Transform bone)
        {
            if (bone == null) return;
            int i = Array.IndexOf(bones, bone);
            if (i >= 0) bone.localRotation = rest[i];
        }

        private static void Aim(Transform joint, Transform child, Vector3 target)
        {
            if (joint == null || child == null) return;
            Vector3 from = child.position - joint.position, to = target - joint.position;
            if (from.sqrMagnitude > 0.00001f && to.sqrMagnitude > 0.00001f)
                joint.rotation = Quaternion.FromToRotation(from, to) * joint.rotation;
        }

        private void Arm(Transform upper, Transform fore, Transform hand, Transform target)
        {
            if (upper == null || fore == null || hand == null) return;
            Vector3 shoulder = upper.position;
            if (target == null)
            {
                Vector3 side = Vector3.ProjectOnPlane(fore.position - shoulder, transform.up).normalized;
                Aim(upper, fore, shoulder + Vector3.down + side * 0.22f + transform.forward * 0.12f);
                Aim(fore, hand, hand.position + transform.forward * 0.06f);
                return;
            }
            float a = Vector3.Distance(shoulder, fore.position);
            float b = Vector3.Distance(fore.position, hand.position);
            Vector3 delta = target.position - shoulder;
            if (a < 0.001f || b < 0.001f || delta.sqrMagnitude < 0.00001f) return;
            Vector3 dir = delta.normalized;
            float d = Mathf.Clamp(delta.magnitude, Mathf.Abs(a - b) + 0.001f, a + b - 0.001f);
            Vector3 pole = Vector3.ProjectOnPlane(-transform.forward - transform.up * 0.4f, dir).normalized;
            float along = (a * a - b * b + d * d) / (2 * d);
            float height = Mathf.Sqrt(Mathf.Max(0, a * a - along * along));
            Aim(upper, fore, shoulder + dir * along + pole * height);
            Aim(fore, hand, shoulder + dir * d);
        }

        private void Pose(float stride)
        {
            ResetBone(leftArm); ResetBone(rightArm); ResetBone(leftForearm); ResetBone(rightForearm);
            ResetBone(leftThigh); ResetBone(rightThigh); ResetBone(leftShin); ResetBone(rightShin);
            Arm(leftArm, leftForearm, leftHand, tracked ? leftTarget : null);
            Arm(rightArm, rightForearm, rightHand, tracked ? rightTarget : null);
            if (leftThigh != null) leftThigh.rotation = Quaternion.AngleAxis(stride, transform.right) * leftThigh.rotation;
            if (rightThigh != null) rightThigh.rotation = Quaternion.AngleAxis(-stride, transform.right) * rightThigh.rotation;
            if (leftShin != null) leftShin.rotation = Quaternion.AngleAxis(-Mathf.Max(0, -stride) * 0.6f, transform.right) * leftShin.rotation;
            if (rightShin != null) rightShin.rotation = Quaternion.AngleAxis(-Mathf.Max(0, stride) * 0.6f, transform.right) * rightShin.rotation;
        }

        public void Stand() => Pose(0);

        private void LateUpdate()
        {
            if (!firstPerson) return;
            phase += Time.deltaTime * 8f * movement.magnitude;
            Pose(Mathf.Sin(phase) * 25f * movement.magnitude);
        }

        public void Freeze()
        {
            Pose(0);
            foreach (var skin in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var baked = new Mesh { name = skin.name + " static" };
                skin.BakeMesh(baked);
                baked.RecalculateBounds();
                meshes.Add(baked);
                // A separate object avoids competing Renderer components while
                // Unity defers destruction of the skinned renderer.
                var part = new GameObject(skin.name + " static");
                part.transform.SetParent(transform, false);
                part.transform.localPosition = skin.transform.localPosition;
                part.transform.localRotation = skin.transform.localRotation;
                part.transform.localScale = skin.transform.localScale;
                part.AddComponent<MeshFilter>().sharedMesh = baked;
                var renderer = part.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = skin.sharedMaterials;
                // Keep the lineup legible under the dark exterior lighting.
                var properties = new MaterialPropertyBlock();
                properties.SetFloat("_SurfaceExposure", 2.5f);
                renderer.SetPropertyBlock(properties);
                skin.gameObject.SetActive(false);
                DisposeCharacterObject(skin.gameObject);
            }
            foreach (var bone in bones)
                if (bone != null && bone.parent == transform) DisposeCharacterObject(bone.gameObject);
            enabled = false;
        }

        private static void DisposeCharacterObject(UnityEngine.Object obj)
        {
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        private void OnDestroy()
        {
            foreach (var mesh in meshes)
                if (mesh != null)
                {
                    if (Application.isPlaying) Destroy(mesh);
                    else DestroyImmediate(mesh);
                }
        }
    }
}
