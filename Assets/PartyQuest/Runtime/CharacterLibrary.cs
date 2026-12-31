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

        public IReadOnlyList<string> Names => names;

        public static bool IsPlayerAvatar(string name) =>
            string.Equals(name, "playermale", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "playerfemale", StringComparison.OrdinalIgnoreCase);

        public int NpcCount
        {
            get { int count = 0; foreach (string name in names) if (!IsPlayerAvatar(name)) count++; return count; }
        }

        public int NpcIndex(int ordinal)
        {
            for (int i = 0; i < names.Count; i++)
                if (!IsPlayerAvatar(names[i]) && ordinal-- == 0) return i;
            return -1;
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
            var life = GetComponent<HouseLife>();
            if (life == null) yield break;
            while (!life.Ready) yield return null;
            for (int i = 0; i < names.Count; i++)
            {
                if (IsPlayerAvatar(names[i])) continue;
                try
                {
                    var rig = Create(names[i], transform, false);
                    if (rig == null) Debug.LogError("PartyQuest: missing character " + names[i]);
                    else
                    {
                        Vector3 point = life.SpawnPoint(i);
                        if (life.Navigation.Available && !life.Navigation.Sample(point, 1.2f, out point))
                        { Destroy(rig.gameObject); continue; }
                        var actor = rig.gameObject.AddComponent<HouseActor>();
                        actor.Initialize(rig, names[i], life, i, point);
                        if (actor.IsFrank || i % 3 == 0) actor.SeatAtAssignedChair();
                    }
                }
                catch (Exception e) { Debug.LogError("PartyQuest: could not place " + names[i] + " " + e); }
                yield return null;
            }
            life.RosterReady = true;
            SandboxSnapshot.RestorePending(life, this);
            Debug.Log("PartyQuest: living roster placement finished.");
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
        private Vector3[] restPositions;
        private Quaternion[] recoveryRotations;
        private float recoveryStart = -1f;
        private readonly List<Mesh> meshes = new List<Mesh>();
        private Transform leftArm, leftForearm, leftHand, rightArm, rightForearm, rightHand;
        private Transform leftCollar, rightCollar, abdomen, chest;
        private readonly Dictionary<Transform, int> boneIndices = new Dictionary<Transform, int>();
        private readonly List<FingerJoint> fingers = new List<FingerJoint>();
        private readonly List<SkinnedMeshRenderer> blinkRenderers = new List<SkinnedMeshRenderer>();
        private readonly CharacterSecondaryMotion secondaryMotion = new CharacterSecondaryMotion();
        private float nextBlink, blinkStart, npcTime;
        private Quaternion leftHandBasis, rightHandBasis;
        private Vector3 leftForeDorsal, rightForeDorsal, leftUpperDorsal, rightUpperDorsal,
            leftCollarPosition, rightCollarPosition;
        private Vector2 leftCurl, rightCurl;
        private float leftThumb, rightThumb;

        private struct FingerJoint
        {
            public Transform bone;
            public Vector3 axis;
            public Quaternion rotation;
            public bool left;
            public int finger, joint;
        }
        private Transform leftThigh, rightThigh, leftShin, rightShin, leftFoot, rightFoot, hips;
        private Vector3 hipsRestPosition;
        private float crouch;
        internal float SeatDrop = 0.39f;
        private float seatBlend, carryBlend, speechBlend;
        public float GreetingNod { get; set; }
        private Vector3 gazePoint;
        private bool hasGaze;
        private Transform npcCarryTarget, npcGrip;
        public Transform NpcGrip => npcGrip;
        private CharacterContacts contacts;
        private Transform leftTarget, rightTarget;
        private Vector2 movement;
        private bool firstPerson, tracked, ambient;
        private float ambientMotion, ambientPhase;
        private Transform headBone;
        private Transform leftEye, rightEye;
        private float turnMotion, nextSaccade;
        private Vector3 eyeOffset, eyeVelocity;
        public bool RestoredSkin { get; private set; }
        private float phase, lastStride, nextLightUpdate;
        private float nextNpcPose;
        private static Camera npcView;
        private Renderer[] litRenderers;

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
                string format = Encoding.ASCII.GetString(reader.ReadBytes(4));
                if (format != "PQC1" && format != "PQC2" && format != "PQC3")
                    throw new InvalidDataException("Invalid character data.");
                var root = new GameObject(name);
                root.transform.SetParent(parent, false);
                var rig = root.AddComponent<CharacterRig>();
                rig.firstPerson = firstPerson;
                rig.RestoredSkin = format == "PQC2" || format == "PQC3";
                try
                {
                    int count = reader.ReadUInt16();
                    rig.bones = new Transform[count];
                    rig.rest = new Quaternion[count];
                    var parents = new int[count];
                    var positions = new Vector3[count];
                    rig.restPositions = positions;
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
                            // Every exported outfit is complete. Keep the underlying
                            // body surface out of the clothing at the hips.
                            bool coverPelvis = partName == "Skin" && !rig.RestoredSkin;
                            if (coverPelvis || (firstPerson && (partName == "Skin" || partName == "Shirt")))
                            {
                                var visible = new List<int>(indices.Length);
                                for (int j = 0; j < indices.Length; j += 3)
                                {
                                    var center = (v[indices[j]] + v[indices[j + 1]] + v[indices[j + 2]]) / 3f;
                                    if (coverPelvis && center.y > 0.74f && center.y < 1.20f &&
                                        Mathf.Abs(center.x) < 0.25f) continue;
                                    // Keep the camera outside the avatar's neck surface.
                                    if (firstPerson && center.y > 1.42f && Vector3.Distance(center,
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
                        skin.updateWhenOffscreen = firstPerson;
                        if (firstPerson && head) skin.enabled = false;
                        if (!firstPerson && partName == "Head") rig.BuildBlink(mesh, v, skin);
                        if (!firstPerson) rig.secondaryMotion.Add(partName, mesh, v, skin);
                    }
                    rig.Configure();
                    rig.litRenderers = root.GetComponentsInChildren<Renderer>(true);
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

        public Transform FindBone(params string[] names) => Bone(names);
        public void ResetRigBone(Transform bone)
        {
            if (bone != null && boneIndices.TryGetValue(bone, out int i))
            { bone.localPosition = restPositions[i]; bone.localRotation = rest[i]; }
        }

        public void BeginRecovery()
        {
            if (bones == null) return;
            if (recoveryRotations == null) recoveryRotations = new Quaternion[bones.Length];
            for (int i = 0; i < bones.Length; i++) recoveryRotations[i] = bones[i].localRotation;
            recoveryStart = Time.time;
        }

        // The imported rigs have eye bones but no eyelid animation. Build a small
        // skin deformation around each eye in the bind pose for natural blinks.
        private void BuildBlink(Mesh mesh, Vector3[] vertices, SkinnedMeshRenderer renderer)
        {
            Transform left = Bone("lEye"), right = Bone("rEye");
            if (left == null || right == null) return;
            Vector3 l = transform.InverseTransformPoint(left.position);
            Vector3 r = transform.InverseTransformPoint(right.position);
            var delta = new Vector3[vertices.Length];
            int affected = 0;
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3 v = vertices[i];
                Vector3 eye = Mathf.Abs(v.x - l.x) < Mathf.Abs(v.x - r.x) ? l : r;
                Vector3 d = v - eye;
                if (d.z < 0.002f || d.z > 0.045f || Mathf.Abs(d.x) > 0.029f || Mathf.Abs(d.y) > 0.033f) continue;
                float x = Mathf.Clamp01(1f - Mathf.Pow(d.x / 0.029f, 2f));
                float y = Mathf.Clamp01(1f - Mathf.Abs(d.y - 0.004f) / 0.037f);
                float z = Mathf.Clamp01((d.z - 0.002f) / 0.013f);
                float weight = x * x * y * z;
                delta[i] = new Vector3(0f, (d.y > -0.006f ? -0.020f : 0.009f) * weight, 0.006f * weight);
                if (weight > 0.05f) affected++;
            }
            if (affected < 4) return;
            mesh.AddBlendShapeFrame("Procedural blink", 100f, delta, null, null);
            blinkRenderers.Add(renderer);
        }

        private void UpdateBlink()
        {
            if (blinkRenderers.Count == 0) return;
            float now = Time.time;
            if (nextBlink <= 0f) nextBlink = now + UnityEngine.Random.Range(1f, 5f);
            if (now >= nextBlink && blinkStart <= 0f) blinkStart = now;
            float amount = 0f;
            if (blinkStart > 0f)
            {
                float t = (now - blinkStart) / 0.24f;
                if (t < 1f) amount = t < 0.35f ? Mathf.SmoothStep(0f, 1f, t / 0.35f)
                    : 1f - Mathf.SmoothStep(0f, 1f, (t - 0.35f) / 0.65f);
                else { blinkStart = 0f; nextBlink = now + UnityEngine.Random.Range(2.3f, 6.5f); }
            }
            foreach (var renderer in blinkRenderers) if (renderer != null) renderer.SetBlendShapeWeight(0, amount * 100f);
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
            leftFoot = Bone("lFoot", "LeftFoot"); rightFoot = Bone("rFoot", "RightFoot");
            leftCollar = Bone("lCollar"); rightCollar = Bone("rCollar");
            abdomen = Bone("abdomen2", "abdomenUpper", "abdomen", "abdomenLower");
            chest = Bone("chest", "chestUpper", "chestLower");
            headBone = Bone("head", "Head");
            leftEye = Bone("lEye"); rightEye = Bone("rEye");
            hips = Bone("hip", "hips", "Hips");
            if (hips != null) hipsRestPosition = hips.localPosition;
            for (int i = 0; i < bones.Length; i++) boneIndices[bones[i]] = i;
            if (leftCollar != null) leftCollarPosition = leftCollar.localPosition;
            if (rightCollar != null) rightCollarPosition = rightCollar.localPosition;
            ConfigureHand(true, leftHand, leftForearm, leftArm, out leftHandBasis, out leftForeDorsal, out leftUpperDorsal);
            ConfigureHand(false, rightHand, rightForearm, rightArm, out rightHandBasis, out rightForeDorsal, out rightUpperDorsal);
            if (!firstPerson && Application.isPlaying)
            {
                contacts = gameObject.AddComponent<CharacterContacts>();
                contacts.Link(chest, hips, 0.15f);
                contacts.Link(leftCollar, abdomen, 0.105f);
                contacts.Link(rightCollar, abdomen, 0.105f);
                contacts.Link(headBone, headBone, 0.105f, Vector3.up * 0.12f);
                contacts.Link(leftArm, leftForearm, 0.060f, default, CharacterContacts.Limb.LeftArm);
                contacts.Link(leftForearm, leftHand, 0.047f, default, CharacterContacts.Limb.LeftArm);
                contacts.Link(rightArm, rightForearm, 0.060f, default, CharacterContacts.Limb.RightArm);
                contacts.Link(rightForearm, rightHand, 0.047f, default, CharacterContacts.Limb.RightArm);
                contacts.Link(leftThigh, leftShin, 0.085f, default, CharacterContacts.Limb.LeftLeg);
                contacts.Link(rightThigh, rightShin, 0.085f, default, CharacterContacts.Limb.RightLeg);
                contacts.Link(leftShin, Bone("lFoot", "LeftFoot"), 0.063f, default, CharacterContacts.Limb.LeftLeg);
                contacts.Link(rightShin, Bone("rFoot", "RightFoot"), 0.063f, default, CharacterContacts.Limb.RightLeg);
            }
        }

        private void ConfigureHand(bool left, Transform hand, Transform fore, Transform upper,
            out Quaternion basis, out Vector3 foreDorsal, out Vector3 upperDorsal)
        {
            basis = Quaternion.identity; foreDorsal = upperDorsal = Vector3.up;
            if (hand == null || fore == null) return;
            string side = left ? "l" : "r";
            var index = Bone(side + "Index1");
            var middle = Bone(side + "Mid1");
            var pinky = Bone(side + "Pinky1");
            if (index == null || middle == null || pinky == null)
            {
                Debug.LogWarning("PartyQuest: incomplete finger skeleton on " + side);
                return;
            }
            Vector3 forward = (middle.position - hand.position).normalized;
            Vector3 dorsal = Vector3.Cross(forward, index.position - pinky.position).normalized * (left ? 1f : -1f);
            if (dorsal.sqrMagnitude < 0.5f) return;
            Quaternion frame = Quaternion.LookRotation(forward, dorsal);
            basis = Quaternion.Inverse(hand.rotation) * frame;
            foreDorsal = fore.InverseTransformDirection(dorsal);
            if (upper != null) upperDorsal = upper.InverseTransformDirection(dorsal);
            string[] names = { "Thumb", "Index", "Mid", "Ring", "Pinky" };
            for (int f = 0; f < names.Length; f++)
            {
                for (int j = 1; j <= 3; j++)
                {
                    Transform bone = Bone(side + names[f] + j);
                    if (bone == null) continue;
                    Transform next = j < 3 ? Bone(side + names[f] + (j + 1)) : null;
                    Vector3 direction = next != null ? next.position - bone.position
                        : (bone.parent != null ? bone.position - bone.parent.position : forward);
                    Vector3 curl = f == 0 ? (pinky.position - bone.position).normalized - dorsal * 0.6f : -dorsal;
                    Vector3 axis = Vector3.Cross(direction, curl).normalized;
                    if (axis.sqrMagnitude < 0.5f) continue;
                    fingers.Add(new FingerJoint { bone = bone, axis = bone.InverseTransformDirection(axis),
                        rotation = bone.localRotation, left = left, finger = f, joint = j });
                }
            }
        }

        public void SetCrouch(float value) => crouch = Mathf.Clamp01(value);

        public void SetMotion(Vector2 input, Transform left, Transform right, bool useTracking)
        {
            movement = input; leftTarget = left; rightTarget = right; tracked = useTracking;
        }

        public void SetHandTargets(Transform left, Transform right)
        {
            leftTarget = left; rightTarget = right; tracked = true;
        }

        public void SetFingers(bool left, float grip, float trigger, float thumb)
        {
            if (left) { leftCurl = new Vector2(grip, trigger); leftThumb = thumb; }
            else { rightCurl = new Vector2(grip, trigger); rightThumb = thumb; }
        }

        private void ResetBone(Transform bone)
        {
            if (bone != null && boneIndices.TryGetValue(bone, out int i)) bone.localRotation = rest[i];
        }

        private static void Aim(Transform joint, Transform child, Vector3 target)
        {
            if (joint == null || child == null) return;
            Vector3 from = child.position - joint.position, to = target - joint.position;
            if (from.sqrMagnitude > 0.00001f && to.sqrMagnitude > 0.00001f)
                joint.rotation = Quaternion.FromToRotation(from, to) * joint.rotation;
        }

        private void Arm(bool left, Transform collar, Transform upper, Transform fore,
            Transform hand, Transform target, Quaternion basis, Vector3 foreDorsal, Vector3 upperDorsal)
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
            if (collar != null)
            {
                // A small clavicle translation represents shoulder protraction.
                float reach = Mathf.Max(0f, delta.magnitude - (a + b) * 0.88f);
                collar.position += dir * Mathf.Min(0.085f, reach * 0.45f);
                shoulder = upper.position;
                delta = target.position - shoulder;
                dir = delta.normalized;
            }
            float d = Mathf.Clamp(delta.magnitude, Mathf.Abs(a - b) + 0.001f, a + b - 0.001f);
            Vector3 sideDir = transform.right * (left ? -1f : 1f);
            Vector3 pole = HandMath.Pole(dir, -transform.forward - transform.up * 0.4f + sideDir * 0.2f,
                sideDir - transform.up);
            float along = (a * a - b * b + d * d) / (2 * d);
            float height = Mathf.Sqrt(Mathf.Max(0, a * a - along * along));
            // Swivel the elbow around the shoulder-to-wrist axis when the wrist
            // would otherwise bend sharply. Preserve the preferred elbow plane
            // for ordinary poses and keep the wrist target unrestricted.
            Vector3 foreDirection = (dir * (d - along) - pole * height).normalized;
            float bend = Vector3.Angle(foreDirection, target.forward);
            Vector3 ideal = Vector3.ProjectOnPlane(-target.forward, dir);
            if (bend > 70f && ideal.sqrMagnitude > 0.001f && height > 0.001f)
            {
                float swivel = Vector3.SignedAngle(pole, ideal.normalized, dir);
                pole = Quaternion.AngleAxis(Mathf.Clamp(swivel, -55f, 55f) *
                    Mathf.Clamp01((bend - 70f) / 45f), dir) * pole;
            }
            Aim(upper, fore, shoulder + dir * along + pole * height);
            Vector3 upperAxis = (fore.position - upper.position).normalized;
            Vector3 upperNormal = Vector3.ProjectOnPlane(upper.TransformDirection(upperDorsal), upperAxis);
            Vector3 wantedNormal = Vector3.ProjectOnPlane(target.up, upperAxis);
            if (upperNormal.sqrMagnitude > 0.001f && wantedNormal.sqrMagnitude > 0.001f)
            {
                float roll = Vector3.SignedAngle(upperNormal, wantedNormal, upperAxis);
                upper.rotation = Quaternion.AngleAxis(Mathf.Clamp(roll * 0.22f, -35f, 35f), upperAxis) * upper.rotation;
            }
            Aim(fore, hand, shoulder + dir * d);
            // Distribute axial roll over the forearm before setting the wrist frame.
            Vector3 limb = (hand.position - fore.position).normalized;
            Vector3 current = Vector3.ProjectOnPlane(fore.TransformDirection(foreDorsal), limb);
            Vector3 desired = Vector3.ProjectOnPlane(target.up, limb);
            if (current.sqrMagnitude > 0.001f && desired.sqrMagnitude > 0.001f)
            {
                float twist = Vector3.SignedAngle(current, desired, limb);
                fore.rotation = Quaternion.AngleAxis(Mathf.Clamp(twist * 0.85f, -95f, 95f), limb) * fore.rotation;
            }
            hand.rotation = target.rotation * Quaternion.Inverse(basis);
        }

        private void PoseFingers()
        {
            for (int i = 0; i < fingers.Count; i++)
            {
                var f = fingers[i];
                Vector2 curl = f.left ? leftCurl : rightCurl;
                // Grip closes the three outer fingers. Trigger closes the index,
                // and the thumb folds over only when making a full fist.
                float amount = f.finger == 0 ? curl.x * curl.y
                    : f.finger == 1 ? curl.y : curl.x;
                float angle = (f.joint == 1 ? 52f : f.joint == 2 ? 65f : 42f) * Mathf.Clamp01(amount);
                f.bone.localRotation = f.rotation * Quaternion.AngleAxis(angle, f.axis);
            }
        }

        private static Vector3 ReachLean(Transform target, Transform shoulder)
        {
            Vector3 delta = target.position - shoulder.position;
            return delta.normalized * Mathf.Max(0f, delta.magnitude - 0.38f);
        }

        private void Pose(float stride)
        {
            if (hips != null && !firstPerson)
            {
                Vector3 drop = -transform.up * (SeatDrop * seatBlend * transform.lossyScale.y);
                hips.localPosition = hipsRestPosition + (hips.parent != null
                    ? hips.parent.InverseTransformVector(drop) : Vector3.zero);
                if (ambient && seatBlend < 0.01f && hips.parent != null)
                {
                    Vector3 shift = transform.right * (Mathf.Sin(ambientPhase) * 0.024f * ambientMotion)
                        - transform.up * (Mathf.Abs(Mathf.Sin(ambientPhase)) * 0.009f * ambientMotion);
                    hips.localPosition += hips.parent.InverseTransformVector(shift);
                }
            }
            if (hips != null && firstPerson)
            {
                // Shorten the leg projection while keeping the avatar's proportions.
                float bend = Mathf.Lerp(0f, 65f, crouch) * Mathf.Deg2Rad;
                hips.localPosition = hipsRestPosition + (hips.parent != null
                    ? hips.parent.InverseTransformVector(-transform.up * (seatBlend > 0f ? 0.42f : 0.78f * (1f - Mathf.Cos(bend)) * transform.lossyScale.y))
                    : Vector3.zero);
            }
            ResetBone(abdomen); ResetBone(chest);
            ResetBone(leftCollar); ResetBone(rightCollar);
            if (leftCollar != null) leftCollar.localPosition = leftCollarPosition;
            if (rightCollar != null) rightCollar.localPosition = rightCollarPosition;
            if (tracked && (leftTarget != null || rightTarget != null))
            {
                Vector3 lean = Vector3.zero;
                int count = 0;
                if (leftTarget != null && leftArm != null) { lean += ReachLean(leftTarget, leftArm); count++; }
                if (rightTarget != null && rightArm != null) { lean += ReachLean(rightTarget, rightArm); count++; }
                if (count > 0)
                {
                    lean /= count;
                    float pitch = Mathf.Clamp(Vector3.Dot(lean, transform.forward) * 35f, -5f, 10f);
                    float yaw = Mathf.Clamp(Vector3.Dot(lean, transform.right) * 45f, -12f, 12f);
                    Quaternion turnPose = Quaternion.AngleAxis(yaw, transform.up) *
                        Quaternion.AngleAxis(pitch, transform.right);
                    if (abdomen != null) abdomen.rotation = Quaternion.Slerp(Quaternion.identity, turnPose, 0.4f) * abdomen.rotation;
                    if (chest != null) chest.rotation = Quaternion.Slerp(Quaternion.identity, turnPose, 0.6f) * chest.rotation;
                }
            }
            ResetBone(leftCollar); ResetBone(rightCollar);
            if (leftCollar != null) leftCollar.localPosition = leftCollarPosition;
            if (rightCollar != null) rightCollar.localPosition = rightCollarPosition;
            ResetBone(leftArm); ResetBone(rightArm); ResetBone(leftForearm); ResetBone(rightForearm);
            ResetBone(leftHand); ResetBone(rightHand);
            ResetBone(leftThigh); ResetBone(rightThigh); ResetBone(leftShin); ResetBone(rightShin);
            ResetBone(leftFoot); ResetBone(rightFoot);
            Arm(true, leftCollar, leftArm, leftForearm, leftHand, tracked ? leftTarget : null, leftHandBasis, leftForeDorsal, leftUpperDorsal);
            Arm(false, rightCollar, rightArm, rightForearm, rightHand, tracked ? rightTarget : null, rightHandBasis, rightForeDorsal, rightUpperDorsal);
            PoseFingers();
            if (seatBlend > 0f)
            {
                float bend = 78f * seatBlend;
                if (leftThigh != null) leftThigh.rotation = Quaternion.AngleAxis(-bend, transform.right) * leftThigh.rotation;
                if (rightThigh != null) rightThigh.rotation = Quaternion.AngleAxis(-bend, transform.right) * rightThigh.rotation;
                if (leftShin != null) leftShin.rotation = Quaternion.AngleAxis(88f * seatBlend, transform.right) * leftShin.rotation;
                if (rightShin != null) rightShin.rotation = Quaternion.AngleAxis(88f * seatBlend, transform.right) * rightShin.rotation;
            }
            if (!firstPerson && ambient && carryBlend < 0.01f)
            {
                if (speechBlend > 0.01f && rightForearm != null)
                {
                    float gesture = (0.5f + 0.5f * Mathf.Sin(Time.time * 3.7f + ambientPhase)) * speechBlend;
                    rightForearm.rotation = Quaternion.AngleAxis(-28f * gesture, transform.right) * rightForearm.rotation;
                }
                if (leftArm != null) leftArm.rotation = Quaternion.AngleAxis(-stride * 0.65f, transform.right) * leftArm.rotation;
                if (rightArm != null) rightArm.rotation = Quaternion.AngleAxis(stride * 0.65f, transform.right) * rightArm.rotation;
            }
            if (firstPerson && seatBlend == 0f && crouch > 0f)
            {
                float bend = 65f * crouch;
                if (leftThigh != null) leftThigh.rotation = Quaternion.AngleAxis(-bend, transform.right) * leftThigh.rotation;
                if (rightThigh != null) rightThigh.rotation = Quaternion.AngleAxis(-bend, transform.right) * rightThigh.rotation;
                if (leftShin != null) leftShin.rotation = Quaternion.AngleAxis(bend * 1.8f, transform.right) * leftShin.rotation;
                if (rightShin != null) rightShin.rotation = Quaternion.AngleAxis(bend * 1.8f, transform.right) * rightShin.rotation;
            }
            if (leftThigh != null) leftThigh.rotation = Quaternion.AngleAxis(stride, transform.right) * leftThigh.rotation;
            if (rightThigh != null) rightThigh.rotation = Quaternion.AngleAxis(-stride, transform.right) * rightThigh.rotation;
            float leftKnee = Mathf.Max(0f, -stride) * 0.75f, rightKnee = Mathf.Max(0f, stride) * 0.75f;
            if (leftShin != null) leftShin.rotation = Quaternion.AngleAxis(leftKnee, transform.right) * leftShin.rotation;
            if (rightShin != null) rightShin.rotation = Quaternion.AngleAxis(rightKnee, transform.right) * rightShin.rotation;
            if (seatBlend < 0.01f && !firstPerson)
            {
                if (leftFoot != null) leftFoot.rotation = Quaternion.AngleAxis(-stride - leftKnee, transform.right) * leftFoot.rotation;
                if (rightFoot != null) rightFoot.rotation = Quaternion.AngleAxis(stride - rightKnee, transform.right) * rightFoot.rotation;
            }
            if (recoveryStart >= 0f && recoveryRotations != null)
            {
                float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((Time.time - recoveryStart) / 0.65f));
                for (int i = 0; i < bones.Length; i++)
                    bones[i].localRotation = Quaternion.Slerp(recoveryRotations[i], bones[i].localRotation, t);
                if (t >= 1f) recoveryStart = -1f;
            }
        }

        public void SetAmbientMotion(float motion, float clock)
        {
            ambient = true;
            ambientMotion = Mathf.Clamp01(motion);
            ambientPhase = clock;
        }

        public void SitPlayer(bool value) { if (firstPerson) seatBlend = value ? 1 : 0; }

        public void SetNpcPose(float seated, float walking, float clock, bool look, Vector3 lookAt, float carry, float speaking, float turn = 0f)
        {
            if (firstPerson) return;
            seatBlend = Mathf.Clamp01(seated);
            hasGaze = look; gazePoint = lookAt;
            carryBlend = Mathf.Clamp01(carry); speechBlend = Mathf.Clamp01(speaking);
            turnMotion = Mathf.Clamp(turn, -1f, 1f);
            SetAmbientMotion(walking, clock);
            if (rightHand != null && npcGrip == null)
            {
                npcGrip = new GameObject("NPC grip").transform;
                npcGrip.SetParent(rightHand, false);
                npcGrip.localRotation = rightHandBasis;
                npcGrip.localPosition = rightHand.InverseTransformPoint(
                    rightHand.position + (rightHand.rotation * rightHandBasis) * Vector3.forward * 0.07f);
                npcCarryTarget = new GameObject("NPC hand target").transform;
                npcCarryTarget.SetParent(transform, false);
            }
            if (npcCarryTarget != null)
            {
                npcCarryTarget.localPosition = Vector3.Lerp(new Vector3(0.24f, 0.92f, 0.12f),
                    new Vector3(0.22f, 1.18f, 0.34f), carryBlend);
                npcCarryTarget.localRotation = Quaternion.Euler(-12f, 0f, 0f);
            }
            tracked = carryBlend > 0.01f;
            rightTarget = tracked ? npcCarryTarget : null;
            leftTarget = null;
        }

        public void Stand() => Pose(0);

        public void PoseLimb(CharacterContacts.Limb limb, Vector3 target)
        {
            Transform a = null, b = null, end = null;
            bool leg = limb == CharacterContacts.Limb.LeftLeg || limb == CharacterContacts.Limb.RightLeg;
            if (limb == CharacterContacts.Limb.LeftArm) { a = leftArm; b = leftForearm; end = leftHand; }
            if (limb == CharacterContacts.Limb.RightArm) { a = rightArm; b = rightForearm; end = rightHand; }
            if (limb == CharacterContacts.Limb.LeftLeg) { a = leftThigh; b = leftShin; end = Bone("lFoot", "LeftFoot"); }
            if (limb == CharacterContacts.Limb.RightLeg) { a = rightThigh; b = rightShin; end = Bone("rFoot", "RightFoot"); }
            if (a == null || b == null || end == null) return;
            float upper = Vector3.Distance(a.position, b.position), lower = Vector3.Distance(b.position, end.position);
            Vector3 delta = target - a.position;
            if (upper < 0.001f || lower < 0.001f || delta.sqrMagnitude < 0.00001f) return;
            Vector3 dir = delta.normalized;
            float distance = Mathf.Clamp(delta.magnitude, Mathf.Abs(upper - lower) + 0.001f, upper + lower - 0.001f);
            Vector3 pole = HandMath.Pole(dir, b.position - a.position, leg ? transform.forward : -transform.forward);
            float along = (upper * upper - lower * lower + distance * distance) / (2f * distance);
            float height = Mathf.Sqrt(Mathf.Max(0f, upper * upper - along * along));
            Vector3 origin = a.position;
            Aim(a, b, origin + dir * along + pole * height);
            Aim(b, end, origin + dir * distance);
        }

        public void RefreshTrackedPose()
        {
            if (firstPerson && tracked) Pose(lastStride);
        }

        private void LateUpdate()
        {
            if (ambient && !firstPerson)
            {
                UpdateBlink();
                secondaryMotion.Tick(transform, Time.deltaTime);
                npcTime = Time.time + (GetInstanceID() & 1023) * 0.037f;
                if (npcView == null) npcView = Camera.main;
                float distance = npcView != null ? (npcView.transform.position - transform.position).sqrMagnitude : 0f;
                float interval = distance > 144f ? 0.12f : distance > 36f ? 0.055f : 0.028f;
                if (Time.time < nextNpcPose) return;
                nextNpcPose = Time.time + interval;
                Pose(Mathf.Sin(ambientPhase) * 24f * ambientMotion);
                ResetBone(headBone);
                if (headBone != null)
                {
                    Quaternion turn = Quaternion.AngleAxis(Mathf.Sin(npcTime * 0.8f) * 3f, transform.up);
                    if (hasGaze)
                    {
                        Vector3 direction = gazePoint - headBone.position;
                        if (direction.sqrMagnitude > 0.01f)
                            turn = Quaternion.RotateTowards(Quaternion.identity,
                                Quaternion.FromToRotation(transform.forward, direction.normalized), 58f);
                    }
                    headBone.rotation = turn * Quaternion.AngleAxis(
                        GreetingNod + Mathf.Sin(npcTime * 4f) * 2f * speechBlend, transform.right) * headBone.rotation;
                }
                if (Time.time >= nextSaccade)
                {
                    nextSaccade = Time.time + UnityEngine.Random.Range(0.65f, 2.2f);
                    eyeVelocity = new Vector3(UnityEngine.Random.Range(-0.035f, 0.035f),
                        UnityEngine.Random.Range(-0.018f, 0.018f), 0f);
                }
                eyeOffset = Vector3.Lerp(eyeOffset, eyeVelocity, 1f - Mathf.Exp(-18f * Time.deltaTime));
                if (headBone != null)
                {
                    Vector3 direction = hasGaze ? gazePoint - headBone.position : transform.forward + transform.TransformDirection(eyeOffset);
                    Quaternion eyeTurn = Quaternion.RotateTowards(Quaternion.identity,
                        Quaternion.FromToRotation(transform.forward, direction.normalized), 12f);
                    ResetBone(leftEye); ResetBone(rightEye);
                    if (leftEye != null) leftEye.rotation = eyeTurn * leftEye.rotation;
                    if (rightEye != null) rightEye.rotation = eyeTurn * rightEye.rotation;
                }
                if (chest != null)
                    chest.rotation = Quaternion.AngleAxis(-turnMotion * 7f, transform.forward)
                        * Quaternion.AngleAxis(-turnMotion * 9f + Mathf.Sin(ambientPhase) * ambientMotion * 3f, transform.up)
                        * Quaternion.AngleAxis(Mathf.Sin(npcTime * 1.9f) * 0.85f, transform.right) * chest.rotation;
                if (Time.time >= nextLightUpdate)
                {
                    SceneLighting.Apply(litRenderers, transform.position + Vector3.up * 1.35f);
                    nextLightUpdate = Time.time + 0.5f;
                }
                return;
            }
            if (!firstPerson) return;
            if (Time.time >= nextLightUpdate)
            {
                SceneLighting.Apply(litRenderers, transform.position + Vector3.up * 1.35f);
                nextLightUpdate = Time.time + 0.25f;
            }
            phase += Time.deltaTime * 8f * movement.magnitude;
            lastStride = Mathf.Sin(phase) * 25f * movement.magnitude;
            Pose(lastStride);
        }

        public void Freeze()
        {
            Pose(0);
            if (contacts != null) contacts.Freeze();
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
                skin.gameObject.SetActive(false);
                DisposeCharacterObject(skin.gameObject);
            }
            foreach (var bone in bones)
                if (bone != null && bone.parent == transform) DisposeCharacterObject(bone.gameObject);
            SceneLighting.Apply(GetComponentsInChildren<MeshRenderer>(), transform.position + Vector3.up * 1.35f);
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
