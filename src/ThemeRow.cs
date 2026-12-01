using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

internal static class ThemeRow {
    public static Button Create(string title,string description,FrameworkElement preview,string name=null) {
        var card=new Grid{Margin=new Thickness(2,1,2,1)};
        card.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        card.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var labels=new StackPanel{Margin=new Thickness(0,0,10,0),VerticalAlignment=VerticalAlignment.Center};
        labels.Children.Add(new TextBlock{Text=title,FontSize=14,FontWeight=FontWeights.SemiBold});
        labels.Children.Add(new TextBlock{Text=description,FontSize=11,TextWrapping=TextWrapping.Wrap,
            FontWeight=FontWeights.Normal,Margin=new Thickness(0,2,0,0)});
        card.Children.Add(labels);
        Grid.SetColumn(preview,1);
        card.Children.Add(preview);
        var button=new Button{Content=card,HorizontalContentAlignment=HorizontalAlignment.Stretch,
            Padding=new Thickness(10,6,10,6),Margin=new Thickness(0,0,0,6)};
        AutomationProperties.SetName(button,name ?? title);
        return button;
    }

    public static void SetSelected(Button button,bool selected) {
        button.SetResourceReference(Control.BackgroundProperty,selected ? "Accent" : "Control");
        button.SetResourceReference(Control.ForegroundProperty,selected ? "OnAccent" : "Ink");
        AutomationProperties.SetItemStatus(button,selected ? "Выбрана" : "");
    }
}
