using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

internal sealed class DesktopSharpen : ShaderEffect
{
    static readonly DependencyProperty InputProperty =
        RegisterPixelShaderSamplerProperty("Input",typeof(DesktopSharpen),0,SamplingMode.NearestNeighbor);

    static readonly DependencyProperty StrengthProperty=DependencyProperty.Register(
        "Strength",typeof(Point),typeof(DesktopSharpen),
        new UIPropertyMetadata(new Point(.7,.08),PixelShaderConstantCallback(1)));

    internal bool Strong
    {
        get=>((Point)GetValue(StrengthProperty)).X>1;
        set=>SetValue(StrengthProperty,value ? new Point(1.4,.16) : new Point(.7,.08));
    }

    internal DesktopSharpen(ShaderRenderMode mode=ShaderRenderMode.HardwareOnly)
    {
        using var code=typeof(DesktopSharpen).Assembly.GetManifestResourceStream("MacConnect.Sharpen.ps")!;
        var shader=new PixelShader { ShaderRenderMode=mode };
        shader.SetStreamSource(code);
        shader.Freeze();
        PixelShader=shader;
        DdxUvDdyUvRegisterIndex=0;
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(StrengthProperty);
    }
}
