Shader "PartyQuest/ComfortVignette"
{
    Properties { _Strength ("Strength", Range(0, 1)) = 0 }
    SubShader
    {
        Tags { "Queue"="Overlay" "RenderType"="Transparent" }
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            float _Strength;
            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                // Draw in clip space so the edge mask covers each eye's entire view.
                o.pos = float4(v.uv * 2.0 - 1.0, 0.0, 1.0);
                o.uv = v.uv;
                return o;
            }
            fixed4 frag(v2f i) : SV_Target
            {
                float edge = smoothstep(0.52, 1.0, length((i.uv - 0.5) * 2.0));
                return fixed4(0, 0, 0, edge * _Strength);
            }
            ENDCG
        }
    }
}
