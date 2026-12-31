#ifndef PARTYQUEST_LIGHTING_INCLUDED
#define PARTYQUEST_LIGHTING_INCLUDED

float4 _PQSky;
float _PQLite;
float3 PQNightLight(float3 normal)
{
    float moon = dot(normal, normalize(float3(-0.5, 0.38, 0.77)));
    float direction = 0.88 + 0.10 * normal.y + 0.06 * moon;
    float3 sky = lerp(float3(0.19,0.23,0.33), float3(1.15,1.08,0.97), _PQSky.x);
    return sky * direction * (1 - _PQSky.y * 0.27) + _PQSky.z;
}

// Blend moving surfaces at the house boundary in world space.
float PQInteriorWeight(float3 p)
{
    float edge = min(min(p.x + 9.1, 9.8 - p.x), min(p.z + 5.2, 4.9 - p.z));
    edge = min(edge, min(p.y + 0.5, 6.5 - p.y));
    return smoothstep(-0.55, 0.55, edge);
}

sampler3D _PQZones;
float _PQZonesActive;

float PQRoomExposure(float3 p)
{
    if (_PQZonesActive < 0.5) return 1;
    float3 uv = (p - float3(-10.5, -0.25, -7.5)) / float3(21, 7.5, 15);
    float inside = PQInteriorWeight(p);
    return lerp(1, tex3D(_PQZones, saturate(uv)).r, inside);
}

// Local fire illumination is bounded in world space and shared by moving surfaces.
float3 PQFireGlow(float3 p, float3 n)
{
    float3 a = float3(-7.42, 0.75, -3.89) - p;
    float3 b = float3(-8.39, 0.48, -11.79) - p;
    float da = dot(a, a), db = dot(b, b);
    if (da > 14.44 && db > 9) return 0;
    float wa = (1 - smoothstep(0.3, 3.8, sqrt(da))) / (1 + da * 2);
    float wb = (1 - smoothstep(0.3, 3.0, sqrt(db))) / (1 + db * 2);
    float flicker = 0.94 + 0.035 * sin(_Time.y * 5.1) + 0.025 * sin(_Time.y * 8.3);
    float facingA = 0.42 + 0.58 * saturate(dot(n, a * rsqrt(max(da, 0.0001))));
    float facingB = 0.42 + 0.58 * saturate(dot(n, b * rsqrt(max(db, 0.0001))));
    return float3(1, 0.33, 0.085) * (wa * facingA + wb * facingB * 0.75) * flicker;
}

// View-dependent fire highlights on polished moving and static surfaces.
float3 PQFireSpecular(float3 p, float3 n, float3 view, float smoothness)
{
    float3 delta = float3(-7.42, 0.75, -3.89) - p;
    float d2 = dot(delta, delta);
    if (d2 > 9 || smoothness < 0.35) return 0;
    float3 light = delta * rsqrt(max(d2, 0.0001));
    float3 halfDir = normalize(light + view + float3(0.00001, 0, 0));
    float spec = pow(saturate(dot(n, halfDir)), lerp(8, 100, smoothness));
    float falloff = (1 - smoothstep(0.2, 3, sqrt(d2))) / (1 + d2 * 2);
    return float3(1, 0.31, 0.07) * spec * falloff * smoothness * 0.22;
}

// The water's colored reflection is confined to the edge of the outdoor tub.
float3 PQWaterGlow(float3 p, float3 n)
{
    float3 delta = p - float3(1.8, 1.04, -16.9);
    float edge = max(abs(delta.x) / 2.0, abs(delta.z) / 2.0);
    if (edge > 2.0 || abs(delta.y) > 1.7) return 0;
    float falloff = (1 - smoothstep(0.85, 2.0, edge)) * (1 - smoothstep(0.2, 1.7, abs(delta.y)));
    float ripple = 0.83 + 0.10 * sin(p.x * 9 + p.z * 6 + _Time.y * 1.7)
        + 0.07 * sin(p.z * 13 - p.x * 4 - _Time.y * 1.3);
    return float3(0.025, 0.105, 0.13) * falloff * ripple * (0.55 + 0.45 * saturate(n.y));
}

float3 PQLimitHighlights(float3 color)
{
    float peak = max(color.r, max(color.g, color.b));
    return color / (1 + max(peak - 0.75, 0) / 0.75);
}

float3 PQFilmic(float3 x)
{
    x = max(x, 0);
    return saturate((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14));
}

// Source lights are expressed in HDRP units. Limit their contribution before
// evaluating the BRDF so nearby fixtures cannot bleach skin and small props.
float3 PQLocalLight(float3 p, float3 n, float3 view, float3 albedo,
                    float metallic, float smoothness, float ao,
                    float4 positions[4], float4 colors[4])
{
    float3 diffuse = float3(0.13, 0.105, 0.085);
    float3 specular = 0;
    float rough = max(0.16, 1 - saturate(smoothness));
    float a2 = rough * rough * rough * rough;
    float nv = max(0.05, saturate(dot(n, view)));
    for (int k = 0; k < 4; ++k)
    {
        if (positions[k].w <= 0) continue;
        float3 delta = positions[k].xyz - p;
        float d2 = max(dot(delta, delta), 0.01);
        float radius = max(positions[k].w, 0.01);
        float attenuation = (1 - smoothstep(0.65, 1, sqrt(d2) / radius)) / (d2 + 1);
        float3 energy = min(max(colors[k].rgb, 0) * attenuation, 0.65);
        float3 l = delta * rsqrt(d2);
        float nl = saturate(dot(n, l));
        float3 h = normalize(l + view + float3(0.00001, 0, 0));
        float nh = saturate(dot(n, h));
        float vh = saturate(dot(view, h));
        float denom = nh * nh * (a2 - 1) + 1;
        float distribution = a2 / max(3.14159 * denom * denom, 0.0001);
        float visibility = 1 / max(4 * (nl * (1 - rough) + rough)
            * (nv * (1 - rough) + rough), 0.1);
        float3 f0 = lerp(float3(0.04, 0.04, 0.04), saturate(albedo), saturate(metallic));
        float3 fresnel = f0 + (1 - f0) * pow(1 - vh, 5);
        diffuse += energy * nl;
        specular += energy * nl * distribution * visibility * fresnel;
    }
    diffuse = min(diffuse, 1.1);
    specular = specular / (1 + specular / 0.12);
    return albedo * diffuse * (1 - saturate(metallic)) * lerp(1, ao, 0.5) + specular;
}
#endif
