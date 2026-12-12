using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Brush = System.Windows.Media.Brush;

namespace CodexDreamSkin.Manager;

internal readonly record struct PreviewEffects(int Blur, int Brightness, int Contrast, int Saturation, int Dim, bool Flip)
{
  public static PreviewEffects Default => new(0, 100, 100, 100, 0, false);
  public bool HasGrade => Brightness != 100 || Contrast != 100 || Saturation != 100 || Dim != 0;
  internal static PreviewEffects Read(IReadOnlyDictionary<string, int> values) => new(
    Math.Clamp(values.GetValueOrDefault("effect-blur"), 0, 24),
    Math.Clamp(values.GetValueOrDefault("effect-brightness", 100), 25, 175),
    Math.Clamp(values.GetValueOrDefault("effect-contrast", 100), 50, 150),
    Math.Clamp(values.GetValueOrDefault("effect-saturation", 100), 0, 200),
    Math.Clamp(values.GetValueOrDefault("effect-dim"), 0, 80),
    values.GetValueOrDefault("effect-flip") == 1);
}

// One pass on the preview viewport, in the same order as setStudioEffects in
// runtime/renderer-inject.js. The default settings do not install an effect.
// Compiled once with D3DCompile /T ps_2_0 /E main /O3 from the following HLSL.
// No external shader file, startup compiler or third-party DLL is required.
/*
sampler2D image : register(s0);
float4 grade : register(c0);
float4 main(float2 uv : TEXCOORD) : COLOR
{
  float4 pixel = tex2D(image, uv);
  float3 color = saturate((saturate(pixel.rgb * grade.x) - .5) * grade.y + .5);
  float luma = dot(color, float3(.213, .715, .072));
  return float4(min(pixel.a, saturate(lerp(luma.xxx, color, grade.z))), pixel.a);
}
*/
internal sealed class StudioGradeEffect : ShaderEffect
{
  private const string Bytecode =
    "AAL///7/KgBDVEFCHAAAAHsAAAAAAv//AgAAABwAAAAAgQAAdAAAAEQAAAACAAAAAQACAEwAAAAAAAAAXAAAAAMAAAABAAIAZAAA" +
    "AAAAAABncmFkZQCrqwEAAwABAAQAAQAAAAAAAABpbWFnZQCrqwQADAABAAEAAQAAAAAAAABwc18yXzAATWljcm9zb2Z0IChSKSBI" +
    "TFNMIFNoYWRlciBDb21waWxlciAxMC4xAKtRAAAFAQAPoAAAAL8AAAA/AAAAAAAAAABRAAAFAgAPoKwcWj49Cjc/vHSTPQAAAAAf" +
    "AAACAAAAgAAAA7AfAAACAAAAkAAID6BCAAADAAAPgAAA5LAACOSgBQAAAwAAF4AAAOSAAAAAoAIAAAMAAAeAAADkgAEAAKABAAAC" +
    "AQAIgAAAVaAEAAAEAAAXgAAA5IABAP+AAQBVoAgAAAMBAAGAAADkgAIA5KASAAAEAgAXgAAAqqAAAOSAAQAAgAoAAAMBAAeAAgDk" +
    "gAAA/4ABAAACAQAIgAAA/4ABAAACAAgPgAEA5ID//wAA";
  private static readonly PixelShader? Shader = LoadShader();

  internal static bool Supported => Shader is not null;
  private static PixelShader? LoadShader()
  {
    try
    {
      using var source = new MemoryStream(Convert.FromBase64String(Bytecode), writable: false);
      var pixel = new PixelShader();
      pixel.SetStreamSource(source);
      pixel.Freeze();
      return pixel;
    }
    catch (Exception error) when (error is InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.COMException)
    {
      return null;
    }
  }

  public static readonly DependencyProperty InputProperty =
    RegisterPixelShaderSamplerProperty(nameof(Input), typeof(StudioGradeEffect), 0);
  public static readonly DependencyProperty GradeProperty = DependencyProperty.Register(nameof(Grade),
    typeof(System.Windows.Media.Media3D.Point3D), typeof(StudioGradeEffect),
    new UIPropertyMetadata(new System.Windows.Media.Media3D.Point3D(1, 1, 1), PixelShaderConstantCallback(0)));

  public Brush Input { get => (Brush)GetValue(InputProperty); set => SetValue(InputProperty, value); }
  public System.Windows.Media.Media3D.Point3D Grade
  {
    get => (System.Windows.Media.Media3D.Point3D)GetValue(GradeProperty);
    set => SetValue(GradeProperty, value);
  }

  public StudioGradeEffect()
  {
    PixelShader = Shader!;
    UpdateShaderValue(InputProperty);
    UpdateShaderValue(GradeProperty);
  }

  internal void Set(PreviewEffects effects) => Grade = new(
    effects.Brightness / 100d * (1 - effects.Dim / 100d),
    effects.Contrast / 100d, effects.Saturation / 100d);
}
