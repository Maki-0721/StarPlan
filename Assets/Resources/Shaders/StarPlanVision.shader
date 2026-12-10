Shader "StarPlan/TeamVision"
{
    Properties
    {
        [HideInInspector] _VisionTex ("Team sight", 2D) = "white" {}
        [HideInInspector] _VisionBounds ("World mapping", Vector) = (0,0,1,1)
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        ZTest Always
        Cull Off

        Pass
        {
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"
            #include "StarPlanVisionSampling.cginc"

            sampler2D _VisionTex;
            float4 _VisionBounds;
            float4 _ViewOrigin;
            float3 _ViewForward, _ViewRight, _ViewUp;
            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

            struct Pixel
            {
                float4 position : SV_POSITION;
                float3 worldRay : TEXCOORD0;
                float2 screen : TEXCOORD1;
            };

            Pixel Vert(uint id : SV_VertexID)
            {
                float2 clipPosition = float2((id == 1 ? 4 : 0) - 1, (id == 2 ? 4 : 0) - 1);
                Pixel output;
                output.position = float4(clipPosition, 0, 1);
                output.worldRay = _ViewForward + _ViewRight * clipPosition.x + _ViewUp * clipPosition.y;
                output.screen = clipPosition * .5 + .5;
                return output;
            }

            fixed4 Frag(Pixel input) : SV_Target
            {
                // 按深度图取这个像素真正落在的表面。原来假设地面是一个平面，
                // 模型地图的高台、崖边和树比这个平面高或低，迷雾会画偏，而且跟着镜头滑动。
                // worldRay 在镜头前方的分量是 1，所以乘以视空间深度就是世界坐标。
                float eyeDepth = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, input.screen));
                float2 world = _ViewOrigin.xz + input.worldRay.xz * eyeDepth;
                float2 uv = (world - _VisionBounds.xy) * _VisionBounds.zw;
                // The camera sees scenery past the playable rectangle. Fade the mask there
                // so projecting the world bounds cannot draw a hard polygon over the scene.
                float2 outsideMetres = max(max(-uv, uv - 1), 0) / _VisionBounds.zw;
                float boundaryFade = 1 - smoothstep(0, 6, length(outsideMetres));
                half4 tint = TeamVisionTint(SampleTeamVision(_VisionTex, uv, _VisionBounds.zw));
                tint.a *= boundaryFade;
                return tint;
            }
            ENDCG
        }

        Pass
        {
            ZTest LEqual
            Cull Back

            CGPROGRAM
            #pragma vertex SurfaceVert
            #pragma fragment SurfaceFrag
            #include "UnityCG.cginc"
            #include "StarPlanVisionSampling.cginc"

            sampler2D _VisionTex;
            float4 _VisionBounds;

            struct Surface
            {
                float4 position : SV_POSITION;
                float2 world : TEXCOORD0;
            };

            Surface SurfaceVert(float4 vertex : POSITION)
            {
                Surface output;
                output.position = UnityObjectToClipPos(vertex);
                output.world = mul(unity_ObjectToWorld, vertex).xz;
                return output;
            }

            fixed4 SurfaceFrag(Surface input) : SV_Target
            {
                float2 uv = (input.world - _VisionBounds.xy) * _VisionBounds.zw;
                return TeamVisionTint(SampleTeamVision(_VisionTex, uv, _VisionBounds.zw));
            }
            ENDCG
        }
    }
}
