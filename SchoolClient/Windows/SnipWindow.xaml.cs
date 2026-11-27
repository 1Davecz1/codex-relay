using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using SchoolClient.Services;

namespace SchoolClient;

// One overlay per monitor, each over a frozen picture of that monitor. The user drags a rectangle on any of them.
public partial class SnipWindow : Window
{
    private readonly BitmapSource _screen;
    private readonly Int32Rect _monitor;
    private Point _start;
    private bool _dragging;

    public BitmapSource? Cropped { get; private set; }

    private SnipWindow(Int32Rect monitor, BitmapSource screen)
    {
        InitializeComponent();
        _monitor = monitor;
        _screen = screen;
        Frozen.Source = screen;
        SourceInitialized += (_, _) => CoverMonitor();
        Loaded += (_, _) => { CoverMonitor(); Activate(); }; // again: moving to a monitor with another scale resizes windows
    }

    // Shows the overlays and returns the selected picture, or null if the user cancelled.
    public static Task<BitmapSource?> SelectAsync()
    {
        // Take all pictures first, so no overlay ends up inside another monitor's picture.
        var windows = ScreenText.Monitors().Select(m => new SnipWindow(m, ScreenText.Capture(m))).ToList();
        var result = new TaskCompletionSource<BitmapSource?>();
        bool closing = false;
        foreach (var window in windows)
        {
            window.Closed += (_, _) =>
            {
                if (closing) return;
                closing = true;
                foreach (var other in windows.Where(w => w != window)) other.Close();
                result.TrySetResult(window.Cropped);
            };
            window.Show();
        }
        if (windows.Count == 0) result.TrySetResult(null);
        return result.Task;
    }

    // Window positions are given in physical pixels, which is what the monitor list uses.
    private void CoverMonitor() =>
        SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1) /* topmost */,
            _monitor.X, _monitor.Y, _monitor.Width, _monitor.Height, 0x0010 /* no activate */);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }

    private void Surface_Down(object sender, MouseButtonEventArgs e)
    {
        _start = e.GetPosition(Surface);
        _dragging = true;
        Surface.CaptureMouse();
        Selection.Visibility = Visibility.Visible;
        Draw(_start);
    }

    private void Surface_Move(object sender, MouseEventArgs e)
    {
        if (_dragging) Draw(e.GetPosition(Surface));
    }

    private void Surface_Up(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        Surface.ReleaseMouseCapture();
        var rect = new Rect(_start, e.GetPosition(Surface));
        rect.Intersect(new Rect(0, 0, Surface.ActualWidth, Surface.ActualHeight));

        // Window units -> picture pixels (they differ when Windows display scaling isn't 100 %).
        double sx = _screen.PixelWidth / Surface.ActualWidth, sy = _screen.PixelHeight / Surface.ActualHeight;
        int x = (int)(rect.X * sx), y = (int)(rect.Y * sy);
        int w = Math.Min((int)(rect.Width * sx), _screen.PixelWidth - x);
        int h = Math.Min((int)(rect.Height * sy), _screen.PixelHeight - y);
        if (w > 5 && h > 5) Cropped = new CroppedBitmap(_screen, new Int32Rect(x, y, w, h));
        Close();
    }

    private void Draw(Point now)
    {
        var rect = new Rect(_start, now);
        Canvas.SetLeft(Selection, rect.X);
        Canvas.SetTop(Selection, rect.Y);
        Selection.Width = rect.Width;
        Selection.Height = rect.Height;
    }
}
