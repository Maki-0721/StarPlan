Shader "StarPlan/Map Flow"
{
    Properties
    {
        [MainTexture] _MainTex ("Flow texture", 2D) = "white" {}
        [MainColor] _Color ("Tint", Color) = (1,1,1,1)
        _Speed ("UV per second", Float) = 0.05
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        ZWrite Off
        Cull Off
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4 _MainTex_ST;
            float _Speed;
            half4 _Color;
            struct VertIn { float4 position : POSITION; float2 uv : TEXCOORD0; };
            struct Pixel { float4 clip : SV_POSITION; float2 uv : TEXCOORD0; };
            Pixel Vert(VertIn v)
            {
                Pixel o;
                o.clip = UnityObjectToClipPos(v.position);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                return o;
            }
            half4 Frag(Pixel i) : SV_Target
            {
                float2 flowing = i.uv - float2(_Time.y * _Speed, 0);
                return tex2Dgrad(_MainTex, frac(flowing), ddx(flowing), ddy(flowing)) * _Color;
            }
            ENDCG
        }
    }
}
