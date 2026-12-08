Shader "UltimoActo/Horror/VolumetricReliefSpectre"
{
    Properties
    {
        _MainTex ("Albedo + Cutout Alpha", 2D) = "white" {}
        _DepthTex ("Volumetric Depth / Height Map", 2D) = "gray" {}
        _BumpMap ("Tangent Normal Map", 2D) = "bump" {}
        _AORimTex ("R=AO, G=Rim, B=Translucency", 2D) = "white" {}
        _TintColor ("Era & Atmosphere Tint", Color) = (0.85, 0.90, 0.96, 1.0)
        _RimColor ("Rim / Fresnel Edge Color", Color) = (0.52, 0.72, 0.95, 1.0)
        _InteriorFogColor ("Deep Mirror Fog Color", Color) = (0.04, 0.05, 0.08, 1.0)
        _ParallaxScale ("Parallax Occlusion Depth", Range(0.0, 0.14)) = 0.055
        _VertexReliefBoost ("Extra Vertex Normal Relief", Range(0.0, 0.12)) = 0.025
        _RimPower ("Fresnel Rim Sharpness", Range(0.5, 6.0)) = 2.1
        _RimIntensity ("Fresnel Rim Intensity", Range(0.0, 3.0)) = 1.25
        _InteriorFogDensity ("Interior Depth Fog", Range(0.0, 2.5)) = 0.75
        _ApparitionAlpha ("Gradual Fade Alpha", Range(0.0, 1.0)) = 0.0
        _FlashlightWorldPos ("Flashlight Position WS", Vector) = (0, 2, 0, 1)
        _FlashlightWorldDir ("Flashlight Forward WS", Vector) = (0, 0, 1, 0)
        _FlashlightParams ("X=CosHalfAngle, Y=Range, Z=Intensity, W=IsOn", Vector) = (0.82, 28, 1.5, 0)
        _BreathingSway ("Subtle Breathing Motion", Float) = 1.0
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+5" "RenderPipeline"="UniversalPipeline" }
        LOD 250
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite True
        Cull Off

        Pass
        {
            Name "VolumetricReliefForward"
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
                float4 color      : COLOR;
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 positionWS  : TEXCOORD1;
                float3 normalWS    : TEXCOORD2;
                float3 tangentWS   : TEXCOORD3;
                float3 bitangentWS : TEXCOORD4;
                float4 vertColor   : COLOR;
            };

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            TEXTURE2D(_DepthTex);
            SAMPLER(sampler_DepthTex);

            TEXTURE2D(_BumpMap);
            SAMPLER(sampler_BumpMap);

            TEXTURE2D(_AORimTex);
            SAMPLER(sampler_AORimTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _TintColor;
                float4 _RimColor;
                float4 _InteriorFogColor;
                float4 _FlashlightWorldPos;
                float4 _FlashlightWorldDir;
                float4 _FlashlightParams;
                float _ParallaxScale;
                float _VertexReliefBoost;
                float _RimPower;
                float _RimIntensity;
                float _InteriorFogDensity;
                float _ApparitionAlpha;
                float _BreathingSway;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;

                float3 posOS = IN.positionOS.xyz;
                float depthVal = IN.color.r;
                float maskAlpha = IN.color.a;

                // Movimiento orgánico muy sutil de respiración y flotación del velo
                float t = _Time.y;
                float breath = sin(t * 1.45 + posOS.y * 3.2) * 0.008 * _BreathingSway * maskAlpha;
                float veilDrift = cos(t * 2.1 + posOS.x * 5.0 + posOS.y * 2.5) * 0.006 * _BreathingSway * (1.0 - depthVal * 0.6);

                posOS.z -= depthVal * _VertexReliefBoost + breath;
                posOS.x += veilDrift;

                VertexPositionInputs posInputs = GetVertexPositionInputs(posOS);
                VertexNormalInputs normInputs = GetVertexNormalInputs(IN.normalOS, IN.tangentOS);

                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = normInputs.normalWS;
                OUT.tangentWS = normInputs.tangentWS;
                OUT.bitangentWS = normInputs.bitangentWS;
                OUT.uv = IN.uv;
                OUT.vertColor = IN.color;
                return OUT;
            }

            // Parallax Occlusion Mapping de 12 pasos con refinamiento lineal
            float2 ComputeParallaxOcclusionUV(float2 uv, float3 viewDirTS, out float pomSelfShadow)
            {
                const int numSteps = 12;
                float stepSize = 1.0 / (float)numSteps;
                float2 deltaUV = (viewDirTS.xy / max(abs(viewDirTS.z), 0.25)) * (_ParallaxScale * stepSize);

                float2 currUV = uv;
                float currLayerDepth = 0.0;
                float currMapDepth = 1.0 - SAMPLE_TEXTURE2D(_DepthTex, sampler_DepthTex, currUV).r;

                [unroll(12)]
                for (int i = 0; i < numSteps; i++)
                {
                    if (currLayerDepth < currMapDepth)
                    {
                        currUV -= deltaUV;
                        currMapDepth = 1.0 - SAMPLE_TEXTURE2D(_DepthTex, sampler_DepthTex, saturate(currUV)).r;
                        currLayerDepth += stepSize;
                    }
                }

                float2 prevUV = currUV + deltaUV;
                float afterDepth = currMapDepth - currLayerDepth;
                float beforeDepth = (1.0 - SAMPLE_TEXTURE2D(_DepthTex, sampler_DepthTex, saturate(prevUV)).r) - currLayerDepth + stepSize;
                float weight = saturate(afterDepth / max(afterDepth - beforeDepth, 0.0001));
                float2 finalUV = saturate(lerp(currUV, prevUV, weight));

                // Auto-sombra suave de relieve en cavidades (cuencas oculares, boca, pliegues del velo/tutú)
                float hCenter = SAMPLE_TEXTURE2D(_DepthTex, sampler_DepthTex, finalUV).r;
                float hOffset = SAMPLE_TEXTURE2D(_DepthTex, sampler_DepthTex, saturate(finalUV + float2(-0.008, 0.012))).r;
                pomSelfShadow = saturate(1.0 - max(0.0, hOffset - hCenter) * 3.8);

                return finalUV;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                if (_ApparitionAlpha <= 0.002) discard;

                float3 viewDirWS = SafeNormalize(GetCameraPositionWS() - IN.positionWS);
                float3 T = SafeNormalize(IN.tangentWS);
                float3 B = SafeNormalize(IN.bitangentWS);
                float3 N = SafeNormalize(IN.normalWS);

                // Vector de vista en espacio tangente para el Parallax Occlusion Mapping
                float3 viewDirTS = SafeNormalize(float3(dot(viewDirWS, T), dot(viewDirWS, B), dot(viewDirWS, N)));

                float pomShadow = 1.0;
                float2 pomUV = ComputeParallaxOcclusionUV(IN.uv, viewDirTS, pomShadow);

                half4 albedoSample = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, pomUV);
                float alpha = albedoSample.a * _ApparitionAlpha;
                if (alpha <= 0.015) discard;

                half4 normalSample = SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, pomUV);
                half4 maskSample = SAMPLE_TEXTURE2D(_AORimTex, sampler_AORimTex, pomUV);

                float depthHeight = normalSample.a;
                float ao = maskSample.r;
                float rimMask = maskSample.g;
                float translucency = maskSample.b;

                // Reconstruir normal en espacio de mundo desde el mapa de normales tangenciales
                float3 normalTS = SafeNormalize(float3(normalSample.r * 2.0 - 1.0, normalSample.g * 2.0 - 1.0, normalSample.b * 2.0 - 1.0));
                float3 worldNormal = SafeNormalize(T * normalTS.x + B * normalTS.y + N * normalTS.z);

                // Iluminación ambiental melancólica + oclusión ambiental falsa en cavidades + sombra suave del relieve
                float ambientNdotUp = saturate(worldNormal.y * 0.45 + 0.55);
                float baseLighting = (0.30 + 0.42 * ambientNdotUp) * ao * pomShadow;

                // Respuesta volumétrica al haz de la linterna del jugador (y luz de tocador/pasillo)
                float3 toLight = _FlashlightWorldPos.xyz - IN.positionWS;
                float lightDist = length(toLight);
                float3 lightDirWS = toLight / max(lightDist, 0.001);

                float spotCos = dot(-lightDirWS, SafeNormalize(_FlashlightWorldDir.xyz));
                float spotCone = smoothstep(_FlashlightParams.x, min(0.995, _FlashlightParams.x + 0.14), spotCos);
                float distAtten = saturate(1.0 - (lightDist / max(_FlashlightParams.y, 1.0)));
                distAtten *= distAtten;

                float flashlightContribution = spotCone * distAtten * _FlashlightParams.z * _FlashlightParams.w;
                float ndotl = saturate(dot(worldNormal, lightDirWS));
                // Subsurface / translucidez del velo y porcelana bajo el haz de luz
                float backScatter = saturate(dot(-viewDirWS, lightDirWS)) * translucency * 0.45;

                float totalDiffuse = baseLighting + (ndotl * ao * pomShadow + backScatter) * (0.55 + flashlightContribution * 1.15);

                // Rim Light y Fresnel 3D: hace que al mover la cabeza del jugador los bordes del velo, cráneo y tutú brillen con volumen real
                float ndotv = saturate(dot(worldNormal, viewDirWS));
                float fresnel = pow(1.0 - ndotv, _RimPower) * (0.45 + 0.55 * rimMask);
                half3 rimEmission = _RimColor.rgb * fresnel * _RimIntensity * (0.65 + flashlightContribution * 0.65);

                half3 litColor = albedoSample.rgb * _TintColor.rgb * totalDiffuse + rimEmission;

                // Niebla interior dentro de la cavidad del espejo / pasillo: las zonas de menor profundidad (más lejanas en Z)
                // se funden gradualmente con la oscuridad interior, reforzando que vive "al fondo" y no pegada al cristal
                float interiorDepthFactor = saturate((1.0 - depthHeight) * _InteriorFogDensity);
                litColor = lerp(litColor, _InteriorFogColor.rgb, interiorDepthFactor * 0.68);

                return half4(litColor, saturate(alpha));
            }
            ENDHLSL
        }
    }
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
