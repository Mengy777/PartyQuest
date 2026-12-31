using UnityEngine;
using UnityEngine.InputSystem;

namespace PartyQuest
{
    public sealed partial class QuestPlayer
    {
        private InputAction phone;
        private readonly Vector3[] route = new Vector3[4];
        private GameObject beacon;
        private Material beaconMaterial;
        private int checkpoint;
        private float routeStart;
        internal bool Racing => beacon != null;
        internal string RaceResult { get; private set; } = "";

        internal bool ToggleRoute()
        {
            if (Racing) { EndRace(); return true; }
            if (residents == null || !residents.RosterReady || Sitting) return false;
            Vector3[] points = { new Vector3(0,0,3.6f), new Vector3(3.6f,0,-2.1f),
                new Vector3(-3,0,-7.5f), new Vector3(-5.5f,0,-10.8f) };
            var path = new UnityEngine.AI.NavMeshPath();
            var filter = new UnityEngine.AI.NavMeshQueryFilter {
                agentTypeID = residents.Navigation.AgentType, areaMask = UnityEngine.AI.NavMesh.AllAreas };
            if (!residents.Navigation.Sample(transform.position,1f,out var previous)) return false;
            for (int i=0;i<route.Length;i++)
            {
                if (!residents.Navigation.Sample(points[i],1.5f,out route[i]) ||
                    !UnityEngine.AI.NavMesh.CalculatePath(previous,route[i],filter,path) ||
                    path.status != UnityEngine.AI.NavMeshPathStatus.PathComplete) return false;
                previous=route[i];
            }
            beacon=GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            beacon.name="Route marker";
            beacon.GetComponent<Collider>().enabled=false;
            beaconMaterial=new Material(Resources.Load<Shader>("PartyQuestMenu"));
            beaconMaterial.SetColor("_Color",new Color(0.12f,0.96f,0.78f,0.64f));
            beaconMaterial.SetFloat("_UseAtlas",0);
            beaconMaterial.SetFloat("_ZWrite",0);
            beacon.GetComponent<Renderer>().sharedMaterial=beaconMaterial;
            beacon.transform.localScale=new Vector3(0.32f,0.4f,0.32f);
            checkpoint=0; routeStart=Time.time; RaceResult="";
            beacon.transform.position=route[0]+Vector3.up*0.44f;
            return true;
        }

        private void TickRoute()
        {
            if (!Racing) return;
            if (mapMenu.IsOpen) { routeStart+=Time.deltaTime; return; }
            if ((transform.position-route[checkpoint]).sqrMagnitude>0.81f) return;
            WorldAudio.Play(WorldAudio.Effect.Grab,route[checkpoint],0.5f);
            if (++checkpoint<route.Length) { beacon.transform.position=route[checkpoint]+Vector3.up*0.44f; return; }
            float seconds=Time.time-routeStart;
            float record=Mathf.Min(seconds,PlayerPrefs.GetFloat("PQ.Route",float.MaxValue));
            PlayerPrefs.SetFloat("PQ.Route",record);
            RaceResult=SessionSettings.T("Route ","Маршрут ")+seconds.ToString("F1")+SessionSettings.T(" s / Best "," с / Рекорд ")+record.ToString("F1");
            EndRace();
            mapMenu.ShowPhone(head,residents);
        }

        private void EndRace()
        {
            if (beacon!=null) Destroy(beacon);
            if (beaconMaterial!=null) Destroy(beaconMaterial);
            beacon=null;
        }

        private HouseLife.Stop seat;
        private Vector3 returnPoint;
        private float priorLift;
        private const int BodyMask = ~((1 << 2) | (1 << CharacterContacts.ContactLayer) | (1 << Grabbable.SmallPropLayer));
        public SandboxController Tools { get; private set; }
        public bool Sitting => seat != null;

        internal void BeginSession(bool free)
        {
            opened = true;
            mapMenu.Close();
            if (free && Tools == null)
            {
                Tools = gameObject.AddComponent<SandboxController>();
                Tools.Prepare(head);
            }
            residents?.SetPaused(false);
            ApplyStyle();
        }

