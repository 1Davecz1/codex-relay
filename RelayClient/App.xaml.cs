using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RelayClient;

public partial class App : Application
{
    // Optional: RelayClient.exe --snapshot <file.png> [--chat <conversation_id>] [--codex] [--usage] [--help-panel] [--mini]
    // renders the window to a PNG and exits. Handy for sharing what the app looks like.
    protected override void OnStartup(StartupEventArgs e)
    {
        // The second process started by "Run Snippet": run the code and exit without any window.
        if (e.Args.Length == 2 && e.Args[0] == Services.ScriptRunner.ChildSwitch)
            Environment.Exit(Services.ScriptRunner.RunChild(e.Args[1]));

        // A failed file write or a damaged picture shows a message instead of closing the app.
        DispatcherUnhandledException += (_, error) =>
        {
            error.Handled = true;
            MessageBox.Show(error.Exception.Message, "Relay Client");
        };
        base.OnStartup(e);
        var args = e.Args.ToList();
        int i = args.IndexOf("--snapshot");
        if (i < 0 || i + 1 >= args.Count) return;

        string file = Path.GetFullPath(args[i + 1]);
        int c = args.IndexOf("--chat");
        string? chatId = c >= 0 && c + 1 < args.Count ? args[c + 1] : null;
        bool codex = args.Contains("--codex");
        bool usage = args.Contains("--usage");
        bool help = args.Contains("--help-panel");
        bool mini = args.Contains("--mini");

        // Runs once the main window has been created and drawn.
        Dispatcher.InvokeAsync(async () =>
        {
            if (MainWindow is not RelayClient.MainWindow window) { Shutdown(); return; }
            Window target = window.PrepareSnapshot(chatId, codex, usage, help, mini);
            await Task.Delay(3000); // let the status timer read the heartbeat and the layout settle
            SaveWindow(target, file);
            Shutdown();
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private static void SaveWindow(Window window, string file)
    {
        var content = (FrameworkElement)window.Content;
        var dpi = VisualTreeHelper.GetDpi(content);
        var bitmap = new RenderTargetBitmap(
            (int)(content.ActualWidth * dpi.DpiScaleX), (int)(content.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }
}
