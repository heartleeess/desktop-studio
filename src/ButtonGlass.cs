using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

internal sealed class ButtonGlass {
    readonly Grid clip;
    readonly Grid optics;
    readonly Border texture;
    readonly Border light;
    readonly FrameworkElement backdropRoot;
    readonly ShaderRenderMode? shaderMode;
    readonly double radius;
    readonly RadialGradientBrush reflection=new RadialGradientBrush {
        GradientOrigin=new Point(.5,.5),Center=new Point(.5,.5),RadiusX=.35,RadiusY=.76
    };
    readonly ImageBrush backdrop=new ImageBrush{ViewboxUnits=BrushMappingMode.RelativeToBoundingBox};
    GlassMotionEffect motion;

    internal ButtonGlass(Button button,Grid clip,Grid optics,Border texture,Border light,
        double radius,FrameworkElement backdropRoot=null,ShaderRenderMode? shaderMode=null) {
        this.clip=clip;
        this.optics=optics;
        this.texture=texture;
        this.light=light;
        this.radius=radius;
        this.backdropRoot=backdropRoot;
        this.shaderMode=shaderMode;
        reflection.GradientStops.Add(new GradientStop(Color.FromArgb(117,234,248,255),0));
        reflection.GradientStops.Add(new GradientStop(Color.FromArgb(41,177,222,255),.51));
        reflection.GradientStops.Add(new GradientStop(Color.FromArgb(0,177,222,255),1));
        light.Background=reflection;
        if(texture!=null)texture.Background=backdrop;
        clip.SizeChanged+=(s,e)=>UpdateShape();
        button.MouseEnter+=(s,e)=>{
            if(!SystemParameters.ClientAreaAnimation)return;
            Track(e.GetPosition(clip));
            Fade(1,125);
        };
        button.MouseMove+=(s,e)=>{
            if(SystemParameters.ClientAreaAnimation)Track(e.GetPosition(clip));
        };
        button.MouseLeave+=(s,e)=>Fade(0,185);
        button.Unloaded+=(s,e)=>{
            if(motion!=null)motion.BeginAnimation(GlassMotionEffect.ActivityProperty,null);
            optics.Effect=null;
            light.BeginAnimation(UIElement.OpacityProperty,null);
            light.Opacity=0;
            if(texture!=null)texture.Opacity=0;
        };
        UpdateShape();
    }

    internal static ButtonGlass Attach(Button button,FrameworkElement root,ShaderRenderMode? mode) {
        button.ApplyTemplate();
        if(button.Template==null)return null;
        var clip=button.Template.FindName("glassClip",button) as Grid;
        var optics=button.Template.FindName("glassOptics",button) as Grid;
        var texture=button.Template.FindName("glassTexture",button) as Border;
        var light=button.Template.FindName("glassReflection",button) as Border;
        return clip==null || optics==null || texture==null || light==null ? null :
            new ButtonGlass(button,clip,optics,texture,light,10,root,mode);
    }

    void UpdateShape() {
        double width=clip.ActualWidth,height=clip.ActualHeight;
        if(width<=0 || height<=0)return;
        double rounding=Math.Min(radius,Math.Min(width,height)/2);
        var shape=new RectangleGeometry(new Rect(0,0,width,height),rounding,rounding);
        shape.Freeze();
        clip.Clip=shape;
        reflection.RadiusX=Math.Min(.8,.95*height/width);
        if(motion!=null)motion.Bounds=new Point(width,height);
    }

    internal void Track(Point point) {
        double width=clip.ActualWidth,height=clip.ActualHeight;
        if(width<=0 || height<=0)return;
        var focus=new Point(Math.Max(0,Math.Min(1,point.X/width)),Math.Max(0,Math.Min(1,point.Y/height)));
        reflection.Center=reflection.GradientOrigin=focus;
        if(!shaderMode.HasValue)return;
        if(optics.Effect==null) {
            AlignTexture();
            if(motion==null)motion=new GlassMotionEffect(shaderMode.Value);
            motion.Bounds=new Point(width,height);
            optics.Effect=motion;
        }
        motion.Focus=focus;
    }

    void AlignTexture() {
        var root=backdropRoot as Grid;
        var image=root==null ? null : root.Background as ImageBrush;
        if(image==null || texture==null || !texture.IsDescendantOf(root) ||
           root.ActualWidth<=0 || root.ActualHeight<=0)return;
        var rect=texture.TransformToAncestor(root).TransformBounds(new Rect(texture.RenderSize));
        if(rect.Width<=0 || rect.Height<=0)return;
        backdrop.ImageSource=image.ImageSource;
        backdrop.Viewbox=new Rect(rect.X/root.ActualWidth,rect.Y/root.ActualHeight,
            rect.Width/root.ActualWidth,rect.Height/root.ActualHeight);
    }

    internal void Fade(double target,int milliseconds) {
        if(target==0 && light.Opacity<.001 && optics.Effect==null)return;
        var duration=TimeSpan.FromMilliseconds(milliseconds);
        var easing=new CubicEase{EasingMode=EasingMode.EaseOut};
        light.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(light.Opacity,target,duration){EasingFunction=easing});
        if(texture!=null && motion!=null)
            texture.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(texture.Opacity,target*.83,duration){EasingFunction=easing});
        if(motion==null)return;
        var activity=new DoubleAnimation(motion.Activity,target,duration){EasingFunction=easing};
        if(target==0)activity.Completed+=(s,e)=>{
            if(motion.Activity<=.001)optics.Effect=null;
        };
        motion.BeginAnimation(GlassMotionEffect.ActivityProperty,activity);
    }
}
