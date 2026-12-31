using UnityEngine;
using UnityEngine.AI;

namespace PartyQuest
{
    [DefaultExecutionOrder(-20)]
    public sealed class HouseActor : MonoBehaviour
    {
        public CharacterRig Rig { get; private set; }
        public string CharacterName { get; private set; }
        public bool CanChat => !localPause && !globalPause && state == State.Idle && carried == null;
        public bool Seated => state == State.Seated || state == State.Sitting;
        public bool IsPaused => localPause;
        public bool IsSpawned { get; private set; }
        public int RosterIndex { get; private set; }
        public Vector3 SavePosition => Seated && stop != null ? stop.approach : transform.position;
        public void MarkSpawned() => IsSpawned = true;

        public void RestorePose(Vector3 point, Quaternion rotation, bool seated, bool paused)
        {
            LeaveActivity();
            if (agent != null && agent.enabled && agent.isOnNavMesh
                && life.Navigation.Sample(point, 0.8f, out var p))
            { agent.Warp(p); transform.rotation = rotation; }
            localPause = paused;
            if (seated && !paused)
            {
                stop = life.ReserveNearest(this, LifeActivity.Seat, point, 2f);
                if (stop != null && Go(stop.approach)) activity = LifeActivity.Seat;
                else { life.Release(this); stop = null; }
            }
            remaining = 3f; UpdateAgentPause();
        }
        public LifeActivity Activity => activity;
        private enum State { Idle, Walk, Act, Sitting, Seated, Chat, Follow }
        private State state;
        private LifeActivity activity;
        private HouseLife life;
        private NavMeshAgent agent;
        private NavMeshPath checkPath;
        private HouseLife.Stop stop;
        private HouseActor partner;
        private Transform follow;
        private Grabbable carried;
        private TextMesh speech;
        private float clock, remaining, sit, carry, walk, nextPlan, nextCheck, stuck, chatStart;
        private Vector3 destination, lastPosition;
        private bool localPause, globalPause, initialized, commandFollow;
        private static readonly Collider[] Hits = new Collider[24];
        private static readonly RaycastHit[] CastHits = new RaycastHit[24];
        private static readonly string[] Lines = {
            "How is it going?", "Pretty good. You?", "Nice place tonight.",
            "Have you seen the kitchen?", "I might sit for a while.", "Sounds good."
        };

        public void Initialize(CharacterRig rig, string name, HouseLife director, int index, Vector3 position)
        {
            Rig = rig; CharacterName = name; life = director; RosterIndex = index;
            checkPath = new NavMeshPath();
            transform.position = position;
            transform.rotation = Quaternion.Euler(0, (index * 137.5f) % 360f, 0);
            if (life.Navigation != null && life.Navigation.Available)
            {
                agent = gameObject.AddComponent<NavMeshAgent>();
                agent.agentTypeID = life.Navigation.AgentType;
                agent.radius = 0.22f; agent.height = 1.65f; agent.speed = 1.0f;
                agent.acceleration = 2.4f; agent.angularSpeed = 180f;
                agent.stoppingDistance = 0.10f; agent.updateRotation = false;
                agent.autoBraking = true; agent.autoRepath = true;
                agent.obstacleAvoidanceType = ObstacleAvoidanceType.MedQualityObstacleAvoidance;
                agent.avoidancePriority = 30 + index % 50;
            }
            clock = index * 1.71f;
            remaining = 2f + index % 6;
            state = State.Idle; activity = LifeActivity.Roam;
            nextCheck = Time.time + 1f;
            lastPosition = transform.position;
            initialized = true;
            life.Register(this);
        }

        public bool CanReach(Vector3 point)
        {
            if (agent == null || !agent.enabled || !agent.isOnNavMesh) return false;
            return agent.CalculatePath(point, checkPath) && checkPath.status == NavMeshPathStatus.PathComplete;
        }

        private bool Go(Vector3 point)
        {
            if (!CanReach(point)) return false;
            destination = point;
            agent.isStopped = false;
            agent.SetPath(checkPath);
            state = State.Walk;
            stuck = 0f; lastPosition = transform.position; nextCheck = Time.time + 1f;
            return true;
        }

