Shader "UltimoActo/Horror/VolumetricMirrorGlass"
{
    Properties
    {
        _ReflectionTex ("Planar Reflection RT", 2D) = "black" {}
        _DelayedReflectionTex ("Delayed Reflection RT", 2D) = "black" {}
        _AgingGrimeTex ("Aged Glass Dirt & Cracks (RGB) FogTrace(A)", 2D) = "gray" {}
        _GlassTint ("Glass Base Tint", Color) = (0.76, 0.82, 0.85, 1.0)
        _FrameVignetteColor ("Oxidized Border Color", Color) = (0.07, 0.05, 0.04, 1.0)
        _ReflectionDelayedBlend ("Delayed Reflection Blend", Range(0, 1)) = 0.0
        _DistortionStrength ("Glass Surface Warp", Range(0, 0.04)) = 0.007
        _GrimeIntensity ("Aging & Cracks Intensity", Range(0, 1)) = 0.36
        _BreathFogAmount ("Post-Anomaly Breath & Hand Trace", Range(0, 1)) = 0.0
        _GlassOpacity ("Mirror Silvering Opacity (1=Solid, 0.25=Revealing Depth)", Range(0.12, 0.98)) = 0.88
        _FlickerPulse ("Flicker Dimming", Range(0.1, 1.3)) = 1.0
        _IsRuinsEra ("Is Ruins Era (0 or 1)", Float) = 0.0
        _IsOvalMirror ("Clip To Oval Frame (0=Rect, 1=Oval)", Float) = 1.0
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+10" "RenderPipeline"="UniversalPipeline" }
        LOD 200
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Back

        Pass
        {
            Name "VolumetricMirrorGlassForward"
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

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

            TEXTURE2D(_ReflectionTex);
            SAMPLER(sampler_ReflectionTex);

            TEXTURE2D(_DelayedReflectionTex);
            SAMPLER(sampler_DelayedReflectionTex);

            TEXTURE2D(_AgingGrimeTex);
            SAMPLER(sampler_AgingGrimeTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _GlassTint;
                float4 _FrameVignetteColor;
                float _ReflectionDelayedBlend;
                float _DistortionStrength;
                float _GrimeIntensity;
                float _BreathFogAmount;
                float _GlassOpacity;
                float _FlickerPulse;
                float _IsRuinsEra;
                float _IsOvalMirror;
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
                // Recorte elíptico exacto cuando el espejo tiene marco ovalado (evita esquinas cuadradas saliéndose del marco)
                float2 centeredUV = (IN.uv - float2(0.5, 0.5)) * 2.0; // -1..1
                float ellipseDist = length(centeredUV);
                if (_IsOvalMirror > 0.5 && ellipseDist > 0.995)
                {
                    discard;
                }
                float ovalEdgeSoft = (_IsOvalMirror > 0.5)
                    ? (1.0 - smoothstep(0.955, 0.995, ellipseDist))
                    : 1.0;

                float3 viewDirWS = SafeNormalize(GetCameraPositionWS() - IN.positionWS);
                float3 normalWS = SafeNormalize(IN.normalWS);

                // Textura procedural de suciedad, manchas de azogue, grietas (R=suciedad, G=grietas, B=normal warp, A=rastro de vaho/mano)
                half4 grimeSample = SAMPLE_TEXTURE2D(_AgingGrimeTex, sampler_AgingGrimeTex, IN.uv);

                // Ligera distorsión óptica de cristal antiguo (controlada para que no oculte la figura X interior)
                float radialDist = ellipseDist * 0.5;
                float2 warp = (grimeSample.gb - 0.5) * _DistortionStrength * (1.0 + _IsRuinsEra * 0.55);
                warp += (IN.uv - 0.5) * (radialDist * radialDist * _DistortionStrength * 0.45);

                // Coordenadas en el espejo (invertidas en X para efecto espejo planar)
                float2 mirrorUV = saturate(float2(1.0 - IN.uv.x, IN.uv.y) + warp);

                half3 liveRefl = SAMPLE_TEXTURE2D(_ReflectionTex, sampler_ReflectionTex, mirrorUV).rgb;
                half3 delayedRefl = SAMPLE_TEXTURE2D(_DelayedReflectionTex, sampler_DelayedReflectionTex, mirrorUV).rgb;

                // Mezcla entre el reflejo en tiempo real y el reflejo retrasado (anomalía del GDD)
                half3 reflectionColor = lerp(liveRefl, delayedRefl, saturate(_ReflectionDelayedBlend));
                reflectionColor *= _GlassTint.rgb * _FlickerPulse;

                // Envejecimiento del azogue: manchas en bordes, polvo y grietas finas en las esquinas
                float grimeFactor = saturate(grimeSample.r * _GrimeIntensity * (0.55 + 0.45 * _IsRuinsEra));
                float crackLine = smoothstep(0.72, 0.92, grimeSample.g) * _GrimeIntensity * (0.35 + 0.65 * _IsRuinsEra);

                reflectionColor = lerp(reflectionColor, _FrameVignetteColor.rgb * 1.25, grimeFactor * 0.55);
                reflectionColor += half3(0.42, 0.48, 0.52) * crackLine * 0.32;

                // Rastro persistente tras la anomalía: vaho húmedo y marca sutil en el cristal
                float breathMask = grimeSample.a * saturate(_BreathFogAmount);
                half3 foggedGlassColor = lerp(half3(0.36, 0.40, 0.44), half3(0.52, 0.48, 0.42), 1.0 - _IsRuinsEra);
                reflectionColor = lerp(reflectionColor, foggedGlassColor * 0.55 + reflectionColor * 0.35, breathMask * 0.78);

                // Fresnel de vidrio y viñeta oxidada junto al borde del marco ovalado
                float ndotv = saturate(dot(normalWS, viewDirWS));
                float fresnel = pow(1.0 - ndotv, 3.2);
                reflectionColor += half3(0.16, 0.20, 0.23) * fresnel * 0.45;

                float edgeVignette = smoothstep(0.68, 0.98, ellipseDist);
                reflectionColor = lerp(reflectionColor, _FrameVignetteColor.rgb, edgeVignette * (0.75 + 0.20 * _IsRuinsEra));

                // En el centro del espejo la opacidad baja cuando emerge la figura X para que se vea nítida
                // la malla 3D desplazada dentro de la cavidad del espejo mezclada con el reflejo real del jugador
                float alpha = saturate(lerp(_GlassOpacity, 0.96, edgeVignette * 0.78 + breathMask * 0.28)) * ovalEdgeSoft;
                return half4(reflectionColor, alpha);
            }
            ENDHLSL
        }
    }
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
