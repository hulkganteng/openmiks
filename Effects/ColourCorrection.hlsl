// vMix-style colour correction: gamma, contrast, brightness, then hue rotation and saturation
// in YIQ space. ps_2_0 so it also runs in WPF's software renderer (Program frame grab).
// Hue's cos/sin are computed on the CPU to stay inside the ps_2_0 instruction budget.
// Compile: fxc /T ps_2_0 /E main /Fo ColourCorrection.ps ColourCorrection.hlsl
sampler2D input : register(s0);
float brightness : register(c0); // -1..1, added
float contrast : register(c1);   // 0..2, around mid grey
float saturation : register(c2); // 0..2, 0 = greyscale
float hueCos : register(c3);     // cos(hue)
float hueSin : register(c4);     // sin(hue)
float invGamma : register(c5);   // 1 / gamma

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float4 c = tex2D(input, uv);
    float a = max(c.a, 0.0001);
    float3 rgb = c.rgb / a; // WPF hands over premultiplied colour

    rgb = pow(max(rgb, 0.0001), invGamma);
    rgb = (rgb - 0.5) * contrast + 0.5 + brightness;

    float y = dot(rgb, float3(0.299, 0.587, 0.114));
    float i = dot(rgb, float3(0.596, -0.274, -0.322));
    float q = dot(rgb, float3(0.211, -0.523, 0.312));
    float i2 = (i * hueCos - q * hueSin) * saturation;
    float q2 = (i * hueSin + q * hueCos) * saturation;

    rgb.r = y + 0.956 * i2 + 0.621 * q2;
    rgb.g = y - 0.272 * i2 - 0.647 * q2;
    rgb.b = y - 1.106 * i2 + 1.703 * q2;

    return float4(saturate(rgb) * c.a, c.a);
}
