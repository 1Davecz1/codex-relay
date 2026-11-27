using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using RelayClient.Services;

namespace RelayClient;

public partial class MainWindow
{
    private readonly List<GlobalHotkey> hotkeys = new();
    private void LoadHotkeys()
    {
        if (!RegisterHotkeys(settings.Hotkeys))
            HintText.Text = "A shortcut is unavailable. Open Settings → Hotkeys to change it.";
    }

    private bool RegisterHotkeys(string[] values)
    {
        DisposeHotkeys();
        if (new System.Windows.Interop.WindowInteropHelper(this).Handle == IntPtr.Zero) return false;
        Action[] actions = [ToggleFocus, () => _ = SnipAsync(), () => _ = PanicFlushAsync()];
        bool success = true;
        for (int i = 0; i < values.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(values[i])) continue;
            if (!TryParseShortcut(values[i], out uint modifiers, out uint key)) { success = false; continue; }
            var hotkey = new GlobalHotkey(this, modifiers, key, actions[i]);
            hotkeys.Add(hotkey);
            success &= hotkey.Registered;
        }
        return success;
    }

    private void DisposeHotkeys()
    {
        foreach (var hotkey in hotkeys) hotkey.Dispose();
        hotkeys.Clear();
    }

    private static bool TryParseShortcut(string? value, out uint modifiers, out uint key)
    {
        modifiers = key = 0;
        if (string.IsNullOrWhiteSpace(value)) return true;
        var tokens = value.Split('+', StringSplitOptions.TrimEntries);
        foreach (string token in tokens[..^1])
        {
            uint flag = token.ToUpperInvariant() switch { "ALT" => 1u, "CTRL" => 2u, "SHIFT" => 4u, _ => 0u };
            if (flag == 0 || (modifiers & flag) != 0) return false;
            modifiers |= flag;
        }
        string name = tokens[^1];
        if (name.Equals("Del", StringComparison.OrdinalIgnoreCase)) name = "Delete";
        if (name.Length == 1 && char.IsAsciiDigit(name[0])) name = "D" + name;
        if (!Enum.TryParse(name, true, out Key parsed) || char.IsDigit(name.FirstOrDefault())) return false;
        key = (uint)KeyInterop.VirtualKeyFromKey(parsed);
        return modifiers != 0 && key != 0 && parsed is not (Key.LeftAlt or Key.RightAlt or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.System);
    }

    private void SettingsClick(object sender, RoutedEventArgs e)
    {
        var window = new SettingsWindow(settings, ApplySettings, DisposeHotkeys, ApplyHotkeys) { Owner = this };
        ShowAnimatedDialog(window);
    }

    private bool ApplyHotkeys(string[] proposed)
    {
        if (RegisterHotkeys(proposed))
        {
            settings.Hotkeys = proposed;
            return true;
        }
        RegisterHotkeys(settings.Hotkeys);
        return false;
    }

    private void ShowAnimatedDialog(Window window)
    {
        window.Loaded += (_, _) =>
        {
            window.BeginAnimation(OpacityProperty, Fade(0, 1, 160));
            if (privacyActive)
            {
                var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
                if (handle != IntPtr.Zero && !SetWindowDisplayAffinity(handle, WDA_EXCLUDEFROMCAPTURE))
                    SetWindowDisplayAffinity(handle, WDA_MONITOR);
            }
        };
        bool allowClose = false;
        window.Closing += (_, args) =>
        {
            if (allowClose || !window.IsVisible) return;
            args.Cancel = true;
            var fade = Fade(window.Opacity, 0, 120);
            fade.Completed += (_, _) => { allowClose = true; window.Close(); };
            window.BeginAnimation(OpacityProperty, fade);
        };
        window.ShowDialog();
    }

    private bool panicRunning;
    private CancellationTokenSource? relayCancellation;
    private Task<RelayResponse>? activeRelay;
    private readonly HashSet<string> sessionRequests = new();

    private async Task PanicFlushAsync()
    {
        if (panicRunning) return;
        panicRunning = true;
        bool deletePayloads = settings.DeletePayloads;
        bool close = settings.CloseOnPanic;
        var failures = new List<string>();
        try
        {
            InputBox.Clear();
            clips.Clear();
            ClearAttachments();
            if (settings.ClearHistory)
            {
                try { _history.Clear(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failures.Add(ex.Message); }
            }

            if (deletePayloads || close)
            {
                relayCancellation?.Cancel();
                if (deletePayloads && activeRelay is { } pending)
                {
                    try { await pending; }
                    catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
                }
            }
            if (deletePayloads)
            {
                foreach (string id in sessionRequests.ToArray())
                {
                    string incoming = Path.Combine(AppPaths.InDir, $"request_{id}.json");
                    string outgoing = Path.Combine(AppPaths.OutDir, $"response_{id}");
                    foreach (string file in new[] { incoming, incoming + ".tmp", outgoing + ".json", outgoing + ".stream" })
                    {
                        try { File.Delete(file); }
                        catch (DirectoryNotFoundException) { }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failures.Add(ex.Message); }
                    }
                }
            }
            HintText.Text = failures.Count == 0 ? "Panic Flush completed." : "Panic Flush could not remove every file: " + failures[0];
        }
        finally
        {
            panicRunning = false;
            if (close) { exitRequested = true; Close(); }
        }
    }

    private void ScratchNew(object sender, RoutedEventArgs e)
    {
        if (Scratch.Text.Length == 0 || MessageBox.Show(this, "Clear the scratchpad?", "New note", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            Scratch.Clear();
    }

    private void ScratchSave(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "Text file|*.txt", FileName = "Note.txt" };
        if (dialog.ShowDialog(this) != true) return;
        try { File.WriteAllText(dialog.FileName, Scratch.Text); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { MessageBox.Show(this, ex.Message); }
    }

    private void ScratchWrap(object sender, RoutedEventArgs e) =>
        Scratch.TextWrapping = ((MenuItem)sender).IsChecked ? TextWrapping.Wrap : TextWrapping.NoWrap;

    private void ScratchChanged(object sender, TextChangedEventArgs e)
    {
        if (ScratchStatus != null) ScratchStatus.Text = $"{((TextBox)sender).Text.Length} characters · Plain text";
    }

    private static DoubleAnimation Fade(double from, double to, int milliseconds) =>
        new(from, to, TimeSpan.FromMilliseconds(milliseconds));

    private void SidebarClick(object sender, RoutedEventArgs e)
    {
        var column = ((Grid)ChatSidebar.Parent).ColumnDefinitions[0];
        if (ChatSidebar.IsVisible)
        {
            ChatSidebar.Visibility = Visibility.Collapsed;
            column.Width = new GridLength(0);
        }
        else
        {
            column.Width = new GridLength(270);
            ChatSidebar.Visibility = Visibility.Visible;
            var shift = new TranslateTransform();
            ChatSidebar.RenderTransform = shift;
            shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-40, 0, TimeSpan.FromMilliseconds(180)));
            ChatSidebar.BeginAnimation(OpacityProperty, Fade(0, 1, 180));
        }
    }

    private async void LatestClick(object sender, RoutedEventArgs e)
    {
        double start = MessagesScroll.VerticalOffset;
        for (int step = 1; step <= 8; step++)
        {
            double fraction = 1 - Math.Pow(1 - step / 8d, 3);
            MessagesScroll.ScrollToVerticalOffset(start + (MessagesScroll.ScrollableHeight - start) * fraction);
            await Task.Delay(16);
        }
        _followTyping = true;
        MessagesScroll.ScrollToEnd();
        LatestBadge.Visibility = Visibility.Collapsed;
    }

    private void FilesClick(object sender, RoutedEventArgs e) =>
        ShowAnimatedDialog(new FileBrowserWindow { Owner = this });
}
