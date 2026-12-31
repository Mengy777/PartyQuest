using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace PartyQuest.Editor
{
    public static class SandboxChecks
    {
        private static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("Sandbox check: " + message);
        }

        [MenuItem("PartyQuest/Check sandbox")]
        public static void Run()
        {
            var root = new GameObject("Sandbox checks");
            PhysicalHandDriver hand = null;
            try
            {
                var drawer = root.AddComponent<DoorHinge>();
                drawer.SetSlide(Vector3.right);
                drawer.Push(root.transform.position, Vector3.right * 0.25f);
                Require(Mathf.Abs(root.transform.localPosition.x - 0.25f) < 0.001f, "manual drawer movement");
                drawer.Push(root.transform.position, Vector3.left * 0.25f);
                Require(Mathf.Abs(root.transform.localPosition.x) < 0.001f, "manual drawer closing");
                drawer.Toggle(); drawer.Advance(1f);
                Require(Mathf.Abs(root.transform.localPosition.x - 1f) < 0.001f, "desktop toggle");
                hand = PhysicalHandDriver.Create("LeftHand", null);
                Require(hand.Shapes.Length == 16, "palm and fifteen finger segments");
                var update = typeof(PhysicalHandDriver).GetMethod("UpdateFingerShapes",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                var shapes = hand.Shapes;
                Quaternion indexOpen = shapes[1].transform.localRotation;
                Quaternion middleOpen = shapes[4].transform.localRotation;
                hand.SetFingerInput(1, 0, 0); update.Invoke(hand, null);
                Require(Quaternion.Angle(indexOpen, shapes[1].transform.localRotation) < 0.1f,
                    "grip keeps index open");
                Require(Quaternion.Angle(middleOpen, shapes[4].transform.localRotation) > 20f,
                    "grip bends middle finger");
                hand.SetFingerInput(1, 1, 0); update.Invoke(hand, null);
                Require(Quaternion.Angle(indexOpen, shapes[1].transform.localRotation) > 20f,
                    "trigger bends index");
                Require(Resources.Load<Shader>("PartyQuestFlame") != null, "flame shader");
                Debug.Log("PartyQuest sandbox checks passed.");
            }
            finally
            {
                if (hand != null)
                {
                    if (hand.Visual != null) UnityEngine.Object.DestroyImmediate(hand.Visual.gameObject);
                    UnityEngine.Object.DestroyImmediate(hand.gameObject);
                }
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
