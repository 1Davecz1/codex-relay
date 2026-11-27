using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using RelayClient.Services;

namespace RelayClient.Controls;

// A read-only look at one code block: check it, save it, and (C# only, after asking) run it.
public partial class SandboxPanel : UserControl
{
    private string _code = "";      // as shown (tabs widened)
    private string _original = "";  // exactly as received: used for Copy and Inject
    private string _language = "";

    private readonly Button _run;

    public event Action? CloseRequested;

    public SandboxPanel()
    {
        InitializeComponent();
        Actions.Children.Add(Spaced(ClipboardButton.Create("Copy Code", () => _original)));
        Actions.Children.Add(Spaced(MakeButton(@"Inject to X:\", Inject)));
        Actions.Children.Add(Spaced(MakeButton("Check", Check)));
        _run = Spaced(MakeButton("Run Snippet", () => _ = RunAsync()));
        _run.Visibility = Visibility.Collapsed;
        Actions.Children.Add(_run);
    }

    public void ShowCode(string code, string language)
    {
        _original = code;
        _code = code.Replace("\r\n", "\n").Replace("\t", "    ");
        _language = language;
        _run.Visibility = CodeLanguage.Key(language) == "cs" ? Visibility.Visible : Visibility.Collapsed;

        int lines = _code.Split('\n').Length;
        Numbers.Text = string.Join("\n", Enumerable.Range(1, lines));
        Code.Inlines.Clear();
        foreach (var (text, kind) in SyntaxHighlighter.Tokenize(_code, language))
        {
            string colour = kind switch
            {
                TokenKind.Keyword => "#569CD6",
                TokenKind.String => "#CE9178",
                TokenKind.Comment => "#6A9955",
                TokenKind.Number => "#B5CEA8",
                _ => "#D4D4D4",
            };
            Code.Inlines.Add(new Run(text) { Foreground = MessageRenderer.Brush(colour) });
        }
        InfoText.Text = $"{CodeLanguage.Label(language)} · {lines} lines · {_code.Length} characters";
        CodeScroll.ScrollToHome();
        Log($"Loaded {CodeLanguage.Label(language)} snippet ({lines} lines).");
        Check();
    }

    public string LogText => LogBox.Text;

    private void Log(string line)
    {
        LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {line}{Environment.NewLine}");
        LogBox.ScrollToEnd();
    }

    // Static checks only: JSON syntax, and whether brackets pair up outside strings and comments.
    private void Check()
    {
        if (_code.Length == 0) { Log("Nothing to check yet."); return; }
        string key = CodeLanguage.Key(_language);
        if (key == "json")
        {
            try { using var _ = JsonDocument.Parse(_code); Log("JSON check: valid."); }
            catch (JsonException ex) { Log("JSON check: " + ex.Message); }
            return;
        }
        if (key == "text") { Log("No check for plain text."); return; }

        var open = new Stack<(char Bracket, int Line)>();
        int line = 1;
        foreach (var (text, kind) in SyntaxHighlighter.Tokenize(_code, _language))
        {
            foreach (char c in text)
            {
                if (c == '\n') { line++; continue; }
                if (kind is TokenKind.String or TokenKind.Comment) continue;
                if (c is '(' or '[' or '{') open.Push((c, line));
                else if (c is ')' or ']' or '}')
                {
                    char expected = c == ')' ? '(' : c == ']' ? '[' : '{';
                    if (open.Count == 0 || open.Pop().Bracket != expected) { Log($"Bracket check: unexpected '{c}' on line {line}."); return; }
                }
            }
        }
        Log(open.Count == 0 ? "Bracket check: all brackets pair up. (This check does not compile the code.)"
                            : $"Bracket check: '{open.Peek().Bracket}' on line {open.Peek().Line} is never closed.");
    }

    // Replaced by tests, which can't click the confirmation box.
    public Func<bool>? ConfirmRun { get; set; }

    private bool AskToRun() => MessageBox.Show(Window.GetWindow(this)!,
        "Run this C# code on this PC?\n\nIt runs with your own permissions: it can read, change or delete your files and use the network. "
        + "Read it first, especially if an AI wrote it. It is stopped after 10 seconds.",
        "Run Snippet", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    public async Task RunAsync()
    {
        if (_original.Length == 0 || !_run.IsEnabled || !(ConfirmRun ?? AskToRun)()) return;
        _run.IsEnabled = false;
        Log("Running…");
        try
        {
            var result = await ScriptRunner.RunAsync(_original, TimeSpan.FromSeconds(10));
            if (result.Output.Length > 0) LogBox.AppendText(result.Output.ReplaceLineEndings() + Environment.NewLine);
            Log(result.TimedOut ? "Stopped after 10 seconds."
                : result.ExitCode == 0 ? "Finished." : result.ExitCode == 1 ? "Did not compile." : $"Ended with exit code {result.ExitCode}.");
        }
        catch (Exception ex)
        {
            Log("Couldn't run it: " + ex.Message);
        }
        finally
        {
            _run.IsEnabled = true;
        }
    }

    private void Inject()
    {
        if (_code.Length == 0) return;
        var dialog = new InjectWindow(_language, _original) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) Log("✔ Injected: " + dialog.SavedPath);
    }

    private static Button MakeButton(string caption, Action action)
    {
        var button = new Button { Content = caption, Style = (Style)Application.Current.FindResource("SmallButton") };
        button.Click += (_, _) => action();
        return button;
    }

    private static Button Spaced(Button b) { b.Margin = new Thickness(0, 0, 6, 4); return b; }

    private void CodeScroll_Changed(object sender, ScrollChangedEventArgs e) => NumberScroll.ScrollToVerticalOffset(e.VerticalOffset);
    private void ClearLog_Click(object sender, RoutedEventArgs e) => LogBox.Clear();
    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();
}
