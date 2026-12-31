using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace PartyQuest
{
    // Kinematic query volumes follow the animated skeleton. On interaction they
    // are replaced by the articulated physical puppet.
    [DefaultExecutionOrder(120)]
    public sealed class CharacterContacts : MonoBehaviour
    {
        public enum Limb { None, LeftArm, RightArm, LeftLeg, RightLeg }
        private sealed class LinkData
        {
            public Transform a, b, volume;
            public CapsuleCollider shape;
            public Vector3 offset;
            public float radius;
            public Limb limb;
        }
        private readonly List<LinkData> links = new List<LinkData>();
        private readonly PhysicalHandDriver[] hands = new PhysicalHandDriver[8];
        private static int FirstSlot(Limb limb) => ((int)limb - 1) * 2;
        private bool HasRoom(Limb limb) => limb != Limb.None &&
            (hands[FirstSlot(limb)] == null || hands[FirstSlot(limb) + 1] == null);
        private static readonly Collider[] Nearby = new Collider[48];
        private Rigidbody body;
        private PhysicalPuppet puppet;
        private float lastPushTime = -1f;
        public bool HasGrip { get; private set; }
        public PhysicalPuppet Puppet => puppet;

        public void Link(Transform a, Transform b, float radius, Vector3 offset = default, Limb limb = Limb.None)
        {
            if (a == null || b == null) return;
            if (body == null)
            {
                body = gameObject.AddComponent<Rigidbody>();
                body.isKinematic = true; body.useGravity = false;
            }
            var proxy = new GameObject("Body contact");
            proxy.transform.SetParent(transform, false);
            var shape = proxy.AddComponent<CapsuleCollider>(); shape.direction = 2;
            var link = new LinkData { a = a, b = b, volume = proxy.transform, shape = shape,
                radius = radius, offset = offset, limb = limb };
            links.Add(link); UpdateLink(link);
        }

        private void UpdateLink(LinkData link)
        {
            if (link.a == null || link.b == null) return;
            Vector3 offset = transform.TransformVector(link.offset);
            Vector3 a = link.a.position + offset, b = link.b.position + offset;
            float distance = Vector3.Distance(a, b);
            link.volume.position = (a + b) * 0.5f;
            if (distance > 0.001f) link.volume.rotation = Quaternion.FromToRotation(Vector3.forward, b - a);
            link.shape.radius = link.radius;
            link.shape.height = Mathf.Max(link.radius * 2f, distance + link.radius * 1.4f);
        }

        private void LateUpdate()
        {
            if (puppet != null && puppet.Active) return;
            foreach (var link in links) UpdateLink(link);
        }
        public void SetPhysical(bool active)
        {
            foreach (var link in links)
            {
                if (!active) UpdateLink(link);
                link.shape.enabled = !active;
            }
        }
        private PhysicalPuppet GetPuppet()
        {
            if (puppet == null) puppet = gameObject.AddComponent<PhysicalPuppet>();
            return puppet;
        }

        public bool RestorePhysicalPose(List<PhysicalPuppet.PosePart> pose)
        {
            return GetPuppet().RestorePose(pose);
        }

        public static CharacterContacts TryGrip(PhysicalHandDriver hand, Vector3 point, float radius)
        {
            if (hand == null || hand.Body == null) return null;
            int count = Physics.OverlapSphereNonAlloc(point, radius, Nearby, ~4, QueryTriggerInteraction.Ignore);
            CharacterContacts best = null; Limb limb = Limb.None; Vector3 anchor = point;
            float distance = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                var c = Nearby[i]; if (c == null) continue;
                var part = c.GetComponentInParent<PuppetPart>();
                var contacts = part != null ? part.Owner.Contacts : c.GetComponentInParent<CharacterContacts>();
                if (contacts == null) continue;
                Limb candidate = part != null ? part.Limb : Limb.None;
                if (part == null)
                    foreach (var link in contacts.links) if (link.shape == c) { candidate = link.limb; break; }
                if (!contacts.HasRoom(candidate)) continue;
                Vector3 closest = c.ClosestPoint(point); float d = (closest - point).sqrMagnitude;
                if (d < distance) { best = contacts; limb = candidate; anchor = closest; distance = d; }
            }
            if (best == null) return null;
            var physical = best.GetPuppet();
            if (!physical.Activate() || !physical.Grab(limb, hand, anchor)) return null;
            int slot = FirstSlot(limb);
            if (best.hands[slot] != null) slot++;
            best.hands[slot] = hand; best.HasGrip = true; return best;
        }
        public void ReleaseGrip(PhysicalHandDriver hand)
        {
            for (int i = 0; i < hands.Length; i++)
                if (hands[i] == hand) { if (puppet != null) puppet.Release((Limb)(i / 2 + 1), hand); hands[i] = null; }
            HasGrip = false;
            for (int i = 0; i < hands.Length; i++) HasGrip |= hands[i] != null;
        }
        public void ClearGrips()
        {
            for (int i = 0; i < hands.Length; i++) hands[i] = null;
            HasGrip = false;
        }
        public void ForgetGrip(Limb limb, PhysicalHandDriver hand)
        {
            int first = FirstSlot(limb);
            for (int i = first; i < first + 2; i++) if (hands[i] == hand) hands[i] = null;
            HasGrip = false;
            for (int i = 0; i < hands.Length; i++) HasGrip |= hands[i] != null;
        }
        public static CharacterContacts FromCollider(Collider c)
        {
            if (c == null) return null;
            var part = c.GetComponentInParent<PuppetPart>();
            return part != null ? part.Owner.Contacts : c.GetComponentInParent<CharacterContacts>();
        }
        public void Push(Vector3 velocity, Vector3 point)
        {
            if (puppet != null && puppet.Active) return; // Dynamic bodies already receive the contact impulse.
            if (lastPushTime == Time.fixedTime || velocity.sqrMagnitude < 0.25f) return;
            lastPushTime = Time.fixedTime;
            var physical = GetPuppet();
            if (physical.Activate()) physical.Impulse(velocity, point);
        }
        public void Freeze()
        {
            foreach (var link in links) UpdateLink(link);
            enabled = false;
        }
        private void OnDestroy() { if (puppet != null) puppet.Dispose(); }
    }
}