        public void ApplyGlobalPause(bool value)
        {
            globalPause = value;
            UpdateAgentPause();
        }

        private void UpdateAgentPause()
        {
            if (agent != null && agent.enabled && agent.isOnNavMesh)
                agent.isStopped = localPause || globalPause || state == State.Idle || state == State.Act
                    || state == State.Chat || state == State.Sitting || state == State.Seated;
        }

        public bool PlaceAt(Vector3 point)
        {
            if (life == null || life.Navigation == null || !life.Navigation.Sample(point, 0.8f, out var p))
                return false;
            LeaveActivity();
            if (agent == null || !agent.enabled || !agent.isOnNavMesh) return false;
            if (!agent.Warp(p)) return false;
            localPause = false; state = State.Idle; remaining = 3f; UpdateAgentPause();
            return true;
        }

        public void Command(LifeActivity command, Transform player)
        {
            if (!initialized) return;
            localPause = false;
            if (command == LifeActivity.Pause) { localPause = true; UpdateAgentPause(); return; }
            LeaveActivity();
            commandFollow = command == LifeActivity.Follow;
            follow = player;
            remaining = 0f;
            if (command == LifeActivity.Seat)
            {
                stop = life.Reserve(this, LifeActivity.Seat);
                if (stop != null && Go(stop.approach)) { activity = LifeActivity.Seat; return; }
                life.Release(this); stop = null;
            }
            if (command == LifeActivity.Kitchen)
            {
                stop = life.Reserve(this, LifeActivity.Kitchen);
                if (stop != null && Go(stop.approach)) { activity = LifeActivity.Kitchen; return; }
                life.Release(this); stop = null;
            }
            activity = commandFollow ? LifeActivity.Follow : LifeActivity.Roam;
            state = commandFollow ? State.Follow : State.Idle;
            nextPlan = 0f;
            UpdateAgentPause();
        }

        public void BeginChat(HouseActor other, Vector3 point)
        {
            LeaveActivity();
            partner = other;
            activity = LifeActivity.Conversation;
            if (!Go(point)) { partner = null; state = State.Idle; activity = LifeActivity.Roam; }
        }

        private void LeaveActivity()
        {
            if (Seated) StandUp();
            life.Release(this); stop = null; partner = null;
            if (carried != null) DropItem();
            activity = LifeActivity.Roam; state = State.Idle;
            UpdateAgentPause();
        }

        private void StandUp()
        {
            sit = 0f;
            Vector3 exit = stop != null ? stop.approach : transform.position;
            if (agent != null && !agent.enabled && life.Navigation.Sample(exit, 1.2f, out var p))
            {
                transform.position = p; agent.enabled = true;
                if (agent.isOnNavMesh) agent.Warp(p);
            }
        }

        private void Update()
        {
            if (!initialized) return;
            float dt = Time.deltaTime;
            clock += dt;
            if (!localPause && !globalPause)
            {
                remaining -= dt;
                if (state == State.Idle) Idle();
                else if (state == State.Follow) FollowPlayer();
                else if (state == State.Walk) Walk();
                else if (state == State.Sitting || state == State.Seated) Sit();
                else if (state == State.Act) Act();
                else if (state == State.Chat) Chat();
            }
            Vector3 velocity = agent != null && agent.enabled && agent.isOnNavMesh ? agent.velocity : Vector3.zero;
            walk = Mathf.MoveTowards(walk, Mathf.Clamp01(velocity.magnitude), dt * 3f);
            sit = Mathf.MoveTowards(sit, Seated ? 1f : 0f, dt * 2f);
            carry = Mathf.MoveTowards(carry, carried != null ? 1f : 0f, dt * 3f);
            bool gaze = partner != null && (state == State.Chat || activity == LifeActivity.Conversation);
            Vector3 target = gaze ? partner.transform.position + Vector3.up * 1.55f : Vector3.zero;
            var camera = life.View;
            if (!gaze && camera != null && (camera.transform.position - transform.position).sqrMagnitude < 6.25f)
            { gaze = true; target = camera.transform.position; }
            if (!gaze && stop != null && (state == State.Act || Seated))
            { gaze = true; target = stop.center + Vector3.up * 0.8f; }
            Rig.SetNpcPose(sit, walk, clock, gaze, target, carry, state == State.Chat ? 1f : 0f);
            UpdateSpeech();
        }