        internal void ApplyStyle()
        {
            if (avatar == null) return;
            var block = new MaterialPropertyBlock();
            Color tint = SessionSettings.Style == 1 ? new Color(0.34f,0.73f,1) :
                SessionSettings.Style == 2 ? new Color(0.92f,0.42f,0.38f) : Color.white;
            foreach (var part in avatar.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                var mats = part.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null || !mats[i].HasProperty("_Color")) continue;
                    string n = (part.name + " " + mats[i].name).ToLowerInvariant();
                    if (!n.Contains("shirt") && !n.Contains("polo") && !n.Contains("pants") && !n.Contains("jeans")) continue;
                    part.GetPropertyBlock(block, i);
                    block.SetColor("_Color", mats[i].GetColor("_Color") * tint);
                    part.SetPropertyBlock(block, i);
                }
            }
        }

        internal void Calibrate()
        {
            if (!Sitting && InXR)
            {
                float old = virtualLift;
                virtualLift = Mathf.Clamp(1.65f - physicalEyeHeight, -0.95f, 0.95f);
                AdjustHeight(0);
                if (motor.height + 0.01f < physicalEyeHeight + virtualLift) virtualLift = old;
            }
        }

        private bool ClearAt(Vector3 p)
        {
            int count = Physics.OverlapCapsuleNonAlloc(p + Vector3.up * (motor.radius + 0.05f),
                p + Vector3.up * (motor.height - motor.radius), motor.radius, heightHits, BodyMask, QueryTriggerInteraction.Ignore);
            if (count == heightHits.Length) return false;
            for (int i = 0; i < count; i++)
                if (heightHits[i] != motor && heightHits[i].GetComponent<FloorSurface>() == null) return false;
            foreach (var actor in residents.Actors)
                if (actor != null && (actor.transform.position - p).sqrMagnitude < 0.25f) return false;
            return true;
        }

        internal bool ToggleSeat()
        {
            if (residents == null) return false;
            Vector3 before = transform.position;
            if (seat == null)
            {
                seat = residents.PlayerChair(before);
                if (seat == null) return false;
                Vector3 facing = Vector3.ProjectOnPlane(head.forward,Vector3.up);
                if (Vector3.Dot(facing,-seat.facing) < 0.2f) { seat=null; return false; }
                seat.reservedByPlayer = true;
                priorLift = virtualLift;
                returnPoint = before;
                motor.enabled = false;
                transform.position = seat.seat;
                virtualLift = seat.eyeHeight - physicalEyeHeight;
            }
            else
            {
                Vector3 target = ClearAt(returnPoint) ? returnPoint : seat.approach;
                if (!ClearAt(target)) return false;
                seat.reservedByPlayer = false;
                seat = null;
                transform.position = target;
                motor.enabled = true;
                virtualLift = priorLift;
            }
            verticalSpeed = 0;
            avatar?.SitPlayer(Sitting);
            RebaseHands(before, Quaternion.identity, transform.position - before);
            return true;
        }
    }

    internal static class SessionSettings
    {
        internal static bool Ru = PlayerPrefs.GetInt("PQ.Russian", 1) != 0;
        internal static int Style = Mathf.Clamp(PlayerPrefs.GetInt("PQ.Style"), 0, 2);
        internal static bool Lite = PlayerPrefs.GetInt("PQ.Lite") != 0;
        internal static string T(string en, string ru) => Ru ? ru : en;
        internal static void Apply()
        {
            PlayerPrefs.SetInt("PQ.Russian", Ru ? 1 : 0);
            PlayerPrefs.SetInt("PQ.Style", Style);
            PlayerPrefs.SetInt("PQ.Lite", Lite ? 1 : 0);
            PlayerPrefs.Save();
            QualitySettings.globalTextureMipmapLimit = Lite ? 1 : 0;
            Shader.SetGlobalFloat("_PQLite", Lite ? 1 : 0);
        }
    }
}
