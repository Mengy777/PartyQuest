using System;
using UnityEngine;

namespace PartyQuest
{
    // All rotations are world-space quaternions. The wrist frame points +Z along
    // the fingers and +Y out of the back of the hand.
    public static class HandMath
    {
        public static Vector3 RebasePoint(Vector3 point, Vector3 pivot, Quaternion rotation, Vector3 translation) =>
            pivot + rotation * (point - pivot) + translation;

        public static Quaternion Error(Quaternion target, Quaternion current)
        {
            var q = target * Quaternion.Inverse(current);
            if (q.w < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
            return q;
        }

        public static Vector3 RotationVector(Quaternion target, Quaternion current)
        {
            var q = Error(target, current);
            var v = new Vector3(q.x, q.y, q.z);
            float sin = v.magnitude;
            if (sin < 0.00001f) return v * 2f;
            return v * (2f * Mathf.Atan2(sin, Mathf.Clamp(q.w, 0f, 1f)) / sin);
        }

        public static Vector3 PositionForce(Vector3 error, Vector3 velocityError,
            float mass, float frequency, float maximum)
        {
            float w = 2f * Mathf.PI * frequency;
            return Vector3.ClampMagnitude(mass * (w * w * error + 2f * w * velocityError), maximum);
        }

        // Implicit damping keeps a stiff drive stable at the physics timestep.
        public static Vector3 DriveAcceleration(Vector3 error, Vector3 velocityError, float frequency)
        {
            float w = 2f * Mathf.PI * frequency;
            float dt = Time.fixedDeltaTime;
            float denominator = 1f + 2f * w * dt + w * w * dt * dt;
            return (w * w * error + (2f * w + w * w * dt) * velocityError) / denominator;
        }

        public static Vector3 Torque(Rigidbody body, Quaternion target, Vector3 angularVelocity,
            float frequency, float maximum)
        {
            Vector3 acceleration = DriveAcceleration(RotationVector(target, body.rotation),
                angularVelocity - body.angularVelocity, frequency);
            Quaternion inertiaFrame = body.rotation * body.inertiaTensorRotation;
            Vector3 local = Quaternion.Inverse(inertiaFrame) * acceleration;
            Vector3 torque = inertiaFrame * Vector3.Scale(body.inertiaTensor, local);
            return Vector3.ClampMagnitude(torque, maximum);
        }

        public static Vector3 Pole(Vector3 direction, Vector3 preferred, Vector3 fallback)
        {
            var p = Vector3.ProjectOnPlane(preferred, direction);
            if (p.sqrMagnitude < 0.001f) p = Vector3.ProjectOnPlane(fallback, direction);
            if (p.sqrMagnitude < 0.001f) p = Vector3.ProjectOnPlane(Vector3.right, direction);
            if (p.sqrMagnitude < 0.001f) p = Vector3.ProjectOnPlane(Vector3.up, direction);
            return p.normalized;
        }
    }

    [Serializable]
    public struct WristCalibration
    {
        public Vector3 position;
        public Vector3 euler;

        public static WristCalibration Default(bool left)
        {
            // Initial grip-space estimate. Each side can be calibrated independently.
            return new WristCalibration { position = new Vector3(left ? -0.012f : 0.012f, -0.045f, -0.075f),
                euler = Vector3.zero };
        }

        public static WristCalibration Load(bool left)
        {
            string key = left ? "PQ.Wrist.Left." : "PQ.Wrist.Right.";
            var d = Default(left);
            d.position = new Vector3(PlayerPrefs.GetFloat(key + "x", d.position.x),
                PlayerPrefs.GetFloat(key + "y", d.position.y), PlayerPrefs.GetFloat(key + "z", d.position.z));
            d.euler = new Vector3(PlayerPrefs.GetFloat(key + "rx", d.euler.x),
                PlayerPrefs.GetFloat(key + "ry", d.euler.y), PlayerPrefs.GetFloat(key + "rz", d.euler.z));
            return d;
        }

