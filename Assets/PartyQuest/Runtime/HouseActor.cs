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
        public bool Seated => state == State.Seated || state == State.Sitting || state == State.Standing;
        public bool IsPaused => localPause;
        public bool IsSpawned { get; private set; }
        public bool IsFrank => !IsSpawned && string.Equals(CharacterName, "frank", System.StringComparison.OrdinalIgnoreCase);
        public int RosterIndex { get; private set; }
        public Vector3 SavePosition => Seated && stop != null ? stop.approach : transform.position;
        public void MarkSpawned() => IsSpawned = true;

        public void SeatAtAssignedChair()
        {
            if (life == null || agent == null) return;
            var chair = IsFrank ? life.Reserve(this, LifeActivity.Seat)
                : life.ReserveNearest(this, LifeActivity.Seat, transform.position, 3.2f);
            if (chair == null || (IsFrank && !chair.frankOnly)) { life.Release(this); return; }
            stop = chair; activity = LifeActivity.Seat; state = State.Seated; sit = 1f;
            agent.enabled = false;
            transform.SetPositionAndRotation(chair.seat, Quaternion.LookRotation(-chair.facing, Vector3.up));
            remaining = IsFrank ? 65f : 14f + RosterIndex % 8;
        }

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
        public HouseLife Life => life;
        public int CarriedSnapshotId => carried != null ? carried.SnapshotId : -1;
        public bool RestoreCarried(Grabbable item)
        {
            if (item == null || carried != null || Rig == null) return false;
            Rig.SetNpcPose(sit, 0f, gaitPhase, false, Vector3.zero, 1f, 0f);
            if (!item.TakeForNpc(Rig.NpcGrip)) return false;
            carried = item; return true;
        }
        private enum State { Idle, Walk, Act, Sitting, Seated, Standing, Chat, Follow }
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
        private float gaitPhase, nextLook, lookUntil, lookCooldown;
        private int stairDirection, lastFootfall;
        private WorldAudio.Effect footSurface = WorldAudio.Effect.WoodStep;
        private float nextFootProbe;
        private Vector3 lookPoint, smoothLook, lookVelocity;
        private bool hasLook;
        private Quaternion lastFacing;
        private float turnMotion;
        private string blockedBy = "";
        private float blockedSince = -1f, nextDetour;
        private int detourAttempts;
        private bool detouring;
        public string NavigationDebug => agent == null ? "no agent" : !agent.enabled ? "agent disabled" :
            !agent.isOnNavMesh ? "off mesh" : "stopped=" + agent.isStopped + " velocity=" + agent.velocity
            + " desired=" + agent.desiredVelocity + " remaining=" + agent.remainingDistance
            + " path=" + agent.pathStatus + " destination=" + destination + " stairs=" + stairDirection + " blocked=" + blockedBy;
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
            lastFacing = transform.rotation;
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

        public bool NavigateTo(Vector3 point)
        {
            localPause = false;
            LeaveActivity();
            activity = LifeActivity.Roam;
            return Go(point);
        }

        private bool Go(Vector3 point)
        {
            if (!CanReach(point)) return false;
            life.ReleaseStairPass(this);
            destination = point;
            detouring = false; detourAttempts = 0; blockedSince = -1f; nextDetour = 0f;
            stairDirection = point.y - transform.position.y > 1.5f ? 1 :
                transform.position.y - point.y > 1.5f ? -1 : 0;
            agent.isStopped = false;
            agent.SetPath(checkPath);
            state = State.Walk;
            stuck = 0f; lastPosition = transform.position; nextCheck = Time.time + 1f;
            return true;
        }

        public void ApplyGlobalPause(bool value)
        {
            globalPause = value;
            if (value && life != null) life.ReleaseStairPass(this);
            UpdateAgentPause();
        }

        public void Push(Vector3 displacement)
        {
            if (agent == null || !agent.enabled || !agent.isOnNavMesh || Seated || localPause || globalPause || stairDirection != 0) return;
            displacement.y = 0f;
            if (displacement.sqrMagnitude < 0.000001f) return;
            var filter = new NavMeshQueryFilter { agentTypeID = life.Navigation.AgentType, areaMask = NavMesh.AllAreas };
            if (NavMesh.Raycast(transform.position, transform.position + displacement, out _, filter)) return;
            agent.Move(displacement);
        }

        private void UpdateAgentPause()
        {
            if (agent != null && agent.enabled && agent.isOnNavMesh)
                agent.isStopped = localPause || globalPause || state == State.Idle || state == State.Act
                    || state == State.Chat || state == State.Sitting || state == State.Seated || state == State.Standing;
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
            if (life != null) life.ReleaseStairPass(this);
            stairDirection = 0;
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
                else if (Seated) Sit();
                else if (state == State.Act) Act();
                else if (state == State.Chat) Chat();
            }
            Vector3 velocity = agent != null && agent.enabled && agent.isOnNavMesh ? agent.velocity : Vector3.zero;
            walk = Mathf.MoveTowards(walk, Mathf.Clamp01(velocity.magnitude), dt * 2.5f);
            // Phase follows ground travel. A stopped agent must not slide in place.
            float groundSpeed = Vector3.ProjectOnPlane(velocity,Vector3.up).magnitude;
            gaitPhase = Mathf.Repeat(gaitPhase + dt * groundSpeed * Mathf.PI / (0.52f + 0.02f * (RosterIndex % 4)), Mathf.PI * 2);
            int footfall = Mathf.FloorToInt(gaitPhase / Mathf.PI);
            if (footfall != lastFootfall && walk > 0.35f)
                WorldAudio.ActorStep(transform.position, ref footSurface, ref nextFootProbe);
            lastFootfall = footfall;
            float turn = dt > 0.001f ? Vector3.SignedAngle(lastFacing * Vector3.forward,
                transform.forward, Vector3.up) / (180f * dt) : 0f;
            turnMotion = Mathf.Lerp(turnMotion, Mathf.Clamp(turn, -1f, 1f), 1f - Mathf.Exp(-8f * dt));
            lastFacing = transform.rotation;
            sit = Mathf.MoveTowards(sit, Seated && state != State.Standing ? 1f : 0f, dt * 2f);
            carry = Mathf.MoveTowards(carry, carried != null ? 1f : 0f, dt * 3f);
            UpdateGaze(dt);
            Rig.SeatDrop = stop != null && stop.kind == LifeActivity.Seat ? 1.59f - stop.eyeHeight : 0.39f;
            Rig.SetNpcPose(sit, walk, gaitPhase, hasLook, smoothLook, carry, Replying || state == State.Chat ? 1f : 0f, turnMotion);
            float nodTime = 3.4f - (replyUntil - Time.time);
            Rig.GreetingNod = Replying && greeting && nodTime < 0.7f
                ? 9f * Mathf.Pow(Mathf.Sin(Mathf.PI * nodTime / 0.7f), 2f) : 0f;
            UpdateSpeech();
        }

        private void UpdateGaze(float dt)
        {
            float now = Time.time;
            Vector3 eye = transform.position + Vector3.up * 1.6f;
            if (Replying) { lookPoint = listener.position; lookUntil = replyUntil; }
            else if (partner != null && (state == State.Chat || activity == LifeActivity.Conversation))
            { lookPoint = partner.transform.position + Vector3.up * 1.55f; lookUntil = now + 0.4f; }
            else if (now >= nextLook)
            {
                nextLook = now + Random.Range(2.4f, 5.8f);
                lookUntil = now + Random.Range(1.0f, 2.6f);
                lookPoint = eye + Quaternion.AngleAxis(Random.Range(-38f, 38f), Vector3.up) * transform.forward * 3f;
                if (stop != null && (state == State.Act || Seated) && Random.value < 0.55f)
                    lookPoint = stop.center + Vector3.up * 0.8f;
                else
                {
                    var camera = life.View;
                    Vector3 playerDir = camera != null ? eye - camera.transform.position : Vector3.zero;
                    bool attentive = camera != null && playerDir.sqrMagnitude < 5.3f
                        && Vector3.Dot(camera.transform.forward, playerDir.normalized) > 0.87f;
                    if (attentive && now >= lookCooldown && Random.value < 0.65f)
                    { lookPoint = camera.transform.position; lookCooldown = now + 9f; }
                    else if (Random.value < 0.45f)
                    {
                        float best = 16f;
                        foreach (var other in life.Actors)
                        {
                            if (other == null || other == this) continue;
                            Vector3 d = other.transform.position - transform.position;
                            if (d.sqrMagnitude >= best || Vector3.Dot(transform.forward, d.normalized) < 0.15f) continue;
                            best = d.sqrMagnitude; lookPoint = other.transform.position + Vector3.up * 1.55f;
                        }
                    }
                }
            }
            hasLook = now < lookUntil;
            if (!hasLook) lookPoint = eye + transform.forward * 3f;
            if (smoothLook == Vector3.zero) smoothLook = lookPoint;
            smoothLook = Vector3.SmoothDamp(smoothLook, lookPoint, ref lookVelocity, 0.22f, 12f, dt);
        }

        private bool WaitForStairs()
        {
            if (stairDirection == 0) return false;
            float y = transform.position.y;
            if ((stairDirection > 0 && y >= 3.10f) || (stairDirection < 0 && y <= 0.28f))
            { life.ReleaseStairPass(this); stairDirection = 0; return false; }
            Vector3 entry = stairDirection > 0 ? new Vector3(-0.65f, 0, 3.65f) : new Vector3(-0.65f, 0, 0.0f);
            Vector3 delta = transform.position - entry; delta.y = 0;
            if (delta.sqrMagnitude > 3.2f && (y < 0.4f || y > 2.9f)) return false;
            return !life.RequestStairPass(this);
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
            if (WaitForStairs()) { agent.isStopped = true; nextCheck = Time.time + 2f; return; }
            if (detouring && agent.remainingDistance <= 0.18f)
            {
                detouring = false;
                if (!CanReach(destination)) { LeaveActivity(); remaining = 2f; return; }
                agent.SetPath(checkPath); blockedSince = -1f;
            }
            Vector3 v = agent.desiredVelocity; v.y = 0f;
            if (v.sqrMagnitude > 0.03f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(v), 150f * Time.deltaTime);
            bool blocked = CheckDoorAndObstacle(v.sqrMagnitude > 0.03f ? v.normalized : transform.forward);
            if (blocked)
            {
                if (blockedSince < 0f) blockedSince = Time.time;
                if (stairDirection == 0 && !detouring && Time.time - blockedSince > 0.8f && Time.time >= nextDetour)
                {
                    nextDetour = Time.time + 1.2f;
                    if (TryDetour(v.sqrMagnitude > 0.03f ? v.normalized : transform.forward)) blocked = false;
                }
            }
            else blockedSince = -1f;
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

        private bool TryDetour(Vector3 forward)
        {
            if (detourAttempts >= 4) return false;
            detourAttempts++;
            Vector3 side = Vector3.Cross(Vector3.up, forward).normalized;
            for (int i = 0; i < 4; i++)
            {
                float sign = ((i + detourAttempts) & 1) == 0 ? 1f : -1f;
                float width = i < 2 ? 0.72f : 1.15f;
                Vector3 p = transform.position + side * (sign * width) + forward * 0.32f;
                if (!life.Navigation.Sample(p, 0.4f, out p) || !CanReach(p)) continue;
                Vector3 dir = p - transform.position; dir.y = 0f;
                if (dir.sqrMagnitude < 0.16f) continue;
                int count = Physics.CapsuleCastNonAlloc(transform.position + Vector3.up * 0.38f,
                    transform.position + Vector3.up * 1.4f, 0.17f, dir.normalized, CastHits, dir.magnitude,
                    ~4, QueryTriggerInteraction.Ignore);
                bool clear = true;
                for (int j = 0; j < count; j++)
                {
                    var c = CastHits[j].collider;
                    if (c == null || c.name == "Reverse collision" || c.transform.IsChildOf(transform)
                        || c.GetComponent<FloorSurface>() != null || c.GetComponentInParent<CharacterContacts>() != null) continue;
                    clear = false; break;
                }
                if (!clear) continue;
                agent.SetPath(checkPath); detouring = true; stuck = 0f; nextCheck = Time.time + 2f; return true;
            }
            return false;
        }

        private bool CheckDoorAndObstacle(Vector3 direction)
        {
            blockedBy = "";
            Vector3 a = transform.position + Vector3.up * 0.35f;
            Vector3 b = transform.position + Vector3.up * 1.42f;
            int count = Physics.CapsuleCastNonAlloc(a, b, 0.18f, direction, CastHits, 0.48f, ~4, QueryTriggerInteraction.Ignore);
            bool blocked = false;
            for (int i = 0; i < count; i++)
            {
                var c = CastHits[i].collider;
                if (c == null || c.name == "Reverse collision" || c.transform.IsChildOf(transform) || c.GetComponent<FloorSurface>() != null
                    || c.GetComponentInParent<CharacterContacts>() != null) continue;
                var door = c.GetComponentInParent<DoorHinge>();
                if (door != null)
                {
                    door.OpenForNpc();
                    if (!door.PassageOpen) blocked = true;
                }
                else { blocked = true; blockedBy = c.name; }
            }
            return blocked;
        }

        private void Arrive()
        {
            life.ReleaseStairPass(this); stairDirection = 0;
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
            if ((state == State.Sitting || state == State.Standing) && stop != null)
            {
                transform.position = Vector3.Lerp(stop.approach, stop.seat, Mathf.SmoothStep(0,1,sit));
                if (state == State.Sitting && sit >= 0.99f) state = State.Seated;
                if (state == State.Standing)
                {
                    if (sit > 0.01f) return;
                    StandUp(); life.Release(this); stop = null;
                    state = State.Idle; activity = LifeActivity.Roam; remaining = 2f; return;
                }
            }
            if (stop != null && stop.frankOnly) { remaining = Mathf.Max(remaining, 10f); return; }
            if (remaining > 0f) return;
            state = State.Standing;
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
                destination = p;
                if (stairDirection == 0)
                    stairDirection = p.y - transform.position.y > 1.5f ? 1 : transform.position.y - p.y > 1.5f ? -1 : 0;
                agent.SetPath(checkPath);
            }
            if (WaitForStairs()) { agent.isStopped = true; return; }
            Vector3 d = agent.desiredVelocity; d.y = 0;
            if (d.sqrMagnitude > 0.03f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(d), 150f * Time.deltaTime);
            agent.isStopped = CheckDoorAndObstacle(d.sqrMagnitude > 0.03f ? d.normalized : transform.forward);
        }

        public float CarriedDistanceSquared(Vector3 point)
        {
            return carried != null && Rig != null && Rig.NpcGrip != null
                ? (Rig.NpcGrip.position - point).sqrMagnitude : float.PositiveInfinity;
        }

        public Grabbable TakeCarried(PhysicalHandDriver hand)
        {
            if (carried == null || !carried.TransferFromNpc(hand)) return null;
            var item = carried; carried = null;
            return item;
        }

        public bool CanReceiveItem(Vector3 point, float radius)
        {
            return carried == null && Rig != null && Rig.NpcGrip != null
                && (Rig.NpcGrip.position - point).sqrMagnitude <= radius * radius;
        }

        public bool ReceiveItem(Grabbable item, PhysicalHandDriver hand)
        {
            if (item == null || !item.CanTransferFrom(hand) || !CanReceiveItem(item.transform.position, 0.55f)) return false;
            item.ReleaseHand(hand);
            if (!item.TakeForNpc(Rig.NpcGrip)) return false;
            carried = item;
            return true;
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

        private string response;
        private float replyUntil;
        private Transform listener;

        private bool greeting;
        private static readonly string[] SmallTalk = {
            "The garden is quiet tonight.", "Have you seen the paintings upstairs?",
            "I like the view from the patio.", "The kitchen gets busy around now.",
            "That sofa looks comfortable.", "It's nice to have everyone here."
        };
        private bool Replying => listener != null && Time.time < replyUntil &&
            (listener.position - transform.position).sqrMagnitude < 12.25f;

        public int Interactions { get; internal set; }
        private static readonly string[] SmallTalkRu = {
            "В саду так тихо.", "Видел картины наверху?", "Мне нравится вид с террасы.",
            "На кухне сейчас тесно.", "Уютный диван.", "Здорово, что все собрались."
        };
        private static readonly string[] LinesRu = {
            "Как дела?", "Хорошо, а ты?", "Красиво здесь.", "Заглядывал на кухню?", "Пожалуй, присяду.", "Отлично."
        };

        public void Respond(int choice, Transform player)
        {
            if (player == null || localPause || globalPause) return;
            listener = player;
            replyUntil = Time.time + 3.4f;
            greeting = choice == 1;
            Interactions++;
            if (choice == 1) response = Interactions > 1 ? SessionSettings.T("Welcome back!", "Снова привет!") :
                SessionSettings.T("Hey! Good to see you.", "Привет! Как дела?");
            else if (choice == 3)
            {
                switch (activity)
                {
                    case LifeActivity.Seat: response = SessionSettings.T("Taking a little break.", "Немного отдыхаю."); break;
                    case LifeActivity.Kitchen: response = SessionSettings.T("Looking for a snack.", "Ищу перекус."); break;
                    case LifeActivity.Fireplace: response = SessionSettings.T("Warming up by the fire.", "Греюсь у огня."); break;
                    case LifeActivity.HotTub: response = SessionSettings.T("Getting some fresh air.", "Дышу свежим воздухом."); break;
                    case LifeActivity.Conversation: response = SessionSettings.T("Just catching up.", "Болтаем."); break;
                    default: response = SessionSettings.T("Just looking around.", "Осматриваюсь."); break;
                }
            }
            else response = (SessionSettings.Ru ? SmallTalkRu : SmallTalk)[Mathf.Abs((RosterIndex + Interactions) % SmallTalk.Length)];
        }

        private void UpdateSpeech()
        {
            bool speak = state == State.Chat && partner != null && !localPause && !globalPause;
            if (!speak && !Replying) { if (speech != null) speech.gameObject.SetActive(false); return; }
            int turn = Mathf.FloorToInt((Time.time - chatStart) / 2.8f);
            bool first = partner != null && string.CompareOrdinal(CharacterName, partner.CharacterName) < 0;
            if (!Replying && (turn % 2 == 0) != first) { if (speech != null) speech.gameObject.SetActive(false); return; }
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
            speech.text = Replying ? response : (SessionSettings.Ru ? LinesRu : Lines)[(turn + Mathf.Abs(CharacterName.GetHashCode() % Lines.Length)) % Lines.Length];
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
