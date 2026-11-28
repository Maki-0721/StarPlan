Shader "StarPlan/Battle Effect"
{
    Properties { _MainTex ("Effect mask", 2D) = "white" {} }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off Blend One One ColorMask RGB
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            struct Input { float4 vertex : POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; };
            struct Varying { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; };
            Varying vert(Input input)
            {
                Varying output;
                output.pos = UnityObjectToClipPos(input.vertex);
                output.uv = input.uv;
                output.color = input.color;
                return output;
            }
            half4 frag(Varying input) : SV_Target
            {
                half4 mask = tex2D(_MainTex, input.uv);
                return half4(mask.rgb * mask.a * input.color.rgb * input.color.a, 0);
            }
            ENDCG
        }
    }
}
