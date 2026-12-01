using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

internal static class DockWidgetPane {
    internal static TextBlock Text(DockTheme theme,string label) {
        return new TextBlock{Text=label,Foreground=DockTheme.Solid(theme.Accent),TextWrapping=TextWrapping.Wrap};
    }

    internal static Button Action(DockTheme theme,string label) {
        var button=new Button{Content=label,Foreground=DockTheme.Solid(theme.Accent),Cursor=Cursors.Hand};
        var border=new FrameworkElementFactory(typeof(Border),"Surface");
        border.SetValue(Border.BackgroundProperty,Brushes.Transparent);
        border.SetValue(Border.CornerRadiusProperty,new CornerRadius(8));
        border.SetValue(Border.PaddingProperty,new Thickness(9,6,9,6));
        var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
        border.AppendChild(presenter);
        var template=new ControlTemplate(typeof(Button)){VisualTree=border};
        foreach(var property in new[]{UIElement.IsMouseOverProperty,UIElement.IsKeyboardFocusedProperty}) {
            var hover=new Trigger{Property=property,Value=true};
            hover.Setters.Add(new Setter(Border.BackgroundProperty,theme.Divider,"Surface"));
            template.Triggers.Add(hover);
        }
        button.Template=template;
        return button;
    }
}

internal sealed class DockVolumePane : IDisposable {
    readonly IDockAudio audio;
    readonly Slider slider;
    readonly Button mute;
    readonly TextBlock reading;
    bool updating,unavailable;

    public StackPanel Surface {get;private set;}

    public DockVolumePane(DockTheme theme,IDockAudio audio) {
        this.audio=audio;
        Surface=new StackPanel{Width=240};
        var heading=DockWidgetPane.Text(theme,"Громкость");
        heading.FontWeight=FontWeights.SemiBold;
        Surface.Children.Add(heading);
        var row=new DockPanel{Margin=new Thickness(0,8,0,6)};
        reading=DockWidgetPane.Text(theme,"");
        reading.Width=44;
        reading.TextAlignment=TextAlignment.Right;
        DockPanel.SetDock(reading,Dock.Right);
        row.Children.Add(reading);
        slider=new Slider{Minimum=0,Maximum=100,SmallChange=1,LargeChange=5,IsSnapToTickEnabled=true,TickFrequency=1,IsMoveToPointEnabled=true,
            VerticalAlignment=VerticalAlignment.Center};
        AutomationProperties.SetName(slider,"Общая громкость");
        row.Children.Add(slider);
        Surface.Children.Add(row);
        mute=DockWidgetPane.Action(theme,"Без звука");
        mute.HorizontalAlignment=HorizontalAlignment.Left;
        Surface.Children.Add(mute);
        slider.ValueChanged+=(s,e)=>Change(()=>audio.Level=e.NewValue/100);
        mute.Click+=(s,e)=>Change(()=>audio.Muted=!audio.Muted);
        Refresh();
    }

    void Change(Action change) {
        if(updating || unavailable)return;
        try {
            change();
            Refresh();
        } catch(COMException) {ShowUnavailable();}
    }

    public void Refresh() {
        if(unavailable)return;
        updating=true;
        try {
            int value=(int)Math.Round(audio.Level*100);
            bool muted=audio.Muted;
            slider.Value=value;
            reading.Text=value+"%";
            mute.Content=muted ? "Включить звук" : "Без звука";
        } catch(COMException) {ShowUnavailable();}
        finally {updating=false;}
    }

    void ShowUnavailable() {
        unavailable=true;
        slider.IsEnabled=false;
        mute.IsEnabled=false;
        reading.Text="—";
        slider.ToolTip="Устройство вывода недоступно.";
    }

    public void Dispose() {audio.Dispose();}
}