Shader "PartyQuest/Water"
{
    Properties
    {
        _WaveNormal ("Wave normal", 2D) = "bump" {}
        _WaterColor ("Water color", Vector) = (0,0.9,0.86,1)
        _OutdoorLightLow ("Outdoor light at ground", 2D) = "black" {}
        _OutdoorLightMiddle ("Outdoor light at middle height", 2D) = "black" {}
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
            sampler2D _WaveNormal, _OutdoorLightLow, _OutdoorLightMiddle;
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
                float2 uv = (p - float2(-20, -25)) / 40;
                float3 light = lerp(tex2D(_OutdoorLightLow, uv).rgb, tex2D(_OutdoorLightMiddle, uv).rgb, 0.65);
                float3 color = _WaterColor.rgb * float3(0.055, 0.12, 0.15) + light * _WaterColor.rgb * 0.13;
                if (_HasReflectionProbe > 0.5)
                    color = lerp(color, texCUBElod(_ReflectionProbe, float4(reflect(-view, n), 1)).rgb, fresnel);
                return float4(color, lerp(0.52, 0.94, fresnel));
            }
            ENDCG
        }
    }
    Fallback Off
}
