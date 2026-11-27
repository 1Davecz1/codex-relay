using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using RelayClient.Services;
using Forms = System.Windows.Forms;

namespace RelayClient;

public partial class MainWindow
{
    private GlobalHotkey? focusKey;
    private HwndSource? desktopSource;
    private Forms.NotifyIcon? tray;
    private readonly Queue<string> clips = new();
    private bool listening;
    private bool exitRequested;
    private readonly string preferencesFile = System.IO.Path.Combine(AppPaths.Root, "RelayClient", "cache", "desktop.json");
    private record DesktopOptions(string Title, bool MinimizeToTray);

    private void LoadDesktopOptions()
    {
        var options = new DesktopOptions("Relay Client", false);
        try {
            if (System.IO.File.Exists(preferencesFile))
                options = System.Text.Json.JsonSerializer.Deserialize<DesktopOptions>(System.IO.File.ReadAllText(preferencesFile)) ?? options;
        } catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        TitlePicker.ItemsSource = new[] { "Relay Client", "Document1 - Notepad++", "Visual Studio 2026", "System Settings" };
        TrayOption.IsChecked = options.MinimizeToTray;
        TitlePicker.Text = Title = string.IsNullOrWhiteSpace(options.Title) ? "Relay Client" : options.Title;
        TitlePicker.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) =>
            Title = string.IsNullOrWhiteSpace(TitlePicker.Text) ? "Relay Client" : TitlePicker.Text));
        TitlePicker.LostKeyboardFocus += (_, _) => SaveDesktopOptions();
    }

    private void SaveDesktopOptions()
    {
        try {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(preferencesFile)!);
            string temp = preferencesFile + "." + Environment.ProcessId + ".tmp";
            System.IO.File.WriteAllText(temp, System.Text.Json.JsonSerializer.Serialize(new DesktopOptions(Title, TrayOption.IsChecked)));
            System.IO.File.Move(temp, preferencesFile, true);
        } catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { HintText.Text = "Could not save desktop settings."; }
    }

    private void TraySettingChanged(object sender, RoutedEventArgs e) => SaveDesktopOptions();

    private void HideInTray()
    {
        Hide();
        ShowInTaskbar = false;
    }

    private void InitializeDesktop()
    {
        LoadDesktopOptions();
        desktopSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        desktopSource.AddHook(DesktopMessage);
        focusKey = new GlobalHotkey(this, 0x0002 | 0x0004, 0x48, ToggleFocus);
        if (!focusKey.Registered) HintText.Text = "Ctrl+Shift+H is in use. Open the editor from Workspace.";
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Restore Relay Client", null, (_, _) => Dispatcher.Invoke(RestoreDesktop));
        menu.Items.Add("Stop clipboard monitor", null, (_, _) => Dispatcher.Invoke(() => AutoClipboard.IsChecked = false));
        menu.Items.Add("Exit", null, (_, _) => Dispatcher.Invoke(() => { exitRequested = true; Close(); }));
        tray = new Forms.NotifyIcon { Text = "Relay Client", Icon = System.Drawing.SystemIcons.Application, ContextMenuStrip = menu, Visible = true };
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Dispatcher.Invoke(RestoreDesktop); };
        tray.MouseDoubleClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Dispatcher.Invoke(RestoreDesktop); };
        Closing += (_, e) => {
            SaveDesktopOptions();
            if (!exitRequested && TrayOption.IsChecked) { e.Cancel = true; HideInTray(); }
        };
        StateChanged += (_, _) => {
            if (WindowState == WindowState.Minimized) {
                if (TrayOption.IsChecked) HideInTray();
            }
        };
    }

    private void DisposeDesktop()
    {
        if (desktopSource != null) {
            if (listening) RemoveClipboardFormatListener(desktopSource.Handle);
            desktopSource.RemoveHook(DesktopMessage);
        }
        focusKey?.Dispose();
        if (tray != null) { tray.Visible = false; tray.ContextMenuStrip?.Dispose(); tray.Dispose(); }
    }

    private void RestoreDesktop()
    {
        SetPassThrough(false);
        ShowInTaskbar = true;
        WindowState = WindowState.Normal;
        ShowFull();
    }

    private void ToggleFocus()
    {
        bool entering = Editor.Visibility != Visibility.Visible;
        RestoreDesktop();
        AutoClipboard.IsChecked = false;
        Editor.Visibility = entering ? Visibility.Visible : Visibility.Collapsed;
        ChatWorkspace.Visibility = entering ? Visibility.Collapsed : Visibility.Visible;
        AutoClipboard.IsEnabled = !entering;
        if (entering) Scratch.Focus(); else InputBox.Focus();
    }

    private void FocusClick(object sender, RoutedEventArgs e) => ToggleFocus();
    private void WorkspaceClick(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        button.ContextMenu.PlacementTarget = button;
        button.ContextMenu.IsOpen = true;
    }
    private void TrayClick(object sender, RoutedEventArgs e) => HideInTray();
    private void OpacityChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => Opacity = 1 - e.NewValue / 100;
    private void PassClick(object sender, RoutedEventArgs e) => SetPassThrough(PassOption.IsChecked);
    private void SetPassThrough(bool enabled)
    {
        if (desktopSource == null) return;
        const int extendedStyle = -20, transparent = 0x20, layered = 0x80000;
        var hwnd = desktopSource.Handle;
        var style = GetWindowLong(hwnd, extendedStyle);
        SetWindowLong(hwnd, extendedStyle, enabled ? style | transparent | layered : style & ~transparent);
        PassOption.IsChecked = enabled;
        Topmost = enabled;
        if (enabled) { AutoClipboard.IsChecked = false; HintText.Text = "Click-through on. Click the Relay tray icon to restore."; }
    }

    private void ClipChanged(object sender, RoutedEventArgs e)
    {
        if (desktopSource == null) return;
        if (AutoClipboard.IsChecked == true) {
            listening = AddClipboardFormatListener(desktopSource.Handle);
            if (!listening) AutoClipboard.IsChecked = false;
        } else {
            if (listening) RemoveClipboardFormatListener(desktopSource.Handle);
            listening = false;
            clips.Clear();
        }
        if (tray != null) tray.Text = listening ? "Relay Client · Clipboard monitor on" : "Relay Client";
    }

    private IntPtr DesktopMessage(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message != 0x031D || !listening) return IntPtr.Zero;
        // Keep copied text local until the user submits the visible draft.
        try {
            if (Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing") || !Clipboard.ContainsText()) return IntPtr.Zero;
            string text = Clipboard.GetText();
            if (string.IsNullOrWhiteSpace(text) || text.Length > 50000 || clips.Count >= 20) return IntPtr.Zero;
            clips.Enqueue(text);
            LoadNextClip();
        } catch (COMException) { HintText.Text = "Clipboard busy. Copy the text again."; }
        return IntPtr.Zero;
    }

    private void LoadNextClip()
    {
        if (!listening || clips.Count == 0) return;
        if (!_busy && InputBox.Text.Length == 0) InputBox.Text = clips.Dequeue();
        HintText.Text = $"Clipboard draft ready · {clips.Count} queued · Press Send to submit.";
    }

    [DllImport("user32")] private static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32")] private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32", EntryPoint="GetWindowLongW")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32", EntryPoint="SetWindowLongW")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
}

