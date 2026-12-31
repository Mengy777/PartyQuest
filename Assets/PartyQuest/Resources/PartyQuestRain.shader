Shader "PartyQuest/Rain"
{
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        ZWrite Off Cull Off Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            float4 _PQSky, _PQRainOrigin;
            struct Input { float4 vertex:POSITION; uint id:SV_VertexID; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Output { float4 pos:SV_POSITION; float alpha:TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            Output vert(Input v)
            {
                Output o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 p=v.vertex.xyz;
                p.xz+=20*floor((_PQRainOrigin.xz-p.xz)/20+0.5);
                p.y=10*frac((p.y-_Time.y*7.2)*0.1);
                p.x-=p.y*0.12;
                float outside=max(max(-9.3-p.x,p.x-10),max(-5.5-p.z,p.z-5.2));
                o.alpha=saturate(outside*3)*_PQSky.y*0.23*(1-smoothstep(6,10,length(p.xz-_PQRainOrigin.xz)));
                p+=float3(-0.015,0.125,0)*(v.id%2);
                o.pos=UnityWorldToClipPos(p);
                return o;
            }
            float4 frag(Output i):SV_Target { return float4(0.64,0.78,0.91,i.alpha); }
            ENDCG
        }
    }
}
