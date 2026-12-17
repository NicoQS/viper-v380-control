using System.Windows;
using System.Windows.Controls;
using ViperV380.Core.Localization;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;

namespace ViperV380.App;

internal static class PromptDialog
{
    public static string? Show(Window owner, string title, string prompt, string initialValue = "")
    {
        var win = new Window
        {
            Title = title,
            Owner = owner,
            Width = 400,
            MinHeight = 165,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Background = (Brush)System.Windows.Application.Current.Resources["BgPanelBrush"],
            WindowStyle = WindowStyle.ToolWindow
        };

        var root = new StackPanel { Margin = new Thickness(18) };
        root.Children.Add(new TextBlock
        {
            Text = prompt,
            Margin = new Thickness(0, 0, 0, 10),
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap
        });

        var input = new TextBox
        {
            Text = initialValue,
            Margin = new Thickness(0, 0, 0, 16)
        };
        input.SelectAll();
        root.Children.Add(input);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right
        };

        var cancelBtn = new Button
        {
            Content = AppStrings.T("DialogCancel"),
            Style = (Style)System.Windows.Application.Current.Resources["ModernButton"],
            IsCancel = true,
            Margin = new Thickness(0, 0, 8, 0),
            Width = 92
        };

        var okBtn = new Button
        {
            Content = AppStrings.T("DialogSave"),
            Style = (Style)System.Windows.Application.Current.Resources["AccentButton"],
            IsDefault = true,
            Width = 92
        };
        okBtn.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(input.Text))
            {
                win.DialogResult = true;
            }
        };

        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(okBtn);
        root.Children.Add(buttons);
        win.Content = root;
        win.Loaded += (_, _) => input.Focus();

        return win.ShowDialog() == true ? input.Text.Trim() : null;
    }
}
