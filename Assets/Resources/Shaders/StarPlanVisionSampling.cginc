#ifndef STAR_PLAN_VISION_SAMPLING
#define STAR_PLAN_VISION_SAMPLING

half3 SampleTeamVision(sampler2D field, float2 uv, float2 worldToUV)
{
    float2 distance = worldToUV * .55;
    half3 center = tex2D(field, uv).rgb;
    // The bilinear mask has a roughly 1.5-metre transition after this world-space filter.
    half3 adjacent = tex2D(field, uv + float2(distance.x, 0)).rgb +
                     tex2D(field, uv - float2(distance.x, 0)).rgb +
                     tex2D(field, uv + float2(0, distance.y)).rgb +
                     tex2D(field, uv - float2(0, distance.y)).rgb;
    return center * .36 + adjacent * .16;
}

half4 TeamVisionTint(half3 mask)
{
    half dark = lerp(.55, .32, mask.b) * (1 - mask.r);
    half grass = mask.g * lerp(.06, .22, mask.r);
    half3 color = lerp(half3(11, 18, 48) / 255.0, half3(.10, .31, .22), mask.g * mask.r * .7);
    return half4(color, saturate(dark + grass));
}

#endif
