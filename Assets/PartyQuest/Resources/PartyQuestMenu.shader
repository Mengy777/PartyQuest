Shader "PartyQuest/Menu"
{
    Properties
    {
        _MainTex ("Font atlas", 2D) = "white" {}
        _Color ("Color", Color) = (1,1,1,1)
        _UseAtlas ("Use font atlas", Float) = 0
        _ZWrite ("Depth write", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" }
        Pass
        {
            Cull Off
            ZTest Always
            ZWrite [_ZWrite]
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            sampler2D _MainTex;
            fixed4 _Color;
            float _UseAtlas;
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = _Color * (_UseAtlas > 0.5 ? v.color : fixed4(1,1,1,1));
                return o;
            }
            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 color = i.color;
                if (_UseAtlas > 0.5) color.a *= tex2D(_MainTex, i.uv).a;
                return color;
            }
            ENDCG
        }
    }
    Fallback Off
}
