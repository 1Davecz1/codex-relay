using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using RelayClient.Controls;
using RelayClient.Services;

namespace RelayClient;

// Everything about attaching things to the next message: drag and drop, paste, picker and the preview chips.
public partial class MainWindow
{
    private readonly List<string> _pendingImages = new();          // file names in Data\in
    private readonly List<FileAttachment> _pendingFiles = new();   // text and code files

    private void SetUpPaste()
    {
        // A TextBox ignores a clipboard that holds only a picture, so the Paste command is handled here.
        // This covers Ctrl+V, Shift+Insert and the right-click Paste menu.
        CommandManager.AddPreviewCanExecuteHandler(InputBox, (_, e) =>
        {
            if (e.Command != ApplicationCommands.Paste || !ClipboardHasAttachment()) return;
            e.CanExecute = true;
            e.Handled = true;
        });
        CommandManager.AddPreviewExecutedHandler(InputBox, (_, e) =>
        {
            if (e.Command != ApplicationCommands.Paste) return;
            try
            {
                if (PasteAttachment(Clipboard.GetDataObject())) e.Handled = true;
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                HintText.Text = "The clipboard is busy. Try pasting again.";
                e.Handled = true;
            }
        });
    }

    private static bool ClipboardHasAttachment()
    {
        try { return Clipboard.ContainsImage() || Clipboard.ContainsFileDropList(); }
        catch (System.Runtime.InteropServices.ExternalException) { return false; }
    }

    // Returns false for ordinary text, so the TextBox pastes it as usual.
    private bool PasteAttachment(IDataObject? data)
    {
        if (data == null) return false;
        if (data.GetData(DataFormats.FileDrop) is string[] files) { AttachPaths(files); return true; }
        if (!data.GetDataPresent(DataFormats.UnicodeText) && data.GetData(DataFormats.Bitmap, true) is BitmapSource image)
        {
            AttachImage(() => Relay.SaveImage(image));
            return true;
        }
        return false;
    }

    private void AttachImage_Click(object sender, RoutedEventArgs e)
    {
        string text = string.Join(";", AttachmentReader.TextExtensions.Select(x => "*" + x));
        string images = string.Join(";", AttachmentReader.ImageExtensions.Select(x => "*" + x));
        var dialog = new OpenFileDialog { Filter = $"All files|*.*|Images and text files|{images};{text}", Multiselect = true };
        if (dialog.ShowDialog(this) == true) AttachPaths(dialog.FileNames);
    }

    // Files dragged anywhere onto the window (including the input box) become attachments.
    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return; // dragged text keeps working normally
        e.Effects = DragDropEffects.Copy;
        DropOverlay.Visibility = Visibility.Visible;
        dropOverlayTimer.Stop();
        dropOverlayTimer.Start();
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        e.Handled = true;
        AttachPaths(files);
    }

    private readonly System.Windows.Threading.DispatcherTimer dropOverlayTimer =
        new() { Interval = TimeSpan.FromMilliseconds(320) };

    public void AttachPaths(IEnumerable<string> paths)
    {
        var problems = new List<string>();
        foreach (string path in paths)
        {
            try
            {
                if (AttachmentReader.IsImage(path)) AttachImage(() => Relay.ImportImageFile(path));
                else AttachText(AttachmentReader.ReadFile(path));
            }
            catch (Exception ex)
            {
                problems.Add(ex.Message);
            }
        }
        HintText.Text = problems.Count == 0 ? DefaultHint : string.Join("  ", problems);
    }

    // save = writes the picture to Data\in\image_<ID>.png and returns the file name
    private void AttachImage(Func<string> save)
    {
        try
        {
            string name = save();
            UIElement preview;
            try
            {
                var thumb = new BitmapImage();
                thumb.BeginInit();
                thumb.CacheOption = BitmapCacheOption.OnLoad;
                thumb.UriSource = new Uri(Relay.ImagePath(name));
                thumb.DecodePixelHeight = 96;
                thumb.EndInit();
                preview = new Image { Source = thumb, Height = 48, MaxWidth = 120 };
            }
            catch (Exception ex) when (name.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) &&
                ex is NotSupportedException or FileFormatException)
            {
                preview = new TextBlock { Text = "WEBP", Foreground = Res("Text") };
            }

            _pendingImages.Add(name);
            AddChip(preview, "Image", () =>
            {
                _pendingImages.Remove(name);
                // never sent, so don't leave the copy behind in Data\in
                try { File.Delete(Relay.ImagePath(name)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }, name);
        }
        catch (Exception ex)
        {
            HintText.Text = "Couldn't attach the image: " + ex.Message;
        }
    }

    private void AttachText(FileAttachment file)
    {
        _pendingFiles.Add(file);
        var icon = new TextBlock { Text = "📄", FontSize = 22, Foreground = Res("Text"), VerticalAlignment = VerticalAlignment.Center };
        AddChip(icon, file.MetadataOnly ? file.Name + " · reference" : file.Name,
            () => _pendingFiles.Remove(file));
    }

    // A preview chip: thumbnail or icon, file name, and an X to remove it.
    private void AddChip(UIElement preview, string name, Action remove, string? fullName = null)
    {
        var label = new TextBlock
        {
            Text = name,
            Foreground = Res("Text"),
            FontSize = 11,
            MaxWidth = 150,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0),
        };
        var close = new Button { Content = "✕", Style = (Style)FindResource("SmallButton"), Margin = new Thickness(6, 0, 0, 0), ToolTip = "Remove" };
        var chip = new Border
        {
            Background = MessageRenderer.Brush("#2E2E2E"),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(6, 4, 4, 4),
            Margin = new Thickness(0, 0, 6, 4),
            ToolTip = fullName ?? name,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { preview, label, close } },
        };
        close.Click += (_, _) =>
        {
            remove();
            AttachmentsPanel.Children.Remove(chip);
        };
        AttachmentsPanel.Children.Add(chip);
    }

    private void ClearAttachments()
    {
        _pendingImages.Clear();
        _pendingFiles.Clear();
        AttachmentsPanel.Children.Clear();
    }
}
