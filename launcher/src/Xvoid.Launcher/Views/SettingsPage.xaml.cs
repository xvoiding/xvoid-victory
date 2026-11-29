using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Xvoid.Launcher.ViewModels;

namespace Xvoid.Launcher.Views;

public partial class SettingsPage : UserControl
{
    public SettingsPage()
    {
        InitializeComponent();
        // The game's own menu edits the keys file too, so look at it again whenever this page comes into view.
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true && Keys is { } keys) keys.Reload();
        };
        // A key box waiting for a key takes the next key or mouse button, whatever has the focus.
        PreviewKeyDown += OnKeyDown;
        PreviewMouseDown += OnMouseDown;
    }

    KeysViewModel? Keys => (DataContext as SettingsViewModel)?.Keys;

    void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (Keys is not { IsListening: true } keys) return;
        var key = e.Key switch { Key.System => e.SystemKey, Key.ImeProcessed => e.ImeProcessedKey, _ => e.Key };
        if (key == Key.None) return;
        e.Handled = true;
        keys.Hear(key == Key.Escape ? 0x1B : KeyInterop.VirtualKeyFromKey(key));
    }

    void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (Keys is not { IsListening: true } keys) return;
        int vk;
        switch (e.ChangedButton)
        {
            case MouseButton.Left:
                // A click on the waiting box itself is the left mouse button; a click anywhere else is just a click.
                if (SlotUnder(e.OriginalSource as DependencyObject) is { IsListening: true }) vk = 0x01;
                else return;
                break;
            case MouseButton.Right: vk = 0x02; break;
            case MouseButton.Middle: vk = 0x04; break;
            case MouseButton.XButton1: vk = 0x05; break;
            case MouseButton.XButton2: vk = 0x06; break;
            default: return;
        }
        e.Handled = true;
        keys.Hear(vk);
    }

    static KeySlot? SlotUnder(DependencyObject? at)
    {
        while (at is not null)
        {
            if (at is FrameworkElement { DataContext: KeySlot slot }) return slot;
            at = at is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
        }
        return null;
    }
}
