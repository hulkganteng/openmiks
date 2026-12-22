sampler2D input : register(s0);
float4 keyColor : register(c0);
float similarity : register(c1);
float smoothness : register(c2);
float spillSuppression : register(c3);

float2 rgbToCbCr(float3 c)
{
    float cb = -0.168736 * c.r - 0.331264 * c.g + 0.500000 * c.b;
    float cr =  0.500000 * c.r - 0.418688 * c.g - 0.081312 * c.b;
    return float2(cb, cr);
}

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float4 src = tex2D(input, uv);
    if (src.a <= 0.0001) return float4(0.0, 0.0, 0.0, 0.0);

    // WPF ShaderEffect inputs are premultiplied alpha; un-premultiply before keying
    float3 rgb = src.rgb / src.a;

    // Chroma distance in YCbCr (robust to green/blue screen lighting & shadows)
    float2 pixelChroma = rgbToCbCr(rgb);
    float2 keyChroma = rgbToCbCr(keyColor.rgb);
    float dist = length(pixelChroma - keyChroma);

    // Scale UI sliders (0.05..0.90) to CbCr chroma distance range and guard zero smoothness
    float edge0 = similarity * 0.55;
    float edge1 = edge0 + max(smoothness * 0.55, 0.002);
    float alpha = smoothstep(edge0, edge1, dist);

    // Spill suppression (green screen or blue screen based on keyColor)
    if (spillSuppression > 0.0)
    {
        if (keyColor.g >= keyColor.b)
        {
            float maxRB = max(rgb.r, rgb.b);
            if (rgb.g > maxRB)
            {
                rgb.g = lerp(rgb.g, maxRB, spillSuppression);
            }
        }
        else
        {
            float maxRG = max(rgb.r, rgb.g);
            if (rgb.b > maxRG)
            {
                rgb.b = lerp(rgb.b, maxRG, spillSuppression);
            }
        }
    }

    // Re-premultiply RGB by final alpha for WPF PBGRA32 compositing
    float outA = src.a * alpha;
    return float4(rgb * outA, outA);
}
