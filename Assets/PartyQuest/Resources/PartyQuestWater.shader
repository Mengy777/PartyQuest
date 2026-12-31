Shader "PartyQuest/Water"
{
    Properties
    {
        _WaveNormal ("Wave normal", 2D) = "bump" {}
        _WaterColor ("Water color", Vector) = (0,0.9,0.86,1)
        _ReflectionProbe ("Baked reflection", Cube) = "black" {}
        _HasReflectionProbe ("Has reflection", Float) = 0
        _CanReflect ("Reflective surface", Float) = 1
    }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" }
        Pass
        {
            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "PartyQuestLighting.cginc"
            sampler2D _WaveNormal;
            samplerCUBE _ReflectionProbe;
            float4 _WaterColor;
            float _HasReflectionProbe;
            struct appdata { float4 vertex : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float3 world : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }
            float4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float2 p = i.world.xz;
                float2 a = tex2D(_WaveNormal, p * 0.48 + _Time.y * float2(0.018, 0.012)).xy * 2 - 1;
                float2 b = tex2D(_WaveNormal, p.yx * 0.79 - _Time.y * float2(0.014, 0.021)).xy * 2 - 1;
                float3 n = normalize(float3((a.x + b.y) * 0.22, 1, (a.y + b.x) * 0.22));
                float3 view = normalize(_WorldSpaceCameraPos - i.world);
                float fresnel = 0.035 + 0.965 * pow(1 - saturate(dot(n, view)), 5);
                float3 color = PQFilmic(_WaterColor.rgb * PQNightLight(n) * 0.65);
                if (_HasReflectionProbe > 0.5)
                {
                    float3 reflected = texCUBElod(_ReflectionProbe, float4(reflect(-view, n), 1)).rgb * 0.16;
                    color = lerp(color, min(reflected, 0.5), fresnel);
                }
                float caustic = pow(saturate(1 - abs(a.x + b.y) * 2.8), 5);
                color += float3(0.025, 0.12, 0.13) * caustic;
                float glint = pow(saturate(dot(reflect(-normalize(float3(0.3, 1, 0.4)), n), view)), 64);
                color += float3(0.10, 0.22, 0.25) * glint;
                return float4(color, lerp(0.52, 0.94, fresnel));
            }
            ENDCG
        }
    }
    Fallback Off
}