        public void Save(bool left)
        {
            string key = left ? "PQ.Wrist.Left." : "PQ.Wrist.Right.";
            PlayerPrefs.SetFloat(key + "x", position.x); PlayerPrefs.SetFloat(key + "y", position.y);
            PlayerPrefs.SetFloat(key + "z", position.z); PlayerPrefs.SetFloat(key + "rx", euler.x);
            PlayerPrefs.SetFloat(key + "ry", euler.y); PlayerPrefs.SetFloat(key + "rz", euler.z);
            PlayerPrefs.Save();
        }

        public Pose Map(Pose grip) => new Pose(grip.position + grip.rotation * position,
            grip.rotation * Quaternion.Euler(euler));
    }

    // A small dynamic palm proxy. The target is tracked independently of the
    // physics body so contact can stop the virtual hand at a surface.
    [DefaultExecutionOrder(-60)]
    public sealed class PhysicalHandDriver : MonoBehaviour
    {
        private Rigidbody body;
        private Collider[] shapes;
        private Transform visual;
        private Pose target;
        private Vector3 targetVelocity, targetAngularVelocity;
        private double lastSample;
        private Pose velocitySample;
        private int sampleFrame = -1;
        private bool tracked, loaded;
        private Collider playerCollider;
        private int contactCount;
        private float nextContactSound;
        private readonly Collider[] fingerShapes = new Collider[15];
        private readonly Transform[] fingerParts = new Transform[15];
        private readonly float[] fingerLengths = { 0.075f, 0.083f, 0.077f, 0.060f, 0.058f };
        private readonly Vector3[] fingerStarts = new Vector3[5];
        private float gripInput, triggerInput, thumbInput;
        private float lastGrip = -1f, lastTrigger = -1f;
        private bool leftHand;
        public void SetFingerInput(float grip, float trigger, float thumb)
        {
            gripInput = Mathf.Clamp01(grip); triggerInput = Mathf.Clamp01(trigger); thumbInput = Mathf.Clamp01(thumb);
        }
        public Transform Visual => visual;
        public Rigidbody Body => body;
        public Collider[] Shapes => shapes;
        public bool Tracked => tracked;
        public float TrackingSampleAgeMs => tracked && lastSample > 0
            ? Mathf.Max(0f, (float)(Time.unscaledTimeAsDouble - lastSample) * 1000f) : 0f;
        public bool InContact => contactCount > 0;
        public void SetLoaded(bool value) => loaded = value;

        public void ApplyReaction(Vector3 force, Vector3 point)
        {
            if (!tracked || body == null || body.isKinematic) return;
            body.AddForceAtPosition(Vector3.ClampMagnitude(force, 90f), point, ForceMode.Force);
        }
        public Vector3 Velocity => body != null ? body.linearVelocity : Vector3.zero;
        public Vector3 AngularVelocity => body != null ? body.angularVelocity : Vector3.zero;

        public static PhysicalHandDriver Create(string name, Collider player)
        {
            var go = new GameObject(name + " physical hand");
            go.layer = 2;
            var driver = go.AddComponent<PhysicalHandDriver>();
            driver.Initialize(name, player);
            return driver;
        }

