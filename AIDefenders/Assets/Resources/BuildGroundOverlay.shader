Shader "AIDefenders/BuildGroundOverlay"
{
    Properties
    {
        _PlacementMap ("Placement Map", 2D) = "black" {}
        _CityRoadMap ("City Road Map", 2D) = "black" {}
        _CityRoadWorldToUv ("City Road Map Transform", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+15" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_local _ CITY_ROAD_OVERLAY
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_PlacementMap);
            SAMPLER(sampler_PlacementMap);
            #if defined(CITY_ROAD_OVERLAY)
            TEXTURE2D(_CityRoadMap);
            SAMPLER(sampler_CityRoadMap);
            #endif

            CBUFFER_START(UnityPerMaterial)
                float4 _CityRoadWorldToUv;
            CBUFFER_END

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                #if defined(CITY_ROAD_OVERLAY)
                float2 roadUv : TEXCOORD1;
                #endif
            };

            Varyings Vert(float3 position : POSITION, float2 uv : TEXCOORD0)
            {
                Varyings output;
                output.position = TransformObjectToHClip(position);
                output.uv = uv;
                #if defined(CITY_ROAD_OVERLAY)
                output.roadUv = TransformObjectToWorld(position).xz * _CityRoadWorldToUv.xy + _CityRoadWorldToUv.zw;
                #endif
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half2 placement = SAMPLE_TEXTURE2D(_PlacementMap, sampler_PlacementMap, input.uv).ra;
                half allowed = placement.x / max(placement.y, 0.001);
                #if defined(CITY_ROAD_OVERLAY)
                allowed *= 1.0 - SAMPLE_TEXTURE2D(_CityRoadMap, sampler_CityRoadMap, input.roadUv).r;
                #endif
                half green = smoothstep(0.5, 0.85, allowed);
                half red = 1.0 - smoothstep(0.15, 0.5, allowed);
                half3 tint = green > red ? half3(0.30, 0.88, 0.42) : half3(1.0, 0.34, 0.32);
                return half4(tint, placement.y * (green * 0.18 + red * 0.26));
            }
            ENDHLSL
        }
    }
}
