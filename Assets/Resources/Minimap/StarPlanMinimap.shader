Shader "StarPlan/Minimap"
{
    Properties
    {
        [PerRendererData] _MainTex ("Terrain", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _Space ("Background", Color) = (0.02745,0.03922,0.1098,1)
        _Grid ("Grid", Color) = (0.6549,0.68235,0.81176,1)
        [HideInInspector] _VisionTex ("Team sight", 2D) = "white" {}
        [HideInInspector] _VisionEnabled ("Fog enabled", Float) = 0
        [HideInInspector] _VisionBounds ("World mapping", Vector) = (0,0,1,1)
        [HideInInspector] _VisionMapCenter ("Map center", Vector) = (0,0,0,0)
        [HideInInspector] _VisionMapRight ("Map right", Vector) = (1,0,0,0)
        [HideInInspector] _VisionMapUp ("Map up", Vector) = (0,1,0,0)
        [HideInInspector] _StencilComp ("Stencil Comparison", Float) = 8
        [HideInInspector] _Stencil ("Stencil ID", Float) = 0
        [HideInInspector] _StencilOp ("Stencil Operation", Float) = 0
        [HideInInspector] _StencilWriteMask ("Stencil Write Mask", Float) = 255
        [HideInInspector] _StencilReadMask ("Stencil Read Mask", Float) = 255
        [HideInInspector] _ColorMask ("Color Mask", Float) = 15
        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "IgnoreProjector" = "True" "RenderType" = "Transparent" }
        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }
        Cull Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            #include "Assets/Resources/Shaders/StarPlanVisionSampling.cginc"

            struct Input
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Interpolated
            {
                float4 position : SV_POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 local : TEXCOORD1;
            };

            sampler2D _MainTex;
            sampler2D _VisionTex;
            float4 _VisionBounds, _VisionMapCenter, _VisionMapRight, _VisionMapUp;
            fixed _VisionEnabled;
            fixed4 _Color;
            fixed4 _Space;
            fixed4 _Grid;
            float4 _ClipRect;

            Interpolated Vert(Input input)
            {
                Interpolated output;
                output.position = UnityObjectToClipPos(input.vertex);
                output.color = input.color * _Color;
                output.uv = input.uv;
                output.local = input.vertex.xy;
                return output;
            }

            fixed4 Frag(Interpolated input) : SV_Target
            {
                fixed4 terrain = tex2D(_MainTex, input.uv);
                fixed luminance = dot(terrain.rgb, fixed3(.299, .587, .114));
                fixed3 subduedTerrain = lerp(terrain.rgb, luminance.xxx, .28) * .82;

                float2 offset = input.uv - .5;
                if (_VisionEnabled > .5)
                {
                    float2 world = _VisionMapCenter.xy + offset.x * _VisionMapRight.xy + offset.y * _VisionMapUp.xy;
                    float2 uv = (world - _VisionBounds.xy) * _VisionBounds.zw;
                    half4 tint = TeamVisionTint(SampleTeamVision(_VisionTex, uv, _VisionBounds.zw));
                    subduedTerrain = lerp(subduedTerrain, tint.rgb, tint.a);
                }
                float radius = length(offset);
                float ringDistance = abs(radius - floor(radius * 10 + .5) * .10);
                float rings = (1 - smoothstep(.0008, .0048, ringDistance)) * step(.05, radius);
                float arms = 1 - smoothstep(.0008, .0048, min(abs(offset.x), abs(offset.y)));
                fixed3 background = lerp(_Space.rgb, _Grid.rgb, max(rings * .075, arms * .10));
                fixed4 color = fixed4(lerp(background, subduedTerrain, terrain.a), 1) * input.color;
                #ifdef UNITY_UI_CLIP_RECT
                color.a *= UnityGet2DClipping(input.local, _ClipRect);
                #endif
                #ifdef UNITY_UI_ALPHACLIP
                clip(color.a - .001);
                #endif
                return color;
            }
            ENDCG
        }
    }
}
