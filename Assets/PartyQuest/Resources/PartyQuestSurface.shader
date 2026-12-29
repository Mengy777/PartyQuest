Shader "PartyQuest/Surface"
{
    Properties
    {
        _Color ("Color", Color) = (1, 1, 1, 1)
        _BaseMap ("Base color", 2D) = "white" {}
        _NormalMap ("Normal", 2D) = "white" {}
        _DetailNormalMap ("Skin detail normal", 2D) = "white" {}
        _IrisMap ("Iris", 2D) = "white" {}
        _HasDetailNormal ("Has skin detail", Float) = 0
        _HasIris ("Has iris", Float) = 0
        _HairSurface ("Hair surface", Float) = 0
        _IrisRadius ("Iris radius", Float) = 0.15
        _IrisInner ("Inner iris color", Vector) = (1,1,1,1)
        _IrisOuter ("Outer iris color", Vector) = (1,1,1,1)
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
        _MaskRemapMin ("Mask remap minimum", Vector) = (0,0,0,0)
        _MaskRemapMax ("Mask remap maximum", Vector) = (1,1,1,1)
        _CanReflect ("Reflective material", Float) = 0
        _ReflectionProbe ("Baked reflection", Cube) = "black" {}
        _HasReflectionProbe ("Has baked reflection", Float) = 0
        _TransparentSurface ("Transparent surface", Float) = 0
        _HasFloorContact ("Has floor contact shading", Float) = 0
        _BakedLightLimit ("Baked light soft limit", Float) = 0
        _BakedLightFloor ("Baked light minimum", Vector) = (0,0,0,0)
        _LaundryPlaster ("Laundry plaster", Float) = 0
        _FloorContactLower ("Lower floor contact", 2D) = "black" {}
        _FloorContactUpper ("Upper floor contact", 2D) = "black" {}
        _HasBakedLight ("Has baked light", Float) = 0
        _HasDirection ("Has direction", Float) = 0
        _NightOutside ("Night exterior", Float) = 0
        _InteriorShell ("Interior shell backing", Float) = 0
        _HasInteriorBacking ("Interior backing volume", Float) = 0
        _InteriorBacking ("Interior backing", 3D) = "white" {}
        _HasOutdoorLight ("Outdoor light field", Float) = 0
        _OutdoorLightLow ("Outdoor light at ground", 2D) = "black" {}
        _OutdoorLightMiddle ("Outdoor light at middle height", 2D) = "black" {}
        _OutdoorLightHigh ("Outdoor light at upper height", 2D) = "black" {}
        _FloorPattern ("Floor pattern", Float) = 0
        _HasLocalLights ("Has local lights", Float) = 0
        _LocalAmbient ("Local ambient", Vector) = (0.1,0.1,0.1,1)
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

            sampler2D _BaseMap, _NormalMap, _DetailNormalMap, _IrisMap, _MaskMap, _EmissionMap, _BakedLight, _BakedDirection;
            float _HasDetailNormal, _HasIris, _IrisRadius, _HairSurface;
            float4 _IrisInner, _IrisOuter;
            sampler2D _OutdoorLightLow, _OutdoorLightMiddle, _OutdoorLightHigh;
            sampler3D _InteriorBacking;
            samplerCUBE _ReflectionProbe;
            sampler2D _FloorContactLower, _FloorContactUpper;
            float4 _Color, _BaseST, _NormalST, _MaskST, _EmissionST, _EmissionColor, _BakedLightFloor;
            float _LaundryPlaster;
            float _NormalScale, _Metallic, _Smoothness, _Cutoff;
            float _HasNormal, _HasMask, _HasBakedLight, _HasDirection, _FloorPattern, _HasEmissionMap, _NightOutside;
            float _SurfaceExposure, _InteriorShell, _HasOutdoorLight, _HasInteriorBacking;
            float _HasReflectionProbe, _TransparentSurface, _HasFloorContact, _CanReflect, _BakedLightLimit;
            float4 _SurfaceTint, _MaskRemapMin, _MaskRemapMax;
            float _HasLocalLights;
            float4 _LocalAmbient, _LocalLightPositions[4], _LocalLightColors[4];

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
                if (_HasIris > 0.5)
                {
                    float2 irisUV = (i.uv.xy - 0.5) / max(_IrisRadius, 0.05);
                    float radius = length(irisUV);
                    float3 iris = tex2D(_IrisMap, irisUV * 0.5 + 0.5).rgb;
                    iris *= lerp(_IrisInner.rgb, _IrisOuter.rgb, saturate(radius));
                    iris *= 1 - 0.45 * smoothstep(0.82, 1.0, radius);
                    baseColor.rgb = lerp(baseColor.rgb, iris, 1 - smoothstep(0.96, 1.02, radius));
                }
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
                if (_HasDetailNormal > 0.5)
                {
                    float3 tangent = normalize(i.worldTangent.xyz);
                    float3 bitangent = normalize(cross(n, tangent)) * i.worldTangent.w;
                    float3 detail = tex2D(_DetailNormalMap, i.uv.xy * 8).xyz * 2 - 1;
                    n = normalize(n * max(detail.z, 0.1) + (tangent * detail.x + bitangent * detail.y) * 0.18);
                }
                if (face < 0) n = -n;
                // The exterior shell is the only surface behind several upper-storey
                // wall seams. Shade its inner face as a matte interior backing.
                if (_InteriorShell > 0.5 && face < 0)
                {
                    float ceiling = smoothstep(0.55, 0.85, abs(n.y));
                    // Sample toward the room and away from the floor/ceiling seams.
                    float3 wallSample = i.worldPosition + n * 0.35;
                    wallSample.y = wallSample.y > 3.4 ? clamp(wallSample.y, 3.75, 6.15) : clamp(wallSample.y, 0.55, 2.95);
                    float3 volume = (wallSample - float3(-10.5, -0.25, -7.5)) / float3(21, 7.5, 15);
                    if (_HasInteriorBacking > 0.5 && ceiling < 0.1 &&
                        all(volume >= 0) && all(volume <= 1))
                    {
                        float3 dims = float3(85, 31, 61);
                        float direction = abs(n.x) > abs(n.z) ? (n.x > 0 ? 0 : 1) : (n.z > 0 ? 2 : 3);
                        float3 uvw = (volume * (dims - 1) + 0.5) / dims;
                        uvw.z = (uvw.z + direction) * 0.25;
                        float3 backing = tex3D(_InteriorBacking, uvw).rgb;
                        return float4(filmic(backing * backing * 4), 1);
                    }
                    float3 plaster = lerp(float3(0.58, 0.52, 0.44), float3(0.72, 0.67, 0.59), ceiling);
                    return float4(filmic(plaster * float3(0.68, 0.62, 0.55) * 0.24 * 0.48), 1);
                }
                float metallic = _Metallic;
                float smoothness = _Smoothness;
                float ao = 1;
                if (_HasMask > 0.5)
                {
                    float4 mask = lerp(_MaskRemapMin, _MaskRemapMax,
                        tex2D(_MaskMap, uvTransform(i.uv.xy, _MaskST)));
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
                lighting = max(lighting, max(float3(0.06, 0.065, 0.075), _BakedLightFloor.rgb));
                // Painted walls should retain their color in very bright lightmap
                // texels. Roll off the peak before the final exposure transform.
                if (_BakedLightLimit > 0)
                {
                    float peak = max(lighting.r, max(lighting.g, lighting.b));
                    lighting /= 1 + max(peak - _BakedLightLimit, 0) / _BakedLightLimit;
                }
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
                bool useReflection = _HasReflectionProbe > 0.5 && _CanReflect > 0.5;
                diffuse *= 1 - saturate(metallic) * (useReflection ? 1.0 : 0.35);
                diffuse += spec * lerp(float3(0.004, 0.004, 0.004), baseColor.rgb * 0.025, saturate(metallic));
                float3 emission = _EmissionColor.rgb;
                if (_HasEmissionMap > 0.5)
                    emission *= tex2D(_EmissionMap, uvTransform(i.uv.xy, _EmissionST)).rgb;
                emission = 1 - exp(-max(emission, 0) * 0.01);
                // The inner faces of the house shell retain the room lighting.
                float nightOutside = _NightOutside * (1 - step(0.5, _InteriorShell) * (face < 0 ? 1 : 0));
                float3 nightTint = lerp(float3(1, 1, 1), float3(0.62, 0.73, 1.0), nightOutside);
                float3 lit = diffuse * lerp(0.24, 0.012, nightOutside)
                    * _SurfaceExposure * _SurfaceTint.rgb * nightTint + emission;
                if (_HairSurface > 0.5)
                {
                    float3 strand = normalize(cross(n, i.worldTangent.xyz)) * i.worldTangent.w;
                    float sheen = pow(saturate(1 - abs(dot(strand, halfDir))), 24);
                    lit += baseColor.rgb * sheen * 0.09;
                }
                if (_HasIris > 0.5) lit += spec * 0.10;
                if (_LaundryPlaster > 0.5)
                {
                    float3 p = i.worldPosition;
                    float area = (1 - smoothstep(0.06, 0.16, abs(p.x - 3.94)))
                        * smoothstep(-4.1, -3.9, p.z) * (1 - smoothstep(-2.4, -2.2, p.z))
                        * smoothstep(3.1, 3.3, p.y);
                    float textureDetail = 0.9 + 0.1 * saturate(baseColor.b);
                    lit = lerp(lit, float3(0.10, 0.065, 0.038) * textureDetail, area);
                }
                if (_HasFloorContact > 0.5)
                {
                    float2 uv = (i.worldPosition.xz - float2(-10, -7)) / float2(20, 13);
                    float inside = step(0, uv.x) * step(uv.x, 1) * step(0, uv.y) * step(uv.y, 1);
                    float level = i.worldPosition.y > 2 ? 3.157 : 0.22;
                    if (i.worldPosition.y < 2 && i.worldPosition.x < -1.53 && i.worldPosition.z > -1.65)
                        level = 0.05;
                    float contact = i.worldPosition.y > 2 ? tex2D(_FloorContactUpper, uv).r : tex2D(_FloorContactLower, uv).r;
                    float floorWeight = (1 - smoothstep(0.08, 0.30, abs(i.worldPosition.y - level)))
                        * smoothstep(0.5, 0.9, n.y);
                    lit *= 1 - contact * inside * floorWeight * 0.38;
                }
                if (_HasOutdoorLight > 0.5)
                {
                    float2 uv = (i.worldPosition.xz - float2(-20, -25)) / 40;
                    float inField = step(0, uv.x) * step(uv.x, 1) * step(0, uv.y) * step(uv.y, 1);
                    float3 field;
                    if (i.worldPosition.y < 1.5)
                        field = lerp(tex2D(_OutdoorLightLow, uv).rgb, tex2D(_OutdoorLightMiddle, uv).rgb,
                            saturate((i.worldPosition.y - 0.15) / 1.35));
                    else
                        field = lerp(tex2D(_OutdoorLightMiddle, uv).rgb, tex2D(_OutdoorLightHigh, uv).rgb,
                            saturate((i.worldPosition.y - 1.5) / 2));
                    // Keep the outdoor field from bleeding through the ground under the house.
                    float house = smoothstep(-9.1, -8.8, i.worldPosition.x) * (1 - smoothstep(9.5, 9.8, i.worldPosition.x))
                        * smoothstep(-5.2, -4.9, i.worldPosition.z) * (1 - smoothstep(4.6, 4.9, i.worldPosition.z));
                    float ground = (1 - smoothstep(0.1, 0.4, i.worldPosition.y)) * saturate(n.y);
                    lit += baseColor.rgb * field * inField * (1 - house * ground) * _SurfaceExposure * nightOutside
                        * (0.35 + 0.65 * saturate(n.y)) * 0.08;
                }
                if (_HasLocalLights > 0.5 && _HasBakedLight < 0.5)
                {
                    // Source fixture positions provide spatial lighting for moving
                    // characters and props. GGX highlights follow surface roughness.
                    float3 localDiffuse = _LocalAmbient.rgb;
                    float3 localSpecular = 0;
                    float rough = max(0.12, 1 - saturate(smoothness));
                    float a2 = rough * rough * rough * rough;
                    float nv = max(0.05, saturate(dot(n, view)));
                    for (int k = 0; k < 4; k++)
                    {
                        float3 delta = _LocalLightPositions[k].xyz - i.worldPosition;
                        float d2 = max(dot(delta, delta), 0.01);
                        float radius = max(_LocalLightPositions[k].w, 0.01);
                        float attenuation = (1 - smoothstep(0.65, 1, sqrt(d2) / radius)) / (d2 + 1);
                        float3 energy = _LocalLightColors[k].rgb * attenuation;
                        float3 l = delta * rsqrt(d2);
                        float nl = saturate(dot(n, l));
                        float3 h = normalize(l + view);
                        float nh = saturate(dot(n, h));
                        float vh = saturate(dot(view, h));
                        float denom = nh * nh * (a2 - 1) + 1;
                        float distribution = a2 / max(3.14159 * denom * denom, 0.0001);
                        float visibility = 1 / max(4 * (nl * (1 - rough) + rough) *
                            (nv * (1 - rough) + rough), 0.1);
                        float3 f0 = lerp(float3(0.04,0.04,0.04), saturate(baseColor.rgb), saturate(metallic));
                        float3 fresnel = f0 + (1 - f0) * pow(1 - vh, 5);
                        localDiffuse += energy * nl;
                        localSpecular += energy * nl * distribution * visibility * fresnel;
                    }
                    lit = (baseColor.rgb * localDiffuse * (1 - saturate(metallic)) *
                        lerp(1, ao, 0.5) + localSpecular) * _SurfaceExposure + emission;
                }
                float3 result = filmic(lit);
                if (useReflection)
                {
                    float facing = saturate(dot(n, view));
                    float3 f0 = lerp(float3(0.04, 0.04, 0.04), saturate(baseColor.rgb), saturate(metallic));
                    float3 fresnel = f0 + (1 - f0) * pow(1 - facing, 5);
                    float3 reflected = texCUBElod(_ReflectionProbe,
                        float4(reflect(-view, n), (1 - saturate(smoothness)) * 6)).rgb;
                    reflected *= lerp(1, 0.16, nightOutside);
                    float3 weight = fresnel * lerp(0.25, 1, saturate(smoothness));
                    // Keep the diffuse texture visible on opaque dielectrics at
                    // grazing angles when sampling the low-resolution probes.
                    if (_TransparentSurface < 0.5)
                        weight = min(weight, lerp(0.2, 1.0, saturate(metallic)));
                    result = lerp(result, reflected, saturate(weight));
                    if (_TransparentSurface > 0.5)
                        baseColor.a = max(baseColor.a, max(weight.r, max(weight.g, weight.b)) * 0.8);
                }
                return float4(result, baseColor.a);
            }
            ENDCG
        }
    }
    Fallback Off
}
