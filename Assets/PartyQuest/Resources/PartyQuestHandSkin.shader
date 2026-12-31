Shader "PartyQuest/HandSkin"
{
    Properties
    {
        _Color ("Color", Color) = (0.6,0.35,0.25,1)
        _Part ("0 palm, 1 finger, 2 nail", Float) = 0
        _Side ("Hand side", Float) = 1
        _HasLocalLights ("Has local lights", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            Cull Off
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            #include "PartyQuestLighting.cginc"
            float4 _Color;
            float _Part, _Side, _HasLocalLights;
            float4 _LocalLightPositions[4], _LocalLightColors[4];
            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 world : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float3 local : TEXCOORD2;
                float2 uv : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.world = mul(unity_ObjectToWorld,v.vertex).xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.local = v.vertex.xyz;
                o.uv = v.uv;
                return o;
            }
            float hash21(float2 p)
            {
                return frac(sin(dot(p,float2(127.1,311.7))) * 43758.5453);
            }
            float valueNoise(float2 p)
            {
                float2 i=floor(p), f=frac(p);
                f=f*f*(3-2*f);
                return lerp(lerp(hash21(i),hash21(i+float2(1,0)),f.x),
                    lerp(hash21(i+float2(0,1)),hash21(i+1),f.x),f.y);
            }
            float creaseLine(float x, float width)
            {
                float q=x/width;
                return exp(-q*q);
            }
            float4 frag(v2f i, float face : VFACE) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 n=normalize(i.normal);
                if (face<0) n=-n;
                float3 l=normalize(float3(-0.45,0.8,-0.45));
                float3 v=normalize(_WorldSpaceCameraPos-i.world);
                float3 h=normalize(l+v);
                float crease=0, palm=0, detail=0, blush=0;
                if (_Part < 0.5)
                {
                    palm=saturate(i.uv.x*(-_Side));
                    float y=i.local.y, z=i.local.z;
                    float range=smoothstep(-0.065,-0.045,z)*(1-smoothstep(0.025,0.045,z));
                    float back=saturate(i.local.x*_Side/0.012);
                    float spread=lerp(0.42,1.0,saturate((z+0.08)/0.115));
                    float tendons=creaseLine(y-0.027*spread,0.0045)+creaseLine(y-0.009*spread,0.0045)
                        +creaseLine(y+0.011*spread,0.0045)+creaseLine(y+0.029*spread,0.0045);
                    detail=back*tendons*smoothstep(-0.08,-0.04,z)*(1-smoothstep(0.02,0.05,z));
                    blush=back*creaseLine(z-0.025,0.018);
                    crease=(creaseLine(z+0.011-0.36*y-2.0*y*y,0.0010)
                        +0.75*creaseLine(z-0.012+0.28*y,0.0009)
                        +0.65*creaseLine(y-0.018+0.18*z,0.0010))*palm*range;
                }
                else if (_Part < 1.5)
                {
                    palm=saturate(-i.uv.x);
                    float t=i.uv.y;
                    float back=saturate(i.uv.x);
                    float shift=0.012*(1-abs(i.uv.x));
                    crease=palm*(creaseLine(t-0.43,0.020)+0.65*creaseLine(t-0.75,0.018)
                        +0.35*creaseLine(t-0.465,0.013));
                    crease+=back*(0.5*creaseLine(t-0.43-shift,0.017)
                        +0.35*creaseLine(t-0.465-shift,0.012)+0.38*creaseLine(t-0.75-shift,0.014));
                    blush=creaseLine(t-0.43,0.12)*0.65+creaseLine(t-0.90,0.10)*0.7;
                }
                float grain=0;
                if (_Part < 1.5)
                {
                    grain=(valueNoise(i.local.yz*1250+i.local.xx*470)-0.5)*0.035
                        +(valueNoise(i.local.yz*95+i.local.xx*41)-0.5)*0.06;
                }
                float3 base=_Color.rgb;
                base *= 1 + grain - 0.22*crease + 0.055*detail;
                base *= lerp(float3(1,1,1),float3(1.035,0.96,0.94),saturate(blush)*0.65);
                base *= lerp(float3(1,1,1),float3(1.05,0.94,0.91),palm*0.55);
                float diffuse=0.30+0.60*saturate(dot(n,l)*0.72+0.28)
                    +0.12*saturate(dot(n,normalize(float3(0.5,0.1,0.7))));
                float spec=pow(saturate(dot(n,h)),_Part>1.5?38:22)
                    *(_Part>1.5?0.18:0.055);
                float rim=pow(1-saturate(dot(n,v)),3)*0.025;
                float3 lit = base*diffuse+spec+rim;
                if (_HasLocalLights > 0.5)
                {
                    float3 local = PQLocalLight(i.world, n, v, base, 0, 0.55, 1,
                        _LocalLightPositions, _LocalLightColors);
                    lit = lerp(base * PQNightLight(n), local, PQInteriorWeight(i.world));
                }
                return float4(PQLimitHighlights((lit + base * PQFireGlow(i.world, n)) * PQRoomExposure(i.world)),1);
            }
            ENDCG
        }
    }
    Fallback Off
}
