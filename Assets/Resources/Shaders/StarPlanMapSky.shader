Shader "StarPlan/Map Panorama"
{
    Properties { [MainTexture] _MainTex ("Equirectangular panorama", 2D) = "black" {} }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off
        ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            struct Pixel { float4 clip : SV_POSITION; float3 direction : TEXCOORD0; };
            Pixel Vert(float4 vertex : POSITION)
            {
                Pixel o;
                o.clip = UnityObjectToClipPos(vertex);
                o.direction = vertex.xyz;
                return o;
            }
            half4 Frag(Pixel i) : SV_Target
            {
                float3 direction = normalize(i.direction);
                float azimuth = atan2(direction.x, direction.z);
                float elevation = asin(clamp(direction.y, -1, 1));
                float2 uv = float2(azimuth / (2 * UNITY_PI), elevation / UNITY_PI) + .5;
                return half4(tex2D(_MainTex, uv).rgb, 1);
            }
            ENDCG
        }
    }
}
