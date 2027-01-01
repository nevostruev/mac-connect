using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

internal sealed class DesktopSharpen : ShaderEffect
{
    static readonly DependencyProperty InputProperty =
        RegisterPixelShaderSamplerProperty("Input",typeof(DesktopSharpen),0,SamplingMode.NearestNeighbor);

    public DesktopSharpen() : this(ShaderRenderMode.HardwareOnly) { }

    internal DesktopSharpen(ShaderRenderMode mode)
    {
        using var code=typeof(DesktopSharpen).Assembly.GetManifestResourceStream("MacConnect.Sharpen.ps")!;
        var shader=new PixelShader { ShaderRenderMode=mode };
        shader.SetStreamSource(code);
        shader.Freeze();
        PixelShader=shader;
        DdxUvDdyUvRegisterIndex=0;
        UpdateShaderValue(InputProperty);
    }
}
