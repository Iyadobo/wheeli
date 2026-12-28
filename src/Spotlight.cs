using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

/// Draws the blurred, darkened screen with one continuous pool of light around the wheel.
/// Everything is worked out per pixel at full precision, then rounded with a grain finer than
/// one brightness step. Stacked gradients round separately, which shows up as rings.
sealed class Spotlight : ShaderEffect
{
    const string Code = """
        sampler2D nearBlur : register(s0);
        sampler2D farBlur  : register(s1);
        float2 size   : register(c0);
        float2 centre : register(c1);
        float4 light  : register(c2);   // darkness by the wheel, darkness far away, glow, reach
        float  scale  : register(c3);
        float4 tint   : register(c4);   // colour of the picked app, black for none
        float2 lamp   : register(c5);   // where that colour shines from
        float  zoom   : register(c6);
        float4 tint2  : register(c7);   // colour right of the lamp; tint is the left

        float4 main(float2 uv : TEXCOORD) : COLOR
        {
            float2 away = (uv * size - centre) / light.w;
            float d = dot(away, away);
            float pool = exp(-0.5 * d);
            float2 at = (centre + (uv * size - centre) / zoom) / size;
            float2 fromLamp = (uv * size - lamp) / 190;
            float3 c = lerp(tex2D(farBlur, at).rgb, tex2D(nearBlur, at).rgb, exp(-0.35 * d));
            c *= 1 - lerp(light.y, light.x, pool);
            c += (1 - c) * light.z * pool;
            float3 shine = lerp(tint.rgb, tint2.rgb, smoothstep(-300, 300, uv.x * size.x - lamp.x));
            c += (1 - c) * shine * 0.34 * exp(-0.5 * dot(fromLamp, fromLamp));
            float2 p = floor(uv * size * scale);
            float grain = frac(52.9829189 * frac(dot(p, float2(0.06711056, 0.00583715)))) - 0.5;
            return float4(c + grain / 255, 1);
        }
        """;

    static readonly PixelShader Compiled = Compile();

    static readonly DependencyProperty NearProperty = RegisterPixelShaderSamplerProperty("Near", typeof(Spotlight), 0, SamplingMode.Bilinear);
    static readonly DependencyProperty FarProperty = RegisterPixelShaderSamplerProperty("Far", typeof(Spotlight), 1, SamplingMode.Bilinear);
    static readonly DependencyProperty SizeProperty = Constant("Size", new Point(1, 1), 0);
    static readonly DependencyProperty CentreProperty = Constant("Centre", new Point(), 1);
    static readonly DependencyProperty LightProperty = Constant("Light", new System.Windows.Media.Media3D.Point4D(), 2);
    static readonly DependencyProperty ScaleProperty = Constant("Scale", 1.0, 3);

    public static readonly DependencyProperty TintProperty = Constant("Tint", Colors.Black, 4);
    public static readonly DependencyProperty LampProperty = Constant("Lamp", new Point(), 5);
    public static readonly DependencyProperty ZoomProperty = Constant("Zoom", 1.0, 6);
    public static readonly DependencyProperty Tint2Property = Constant("Tint2", Colors.Black, 7);

    static DependencyProperty Constant(string name, object start, int register) =>
        DependencyProperty.Register(name, start.GetType(), typeof(Spotlight), new UIPropertyMetadata(start, PixelShaderConstantCallback(register)));

    public Spotlight(double nearDark, double farDark, double glow, double reach)
    {
        PixelShader = Compiled;
        SetValue(LightProperty, new System.Windows.Media.Media3D.Point4D(nearDark, farDark, glow, reach));
        foreach (var p in new[] { NearProperty, FarProperty, SizeProperty, CentreProperty, LightProperty, ScaleProperty, TintProperty, LampProperty, ZoomProperty, Tint2Property }) UpdateShaderValue(p);
    }

    public void Show(BitmapSource? near, BitmapSource? far, Size size, Point centre, double scale)
    {
        SetValue(NearProperty, near is null ? null : new ImageBrush(near));
        SetValue(FarProperty, far is null ? null : new ImageBrush(far));
        SetValue(SizeProperty, new Point(size.Width, size.Height));
        SetValue(CentreProperty, centre);
        SetValue(ScaleProperty, scale);
    }

    static PixelShader Compile()
    {
        byte[] source = Encoding.ASCII.GetBytes(Code);
        int result = D3DCompile(source, source.Length, null, 0, 0, "main", "ps_3_0", 0, 0, out var code, out var errors);
        if (result < 0) throw new InvalidOperationException(errors is null ? $"Shader error {result:X}" : Encoding.ASCII.GetString(Read(errors)));
        var shader = new PixelShader { ShaderRenderMode = ShaderRenderMode.HardwareOnly };
        shader.SetStreamSource(new MemoryStream(Read(code!)));
        shader.Freeze();
        return shader;
    }

    static byte[] Read(IBlob blob)
    {
        var bytes = new byte[blob.GetBufferSize()];
        Marshal.Copy(blob.GetBufferPointer(), bytes, 0, bytes.Length);
        return bytes;
    }

    [ComImport, Guid("8BA5FB08-5195-40E2-AC58-0D989C3A0102"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IBlob
    {
        [PreserveSig] nint GetBufferPointer();
        [PreserveSig] nint GetBufferSize();
    }

    [DllImport("d3dcompiler_47.dll")]
    static extern int D3DCompile(byte[] source, nint length, [MarshalAs(UnmanagedType.LPStr)] string? name, nint defines, nint include,
        [MarshalAs(UnmanagedType.LPStr)] string entry, [MarshalAs(UnmanagedType.LPStr)] string target, uint flags, uint effectFlags, out IBlob? code, out IBlob? errors);
}
