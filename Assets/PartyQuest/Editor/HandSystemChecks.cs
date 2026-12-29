using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace PartyQuest.Editor
{
    public static class HandSystemChecks
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        private static void Require(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException("Hand check failed: " + label);
        }

        private static T Field<T>(CharacterRig rig, string name) =>
            (T)typeof(CharacterRig).GetField(name, Private).GetValue(rig);

        [MenuItem("PartyQuest/Check VR hands")]
        public static void Run()
        {
            Require(Vector3.Distance(HandMath.RebasePoint(new Vector3(2, 0, 0), Vector3.right,
                Quaternion.Euler(0, 90, 0), Vector3.up), new Vector3(1, 1, -1)) < 0.0001f, "origin rebase");
            var calibration = WristCalibration.Default(true);
            calibration.position = new Vector3(0.01f, -0.03f, 0.05f);
            calibration.euler = new Vector3(25, -40, 70);
            var grip = new Pose(new Vector3(2, 1, -3), Quaternion.Euler(31, 125, -62));
            var mapped = calibration.Map(grip);
            Require(Vector3.Distance(mapped.position, grip.position + grip.rotation * calibration.position) < 0.0001f,
                "grip-local offset");
            Require(Quaternion.Angle(mapped.rotation, grip.rotation * Quaternion.Euler(calibration.euler)) < 0.01f,
                "grip-local rotation");
            foreach (var rotation in new[] { Quaternion.Euler(90, 0, 0), Quaternion.Euler(0, 90, 0),
                Quaternion.Euler(0, 0, 90), Quaternion.Euler(160, -80, 130) })
            {
                var v = HandMath.RotationVector(rotation, Quaternion.identity);
                var opposite = new Quaternion(-rotation.x, -rotation.y, -rotation.z, -rotation.w);
                Require(Vector3.Distance(v, HandMath.RotationVector(opposite, Quaternion.identity)) < 0.0001f,
                    "quaternion hemisphere");
                Require(Quaternion.Angle(Quaternion.AngleAxis(v.magnitude * Mathf.Rad2Deg, v.normalized), rotation) < 0.02f,
                    "rotation vector reconstruction");
            }
            Require(HandMath.PositionForce(Vector3.one * 100, Vector3.one * 100, 1, 12, 100).magnitude <= 100.01f,
                "force limit");
            Require(HandMath.Pole(Vector3.forward, Vector3.forward, Vector3.up).sqrMagnitude > 0.99f,
                "elbow pole fallback");
            var root = new GameObject("Temporary hand checks");
            try
            {
                var library = root.AddComponent<CharacterLibrary>();
                library.Initialize(false);
                var rig = library.Create("playermale", root.transform, true);
                Require(rig != null, "source avatar");
                var left = Field<Transform>(rig, "leftHand");
                var right = Field<Transform>(rig, "rightHand");
                var upper = Field<Transform>(rig, "leftArm");
                var upperRight = Field<Transform>(rig, "rightArm");
                Require(left != null && right != null && upper != null && upperRight != null, "arm bones");
                var lt = new GameObject("Left target").transform;
                var rt = new GameObject("Right target").transform;
                lt.SetParent(root.transform); rt.SetParent(root.transform);
                lt.position = upper.position + new Vector3(-0.25f, -0.18f, 0.30f);
                rt.position = upperRight.position + new Vector3(0.25f, -0.18f, 0.30f);
                var pose = typeof(CharacterRig).GetMethod("Pose", Private);
                var lb = Field<Quaternion>(rig, "leftHandBasis");
                var rb = Field<Quaternion>(rig, "rightHandBasis");
                rig.SetMotion(Vector2.zero, lt, rt, true);
                foreach (var rotation in new[] { Quaternion.Euler(70, 0, 0), Quaternion.Euler(0, 120, 0),
                    Quaternion.Euler(0, 0, 150), Quaternion.Euler(-45, 60, 100) })
                {
                    lt.rotation = rotation; rt.rotation = Quaternion.Inverse(rotation);
                    pose.Invoke(rig, new object[] { 0f });
                    Require(Quaternion.Angle(left.rotation * lb, lt.rotation) < 0.05f, "left wrist rotation");
                    Require(Quaternion.Angle(right.rotation * rb, rt.rotation) < 0.05f, "right wrist rotation");
                    Require(Vector3.Distance(left.position, lt.position) < 0.015f, "left wrist reach");
                    Require(Vector3.Distance(right.position, rt.position) < 0.015f, "right wrist reach");
                }
                var index = rig.GetComponentsInChildren<Transform>(true);
                Transform indexBone = Array.Find(index, t => t.name == "lIndex2");
                Require(indexBone != null, "index bone");
                rig.SetFingers(true, 0, 0, 0); pose.Invoke(rig, new object[] { 0f });
                var open = indexBone.localRotation;
                var thumbBone = Array.Find(index, t => t.name == "lThumb2");
                var middleBone = Array.Find(index, t => t.name == "lMid2");
                var ringBone = Array.Find(index, t => t.name == "lRing2");
                var pinkyBone = Array.Find(index, t => t.name == "lPinky2");
                Require(thumbBone != null && middleBone != null && ringBone != null && pinkyBone != null,
                    "finger skeleton");
                var thumbOpen = thumbBone.localRotation;
                var midOpen = middleBone.localRotation;
                var ringOpen = ringBone.localRotation;
                var pinkyOpen = pinkyBone.localRotation;
                rig.SetFingers(true, 1, 0, 0); pose.Invoke(rig, new object[] { 0f });
                Require(Quaternion.Angle(open, indexBone.localRotation) < 0.1f &&
                    Quaternion.Angle(thumbOpen, thumbBone.localRotation) < 0.1f, "grip keeps index and thumb open");
                Require(Quaternion.Angle(midOpen, middleBone.localRotation) > 30f &&
                    Quaternion.Angle(ringOpen, ringBone.localRotation) > 30f &&
                    Quaternion.Angle(pinkyOpen, pinkyBone.localRotation) > 30f, "grip closes outer fingers");
                rig.SetFingers(true, 1, 1, 0); pose.Invoke(rig, new object[] { 0f });
                Require(Quaternion.Angle(open, indexBone.localRotation) > 30f &&
                    Quaternion.Angle(thumbOpen, thumbBone.localRotation) > 30f, "full fist");
                Debug.Log("PartyQuest hand checks passed.");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
            InteractionChecks.Run();
        }
    }
}