        private void Idle()
        {
            if (remaining > 0f || Time.time < nextPlan) return;
            nextPlan = Time.time + 0.35f + Random.value * 0.5f;
            if (carried != null) DropItem();
            if (Random.value < 0.22f && life.Pair(this)) return;
            if (!life.Pick(this, out stop, out var point)) { remaining = 2f; return; }
            activity = stop != null ? stop.kind : LifeActivity.Roam;
            if (!Go(point)) { life.Release(this); stop = null; remaining = 2f; }
        }

        private void Walk()
        {
            if (agent == null || !agent.enabled || !agent.isOnNavMesh) { LeaveActivity(); remaining = 5f; return; }
            if (agent.pathPending) return;
            if (agent.pathStatus != NavMeshPathStatus.PathComplete)
            { LeaveActivity(); remaining = 3f; return; }
            Vector3 v = agent.desiredVelocity; v.y = 0f;
            if (v.sqrMagnitude > 0.03f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(v), 150f * Time.deltaTime);
            bool blocked = CheckDoorAndObstacle(v.sqrMagnitude > 0.03f ? v.normalized : transform.forward);
            agent.isStopped = blocked;
            if (agent.remainingDistance <= 0.16f && (!agent.hasPath || agent.velocity.sqrMagnitude < 0.08f))
            { Arrive(); return; }
            if (Time.time >= nextCheck)
            {
                float moved = (transform.position - lastPosition).sqrMagnitude;
                stuck = moved < 0.015f ? stuck + 1f : 0f;
                lastPosition = transform.position; nextCheck = Time.time + 1f;
                if (stuck >= 7f)
                { LeaveActivity(); remaining = 3f; }
            }
        }

        private bool CheckDoorAndObstacle(Vector3 direction)
        {
            Vector3 a = transform.position + Vector3.up * 0.35f;
            Vector3 b = transform.position + Vector3.up * 1.42f;
            int count = Physics.CapsuleCastNonAlloc(a, b, 0.18f, direction, CastHits, 0.48f, ~4, QueryTriggerInteraction.Ignore);
            bool blocked = false;
            for (int i = 0; i < count; i++)
            {
                var c = CastHits[i].collider;
                if (c == null || c.transform.IsChildOf(transform) || c.GetComponent<FloorSurface>() != null
                    || c.GetComponentInParent<CharacterContacts>() != null) continue;
                var door = c.GetComponentInParent<DoorHinge>();
                if (door != null)
                {
                    door.OpenForNpc();
                    if (!door.PassageOpen) blocked = true;
                }
                else blocked = true;
            }
            return blocked;
        }

        private void Arrive()
        {
            agent.isStopped = true; agent.ResetPath();
            if (activity == LifeActivity.Conversation && partner != null)
            { state = State.Chat; remaining = 12f; chatStart = Time.time; return; }
            if (stop != null)
            {
                transform.rotation = Quaternion.LookRotation(-stop.facing, Vector3.up);
                if (stop.kind == LifeActivity.Seat)
                {
                    agent.enabled = false;
                    state = State.Sitting; remaining = Random.Range(18f, 38f); return;
                }
                if (stop.kind == LifeActivity.Kitchen && stop.door != null) stop.door.OpenForNpc();
                if (stop.kind == LifeActivity.Control && stop.control != null && !stop.control.IsOn) stop.control.Toggle();
                state = State.Act; remaining = Random.Range(7f, 14f); return;
            }
            state = State.Idle; remaining = Random.Range(2f, 6f);
        }

        private void Sit()
        {
            if (state == State.Sitting && stop != null)
            {
                transform.position = Vector3.Lerp(stop.approach, stop.seat, sit);
                if (sit >= 0.99f) state = State.Seated;
            }
            if (remaining > 0f) return;
            StandUp(); life.Release(this); stop = null;
            state = State.Idle; activity = LifeActivity.Roam; remaining = 2f;
        }

