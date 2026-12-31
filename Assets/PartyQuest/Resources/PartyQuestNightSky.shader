Shader "PartyQuest/NightSky"
{
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off
        ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            float4 _PQSky;
            struct appdata { float4 vertex : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.dir = v.vertex.xyz;
                return o;
            }
            float hash21(float2 p)
            {
                p = frac(p * float2(0.1031, 0.11369));
                p += dot(p, p.yx + 19.19);
                return frac((p.x + p.y) * p.x);
            }
            float4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 d = normalize(i.dir);
                float3 sky = lerp(float3(0.0025, 0.0045, 0.010), float3(0.0004, 0.0010, 0.003),
                                  smoothstep(0.0, 0.8, abs(d.y)));
                float2 uv = float2(atan2(d.z, d.x) * 0.15915494 + 0.5, asin(clamp(d.y, -1, 1)) * 0.31830989 + 0.5);
                float2 grid = uv * float2(900, 450);
                float h = hash21(floor(grid));
                float2 offset = frac(float2(h * 73.13, h * 139.71)) * 0.6 - 0.3;
                float dist = length(frac(grid) - 0.5 - offset);
                float aa = clamp(fwidth(dist), 0.015, 0.5);
                float star = (1 - smoothstep(0.07 - aa, 0.07 + aa, dist)) *
                             min(1, 0.0049 / (aa * aa)) * step(0.994, h) * smoothstep(0.02, 0.18, d.y);
                sky += star * float3(0.65, 0.77, 1.0);
                float3 moonDir = normalize(float3(-0.5, 0.38, 0.77));
                float moonDistance = length(d - moonDir);
                sky += pow(saturate(dot(d, moonDir)), 350) * float3(0.008, 0.012, 0.02);
                sky += (1 - smoothstep(0.024, 0.026, moonDistance)) * float3(0.75, 0.82, 0.95);
                float3 day = lerp(float3(0.65,0.8,0.95),float3(0.09,0.32,0.68),saturate(d.y));
                sky = lerp(sky, day, _PQSky.x);
                sky = lerp(sky, lerp(float3(0.014,0.018,0.029),float3(0.24,0.31,0.4),_PQSky.x), _PQSky.y*0.88);
                return float4(sky + _PQSky.z, 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
