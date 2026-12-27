Shader "PartyQuest/Surface"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _FloorPattern ("Floor pattern", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Cull Off
            ZWrite On
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            fixed4 _Color;
            float _FloorPattern;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct v2f
            {
                float4 position : SV_POSITION;
                float3 worldPosition : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.position = UnityObjectToClipPos(v.vertex);
                o.worldPosition = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                return o;
            }
            float nearbyLight(float2 p, float2 center, float height)
            {
                float2 d = p - center;
                return saturate(1.0 - (dot(d, d) + height * height) / 25.0);
            }
            fixed4 frag(v2f i) : SV_Target
            {
                float3 n = normalize(i.worldNormal);
                float directional = abs(dot(n, normalize(float3(-0.3, 0.85, -0.4))));
                float height = min(abs(i.worldPosition.y - 2.7), abs(i.worldPosition.y - 5.9));
                float2 p = i.worldPosition.xz;
                float localLight = max(max(nearbyLight(p, float2(-5, 2), height),
                                           nearbyLight(p, float2(0, 2), height)),
                                       max(nearbyLight(p, float2(5.5, 2), height),
                                           nearbyLight(p, float2(1, -3), height)));
                float3 lighting = float3(0.62, 0.66, 0.72) +
                    directional * float3(0.25, 0.23, 0.19) + localLight * float3(0.18, 0.13, 0.08);
                float pattern = 1.0;
                if (_FloorPattern > 0.5)
                {
                    float row = floor(p.y * 3.5);
                    float2 cell = frac(float2(p.x * 0.8 + fmod(row, 2.0) * 0.5, p.y * 3.5));
                    float edge = min(min(cell.x, 1.0 - cell.x), min(cell.y, 1.0 - cell.y));
                    pattern = lerp(0.88, 1.0, smoothstep(0.0, 0.035, edge));
                }
                return fixed4(_Color.rgb * lighting * pattern, 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
