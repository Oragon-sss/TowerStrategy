// Construction hologram: translucent blue with a fresnel rim and scanlines, filled bottom-up by _Progress.
// _BottomY/_TopY are the world-space extents of the piece, set per renderer from script.
Shader "TowerStrategy/Hologram"
{
    Properties
    {
        _Color ("Color", Color) = (0.3, 0.7, 1, 1)
        _Progress ("Progress", Range(0, 1)) = 0
        _BottomY ("Bottom Y (world)", Float) = 0
        _TopY ("Top Y (world)", Float) = 3
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "Hologram"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Color;
                float _Progress;
                float _BottomY;
                float _TopY;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs p = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = p.positionCS;
                output.positionWS = p.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 viewDir = normalize(GetWorldSpaceViewDir(input.positionWS));
                float fresnel = pow(1 - saturate(abs(dot(normalize(input.normalWS), viewDir))), 2);
                float fillY = lerp(_BottomY, _TopY, _Progress);
                float filled = step(input.positionWS.y, fillY);
                float scan = 0.5 + 0.5 * sin(input.positionWS.y * 14 - _Time.y * 5);
                float edge = saturate(1 - abs(input.positionWS.y - fillY) * 5) * step(_Progress, 0.999);
                float alpha = lerp(0.18 + 0.1 * scan, 0.5 + 0.1 * scan, filled) + fresnel * 0.45 + edge * 0.8;
                float3 color = _Color.rgb * (1.1 + edge * 3 + filled * 0.3 + fresnel * 0.8);
                return half4(color, saturate(alpha) * _Color.a);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
