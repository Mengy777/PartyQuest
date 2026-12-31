using UnityEngine;

namespace PartyQuest
{
    public sealed class HouseWeather : MonoBehaviour
    {
        public static bool Day;
        public static int Mode;
        private float daylight, rain, flash, nextStrike, thunderAt;
        private AudioSource thunder, shower;
        private Mesh drops;
        private Material material;
        private Renderer rainRenderer;
        private Transform observer;
        private static readonly int Sky = Shader.PropertyToID("_PQSky");

        private void Awake()
        {
            Day = false; Mode = 0;
            SessionSettings.Apply();
            Shader.SetGlobalVector(Sky, Vector4.zero);
        }

        private void CreateRain()
        {
            var rng = new System.Random(223);
            float Unit() => (float)rng.NextDouble();
            const int count = 1450;
            var points = new Vector3[count*2];
            var indices = new int[count*2];
            for (int i=0; i<points.Length; i+=2)
            {
                points[i] = new Vector3(Unit()*20-10,Unit()*10,Unit()*20-10);
                points[i+1] = points[i];
                indices[i] = i; indices[i+1] = i+1;
            }
            var obj = new GameObject("Outdoor rain");
            obj.transform.SetParent(transform,false);
            drops = new Mesh { vertices=points };
            drops.SetIndices(indices,MeshTopology.Lines,0);
            drops.bounds = new Bounds(Vector3.zero,Vector3.one*140);
            obj.AddComponent<MeshFilter>().sharedMesh = drops;
            rainRenderer = obj.AddComponent<MeshRenderer>();
            rainRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            material = new Material(Resources.Load<Shader>("PartyQuestRain"));
            rainRenderer.sharedMaterial = material;
            shower=Loop(false); thunder=Loop(true);
        }

        private AudioSource Loop(bool storm)
        {
            var rng=new System.Random(storm ? 29 : 28);
            var samples=new float[44100];
            float low=0, deep=0;
            for (int i=0;i<samples.Length;i++)
            {
                float noise=(float)rng.NextDouble()*2-1;
                low+=0.105f*(noise-low); deep+=0.038f*(low-deep);
                float t=i/(float)samples.Length;
                samples[i]=storm ? Mathf.Clamp(3*deep,-1,1)*Mathf.Sin(Mathf.PI*t)*(1-t) :
                    (low+0.16f*noise)*Mathf.Clamp01(Mathf.Min(i,samples.Length-i)/64f);
            }
            var source=gameObject.AddComponent<AudioSource>();
            source.clip=AudioClip.Create(storm ? "Thunder" : "Rain",samples.Length,1,22050,false);
            source.clip.SetData(samples,0);
            source.loop=!storm; source.volume=0; source.playOnAwake=false;
            return source;
        }

        private void Update()
        {
            float dt=Time.deltaTime;
            daylight=Mathf.MoveTowards(daylight,Day ? 1 : 0,dt*0.45f);
            rain=Mathf.MoveTowards(rain,Mode==0 ? 0 : 1,dt);
            flash=Mathf.MoveTowards(flash,0,dt*0.68f);
            if (rain>0 && rainRenderer==null) CreateRain();
            if (rainRenderer!=null)
            {
                if (observer==null && Camera.main!=null) observer=Camera.main.transform;
                Vector3 p=observer!=null ? observer.position : Vector3.zero;
                bool inside=p.x>-9.1f && p.x<9.8f && p.z>-5.2f && p.z<4.9f;
                float volume=ComfortSettings.AmbienceVolume*(inside ? 0.23f : 1);
                Shader.SetGlobalVector("_PQRainOrigin",p);
                rainRenderer.enabled=rain>0;
                shower.volume=volume*rain*0.24f;
                if (rain>0 && !shower.isPlaying) shower.Play();
                if (rain<=0 && shower.isPlaying) shower.Stop();
                if (Mode!=2) { nextStrike=Time.time+5; thunderAt=0; }
                else if (Time.time>nextStrike)
                {
                    nextStrike=Time.time+Random.Range(17f,34f);
                    flash=0.17f; thunderAt=Time.time+1.45f;
                }
                if (thunderAt>0 && Time.time>=thunderAt)
                { thunderAt=0; thunder.volume=volume*0.68f; thunder.Play(); }
            }
            Shader.SetGlobalVector(Sky,new Vector4(daylight,rain,flash,Mode==2 ? 1 : 0));
        }

        private void OnDestroy()
        {
            if (shower!=null) Destroy(shower.clip);
            if (thunder!=null) Destroy(thunder.clip);
            if (drops!=null) Destroy(drops);
            if (material!=null) Destroy(material);
        }
    }
}
