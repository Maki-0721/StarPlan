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

            struct Pixel
            {
                float4 position : SV_POSITION;
                float3 worldRay : TEXCOORD0;
            };

            Pixel Vert(uint id : SV_VertexID)
            {
                float2 clipPosition = float2((id == 1 ? 4 : 0) - 1, (id == 2 ? 4 : 0) - 1);
                Pixel output;
                output.position = float4(clipPosition, 0, 1);
                output.worldRay = _ViewForward + _ViewRight * clipPosition.x + _ViewUp * clipPosition.y;
                return output;
            }

            fixed4 Frag(Pixel input) : SV_Target
            {
                float distanceDown = (_ViewOrigin.w - _ViewOrigin.y) / min(-.0001, input.worldRay.y);
                float2 world = _ViewOrigin.xz + input.worldRay.xz * distanceDown;
                float2 uv = (world - _VisionBounds.xy) * _VisionBounds.zw;
                // The camera sees scenery past the playable rectangle. Fade the mask there
                // so projecting the world bounds cannot draw a hard polygon over the scene.
                float2 outsideMetres = max(max(-uv, uv - 1), 0) / _VisionBounds.zw;
                float boundaryFade = 1 - smoothstep(0, 6, length(outsideMetres));
                half4 tint = TeamVisionTint(SampleTeamVision(_VisionTex, uv, _VisionBounds.zw));
                tint.a *= boundaryFade * step(input.worldRay.y, -.0001) * step(0, distanceDown);
                return tint;
            }
            ENDCG
        }
    }
}