        private void Initialize(string name, Collider player)
        {
            playerCollider = player;
            var palm = gameObject.AddComponent<BoxCollider>();
            palm.center = new Vector3(0, 0, 0.055f);
            palm.size = new Vector3(0.078f, 0.035f, 0.105f);
            leftHand = name == "LeftHand";
            palm.center = new Vector3(0, 0, 0.017f);
            palm.size = new Vector3(0.080f, 0.033f, 0.075f);
            palm.contactOffset = 0.004f;
            float side = leftHand ? -1f : 1f;
            fingerStarts[0] = new Vector3(-side * 0.027f, 0, 0.048f);
            fingerStarts[1] = new Vector3(-side * 0.009f, 0, 0.052f);
            fingerStarts[2] = new Vector3(side * 0.011f, 0, 0.049f);
            fingerStarts[3] = new Vector3(side * 0.029f, 0, 0.040f);
            fingerStarts[4] = new Vector3(-side * 0.034f, -0.004f, 0.005f);
            for (int f = 0; f < 5; f++)
                for (int j = 0; j < 3; j++)
                {
                    int k = f * 3 + j;
                    var part = new GameObject("Finger " + f + " joint " + j);
                    part.layer = 2;
                    part.transform.SetParent(transform, false);
                    fingerParts[k] = part.transform;
                    var capsule = part.AddComponent<CapsuleCollider>();
                    capsule.direction = 2;
                    capsule.contactOffset = 0.0025f;
                    capsule.radius = f == 4 ? 0.009f : f == 3 ? 0.0065f : 0.008f;
                    float length = fingerLengths[f] * (j == 0 ? 0.44f : j == 1 ? 0.33f : 0.23f);
                    capsule.height = Mathf.Max(2f * capsule.radius, length + capsule.radius);
                    capsule.center = new Vector3(0, 0, length * 0.5f);
                    fingerShapes[k] = capsule;
                }
            shapes = new Collider[16];
            shapes[0] = palm;
            for (int i = 0; i < fingerShapes.Length; i++) shapes[i + 1] = fingerShapes[i];
            UpdateFingerShapes();
            body = gameObject.AddComponent<Rigidbody>();
            body.useGravity = false; body.isKinematic = true;
            body.mass = 0.35f;
            body.maxAngularVelocity = 35f;
            body.maxDepenetrationVelocity = 1.8f;
            body.solverIterations = 12;
            body.solverVelocityIterations = 4;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.constraints = RigidbodyConstraints.None;
            if (player != null) foreach (var shape in shapes) Physics.IgnoreCollision(shape, player, true);
            foreach (var shape in shapes) shape.enabled = false;
            visual = new GameObject(name + " wrist presentation").transform;
        }

        public void Rebase(Vector3 pivot, Quaternion rotation, Vector3 translation)
        {
            if (!tracked || body == null) return;
            body.position = HandMath.RebasePoint(body.position, pivot, rotation, translation);
            body.rotation = rotation * body.rotation;
            body.linearVelocity = rotation * body.linearVelocity;
            body.angularVelocity = rotation * body.angularVelocity;
            target = new Pose(HandMath.RebasePoint(target.position, pivot, rotation, translation),
                rotation * target.rotation);
            targetVelocity = rotation * targetVelocity;
            targetAngularVelocity = rotation * targetAngularVelocity;
            contactCount = 0;
            UpdatePresentation();
        }

        public void SetTracked(bool value)
        {
            if (tracked == value) return;
            tracked = value;
            if (body == null) return;
            if (!value)
            {
                foreach (var shape in shapes) shape.enabled = false;
                body.collisionDetectionMode = CollisionDetectionMode.Discrete;
                body.isKinematic = true;
                contactCount = 0; loaded = false;
                lastSample = 0; sampleFrame = -1;
            }
        }

        public void SetTarget(Pose pose, bool sampleVelocity, bool reset = false)
        {
            if (body == null || !tracked) return;
            bool jump = lastSample == 0 || reset || Vector3.Distance(target.position, pose.position) > 0.65f
                || Quaternion.Angle(target.rotation, pose.rotation) > 110f;
            if (jump)
            {
                targetVelocity = targetAngularVelocity = Vector3.zero;
                body.position = pose.position; body.rotation = pose.rotation;
                if (!body.isKinematic) { body.linearVelocity = Vector3.zero; body.angularVelocity = Vector3.zero; }
                if (body.isKinematic)
                {
                    body.isKinematic = false;
                    body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                    foreach (var shape in shapes)
                    {
                        shape.enabled = true;
                        if (playerCollider != null) Physics.IgnoreCollision(shape, playerCollider, true);
                    }
                }
                velocitySample = pose;
                lastSample = Time.unscaledTimeAsDouble;
                sampleFrame = Time.frameCount;
            }
            else if (sampleVelocity && sampleFrame != Time.frameCount)
            {
                double now = Time.unscaledTimeAsDouble;
                float dt = (float)(now - lastSample);
                if (dt > 0.001f && dt < 0.15f)
                {
                    var v = Vector3.ClampMagnitude((pose.position - velocitySample.position) / dt, 6f);
                    var a = Vector3.ClampMagnitude(HandMath.RotationVector(pose.rotation, velocitySample.rotation) / dt, 25f);
                    float blend = 1f - Mathf.Exp(-75f * dt);
                    targetVelocity = Vector3.Lerp(targetVelocity, v, blend);
                    targetAngularVelocity = Vector3.Lerp(targetAngularVelocity, a, blend);
                }
                else targetVelocity = targetAngularVelocity = Vector3.zero;
                velocitySample = pose;
                lastSample = now;
                sampleFrame = Time.frameCount;
            }
            // Render-time tracking may update the pose without changing the velocity sample.
            target = pose;
        }

