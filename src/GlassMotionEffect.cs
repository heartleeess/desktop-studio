using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using System.Windows.Media.Effects;

internal sealed class GlassMotionEffect : ShaderEffect {
    public static readonly DependencyProperty InputProperty =
        RegisterPixelShaderSamplerProperty("Input", typeof(GlassMotionEffect), 0, SamplingMode.Bilinear);
    public static readonly DependencyProperty FocusProperty =
        DependencyProperty.Register("Focus", typeof(Point), typeof(GlassMotionEffect),
            new UIPropertyMetadata(new Point(.5, .5), PixelShaderConstantCallback(0)));
    public static readonly DependencyProperty ActivityProperty =
        DependencyProperty.Register("Activity", typeof(double), typeof(GlassMotionEffect),
            new UIPropertyMetadata(0.0, PixelShaderConstantCallback(1)));
    public static readonly DependencyProperty BoundsProperty =
        DependencyProperty.Register("Bounds", typeof(Point), typeof(GlassMotionEffect),
            new UIPropertyMetadata(new Point(128, 128), PixelShaderConstantCallback(2)));

    public Brush Input {
        get { return (Brush)GetValue(InputProperty); }
        set { SetValue(InputProperty, value); }
    }
    public Point Focus {
        get { return (Point)GetValue(FocusProperty); }
        set { SetValue(FocusProperty, value); }
    }
    public double Activity {
        get { return (double)GetValue(ActivityProperty); }
        set { SetValue(ActivityProperty, value); }
    }
    public Point Bounds {
        get { return (Point)GetValue(BoundsProperty); }
        set { SetValue(BoundsProperty, value); }
    }

    static readonly Lazy<PixelShader> acceleratedShader =
        new Lazy<PixelShader>(() => LoadShader(ShaderRenderMode.Auto));

    internal GlassMotionEffect(ShaderRenderMode mode) {
        PixelShader = mode == ShaderRenderMode.Auto ? acceleratedShader.Value : LoadShader(mode);
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(FocusProperty);
        UpdateShaderValue(ActivityProperty);
        UpdateShaderValue(BoundsProperty);
    }

    static PixelShader LoadShader(ShaderRenderMode mode) {
        var shader = new PixelShader { ShaderRenderMode = mode };
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("GlassMotion.ps")) {
            if (stream == null) throw new InvalidOperationException("Missing glass shader.");
            shader.SetStreamSource(stream);
        }
        shader.Freeze();
        return shader;
    }
    internal static void CheckMotion() {
        const int size=128;
        var checker=new DrawingVisual();
        using(var drawing=checker.RenderOpen()) {
            drawing.DrawRectangle(Brushes.DarkSlateBlue,null,new Rect(0,0,size,size));
            for(int x=0;x<size;x+=16)
                drawing.DrawRectangle(Brushes.SkyBlue,null,new Rect(x,0,8,size));
        }
        var source=new RenderTargetBitmap(size,size,96,96,PixelFormats.Pbgra32);
        source.Render(checker);
        var effect=new GlassMotionEffect(System.Windows.Media.Effects.ShaderRenderMode.SoftwareOnly);
        var image=new Image{Source=source,Effect=effect};
        image.Measure(new Size(size,size));
        image.Arrange(new Rect(0,0,size,size));

        effect.Activity=1;
        var left=ReadMotionPixels(image,effect,new Point(.25,.5),size);
        var right=ReadMotionPixels(image,effect,new Point(.75,.5),size);
        effect.Activity=0;
        var baseline=ReadMotionPixels(image,effect,new Point(.25,.5),size);
        if(MotionDifference(left,baseline,size,28,56)<200 ||
           MotionDifference(right,baseline,size,72,100)<200 ||
           MotionDifference(left,baseline,size,80,100)>28 ||
           MotionDifference(right,baseline,size,28,48)>28)
            throw new InvalidOperationException("The glass shader did not move with its focal point.");
    }

    static byte[] ReadMotionPixels(Image image,GlassMotionEffect effect,Point focus,int size) {
        effect.Focus=focus;
        image.UpdateLayout();
        var target=new RenderTargetBitmap(size,size,96,96,PixelFormats.Pbgra32);
        target.Render(image);
        var pixels=new byte[size*size*4];
        target.CopyPixels(pixels,size*4,0);
        return pixels;
    }

    static int MotionDifference(byte[] a,byte[] b,int size,int start,int end) {
        int sum=0;
        for(int x=start;x<end;x++) {
            int pixel=(size*(size/2)+x)*4;
            for(int channel=0;channel<3;channel++)sum+=Math.Abs(a[pixel+channel]-b[pixel+channel]);
        }
        return sum;
    }

}
