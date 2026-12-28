using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using AndroidDeviceExplorer.Core.Localization;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;

namespace AndroidDeviceExplorer.Vsix;

/// <summary>A small themed dialog: a message, one control and a row of buttons.</summary>
internal sealed class PromptDialog : DialogWindow
{
    private int? _answer;

    private PromptDialog(TextProvider texts, string title, string message, Control? control, IReadOnlyList<string> buttons, int cancel)
    {
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ApplyTheme(this, texts);

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        for (var i = 0; i < buttons.Count; i++)
        {
            var index = i;
            var button = new Button { Content = buttons[i], Margin = new Thickness(8, 0, 0, 0), IsDefault = i == 0, IsCancel = i == cancel };
            button.Click += (_, _) =>
            {
                _answer = index;
                DialogResult = true;
            };
            row.Children.Add(button);
        }

        var content = new StackPanel { Margin = new Thickness(16), Width = 380 };
        content.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        if (control is not null)
        {
            AutomationProperties.SetName(control, message);
            content.Children.Add(control);
        }

        row.Margin = new Thickness(0, 16, 0, 0);
        content.Children.Add(row);
        Content = content;
        Loaded += (_, _) => (control as TextBox ?? (Control)row.Children.OfType<Button>().First()).Focus();
    }

    /// <summary>Returns the index of the button, or null when the dialog was closed.</summary>
    public static int? Show(
        TextProvider texts, string title, string message, Control? control, IReadOnlyList<string> buttons, int cancel)
    {
        var dialog = new PromptDialog(texts, title, message, control, buttons, cancel);
        dialog.ShowModal();
        return dialog._answer;
    }

    /// <summary>Gives a dialog Visual Studio's colors and the reading direction of the language.</summary>
    internal static void ApplyTheme(DialogWindow dialog, TextProvider texts)
    {
        dialog.Resources.MergedDictionaries.Add(
            (ResourceDictionary)Application.Current.FindResource(VsResourceKeys.ThemedDialogDefaultStylesKey));
        dialog.SetResourceReference(BackgroundProperty, ThemedDialogColors.WindowPanelBrushKey);
        dialog.SetResourceReference(ForegroundProperty, ThemedDialogColors.WindowPanelTextBrushKey);
        dialog.FlowDirection = texts.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
    }
}
