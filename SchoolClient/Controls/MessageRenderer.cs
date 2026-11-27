using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SchoolClient.Services;

namespace SchoolClient.Controls;

// Turns a chat message into WPF elements: plain text with light Markdown (headings, bullets,
// **bold**, `inline code`) and fenced ``` code blocks in a dark box with a Copy Code button.
public static class MessageRenderer
{
    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Courier New");

    // Raised by "Inspect in Sandbox" with (code, language).
    public static event Action<string, string>? InspectRequested;

    // Pass a Typewriter to reveal the text word by word; without one everything shows at once.
    public static FrameworkElement Build(ChatMessage message, Typewriter? writer = null)
    {
        bool isUser = message.Role == "user";
        var stack = new StackPanel();

        string who = isUser ? "You" : message.Model == "codex" ? "ChatGPT Codex" : "Claude Code";
        var copy = ClipboardButton.Create("Copy", () => message.Content); // the raw text, Markdown included
        copy.Background = Brushes.Transparent;
        copy.Foreground = Brush("#B8B8B8");
        copy.Padding = new Thickness(6, 0, 6, 1);
        copy.ToolTip = "Copy this message";
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 4), MinWidth = 150 };
        DockPanel.SetDock(copy, Dock.Right);
        header.Children.Add(copy);
        header.Children.Add(new TextBlock
        {
            Text = $"{who}  ·  {message.Time:HH:mm}",
            Foreground = Brush(message.IsError ? "#F66151" : "#9A9A9A"),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
        });
        stack.Children.Add(header);

        foreach (string image in message.Images) stack.Children.Add(BuildImage(image));
        foreach (var file in message.Files) stack.Children.Add(BuildFileChip(file));
        foreach (var part in Split(message.Content))
            stack.Children.Add(part.IsCode ? BuildCode(part.Text, part.Language, writer, !isUser) : BuildText(part.Text, writer));

        var bubble = new Border
        {
            Child = stack,
            Padding = new Thickness(14, 10, 14, 12),
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(isUser ? 80 : 0, 6, isUser ? 0 : 80, 6),
            HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Stretch,
            Background = Brush(isUser ? "#3D3D3D" : message.IsError ? "#3A2424" : "#333333"),
            BorderBrush = Brush(message.IsError ? "#C7162B" : isUser ? "#E95420" : "#444444"),
            BorderThickness = new Thickness(isUser ? 0 : 1, 0, isUser ? 2 : 0, 0),
        };
        bubble.ContextMenu = CopyMenu(message.Content);
        return bubble;
    }

    // ---- splitting text and ``` code fences ------------------------------------------------------

    private record Part(bool IsCode, string Text, string Language);

    private static List<Part> Split(string content)
    {
        var parts = new List<Part>();
        var lines = content.Replace("\r\n", "\n").Split('\n');
        var buffer = new List<string>();
        bool inCode = false;
        string language = "";
        string marker = ""; // the ``` or ~~~ that opened the current block

        void Flush(bool code)
        {
            string text = string.Join("\n", buffer);
            if (code || text.Trim().Length > 0) parts.Add(new Part(code, code ? text : text.Trim('\n'), language));
            buffer.Clear();
        }

        foreach (string line in lines)
        {
            var fence = Regex.Match(line, @"^\s*(`{3,}|~{3,})\s*([^`]*)$");
            if (fence.Success && !inCode)
            {
                Flush(false);
                marker = fence.Groups[1].Value;
                language = fence.Groups[2].Value.Trim();
                inCode = true;
                continue;
            }
            // Only the same character, at least as long and with nothing after it, closes the block.
            if (fence.Success && fence.Groups[1].Value[0] == marker[0] && fence.Groups[1].Length >= marker.Length
                && fence.Groups[2].Value.Trim().Length == 0)
            {
                Flush(true);
                inCode = false;
                language = "";
                continue;
            }
            buffer.Add(line);
        }
        Flush(inCode); // an unclosed fence still shows as code
        return parts;
    }

    // ---- plain text with light Markdown ----------------------------------------------------------

    private static UIElement BuildText(string text, Typewriter? writer)
    {
        var block = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brush("#F2F2F2"), FontSize = 14, LineHeight = 21 };
        FillText(block, text);
        writer?.Add(block, text, shown => FillText(block, shown));
        return block;
    }

    private static void FillText(TextBlock block, string text)
    {
        block.Inlines.Clear();
        var lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            var heading = Regex.Match(line, @"^(#{1,6})\s+(.*)$");
            if (heading.Success)
            {
                var span = new Span { FontWeight = FontWeights.Bold, FontSize = heading.Groups[1].Length <= 2 ? 17 : 15 };
                AddInlines(span.Inlines, heading.Groups[2].Value);
                block.Inlines.Add(span);
            }
            else
            {
                var bullet = Regex.Match(line, @"^(\s*)[-*]\s+(.*)$");
                if (bullet.Success) { block.Inlines.Add(new Run(bullet.Groups[1].Value + "  •  ")); line = bullet.Groups[2].Value; }
                AddInlines(block.Inlines, line);
            }
            if (i < lines.Length - 1) block.Inlines.Add(new LineBreak());
        }
    }

    // **bold** and `inline code`
    private static void AddInlines(InlineCollection inlines, string line)
    {
        foreach (string piece in Regex.Split(line, @"(\*\*[^*]+\*\*|`[^`]+`)"))
        {
            if (piece.Length == 0) continue;
            if (piece.StartsWith("**") && piece.EndsWith("**") && piece.Length > 4)
                inlines.Add(new Run(piece[2..^2]) { FontWeight = FontWeights.Bold });
            else if (piece.StartsWith('`') && piece.EndsWith('`') && piece.Length > 2)
                inlines.Add(new Run(piece[1..^1]) { FontFamily = Mono, Background = Brush("#1A1A1A"), Foreground = Brush("#F8A26B") });
            else
                inlines.Add(new Run(piece));
        }
    }

    // ---- code blocks -----------------------------------------------------------------------------

    private static UIElement BuildCode(string code, string language, Typewriter? writer, bool canInspect)
    {
        var copy = ClipboardButton.Create("Copy Code", () => code);

        var inject = new Button
        {
            Content = @"Inject to X:\",
            Style = (Style)Application.Current.FindResource("SmallButton"),
            Margin = new Thickness(0, 0, 6, 0),
        };
        inject.Click += async (_, _) =>
        {
            var dialog = new InjectWindow(language, code) { Owner = Window.GetWindow(inject) };
            if (dialog.ShowDialog() != true) return;
            inject.Content = "✔ Injected";
            inject.Foreground = Brush("#33D17A");
            inject.ToolTip = dialog.SavedPath;
            await Task.Delay(4000);
            inject.Content = @"Inject to X:\";
            inject.Foreground = Brush("#F2F2F2");
        };

        var header = new DockPanel { Margin = new Thickness(10, 5, 6, 5) };
        DockPanel.SetDock(copy, Dock.Right);
        header.Children.Add(copy);
        DockPanel.SetDock(inject, Dock.Right);
        header.Children.Add(inject);
        if (canInspect)
        {
            var inspect = new Button
            {
                Content = "Inspect in Sandbox",
                Style = (Style)Application.Current.FindResource("SmallButton"),
                Margin = new Thickness(0, 0, 6, 0),
            };
            inspect.Click += (_, _) => InspectRequested?.Invoke(code, language);
            DockPanel.SetDock(inspect, Dock.Right);
            header.Children.Add(inspect);
        }
        header.Children.Add(new TextBlock
        {
            Text = CodeLanguage.Label(language),
            Foreground = Brush("#9A9A9A"),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var body = new TextBox
        {
            Text = code,
            IsReadOnly = true,
            FontFamily = Mono,
            FontSize = 13,
            Foreground = Brush("#E6E6E6"),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(10, 2, 10, 10),
            TextWrapping = TextWrapping.NoWrap,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };

        var panel = new DockPanel();
        // A TextBox swallows the mouse wheel; pass it on so the chat keeps scrolling.
        body.PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers == ModifierKeys.Shift) return;
            e.Handled = true;
            panel.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
        };
        var bar = new Border { Child = header, Background = Brush("#101010"), CornerRadius = new CornerRadius(6, 6, 0, 0) };
        DockPanel.SetDock(bar, Dock.Top);
        panel.Children.Add(bar);
        panel.Children.Add(body);
        var box = new Border
        {
            Child = panel,
            Background = Brush("#1A1A1A"),
            CornerRadius = new CornerRadius(6),
            BorderBrush = Brush("#3A3A3A"),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 6, 0, 6),
        };
        // Copy Code and Inject always use the complete code, even while it is still being typed out.
        writer?.Add(box, code, shown => body.Text = shown);
        return box;
    }

    private static UIElement BuildFileChip(FileAttachment file) => new Border
    {
        Background = Brush("#2A2A2A"),
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(8, 4, 8, 4),
        Margin = new Thickness(0, 0, 0, 6),
        HorizontalAlignment = HorizontalAlignment.Left,
        Child = new TextBlock { Text = $"📄 {file.Name}", Foreground = Brush("#F2F2F2"), FontSize = 12 },
    };

    // ---- images ----------------------------------------------------------------------------------

    private static UIElement BuildImage(string fileName)
    {
        string path = Relay.ImagePath(fileName);
        if (!File.Exists(path))
            return new TextBlock { Text = $"[image {fileName} is no longer in Data\\in]", Foreground = Brush("#9A9A9A"), FontStyle = FontStyles.Italic };

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad; // don't keep the file locked
            bitmap.UriSource = new Uri(path);
            bitmap.DecodePixelWidth = 480;
            bitmap.EndInit();
            return new Image { Source = bitmap, MaxHeight = 260, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 6) };
        }
        catch (Exception)
        {
            return new TextBlock { Text = $"[image {fileName} can't be opened]", Foreground = Brush("#9A9A9A"), FontStyle = FontStyles.Italic };
        }
    }

    private static ContextMenu CopyMenu(string text)
    {
        var item = new MenuItem { Header = "Copy message" };
        item.Click += (_, _) => ClipboardButton.Copy(text);
        return new ContextMenu { Items = { item } };
    }

    public static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
}
