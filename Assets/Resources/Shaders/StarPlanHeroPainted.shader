Shader "StarPlan/Hero Painted"
{
    Properties
    {
        [MainTexture] baseColorTexture ("Painted color", 2D) = "white" {}
        [MainColor] baseColorFactor ("Tint", Color) = (1,1,1,1)
        baseColorTexture_Rotation ("UV rotation", Vector) = (0,0,0,0)
        baseColorTexture_texCoord ("UV channel", Float) = 0
        alphaCutoff ("Alpha cutoff", Range(0,1)) = 0.5
        [HideInInspector] _SrcBlend ("Source blend", Float) = 1
        [HideInInspector] _DstBlend ("Destination blend", Float) = 0
        [HideInInspector] _ZWrite ("Depth write", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Cull Off

        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D baseColorTexture;
        float4 baseColorTexture_ST;
        float2 baseColorTexture_Rotation;
        float baseColorTexture_texCoord;
        half4 baseColorFactor;
        float alphaCutoff;
        int _StarPlanHeroFogMode;
        float4 _StarPlanHeroFogParams;
        half3 _StarPlanHeroFogColor;

        struct HeroVertex
        {
            float4 vertex : POSITION;
            float3 normal : NORMAL;
            float2 texcoord : TEXCOORD0;
            float2 secondUv : TEXCOORD1;
        };

        float2 PaintedUV(HeroVertex vertex)
        {
            float2 uv = baseColorTexture_texCoord < 0.5 ? vertex.texcoord : vertex.secondUv;
            float2 rotated = float2(uv.y * baseColorTexture_Rotation.y, uv.x * baseColorTexture_Rotation.x);
            return uv * baseColorTexture_ST.xy + rotated + baseColorTexture_ST.zw;
        }

        half4 PaintedColor(float2 uv)
        {
            return tex2D(baseColorTexture, uv) * baseColorFactor;
        }

        half3 WithHeroFog(half3 color, float distance)
        {
            if (_StarPlanHeroFogMode == 0) return color;
            float fog;
            if (_StarPlanHeroFogMode == 1)
                fog = distance * _StarPlanHeroFogParams.z + _StarPlanHeroFogParams.w;
            else if (_StarPlanHeroFogMode == 2)
                fog = exp2(-distance * _StarPlanHeroFogParams.y);
            else
            {
                float exponent = distance * _StarPlanHeroFogParams.x;
                fog = exp2(-exponent * exponent);
            }
            return lerp(_StarPlanHeroFogColor, color, saturate(fog));
        }
        ENDCG

        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            Blend [_SrcBlend] [_DstBlend], One OneMinusSrcAlpha
            ZWrite [_ZWrite]

            CGPROGRAM
            #pragma target 3.0
            #pragma vertex HeroVert
            #pragma fragment HeroFrag
            #pragma multi_compile_local _ _ALPHATEST_ON _ALPHABLEND_ON _ALPHAPREMULTIPLY_ON
            #pragma multi_compile_local _ _HERO_TOON
            #if defined(_HERO_TOON)
            #include "Lighting.cginc"
            #endif

            struct HeroPixel
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                float fogDistance : TEXCOORD1;
                #if defined(_HERO_TOON)
                float3 worldPosition : TEXCOORD2;
                float3 worldNormal : TEXCOORD3;
                #endif
            };

            HeroPixel HeroVert(HeroVertex vertex)
            {
                HeroPixel pixel;
                pixel.position = UnityObjectToClipPos(vertex.vertex);
                pixel.uv = PaintedUV(vertex);
                pixel.fogDistance = unity_OrthoParams.w > 0.5 ?
                    -UnityObjectToViewPos(vertex.vertex).z : UNITY_Z_0_FAR_FROM_CLIPSPACE(pixel.position.z);
                #if defined(_HERO_TOON)
                pixel.worldPosition = mul(unity_ObjectToWorld, vertex.vertex).xyz;
                pixel.worldNormal = UnityObjectToWorldNormal(vertex.normal);
                #endif
                return pixel;
            }

            half4 HeroFrag(HeroPixel pixel
                #if defined(_HERO_TOON)
                , fixed facing : VFACE
                #endif
            ) : SV_Target
            {
                half4 color = PaintedColor(pixel.uv);
                #if defined(_ALPHATEST_ON)
                clip(color.a - alphaCutoff - 0.00001);
                #endif
                #if defined(_HERO_TOON)
                half3 normal = normalize(pixel.worldNormal) * (facing >= 0 ? 1 : -1);
                half3 lightDirection = _LightColor0.r + _LightColor0.g + _LightColor0.b > 0.01 ?
                    normalize(UnityWorldSpaceLightDir(pixel.worldPosition)) : normalize(half3(-0.55, 0.75, 0.4));
                half3 viewDirection = normalize(UnityWorldSpaceViewDir(pixel.worldPosition));
                half lighting = step(0.24, dot(normal, lightDirection));
                half edge = 1 - saturate(dot(normal, viewDirection));
                half rim = smoothstep(0.80, 0.86, edge) * (1 - smoothstep(0.93, 0.98, edge));
                color.rgb = color.rgb * lerp(0.66, 1.08, lighting) + half3(0.14, 0.13, 0.16) * rim;
                #endif
                color.rgb = WithHeroFog(color.rgb, pixel.fogDistance);
                #if defined(_ALPHAPREMULTIPLY_ON)
                    color.rgb *= color.a;
                #elif !defined(_ALPHABLEND_ON)
                    color.a = 1;
                #endif
                return color;
            }
            ENDCG
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ZTest LEqual

            CGPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_shadowcaster
            #pragma multi_compile_local _ _ALPHATEST_ON _ALPHABLEND_ON _ALPHAPREMULTIPLY_ON

            struct ShadowPixel
            {
                V2F_SHADOW_CASTER;
                float2 uv : TEXCOORD1;
            };

            ShadowPixel ShadowVert(HeroVertex v)
            {
                ShadowPixel o;
                o.uv = PaintedUV(v);
                TRANSFER_SHADOW_CASTER_NORMALOFFSET(o);
                return o;
            }

            float4 ShadowFrag(ShadowPixel i) : SV_Target
            {
                #if defined(_ALPHATEST_ON) || defined(_ALPHABLEND_ON) || defined(_ALPHAPREMULTIPLY_ON)
                clip(PaintedColor(i.uv).a - alphaCutoff - 0.00001);
                #endif
                SHADOW_CASTER_FRAGMENT(i)
            }
            ENDCG
        }
    }
}
