// From the repository root: fxc /T ps_2_0 /E main /Fo src/Assets/Sharpen.ps src/Assets/Sharpen.hlsl
sampler2D desktop : register(s0);
float4 steps : register(c0); // WPF supplies duv/dx and duv/dy in output pixels.
float2 strength : register(c1); // Unsharp mask gain and maximum channel adjustment.

float4 main(float2 uv : TEXCOORD0) : COLOR0
{
    float4 center = tex2D(desktop, uv);
    float3 left  = tex2D(desktop, uv - steps.xy).rgb;
    float3 right = tex2D(desktop, uv + steps.xy).rgb;
    float3 above = tex2D(desktop, uv - steps.zw).rgb;
    float3 below = tex2D(desktop, uv + steps.zw).rgb;

    // Bound the unsharp mask to nearby colors to avoid halos on glyphs.
    float3 low = min(min(left, right), min(above, below));
    float3 high = max(max(left, right), max(above, below));
    float3 detail = center.rgb - 0.25 * (left + right + above + below);
    float3 sharpened = center.rgb + clamp(strength.x * detail, -strength.y, strength.y);
    return float4(clamp(sharpened, min(center.rgb, low), max(center.rgb, high)), center.a);
}