        private void UpdateFingerShapes()
        {
            if (Mathf.Abs(gripInput - lastGrip) < 0.003f && Mathf.Abs(triggerInput - lastTrigger) < 0.003f) return;
            lastGrip = gripInput; lastTrigger = triggerInput;
            float side = leftHand ? -1f : 1f;
            for (int f = 0; f < 5; f++)
            {
                float bend = f == 0 ? triggerInput : f == 4 ? gripInput * triggerInput : gripInput;
                Vector3 point = fingerStarts[f];
                float angle = 0f;
                for (int j = 0; j < 3; j++)
                {
                    angle += (j == 0 ? 8f + bend * 39f : j == 1 ? 9f + bend * 58f : 6f + bend * 41f);
                    float rad = angle * Mathf.Deg2Rad * (f == 4 ? 0.65f : 1f);
                    Vector3 direction = new Vector3(f == 4 ? side * 0.65f : 0f,
                        -Mathf.Sin(rad), Mathf.Cos(rad) * (f == 4 ? 0.75f : 1f)).normalized;
                    var part = fingerParts[f * 3 + j];
                    if (part != null)
                    {
                        part.localPosition = point;
                        part.localRotation = Quaternion.FromToRotation(Vector3.forward, direction);
                    }
                    point += direction * fingerLengths[f] * (j == 0 ? 0.44f : j == 1 ? 0.33f : 0.23f);
                }
            }
        }

        private void FixedUpdate()
        {
            if (!tracked || body == null || body.isKinematic) return;
            UpdateFingerShapes();
            // Damping and force limits keep contacts stable even after fast controller motion.
            var force = body.mass * HandMath.DriveAcceleration(target.position - body.position,
                targetVelocity - body.linearVelocity, loaded ? 7f : 9f);
            body.AddForce(Vector3.ClampMagnitude(force, 100f), ForceMode.Force);
            body.AddTorque(HandMath.Torque(body, target.rotation, targetAngularVelocity, loaded ? 6f : 8f, 4f), ForceMode.Force);
        }

        public void UpdatePresentation()
        {
            if (visual == null || !tracked || body == null) return;
            // In free space use the newest tracking sample to avoid a physics-tick
            // delay. At contacts the physical pose wins.
            bool free = !loaded && contactCount == 0;
            // Transform uses the interpolated Rigidbody pose between physics ticks.
            visual.SetPositionAndRotation(free ? target.position : body.transform.position,
                free ? target.rotation : body.transform.rotation);
        }

        private void LateUpdate() => UpdatePresentation();
        public void PlayContact(float volume)
        {
            if (Time.time < nextContactSound) return;
            nextContactSound = Time.time + 0.2f;
            WorldAudio.Play(WorldAudio.Effect.Impact, body != null ? body.position : transform.position, volume * 0.35f);
        }

        private void OnCollisionEnter(Collision c)
        {
            contactCount++;
            OnCollisionStay(c);
            if (c.relativeVelocity.sqrMagnitude > 1.4f)
                PlayContact(Mathf.Min(0.4f, c.relativeVelocity.magnitude * 0.07f));
        }
        private void OnCollisionStay(Collision c)
        {
            if (body == null || c.collider == null || c.contactCount == 0) return;
            var character = CharacterContacts.FromCollider(c.collider);
            if (character == null) return;
            Vector3 normal = c.GetContact(0).normal;
            float speed = Mathf.Max(0f, -Vector3.Dot(targetVelocity, normal));
            if (speed > 0f) character.Push(-normal * speed, c.GetContact(0).point);
        }
        private void OnCollisionExit(Collision c) { contactCount = Mathf.Max(0, contactCount - 1); }
        private void OnDestroy() { if (visual != null) Destroy(visual.gameObject); }
    }
}
