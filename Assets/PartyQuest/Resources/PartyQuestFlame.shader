Shader "PartyQuest/Flame"
{
    SubShader
    {
        Tags { "Queue"="Transparent+20" "RenderType"="Transparent" }
        Pass
        {
            Cull Off ZWrite Off
            Blend SrcAlpha One
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            v2f vert(appdata v)
            {
                v2f o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.uv; return o;
            }
            float4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float y = i.uv.y;
                float wave = sin(y * 13 - _Time.y * 4.3) * 0.10
                    + sin(y * 21 + _Time.y * 3.1) * 0.045;
                float x = abs(i.uv.x * 2 - 1 + wave * y);
                float edge = 1 - smoothstep(0.12, 0.86, x + y * 0.48);
                float tongues = 0.72 + 0.28 * sin(i.uv.x * 30 + y * 9 - _Time.y * 5);
                float alpha = edge * tongues * smoothstep(0, 0.10, y) * (1 - smoothstep(0.62, 1, y));
                float3 color = lerp(float3(1, 0.18, 0.025), float3(1, 0.73, 0.22), edge * (1 - y));
                return float4(color, alpha * 0.65);
            }
            ENDCG
        }
    }
    Fallback Off
}
