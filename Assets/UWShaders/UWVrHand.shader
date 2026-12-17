// Stereo-safe URP Forward+ pixel-art hand shader for Underworld Revisited VR.
// Renders chunky point-filtered pixel textures with soft-wrapped dungeon torchlight,
// Reinhard close-range highlight capping (so nearby torches never blow out the hands),
// subtle retro shade banding, and a guaranteed ambient floor so hands stay crisp and
// readable both in dark Abyss corridors and on unlit menu screens.
Shader "UW/VrHand"
{
    Properties
    {
        _MainTex ("Pixel Hand Atlas", 2D) = "white" {}
        _BaseColor ("Tint", Color) = (1, 1, 1, 1)
        _AmbientFloor ("Minimum Ambient", Range(0, 1)) = 0.44
        _WrapLighting ("Soft Light Wrap", Range(0, 1)) = 0.60
        _PointLightCap ("Point Light Cap", Range(0.3, 5)) = 1.35
        _LightChroma ("Light Color Saturation", Range(0, 1)) = 0.45
        _SkinRoseLift ("Skin Subsurface Rose Lift", Range(0, 0.4)) = 0.0
        _ShadeSteps ("Retro Shade Steps (0=smooth)", Range(0, 16)) = 8
        _ShadeStepBlend ("Retro Step Strength", Range(0, 1)) = 0.22
        _RimStrength ("Subtle Silhouette Rim", Range(0, 0.5)) = 0.12
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
        }
        LOD 100

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex UWVertex
            #pragma fragment UWFragment
            #pragma target 3.5

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "UWStereoCompat.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _BaseColor;
                half _AmbientFloor;
                half _WrapLighting;
                half _PointLightCap;
                half _LightChroma;
                half _SkinRoseLift;
                half _ShadeSteps;
                half _ShadeStepBlend;
                half _RimStrength;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                half4  color      : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
                half4  color      : TEXCOORD3;
                float  fogFactor  : TEXCOORD4;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings UWVertex(Attributes IN)
            {
                Varyings OUT = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                VertexPositionInputs lOPos = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs lONorm = GetVertexNormalInputs(IN.normalOS);

                OUT.positionCS = lOPos.positionCS;
                OUT.positionWS = lOPos.positionWS;
                OUT.normalWS = lONorm.normalWS;
                OUT.uv = TRANSFORM_TEX(IN.uv, _MainTex);
                OUT.color = IN.color;
                OUT.fogFactor = ComputeFogFactor(lOPos.positionCS.z);

                return OUT;
            }

            half3 UWQuantizeLight(half3 pOLight)
            {
                if (_ShadeSteps < 1.5h || _ShadeStepBlend <= 0.001h)
                    return pOLight;

                half lfLum = max(pOLight.r, max(pOLight.g, pOLight.b));

                if (lfLum <= 0.0001h)
                    return pOLight;

                half lfStepped = floor(saturate(lfLum) * _ShadeSteps + 0.5h) / _ShadeSteps;
                half lfTarget = max(lfStepped, lfLum * 0.25h);
                half3 lOSteppedColor = pOLight * (lfTarget / lfLum);
                return lerp(pOLight, lOSteppedColor, _ShadeStepBlend);
            }

            half3 UWBalanceLightColor(half3 pOColor)
            {
                // Preserve full torch brightness/flicker while preventing heavily orange dungeon lights
                // from annihilating the blue channel of rosy pixel-art skin (which turns pink into tan wood).
                half lfLum = dot(pOColor, half3(0.299h, 0.587h, 0.114h));
                return lerp(lfLum.xxx, pOColor, _LightChroma);
            }

            half4 UWFragment(Varyings IN) : SV_Target
            {
                UW_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                half4 lOAlbedo = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv) * _BaseColor * IN.color;
                float3 lONormalWS = normalize(IN.normalWS);
                float3 lOViewDirWS = GetWorldSpaceNormalizeViewDir(IN.positionWS);

                // Hemisphere ambient with gentle rosy subsurface bounce when _SkinRoseLift > 0 so shadowed
                // bare flesh stays lively pink-rose like the original UW weapon sprites instead of muddy brown.
                half lfUp = saturate(lONormalWS.y * 0.5h + 0.5h);
                half3 lORoseLow = lerp(half3(0.88h, 0.80h, 0.80h), half3(1.02h, 0.78h, 0.84h), saturate(_SkinRoseLift * 3.0h));
                half3 lORoseHigh = lerp(half3(1.08h, 1.04h, 1.02h), half3(1.10h, 1.01h, 1.04h), saturate(_SkinRoseLift * 3.0h));
                half3 lOHemiColor = lerp(lORoseLow, lORoseHigh, lfUp);
                half3 lOShColor = UWBalanceLightColor(SampleSH(lONormalWS));
                half3 lOLighting = (lOShColor * 0.42h) + (_AmbientFloor * lOHemiColor);

                // Main directional light (if present).
                float4 lOShadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                Light lOMainLight = GetMainLight(lOShadowCoord);
                half lfMainDot = dot(lONormalWS, lOMainLight.direction);
                half lfMainWrap = saturate((lfMainDot + _WrapLighting) / (1.0h + _WrapLighting));
                half3 lOMainCol = UWBalanceLightColor(lOMainLight.color);
                lOLighting += lOMainCol * (lfMainWrap * lOMainLight.shadowAttenuation * lOMainLight.distanceAttenuation * 0.65h);

                // Dungeon torches, spells, lava glow, and point lights via URP Forward+ cluster loop.
                #if defined(_ADDITIONAL_LIGHTS)
                uint liLightCount = GetAdditionalLightsCount();
                InputData inputData = (InputData)0;
                inputData.positionWS = IN.positionWS;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);

                LIGHT_LOOP_BEGIN(liLightCount)
                    Light lOLight = GetAdditionalLight(lightIndex, IN.positionWS, half4(1, 1, 1, 1));
                    half lfNdotL = dot(lONormalWS, lOLight.direction);
                    half lfFacing = saturate((lfNdotL + _WrapLighting) / (1.0h + _WrapLighting));
                    half3 lOBalanced = UWBalanceLightColor(lOLight.color);
                    half lfAtten = lOLight.shadowAttenuation * lOLight.distanceAttenuation;
                    half3 lOContrib = lOBalanced * (lfFacing * lfAtten);

                    // Subtle rosy subsurface scatter across the light terminator on bare flesh.
                    if (_SkinRoseLift > 0.001h)
                    {
                        half lfScatter = saturate(1.0h - abs(lfNdotL)) * lfAtten * _SkinRoseLift;
                        lOContrib += half3(1.00h, 0.42h, 0.52h) * (lfScatter * dot(lOLight.color, half3(0.3h, 0.59h, 0.11h)));
                    }

                    // Soft Reinhard cap preserves torch warmth without blowing out or muddying close hands.
                    half lfPeak = max(lOContrib.r, max(lOContrib.g, lOContrib.b));
                    half lfSoftLimit = _PointLightCap * 1.4h;
                    half lfScale = lfSoftLimit / (lfSoftLimit + lfPeak);
                    lOLighting += lOContrib * lfScale;
                LIGHT_LOOP_END
                #endif

                // Subtle rim lift along grazing angles so muscle silhouettes separate cleanly from dark dungeon walls.
                half lfRim = pow(1.0h - saturate(dot(lONormalWS, lOViewDirWS)), 3.0h) * _RimStrength;
                half3 lORimTint = lerp(half3(1.0h, 1.0h, 1.0h), half3(1.08h, 0.88h, 0.92h), saturate(_SkinRoseLift * 3.0h));
                lOLighting = UWQuantizeLight(lOLighting) + (lfRim * lORimTint);

                half3 lOFinal = lOAlbedo.rgb * lOLighting;
                lOFinal = MixFog(lOFinal, IN.fogFactor);

                return half4(lOFinal, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull Back

            HLSLPROGRAM
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #pragma target 3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl"
            ENDHLSL
        }
    }

    FallBack Off
}
