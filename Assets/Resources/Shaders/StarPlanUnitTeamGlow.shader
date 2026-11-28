Shader "StarPlan/Unit Team Glow"
{
    Properties
    {
        [MainColor] baseColorFactor ("Base color", Color) = (1,1,1,1)
        [MainTexture] baseColorTexture ("Base texture", 2D) = "white" {}
        baseColorTexture_Rotation ("Base texture rotation", Vector) = (0,0,0,0)
        baseColorTexture_texCoord ("Base texture UV", Float) = 0

        [Gamma] metallicFactor ("Metallic", Range(0,1)) = 1
        roughnessFactor ("Roughness", Range(0,1)) = 1
        metallicRoughnessTexture ("Metallic roughness", 2D) = "white" {}
        metallicRoughnessTexture_Rotation ("Metallic roughness rotation", Vector) = (0,0,0,0)
        metallicRoughnessTexture_texCoord ("Metallic roughness UV", Float) = 0

        [Normal] normalTexture ("Normal texture", 2D) = "bump" {}
        normalTexture_scale ("Normal scale", Float) = 1
        normalTexture_Rotation ("Normal texture rotation", Vector) = (0,0,0,0)
        normalTexture_texCoord ("Normal texture UV", Float) = 0

        occlusionTexture ("Occlusion texture", 2D) = "white" {}
        occlusionTexture_strength ("Occlusion strength", Range(0,1)) = 1
        occlusionTexture_Rotation ("Occlusion texture rotation", Vector) = (0,0,0,0)
        occlusionTexture_texCoord ("Occlusion texture UV", Float) = 0

        [HDR] emissiveFactor ("Emissive color", Color) = (0,0,0,1)
        emissiveTexture ("Emissive texture", 2D) = "white" {}
        emissiveTexture_Rotation ("Emissive texture rotation", Vector) = (0,0,0,0)
        emissiveTexture_texCoord ("Emissive texture UV", Float) = 0

        alphaCutoff ("Alpha cutoff", Range(0,1)) = 0.5
        [HideInInspector] _Mode ("Mode", Float) = 0
        [HideInInspector] _SrcBlend ("Source blend", Float) = 1
        [HideInInspector] _DstBlend ("Destination blend", Float) = 0
        [HideInInspector] _ZWrite ("Depth write", Float) = 1
        [HideInInspector] _CullMode ("Cull", Float) = 2
        _TeamGlowColor ("Team glow", Color) = (1,1,1,1)
        _TeamGlowMode ("Use pale base colors", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            Name "Forward"
            Tags { "LightMode"="ForwardBase" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            Cull [_CullMode]

            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vertBase
            #pragma fragment TeamGlowFragment
            #pragma multi_compile_local _ _NORMALMAP
            #pragma multi_compile_local _ _EMISSION
            #pragma multi_compile_local _ _ALPHATEST_ON _ALPHABLEND_ON _ALPHAPREMULTIPLY_ON
            #pragma multi_compile_local _ _METALLICGLOSSMAP
            #pragma multi_compile_local _ _OCCLUSION
            #pragma multi_compile_local _ _TEXTURE_TRANSFORM
            #pragma multi_compile_fwdbase
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #define UNITY_SETUP_BRDF_INPUT MetallicSetup
            #include "Packages/com.unity.cloud.gltfast/Runtime/Shader/Built-In/glTFIncludes/glTFUnityStandardCoreForward.cginc"

            half4 _TeamGlowColor;
            half _TeamGlowMode;

            half PaleMask(half3 source, half dark, half light)
            {
                half low = min(source.r, min(source.g, source.b));
                half high = max(source.r, max(source.g, source.b));
                half saturation = (high - low) / max(high, .001);
                return smoothstep(dark, light, low) * (1 - smoothstep(.09, .30, saturation));
            }

            #if UNITY_STANDARD_SIMPLE
            half4 TeamGlowFragment(VertexOutputBaseSimple i, half facing : VFACE) : SV_Target
            #else
            half4 TeamGlowFragment(VertexOutputForwardBase i, half facing : VFACE) : SV_Target
            #endif
            {
                half4 surface = fragBaseFacing(i, facing);
                half mask = 0;
                half lift = 0;
                if (_TeamGlowMode > .5)
                {
                    half3 baseColor = Albedo(i.tex) * i.color.rgb;
                    #if defined(UNITY_COLORSPACE_GAMMA)
                    mask = PaleMask(baseColor, .70, .90);
                    #else
                    mask = PaleMask(baseColor, .45, .79);
                    #endif
                    lift = .19;
                }
                #if defined(_EMISSION)
                else mask = PaleMask(Emission(i.texEmission), .025, .14);
                #endif

                half3 teamColor = _TeamGlowColor.rgb;
                half3 delta = (surface.rgb * (teamColor - 1) * .82 + teamColor * lift) * mask;
                #if UNITY_STANDARD_SIMPLE
                UNITY_APPLY_FOG_COLOR(i.fogCoord, delta, half3(0,0,0));
                #else
                UNITY_EXTRACT_FOG_FROM_EYE_VEC(i);
                UNITY_APPLY_FOG_COLOR(_unity_fogCoord, delta, half3(0,0,0));
                #endif
                surface.rgb += delta;
                return surface;
            }
            ENDCG
        }
        UsePass "glTF/PbrMetallicRoughness/FORWARD_DELTA"
        UsePass "glTF/PbrMetallicRoughness/SHADOWCASTER"
        UsePass "glTF/PbrMetallicRoughness/META"
    }
    Fallback "glTF/PbrMetallicRoughness"
}