        private void Act()
        {
            if (activity == LifeActivity.Kitchen && carried == null && remaining < 10f && stop != null)
                carried = life.TakeFood(this, stop.center);
            if (remaining > 0f) return;
            life.Release(this); stop = null; state = State.Idle; activity = LifeActivity.Roam;
            remaining = carried != null ? 12f : Random.Range(2f, 5f);
        }

        private void Chat()
        {
            if (partner == null || remaining <= 0f || partner.localPause || partner.globalPause)
            { partner = null; state = State.Idle; activity = LifeActivity.Roam; remaining = 3f; return; }
            Vector3 d = partner.transform.position - transform.position; d.y = 0;
            if (d.sqrMagnitude > 0.01f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(d), 120f * Time.deltaTime);
        }

        private void FollowPlayer()
        {
            if (!commandFollow || follow == null || agent == null || !agent.enabled || !agent.isOnNavMesh) return;
            if (Time.time >= nextPlan)
            {
                nextPlan = Time.time + 0.7f;
                Vector3 forward = Vector3.ProjectOnPlane(follow.forward, Vector3.up).normalized;
                Vector3 feet = follow.parent != null ? follow.parent.position : follow.position - Vector3.up * 1.55f;
                Vector3 p = feet - forward * 1.1f;
                if (!life.Navigation.Sample(p + Vector3.up * 0.15f, 0.8f, out p) || !CanReach(p))
                { agent.isStopped = true; return; }
                if ((p - transform.position).sqrMagnitude < 0.8f) { agent.isStopped = true; return; }
                destination = p; agent.SetPath(checkPath);
            }
            Vector3 d = agent.desiredVelocity; d.y = 0;
            if (d.sqrMagnitude > 0.03f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(d), 150f * Time.deltaTime);
            agent.isStopped = CheckDoorAndObstacle(d.sqrMagnitude > 0.03f ? d.normalized : transform.forward);
        }

        private void DropItem()
        {
            var item = carried; carried = null;
            if (item == null) return;
            Vector3 p = transform.position + transform.forward * 0.55f + Vector3.up * 1.15f;
            int n = Physics.RaycastNonAlloc(p, Vector3.down, CastHits, 1.3f, ~4, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var h = CastHits[i];
                if (h.collider.transform.IsChildOf(transform) || h.normal.y < 0.65f || h.distance >= nearest) continue;
                nearest = h.distance; p = h.point + Vector3.up * 0.12f;
            }
            item.ReleaseFromNpc(p);
        }

        private void UpdateSpeech()
        {
            bool speak = state == State.Chat && partner != null && !localPause && !globalPause;
            if (!speak) { if (speech != null) speech.gameObject.SetActive(false); return; }
            int turn = Mathf.FloorToInt((Time.time - chatStart) / 2.8f);
            bool first = string.CompareOrdinal(CharacterName, partner.CharacterName) < 0;
            if ((turn % 2 == 0) != first) { if (speech != null) speech.gameObject.SetActive(false); return; }
            if (speech == null)
            {
                var go = new GameObject("Conversation");
                go.transform.SetParent(transform, false);
                speech = go.AddComponent<TextMesh>();
                speech.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                speech.GetComponent<MeshRenderer>().sharedMaterial = speech.font.material;
                speech.anchor = TextAnchor.MiddleCenter; speech.alignment = TextAlignment.Center;
                speech.fontSize = 56; speech.characterSize = 0.025f;
                speech.color = new Color(0.92f, 0.97f, 1f);
            }
            speech.gameObject.SetActive(true);
            speech.text = Lines[(turn + Mathf.Abs(CharacterName.GetHashCode() % Lines.Length)) % Lines.Length];
            speech.transform.position = transform.position + Vector3.up * 1.92f;
            if (life.View != null) speech.transform.rotation = Quaternion.LookRotation(
                speech.transform.position - life.View.transform.position, Vector3.up);
        }

        private void OnDestroy()
        {
            if (carried != null) carried.ReleaseFromNpc(transform.position + Vector3.up);
            if (life != null) life.Unregister(this);
        }
    }
}