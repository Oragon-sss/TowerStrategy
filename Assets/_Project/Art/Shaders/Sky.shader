// Stylized alien sky: three-colour gradient, sun glow, a banded ringed planet and a small moon.
// Everything is computed per pixel from the view direction, so it sits at infinity and is never fogged.
Shader "TowerStrategy/Sky"
{
    Properties
    {
        [Header(Gradient)]
        _ZenithColor ("Zenith", Color) = (0.42, 0.31, 0.58, 1)
        _MidColor ("Middle", Color) = (0.89, 0.6, 0.68, 1)
        _HorizonColor ("Horizon", Color) = (0.95, 0.68, 0.56, 1)
        _GroundColor ("Below horizon", Color) = (0.62, 0.38, 0.3, 1)
        _MidHeight ("Middle height", Range(0.02, 0.9)) = 0.2

        [Header(Sun)]
        _SunDirection ("Direction towards sun", Vector) = (0.5, 0.4, 0.5, 0)
        _SunGlowColor ("Glow colour", Color) = (1, 0.82, 0.62, 1)
        _SunGlowPower ("Glow tightness", Range(1, 64)) = 5
        _SunGlowStrength ("Glow strength", Range(0, 2)) = 0.45

        [Header(Planet)]
        _PlanetDirection ("Direction", Vector) = (0.6, 0.25, 0.75, 0)
        _PlanetRadius ("Radius", Range(0.01, 0.8)) = 0.2
        _PlanetAxis ("Axis (ring normal)", Vector) = (0.2, 1, -0.3, 0)
        _PlanetColorA ("Band colour A", Color) = (0.98, 0.8, 0.72, 1)
        _PlanetColorB ("Band colour B", Color) = (0.84, 0.47, 0.52, 1)
        _PlanetNightColor ("Night side", Color) = (0.52, 0.36, 0.58, 1)
        _PlanetRimColor ("Rim glow", Color) = (1, 0.88, 0.9, 1)
        _PlanetBandFrequency ("Band frequency", Range(1, 60)) = 14
        _PlanetHaze ("Haze (blend into sky)", Range(0, 1)) = 0.08

        [Header(Ring)]
        _RingInner ("Inner radius (x planet)", Range(1, 3)) = 1.35
        _RingOuter ("Outer radius (x planet)", Range(1, 4)) = 2.15
        _RingColor ("Colour", Color) = (0.99, 0.9, 0.84, 1)
        _RingOpacity ("Opacity", Range(0, 1)) = 0.6

        [Header(Moon)]
        _MoonDirection ("Direction", Vector) = (-0.3, 0.12, 0.9, 0)
        _MoonRadius ("Radius", Range(0.001, 0.2)) = 0.025
        _MoonColor ("Colour", Color) = (0.95, 0.86, 0.9, 1)
    }

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _ZenithColor, _MidColor, _HorizonColor, _GroundColor;
                float _MidHeight;
                float4 _SunDirection, _SunGlowColor;
                float _SunGlowPower, _SunGlowStrength;
                float4 _PlanetDirection, _PlanetAxis;
                float _PlanetRadius;
                float4 _PlanetColorA, _PlanetColorB, _PlanetNightColor, _PlanetRimColor;
                float _PlanetBandFrequency, _PlanetHaze;
                float _RingInner, _RingOuter;
                float4 _RingColor;
                float _RingOpacity;
                float4 _MoonDirection, _MoonColor;
                float _MoonRadius;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 direction : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.direction = input.positionOS.xyz;
                return output;
            }

            float3 SkyGradient(float3 d)
            {
                float h = d.y;
                if (h < 0)
                    return lerp(_HorizonColor.rgb, _GroundColor.rgb, saturate(-h * 3));
                float low = smoothstep(0, 1, saturate(h / _MidHeight));
                float high = smoothstep(0, 1, saturate((h - _MidHeight) / (1 - _MidHeight)));
                float3 col = lerp(_HorizonColor.rgb, _MidColor.rgb, low);
                return lerp(col, _ZenithColor.rgb, high);
            }

            // Ray from the camera (origin) along d against a sphere at unit distance; returns hit distance or -1.
            float HitSphere(float3 d, float3 centre, float radius, out float coverage)
            {
                float b = dot(d, centre);
                float disc = b * b - (dot(centre, centre) - radius * radius);
                coverage = saturate(disc / max(fwidth(disc) * 1.5, 1e-6));
                if (disc <= 0 || b <= 0)
                    return -1;
                return b - sqrt(disc);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 d = normalize(input.direction);
                float3 sun = normalize(_SunDirection.xyz);
                float3 col = SkyGradient(d);

                float sunAmount = saturate(dot(d, sun));
                col += _SunGlowColor.rgb * (pow(sunAmount, _SunGlowPower) * _SunGlowStrength + pow(sunAmount, 600) * 2);

                // Moon (drawn first, the planet may cover it).
                float3 moonCentre = normalize(_MoonDirection.xyz);
                float moonCoverage;
                float moonHit = HitSphere(d, moonCentre, _MoonRadius, moonCoverage);
                if (moonHit > 0)
                {
                    float3 n = normalize(d * moonHit - moonCentre);
                    float lit = smoothstep(-0.25, 0.5, dot(n, sun));
                    float3 moon = lerp(_PlanetNightColor.rgb, _MoonColor.rgb, lit);
                    col = lerp(col, lerp(moon, col, _PlanetHaze), moonCoverage);
                }

                // Planet.
                float3 centre = normalize(_PlanetDirection.xyz);
                float3 axis = normalize(_PlanetAxis.xyz);
                float coverage;
                float planetHit = HitSphere(d, centre, _PlanetRadius, coverage);
                if (planetHit > 0)
                {
                    float3 n = normalize(d * planetHit - centre);
                    float lit = smoothstep(-0.2, 0.45, dot(n, sun));
                    float lat = dot(n, axis);
                    float band = 0.5 + 0.5 * sin(lat * _PlanetBandFrequency + sin(lat * 5.3) * 1.7 + sin(lat * 23.0) * 0.35);
                    float3 surface = lerp(_PlanetColorA.rgb, _PlanetColorB.rgb, band);
                    float3 planet = lerp(_PlanetNightColor.rgb, surface, lit);
                    float rim = pow(1 - saturate(dot(n, -d)), 3);
                    planet += _PlanetRimColor.rgb * rim * 0.4;
                    col = lerp(col, lerp(planet, col, _PlanetHaze), coverage);
                }

                // Ring: annulus in the plane through the planet centre, hidden where the planet is in front of it.
                float dn = dot(d, axis);
                if (abs(dn) > 1e-4)
                {
                    float ringHit = dot(centre, axis) / dn;
                    if (ringHit > 0)
                    {
                        float r = length(d * ringHit - centre) / _PlanetRadius;
                        if (r > _RingInner && r < _RingOuter)
                        {
                            float u = (r - _RingInner) / (_RingOuter - _RingInner);
                            float bands = 0.55 + 0.45 * sin(u * 38 + sin(u * 11) * 2.2);
                            float edges = smoothstep(0, 0.06, u) * smoothstep(1, 0.88, u);
                            float hidden = (planetHit > 0 && ringHit > planetHit) ? coverage : 0;
                            float alpha = _RingOpacity * bands * edges * (1 - hidden);
                            col = lerp(col, lerp(_RingColor.rgb, col, _PlanetHaze), alpha);
                        }
                    }
                }

                return half4(col, 1);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
