using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace DynamicIsland;

public class CommandBar : Window
{
    readonly TextBox box = new();
    readonly ListBox list = new();
    readonly TextBlock msg = new();
    readonly CommandService svc;
    bool busy;

    public CommandBar(CommandService s, string hotkey)
    {
        svc = s;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        Topmost = true; ShowInTaskbar = false; ResizeMode = ResizeMode.NoResize;
        Width = 700; SizeToContent = SizeToContent.Height; WindowStartupLocation = WindowStartupLocation.Manual;
        Left = SystemParameters.WorkArea.Left + (SystemParameters.WorkArea.Width - Width) / 2; Top = 0;

        var dim = new SolidColorBrush(Color.FromRgb(0x7C, 0x81, 0x96));
        var shape = new System.Windows.Shapes.Path { Fill = new SolidColorBrush(Color.FromRgb(8, 8, 11)) };
        var inner = new Grid { Margin = new Thickness(ShapeHelper.F, 0, ShapeHelper.F, 0) };
        var root = new Grid(); root.Children.Add(shape); root.Children.Add(inner);
        root.SizeChanged += (_, e) =>
        {
            shape.Data = ShapeHelper.Outer(e.NewSize.Width, e.NewSize.Height);
            inner.Clip = ShapeHelper.Inner(e.NewSize.Width, e.NewSize.Height);
        };
        Content = root;
        TextElement.SetFontFamily(this, new FontFamily("Segoe UI Variable Text, Segoe UI"));
        TextElement.SetForeground(this, Brushes.White);

        var header = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var glyph = new TextBlock { Text = "⌕", FontSize = 24, Foreground = dim, VerticalAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Segoe UI Symbol") };
        box.FontSize = 20; box.Foreground = Brushes.White; box.CaretBrush = Brushes.White; box.Background = Brushes.Transparent;
        box.BorderThickness = new Thickness(0); box.Margin = new Thickness(10, 0, 10, 0); box.Padding = new Thickness(4, 6, 4, 6);
        Grid.SetColumn(box, 1);
        var badge = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x1A, 255, 255, 255)), CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 4, 9, 4), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = hotkey, FontSize = 12, Foreground = dim, FontFamily = new FontFamily("Consolas") }
        };
        Grid.SetColumn(badge, 2);
        header.Children.Add(glyph); header.Children.Add(box); header.Children.Add(badge);

        list.Background = Brushes.Transparent; list.BorderThickness = new Thickness(0); list.MaxHeight = 320; list.Margin = new Thickness(0, 6, 0, 0);
        list.ItemTemplate = (DataTemplate)XamlReader.Parse(
            "<DataTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">" +
            "<Grid Margin=\"2,5\"><Grid.ColumnDefinitions><ColumnDefinition Width=\"36\"/><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"Auto\"/></Grid.ColumnDefinitions>" +
            "<TextBlock Text=\"{Binding Icon}\" FontSize=\"17\" Foreground=\"#E4E6F0\" VerticalAlignment=\"Center\" FontFamily=\"Segoe UI Emoji, Segoe UI\"/>" +
            "<TextBlock Grid.Column=\"1\" Text=\"{Binding Title}\" FontSize=\"15\" Foreground=\"White\" TextTrimming=\"CharacterEllipsis\" VerticalAlignment=\"Center\"/>" +
            "<TextBlock Grid.Column=\"2\" Text=\"{Binding Hint}\" FontSize=\"12\" Foreground=\"#7C8196\" VerticalAlignment=\"Center\" Margin=\"14,0,0,0\"/></Grid></DataTemplate>");
        msg.Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xAA, 0xAA)); msg.FontSize = 12; msg.TextWrapping = TextWrapping.Wrap; msg.Margin = new Thickness(4, 6, 0, 0);

        var stack = new StackPanel { Margin = new Thickness(18, 16, 18, 16) };
        stack.Children.Add(header); stack.Children.Add(list); stack.Children.Add(msg);
        inner.Children.Add(stack);

        box.TextChanged += (_, _) => Refresh();
        PreviewKeyDown += OnKey;
        list.PreviewMouseLeftButtonUp += (_, e) => { if (list.SelectedItem is CmdItem && e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(list, d) != null) RunSelected(); };
        Deactivated += (_, _) => { if (!busy) Close(); };
        Loaded += (_, _) => { Activate(); box.Focus(); Refresh(); };
    }

    void Refresh()
    {
        var items = svc.Items(box.Text);
        list.ItemsSource = items;
        list.SelectedIndex = items.Count > 0 ? 0 : -1;
        msg.Text = "";
    }

    void RunSelected()
    {
        busy = true;
        string? err;
        try { err = list.SelectedItem is CmdItem it ? it.Run() : svc.Execute(box.Text); }
        finally { busy = false; }
        if (err == null) Close(); else msg.Text = err;
    }

    void OnKey(object s, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        else if (e.Key == Key.Down && list.Items.Count > 0) { list.SelectedIndex = Math.Min(list.Items.Count - 1, list.SelectedIndex + 1); list.ScrollIntoView(list.SelectedItem); e.Handled = true; }
        else if (e.Key == Key.Up && list.Items.Count > 0) { list.SelectedIndex = Math.Max(0, list.SelectedIndex - 1); list.ScrollIntoView(list.SelectedItem); e.Handled = true; }
        else if (e.Key == Key.Enter) { e.Handled = true; RunSelected(); }
    }
}
