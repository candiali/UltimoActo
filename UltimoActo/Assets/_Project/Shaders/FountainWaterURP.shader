Shader "UltimoActo/Art/FountainWaterURP"
{
    Properties
    {
        _ShallowColor ("Shallow Crystal Tint", Color) = (0.45, 0.78, 0.86, 0.72)
        _DeepColor ("Deep Pool Tint", Color) = (0.14, 0.34, 0.44, 0.88)
        _FoamColor ("Ripple Crest Foam", Color) = (0.94, 0.96, 0.98, 1.0)
        _RippleSpeed ("Ripple Speed", Float) = 1.8
        _RippleDensity ("Ripple Frequency", Float) = 18.0
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }
        LOD 150
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off

        Pass
        {
            Name "FountainWaterForward"
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
            };

            CBUFFER_START(UnityPerMaterial)
                float4 _ShallowColor;
                float4 _DeepColor;
                float4 _FoamColor;
                float _RippleSpeed;
                float _RippleDensity;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS);
                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = normInputs.normalWS;
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 centered = IN.uv - float2(0.5, 0.5);
                float radialDist = length(centered);
                float t = _Time.y * _RippleSpeed;

                // Ondas concéntricas desde el pedestal central + micro-ondas cruzadas
                float ringWave = sin(radialDist * _RippleDensity - t * 2.4);
                float crossWave = sin(IN.positionWS.x * 6.5 + t) * cos(IN.positionWS.z * 6.5 - t * 0.8);
                float ripple = ringWave * 0.65 + crossWave * 0.35;

                float3 perturbNormal = SafeNormalize(float3(
                    centered.x * ripple * 0.35,
                    1.0,
                    centered.y * ripple * 0.35));

                float3 viewDirWS = SafeNormalize(GetCameraPositionWS() - IN.positionWS);
                float ndotv = saturate(dot(perturbNormal, viewDirWS));
                float fresnel = pow(1.0 - ndotv, 2.8);

                // Reflejo ambiental de la academia sobre el agua cristalina
                float3 reflDir = reflect(-viewDirWS, perturbNormal);
                half3 envColor = GlossyEnvironmentReflection(reflDir, 0.08, 1.0);

                half3 waterBase = lerp(_DeepColor.rgb, _ShallowColor.rgb, saturate(radialDist * 1.4 + 0.25));
                half3 col = lerp(waterBase, envColor, fresnel * 0.62);

                // Espuma sutil junto al brocal y alrededor de donde cae el chorro central
                float edgeFoam = smoothstep(0.42, 0.49, radialDist) * (0.45 + 0.55 * saturate(ringWave));
                float centerSplashFoam = (1.0 - smoothstep(0.08, 0.19, radialDist)) * saturate(0.5 + 0.5 * ringWave);
                col = lerp(col, _FoamColor.rgb, saturate(edgeFoam * 0.45 + centerSplashFoam * 0.55));

                float alpha = lerp(_ShallowColor.a, _DeepColor.a, 1.0 - fresnel * 0.4);
                return half4(col, saturate(alpha));
            }
            ENDHLSL
        }
    }
    FallBack "Universal Render Pipeline/Lit"
}
