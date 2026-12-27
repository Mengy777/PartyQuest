Shader "PartyQuest/Surface"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _BaseMap ("Base color", 2D) = "white" {}
        _NormalMap ("Normal", 2D) = "white" {}
        _MaskMap ("Material mask", 2D) = "white" {}
        _EmissionMap ("Emission map", 2D) = "white" {}
        _BakedLight ("Baked light", 2D) = "white" {}
        _BakedDirection ("Baked direction", 2D) = "white" {}
        _BaseST ("Base transform", Vector) = (1,1,0,0)
        _NormalST ("Normal transform", Vector) = (1,1,0,0)
        _MaskST ("Mask transform", Vector) = (1,1,0,0)
        _EmissionST ("Emission transform", Vector) = (1,1,0,0)
        _EmissionColor ("Emission color", Vector) = (0,0,0,0)
        _HasEmissionMap ("Has emission map", Float) = 0
        _NormalScale ("Normal scale", Float) = 1
        _Metallic ("Metallic", Float) = 0
        _Smoothness ("Smoothness", Float) = 0.5
        _Cutoff ("Cutoff", Float) = 0
        _HasNormal ("Has normal", Float) = 0
        _HasMask ("Has mask", Float) = 0
        _HasBakedLight ("Has baked light", Float) = 0
        _HasDirection ("Has direction", Float) = 0
        _NightOutside ("Night exterior", Float) = 0
        _FloorPattern ("Floor pattern", Float) = 0
        _SurfaceExposure ("Surface exposure", Float) = 1
        _SurfaceTint ("Surface tint", Vector) = (1,1,1,1)
        [HideInInspector] _SrcBlend ("Source blend", Float) = 1
        [HideInInspector] _DstBlend ("Destination blend", Float) = 0
        [HideInInspector] _ZWrite ("Depth write", Float) = 1
        [HideInInspector] _Cull ("Cull mode", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Cull [_Cull]
            ZWrite [_ZWrite]
            Blend [_SrcBlend] [_DstBlend]
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            sampler2D _BaseMap, _NormalMap, _MaskMap, _EmissionMap, _BakedLight, _BakedDirection;
            float4 _Color, _BaseST, _NormalST, _MaskST, _EmissionST, _EmissionColor;
            float _NormalScale, _Metallic, _Smoothness, _Cutoff;
            float _HasNormal, _HasMask, _HasBakedLight, _HasDirection, _FloorPattern, _HasEmissionMap, _NightOutside;
            float _SurfaceExposure;
            float4 _SurfaceTint;

            float3 filmic(float3 x)
            {
                x = max(x, 0);
                return saturate((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14));
            }

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 tangent : TANGENT;
                float2 uv : TEXCOORD0;
                float2 uv2 : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct v2f
            {
                float4 position : SV_POSITION;
                float3 worldPosition : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                float4 worldTangent : TEXCOORD2;
                float4 uv : TEXCOORD3;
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
                o.worldTangent = float4(UnityObjectToWorldDir(v.tangent.xyz), v.tangent.w * unity_WorldTransformParams.w);
                o.uv = float4(v.uv, v.uv2);
                return o;
            }
            float2 uvTransform(float2 uv, float4 st) { return uv * st.xy + st.zw; }
            float4 frag(v2f i, float face : VFACE) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float4 baseColor = tex2D(_BaseMap, uvTransform(i.uv.xy, _BaseST)) * _Color;
                if (_Cutoff > 0) clip(baseColor.a - _Cutoff);
                float3 n = normalize(i.worldNormal);
                if (_HasNormal > 0.5)
                {
                    float3 tangent = normalize(i.worldTangent.xyz);
                    float3 bitangent = normalize(cross(n, tangent)) * i.worldTangent.w;
                    float3 mapped = tex2D(_NormalMap, uvTransform(i.uv.xy, _NormalST)).xyz * 2 - 1;
                    mapped.xy *= _NormalScale;
                    n = normalize(tangent * mapped.x + bitangent * mapped.y + n * mapped.z);
                }
                if (face < 0) n = -n;
                float metallic = _Metallic;
                float smoothness = _Smoothness;
                float ao = 1;
                if (_HasMask > 0.5)
                {
                    float4 mask = tex2D(_MaskMap, uvTransform(i.uv.xy, _MaskST));
                    metallic = mask.r;
                    ao = mask.g;
                    smoothness = mask.a;
                }
                float3 lighting;
                if (_HasBakedLight > 0.5)
                {
                    lighting = tex2D(_BakedLight, i.uv.zw).rgb * 0.318309886;
                    if (_HasDirection > 0.5)
                    {
                        float4 dir = tex2D(_BakedDirection, i.uv.zw);
                        lighting *= (dot(n, dir.xyz - 0.5) + 0.5) / max(dir.w, 0.0001);
                    }
                }
                else
                {
                    float d = abs(dot(n, normalize(float3(-0.3, 0.85, -0.4))));
                    lighting = float3(0.58, 0.54, 0.48) + d * float3(0.32, 0.29, 0.25);
                }
                lighting = max(lighting, float3(0.06, 0.065, 0.075));
                float luminance = dot(lighting, float3(0.2126, 0.7152, 0.0722));
                lighting = lerp(luminance.xxx, lighting, 0.78);
                float pattern = 1;
                if (_FloorPattern > 0.5)
                {
                    float2 p = i.worldPosition.xz;
                    float row = floor(p.y * 3.5);
                    float2 cell = frac(float2(p.x * 0.8 + fmod(row, 2.0) * 0.5, p.y * 3.5));
                    float edge = min(min(cell.x, 1.0 - cell.x), min(cell.y, 1.0 - cell.y));
                    pattern = lerp(0.88, 1.0, smoothstep(0.0, 0.035, edge));
                }
                float3 view = normalize(_WorldSpaceCameraPos - i.worldPosition);
                float3 halfDir = normalize(view + normalize(float3(-0.3, 0.85, -0.4)));
                float spec = pow(saturate(dot(n, halfDir)), lerp(8.0, 128.0, saturate(smoothness)));
                float3 diffuse = baseColor.rgb * max(lighting, 0) * lerp(1, ao, 0.5) * pattern;
                diffuse *= 1 - saturate(metallic) * 0.35;
                diffuse += spec * lerp(float3(0.012, 0.012, 0.012), baseColor.rgb * 0.08, saturate(metallic));
                float3 emission = _EmissionColor.rgb;
                if (_HasEmissionMap > 0.5)
                    emission *= tex2D(_EmissionMap, uvTransform(i.uv.xy, _EmissionST)).rgb;
                emission = 1 - exp(-max(emission, 0) * 0.01);
                float3 nightTint = lerp(float3(1, 1, 1), float3(0.68, 0.78, 1.0), _NightOutside);
                float3 lit = diffuse * lerp(0.24, 0.20, _NightOutside)
                    * _SurfaceExposure * _SurfaceTint.rgb * nightTint + emission;
                return float4(filmic(lit), baseColor.a);
            }
            ENDCG
        }
    }
    Fallback Off
}
